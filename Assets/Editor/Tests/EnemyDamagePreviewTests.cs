#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSystem;
using GameLoop;
using ItemSystem;
using ItemSystem.PassiveSkills;
using ItemSystem.PassiveSkills.Effects;
using ItemSystem.PassiveSkills.Keywords;
using MetaProgression;
using NUnit.Framework;
using UnityEngine;

namespace AutoTest.EditorTests
{
    /// <summary>
    /// 敵ダメージ予測 (<see cref="CombatManager.PreviewEnemyDamage"/>・案 A: 確定下限) の
    /// 副作用ゼロ検証および実戦闘ターン解決とのパリティ検証テスト。
    /// </summary>
    [TestFixture]
    public sealed class EnemyDamagePreviewTests
    {
        private static readonly int[] AllFours = { 4, 4, 4, 4, 4, 4 };
        private static readonly int[] AllThrees = { 3, 3, 3, 3, 3, 3 };
        private static readonly int[] AllOnes = { 1, 1, 1, 1, 1, 1 };
        private static readonly int[] AllTwos = { 2, 2, 2, 2, 2, 2 };
        private static readonly int[] AllSixes = { 6, 6, 6, 6, 6, 6 };
        private static readonly int[] AllSevens = { 7, 7, 7, 7, 7, 7 };
        private static readonly int[] NoRoleFaces = { 2, 3, 4, 5, 6, 7 };
        private static readonly BindingFlags StaticNonPublic = BindingFlags.Static | BindingFlags.NonPublic;
        private static readonly BindingFlags InstanceNonPublic = BindingFlags.Instance | BindingFlags.NonPublic;

        private GameObject _gmGo, _mpmGo, _bmmGo, _psmGo, _cmGo;
        private GameManager _gm;
        private MetaProgressManager _mpm;
        private BattleModifierManager _bmm;
        private PassiveSkillManager _psm;
        private CombatManager _cm;

        private GameManager _prevGm; private bool _prevGmShut;
        private MetaProgressManager _prevMpm; private bool _prevMpmShut;
        private BattleModifierManager _prevBmm; private bool _prevBmmShut;
        private PassiveSkillManager _prevPsm; private bool _prevPsmShut;
        private CombatManager _prevCm; private bool _prevCmShut;
        private bool _prevMetaDisabled;
        private bool _prevLethalParry;

        [SetUp]
        public void SetUp()
        {
            GameRng.SetMasterSeed(0x454E454D59505256UL);
            GameRng.BeginRun(1);

            _prevMetaDisabled = GameHooks.MetaPersistenceDisabled;
            GameHooks.MetaPersistenceDisabled = true;
            _prevLethalParry = GameHooks.LethalParryEnabled;
            GameHooks.LethalParryEnabled = false;

            var gmInst = typeof(GameManager).GetField("_instance", StaticNonPublic);
            var gmShut = typeof(GameManager).GetField("_shuttingDown", StaticNonPublic);
            var mpmInst = typeof(MetaProgressManager).GetField("_instance", StaticNonPublic);
            var mpmShut = typeof(MetaProgressManager).GetField("_shuttingDown", StaticNonPublic);
            var bmmInst = typeof(BattleModifierManager).GetField("instance", StaticNonPublic);
            var bmmShut = typeof(BattleModifierManager).GetField("_shuttingDown", StaticNonPublic);
            var psmInst = typeof(PassiveSkillManager).GetField("instance", StaticNonPublic);
            var psmShut = typeof(PassiveSkillManager).GetField("_shuttingDown", StaticNonPublic);
            var cmInst = typeof(CombatManager).GetField("instance", StaticNonPublic);
            var cmShut = typeof(CombatManager).GetField("_shuttingDown", StaticNonPublic);

            _prevGm = (GameManager)gmInst.GetValue(null); _prevGmShut = (bool)gmShut.GetValue(null);
            _prevMpm = (MetaProgressManager)mpmInst.GetValue(null); _prevMpmShut = (bool)mpmShut.GetValue(null);
            _prevBmm = (BattleModifierManager)bmmInst.GetValue(null); _prevBmmShut = (bool)bmmShut.GetValue(null);
            _prevPsm = (PassiveSkillManager)psmInst.GetValue(null); _prevPsmShut = (bool)psmShut.GetValue(null);
            _prevCm = (CombatManager)cmInst.GetValue(null); _prevCmShut = (bool)cmShut.GetValue(null);

            _gmGo = new GameObject("[TestGM]") { hideFlags = HideFlags.HideAndDontSave };
            _gm = _gmGo.AddComponent<GameManager>();
            gmShut.SetValue(null, false); gmInst.SetValue(null, _gm);

            _mpmGo = new GameObject("[TestMPM]") { hideFlags = HideFlags.HideAndDontSave };
            _mpm = _mpmGo.AddComponent<MetaProgressManager>();
            mpmShut.SetValue(null, false); mpmInst.SetValue(null, _mpm);
            _mpm.Load();

            _bmmGo = new GameObject("[TestBMM]") { hideFlags = HideFlags.HideAndDontSave };
            _bmm = _bmmGo.AddComponent<BattleModifierManager>();
            bmmShut.SetValue(null, false); bmmInst.SetValue(null, _bmm);

            _psmGo = new GameObject("[TestPSM]") { hideFlags = HideFlags.HideAndDontSave };
            _psm = _psmGo.AddComponent<PassiveSkillManager>();
            psmShut.SetValue(null, false); psmInst.SetValue(null, _psm);

            _cmGo = new GameObject("[TestCM]") { hideFlags = HideFlags.HideAndDontSave };
            _cm = _cmGo.AddComponent<CombatManager>();
            cmShut.SetValue(null, false); cmInst.SetValue(null, _cm);
            _cm.OnCombatEnd += _ => { };

            ItemDatabase.Instance.LoadFromJson();
        }

