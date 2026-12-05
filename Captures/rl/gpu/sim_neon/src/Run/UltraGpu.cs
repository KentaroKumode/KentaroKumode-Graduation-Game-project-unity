// F の前倒し (Ultra GPU): 局面特徴 (28)・4 つの口の候補特徴 (20)・UMAC 前向き計算・手の引き方 (greedy / stochastic)・GTRJ 書き出し。
using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using ILGPU;
using ItemSystem;
using ItemSystem.Shop;

namespace GpuSim
{
    public static class UltraGpu
    {
        public const int MaxOwned = 128;
        public const int MaxCands = 32;
        public const int MaxDecsPerRun = 256;
        public const int UmacWorkStride = UWI.EncIn + UWI.H + UWI.H + UWI.ScIn;   // 528 floats
        public const int WorkStride = 1792;                                       // UMAC 528 + UATT 1244 floats

        public const int FlagDecOver   = 1 << 0;
        public const int FlagOwnedOver = 1 << 1;
        public const int FlagCandsOver = 1 << 2;
        public const int FlagRunOver   = 1 << 3;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float MaxF(float a, float b) => a > b ? a : b;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float MinF(float a, float b) => a < b ? a : b;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsAxisLocked(ref RunSt rs, int ax)
        {
            for (int k = 0; k < rs.lockCount; k++)
                if (((rs.lockedAxes >> (k * 8)) & 0xFFU) == (uint)ax) return true;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int AxisCount(ref RunSt rs, ArrayView<int> RT, int ax)
        {
            int oItems = RT[RTI.O_Items];
            int cnt = 0;
            for (int i = 0; i < rs.nfx; i++)
            {
                int id = RunStOps.GetFx(ref rs, i);
                if (id <= 0) continue;
                int io = oItems + id * RTI.ItemStride;
                if (RT[io + RTI.IF_Cat] != 1 && RT[io + RTI.IF_Axis] == ax) cnt++;
            }
            return cnt;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool WantsPassive(ref RunSt rs, ArrayView<int> RT, ArrayView<int> UT, int itemId)
        {
            if (itemId <= 0) return false;
            if (UT[UT[UTI.O_ItemBanned] + itemId] != 0) return false;
            int io = RT[RTI.O_Items] + itemId * RTI.ItemStride;
            int cat = RT[io + RTI.IF_Cat];
            int ax = RT[io + RTI.IF_Axis];
            if (cat == 1 || ax < 1 || ax > 8) return true;
            int first = 0, second = 0, held = 0, mine = 0;
            for (int a = 1; a <= 8; a++)
            {
                int n = AxisCount(ref rs, RT, a);
                if (a == ax) mine = n;
                if (n <= 0) continue;
                held++;
                if (n > first) { second = first; first = n; }
                else if (n > second) second = n;
            }
            if (held < 2) return true;
            if (RT[io + RTI.IF_Rarity] == 0 && mine < first && RunStOps.Owns(ref rs, RT[RTI.ID_GoldCoinDish])) return false;
            return mine >= second;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int SkipGoldFor(ref RunSt rs, ArrayView<int> RT, ArrayView<int> offers, int oo, int nOffers)
        {
            int best = 0;
            int oItems = RT[RTI.O_Items];
            for (int i = 0; i < nOffers; i++)
            {
                int id = offers[oo + i];
                if (id <= 0) continue;
                int io = oItems + id * RTI.ItemStride;
                if (RT[io + RTI.IF_Cat] == 1) continue;
                int rar = RT[io + RTI.IF_Rarity];
                int sg = rar == 0 ? 15 : rar == 1 ? 22 : rar == 2 ? 35 : (rar >= 3 ? 50 : 15);
                if (sg > best) best = sg;
            }
            return RunFlow.CoinDishApply(ref rs, best, RT);
        }

        // =====================================================================
        //  BuildUltraState (28 floats) & BuildUltraOwned
        // =====================================================================
        public static void BuildState(ref RunSt rs, ArrayView<int> RT, ArrayView<float> outSt, int so)
        {
            int oItems = RT[RTI.O_Items];
            int nPass = 0;
            for (int i = 0; i < rs.nfx; i++)
            {
                int id = RunStOps.GetFx(ref rs, i);
                if (id > 0 && RT[oItems + id * RTI.ItemStride + RTI.IF_Cat] != 1) nPass++;
            }
            int nConsTot = 0;
            int nConsTypes = RT[RTI.N_Cons];
            for (int c = 0; c < nConsTypes; c++) nConsTot += RunStOps.GetCons(ref rs, c);

            outSt[so + 0] = rs.depth / 8f;
            outSt[so + 1] = rs.php / (float)(rs.pmax > 1 ? rs.pmax : 1);
            outSt[so + 2] = rs.pmax / 100f;
            outSt[so + 3] = rs.provision / (float)(rs.provisionCap > 1 ? rs.provisionCap : 1);
            outSt[so + 4] = (float)UltraMath.LogD(1 + (rs.coins > 0 ? rs.coins : 0)) / 6f;
            outSt[so + 5] = rs.weaponMaterials / 20f;
            outSt[so + 6] = nPass / 25f;
            outSt[so + 7] = nConsTot / 10f;
            outSt[so + 8] = rs.deckCount / 15f;
            outSt[so + 9] = rs.lockCount / 4f;
            for (int a = 0; a < 8; a++)
            {
                int ax = a + 1;
                outSt[so + 10 + a] = AxisCount(ref rs, RT, ax) / 10f;
                outSt[so + 18 + a] = IsAxisLocked(ref rs, ax) ? 1f : 0f;
            }
            float fam = 0f; int wRar = 0;
            if (rs.equippedWeaponId > 0)
            {
                int wio = oItems + rs.equippedWeaponId * RTI.ItemStride;
                int wf = RT[wio + RTI.IF_WpnFam];   // 1=sword,2=axe,3=dagger,4=shield
                fam = wf == 1 ? 0.25f : wf == 2 ? 0.5f : wf == 3 ? 0.75f : wf == 4 ? 1f : 0f;
                wRar = RT[wio + RTI.IF_Rarity];
            }
            outSt[so + 26] = fam;
            outSt[so + 27] = (rs.weaponPlus + wRar) / 5f;
        }

        public static void BuildOwned(ref RunSt rs, ArrayView<int> RT, ArrayView<int> UT, ArrayView<ushort> outOwn, int oo, out int nOwned, out int overFlag)
        {
            int oItems = RT[RTI.O_Items];
            int oPassIdx = UT[UTI.O_ItemPassIdx];
            nOwned = 0; overFlag = 0;
            for (int i = 0; i < rs.nfx; i++)
            {
                int id = RunStOps.GetFx(ref rs, i);
                if (id <= 0 || RT[oItems + id * RTI.ItemStride + RTI.IF_Cat] == 1) continue;
                int idx = UT[oPassIdx + id];
                if (idx <= 0) continue;
                if (nOwned < MaxOwned) outOwn[oo + nOwned++] = (ushort)idx;
                else overFlag |= FlagOwnedOver;
            }
            for (int i = nOwned; i < MaxOwned; i++) outOwn[oo + i] = 0;
        }

        // =====================================================================
        //  Port 0: 秘宝の提示 + 見送り換金 (UltraChooseOffer)
        // =====================================================================
        public static int BuildOfferCands(ref RunSt rs, ArrayView<int> RT, ArrayView<int> UT, ArrayView<float> UFT, int buyOff, int curseOff,
            ArrayView<int> offers, int oo, int nOffers, int botBest,
            ArrayView<ushort> cids, int co, ArrayView<float> cfeats, int fo, out int botIdx, out int overFlag)
        {
            overFlag = 0;
            int oItems = RT[RTI.O_Items];
            int oPassIdx = UT[UTI.O_ItemPassIdx];
            int skipGold = SkipGoldFor(ref rs, RT, offers, oo, nOffers);
            int nc = 0;
            for (int i = 0; i < nOffers; i++)
            {
                if (nc >= MaxCands - 1) { overFlag |= FlagCandsOver; break; }
                int id = offers[oo + i];
                int io = oItems + id * RTI.ItemStride;
                int ax = id > 0 ? RT[io + RTI.IF_Axis] : 0;
                bool ranked = id > 0 && ax >= 1 && ax <= 8;
                bool inLock = ranked && IsAxisLocked(ref rs, ax);
                bool newSlot = ranked && !inLock && rs.lockCount < AxisPool.LockSlots;
                float rarity = id > 0 ? (RT[io + RTI.IF_Rarity] + 1) / 4f : 0f;
                float axisCnt = ranked ? AxisCount(ref rs, RT, ax) / 10f : 0f;
                float buyScore = id > 0 ? UFT[buyOff + id] / 10f : 0f;
                float cursed = id > 0 && UFT[curseOff + id] > 0f ? 1f : 0f;
                float wants = WantsPassive(ref rs, RT, UT, id) ? 1f : 0f;
                cids[co + nc] = (ushort)(id > 0 ? UT[oPassIdx + id] : 0);
                int f = fo + nc * UWI.Mcd;
                cfeats[f + 0] = 0f; cfeats[f + 1] = rarity; cfeats[f + 2] = 0f; cfeats[f + 3] = ranked ? 1f : 0f;
                cfeats[f + 4] = axisCnt; cfeats[f + 5] = inLock ? 1f : 0f; cfeats[f + 6] = newSlot ? 1f : 0f;
                cfeats[f + 7] = !ranked ? 1f : 0f; cfeats[f + 8] = buyScore; cfeats[f + 9] = cursed; cfeats[f + 10] = wants;
                for (int j = 11; j < UWI.Mcd; j++) cfeats[f + j] = 0f;
                nc++;
            }
            // 見送り換金 (末尾)
            cids[co + nc] = 0;
            int fs = fo + nc * UWI.Mcd;
            cfeats[fs + 0] = 0.75f; cfeats[fs + 1] = 0f; cfeats[fs + 2] = skipGold / 50f;
            for (int j = 3; j < 10; j++) cfeats[fs + j] = 0f;
            cfeats[fs + 10] = botBest < 0 ? 1f : 0f;
            for (int j = 11; j < UWI.Mcd; j++) cfeats[fs + j] = 0f;
            nc++;
            botIdx = (botBest >= 0 && botBest < nOffers) ? botBest : (nc - 1);
            return nc;
        }

        // =====================================================================
        //  Port 1: 店 (DoShopUltra 1 ステップ分の候補構築)
        // =====================================================================
        public static int BuildShopCands(ref RunSt rs, ArrayView<int> RT, ArrayView<int> UT, ArrayView<float> UFT, int buyOff,
            int affordable, int rrPrice, int effRrPrice,
            ArrayView<int> actions, int ao, ArrayView<ushort> cids, int co, ArrayView<float> cfeats, int fo,
            out int bestIdx, out int overFlag)
        {
            overFlag = 0;
            int oItems = RT[RTI.O_Items];
            int oCons = RT[RTI.O_Cons];
            int oPassIdx = UT[UTI.O_ItemPassIdx];
            int oItemBan = UT[UTI.O_ItemBanned];
            int oConsBan = UT[UTI.O_ConsBanned];
            int nc = 0;
            bestIdx = -1;
            float bestH = float.NegativeInfinity;
            int slotCount = rs.shop.slotCount;
            float rrNorm = rs.shop.rerollCount / 5f;

            for (int i = 0; i < slotCount; i++)
            {
                ulong sl = ShopGpu.GetSlotRaw(ref rs.shop, i);
                if (ShopGpu.SlotSold(sl)) continue;
                int price = ShopGpu.SlotPrice(sl);
                if (price > affordable) continue;
                int kind = ShopGpu.SlotKind(sl);
                if (kind != ShopGpu.KindPassive && kind != ShopGpu.KindCons) continue;
                int itemId = ShopGpu.SlotId(sl);
                bool isPass = kind == ShopGpu.KindPassive;
                if (isPass) { if (itemId <= 0 || UT[oItemBan + itemId] != 0) continue; }
                else { if (itemId < 0 || UT[oConsBan + itemId] != 0) continue; }
                if (nc >= MaxCands - 2) { overFlag |= FlagCandsOver; break; }

                bool isHeal = false, isTactic = false, ranked = false, inLock = false, newSlot = false;
                float rarity = 0f, axisCnt = 0f, scoreFeat = 0.25f, wants = 0f;
                int tier = 1;
                if (isPass)
                {
                    int io = oItems + itemId * RTI.ItemStride;
                    int ax = RT[io + RTI.IF_Axis];
                    ranked = ax >= 1 && ax <= 8;
                    inLock = ranked && IsAxisLocked(ref rs, ax);
                    newSlot = ranked && !inLock && rs.lockCount < AxisPool.LockSlots;
                    rarity = (RT[io + RTI.IF_Rarity] + 1) / 4f;
                    axisCnt = ranked ? AxisCount(ref rs, RT, ax) / 10f : 0f;
                    scoreFeat = UFT[buyOff + itemId] / 10f;
                    wants = WantsPassive(ref rs, RT, UT, itemId) ? 1f : 0f;
                }
                else
                {
                    int cbo = oCons + itemId * RTI.ConsStride;
                    int cf = RT[cbo + RTI.CF_Flags];
                    isHeal = (cf & RTI.CFlagHeal) != 0;
                    isTactic = (cf & RTI.CFlagTactic) != 0;
                    rarity = (RT[cbo + RTI.CF_Rarity] + 1) / 4f;
                    tier = RT[cbo + RTI.CF_Tier];
                    scoreFeat = tier / 4f;
                }
                actions[ao + nc] = i;
                cids[co + nc] = (ushort)(isPass ? UT[oPassIdx + itemId] : 0);
                int f = fo + nc * UWI.Mcd;
                cfeats[f + 0] = 0.25f; cfeats[f + 1] = rarity; cfeats[f + 2] = -price / 50f;
                cfeats[f + 3] = ranked ? 1f : 0f; cfeats[f + 4] = axisCnt; cfeats[f + 5] = inLock ? 1f : 0f;
                cfeats[f + 6] = newSlot ? 1f : 0f; cfeats[f + 7] = (isPass && !ranked) ? 1f : 0f;
                cfeats[f + 8] = scoreFeat; cfeats[f + 9] = 0f; cfeats[f + 10] = wants;
                cfeats[f + 11] = isPass ? 0f : 0.25f; cfeats[f + 12] = isHeal ? 1f : 0f; cfeats[f + 13] = rrNorm;
                for (int j = 14; j < UWI.Mcd; j++) cfeats[f + j] = 0f;

                float h = -100f;
                if (isPass && wants > 0.5f) h = UFT[buyOff + itemId] - price * 0.02f + 10f;
                else if (!isPass && !isHeal && !isTactic && rs.coins >= price + 12) h = 1f + tier;
                if (h > bestH) { bestH = h; bestIdx = nc; }
                nc++;
            }

            int rrCap = UT[UTI.C_RerollCap];
            if (rs.shop.rerollCount < 5 && effRrPrice <= rs.coins && (rrCap < 0 || rs.shop.rerollCount < rrCap))
            {
                actions[ao + nc] = -1;
                cids[co + nc] = 0;
                int f = fo + nc * UWI.Mcd;
                cfeats[f + 0] = 0.5f; cfeats[f + 1] = 0f; cfeats[f + 2] = -effRrPrice / 50f;
                for (int j = 3; j < 13; j++) cfeats[f + j] = 0f;
                cfeats[f + 13] = rrNorm;
                for (int j = 14; j < UWI.Mcd; j++) cfeats[f + j] = 0f;
                if (bestIdx < 0 && rs.shop.rerollCount < 3 && rs.coins >= effRrPrice + 15) { bestH = 0.5f; bestIdx = nc; }
                nc++;
            }

            int exitIdx = nc;
            actions[ao + nc] = -2;
            cids[co + nc] = 0;
            int fe = fo + nc * UWI.Mcd;
            cfeats[fe + 0] = 1.0f;
            for (int j = 1; j < 13; j++) cfeats[fe + j] = 0f;
            cfeats[fe + 13] = rrNorm;
            for (int j = 14; j < UWI.Mcd; j++) cfeats[fe + j] = 0f;
            if (bestIdx < 0 || bestH < 0f) bestIdx = exitIdx;
            nc++;
            return nc;
        }

        // =====================================================================
        //  Port 2: イベント (UltraChooseEvent)
        // =====================================================================
        public static int BuildEventCands(ref RunSt rs, ArrayView<int> EvTbl, ArrayView<int> RT, ArrayView<int> UT,
            int evIdx, int nChoices, int selMask, int botBest, int aimEnd2, int caughtMask,
            ArrayView<int> choiceIdx, int cio, ArrayView<ushort> cids, int co, ArrayView<float> cfeats, int fo,
            out int botCi, out int overFlag)
        {
            overFlag = 0;
            int evBase = UT[UTI.O_EvChoice];
            float mhp = rs.pmax > 1 ? (float)rs.pmax : 1f;
            int nc = 0;
            botCi = -1;
            for (int i = 0; i < nChoices; i++)
            {
                if (((selMask >> i) & 1) == 0) continue;
                int eco = evBase + (evIdx * UTI.MaxChoices + i) * UTI.EvChStride;
                if (UT[eco + UTI.EC_Valid] == 0) continue;
                int flags = UT[eco + UTI.EC_Flags];
                if (aimEnd2 == 0 && (flags & UTI.ECF_Rapier) != 0) continue;
                if (nc >= MaxCands) { overFlag |= FlagCandsOver; break; }

                float hpD = UT[eco + UTI.EC_HpDelta] / mhp;
                if ((flags & UTI.ECF_FullHeal) != 0) hpD += (mhp - rs.php) / mhp;
                if ((flags & UTI.ECF_Halve) != 0) hpD -= (rs.php * 0.5f) / mhp;
                if ((flags & UTI.ECF_HpSet) != 0) hpD += (UT[eco + UTI.EC_HpSetAmt] - rs.php) / mhp;
                float goldD = UT[eco + UTI.EC_GoldDelta] / 50f;
                float provD = UT[eco + UTI.EC_ProvDelta] / 5f;
                int maxHpD = UT[eco + UTI.EC_MaxHpD];
                int turnCost = UT[eco + UTI.EC_TurnCost];

                // EventGpu.ScoreChoiceEx と同じ数値スコア & 致死判定
                int chOff = EvTbl[EvTbl[ETI.O_Events] + evIdx * ETI.EvStride + ETI.EV_ChOff];
                float rawSc = EventGpu.ScoreChoiceEx(ref rs, chOff + i, false, RT, EvTbl, out bool lethal);
                float sc = MaxF(-2f, MinF(2f, FX.Div(rawSc, 50f)));
                float caught = ((caughtMask >> i) & 1) != 0 ? 1f : 0f;

                if (i == botBest) botCi = nc;
                choiceIdx[cio + nc] = i;
                cids[co + nc] = (ushort)UT[eco + UTI.EC_SpecPass];
                int f = fo + nc * UWI.Mcd;
                cfeats[f + 0] = -0.5f;
                cfeats[f + 1] = MaxF(-1f, MinF(1f, hpD));
                cfeats[f + 2] = MaxF(-2f, MinF(2f, goldD));
                cfeats[f + 3] = MaxF(-1f, MinF(1f, provD));
                cfeats[f + 4] = (flags & UTI.ECF_HasPass) != 0 ? 1f : 0f;
                cfeats[f + 5] = (flags & UTI.ECF_HasCons) != 0 ? 1f : 0f;
                cfeats[f + 6] = (flags & UTI.ECF_HasElite) != 0 ? 1f : ((flags & UTI.ECF_HasCombat) != 0 ? 0.5f : 0f);
                cfeats[f + 7] = (flags & UTI.ECF_HasDebuff) != 0 ? 1f : 0f;
                cfeats[f + 8] = sc;
                cfeats[f + 9] = lethal ? 1f : 0f;
                cfeats[f + 10] = i == botBest ? 1f : 0f;
                cfeats[f + 11] = MinF(2f, turnCost / 3f);
                cfeats[f + 12] = (flags & UTI.ECF_FlagP) != 0 ? 1f : 0f;
                cfeats[f + 13] = (flags & UTI.ECF_HasProb) != 0 ? 1f : 0f;
                cfeats[f + 14] = 0f;
                cfeats[f + 15] = 1f;
                cfeats[f + 16] = 0f;
                cfeats[f + 17] = (flags & UTI.ECF_HasBuff) != 0 ? 1f : 0f;
                cfeats[f + 18] = maxHpD > 0 ? 1f : (maxHpD < 0 ? -1f : 0f);
                cfeats[f + 19] = caught;
                nc++;
            }
            if (botCi < 0) botCi = 0;
            return nc;
        }

        // =====================================================================
        //  Port 3: 端子報酬 (UltraChooseTerminal)
        // =====================================================================
        public static int BuildTerminalCands(ref RunSt rs, ArrayView<int> RT, ArrayView<int> UT,
            ArrayView<int> offerTids, int oo, int nOffer, ArrayView<float> diagSc, int doff, int botBest,
            int shop, int total, float shareNow, float blkShareNow,
            ArrayView<ushort> cids, int co, ArrayView<float> cfeats, int fo, out int botIdx, out int overFlag)
        {
            overFlag = 0;
            int oTerms = RT[RTI.O_Terms];
            int oTermIdx = UT[UTI.O_TermIdx];
            int oTermFlags = UT[UTI.O_TermFlags];
            int nc = 0;
            for (int i = 0; i < nOffer; i++)
            {
                if (nc >= MaxCands - 1) { overFlag |= FlagCandsOver; break; }
                int tid = offerTids[oo + i];
                int tf = tid >= 0 ? UT[oTermFlags + tid] : 0;
                float rar = tid < 0 ? 0f : (tf & UTI.TF_Rare) != 0 ? 1f : (tf & UTI.TF_Basic) != 0 ? 0.25f : 0.5f;
                bool hasAxis = tid >= 0 && (tf & UTI.TF_HasAxis) != 0;
                int ax = hasAxis ? RT[oTerms + tid * RTI.TermStride + RTI.TF_Axis] : 0;
                float axCnt = hasAxis && ax > 0 ? AxisCount(ref rs, RT, ax) / 10f : 0f;
                int copies = 0;
                if (tid >= 0)
                    for (int k = 0; k < rs.deckCount; k++)
                        if (RunStOps.GetDeck(ref rs, k) == tid) copies++;
                float dsc = diagSc[doff + i];
                float sc = !float.IsNegativeInfinity(dsc) ? MaxF(-2f, MinF(2f, dsc / 5f)) : 0f;

                cids[co + nc] = (ushort)(tid >= 0 ? UT[oTermIdx + tid] : 0);
                int f = fo + nc * UWI.Mcd;
                cfeats[f + 0] = -0.75f; cfeats[f + 1] = rar; cfeats[f + 2] = shop != 0 ? -0.5f : 0f;
                cfeats[f + 3] = hasAxis ? 1f : 0f; cfeats[f + 4] = axCnt;
                cfeats[f + 5] = (tf & UTI.TF_Attack) != 0 ? 1f : 0f;
                cfeats[f + 6] = (tf & UTI.TF_Block) != 0 ? 1f : 0f;
                cfeats[f + 7] = (tf & UTI.TF_Disp) != 0 ? 1f : 0f;
                cfeats[f + 8] = sc; cfeats[f + 9] = MinF(2f, copies / 3f); cfeats[f + 10] = i == botBest ? 1f : 0f;
                cfeats[f + 11] = (tf & UTI.TF_Perm) != 0 ? 1f : 0f;
                cfeats[f + 12] = shareNow; cfeats[f + 13] = blkShareNow;
                cfeats[f + 14] = 0f; cfeats[f + 15] = 0f; cfeats[f + 16] = 1f; cfeats[f + 17] = 0f;
                cfeats[f + 18] = MinF(2f, total / 15f); cfeats[f + 19] = shop != 0 ? 1f : 0f;
                nc++;
            }
            // 見送り (末尾)
            cids[co + nc] = 0;
            int fs = fo + nc * UWI.Mcd;
            cfeats[fs + 0] = -1.0f;
            for (int j = 1; j < 10; j++) cfeats[fs + j] = 0f;
            cfeats[fs + 10] = botBest < 0 ? 1f : 0f;
            cfeats[fs + 11] = 0f; cfeats[fs + 12] = shareNow; cfeats[fs + 13] = blkShareNow;
            cfeats[fs + 14] = 0f; cfeats[fs + 15] = 0f; cfeats[fs + 16] = 1f; cfeats[fs + 17] = 1f;
            cfeats[fs + 18] = MinF(2f, total / 15f); cfeats[fs + 19] = shop != 0 ? 1f : 0f;
            nc++;
            botIdx = (botBest >= 0 && botBest < nOffer) ? botBest : (nc - 1);
            return nc;
        }

        // =====================================================================
        //  UMAC + UATT 前向き計算 (UltraMacroPolicy.EvalLogits / RlLocalPolicy.Logits と演算順 1 ビット完全一致)
        // =====================================================================
        public static void EvalLogits(ArrayView<float> W, ArrayView<float> AW, int attLoaded, ArrayView<float> st, int so,
            ArrayView<ushort> owned, int oo, int nOwned,
            ArrayView<ushort> cids, int co, ArrayView<float> cfeats, int fo, int nc,
            ArrayView<float> logits, int lo, ArrayView<float> work, int wo)
        {
            int encIn = wo;
            int h1 = encIn + UWI.EncIn;
            int e  = h1 + UWI.H;
            int scIn = e + UWI.H;
            bool attOn = attLoaded != 0 && AW.Length >= AWI.TotalFloats;

            for (int i = 0; i < UWI.Msd; i++) work[encIn + i] = st[so + i];
            for (int j = 0; j < UWI.Emb; j++) work[encIn + UWI.Msd + j] = 0f;

            int oCnt = 0;
            int ownLim = attOn ? 230 : UWI.Vocab;
            if (nOwned > 0)
            {
                for (int j = 0; j < UWI.Emb; j++) work[encIn + UWI.Msd + UWI.Emb + j] = float.NegativeInfinity;
                for (int k = 0; k < nOwned; k++)
                {
                    int oid = owned[oo + k];
                    if (oid <= 0 || oid >= ownLim) continue;
                    int off = UWI.O_ItemEmb + oid * UWI.Emb;
                    for (int j = 0; j < UWI.Emb; j++)
                    {
                        float v = W[off + j];
                        work[encIn + UWI.Msd + j] += v;
                        if (v > work[encIn + UWI.Msd + UWI.Emb + j]) work[encIn + UWI.Msd + UWI.Emb + j] = v;
                    }
                    oCnt++;
                }
            }
            if (oCnt > 0)
            {
                float inv = 1f / oCnt;
                for (int j = 0; j < UWI.Emb; j++) work[encIn + UWI.Msd + j] *= inv;
            }
            else
            {
                for (int j = 0; j < UWI.Emb; j++) work[encIn + UWI.Msd + UWI.Emb + j] = 0f;
            }

            // Encoder layer 0
            for (int r = 0; r < UWI.H; r++)
            {
                float acc = W[UWI.O_Enc0B + r];
                int row = UWI.O_Enc0W + r * UWI.EncIn;
                for (int c = 0; c < UWI.EncIn; c++) acc += W[row + c] * work[encIn + c];
                work[h1 + r] = UltraMath.TanhF(acc);
            }
            // Encoder layer 2
            for (int r = 0; r < UWI.H; r++)
            {
                float acc = W[UWI.O_Enc2B + r];
                int row = UWI.O_Enc2W + r * UWI.H;
                for (int c = 0; c < UWI.H; c++) acc += W[row + c] * work[h1 + c];
                work[e + r] = UltraMath.TanhF(acc);
            }

            // Score each candidate (UMAC base)
            for (int i = 0; i < UWI.H; i++) work[scIn + i] = work[e + i];
            for (int ci = 0; ci < nc; ci++)
            {
                int f = fo + ci * UWI.Mcd;
                float f0 = cfeats[f + 0];
                float f19 = cfeats[f + 19];
                if (attOn && (f0 < -1.1f || f0 == 0.125f))
                {
                    logits[lo + ci] = f19;
                    continue;
                }

                int cid = cids[co + ci];
                bool umacValidCid = !attOn
                    ? (cid > 0 && cid < UWI.Vocab)
                    : ((cid > 0 && cid < 230) || (cid >= 300 && cid < 370));
                if (umacValidCid)
                {
                    int off = UWI.O_ItemEmb + cid * UWI.Emb;
                    for (int j = 0; j < UWI.Emb; j++) work[scIn + UWI.H + j] = W[off + j];
                }
                else
                {
                    for (int j = 0; j < UWI.Emb; j++) work[scIn + UWI.H + j] = 0f;
                }
                int maskAfter = (attOn && f0 > 0f) ? 14 : UWI.Mcd;
                for (int j = 0; j < UWI.Mcd; j++) work[scIn + UWI.H + UWI.Emb + j] = j < maskAfter ? cfeats[f + j] : 0f;

                float logit = W[UWI.O_Sc2B];
                for (int r = 0; r < UWI.H; r++)
                {
                    float acc = W[UWI.O_Sc0B + r];
                    int row = UWI.O_Sc0W + r * UWI.ScIn;
                    for (int c = 0; c < UWI.ScIn; c++) acc += W[row + c] * work[scIn + c];
                    logit += W[UWI.O_Sc2W + r] * UltraMath.TanhF(acc);
                }
                if (attOn && f0 == 0.25f) logit += f19;
                logits[lo + ci] = logit;
            }

            if (!attOn) return;

            // ── UATT Multi-Head Inventory Self-Summary + Candidate Cross-Attention ──
            int qSt    = wo + UmacWorkStride;            // 64
            int encAIn = qSt    + AWI.D;                 // 100
            int hA0    = encAIn + AWI.EncIn;             // 192
            int qCtx   = hA0    + AWI.HEnc;              // 64
            int cqIn   = qCtx   + AWI.D;                 // 84
            int qC     = cqIn   + AWI.CqIn;              // 64
            int scAIn  = qC     + AWI.D;                 // 292 (head 128 = H_st)
            int sA0    = scAIn  + AWI.ScIn;              // 192
            int sA1    = sA0    + AWI.HEnc;              // 64

            for (int i = 0; i < AWI.Msd; i++) work[encAIn + i] = st[so + i];
            for (int r = 0; r < AWI.D; r++)
            {
                float acc = AW[AWI.O_SqB + r];
                int row = AWI.O_SqW + r * AWI.Msd;
                for (int c = 0; c < AWI.Msd; c++) acc += AW[row + c] * work[encAIn + c];
                work[qSt + r] = acc * AWI.Scale;
            }

            int validOwn = 0;
            for (int k = 0; k < nOwned; k++)
            {
                int oid = owned[oo + k];
                if (oid > 0 && oid < AWI.Vocab) validOwn++;
            }

            for (int hd = 0; hd < AWI.Heads; hd++)
            {
                int hBase = hd * AWI.HD;
                if (validOwn == 0)
                {
                    for (int d = 0; d < AWI.HD; d++) work[encAIn + AWI.Msd + hBase + d] = 0f;
                    work[encAIn + AWI.Msd + AWI.D + hd] = 0f;
                    continue;
                }
                float mx = float.NegativeInfinity;
                for (int k = 0; k < nOwned; k++)
                {
                    int oid = owned[oo + k];
                    if (oid <= 0 || oid >= AWI.Vocab) continue;
                    int ko = AWI.O_AK + oid * AWI.D + hBase;
                    float s = 0f;
                    for (int d = 0; d < AWI.HD; d++) s += work[qSt + hBase + d] * AW[ko + d];
                    if (s > mx) mx = s;
                }
                double z = 0.0;
                double a0 = 0, a1 = 0, a2 = 0, a3 = 0, a4 = 0, a5 = 0, a6 = 0, a7 = 0;
                for (int k = 0; k < nOwned; k++)
                {
                    int oid = owned[oo + k];
                    if (oid <= 0 || oid >= AWI.Vocab) continue;
                    int ko = oid * AWI.D + hBase;
                    int ak = AWI.O_AK + ko, av = AWI.O_AV + ko;
                    float s = 0f;
                    for (int d = 0; d < AWI.HD; d++) s += work[qSt + hBase + d] * AW[ak + d];
                    double w = UltraMath.ExpD((double)(s - mx));
                    z += w;
                    a0 += w * AW[av + 0]; a1 += w * AW[av + 1]; a2 += w * AW[av + 2]; a3 += w * AW[av + 3];
                    a4 += w * AW[av + 4]; a5 += w * AW[av + 5]; a6 += w * AW[av + 6]; a7 += w * AW[av + 7];
                }
                double invZ = 1.0 / z;
                int zOut = encAIn + AWI.Msd + hBase;
                work[zOut + 0] = (float)(a0 * invZ); work[zOut + 1] = (float)(a1 * invZ);
                work[zOut + 2] = (float)(a2 * invZ); work[zOut + 3] = (float)(a3 * invZ);
                work[zOut + 4] = (float)(a4 * invZ); work[zOut + 5] = (float)(a5 * invZ);
                work[zOut + 6] = (float)(a6 * invZ); work[zOut + 7] = (float)(a7 * invZ);
                work[encAIn + AWI.Msd + AWI.D + hd] = mx;
            }

            for (int r = 0; r < AWI.HEnc; r++)
            {
                float acc = AW[AWI.O_Enc0B + r];
                int row = AWI.O_Enc0W + r * AWI.EncIn;
                for (int c = 0; c < AWI.EncIn; c++) acc += AW[row + c] * work[encAIn + c];
                work[hA0 + r] = acc > 0f ? acc : 0f;
            }
            for (int r = 0; r < AWI.HCtx; r++)
            {
                float acc = AW[AWI.O_Enc1B + r];
                int row = AWI.O_Enc1W + r * AWI.HEnc;
                for (int c = 0; c < AWI.HEnc; c++) acc += AW[row + c] * work[hA0 + c];
                work[scAIn + r] = acc > 0f ? acc : 0f;
            }
            for (int r = 0; r < AWI.D; r++)
            {
                float acc = AW[AWI.O_CqB + r];
                int row = AWI.O_CqU + r * AWI.HCtx;
                for (int c = 0; c < AWI.HCtx; c++) acc += AW[row + c] * work[scAIn + c];
                work[qCtx + r] = acc;
            }

            int attOutOff = scAIn + AWI.HCtx + AWI.D + AWI.Mcd;
            int maxSynOff = attOutOff + AWI.D;
            int sumSynOff = maxSynOff + AWI.Heads;

            for (int ci = 0; ci < nc; ci++)
            {
                int cid = cids[co + ci];
                if (cid > 0 && cid < AWI.Vocab)
                {
                    int vo = AWI.O_AV + cid * AWI.D;
                    for (int j = 0; j < AWI.D; j++)
                    {
                        float v = AW[vo + j];
                        work[cqIn + j] = v;
                        work[scAIn + AWI.HCtx + j] = v;
                    }
                }
                else
                {
                    for (int j = 0; j < AWI.D; j++) { work[cqIn + j] = 0f; work[scAIn + AWI.HCtx + j] = 0f; }
                }
                int f = fo + ci * AWI.Mcd;
                for (int j = 0; j < AWI.Mcd; j++)
                {
                    float fv = cfeats[f + j];
                    work[cqIn + AWI.D + j] = fv;
                    work[scAIn + AWI.HCtx + AWI.D + j] = fv;
                }
                for (int r = 0; r < AWI.D; r++)
                {
                    float acc = work[qCtx + r];
                    int row = AWI.O_CqW + r * AWI.CqIn;
                    for (int c = 0; c < AWI.CqIn; c++) acc += AW[row + c] * work[cqIn + c];
                    work[qC + r] = acc * AWI.Scale;
                }

                for (int hd = 0; hd < AWI.Heads; hd++)
                {
                    int hBase = hd * AWI.HD;
                    if (validOwn == 0)
                    {
                        for (int d = 0; d < AWI.HD; d++) work[attOutOff + hBase + d] = 0f;
                        work[maxSynOff + hd] = 0f;
                        work[sumSynOff + hd] = 0f;
                        continue;
                    }
                    float mx = float.NegativeInfinity;
                    float posSum = 0f;
                    for (int k = 0; k < nOwned; k++)
                    {
                        int oid = owned[oo + k];
                        if (oid <= 0 || oid >= AWI.Vocab) continue;
                        int ko = AWI.O_AK + oid * AWI.D + hBase;
                        float s = 0f;
                        for (int d = 0; d < AWI.HD; d++) s += work[qC + hBase + d] * AW[ko + d];
                        if (s > mx) mx = s;
                        if (s > 0f) posSum += s;
                    }
                    double z = 0.0;
                    double a0 = 0, a1 = 0, a2 = 0, a3 = 0, a4 = 0, a5 = 0, a6 = 0, a7 = 0;
                    for (int k = 0; k < nOwned; k++)
                    {
                        int oid = owned[oo + k];
                        if (oid <= 0 || oid >= AWI.Vocab) continue;
                        int ko = oid * AWI.D + hBase;
                        int ak = AWI.O_AK + ko, av = AWI.O_AV + ko;
                        float s = 0f;
                        for (int d = 0; d < AWI.HD; d++) s += work[qC + hBase + d] * AW[ak + d];
                        double w = UltraMath.ExpD((double)(s - mx));
                        z += w;
                        a0 += w * AW[av + 0]; a1 += w * AW[av + 1]; a2 += w * AW[av + 2]; a3 += w * AW[av + 3];
                        a4 += w * AW[av + 4]; a5 += w * AW[av + 5]; a6 += w * AW[av + 6]; a7 += w * AW[av + 7];
                    }
                    double invZ = 1.0 / z;
                    int zOut = attOutOff + hBase;
                    work[zOut + 0] = (float)(a0 * invZ); work[zOut + 1] = (float)(a1 * invZ);
                    work[zOut + 2] = (float)(a2 * invZ); work[zOut + 3] = (float)(a3 * invZ);
                    work[zOut + 4] = (float)(a4 * invZ); work[zOut + 5] = (float)(a5 * invZ);
                    work[zOut + 6] = (float)(a6 * invZ); work[zOut + 7] = (float)(a7 * invZ);
                    work[maxSynOff + hd] = mx;
                    work[sumSynOff + hd] = posSum * 0.1f;
                }

                for (int r = 0; r < AWI.HEnc; r++)
                {
                    float acc = AW[AWI.O_Sc0B + r];
                    int row = AWI.O_Sc0W + r * AWI.ScIn;
                    for (int c = 0; c < AWI.ScIn; c++) acc += AW[row + c] * work[scAIn + c];
                    work[sA0 + r] = acc > 0f ? acc : 0f;
                }
                for (int r = 0; r < AWI.HSc1; r++)
                {
                    float acc = AW[AWI.O_Sc1B + r];
                    int row = AWI.O_Sc1W + r * AWI.HEnc;
                    for (int c = 0; c < AWI.HEnc; c++) acc += AW[row + c] * work[sA0 + c];
                    work[sA1 + r] = acc > 0f ? acc : 0f;
                }
                float delta = AW[AWI.O_Sc2B];
                for (int r = 0; r < AWI.HSc1; r++) delta += AW[AWI.O_Sc2W + r] * work[sA1 + r];
                logits[lo + ci] += delta;
            }
        }

        // =====================================================================
        //  [uwarp] 網の前向き計算を 1 ワープ (32 本) で分ける版 (UMAC + UATT 両対応・1 ビット完全一致)。
        // =====================================================================
        public const int SJ_Op = 0, SJ_Fo = 1, SJ_Uo = 2, SJ_NOwn = 3, SJ_Nc = 4, SJ_Act = 7, SJN = 8;
        public const int SW_Enc = 0, SW_H1 = SW_Enc + UWI.EncIn, SW_Sc = SW_H1 + UWI.H, SW_T = SW_Sc + UWI.ScIn;   // 528 floats (UMAC)
        // UATT 共有メモリ配置 (UMAC 完了後に 0 から再利用・合計 1120 floats < SWN = 1152)
        public const int SAW_QSt = 0;                                         // 64
        public const int SAW_EncIn = SAW_QSt + AWI.D;                         // 100
        public const int SAW_HA0 = SAW_EncIn + AWI.EncIn;                     // 192
        public const int SAW_QCtx = SAW_HA0 + AWI.HEnc;                       // 64
        public const int SAW_CqIn = SAW_QCtx + AWI.D;                         // 84
        public const int SAW_QC = SAW_CqIn + AWI.CqIn;                        // 64
        public const int SAW_ScIn = SAW_QC + AWI.D;                           // 292 (先頭 128 = H_st)
        public const int SAW_SA0 = SAW_ScIn + AWI.ScIn;                       // 192
        public const int SAW_SA1 = SAW_SA0 + AWI.HEnc;                        // 64
        public const int SAW_ValidOwn = SAW_SA1 + AWI.HSc1;                   // 1 (1116)
        public const int SWN = 1152;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WSync() => Warp.Barrier();

        /// <summary>lane 1〜31: lane 0 の札を待って網の受け持ちを回す。 札の Op = 0 で抜ける (lane 0 の WQuit)。</summary>
        public static void Serve(UltraCtx u, int lane)
        {
            for (;;)
            {
                WSync();
                int op = u.SJ[SJ_Op];
                if (op == 0) break;
                EvalPar(u.W, u.AW, u.attLoaded, u.F, u.SJ[SJ_Fo], u.U16, u.SJ[SJ_Uo], u.SJ[SJ_NOwn], u.SJ[SJ_Nc], u.SW, lane);
            }
        }

        /// <summary>lane 0: 部屋の手順が終わったら lane 1〜31 を帰す。</summary>
        public static void WQuit(UltraCtx u)
        {
            u.SJ[SJ_Op] = 0;
            WSync();
        }

        /// <summary>EvalLogits と同じ計算を 32 本で。 32 本がそろって呼ぶ (中の合わせの数は nOwned・nc・attOn・f0 だけで決まり 32 本で完全に同じ)。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void EvalPar(ArrayView<float> W, ArrayView<float> AW, int attLoaded, ArrayView<float> F, int fo, ArrayView<ushort> U16, int uo, int nOwned, int nc, ArrayView<float> S, int lane)
        {
            int so = fo + FS_St, oo = uo + US_Own, co = uo + US_Cid, cfo = fo + FS_Cf, lo = fo + FS_Lg;
            bool attOn = attLoaded != 0 && AW.Length >= AWI.TotalFloats;
            int ownLim = attOn ? 230 : UWI.Vocab;
            // 入力 (局面 28 + 所持の平均 32 + 所持の最大 32)。 列 j = lane (Emb = 32 = 本数)
            if (lane < UWI.Msd) S[SW_Enc + lane] = F[so + lane];
            {
                int j = lane;
                float sum = 0f, mx = 0f;
                int oCnt = 0;
                if (nOwned > 0)
                {
                    mx = float.NegativeInfinity;
                    for (int k = 0; k < nOwned; k++)
                    {
                        int oid = U16[oo + k];
                        if (oid <= 0 || oid >= ownLim) continue;
                        float v = W[UWI.O_ItemEmb + oid * UWI.Emb + j];
                        sum += v;
                        if (v > mx) mx = v;
                        oCnt++;
                    }
                }
                if (oCnt > 0)
                {
                    float inv = 1f / oCnt;
                    sum *= inv;
                }
                else mx = 0f;
                S[SW_Enc + UWI.Msd + j] = sum;
                S[SW_Enc + UWI.Msd + UWI.Emb + j] = mx;
            }
            WSync();
            // Encoder layer 0
            for (int r = lane; r < UWI.H; r += 32)
            {
                float acc = W[UWI.O_Enc0B + r];
                int row = UWI.O_Enc0W + r * UWI.EncIn;
                for (int c = 0; c < UWI.EncIn; c++) acc += W[row + c] * S[SW_Enc + c];
                S[SW_H1 + r] = UltraMath.TanhF(acc);
            }
            WSync();
            // Encoder layer 2 (e は候補の入力の頭へ直接)
            for (int r = lane; r < UWI.H; r += 32)
            {
                float acc = W[UWI.O_Enc2B + r];
                int row = UWI.O_Enc2W + r * UWI.H;
                for (int c = 0; c < UWI.H; c++) acc += W[row + c] * S[SW_H1 + c];
                S[SW_Sc + r] = UltraMath.TanhF(acc);
            }
            // Score each candidate (UMAC base)
            for (int ci = 0; ci < nc; ci++)
            {
                int cfRow = cfo + ci * UWI.Mcd;
                float f0 = F[cfRow + 0];
                float f19 = F[cfRow + 19];
                if (attOn && (f0 < -1.1f || f0 == 0.125f))
                {
                    if (lane == 0) F[lo + ci] = f19;
                    WSync();
                    continue;
                }
                {
                    int cid = U16[co + ci];
                    bool umacValidCid = !attOn
                        ? (cid > 0 && cid < UWI.Vocab)
                        : ((cid > 0 && cid < 230) || (cid >= 300 && cid < 370));
                    float ev = 0f;
                    if (umacValidCid) ev = W[UWI.O_ItemEmb + cid * UWI.Emb + lane];
                    S[SW_Sc + UWI.H + lane] = ev;
                    int maskAfter = (attOn && f0 > 0f) ? 14 : UWI.Mcd;
                    if (lane < UWI.Mcd) S[SW_Sc + UWI.H + UWI.Emb + lane] = lane < maskAfter ? F[cfRow + lane] : 0f;
                }
                WSync();
                for (int r = lane; r < UWI.H; r += 32)
                {
                    float acc = W[UWI.O_Sc0B + r];
                    int row = UWI.O_Sc0W + r * UWI.ScIn;
                    for (int c = 0; c < UWI.ScIn; c++) acc += W[row + c] * S[SW_Sc + c];
                    S[SW_T + r] = UltraMath.TanhF(acc);
                }
                WSync();
                if (lane == 0)
                {
                    float logit = W[UWI.O_Sc2B];
                    for (int r = 0; r < UWI.H; r++) logit += W[UWI.O_Sc2W + r] * S[SW_T + r];
                    if (attOn && f0 == 0.25f) logit += f19;
                    F[lo + ci] = logit;
                }
            }

            if (!attOn) return;
            WSync();

            // ── UATT Warp-Parallel Forward Pass (lane 0..7 が 8 Attention Heads を各 1 本で順次担当し 1 ビット完全一致) ──
            if (lane < AWI.Msd) S[SAW_EncIn + lane] = F[so + lane];
            if (lane == 0)
            {
                int vo = 0;
                for (int k = 0; k < nOwned; k++)
                {
                    int oid = U16[oo + k];
                    if (oid > 0 && oid < AWI.Vocab) vo++;
                }
                S[SAW_ValidOwn] = vo > 0 ? 1f : 0f;
            }
            WSync();

            for (int r = lane; r < AWI.D; r += 32)
            {
                float acc = AW[AWI.O_SqB + r];
                int row = AWI.O_SqW + r * AWI.Msd;
                for (int c = 0; c < AWI.Msd; c++) acc += AW[row + c] * S[SAW_EncIn + c];
                S[SAW_QSt + r] = acc * AWI.Scale;
            }
            WSync();

            bool hasValidOwn = S[SAW_ValidOwn] > 0.5f;
            if (lane < AWI.Heads)
            {
                int hd = lane;
                int hBase = hd * AWI.HD;
                if (!hasValidOwn)
                {
                    for (int d = 0; d < AWI.HD; d++) S[SAW_EncIn + AWI.Msd + hBase + d] = 0f;
                    S[SAW_EncIn + AWI.Msd + AWI.D + hd] = 0f;
                }
                else
                {
                    float mx = float.NegativeInfinity;
                    for (int k = 0; k < nOwned; k++)
                    {
                        int oid = U16[oo + k];
                        if (oid <= 0 || oid >= AWI.Vocab) continue;
                        int ko = AWI.O_AK + oid * AWI.D + hBase;
                        float s = 0f;
                        for (int d = 0; d < AWI.HD; d++) s += S[SAW_QSt + hBase + d] * AW[ko + d];
                        if (s > mx) mx = s;
                    }
                    double z = 0.0;
                    double a0 = 0, a1 = 0, a2 = 0, a3 = 0, a4 = 0, a5 = 0, a6 = 0, a7 = 0;
                    for (int k = 0; k < nOwned; k++)
                    {
                        int oid = U16[oo + k];
                        if (oid <= 0 || oid >= AWI.Vocab) continue;
                        int ko = oid * AWI.D + hBase;
                        int ak = AWI.O_AK + ko, av = AWI.O_AV + ko;
                        float s = 0f;
                        for (int d = 0; d < AWI.HD; d++) s += S[SAW_QSt + hBase + d] * AW[ak + d];
                        double w = UltraMath.ExpD((double)(s - mx));
                        z += w;
                        a0 += w * AW[av + 0]; a1 += w * AW[av + 1]; a2 += w * AW[av + 2]; a3 += w * AW[av + 3];
                        a4 += w * AW[av + 4]; a5 += w * AW[av + 5]; a6 += w * AW[av + 6]; a7 += w * AW[av + 7];
                    }
                    double invZ = 1.0 / z;
                    int zOut = SAW_EncIn + AWI.Msd + hBase;
                    S[zOut + 0] = (float)(a0 * invZ); S[zOut + 1] = (float)(a1 * invZ);
                    S[zOut + 2] = (float)(a2 * invZ); S[zOut + 3] = (float)(a3 * invZ);
                    S[zOut + 4] = (float)(a4 * invZ); S[zOut + 5] = (float)(a5 * invZ);
                    S[zOut + 6] = (float)(a6 * invZ); S[zOut + 7] = (float)(a7 * invZ);
                    S[SAW_EncIn + AWI.Msd + AWI.D + hd] = mx;
                }
            }
            WSync();

            for (int r = lane; r < AWI.HEnc; r += 32)
            {
                float acc = AW[AWI.O_Enc0B + r];
                int row = AWI.O_Enc0W + r * AWI.EncIn;
                for (int c = 0; c < AWI.EncIn; c++) acc += AW[row + c] * S[SAW_EncIn + c];
                S[SAW_HA0 + r] = acc > 0f ? acc : 0f;
            }
            WSync();

            for (int r = lane; r < AWI.HCtx; r += 32)
            {
                float acc = AW[AWI.O_Enc1B + r];
                int row = AWI.O_Enc1W + r * AWI.HEnc;
                for (int c = 0; c < AWI.HEnc; c++) acc += AW[row + c] * S[SAW_HA0 + c];
                S[SAW_ScIn + r] = acc > 0f ? acc : 0f;
            }
            WSync();

            for (int r = lane; r < AWI.D; r += 32)
            {
                float acc = AW[AWI.O_CqB + r];
                int row = AWI.O_CqU + r * AWI.HCtx;
                for (int c = 0; c < AWI.HCtx; c++) acc += AW[row + c] * S[SAW_ScIn + c];
                S[SAW_QCtx + r] = acc;
            }
            WSync();

            int attOutOff = SAW_ScIn + AWI.HCtx + AWI.D + AWI.Mcd;
            int maxSynOff = attOutOff + AWI.D;
            int sumSynOff = maxSynOff + AWI.Heads;

            for (int ci = 0; ci < nc; ci++)
            {
                int cid = U16[co + ci];
                for (int j = lane; j < AWI.D; j += 32)
                {
                    float v = (cid > 0 && cid < AWI.Vocab) ? AW[AWI.O_AV + cid * AWI.D + j] : 0f;
                    S[SAW_CqIn + j] = v;
                    S[SAW_ScIn + AWI.HCtx + j] = v;
                }
                if (lane < AWI.Mcd)
                {
                    float fv = F[cfo + ci * AWI.Mcd + lane];
                    S[SAW_CqIn + AWI.D + lane] = fv;
                    S[SAW_ScIn + AWI.HCtx + AWI.D + lane] = fv;
                }
                WSync();

                for (int r = lane; r < AWI.D; r += 32)
                {
                    float acc = S[SAW_QCtx + r];
                    int row = AWI.O_CqW + r * AWI.CqIn;
                    for (int c = 0; c < AWI.CqIn; c++) acc += AW[row + c] * S[SAW_CqIn + c];
                    S[SAW_QC + r] = acc * AWI.Scale;
                }
                WSync();

                if (lane < AWI.Heads)
                {
                    int hd = lane;
                    int hBase = hd * AWI.HD;
                    if (!hasValidOwn)
                    {
                        for (int d = 0; d < AWI.HD; d++) S[attOutOff + hBase + d] = 0f;
                        S[maxSynOff + hd] = 0f;
                        S[sumSynOff + hd] = 0f;
                    }
                    else
                    {
                        float mx = float.NegativeInfinity;
                        float posSum = 0f;
                        for (int k = 0; k < nOwned; k++)
                        {
                            int oid = U16[oo + k];
                            if (oid <= 0 || oid >= AWI.Vocab) continue;
                            int ko = AWI.O_AK + oid * AWI.D + hBase;
                            float s = 0f;
                            for (int d = 0; d < AWI.HD; d++) s += S[SAW_QC + hBase + d] * AW[ko + d];
                            if (s > mx) mx = s;
                            if (s > 0f) posSum += s;
                        }
                        double z = 0.0;
                        double a0 = 0, a1 = 0, a2 = 0, a3 = 0, a4 = 0, a5 = 0, a6 = 0, a7 = 0;
                        for (int k = 0; k < nOwned; k++)
                        {
                            int oid = U16[oo + k];
                            if (oid <= 0 || oid >= AWI.Vocab) continue;
                            int ko = oid * AWI.D + hBase;
                            int ak = AWI.O_AK + ko, av = AWI.O_AV + ko;
                            float s = 0f;
                            for (int d = 0; d < AWI.HD; d++) s += S[SAW_QC + hBase + d] * AW[ak + d];
                            double w = UltraMath.ExpD((double)(s - mx));
                            z += w;
                            a0 += w * AW[av + 0]; a1 += w * AW[av + 1]; a2 += w * AW[av + 2]; a3 += w * AW[av + 3];
                            a4 += w * AW[av + 4]; a5 += w * AW[av + 5]; a6 += w * AW[av + 6]; a7 += w * AW[av + 7];
                        }
                        double invZ = 1.0 / z;
                        int zOut = attOutOff + hBase;
                        S[zOut + 0] = (float)(a0 * invZ); S[zOut + 1] = (float)(a1 * invZ);
                        S[zOut + 2] = (float)(a2 * invZ); S[zOut + 3] = (float)(a3 * invZ);
                        S[zOut + 4] = (float)(a4 * invZ); S[zOut + 5] = (float)(a5 * invZ);
                        S[zOut + 6] = (float)(a6 * invZ); S[zOut + 7] = (float)(a7 * invZ);
                        S[maxSynOff + hd] = mx;
                        S[sumSynOff + hd] = posSum * 0.1f;
                    }
                }
                WSync();

                for (int r = lane; r < AWI.HEnc; r += 32)
                {
                    float acc = AW[AWI.O_Sc0B + r];
                    int row = AWI.O_Sc0W + r * AWI.ScIn;
                    for (int c = 0; c < AWI.ScIn; c++) acc += AW[row + c] * S[SAW_ScIn + c];
                    S[SAW_SA0 + r] = acc > 0f ? acc : 0f;
                }
                WSync();

                for (int r = lane; r < AWI.HSc1; r += 32)
                {
                    float acc = AW[AWI.O_Sc1B + r];
                    int row = AWI.O_Sc1W + r * AWI.HEnc;
                    for (int c = 0; c < AWI.HEnc; c++) acc += AW[row + c] * S[SAW_SA0 + c];
                    S[SAW_SA1 + r] = acc > 0f ? acc : 0f;
                }
                WSync();

                if (lane == 0)
                {
                    float delta = AW[AWI.O_Sc2B];
                    for (int r = 0; r < AWI.HSc1; r++) delta += AW[AWI.O_Sc2W + r] * S[SAW_SA1 + r];
                    F[lo + ci] += delta;
                }
                WSync();
            }
        }

        // =====================================================================
        //  手の引き方 (RlBridge.ChooseLocal とビット一致: greedy / stochastic)
        // =====================================================================
        public static int PickAction(ArrayView<float> logits, int lo, int nc, bool greedy, ref CompatPrng prng, ArrayView<double> prBuf, int po, out float logProb)
        {
            double mx = double.NegativeInfinity;
            for (int i = 0; i < nc; i++) if (logits[lo + i] > mx) mx = logits[lo + i];
            double z = 0.0;
            for (int i = 0; i < nc; i++) { double p = UltraMath.ExpD((double)logits[lo + i] - mx); prBuf[po + i] = p; z += p; }
            int pick = 0;
            if (greedy)
            {
                for (int i = 1; i < nc; i++) if (logits[lo + i] > logits[lo + pick]) pick = i;
            }
            else
            {
                double u = CompatPrng.NextDouble(ref prng) * z, c = 0.0;
                pick = nc - 1;
                for (int i = 0; i < nc; i++) { c += prBuf[po + i]; if (u < c) { pick = i; break; } }
            }
            logProb = (float)UltraMath.LogD(prBuf[po + pick] / z);
            return pick;
        }

        // =====================================================================
        //  GTRJ v1 書き出し (gpu/DESIGN.md §8-2・gpu/train/gtrj.py と 1 バイト単位一致)
        // =====================================================================
        public struct GtrjRun
        {
            public long seed;
            public uint decOffset, decCount;
            public int depth, weightsVer;
            public byte c3, c5, won, flags;
        }

        /// <summary>[詰めた軌跡] GTRJ v2: 頭 64 B (版 2・予備の 16 B の頭に 所持の総数 u32・候補の総数 u32) → ランの表 (v1 と同じ 32 B)
        /// → 判断の表 (136 B: 局面 f32×28・所持の数 u16・候補の数 u16・手 i32・BOT の手 i32・対数確率 f32・所持の場所 u32・候補の場所 u32)
        /// → 所持の ID u16[所持の総数] → 候補の ID u16[候補の総数] → 候補の特徴 f32[候補の総数 × 20]。 書き終えてから置き換える。</summary>
        public static void WriteGtrjV2(string path, GtrjRun[] runs, int weightsVer, long seedStart, float[] states, ushort[] nOwn, ushort[] nCand, int[] actions, int[] botBests, float[] logProbs,
                                       uint[] ownOff, uint[] candOff, ushort[] ownedIds, ushort[] candIds, float[] candFeats, int nDecs)
        {
            string tmp = path + ".tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 22))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(new[] { (byte)'G', (byte)'T', (byte)'R', (byte)'J' });
                bw.Write((uint)2); bw.Write((uint)UWI.Msd); bw.Write((uint)UWI.Mcd); bw.Write((uint)MaxOwned); bw.Write((uint)MaxCands); bw.Write((uint)0);
                bw.Write((uint)runs.Length); bw.Write((uint)nDecs); bw.Write(weightsVer); bw.Write(seedStart);
                bw.Write((uint)ownedIds.Length); bw.Write((uint)candIds.Length); bw.Write((ulong)0);
                foreach (var r in runs)
                {
                    bw.Write((long)r.seed); bw.Write(r.decOffset); bw.Write(r.decCount); bw.Write(r.depth); bw.Write(r.weightsVer);
                    bw.Write(r.c3); bw.Write(r.c5); bw.Write(r.won); bw.Write(r.flags); bw.Write((uint)0);
                }
                var db = new byte[136];
                for (int i = 0; i < nDecs; i++)
                {
                    var stSpan = System.Runtime.InteropServices.MemoryMarshal.AsBytes(states.AsSpan((int)((long)i * UWI.Msd), UWI.Msd));
                    stSpan.CopyTo(db);
                    BitConverter.TryWriteBytes(new Span<byte>(db, 112, 2), nOwn[i]); BitConverter.TryWriteBytes(new Span<byte>(db, 114, 2), nCand[i]);
                    BitConverter.TryWriteBytes(new Span<byte>(db, 116, 4), actions[i]); BitConverter.TryWriteBytes(new Span<byte>(db, 120, 4), botBests[i]);
                    BitConverter.TryWriteBytes(new Span<byte>(db, 124, 4), logProbs[i]); BitConverter.TryWriteBytes(new Span<byte>(db, 128, 4), ownOff[i]); BitConverter.TryWriteBytes(new Span<byte>(db, 132, 4), candOff[i]);
                    bw.Write(db);
                }
                fs.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(ownedIds.AsSpan()));
                fs.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(candIds.AsSpan()));
                const int CfChunk = 1 << 26;
                for (int off = 0; off < candFeats.Length; off += CfChunk)
                {
                    int len = Math.Min(CfChunk, candFeats.Length - off);
                    fs.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(candFeats.AsSpan(off, len)));
                }
            }
            File.Move(tmp, path, true);
        }

