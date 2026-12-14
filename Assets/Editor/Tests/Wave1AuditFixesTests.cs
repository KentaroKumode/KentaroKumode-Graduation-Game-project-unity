#if UNITY_EDITOR
using System.Collections.Generic;
using System.Reflection;
using CombatSystem;
using GameLoop;
using ItemSystem;
using ItemSystem.PassiveSkills;
using ItemSystem.PassiveSkills.Effects;
using ItemSystem.PassiveSkills.Keywords;
using ItemSystem.Shop;
using MapSystem;
using MetaProgression;
using NUnit.Framework;
using UnityEngine;

namespace AutoTest.EditorTests
{
    /// <summary>
    /// Wave 1 監査修正 (#1 二拍目の心臓, #2 八日目の灰燼, #4 不抜の聖紋, #5 瞬間研磨剤,
    /// #7 油染みの盾革 × 門の恩恵, #8 痛覚遮断剤のターン終端クランプ, #11/#12 援護テキスト,
    /// #16 敗残兵の部隊章の即時与ダメ反映, #19 囮罠のランダム排出除外) の回帰テスト。
    /// </summary>
    [TestFixture]
    public sealed class Wave1AuditFixesTests
    {
        private static readonly int[] AllFours = { 4, 4, 4, 4, 4, 4 };
        private static readonly BindingFlags StaticNonPublic = BindingFlags.Static | BindingFlags.NonPublic;

        private GameObject _gmGo;
        private GameObject _mpmGo;
        private GameObject _bmmGo;
        private GameObject _psmGo;
        private GameObject _cmGo;

        private GameManager _gm;
        private MetaProgressManager _mpm;
        private BattleModifierManager _bmm;
        private PassiveSkillManager _psm;
        private CombatManager _cm;

        private GameManager _prevGmInstance;
        private bool _prevGmShuttingDown;
        private MetaProgressManager _prevMpmInstance;
        private bool _prevMpmShuttingDown;
        private BattleModifierManager _prevBmmInstance;
        private bool _prevBmmShuttingDown;
        private PassiveSkillManager _prevPsmInstance;
        private bool _prevPsmShuttingDown;
        private CombatManager _prevCmInstance;
        private bool _prevCmShuttingDown;
        private bool _prevMetaPersistenceDisabled;
        private bool _prevLethalParryEnabled;

        [SetUp]
        public void SetUp()
        {
            GameRng.SetMasterSeed(0x5741564531464958UL);
            GameRng.BeginRun(1);

            _prevMetaPersistenceDisabled = GameHooks.MetaPersistenceDisabled;
            GameHooks.MetaPersistenceDisabled = true;
            _prevLethalParryEnabled = GameHooks.LethalParryEnabled;
            GameHooks.LethalParryEnabled = false;

            var gmInstField = typeof(GameManager).GetField("_instance", StaticNonPublic);
            var gmShutField = typeof(GameManager).GetField("_shuttingDown", StaticNonPublic);
            var mpmInstField = typeof(MetaProgressManager).GetField("_instance", StaticNonPublic);
            var mpmShutField = typeof(MetaProgressManager).GetField("_shuttingDown", StaticNonPublic);
            var bmmInstField = typeof(BattleModifierManager).GetField("instance", StaticNonPublic);
            var bmmShutField = typeof(BattleModifierManager).GetField("_shuttingDown", StaticNonPublic);
            var psmInstField = typeof(PassiveSkillManager).GetField("instance", StaticNonPublic);
            var psmShutField = typeof(PassiveSkillManager).GetField("_shuttingDown", StaticNonPublic);
            var cmInstField = typeof(CombatManager).GetField("instance", StaticNonPublic);
            var cmShutField = typeof(CombatManager).GetField("_shuttingDown", StaticNonPublic);

            _prevGmInstance = (GameManager)gmInstField.GetValue(null);
            _prevGmShuttingDown = (bool)gmShutField.GetValue(null);
            _prevMpmInstance = (MetaProgressManager)mpmInstField.GetValue(null);
            _prevMpmShuttingDown = (bool)mpmShutField.GetValue(null);
            _prevBmmInstance = (BattleModifierManager)bmmInstField.GetValue(null);
            _prevBmmShuttingDown = (bool)bmmShutField.GetValue(null);
            _prevPsmInstance = (PassiveSkillManager)psmInstField.GetValue(null);
            _prevPsmShuttingDown = (bool)psmShutField.GetValue(null);
            _prevCmInstance = (CombatManager)cmInstField.GetValue(null);
            _prevCmShuttingDown = (bool)cmShutField.GetValue(null);

            _gmGo = new GameObject("[TestGameManager]") { hideFlags = HideFlags.HideAndDontSave };
            _gm = _gmGo.AddComponent<GameManager>();
            gmShutField.SetValue(null, false);
            gmInstField.SetValue(null, _gm);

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
        }

