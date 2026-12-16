#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using GameLoop;
using ItemSystem;
using ItemSystem.PassiveSkills;
using ItemSystem.Shop;
using NUnit.Framework;
using UI.Game2D;
using UI.Game2D.Battle;
using UnityEngine;

namespace Tests.EditMode
{
    public class ShopProvisionReworkTests
    {
        private GameObject _shopGo;
        private ShopManager _sm;

        [SetUp]
        public void SetUp()
        {
            _shopGo = new GameObject("TestShopManager");
            _sm = _shopGo.AddComponent<ShopManager>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_shopGo != null) Object.DestroyImmediate(_shopGo);
        }

        [Test]
        public void TryBuyProvisionPacks_ClampsToCapCoinsAndStock_AndPreservesSingleCompat()
        {
            int price = ShopManager.ProvisionPackPrice;
            Assert.That(price, Is.GreaterThan(0));

            var run = new RunState { coins = price * 20, provision = 4, provisionCap = 10 };
            int stock0 = _sm.ProvisionPacksLeft;

            // 4 包まとめ買い
            int b1 = _sm.TryBuyProvisionPacks(run, 4);
            Assert.That(b1, Is.EqualTo(4));
            Assert.That(run.provision, Is.EqualTo(8));
            Assert.That(run.coins, Is.EqualTo(price * 16));
            Assert.That(run.coinsSpent, Is.EqualTo(price * 4));
            Assert.That(_sm.ProvisionPacksLeft, Is.EqualTo(stock0 - 4));

            // 残り枠 2 に対して 10 包要求 → 2 包へクランプ
            int b2 = _sm.TryBuyProvisionPacks(run, 10);
            Assert.That(b2, Is.EqualTo(2));
            Assert.That(run.provision, Is.EqualTo(10));

            // 満タン時は 0 包・所持金不変
            int coinsAtFull = run.coins;
            Assert.That(_sm.TryBuyProvisionPacks(run, 3), Is.EqualTo(0));
            Assert.That(_sm.TryBuyProvisionPack(run), Is.False);
            Assert.That(run.coins, Is.EqualTo(coinsAtFull));

            // 所持金上限でクランプ (2 包分のみ所持)
            var poorRun = new RunState { coins = price * 2, provision = 1, provisionCap = 10 };
            Assert.That(_sm.TryBuyProvisionPacks(poorRun, 5), Is.EqualTo(2));
            Assert.That(poorRun.provision, Is.EqualTo(3));
            Assert.That(poorRun.coins, Is.EqualTo(0));

            // 単包互換ラッパー TryBuyProvisionPack
            var singleRun = new RunState { coins = price * 3, provision = 5, provisionCap = 10 };
            Assert.That(_sm.TryBuyProvisionPack(singleRun), Is.True);
            Assert.That(singleRun.provision, Is.EqualTo(6));
            Assert.That(singleRun.coins, Is.EqualTo(price * 2));
        }

        [Test]
        public void ComputeMaxProvisionBuy_RespectsAllBounds()
        {
            Assert.That(Game2DShopRefillFx.ComputeMaxProvisionBuy(4, 10, 2, 142, 60), Is.EqualTo(6));
            Assert.That(Game2DShopRefillFx.ComputeMaxProvisionBuy(4, 10, 2, 5, 60), Is.EqualTo(2));
            Assert.That(Game2DShopRefillFx.ComputeMaxProvisionBuy(4, 10, 2, 100, 3), Is.EqualTo(3));
            Assert.That(Game2DShopRefillFx.ComputeMaxProvisionBuy(10, 10, 2, 100, 60), Is.EqualTo(0));
            Assert.That(Game2DShopRefillFx.ComputeMaxProvisionBuy(4, 10, 2, 1, 60), Is.EqualTo(0));
            Assert.That(Game2DShopRefillFx.ComputeMaxProvisionBuy(4, 10, 2, 100, 0), Is.EqualTo(0));
        }

