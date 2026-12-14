// A-3 Split-Phase Non-Combat GPU Accelerator (SplitShop UMAC+UATT cuBLAS + SplitNav Parallel DFS & UNAV cuBLAS).
// Default (GPUSIM_SPLIT_WORLD=0 / unset): completely bypassed -> 100% 1-bit parity with sim_neon.
// GPUSIM_SPLIT_WORLD=fp32 (or 1): cuBLAS CUBLAS_COMPUTE_32F (exact FP32) on dedicated "world" CuBlasHandle.
// GPUSIM_SPLIT_WORLD=tf32: cuBLAS CUBLAS_COMPUTE_32F_FAST_TF32 (Ada/Blackwell TensorCore).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using AutoTest;
using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.Cuda;
using MapSystem;
using MapSystem.FreeMove;

namespace GpuSim
{
    public enum SplitWorldMode
    {
        Off = 0,
        Fp32 = 1,
        Tf32 = 2,
    }

    public static class SplitWorld
    {
        // =====================================================================
        //  Constants & Capacity Caps
        // =====================================================================
        const int MaxWorldChunk = 4096;
        const int ExitPerSlot = 10 * NavWarp.ExitSlots;                       // 600 (10 cands x 60 slots)
        const int UmacTailCols = UWI.Emb + UWI.Mcd;                           // 52
        const int UattTailCols = AWI.D + AWI.Mcd + AWI.D + AWI.Heads * 2;     // 164 (first 84 = CqIn)

        // Shared counter slots (dCnt[0..15])
        const int C_ShopAct   = 0;
        const int C_ShopCands = 1;
        const int C_NavMacro  = 2;
        const int C_NavSvTab  = 3;
        const int C_NavDfs    = 4;
        const int C_UnavB     = 5;
        const int C_UnavC     = 6;
        const int C_Count     = 8;

        // =====================================================================
        //  Environment & Availability Helpers
        // =====================================================================
        public static SplitWorldMode ParseMode()
        {
            string raw = Environment.GetEnvironmentVariable("GPUSIM_SPLIT_WORLD");
            if (string.IsNullOrWhiteSpace(raw)) return SplitWorldMode.Off;
            string s = raw.Trim().ToLowerInvariant();
            if (s == "0" || s == "off" || s == "false" || s == "none") return SplitWorldMode.Off;
            if (s == "1" || s == "fp32" || s == "f32" || s == "true") return SplitWorldMode.Fp32;
            if (s == "tf32" || s == "tensor" || s == "tensorcore" || s == "2") return SplitWorldMode.Tf32;
            return SplitWorldMode.Off;
        }

        public static bool ShouldHandle(Accelerator acc, bool ul)
        {
            if (ParseMode() == SplitWorldMode.Off) return false;
            if (!ul) return false;
            if (!(acc is CudaAccelerator)) return false;
            return CuBlasNative.IsAvailable;
        }

        public static string StatusSummary()
        {
            var m = ParseMode();
            if (m == SplitWorldMode.Off) return "off";
            if (!CuBlasNative.IsAvailable) return $"{m} (fallback: cuBLAS unavailable)";
            return m == SplitWorldMode.Tf32
                ? $"tf32 (cuBLAS TensorCore: {CuBlasNative.LoadedPath})"
                : $"fp32 (cuBLAS: {CuBlasNative.LoadedPath})";
        }

        // =====================================================================
        //  Data Structs (unmanaged, ILGPU-safe)
        // =====================================================================
        public struct ShopSlot
        {
            public int RunIdx;
            public int Step;
            public int MatBuys;
            public int TermRemoved;
            public int NOwn;
            public int Nc;
            public int BestIdx;
            public int Over;
            public int CandOff;
            public int Focus;
            public int Active;
        }

        public struct ShopBufs
        {
            public ArrayView<ShopSlot> Slots;
            public ArrayView<int> QA, QB, Cnt;
            public ArrayView<int> CandRun, CandCi;
            public ArrayView<int> UattOwnIds, UattOwnCnt;
            public ArrayView<float> UmacEncIn, UmacH1, UmacE, UmacUbase, UmacCandTail, UmacTtail, BaseLogit;
            public ArrayView<float> UattState, UattQSt, UattEncIn, UattHA0, UattHSt, UattQCtx, UattABase;
            public ArrayView<float> UattScTail, UattQCand, UattSA0, UattSA1;
        }

        public struct NavJob
        {
            public int RunIdx, Active, Kind, MacroMode, NavOn;
            public int bL, eL, nL, at, goal, nc, nShops, layer, canPrune, shopMask;
            public int freeSupply, pmax, php, provCap, vane, toilDown, weaponMats, toil0;
            public float exit0, carry0, reserve, carryW, shopCoef, goldPerStepB, tailB;
            public ulong rev0, rAct;
            public MacroSim start0;
            public SvSt sv;
            public Nav.StormCtx ctx;
            public NavSt ns;
            public int Target, SafeFirstStep;
            public int TotalCands, SupBestIdx, NOwn, NavOver;
            public int UnavBIdx, UnavCOff;
        }

        public struct NavDfsTask
        {
            public int Slot, I0, I1, P;
            public float InitBest, Acc1;
            public MacroSim S1;
        }

        public struct NavBufs
        {
            public ArrayView<NavJob> Jobs;
            public ArrayView<int> QMacro, QSvTab, Cnt;
            public ArrayView<byte> Cand, CandTy, Exh, Svc, Shops, D0Ok, Next;
            public ArrayView<sbyte> ShopCi;
            public ArrayView<float> Ub, D0Acc, PairBest;
            public ArrayView<double> Look, ExitHp, ExitVar;
            public ArrayView<ulong> Smask;
            public ArrayView<MacroSim> D0Sim;
            public ArrayView<int> SharedBest, TmpI, CandTgt, CandSafe;
            public ArrayView<NavDfsTask> DfsTasks;
            public ArrayView<int> UnavSlot, UnavCandB, UnavCandCi;
            public ArrayView<float> UnavEncIn, UnavH1, UnavE, UnavUbase, UnavCandFeat, UnavTtail;
        }

