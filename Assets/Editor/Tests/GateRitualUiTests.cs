#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSystem;
using GameLoop;
using ItemSystem;
using MapSystem;
using NUnit.Framework;
using UI.Game2D;
using UnityEngine;

namespace AutoTest.EditorTests
{
    /// <summary>
    /// Issue #70（〈門〉4 段階黒銀 EventScreenView バッファ確定フロー、② 秘宝奉納ハイブリッド UI 10+B4 Option A、
    /// 4 層灰燼の王撃破後 FloorClear 全層スキップ案 A）の EditMode テスト。
    /// </summary>
    [TestFixture]
    public sealed class GateRitualUiTests
    {
        private static readonly BindingFlags StaticNonPublic = BindingFlags.Static | BindingFlags.NonPublic;
        private static readonly BindingFlags InstNonPublic   = BindingFlags.Instance | BindingFlags.NonPublic;

        private GameObject _gmGo;
        private GameObject _cmGo;
        private GameManager _gm;
        private CombatManager _cm;
        private GameManager _prevGmInstance;
        private bool _prevGmShuttingDown;
        private CombatManager _prevCmInstance;
        private bool _prevCmShuttingDown;
        private bool _prevMetaPersistenceDisabled;
        private bool _prevSimpleDescMode;
        private Func<KeyCode, bool> _prevInvKeyDown;

        [SetUp]
        public void SetUp()
        {
            ItemDatabase.Instance.LoadFromJson();
            _prevSimpleDescMode = ItemCardInfo.SimpleDescMode;
            _prevInvKeyDown = InventoryGridView.KeyDown;
            _prevMetaPersistenceDisabled = GameHooks.MetaPersistenceDisabled;
            GameHooks.MetaPersistenceDisabled = true;

            var gmInstField = typeof(GameManager).GetField("_instance", StaticNonPublic);
            var gmShutField = typeof(GameManager).GetField("_shuttingDown", StaticNonPublic);
            _prevGmInstance = (GameManager)gmInstField.GetValue(null);
            _prevGmShuttingDown = (bool)gmShutField.GetValue(null);

            var cmInstField = typeof(CombatManager).GetField("instance", StaticNonPublic);
            var cmShutField = typeof(CombatManager).GetField("_shuttingDown", StaticNonPublic);
            _prevCmInstance = (CombatManager)cmInstField.GetValue(null);
            _prevCmShuttingDown = (bool)cmShutField.GetValue(null);

            _gmGo = new GameObject("GateRitualUiTests_GM") { hideFlags = HideFlags.HideAndDontSave };
            _gm = _gmGo.AddComponent<GameManager>();
            gmShutField.SetValue(null, false);
            gmInstField.SetValue(null, _gm);

            _cmGo = new GameObject("GateRitualUiTests_CM") { hideFlags = HideFlags.HideAndDontSave };
            _cm = _cmGo.AddComponent<CombatManager>();
            cmShutField.SetValue(null, false);
            cmInstField.SetValue(null, _cm);
        }

        [TearDown]
        public void TearDown()
        {
            ItemCardInfo.SimpleDescMode = _prevSimpleDescMode;
            InventoryGridView.KeyDown = _prevInvKeyDown;
            GameHooks.MetaPersistenceDisabled = _prevMetaPersistenceDisabled;

            typeof(CombatManager).GetField("instance", StaticNonPublic).SetValue(null, _prevCmInstance);
            typeof(CombatManager).GetField("_shuttingDown", StaticNonPublic).SetValue(null, _prevCmShuttingDown);
            typeof(GameManager).GetField("_instance", StaticNonPublic).SetValue(null, _prevGmInstance);
            typeof(GameManager).GetField("_shuttingDown", StaticNonPublic).SetValue(null, _prevGmShuttingDown);

            if (_cmGo != null) UnityEngine.Object.DestroyImmediate(_cmGo);
            if (_gmGo != null) UnityEngine.Object.DestroyImmediate(_gmGo);
        }