        [Test]
        public void HaggleRename_ReplacesRobberyLabelsWhileKeepingInternalAction()
        {
            string phaseSrc = File.ReadAllText("Assets/Scripts/UI/Game2D/Screens/Game2DPhaseScreens.cs");
            Assert.That(phaseSrc, Does.Contain("\"\\\"値段交渉\\\"\""));
            Assert.That(phaseSrc, Does.Contain("\"交渉実行\""));
            Assert.That(phaseSrc, Does.Contain("action = \"rob\""));
            Assert.That(phaseSrc, Does.Contain("action = \"open_sell\""));
            Assert.That(phaseSrc, Does.Contain("action = \"close_sell\""));
            Assert.That(phaseSrc, Does.Contain("TryBuyProvisionPacks"));
            Assert.That(phaseSrc, Does.Contain("PlayProvisionRefillFx"));
        }

        [Test]
        public void UserProvisionIcon_LoadsAs10x14AndPreservesDarkOutline()
        {
            var icon = Game2DKit.UiIcon("provision");
            Assert.That(icon, Is.Not.Null);
            Assert.That(icon.w, Is.EqualTo(10));
            Assert.That(icon.h, Is.EqualTo(14));
            // 上端 (2, 0) は (10, 8, 10) 暗縁、左上角 (0, 0) は透明
            Assert.That(icon.px[0].a, Is.EqualTo(0));
            var edge = icon.px[2];
            Assert.That(edge.a, Is.EqualTo(255));
            Assert.That(edge.r, Is.EqualTo(10));
            Assert.That(edge.g, Is.EqualTo(8));
            Assert.That(edge.b, Is.EqualTo(10));
        }

        [Test]
        public void SupplyLiquidBar_HasUnbrokenLiquidInteriorAndOuterBezelTicks()
        {
            var p = new KitPix(100, 20);
            Game2DLiquidHpBar.DrawSupplyLiquidBar1x(p, 10, 6, 77, 6, 1f, 10, 0f, false, 0.5f);

            // 中央行 (y=6+3=9) の 1/10 境界列に暗仕切り線 (r<40) が入っていないこと (連続液体)
            int tickX = 10 + Mathf.RoundToInt(77 * 5 / 10f);
            var midPx = p.px[(p.h - 1 - 9) * p.w + tickX];
            Assert.That(midPx.r, Is.GreaterThan(80), "液体内部に暗縦線が入ってはならない");

            // 上ベゼル (y=5) の中央 1/2 目盛りに真鍮刻み (r > 120) が入っていること
            var topBezelPx = p.px[(p.h - 1 - 5) * p.w + tickX];
            Assert.That(topBezelPx.r, Is.GreaterThan(120), "上ベゼルに刻印目盛りがあること");
        }

        [Test]
        public void BreathingLantern_BrightensNearLanternAndPreservesLowerDetailBay()
        {
            var pLow = new KitPix(480, 270);
            var pHigh = new KitPix(480, 270);
            var wood = new Color32(68, 48, 34, 255);
            pLow.Rect(0, 0, 480, 270, wood);
            pHigh.Rect(0, 0, 480, 270, wood);

            Game2DShopRefillFx.ApplyBreathingLantern2x2(pLow, 176, -1f);
            Game2DShopRefillFx.ApplyBreathingLantern2x2(pHigh, 176, +1f);

            // ランタン近傍 (70, 50) は吸気 (+1) の方が明らかに明るい
            int idxNear = (270 - 1 - 50) * 480 + 70;
            Assert.That(pHigh.px[idxNear].r, Is.GreaterThan(pLow.px[idxNear].r + 12));

            // 詳細ベイ領域 (y=200 >= 176) は一切変更されない
            int idxBay = (270 - 1 - 200) * 480 + 70;
            Assert.That(pHigh.px[idxBay], Is.EqualTo(wood));
            Assert.That(pLow.px[idxBay], Is.EqualTo(wood));
        }