        // =====================================================================
        //  ShopBot Pure Device Helpers (mirroring ShopBot.cs verbatim)
        // =====================================================================
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float Sf(ArrayView<int> ST, int i) => Interop.IntAsFloat((uint)ST[i]);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int DieDelta(ref RunSt s, int die, ArrayView<int> RT, ArrayView<int> ST)
            => ST[ST[SBI.H_ODieDelta] + s.equippedDiceId * RT[RTI.N_Dice] + die];

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool CanSpendMaterials(ref RunSt s, ArrayView<int> RT)
        {
            if (RunFlow.WeaponUpgradeCost(ref s, RT) != int.MaxValue) return true;
            for (int i = 0; i < s.deckCount; i++)
                if ((RT[RT[RTI.O_Terms] + RunStOps.GetDeck(ref s, i) * RTI.TermStride + RTI.TF_Flags] & RTI.TFlagCanUp) != 0) return true;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int AxisFocus(ref RunSt s, int need, ArrayView<int> RT)
        {
            if (s.coins < need + ShopGpu.AxisRerollSurchargeFor(ref s, RT)) return 0;
            if (s.shop.freeRerollUsed == 0 && RunStOps.Owns(ref s, RT[RTI.ID_MacroLetter])) return 0;
            int best = 0, bestD = 0;
            for (int i = 0; i < s.lockCount; i++)
            {
                int ax = RunStOps.GetLockedAxis(ref s, i);
                int d = LootPool.CountAxisOwned(ref s, ax, RT);
                if (d > bestD) { bestD = d; best = ax; }
            }
            return bestD >= 3 ? best : 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool ShopBuy(ref RunSt s, int slotIdx, ArrayView<int> RT, ArrayView<int> ST)
        {
            ulong v = ShopGpu.GetSlotRaw(ref s.shop, slotIdx);
            if (ShopGpu.SlotSold(v) || ShopGpu.EffectiveSlotPrice(ref s, slotIdx, RT) > s.coins) return false;
            int before = s.coins;
            ShopGpu.TryBuy(ref s, slotIdx, RT);
            if (ShopGpu.SlotKind(v) == ShopGpu.KindMaterial) return s.coins < before;
            return ShopGpu.SlotSold(ShopGpu.GetSlotRaw(ref s.shop, slotIdx));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void CloseShopRun(ref RunSt s, ArrayView<int> RT, ArrayView<int> stat, int runIdx)
        {
            ShopGpu.Close(ref s, RT);
            s.shop = default;
            int next = Drv.ANone;
            if (s.phase != RunPhase.MapNavigation) next = Drv.Stop(ref s, Drv.SShop, s.phase);
            s.drv.act = Drv.AfterAct(ref s, next);
            stat[runIdx] = Drv.BackStat(ref s);
        }

        // =====================================================================
        //  SPLIT-SHOP KERNELS (flags=31 Active 4-Head Synapse)
        // =====================================================================
        static void KernelShopOpen(ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> qShop, int count)
        {
            int ii = Grid.IdxX * Group.DimX + Group.IdxX;
            if (ii >= count) return;
            int i = qShop[ii];
            if (t.Stat[i] != Drv.StShop) return;
            ref RunSt s = ref runs[i];
            if (s.drv.act != Drv.AOpenShop) return;
            ShopGpu.OpenShop(ref s, t.RT, t.RK);
            DiagGpu.RecordShopShelf(ref s, t.RT, t.Diag, 0, 0, true);
            s.drv.act = Drv.AfterAct(ref s, Drv.ANone);
            t.Stat[i] = Drv.BackStat(ref s);
        }

        static void KernelShopInitSlots(ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> qShop, int count, ShopBufs sb)
        {
            int ii = Grid.IdxX * Group.DimX + Group.IdxX;
            if (ii >= count) return;
            int i = qShop[ii];
            if (t.Stat[i] != Drv.StShop) return;
            if (runs[i].drv.act != Drv.AShop) return;
            int slot = Atomic.Add(ref sb.Cnt[C_ShopAct], 1);
            sb.Slots[slot] = new ShopSlot { RunIdx = i, Step = 0, MatBuys = 0, TermRemoved = 0, Active = 1 };
            sb.QA[slot] = slot;
        }

        /// <summary>1 thread/run (128 thr/blk, NO UMAC/UATT bloat): builds exact ShopBot.UltraShop candidates.</summary>
        static void KernelShopPrepStep(ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> qAct, int activeCnt, ShopBufs sb)
        {
            int bi = Grid.IdxX * Group.DimX + Group.IdxX;
            if (bi >= activeCnt) return;
            int slot = qAct[bi];
            ShopSlot st = sb.Slots[slot];
            int i = st.RunIdx;
            ref RunSt s = ref runs[i];
            var RT = t.RT; var PT = t.PT; var ST = t.ST;
            UltraCtx u = t.U; u.i = i;
            int fo = i * UltraGpu.FStride;
            int oItems = RT[RTI.O_Items], oCons = RT[RTI.O_Cons], oDice = RT[RTI.O_Dice];
            int nCons = RT[RTI.N_Cons];
            int oPassIdx = u.UT[UTI.O_ItemPassIdx], oConsTok = u.UT[UTI.O_ConsTokIdx], oDieTok = u.UT[UTI.O_DieTokIdx];
            int rrCap = u.UT[UTI.C_RerollCap];
            int matBuys = st.MatBuys;
            bool termRemoved = st.TermRemoved != 0;

            int over = 0;
            int nOwn = UltraGpu.PutState(ref s, RT, u, i, ref over);
            int affordable = s.coins;
            float affDen = affordable > 1 ? (float)affordable : 1f;
            float rrNorm = s.shop.rerollCount / 5f;

            int healCount = 0;
            for (int c = 0; c < nCons; c++)
                if (RT[oCons + c * RTI.ConsStride + RTI.CF_Fam] == 1) healCount += RunStOps.GetCons(ref s, c);
            int wantHeals = s.depth >= 5 ? 3 : 2;
            int upgCost = RunFlow.WeaponUpgradeCost(ref s, RT);
            bool canSpendMat = CanSpendMaterials(ref s, RT);

            int nc = 0, bestIdx = -1; float bestH = float.NegativeInfinity;
            for (int k = 0; k < s.shop.slotCount; k++)
            {
                ulong v = ShopGpu.GetSlotRaw(ref s.shop, k);
                if (ShopGpu.SlotSold(v)) continue;
                int price = ShopGpu.EffectiveSlotPrice(ref s, k, RT);
                if (price > affordable) continue;
                int kind = ShopGpu.SlotKind(v);
                int id = ShopGpu.SlotId(v);

                if (kind == ShopGpu.KindPassive || kind == ShopGpu.KindCons)
                {
                    if (id < 0) continue;
                    if (nc >= UltraGpu.MaxCands - 2) { over |= UltraGpu.FlagCandsOver; break; }
                    bool isPass = kind == ShopGpu.KindPassive;
                    bool isHeal = false, isTactic = false, ranked = false, inLock = false, newSlot = false;
                    float rarity = 0f, axisCnt = 0f, scoreFeat = 0f, wants = 0f, bs = 0f;
                    int tier = 0;
                    if (isPass)
                    {
                        int io = oItems + id * RTI.ItemStride;
                        int ax = RT[io + RTI.IF_Axis];
                        ranked = ax >= 1 && ax <= 8;
                        inLock = ranked && UltraGpu.IsAxisLocked(ref s, ax);
                        newSlot = ranked && !inLock && s.lockCount < ItemSystem.AxisPool.LockSlots;
                        rarity = (RT[io + RTI.IF_Rarity] + 1) / 4f;
                        if (ranked) axisCnt = LootPool.CountAxisOwned(ref s, ax, RT) / 10f;
                        bs = PassBot.BuyScore(ref s, id, RT, PT);
                        scoreFeat = FX.Div(bs, 10f);
                        wants = PassBot.WantsPassive(ref s, id, RT) ? 1f : 0f;
                    }
                    else
                    {
                        int cbo = oCons + id * RTI.ConsStride;
                        int fam = RT[cbo + RTI.CF_Fam];
                        isHeal = fam == 1; isTactic = fam == 4;
                        rarity = (RT[cbo + RTI.CF_Rarity] + 1) / 4f;
                        tier = RT[cbo + RTI.CF_Tier];
                        scoreFeat = tier / 4f;
                    }
                    bool essHeal = isHeal && healCount < wantHeals;
                    u.I[i * UltraGpu.MaxCands + nc] = k;
                    u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = (ushort)(isPass ? u.UT[oPassIdx + id] : u.UT[oConsTok + id]);
                    int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                    u.F[f + 0] = 0.25f; u.F[f + 1] = rarity; u.F[f + 2] = -price / 50f; u.F[f + 3] = ranked ? 1f : 0f; u.F[f + 4] = axisCnt;
                    u.F[f + 5] = inLock ? 1f : 0f; u.F[f + 6] = newSlot ? 1f : 0f; u.F[f + 7] = (isPass && !ranked) ? 1f : 0f; u.F[f + 8] = scoreFeat; u.F[f + 9] = 0f; u.F[f + 10] = wants;
                    u.F[f + 11] = isPass ? 0f : 0.25f; u.F[f + 12] = isHeal ? 1f : 0f; u.F[f + 13] = rrNorm;
                    u.F[f + 14] = price / affDen;
                    u.F[f + 15] = s.coins - price >= 60 ? 1f : 0f;
                    u.F[f + 16] = (!isPass && isTactic) ? 1f : 0f;
                    u.F[f + 17] = !isPass ? (healCount / 4f) : 0f;
                    u.F[f + 18] = essHeal ? 1f : 0f;
                    u.F[f + 19] = essHeal ? 4.0f : 0f;
                    float h = -100f;
                    if (essHeal) h = 50f;
                    else if (isPass && wants > 0.5f) h = FX.Add(FX.Sub(bs, FX.Mul((float)price, 0.02f)), 10f);
                    else if (!isPass && !isHeal && !isTactic && s.coins >= price + 12) h = 1f + tier;
                    if (h > bestH) { bestH = h; bestIdx = nc; }
                    nc++;
                }
                else if (kind == ShopGpu.KindDice)
                {
                    if (id < 0 || id == s.equippedDiceId) continue;
                    if (nc >= UltraGpu.MaxCands - 2) { over |= UltraGpu.FlagCandsOver; break; }
                    int synAx = ST[ST[SBI.H_ODice] + id * SBI.DStride + SBI.D_SynAx];
                    bool ranked = synAx >= 1 && synAx <= 8;
                    bool inLock = ranked && UltraGpu.IsAxisLocked(ref s, synAx);
                    float rarity = (RT[oDice + id * RTI.DieStride + RTI.DF_Rarity] + 1) / 4f;
                    float axisCnt = ranked ? LootPool.CountAxisOwned(ref s, synAx, RT) / 10f : 0f;
                    int dDelta = DieDelta(ref s, id, RT, ST);
                    float dClamped = dDelta / 3f;
                    if (dClamped < -2f) dClamped = -2f; else if (dClamped > 2f) dClamped = 2f;

                    u.I[i * UltraGpu.MaxCands + nc] = k;
                    u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = (ushort)u.UT[oDieTok + id];
                    int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                    u.F[f + 0] = 0.125f; u.F[f + 1] = rarity; u.F[f + 2] = -price / 50f; u.F[f + 3] = ranked ? 1f : 0f; u.F[f + 4] = axisCnt;
                    u.F[f + 5] = inLock ? 1f : 0f; u.F[f + 6] = 0f; u.F[f + 7] = 0f; u.F[f + 8] = dClamped; u.F[f + 9] = 0f; u.F[f + 10] = dDelta > 0 ? 1f : 0f;
                    u.F[f + 11] = 0.50f; u.F[f + 12] = 0f; u.F[f + 13] = rrNorm;
                    u.F[f + 14] = price / affDen; u.F[f + 15] = s.coins - price >= 60 ? 1f : 0f;
                    u.F[f + 16] = 0f; u.F[f + 17] = 0f; u.F[f + 18] = 0f;
                    u.F[f + 19] = dDelta > 0 ? 3.8f : -1.2f;
                    float h = dDelta > 0 ? (40f + dDelta) : -100f;
                    if (h > bestH) { bestH = h; bestIdx = nc; }
                    nc++;
                }
                else if (kind == ShopGpu.KindMaterial)
                {
                    if (!canSpendMat) continue;
                    if (nc >= UltraGpu.MaxCands - 2) { over |= UltraGpu.FlagCandsOver; break; }
                    int need1 = (upgCost > 0 && upgCost != int.MaxValue) ? (upgCost > s.weaponMaterials ? upgCost - s.weaponMaterials : 0) : 0;
                    bool essMat = need1 > 0 && matBuys < 6;
                    float needF = need1 / 5f; if (needF > 2f) needF = 2f;
                    float matF = s.weaponMaterials / 10f; if (matF > 2f) matF = 2f;

                    u.I[i * UltraGpu.MaxCands + nc] = k;
                    u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = AWI.TokShopMaterial;
                    int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                    u.F[f + 0] = 0.125f; u.F[f + 1] = 0.25f; u.F[f + 2] = -price / 50f;
                    u.F[f + 3] = 0f; u.F[f + 4] = 0f; u.F[f + 5] = 0f; u.F[f + 6] = 0f; u.F[f + 7] = 0f;
                    u.F[f + 8] = needF; u.F[f + 9] = matBuys / 6f; u.F[f + 10] = essMat ? 1f : 0f;
                    u.F[f + 11] = 0.75f; u.F[f + 12] = 0f; u.F[f + 13] = rrNorm;
                    u.F[f + 14] = price / affDen; u.F[f + 15] = s.coins - price >= 60 ? 1f : 0f;
                    u.F[f + 16] = upgCost != int.MaxValue ? 1f : 0f; u.F[f + 17] = matF; u.F[f + 18] = 0f;
                    u.F[f + 19] = essMat ? 3.9f : -1.5f;
                    float h = essMat ? 45f : -100f;
                    if (h > bestH) { bestH = h; bestIdx = nc; }
                    nc++;
                }
            }

            // unshackledFull: ProvisionPack, Lure, Sell Passives
            {
                int dDepth = s.depth < 0 ? 0 : s.depth > 8 ? 8 : s.depth;
                int packPrice = ShopGpu.ProvisionPackPrice(ref s, RT);
                if (s.shop.provLeft > 0 && s.provision < s.provisionCap && packPrice <= affordable)
                {
                    if (nc >= UltraGpu.MaxCands - 2) over |= UltraGpu.FlagCandsOver;
                    else
                    {
                        float floorEff = Sf(ST, ST[SBI.H_OProvFloor] + dDepth);
                        bool lowProv = (float)s.provision <= floorEff;
                        float provRatio = s.provisionCap > 0 ? FX.Div((float)s.provision, (float)s.provisionCap) : 1f;
                        u.I[i * UltraGpu.MaxCands + nc] = -3;
                        u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = AWI.TokShopProvPack;
                        int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                        u.F[f + 0] = 0.125f; u.F[f + 1] = 0.50f; u.F[f + 2] = -packPrice / 50f;
                        u.F[f + 3] = 0f; u.F[f + 4] = 0f; u.F[f + 5] = 0f; u.F[f + 6] = 0f; u.F[f + 7] = 0f;
                        u.F[f + 8] = provRatio; u.F[f + 9] = FX.Div(floorEff, 15f); u.F[f + 10] = lowProv ? 1f : 0f;
                        u.F[f + 11] = 0.875f; u.F[f + 12] = 0f; u.F[f + 13] = rrNorm;
                        u.F[f + 14] = packPrice / affDen; u.F[f + 15] = s.coins - packPrice >= 60 ? 1f : 0f;
                        u.F[f + 16] = 0f; u.F[f + 17] = 0f; u.F[f + 18] = 0f;
                        u.F[f + 19] = lowProv ? 4.2f : -0.8f;
                        float h = lowProv ? 55f : -100f;
                        if (h > bestH) { bestH = h; bestIdx = nc; }
                        nc++;
                    }
                }

                int lureCid = RT[RTI.ID_LureCons];
                if (lureCid >= 0 && s.depth >= 0 && s.depth <= 8 && (ST[SBI.H_Wanderer] & (1 << dDepth)) != 0)
                {
                    int lurePrice = ShopGpu.ShopLurePrice;
                    int ownedLures = RunStOps.GetCons(ref s, lureCid);
                    if (ownedLures < 2 && s.coins >= lurePrice && Chal.CanCarryMoreCons(ref s) && u.UT[u.UT[UTI.O_ConsBanned] + lureCid] == 0)
                    {
                        if (nc >= UltraGpu.MaxCands - 2) over |= UltraGpu.FlagCandsOver;
                        else
                        {
                            u.I[i * UltraGpu.MaxCands + nc] = -4;
                            u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = AWI.TokShopLure;
                            int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                            u.F[f + 0] = 0.125f; u.F[f + 1] = 0.25f; u.F[f + 2] = -lurePrice / 50f;
                            u.F[f + 3] = 0f; u.F[f + 4] = 0f; u.F[f + 5] = 0f; u.F[f + 6] = 0f; u.F[f + 7] = 0f;
                            u.F[f + 8] = ownedLures / 2f; u.F[f + 9] = 0f; u.F[f + 10] = 1f;
                            u.F[f + 11] = 1.0f; u.F[f + 12] = 0f; u.F[f + 13] = rrNorm;
                            u.F[f + 14] = lurePrice / affDen; u.F[f + 15] = s.coins - lurePrice >= 60 ? 1f : 0f;
                            u.F[f + 16] = 0f; u.F[f + 17] = 0f; u.F[f + 18] = 0f;
                            u.F[f + 19] = 1.4f;
                            float h = 5f;
                            if (h > bestH) { bestH = h; bestIdx = nc; }
                            nc++;
                        }
                    }
                }

                if (s.nfx > 0)
                {
                    int minGap = 0;
                    for (int k = 0; k < s.shop.slotCount; k++)
                    {
                        ulong sl = ShopGpu.GetSlotRaw(ref s.shop, k);
                        if (ShopGpu.SlotSold(sl)) continue;
                        int gap = ShopGpu.EffectiveSlotPrice(ref s, k, RT) - affordable;
                        if (gap > 0 && (minGap == 0 || gap < minGap)) minGap = gap;
                    }

                    BitSet512 seenSell = default;
                    int sCnt = 0, sIdx0 = -1, sIdx1 = -1, sIdx2 = -1;
                    float sBs0 = float.PositiveInfinity, sBs1 = float.PositiveInfinity, sBs2 = float.PositiveInfinity;
                    for (int fxIdx = 0; fxIdx < s.nfx; fxIdx++)
                    {
                        int pid = RunStOps.GetFx(ref s, fxIdx);
                        if (pid <= 0 || pid == s.equippedWeaponId) continue;
                        int io = oItems + pid * RTI.ItemStride;
                        if (RT[io + RTI.IF_Cat] == 1) continue;
                        if (BitSet512.Get(ref seenSell, pid)) continue;
                        BitSet512.Set(ref seenSell, pid);
                        int pfl = ST[ST[SBI.H_OItems] + pid * SBI.IStride + SBI.I_Fl];
                        if ((pfl & SBI.F_CanSell) == 0 || (pfl & SBI.F_SellNothing) != 0) continue;
                        float bs = PassBot.BuyScore(ref s, pid, RT, PT);
                        if (bs < sBs0)
                        {
                            sIdx2 = sIdx1; sBs2 = sBs1; sIdx1 = sIdx0; sBs1 = sBs0;
                            sIdx0 = fxIdx; sBs0 = bs; if (sCnt < 3) sCnt++;
                        }
                        else if (bs < sBs1)
                        {
                            sIdx2 = sIdx1; sBs2 = sBs1; sIdx1 = fxIdx; sBs1 = bs; if (sCnt < 3) sCnt++;
                        }
                        else if (bs < sBs2)
                        {
                            sIdx2 = fxIdx; sBs2 = bs; if (sCnt < 3) sCnt++;
                        }
                    }

                    for (int q = 0; q < sCnt; q++)
                    {
                        if (nc >= UltraGpu.MaxCands - 2) { over |= UltraGpu.FlagCandsOver; break; }
                        int fxIdx = q == 0 ? sIdx0 : (q == 1 ? sIdx1 : sIdx2);
                        float bs = q == 0 ? sBs0 : (q == 1 ? sBs1 : sBs2);
                        int pid = RunStOps.GetFx(ref s, fxIdx);
                        int io = oItems + pid * RTI.ItemStride;
                        int sellPrice = (RT[io + RTI.IF_SellMin] + RT[io + RTI.IF_SellMax]) / 2;
                        int ax = RT[io + RTI.IF_Axis];
                        bool inLock = ax >= 1 && ax <= 8 && UltraGpu.IsAxisLocked(ref s, ax);
                        float gapF = 0f;
                        if (minGap > 0)
                        {
                            gapF = FX.Div((float)sellPrice, (float)minGap);
                            if (gapF < 0f) gapF = 0f; else if (gapF > 2f) gapF = 2f;
                        }
                        u.I[i * UltraGpu.MaxCands + nc] = 100 + fxIdx;
                        u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = (ushort)u.UT[oPassIdx + pid];
                        int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                        u.F[f + 0] = -1.25f; u.F[f + 1] = -0.5f; u.F[f + 2] = sellPrice / 50f;
                        u.F[f + 3] = gapF; u.F[f + 4] = inLock ? 1f : 0f;
                        for (int j = 5; j < 8; j++) u.F[f + j] = 0f;
                        u.F[f + 8] = FX.Div(bs, 10f);
                        for (int j = 9; j < 13; j++) u.F[f + j] = 0f;
                        u.F[f + 13] = rrNorm;
                        for (int j = 14; j < 19; j++) u.F[f + j] = 0f;
                        u.F[f + 19] = -2.2f;
                        if (-100f > bestH) { bestH = -100f; bestIdx = nc; }
                        nc++;
                    }
                }
            }

            // unshackledTermExch: Terminal buys & removals
            {
                int oTerms = RT[RTI.O_Terms], oTermFull = u.UT[UTI.O_TermFullIdx];
                int deckTotal = s.deckCount, deckAtk = 0, deckBlk = 0;
                for (int k = 0; k < deckTotal; k++)
                {
                    int tfl = RT[oTerms + RunStOps.GetDeck(ref s, k) * RTI.TermStride + RTI.TF_Flags];
                    if ((tfl & RTI.TFlagAtk) != 0) deckAtk++;
                    else if ((tfl & RTI.TFlagBlk) != 0) deckBlk++;
                }
                float shareNow = deckTotal > 0 ? FX.Div((float)deckAtk, (float)deckTotal) : 0f;
                float blkShareNow = deckTotal > 0 ? FX.Div((float)deckBlk, (float)deckTotal) : 0f;
                float atkAfter = FX.Div((float)deckAtk, (float)(deckTotal + 1));
                float blkAfter = FX.Div((float)deckBlk, (float)(deckTotal + 1));
                int extraCards = deckTotal > 10 ? deckTotal - 10 : 0;
                float termThresh = FX.Add(1.2f, FX.Mul(0.1f, (float)extraCards));

                int tCnt = s.shop.termCount;
                float bestTermSc = float.NegativeInfinity;
                float tSc0 = 0f, tSc1 = 0f, tSc2 = 0f;
                for (int tsIdx = 0; tsIdx < tCnt && tsIdx < 3; tsIdx++)
                {
                    int tsRaw = ShopGpu.GetTermRaw(ref s.shop, tsIdx);
                    if (ShopGpu.TermSold(tsRaw)) continue;
                    int tid = ShopGpu.TermTid(tsRaw);
                    int tPrice = ShopGpu.TermPrice(tsRaw);
                    int tfl = RT[oTerms + tid * RTI.TermStride + RTI.TF_Flags];
                    float sc = TermBot.BaseScore(ref s, tid, RT);
                    bool isAtk = (tfl & RTI.TFlagAtk) != 0;
                    if (shareNow < 0.3f && isAtk) sc = FX.Add(sc, 1.25f);
                    if (!isAtk && atkAfter < 0.3f) sc = FX.Sub(sc, 0.75f);
                    bool isBlk = (tfl & RTI.TFlagBlk) != 0;
                    if (blkShareNow < 0.2f && isBlk) sc = FX.Add(sc, 1.25f);
                    if (!isBlk && blkAfter < 0.2f) sc = FX.Sub(sc, 0.75f);
                    int copies = 0;
                    for (int k = 0; k < deckTotal; k++) if (RunStOps.GetDeck(ref s, k) == tid) copies++;
                    sc = FX.Sub(sc, FX.Mul(1f, (float)copies));
                    if (tsIdx == 0) tSc0 = sc; else if (tsIdx == 1) tSc1 = sc; else tSc2 = sc;
                    if (s.coins - tPrice >= 40 && sc >= termThresh && sc > bestTermSc) bestTermSc = sc;
                }

                for (int tsIdx = 0; tsIdx < tCnt && tsIdx < 3; tsIdx++)
                {
                    int tsRaw = ShopGpu.GetTermRaw(ref s.shop, tsIdx);
                    if (ShopGpu.TermSold(tsRaw)) continue;
                    int tPrice = ShopGpu.TermPrice(tsRaw);
                    if (tPrice > affordable) continue;
                    if (nc >= UltraGpu.MaxCands - 2) { over |= UltraGpu.FlagCandsOver; break; }
                    int tid = ShopGpu.TermTid(tsRaw);
                    int to = oTerms + tid * RTI.TermStride;
                    int tfl = RT[to + RTI.TF_Flags];
                    int tax = RT[to + RTI.TF_Axis];
                    float sc = tsIdx == 0 ? tSc0 : (tsIdx == 1 ? tSc1 : tSc2);
                    float rar = (tfl & RTI.TFlagRare) != 0 ? 1f : (tfl & RTI.TFlagBasic) != 0 ? 0.25f : 0.5f;
                    bool hasAxis = tax > 0;
                    bool rankedAx = tax >= 1 && tax <= 8;
                    bool inLock = rankedAx && UltraGpu.IsAxisLocked(ref s, tax);
                    float axCnt = hasAxis ? LootPool.CountAxisOwned(ref s, tax, RT) / 10f : 0f;
                    bool supBuy = (s.coins - tPrice >= 40) && (sc >= termThresh);
                    float h = supBuy ? FX.Add(25f, sc) : -100f;
                    float prior;
                    if (supBuy) prior = FX.Mul(0.125f, FX.Sub(sc, bestTermSc));
                    else
                    {
                        prior = FX.Add(-1.5f, FX.Mul(0.25f, FX.Sub(sc, termThresh)));
                        if (prior < -3.0f) prior = -3.0f; else if (prior > -0.5f) prior = -0.5f;
                    }
                    float scF = sc / 5f; if (scF < -2f) scF = -2f; else if (scF > 2f) scF = 2f;

                    u.I[i * UltraGpu.MaxCands + nc] = 200 + tsIdx;
                    u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = (ushort)u.UT[oTermFull + tid];
                    int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                    u.F[f + 0] = 0.25f; u.F[f + 1] = rar; u.F[f + 2] = -tPrice / 50f;
                    u.F[f + 3] = hasAxis ? 1f : 0f; u.F[f + 4] = axCnt; u.F[f + 5] = inLock ? 1f : 0f;
                    u.F[f + 6] = (tfl & RTI.TFlagAtk) != 0 ? 1f : 0f; u.F[f + 7] = (tfl & RTI.TFlagBlk) != 0 ? 1f : 0f;
                    u.F[f + 8] = 1f / 15f; u.F[f + 9] = scF; u.F[f + 10] = supBuy ? 1f : 0f;
                    u.F[f + 11] = 0.125f; u.F[f + 12] = (tfl & RTI.TFlagDisp) != 0 ? 1f : 0f; u.F[f + 13] = rrNorm;
                    u.F[f + 14] = tPrice / affDen; u.F[f + 15] = s.coins - tPrice >= 60 ? 1f : 0f;
                    u.F[f + 16] = s.coins - tPrice >= 40 ? 1f : 0f; u.F[f + 17] = shareNow; u.F[f + 18] = blkShareNow;
                    u.F[f + 19] = prior;
                    if (h > bestH) { bestH = h; bestIdx = nc; }
                    nc++;
                }

                int remPrice = ShopGpu.TerminalRemovePrice(ref s, RT);
                if (!termRemoved && deckTotal > RT[RTI.C_MinDeckSize] && remPrice <= affordable)
                {
                    int pruneTargetIdx = TermBot.PruneTarget(ref s, RT);
                    bool ownsReceipt = RunStOps.Owns(ref s, RT[RTI.ID_MacroReceipt]);
                    BitSet512 seenRem = default;
                    int rCnt = 0;
                    int rIdx0 = -1, rIdx1 = -1, rIdx2 = -1, rIdx3 = -1, rIdx4 = -1, rIdx5 = -1;
                    float rKey0 = float.PositiveInfinity, rKey1 = float.PositiveInfinity, rKey2 = float.PositiveInfinity,
                          rKey3 = float.PositiveInfinity, rKey4 = float.PositiveInfinity, rKey5 = float.PositiveInfinity;
                    float rBs0 = 0f, rBs1 = 0f, rBs2 = 0f, rBs3 = 0f, rBs4 = 0f, rBs5 = 0f;

                    for (int k = 0; k < deckTotal; k++)
                    {
                        int tid = RunStOps.GetDeck(ref s, k);
                        if (!RunFlow.CanRemoveTerminalAt(ref s, k, RT) || BitSet512.Get(ref seenRem, tid + 1)) continue;
                        BitSet512.Set(ref seenRem, tid + 1);
                        int tfl = RT[oTerms + tid * RTI.TermStride + RTI.TF_Flags];
                        float baseSc = TermBot.BaseScore(ref s, tid, RT);
                        float rKey = baseSc;
                        if (k == pruneTargetIdx) rKey = -1000f;
                        else if ((tfl & RTI.TFlagBasic) != 0) rKey = FX.Sub(baseSc, 10f);

                        if (rKey < rKey0)
                        {
                            rIdx5 = rIdx4; rKey5 = rKey4; rBs5 = rBs4; rIdx4 = rIdx3; rKey4 = rKey3; rBs4 = rBs3;
                            rIdx3 = rIdx2; rKey3 = rKey2; rBs3 = rBs2; rIdx2 = rIdx1; rKey2 = rKey1; rBs2 = rBs1;
                            rIdx1 = rIdx0; rKey1 = rKey0; rBs1 = rBs0; rIdx0 = k; rKey0 = rKey; rBs0 = baseSc;
                            if (rCnt < 6) rCnt++;
                        }
                        else if (rKey < rKey1)
                        {
                            rIdx5 = rIdx4; rKey5 = rKey4; rBs5 = rBs4; rIdx4 = rIdx3; rKey4 = rKey3; rBs4 = rBs3;
                            rIdx3 = rIdx2; rKey3 = rKey2; rBs3 = rBs2; rIdx2 = rIdx1; rKey2 = rKey1; rBs2 = rBs1;
                            rIdx1 = k; rKey1 = rKey; rBs1 = baseSc; if (rCnt < 6) rCnt++;
                        }
                        else if (rKey < rKey2)
                        {
                            rIdx5 = rIdx4; rKey5 = rKey4; rBs5 = rBs4; rIdx4 = rIdx3; rKey4 = rKey3; rBs4 = rBs3;
                            rIdx3 = rIdx2; rKey3 = rKey2; rBs3 = rBs2; rIdx2 = k; rKey2 = rKey; rBs2 = baseSc;
                            if (rCnt < 6) rCnt++;
                        }
                        else if (rKey < rKey3)
                        {
                            rIdx5 = rIdx4; rKey5 = rKey4; rBs5 = rBs4; rIdx4 = rIdx3; rKey4 = rKey3; rBs4 = rBs3;
                            rIdx3 = k; rKey3 = rKey; rBs3 = baseSc; if (rCnt < 6) rCnt++;
                        }
                        else if (rKey < rKey4)
                        {
                            rIdx5 = rIdx4; rKey5 = rKey4; rBs5 = rBs4; rIdx4 = k; rKey4 = rKey; rBs4 = baseSc;
                            if (rCnt < 6) rCnt++;
                        }
                        else if (rKey < rKey5)
                        {
                            rIdx5 = k; rKey5 = rKey; rBs5 = baseSc; if (rCnt < 6) rCnt++;
                        }
                    }

                    float deckF = deckTotal / 15f; if (deckF > 2f) deckF = 2f;
                    for (int q = 0; q < rCnt; q++)
                    {
                        if (nc >= UltraGpu.MaxCands - 2) { over |= UltraGpu.FlagCandsOver; break; }
                        int dIdx = q == 0 ? rIdx0 : q == 1 ? rIdx1 : q == 2 ? rIdx2 : q == 3 ? rIdx3 : q == 4 ? rIdx4 : rIdx5;
                        float baseSc = q == 0 ? rBs0 : q == 1 ? rBs1 : q == 2 ? rBs2 : q == 3 ? rBs3 : q == 4 ? rBs4 : rBs5;
                        int tid = RunStOps.GetDeck(ref s, dIdx);
                        int tfl = RT[oTerms + tid * RTI.TermStride + RTI.TF_Flags];
                        float rar = (tfl & RTI.TFlagRare) != 0 ? 1f : (tfl & RTI.TFlagBasic) != 0 ? 0.25f : 0.5f;
                        int copies = 0;
                        for (int m = 0; m < deckTotal; m++) if (RunStOps.GetDeck(ref s, m) == tid) copies++;
                        float copF = copies / 4f; if (copF > 2f) copF = 2f;
                        bool isPrune = dIdx == pruneTargetIdx;
                        bool supPrune = isPrune && (s.coins - remPrice >= 40);
                        float h = supPrune ? 22f : -100f;
                        float prior = 1.0f;
                        if (!supPrune)
                        {
                            prior = FX.Sub(-0.5f, FX.Mul(0.15f, baseSc));
                            if (prior < -4f) prior = -4f; else if (prior > -0.15f) prior = -0.15f;
                        }
                        float bsF = baseSc / 5f; if (bsF < -2f) bsF = -2f; else if (bsF > 2f) bsF = 2f;

                        u.I[i * UltraGpu.MaxCands + nc] = 300 + dIdx;
                        u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = (ushort)u.UT[oTermFull + tid];
                        int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                        u.F[f + 0] = -0.75f; u.F[f + 1] = rar; u.F[f + 2] = -remPrice / 50f;
                        u.F[f + 3] = (tfl & RTI.TFlagBasic) != 0 ? 1f : 0f; u.F[f + 4] = copF; u.F[f + 5] = deckF;
                        u.F[f + 6] = (tfl & RTI.TFlagAtk) != 0 ? 1f : 0f; u.F[f + 7] = (tfl & RTI.TFlagBlk) != 0 ? 1f : 0f;
                        u.F[f + 8] = -1f / 15f; u.F[f + 9] = bsF; u.F[f + 10] = isPrune ? 1f : 0f;
                        u.F[f + 11] = ownsReceipt ? 1f : 0f; u.F[f + 12] = shareNow; u.F[f + 13] = rrNorm;
                        u.F[f + 14] = remPrice / affDen; u.F[f + 15] = s.coins - remPrice >= 60 ? 1f : 0f;
                        u.F[f + 16] = s.coins - remPrice >= 40 ? 1f : 0f; u.F[f + 17] = blkShareNow;
                        u.F[f + 18] = (tfl & RTI.TFlagCharge) != 0 ? 1f : 0f; u.F[f + 19] = prior;
                        if (h > bestH) { bestH = h; bestIdx = nc; }
                        nc++;
                    }
                }
            }

            // Reroll
            int cur = ShopGpu.CurrentRerollPrice(ref s.shop);
            bool letterFree = s.shop.freeRerollUsed == 0 && RunStOps.Owns(ref s, RT[RTI.ID_MacroLetter]);
            bool abacusGain = RunStOps.Owns(ref s, RT[RTI.ID_MacroAbacus]) && s.abacusStacks < 10;
            int rrPrice = letterFree ? 0 : cur;
            int axisPrice = cur + ShopGpu.AxisRerollSurchargeFor(ref s, RT);
            int focus = AxisFocus(ref s, axisPrice, RT);
            int effRr = focus != 0 ? axisPrice : rrPrice;
            if (s.shop.rerollCount < 5 && effRr <= s.coins && (rrCap < 0 || s.shop.rerollCount < rrCap))
            {
                u.I[i * UltraGpu.MaxCands + nc] = -1;
                u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = (ushort)(focus != 0 ? AWI.TokShopAxisReroll : AWI.TokShopReroll);
                int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                float coinDen = s.coins > 1 ? (float)s.coins : 1f;
                u.F[f + 0] = 0.5f; u.F[f + 1] = 0f; u.F[f + 2] = -effRr / 50f;
                for (int j = 3; j < 13; j++) u.F[f + j] = 0f;
                u.F[f + 13] = rrNorm;
                u.F[f + 14] = effRr / coinDen;
                u.F[f + 15] = s.coins - effRr >= 60 ? 1f : 0f;
                u.F[f + 16] = focus != 0 ? 1f : 0f;
                u.F[f + 17] = letterFree ? 1f : 0f;
                u.F[f + 18] = abacusGain ? 1f : 0f;
                u.F[f + 19] = 0f;
                if (bestIdx < 0 && s.shop.rerollCount < 3 && s.coins >= effRr + 15) { bestH = 0.5f; bestIdx = nc; }
                nc++;
            }
            // Exit
            {
                int exitIdx = nc;
                u.I[i * UltraGpu.MaxCands + nc] = -2;
                u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = AWI.TokShopExit;
                int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                u.F[f + 0] = 1.0f;
                for (int j = 1; j < 13; j++) u.F[f + j] = 0f;
                u.F[f + 13] = rrNorm;
                u.F[f + 14] = 0f;
                u.F[f + 15] = s.coins >= 60 ? 1f : 0f;
                u.F[f + 16] = 0f; u.F[f + 17] = 0f; u.F[f + 18] = 0f; u.F[f + 19] = 0f;
                if (bestIdx < 0 || bestH < 0f) bestIdx = exitIdx;
                nc++;
            }

            st.NOwn = nOwn;
            st.Nc = nc;
            st.BestIdx = bestIdx;
            st.Over = over;
            st.Focus = focus;
            st.CandOff = Atomic.Add(ref sb.Cnt[C_ShopCands], nc);
            sb.Slots[slot] = st;
        }

        /// <summary>1 warp/active shop run: packs UMAC EncIn/CandTail and UATT State/OwnIds/ScTail[0..83] in parallel.</summary>
        static void KernelShopPackNeural(UltraCtx u, ArrayView<int> qAct, int activeCnt, ShopBufs sb)
        {
            int bi = Grid.IdxX, lane = Group.IdxX;
            if (bi >= activeCnt) return;
            int slot = qAct[bi];
            ShopSlot st = sb.Slots[slot];
            int i = st.RunIdx, nOwned = st.NOwn, nc = st.Nc, cOff = st.CandOff;
            int fo = i * UltraGpu.FStride, uo = i * UltraGpu.UStride;
            int so = fo + UltraGpu.FS_St, oo = uo + UltraGpu.US_Own, co = uo + UltraGpu.US_Cid, cfo = fo + UltraGpu.FS_Cf;
            var W = u.W; var AW = u.AW;

            // 1. State[28] -> UmacEncIn[bi, 0..27] & UattState[bi, 0..27]
            int encOff = bi * UWI.EncIn;
            int stOff = bi * AWI.Msd;
            if (lane < UWI.Msd)
            {
                float sv = u.F[so + lane];
                sb.UmacEncIn[encOff + lane] = sv;
                sb.UattState[stOff + lane] = sv;
            }

            // 2. UMAC owned mean/max (Passives 1..229 & 490..509, 32 lanes = Emb)
            {
                int j = lane;
                float sum = 0f, mx = 0f;
                int oCnt = 0;
                if (nOwned > 0)
                {
                    mx = float.NegativeInfinity;
                    for (int k = 0; k < nOwned; k++)
                    {
                        int oid = u.U16[oo + k];
                        if (!UltraMacroPolicy.IsPassiveToken(oid)) continue;
                        float v = W[UWI.O_ItemEmb + oid * UWI.Emb + j];
                        sum += v;
                        if (v > mx) mx = v;
                        oCnt++;
                    }
                }
                if (oCnt > 0) sum *= 1f / oCnt;
                else mx = 0f;
                sb.UmacEncIn[encOff + UWI.Msd + j] = sum;
                sb.UmacEncIn[encOff + UWI.Msd + UWI.Emb + j] = mx;
            }

            // 3. UATT valid owned IDs (oid > 0 && oid < 512)
            if (lane == 0)
            {
                int vo = 0;
                int ownDst = bi * UltraGpu.MaxOwned;
                for (int k = 0; k < nOwned; k++)
                {
                    int oid = u.U16[oo + k];
                    if (oid > 0 && oid < AWI.Vocab) sb.UattOwnIds[ownDst + vo++] = oid;
                }
                sb.UattOwnCnt[bi] = vo;
            }

            // 4. Pack all nc candidates into contiguous UmacCandTail[Ctot, 52] and UattScTail[Ctot, 164] (cols 0..83 = CqIn)
            for (int ci = 0; ci < nc; ci++)
            {
                int cIdx = cOff + ci;
                int cid = u.U16[co + ci];
                int cfRow = cfo + ci * UWI.Mcd;
                float f0 = u.F[cfRow + 0];
                if (lane == 0) { sb.CandRun[cIdx] = bi; sb.CandCi[cIdx] = ci; }

                // UMAC CandTail[52]
                bool umacValidCid = UltraMacroPolicy.IsUmacCandToken(cid);
                long uBase = (long)cIdx * UmacTailCols;
                sb.UmacCandTail[uBase + lane] = umacValidCid ? W[UWI.O_ItemEmb + cid * UWI.Emb + lane] : 0f;
                int maskAfter = f0 > 0f ? 14 : UWI.Mcd;
                if (lane < UWI.Mcd) sb.UmacCandTail[uBase + UWI.Emb + lane] = lane < maskAfter ? u.F[cfRow + lane] : 0f;

                // UATT ScTail[0..83] = [AV[cid, 0..63] | cfeats[0..19]]
                long aBase = (long)cIdx * UattTailCols;
                bool attValidCid = cid > 0 && cid < AWI.Vocab;
                int avOff = AWI.O_AV + cid * AWI.D;
                sb.UattScTail[aBase + lane] = attValidCid ? AW[avOff + lane] : 0f;
                sb.UattScTail[aBase + 32 + lane] = attValidCid ? AW[avOff + 32 + lane] : 0f;
                if (lane < AWI.Mcd) sb.UattScTail[aBase + AWI.D + lane] = u.F[cfRow + lane];
            }
        }

        // =====================================================================
        //  SHARED ELEMENTWISE / ATTENTION / SCORING KERNELS
        // =====================================================================
        static void KernelBiasTanh(ArrayView<float> x, ArrayView<float> weights, int biasOff, int cols, int total)
        {
            int idx = Grid.IdxX * Group.DimX + Group.IdxX;
            if (idx >= total) return;
            int col = idx % cols;
            x[idx] = UltraMath.TanhF(x[idx] + weights[biasOff + col]);
        }

        static void KernelBiasRelu(ArrayView<float> x, ArrayView<float> weights, int biasOff, int cols, int total)
        {
            int idx = Grid.IdxX * Group.DimX + Group.IdxX;
            if (idx >= total) return;
            int col = idx % cols;
            float v = x[idx] + weights[biasOff + col];
            x[idx] = v > 0f ? v : 0f;
        }

        static void KernelUattAddABaseBiasRelu(ArrayView<float> sa0, ArrayView<float> aBase, ArrayView<int> candRun, ArrayView<float> AW, int cTot)
        {
            long idx = (long)(Grid.IdxX * Group.DimX + Group.IdxX);
            long total = (long)cTot * AWI.HEnc;
            if (idx >= total) return;
            int c = (int)(idx / AWI.HEnc);
            int r = (int)(idx - (long)c * AWI.HEnc);
            int bi = candRun[c];
            float v = sa0[idx] + aBase[(long)bi * AWI.HEnc + r] + AW[AWI.O_Sc0B + r];
            sa0[idx] = v > 0f ? v : 0f;
        }

        /// <summary>1 thread per (run, head): UATT 8-head inventory Self-Attention -> UattEncIn[B, 100].</summary>
        static void KernelUattSelfAtt(ArrayView<float> AW, ShopBufs sb, int B)
        {
            int tid = Grid.IdxX * Group.DimX + Group.IdxX;
            int tot = B * AWI.Heads;
            if (tid >= tot) return;
            int bi = tid >> 3;
            int hd = tid & 7;
            int hBase = hd * AWI.HD;
            int encOff = bi * AWI.EncIn;

            // Copy State[28] into EncIn[0..27] using the 8 heads (4 floats each)
            int sBase = hd * 4;
            int stOff = bi * AWI.Msd;
            for (int k = 0; k < 4; k++)
                if (sBase + k < AWI.Msd) sb.UattEncIn[encOff + sBase + k] = sb.UattState[stOff + sBase + k];

            int vo = sb.UattOwnCnt[bi];
            int zOut = encOff + AWI.Msd + hBase;
            if (vo == 0)
            {
                for (int d = 0; d < AWI.HD; d++) sb.UattEncIn[zOut + d] = 0f;
                sb.UattEncIn[encOff + AWI.Msd + AWI.D + hd] = 0f;
                return;
            }

            int qOff = bi * AWI.D + hBase;
            int bOff = AWI.O_SqB + hBase;
            float q0 = (sb.UattQSt[qOff + 0] + AW[bOff + 0]) * AWI.Scale;
            float q1 = (sb.UattQSt[qOff + 1] + AW[bOff + 1]) * AWI.Scale;
            float q2 = (sb.UattQSt[qOff + 2] + AW[bOff + 2]) * AWI.Scale;
            float q3 = (sb.UattQSt[qOff + 3] + AW[bOff + 3]) * AWI.Scale;
            float q4 = (sb.UattQSt[qOff + 4] + AW[bOff + 4]) * AWI.Scale;
            float q5 = (sb.UattQSt[qOff + 5] + AW[bOff + 5]) * AWI.Scale;
            float q6 = (sb.UattQSt[qOff + 6] + AW[bOff + 6]) * AWI.Scale;
            float q7 = (sb.UattQSt[qOff + 7] + AW[bOff + 7]) * AWI.Scale;

            int ownBase = bi * UltraGpu.MaxOwned;
            float mx = float.NegativeInfinity;
            for (int k = 0; k < vo; k++)
            {
                int oid = sb.UattOwnIds[ownBase + k];
                int ko = AWI.O_AK + oid * AWI.D + hBase;
                float s = q0 * AW[ko + 0] + q1 * AW[ko + 1] + q2 * AW[ko + 2] + q3 * AW[ko + 3]
                        + q4 * AW[ko + 4] + q5 * AW[ko + 5] + q6 * AW[ko + 6] + q7 * AW[ko + 7];
                if (s > mx) mx = s;
            }
            double z = 0.0;
            double a0 = 0, a1 = 0, a2 = 0, a3 = 0, a4 = 0, a5 = 0, a6 = 0, a7 = 0;
            for (int k = 0; k < vo; k++)
            {
                int oid = sb.UattOwnIds[ownBase + k];
                int ko = oid * AWI.D + hBase;
                int ak = AWI.O_AK + ko, av = AWI.O_AV + ko;
                float s = q0 * AW[ak + 0] + q1 * AW[ak + 1] + q2 * AW[ak + 2] + q3 * AW[ak + 3]
                        + q4 * AW[ak + 4] + q5 * AW[ak + 5] + q6 * AW[ak + 6] + q7 * AW[ak + 7];
                double w = UltraMath.ExpD((double)(s - mx));
                z += w;
                a0 += w * AW[av + 0]; a1 += w * AW[av + 1]; a2 += w * AW[av + 2]; a3 += w * AW[av + 3];
                a4 += w * AW[av + 4]; a5 += w * AW[av + 5]; a6 += w * AW[av + 6]; a7 += w * AW[av + 7];
            }
            double invZ = 1.0 / z;
            sb.UattEncIn[zOut + 0] = (float)(a0 * invZ); sb.UattEncIn[zOut + 1] = (float)(a1 * invZ);
            sb.UattEncIn[zOut + 2] = (float)(a2 * invZ); sb.UattEncIn[zOut + 3] = (float)(a3 * invZ);
            sb.UattEncIn[zOut + 4] = (float)(a4 * invZ); sb.UattEncIn[zOut + 5] = (float)(a5 * invZ);
            sb.UattEncIn[zOut + 6] = (float)(a6 * invZ); sb.UattEncIn[zOut + 7] = (float)(a7 * invZ);
            sb.UattEncIn[encOff + AWI.Msd + AWI.D + hd] = mx;
        }

        /// <summary>1 thread per (cand, head): UATT 8-head Candidate Cross-Attention -> UattScTail[c, 84..163].</summary>
        static void KernelUattCrossAtt(ArrayView<float> AW, ShopBufs sb, int cTot)
        {
            long tid = (long)(Grid.IdxX * Group.DimX + Group.IdxX);
            long tot = (long)cTot * AWI.Heads;
            if (tid >= tot) return;
            int c = (int)(tid >> 3);
            int hd = (int)(tid & 7);
            int bi = sb.CandRun[c];
            int hBase = hd * AWI.HD;
            long tailBase = (long)c * UattTailCols;
            long attOut = tailBase + AWI.CqIn;
            long maxSyn = attOut + AWI.D;
            long sumSyn = maxSyn + AWI.Heads;

            int vo = sb.UattOwnCnt[bi];
            if (vo == 0)
            {
                for (int d = 0; d < AWI.HD; d++) sb.UattScTail[attOut + hBase + d] = 0f;
                sb.UattScTail[maxSyn + hd] = 0f;
                sb.UattScTail[sumSyn + hd] = 0f;
                return;
            }

            long qcOff = (long)c * AWI.D + hBase;
            int ctxOff = bi * AWI.D + hBase;
            int bOff = AWI.O_CqB + hBase;
            float q0 = (sb.UattQCand[qcOff + 0] + sb.UattQCtx[ctxOff + 0] + AW[bOff + 0]) * AWI.Scale;
            float q1 = (sb.UattQCand[qcOff + 1] + sb.UattQCtx[ctxOff + 1] + AW[bOff + 1]) * AWI.Scale;
            float q2 = (sb.UattQCand[qcOff + 2] + sb.UattQCtx[ctxOff + 2] + AW[bOff + 2]) * AWI.Scale;
            float q3 = (sb.UattQCand[qcOff + 3] + sb.UattQCtx[ctxOff + 3] + AW[bOff + 3]) * AWI.Scale;
            float q4 = (sb.UattQCand[qcOff + 4] + sb.UattQCtx[ctxOff + 4] + AW[bOff + 4]) * AWI.Scale;
            float q5 = (sb.UattQCand[qcOff + 5] + sb.UattQCtx[ctxOff + 5] + AW[bOff + 5]) * AWI.Scale;
            float q6 = (sb.UattQCand[qcOff + 6] + sb.UattQCtx[ctxOff + 6] + AW[bOff + 6]) * AWI.Scale;
            float q7 = (sb.UattQCand[qcOff + 7] + sb.UattQCtx[ctxOff + 7] + AW[bOff + 7]) * AWI.Scale;

            int ownBase = bi * UltraGpu.MaxOwned;
            float mx = float.NegativeInfinity;
            float posSum = 0f;
            for (int k = 0; k < vo; k++)
            {
                int oid = sb.UattOwnIds[ownBase + k];
                int ko = AWI.O_AK + oid * AWI.D + hBase;
                float s = q0 * AW[ko + 0] + q1 * AW[ko + 1] + q2 * AW[ko + 2] + q3 * AW[ko + 3]
                        + q4 * AW[ko + 4] + q5 * AW[ko + 5] + q6 * AW[ko + 6] + q7 * AW[ko + 7];
                if (s > mx) mx = s;
                if (s > 0f) posSum += s;
            }
            double z = 0.0;
            double a0 = 0, a1 = 0, a2 = 0, a3 = 0, a4 = 0, a5 = 0, a6 = 0, a7 = 0;
            for (int k = 0; k < vo; k++)
            {
                int oid = sb.UattOwnIds[ownBase + k];
                int ko = oid * AWI.D + hBase;
                int ak = AWI.O_AK + ko, av = AWI.O_AV + ko;
                float s = q0 * AW[ak + 0] + q1 * AW[ak + 1] + q2 * AW[ak + 2] + q3 * AW[ak + 3]
                        + q4 * AW[ak + 4] + q5 * AW[ak + 5] + q6 * AW[ak + 6] + q7 * AW[ak + 7];
                double w = UltraMath.ExpD((double)(s - mx));
                z += w;
                a0 += w * AW[av + 0]; a1 += w * AW[av + 1]; a2 += w * AW[av + 2]; a3 += w * AW[av + 3];
                a4 += w * AW[av + 4]; a5 += w * AW[av + 5]; a6 += w * AW[av + 6]; a7 += w * AW[av + 7];
            }
            double invZ = 1.0 / z;
            long zOut = attOut + hBase;
            sb.UattScTail[zOut + 0] = (float)(a0 * invZ); sb.UattScTail[zOut + 1] = (float)(a1 * invZ);
            sb.UattScTail[zOut + 2] = (float)(a2 * invZ); sb.UattScTail[zOut + 3] = (float)(a3 * invZ);
            sb.UattScTail[zOut + 4] = (float)(a4 * invZ); sb.UattScTail[zOut + 5] = (float)(a5 * invZ);
            sb.UattScTail[zOut + 6] = (float)(a6 * invZ); sb.UattScTail[zOut + 7] = (float)(a7 * invZ);
            sb.UattScTail[maxSyn + hd] = mx;
            sb.UattScTail[sumSyn + hd] = posSum * 0.1f;
        }

        /// <summary>1 thread per candidate: combines UMAC base logit + UATT Sc2 delta directly into u.F[FS_Lg].</summary>
        static void KernelShopCombineLogits(UltraCtx u, ArrayView<int> qAct, ShopBufs sb, int cTot)
        {
            int c = Grid.IdxX * Group.DimX + Group.IdxX;
            if (c >= cTot) return;
            int bi = sb.CandRun[c];
            int ci = sb.CandCi[c];
            int slot = qAct[bi];
            int runIdx = sb.Slots[slot].RunIdx;
            int fo = runIdx * UltraGpu.FStride;
            int cfRow = fo + UltraGpu.FS_Cf + ci * UWI.Mcd;
            float f0 = u.F[cfRow + 0];
            float f19 = u.F[cfRow + 19];

            float logit;
            if (f0 < -1.1f || f0 == 0.125f)
            {
                logit = f19;
            }
            else
            {
                var W = u.W;
                logit = W[UWI.O_Sc2B];
                int ubOff = bi * UWI.H;
                long ttOff = (long)c * UWI.H;
                for (int r = 0; r < UWI.H; r++)
                    logit += W[UWI.O_Sc2W + r] * UltraMath.TanhF(W[UWI.O_Sc0B + r] + sb.UmacUbase[ubOff + r] + sb.UmacTtail[ttOff + r]);
                if (f0 == 0.25f) logit += f19;
            }

            var AW = u.AW;
            float delta = AW[AWI.O_Sc2B];
            long s1Off = (long)c * AWI.HSc1;
            for (int r = 0; r < AWI.HSc1; r++)
                delta += AW[AWI.O_Sc2W + r] * sb.UattSA1[s1Off + r];

            u.F[fo + UltraGpu.FS_Lg + ci] = logit + delta;
        }

        /// <summary>1 thread/run: PickAction + GTRJ v2 + apply shop action + advance or close shop.</summary>
        static void KernelShopApplyStep(ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> qAct, ArrayView<int> qNext, int activeCnt, ShopBufs sb)
        {
            int bi = Grid.IdxX * Group.DimX + Group.IdxX;
            if (bi >= activeCnt) return;
            int slot = qAct[bi];
            ShopSlot st = sb.Slots[slot];
            int i = st.RunIdx;
            ref RunSt s = ref runs[i];
            UltraCtx u = t.U; u.i = i;

            int pick = UltraGpu.FinalizeDecision(u, i, st.NOwn, st.Nc, st.BestIdx, UltraGpu.PortShop, st.Over);
            bool done = false;
            if (pick < 0 || pick >= st.Nc)
            {
                done = true;
            }
            else
            {
                int act = u.I[i * UltraGpu.MaxCands + pick];
                if (act == -2) done = true;
                else if (act == -1)
                {
                    int prevSold = 0, prevTermSold = 0;
                    if (t.Diag.Length > 1)
                    {
                        for (int sk = 0; sk < s.shop.slotCount; sk++) if (ShopGpu.SlotSold(ShopGpu.GetSlotRaw(ref s.shop, sk))) prevSold |= 1 << sk;
                        for (int tk = 0; tk < s.shop.termCount; tk++) if (ShopGpu.TermSold(ShopGpu.GetTermRaw(ref s.shop, tk))) prevTermSold |= 1 << tk;
                    }
                    if (!ShopGpu.TryRerollCore(ref s, st.Focus, t.RT, t.RK, true)) done = true;
                    else
                    {
                        DiagGpu.RecordShopShelf(ref s, t.RT, t.Diag, prevSold, prevTermSold, st.Focus != 0);
                        st.MatBuys = 0;
                    }
                }
                else if (act == -3)
                {
                    if (!ShopGpu.TryBuyProvisionPack(ref s, t.RT)) done = true;
                }
                else if (act == -4)
                {
                    if (!ShopGpu.TryBuyLure(ref s, t.RT)) done = true;
                }
                else if (act >= 300)
                {
                    int remTid = RunStOps.GetDeck(ref s, act - 300);
                    if (!ShopGpu.ShopRemoveTerminal(ref s, act - 300, t.RT)) done = true;
                    else
                    {
                        DiagGpu.RecordTermEvent(t.Diag, remTid, DiagIdx.TM_ShopRemoved);
                        st.TermRemoved = 1;
                    }
                }
                else if (act >= 200)
                {
                    int buyTid = ShopGpu.TermTid(ShopGpu.GetTermRaw(ref s.shop, act - 200));
                    if (!ShopGpu.ShopBuyTerminal(ref s, act - 200)) done = true;
                    else DiagGpu.RecordTermEvent(t.Diag, buyTid, DiagIdx.TM_ShopBought);
                }
                else if (act >= 100)
                {
                    int sellId = RunStOps.GetFx(ref s, act - 100);
                    if (!ShopGpu.TrySellPassive(ref s, act - 100, t.RT, t.RK, t.ST)) done = true;
                    else DiagGpu.RecordItemRemoved(t.Diag, sellId);
                }
                else
                {
                    ulong slBuy = ShopGpu.GetSlotRaw(ref s.shop, act);
                    int bKind = ShopGpu.SlotKind(slBuy);
                    int bId = ShopGpu.SlotId(slBuy);
                    bool wasMat = bKind == ShopGpu.KindMaterial;
                    bool wasStartDie = s.equippedDiceId == t.RT[RTI.ID_StartingDie];
                    int coinsBef = s.coins;
                    int bAx = (bKind == ShopGpu.KindPassive && bId > 0) ? t.RT[t.RT[RTI.O_Items] + bId * RTI.ItemStride + RTI.IF_Axis] : 0;
                    int bLst = bKind == ShopGpu.KindPassive ? DiagGpu.LockState(ref s, bAx) : 0;
                    if (!ShopBuy(ref s, act, t.RT, t.ST)) done = true;
                    else
                    {
                        if (bKind == ShopGpu.KindDice || bKind == ShopGpu.KindPassive)
                            DiagGpu.RecordShopBuy(t.Diag, s.depth, bKind, bId, bAx, bLst, coinsBef - s.coins, wasStartDie);
                        if (wasMat) st.MatBuys++;
                    }
                }
            }

            st.Step++;
            if (done || st.Step >= 32)
            {
                st.Active = 0;
                sb.Slots[slot] = st;
                CloseShopRun(ref s, t.RT, t.Stat, i);
            }
            else
            {
                sb.Slots[slot] = st;
                int pos = Atomic.Add(ref sb.Cnt[C_ShopAct], 1);
                qNext[pos] = slot;
            }
        }

        /// <summary>1 warp/run small-tail evaluator (when activeCnt <= smallShopB): EvalPar directly without cuBLAS overhead.</summary>
        static void KernelShopEvalSmallWarp(UltraCtx u, ArrayView<int> qAct, int activeCnt, ShopBufs sb)
        {
            int bi = Grid.IdxX, lane = Group.IdxX;
            var sW = SharedMemory.Allocate<float>(UltraGpu.SWN);
            if (bi >= activeCnt) return;
            int slot = qAct[bi];
            ShopSlot st = sb.Slots[slot];
            int i = st.RunIdx;
            UltraGpu.EvalPar(u.W, u.AW, u.attLoaded, u.F, i * UltraGpu.FStride, u.U16, i * UltraGpu.UStride, st.NOwn, st.Nc, sW, lane);
        }

        // =====================================================================
        //  SPLIT-NAV KERNELS (Parallel MacroTarget DFS + Parallel NavV2 Dijkstra + cuBLAS UNAV)
        // =====================================================================
        static void KernelNavPre(ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> qNav, int cntNav, NavUltraCtx nu, NavBufs nb)
        {
            int slot = Grid.IdxX, lane = Group.IdxX;
            var sWB = SharedMemory.Allocate<byte>(2500);
            var sSmask = SharedMemory.Allocate<ulong>(NavWarp.P4);
            var sExh = SharedMemory.Allocate<byte>(50);
            var sSvc = SharedMemory.Allocate<byte>(50);
            var sCand = SharedMemory.Allocate<byte>(10);
            var sCandTy = SharedMemory.Allocate<byte>(10);
            var sUb = SharedMemory.Allocate<float>(10);
            var sShops = SharedMemory.Allocate<byte>(24);
            var sShopCi = SharedMemory.Allocate<sbyte>(24);
            var sLook = SharedMemory.Allocate<double>(30);
            var sSv = SharedMemory.Allocate<SvSt>(1);
            var sCtx = SharedMemory.Allocate<Nav.StormCtx>(1);
            var sNs = SharedMemory.Allocate<NavSt>(1);
            var sI = SharedMemory.Allocate<int>(17);
            var sF = SharedMemory.Allocate<float>(16);

            if (slot >= cntNav) return;
            int i = qNav[slot];
            var ML = t.ML; var NE = t.NE; var NF = t.NF; var WB = t.WB; var RT = t.RT; var DT = t.DT; var TT = t.TT;
            int wb = i * Nav.WBN;

            if (lane == 0)
            {
                sI[0] = 0;
                if (t.Stat[i] != Drv.StNav) sI[0] = 1;
                else
                {
                    ref RunSt rsL = ref runs[i];
                    rsL.ev.stuck = 0;
                    if (rsL.map.layoutIdx < 0)
                    {
                        rsL.drv.act = Drv.AfterAct(ref rsL, Drv.Stop(ref rsL, Drv.SUnported, Drv.UNoMap));
                        t.Stat[i] = Drv.BackStat(ref rsL);
                        sI[0] = 1;
                    }
                    else
                    {
                        sI[3] = rsL.map.layoutIdx * MLI.Stride;
                        sI[2] = rsL.drv.navLayout != rsL.map.layoutIdx ? 1 : 0;
                    }
                }
            }
            Group.Barrier();
            if (sI[0] != 0)
            {
                if (lane == 0) nb.Jobs[slot] = new NavJob { RunIdx = i, Active = 0 };
                return;
            }

            int bL = sI[3];
            int eL = (bL / MLI.Stride) * Nav.E_Stride;
            int nL = ML[bL + MLI.NodeCount];
            if (sI[2] != 0)
            {
                Bytes56 hd = default;
                for (int src = lane; src < nL; src += 32)
                {
                    FreeMapGpu.HopsFrom(ML, bL, src, ref hd);
                    for (int v = 0; v < nL; v++)
                    {
                        byte hv = (byte)Bytes56.Get(ref hd, v);
                        sWB[src * 50 + v] = hv;
                        WB[wb + src * 50 + v] = hv;
                    }
                }
            }
            else
            {
                for (int idx = lane; idx < nL * 50; idx += 32) sWB[idx] = WB[wb + idx];
            }
            Group.Barrier();

            if (lane == 0)
            {
                ref RunSt rsL = ref runs[i];
                ref NavSt nsL = ref sNs[0];
                nsL = rsL.drv.nav;
                int b = bL, e = eL, n = nL;
                if (sI[2] != 0)
                {
                    NavBot.Begin(ref nsL);
                    rsL.drv.navLayout = rsL.map.layoutIdx;
                    rsL.drv.curNode = rsL.map.me;
                }
                Drv.NavInputs(ref rsL, ref nsL, ref t, i);
                int at = rsL.map.me;
                if (!FreeMapGpu.Bit(nsL.visited, at)) { nsL.visited = FreeMapGpu.SetBit(nsL.visited, at); nsL.sinceProgress = 0; } else nsL.sinceProgress++;
                NavWarp.ObserveFoeS(ML, sWB, b, ref rsL, ref nsL);
                Nav.PushTrail(ref nsL, at);
                if (++nsL.actions > 2 * NavBot.MaxActions)
                {
                    rsL.drv.nav = nsL; rsL.drv.done = 1; rsL.drv.outcome = 3;
                    rsL.drv.act = Drv.AfterAct(ref rsL, Drv.ANone);
                    t.Stat[i] = Drv.BackStat(ref rsL);
                    sI[0] = 1;
                }
                else
                {
                    float danger = Drv.FightBudgetDanger(ref rsL, DT, nsL.floorHit);
                    for (int g = 0; g < 32; g++) if (!Drv.TryUseBestHeal(ref rsL, DT, danger)) break;
                    rsL.tile.bossNear = 0;

                    int start = ML[b + MLI.Start], goal = ML[b + MLI.Goal];
                    SvSt sv = default;
                    if (ML[b + MLI.Storm] != 0)
                    {
                        sv.active = 1; sv.floor = ML[b + MLI.Floor]; sv.points = rsL.map.instability;
                        sv.phase1At = FreeMapGpu.InstabilityPhase1At(sv.floor);
                        int wk = ML[b + MLI.Weather];
                        int hailCut = (rsL.map.perksMask & 4) != 0 ? 1 : 0;
                        int hpAt = sv.floor == 1 ? FreeMapParams.StormHpDepth1 : FreeMapParams.StormHp;
                        sv.stepHp = wk == (int)WeatherKind.Hail ? (hpAt + FreeMapParams.StormHailHp - hailCut > 0 ? hpAt + FreeMapParams.StormHailHp - hailCut : 0) : hpAt;
                        sv.snow = wk == (int)WeatherKind.Snow ? 1 : 0;
                        sv.sand = wk == (int)WeatherKind.Sand ? 1 : 0;
                        sv.sandActive = (sv.sand != 0 && (rsL.map.perksMask & 2) == 0) ? 1 : 0;
                        ulong ssm = 0UL;
                        if (sv.sandActive != 0)
                            for (int k = 0; k < n; k++)
                                if (FreeMapGpu.InStormNow(ML, b, ref rsL.map, k)) ssm |= 1UL << k;
                        sv.sandStormMask = ssm;
                        ulong known = rsL.map.rev0;
                        int boss = -1;
                        for (int k = 0; k < n; k++)
                            if (FreeMapGpu.Bit(known, k) && FreeMapGpu.NodeType(ML, b, k) == (int)TileType.Boss) boss = k;
                        sv.boss = boss;
                        ulong resM = 0, looseM = 0, anyM = 0;
                        if (boss >= 0) { resM = 1UL << boss; looseM = resM; anyM = resM; }
                        else
                        {
                            for (int k = 0; k < n; k++)
                            {
                                if (FreeMapGpu.Bit(known, k) || k == start) continue;
                                anyM |= 1UL << k;
                                if (NavWarp.Ring(NE, e, k) != 0 || FreeMapGpu.Deg(ML, b, k) < 2 || NavWarp.InTerr(ML, b, k)) continue;
                                looseM |= 1UL << k;
                                int h = NavWarp.SHd(sWB, start, k);
                                if (h != NavWarp.Inf && h >= FreeMapParams.StormBossMinHops) resM |= 1UL << k;
                            }
                        }
                        sv.candMask = resM != 0 ? resM : looseM != 0 ? looseM : anyM;
                        int nc0 = 0;
                        for (int k = 0; k < n; k++) if (FreeMapGpu.Bit(sv.candMask, k)) { sSvc[nc0] = (byte)k; nc0++; }
                        sv.nCand = nc0;
                        double bx, by, r3;
                        if (boss >= 0) { bx = NavWarp.PosX(ML, b, boss); by = NavWarp.PosY(ML, b, boss); r3 = NavWarp.FinalRadAt(NE, e, boss); }
                        else
                        {
                            double x = 0, y = 0, rr = 0;
                            for (int k = 0; k < nc0; k++) { int c = sSvc[k]; x += NavWarp.PosX(ML, b, c); y += NavWarp.PosY(ML, b, c); rr += NavWarp.FinalRadAt(NE, e, c); }
                            int cn = nc0 > 1 ? nc0 : 1;
                            bx = x / cn; by = y / cn; r3 = rr / cn;
                        }
                        double c2x = bx, c2y = by;
                        int t0 = sv.points - sv.phase1At;
                        int ph = t0 < 0 ? 0 : t0 < NavWarp.Len1 ? 1 : t0 < NavWarp.Len1 + NavWarp.Len2 ? 2 : t0 < NavWarp.P4 ? 3 : 4;
                        if (ph >= 1 && ph <= 3)
                        {
                            double gx = NavWarp.PosX(ML, b, goal), gy = NavWarp.PosY(ML, b, goal);
                            double tc2x = gx + NavWarp.Wd(ML, b + MLI.StormOffXLo), tc2y = gy + NavWarp.Wd(ML, b + MLI.StormOffYLo);
                            NavWarp.RingAtS(ML, b, t0, tc2x, tc2y, gx, gy, NavWarp.Wd(ML, b + MLI.FinalRadLo), out double cNx, out double cNy, out _);
                            double c0x = FreeMapParams.Width / 2.0, c0y = FreeMapParams.Height / 2.0;
                            if (ph == 2)
                            {
                                double u0 = (double)(t0 - NavWarp.Len1) / NavWarp.Len2;
                                if (u0 > 1e-9) { double kk = 1.0 / u0; c2x = c0x + (cNx - c0x) * kk; c2y = c0y + (cNy - c0y) * kk; if (boss < 0) { bx = c2x; by = c2y; } }
                            }
                            else if (ph == 3 && boss >= 0)
                            {
                                double u0 = (double)(t0 - (NavWarp.Len1 + NavWarp.Len2)) / NavWarp.Len3;
                                if (u0 < 1 - 1e-9) { double kk = 1.0 / (1 - u0); c2x = (cNx - bx * u0) * kk; c2y = (cNy - by * u0) * kk; }
                                else { c2x = bx; c2y = by; }
                            }
                        }
                        sv.c2x = c2x; sv.c2y = c2y; sv.bx = bx; sv.by = by; sv.r3 = r3;
                    }
                    sSv[0] = sv;
                }
            }
            Group.Barrier();
            if (sI[0] != 0)
            {
                if (lane == 0) nb.Jobs[slot] = new NavJob { RunIdx = i, Active = 0 };
                return;
            }

            if (sSv[0].active != 0)
            {
                SvSt sv = sSv[0];
                for (int tt = lane; tt < NavWarp.P4; tt += 32)
                {
                    NavWarp.RingAtS(ML, bL, tt, sv.c2x, sv.c2y, sv.bx, sv.by, sv.r3, out double cx, out double cy, out double r);
                    ulong m = 0;
                    for (int k = 0; k < nL; k++)
                    {
                        if (k == sv.boss) continue;
                        double dx = NavWarp.PosX(ML, bL, k) - cx, dy = NavWarp.PosY(ML, bL, k) - cy;
                        if (Math.Sqrt(dx * dx + dy * dy) > r) m |= 1UL << k;
                    }
                    sSmask[tt] = m;
                    nb.Smask[slot * NavWarp.P4 + tt] = m;
                }
                for (int k = lane; k < nL; k += 32)
                {
                    int v;
                    if (sv.boss >= 0) v = NavWarp.SHd(sWB, sv.boss, k);
                    else
                    {
                        double sm = 0; int cnt = 0;
                        for (int q = 0; q < sv.nCand; q++) { int d = NavWarp.SHd(sWB, sSvc[q], k); if (d != NavWarp.Inf) { sm += d; cnt++; } }
                        v = cnt == 0 ? NavWarp.Inf : (int)Math.Ceiling(sm / cnt - 1e-9);
                    }
                    NavWarp.SetExh(sExh, k, v);
                    nb.Exh[slot * 50 + k] = sExh[k];
                }
                for (int k = lane; k < sv.nCand; k += 32) nb.Svc[slot * 50 + k] = sSvc[k];
            }
            Group.Barrier();

            if (lane == 0)
            {
                ref RunSt rsL = ref runs[i];
                ref NavSt nsL = ref sNs[0];
                SvSt sv = sSv[0];
                int b = bL, e = eL, n = nL;
                int at = rsL.map.me, start = ML[b + MLI.Start], goal = ML[b + MLI.Goal];
                sI[1] = 0; sI[6] = 0; sI[15] = -2;
                int exitHopsAt = sv.active != 0 ? NavWarp.SExh(sExh, at) : NavWarp.SHd(sWB, at, goal);
                int eta = NavWarp.EtaTurnsS(ML, b, ref rsL);
                if (eta != NavWarp.Inf && eta <= 3 && !NavWarp.HasLureAt(ref rsL, at) && nsL.lures > 0)
                {
                    RunStOps.AddCons(ref rsL, DT[DTI.LureCons], -1);
                    nsL.lures--;
                    TileRoom.SetPerks(ref rsL.map, TileRoom.PerksOf(ref rsL, RT, TT));
                    rsL.drv.ev = FreeMapGpu.PlaceLure(ML, b, ref rsL);
                    rsL.map.rev0 |= rsL.map.knownMask;
                    sI[6] = 2;
                }
                else
                {
                    bool hasFoeChase = rsL.map.foeAlive != 0 && rsL.map.foeMode == NavWarp.Chase;
                    bool surveyAffordable = !FreeMapGpu.Bit(nsL.surveyAt, at) && Nav.CanSurveySafely(ML, b, ref rsL);
                    bool full = rsL.provision >= rsL.provisionCap;
                    int exitStormHp = 0;
                    if (sv.active != 0)
                    {
                        var exAt = NavWarp.SExitEstDirect(ML, sSmask, sSvc, sWB, b, sv.boss, sv.nCand, sv.phase1At, sv.stepHp, sv.snow, at, sv.points);
                        exitStormHp = exAt.reachable != 0 ? (int)Math.Ceiling(exAt.hp - 1e-9) : 0;
                    }
                    int navSup = rsL.provision + rsL.map.freeMovesLeft * FreeMapParams.MoveSupply;
                    int baseStormHp = Nav.StormHpAt(ML[b + MLI.Floor]);
                    int exitSandExtra = (sv.sandActive != 0 && exitHopsAt != NavWarp.Inf && exitStormHp > 0)
                        ? FX.Ceil(FX.Div((float)exitStormHp, (float)(baseStormHp > 1 ? baseStormHp : 1))) * FreeMapParams.StormSandSupply
                        : 0;
                    bool exitOk = exitHopsAt != NavWarp.Inf
                        && (exitStormHp <= 0 || rsL.php > exitStormHp)
                        && navSup + NavWarp.HpWalkStepsAfterStorm(ML, b, ref rsL, exitStormHp) >= exitHopsAt * FreeMapParams.MoveSupply + exitSandExtra + 1;
                    int toGoalAt = sv.active != 0 ? NavWarp.SExh(sExh, at) : NavWarp.SHd(sWB, goal, at);
                    int refuel = full ? NavWarp.NearestRefuelS(ML, sExh, sWB, b, ref rsL, ref nsL, at, at, true, sv.active != 0, toGoalAt)
                                      : NavWarp.NearestRefuelS(ML, sExh, sWB, b, ref rsL, ref nsL, at, at, false, sv.active != 0, NavWarp.Inf);
                    int refuelNeed = refuel >= 0 ? NavWarp.SupplyOnPathS(ML, sWB, b, ref sv, at, refuel, NavWarp.SHd(sWB, at, refuel)) : NavWarp.Inf;
                    bool refuelOk = refuel >= 0 && refuelNeed != NavWarp.Inf && navSup >= refuelNeed;
                    if (refuel < 0 && surveyAffordable && !hasFoeChase && rsL.coins >= FreeMapParams.ProvisionPrice && nsL.actions <= NavBot.MaxActions)
                    {
                        int unknown = 0;
                        for (int k = 0; k < n; k++)
                        {
                            int h = NavWarp.SHd(sWB, at, k);
                            if (!NavWarp.Revealed(ref rsL, k) && h != NavWarp.Inf && h <= FreeMapParams.SurveyRange) unknown++;
                        }
                        if (unknown >= 2 && rsL.map.dead == 0 && rsL.map.contact == 0)
                        {
                            TileRoom.SetPerks(ref rsL.map, TileRoom.PerksOf(ref rsL, RT, TT));
                            rsL.drv.ev = FreeMapGpu.Survey(ML, b, ref rsL, RT);
                            rsL.map.rev0 |= rsL.map.knownMask;
                            nsL.surveyAt = FreeMapGpu.SetBit(nsL.surveyAt, at);
                            sI[6] = 3;
                        }
                    }
                    if (sI[6] == 0)
                    {
                        bool toExit = nsL.actions > NavBot.MaxActions || exitHopsAt == NavWarp.Inf || (!exitOk && !refuelOk);
                        if (!toExit && !exitOk && refuelOk) sI[15] = refuel;
                        else if (toExit) sI[15] = -2;
                        else
                        {
                            int layer = nsL.ord < 0 ? 0 : nsL.ord > 5 ? 5 : nsL.ord;
                            bool useSv = sv.active != 0;
                            int nc = 0; int excl = useSv ? sv.boss : goal;
                            for (int k = 0; k < NavWarp.MacroCandidates; k++)
                            {
                                int bi2 = -1, bh = NavWarp.Inf;
                                for (int q = 0; q < n; q++)
                                {
                                    if (q == at || q == excl || q == start) continue;
                                    if (FreeMapGpu.Bit(nsL.act, q)) continue;
                                    int h = NavWarp.SHd(sWB, at, q);
                                    if (h == NavWarp.Inf) continue;
                                    bool taken = false;
                                    for (int z = 0; z < nc; z++) if (sCand[z] == q) { taken = true; break; }
                                    if (taken) continue;
                                    if (h < bh) { bh = h; bi2 = q; }
                                }
                                if (bi2 < 0) break;
                                sCand[nc] = (byte)bi2; nc++;
                            }
                            if (nc == NavWarp.MacroCandidates && nsL.lastTarget >= 0 && nsL.lastTarget < n
                                && nsL.lastTarget != at && nsL.lastTarget != excl && nsL.lastTarget != start
                                && !FreeMapGpu.Bit(nsL.act, nsL.lastTarget) && NavWarp.SHd(sWB, at, nsL.lastTarget) != NavWarp.Inf)
                            {
                                bool hasLast = false;
                                for (int z = 0; z < nc; z++) if (sCand[z] == nsL.lastTarget) { hasLast = true; break; }
                                if (!hasLast) sCand[NavWarp.MacroCandidates - 1] = (byte)nsL.lastTarget;
                            }
                            if (nc == 0) sI[15] = -1;
                            else
                            {
                                var start0 = new MacroSim
                                {
                                    hp = rsL.pmax > 0 ? (float)rsL.php / rsL.pmax : 1f,
                                    coins = rsL.coins,
                                    supply = rsL.provision + rsL.map.freeMovesLeft * FreeMapParams.MoveSupply,
                                    cap = rsL.provisionCap,
                                    toil = nsL.toil0,
                                    pts = useSv ? (float)sv.points : 0f,
                                };
                                Nav.StormCtx ctx = default;
                                float exit0 = 0f;
                                if (useSv)
                                {
                                    Nav.MakeCtx(NE, NF, e, ref nsL, ref rsL, layer, out ctx);
                                    start0.hpTail = 1; start0.trackVar = 1;
                                    Nav.Est e0 = NavWarp.SExitEstDirect(ML, sSmask, sSvc, sWB, b, sv.boss, sv.nCand, sv.phase1At, sv.stepHp, sv.snow, at, NavWarp.RoundToInt(start0.pts));
                                    exit0 = Nav.ExitCost(ref ctx, e0, ref start0);
                                }
                                sCtx[0] = ctx;
                                int nShops = 0;
                                for (int q = 0; q < n; q++)
                                {
                                    if (FreeMapGpu.Bit(nsL.act, q) || !NavWarp.Revealed(ref rsL, q)) continue;
                                    if (FreeMapGpu.NodeType(ML, b, q) != (int)TileType.Shop) continue;
                                    if (nShops < 24) { sShops[nShops] = (byte)q; nShops++; } else rsL.runOver = 8;
                                }
                                float reserve = rsL.pmax * (Nav.LayerHasBoss(ML, b, goal) ? 0.75f : 0.25f);
                                for (int q = 0; q < nc; q++)
                                {
                                    int c = sCand[q];
                                    sCandTy[q] = (byte)FreeMapGpu.NodeType(ML, b, c);
                                    Nav.Look lk2 = Nav.LookOf(ML, NE, b, e, ref rsL, c);
                                    sLook[q * 3] = lk2.mean; sLook[q * 3 + 1] = lk2.lose; sLook[q * 3 + 2] = lk2.sd;
                                }
                                for (int k = 0; k < nShops; k++)
                                {
                                    int ci = -1;
                                    for (int q = 0; q < nc; q++) if (sCand[q] == sShops[k]) { ci = q; break; }
                                    sShopCi[k] = (sbyte)ci;
                                }
                                int nextLayer = layer + 1;
                                float carryW = nextLayer < 6 && rsL.pmax > 0 ? NF[Nav.F_HpPer10 + nextLayer] * NF[Nav.F_Ten] * NF[Nav.F_Five] / (FreeMapParams.MoveSupply * (float)rsL.pmax) : 0f;
                                int freeSupply = rsL.map.freeMovesLeft * FreeMapParams.MoveSupply;
                                float carry0 = NavWarp.Carry(start0.supply, useSv ? NavWarp.SExh(sExh, at) : NavWarp.SHd(sWB, goal, at), carryW, freeSupply, rsL.provisionCap);

                                float snowB = NF[Nav.F_Snow];
                                float wHpB = NF[Nav.F_HpPer10 + layer] * 10f * (layer == NavWarp.D6Layer ? NF[Nav.F_D6Mul] : 1f);
                                if (snowB > 0f && layer <= 2) wHpB *= NavWarp.Clamp(1f - 0.30f * snowB, 0.45f, 1f);
                                float wItemB = NF[Nav.F_Item + layer] * (snowB > 0f ? 1f + 0.18f * (4 - layer > 0 ? 4 - layer : 0) * snowB : 1f);
                                float wGoldB = wItemB / NF[Nav.F_Price + layer] * NF[Nav.F_GoldDisc];
                                float vaneB = nsL.vane != 0 ? NavWarp.Max(0f, 8f) * wGoldB : 0f;
                                bool canPrune = wHpB >= 0f && wGoldB >= 0f && (!useSv || ctx.bounds != 0) && nsL.noPrune == 0;
                                float shopCoef = NavWarp.Max(0f, wItemB / NavWarp.Max(1f, NF[Nav.F_Price + layer]) - wGoldB);
                                float deathMulB = NavWarp.Clamp(0.8f / NavWarp.Max(0.05f, NavWarp.Max(1f, start0.hp)), 0.5f, 4f);
                                int shopMask = 0;
                                for (int q = 0; q < nc && canPrune; q++)
                                {
                                    int c = sCand[q];
                                    bool rev = NavWarp.Revealed(ref rsL, c);
                                    int ty = sCandTy[q];
                                    sUb[q] = 0f;
                                    bool fight = !rev || ty == (int)TileType.Battle || ty == (int)TileType.EliteBattle;
                                    if (fight)
                                    {
                                        double lmean = sLook[q * 3], llose = sLook[q * 3 + 1];
                                        if (!(lmean >= 0.0 && llose >= 0.0)) { canPrune = false; break; }
                                        bool elite = rev && ty == (int)TileType.EliteBattle;
                                        float w = rev ? 1f : NF[Nav.F_UnkW];
                                        float deathMin = llose <= 1.0 && (!useSv || lmean >= 1e-6) ? (float)llose * Nav.Fc.DeathCost * deathMulB : 0f;
                                        float snowAddB = snowB > 0f ? (elite ? 0.25f : 0.18f) * wItemB * snowB : 0f;
                                        sUb[q] = ((elite ? 20f : 10f) * wGoldB + (elite ? NF[Nav.F_EliteDrop] * wItemB : 0f) + snowAddB - wHpB * (float)lmean - deathMin) * w + vaneB * w - NF[Nav.F_StepCost];
                                        continue;
                                    }
                                    float uVal = 0f;
                                    switch (ty)
                                    {
                                        case (int)TileType.Rest: uVal = (NF[Nav.F_HpPer10 + layer] * 10f * (layer == NavWarp.D6Layer ? NF[Nav.F_D6Mul] : 1f)) * 0.3f + 0.02f + (snowB > 0f ? 0.25f * wItemB * snowB : 0f); break;
                                        case (int)TileType.Shop: shopMask |= 1 << q; break;
                                        case (int)TileType.Treasure: uVal = wItemB * (NF[Nav.F_TreasRate] + 0.5f * (1f - NF[Nav.F_TreasRate])); break;
                                        case (int)TileType.Exchange: uVal = 0.05f; break;
                                        case (int)TileType.Event: case (int)TileType.SupplyDepot: uVal = 0.02f; break;
                                    }
                                    sUb[q] = uVal;
                                }
                                float goldPerStepB = 20f + (vaneB > 0f ? NavWarp.Max(0f, 8f) : 0f);
                                float tailB = (useSv ? exit0 : 0f) + NavWarp.Max(0f, carryW * NavWarp.Max(0f, (float)rsL.provisionCap)) - carry0 + 1e-3f;
                                bool navOn = nu.mode != 0 && nc > 0 && nc + 1 <= UltraNavGpu.ActiveMaxCands(nu.scope);

                                sI[1] = 1; sI[4] = nc; sI[5] = nShops;
                                nb.Jobs[slot] = new NavJob
                                {
                                    RunIdx = i, Active = 1, Kind = 0, MacroMode = 1, NavOn = navOn ? 1 : 0,
                                    bL = b, eL = e, nL = n, at = at, goal = goal, nc = nc, nShops = nShops, layer = layer,
                                    canPrune = canPrune ? 1 : 0, shopMask = shopMask,
                                    freeSupply = freeSupply, pmax = rsL.pmax, php = rsL.php, provCap = rsL.provisionCap,
                                    vane = nsL.vane, toilDown = nsL.toilDown, weaponMats = nsL.weaponMats, toil0 = nsL.toil0,
                                    exit0 = exit0, carry0 = carry0, reserve = reserve, carryW = carryW,
                                    shopCoef = shopCoef, goldPerStepB = goldPerStepB, tailB = tailB,
                                    rev0 = rsL.map.rev0, rAct = nsL.act, start0 = start0, sv = sv, ctx = ctx, ns = nsL,
                                    Target = -1, SafeFirstStep = -1, UnavBIdx = -1,
                                };
                                int mPos = Atomic.Add(ref nb.Cnt[C_NavMacro], 1);
                                nb.QMacro[mPos] = slot;
                                if (useSv)
                                {
                                    int svBase = Atomic.Add(ref nb.Cnt[C_NavSvTab], nc);
                                    for (int ci = 0; ci < nc; ci++) nb.QSvTab[svBase + ci] = (slot << 4) | ci;
                                }
                            }
                        }
                    }
                }
                if (sI[1] == 0)
                {
                    nb.Jobs[slot] = new NavJob
                    {
                        RunIdx = i, Active = 1, Kind = sI[6], MacroMode = 0, NavOn = 0,
                        bL = b, eL = e, nL = n, at = at, goal = goal, sv = sv, ns = nsL,
                        Target = sI[15], SafeFirstStep = -1, UnavBIdx = -1,
                    };
                }
            }
            Group.Barrier();

            // Copy MacroTarget per-slot arrays in parallel across 32 lanes
            if (sI[1] != 0)
            {
                int nc = sI[4], nShops = sI[5];
                if (lane < nc)
                {
                    nb.Cand[slot * 10 + lane] = sCand[lane];
                    nb.CandTy[slot * 10 + lane] = sCandTy[lane];
                    nb.Ub[slot * 10 + lane] = sUb[lane];
                }
                if (lane < nc * 3) nb.Look[slot * 30 + lane] = sLook[lane];
                if (lane < nShops)
                {
                    nb.Shops[slot * 24 + lane] = sShops[lane];
                    nb.ShopCi[slot * 24 + lane] = sShopCi[lane];
                }
            }
        }

        /// <summary>1 warp per (slot, ci) storm candidate: builds sNext[50] and sExitHp/Var[36] 10x more parallel!</summary>
        static void KernelNavSvTables(DrvTabs t, NavBufs nb, int nSvTab)
        {
            int ti = Grid.IdxX, lane = Group.IdxX;
            if (ti >= nSvTab) return;
            int packed = nb.QSvTab[ti];
            int slot = packed >> 4;
            int ci = packed & 15;
            NavJob job = nb.Jobs[slot];
            var ML = t.ML;
            var sWB = t.WB.SubView(job.RunIdx * Nav.WBN, Nav.WBN);
            var sSmask = nb.Smask.SubView(slot * NavWarp.P4, NavWarp.P4);
            var sSvc = nb.Svc.SubView(slot * 50, 50);
            int cNode = nb.Cand[slot * 10 + ci];
            int nextOff = slot * 500 + ci * 50;
            for (int u = lane; u < job.nL; u += 32)
                nb.Next[nextOff + u] = (byte)NavWarp.SNextStep(ML, sWB, job.bL, u, cNode);

            SvSt sv = job.sv;
            int tMin = sv.points - sv.phase1At - (job.vane != 0 ? 15 : 0);
            if (tMin < -NavWarp.PreSlots) tMin = -NavWarp.PreSlots;
            if (tMin > NavWarp.P4) tMin = NavWarp.P4;
            int exBase = slot * ExitPerSlot + ci * NavWarp.ExitSlots;
            for (int tt = tMin + lane; tt <= NavWarp.P4; tt += 32)
            {
                Nav.Est ex = NavWarp.SExitEstDirect(ML, sSmask, sSvc, sWB, job.bL, sv.boss, sv.nCand, sv.phase1At, sv.stepHp, sv.snow, cNode, sv.phase1At + tt);
                int exSlot = exBase + (tt + NavWarp.PreSlots);
                nb.ExitHp[exSlot] = ex.reachable != 0 ? ex.hp : -1.0;
                nb.ExitVar[exSlot] = ex.hpVar;
            }
        }

        /// <summary>1 warp per macro run: evaluates depth 0 and depth 1, emits surviving (i0, i1) tasks for parallel DFS.</summary>
        static void KernelNavD0Expand(DrvTabs t, NavBufs nb, int nMacro)
        {
            int mi = Grid.IdxX, lane = Group.IdxX;
            if (mi >= nMacro) return;
            int slot = nb.QMacro[mi];
            NavJob job = nb.Jobs[slot];
            int nc = job.nc;
            bool useSv = job.sv.active != 0;
            bool navOn = job.NavOn != 0;
            bool canPrune = job.canPrune != 0;
            SvSt sv = job.sv;
            Nav.StormCtx ctx = job.ctx;

            var sWB = t.WB.SubView(job.RunIdx * Nav.WBN, Nav.WBN);
            var sNext = nb.Next.SubView(slot * 500, 500);
            var sSmask = nb.Smask.SubView(slot * NavWarp.P4, NavWarp.P4);
            var sExh = nb.Exh.SubView(slot * 50, 50);
            var sCand = nb.Cand.SubView(slot * 10, 10);
            var sCandTy = nb.CandTy.SubView(slot * 10, 10);
            var sUb = nb.Ub.SubView(slot * 10, 10);
            var sLook = nb.Look.SubView(slot * 30, 30);
            var sShops = nb.Shops.SubView(slot * 24, 24);
            var sShopCi = nb.ShopCi.SubView(slot * 24, 24);
            var sExitHp = nb.ExitHp.SubView(slot * ExitPerSlot, ExitPerSlot);
            var sExitVar = nb.ExitVar.SubView(slot * ExitPerSlot, ExitPerSlot);
            int pbOff = slot * 100;
            int sbOff = slot * 10;

            int lastTarget = job.ns.lastTarget;
            if (lane < nc)
            {
                int i0 = lane;
                bool ok0 = NavWarp.EvalMove(t.ML, job.bL, t.NF, sWB, sNext, sSmask, sExh, sCand, sCandTy, sLook, sShops, sShopCi, sExitHp, sExitVar,
                    job.goal, job.layer, job.nShops, useSv, job.reserve, job.carryW, job.freeSupply, job.pmax, job.php, job.provCap, job.exit0, job.carry0,
                    job.rev0, job.vane, job.toilDown, job.weaponMats, ref sv, ref ctx, job.at, i0, 0, 0f, job.start0, out MacroSim s0, out float tot0, out float sc0);
                nb.PairBest[pbOff + i0] = sc0;
                nb.D0Sim[sbOff + i0] = s0;
                nb.D0Acc[sbOff + i0] = tot0;
                nb.D0Ok[sbOff + i0] = (byte)((ok0 ? 1 : 0) | ((ok0 && s0.hp > 0f) ? 2 : 0));
                if (navOn) nb.SharedBest[sbOff + i0] = NavWarp.F2Ord(ok0 ? sc0 : -1e30f);
            }
            Group.Barrier();

            if (!navOn && lane == 0)
            {
                float b0 = 0f;
                for (int i0 = 0; i0 < nc; i0++)
                {
                    if ((nb.D0Ok[sbOff + i0] & 1) == 0) continue;
                    float sc0 = nb.PairBest[pbOff + i0];
                    float cmp0 = sc0 + (sCand[i0] == lastTarget && sc0 > 0f ? 0.015f : 0f);
                    if (cmp0 > b0 + 1e-6f) b0 = cmp0;
                }
                nb.SharedBest[sbOff] = NavWarp.F2Ord(b0);
            }
            Group.Barrier();

            int nPairs = nc * (nc - 1);
            for (int p = lane; p < nPairs; p += 32)
            {
                int i0 = p / (nc - 1);
                int r1 = p - i0 * (nc - 1);
                int i1 = r1 < i0 ? r1 : r1 + 1;
                float localBest = navOn ? -1e30f : 0f;
                float hyst = (!navOn && sCand[i0] == lastTarget) ? 0.015f : 0f;
                bool emit = false;
                MacroSim s1 = default;
                float acc1 = 0f;

                if ((nb.D0Ok[sbOff + i0] & 2) != 0)
                {
                    MacroSim s0 = nb.D0Sim[sbOff + i0];
                    float acc0 = nb.D0Acc[sbOff + i0];
                    int mask0 = 1 << i0;
                    int sbIdx = sbOff + (navOn ? i0 : 0);
                    float sbVal = NavWarp.Ord2F(nb.SharedBest[sbIdx]);
                    float pruneThr = NavWarp.Max(localBest + 1e-6f, sbVal - hyst - 2e-6f);
                    bool desc0 = !canPrune || (acc0 + NavWarp.BoundOf4Mask(sUb, job.shopMask, nc, mask0, 4, job.shopCoef * (s0.coins + 4 * job.goldPerStepB)) + job.tailB > pruneThr);
                    if (desc0 && NavWarp.EvalMove(t.ML, job.bL, t.NF, sWB, sNext, sSmask, sExh, sCand, sCandTy, sLook, sShops, sShopCi, sExitHp, sExitVar,
                        job.goal, job.layer, job.nShops, useSv, job.reserve, job.carryW, job.freeSupply, job.pmax, job.php, job.provCap, job.exit0, job.carry0,
                        job.rev0, job.vane, job.toilDown, job.weaponMats, ref sv, ref ctx, sCand[i0], i1, mask0, acc0, s0, out s1, out acc1, out float sc1))
                    {
                        if (sc1 > localBest + 1e-6f) { localBest = sc1; Atomic.Max(ref nb.SharedBest[sbIdx], NavWarp.F2Ord(sc1 + (sc1 > 0f ? hyst : 0f))); }
                        if (s1.hp > 0f)
                        {
                            int mask1 = mask0 | (1 << i1);
                            sbVal = NavWarp.Ord2F(nb.SharedBest[sbIdx]);
                            pruneThr = NavWarp.Max(localBest + 1e-6f, sbVal - hyst - 2e-6f);
                            if (!canPrune || acc1 + NavWarp.BoundOf4Mask(sUb, job.shopMask, nc, mask1, 3, job.shopCoef * (s1.coins + 3 * job.goldPerStepB)) + job.tailB > pruneThr)
                                emit = true;
                        }
                    }
                }
                nb.PairBest[pbOff + 10 + p] = localBest;
                if (emit)
                {
                    int tid = Atomic.Add(ref nb.Cnt[C_NavDfs], 1);
                    nb.DfsTasks[tid] = new NavDfsTask { Slot = slot, I0 = i0, I1 = i1, P = p, InitBest = localBest, Acc1 = acc1, S1 = s1 };
                }
            }
        }

        /// <summary>1 full warp (32 lanes) per surviving (run, i0, i1) DFS subtree: evaluates all (i2, i3) in parallel across 32 lanes!</summary>
        static void KernelNavDfsWarp(DrvTabs t, NavBufs nb, int nDfs)
        {
            int ti = Grid.IdxX, lane = Group.IdxX;
            var shS2 = SharedMemory.Allocate<MacroSim>(10);
            var shAcc2 = SharedMemory.Allocate<float>(10);
            var shSc2 = SharedMemory.Allocate<float>(10);
            var shOk2 = SharedMemory.Allocate<byte>(10);
            var shPairI2 = SharedMemory.Allocate<byte>(64);
            var shPairI3 = SharedMemory.Allocate<byte>(64);
            var shPairBest = SharedMemory.Allocate<float>(64);
            var shNPairs = SharedMemory.Allocate<int>(1);
            var sCand = SharedMemory.Allocate<byte>(10);
            var sCandTy = SharedMemory.Allocate<byte>(10);
            var sUb = SharedMemory.Allocate<float>(10);
            var sLook = SharedMemory.Allocate<double>(30);
            var sShops = SharedMemory.Allocate<byte>(24);
            var sShopCi = SharedMemory.Allocate<sbyte>(24);
            var sExh = SharedMemory.Allocate<byte>(50);
            var sSmask = SharedMemory.Allocate<ulong>(NavWarp.P4);
            var sNext = SharedMemory.Allocate<byte>(500);

            if (ti >= nDfs) return;
            NavDfsTask task = nb.DfsTasks[ti];
            int slot = task.Slot;
            NavJob job = nb.Jobs[slot];
            int nc = job.nc;
            bool useSv = job.sv.active != 0;
            bool navOn = job.NavOn != 0;
            bool canPrune = job.canPrune != 0;
            SvSt sv = job.sv;
            Nav.StormCtx ctx = job.ctx;

            int sbIdx = slot * 10 + (navOn ? task.I0 : 0);
            int mask1 = (1 << task.I0) | (1 << task.I1);

            // Load tiny per-slot tables cooperatively into shared memory
            if (lane < nc)
            {
                sCand[lane] = nb.Cand[slot * 10 + lane];
                sCandTy[lane] = nb.CandTy[slot * 10 + lane];
                sUb[lane] = nb.Ub[slot * 10 + lane];
            }
            if (lane < nc * 3) sLook[lane] = nb.Look[slot * 30 + lane];
            if (lane < job.nShops)
            {
                sShops[lane] = nb.Shops[slot * 24 + lane];
                sShopCi[lane] = nb.ShopCi[slot * 24 + lane];
            }
            Group.Barrier();

            float hyst = (!navOn && sCand[task.I0] == job.ns.lastTarget) ? 0.015f : 0f;

            // Re-check depth-1 bound with latest SharedBest (uniform warp broadcast before barriers!)
            if (lane == 0)
            {
                float sb0 = NavWarp.Ord2F(nb.SharedBest[sbIdx]);
                shNPairs[0] = (canPrune && task.Acc1 + NavWarp.BoundOf4Mask(sUb, job.shopMask, nc, mask1, 3, job.shopCoef * (task.S1.coins + 3 * job.goldPerStepB)) + job.tailB <= NavWarp.Max(task.InitBest + 1e-6f, sb0 - hyst - 2e-6f)) ? 1 : 0;
            }
            Group.Barrier();
            if (shNPairs[0] != 0) return;

            if (useSv)
            {
                for (int k = lane; k < job.nL; k += 32) sExh[k] = nb.Exh[slot * 50 + k];
                for (int k = lane; k < NavWarp.P4; k += 32) sSmask[k] = nb.Smask[slot * NavWarp.P4 + k];
                int nextCnt = nc * 50;
                for (int k = lane; k < nextCnt; k += 32) sNext[k] = nb.Next[slot * 500 + k];
                Group.Barrier();
            }

            var sWB = t.WB.SubView(job.RunIdx * Nav.WBN, Nav.WBN);
            var sExitHp = nb.ExitHp.SubView(slot * ExitPerSlot, ExitPerSlot);
            var sExitVar = nb.ExitVar.SubView(slot * ExitPerSlot, ExitPerSlot);
            int c1 = sCand[task.I1];

            // Step A: Expand depth 2 (i2 = 0..nc-1) across lanes 0..nc-1
            if (lane < nc)
            {
                int i2 = lane;
                byte ok = 0;
                float sc2 = task.InitBest;
                if (((mask1 >> i2) & 1) == 0)
                {
                    if (NavWarp.EvalMove(t.ML, job.bL, t.NF, sWB, sNext, sSmask, sExh, sCand, sCandTy, sLook, sShops, sShopCi, sExitHp, sExitVar,
                        job.goal, job.layer, job.nShops, useSv, job.reserve, job.carryW, job.freeSupply, job.pmax, job.php, job.provCap, job.exit0, job.carry0,
                        job.rev0, job.vane, job.toilDown, job.weaponMats, ref sv, ref ctx, c1, i2, mask1, task.Acc1, task.S1, out MacroSim s2, out float acc2, out sc2))
                    {
                        shS2[i2] = s2;
                        shAcc2[i2] = acc2;
                        shSc2[i2] = sc2;
                        ok = (byte)(1 | (s2.hp > 0f ? 2 : 0));
                    }
                }
                shOk2[i2] = ok;
            }
            Group.Barrier();

            if (lane == 0)
            {
                int nP = 0;
                float best2 = task.InitBest;
                for (int i2 = 0; i2 < nc; i2++)
                {
                    if ((shOk2[i2] & 1) != 0 && shSc2[i2] > best2 + 1e-6f)
                    {
                        best2 = shSc2[i2];
                        Atomic.Max(ref nb.SharedBest[sbIdx], NavWarp.F2Ord(best2 + (best2 > 0f ? hyst : 0f)));
                    }
                }
                float sbNow = NavWarp.Ord2F(nb.SharedBest[sbIdx]);
                float prune2 = NavWarp.Max(task.InitBest + 1e-6f, sbNow - hyst - 2e-6f);
                for (int i2 = 0; i2 < nc; i2++)
                {
                    if ((shOk2[i2] & 2) == 0) continue;
                    int mask2 = mask1 | (1 << i2);
                    if (!canPrune || shAcc2[i2] + NavWarp.BoundOf4Mask(sUb, job.shopMask, nc, mask2, 2, job.shopCoef * (shS2[i2].coins + 2 * job.goldPerStepB)) + job.tailB > prune2)
                    {
                        for (int i3 = 0; i3 < nc; i3++)
                        {
                            if (((mask2 >> i3) & 1) != 0) continue;
                            shPairI2[nP] = (byte)i2;
                            shPairI3[nP] = (byte)i3;
                            nP++;
                        }
                    }
                }
                shNPairs[0] = nP;
            }
            Group.Barrier();

            int totalPairs = shNPairs[0];
            float pairInit = navOn ? -1e30f : 0f;

            // Step B: All 32 lanes evaluate ONLY valid surviving (i2, i3) pairs (0 wasted lanes!), storing per-pair best for exact lexicographic reduction.
            for (int idx = lane; idx < totalPairs; idx += 32)
            {
                int i2 = shPairI2[idx];
                int i3 = shPairI3[idx];
                int mask2 = mask1 | (1 << i2);
                float pairBest = pairInit;

                MacroSim s2 = shS2[i2];
                float acc2 = shAcc2[i2];
                float sb = NavWarp.Ord2F(nb.SharedBest[sbIdx]);
                float pruneThr = NavWarp.Max(pairBest + 1e-6f, sb - hyst - 2e-6f);
                if (!canPrune || acc2 + NavWarp.BoundOf4Mask(sUb, job.shopMask, nc, mask2, 2, job.shopCoef * (s2.coins + 2 * job.goldPerStepB)) + job.tailB > pruneThr)
                {
                    if (NavWarp.EvalMove(t.ML, job.bL, t.NF, sWB, sNext, sSmask, sExh, sCand, sCandTy, sLook, sShops, sShopCi, sExitHp, sExitVar,
                        job.goal, job.layer, job.nShops, useSv, job.reserve, job.carryW, job.freeSupply, job.pmax, job.php, job.provCap, job.exit0, job.carry0,
                        job.rev0, job.vane, job.toilDown, job.weaponMats, ref sv, ref ctx, sCand[i2], i3, mask2, acc2, s2, out MacroSim s3, out float acc3, out float sc3))
                    {
                        if (sc3 > pairBest + 1e-6f) { pairBest = sc3; Atomic.Max(ref nb.SharedBest[sbIdx], NavWarp.F2Ord(sc3 + (sc3 > 0f ? hyst : 0f))); }
                        if (s3.hp > 0f)
                        {
                            int mask3 = mask2 | (1 << i3);
                            sb = NavWarp.Ord2F(nb.SharedBest[sbIdx]);
                            pruneThr = NavWarp.Max(pairBest + 1e-6f, sb - hyst - 2e-6f);
                            if (!canPrune || acc3 + NavWarp.BoundOf4Mask(sUb, job.shopMask, nc, mask3, 1, job.shopCoef * (s3.coins + job.goldPerStepB)) + job.tailB > pruneThr)
                            {
                                int c3 = sCand[i3];
                                float s3ShopB = job.shopCoef * s3.coins;
                                for (int i4 = 0; i4 < nc; i4++)
                                {
                                    if (((mask3 >> i4) & 1) != 0) continue;
                                    if (canPrune && acc3 + (((job.shopMask >> i4) & 1) != 0 ? s3ShopB : sUb[i4]) + job.tailB <= pruneThr) continue;
                                    if (!NavWarp.EvalMove(t.ML, job.bL, t.NF, sWB, sNext, sSmask, sExh, sCand, sCandTy, sLook, sShops, sShopCi, sExitHp, sExitVar,
                                        job.goal, job.layer, job.nShops, useSv, job.reserve, job.carryW, job.freeSupply, job.pmax, job.php, job.provCap, job.exit0, job.carry0,
                                        job.rev0, job.vane, job.toilDown, job.weaponMats, ref sv, ref ctx, c3, i4, mask3, acc3, s3, out _, out _, out float sc4))
                                        continue;
                                    if (sc4 > pairBest + 1e-6f)
                                    {
                                        pairBest = sc4;
                                        Atomic.Max(ref nb.SharedBest[sbIdx], NavWarp.F2Ord(sc4 + (sc4 > 0f ? hyst : 0f)));
                                        sb = NavWarp.Ord2F(nb.SharedBest[sbIdx]);
                                        pruneThr = NavWarp.Max(pairBest + 1e-6f, sb - hyst - 2e-6f);
                                    }
                                }
                            }
                        }
                    }
                }
                shPairBest[idx] = pairBest;
            }

            Group.Barrier();
            if (lane == 0)
            {
                float finalBest = task.InitBest;
                int pIdx = 0;
                for (int i2 = 0; i2 < nc; i2++)
                {
                    if ((shOk2[i2] & 1) != 0 && shSc2[i2] > finalBest + 1e-6f) finalBest = shSc2[i2];
                    while (pIdx < totalPairs && shPairI2[pIdx] == i2)
                    {
                        float pb = shPairBest[pIdx];
                        if (pb > finalBest + 1e-6f) finalBest = pb;
                        pIdx++;
                    }
                }
                nb.PairBest[slot * 100 + 10 + task.P] = finalBest;
            }
        }

        /// <summary>Parallel Dijkstra helper operating on caller's private 50-int slice sTc[tcOff..tcOff+nCount-1].</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void StepAvoidingFightsPar(ArrayView<int> ML, ArrayView<int> sTc, int tcOff, ArrayView<int> sPen, ArrayView<float> sTmpF,
            int b, int nCount, int at, int dest, out int hSafe, out int hopsSafe, out float pathMeanSafe, out float pathLoseSafe)
        {
            const int O_MEAN = 0, O_LOSE = 50;
            hSafe = at; hopsSafe = NavWarp.Inf; pathMeanSafe = 0f; pathLoseSafe = 0f;
            if (dest < 0 || dest >= nCount) return;
            if (at == dest) { hopsSafe = 0; return; }
            for (int q = 0; q < nCount; q++) sTc[tcOff + q] = NavWarp.Inf;
            sTc[tcOff + dest] = 0;
            ulong openMask = 1UL << dest, doneMask = 0UL;
            while (openMask != 0)
            {
                int u = -1, cu = NavWarp.Inf;
                ulong m = openMask;
                while (m != 0)
                {
                    int q = IntrinsicMath.BitOperations.TrailingZeroCount(m);
                    m &= m - 1;
                    int cq = sTc[tcOff + q];
                    if (cq < cu) { cu = cq; u = q; }
                }
                if (u < 0 || u == at) break;
                ulong uBit = 1UL << u;
                openMask &= ~uBit;
                doneMask |= uBit;
                int deg = FreeMapGpu.Deg(ML, b, u);
                for (int k = 0; k < deg; k++)
                {
                    int v = FreeMapGpu.Adj(ML, b, u, k);
                    if (((doneMask >> v) & 1UL) != 0) continue;
                    int stepCost = 1 + (v != at && v != dest ? sPen[v] : 0);
                    int c = cu + stepCost;
                    if (c < sTc[tcOff + v]) { sTc[tcOff + v] = c; openMask |= 1UL << v; }
                }
            }
            int cur = at, steps = 0;
            for (int guard = 0; guard < 60 && cur != dest; guard++)
            {
                int best = cur, bc = NavWarp.Inf;
                int dg = FreeMapGpu.Deg(ML, b, cur);
                for (int k = 0; k < dg; k++)
                {
                    int v = FreeMapGpu.Adj(ML, b, cur, k);
                    int cv = sTc[tcOff + v];
                    if (cv < bc) { bc = cv; best = v; }
                }
                if (best == cur) { hopsSafe = NavWarp.Inf; return; }
                if (cur == at) hSafe = best;
                cur = best;
                steps++;
                if (cur != dest)
                {
                    pathMeanSafe = FX.Add(pathMeanSafe, sTmpF[O_MEAN + cur]);
                    pathLoseSafe = FX.Sub(1f, FX.Mul(FX.Sub(1f, pathLoseSafe), FX.Sub(1f, sTmpF[O_LOSE + cur])));
                }
            }
            hopsSafe = cur == dest ? steps : NavWarp.Inf;
        }

        /// <summary>1 warp per macro run: reduces DFS pair results, builds NavV2 features with 11-lane parallel Dijkstra, and packs UNAV batch.</summary>
        static void KernelNavV2Pack(ArrayView<RunSt> runs, DrvTabs t, NavUltraCtx nu, NavBufs nb, int nMacro)
        {
            int mi = Grid.IdxX, lane = Group.IdxX;
            var sSubBest = SharedMemory.Allocate<float>(12);
            var sValidIdx = SharedMemory.Allocate<byte>(12);
            var sValidSub = SharedMemory.Allocate<float>(12);
            var sPen = SharedMemory.Allocate<int>(50);
            var sTmpF = SharedMemory.Allocate<float>(100);       // [0..49] mean, [50..99] lose
            var sTc = SharedMemory.Allocate<int>(11 * 50);       // 11 private 50-node Dijkstra arrays (2200 B)
            var sSafeOk = SharedMemory.Allocate<byte>(12);
            var sSafeH = SharedMemory.Allocate<int>(12);
            var sSafeHops = SharedMemory.Allocate<int>(12);
            var sSafeMean = SharedMemory.Allocate<float>(12);
            var sSafeLose = SharedMemory.Allocate<float>(12);
            var sDirHops = SharedMemory.Allocate<int>(12);
            var sDestMean = SharedMemory.Allocate<float>(12);
            var sDestLose = SharedMemory.Allocate<float>(12);
            var sMeta = SharedMemory.Allocate<int>(8);
            var sBestF = SharedMemory.Allocate<float>(2);

            if (mi >= nMacro) return;
            int slot = nb.QMacro[mi];
            NavJob job = nb.Jobs[slot];
            int i = job.RunIdx, nc = job.nc, b = job.bL, e = job.eL, nCount = job.nL, at = job.at, goal = job.goal;
            bool useSv = job.sv.active != 0;
            bool navOn = job.NavOn != 0;
            var ML = t.ML; var NE = t.NE;
            var sWB = t.WB.SubView(i * Nav.WBN, Nav.WBN);
            var sExh = nb.Exh.SubView(slot * 50, 50);
            var sCand = nb.Cand.SubView(slot * 10, 10);
            var sCandTy = nb.CandTy.SubView(slot * 10, 10);
            var sLook = nb.Look.SubView(slot * 30, 30);

            // 1. Reduce exact sSubBest[0..nc-1] in deterministic order
            if (lane == 0)
            {
                float best = 0f; int bestFirst = -1;
                int lastTarget = job.ns.lastTarget;
                int pbOff = slot * 100;
                int d0Off = slot * 10;
                for (int i0 = 0; i0 < nc; i0++)
                {
                    int c0 = sCand[i0];
                    float hyst0 = c0 == lastTarget ? 0.015f : 0f;
                    float bi0 = -1e30f;
                    if ((nb.D0Ok[d0Off + i0] & 1) != 0)
                    {
                        float sc0 = nb.PairBest[pbOff + i0];
                        bi0 = sc0;
                        float cmp0 = sc0 + (sc0 > 0f ? hyst0 : 0f);
                        if (cmp0 > best + 1e-6f) { best = cmp0; bestFirst = c0; }
                    }
                    if ((nb.D0Ok[d0Off + i0] & 2) != 0)
                    {
                        int baseP = pbOff + 10 + i0 * (nc - 1);
                        for (int r1 = 0; r1 < nc - 1; r1++)
                        {
                            float sc = nb.PairBest[baseP + r1];
                            if (sc > bi0 + 1e-6f) bi0 = sc;
                            float cmp = sc + (sc > 0f ? hyst0 : 0f);
                            if (cmp > best + 1e-6f) { best = cmp; bestFirst = c0; }
                        }
                    }
                    sSubBest[i0] = bi0;
                }
                if (!navOn)
                {
                    job.Target = bestFirst;
                    job.SafeFirstStep = -1;
                    nb.Jobs[slot] = job;
                    sMeta[0] = 0;
                }
                else
                {
                    int vnc = 0;
                    for (int i0 = 0; i0 < nc; i0++)
                        if (sSubBest[i0] > -1e9f) { sValidIdx[vnc] = (byte)i0; vnc++; }
                    if ((nu.scope & 1) == 0 && vnc <= 0)
                    {
                        job.Target = -2;
                        job.SafeFirstStep = -1;
                        job.NavOn = 0;
                        nb.Jobs[slot] = job;
                        sMeta[0] = 0;
                    }
                    else
                    {
                        int supBestIdx = vnc;
                        float supBestVal = 0f;
                        if (bestFirst >= 0 && best > 1e-6f)
                        {
                            for (int vi = 0; vi < vnc; vi++)
                            {
                                int orig = sValidIdx[vi];
                                if (sCand[orig] == bestFirst) { supBestIdx = vi; supBestVal = sSubBest[orig]; break; }
                            }
                        }
                        int exitDest = useSv ? (job.sv.boss >= 0 ? job.sv.boss : NavWarp.SearchTargetS(ML, sWB, b, ref job.sv, at)) : goal;
                        if (exitDest < 0) exitDest = goal;
                        sMeta[0] = 1;
                        sMeta[1] = supBestIdx;
                        sMeta[2] = exitDest;
                        sMeta[7] = vnc;
                        sBestF[0] = supBestVal;
                    }
                }
            }
            Group.Barrier();
            if (sMeta[0] == 0) return;

            int supBestIdx2 = sMeta[1];
            int exitDest2 = sMeta[2];
            int vnc2 = sMeta[7];
            float supBestVal2 = sBestF[0];
            ulong rRev0 = runs[i].map.rev0;
            ulong rScout = runs[i].map.scoutedMask;
            float stormProg = useSv ? FX.Div((float)(job.sv.points - job.sv.phase1At), 35f) : 0f;
            int cfBase = i * UltraGpu.FStride + UltraGpu.FS_Cf;
            int uoBase = i * UltraGpu.UStride + UltraGpu.US_Cid;
            ulong terrMask = FreeMapGpu.TerrMask(ML, b);
            int maxCands = UltraNavGpu.ActiveMaxCands(nu.scope);
            int ctBase = slot * 24;

            if ((nu.scope & 1) != 0)
            {
                // 2a. Parallel per-node penalty/mean/lose across all 32 lanes
                int bossOrGoal = useSv ? job.sv.boss : goal;
                for (int v = lane; v < nCount; v += 32)
                {
                    int pen = 0; float nMean = 0f, nLose = 0f;
                    if (v != at && v != bossOrGoal && !FreeMapGpu.Bit(job.rAct, v))
                    {
                        bool vRev = FreeMapGpu.Bit(rRev0, v);
                        if (!vRev)
                        {
                            NavWarp.LookOfMasks(ML, NE, b, e, rRev0, rScout, v, out double lkm, out double lkl);
                            pen = 1000; nMean = (float)(lkm * 0.7); nLose = (float)(lkl * 0.7);
                        }
                        else
                        {
                            int vTy = FreeMapGpu.NodeType(ML, b, v);
                            if (vTy == (int)TileType.Battle)
                            {
                                NavWarp.LookOfMasks(ML, NE, b, e, rRev0, rScout, v, out double lkm, out double lkl);
                                pen = 1000; nMean = (float)lkm; nLose = (float)lkl;
                            }
                            else if (vTy == (int)TileType.EliteBattle)
                            {
                                NavWarp.LookOfMasks(ML, NE, b, e, rRev0, rScout, v, out double lkm, out double lkl);
                                pen = 4000; nMean = (float)lkm; nLose = (float)lkl;
                            }
                        }
                    }
                    sPen[v] = pen;
                    sTmpF[v] = nMean;
                    sTmpF[50 + v] = nLose;
                }
                Group.Barrier();

                // 2b. 11-lane parallel direct route + base feature build + safe-route Dijkstra!
                if (lane <= vnc2)
                {
                    int vi = lane;
                    nu.U16[uoBase + vi] = 0;
                    int cf = cfBase + vi * UWI.Mcd;
                    for (int j = 0; j < UWI.Mcd; j++) nu.F[cf + j] = 0f;
                    int orig = vi < vnc2 ? sValidIdx[vi] : -1;
                    int dest = vi < vnc2 ? sCand[orig] : exitDest2;
                    NavWarp.WalkDirectRouteS(ML, sWB, sTmpF, b, at, dest, out int hDir0, out int hops0, out float pathMean0, out float pathLose0);
                    sDirHops[vi] = hops0;

                    if (vi < vnc2)
                    {
                        int c = sCand[orig];
                        bool rev = FreeMapGpu.Bit(rRev0, c);
                        int ty = sCandTy[orig];
                        nu.F[cf + 1] = rev ? 1f : 0f;
                        if (rev)
                        {
                            if (ty == (int)TileType.Battle)           nu.F[cf + 2] = 1f;
                            else if (ty == (int)TileType.EliteBattle) nu.F[cf + 3] = 1f;
                            else if (ty == (int)TileType.Shop)        nu.F[cf + 4] = 1f;
                            else if (ty == (int)TileType.Rest)        nu.F[cf + 5] = 1f;
                            else if (ty == (int)TileType.Treasure)    nu.F[cf + 6] = 1f;
                            else if (ty == (int)TileType.Event)       nu.F[cf + 7] = 1f;
                            else                                      nu.F[cf + 8] = 1f;
                        }
                        bool isFight = !rev || ty == (int)TileType.Battle || ty == (int)TileType.EliteBattle;
                        float dMean = isFight ? (float)sLook[orig * 3] : 0f;
                        float dLose = isFight ? (float)sLook[orig * 3 + 1] : 0f;
                        sDestMean[vi] = dMean; sDestLose[vi] = dLose;

                        int hMe = NavWarp.SHd(sWB, at, c);
                        int hGoal = useSv ? NavWarp.SExh(sExh, c) : NavWarp.SHd(sWB, goal, c);
                        int supNeed = hMe != NavWarp.Inf ? NavWarp.SupplyOnPathS(ML, sWB, b, ref job.sv, at, c, hMe) : NavWarp.Inf;
                        bool supOk = hMe != NavWarp.Inf && supNeed != NavWarp.Inf && job.start0.supply >= supNeed;
                        bool inTerr = FreeMapGpu.Bit(terrMask, c);
                        float sub = sSubBest[orig];
                        sValidSub[vi] = sub;
                        bool isBest = vi == supBestIdx2;

                        nu.F[cf + 9]  = FX.Div((float)NavWarp.ClampInt(hMe, 0, 20), 10f);
                        nu.F[cf + 10] = hGoal == NavWarp.Inf ? 2.5f : FX.Div((float)NavWarp.ClampInt(hGoal, 0, 25), 10f);
                        nu.F[cf + 11] = NavWarp.Clamp(FX.Add(dMean, pathMean0), 0f, 2f);
                        nu.F[cf + 12] = NavWarp.Clamp(FX.Sub(1f, FX.Mul(FX.Sub(1f, dLose), FX.Sub(1f, pathLose0))), 0f, 1f);
                        nu.F[cf + 13] = supOk ? 1f : 0f;
                        nu.F[cf + 14] = inTerr ? 1f : 0f;
                        nu.F[cf + 15] = useSv ? 1f : 0f;
                        nu.F[cf + 16] = useSv ? NavWarp.Clamp(stormProg, -1f, 1.5f) : 0f;
                        nu.F[cf + 17] = NavWarp.Clamp(sub, -5f, 5f);
                        nu.F[cf + 18] = isBest ? 1f : 0f;
                        nu.F[cf + 19] = isBest ? 0f : NavWarp.Clamp(FX.Mul(FX.Sub(sub, supBestVal2), 2f), -10f, -1e-4f);
                        nb.CandTgt[ctBase + vi] = c;
                        nb.CandSafe[ctBase + vi] = -1;
                    }
                    else
                    {
                        sDestMean[vnc2] = 0f; sDestLose[vnc2] = 0f; sValidSub[vnc2] = 0f;
                        int hEx = useSv ? NavWarp.SExh(sExh, at) : NavWarp.SHd(sWB, goal, at);
                        bool supEx = hEx != NavWarp.Inf && job.start0.supply >= hEx * FreeMapParams.MoveSupply;
                        bool isBest = supBestIdx2 == vnc2;
                        nu.F[cf + 0]  = 1f;
                        nu.F[cf + 9]  = hEx == NavWarp.Inf ? 2.5f : FX.Div((float)NavWarp.ClampInt(hEx, 0, 25), 10f);
                        nu.F[cf + 11] = NavWarp.Clamp(FX.Add(0f, pathMean0), 0f, 2f);
                        nu.F[cf + 12] = NavWarp.Clamp(FX.Sub(1f, FX.Mul(FX.Sub(1f, 0f), FX.Sub(1f, pathLose0))), 0f, 1f);
                        nu.F[cf + 13] = supEx ? 1f : 0f;
                        nu.F[cf + 15] = useSv ? 1f : 0f;
                        nu.F[cf + 16] = useSv ? NavWarp.Clamp(stormProg, -1f, 1.5f) : 0f;
                        nu.F[cf + 18] = isBest ? 1f : 0f;
                        nu.F[cf + 19] = isBest ? 0f : NavWarp.Clamp(FX.Mul(FX.Sub(0f, supBestVal2), 2f), -10f, -1e-4f);
                        nb.CandTgt[ctBase + vnc2] = -2;
                        nb.CandSafe[ctBase + vnc2] = -1;
                    }

                    byte okSafe = 0;
                    if (hops0 != NavWarp.Inf && pathMean0 > 1e-4f && job.start0.supply >= hops0 * FreeMapParams.MoveSupply)
                    {
                        StepAvoidingFightsPar(ML, sTc, vi * 50, sPen, sTmpF, b, nCount, at, dest,
                            out int hSafe, out int hopsSafe, out float pathMeanSafe, out float pathLoseSafe);
                        if (hopsSafe != NavWarp.Inf && hSafe != at && hSafe != hDir0
                            && FX.Add(pathMeanSafe, 1e-4f) < pathMean0
                            && hopsSafe <= hops0 + 4
                            && job.start0.supply >= hopsSafe * FreeMapParams.MoveSupply)
                        {
                            okSafe = 1;
                            sSafeH[vi] = hSafe; sSafeHops[vi] = hopsSafe; sSafeMean[vi] = pathMeanSafe; sSafeLose[vi] = pathLoseSafe;
                        }
                    }
                    sSafeOk[vi] = okSafe;
                }
                Group.Barrier();

                if (lane == 0)
                {
                    int totalCands = vnc2 + 1;
                    for (int ci = 0; ci <= vnc2 && totalCands < maxCands; ci++)
                    {
                        if (sSafeOk[ci] == 0) continue;
                        int cfDir = cfBase + ci * UWI.Mcd;
                        int cfSafe = cfBase + totalCands * UWI.Mcd;
                        nu.U16[uoBase + totalCands] = 0;
                        for (int j = 0; j < UWI.Mcd; j++) nu.F[cfSafe + j] = 0f;
                        nu.F[cfSafe + 0] = ci == vnc2 ? 1.25f : 0.25f;
                        for (int j = 1; j <= 8; j++) nu.F[cfSafe + j] = nu.F[cfDir + j];
                        int hopsSafe = sSafeHops[ci], hops0 = sDirHops[ci];
                        nu.F[cfSafe + 9] = FX.Div((float)(ci == vnc2 ? NavWarp.ClampInt(hopsSafe, 0, 25) : NavWarp.ClampInt(hopsSafe, 0, 20)), 10f);
                        nu.F[cfSafe + 10] = nu.F[cfDir + 10];
                        float dMean = sDestMean[ci], dLose = sDestLose[ci];
                        nu.F[cfSafe + 11] = NavWarp.Clamp(FX.Add(dMean, sSafeMean[ci]), 0f, 2f);
                        nu.F[cfSafe + 12] = NavWarp.Clamp(FX.Sub(1f, FX.Mul(FX.Sub(1f, dLose), FX.Sub(1f, sSafeLose[ci]))), 0f, 1f);
                        nu.F[cfSafe + 13] = 1f;
                        nu.F[cfSafe + 14] = nu.F[cfDir + 14];
                        nu.F[cfSafe + 15] = nu.F[cfDir + 15];
                        nu.F[cfSafe + 16] = nu.F[cfDir + 16];
                        float extraStepPen = FX.Mul((float)(hopsSafe - hops0), 0.004f);
                        if (ci < vnc2)
                        {
                            float subSafe = FX.Sub(sValidSub[ci], extraStepPen);
                            nu.F[cfSafe + 17] = NavWarp.Clamp(subSafe, -5f, 5f);
                            nu.F[cfSafe + 18] = 0f;
                            nu.F[cfSafe + 19] = NavWarp.Clamp(FX.Mul(FX.Sub(subSafe, supBestVal2), 2f), -10f, -1e-4f);
                        }
                        else
                        {
                            float exSafe = -extraStepPen;
                            nu.F[cfSafe + 17] = 0f;
                            nu.F[cfSafe + 18] = 0f;
                            nu.F[cfSafe + 19] = NavWarp.Clamp(FX.Mul(FX.Sub(exSafe, supBestVal2), 2f), -10f, -1e-4f);
                        }
                        nb.CandTgt[ctBase + totalCands] = ci < vnc2 ? sCand[(int)sValidIdx[ci]] : -2;
                        nb.CandSafe[ctBase + totalCands] = sSafeH[ci];
                        totalCands++;
                    }
                    sMeta[3] = totalCands;
                }
            }
            else
            {
                // Nav v1 (scope & 1 == 0)
                if (lane == 0)
                {
                    float stormP1 = useSv ? (job.sv.points - job.sv.phase1At) / 35f : 0f;
                    for (int vi = 0; vi < vnc2; vi++)
                    {
                        int ci = sValidIdx[vi];
                        nu.U16[uoBase + vi] = 0;
                        int cf = cfBase + vi * UWI.Mcd;
                        for (int j = 0; j < UWI.Mcd; j++) nu.F[cf + j] = 0f;
                        int c = sCand[ci];
                        bool rev = FreeMapGpu.Bit(rRev0, c);
                        int ty = sCandTy[ci];
                        nu.F[cf + 1] = rev ? 1f : 0f;
                        if (rev)
                        {
                            if (ty == (int)TileType.Battle)           nu.F[cf + 2] = 1f;
                            else if (ty == (int)TileType.EliteBattle) nu.F[cf + 3] = 1f;
                            else if (ty == (int)TileType.Shop)        nu.F[cf + 4] = 1f;
                            else if (ty == (int)TileType.Rest)        nu.F[cf + 5] = 1f;
                            else if (ty == (int)TileType.Treasure)    nu.F[cf + 6] = 1f;
                            else if (ty == (int)TileType.Event)       nu.F[cf + 7] = 1f;
                            else                                      nu.F[cf + 8] = 1f;
                        }
                        int hMe = NavWarp.SHd(sWB, at, c);
                        int hGoal = useSv ? NavWarp.SExh(sExh, c) : NavWarp.SHd(sWB, goal, c);
                        bool isFight = !rev || ty == (int)TileType.Battle || ty == (int)TileType.EliteBattle;
                        float fMean = isFight ? (float)sLook[ci * 3] : 0f;
                        float fLose = isFight ? (float)sLook[ci * 3 + 1] : 0f;
                        int supNeed = hMe != NavWarp.Inf ? NavWarp.SupplyOnPathS(ML, sWB, b, ref job.sv, at, c, hMe) : NavWarp.Inf;
                        bool supOk = hMe != NavWarp.Inf && supNeed != NavWarp.Inf && job.start0.supply >= supNeed;
                        bool inTerr = FreeMapGpu.Bit(terrMask, c);
                        float sub = sSubBest[ci];
                        bool isBest = vi == supBestIdx2;
                        nu.F[cf + 9]  = (hMe > 20 ? 20 : (hMe < 0 ? 0 : hMe)) / 10f;
                        nu.F[cf + 10] = hGoal == NavWarp.Inf ? 2.5f : (hGoal > 25 ? 25 : (hGoal < 0 ? 0 : hGoal)) / 10f;
                        nu.F[cf + 11] = NavWarp.Clamp(fMean, 0f, 2f);
                        nu.F[cf + 12] = NavWarp.Clamp(fLose, 0f, 1f);
                        nu.F[cf + 13] = supOk ? 1f : 0f;
                        nu.F[cf + 14] = inTerr ? 1f : 0f;
                        nu.F[cf + 15] = useSv ? 1f : 0f;
                        nu.F[cf + 16] = useSv ? NavWarp.Clamp(stormP1, -1f, 1.5f) : 0f;
                        nu.F[cf + 17] = NavWarp.Clamp(sub, -5f, 5f);
                        nu.F[cf + 18] = isBest ? 1f : 0f;
                        nu.F[cf + 19] = isBest ? 0f : NavWarp.Clamp((sub - supBestVal2) * 2f, -10f, -1e-4f);
                        nb.CandTgt[ctBase + vi] = c;
                        nb.CandSafe[ctBase + vi] = -1;
                    }
                    {
                        nu.U16[uoBase + vnc2] = 0;
                        int cf = cfBase + vnc2 * UWI.Mcd;
                        for (int j = 0; j < UWI.Mcd; j++) nu.F[cf + j] = 0f;
                        int hEx = useSv ? NavWarp.SExh(sExh, at) : NavWarp.SHd(sWB, goal, at);
                        bool supEx = hEx != NavWarp.Inf && job.start0.supply >= hEx * FreeMapParams.MoveSupply;
                        bool isBest = supBestIdx2 == vnc2;
                        nu.F[cf + 0]  = 1f;
                        nu.F[cf + 9]  = hEx == NavWarp.Inf ? 2.5f : (hEx > 25 ? 25 : (hEx < 0 ? 0 : hEx)) / 10f;
                        nu.F[cf + 13] = supEx ? 1f : 0f;
                        nu.F[cf + 15] = useSv ? 1f : 0f;
                        nu.F[cf + 16] = useSv ? NavWarp.Clamp(stormP1, -1f, 1.5f) : 0f;
                        nu.F[cf + 18] = isBest ? 1f : 0f;
                        nu.F[cf + 19] = isBest ? 0f : NavWarp.Clamp((0f - supBestVal2) * 2f, -10f, -1e-4f);
                        nb.CandTgt[ctBase + vnc2] = -2;
                        nb.CandSafe[ctBase + vnc2] = -1;
                    }
                    sMeta[3] = vnc2 + 1;
                }
            }

            if (lane == 0)
            {
                int totalCands = sMeta[3];
                UltraNavGpu.PrepNavState(runs, t.RT, nu, i, out int nOwned, out int navOver);
                int bIdx = Atomic.Add(ref nb.Cnt[C_UnavB], 1);
                int cOff = Atomic.Add(ref nb.Cnt[C_UnavC], totalCands);
                nb.UnavSlot[bIdx] = slot;
                job.TotalCands = totalCands;
                job.SupBestIdx = supBestIdx2;
                job.NOwn = nOwned;
                job.NavOver = navOver;
                job.UnavBIdx = bIdx;
                job.UnavCOff = cOff;
                nb.Jobs[slot] = job;
                sMeta[4] = nOwned;
                sMeta[5] = bIdx;
                sMeta[6] = cOff;
            }
            Group.Barrier();

            // 3. Pack UNAV EncIn[bIdx, 92] and CandFeat[cOff..cOff+totalCands-1, 20] in 32-lane parallel
            int totC = sMeta[3], nOwn2 = sMeta[4], uBi = sMeta[5], uCOff = sMeta[6];
            int stOff = i * UltraGpu.FStride + UltraGpu.FS_St;
            int ownOff = i * UltraGpu.UStride + UltraGpu.US_Own;
            int encOff = uBi * UWI.EncIn;
            if (lane < UWI.Msd) nb.UnavEncIn[encOff + lane] = nu.F[stOff + lane];
            {
                int j = lane;
                float sum = 0f, mx = 0f;
                int oCnt = 0;
                if (nOwn2 > 0)
                {
                    mx = float.NegativeInfinity;
                    for (int k = 0; k < nOwn2; k++)
                    {
                        int oid = nu.U16[ownOff + k];
                        if (oid <= 0 || oid >= UWI.Vocab) continue;
                        float v = nu.NW[UWI.O_ItemEmb + oid * UWI.Emb + j];
                        sum += v;
                        if (v > mx) mx = v;
                        oCnt++;
                    }
                }
                if (oCnt > 0) sum *= 1f / oCnt;
                else mx = 0f;
                nb.UnavEncIn[encOff + UWI.Msd + j] = sum;
                nb.UnavEncIn[encOff + UWI.Msd + UWI.Emb + j] = mx;
            }
            for (int ci = 0; ci < totC; ci++)
            {
                int cIdx = uCOff + ci;
                if (lane == 0) { nb.UnavCandB[cIdx] = uBi; nb.UnavCandCi[cIdx] = ci; }
                if (lane < UWI.Mcd) nb.UnavCandFeat[(long)cIdx * UWI.Mcd + lane] = nu.F[cfBase + ci * UWI.Mcd + lane];
            }
        }

        /// <summary>1 thread per UNAV candidate: Sc0B + Ubase + Ttail -> TanhF -> Sc2 -> +cf[19] -> nu.F[FS_Lg].</summary>
        static void KernelUnavScore(NavUltraCtx nu, NavBufs nb, int cTot)
        {
            int c = Grid.IdxX * Group.DimX + Group.IdxX;
            if (c >= cTot) return;
            int bi = nb.UnavCandB[c];
            int ci = nb.UnavCandCi[c];
            int slot = nb.UnavSlot[bi];
            int runIdx = nb.Jobs[slot].RunIdx;
            int fo = runIdx * UltraGpu.FStride;
            var NW = nu.NW;
            float rawLogit = NW[UWI.O_Sc2B];
            int ubOff = bi * UWI.H;
            long ttOff = (long)c * UWI.H;
            for (int r = 0; r < UWI.H; r++)
                rawLogit += NW[UWI.O_Sc2W + r] * UltraMath.TanhF(NW[UWI.O_Sc0B + r] + nb.UnavUbase[ubOff + r] + nb.UnavTtail[ttOff + r]);
            nu.F[fo + UltraGpu.FS_Lg + ci] = nu.F[fo + UltraGpu.FS_Cf + ci * UWI.Mcd + 19] + rawLogit;
        }

        /// <summary>Small-batch UNAV warp kernel (when nUnavB <= smallNavB): runs ForwardNavWarp directly without cuBLAS.</summary>
        static void KernelUnavSmallWarp(NavUltraCtx nu, NavBufs nb, int nUnavB)
        {
            int bi = Grid.IdxX, lane = Group.IdxX;
            var sW = SharedMemory.Allocate<float>(608);
            if (bi >= nUnavB) return;
            int slot = nb.UnavSlot[bi];
            NavJob job = nb.Jobs[slot];
            int i = job.RunIdx;
            UltraNavGpu.ForwardNavWarp(nu.NW, nu.F, i * UltraGpu.FStride, nu.U16, i * UltraGpu.UStride, job.NOwn, job.TotalCands, sW, lane);
        }

        /// <summary>1 thread/run (32 thr/blk, per-thread shmem Dijkstra/PRNG): SelectNavPick + S4 survey + StormStep/AvoidFoe + MoveTo.</summary>
        static void KernelNavPost(ArrayView<RunSt> runs, DrvTabs t, NavUltraCtx nu, NavBufs nb, int cntNav)
        {
            var shTmpAll = SharedMemory.Allocate<int>(32 * 200);
            var shCostAll = SharedMemory.Allocate<double>(32 * 50);
            int lane = Group.IdxX;
            int slot = Grid.IdxX * Group.DimX + lane;
            if (slot >= cntNav) return;
            NavJob job = nb.Jobs[slot];
            if (job.Active == 0) return;

            int i = job.RunIdx;
            ref RunSt rsL = ref runs[i];
            NavSt nsL = job.ns;
            SvSt sv = job.sv;
            int b = job.bL;
            int at = rsL.map.me, goal = t.ML[b + MLI.Goal];
            int kind = job.Kind;
            var ML = t.ML; var RT = t.RT; var TT = t.TT;
            var sWB = t.WB.SubView(i * Nav.WBN, Nav.WBN);
            var sSmask = nb.Smask.SubView(slot * NavWarp.P4, NavWarp.P4);
            var sExh = nb.Exh.SubView(slot * 50, 50);
            var sSvc = nb.Svc.SubView(slot * 50, 50);
            var sTmp = shTmpAll.SubView(lane * 200, 200);
            var sCost = shCostAll.SubView(lane * 50, 50);

            int target = job.Target;
            int safeFirstStep = job.SafeFirstStep;
            if (job.NavOn != 0)
            {
                int navPick = UltraNavGpu.SelectNavPick(runs, nu, i, job.TotalCands, job.SupBestIdx, job.NOwn, job.NavOver, sTmp.SubView(0, 56));
                int ctBase = slot * 24;
                if (navPick >= 0 && navPick < job.TotalCands)
                {
                    safeFirstStep = nb.CandSafe[ctBase + navPick];
                    target = nb.CandTgt[ctBase + navPick];
                }
                else
                {
                    safeFirstStep = -1;
                    target = -2;
                }
            }

            if (kind == 0)
            {
                bool toExit = target < 0;
                if (toExit)
                {
                    if (sv.active == 0) { target = goal; rsL.tile.bossNear = 1; }
                    else
                    {
                        target = sv.boss >= 0 ? sv.boss : NavWarp.SearchTargetS(ML, sWB, b, ref sv, at);
                        if (target < 0) target = goal;
                        rsL.tile.bossNear = sv.boss >= 0 ? 1 : 0;
                    }
                }
                bool surveyAffordable = !FreeMapGpu.Bit(nsL.surveyAt, at) && Nav.CanSurveySafely(ML, b, ref rsL);
                bool hasFoeChase = rsL.map.foeAlive != 0 && rsL.map.foeMode == NavWarp.Chase;
                if (!toExit && target >= 0 && nsL.actions <= NavBot.MaxActions && NavWarp.SHd(sWB, at, target) <= FreeMapParams.SurveyRange && surveyAffordable && !hasFoeChase)
                {
                    int tt = FreeMapGpu.NodeType(ML, b, target);
                    bool tEnc = FreeMapGpu.Bit(rsL.map.scoutedMask, target) || (target == goal && tt == (int)TileType.Boss);
                    bool unknownFight = !tEnc && (!NavWarp.Revealed(ref rsL, target) || tt == (int)TileType.Battle || tt == (int)TileType.EliteBattle);
                    if (unknownFight && rsL.map.dead == 0 && rsL.map.contact == 0)
                    {
                        TileRoom.SetPerks(ref rsL.map, TileRoom.PerksOf(ref rsL, RT, TT));
                        rsL.drv.ev = FreeMapGpu.Survey(ML, b, ref rsL, RT);
                        rsL.map.rev0 |= rsL.map.knownMask;
                        nsL.surveyAt = FreeMapGpu.SetBit(nsL.surveyAt, at);
                        kind = 3;
                    }
                }
                if (kind == 0)
                {
                    bool stalled = nsL.sinceProgress >= 10 || Nav.IsOscillating(ref nsL);
                    if (nsL.detourTarget >= 0 && !NavWarp.IsStillValidTargetS(ML, sWB, b, ref nsL, ref sv, at, goal, nsL.detourTarget)) nsL.detourTarget = -1;
                    if (nsL.stallLockTarget >= 0 && !NavWarp.IsStillValidTargetS(ML, sWB, b, ref nsL, ref sv, at, goal, nsL.stallLockTarget)) nsL.stallLockTarget = -1;
                    if (stalled && rsL.map.foeAlive == 0 && nsL.stallLockTarget < 0)
                    {
                        nsL.stallLockTarget = (target >= 0 && target != at) ? target : goal;
                        nsL.sinceProgress = 0;
                    }
                    if (rsL.map.foeAlive == 0 && nsL.stallLockTarget >= 0)
                        target = nsL.stallLockTarget;

                    int h;
                    if (safeFirstStep >= 0 && safeFirstStep != at && FreeMapGpu.HasRoad(ML, b, at, safeFirstStep)
                        && nsL.stallLockTarget < 0 && nsL.detourTarget < 0)
                    {
                        h = safeFirstStep;
                        if (nsL.actions <= NavBot.MaxActions)
                            h = NavWarp.AvoidFoeStepS(ML, sWB, b, ref rsL, ref nsL, at, target, h);
                    }
                    else
                    {
                        h = sv.active != 0 ? NavWarp.StormStepS(ML, sCost, sTmp, sSmask, sWB, b, ref sv, at, target) : NavWarp.SNextStep(ML, sWB, b, at, target);
                        if (nsL.actions <= NavBot.MaxActions && nsL.stallLockTarget < 0)
                        {
                            h = NavWarp.TerritoryAwareStepS(ML, sTmp, sSmask, sSvc, sExh, sWB, b, ref rsL, ref nsL, ref sv, at, target, h);
                            if (nsL.detourTarget < 0 && stalled && rsL.map.foeAlive != 0)
                            {
                                nsL.detourTarget = (target >= 0 && target != at) ? target : goal;
                                nsL.sinceProgress = 0;
                            }
                            if (nsL.detourTarget >= 0)
                            {
                                int dd = NavWarp.DetourStepS(ML, sTmp, sWB, b, ref rsL, ref nsL, at, nsL.detourTarget);
                                if (dd >= 0) h = dd;
                                else h = sv.active != 0 ? NavWarp.StormStepS(ML, sCost, sTmp, sSmask, sWB, b, ref sv, at, nsL.detourTarget) : NavWarp.SNextStep(ML, sWB, b, at, nsL.detourTarget);
                            }
                            else h = NavWarp.AvoidFoeStepS(ML, sWB, b, ref rsL, ref nsL, at, target, h);
                        }
                    }
                    if (h < 0 || h == at || !FreeMapGpu.HasRoad(ML, b, at, h) || rsL.map.dead != 0 || rsL.map.contact != 0) kind = 4;
                    else
                    {
                        nsL.prevNode = at;
                        nsL.lastTarget = toExit ? -1 : target;
                        TileRoom.SetPerks(ref rsL.map, TileRoom.PerksOf(ref rsL, RT, TT));
                        rsL.drv.ev = FreeMapGpu.MoveTo(ML, b, ref rsL, h, RT);
                        rsL.map.rev0 |= rsL.map.knownMask;
                        kind = 1;
                    }
                }
            }
            rsL.drv.nav = nsL;
            int next = Drv.AMapEv;
            if (kind == 4) { rsL.drv.done = 1; rsL.drv.outcome = 3; next = Drv.ANone; }
            rsL.drv.act = Drv.AfterAct(ref rsL, next);
            t.Stat[i] = Drv.BackStat(ref rsL);
        }

        // =====================================================================
        //  Host State, Resource Management & Kernel Dispatch
        // =====================================================================
        const string WorldCublasTag = "world";
        static readonly object sInitLock = new object();
        static Accelerator sAcc;
        static bool sInitFailed;
        static bool sKernelsLoaded;
        static bool sLoggedStatus;

        static Action<AcceleratorStream, KernelConfig, ArrayView<RunSt>, DrvTabs, ArrayView<int>, int> sKShopOpen;
        static Action<AcceleratorStream, KernelConfig, ArrayView<RunSt>, DrvTabs, ArrayView<int>, int, ShopBufs> sKShopInit;
        static Action<AcceleratorStream, KernelConfig, ArrayView<RunSt>, DrvTabs, ArrayView<int>, int, ShopBufs> sKShopPrep;
        static Action<AcceleratorStream, KernelConfig, UltraCtx, ArrayView<int>, int, ShopBufs> sKShopPack;
        static Action<AcceleratorStream, KernelConfig, ArrayView<float>, ArrayView<float>, int, int, int> sKBiasTanh;
        static Action<AcceleratorStream, KernelConfig, ArrayView<float>, ArrayView<float>, int, int, int> sKBiasRelu;
        static Action<AcceleratorStream, KernelConfig, ArrayView<float>, ArrayView<float>, ArrayView<int>, ArrayView<float>, int> sKAddABaseRelu;
        static Action<AcceleratorStream, KernelConfig, ArrayView<float>, ShopBufs, int> sKUattSelf;
        static Action<AcceleratorStream, KernelConfig, ArrayView<float>, ShopBufs, int> sKUattCross;
        static Action<AcceleratorStream, KernelConfig, UltraCtx, ArrayView<int>, ShopBufs, int> sKShopCombine;
        static Action<AcceleratorStream, KernelConfig, ArrayView<RunSt>, DrvTabs, ArrayView<int>, ArrayView<int>, int, ShopBufs> sKShopApply;
        static Action<AcceleratorStream, KernelConfig, UltraCtx, ArrayView<int>, int, ShopBufs> sKShopSmall;

        static Action<AcceleratorStream, KernelConfig, ArrayView<RunSt>, DrvTabs, ArrayView<int>, int, NavUltraCtx, NavBufs> sKNavPre;
        static Action<AcceleratorStream, KernelConfig, DrvTabs, NavBufs, int> sKNavSv;
        static Action<AcceleratorStream, KernelConfig, DrvTabs, NavBufs, int> sKNavD0;
        static Action<AcceleratorStream, KernelConfig, DrvTabs, NavBufs, int> sKNavDfs;
        static Action<AcceleratorStream, KernelConfig, ArrayView<RunSt>, DrvTabs, NavUltraCtx, NavBufs, int> sKNavV2;
        static Action<AcceleratorStream, KernelConfig, NavUltraCtx, NavBufs, int> sKUnavScore;
        static Action<AcceleratorStream, KernelConfig, NavUltraCtx, NavBufs, int> sKUnavSmall;
        static Action<AcceleratorStream, KernelConfig, ArrayView<RunSt>, DrvTabs, NavUltraCtx, NavBufs, int> sKNavPost;

        // Device Buffers
        static int sCapShopB, sCapShopC, sCapNavB, sCapNavDfs, sCapNavC;
        static MemoryBuffer1D<int, Stride1D.Dense> dCnt;
        static PageLockedArray1D<int> sPinCnt;

        static MemoryBuffer1D<ShopSlot, Stride1D.Dense> dShopSlots;
        static MemoryBuffer1D<int, Stride1D.Dense> dShopQA, dShopQB, dCandRun, dCandCi, dUattOwnIds, dUattOwnCnt;
        static MemoryBuffer1D<float, Stride1D.Dense> dUmacEncIn, dUmacH1, dUmacE, dUmacUbase, dUmacCandTail, dUmacTtail, dBaseLogit;
        static MemoryBuffer1D<float, Stride1D.Dense> dUattState, dUattQSt, dUattEncIn, dUattHA0, dUattHSt, dUattQCtx, dUattABase;
        static MemoryBuffer1D<float, Stride1D.Dense> dUattScTail, dUattQCand, dUattSA0, dUattSA1;

        static MemoryBuffer1D<NavJob, Stride1D.Dense> dNavJobs;
        static MemoryBuffer1D<int, Stride1D.Dense> dNavQMacro, dNavQSvTab, dNavSharedBest, dNavTmpI, dNavCandTgt, dNavCandSafe;
        static MemoryBuffer1D<byte, Stride1D.Dense> dNavCand, dNavCandTy, dNavExh, dNavSvc, dNavShops, dNavD0Ok, dNavNext;
        static MemoryBuffer1D<sbyte, Stride1D.Dense> dNavShopCi;
        static MemoryBuffer1D<float, Stride1D.Dense> dNavUb, dNavD0Acc, dNavPairBest;
        static MemoryBuffer1D<double, Stride1D.Dense> dNavLook, dNavExitHp, dNavExitVar;
        static MemoryBuffer1D<ulong, Stride1D.Dense> dNavSmask;
        static MemoryBuffer1D<MacroSim, Stride1D.Dense> dNavD0Sim;
        static MemoryBuffer1D<NavDfsTask, Stride1D.Dense> dNavDfsTasks;
        static MemoryBuffer1D<int, Stride1D.Dense> dUnavSlot, dUnavCandB, dUnavCandCi;
        static MemoryBuffer1D<float, Stride1D.Dense> dUnavEncIn, dUnavH1, dUnavE, dUnavUbase, dUnavCandFeat, dUnavTtail;

        static int SmallShopB => int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_SPLIT_SHOP_SMALL"), out int v) && v >= 0 ? v : 8;
        static int SmallNavB => int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_SPLIT_NAV_SMALL"), out int v) && v >= 0 ? v : 8;
        static bool DisableSplitNav => Environment.GetEnvironmentVariable("GPUSIM_NO_SPLIT_NAV") == "1";
        static bool DisableSplitShop => Environment.GetEnvironmentVariable("GPUSIM_NO_SPLIT_SHOP") == "1";
        static bool WorldProf => Environment.GetEnvironmentVariable("GPUSIM_WORLD_PROF") == "1";

        // Profiling accumulators (active only when GPUSIM_WORLD_PROF=1)
        static long pShopWaves, pShopSteps, pShopRuns, pShopCands, pNavWaves, pNavRuns, pNavMacro, pNavDfs, pNavUnavB;
        static double pTShopOpen, pTShopPrep, pTShopPack, pTShopGemm, pTShopAtt, pTShopApply, pTShopSmall;
        static double pTNavPre, pTNavSv, pTNavD0, pTNavDfs, pTNavV2, pTNavUnav, pTNavPost;

        public static void PrintAndResetProf(System.Text.StringBuilder log = null)
        {
            if (!WorldProf || (pShopWaves == 0 && pNavWaves == 0)) return;
            double sSum = pTShopOpen + pTShopPrep + pTShopPack + pTShopGemm + pTShopAtt + pTShopApply + pTShopSmall;
            double nSum = pTNavPre + pTNavSv + pTNavD0 + pTNavDfs + pTNavV2 + pTNavUnav + pTNavPost;
            string l1 = $"[split-world-prof] SHOP waves={pShopWaves} steps={pShopSteps} runs={pShopRuns} cands={pShopCands} sum={sSum:F2}s (open={pTShopOpen:F2} prep={pTShopPrep:F2} pack={pTShopPack:F2} gemm={pTShopGemm:F2} att={pTShopAtt:F2} apply={pTShopApply:F2} small={pTShopSmall:F2})";
            string l2 = $"[split-world-prof] NAV  waves={pNavWaves} runs={pNavRuns} macro={pNavMacro} dfsTasks={pNavDfs} unavB={pNavUnavB} sum={nSum:F2}s (pre={pTNavPre:F2} sv={pTNavSv:F2} d0={pTNavD0:F2} dfs={pTNavDfs:F2} v2={pTNavV2:F2} unav={pTNavUnav:F2} post={pTNavPost:F2})";
            if (log != null) { log.AppendLine(l1); log.AppendLine(l2); }
            else { Console.WriteLine(l1); Console.WriteLine(l2); }
            pShopWaves = pShopSteps = pShopRuns = pShopCands = pNavWaves = pNavRuns = pNavMacro = pNavDfs = pNavUnavB = 0;
            pTShopOpen = pTShopPrep = pTShopPack = pTShopGemm = pTShopAtt = pTShopApply = pTShopSmall = 0;
            pTNavPre = pTNavSv = pTNavD0 = pTNavDfs = pTNavV2 = pTNavUnav = pTNavPost = 0;
        }

        static void DisposeAllResources()
        {
            CuBlasNative.ReleaseStreamHandle(WorldCublasTag);
            dCnt?.Dispose(); dCnt = null; sPinCnt?.Dispose(); sPinCnt = null;
            dShopSlots?.Dispose(); dShopSlots = null; dShopQA?.Dispose(); dShopQA = null; dShopQB?.Dispose(); dShopQB = null;
            dCandRun?.Dispose(); dCandRun = null; dCandCi?.Dispose(); dCandCi = null;
            dUattOwnIds?.Dispose(); dUattOwnIds = null; dUattOwnCnt?.Dispose(); dUattOwnCnt = null;
            dUmacEncIn?.Dispose(); dUmacEncIn = null; dUmacH1?.Dispose(); dUmacH1 = null; dUmacE?.Dispose(); dUmacE = null;
            dUmacUbase?.Dispose(); dUmacUbase = null; dUmacCandTail?.Dispose(); dUmacCandTail = null; dUmacTtail?.Dispose(); dUmacTtail = null; dBaseLogit?.Dispose(); dBaseLogit = null;
            dUattState?.Dispose(); dUattState = null; dUattQSt?.Dispose(); dUattQSt = null; dUattEncIn?.Dispose(); dUattEncIn = null;
            dUattHA0?.Dispose(); dUattHA0 = null; dUattHSt?.Dispose(); dUattHSt = null; dUattQCtx?.Dispose(); dUattQCtx = null; dUattABase?.Dispose(); dUattABase = null;
            dUattScTail?.Dispose(); dUattScTail = null; dUattQCand?.Dispose(); dUattQCand = null; dUattSA0?.Dispose(); dUattSA0 = null; dUattSA1?.Dispose(); dUattSA1 = null;

            dNavJobs?.Dispose(); dNavJobs = null; dNavQMacro?.Dispose(); dNavQMacro = null; dNavQSvTab?.Dispose(); dNavQSvTab = null;
            dNavSharedBest?.Dispose(); dNavSharedBest = null; dNavTmpI?.Dispose(); dNavTmpI = null; dNavCandTgt?.Dispose(); dNavCandTgt = null; dNavCandSafe?.Dispose(); dNavCandSafe = null;
            dNavCand?.Dispose(); dNavCand = null; dNavCandTy?.Dispose(); dNavCandTy = null; dNavExh?.Dispose(); dNavExh = null;
            dNavSvc?.Dispose(); dNavSvc = null; dNavShops?.Dispose(); dNavShops = null; dNavD0Ok?.Dispose(); dNavD0Ok = null; dNavNext?.Dispose(); dNavNext = null;
            dNavShopCi?.Dispose(); dNavShopCi = null; dNavUb?.Dispose(); dNavUb = null; dNavD0Acc?.Dispose(); dNavD0Acc = null; dNavPairBest?.Dispose(); dNavPairBest = null;
            dNavLook?.Dispose(); dNavLook = null; dNavExitHp?.Dispose(); dNavExitHp = null; dNavExitVar?.Dispose(); dNavExitVar = null;
            dNavSmask?.Dispose(); dNavSmask = null; dNavD0Sim?.Dispose(); dNavD0Sim = null; dNavDfsTasks?.Dispose(); dNavDfsTasks = null;
            dUnavSlot?.Dispose(); dUnavSlot = null; dUnavCandB?.Dispose(); dUnavCandB = null; dUnavCandCi?.Dispose(); dUnavCandCi = null;
            dUnavEncIn?.Dispose(); dUnavEncIn = null; dUnavH1?.Dispose(); dUnavH1 = null; dUnavE?.Dispose(); dUnavE = null;
            dUnavUbase?.Dispose(); dUnavUbase = null; dUnavCandFeat?.Dispose(); dUnavCandFeat = null; dUnavTtail?.Dispose(); dUnavTtail = null;

            sCapShopB = sCapShopC = sCapNavB = sCapNavDfs = sCapNavC = 0;
            sKernelsLoaded = false;
            sAcc = null;
        }

        public static void ReleaseTransient()
        {
            lock (sInitLock) { DisposeAllResources(); }
        }

        public static void EnsureInitialized(Accelerator acc, bool serve, ref int cubinHits, ref int cubinTotal)
        {
            if (ParseMode() == SplitWorldMode.Off) return;
            if (!(acc is CudaAccelerator cudaAcc) || !CuBlasNative.IsAvailable) return;
            lock (sInitLock)
            {
                if (sAcc != null && !ReferenceEquals(sAcc, acc)) DisposeAllResources();
                if (sInitFailed) return;
                if (sKernelsLoaded && ReferenceEquals(sAcc, acc)) return;

                try
                {
                    Gpu.SetCurrentContext(cudaAcc);
                    cudaAcc.Bind();
                    var cublas = CuBlasNative.GetOrCreateStreamHandle(cudaAcc, cudaAcc.DefaultStream, WorldCublasTag);
                    if (cublas == null || !cublas.Valid) { sInitFailed = true; return; }

                    int dfsReg = int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_SPLIT_DFS_REG"), out int dr) ? dr : 128;
                    var reqs = new List<(MethodInfo mi, int maxRegs)>
                    {
                        (((Action<ArrayView<RunSt>, DrvTabs, ArrayView<int>, int>)KernelShopOpen).Method, 0),
                        (((Action<ArrayView<RunSt>, DrvTabs, ArrayView<int>, int, ShopBufs>)KernelShopInitSlots).Method, 0),
                        (((Action<ArrayView<RunSt>, DrvTabs, ArrayView<int>, int, ShopBufs>)KernelShopPrepStep).Method, 0),
                        (((Action<UltraCtx, ArrayView<int>, int, ShopBufs>)KernelShopPackNeural).Method, 0),
                        (((Action<ArrayView<float>, ArrayView<float>, int, int, int>)KernelBiasTanh).Method, 0),
                        (((Action<ArrayView<float>, ArrayView<float>, int, int, int>)KernelBiasRelu).Method, 0),
                        (((Action<ArrayView<float>, ArrayView<float>, ArrayView<int>, ArrayView<float>, int>)KernelUattAddABaseBiasRelu).Method, 0),
                        (((Action<ArrayView<float>, ShopBufs, int>)KernelUattSelfAtt).Method, 0),
                        (((Action<ArrayView<float>, ShopBufs, int>)KernelUattCrossAtt).Method, 0),
                        (((Action<UltraCtx, ArrayView<int>, ShopBufs, int>)KernelShopCombineLogits).Method, 0),
                        (((Action<ArrayView<RunSt>, DrvTabs, ArrayView<int>, ArrayView<int>, int, ShopBufs>)KernelShopApplyStep).Method, 0),
                        (((Action<UltraCtx, ArrayView<int>, int, ShopBufs>)KernelShopEvalSmallWarp).Method, 0),

                        (((Action<ArrayView<RunSt>, DrvTabs, ArrayView<int>, int, NavUltraCtx, NavBufs>)KernelNavPre).Method, 0),
                        (((Action<DrvTabs, NavBufs, int>)KernelNavSvTables).Method, 0),
                        (((Action<DrvTabs, NavBufs, int>)KernelNavD0Expand).Method, 0),
                        (((Action<DrvTabs, NavBufs, int>)KernelNavDfsWarp).Method, dfsReg),
                        (((Action<ArrayView<RunSt>, DrvTabs, NavUltraCtx, NavBufs, int>)KernelNavV2Pack).Method, 0),
                        (((Action<NavUltraCtx, NavBufs, int>)KernelUnavScore).Method, 0),
                        (((Action<NavUltraCtx, NavBufs, int>)KernelUnavSmallWarp).Method, 0),
                        (((Action<ArrayView<RunSt>, DrvTabs, NavUltraCtx, NavBufs, int>)KernelNavPost).Method, 0),
                    };

                    var specs = Gpu.PrepareExplicitKernelsParallel(cudaAcc, reqs);
                    for (int k = 0; k < specs.Length; k++)
                    {
                        cubinTotal++;
                        if (specs[k].CacheHit) cubinHits++;
                    }
                    Gpu.PrecompileCubinsParallel(cudaAcc, specs);

                    sKShopOpen     = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<RunSt>, DrvTabs, ArrayView<int>, int>>(cudaAcc, specs[0]);
                    sKShopInit     = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<RunSt>, DrvTabs, ArrayView<int>, int, ShopBufs>>(cudaAcc, specs[1]);
                    sKShopPrep     = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<RunSt>, DrvTabs, ArrayView<int>, int, ShopBufs>>(cudaAcc, specs[2]);
                    sKShopPack     = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, UltraCtx, ArrayView<int>, int, ShopBufs>>(cudaAcc, specs[3]);
                    sKBiasTanh     = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<float>, ArrayView<float>, int, int, int>>(cudaAcc, specs[4]);
                    sKBiasRelu     = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<float>, ArrayView<float>, int, int, int>>(cudaAcc, specs[5]);
                    sKAddABaseRelu = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<float>, ArrayView<float>, ArrayView<int>, ArrayView<float>, int>>(cudaAcc, specs[6]);
                    sKUattSelf     = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<float>, ShopBufs, int>>(cudaAcc, specs[7]);
                    sKUattCross    = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<float>, ShopBufs, int>>(cudaAcc, specs[8]);
                    sKShopCombine  = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, UltraCtx, ArrayView<int>, ShopBufs, int>>(cudaAcc, specs[9]);
                    sKShopApply    = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<RunSt>, DrvTabs, ArrayView<int>, ArrayView<int>, int, ShopBufs>>(cudaAcc, specs[10]);
                    sKShopSmall    = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, UltraCtx, ArrayView<int>, int, ShopBufs>>(cudaAcc, specs[11]);

                    sKNavPre       = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<RunSt>, DrvTabs, ArrayView<int>, int, NavUltraCtx, NavBufs>>(cudaAcc, specs[12]);
                    sKNavSv        = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, DrvTabs, NavBufs, int>>(cudaAcc, specs[13]);
                    sKNavD0        = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, DrvTabs, NavBufs, int>>(cudaAcc, specs[14]);
                    sKNavDfs       = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, DrvTabs, NavBufs, int>>(cudaAcc, specs[15]);
                    sKNavV2        = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<RunSt>, DrvTabs, NavUltraCtx, NavBufs, int>>(cudaAcc, specs[16]);
                    sKUnavScore    = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, NavUltraCtx, NavBufs, int>>(cudaAcc, specs[17]);
                    sKUnavSmall    = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, NavUltraCtx, NavBufs, int>>(cudaAcc, specs[18]);
                    sKNavPost      = Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<RunSt>, DrvTabs, NavUltraCtx, NavBufs, int>>(cudaAcc, specs[19]);

                    sAcc = acc;
                    sKernelsLoaded = true;

                    if (!sLoggedStatus || WorldProf)
                    {
                        sLoggedStatus = true;
                        var kiPrep = Gpu.KernelInfo(sKShopPrep, 32);
                        var kiCross = Gpu.KernelInfo(sKUattCross, 128);
                        var kiApply = Gpu.KernelInfo(sKShopApply, 32);
                        var kiDfs = Gpu.KernelInfo(sKNavDfs, 32);
                        var kiV2 = Gpu.KernelInfo(sKNavV2, 32);
                        var kiPost = Gpu.KernelInfo(sKNavPost, 32);
                        Console.WriteLine($"[split-world] active: {StatusSummary()} | ShopPrep(reg={kiPrep.regs} loc={kiPrep.local} occ={kiPrep.blocksPerSm}/SM) CrossAtt(reg={kiCross.regs} occ={kiCross.blocksPerSm}/SM) ShopApply(reg={kiApply.regs} occ={kiApply.blocksPerSm}/SM) | NavDfs(reg={kiDfs.regs} loc={kiDfs.local} occ={kiDfs.blocksPerSm}/SM) NavV2(reg={kiV2.regs} occ={kiV2.blocksPerSm}/SM) NavPost(reg={kiPost.regs} occ={kiPost.blocksPerSm}/SM)");
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("[split-world] Init failed, falling back to warp kernels: " + ex.Message);
                    DisposeAllResources();
                    sInitFailed = true;
                }
            }
        }

        static void EnsureCnt(Accelerator acc)
        {
            if (dCnt == null) dCnt = acc.Allocate1D<int>(C_Count);
            if (sPinCnt == null) sPinCnt = acc.AllocatePageLocked1D<int>(C_Count);
        }

        static void ReadCnt(CudaAccelerator cudaAcc, AcceleratorStream stream)
        {
            dCnt.View.CopyToPageLockedAsync(stream, sPinCnt);
            Gpu.SynchronizeStream(cudaAcc, stream);
        }

        static void ZeroCnt(CudaAccelerator cudaAcc, AcceleratorStream stream)
        {
            Gpu.MemsetD32Async(cudaAcc, dCnt.NativePtr, 0U, C_Count, stream);
        }

        static void EnsureShopCapacity(Accelerator acc, int slots)
        {
            EnsureCnt(acc);
            if (slots > sCapShopB)
            {
                int cap = Math.Max(slots, Math.Max(512, sCapShopB + (sCapShopB >> 1)));
                dShopSlots?.Dispose(); dShopSlots = acc.Allocate1D<ShopSlot>(cap);
                dShopQA?.Dispose(); dShopQA = acc.Allocate1D<int>(cap);
                dShopQB?.Dispose(); dShopQB = acc.Allocate1D<int>(cap);
                dUattOwnIds?.Dispose(); dUattOwnIds = acc.Allocate1D<int>((long)cap * UltraGpu.MaxOwned);
                dUattOwnCnt?.Dispose(); dUattOwnCnt = acc.Allocate1D<int>(cap);
                dUmacEncIn?.Dispose(); dUmacEncIn = acc.Allocate1D<float>((long)cap * UWI.EncIn);
                dUmacH1?.Dispose(); dUmacH1 = acc.Allocate1D<float>((long)cap * UWI.H);
                dUmacE?.Dispose(); dUmacE = acc.Allocate1D<float>((long)cap * UWI.H);
                dUmacUbase?.Dispose(); dUmacUbase = acc.Allocate1D<float>((long)cap * UWI.H);
                dUattState?.Dispose(); dUattState = acc.Allocate1D<float>((long)cap * AWI.Msd);
                dUattQSt?.Dispose(); dUattQSt = acc.Allocate1D<float>((long)cap * AWI.D);
                dUattEncIn?.Dispose(); dUattEncIn = acc.Allocate1D<float>((long)cap * AWI.EncIn);
                dUattHA0?.Dispose(); dUattHA0 = acc.Allocate1D<float>((long)cap * AWI.HEnc);
                dUattHSt?.Dispose(); dUattHSt = acc.Allocate1D<float>((long)cap * AWI.HCtx);
                dUattQCtx?.Dispose(); dUattQCtx = acc.Allocate1D<float>((long)cap * AWI.D);
                dUattABase?.Dispose(); dUattABase = acc.Allocate1D<float>((long)cap * AWI.HEnc);
                sCapShopB = cap;
            }
            int needC = sCapShopB * UltraGpu.MaxCands;
            if (needC > sCapShopC)
            {
                dCandRun?.Dispose(); dCandRun = acc.Allocate1D<int>(needC);
                dCandCi?.Dispose(); dCandCi = acc.Allocate1D<int>(needC);
                dUmacCandTail?.Dispose(); dUmacCandTail = acc.Allocate1D<float>((long)needC * UmacTailCols);
                dUmacTtail?.Dispose(); dUmacTtail = acc.Allocate1D<float>((long)needC * UWI.H);
                dBaseLogit?.Dispose(); dBaseLogit = acc.Allocate1D<float>(needC);
                dUattScTail?.Dispose(); dUattScTail = acc.Allocate1D<float>((long)needC * UattTailCols);
                dUattQCand?.Dispose(); dUattQCand = acc.Allocate1D<float>((long)needC * AWI.D);
                dUattSA0?.Dispose(); dUattSA0 = acc.Allocate1D<float>((long)needC * AWI.HEnc);
                dUattSA1?.Dispose(); dUattSA1 = acc.Allocate1D<float>((long)needC * AWI.HSc1);
                sCapShopC = needC;
            }
        }

        static ShopBufs MakeShopBufs() => new ShopBufs
        {
            Slots = dShopSlots.View, QA = dShopQA.View, QB = dShopQB.View, Cnt = dCnt.View,
            CandRun = dCandRun.View, CandCi = dCandCi.View, UattOwnIds = dUattOwnIds.View, UattOwnCnt = dUattOwnCnt.View,
            UmacEncIn = dUmacEncIn.View, UmacH1 = dUmacH1.View, UmacE = dUmacE.View, UmacUbase = dUmacUbase.View,
            UmacCandTail = dUmacCandTail.View, UmacTtail = dUmacTtail.View, BaseLogit = dBaseLogit.View,
            UattState = dUattState.View, UattQSt = dUattQSt.View, UattEncIn = dUattEncIn.View, UattHA0 = dUattHA0.View,
            UattHSt = dUattHSt.View, UattQCtx = dUattQCtx.View, UattABase = dUattABase.View,
            UattScTail = dUattScTail.View, UattQCand = dUattQCand.View, UattSA0 = dUattSA0.View, UattSA1 = dUattSA1.View,
        };

        static void EnsureNavCapacity(Accelerator acc, int slots)
        {
            EnsureCnt(acc);
            if (slots > sCapNavB)
            {
                int cap = Math.Max(slots, Math.Max(512, sCapNavB + (sCapNavB >> 1)));
                dNavJobs?.Dispose(); dNavJobs = acc.Allocate1D<NavJob>(cap);
                dNavQMacro?.Dispose(); dNavQMacro = acc.Allocate1D<int>(cap);
                dNavQSvTab?.Dispose(); dNavQSvTab = acc.Allocate1D<int>(cap * 10);
                dNavSharedBest?.Dispose(); dNavSharedBest = acc.Allocate1D<int>(cap * 10);
                dNavTmpI?.Dispose(); dNavTmpI = acc.Allocate1D<int>((long)cap * 256);
                dNavCandTgt?.Dispose(); dNavCandTgt = acc.Allocate1D<int>(cap * 24);
                dNavCandSafe?.Dispose(); dNavCandSafe = acc.Allocate1D<int>(cap * 24);
                dNavCand?.Dispose(); dNavCand = acc.Allocate1D<byte>(cap * 10);
                dNavCandTy?.Dispose(); dNavCandTy = acc.Allocate1D<byte>(cap * 10);
                dNavExh?.Dispose(); dNavExh = acc.Allocate1D<byte>(cap * 50);
                dNavSvc?.Dispose(); dNavSvc = acc.Allocate1D<byte>(cap * 50);
                dNavShops?.Dispose(); dNavShops = acc.Allocate1D<byte>(cap * 24);
                dNavShopCi?.Dispose(); dNavShopCi = acc.Allocate1D<sbyte>(cap * 24);
                dNavD0Ok?.Dispose(); dNavD0Ok = acc.Allocate1D<byte>(cap * 10);
                dNavNext?.Dispose(); dNavNext = acc.Allocate1D<byte>((long)cap * 500);
                dNavUb?.Dispose(); dNavUb = acc.Allocate1D<float>(cap * 10);
                dNavD0Acc?.Dispose(); dNavD0Acc = acc.Allocate1D<float>(cap * 10);
                dNavPairBest?.Dispose(); dNavPairBest = acc.Allocate1D<float>((long)cap * 100);
                dNavLook?.Dispose(); dNavLook = acc.Allocate1D<double>(cap * 30);
                dNavExitHp?.Dispose(); dNavExitHp = acc.Allocate1D<double>((long)cap * ExitPerSlot);
                dNavExitVar?.Dispose(); dNavExitVar = acc.Allocate1D<double>((long)cap * ExitPerSlot);
                dNavSmask?.Dispose(); dNavSmask = acc.Allocate1D<ulong>((long)cap * NavWarp.P4);
                dNavD0Sim?.Dispose(); dNavD0Sim = acc.Allocate1D<MacroSim>(cap * 10);
                dUnavSlot?.Dispose(); dUnavSlot = acc.Allocate1D<int>(cap);
                dUnavEncIn?.Dispose(); dUnavEncIn = acc.Allocate1D<float>((long)cap * UWI.EncIn);
                dUnavH1?.Dispose(); dUnavH1 = acc.Allocate1D<float>((long)cap * UWI.H);
                dUnavE?.Dispose(); dUnavE = acc.Allocate1D<float>((long)cap * UWI.H);
                dUnavUbase?.Dispose(); dUnavUbase = acc.Allocate1D<float>((long)cap * UWI.H);
                sCapNavB = cap;
            }
            int needDfs = sCapNavB * 90;
            if (needDfs > sCapNavDfs)
            {
                dNavDfsTasks?.Dispose(); dNavDfsTasks = acc.Allocate1D<NavDfsTask>(needDfs);
                sCapNavDfs = needDfs;
            }
            int needC = sCapNavB * UltraNavGpu.MaxNavCands;
            if (needC > sCapNavC)
            {
                dUnavCandB?.Dispose(); dUnavCandB = acc.Allocate1D<int>(needC);
                dUnavCandCi?.Dispose(); dUnavCandCi = acc.Allocate1D<int>(needC);
                dUnavCandFeat?.Dispose(); dUnavCandFeat = acc.Allocate1D<float>((long)needC * UWI.Mcd);
                dUnavTtail?.Dispose(); dUnavTtail = acc.Allocate1D<float>((long)needC * UWI.H);
                sCapNavC = needC;
            }
        }

        static NavBufs MakeNavBufs() => new NavBufs
        {
            Jobs = dNavJobs.View, QMacro = dNavQMacro.View, QSvTab = dNavQSvTab.View, Cnt = dCnt.View,
            Cand = dNavCand.View, CandTy = dNavCandTy.View, Exh = dNavExh.View, Svc = dNavSvc.View,
            Shops = dNavShops.View, ShopCi = dNavShopCi.View, D0Ok = dNavD0Ok.View, Next = dNavNext.View,
            Ub = dNavUb.View, D0Acc = dNavD0Acc.View, PairBest = dNavPairBest.View,
            Look = dNavLook.View, ExitHp = dNavExitHp.View, ExitVar = dNavExitVar.View,
            Smask = dNavSmask.View, D0Sim = dNavD0Sim.View, SharedBest = dNavSharedBest.View,
            TmpI = dNavTmpI.View, CandTgt = dNavCandTgt.View, CandSafe = dNavCandSafe.View,
            DfsTasks = dNavDfsTasks.View,
            UnavSlot = dUnavSlot.View, UnavCandB = dUnavCandB.View, UnavCandCi = dUnavCandCi.View,
            UnavEncIn = dUnavEncIn.View, UnavH1 = dUnavH1.View, UnavE = dUnavE.View,
            UnavUbase = dUnavUbase.View, UnavCandFeat = dUnavCandFeat.View, UnavTtail = dUnavTtail.View,
        };

        // =====================================================================
        //  PUBLIC ENTRY 1: TryExecuteShopWave (OpenShop + Glue + Batched UMAC+UATT Shop Loop)
        // =====================================================================
        public static bool TryExecuteShopWave(
            Accelerator acc,
            AcceleratorStream stream,
            ArrayView<RunSt> dRuns,
            DrvTabs tabs,
            ArrayView<int> qShop,
            int cShop,
            IntPtr uwPtr,
            IntPtr awPtr,
            Action<ArrayView<int>, int, bool> glueRun,
            bool serve)
        {
            if (DisableSplitShop || cShop <= 0) return false;
            var mode = ParseMode();
            if (mode == SplitWorldMode.Off || uwPtr == IntPtr.Zero || awPtr == IntPtr.Zero) return false;
            if (tabs.U.mode == 0 || tabs.U.attLoaded == 0) return false;
            const int FullShopFlags = AWI.FlagShop | AWI.FlagShopFull | AWI.FlagShopTermExch;
            if ((tabs.U.attFlags & FullShopFlags) != FullShopFlags) return false;
            if (!(acc is CudaAccelerator cudaAcc) || !CuBlasNative.IsAvailable) return false;

            int dh = 0, dt = 0;
            EnsureInitialized(acc, serve, ref dh, ref dt);
            if (sInitFailed || !sKernelsLoaded) return false;

            Gpu.SetCurrentContext(cudaAcc);
            cudaAcc.Bind();
            var cublas = CuBlasNative.GetOrCreateStreamHandle(cudaAcc, stream, WorldCublasTag);
            if (cublas == null || !cublas.Valid) return false;

            bool useTf32 = mode == SplitWorldMode.Tf32;
            bool prof = WorldProf;
            Stopwatch sw = prof ? Stopwatch.StartNew() : null;
            double t0 = 0;

            // Step 0: OpenShop (1 thread/run, 32 thr/blk for max SM spread on small waves) + GlueRun (push: false) to advance AOpenShop -> AShop
            if (prof) { pShopWaves++; pShopRuns += cShop; t0 = sw.Elapsed.TotalSeconds; }
            sKShopOpen(stream, new KernelConfig((cShop + 31) / 32, 32), dRuns, tabs, qShop, cShop);
            glueRun(qShop, cShop, false);
            if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); pTShopOpen += sw.Elapsed.TotalSeconds - t0; }

            int smallB = SmallShopB;
            for (int off = 0; off < cShop; off += MaxWorldChunk)
            {
                int chunk = Math.Min(MaxWorldChunk, cShop - off);
                var qSub = qShop.SubView(off, chunk);
                EnsureShopCapacity(acc, chunk);
                var sb = MakeShopBufs();

                ZeroCnt(cudaAcc, stream);
                sKShopInit(stream, new KernelConfig((chunk + 31) / 32, 32), dRuns, tabs, qSub, chunk, sb);
                ReadCnt(cudaAcc, stream);
                int activeCnt = sPinCnt[C_ShopAct];
                int bank = 0;

                for (int step = 0; step < 32 && activeCnt > 0; step++)
                {
                    if (prof) pShopSteps++;
                    var qCur = bank == 0 ? dShopQA.View : dShopQB.View;
                    var qNxt = bank == 0 ? dShopQB.View : dShopQA.View;

                    ZeroCnt(cudaAcc, stream);
                    if (prof) t0 = sw.Elapsed.TotalSeconds;
                    sKShopPrep(stream, new KernelConfig((activeCnt + 31) / 32, 32), dRuns, tabs, qCur, activeCnt, sb);

                    if (activeCnt <= smallB)
                    {
                        if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTShopPrep += t1 - t0; t0 = t1; }
                        sKShopSmall(stream, new KernelConfig(activeCnt, 32), tabs.U, qCur, activeCnt, sb);
                        if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTShopSmall += t1 - t0; t0 = t1; }
                        sKShopApply(stream, new KernelConfig((activeCnt + 31) / 32, 32), dRuns, tabs, qCur, qNxt, activeCnt, sb);
                        ReadCnt(cudaAcc, stream);
                        if (prof) { pTShopApply += sw.Elapsed.TotalSeconds - t0; pShopCands += sPinCnt[C_ShopCands]; }
                        activeCnt = sPinCnt[C_ShopAct];
                    }
                    else
                    {
                        ReadCnt(cudaAcc, stream);
                        if (prof) { double t1 = sw.Elapsed.TotalSeconds; pTShopPrep += t1 - t0; t0 = t1; }
                        int cTot = sPinCnt[C_ShopCands];
                        if (prof) pShopCands += cTot;
                        if (cTot > 0)
                        {
                            sKShopPack(stream, new KernelConfig(activeCnt, 32), tabs.U, qCur, activeCnt, sb);
                            if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTShopPack += t1 - t0; t0 = t1; }

                            // --- UMAC Batched cuBLAS ---
                            IntPtr pUEnc0W = IntPtr.Add(uwPtr, UWI.O_Enc0W * sizeof(float));
                            IntPtr pUEnc2W = IntPtr.Add(uwPtr, UWI.O_Enc2W * sizeof(float));
                            IntPtr pUSc0Trunk = IntPtr.Add(uwPtr, UWI.O_Sc0W * sizeof(float));
                            IntPtr pUSc0Tail = IntPtr.Add(uwPtr, (UWI.O_Sc0W + UWI.H) * sizeof(float));

                            if (cublas.GemmRowMajorABt(activeCnt, UWI.H, UWI.EncIn, dUmacEncIn.NativePtr, UWI.EncIn, pUEnc0W, UWI.EncIn, dUmacH1.NativePtr, UWI.H, useTf32) != 0)
                                throw new Exception("SplitWorld UMAC Enc0 GEMM failed");
                            int totUH = activeCnt * UWI.H;
                            sKBiasTanh(stream, new KernelConfig((totUH + 255) / 256, 256), dUmacH1.View, tabs.U.W, UWI.O_Enc0B, UWI.H, totUH);

                            if (cublas.GemmRowMajorABt(activeCnt, UWI.H, UWI.H, dUmacH1.NativePtr, UWI.H, pUEnc2W, UWI.H, dUmacE.NativePtr, UWI.H, useTf32) != 0)
                                throw new Exception("SplitWorld UMAC Enc2 GEMM failed");
                            sKBiasTanh(stream, new KernelConfig((totUH + 255) / 256, 256), dUmacE.View, tabs.U.W, UWI.O_Enc2B, UWI.H, totUH);

                            if (cublas.GemmRowMajorABt(activeCnt, UWI.H, UWI.H, dUmacE.NativePtr, UWI.H, pUSc0Trunk, UWI.ScIn, dUmacUbase.NativePtr, UWI.H, useTf32) != 0)
                                throw new Exception("SplitWorld UMAC Sc0Trunk GEMM failed");

                            if (cublas.GemmRowMajorABt(cTot, UWI.H, UmacTailCols, dUmacCandTail.NativePtr, UmacTailCols, pUSc0Tail, UWI.ScIn, dUmacTtail.NativePtr, UWI.H, useTf32) != 0)
                                throw new Exception("SplitWorld UMAC Sc0Tail GEMM failed");

                            // --- UATT Batched cuBLAS + Parallel 8-Head Self/Cross-Attention ---
                            IntPtr pASqW = IntPtr.Add(awPtr, AWI.O_SqW * sizeof(float));
                            IntPtr pAEnc0W = IntPtr.Add(awPtr, AWI.O_Enc0W * sizeof(float));
                            IntPtr pAEnc1W = IntPtr.Add(awPtr, AWI.O_Enc1W * sizeof(float));
                            IntPtr pACqU = IntPtr.Add(awPtr, AWI.O_CqU * sizeof(float));
                            IntPtr pACqW = IntPtr.Add(awPtr, AWI.O_CqW * sizeof(float));
                            IntPtr pASc0Trunk = IntPtr.Add(awPtr, AWI.O_Sc0W * sizeof(float));
                            IntPtr pASc0Tail = IntPtr.Add(awPtr, (AWI.O_Sc0W + AWI.HCtx) * sizeof(float));
                            IntPtr pASc1W = IntPtr.Add(awPtr, AWI.O_Sc1W * sizeof(float));

                            if (cublas.GemmRowMajorABt(activeCnt, AWI.D, AWI.Msd, dUattState.NativePtr, AWI.Msd, pASqW, AWI.Msd, dUattQSt.NativePtr, AWI.D, useTf32) != 0)
                                throw new Exception("SplitWorld UATT Sq GEMM failed");
                            if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTShopGemm += t1 - t0; t0 = t1; }

                            int selfTh = activeCnt * AWI.Heads;
                            sKUattSelf(stream, new KernelConfig((selfTh + 127) / 128, 128), tabs.U.AW, sb, activeCnt);
                            if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTShopAtt += t1 - t0; t0 = t1; }

                            if (cublas.GemmRowMajorABt(activeCnt, AWI.HEnc, AWI.EncIn, dUattEncIn.NativePtr, AWI.EncIn, pAEnc0W, AWI.EncIn, dUattHA0.NativePtr, AWI.HEnc, useTf32) != 0)
                                throw new Exception("SplitWorld UATT Enc0 GEMM failed");
                            int totAHEnc = activeCnt * AWI.HEnc;
                            sKBiasRelu(stream, new KernelConfig((totAHEnc + 255) / 256, 256), dUattHA0.View, tabs.U.AW, AWI.O_Enc0B, AWI.HEnc, totAHEnc);

                            if (cublas.GemmRowMajorABt(activeCnt, AWI.HCtx, AWI.HEnc, dUattHA0.NativePtr, AWI.HEnc, pAEnc1W, AWI.HEnc, dUattHSt.NativePtr, AWI.HCtx, useTf32) != 0)
                                throw new Exception("SplitWorld UATT Enc1 GEMM failed");
                            int totAHCtx = activeCnt * AWI.HCtx;
                            sKBiasRelu(stream, new KernelConfig((totAHCtx + 255) / 256, 256), dUattHSt.View, tabs.U.AW, AWI.O_Enc1B, AWI.HCtx, totAHCtx);

                            if (cublas.GemmRowMajorABt(activeCnt, AWI.D, AWI.HCtx, dUattHSt.NativePtr, AWI.HCtx, pACqU, AWI.HCtx, dUattQCtx.NativePtr, AWI.D, useTf32) != 0)
                                throw new Exception("SplitWorld UATT CqU GEMM failed");

                            if (cublas.GemmRowMajorABt(activeCnt, AWI.HEnc, AWI.HCtx, dUattHSt.NativePtr, AWI.HCtx, pASc0Trunk, AWI.ScIn, dUattABase.NativePtr, AWI.HEnc, useTf32) != 0)
                                throw new Exception("SplitWorld UATT Sc0Trunk GEMM failed");

                            // CqW reads columns 0..83 of dUattScTail (stride = UattTailCols = 164)
                            if (cublas.GemmRowMajorABt(cTot, AWI.D, AWI.CqIn, dUattScTail.NativePtr, UattTailCols, pACqW, AWI.CqIn, dUattQCand.NativePtr, AWI.D, useTf32) != 0)
                                throw new Exception("SplitWorld UATT CqW GEMM failed");
                            if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTShopGemm += t1 - t0; t0 = t1; }

