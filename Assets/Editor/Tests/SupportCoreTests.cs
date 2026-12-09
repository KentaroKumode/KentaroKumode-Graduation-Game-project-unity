#if UNITY_EDITOR || SUPPORT_CORE_TEST_RUNNER
using System;
using System.Collections.Generic;
using CombatSystem;
using GameLoop;
using ItemSystem.PassiveSkills;
using NUnit.Framework;

namespace AutoTest.EditorTests
{
    /// <summary>援護の軸 (案1: 矢軸 Branch A と砲弾軸 Branch B の完全分離・武器ステータス 3 能力連動・VFX v9 パケット因果メタデータ・干渉防止) の単体テスト。</summary>
    [TestFixture]
    public sealed class SupportCoreTests
    {
        private const int VescaP1Hp = 5481;
        private const int VescaP1Def = 14;
        private const int DummyHp = 99999;

        private const SupportItems AllCannonRelics =
            SupportItems.IronBall | SupportItems.AimGear | SupportItems.FlashPan | SupportItems.SiegeCannon | SupportItems.TwinMortar;

        [TearDown]
        public void Cleanup()
        {
            CardRules.SupportStartAmmo = 0;
            CardRules.SupportFireBlock = 0;
        }

        /// <summary>純矢構成 (砲弾秘宝 0 個) の開幕 → T1 開始 → カード 3 枚＋配線条件シーケンスを実行し、全弾種・発射数・与ダメ・周回数を検証用に収集するヘルパ。</summary>
        private static (int shots, int dmg, int endAmmo, int endHp, int reignitions, int nonArrowShots) RunPureArrowTurn(
            SupportItems items, int weaponAtk, int weaponDef, int weaponPen,
            int targetHp, int targetDef, int cards, bool reloadPlus, bool cmdArrow, int bossDownMul)
        {
            Assert.That(items & AllCannonRelics, Is.EqualTo(SupportItems.None), "純矢構成に砲弾秘宝が含まれてはならない");

            var s = SupportCore.InitState(
                items: items,
                weaponAtk: weaponAtk,
                weaponDef: weaponDef,
                weaponPen: weaponPen,
                enemyDefense: targetDef);

            int openHp = DummyHp;
            SupportCore.BattleStartPure(
                ref s, isEliteOrBoss: true, stepsSinceBattle: 0,
                sparkOpeningAmmo: 0, cardStartAmmo: 0, ref openHp,
                hasSupportLoadout: reloadPlus || cmdArrow);

            int hp = targetHp;
            int nonArrow = 0;
            var totalFx = default(SupportCore.StepEffects);

            void DrainWithDown()
            {
                while (hp > 0 && SupportCore.TryPopNextShot(ref s, out var shot, ref totalFx))
                {
                    if (shot.kind != SupportShotKind.Arrow) nonArrow++;
                    int d = shot.landed * bossDownMul;
                    hp = Math.Max(0, hp - d);
                    SupportCore.CompleteShotLanding(ref s, in shot, d, ref totalFx, targetAlive: hp > 0);
                    if (hp <= 0)
                    {
                        SupportCore.ClearPending(ref s);
                        break;
                    }
                }
                if (hp <= 0) SupportCore.ClearPending(ref s);
            }

            SupportCore.BeginTurn(ref s, newTurn: 1);
            if (hp > 0 && SupportCore.EnqueueTuningForkEcho(ref s) > 0) DrainWithDown();
            if (SupportCore.Has(items, SupportItems.BottomlessQuiver) && hp > 0)
            {
                SupportCore.EnqueueGainAmmo(ref s, 1, fromOtherRelic: false);
                DrainWithDown();
            }

            for (int ci = 0; ci < cards; ci++)
            {
                if (hp <= 0 || s.turnShotsFired >= SupportCore.HardShotFusePerTurn) break;
                if (s.items != SupportItems.None)
                {
                    SupportCore.EnqueueGainAmmo(ref s, 1, fromOtherRelic: false);
                    DrainWithDown();
                }
                if (ci == 0 && reloadPlus && hp > 0)
                {
                    SupportCore.EnqueueGainAmmo(ref s, 4, fromOtherRelic: false);
                    DrainWithDown();
                }
                if (ci == 1 && cmdArrow && s.ammo > 0 && hp > 0)
                {
                    int sp = Math.Min(SupportCore.CommandArrowMaxSpend, s.ammo);
                    s.ammo -= sp;
                    SupportCore.EnqueueSpendArrows(
                        ref s, sp * SupportCore.CommandArrowShotsPerAmmo,
                        SupportCore.ArrowBase(in s, SupportCore.CommandArrowOffset),
                        SupportCore.CommandArrowPenPct, isNewLap: false, sourceId: SupportCore.SrcCommandArrow);
                    DrainWithDown();
                }
                if (hp > 0)
                {
                    SupportCore.QueueMetronomeOnCard(ref s);
                    DrainWithDown();
                }
            }

            if (SupportCore.Has(items, SupportItems.SignalTag) && hp > 0 && s.turnShotsFired < SupportCore.HardShotFusePerTurn)
            {
                SupportCore.EnqueueArrows(ref s, SupportCore.SignalTagShots, SupportCore.ArrowBase(in s, SupportCore.SignalTagOffset), SupportCore.SignalTagPenPct, SupportCore.SrcSignalTag);
                DrainWithDown();
                if (hp > 0)
                {
                    SupportCore.EnqueueGainAmmo(ref s, SupportCore.SignalTagAmmo, fromOtherRelic: true);
                    DrainWithDown();
                }
            }
            if (SupportCore.Has(items, SupportItems.Bandolier) && hp > 0 && s.turnShotsFired < SupportCore.HardShotFusePerTurn)
            {
                SupportCore.EnqueueArrows(ref s, 1, SupportCore.ArrowBase(in s, SupportCore.BandolierOffset), SupportCore.BandolierPenPct, SupportCore.SrcBandolier);
                DrainWithDown();
                if (hp > 0)
                {
                    SupportCore.EnqueueGainAmmo(ref s, SupportCore.BandolierAmmo, fromOtherRelic: true);
                    DrainWithDown();
                }
            }
            if (SupportCore.Has(items, SupportItems.HammerBuckle) && cards >= 3 && hp > 0 && s.turnShotsFired < SupportCore.HardShotFusePerTurn)
            {
                SupportCore.EnqueueArrows(ref s, SupportCore.HammerBuckleShots, SupportCore.ArrowBase(in s, SupportCore.HammerBuckleOffset), SupportCore.HammerBucklePenPct, SupportCore.SrcHammerBuckle);
                DrainWithDown();
            }
            if (SupportCore.Has(items, SupportItems.PowderPouch) && hp > 0 && s.turnShotsFired < SupportCore.HardShotFusePerTurn)
            {
                SupportCore.EnqueueArrows(ref s, 1, SupportCore.ArrowBase(in s, SupportCore.PouchOffset), SupportCore.PouchPenPct, SupportCore.SrcPowderPouch);
                DrainWithDown();
                if (hp > 0)
                {
                    SupportCore.EnqueueGainAmmo(ref s, SupportCore.PouchAmmo, fromOtherRelic: true);
                    DrainWithDown();
                }
            }

            return (totalFx.shotsFired, totalFx.totalLanded, s.ammo, hp, s.reignitionsTurn, nonArrow);
        }

