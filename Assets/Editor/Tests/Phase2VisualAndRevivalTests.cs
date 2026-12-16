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
            Assert.That(BattleLcdLayout.AxisGaugeH, Is.GreaterThanOrEqualTo(18));
            Assert.That(BattleLcdLayout.ChgH, Is.EqualTo(BattleLcdLayout.AxisGaugeH));
            Assert.That(BattleLcdLayout.RerollH, Is.GreaterThanOrEqualTo(18));
            Assert.That(BattleLcdLayout.SideH, Is.GreaterThanOrEqualTo(18));
            Assert.That(BattleLcdLayout.ReadH, Is.GreaterThanOrEqualTo(16));
            Assert.That(BattleLcdLayout.DeckH, Is.GreaterThanOrEqualTo(18));
            Assert.That(BattleLcdLayout.InvSize, Is.GreaterThanOrEqualTo(20));

            // Mid-left axis resource stack (装填・臨界・充電): all 1..3 gauges fit cleanly between Status bottom (57) and BandY0 (138) with zero overlap
            int statusBot = BattleLcdLayout.StatusY + BattleLcdLayout.StatusSize;
            for (int count = 1; count <= 3; count++)
            {
                int prevBot = statusBot;
                for (int i = 0; i < count; i++)
                {
                    int y = BattleLcdLayout.AxisGaugeY(i, count);
                    Assert.That(y, Is.GreaterThan(prevBot), $"count={count}, slot={i} が上の要素と重なっている");
                    int bot = y + BattleLcdLayout.AxisGaugeH;
                    Assert.That(bot, Is.LessThan(BattleLcdLayout.BandY0), $"count={count}, slot={i} が待機帯上端({BattleLcdLayout.BandY0})に干渉");
                    prevBot = bot;
                }
            }

            // Bottom-left: HP plate only (Shield + DmgMod rows stack directly above HpPlateY and stay below BandY1=188)
            Assert.That(BattleLcdLayout.HpPlateY + BattleLcdLayout.HpPlateH, Is.LessThanOrEqualTo(BattleLcdLayout.SafeY1 + 1));
            int twoHpRowsTop = BattleLcdLayout.HpPlateY - BattleLcdLayout.LeftRowStep * 2 - 1;
            Assert.That(twoHpRowsTop, Is.GreaterThan(BattleLcdLayout.BandY1), "左下 HP 直上 2 行 (シールド/与ダメ補正) が待機帯下端に干渉しない");

            // Right action console (案 S1-B, always visible in P.Wire below BandY1=170):
            // Reroll(178..196) -> AutoWire Side(0)(199..217) -> FIGHT!(223..259), flush right to SafeX1=464
            Assert.That(BattleLcdLayout.ConsoleX, Is.EqualTo(386));
            Assert.That(BattleLcdLayout.ConsoleX + BattleLcdLayout.ConsoleW, Is.EqualTo(BattleLcdLayout.SafeX1));
            Assert.That(BattleLcdLayout.ConsoleY, Is.GreaterThan(BattleLcdLayout.BandY1), "右コンソールが待機帯下端(170)と非干渉");
            Assert.That(BattleLcdLayout.RerollX, Is.EqualTo(388));
            Assert.That(BattleLcdLayout.RerollX + BattleLcdLayout.RerollW, Is.EqualTo(BattleLcdLayout.SafeX1), "Reroll が SafeX1=464 に右揃え");
            Assert.That(BattleLcdLayout.RerollY, Is.GreaterThan(BattleLcdLayout.BandY1));
            Assert.That(BattleLcdLayout.RerollY + BattleLcdLayout.RerollH, Is.LessThan(BattleLcdLayout.SideY));

            // Top-right Deck Counter -> Escalation G1 -> Charge toggles (ReadY=156, !BandWaiting only) -> Console
            int escBot = BattleLcdLayout.EscY + BattleLcdLayout.EscH;
            int readRow1Top = BattleLcdLayout.ReadY - BattleLcdLayout.ReadStep;
            Assert.That(BattleLcdLayout.ReadY, Is.EqualTo(156));
            Assert.That(readRow1Top, Is.GreaterThan(escBot));
            Assert.That(BattleLcdLayout.ReadY + BattleLcdLayout.ReadH, Is.LessThan(BattleLcdLayout.RerollY));
            Assert.That(BattleLcdLayout.SideY + BattleLcdLayout.SideH, Is.LessThan(BattleLcdLayout.GoY));
            Assert.That(BattleLcdLayout.SideX + BattleLcdLayout.SideW, Is.EqualTo(BattleLcdLayout.SafeX1));
            Assert.That(BattleLcdLayout.GoX + BattleLcdLayout.GoW, Is.EqualTo(BattleLcdLayout.SafeX1));
            Assert.That(BattleLcdLayout.GoY + BattleLcdLayout.GoH, Is.LessThanOrEqualTo(BattleLcdLayout.SafeY1));

            // Unified waiting band (1.B: y=120..170): full width to SafeX1 since Reroll moved below band
            Assert.That(BattleLcdLayout.BandDividerX, Is.LessThan(BattleLcdLayout.BandTextX));
            int bandTextAvail = BattleLcdLayout.SafeX1 - BattleLcdLayout.BandTextX;
            Assert.That(bandTextAvail, Is.GreaterThanOrEqualTo(250), "待機帯中央の役説明テキスト幅が最長役文言を余裕で収容できる");
            for (int n = 1; n <= 6; n++)
            {
                int step = n > 1 ? System.Math.Min(38, 120 / (n - 1)) : 0;
                int leftEdge = BattleLcdLayout.BandDiceCx + (int)System.Math.Round(-(n - 1) * 0.5 * step) - 14;
                int rightEdge = BattleLcdLayout.BandDiceCx + (int)System.Math.Round((n - 1) * 0.5 * step) + 14;
                Assert.That(leftEdge, Is.GreaterThanOrEqualTo(BattleLcdLayout.SafeX0), $"待機帯ダイス n={n} 左端が安全領域外");
                Assert.That(rightEdge, Is.LessThan(BattleLcdLayout.BandDividerX), $"待機帯ダイス n={n} 右端が区切り線に衝突");
            }

            // Reroll [?] chip must not exist in Game2DBattleLcd.cs, and Flee command must be removed
            string battleLcdCode = System.IO.File.ReadAllText("Assets/Scripts/UI/Game2D/Game2DBattleLcd.cs");
            Assert.That(battleLcdCode, Does.Not.Contain("RerollHelpRect"), "振り直しボタンに [?] チップを持たせない");
            Assert.That(battleLcdCode, Does.Not.Contain("PressFlee"), "逃げるコマンドが戦闘 HUD から撤去されていること");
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