                            int crossTh = cTot * AWI.Heads;
                            sKUattCross(stream, new KernelConfig((crossTh + 127) / 128, 128), tabs.U.AW, sb, cTot);
                            if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTShopAtt += t1 - t0; t0 = t1; }

                            if (cublas.GemmRowMajorABt(cTot, AWI.HEnc, UattTailCols, dUattScTail.NativePtr, UattTailCols, pASc0Tail, AWI.ScIn, dUattSA0.NativePtr, AWI.HEnc, useTf32) != 0)
                                throw new Exception("SplitWorld UATT Sc0Tail GEMM failed");
                            int totSA0 = cTot * AWI.HEnc;
                            sKAddABaseRelu(stream, new KernelConfig((totSA0 + 255) / 256, 256), dUattSA0.View, dUattABase.View, dCandRun.View, tabs.U.AW, cTot);

                            if (cublas.GemmRowMajorABt(cTot, AWI.HSc1, AWI.HEnc, dUattSA0.NativePtr, AWI.HEnc, pASc1W, AWI.HEnc, dUattSA1.NativePtr, AWI.HSc1, useTf32) != 0)
                                throw new Exception("SplitWorld UATT Sc1 GEMM failed");
                            int totSA1 = cTot * AWI.HSc1;
                            sKBiasRelu(stream, new KernelConfig((totSA1 + 255) / 256, 256), dUattSA1.View, tabs.U.AW, AWI.O_Sc1B, AWI.HSc1, totSA1);

