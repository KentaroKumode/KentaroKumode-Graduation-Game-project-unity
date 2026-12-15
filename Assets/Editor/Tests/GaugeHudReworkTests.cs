using ItemSystem.PassiveSkills;
using MetaProgression;
using NUnit.Framework;
using UI.Game2D;
using UnityEngine;

namespace Tests.EditMode
{
    public class GaugeHudReworkTests
    {
        [Test]
        public void Barometer_CumulativeThresholds_And_HoverCopy()
        {
            // 非嵐層
            Game2DGaugeArt.FormatBarometerReadout(false, true, 0, 0, 0, out var v0, out var f0);
            Assert.That(v0, Is.Null);
            Assert.That(f0, Is.EqualTo(0f));

            // 嵐 Phase 0: 18 / 30 (あと12)
            Game2DGaugeArt.FormatBarometerReadout(true, true, 0, 18, 12, out var v1, out var f1);
            Assert.That(v1, Is.EqualTo("18/30"));
            Assert.That(f1, Is.EqualTo(18f / 30f).Within(0.001f));
            string h0 = Game2DGaugeArt.FormatBarometerHoverText("霧", "輪の外でHP減少", true, true, 0, 12);
            Assert.That(h0, Is.EqualTo("霧(崩壊まで不安定あと12): 輪の外でHP減少"));

            // 嵐 Phase 1: 42 / 45 (あと3)
            Game2DGaugeArt.FormatBarometerReadout(true, true, 1, 42, 3, out var v2, out var f2);
            Assert.That(v2, Is.EqualTo("42/45"));
            Assert.That(f2, Is.EqualTo(42f / 45f).Within(0.001f));
            string h1 = Game2DGaugeArt.FormatBarometerHoverText("嵐", "輪の外でHP減少", true, true, 1, 3);
            Assert.That(h1, Is.EqualTo("嵐(収縮1/4・次の収縮まで不安定あと3): 輪の外でHP減少"));

            // 嵐 Phase 4: 最大
            Game2DGaugeArt.FormatBarometerReadout(true, true, 4, 65, 0, out var v4, out var f4);
            Assert.That(v4, Is.EqualTo("最大"));
            Assert.That(f4, Is.EqualTo(1f));
            string h4 = Game2DGaugeArt.FormatBarometerHoverText("嵐", "輪の外でHP減少", true, true, 4, 0);
            Assert.That(h4, Is.EqualTo("嵐(最大収縮): 輪の外でHP減少"));

            // Turns フォールバック
            Game2DGaugeArt.FormatBarometerReadout(true, false, 2, 0, 5, out var vt, out _);
            Assert.That(vt, Is.EqualTo("残5T"));
        }

        [Test]
        public void HeatStage_ThreeTierThermalCurve()
        {
            Assert.That(Game2DGaugeArt.ClassifyHeatStage(0, 34), Is.EqualTo(Game2DGaugeArt.HeatStage.Cool));
            Assert.That(Game2DGaugeArt.ClassifyHeatStage(16, 34), Is.EqualTo(Game2DGaugeArt.HeatStage.Cool));   // 47%
            Assert.That(Game2DGaugeArt.ClassifyHeatStage(17, 34), Is.EqualTo(Game2DGaugeArt.HeatStage.Warm));   // 50%
            Assert.That(Game2DGaugeArt.ClassifyHeatStage(30, 34), Is.EqualTo(Game2DGaugeArt.HeatStage.Warm));   // 88.2%
            Assert.That(Game2DGaugeArt.ClassifyHeatStage(31, 34), Is.EqualTo(Game2DGaugeArt.HeatStage.Danger)); // 91.2%
            Assert.That(Game2DGaugeArt.ClassifyHeatStage(34, 34), Is.EqualTo(Game2DGaugeArt.HeatStage.Danger)); // 100%
            Assert.That(Game2DGaugeArt.ClassifyHeatStage(5, 0), Is.EqualTo(Game2DGaugeArt.HeatStage.Cool));
        }

        [Test]
        public void WaitRemoved_OnlySurveyRemains_AndHandbookSynced()
        {
            Assert.That(Game2DNavExtras.ActionButtonCount, Is.EqualTo(1));
            var walk = Game2DTutorialText.Find(TutorialTopics.WalkLayer);
            Assert.That(walk, Is.Not.Null);
            Assert.That(walk.body, Does.Contain("測量"));
            Assert.That(walk.body, Does.Not.Contain("待つ"));
        }

