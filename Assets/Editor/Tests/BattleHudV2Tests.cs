#if UNITY_EDITOR
using System;
using System.IO;
using CombatSystem;
using NUnit.Framework;
using UI.Game2D;
using UI.Game2D.Battle;
using UnityEngine;

namespace AutoTest.EditorTests
{
    /// <summary>
    /// Battle HUD v2 (Round 7/9 承認版) の幾何対称性・逃げる撤去・激化ゲージ G1・FIGHT! 点灯・純ピクセルアート描画の検証テスト。
    /// </summary>
    [TestFixture]
    public sealed class BattleHudV2Tests
    {
        [TearDown]
        public void TearDown()
        {
            Escalation.StageOffset = 0;
            Escalation.BossFight = false;
        }

        [Test]
        public void Layout_SymmetricHand_MirrorConsole_AndRaisedBand()
        {
            // 手札範囲が画面中心 240 に対して完全左右対称 (96..384, 幅 288)
            Assert.That(BattleLcdLayout.HandX0, Is.EqualTo(96));
            Assert.That(BattleLcdLayout.HandX1, Is.EqualTo(384));
            Assert.That((BattleLcdLayout.HandX0 + BattleLcdLayout.HandX1) / 2, Is.EqualTo(240));
            Assert.That(BattleLcdLayout.HandX0 - BattleLcdLayout.SafeX0, Is.EqualTo(BattleLcdLayout.SafeX1 - BattleLcdLayout.HandX1));

            // 左下自機 HP (16..94, 幅 78) と右コンソール (386..464, 幅 78) が完全左右対称
            int leftEnd = BattleLcdLayout.LeftX + BattleLcdLayout.LeftW;
            Assert.That(leftEnd, Is.EqualTo(94));
            Assert.That(BattleLcdLayout.ConsoleX, Is.EqualTo(386));
            Assert.That(BattleLcdLayout.ConsoleW, Is.EqualTo(BattleLcdLayout.LeftW));
            Assert.That(BattleLcdLayout.HandX0 - leftEnd, Is.EqualTo(BattleLcdLayout.ConsoleX - BattleLcdLayout.HandX1));

            // 1.B 待機帯上昇 (y=120..170): 左 3 軸ゲージ (60..118) と右コンソール (174..259) の双方と完全非干渉
            Assert.That(BattleLcdLayout.BandY0, Is.EqualTo(120));
            Assert.That(BattleLcdLayout.BandY1, Is.EqualTo(170));
            Assert.That(BattleLcdLayout.AxisGaugeY(2, 3) + BattleLcdLayout.AxisGaugeH, Is.LessThan(BattleLcdLayout.BandY0));
            Assert.That(BattleLcdLayout.ConsoleY, Is.GreaterThan(BattleLcdLayout.BandY1));

            // 右上: 山札カウンター (y=9..30) と激化ゲージ G1 (y=33..51) が右揃え 464 で非干渉
            Assert.That(BattleLcdLayout.DeckRight, Is.EqualTo(BattleLcdLayout.EscRight));
            Assert.That(BattleLcdLayout.DeckY + BattleLcdLayout.DeckH, Is.LessThan(BattleLcdLayout.EscY));
            Assert.That(BattleLcdLayout.EscY + BattleLcdLayout.EscH, Is.LessThan(BattleLcdLayout.ReadY - BattleLcdLayout.ReadStep));

            // 敵頭上: 最大サイズボス (HeadFeetNow 最小 = FloorY - 13 = 191) でも敵名が秘宝列 (10..28) に干渉しない
            int minHeadFeet = BattleMotion.FloorY - 13;
            int minBarY = minHeadFeet + BattleLcdLayout.EBarDy;
            int minHoodY = minBarY + BattleLcdLayout.EHoodDy;
            int minNameY = minHoodY - 14;
            Assert.That(minNameY, Is.GreaterThan(BattleLcdLayout.RelicY + 18), "最大ボスでも敵名が上段秘宝 (10..28) に重ならない");
        }

        [Test]
        public void PlayerFleeCommand_CompletelyDisabled()
        {
            var go = new GameObject("[TestCombatFlee]") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var cm = go.AddComponent<CombatManager>();
                cm.FleeAllowed = true;
                Assert.That(cm.FleeAllowed, Is.False, "FleeAllowed は常に false");
                Assert.That(cm.RequestFlee(), Is.False, "RequestFlee は常に false");
                Assert.That(cm.FleeRequested, Is.False, "FleeRequested は常に false");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }

