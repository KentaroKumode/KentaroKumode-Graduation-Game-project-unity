// Ultra の戦闘配線方策 (UWIR) の GPU 版。 本物 (AutoTest.UltraWirePolicy) と 1 ビット一致。
// KernelRunTermQ / QL の共有メモリー (wc.SF, wc.SI) だけを使い、 St と局所メモリー (.local) と Resolve 呼び出し箇所は増やさない。
using System.Runtime.CompilerServices;
using ILGPU;
using CombatSystem;

namespace GpuSim
{
    public struct WireCtx
    {
        public ArrayView<float> W, SF;
        public ArrayView<int> UT, DT, RunIdx, BR, PL, S, SI;
        public ArrayView<ulong> PC;
        public long plCap;
        public int mode;   // 0 = 切, 1 = 最良の手 (greedy), 2 = 確率で引く (stochastic)
        public int scope;  // 1 = ボス戦のみ, 0 = 基本以外の札を含む全戦闘
        public int wver;
    }

    public static class UltraWireGpu
    {
        public const int MaxWireCands = 6;
        public const int PortWire = 0;

        // 共有メモリー float レイアウト (合計 560 floats = 2,240 B)
        public const int WF_St   = 0;                                  // 28
        public const int WF_Cf   = WF_St + UWI.Msd;                    // 28 + 120 = 148
        public const int WF_Lg   = WF_Cf + MaxWireCands * UWI.Mcd;     // 148 + 6 = 154
        public const int WF_TopU = WF_Lg + MaxWireCands;               // 154 + 6 = 160
        public const int WF_Enc  = WF_TopU + MaxWireCands;             // 160 + 92 = 252
        public const int WF_H1   = WF_Enc + UWI.EncIn;                 // 252 + 128 = 380
        public const int WF_Sc   = WF_H1 + UWI.H;                      // 380 + 180 = 560
        public const int WF_Len  = WF_Sc + UWI.ScIn;                   // 560

        // 共有メモリー int レイアウト (合計 82 ints = 328 B)
        public const int WI_TopM  = 0;                                 // 6
        public const int WI_Cid   = WI_TopM + MaxWireCands;            // 12
        public const int WI_Own   = WI_Cid + MaxWireCands;             // 76 (64 所持秘宝)
        public const int WI_Nc    = WI_Own + UltraGpu.MaxOwned;        // 76
        public const int WI_NOwn  = WI_Nc + 1;                         // 77
        public const int WI_Pick  = WI_NOwn + 1;                       // 78
        public const int WI_Over  = WI_Pick + 1;                       // 79
        public const int WI_Depth = WI_Over + 1;                       // 80
        public const int WI_Len   = WI_Depth + 1;                      // 81

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float MaxF(float a, float b) => a > b ? a : b;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float MinF(float a, float b) => a < b ? a : b;

