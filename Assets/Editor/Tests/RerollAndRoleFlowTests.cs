#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSystem;
using GameLoop;
using ItemSystem;
using ItemSystem.PassiveSkills;
using ItemSystem.PassiveSkills.Effects;
using MetaProgression;
using NUnit.Framework;
using UI.Game2D;
using UI.Game2D.Battle;
using UnityEngine;

namespace AutoTest.EditorTests
{
    /// <summary>
    /// 振り直し常時解禁・右列ボタン配置・役演出の解決同期・自機被ダメ/回復/攻め見込みの
    /// パリティおよびレイアウト非干渉を検証する EditMode テスト。
    /// </summary>
    [TestFixture]
    public sealed class RerollAndRoleFlowTests
    {
        private static readonly int[] AllFives = { 5, 5, 5, 5, 5, 5 };
        private static readonly int[] AllFours = { 4, 4, 4, 4, 4, 4 };
        private static readonly int[] AllEights = { 8, 8, 8, 8, 8, 8 };
        private static readonly int[] AllSevens = { 7, 7, 7, 7, 7, 7 };
        private static readonly int[] AllTwos = { 2, 2, 2, 2, 2, 2 };
        private static readonly BindingFlags StaticNonPublic = BindingFlags.Static | BindingFlags.NonPublic;
        private static readonly BindingFlags InstanceNonPublic = BindingFlags.Instance | BindingFlags.NonPublic;

        private GameObject _gmGo, _mpmGo, _bmmGo, _psmGo, _cmGo, _simGo;
        private GameManager _gm;
        private MetaProgressManager _mpm;
        private BattleModifierManager _bmm;
        private PassiveSkillManager _psm;
        private CombatManager _cm;
        private Game2DBattleSim _sim;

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
            GameRng.SetMasterSeed(0x5245524F4C4C5453UL);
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

            if (_simGo != null) UnityEngine.Object.DestroyImmediate(_simGo);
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

        private void SetPlayerAttack(int atk)
            => typeof(CombatManager).GetField("playerAttackPower", InstanceNonPublic).SetValue(_cm, atk);

        private void SetPlayerHp(int hp)
        {
            typeof(CombatManager).GetField("playerHP", InstanceNonPublic).SetValue(_cm, hp);
            if (_psm.Context != null) _psm.Context.playerCurrentHP = hp;
        }

        private static EnemyData MakeEnemy(int hp = 200, int baseAtk = 15, int def = 0, string id = "test_dummy", int heavyPeriod = 0, float heavyMul = 0f, List<EnemyPassiveEntry> passives = null)
        {
            return new EnemyData
            {
                id = id,
                displayName = "テスト敵",
                maxHP = hp,
                baseAttack = baseAtk,
                attackRollMin = 1,
                attackRollMax = 4,
                defense = def,
                diceCount = 2,
                escalationProfile = "normal",
                heavyPeriod = heavyPeriod,
                heavyMul = heavyMul,
                passiveSkills = passives ?? new List<EnemyPassiveEntry>(),
            };
        }

        private RunState SetupBattle(
            int[] diceFaces,
            EnemyData enemy,
            int playerHp = 40,
            int playerMaxHp = 50,
            int playerAtk = 6,
            string[] extraDeck = null)
        {
            var run = new RunState
            {
                playerMaxHP = playerMaxHp,
                playerHP = playerHp,
            };
            if (extraDeck != null)
                foreach (var c in extraDeck) run.terminalDeck.Add(c);

            SetRun(run);
            _cm.StartCombat(enemy, playerMaxHp, 3, 6, 0f, diceFaces);
            SetPlayerAttack(playerAtk);
            SetPlayerHp(playerHp);
            return run;
        }

