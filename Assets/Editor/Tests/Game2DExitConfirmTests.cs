#if UNITY_EDITOR
using MapSystem.FreeMove;
using NUnit.Framework;
using UI.Game2D;
using UnityEngine;

namespace AutoTest.EditorTests
{
    /// <summary>
    /// Issue #59: 終点進入確認の分岐（序層スキップ / 通常層共通モーダル / ヴェスカ専用画面）と描画・操作回帰テスト。
    /// </summary>
    [TestFixture]
    public sealed class Game2DExitConfirmTests
    {
        [Test]
        public void ClassifyExitConfirm_MatchesFloorPlanStructure()
        {
            Assert.That(Game2DNavExtras.ClassifyExitConfirm(FloorPlan.FarmFloor),
                Is.EqualTo(Game2DNavExtras.ExitConfirmKind.Skip),
                "序層（深さ 0）は一本道のため確認モーダルを省く");

            int[] normalDepths = { 1, 3, 5, 6 };
            foreach (int d in normalDepths)
            {
                Assert.That(Game2DNavExtras.ClassifyExitConfirm(d),
                    Is.EqualTo(Game2DNavExtras.ExitConfirmKind.NormalBoss),
                    $"通常層 depth={d} は共通ボス確認モーダルを使う");
            }

            Assert.That(Game2DNavExtras.ClassifyExitConfirm(FloorPlan.LastFloor),
                Is.EqualTo(Game2DNavExtras.ExitConfirmKind.Vesca),
                "第 5 層終端（深さ 7・ヴェスカ直前）は固有確認画面を使う");
        }

        [Test]
        public void BuildNormalExitDef_UsesUpdatedCopyAndActions()
        {
            bool went = false, cancelled = false;
            var def = Game2DNavExtras.BuildNormalExitDef(54, 65, 18, 30,
                onGo: () => went = true,
                onCancel: () => cancelled = true);

            Assert.That(def.id, Is.EqualTo("exit_jp"));
            Assert.That(def.jp, Is.True);
            Assert.That(def.plate, Is.True);
            Assert.That(def.bare, Is.False);
            Assert.That(def.title, Is.EqualTo("層の主の前"));
            Assert.That(def.sub, Is.EqualTo("HP 54/65  物資 18/30"));
            Assert.That(def.body, Does.Contain("退路のないボス戦"));
            Assert.That(def.body, Does.Not.Contain("残りの点"));
            Assert.That(def.buttons.Count, Is.EqualTo(2));
            Assert.That(def.buttons[0].label, Is.EqualTo("挑む"));
            Assert.That(def.buttons[0].primary, Is.True);
            Assert.That(def.buttons[1].label, Is.EqualTo("戻る"));
            Assert.That(def.buttons[1].primary, Is.False);

            def.onAction("close", 0);
            Assert.That(cancelled, Is.True);
            Assert.That(went, Is.False);

            def.onAction("go", 0);
            Assert.That(went, Is.True);
        }

        [Test]
        public void BuildVescaExitDef_UsesBespokeCanvasAndHpOnly()
        {
            bool went = false, cancelled = false;
            var def = Game2DNavExtras.BuildVescaExitDef(68, 82,
                onGo: () => went = true,
                onCancel: () => cancelled = true);

            Assert.That(def.id, Is.EqualTo("exit_vesca_jp"));
            Assert.That(def.jp, Is.True);
            Assert.That(def.bare, Is.True);
            Assert.That(def.w, Is.EqualTo(Game2DLayout.Width));
            Assert.That(def.h, Is.EqualTo(Game2DLayout.Height));
            Assert.That(def.canvas, Is.TypeOf<Game2DVescaConfirmView>());

            var view = (Game2DVescaConfirmView)def.canvas;
            Assert.That(Game2DVescaConfirmView.HeadlineText, Is.EqualTo("すべてを終わらせる時が来た"));
            Assert.That(Game2DVescaConfirmView.BuildHpLabel(view.playerHp, view.playerMaxHp), Is.EqualTo("HP 68/82"));

            // 実寸 480x270 へ描画して例外なし・枠なし全画面暗幕と星十字の描画を確認
            var pix = new KitPix(Game2DLayout.Width, Game2DLayout.Height);
            bool animated = view.Draw(pix, new RectInt(0, 0, Game2DLayout.Width, Game2DLayout.Height), 0);
            Assert.That(animated, Is.True);

            // 枠なし全画面の暗幕が不透明（背後地図・HUD の透過混入を遮断）
            var cornerPx = pix.px[(Game2DLayout.Height - 1 - 2) * Game2DLayout.Width + 2];
            Assert.That(cornerPx.a, Is.EqualTo(255));

            // 星十字の中心付近は明るく不透明に描画される (CrossY = 84)
            var crossCenter = pix.px[(Game2DLayout.Height - 1 - 84) * Game2DLayout.Width + 240];
            Assert.That(crossCenter.a, Is.EqualTo(255));
            Assert.That(crossCenter.b, Is.GreaterThan(180));

            // [まだ戻る] ボタン中央をクリック (btnY=206..228, rightX=249..357)
            view.Pointer(new Vector2(300f, 217f), true, true);
            Assert.That(cancelled, Is.True);
            Assert.That(went, Is.False);

            // [踏み込む] ボタン中央をクリック (btnY=206..228, leftX=123..231)
            view.Pointer(new Vector2(180f, 217f), true, true);
            Assert.That(went, Is.True);
        }
    }
}
#endif