            Assert.That(typeof(TutorialTopics).GetField("Flee"), Is.Null, "TutorialTopics.Flee が削除されていること");
            Assert.That(typeof(BattleLcdLayout).GetField("FleeX"), Is.Null, "BattleLcdLayout.FleeX が削除されていること");
        }

        [Test]
        public void EscalationStageProgress_CoversStages0To4_AndNegativeReverseDie()
        {
            Escalation.StageOffset = 0;
            Escalation.BossFight = false;

            // T1..T5 = Stage 0 (×1.0), 進捗 1/5..5/5
            Escalation.StageProgress(Escalation.ProfileStd, 1, out int st, out int step, out int per, out float mul);
            Assert.That(st, Is.EqualTo(0));
            Assert.That(step, Is.EqualTo(1));
            Assert.That(per, Is.EqualTo(5));
            Assert.That(mul, Is.EqualTo(1.00f).Within(0.001f));
            Assert.That(Game2DBattleHudArt.FormatEscalationLabel(st, mul), Is.EqualTo("×1.0"));

            Escalation.StageProgress(Escalation.ProfileStd, 5, out st, out step, out per, out mul);
            Assert.That(st, Is.EqualTo(0));
            Assert.That(step, Is.EqualTo(5));

            // T6 = Stage 1 (×1.3), 進捗 1/5
            Escalation.StageProgress(Escalation.ProfileStd, 6, out st, out step, out per, out mul);
            Assert.That(st, Is.EqualTo(1));
            Assert.That(step, Is.EqualTo(1));
            Assert.That(mul, Is.EqualTo(1.30f).Within(0.001f));
            Assert.That(Game2DBattleHudArt.FormatEscalationLabel(st, mul), Is.EqualTo("×1.3"));

            // T11 = Stage 2 (×1.6)
            Escalation.StageProgress(Escalation.ProfileStd, 11, out st, out step, out per, out mul);
            Assert.That(st, Is.EqualTo(2));
            Assert.That(mul, Is.EqualTo(1.60f).Within(0.001f));
            Assert.That(Game2DBattleHudArt.FormatEscalationLabel(st, mul), Is.EqualTo("×1.6"));

            // T16 = Stage 3 (×1.95)
            Escalation.StageProgress(Escalation.ProfileStd, 16, out st, out step, out per, out mul);
            Assert.That(st, Is.EqualTo(3));
            Assert.That(mul, Is.EqualTo(1.95f).Within(0.001f));
            Assert.That(Game2DBattleHudArt.FormatEscalationLabel(st, mul), Is.EqualTo("×1.95"));

            // T21 = Stage 4 (×2.3 MAX)
            Escalation.StageProgress(Escalation.ProfileStd, 21, out st, out step, out per, out mul);
            Assert.That(st, Is.EqualTo(4));
            Assert.That(step, Is.EqualTo(per));
            Assert.That(mul, Is.EqualTo(2.30f).Within(0.001f));
            Assert.That(Game2DBattleHudArt.FormatEscalationLabel(st, mul), Is.EqualTo("×2.3"));

            // 逆巻きの賽 (StageOffset = 2 at T1 -> stage = -2 -> +60%)
            Escalation.StageOffset = 2;
            Escalation.StageProgress(Escalation.ProfileStd, 1, out st, out step, out per, out mul);
            Assert.That(st, Is.EqualTo(-2));
            Assert.That(mul, Is.EqualTo(1.60f).Within(0.001f));
            Assert.That(Game2DBattleHudArt.FormatEscalationLabel(st, mul), Is.EqualTo("+60%"));
        }