        [TearDown]
        public void TearDown()
        {
            if (_cm != null && _cm.IsCombatActive) _cm.QaAbortCombat();

            typeof(CombatManager).GetField("instance", StaticNonPublic).SetValue(null, _prevCm);
            typeof(CombatManager).GetField("_shuttingDown", StaticNonPublic).SetValue(null, _prevCmShut);
            typeof(PassiveSkillManager).GetField("instance", StaticNonPublic).SetValue(null, _prevPsm);
            typeof(PassiveSkillManager).GetField("_shuttingDown", StaticNonPublic).SetValue(null, _prevPsmShut);
            typeof(BattleModifierManager).GetField("instance", StaticNonPublic).SetValue(null, _prevBmm);
            typeof(BattleModifierManager).GetField("_shuttingDown", StaticNonPublic).SetValue(null, _prevBmmShut);
            typeof(MetaProgressManager).GetField("_instance", StaticNonPublic).SetValue(null, _prevMpm);
            typeof(MetaProgressManager).GetField("_shuttingDown", StaticNonPublic).SetValue(null, _prevMpmShut);
            typeof(GameManager).GetField("_instance", StaticNonPublic).SetValue(null, _prevGm);
            typeof(GameManager).GetField("_shuttingDown", StaticNonPublic).SetValue(null, _prevGmShut);

            if (_cmGo != null) UnityEngine.Object.DestroyImmediate(_cmGo);
            if (_psmGo != null) UnityEngine.Object.DestroyImmediate(_psmGo);
            if (_bmmGo != null) UnityEngine.Object.DestroyImmediate(_bmmGo);
            if (_mpmGo != null) UnityEngine.Object.DestroyImmediate(_mpmGo);
            if (_gmGo != null) UnityEngine.Object.DestroyImmediate(_gmGo);

            GameHooks.LethalParryEnabled = _prevLethalParry;
            GameHooks.MetaPersistenceDisabled = _prevMetaDisabled;
            GameRng.ClearSeed();
        }

        private void SetRun(RunState run)
            => typeof(GameManager).GetProperty("Run").SetValue(_gm, run);

        private void SetAttackPower(int atk)
        {
            typeof(CombatManager).GetField("playerAttackPower", InstanceNonPublic).SetValue(_cm, atk);
            if (_psm.Context != null) _psm.Context.supportState.weaponAtk = atk;
        }

        private static EnemyData MakeEnemy(string id, int maxHp, int def = 0, List<EnemyPassiveEntry> passives = null)
        {
            return new EnemyData
            {
                id = id,
                displayName = id,
                maxHP = maxHp,
                baseAttack = 0,
                attackRollMin = 0,
                attackRollMax = 0,
                defense = def,
                threat = 0,
                passiveSkills = passives ?? new List<EnemyPassiveEntry>(),
            };
        }

        private static int[] PlugFirstAttack(List<string> board, int[] dice)
        {
            var slots = new int[dice.Length];
            for (int i = 0; i < slots.Length; i++) slots[i] = -1;
            for (int s = 0; s < board.Count; s++)
            {
                var d = TerminalCards.Get(board[s]);
                if (d != null && d.kind == TerminalKind.Attack) { slots[0] = s; break; }
            }
            Assert.That(slots[0], Is.GreaterThanOrEqualTo(0), "場に攻撃端子が 1 枚以上ある前提");
            return slots;
        }

        private static int[] PlugAllAttacks(List<string> board, int[] dice)
        {
            var atkSlots = new List<int>();
            for (int s = 0; s < board.Count; s++)
            {
                var d = TerminalCards.Get(board[s]);
                if (d != null && d.kind == TerminalKind.Attack) atkSlots.Add(s);
            }
            var slots = new int[dice.Length];
            for (int i = 0; i < dice.Length; i++) slots[i] = i < atkSlots.Count ? atkSlots[i] : -1;
            Assert.That(atkSlots.Count, Is.GreaterThan(0), "場に攻撃端子が 1 枚以上ある前提");
            return slots;
        }