        [Test]
        public void AxisDefinition_And_GateBoons()
        {
            Assert.That(AxisRules.Support, Is.EqualTo("援護"));
            Assert.That(AxisRules.Role, Is.EqualTo(AxisRules.Support));
            Assert.That(AxisRules.WordOf("援護"), Is.EqualTo("号令"));
            Assert.That(GateBoons.AxisToKind("援護"), Is.EqualTo(GateBoons.KindRole));
            Assert.That(GateBoons.KindLabel(GateBoons.KindRole), Is.EqualTo("号令"));
            Assert.That(GateBoons.SupportDmgPct(0), Is.EqualTo(15));
            Assert.That(GateBoons.SupportDmgPct(1), Is.EqualTo(25));
            Assert.That(GateBoons.SupportDmgPct(2), Is.EqualTo(40));
            Assert.That(GateBoons.SupportDmgPct(3), Is.EqualTo(65));
            Assert.That(GateBoons.SupportTurnAmmo(0), Is.EqualTo(1));
            Assert.That(GateBoons.SupportTurnAmmo(1), Is.EqualTo(1));
            Assert.That(GateBoons.SupportTurnAmmo(2), Is.EqualTo(2));
            Assert.That(GateBoons.SupportTurnAmmo(3), Is.EqualTo(3));
        }

