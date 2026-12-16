#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CombatSystem;
using GameLoop;
using MetaProgression;
using NUnit.Framework;
using UI.Game2D;
using UnityEngine;

namespace AutoTest.EditorTests
{
    /// <summary>
    /// チュートリアル・手引き・全画面スポットライト・用語辞書の再編検証テスト。
    /// </summary>
    [TestFixture]
    public sealed class TutorialReorgTests
    {
        [Test]
        public void FirstRunTutorial_ReturnsNull()
        {
            Assert.That(RunSpec.FirstRunTutorial(), Is.Null, "初回チュートリアルランは本戦統合により常に null を返す");
        }

        [Test]
        public void AllTutorialTopics_ExistInHandbookAndTable_AndTextIsUpToDate()
        {
            var topicFields = typeof(TutorialTopics)
                .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
                .Where(f => f.IsLiteral && !f.IsInitOnly && f.FieldType == typeof(string))
                .ToArray();

            Assert.That(topicFields.Length, Is.GreaterThanOrEqualTo(38), "TutorialTopics の節数 (逃げる撤去後 38 節)");

            var tableTopics = new HashSet<string>(Game2DTutorial.AllTableTopics());
            foreach (var f in topicFields)
            {
                string title = (string)f.GetRawConstantValue();
                Assert.That(title, Is.Not.Null.And.Not.Empty, f.Name);

                var entry = Game2DTutorialText.Find(title);
                Assert.That(entry, Is.Not.Null, $"Game2DTutorialText に「{title}」が存在しない");
                Assert.That(entry.body, Is.Not.Null.And.Not.Empty, $"「{title}」の本文が空");
                Assert.That(tableTopics.Contains(title), Is.True, $"Game2DTutorial.Table に「{title}」が存在しない");
            }

            // 新規追加節: イベントと賽
            var evDice = Game2DTutorialText.Find(TutorialTopics.EventDice);
            Assert.That(evDice, Is.Not.Null);
            Assert.That(evDice.body, Does.Contain("2 個"));

            // 旧仕様「充電で振り直し」の文言が残っていないこと
            string[] obsolete = { "充電で振り直", "充電を使って振り直", "充電を消費して振り直", "充電を払って振り直" };
            var rollEntry = Game2DTutorialText.Find(TutorialTopics.RollDice);
            var chargeEntry = Game2DTutorialText.Find(TutorialTopics.Charge);
            foreach (var bad in obsolete)
            {
                Assert.That(rollEntry.body, Does.Not.Contain(bad), $"ダイスを振るに旧文言「{bad}」が残存");
                Assert.That(chargeEntry.body, Does.Not.Contain(bad), $"充電に旧文言「{bad}」が残存");
            }
            Assert.That(rollEntry.body, Does.Contain("回数"));

            // 充電・援護と装填: 「こちら側」の不自然な表現を「このゲージに」へ統一済み
            var supportEntry = Game2DTutorialText.Find(TutorialTopics.Support);
            Assert.That(chargeEntry.body, Does.Contain("充電はこのゲージに蓄積する"));
            Assert.That(chargeEntry.body, Does.Not.Contain("こちら側"));
            Assert.That(supportEntry.body, Does.Contain("はこのゲージに貯まる弾薬で"));
            Assert.That(supportEntry.body, Does.Not.Contain("こちら側"));

            // 装備と強化: 5行動と強化素材の共用が記載されていること
            var equipEntry = Game2DTutorialText.Find(TutorialTopics.Equip);
            foreach (var act in new[] { "休む", "多めに休む", "鍛える", "山札から抜く", "カードを強化する", "強化素材" })
                Assert.That(equipEntry.body, Does.Contain(act), $"装備と強化に「{act}」の記載が欠落");

            // 致死パリィ: 成功時の決死と失敗時のラストスタンドが区別されていること
            var parryEntry = Game2DTutorialText.Find(TutorialTopics.LethalParry);
            Assert.That(parryEntry.body, Does.Contain("決死"));
            Assert.That(parryEntry.body, Does.Contain("ラストスタンド"));
        }

