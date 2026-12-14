#if UNITY_EDITOR
using MetaProgression;
using NUnit.Framework;
using UI.Game2D;
using UnityEngine;

namespace AutoTest.EditorTests
{
    /// <summary>
    /// Issue #65: 挑戦難易度選択 (<see cref="ChallengeBoardView"/>・480×270 決定論 2D 平面 UI) の EditMode テスト。
    /// 全 11 段階 (Lv.0..10) × アニメフレームの無例外描画、実データ準拠の枚数・Tier 内訳 (C-1 回帰防止)、ロック境界クランプ、入力遷移を検証する。
    /// </summary>
    [TestFixture]
    public sealed class ChallengeBoardViewTests
    {
        [Test]
        public void Draw_RendersCleanlyAcrossAll11LevelsAndAnimationTicks()
        {
            Assert.That(ChallengeBoardView.W, Is.EqualTo(Game2DLayout.Width));
            Assert.That(ChallengeBoardView.H, Is.EqualTo(Game2DLayout.Height));
            Assert.That(ChallengeBoardView.GradeNames.Length, Is.EqualTo(ChallengeCards.MaxDifficulty + 1));

            var st = new MetaProgressState { challengeBest = 9, challengeDifficulty = 0 };
            var view = new ChallengeBoardView { StateOverride = st };
            var pix = new KitPix(ChallengeBoardView.W, ChallengeBoardView.H);
            var area = new RectInt(0, 0, ChallengeBoardView.W, ChallengeBoardView.H);
            int[] ticks = { 0, 1, 8, 16, 30, 45, 60 };

            for (int d = 0; d <= ChallengeCards.MaxDifficulty; d++)
            {
                st.challengeDifficulty = d;
                for (int ti = 0; ti < ticks.Length; ti++)
                {
                    bool wantsLive = false;
                    Assert.DoesNotThrow(() =>
                    {
                        wantsLive = view.Draw(pix, area, ticks[ti]);
                        view.DrawOverlay(pix);
                    }, $"Lv.{d} tick={ticks[ti]}");

                    Assert.That(wantsLive, Is.EqualTo(d >= 4), $"Lv.{d} 静止時のライブ更新要求");
                    Assert.That(pix.px[0].a, Is.EqualTo(255), $"Lv.{d} 端ピクセル不透明");
                    Assert.That(pix.px[pix.px.Length - 1].a, Is.EqualTo(255), $"Lv.{d} 反対端ピクセル不透明");
                }
            }
        }

        [Test]
        public void ScheduleAndSummary_AccurateCardCountAndTiers_All11Levels()
        {
            int[] expectedCounts = { 0, 1, 3, 5, 5, 5, 5, 5, 5, 5, 5 };
            string[] expectedSummaries =
            {
                "試練カードを引かない",
                "試練 1枚（I×1）",
                "試練 3枚（I×3）",
                "試練 5枚（I×5）",
                "試練 5枚（I×3・II×2）",
                "試練 5枚（I×2・II×3）",
                "試練 5枚（I×2・II×2・III×1）",
                "試練 5枚（I×1・II×3・III×1）",
                "試練 5枚（I×1・II×2・III×2）",
                "試練 5枚（II×2・III×3）",
                "試練 5枚（II×2・III×2・大罪×1）",
            };

            for (int d = 0; d <= ChallengeCards.MaxDifficulty; d++)
            {
                Assert.That(ChallengeBoardView.CardCount(d), Is.EqualTo(expectedCounts[d]), $"Lv.{d} 枚数 (C-1 回帰防止)");
                Assert.That(ChallengeBoardView.FormatTierSummary(d), Is.EqualTo(expectedSummaries[d]), $"Lv.{d} 内訳文");

                string diff = ChallengeBoardView.FormatDiffSummary(d, out _);
                Assert.That(diff, Is.Not.Null.And.Not.Empty, $"Lv.{d} 差分文");
            }

            Assert.That(ChallengeBoardView.FormatDiffSummary(0, out _), Is.EqualTo("基準設定"));
            Assert.That(ChallengeBoardView.FormatDiffSummary(10, out _), Does.Contain("大罪"));

            var lv10Tiers = ChallengeBoardView.SlotTiers(10);
            Assert.That(lv10Tiers, Is.EqualTo(new[] { 2, 2, 3, 3, ChallengeCards.SinTier }));
            Assert.That(lv10Tiers[4], Is.EqualTo(ChallengeCards.SinTier), "Lv.10 の 4→5 スロットは七つの大罪 (SinTier)");
        }