        /// <summary>① 純矢構成 (砲弾秘宝 0 個) での減衰〜臨界突破曲線 &amp; 全弾 Arrow (砲弾 0 発) 検証。</summary>
        [Test]
        public void PureArrowBranchA_DampingToCriticalityCurve_And_ZeroCannonShots()
        {
            // 1) 4 コア + B 燃料 2 品 (T2剣 atk=4, def=2): 減衰停止・全弾 Arrow
            var core4 = SupportItems.SignalTag | SupportItems.Bandolier
                      | SupportItems.Metronome | SupportItems.TwinMirror
                      | SupportItems.Chalice | SupportItems.BottomlessQuiver;
            var rCore4 = RunPureArrowTurn(core4, weaponAtk: 4, weaponDef: 2, weaponPen: 0, VescaP1Hp, VescaP1Def, cards: 3, reloadPlus: false, cmdArrow: false, bossDownMul: 1);
            Assert.That(rCore4.nonArrowShots, Is.EqualTo(0), "砲弾は 0 発");
            Assert.That(rCore4.shots, Is.InRange(20, 45), "4コア T2 は序盤帯で減衰停止");
            Assert.That(rCore4.endHp, Is.GreaterThan(0));

            // 2) 中間構成 (+ 風切りの矢羽根[5着弾] + 予備の矢束[75ダメ]): T2剣で減衰停止・4コアより着弾数が伸びる
            var midItems = core4 | SupportItems.Fletching | SupportItems.SpareSheaf;
            var rMid = RunPureArrowTurn(midItems, weaponAtk: 4, weaponDef: 2, weaponPen: 0, VescaP1Hp, VescaP1Def, cards: 3, reloadPlus: false, cmdArrow: false, bossDownMul: 1);
            Assert.That(rMid.nonArrowShots, Is.EqualTo(0));
            Assert.That(rMid.shots, Is.GreaterThan(rCore4.shots));
            Assert.That(rMid.shots, Is.LessThan(SupportCore.HardShotFusePerTurn), "中間構成 T2 も減衰停止");
            Assert.That(rMid.endHp, Is.GreaterThan(0));

            // 3) 純矢フル構成 (砲弾秘宝 0 個: 木札 + 弾帯 + 角笛 + 単眼鏡 + 矢束 + メトロ + 合わせ鏡 + 矢羽根 + 銀杯 + 無尽 + 専用カード 2 枚)
            var fullArrowItems = SupportItems.SignalTag | SupportItems.Bandolier
                               | SupportItems.Bugle | SupportItems.Monocle | SupportItems.SpareSheaf
                               | SupportItems.Metronome | SupportItems.TwinMirror | SupportItems.Fletching
                               | SupportItems.Chalice | SupportItems.BottomlessQuiver;

            // T2 剣 (atk=4, def=2): 129 発 (3453 dmg) で減衰停止し、ヴェスカ P1 (5481 HP) は生存
            var rT2 = RunPureArrowTurn(fullArrowItems, weaponAtk: 4, weaponDef: 2, weaponPen: 0, VescaP1Hp, VescaP1Def, cards: 3, reloadPlus: true, cmdArrow: true, bossDownMul: 1);
            Assert.That(rT2.nonArrowShots, Is.EqualTo(0));
            Assert.That(rT2.shots, Is.GreaterThan(rMid.shots));
            Assert.That(rT2.shots, Is.LessThan(SupportCore.HardShotFusePerTurn), "T2 フル構成は減衰停止");
            Assert.That(rT2.endHp, Is.GreaterThan(0), "T2 ではヴェスカ P1 を 1T ワンパンしない");

            // T3 剣 (atk=7, def=3): 通常時は 145 発 (4725 dmg) で減衰停止、ボス大ダウン (×2.0) では臨界突破してヴェスカ P1 撃破 & 無限標的なら 150 発ヒューズ完走
            var rT3Normal = RunPureArrowTurn(fullArrowItems, weaponAtk: 7, weaponDef: 3, weaponPen: 0, VescaP1Hp, VescaP1Def, cards: 3, reloadPlus: true, cmdArrow: true, bossDownMul: 1);
            Assert.That(rT3Normal.nonArrowShots, Is.EqualTo(0));
            Assert.That(rT3Normal.shots, Is.GreaterThan(rT2.shots));
            Assert.That(rT3Normal.dmg, Is.GreaterThan(rT2.dmg));
            Assert.That(rT3Normal.shots, Is.LessThan(SupportCore.HardShotFusePerTurn), "T3 通常時は減衰停止");
            Assert.That(rT3Normal.endHp, Is.GreaterThan(0));

            var rT3DownKill = RunPureArrowTurn(fullArrowItems, weaponAtk: 7, weaponDef: 3, weaponPen: 0, VescaP1Hp, VescaP1Def, cards: 3, reloadPlus: true, cmdArrow: true, bossDownMul: 2);
            Assert.That(rT3DownKill.nonArrowShots, Is.EqualTo(0));
            Assert.That(rT3DownKill.endHp, Is.EqualTo(0), "T3 ボスダウン (×2.0) でヴェスカ P1 撃破");

            var rT3DownFuse = RunPureArrowTurn(fullArrowItems, weaponAtk: 7, weaponDef: 3, weaponPen: 0, DummyHp, VescaP1Def, cards: 3, reloadPlus: true, cmdArrow: true, bossDownMul: 2);
            Assert.That(rT3DownFuse.nonArrowShots, Is.EqualTo(0));
            Assert.That(rT3DownFuse.shots, Is.EqualTo(SupportCore.HardShotFusePerTurn), "T3 ボスダウン無限標的は 150 発ヒューズ到達");

            // T4 剣 (atk=10, def=4) / T4 斧 (atk=11, def=0): 通常時でもヴェスカ P1 (5481 HP) を撃破し、無限標的なら 150 発ヒューズ到達
            var rT4Sword = RunPureArrowTurn(fullArrowItems, weaponAtk: 10, weaponDef: 4, weaponPen: 0, VescaP1Hp, VescaP1Def, cards: 3, reloadPlus: true, cmdArrow: true, bossDownMul: 1);
            var rT4Axe = RunPureArrowTurn(fullArrowItems, weaponAtk: 11, weaponDef: 0, weaponPen: 0, VescaP1Hp, VescaP1Def, cards: 3, reloadPlus: true, cmdArrow: true, bossDownMul: 1);
            var allPureArrow = fullArrowItems | SupportItems.Beacon | SupportItems.HammerBuckle | SupportItems.PowderPouch | SupportItems.WarFan;
            var rT4SwordFuse = RunPureArrowTurn(fullArrowItems, weaponAtk: 10, weaponDef: 4, weaponPen: 0, DummyHp, VescaP1Def, cards: 3, reloadPlus: true, cmdArrow: true, bossDownMul: 1);
            var rT4AxeFuse = RunPureArrowTurn(allPureArrow, weaponAtk: 11, weaponDef: 0, weaponPen: 0, DummyHp, VescaP1Def, cards: 3, reloadPlus: true, cmdArrow: true, bossDownMul: 1);
            Assert.That(rT4Sword.nonArrowShots, Is.EqualTo(0));
            Assert.That(rT4Axe.nonArrowShots, Is.EqualTo(0));
            Assert.That(rT4Sword.endHp, Is.EqualTo(0), "T4 剣フル構成は通常時でもヴェスカ P1 撃破");
            Assert.That(rT4Axe.endHp, Is.EqualTo(0), "T4 斧フル構成は通常時でもヴェスカ P1 撃破");
            Assert.That(rT4SwordFuse.shots, Is.EqualTo(SupportCore.HardShotFusePerTurn), "T4 剣フル構成は無限標的で 150 発ヒューズ到達");
            Assert.That(rT4AxeFuse.shots, Is.EqualTo(SupportCore.HardShotFusePerTurn), "T4 斧＋軍配フル構成は無限標的で 150 発ヒューズ到達");

            // T4 短剣 (atk=8, pen=20): 高防御敵 (DEF 36・単眼鏡なし) に対し、貫通 0 の T4 斧 (atk=11, pen=0) を上回り 150 発ヒューズに到達・ヴェスカ相当 HP を撃破すること！
            var allPureArrowNoMonocle = (fullArrowItems | SupportItems.Beacon | SupportItems.HammerBuckle | SupportItems.PowderPouch | SupportItems.WarFan) & ~SupportItems.Monocle;
            var rT4AxeHighDef = RunPureArrowTurn(allPureArrowNoMonocle, weaponAtk: 11, weaponDef: 0, weaponPen: 0, DummyHp, targetDef: 36, cards: 3, reloadPlus: true, cmdArrow: true, bossDownMul: 1);
            var rT4DagHighDef = RunPureArrowTurn(allPureArrowNoMonocle, weaponAtk: 8, weaponDef: 0, weaponPen: 20, DummyHp, targetDef: 36, cards: 3, reloadPlus: true, cmdArrow: true, bossDownMul: 1);
            Assert.That(rT4DagHighDef.nonArrowShots, Is.EqualTo(0), "T4 短剣も全弾 Arrow");
            Assert.That(rT4DagHighDef.dmg, Is.GreaterThan(rT4AxeHighDef.dmg), "単眼鏡なし対高防御敵 (DEF 36) では T4 短剣 (pen=20) が T4 斧 (atk=11, pen=0) の総火力を上回る");
            Assert.That(rT4DagHighDef.dmg, Is.GreaterThan(VescaP1Hp), "T4 短剣は DEF 36 相手でもヴェスカ P1 相当 HP を突破");
            Assert.That(rT4DagHighDef.shots, Is.EqualTo(SupportCore.HardShotFusePerTurn), "T4 短剣は DEF 36 相手でも 150 発ヒューズ到達");
        }

