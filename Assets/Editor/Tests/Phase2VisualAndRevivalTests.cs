#if UNITY_EDITOR
using System.Collections.Generic;
using GameLoop;
using MetaProgression;
using NUnit.Framework;
using UI.Game2D;
using UI.Game2D.Battle;

namespace AutoTest.EditorTests
{
    [TestFixture]
    public sealed class Phase2VisualAndRevivalTests
    {
        [Test]
        public void FleuretBallet_PreservesMaxHpAndRevivesAt1()
        {
            LastStand.ResetStats();
            var run = new RunState
            {
                playerMaxHP = 64,
                playerHP = 0,
            };
            run.ownedPassiveItems.Add(SwordDanceSet.FleuretBallet);

            bool saved = LastStand.TryConsumeRevival(run, isBossFight: false);

            Assert.That(saved, Is.True);
            Assert.That(run.playerHP, Is.EqualTo(1));
            Assert.That(run.playerMaxHP, Is.EqualTo(64), "フルーレ・バレエ自壊時は最大HPを減らさない");
            Assert.That(run.ownedPassiveItems.Contains(SwordDanceSet.FleuretBallet), Is.False);
            Assert.That(LastStand.LastTriggeredKind, Is.EqualTo(LastStand.RevivalKind.Fleuret));
            Assert.That(LastStand.LastTriggeredAfterHp, Is.EqualTo(1));
            Assert.That(LastStand.LastTriggeredAfterMaxHp, Is.EqualTo(64));
        }

        [Test]
        public void LastStand_RecordsHalvedRevivalMetadata()
        {
            LastStand.ResetStats();
            var run = new RunState
            {
                playerMaxHP = 60,
                playerHP = 0,
                lastStandActive = false,
            };
            run.SetMetaBoardSnapshot(MetaBoardSnapshot.Restore(
                (1 << 9) - 1,
                new List<BoardPlacement> { new BoardPlacement("core_last_stand", 0, 0, 0) }));

            bool saved = LastStand.TryConsumeLastStandInCombat(run, isBossFight: false);

            Assert.That(saved, Is.True);
            Assert.That(run.lastStandActive, Is.True);
            Assert.That(run.playerMaxHP, Is.EqualTo(30));
            Assert.That(run.playerHP, Is.EqualTo(5)); // ceil(30 * 0.15) = 5
            Assert.That(LastStand.LastTriggeredKind, Is.EqualTo(LastStand.RevivalKind.LastStand));
            Assert.That(LastStand.LastTriggeredBeforeMaxHp, Is.EqualTo(60));
            Assert.That(LastStand.LastTriggeredAfterHp, Is.EqualTo(5));
            Assert.That(LastStand.LastTriggeredAfterMaxHp, Is.EqualTo(30));
        }

        [Test]
        public void BattleLcdLayout_K5bPlatesHaveNoOverlapAndFitCornerStuds()
        {
            Assert.That(BattleLcdLayout.HpPlateH, Is.GreaterThanOrEqualTo(28));
            Assert.That(BattleLcdLayout.ChgH, Is.GreaterThanOrEqualTo(19));
            Assert.That(BattleLcdLayout.RerollH, Is.GreaterThanOrEqualTo(18));
            Assert.That(BattleLcdLayout.SideH, Is.GreaterThanOrEqualTo(18));
            Assert.That(BattleLcdLayout.ReadH, Is.GreaterThanOrEqualTo(18));
            Assert.That(BattleLcdLayout.DeckH, Is.GreaterThanOrEqualTo(18));
            Assert.That(BattleLcdLayout.InvSize, Is.GreaterThanOrEqualTo(20));

            // Left stack: Reroll -> Charge -> HP plate (non-overlapping top to bottom)
            Assert.That(BattleLcdLayout.RerollY + BattleLcdLayout.RerollH, Is.LessThan(BattleLcdLayout.ChgY));
            Assert.That(BattleLcdLayout.ChgY + BattleLcdLayout.ChgH, Is.LessThan(BattleLcdLayout.HpPlateY));
            Assert.That(BattleLcdLayout.HpPlateY + BattleLcdLayout.HpPlateH, Is.LessThanOrEqualTo(BattleLcdLayout.SafeY1 + 1));

            // Right stack: Read -> Side(0) -> Side(1) -> lifted hand card & Go button
            Assert.That(BattleLcdLayout.ReadY + BattleLcdLayout.ReadH, Is.LessThan(BattleLcdLayout.SideY));
            int side1Bot = BattleLcdLayout.SideY + BattleLcdLayout.SideStep + BattleLcdLayout.SideH;
            Assert.That(side1Bot, Is.LessThanOrEqualTo(BattleLcdLayout.HandY - BattleLcdLayout.Lift));
            Assert.That(side1Bot, Is.LessThan(BattleLcdLayout.GoY));
            Assert.That(BattleLcdLayout.SideX + BattleLcdLayout.SideW, Is.LessThanOrEqualTo(BattleLcdLayout.SafeX1));
        }

        [Test]
        public void LiquidHpBar_HeavyDamageSloshThresholdAbove30Pct()
        {
            var st = default(Game2DLiquidHpBar.SloshState);
            st.Reset(1f);

            // Exactly 30% (18 / 60): mild recoil only
            st.TriggerDamage(18, 60, 42f / 60f, 70);
            Assert.That(st.shakeAmp, Is.LessThan(2f));
            Assert.That(st.dropCount, Is.LessThanOrEqualTo(1));

            // Above 30% (19 / 60): heavy shake + strong slosh + 3 trailing droplets
            st.Reset(1f);
            st.TriggerDamage(19, 60, 41f / 60f, 70);
            Assert.That(st.shakeAmp, Is.GreaterThanOrEqualTo(2.5f));
            Assert.That(st.sloshV, Is.LessThanOrEqualTo(-8f));
            Assert.That(st.dropCount, Is.EqualTo(3));
        }
    }
}
#endif