        private (EnemyDamagePreview preview, TurnResult result, int hpBefore) RunAndComparePlayerTurn(
            int[] forcedDice,
            Func<List<string>, int[]> slotBuilder,
            Action<CombatContext> preTurnMutate = null)
        {
            _cm.BeginInteractiveTurn();
            Assert.That(_cm.IsAwaitingDecision, Is.True);
            var pause = _cm.PendingDecision;
            Assert.That(pause, Is.Not.Null);

            if (forcedDice != null && pause.playerDice != null)
            {
                for (int i = 0; i < pause.playerDice.Length && i < forcedDice.Length; i++)
                    pause.playerDice[i] = forcedDice[i];
            }

            var ctx = _psm.Context;
            preTurnMutate?.Invoke(ctx);
            int hpBefore = _cm.PlayerHP;

            var board = _cm.TerminalDeck.board;
            int[] slots = slotBuilder != null ? slotBuilder(board) : new int[pause.playerDice.Length];
            if (slotBuilder == null)
                for (int i = 0; i < slots.Length; i++) slots[i] = -1;

            var env = _cm.TerminalEnvNow(ctx, pause.tele.enemyAttackValue);
            var st = _cm.TerminalDeck.state.Clone();
            var outcome = TerminalCards.Resolve(board, slots, pause.playerDice, env, st);
            var preview = _cm.PreviewEnemyDamage(ctx, outcome, in env, pause.playerDice, pause.playerFaceIdx);

            // 実戦闘を解決
            if (pause.kind == TurnPauseKind.Reroll)
            {
                _cm.AnswerReroll(false);
                Assert.That(_cm.IsAwaitingDecision, Is.True);
                pause = _cm.PendingDecision;
                if (forcedDice != null && pause.playerDice != null)
                    for (int i = 0; i < pause.playerDice.Length && i < forcedDice.Length; i++)
                        pause.playerDice[i] = forcedDice[i];
            }
            Assert.That(pause.kind, Is.EqualTo(TurnPauseKind.Wiring));
            _cm.AnswerWiringSlots(slots);
            Assert.That(_cm.IsAwaitingDecision, Is.False);
            Assert.That(_cm.LastInteractiveResult.HasValue, Is.True);

            return (preview, _cm.LastInteractiveResult.Value, hpBefore);
        }

        [Test]
        public void SideToggleY_StacksAboveReroll_WithZeroOverlap()
        {
            var reroll = new RectInt(BattleLcdLayout.RerollX, BattleLcdLayout.RerollY, BattleLcdLayout.RerollW, BattleLcdLayout.RerollH);
            var sideAuto = new RectInt(BattleLcdLayout.SideX, BattleLcdLayout.SideY, BattleLcdLayout.SideW, BattleLcdLayout.SideH);
            var esc = new RectInt(BattleLcdLayout.EscRight - BattleLcdLayout.EscW, BattleLcdLayout.EscY, BattleLcdLayout.EscW, BattleLcdLayout.EscH);

            // 案 S1-B 右コンソール: 振り直し (y=178..196) と オート配置 (y=199..217) は 3px 間隔で非干渉
            Assert.That(reroll.yMax, Is.LessThan(sideAuto.y));
            Assert.That(sideAuto.y - reroll.yMax, Is.EqualTo(3));

            // 充電トグル: 再起動 (row=0, y=156..172) / オーバークロック (row=1, y=138..154) が振り直しの直上へ非干渉に積まれる
            int y0 = Game2DBattleLcd.ComputeSideToggleY(showReroll: true, row: 0);
            int y1 = Game2DBattleLcd.ComputeSideToggleY(showReroll: true, row: 1);
            var tog0 = new RectInt(BattleLcdLayout.SideRight - 80, y0, 80, BattleLcdLayout.ReadH);
            var tog1 = new RectInt(BattleLcdLayout.SideRight - 96, y1, 96, BattleLcdLayout.ReadH);

            Assert.That(tog0.Overlaps(reroll), Is.False);
            Assert.That(reroll.y - tog0.yMax, Is.GreaterThanOrEqualTo(2));
            Assert.That(tog1.Overlaps(tog0), Is.False);
            Assert.That(tog0.y - tog1.yMax, Is.EqualTo(2));
            Assert.That(tog1.y, Is.GreaterThan(esc.yMax + 40));

            // 常設コンソール化に伴い showReroll に依らず ReadY=156 起点で一定
            Assert.That(Game2DBattleLcd.ComputeSideToggleY(showReroll: false, row: 0), Is.EqualTo(BattleLcdLayout.ReadY));
            Assert.That(Game2DBattleLcd.ComputeSideToggleY(showReroll: false, row: 1), Is.EqualTo(BattleLcdLayout.ReadY - BattleLcdLayout.ReadStep));
        }

