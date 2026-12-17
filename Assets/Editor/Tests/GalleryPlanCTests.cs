#if UNITY_EDITOR
using NUnit.Framework;
using UI.Game2D;
using UnityEngine;

namespace AutoTest.EditorTests
{
    /// <summary>
    /// ギャラリー／図鑑 案 C ハイブリッド (入口維持・品 A2・本/手引き C1・実績 C2) の描画・遷移検証テスト。
    /// </summary>
    [TestFixture]
    public sealed class GalleryPlanCTests
    {
        [Test]
        public void CellDimensions_AreExactIntegerMultiplesOfRarityFrame()
        {
            Assert.That(GalleryView.WeaponCell, Is.EqualTo(54));
            Assert.That(GalleryView.ItemCell, Is.EqualTo(36));
            Assert.That(GalleryView.WeaponCell % InventoryLayout.Cell, Is.EqualTo(0), "武器マスは 18×18 枠の厳密整数倍");
            Assert.That(GalleryView.ItemCell % InventoryLayout.Cell, Is.EqualTo(0), "秘宝・消耗品マスは 18×18 枠の厳密整数倍");
        }

        [Test]
        public void GalleryArt_AllPrimitivesRenderCleanly()
        {
            var pix = new KitPix(Game2DLayout.Width, Game2DLayout.Height);
            pix.Clear();

            var tabs = new RectInt[4];
            GalleryArt.DrawTopNavTabs(pix, 0, 1, "84/135", false, tabs, out var backR);
            for (int i = 0; i < 4; i++)
            {
                Assert.That(tabs[i].width, Is.GreaterThan(24), $"tab {i} width");
                Assert.That(tabs[i].height, Is.GreaterThanOrEqualTo(16), $"tab {i} height");
            }
            Assert.That(backR.width, Is.GreaterThan(40));

            GalleryArt.DrawWoodenCabinet(pix, 12, 26, 276, 232, GalleryArt.VelHi, GalleryArt.VelMid, GalleryArt.VelDk);
            GalleryArt.DrawParchmentCard(pix, 296, 28, 172, 230, pinned: true);
            GalleryArt.DrawParchmentDescToggle(pix, 400, 35, true, false, out var toggleR);
            Assert.That(toggleR.width, Is.EqualTo(58));

            // 深緑ビロード領域と羊皮紙領域の色差を検証
            var velPx = pix.px[(pix.h - 1 - 120) * pix.w + 140];
            var parchPx = pix.px[(pix.h - 1 - 120) * pix.w + 380];
            Assert.That(velPx.g, Is.GreaterThanOrEqualTo(velPx.r), "ビロードは暗緑系");
            Assert.That(parchPx.r, Is.GreaterThan(135), "羊皮紙は暖色古紙");

            // 見開き古書 + 封蝋 + めくりオーバーレイ
            GalleryArt.DrawOpenBookSpread(pix);
            GalleryArt.DrawFlipOverlay(pix, 0.5f, 1);
            GalleryArt.DrawWaxSeal(pix, 284, 74, 18, unlocked: true);
            GalleryArt.DrawAchPip(pix, 27, 42, got: true, hidden: false);
            GalleryArt.DrawAchPip(pix, 27, 60, got: false, hidden: true);
        }

        [Test]
        public void GalleryView_DrawsAllFivePages_AndCrossNavigatesViaTopTabs()
        {
            var view = new GalleryView();
            view.Reset();
            var pix = new KitPix(Game2DLayout.Width, Game2DLayout.Height);

            foreach (GalleryView.Page pg in new[]
            {
                GalleryView.Page.Entry,
                GalleryView.Page.Items,
                GalleryView.Page.Books,
                GalleryView.Page.Achievements,
                GalleryView.Page.Handbook,
            })
            {
                view.page = pg;
                Assert.DoesNotThrow(() => view.Draw(pix, 0), $"Draw failed on page {pg}");
            }

            // Items -> 上部タブ 3 (実績) をクリックして入口を経由せず直接遷移できること
            view.page = GalleryView.Page.Items;
            view.Draw(pix, 0);
            var tabs = new RectInt[4];
            GalleryArt.DrawTopNavTabs(pix, 0, -1, "", false, tabs, out var backR);
            var achTabCenter = new Vector2(tabs[2].x + tabs[2].width / 2f, tabs[2].y + tabs[2].height / 2f);
            bool changed = view.Pointer(achTabCenter, inside: true, click: true, wheel: 0f);
            Assert.That(changed, Is.True);
            Assert.That(view.page, Is.EqualTo(GalleryView.Page.Achievements));

            // 実績 -> 上部タブ 4 (手引き) へ直接遷移
            view.Draw(pix, 0);
            var hbTabCenter = new Vector2(tabs[3].x + tabs[3].width / 2f, tabs[3].y + tabs[3].height / 2f);
            view.Pointer(hbTabCenter, inside: true, click: true, wheel: 0f);
            Assert.That(view.page, Is.EqualTo(GalleryView.Page.Handbook));

            // 右上 [ESC] 入口へクリックで Entry へ戻る
            view.Draw(pix, 0);
            var backCenter = new Vector2(backR.x + backR.width / 2f, backR.y + backR.height / 2f);
            view.Pointer(backCenter, inside: true, click: true, wheel: 0f);
            Assert.That(view.page, Is.EqualTo(GalleryView.Page.Entry));
        }
    }
}
#endif
