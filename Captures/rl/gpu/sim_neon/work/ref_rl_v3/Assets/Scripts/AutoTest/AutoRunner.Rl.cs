using System;
using System.Collections.Generic;
using CombatSystem;
using EventSystem;
using GameLoop;
using ItemSystem;
using ItemSystem.PassiveSkills;
using ItemSystem.Shop;
using MapSystem;
using MapSystem.FreeMove;

namespace AutoTest
{
    /// <summary>強化学習の口の特徴量 (ブランチ rl-combat・<see cref="RlBridge"/>)。 見えている物だけを入れる。</summary>
    public partial class AutoRunner
    {
        [UnityEngine.Tooltip("強化学習の口: 戦闘の配線を標準入出力の外の方策に選ばせる")] public bool rlStdio = false;
        [UnityEngine.Tooltip("強化学習の口: 秘宝提示・見送り換金を標準入出力の外の方策に選ばせる")] public bool rlMacroStdio = false;
        [UnityEngine.Tooltip("強化学習の口: ショップ購入・リロール・退店を標準入出力の外の方策に選ばせる")] public bool rlShopStdio = false;
        [UnityEngine.Tooltip("強化学習の口: 航行マップの行き先・切り上げを外の方策に選ばせる")] public bool rlNavStdio = false;
        [UnityEngine.Tooltip("強化学習の口: イベント選択肢を外の方策に選ばせる")] public bool rlEventStdio = false;
        [UnityEngine.Tooltip("強化学習の口: 端子報酬・店端子を外の方策に選ばせる")] public bool rlTerminalStdio = false;
        [UnityEngine.Tooltip("強化学習の口: 店の消耗品に番号を振り、 戦術の消耗品を種類で分ける (実験 5)。 切 = 本番の Ultra の推論 (AutoRunner.Ultra.cs) と同じ特徴")] public bool rlConsumableIds = false;
        [UnityEngine.Tooltip("強化学習の口: 持ち物の集合 (局面の埋め込み) に端子の山札も入れる (実験・本番の推論は未対応)")] public bool rlOwnedTerminals = false;
        [UnityEngine.Tooltip("先読みの試作: ジョブの全ランを同じシード (seedStart) で回す (同じランを分岐の所まで再生して先を試すため)")] public bool rlRepeatSeed = false;
        [UnityEngine.Tooltip("速い学習の口: マクロの判断をワーカーの中の網で選び、 1 ランの軌跡をまとめて送る")] public bool rlLocalPolicy = false;
        [UnityEngine.Tooltip("速い学習の口: 最初に読む重み (.bytes) の場所")] public string rlLocalWeights = "";
        [UnityEngine.Tooltip("速い学習の口: 確率で引かず、 いちばん点の高い手を選ぶ")] public bool rlLocalGreedy = false;

        public const int RlStateDim = 24, RlCandDim = 24;
        public const int RlMacroStateDim = 28, RlMacroCandDim = 20;

        private FreeMapLayout _rlNavLayout;
        private int _rlNavTarget = -1; // >=0: node index, -2: exit/boss, -1: unset
        private int _rlNavRevCount = -1, _rlNavHp = -1, _rlNavCoins = -1, _rlNavStorm = -1;

        private float[] RlState(in OptimalTurnState s, MutualTurnTelegraph tele)
        {
            float mhp = Math.Max(1, s.myMaxHp), emh = Math.Max(1, s.enemyMaxHpNow);
            var cm = CombatManager.Instance;
            var ctx = PassiveSkillManager.Instance?.Context;
            var run = GameManager.Instance?.Run;
            string eid = cm?.CurrentEnemy?.id;
            bool boss = eid != null && BossIds.IsBoss(eid);
            bool vesca = eid != null && eid.StartsWith("boss_layer7", StringComparison.Ordinal);
            float poison = ctx != null ? Math.Min(2f, ctx.GetStatus(StatusTarget.Enemy, "poison") / 50f) : 0f;
            float bleed = ctx != null ? Math.Min(2f, ctx.enemyBleedStacks / 50f) : 0f;
            return new float[]
            {
                s.myHp / mhp, s.myMaxHp / 100f, s.enemyHp / emh, (float)Math.Log(1 + s.enemyHp) / 10f,
                s.enemyAtk / mhp, s.myShield / mhp, s.critP, s.eDefNow / 20f,
                s.myPen / 20f, tele.escalationStage / 4f, boss ? 1f : 0f, (ctx != null ? ctx.GetCharge() : 0) / 30f,
                s.downGaugeMax > 0 ? s.downGauge / (float)s.downGaugeMax : 0f, s.downGaugeMax > 0 ? Math.Min(5, s.downToHeavy) / 5f : 0f,
                s.downHeavyAtk / mhp, s.enemyDown ? 1f : 0f,
                (run != null ? run.Depth : 0) / 8f, vesca ? 1f : 0f, Math.Min(2f, tele.turn / 20f), poison,
                bleed, tele.enemyCharging ? 1f : 0f, tele.heavyBurst / mhp, tele.turnsToGuard == 0 ? 1f : 0f,
            };
        }

