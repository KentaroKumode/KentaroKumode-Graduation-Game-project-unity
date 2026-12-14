#if UNITY_EDITOR
using System.Collections.Generic;
using CombatSystem;
using GameLoop;
using NUnit.Framework;
using UI.Game2D;
using UnityEngine;

namespace AutoTest.EditorTests
{
    /// <summary>
    /// 山札一覧・除去・強化ビュー（<see cref="TerminalDeckView"/>）および共有戦闘手札描画（<see cref="BattleCardVisual"/>）の EditMode テスト。
    /// 重複束ね・定義順維持・種別フィルタタブ・5 モード無例外描画（空山札 / 16 枚超スクロール / 強化 2 段階プレビュー &amp; 選び直す）・
    /// 新特性バッジ（<c>ui_card_exile</c> / <c>ui_card_pin</c>）読込・強化後数値トークン差分抽出を検証する。
    /// </summary>
    [TestFixture]
    public sealed class TerminalDeckViewTests
    {
        private static RunState MakeRun(params string[] cards)
        {
            var run = new RunState
            {
                coins = 120,
                weaponMaterials = 6,
                terminalDeck = new List<string>(cards),
            };
            return run;
        }

        [Test]
        public void Grouping_MergesDuplicates_PreservesDefinitionOrder_UnknownTail_AndFiltersTabs()
        {
            // わざとバラバラの順序 + 重複 + 未知の旧セーブ ID を混ぜて渡す
            var run = MakeRun(
                "未知の旧カードB",
                TerminalIds.Detonator,      // 使い捨て・攻撃
                TerminalIds.Attack,         // 基本・攻撃 (1)
                TerminalIds.Gear,           // 常設・補助
                TerminalIds.Insulator,      // コモン・防御 (1)
                TerminalIds.Attack,         // 基本・攻撃 (2)
                TerminalIds.Block,          // 基本・防御
                "未知の旧カードA",
                TerminalIds.Insulator,      // コモン・防御 (2)
                TerminalIds.Attack,         // 基本・攻撃 (3)
                TerminalIds.Charge          // 基本・補助
            );

            var groups = TerminalDeckView.BuildGroups(run, TerminalDeckView.Mode.View);

            // 定義順 (基本: 攻撃→防御→充電 → コモン: 二重障壁 → 使い捨て: 火薬樽 → 共通: 歯車の軸) + 未知 ID は出現順で末尾
            Assert.That(groups.Count, Is.EqualTo(8));
            Assert.That(groups[0].id, Is.EqualTo(TerminalIds.Attack));
            Assert.That(groups[0].count, Is.EqualTo(3));
            Assert.That(groups[1].id, Is.EqualTo(TerminalIds.Block));
            Assert.That(groups[1].count, Is.EqualTo(1));
            Assert.That(groups[2].id, Is.EqualTo(TerminalIds.Charge));
            Assert.That(groups[2].count, Is.EqualTo(1));
            Assert.That(groups[3].id, Is.EqualTo(TerminalIds.Insulator));
            Assert.That(groups[3].count, Is.EqualTo(2));
            Assert.That(groups[4].id, Is.EqualTo(TerminalIds.Detonator));
            Assert.That(groups[5].id, Is.EqualTo(TerminalIds.Gear));
            Assert.That(groups[6].id, Is.EqualTo("未知の旧カードB"));
            Assert.That(groups[7].id, Is.EqualTo("未知の旧カードA"));

            // 種別タブ切替 (全部 / 攻撃 / 防御 / 補助) とタブ枚数集計
            var view = new TerminalDeckView();
            view.Configure(run, TerminalDeckView.Mode.View);

            Assert.That(view.TabCardCount(0), Is.EqualTo(11), "全部 = 合計枚数");
            Assert.That(view.TabCardCount(1), Is.EqualTo(4), "攻撃 = 攻撃×3 + 火薬樽×1");
            Assert.That(view.TabCardCount(2), Is.EqualTo(3), "防御 = 防御×1 + 二重障壁×2");
            Assert.That(view.TabCardCount(3), Is.EqualTo(4), "補助 = 充電×1 + 歯車の軸×1 + 未知2");

            view.SetKindTab(1); // 攻撃
            Assert.That(view.FilteredGroups.Count, Is.EqualTo(2));
            Assert.That(view.FilteredGroups[0].id, Is.EqualTo(TerminalIds.Attack));
            Assert.That(view.FilteredGroups[1].id, Is.EqualTo(TerminalIds.Detonator));

            view.SetKindTab(2); // 防御
            Assert.That(view.FilteredGroups.Count, Is.EqualTo(2));
            Assert.That(view.FilteredGroups[0].id, Is.EqualTo(TerminalIds.Block));
            Assert.That(view.FilteredGroups[1].id, Is.EqualTo(TerminalIds.Insulator));

            view.SetKindTab(3); // 補助
            Assert.That(view.FilteredGroups.Count, Is.EqualTo(4));
            Assert.That(view.FilteredGroups[0].id, Is.EqualTo(TerminalIds.Charge));

            view.SetKindTab(0); // 全部へ戻す
            Assert.That(view.FilteredGroups.Count, Is.EqualTo(8));
        }

