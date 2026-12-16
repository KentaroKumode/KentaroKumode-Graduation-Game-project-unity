using System;
using System.Collections.Generic;
using CombatSystem;
using EventSystem;
using GameLoop;
using ItemSystem;
using ItemSystem.PassiveSkills;
using ItemSystem.Shop;

namespace AutoTest
{
    /// <summary>
    /// AutoRunner: 技量 Ultra ([MAX] / 将来の [HIGH-MAX]・[LOW]) のマクロ判断。
    /// 学習済み <see cref="UltraMacroPolicy"/> を使って秘宝提示・ショップ・イベント・端子報酬・休憩・門を純 C# で決定論的に選ぶ。
    /// </summary>
    public partial class AutoRunner
    {
        public bool IsUltraMacroActive => UsesUltraModel && UltraMacroPolicy.IsLoaded;

        private static float ClampU(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);

        /// <summary>Ultra: 秘宝提示 + 見送り換金 (末尾候補)。戻り値 = 0..offers.Count-1 または -1 (見送り)。</summary>
        public static int UltraChooseOffer(RunState run, IReadOnlyList<string> offers, int botBest)
            => ExecuteUltraOffer(run, offers, botBest, UltraMacroPolicy.Choose);

        internal static int ExecuteUltraOffer(RunState run, IReadOnlyList<string> offers, int botBest,
            Func<float[], List<int>, List<int>, List<float[]>, int, int> chooseFn)
        {
            if (run == null || offers == null || offers.Count == 0 || !UltraMacroPolicy.IsLoaded) return botBest;
            bool attOn = UltraMacroPolicy.HasAttention;
            var state = BuildUltraState(run);
            var owned = UltraMacroPolicy.BuildOwnedIds(run, attOn);
            int n = offers.Count;
            var candIds = new List<int>(n + 1);
            var cands = new List<float[]>(n + 1);
            var db = ItemDatabase.Instance;
            int lockCount = run.lockedAxes != null ? run.lockedAxes.Count : 0;
            int skipGold = AxisPool.SkipGoldFor(offers, run);
            for (int i = 0; i < n; i++)
            {
                string id = offers[i];
                var d = db?.GetItem(id);
                bool ranked = d != null && AxisPool.IsRanked(d.axis);
                bool inLock = ranked && run.lockedAxes != null && run.lockedAxes.Contains(d.axis);
                bool newSlot = ranked && !inLock && lockCount < AxisPool.LockSlots;
                float rarity = d != null ? ((int)d.rarity + 1) / 4f : 0f;
                float axisCnt = ranked ? AxisRules.Count(run, d.axis) / 10f : 0f;
                float buyScore = LearnedPriorityProvider.BuyScore(id) / 10f;
                float cursed = BotHooks.CursePenalty(id) > 0f ? 1f : 0f;
                float wants = BotHooks.WantsPassive(run, id) ? 1f : 0f;
                candIds.Add(UltraMacroPolicy.PassiveIndex(id));
                cands.Add(new float[]
                {
                    0f, rarity, 0f, ranked ? 1f : 0f, axisCnt,
                    inLock ? 1f : 0f, newSlot ? 1f : 0f, !ranked ? 1f : 0f, buyScore, cursed, wants,
                    0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f
                });
            }
            candIds.Add(attOn ? UltraMacroPolicy.TokOfferSkip : 0);
            cands.Add(new float[]
            {
                0.75f, 0f, skipGold / 50f, 0f, 0f,
                0f, 0f, 0f, 0f, 0f, botBest < 0 ? 1f : 0f,
                0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f
            });
            int botIdx = botBest >= 0 && botBest < n ? botBest : n;
            int pick = chooseFn(state, owned, candIds, cands, botIdx);
            return pick >= 0 && pick < n ? pick : -1;
        }

        /// <summary>Ultra: 秘宝取り替え (イベント TradePassive / 交換マス) の差し出し候補選択。戻り値 = 0..offers.Count-1。</summary>
        public static int UltraChooseTradeAway(RunState run, IReadOnlyList<string> offers, int botBest)
            => ExecuteUltraTradeAway(run, offers, botBest, UltraMacroPolicy.Choose);

        internal static int ExecuteUltraTradeAway(RunState run, IReadOnlyList<string> offers, int botBest,
            Func<float[], List<int>, List<int>, List<float[]>, int, int> chooseFn)
        {
            if (run == null || offers == null || offers.Count < 2 || !UltraMacroPolicy.IsLoaded) return botBest;
            int nc = offers.Count < UltraGpuCapCands ? offers.Count : UltraGpuCapCands;
            int botIdx = (botBest >= 0 && botBest < nc) ? botBest : 0;
            var state = BuildUltraState(run);
            var owned = UltraMacroPolicy.BuildOwnedIds(run, UltraMacroPolicy.HasAttention);
            var candIds = new List<int>(nc);
            var cands = new List<float[]>(nc);
            var db = ItemDatabase.Instance;
            float bsBot = LearnedPriorityProvider.BuyScore(offers[botIdx]);
            for (int ci = 0; ci < nc; ci++)
            {
                string id = offers[ci];
                var d = db?.GetItem(id);
                bool ranked = d != null && AxisPool.IsRanked(d.axis);
                bool inLock = ranked && run.lockedAxes != null && run.lockedAxes.Contains(d.axis);
                float rar = d != null ? ((int)d.rarity + 1) / 4f : 0f;
                float axisCnt = ranked ? AxisRules.Count(run, d.axis) / 10f : 0f;
                float bs = LearnedPriorityProvider.BuyScore(id);
                float f1 = -bs / 100f;
                if (f1 > 0.04f) f1 = 0.04f;
                else if (f1 < -1f) f1 = -1f;
                bool dead = GateBoons.IsDeadInVesca(id);
                float prior = 0f;
                if (ci != botIdx)
                {
                    float diff = bs - bsBot;
                    prior = ClampU(-0.08f * diff, -4f, -0.05f);
                }
                candIds.Add(UltraMacroPolicy.PassiveIndex(id));
                cands.Add(new float[]
                {
                    -1.5f, f1, rar, ranked ? 1f : 0f, axisCnt,
                    inLock ? 1f : 0f, !ranked ? 1f : 0f, dead ? 1f : 0f, -bs / 10f, 0f,
                    ci == botIdx ? 1f : 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, prior
                });
            }
            int pick = chooseFn(state, owned, candIds, cands, botIdx);
            return (pick >= 0 && pick < nc) ? pick : botIdx;
        }

        private static int ChallengeDebuffKindIndex(string kind)
        {
            switch (kind)
            {
                case MetaProgression.ChallengeCards.EnemyAtk:    return 0;
                case MetaProgression.ChallengeCards.Heavy:       return 1;
                case MetaProgression.ChallengeCards.Twin:        return 2;
                case MetaProgression.ChallengeCards.Opener:      return 3;
                case MetaProgression.ChallengeCards.EnemyHp:     return 4;
                case MetaProgression.ChallengeCards.Steel:       return 5;
                case MetaProgression.ChallengeCards.Regen:       return 6;
                case MetaProgression.ChallengeCards.Ukemi:       return 7;
                case MetaProgression.ChallengeCards.Deadline:    return 8;
                case MetaProgression.ChallengeCards.HeavyDice:   return 9;
                case MetaProgression.ChallengeCards.Clog:        return 10;
                case MetaProgression.ChallengeCards.Heal:        return 11;
                case MetaProgression.ChallengeCards.Price:       return 12;
                case MetaProgression.ChallengeCards.Money:       return 13;
                case MetaProgression.ChallengeCards.Lowball:     return 14;
                case MetaProgression.ChallengeCards.Bag:         return 15;
                case MetaProgression.ChallengeCards.SinPride:    return 16;
                case MetaProgression.ChallengeCards.SinEnvy:     return 17;
                case MetaProgression.ChallengeCards.SinGreed:    return 18;
                case MetaProgression.ChallengeCards.SinWrath:    return 19;
                case MetaProgression.ChallengeCards.SinSloth:    return 20;
                case MetaProgression.ChallengeCards.SinGluttony: return 21;
                case MetaProgression.ChallengeCards.SinLust:     return 22;
                default: return -1;
            }
        }

        private static int ChallengeBuffKindIndex(string kind)
        {
            switch (kind)
            {
                case MetaProgression.ChallengeCards.Charge:   return 0;
                case MetaProgression.ChallengeCards.Poison:   return 1;
                case MetaProgression.ChallengeCards.Shield:   return 2;
                case MetaProgression.ChallengeCards.Bleed:    return 3;
                case MetaProgression.ChallengeCards.Heat:     return 4;
                case MetaProgression.ChallengeCards.Crit:     return 5;
                case MetaProgression.ChallengeCards.Deck:     return 6;
                case MetaProgression.ChallengeCards.Role:     return 7;
                case MetaProgression.ChallengeCards.Blade:    return 8;
                case MetaProgression.ChallengeCards.MaxHp:    return 9;
                case MetaProgression.ChallengeCards.HealUp:   return 10;
                case MetaProgression.ChallengeCards.Regular:  return 11;
                case MetaProgression.ChallengeCards.Pursuit:  return 12;
                case MetaProgression.ChallengeCards.Appraise: return 13;
                default: return -1;
            }
        }

        /// <summary>Ultra: 挑戦カード 2 択 (PortChallenge = 6・AttFlagChallenge = 32)。戻り値 = 0..offer.Count-1。</summary>
        public static int UltraChooseChallenge(RunState run, IReadOnlyList<string> offer, int botBest)
            => ExecuteUltraChallenge(run, offer, botBest, UltraMacroPolicy.Choose);

