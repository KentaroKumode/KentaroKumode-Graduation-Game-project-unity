using System;
using System.Runtime.CompilerServices;
using ILGPU;

namespace GpuSim
{
    public struct NavUltraCtx
    {
        public ArrayView<float> NW, F;
        public ArrayView<ushort> U16;
        public ArrayView<double> Pr;
        public ArrayView<int> UT, NS, RunIdx, BR, PL;
        public ArrayView<ulong> PC;
        public long plCap;
        public int mode, scope, wver;
    }

    public static class UltraNavGpu
    {
        public const int MaxNavCands = 22;
        public static int ActiveMaxCands(int scope) => (scope & 1) != 0 ? 22 : 11;
        public const int PortNav = 0;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int ReadConsGlobal(ref RunSt s, int cid)
        {
            int sh = (cid & 7) << 3;
            ulong w = (cid >> 3) switch { 0 => s.cons0, 1 => s.cons1, 2 => s.cons2, _ => s.cons3 };
            return (int)((w >> sh) & 0xFFUL);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int ReadFxGlobal(ref RunSt s, int k)
        {
            int sh = (k & 3) << 4;
            ulong w = (k >> 2) switch
            {
                0 => s.fx0, 1 => s.fx1, 2 => s.fx2, 3 => s.fx3,
                4 => s.fx4, 5 => s.fx5, 6 => s.fx6, 7 => s.fx7,
                8 => s.fx8, 9 => s.fx9, 10 => s.fx10, 11 => s.fx11,
                12 => s.fx12, 13 => s.fx13, 14 => s.fx14, 15 => s.fx15,
                16 => s.fx16, 17 => s.fx17, 18 => s.fx18, _ => s.fx19
            };
            return (int)((w >> sh) & 0xFFFFUL);
        }

        const int SN_Enc = 0;                                         // 92
        const int SN_H1  = SN_Enc + UWI.EncIn;                        // 92..219 (128)
        const int SN_E   = SN_H1 + UWI.H;                             // 220..347 (128)
        const int SN_Cf4 = 0;                                         // 0..79 (4 * 20・Enc2 完了後に再利用)
        const int SN_T4  = SN_Cf4 + 4 * UWI.Mcd;                      // 80..591 (4 * 128 = 512 <= 720 floats)

        /// <summary>CompatPrng.Init + NextDouble 1 回分を共有メモリー sBuf[0..55] で実行 (.local スタック 232B と 28-way switch を完全排除)。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        static double SampleCompatFirstDouble(int seed, ArrayView<int> sBuf)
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

        /// <summary>lane 0: 局面特徴 (28) と所持トークン列を 1 パスで構築する (スタック退避ゼロ)。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void PrepNavState(ArrayView<RunSt> runs, ArrayView<int> RT, NavUltraCtx nu, int runSlot, out int nOwned, out int over)
        {
            ref RunSt s = ref runs[runSlot];
            int stOff = runSlot * UltraGpu.FStride + UltraGpu.FS_St;
            int ownOff = runSlot * UltraGpu.UStride + UltraGpu.US_Own;

            int oItems = RT[RTI.O_Items];
            int nConsTot = 0, nConsTypes = RT[RTI.N_Cons];
            for (int c = 0; c < nConsTypes; c++) nConsTot += ReadConsGlobal(ref s, c);
            int sDepth = s.depth, sPhp = s.php, sPmax = s.pmax, sProv = s.provision, sProvCap = s.provisionCap;
            int sCoins = s.coins, sWMat = s.weaponMaterials, sNfx = s.nfx, sJunk = s.junk.n, sDeckCnt = s.deckCount;
            int sLockCnt = s.lockCount; uint sLocked = s.lockedAxes;
            int wid = s.equippedWeaponId, wPlus = s.weaponPlus;

            int pm1 = sPmax > 1 ? sPmax : 1;
            int pc1 = sProvCap > 1 ? sProvCap : 1;
            int cClamped = sCoins > 0 ? sCoins : 0;
            nu.F[stOff + 0] = sDepth / 8f;
            nu.F[stOff + 1] = sPhp / (float)pm1;
            nu.F[stOff + 2] = sPmax / 100f;
            nu.F[stOff + 3] = sProv / (float)pc1;
            nu.F[stOff + 4] = (cClamped < nu.UT[UTI.C_LogN]
                ? Interop.IntAsFloat((uint)nu.UT[nu.UT[UTI.O_LogTab] + cClamped])
                : (float)UltraMath.LogD(1 + cClamped)) / 6f;
            nu.F[stOff + 5] = sWMat / 20f;
            nu.F[stOff + 6] = (sNfx + sJunk) / 25f;
            nu.F[stOff + 7] = nConsTot / 10f;
            nu.F[stOff + 8] = sDeckCnt / 15f;
            nu.F[stOff + 9] = sLockCnt / 4f;

            // Single pass over s.fx for both 8-axis counts and owned token IDs (9x fewer global reads)
            int c1 = 0, c2 = 0, c3 = 0, c4 = 0, c5 = 0, c6 = 0, c7 = 0, c8 = 0;
            int oPass = nu.UT[UTI.O_ItemPassIdx];
            nOwned = 0; over = 0;
            for (int k = 0; k < sNfx; k++)
            {
                int id = ReadFxGlobal(ref s, k);
                if (id <= 0) continue;
                switch (RT[oItems + id * RTI.ItemStride + RTI.IF_Axis])
                {
                    case 1: c1++; break; case 2: c2++; break; case 3: c3++; break; case 4: c4++; break;
                    case 5: c5++; break; case 6: c6++; break; case 7: c7++; break; case 8: c8++; break;
                }
                int idx = nu.UT[oPass + id];
                if (idx <= 0) continue;
                if (nOwned < UltraGpu.MaxOwned) nu.U16[ownOff + nOwned++] = (ushort)idx;
                else over |= UltraGpu.FlagOwnedOver;
            }
            if (s.chal.diff != 0 && (nu.scope & 16) != 0)
            {
                for (int si = 0; si < Chal.SinCount; si++)
                    if (Chal.HasSin(s.chal.sinBits, si))
                    {
                        if (nOwned < UltraGpu.MaxOwned) nu.U16[ownOff + nOwned++] = (ushort)Chal.SinTokenOf(si);
                        else over |= UltraGpu.FlagOwnedOver;
                    }
                if (Chal.HasAnyTier3Debuff(s.chal.debT))
                {
                    if (nOwned < UltraGpu.MaxOwned) nu.U16[ownOff + nOwned++] = AWI.TokChalTier3;
                    else over |= UltraGpu.FlagOwnedOver;
                }
            }
            nu.F[stOff + 10] = c1 / 10f; nu.F[stOff + 11] = c2 / 10f; nu.F[stOff + 12] = c3 / 10f; nu.F[stOff + 13] = c4 / 10f;
            nu.F[stOff + 14] = c5 / 10f; nu.F[stOff + 15] = c6 / 10f; nu.F[stOff + 16] = c7 / 10f; nu.F[stOff + 17] = c8 / 10f;
            for (int a = 1; a <= 8; a++)
            {
                bool locked = false;
                for (int lk = 0; lk < sLockCnt; lk++)
                    if (((sLocked >> (lk * 8)) & 0xFFU) == (uint)a) { locked = true; break; }
                nu.F[stOff + 17 + a] = locked ? 1f : 0f;
            }
            int wFam = wid > 0 ? RT[oItems + wid * RTI.ItemStride + RTI.IF_WpnFam] : 0;
            int wRar = wid > 0 ? RT[oItems + wid * RTI.ItemStride + RTI.IF_Rarity] : 0;
            nu.F[stOff + 26] = wFam * 0.25f;
            nu.F[stOff + 27] = (wPlus + wRar) / 5f;
        }

        /// <summary>32 レーン協調 UNAV 前向き計算 (共有メモリー sW >= 592 floats を再利用・演算順 1 ビット完全一致)。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void ForwardNavWarp(ArrayView<float> NW, ArrayView<float> F, int fo, ArrayView<ushort> U16, int uo,
            int nOwned, int totalCands, ArrayView<float> sW, int lane)
        {
            if (totalCands <= 0) return;
            int stOff = fo + UltraGpu.FS_St;
            int ownOff = uo + UltraGpu.US_Own;
            int cfBase = fo + UltraGpu.FS_Cf;
            int lgOff = fo + UltraGpu.FS_Lg;

            if (lane < UWI.Msd) sW[SN_Enc + lane] = F[stOff + lane];
            {
                int j = lane;
                float sum = 0f, mx = 0f;
                int oCnt = 0;
                if (nOwned > 0)
                {
                    mx = float.NegativeInfinity;
                    for (int k = 0; k < nOwned; k++)
                    {
                        int oid = U16[ownOff + k];
                        if (oid <= 0 || oid >= UWI.Vocab) continue;
                        float v = NW[UWI.O_ItemEmb + oid * UWI.Emb + j];
                        sum += v;
                        if (v > mx) mx = v;
                        oCnt++;
                    }
                }
                if (oCnt > 0) { float inv = 1f / oCnt; sum *= inv; }
                else mx = 0f;
                sW[SN_Enc + UWI.Msd + j] = sum;
                sW[SN_Enc + UWI.Msd + UWI.Emb + j] = mx;
            }
            UltraGpu.WSync();

            for (int r = lane; r < UWI.H; r += 32)
            {
                float acc = NW[UWI.O_Enc0B + r];
                int row = UWI.O_Enc0W + r * UWI.EncIn;
                for (int c = 0; c < UWI.EncIn; c++) acc += NW[row + c] * sW[SN_Enc + c];
                sW[SN_H1 + r] = UltraMath.TanhF(acc);
            }
            UltraGpu.WSync();

            for (int r = lane; r < UWI.H; r += 32)
            {
                float acc = NW[UWI.O_Enc2B + r];
                int row = UWI.O_Enc2W + r * UWI.H;
                for (int c = 0; c < UWI.H; c++) acc += NW[row + c] * sW[SN_H1 + c];
                sW[SN_E + r] = UltraMath.TanhF(acc);
            }
            UltraGpu.WSync();

            // Hoist candidate-invariant Sc0 trunk prefix (c = 0..127; cid == 0 always so Emb cols 128..159 are 0)
            float ub0 = NW[UWI.O_Sc0B + lane], ub1 = NW[UWI.O_Sc0B + lane + 32], ub2 = NW[UWI.O_Sc0B + lane + 64], ub3 = NW[UWI.O_Sc0B + lane + 96];
            {
                int ur0 = UWI.O_Sc0W + lane * UWI.ScIn;
                int ur1 = ur0 + 32 * UWI.ScIn, ur2 = ur0 + 64 * UWI.ScIn, ur3 = ur0 + 96 * UWI.ScIn;
                for (int c = 0; c < UWI.H; c++)
                {
                    float x = sW[SN_E + c];
                    ub0 += NW[ur0 + c] * x;
                    ub1 += NW[ur1 + c] * x;
                    ub2 += NW[ur2 + c] * x;
                    ub3 += NW[ur3 + c] * x;
                }
            }
            UltraGpu.WSync();

            // 4-candidate tiled Mcd (20 cols) projection + parallel Sc2
            for (int ci = 0; ci < totalCands; ci += 4)
            {
                int bCnt = totalCands - ci;
                if (bCnt > 4) bCnt = 4;

                if (lane < UWI.Mcd)
                {
                    for (int b = 0; b < bCnt; b++)
                        sW[SN_Cf4 + b * UWI.Mcd + lane] = F[cfBase + (ci + b) * UWI.Mcd + lane];
                }
                UltraGpu.WSync();

                int c0 = SN_Cf4;
                int c1 = bCnt > 1 ? SN_Cf4 + UWI.Mcd : c0;
                int c2 = bCnt > 2 ? SN_Cf4 + 2 * UWI.Mcd : c0;
                int c3 = bCnt > 3 ? SN_Cf4 + 3 * UWI.Mcd : c0;
                for (int rk = 0; rk < 4; rk++)
                {
                    int r = lane + (rk << 5);
                    float baseAcc = rk == 0 ? ub0 : rk == 1 ? ub1 : rk == 2 ? ub2 : ub3;
                    float a0 = baseAcc, a1 = baseAcc, a2 = baseAcc, a3 = baseAcc;
                    int mBase = UWI.O_Sc0W + r * UWI.ScIn + UWI.H + UWI.Emb;
                    for (int j = 0; j < UWI.Mcd; j++)
                    {
                        float w = NW[mBase + j];
                        a0 += w * sW[c0 + j];
                        a1 += w * sW[c1 + j];
                        a2 += w * sW[c2 + j];
                        a3 += w * sW[c3 + j];
                    }
                    sW[SN_T4 + r] = UltraMath.TanhF(a0);
                    if (bCnt > 1) sW[SN_T4 + UWI.H + r] = UltraMath.TanhF(a1);
                    if (bCnt > 2) sW[SN_T4 + 2 * UWI.H + r] = UltraMath.TanhF(a2);
                    if (bCnt > 3) sW[SN_T4 + 3 * UWI.H + r] = UltraMath.TanhF(a3);
                }
                UltraGpu.WSync();

                if (lane < bCnt)
                {
                    float rawLogit = NW[UWI.O_Sc2B];
                    int tOff = SN_T4 + lane * UWI.H;
                    for (int r = 0; r < UWI.H; r++) rawLogit += NW[UWI.O_Sc2W + r] * sW[tOff + r];
                    F[lgOff + ci + lane] = F[cfBase + (ci + lane) * UWI.Mcd + 19] + rawLogit;
                }
                if (ci + 4 < totalCands) UltraGpu.WSync();
            }
        }