        /// <summary>② 武器ステータス 3 能力連動 (weaponDef 開幕装填・非援護ラン 0 維持・weaponPen 防御貫通・weaponAtk オフセット) 検証。</summary>
        [Test]
        public void WeaponStatScaling_OpeningAmmoFromDef_NonSupportZero_And_DaggerArmorPen()
        {
            int hp = DummyHp;

            // 1) 非援護ラン (援護秘宝なし・専用カードなし・種火/挑戦/門なし): T4 盾 (weaponDef = 9) でも開幕装填は 0 のまま！
            var nonSupport = SupportCore.InitState(items: SupportItems.None, weaponAtk: 7, weaponDef: 9, weaponPen: 0);
            SupportCore.BattleStartPure(ref nonSupport, isEliteOrBoss: false, stepsSinceBattle: 0, sparkOpeningAmmo: 0, cardStartAmmo: 0, ref hp, hasSupportLoadout: false);
            Assert.That(nonSupport.ammo, Is.EqualTo(0), "非援護ランでは武器防御が開幕装填に入らない");

            // 2) 援護秘宝あり: T4 盾 (weaponDef = 9) が開幕装填 +9 に入る
            var withRelic = SupportCore.InitState(items: SupportItems.IronBall, weaponAtk: 7, weaponDef: 9, weaponPen: 0);
            SupportCore.BattleStartPure(ref withRelic, isEliteOrBoss: false, stepsSinceBattle: 0, sparkOpeningAmmo: 0, cardStartAmmo: 0, ref hp, hasSupportLoadout: false);
            Assert.That(withRelic.ammo, Is.EqualTo(9), "援護秘宝所持時は weaponDef=9 が開幕装填に入る");

            // 3) 援護秘宝 0 個でも山札に〈装填台〉または〈号令の一矢＋〉があれば hasSupportLoadout = true となり開幕装填が入る
            Assert.That(SupportCore.HasSupportDeckCard(new[] { TerminalIds.Attack, TerminalIds.Block }), Is.False);
            Assert.That(SupportCore.HasSupportDeckCard(new[] { TerminalIds.Attack, TerminalIds.ReloadStand }), Is.True);
            Assert.That(SupportCore.HasSupportDeckCard(new[] { TerminalIds.Upgraded(TerminalIds.CommandArrow) }), Is.True);

            var withCardOnly = SupportCore.InitState(items: SupportItems.None, weaponAtk: 5, weaponDef: 6, weaponPen: 0);
            SupportCore.BattleStartPure(ref withCardOnly, isEliteOrBoss: false, stepsSinceBattle: 0, sparkOpeningAmmo: 0, cardStartAmmo: 0, ref hp, hasSupportLoadout: true);
            Assert.That(withCardOnly.ammo, Is.EqualTo(6), "専用カード所持時は秘宝未所持でも weaponDef が開幕装填に入る");

            // 4) 総攻撃の軍配との順序: weaponDef 開幕装填は軍配の FillAmmoToCap より前に入るため、軍配で余剰矢が暴発しない
            var shieldWarFan = SupportCore.InitState(items: SupportItems.WarFan, weaponAtk: 7, weaponDef: 9, weaponPen: 0);
            var fxWf = SupportCore.BattleStartPure(ref shieldWarFan, isEliteOrBoss: true, stepsSinceBattle: 0, sparkOpeningAmmo: 3, cardStartAmmo: 0, ref hp, hasSupportLoadout: true);
            Assert.That(shieldWarFan.ammo, Is.EqualTo(12));
            Assert.That(fxWf.shotsFired, Is.EqualTo(0), "9 + 3 = 12 の後に軍配 FillAmmoToCap なので余剰矢 0 発");

            // 5) 短剣 weaponPen = 20 による残存 50% 敵防御の完全貫通
            // enemyDefense = 40, penPct = 50% (単眼鏡なし) → 割合無視後の残存防御 20 → weaponPen=20 で effDef = 0 → rawDamage そのまま！
            int noPenDmg = SupportCore.VsDefense(rawDamage: 50, enemyDefense: 40, items: SupportItems.None, penPct: 50, weaponPen: 0);
            int daggerPenDmg = SupportCore.VsDefense(rawDamage: 50, enemyDefense: 40, items: SupportItems.None, penPct: 50, weaponPen: 20);
            Assert.That(noPenDmg, Is.LessThan(50), "weaponPen=0 では残存防御 20 で軽減される");
            Assert.That(daggerPenDmg, Is.EqualTo(50), "weaponPen=20 で残存防御 20 を 0 まで完全貫通");

            // 6) ArrowBase と先陣の狼煙 (Arrow 統一・offset +12)・号令の一矢 (offset +3 / 強化 +5) の武器攻撃力スケーリング
            var sT2 = SupportCore.InitState(items: SupportItems.Beacon, weaponAtk: 4);
            var sT4 = SupportCore.InitState(items: SupportItems.Beacon, weaponAtk: 10);
            Assert.That(SupportCore.ArrowBase(in sT2, SupportCore.BeaconOffset), Is.EqualTo(16));
            Assert.That(SupportCore.ArrowBase(in sT4, SupportCore.BeaconOffset), Is.EqualTo(22));
            Assert.That(SupportCore.ArrowBase(in sT2, SupportCore.OverflowOffset), Is.EqualTo(6));
            Assert.That(SupportCore.ArrowBase(in sT4, SupportCore.CommandArrowUpOffset), Is.EqualTo(15));
        }

