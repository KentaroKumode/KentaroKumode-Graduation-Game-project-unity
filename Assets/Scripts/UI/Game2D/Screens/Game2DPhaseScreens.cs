using System.Collections.Generic;
using EventSystem;
using GameLoop;
using ItemSystem;
using ItemSystem.Shop;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 地図・戦闘の外の場面 (ショップ・イベント・報酬・休憩・秘宝・罠・交換・層の終わり・〈門〉・エンディング・ゲームオーバー) を、
    /// <b>実データで</b> <see cref="Game2DModal"/> に出す (<b>仮置き</b>・2026-10-31)。 文字は日本語のドット字。
    /// ボタンは GameManager の既存の操作 (キー入力の口と同じ関数) を呼ぶだけで、 ゲームの処理は持たない。
    /// 戦闘と戦闘結果は 2D の戦闘画面 (<see cref="Battle.Game2DBattleSim"/>) が受け持つ。 BOT がランを動かしている間は何もしない。
    /// </summary>
    public class Game2DPhaseScreens : MonoBehaviour
    {
        public Game2DModal modal;

        private GameManager.GamePhase _shown = GameManager.GamePhase.Title;
        private bool _open, _dirty;
        private int _lastCoinsGained, _lastCoins = -1, _lastHp = -1;
        private (int start, int evPassive, int evDice, int evTermRem, int chal, int weapon, int termOffer) _lastPending = (-1, -1, -1, -1, -1, -1, -1);
        private string _eventResult;
        private bool _eventHasLog;
        private Game2DRunEndView _endView; private RunState _endRun;
        private readonly bool[] _gateOffer = new bool[3];
        private bool _gateRelicPick;
        private int _gateRelicIdx = -1, _gateRelicPage, _exchangePage;
        private bool _subscribed;

        /// <summary>シーンに無ければ付ける (シーンは git 管理外なので、 builder を回していない環境でも動くように)。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Attach()
        {
            var m = FindObjectOfType<Game2DModal>();
            if (m != null && m.GetComponent<Game2DPhaseScreens>() == null) m.gameObject.AddComponent<Game2DPhaseScreens>().modal = m;
        }

        private void OnDestroy() { Unsubscribe(); GameManager.EventKeysByScreen = false; }

        private void Subscribe()
        {
            if (_subscribed) return;
            var gm = GameManager.Instance; if (gm == null) return;
            gm.OnRewardGranted += OnRewardGranted;
            if (EventEncounter.Instance != null) EventEncounter.Instance.OnEventResolved += OnEventResolved;
            _subscribed = true;
        }

        private void Unsubscribe()
        {
            if (!_subscribed) return;
            var gm = GameManager.Instance; if (gm != null) gm.OnRewardGranted -= OnRewardGranted;
            if (EventEncounter.Instance != null) EventEncounter.Instance.OnEventResolved -= OnEventResolved;
            _subscribed = false;
        }

        private void OnRewardGranted(int coins) { _lastCoinsGained = coins; _dirty = true; }

        private void OnEventResolved(EventChoice choice, EventEffectExecutor.ExecutionResult result)
        {
            var sb = new System.Text.StringBuilder();
            var ordered = new List<string>();
            if (result?.log != null && result.log.Count > 0)
            {
                // 語順整理 (P-07): 1 頁目先頭に「判定/分岐 → 得 → 失/危険 → 時間コスト → その他」の順で集約
                int Bucket(string s)
                {
                    if (!string.IsNullOrEmpty(s) && (s.StartsWith("確率分岐") || s.Contains("を振った:"))) return 0;
                    int k = EventScreenView.ClassifyResultLog(s);
                    return k == 1 ? 1 : k == 2 ? 2 : k == 3 ? 3 : 4;
                }
                for (int b = 0; b <= 4; b++)
                    foreach (var line in result.log)
                        if (!string.IsNullOrEmpty(line) && Bucket(line) == b) ordered.Add(line);
                foreach (var line in ordered) sb.Append("・").Append(line).Append('\n');
            }
            _eventHasLog = ordered.Count > 0;
            // 確率分岐は引いた分岐の文 (分けて書いていなければ全分岐で同じ文・2026-11-12)
            string after = choice?.PostFlavorFor(result != null ? result.pickedBranch : -1);
            if (!string.IsNullOrEmpty(after))
            {
                if (_eventHasLog) sb.Append('\n');      // 効果行と結果本文を空行で分離
                sb.Append(after);
            }
            _eventResult = sb.ToString().TrimEnd('\n');
            _evEpoch++;
            _dirty = true;
        }

        private void Update()
        {
            if (modal == null) return;
            var gm = GameManager.Instance;
            if (gm == null || GameHooks.BotDriving || Application.isBatchMode) { GameManager.EventKeysByScreen = false; CloseIfOpen(); return; }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if ((Application.isEditor || Debug.isDebugBuild) && Input.GetKeyDown(KeyCode.U) && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)))
            { GameHooks.AdviceOn = !GameHooks.AdviceOn; PlayerPrefs.SetInt("Debug.UltraAdvice", GameHooks.AdviceOn ? 1 : 0); _dirty = true; }      // デバッグ: Ultra の選択表示