        [Test]
        public void Q3HelpTag_InkCenteredSymmetry()
        {
            // 9×12 タグ内で実インク幅 5px の '?' は dx=2..6 (左余白 1px == 右余白 1px, 内側 dx=1..7)
            var orig = Game2DGaugeArt.Q3InkOrigin(tagX: 100, tagY: 20, tagW: 9, tagH: 12);
            Assert.That(orig.x, Is.EqualTo(102));
            Assert.That(orig.y, Is.EqualTo(20));
            int leftInnerPad = (orig.x - 100) - 1;
            int rightInnerPad = (9 - 2) - (leftInnerPad + 5);
            Assert.That(leftInnerPad, Is.EqualTo(1));
            Assert.That(rightInnerPad, Is.EqualTo(1));
        }

        [Test]
        public void AxisColors_And_BakedSparkAndCoinAssets_Valid()
        {
            Assert.That(Game2DGaugeArt.AxisColor(AxisRules.Poison),  Is.EqualTo(new Color32(120, 240,  80, 255)));
            Assert.That(Game2DGaugeArt.AxisColor(AxisRules.Bleed),   Is.EqualTo(new Color32(240,  62,  62, 255)));
            Assert.That(Game2DGaugeArt.AxisColor(AxisRules.Heat),    Is.EqualTo(new Color32(255, 140,  40, 255)));
            Assert.That(Game2DGaugeArt.AxisColor(AxisRules.Charge),  Is.EqualTo(new Color32(255, 224,  68, 255)));
            Assert.That(Game2DGaugeArt.AxisColor(AxisRules.Shield),  Is.EqualTo(new Color32(100, 226, 255, 255)));
            Assert.That(Game2DGaugeArt.AxisColor(AxisRules.Support), Is.EqualTo(new Color32( 88, 174, 244, 255)));
            Assert.That(Game2DGaugeArt.AxisColor(AxisRules.Crit),    Is.EqualTo(new Color32(255, 242, 166, 255)));
            Assert.That(Game2DGaugeArt.AxisColor(AxisRules.Deck),    Is.EqualTo(new Color32(200, 192, 232, 255)));

            // Kenney K2 3段積み金貨 (14×12)
            var coin = Game2DKit.UiIcon("coin");
            Assert.That(coin, Is.Not.Null);
            Assert.That(coin.w, Is.EqualTo(14));
            Assert.That(coin.h, Is.EqualTo(12));

            // 全 8 軸 16×16 spark_* アイコン
            string[] axes =
            {
                AxisRules.Poison, AxisRules.Bleed, AxisRules.Heat, AxisRules.Charge,
                AxisRules.Shield, AxisRules.Support, AxisRules.Crit, AxisRules.Deck,
            };
            foreach (string ax in axes)
            {
                var g = Game2DGaugeArt.AxisSparkIcon(ax);
                Assert.That(g, Is.Not.Null, ax);
                Assert.That(g.src.w, Is.EqualTo(16), ax);
                Assert.That(g.src.h, Is.EqualTo(16), ax);
                Assert.That(g.inkW, Is.GreaterThan(0), ax);
                Assert.That(g.inkH, Is.GreaterThan(0), ax);
            }

            // ユーザー作 spark_charge は 10×14 (y=1..14)
            var chg = Game2DGaugeArt.AxisSparkIcon(AxisRules.Charge);
            Assert.That(chg.inkW, Is.EqualTo(10));
            Assert.That(chg.inkH, Is.EqualTo(14));
            Assert.That(chg.minY, Is.EqualTo(1));

            // 整備盤 2×2 O チップは外枠深紅のまま、内窓 LCD が軸色に同期する
            var bleedPanel = MetaBoard.Get("spark_bleed");
            var chargePanel = MetaBoard.Get("spark_charge");
            Assert.That(bleedPanel, Is.Not.Null);
            Assert.That(chargePanel, Is.Not.Null);
            Assert.That(MetaBoardView.LcdTintOf(bleedPanel, Game2DGaugeArt.CrimsonRim), Is.EqualTo(Game2DGaugeArt.AxisBleedCol));
            Assert.That(MetaBoardView.LcdTintOf(chargePanel, Game2DGaugeArt.CrimsonRim), Is.EqualTo(Game2DGaugeArt.AxisChargeCol));
        }