        /// <summary>③ 砲弾軸 (分岐B) の完全分離・死に札ゼロ自力発射・純砲撃チェーン・重砲での合わせ鏡不発検証。</summary>
        [Test]
        public void ArtilleryBranchB_CompleteSeparation_ZeroDeadRelics_And_PureCannonChain()
        {
            // 1) 矢の連射ダメージをいくら積んでも (1,000+ ダメージ)、導火の火皿・二連の臼砲が一切発火しないこと！
            var arrowWithB = SupportCore.InitState(
                items: SupportItems.Metronome | SupportItems.TwinMirror | SupportItems.FlashPan | SupportItems.TwinMortar,
                weaponAtk: 10, turn: 1, ammo: 3);
            SupportCore.EnqueueArrows(ref arrowWithB, 30, basePower: 50, penPct: 100, sourceId: SupportCore.SrcSignalTag);
            for (int k = 0; k < 3; k++) SupportCore.QueueMetronomeOnCard(ref arrowWithB);
            var fxArrowOnly = default(SupportCore.StepEffects);
            while (SupportCore.TryPopNextShot(ref arrowWithB, out var shot, ref fxArrowOnly))
            {
                Assert.That(shot.kind, Is.EqualTo(SupportShotKind.Arrow), "矢の射撃・装填消費からは砲弾が 1 発も出ない");
                SupportCore.CompleteShotLanding(ref arrowWithB, in shot, shot.landed, ref fxArrowOnly);
            }
            Assert.That(fxArrowOnly.totalLanded, Is.GreaterThan(1500));
            Assert.That(arrowWithB.flashPanUsedTurn, Is.False, "矢の累計ダメージで火皿は発火しない");

            // 2) 轟きの鉄球 無し・二連の臼砲 単体: 攻撃カード命中で装填 6 消費 → 自力重砲撃 1 発 + 着弾追撃 徹甲弾 2 発 (計 3 発)
            var mortarSolo = SupportCore.InitState(items: SupportItems.TwinMortar, weaponAtk: 6, turn: 1, ammo: 8);
            int hp = DummyHp;
            var fxMortarSolo = default(SupportCore.StepEffects);
            SupportCore.ForecastAttackHitTriggersPure(ref mortarSolo, attackHitsCount: 1, ref hp, ref fxMortarSolo);
            // 自力重砲: 24 + 6*2 + 6*18 = 144, 徹甲弾 2 発: (16 + 6) * 2 = 44 → 合計 188
            Assert.That(mortarSolo.ammo, Is.EqualTo(2), "8 - 6 = 残装填 2");
            Assert.That(mortarSolo.heavyFiredTurn, Is.True);
            Assert.That(mortarSolo.twinMortarSelfFiredTurn, Is.True);
            Assert.That(fxMortarSolo.shotsFired, Is.EqualTo(3), "自力重砲 1 + 徹甲弾 2 = 3 発");
            Assert.That(fxMortarSolo.totalLanded, Is.EqualTo(144 + 22 * 2));

            // 二連の臼砲 + 攻城の巨砲 (鉄球無し・装填 12): 10 消費して巨砲 ×1.75 & 混乱 +4 を起動！
            var mortarSiege = SupportCore.InitState(items: SupportItems.TwinMortar | SupportItems.SiegeCannon, weaponAtk: 6, turn: 1, ammo: 12);
            var fxMortarSiege = default(SupportCore.StepEffects);
            SupportCore.ForecastAttackHitTriggersPure(ref mortarSiege, attackHitsCount: 1, ref hp, ref fxMortarSiege);
            // 自力重砲: (24 + 12 + 10*18) = 216 → ×1.75 = 378, 徹甲弾 2 発: 22 * 2 = 44 → 合計 422, 混乱 +4
            Assert.That(mortarSiege.ammo, Is.EqualTo(2), "12 - 10 = 残装填 2");
            Assert.That(fxMortarSiege.shotsFired, Is.EqualTo(3));
            Assert.That(fxMortarSiege.totalLanded, Is.EqualTo(378 + 44));
            Assert.That(fxMortarSiege.bossGaugeAdd, Is.EqualTo(SupportCore.SiegeHeavyBossGauge));

            // 3) 鉄球・臼砲 無し・導火の火皿 単体: 攻撃カード命中で装填 4 消費 → 焼夷散弾 3 発 + 混乱 +2
            var panSolo = SupportCore.InitState(items: SupportItems.FlashPan, weaponAtk: 5, turn: 1, ammo: 7);
            var fxPanSolo = default(SupportCore.StepEffects);
            SupportCore.ForecastAttackHitTriggersPure(ref panSolo, attackHitsCount: 1, ref hp, ref fxPanSolo);
            // 焼夷散弾 3 発: (6 + 5) * 3 = 33, 混乱 +2
            Assert.That(panSolo.ammo, Is.EqualTo(3), "7 - 4 = 残装填 3");
            Assert.That(panSolo.flashPanUsedTurn, Is.True);
            Assert.That(fxPanSolo.shotsFired, Is.EqualTo(3));
            Assert.That(fxPanSolo.totalLanded, Is.EqualTo(11 * 3));
            Assert.That(fxPanSolo.bossGaugeAdd, Is.EqualTo(SupportCore.FlashPanBossGauge));

            // 4) フル砲撃チェーン (轟きの鉄球 + 二連の臼砲 + 導火の火皿 + 双射の合わせ鏡):
            //    重砲消費では双射の合わせ鏡が一切発火せず、純粋に「重砲(1) → 徹甲2連(2) → 焼夷散弾3連(3) → 徹甲1発(1)」の 7 発チェーンになること！
            var fullCannon = SupportCore.InitState(
                items: SupportItems.IronBall | SupportItems.TwinMortar | SupportItems.FlashPan | SupportItems.TwinMirror,
                weaponAtk: 4, turn: 1, ammo: 6, enemyDefense: 30);
            int consumed = SupportCore.TryEnqueueHeavyCannon(ref fullCannon, out int blk);
            Assert.That(consumed, Is.EqualTo(6));
            Assert.That(blk, Is.EqualTo(SupportCore.IronBallBlock));

            var chainTags = new List<byte>();
            var chainKinds = new List<SupportShotKind>();
            var fxChain = default(SupportCore.StepEffects);
            while (SupportCore.TryPopNextShot(ref fullCannon, out var shot, ref fxChain))
            {
                chainTags.Add(shot.pktTag);
                chainKinds.Add(shot.kind);
                SupportCore.CompleteShotLanding(ref fullCannon, in shot, shot.landed, ref fxChain);
            }

            Assert.That(chainTags, Is.EqualTo(new byte[]
            {
                SupportCore.PktHeavy,
                SupportCore.PktMortar, SupportCore.PktMortar,
                SupportCore.PktPan, SupportCore.PktPan, SupportCore.PktPan,
                SupportCore.PktMortar,
            }), "重砲 → 徹甲2連 → 焼夷散弾3連 → 徹甲1発 の純砲撃チェーン順序");
            Assert.That(chainKinds, Has.None.EqualTo(SupportShotKind.Arrow), "双射の合わせ鏡などの矢は 1 発も混ざらない");
            // ダメージ (防御完全無視): 重砲 (32+8+120=160) + 徹甲2発 (20*2=40) + 散弾3発 (10*3=30) + 徹甲1発 (20) = 250
            Assert.That(fxChain.totalLanded, Is.EqualTo(160 + 40 + 30 + 20));
            Assert.That(fxChain.bossGaugeAdd, Is.EqualTo(SupportCore.FlashPanBossGauge));

            // 5) 攻撃カード命中の優先順: ① 腰だめの矢筒 (消費前の ammo >= 6 を参照して 2 発) → ② 鉄球不在 → ③ 二連の臼砲 自力重砲 (6 消費 + 徹甲 2 発) → ④ 火皿は重砲連鎖側で 3 発
            var hitOrder = SupportCore.InitState(
                items: SupportItems.HipQuiver | SupportItems.TwinMortar | SupportItems.FlashPan,
                weaponAtk: 4, turn: 1, ammo: 6);
            var fxOrder = default(SupportCore.StepEffects);
            SupportCore.ForecastAttackHitTriggersPure(ref hitOrder, attackHitsCount: 1, ref hp, ref fxOrder);
            // 腰だめ 2 発 + 自力重砲 1 発 + 徹甲 2 発 + 火皿連鎖 3 発 + 散弾末徹甲 1 発 = 9 発・残装填 0
            Assert.That(hitOrder.ammo, Is.EqualTo(0));
            Assert.That(fxOrder.shotsFired, Is.EqualTo(9));
        }