        private static RunState MakeSampleRun()
        {
            return new RunState
            {
                currentFloor = 5,
                playerHP = 72,
                playerMaxHP = 85,
                coins = 142,
                provision = 12,
                provisionCap = 30,
                weaponMaterials = 3,
                equippedWeaponId = "聖騎士の盾",
                equippedDiceId = "古銭の賽",
                ownedPassiveItems = new List<string>
                {
                    ConvictionSystem.IdTruth,   // index 0: 進行用秘宝（奉納不可）
                    "血桜",                      // index 1
                    "二拍目の心臓",              // index 2
                    "重装兵の隠し刃",            // index 3
                    "倍化の共鳴玉",              // index 4
                },
                ownedConsumables = new List<string> { "上回復薬", "上回復薬", "銀の護符" },
                ownedFlags = new HashSet<string>(),
            };
        }

        private void AttachRunInGatePhase(RunState run)
        {
            typeof(GameManager).GetProperty("Run").SetValue(_gm, run);
            typeof(GameManager).GetMethod("SetPhase", InstNonPublic).Invoke(_gm, new object[] { GameManager.GamePhase.GateRitual });
        }

        // ── 1. 〈門〉4 段階バッファ確定フロー（①血→②秘宝→③金貨→④確認、①からやり直す、④で一括確定） ──

