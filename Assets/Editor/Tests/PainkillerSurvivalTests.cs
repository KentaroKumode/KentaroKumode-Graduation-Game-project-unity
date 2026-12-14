#if UNITY_EDITOR
using System.Reflection;
using CombatSystem;
using GameLoop;
using ItemSystem.PassiveSkills;
using MetaProgression;
using NUnit.Framework;
using UnityEngine;

namespace AutoTest.EditorTests
{
    /// <summary>
    /// 痛覚遮断剤 (painkillerProcced) の強化ターン終了時判定の回帰テスト。
    /// 敵を倒し切って戦闘完了なら生存勝利、敵生存またはヴェスカ形態移行で戦闘未完了なら死亡敗北となることを検証する。
    /// </summary>
    [TestFixture]
    public sealed class PainkillerSurvivalTests
    {
        private static readonly int[] AllSixes = { 6, 6, 6, 6, 6, 6 };
        private static readonly BindingFlags StaticNonPublic = BindingFlags.Static | BindingFlags.NonPublic;

        private GameObject _mpmGo;
        private GameObject _bmmGo;
        private GameObject _psmGo;
        private GameObject _cmGo;
        private MetaProgressManager _mpm;
        private BattleModifierManager _bmm;
        private PassiveSkillManager _psm;
        private CombatManager _cm;

        private MetaProgressManager _prevMpmInstance;
        private bool _prevMpmShuttingDown;
        private BattleModifierManager _prevBmmInstance;
        private bool _prevBmmShuttingDown;
        private PassiveSkillManager _prevPsmInstance;
        private bool _prevPsmShuttingDown;
        private CombatManager _prevCmInstance;
        private bool _prevCmShuttingDown;
        private bool _prevMetaPersistenceDisabled;

        private CombatResult? _lastCombatResult;

        [SetUp]
        public void SetUp()
        {
            GameRng.SetMasterSeed(0x5041494E4B494C4CUL);
            GameRng.BeginRun(1);

            _prevMetaPersistenceDisabled = GameHooks.MetaPersistenceDisabled;
            GameHooks.MetaPersistenceDisabled = true;

            var mpmInstField = typeof(MetaProgressManager).GetField("_instance", StaticNonPublic);
            var mpmShutField = typeof(MetaProgressManager).GetField("_shuttingDown", StaticNonPublic);
            var bmmInstField = typeof(BattleModifierManager).GetField("instance", StaticNonPublic);
            var bmmShutField = typeof(BattleModifierManager).GetField("_shuttingDown", StaticNonPublic);
            var psmInstField = typeof(PassiveSkillManager).GetField("instance", StaticNonPublic);
            var psmShutField = typeof(PassiveSkillManager).GetField("_shuttingDown", StaticNonPublic);
            var cmInstField = typeof(CombatManager).GetField("instance", StaticNonPublic);
            var cmShutField = typeof(CombatManager).GetField("_shuttingDown", StaticNonPublic);

            _prevMpmInstance = (MetaProgressManager)mpmInstField.GetValue(null);
            _prevMpmShuttingDown = (bool)mpmShutField.GetValue(null);
            _prevBmmInstance = (BattleModifierManager)bmmInstField.GetValue(null);
            _prevBmmShuttingDown = (bool)bmmShutField.GetValue(null);
            _prevPsmInstance = (PassiveSkillManager)psmInstField.GetValue(null);
            _prevPsmShuttingDown = (bool)psmShutField.GetValue(null);
            _prevCmInstance = (CombatManager)cmInstField.GetValue(null);
            _prevCmShuttingDown = (bool)cmShutField.GetValue(null);

            _mpmGo = new GameObject("[TestMetaProgressManager]") { hideFlags = HideFlags.HideAndDontSave };
            _mpm = _mpmGo.AddComponent<MetaProgressManager>();
            mpmShutField.SetValue(null, false);
            mpmInstField.SetValue(null, _mpm);
            _mpm.Load();

            _bmmGo = new GameObject("[TestBattleModifierManager]") { hideFlags = HideFlags.HideAndDontSave };
            _bmm = _bmmGo.AddComponent<BattleModifierManager>();
            bmmShutField.SetValue(null, false);
            bmmInstField.SetValue(null, _bmm);

            _psmGo = new GameObject("[TestPassiveSkillManager]") { hideFlags = HideFlags.HideAndDontSave };
            _psm = _psmGo.AddComponent<PassiveSkillManager>();
            psmShutField.SetValue(null, false);
            psmInstField.SetValue(null, _psm);

            _cmGo = new GameObject("[TestCombatManager]") { hideFlags = HideFlags.HideAndDontSave };
            _cm = _cmGo.AddComponent<CombatManager>();
            cmShutField.SetValue(null, false);
            cmInstField.SetValue(null, _cm);

            _lastCombatResult = null;
            _cm.OnCombatEnd += OnCombatEnded;
        }