        [Test]
        public void All5Modes_Empty_Over16Scroll_AndUpgrade2StepPreview_DrawWithoutException()
        {
            var pix = new KitPix(TerminalDeckView.W, TerminalDeckView.H);
            var area = new RectInt(0, 0, TerminalDeckView.W, TerminalDeckView.H);
            var view = new TerminalDeckView();

            // 1) 空山札: 全 5 モードで無例外描画
            var emptyRun = MakeRun();
            foreach (TerminalDeckView.Mode m in System.Enum.GetValues(typeof(TerminalDeckView.Mode)))
            {
                view.ResetView();
                view.Configure(emptyRun, m, cost: m == TerminalDeckView.Mode.ShopRemove ? 75 : m == TerminalDeckView.Mode.RestUpgrade ? 4 : 0);
                Assert.DoesNotThrow(() =>
                {
                    view.Draw(pix, area, 0);
                    view.DrawOverlay(pix);
                }, $"Empty deck mode={m}");
                Assert.That(pix.px[0].a, Is.EqualTo(255), $"Opaque corner mode={m}");
            }

            // 2) 16 枚超 (14 種類 / 18 枚・強化済・レア・2口・使い捨て・常設・充電コスト混在) で全 5 モード描画 + スクロール
            var richRun = MakeRun(
                TerminalIds.Attack, TerminalIds.Attack, TerminalIds.Attack,
                TerminalIds.Block, TerminalIds.Charge,
                TerminalIds.Upgraded(TerminalIds.Igniter),
                TerminalIds.Igniter,
                TerminalIds.Twin, TerminalIds.Twin,
                TerminalIds.Fuse, TerminalIds.Insulator, TerminalIds.Insulator,
                TerminalIds.Doubler, TerminalIds.Detonator, TerminalIds.Gear,
                TerminalIds.DischargeTube, TerminalIds.Parry, TerminalIds.Switchboard
            );

            foreach (TerminalDeckView.Mode m in System.Enum.GetValues(typeof(TerminalDeckView.Mode)))
            {
                view.ResetView();
                int cost = m == TerminalDeckView.Mode.ShopRemove ? 75 : m == TerminalDeckView.Mode.RestUpgrade ? 4 : 0;
                view.Configure(richRun, m, cost);
                Assert.DoesNotThrow(() =>
                {
                    view.Draw(pix, area, 0);
                    view.DrawOverlay(pix);
                }, $"Rich deck mode={m}");

                // 11 種以上なのでスクロール可能 (ホイール下で次段へ進む)
                if (view.FilteredGroups.Count > TerminalDeckView.PageSize)
                {
                    var prevWheel = TerminalDeckView.Wheel;
                    try
                    {
                        TerminalDeckView.Wheel = () => -1f;
                        bool scrolled = view.Pointer(new Vector2(200f, 100f), inside: true, click: false);
                        Assert.That(scrolled, Is.True, $"Wheel scroll down mode={m}");
                        Assert.That(view.ScrollRow, Is.EqualTo(1), $"ScrollRow==1 mode={m}");
                        Assert.DoesNotThrow(() => view.Draw(pix, area, 0), $"Scrolled draw mode={m}");
                    }
                    finally
                    {
                        TerminalDeckView.Wheel = prevWheel;
                    }
                }
            }

            // 3) RestUpgrade: 強化不可カード (残響・既に強化済の牽制＋) は除外され、2 段階プレビュー & 選び直す遷移が正常に動く
            view.ResetView();
            view.Configure(richRun, TerminalDeckView.Mode.RestUpgrade, cost: 4);
            foreach (var g in view.AllGroups)
                Assert.That(TerminalCards.CanUpgrade(g.id), Is.True, $"RestUpgrade must only list upgradable cards: {g.id}");

            // 牽制を選択して 2 段階目プレビューへ入る
            int igniterIdx = -1;
            for (int i = 0; i < view.FilteredGroups.Count; i++)
                if (view.FilteredGroups[i].id == TerminalIds.Igniter) { igniterIdx = i; break; }
            Assert.That(igniterIdx, Is.GreaterThanOrEqualTo(0));

            // キーボードで選択を牽制まで進める代わりに、プレビュー遷移テスト用に単純デッキでも確認
            var upRun = MakeRun(TerminalIds.Igniter, TerminalIds.Gear, TerminalIds.CommandArrow);
            view.ResetView();
            view.Configure(upRun, TerminalDeckView.Mode.RestUpgrade, cost: 4);
            Assert.That(view.IsPreviewingUpgrade, Is.False);
            Assert.That(view.EnterUpgradePreview(), Is.True);
            Assert.That(view.IsPreviewingUpgrade, Is.True);
            Assert.DoesNotThrow(() =>
            {
                view.Draw(pix, area, 0);
                view.DrawOverlay(pix);
            }, "Upgrade preview draw (牽制 → 牽制＋)");

            // [選び直す] ボタンクリックでグリッドへ戻る
            bool returned = view.Pointer(new Vector2(160f, 250f), inside: true, click: true);
            Assert.That(returned, Is.True);
            Assert.That(view.IsPreviewingUpgrade, Is.False, "選び直す returns to grid");
            Assert.DoesNotThrow(() => view.Draw(pix, area, 0));

            // 長文カード (歯車の軸・号令の一矢) でも強化プレビューが例外なく描画できる
            var prevKey = TerminalDeckView.KeyDown;
            try
            {
                TerminalDeckView.KeyDown = k => k == KeyCode.RightArrow;
                Assert.That(view.Keys(), Is.True); // -> Gear
                Assert.That(view.SelectedGroup.id, Is.EqualTo(TerminalIds.Gear));
                Assert.That(view.EnterUpgradePreview(), Is.True);
                Assert.DoesNotThrow(() => { view.Draw(pix, area, 0); view.DrawOverlay(pix); }, "Long desc preview (歯車の軸)");
                view.ExitUpgradePreview();

                Assert.That(view.Keys(), Is.True); // -> CommandArrow
                Assert.That(view.SelectedGroup.id, Is.EqualTo(TerminalIds.CommandArrow));
                Assert.That(view.EnterUpgradePreview(), Is.True);
                Assert.DoesNotThrow(() => { view.Draw(pix, area, 0); view.DrawOverlay(pix); }, "Long desc preview (号令の一矢)");
            }
            finally
            {
                TerminalDeckView.KeyDown = prevKey;
            }
        }