        [Test]
        public void Reroll_AvailableAfterPlugging_AndUnplugsCleanlyOnExecute()
        {
            SetupBattle(AllTwos, MakeEnemy(hp: 200, baseAtk: 10));
            _cm.BeginInteractiveTurn();
            Assert.That(_cm.PendingDecision.kind, Is.EqualTo(TurnPauseKind.Reroll));
            Assert.That(_cm.PendingDecision.rerollsLeft, Is.GreaterThanOrEqualTo(1));

            _simGo = new GameObject("[TestSim]") { hideFlags = HideFlags.HideAndDontSave };
            _sim = _simGo.AddComponent<Game2DBattleSim>();
            typeof(Game2DBattleSim).GetMethod("TakeBoard", InstanceNonPublic).Invoke(_sim, new object[] { _cm });
            typeof(Game2DBattleSim).GetMethod("SyncDecision", InstanceNonPublic).Invoke(_sim, new object[] { _cm, true });
            _sim.phase = Game2DBattleSim.P.Wire;
            _sim.rolled = true;
            _sim.playerHp = _cm.PlayerHP;
            _sim.playerMax = _cm.PlayerMaxHP;

            // 仮挿し・トグル・残す印を設定しても「決める」前なら CanRerollNow == true
            int atkSlot = _sim.board.IndexOf(TerminalIds.Attack);
            Assert.That(atkSlot, Is.GreaterThanOrEqualTo(0));
            Assert.That(_sim.PlugDie(0, atkSlot), Is.True);
            _sim.rebootSel = atkSlot;
            _sim.overclockOn = true;
            int keepIdx = _sim.board.Count - 1;
            _sim.keepMark[keepIdx] = true;

            Assert.That(_sim.slot[0], Is.EqualTo(atkSlot));
            Assert.That(_sim.CanRerollNow, Is.True, "仮挿し後でも「決める」前なら振り直し可能であるべき");

            int genBefore = _sim.rollGeneration;
            int rrBefore = _sim.rerollsLeft;
            _sim.Reroll();

            Assert.That(_sim.rollGeneration, Is.GreaterThan(genBefore));
            Assert.That(_sim.rerollsLeft, Is.EqualTo(rrBefore - 1));
            for (int i = 0; i < _sim.slot.Length; i++)
                Assert.That(_sim.slot[i], Is.EqualTo(-1), "振り直し実行時に仮挿しスロットが自動解除されるべき");
            Assert.That(_sim.rebootSel, Is.EqualTo(ChargeCore.RebootNone));
            Assert.That(_sim.overclockOn, Is.False);
            Assert.That(_sim.keepMark[keepIdx], Is.True, "「残す」印は振り直しで消さない");
        }

        [Test]
        public void PlayerPreview_RoleGuardPair_MatchesRealCombat()
        {
            SetupBattle(AllFives, MakeEnemy(hp: 200, baseAtk: 16), playerHp: 45, playerMaxHp: 50);
            var (preview, result, hpBefore) = RunAndComparePlayerTurn(
                forcedDice: new[] { 5, 5, 2 },
                slotBuilder: null);

            Assert.That(preview.valid, Is.True);
            Assert.That(preview.player.valid, Is.True);
            Assert.That(preview.player.guardCutPct, Is.EqualTo(40));
            Assert.That(preview.player.mitigated, Is.GreaterThan(0));
            Assert.That(preview.player.netIncoming, Is.LessThan(preview.player.rawIncoming));
            Assert.That(preview.player.hpAfter, Is.EqualTo(result.playerHPAfter),
                $"守り・対 (-40%) 予測 HP {preview.player.hpAfter} vs 実戦 {result.playerHPAfter} (開始 {hpBefore}, 元攻 {preview.player.rawIncoming}, 純被弾 {preview.player.netIncoming})");
        }

