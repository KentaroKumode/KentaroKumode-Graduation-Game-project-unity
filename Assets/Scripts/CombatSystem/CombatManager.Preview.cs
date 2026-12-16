using System;
using System.Collections.Generic;
using UnityEngine;
using ItemSystem.PassiveSkills;
using ItemSystem.PassiveSkills.Effects;
using ItemSystem.PassiveSkills.Keywords;

namespace CombatSystem
{
    /// <summary>敵被ダメ予測のドライラン実行中フラグとフック。
    /// 実行中は実戦闘の HP・計装・実績・ログ・乱数・山札・Run 状態を一切変更しない。</summary>
    internal static class CombatPreview
    {
        internal static bool Active;
        internal static TerminalOutcome OutcomeOverride;
        internal static Action<int> OnPreviewBurst;
        internal static Action<int> OnPreviewBossGauge;
    }

    /// <summary>現在の配線見込みに対する自機側の確定回復・被ダメ・軽減予測 (役〈守り〉〈癒し〉・端子・シールド・瘴気の外套・烈炎込み)。</summary>
    public struct PlayerTurnPreview
    {
        /// <summary>敵攻撃前の確定回復量 (端子回復 + 役〈癒し〉 + 確定吸血、回復阻害・HP 上限を反映した純回復量)。</summary>
        public int preHitHeal;
        /// <summary>端子の自傷ダメージ (〈諸刃の剣〉等)。</summary>
        public int selfDamage;
        /// <summary>敵攻撃直前の見込み HP (現在 HP + preHitHeal - selfDamage、下限 1 / 上限 maxHP)。</summary>
        public int preHitHp;
        /// <summary>敵攻撃の元の合計脅威値 (弱体・煙幕反映後の主攻撃 + 軽減不可烈炎 + 固定被ダメ。ダウン/チャージ/行動不能時は 0)。</summary>
        public int rawIncoming;
        /// <summary>ブロック・シールド・役〈守り〉・被ダメ軽減・無敵等をすべて通した最終被ダメージ見込み (0 以上)。</summary>
        public int netIncoming;
        /// <summary>軽減した量 (rawIncoming - netIncoming、HP バーの防御被膜幅に使用)。</summary>
        public int mitigated;
        /// <summary>敵攻撃直前のシールド見込み。</summary>
        public int shieldBeforeHit;
        /// <summary>敵攻撃後の見込み HP (max(0, preHitHp - netIncoming))。</summary>
        public int hpAfter;
        /// <summary>役〈守り〉＋端子被ダメ軽減＋〈瘴気の外套〉の合算軽減率 (%)。</summary>
        public int guardCutPct;
        /// <summary>予測が有効か。</summary>
        public bool valid;
    }

    /// <summary>現在の配線見込みに対する敵への確定削れ予測 (案 A: 確定下限)。
    /// <para>確率会心 (1–99%)・確率回避は発動しない下限側で計算するため、致死に見えるバーが会心外れで裏切ることを防ぐ。</para></summary>
    public struct EnemyDamagePreview
    {
        /// <summary>このターンのプレイヤー攻撃フェーズで敵シールドに吸われる確定量。</summary>
        public int shieldCut;
        /// <summary>実 HP (<see cref="CombatManager.EnemyHP"/>) に対する確定削れ量 (シールド吸収・半減・防御・倍率・確定会心・爆発・援護・出血・起爆・役・処刑・鋼の皮膚/天与の才クランプ込み)。</summary>
        public int hpCut;
        /// <summary>プレイヤー攻撃フェーズ終了時点の予測残り敵 HP。</summary>
        public int enemyHpAfter;
        /// <summary>予測が有効か。</summary>
        public bool valid;
        /// <summary>内訳 (テスト・診断用)。</summary>
        public int mainDmg, heatDmg, supportDmg, fixedDmg, bleedDmg, yachtDmg, pendingDmg;
        /// <summary>自機側の回復・防御・被ダメ見込み (同一ドライランから算出)。</summary>
        public PlayerTurnPreview player;
        /// <summary>シールド削れ + HP 削れの合計。</summary>
        public int TotalCut => shieldCut + hpCut;
    }