        [TearDown]
        public void TearDown()
        {
            if (_cm != null)
            {
                _cm.OnCombatEnd -= OnCombatEnded;
                if (_cm.IsCombatActive) _cm.QaAbortCombat();
            }

            typeof(CombatManager).GetField("instance", StaticNonPublic).SetValue(null, _prevCmInstance);
            typeof(CombatManager).GetField("_shuttingDown", StaticNonPublic).SetValue(null, _prevCmShuttingDown);
            typeof(PassiveSkillManager).GetField("instance", StaticNonPublic).SetValue(null, _prevPsmInstance);
            typeof(PassiveSkillManager).GetField("_shuttingDown", StaticNonPublic).SetValue(null, _prevPsmShuttingDown);
            typeof(BattleModifierManager).GetField("instance", StaticNonPublic).SetValue(null, _prevBmmInstance);
            typeof(BattleModifierManager).GetField("_shuttingDown", StaticNonPublic).SetValue(null, _prevBmmShuttingDown);
            typeof(MetaProgressManager).GetField("_instance", StaticNonPublic).SetValue(null, _prevMpmInstance);
            typeof(MetaProgressManager).GetField("_shuttingDown", StaticNonPublic).SetValue(null, _prevMpmShuttingDown);

            if (_cmGo != null) Object.DestroyImmediate(_cmGo);
            if (_psmGo != null) Object.DestroyImmediate(_psmGo);
            if (_bmmGo != null) Object.DestroyImmediate(_bmmGo);
            if (_mpmGo != null) Object.DestroyImmediate(_mpmGo);

            GameHooks.MetaPersistenceDisabled = _prevMetaPersistenceDisabled;
            GameRng.ClearSeed();
        }

        private void OnCombatEnded(CombatResult result)
        {
            _lastCombatResult = result;
        }

        [Test]
        public void PainkillerProcced_WhenEnemyDies_PlayerSurvivesAndWins()
        {
            var enemy = new EnemyData
            {
                id = "test_painkiller_fragile",
                displayName = "テスト標的",
                maxHP = 10,
                baseAttack = 1,
                attackRollMin = 1,
                attackRollMax = 1,
                defense = 0,
                threat = 0,
            };

            _cm.StartCombat(enemy, playerMaxHP: 20, playerDiceCount: 5, playerDiceMax: 6, playerCritRate: 0f, equippedDiceFaces: AllSixes);
            _cm.DamagePlayerDirect(19);
            Assert.That(_cm.PlayerHP, Is.EqualTo(1));

            var ctx = _psm.Context;
            Assert.That(ctx, Is.Not.Null);
            ctx.painkillerArmedThisTurn = true;

            var turn = _cm.ExecuteTurn();

            Assert.That(_cm.IsCombatActive, Is.False, "敵撃破で戦闘が終了していること");
            Assert.That(_lastCombatResult.HasValue, Is.True, "OnCombatEnd が発火していること");
            Assert.That(_lastCombatResult.Value.playerWon, Is.True, "戦闘完了時は痛覚遮断剤で死亡せず勝利すること");
            Assert.That(_lastCombatResult.Value.playerHPRemaining, Is.GreaterThan(0), "プレイヤー HP が残っていること");
            Assert.That(_lastCombatResult.Value.enemyHPRemaining, Is.LessThanOrEqualTo(0), "敵 HP が 0 以下であること");
            Assert.That(turn.playerHPAfter, Is.GreaterThan(0), "TurnResult.playerHPAfter も生存値であること");
            Assert.That(turn.enemyHPAfter, Is.LessThanOrEqualTo(0));
            Assert.That(_lastCombatResult.Value.turnLog.Count, Is.EqualTo(1));
            Assert.That(_lastCombatResult.Value.turnLog[0].playerHPAfter, Is.GreaterThan(0));
            Assert.That(ctx.painkillerProcced, Is.False, "painkillerProcced がクリアされていること");
        }

