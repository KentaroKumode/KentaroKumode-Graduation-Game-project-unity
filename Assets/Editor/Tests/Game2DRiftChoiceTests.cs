#if UNITY_EDITOR
using NUnit.Framework;
using UI.Game2D;
using UnityEngine;

namespace AutoTest.EditorTests
{
    /// <summary>
    /// Issue #66: エンディング分岐「裂け目の前」(RiftChoice) の黒銀イベントフォーマット・END4 星十字背景・分岐コールバック回帰テスト。
    /// </summary>
    [TestFixture]
    public sealed class Game2DRiftChoiceTests
    {
        [Test]
        public void PopulateRiftChoiceView_ConfiguresVoidPaletteCrossBackdropAndTwoChoices()
        {
            bool? chosenLeaveOpen = null;
            var v = new EventScreenView();
            Game2DPhaseScreens.PopulateRiftChoiceView(v, leaveOpen => chosenLeaveOpen = leaveOpen);

            Assert.That(v.voidPalette, Is.True);
            Assert.That(v.backdrop, Is.EqualTo("EndingArt/cross"));
            Assert.That(v.title, Is.EqualTo("裂け目の前"));
            Assert.That(v.bar, Is.Null, "最終選択では道中ステータス帯を出さない");
            Assert.That(v.onBag, Is.Null, "最終選択では持ち物ボタンを出さない");
            Assert.That(v.onStatus, Is.Null, "最終選択ではステータスボタンを出さない");
            Assert.That(v.choices, Is.Not.Null);
            Assert.That(v.choices.Count, Is.EqualTo(2));
            Assert.That(v.choices[0].name, Is.EqualTo("裂け目を閉じる"));
            Assert.That(v.choices[1].name, Is.EqualTo("裂け目を閉じない"));
            Assert.That(v.choices[0].note, Is.EqualTo("結末を決める"));
            Assert.That(v.choices[1].note, Is.EqualTo("結末を決める"));
            Assert.That(v.choiceColWidth, Is.GreaterThan(0).And.LessThan(EventLayout.ColW), "選択肢列を縮小して背景を広く見せること");
            Assert.That(string.Join("\n", v.lines), Does.Not.Contain("選んだ道で結末が決まる"));
            Assert.That(v.buttons.Count, Is.EqualTo(1));
            Assert.That(v.buttons[0].label, Is.EqualTo("決める"));

            // 選択肢 0 = 閉じる (leaveOpen = false), 選択肢 1 = 閉じない (leaveOpen = true)
            v.onAction("pick", 0);
            Assert.That(chosenLeaveOpen, Is.False);
            v.onAction("pick", 1);
            Assert.That(chosenLeaveOpen, Is.True);
        }

        [Test]
        public void RiftChoiceView_Draws480x270WithCrossStarAndVoidSilverPalette()
        {
            var v = new EventScreenView();
            Game2DPhaseScreens.PopulateRiftChoiceView(v, _ => { });
            v.ResetSelection(0);

            var pix = new KitPix(Game2DLayout.Width, Game2DLayout.Height);
            v.Draw(pix, new RectInt(0, 0, Game2DLayout.Width, Game2DLayout.Height), 0);

            // END4 スチル原寸全面表示（オフセットなし・画面中央 240,135）に星十字の光が描かれていること
            Assert.That(v.backdropOffset, Is.EqualTo(Vector2Int.zero));
            var starPx = pix.px[(Game2DLayout.Height - 1 - 135) * Game2DLayout.Width + 240];
            Assert.That(starPx.a, Is.EqualTo(255));
            Assert.That(starPx.b, Is.GreaterThan(180), "星十字の中心が明るく描画されること");

            // 下部ヘアライン (x=200, y=EventLayout.PlateY) が黒銀パレット（青味・銀色: B >= R）であること
            var rulePx = pix.px[(Game2DLayout.Height - 1 - EventLayout.PlateY) * Game2DLayout.Width + 200];
            Assert.That(rulePx.b, Is.GreaterThanOrEqualTo(rulePx.r), "黒銀パレットのヘアラインが茶真鍮ではなく銀系であること");
        }
    }
}
#endif
