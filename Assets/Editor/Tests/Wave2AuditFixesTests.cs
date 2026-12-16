#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSystem;
using EventSystem;
using GameLoop;
using ItemSystem;
using ItemSystem.PassiveSkills;
using ItemSystem.PassiveSkills.Effects;
using ItemSystem.PassiveSkills.Keywords;
using MapSystem;
using MapSystem.FreeMove;
using MetaProgression;
using NUnit.Framework;
using UnityEngine;

namespace AutoTest.EditorTests
{
    /// <summary>
    /// Wave 2 監査修正 (#3 血令, #6 瘴気の外套・麻痺の吹き矢, #9 PendingEnemyDamageKey・遅効の毒刃,
    /// #10 骨溶かしの黒油・Resisted 時 OnBossDown 抑止, #13 兆し読みの賽, #14 画竜点睛・無我無心,
    /// #15 燧石の指輪, #17 血止め知らずの針箱, #18 墓標の賽 戦闘終端/非戦闘サバイバル) の回帰テスト。
    /// </summary>
    [TestFixture]
    public sealed class Wave2AuditFixesTests
    {
        private static readonly int[] AllFours = { 4, 4, 4, 4, 4, 4 };
        private static readonly int[] DieFaces1To6 = { 1, 2, 3, 4, 5, 6 };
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
        private FloorModifier _prevActiveModifier;

        [SetUp]
        public void SetUp()
        {
            GameRng.SetMasterSeed(0x5741564532464958UL);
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
            _prevActiveModifier = _gm.ActiveModifier;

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
            _cm.OnCombatEnd += _ => { };

            ItemDatabase.Instance.LoadFromJson();
        }

        [TearDown]
        public void TearDown()
        {
            if (_cm != null && _cm.IsCombatActive) _cm.QaAbortCombat();
            if (_gm != null) SetActiveModifier(_prevActiveModifier);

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

            if (_cmGo != null) UnityEngine.Object.DestroyImmediate(_cmGo);
            if (_psmGo != null) UnityEngine.Object.DestroyImmediate(_psmGo);
            if (_bmmGo != null) UnityEngine.Object.DestroyImmediate(_bmmGo);
            if (_mpmGo != null) UnityEngine.Object.DestroyImmediate(_mpmGo);
            if (_gmGo != null) UnityEngine.Object.DestroyImmediate(_gmGo);

            GameHooks.LethalParryEnabled = _prevLethalParryEnabled;
            GameHooks.MetaPersistenceDisabled = _prevMetaPersistenceDisabled;
            GameRng.ClearSeed();
        }

        private void SetRun(RunState run)
            => typeof(GameManager).GetProperty("Run").SetValue(_gm, run);

        private void SetActiveModifier(FloorModifier mod)
            => typeof(GameManager).GetProperty("ActiveModifier").SetValue(_gm, mod);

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

        private static EnemyData MakeBoss(string id = BossIds.Layer5Judgment, int maxHp = 1000, int baseAtk = 10, int def = 0, int heavyPeriod = 5)
            => new EnemyData
            {
                id = id,
                displayName = "テストボス",
                maxHP = maxHp,
                baseAttack = baseAtk,
                attackRollMin = 0,
                attackRollMax = 0,
                defense = def,
                threat = 0,
                heavyPeriod = heavyPeriod,
                heavyMul = 3.0f,
                heavyLightMul = 1.0f,
                escalationProfile = Escalation.ProfileStd,
            };

        private static EnemyData MakeEnemy(string id, int maxHp, int baseAtk, int def = 0)
            => new EnemyData
            {
                id = id,
                displayName = "テスト敵",
                maxHP = maxHp,
                baseAttack = baseAtk,
                attackRollMin = 0,
                attackRollMax = 0,
                defense = def,
                threat = 0,
            };