        internal static int ExecuteUltraChallenge(RunState run, IReadOnlyList<string> offer, int botBest,
            Func<float[], List<int>, List<int>, List<float[]>, int, int> chooseFn)
        {
            if (run == null || offer == null || offer.Count < 2 || run.challengeDifficulty <= 0
                || !UltraMacroPolicy.IsLoaded || !UltraMacroPolicy.UnshackledChallenge)
                return botBest;

            int nc = offer.Count < UltraGpuCapCands ? offer.Count : UltraGpuCapCands;
            int botIdx = (botBest >= 0 && botBest < nc) ? botBest : 0;
            var state = BuildUltraState(run);
            var owned = UltraMacroPolicy.BuildOwnedIds(run, true);
            var candIds = new List<int>(nc);
            var cands = new List<float[]>(nc);
            float diffF = run.challengeDifficulty / 10f;
            float slotF = ClampU((run.currentFloor - 1) / 4f, 0f, 1f);

            for (int i = 0; i < nc; i++)
            {
                MetaProgression.ChallengeCards.Split(offer[i], out var deb, out var buf);
                bool isSin = deb != null && MetaProgression.ChallengeCards.IsSin(deb.kind);
                int debIdx = deb != null ? ChallengeDebuffKindIndex(deb.kind) : -1;
                int bufIdx = buf != null ? ChallengeBuffKindIndex(buf.kind) : -1;
                bool bufIsAxis = buf != null && buf.axis != null;
                float bufAxCnt = bufIsAxis ? AxisRules.Count(run, buf.axis) / 10f : 0f;
                bool bufInLock = bufIsAxis && run.lockedAxes != null && run.lockedAxes.Contains(buf.axis);
                int cid = isSin
                    ? UltraMacroPolicy.SinTokenOf(deb.kind)
                    : (i == 0 ? UltraMacroPolicy.TokChalOpt0 : UltraMacroPolicy.TokChalOpt1);
                bool isBot = i == botIdx;
                var fam = deb != null ? deb.family : MetaProgression.ChallengeCards.Family.None;

                candIds.Add(cid);
                cands.Add(new float[]
                {
                    -1.75f,
                    deb != null ? deb.tier / 4f : 0f,
                    isSin ? 1f : 0f,
                    deb != null ? (int)fam / 4f : 0f,
                    debIdx >= 0 ? (debIdx + 1) / 24f : 0f,
                    fam == MetaProgression.ChallengeCards.Family.Attack ? 1f : 0f,
                    fam == MetaProgression.ChallengeCards.Family.Durability ? 1f : 0f,
                    fam == MetaProgression.ChallengeCards.Family.Hand ? 1f : 0f,
                    fam == MetaProgression.ChallengeCards.Family.Economy ? 1f : 0f,
                    bufIdx >= 0 ? (bufIdx + 1) / 14f : 0f,
                    isBot ? 1f : 0f,
                    bufIsAxis ? 1f : 0f,
                    bufAxCnt,
                    bufInLock ? 1f : 0f,
                    diffF,
                    slotF,
                    deb != null ? deb.value / 100f : 0f,
                    deb != null ? deb.value2 / 100f : 0f,
                    buf != null ? Math.Min(2f, buf.value / 100f) : 0f,
                    isBot ? 1.5f : 0f
                });
            }

            int pick = chooseFn(state, owned, candIds, cands, botIdx);
            return (pick >= 0 && pick < nc) ? pick : botIdx;
        }

        /// <summary>Ultra: ショップ購入・リロール・退店。</summary>
        private void DoShopUltra(GameManager gm, ShopManager sm, ShopInventory inv, Func<int, bool> buy)
            => ExecuteUltraShop(gm, sm, inv, buy, UltraMacroPolicy.Choose, () => false);