        [Test]
        public void HingedFlap_And_BattleHpAnchor_Invariants()
        {
            // 戦闘 HP は y=220..246 常時固定・下開きシールドフラップ y=246..257 が SafeY1=259 内
            Assert.That(BattleLcdLayout.BattleHpPlateY, Is.EqualTo(220));
            Assert.That(BattleLcdLayout.BattleHpPlateY + 26 + 12, Is.LessThanOrEqualTo(BattleLcdLayout.SafeY1));
            Assert.That(BattleLcdLayout.BattleModLineY, Is.GreaterThan(BattleLcdLayout.BandY1));
            Assert.That(BattleLcdLayout.BattleModLineY + 12, Is.LessThan(BattleLcdLayout.BattleHpPlateY));

            // 3D 蝶番フラップの状態遷移 (出現 → 値変更フリップ → 折り畳み退場)
            var flap = default(Game2DGaugeArt.HingedFlapState);
            flap.SyncImmediate(false, "", 0);
            Assert.That(flap.ShouldDraw, Is.False);

            flap.Step(0.05f, true, "-3", 1);
            Assert.That(flap.phase, Is.EqualTo(Game2DGaugeArt.HingedFlapState.Phase.Opening));
            Assert.That(flap.shownLabel, Is.EqualTo("-3"));

            flap.Step(0.20f, true, "-3", 1);
            Assert.That(flap.phase, Is.EqualTo(Game2DGaugeArt.HingedFlapState.Phase.Open));
            Assert.That(flap.thetaDeg, Is.EqualTo(0f));

            // 値変化で反転開始 (90° 到達で新値へ差し替え)
            flap.Step(0.03f, true, "-9", 1);
            Assert.That(flap.phase, Is.EqualTo(Game2DGaugeArt.HingedFlapState.Phase.FlipOut));
            Assert.That(flap.shownLabel, Is.EqualTo("-3"));
            flap.Step(0.05f, true, "-9", 1);
            Assert.That(flap.shownLabel, Is.EqualTo("-9"));
            flap.Step(0.15f, true, "-9", 1);
            Assert.That(flap.phase, Is.EqualTo(Game2DGaugeArt.HingedFlapState.Phase.Open));

            // 非表示化は直前ラベルを保持したまま畳み込む
            flap.Step(0.04f, false, "", 0);
            Assert.That(flap.phase, Is.EqualTo(Game2DGaugeArt.HingedFlapState.Phase.Closing));
            Assert.That(flap.shownLabel, Is.EqualTo("-9"));
            flap.Step(0.20f, false, "", 0);
            Assert.That(flap.phase, Is.EqualTo(Game2DGaugeArt.HingedFlapState.Phase.Hidden));

            // 通常・背水の陣共通: 数値フード右端の縦蝶番がフードに接地し、2 桁 HP 横開き後も HandX0=96 に非干渉
            int hoodNorm = Game2DGaugeArt.HpHoodRightX(BattleLcdLayout.LeftX, BattleLcdLayout.LeftW, 45, 60);
            int hoodLs   = Game2DGaugeArt.HpHoodRightX(BattleLcdLayout.LeftX, BattleLcdLayout.LeftW, 30, 30);
            Assert.That(hoodNorm, Is.GreaterThan(BattleLcdLayout.LeftX + 30));
            Assert.That(hoodLs, Is.GreaterThan(BattleLcdLayout.LeftX + 30));
            Assert.That(hoodNorm + 1 + 22, Is.LessThan(BattleLcdLayout.HandX0));
            Assert.That(hoodLs + 1 + 22, Is.LessThan(BattleLcdLayout.HandX0));

            // ジャスト防御発光時は HP 外周アウトラインが暗縁から夜明け黄金へ変化する
            var kpOff = new KitPix(100, 48);
            var kpOn  = new KitPix(100, 48);
            Game2DGaugeArt.DrawHpHousing(new Game2DGaugeArt.PixTarget(kpOff), 6, 4, BattleLcdLayout.LeftW, 45, 60, false, out _, out _, out _, 0f, 0f);
            Game2DGaugeArt.DrawHpHousing(new Game2DGaugeArt.PixTarget(kpOn),  6, 4, BattleLcdLayout.LeftW, 45, 60, false, out _, out _, out _, 1f, 0.2f);
            // 上端リム (y=4, x=6+5=11) は通常時 Edge 暗縁、ジャスト防御時は白金/黄金へ発光
            var cOff = kpOff.px[(48 - 1 - 4) * 100 + 11];
            var cOn  = kpOn.px[(48 - 1 - 4) * 100 + 11];
            Assert.That(cOff.r, Is.LessThan(30));
            Assert.That(cOn.r, Is.GreaterThan(220));
            Assert.That(cOn.g, Is.GreaterThan(180));

            // コンパス減衰ばね収束
            Assert.That(Game2DMapInstruments.DampedSpringAngle(0f, -45f, 0f), Is.EqualTo(0f));
            Assert.That(Game2DMapInstruments.DampedSpringAngle(0f, -45f, 1f), Is.EqualTo(-45f));
        }
    }
}