        private static int[] PlugOneAttackAndOneBlock(List<string> board, int[] dice)
        {
            var slots = new int[dice.Length];
            for (int i = 0; i < slots.Length; i++) slots[i] = -1;
            int atk = -1, blk = -1;
            for (int s = 0; s < board.Count; s++)
            {
                var d = TerminalCards.Get(board[s]);
                if (d == null) continue;
                if (atk < 0 && d.kind == TerminalKind.Attack) atk = s;
                else if (blk < 0 && d.kind == TerminalKind.Block) blk = s;
            }
            Assert.That(atk, Is.GreaterThanOrEqualTo(0), "場に攻撃端子がある前提");
            Assert.That(blk, Is.GreaterThanOrEqualTo(0), "場に防御端子がある前提");
            slots[0] = atk;
            if (dice.Length > 1) slots[1] = blk;
            return slots;
        }

        /// <summary>対話ターンを開始して判断停止状態へ進め、盤面構築後の配線 <paramref name="buildSlots"/> に対する予測と実解決結果を両方取得する。</summary>
        private (EnemyDamagePreview preview, int actualHpLoss, int actualShieldLoss, int rawPlaceholderAtk) RunInteractiveParity(
            Func<List<string>, int[], int[]> buildSlots,
            bool advanceToWiringPauseFirst = false,
            Action<CombatContext> mutateBeforePreview = null)
        {
            bool paused = _cm.BeginInteractiveTurn();
            Assert.That(paused, Is.True, "対話ターンは判断で停止するはず");

            if (advanceToWiringPauseFirst && _cm.PendingDecision.kind == TurnPauseKind.Reroll)
                _cm.AnswerReroll(false);

            var p = _cm.PendingDecision;
            var ctx = _psm.Context;
            mutateBeforePreview?.Invoke(ctx);

            var board = p.board ?? _cm.TerminalDeck.board;
            var slots = buildSlots(board, p.playerDice);
            var env = _cm.TerminalEnvNow(ctx, p.tele.enemyAttackValue);
            var st = p.terminalState ?? _cm.TerminalDeck.state;
            var outcome = TerminalCards.Resolve(board, slots, p.playerDice, env, st.Clone(), null);

            int rawPlaceholder = outcome.attackDice > 0 ? _cm.PlayerAttackPower + outcome.attackAdd : 0;
            int hpBefore = _cm.EnemyHP;
            int shieldBefore = ctx.vescaShield;

            var preview = _cm.PreviewEnemyDamage(ctx, outcome, in env, p.playerDice, p.playerFaceIdx);

            if (_cm.PendingDecision.kind == TurnPauseKind.Reroll)
                _cm.AnswerReroll(false);
            if (_cm.IsAwaitingDecision && _cm.PendingDecision.kind == TurnPauseKind.Wiring)
                _cm.AnswerWiringSlots(slots);

            int hpAfter = _cm.EnemyHP;
            // 敵撃破で FinishCombat が _psm.Context を null にした場合も、保持していた ctx からシールド残量を読む
            int shieldAfter = Math.Max(0, ctx.vescaShield);
            return (preview, hpBefore - hpAfter, Math.Max(0, shieldBefore - shieldAfter), rawPlaceholder);
        }

        [Test]
        public void ZeroSideEffects_DoesNotMutateLiveContextOrCounters()
        {
            SetRun(new RunState
            {
                ownedPassiveItems = new List<string> { ItemIds.PoisonRing, ItemIds.SupportSignalTag },
                terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Attack, TerminalIds.Block, TerminalIds.Charge },
            });
            var enemy = MakeEnemy("test_pure", 400, def: 12);
            _cm.StartCombat(enemy, playerMaxHP: 100, playerDiceCount: 3, playerDiceMax: 6, playerCritRate: 0f,
                equippedDiceFaces: AllFours);
            SetAttackPower(6);
            bool paused = _cm.BeginInteractiveTurn();
            Assert.That(paused, Is.True);

            var ctx = _psm.Context;
            ctx.vescaShield = 15;
            ctx.enemyBleedStacks = 5;
            ctx.AddStatus(StatusTarget.Enemy, StatusRegistry.PoisonId, 28);
            ctx.rinkaiThreshold = 30;
            ctx.rinkaiMeter = 29;
            ctx.AddCharge(8);

            var p = _cm.PendingDecision;
            var env = _cm.TerminalEnvNow(ctx, p.tele.enemyAttackValue);
            var slots = PlugAllAttacks(_cm.TerminalDeck.board, p.playerDice);
            var outcome = TerminalCards.Resolve(_cm.TerminalDeck.board, slots, p.playerDice, env, _cm.TerminalDeck.state.Clone(), null);

            int hp0 = _cm.EnemyHP;
            int sh0 = ctx.vescaShield;
            int psn0 = ctx.EnemyPoison;
            int bld0 = ctx.enemyBleedStacks;
            int chg0 = ctx.GetCharge();
            int meter0 = ctx.rinkaiMeter;
            int blockAdd0 = outcome.blockAdd;
            long det0 = CombatManager.DetonateFired;
            long burst0 = CombatManager.BurstFired;
            long chgSpent0 = CombatContext.ChargeSpentTotal;
            long turnsEval0 = YachtRoleEffects.TurnsEvaluated;