        [TearDown]
        public void TearDown()
        {
            if (_cm != null && _cm.IsCombatActive) _cm.QaAbortCombat();

            typeof(CombatManager).GetField("instance", StaticNonPublic).SetValue(null, _prevCmInstance);
            typeof(CombatManager).GetField("_shuttingDown", StaticNonPublic).SetValue(null, _prevCmShuttingDown);
            typeof(PassiveSkillManager).GetField("instance", StaticNonPublic).SetValue(null, _prevPsmInstance);
            typeof(PassiveSkillManager).GetField("_shuttingDown", StaticNonPublic).SetValue(null, _prevPsmShuttingDown);
            typeof(BattleModifierManager).GetField("instance", StaticNonPublic).SetValue(null, _prevBmmInstance);
            typeof(BattleModifierManager).GetField("_shuttingDown", StaticNonPublic).SetValue(null, _prevBmmShuttingDown);
            typeof(MetaProgressManager).GetField("_instance", StaticNonPublic).SetValue(null, _prevMpmInstance);
            typeof(MetaProgressManager).GetField("_shuttingDown", StaticNonPublic).SetValue(null, _prevMpmShuttingDown);
            typeof(GameManager).GetField("_instance", StaticNonPublic).SetValue(null, _prevGmInstance);
            typeof(GameManager).GetField("_shuttingDown", StaticNonPublic).SetValue(null, _prevGmShuttingDown);

            if (_cmGo != null) Object.DestroyImmediate(_cmGo);
            if (_psmGo != null) Object.DestroyImmediate(_psmGo);
            if (_bmmGo != null) Object.DestroyImmediate(_bmmGo);
            if (_mpmGo != null) Object.DestroyImmediate(_mpmGo);
            if (_gmGo != null) Object.DestroyImmediate(_gmGo);

            GameHooks.LethalParryEnabled = _prevLethalParryEnabled;
            GameHooks.MetaPersistenceDisabled = _prevMetaPersistenceDisabled;
            GameRng.ClearSeed();
        }

        private static WiringPlan UnplugAll(int[] dice, MutualTurnTelegraph tele)
        {
            var slots = new int[dice.Length];
            for (int i = 0; i < slots.Length; i++) slots[i] = -1;
            return new WiringPlan { slots = slots };
        }

        private WiringPlan PlugFirstAttackOnly(int[] dice, MutualTurnTelegraph tele)
        {
            var slots = new int[dice.Length];
            for (int i = 0; i < slots.Length; i++) slots[i] = -1;
            var board = _cm.TerminalDeck?.board;
            if (board != null && slots.Length > 0)
            {
                for (int s = 0; s < board.Count; s++)
                {
                    var d = TerminalCards.Get(board[s]);
                    if (d != null && d.kind == TerminalKind.Attack)
                    {
                        slots[0] = s;
                        break;
                    }
                }
            }
            return new WiringPlan { slots = slots };
        }

