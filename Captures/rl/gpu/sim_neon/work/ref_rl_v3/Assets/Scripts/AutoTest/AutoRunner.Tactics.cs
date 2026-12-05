using System;
using System.Collections.Generic;
using GameLoop;
using CombatSystem;
using MapSystem;

namespace AutoTest
{
    /// <summary>
    /// AutoRunner: 戦術消耗品 (2026-11-20・item-overhaul-spec §7-1 / §12-6) の使い方。 配線の判断の頭 (<see cref="DeckWiringPlanPolicy"/>・護符と同じ口) で呼ぶ。
    ///
    /// <para><b>比べて使う 4 つ</b> (風替わりの羽根・無銘の潤滑油・急所突きの針・倍化の共鳴玉): 使った場合の盤面を本体と同じ旗
    /// (TerminalBattleState の ignoreCond / doubleAll・針の印・手札の引き直し) で組み、 今ターンの最良の効用 (<see cref="BestDeckUtilityOver"/>・
    /// 配線と同じ列挙と HP の帳簿) を使わない場合と比べる。 差が「取っておく値」(<see cref="TacticKeepValue"/>) より大きい物のうち、 差が一番大きい 1 つだけ使う (1 ターン 1 つ)。</para>
    /// <para><b>規則の 4 つ</b>: 鎧割りの酸瓶 (戦闘の頭・エリートかボス・敵の防御 6 以上)・反転の砂 (ボス戦・エスカレーションの段 2 以上)・
    /// 複製の水銀 (ボス戦の頭・手札で素の点が一番高い端子)・瞬光ランタン (ボス戦・鑿の削りだけで目盛りが割れ、 そのダウンが大技のチャージか大技のターンに重なり、
    /// 今ターンの最良の挿し方では割れない時)。</para>
    /// <para>乱数: 風替わりの羽根の引き直しの見込みは専用の乱数 (盤面から決まる種) で引く。 GameRng は引かない。</para>
    /// </summary>
    public partial class AutoRunner
    {
        /// <summary>取っておく値 (HP 相当・仮・未測定): 次の店までの戦闘 1 つにつき / 次の店が見えていない時の戦闘の数 / 今の層にボスが控えている時の上乗せ。 ボス戦の中は 0。</summary>
        private const float TacticKeepPerFight = 2f, TacticKeepBossAhead = 6f;
        private const int TacticFightsNoShop = 3;
        /// <summary>鎧割りの酸瓶を使う敵の防御の下限 (§12-6)。</summary>
        private const int TacticAcidMinDefense = 6;
        /// <summary>反転の砂を使うエスカレーションの段の下限 (§12-6)。</summary>
        private const int TacticSandMinStage = 2;
        /// <summary>風替わりの羽根の引き直しの標本の数。</summary>
        private const int TacticSwapSamples = 8;

        /// <summary>[計装] 戦術消耗品を使った数 (品ごと・バッチ累計)。</summary>
        public static readonly Dictionary<string, long> TacticUses = new Dictionary<string, long>();

        /// <summary>[計装] サマリーに出す行 (使っていなければ空)。 数はプロセスの累計 (ワーカーはバッチをまたいで足す)。</summary>
        public static string TacticUsesLine()
        {
            if (TacticUses.Count == 0) return "";
            var sb = new System.Text.StringBuilder("[戦術消耗品] 使った数:");
            foreach (var kv in TacticUses) sb.Append(' ').Append(kv.Key).Append(' ').Append(kv.Value);
            return sb.ToString();
        }

        private static bool HasTactic(RunState run)
        {
            if (run?.ownedConsumables == null) return false;
            foreach (var id in run.ownedConsumables) if (ItemIds.ConsFamilyOf(id) == ItemIds.ConsTacticFamily) return true;
            return false;
        }

        private static bool UseTactic(RunState run, string id, int target = -1)
        {
            if (!Consumables.Use(run, id, target)) return false;
            TacticUses.TryGetValue(id, out long n); TacticUses[id] = n + 1;
            return true;
        }