        [Test]
        public void PainkillerProcced_WhenEnemySurvives_PlayerDiesAndLoses()
        {
            var enemy = new EnemyData
            {
                id = "test_painkiller_tank",
                displayName = "テスト頑丈標的",
                maxHP = 9999,
                baseAttack = 1,
                attackRollMin = 1,
                attackRollMax = 1,
                defense = 0,
                threat = 0,
            };

            _cm.StartCombat(enemy, playerMaxHP: 20, playerDiceCount: 5, playerDiceMax: 6, playerCritRate: 0f, equippedDiceFaces: AllSixes);
            _cm.DamagePlayerDirect(19);
            Assert.That(_cm.PlayerHP, Is.EqualTo(1));

            var ctx = _psm.Context;
            Assert.That(ctx, Is.Not.Null);
            // 敵の通常攻撃はシールドで完全吸収し、痛覚遮断剤の効果のみで死亡することを確認する
            ctx.consShield = 999;
            ctx.consShieldExpireTurn = -1;
            ctx.painkillerArmedThisTurn = true;

            var turn = _cm.ExecuteTurn();

            Assert.That(_cm.IsCombatActive, Is.False, "痛覚遮断剤の反動死で戦闘が終了していること");
            Assert.That(_lastCombatResult.HasValue, Is.True, "OnCombatEnd が発火していること");
            Assert.That(_lastCombatResult.Value.playerWon, Is.False, "敵生存時は痛覚遮断剤で死亡敗北すること");
            Assert.That(_lastCombatResult.Value.playerHPRemaining, Is.EqualTo(0), "プレイヤー HP が 0 であること");
            Assert.That(_lastCombatResult.Value.enemyHPRemaining, Is.GreaterThan(0), "敵が生存していること");
            Assert.That(turn.playerHPAfter, Is.EqualTo(0), "TurnResult.playerHPAfter が 0 に更新されていること");
            Assert.That(_lastCombatResult.Value.turnLog.Count, Is.EqualTo(1));
            Assert.That(_lastCombatResult.Value.turnLog[0].playerHPAfter, Is.EqualTo(0), "turnLog 末尾も playerHPAfter=0 に同期されていること");
            Assert.That(ctx.painkillerProcced, Is.False, "painkillerProcced がクリアされていること");
        }

        [Test]
        public void PainkillerProcced_WhenVescaAdvancesPhase_PlayerDiesAndLoses()
        {
            var enemy = new EnemyData
            {
                id = BossIds.VescaP1,
                displayName = "テストヴェスカ1段目",
                maxHP = 10,
                baseAttack = 1,
                attackRollMin = 1,
                attackRollMax = 1,
                defense = 0,
                threat = 0,
            };

            _cm.StartCombat(enemy, playerMaxHP: 20, playerDiceCount: 5, playerDiceMax: 6, playerCritRate: 0f, equippedDiceFaces: AllSixes);
            _cm.QaSetEnemyHp(1);
            _cm.DamagePlayerDirect(19);
            Assert.That(_cm.PlayerHP, Is.EqualTo(1));

            var ctx = _psm.Context;
            Assert.That(ctx, Is.Not.Null);
            ctx.enemyDefense = 0;
            ctx.vescaShield = 0;
            ctx.consShield = 999;
            ctx.consShieldExpireTurn = -1;
            ctx.painkillerArmedThisTurn = true;

            var turn = _cm.ExecuteTurn();

            Assert.That(_cm.IsCombatActive, Is.False, "次形態移行後も戦闘未完了のため痛覚遮断剤で死亡終了すること");
            Assert.That(_cm.CurrentEnemy?.id, Is.EqualTo(BossIds.VescaP2), "1段目撃破により2段目へ移行していること");
            Assert.That(_lastCombatResult.HasValue, Is.True);
            Assert.That(_lastCombatResult.Value.playerWon, Is.False, "戦闘未完了のため敗北となること");
            Assert.That(_lastCombatResult.Value.playerHPRemaining, Is.EqualTo(0));
            Assert.That(_lastCombatResult.Value.enemyHPRemaining, Is.GreaterThan(0), "2段目の敵 HP が残っていること");
            Assert.That(turn.playerHPAfter, Is.EqualTo(0));
            Assert.That(_lastCombatResult.Value.turnLog.Count, Is.EqualTo(1));
            Assert.That(_lastCombatResult.Value.turnLog[0].playerHPAfter, Is.EqualTo(0));
            Assert.That(ctx.painkillerProcced, Is.False);
        }
    }
}
#endif