        [Test]
        public void GateFourStepBufferFlow_DoesNotConsumeUntilFinalConfirm_SupportsRestart_AndCommitsAllAtOnce()
        {
            var run = MakeSampleRun();
            AttachRunInGatePhase(run);
            var cands = _gm.GetGateRelicCandidates();
            Assert.That(cands, Is.EqualTo(new[] { 1, 2, 3, 4 }), "進行用秘宝〈真理〉(index 0) は奉納候補から除外されること");

            var state = new Game2DPhaseScreens.GateRitualState();
            var view = new EventScreenView();
            var pix = new KitPix(EventLayout.ScreenW, EventLayout.ScreenH);
            var area = new RectInt(0, 0, EventLayout.ScreenW, EventLayout.ScreenH);
            bool pickerOpened = false;
            int stepChanges = 0;

            void Rebuild()
            {
                Game2DPhaseScreens.PopulateGateStepView(
                    view, run, cands, state,
                    adviceBlood: GameHooks.NoAdvice,
                    adviceRelic: GameHooks.NoAdvice,
                    adviceTransfer: GameHooks.NoAdvice,
                    onOpenRelicPicker: () => pickerOpened = true,
                    onCommit: () => state.CommitTo(_gm),
                    onStepChanged: () => stepChanges++);
            }

            // 工程 ①（血）: 黒銀パレット・bg_floor7・血を捧げるを選択（まだ HP 消費されない）
            Rebuild();
            Assert.That(view.voidPalette, Is.True);
            Assert.That(view.backdrop, Is.EqualTo("bg_floor7"));
            Assert.That(view.title, Does.Contain("①"));
            Assert.That(view.barRightPips, Is.Not.Null.And.Count.EqualTo(3));
            Assert.DoesNotThrow(() => view.Draw(pix, area, 0));

            view.onAction("pick", 0); // 血を捧げる
            Assert.That(state.Step, Is.EqualTo(Game2DPhaseScreens.GateStep.Relic));
            Assert.That(state.BloodAccepted, Is.True);
            Assert.That(run.playerMaxHP, Is.EqualTo(85), "工程 ① 時点では最大HPを消費しない");
            Assert.That(run.gateBoon, Is.EqualTo(0), "工程 ① 時点では gateBoon は未確定");

            // 工程 ②（秘宝）: 選択肢 0 でハイブリッド奉納 UI 起動コールバックが発火し、選択結果をバッファへ記録
            Rebuild();
            Assert.That(view.title, Does.Contain("②"));
            Assert.DoesNotThrow(() => view.Draw(pix, area, 0));

            view.onAction("pick", 0);
            Assert.That(pickerOpened, Is.True);
            state.ChooseRelic(3); // 重装兵の隠し刃 (index 3)
            Assert.That(state.Step, Is.EqualTo(Game2DPhaseScreens.GateStep.Transfer));
            Assert.That(run.ownedPassiveItems.Count, Is.EqualTo(5), "工程 ② 時点では秘宝を消費しない");

            // 工程 ③（金貨）: 全金貨を捧げる（まだコイン消費されない）
            Rebuild();
            Assert.That(view.title, Does.Contain("③"));
            Assert.DoesNotThrow(() => view.Draw(pix, area, 0));

            view.onAction("pick", 0);
            Assert.That(state.Step, Is.EqualTo(Game2DPhaseScreens.GateStep.Confirm));
            Assert.That(state.TransferAccepted, Is.True);
            Assert.That(run.coins, Is.EqualTo(142), "工程 ③ 時点では金貨を消費しない");

            // 工程 ④（最終確認）: 「① からやり直す」で工程 ① へ戻る（仮選択保持・消費ゼロ）
            Rebuild();
            Assert.That(view.title, Does.Contain("確認"));
            Assert.That(view.choices.Count, Is.EqualTo(2));
            Assert.That(view.choices[0].name, Is.EqualTo("門をくぐる"));
            Assert.That(view.choices[1].name, Does.Contain("①"));
            Assert.DoesNotThrow(() => view.Draw(pix, area, 0));

            view.onAction("pick", 1); // ① からやり直す
            Assert.That(state.Step, Is.EqualTo(Game2DPhaseScreens.GateStep.Blood));
            Assert.That(state.BloodAccepted, Is.True, "やり直し時に既存仮選択を保持する");
            Assert.That(state.SelectedRelicIndex, Is.EqualTo(3));
            Assert.That(run.playerMaxHP, Is.EqualTo(85));
            Assert.That(run.coins, Is.EqualTo(142));
            Assert.That(run.ownedPassiveItems.Count, Is.EqualTo(5));

            // やり直し: ① 血は捧げる、② 仮選択ありから「秘宝は捧げず次へ」へ変更してクリア、③ 金貨捧げる → ④ で一括確定
            Rebuild();
            view.onAction("pick", 0); // ① 血を捧げる
            Rebuild();
            Assert.That(view.choices[0].note, Does.Contain("重装兵の隠し刃"), "再選択時は現在の仮選択秘宝名を表示");
            view.onAction("pick", 1); // ② 秘宝は捧げず次へ（仮選択クリア）
            Assert.That(state.SelectedRelicIndex, Is.EqualTo(-1));
            Rebuild();
            view.onAction("pick", 0); // ③ 金貨を捧げる

            // さらに ② を「重装兵の隠し刃」に戻してから最終確定テスト
            state.ChooseRelic(3);
            state.ChooseTransfer(true);
            Rebuild();
            Assert.That(state.Step, Is.EqualTo(Game2DPhaseScreens.GateStep.Confirm));
            Assert.That(stepChanges, Is.GreaterThan(0));

            int expectedDemand = GateBoons.CalcBloodDemand(85);
            int expectedAtk = GateBoons.CalcBloodAtkBonus(expectedDemand);
            int expectedShield = GateBoons.CalcTransferShield(142);
            GateBoons.ResolveItem("重装兵の隠し刃", out int expectedKind, out int expectedTier);

            // ④「門をくぐる」で一括確定！
            view.onAction("pick", 0);

            Assert.That(run.playerMaxHP, Is.EqualTo(85 - expectedDemand));
            Assert.That(run.playerHP, Is.EqualTo(Mathf.Min(72, run.playerMaxHP)));
            Assert.That(run.coins, Is.EqualTo(0));
            Assert.That(run.ownedPassiveItems.Contains("重装兵の隠し刃"), Is.False, "確定時に選んだ秘宝のみ消費される");
            Assert.That(run.ownedPassiveItems.Contains(ConvictionSystem.IdTruth), Is.True, "進行用秘宝〈真理〉は消費されない");
            Assert.That(GateBoons.BloodAtk(run.gateBoon), Is.EqualTo(expectedAtk));
            Assert.That(GateBoons.RelicKind(run.gateBoon), Is.EqualTo(expectedKind));
            Assert.That(GateBoons.RelicTier(run.gateBoon), Is.EqualTo(expectedTier));
            Assert.That(GateBoons.StageShield(run.gateBoon), Is.EqualTo(expectedShield));
            Assert.That(GateBoons.StageCharge(run.gateBoon), Is.EqualTo(0), "Batch B: TransferMaxCharge=0 のためシールドのみ");
            Assert.That(_gm.CurrentPhase, Is.EqualTo(GameManager.GamePhase.MapNavigation), "CompleteGateRitual 後に MapNavigation へ遷移");
        }