        [Test]
        public void KeywordGlossary_14BasicTerms_TopicOfValid_AndLongestFirstSanity()
        {
            string[] requiredTerms =
            {
                "強化", "強化素材", "使い切り", "使い捨て", "常設", "残す",
                "振り直し", "出現の枠", "物資", "測量", "不安定", "不安定化",
                "嵐", "致死パリィ", "決死", "ラストスタンド",
            };

            foreach (var term in requiredTerms)
            {
                string exp = KeywordGlossary.Explain(term);
                Assert.That(exp, Is.Not.Null.And.Not.Empty, $"Explain(\"{term}\") が未登録");

                string topic = KeywordGlossary.TopicOf(term);
                Assert.That(topic, Is.Not.Null.And.Not.Empty, $"TopicOf(\"{term}\") が未登録");
                Assert.That(Game2DTutorialText.Find(topic), Is.Not.Null,
                    $"TopicOf(\"{term}\") = 「{topic}」が Game2DTutorialText に存在しない");
            }

            // 長い語が短い語より優先される (強化素材 > 強化) + 武器/カード強化の実用途のみマッチ
            const string upgradeText = "強化素材で武器を強化し、カードを強化する。";
            var spUpgrade = KeywordGlossary.Spans(upgradeText);
            Assert.That(string.Concat(spUpgrade.Select(x => x.text)), Is.EqualTo(upgradeText));
            var upgradeTerms = spUpgrade.Where(x => x.term != null).Select(x => x.term).ToList();
            CollectionAssert.AreEqual(new[] { "強化素材", "強化", "強化" }, upgradeTerms);

            // 誤爆抑制: 複合語・一般動詞用法の「強化」には反応しない
            const string falsePosText = "大幅強化で防御強化して倍率を強化し、強化値+1。";
            var spFalse = KeywordGlossary.Spans(falsePosText);
            Assert.That(string.Concat(spFalse.Select(x => x.text)), Is.EqualTo(falsePosText));
            var falseTerms = spFalse.Where(x => x.term != null).Select(x => x.term).ToList();
            Assert.That(falseTerms, Does.Not.Contain("強化"), "一般動詞/複合語の「強化」に誤マッチしない");

            // 基本用語群の一括切り出し
            const string mixText = "出現の枠を固め、不安定な嵐の中で測量と物資、振り直しと致死パリィと決死、ラストスタンドを使う。";
            var spMix = KeywordGlossary.Spans(mixText);
            Assert.That(string.Concat(spMix.Select(x => x.text)), Is.EqualTo(mixText));
            var mixTerms = spMix.Where(x => x.term != null).Select(x => x.term).ToList();
            CollectionAssert.AreEqual(
                new[] { "出現の枠", "不安定", "嵐", "測量", "物資", "振り直し", "致死パリィ", "決死", "ラストスタンド" },
                mixTerms);

            // カード性質語
            const string cardKinds = "使い捨てと常設と残す、使い切り。";
            var spKinds = KeywordGlossary.Spans(cardKinds);
            Assert.That(string.Concat(spKinds.Select(x => x.text)), Is.EqualTo(cardKinds));
            var kindTerms = spKinds.Where(x => x.term != null).Select(x => x.term).ToList();
            CollectionAssert.AreEqual(new[] { "使い捨て", "常設", "残す", "使い切り" }, kindTerms);

            // Text / Plain 全登録語の TopicOf が全て実在する手引き見出しへ繋がること (セット名 [剣の舞] を除く)
            foreach (var k in KeywordGlossary.Text.Keys)
            {
                string topic = KeywordGlossary.TopicOf(k);
                Assert.That(topic, Is.Not.Null.And.Not.Empty, $"Text {k} の TopicOf が未登録");
                Assert.That(Game2DTutorialText.Find(topic), Is.Not.Null, $"Text {k} -> 「{topic}」が手引きに無い");
            }
            foreach (var k in KeywordGlossary.Plain.Keys)
            {
                if (k == "[剣の舞]") continue;
                string topic = KeywordGlossary.TopicOf(k);
                Assert.That(topic, Is.Not.Null.And.Not.Empty, $"Plain {k} の TopicOf が未登録");
                Assert.That(Game2DTutorialText.Find(topic), Is.Not.Null, $"Plain {k} -> 「{topic}」が手引きに無い");
            }
        }

