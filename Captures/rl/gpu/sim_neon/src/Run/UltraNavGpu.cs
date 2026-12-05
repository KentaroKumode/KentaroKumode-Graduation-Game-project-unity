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

        /// <summary>
        /// lane 0 専用・スタックコピー 0 バイト (ref runs[runSlot] 直読み・Local アドレス空間関数との共有ゼロ)。
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int DecideNav(ArrayView<RunSt> runs, ArrayView<int> RT, NavUltraCtx nu, int runSlot, int totalCands, int superBestIdx)
        {
            ref RunSt s = ref runs[runSlot];
            int fo = runSlot * UltraGpu.FStride;
            int uo = runSlot * UltraGpu.UStride;
            int stOff = fo + UltraGpu.FS_St;
            int ownOff = uo + UltraGpu.US_Own;
            int cidOff = uo + UltraGpu.US_Cid;
            int cfBase = fo + UltraGpu.FS_Cf;
            int lgOff = fo + UltraGpu.FS_Lg;
            int wkOff = fo + UltraGpu.FS_Work;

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

            // Count axes in a single pass over fx (0 stack allocation)
            for (int a = 1; a <= 8; a++)
            {
                int cnt = 0;
                for (int k = 0; k < sNfx; k++)
                {
                    int id = ReadFxGlobal(ref s, k);
                    if (id > 0 && RT[oItems + id * RTI.ItemStride + RTI.IF_Axis] == a) cnt++;
                }
                bool locked = false;
                for (int lk = 0; lk < sLockCnt; lk++)
                    if (((sLocked >> (lk * 8)) & 0xFFU) == (uint)a) { locked = true; break; }
                nu.F[stOff + 9 + a] = cnt / 10f;
                nu.F[stOff + 17 + a] = locked ? 1f : 0f;
            }
            int wFam = wid > 0 ? RT[oItems + wid * RTI.ItemStride + RTI.IF_WpnFam] : 0;
            int wRar = wid > 0 ? RT[oItems + wid * RTI.ItemStride + RTI.IF_Rarity] : 0;
            nu.F[stOff + 26] = wFam * 0.25f;
            nu.F[stOff + 27] = (wPlus + wRar) / 5f;

            int oPass = nu.UT[UTI.O_ItemPassIdx];
            int nOwned = 0, over = 0;
            for (int k = 0; k < sNfx; k++)
            {
                int id = ReadFxGlobal(ref s, k);
                if (id <= 0) continue;
                int idx = nu.UT[oPass + id];
                if (idx <= 0) continue;
                if (nOwned < UltraGpu.MaxOwned) nu.U16[ownOff + nOwned++] = (ushort)idx;
                else over |= UltraGpu.FlagOwnedOver;
            }

            // Private forward pass (candId == 0 always; avoids sharing EvalLogits IR with ShopWQ)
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
            for (int ci = 0; ci < totalCands; ci++)
            {
                int cf = cfBase + ci * UWI.Mcd;
                float rawLogit = nu.NW[UWI.O_Sc2B];
                for (int r = 0; r < UWI.H; r++)
                {
                    float acc = nu.NW[UWI.O_Sc0B + r];
                    int row = UWI.O_Sc0W + r * UWI.ScIn;
                    for (int c = 0; c < UWI.H; c++) acc += nu.NW[row + c] * nu.F[eBuf + c];
                    int mBase = row + UWI.H + UWI.Emb;
                    for (int j = 0; j < UWI.Mcd; j++) acc += nu.NW[mBase + j] * nu.F[cf + j];
                    rawLogit += nu.NW[UWI.O_Sc2W + r] * UltraMath.TanhF(acc);
                }
                nu.F[lgOff + ci] = nu.F[cf + 19] + rawLogit;
            }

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
                int ps = nu.BR.Length > 1 ? nu.BR[runSlot * UltraGpu.BrW + UltraGpu.BR_PSalt] : 0;
                int seed = unchecked(nu.RunIdx[runSlot] * 7919 + sDepth * 65537 + decSeq * 257 + nu.wver * 104729 + 77777 + ps * 15485863);
                CompatPrng np = default;
                CompatPrng.Init(ref np, seed);
                double uDraw = CompatPrng.NextDouble(ref np) * z, cAcc = 0.0;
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
    }
}