            var prev1 = _cm.PreviewEnemyDamage(ctx, outcome, in env, p.playerDice, p.playerFaceIdx);
            var prev2 = _cm.PreviewEnemyDamage(ctx, outcome, in env, p.playerDice, p.playerFaceIdx);

            Assert.That(prev1.valid, Is.True);
            Assert.That(prev1.hpCut, Is.GreaterThan(0));
            Assert.That(prev2.hpCut, Is.EqualTo(prev1.hpCut), "2回呼んでも同じ結果 (冪等)");
            Assert.That(prev2.shieldCut, Is.EqualTo(prev1.shieldCut));
            Assert.That(_cm.EnemyHP, Is.EqualTo(hp0));
            Assert.That(ctx.vescaShield, Is.EqualTo(sh0));
            Assert.That(ctx.EnemyPoison, Is.EqualTo(psn0));
            Assert.That(ctx.enemyBleedStacks, Is.EqualTo(bld0));
            Assert.That(ctx.GetCharge(), Is.EqualTo(chg0));
            Assert.That(ctx.rinkaiMeter, Is.EqualTo(meter0));
            Assert.That(outcome.blockAdd, Is.EqualTo(blockAdd0));
            Assert.That(CombatManager.DetonateFired, Is.EqualTo(det0));
            Assert.That(CombatManager.BurstFired, Is.EqualTo(burst0));
            Assert.That(CombatContext.ChargeSpentTotal, Is.EqualTo(chgSpent0));
            Assert.That(YachtRoleEffects.TurnsEvaluated, Is.EqualTo(turnsEval0));
            Assert.That(ReferenceEquals(_psm.Context, ctx), Is.True);
        }

        [Test]
        public void HighDefenseEnemy_ExactParity_FixesPlaceholderOverestimate()
        {
            SetRun(new RunState
            {
                terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Block, TerminalIds.Charge },
            });
            var enemy = MakeEnemy("test_high_def", 300, def: 30);
            _cm.StartCombat(enemy, playerMaxHP: 100, playerDiceCount: 1, playerDiceMax: 6, playerCritRate: 0f,
                equippedDiceFaces: AllFours);
            SetAttackPower(6);

            var (preview, actualHp, _, rawPlaceholder) = RunInteractiveParity(PlugFirstAttack);