        [Test]
        public void FightIgniteMode_Follows64msDiscreteSequence()
        {
            Assert.That(Game2DBattleHudArt.FightIgniteMode(0.000f), Is.EqualTo(Game2DBattleHudArt.FightLampMode.Off));
            Assert.That(Game2DBattleHudArt.FightIgniteMode(0.070f), Is.EqualTo(Game2DBattleHudArt.FightLampMode.Flicker));
            Assert.That(Game2DBattleHudArt.FightIgniteMode(0.135f), Is.EqualTo(Game2DBattleHudArt.FightLampMode.Partial));
            Assert.That(Game2DBattleHudArt.FightIgniteMode(0.200f), Is.EqualTo(Game2DBattleHudArt.FightLampMode.On));
            Assert.That(Game2DBattleHudArt.FightIgniteMode(0.265f), Is.EqualTo(Game2DBattleHudArt.FightLampMode.Flicker));
            Assert.That(Game2DBattleHudArt.FightIgniteMode(0.350f), Is.EqualTo(Game2DBattleHudArt.FightLampMode.On));
            Assert.That(Game2DBattleHudArt.FightIgniteMode(5.000f), Is.EqualTo(Game2DBattleHudArt.FightLampMode.On));
        }

        [Test]
        public void KenneyK3Icons_ExistAsBakedResources()
        {
            Assert.That(File.Exists("Assets/Resources/Game2D/Icons/ui_deck.png.bytes"), Is.True);
            Assert.That(File.Exists("Assets/Resources/Game2D/Icons/ui_discard.png.bytes"), Is.True);
            Assert.That(File.Exists("Assets/Resources/Game2D/Icons/ui_exile.png.bytes"), Is.True);
        }

        [Test]
        public void BattleHudArt_SmokeRenderAllWidgets_ZeroExceptionsAndDrawsPixels()
        {
            var c = new BattleCanvas();
            c.Rect(0, 0, BattleCanvas.W, BattleCanvas.H, new Col(10, 12, 16));
            var dst = new Game2DGaugeArt.PixTarget(c, 1f);

            Game2DBattleHudArt.DrawRerollPlate(dst, BattleLcdLayout.RerollX, BattleLcdLayout.RerollY, BattleLcdLayout.RerollW, BattleLcdLayout.RerollH, true, false, false, 2, false, 1);
            Game2DBattleHudArt.DrawAutoWirePlate(dst, BattleLcdLayout.SideX, BattleLcdLayout.SideY, BattleLcdLayout.SideW, BattleLcdLayout.SideH, true, false);
            Game2DBattleHudArt.DrawChargeTogglePlate(dst, 388, 156, 76, 16, "再起動", true, false, true);
            Game2DBattleHudArt.DrawFightLampButton(dst, BattleLcdLayout.GoX, BattleLcdLayout.GoY, BattleLcdLayout.GoW, BattleLcdLayout.GoH, Game2DBattleHudArt.FightLampMode.On, false, false);
            Game2DBattleHudArt.DrawRivetedDeckHousing(dst, 390, BattleLcdLayout.DeckY, 74, BattleLcdLayout.DeckH);
            Game2DBattleHudArt.DrawEscalationG1(dst, BattleLcdLayout.EscRight, BattleLcdLayout.EscY, 2, 3, 5, 1.6f, false);
            Game2DBattleHudArt.DrawEnemyHpHoodOption1(dst, 189, 86, 102, 240, 320, 48, 0, 0, 1f, out int rightNorm);
            Game2DBattleHudArt.DrawEnemyHpHoodOption1(dst, 189, 130, 102, 180, 320, 0, 140, 62, 1f, out int rightShield);
            Game2DBattleHudArt.DrawEnemyArmorUpIcon12(dst, 316, 110);

            Assert.That(rightNorm, Is.GreaterThan(189 + 102), "通常 HP -N フラップで右端が拡張される");
            Assert.That(rightShield, Is.GreaterThanOrEqualTo(189 + 102 + 4));

            // FIGHT! ランプ中央に白熱コア (C6 255,252,238 or C5 255,214,158) が描かれていること
            int hotCount = 0;
            for (int y = BattleLcdLayout.GoY + 8; y < BattleLcdLayout.GoY + BattleLcdLayout.GoH - 8; y++)
                for (int x = BattleLcdLayout.GoX + 12; x < BattleLcdLayout.GoX + BattleLcdLayout.GoW - 12; x++)
                {
                    uint px = c.FB[y * BattleCanvas.W + x];
                    uint r = px & 255u, g = (px >> 8) & 255u;
                    if (r >= 250u && g >= 200u) hotCount++;
                }
            Assert.That(hotCount, Is.GreaterThan(40), "FIGHT! ランプ中央に内部電球の白熱コアが描かれていること");
        }
    }
}
#endif