#endif
            Subscribe();
            var ph = gm.CurrentPhase;
            // イベントの画面が出ている間は、 キーも画面が受ける (頁送り・2026-11-13)
            bool evKeys = ph == GameManager.GamePhase.EventEncounter && _evPlan != null && Game2DEventScreen.Showing && !modal.IsOpen;
            GameManager.EventKeysByScreen = evKeys;
            if (evKeys && !Game2DLoadingScreen.Blocking) EventKeys(gm);
            if (ph != _shown) { _shown = ph; _dirty = true; _shopSell = false; _shopSupply = false; _robArmed = false; _sellPage = 0; _exchangePage = 0; _shopTerm = false; _shopAxis = false; _termPick = TermPick.None; _termDeckPage = 0; modal.ResetDoubleClick(); if (ph == GameManager.GamePhase.RestStop) _restInitSel = true; if (ph == GameManager.GamePhase.ShopVisit) { _shopBuyCount = 0; _shopLine = MerchantWelcome(gm.Run); } if (ph != GameManager.GamePhase.EventEncounter) { _eventResult = null; _eventHasLog = false; } if (ph == GameManager.GamePhase.GateRitual) { System.Array.Clear(_gateOffer, 0, 3); _gateRelicPick = false; _gateRelicIdx = -1; _gateRelicPage = 0; } }
            // 画面の外で所持金・HP が変わった時も描き直す (買える品の明暗・副題の数字)
            int coins = gm.Run != null ? gm.Run.coins : 0, hp = gm.Run != null ? gm.Run.playerHP : 0;
            if (coins != _lastCoins || hp != _lastHp) { _lastCoins = coins; _lastHp = hp; if (_open || Game2DEventScreen.Showing) _dirty = true; }
            var pend = (
                gm.PendingStartingPassiveChoices.Count,
                gm.PendingEventPassiveOffers.Count,
                gm.PendingEventDiceOffers.Count,
                gm.PendingEventTerminalRemovals,
                gm.PendingChallengeTiers.Count,
                gm.Run != null ? gm.Run.pendingWeaponIds.Count : 0,
                gm.Run != null ? gm.Run.pendingTerminalOffer.Count : 0
            );
            if (pend != _lastPending) { _lastPending = pend; _dirty = true; }
            // イベントが替わった (同じフェーズのまま・QA の口 QaBattle.ShowEvent で続けて出した時など) も描き直す
            var evNow = ph == GameManager.GamePhase.EventEncounter && EventEncounter.Instance != null ? EventEncounter.Instance.Current : null;
            if (evNow != _evSeen || (evNow != null && gm.EventChoiceResolved != _evSeenResolved)) { _evSeen = evNow; _evSeenResolved = gm.EventChoiceResolved; _dirty = true; }
            // 作り直しの依頼 (RequestRebuild・QA の口が同じイベント・同じフェーズのまま層や所持金を替えて出し直した時): 最初の頁から作り直す
            if (_rebuildSeen != _rebuildSerial) { _rebuildSeen = _rebuildSerial; _evKey = null; _evSelFor = null; if (ph == GameManager.GamePhase.RestStop) _restInitSel = true; _dirty = true; }
            // エンディングの画面 (#328) の間は窓を出さない。 同じフレームで先に開いていたら閉じて、 読み終わってから作り直す
            if (Game2DEndingScreen.Blocking && !Game2DEndingScreen.FadingOut) { if (_open || Game2DEventScreen.Showing) { CloseIfOpen(); _dirty = true; } return; }
            if (_endingSerial != Game2DEndingScreen.ClosedSerial) { _endingSerial = Game2DEndingScreen.ClosedSerial; _dirty = true; }      // 読み終わった: 今のフェーズの窓 (踏破) を必ず作り直す
            if (Game2DEndingScreen.FadingOut && !_open) _dirty = true;      // 暗転しながら閉じている間に、 踏破の結果を下で出し始める
            if (!_dirty) return;
            // ロード画面の間は出さない (終わってから出す・_dirty は残す)。 開いている窓も閉じる ──
            //   「層を抜けた」の窓は押した直後にロード画面が始まるので、 閉じないとロード画面の上に残り続けていた (2026-11-11)
            if (Game2DLoadingScreen.Blocking) { CloseIfOpen(); return; }
            _dirty = false;
            _evBuilt = false;
            var def = Build(gm, ph);
            // イベントの画面は液晶の中身として描く (Game2DEventScreen・2026-11-16): 窓は閉じて、 液晶の板に出す
            if (_evBuilt)
            {
                if (_open) { modal.Close(); _open = false; }
                if (!Game2DEventScreen.Show(_evView)) Debug.LogWarning("[Game2DPhaseScreens] イベントの画面を液晶に出せない (地図の板が無い)");
                return;
            }
            Game2DEventScreen.Hide();
            if (def == null) { CloseIfOpen(); return; }
            if (_open) modal.Replace(def); else modal.Open(def);
            _open = true;
        }

        private void CloseIfOpen() { if (_open) { modal.Close(); _open = false; } Game2DEventScreen.Hide(); }

        /// <summary>今の場面の画面を、 最初の頁から作り直させる (同じフェーズ・同じイベントのまま中身を替えた時・QA の口 QaBattle.ShowEvent が呼ぶ)。</summary>
        public static void RequestRebuild() => _rebuildSerial++;
        private static int _rebuildSerial; private int _rebuildSeen;
        private int _endingSerial;

        /// <summary>操作の後に作り直す (フェーズが変わらない操作 ── 買った・振り直した など)。</summary>
        private void Refresh() { _dirty = true; }

        /// <summary>デバッグ (Ctrl+Shift+U で入・切): BOT (Ultra) ならどれを選ぶかを、 この画面の行かボタンに強調で出す (<see cref="GameHooks.AdviseChoice"/>)。
        /// kind = GameHooks.Advice*・offers = BOT に渡すのと同じ候補・skipAction = 戻り値が負 (見送る) の時に示すボタン。</summary>
        private static bool AdviceAllowed
        {
            get
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                return (Application.isEditor || Debug.isDebugBuild) && GameHooks.AdviceOn && GameHooks.AdviseChoice != null;
#else
                return false;
#endif
            }
        }
        /// <summary>候補を渡さない場面 (休憩・門・イベント) の答え。 出さない時は <see cref="GameHooks.NoAdvice"/>。</summary>
        private static int Ask(string kind) => AdviceAllowed ? GameHooks.AdviseChoice(kind, null) : GameHooks.NoAdvice;
        private static readonly Color32 AdviceInk = new Color32(0x58, 0xe0, 0xf0, 255);

        private static void Advise(ScreenDef d, string kind, IReadOnlyList<string> offers, string skipAction = null)
        {
            if (!AdviceAllowed || offers == null || offers.Count == 0) return;
            int pick = GameHooks.AdviseChoice(kind, offers);
            if (pick == GameHooks.NoAdvice || (pick < 0 && skipAction == null) || pick >= offers.Count) return;
            d.adviceLabel = "ULTRA"; d.advice = pick; d.adviceBtn = pick < 0 ? skipAction : null;
        }

        private static ScreenDef New(string title, string sub = null, int w = 360)
            => new ScreenDef { id = "phase", jp = true, plate = true, title = title, sub = sub, w = w };

        private static ModalBtn B(string label, string action, bool primary = false) => new ModalBtn { label = label, action = action, primary = primary };

        private static int SlicePage(int total, int perPage, ref int page, out int first, out int count)
        {
            int pages = Mathf.Max(1, (total + perPage - 1) / perPage);
            page = Mathf.Clamp(page, 0, pages - 1);
            first = page * perPage;
            count = Mathf.Min(perPage, total - first);
            return pages;
        }

        private static void AddNextPageButton(ScreenDef d, int page, int pages)
        {
            if (pages > 1) d.buttons.Add(B("次の頁 " + (page + 1) + "/" + pages, "page"));
        }

        private ScreenDef Build(GameManager gm, GameManager.GamePhase ph)
        {
            var run = gm.Run;
            if (run != null && run.pendingWeaponIds.Count > 0 && ph != GameManager.GamePhase.Combat && ph != GameManager.GamePhase.BattleResult) return WeaponSwap(gm);
            if (run != null && run.pendingTerminalOffer.Count > 0 && ph != GameManager.GamePhase.Combat && ph != GameManager.GamePhase.BattleResult)
                return TerminalReward(gm);      // 山札 (ADR-0014) の報酬
            _termDeckView = false;
            if (ph == GameManager.GamePhase.MapNavigation && gm.PendingStartingPassiveChoices.Count > 0) return StartingPick(gm);
            if (ph == GameManager.GamePhase.MapNavigation && gm.PendingEventPassiveOffers.Count > 0) return EventPassivePick(gm);
            if (ph == GameManager.GamePhase.MapNavigation && gm.PendingEventDiceOffers.Count > 0) return EventDicePick(gm);
            // イベントの「山札から端子を抜く」(2026-11-21): 休憩で抜く時と同じ山札の一覧
            if (ph == GameManager.GamePhase.MapNavigation && gm.PendingEventTerminalRemovals > 0) { _termPick = TermPick.EventRemove; return TerminalDeckList(gm); }
            if (ph == GameManager.GamePhase.MapNavigation && gm.PendingChallengeTiers.Count > 0) return ChallengePick(gm);
            switch (ph)
            {
                case GameManager.GamePhase.ShopVisit: return Shop(gm);
                case GameManager.GamePhase.EventEncounter: return Event(gm);
                case GameManager.GamePhase.Reward: return Reward(gm);
                case GameManager.GamePhase.RestStop: return Rest(gm);
                case GameManager.GamePhase.TreasureOpen:
                {
                    // 宝箱の中身は、 箱の開く演出と札 1 枚で出す (2026-12-07)。 空の箱・支給の秘宝は文の窓のまま
                    string tid = gm.LastTreasureItemId, sum = gm.LastTreasureSummary ?? "";
                    if (!string.IsNullOrEmpty(tid))
                    {
                        var c = new ScreenDef { id = "phase", jp = true, title = "宝箱", w = Game2DLayout.Width, h = Game2DLayout.Height, cards = true, chest = true, plate = true, bare = true };
                        c.Items.Add(OfferRow(tid));
                        if (gm.LastTreasureGold > 0) c.chestGold = "+" + gm.LastTreasureGold + "G";
                        // 秘宝は、 この画面で受け取るか見送るかを選ぶ (預かっている提示がこの箱の 1 品だけの時。 ほかの提示が先に残っていれば、 今までどおり地図へ戻ってから)
                        var po = gm.PendingEventPassiveOffers; int nl = sum.IndexOf((char)10); bool pick = po.Count > 0, here = po.Count == 1 && po[0].Count == 1 && po[0][0] == tid;
                        c.footer = nl >= 0 ? sum.Substring(nl + 1).Replace((char)10, ' ') : null;
                        c.buttons.Add(B(pick && !here ? "次へ" : "受け取る", "ok", true));
                        if (here) { c.buttons.Add(SkipButton(po[0])); Advise(c, GameHooks.AdviceOffer, po[0], "skip"); }
                        c.onAction = (a, _) =>
                        {
                            if (here && gm.PendingEventPassiveOffers.Count == 1) gm.ResolveEventPassiveOffer(a == "skip" ? -1 : 0);
                            gm.ConfirmTileEvent(); Refresh();
                        };
                        return c;
                    }
                    var d = New("宝箱"); d.body = string.IsNullOrEmpty(sum) ? "宝箱を開けた。" : sum;
                    d.buttons.Add(B("受け取る", "ok", true));
                    d.onAction = (a, _) => { gm.ConfirmTileEvent(); Refresh(); };
                    return d;
                }
                case GameManager.GamePhase.ExchangeTile:
                {
                    // 2026-11-20 (system-overhaul-spec §4-2): いちばん低いレア度の秘宝から差し出す 1 つを選び、 受け取る秘宝は地図へ戻ってから 2 択で選ぶ
                    const int ExchangePerPage = 8;
                    var give = gm.ExchangeGiveCandidates(); bool can = give.Count > 0;
                    int pages = SlicePage(give.Count, ExchangePerPage, ref _exchangePage, out int first, out int cnt);
                    var d = New("交換", can ? "候補 " + give.Count + " 品" : null, can ? 460 : 400);
                    if (can)
                    {
                        d.cols = 2;
                        d.body = "差し出す秘宝を 1 つ選ぶ。 上のレア度の秘宝 " + GameManager.ExchangeChoices + " つから 1 つ受け取る。";
                        d.bodyLines = 2;
                        for (int k = 0; k < cnt; k++)
                        {
                            string id = run.ownedPassiveItems[give[first + k]];
                            var data = ItemDatabase.Instance?.GetItem(id);
                            d.Items.Add(new ModalItem
                            {
                                name = ItemDatabase.DisplayNameOf(data, id),
                                desc = data?.description,
                                icon = data != null ? data.id : id,
                                rarity = data != null ? data.rarity : (ItemRarity?)null,
                            });
                        }
                        d.buttons.Add(B("差し出す", "swap", true));
                        AddNextPageButton(d, _exchangePage, pages);
                        if (AdviceAllowed)
                        {
                            var giveIds = new List<string>(); foreach (int idx in give) giveIds.Add(run.ownedPassiveItems[idx]);
                            int pick = GameHooks.AdviseChoice(GameHooks.AdviceTrade, giveIds);
                            if (pick >= first && pick < first + cnt) { d.adviceLabel = "ULTRA"; d.advice = pick - first; }
                        }
                    }
                    else
                    {
                        d.body = "手持ちで最も低いレア度の秘宝を 1 つ差し出し、 上位レア度の秘宝 " + GameManager.ExchangeChoices + " つから 1 つを受け取る場所。\n今は渡せる秘宝が無い。";
                        d.bodyLines = 3;
                    }
                    d.buttons.Add(B("通り過ぎる", "skip", !can));
                    d.onAction = (a, sel) =>
                    {
                        if (a == "page") { _exchangePage = (_exchangePage + 1) % pages; Refresh(); return; }
                        if (a == "swap" && cnt > 0) gm.DoExchangeTile(first + Mathf.Clamp(sel, 0, cnt - 1));
                        else gm.SkipExchangeTile();
                        Refresh();
                    };
                    return d;
                }
                case GameManager.GamePhase.FloorClear:
                {
                    // ボスを倒した直後の場面があれば、 それを先に読ませる (6 層・灰燼の王 → 椅子)。
                    // 通常層 (AftermathOf == null) は FloorClear 確認窓を挟まず即座に次層ロードへ進める。
                    string after = Endings.AftermathOf(run);
                    if (after == null && GameManager.ShouldAutoSkipFloorClear(run, GameHooks.BotDriving, Application.isBatchMode, Application.isPlaying))
                    {
                        gm.ConfirmFloorClear();
                        return null;
                    }
                    int relicCnt = CountRelics(run);
                    string stats = "HP " + run.playerHP + "/" + run.playerMaxHP + "  物資 " + run.provision + "/" + run.provisionCap + "  所持金 " + run.coins + "G\n"
                                 + "勝利 " + run.totalWins + " 勝 / 戦闘 " + run.totalBattles + " 戦  秘宝 " + relicCnt + " 個  経過 " + run.totalTurns + " ターン";
                    var d = New("層を抜けた", LayerTitles.FloorLabel(run.currentFloor), 420);
                    d.body = after != null ? after + "\n\n" + stats + "\n次の層へ降りる。" : stats + "\n\n次の層へ降りる。";
                    d.bodyLines = after != null ? 10 : 5;
                    d.buttons.Add(B("次の層へ", "ok", true));
                    d.onAction = (a, _) => { gm.ConfirmFloorClear(); Refresh(); };
                    return d;
                }
                case GameManager.GamePhase.GateRitual: return Gate(gm);
                case GameManager.GamePhase.RiftChoice:
                {
                    var d = New("裂け目の前", "最終選択", 460);
                    d.body = "ヴェスカは倒れた。 裂け目の前に立っている。\n"
                           + "・閉じる: 自分と遺物の山を対価に、 こちら側と向こう側の帳尻を合わせる。\n"
                           + "・閉じない: 大穴の広がる速さを見るに、 亡びは孫の孫より遠い。";
                    d.bodyLines = 5;
                    d.Items.Add(new ModalItem { name = "裂け目を閉じる" });
                    d.Items.Add(new ModalItem { name = "裂け目を閉じない" });
                    d.footer = "この選択は取り消せない。 選んだ道で結末が決まる。";
                    d.buttons.Add(B("決める", "do", true));
                    d.onAction = (a, sel) => { if (a == "do") gm.ChooseRiftFate(sel == 1); Refresh(); };
                    return d;
                }
                case GameManager.GamePhase.RunClear:
                case GameManager.GamePhase.GameOver:
                {
                    // 全画面の結果 (Game2DRunEndView): 窓を作り直しても演出が頭から始まらないよう、 ランごとに 1 つを使い回す
                    bool clear = ph == GameManager.GamePhase.RunClear;
                    if (_endView == null || _endRun != run)
                    {
                        _endRun = run;
                        var resolvedEnd = clear && run != null ? Endings.Resolve(run) : default;
                        _endView = new Game2DRunEndView
                        {
                            clear = clear,
                            title = clear ? "踏破" : "力尽きた",
                            backdropArt = clear ? (run != null ? Game2DEndingScreen.ArtNameFor(resolvedEnd.id) ?? "cross" : "cross") : null,
                            onRetry = () => { modal.CloseNow(); _open = false; gm.ReturnToTitle(); gm.StartNewRun(); Refresh(); },
                            onBoard = () => { modal.CloseNow(); _open = false; gm.ReturnToTitle(); Game2DMetaPanel.Open(); Refresh(); },
                            onDone  = () => { modal.CloseNow(); _open = false; gm.ReturnToTitle(); Game2DBoot.Replay(); Refresh(); },
                        };      // 板は滑らせずに消し、 タイトルへ戻る時だけ液晶を点け直す
                        if (run != null)
                        {
                            if (!clear) _endView.sub = !string.IsNullOrEmpty(run.DeathSummary) ? run.DeathSummary : LayerTitles.FloorLabel(run.currentFloor) + "で倒れた";
                            else
                            {
                                string wName = !string.IsNullOrEmpty(run.equippedWeaponId)
                                    ? WeaponLabel(run.equippedWeaponId) + (run.weaponPlus > 0 ? "+" : "")
                                    : null;
                                string kit = wName != null ? ClassLabel(run.playerClass) + " / " + wName : ClassLabel(run.playerClass);
                                _endView.sub = !string.IsNullOrEmpty(resolvedEnd.title) ? "結末〈" + resolvedEnd.title + "〉  " + kit : kit;
                            }
                            _endView.rows.Add(("到達", "第 ", run.currentFloor, " 層")); _endView.rows.Add(("戦闘", "", run.totalBattles, " 戦")); _endView.rows.Add(("勝利", "", run.totalWins, " 勝"));
                            _endView.rows.Add(("ターン", "", run.totalTurns, "")); _endView.rows.Add(("獲得トークン", "+", run.runEarnedTokens, ""));
                            _endView.chronicleLines.Clear();
                            var hl = GameLoop.RunDigest.RenderHighlights(run, 2);
                            if (hl != null) _endView.chronicleLines.AddRange(hl);
                            _endView.relics = new List<string>();
                            if (run.ownedPassiveItems != null)
                            {
                                var db = ItemDatabase.Instance;
                                foreach (var id in run.ownedPassiveItems)
                                {
                                    if (string.IsNullOrEmpty(id) || id == run.equippedWeaponId) continue;
                                    if (db?.GetItem(id)?.category == ItemCategory.Weapon) continue;
                                    _endView.relics.Add(id);
                                }
                            }
                        }
                    }
                    return new ScreenDef { id = "phase", jp = true, title = "", w = Game2DLayout.Width, h = Game2DLayout.Height, plate = true, bare = true, canvas = _endView };
                }
                default: return null;      // 地図・戦闘・戦闘結果・タイトルは別の画面
            }
        }

        private static string ClassLabel(ClassType cls) => cls switch
        {
            ClassType.Swordsman => "剣士",
            ClassType.Knight => "騎士",
            ClassType.Berserker => "狂戦士",
            ClassType.Assassin => "暗殺者",
            _ => "剣士",
        };

        private static int CountRelics(RunState run)
        {
            if (run?.ownedPassiveItems == null) return 0;
            var db = ItemDatabase.Instance;
            int n = 0;
            foreach (var id in run.ownedPassiveItems)
            {
                if (string.IsNullOrEmpty(id) || id == run.equippedWeaponId) continue;
                if (db?.GetItem(id)?.category == ItemCategory.Weapon) continue;
                n++;
            }
            return n;
        }

        private static string RunSubInfo(RunState run)
            => run == null ? "" : "HP " + run.playerHP + "/" + run.playerMaxHP + "  " + run.coins + "G";

        /// <summary>品の提示の行 (報酬・品を選ぶ・開幕の秘宝)。 呪物の賽の呪いの付いた品 (2026-11-25) は名前を赤にし、 右に「呪い」、 説明の頭に代価を出す。</summary>
        private static ModalItem OfferRow(string id)
        {
            var data = ItemDatabase.Instance?.GetItem(id);
            var it = new ModalItem
            {
                name = ItemDatabase.DisplayNameOf(data, id),
                desc = data?.description,
                icon = data != null ? data.id : id,
                rarity = data != null ? data.rarity : (ItemRarity?)null,
                axis = !string.IsNullOrEmpty(data?.axis) ? data.axis : null,
            };
            // 呪い (2026-12-06・作者の指定): 説明の頭に足さず、 名前の下の赤い 1 行と、 カードの内側の赤い線で示す
            if (CombatSystem.DiePassives.IsCursedOffer(GameManager.Instance?.Run, id))
                it.curse = CombatSystem.DiePassives.CurseMark + " 最大HP−" + CombatSystem.DiePassives.CursedMaxHp;
            return it;
        }

        // ── 開幕の秘宝 (開幕パッシブ) の選択 (〈宝物庫〉r10: 何本目かで 2〜3 択) ──

        private ScreenDef StartingPick(GameManager gm)
        {
            var cands = gm.PendingStartingPassiveChoices[0];
            string sub = "残り " + gm.PendingStartingPassiveChoices.Count;
            if (gm.Run != null) sub += "  " + RunSubInfo(gm.Run);
            var d = New("開幕の秘宝", sub, 460); d.cards = true;
            d.body = "このランに持っていく秘宝を 1 つ選ぶ。";
            foreach (var id in cands) d.Items.Add(OfferRow(id));
            d.buttons.Add(B("選ぶ", "pick", true));
            d.buttons.Add(SkipButton(cands));
            d.onAction = (a, sel) => { if (a == "pick" || a == "skip") gm.ResolveStartingPassive(a == "skip" ? -1 : Mathf.Clamp(sel, 0, cands.Count - 1)); Refresh(); };
            return d;
        }

        // ── イベントの「パッシブアイテムをNつから選ぶ」(2026-11-12)。 開幕パッシブの選択と同じ形 ──

        private ScreenDef EventPassivePick(GameManager gm)
        {
            var cands = gm.PendingEventPassiveOffers[0];
            string rem = gm.PendingEventPassiveOffers.Count > 1 ? "残り " + gm.PendingEventPassiveOffers.Count : null;
            string info = RunSubInfo(gm.Run);
            string sub = string.IsNullOrEmpty(rem) ? (string.IsNullOrEmpty(info) ? null : info) : (string.IsNullOrEmpty(info) ? rem : rem + "  " + info);
            var d = New("品を選ぶ", sub, 460); d.cards = true;
            d.body = cands.Count > 1 ? "差し出された品から 1 つ選ぶ。 見送ればゴールドになる。" : "受け取るか、 見送ってゴールドにする。";
            foreach (var id in cands) d.Items.Add(OfferRow(id));
            d.buttons.Add(B(cands.Count > 1 ? "選ぶ" : "受け取る", "pick", true));
            d.buttons.Add(SkipButton(cands));
            Advise(d, GameHooks.AdviceOffer, cands, "skip");
            d.onAction = (a, sel) => { if (a == "pick" || a == "skip") gm.ResolveEventPassiveOffer(a == "skip" ? -1 : Mathf.Clamp(sel, 0, cands.Count - 1)); Refresh(); };
            return d;
        }

        /// <summary>秘宝の提示の「見送る（+NG）」(見送り換金・full-item-rework-spec §1-3)。 額は提示の中で一番高いレア度の額 (ItemSystem.AxisPool.SkipGoldFor)。</summary>
        private static ModalBtn SkipButton(IEnumerable<string> cands) => B("見送る（+" + ItemSystem.AxisPool.SkipGoldFor(cands) + "G）", "skip");

        // ── イベントの「賽を提示して交換」(2026-11-20)。 品の選択と同じ形・面を見せて、 替えるか「やめる」 ──

        private ScreenDef EventDicePick(GameManager gm)
        {
            var cands = gm.PendingEventDiceOffers[0];
            string curDie = EquippedDie.IdOf(gm.Run);
            var d = New("賽を替える", "今の賽: " + EquippedDie.Label(curDie) + "（面 " + string.Join(" ", EquippedDie.FacesOf(curDie)) + "）", 460);
            d.cards = true;
            d.note = "賽を替える ― 入れ替えると前の賽は手元に残らない";
            d.body = "差し出された賽と、 今の賽を入れ替えられる。 前の賽は手元に残らない。";
            foreach (var id in cands)
            {
                var data = ItemDatabase.Instance?.GetItem(id);
                d.Items.Add(new ModalItem { name = EquippedDie.Label(id), art18 = Game2DDiceSkins.Of(id).Img(5), desc = "面 " + string.Join(" ", EquippedDie.FacesOf(id)) + (string.IsNullOrEmpty(data?.description) ? "" : "。 " + data.description) });
            }
            d.buttons.Add(B("替える", "pick", true));
            d.buttons.Add(B("やめる", "keep"));
            d.onAction = (a, sel) => { gm.ResolveEventDiceOffer(a == "pick" ? Mathf.Clamp(sel, 0, cands.Count - 1) : -1); Refresh(); };
            return d;
        }

        // ── 挑戦カード (docs/GAME.md §23-25): 層の入口で 2 枚から 1 枚。 選んだカードのデバフとバフを両方受ける ──

        private ScreenDef ChallengePick(GameManager gm)
        {
            var offer = gm.ChallengeOffer; int tier = gm.PendingChallengeTiers[0];
            bool sin = tier >= MetaProgression.ChallengeCards.SinTier;
            string sub = (sin ? "七つの大罪" : "Tier " + Game2DModal.ChallengeRomanOf(tier))
                       + (gm.PendingChallengeTiers.Count > 1 ? "  残り " + gm.PendingChallengeTiers.Count : "")
                       + (gm.Run != null ? "  " + RunSubInfo(gm.Run) : "");
            var d = New(sin ? "大罪をひとつ背負う" : "試練をひとつ選ぶ", sub, 460);
            d.body = sin ? "裏の恩恵は無い。 5 層の間、 背負った罪が効き続ける。" : "選んだ札のデバフとバフを、 両方受ける。";
            d.bodyLines = 1;
            d.rowH = Game2DModal.ChallengeRowH;
            if (offer != null)
                foreach (var card in offer)
                {
                    MetaProgression.ChallengeCards.Split(card, out var deb, out var buf);
                    d.Items.Add(SinOrCardItem(tier, deb, buf));
                }
            d.buttons.Add(B("受ける", "pick", true));
            Advise(d, GameHooks.AdviceChallenge, offer);
            d.onAction = (a, sel) => { if (a == "pick") gm.ResolveChallengePick(Mathf.Clamp(sel, 0, d.Items.Count - 1)); Refresh(); };
            return d;
        }

        /// <summary>挑戦カードの行 (大罪は裏なし・2 段目はフレーバーの一節)。 持ち物のステータスの頁も使う。</summary>
        internal static ModalItem SinOrCardItem(int tier, MetaProgression.ChallengeCards.Card deb, MetaProgression.ChallengeCards.Card buf)
        {
            if (buf == null && deb != null && MetaProgression.ChallengeCards.IsSin(deb.kind))
                return new ModalItem { challengeTier = 4, deb = MetaProgression.ChallengeCards.Text(deb), buf = null, sub = FirstLine(MetaProgression.ChallengeCards.Flavor(deb)) };
            return new ModalItem { challengeTier = tier, deb = MetaProgression.ChallengeCards.Text(deb), buf = MetaProgression.ChallengeCards.Text(buf) };
        }

        private static string FirstLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            int nl = s.IndexOf((char)10);
            return (nl >= 0 ? s.Substring(0, nl) : s).Trim();
        }

        // ── 休憩 ──
        //   休む / 多めに休む (ターンが進む) / 鍛える / 山札から抜く / 端子を強化する (2026-11-20)。 どれも 1 回の休憩で 1 つだけ (面を外すは 2026-11-18 に削除・ADR-0015)。

        private ScreenDef Rest(GameManager gm)
        {
            var run = gm.Run;
            Game2DTutorial.Request(TutorialTopics.Equip);      // 手引き「装備と強化」: 初めて休憩に入った (武器の強化・面を外す)
            if (_termPick == TermPick.Rest || _termPick == TermPick.RestUpgrade) return TerminalDeckList(gm);
            int moreTurns = MapSystem.FreeMove.FreeMapParams.RestMoreTurns;
            int moreProv = MapSystem.FreeMove.FreeMapParams.RestMoreProvision;
            bool canMore = gm.CanRestHealMore;
            var sim = gm.FreeMap;
            bool inStorm = sim != null && sim.StormMode && sim.InStorm(sim.Me);
            int stormDmg = inStorm ? MapSystem.FreeMove.FreeMapParams.StormHpAt(sim.Floor) * moreTurns : 0;
            float restBonus = run.nextRestHealBonusPct > 0 ? run.nextRestHealBonusPct / 100f : 0f;
            int moreHealAmt = Mathf.CeilToInt(run.playerMaxHP * (MapSystem.FreeMove.FreeMapParams.RestMoreRatio + restBonus) * MetaProgression.MetaDebuffApplicator.GetHealMultiplier());
            int hpAfterMore = Mathf.Min(run.playerMaxHP, run.playerHP + Mathf.Max(0, moreHealAmt));
            bool stormLethal = inStorm && stormDmg > 0 && hpAfterMore <= stormDmg;

            // 全画面 (2026-12-07): 背景の絵 + 結果の見込み + アイコン付きのボタン (Game2DRestView)。 押すと選ぶだけ・決めるのは真ん中の板
            bool canTerm = gm.CanRemoveTerminal; int deckN = run.terminalDeck != null ? run.terminalDeck.Count : 0;
            int upCost = GameManager.TerminalUpgradeCost(run); bool anyUp = GameManager.HasUpgradableTerminal(run), canUp = anyUp && run.weaponMaterials >= upCost;
            int wCost = GameManager.WeaponUpgradeCost(run); bool wMaxed = wCost == int.MaxValue, canForge = !wMaxed && run.weaponMaterials >= wCost;
            int healAmt = gm.RestHealPreview;
            var v = _restView;
            if (_restInitSel) { _restInitSel = false; v.ResetForVisit(DefaultRestSel(run, canUp, canTerm)); }
            v.hp = run.playerHP; v.maxHp = run.playerMaxHP; v.provision = run.provision; v.materials = run.weaponMaterials;
            v.opts = new List<Game2DRestView.Opt>
            {
                new Game2DRestView.Opt { name = "休む", icon = "rest_heal", hpGain = Mathf.Max(1, healAmt), desc = "ターンも物資も使わない",
                    note = "HP +" + (Mathf.Min(run.playerMaxHP, run.playerHP + healAmt) - run.playerHP), noteTone = Game2DKit.Green },
                new Game2DRestView.Opt { name = "多めに休む", icon = "rest_more", off = !canMore, hpGain = canMore ? Mathf.Max(1, moreHealAmt) : 0,
                    desc = canMore ? "物資 " + moreProv + " と " + moreTurns + " ターンを使う (追跡者が動く)" : "物資が足りない (" + moreProv + " 要る)",
                    warn = stormDmg > 0 ? "嵐で -" + stormDmg + " HP" + (stormLethal ? "・回復しても力尽きる" : "") : null,
                    note = canMore ? "物資" + moreProv + "・" + moreTurns + "ターン" : "物資が足りない", noteTone = canMore ? (stormLethal ? Game2DKit.Red : Game2DKit.Gold) : Game2DKit.Red },
                new Game2DRestView.Opt { name = "鍛える", icon = "rest_forge", off = !canForge,
                    desc = wMaxed ? "装備中の武器は最大まで強化されている。" : canForge ? "素材 " + wCost + " を使って武器を強化する (余剰があれば最大 2 段まで)。" : "素材が足りない (" + wCost + " 要る・所持 " + run.weaponMaterials + ")。",
                    note = wMaxed ? "最大強化" : canForge ? "素材 " + wCost : "素材 " + wCost + " が要る", noteTone = canForge ? Game2DKit.Dim : Game2DKit.Red },
                new Game2DRestView.Opt { name = "山札から抜く", icon = "rest_trim", off = !canTerm, verb = "抜く札を選ぶ",
                    desc = canTerm ? "回復の代わりに、 山札からカードを 1 枚、 この先ずっと抜く。" : "山札が下限の枚数 (" + CombatSystem.TerminalCards.MinDeckSize + ") を下回る抜き方はできない。",
                    note = canTerm ? "山札 " + deckN + " 枚" : "抜けない", noteTone = canTerm ? Game2DKit.Dim : Game2DKit.Red },
                new Game2DRestView.Opt { name = "カードを強化する", icon = "rest_upgrade", off = !canUp, verb = "強化する札を選ぶ",
                    desc = !anyUp ? "山札に強化できるカードが無い。" : canUp ? "素材 " + upCost + " を使って、 山札のカードを 1 枚、 この先ずっと強化する。" : "素材が足りない (" + upCost + " 要る)。",
                    note = !anyUp ? "強化できない" : canUp ? "素材 " + upCost : "素材 " + upCost + " が要る", noteTone = canUp ? Game2DKit.Dim : Game2DKit.Red },
            };
            int adv = Ask(GameHooks.AdviceRest), advOpt = adv >= 200 ? 3 : adv >= 100 ? 4 : adv;      // 手の番号 → ボタンの並び (抜く = 3・強化 = 4)
            if (adv != GameHooks.NoAdvice && advOpt >= 0 && advOpt < v.opts.Count)
            {
                var o = v.opts[advOpt]; o.note = "ULTRA の手"; o.noteTone = AdviceInk;
                if (adv >= 100 && adv % 100 < deckN) o.desc += " ULTRA: 〈" + CombatSystem.TerminalCards.DisplayNameOf(run.terminalDeck[adv % 100]) + "〉";
            }
            v.onPick = sel =>
            {
                switch (sel)
                {
                    case 1: gm.RestHealMore(); break;
                    case 2: if (canForge) gm.RestUpgrade(); break;
                    case 3: _termPick = TermPick.Rest; _termDeckPage = 0; break;
                    case 4: _termPick = TermPick.RestUpgrade; _termDeckPage = 0; break;
                    default: gm.RestHeal(); break;
                }
                Refresh();
            };
            return new ScreenDef { id = "phase", jp = true, title = "休憩", w = Game2DLayout.Width, h = Game2DLayout.Height, plate = true, bare = true, canvas = v };
        }

        private readonly Game2DRestView _restView = new Game2DRestView();
        private bool _restInitSel;

        /// <summary>休憩フェーズ初回表示時の自動フォーカス先:
        /// HP 減なら 0 (休む)、 HP 満タン時は 2 (鍛える) → 4 (カードを強化する) → 3 (山札から抜く) → 0 (休む) の順。</summary>
        private static int DefaultRestSel(RunState run, bool canUp, bool canTerm)
        {
            if (run == null || run.playerHP < run.playerMaxHP) return 0;
            int wcost = GameManager.WeaponUpgradeCost(run);
            if (wcost != int.MaxValue && run.weaponMaterials >= wcost) return 2;
            if (canUp) return 4;
            if (canTerm) return 3;
            return 0;
        }

        // ── ショップ ──
        //   買う画面: 棚の品 + どの店にもある売り物 (物資の包・囮罠)。 売る画面: 所持品 (パッシブ・消耗品・強化素材) を頁で送る。
        //   強盗は 2 度押しで確定 (商人との戦闘になり、 以降の店の値段が上がる・1 ラン 1 回・整備パネルで解禁)。

        private bool _shopSell, _shopSupply, _robArmed;
        private int _sellPage;
        private const int SellPerPage = 10;

        private struct SellEntry { public ShopManager.SellSource src; public int index, count; public string name, baseName, desc, icon, price; public ItemRarity? rarity; }

        private static List<SellEntry> SellList(RunState run)
        {
            var l = new List<SellEntry>();
            if (run.ownedPassiveItems != null)
            {
                var map = new Dictionary<string, int>();
                for (int i = 0; i < run.ownedPassiveItems.Count; i++)
                {
                    string id = run.ownedPassiveItems[i];
                    if (id == run.equippedWeaponId || !ItemIds.CanSell(id)) continue;      // 装備中の武器・手放せない品は売らせない (ShopManager.TrySell と同じ判定)
                    if (map.TryGetValue(id, out int pos)) { var e = l[pos]; e.count++; e.name = e.baseName + " ×" + e.count; l[pos] = e; }
                    else { map[id] = l.Count; l.Add(Entry(ShopManager.SellSource.Passive, i, id)); }
                }
            }
            if (run.ownedConsumables != null)
            {
                var map = new Dictionary<string, int>();
                for (int i = 0; i < run.ownedConsumables.Count; i++)
                {
                    string id = run.ownedConsumables[i];
                    if (map.TryGetValue(id, out int pos)) { var e = l[pos]; e.count++; e.name = e.baseName + " ×" + e.count; l[pos] = e; }
                    else { map[id] = l.Count; l.Add(Entry(ShopManager.SellSource.Consumable, i, id)); }
                }
            }
            if (run.weaponMaterials > 0)
            {
                string nm = run.weaponMaterials > 1 ? "強化素材 ×" + run.weaponMaterials : "強化素材";
                l.Add(new SellEntry { src = ShopManager.SellSource.WeaponMaterial, index = 0, count = run.weaponMaterials, name = nm, baseName = "強化素材", desc = "[素材] 1 つ売る。", icon = ItemIds.IconMaterial, price = ShopManager.WeaponMaterialSellPrice + "G" });
            }
            return l;
        }

        private static SellEntry Entry(ShopManager.SellSource src, int i, string id)
        {
            var data = ItemDatabase.Instance?.GetItem(id);
            string baseNm = ItemDatabase.DisplayNameOf(data, id);
            string kindTag = src == ShopManager.SellSource.Consumable ? "[消耗品] " : "[秘宝] ";
            // 売値は ShopManager.SellRange (売却・BOT と同じ口)。 売値 0G の品 (items.json の noSellValue) は「0G」と出て、 売れば 0G が入る
            return new SellEntry { src = src, index = i, count = 1, name = baseNm, baseName = baseNm, desc = kindTag + (data?.description ?? ""), icon = data != null ? data.id : id, price = ShopManager.SellPriceLabel(id), rarity = data != null ? data.rarity : (ItemRarity?)null };
        }

        private ScreenDef Shop(GameManager gm)
        {
            Game2DTutorial.Request(TutorialTopics.Shop);      // 手引き「ショップ」: 初めてショップに入った
            if (_termPick != TermPick.None) return TerminalDeckList(gm);
            if (_shopTerm && !_shopSell) return ShopTerminals(gm);
            if (_shopAxis && !_shopSell) return ShopAxisReroll(gm);
            return _shopSell ? ShopSell(gm) : ShopBuy(gm);
        }

        // ── 店の窓の上の帯 (2026-12-07): 行き先は上の札 (棚・補給・カード・売る)、 右に手持ち。 下に行商人の顔と 1 行台詞。 どの頁でも同じ ──
        private static readonly string[] ShopTabs = { "棚", "補給", "カード", "売る" }, ShopTabActs = { "tab_shelf", "tab_supply", "tab_term", "tab_sell" };
        private static readonly RectInt MerchantFaceCrop = new RectInt(23, 0, 22, 22);
        private static readonly string[] MerchantEnterLines =
        {
            "「……品物は揃っている」",
            "「足元に、影は無い。」",
            "「金があるなら、見せてみろ」",
            "「掘り出し物なら、棚にある」",
        };
        private string _shopLine;
        private int _shopBuyCount;

        private static string MerchantWelcome(RunState run)
        {
            if (run != null && run.shopRobberyDone) return "「……前のツケは乗せてある」";
            int idx = run != null ? Mathf.Abs(run.currentFloor + run.totalBattles) % MerchantEnterLines.Length : 0;
            return MerchantEnterLines[idx];
        }

        private string MerchantBuyLine() => (++_shopBuyCount % 2 == 1) ? "「いい目利きだ」" : "「毎度あり。大事に使え」";

        private ScreenDef ShopDef(GameManager gm, int tab, string extraLabel = null, string extraValue = null)
        {
            var run = gm.Run;
            var d = new ScreenDef
            {
                id = "phase", jp = true, w = 460, plate = true,
                topTabs = ShopTabs, topTabActs = ShopTabActs, topTab = tab,
                portrait = "shady_merchant", portraitCrop = MerchantFaceCrop, portraitSpeaker = "行商人",
                portraitLine = string.IsNullOrEmpty(_shopLine) ? MerchantWelcome(run) : _shopLine,
            };
            if (extraLabel != null)
            {
                d.head.Add(new HeadSeg { label = extraLabel, value = extraValue });
                d.head.Add(new HeadSeg { label = "物資", value = run.provision + "/" + run.provisionCap });
            }
            else if (tab == 0)
            {
                // 4-A 確定仕様 (P-27): 棚頁限定で「出現キーワード」＋4 枠ロック時は錠前アイコン＋Amber 色＋ホバー 1 行説明 (幅 460 収まりのため棚頁は物資を省き、 補給/カード/売る頁へ配置)
                bool kwLocked = ItemSystem.AxisPool.IsLocked(run);
                d.head.Add(new HeadSeg
                {
                    label = "出現キーワード",
                    value = ItemSystem.AxisPool.SlotsLabel(run),
                    locked = kwLocked,
                    tip = kwLocked
                        ? "出現キーワード（ロック済）: この 4 種と枠外（金・なし）の秘宝・カードのみ出現する"
                        : "出現キーワード: 秘宝を拾うと枠が埋まり、 4 枠そろうと出現がその 4 種に絞られる",
                });
            }
            else
            {
                d.head.Add(new HeadSeg { label = "物資", value = run.provision + "/" + run.provisionCap });
            }
            d.head.Add(new HeadSeg { value = run.coins + "G", tone = Game2DKit.Gold, coin = true });
            return d;
        }

        /// <summary>店の頁に Ultra の次の手を出す (デバッグ)。 その頁に相手があれば囲み (棚の品・振り直し・補給の行・店を出る)、 無ければ上の帯に言葉で。</summary>
        private static void ShopAdvise(ScreenDef d, RunState run, int tab)
        {
            int a = Ask(GameHooks.AdviceShop); if (a == GameHooks.NoAdvice) return;
            d.adviceLabel = "ULTRA";
            if (a == -2) d.adviceBtn = "leave";
            else if (tab == 0 && a == -1) d.adviceBtn = "reroll";
            else if (tab == 0 && a >= 0 && a < 100) d.advice = a;
            else if (tab == 1 && (a == -3 || a == -4)) d.advice = a == -3 ? 0 : 1;
            else      // 相手が別の頁にある手: 上の帯の左の欄 (出現) を、 行き先の頁の名前つきの言葉に差し替える
            {
                d.adviceLabel = null;
                string where = a == -3 || a == -4 ? "補給" : a >= 200 ? "カード" : a >= 100 ? "売る" : "棚";
                d.head[0] = new HeadSeg { label = "ULTRA", value = where + "で " + ShopAdviceText(run, a), tone = AdviceInk };
            }
        }

        /// <summary>店の手の番号 (GameHooks.AdviceShop) を画面の言葉へ。</summary>
        private static string ShopAdviceText(RunState run, int a)
        {
            string Item(string id) => "〈" + ItemDatabase.DisplayNameOf(ItemDatabase.Instance?.GetItem(id), id) + "〉";
            var inv = ShopManager.Instance != null ? ShopManager.Instance.Current : null;
            if (a == -2) return "店を出る";
            if (a == -1) return "振り直す";
            if (a == -3) return "物資の包";
            if (a == -4) return "囮罠";
            if (a >= 300) return "抜く " + (run.terminalDeck != null && a - 300 < run.terminalDeck.Count ? "〈" + CombatSystem.TerminalCards.DisplayNameOf(run.terminalDeck[a - 300]) + "〉" : "");
            if (a >= 200) return "カードの棚 " + (a - 200 + 1) + " 番";
            if (a >= 100) return "売る " + (a - 100 < run.ownedPassiveItems.Count ? Item(run.ownedPassiveItems[a - 100]) : "");
            return "買う " + (inv?.slots != null && a >= 0 && a < inv.slots.Count && inv.slots[a] != null ? Item(inv.slots[a].itemId) : "");
        }

        /// <summary>上の札を押した: 行き先の頁へ。 扱ったら true。</summary>
        private bool ShopTab(GameManager gm, string a)
        {
            int k = System.Array.IndexOf(ShopTabActs, a); if (k < 0) return false;
            _robArmed = false; _weaponArmed = -1; _shopAxis = false;
            _shopSupply = k == 1; _shopTerm = k == 2; _shopSell = k == 3;
            if (_shopSell) _sellPage = 0;
            if (gm.ShopSellMode != _shopSell) gm.ToggleShopSellMode();
            modal?.ResetDoubleClick();
            return true;
        }

        private static ModalBtn LeaveBtn() => new ModalBtn { label = "店を出る", action = "leave", left = true };

        private static string SlotGroup(ShopSlotKind k)
            => k == ShopSlotKind.Passive ? "秘宝" : k == ShopSlotKind.Consumable ? "消耗品" : k == ShopSlotKind.Weapon ? "武器" : k == ShopSlotKind.Dice ? "賽" : "強化素材";

        // ── 軸指定リロール (2026-11-20・item-overhaul-spec §2-3) ──
        //   軸を 1 つ選んで振り直す。 値段は通常のリロール + ShopManager.AxisRerollSurcharge (回数は通常と共有)。 横の数は今の偏重 (軸の秘宝の数)。
        private bool _shopAxis;

        private ScreenDef ShopAxisReroll(GameManager gm)
        {
            var run = gm.Run; var sm = ShopManager.Instance; var inv = sm != null ? sm.Current : null;
            int price = sm != null ? sm.AxisRerollPrice : 0;
            var d = New("軸で振り直す", "所持金 " + run.coins + "G", 460); d.plate = true;
            d.body = "出現の枠 " + ItemSystem.AxisPool.SlotsLabel(run) + " の軸か金を選ぶ。 売れていない秘宝の前の " + ShopManager.AxisRerollGuaranteed + " 枠はその軸の品になり、 残りの枠とカードも出やすくなる。"; d.bodyLines = 2;
            var axList = new List<string>(run.lockedAxes) { ItemSystem.PassiveSkills.AxisRules.Gold };
            var axes = axList.ToArray();
            foreach (var ax in axes)
            {
                string word = ItemSystem.PassiveSkills.AxisRules.WordOf(ax);
                d.Items.Add(new ModalItem
                {
                    name = ax, value = (string.IsNullOrEmpty(word) ? "秘宝 " : word + " ") + ItemSystem.PassiveSkills.AxisRules.Count(run, ax),
                    desc = ax + "の秘宝" + (ax == ItemSystem.PassiveSkills.AxisRules.Gold ? "" : "とカード") + "が出やすくなる (秘宝の " + ShopManager.AxisRerollGuaranteed + " 枠は確定)。 値段は振り直し " + (inv != null ? inv.CurrentRerollPrice : 0) + "G + " + ShopManager.AxisRerollSurchargeFor(run) + "G。",
                    disabled = inv == null || price > run.coins,
                });
            }
            d.buttons.Add(new ModalBtn { label = "棚へ戻る", action = "back", left = true });
            d.buttons.Add(new ModalBtn { label = "振り直す", action = "axisroll", primary = true, value = price + "G" });
            d.onAction = (a, sel) =>
            {
                switch (a)
                {
                    case "axisroll":
                        if (sel < 0 || sel >= axes.Length) modal.ShowError("軸を選ぶ");
                        else if (gm.ShopReroll(axes[sel])) { _shopAxis = false; _shopLine = "「棚を入れ替えた。よく見ろ」"; }
                        else { modal.ShowError("振り直せない (所持金が足りない)"); _shopLine = "「……金が足りないな」"; }
                        break;
                    case "back": _shopAxis = false; break;
                }
                Refresh();
            };
            return d;
        }

        // ── 店の端子 (ADR-0014): 端子の棚 (山札に加える) と、 山札から 1 枚抜くサービス (店で抜くたびに値段が上がる) ──

        private bool _shopTerm;

        private ScreenDef ShopTerminals(GameManager gm)
        {
            var run = gm.Run; int deckN = run.terminalDeck != null ? run.terminalDeck.Count : 0;
            var d = ShopDef(gm, 2, "山札", deckN + " 枚");
            d.tiles = true; d.cols = Mathf.Max(1, GameManager.TerminalShopSlots);      // 大きなアイコン + 名前の升目 (2026-12-06)。 説明はアイコンを指すと出る
            d.doubleClickAction = "dbl_buy";
            var shelf = gm.TerminalShop;
            int affordable = ProvisionPayment.Affordable(run);
            foreach (var s in shelf)
            {
                var t = CombatSystem.TerminalCards.Get(s.id);
                d.Items.Add(new ModalItem
                {
                    name = CombatSystem.TerminalCards.DisplayNameOf(s.id), tone = t != null ? Game2DTerminalLook.KindColor(t.kind) : (Color32?)null,
                    value = s.sold ? "売切" : s.price + "G",
                    desc = t != null ? TermTipDesc(t, run) : null,
                    art18 = TerminalArt(s.id, t != null ? Game2DTerminalLook.KindColor(t.kind) : Game2DKit.Dim, s.sold),
                    disabled = s.sold || s.price > affordable, soldOut = s.sold,
                });
            }
            // 「山札から 1 枚抜く」は升目にせずボタンにする (4 つ目の升目にすると棚の 3 枚が狭くなる・2026-12-06)
            int price = gm.TerminalRemovePrice; bool canRemove = gm.CanRemoveTerminal;
            d.buttons.Add(LeaveBtn());
            d.buttons.Add(B("山札を見る", "deck"));
            d.buttons.Add(new ModalBtn { label = canRemove ? "1 枚抜く" : "抜けない", action = "remove", value = canRemove ? price + "G" : null,
                tip = canRemove ? "1 枚抜く: 山札からカードを 1 枚、 この先ずっと抜く。 抜くたびに値段が上がる" : "抜けない: 山札は下限 (" + CombatSystem.TerminalCards.MinDeckSize + " 枚)" });
            d.buttons.Add(new ModalBtn { label = "買う", action = "do", primary = true, selValue = true });
            bool ExecBuyTerminal(int idx)
            {
                if (idx < 0 || idx >= shelf.Count) return false;
                int before = run.coins;
                bool ok = gm.ShopBuyTerminal(idx);
                if (ok) { _shopLine = MerchantBuyLine(); modal.BuyFx(idx, before, before - run.coins, deckN + " 枚"); }
                else { modal.ShowError("買えない (所持金が足りない・売り切れ)"); _shopLine = shelf[idx].sold ? "「それはもう無い」" : "「……金が足りないな」"; }
                modal.ResetDoubleClick();
                return ok;
            }
            d.onAction = (a, sel) =>
            {
                if (ShopTab(gm, a)) { Refresh(); return; }
                switch (a)
                {
                    case "do":
                        ExecBuyTerminal(sel);
                        break;
                    case "dbl_buy":
                    {
                        if (sel < 0 || sel >= shelf.Count) return;
                        var slot = shelf[sel];
                        if (slot.sold || slot.price > ProvisionPayment.Affordable(run)) return;
                        if (run.shopDoubleClickSkipConfirm)
                        {
                            Game2DSfx.Play("ui_confirm");
                            ExecBuyTerminal(sel);
                            Refresh();
                            return;
                        }
                        string nm = CombatSystem.TerminalCards.DisplayNameOf(slot.id);
                        int pr = slot.price;
                        modal.OpenConfirm(
                            "購入確認",
                            "「" + nm + "」を " + pr + "G で買いますか？",
                            "このラン中は確認しない",
                            "買う", pr + "G", "やめる",
                            skip => { bool ok = ExecBuyTerminal(sel); if (skip && ok) run.shopDoubleClickSkipConfirm = true; Refresh(); },
                            () => modal.ResetDoubleClick());
                        return;
                    }
                    case "remove":
                        if (canRemove && price <= run.coins) { _termPick = TermPick.Shop; _termDeckPage = 0; }
                        else { modal.ShowError(canRemove ? "所持金が足りない" : "これ以上は抜けない"); _shopLine = canRemove ? "「……金が足りないな」" : "「それはもう無い」"; }
                        break;
                    case "deck": _termPick = TermPick.View; _termDeckPage = 0; break;
                    case "back": _shopTerm = false; break;
                    case "leave": _shopTerm = false; gm.ExitShop(); break;
                }
                Refresh();
            };
            ShopAdvise(d, run, 2);
            return d;
        }

        /// <summary>カードの店の吹き出しの本文: 印 (種類名は除く・種類は名前の色で分かり、 名前が種類名と同じ札だと「防御 / 防御」と重なる) → 効果。</summary>
        private static string TermTipDesc(CombatSystem.TerminalDef t, RunState run)
        {
            string marks = Game2DTerminalLook.Marks(t, run, withKind: false);
            return string.IsNullOrEmpty(marks) ? t.description : marks + "\n" + t.description;
        }

        /// <summary>カード絵 (<see cref="Game2DBattleLcd.CardArt"/>・62×36) の中央 36×36 を 18×18 サムネに縮小して升目の絵にする。</summary>
        internal static Color32[] TerminalArt(string id, Color32 kind, bool dim)
        {
            var art = Game2DBattleLcd.CardArt(id);
            if (art == null) return null;
            const int aw = BattleLcdLayout.ArtW, ah = BattleLcdLayout.ArtH;
            int xOff = (aw - ah) / 2;
            var a = new Color32[18 * 18];
            for (int j = 0; j < 18; j++)
            {
                int sy = ah - 1 - (j * 2 + 1);
                for (int i = 0; i < 18; i++)
                {
                    var p = art[sy * aw + xOff + i * 2];
                    a[j * 18 + i] = dim ? new Color32((byte)(p.r >> 1), (byte)(p.g >> 1), (byte)(p.b >> 1), 255) : p;
                }
            }
            return a;
        }

        private ScreenDef ShopBuy(GameManager gm)
        {
            var run = gm.Run; var sm = ShopManager.Instance; var inv = sm != null ? sm.Current : null;
            var d = ShopDef(gm, _shopSupply ? 1 : 0);
            // 棚はアイコン + 値段の升目 (2026-12-06・作者・名前と説明は指した時の吹き出し)。 5 列 × 2 段 (上 = 秘宝 5・下 = 消耗品 3 + 賽 1 + 強化素材)。
            //   武器の枠は棚から外し、 賽は 2 → 1 枠 (2026-12-06・ShopManager.Generate)。 並びは棚の順 (選んだ升目の番号 = 棚の枠の番号) のまま。 補給の頁は行のまま
            if (_shopSupply) d.cols = 2; else { d.tiles = true; d.cols = 5; }
            d.doubleClickAction = "dbl_buy";
            if (inv != null && !_shopSupply)
            {
                for (int i = 0; i < inv.slots.Count; i++)
                {
                    var s = inv.slots[i];
                    int price = sm.EffectiveSlotPrice(i, run, out bool tallyApplied, out int tradeIn);
                    bool sold = s.kind != ShopSlotKind.WeaponMaterial && s.sold;
                    bool canBuy = sm.CanBuySlot(i, run, out string blockReason);
                    string desc = SlotDesc(s);
                    if (tallyApplied && price < s.price) desc += "\n※ 〈合札〉適用中 (" + s.price + "G → " + price + "G)";
                    if (tradeIn > 0) desc += "\n※ 武器は 1 本だけ。 装備中の「" + WeaponLabel(run.equippedWeaponId) + "」を " + tradeIn + "G で下取りに出し、 差額で乗り換える";
                    if (s.kind == ShopSlotKind.Dice && !sold) desc += "\n※ 賽は 1 個だけ。 買うと今の賽「" + EquippedDie.Label(EquippedDie.IdOf(run)) + "」と入れ替わる（元に戻せない）";
                    if (!sold && !canBuy && s.kind == ShopSlotKind.Consumable && !ShopManager.CanAddConsumable(run))
                        desc += "\n※ 消耗品の所持上限に達しているため買えない";
                    d.Items.Add(new ModalItem
                    {
                        name = SlotName(s), desc = desc,
                        icon = SlotIcon(s), rarity = SlotRarity(s),
                        art18 = s.kind == ShopSlotKind.Dice && !string.IsNullOrEmpty(s.itemId) ? Game2DDiceSkins.Of(s.itemId).Img(5) : null,      // 賽はアイコンが無いので、 賽を替える画面と同じ面の絵
                        value = sold ? "売切" : tradeIn > 0 ? "差額 " + price + "G" : price + "G", soldOut = sold,
                        disabled = sold || !canBuy, group = SlotGroup(s.kind),
                    });
                }
            }
            // どの店にもある売り物 (棚とは別の頁。 棚は 12 品で窓が埋まる)
            int packs = sm != null ? sm.ProvisionPacksLeft : 0, packPrice = ShopManager.ProvisionPackPrice, lurePrice = MapSystem.FreeMove.FreeMapParams.ShopLurePrice;
            bool canAddCons = ShopManager.CanAddConsumable(run);
            if (_shopSupply) d.Items.Add(new ModalItem
            {
                name = "物資の包 (残り " + packs + ")", value = packPrice + "G", icon = ItemIds.IconProvisionPack,
                desc = "物資 +" + ShopManager.ProvisionPackAmount + "。 物資を補える売り物はこれだけ。 1 つの店で " + ShopManager.ProvisionPackStock + " 包まで。",
                disabled = packs <= 0 || run.coins < packPrice || run.provision >= run.provisionCap,
            });
            if (_shopSupply) d.Items.Add(new ModalItem
            {
                name = ItemDatabase.DisplayNameOf(ItemIds.Lure), value = lurePrice + "G", icon = ItemIds.Lure,
                desc = "航行で置くと、 追跡者を罠の方へ引きつける。 在庫に限りは無い。" + (!canAddCons ? "\n※ 消耗品の所持上限に達しているため買えない" : ""),
                disabled = run.coins < lurePrice || !canAddCons,
            });
            int packRow = _shopSupply ? 0 : -1, lureRow = _shopSupply ? 1 : -1;

            bool robOk = sm != null && !run.shopRobberyDone && MetaProgression.MetaBuffApplicator.IsShopRobberyUnlocked();
            // 下の帯 (2026-12-07): 出るは左に離す・主役は右に 1 つ (買う + 選んだ品の値段)。 振り直しは印のボタン (2026-12-06・作者)
            d.buttons.Add(LeaveBtn());
            if (robOk) d.buttons.Add(new ModalBtn { label = _robArmed ? "本当に強盗" : "強盗", action = "rob", left = true });
            if (inv != null && !_shopSupply) d.buttons.Add(new ModalBtn { mark = Game2DModal.MarkReroll, label = "棚", value = sm.RerollPrice + "G", action = "reroll", tip = "振り直す: 売れていない品を並べ替える" });
            if (inv != null && !_shopSupply) d.buttons.Add(new ModalBtn { mark = Game2DModal.MarkReroll, label = "軸", value = sm.AxisRerollPrice + "G", action = "axis", tip = "軸で振り直す: 軸を 1 つ選んで、 その軸の品が出やすいように並べ替える" });
            d.buttons.Add(new ModalBtn { label = "買う", action = "buy", primary = true, selValue = true });
            d.footer = _robArmed ? "強盗: 商人と戦う。 勝てば棚の品を奪う。 以降の店は値段 ×" + ShopManager.RobberySurcharge.ToString("0.#") + "。 もう一度押すと実行"
                     : _weaponArmed >= 0 ? "武器の乗り換え: 「" + WeaponLabel(run.equippedWeaponId) + "」を下取りに出す。 もう一度「買う」で買う" : null;
            bool ExecBuy(int selIdx, int prevArmed)
            {
                if (selIdx == packRow)
                {
                    bool okPack = sm != null && sm.TryBuyProvisionPack(run);
                    if (okPack) _shopLine = MerchantBuyLine();
                    else { modal.ShowError(run.provision >= run.provisionCap ? "物資は満タン" : "買えない (所持金が足りない・品切れ)"); _shopLine = run.provision >= run.provisionCap ? "「それ以上は持てまい」" : packs <= 0 ? "「それはもう無い」" : "「……金が足りないな」"; }
                    modal.ResetDoubleClick();
                    return okPack;
                }
                if (selIdx == lureRow)
                {
                    bool okLure = sm != null && sm.TryBuyLure(run);
                    if (okLure) _shopLine = MerchantBuyLine();
                    else if (!ShopManager.CanAddConsumable(run)) { modal.ShowError("消耗品の所持上限に達している"); _shopLine = "「それ以上は持てまい」"; }
                    else { modal.ShowError("買えない (所持金が足りない)"); _shopLine = "「……金が足りないな」"; }
                    modal.ResetDoubleClick();
                    return okLure;
                }
                if (_shopSupply) return false;
                // 武器は 1 本だけ: 別の武器を持っている時は、 1 度目の「買う」で入れ替えの警告を出し、 2 度目で買う
                if (inv != null && selIdx >= 0 && selIdx < inv.slots.Count && inv.slots[selIdx].kind == ShopSlotKind.Weapon && !inv.slots[selIdx].sold
                    && HoldsOtherWeapon(run, inv.slots[selIdx].itemId) && prevArmed != selIdx)
                { _weaponArmed = selIdx; modal.ShowToast("「" + WeaponLabel(run.equippedWeaponId) + "」を下取りに出して乗り換える"); modal.ResetDoubleClick(); return false; }
                _weaponArmed = -1;
                bool validSlot = inv != null && selIdx >= 0 && selIdx < inv.slots.Count;
                var slot = validSlot ? inv.slots[selIdx] : null;
                bool wasSold = slot != null && slot.kind != ShopSlotKind.WeaponMaterial && slot.sold;
                bool consFull = slot != null && slot.kind == ShopSlotKind.Consumable && !ShopManager.CanAddConsumable(run);
                string preBlock = null;
                if (validSlot && sm != null) sm.CanBuySlot(selIdx, run, out preBlock);
                int before = run.coins, matBefore = run.weaponMaterials, provBefore = run.provision;
                gm.ShopBuy(selIdx);
                bool bought = run.coins < before || run.provision < provBefore || run.weaponMaterials > matBefore || (validSlot && !wasSold && inv.slots[selIdx].sold);
                if (wasSold) { modal.ShowError("売り切れ"); _shopLine = "「それはもう無い」"; }
                else if (!bought && consFull) { modal.ShowError("消耗品の所持上限に達している"); _shopLine = "「それ以上は持てまい」"; }
                else if (!bought && validSlot)
                {
                    if (preBlock == "所持済み") { modal.ShowError("すでに所持している"); _shopLine = "「それはもう持っているだろう」"; }
                    else { modal.ShowError("買えない (" + (string.IsNullOrEmpty(preBlock) ? "所持金が足りない・売り切れ" : preBlock) + ")"); _shopLine = "「……金が足りないな」"; }
                }
                else if (bought) { _shopLine = MerchantBuyLine(); if (run.coins < before) modal.BuyFx(selIdx, before, before - run.coins); }
                modal.ResetDoubleClick();
                return bought;
            }
            d.onAction = (a, sel) =>
            {
                if (ShopTab(gm, a)) { Refresh(); return; }
                if (a != "rob") _robArmed = false;
                int armed = _weaponArmed; if (a != "buy" && a != "dbl_buy") _weaponArmed = -1;
                switch (a)
                {
                    case "buy":
                        ExecBuy(sel, armed);
                        break;
                    case "dbl_buy":
                    {
                        if (sel < 0 || sel >= d.Items.Count) return;
                        var it = d.Items[sel];
                        if (it.disabled || it.soldOut) return;
                        string buyName; int buyPrice;
                        bool isDiceOverwrite = false, isWeaponOverwrite = false;
                        if (sel == packRow) { buyName = "物資の包"; buyPrice = packPrice; }
                        else if (sel == lureRow)
                        {
                            if (!ShopManager.CanAddConsumable(run)) return;
                            buyName = ItemDatabase.DisplayNameOf(ItemIds.Lure); buyPrice = lurePrice;
                        }
                        else if (!_shopSupply && inv != null && sm != null && sel < inv.slots.Count)
                        {
                            if (!sm.CanBuySlot(sel, run, out _)) return;
                            var s = inv.slots[sel];
                            buyName = SlotName(s);
                            buyPrice = sm.EffectiveSlotPrice(sel, run);
                            isDiceOverwrite = s.kind == ShopSlotKind.Dice;
                            isWeaponOverwrite = s.kind == ShopSlotKind.Weapon && HoldsOtherWeapon(run, s.itemId);
                        }
                        else return;

                        bool irreversible = isDiceOverwrite || isWeaponOverwrite;
                        if (!irreversible && run.shopDoubleClickSkipConfirm)
                        {
                            Game2DSfx.Play("ui_confirm");
                            ExecBuy(sel, armed);
                            Refresh();
                            return;
                        }
                        if (irreversible)
                        {
                            string warnBody = isDiceOverwrite
                                ? "「" + buyName + "」を " + buyPrice + "G で買いますか？\n今の賽「" + EquippedDie.Label(EquippedDie.IdOf(run)) + "」と入れ替わります（元に戻せません）。"
                                : "「" + buyName + "」を " + buyPrice + "G で買いますか？\n装備中の「" + WeaponLabel(run.equippedWeaponId) + "」を下取りに出します。";
                            modal.OpenConfirm(
                                isDiceOverwrite ? "賽の入れ替え確認" : "武器の乗り換え確認",
                                warnBody,
                                null,
                                "買う", buyPrice + "G", "やめる",
                                _ => { ExecBuy(sel, sel); Refresh(); },
                                () => modal.ResetDoubleClick());
                            return;
                        }
                        modal.OpenConfirm(
                            "購入確認",
                            "「" + buyName + "」を " + buyPrice + "G で買いますか？",
                            "このラン中は確認しない",
                            "買う", buyPrice + "G", "やめる",
                            skip => { bool ok = ExecBuy(sel, armed); if (skip && ok) run.shopDoubleClickSkipConfirm = true; Refresh(); },
                            () => modal.ResetDoubleClick());
                        return;
                    }
                    case "supply": _shopSupply = !_shopSupply; break;
                    case "term": _shopTerm = true; _shopSupply = false; break;
                    case "reroll": if (gm.ShopReroll()) _shopLine = "「棚を入れ替えた。よく見ろ」"; else { modal.ShowError("振り直せない (所持金が足りない)"); _shopLine = "「……金が足りないな」"; } break;
                    case "axis": _shopAxis = true; break;
                    case "sellmode": _shopSell = true; _sellPage = 0; if (!gm.ShopSellMode) gm.ToggleShopSellMode(); break;
                    case "rob": if (!_robArmed) { _robArmed = true; _shopLine = "「……本気か？ ただでは済まんぞ」"; } else { _robArmed = false; gm.ShopRobbery(); } break;
                    case "leave": gm.ExitShop(); break;
                }
                Refresh();
            };
            ShopAdvise(d, run, _shopSupply ? 1 : 0);
            return d;
        }

        private int _weaponArmed = -1;      // 入れ替えの警告を出した武器の行 (もう一度「買う」で買う)

        private static bool HoldsOtherWeapon(RunState run, string id) => run != null && !string.IsNullOrEmpty(run.equippedWeaponId) && run.equippedWeaponId != id;

        private static string WeaponLabel(string id)
        {
            if (string.IsNullOrEmpty(id)) return "なし";
            return ItemDatabase.DisplayNameOf(id);
        }

        // ── 端子の山札 (ADR-0014) の報酬 ──
        //   戦闘後 2 択・エリート 3 択・層ボスはレア 3 択 (候補は GameManager が入れる)。 1 枚を山札に加えるか、 受け取らない。
        //   「山札を見る」で今の山札 (名前ごとの枚数) を頁で送って読める。

        private bool _termDeckView;
        private int _termDeckPage;
        private const int TermDeckPerPage = 10;      // 升目 5 列 × 2 段

        private ScreenDef TerminalReward(GameManager gm)
        {
            if (_termDeckView) return TerminalDeckList(gm);
            Game2DTutorial.Request(TutorialTopics.GrowDeck);      // 手引き「端子を増やす」: 初めて戦闘に勝って端子の報酬が出た (issue #86)
            var run = gm.Run; var offer = run.pendingTerminalOffer;
            bool fromEvent = gm.TerminalOfferFromEvent;      // イベントの「端子をNつから選ぶ」(2026-11-21): 題を変え、 戦闘の不安定化の行は出さない
            bool asCards = offer.Count <= 4;                 // カードの窓 (秘宝の提示と同じ・4 枚まで)。 〈剥ぎ取り〉の上乗せで 5 枚以上なら行の一覧
            var d = New(fromEvent ? "カードを選ぶ" : "カードの報酬", "山札 " + (run.terminalDeck != null ? run.terminalDeck.Count : 0) + " 枚", 460);
            d.body = "1 枚を山札に加える。 加えなくてもよい。"; d.bodyLines = 1;
            foreach (var id in offer)
            {
                var t = CombatSystem.TerminalCards.Get(id);
                string axis = t != null && !string.IsNullOrEmpty(t.axis) ? t.axis : null;
                string axisFoot = null;
                if (asCards && axis != null)
                {
                    string word = ItemSystem.PassiveSkills.AxisRules.WordOf(axis);
                    int axCnt = ItemSystem.PassiveSkills.AxisRules.Count(run, axis);
                    axisFoot = "同軸秘宝 " + axCnt + (string.IsNullOrEmpty(word) ? "" : "（" + word + "）");
                }
                d.Items.Add(new ModalItem
                {
                    name = CombatSystem.TerminalCards.DisplayNameOf(id), tone = t != null ? Game2DTerminalLook.KindColor(t.kind) : (Color32?)null,
                    axis = axis,
                    value = t != null ? Game2DTerminalLook.Marks(t, run, withKind: true, withAxis: !asCards) : null,
                    desc = t != null ? t.description : null,
                    sub = axisFoot,
                    artWide = Game2DBattleLcd.CardArt(id),
                });
            }
            d.buttons.Add(B("山札に加える", "pick", true));
            d.buttons.Add(B("受け取らない", "skip"));
            d.buttons.Add(B("山札を見る", "deck"));
            d.footer = "受け取らないと、 候補はすべて流れる";
            Advise(d, GameHooks.AdviceTerminal, offer, "skip");
            // 不安定化 (2026-11-13): 戦闘に勝った後の最初の窓はこれ (通常・エリート・番人・使い魔・イベントの戦闘)。 この戦闘で溜まった分を出す。
            //   本文の 2 行目に足す。 候補が多くて (〈剥ぎ取り〉の上乗せ) 窓の高さ (ModalJpMetrics.MaxH) を超えるなら、 題の右の副題へ回す
            d.cards = asCards;
            if (d.cards)      // カードの窓は本文と足元の文を出さない。 不安定化はボタンの左の行 (副題) へ
            {
                d.footer = null; string inst = fromEvent ? null : gm.BattleInstabilityLine();
                if (inst != null) d.sub += "・" + inst;
            }
            else if (!fromEvent) AddInstabilityLine(gm, d, offer.Count);
            d.onAction = (a, sel) =>
            {
                switch (a)
                {
                    case "pick": gm.ResolveTerminalReward(Mathf.Clamp(sel, 0, offer.Count - 1)); break;
                    case "skip": gm.ResolveTerminalReward(-1); break;
                    case "deck": _termDeckView = true; _termDeckPage = 0; break;
                }
                Refresh();
            };
            return d;
        }

        /// <summary>今の山札の中身 (名前ごとの枚数)。 並びは定義の順 (基本 → コモン → レア → 軸 → 使い捨て)。</summary>
        /// <summary>山札の一覧を何のために開いているか。 View = 見るだけ (店の端子の頁から) / Shop = 店で抜く端子を選ぶ / Rest = 休憩で抜く端子を選ぶ /
        /// RestUpgrade = 休憩で強化する端子を選ぶ (強化できる端子だけを並べ、 説明は強化後の文) / EventRemove = イベントの「山札から端子を抜く」で抜く端子を選ぶ (地図で)。
        /// None は報酬の窓の「山札を見る」(_termDeckView) の時。</summary>
        private enum TermPick { None, View, Shop, Rest, RestUpgrade, EventRemove }
        private TermPick _termPick;

        private ScreenDef TerminalDeckList(GameManager gm)
        {
            var run = gm.Run; var deck = run.terminalDeck ?? new List<string>();
            var counts = new Dictionary<string, int>();
            foreach (var id in deck) { counts.TryGetValue(id, out int c); counts[id] = c + 1; }
            var names = new List<string>();
            bool upPick = _termPick == TermPick.RestUpgrade;
            foreach (var t in CombatSystem.TerminalCards.All) if (counts.ContainsKey(t.id)) names.Add(t.id);
            foreach (var id in counts.Keys) if (!names.Contains(id)) names.Add(id);      // 定義に無い名前 (古いセーブなど) も落とさない
            if (upPick) names.RemoveAll(id => !CombatSystem.TerminalCards.CanUpgrade(id));      // 強化: 強化できる端子だけ
            int pages = SlicePage(names.Count, TermDeckPerPage, ref _termDeckPage, out int first, out int cnt);
            var d = New("山札", deck.Count + " 枚 / " + names.Count + " 種", 460);
            d.tiles = true; d.plate = true; d.cols = 5;      // 店のカードの頁と同じ、 絵の升目 (常設詳細に説明が出る)
            for (int i = 0; i < cnt; i++)
            {
                string id = names[first + i]; var t = CombatSystem.TerminalCards.Get(id);
                var tu = upPick ? CombatSystem.TerminalCards.Get(CombatSystem.TerminalIds.Upgraded(id)) : null;
                d.Items.Add(new ModalItem
                {
                    name = CombatSystem.TerminalCards.DisplayNameOf(id), value = CombatSystem.TerminalCards.DisplayNameOf(id) + (counts[id] > 1 ? " ×" + counts[id] : ""), tone = t != null ? Game2DTerminalLook.KindColor(t.kind) : (Color32?)null,
                    desc = tu != null ? "強化すると: " + Game2DTerminalLook.Describe(tu, run) : t != null ? Game2DTerminalLook.Describe(t, run) : null,
                    art18 = TerminalArt(id, Game2DKit.Dim, false),
                });
            }
            if (names.Count == 0) d.body = "山札は空。";
            bool evRemove = _termPick == TermPick.EventRemove;
            bool pick = _termPick == TermPick.Shop || _termPick == TermPick.Rest || evRemove || upPick;
            if (upPick)
            {
                d.title = "強化するカードを選ぶ ― 素材 " + GameManager.TerminalUpgradeCost(run);
                d.buttons.Add(B("強化する", "upgrade", true));
            }
            else if (pick)
            {
                d.title = _termPick == TermPick.Shop ? "抜くカードを選ぶ ― " + gm.TerminalRemovePrice + "G" : evRemove ? "抜くカードを選ぶ" : "抜くカードを選ぶ ― 休憩";
                d.buttons.Add(B("抜く", "remove", true));
            }
            AddNextPageButton(d, _termDeckPage, pages);
            d.buttons.Add(B(evRemove ? "抜かない" : "戻る", "back", !pick));
            // 升目の窓は足元の文の場所を 2 段目が使うので、 注意は決めるボタンの吹き出しで言う
            if (pick) d.buttons[0].tip = upPick ? "強化したカードは名前に「＋」が付く。 同じ名前が 2 枚あれば 1 枚だけ強化する" : "抜いたカードは、 このランの山札から消える";
            d.onAction = (a, sel) =>
            {
                if (a == "page") _termDeckPage = (_termDeckPage + 1) % pages;
                else if (a == "back") { if (evRemove) gm.ResolveEventTerminalRemoval(-1); _termDeckView = false; _termPick = TermPick.None; }
                else if (a == "upgrade" && upPick && sel >= 0 && sel < cnt)
                {
                    int at = deck.IndexOf(names[first + sel]);
                    if (gm.RestUpgradeTerminal(at)) _termPick = TermPick.None;
                    else modal.ShowError("強化できない (素材が足りない・強化できないカード)");
                }
                else if (a == "remove" && pick && sel >= 0 && sel < cnt)
                {
                    int at = deck.IndexOf(names[first + sel]);
                    bool ok = _termPick == TermPick.Shop ? gm.ShopRemoveTerminal(at) : evRemove ? gm.ResolveEventTerminalRemoval(at) : gm.RestRemoveTerminal(at);
                    if (ok) _termPick = TermPick.None;
                    else modal.ShowError("抜けない (所持金が足りない・山札が手札の枚数を下回る・最後の攻撃のカード)");
                }
                Refresh();
            };
            return d;
        }

        /// <summary>武器の入れ替え (武器は 1 本だけ・2026-11-11)。 現在武器と新武器を横並び比較表で同時表示する (P-20)。</summary>
        private ScreenDef WeaponSwap(GameManager gm)
        {
            // (手引き「装備と強化」は休憩でだけ出す ── 作者の指示・2026-11-12。 武器を拾った時には出さない)
            var run = gm.Run; string cur = run.equippedWeaponId, next = run.pendingWeaponIds[0];
            var d = New("武器の入れ替え", "武器は 1 本のみ", 460);
            d.h = ModalJpMetrics.MaxH;
            d.canvas = new WeaponCompareCanvas(run, cur, next);
            d.buttons.Add(B("入れ替える", "swap", true));
            d.buttons.Add(B("今のままにする", "keep"));
            d.footer = "入れ替えると今の武器は手放す／ホイール・↑↓で長文スクロール";
            d.onAction = (a, _) => { Loadout.ResolvePendingWeapon(run, a == "swap"); Refresh(); };
            return d;
        }

        /// <summary>武器入替モーダル用の横並び比較表キャンバス (左 = 装備中 / 右 = 新武器・実仕様 4 能力と解禁スキル・長文スクロール対応)。</summary>
        private sealed class WeaponCompareCanvas : IModalCanvas
        {
            private readonly RunState _run;
            private readonly string _curId, _nextId;
            private int _scrollL, _scrollR, _maxScrollL, _maxScrollR, _hoverCol = -1;
            private RectInt _leftR, _rightR, _upL, _dnL, _upR, _dnR;

            public WeaponCompareCanvas(RunState run, string curId, string nextId)
            {
                _run = run; _curId = curId; _nextId = nextId;
            }

            public bool Draw(KitPix p, RectInt area, int glintTick)
            {
                const int MidGap = 14;
                int colW = (area.width - MidGap) / 2;
                _leftR = new RectInt(area.x, area.y, colW, area.height);
                _rightR = new RectInt(area.x + colW + MidGap, area.y, area.width - colW - MidGap, area.height);
                var cw = string.IsNullOrEmpty(_curId) ? null : ItemDatabase.Instance?.GetItem(_curId);
                var nw = string.IsNullOrEmpty(_nextId) ? null : ItemDatabase.Instance?.GetItem(_nextId);
                int curPlus = _run != null ? _run.weaponPlus : 0;

                // 実仕様ステータス: attackPower は + で上がらない (CombatManager.cs:604) / 防御・貫通は DefenseAt / ArmorPenAt / 短剣 + は会心 +5%
                int curAtk = cw != null ? cw.attackPower : 0;
                int nextAtk = nw != null ? nw.attackPower : 0;
                float curCrit = cw != null ? cw.critRatePct + (curPlus > 0 && cw.family == ItemIds.FamilyDagger ? 5f : 0f) : 0f;
                float nextCrit = nw != null ? nw.critRatePct : 0f;
                int curDef = cw != null ? cw.DefenseAt(curPlus) : 0;
                int nextDef = nw != null ? nw.DefenseAt(0) : 0;
                int curPen = cw != null ? cw.ArmorPenAt(curPlus) : 0;
                int nextPen = nw != null ? nw.ArmorPenAt(0) : 0;

                bool glint = false;
                glint |= DrawCol(p, _leftR, "装備中", _curId, cw, curPlus, curAtk, curCrit, curDef, curPen,
                    false, 0, 0f, 0, 0, glintTick, ref _scrollL, out _maxScrollL, out _upL, out _dnL);
                glint |= DrawCol(p, _rightR, "新武器", _nextId, nw, 0, nextAtk, nextCrit, nextDef, nextPen,
                    true, nextAtk - curAtk, nextCrit - curCrit, nextDef - curDef, nextPen - curPen, glintTick, ref _scrollR, out _maxScrollR, out _upR, out _dnR);

                // 中央の矢印 (→)
                int ax = _leftR.xMax + (MidGap - Game2DJpFont.Width("→")) / 2;
                int ay = area.y + (area.height - Game2DJpFont.Cell) / 2;
                Game2DJpFont.Draw(p, "→", ax, ay, Game2DKit.Gold);
                return glint;
            }

            private static PassiveSkill FindWeaponSkill(CompleteItemData w, string skillId)
            {
                if (string.IsNullOrEmpty(skillId)) return null;
                if (w?.passiveSkills != null)
                    foreach (var ps in w.passiveSkills)
                        if (ps != null && ps.internalName == skillId) return ps;
                var db = ItemDatabase.Instance;
                if (db != null && w != null && !string.IsNullOrEmpty(w.family))
                {
                    for (int t = 4; t >= 2; t--)
                    {
                        var tw = db.GetWeapon(w.family, t);
                        if (tw?.passiveSkills == null) continue;
                        foreach (var ps in tw.passiveSkills)
                            if (ps != null && ps.internalName == skillId) return ps;
                    }
                }
                return null;
            }

            private static string BuildWeaponDesc(string id, CompleteItemData w, int plus, out List<string> activeSkills)
            {
                activeSkills = new List<string>();
                if (w == null) return "効果なし";
                if (ItemSystem.PassiveSkills.WeaponProgression.IsProgressionWeapon(id))
                {
                    var ids = ItemSystem.PassiveSkills.WeaponProgression.Compute(id, plus);
                    if (ids != null && ids.Count > 0)
                    {
                        var sb = new System.Text.StringBuilder();
                        foreach (var sid in ids)
                        {
                            activeSkills.Add(sid);
                            var ps = FindWeaponSkill(w, sid);
                            if (ps != null && !string.IsNullOrEmpty(ps.description))
                            {
                                if (sb.Length > 0) sb.Append('\n');
                                sb.Append('〈').Append(string.IsNullOrEmpty(ps.skillName) ? sid : ps.skillName).Append('〉').Append(ps.description);
                            }
                        }
                        if (sb.Length > 0) return sb.ToString();
                    }
                }
                else if (w.passiveSkills != null)
                {
                    foreach (var ps in w.passiveSkills)
                        if (ps != null && !string.IsNullOrEmpty(ps.skillName)) activeSkills.Add(ps.skillName);
                }
                return !string.IsNullOrEmpty(w.description) ? w.description : "効果なし";
            }

            private static bool DrawCol(
                KitPix p, RectInt r, string badge, string id, CompleteItemData w, int plus,
                int atk, float crit, int def, int pen,
                bool isNew, int dAtk, float dCrit, int dDef, int dPen,
                int glintTick, ref int scroll, out int maxScroll, out RectInt upR, out RectInt dnR)
            {
                bool glint = false;
                upR = dnR = default;
                p.Box(r.x, r.y, r.width, r.height, isNew ? Game2DKit.Off : Game2DKit.OffBody, isNew ? Game2DKit.Gold : Game2DKit.Khaki);
                int pad = 5, x0 = r.x + pad, y = r.y + 3, iw = r.width - pad * 2, LH = Game2DJpFont.LineH;
                // 見出し行 (装備中 / 新武器 ＋ 家系・段)
                Game2DJpFont.Draw(p, badge, x0, y, isNew ? Game2DKit.Gold : Game2DKit.Dim);
                if (w != null)
                {
                    string fam = ItemCardInfo.FamilyName(w.family);
                    string meta = (fam ?? "") + (w.tier > 0 ? (string.IsNullOrEmpty(fam) ? "段 " : "・段 ") + w.tier : "");
                    if (!string.IsNullOrEmpty(meta)) Game2DJpFont.Draw(p, meta, r.xMax - pad - Game2DJpFont.Width(meta), y, Game2DKit.Dim);
                }
                y += LH + 1;
                // アイコン + 武器名 (+ 表記は他画面と統一して「〇〇+」)
                int ix = x0, iy = y;
                var fr = w != null ? Game2DKit.RarityFrame(w.rarity) : null;
                if (fr != null)
                {
                    p.Rect(ix + 1, iy + 1, 16, 16, Game2DKit.OffBody);
                    var ic = Game2DKit.ItemIcon(w.id); if (ic != null) p.Sprite(ic, ix + 1, iy + 1, 16, 16);
                    p.Sprite(fr, ix, iy, 18, 18);
                    if (w.rarity == ItemRarity.LEGENDARY) { Game2DKit.FrameGlint(p, fr, ix, iy, glintTick); glint = true; }
                }
                else
                {
                    p.Box(ix, iy, 18, 18, Game2DKit.OffBody, Game2DKit.Dim);
                    var ic = Game2DKit.ItemIcon(id); if (ic != null) p.Sprite(ic, ix + 1, iy + 1, 16, 16);
                }
                string name = WeaponLabel(id) + (plus > 0 ? "+" : "");
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(name, iw - 23), ix + 22, iy + (18 - Game2DJpFont.Cell) / 2, isNew ? Game2DKit.Ivory : Game2DKit.Ink);
                y += 20;
                p.Rect(x0, y, iw, 1, Game2DKit.Faint); y += 3;

                // 実仕様 4 ステータス比較 (2×2 コンパクト配列: 左列 攻撃/防御 86 dot・右列 会心/貫通 107 dot で CharGap=2 でも差分まで収まる)
                int leftW = Mathf.Min(86, (iw - 4) / 2);
                int x1 = x0 + leftW + 4;
                int x0R = x0 + leftW, x1R = r.xMax - pad;
                DrawStatCell(p, x0, x0R, y, "攻撃", w != null ? atk.ToString() : "―", isNew && w != null ? dAtk : 0, "");
                DrawStatCell(p, x1, x1R, y, "会心", w != null ? crit.ToString("0.#") + "%" : "―", isNew && w != null ? Mathf.RoundToInt(dCrit) : 0, "%");
                y += LH;
                DrawStatCell(p, x0, x0R, y, "防御", w != null ? def.ToString() : "―", isNew && w != null ? dDef : 0, "");
                DrawStatCell(p, x1, x1R, y, "貫通", w != null ? pen.ToString() : "―", isNew && w != null ? dPen : 0, "");
                y += LH + 2;
                p.Rect(x0, y, iw, 1, Game2DKit.Faint); y += 3;

                // 解禁スキル一覧 + スクロール可能な詳細説明欄
                string desc = BuildWeaponDesc(id, w, plus, out var activeSkills);
                string skillRow = activeSkills.Count > 0 ? "発動: " + string.Join("・", activeSkills) : "発動: なし";
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(skillRow, iw), x0, y, isNew ? Game2DKit.Gold : Game2DKit.Amber);
                y += LH + 1;

                int availH = Mathf.Max(LH, r.yMax - 4 - y);
                int maxLines = Mathf.Max(1, availH / LH);
                var lines = Game2DJpFont.Lines(desc, iw);
                bool needScroll = lines.Count > maxLines;
                int textW = needScroll ? iw - 11 : iw;
                if (needScroll) lines = Game2DJpFont.Lines(desc, textW);
                maxScroll = Mathf.Max(0, lines.Count - maxLines);
                scroll = Mathf.Clamp(scroll, 0, maxScroll);
                int nl = Mathf.Min(lines.Count - scroll, maxLines);
                for (int i = 0; i < nl; i++)
                    Game2DJpFont.Draw(p, lines[scroll + i], x0, y + i * LH, isNew ? Game2DKit.Ivory : Game2DKit.Ink);

                if (maxScroll > 0)
                {
                    int sx = r.xMax - pad - 8;
                    int sh = maxLines * LH;
                    upR = new RectInt(sx - 2, y, 10, 10);
                    dnR = new RectInt(sx - 2, y + sh - 10, 10, 10);
                    Color32 upC = scroll > 0 ? Game2DKit.Gold : Game2DKit.Faint;
                    Color32 dnC = scroll < maxScroll ? Game2DKit.Gold : Game2DKit.Faint;
                    // 5×3 ピクセル三角 (フォント依存なし)
                    p.Set(sx + 3, y + 2, upC); p.Rect(sx + 2, y + 3, 3, 1, upC); p.Rect(sx + 1, y + 4, 5, 1, upC);
                    int dy = y + sh - 5;
                    p.Rect(sx + 1, dy, 5, 1, dnC); p.Rect(sx + 2, dy + 1, 3, 1, dnC); p.Set(sx + 3, dy + 2, dnC);
                    int trackY = y + 9, trackH = Mathf.Max(8, sh - 18);
                    p.Rect(sx + 3, trackY, 1, trackH, Game2DKit.Faint);
                    int thumbH = Mathf.Max(6, trackH * maxLines / Mathf.Max(1, lines.Count));
                    int thumbY = trackY + (trackH - thumbH) * scroll / Mathf.Max(1, maxScroll);
                    p.Rect(sx + 2, thumbY, 3, thumbH, Game2DKit.Gold);
                }
                return glint;
            }

            private static void DrawStatCell(KitPix p, int x0, int xRight, int y, string label, string val, int delta, string unit)
            {
                int vx = x0 + Game2DJpFont.Draw(p, label, x0, y, Game2DKit.Dim) + 3;
                vx += Game2DJpFont.Draw(p, val, vx, y, Game2DKit.Ink);
                if (delta != 0)
                {
                    string ds = (delta > 0 ? "(+" : "(") + delta + unit + ")";
                    if (vx + 2 + Game2DJpFont.Width(ds) > xRight && !string.IsNullOrEmpty(unit))
                        ds = (delta > 0 ? "(+" : "(") + delta + ")";
                    if (vx + 2 + Game2DJpFont.Width(ds) <= xRight)
                        Game2DJpFont.Draw(p, ds, vx + 2, y, delta > 0 ? Game2DKit.Green : Game2DKit.Red);
                }
            }

            private static bool HitLocal(Vector2 local, RectInt r)
                => r.width > 0 && r.height > 0 && local.x >= r.x && local.x < r.xMax && local.y >= r.y && local.y < r.yMax;

            private bool StepScroll(int col, int delta)
            {
                if (delta == 0) return false;
                bool changed = false;
                if ((col == 0 || col < 0) && _maxScrollL > 0)
                {
                    int n = Mathf.Clamp(_scrollL + delta, 0, _maxScrollL);
                    if (n != _scrollL) { _scrollL = n; changed = true; }
                }
                if ((col == 1 || col < 0) && _maxScrollR > 0)
                {
                    int n = Mathf.Clamp(_scrollR + delta, 0, _maxScrollR);
                    if (n != _scrollR) { _scrollR = n; changed = true; }
                }
                return changed;
            }

            public void DrawOverlay(KitPix p) { }

            public bool Pointer(Vector2 local, bool inside, bool click)
            {
                if (!inside) { _hoverCol = -1; return false; }
                _hoverCol = HitLocal(local, _leftR) ? 0 : HitLocal(local, _rightR) ? 1 : -1;
                bool changed = false;
                float wheel = Input.mouseScrollDelta.y;
                if (Mathf.Abs(wheel) > 0.01f)
                {
                    int step = wheel > 0f ? -2 : 2;
                    int target = _hoverCol >= 0 ? _hoverCol : (_maxScrollL > 0 && _maxScrollR == 0 ? 0 : _maxScrollR > 0 && _maxScrollL == 0 ? 1 : -1);
                    changed |= StepScroll(target, step);
                }
                if (click)
                {
                    if (HitLocal(local, _upL) && StepScroll(0, -2)) { Game2DSfx.Play("ui_click"); changed = true; }
                    else if (HitLocal(local, _dnL) && StepScroll(0, 2)) { Game2DSfx.Play("ui_click"); changed = true; }
                    else if (HitLocal(local, _upR) && StepScroll(1, -2)) { Game2DSfx.Play("ui_click"); changed = true; }
                    else if (HitLocal(local, _dnR) && StepScroll(1, 2)) { Game2DSfx.Play("ui_click"); changed = true; }
                }
                return changed;
            }

            public bool Keys()
            {
                int delta = 0;
                if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W)) delta = -2;
                else if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S)) delta = 2;
                else if (Input.GetKeyDown(KeyCode.PageUp)) delta = -5;
                else if (Input.GetKeyDown(KeyCode.PageDown)) delta = 5;
                if (delta == 0) return false;
                int target = _hoverCol >= 0 && ((_hoverCol == 0 && _maxScrollL > 0) || (_hoverCol == 1 && _maxScrollR > 0)) ? _hoverCol : -1;
                return StepScroll(target, delta);
            }
        }

        private static int HeldSellableTotal(RunState run)
            => (run.ownedPassiveItems?.Count ?? 0) + (run.ownedConsumables?.Count ?? 0) + run.weaponMaterials;

        private ScreenDef ShopSell(GameManager gm)
        {
            var run = gm.Run; var list = SellList(run);
            int pages = SlicePage(list.Count, SellPerPage, ref _sellPage, out int first, out int cnt);
            var d = ShopDef(gm, 3); d.cols = 2;
            for (int i = 0; i < cnt; i++) { var e = list[first + i]; d.Items.Add(new ModalItem { name = e.name, desc = e.desc, icon = e.icon, rarity = e.rarity, value = e.price }); }
            if (list.Count == 0) d.body = "売れる物を持っていない。";
            else d.footer = "売値に幅がある品は、範囲内で決まる（同品は 1 つずつ売却）";
            d.buttons.Add(LeaveBtn());
            AddNextPageButton(d, _sellPage, pages);
            d.buttons.Add(new ModalBtn { label = "売る", action = "sell", primary = true, selValue = true });
            d.onAction = (a, sel) =>
            {
                if (ShopTab(gm, a)) { Refresh(); return; }
                switch (a)
                {
                    case "sell":
                    {
                        if (sel < 0 || sel >= cnt) break;
                        var e = list[first + sel]; int before = run.coins;
                        // 売れたかは持ち物の数で見る (売値 0G の品は売っても所持金が増えない)
                        int held = HeldSellableTotal(run);
                        // GameManager の売却は「売る対象の種類」を切り替えてから番号で売る (キー操作と同じ口)
                        if (!gm.ShopSellMode) gm.ToggleShopSellMode();
                        for (int k = 0; k < 3 && gm.ShopSellSource != e.src; k++) gm.CycleSellSource();      // 種類は 3 つ (パッシブ・消耗品・素材) を回る
                        if (gm.ShopSellSource != e.src) { modal.ShowError("売れない"); break; }
                        gm.ShopSell(e.index);
                        if (HeldSellableTotal(run) < held) { _shopLine = "「確かに受け取った」"; modal.ShowToast(e.baseName + " を売った +" + (run.coins - before) + "G"); modal.SellFx(sel, before, run.coins - before); }
                        else modal.ShowError("売れない");
                        break;
                    }
                    case "page": _sellPage = (_sellPage + 1) % pages; break;
                    case "leave": ShopTab(gm, ShopTabActs[0]); gm.ExitShop(); break;
                }
                Refresh();
            };
            ShopAdvise(d, run, 3);
            return d;
        }

        private static string SlotName(ShopSlot s)
        {
            switch (s.kind)
            {
                case ShopSlotKind.WeaponMaterial: return "強化素材";
            }
            if (string.IsNullOrEmpty(s.itemId)) return "(空)";
            return ItemDatabase.DisplayNameOf(s.itemId);
        }

        private static CompleteItemData SlotItemData(ShopSlot s)
            => s.kind == ShopSlotKind.WeaponMaterial || string.IsNullOrEmpty(s.itemId) ? null : ItemDatabase.Instance?.GetItem(s.itemId);

        /// <summary>行の左のアイコン: 品は id・強化素材は <see cref="ItemIds.IconMaterial"/> (Resources/Game2D/Icons/Items)、 空枠は ""。</summary>
        /// <summary>行の枠のレアリティ (2026-11-08)。 素材・品の無い枠は null (従来の灰色の枠)。</summary>
        private static ItemRarity? SlotRarity(ShopSlot s) => SlotItemData(s)?.rarity;

        private static string SlotIcon(ShopSlot s)
        {
            if (s.kind == ShopSlotKind.WeaponMaterial) return ItemIds.IconMaterial;
            if (string.IsNullOrEmpty(s.itemId)) return "";
            return SlotItemData(s)?.id ?? s.itemId;
        }

        private static string SlotDesc(ShopSlot s)
        {
            switch (s.kind)
            {
                case ShopSlotKind.WeaponMaterial: return "武器を強化する素材 (休憩で使う)。 在庫に限りは無い。";
                case ShopSlotKind.Dice: return ItemCards.Die(s.itemId).description + "\n買うと、 今の賽 (" + EquippedDie.Label(EquippedDie.IdOf(GameManager.Instance?.Run)) + ") と入れ替わる。";
            }
            return SlotItemData(s)?.description;
        }

        // ── イベント ──

        // 頁送り (2026-11-13・EventPaging): 導入は「／」の段落ごとに 1 頁、 長い段落と結果の文は行数で割る。 選択肢は最後の頁だけ。
        //   頁の位置は画面だけが持つ (進行・セーブには入れない)。 導入 / 結果 / 別のイベントに替わったら最初の頁へ戻る。
        //   _evEpoch は選んだ回数 (OnEventResolved) ── ランダムイベントの振り直しで同じイベントに戻っても最初の頁から出す。
        // 2026-11-16: 窓 1 枚から全画面の配置 (背景の絵・左下に本文の板・右に選択肢の列) へ (EventScreenView・EventLayout・作者が見本で承認)。
        //   絵は窓 (GUI の層) でなく液晶の中身として写す (Game2DEventScreen・液晶の効果を戦闘・結末とそろえる)。 Event() は窓の中身を返さず (null)、 _evBuilt を立てる。
        //   選択肢の箱を押すと選ぶだけ・確定は操作の行の [選ぶ] か数字のキー (今までの「行を選んでから [選ぶ]」と同じ・誤って即決しない)。
        private int _evPage, _evEpoch; private string _evKey; private EventPaging.Plan _evPlan; private bool _evResolved; private bool _evBuilt;
        private readonly EventScreenView _evView = new EventScreenView(); private string _evSelFor; private EventDefinition _evSeen; private bool _evSeenResolved;

        private ScreenDef Event(GameManager gm)
        {
            var ev = EventEncounter.Instance != null ? EventEncounter.Instance.Current : null;
            var run = gm.Run;
            bool resolved = gm.EventChoiceResolved;
            string text = resolved ? (string.IsNullOrEmpty(_eventResult) ? "……" : _eventResult) : ev?.flavor;
            var plan = resolved ? EventPaging.Result(text, Game2DJpFont.Advance, Game2DJpFont.LineH) : EventPaging.Intro(text, Game2DJpFont.Advance, Game2DJpFont.LineH);      // 行間・字間の設定は実行時に読む
            string key = (resolved ? "r:" : "i:") + Game2DJpFont.LineH + ":" + Game2DJpFont.CharGap + ":" + _evEpoch + ":" + (ev != null ? ev.name : "") + ":" + text;
            bool fresh = key != _evKey;
            if (fresh) { _evKey = key; _evPage = 0; }
            _evPage = plan.Clamp(_evPage); _evPlan = plan; _evResolved = resolved; _evBuilt = true;
            bool last = plan.IsLast(_evPage);

            var v = _evView;
            v.backdrop = EventScreenView.BackdropName(ev);
            v.title = ev != null ? ev.name : "イベント";
            v.bar = EventBar(gm); v.pageMark = plan.Mark(_evPage); v.lines = plan.Lines(_evPage);
            v.lineColors = resolved && _eventHasLog ? BuildEventResultLineColors(plan, _evPage) : null;
            v.buttons.Clear(); v.choices = null;
            if (_evPage > 0) v.buttons.Add(new EventScreenView.Btn { label = "前へ", action = "prev" });
            if (!last) { v.buttons.Add(new EventScreenView.Btn { label = "次へ", action = "page", primary = true }); v.hint = "Space 次へ"; }
            else if (resolved || ev == null || ev.choices.Count == 0) { v.buttons.Add(new EventScreenView.Btn { label = "次へ", action = "next", primary = true }); v.hint = "Space 次へ"; }
            else
            {
                // 選択肢 (最後の頁だけ): 名前・見せる代償の札・選べないか・捕捉中の見込み・箱の下の説明
                v.choices = new List<EventScreenView.Choice>();
                int first = -1;
                for (int i = 0; i < ev.choices.Count; i++)
                {
                    var c = ev.choices[i];
                    bool ok = EventEncounter.IsChoiceSelectable(ev, i, run);
                    if (ok && first < 0) first = i;
                    int stormDmg = EventEncounter.StormWaitDamageNow(c.TurnCost);
                    bool stormLethal = stormDmg > 0 && run != null && c.EstimateWorstHpAfter(run.playerHP, run.playerMaxHP) <= stormDmg;
                    v.choices.Add(new EventScreenView.Choice
                    {
                        name = c.text, chips = c.CostChips(stormDmg, stormLethal), disabled = !ok,
                        warnTurns = EventEncounter.WouldBeCaught(c.TurnCost) || stormDmg > 0,
                        dangerNote = stormLethal,
                        note = EventEncounter.DescribeNote(ev, i, run),
                    });
                }
                int evAdv = Ask(GameHooks.AdviceEvent);
                if (evAdv >= 0 && evAdv < v.choices.Count) v.choices[evAdv].name = "[ULTRA] " + v.choices[evAdv].name;
                if (_evSelFor != key) { _evSelFor = key; v.ResetSelection(Mathf.Max(0, first)); }      // 選択肢が初めて出た時に、 最初の選べる箱を選んでおく
                v.buttons.Add(new EventScreenView.Btn { label = "選ぶ", action = "pick", primary = true });
                v.hint = ev.choices.Count > 1 ? KeyGlyph.D1 + "〜" + KeyGlyph.Digit(Mathf.Min(9, ev.choices.Count)) + " で選ぶ" : KeyGlyph.D1 + " で選ぶ";
            }
            if (fresh && v.choices == null) v.ResetSelection(0);
            v.onAction = (a, sel) =>
            {
                switch (a)
                {
                    case "prev": EventPageStep(-1, false); return;      // 押した音は画面 (EventScreenView) が鳴らす
                    case "page": EventPageStep(+1, false); return;
                    case "next": gm.ConfirmEventEncounter(); break;
                    case "pick": if (ev != null && sel >= 0 && sel < ev.choices.Count) gm.ResolveEventChoice(sel); break;
                }
                Refresh();
            };
            return null;      // 窓は使わない (Update が _evBuilt を見て液晶の板に出す)
        }

        /// <summary>イベント結果頁の行色一覧 (1 頁目先頭の効果ブロックは得失で色分けし、 空行以降の本文は既定の本文色)。</summary>
        private static List<Color32> BuildEventResultLineColors(EventPaging.Plan plan, int page)
        {
            if (plan?.pages == null || page < 0 || page >= plan.pages.Count) return null;
            bool inEffects = true;
            var curCol = EventScreenView.NarrativeColor;
            for (int pi = 0; pi <= page; pi++)
            {
                var plines = plan.pages[pi];
                var cols = pi == page ? new List<Color32>(plines.Count) : null;
                for (int li = 0; li < plines.Count; li++)
                {
                    string ln = plines[li];
                    if (inEffects)
                    {
                        if (string.IsNullOrEmpty(ln)) { inEffects = false; curCol = EventScreenView.NarrativeColor; }
                        else if (ln.StartsWith("・")) curCol = EventScreenView.ResultColorForKind(EventScreenView.ClassifyResultLog(ln));
                    }
                    cols?.Add(inEffects ? curCol : EventScreenView.NarrativeColor);
                }
                if (pi == page) return cols;
            }
            return null;
        }

        /// <summary>イベントの画面の上の帯の値 (2026-11-16): HP・物資・ゴールド・素材・ターン・捕捉中 (地図の帯 Game2DNavExtras と同じ所から読む)。
        /// 航行マップの無い層では、 ターンと捕捉中を出さない (詰めて並べる)。 結果の頁では選んだ効果の後の値: HP・物資・ゴールド・素材は選んだ時に適用済み、
        /// ターンは地図へ戻る時に進むので、 まだ進めていない分 (EventEncounter.PendingTurns) を足して見せる。 捕捉中の見込みは今の値 (ターンが進む前)。</summary>
        private static List<EventLayout.BarItem> EventBar(GameManager gm)
        {
            var run = gm.Run; var list = new List<EventLayout.BarItem>();
            if (run == null) return list;
            list.Add(new EventLayout.BarItem { label = "HP", value = run.playerHP + "/" + run.playerMaxHP });
            list.Add(new EventLayout.BarItem { label = "物資", value = run.provision.ToString() });
            list.Add(new EventLayout.BarItem { value = run.coins + "G" });
            list.Add(new EventLayout.BarItem { label = "素材", value = run.weaponMaterials.ToString() });
            var sim = gm.FreeMap;
            if (sim != null)
            {
                int pending = EventEncounter.Instance != null ? EventEncounter.Instance.PendingTurns : 0;
                list.Add(new EventLayout.BarItem { label = "ターン", value = (sim.Turn + pending).ToString() });
            }
            var eta = EventEncounter.CatchEtaNow();
            if (eta.Valid) list.Add(new EventLayout.BarItem { label = "捕捉中", value = "あと" + eta.turns, warn = true });
            else if (sim != null && sim.FoeAlive && sim.FoeMode == MapSystem.FreeMove.FoeMode.Chase) list.Add(new EventLayout.BarItem { value = "捕捉中", warn = true });
            return list;
        }

        /// <summary>頁を 1 つ送る・戻す (画面の中だけ)。</summary>
        private void EventPageStep(int dir, bool sound)
        {
            if (_evPlan == null) return;
            int p = _evPlan.Clamp(_evPage + dir);
            if (p == _evPage) return;
            _evPage = p; if (sound) Game2DSfx.Play("ui_click"); Refresh();
        }

        /// <summary>イベントの画面のキー (手引きの板と同じ操作): Space / Enter / → で次の頁 (結果の最後の頁では地図へ戻る)・← / Backspace で前の頁・
        /// 1〜9 は最後の頁 (選択肢が出ている頁) でだけ選ぶ。 この間 GameManager のイベントのキー (<see cref="GameManager.EventKeysByScreen"/>) は止める
        /// ── 止めないと Space が結果の頁を飛ばして地図へ戻し、 数字が見えていない選択肢を選んでいた。</summary>
        private void EventKeys(GameManager gm)
        {
            if (_evPlan == null || Game2DTutorial.Blocking) return;
            bool space = Input.GetKeyDown(KeyCode.Space);
            bool next = space || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.RightArrow);
            bool prev = Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.Backspace);
            if (space) GameManager.ScreenUsedSpaceFrame = Time.frameCount;     // 同じ Space が地図 (待つ) へ流れないように
            if (prev) { EventPageStep(-1, true); return; }
            bool last = _evPlan.IsLast(_evPage);
            if (next)
            {
                if (!last) EventPageStep(+1, true);
                else if (_evResolved) { Game2DSfx.Play("ui_confirm"); gm.ConfirmEventEncounter(); Refresh(); }
                return;          // 選択肢の頁の Space は何もしない (読み飛ばしの連打で選ばないように)
            }
            if (!last || _evResolved) return;
            var ev = EventEncounter.Instance != null ? EventEncounter.Instance.Current : null;
            if (ev == null) return;
            for (int i = 0; i < Mathf.Min(ev.choices.Count, 9); i++)
                if (Input.GetKeyDown(KeyCode.Alpha1 + i)) { Game2DSfx.Play("ui_confirm"); gm.ResolveEventChoice(i); Refresh(); return; }      // ボタン「選ぶ」(窓が ui_confirm を鳴らす) と同じ音 (#321)
        }

        /// <summary>報酬の窓に「不安定 +N（累計 M）」(この戦闘で溜まった分・<see cref="GameManager.BattleInstabilityLine"/>) を足す。 溜まっていなければ何もしない。
        /// 本文の行を 1 つ増やしても窓の高さ (<see cref="ModalJpMetrics.MaxH"/>) に収まるなら本文の最後の行へ、 収まらなければ副題の後ろへ。</summary>
        private static void AddInstabilityLine(GameManager gm, ScreenDef d, int rows)
        {
            string inst = gm.BattleInstabilityLine();
            if (inst == null) return;
            bool detail = false; foreach (var it in d.Items) if (!string.IsNullOrEmpty(it.desc)) { detail = true; break; }
            int lines = (string.IsNullOrEmpty(d.body) ? 0 : Game2DJpFont.Lines(d.body, ModalJpMetrics.BodyW(d.w)).Count) + 1;
            if (ModalJpMetrics.HeightUncapped(Game2DJpFont.LineH, true, lines, rows, d.rowH, detail) <= ModalJpMetrics.MaxH)
            {
                d.body = string.IsNullOrEmpty(d.body) ? inst : d.body + "\n" + inst;
                d.bodyLines = Mathf.Max(d.bodyLines, lines);
            }
            else d.sub = string.IsNullOrEmpty(d.sub) ? inst : d.sub + "・" + inst;
        }

        // ── 報酬 ──

        private ScreenDef Reward(GameManager gm)
        {
            var d = New("報酬", _lastCoinsGained > 0 ? "+" + _lastCoinsGained + "G" : null);
            if (gm.HasPendingRewardChoice)
            {
                var offer = gm.CurrentRewardChoice;
                bool relicPair = ItemSystem.AxisPool.SkipGoldFor(offer) > 0;
                string pickLine = offer.Count >= 3 ? "3 つから 1 つを受け取る。" : offer.Count == 2 ? "どちらか 1 つを受け取る。" : "受け取るか選ぶ。";
                d.body = relicPair ? pickLine + " 見送ればゴールドになる。" : pickLine;
                foreach (var id in offer) d.Items.Add(OfferRow(id));
                string runSub = RunSubInfo(gm.Run);
                d.w = 460; d.cards = true; d.sub = string.IsNullOrEmpty(runSub) ? null : runSub;      // 計器収納時の判断材料 (HP・所持金) を下端に併記 (P-34)
                d.buttons.Add(B("受け取る", "pick", true));
                if (relicPair) { d.buttons.Add(SkipButton(offer)); Advise(d, GameHooks.AdviceOffer, offer, "skip"); }      // BOT が選ぶのは秘宝の択だけ
                int n = offer.Count;
                d.onAction = (act, sel) => { if (act == "pick") gm.ResolveRewardChoice(Mathf.Clamp(sel, 0, n - 1)); else if (act == "skip") gm.ResolveRewardChoice(-1); Refresh(); };
                return d;
            }
            d.body = _lastCoinsGained > 0 ? _lastCoinsGained + "G を手に入れた。" : "戦利品を手に入れた。";
            // 時限デバフ〈徒労〉/ 時限バフ〈開眼〉が掛かった戦闘 (2026-11-13): 何も得られなかったのが〈徒労〉のせいだと分かる 1 行 / 2 倍になった 1 行
            string boon = gm.BattleBoonLine;
            //   〈徒労〉の別の形 (LayerLong・2026-11-14) はゴールドが出るので、 〈開眼〉と同じく後ろに足す。 既定の形 (UntilKing) と旧い形 (Stacks) は何も得られないので置き換える
            bool toilNothing = gm.LastBattleBoon == EventSystem.TimedEffects.BattleBoon.Toil && GameHooks.ToilMode != EventSystem.TimedEffects.ToilMode.LayerLong;
            if (boon != null) d.body = toilNothing ? boon + "。" : d.body + "\n" + boon + "。";
            AddInstabilityLine(gm, d, 0);      // 不安定化 (2026-11-13): この戦闘で溜まった分 (エスカレーション・勝ち・報酬の秘宝)
            d.buttons.Add(B("次へ", "ok", true));
            d.onAction = (act, _) => { _lastCoinsGained = 0; gm.ConfirmReward(); Refresh(); };
            return d;
        }

        // ── 〈門〉 ──

        private const int GateRelicPerPage = 10;

        private ScreenDef Gate(GameManager gm)
        {
            if (_gateRelicPick) return GateRelicPicker(gm);
            var run = gm.Run;
            bool ls = run.lastStandActive;
            int demand = GameLoop.GateBoons.CalcBloodDemand(run.playerMaxHP);
            int atkAdd = GameLoop.GateBoons.CalcBloodAtkBonus(demand);
            bool canBlood = !ls && run.playerMaxHP - demand >= 1;
            var relicCands = gm.GetGateRelicCandidates();
            bool canRelic = !ls && relicCands.Count > 0;
            if (!canRelic || _gateRelicIdx >= run.ownedPassiveItems.Count || (_gateRelicIdx >= 0 && !relicCands.Contains(_gateRelicIdx)))
                _gateRelicIdx = -1;
            bool canGold = !ls && run.coins >= GameLoop.GateBoons.TransferMinGold;
            if (!canBlood) _gateOffer[0] = false;
            if (!canGold) _gateOffer[2] = false;

            var d = New("〈門〉", "HP " + run.playerHP + "/" + run.playerMaxHP + "  所持金 " + run.coins + "G", 460);
            d.rowClickAction = "row_toggle";
            d.body = ls
                ? "ラストスタンド中は門へ代償を捧げられない。 追い風なしで決戦へ踏み込む。"
                : "捧げた代償はヴェスカ 4 連戦の追い風に変わる。 拒んでも欠陥は付かない。";
            d.bodyLines = 2;

            // ① 外縁の再構成 (血を捧げる)
            d.Items.Add(new ModalItem
            {
                name = (canBlood && _gateOffer[0] ? "[x] " : "[ ] ") + "① 外縁の再構成 (血を捧げる)",
                value = canBlood ? (_gateOffer[0] ? "捧げる" : "拒む") : "不可",
                desc = "捧げる: 最大 HP " + run.playerMaxHP + "→" + Mathf.Max(1, run.playerMaxHP - demand) + " ／ 決戦中 基礎攻撃+" + atkAdd
                     + "\n拒む: 最大 HP を温存して進む (追い風なし)",
                disabled = !canBlood,
            });

            // ② 起動 (秘宝を 1 個捧げる)
            string relicVal = !canRelic ? "不可" : _gateRelicIdx >= 0 ? "捧げる" : "拒む";
            string relicDesc;
            if (_gateRelicIdx >= 0)
            {
                string rid = run.ownedPassiveItems[_gateRelicIdx];
                var rdata = ItemDatabase.Instance?.GetItem(rid);
                GameLoop.GateBoons.ResolveItem(rid, out int rk, out int rt);
                relicDesc = "捧げる秘宝: 〈" + ItemDatabase.DisplayNameOf(rdata, rid) + "〉 [" + GameLoop.GateBoons.KindLabel(rk) + "・" + GameLoop.GateBoons.TierLabel(rt) + "]"
                          + "\n効果: " + GameLoop.GateBoons.DescribeRelicBoon(rk, rt) + " (その軸の偏重は 1 減る)";
            }
            else
            {
                relicDesc = "捧げる: 所持秘宝を 1 個選んで捧げ、 軸×レア度に応じた決戦バフを得る (その軸の偏重は 1 減る)"
                          + "\n拒む: 秘宝を残して進む (追い風なし)";
            }
            d.Items.Add(new ModalItem
            {
                name = (canRelic && _gateRelicIdx >= 0 ? "[x] " : "[ ] ") + "② 起動 (秘宝を 1 個捧げる)",
                value = relicVal,
                desc = relicDesc,
                disabled = !canRelic,
            });

            // ③ 転移 (金貨をすべて捧げる)
            int sh = GameLoop.GateBoons.CalcTransferShield(run.coins);
            int ch = GameLoop.GateBoons.CalcTransferCharge(run.coins);
            d.Items.Add(new ModalItem
            {
                name = (canGold && _gateOffer[2] ? "[x] " : "[ ] ") + "③ 転移 (金貨をすべて捧げる)",
                value = canGold ? (_gateOffer[2] ? "捧げる" : "拒む") : "不足 (" + GameLoop.GateBoons.TransferMinGold + "G〜)",
                desc = canGold
                    ? "捧げる: 全額 " + run.coins + "G 消費 → 各段開始 シールド+" + sh + "・充電+" + ch + "\n拒む: 金貨を残して進む (追い風なし)"
                    : "最低 " + GameLoop.GateBoons.TransferMinGold + "G 必要 (現在 " + run.coins + "G)。\n金貨を残したまま進む (追い風なし)。",
                disabled = !canGold,
            });

            if (!ls && AdviceAllowed)
            {
                int g1 = Ask(GameHooks.AdviceGateBlood), g2 = Ask(GameHooks.AdviceGateRelic), g3 = Ask(GameHooks.AdviceGateTransfer);
                if (g1 != GameHooks.NoAdvice && canBlood) d.Items[0].name += g1 == 1 ? " [ULTRA: 捧げる]" : " [ULTRA: 拒む]";
                if (g2 != GameHooks.NoAdvice && canRelic) d.Items[1].name += g2 >= 0 && g2 < run.ownedPassiveItems.Count
                    ? " [ULTRA: 〈" + ItemDatabase.DisplayNameOf(ItemDatabase.Instance?.GetItem(run.ownedPassiveItems[g2]), run.ownedPassiveItems[g2]) + "〉]" : " [ULTRA: 拒む]";
                if (g3 != GameHooks.NoAdvice && canGold) d.Items[2].name += g3 == 1 ? " [ULTRA: 捧げる]" : " [ULTRA: 拒む]";
            }
            d.buttons.Add(B("切り替える / 選ぶ", "toggle"));
            d.buttons.Add(B("門をくぐる", "go", true));
            d.footer = "行を押すと [x]/[ ] を切替（②は捧げる秘宝を選ぶ）";
            d.onAction = (a, sel) =>
            {
                if (a == "toggle" || a == "row_toggle")
                {
                    if (sel == 0)
                    {
                        if (canBlood) _gateOffer[0] = !_gateOffer[0];
                        else modal.ShowError("これ以上血を捧げられない");
                    }
                    else if (sel == 1)
                    {
                        if (canRelic) { _gateRelicPick = true; _gateRelicPage = 0; }
                        else modal.ShowError("捧げられる秘宝が無い");
                    }
                    else if (sel == 2)
                    {
                        if (canGold) _gateOffer[2] = !_gateOffer[2];
                        else modal.ShowError("最低 " + GameLoop.GateBoons.TransferMinGold + "G 必要");
                    }
                }
                else if (a == "go")
                {
                    gm.OfferGateBlood(_gateOffer[0]);
                    gm.OfferGateRelicAt(_gateRelicIdx);
                    gm.OfferGateTransfer(_gateOffer[2]);
                    gm.CompleteGateRitual();
                }
                Refresh();
            };
            return d;
        }

        private ScreenDef GateRelicPicker(GameManager gm)
        {
            var run = gm.Run;
            var cands = gm.GetGateRelicCandidates();
            int pages = SlicePage(cands.Count, GateRelicPerPage, ref _gateRelicPage, out int first, out int cnt);
            var d = New("〈門〉② 捧げる秘宝を選ぶ", "所持秘宝 " + cands.Count + " 品", 460);
            d.cols = 2;
            d.body = "1 個選んで捧げると、 その軸×レア度に応じた決戦バフを得る (捧げた秘宝は失われ、 偏重も 1 減る)。";
            d.bodyLines = 1;

            for (int i = 0; i < cnt; i++)
            {
                int ownedIdx = cands[first + i];
                string id = run.ownedPassiveItems[ownedIdx];
                var data = ItemDatabase.Instance?.GetItem(id);
                GameLoop.GateBoons.ResolveItem(id, out int rk, out int rt);
                string mark = ownedIdx == _gateRelicIdx ? "[x] " : "[ ] ";
                d.Items.Add(new ModalItem
                {
                    name = mark + ItemDatabase.DisplayNameOf(data, id),
                    icon = data != null ? data.id : id,
                    rarity = data != null ? data.rarity : (ItemRarity?)null,
                    value = GameLoop.GateBoons.KindLabel(rk) + "・" + GameLoop.GateBoons.TierLabel(rt),
                    desc = "【門の効果】" + GameLoop.GateBoons.DescribeRelicBoon(rk, rt)
                         + "\n【失う効果】" + (data?.description ?? ""),
                });
            }

            d.buttons.Add(B("この秘宝を捧げる", "pick", true));
            d.buttons.Add(B("捧げない (拒む)", "none"));
            AddNextPageButton(d, _gateRelicPage, pages);
            d.buttons.Add(B("戻る", "back"));
            d.footer = "捧げない場合は秘宝を残したまま進む (追い風なし)";
            d.onAction = (a, sel) =>
            {
                if (a == "pick" && sel >= 0 && sel < cnt)
                {
                    _gateRelicIdx = cands[first + sel];
                    _gateRelicPick = false;
                }
                else if (a == "none")
                {
                    _gateRelicIdx = -1;
                    _gateRelicPick = false;
                }
                else if (a == "page") _gateRelicPage = (_gateRelicPage + 1) % pages;
                else if (a == "back") _gateRelicPick = false;
                Refresh();
            };
            return d;
        }
    }
}