    /// <summary>CombatManager: 副作用ゼロの敵ダメージ予測 (案 A: 確定下限・キャッシュ前提)。</summary>
    public partial class CombatManager
    {
        /// <summary>指定した配線見込み <paramref name="term"/> で敵に与えられる確定ダメージ (シールド吸収 + HP 削れ) を副作用ゼロで計算する。
        /// 複製した <see cref="CombatContext"/> 上で実戦闘と同一の式・武器家系・秘宝・役・敵軽減パッシブ・臨界・援護・毒起爆・出血・踏みとどまりを通す。
        /// 乱数 (<see cref="GameLoop.GameRng"/>) は一切消費せず、確率会心 (0 &lt; p &lt; 1) は非会心側で評価する (案 A)。</summary>
        public EnemyDamagePreview PreviewEnemyDamage(
            CombatContext liveCtx,
            TerminalOutcome term,
            in TerminalEnv env,
            int[] playerDice,
            int[] playerFaceIdx)
        {
            var prev = default(EnemyDamagePreview);
            if (liveCtx == null || term == null || !isCombatActive || enemyHP <= 0) return prev;

            var psm = PassiveSkillManager.Instance;
            if (psm == null) return prev;

            var run = GameLoop.GameManager.Instance?.Run;
            var simCtx = liveCtx.CloneForPreview();
            int simHp = enemyHP;
            int simMaxHp = currentEnemy != null ? currentEnemy.maxHP : Math.Max(1, simCtx.enemyMaxHP);
            simCtx.enemyCurrentHP = simHp;
            simCtx.accumulatedValues[Kw.ResolvingKey] = 1f;

            int simShield0 = Math.Max(0, simCtx.vescaShield);
            bool simSteelUsed = metaLethalSurviveUsed;

            // BossDown 静的状態・ログフィルタ・CombatPreview フックを退避し、finally で必ず原状回復する
            bool savedActive = BossDown.ActiveNow;
            bool savedStagger = BossDown.StaggerNow;
            bool savedTakenMul = BossDown.TakenMulNow;
            int savedTakenBonus = BossDown.TakenBonusPctNow;
            int savedExtraNotches = BossDown.ExtraNotchesNow;

            bool prevPreview = CombatPreview.Active;
            var prevOverride = CombatPreview.OutcomeOverride;
            var prevBurst = CombatPreview.OnPreviewBurst;
            var prevGauge = CombatPreview.OnPreviewBossGauge;
            var prevFilter = Debug.unityLogger.filterLogType;
            bool prevLogEnabled = Debug.unityLogger.logEnabled;

            CombatContext origPsmCtx = psm.SwapContextForPreview(simCtx);

            int simGauge = _down.gauge;
            int simGaugeMax = _down.gaugeMax;
            float simGaugeGrowth = _down.gaugeGrowth;
            bool simGaugeFullThisTurn = _gaugeFullTurn == simCtx.currentTurn;
            bool simCrushUsed = _crushTurn == simCtx.currentTurn;

            int heatAcc = 0;

            void HandlePreviewBossGauge(int add)
            {
                if (!_down.Enabled || currentEnemy == null || simHp <= 0 || add <= 0) return;
                if (_gaugeLate) return;
                if (_down.downNow && !_down.downWeakNow) return;
                simGauge += add;
                if (simGauge < simGaugeMax) return;
                simGauge = 0;
                simGaugeMax = BossDown.GrownMax(simGaugeMax, simGaugeGrowth);
                simGaugeFullThisTurn = true;

                TurnsToClimaxAt(currentEnemy, simCtx.currentTurn, Escalation.HeavyHpRatio, out int h, out int g, out int o);
                var kind = BossDown.ClassifyInstant(h, g, o);
                if (kind == DownKind.Resisted) return;

                if (kind == DownKind.Stagger)
                {
                    BossDown.StaggerNow = true;
                    if (simCtx.poisonDownDouble)
                    {
                        BossDown.TakenMulNow = true;
                        if (!simCtx.poisonTurnStartDoubled && simCtx.poisonTurnStartTickDmg > 0)
                        {
                            simCtx.poisonTurnStartDoubled = true;
                            Kw.DamageEnemy(simCtx, simCtx.poisonTurnStartTickDmg);
                        }
                    }
                }
                simCtx.accumulatedValues[Kw.BossDownCrackKey] = 0f;
                Kw.Raise(simCtx, PassiveSkillTrigger.OnBossDown, 1);
            }

            void HandlePreviewBurst(int landed)
            {
                if (landed <= 0 || simHp <= 0) return;
                int dmg = EnemyDamage.ProbePassive(landed);
                int dealt = ApplyPreviewNonMain(ref simHp, dmg, simCtx);
                heatAcc += dealt;
            }

            try
            {
                CombatPreview.Active = true;
                CombatPreview.OutcomeOverride = term;
                CombatPreview.OnPreviewBurst = HandlePreviewBurst;
                CombatPreview.OnPreviewBossGauge = HandlePreviewBossGauge;
                if (prevLogEnabled) Debug.unityLogger.filterLogType = LogType.Error;

                // 0. 振り直し判断中 (TurnPauseKind.Reroll) は ProcessPostRoll がまだ走っていない。
                //    複製コンテキスト上で OnRoll / OnPostRoll を先取り実行し、配線確定時と一致させる。
                int[] simDice = playerDice != null ? (int[])playerDice.Clone() : Array.Empty<int>();
                int[] simFaceIdx = playerFaceIdx != null ? (int[])playerFaceIdx.Clone() : null;
                if (IsAwaitingDecision && _pause.kind == TurnPauseKind.Reroll)
                {
                    int[] simEnemyDice = _pause.tele.enemyDice != null
                        ? (int[])_pause.tele.enemyDice.Clone()
                        : (_enemyDiceNow != null ? (int[])_enemyDiceNow.Clone() : Array.Empty<int>());
                    simCtx.playerDice = simDice;
                    simCtx.enemyDice = simEnemyDice;
                    simCtx.playerDiceFaceIdx = simFaceIdx;
                    EventSystem.TimedEffects.TimedEffectManager.OnRoll(simCtx, run, this);
                    ItemSystem.PassiveItems.PassiveItemManager.OnRoll(simCtx, run, this);
                    psm.PreviewProcessPostRoll(simDice, simEnemyDice);
                    psm.FireEnemyTrigger(PassiveSkillTrigger.OnPostRoll);
                }

                // 1. 逆巻きの賽: Escalation.StageOffset を変更せずにこのターンの最終与ダメ% を計算
                if (GameLoop.EquippedDie.IdOf(run) == GameLoop.DieIds.Rewind)
                {
                    int escTurn = EscalationTurn(simCtx);
                    int sNow = Escalation.EffectiveStage(escTurn);
                    int sAfter = (term.attackDice >= DiePassives.RewindNeed && sNow > Escalation.MinStage) ? sNow - 1 : sNow;
                    simCtx.accumulatedValues[DiePassives.RewindFinalPctKey] = sAfter < 0
                        ? (float)Math.Round(Escalation.NegativeStageBuff(-sAfter) * 100f)
                        : 0f;
                }

                // 2. ApplyTerminalOutcome の複製版 (term 自体は一切書き換えない)
                float termDamageMul = term.damageMul;
                int enemyAtkValue = env.enemyAttack;
                int previewTermBlockAdd = term.blockAdd;

                if (term.rebooted.Count > 0)
                {
                    simCtx.accumulatedValues[ChargeCore.RebootsBattleKey] = simCtx.GetAccumulated(ChargeCore.RebootsBattleKey) + term.rebooted.Count;
                    int prevTurnReb = (int)simCtx.GetAccumulated(ChargeCore.RebootsTurnNumKey) == simCtx.currentTurn
                        ? (int)simCtx.GetAccumulated(ChargeCore.RebootsTurnKey) : 0;
                    simCtx.accumulatedValues[ChargeCore.RebootsTurnNumKey] = simCtx.currentTurn;
                    simCtx.accumulatedValues[ChargeCore.RebootsTurnKey] = prevTurnReb + term.rebooted.Count;
                    ScorchedWire.OnReboot(simCtx, term.rebooted.Count);
                }
                for (int i = 0; i < term.chargePays.Count; i++)
                {
                    int pay = term.chargePays[i];
                    simCtx.ConsumeCharge(Math.Min(pay, simCtx.GetCharge()));
                }
                if (term.takenFlatCut > 0) simCtx.playerFlatDamageReduction += term.takenFlatCut;
                if (term.chargeCapAdd > 0) simCtx.chargeCapBonus += term.chargeCapAdd;
                if (term.chargeFill) simCtx.AddCharge(simCtx.ChargeCap);
                int simPlayerStartHp = Math.Max(0, playerHP);
                int simPlayerMaxHp = Math.Max(1, playerMaxHP);
                simCtx.playerCurrentHP = simPlayerStartHp;
                simCtx.playerMaxHP = simPlayerMaxHp;
                int simHealAcc = 0;

                int overheal = term.overhealToShield > 0
                    ? Math.Max(0, term.overhealToShield - Math.Max(0, simCtx.playerMaxHP - simCtx.playerCurrentHP))
                    : 0;
                if (term.heal > 0)
                {
                    int eff = PreviewEffectiveHeal(simCtx, term.heal);
                    int gained = Math.Min(Math.Max(0, simCtx.playerMaxHP - simCtx.playerCurrentHP), eff);
                    simCtx.playerCurrentHP += gained;
                    simHealAcc += gained;
                }
                if (overheal > 0) simCtx.consShield += overheal;
                if (term.selfDamage > 0) simCtx.playerCurrentHP = Math.Max(1, simCtx.playerCurrentHP - term.selfDamage);
                if (term.shieldSpend > 0) Kw.SpendShield(simCtx, term.shieldSpend);
                if (term.shield > 0) simCtx.consShield += term.shield;
                if (term.poison > 0) Rw.Poison(simCtx, term.poison);

                // 臨界: 配線一括加算 + 爆発 + 赤熱
                Kw.AddWiredHeat(simCtx, term);

                // 援護: 配線フェーズの発射を simCtx.supportState 上で解決
                int supportAcc = PreviewApplyWiredSupport(simCtx, term, psm, ref simHp, simMaxHp, ref simSteelUsed, ref previewTermBlockAdd, out bool wiredSmokeTriggered);

                if (term.ignoreDefense) simCtx.playerArmorPen += DefenseFormula.IgnoreAll;
                if (term.armorPen > 0) simCtx.playerArmorPen += term.armorPen;
                if (term.forceCrit) simCtx.forceCritical = true;
                if (term.critMultAdd > 0f) simCtx.criticalMultiplier += term.critMultAdd;
                if (term.outgoingPctAdd > 0f) simCtx.AddOutgoingPct(term.outgoingPctAdd);
                if (term.bossGaugeAdd > 0) HandlePreviewBossGauge(term.bossGaugeAdd);
                if (term.enemyAttackMul < 1f)
                    enemyAtkValue = Math.Max(0, Mathf.RoundToInt(enemyAtkValue * term.enemyAttackMul));
                if (wiredSmokeTriggered)
                {
                    float smokeMul = (100 - SupportCore.SmokeCutPctFor(Escalation.IsHeavyTurn(currentEnemy, simCtx.currentTurn))) / 100f;
                    enemyAtkValue = Math.Max(0, Mathf.RoundToInt(enemyAtkValue * smokeMul));
                }

                // 混乱ゲージ: 攻撃に挿した止まった面の数字
                if (_down.Enabled)
                {
                    int pips = GaugePips(term, NativeDice(simCtx, simDice));
                    if (pips > 0) HandlePreviewBossGauge(pips);
                }

                // 端子の出来事 (使い捨て・補助・残した端子・門の調律 Deck)
                if (_deck != null)
                {
                    int dispCount = 0;
                    var kept = _deck.state.kept != null ? new List<string>(_deck.state.kept) : null;
                    for (int i = 0; i < term.fired.Count; i++)
                    {
                        int s = term.fired[i];
                        if (s < 0 || s >= _deck.board.Count) continue;
                        string id = _deck.board[s];
                        var d = TerminalCards.Get(id);
                        if (d == null) continue;
                        int amt = Math.Max(1, i < term.firedSums.Count ? term.firedSums[i] : 0);
                        if (d.disposable) { dispCount++; Kw.Raise(simCtx, PassiveSkillTrigger.OnTerminalDispose, 1); }
                        if (d.kind == TerminalKind.Support && !d.basic) Kw.Raise(simCtx, PassiveSkillTrigger.OnSupportTerminalUse, amt);
                        if (kept != null && s >= _deck.permanent.Count && kept.Remove(id)) Kw.Raise(simCtx, PassiveSkillTrigger.OnKeptTerminalUse, amt);
                    }
                    int gBoon = run?.gateBoon ?? 0;
                    if (GameLoop.GateBoons.RelicKind(gBoon) == GameLoop.GateBoons.KindDeck && dispCount > 0)
                        Kw.DamageEnemy(simCtx, dispCount * GameLoop.GateBoons.DeckCycleDmg(GameLoop.GateBoons.RelicTier(gBoon)));
                }

                // 3. 攻撃・ブロック・充電の集計
                int attackSum = term.attackAdd + term.attackDice * MetaProgression.MetaBuffApplicator.GetAttackTerminalPerDice();
                int blockSum = FinalBlockSum(simCtx, previewTermBlockAdd, term.blockDice, enemyAtkValue, log: false);
                int itemBlockAtWiring = simCtx.itemBlockBonus;
                int simLateSupBlock = 0;
                bool simLateSupSmoke = false;
                if (term.chargeAdd > 0) simCtx.AddCharge(term.chargeAdd);
                simCtx.blockSumThisTurn = blockSum;

                // 4. 役 (副作用ゼロ評価)
                var roleOutcome = new RoleOutcome();
                if (simDice.Length > 0)
                {
                    var formedRoles = new List<RoleKind>(4);
                    YachtRoles.Evaluate(RoleDice(simDice), simFaceIdx, simCtx.equippedFaceTiers, formedRoles);
                    for (int i = 0; i < formedRoles.Count; i++)
                    {
                        var k = formedRoles[i];
                        if ((simCtx.sealedRoleMask & (1 << (int)k)) != 0) continue;
                        YachtRoleEffects.ApplyPreview(k, simCtx, ref roleOutcome);
                        simCtx.firedRolesThisTurn.Add(k);
                        Kw.Raise(simCtx, PassiveSkillTrigger.OnRoleFired, YachtRoles.Strength(k));
                    }
                }
                if (term.takenMul < 1f)
                    roleOutcome.damageTakenCutPct = Mathf.RoundToInt(100f - (100f - roleOutcome.damageTakenCutPct) * term.takenMul);
                if (roleOutcome.healAmount > 0)
                {
                    int missing = Math.Max(0, simCtx.playerMaxHP - simCtx.playerCurrentHP);
                    int eff = PreviewEffectiveHeal(simCtx, roleOutcome.healAmount);
                    int gained = Math.Min(missing, eff);
                    simCtx.playerCurrentHP += gained;
                    simHealAcc += gained;
                    int over = Math.Max(0, roleOutcome.healAmount - missing);
                    if (roleOutcome.healOverflowToShield && over > 0) simCtx.consShield += over;
                }
                if (roleOutcome.shieldAmount > 0) simCtx.consShield += roleOutcome.shieldAmount;
                if (roleOutcome.ignoreEnemyDefense) simCtx.playerArmorPen += DefenseFormula.IgnoreAll;
                else if (roleOutcome.armorPenBonus > 0) simCtx.playerArmorPen += roleOutcome.armorPenBonus;
                if (roleOutcome.bossGaugeAdd > 0) HandlePreviewBossGauge(roleOutcome.bossGaugeAdd);

                // 5. MutualKeys 書き込み & OnWired 発火
                simCtx.accumulatedValues[MutualKeys.AttackDiceCount] = term.attackDice;
                simCtx.accumulatedValues[MutualKeys.BlockDiceCount] = term.blockDice;
                simCtx.accumulatedValues[MutualKeys.ChargeDiceCount] = term.chargeDice;
                simCtx.accumulatedValues[MutualKeys.SpecialDiceCount] = term.supportDice;
                {
                    int atkMax = 0, atkMin = int.MaxValue;
                    var mw = term.kindOfDie;
                    for (int i = 0; i < simDice.Length; i++)
                    {
                        if (mw != null && i < mw.Length && mw[i] == DiceTerminal.Attack)
                        {
                            if (simDice[i] > atkMax) atkMax = simDice[i];
                            if (simDice[i] < atkMin) atkMin = simDice[i];
                        }
                    }
                    simCtx.accumulatedValues[MutualKeys.AttackDiceMin] = atkMin == int.MaxValue ? 0 : atkMin;
                    simCtx.accumulatedValues[MutualKeys.AttackDiceSum] = attackSum;
                    simCtx.accumulatedValues[MutualKeys.AttackDiceMax] = atkMax;
                }
                simCtx.accumulatedValues[MutualKeys.EnemyAtk] = Math.Max(enemyAtkValue, _secondaryAtkThisTurn);
                simCtx.accumulatedValues[MutualKeys.EnemyAtkPreDefense] = 0f;
                simCtx.accumulatedValues[MutualKeys.HpLossFromEnemy] = 0f;
                simCtx.prevTurnEnemyHpLoss = 0;
                simCtx.attackCardCount = term.attackCardCount;
                psm.FireTrigger(PassiveSkillTrigger.OnWired);

                // 6. プレイヤー主攻撃: hitBases 構築 (Turn.cs L1188-1292 と同一)
                simCtx.playerWonRoll = true;
                simCtx.playerLostRoll = false;
                int consAtk = simCtx.consDiceRoll;
                int itemAtk = simCtx.mutualAttackBonus;
                var hitBases = new List<int>(Math.Max(1, term.attackHits.Count + 1));
                attackSum += simCtx.firstHitAttackBonus;
                {
                    int metaPerDie = MetaProgression.MetaBuffApplicator.GetAttackTerminalPerDice();
                    int rest = attackSum;
                    for (int h = 0; h < term.attackHits.Count; h++)
                    {
                        int v = term.attackHits[h] + term.attackHitDice[h] * metaPerDie;
                        hitBases.Add(v);
                        rest -= v;
                    }
                    if (hitBases.Count > 0) hitBases[0] += rest;
                }
                if (simCtx.attackDicePct > 0f && attackSum > 0)
                {
                    for (int h = 0; h < hitBases.Count; h++)
                    {
                        int add = hitBases[h] > 0 ? CombatRules.AttackDiceScaled(hitBases[h], simCtx.attackDicePct) : 0;
                        hitBases[h] += add;
                    }
                }
                {
                    int outside = playerAttackPower + itemAtk + consAtk;
                    for (int h = 0; h < hitBases.Count; h++) hitBases[h] += outside;
                }
                int chainHit = -1;
                {
                    int cb = term.attackDice > 0 ? ChainBlade.HitBase(simCtx, playerAttackPower) : 0;
                    if (cb > 0 && hitBases.Count >= ChainBlade.NeedTerminals)
                    {
                        hitBases.Add(cb);
                        chainHit = hitBases.Count - 1;
                    }
                }
                bool skipAttack = term.attackDice <= 0;
                if (skipAttack)
                {
                    hitBases.Clear();
                    simCtx.attackCardCount = 0;
                    simCtx.pursuitDamage = 0;
                }
                if (simCtx.playerAttackPowerPenalty > 0)
                {
                    for (int h = 0; h < hitBases.Count; h++)
                        hitBases[h] = Math.Max(0, hitBases[h] - simCtx.playerAttackPowerPenalty);
                }
                int atkBase = SumInts(hitBases);
                if (atkBase > 0)
                {
                    for (int h = 0; h < hitBases.Count; h++)
                        hitBases[h] = GameLoop.GateFlaws.ApplyIgnitionCut(run, hitBases[h]);
                }

                simCtx.fixedDamageToEnemy += Kw.TakePendingEnemyDamage(simCtx);

                // 7. 撃ごとのループ (Turn.cs L1299-1424 と同一・案 A 確定下限会心)
                float hitPool = simCtx.outgoingDamageMultiplier;
                float hitCritMul = simCtx.criticalMultiplier;
                float hitCritAdd = simCtx.critRatePctAdd;
                int dealtDmg = 0, dealtFixed = 0;
                var hitDealt = new List<int>(Math.Max(1, hitBases.Count * 2));
                var hitCrit = new List<bool>(Math.Max(1, hitBases.Count * 2));
                var hitFocus = new List<bool>(Math.Max(1, hitBases.Count * 2));
                var hitSpent = new List<int>(Math.Max(1, hitBases.Count * 2));
                var hitRenki = new List<int>(Math.Max(1, hitBases.Count * 2));
                int nHits = Math.Max(1, hitBases.Count);
                simCtx.hitCount = hitBases.Count;

                bool sniper = hitBases.Count == 1 && run?.OwnsPassive(GameLoop.ItemIds.CritSniper) == true;
                bool refire = false;
                int sniperSpent = 0;
                bool bladeDance = hitBases.Count > 0 && BladeDance.Held(run);
                bool echoing = false;
                bool echoAll = bladeDance;

                for (int h = 0; h < nHits; h++)
                {
                    bool isReb = h < hitBases.Count && h < term.attackHitDice.Count && term.attackHitDice[h] == 0 && !refire && !echoing;
                    simCtx.hitIndex = h;
                    simCtx.forceCritThisHit = false;
                    simCtx.critSkipRoll = false;
                    simCtx.isRefireHit = refire;
                    simCtx.isRebootHit = isReb;
                    simCtx.hitCritRateMulAdd = 0f;
                    simCtx.hitIsFocused = false;
                    simCtx.hitFocusSpentRenki = 0;
                    simCtx.hitFinalDamagePct = 0;
                    simCtx.hitOutgoingPct = 0;
                    simCtx.hitIgnoreDefense = h == chainHit;
                    simCtx.hitArmorPen = 0;
                    simCtx.hitFaceMax = CritCore.HitFaceMax(term, simDice, h);
                    simCtx.hitFinalDamagePct += (int)simCtx.GetAccumulated(DiePassives.RewindFinalPctKey);
                    if (bladeDance && h < hitBases.Count) { simCtx.forceCritThisHit = true; simCtx.hitIgnoreDefense = true; }
                    if (h > 0 || refire || echoing)
                    {
                        simCtx.fixedDamageToEnemy = 0;
                        simCtx.outgoingDamageMultiplier = hitPool;
                        simCtx.criticalMultiplier = hitCritMul;
                        simCtx.critRatePctAdd = hitCritAdd;
                    }
                    bool needle = TakeTacticNeedle(simCtx, h, h < hitBases.Count);
                    int needlePen = simCtx.playerArmorPen;
                    if (needle) { simCtx.forceCritThisHit = true; simCtx.playerArmorPen += DefenseFormula.IgnoreAll; }
                    bool oc = term.overclock && h == 0 && h < hitBases.Count && !refire && !echoing;
                    if (refire) simCtx.criticalMultiplier += CritCore.SniperMulAdd(sniperSpent);
                    if (oc) { simCtx.hitFinalDamagePct += ChargeCore.OverclockFinalPct; if (!needle) simCtx.playerArmorPen += DefenseFormula.IgnoreAll; }
                    if (_deck != null && (_deck.state.chargeItems & ChargeItems.Whip) != 0 && isReb)
                        simCtx.hitFinalDamagePct += ChargeCore.WhipFinalPct(term.rebooted.Count);

                    int vetBeforeHit = (int)simCtx.GetAccumulated(VeteranPatch.StkKey);
                    var (d, f, c) = psm.PreviewProcessDamage(h < hitBases.Count ? hitBases[h] : 0, h == 0 ? simCtx.pursuitDamage : 0, playerCritBaseRate);
                    int vetDeltaHit = (int)simCtx.GetAccumulated(VeteranPatch.StkKey) - vetBeforeHit;
                    if (vetDeltaHit > 0)
                    {
                        float vetPoolAdd = vetDeltaHit * VeteranPatch.PctPer;
                        if (hitPool <= 0f) hitPool = 1f;
                        hitPool += vetPoolAdd;
                    }
                    d = PreviewApplyWinDamageModifiers(d, c, psm, simCtx, termDamageMul);
                    if (d > 0 && h < hitBases.Count && h < term.attackHitBleed.Count && term.attackHitBleed[h] > 0)
                        simCtx.AddEnemyBleed(term.attackHitBleed[h]);
                    if (needle || oc) simCtx.playerArmorPen = needlePen;
                    if (d > 0 && h < hitBases.Count) ArmorBreak.OnHit(simCtx);

                    hitDealt.Add(d);
                    hitCrit.Add(c);
                    hitFocus.Add(c && simCtx.hitIsFocused);
                    hitSpent.Add(simCtx.hitFocusSpentRenki);
                    hitRenki.Add(c ? Crit.HitRenki(simCtx) : 0);
                    dealtDmg += d;
                    dealtFixed += f;

                    if (refire) refire = false;
                    else if (echoing) echoing = false;
                    else if (sniper && c && h == 0 && simCtx.hitIsFocused && simCtx.hitFocusSpentRenki >= CritCore.SniperMinSpent)
                    {
                        refire = true;
                        sniperSpent = simCtx.hitFocusSpentRenki;
                        h--;
                    }
                    else if (echoAll && h < hitBases.Count)
                    {
                        echoing = true;
                        h--;
                    }
                }

                if (skipAttack)
                {
                    dealtDmg = 0;
                    hitDealt.Clear(); hitCrit.Clear(); hitFocus.Clear(); hitSpent.Clear(); hitRenki.Clear();
                }

                // 役〈追撃〉
                if (!skipAttack && !simCtx.nullifyPursuitDamage && roleOutcome.extraDamageRatio > 0f)
                {
                    int basis = dealtDmg + dealtFixed;
                    if (basis > 0)
                    {
                        int add = Mathf.Max(1, Mathf.RoundToInt(basis * roleOutcome.extraDamageRatio));
                        if (roleOutcome.extraDamageTrue) dealtFixed += add;
                        else dealtDmg += add;
                    }
                }
                if (term.bleedOnHit > 0 && dealtDmg > 0) simCtx.AddEnemyBleed(term.bleedOnHit);
                simCtx.fixedDamageToEnemy = 0;

                // 8. ヴェスカ防御層 (既に確定した回避のみ反映・確率回避は振らない・半減とシールド吸収は厳密適用)
                bool vescaDodged = false;
                if (simCtx.vescaDodgedThisTurn && (dealtDmg > 0 || dealtFixed > 0))
                {
                    dealtDmg = 0;
                    dealtFixed = 0;
                    vescaDodged = true;
                }
                else
                {
                    if (simCtx.vescaHalvesDamageThisTurn && (dealtDmg > 0 || dealtFixed > 0))
                    {
                        dealtDmg = (dealtDmg + 1) / 2;
                        dealtFixed = (dealtFixed + 1) / 2;
                    }
                    if (simCtx.vescaShield > 0)
                    {
                        int critPierce = 0;
                        for (int h = 0; h < hitDealt.Count; h++)
                            if (hitCrit[h] && DeathMaskVisor.PiercesHit(simCtx, hitFocus[h], hitRenki[h])) critPierce += hitDealt[h];
                        int unabsorbable = Math.Min(critPierce, dealtDmg);
                        int take = Math.Min(simCtx.vescaShield, Math.Max(0, dealtDmg - unabsorbable));
                        dealtDmg -= take;
                        simCtx.vescaShield -= take;
                        if (simCtx.vescaShield > 0 && dealtFixed > 0)
                        {
                            int takeF = Math.Min(simCtx.vescaShield, dealtFixed);
                            dealtFixed -= takeF;
                            simCtx.vescaShield -= takeF;
                        }
                    }
                }

                // 9. 主攻撃ヒット適用 + 処刑 + 崩し斬り + 攻撃命中時援護
                int mainAcc = 0;
                int hitLeft = dealtDmg;
                for (int h = 0; h < hitDealt.Count; h++)
                {
                    int hitDmg = h == hitDealt.Count - 1 ? hitLeft : Math.Min(hitDealt[h], hitLeft);
                    hitLeft -= hitDmg;
                    int bHp = simHp;
                    simHp = Math.Max(0, simHp - hitDmg);
                    mainAcc += bHp - simHp;

                    // 処刑判定 (白濁の義眼・百人切りの鉈・短剣処刑)
                    if (hitCrit[h] && hitFocus[h] && hitDmg > 0 && simHp > 0 && simCtx.CanExecuteEnemy())
                    {
                        int line = HeavenEyeGuard.KillLine(simCtx, hitSpent[h]);
                        if (line >= 0 && simHp <= line) { mainAcc += simHp; simHp = 0; }
                    }
                    if (hitDmg > 0 && simHp > 0 && _deck != null && (_deck.state.bleedItems & BleedItems.Cleaver) != 0 && currentEnemy != null && simCtx.CanExecuteEnemy())
                    {
                        int line = BleedCore.CleaverKillLine(simCtx.enemyBleedStacks, simCtx.enemyMaxHP, GameLoop.BossIds.IsBoss(currentEnemy.id));
                        if (line >= 0 && simHp <= line) { mainAcc += simHp; simHp = 0; }
                    }
                    if (hitDmg > 0 && simHp > 0 && currentEnemy != null
                        && Execution.Kills(simCtx, simHp, simCtx.enemyMaxHP, GameLoop.BossIds.IsBoss(currentEnemy.id)))
                    {
                        mainAcc += simHp;
                        simHp = 0;
                    }

                    // 端子〈崩し斬り〉
                    if (hitDmg > 0 && simGaugeFullThisTurn && !simCrushUsed
                        && h < term.attackHitIds.Count && TerminalCards.BaseOf(term.attackHitIds[h]) == TerminalIds.Crush && currentEnemy != null)
                    {
                        simCrushUsed = true;
                        int pct = TerminalCards.Get(term.attackHitIds[h])?.upgraded == true ? TerminalCards.CrushPctUp : TerminalCards.CrushPct;
                        Kw.DamageEnemy(simCtx, currentEnemy.maxHP * pct / 100);
                    }

                    // 援護の軸: 攻撃命中時の秘宝
                    if (!skipAttack && !vescaDodged && !simCtx.vescaDodgedThisTurn && term.attackHits.Count > 0 && !(chainHit >= 0 && h == hitDealt.Count - 1)
                        && (hitDealt[h] > 0 || hitDmg > 0) && simHp > 0)
                    {
                        if (SupportCore.TryEnqueueHipQuiverOnAttackHit(ref simCtx.supportState) > 0)
                        {
                            supportAcc += PreviewDrainSupportQueue(simCtx, psm, ref simHp, simMaxHp, ref simSteelUsed, out var qfx);
                            if (qfx.blockAdd > 0) { simCtx.itemBlockBonus += qfx.blockAdd; simLateSupBlock += qfx.blockAdd; }
                            if (qfx.smokeTriggered) simLateSupSmoke = true;
                        }
                        if (simHp > 0 && SupportCore.TryEnqueueHeavyCannon(ref simCtx.supportState, out int heavyBlk) > 0)
                        {
                            if (heavyBlk > 0) { simCtx.itemBlockBonus += heavyBlk; simLateSupBlock += heavyBlk; }
                            supportAcc += PreviewDrainSupportQueue(simCtx, psm, ref simHp, simMaxHp, ref simSteelUsed, out var hfx);
                            if (hfx.blockAdd > 0) { simCtx.itemBlockBonus += hfx.blockAdd; simLateSupBlock += hfx.blockAdd; }
                            if (hfx.smokeTriggered) simLateSupSmoke = true;
                        }
                        if (simHp > 0 && SupportCore.TryEnqueueTwinMortarSelfHeavy(ref simCtx.supportState) > 0)
                        {
                            supportAcc += PreviewDrainSupportQueue(simCtx, psm, ref simHp, simMaxHp, ref simSteelUsed, out var tfx);
                            if (tfx.blockAdd > 0) { simCtx.itemBlockBonus += tfx.blockAdd; simLateSupBlock += tfx.blockAdd; }
                            if (tfx.smokeTriggered) simLateSupSmoke = true;
                        }
                        if (simHp > 0 && SupportCore.TryEnqueueFlashPanSelf(ref simCtx.supportState, out int panGauge) > 0)
                        {
                            if (panGauge > 0) HandlePreviewBossGauge(panGauge);
                            supportAcc += PreviewDrainSupportQueue(simCtx, psm, ref simHp, simMaxHp, ref simSteelUsed, out var ffx);
                            if (ffx.blockAdd > 0) { simCtx.itemBlockBonus += ffx.blockAdd; simLateSupBlock += ffx.blockAdd; }
                            if (ffx.smokeTriggered) simLateSupSmoke = true;
                        }
                    }
                }

                // 固定ダメ枠
                int fixedAcc = ApplyPreviewNonMain(ref simHp, dealtFixed, simCtx);

                // メタデバフ Lv9 鋼の皮膚 (初回致命傷 1HP 踏みとどまり)
                if (simHp == 0 && !simSteelUsed && MetaProgression.MetaDebuffApplicator.EnemySurvivesFirstLethal())
                {
                    simHp = 1;
                    simSteelUsed = true;
                }

                // 役〈極〉/〈特別〉(鋼の皮膚・シールド・天与の才を貫通)
                int yachtAcc = 0;
                if (roleOutcome.yachtFired && simHp > 0)
                {
                    int chunk = Mathf.CeilToInt(simCtx.enemyMaxHP * (roleOutcome.yachtChunkPct / 100f));
                    yachtAcc = ApplyPreviewNonMain(ref simHp, chunk, simCtx);
                }

                // 出血
                int bleedAcc = 0;
                if (simCtx.enemyBleedStacks > 0 && simHp > 0)
                {
                    int bleedDmg = BattleModifierManager.ApplyBleedModifiers(simCtx, simCtx.enemyBleedStacks);
                    int gBoon = run?.gateBoon ?? 0;
                    if (GameLoop.GateBoons.RelicKind(gBoon) == GameLoop.GateBoons.KindBleed)
                        bleedDmg = (int)((long)bleedDmg * (100 + GameLoop.GateBoons.BleedDotPct(GameLoop.GateBoons.RelicTier(gBoon))) / 100);
                    bleedAcc = ApplyPreviewNonMain(ref simHp, EnemyDamage.ProbePassive(bleedDmg), simCtx);
                }

                // 遅延ダメージ (Kw.DamageEnemy: 毒起爆・圧搾器・崩し斬り 等) + 遅効の毒刃処刑
                int pendingAcc = 0;
                int pendingKw = Kw.TakePendingEnemyDamage(simCtx);
                if (pendingKw > 0) pendingAcc = ApplyPreviewNonMain(ref simHp, pendingKw, simCtx);
                if (simHp > 0 && (int)simCtx.GetAccumulated(Psn.SlowBladeExecTurnKey) == simCtx.currentTurn && simCtx.CanExecuteEnemy())
                {
                    int sbLine = PoisonCore.SlowBladeKillLine(simCtx.EnemyPoison, currentEnemy != null && GameLoop.BossIds.IsBoss(currentEnemy.id));
                    if (sbLine >= 0 && simHp <= sbLine) { pendingAcc += simHp; simHp = 0; }
                }

                // 〈天与の才〉踏みとどまり (役〈極〉は貫通)
                if (!roleOutcome.yachtFired)
                    simHp = Math.Min(enemyHP, DivineTalent.ClampToThreshold(simCtx, simHp, simMaxHp));

                prev.valid = true;
                prev.shieldCut = Math.Max(0, simShield0 - Math.Max(0, simCtx.vescaShield));
                prev.enemyHpAfter = Math.Max(0, simHp);
                prev.hpCut = Math.Max(0, enemyHP - prev.enemyHpAfter);
                prev.mainDmg = mainAcc;
                prev.heatDmg = heatAcc;
                prev.supportDmg = supportAcc;
                prev.fixedDmg = fixedAcc;
                prev.bleedDmg = bleedAcc;
                prev.yachtDmg = yachtAcc;
                prev.pendingDmg = pendingAcc;

                // 10. 自機側の確定回復・防御・被ダメ予測 (Turn.cs L1715-1958 と同順・役〈守り〉〈癒し〉・端子・シールド・瘴気の外套・烈炎込み)
                if (simCtx.lifestealPct > 0f && dealtDmg > 0 && simCtx.playerCurrentHP > 0)
                {
                    int lsRaw = Mathf.CeilToInt(dealtDmg * simCtx.lifestealPct);
                    int lsEff = PreviewEffectiveHeal(simCtx, lsRaw);
                    int lsGain = Math.Min(Math.Max(0, simCtx.playerMaxHP - simCtx.playerCurrentHP), lsEff);
                    simCtx.playerCurrentHP += lsGain;
                    simHealAcc += lsGain;
                }
                if (simCtx.shieldOnWinPct > 0f && dealtDmg > 0)
                    simCtx.consShield += Mathf.CeilToInt(dealtDmg * simCtx.shieldOnWinPct);

                if (simLateSupSmoke)
                {
                    float smokeMul = (100 - SupportCore.SmokeCutPctFor(Escalation.IsHeavyTurn(currentEnemy, simCtx.currentTurn))) / 100f;
                    enemyAtkValue = Math.Max(0, Mathf.RoundToInt(enemyAtkValue * smokeMul));
                }
                int lateBlock = simCtx.itemBlockBonus - itemBlockAtWiring;
                if ((simLateSupBlock > 0 && lateBlock > 0) || (simLateSupSmoke && simCtx.playerBlockIgnored))
                {
                    blockSum = FinalBlockSum(simCtx, previewTermBlockAdd, term.blockDice, enemyAtkValue, log: false);
                    simCtx.blockSumThisTurn = blockSum;
                }
                else if (lateBlock > 0 && !simCtx.enemyAttackIgnoresGuard)
                {
                    blockSum += lateBlock;
                    simCtx.blockSumThisTurn = blockSum;
                }

                int preHitHp = Mathf.Clamp(simCtx.playerCurrentHP, 0, simPlayerMaxHp);
                bool enemyStunned = simCtx.currentBuffs.TryGetValue(YachtRoleEffects.EnemyStunKey, out float stunFlag) && stunFlag > 0f;
                bool enemyDown = _down.downNow;
                bool enemyCharge = !enemyDown && currentEnemy != null
                    && (Escalation.IsChargeNoAttack(currentEnemy, simCtx.currentTurn) || TenyoHeavy.NoAttackAt(currentEnemy, simCtx.currentTurn));
                bool enemyNoAttack = enemyStunned || enemyDown || enemyCharge;

                int guardCutPct = EffectiveGuardCutPct(simCtx, roleOutcome);
                int shieldBeforeHit = Math.Max(0, simCtx.consShield);
                int rawIncoming = 0;
                int netIncoming = 0;

                if (!enemyNoAttack)
                {
                    bool guardless = simCtx.enemyAttackIgnoresGuard;
                    int lossBase = guardless ? 0 : Math.Max(0, enemyAtkValue - blockSum);
                    simCtx.playerWonRoll = false;
                    simCtx.playerLostRoll = true;
                    int rawTaken = psm.PreviewProcessEnemyDamage(lossBase, fireEnemyDealTriggers: true);
                    var floorMod = GameLoop.GameManager.Instance?.ActiveModifier;
                    int estTaken = PreviewEstimateLossDamage(rawTaken, floorMod, simCtx, preHitHp, simPlayerMaxHp, roleOutcome, guardless, enemyAtkValue, out int estShieldAfter);
                    int estFixed = Math.Max(0, simCtx.fixedDamageToPlayer);
                    int estBlazeRaw = BlazeBurstAt(currentEnemy, simCtx.currentTurn, BlazeStacks(simCtx));
                    int estBlazeNet = estBlazeRaw > 0 && CombatContext.ShieldAbsorbsUnmitigable && estShieldAfter > 0
                        ? Math.Max(0, estBlazeRaw - estShieldAfter) : estBlazeRaw;
                    rawIncoming = Math.Max(0, enemyAtkValue) + estFixed + Math.Max(0, estBlazeRaw);
                    netIncoming = estTaken + estFixed + estBlazeNet;
                    if (simCtx.painkillerArmedThisTurn && preHitHp > 0 && netIncoming >= preHitHp)
                        netIncoming = preHitHp - 1;
                }

                prev.player = new PlayerTurnPreview
                {
                    preHitHeal = simHealAcc,
                    selfDamage = Math.Max(0, term.selfDamage),
                    preHitHp = preHitHp,
                    rawIncoming = rawIncoming,
                    netIncoming = netIncoming,
                    mitigated = Math.Max(0, rawIncoming - netIncoming),
                    shieldBeforeHit = shieldBeforeHit,
                    hpAfter = Math.Max(0, preHitHp - netIncoming),
                    guardCutPct = guardCutPct,
                    valid = true,
                };
            }
            finally
            {
                psm.SwapContextForPreview(origPsmCtx);
                BossDown.ActiveNow = savedActive;
                BossDown.StaggerNow = savedStagger;
                BossDown.TakenMulNow = savedTakenMul;
                BossDown.TakenBonusPctNow = savedTakenBonus;
                BossDown.ExtraNotchesNow = savedExtraNotches;
                CombatPreview.Active = prevPreview;
                CombatPreview.OutcomeOverride = prevOverride;
                CombatPreview.OnPreviewBurst = prevBurst;
                CombatPreview.OnPreviewBossGauge = prevGauge;
                if (prevLogEnabled) Debug.unityLogger.filterLogType = prevFilter;
            }

            return prev;
        }