        // =========================================================================
        // #3 〈血令〉: 配線起因の OnBossDown (+12 血) が同一ターンの攻撃へ加算される
        // =========================================================================
        [Test]
        public void BloodEdict_WiringTriggeredBossDown_Adds12AttackToSameTurnHits()
        {
            int RunOnce(bool triggerDownOnWire)
            {
                SetRun(new RunState
                {
                    equippedWeaponId = ItemIds.WeaponAxeT4, // 血帝廻天 (血令)
                    playerHP = 100,
                    playerMaxHP = 100,
                });
                var boss = MakeBoss(BossIds.Layer5Judgment, maxHp: 2000, baseAtk: 1, def: 0);
                _cm.StartCombat(boss, playerMaxHP: 100, playerDiceCount: 1, playerDiceMax: 6, playerCritRate: 0f, equippedDiceFaces: AllFours);
                _cm.WiringPolicy = PlugFirstAttackOnly;
                _psm.Context.playerDefenseBase = 0;
                _psm.Context.playerDefense = 0;
                _cm.Down.gauge = triggerDownOnWire ? _cm.Down.gaugeMax - 1 : 0;

                _cm.ExecuteTurn();
                int dealt = 2000 - _cm.EnemyHP;
                if (triggerDownOnWire)
                    Assert.That(_psm.Context.GetAccumulated(BloodEdict.BloodKey), Is.EqualTo(0f), "配線 OnBossDown で得た【血】12 は OnWired で消費されること");
                _cm.QaAbortCombat();
                return dealt;
            }

            int dmgNoDown = RunOnce(false);
            int dmgWithDown = RunOnce(true);

            // 血令 OnBossDown (+12 血): 攻撃 +12 かつ BurstPctFor(12) が適用される（骨溶かしの黒油なしのためよろめき倍率は乗らない）
            int expectedBurstPct = BloodEdict.BurstPctFor(BloodEdict.DownBlood);
            Assert.That(dmgWithDown, Is.GreaterThan(dmgNoDown + BloodEdict.DownBlood - 1),
                $"配線起因 OnBossDown の +12 血が当ターン攻撃へ加算されること (noDown={dmgNoDown}, withDown={dmgWithDown}, burstPct={expectedBurstPct})");
        }

        // =========================================================================
        // #6 瘴気の外套: ライブ毒 >= 8 での -25% 被ダメ軽減 + ターン終了エコーの ctx.currentTurn
        // =========================================================================
        [Test]
        public void MiasmaMantle_UsesLivePoisonForDamageCut_AndCurrentTurnForEcho()
        {
            // (A) 配線前の毒 = 7 (< 8) でも、緑染みの小刀で配線中に毒 +2 -> 9 (>= 8) になれば敵攻撃 -25% が効く
            int RunDamageTaken(bool withMantle)
            {
                var passives = new List<string> { ItemIds.PoisonGreenKnife };
                if (withMantle) passives.Add(ItemIds.PoisonMantle);
                SetRun(new RunState { ownedPassiveItems = passives, playerHP = 100, playerMaxHP = 100 });
                var enemy = MakeEnemy("test_mantle_live", maxHp: 500, baseAtk: 40, def: 0);
                _cm.StartCombat(enemy, playerMaxHP: 100, playerDiceCount: 1, playerDiceMax: 6, playerCritRate: 0f, equippedDiceFaces: AllFours);
                _cm.WiringPolicy = PlugFirstAttackOnly;
                var ctx = _psm.Context;
                ctx.playerDefenseBase = 0;
                ctx.playerDefense = 0;
                // ターン開始ティックで 10 -> 半減して 5 (< MantleNeed=6)。配線後の緑染みの小刀で 5 + 2 = 7 (>= 6)。
                ctx.enemyStatusStacks[StatusRegistry.PoisonId] = 10;
                _cm.ExecuteTurn();
                int lost = 100 - _cm.PlayerHP;
                Assert.That(ctx.EnemyPoison, Is.GreaterThanOrEqualTo(PoisonCore.MantleNeed));
                _cm.QaAbortCombat();
                return lost;
            }

            int lostWithout = RunDamageTaken(false);
            int lostWith = RunDamageTaken(true);
            Assert.That(lostWithout, Is.EqualTo(40));
            Assert.That(lostWith, Is.EqualTo(40 * (100 - PoisonCore.MantleCutPct) / 100), $"配線後に毒 >= {PoisonCore.MantleNeed} となったライブ毒で瘴気の外套 -{PoisonCore.MantleCutPct}% が効くこと");

            // (B) ターン終了エコーで turn = ctx.currentTurn を使い、1〜5T は蓋付きの毒指輪 (+25%) が乗る
            SetRun(new RunState
            {
                ownedPassiveItems = new List<string> { ItemIds.PoisonMantle, ItemIds.PoisonRing },
                playerHP = 100,
                playerMaxHP = 100,
            });
            var dummy = MakeEnemy("test_mantle_echo", maxHp: 1000, baseAtk: 0, def: 0);
            _cm.StartCombat(dummy, playerMaxHP: 100, playerDiceCount: 1, playerDiceMax: 6, playerCritRate: 0f, equippedDiceFaces: AllFours);
            _cm.WiringPolicy = UnplugAll;
            var ectx = _psm.Context;
            ectx.enemyStatusStacks[StatusRegistry.PoisonId] = 32; // T1 開始ティック 32 -> 残 16 (>= 15)

            _cm.ExecuteTurn();

            var flags = PoisonItems.Mantle | PoisonItems.Ring;
            int echoTurn1 = PoisonCore.Damage(PoisonCore.Spend(16), flags, 0, false, 1000, PoisonCore.MantleEchoPct, turn: 1, poisonRelics: 2);
            int echoTurn99 = PoisonCore.Damage(PoisonCore.Spend(16), flags, 0, false, 1000, PoisonCore.MantleEchoPct, turn: 99, poisonRelics: 2);
            Assert.That(echoTurn1, Is.GreaterThan(echoTurn99), "蓋付きの毒指輪の 1〜5T 補正が式に反映されること");
            Assert.That(_cm.EnemyHP, Is.EqualTo(1000 - 32 - echoTurn1), "瘴気の外套のターン終了エコーが ctx.currentTurn=1 を渡していること");
        }