        [Test]
        public void GateStepView_HandlesDisabledConditions_LastStand_AndUltraAdvice()
        {
            // HP 1・秘宝なし・金貨 20G（全工程不可）
            var poorRun = new RunState
            {
                playerHP = 1,
                playerMaxHP = 1,
                coins = 20,
                ownedPassiveItems = new List<string> { ConvictionSystem.IdTruth },
            };
            var emptyCands = new List<int>();
            var state = new Game2DPhaseScreens.GateRitualState();
            var view = new EventScreenView();
            var pix = new KitPix(EventLayout.ScreenW, EventLayout.ScreenH);
            var area = new RectInt(0, 0, EventLayout.ScreenW, EventLayout.ScreenH);

            int init0 = Game2DPhaseScreens.PopulateGateStepView(view, poorRun, emptyCands, state, 1, -1, 1, null, null, null);
            Assert.That(view.choices[0].disabled, Is.True, "最大HP 1 では血を捧げられない");
            Assert.That(init0, Is.EqualTo(1), "不可時はスキップ側を既定選択");
            Assert.DoesNotThrow(() => view.Draw(pix, area, 0));

            state.Step = Game2DPhaseScreens.GateStep.Relic;
            int init1 = Game2DPhaseScreens.PopulateGateStepView(view, poorRun, emptyCands, state, -1, -1, -1, null, null, null);
            Assert.That(view.choices[0].disabled, Is.True, "候補 0 品では秘宝を選べない");
            Assert.That(view.choices[1].name, Does.StartWith("[ULTRA] "), "拒否推奨フックが維持されること");
            Assert.That(init1, Is.EqualTo(1));
            Assert.DoesNotThrow(() => view.Draw(pix, area, 0));

            state.Step = Game2DPhaseScreens.GateStep.Transfer;
            int init2 = Game2DPhaseScreens.PopulateGateStepView(view, poorRun, emptyCands, state, -1, -1, 0, null, null, null);
            Assert.That(view.choices[0].disabled, Is.True, "60G 未満では金貨を捧げられない");
            Assert.That(view.choices[1].name, Does.StartWith("[ULTRA] "));
            Assert.That(init2, Is.EqualTo(1));
            Assert.DoesNotThrow(() => view.Draw(pix, area, 0));

            // ラストスタンド時は 1 画面短縮
            var lsRun = MakeSampleRun();
            lsRun.lastStandActive = true;
            bool committed = false;
            Game2DPhaseScreens.PopulateGateStepView(view, lsRun, new List<int> { 1 }, state, 1, 1, 1, null, () => committed = true, null);
            Assert.That(view.choices.Count, Is.EqualTo(1));
            Assert.That(view.choices[0].name, Is.EqualTo("門をくぐる"));
            Assert.DoesNotThrow(() => view.Draw(pix, area, 0));
            view.onAction("pick", 0);
            Assert.That(committed, Is.True);
        }

        // ── 2. 秘宝奉納ハイブリッド UI（10 + B4）Option A・操作・全 40 パターン無例外描画 ──