        /// <summary>HealPlayer と同一の回復阻害・半減・メタデバフ・門の罰を通した実効回復量 (副作用ゼロ)。</summary>
        private static int PreviewEffectiveHeal(CombatContext simCtx, int rawAmount)
        {
            if (rawAmount <= 0) return 0;
            if (simCtx != null && simCtx.healBlocked) return 0;
            int amt = rawAmount;
            if (simCtx != null && simCtx.healHalved) amt = Math.Max(1, amt / 2);
            float hm = MetaProgression.MetaDebuffApplicator.GetHealMultiplier();
            if (hm < 1f) amt = Math.Max(1, Mathf.RoundToInt(amt * hm));
            amt = GameLoop.GateFlaws.ApplyRepairPenalty(GameLoop.GameManager.Instance?.Run, amt);
            return Math.Max(0, amt);
        }

        /// <summary>EstimateLossDamage のプレビュー専用版 (回復・自傷後の見込み HP <paramref name="simPlayerHp"/> で不抜の聖紋を判定する)。</summary>
        private int PreviewEstimateLossDamage(
            int totalDmg, MapSystem.FloorModifier floorMod, CombatContext ctx,
            int simPlayerHp, int simPlayerMaxHp, RoleOutcome roleOutcome,
            bool guardless, int enemyAtkValue, out int simShieldAfter)
        {
            simShieldAfter = ctx != null ? Math.Max(0, ctx.consShield) : 0;
            if (ctx == null) return guardless ? enemyAtkValue : totalDmg;

            if (ctx.playerFlatDamageReduction > 0 && totalDmg > 0)
                totalDmg = Mathf.Max(1, totalDmg - ctx.playerFlatDamageReduction);

            if (ctx.oathArmed && !ctx.oathBroken && simPlayerMaxHp > 0
                && simPlayerHp * 5 >= simPlayerMaxHp * 4 && totalDmg > 0)
            {
                int reduced = Mathf.CeilToInt(totalDmg * 0.4f);
                totalDmg = Mathf.Max(0, totalDmg - reduced);
            }

            if (floorMod != null && floorMod.defeatDamageReduction > 0 && totalDmg > 0)
                totalDmg -= Mathf.Min(totalDmg, floorMod.defeatDamageReduction);

            if (ctx.receivedDamageBonus > 0f && totalDmg > 0)
                totalDmg += Mathf.CeilToInt(totalDmg * ctx.receivedDamageBonus);

            if ((int)ctx.GetAccumulated(CritCore.FocusMissVulnTurnKey) == ctx.currentTurn && totalDmg > 0)
                totalDmg += Mathf.CeilToInt(totalDmg * CritCore.FocusMissTakenBonus);

            if (ctx.halveFirstEnemyAttack && ctx.currentTurn == 1)
                totalDmg = totalDmg / 2;

            {
                bool heavyNow = currentEnemy != null && Escalation.IsHeavyTurn(currentEnemy, ctx.currentTurn) && !BossDown.ActiveNow;
                float maskCut = DeathMaskVisor.CutNow(ctx, heavyNow);
                if (maskCut > 0f && totalDmg > 0)
                    totalDmg -= (int)(totalDmg * maskCut);
            }

            if (ctx.playerDamageNegateCharges > 0 && totalDmg > 0)
                totalDmg = 0;

            if (simShieldAfter > 0 && totalDmg > 0)
            {
                int absorbed = Math.Min(simShieldAfter, totalDmg);
                totalDmg -= absorbed;
                simShieldAfter -= absorbed;
            }

            int guardCutPct = EffectiveGuardCutPct(ctx, roleOutcome);
            if (guardCutPct > 0 && totalDmg > 0)
            {
                int before = totalDmg;
                totalDmg = Mathf.Max(0, Mathf.RoundToInt(totalDmg * (1f - guardCutPct / 100f)));
                int saved = before - totalDmg;
                if (roleOutcome.guardToShield && saved / 2 > 0)
                {
                    int add = saved / 2;
                    if (ctx.shieldGainPct > 0) add += add * ctx.shieldGainPct / 100;
                    float prideCut = MetaProgression.MetaDebuffApplicator.GetSinShieldCutPct();
                    if (prideCut > 0f) add = Mathf.RoundToInt(add * (1f - prideCut / 100f));
                    if (add > 0) simShieldAfter += add;
                }
            }

            if (ctx.daggerArmed && totalDmg > 0) totalDmg = 0;
            if (ctx.GetAccumulated(GameLoop.Consumables.OldLetterGuardKey) > 0f && totalDmg > 0) totalDmg = 0;

            int cap = MetaProgression.MetaBuffApplicator.GetArmorHitCap(simPlayerMaxHp);
            if (cap > 0 && totalDmg > cap) totalDmg = cap;
            if (totalDmg > 0 && HarmlessLamp.Ready(ctx)) totalDmg = 0;

            if (guardless) totalDmg = enemyAtkValue;
            return Math.Max(0, totalDmg);
        }