        /// <summary>lane 0: ForwardNavWarp で計算済みのロジットから手を選び、必要なら GTRJ v2 レコードを書き出す。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int SelectNavPick(ArrayView<RunSt> runs, NavUltraCtx nu, int runSlot, int totalCands, int superBestIdx,
            int nOwned, int over, ArrayView<int> sScratch56)
        {
            int fo = runSlot * UltraGpu.FStride;
            int uo = runSlot * UltraGpu.UStride;
            int stOff = fo + UltraGpu.FS_St;
            int ownOff = uo + UltraGpu.US_Own;
            int cfBase = fo + UltraGpu.FS_Cf;
            int lgOff = fo + UltraGpu.FS_Lg;
            int so = runSlot * UltraGpu.SStride;
            int decSeq = nu.NS[so + UltraGpu.SS_Dec];

            double mxL = double.NegativeInfinity;
            for (int i = 0; i < totalCands; i++) if (nu.F[lgOff + i] > mxL) mxL = nu.F[lgOff + i];
            int prOff = runSlot * UltraGpu.MaxCands;
            double z = 0.0;
            for (int i = 0; i < totalCands; i++)
            {
                double pr = UltraMath.ExpD((double)nu.F[lgOff + i] - mxL);
                nu.Pr[prOff + i] = pr;
                z += pr;
            }

            int pick = 0;
            if (nu.mode == 1)
            {
                for (int i = 1; i < totalCands; i++)
                    if (nu.F[lgOff + i] > nu.F[lgOff + pick]) pick = i;
            }
            else
            {
                int sDepth = runs[runSlot].depth;
                int ps = nu.BR.Length > 1 ? nu.BR[runSlot * UltraGpu.BrW + UltraGpu.BR_PSalt] : 0;
                int seed = unchecked(nu.RunIdx[runSlot] * 7919 + sDepth * 65537 + decSeq * 257 + nu.wver * 104729 + 77777 + ps * 15485863);
                double uDraw = SampleCompatFirstDouble(seed, sScratch56) * z, cAcc = 0.0;
                pick = totalCands - 1;
                for (int i = 0; i < totalCands; i++)
                {
                    cAcc += nu.Pr[prOff + i];
                    if (uDraw < cAcc) { pick = i; break; }
                }
            }

            if (nu.plCap > 0)
            {
                float lp = (float)UltraMath.LogD(nu.Pr[prOff + pick] / z);
                int fl = nu.NS[so + UltraGpu.SS_Flags] | over;
                int words = UltraGpu.PL_Head + UWI.Msd + totalCands * UWI.Mcd + ((nOwned + totalCands + 1) >> 1);
                ulong uoff = Atomic.Add(ref nu.PC[0], (ulong)words);
                if (uoff + (ulong)words <= (ulong)nu.plCap)
                {
                    long off = (long)uoff;
                    nu.PL[off + UltraGpu.PL_Run] = runSlot;
                    nu.PL[off + UltraGpu.PL_Dec] = decSeq;
                    nu.PL[off + UltraGpu.PL_Sizes] = nOwned | (totalCands << 8) | (PortNav << 16);
                    nu.PL[off + UltraGpu.PL_Act] = pick;
                    nu.PL[off + UltraGpu.PL_Bot] = superBestIdx;
                    nu.PL[off + UltraGpu.PL_Lp] = (int)Interop.FloatAsInt(lp);
                    long w = off + UltraGpu.PL_Head;
                    for (int k = 0; k < UWI.Msd; k++) nu.PL[w++] = (int)Interop.FloatAsInt(nu.F[stOff + k]);
                    for (int k = 0; k < totalCands * UWI.Mcd; k++) nu.PL[w++] = (int)Interop.FloatAsInt(nu.F[cfBase + k]);
                    int nid = nOwned + totalCands;
                    for (int k = 0; k < nid; k += 2)
                    {
                        int a0 = k < nOwned ? nu.U16[ownOff + k] : 0;
                        int k1 = k + 1;
                        int a1 = k1 >= nid ? 0 : k1 < nOwned ? nu.U16[ownOff + k1] : 0;
                        nu.PL[w++] = (a0 & 0xFFFF) | (a1 << 16);
                    }
                }
                else
                {
                    if (uoff < (ulong)nu.plCap) nu.PL[(long)uoff + UltraGpu.PL_Run] = -1;
                    fl |= UltraGpu.FlagDecOver;
                }
                nu.NS[so + UltraGpu.SS_Flags] = fl;
            }
            nu.NS[so + UltraGpu.SS_Dec] = decSeq + 1;
            return pick;
        }