        [Test]
        public void ShopView_SmokeDrawsAllModesAndRefillChoreography()
        {
            var pix = new KitPix(480, 270);
            var area = new RectInt(0, 0, 480, 270);
            var shop = new Game2DShopView
            {
                tab = Game2DShopView.TabShelf,
                coins = 142,
                provision = 4,
                provisionCap = 10,
                provisionUnitPrice = 2,
                provisionPacksLeft = 60,
                provisionQty = 4,
                deckCount = 8,
                kwLocked = true,
                kwLabel = "毒・出血・臨界・充電",
                kwTip = "出現ロック",
                lockedAxes = new List<string> { AxisRules.Poison, AxisRules.Bleed, AxisRules.Heat, AxisRules.Charge },
                merchantLine = "「……品物は揃っている」",
            };
            shop.shelfItems.Add(new Game2DShopView.ShelfEntry
            {
                col = 5, row = 1, actionId = Game2DShopView.ActionPack,
                name = "物資の包", kindLabel = "補給", groupLabel = "補給",
                badgeText = "残60包", priceText = "2G", detailPriceText = "2G", isSupply = true,
            });
            shop.buttons.Add(new Game2DShopView.ActionBtn { label = "店を出る", action = "leave", left = true });
            shop.buttons.Add(new Game2DShopView.ActionBtn { label = "売る", action = "open_sell", left = true });
            shop.buttons.Add(new Game2DShopView.ActionBtn { label = "\"値段交渉\"", action = "rob", left = true });
            shop.buttons.Add(new Game2DShopView.ActionBtn { label = "買う", action = "buy", primary = true, selValue = true });
            shop.ShowDetailFor(0);

            Assert.DoesNotThrow(() => { shop.Draw(pix, area, 0); shop.DrawOverlay(pix); });
            Assert.That(shop.KwFocusRect.HasValue, Is.True);
            Assert.That(shop.TabsFocusRect.HasValue, Is.True);
            Assert.That(shop.ProvisionQty, Is.EqualTo(4));

            // 高速補給演出の開始・進行・スキップ確認 (~0.80..1.25s)
            shop.PlayProvisionRefillFx(4, 8, 10, 142, 8, 4, 0);
            Assert.That(shop.RefillFx.Active, Is.True);
            Assert.That(shop.RefillFx.TotalDuration, Is.InRange(0.75f, 1.30f));
            Assert.That(shop.RefillFx.CanSkip, Is.False);
            shop.RefillFx.Step(0.05f);
            shop.RefillFx.Step(0.05f);
            shop.RefillFx.Step(0.05f);
            shop.RefillFx.Step(0.05f);
            Assert.That(shop.RefillFx.CanSkip, Is.True);
            Assert.DoesNotThrow(() => { shop.Draw(pix, area, 0); shop.DrawOverlay(pix); });
            shop.RefillFx.Skip();
            Assert.That(shop.RefillFx.Active, Is.False);

            // カード棚・売却の描画スモーク
            shop.BeginShelfPan(Game2DShopView.TabShelf, Game2DShopView.TabCards);
            shop.ResetForTab(Game2DShopView.TabCards);
            shop.cardItems.Add(new Game2DShopView.CardEntry
            {
                slotIndex = 0, kind = CombatSystem.TerminalKind.Block, id = "counter_guard",
                name = "後の先", kindLabel = "防御", priceText = "13G", desc = "防御する。",
            });
            Assert.DoesNotThrow(() => { shop.Draw(pix, area, 0); shop.DrawOverlay(pix); });

            shop.ResetForTab(Game2DShopView.TabSell);
            Assert.DoesNotThrow(() => { shop.Draw(pix, area, 0); shop.DrawOverlay(pix); });
            Assert.That(shop.TabsFocusRect.HasValue, Is.True);
        }
    }
}
#endif