        [Test]
        public void NewCardTraitBadges_LoadViaGame2DKitUiIcon_WithExpectedFlatPalette()
        {
            var exile = Game2DKit.UiIcon("card_exile");
            Assert.That(exile, Is.Not.Null, "ui_card_exile.png.bytes must load via Game2DKit.UiIcon(\"card_exile\")");
            Assert.That(exile.w, Is.EqualTo(10));
            Assert.That(exile.h, Is.EqualTo(11));

            var pin = Game2DKit.UiIcon("card_pin");
            Assert.That(pin, Is.Not.Null, "ui_card_pin.png.bytes must load via Game2DKit.UiIcon(\"card_pin\")");
            Assert.That(pin.w, Is.EqualTo(9));
            Assert.That(pin.h, Is.EqualTo(11));

            var bolt = Game2DKit.UiIcon("bolt");
            Assert.That(bolt, Is.Not.Null, "ui_bolt.png.bytes must load via Game2DKit.UiIcon(\"bolt\")");

            // 単色フラット＋1px 暗縁 (240) のみで構成されていることを確認 (余計な中間シェードが無いこと)
            AssertFlatOutlinedPalette(exile, new Color32(232, 128, 152, 255), new Color32(10, 8, 14, 240));
            AssertFlatOutlinedPalette(pin, new Color32(142, 218, 248, 255), new Color32(10, 8, 14, 240));
        }

        private static void AssertFlatOutlinedPalette(KitSrc src, Color32 fg, Color32 edge)
        {
            int fgCount = 0, edgeCount = 0;
            for (int i = 0; i < src.px.Length; i++)
            {
                var c = src.px[i];
                if (c.a == 0) continue;
                if (c.r == fg.r && c.g == fg.g && c.b == fg.b && c.a == fg.a) fgCount++;
                else if (c.r == edge.r && c.g == edge.g && c.b == edge.b && c.a == edge.a) edgeCount++;
                else Assert.Fail($"Unexpected pixel color ({c.r},{c.g},{c.b},{c.a}) in flat outlined badge");
            }
            Assert.That(fgCount, Is.GreaterThan(10));
            Assert.That(edgeCount, Is.GreaterThan(10));
        }