        [Test]
        public void GateRelicHybridView_OptionA_AllowsViewingAllItems_RestrictsOfferToCandidates_AndDrawsCleanly()
        {
            var run = MakeSampleRun();
            var cands = new List<int> { 1, 2, 3, 4 };
            var view = new InventoryGridView();
            int offeredIdx = -99;
            int cancelCount = 0;

            Game2DPhaseScreens.PopulateGateRelicOfferView(
                view, run, cands,
                currentSelectedIdx: -1,
                advisedIdx: 3,
                onOffer: idx => offeredIdx = idx,
                onCancel: () => cancelCount++);

            Assert.That(view.IsGateOfferMode, Is.True);
            Assert.That(view.Focused, Is.Not.Null);
            Assert.That(view.Focused.key, Is.EqualTo("血桜"), "初回オープン時は先頭の奉納可能秘宝へフォーカスする（進行用〈真理〉を飛ばす）");
            Assert.That(view.CanOfferFocused(out int initOwned), Is.True);
            Assert.That(initOwned, Is.EqualTo(1));

            var pix = new KitPix(Game2DLayout.Width, Game2DLayout.Height);
            var area = new RectInt(0, 0, Game2DLayout.Width, Game2DLayout.Height);
            Assert.DoesNotThrow(() =>
            {
                view.Draw(pix, area, 0);
                view.DrawOverlay(pix);
            });
            Assert.That(pix.px[0].a, Is.EqualTo(255), "480×270 背景が完全不透明で描かれること");
            Assert.That(view.GateOfferButtonRect.width, Is.EqualTo(182));
            Assert.That(view.GateOfferButtonRect.height, Is.EqualTo(22));

            // Option A: 武器・賽・消耗品・小袋（強化素材）・進行用秘宝〈真理〉すべてフォーカス閲覧できるが、奉納確定は拒否される
            foreach (var nonOfferKey in new[] { "聖騎士の盾", "古銭の賽", "上回復薬", "#material", ConvictionSystem.IdTruth })
            {
                Assert.That(view.FocusKey(nonOfferKey), Is.True, $"Option A 閲覧フォーカス可能であること: {nonOfferKey}");
                Assert.That(view.CanOfferFocused(out _), Is.False, $"奉納不可であること: {nonOfferKey}");
                Assert.DoesNotThrow(() => { view.Draw(pix, area, 0); view.DrawOverlay(pix); }, $"Draw non-offerable {nonOfferKey}");

                // B4 ボタン直接クリックも Enter キーも確定しない
                var btn = view.GateOfferButtonRect;
                view.Pointer(new Vector2(btn.x + btn.width / 2f, btn.y + btn.height / 2f), inside: true, click: true);
                InventoryGridView.KeyDown = k => k == KeyCode.Return;
                view.Keys();
                Assert.That(offeredIdx, Is.EqualTo(-99), $"奉納不可アイテム {nonOfferKey} で onOffer が発火してはならない");
            }

            // Tab キーで全画面共有 SimpleDescMode が切り替わる
            bool beforeSimple = ItemCardInfo.SimpleDescMode;
            InventoryGridView.KeyDown = k => k == KeyCode.Tab;
            Assert.That(view.Keys(), Is.True);
            Assert.That(ItemCardInfo.SimpleDescMode, Is.EqualTo(!beforeSimple));
            InventoryGridView.KeyDown = k => k == KeyCode.Tab;
            view.Keys();
            Assert.That(ItemCardInfo.SimpleDescMode, Is.EqualTo(beforeSimple));

            // Esc キーおよび [ESC 戻る] クリックで onCancel が呼ばれ、onOffer は呼ばれない
            InventoryGridView.KeyDown = k => k == KeyCode.Escape;
            view.Keys();
            Assert.That(cancelCount, Is.EqualTo(1));
            Assert.That(offeredIdx, Is.EqualTo(-99));

            var escBtn = view.GateCancelButtonRect;
            view.Pointer(new Vector2(escBtn.x + escBtn.width / 2f, escBtn.y + escBtn.height / 2f), inside: true, click: true);
            Assert.That(cancelCount, Is.EqualTo(2));
            Assert.That(offeredIdx, Is.EqualTo(-99));

            // 奉納可能秘宝「重装兵の隠し刃」(ownedIndex 3) にフォーカスして B4 クリックで正しいインデックスが返る
            Assert.That(view.FocusKey("重装兵の隠し刃"), Is.True);
            Assert.That(view.CanOfferFocused(out int focusedIdx), Is.True);
            Assert.That(focusedIdx, Is.EqualTo(3));
            Assert.DoesNotThrow(() => view.Draw(pix, area, 0));

            var offerBtn = view.GateOfferButtonRect;
            view.Pointer(new Vector2(offerBtn.x + offerBtn.width / 2f, offerBtn.y + offerBtn.height / 2f), inside: true, click: true);
            Assert.That(offeredIdx, Is.EqualTo(3));

            // 再選択時は現在の仮選択秘宝（index 4: 倍化の共鳴玉）へ初期フォーカスする
            Game2DPhaseScreens.PopulateGateRelicOfferView(view, run, cands, currentSelectedIdx: 4, advisedIdx: -1, onOffer: _ => { }, onCancel: () => { });
            Assert.That(view.Focused.key, Is.EqualTo("倍化の共鳴玉"), "再選択時は現在の仮選択秘宝へ初期フォーカスする");

            // 全 10 軸 × 4 レア度の加護文言が 182px 幅で安全に折り返されること
            for (int kind = 1; kind < GateBoons.KindCount; kind++)
            {
                for (int tier = 0; tier < 4; tier++)
                {
                    string desc = GateBoons.DescribeRelicBoon(kind, tier);
                    var lines = InventoryGridView.WrapBoonLines(desc, 182);
                    Assert.That(lines.Count, Is.InRange(1, 3), $"Boon wrap overflow kind={kind} tier={tier}: {desc}");
                    foreach (var ln in lines)
                        Assert.That(Game2DJpFont.Width(ln), Is.LessThanOrEqualTo(182), $"Line exceeds 182px: {ln}");
                }
            }
        }