        /// <summary>④ 残響の音叉のターン開始時 残響矢 (1〜5 発・Arrow・防御 100% 無視・銀杯進行・矢羽根/矢束非進行) 検証。</summary>
        [Test]
        public void TuningFork_TurnStartEchoArrows_1To5_And_ChaliceSynergy()
        {
            // 閾値・段階発射数: <40 → 0発, 40..59 → 1発, 60..119 → 2発, 120..179 → 3発, 180..239 → 4発, 240+ → 5発
            Assert.That(SupportCore.TuningForkShotsFor(39), Is.EqualTo(0));
            Assert.That(SupportCore.TuningForkShotsFor(40), Is.EqualTo(1));
            Assert.That(SupportCore.TuningForkShotsFor(59), Is.EqualTo(1));
            Assert.That(SupportCore.TuningForkShotsFor(60), Is.EqualTo(2));
            Assert.That(SupportCore.TuningForkShotsFor(119), Is.EqualTo(2));
            Assert.That(SupportCore.TuningForkShotsFor(120), Is.EqualTo(3));
            Assert.That(SupportCore.TuningForkShotsFor(180), Is.EqualTo(4));
            Assert.That(SupportCore.TuningForkShotsFor(240), Is.EqualTo(5));
            Assert.That(SupportCore.TuningForkShotsFor(999), Is.EqualTo(5));

            // T頭実行: 前T 260 ダメージ → 残響矢 5 発 (T4剣 atk=10 → 基礎 16, 防御 100% 無視)
            // 銀杯ゲージ chaliceProgress = 2 から 5 発着弾で 7 に到達 → パケット末で【装填】+1 還流！
            // 同時に追加派生矢なので 風切りの矢羽根 (windProgress) や 予備の矢束 (sheafDmgProgress) は 0 のまま自己増殖しないこと！
            var s = SupportCore.InitState(
                items: SupportItems.TuningFork | SupportItems.Chalice | SupportItems.Fletching | SupportItems.SpareSheaf,
                weaponAtk: 10, enemyDefense: 50, turn: 1, ammo: 0);
            s.turnDamage = 260;
            s.chaliceProgress = 2;

            SupportCore.BeginTurn(ref s, newTurn: 2);
            Assert.That(s.prevTurnDamage, Is.EqualTo(260));
            int queued = SupportCore.EnqueueTuningForkEcho(ref s);
            Assert.That(queued, Is.EqualTo(5));

            var fx = default(SupportCore.StepEffects);
            int popped = 0;
            while (SupportCore.TryPopNextShot(ref s, out var shot, ref fx))
            {
                popped++;
                Assert.That(shot.kind, Is.EqualTo(SupportShotKind.Arrow), "残響の音叉は Arrow として発射");
                Assert.That(shot.pktTag, Is.EqualTo(SupportCore.PktEcho));
                Assert.That(shot.sourceId, Is.EqualTo(SupportCore.SrcTuningFork));
                Assert.That(shot.isSecondary, Is.True);
                Assert.That(shot.isPrimaryOrEcho, Is.False);
                Assert.That(shot.penPct, Is.EqualTo(100));
                Assert.That(shot.basePower, Is.EqualTo(16), "weaponAtk(10) + 6 = 16");
                SupportCore.CompleteShotLanding(ref s, in shot, shot.landed, ref fx);
            }

            Assert.That(popped, Is.EqualTo(5));
            Assert.That(s.windProgress, Is.EqualTo(0), "追加派生矢なので矢羽根ゲージは進まない");
            Assert.That(s.sheafDmgProgress, Is.EqualTo(0), "追加派生矢なので矢束ゲージは進まない");
            Assert.That(s.chaliceProgress, Is.EqualTo(0), "2 + 5 = 7 着弾で銀杯還流が 1 回発動");
            Assert.That(s.ammo, Is.EqualTo(1), "銀杯から【装填】+1 が還流");
        }