        private float[] RlCand(in OptimalTurnState s, in OptimalTurnOutcome o, TerminalOutcome to, float u, float uMax)
        {
            float mhp = Math.Max(1, s.myMaxHp), eh = Math.Max(1, s.enemyHp);
            bool fills = s.downGaugeMax > 0 && s.downGauge + o.gaugePips >= s.downGaugeMax;
            float chgNet = to != null ? (to.chargeAdd - to.chargeSpend) / 15f : 0f;
            float shNet = to != null ? (to.shield - to.shieldSpend) / mhp : 0f;
            float healNet = to != null ? (to.heal - to.selfDamage) / mhp : 0f;
            float psnAdd = to != null ? to.poison / 20f : 0f;
            float heatAdd = to != null ? (to.heat + to.attackPips * 0.5f) / 20f : 0f;
            float bldAdd = to != null ? to.bleedOnHit / 10f : 0f;
            float disp = to != null ? to.disposedNow / 3f : 0f;
            float spec = to != null ? (to.enemyStunNext ? 1f : 0f) + to.retreatStage * 0.5f + (to.overclock ? 0.5f : 0f) + (to.rebooted.Count > 0 ? 0.5f : 0f) : 0f;
            return new float[]
            {
                Math.Min(2f, o.effDmg / eh), o.effDmg / 100f, o.mainDmg / 100f, o.taken / mhp,
                Math.Max(0f, s.myHp - o.taken) / mhp, o.block / mhp, o.killsNow ? 1f : 0f, o.freeBlock ? 1f : 0f,
                o.justGuard ? 1f : 0f, s.downGaugeMax > 0 ? o.gaugePips / (float)s.downGaugeMax : 0f, fills ? 1f : 0f, o.aCount / 3f,
                o.bCount / 3f, o.blazeGain / 3f, o.enemyHeal / mhp, Math.Max(-5f, (u - uMax) / mhp),
                chgNet, shNet, healNet, psnAdd,
                heatAdd, bldAdd, disp, spec,
            };
        }

        private int RlChoose(in OptimalTurnState s, MutualTurnTelegraph tele, float[] us, OptimalTurnOutcome[] outs, TerminalOutcome[] touts, int n, int botBest)
        {
            float uMax = float.NegativeInfinity;
            for (int i = 0; i < n; i++) if (us[i] > uMax) uMax = us[i];
            var cands = new List<float[]>(n);
            for (int i = 0; i < n; i++) cands.Add(RlCand(in s, in outs[i], touts != null ? touts[i] : null, us[i], uMax));
            return RlBridge.Choose(RlState(in s, tele), cands, botBest);
        }

        /// <summary>マクロ RL: 秘宝提示 + 見送り換金 (末尾候補) を外の方策に選ばせる。 戻り値 = 0..offers.Count-1 または -1 (見送り)。</summary>
        public static int RlChooseOffer(RunState run, IReadOnlyList<string> offers, int botBest)
        {
            if (run == null || offers == null || offers.Count == 0) return botBest;
            if (RlBridge.Local && RlLocalPolicy.IsLoaded)
                return ExecuteUltraOffer(run, offers, botBest, RlBridge.ChooseMacro);
            var state = BuildMacroState(run);
            var owned = BuildOwnedIds(run);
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
                candIds.Add(RlBridge.PassiveIndex(id));
                cands.Add(new float[]
                {
                    0f, rarity, 0f, ranked ? 1f : 0f, axisCnt,
                    inLock ? 1f : 0f, newSlot ? 1f : 0f, !ranked ? 1f : 0f, buyScore, cursed, wants,
                    0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f
                });
            }
            // 末尾候補 = 見送り換金 (id = 0)
            candIds.Add(0);
            cands.Add(new float[]
            {
                0.75f, 0f, skipGold / 50f, 0f, 0f,
                0f, 0f, 0f, 0f, 0f, botBest < 0 ? 1f : 0f,
                0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f
            });
            int botIdx = botBest >= 0 && botBest < n ? botBest : n;
            int pick = RlBridge.ChooseMacro(state, owned, candIds, cands, botIdx);
            return pick >= 0 && pick < n ? pick : -1;
        }