        [Test]
        public void PlayerPreview_RoleGuardTriple_PredictsZeroDirectDamage()
        {
            SetupBattle(AllFives, MakeEnemy(hp: 200, baseAtk: 20), playerHp: 45, playerMaxHp: 50);
            var (preview, result, hpBefore) = RunAndComparePlayerTurn(
                forcedDice: new[] { 5, 5, 5 },
                slotBuilder: null);

            Assert.That(preview.player.valid, Is.True);
            Assert.That(preview.player.guardCutPct, Is.EqualTo(100));
            Assert.That(preview.player.rawIncoming, Is.GreaterThan(0));
            Assert.That(preview.player.netIncoming, Is.EqualTo(0));
            Assert.That(preview.player.mitigated, Is.EqualTo(preview.player.rawIncoming));
            Assert.That(preview.player.hpAfter, Is.EqualTo(hpBefore));
            Assert.That(result.playerHPAfter, Is.EqualTo(hpBefore));
        }

        [Test]
        public void PlayerPreview_RoleGuardTriple_DoesNotCutUnmitigableBlazeBurst()
        {
            // 灰燼の王の大技ターン (heavyPeriod=1): 直接攻撃は守り・揃で 0 になるが、烈炎バーストは軽減不可で貫通する
            var king = MakeEnemy(hp: 300, baseAtk: 18, id: "test_king", heavyPeriod: 1, heavyMul: 1.5f,
                passives: new List<EnemyPassiveEntry> { new EnemyPassiveEntry { internalName = BlazeBrand.Id } });
            SetupBattle(AllFives, king, playerHp: 45, playerMaxHp: 50);
            var (preview, result, hpBefore) = RunAndComparePlayerTurn(
                forcedDice: new[] { 5, 5, 5 },
                slotBuilder: null,
                preTurnMutate: ctx => ctx.accumulatedValues[BlazeBrand.StackKey] = 3f);

            Assert.That(preview.player.valid, Is.True);
            Assert.That(preview.player.guardCutPct, Is.EqualTo(100));
            Assert.That(preview.player.netIncoming, Is.EqualTo(15), "烈炎 3 × 5 = 15 の軽減不可バーストは守り・揃でも残る");
            Assert.That(preview.player.hpAfter, Is.EqualTo(result.playerHPAfter),
                $"烈炎+守り・揃 予測 HP {preview.player.hpAfter} vs 実戦 {result.playerHPAfter} (開始 {hpBefore})");
        }

        [Test]
        public void PlayerPreview_RoleHeal_AndHealRestrictions_MatchRealCombat()
        {
            // 1) 通常: 癒し・揃 (+6) が敵攻撃前に回復して被弾を受ける
            SetupBattle(AllEights, MakeEnemy(hp: 200, baseAtk: 10), playerHp: 20, playerMaxHp: 50);
            var (preview, result, _) = RunAndComparePlayerTurn(
                forcedDice: new[] { 8, 8, 8 },
                slotBuilder: null);

            Assert.That(preview.player.preHitHeal, Is.EqualTo(6));
            Assert.That(preview.player.preHitHp, Is.EqualTo(26));
            Assert.That(preview.player.hpAfter, Is.EqualTo(result.playerHPAfter));

            // 2) 回復阻害 (healBlocked) と回復半減 (healHalved)
            _cm.QaAbortCombat();
            SetupBattle(AllEights, MakeEnemy(hp: 200, baseAtk: 10), playerHp: 20, playerMaxHp: 50);
            var (prevHalf, resHalf, _) = RunAndComparePlayerTurn(
                forcedDice: new[] { 8, 8, 8 },
                slotBuilder: null,
                preTurnMutate: ctx => ctx.healHalved = true);
            Assert.That(prevHalf.player.preHitHeal, Is.EqualTo(3));
            Assert.That(prevHalf.player.hpAfter, Is.EqualTo(resHalf.playerHPAfter));

            _cm.QaAbortCombat();
            SetupBattle(AllEights, MakeEnemy(hp: 200, baseAtk: 10), playerHp: 20, playerMaxHp: 50);
            var (prevBlk, resBlk, _) = RunAndComparePlayerTurn(
                forcedDice: new[] { 8, 8, 8 },
                slotBuilder: null,
                preTurnMutate: ctx => ctx.healBlocked = true);
            Assert.That(prevBlk.player.preHitHeal, Is.EqualTo(0));
            Assert.That(prevBlk.player.hpAfter, Is.EqualTo(resBlk.playerHPAfter));
        }