        /// <summary>取っておく値 (HP 相当)。 ボス戦の中は 0。 それ以外は 次の店までの戦闘の数 × <see cref="TacticKeepPerFight"/> (+ 今の層にボスが控えていれば <see cref="TacticKeepBossAhead"/>)。
        /// shortcut: 次の店までの戦闘の数は「今の層にまだ入っていない店が見えていれば 1・無ければ <see cref="TacticFightsNoShop"/>」の粗い近似。 道の上の戦闘を数えるなら航行の計画 (Macro) から読む。</summary>
        private static float TacticKeepValue(bool bossFight)
        {
            if (bossFight) return 0f;
            var mm = MapSystem.MapManager.Instance;
            bool shopAhead = false;
            var map = mm?.CurrentMap;
            if (map != null)
                foreach (var n in map.GetAllNodes())
                    if (!n.activated && n.revealed && n.EffectiveType == MapSystem.TileType.Shop && !n.isFalseMerchant) { shopAhead = true; break; }
            float v = (shopAhead ? 1 : TacticFightsNoShop) * TacticKeepPerFight;
            if (LayerHasBoss(mm)) v += TacticKeepBossAhead;
            return v;
        }

        /// <summary>配線の判断の頭で戦術消耗品を使う (素朴版は使わない)。 敵の防御を変えたら <paramref name="tele"/> の防御も写す (この後の配線の見積もりが読む)。</summary>
        private void UseTacticsThisTurn(int[] rolls, ref MutualTurnTelegraph tele)
        {
            if (CombatWiringSkill == WiringSkill.Naive || rolls == null || rolls.Length == 0) return;
            var run = GameManager.Instance?.Run;
            var cm = CombatManager.Instance;
            var ctx = ItemSystem.PassiveSkills.PassiveSkillManager.Instance?.Context;
            var enemy = cm?.CurrentEnemy;
            if (!HasTactic(run) || cm?.TerminalDeck == null || ctx == null || enemy == null) return;
            if (UltraWirePolicy.IsLoaded && (UltraWirePolicy.Scope & 8) != 0
                && (IsUltraMacroActive || (RlBridge.Local && RlLocalPolicy.IsLoaded))
                && UltraWirePolicy.ShouldActivate(run, enemy.id))
            {
                bool stoch = RlBridge.Local && RlBridge.WireSampleOnly && !RlBridge.LocalGreedy;
                bool rec = RlBridge.Local && RlBridge.WireSampleOnly;
                UseTacticsThisTurnUltra(rolls, ref tele, run, cm, ctx, enemy, stoch, rec);
                return;
            }
            bool boss = BossIds.IsBoss(enemy.id);
            bool head = cm.CurrentCombatTurn <= 1;
            var own = run.ownedConsumables;

            // ---- 規則 ----
            if (boss || MapSystem.MapManager.Instance?.CurrentNode?.EffectiveType.ToEnemyKind() == EnemyKind.Elite)
            {
                for (int g = 0; g < 2 && own.Contains(ItemIds.TacticAcid) && ctx.enemyDefense >= TacticAcidMinDefense; g++)
                {
                    if (UseTactic(run, ItemIds.TacticAcid)) tele.enemyDefense = ctx.enemyDefense;
                    else break;
                }
            }
            if (boss && own.Contains(ItemIds.TacticSand)
                && Escalation.EffectiveStage(Math.Max(1, ctx.currentTurn - (int)ctx.GetAccumulated(CombatManager.CoolantDelayKey))) >= TacticSandMinStage)
                UseTactic(run, ItemIds.TacticSand);
            if (boss && head && own.Contains(ItemIds.TacticMercury))
            {
                var dk = cm.TerminalDeck; int best = -1; float bw = float.NegativeInfinity;
                for (int s = dk.permanent.Count; s < dk.board.Count; s++)
                {
                    if (dk.state.IsStopped(s)) continue;
                    float w = TargetWorth(TerminalCards.Get(dk.board[s]), run);
                    if (w > bw) { bw = w; best = s; }
                }
                if (best >= 0) UseTactic(run, ItemIds.TacticMercury, best);
            }
            if (boss && own.Contains(ItemIds.TacticChisel) && Consumables.CanUse(run, ItemIds.TacticChisel) && ChiselBreaksIntoHeavy(rolls, tele, enemy))
            {
                int g0 = tele.downGauge, gm0 = tele.downGaugeMax;
                if (UseTactic(run, ItemIds.TacticChisel) && cm.EnemyHP > 0 && gm0 > 0 && g0 + CombatManager.ChiselGauge < gm0)
                    tele.downGauge = g0 + CombatManager.ChiselGauge;
            }

            // ---- 比べて使う (1 ターン 1 つ) ----
            bool oil = own.Contains(ItemIds.TacticOil) && Consumables.CanUse(run, ItemIds.TacticOil);
            bool orb = own.Contains(ItemIds.TacticOrb) && Consumables.CanUse(run, ItemIds.TacticOrb);
            bool needle = own.Contains(ItemIds.TacticNeedle) && Consumables.CanUse(run, ItemIds.TacticNeedle);
            bool swap = own.Contains(ItemIds.TacticSwap) && Consumables.CanUse(run, ItemIds.TacticSwap);
            if (!oil && !orb && !needle && !swap) return;
            var ev = PrepareDeckEval(rolls, tele);
            var dice = (int[])rolls.Clone(); Array.Sort(dice);      // BestDeckUtilityOver は昇順の出目を取る
            float baseU = BestDeckUtilityOver(in ev.st, ev.board, dice, in ev.env, ev.deck.state, in ev);
            bool decUrgent = ctx.enemyPassivesDisabledTurns <= 0 && ctx.currentBuffs.TryGetValue("decree13th_armed", out float _daT) && _daT > 0f;
            bool urgent = boss || decUrgent || cm.PlayerHP * 2 <= cm.PlayerMaxHP || (tele.enemyAttackValue + tele.secondaryAttackValue) >= cm.PlayerHP;
            float keep = urgent ? 0f : TacticKeepValue(false) * (ev.st.ledger ? 1f : ev.st.wDef);
            string pick = null; float bestGain = keep;
            void Try(string id, float u) { if (u - baseU > bestGain) { bestGain = u - baseU; pick = id; } }
            if (oil) { var s1 = ev.deck.state.Clone(); s1.ignoreCond = true; Try(ItemIds.TacticOil, BestDeckUtilityOver(in ev.st, ev.board, dice, in ev.env, s1, in ev)); }
            if (orb) { var s2 = ev.deck.state.Clone(); s2.doubleAll = true; Try(ItemIds.TacticOrb, BestDeckUtilityOver(in ev.st, ev.board, dice, in ev.env, s2, in ev)); }
            if (needle) { var ns = ev.st; ns.needleFirst = true; ns.critP1 = 1f; Try(ItemIds.TacticNeedle, BestDeckUtilityOver(in ns, ev.board, dice, in ev.env, ev.deck.state, in ev)); }
            if (swap) Try(ItemIds.TacticSwap, SwapExpectedUtility(in ev, dice, tele));
            if (pick != null) UseTactic(run, pick);
        }