        [Test]
        public void SecondBeatHeart_TriggersImmediatelyOnFirstHitReaching50PctHp()
        {
            ItemDatabase.Instance.LoadFromJson();
            typeof(GameManager).GetProperty("Run").SetValue(_gm, new RunState
            {
                ownedPassiveItems = new List<string> { "二拍目の心臓" },
            });

            var enemy = new EnemyData
            {
                id = "test_second_beat",
                displayName = "テスト敵",
                maxHP = 500,
                baseAttack = 55,
                attackRollMin = 0,
                attackRollMax = 0,
                defense = 0,
                threat = 0,
            };

            _cm.StartCombat(enemy, playerMaxHP: 100, playerDiceCount: 1, playerDiceMax: 6, playerCritRate: 0f, equippedDiceFaces: AllFours);
            _cm.WiringPolicy = UnplugAll;
            _psm.Context.playerDefenseBase = 0;
            _psm.Context.playerDefense = 0;

            _cm.ExecuteTurn();

            var ctx = _psm.Context;
            Assert.That(_cm.PlayerHP, Is.EqualTo(45), "1発目の被弾で HP 100 -> 45 (50%以下) になること");
            Assert.That(ctx.consShield, Is.EqualTo(20), "50%以下到達と同じターンに緊急シールド 20 が即時付与されること");
            Assert.That(ctx.shieldGainPct, Is.EqualTo(SecondBeatHeart.GainPct), "シールド獲得量 +35% が即時有効になること");
        }

        [Test]
        public void UnyieldingHeat_DoesNotMisfireThroughShield_AndSavesOnActualLethal()
        {
            ItemDatabase.Instance.LoadFromJson();
            typeof(GameManager).GetProperty("Run").SetValue(_gm, new RunState
            {
                ownedPassiveItems = new List<string> { ItemIds.HeatAshen },
            });

            var enemy = new EnemyData
            {
                id = "test_ashen_save",
                displayName = "テスト強敵",
                maxHP = 500,
                baseAttack = 60,
                attackRollMin = 0,
                attackRollMax = 0,
                defense = 999,
                threat = 0,
            };

            _cm.StartCombat(enemy, playerMaxHP: 50, playerDiceCount: 1, playerDiceMax: 6, playerCritRate: 0f, equippedDiceFaces: AllFours);
            _cm.WiringPolicy = UnplugAll;
            var ctx = _psm.Context;
            ctx.playerDefenseBase = 0;
            ctx.playerDefense = 0;
            ctx.rinkaiThreshold = 36;
            ctx.rinkaiMeter = 20;
            ctx.consShield = 100;
            ctx.consShieldExpireTurn = -1;

            // 1ターン目: 60ダメージをシールド100が完全吸収 -> 八日目の灰燼は暴発しない
            _cm.ExecuteTurn();
            Assert.That(_cm.PlayerHP, Is.EqualTo(50));
            Assert.That(ctx.rinkaiMeter, Is.EqualTo(20), "シールドで防ぎ切った攻撃では八日目の灰燼が消費されないこと");
            Assert.That(_cm.EnemyHP, Is.EqualTo(500));

            // 2ターン目: シールド0で致死60ダメージ -> 実HP減算段階でHP 1踏みとどまり＆臨界20×4=80の防御無視ダメージ
            ctx.consShield = 0;
            ctx.rinkaiMeter = 20;
            _cm.ExecuteTurn();
            Assert.That(_cm.PlayerHP, Is.EqualTo(1), "実致死ダメージで HP 1 に踏みとどまること");
            Assert.That(ctx.rinkaiMeter, Is.EqualTo(0), "臨界が全消費されること");
            Assert.That(_cm.EnemyHP, Is.EqualTo(500 - 20 * UnyieldingHeat.Mul), "消費臨界×4 の防御無視ダメージが入ること");
        }