        /// <summary>主攻撃以外の経路 (固定ダメ・爆発・援護以外・出血・役〈極〉・遅延) への最終倍率・徒労・ボスダウン適用と HP 減算 (計装なし)。</summary>
        private static int ApplyPreviewNonMain(ref int hp, int dmg, CombatContext simCtx)
        {
            if (dmg <= 0 || hp <= 0) return 0;
            dmg = Kw.ApplyFinalDamage(simCtx, dmg);
            dmg = MetaProgression.MetaDebuffApplicator.ApplyOutgoingCut(dmg);
            dmg = BossDown.ApplyTakenNow(dmg);
            if (dmg <= 0) return 0;
            int before = hp;
            hp = Math.Max(0, hp - dmg);
            return before - hp;
        }

        /// <summary>ApplyWinDamageModifiers の副作用・計装・ログ無し複製 (順序・丸めは CombatManager.Damage.cs と完全同一)。</summary>
        private static int PreviewApplyWinDamageModifiers(
            int totalDmg, bool isCrit, PassiveSkillManager psm, CombatContext ctx, float termDamageMul)
        {
            var run = GameLoop.GameManager.Instance?.Run;
            int metaPct = MetaProgression.MetaBuffApplicator.GetOutgoingDamagePct()
                        + MetaProgression.MetaBuffApplicator.GetBattleSpiritPct(run);
            {
                int slayer = MetaProgression.MetaBuffApplicator.GetEliteSlayerPct();
                if (slayer > 0 && ctx.currentEnemyKind == EnemyKind.Elite) metaPct += slayer;
            }
            if (metaPct > 0)
            {
                if (ctx.outgoingDamageMultiplier <= 0f) ctx.outgoingDamageMultiplier = 1f;
                ctx.outgoingDamageMultiplier += metaPct * 0.01f;
            }

            if (ctx.polishArmed && ctx.IsRealHit)
            {
                if (ctx.outgoingDamageMultiplier <= 0f) ctx.outgoingDamageMultiplier = 1f;
                ctx.outgoingDamageMultiplier += 1.5f;
                ctx.polishArmed = false;
            }

            if (ctx.consDmgMultPct > 0) ctx.hitFinalDamagePct += ctx.consDmgMultPct;
            if (ctx.painkillerProcced) ctx.hitFinalDamagePct += GameLoop.Consumables.PainkillerFinalPct;

            float outMul = (ctx.outgoingDamageMultiplier > 0f ? ctx.outgoingDamageMultiplier : 1f) + ctx.hitOutgoingPct / 100f;
            if (Mathf.Abs(outMul - 1f) > 0.001f)
                totalDmg = Mathf.CeilToInt(totalDmg * outMul);

            if (termDamageMul != 1f && totalDmg > 0)
                totalDmg = Mathf.Max(1, Mathf.RoundToInt(totalDmg * termDamageMul));
            totalDmg = EnemyDamage.ProbeMain(totalDmg);

            int marshalMainPct = SupportCore.MarshalPct(in ctx.supportState);
            totalDmg = Kw.ApplyFinalDamage(ctx, totalDmg, ctx.hitFinalDamagePct + marshalMainPct);
            totalDmg = MetaProgression.MetaDebuffApplicator.ApplyOutgoingCut(totalDmg);
            totalDmg = BossDown.ApplyTakenNow(totalDmg);
            totalDmg = LethalParry.ApplyDesperateNow(totalDmg);

            ctx.finalDamage = totalDmg;
            int beforeRed = totalDmg;
            psm.FireEnemyTrigger(PassiveSkillTrigger.OnPreReceiveDamage);
            totalDmg = Math.Max(0, ctx.finalDamage);
            if (ctx.bleedWedge && beforeRed > totalDmg)
            {
                int cut = beforeRed - totalDmg;
                int back = cut - ctx.WedgeEnemyGain(cut);
                if (back > 0) totalDmg += back;
            }

            if (ctx.enemyDefense > 0 && totalDmg > 0 && isCrit && VitalStrike.IgnoresDefense(ctx))
            {
                // 防御無視
            }
            else if (isCrit && ctx.enemyDefense > 0 && totalDmg > 0
                     && ((ctx.hitIsFocused && ctx.hitFocusSpentRenki >= CritCore.HeavenMinSpent && HeavenEyeGuard.Held(ctx))
                         || (ctx.critExcessDouble && Crit.HitRenki(ctx) >= Suntetsu.IgnoreRenki)))
            {
                // 防御無視
            }
            else if (ctx.hitIgnoreDefense && ctx.enemyDefense > 0 && totalDmg > 0)
            {
                // 防御無視
            }
            else if (ctx.enemyDefense > 0 && totalDmg > 0)
            {
                int effDef = DefenseFormula.Effective(ctx.enemyDefense, ctx.playerArmorPen + ctx.hitArmorPen + (isCrit ? ctx.critArmorPen : 0));
                if (effDef > 0) totalDmg = DefenseFormula.Apply(totalDmg, effDef);
            }

            if (isCrit && totalDmg > 0)
            {
                float vulMult = VulnerabilityStatus.ConsumeOnCrit(ctx);
                if (vulMult > 1f) totalDmg = Mathf.CeilToInt(totalDmg * vulMult);
            }
            else if (!isCrit && totalDmg > 0)
            {
                VulnerabilityStatus.RearmOnNonCritWin(ctx);
            }

            if (totalDmg < ctx.winMinDamage) totalDmg = ctx.winMinDamage;

            if (ctx.enemyDamageTakenMultiplier > 1f && totalDmg > 0)
                totalDmg = Mathf.CeilToInt(totalDmg * ctx.enemyDamageTakenMultiplier);

            return totalDmg;
        }