        [Test]
        public void PlayerPreview_SelfDamage_AndPoisonMantle_MatchRealCombat()
        {
            // 1) 瘴気の外套 (毒8以上で -25%) + 守り・対 (-40%) => 合成 -55%
            SetupBattle(AllFives, MakeEnemy(hp: 200, baseAtk: 20), playerHp: 45, playerMaxHp: 50);
            var (prevMantle, resMantle, _) = RunAndComparePlayerTurn(
                forcedDice: new[] { 5, 5, 2 },
                slotBuilder: null,
                preTurnMutate: ctx =>
                {
                    ctx.poisonMantle = true;
                    ctx.AddStatus(StatusTarget.Enemy, StatusRegistry.PoisonId, PoisonCore.MantleNeed);
                });

            int expectedCut = Mathf.RoundToInt(100f - (100f - 40) * ((100 - PoisonCore.MantleCutPct) / 100f));
            Assert.That(prevMantle.player.guardCutPct, Is.EqualTo(expectedCut));
            Assert.That(prevMantle.player.hpAfter, Is.EqualTo(resMantle.playerHPAfter));

            // 2) 諸刃の剣 (selfDamage) + 癒し・対 (+2)
            _cm.QaAbortCombat();
            SetupBattle(AllEights, MakeEnemy(hp: 200, baseAtk: 8), playerHp: 30, playerMaxHp: 50,
                extraDeck: new[] { TerminalIds.Deathwish });
            var (prevDw, resDw, _) = RunAndComparePlayerTurn(
                forcedDice: new[] { 8, 8, 2 },
                slotBuilder: board =>
                {
                    int dw = board.IndexOf(TerminalIds.Deathwish);
                    return dw >= 0 ? new[] { dw, -1, -1 } : new[] { -1, -1, -1 };
                });

            Assert.That(prevDw.player.preHitHeal, Is.EqualTo(2));
            Assert.That(prevDw.player.hpAfter, Is.EqualTo(resDw.playerHPAfter));
        }

        [Test]
        public void PreviewHudStats_ReflectsRoleAttack_Shatter_AndSealedMask()
        {
            SetupBattle(AllFours, MakeEnemy(hp: 200, baseAtk: 10), playerHp: 40, playerMaxHp: 50);
            _cm.BeginInteractiveTurn();
            var pause = _cm.PendingDecision;
            var ctx = _psm.Context;

            // 役なしベースライン
            pause.playerDice[0] = 2; pause.playerDice[1] = 3; pause.playerDice[2] = 6;
            var baseStats = _cm.PreviewHudStats();
            Assert.That(baseStats.roleOutgoingPct, Is.EqualTo(0));
            Assert.That(baseStats.roleForceCrit, Is.False);

            // 攻め・対 (+40%)
            pause.playerDice[0] = 4; pause.playerDice[1] = 4; pause.playerDice[2] = 2;
            var pairStats = _cm.PreviewHudStats();
            Assert.That(pairStats.roleOutgoingPct, Is.EqualTo(40));
            Assert.That(pairStats.roleForceCrit, Is.False);
            Assert.That(pairStats.outgoingPct, Is.EqualTo(baseStats.outgoingPct + 40));

            // 攻め・揃 (+100% + 会心確定)
            pause.playerDice[0] = 4; pause.playerDice[1] = 4; pause.playerDice[2] = 4;
            var triStats = _cm.PreviewHudStats();
            Assert.That(triStats.roleOutgoingPct, Is.EqualTo(100));
            Assert.That(triStats.roleForceCrit, Is.True);
            Assert.That(triStats.outgoingPct, Is.EqualTo(baseStats.outgoingPct + 100));

            // 封印された役は HUD にも乗らない
            ctx.sealedRoleMask = 1 << (int)RoleKind.Triple4;
            var sealedStats = _cm.PreviewHudStats();
            Assert.That(sealedStats.roleOutgoingPct, Is.EqualTo(0));
            Assert.That(sealedStats.roleForceCrit, Is.False);
            ctx.sealedRoleMask = 0;

            // 破砕・対 (防御貫通 +8)
            pause.playerDice[0] = 7; pause.playerDice[1] = 7; pause.playerDice[2] = 2;
            var shatterStats = _cm.PreviewHudStats();
            Assert.That(shatterStats.pen, Is.EqualTo(baseStats.pen + YachtRoleEffects.ShatterPenPair));
        }
    }
}
#endif