        [Test]
        public void UpgradeDeltaTokenExtraction_AccuratelyFindsChangedNumbers()
        {
            // 牽制 → 牽制＋: +10 → +12, +2 → +3
            var ignBefore = TerminalCards.Get(TerminalIds.Igniter);
            var ignAfter = TerminalCards.Get(TerminalIds.Upgraded(TerminalIds.Igniter));
            Assert.That(ignBefore, Is.Not.Null);
            Assert.That(ignAfter, Is.Not.Null);
            var ignTokens = TerminalDeckView.ExtractUpgradeDeltaTokens(ignBefore.description, ignAfter.description);
            Assert.That(ignTokens, Is.EqualTo(new[] { "+12", "+3" }));

            // 攻撃 → 攻撃＋: "出目を攻撃に。" → "出目 +1 を攻撃に。"
            var atkBefore = TerminalCards.Get(TerminalIds.Attack);
            var atkAfter = TerminalCards.Get(TerminalIds.Upgraded(TerminalIds.Attack));
            var atkTokens = TerminalDeckView.ExtractUpgradeDeltaTokens(atkBefore.description, atkAfter.description);
            Assert.That(atkTokens, Is.EqualTo(new[] { "+1" }));

            // 諸刃の剣 → 諸刃の剣＋: HP 2→1, ×12→×15
            var dwBefore = TerminalCards.Get(TerminalIds.Deathwish);
            var dwAfter = TerminalCards.Get(TerminalIds.Upgraded(TerminalIds.Deathwish));
            var dwTokens = TerminalDeckView.ExtractUpgradeDeltaTokens(dwBefore.description, dwAfter.description);
            Assert.That(dwTokens, Is.EqualTo(new[] { "1", "×15" }));

            // 重装突撃 → 重装突撃＋: 75% → 100% (末尾の 25% は不変なので含まれない)
            var spBefore = TerminalCards.Get(TerminalIds.ShieldPush);
            var spAfter = TerminalCards.Get(TerminalIds.Upgraded(TerminalIds.ShieldPush));
            var spTokens = TerminalDeckView.ExtractUpgradeDeltaTokens(spBefore.description, spAfter.description);
            Assert.That(spTokens, Is.EqualTo(new[] { "100%" }));

            // 強化後ハイライトマスクでも +12 と +3 の文字位置だけが立っていること
            var mask = TerminalDeckView.BuildUpgradeHighlightMask(ignBefore.description, ignAfter.description);
            Assert.That(mask.Length, Is.EqualTo(ignAfter.description.Length));
            int p12 = ignAfter.description.IndexOf("+12");
            int p3 = ignAfter.description.IndexOf("+3");
            Assert.That(p12, Is.GreaterThanOrEqualTo(0));
            Assert.That(p3, Is.GreaterThanOrEqualTo(0));
            Assert.That(mask[p12], Is.True);
            Assert.That(mask[p12 + 1], Is.True);
            Assert.That(mask[p12 + 2], Is.True);
            Assert.That(mask[p3], Is.True);
            Assert.That(mask[p3 + 1], Is.True);
            Assert.That(mask[0], Is.False, "未変化の「攻」は強調されない");
        }

        [Test]
        public void UpgradedCard_PreservesNormalMetalSockets_AndHighlightsOnlyOuterRimNameAndChangedCond()
        {
            var ignUp = TerminalCards.Get(TerminalIds.Upgraded(TerminalIds.Igniter));
            Assert.That(ignUp, Is.Not.Null);

            const int pad = 6;
            var pix = new KitPix(BattleLcdLayout.CardW + pad * 2, BattleLcdLayout.CardH + pad * 2);
            BattleCardVisual.DrawUnwiredCard(
                pix, pad, pad, ignUp,
                isFocus: false,
                castDropShadow: false,
                outerHighlight: BattleCardVisual.UpGreen,
                nameColOverride: BattleCardVisual.UpGreen,
                condColOverride: BattleCardVisual.UpGreenHi);

            Color32 At(int x, int y) => pix.px[(pix.h - 1 - y) * pix.w + x];

            // 1) 外周アウトラインは翡翠緑
            var outer = At(pad + 10, pad - 1);
            Assert.That(outer, Is.EqualTo(BattleCardVisual.UpGreen), "外周アウトラインは緑強調");

            // 2) ソケット枠下辺と左上爪は通常 Attack メタルのまま (緑着色しない)
            int sx = pad + BattleLcdLayout.SockXOf(0, 1);
            int sy = pad + BattleLcdLayout.SockY;
            var sockBotRim = At(sx + 4, sy + BattleLcdLayout.SockSize - 1);
            Assert.That(sockBotRim, Is.EqualTo(BattleCardVisual.CardPalAttack.hi), "ソケット下辺は通常攻撃メタルのまま");
            Assert.That(sockBotRim, Is.Not.EqualTo(BattleCardVisual.UpGreen));

            var clawGlint = At(sx - 1, sy - 1);
            var expectedGl = Game2DTerminalLook.Mix(BattleCardVisual.CardPalAttack.hi, BattleCardVisual.Bone, 0.35f);
            Assert.That(clawGlint, Is.EqualTo(expectedGl), "ソケット爪も通常攻撃メタルのまま");
        }
    }
}
#endif