        /// <summary>ApplyWiredSupport の副作用ゼロ複製。simCtx.supportState 上で解決し、実着弾 HP 削れ量を返す。</summary>
        private int PreviewApplyWiredSupport(
            CombatContext simCtx, TerminalOutcome o, PassiveSkillManager psm,
            ref int simHp, int simMaxHp, ref bool simSteelUsed, ref int previewTermBlockAdd,
            out bool wiredSmokeTriggered)
        {
            wiredSmokeTriggered = false;
            if (simCtx == null || o == null || _deck == null) return 0;

            simCtx.supportState.enemyDefense = simCtx.enemyDefense;
            if (HasMugaMushin() && o.attackCardCount >= 2)
                simCtx.supportState.weaponAtk = 0;

            var liveFx = default(SupportCore.StepEffects);
            var board = _deck.board;
            int totalHpDealt = 0;
            int localHp = simHp;
            bool localSteelUsed = simSteelUsed;

            void RunCard(int slot, int sum)
            {
                if (localHp <= 0 || simCtx.supportState.turnShotsFired >= SupportCore.HardShotFusePerTurn) return;
                if (slot < 0 || slot >= board.Count) return;
                var d = TerminalCards.Get(board[slot]);
                if (d == null) return;

                if (simCtx.supportState.items != SupportItems.None)
                {
                    SupportCore.EnqueueGainAmmo(ref simCtx.supportState, 1, fromOtherRelic: false);
                    totalHpDealt += PreviewDrainSupportQueue(simCtx, psm, ref localHp, simMaxHp, ref localSteelUsed, out var fx0);
                    liveFx.Merge(in fx0);
                }
                if (d.baseId == TerminalIds.ReloadStand)
                {
                    int halfUp = (sum + 1) / 2;
                    int gain = d.upgraded ? Math.Min(SupportCore.ReloadStandMaxUp, halfUp + SupportCore.ReloadStandUpBonus) : Math.Min(SupportCore.ReloadStandMax, halfUp);
                    SupportCore.EnqueueGainAmmo(ref simCtx.supportState, gain, fromOtherRelic: false);
                    totalHpDealt += PreviewDrainSupportQueue(simCtx, psm, ref localHp, simMaxHp, ref localSteelUsed, out var fx1);
                    liveFx.Merge(in fx1);
                }
                else if (d.baseId == TerminalIds.CommandArrow && localHp > 0)
                {
                    int maxSpend = d.upgraded ? SupportCore.CommandArrowMaxSpendUp : SupportCore.CommandArrowMaxSpend;
                    int spend = Math.Min(maxSpend, simCtx.supportState.ammo);
                    if (spend > 0)
                    {
                        simCtx.supportState.ammo -= spend;
                        int shots = spend * SupportCore.CommandArrowShotsPerAmmo;
                        int bp = SupportCore.ArrowBase(in simCtx.supportState, d.upgraded ? SupportCore.CommandArrowUpOffset : SupportCore.CommandArrowOffset);
                        SupportCore.EnqueueSpendArrows(ref simCtx.supportState, shots, bp, SupportCore.CommandArrowPenPct, isNewLap: false, sourceId: SupportCore.SrcCommandArrow);
                        totalHpDealt += PreviewDrainSupportQueue(simCtx, psm, ref localHp, simMaxHp, ref localSteelUsed, out var fx2);
                        liveFx.Merge(in fx2);
                    }
                }
                if (localHp > 0)
                {
                    SupportCore.QueueMetronomeOnCard(ref simCtx.supportState);
                    totalHpDealt += PreviewDrainSupportQueue(simCtx, psm, ref localHp, simMaxHp, ref localSteelUsed, out var fx3);
                    liveFx.Merge(in fx3);
                }
            }

            int totalAct = 0, atkAct = 0, nonAtkAct = 0, blkAct = 0;
            for (int i = 0; i < o.fired.Count; i++)
            {
                int s = o.fired[i];
                if (s < 0 || s >= board.Count) continue;
                var d = TerminalCards.Get(board[s]);
                if (d == null) continue;
                totalAct++;
                if (d.kind == TerminalKind.Attack) atkAct++; else nonAtkAct++;
                if (d.kind == TerminalKind.Block) blkAct++;
                int sum = i < o.firedSums.Count ? o.firedSums[i] : 0;
                RunCard(s, sum);
            }
            simHp = localHp;
            simSteelUsed = localSteelUsed;

            int unallocated = 0;
            if (o.slotOfDie != null)
                for (int i = 0; i < o.slotOfDie.Length; i++) if (o.slotOfDie[i] < 0) unallocated++;

            var sItems = simCtx.supportState.items;
            if (SupportCore.Has(sItems, SupportItems.WatchBow) && !simCtx.supportState.watchBowArmedTurn && blkAct > 0)
            {
                simCtx.supportState.watchBowArmedTurn = true;
                liveFx.blockAdd += SupportCore.WatchBowBlock;
            }
            if (simHp > 0 && SupportCore.Has(sItems, SupportItems.SignalTag) && !simCtx.supportState.signalTagUsedTurn && atkAct > 0 && nonAtkAct > 0)
            {
                simCtx.supportState.signalTagUsedTurn = true;
                SupportCore.EnqueueArrows(ref simCtx.supportState, SupportCore.SignalTagShots, SupportCore.ArrowBase(in simCtx.supportState, SupportCore.SignalTagOffset), SupportCore.SignalTagPenPct, SupportCore.SrcSignalTag);
                totalHpDealt += PreviewDrainSupportQueue(simCtx, psm, ref simHp, simMaxHp, ref simSteelUsed, out var fx); liveFx.Merge(in fx);
                if (simHp > 0)
                {
                    SupportCore.EnqueueGainAmmo(ref simCtx.supportState, SupportCore.SignalTagAmmo, fromOtherRelic: true);
                    totalHpDealt += PreviewDrainSupportQueue(simCtx, psm, ref simHp, simMaxHp, ref simSteelUsed, out fx); liveFx.Merge(in fx);
                }
            }
            if (simHp > 0 && SupportCore.Has(sItems, SupportItems.Bandolier) && !simCtx.supportState.bandolierUsedTurn && atkAct >= SupportCore.BandolierAttackCardsNeed)
            {
                simCtx.supportState.bandolierUsedTurn = true;
                SupportCore.EnqueueArrows(ref simCtx.supportState, 1, SupportCore.ArrowBase(in simCtx.supportState, SupportCore.BandolierOffset), SupportCore.BandolierPenPct, SupportCore.SrcBandolier);
                totalHpDealt += PreviewDrainSupportQueue(simCtx, psm, ref simHp, simMaxHp, ref simSteelUsed, out var fx); liveFx.Merge(in fx);
                if (simHp > 0)
                {
                    SupportCore.EnqueueGainAmmo(ref simCtx.supportState, SupportCore.BandolierAmmo, fromOtherRelic: true);
                    totalHpDealt += PreviewDrainSupportQueue(simCtx, psm, ref simHp, simMaxHp, ref simSteelUsed, out fx); liveFx.Merge(in fx);
                }
            }
            if (simHp > 0 && SupportCore.Has(sItems, SupportItems.HammerBuckle) && !simCtx.supportState.hammerBuckleUsedTurn && totalAct >= SupportCore.HammerBuckleCardsNeed)
            {
                simCtx.supportState.hammerBuckleUsedTurn = true;
                SupportCore.EnqueueArrows(ref simCtx.supportState, SupportCore.HammerBuckleShots, SupportCore.ArrowBase(in simCtx.supportState, SupportCore.HammerBuckleOffset), SupportCore.HammerBucklePenPct, SupportCore.SrcHammerBuckle);
                totalHpDealt += PreviewDrainSupportQueue(simCtx, psm, ref simHp, simMaxHp, ref simSteelUsed, out var fx); liveFx.Merge(in fx);
            }
            if (simHp > 0 && SupportCore.Has(sItems, SupportItems.PowderPouch) && !simCtx.supportState.pouchActionUsedTurn && (simCtx.rerollsThisTurn > 0 || unallocated > 0))
            {
                simCtx.supportState.pouchActionUsedTurn = true;
                SupportCore.EnqueueArrows(ref simCtx.supportState, 1, SupportCore.ArrowBase(in simCtx.supportState, SupportCore.PouchOffset), SupportCore.PouchPenPct, SupportCore.SrcPowderPouch);
                totalHpDealt += PreviewDrainSupportQueue(simCtx, psm, ref simHp, simMaxHp, ref simSteelUsed, out var fx); liveFx.Merge(in fx);
                if (simHp > 0)
                {
                    SupportCore.EnqueueGainAmmo(ref simCtx.supportState, SupportCore.PouchAmmo, fromOtherRelic: true);
                    totalHpDealt += PreviewDrainSupportQueue(simCtx, psm, ref simHp, simMaxHp, ref simSteelUsed, out fx); liveFx.Merge(in fx);
                }
            }

            if (o.supportWiredBlockAdded > 0)
                previewTermBlockAdd = Math.Max(0, previewTermBlockAdd - o.supportWiredBlockAdded);
            if (liveFx.blockAdd > 0)
                simCtx.itemBlockBonus += liveFx.blockAdd;
            wiredSmokeTriggered = liveFx.smokeTriggered;
            return totalHpDealt;
        }