                            sKShopCombine(stream, new KernelConfig((cTot + 127) / 128, 128), tabs.U, qCur, sb, cTot);
                            if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTShopGemm += t1 - t0; t0 = t1; }
                        }

                        ZeroCnt(cudaAcc, stream);
                        sKShopApply(stream, new KernelConfig((activeCnt + 31) / 32, 32), dRuns, tabs, qCur, qNxt, activeCnt, sb);
                        ReadCnt(cudaAcc, stream);
                        if (prof) pTShopApply += sw.Elapsed.TotalSeconds - t0;
                        activeCnt = sPinCnt[C_ShopAct];
                    }
                    bank ^= 1;
                }
            }

            // Final GlueRun pushes finished shop runs back to QNav/etc.
            glueRun(qShop, cShop, true);
            return true;
        }

        // =====================================================================
        //  PUBLIC ENTRY 2: TryExecuteNavWave (Split Parallel MacroDFS + Parallel V2 Dijkstra + cuBLAS UNAV)
        // =====================================================================
        public static bool TryExecuteNavWave(
            Accelerator acc,
            AcceleratorStream stream,
            ArrayView<RunSt> dRuns,
            DrvTabs tabs,
            ArrayView<int> qNav,
            int cntNav,
            NavUltraCtx nuctx,
            IntPtr nwPtr,
            bool serve)
        {
            if (DisableSplitNav || cntNav <= 0) return false;
            var mode = ParseMode();
            if (mode == SplitWorldMode.Off) return false;
            if (!(acc is CudaAccelerator cudaAcc) || !CuBlasNative.IsAvailable) return false;

            int dh = 0, dt = 0;
            EnsureInitialized(acc, serve, ref dh, ref dt);
            if (sInitFailed || !sKernelsLoaded) return false;

            Gpu.SetCurrentContext(cudaAcc);
            cudaAcc.Bind();
            var cublas = CuBlasNative.GetOrCreateStreamHandle(cudaAcc, stream, WorldCublasTag);
            if (cublas == null || !cublas.Valid) return false;

            bool useTf32 = mode == SplitWorldMode.Tf32;
            bool prof = WorldProf;
            Stopwatch sw = prof ? Stopwatch.StartNew() : null;
            double t0 = 0;
            int smallNavB = SmallNavB;

            if (prof) { pNavWaves++; pNavRuns += cntNav; }

            for (int off = 0; off < cntNav; off += MaxWorldChunk)
            {
                int chunk = Math.Min(MaxWorldChunk, cntNav - off);
                var qSub = qNav.SubView(off, chunk);
                EnsureNavCapacity(acc, chunk);
                var nb = MakeNavBufs();

                // Phase N1: NavPre
                ZeroCnt(cudaAcc, stream);
                if (prof) t0 = sw.Elapsed.TotalSeconds;
                sKNavPre(stream, new KernelConfig(chunk, 32), dRuns, tabs, qSub, chunk, nuctx, nb);
                ReadCnt(cudaAcc, stream);
                if (prof) { double t1 = sw.Elapsed.TotalSeconds; pTNavPre += t1 - t0; t0 = t1; }

                int nMacro = sPinCnt[C_NavMacro];
                int nSvTab = sPinCnt[C_NavSvTab];
                if (prof) pNavMacro += nMacro;

                if (nMacro > 0)
                {
                    // Phase N2A: 10x parallel Storm ExitEst + NextStep tables
                    if (nSvTab > 0)
                    {
                        sKNavSv(stream, new KernelConfig(nSvTab, 32), tabs, nb, nSvTab);
                        if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTNavSv += t1 - t0; t0 = t1; }
                    }

                    // Phase N2B: Depth-0 + Depth-1 expansion -> emits surviving (slot, i0, i1) DFS tasks
                    sKNavD0(stream, new KernelConfig(nMacro, 32), tabs, nb, nMacro);
                    ReadCnt(cudaAcc, stream);
                    if (prof) { double t1 = sw.Elapsed.TotalSeconds; pTNavD0 += t1 - t0; t0 = t1; }

                    int nDfs = sPinCnt[C_NavDfs];
                    if (prof) pNavDfs += nDfs;

                    // Phase N2C: 1 full warp (32 lanes) per surviving (slot, i0, i1) subtree -> crushes 95% straggler!
                    if (nDfs > 0)
                    {
                        sKNavDfs(stream, new KernelConfig(nDfs, 32), tabs, nb, nDfs);
                        if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTNavDfs += t1 - t0; t0 = t1; }
                    }

                    // Phase N3: Reduce DFS + 11-lane parallel NavV2 Dijkstra + pack UNAV
                    sKNavV2(stream, new KernelConfig(nMacro, 32), dRuns, tabs, nuctx, nb, nMacro);
                    ReadCnt(cudaAcc, stream);
                    if (prof) { double t1 = sw.Elapsed.TotalSeconds; pTNavV2 += t1 - t0; t0 = t1; }

                    int nUnavB = sPinCnt[C_UnavB];
                    int nUnavC = sPinCnt[C_UnavC];
                    if (prof) pNavUnavB += nUnavB;

                    // Phase N4: Batched cuBLAS UNAV GEMMs (or small warp path for tiny tails)
                    if (nUnavB > 0 && nUnavC > 0 && nuctx.mode != 0 && nwPtr != IntPtr.Zero)
                    {
                        if (nUnavB <= smallNavB)
                        {
                            sKUnavSmall(stream, new KernelConfig(nUnavB, 32), nuctx, nb, nUnavB);
                        }
                        else
                        {
                            IntPtr pNEnc0W = IntPtr.Add(nwPtr, UWI.O_Enc0W * sizeof(float));
                            IntPtr pNEnc2W = IntPtr.Add(nwPtr, UWI.O_Enc2W * sizeof(float));
                            IntPtr pNSc0Trunk = IntPtr.Add(nwPtr, UWI.O_Sc0W * sizeof(float));
                            IntPtr pNSc0Tail = IntPtr.Add(nwPtr, (UWI.O_Sc0W + UWI.H + UWI.Emb) * sizeof(float));

                            if (cublas.GemmRowMajorABt(nUnavB, UWI.H, UWI.EncIn, dUnavEncIn.NativePtr, UWI.EncIn, pNEnc0W, UWI.EncIn, dUnavH1.NativePtr, UWI.H, useTf32) != 0)
                                throw new Exception("SplitWorld UNAV Enc0 GEMM failed");
                            int totH = nUnavB * UWI.H;
                            sKBiasTanh(stream, new KernelConfig((totH + 255) / 256, 256), dUnavH1.View, nuctx.NW, UWI.O_Enc0B, UWI.H, totH);

                            if (cublas.GemmRowMajorABt(nUnavB, UWI.H, UWI.H, dUnavH1.NativePtr, UWI.H, pNEnc2W, UWI.H, dUnavE.NativePtr, UWI.H, useTf32) != 0)
                                throw new Exception("SplitWorld UNAV Enc2 GEMM failed");
                            sKBiasTanh(stream, new KernelConfig((totH + 255) / 256, 256), dUnavE.View, nuctx.NW, UWI.O_Enc2B, UWI.H, totH);

                            if (cublas.GemmRowMajorABt(nUnavB, UWI.H, UWI.H, dUnavE.NativePtr, UWI.H, pNSc0Trunk, UWI.ScIn, dUnavUbase.NativePtr, UWI.H, useTf32) != 0)
                                throw new Exception("SplitWorld UNAV Sc0Trunk GEMM failed");

                            if (cublas.GemmRowMajorABt(nUnavC, UWI.H, UWI.Mcd, dUnavCandFeat.NativePtr, UWI.Mcd, pNSc0Tail, UWI.ScIn, dUnavTtail.NativePtr, UWI.H, useTf32) != 0)
                                throw new Exception("SplitWorld UNAV Sc0Tail GEMM failed");

                            sKUnavScore(stream, new KernelConfig((nUnavC + 127) / 128, 128), nuctx, nb, nUnavC);
                        }
                        if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); double t1 = sw.Elapsed.TotalSeconds; pTNavUnav += t1 - t0; t0 = t1; }
                    }
                }

                // Phase N5: SelectNavPick + S4 survey + StormStep/Territory/Detour/AvoidFoe + MoveTo (32 thr/blk + shmem)
                sKNavPost(stream, new KernelConfig((chunk + 31) / 32, 32), dRuns, tabs, nuctx, nb, chunk);
                if (prof) { Gpu.SynchronizeStream(cudaAcc, stream); pTNavPost += sw.Elapsed.TotalSeconds - t0; }
            }

            return true;
        }
    }
}