        /// <summary>⑤ VFX v9 用の packetId / sourceId 因果メタデータおよび SourceItemOf / ItemIdOfSource 検証。</summary>
        [Test]
        public void PacketId_And_SourceId_CausalMetadata_PerPacketUniqueness()
        {
            // 全発生源 ID (0..28) のマッピング検証
            Assert.That(SupportCore.SourceItemOf(SupportCore.SrcNone), Is.EqualTo(SupportItems.None));
            Assert.That(SupportCore.ItemIdOfSource(SupportCore.SrcNone), Is.EqualTo(""));
            Assert.That(SupportCore.SourceItemOf(SupportCore.SrcBeacon), Is.EqualTo(SupportItems.Beacon));
            Assert.That(SupportCore.ItemIdOfSource(SupportCore.SrcBeacon), Is.EqualTo(ItemIds.SupportBeacon));
            Assert.That(SupportCore.SourceItemOf(SupportCore.SrcWarFan), Is.EqualTo(SupportItems.WarFan));
            Assert.That(SupportCore.ItemIdOfSource(SupportCore.SrcWarFan), Is.EqualTo(ItemIds.SupportWarFan));
            Assert.That(SupportCore.SourceItemOf(SupportCore.SrcReloadStand), Is.EqualTo(SupportItems.None));
            Assert.That(SupportCore.ItemIdOfSource(SupportCore.SrcReloadStand), Is.EqualTo(TerminalIds.ReloadStand));
            Assert.That(SupportCore.ItemIdOfSource(SupportCore.SrcCommandArrow), Is.EqualTo(TerminalIds.CommandArrow));

            // 1) メトロノーム 3 発 → 直後の双射の合わせ鏡 1 発 → 次のメトロノーム 3 発 (5着弾目で風切りの矢羽根 2 発派生) → 直後の合わせ鏡 1 発
            var s = SupportCore.InitState(
                items: SupportItems.Metronome | SupportItems.TwinMirror | SupportItems.Fletching,
                weaponAtk: 4, turn: 1, ammo: 2);

            SupportCore.QueueMetronomeOnCard(ref s);
            SupportCore.QueueMetronomeOnCard(ref s);

            var shots = new List<SupportCore.Shot>();
            var fx = default(SupportCore.StepEffects);
            while (SupportCore.TryPopNextShot(ref s, out var shot, ref fx))
            {
                shots.Add(shot);
                SupportCore.CompleteShotLanding(ref s, in shot, shot.landed, ref fx);
            }

            // 発射順:
            // Packet 1: メトロノーム 3 発 (index 0, 1, 2) → packetId = 1, sourceId = SrcMetronome
            // Packet 2: 合わせ鏡 1 発 (index 3)           → packetId = 2, sourceId = SrcTwinMirror
            // Packet 3: メトロノーム 3 発 (index 4, 5, 6) → packetId = 3, sourceId = SrcMetronome (5着弾目=index 4 で風矢パケットが末尾予約)
            // Packet 4: 合わせ鏡 1 発 (index 7)           → packetId = 4, sourceId = SrcTwinMirror
            // Packet 5: 風切りの矢羽根 2 発 (index 8, 9)  → packetId = 5, sourceId = SrcFletching
            Assert.That(shots.Count, Is.EqualTo(10));

            Assert.That(shots[0].packetId, Is.EqualTo(1));
            Assert.That(shots[1].packetId, Is.EqualTo(1));
            Assert.That(shots[2].packetId, Is.EqualTo(1));
            Assert.That(shots[0].sourceId, Is.EqualTo(SupportCore.SrcMetronome));
            Assert.That(shots[2].sourceId, Is.EqualTo(SupportCore.SrcMetronome));

            Assert.That(shots[3].packetId, Is.EqualTo(2));
            Assert.That(shots[3].sourceId, Is.EqualTo(SupportCore.SrcTwinMirror));

            Assert.That(shots[4].packetId, Is.EqualTo(3));
            Assert.That(shots[5].packetId, Is.EqualTo(3));
            Assert.That(shots[6].packetId, Is.EqualTo(3));
            Assert.That(shots[4].sourceId, Is.EqualTo(SupportCore.SrcMetronome));

            Assert.That(shots[7].packetId, Is.EqualTo(4));
            Assert.That(shots[7].sourceId, Is.EqualTo(SupportCore.SrcTwinMirror));

            Assert.That(shots[8].packetId, Is.EqualTo(5));
            Assert.That(shots[9].packetId, Is.EqualTo(5));
            Assert.That(shots[8].sourceId, Is.EqualTo(SupportCore.SrcFletching));
            Assert.That(shots[8].piercedShield, Is.True);
            Assert.That(shots[0].piercedShield, Is.False);

            // 2) 砲撃チェーンの packetId / sourceId: 鉄球(pkt 1) → 臼砲2連(pkt 2) → 火皿3連(pkt 3) → 臼砲1発(pkt 4)
            var sc = SupportCore.InitState(
                items: SupportItems.IronBall | SupportItems.TwinMortar | SupportItems.FlashPan,
                weaponAtk: 6, turn: 1, ammo: 5);
            SupportCore.TryEnqueueHeavyCannon(ref sc, out _);
            var cShots = new List<SupportCore.Shot>();
            var cFx = default(SupportCore.StepEffects);
            while (SupportCore.TryPopNextShot(ref sc, out var cShot, ref cFx))
            {
                cShots.Add(cShot);
                SupportCore.CompleteShotLanding(ref sc, in cShot, cShot.landed, ref cFx);
            }
            Assert.That(cShots.Count, Is.EqualTo(7));
            Assert.That(cShots[0].packetId, Is.EqualTo(1));
            Assert.That(cShots[0].sourceId, Is.EqualTo(SupportCore.SrcIronBall));
            Assert.That(cShots[1].packetId, Is.EqualTo(2));
            Assert.That(cShots[2].packetId, Is.EqualTo(2));
            Assert.That(cShots[1].sourceId, Is.EqualTo(SupportCore.SrcTwinMortar));
            Assert.That(cShots[3].packetId, Is.EqualTo(3));
            Assert.That(cShots[4].packetId, Is.EqualTo(3));
            Assert.That(cShots[5].packetId, Is.EqualTo(3));
            Assert.That(cShots[3].sourceId, Is.EqualTo(SupportCore.SrcFlashPan));
            Assert.That(cShots[6].packetId, Is.EqualTo(4));
            Assert.That(cShots[6].sourceId, Is.EqualTo(SupportCore.SrcTwinMortar));
        }