        // =========================================================================
        // #6 麻痺の吹き矢: 配線後に毒 >= 12 となれば防御完全無視が適用される
        // =========================================================================
        [Test]
        public void Blowpipe_IgnoresFullDefense_WhenWiringRaisesPoisonTo12()
        {
            SetRun(new RunState
            {
                ownedPassiveItems = new List<string> { ItemIds.PoisonBlowpipe, ItemIds.PoisonGreenKnife },
                playerHP = 100,
                playerMaxHP = 100,
            });
            var tank = MakeEnemy("test_blowpipe", maxHp: 500, baseAtk: 0, def: 100);
            _cm.StartCombat(tank, playerMaxHP: 100, playerDiceCount: 1, playerDiceMax: 6, playerCritRate: 0f, equippedDiceFaces: AllFours);
            _cm.WiringPolicy = PlugFirstAttackOnly;
            var ctx = _psm.Context;
            // ターン開始ティックで 22 -> 残 11 (< 12)。配線で緑染みの小刀 +2 -> 13 (>= 12)。
            ctx.enemyStatusStacks[StatusRegistry.PoisonId] = 22;

            _cm.ExecuteTurn();

            Assert.That(ctx.EnemyPoison, Is.EqualTo(13));
            // 毒 22 のターン開始ティック: floor(22 * 500 * 10 / 10000) = 11。
            // 攻撃ダメージ: 基礎2 + 出目4 = 6 (防御 100 を完全無視するため 1 に減衰しない)。
            int tickDmg = 22 * 500 * 10 / 10000;
            int hitDmg = 500 - tickDmg - _cm.EnemyHP;
            Assert.That(hitDmg, Is.GreaterThanOrEqualTo(6), "配線後毒 >= 12 の OnWired 判定で敵防御 100 を完全無視すること");
        }