        [Test]
        public void NotBrokenCrest_StaysIntactWhenShieldKeepsHpAt80PctOrAbove_BreaksBelow80Pct()
        {
            var enemy = new EnemyData
            {
                id = "test_oath_crest",
                displayName = "テスト敵",
                maxHP = 500,
                baseAttack = 50,
                attackRollMin = 0,
                attackRollMax = 0,
                defense = 0,
                threat = 0,
            };

            _cm.StartCombat(enemy, playerMaxHP: 100, playerDiceCount: 1, playerDiceMax: 6, playerCritRate: 0f, equippedDiceFaces: AllFours);
            _cm.WiringPolicy = UnplugAll;
            var ctx = _psm.Context;
            ctx.playerDefenseBase = 0;
            ctx.playerDefense = 0;
            ctx.oathArmed = true;
            ctx.oathBroken = false;
            ctx.consShield = 40;
            ctx.consShieldExpireTurn = -1;

            // 1ターン目: 50 -> 聖紋 -40% で 30 -> シールド 40 が完全吸収 -> 実 HP 100/100 (80%以上) のため割れない
            _cm.ExecuteTurn();
            Assert.That(_cm.PlayerHP, Is.EqualTo(100));
            Assert.That(ctx.consShield, Is.EqualTo(10), "聖紋の -40% 軽減後の 30 だけがシールドから引かれること");
            Assert.That(ctx.oathBroken, Is.False, "シールド吸収で実 HP が 80% 以上に保たれた場合は聖紋が割れないこと");

            // 2ターン目: シールド0で 50 -> -40% で 30 被弾 -> 実 HP 70/100 (<80%) で割れる
            ctx.consShield = 0;
            _cm.ExecuteTurn();
            Assert.That(_cm.PlayerHP, Is.EqualTo(70));
            Assert.That(ctx.oathBroken, Is.True, "実 HP が 80% 未満に落ちた時点で聖紋が割れること");
        }

        [Test]
        public void InstantPolish_NotConsumedOnZeroAttackTurn_ConsumedOnNextRealHit()
        {
            var enemy = new EnemyData
            {
                id = "test_polish",
                displayName = "テスト標的",
                maxHP = 500,
                baseAttack = 0,
                attackRollMin = 0,
                attackRollMax = 0,
                defense = 0,
                threat = 0,
            };

            typeof(GameManager).GetProperty("Run").SetValue(_gm, new RunState
            {
                terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Attack, TerminalIds.Attack },
            });

            _cm.StartCombat(enemy, playerMaxHP: 50, playerDiceCount: 1, playerDiceMax: 6, playerCritRate: 0f, equippedDiceFaces: AllFours);
            var ctx = _psm.Context;
            ctx.polishArmed = true;

            // 1ターン目: 攻撃カードに1個も挿さない (0攻撃ターン) -> 瞬間研磨剤は消費されない
            _cm.WiringPolicy = UnplugAll;
            _cm.ExecuteTurn();
            Assert.That(ctx.polishArmed, Is.True, "攻撃 0 回ターンでは瞬間研磨剤が空振り消費されないこと");
            Assert.That(_cm.EnemyHP, Is.EqualTo(500));

            // 2ターン目: 攻撃カードに出目4を1個挿す -> +150% (×2.5) が乗り消費される
            int expectedDmg = Mathf.RoundToInt((_cm.PlayerAttackPower + 4) * 2.5f);
            _cm.WiringPolicy = PlugFirstAttackOnly;
            _cm.ExecuteTurn();
            Assert.That(ctx.polishArmed, Is.False, "実攻撃ヒット時に瞬間研磨剤が消費されること");
            Assert.That(_cm.EnemyHP, Is.EqualTo(500 - expectedDmg), "基礎攻撃+出目4 に ×2.5 が乗ること");
        }