        [Test]
        public void SiegeCannon_PlanC_SingleAdditivePool_And_RebootDoublerBlock()
        {
            // 案C: 上限 24・元の獲得量 rawAmount >= 2 のときだけ +2 (+1 獲得は不変)
            var giant = SupportCore.InitState(items: SupportItems.SiegeCannon, turn: 1, ammo: 0);
            Assert.That(SupportCore.AmmoCap(giant.items), Is.EqualTo(24));
            Assert.That(SupportCore.EnqueueGainAmmo(ref giant, 1, fromOtherRelic: false), Is.EqualTo(1));
            Assert.That(SupportCore.EnqueueGainAmmo(ref giant, 2, fromOtherRelic: true), Is.EqualTo(4));
            Assert.That(SupportCore.EnqueueGainAmmo(ref giant, 3, fromOtherRelic: true), Is.EqualTo(5));
            Assert.That(giant.ammo, Is.EqualTo(10));

            // 余剰射撃: 1 ターン最大 4 発クランプ
            var ovf = SupportCore.InitState(items: SupportItems.None, weaponAtk: 4, turn: 1, ammo: 11);
            SupportCore.EnqueueGainAmmo(ref ovf, 10, fromOtherRelic: false);
            var fxOvf = SupportCore.DrainPureUnbounded(ref ovf);
            Assert.That(ovf.ammo, Is.EqualTo(12));
            Assert.That(fxOvf.shotsFired, Is.EqualTo(4));
            Assert.That(fxOvf.totalLanded, Is.EqualTo(6 * 4), "T2剣(4)+2 = 基礎6 × 4発");

            // 単一%加算プール & 重砲乗算 (T2剣 weaponAtk=4 で base = 32 + 8 + 12*20 = 280)
            var sPool = new SupportCore.State
            {
                items = SupportItems.Bugle | SupportItems.Monocle | SupportItems.Chalice | SupportItems.WarFan | SupportItems.SiegeCannon | SupportItems.IronBall,
                turn = 1,
                ammo = 12,
                enemyDefense = 40,
                weaponAtk = 4,
                sparkFlat = 1,
                gatePct = 40,
                landedBattle = 15,         // 単眼鏡 +12%
                weightedLandedBattle = 24, // 角笛 +6 (重砲 +12), 軍配 +16%
                landedTurn = 9,            // 銀杯 +15%
                aimPct = 70,               // 照準 +70%
            };
            SupportCore.TryEnqueueHeavyCannon(ref sPool, out _);
            var fxPool = SupportCore.DrainPureUnbounded(ref sPool);
            Assert.That(fxPool.shotsFired, Is.EqualTo(1));
            Assert.That(fxPool.totalLanded, Is.EqualTo(1296));

            // 【再起動】と〈残響〉(Doubler) からの援護誘発・倍化遮断
            var items = SupportItems.Metronome | SupportItems.HammerBuckle;
            var board = new List<string> { TerminalIds.Doubler, TerminalIds.ReloadStand, TerminalIds.CommandArrow };
            var st = new TerminalBattleState { supportItems = items, chargeItems = ChargeItems.Fork };
            st.BeginTurn();
            var env = new TerminalEnv
            {
                charge = 25, chargeRelics = 2, chargeCap = 30, hp = 50, maxHp = 50, enemyAttack = 10, enemyHp = 500, enemyMaxHp = 500,
                support = SupportCore.InitState(items: items, weaponAtk: 4, turn: 1, ammo: 0),
            };
            var oNoReb = TerminalCards.Resolve(board, new[] { 0, 1, 2 }, new[] { 5, 6, 4 }, env, st.Clone());
            var oWithReb = TerminalCards.Resolve(board, new[] { 0, 1, 2 }, new[] { 5, 6, 4 }, env, st.Clone(), reboot: 1);
            Assert.That(oNoReb.supportDoubler, Is.True);
            Assert.That(oWithReb.rebooted.Count, Is.EqualTo(1));
            Assert.That(oNoReb.supportWiredShots, Is.EqualTo(17));
            Assert.That(oWithReb.supportWiredShots, Is.EqualTo(17), "再起動で援護発射数は増えない");
            Assert.That(oWithReb.supportAmmoAfter, Is.EqualTo(0), "再起動で装填は増えない");
        }
    }
}
#endif