        private static string TacIdOf(int j)
        {
            switch (j)
            {
                case 1: return ItemIds.TacticOil;
                case 2: return ItemIds.TacticAcid;
                case 3: return ItemIds.TacticNeedle;
                case 4: return ItemIds.TacticChisel;
                case 5: return ItemIds.TacticSand;
                case 6: return ItemIds.TacticOrb;
                case 7: return ItemIds.TacticMercury;
                default: return null;
            }
        }

        private static int CountCons(List<string> own, string id)
        {
            if (own == null) return 0;
            int n = 0;
            for (int i = 0; i < own.Count; i++) if (own[i] == id) n++;
            return n;
        }

        private static bool HasUnvisitedRevealedShop()
        {
            var map = MapSystem.MapManager.Instance?.CurrentMap;
            if (map != null)
                foreach (var n in map.GetAllNodes())
                    if (!n.activated && n.revealed && n.EffectiveType == MapSystem.TileType.Shop && !n.isFalseMerchant) return true;
            return false;
        }

        private static float TacGainAt(int j, float g1, float g2, float g3, float g4, float g5, float g6, float g7)
            => j == 1 ? g1 : j == 2 ? g2 : j == 3 ? g3 : j == 4 ? g4 : j == 5 ? g5 : j == 6 ? g6 : g7;