        // =========================================================================
        // #9 PendingEnemyDamageKey / 遅効の毒刃: 攻撃中ダメージ・即死が敵反撃前に敵を倒す
        // =========================================================================
        [Test]
        public void PendingEnemyDamageAndSlowBlade_KillEnemyBeforeEnemyRetaliation()
        {
            // (A) 蓋付きの毒指輪の攻撃時【劇症】による PendingEnemyDamageKey が敵の反撃前に清算される
            SetRun(new RunState
            {
                ownedPassiveItems = new List<string> { ItemIds.PoisonRing },
                playerHP = 100,
                playerMaxHP = 100,
            });
            // maxHP=55, 毒60: 開始ティック floor(60*55*10/10000)=3 (残52, 毒30>=26) -> 攻撃6 (残46>0) -> 劇症(消費10 -> 50 dmg) が Pending 経由で撃破
            var e1 = MakeEnemy("test_pending_ring", maxHp: 55, baseAtk: 50, def: 0);
            _cm.StartCombat(e1, playerMaxHP: 100, playerDiceCount: 1, playerDiceMax: 6, playerCritRate: 0f, equippedDiceFaces: AllFours);
            _cm.WiringPolicy = PlugFirstAttackOnly;
            _psm.Context.playerDefenseBase = 0;
            _psm.Context.playerDefense = 0;
            _psm.Context.enemyStatusStacks[StatusRegistry.PoisonId] = 60;

            _cm.ExecuteTurn();

            Assert.That(_cm.EnemyHP, Is.EqualTo(0), "攻撃中に積まれた PendingEnemyDamageKey で敵を倒せること");
            Assert.That(_cm.PlayerHP, Is.EqualTo(100), "反撃前に敵が倒れたためプレイヤーは 0 被弾であること");
            if (_cm.IsCombatActive) _cm.QaAbortCombat();

            // (B) 遅効の毒刃の即死判定が敵の反撃前に発動して敵を倒す
            SetRun(new RunState
            {
                ownedPassiveItems = new List<string> { ItemIds.PoisonRing, ItemIds.PoisonSlowBlade },
                playerHP = 100,
                playerMaxHP = 100,
            });
            // maxHP=80, 毒60: 開始ティック floor(60*80*10/10000)=4 (残76, 毒30) -> 攻撃6 (残70) -> 劇症50 (残20>0 かつ <= 残毒20×2=40) -> 即死
            var e2 = MakeEnemy("test_slow_blade_exec", maxHp: 80, baseAtk: 50, def: 0);
            _cm.StartCombat(e2, playerMaxHP: 100, playerDiceCount: 1, playerDiceMax: 6, playerCritRate: 0f, equippedDiceFaces: AllFours);
            _cm.WiringPolicy = PlugFirstAttackOnly;
            _psm.Context.playerDefenseBase = 0;
            _psm.Context.playerDefense = 0;
            _psm.Context.enemyStatusStacks[StatusRegistry.PoisonId] = 60;

            _cm.ExecuteTurn();

            Assert.That(_cm.EnemyHP, Is.EqualTo(0), "遅効の毒刃の即死が反撃前に解決して敵を倒せること");
            Assert.That(_cm.PlayerHP, Is.EqualTo(100), "即死により敵反撃が発生せずプレイヤーは 0 被弾であること");
        }

        // =========================================================================
        // #10 骨溶かしの黒油: よろめき ×2.0 & 毒/劇症 ×2 + Resisted 時 OnBossDown 抑止
        // =========================================================================
        [Test]
        public void BoneMeltOil_StaggerEnables2xDamageAnd2xPoison_AndResistedSkipsOnBossDown()
        {
            // (A) T1 (小技ターン -> Stagger) で骨溶かしの黒油があると TakenMulNow=true かつ 毒ダメージ×2
            int RunStaggerTurn(bool withOil)
            {
                var passives = withOil ? new List<string> { ItemIds.PoisonOil } : new List<string>();
                SetRun(new RunState { ownedPassiveItems = passives, playerHP = 100, playerMaxHP = 100 });
                var boss = MakeBoss(BossIds.Layer5Judgment, maxHp: 2000, baseAtk: 30, def: 0, heavyPeriod: 5);
                _cm.StartCombat(boss, playerMaxHP: 100, playerDiceCount: 1, playerDiceMax: 6, playerCritRate: 0f, equippedDiceFaces: AllFours);
                _cm.WiringPolicy = PlugFirstAttackOnly;
                _psm.Context.enemyStatusStacks[StatusRegistry.PoisonId] = 20; // T1 開始ティック: floor(20*2000*10/10000)=40 -> 残毒 10
                _cm.Down.gauge = _cm.Down.gaugeMax - 1; // 攻撃出目 4 で T1 に Stagger

                _cm.ExecuteTurn();
                Assert.That(_cm.PlayerHP, Is.EqualTo(100), "よろめきで敵攻撃は中断されること");
                if (withOil)
                    Assert.That(_psm.Context.EnemyPoison, Is.EqualTo(10 + PoisonCore.OilDownPoison), "よろめきで OnBossDown の毒 +8 が入ること");
                int dealt = 2000 - _cm.EnemyHP;
                _cm.QaAbortCombat();
                return dealt;
            }

            int dealtNoOil = RunStaggerTurn(false); // 毒ティック 40 + 通常攻撃 6 = 46
            // 骨溶かしの黒油あり: 大ダウンと同等に 毒ティック 40×2(黒油)×2.0(BossDown.MulNow)=160 + 攻撃 6×2.0=12 -> 172
            int dealtWithOil = RunStaggerTurn(true);
            Assert.That(dealtNoOil, Is.EqualTo(46));
            Assert.That(dealtWithOil, Is.EqualTo(172), "骨溶かしの黒油でよろめき中にも大ダウンと同じ被ダメ ×2.0 と毒ティック ×2 が掛かること");

            // (B) チャージターン (T4 -> DownKind.Resisted) でゲージ満タンになっても OnBossDown (+8 毒) は発火しない
            SetRun(new RunState { ownedPassiveItems = new List<string> { ItemIds.PoisonOil }, playerHP = 100, playerMaxHP = 100 });
            var bossCharge = MakeBoss(BossIds.Layer5Judgment, maxHp: 2000, baseAtk: 1, def: 0, heavyPeriod: 5);
            _cm.StartCombat(bossCharge, playerMaxHP: 100, playerDiceCount: 1, playerDiceMax: 6, playerCritRate: 0f, equippedDiceFaces: AllFours);
            _cm.WiringPolicy = UnplugAll;
            _cm.ExecuteTurn(); // T1
            _cm.ExecuteTurn(); // T2
            _cm.ExecuteTurn(); // T3
            Assert.That(CombatManager.DownKindAt(bossCharge, 4, 1f, false), Is.EqualTo(DownKind.Resisted), "T4 は溜め無効ターンであること");
            _cm.Down.gauge = _cm.Down.gaugeMax - 1;
            _cm.WiringPolicy = PlugFirstAttackOnly;
            _cm.ExecuteTurn(); // T4: Resisted

            Assert.That(_psm.Context.EnemyPoison, Is.EqualTo(0), "溜め無効 (DownKind.Resisted) では OnBossDown (+8 毒) が発火しないこと");
            Assert.That(BossDown.TakenMulNow, Is.False);
        }