        [Test]
        public void Game2DTutorial_AutoPopupsAre14_AndFocusResolutionWorks()
        {
            Assert.That(Game2DTutorial.AutoPopupTopicCount(), Is.EqualTo(14), "L2 自動ポップアップは 14 件");

            string[] expectedAuto =
            {
                TutorialTopics.Deck,
                TutorialTopics.Role,
                TutorialTopics.BlockAndShield,
                TutorialTopics.LethalParry,
                TutorialTopics.WalkLayer,
                TutorialTopics.AxisLock,
                TutorialTopics.Storm,
                TutorialTopics.Patrol,
                TutorialTopics.Equip,
                TutorialTopics.Charge,
                TutorialTopics.Rinkai,
                TutorialTopics.Support,
                TutorialTopics.BossDown,
                TutorialTopics.MetaPanel,
            };
            CollectionAssert.AreEquivalent(expectedAuto, Game2DTutorial.AutoPopupTopics(), "L2 自動ポップアップ 14 節の一覧");

            // FocusOf マッピング
            string[] focusedTopics =
            {
                TutorialTopics.WalkLayer, TutorialTopics.Storm, TutorialTopics.AxisLock,
                TutorialTopics.RollDice, TutorialTopics.Charge, TutorialTopics.Rinkai,
                TutorialTopics.Support, TutorialTopics.BossDown, TutorialTopics.Equip,
                TutorialTopics.Shop, TutorialTopics.Inventory, TutorialTopics.Deck,
                TutorialTopics.MetaPanel, TutorialTopics.Challenge, TutorialTopics.EventDice,
            };
            foreach (var t in focusedTopics)
                Assert.That(Game2DTutorial.HasFocusForTest(t), Is.True, $"FocusOf(\"{t}\") が None");

            // explicitFocus / withFocus: false 解決
            var raw = new RectInt(40, 30, 80, 20);
            var resolvedExplicit = Game2DTutorial.ResolveFocusForTest(TutorialTopics.Shop, explicitFocus: raw, withFocus: true);
            Assert.That(resolvedExplicit.HasValue, Is.True);
            Assert.That(resolvedExplicit.Value, Is.EqualTo(new RectInt(38, 28, 84, 24)));

            var resolvedNone = Game2DTutorial.ResolveFocusForTest(TutorialTopics.Shop, explicitFocus: null, withFocus: false);
            Assert.That(resolvedNone.HasValue, Is.False, "withFocus: false 時は中央フォールバック (null)");
        }