        private void UseTacticsThisTurnUltra(int[] rolls, ref MutualTurnTelegraph tele,
            RunState run, CombatManager cm, ItemSystem.PassiveSkills.CombatContext ctx, EnemyData enemy,
            bool stochastic, bool recordTraj)
        {
            var own = run.ownedConsumables;
            bool boss = BossIds.IsBoss(enemy.id);
            bool isVesca = enemy.id.StartsWith(BossIds.Layer7Prefix, StringComparison.Ordinal);
            bool head = cm.CurrentCombatTurn <= 1;
            bool isElite = MapSystem.MapManager.Instance?.CurrentNode?.EffectiveType.ToEnemyKind() == EnemyKind.Elite;
            bool shopAhead = HasUnvisitedRevealedShop();
            float keepVal = boss ? 0f : TacticKeepValue(false);
            int acidUsed = 0;
            bool sandUsed = false, mercUsed = false, chiselUsed = false, compUsed = false;

            var candIds = new List<int>(8);
            var cands = new List<float[]>(8);
            var candKind = new int[8];

            for (int tacIter = 0; tacIter < 4; tacIter++)
            {
                if (cm.EnemyHP <= 0) break;
                var dk = cm.TerminalDeck;
                if (dk == null) break;

                int cnt1 = CountCons(own, ItemIds.TacticOil);
                int cnt2 = CountCons(own, ItemIds.TacticAcid);
                int cnt3 = CountCons(own, ItemIds.TacticNeedle);
                int cnt4 = CountCons(own, ItemIds.TacticChisel);
                int cnt5 = CountCons(own, ItemIds.TacticSand);
                int cnt6 = CountCons(own, ItemIds.TacticOrb);
                int cnt7 = CountCons(own, ItemIds.TacticMercury);

                bool u1 = cnt1 > 0 && !dk.state.ignoreCond;
                bool u2 = cnt2 > 0;
                bool u3 = cnt3 > 0 && ctx.GetAccumulated(CombatManager.TacticNeedleKey) <= 0f;
                bool u4 = cnt4 > 0 && cm.EnemyHP > 0;
                bool u5 = cnt5 > 0;
                bool u6 = cnt6 > 0 && !dk.state.doubleAll;
                bool u7 = cnt7 > 0 && dk.hand.Count > 0;
                if (!u1 && !u2 && !u3 && !u4 && !u5 && !u6 && !u7) break;

                var ev = PrepareDeckEval(rolls, tele);
                UltraWirePolicy.BuildState(in ev.env, ev.deck, run.Depth, rolls,
                    ev.st.critP, ev.st.eDefNow, ev.st.myPen, boss, isVesca, cm.CurrentCombatTurn,
                    ev.st.enemyDown, ev.st.downGauge, ev.st.downGaugeMax, ev.st.downToHeavy, ev.st.downHeavyAtk, ev.st.dFull,
                    UltraWirePolicy.StateBuffer);

                int bestMercSlot = -1;
                float bestMercWorth = float.NegativeInfinity;
                if (u7)
                {
                    for (int s = dk.permanent.Count; s < dk.board.Count; s++)
                    {
                        if (dk.state.IsStopped(s)) continue;
                        float w = TargetWorth(TerminalCards.Get(dk.board[s]), run);
                        if (w > bestMercWorth) { bestMercWorth = w; bestMercSlot = s; }
                    }
                }

                float g1 = 0f, g2 = 0f, g3 = 0f, g4 = 0f, g5 = 0f, g6 = 0f, g7 = 0f;
                if (u1 || u3 || u6)
                {
                    var dice = (int[])rolls.Clone();
                    Array.Sort(dice);
                    float baseU = BestDeckUtilityOver(in ev.st, ev.board, dice, in ev.env, ev.deck.state, in ev);
                    if (u1) { var s1 = ev.deck.state.Clone(); s1.ignoreCond = true; g1 = BestDeckUtilityOver(in ev.st, ev.board, dice, in ev.env, s1, in ev) - baseU; }
                    if (u6) { var s2 = ev.deck.state.Clone(); s2.doubleAll = true; g6 = BestDeckUtilityOver(in ev.st, ev.board, dice, in ev.env, s2, in ev) - baseU; }
                    if (u3) { var ns = ev.st; ns.needleFirst = true; ns.critP1 = 1f; g3 = BestDeckUtilityOver(in ns, ev.board, dice, in ev.env, ev.deck.state, in ev) - baseU; }
                }

                bool acidRule = false, sandRule = false, mercRule = false, chiselBrk = false;
                if (u2)
                {
                    int eDef = ctx.enemyDefense;
                    int defCut = eDef > Consumables.AcidDefenseCut ? Consumables.AcidDefenseCut : (eDef > 0 ? eDef : 0);
                    acidRule = (boss || isElite) && eDef >= TacticAcidMinDefense;
                    g2 = defCut <= 0 ? 0f : (float)(defCut + (acidRule ? 6 : 0));
                }
                if (u5)
                {
                    int escT = Math.Max(1, ctx.currentTurn - (int)ctx.GetAccumulated(CombatManager.CoolantDelayKey));
                    int effSt = Escalation.EffectiveStage(escT);
                    sandRule = boss && effSt >= TacticSandMinStage;
                    g5 = (float)((effSt > 0 ? effSt : 0) * 3 + 2 + (sandRule ? 6 : 0));
                }
                if (u7)
                {
                    mercRule = boss && head && bestMercSlot >= 0;
                    float mw = bestMercSlot >= 0 && bestMercWorth > 0f ? bestMercWorth : 0f;
                    g7 = (2f * mw) + (mercRule ? 8f : 0f);
                }
                if (u4)
                {
                    chiselBrk = boss && ChiselBreaksIntoHeavy(rolls, tele, enemy);
                    g4 = chiselBrk ? 16f : (cm.EnemyHP <= Consumables.ChiselDamage ? 12f : 4f);
                }

                bool decUrgent = ctx.enemyPassivesDisabledTurns <= 0 && ctx.currentBuffs.TryGetValue("decree13th_armed", out float _daT) && _daT > 0f;
                bool urgent = boss || decUrgent || cm.PlayerHP * 2 <= cm.PlayerMaxHP || (tele.enemyAttackValue + tele.secondaryAttackValue) >= cm.PlayerHP;
                float effKeep = urgent ? 0f : keepVal;

                int supAct = -1;
                if (u2 && acidUsed < 2 && acidRule) supAct = 2;
                else if (u5 && !sandUsed && sandRule) supAct = 5;
                else if (u7 && !mercUsed && mercRule) supAct = 7;
                else if (u4 && !chiselUsed && chiselBrk) supAct = 4;
                else if (!compUsed)
                {
                    float bestG = effKeep; int cp = -1;
                    if (u1 && g1 > bestG) { bestG = g1; cp = 1; }
                    if (u6 && g6 > bestG) { bestG = g6; cp = 6; }
                    if (u3 && g3 > bestG) { bestG = g3; cp = 3; }
                    supAct = cp;
                }

                float supAdv = supAct < 0 ? 0f : (TacGainAt(supAct, g1, g2, g3, g4, g5, g6, g7) - effKeep);
                candIds.Clear();
                cands.Clear();
                int nc = 0;
                int mhp = cm.PlayerMaxHP;

                if (supAct < 0)
                {
                    var cf = UltraWirePolicy.CandBuffer(nc);
                    UltraWirePolicy.BuildTacticCand(mhp, nc, true, keepVal, 0f, 0f, supAdv, 0, boss, isElite, shopAhead, cf);
                    candKind[nc] = -1;
                    candIds.Add(UltraWirePolicy.TokHoldTactic);
                    cands.Add(cf);
                    nc++;
                }
                else
                {
                    float sg = TacGainAt(supAct, g1, g2, g3, g4, g5, g6, g7);
                    int sCnt = supAct == 1 ? cnt1 : supAct == 2 ? cnt2 : supAct == 3 ? cnt3 : supAct == 4 ? cnt4 : supAct == 5 ? cnt5 : supAct == 6 ? cnt6 : cnt7;
                    var cf0 = UltraWirePolicy.CandBuffer(nc);
                    UltraWirePolicy.BuildTacticCand(mhp, nc, false, keepVal, sg, supAdv, supAdv, sCnt, boss, isElite, shopAhead, cf0);
                    candKind[nc] = supAct;
                    candIds.Add(UltraMacroPolicy.ConsumableIndex(TacIdOf(supAct)));
                    cands.Add(cf0);
                    nc++;

                    var cfH = UltraWirePolicy.CandBuffer(nc);
                    UltraWirePolicy.BuildTacticCand(mhp, nc, true, keepVal, 0f, 0f, supAdv, 0, boss, isElite, shopAhead, cfH);
                    candKind[nc] = -1;
                    candIds.Add(UltraWirePolicy.TokHoldTactic);
                    cands.Add(cfH);
                    nc++;
                }

                for (int j = 1; j <= 7; j++)
                {
                    if (j == supAct) continue;
                    bool uj = j == 1 ? u1 : j == 2 ? u2 : j == 3 ? u3 : j == 4 ? u4 : j == 5 ? u5 : j == 6 ? u6 : u7;
                    if (!uj) continue;
                    float gj = TacGainAt(j, g1, g2, g3, g4, g5, g6, g7);
                    float na = gj - effKeep;
                    int cj = j == 1 ? cnt1 : j == 2 ? cnt2 : j == 3 ? cnt3 : j == 4 ? cnt4 : j == 5 ? cnt5 : j == 6 ? cnt6 : cnt7;
                    var cfJ = UltraWirePolicy.CandBuffer(nc);
                    UltraWirePolicy.BuildTacticCand(mhp, nc, false, keepVal, gj, na, supAdv, cj, boss, isElite, shopAhead, cfJ);
                    candKind[nc] = j;
                    candIds.Add(UltraMacroPolicy.ConsumableIndex(TacIdOf(j)));
                    cands.Add(cfJ);
                    nc++;
                }

                var owned = UltraWirePolicy.CombatOwnedIds(run);
                int pick = UltraWirePolicy.PickAndRecord(owned, candIds, cands, nc,
                    cm.RunCombatSequence, cm.CurrentCombatTurn, stochastic, recordTraj, 10 + tacIter);
                int pickedJ = candKind[pick];
                if (pickedJ < 0) break;

                if (pickedJ == 2)
                {
                    if (!UseTactic(run, ItemIds.TacticAcid)) break;
                    tele.enemyDefense = ctx.enemyDefense;
                    acidUsed++;
                }
                else if (pickedJ == 4)
                {
                    int g0 = tele.downGauge, gm0 = tele.downGaugeMax;
                    if (!UseTactic(run, ItemIds.TacticChisel)) break;
                    chiselUsed = true;
                    if (cm.EnemyHP > 0 && gm0 > 0 && g0 + CombatManager.ChiselGauge < gm0)
                        tele.downGauge = g0 + CombatManager.ChiselGauge;
                }
                else if (pickedJ == 7)
                {
                    if (!UseTactic(run, ItemIds.TacticMercury, bestMercSlot)) break;
                    mercUsed = true;
                }
                else
                {
                    if (!UseTactic(run, TacIdOf(pickedJ))) break;
                    if (pickedJ == 5) sandUsed = true;
                    else compUsed = true;
                }
            }
        }

