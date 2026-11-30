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
    /// 学習済み <see cref="UltraMacroPolicy"/> を使って秘宝提示・ショップ・イベント・端子報酬を純 C# で決定論的に選ぶ。
    /// </summary>
    public partial class AutoRunner
    {
        public bool IsUltraMacroActive => wiringSkill == WiringSkill.Ultra && UltraMacroPolicy.IsLoaded;

        /// <summary>Ultra: 秘宝提示 + 見送り換金 (末尾候補)。戻り値 = 0..offers.Count-1 または -1 (見送り)。</summary>
        public static int UltraChooseOffer(RunState run, IReadOnlyList<string> offers, int botBest)
        {
            if (run == null || offers == null || offers.Count == 0 || !UltraMacroPolicy.IsLoaded) return botBest;
            var state = BuildUltraState(run);
            var owned = BuildUltraOwnedIds(run);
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
            candIds.Add(0);
            cands.Add(new float[]
            {
                0.75f, 0f, skipGold / 50f, 0f, 0f,
                0f, 0f, 0f, 0f, 0f, botBest < 0 ? 1f : 0f,
                0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f
            });
            int botIdx = botBest >= 0 && botBest < n ? botBest : n;
            int pick = UltraMacroPolicy.Choose(state, owned, candIds, cands, botIdx);
            return pick >= 0 && pick < n ? pick : -1;
        }

        /// <summary>Ultra: ショップ購入・リロール・退店。</summary>
        private void DoShopUltra(GameManager gm, ShopManager sm, ShopInventory inv, Func<int, bool> buy)
        {
            var run = gm.Run;
            if (run == null || inv == null || inv.slots == null) return;
            var db = ItemDatabase.Instance;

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

            BuyEssentials();

            for (int step = 0; step < 25; step++)
            {
                var state = BuildUltraState(run);
                var owned = BuildUltraOwnedIds(run);
                int lockCount = run.lockedAxes != null ? run.lockedAxes.Count : 0;
                int affordable = ProvisionPayment.PolicyAffordable(run) - _shopReserve;

                var actions = new List<int>(16);
                var candIds = new List<int>(16);
                var cands = new List<float[]>(16);
                int bestIdx = -1; float bestHeuristic = float.NegativeInfinity;

                for (int i = 0; i < inv.slots.Count; i++)
                {
                    var s = inv.slots[i];
                    if (s == null || s.sold || s.price > affordable) continue;
                    if (s.kind != ShopSlotKind.Passive && s.kind != ShopSlotKind.Consumable) continue;
                    if (BotHooks.IsBanned(s.itemId)) continue;
                    if (s.kind == ShopSlotKind.Passive && BotHooks.BlocksFocusSlot(run, s.itemId)) continue;

                    var d = db?.GetItem(s.itemId);
                    bool isPass = s.kind == ShopSlotKind.Passive;
                    bool isHeal = !isPass && d != null && d.consFamily == "heal";
                    bool ranked = isPass && d != null && AxisPool.IsRanked(d.axis);
                    bool inLock = ranked && run.lockedAxes != null && run.lockedAxes.Contains(d.axis);
                    bool newSlot = ranked && !inLock && lockCount < AxisPool.LockSlots;
                    float rarity = d != null ? ((int)d.rarity + 1) / 4f : 0f;
                    float axisCnt = ranked ? AxisRules.Count(run, d.axis) / 10f : 0f;
                    float scoreFeat = isPass ? LearnedPriorityProvider.BuyScore(s.itemId) / 10f : (d != null ? d.tier / 4f : 0.25f);
                    float wants = isPass ? (BotHooks.WantsPassive(run, s.itemId) ? 1f : 0f) : 0f;
                    float kindNorm = isPass ? 0f : 0.25f;

                    int ci = actions.Count;
                    actions.Add(i);
                    candIds.Add(isPass ? UltraMacroPolicy.PassiveIndex(s.itemId) : 0);
                    cands.Add(new float[]
                    {
                        0.25f, rarity, -s.price / 50f, ranked ? 1f : 0f, axisCnt,
                        inLock ? 1f : 0f, newSlot ? 1f : 0f, (isPass && !ranked) ? 1f : 0f, scoreFeat, 0f, wants,
                        kindNorm, isHeal ? 1f : 0f, inv.rerollCount / 5f, 0f, 0f, 0f, 0f, 0f, 0f
                    });

                    float h = -100f;
                    if (isPass && wants > 0.5f) h = LearnedPriorityProvider.BuyScore(s.itemId) - s.price * 0.02f + 10f;
                    else if (!isPass && !isHeal && d != null && d.consFamily != "tactic" && run.coins >= s.price + 12) h = 1f + d.tier;
                    if (h > bestHeuristic) { bestHeuristic = h; bestIdx = ci; }
                }

                int rrPrice = sm.RerollPrice;
                string focusAxis = AxisRerollFocus(run, sm.AxisRerollPrice);
                int effRrPrice = focusAxis != null ? sm.AxisRerollPrice : rrPrice;
                if (inv.rerollCount < 5 && effRrPrice <= run.coins && (ShopManager.RerollHardCap < 0 || inv.rerollCount < ShopManager.RerollHardCap))
                {
                    int ci = actions.Count;
                    actions.Add(-1);
                    candIds.Add(0);
                    cands.Add(new float[]
                    {
                        0.5f, 0f, -effRrPrice / 50f, 0f, 0f,
                        0f, 0f, 0f, 0f, 0f, 0f,
                        0f, 0f, inv.rerollCount / 5f, 0f, 0f, 0f, 0f, 0f, 0f
                    });
                    if (bestIdx < 0 && inv.rerollCount < 3 && run.coins >= effRrPrice + 15)
                    { bestHeuristic = 0.5f; bestIdx = ci; }
                }

                int exitIdx = actions.Count;
                actions.Add(-2);
                candIds.Add(0);
                cands.Add(new float[]
                {
                    1.0f, 0f, 0f, 0f, 0f,
                    0f, 0f, 0f, 0f, 0f, 0f,
                    0f, 0f, inv.rerollCount / 5f, 0f, 0f, 0f, 0f, 0f, 0f
                });
                if (bestIdx < 0 || bestHeuristic < 0f) bestIdx = exitIdx;

                int pick = UltraMacroPolicy.Choose(state, owned, candIds, cands, bestIdx);
                if (pick < 0 || pick >= actions.Count) break;
                int act = actions[pick];
                if (act == -2) break;
                if (act == -1)
                {
                    int before = run.coins;
                    if (!sm.TryReroll(run, focusAxis)) break;
                    if (_cur != null) { _cur.shopRerolls++; _cur.shopRerollCoins += before - run.coins; }
                    BuyEssentials();
                }
                else
                {
                    if (!buy(act)) break;
                }
            }
        }

        /// <summary>Ultra: イベント選択。</summary>
        private int UltraChooseEvent(EventDefinition def, RunState run, int botBest)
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
            var owned = BuildUltraOwnedIds(run);
            int pick = UltraMacroPolicy.Choose(state, owned, candIds, cands, botCi);
            return pick >= 0 && pick < choiceIdx.Count ? choiceIdx[pick] : botBest;
        }

        /// <summary>Ultra: 戦闘後・店の端子報酬 + 見送り。</summary>
        private int UltraChooseTerminal(IReadOnlyList<string> offer, RunState run, float[] diagSc, int botBest,
            bool shop, int total, float shareNow, float blkShareNow)
        {
            if (offer == null || offer.Count == 0 || run == null) return botBest;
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
            candIds.Add(0);
            cands.Add(new float[]
            {
                -1.0f, 0f, 0f, 0f, 0f,
                0f, 0f, 0f, 0f, 0f, botBest < 0 ? 1f : 0f,
                0f, shareNow, blkShareNow,
                0f, 0f, 1f, 1f, Math.Min(2f, total / 15f), shop ? 1f : 0f
            });

            int botIdx = botBest >= 0 && botBest < n ? botBest : n;
            var state = BuildUltraState(run);
            var owned = BuildUltraOwnedIds(run);
            int pick = UltraMacroPolicy.Choose(state, owned, candIds, cands, botIdx);
            return pick >= 0 && pick < n ? pick : -1;
        }

        private static List<int> BuildUltraOwnedIds(RunState run)
        {
            var owned = new List<int>(run.ownedPassiveItems != null ? run.ownedPassiveItems.Count : 0);
            if (run.ownedPassiveItems != null)
            {
                foreach (var pid in run.ownedPassiveItems)
                {
                    int idx = UltraMacroPolicy.PassiveIndex(pid);
                    if (idx > 0) owned.Add(idx);
                }
            }
            return owned;
        }

        private static float[] BuildUltraState(RunState run)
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

        private int UltraChooseWireTurn(in DeckEval ev, int[] rolls, string enemyId, int combatSeq, int turn,
            float[] us, OptimalTurnOutcome[] outs, TerminalOutcome[] touts, bool[] isCanon, int n, int best,
            bool stochastic, bool recordTraj)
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
            int pick = UltraWirePolicy.PickAndRecord(owned, candIds, cands, nc, combatSeq, turn, stochastic, recordTraj);
            return _ultraWireTop[pick];
        }

        private int UltraChooseNav(GameLoop.RunState run, MapSystem.FreeMove.FreeMapSim sim,
            List<int> cands, MapSystem.MapNode[] candNode, FightLook[] candLook,
            int[] hopsFromMe, int[] toGoal, int at, float supply, StormNavView sv,
            float[] bestByI0, float bestScore, int bestFirst, bool stochastic, bool recordTraj)
        {
            int nc = cands.Count;
            if (nc <= 0 || nc + 1 > UltraNavPolicy.MaxNavCands) return bestFirst;

            int superBestIdx = nc;
            float superBestVal = 0f;
            if (bestFirst >= 0 && bestScore > 1e-6f)
            {
                superBestVal = bestScore;
                for (int i = 0; i < nc; i++)
                    if (cands[i] == bestFirst) { superBestIdx = i; break; }
            }

            var state = BuildUltraState(run);
            var owned = BuildUltraOwnedIds(run);
            bool stormOn = sv != null;
            int phase1At = sim != null && sim.Floor == 1
                ? MapSystem.FreeMove.FreeMapParams.InstabilityDepth1Phase1At
                : MapSystem.FreeMove.FreeMapParams.InstabilityPhase1At;
            float stormProg = stormOn ? (sv.Points - phase1At) / 35f : 0f;

            var candIds = new List<int>(nc + 1);
            var cfList = new List<float[]>(nc + 1);
            for (int i = 0; i < nc; i++)
            {
                int c = cands[i];
                var nd = candNode[i];
                bool rev = nd != null && nd.revealed;
                var effTy = nd != null ? nd.EffectiveType : MapSystem.TileType.Battle;
                bool isFight = !rev || effTy == MapSystem.TileType.Battle || effTy == MapSystem.TileType.EliteBattle;
                float fMean = isFight ? (float)candLook[i].mean : 0f;
                float fLose = isFight ? (float)candLook[i].lose : 0f;
                int hMe = hopsFromMe[c];
                bool supOk = hMe != int.MaxValue && supply >= hMe * MapSystem.FreeMove.FreeMapParams.MoveSupply;
                bool inTerr = sim != null && sim.InTerritory(c);
                float sub = bestByI0[i] > -1e9f ? bestByI0[i] : -5f;
                var cf = UltraNavPolicy.CandBuffer(i);
                UltraNavPolicy.BuildNodeCand(rev, effTy, hMe, toGoal[c], fMean, fLose, supOk, inTerr,
                    stormOn, stormProg, sub, superBestVal, i == superBestIdx, cf);
                candIds.Add(0);
                cfList.Add(cf);
            }
            {
                int hExit = toGoal[at];
                bool supExit = hExit != int.MaxValue && supply >= hExit * MapSystem.FreeMove.FreeMapParams.MoveSupply;
                var cfEx = UltraNavPolicy.CandBuffer(nc);
                UltraNavPolicy.BuildExitCand(hExit, supExit, stormOn, stormProg, superBestVal, superBestIdx == nc, cfEx);
                candIds.Add(0);
                cfList.Add(cfEx);
            }

            int pick = UltraNavPolicy.PickAndRecord(state, owned, candIds, cfList, nc + 1, run.Depth, superBestIdx, stochastic, recordTraj);
            return pick >= 0 && pick < nc ? cands[pick] : -1;
        }
    }
}