        internal void ExecuteUltraShop(GameManager gm, ShopManager sm, ShopInventory inv, Func<int, bool> buy,
            Func<float[], List<int>, List<int>, List<float[]>, int, int> chooseFn, Func<bool> shouldAbort, Action<int> advice = null)
        {
            var run = gm.Run;
            if (run == null || inv == null || inv.slots == null) return;
            var db = ItemDatabase.Instance;
            bool attOn = UltraMacroPolicy.HasAttention;
            bool unshackled = UltraMacroPolicy.UnshackledShop;
            bool unshackledFull = UltraMacroPolicy.UnshackledShopFull;
            bool unshackledTermExch = UltraMacroPolicy.UnshackledShopTermExch;

            void BuyEssentials()
            {
                int healCount = 0;
                if (run.ownedConsumables != null)
                    foreach (var cid in run.ownedConsumables)
                        if (db?.GetItem(cid)?.consFamily == "heal") healCount++;
                int wantHeals = run.Depth >= 5 ? 3 : 2;
                for (int i = 0; i < inv.slots.Count && healCount < wantHeals; i++)
                {
                    var s = inv.slots[i];
                    if (s != null && !s.sold && s.kind == ShopSlotKind.Consumable && db?.GetItem(s.itemId)?.consFamily == "heal" && buy(i))
                        healCount++;
                }
                int upgCost = GameManager.WeaponUpgradeCost(run);
                if (upgCost > 0 && upgCost != int.MaxValue)
                {
                    for (int i = 0; i < inv.slots.Count; i++)
                    {
                        var s = inv.slots[i];
                        if (s == null || s.kind != ShopSlotKind.WeaponMaterial) continue;
                        int guard = 0;
                        while (run.weaponMaterials < upgCost && guard++ < 6 && buy(i)) { }
                    }
                }
                for (int i = 0; i < inv.slots.Count; i++)
                {
                    var s = inv.slots[i];
                    if (s != null && !s.sold && s.kind == ShopSlotKind.Dice && InventoryPower.DiePowerDelta(run, s.itemId) > 0)
                        buy(i);
                }
            }

            if (!unshackled) BuyEssentials();

            int maxSteps = unshackled ? 32 : 25;
            int matBuys = 0;
            bool termRemoved = false;
            bool trackShopSession = advice == null;
            if (trackShopSession) UltraSkillSampler.BeginShop();
            try
            {
            for (int step = 0; step < maxSteps && !shouldAbort(); step++)
            {
                var state = BuildUltraState(run);
                var owned = UltraMacroPolicy.BuildOwnedIds(run, attOn);
                int lockCount = run.lockedAxes != null ? run.lockedAxes.Count : 0;
                int affordable = ProvisionPayment.PolicyAffordable(run) - _shopReserve;
                float affDen = affordable > 1 ? (float)affordable : 1f;
                float rrNorm = inv.rerollCount / 5f;

                int healCount = 0;
                if (unshackled && run.ownedConsumables != null)
                    foreach (var cid in run.ownedConsumables)
                        if (db?.GetItem(cid)?.consFamily == "heal") healCount++;
                int wantHeals = run.Depth >= 5 ? 3 : 2;
                int upgCost = unshackled ? GameManager.WeaponUpgradeCost(run) : int.MaxValue;
                bool canSpendMat = unshackled && GameManager.CanSpendMaterials(run);
                string curDie = unshackled ? EquippedDie.IdOf(run) : null;

                var actions = new List<int>(UltraGpuCapCands);
                var candIds = new List<int>(UltraGpuCapCands);
                var cands = new List<float[]>(UltraGpuCapCands);
                int bestIdx = -1; float bestHeuristic = float.NegativeInfinity;

                for (int i = 0; i < inv.slots.Count; i++)
                {
                    var s = inv.slots[i];
                    if (s == null || s.sold) continue;
                    int effPrice = sm.EffectiveSlotPrice(i, run);
                    if (effPrice > affordable) continue;

                    if (s.kind == ShopSlotKind.Passive || s.kind == ShopSlotKind.Consumable)
                    {
                        if (BotHooks.IsBanned(s.itemId)) continue;
                        if (s.kind == ShopSlotKind.Passive && BotHooks.BlocksFocusSlot(run, s.itemId)) continue;
                        if (actions.Count >= UltraGpuCapCands - 2) break;

                        var d = db?.GetItem(s.itemId);
                        bool isPass = s.kind == ShopSlotKind.Passive;
                        bool isHeal = !isPass && d != null && d.consFamily == "heal";
                        bool isTactic = !isPass && d != null && d.consFamily == "tactic";
                        bool ranked = isPass && d != null && AxisPool.IsRanked(d.axis);
                        bool inLock = ranked && run.lockedAxes != null && run.lockedAxes.Contains(d.axis);
                        bool newSlot = ranked && !inLock && lockCount < AxisPool.LockSlots;
                        float rarity = d != null ? ((int)d.rarity + 1) / 4f : 0f;
                        float axisCnt = ranked ? AxisRules.Count(run, d.axis) / 10f : 0f;
                        float scoreFeat = isPass ? LearnedPriorityProvider.BuyScore(s.itemId) / 10f : (d != null ? d.tier / 4f : 0.25f);
                        float wants = isPass ? (BotHooks.WantsPassive(run, s.itemId) ? 1f : 0f) : 0f;
                        float kindNorm = isPass ? 0f : 0.25f;

                        float f14 = unshackled ? (effPrice / affDen) : 0f;
                        float f15 = unshackled ? (run.coins - effPrice >= 60 ? 1f : 0f) : 0f;
                        bool essHeal = unshackled && isHeal && healCount < wantHeals;
                        float f16 = (unshackled && !isPass && isTactic) ? 1f : 0f;
                        float f17 = (unshackled && !isPass) ? (healCount / 4f) : 0f;
                        float f18 = essHeal ? 1f : 0f;
                        float f19 = essHeal ? 4.0f : 0f;

                        int ci = actions.Count;
                        actions.Add(i);
                        candIds.Add(isPass ? UltraMacroPolicy.PassiveIndex(s.itemId)
                            : (attOn ? UltraMacroPolicy.ConsumableIndex(s.itemId) : 0));
                        cands.Add(new float[]
                        {
                            0.25f, rarity, -effPrice / 50f, ranked ? 1f : 0f, axisCnt,
                            inLock ? 1f : 0f, newSlot ? 1f : 0f, (isPass && !ranked) ? 1f : 0f, scoreFeat, 0f, wants,
                            kindNorm, isHeal ? 1f : 0f, rrNorm, f14, f15, f16, f17, f18, f19
                        });

                        float h = -100f;
                        if (essHeal) h = 50f;
                        else if (isPass && wants > 0.5f) h = LearnedPriorityProvider.BuyScore(s.itemId) - effPrice * 0.02f + 10f;
                        else if (!isPass && !isHeal && !isTactic && run.coins >= effPrice + 12) h = 1f + (d != null ? d.tier : 0);
                        if (h > bestHeuristic) { bestHeuristic = h; bestIdx = ci; }
                    }
                    else if (unshackled && s.kind == ShopSlotKind.Dice)
                    {
                        if (string.IsNullOrEmpty(s.itemId) || s.itemId == curDie || BotHooks.IsBanned(s.itemId))
                            continue;
                        if (actions.Count >= UltraGpuCapCands - 2) break;
                        var d = db?.GetItem(s.itemId);
                        bool ranked = d != null && AxisPool.IsRanked(d.axis);
                        bool inLock = ranked && run.lockedAxes != null && run.lockedAxes.Contains(d.axis);
                        float rarity = d != null ? ((int)d.rarity + 1) / 4f : 0f;
                        float axisCnt = ranked ? AxisRules.Count(run, d.axis) / 10f : 0f;
                        int dDelta = InventoryPower.DiePowerDelta(run, s.itemId);

                        int ci = actions.Count;
                        actions.Add(i);
                        candIds.Add(UltraMacroPolicy.DieTokenIndex(s.itemId));
                        cands.Add(new float[]
                        {
                            0.125f, rarity, -effPrice / 50f, ranked ? 1f : 0f, axisCnt,
                            inLock ? 1f : 0f, 0f, 0f, ClampU(dDelta / 3f, -2f, 2f), 0f, dDelta > 0 ? 1f : 0f,
                            0.50f, 0f, rrNorm, effPrice / affDen, run.coins - effPrice >= 60 ? 1f : 0f, 0f, 0f, 0f,
                            dDelta > 0 ? 3.8f : -1.2f
                        });
                        float h = dDelta > 0 ? (40f + dDelta) : -100f;
                        if (h > bestHeuristic) { bestHeuristic = h; bestIdx = ci; }
                    }
                    else if (unshackled && s.kind == ShopSlotKind.WeaponMaterial)
                    {
                        if (!canSpendMat) continue;
                        if (actions.Count >= UltraGpuCapCands - 2) break;
                        int need1 = (upgCost > 0 && upgCost != int.MaxValue) ? Math.Max(0, upgCost - run.weaponMaterials) : 0;
                        bool essMat = need1 > 0 && matBuys < 6;

                        int ci = actions.Count;
                        actions.Add(i);
                        candIds.Add(UltraMacroPolicy.TokShopMaterial);
                        cands.Add(new float[]
                        {
                            0.125f, 0.25f, -effPrice / 50f, 0f, 0f,
                            0f, 0f, 0f, Math.Min(2f, need1 / 5f), matBuys / 6f, essMat ? 1f : 0f,
                            0.75f, 0f, rrNorm, effPrice / affDen, run.coins - effPrice >= 60 ? 1f : 0f,
                            upgCost != int.MaxValue ? 1f : 0f, Math.Min(2f, run.weaponMaterials / 10f), 0f,
                            essMat ? 3.9f : -1.5f
                        });
                        float h = essMat ? 45f : -100f;
                        if (h > bestHeuristic) { bestHeuristic = h; bestIdx = ci; }
                    }
                }

                if (unshackledFull)
                {
                    int packPrice = NavItems.ProvisionPrice(run);
                    if (sm.ProvisionPacksLeft > 0 && run.provision < run.provisionCap && packPrice <= affordable
                        && actions.Count < UltraGpuCapCands - 2)
                    {
                        float floorEff = ProvisionRefillFloorEffective();
                        bool lowProv = (float)run.provision <= floorEff;
                        float provRatio = run.provisionCap > 0 ? (float)run.provision / (float)run.provisionCap : 1f;
                        int ci = actions.Count;
                        actions.Add(-3);
                        candIds.Add(UltraMacroPolicy.TokShopProvPack);
                        cands.Add(new float[]
                        {
                            0.125f, 0.50f, -packPrice / 50f, 0f, 0f,
                            0f, 0f, 0f, provRatio, floorEff / 15f, lowProv ? 1f : 0f,
                            0.875f, 0f, rrNorm, packPrice / affDen, run.coins - packPrice >= 60 ? 1f : 0f,
                            0f, 0f, 0f, lowProv ? 4.2f : -0.8f
                        });
                        float h = lowProv ? 55f : -100f;
                        if (h > bestHeuristic) { bestHeuristic = h; bestIdx = ci; }
                    }

                    if (MapSystem.FreeMove.FloorPlan.HasWanderer(run.Depth))
                    {
                        int lurePrice = MapSystem.FreeMove.FreeMapParams.ShopLurePrice;
                        int ownedLures = 0;
                        if (run.ownedConsumables != null)
                            foreach (var cid in run.ownedConsumables)
                                if (cid == ItemIds.Lure) ownedLures++;
                        int consCap = MetaProgression.MetaDebuffApplicator.GetConsumableCarryCap();
                        bool capOk = consCap <= 0 || run.ownedConsumables == null || run.ownedConsumables.Count < consCap;
                        if (ownedLures < 2 && run.coins >= lurePrice && capOk && !BotHooks.IsBanned(ItemIds.Lure)
                            && actions.Count < UltraGpuCapCands - 2)
                        {
                            int ci = actions.Count;
                            actions.Add(-4);
                            candIds.Add(UltraMacroPolicy.TokShopLure);
                            cands.Add(new float[]
                            {
                                0.125f, 0.25f, -lurePrice / 50f, 0f, 0f,
                                0f, 0f, 0f, ownedLures / 2f, 0f, 1f,
                                1.0f, 0f, rrNorm, lurePrice / affDen, run.coins - lurePrice >= 60 ? 1f : 0f,
                                0f, 0f, 0f, 1.4f
                            });
                            float h = 5f;
                            if (h > bestHeuristic) { bestHeuristic = h; bestIdx = ci; }
                        }
                    }

                    if (run.ownedPassiveItems != null && run.ownedPassiveItems.Count > 0)
                    {
                        int minGap = 0;
                        for (int k = 0; k < inv.slots.Count; k++)
                        {
                            var sl = inv.slots[k];
                            if (sl == null || sl.sold) continue;
                            int gap = sm.EffectiveSlotPrice(k, run) - affordable;
                            if (gap > 0 && (minGap == 0 || gap < minGap)) minGap = gap;
                        }

                        var seenSell = new HashSet<string>(StringComparer.Ordinal);
                        int sCnt = 0, sIdx0 = -1, sIdx1 = -1, sIdx2 = -1;
                        float sBs0 = float.PositiveInfinity, sBs1 = float.PositiveInfinity, sBs2 = float.PositiveInfinity;
                        for (int pIdx = 0; pIdx < run.ownedPassiveItems.Count; pIdx++)
                        {
                            string pid = run.ownedPassiveItems[pIdx];
                            if (string.IsNullOrEmpty(pid) || pid == run.equippedWeaponId || pid == run.equippedDiceId) continue;
                            var pit = db?.GetItem(pid);
                            if (pit == null || !pit.IsPassive) continue;
                            if (!seenSell.Add(pid)) continue;
                            if (!ItemIds.CanSell(pid) || ShopManager.SellsForNothing(pid)) continue;
                            float bs = LearnedPriorityProvider.BuyScore(pid);
                            if (bs < sBs0)
                            {
                                sIdx2 = sIdx1; sBs2 = sBs1;
                                sIdx1 = sIdx0; sBs1 = sBs0;
                                sIdx0 = pIdx;  sBs0 = bs;
                                if (sCnt < 3) sCnt++;
                            }
                            else if (bs < sBs1)
                            {
                                sIdx2 = sIdx1; sBs2 = sBs1;
                                sIdx1 = pIdx;  sBs1 = bs;
                                if (sCnt < 3) sCnt++;
                            }
                            else if (bs < sBs2)
                            {
                                sIdx2 = pIdx;  sBs2 = bs;
                                if (sCnt < 3) sCnt++;
                            }
                        }

                        for (int q = 0; q < sCnt; q++)
                        {
                            if (actions.Count >= UltraGpuCapCands - 2) break;
                            int pIdx = q == 0 ? sIdx0 : (q == 1 ? sIdx1 : sIdx2);
                            float bs = q == 0 ? sBs0 : (q == 1 ? sBs1 : sBs2);
                            string pid = run.ownedPassiveItems[pIdx];
                            var pit = db?.GetItem(pid);
                            ShopManager.SellRange(pid, out int smin, out int smax);
                            int sellPrice = (smin + smax) / 2;
                            bool ranked = pit != null && AxisPool.IsRanked(pit.axis);
                            bool inLock = ranked && run.lockedAxes != null && run.lockedAxes.Contains(pit.axis);
                            float gapF = minGap > 0 ? ClampU((float)sellPrice / (float)minGap, 0f, 2f) : 0f;

                            int ci = actions.Count;
                            actions.Add(100 + pIdx);
                            candIds.Add(UltraMacroPolicy.PassiveIndex(pid));
                            cands.Add(new float[]
                            {
                                -1.25f, -0.5f, sellPrice / 50f, gapF, inLock ? 1f : 0f,
                                0f, 0f, 0f, bs / 10f, 0f, 0f,
                                0f, 0f, rrNorm, 0f, 0f, 0f, 0f, 0f, -2.2f
                            });
                            float h = -100f;
                            if (h > bestHeuristic) { bestHeuristic = h; bestIdx = ci; }
                        }
                    }
                }

                if (unshackledTermExch && !terminalsLeaveDeck)
                {
                    var deck = run.terminalDeck;
                    int deckTotal = deck != null ? deck.Count : 0;
                    int deckAtk = 0, deckBlk = 0;
                    for (int k = 0; k < deckTotal; k++)
                    {
                        var kd = TerminalCards.Get(deck[k]);
                        if (kd == null) continue;
                        if (kd.kind == TerminalKind.Attack) deckAtk++;
                        else if (kd.kind == TerminalKind.Block) deckBlk++;
                    }
                    float shareNow = deckTotal > 0 ? (float)deckAtk / (float)deckTotal : 0f;
                    float blkShareNow = deckTotal > 0 ? (float)deckBlk / (float)deckTotal : 0f;
                    float atkAfter = (float)deckAtk / (float)(deckTotal + 1);
                    float blkAfter = (float)deckBlk / (float)(deckTotal + 1);
                    int extraCards = deckTotal > UltraTermThresholdFreeSize ? deckTotal - UltraTermThresholdFreeSize : 0;
                    float termThresh = UltraTermRejectBelow + (UltraTermThresholdPerCard * (float)extraCards);

                    int tCnt = gm.TerminalShop != null ? gm.TerminalShop.Count : 0;
                    float bestTermSc = float.NegativeInfinity;
                    float tSc0 = 0f, tSc1 = 0f, tSc2 = 0f;
                    for (int tsIdx = 0; tsIdx < tCnt && tsIdx < 3; tsIdx++)
                    {
                        var ts = gm.TerminalShop[tsIdx];
                        if (ts == null || ts.sold) continue;
                        var td = TerminalCards.Get(ts.id);
                        if (td == null) continue;
                        float sc = RewardBaseScore(td, run);
                        bool isAtk = td.kind == TerminalKind.Attack;
                        if (shareNow < RewardMinAttackShare && isAtk) sc = sc + RewardAttackNeedBonus;
                        if (!isAtk && atkAfter < RewardMinAttackShare) sc = sc - RewardDilutePenalty;
                        bool isBlk = td.kind == TerminalKind.Block;
                        if (blkShareNow < RewardMinBlockShare && isBlk) sc = sc + RewardAttackNeedBonus;
                        if (!isBlk && blkAfter < RewardMinBlockShare) sc = sc - RewardDilutePenalty;
                        int copies = 0;
                        for (int k = 0; k < deckTotal; k++) if (deck[k] == td.id) copies++;
                        sc = sc - (RewardDupPenalty * (float)copies);
                        if (tsIdx == 0) tSc0 = sc; else if (tsIdx == 1) tSc1 = sc; else tSc2 = sc;
                        if (run.coins - ts.price >= TerminalShopReserve && sc >= termThresh && sc > bestTermSc)
                            bestTermSc = sc;
                    }

                    for (int tsIdx = 0; tsIdx < tCnt && tsIdx < 3; tsIdx++)
                    {
                        var ts = gm.TerminalShop[tsIdx];
                        if (ts == null || ts.sold || ts.price > affordable) continue;
                        var td = TerminalCards.Get(ts.id);
                        if (td == null) continue;
                        if (actions.Count >= UltraGpuCapCands - 2) break;
                        float sc = tsIdx == 0 ? tSc0 : (tsIdx == 1 ? tSc1 : tSc2);
                        float rar = td.rare ? 1f : td.basic ? 0.25f : 0.5f;
                        bool hasAxis = td.axis != null;
                        bool rankedAx = hasAxis && AxisPool.IsRanked(td.axis);
                        bool inLock = rankedAx && run.lockedAxes != null && run.lockedAxes.Contains(td.axis);
                        float axCnt = hasAxis ? AxisRules.Count(run, td.axis) / 10f : 0f;
                        bool supBuy = (run.coins - ts.price >= TerminalShopReserve) && (sc >= termThresh);
                        float h = supBuy ? (25f + sc) : -100f;
                        float prior;
                        if (supBuy) prior = 0.125f * (sc - bestTermSc);
                        else
                        {
                            float dSc = sc - termThresh;
                            prior = ClampU(-1.5f + (0.25f * dSc), -3.0f, -0.5f);
                        }

                        int ci = actions.Count;
                        actions.Add(200 + tsIdx);
                        candIds.Add(UltraMacroPolicy.TerminalFullIndex(ts.id));
                        cands.Add(new float[]
                        {
                            0.25f, rar, -ts.price / 50f, hasAxis ? 1f : 0f, axCnt,
                            inLock ? 1f : 0f, td.kind == TerminalKind.Attack ? 1f : 0f, td.kind == TerminalKind.Block ? 1f : 0f, 1f / 15f, ClampU(sc / 5f, -2f, 2f), supBuy ? 1f : 0f,
                            0.125f, td.disposable ? 1f : 0f, rrNorm, ts.price / affDen, run.coins - ts.price >= 60 ? 1f : 0f,
                            run.coins - ts.price >= TerminalShopReserve ? 1f : 0f, shareNow, blkShareNow, prior
                        });
                        if (h > bestHeuristic) { bestHeuristic = h; bestIdx = ci; }
                    }

                    int remPrice = gm.TerminalRemovePrice;
                    if (!termRemoved && deckTotal > TerminalCards.MinDeckSize && remPrice <= affordable)
                    {
                        int pruneTargetIdx = PruneTarget(run);
                        bool ownsReceipt = run.OwnsPassive(ItemIds.MacroReceipt);
                        var seenRem = new HashSet<string>(StringComparer.Ordinal);
                        int rCnt = 0;
                        int rIdx0 = -1, rIdx1 = -1, rIdx2 = -1, rIdx3 = -1, rIdx4 = -1, rIdx5 = -1;
                        float rKey0 = float.PositiveInfinity, rKey1 = float.PositiveInfinity, rKey2 = float.PositiveInfinity,
                              rKey3 = float.PositiveInfinity, rKey4 = float.PositiveInfinity, rKey5 = float.PositiveInfinity;
                        float rBs0 = 0f, rBs1 = 0f, rBs2 = 0f, rBs3 = 0f, rBs4 = 0f, rBs5 = 0f;

                        for (int k = 0; k < deckTotal; k++)
                        {
                            string cidStr = deck[k];
                            if (!GameManager.CanRemoveTerminalAt(run, k) || !seenRem.Add(cidStr)) continue;
                            var d = TerminalCards.Get(cidStr);
                            if (d == null) continue;
                            float baseSc = RewardBaseScore(d, run);
                            float rKey = (k == pruneTargetIdx) ? -1000f : (d.basic ? (baseSc - 10f) : baseSc);
                            if (rKey < rKey0)
                            {
                                rIdx5 = rIdx4; rKey5 = rKey4; rBs5 = rBs4;
                                rIdx4 = rIdx3; rKey4 = rKey3; rBs4 = rBs3;
                                rIdx3 = rIdx2; rKey3 = rKey2; rBs3 = rBs2;
                                rIdx2 = rIdx1; rKey2 = rKey1; rBs2 = rBs1;
                                rIdx1 = rIdx0; rKey1 = rKey0; rBs1 = rBs0;
                                rIdx0 = k;     rKey0 = rKey;  rBs0 = baseSc;
                                if (rCnt < 6) rCnt++;
                            }
                            else if (rKey < rKey1)
                            {
                                rIdx5 = rIdx4; rKey5 = rKey4; rBs5 = rBs4;
                                rIdx4 = rIdx3; rKey4 = rKey3; rBs4 = rBs3;
                                rIdx3 = rIdx2; rKey3 = rKey2; rBs3 = rBs2;
                                rIdx2 = rIdx1; rKey2 = rKey1; rBs2 = rBs1;
                                rIdx1 = k;     rKey1 = rKey;  rBs1 = baseSc;
                                if (rCnt < 6) rCnt++;
                            }
                            else if (rKey < rKey2)
                            {
                                rIdx5 = rIdx4; rKey5 = rKey4; rBs5 = rBs4;
                                rIdx4 = rIdx3; rKey4 = rKey3; rBs4 = rBs3;
                                rIdx3 = rIdx2; rKey3 = rKey2; rBs3 = rBs2;
                                rIdx2 = k;     rKey2 = rKey;  rBs2 = baseSc;
                                if (rCnt < 6) rCnt++;
                            }
                            else if (rKey < rKey3)
                            {
                                rIdx5 = rIdx4; rKey5 = rKey4; rBs5 = rBs4;
                                rIdx4 = rIdx3; rKey4 = rKey3; rBs4 = rBs3;
                                rIdx3 = k;     rKey3 = rKey;  rBs3 = baseSc;
                                if (rCnt < 6) rCnt++;
                            }
                            else if (rKey < rKey4)
                            {
                                rIdx5 = rIdx4; rKey5 = rKey4; rBs5 = rBs4;
                                rIdx4 = k;     rKey4 = rKey;  rBs4 = baseSc;
                                if (rCnt < 6) rCnt++;
                            }
                            else if (rKey < rKey5)
                            {
                                rIdx5 = k;     rKey5 = rKey;  rBs5 = baseSc;
                                if (rCnt < 6) rCnt++;
                            }
                        }

                        float deckF = Math.Min(2f, deckTotal / 15f);
                        for (int q = 0; q < rCnt; q++)
                        {
                            if (actions.Count >= UltraGpuCapCands - 2) break;
                            int dIdx = q == 0 ? rIdx0 : q == 1 ? rIdx1 : q == 2 ? rIdx2 : q == 3 ? rIdx3 : q == 4 ? rIdx4 : rIdx5;
                            float baseSc = q == 0 ? rBs0 : q == 1 ? rBs1 : q == 2 ? rBs2 : q == 3 ? rBs3 : q == 4 ? rBs4 : rBs5;
                            string cidStr = deck[dIdx];
                            var d = TerminalCards.Get(cidStr);
                            float rar = d.rare ? 1f : d.basic ? 0.25f : 0.5f;
                            int copies = 0;
                            for (int m = 0; m < deckTotal; m++) if (deck[m] == cidStr) copies++;
                            bool isPrune = dIdx == pruneTargetIdx;
                            bool supPrune = isPrune && (run.coins - remPrice >= TerminalShopReserve);
                            float h = supPrune ? 22f : -100f;
                            float prior = supPrune ? 1.0f : ClampU(-0.5f - (0.15f * baseSc), -4f, -0.15f);

                            int ci = actions.Count;
                            actions.Add(300 + dIdx);
                            candIds.Add(UltraMacroPolicy.TerminalFullIndex(cidStr));
                            cands.Add(new float[]
                            {
                                -0.75f, rar, -remPrice / 50f, d.basic ? 1f : 0f, Math.Min(2f, copies / 4f),
                                deckF, d.kind == TerminalKind.Attack ? 1f : 0f, d.kind == TerminalKind.Block ? 1f : 0f, -1f / 15f, ClampU(baseSc / 5f, -2f, 2f), isPrune ? 1f : 0f,
                                ownsReceipt ? 1f : 0f, shareNow, rrNorm, remPrice / affDen, run.coins - remPrice >= 60 ? 1f : 0f,
                                run.coins - remPrice >= TerminalShopReserve ? 1f : 0f, blkShareNow, d.axis == ItemSystem.PassiveSkills.AxisRules.Charge ? 1f : 0f, prior
                            });
                            if (h > bestHeuristic) { bestHeuristic = h; bestIdx = ci; }
                        }
                    }
                }

                int rrPrice = sm.RerollPrice;
                string focusAxis = AxisRerollFocus(run, sm.AxisRerollPrice);
                int effRrPrice = focusAxis != null ? sm.AxisRerollPrice : rrPrice;
                bool letterFree = !inv.freeRerollUsed && run.OwnsPassive(ItemIds.MacroLetter);
                bool abacusGain = run.OwnsPassive(ItemIds.MacroAbacus) && run.abacusStacks < ItemSystem.PassiveSkills.Effects.MacroAbacus.MaxStacks;
                if (inv.rerollCount < 5 && effRrPrice <= run.coins && (ShopManager.RerollHardCap < 0 || inv.rerollCount < ShopManager.RerollHardCap))
                {
                    int ci = actions.Count;
                    actions.Add(-1);
                    candIds.Add(attOn ? (focusAxis != null ? UltraMacroPolicy.TokShopAxisReroll : UltraMacroPolicy.TokShopReroll) : 0);
                    float coinDen = run.coins > 1 ? (float)run.coins : 1f;
                    cands.Add(new float[]
                    {
                        0.5f, 0f, -effRrPrice / 50f, 0f, 0f,
                        0f, 0f, 0f, 0f, 0f, 0f,
                        0f, 0f, rrNorm,
                        unshackled ? (effRrPrice / coinDen) : 0f,
                        unshackled ? (run.coins - effRrPrice >= 60 ? 1f : 0f) : 0f,
                        (unshackled && focusAxis != null) ? 1f : 0f,
                        (unshackledFull && letterFree) ? 1f : 0f,
                        (unshackledFull && abacusGain) ? 1f : 0f,
                        0f
                    });
                    if (bestIdx < 0 && inv.rerollCount < 3 && run.coins >= effRrPrice + 15)
                    { bestHeuristic = 0.5f; bestIdx = ci; }
                }

                int exitIdx = actions.Count;
                actions.Add(-2);
                candIds.Add(attOn ? UltraMacroPolicy.TokShopExit : 0);
                cands.Add(new float[]
                {
                    1.0f, 0f, 0f, 0f, 0f,
                    0f, 0f, 0f, 0f, 0f, 0f,
                    0f, 0f, rrNorm,
                    0f, unshackled ? (run.coins >= 60 ? 1f : 0f) : 0f, 0f, 0f, 0f, 0f
                });
                if (bestIdx < 0 || bestHeuristic < 0f) bestIdx = exitIdx;

                int pick = chooseFn(state, owned, candIds, cands, bestIdx);
                if (pick < 0 || pick >= actions.Count) break;
                int act = actions[pick];
                if (advice != null) { advice(act); return; }      // 助言: 決めた手を渡すだけ (-2 出る・-1 振り直す・-3 物資の包・-4 囮罠・300+k 山札の k を抜く・200+k カードの棚 k・100+k 所持 k を売る・ほかは棚 k を買う)
                if (act == -2) break;
                if (act == -1)
                {
                    int before = run.coins;
                    bool rOk = unshackledTermExch ? gm.ShopReroll(focusAxis) : sm.TryReroll(run, focusAxis);
                    if (!rOk) break;
                    if (_cur != null) { _cur.shopRerolls++; _cur.shopRerollCoins += before - run.coins; }
                    matBuys = 0;
                    if (!unshackled) BuyEssentials();
                }
                else if (act == -3)
                {
                    if (!sm.TryBuyProvisionPack(run)) break;
                }
                else if (act == -4)
                {
                    if (!sm.TryBuyLure(run)) break;
                }
                else if (act >= 300)
                {
                    if (!gm.ShopRemoveTerminal(act - 300)) break;
                    termRemoved = true;
                }
                else if (act >= 200)
                {
                    if (!gm.ShopBuyTerminal(act - 200)) break;
                }
                else if (act >= 100)
                {
                    if (!BotSelling.TrySellFromBot(run, act - 100)) break;
                }
                else
                {
                    bool wasMat = inv.slots[act] != null && inv.slots[act].kind == ShopSlotKind.WeaponMaterial;
                    if (!buy(act)) break;
                    if (wasMat) matBuys++;
                }
            }
            }
            finally
            {
                if (trackShopSession) UltraSkillSampler.EndShop();
            }
        }