        /// <summary>風替わりの羽根を使った後の最良の効用の期待値 (手札を捨て札へ送り、 同じ枚数を引き直す・本体 <see cref="TerminalDeckState.SwapHand"/> と同じ順・写しで引く)。
        /// shortcut: 切り直しの時の山札の規則 (BeforeShuffle の引く枚数の上乗せ・采配の品) は見ない。 采配の品で差が出るなら SampleNextBoard と同じく BeforeShuffle を写しに掛ける。</summary>
        private float SwapExpectedUtility(in DeckEval ev, int[] dice, MutualTurnTelegraph tele)
        {
            var dk = ev.deck;
            int seed;
            unchecked
            {
                int h = _deckLaRunSeed * 1103515245 + 0x5A9;
                h = h * 31 + tele.turn; h = h * 31 + ev.st.enemyHp; h = h * 31 + ev.st.myHp;
                foreach (int r in dice) h = h * 31 + r;
                seed = h & 0x7FFFFFFF;
            }
            var rng = new System.Random(seed);
            double acc = 0;
            for (int j = 0; j < TacticSwapSamples; j++)
            {
                var draw = new List<string>(dk.draw);
                var discard = new List<string>(dk.discard); discard.AddRange(dk.hand);
                var perm = new List<string>(dk.permanent); var hand = new List<string>();
                int guard = 0;
                while (hand.Count < dk.hand.Count && guard++ < 64)
                {
                    if (draw.Count == 0) { if (discard.Count == 0) break; draw.AddRange(discard); discard.Clear(); }
                    int i = rng.Next(draw.Count);
                    var id = draw[i]; draw[i] = draw[draw.Count - 1]; draw.RemoveAt(draw.Count - 1);
                    var d = TerminalCards.Get(id);
                    if (d != null && d.permanent) perm.Add(id); else hand.Add(id);
                }
                var nb = new List<string>(perm.Count + hand.Count); nb.AddRange(perm); nb.AddRange(hand);
                var st = dk.state.Clone();
                if (st.stopped != null)      // 本体の RebuildBoard(perm0, 0): 止まった印は前からある常設の分だけ残る
                {
                    var sp = new bool[nb.Count];
                    for (int p = 0; p < dk.permanent.Count && p < st.stopped.Length; p++) sp[p] = st.stopped[p];
                    st.stopped = sp;
                }
                acc += BestDeckUtilityOver(in ev.st, nb, dice, in ev.env, st, in ev);
            }
            return (float)(acc / TacticSwapSamples);
        }

