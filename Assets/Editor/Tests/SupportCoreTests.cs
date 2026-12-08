#if UNITY_EDITOR
using System.Collections.Generic;
using CombatSystem;
using GameLoop;
using ItemSystem.PassiveSkills;
using NUnit.Framework;

namespace AutoTest.EditorTests
{
    /// <summary>援護の軸 (呼称「号令」・SupportCore・全 26 秘宝・専用カード 2 枚・周辺 3 システム) の単体テスト。</summary>
    [TestFixture]
    public sealed class SupportCoreTests
    {
        [TearDown]
        public void Cleanup()
        {
            CardRules.SupportStartAmmo = 0;
            CardRules.SupportFireBlock = 0;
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
        public void AmmoCap_Scaling_PowderPouch_And_OverflowShots()
        {
            var s = new SupportCore.State { items = SupportItems.PowderPouch, turn = 1, ammo = 10 };
            Assert.That(SupportCore.AmmoCap(s.items), Is.EqualTo(12));

            // 火薬の革袋: ターン最初の獲得 +1 → 3 + 1 = 4 → 10 + 4 = 14 → 上限 12 + 余剰矢 2 発 (基礎 8)
            int gained = SupportCore.EnqueueGainAmmo(ref s, 3);
            Assert.That(gained, Is.EqualTo(4));
            Assert.That(s.ammo, Is.EqualTo(12));
            Assert.That(s.pendingOverflow, Is.EqualTo(2));
            var fx = SupportCore.DrainPureUnbounded(ref s);
            Assert.That(fx.shotsFired, Is.EqualTo(2));
            Assert.That(fx.totalLanded, Is.EqualTo(16));

            // 同じターンの 2 回目の獲得には初回 +1 は乗らない
            int gained2 = SupportCore.EnqueueGainAmmo(ref s, 2);
            Assert.That(gained2, Is.EqualTo(2));
            fx = SupportCore.DrainPureUnbounded(ref s);
            Assert.That(fx.shotsFired, Is.EqualTo(2));

            // 攻城の巨砲: 上限 24・獲得 1.5 倍切り上げ
            var giant = new SupportCore.State { items = SupportItems.SiegeCannon, turn = 1, ammo = 0 };
            Assert.That(SupportCore.AmmoCap(giant.items), Is.EqualTo(24));
            Assert.That(SupportCore.EnqueueGainAmmo(ref giant, 1), Is.EqualTo(2));   // (3+1)/2 = 2
            Assert.That(SupportCore.EnqueueGainAmmo(ref giant, 3), Is.EqualTo(5));   // (9+1)/2 = 5
            Assert.That(giant.ammo, Is.EqualTo(7));
        }

        [Test]
        public void DamageGrowth_DefensePen_And_HeavyMultipliers()
        {
            var s = new SupportCore.State
            {
                items = SupportItems.Bugle | SupportItems.Monocle | SupportItems.Chalice | SupportItems.WarFan | SupportItems.SiegeCannon | SupportItems.IronBall,
                turn = 1,
                ammo = 12,
                enemyDefense = 40,
                sparkFlat = 1,
                gatePct = 40,
                landedBattle = 8,          // 単眼鏡: 8/4 * 8% = +16%
                weightedLandedBattle = 20, // 角笛: 20/3 * 2 = +12 (重砲は +36), 軍配: 20/10 * 12% = +24%
                landedTurn = 5,            // 銀杯: 5 * 4% = +20%
                aimPct = 70,               // 照準の歯車: +70%
            };

            // 単眼鏡所持で防御 50% 無視の矢は 100% 無視になる
            Assert.That(SupportCore.EffectivePenPct(s.items, 50), Is.EqualTo(100));
            Assert.That(SupportCore.VsDefense(100, 40, s.items, 50), Is.EqualTo(100));
            Assert.That(SupportCore.VsDefense(100, 40, SupportItems.None, 50), Is.LessThan(100));

            // 重砲撃 (装填 12 全消費): base = 40 + 12*20 = 280, flat = 12*3 + 1 = 37 → 317
            // dmgPct = 16 + 20 = +36% → 317*136/100 = 431
            // gate +40% → 431*140/100 = 603
            // marshal +24% → 603*124/100 = 747
            // aim +70% → 747*170/100 = 1269
            // siege (>=10) ×1.75 → 1269*175/100 = 2220
            int consumed = SupportCore.TryEnqueueHeavyCannon(ref s, out int blk);
            Assert.That(consumed, Is.EqualTo(12));
            Assert.That(blk, Is.EqualTo(SupportCore.IronBallBlock));
            var fx = SupportCore.DrainPureUnbounded(ref s);
            Assert.That(fx.shotsFired, Is.EqualTo(1));
            Assert.That(fx.totalLanded, Is.EqualTo(2220));
            Assert.That(s.aimPct, Is.EqualTo(0), "重砲発射で照準バフを消費");
            Assert.That(fx.bossGaugeAdd, Is.EqualTo(SupportCore.SiegeHeavyBossGauge));
            // 重砲の着弾換算 = 12 * 2 = 24 → weightedLandedBattle = 44 → 軍配 48% (差分 +24%)
            Assert.That(s.weightedLandedBattle, Is.EqualTo(44));
            Assert.That(fx.marshalPctDelta, Is.EqualTo(24));
        }

        [Test]
        public void TwinMirror_FlashPan_TwinMortar_NoInfiniteSecondaryChain()
        {
            // 双射の合わせ鏡 + 導火の火皿 + 二連の臼砲:
            // 重砲撃 1 発 (装填 4 → base 120) → 双射は重砲に乗らない、火皿の焼夷散弾 3 発 (各 12) と臼砲の追撃徹甲弾 1 発 (84) が派生し、
            // 二次派生弾からは双射・再散弾・再臼砲が一切連鎖しないこと。
            var s = new SupportCore.State
            {
                items = SupportItems.TwinMirror | SupportItems.FlashPan | SupportItems.TwinMortar | SupportItems.IronBall,
                turn = 1,
                ammo = 4,
            };
            SupportCore.TryEnqueueHeavyCannon(ref s, out _);
            var fx = SupportCore.DrainPureUnbounded(ref s);
            // 重砲 1 発 (120) + 焼夷散弾 3 発 (12×3=36) + 追撃徹甲弾 1 発 (120*70/100=84) = 計 5 発・240 ダメージ
            Assert.That(fx.shotsFired, Is.EqualTo(5));
            Assert.That(fx.totalLanded, Is.EqualTo(120 + 36 + 84));
            Assert.That(fx.bossGaugeAdd, Is.EqualTo(SupportCore.FlashPanBossGauge));

            // 通常矢 1 発 (base 10) + 双射の合わせ鏡 → 本矢 (10) + 追従矢 (6) = 2 発のみ
            var s2 = new SupportCore.State { items = SupportItems.TwinMirror, turn = 1 };
            SupportCore.EnqueueArrows(ref s2, 1, 10, 50);
            var fx2 = SupportCore.DrainPureUnbounded(ref s2);
            Assert.That(fx2.shotsFired, Is.EqualTo(2));
            Assert.That(fx2.totalLanded, Is.EqualTo(16));
        }

        [Test]
        public void Fletching_TuningFork_AimGear_Smoke_ArrowSlit_SpareSheaf()
        {
            var s = new SupportCore.State
            {
                items = SupportItems.Fletching | SupportItems.TuningFork | SupportItems.AimGear
                      | SupportItems.SmokeBomb | SupportItems.ArrowSlit | SupportItems.SpareSheaf,
                turn = 1,
            };
            // 8 発連射 (各 base 6): 3 着弾目で煙幕、5 着弾目 (計 30 ダメージ) で予備の矢束、6 着弾目で矢羽根 (7, 8 発目は基礎 +4 → 10)
            // 防壁の矢狭間: 8 * 2 = 16 → 上限 +14
            SupportCore.EnqueueArrows(ref s, 8, 6, 100);
            var fx = SupportCore.DrainPureUnbounded(ref s);
            Assert.That(fx.shotsFired, Is.EqualTo(8));
            Assert.That(fx.totalLanded, Is.EqualTo(6 * 6 + 10 * 2));
            Assert.That(fx.smokeTriggered, Is.True);
            Assert.That(fx.blockAdd, Is.EqualTo(SupportCore.ArrowSlitMaxTurn));
            Assert.That(fx.bossGaugeAdd, Is.EqualTo(SupportCore.SpareSheafBossGauge));
            Assert.That(fx.extraDrawNext, Is.EqualTo(SupportCore.SpareSheafDraw + SupportCore.FletchingDraw));
            Assert.That(SupportCore.PiercesShieldAndMitigation(in s), Is.True);

            // ターン終了 (重砲未発射): 照準の歯車で装填 +3・aimPct +70%
            int hp = 1000;
            SupportCore.EndTurnPure(ref s, tookEnemyAttackThisTurn: false, ref hp);
            Assert.That(s.ammo, Is.EqualTo(3));
            Assert.That(s.aimPct, Is.EqualTo(70));

            // 次ターン開始: 残響の音叉 (前ターン 56 ダメージ ≥ 30 → 56 * 25% = 14 の支援砲火)
            var t2Fx = SupportCore.TurnStartPure(ref s, 2, gateTurnAmmo: 0, ref hp);
            Assert.That(t2Fx.shotsFired, Is.EqualTo(1));
            Assert.That(t2Fx.totalLanded, Is.EqualTo(14));
        }

        [Test]
        public void BottomlessQuiver_InfiniteBarrage_StopsAt150HardFuse_And_EnemyDeath()
        {
            // 無尽の矢筒 (弾幕完成 2) + 斉射のメトロノーム + 双射の合わせ鏡 + 連射の銀杯:
            // 1 回のメトロノーム消費 (装填 -1) で 本矢 2 + 双射 2 = 4 着弾 → 銀杯の「3 着弾ごとに装填 +1」で装填が減らず無限ループに入るが、
            // ハードヒューズ 150 発で厳密に停止してキューが空になること。
            var s = new SupportCore.State
            {
                items = SupportItems.BottomlessQuiver | SupportItems.Metronome | SupportItems.TwinMirror | SupportItems.Chalice,
                turn = 1,
                ammo = 2,
                barrageComplete = 2,
            };
            int hp = int.MaxValue;
            var fx = default(SupportCore.StepEffects);
            SupportCore.QueueCardActivation(ref s, TerminalIds.Attack, upgraded: false, sum: 4, times: 1, ref hp, ref fx);
            Assert.That(fx.shotsFired, Is.EqualTo(SupportCore.HardShotFusePerTurn));
            Assert.That(s.turnShotsFired, Is.EqualTo(SupportCore.HardShotFusePerTurn));
            Assert.That(s.metronomeBarrageActive, Is.False);
            Assert.That(s.pendingPrimaryCount, Is.EqualTo(0));
            Assert.That(s.pendingTwin, Is.EqualTo(0));

            // 敵 HP が途中で 0 になった場合はその発で即時停止すること
            var sKill = new SupportCore.State
            {
                items = SupportItems.BottomlessQuiver | SupportItems.Metronome | SupportItems.TwinMirror | SupportItems.Chalice,
                turn = 1,
                ammo = 4,
                barrageComplete = 2,
            };
            int lowHp = 25;
            var killFx = default(SupportCore.StepEffects);
            SupportCore.QueueCardActivation(ref sKill, TerminalIds.Attack, upgraded: false, sum: 4, times: 1, ref lowHp, ref killFx);
            Assert.That(lowHp, Is.EqualTo(0));
            Assert.That(killFx.shotsFired, Is.LessThan(10));
            Assert.That(sKill.metronomeBarrageActive, Is.False);
        }

        [Test]
        public void DedicatedCards_ReloadStand_CommandArrow_And_WiringForecast()
        {
            // 装填台 (通常 / 強化) と 号令の一矢 (通常 / 強化) を Resolve で検証
            var board = new List<string> { TerminalIds.ReloadStand, TerminalIds.CommandArrow, TerminalIds.Upgraded(TerminalIds.ReloadStand) };
            var st = new TerminalBattleState { supportItems = SupportItems.HipQuiver };
            st.BeginTurn();
            var env = new TerminalEnv
            {
                chargeCap = 30, hp = 50, maxHp = 50, enemyAttack = 10, enemyHp = 500, enemyMaxHp = 500,
                support = new SupportCore.State { items = SupportItems.HipQuiver, turn = 1, ammo = 0 },
            };

            // 1) 装填台に 5 (ブロック +3, カード発動 +1, 装填台 +3 → 装填 4) → 号令の一矢に 4 (カード発動 +1 → 装填 5 → 最大 3 消費して 6 発×9=54 + 残り装填 2)
            //    さらに攻撃命中見込みで 腰だめの矢筒 1 発 (基礎 7) → 計 7 発・61 ダメージ予測
            var o = TerminalCards.Resolve(board, new[] { 0, 1, -1 }, new[] { 5, 4 }, env, st.Clone());
            Assert.That(o.blockAdd, Is.EqualTo(3));
            Assert.That(o.attackAdd, Is.EqualTo(4));
            Assert.That(o.supportAmmoAfter, Is.EqualTo(2));
            Assert.That(o.supportWiredShots, Is.EqualTo(6));
            Assert.That(o.supportWiredDmg, Is.EqualTo(54));
            Assert.That(o.supportForecastShots, Is.EqualTo(7));
            Assert.That(o.supportForecastDmg, Is.EqualTo(61));

            // 2) 装填台＋ に 6: ブロック +6, カード発動 +1 (秘宝あり), 装填台＋ +(3+1)=+4 → 装填 5
            var oUp = TerminalCards.Resolve(board, new[] { 2 }, new[] { 6 }, env, st.Clone());
            Assert.That(oUp.blockAdd, Is.EqualTo(6));
            Assert.That(oUp.supportAmmoAfter, Is.EqualTo(5));

            // 3) 号令の一矢＋ (装填 4 持ち込み・秘宝なし): 最大 4 消費 → 8 発 × 基礎 11 = 88
            var envCmdUp = new TerminalEnv
            {
                chargeCap = 30, hp = 50, maxHp = 50, enemyAttack = 10, enemyHp = 500, enemyMaxHp = 500,
                support = new SupportCore.State { items = SupportItems.None, turn = 1, ammo = 4 },
            };
            var oCmdUp = TerminalCards.Resolve(new List<string> { TerminalIds.Upgraded(TerminalIds.CommandArrow) }, new[] { 0 }, new[] { 5 }, envCmdUp, new TerminalBattleState());
            Assert.That(oCmdUp.attackAdd, Is.EqualTo(5));
            Assert.That(oCmdUp.supportAmmoAfter, Is.EqualTo(0));
            Assert.That(oCmdUp.supportWiredShots, Is.EqualTo(8));
            Assert.That(oCmdUp.supportWiredDmg, Is.EqualTo(88));
        }
    }
}
#endif