        /// <summary>Ultra: 休憩地点の完全自由化判断 (PortRest = 4)。</summary>
        /// <param name="adviceOnly">null でなければ、 決めた手 (0 休む・1 多めに休む・2 武器を鍛える・100+k 端子 k を強化・200+k 端子 k を抜く) を渡すだけで実行しない (人が遊ぶ時の助言)。</param>
        internal void ExecuteUltraRest(GameManager gm, Func<float[], List<int>, List<int>, List<float[]>, int, int> chooseFn, Action<int> adviceOnly = null)
        {
            var run = gm?.Run;
            if (run == null) return;
            var db = ItemDatabase.Instance;
            float mhp = run.playerMaxHP > 1 ? (float)run.playerMaxHP : 1f;
            float hpR = run.playerMaxHP > 0 ? (float)run.playerHP / run.playerMaxHP : 1f;
            int cost = GameManager.WeaponUpgradeCost(run);
            bool greedy = !_curCombatAverse && _curBossNear;
            bool canUp = cost != int.MaxValue && run.weaponMaterials >= cost;
            bool rich = canUp && run.weaponMaterials >= (long)cost * 2L;
            bool t4 = canUp && !string.IsNullOrEmpty(run.equippedWeaponId)
                && db?.GetItem(run.equippedWeaponId)?.tier == 3 && run.weaponPlus > 0;
            bool up = (t4 && hpR > 0.25f) || (rich && hpR > 0.30f)
                || (!(greedy && hpR < 0.8f) && !(hpR <= 0.40f) && canUp);
            bool hpEnough = hpR > 0.40f && !(greedy && hpR < 0.8f);

            int termUpCost = GameManager.TerminalUpgradeCost(run);
            int upTermAt = -1;
            if (!terminalsLeaveDeck && run.terminalDeck != null && run.weaponMaterials >= termUpCost)
            {
                float bestSc = float.NegativeInfinity;
                for (int k = 0; k < run.terminalDeck.Count; k++)
                {
                    if (!TerminalCards.CanUpgrade(run.terminalDeck[k])) continue;
                    float sc = RewardBaseScore(TerminalCards.Get(run.terminalDeck[k]), run);
                    if (sc > bestSc) { bestSc = sc; upTermAt = k; }
                }
            }
            int pruneAt = !terminalsLeaveDeck ? PruneTarget(run) : -1;
            var sim = gm.FreeMap;
            bool hasMap = sim != null;
            bool hunted = hasMap && sim.FoeAlive && sim.FoeMode == MapSystem.FreeMove.FoeMode.Chase;
            bool hasProv = run.provision >= MapSystem.FreeMove.FreeMapParams.RestMoreProvision;
            bool inStorm = hasMap && sim.StormMode && sim.InStorm(sim.Me);
            int stormDmg = inStorm ? MapSystem.FreeMove.FreeMapParams.StormHpAt(sim.Floor) * MapSystem.FreeMove.FreeMapParams.RestMoreTurns : 0;

            float bonus = run.nextRestHealBonusPct > 0 ? run.nextRestHealBonusPct / 100f : 0f;
            float baseRatio = gm.ActiveModifier != null ? gm.ActiveModifier.restHealMultiplier : 0.3f;
            float healMul = MetaProgression.MetaDebuffApplicator.GetHealMultiplier();
            float metaRestMul = 1f + MetaProgression.MetaBuffApplicator.GetRestHealPct() / 100f;
            int healAmt = UnityEngine.Mathf.CeilToInt(run.playerMaxHP * (baseRatio + bonus) * healMul * metaRestMul);
            int gain0 = Math.Min(run.playerMaxHP - run.playerHP, Math.Max(0, healAmt));
            int healMoreAmt = UnityEngine.Mathf.CeilToInt(run.playerMaxHP * (MapSystem.FreeMove.FreeMapParams.RestMoreRatio + bonus) * healMul);
            int gain1 = Math.Min(run.playerMaxHP - run.playerHP, Math.Max(0, healMoreAmt));
            int hpAfterNormal = Math.Min(run.playerMaxHP, run.playerHP + Math.Max(0, healAmt));
            int hpAfterMore = Math.Min(run.playerMaxHP, run.playerHP + Math.Max(0, healMoreAmt));
            bool stormLethalMore = inStorm && stormDmg > 0 && hpAfterMore <= stormDmg;
            bool stormBlocksMore = inStorm && stormDmg > 0 && (hpAfterMore <= stormDmg || hpAfterMore - stormDmg <= hpAfterNormal);

            int botAct;
            if (!canUp && hpEnough && upTermAt >= 0) botAct = 100 + upTermAt;
            else if (up) botAct = canUp ? 2 : 0;
            else if (hpR >= 0.95f && pruneAt >= 0 && GameManager.CanRemoveTerminalAt(run, pruneAt)) botAct = 200 + pruneAt;
            else if (hpR < 0.6f && hasMap && !hunted && hasProv && !stormBlocksMore) botAct = 1;
            else botAct = 0;

            var acts = new List<int>(UltraGpuCapCands);
            var candIds = new List<int>(UltraGpuCapCands);
            var cands = new List<float[]>(UltraGpuCapCands);
            int botIdx = -1;

            void AddRestCand(int act, int cid, float kindF, float f2, float f3, float f4, float f5, float f6, float f7, float f8, float f9)
            {
                bool isBot = act == botAct;
                if (isBot) botIdx = acts.Count;
                acts.Add(act);
                candIds.Add(cid);
                cands.Add(new float[]
                {
                    -1.25f, kindF, f2, f3, f4, f5, f6, f7, f8, f9,
                    isBot ? 1f : 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f,
                    isBot ? 1.5f : 0f
                });
            }

            // 0: RestHeal
            AddRestCand(0, UltraMacroPolicy.TokRestHeal, 0.1f, gain0 / mhp, (run.playerHP + gain0) / mhp,
                greedy ? 1f : 0f, hunted ? 1f : 0f, 0f, 0f, gain0 / 50f, hpR);

            // 1: RestHealMore (Batch B: 物資 >= 1 かつ嵐待機で致死にならない時のみ候補に含め、正味回復量を渡す)
            if (hasMap && !hunted && hasProv && !stormLethalMore)
            {
                int netGain1 = gain1 - stormDmg;
                AddRestCand(1, UltraMacroPolicy.TokRestHealMore, 0.2f, netGain1 / mhp, (run.playerHP + netGain1) / mhp,
                    greedy ? 1f : 0f, 1f, 0f, 0f, netGain1 / 50f, hpR);
            }

            // 2: RestUpgrade (最大 2 段鍛造プレビュー)
            if (canUp)
            {
                string curW = run.equippedWeaponId;
                int curPlus = run.weaponPlus, curMat = run.weaponMaterials, steps = 0, spent = 0;
                for (int k = 0; k < 2; k++)
                {
                    if (string.IsNullOrEmpty(curW)) break;
                    var wd = db?.GetItem(curW);
                    int tier = wd != null ? wd.tier : 0;
                    string nextW = GameManager.NextTierWeaponId(curW);
                    bool prog = WeaponProgression.IsProgressionWeapon(curW);
                    int stage = tier <= 0 ? 0 : prog ? ((tier - 2) * 2 + (curPlus > 0 ? 1 : 0) + run.limitBreakStage) : (tier - 1);
                    if (stage < 0) stage = 0;
                    if (stage >= 5) break;
                    int wc = stage == 0 ? 2 : stage == 1 ? 2 : stage == 2 ? 3 : stage == 3 ? 4 : 5;
                    if (prog ? (curPlus > 0 && string.IsNullOrEmpty(nextW)) : string.IsNullOrEmpty(nextW)) break;
                    if (curMat < wc) break;
                    if (prog)
                    {
                        if (curPlus == 0) curPlus = 1;
                        else { curW = nextW; curPlus = 0; }
                    }
                    else curW = nextW;
                    curMat -= wc; spent += wc; steps++;
                }
                int afterTier = !string.IsNullOrEmpty(curW) && db?.GetItem(curW) != null ? db.GetItem(curW).tier : 0;
                AddRestCand(2, UltraMacroPolicy.WeaponTokenIndex(curW, curPlus), 0.4f,
                    -spent / 10f, steps / 2f, afterTier / 4f, afterTier >= 4 ? 1f : 0f, greedy ? 1f : 0f, hpR, steps * 0.5f, 0f);
            }

            // 3: RestUpgradeTerminal (重複カードを除き最大 10 種)
            if (!terminalsLeaveDeck && run.terminalDeck != null && run.weaponMaterials >= termUpCost)
            {
                var seenUp = new HashSet<string>(StringComparer.Ordinal);
                int addedUp = 0;
                for (int k = 0; k < run.terminalDeck.Count && addedUp < 10 && acts.Count < UltraGpuCapCands; k++)
                {
                    string cidStr = run.terminalDeck[k];
                    if (!TerminalCards.CanUpgrade(cidStr) || !seenUp.Add(cidStr)) continue;
                    var d = TerminalCards.Get(cidStr);
                    float rar = d == null ? 0f : d.rare ? 1f : d.basic ? 0.25f : 0.5f;
                    bool hasAxis = d != null && d.axis != null;
                    float axCnt = hasAxis ? AxisRules.Count(run, d.axis) / 10f : 0f;
                    float sc = d != null ? ClampU(RewardBaseScore(d, run) / 5f, -2f, 2f) : 0f;
                    string upId = TerminalIds.Upgraded(cidStr);
                    AddRestCand(100 + k, UltraMacroPolicy.TerminalFullIndex(upId), 0.6f,
                        -termUpCost / 10f, rar, hasAxis ? 1f : 0f, axCnt,
                        d != null && d.kind == TerminalKind.Attack ? 1f : 0f,
                        d != null && d.kind == TerminalKind.Block ? 1f : 0f,
                        sc, hpR);
                    addedUp++;
                }
            }

            // 4: RestRemoveTerminal (重複カードを除き最大 10 種)
            if (!terminalsLeaveDeck && run.terminalDeck != null && run.terminalDeck.Count > TerminalCards.MinDeckSize)
            {
                var seenRem = new HashSet<string>(StringComparer.Ordinal);
                int addedRem = 0;
                int deckN = run.terminalDeck.Count;
                for (int k = 0; k < deckN && addedRem < 10 && acts.Count < UltraGpuCapCands; k++)
                {
                    string cidStr = run.terminalDeck[k];
                    if (!GameManager.CanRemoveTerminalAt(run, k) || !seenRem.Add(cidStr)) continue;
                    var d = TerminalCards.Get(cidStr);
                    int copies = 0;
                    for (int q = 0; q < deckN; q++) if (run.terminalDeck[q] == cidStr) copies++;
                    AddRestCand(200 + k, UltraMacroPolicy.TerminalFullIndex(cidStr), 0.8f,
                        0f, d != null && d.basic ? 1f : 0f, Math.Min(2f, copies / 4f), Math.Min(2f, deckN / 15f),
                        d != null && d.kind == TerminalKind.Attack ? 1f : 0f,
                        d != null && d.kind == TerminalKind.Block ? 1f : 0f,
                        d != null && d.axis == ItemSystem.PassiveSkills.AxisRules.Charge ? 1f : 0f, hpR);
                    addedRem++;
                }
            }

            if (botIdx < 0) botIdx = 0;
            int chosenAct = botAct;
            if (acts.Count >= 2)
            {
                var state = BuildUltraState(run);
                var owned = UltraMacroPolicy.BuildOwnedIds(run, true);
                int pick = chooseFn(state, owned, candIds, cands, botIdx);
                if (pick >= 0 && pick < acts.Count) chosenAct = acts[pick];
            }

            if (adviceOnly != null) { adviceOnly(chosenAct); return; }
            if (chosenAct == 1) gm.RestHealMore();
            else if (chosenAct == 2) gm.RestUpgrade();
            else if (chosenAct >= 100 && chosenAct < 200) { if (!gm.RestUpgradeTerminal(chosenAct - 100)) gm.RestHeal(); }
            else if (chosenAct >= 200 && chosenAct < 300) { if (!gm.RestRemoveTerminal(chosenAct - 200)) gm.RestHeal(); }
            else gm.RestHeal();
        }