        [Test]
        public void AllViewsWithHelpChips_DrawWithoutException_AndExposeFocusRects()
        {
            var pix = new KitPix(Game2DLayout.Width, Game2DLayout.Height);
            var area = new RectInt(0, 0, Game2DLayout.Width, Game2DLayout.Height);

            // 1) Rest
            var rest = new Game2DRestView { hp = 32, maxHp = 50, provision = 6, coins = 80, materials = 4 };
            rest.opts.Add(new Game2DRestView.Opt { name = "休む", note = "+15 HP", desc = "物資を 1 使って HP を回復する。", hpGain = 15, verb = "休む" });
            rest.opts.Add(new Game2DRestView.Opt { name = "多めに休む", note = "+25 HP", desc = "物資を 2 使って大きく回復する。", hpGain = 25, verb = "休む" });
            rest.opts.Add(new Game2DRestView.Opt { name = "鍛える", note = "素材 2", desc = "武器を 1 段強化する。", verb = "鍛える" });
            rest.opts.Add(new Game2DRestView.Opt { name = "山札から抜く", note = "1 枚", desc = "カードを 1 枚除く。", verb = "選ぶ" });
            rest.opts.Add(new Game2DRestView.Opt { name = "カードを強化する", note = "素材 3", desc = "カードを 1 枚強化する。", verb = "選ぶ" });
            Assert.DoesNotThrow(() => { rest.Draw(pix, area, 0); rest.DrawOverlay(pix); });
            Assert.That(Game2DRestView.ActionsFocusRect.width, Is.GreaterThan(200));

            // 2) Shop
            var shop = new Game2DShopView
            {
                tab = Game2DShopView.TabShelf,
                coins = 140,
                provision = 7,
                provisionCap = 10,
                deckCount = 9,
                kwLabel = "出現: 毒・出血・充電 / 4",
                kwTip = "出現の枠",
                merchantLine = "何か入用か。",
            };
            shop.buttons.Add(new Game2DShopView.ActionBtn { label = "店を出る", action = "leave", left = true });
            Assert.DoesNotThrow(() => { shop.Draw(pix, area, 0); shop.DrawOverlay(pix); });
            Assert.That(shop.KwFocusRect.HasValue, Is.True);
            Assert.That(shop.TabsFocusRect.HasValue, Is.True);

            // 3) Inventory
            var inv = new InventoryGridView();
            inv.SetHudStatus(hp: 40, maxHp: 50, prov: 6, provCap: 10, coins: 90, mats: 3, deckCount: 8, readOnly: true);
            inv.SetItems(new List<List<ItemCardInfo>>
            {
                new List<ItemCardInfo>
                {
                    new ItemCardInfo { key = "w1", name = "鍛鉄の剣", kind = ItemCardInfo.Kind.Weapon, description = "強化素材で武器を強化する。", simpleDescription = "強化素材で武器を強化する。", glyph = "剣" },
                    new ItemCardInfo { key = "d1", name = "標準の賽", kind = ItemCardInfo.Kind.Dice, description = "1〜6 の均等な賽。", simpleDescription = "1〜6 の均等な賽。", glyph = "賽" },
                },
            });
            Assert.DoesNotThrow(() => { inv.Draw(pix, area, 0); inv.DrawOverlay(pix); });
            Assert.That(inv.ToggleFocusRect.HasValue, Is.True);

            // 4) Deck
            var deck = new TerminalDeckView();
            var run = new RunState { coins = 100, weaponMaterials = 4, terminalDeck = new List<string> { TerminalIds.Attack, TerminalIds.Block, TerminalIds.Charge } };
            deck.Configure(run, TerminalDeckView.Mode.View);
            Assert.DoesNotThrow(() => { deck.Draw(pix, area, 0); deck.DrawOverlay(pix); });
            Assert.That(deck.GridFocusRect.HasValue, Is.True);

            // 5) MetaBoard & Challenge
            var metaState = new MetaProgressState { tokens = 120, challengeBest = 5, challengeDifficulty = 2 };
            var meta = new MetaBoardView { StateOverride = metaState };
            Assert.DoesNotThrow(() => { meta.Draw(pix, area, 0); meta.DrawOverlay(pix); });
            Assert.That(MetaBoardView.GridFocusRect.width, Is.GreaterThanOrEqualTo(72));

            var chal = new ChallengeBoardView { StateOverride = metaState };
            Assert.DoesNotThrow(() => { chal.Draw(pix, area, 0); chal.DrawOverlay(pix); });
            Assert.That(ChallengeBoardView.ChallengeFocusRect.width, Is.GreaterThanOrEqualTo(72));
            Assert.That(ChallengeBoardView.ChallengeFocusRect.height, Is.GreaterThan(100));

            // 6) EventScreenView with 2D Die Check breakdown card
            var ev = new EventScreenView
            {
                title = "崩れた橋",
                lines = new List<string> { "足場が不安定な橋を渡る。" },
                choices = new List<EventScreenView.Choice>
                {
                    new EventScreenView.Choice
                    {
                        name = "駆け抜ける",
                        dieCheck = new EventDieCheckSpec
                        {
                            kind = EventDieCheckKind.SumAtLeast,
                            target = 8,
                            dieId = "d6",
                            dieLabel = "標準の賽",
                            faces = new[] { 1, 2, 3, 4, 5, 6 },
                            chance = 15f / 36f,
                        },
                    },
                },
            };
            ev.buttons.Add(new EventScreenView.Btn { label = "決める", action = "pick", primary = true });
            Assert.DoesNotThrow(() => ev.Draw(pix, area, 0));
            Assert.That(ev.EventDiceFocusRect.HasValue, Is.True, "2D 賽チェック選択時は EventDiceFocusRect が有効");
        }
    }
}
#endif