        [Test]
        public void LockedLevels_ClampedAndPersistedCleanly()
        {
            var st = new MetaProgressState { challengeBest = 5, challengeDifficulty = 3 };
            int saveCount = 0;
            string lastErr = null;
            var view = new ChallengeBoardView
            {
                StateOverride = st,
                OnSaveOverride = () => saveCount++,
                onError = msg => lastErr = msg,
            };

            Assert.That(ChallengeBoardView.MaxSelectable(st), Is.EqualTo(6));

            // 0..6 はすべて選択可能かつ即時保存される
            for (int lv = 0; lv <= 6; lv++)
            {
                lastErr = null;
                if (lv == st.challengeDifficulty) continue;
                int beforeSaves = saveCount;
                Assert.That(view.TrySelectLevel(lv), Is.True, $"Lv.{lv} は選択可能");
                Assert.That(st.challengeDifficulty, Is.EqualTo(lv));
                Assert.That(saveCount, Is.EqualTo(beforeSaves + 1));
                Assert.That(lastErr, Is.Null);
            }

            // 7..10 はロック拒否・現在値 (6) を壊さない・エラー通知が出る
            Assert.That(st.challengeDifficulty, Is.EqualTo(6));
            int savesAtCap = saveCount;
            for (int locked = 7; locked <= 10; locked++)
            {
                lastErr = null;
                Assert.That(view.TrySelectLevel(locked), Is.False, $"Lv.{locked} は best=5 で拒否される");
                Assert.That(st.challengeDifficulty, Is.EqualTo(6), $"Lv.{locked} 拒否後も選択値が 6 のまま");
                Assert.That(saveCount, Is.EqualTo(savesAtCap));
                Assert.That(lastErr, Is.EqualTo($"難易度 {locked} は、 {locked - 1} を踏破すると選べる"));
            }

            // 範囲外の破損セーブ値も安全にクランプされる
            st.challengeDifficulty = 9;
            Assert.That(ChallengeBoardView.ClampedDifficulty(st), Is.EqualTo(6));
        }

        [Test]
        public void PointerNavigation_TabConfirmBackAndCloseFireCallbacks()
        {
            var st = new MetaProgressState { challengeBest = 5, challengeDifficulty = 2 };
            int backCalls = 0, closeCalls = 0, saveCalls = 0;
            var view = new ChallengeBoardView
            {
                StateOverride = st,
                OnSaveOverride = () => saveCalls++,
                onBack = () => backCalls++,
                onClose = () => closeCalls++,
            };

            // [整備盤] タブ (19..75, 8..25)
            Assert.That(view.Pointer(new Vector2(40f, 16f), true, true), Is.True);
            Assert.That(backCalls, Is.EqualTo(1));

            // [整備へ戻る] ボタン (104..178, 242..261)
            Assert.That(view.Pointer(new Vector2(140f, 250f), true, true), Is.True);
            Assert.That(backCalls, Is.EqualTo(2));

            // [この難易度で確定] ボタン (366..469, 242..261)
            Assert.That(view.Pointer(new Vector2(410f, 250f), true, true), Is.True);
            Assert.That(backCalls, Is.EqualTo(3));
            Assert.That(saveCalls, Is.GreaterThanOrEqualTo(1));

            // [ESC 閉じる] ボタン (391..463, 8..25)
            Assert.That(view.Pointer(new Vector2(420f, 16f), true, true), Is.True);
            Assert.That(closeCalls, Is.EqualTo(1));
        }

        [Test]
        public void TransitionToLv10_AnimActiveAndSinFlashRenderCleanly()
        {
            var st = new MetaProgressState { challengeBest = 9, challengeDifficulty = 9 };
            var view = new ChallengeBoardView { StateOverride = st, OnSaveOverride = () => { } };
            var pix = new KitPix(ChallengeBoardView.W, ChallengeBoardView.H);
            var area = new RectInt(0, 0, ChallengeBoardView.W, ChallengeBoardView.H);

            Assert.That(view.TrySelectLevel(10), Is.True);
            Assert.That(st.challengeDifficulty, Is.EqualTo(10));

            bool live = false;
            Assert.DoesNotThrow(() =>
            {
                live = view.Draw(pix, area, 0);
                view.Draw(pix, area, 12);
                view.DrawOverlay(pix);
            });
            Assert.That(live, Is.True);
        }
    }
}
#endif