            Assert.That(preview.valid, Is.True);
            Assert.That(actualHp, Is.GreaterThan(0));
            Assert.That(rawPlaceholder, Is.GreaterThan(actualHp), "旧仮置き値は高防御敵で実ダメージを過大評価していた");
            Assert.That(preview.hpCut, Is.EqualTo(actualHp), "新予測は高防御軽減後の実削れと完全一致");
        }

        [Test]
        public void MultiHit_PolishOilOutgoingFinal_ExactParity()
        {
            SetRun(new RunState
            {
                terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Attack, TerminalIds.Attack, TerminalIds.Block },
            });
            var enemy = MakeEnemy("test_multihit", 500, def: 10);
            _cm.StartCombat(enemy, playerMaxHP: 100, playerDiceCount: 3, playerDiceMax: 6, playerCritRate: 0f,
                equippedDiceFaces: NoRoleFaces);
            SetAttackPower(5);

            var (preview, actualHp, _, rawPlaceholder) = RunInteractiveParity(PlugAllAttacks, mutateBeforePreview: ctx =>
            {
                ctx.polishArmed = true;           // 1撃目のみ +150%
                ctx.consDmgMultPct = 30;          // 全撃の最終与ダメ +30%
                ctx.AddOutgoingPct(0.45f);        // 与ダメ池 +45%
                ctx.finalDamagePct += 20;         // 最終与ダメ +20%
                ctx.attackDicePct = 0.5f;         // 出目 +50%
            });

            Assert.That(preview.valid, Is.True);
            Assert.That(actualHp, Is.GreaterThan(rawPlaceholder * 2), "多段ヒット+各種倍率は旧仮置き値の2倍超");
            Assert.That(preview.hpCut, Is.EqualTo(actualHp), "多段ヒット + 瞬間研磨剤(1撃目のみ) + 鬼火の油 + 与ダメ池 + 最終与ダメが完全一致");
        }

        [Test]
        public void OptionACrit_ProbabilisticIsGuaranteedFloor_AndGuaranteedAppliesCrit()
        {
            int nonCritSeen = 0, critSeen = 0;
            for (int seed = 1; seed <= 12; seed++)
            {
                GameRng.BeginRun(seed);
                SetRun(new RunState
                {
                    terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Block },
                });
                var enemy = MakeEnemy("test_prob_crit", 300, def: 5);
                _cm.StartCombat(enemy, playerMaxHP: 100, playerDiceCount: 1, playerDiceMax: 6, playerCritRate: 0.50f,
                    equippedDiceFaces: AllFours);
                SetAttackPower(8);

                var (preview, actualHp, _, _) = RunInteractiveParity(PlugFirstAttack);
                Assert.That(preview.hpCut, Is.GreaterThan(0));
                Assert.That(actualHp, Is.GreaterThanOrEqualTo(preview.hpCut), $"seed={seed}: 確率会心で実削れが予測下限を下回ってはならない");
                if (_cm.LastInteractiveResult.HasValue && _cm.LastInteractiveResult.Value.isCritical)
                {
                    critSeen++;
                    Assert.That(actualHp, Is.GreaterThan(preview.hpCut), "会心時は下限予測を上回る");
                }
                else
                {
                    nonCritSeen++;
                    Assert.That(actualHp, Is.EqualTo(preview.hpCut), "非会心時は確定下限予測と完全一致");
                }
                _cm.QaAbortCombat();
            }
            Assert.That(nonCritSeen, Is.GreaterThan(0), "テスト内で非会心ケースも確認");
            Assert.That(critSeen, Is.GreaterThan(0), "テスト内で会心ケースも確認");

            SetRun(new RunState
            {
                terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Block },
            });
            var enemy2 = MakeEnemy("test_guar_crit", 300, def: 20);
            _cm.StartCombat(enemy2, playerMaxHP: 100, playerDiceCount: 1, playerDiceMax: 6, playerCritRate: 1.0f,
                equippedDiceFaces: AllFours);
            SetAttackPower(8);
            var (prevGuar, actualGuar, _, _) = RunInteractiveParity(PlugFirstAttack, mutateBeforePreview: ctx =>
            {
                ctx.accumulatedValues[CombatManager.TacticNeedleKey] = 1f; // 確定会心 + 防御無視
            });
            Assert.That(actualGuar, Is.GreaterThan(0));
            Assert.That(prevGuar.hpCut, Is.EqualTo(actualGuar), "確定会心 + 急所突きの針は完全一致");
        }

        [Test]
        public void BossDownAndVescaShieldAndHalfDamage_ExactShieldAndHpParity()
        {
            SetRun(new RunState
            {
                terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Attack, TerminalIds.Block },
            });
            var enemy = MakeEnemy("test_vesca_def", 500, def: 10);
            _cm.StartCombat(enemy, playerMaxHP: 100, playerDiceCount: 2, playerDiceMax: 6, playerCritRate: 0f,
                equippedDiceFaces: AllFours);
            SetAttackPower(10);

            bool savedTaken = BossDown.TakenMulNow;
            try
            {
                var (preview, actualHp, actualShield, _) = RunInteractiveParity(PlugAllAttacks, mutateBeforePreview: ctx =>
                {
                    BossDown.TakenMulNow = true;
                    ctx.vescaHalvesDamageThisTurn = true;
                    ctx.vescaShield = 14;
                });

                Assert.That(preview.shieldCut, Is.EqualTo(actualShield), "シールド吸収予測が実戦闘と完全一致");
                Assert.That(preview.hpCut, Is.EqualTo(actualHp), "ダウン×1.5 + 天与の盾半減 + シールド超過HP削れが実戦闘と完全一致");
                Assert.That(preview.shieldCut, Is.EqualTo(14), "シールド 14 全吸収");
                Assert.That(preview.hpCut, Is.GreaterThan(0), "超過分が HP を削る");
            }
            finally
            {
                BossDown.TakenMulNow = savedTaken;
            }
        }

        [Test]
        public void HeatBurst_Bleed_AndPoisonRingDetonate_ExactParity()
        {
            SetRun(new RunState
            {
                ownedPassiveItems = new List<string> { ItemIds.PoisonRing, ItemIds.HeatKettle },
                terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Block, TerminalIds.Charge },
            });
            var enemy = MakeEnemy("test_multi_channel", 600, def: 8);
            _cm.StartCombat(enemy, playerMaxHP: 100, playerDiceCount: 2, playerDiceMax: 6, playerCritRate: 0f,
                equippedDiceFaces: AllFours);
            SetAttackPower(8);

            var (preview, actualHp, _, _) = RunInteractiveParity(PlugFirstAttack, mutateBeforePreview: ctx =>
            {
                ctx.rinkaiThreshold = 30;
                ctx.rinkaiMeter = 29;
                ctx.AddStatus(StatusTarget.Enemy, StatusRegistry.PoisonId, PoisonCore.RingNeed);
                ctx.enemyBleedStacks = 9;
            });

            Assert.That(preview.heatDmg, Is.GreaterThan(0), "臨界爆発チャネルが含まれる");
            Assert.That(preview.bleedDmg, Is.GreaterThan(0), "出血チャネルが含まれる");
            Assert.That(preview.pendingDmg, Is.GreaterThan(0), "毒指輪の自動起爆チャネルが含まれる");
            Assert.That(preview.hpCut, Is.EqualTo(actualHp), "主攻撃 + 臨界爆発 + 過熱赤熱 + 出血 + 毒起爆の合計が完全一致");
        }

        [Test]
        public void RoleYacht_BypassesShield_AndMatchesRealTurn()
        {
            SetRun(new RunState
            {
                terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Block },
            });
            var enemy = MakeEnemy("test_yacht", 400, def: 15);
            var tiers = new[]
            {
                DiceFaceParts.Tier.T3, DiceFaceParts.Tier.T3, DiceFaceParts.Tier.T3,
                DiceFaceParts.Tier.T3, DiceFaceParts.Tier.T3, DiceFaceParts.Tier.T3,
            };
            _cm.StartCombat(enemy, playerMaxHP: 100, playerDiceCount: 3, playerDiceMax: 6, playerCritRate: 0f,
                equippedDiceFaces: AllOnes, equippedFaceTiers: tiers);
            SetAttackPower(4);

            var (preview, actualHp, actualShield, _) = RunInteractiveParity(PlugFirstAttack, mutateBeforePreview: ctx =>
            {
                ctx.vescaShield = 50;
            });

            Assert.That(preview.yachtDmg, Is.GreaterThan(0), "役〈極〉の削りが計上される");
            Assert.That(actualShield, Is.GreaterThan(0), "主攻撃がシールドを削る");
            Assert.That(preview.shieldCut, Is.EqualTo(actualShield), "主攻撃によるシールド吸収が完全一致");
            Assert.That(preview.hpCut, Is.EqualTo(actualHp), "シールド貫通の役〈極〉HP 削れが完全一致");
        }

        [Test]
        public void RoleEffects_AttackPursuitShatter_ExactParity()
        {
            var tiers = new[]
            {
                DiceFaceParts.Tier.T3, DiceFaceParts.Tier.T3, DiceFaceParts.Tier.T3,
                DiceFaceParts.Tier.T3, DiceFaceParts.Tier.T3, DiceFaceParts.Tier.T3,
            };

            SetRun(new RunState { terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Block } });
            _cm.StartCombat(MakeEnemy("test_pursuit", 400, def: 12), 100, 3, 6, 0f, AllThrees, equippedFaceTiers: tiers);
            SetAttackPower(6);
            var (p3, a3, _, _) = RunInteractiveParity(PlugFirstAttack);
            Assert.That(a3, Is.GreaterThan(0));
            Assert.That(p3.hpCut, Is.EqualTo(a3), "役〈追撃・揃〉完全一致");
            _cm.QaAbortCombat();

            SetRun(new RunState { terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Block } });
            _cm.StartCombat(MakeEnemy("test_attack_role", 400, def: 12), 100, 3, 6, 0f, AllFours, equippedFaceTiers: tiers);
            SetAttackPower(6);
            var (p4, a4, _, _) = RunInteractiveParity(PlugFirstAttack);
            Assert.That(a4, Is.GreaterThan(0));
            Assert.That(p4.hpCut, Is.EqualTo(a4), "役〈攻め・揃〉(確定会心+100%) 完全一致");
            _cm.QaAbortCombat();

            SetRun(new RunState { terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Block } });
            _cm.StartCombat(MakeEnemy("test_shatter_role", 400, def: 40), 100, 3, 6, 0f, AllSevens, equippedFaceTiers: tiers);
            SetAttackPower(6);
            var (p7, a7, _, _) = RunInteractiveParity(PlugFirstAttack);
            Assert.That(a7, Is.GreaterThan(0));
            Assert.That(p7.hpCut, Is.EqualTo(a7), "役〈破砕・揃〉(防御全無視) 完全一致");
        }

        [Test]
        public void EnemyPassives_EliteWraithCap1_AndRoleSealOverride_ExactParity()
        {
            var wraith = MakeEnemy("test_wraith", 200, def: 0, passives: new List<EnemyPassiveEntry>
            {
                new EnemyPassiveEntry { internalName = "EliteWraith", skillName = "霊体" },
            });
            SetRun(new RunState { terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Block } });
            _cm.StartCombat(wraith, 100, 1, 6, 0f, AllFours);
            SetAttackPower(20);
            _cm.WiringPolicy = (d, t) => new WiringPlan { slots = new[] { -1 } };
            _cm.ExecuteTurn();
            _cm.WiringPolicy = null;

            var (prevGhost, actualGhost, _, _) = RunInteractiveParity(PlugFirstAttack);
            Assert.That(actualGhost, Is.EqualTo(1), "T2 霊体ターンは実ダメージ 1");
            Assert.That(prevGhost.hpCut, Is.EqualTo(1), "予測も敵パッシブ OnPreReceiveDamage (霊体=1) を正確に反映");
            _cm.QaAbortCombat();

            var wraith2 = MakeEnemy("test_wraith_seal", 200, def: 0, passives: new List<EnemyPassiveEntry>
            {
                new EnemyPassiveEntry { internalName = "EliteWraith", skillName = "霊体" },
            });
            var tiers = new[]
            {
                DiceFaceParts.Tier.T3, DiceFaceParts.Tier.T3, DiceFaceParts.Tier.T3,
                DiceFaceParts.Tier.T3, DiceFaceParts.Tier.T3, DiceFaceParts.Tier.T3,
            };
            SetRun(new RunState { terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Block } });
            _cm.StartCombat(wraith2, 100, 3, 6, 0f, AllTwos, equippedFaceTiers: tiers);
            SetAttackPower(20);
            _cm.WiringPolicy = (d, t) => new WiringPlan { slots = new[] { -1, -1, -1 } };
            _cm.ExecuteTurn();
            _cm.WiringPolicy = null;

            var (prevSealed, actualSealed, _, _) = RunInteractiveParity(PlugFirstAttack);
            Assert.That(actualSealed, Is.GreaterThan(10), "役〈封じ〉で霊体が止まりフルダメージ");
            Assert.That(prevSealed.hpCut, Is.EqualTo(actualSealed), "役〈封じ〉による敵パッシブ停止も予測が完全一致");
        }

        [Test]
        public void EnemyPassive_SaintGeorgesPhase1Mitigation_ExactParity()
        {
            var sg = MakeEnemy("test_sg", 500, def: 5, passives: new List<EnemyPassiveEntry>
            {
                new EnemyPassiveEntry { internalName = "SaintGeorgesPhases", skillName = "コントラタック" },
            });
            SetRun(new RunState { terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Block } });
            _cm.StartCombat(sg, 100, 1, 6, 0f, AllFours);
            SetAttackPower(20);

            var (preview, actualHp, _, rawPlaceholder) = RunInteractiveParity(PlugFirstAttack);
            Assert.That(actualHp, Is.GreaterThan(0));
            Assert.That(rawPlaceholder, Is.GreaterThan(actualHp), "構え1 (-45%) で大きく軽減される");
            Assert.That(preview.hpCut, Is.EqualTo(actualHp), "サン=ジョリオラ構え1 (-45%) と完全一致");
        }

        [Test]
        public void WeaponFamilies_RyusenSwordShieldDagger_ExactParity()
        {
            // 1) 竜閃: 画竜点睛 (+300% 最終与ダメ) + 無我無心 (他端子出目 ×200% 加算) + 会心 100%
            SetRun(new RunState
            {
                equippedWeaponId = ItemIds.Ryusen,
                terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Block, TerminalIds.Charge },
            });
            _cm.StartCombat(MakeEnemy("test_ryusen", 800, def: 10), 100, 2, 6, 1.0f, AllSixes);
            var (pRyu, aRyu, _, rawRyu) = RunInteractiveParity(PlugOneAttackAndOneBlock);
            Assert.That(aRyu, Is.GreaterThan(rawRyu * 3), "竜閃の画竜点睛+無我無心+確定会心は仮置き値を大きく上回る");
            Assert.That(pRyu.hpCut, Is.EqualTo(aRyu), "竜閃 (画竜点睛 + 無我無心 + 確定会心) が実戦闘と完全一致");
            _cm.QaAbortCombat();

            // 2) 剣 T4 (デュランダル): 間合 + 一対一 + 切り返し + 不滅の刃
            SetRun(new RunState
            {
                equippedWeaponId = ItemIds.WeaponSwordT4,
                terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Block, TerminalIds.Charge },
            });
            _cm.StartCombat(MakeEnemy("test_sword", 800, def: 18), 100, 2, 6, 0f, AllFours);
            var (pSwd, aSwd, _, _) = RunInteractiveParity(PlugOneAttackAndOneBlock);
            Assert.That(aSwd, Is.GreaterThan(0));
            Assert.That(pSwd.hpCut, Is.EqualTo(aSwd), "剣 T4 (間合+一対一+切り返し+不滅の刃) が実戦闘と完全一致");
            _cm.QaAbortCombat();

            // 3) 盾 T4 (ドーンブリンガー): シールドバッシュ (防御なしでシールドを攻撃へ変換)
            SetRun(new RunState
            {
                equippedWeaponId = ItemIds.WeaponShieldT4,
                terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Block, TerminalIds.Charge },
            });
            _cm.StartCombat(MakeEnemy("test_shield_bash", 800, def: 10), 100, 2, 6, 0f, AllFours);
            var (pShd, aShd, _, _) = RunInteractiveParity(PlugFirstAttack, mutateBeforePreview: ctx =>
            {
                ctx.RestoreShieldRaw(20);
            });
            Assert.That(aShd, Is.GreaterThan(0));
            Assert.That(pShd.hpCut, Is.EqualTo(aShd), "盾 T4 (シールドバッシュ) が実戦闘と完全一致");
            _cm.QaAbortCombat();

            // 4) 短剣 T4 (ノクタリア): 疾手 + 連刃 + 急所 + 処刑
            SetRun(new RunState
            {
                equippedWeaponId = ItemIds.WeaponDaggerT4,
                terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Attack, TerminalIds.Block },
            });
            _cm.StartCombat(MakeEnemy("test_dagger", 800, def: 20), 100, 2, 6, 0f, AllFours);
            var (pDag, aDag, _, _) = RunInteractiveParity(PlugAllAttacks);
            Assert.That(aDag, Is.GreaterThan(0));
            Assert.That(pDag.hpCut, Is.EqualTo(aDag), "短剣 T4 (疾手+連刃+急所) が実戦闘と完全一致");
        }

        [Test]
        public void SupportAxis_WiredAndOnHitVolley_ExactParity()
        {
            SetRun(new RunState
            {
                ownedPassiveItems = new List<string>
                {
                    ItemIds.SupportSignalTag,
                    ItemIds.SupportHipQuiver,
                    ItemIds.SupportWarFan,
                },
                terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Block, TerminalIds.Charge },
            });
            var enemy = MakeEnemy("test_support", 500, def: 10);
            _cm.StartCombat(enemy, 100, 2, 6, 0f, AllFours);
            SetAttackPower(6);

            var (preview, actualHp, _, _) = RunInteractiveParity(PlugOneAttackAndOneBlock);
            Assert.That(preview.supportDmg, Is.GreaterThan(0), "援護射撃ダメージが含まれる");
            Assert.That(preview.hpCut, Is.EqualTo(actualHp), "配線援護 + 軍配倍率 + 攻撃命中援護が実戦闘と完全一致");
        }

        [Test]
        public void DivineTalentThreshold_NeverPromisesBypassingThreshold()
        {
            var vesca = MakeEnemy(BossIds.VescaP3, 300, def: 0, passives: new List<EnemyPassiveEntry>
            {
                new EnemyPassiveEntry { internalName = "DivineTalent", skillName = "天与の才" },
            });
            SetRun(new RunState { terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Block } });
            _cm.StartCombat(vesca, 100, 1, 6, 0f, AllFours);
            SetAttackPower(250);

            var (preview, actualHp, _, _) = RunInteractiveParity(PlugFirstAttack);
            int expectedClampHp = DivineTalent.ClampToThreshold(_psm.Context, 0, 300);
            Assert.That(expectedClampHp, Is.GreaterThan(0), "66% 閾値で踏みとどまる");
            Assert.That(preview.enemyHpAfter, Is.EqualTo(_cm.EnemyHP), "予測残り HP が天与の才クランプと一致");
            Assert.That(preview.hpCut, Is.EqualTo(actualHp), "天与の才の踏みとどまりを跨ぐ嘘の致死を出さない");
        }

        [Test]
        public void StressParity_25MixedBuildTurns_ExactMatchAndZeroOverestimate()
        {
            string[] weapons = { ItemIds.WeaponSwordT4, ItemIds.WeaponAxeT4, ItemIds.WeaponDaggerT4, ItemIds.WeaponShieldT4, ItemIds.Ryusen };
            string[][] relicSets =
            {
                new[] { ItemIds.PoisonRing, ItemIds.PoisonBlowpipe },
                new[] { ItemIds.HeatKettle, ItemIds.HeatMold },
                new[] { ItemIds.SupportSignalTag, ItemIds.SupportHipQuiver, ItemIds.SupportWarFan },
                new[] { ItemIds.BleedSakura, ItemIds.BleedWedge },
                new[] { ItemIds.ChargeDrum, ItemIds.ChargeWhip },
            };

            for (int i = 0; i < 25; i++)
            {
                GameRng.BeginRun(100 + i);
                string w = weapons[i % weapons.Length];
                var relics = new List<string>(relicSets[i % relicSets.Length]);
                SetRun(new RunState
                {
                    equippedWeaponId = w,
                    ownedPassiveItems = relics,
                    terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Attack, TerminalIds.Block, TerminalIds.Charge, TerminalIds.Stoker },
                });

                int def = (i % 5) * 6;
                var enemy = MakeEnemy($"stress_{i}", 1200, def: def);
                float crit = w == ItemIds.Ryusen ? 1.0f : (i % 3 == 0 ? 0.35f : 0f);
                _cm.StartCombat(enemy, 150, 3, 6, crit, NoRoleFaces);

                var (preview, actualHp, actualShield, _) = RunInteractiveParity(
                    i % 2 == 0 ? (Func<List<string>, int[], int[]>)PlugAllAttacks : PlugOneAttackAndOneBlock,
                    mutateBeforePreview: ctx =>
                    {
                        ctx.vescaShield = (i % 4) * 5;
                        ctx.vescaHalvesDamageThisTurn = (i % 5 == 4);
                        ctx.enemyBleedStacks = (i % 4) * 4;
                        ctx.AddStatus(StatusTarget.Enemy, StatusRegistry.PoisonId, (i % 3) * 14);
                        if (ctx.rinkaiThreshold > 0) ctx.rinkaiMeter = Math.Max(0, ctx.rinkaiThreshold - 2);
                        ctx.RestoreShieldRaw((i % 3) * 10);
                    });

                Assert.That(preview.valid, Is.True, $"case {i}");
                if (crit <= 0f || crit >= 1f)
                {
                    Assert.That(preview.hpCut, Is.EqualTo(actualHp), $"case {i} (w={w}, def={def}): 確定ターンは HP 削れ完全一致");
                    Assert.That(preview.shieldCut, Is.EqualTo(actualShield), $"case {i} (w={w}, def={def}): 確定ターンはシールド削れ完全一致");
                }
                else
                {
                    Assert.That(actualHp + actualShield, Is.GreaterThanOrEqualTo(preview.hpCut + preview.shieldCut),
                        $"case {i} (w={w}, crit={crit}): 確率会心ターンで実削れが下限予測を下回らない");
                }
                if (_cm.IsCombatActive) _cm.QaAbortCombat();
            }
        }
    }
}
#endif