        private const int UltraGpuCapCands = 32;

        /// <summary>Ultra: 〈門〉3 工程の完全自由化判断 (PortGate = 5)。</summary>
        /// <param name="advice">null でなければ、 工程 adviceStep (1 血・2 秘宝・3 転送) で決めた値 (血と転送は 1 = 捧げる / 0 = 拒む・秘宝は所持の添字 / -1 = 拒む) を渡すだけで、
        /// どの工程も実行しない (人が遊ぶ時の助言)。</param>
        internal void ExecuteUltraGate(GameManager gm, Func<float[], List<int>, List<int>, List<float[]>, int, int> chooseFn, int adviceStep = 0, Action<int> advice = null)
        {
            var run = gm?.Run;
            if (run == null) return;
            void Blood(bool v) { if (advice == null) gm.OfferGateBlood(v); else if (adviceStep == 1) advice(v ? 1 : 0); }
            void Relic(int k) { if (advice == null) gm.OfferGateRelicAt(k); else if (adviceStep == 2) advice(k); }
            void Transfer(bool v) { if (advice == null) gm.OfferGateTransfer(v); else if (adviceStep == 3) advice(v ? 1 : 0); }
            var db = ItemDatabase.Instance;

            // 工程 ①: 血の代償
            int demand = GateBoons.CalcBloodDemand(run.playerMaxHP);
            if (gateBotPaysBlood && !run.lastStandActive && run.playerMaxHP - demand >= 1)
            {
                bool botBlood = GateBoons.BotDecideBlood(run);
                int atkAdd = GateBoons.CalcBloodAtkBonus(demand);
                int afterMax = run.playerMaxHP - demand;
                int afterHp = run.playerHP < afterMax ? run.playerHP : afterMax;
                var candIds = new List<int>(2) { UltraMacroPolicy.TokGatePayBlood, UltraMacroPolicy.TokGateRefuseBlood };
                var cands = new List<float[]>(2)
                {
                    new float[] { -1.50f, 0.25f, -demand / 100f, atkAdd / 10f, afterHp / 100f, afterMax / 100f, 0f, 0f, 0f, 0f, botBlood ? 1f : 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, botBlood ? 1.5f : 0f },
                    new float[] { -1.50f, 0.25f, 0f, 0f, run.playerHP / 100f, run.playerMaxHP / 100f, 1f, 0f, 0f, 0f, !botBlood ? 1f : 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, !botBlood ? 1.5f : 0f },
                };
                var state = BuildUltraState(run);
                var owned = UltraMacroPolicy.BuildOwnedIds(run, true);
                int pick = chooseFn(state, owned, candIds, cands, botBlood ? 0 : 1);
                Blood(pick == 0);
            }
            else Blood(false);

            // 工程 ②: 秘宝の炉心 (全所持秘宝 + 拒否を候補に並べる)
            if (gateBotPaysRelics && !run.lastStandActive && run.ownedPassiveItems != null)
            {
                int botRelic = GateBoons.BotDecideRelicIndex(run);
                var axCnts = new int[GateBoons.KindCount];
                GateBoons.CountAxesForBot(run, axCnts, out bool ownsSword);
                int flawPen = GateBoons.BotIgnitionFlawPenalty(
                    axCnts[GateBoons.KindCrit], axCnts[GateBoons.KindBleed], axCnts[GateBoons.KindPoison],
                    axCnts[GateBoons.KindShield], axCnts[GateBoons.KindRole]);

                var elig = new List<int>(UltraGpuCapCands);
                for (int k = 0; k < run.ownedPassiveItems.Count; k++)
                {
                    string id = run.ownedPassiveItems[k];
                    if (string.IsNullOrEmpty(id) || id == run.equippedWeaponId || !ItemIds.CanOfferAtGate(id)) continue;
                    var it = db?.GetItem(id);
                    if (it == null || it.category == ItemCategory.Consumable) continue;
                    elig.Add(k);
                }

                if (elig.Count > 0)
                {
                    int maxR = UltraGpuCapCands - 1;
                    if (elig.Count > maxR)
                    {
                        bool hasBot = false;
                        for (int q = 0; q < maxR; q++) if (elig[q] == botRelic) { hasBot = true; break; }
                        if (!hasBot && botRelic >= 0 && elig.Contains(botRelic)) elig[maxR - 1] = botRelic;
                        elig.RemoveRange(maxR, elig.Count - maxR);
                    }

                    var candIds = new List<int>(elig.Count + 1);
                    var cands = new List<float[]>(elig.Count + 1);
                    int botCi = -1;
                    for (int ci = 0; ci < elig.Count; ci++)
                    {
                        int rIdx = elig[ci];
                        string id = run.ownedPassiveItems[rIdx];
                        GateBoons.ResolveItem(id, out int rk, out int rt);
                        bool dead = GateBoons.IsDeadInVesca(id);
                        bool luckyNoSword = (id == GateBoons.LuckyCoinId && !ownsSword);
                        int before = (rk >= GateBoons.KindCrit && rk <= GateBoons.KindGold) ? axCnts[rk] : 0;
                        int sc = GateBoons.BotScoreRelicCandidate(rk, rt, dead, luckyNoSword, before);
                        float bs = LearnedPriorityProvider.BuyScore(id) / 10f;
                        int pTok = UltraMacroPolicy.PassiveIndex(id);
                        if (pTok <= 0) pTok = UltraMacroPolicy.WeaponTokenIndex(id, 0);
                        bool isBot = rIdx == botRelic;
                        if (isBot) botCi = ci;
                        candIds.Add(pTok);
                        cands.Add(new float[]
                        {
                            -1.50f, 0.50f, (rt + 1) / 4f, rk / 10f, before / 10f,
                            dead ? 1f : 0f, luckyNoSword ? 1f : 0f, bs, ClampU(sc / 40f, -2f, 2f), 0f,
                            isBot ? 1f : 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f,
                            isBot ? 1.5f : 0f
                        });
                    }
                    bool botRefuse = botRelic < 0;
                    if (botRefuse || botCi < 0) botCi = elig.Count;
                    candIds.Add(UltraMacroPolicy.TokGateRefuseRelic);
                    cands.Add(new float[]
                    {
                        -1.50f, 0.50f, 0f, 0f, 0f,
                        0f, 1f, 0f, ClampU(-flawPen / 40f, -2f, 2f), 0f,
                        botRefuse ? 1f : 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f,
                        botRefuse ? 1.5f : 0f
                    });

                    var state = BuildUltraState(run);
                    var owned = UltraMacroPolicy.BuildOwnedIds(run, true);
                    int pick = chooseFn(state, owned, candIds, cands, botCi);
                    Relic(pick >= 0 && pick < elig.Count ? elig[pick] : -1);
                }
                else Relic(-1);
            }
            else Relic(-1);

            // 工程 ③: 黄金の転送
            if (gateBotPaysTransfer && !run.lastStandActive && run.coins >= GateBoons.TransferMinGold)
            {
                var axCnts = new int[GateBoons.KindCount];
                GateBoons.CountAxesForBot(run, axCnts, out bool ownsSword);
                bool botTrans = GateBoons.BotShouldPayTransfer(run.coins, 0, ownsSword);
                int sh = GateBoons.CalcTransferShield(run.coins);
                int ch = GateBoons.CalcTransferCharge(run.coins);
                var candIds = new List<int>(2) { UltraMacroPolicy.TokGatePayTransfer, UltraMacroPolicy.TokGateRefuseTransfer };
                var cands = new List<float[]>(2)
                {
                    new float[] { -1.50f, 0.75f, -run.coins / 100f, sh / 30f, ch / 15f, ownsSword ? 1f : 0f, 0f, 0f, 0f, 0f, botTrans ? 1f : 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, botTrans ? 1.5f : 0f },
                    new float[] { -1.50f, 0.75f, run.coins / 100f, 0f, 0f, ownsSword ? 1f : 0f, 1f, 0f, 0f, 0f, !botTrans ? 1f : 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, !botTrans ? 1.5f : 0f },
                };
                var state = BuildUltraState(run);
                var owned = UltraMacroPolicy.BuildOwnedIds(run, true);
                int pick = chooseFn(state, owned, candIds, cands, botTrans ? 0 : 1);
                Transfer(pick == 0);
            }
            else Transfer(false);
        }