        /// <summary>瞬光ランタンの規則: 鑿の削り (通常攻撃として目盛りを見る) だけで目盛りが割れ、 次のターン (ダウンのターン) が大技のチャージか大技のターンで、
        /// 何もしなくても次がダウンではなく、 今ターンの最良の挿し方の主攻撃では割れない時。 割れ方は本体と同じ規則 (<see cref="DownForecast"/> → BossDown.ForecastTurn)。</summary>
        private bool ChiselBreaksIntoHeavy(int[] rolls, MutualTurnTelegraph tele, EnemyData enemy)
        {
            if (enemy.heavyPeriod <= 0) return false;
            // 割る時を選ぶ規則 (2026-11-26): 次のターンが大ダウンになる時だけ (= 今がチャージ)。 BOT が規則を知らない腕は旧い条件のまま
            if (BotDownRule == DownCancelRule.Instant)
            {
                // 割った瞬間に効く規則 (2026-11-26): 大技ターン (toH==0)、またはチャージ以外の危険被弾ターン (被弾>=HP半分 or 処刑発動中)
                int toH = Escalation.TurnsToHeavy(enemy, tele.turn);
                int myHpNow = CombatManager.Instance?.PlayerHP ?? 1;
                bool dangerous = (tele.enemyAttackValue + tele.secondaryAttackValue) * 2 >= myHpNow || tele.executeArmed;
                if (toH != 0 && !(toH != 1 && dangerous)) return false;
            }
            else if (BotDownRule == DownCancelRule.Timed
                ? CombatManager.DownKindAt(enemy, tele.turn + 1, Escalation.HeavyHpRatio, false, false, BotDownRule) != DownKind.Big || Escalation.TurnsToHeavy(enemy, tele.turn + 1) != 0
                : !BossDown.IsChargeOrClimax(Escalation.TurnsToHeavy(enemy, tele.turn + 1))) return false;
            var ev = PrepareDeckEval(rolls, tele);
            var st = ev.st;
            if (st.downGaugeMax > 0)
            {
                // [2026-11-26 拡張] 混乱ゲージ: 選ぶ配線だけでは満ちないが、 瞬光ランタン + 選ぶ配線で満ちる (またはランタン単体で満ちる) 時に使う
                if (st.enemyDown) return false;
                var wg = ChooseDeckWiring(rolls, tele, out _, out _);
                if (wg == null) return st.downGauge + CombatManager.ChiselGauge >= st.downGaugeMax;
                EvalDeckWiring(in ev, rolls, wg, out var og, out _, out _);
                return st.downGauge + og.gaugePips < st.downGaugeMax
                    && st.downGauge + CombatManager.ChiselGauge + og.gaugePips >= st.downGaugeMax;
            }
            if (st.downNotches == null || DownForecast(in st, st.enemyHp, 0, 0).nextDown) return false;
            int chisel = BossDown.ApplyTaken(Consumables.ChiselDamage, DownTakesMul(st.enemyDown, st.enemyDownWeak));
            if (chisel >= st.enemyHp) return true;      // 鑿で倒せる
            if (DownForecast(in st, st.enemyHp, chisel, chisel).fullAdded <= 0) return false;
            var w = ChooseDeckWiring(rolls, tele, out _, out _);
            if (w == null) return true;
            EvalDeckWiring(in ev, rolls, w, out var outc, out _, out _);
            return !DownForecast(in st, st.enemyHp, outc.mainDmg, Math.Min(outc.effDmg, st.enemyHp)).nextDown;
        }
    }
}