        /// <summary>戦闘開始・再開時に lane 0 が 1 回だけ呼ぶ (戦闘中に変化しない深さ・所持秘宝 ID を共有メモリーへ置く)。</summary>
        public static void InitCombat(ref RunSt rs, WireCtx wc)
        {
            var sWI = wc.SI;
            sWI[WI_Depth] = rs.depth;
            int oPassIdx = wc.UT[UTI.O_ItemPassIdx];
            int nOwn = 0, over = 0;
            for (int k = 0; k < rs.nfx; k++)
            {
                int id = RunStOps.GetFx(ref rs, k);
                if (id <= 0) continue;
                int pidx = wc.UT[oPassIdx + id];
                if (pidx <= 0) continue;
                if (nOwn < UltraGpu.MaxOwned) sWI[WI_Own + nOwn++] = pidx;
                else over |= UltraGpu.FlagOwnedOver;
            }
            sWI[WI_NOwn] = nOwn;
            sWI[WI_Over] = over;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ForwardWire(ArrayView<float> W, ArrayView<float> sWF, ArrayView<int> sWI, int nOwned, int nc, int lane)
        {
            if (lane < UWI.Msd) sWF[WF_Enc + lane] = sWF[WF_St + lane];
            {
                int j = lane;
                float sum = 0f, mx = 0f;
                int oCnt = 0;
                if (nOwned > 0)
                {
                    mx = float.NegativeInfinity;
                    for (int k = 0; k < nOwned; k++)
                    {
                        int oid = sWI[WI_Own + k];
                        if (oid <= 0 || oid >= UWI.Vocab) continue;
                        float v = W[UWI.O_ItemEmb + oid * UWI.Emb + j];
                        sum += v;
                        if (v > mx) mx = v;
                        oCnt++;
                    }
                }
                if (oCnt > 0) { float invO = 1f / oCnt; sum *= invO; }
                else mx = 0f;
                sWF[WF_Enc + UWI.Msd + j] = sum;
                sWF[WF_Enc + UWI.Msd + UWI.Emb + j] = mx;
            }
            UltraGpu.WSync();

            for (int r = lane; r < UWI.H; r += 32)
            {
                float acc = W[UWI.O_Enc0B + r];
                int row = UWI.O_Enc0W + r * UWI.EncIn;
                for (int c = 0; c < UWI.EncIn; c++) acc += W[row + c] * sWF[WF_Enc + c];
                sWF[WF_H1 + r] = UltraMath.TanhF(acc);
            }
            UltraGpu.WSync();

            for (int r = lane; r < UWI.H; r += 32)
            {
                float acc = W[UWI.O_Enc2B + r];
                int row = UWI.O_Enc2W + r * UWI.H;
                for (int c = 0; c < UWI.H; c++) acc += W[row + c] * sWF[WF_H1 + c];
                sWF[WF_Sc + r] = UltraMath.TanhF(acc);
            }
            UltraGpu.WSync();

            for (int ci = 0; ci < nc; ci++)
            {
                int cid = sWI[WI_Cid + ci];
                float ev = 0f;
                if (cid > 0 && cid < UWI.Vocab) ev = W[UWI.O_ItemEmb + cid * UWI.Emb + lane];
                sWF[WF_Sc + UWI.H + lane] = ev;
                if (lane < UWI.Mcd) sWF[WF_Sc + UWI.H + UWI.Emb + lane] = sWF[WF_Cf + ci * UWI.Mcd + lane];
                UltraGpu.WSync();

                for (int r = lane; r < UWI.H; r += 32)
                {
                    float acc = W[UWI.O_Sc0B + r];
                    int row = UWI.O_Sc0W + r * UWI.ScIn;
                    for (int c = 0; c < UWI.ScIn; c++) acc += W[row + c] * sWF[WF_Sc + c];
                    sWF[WF_H1 + r] = UltraMath.TanhF(acc);
                }
                UltraGpu.WSync();

                if (lane == 0)
                {
                    float rawLogit = W[UWI.O_Sc2B];
                    for (int r = 0; r < UWI.H; r++) rawLogit += W[UWI.O_Sc2W + r] * sWF[WF_H1 + r];
                    sWF[WF_Lg + ci] = sWF[WF_Cf + ci * UWI.Mcd + 19] + rawLogit;
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int DecideTop6(ArrayView<int> T, int enemy, int turn, ref SuperWire.BT b, ref Pk board, int m,
            bool hasTgt, int gearPip, int nd, int d0, int d1, int d2,
            int enemyAtk, int eDef, bool ignoresGuard, int pen, ref TEnv env,
            int lane, ref St s, int runSlot, WireCtx wc, int best)
        {
            var sWF = wc.SF;
            var sWI = wc.SI;
            if (lane == 0)
            {
                int nc0 = 0;
                for (int p = 0; p < MaxWireCands; p++) if (sWI[WI_TopM + p] < 0x7FFFFFFF) nc0++;
                if (nc0 > 0 && sWI[WI_TopM] != best)
                {
                    int pos = -1;
                    for (int p = 1; p < nc0; p++) if (sWI[WI_TopM + p] == best) { pos = p; break; }
                    if (pos > 0)
                    {
                        float bu = sWF[WF_TopU + pos];
                        for (int p = pos; p > 0; p--) { sWI[WI_TopM + p] = sWI[WI_TopM + p - 1]; sWF[WF_TopU + p] = sWF[WF_TopU + p - 1]; }
                        sWI[WI_TopM] = best; sWF[WF_TopU] = bu;
                    }
                    else
                    {
                        int lim = nc0 < MaxWireCands - 1 ? nc0 : MaxWireCands - 1;
                        for (int p = lim; p > 0; p--) { sWI[WI_TopM + p] = sWI[WI_TopM + p - 1]; sWF[WF_TopU + p] = sWF[WF_TopU + p - 1]; }
                        sWI[WI_TopM] = best;
                        if (nc0 < MaxWireCands) nc0++;
                    }
                }
                sWI[WI_Nc] = nc0;

                if (nc0 >= 2)
                {
                    float mhp = (float)(env.maxHp > 1 ? env.maxHp : 1);
                    float emh = (float)(env.eMax > 1 ? env.eMax : 1);
                    int ehpC = env.eHp > 0 ? env.eHp : 0;
                    float logEhp = ehpC < wc.UT[UTI.C_LogN]
                        ? Interop.IntAsFloat((uint)wc.UT[wc.UT[UTI.O_LogTab] + ehpC])
                        : (float)UltraMath.LogD(1 + ehpC);
                    int dSum = d0 + (nd > 1 ? d1 : 0) + (nd > 2 ? d2 : 0);
                    int chgCap = env.cap > 0 ? env.cap : 9999;
                    bool isBoss = s.eBoss != 0;
                    bool isVesca = enemy >= 0 && enemy < 256 && (wc.DT[DTI.EnemyFlags + enemy] & DTI.EF_Layer7) != 0;
                    bool eDown = (s.wFl & 1) != 0;
                    int dg = Tac.BG(ref s), dgm = Tac.BGM(ref s);

                    sWF[WF_St + 0]  = (float)env.hp / mhp;
                    sWF[WF_St + 1]  = mhp / 100f;
                    sWF[WF_St + 2]  = (float)env.eHp / emh;
                    sWF[WF_St + 3]  = logEhp / 10f;
                    sWF[WF_St + 4]  = (float)env.eAtk / mhp;
                    sWF[WF_St + 5]  = (float)(env.shield > 0 ? env.shield : 0) / mhp;
                    sWF[WF_St + 6]  = b.cb.p;
                    sWF[WF_St + 7]  = (float)eDef / 20f;
                    sWF[WF_St + 8]  = (float)s.pen / 20f;
                    sWF[WF_St + 9]  = (float)(turn < 20 ? turn : 20) / 20f;
                    sWF[WF_St + 10] = isBoss ? 1f : 0f;
                    sWF[WF_St + 11] = isVesca ? 1f : 0f;
                    sWF[WF_St + 12] = (float)env.charge / 30f;
                    sWF[WF_St + 13] = MinF(2f, (float)env.charge / (float)(chgCap > 1 ? chgCap : 1));
                    sWF[WF_St + 14] = MinF(2f, (float)env.ePoison / 50f);
                    sWF[WF_St + 15] = MinF(2f, (float)env.eBleed / 50f);
                    sWF[WF_St + 16] = eDown ? -1f : (dgm > 0 ? (float)dg / (float)dgm : 0f);
                    sWF[WF_St + 17] = dgm > 0 && s.wDToHeavy >= 0 ? MinF(1f, (float)s.wDToHeavy / 5f) : -0.25f;
                    sWF[WF_St + 18] = (float)s.wDHeavyAtk / mhp;
                    sWF[WF_St + 19] = (float)nd / 3f;
                    sWF[WF_St + 20] = (float)dSum / 18f;
                    sWF[WF_St + 21] = (float)m / 10f;
                    sWF[WF_St + 22] = (float)AxTerm.PN(s.draw) / 20f;
                    sWF[WF_St + 23] = (float)AxTerm.PN(s.discard) / 20f;
                    sWF[WF_St + 24] = (float)s.ts.disposedTotal / 10f;
                    sWF[WF_St + 25] = (float)s.ts.firedTotal / 20f;
                    sWF[WF_St + 26] = (float)sWI[WI_Depth] / 8f;
                    sWF[WF_St + 27] = MinF(3f, b.dFull / 50f);
                }
            }
            UltraGpu.WSync();

            int nc = sWI[WI_Nc];
            if (nc < 2) return best;

            if (lane < nc)
            {
                int candIdx = sWI[WI_TopM + lane];
                AxTerm.SlotsOf(T, ref s, board, m, nd, candIdx, out int w0, out int w1, out int w2);
                float u = AxTerm.EvalOne(T, ref b, ref s, ref board, m, hasTgt, gearPip, nd, d0, d1, d2, w0, w1, w2, enemyAtk, eDef, ignoresGuard, pen, ref env, out TO o, out int gpw, out _, out _);
                sWF[WF_TopU + lane] = u;

                int cid = 0;
                if (o.nF > 0)
                {
                    int sl0 = AxTerm.FS(ref o, 0);
                    if (sl0 >= 0 && sl0 < m)
                    {
                        int gc = AxTerm.Glob(ref s, AxTerm.PG(ref board, sl0));
                        cid = wc.UT[wc.UT[UTI.O_AllTermIdx] + gc];
                    }
                }
                sWI[WI_Cid + lane] = cid;

                float mhp = (float)(env.maxHp > 1 ? env.maxHp : 1);
                float eh = (float)(env.eHp > 1 ? env.eHp : 1);
                int dg = Tac.BG(ref s), dgm = Tac.BGM(ref s);
                bool fills = dgm > 0 && dg + gpw >= dgm;
                float spec = 0f;
                if (o.stunNext != 0) spec += 1f;
                if (o.overclock != 0) spec += 0.5f;
                if (o.nReb > 0) spec += 0.5f;
                if (o.retreat > 0) spec += 0.5f;

                int f = WF_Cf + lane * UWI.Mcd;
                sWF[f + 1]  = lane == 0 ? 1f : 0f;
                sWF[f + 2]  = (float)o.attackDice / 3f;
                sWF[f + 3]  = (float)o.blockDice / 3f;
                sWF[f + 4]  = (float)o.nHit / 4f;
                sWF[f + 5]  = MinF(2f, (float)o.attackAdd / eh);
                sWF[f + 6]  = (float)o.attackAdd / 100f;
                sWF[f + 7]  = (float)o.blockAdd / mhp;
                sWF[f + 8]  = (float)(o.chargeAdd - o.chargeSpend) / 15f;
                sWF[f + 9]  = (float)(o.shield - o.shieldSpend) / mhp;
                sWF[f + 10] = (float)(o.heal - o.selfDamage) / mhp;
                sWF[f + 11] = (float)o.poison / 20f;
                sWF[f + 12] = (float)(o.heat + (o.attackPips >> 1)) / 20f;
                sWF[f + 13] = (float)o.bleedOnHit / 10f;
                sWF[f + 14] = (float)o.disposedNow / 3f;
                sWF[f + 15] = (float)o.firedNonBasic / 4f;
                sWF[f + 16] = (float)gpw / 20f;
                sWF[f + 17] = fills ? 1f : 0f;
                sWF[f + 18] = spec;
            }
            UltraGpu.WSync();
            if (lane < nc)
            {
                float mhp = (float)(env.maxHp > 1 ? env.maxHp : 1);
                float u0 = sWF[WF_TopU];
                float du = sWF[WF_TopU + lane] - u0;
                float tPrior = MaxF(4f, 0.08f * mhp);
                int f = WF_Cf + lane * UWI.Mcd;
                sWF[f + 0]  = lane == 0 ? 0f : MaxF(-5f, du / mhp);
                sWF[f + 19] = lane == 0 ? 0f : MaxF(-10f, du / tPrior);
            }
            UltraGpu.WSync();

            int nOwned = sWI[WI_NOwn];
            ForwardWire(wc.W, sWF, sWI, nOwned, nc, lane);
            UltraGpu.WSync();

            if (lane == 0)
            {
                double mxL = double.NegativeInfinity;
                for (int i = 0; i < nc; i++) if (sWF[WF_Lg + i] > mxL) mxL = sWF[WF_Lg + i];
                double p0 = 0.0, p1 = 0.0, p2 = 0.0, p3 = 0.0, p4 = 0.0, p5 = 0.0, z = 0.0;
                for (int i = 0; i < nc; i++)
                {
                    double pr = UltraMath.ExpD((double)sWF[WF_Lg + i] - mxL);
                    if (i == 0) p0 = pr; else if (i == 1) p1 = pr; else if (i == 2) p2 = pr;
                    else if (i == 3) p3 = pr; else if (i == 4) p4 = pr; else p5 = pr;
                    z += pr;
                }
                int pick = 0;
                if (wc.mode == 1)
                {
                    for (int i = 1; i < nc; i++) if (sWF[WF_Lg + i] > sWF[WF_Lg + pick]) pick = i;
                }
                else
                {
                    int ps = wc.BR.Length > 1 ? wc.BR[runSlot * UltraGpu.BrW + UltraGpu.BR_PSalt] : 0;
                    int seed = unchecked(wc.RunIdx[runSlot] * 7919 + s.combatSeq * 65537 + turn * 257 + wc.wver * 104729 + 54321 + ps * 15485863);
                    CompatPrng wp = default;
                    CompatPrng.Init(ref wp, seed);
                    double uDraw = CompatPrng.NextDouble(ref wp) * z, cAcc = 0.0;
                    pick = nc - 1;
                    for (int i = 0; i < nc; i++)
                    {
                        double pi = i == 0 ? p0 : i == 1 ? p1 : i == 2 ? p2 : i == 3 ? p3 : i == 4 ? p4 : p5;
                        cAcc += pi;
                        if (uDraw < cAcc) { pick = i; break; }
                    }
                }

                if (wc.plCap > 0)
                {
                    double pSel = pick == 0 ? p0 : pick == 1 ? p1 : pick == 2 ? p2 : pick == 3 ? p3 : pick == 4 ? p4 : p5;
                    float lp = (float)UltraMath.LogD(pSel / z);
                    int so = runSlot * UltraGpu.SStride;
                    int decIdx = wc.S[so + UltraGpu.SS_Dec];
                    int fl = wc.S[so + UltraGpu.SS_Flags] | sWI[WI_Over];
                    int words = UltraGpu.PL_Head + UWI.Msd + nc * UWI.Mcd + ((nOwned + nc + 1) >> 1);
                    ulong uoff = Atomic.Add(ref wc.PC[0], (ulong)words);
                    if (uoff + (ulong)words <= (ulong)wc.plCap)
                    {
                        long off = (long)uoff;
                        wc.PL[off + UltraGpu.PL_Run] = runSlot;
                        wc.PL[off + UltraGpu.PL_Dec] = decIdx;
                        wc.PL[off + UltraGpu.PL_Sizes] = nOwned | (nc << 8) | (PortWire << 16);
                        wc.PL[off + UltraGpu.PL_Act] = pick;
                        wc.PL[off + UltraGpu.PL_Bot] = 0;
                        wc.PL[off + UltraGpu.PL_Lp] = (int)Interop.FloatAsInt(lp);
                        long w = off + UltraGpu.PL_Head;
                        for (int k = 0; k < UWI.Msd; k++) wc.PL[w++] = (int)Interop.FloatAsInt(sWF[WF_St + k]);
                        for (int k = 0; k < nc * UWI.Mcd; k++) wc.PL[w++] = (int)Interop.FloatAsInt(sWF[WF_Cf + k]);
                        int nid = nOwned + nc;
                        for (int k = 0; k < nid; k += 2)
                        {
                            int a0 = k < nOwned ? sWI[WI_Own + k] : sWI[WI_Cid + k - nOwned];
                            int k1 = k + 1;
                            int a1 = k1 >= nid ? 0 : k1 < nOwned ? sWI[WI_Own + k1] : sWI[WI_Cid + k1 - nOwned];
                            wc.PL[w++] = (a0 & 0xFFFF) | (a1 << 16);
                        }
                    }
                    else fl |= UltraGpu.FlagDecOver;
                    wc.S[so + UltraGpu.SS_Flags] = fl;
                    wc.S[so + UltraGpu.SS_Dec] = decIdx + 1;
                    wc.S[so + UltraGpu.SS_Port + PortWire] = wc.S[so + UltraGpu.SS_Port + PortWire] + 1;
                }

                sWI[WI_Pick] = sWI[WI_TopM + pick];
            }
            UltraGpu.WSync();
            return sWI[WI_Pick];
        }
    }
}