        /// <summary>Ultra: イベント選択。</summary>
        private int UltraChooseEvent(EventDefinition def, RunState run, int botBest)
            => ExecuteUltraEvent(def, run, botBest, UltraMacroPolicy.Choose);

        internal int ExecuteUltraEvent(EventDefinition def, RunState run, int botBest,
            Func<float[], List<int>, List<int>, List<float[]>, int, int> chooseFn)
        {
            if (def?.choices == null || def.choices.Count < 2 || run == null) return botBest;
            var choiceIdx = new List<int>(def.choices.Count);
            var candIds = new List<int>(def.choices.Count);
            var cands = new List<float[]>(def.choices.Count);
            int botCi = -1;
            float mhp = Math.Max(1, run.playerMaxHP);

            for (int i = 0; i < def.choices.Count; i++)
            {
                var ch = def.choices[i];
                if (ch == null || !EventEncounter.IsChoiceSelectable(def, i, run)) continue;
                if (!aimEnd2 && EventChoiceScorer.GrantsRapier(ch)) continue;

                float hpD = 0f, goldD = 0f, provD = 0f, maxHpD = 0f;
                bool hasPass = false, hasCons = false, hasCombat = false, hasElite = false;
                bool hasDebuff = false, hasProb = false, hasBuff = false;
                int specPassId = 0;

                if (ch.effects != null)
                {
                    foreach (var e in ch.effects)
                    {
                        if (e == null) continue;
                        switch (e.type)
                        {
                            case EventEffectType.HpDelta: hpD += e.amount / mhp; break;
                            case EventEffectType.HpFullHeal: hpD += (mhp - run.playerHP) / mhp; break;
                            case EventEffectType.HpHalve: hpD -= (run.playerHP * 0.5f) / mhp; break;
                            case EventEffectType.HpSetTo: hpD += (e.amount - run.playerHP) / mhp; break;
                            case EventEffectType.MaxHpDelta: maxHpD += e.amount; break;
                            case EventEffectType.GoldDelta: goldD += e.amount / 50f; break;
                            case EventEffectType.HungerDelta:
                            case EventEffectType.ProvisionDelta: provD += e.amount / 5f; break;
                            case EventEffectType.MaterialDelta:
                            case EventEffectType.GainConsumableItem: hasCons = true; break;
                            case EventEffectType.GainPassiveItem:
                            case EventEffectType.GainSpecificItem:
                            case EventEffectType.OfferPassives:
                            case EventEffectType.TradePassive:
                                hasPass = true;
                                if (specPassId == 0 && !string.IsNullOrEmpty(e.param))
                                    specPassId = UltraMacroPolicy.PassiveIndex(e.param);
                                break;
                            case EventEffectType.EnterCombat: hasCombat = true; break;
                            case EventEffectType.EnterEliteCombat: hasCombat = true; hasElite = true; break;
                            case EventEffectType.TimedDebuff:
                            case EventEffectType.PermanentDebuff:
                            case EventEffectType.DiscardPassiveItem:
                            case EventEffectType.DiscardFlag:
                            case EventEffectType.ArmorDurabilityLoss: hasDebuff = true; break;
                            case EventEffectType.Probability:
                            case EventEffectType.DieRoll: hasProb = true; break;
                            case EventEffectType.TimedBuff:
                            case EventEffectType.NextShopDiscount:
                            case EventEffectType.NextRestBonus:
                            case EventEffectType.ForgeWeapon:
                            case EventEffectType.Shortcut:
                            case EventEffectType.RevealMap:
                            case EventEffectType.RevealEncounters:
                            case EventEffectType.RevealSupplies:
                            case EventEffectType.OfferDieSwap: hasBuff = true; break;
                        }
                    }
                }

                int stormDmg = EventChoiceScorer.StormWaitDamage(ch.TurnCost);
                if (stormDmg > 0) hpD -= stormDmg / mhp;

                float sc = Math.Max(-2f, Math.Min(2f, EventChoiceScorer.Score(ch, run) / 50f));
                float lethal = EventChoiceScorer.EndangersLife(ch, run) ? 1f : 0f;
                float isBot = i == botBest ? 1f : 0f;
                float flagP = ScoreFlagChoice(ch, run) > 0 ? 1f : 0f;
                float caught = EventEncounter.WouldBeCaught(ch.TurnCost) ? 1f : 0f;

                if (i == botBest) botCi = choiceIdx.Count;
                choiceIdx.Add(i);
                candIds.Add(specPassId);
                cands.Add(new float[]
                {
                    -0.5f, Math.Max(-1f, Math.Min(1f, hpD)), Math.Max(-2f, Math.Min(2f, goldD)), Math.Max(-1f, Math.Min(1f, provD)),
                    hasPass ? 1f : 0f, hasCons ? 1f : 0f, hasElite ? 1f : (hasCombat ? 0.5f : 0f), hasDebuff ? 1f : 0f,
                    sc, lethal, isBot, Math.Min(2f, ch.TurnCost / 3f), flagP, hasProb ? 1f : 0f,
                    0f, 1f, 0f, hasBuff ? 1f : 0f, maxHpD > 0 ? 1f : (maxHpD < 0 ? -1f : 0f), caught
                });
            }

            if (choiceIdx.Count < 2) return botBest;
            if (botCi < 0) botCi = 0;

            var state = BuildUltraState(run);
            var owned = UltraMacroPolicy.BuildOwnedIds(run, UltraMacroPolicy.HasAttention);
            int pick = chooseFn(state, owned, candIds, cands, botCi);
            return pick >= 0 && pick < choiceIdx.Count ? choiceIdx[pick] : botBest;
        }