        public static void WriteGtrj(string path, GtrjRun[] runs, int weightsVer, long seedStart,
            float[] states, ushort[] nOwn, ushort[] nCand, int[] actions, int[] botBests, float[] logProbs,
            ushort[] ownedIds, ushort[] candIds, float[] candFeats, int nDecs)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            string tmp = path + ".tmp";
            using (var fs = File.Create(tmp))
            using (var bw = new BinaryWriter(fs, Encoding.ASCII))
            {
                // Header (64 B)
                bw.Write(new byte[] { (byte)'G', (byte)'T', (byte)'R', (byte)'J' });
                bw.Write((uint)1);
                bw.Write((uint)UWI.Msd);
                bw.Write((uint)UWI.Mcd);
                bw.Write((uint)MaxOwned);
                bw.Write((uint)MaxCands);
                bw.Write((uint)MaxDecsPerRun);
                bw.Write((uint)runs.Length);
                bw.Write((uint)nDecs);
                bw.Write(weightsVer);
                bw.Write(seedStart);
                for (int i = 0; i < 16; i++) bw.Write((byte)0);

                // Run Table (n_runs * 32 B)
                for (int i = 0; i < runs.Length; i++)
                {
                    var r = runs[i];
                    bw.Write(r.seed);
                    bw.Write(r.decOffset);
                    bw.Write(r.decCount);
                    bw.Write(r.depth);
                    bw.Write(r.weightsVer);
                    bw.Write(r.c3);
                    bw.Write(r.c5);
                    bw.Write(r.won);
                    bw.Write(r.flags);
                    bw.Write((uint)0);
                }

                // Decision Table (n_decs * 2,224 B)
                for (int i = 0; i < nDecs; i++)
                {
                    int so = i * UWI.Msd;
                    for (int j = 0; j < UWI.Msd; j++) bw.Write(states[so + j]);
                    bw.Write(nOwn[i]);
                    bw.Write(nCand[i]);
                    bw.Write(actions[i]);
                    bw.Write(botBests[i]);
                    bw.Write(logProbs[i]);
                    int oo = i * MaxOwned;
                    for (int j = 0; j < MaxOwned; j++) bw.Write(ownedIds[oo + j]);
                    int co = i * MaxCands;
                    for (int j = 0; j < MaxCands; j++) bw.Write(candIds[co + j]);
                    int fo = i * MaxCands * UWI.Mcd;
                    for (int j = 0; j < MaxCands * UWI.Mcd; j++) bw.Write(candFeats[fo + j]);
                }
            }
            File.Move(tmp, path, true);
        }

        // =====================================================================
        //  [まとめ 9] 1 ラン通しの中の Ultra (4 つの口)。 本物 = ref_root_v2_rl の RL の口 (AutoRunner.Rl.cs・RlBridge.ChooseLocal)。
        //  特徴は F が本物と一致させた関数 (PassBot.BuyScore / CursePenalty / WantsPassive・EventRoom.Score / PredictWorstHp / WouldBeCaught・TermBot の候補の点) から作る。
        //  ランごとの置き場は UltraCtx の横の入れ物 (RunSt は変えない)。 網と手の引き方は Decide (展開しない関数・ArrayView と数だけを取る)。
        // =====================================================================
        public const int FS_St = 0, FS_Cf = FS_St + UWI.Msd, FS_Lg = FS_Cf + MaxCands * UWI.Mcd, FS_Diag = FS_Lg + MaxCands, FS_Work = FS_Diag + MaxCands;
        public const int FStride = FS_Work + WorkStride;
        public const int US_Own = 0, US_Cid = MaxOwned, UStride = MaxOwned + MaxCands;   // 152 ushort / ラン
        public const int SS_Dec = 0, SS_Flags = 1, SS_Started = 2, SS_Port = 3, SS_Branch = 9, SStride = 10;   // int / ラン (口ごとの数は 3..8・9 = 分岐の段)
        /// <summary>[分岐] BR の並び: 差し替える判断の番号 (−1 = しない)・候補・塩・(出力) 網が選んだ手・候補の数・口</summary>
        ///   BR_PSalt: 手の引き方 (確率で引く手) の乱数に混ぜる写しの番号 (同じシードを K 本回す学習・0 = 元のまま)
        public const int BR_At = 0, BR_Choice = 1, BR_Salt = 2, BR_Policy = 3, BR_Nc = 4, BR_Port = 5, BR_PSalt = 6, BrW = 7;
        public const int TF_Lp = UWI.Msd + MaxCands * UWI.Mcd, TFStride = TF_Lp + 1;    // 509 floats / 判断
        public const int TI_Act = 0, TI_Bot = 1, TI_NOwn = 2, TI_NCand = 3, TI_Port = 4, TIStride = 5;
        public const int PortOffer = 0, PortShop = 1, PortEvent = 2, PortTerm = 3, PortRest = 4, PortGate = 5, NumPorts = 6;
        /// <summary>[詰めた軌跡] 1 判断の頭の語: ランの添字・判断の番号・(所持の数 | 候補の数 << 8 | 口 << 16)・選んだ手・BOT の手・対数確率 (float のビット)。</summary>
        public const int PL_Run = 0, PL_Dec = 1, PL_Sizes = 2, PL_Act = 3, PL_Bot = 4, PL_Lp = 5, PL_Head = 6;

        /// <summary>RlBridge.ChooseLocal (網・手の引き方・軌跡)。 局面・所持・候補は呼ぶ前に u の置き場 (ラン i) へ書いておく。 戻り値 = 候補の添字。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int Decide(UltraCtx u, int i, int nOwned, int nc, int botIdx, int port, int over)
        {
            int fo = i * FStride, uo = i * UStride, so = i * SStride;
            if (u.S[so + SS_Started] == 0)
            {
                CompatPrng p0 = default;
                int ps = u.BR.Length > 1 ? u.BR[i * BrW + BR_PSalt] : 0;   // 写しの番号 (0 = 本物の RlLocalPolicy と同じ種)
                CompatPrng.Init(ref p0, unchecked(u.RunIdx[i] * 7919 + u.wver * 104729 + 12345 + ps * 15485863));
                u.Prng[i] = p0; u.S[so + SS_Started] = 1;
            }
            if (u.warp != 0)
            {
                // [uwarp] lane 0 (ここ) が仕事を札に書いて合わせ、 lane 1〜31 (Serve) と同じ EvalPar を回す
                u.SJ[SJ_Fo] = fo; u.SJ[SJ_Uo] = uo; u.SJ[SJ_NOwn] = nOwned; u.SJ[SJ_Nc] = nc; u.SJ[SJ_Op] = 1;
                WSync();
                EvalPar(u.W, u.AW, u.attLoaded, u.F, fo, u.U16, uo, nOwned, nc, u.SW, 0);
            }
            else
            {
                // [uwarp・測りだけ] netRep 回同じ計算をする (結果は同じ・増えた秒 = 網の秒・GPUSIM_UNET_REP)
                int nRep = u.netRep > 1 ? u.netRep : 1;
                for (int rep = 0; rep < nRep; rep++)
                    EvalLogits(u.W, u.AW, u.attLoaded, u.F, fo + FS_St, u.U16, uo + US_Own, nOwned, u.U16, uo + US_Cid, u.F, fo + FS_Cf, nc, u.F, fo + FS_Lg, u.F, fo + FS_Work);
            }
            CompatPrng p = u.Prng[i];
            int pick = PickAction(u.F, fo + FS_Lg, nc, u.mode == 1, ref p, u.Pr, i * MaxCands, out float lp);
            u.Prng[i] = p;
            int nd = u.S[so + SS_Dec];
            if (u.BR.Length > 1)
            {
                int bo = i * BrW;
                if (nd == u.BR[bo + BR_At])
                {
                    int c = u.BR[bo + BR_Choice];
                    u.BR[bo + BR_Policy] = pick; u.BR[bo + BR_Nc] = nc; u.BR[bo + BR_Port] = port;
                    if (c >= 0 && c < nc) { pick = c; u.S[so + SS_Branch] = 1; } else u.S[so + SS_Branch] = 3;   // 1 = 差し替えた (次のつなぎで塩を混ぜる)・3 = 候補が足りない
                }
            }
            int fl = u.S[so + SS_Flags] | over;
            if (u.plCap > 0)
            {   // [詰めた軌跡] 判断 1 つ = 頭 6 語 + 局面 28 + 候補の特徴 (候補の数 × 20) + 所持と候補の ID (16 bit × 2 で 1 語)。 置き場は全部のランで 1 本 (64-bit 原子加算で大バッチ対応)
                int words = PL_Head + UWI.Msd + nc * UWI.Mcd + ((nOwned + nc + 1) >> 1);
                ulong uoff = Atomic.Add(ref u.PC[0], (ulong)words);
                if (uoff + (ulong)words <= (ulong)u.plCap)
                {
                    long off = (long)uoff;
                    u.PL[off + PL_Run] = i; u.PL[off + PL_Dec] = nd; u.PL[off + PL_Sizes] = nOwned | (nc << 8) | (port << 16);
                    u.PL[off + PL_Act] = pick; u.PL[off + PL_Bot] = botIdx; u.PL[off + PL_Lp] = (int)Interop.FloatAsInt(lp);
                    long w = off + PL_Head;
                    for (int k = 0; k < UWI.Msd; k++) u.PL[w++] = (int)Interop.FloatAsInt(u.F[fo + FS_St + k]);
                    for (int k = 0; k < nc * UWI.Mcd; k++) u.PL[w++] = (int)Interop.FloatAsInt(u.F[fo + FS_Cf + k]);
                    int nid = nOwned + nc;
                    for (int k = 0; k < nid; k += 2)
                    {
                        int a0 = k < nOwned ? u.U16[uo + US_Own + k] : u.U16[uo + US_Cid + k - nOwned];
                        int k1 = k + 1; int a1 = k1 >= nid ? 0 : k1 < nOwned ? u.U16[uo + US_Own + k1] : u.U16[uo + US_Cid + k1 - nOwned];
                        u.PL[w++] = (a0 & 0xFFFF) | (a1 << 16);
                    }
                }
                else
                {
                    if (uoff < (ulong)u.plCap) u.PL[(long)uoff + PL_Run] = -1;
                    fl |= FlagDecOver;   // 置き場が足りない (GPUSIM_TRJ_KB を上げる)
                }
            }
            else if (u.maxDec > 0)
            {
                if (nd < u.maxDec)
                {
                    int d = i * u.maxDec + nd;
                    int to = d * TFStride;
                    for (int k = 0; k < UWI.Msd; k++) u.TF[to + k] = u.F[fo + FS_St + k];
                    int ncf = nc * UWI.Mcd;
                    for (int k = 0; k < MaxCands * UWI.Mcd; k++) u.TF[to + UWI.Msd + k] = k < ncf ? u.F[fo + FS_Cf + k] : 0f;
                    u.TF[to + TF_Lp] = lp;
                    int tu = d * UStride;
                    for (int k = 0; k < MaxOwned; k++) u.TU[tu + k] = k < nOwned ? u.U16[uo + US_Own + k] : (ushort)0;
                    for (int k = 0; k < MaxCands; k++) u.TU[tu + MaxOwned + k] = k < nc ? u.U16[uo + US_Cid + k] : (ushort)0;
                    int ti = d * TIStride;
                    u.TI[ti + TI_Act] = pick; u.TI[ti + TI_Bot] = botIdx; u.TI[ti + TI_NOwn] = nOwned; u.TI[ti + TI_NCand] = nc; u.TI[ti + TI_Port] = port;
                }
                else fl |= FlagDecOver;
            }
            u.S[so + SS_Flags] = fl;
            u.S[so + SS_Dec] = nd + 1;
            u.S[so + SS_Port + port] = u.S[so + SS_Port + port] + 1;
            return pick;
        }

        /// <summary>BuildMacroState (AutoRunner.Rl.cs:548) と BuildOwnedIds を置き場へ。 戻り値 = 所持の数 (64 を超えたら over に印)。</summary>
        public static int PutState(ref RunSt s, ArrayView<int> RT, UltraCtx u, int i, ref int over)
        {
            int fo = i * FStride + FS_St, uo = i * UStride + US_Own;
            int oItems = RT[RTI.O_Items];
            int nConsTot = 0, nConsTypes = RT[RTI.N_Cons];
            for (int c = 0; c < nConsTypes; c++) nConsTot += RunStOps.GetCons(ref s, c);
            int pm1 = s.pmax > 1 ? s.pmax : 1;
            u.F[fo + 0] = s.depth / 8f;
            u.F[fo + 1] = s.php / (float)pm1;
            u.F[fo + 2] = s.pmax / 100f;
            u.F[fo + 3] = s.provision / (float)(s.provisionCap > 1 ? s.provisionCap : 1);
            int cn = s.coins > 0 ? s.coins : 0;
            float lg = cn < u.UT[UTI.C_LogN] ? Interop.IntAsFloat((uint)u.UT[u.UT[UTI.O_LogTab] + cn]) : (float)UltraMath.LogD(1 + cn);   // (float)Math.Log(1 + coins) は表で
            u.F[fo + 4] = lg / 6f;
            u.F[fo + 5] = s.weaponMaterials / 20f;
            u.F[fo + 6] = (s.nfx + s.junk.n) / 25f;   // ownedPassiveItems.Count (消耗品の混じり junk も数える)
            u.F[fo + 7] = nConsTot / 10f;
            u.F[fo + 8] = s.deckCount / 15f;
            u.F[fo + 9] = s.lockCount / 4f;
            for (int a = 0; a < 8; a++)
            {
                u.F[fo + 10 + a] = LootPool.CountAxisOwned(ref s, a + 1, RT) / 10f;
                u.F[fo + 18 + a] = IsAxisLocked(ref s, a + 1) ? 1f : 0f;
            }
            float fam = 0f; int wRar = 0;
            if (s.equippedWeaponId > 0)
            {
                int wio = oItems + s.equippedWeaponId * RTI.ItemStride;
                int wf = RT[wio + RTI.IF_WpnFam];
                if (wf == 1) fam = 0.25f; else if (wf == 2) fam = 0.5f; else if (wf == 3) fam = 0.75f; else if (wf == 4) fam = 1f;
                wRar = RT[wio + RTI.IF_Rarity];
            }
            u.F[fo + 26] = fam;
            u.F[fo + 27] = (s.weaponPlus + wRar) / 5f;
            int oPassIdx = u.UT[UTI.O_ItemPassIdx];
            int cap = u.attLoaded != 0 ? MaxOwned : 64;
            int n = 0;
            for (int k = 0; k < s.nfx; k++)
            {
                int id = RunStOps.GetFx(ref s, k);
                if (id <= 0) continue;
                int idx = u.UT[oPassIdx + id];
                if (idx <= 0) continue;
                if (n < cap) u.U16[uo + n++] = (ushort)idx; else over |= FlagOwnedOver;
            }
            if (u.attLoaded != 0)
            {
                if (s.equippedWeaponId > 0)
                {
                    int wTok = u.UT[u.UT[UTI.O_WpnTokIdx] + s.equippedWeaponId * 2 + (s.weaponPlus > 0 ? 1 : 0)];
                    if (wTok > 0) { if (n < cap) u.U16[uo + n++] = (ushort)wTok; else over |= FlagOwnedOver; }
                }
                if (s.equippedDiceId >= 0)
                {
                    int dTok = u.UT[u.UT[UTI.O_DieTokIdx] + s.equippedDiceId];
                    if (dTok > 0) { if (n < cap) u.U16[uo + n++] = (ushort)dTok; else over |= FlagOwnedOver; }
                }
                int oConsOrd = u.UT[UTI.O_ConsOrdToId];
                for (int ord = 0; ord < nConsTypes; ord++)
                {
                    int cid = u.UT[oConsOrd + ord];
                    if (cid < 0) continue;
                    int cnt = RunStOps.GetCons(ref s, cid);
                    if (cnt > 4) cnt = 4;
                    for (int q = 0; q < cnt; q++)
                    {
                        if (n < cap) u.U16[uo + n++] = (ushort)(440 + ord); else over |= FlagOwnedOver;
                    }
                }
                int oTermFull = u.UT[UTI.O_TermFullIdx];
                for (int k = 0; k < s.deckCount; k++)
                {
                    int tTok = u.UT[oTermFull + RunStOps.GetDeck(ref s, k)];
                    if (tTok > 0) { if (n < cap) u.U16[uo + n++] = (ushort)tTok; else over |= FlagOwnedOver; }
                }
                if (s.gateBoon != 0)
                {
                    if (GameLoop.GateBoons.BloodAtk(s.gateBoon) > 0)
                    { if (n < cap) u.U16[uo + n++] = AWI.TokGateBoonBlood; else over |= FlagOwnedOver; }
                    int rk = GameLoop.GateBoons.RelicKind(s.gateBoon);
                    if (rk >= 1 && rk <= 10)
                    {
                        int rt = GameLoop.GateBoons.RelicTier(s.gateBoon);
                        if (rt < 0) rt = 0; else if (rt > 3) rt = 3;
                        if (n < cap) u.U16[uo + n++] = (ushort)(470 + (rk - 1) * 4 + rt); else over |= FlagOwnedOver;
                    }
                    if (GameLoop.GateBoons.StageShield(s.gateBoon) > 0 || GameLoop.GateBoons.StageCharge(s.gateBoon) > 0)
                    { if (n < cap) u.U16[uo + n++] = AWI.TokGateBoonTransfer; else over |= FlagOwnedOver; }
                }
            }
            return n;
        }

        static void PutCand(UltraCtx u, int i, int c, int cid, float f0, float f1, float f2, float f3, float f4, float f5, float f6, float f7, float f8, float f9,
            float f10, float f11, float f12, float f13, float f14, float f15, float f16, float f17, float f18, float f19)
        {
            u.U16[i * UStride + US_Cid + c] = (ushort)cid;
            int f = i * FStride + FS_Cf + c * UWI.Mcd;
            u.F[f + 0] = f0; u.F[f + 1] = f1; u.F[f + 2] = f2; u.F[f + 3] = f3; u.F[f + 4] = f4; u.F[f + 5] = f5; u.F[f + 6] = f6; u.F[f + 7] = f7; u.F[f + 8] = f8; u.F[f + 9] = f9;
            u.F[f + 10] = f10; u.F[f + 11] = f11; u.F[f + 12] = f12; u.F[f + 13] = f13; u.F[f + 14] = f14; u.F[f + 15] = f15; u.F[f + 16] = f16; u.F[f + 17] = f17; u.F[f + 18] = f18; u.F[f + 19] = f19;
        }

        /// <summary>口 0: RlChooseOffer (AutoRunner.Rl.cs:93)。 best = Super の手 (−1 = 見送り)・sg = AxisPool.SkipGoldFor。 戻り値 = 添字・−1 = 見送り換金。</summary>
        public static int Offer(ref RunSt s, ulong o0, ulong o1, int n, int best, int sg, ArrayView<int> RT, ArrayView<int> PT, UltraCtx u)
        {
            int i = u.i, over = 0;
            int nOwn = PutState(ref s, RT, u, i, ref over);
            int oItems = RT[RTI.O_Items], oPassIdx = u.UT[UTI.O_ItemPassIdx];
            int nc = 0;
            for (int k = 0; k < n; k++)
            {
                if (nc >= MaxCands - 1) { over |= FlagCandsOver; break; }
                int id = PassBot.OfferAt(o0, o1, k);
                int io = oItems + id * RTI.ItemStride;
                int ax = RT[io + RTI.IF_Axis];
                bool ranked = ax >= 1 && ax <= 8;
                bool inLock = ranked && IsAxisLocked(ref s, ax);
                bool newSlot = ranked && !inLock && s.lockCount < AxisPool.LockSlots;
                float rarity = (RT[io + RTI.IF_Rarity] + 1) / 4f;
                float axisCnt = ranked ? LootPool.CountAxisOwned(ref s, ax, RT) / 10f : 0f;
                float buyScore = FX.Div(PassBot.BuyScore(ref s, id, RT, PT), 10f);
                float cursed = PassBot.CursePenalty(ref s, id, PT) > 0f ? 1f : 0f;
                float wants = PassBot.WantsPassive(ref s, id, RT) ? 1f : 0f;
                PutCand(u, i, nc, u.UT[oPassIdx + id], 0f, rarity, 0f, ranked ? 1f : 0f, axisCnt, inLock ? 1f : 0f, newSlot ? 1f : 0f, !ranked ? 1f : 0f, buyScore, cursed, wants,
                    0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f);
                nc++;
            }
            PutCand(u, i, nc, u.attLoaded != 0 ? AWI.TokOfferSkip : 0, 0.75f, 0f, sg / 50f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, best < 0 ? 1f : 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f);
            nc++;
            int botIdx = best >= 0 && best < n ? best : n;
            int pick = Decide(u, i, nOwn, nc, botIdx, PortOffer, over);
            return pick >= 0 && pick < n ? pick : -1;
        }

        /// <summary>口 3: RlChooseTerminal (AutoRunner.Rl.cs:479)。 diag = 候補ごとの点 (置き場 FS_Diag に TermBot が書いた)。 戻り値 = 添字・−1 = 受け取らない。</summary>
        public static int Terminal(ref RunSt s, ulong offers, int n, int best, int shop, int total, float shareNow, float blkShareNow, ArrayView<int> RT, UltraCtx u)
        {
            int i = u.i, over = 0;
            int nOwn = PutState(ref s, RT, u, i, ref over);
            int oTerms = RT[RTI.O_Terms], oTermIdx = u.UT[UTI.O_TermIdx], oTermFlags = u.UT[UTI.O_TermFlags];
            float tot15 = MinF(2f, total / 15f), shopF = shop != 0 ? 1f : 0f, shopP = shop != 0 ? -0.5f : 0f;
            int nc = 0;
            for (int k = 0; k < n; k++)
            {
                if (nc >= MaxCands - 1) { over |= FlagCandsOver; break; }
                int tid = (int)((offers >> (k * 8)) & 0xFFUL);
                int tf = u.UT[oTermFlags + tid];
                float rar = (tf & UTI.TF_Rare) != 0 ? 1f : (tf & UTI.TF_Basic) != 0 ? 0.25f : 0.5f;
                bool hasAxis = (tf & UTI.TF_HasAxis) != 0;
                int ax = hasAxis ? RT[oTerms + tid * RTI.TermStride + RTI.TF_Axis] : 0;
                float axCnt = hasAxis ? LootPool.CountAxisOwned(ref s, ax, RT) / 10f : 0f;
                int copies = 0;
                for (int q = 0; q < s.deckCount; q++) if (RunStOps.GetDeck(ref s, q) == tid) copies++;
                float dsc = u.F[i * FStride + FS_Diag + k];
                float sc = MaxF(-2f, MinF(2f, dsc / 5f));
                PutCand(u, i, nc, u.UT[oTermIdx + tid], -0.75f, rar, shopP, hasAxis ? 1f : 0f, axCnt,
                    (tf & UTI.TF_Attack) != 0 ? 1f : 0f, (tf & UTI.TF_Block) != 0 ? 1f : 0f, (tf & UTI.TF_Disp) != 0 ? 1f : 0f,
                    sc, MinF(2f, copies / 3f), k == best ? 1f : 0f, (tf & UTI.TF_Perm) != 0 ? 1f : 0f, shareNow, blkShareNow,
                    0f, 0f, 1f, 0f, tot15, shopF);
                nc++;
            }
            PutCand(u, i, nc, u.attLoaded != 0 ? AWI.TokTermSkip : 0, -1.0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, best < 0 ? 1f : 0f, 0f, shareNow, blkShareNow, 0f, 0f, 1f, 1f, tot15, shopF);
            nc++;
            int botIdx = best >= 0 && best < n ? best : n;
            int pick = Decide(u, i, nOwn, nc, botIdx, PortTerm, over);
            return pick >= 0 && pick < n ? pick : -1;
        }
    }

    /// <summary>[まとめ 9] Ultra の束 (DrvTabs.U)。 mode 0 = Super だけ (何も読まない)・1 = Ultra の最良の手・2 = Ultra の確率で引く手。 i = ラン (部屋のカーネルが入れる)。</summary>
    public struct UltraCtx
    {
        public ArrayView<float> W, AW, F, TF;
        public ArrayView<int> UT, S, TI, RunIdx, I;   // I = ラン × 24 (候補 → 手: 店の枠・イベントの選択肢・休憩と門の候補番号)
        public ArrayView<ushort> U16, TU;
        public ArrayView<double> Pr;
        public ArrayView<CompatPrng> Prng;
        public int mode, wver, maxDec, i;
        public int attLoaded, attFlags;
        /// <summary>[uwarp] 1 ラン = 1 ワープの部屋のカーネルの時だけ: SJ = 仕事の札 (共有メモリ・UltraGpu.SJ_*)・SW = 網の中間 (共有メモリ・UltraGpu.SW_*)・warp = 1。 0 なら網は 1 本で順に (EvalLogits)。</summary>
        public ArrayView<int> SJ;
        public ArrayView<float> SW;
        public int warp;
        public int netRep;   // [uwarp・測りだけ] 1 本の網を何回回すか (既定 1)
        /// <summary>[分岐] ラン × BrW (BR_*): d 番目の判断を候補 c に差し替え、 次のつなぎで乱数の塩を混ぜ替える。 長さ 1 なら使わない。</summary>
        public ArrayView<int> BR;
        /// <summary>[詰めた軌跡] PL = 判断を詰めて書く 1 本の置き場 (int の語)・PC[0] = 払い出した語の数 (64-bit 原子加算)・plCap = 置き場の語の数 (0 なら使わない)。 並びは UltraGpu.PL_*。</summary>
        public ArrayView<int> PL; public ArrayView<ulong> PC; public long plCap;
    }
}
