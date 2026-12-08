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
        public int scope;  // bit 0 (1): ボス戦のみ, 0: 基本以外の札を含む全戦闘; bit 1 (2): 拡張装備トークン + 上位10候補
        public int wver;
    }

    public static class UltraWireGpu
    {
        public const int MaxWireCands = 10;
        public const int MaxWireOwned = 96;
        public const int PortWire = 0;
        public const int TokKeepRoll   = 297;
        public const int TokReroll     = 298;
        public const int TokHoldTactic = 299;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int ActiveMaxCands(int scope) => (scope & 2) != 0 ? 10 : 6;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float PriorScale(int scope)
        {
            int pct = (scope >> 8) & 0xFF;
            return pct == 0 ? 1f : FX.Mul((float)pct, 0.01f);
        }

        // 共有メモリー float レイアウト (合計 1,060 floats = 4,240 B)
        const int WireTailCols = UWI.Emb + UWI.Mcd;                    // 52
        public const int WF_St   = 0;                                  // 28
        public const int WF_Cf   = WF_St + UWI.Msd;                    // 28 + 200 = 228
        public const int WF_Lg   = WF_Cf + MaxWireCands * UWI.Mcd;     // 228 + 10 = 238
        public const int WF_TopU = WF_Lg + MaxWireCands;               // 238 + 10 = 248
        public const int WF_Enc  = WF_TopU + MaxWireCands;             // 248 + 92 = 340 (28..91 は戦闘中不変キャッシュ)
        public const int WF_H1   = WF_Enc + UWI.EncIn;                 // 340 + 128 = 468
        public const int WF_Sc   = WF_H1 + UWI.H;                      // 468 + 128 = 596 (trunk e)
        const int WF_CandTail4   = WF_H1;                              // 340..547 (4 * 52 = 208・Enc2 完了後に再利用)
        const int WF_T4          = WF_CandTail4 + 4 * WireTailCols;    // 548..1059 (4 * 128 = 512)
        public const int WF_Len  = WF_T4 + 4 * UWI.H;                  // 1060

        // 共有メモリー int レイアウト (合計 124 ints = 496 B)
        public const int WI_TopM      = 0;                             // 10
        public const int WI_Cid       = WI_TopM + MaxWireCands;        // 20
        public const int WI_Own       = WI_Cid + MaxWireCands;         // 116 (96 所持トークン)
        public const int WI_Nc        = WI_Own + MaxWireOwned;         // 116
        public const int WI_NOwn      = WI_Nc + 1;                     // 117
        public const int WI_Pick      = WI_NOwn + 1;                   // 118
        public const int WI_Over      = WI_Pick + 1;                   // 119
        public const int WI_Depth     = WI_Over + 1;                   // 120
        public const int WI_DivChgP   = WI_Depth + 1;                  // 121
        public const int WI_DivSupP   = WI_DivChgP + 1;                // 122
        public const int WI_PoolReady = WI_DivSupP + 1;                // 123
        public const int WI_Len       = WI_PoolReady + 1;              // 124

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float MaxF(float a, float b) => a > b ? a : b;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float MinF(float a, float b) => a < b ? a : b;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static double AtP(int i, double p0, double p1, double p2, double p3, double p4, double p5, double p6, double p7, double p8, double p9)
            => i == 0 ? p0 : i == 1 ? p1 : i == 2 ? p2 : i == 3 ? p3 : i == 4 ? p4 : i == 5 ? p5 : i == 6 ? p6 : i == 7 ? p7 : i == 8 ? p8 : p9;

        /// <summary>戦闘開始・再開時に lane 0 が 1 回だけ呼ぶ (戦闘中に変化しない深さ・所持トークン ID を共有メモリーへ置く)。</summary>
        public static void InitCombat(ref RunSt rs, WireCtx wc)
        {
            var sWI = wc.SI;
            sWI[WI_Depth] = rs.depth;
            bool extWire = (wc.scope & 2) != 0;
            int cap = extWire ? MaxWireOwned : 64;
            int oPassIdx = wc.UT[UTI.O_ItemPassIdx];
            int nOwn = 0, over = 0;
            for (int k = 0; k < rs.nfx; k++)
            {
                int id = RunStOps.GetFx(ref rs, k);
                if (id <= 0) continue;
                int pidx = wc.UT[oPassIdx + id];
                if (pidx <= 0) continue;
                if (nOwn < cap) sWI[WI_Own + nOwn++] = pidx;
                else over |= UltraGpu.FlagOwnedOver;
            }
            if (extWire)
            {
                if (rs.equippedWeaponId > 0)
                {
                    int wTok = wc.UT[wc.UT[UTI.O_WpnTokIdx] + rs.equippedWeaponId * 2 + (rs.weaponPlus > 0 ? 1 : 0)];
                    if (wTok > 0)
                    {
                        if (nOwn < cap) sWI[WI_Own + nOwn++] = wTok;
                        else over |= UltraGpu.FlagOwnedOver;
                    }
                }
                if (rs.equippedDiceId >= 0)
                {
                    int dTok = wc.UT[wc.UT[UTI.O_DieTokIdx] + rs.equippedDiceId];
                    if (dTok > 0)
                    {
                        if (nOwn < cap) sWI[WI_Own + nOwn++] = dTok;
                        else over |= UltraGpu.FlagOwnedOver;
                    }
                }
                if (rs.chal.diff != 0 && (wc.scope & 16) != 0)
                {
                    for (int si = 0; si < Chal.SinCount; si++)
                        if (Chal.HasSin(rs.chal.sinBits, si))
                        {
                            if (nOwn < cap) sWI[WI_Own + nOwn++] = Chal.SinTokenOf(si);
                            else over |= UltraGpu.FlagOwnedOver;
                        }
                    if (Chal.HasAnyTier3Debuff(rs.chal.debT))
                    {
                        if (nOwn < cap) sWI[WI_Own + nOwn++] = AWI.TokChalTier3;
                        else over |= UltraGpu.FlagOwnedOver;
                    }
                }
                if (rs.gateBoon != 0)
                {
                    if (GameLoop.GateBoons.BloodAtk(rs.gateBoon) > 0)
                    {
                        if (nOwn < cap) sWI[WI_Own + nOwn++] = AWI.TokGateBoonBlood;
                        else over |= UltraGpu.FlagOwnedOver;
                    }
                    int rk = GameLoop.GateBoons.RelicKind(rs.gateBoon);
                    if (rk >= 1 && rk <= 10)
                    {
                        int rt = GameLoop.GateBoons.RelicTier(rs.gateBoon);
                        if (rt < 0) rt = 0; else if (rt > 3) rt = 3;
                        if (nOwn < cap) sWI[WI_Own + nOwn++] = 470 + (rk - 1) * 4 + rt;
                        else over |= UltraGpu.FlagOwnedOver;
                    }
                    if (GameLoop.GateBoons.StageShield(rs.gateBoon) > 0 || GameLoop.GateBoons.StageCharge(rs.gateBoon) > 0)
                    {
                        if (nOwn < cap) sWI[WI_Own + nOwn++] = AWI.TokGateBoonTransfer;
                        else over |= UltraGpu.FlagOwnedOver;
                    }
                }
            }
            sWI[WI_NOwn] = nOwn;
            sWI[WI_Over] = over;
            sWI[WI_PoolReady] = 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ForwardWire(ArrayView<float> W, ArrayView<float> sWF, ArrayView<int> sWI, int nOwned, int nc, int lane)
        {
            if (lane < UWI.Msd) sWF[WF_Enc + lane] = sWF[WF_St + lane];
            if (sWI[WI_PoolReady] == 0)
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
                if (lane == 0) sWI[WI_PoolReady] = 1;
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

            // Hoist candidate-invariant Sc0 trunk prefix (c = 0..127) into 4 float registers per lane
            float ub0 = W[UWI.O_Sc0B + lane], ub1 = W[UWI.O_Sc0B + lane + 32], ub2 = W[UWI.O_Sc0B + lane + 64], ub3 = W[UWI.O_Sc0B + lane + 96];
            {
                int ur0 = UWI.O_Sc0W + lane * UWI.ScIn;
                int ur1 = ur0 + 32 * UWI.ScIn;
                int ur2 = ur0 + 64 * UWI.ScIn;
                int ur3 = ur0 + 96 * UWI.ScIn;
                for (int c = 0; c < UWI.H; c++)
                {
                    float x = sWF[WF_Sc + c];
                    ub0 += W[ur0 + c] * x;
                    ub1 += W[ur1 + c] * x;
                    ub2 += W[ur2 + c] * x;
                    ub3 += W[ur3 + c] * x;
                }
            }
            UltraGpu.WSync();

            // Score candidates in 4-candidate tiles sharing Sc0W tail reads across the warp
            for (int ci = 0; ci < nc; ci += 4)
            {
                int bCnt = nc - ci;
                if (bCnt > 4) bCnt = 4;

                for (int b = 0; b < bCnt; b++)
                {
                    int cid = sWI[WI_Cid + ci + b];
                    int tBase = WF_CandTail4 + b * WireTailCols;
                    sWF[tBase + lane] = (cid > 0 && cid < UWI.Vocab) ? W[UWI.O_ItemEmb + cid * UWI.Emb + lane] : 0f;
                    if (lane < UWI.Mcd)
                        sWF[tBase + UWI.Emb + lane] = sWF[WF_Cf + (ci + b) * UWI.Mcd + lane];
                }
                UltraGpu.WSync();

                int t0 = WF_CandTail4;
                int t1 = bCnt > 1 ? WF_CandTail4 + WireTailCols : t0;
                int t2 = bCnt > 2 ? WF_CandTail4 + 2 * WireTailCols : t0;
                int t3 = bCnt > 3 ? WF_CandTail4 + 3 * WireTailCols : t0;
                for (int rk = 0; rk < 4; rk++)
                {
                    int r = lane + (rk << 5);
                    float baseAcc = rk == 0 ? ub0 : rk == 1 ? ub1 : rk == 2 ? ub2 : ub3;
                    float a0 = baseAcc, a1 = baseAcc, a2 = baseAcc, a3 = baseAcc;
                    int row = UWI.O_Sc0W + r * UWI.ScIn + UWI.H;
                    for (int c = 0; c < WireTailCols; c++)
                    {
                        float w = W[row + c];
                        a0 += w * sWF[t0 + c];
                        a1 += w * sWF[t1 + c];
                        a2 += w * sWF[t2 + c];
                        a3 += w * sWF[t3 + c];
                    }
                    sWF[WF_T4 + r] = UltraMath.TanhF(a0);
                    if (bCnt > 1) sWF[WF_T4 + UWI.H + r] = UltraMath.TanhF(a1);
                    if (bCnt > 2) sWF[WF_T4 + 2 * UWI.H + r] = UltraMath.TanhF(a2);
                    if (bCnt > 3) sWF[WF_T4 + 3 * UWI.H + r] = UltraMath.TanhF(a3);
                }
                UltraGpu.WSync();

                if (lane < bCnt)
                {
                    float rawLogit = W[UWI.O_Sc2B];
                    int tOff = WF_T4 + lane * UWI.H;
                    for (int r = 0; r < UWI.H; r++) rawLogit += W[UWI.O_Sc2W + r] * sWF[tOff + r];
                    sWF[WF_Lg + ci + lane] = sWF[WF_Cf + (ci + lane) * UWI.Mcd + 19] + rawLogit;
                }
                if (ci + 4 < nc) UltraGpu.WSync();
            }
        }

        /// <summary>CompatPrng.Init + NextDouble 1 回分を共有メモリー sBuf[0..55] で実行 (.local スタック 232B と 28-way switch を完全排除)。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static double SampleCompatFirstDouble(int seed, ArrayView<int> sBuf)
        {
            const int MBIG = int.MaxValue;
            const int MSEED = 161803398;
            int subtraction = (seed == int.MinValue) ? int.MaxValue : (seed < 0 ? -seed : seed);
            int mj = MSEED - subtraction;
            sBuf[55] = mj;
            int mk = 1, ii = 0;
            for (int i = 1; i < 55; i++)
            {
                if ((ii += 21) >= 55) ii -= 55;
                sBuf[ii] = mk;
                mk = mj - mk;
                if (mk < 0) mk += MBIG;
                mj = sBuf[ii];
            }
            for (int k = 1; k < 5; k++)
            {
                for (int i = 1; i < 56; i++)
                {
                    int n = i + 30;
                    if (n >= 55) n -= 55;
                    int v = sBuf[i] - sBuf[1 + n];
                    if (v < 0) v += MBIG;
                    sBuf[i] = v;
                }
            }
            int retVal = sBuf[1] - sBuf[22];
            if (retVal == MBIG) retVal--;
            if (retVal < 0) retVal += MBIG;
            return retVal * (1.0 / MBIG);
        }

        /// <summary>lane 0 が WF_St[0..27] を構築する (配線・振り直し・戦術消耗品で 100% 共通)。</summary>
        public static void FillState(WireCtx wc, int enemy, int turn, float critP, float dFull, int boardCount,
            int nd, int d0, int d1, int d2, int eDef, ref TEnv env, ref St s)
        {
            var sWF = wc.SF;
            var sWI = wc.SI;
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
            sWF[WF_St + 6]  = critP;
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
            sWF[WF_St + 21] = (float)boardCount / 10f;
            sWF[WF_St + 22] = (float)AxTerm.PN(s.draw) / 20f;
            sWF[WF_St + 23] = (float)AxTerm.PN(s.discard) / 20f;
            sWF[WF_St + 24] = (float)s.ts.disposedTotal / 10f;
            sWF[WF_St + 25] = (float)s.ts.firedTotal / 20f;
            sWF[WF_St + 26] = (float)sWI[WI_Depth] / 8f;
            sWF[WF_St + 27] = MinF(3f, dFull / 50f);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int RunForwardAndSelect(WireCtx wc, int nc, int turn, int subStep, int lane, ref St s, int runSlot)
        {
            var sWF = wc.SF;
            var sWI = wc.SI;
            int nOwned = sWI[WI_NOwn];
            ForwardWire(wc.W, sWF, sWI, nOwned, nc, lane);
            UltraGpu.WSync();

            if (lane == 0)
            {
                double mxL = double.NegativeInfinity;
                for (int i = 0; i < nc; i++) if (sWF[WF_Lg + i] > mxL) mxL = sWF[WF_Lg + i];
                double p0 = 0.0, p1 = 0.0, p2 = 0.0, p3 = 0.0, p4 = 0.0, p5 = 0.0, p6 = 0.0, p7 = 0.0, p8 = 0.0, p9 = 0.0, z = 0.0;
                for (int i = 0; i < nc; i++)
                {
                    double pr = UltraMath.ExpD((double)sWF[WF_Lg + i] - mxL);
                    if (i == 0) p0 = pr; else if (i == 1) p1 = pr; else if (i == 2) p2 = pr; else if (i == 3) p3 = pr; else if (i == 4) p4 = pr;
                    else if (i == 5) p5 = pr; else if (i == 6) p6 = pr; else if (i == 7) p7 = pr; else if (i == 8) p8 = pr; else p9 = pr;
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
                    int turnKey = subStep == 0 ? turn : (turn * 32 + subStep);
                    int seed = unchecked(wc.RunIdx[runSlot] * 7919 + s.combatSeq * 65537 + turnKey * 257 + wc.wver * 104729 + 54321 + ps * 15485863);
                    double uDraw = SampleCompatFirstDouble(seed, sWF.Cast<int>().SubView(WF_H1, 56)) * z, cAcc = 0.0;
                    pick = nc - 1;
                    for (int i = 0; i < nc; i++)
                    {
                        double pi = AtP(i, p0, p1, p2, p3, p4, p5, p6, p7, p8, p9);
                        cAcc += pi;
                        if (uDraw < cAcc) { pick = i; break; }
                    }
                }

                if (wc.plCap > 0)
                {
                    double pSel = AtP(pick, p0, p1, p2, p3, p4, p5, p6, p7, p8, p9);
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
                    else
                    {
                        if (uoff < (ulong)wc.plCap) wc.PL[(long)uoff + UltraGpu.PL_Run] = -1;
                        fl |= UltraGpu.FlagDecOver;
                    }
                    wc.S[so + UltraGpu.SS_Flags] = fl;
                    wc.S[so + UltraGpu.SS_Dec] = decIdx + 1;
                    wc.S[so + UltraGpu.SS_Port + PortWire] = wc.S[so + UltraGpu.SS_Port + PortWire] + 1;
                }

                sWI[WI_Pick] = pick;
            }
            UltraGpu.WSync();
            return sWI[WI_Pick];
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int DecideTop6(ArrayView<int> T, int enemy, int turn, ref SuperWire.BT b, ref Pk board, int m,
            bool hasTgt, int gearPip, int nd, int d0, int d1, int d2,
            int enemyAtk, int eDef, bool ignoresGuard, int pen, ref TEnv env,
            int lane, ref St s, int runSlot, WireCtx wc, int best)
        {
            const int Sent = 0x7FFFFFFF;
            var sWF = wc.SF;
            var sWI = wc.SI;
            if (lane == 0)
            {
                int kCap = ActiveMaxCands(wc.scope);
                int nc0 = 0;
                for (int p = 0; p < kCap; p++) if (sWI[WI_TopM + p] < Sent) nc0++;
                if (nc0 > 0 && (sWI[WI_TopM] >> 2) != best)
                {
                    int pos = -1;
                    for (int p = 1; p < nc0; p++) if ((sWI[WI_TopM + p] >> 2) == best) { pos = p; break; }
                    if (pos > 0)
                    {
                        int bp = sWI[WI_TopM + pos];
                        float bu = sWF[WF_TopU + pos];
                        for (int p = pos; p > 0; p--) { sWI[WI_TopM + p] = sWI[WI_TopM + p - 1]; sWF[WF_TopU + p] = sWF[WF_TopU + p - 1]; }
                        sWI[WI_TopM] = bp; sWF[WF_TopU] = bu;
                    }
                    else
                    {
                        int lim = nc0 < kCap - 1 ? nc0 : kCap - 1;
                        for (int p = lim; p > 0; p--) { sWI[WI_TopM + p] = sWI[WI_TopM + p - 1]; sWF[WF_TopU + p] = sWF[WF_TopU + p - 1]; }
                        sWI[WI_TopM] = best << 2;
                        if (nc0 < kCap) nc0++;
                    }
                }
                if ((wc.scope & 4) != 0 && nc0 >= 9)
                {
                    int bestChgP = sWI[WI_DivChgP];
                    int bestSupP = sWI[WI_DivSupP];
                    bool hasChg = false;
                    for (int p = 0; p < 8; p++) if ((sWI[WI_TopM + p] & 1) != 0) { hasChg = true; break; }
                    if (!hasChg && bestChgP < Sent)
                    {
                        if (nc0 == 10 && (sWI[WI_TopM + 8] >> 2) != (bestChgP >> 2))
                            sWI[WI_TopM + 9] = sWI[WI_TopM + 8];
                        sWI[WI_TopM + 8] = bestChgP;
                    }
                    if (nc0 == 10)
                    {
                        bool hasSup = false;
                        for (int p = 0; p < 9; p++) if ((sWI[WI_TopM + p] & 2) != 0) { hasSup = true; break; }
                        if (!hasSup && bestSupP < Sent)
                            sWI[WI_TopM + 9] = bestSupP;
                    }
                }
                for (int p = 0; p < nc0; p++) sWI[WI_TopM + p] >>= 2;
                sWI[WI_Nc] = nc0;

                if (nc0 >= 2)
                    FillState(wc, enemy, turn, b.cb.p, b.dFull, m, nd, d0, d1, d2, eDef, ref env, ref s);
            }
            UltraGpu.WSync();

            int nc = sWI[WI_Nc];
            if (nc < 2) return best;

            // 32 レーン協調で上位 nc 候補すべての (w0, w1, w2) を一括逆引き (最大 4,096 回の直列分岐ループを解消)
            int candIdx = lane < nc ? sWI[WI_TopM + lane] : -1;
            int w0 = -1, w1 = -1, w2 = -1;
            {
                int radix = m + 1, total = 1;
                for (int i = 0; i < nd; i++) total *= radix;
                ulong caps = 0;
                if (lane < m && ((s.vStop >> lane) & 1) == 0)
                {
                    int c = AxTerm.CFL(T, ref s, AxTerm.PG(ref board, lane), AxTerm.CF_Cap);
                    if (c > 0) caps = (ulong)(uint)(c < 15 ? c : 15) << (4 * lane);
                }
                uint capsLo = SuperWire.WarpOr((uint)caps);
                uint capsHi = SuperWire.WarpOr((uint)(caps >> 32));
                caps = capsLo | ((ulong)capsHi << 32);

                int inv = SuperWire.DecodeInv(radix), idxBase = 0;
                int maxW = Chal.Active(ref s.chal) ? Chal.MaxWiredDice(s.chal.sinMeta) : 0;
                for (int codeBase = 0; codeBase < total; codeBase += 32)
                {
                    int code = codeBase + lane;
                    bool ok = false;
                    if (code < total)
                    {
                        SuperWire.DecodeFast(code, radix, inv, nd, out int a, out int b2, out int c2);
                        ok = (a < 0 || 1 + (b2 == a ? 1 : 0) + (c2 == a ? 1 : 0) <= (int)((caps >> (4 * a)) & 15))
                          && (b2 < 0 || 1 + (a == b2 ? 1 : 0) + (c2 == b2 ? 1 : 0) <= (int)((caps >> (4 * b2)) & 15))
                          && (c2 < 0 || 1 + (a == c2 ? 1 : 0) + (b2 == c2 ? 1 : 0) <= (int)((caps >> (4 * c2)) & 15))
                          && (maxW <= 0 || ((a >= 0 ? 1 : 0) + (b2 >= 0 ? 1 : 0) + (c2 >= 0 ? 1 : 0) <= maxW));
                    }
                    uint mask = SuperWire.WarpOr(ok ? (1u << lane) : 0u);
                    int cnt = IntrinsicMath.BitOperations.PopCount(mask);
                    if (candIdx >= idxBase && candIdx < idxBase + cnt)
                    {
                        int bitPos = SuperWire.KthBit(mask, candIdx - idxBase);
                        SuperWire.DecodeFast(codeBase + bitPos, radix, inv, nd, out w0, out w1, out w2);
                    }
                    idxBase += cnt;
                    if (SuperWire.WarpOr(candIdx >= idxBase ? 1u : 0u) == 0u) break;
                }
            }

            float uLane = 0f;
            if (lane < nc)
            {
                uLane = AxTerm.EvalOne(T, ref b, ref s, ref board, m, hasTgt, gearPip, nd, d0, d1, d2, w0, w1, w2, enemyAtk, eDef, ignoresGuard, pen, ref env, out TO o, out int gpw, out _, out _, out _);

                int cid = 0;
                if (o.nF > 0)
                {
                    int sl0 = AxTerm.FS(ref o, 0);
                    if (sl0 >= 0 && sl0 < m)
                    {
                        int gc = AxTerm.Glob(ref s, AxTerm.PG(ref board, sl0));
                        cid = wc.UT[wc.UT[(wc.scope & 2) != 0 ? UTI.O_AllTermFullIdx : UTI.O_AllTermIdx] + gc];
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
            float u0 = Warp.Shuffle(uLane, 0);
            if (lane < nc)
            {
                float mhp = (float)(env.maxHp > 1 ? env.maxHp : 1);
                float du = uLane - u0;
                float tPrior = MaxF(4f, 0.08f * mhp);
                float pScale = PriorScale(wc.scope);
                int f = WF_Cf + lane * UWI.Mcd;
                sWF[f + 0]  = lane == 0 ? 0f : MaxF(-5f, du / mhp);
                sWF[f + 19] = lane == 0 ? 0f : FX.Mul(MaxF(-10f, du / tPrior), pScale);
            }
            UltraGpu.WSync();

            int pick = RunForwardAndSelect(wc, nc, turn, 0, lane, ref s, runSlot);
            return sWI[WI_TopM + pick];
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool DecideReroll(WireCtx wc, int enemy, int turn, int turnAttempt, float critPCur, float dFullCur,
            int boardCount, int nd, int d0, int d1, int d2, int eDef, ref TEnv env,
            int cost, int keepI, float gain, float costWorth, float margin, bool supWant,
            int lane, ref St s, int runSlot)
        {
            var sWF = wc.SF;
            var sWI = wc.SI;
            if (lane == 0)
            {
                FillState(wc, enemy, turn, critPCur, dFullCur, boardCount, nd, d0, d1, d2, eDef, ref env, ref s);
                float mhp = (float)(env.maxHp > 1 ? env.maxHp : 1);
                float pScale = PriorScale(wc.scope);
                sWI[WI_Cid + 0] = supWant ? TokReroll : TokKeepRoll;
                sWI[WI_Cid + 1] = supWant ? TokKeepRoll : TokReroll;

                int dSum = d0 + (nd > 1 ? d1 : 0) + (nd > 2 ? d2 : 0);
                float f2  = FX.Div((float)turnAttempt, 3f);
                float f3  = FX.Div((float)cost, 10f);
                float f4  = FX.Div((float)env.charge, 20f);
                float f5  = FX.Div((float)(env.charge - cost), 20f);
                float f6  = FX.Div((float)nd, 3f);
                float f7  = FX.Div((float)dSum, 18f);
                float f8  = keepI >= 0 ? 1f : 0f;
                float f9  = FX.Div(gain, mhp);
                float f10 = FX.Div(costWorth, mhp);
                float f11 = FX.Div(margin, mhp);
                float f12 = supWant ? 1f : 0f;

                float absM = margin < 0f ? -margin : margin;
                float denom = MaxF(4f, FX.Mul(0.08f, mhp));
                float rawP = FX.Div(-absM, denom);
                float clampedP = rawP < -6f ? -6f : (rawP > -0.15f ? -0.15f : rawP);
                float p1 = FX.Mul(clampedP, pScale);

                for (int ci = 0; ci < 2; ci++)
                {
                    int f = WF_Cf + ci * UWI.Mcd;
                    sWF[f + 0]  = -2f;
                    sWF[f + 1]  = ci == 0 ? 1f : 0f;
                    sWF[f + 2]  = f2;
                    sWF[f + 3]  = f3;
                    sWF[f + 4]  = f4;
                    sWF[f + 5]  = f5;
                    sWF[f + 6]  = f6;
                    sWF[f + 7]  = f7;
                    sWF[f + 8]  = f8;
                    sWF[f + 9]  = f9;
                    sWF[f + 10] = f10;
                    sWF[f + 11] = f11;
                    sWF[f + 12] = f12;
                    for (int k = 13; k <= 18; k++) sWF[f + k] = 0f;
                    sWF[f + 19] = ci == 0 ? 0f : p1;
                }
            }
            UltraGpu.WSync();

            int pick = RunForwardAndSelect(wc, 2, turn, 1 + turnAttempt, lane, ref s, runSlot);
            return sWI[WI_Cid + pick] == TokReroll;
        }

        public static void FillTacticCand(WireCtx wc, int maxHp, int ci, int cid, bool isHold, float keepVal, float gainJ,
            float netAdv, float supAdv, int cntJ, bool isBoss, bool isElite, bool shopAhead)
        {
            var sWF = wc.SF;
            wc.SI[WI_Cid + ci] = cid;
            float mhp = (float)(maxHp > 1 ? maxHp : 1);
            float pScale = PriorScale(wc.scope);
            int f = WF_Cf + ci * UWI.Mcd;
            sWF[f + 0] = -3f;
            sWF[f + 1] = ci == 0 ? 1f : 0f;
            sWF[f + 2] = FX.Div(keepVal, mhp);
            sWF[f + 3] = isHold ? 0f : FX.Div(gainJ, mhp);
            sWF[f + 4] = FX.Div(netAdv, mhp);
            sWF[f + 5] = isHold ? 0f : FX.Div((float)cntJ, 4f);
            sWF[f + 6] = isBoss ? 1f : 0f;
            sWF[f + 7] = isElite ? 1f : 0f;
            sWF[f + 8] = shopAhead ? 1f : 0f;
            for (int k = 9; k <= 18; k++) sWF[f + k] = 0f;
            if (ci == 0)
            {
                sWF[f + 19] = 0f;
            }
            else
            {
                float diff = FX.Sub(netAdv, supAdv);
                float absD = diff < 0f ? -diff : diff;
                float denom = MaxF(4f, FX.Mul(0.08f, mhp));
                float rawP = FX.Div(-absD, denom);
                float clampedP = rawP < -6f ? -6f : (rawP > -0.15f ? -0.15f : rawP);
                sWF[f + 19] = FX.Mul(clampedP, pScale);
            }
        }
    }
}