        // =========================================================================
        // #13 兆し読みの賽: 大技ターンに攻撃・防御カードの挿した出目自体を Effect 前に 2 倍
        // =========================================================================
        [Test]
        public void HeavyRead_DoublesPluggedDieBeforeCardEffect_OnAttackAndBlockCards()
        {
            // 貫通弾 (Attack: sum * PiercerMul=6, 無条件), 二重障壁 (Block・偶数条件: shield += sum + InsulatorBonus=4), 剛腕 (pipMul *= 2)
            var board = new List<string> { TerminalIds.Piercer, TerminalIds.Insulator, TerminalIds.Transformer };
            var dice = new[] { 4, 6 };

            // (A) 大技ターン (heavyTurn = true): Piercer=4*2*6=48 (旧バグは 4*6+4=28), Insulator shield=6*2+4=16 & blockAdd=0
            var envHeavy = new TerminalEnv { dieId = DieIds.HeavyRead, heavyTurn = true, hp = 50, maxHp = 50, enemyHp = 500, enemyMaxHp = 500 };
            var stA = new TerminalBattleState();
            var oHeavy = TerminalCards.Resolve(board, new[] { 0, 1 }, dice, envHeavy, stA);
            Assert.That(oHeavy.attackAdd, Is.EqualTo(4 * 2 * TerminalCards.PiercerMul), "貫通弾で出目 4 が Effect 前に 2 倍され 8×6=48 になること");
            Assert.That(oHeavy.shield, Is.EqualTo(6 * 2 + TerminalCards.InsulatorBonus), "二重障壁で出目 6 が Effect 前に 2 倍され 12+4=16 シールドになること");
            Assert.That(oHeavy.blockAdd, Is.EqualTo(0), "旧 post-effect の blockAdd +6 残骸が無いこと");

            // (B) 剛腕との乗算: Piercer に出目 4 + 剛腕(補助カード)に出目 3 -> Piercer = 4 * 2(剛腕) * 2(兆し読み) * PiercerMul, 剛腕自身は補助なので 3 * TransformerAttackMul
            var stB = new TerminalBattleState();
            var oStack = TerminalCards.Resolve(board, new[] { 0, 2 }, new[] { 4, 3 }, envHeavy, stB);
            Assert.That(oStack.attackAdd, Is.EqualTo(4 * 2 * 2 * TerminalCards.PiercerMul + 3 * TerminalCards.TransformerAttackMul), "剛腕と兆し読みの賽が両方 Effect 前に掛かること");

            // (C) 非大技ターン (heavyTurn = false): 倍化なし
            var envNormal = new TerminalEnv { dieId = DieIds.HeavyRead, heavyTurn = false, hp = 50, maxHp = 50, enemyHp = 500, enemyMaxHp = 500 };
            var stC = new TerminalBattleState();
            var oNorm = TerminalCards.Resolve(board, new[] { 0, 1 }, dice, envNormal, stC);
            Assert.That(oNorm.attackAdd, Is.EqualTo(4 * TerminalCards.PiercerMul));
            Assert.That(oNorm.shield, Is.EqualTo(6 + TerminalCards.InsulatorBonus));
        }