        // ── 3. 4 層灰燼の王撃破後（〈真理〉あり）で FloorClear が自動スキップされ 5 層へ進む ──

        [Test]
        public void Floor4AshKing_WithTruth_AutoSkipsFloorClear_AndAdvancesToFloor5()
        {
            // 深さ 6 = 第 4 層 (灰燼の王の層)、〈真理〉所持
            var run = new RunState
            {
                currentFloor = 4,
                lastBossId = BossIds.Layer6Ash,
                bossDefeatedThisFloor = true,
                layer6Unlocked = true,
                layer7Unlocked = true,
                ownedPassiveItems = new List<string> { ConvictionSystem.IdTruth },
            };
            Assert.That(run.Depth, Is.EqualTo(6), "第 4 層は内部深さ 6");
            Assert.That(ConvictionSystem.HasTruth(run), Is.True);

            // 案 A: 4 層灰燼の王撃破後も通常プレイで FloorClear は自動スキップされる
            Assert.That(Endings.AftermathOf(run), Is.Null);
            Assert.That(GameManager.ShouldAutoSkipFloorClear(run, botDriving: false, isBatchMode: false, isPlaying: true), Is.True);

            // End3（「灰の玉座」）冒頭の AshThroneMoment はそのまま残っている
            Assert.That(Endings.End3.body, Does.StartWith(Endings.AshThroneMoment));

            // そのまま AdvanceFloor すると第 5 層（深さ 7・〈門〉のある層）へ進む
            Assert.That(run.AdvanceFloor(), Is.True);
            Assert.That(run.currentFloor, Is.EqualTo(5));
            Assert.That(run.Depth, Is.EqualTo(7));
        }
    }
}
#endif