        /// <summary>
        /// lane 0 単独互換エントリ (外部呼び出し互換用・内部も 1 パス軸数え + Sc0 幹事前保持で高速化)。
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int DecideNav(ArrayView<RunSt> runs, ArrayView<int> RT, NavUltraCtx nu, int runSlot, int totalCands, int superBestIdx)
        {
            PrepNavState(runs, RT, nu, runSlot, out int nOwned, out int over);
            int fo = runSlot * UltraGpu.FStride;
            int uo = runSlot * UltraGpu.UStride;
            int stOff = fo + UltraGpu.FS_St;
            int ownOff = uo + UltraGpu.US_Own;
            int cfBase = fo + UltraGpu.FS_Cf;
            int lgOff = fo + UltraGpu.FS_Lg;
            int wkOff = fo + UltraGpu.FS_Work;

            int encIn = wkOff;
            int h1 = encIn + UWI.EncIn;
            int eBuf = h1 + UWI.H;
            for (int i = 0; i < UWI.Msd; i++) nu.F[encIn + i] = nu.F[stOff + i];
            for (int j = 0; j < UWI.Emb; j++) nu.F[encIn + UWI.Msd + j] = 0f;
            int oCnt = 0;
            if (nOwned > 0)
            {
                for (int j = 0; j < UWI.Emb; j++) nu.F[encIn + UWI.Msd + UWI.Emb + j] = float.NegativeInfinity;
                for (int k = 0; k < nOwned; k++)
                {
                    int oid = nu.U16[ownOff + k];
                    if (oid <= 0 || oid >= UWI.Vocab) continue;
                    int off = UWI.O_ItemEmb + oid * UWI.Emb;
                    for (int j = 0; j < UWI.Emb; j++)
                    {
                        float v = nu.NW[off + j];
                        nu.F[encIn + UWI.Msd + j] += v;
                        if (v > nu.F[encIn + UWI.Msd + UWI.Emb + j]) nu.F[encIn + UWI.Msd + UWI.Emb + j] = v;
                    }
                    oCnt++;
                }
            }
            if (oCnt > 0)
            {
                float inv = 1f / oCnt;
                for (int j = 0; j < UWI.Emb; j++) nu.F[encIn + UWI.Msd + j] *= inv;
            }
            else
            {
                for (int j = 0; j < UWI.Emb; j++) nu.F[encIn + UWI.Msd + UWI.Emb + j] = 0f;
            }
            for (int r = 0; r < UWI.H; r++)
            {
                float acc = nu.NW[UWI.O_Enc0B + r];
                int row = UWI.O_Enc0W + r * UWI.EncIn;
                for (int c = 0; c < UWI.EncIn; c++) acc += nu.NW[row + c] * nu.F[encIn + c];
                nu.F[h1 + r] = UltraMath.TanhF(acc);
            }
            for (int r = 0; r < UWI.H; r++)
            {
                float acc = nu.NW[UWI.O_Enc2B + r];
                int row = UWI.O_Enc2W + r * UWI.H;
                for (int c = 0; c < UWI.H; c++) acc += nu.NW[row + c] * nu.F[h1 + c];
                nu.F[eBuf + r] = UltraMath.TanhF(acc);
            }
            for (int r = 0; r < UWI.H; r++)
            {
                float acc = nu.NW[UWI.O_Sc0B + r];
                int row = UWI.O_Sc0W + r * UWI.ScIn;
                for (int c = 0; c < UWI.H; c++) acc += nu.NW[row + c] * nu.F[eBuf + c];
                nu.F[h1 + r] = acc;
            }
            for (int ci = 0; ci < totalCands; ci++)
            {
                int cf = cfBase + ci * UWI.Mcd;
                float rawLogit = nu.NW[UWI.O_Sc2B];
                for (int r = 0; r < UWI.H; r++)
                {
                    float acc = nu.F[h1 + r];
                    int mBase = UWI.O_Sc0W + r * UWI.ScIn + UWI.H + UWI.Emb;
                    for (int j = 0; j < UWI.Mcd; j++) acc += nu.NW[mBase + j] * nu.F[cf + j];
                    rawLogit += nu.NW[UWI.O_Sc2W + r] * UltraMath.TanhF(acc);
                }
                nu.F[lgOff + ci] = nu.F[cf + 19] + rawLogit;
            }
            return SelectNavPick(runs, nu, runSlot, totalCands, superBestIdx, nOwned, over, nu.F.SubView(wkOff, 56).Cast<int>());
        }
    }
}