        // =========================================================================
        // #14 〈画竜点睛〉 & 〈無我無心〉: ヒット数ではなく「発動した攻撃カード枚数」で判定
        // =========================================================================
        [Test]
        public void KatanaSkills_CountDistinctAttackCards_NotHitCount()
        {
            // (A) 1 枚の多段攻撃カード〈二刀流〉に 2 個挿し (2 ヒット・攻撃カード 1 枚) + 防御 1 枚 -> 無我無心ペナルティ無し・画竜点睛発火
            SetRun(new RunState
            {
                equippedWeaponId = ItemIds.Ryusen,
                terminalDeck = new List<string> { TerminalIds.Twin, TerminalIds.Block, TerminalIds.Block, TerminalIds.Block, TerminalIds.Block },
                playerHP = 100,
                playerMaxHP = 100,
            });
            var enemy = MakeEnemy("test_katana_twin", maxHp: 5000, baseAtk: 0, def: 0);
            _cm.StartCombat(enemy, playerMaxHP: 100, playerDiceCount: 3, playerDiceMax: 6, playerCritRate: 0f, equippedDiceFaces: AllFours);
            _cm.WiringPolicy = (dice, tele) =>
            {
                var board = _cm.TerminalDeck.board;
                int twinSlot = board.IndexOf(TerminalIds.Twin);
                int blkSlot = board.IndexOf(TerminalIds.Block);
                return new WiringPlan { slots = new[] { twinSlot, twinSlot, blkSlot } };
            };
            long garyoBefore = CombatManager.WeaponGaryoFired;
            _cm.ExecuteTurn();

            Assert.That(_cm.LastTerminalOutcome.attackHits.Count, Is.EqualTo(2), "二刀流 2 個挿しは 2 ヒットであること");
            Assert.That(_cm.LastTerminalOutcome.attackCardCount, Is.EqualTo(1), "発動攻撃カード枚数は 1 枚であること");
            Assert.That(_psm.Context.attackCardCount, Is.EqualTo(1));
            Assert.That(CombatManager.WeaponGaryoFired, Is.EqualTo(garyoBefore + 1), "1 枚多段攻撃で画竜点睛が 1 ターン 1 回発火すること");
            // 無我無心が武器攻撃力 0 にしていない & 他の端子の目 (4) × 200% = +8 が乗っていること (防御出目 1 個で +5 ブロック)
            Assert.That(_psm.Context.mutualAttackBonus, Is.GreaterThanOrEqualTo(CombatRules.MugaBonus(4)), "無我無心の武器攻撃力 0 ペナルティが発動せず、ボーナスが乗ること");
            Assert.That(_psm.Context.itemBlockBonus, Is.GreaterThanOrEqualTo(CombatRules.MugaBlock(1)));
            _cm.QaAbortCombat();

            // (B) 1 枚の攻撃カードを【再起動】で 2 ヒット化 (攻撃カード 1 枚) -> 同じく画竜点睛発火・無我無心ボーナス有効
            SetRun(new RunState
            {
                equippedWeaponId = ItemIds.Ryusen,
                ownedPassiveItems = new List<string> { ItemIds.ChargeFork },
                terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Block, TerminalIds.Block, TerminalIds.Block, TerminalIds.Block },
                playerHP = 100,
                playerMaxHP = 100,
            });
            _cm.StartCombat(MakeEnemy("test_katana_reboot", maxHp: 5000, baseAtk: 0, def: 0), playerMaxHP: 100, playerDiceCount: 2, playerDiceMax: 6, playerCritRate: 0f, equippedDiceFaces: AllFours);
            _psm.Context.AddCharge(ChargeCore.RebootCostBase);
            _cm.WiringPolicy = (dice, tele) =>
            {
                var board = _cm.TerminalDeck.board;
                int atkSlot = board.IndexOf(TerminalIds.Attack);
                int blkSlot = board.IndexOf(TerminalIds.Block);
                return new WiringPlan { slots = new[] { atkSlot, blkSlot }, reboot = atkSlot };
            };
            long garyoBeforeReboot = CombatManager.WeaponGaryoFired;
            _cm.ExecuteTurn();