        [Test]
        public void OiledShieldLeather_PreservesGateBoonShieldKeepBonus()
        {
            var leather = new OiledShieldLeather();
            var ctx = new CombatContext(100, 100, 0)
            {
                shieldKeepBonusPct = 15, // 門の恩恵 (堅牢) の恒久維持ボーナス
                consShield = 100,
                consShieldExpireTurn = -1,
                currentTurn = 1,
            };

            // 1ターン目: 敵の攻撃を完封 -> 油染みの盾革 +20% + 門 +15% => 50+35=85% -> 上限80%維持
            ctx.accumulatedValues[MutualKeys.EnemyAtkPreDefense] = 12f;
            ctx.accumulatedValues[MutualKeys.HpLossFromEnemy] = 0f;
            leather.Execute(PassiveSkillTrigger.OnTurnEnd, ctx);
            Assert.That(ctx.shieldKeepBonusPct, Is.EqualTo(15), "門の恩恵の shieldKeepBonusPct が上書きされないこと");
            Assert.That(ctx.oiledShieldKeepBonusPct, Is.EqualTo(OiledShieldLeather.KeepBonus));

            ctx.BeginNewTurn();
            Assert.That(ctx.consShield, Is.EqualTo(80), "50% + 15% + 20% -> 上限 80% 維持で 80 残ること");

            // 2ターン目: 完封不成立 -> 油染みの盾革は 0% に戻るが、門の +15% (計 65% 維持) は残る
            ctx.consShield = 100;
            ctx.currentTurn = 2;
            ctx.accumulatedValues[MutualKeys.EnemyAtkPreDefense] = 0f;
            ctx.accumulatedValues[MutualKeys.HpLossFromEnemy] = 0f;
            leather.Execute(PassiveSkillTrigger.OnTurnEnd, ctx);
            Assert.That(ctx.oiledShieldKeepBonusPct, Is.EqualTo(0));
            Assert.That(ctx.shieldKeepBonusPct, Is.EqualTo(15));

            ctx.BeginNewTurn();
            Assert.That(ctx.consShield, Is.EqualTo(65), "油染み不発ターンでも門の恩恵 50% + 15% = 65% が維持されること");
        }

        [Test]
        public void VeteranPatch_AppliesImmediateOutgoingPctMidTurn_WithoutDoubleCountingNextTurnDecay()
        {
            _psm.AddSkillById("敗残兵の部隊章");
            _psm.BeginCombat(playerMaxHP: 100, enemyMaxHP: 100);
            var ctx = _psm.Context;
            ctx.consShield = 20;
            ctx.consShieldExpireTurn = -1;

            // 1ターン目開始 -> OnPostRoll 時点では反骨 0 (×1.00)
            ctx.BeginNewTurn();
            ctx.currentTurn = 1;
            _psm.FireTrigger(PassiveSkillTrigger.OnPostRoll);
            Assert.That(ctx.outgoingDamageMultiplier, Is.EqualTo(1.0f).Within(1e-5f));

            // 配線/攻撃フェーズでシールドを 12 消費 -> 反骨 +2 が即座に今ターンの与ダメ倍率へ +24% 乗る
            Kw.SpendShield(ctx, 12);
            Assert.That((int)ctx.GetAccumulated(VeteranPatch.StkKey), Is.EqualTo(2));
            Assert.That(ctx.outgoingDamageMultiplier, Is.EqualTo(1.24f).Within(1e-5f), "ターン途中の反骨獲得が即座に outgoingDamageMultiplier に乗ること");

            // 2ターン目開始: 残シールド 8 -> 減衰で 4 失う (累計消費 12+4=16 -> 反骨 2 のまま、または 18 到達でも二重加算しない)
            ctx.consShield = 12; // 減衰で 6 失わせて OnTurnStart 前に反骨 2 -> 3 へ増やす
            ctx.BeginNewTurn();  // BeginNewTurn 内の減衰 (OnPostRoll より前) で反骨 3 になり、outgoingDamageMultiplier は 1.0f に初期化される
            ctx.currentTurn = 2;
            Assert.That((int)ctx.GetAccumulated(VeteranPatch.StkKey), Is.EqualTo(3));
            Assert.That(ctx.outgoingDamageMultiplier, Is.EqualTo(1.0f).Within(1e-5f), "OnPostRoll 前の減衰獲得分が二重加算されないこと");

            _psm.FireTrigger(PassiveSkillTrigger.OnPostRoll);
            Assert.That(ctx.outgoingDamageMultiplier, Is.EqualTo(1.36f).Within(1e-5f), "OnPostRoll で反骨 3 スタック (+36%) が正確に1回だけ再構築されること");
        }