        /// <summary>Ultra: 戦闘後・店の端子報酬 + 見送り。</summary>
        private int UltraChooseTerminal(IReadOnlyList<string> offer, RunState run, float[] diagSc, int botBest,
            bool shop, int total, float shareNow, float blkShareNow)
            => ExecuteUltraTerminal(offer, run, diagSc, botBest, shop, total, shareNow, blkShareNow, UltraMacroPolicy.Choose);

        internal static int ExecuteUltraTerminal(IReadOnlyList<string> offer, RunState run, float[] diagSc, int botBest,
            bool shop, int total, float shareNow, float blkShareNow,
            Func<float[], List<int>, List<int>, List<float[]>, int, int> chooseFn)
        {
            if (offer == null || offer.Count == 0 || run == null) return botBest;
            bool attOn = UltraMacroPolicy.HasAttention;
            int n = offer.Count;
            var deck = run.terminalDeck;
            var candIds = new List<int>(n + 1);
            var cands = new List<float[]>(n + 1);

            for (int i = 0; i < n; i++)
            {
                var d = TerminalCards.Get(offer[i]);
                float rar = d == null ? 0f : d.rare ? 1f : d.basic ? 0.25f : 0.5f;
                bool hasAxis = d != null && d.axis != null;
                float axCnt = hasAxis ? AxisRules.Count(run, d.axis) / 10f : 0f;
                int copies = 0;
                if (deck != null && d != null) foreach (var id in deck) if (id == d.id) copies++;
                float sc = diagSc != null && i < diagSc.Length && !float.IsNegativeInfinity(diagSc[i])
                    ? Math.Max(-2f, Math.Min(2f, diagSc[i] / 5f)) : 0f;

                candIds.Add(UltraMacroPolicy.TerminalIndex(offer[i]));
                cands.Add(new float[]
                {
                    -0.75f, rar, shop ? -0.5f : 0f, hasAxis ? 1f : 0f, axCnt,
                    d != null && d.kind == TerminalKind.Attack ? 1f : 0f,
                    d != null && d.kind == TerminalKind.Block ? 1f : 0f,
                    d != null && d.disposable ? 1f : 0f,
                    sc, Math.Min(2f, copies / 3f), i == botBest ? 1f : 0f,
                    d != null && d.permanent ? 1f : 0f, shareNow, blkShareNow,
                    0f, 0f, 1f, 0f, Math.Min(2f, total / 15f), shop ? 1f : 0f
                });
            }
            candIds.Add(attOn ? UltraMacroPolicy.TokTermSkip : 0);
            cands.Add(new float[]
            {
                -1.0f, 0f, 0f, 0f, 0f,
                0f, 0f, 0f, 0f, 0f, botBest < 0 ? 1f : 0f,
                0f, shareNow, blkShareNow,
                0f, 0f, 1f, 1f, Math.Min(2f, total / 15f), shop ? 1f : 0f
            });

            int botIdx = botBest >= 0 && botBest < n ? botBest : n;
            var state = BuildUltraState(run);
            var owned = UltraMacroPolicy.BuildOwnedIds(run, attOn);
            int pick = chooseFn(state, owned, candIds, cands, botIdx);
            return pick >= 0 && pick < n ? pick : -1;
        }