        /// <summary>DrainSupportQueueRaw の副作用ゼロ複製。乱数回避は振らず、確定回避・軽減パッシブ・半減・シールド・クランプのみ実戦と同順で通す。</summary>
        private static int PreviewDrainSupportQueue(
            CombatContext simCtx, PassiveSkillManager psm,
            ref int simHp, int simMaxHp, ref bool simSteelUsed,
            out SupportCore.StepEffects fx)
        {
            fx = default;
            if (simCtx == null || simHp <= 0)
            {
                if (simCtx != null) SupportCore.ClearPending(ref simCtx.supportState);
                return 0;
            }
            int hpDealtTotal = 0;
            while (simHp > 0)
            {
                simCtx.supportState.enemyDefense = simCtx.enemyDefense;
                if (!SupportCore.TryPopNextShot(ref simCtx.supportState, out var shot, ref fx))
                    break;

                int d = EnemyDamage.ProbePassive(shot.landed);
                if (shot.isFixedDamage)
                {
                    d = MetaProgression.MetaDebuffApplicator.ApplyOutgoingCut(d);
                }
                else
                {
                    if (d > 0 && simCtx.finalDamagePct != 0)
                        d = (int)((long)d * (100 + simCtx.finalDamagePct) / 100);
                    d = MetaProgression.MetaDebuffApplicator.ApplyOutgoingCut(d);
                    d = BossDown.ApplyTakenNow(d);
                }

                if (d > 0 && simCtx.vescaDodgedThisTurn)
                {
                    if (simCtx.supportState.curRem <= 0) simCtx.supportState.curChaliceRefunds = 0;
                    continue;
                }

                if (d > 0)
                {
                    if (psm != null)
                    {
                        int prevFinal = simCtx.finalDamage;
                        bool prevWon = simCtx.playerWonRoll, prevLost = simCtx.playerLostRoll;
                        simCtx.playerWonRoll = true;
                        simCtx.playerLostRoll = false;
                        simCtx.finalDamage = d;
                        psm.FireEnemyTrigger(PassiveSkillTrigger.OnPreReceiveDamage);
                        d = Math.Max(0, simCtx.finalDamage);
                        simCtx.finalDamage = prevFinal;
                        simCtx.playerWonRoll = prevWon;
                        simCtx.playerLostRoll = prevLost;
                    }
                    if (simCtx.vescaHalvesDamageThisTurn && d > 0)
                        d = (d + 1) / 2;
                    if (!shot.piercedShield && simCtx.vescaShield > 0 && d > 0)
                    {
                        int take = Math.Min(simCtx.vescaShield, d);
                        d -= take;
                        simCtx.vescaShield -= take;
                    }
                }

                int beforeHp = simHp;
                int afterHp = Math.Max(0, beforeHp - d);
                afterHp = Math.Min(beforeHp, DivineTalent.ClampToThreshold(simCtx, afterHp, simMaxHp));
                if (afterHp == 0 && !simSteelUsed && MetaProgression.MetaDebuffApplicator.EnemySurvivesFirstLethal())
                {
                    afterHp = Math.Min(beforeHp, 1);
                    simSteelUsed = true;
                }
                int hpDealt = beforeHp - afterHp;
                simHp = afterHp;
                simCtx.enemyCurrentHP = Math.Max(0, simCtx.enemyCurrentHP - hpDealt);
                hpDealtTotal += hpDealt;

                SupportCore.CompleteShotLanding(ref simCtx.supportState, in shot, d, ref fx, targetAlive: simHp > 0);
                fx.marshalPctDelta = 0;
            }
            return hpDealtTotal;
        }
    }
}