            Assert.That(_cm.LastTerminalOutcome.attackHits.Count, Is.EqualTo(2), "再起動で 2 ヒットであること");
            Assert.That(_cm.LastTerminalOutcome.attackCardCount, Is.EqualTo(1), "再起動しても発動攻撃カード枚数は 1 枚であること");
            Assert.That(CombatManager.WeaponGaryoFired, Is.EqualTo(garyoBeforeReboot + 1), "再起動ありの 1 枚攻撃でも画竜点睛が 1 回だけ発火すること");
            Assert.That(_psm.Context.mutualAttackBonus, Is.GreaterThanOrEqualTo(CombatRules.MugaBonus(4)));
            _cm.QaAbortCombat();

            // (C) 2 枚の異なる攻撃カードを発動 -> attackCardCount == 2 で無我無心ペナルティ発火 & 画竜点睛不発
            SetRun(new RunState
            {
                equippedWeaponId = ItemIds.Ryusen,
                terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Attack, TerminalIds.Block, TerminalIds.Block, TerminalIds.Block },
                playerHP = 100,
                playerMaxHP = 100,
            });
            _cm.StartCombat(MakeEnemy("test_katana_two", maxHp: 5000, baseAtk: 0, def: 0), playerMaxHP: 100, playerDiceCount: 2, playerDiceMax: 6, playerCritRate: 0f, equippedDiceFaces: AllFours);
            _cm.WiringPolicy = (dice, tele) =>
            {
                var board = _cm.TerminalDeck.board;
                int a0 = board.IndexOf(TerminalIds.Attack);
                int a1 = board.IndexOf(TerminalIds.Attack, a0 + 1);
                return new WiringPlan { slots = new[] { a0, a1 } };
            };
            long garyoBeforeTwo = CombatManager.WeaponGaryoFired;
            _cm.ExecuteTurn();