        /// <summary>マクロ RL (Step 2): 回復・強化素材・上位賽は Super 準拠で確保した上で、秘宝購入・消費品・リロール・退店を外の方策に選ばせる。</summary>
        private void DoShopRl(GameManager gm, ShopManager sm, ShopInventory inv, Func<int, bool> buy)
        {
            var run = gm.Run;
            if (run == null || inv == null || inv.slots == null) return;
            if (RlBridge.Local && RlLocalPolicy.IsLoaded)
            {
                ExecuteUltraShop(gm, sm, inv, buy, RlBridge.ChooseMacro, () => RlBridge.Dead);
                return;
            }
            var db = ItemDatabase.Instance;

            // 基礎確保 (Super と同じ土台: 回復・武器強化素材・上位賽)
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

            for (int step = 0; step < 25 && !RlBridge.Dead; step++)
            {
                var state = BuildMacroState(run);
                var owned = BuildOwnedIds(run);
                int lockCount = run.lockedAxes != null ? run.lockedAxes.Count : 0;
                int affordable = ProvisionPayment.PolicyAffordable(run) - _shopReserve;

                var actions = new List<int>(16);   // >=0: slot index, -1: reroll, -2: exit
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
                    bool isTactic = !isPass && d != null && d.consFamily == "tactic";
                    bool ranked = isPass && d != null && AxisPool.IsRanked(d.axis);
                    bool inLock = ranked && run.lockedAxes != null && run.lockedAxes.Contains(d.axis);
                    bool newSlot = ranked && !inLock && lockCount < AxisPool.LockSlots;
                    float rarity = d != null ? ((int)d.rarity + 1) / 4f : 0f;
                    float axisCnt = ranked ? AxisRules.Count(run, d.axis) / 10f : 0f;
                    float scoreFeat = isPass ? LearnedPriorityProvider.BuyScore(s.itemId) / 10f : (d != null ? d.tier / 4f : 0.25f);
                    float wants = isPass ? (BotHooks.WantsPassive(run, s.itemId) ? 1f : 0f) : 0f;
                    float kindNorm = isPass ? 0f : (isTactic && rlConsumableIds ? 0.5f : 0.25f);

                    int ci = actions.Count;
                    actions.Add(i);
                    candIds.Add(isPass ? RlBridge.PassiveIndex(s.itemId) : (rlConsumableIds ? RlBridge.ConsumableIndex(s.itemId) : 0));
                    cands.Add(new float[]
                    {
                        0.25f, rarity, -s.price / 50f, ranked ? 1f : 0f, axisCnt,
                        inLock ? 1f : 0f, newSlot ? 1f : 0f, (isPass && !ranked) ? 1f : 0f, scoreFeat, 0f, wants,
                        kindNorm, isHeal ? 1f : 0f, inv.rerollCount / 5f, 0f, 0f, 0f, 0f, 0f, 0f
                    });

                    // BC 用の Super 準拠ヒューリスティック
                    float h = -100f;
                    if (isPass && wants > 0.5f) h = LearnedPriorityProvider.BuyScore(s.itemId) - s.price * 0.02f + 10f;
                    else if (!isPass && !isHeal && d != null && d.consFamily != "tactic" && run.coins >= s.price + 12) h = 1f + d.tier;
                    if (h > bestHeuristic) { bestHeuristic = h; bestIdx = ci; }
                }

                // リロール候補 (最大 5 回まで)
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

                // 退店候補 (常に末尾)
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

                int pick = RlBridge.ChooseMacro(state, owned, candIds, cands, bestIdx);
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

        /// <summary>マクロ RL (Step 3): 航行マップの行き先・切り上げ・縄張りの宝を外の方策に選ばせる。
        /// 目標が有効な間は維持して往復振動を防ぐ。戻り値 = node index (>=0) または -2 (出口/ボスへ切り上げ)。</summary>
        private int RlChooseNavTarget(MapManager mm, FreeMapSim sim, FreeMapLayout L, int at, int[] hopsFromMe,
            RunState run, float hpRatio, float dangerTarget, StormNavView sv, int superTarget, bool superToExit)
        {
            var map = mm.CurrentMap;
            int revCount = 0;
            foreach (var n in map.GetAllNodes()) if (n.revealed) revCount++;
            int curStorm = sim.StormMode ? sim.StormPhase : 0;
            if (!ReferenceEquals(L, _rlNavLayout))
            {
                _rlNavLayout = L; _rlNavTarget = -1;
                _rlNavRevCount = -1; _rlNavHp = -1; _rlNavCoins = -1; _rlNavStorm = -1;
            }
            bool infoChanged = revCount != _rlNavRevCount || run.playerHP != _rlNavHp
                || run.coins != _rlNavCoins || curStorm != _rlNavStorm;

            // 状況が変わっていなければ進行中の目標 (出口含む) を維持して往復振動を防ぐ。
            // 新規マス開示・HP/金変動・嵐フェーズ変化があれば即再計画 (Super 本来の柔軟性を維持)。
            if (!infoChanged && _freeMapSinceProgress < 4)
            {
                if (_rlNavTarget == -2) return -2;
                if (_rlNavTarget >= 0 && _rlNavTarget != at)
                {
                    var tn = map.GetNode(map.NodeIdAt(_rlNavTarget));
                    bool isTT = sim.TreasureAvailable && _rlNavTarget == sim.TreasureNode;
                    bool stillValid = tn != null && (!tn.activated || isTT) && !sim.IsSunk(_rlNavTarget)
                        && hopsFromMe[_rlNavTarget] != int.MaxValue
                        && SustainableAt(mm, sim, _rlNavTarget, NavSupply(run, sim) - hopsFromMe[_rlNavTarget] * FreeMapParams.MoveSupply, run, sv);
                    if (stillValid) return _rlNavTarget;
                }
            }
            _rlNavTarget = -1;
            _rlNavRevCount = revCount; _rlNavHp = run.playerHP; _rlNavCoins = run.coins; _rlNavStorm = curStorm;

            int bossIdx = sv == null ? L.goal : sv.Boss;
            var toExit = sv != null ? sv.ExitHops : sim.HopsFrom(L.goal);
            int[] foeHops = sim.FoeVisible ? sim.HopsFrom(sim.FoeNode) : null;
            int supplyNow = NavSupply(run, sim);
            var rankStorm = sv != null ? new StormRankCtx(this, sv, sim, run, at, hpRatio, dangerTarget) : null;
            float stormPhase = sim.StormMode ? sim.StormPhase / 4f : 0f;
            float instab = sim.InstabilityMode ? Math.Min(2f, sim.Instability / 30f) : 0f;

            var nodeIds = new List<int>(20);
            var candIds = new List<int>(20);
            var cands = new List<float[]>(20);
            int botIdx = -1;

            foreach (var n in map.GetAllNodes())
            {
                int i = n.index;
                if (i < 0 || i == at || i == bossIdx || i == L.start) continue;
                bool isTT = sim.TreasureAvailable && i == sim.TreasureNode;
                if ((n.activated && !isTT) || sim.IsSunk(i)) continue;
                if (hopsFromMe[i] == int.MaxValue) continue;
                int h = hopsFromMe[i];
                if (!SustainableAt(mm, sim, i, supplyNow - h * FreeMapParams.MoveSupply, run, sv)) continue;

                bool rev = n.revealed;
                var tt = rev ? n.EffectiveType : TileType.Mystery;
                float isUnk = !rev && !isTT ? 1f : 0f;
                float isShop = rev && tt == TileType.Shop && !n.isFalseMerchant ? 1f : 0f;
                float isTreas = (rev && (tt == TileType.Treasure || tt == TileType.Exchange)) || isTT ? 1f : 0f;
                float isRest = rev && tt == TileType.Rest ? 1f : 0f;
                float isFight = rev && tt == TileType.EliteBattle ? 1f : (rev && tt == TileType.Battle ? 0.5f : 0f);
                float isEv = rev && tt == TileType.Event ? 1f : 0f;
                float isSup = (!superToExit && i == superTarget) ? 1f : 0f;
                float stPen = rankStorm != null ? Math.Max(-2f, Math.Min(2f, rankStorm.Penalty(n) / 50f)) : 0f;
                float foeD = foeHops != null && foeHops[i] != int.MaxValue ? Math.Min(1f, foeHops[i] / 8f) : 1f;
                float exH = toExit != null && i < toExit.Length && toExit[i] != int.MaxValue ? Math.Min(2f, toExit[i] / 10f) : 2f;

                if (!superToExit && i == superTarget) botIdx = nodeIds.Count;
                nodeIds.Add(i);
                candIds.Add(0);
                cands.Add(new float[]
                {
                    -0.25f, Math.Min(2f, h / 10f), -(h * FreeMapParams.MoveSupply) / 10f, 0f, isUnk,
                    isShop, isTreas, isRest, isFight, isEv, isSup,
                    stPen, foeD, isTT ? 1f : 0f, 1f, 0f, 0f, stormPhase, instab, exH
                });
            }

            if (nodeIds.Count == 0) { _rlNavTarget = -2; return -2; }

            // 末尾候補 = 出口 / ボスへ切り上げる (-2)
            int exitCi = nodeIds.Count;
            if (botIdx < 0) botIdx = exitCi;
            int exAt = toExit != null && at < toExit.Length && toExit[at] != int.MaxValue ? toExit[at] : 10;
            nodeIds.Add(-2);
            candIds.Add(0);
            cands.Add(new float[]
            {
                -0.25f, Math.Min(2f, exAt / 10f), -(exAt * FreeMapParams.MoveSupply) / 10f, 1f, 0f,
                0f, 0f, 0f, 0f, 0f, superToExit ? 1f : 0f,
                0f, 1f, 0f, 1f, 0f, 0f, stormPhase, instab, 0f
            });

            var state = BuildMacroState(run);
            var owned = BuildOwnedIds(run);
            int pick = RlBridge.ChooseMacro(state, owned, candIds, cands, botIdx);
            int chosen = pick >= 0 && pick < nodeIds.Count ? nodeIds[pick] : nodeIds[botIdx];
            _rlNavTarget = chosen;
            return chosen;
        }

        /// <summary>マクロ RL (Step 3): イベントの選択可能な択から 1 つを外の方策に選ばせる。</summary>
        private int RlChooseEvent(EventDefinition def, RunState run, int botBest)
        {
            if (def?.choices == null || def.choices.Count < 2 || run == null) return botBest;
            if (RlBridge.Local && RlLocalPolicy.IsLoaded)
                return ExecuteUltraEvent(def, run, botBest, RlBridge.ChooseMacro);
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
                                    specPassId = RlBridge.PassiveIndex(e.param);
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

            var state = BuildMacroState(run);
            var owned = BuildOwnedIds(run);
            int pick = RlBridge.ChooseMacro(state, owned, candIds, cands, botCi);
            return pick >= 0 && pick < choiceIdx.Count ? choiceIdx[pick] : botBest;
        }

        /// <summary>マクロ RL (Step 3): 戦闘後・店の端子報酬 + 見送り (末尾候補) を外の方策に選ばせる。</summary>
        private int RlChooseTerminal(IReadOnlyList<string> offer, RunState run, float[] diagSc, int botBest,
            bool shop, int total, float shareNow, float blkShareNow)
        {
            if (offer == null || offer.Count == 0 || run == null) return botBest;
            if (RlBridge.Local && RlLocalPolicy.IsLoaded)
                return ExecuteUltraTerminal(offer, run, diagSc, botBest, shop, total, shareNow, blkShareNow, RlBridge.ChooseMacro);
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

                candIds.Add(RlBridge.TerminalIndex(offer[i]));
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
            // 末尾候補 = 受け取らない / 見送り
            candIds.Add(0);
            cands.Add(new float[]
            {
                -1.0f, 0f, 0f, 0f, 0f,
                0f, 0f, 0f, 0f, 0f, botBest < 0 ? 1f : 0f,
                0f, shareNow, blkShareNow,
                0f, 0f, 1f, 1f, Math.Min(2f, total / 15f), shop ? 1f : 0f
            });

            int botIdx = botBest >= 0 && botBest < n ? botBest : n;
            var state = BuildMacroState(run);
            var owned = BuildOwnedIds(run);
            int pick = RlBridge.ChooseMacro(state, owned, candIds, cands, botIdx);
            return pick >= 0 && pick < n ? pick : -1;
        }

        private static List<int> BuildOwnedIds(RunState run)
        {
            var owned = new List<int>(run.ownedPassiveItems != null ? run.ownedPassiveItems.Count : 0);
            if (run.ownedPassiveItems != null)
            {
                foreach (var pid in run.ownedPassiveItems)
                {
                    int idx = RlBridge.PassiveIndex(pid);
                    if (idx > 0) owned.Add(idx);
                }
            }
            if (RlBridge.OwnedTerminals && run.terminalDeck != null)
                foreach (var tid in run.terminalDeck)
                {
                    int idx = RlBridge.TerminalIndex(tid);
                    if (idx > 0) owned.Add(idx);
                }
            return owned;
        }

        private static float[] BuildMacroState(RunState run)
        {
            var v = new float[RlMacroStateDim];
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
    }
}
