#if UNITY_EDITOR || SUPPORT_CORE_TEST_RUNNER
using System;
using System.Collections.Generic;
using CombatSystem;
using GameLoop;
using ItemSystem.PassiveSkills;
using NUnit.Framework;

namespace AutoTest.EditorTests
{
    /// <summary>援護の軸 (呼称「号令」・多段リレー再設計 HTML 正本完全準拠・攻城の巨砲 案C・干渉防止) の単体テスト。</summary>
    [TestFixture]
    public sealed class SupportCoreTests
    {
        private const int VescaP1Hp = 5481;
        private const int VescaP1Def = 14;
        private const int DummyHp = 99999;

        [TearDown]
        public void Cleanup()
        {
            CardRules.SupportStartAmmo = 0;
            CardRules.SupportFireBlock = 0;
        }

        /// <summary>support-relay-model-cases.html の開始装填式とカード 3 枚＋配線条件シーケンスを SupportCore で 1 発ずつ実行するヘルパ。</summary>
        private static (int shots, int dmg, int endAmmo, int endHp, int reignitions) RunHtmlPresetOnCore(
            SupportItems items, int targetHp, int targetDef, int cards, bool reloadPlus, bool cmdArrow, int bossDownMul)
        {
            int ammo = 2;
            if (SupportCore.Has(items, SupportItems.Beacon)) ammo += 2;
            if (SupportCore.Has(items, SupportItems.Bugle)) ammo += 3;
            if (SupportCore.Has(items, SupportItems.WarFan)) ammo = 12;
            ammo = Math.Min(12, ammo);
            if (SupportCore.Has(items, SupportItems.BottomlessQuiver)) ammo = Math.Min(12, ammo + 1);

            var s = new SupportCore.State
            {
                items = items,
                turn = 1,
                ammo = ammo,
                enemyDefense = targetDef,
            };

            int hp = targetHp;
            var totalFx = default(SupportCore.StepEffects);

            void DrainWithDown()
            {
                while (hp > 0 && SupportCore.TryPopNextShot(ref s, out var shot, ref totalFx))
                {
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

            for (int ci = 0; ci < cards; ci++)
            {
                if (hp <= 0 || s.turnShotsFired >= SupportCore.HardShotFusePerTurn) break;
                SupportCore.EnqueueGainAmmo(ref s, 1, fromOtherRelic: false);
                DrainWithDown();

                if (ci == 0 && reloadPlus && hp > 0)
                {
                    SupportCore.EnqueueGainAmmo(ref s, 4, fromOtherRelic: false);
                    DrainWithDown();
                }
                if (ci == 1 && cmdArrow && s.ammo > 0 && hp > 0)
                {
                    int sp = Math.Min(SupportCore.CommandArrowMaxSpend, s.ammo);
                    s.ammo -= sp;
                    SupportCore.EnqueueSpendArrows(ref s, sp * SupportCore.CommandArrowShotsPerAmmo, SupportCore.CommandArrowBase, SupportCore.CommandArrowPenPct);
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
                SupportCore.EnqueueArrows(ref s, SupportCore.SignalTagShots, SupportCore.SignalTagBase, SupportCore.SignalTagPenPct);
                DrainWithDown();
                if (hp > 0)
                {
                    SupportCore.EnqueueGainAmmo(ref s, SupportCore.SignalTagAmmo, fromOtherRelic: true);
                    DrainWithDown();
                }
            }
            if (SupportCore.Has(items, SupportItems.Bandolier) && hp > 0 && s.turnShotsFired < SupportCore.HardShotFusePerTurn)
            {
                SupportCore.EnqueueArrows(ref s, 1, SupportCore.BandolierBase, SupportCore.BandolierPenPct);
                DrainWithDown();
                if (hp > 0)
                {
                    SupportCore.EnqueueGainAmmo(ref s, SupportCore.BandolierAmmo, fromOtherRelic: true);
                    DrainWithDown();
                }
            }
            if (SupportCore.Has(items, SupportItems.HammerBuckle) && cards >= 3 && hp > 0 && s.turnShotsFired < SupportCore.HardShotFusePerTurn)
            {
                SupportCore.EnqueueArrows(ref s, SupportCore.HammerBuckleShots, SupportCore.HammerBuckleBase, SupportCore.HammerBucklePenPct);
                DrainWithDown();
            }
            if (SupportCore.Has(items, SupportItems.PowderPouch) && hp > 0 && s.turnShotsFired < SupportCore.HardShotFusePerTurn)
            {
                SupportCore.EnqueueArrows(ref s, 1, SupportCore.PouchBase, SupportCore.PouchPenPct);
                DrainWithDown();
                if (hp > 0)
                {
                    SupportCore.EnqueueGainAmmo(ref s, SupportCore.PouchAmmo, fromOtherRelic: true);
                    DrainWithDown();
                }
            }

            return (totalFx.shotsFired, totalFx.totalLanded, s.ammo, hp, s.reignitionsTurn);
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

        [Test]
        public void HtmlModelCases_1_To_5_ExactShotAndDamageParity()
        {
            // Case 1: 木札B + 弾帯B + メトロG → 12 発 / 85 dmg / 残装填 5 / 残HP 5396
            var c1Items = SupportItems.SignalTag | SupportItems.Bandolier | SupportItems.Metronome;
            var c1 = RunHtmlPresetOnCore(c1Items, VescaP1Hp, VescaP1Def, cards: 3, reloadPlus: false, cmdArrow: false, bossDownMul: 1);
            Assert.That(c1.shots, Is.EqualTo(12), "Case 1 shots");
            Assert.That(c1.dmg, Is.EqualTo(85), "Case 1 damage");
            Assert.That(c1.endAmmo, Is.EqualTo(5), "Case 1 endAmmo");
            Assert.That(c1.endHp, Is.EqualTo(5396), "Case 1 endHp");

            // Case 2: Case 1 + 合わせ鏡G + 銀杯L + 無尽L → 33 発 / 256 dmg / 残装填 1 / 再点火 3 周
            var c2Items = c1Items | SupportItems.TwinMirror | SupportItems.Chalice | SupportItems.BottomlessQuiver;
            var c2 = RunHtmlPresetOnCore(c2Items, VescaP1Hp, VescaP1Def, cards: 3, reloadPlus: false, cmdArrow: false, bossDownMul: 1);
            Assert.That(c2.shots, Is.EqualTo(33), "Case 2 shots");
            Assert.That(c2.dmg, Is.EqualTo(256), "Case 2 damage");
            Assert.That(c2.endAmmo, Is.EqualTo(1), "Case 2 endAmmo");
            Assert.That(c2.endHp, Is.EqualTo(5225), "Case 2 endHp");
            Assert.That(c2.reignitions, Is.EqualTo(3), "Case 2 reignitions");

            // Case 3: Case 2 + 角笛S + 矢羽根G → 59 発 / 1029 dmg / 残装填 2 / 再点火 5 周
            var c3Items = c2Items | SupportItems.Bugle | SupportItems.Fletching;
            var c3 = RunHtmlPresetOnCore(c3Items, VescaP1Hp, VescaP1Def, cards: 3, reloadPlus: false, cmdArrow: false, bossDownMul: 1);
            Assert.That(c3.shots, Is.EqualTo(59), "Case 3 shots");
            Assert.That(c3.dmg, Is.EqualTo(1029), "Case 3 damage");
            Assert.That(c3.endAmmo, Is.EqualTo(2), "Case 3 endAmmo");
            Assert.That(c3.endHp, Is.EqualTo(4452), "Case 3 endHp");
            Assert.That(c3.reignitions, Is.EqualTo(5), "Case 3 reignitions");

            // Case 4: Case 3 + 単眼鏡S + 火皿G → 96 発 / 2705 dmg / 残装填 1 / 再点火 7 周
            var c4Items = c3Items | SupportItems.Monocle | SupportItems.FlashPan;
            var c4 = RunHtmlPresetOnCore(c4Items, VescaP1Hp, VescaP1Def, cards: 3, reloadPlus: false, cmdArrow: false, bossDownMul: 1);
            Assert.That(c4.shots, Is.EqualTo(96), "Case 4 shots");
            Assert.That(c4.dmg, Is.EqualTo(2705), "Case 4 damage");
            Assert.That(c4.endAmmo, Is.EqualTo(1), "Case 4 endAmmo");
            Assert.That(c4.endHp, Is.EqualTo(2776), "Case 4 endHp");
            Assert.That(c4.reignitions, Is.EqualTo(7), "Case 4 reignitions");

            // Case 4+ (ボスダウン ×2.0・対ヴェスカ HP 5481): 94 発目で撃破 (5506 dmg・残HP 0)
            var c4DownVesca = RunHtmlPresetOnCore(c4Items, VescaP1Hp, VescaP1Def, cards: 3, reloadPlus: false, cmdArrow: false, bossDownMul: 2);
            Assert.That(c4DownVesca.shots, Is.EqualTo(94), "Case 4+ Vesca kill shots");
            Assert.That(c4DownVesca.dmg, Is.EqualTo(5506), "Case 4+ Vesca kill damage");
            Assert.That(c4DownVesca.endAmmo, Is.EqualTo(1), "Case 4+ Vesca endAmmo");
            Assert.That(c4DownVesca.endHp, Is.EqualTo(0), "Case 4+ Vesca HP 0");

            // Case 4+ (ボスダウン ×2.0・無限サンドバッグ HP 99999): 150 発ハードヒューズ完走 (9716 dmg)
            var c4DownDummy = RunHtmlPresetOnCore(c4Items, DummyHp, VescaP1Def, cards: 3, reloadPlus: false, cmdArrow: false, bossDownMul: 2);
            Assert.That(c4DownDummy.shots, Is.EqualTo(150), "Case 4+ Dummy 150-shot fuse");
            Assert.That(c4DownDummy.dmg, Is.EqualTo(9716), "Case 4+ Dummy damage");
            Assert.That(c4DownDummy.endAmmo, Is.EqualTo(0), "Case 4+ Dummy endAmmo");

            // Case 5 (16 品フル積み + 装填台＋ + 号令の一矢・ダウン無し・対ヴェスカ HP 5481): 145 発目で撃破 (5484 dmg)
            var c5Items = SupportItems.Beacon | SupportItems.SignalTag | SupportItems.Bandolier | SupportItems.HammerBuckle | SupportItems.PowderPouch
                        | SupportItems.Bugle | SupportItems.Monocle | SupportItems.SpareSheaf
                        | SupportItems.Metronome | SupportItems.TwinMirror | SupportItems.Fletching | SupportItems.FlashPan
                        | SupportItems.Chalice | SupportItems.BottomlessQuiver | SupportItems.TwinMortar | SupportItems.WarFan;
            var c5 = RunHtmlPresetOnCore(c5Items, VescaP1Hp, VescaP1Def, cards: 3, reloadPlus: true, cmdArrow: true, bossDownMul: 1);
            Assert.That(c5.shots, Is.EqualTo(145), "Case 5 Vesca kill shots");
            Assert.That(c5.dmg, Is.EqualTo(5484), "Case 5 Vesca kill damage");
            Assert.That(c5.endAmmo, Is.EqualTo(1), "Case 5 endAmmo");
            Assert.That(c5.endHp, Is.EqualTo(0), "Case 5 Vesca HP 0");

            // TerminalCards.Resolve (配線パイプライン本番経路) でも Case 4 (96 発 / 2705 dmg) と Case 5 (145 発 / 5484 dmg) が 1 発単位で一致すること
            var boardC4 = new List<string> { TerminalIds.Block, TerminalIds.Attack, TerminalIds.Attack };
            var stC4 = new TerminalBattleState { supportItems = c4Items }; stC4.BeginTurn();
            var envC4 = new TerminalEnv
            {
                chargeCap = 30, hp = 80, maxHp = 80, enemyAttack = 10, enemyHp = VescaP1Hp, enemyMaxHp = VescaP1Hp,
                support = new SupportCore.State { items = c4Items, turn = 1, ammo = 6, enemyDefense = VescaP1Def },
            };
            var oC4 = TerminalCards.Resolve(boardC4, new[] { 0, 1, 2 }, new[] { 4, 4, 4 }, envC4, stC4);
            Assert.That(oC4.supportWiredShots, Is.EqualTo(96));
            Assert.That(oC4.supportWiredDmg, Is.EqualTo(2705));
            Assert.That(oC4.supportAmmoAfter, Is.EqualTo(1));

            var boardC5 = new List<string> { TerminalIds.Upgraded(TerminalIds.ReloadStand), TerminalIds.CommandArrow, TerminalIds.Attack };
            var stC5 = new TerminalBattleState { supportItems = c5Items }; stC5.BeginTurn();
            var envC5 = new TerminalEnv
            {
                chargeCap = 30, hp = 80, maxHp = 80, enemyAttack = 10, enemyHp = VescaP1Hp, enemyMaxHp = VescaP1Hp,
                diceRerolled = true,
                support = new SupportCore.State { items = c5Items, turn = 1, ammo = 12, enemyDefense = VescaP1Def },
            };
            var oC5 = TerminalCards.Resolve(boardC5, new[] { 0, 1, 2 }, new[] { 5, 4, 4 }, envC5, stC5);
            Assert.That(oC5.supportWiredShots, Is.EqualTo(145));
            Assert.That(oC5.supportWiredDmg, Is.EqualTo(5484));
            Assert.That(oC5.supportAmmoAfter, Is.EqualTo(1));
        }

        [Test]
        public void SiegeCannon_PlanC_And_OverflowMax4PerTurn()
        {
            // 案C: 上限 24・元の獲得量 rawAmount >= 2 のときだけ +2 (+1 獲得は不変)
            var giant = new SupportCore.State { items = SupportItems.SiegeCannon, turn = 1, ammo = 0 };
            Assert.That(SupportCore.AmmoCap(giant.items), Is.EqualTo(24));
            Assert.That(SupportCore.EnqueueGainAmmo(ref giant, 1, fromOtherRelic: false), Is.EqualTo(1), "基本 +1 は不変");
            Assert.That(SupportCore.EnqueueGainAmmo(ref giant, 1, fromOtherRelic: true), Is.EqualTo(1), "木札・銀杯 +1 は不変");
            Assert.That(SupportCore.EnqueueGainAmmo(ref giant, 2, fromOtherRelic: true), Is.EqualTo(4), "弾帯・革袋 +2 → +4");
            Assert.That(SupportCore.EnqueueGainAmmo(ref giant, 3, fromOtherRelic: true), Is.EqualTo(5), "歯車・角笛 +3 → +5");
            Assert.That(giant.ammo, Is.EqualTo(11));

            // 攻城の巨砲 + 火薬の革袋: 革袋より先に rawAmount >= 2 を判定するため、rawAmount = 1 は巨砲不発で 1 + 1(革袋) = 2 になる (4 にならない)
            var giantPouch = new SupportCore.State { items = SupportItems.SiegeCannon | SupportItems.PowderPouch, turn = 1, ammo = 0 };
            Assert.That(SupportCore.EnqueueGainAmmo(ref giantPouch, 1, fromOtherRelic: false), Is.EqualTo(2));
            Assert.That(giantPouch.ammo, Is.EqualTo(2));

            // 革袋の初回 +1 は他の秘宝からの装填 (fromOtherRelic == true) には消費されず乗らない
            var pouch = new SupportCore.State { items = SupportItems.PowderPouch, turn = 1, ammo = 0 };
            Assert.That(SupportCore.EnqueueGainAmmo(ref pouch, 1, fromOtherRelic: true), Is.EqualTo(1));
            Assert.That(pouch.pouchFirstUsedTurn, Is.False);
            Assert.That(SupportCore.EnqueueGainAmmo(ref pouch, 1, fromOtherRelic: false), Is.EqualTo(2));
            Assert.That(pouch.pouchFirstUsedTurn, Is.True);

            // 余剰射撃: 1 ターン最大 4 発まで (超過分は上限クランプ消滅・次ターンにリセット)
            var ovf = new SupportCore.State { items = SupportItems.None, turn = 1, ammo = 11 };
            SupportCore.EnqueueGainAmmo(ref ovf, 10, fromOtherRelic: false); // 11 + 10 = 21 → 超過 9 だが余剰矢は 4 発まで
            var fx1 = SupportCore.DrainPureUnbounded(ref ovf);
            Assert.That(ovf.ammo, Is.EqualTo(12));
            Assert.That(fx1.shotsFired, Is.EqualTo(4));
            Assert.That(ovf.overflowUsedTurn, Is.EqualTo(4));

            SupportCore.EnqueueGainAmmo(ref ovf, 5, fromOtherRelic: false); // 同ターンのさらなる超過は 0 発
            var fx2 = SupportCore.DrainPureUnbounded(ref ovf);
            Assert.That(fx2.shotsFired, Is.EqualTo(0));

            SupportCore.BeginTurn(ref ovf, 2);
            SupportCore.EnqueueGainAmmo(ref ovf, 3, fromOtherRelic: false); // 次ターンは再び 4 発まで発射可能
            var fx3 = SupportCore.DrainPureUnbounded(ref ovf);
            Assert.That(fx3.shotsFired, Is.EqualTo(3));
        }

        [Test]
        public void SingleAdditivePctPool_DefensePen_And_HeavyMultipliers()
        {
            var s = new SupportCore.State
            {
                items = SupportItems.Bugle | SupportItems.Monocle | SupportItems.Chalice | SupportItems.WarFan | SupportItems.SiegeCannon | SupportItems.IronBall,
                turn = 1,
                ammo = 12,
                enemyDefense = 40,
                sparkFlat = 1,
                gatePct = 40,
                landedBattle = 15,         // 単眼鏡: (15+1)/5 = 3 → +12%
                weightedLandedBattle = 24, // 角笛: (24+1)/4 = 6 → +6 (重砲は ×2 = +12), 軍配: (24+1)/12 = 2 → +16%
                landedTurn = 9,            // 銀杯: ((9+1)*3)/2 = +15%
                aimPct = 70,               // 照準の歯車: +70%
            };

            // 単眼鏡所持で基本 50% 無視は 75% 無視 (完全無視ではない)
            Assert.That(SupportCore.EffectivePenPct(s.items, 50), Is.EqualTo(75));
            Assert.That(SupportCore.VsDefense(100, 40, s.items, 50), Is.LessThan(100));
            Assert.That(SupportCore.VsDefense(100, 40, s.items, 50), Is.GreaterThan(SupportCore.VsDefense(100, 40, SupportItems.None, 50)));

            // 重砲撃 (装填 12 全消費): base = 40 + 12*20 = 280, flat = 6*2 + 1 = 13 → 293
            // 単一加算プール dmgPct = 単眼鏡12 + 銀杯15 + 軍配16 + 門40 + 照準70 = +153% → 293 * 253 / 100 = 741
            // 攻城の巨砲 (消費12 >= 10) ×1.75 → 741 * 175 / 100 = 1296
            int consumed = SupportCore.TryEnqueueHeavyCannon(ref s, out int blk);
            Assert.That(consumed, Is.EqualTo(12));
            Assert.That(blk, Is.EqualTo(SupportCore.IronBallBlock));
            var fx = SupportCore.DrainPureUnbounded(ref s);
            Assert.That(fx.shotsFired, Is.EqualTo(1));
            Assert.That(fx.totalLanded, Is.EqualTo(1296));
            Assert.That(s.aimPct, Is.EqualTo(0), "重砲発射で照準バフを消費");
            Assert.That(fx.bossGaugeAdd, Is.EqualTo(SupportCore.SiegeHeavyBossGauge));
            // 重砲の着弾換算 = 12 * 2 = 24 → weightedLandedBattle = 48 → 軍配 +32% (差分 +16%)
            Assert.That(s.weightedLandedBattle, Is.EqualTo(48));
            Assert.That(fx.marshalPctDelta, Is.EqualTo(16));
        }

        [Test]
        public void OneWayRelayPipeline_And_WindShieldPierceOnly()
        {
            // 重砲撃 (装填 4 → base 120) + 合わせ鏡 + 矢束 + 火皿 + 臼砲:
            // 1) 重砲撃は Spend 扱いなので合わせ鏡の鏡矢 1 発 (基礎 7) が追撃予約される
            // 2) 重砲撃 120 dmg で 矢束 (90 dmg 毎 → 1 発・基礎 9) と 臼砲 (重砲着弾保証 → 1 発・基礎 22) が末尾追加される
            // 3) 鏡矢 7 dmg で累計 127 dmg (<185 なので火皿はまだ不発)、追加派生弾 (矢束 9 + 臼砲 22) は中継ゲージを一切進めない
            var s = new SupportCore.State
            {
                items = SupportItems.TwinMirror | SupportItems.SpareSheaf | SupportItems.FlashPan | SupportItems.TwinMortar | SupportItems.IronBall,
                turn = 1,
                ammo = 4,
            };
            SupportCore.TryEnqueueHeavyCannon(ref s, out _);
            var fx = SupportCore.DrainPureUnbounded(ref s);
            Assert.That(fx.shotsFired, Is.EqualTo(4), "重砲1 + 鏡矢1 + 矢束1 + 臼砲1 = 4発");
            Assert.That(fx.totalLanded, Is.EqualTo(120 + 7 + 9 + 22));
            Assert.That(s.sheafDmgProgress, Is.EqualTo(37), "120 + 7 - 90 = 37 (派生弾の 9 と 22 は加算されない)");
            Assert.That(s.panDmgProgress, Is.EqualTo(127), "120 + 7 = 127 (派生弾は加算されない)");
            Assert.That(s.mortarDmgProgress, Is.EqualTo(127));

            // 風切りの矢羽根: 基本射撃 6 発で風矢 2 発が派生し、風矢 (PktWind) のみ piercedShield == true になること
            var sf = new SupportCore.State { items = SupportItems.Fletching, turn = 1 };
            SupportCore.EnqueueArrows(ref sf, 7, 10, 100);
            var fxf = default(SupportCore.StepEffects);
            int windPiercedCount = 0, primaryPiercedCount = 0, popped = 0;
            while (SupportCore.TryPopNextShot(ref sf, out var shot, ref fxf))
            {
                popped++;
                if (shot.pktTag == SupportCore.PktWind)
                {
                    if (shot.piercedShield) windPiercedCount++;
                }
                else if (shot.piercedShield)
                {
                    primaryPiercedCount++;
                }
                SupportCore.CompleteShotLanding(ref sf, in shot, shot.landed, ref fxf);
            }
            Assert.That(popped, Is.EqualTo(9), "基本7発 + 風矢2発 = 9発");
            Assert.That(windPiercedCount, Is.EqualTo(2), "風矢2発のみ敵シールド貫通");
            Assert.That(primaryPiercedCount, Is.EqualTo(0), "基本矢はシールド貫通しない");
            Assert.That(sf.windProgress, Is.EqualTo(1), "風矢2発は windProgress を進めないため 7 - 6 = 1");
            Assert.That(fxf.extraDrawNext, Is.EqualTo(1));
        }

        [Test]
        public void Reboot_And_Doubler_AreBlockedFromSupport()
        {
            // 〈残響〉(Doubler) + 〈装填台〉 + 〈号令の一矢〉 + 【再起動】(reboot: 1 = 装填台を再起動)
            // - 残響でも装填台・号令の一矢の援護効果は 1 回固定 (倍化しない)
            // - 再起動では基本 +1 装填・装填台・メトロノーム・撃鉄の尾錠の枚数カウントのいずれも発火しない
            var items = SupportItems.Metronome | SupportItems.HammerBuckle;
            var board = new List<string> { TerminalIds.Doubler, TerminalIds.ReloadStand, TerminalIds.CommandArrow };
            var st = new TerminalBattleState { supportItems = items, chargeItems = ChargeItems.Fork };
            st.BeginTurn();
            var env = new TerminalEnv
            {
                charge = 25, chargeRelics = 2, chargeCap = 30, hp = 50, maxHp = 50, enemyAttack = 10, enemyHp = 500, enemyMaxHp = 500,
                support = new SupportCore.State { items = items, turn = 1, ammo = 0 },
            };

            // カード 1 (残響): 基本+1 → メトロ1消費(3発, 装填0)
            // カード 2 (装填台・出目6): 基本+1 + 装填台+3 = 装填4 (残響で+6にならない) → メトロ1消費(3発, 装填3)
            // カード 3 (号令の一矢・出目4): 基本+1 = 装填4 → 号令で3消費(6発, 装填1) → メトロ1消費(3発, 装填0)
            // 通常発動 3 枚なので 撃鉄の尾錠 (2発) が 1 回発火 → 計 3 + 3 + 6 + 3 + 2 = 17 発・残装填 0
            // 【再起動】で装填台 (slot 1) を再起動しても、ブロックだけが増え、装填も射撃も 1 ミリも増えないこと！
            var oNoReb = TerminalCards.Resolve(board, new[] { 0, 1, 2 }, new[] { 5, 6, 4 }, env, st.Clone());
            var oWithReb = TerminalCards.Resolve(board, new[] { 0, 1, 2 }, new[] { 5, 6, 4 }, env, st.Clone(), reboot: 1);

            Assert.That(oNoReb.supportDoubler, Is.True, "残響(Doubler)自体は成立している");
            Assert.That(oWithReb.rebooted.Count, Is.EqualTo(1), "再起動自体は成立している");
            Assert.That(oWithReb.blockAdd, Is.GreaterThan(oNoReb.blockAdd), "再起動分の通常ブロックは増える");
            Assert.That(oNoReb.supportWiredShots, Is.EqualTo(17));
            Assert.That(oWithReb.supportWiredShots, Is.EqualTo(17), "再起動で援護発射数は増えない");
            Assert.That(oWithReb.supportAmmoAfter, Is.EqualTo(0), "再起動で装填は増えない");

            // 通常発動 2 枚 + 再起動 1 枚では〈撃鉄の尾錠〉(3 枚条件) が発火しないことも確認
            var board2 = new List<string> { TerminalIds.ReloadStand, TerminalIds.Block };
            var st2 = new TerminalBattleState { supportItems = SupportItems.HammerBuckle, chargeItems = ChargeItems.Fork };
            st2.BeginTurn();
            var env2 = new TerminalEnv
            {
                charge = 25, chargeRelics = 2, chargeCap = 30, hp = 50, maxHp = 50, enemyAttack = 10, enemyHp = 500, enemyMaxHp = 500,
                support = new SupportCore.State { items = SupportItems.HammerBuckle, turn = 1, ammo = 0 },
            };
            var o2 = TerminalCards.Resolve(board2, new[] { 0, 1 }, new[] { 4, 4 }, env2, st2, reboot: 0);
            Assert.That(o2.rebooted.Count, Is.EqualTo(1));
            Assert.That(o2.supportWiredShots, Is.EqualTo(0), "通常2枚+再起動1枚では尾錠(3枚)不発");
            Assert.That(o2.supportAmmoAfter, Is.EqualTo(4), "通常2枚(+2) + 装填台1回(+2) = 4 (再起動分は0)");
        }

        [Test]
        public void BattleStartOrder_WarFanFillsLast_And_TurnStartOrder()
        {
            // 総攻撃の軍配は他の開幕効果 (狼煙+2, 角笛+3, 種火+3) の一番最後に上限充填するため、開幕装填が全て余剰矢に化けないこと
            var s = new SupportCore.State
            {
                items = SupportItems.Beacon | SupportItems.Bugle | SupportItems.WarFan,
            };
            int hp = 1000;
            var fx0 = SupportCore.BattleStartPure(ref s, isEliteOrBoss: true, stepsSinceBattle: 0, sparkOpeningAmmo: 3, cardStartAmmo: 0, ref hp);
            Assert.That(fx0.shotsFired, Is.EqualTo(1), "狼煙の先制弾 1 発のみ (余剰矢は 0 発)");
            Assert.That(s.ammo, Is.EqualTo(12), "最後に軍配で上限 12 まで充填");

            // ターン開始: 無尽の矢筒の毎T +1 は fromOtherRelic: false のため、装填 3 以上でも自己再点火しないこと
            s.items |= SupportItems.BottomlessQuiver | SupportItems.TuningFork;
            s.ammo = 5;
            s.turn = 1;
            s.turnDamage = 200; // 次T 音叉 = 200 * 25% = 50 固定ダメージ
            var fxT2 = SupportCore.TurnStartPure(ref s, newTurn: 2, gateTurnAmmo: 2, ref hp);
            Assert.That(fxT2.shotsFired, Is.EqualTo(1), "音叉の 1 発のみ (無尽や門のT頭装填では無尽再点火しない)");
            Assert.That(fxT2.totalLanded, Is.EqualTo(50));
            Assert.That(s.ammo, Is.EqualTo(8), "5 + 1(無尽) + 2(門) = 8");
        }
    }
}
#endif