        [Test]
        public void PainkillerArmedTurn_ClampsFloor6SelfDamageAndDeathSentenceAt1Hp()
        {
            typeof(GameManager).GetProperty("ActiveModifier").SetValue(_gm, new FloorModifier
            {
                id = "test_floor6_drain",
                perTurnSelfDamage = 1,
            });

            var enemy = new EnemyData
            {
                id = "test_floor6_tank",
                displayName = "6層テスト敵",
                maxHP = 500,
                baseAttack = 30,
                attackRollMin = 0,
                attackRollMax = 0,
                defense = 0,
                threat = 0,
            };

            _cm.StartCombat(enemy, playerMaxHP: 20, playerDiceCount: 1, playerDiceMax: 6, playerCritRate: 0f, equippedDiceFaces: AllFours);
            var ctx = _psm.Context;
            ctx.playerDefenseBase = 0;
            ctx.playerDefense = 0;

            // 1ターン目の配線フェーズ (BeginNewTurn 後) に痛覚遮断剤を使用 + 死の宣告(999) + 6層毎ターン自傷(-1) が重なっても HP 1 で生存し次ターンへ入る
            _cm.WiringPolicy = (dice, tele) =>
            {
                ctx.painkillerArmedThisTurn = true;
                ctx.fixedDamageToPlayer = 999;
                return UnplugAll(dice, tele);
            };

            var turn1 = _cm.ExecuteTurn();
            Assert.That(_cm.IsCombatActive, Is.True, "痛覚遮断剤を使用したターンに6層自傷や死の宣告で即死しないこと");
            Assert.That(_cm.PlayerHP, Is.EqualTo(1));
            Assert.That(turn1.playerHPAfter, Is.EqualTo(1));
            Assert.That(ctx.painkillerArmedThisTurn, Is.True, "ターン終端時点でまだ armed 状態が残っており次ターン開始で procced に遷移すること");
        }

        [Test]
        public void EventOnlyItemFilter_ExcludesLureFamily_AndSupportItemDescriptionsMatchCode()
        {
            var lureDummy = new CompleteItemData
            {
                internalName = "テスト囮罠",
                consFamily = ItemIds.ConsLureFamily,
            };
            Assert.That(EventOnlyItemFilter.IsAllowed(lureDummy), Is.False, "consFamily == lure はランダム配布プールから除外されること");

            var db = ItemDatabase.Instance;
            Assert.IsNotNull(db);
            db.LoadFromJson();

            var realLure = db.GetItem(ItemIds.Lure);
            Assert.IsNotNull(realLure, "items.json に囮罠が存在すること");
            Assert.That(EventOnlyItemFilter.IsAllowed(realLure), Is.False, "items.json の囮罠が EventOnlyItemFilter で除外されること");

            var bow = db.GetItem(ItemIds.SupportWatchBow);
            var pauldron = db.GetItem(ItemIds.SupportRivetPauldron);
            var fork = db.GetItem(ItemIds.SupportTuningFork);
            Assert.IsNotNull(bow);
            Assert.IsNotNull(pauldron);
            Assert.IsNotNull(fork);

            Assert.That(bow.description.Length, Is.LessThan(100));
            Assert.That(pauldron.description.Length, Is.LessThan(100));
            Assert.That(fork.description.Length, Is.LessThan(100));
            Assert.That(bow.description, Does.Contain($"武器攻撃力+{SupportCore.WatchBowOffset}"));
            Assert.That(pauldron.description, Does.Contain($"武器攻撃力+{SupportCore.PauldronOffset}"));
            Assert.That(fork.description, Does.Contain($"{SupportCore.TuningForkDamageNeed}以上"));
            Assert.That(fork.description, Does.Contain($"÷{SupportCore.TuningForkStep}"));
            Assert.That(fork.description, Does.Contain($"武器+{SupportCore.TuningForkOffset}"));
        }
    }
}
#endif