            Assert.That(_cm.LastTerminalOutcome.attackCardCount, Is.EqualTo(2));
            Assert.That(CombatManager.WeaponGaryoFired, Is.EqualTo(garyoBeforeTwo), "攻撃カード 2 枚では画竜点睛が不発であること");
            Assert.That(_psm.Context.mutualAttackBonus, Is.EqualTo(-_cm.PlayerAttackPower), "攻撃カード 2 枚で無我無心が武器攻撃力 0 ペナルティを与えること");
        }

        // =========================================================================
        // #15 燧石の指輪: s.doubled == false のターンでも 2 回目以降の爆発に +40% が掛かる
        // =========================================================================
        [Test]
        public void FlintRing_Applies40PctPerAdditionalBurst_EvenWhenNotDoubled()
        {
            var s = new HeatCore.State
            {
                items = HeatItems.Flint,
                weaponAttack = 10,
                doubled = false,
                burstsTurn = 2,
                burstsTotal = 2,
            };
            var b = new HeatCore.Burst { super = false, excess = 0 };
            int baseDmg = HeatCore.BaseDamage(in s); // 22 + 10*4 = 62
            int dmg2 = HeatCore.Damage(in s, in b);
            Assert.That(dmg2, Is.EqualTo(baseDmg * (100 + HeatCore.FlintPctPerBurst) / 100), "s.doubled=false でも 2 回目の爆発に +40% が掛かること");

            s.burstsTurn = 3;
            s.burstsTotal = 3;
            int dmg3 = HeatCore.Damage(in s, in b);
            Assert.That(dmg3, Is.EqualTo(baseDmg * (100 + 2 * HeatCore.FlintPctPerBurst) / 100), "3 回目の爆発に +80% が掛かること");
        }

        // =========================================================================
        // #17 血止め知らずの針箱: 他の出血付与源が無くても 2 撃目以降に +3 出血を付与
        // =========================================================================
        [Test]
        public void Needles_Adds3BleedOnSecondHit_WithoutOtherBleedSources()
        {
            var board = new List<string> { TerminalIds.Attack, TerminalIds.Attack };
            var env = new TerminalEnv { hp = 50, maxHp = 50, enemyHp = 500, enemyMaxHp = 500 };
            var st = new TerminalBattleState { bleedItems = BleedItems.Needles };

            var o = TerminalCards.Resolve(board, new[] { 0, 1 }, new[] { 3, 4 }, env, st);

            Assert.That(o.attackHits.Count, Is.EqualTo(2));
            Assert.That(o.attackHitBleed[0], Is.EqualTo(0), "1 撃目には針箱の出血が乗らないこと");
            Assert.That(o.attackHitBleed[1], Is.EqualTo(BleedCore.NeedlesBleed), "他に出血源が無くても (g==0) 2 撃目に +3 出血が付与されること");
        }

        // =========================================================================
        // #18 墓標の賽: 戦闘ターン終端 6F 自傷 + 非戦闘マップ飢餓/嵐 + 非戦闘イベント死からの踏みとどまり
        // =========================================================================
        [Test]
        public void GravestoneDie_SurvivesCombatTurnEndDrain_AndNonCombatMapAndEventDeaths()
        {
            // (A) 戦闘ターン終端: 6層毎ターン自傷 (perTurnSelfDamage) で HP 1 -> 0 になったとき砕けて HP 1 生存
            var mod6 = FloorModifierDatabase.Get(6);
            Assert.That(mod6, Is.Not.Null);
            Assert.That(mod6.perTurnSelfDamage, Is.GreaterThan(0));
            SetActiveModifier(mod6);
            SetRun(new RunState
            {
                equippedDiceId = DieIds.Gravestone,
                playerHP = 20,
                playerMaxHP = 20,
            });
            // 敵攻撃 19 で HP 20 -> 1 (まだ致死ではない) -> FinishTurnCommon の 6F 自傷で 1 -> 0 -> 墓標の賽が砕けて HP 1 生存
            var e6 = MakeEnemy("test_gravestone_6f", maxHp: 500, baseAtk: 19, def: 999);
            _cm.StartCombat(e6, playerMaxHP: 20, playerDiceCount: 1, playerDiceMax: 6, playerCritRate: 0f, equippedDiceFaces: DieFaces1To6);
            _cm.WiringPolicy = UnplugAll;
            _psm.Context.playerDefenseBase = 0;
            _psm.Context.playerDefense = 0;

            _cm.ExecuteTurn();

            Assert.That(_cm.IsCombatActive, Is.True, "6F ターン終端自傷で墓標の賽が砕けて戦闘継続すること");
            Assert.That(_cm.PlayerHP, Is.EqualTo(1), "墓標の賽発動後は HP 1 で踏みとどまること");
            Assert.That(_gm.Run.equippedDiceId, Is.EqualTo(DieIds.Starting), "墓標の賽が砕けて角の取れた賽へ戻ること");
            _cm.QaAbortCombat();
            SetActiveModifier(null);

            // (B) 非戦闘マップ (飢餓 / 嵐): MapManager.RunWallet.PayHp
            var mapRun = new RunState
            {
                equippedDiceId = DieIds.Gravestone,
                playerHP = 5,
                playerMaxHP = 50,
            };
            SetRun(mapRun);
            var walletType = typeof(MapManager).GetNestedType("RunWallet", BindingFlags.NonPublic);
            Assert.That(walletType, Is.Not.Null);
            var wallet = (IFreeMapWallet)Activator.CreateInstance(walletType);

            bool died1 = wallet.PayHp(10);
            Assert.That(died1, Is.False, "マップ自傷 (嵐/飢餓) で墓標の賽が砕けて死亡を回避すること");
            Assert.That(mapRun.playerHP, Is.EqualTo(1));
            Assert.That(mapRun.equippedDiceId, Is.EqualTo(DieIds.Starting));

            bool died2 = wallet.PayHp(10);
            Assert.That(died2, Is.True, "既に砕けた後の 2 回目の致死マップ自傷では死亡すること");
            Assert.That(mapRun.playerHP, Is.EqualTo(0));

            // (C) 非戦闘イベント: EventEffectExecutor (HpDelta / HpSetTo)
            var evRun1 = new RunState { equippedDiceId = DieIds.Gravestone, playerHP = 10, playerMaxHP = 50 };
            var resDelta = EventEffectExecutor.Execute(new List<EventEffect> { new EventEffect { type = EventEffectType.HpDelta, amount = -25 } }, evRun1);
            Assert.That(resDelta.playerDied, Is.False, "イベント HpDelta 致死で墓標の賽が砕けて生存すること");
            Assert.That(evRun1.playerHP, Is.EqualTo(1));
            Assert.That(evRun1.equippedDiceId, Is.EqualTo(DieIds.Starting));

            var evRun2 = new RunState { equippedDiceId = DieIds.Gravestone, playerHP = 10, playerMaxHP = 50 };
            var resSet = EventEffectExecutor.Execute(new List<EventEffect> { new EventEffect { type = EventEffectType.HpSetTo, amount = 0 } }, evRun2);
            Assert.That(resSet.playerDied, Is.False, "イベント HpSetTo(0) で墓標の賽が砕けて生存すること");
            Assert.That(evRun2.playerHP, Is.EqualTo(1));
            Assert.That(evRun2.equippedDiceId, Is.EqualTo(DieIds.Starting));
        }
    }
}
#endif