        private static List<int> BuildUltraOwnedIds(RunState run)
            => UltraMacroPolicy.BuildOwnedIds(run, false);

        internal static float[] BuildUltraState(RunState run)
        {
            var v = new float[28];
            v[0] = run.Depth / 8f;
            v[1] = run.playerHP / (float)Math.Max(1, run.playerMaxHP);
            v[2] = run.playerMaxHP / 100f;
            v[3] = run.provision / (float)Math.Max(1, run.provisionCap);
            v[4] = (float)Math.Log(1 + Math.Max(0, run.coins)) / 6f;
            v[5] = run.weaponMaterials / 20f;
            v[6] = (run.ownedPassiveItems != null ? run.ownedPassiveItems.Count : 0) / 25f;
            v[7] = (run.ownedConsumables != null ? run.ownedConsumables.Count : 0) / 10f;
            v[8] = (run.terminalDeck != null ? run.terminalDeck.Count : 5) / 15f;
            v[9] = (run.lockedAxes != null ? run.lockedAxes.Count : 0) / 4f;
            var ranked = AxisRules.Ranked;
            for (int a = 0; a < 8 && a < ranked.Length; a++)
            {
                v[10 + a] = AxisRules.Count(run, ranked[a]) / 10f;
                v[18 + a] = run.lockedAxes != null && run.lockedAxes.Contains(ranked[a]) ? 1f : 0f;
            }
            var w = ItemDatabase.Instance?.GetItem(run.equippedWeaponId);
            float fam = w == null ? 0f : w.family == "sword" ? 0.25f : w.family == "axe" ? 0.5f : w.family == "dagger" ? 0.75f : w.family == "shield" ? 1f : 0f;
            v[26] = fam;
            v[27] = (run.weaponPlus + (w != null ? (int)w.rarity : 0)) / 5f;
            return v;
        }

        private readonly int[] _ultraWireTop = new int[UltraWirePolicy.MaxWireCands];

        private int UltraChooseWireTurn(in DeckEval ev, int[] rolls, string enemyId, int turn,
            float[] us, OptimalTurnOutcome[] outs, TerminalOutcome[] touts, bool[] isCanon, int n, int best)
        {
            if (!UltraWirePolicy.ShouldActivate(ev.run, enemyId)) return best;
            int nc = UltraWirePolicy.SelectTopK(us, isCanon, n, best, _ultraWireTop);
            if (nc < 2) return best;

            bool isBoss = BossIds.IsBoss(enemyId);
            bool isVesca = enemyId.StartsWith(BossIds.Layer7Prefix, StringComparison.Ordinal);
            ref readonly var st = ref ev.st;
            UltraWirePolicy.BuildState(in ev.env, ev.deck, ev.run.Depth, rolls,
                st.critP, st.eDefNow, st.myPen, isBoss, isVesca, turn,
                st.enemyDown, st.downGauge, st.downGaugeMax, st.downToHeavy, st.downHeavyAtk, st.dFull,
                UltraWirePolicy.StateBuffer);

            var owned = BuildUltraOwnedIds(ev.run);
            float u0 = us[_ultraWireTop[0]];
            var candIds = new List<int>(nc);
            var cands = new List<float[]>(nc);
            for (int ci = 0; ci < nc; ci++)
            {
                int idx = _ultraWireTop[ci];
                var cf = UltraWirePolicy.CandBuffer(ci);
                UltraWirePolicy.BuildCand(in ev.env, ev.deck.board, touts[idx],
                    st.downGauge, st.downGaugeMax, outs[idx].gaugePips, us[idx], u0, ci, out int cid, cf);
                candIds.Add(cid);
                cands.Add(cf);
            }
            int pick = UltraWirePolicy.Choose(owned, candIds, cands, nc);
            return _ultraWireTop[pick];
        }

        private int UltraChooseNav(GameLoop.RunState run, MapSystem.FreeMove.FreeMapSim sim,
            List<int> cands, MapSystem.MapNode[] candNode, FightLook[] candLook,
            int[] hopsFromMe, int[] toGoal, int at, float supply, StormNavView sv,
            float[] bestByI0, float bestScore, int bestFirst)
        {
            // 探索で棄却された候補 (bestByI0 == -Infinity) は UNAV へ漏出させない
            var validIdx = new List<int>(cands.Count);
            for (int i = 0; i < cands.Count; i++)
                if (bestByI0[i] > -1e9f) validIdx.Add(i);
            int nc = validIdx.Count;
            if (nc <= 0) return -1;
            if (nc + 1 > UltraNavPolicy.MaxNavCands) return bestFirst;

            int superBestIdx = nc; // 既定は Exit (index = nc)
            float superBestVal = 0f;
            if (bestFirst >= 0 && bestScore > 1e-6f)
            {
                for (int vi = 0; vi < nc; vi++)
                {
                    int orig = validIdx[vi];
                    if (cands[orig] == bestFirst) { superBestIdx = vi; superBestVal = bestByI0[orig]; break; }
                }
            }

            var state = BuildUltraState(run);
            var owned = UltraNavPolicy.BuildNavOwnedIds(run);
            bool stormOn = sv != null;
            int phase1At = sim != null && sim.Floor == 1
                ? MapSystem.FreeMove.FreeMapParams.InstabilityDepth1Phase1At
                : MapSystem.FreeMove.FreeMapParams.InstabilityPhase1At;
            float stormProg = stormOn ? (sv.Points - phase1At) / 35f : 0f;

            var cfList = new List<float[]>(nc + 1);
            for (int vi = 0; vi < nc; vi++)
            {
                int i = validIdx[vi];
                int c = cands[i];
                var nd = candNode[i];
                bool rev = nd != null && nd.revealed;
                var effTy = nd != null ? nd.EffectiveType : MapSystem.TileType.Battle;
                bool isFight = !rev || effTy == MapSystem.TileType.Battle || effTy == MapSystem.TileType.EliteBattle;
                float fMean = isFight ? (float)candLook[i].mean : 0f;
                float fLose = isFight ? (float)candLook[i].lose : 0f;
                int hMe = hopsFromMe[c];
                bool supOk = hMe != int.MaxValue && supply >= SupplyOnPath(sim, at, c, hMe);
                bool inTerr = sim != null && sim.InTerritory(c);
                float sub = bestByI0[i];
                var cf = UltraNavPolicy.CandBuffer(vi);
                UltraNavPolicy.BuildNodeCand(rev, effTy, hMe, toGoal[c], fMean, fLose, supOk, inTerr,
                    stormOn, stormProg, sub, superBestVal, vi == superBestIdx, cf);
                cfList.Add(cf);
            }
            {
                int hExit = toGoal[at];
                bool supExit = hExit != int.MaxValue && supply >= hExit * MapSystem.FreeMove.FreeMapParams.MoveSupply;
                var cfEx = UltraNavPolicy.CandBuffer(nc);
                UltraNavPolicy.BuildExitCand(hExit, supExit, stormOn, stormProg, superBestVal, superBestIdx == nc, cfEx);
                cfList.Add(cfEx);
            }

            int pick = UltraNavPolicy.Choose(state, owned, cfList, nc + 1);
            return pick >= 0 && pick < nc ? cands[validIdx[pick]] : -1;
        }
    }
}
