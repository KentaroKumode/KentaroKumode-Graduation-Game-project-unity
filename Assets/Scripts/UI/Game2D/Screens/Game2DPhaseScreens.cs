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
        private string _eventResult, _eventLogText, _eventPostText;
        private bool _eventHasLog;
        private Game2DRunEndView _endView; private RunState _endRun;
        private enum RewardSub { None, Terminal, Choice, Weapon }
        private Game2DRewardBoardView _rewardBoard;
        private bool _rewardSessionOpen;
        private RewardSub _rewardSub;
        private Game2DRewardBoardView.Row _activeRewardRow;
        private readonly GateRitualState _gateState = new GateRitualState();
        private readonly InventoryGridView _gateRelicView = new InventoryGridView();
        private bool _gateRelicPick, _gateRelicInit;
        private int _exchangePage;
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
            var sbLog = new System.Text.StringBuilder();
            bool hasLog = false;
            if (result?.log != null && result.log.Count > 0)
            {
                // 語順整理 (P-07) + 同種別コンパクト結合 (B-2): ログ行を 1〜2 行へ圧縮し、スクロール前でも結末本文を見せる
                int Bucket(string s)
                {
                    if (!string.IsNullOrEmpty(s) && (s.StartsWith("確率分岐") || s.Contains("を振った:"))) return 0;
                    int k = EventScreenView.ClassifyResultLog(s);
                    return k == 1 ? 1 : k == 2 ? 2 : k == 3 ? 3 : 4;
                }
                for (int b = 0; b <= 4; b++)
                {
                    var grp = new List<string>();
                    foreach (var line in result.log)
                        if (!string.IsNullOrEmpty(line) && Bucket(line) == b) grp.Add(line);
                    if (grp.Count == 0) continue;
                    hasLog = true;
                    if (b == 0)
                    {
                        foreach (var line in grp) sbLog.Append("・").Append(line).Append('\n');
                    }
                    else
                    {
                        sbLog.Append("・").Append(string.Join(" / ", grp)).Append('\n');
                    }
                }
            }
            _eventHasLog = hasLog;
            _eventLogText = sbLog.ToString().TrimEnd('\n');
            string after = choice?.PostFlavorFor(result != null ? result.pickedBranch : -1);
            _eventPostText = string.IsNullOrEmpty(after) ? "" : after.Trim();
            _eventResult = string.IsNullOrEmpty(_eventLogText) ? _eventPostText
                         : string.IsNullOrEmpty(_eventPostText) ? _eventLogText
                         : _eventLogText + "\n" + _eventPostText;
            if (result != null && result.hasDieRoll && !GameHooks.BotDriving && !Application.isBatchMode)
            {
                _evView.rollingLines = _evLines != null ? new List<string>(_evLines) : null;
                _evView.rollingBar = _evView.bar != null ? new List<EventLayout.BarItem>(_evView.bar) : null;
                var dieId = result.dieRollDieId;
                var faces = EquippedDie.FacesOf(dieId);
                var kind = MapDieCheckKind(result.dieRollKind);
                var spec = new EventDieCheckSpec
                {
                    kind = kind,
                    target = result.dieRollTarget,
                    dieId = dieId,
                    dieLabel = EquippedDie.Label(dieId),
                    faces = faces,
                    chance = EventEffectRoles.DieRollChance(faces, result.dieRollKind, result.dieRollTarget),
                };
                _evView.dieOverlay.Begin(new EventDieCheckResult
                {
                    spec = spec,
                    d1 = result.dieRollD1,
                    d2 = result.dieRollD2,
                    success = result.dieRollSuccess,
                });
            }
            else
            {
                _evView.dieOverlay.Clear();
                _evView.rollingLines = null;
                _evView.rollingBar = null;
            }
            _evEpoch++;
            _dirty = true;
        }

        private static EventDieCheckKind MapDieCheckKind(EventDieRollKind k)
        {
            switch (k)
            {
                case EventDieRollKind.SumAtMost:  return EventDieCheckKind.SumAtMost;
                case EventDieRollKind.FaceEquals: return EventDieCheckKind.FaceEquals;
                case EventDieRollKind.Doubles:    return EventDieCheckKind.Doubles;
                case EventDieRollKind.AllEven:    return EventDieCheckKind.AllEven;
                case EventDieRollKind.AllOdd:     return EventDieCheckKind.AllOdd;
                default:                          return EventDieCheckKind.SumAtLeast;
            }
        }

        private static EventEffect FindDieRollEffect(List<EventEffect> effs)
        {
            if (effs == null) return null;
            for (int i = 0; i < effs.Count; i++)
                if (effs[i] != null && effs[i].type == EventEffectType.DieRoll) return effs[i];
            return null;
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
            if (_invOverlay)
            {
                if (!Game2DNavExtras.IsInventoryShown) { _invOverlay = false; _dirty = true; }
                else { GameManager.EventKeysByScreen = false; return; }
            }
            var ph = gm.CurrentPhase;
            // イベント・〈門〉・裂け目の前が出ている間は、 キーも画面が受ける (スクロール・選択肢移動・確定)
            bool evKeys = ph == GameManager.GamePhase.EventEncounter && _evLines != null && Game2DEventScreen.Showing && !modal.IsOpen;
            bool riftKeys = ph == GameManager.GamePhase.RiftChoice && Game2DEventScreen.Showing && !modal.IsOpen;
            bool gateKeys = ph == GameManager.GamePhase.GateRitual && !_gateRelicPick && Game2DEventScreen.Showing && !modal.IsOpen;
            GameManager.EventKeysByScreen = evKeys || riftKeys || gateKeys;
            if (evKeys && !Game2DLoadingScreen.Blocking) EventKeys(gm);
            else if (riftKeys && !Game2DLoadingScreen.Blocking) RiftKeys(gm);
            else if (gateKeys && !Game2DLoadingScreen.Blocking) GateKeys(gm);
            if (ph != _shown) { _shown = ph; _dirty = true; _shopTab = Game2DShopView.TabShelf; _robArmed = false; _weaponArmed = -1; _sellPage = 0; _exchangePage = 0; _shopAxis = false; _termDeckView = false; _termPick = TermPick.None; _termDeckCanvas.ResetView(); modal.ResetDoubleClick(); if (ph != GameManager.GamePhase.Reward) { _rewardSessionOpen = false; _rewardSub = RewardSub.None; _activeRewardRow = null; } if (ph == GameManager.GamePhase.RestStop) _restInitSel = true; if (ph == GameManager.GamePhase.ShopVisit) { _shopInitVisit = true; _shopBuyCount = 0; _shopLine = MerchantWelcome(gm.Run); } if (ph != GameManager.GamePhase.EventEncounter) { _eventResult = null; _eventLogText = null; _eventPostText = null; _eventHasLog = false; _evView.dieOverlay.Clear(); _evView.rollingLines = null; _evView.rollingBar = null; } if (ph == GameManager.GamePhase.GateRitual) { _gateState.Reset(); _gateRelicPick = false; _gateRelicInit = false; _evSelFor = null; } }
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
            if (pend != _lastPending) { _lastPending = pend; _termDeckView = false; _dirty = true; }
            // イベントが替わった (同じフェーズのまま・QA の口 QaBattle.ShowEvent で続けて出した時など) も描き直す
            var evNow = ph == GameManager.GamePhase.EventEncounter && EventEncounter.Instance != null ? EventEncounter.Instance.Current : null;
            if (evNow != _evSeen || (evNow != null && gm.EventChoiceResolved != _evSeenResolved)) { _evSeen = evNow; _evSeenResolved = gm.EventChoiceResolved; _dirty = true; }
            // 作り直しの依頼 (RequestRebuild・QA の口が同じイベント・同じフェーズのまま層や所持金を替えて出し直した時): 最初の頁から作り直す
            if (_rebuildSeen != _rebuildSerial) { _rebuildSeen = _rebuildSerial; _evKey = null; _evSelFor = null; if (ph == GameManager.GamePhase.RestStop) _restInitSel = true; if (ph == GameManager.GamePhase.ShopVisit) _shopInitVisit = true; _dirty = true; }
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

        private void CloseIfOpen() { _invOverlay = false; if (_open) { modal.Close(); _open = false; } Game2DEventScreen.Hide(); }
        private bool _invOverlay;

        /// <summary>判断画面の左上バッグアイコンから閲覧専用の持ち物（秘宝・武器・賽・消耗品＋山札）を開き、閉じたら元画面へ戻す。</summary>
        private void OpenBag(GameManager gm)
        {
            if (gm == null || gm.Run == null) return;
            bool overEvent = _evBuilt && Game2DEventScreen.Showing && !_open;
            if (!Game2DNavExtras.OpenInventoryReadOnly(gm, () =>
            {
                _invOverlay = false;
                if (overEvent) { modal?.Close(); Game2DEventScreen.MarkDirty(); }
                else { _dirty = true; }
            })) return;
            _invOverlay = true;
        }

        /// <summary>判断画面・イベントの左上ステータスボタン (または C キー) から見開き本ステータス画面を開き、閉じたら元画面へ戻す。</summary>
        private void OpenStatus(GameManager gm)
        {
            if (gm == null || gm.Run == null) return;
            bool overEvent = _evBuilt && Game2DEventScreen.Showing && !_open;
            if (!Game2DNavExtras.OpenStatusReadOnly(gm, () =>
            {
                _invOverlay = false;
                if (overEvent) { modal?.Close(); Game2DEventScreen.MarkDirty(); }
                else { _dirty = true; }
            })) return;
            _invOverlay = true;
        }

        private ScreenDef AttachBag(ScreenDef d, GameManager gm, int bagY = 9, bool statusBesideBag = false)
        {
            if (d != null && gm != null && gm.Run != null)
            {
                d.showBag = true;
                d.bagY = bagY;
                d.onBag = () => OpenBag(gm);
                d.showStatus = true;
                d.statusBesideBag = statusBesideBag;
                d.onStatus = () => OpenStatus(gm);
            }
            return d;
        }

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
            if (ph == GameManager.GamePhase.Reward) return RewardHub(gm);
            if (run != null && run.pendingWeaponIds.Count > 0 && ph != GameManager.GamePhase.Combat && ph != GameManager.GamePhase.BattleResult && ph != GameManager.GamePhase.EventEncounter) return WeaponSwap(gm);
            if (run != null && run.pendingTerminalOffer.Count > 0 && ph != GameManager.GamePhase.Combat && ph != GameManager.GamePhase.BattleResult && ph != GameManager.GamePhase.EventEncounter)
                return TerminalReward(gm);      // 山札 (ADR-0014) の報酬
            if (ph == GameManager.GamePhase.MapNavigation && gm.PendingStartingPassiveChoices.Count > 0) return StartingPick(gm);
            if (ph == GameManager.GamePhase.MapNavigation && gm.PendingEventPassiveOffers.Count > 0) return EventPassivePick(gm);
            if (ph == GameManager.GamePhase.MapNavigation && gm.PendingEventDiceOffers.Count > 0) return EventDicePick(gm);
            // イベントの「山札から端子を抜く」(2026-11-21): 休憩で抜く時と同じ山札の一覧
            if (ph == GameManager.GamePhase.MapNavigation && gm.PendingEventTerminalRemovals > 0) { if (_termPick != TermPick.EventRemove) _termDeckCanvas.ResetView(); _termPick = TermPick.EventRemove; return TerminalDeckList(gm); }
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
                                simpleDesc = data != null && !string.IsNullOrEmpty(data.simpleDescription) ? data.ResolveDescription(true) : null,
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
                    // Issue #70 案 A: 4 層灰燼の王撃破後を含め全層で FloorClear 確認窓を挟まず即座に次層ロードへ進める。
                    if (GameManager.ShouldAutoSkipFloorClear(run, GameHooks.BotDriving, Application.isBatchMode, Application.isPlaying))
                    {
                        gm.ConfirmFloorClear();
                        return null;
                    }
                    string after = Endings.AftermathOf(run);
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
                case GameManager.GamePhase.RiftChoice: return RiftChoice(gm);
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
                            customBackdropPx = clear ? null : Game2DRunEndView.TakePendingDefeatBackdrop(),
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
            => run == null ? "" : "HP " + run.playerHP + "/" + run.playerMaxHP + "  所持金 " + run.coins + "G";

        /// <summary>品の提示の行 (報酬・品を選ぶ・開幕の秘宝)。 呪物の賽の呪いの付いた品 (2026-11-25) は名前を赤にし、 右に「呪い」、 説明の頭に代価を出す。</summary>
        private static ModalItem OfferRow(string id)
        {
            var data = ItemDatabase.Instance?.GetItem(id);
            var it = new ModalItem
            {
                name = ItemDatabase.DisplayNameOf(data, id),
                desc = data?.description,
                simpleDesc = data != null && !string.IsNullOrEmpty(data.simpleDescription) ? data.ResolveDescription(true) : null,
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
            d.onAction = (a, sel) =>
            {
                if (a == "pick" || a == "skip") gm.ResolveStartingPassive(a == "skip" ? -1 : Mathf.Clamp(sel, 0, cands.Count - 1));
                Refresh();
            };
            return d;
        }

        // ── イベントの「パッシブアイテムをNつから選ぶ」(2026-11-12)。 開幕パッシブの選択と同じ形 ──

        private ScreenDef EventPassivePick(GameManager gm)
        {
            var cands = gm.PendingEventPassiveOffers[0];
            string rem = gm.PendingEventPassiveOffers.Count > 1 ? "残り " + gm.PendingEventPassiveOffers.Count : null;
            string info = RunSubInfo(gm.Run);
            string sub = string.IsNullOrEmpty(rem) ? (string.IsNullOrEmpty(info) ? null : info) : (string.IsNullOrEmpty(info) ? rem : rem + "  " + info);
            var d = New("秘宝を選ぶ", sub, 460); d.cards = true;
            d.body = cands.Count > 1 ? "差し出された品から 1 つ選ぶ。 見送ればゴールドになる。" : "受け取るか、 見送ってゴールドにする。";
            foreach (var id in cands) d.Items.Add(OfferRow(id));
            d.buttons.Add(B(cands.Count > 1 ? "選ぶ" : "受け取る", "pick", true));
            d.buttons.Add(SkipButton(cands));
            Advise(d, GameHooks.AdviceOffer, cands, "skip");
            d.onAction = (a, sel) =>
            {
                if (a == "pick" || a == "skip") gm.ResolveEventPassiveOffer(a == "skip" ? -1 : Mathf.Clamp(sel, 0, cands.Count - 1));
                Refresh();
            };
            return AttachBag(d, gm, 9);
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
            d.note = "入れ替えると前の賽は手元に残らない";
            d.body = "差し出された賽と、 今の賽を入れ替えられる。 前の賽は手元に残らない。";
            foreach (var id in cands)
            {
                var data = ItemDatabase.Instance?.GetItem(id);
                string facesTxt = "面 " + string.Join(" ", EquippedDie.FacesOf(id));
                d.Items.Add(new ModalItem
                {
                    name = EquippedDie.Label(id),
                    icon = id,
                    rarity = data != null ? data.rarity : (ItemRarity?)null,
                    value = facesTxt,
                    desc = string.IsNullOrEmpty(data?.description) ? facesTxt : data.description,
                    simpleDesc = data != null && !string.IsNullOrEmpty(data.simpleDescription) ? data.ResolveDescription(true) : null,
                });
            }
            d.buttons.Add(B("替える", "pick", true));
            d.buttons.Add(B("やめる", "keep"));
            d.onAction = (a, sel) =>
            {
                gm.ResolveEventDiceOffer(a == "pick" ? Mathf.Clamp(sel, 0, cands.Count - 1) : -1);
                Refresh();
            };
            return AttachBag(d, gm, 9);
        }

        private readonly Game2DChallengePickView _challengePickView = new Game2DChallengePickView();

        // ── 挑戦カード (docs/GAME.md §23-25): 層の入口で 2 枚から 1 枚。 専用全画面カード UI (方式 2) で提示 ──

        private ScreenDef ChallengePick(GameManager gm)
        {
            var offer = gm.ChallengeOffer; int tier = gm.PendingChallengeTiers[0];
            bool sin = tier >= MetaProgression.ChallengeCards.SinTier;
            int adv = Ask(GameHooks.AdviceChallenge);
            int advIdx = (adv != GameHooks.NoAdvice && offer != null && adv >= 0 && adv < offer.Count) ? adv : -1;
            var v = _challengePickView;
            v.SyncOffer(offer, tier, gm.PendingChallengeTiers.Count, gm.Run != null ? RunSubInfo(gm.Run) : null, advIdx);
            v.onPick = sel =>
            {
                gm.ResolveChallengePick(Mathf.Clamp(sel, 0, Mathf.Max(0, (offer != null ? offer.Count : 1) - 1)));
                Refresh();
            };
            return new ScreenDef
            {
                id = "phase",
                jp = true,
                title = sin ? "大罪をひとつ背負う" : "試練をひとつ選ぶ",
                w = Game2DLayout.Width,
                h = Game2DLayout.Height,
                plate = true,
                bare = true,
                canvas = v,
            };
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
            v.hp = run.playerHP; v.maxHp = run.playerMaxHP; v.provision = run.provision; v.coins = run.coins; v.materials = run.weaponMaterials;
            v.provisionCap = run.provisionCap > 0 ? run.provisionCap : GameHooks.ProvisionBaseMax;
            var fp = BuildForgePreview(run);
            v.forgePreview = fp;
            int forgeDispCost = fp.canUpgrade ? fp.totalCost : wCost;
            v.opts = new List<Game2DRestView.Opt>
            {
                new Game2DRestView.Opt { name = "休む", icon = "rest_heal", verb = "休む", isRecovery = true, hpGain = Mathf.Max(1, healAmt), desc = "ターンも物資も使わない",
                    note = "HP +" + (Mathf.Min(run.playerMaxHP, run.playerHP + healAmt) - run.playerHP), noteTone = Game2DRestFx.GreenHi },
                new Game2DRestView.Opt { name = "多めに休む", icon = "rest_more", verb = "多めに休む", isRecovery = true, off = !canMore, hpGain = canMore ? Mathf.Max(1, moreHealAmt) : 0,
                    provDelta = -moreProv,
                    desc = canMore ? "物資 " + moreProv + "・" + moreTurns + "T消費 (追跡者が動く)" : "物資が足りない (" + moreProv + " 要る)",
                    warn = stormDmg > 0 ? "嵐で -" + stormDmg + " HP" + (stormLethal ? "・致死" : "") : null,
                    note = canMore ? "物資" + moreProv + "・" + moreTurns + "T" : "×物資不足", noteTone = canMore ? (stormLethal ? Game2DRestFx.RedWarn : Game2DRestFx.Gold2) : Game2DRestFx.RedWarn },
                new Game2DRestView.Opt { name = "鍛える", icon = "rest_forge", verb = "武器を鍛える", isRecovery = false, off = !canForge,
                    matDelta = wMaxed ? 0 : -forgeDispCost,
                    desc = wMaxed ? "装備中の武器は最大まで強化されている。" : canForge ? "素材 " + forgeDispCost + " を使って武器を強化する。" : "素材が足りない (" + wCost + " 要る・所持 " + run.weaponMaterials + ")。",
                    note = wMaxed ? "最大強化" : canForge ? "素材 " + forgeDispCost : "×素材 " + wCost, noteTone = canForge ? Game2DRestFx.DimC : Game2DRestFx.RedWarn },
                new Game2DRestView.Opt { name = "山札から抜く", icon = "rest_trim", isRecovery = false, off = !canTerm, verb = "抜く札を選ぶ",
                    desc = canTerm ? "山札からカードを 1 枚、恒久的に抜く。" : "山札が下限 (" + CombatSystem.TerminalCards.MinDeckSize + "枚) のため抜けない。",
                    note = canTerm ? "山札 " + deckN + "枚" : "×抜けない", noteTone = canTerm ? Game2DRestFx.DimC : Game2DRestFx.RedWarn },
                new Game2DRestView.Opt { name = "カードを強化する", shortName = "カード強化", icon = "rest_upgrade", isRecovery = false, off = !canUp, verb = "強化札を選ぶ",
                    matDelta = anyUp ? -upCost : 0,
                    desc = !anyUp ? "山札に強化できるカードが無い。" : canUp ? "素材 " + upCost + " を使って山札のカードを 1 枚強化する。" : "素材が足りない (" + upCost + " 要る・所持 " + run.weaponMaterials + ")。",
                    note = !anyUp ? "×強化不可" : canUp ? "素材 " + upCost : "×素材 " + upCost, noteTone = canUp ? Game2DRestFx.DimC : Game2DRestFx.RedWarn },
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
                    case 3: _termPick = TermPick.Rest; _termDeckCanvas.ResetView(); break;
                    case 4: _termPick = TermPick.RestUpgrade; _termDeckCanvas.ResetView(); break;
                    default: gm.RestHeal(); break;
                }
                Refresh();
            };
            return AttachBag(new ScreenDef { id = "phase", jp = true, title = "休憩", w = Game2DLayout.Width, h = Game2DLayout.Height, plate = true, bare = true, canvas = v }, gm, 32);
        }

        /// <summary><see cref="GameManager.RestUpgrade"/> の 1 段/2 段強化ループを非破壊でシミュレートし、公式レアリティ表記の強化見込みを構築する。</summary>
        public static Game2DRestView.ForgePreview BuildForgePreview(RunState run)
        {
            var fp = new Game2DRestView.ForgePreview();
            if (run == null || string.IsNullOrEmpty(run.equippedWeaponId)) return fp;

            var db = ItemDatabase.Instance;
            var curDef = db != null ? db.GetItem(run.equippedWeaponId) : null;
            fp.hasWeapon = true;
            fp.beforeItemId = run.equippedWeaponId;
            fp.beforePlus = run.weaponPlus;
            fp.beforeRarity = curDef != null ? curDef.rarity : ItemRarity.SILVER;
            fp.beforeName = FormatWeaponName(run.equippedWeaponId, curDef, run.weaponPlus);

            int firstCost = GameManager.WeaponUpgradeCost(run);
            fp.nextStepCost = firstCost;
            if (firstCost == int.MaxValue)
            {
                fp.isMaxed = true;
                fp.canUpgrade = false;
                fp.afterItemId = fp.beforeItemId;
                fp.afterName = fp.beforeName;
                fp.afterRarity = fp.beforeRarity;
                fp.afterPlus = fp.beforePlus;
                fp.failReason = "装備中の武器は最大まで強化されている。";
                return fp;
            }

            var sim = new RunState
            {
                equippedWeaponId = run.equippedWeaponId,
                weaponPlus = run.weaponPlus,
                limitBreakStage = run.limitBreakStage,
                weaponMaterials = run.weaponMaterials,
            };

            var beforePassives = new HashSet<string>(ItemSystem.PassiveSkills.WeaponProgression.Compute(run.equippedWeaponId, run.weaponPlus));
            int beforeDef = curDef != null ? curDef.DefenseAt(run.weaponPlus) : 0;
            int beforePen = curDef != null ? curDef.ArmorPenAt(run.weaponPlus) : 0;

            if (run.weaponMaterials < firstCost)
            {
                fp.canUpgrade = false;
                fp.steps = 0;
                fp.totalCost = firstCost;
                fp.failReason = "素材が足りない (" + firstCost + " 要る・所持 " + run.weaponMaterials + ")。";
                if (SimulateSingleWeaponStep(sim, out string tgtId, out int tgtPlus))
                {
                    var tgtDef = db != null ? db.GetItem(tgtId) : null;
                    fp.afterItemId = tgtId;
                    fp.afterPlus = tgtPlus;
                    fp.afterRarity = tgtDef != null ? tgtDef.rarity : fp.beforeRarity;
                    fp.afterName = FormatWeaponName(tgtId, tgtDef, tgtPlus);
                    fp.defDelta = (tgtDef != null ? tgtDef.DefenseAt(tgtPlus) : beforeDef) - beforeDef;
                    fp.armorPenDelta = (tgtDef != null ? tgtDef.ArmorPenAt(tgtPlus) : beforePen) - beforePen;
                    fp.unlockedPassive = FindUnlockedWeaponPassive(beforePassives, ItemSystem.PassiveSkills.WeaponProgression.Compute(tgtId, tgtPlus));
                }
                else
                {
                    fp.afterItemId = fp.beforeItemId;
                    fp.afterName = fp.beforeName;
                    fp.afterRarity = fp.beforeRarity;
                    fp.afterPlus = fp.beforePlus;
                }
                return fp;
            }

            int matsLeft = run.weaponMaterials;
            int totalUsed = 0;
            int stepsDone = 0;
            string curId = run.equippedWeaponId;
            int curPlus = run.weaponPlus;

            for (int k = 0; k < 2; k++)
            {
                sim.equippedWeaponId = curId;
                sim.weaponPlus = curPlus;
                sim.weaponMaterials = matsLeft;
                int wc = GameManager.WeaponUpgradeCost(sim);
                if (wc == int.MaxValue || matsLeft < wc) break;
                if (!SimulateSingleWeaponStep(sim, out string nextId, out int nextPlus)) break;
                matsLeft -= wc;
                totalUsed += wc;
                stepsDone++;
                if (stepsDone == 1 && nextId == curId && nextPlus > 0)
                {
                    fp.hasIntermediatePlus = true;
                    var midDef = db != null ? db.GetItem(nextId) : null;
                    fp.midName = FormatWeaponName(nextId, midDef, nextPlus);
                }
                curId = nextId;
                curPlus = nextPlus;
            }

            var afterDef = db != null ? db.GetItem(curId) : null;
            fp.steps = stepsDone;
            fp.totalCost = totalUsed;
            fp.canUpgrade = stepsDone > 0;
            fp.afterItemId = curId;
            fp.afterPlus = curPlus;
            fp.afterRarity = afterDef != null ? afterDef.rarity : fp.beforeRarity;
            fp.afterName = FormatWeaponName(curId, afterDef, curPlus);
            fp.defDelta = (afterDef != null ? afterDef.DefenseAt(curPlus) : beforeDef) - beforeDef;
            fp.armorPenDelta = (afterDef != null ? afterDef.ArmorPenAt(curPlus) : beforePen) - beforePen;
            fp.unlockedPassive = FindUnlockedWeaponPassive(beforePassives, ItemSystem.PassiveSkills.WeaponProgression.Compute(curId, curPlus));
            return fp;
        }

        private static bool SimulateSingleWeaponStep(RunState sim, out string nextId, out int nextPlus)
        {
            nextId = sim.equippedWeaponId;
            nextPlus = sim.weaponPlus;
            var db = ItemDatabase.Instance;
            bool prog = ItemSystem.PassiveSkills.WeaponProgression.IsProgressionWeapon(sim.equippedWeaponId);
            if (prog)
            {
                if (sim.weaponPlus == 0)
                {
                    nextId = sim.equippedWeaponId;
                    nextPlus = 1;
                    return true;
                }
                string next = GameManager.ChooseUpgradeTarget(sim);
                if (string.IsNullOrEmpty(next)) return false;
                var nextDef = db != null ? db.GetItem(next) : null;
                if (GameHooks.WeaponTierCap > 0 && nextDef != null && nextDef.tier > GameHooks.WeaponTierCap) return false;
                nextId = next;
                nextPlus = 0;
                return true;
            }
            string nonProgNext = GameManager.NextTierWeaponId(sim.equippedWeaponId);
            if (string.IsNullOrEmpty(nonProgNext)) return false;
            var npDef = db != null ? db.GetItem(nonProgNext) : null;
            if (GameHooks.WeaponTierCap > 0 && npDef != null && npDef.tier > GameHooks.WeaponTierCap) return false;
            nextId = nonProgNext;
            nextPlus = 0;
            return true;
        }

        private static string FormatWeaponName(string id, CompleteItemData def, int plus)
        {
            string n = def != null && !string.IsNullOrEmpty(def.displayName) ? def.displayName : (id ?? "");
            return plus > 0 ? (n + "+") : n;
        }

        private static string FindUnlockedWeaponPassive(HashSet<string> before, List<string> after)
        {
            if (after == null || after.Count == 0) return null;
            for (int i = after.Count - 1; i >= 0; i--)
            {
                string pName = after[i];
                if (!string.IsNullOrEmpty(pName) && !before.Contains(pName))
                    return pName;
            }
            return null;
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

        // ── ショップ (枠なし全画面・一人称木製露店 480×270・Game2DShopView) ──
        //   3 タブ構成: 棚 (秘宝 5 + 消耗品 3 + 賽 1 + 強化素材 1 + 補給 2)・カード (3 枚)・売る (2 列×5 行)。
        //   強盗は 2 度押しで確定 (商人との戦闘になり、 以降の店の値段が上がる・1 ラン 1 回・整備パネルで解禁)。

        private readonly Game2DShopView _shopView = new Game2DShopView();
        private bool _shopInitVisit, _robArmed, _shopAxis;
        private int _shopTab, _sellPage;
        private int _shopReturnTab = Game2DShopView.TabShelf;
        private int _weaponArmed = -1;      // 入れ替えの警告を出した武器の行 (もう一度「買う」で買う)
        private const int SellPerPage = 10;

        /// <summary>現在アクティブな枠なしショップ画面 (検証・デバッグ用)。</summary>
        internal Game2DShopView ShopView => _shopView;

        private struct SellEntry { public ShopManager.SellSource src; public int index, count; public string name, baseName, desc, simpleDesc, icon, price; public ItemRarity? rarity; }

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
            string simpleDesc = data != null && !string.IsNullOrEmpty(data.simpleDescription) ? kindTag + data.ResolveDescription(true) : null;
            return new SellEntry { src = src, index = i, count = 1, name = baseNm, baseName = baseNm, desc = kindTag + (data?.description ?? ""), simpleDesc = simpleDesc, icon = data != null ? data.id : id, price = ShopManager.SellPriceLabel(id), rarity = data != null ? data.rarity : (ItemRarity?)null };
        }

        private ScreenDef Shop(GameManager gm)
        {
            Game2DTutorial.Request(TutorialTopics.Shop);      // 手引き「ショップ」: 初めてショップに入った
            if (_termPick != TermPick.None) return TerminalDeckList(gm);
            if (_shopAxis && _shopTab == Game2DShopView.TabShelf) return ShopAxisReroll(gm);
            return ShopFrameless(gm);
        }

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

        private void SetShopDialogue(string line, bool warn = false)
        {
            _shopLine = line;
            _shopView.ShowDialogue(line, warn);
        }

        private void SwitchShopTab(GameManager gm, int nextTab)
        {
            nextTab = Mathf.Clamp(nextTab, Game2DShopView.TabShelf, Game2DShopView.TabSell);
            int prevTab = _shopTab;
            _shopView.BeginShelfPan(prevTab, nextTab);
            _robArmed = false;
            _weaponArmed = -1;
            _shopAxis = false;
            _shopTab = nextTab;
            if (nextTab == Game2DShopView.TabShelf || nextTab == Game2DShopView.TabCards)
                _shopReturnTab = nextTab;
            if (_shopTab == Game2DShopView.TabSell) _sellPage = 0;
            bool wantSell = _shopTab == Game2DShopView.TabSell;
            if (gm.ShopSellMode != wantSell) gm.ToggleShopSellMode();
            modal?.ResetDoubleClick();
            _shopView.ResetForTab(_shopTab);
        }

        /// <summary>店の手の番号 (GameHooks.AdviceShop) を画面の言葉へ。</summary>
        private static string ShopAdviceText(RunState run, int a)
        {
            string Item(string id) => "〈" + ItemDatabase.DisplayNameOf(ItemDatabase.Instance?.GetItem(id), id) + "〉";
            var inv = ShopManager.Instance != null ? ShopManager.Instance.Current : null;
            if (a == -2) return "店を出る";
            if (a == -1) return "振り直す";
            if (a == -3) return "物資の包";
            if (a >= 300) return "抜く " + (run.terminalDeck != null && a - 300 < run.terminalDeck.Count ? "〈" + CombatSystem.TerminalCards.DisplayNameOf(run.terminalDeck[a - 300]) + "〉" : "");
            if (a >= 200) return "カードの棚 " + (a - 200 + 1) + " 番";
            if (a >= 100) return "売る " + (a - 100 < run.ownedPassiveItems.Count ? Item(run.ownedPassiveItems[a - 100]) : "");
            return "買う " + (inv?.slots != null && a >= 0 && a < inv.slots.Count && inv.slots[a] != null ? Item(inv.slots[a].itemId) : "");
        }

        private static void ApplyShopAdvice(Game2DShopView v, RunState run, List<SellEntry> sellAll, int sellFirst, int sellCnt)
        {
            v.adviceBanner = null;
            int a = Ask(GameHooks.AdviceShop);
            if (a == GameHooks.NoAdvice) return;

            if (a == -2)
            {
                MarkBtnAdvice(v, "leave");
                return;
            }
            if (a == -1)
            {
                if (v.tab == Game2DShopView.TabShelf) MarkBtnAdvice(v, "reroll");
                else v.adviceBanner = "棚で 振り直す";
                return;
            }
            if (a == -3 || a == -4 || (a >= 0 && a < 100))
            {
                if (v.tab == Game2DShopView.TabShelf)
                {
                    for (int i = 0; i < v.shelfItems.Count; i++)
                        if (v.shelfItems[i].actionId == a) { v.shelfItems[i].advised = true; return; }
                }
                v.adviceBanner = "棚で " + ShopAdviceText(run, a);
                return;
            }
            if (a >= 200 && a < 300)
            {
                int ci = a - 200;
                if (v.tab == Game2DShopView.TabCards && ci >= 0 && ci < v.cardItems.Count) { v.cardItems[ci].advised = true; return; }
                v.adviceBanner = "カードで " + ShopAdviceText(run, a);
                return;
            }
            if (a >= 300)
            {
                if (v.tab == Game2DShopView.TabCards) { MarkBtnAdvice(v, "remove"); return; }
                v.adviceBanner = "カードで " + ShopAdviceText(run, a);
                return;
            }
            if (a >= 100 && a < 200)
            {
                int ownedIdx = a - 100;
                if (v.tab == Game2DShopView.TabSell && sellAll != null)
                {
                    for (int i = 0; i < sellCnt; i++)
                    {
                        var e = sellAll[sellFirst + i];
                        if (e.src == ShopManager.SellSource.Passive && e.index == ownedIdx)
                        {
                            v.sellItems[i].advised = true;
                            return;
                        }
                    }
                    if (v.sellPages > 1) { MarkBtnAdvice(v, "page"); return; }
                }
                v.adviceBanner = "売るで " + ShopAdviceText(run, a);
            }
        }

        private static void MarkBtnAdvice(Game2DShopView v, string action)
        {
            for (int i = 0; i < v.buttons.Count; i++)
                if (v.buttons[i].action == action) { v.buttons[i].advised = true; return; }
        }

        private static string SlotGroup(ShopSlotKind k)
            => k == ShopSlotKind.Passive ? "秘宝" : k == ShopSlotKind.Consumable ? "消耗品" : k == ShopSlotKind.Weapon ? "武器" : k == ShopSlotKind.Dice ? "賽" : "素材";

        private static string RarityShortJp(ItemRarity r)
            => r == ItemRarity.BRONZE ? "銅" : r == ItemRarity.SILVER ? "銀" : r == ItemRarity.GOLD ? "金" : r == ItemRarity.LEGENDARY ? "伝説" : "";

        private static string SlotKindBadge(ShopSlot s, ItemRarity? rarity, string axis)
        {
            string grp = SlotGroup(s.kind);
            if (!rarity.HasValue) return grp;
            string rs = RarityShortJp(rarity.Value);
            string baseLbl = string.IsNullOrEmpty(rs) ? grp : grp + "・" + rs;
            return s.kind == ShopSlotKind.Passive && !string.IsNullOrEmpty(axis) ? baseLbl + "・" + axis : baseLbl;
        }

        private static string CompactCardMarks(CombatSystem.TerminalDef t)
        {
            if (t == null) return "";
            if (!string.IsNullOrEmpty(t.condLabel)) return t.rare ? t.condLabel + "・レア" : t.condLabel;
            if (t.rare) return "レア";
            if (t.disposable) return "使い捨て";
            if (t.permanent) return "常設";
            if (!string.IsNullOrEmpty(t.axis)) return t.axis;
            if (t.capacity > 1) return t.capacity + "個";
            return "";
        }

        private static string CompactCardSummary(CombatSystem.TerminalDef t)
        {
            if (t == null || string.IsNullOrEmpty(t.description)) return "";
            string s = t.description.Replace("\r", "").Replace("\n", " ").Trim();
            string[] prefixes = { "出目を攻撃に。", "出目を防御に。", "出目をシールドに。" };
            foreach (var pre in prefixes)
                if (s.StartsWith(pre, System.StringComparison.Ordinal) && s.Length > pre.Length + 1)
                { s = s.Substring(pre.Length).Trim(); break; }
            int dot = s.IndexOf('。');
            if (dot > 0) s = s.Substring(0, dot);
            return s;
        }

        // ── タグ指定リロール (2026-11-20・B-6 で「軸」→「タグ」統一) ──
        private ScreenDef ShopAxisReroll(GameManager gm)
        {
            var run = gm.Run; var sm = ShopManager.Instance; var inv = sm != null ? sm.Current : null;
            int price = sm != null ? sm.AxisRerollPrice : 0;
            var d = New("タグ指定で振り直す", "所持金 " + run.coins + "G", 460); d.plate = true;
            d.body = "出現の枠 " + ItemSystem.AxisPool.SlotsLabel(run) + " のタグか金を選ぶ。 未購入の秘宝 " + ShopManager.AxisRerollGuaranteed + " 枠がそのタグの品になり、 残りの枠とカードも出やすくなる。"; d.bodyLines = 2;
            var axList = new List<string>(run.lockedAxes) { ItemSystem.PassiveSkills.AxisRules.Gold };
            var axes = axList.ToArray();
            foreach (var ax in axes)
            {
                d.Items.Add(new ModalItem
                {
                    name = ax, value = "所持 " + ItemSystem.PassiveSkills.AxisRules.Count(run, ax),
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
                        if (sel < 0 || sel >= axes.Length) modal.ShowError("タグを選ぶ");
                        else if (gm.ShopReroll(axes[sel])) { _shopAxis = false; Game2DSfx.DiceRoll(3, 0.24f, 0.65f); SetShopDialogue("「棚を入れ替えた。よく見ろ」"); }
                        else { modal.ShowError("振り直せない (所持金が足りない)"); SetShopDialogue("「……金が足りないな」"); }
                        break;
                    case "back": _shopAxis = false; break;
                }
                Refresh();
            };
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

        private ScreenDef ShopFrameless(GameManager gm)
        {
            var run = gm.Run;
            var sm = ShopManager.Instance;
            var inv = sm != null ? sm.Current : null;
            var v = _shopView;

            if (_shopInitVisit)
            {
                _shopInitVisit = false;
                _shopTab = Game2DShopView.TabShelf;
                _shopReturnTab = Game2DShopView.TabShelf;
                _robArmed = false;
                _weaponArmed = -1;
                string welcome = string.IsNullOrEmpty(_shopLine) ? MerchantWelcome(run) : _shopLine;
                v.ResetForVisit(welcome);
            }

            v.tab = _shopTab;
            v.coins = run.coins;
            v.provision = run.provision;
            v.provisionCap = run.provisionCap;
            int deckN = run.terminalDeck != null ? run.terminalDeck.Count : 0;
            v.deckCount = deckN;
            v.kwLocked = ItemSystem.AxisPool.IsLocked(run);
            v.kwLabel = ItemSystem.AxisPool.SlotsLabel(run);
            v.lockedAxes = run.lockedAxes;
            v.kwTip = v.kwLocked
                ? "出現(ロック済): この4タグと枠外(金・なし)の秘宝・カードのみ出現"
                : "出現: 秘宝を拾うと枠が埋まり、4枠揃うとその4タグと枠外のみ出現";

            v.shelfItems.Clear();
            v.cardItems.Clear();
            v.sellItems.Clear();
            v.buttons.Clear();

            int packs = sm != null ? sm.ProvisionPacksLeft : 0;
            int packPrice = ShopManager.ProvisionPackPrice;
            v.provisionUnitPrice = packPrice;
            v.provisionPacksLeft = packs;
            v.ClampProvisionQty();
            bool canAddCons = ShopManager.CanAddConsumable(run);

            List<SellEntry> sellAll = null;
            int sellFirst = 0, sellCnt = 0, sellPages = 1;
            var cardShelf = gm.TerminalShop;

            if (_shopTab == Game2DShopView.TabShelf)
            {
                if (inv != null && sm != null)
                {
                    // 上段: 秘宝 6 枠 (i=0..5 -> col 0..5, row 0) / 下段: 消耗品 3 + 賽 1 + 素材 1 (i=6..10 -> col 0..4, row 1)
                    int slotMax = Mathf.Min(inv.slots.Count, 11);
                    for (int i = 0; i < slotMax; i++)
                    {
                        var s = inv.slots[i];
                        int price = sm.EffectiveSlotPrice(i, run, out bool tallyApplied, out int tradeIn);
                        bool sold = s.kind != ShopSlotKind.WeaponMaterial && s.sold;
                        bool canBuy = sm.CanBuySlot(i, run, out _);
                        var itemData = SlotItemData(s);
                        var rarity = itemData?.rarity;
                        string axis = s.kind == ShopSlotKind.Passive && !string.IsNullOrEmpty(itemData?.axis) ? itemData.axis : null;
                        string desc = s.kind == ShopSlotKind.Dice ? ItemCards.Die(s.itemId).description : (SlotDesc(s) ?? "");
                        string simpleBase = null;
                        if (itemData != null && !string.IsNullOrEmpty(itemData.simpleDescription))
                        {
                            simpleBase = s.kind == ShopSlotKind.Dice
                                ? (ItemCards.Die(s.itemId).simpleDescription ?? itemData.simpleDescription)
                                : itemData.ResolveDescription(true);
                        }
                        string suffix = "";
                        if (tallyApplied && price < s.price) suffix += "\n※ 〈合札〉適用中 (" + s.price + "G → " + price + "G)";
                        if (tradeIn > 0 && s.kind == ShopSlotKind.Weapon)
                            suffix += "\n※ 武器は 1 本だけ。 装備中の「" + WeaponLabel(run.equippedWeaponId) + "」を " + tradeIn + "G で下取りし差額で乗り換え";
                        if (s.kind == ShopSlotKind.Dice && !sold)
                            suffix += tradeIn > 0
                                ? "\n※ 今の賽「" + EquippedDie.Label(EquippedDie.IdOf(run)) + "」を下取り (" + tradeIn + "G) して入れ替え（元に戻せない）"
                                : "\n※ 今の賽「" + EquippedDie.Label(EquippedDie.IdOf(run)) + "」と入れ替わる（元に戻せない）";
                        if (!sold && !canBuy && s.kind == ShopSlotKind.Consumable && !canAddCons)
                            suffix += "\n※ 消耗品の所持上限に達しているため買えない";
                        desc += suffix;
                        string simpleDesc = simpleBase != null ? simpleBase + suffix : null;

                        string tagPriceLbl = sold ? "売切"
                            : s.kind == ShopSlotKind.Dice ? (tradeIn > 0 ? "入替" + price + "G" : price + "G")
                            : (tradeIn > 0 ? "差" + price + "G" : price + "G");
                        string detailPriceLbl = sold ? "売切"
                            : s.kind == ShopSlotKind.Dice ? (tradeIn > 0 ? "入替 " + price + "G" : price + "G")
                            : (tradeIn > 0 ? "差額 " + price + "G" : price + "G");
                        v.shelfItems.Add(new Game2DShopView.ShelfEntry
                        {
                            col = i < 6 ? i : i - 6,
                            row = i < 6 ? 0 : 1,
                            actionId = i,
                            name = SlotName(s),
                            axis = axis,
                            kindLabel = SlotKindBadge(s, rarity, axis),
                            groupLabel = SlotGroup(s.kind),
                            priceText = tagPriceLbl,
                            detailPriceText = detailPriceLbl,
                            desc = desc,
                            simpleDesc = simpleDesc,
                            iconId = SlotIcon(s),
                            rarity = rarity,
                            soldOut = sold,
                            disabled = sold || !canBuy,
                        });
                    }
                }

                // 補給: 下段右端 (col 5, row 1) に物資の包を配置 (A-12: 囮罠廃止に伴い移動)
                bool packSold = packs <= 0;
                bool packDis = packSold || run.coins < packPrice || run.provision >= run.provisionCap;
                v.shelfItems.Add(new Game2DShopView.ShelfEntry
                {
                    col = 5, row = 1, actionId = Game2DShopView.ActionPack,
                    name = "物資の包",
                    kindLabel = "補給",
                    groupLabel = "補給",
                    badgeText = packSold ? null : "残" + packs + "包",
                    priceText = packSold ? "売切" : packPrice + "G",
                    detailPriceText = packSold ? "売切" : packPrice + "G",
                    desc = "物資 +" + ShopManager.ProvisionPackAmount + "。 物資を補える売り物はこれだけ。 残り " + packs + " 包（1 店で " + ShopManager.ProvisionPackStock + " 包まで）。"
                         + (run.provision >= run.provisionCap ? "\n※ 物資は満タンのため買えない" : ""),
                    iconId = ItemIds.IconProvisionPack,
                    soldOut = packSold,
                    disabled = packDis,
                    isSupply = true,
                });

                bool robOk = sm != null && !run.shopRobberyDone && MetaProgression.MetaBuffApplicator.IsShopRobberyUnlocked();
                v.buttons.Add(new Game2DShopView.ActionBtn { label = "店を出る", action = "leave", left = true });
                v.buttons.Add(new Game2DShopView.ActionBtn { label = "売る", action = "open_sell", left = true });
                if (robOk) v.buttons.Add(new Game2DShopView.ActionBtn { label = _robArmed ? "交渉実行" : "\"値段交渉\"", action = "rob", left = true, danger = _robArmed });
                if (inv != null && sm != null)
                {
                    v.buttons.Add(new Game2DShopView.ActionBtn { label = "棚", value = sm.RerollPrice + "G", action = "reroll", rerollMark = true, tip = "振り直す: 売れていない品を並べ替える" });
                    v.buttons.Add(new Game2DShopView.ActionBtn { label = "タグ", value = sm.AxisRerollPrice + "G", action = "axis", rerollMark = true, tip = "タグ指定で振り直す: タグを 1 つ選んで、そのタグの品が出やすいように並べ替える" });
                }
                v.buttons.Add(new Game2DShopView.ActionBtn { label = "買う", action = "buy", primary = true, selValue = true });
            }
            else if (_shopTab == Game2DShopView.TabCards)
            {
                int affordable = ProvisionPayment.Affordable(run);
                for (int i = 0; i < cardShelf.Count; i++)
                {
                    var s = cardShelf[i];
                    var t = CombatSystem.TerminalCards.Get(s.id);
                    v.cardItems.Add(new Game2DShopView.CardEntry
                    {
                        slotIndex = i,
                        kind = t != null ? t.kind : CombatSystem.TerminalKind.Attack,
                        id = s.id,
                        name = CombatSystem.TerminalCards.DisplayNameOf(s.id),
                        kindColor = t != null ? Game2DTerminalLook.KindColor(t.kind) : Game2DKit.Dim,
                        kindLabel = t != null ? Game2DTerminalLook.KindLabel(t.kind) : "",
                        marksText = CompactCardMarks(t),
                        shortEffect = "",
                        priceText = s.sold ? "売切" : s.price + "G",
                        desc = t != null ? TermTipDesc(t, run) : "",
                        rare = t != null && t.rare,
                        soldOut = s.sold,
                        disabled = s.sold || s.price > affordable,
                    });
                }

                int rmPrice = gm.TerminalRemovePrice;
                bool canRemove = gm.CanRemoveTerminal;
                v.buttons.Add(new Game2DShopView.ActionBtn { label = "店を出る", action = "leave", left = true });
                v.buttons.Add(new Game2DShopView.ActionBtn { label = "売る", action = "open_sell", left = true });
                v.buttons.Add(new Game2DShopView.ActionBtn
                {
                    label = canRemove ? "1 枚抜く" : "抜けない",
                    value = canRemove ? rmPrice + "G" : null,
                    action = "remove",
                    disabled = !canRemove,
                    tip = canRemove
                        ? "1 枚抜く: 山札からカードを 1 枚、 この先ずっと抜く。 抜くたびに値段が上がる"
                        : "抜けない: 山札は下限 (" + CombatSystem.TerminalCards.MinDeckSize + " 枚)",
                });
                v.buttons.Add(new Game2DShopView.ActionBtn { label = "買う", action = "buy_card", primary = true, selValue = true });
            }
            else
            {
                sellAll = SellList(run);
                sellPages = SlicePage(sellAll.Count, SellPerPage, ref _sellPage, out sellFirst, out sellCnt);
                v.sellPage = _sellPage;
                v.sellPages = sellPages;
                v.sellTotalCount = sellAll.Count;
                for (int i = 0; i < sellCnt; i++)
                {
                    var e = sellAll[sellFirst + i];
                    string kindLbl = e.src == ShopManager.SellSource.Passive ? "秘宝・売却"
                                   : e.src == ShopManager.SellSource.Consumable ? "消耗品・売却" : "素材・売却";
                    v.sellItems.Add(new Game2DShopView.SellRowEntry
                    {
                        pageLocalIndex = i,
                        name = e.name,
                        baseName = e.baseName,
                        kindLabel = kindLbl,
                        priceText = e.price,
                        desc = e.desc,
                        simpleDesc = e.simpleDesc,
                        iconId = e.icon,
                        rarity = e.rarity,
                    });
                }
                v.buttons.Add(new Game2DShopView.ActionBtn { label = "店を出る", action = "leave", left = true });
                v.buttons.Add(new Game2DShopView.ActionBtn { label = "棚へ戻る", action = "close_sell", left = true });
                if (sellPages > 1) v.buttons.Add(new Game2DShopView.ActionBtn { label = "次の頁 " + (_sellPage + 1) + "/" + sellPages, action = "page" });
                v.buttons.Add(new Game2DShopView.ActionBtn { label = "売る", action = "sell", primary = true, selValue = true });
            }

            v.ClampSelection();
            ApplyShopAdvice(v, run, sellAll, sellFirst, sellCnt);

            bool ExecBuyShelf(int viewIdx, int prevArmed)
            {
                if (viewIdx < 0 || viewIdx >= v.shelfItems.Count) return false;
                var entry = v.shelfItems[viewIdx];
                if (entry.actionId == Game2DShopView.ActionPack)
                {
                    int reqQty = Mathf.Max(1, v.ProvisionQty);
                    int packCoinBefore = run.coins, packProvBefore = run.provision;
                    int packBought = sm != null ? sm.TryBuyProvisionPacks(run, reqQty) : 0;
                    if (packBought > 0)
                    {
                        Game2DSfx.Play("coin_few_1", 0.8f, 0.88f);      // 購入音 (#232)
                        SetShopDialogue(MerchantBuyLine());
                        v.PlayProvisionRefillFx(packProvBefore, run.provision, run.provisionCap, packCoinBefore, packCoinBefore - run.coins, packBought, viewIdx);
                    }
                    else
                    {
                        modal.ShowError(run.provision >= run.provisionCap ? "物資は満タン" : "買えない (所持金が足りない・品切れ)");
                        SetShopDialogue(run.provision >= run.provisionCap ? "「それ以上は持てまい」" : packs <= 0 ? "「それはもう無い」" : "「……金が足りないな」");
                    }
                    v.ResetDoubleClick();
                    return packBought > 0;
                }

                int slotIdx = entry.actionId;
                if (inv != null && slotIdx >= 0 && slotIdx < inv.slots.Count && inv.slots[slotIdx].kind == ShopSlotKind.Weapon && !inv.slots[slotIdx].sold
                    && HoldsOtherWeapon(run, inv.slots[slotIdx].itemId) && prevArmed != slotIdx)
                {
                    _weaponArmed = slotIdx;
                    Game2DSfx.Play("ui_click");
                    SetShopDialogue("「武器は 1 本だけだ。乗り換えるならもう一度『買う』を押せ」\n装備中「" + WeaponLabel(run.equippedWeaponId) + "」を下取りに出す", true);
                    v.ResetDoubleClick();
                    return false;
                }
                _weaponArmed = -1;
                bool validSlot = inv != null && slotIdx >= 0 && slotIdx < inv.slots.Count;
                var slot = validSlot ? inv.slots[slotIdx] : null;
                bool wasSold = slot != null && slot.kind != ShopSlotKind.WeaponMaterial && slot.sold;
                bool consFull = slot != null && slot.kind == ShopSlotKind.Consumable && !ShopManager.CanAddConsumable(run);
                string preBlock = null;
                if (validSlot && sm != null) sm.CanBuySlot(slotIdx, run, out preBlock);
                int coinBefore = run.coins, matBefore = run.weaponMaterials, provBefore = run.provision;
                gm.ShopBuy(slotIdx);
                bool bought = run.coins < coinBefore || run.provision < provBefore || run.weaponMaterials > matBefore || (validSlot && !wasSold && inv.slots[slotIdx].sold);
                if (wasSold) { modal.ShowError("売り切れ"); SetShopDialogue("「それはもう無い」"); }
                else if (!bought && consFull) { modal.ShowError("消耗品の所持上限に達している"); SetShopDialogue("「それ以上は持てまい」"); }
                else if (!bought && validSlot)
                {
                    if (preBlock == "所持済み") { modal.ShowError("すでに所持している"); SetShopDialogue("「それはもう持っているだろう」"); }
                    else { modal.ShowError("買えない (" + (string.IsNullOrEmpty(preBlock) ? "所持金が足りない・売り切れ" : preBlock) + ")"); SetShopDialogue("「……金が足りないな」"); }
                }
                else if (bought)
                {
                    Game2DSfx.Play("coin_few_1", 0.8f, 0.88f);      // 購入音 (#232)
                    SetShopDialogue(MerchantBuyLine());
                    v.PlayBuyFx(viewIdx, coinBefore, coinBefore - run.coins);
                }
                v.ResetDoubleClick();
                return bought;
            }

            bool ExecBuyCard(int idx)
            {
                if (idx < 0 || idx >= cardShelf.Count) return false;
                int before = run.coins;
                string boughtId = cardShelf[idx].id;
                bool ok = gm.ShopBuyTerminal(idx);
                if (ok)
                {
                    Game2DSfx.Play("coin_few_1", 0.8f, 0.88f);      // 購入音 (#232)
                    SetShopDialogue(MerchantBuyLine());
                    v.PlayBuyFx(idx, before, before - run.coins, flyToDeck: true, deckBefore: deckN, cardId: boughtId);
                }
                else
                {
                    modal.ShowError("買えない (所持金が足りない・売り切れ)");
                    SetShopDialogue(cardShelf[idx].sold ? "「それはもう無い」" : "「……金が足りないな」");
                }
                v.ResetDoubleClick();
                return ok;
            }

            v.onTab = nextTab =>
            {
                SwitchShopTab(gm, nextTab);
                Refresh();
            };

            v.onDoubleClick = idx =>
            {
                if (_shopTab == Game2DShopView.TabShelf)
                {
                    if (idx < 0 || idx >= v.shelfItems.Count) return;
                    var entry = v.shelfItems[idx];
                    if (entry.disabled || entry.soldOut) return;
                    string buyName;
                    int buyPrice;
                    bool isDiceOverwrite = false, isWeaponOverwrite = false;
                    if (entry.actionId == Game2DShopView.ActionPack)
                    {
                        int reqQty = Mathf.Max(1, v.ProvisionQty);
                        buyName = reqQty > 1 ? ("物資の包 ×" + reqQty) : "物資の包";
                        buyPrice = packPrice * reqQty;
                    }
                    else if (inv != null && sm != null && entry.actionId >= 0 && entry.actionId < inv.slots.Count)
                    {
                        if (!sm.CanBuySlot(entry.actionId, run, out _)) return;
                        var s = inv.slots[entry.actionId];
                        buyName = SlotName(s);
                        buyPrice = sm.EffectiveSlotPrice(entry.actionId, run);
                        isDiceOverwrite = s.kind == ShopSlotKind.Dice;
                        isWeaponOverwrite = s.kind == ShopSlotKind.Weapon && HoldsOtherWeapon(run, s.itemId);
                    }
                    else return;

                    bool irreversible = isDiceOverwrite || isWeaponOverwrite;
                    int armed = _weaponArmed;
                    if (!irreversible && run.shopDoubleClickSkipConfirm)
                    {
                        ExecBuyShelf(idx, armed);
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
                            _ => { ExecBuyShelf(idx, entry.actionId); Refresh(); },
                            () => v.ResetDoubleClick());
                        return;
                    }
                    modal.OpenConfirm(
                        "購入確認",
                        "「" + buyName + "」を " + buyPrice + "G で買いますか？",
                        "このラン中は確認しない",
                        "買う", buyPrice + "G", "やめる",
                        skip => { bool ok = ExecBuyShelf(idx, armed); if (skip && ok) run.shopDoubleClickSkipConfirm = true; Refresh(); },
                        () => v.ResetDoubleClick());
                }
                else if (_shopTab == Game2DShopView.TabCards)
                {
                    if (idx < 0 || idx >= cardShelf.Count) return;
                    var slot = cardShelf[idx];
                    if (slot.sold || slot.price > ProvisionPayment.Affordable(run)) return;
                    if (run.shopDoubleClickSkipConfirm)
                    {
                        ExecBuyCard(idx);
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
                        skip => { bool ok = ExecBuyCard(idx); if (skip && ok) run.shopDoubleClickSkipConfirm = true; Refresh(); },
                        () => v.ResetDoubleClick());
                }
            };

            v.onAction = (a, sel) =>
            {
                if (a != "rob") _robArmed = false;
                int armed = _weaponArmed;
                if (a != "buy") _weaponArmed = -1;
                switch (a)
                {
                    case "buy":
                        ExecBuyShelf(sel, armed);
                        break;
                    case "buy_card":
                        ExecBuyCard(sel);
                        break;
                    case "reroll":
                        if (gm.ShopReroll()) { Game2DSfx.DiceRoll(3, 0.24f, 0.65f); SetShopDialogue("「棚を入れ替えた。よく見ろ」"); }
                        else { modal.ShowError("振り直せない (所持金が足りない)"); SetShopDialogue("「……金が足りないな」"); }
                        break;
                    case "axis":
                        _shopAxis = true;
                        break;
                    case "open_sell":
                        _shopReturnTab = _shopTab == Game2DShopView.TabCards ? Game2DShopView.TabCards : Game2DShopView.TabShelf;
                        SwitchShopTab(gm, Game2DShopView.TabSell);
                        break;
                    case "close_sell":
                        SwitchShopTab(gm, _shopReturnTab);
                        break;
                    case "rob":
                        if (!_robArmed)
                        {
                            _robArmed = true;
                            SetShopDialogue("「……本気か？ ただでは済まんぞ」\n\"値段交渉\": 商人と戦う。勝てば棚の品を奪う（以降の店 ×" + ShopManager.RobberySurcharge.ToString("0.#") + "・再押下で実行）", true);
                        }
                        else
                        {
                            _robArmed = false;
                            Game2DSfx.Play("battle_start");      // 強盗発覚・戦闘突入音 (#237)
                            gm.ShopRobbery();
                        }
                        break;
                    case "deck":
                        _termPick = TermPick.View;
                        _termDeckCanvas.ResetView();
                        break;
                    case "remove":
                    {
                        int rmPrice = gm.TerminalRemovePrice;
                        bool canRemove = gm.CanRemoveTerminal;
                        if (canRemove && rmPrice <= run.coins) { _termPick = TermPick.Shop; _termDeckCanvas.ResetView(); }
                        else { modal.ShowError(canRemove ? "所持金が足りない" : "これ以上は抜けない"); SetShopDialogue(canRemove ? "「……金が足りないな」" : "「それはもう無い」"); }
                        break;
                    }
                    case "sell":
                    {
                        if (sellAll == null || sel < 0 || sel >= sellCnt) break;
                        var e = sellAll[sellFirst + sel];
                        int before = run.coins;
                        int held = HeldSellableTotal(run);
                        if (!gm.ShopSellMode) gm.ToggleShopSellMode();
                        for (int k = 0; k < 3 && gm.ShopSellSource != e.src; k++) gm.CycleSellSource();
                        if (gm.ShopSellSource != e.src) { modal.ShowError("売れない"); break; }
                        gm.ShopSell(e.index);
                        if (HeldSellableTotal(run) < held)
                        {
                            int gain = run.coins - before;
                            SetShopDialogue("「確かに受け取った」（" + e.baseName + " を売却 +" + gain + "G）");
                            v.PlaySellFx(sel, before, gain);
                        }
                        else modal.ShowError("売れない");
                        break;
                    }
                    case "page":
                        _sellPage = (_sellPage + 1) % Mathf.Max(1, sellPages);
                        v.sel = 0;
                        break;
                    case "leave":
                        _robArmed = false;
                        _weaponArmed = -1;
                        _shopAxis = false;
                        if (gm.ShopSellMode) gm.ToggleShopSellMode();
                        gm.ExitShop();
                        break;
                }
                Refresh();
            };

            return AttachBag(new ScreenDef
            {
                id = "phase",
                jp = true,
                title = "ショップ",
                w = Game2DLayout.Width,
                h = Game2DLayout.Height,
                plate = true,
                bare = true,
                canvas = v,
            }, gm, 30);
        }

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
        private readonly TerminalDeckView _termDeckCanvas = new TerminalDeckView();

        private static (string label, Color32 col)[] BuildTerminalCardTags(CombatSystem.TerminalDef t)
        {
            if (t == null) return null;
            var list = new List<(string, Color32)>(4);
            Color32 kindCol = t.kind == CombatSystem.TerminalKind.Attack
                ? new Color32(228, 108, 92, 255)
                : t.kind == CombatSystem.TerminalKind.Block
                    ? new Color32(118, 176, 232, 255)
                    : new Color32(122, 206, 136, 255);
            list.Add((Game2DTerminalLook.KindLabel(t.kind), kindCol));
            if (!string.IsNullOrEmpty(t.condLabel))
                list.Add((t.condLabel, new Color32(236, 198, 110, 255)));
            if (t.chargeCost > 0)
                list.Add(("充電" + t.chargeCost, new Color32(108, 172, 240, 255)));
            if (t.capacity > 1 && (string.IsNullOrEmpty(t.condLabel) || t.condLabel.IndexOf(t.capacity.ToString(), System.StringComparison.Ordinal) < 0))
                list.Add((t.capacity + "個", new Color32(236, 198, 110, 255)));
            if (t.disposable)
                list.Add(("使い捨て", new Color32(196, 168, 134, 255)));
            if (t.permanent)
                list.Add(("常設", new Color32(162, 208, 232, 255)));
            return list.ToArray();
        }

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
                    axisFoot = axis + "の秘宝 " + axCnt + (string.IsNullOrEmpty(word) ? "" : "（" + word + "）");
                }
                d.Items.Add(new ModalItem
                {
                    name = CombatSystem.TerminalCards.DisplayNameOf(id), tone = t != null ? Game2DTerminalLook.KindColor(t.kind) : (Color32?)null,
                    axis = axis,
                    value = t != null ? Game2DTerminalLook.Marks(t, run, withKind: true, withAxis: !asCards) : null,
                    desc = t != null ? t.description : null,
                    sub = axisFoot,
                    artWide = Game2DBattleLcd.CardArt(id),
                    cardKind = t != null ? t.kind : (CombatSystem.TerminalKind?)null,
                    cardRare = t != null && t.rare,
                    cardTags = asCards ? BuildTerminalCardTags(t) : null,
                });
            }
            d.buttons.Add(B("山札に加える", "pick", true));
            d.buttons.Add(B("受け取らない", "skip"));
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
                    case "pick": gm.ResolveTerminalReward(Mathf.Clamp(sel, 0, offer.Count - 1)); CompleteRewardSub(); break;
                    case "skip": gm.ResolveTerminalReward(-1); CompleteRewardSub(); break;
                    case "deck": _termDeckView = true; _termDeckCanvas.ResetView(); break;
                }
                Refresh();
            };
            return AttachBag(d, gm, 9);
        }

        /// <summary>今の山札の中身 (名前ごとの枚数)。 並びは定義の順 (基本 → コモン → レア → 軸 → 使い捨て)。</summary>
        /// <summary>山札の一覧を何のために開いているか。 View = 見るだけ (店の端子の頁から) / Shop = 店で抜く端子を選ぶ / Rest = 休憩で抜く端子を選ぶ /
        /// RestUpgrade = 休憩で強化する端子を選ぶ (強化できる端子だけを並べ、 説明は強化後の文) / EventRemove = イベントの「山札から端子を抜く」で抜く端子を選ぶ (地図で)。
        /// None は報酬の窓の「山札を見る」(_termDeckView) の時。</summary>
        private enum TermPick { None, View, Shop, Rest, RestUpgrade, EventRemove }
        private TermPick _termPick;

        private ScreenDef TerminalDeckList(GameManager gm)
        {
            var run = gm.Run;
            bool evRemove = _termPick == TermPick.EventRemove;
            bool upPick = _termPick == TermPick.RestUpgrade;
            bool isShopRemove = _termPick == TermPick.Shop;

            TerminalDeckView.Mode mode = upPick ? TerminalDeckView.Mode.RestUpgrade
                : isShopRemove ? TerminalDeckView.Mode.ShopRemove
                : evRemove ? TerminalDeckView.Mode.EventRemove
                : _termPick == TermPick.Rest ? TerminalDeckView.Mode.RestRemove
                : TerminalDeckView.Mode.View;

            int cost = upPick ? GameManager.TerminalUpgradeCost(run)
                     : isShopRemove ? gm.TerminalRemovePrice
                     : 0;
            string bg = (isShopRemove || _termPick == TermPick.View) ? "shop_bg_counter"
                      : (_termPick == TermPick.Rest || upPick) ? "rest_bg"
                      : null;

            _termDeckCanvas.Configure(run, mode, cost, bg);
            _termDeckCanvas.onBack = () =>
            {
                if (evRemove) gm.ResolveEventTerminalRemoval(-1);
                _termDeckView = false;
                _termPick = TermPick.None;
                Refresh();
            };
            _termDeckCanvas.onRemove = (at, _) =>
            {
                bool ok = isShopRemove ? gm.ShopRemoveTerminal(at)
                        : evRemove ? gm.ResolveEventTerminalRemoval(at)
                        : gm.RestRemoveTerminal(at);
                if (ok)
                {
                    Game2DSfx.Play("gui_out", 0.8f, 0.9f);      // 山札からカード抜き (#221)
                    _termPick = TermPick.None;
                    if (isShopRemove) SetShopDialogue("「……1 枚、引き取った」");
                    Refresh();
                }
                else
                {
                    modal.ShowError("抜けない (所持金が足りない・山札が手札の枚数を下回る・最後の攻撃のカード)");
                }
            };
            _termDeckCanvas.onUpgrade = (at, _) =>
            {
                if (gm.RestUpgradeTerminal(at))
                {
                    Game2DSfx.Play("ui_confirm", 0.9f, 1.05f);
                    _termPick = TermPick.None;
                    Refresh();
                }
                else
                {
                    modal.ShowError("強化できない (素材が足りない・強化できないカード)");
                }
            };

            return new ScreenDef
            {
                id = "terminal_deck",
                jp = true,
                bare = true,
                w = TerminalDeckView.W,
                h = TerminalDeckView.H,
                canvas = _termDeckCanvas,
                onAction = (_, __) => { },      // Esc は TerminalDeckView 自身が受ける
            };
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
            d.onAction = (a, _) => { Loadout.ResolvePendingWeapon(run, a == "swap"); CompleteRewardSub(); Refresh(); };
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
                p.SubPane(r.x, r.y, r.width, r.height, isNew ? Game2DKit.Off : Game2DKit.OffBody, isNew ? Game2DKit.K5bGoldHi : Game2DKit.K5bGoldMid);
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
                    p.SubPane(ix, iy, 18, 18, Game2DKit.Off, Game2DKit.K5bGoldDim);
                    var ic = Game2DKit.ItemIcon(id); if (ic != null) p.Sprite(ic, ix + 1, iy + 1, 16, 16);
                }
                string name = WeaponLabel(id) + (plus > 0 ? "+" : "");
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(name, iw - 23), ix + 22, iy + (18 - Game2DJpFont.Cell) / 2, isNew ? Game2DKit.Ivory : Game2DKit.Ink);
                y += 20;
                p.Rect(x0, y, iw, 1, Game2DKit.K5bGoldDim); y += 3;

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
                p.Rect(x0, y, iw, 1, Game2DKit.K5bGoldDim); y += 3;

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
                    p.ScrollBar(sx + 1, trackY, 4, trackH, scroll, maxLines, lines.Count, false);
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
                case ShopSlotKind.WeaponMaterial: return "武器やカードを強化する素材（休憩などで使う）。在庫に限りは無い。";
                case ShopSlotKind.Dice: return ItemCards.Die(s.itemId).description + "\n買うと、 今の賽 (" + EquippedDie.Label(EquippedDie.IdOf(GameManager.Instance?.Run)) + ") と入れ替わる。";
            }
            return SlotItemData(s)?.description;
        }

        // ── イベント (v3: 下部 30% 全幅縦スクロール本文帯 + 右上の選択肢列) ──
        private int _evEpoch; private string _evKey; private List<string> _evLines; private bool _evResolved; private bool _evBuilt;
        private readonly EventScreenView _evView = new EventScreenView(); private string _evSelFor; private EventDefinition _evSeen; private bool _evSeenResolved;

        private ScreenDef Event(GameManager gm)
        {
            var ev = EventEncounter.Instance != null ? EventEncounter.Instance.Current : null;
            var run = gm.Run;
            bool resolved = gm.EventChoiceResolved;
            string text = resolved ? (string.IsNullOrEmpty(_eventResult) ? "……" : _eventResult) : ev?.flavor;
            var allLines = new List<string>();
            int logLineCount = 0;
            if (resolved && _eventHasLog && !string.IsNullOrEmpty(_eventLogText))
            {
                var ll = EventPaging.BuildScrollLines(_eventLogText, Game2DJpFont.Advance);
                logLineCount = ll.Count;
                allLines.AddRange(ll);
                if (!string.IsNullOrEmpty(_eventPostText))
                    allLines.AddRange(EventPaging.BuildScrollLines(_eventPostText, Game2DJpFont.Advance));
            }
            else
            {
                allLines.AddRange(EventPaging.BuildScrollLines(text, Game2DJpFont.Advance));
            }
            string key = (resolved ? "r:" : "i:") + Game2DJpFont.LineH + ":" + Game2DJpFont.CharGap + ":" + _evEpoch + ":" + (ev != null ? ev.name : "") + ":" + text;
            bool fresh = key != _evKey;
            if (fresh)
            {
                _evKey = key; _evView.scrollLine = 0;
                if (!resolved) { _evView.dieOverlay.Clear(); _evView.rollingLines = null; _evView.rollingBar = null; }
            }
            _evLines = allLines; _evResolved = resolved; _evBuilt = true;

            var v = _evView;
            v.voidPalette = false;
            v.backdropOffset = default;
            v.choiceColWidth = 0;
            v.backdrop = EventScreenView.BackdropName(ev);
            v.title = ev != null ? ev.name : "イベント";
            v.bar = EventBar(gm); v.barRightPips = null; v.pageMark = null; v.lines = allLines;
            v.lineColors = resolved && logLineCount > 0 ? BuildEventResultLineColors(allLines, logLineCount) : null;
            v.buttons.Clear(); v.choices = null;
            bool canScroll = allLines.Count > EventPaging.LinesPerPage(Game2DJpFont.LineH);
            if (resolved || ev == null || ev.choices.Count == 0)
            {
                v.buttons.Add(new EventScreenView.Btn { label = "続ける", action = "next", primary = true });
                v.hint = canScroll ? "Enter 続ける / ホイールで本文送り" : "Enter 続ける";
            }
            else
            {
                // 導入直後から全選択肢を右上列へ表示する (頁送り不要)
                v.choices = new List<EventScreenView.Choice>();
                int first = -1;
                for (int i = 0; i < ev.choices.Count; i++)
                {
                    var c = ev.choices[i];
                    bool ok = EventEncounter.IsChoiceSelectable(ev, i, run);
                    if (ok && first < 0) first = i;
                    int stormDmg = EventEncounter.StormWaitDamageNow(c.TurnCost);
                    bool stormLethal = stormDmg > 0 && run != null && c.EstimateWorstHpAfter(run.playerHP, run.playerMaxHP) <= stormDmg;
                    var dr = FindDieRollEffect(c.effects);
                    EventDieCheckSpec? dieSpec = null;
                    if (dr != null)
                    {
                        string dieId = EquippedDie.IdOf(run);
                        var faces = EquippedDie.FacesOf(dieId);
                        dieSpec = new EventDieCheckSpec
                        {
                            kind = MapDieCheckKind(dr.dieRollKind),
                            target = dr.amount,
                            dieId = dieId,
                            dieLabel = EquippedDie.Label(dieId),
                            faces = faces,
                            chance = EventEffectRoles.DieRollChance(faces, dr.dieRollKind, dr.amount),
                        };
                    }
                    v.choices.Add(new EventScreenView.Choice
                    {
                        name = c.text, chips = c.CostChips(stormDmg, stormLethal), disabled = !ok,
                        warnTurns = EventEncounter.WouldBeCaught(c.TurnCost) || stormDmg > 0,
                        dangerNote = stormLethal,
                        note = EventEncounter.DescribeNote(ev, i, run),
                        dieCheck = dieSpec,
                    });
                }
                int evAdv = Ask(GameHooks.AdviceEvent);
                if (evAdv >= 0 && evAdv < v.choices.Count) v.choices[evAdv].name = "[ULTRA] " + v.choices[evAdv].name;
                if (_evSelFor != key) { _evSelFor = key; v.ResetSelection(Mathf.Max(0, first)); }
                v.buttons.Add(new EventScreenView.Btn { label = "選ぶ", action = "pick", primary = true });
                string numHint = ev.choices.Count > 1 ? "1〜" + Mathf.Min(9, ev.choices.Count) : "1";
                v.hint = canScroll ? numHint + " 選択 / Enter 決定 / ホイールで本文送り" : numHint + " 選択 / Enter 決定";
            }
            if (fresh && v.choices == null) v.ResetSelection(0);
            v.onBag = () => OpenBag(gm);
            v.onStatus = () => OpenStatus(gm);
            v.onAction = (a, sel) =>
            {
                switch (a)
                {
                    case "next": gm.ConfirmEventEncounter(); break;
                    case "pick": if (ev != null && sel >= 0 && sel < ev.choices.Count) gm.ResolveEventChoice(sel); break;
                }
                Refresh();
            };
            return null;      // 窓は使わない (Update が _evBuilt を見て液晶の板に出す)
        }

        /// <summary>イベント結果全行の行色一覧 (先頭 logLineCount 行は得失で色分けし、 以降の結末本文は既定の本文色)。</summary>
        private static List<Color32> BuildEventResultLineColors(List<string> allLines, int logLineCount)
        {
            if (allLines == null || allLines.Count == 0) return null;
            var cols = new List<Color32>(allLines.Count);
            var curCol = EventScreenView.NarrativeColor;
            for (int i = 0; i < allLines.Count; i++)
            {
                if (i < logLineCount)
                {
                    string ln = allLines[i];
                    if (!string.IsNullOrEmpty(ln) && ln.StartsWith("・"))
                        curCol = EventScreenView.ResultColorForKind(EventScreenView.ClassifyResultLog(ln));
                    cols.Add(curCol);
                }
                else
                {
                    cols.Add(EventScreenView.NarrativeColor);
                }
            }
            return cols;
        }

        /// <summary>イベントの画面の上の帯の値: アイコン付き HP・物資・ゴールド・素材・ターン・捕捉中。</summary>
        private static List<EventLayout.BarItem> EventBar(GameManager gm)
        {
            var run = gm.Run; var list = new List<EventLayout.BarItem>();
            if (run == null) return list;
            list.Add(new EventLayout.BarItem { icon = "heart", value = run.playerHP + "/" + run.playerMaxHP });
            list.Add(new EventLayout.BarItem { label = "物資", value = run.provision.ToString() });
            list.Add(new EventLayout.BarItem { icon = "coin", value = run.coins + "G" });
            list.Add(new EventLayout.BarItem { label = "素材", value = run.weaponMaterials.ToString() });
            var sim = gm.FreeMap;
            if (sim != null)
            {
                int pending = EventEncounter.Instance != null ? EventEncounter.Instance.PendingTurns : 0;
                list.Add(new EventLayout.BarItem { icon = "hourglass", label = "ターン", value = (sim.Turn + pending).ToString() });
            }
            var eta = EventEncounter.CatchEtaNow();
            if (eta.Valid) list.Add(new EventLayout.BarItem { label = "捕捉中", value = "あと" + eta.turns, warn = true });
            else if (sim != null && sim.FoeAlive && sim.FoeMode == MapSystem.FreeMove.FoeMode.Chase) list.Add(new EventLayout.BarItem { value = "捕捉中", warn = true });
            return list;
        }

        /// <summary>イベントの画面のキー (v3 縦スクロール対応):
        /// PageUp/PageDown (±画面行数)・←/→ (±1 行) で本文スクロール。 結果表示中 (選択肢なし) は ↑/↓ でもスクロール、 Enter/Space で続ける。
        /// 選択肢表示中は ↑/↓・1〜9 で選択移動、 Enter/Space で確定。</summary>
        private void EventKeys(GameManager gm)
        {
            if (_evLines == null || Game2DTutorial.Blocking) return;
            var v = _evView;
            int vis = EventPaging.LinesPerPage(Game2DJpFont.LineH);
            bool space = Input.GetKeyDown(KeyCode.Space);
            if (space) GameManager.ScreenUsedSpaceFrame = Time.frameCount;     // 同じ Space が地図 (待つ) へ流れないように
            bool confirm = space || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
            if (v.dieOverlay.IsRolling)
            {
                if (confirm || Input.GetKeyDown(KeyCode.Escape))
                {
                    if (v.dieOverlay.SkipToVerdict()) Game2DEventScreen.MarkDirty();
                }
                return;
            }
            if (Input.GetKeyDown(KeyCode.I)) { Game2DSfx.Play("ui_click"); OpenBag(gm); return; }
            if (Input.GetKeyDown(KeyCode.C)) { Game2DSfx.Play("ui_click"); OpenStatus(gm); return; }
            bool pu = Input.GetKeyDown(KeyCode.PageUp), pd = Input.GetKeyDown(KeyCode.PageDown);
            bool lf = Input.GetKeyDown(KeyCode.LeftArrow), rt = Input.GetKeyDown(KeyCode.RightArrow);
            bool up = Input.GetKeyDown(KeyCode.UpArrow), dn = Input.GetKeyDown(KeyCode.DownArrow);

            if (pu || pd) { if (v.ScrollBy(pu ? -vis : vis)) { Game2DSfx.Play("ui_click"); Game2DEventScreen.MarkDirty(); } return; }
            if (lf || rt) { if (v.ScrollBy(lf ? -1 : 1)) { Game2DSfx.Play("ui_click"); Game2DEventScreen.MarkDirty(); } return; }

            if (_evResolved || v.choices == null || v.choices.Count == 0)
            {
                if (up || dn) { if (v.ScrollBy(up ? -1 : 1)) { Game2DSfx.Play("ui_click"); Game2DEventScreen.MarkDirty(); } return; }
                if (confirm) { Game2DSfx.Play("ui_confirm"); gm.ConfirmEventEncounter(); Refresh(); }
                return;
            }

            var ev = EventEncounter.Instance != null ? EventEncounter.Instance.Current : null;
            if (ev == null) return;
            if (up || dn)
            {
                int next = Mathf.Clamp(v.sel + (up ? -1 : 1), 0, v.choices.Count - 1);
                if (next != v.sel) { v.sel = next; Game2DSfx.Play("ui_hover", 0.7f); Game2DEventScreen.MarkDirty(); }
                return;
            }
            for (int i = 0; i < Mathf.Min(v.choices.Count, 9); i++)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1 + i) || Input.GetKeyDown(KeyCode.Keypad1 + i))
                {
                    if (v.sel != i) { v.sel = i; Game2DSfx.Play("ui_click"); Game2DEventScreen.MarkDirty(); }
                    return;
                }
            }
            if (confirm && v.sel >= 0 && v.sel < v.choices.Count)
            {
                if (v.choices[v.sel].disabled) { Game2DSfx.Error(); return; }
                Game2DSfx.Play("ui_confirm"); gm.ResolveEventChoice(v.sel); Refresh();
            }
        }

        // ── 裂け目の前 (エンディング分岐・issue #66: 黒銀イベントフォーマット + END4 星十字背景) ──

        /// <summary>「裂け目の前」(RiftChoice) 用の <see cref="EventScreenView"/> 内容を詰める（単体テスト・実描画検証共用）。</summary>
        public static void PopulateRiftChoiceView(EventScreenView v, System.Action<bool> onChoose)
        {
            if (v == null) return;
            v.voidPalette = true;
            v.backdrop = "EndingArt/cross";
            v.backdropOffset = default;
            v.choiceColWidth = 144;
            v.title = "裂け目の前";
            v.bar = null;
            v.barRightPips = null;
            v.pageMark = null;
            v.lineColors = null;
            v.rollingLines = null;
            v.rollingBar = null;
            v.dieOverlay.Clear();
            v.scrollLine = 0;
            v.lines = EventPaging.BuildScrollLines(
                "ヴェスカは倒れた。 裂け目の前に立っている。\n\nこの選択は取り消せない。",
                Game2DJpFont.Advance);
            v.choices = new List<EventScreenView.Choice>
            {
                new EventScreenView.Choice { name = "裂け目を閉じる", note = "結末を決める" },
                new EventScreenView.Choice { name = "裂け目を閉じない", note = "結末を決める" },
            };
            v.buttons.Clear();
            v.buttons.Add(new EventScreenView.Btn { label = "決める", action = "pick", primary = true });
            v.hint = "1〜2 選択 / Enter 決定";
            v.onBag = null;
            v.onStatus = null;
            v.onAction = (a, sel) => { if (a == "pick") onChoose?.Invoke(sel == 1); };
        }

        private ScreenDef RiftChoice(GameManager gm)
        {
            _evBuilt = true;
            PopulateRiftChoiceView(_evView, leaveOpen => { gm.ChooseRiftFate(leaveOpen); Refresh(); });
            if (_evSelFor != "rift") { _evSelFor = "rift"; _evView.ResetSelection(0); }
            return null;
        }

        private void RiftKeys(GameManager gm)
        {
            if (Game2DTutorial.Blocking || _evView.choices == null || _evView.choices.Count == 0) return;
            bool up = Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W);
            bool dn = Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S);
            if (up || dn)
            {
                int next = Mathf.Clamp(_evView.sel + (up ? -1 : 1), 0, _evView.choices.Count - 1);
                if (next != _evView.sel) { _evView.sel = next; Game2DSfx.Play("ui_hover", 0.7f); Game2DEventScreen.MarkDirty(); }
                return;
            }
            if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1))
            {
                if (_evView.sel != 0) { _evView.sel = 0; Game2DSfx.Play("ui_click"); Game2DEventScreen.MarkDirty(); }
                return;
            }
            if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2))
            {
                if (_evView.sel != 1) { _evView.sel = 1; Game2DSfx.Play("ui_click"); Game2DEventScreen.MarkDirty(); }
                return;
            }
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space))
            {
                GameManager.ScreenUsedSpaceFrame = Time.frameCount;
                Game2DSfx.Play("ui_confirm");
                gm.ChooseRiftFate(_evView.sel == 1);
                Refresh();
            }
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

        // ── 報酬 (吊り下げ看板ハブ + 各報酬サブ選択画面) ──

        private void CompleteRewardSub()
        {
            if (_rewardSub == RewardSub.None) return;
            int idx = -1;
            if (_rewardBoard != null && _activeRewardRow != null)
            {
                _activeRewardRow.claimed = true;
                for (int i = 0; i < _rewardBoard.Rows.Count; i++)
                    if (ReferenceEquals(_rewardBoard.Rows[i], _activeRewardRow)) { idx = i; break; }
            }
            _rewardSub = RewardSub.None;
            _activeRewardRow = null;
            _termDeckView = false;
            _rewardBoard?.NotifyRowsUpdated(idx);
        }

        private ScreenDef RewardHub(GameManager gm)
        {
            var run = gm.Run;
            if (_rewardSub == RewardSub.Weapon && run != null && run.pendingWeaponIds.Count > 0) return WeaponSwap(gm);
            if (_rewardSub == RewardSub.Terminal && run != null && run.pendingTerminalOffer.Count > 0) return TerminalReward(gm);
            if (_rewardSub == RewardSub.Choice && gm.HasPendingRewardChoice) return RewardChoiceModal(gm);
            if (_rewardSub != RewardSub.None) CompleteRewardSub();
            _termDeckView = false;

            if (_rewardBoard == null) _rewardBoard = new Game2DRewardBoardView();
            if (!_rewardSessionOpen)
            {
                _rewardSessionOpen = true;
                var rows = new List<Game2DRewardBoardView.Row>(4);
                string boon = gm.BattleBoonLine;
                bool toilNothing = gm.LastBattleBoon == EventSystem.TimedEffects.BattleBoon.Toil && GameHooks.ToilMode != EventSystem.TimedEffects.ToilMode.LayerLong;
                if (_lastCoinsGained > 0 || (run != null && run.pendingTerminalOffer.Count == 0 && !gm.HasPendingRewardChoice && run.pendingWeaponIds.Count == 0))
                {
                    rows.Add(new Game2DRewardBoardView.Row
                    {
                        kind = Game2DRewardBoardView.RowKind.Gold,
                        title = _lastCoinsGained > 0 ? "+" + _lastCoinsGained + "G" : "戦利品",
                        sub = toilNothing && boon != null ? boon : "戦利品の硬貨",
                        accent = Game2DKit.Gold,
                    });
                }
                if (run != null && run.pendingTerminalOffer.Count > 0 && !gm.TerminalOfferFromEvent)
                {
                    rows.Add(new Game2DRewardBoardView.Row
                    {
                        kind = Game2DRewardBoardView.RowKind.Card,
                        title = "カードの報酬",
                        sub = run.pendingTerminalOffer.Count + " 択から 1 枚",
                        accent = Game2DKit.Blue,
                    });
                }
                int choices = gm.PendingRewardChoiceCount;
                for (int c = 0; c < choices; c++)
                {
                    int optCnt = gm.CurrentRewardChoice != null && gm.CurrentRewardChoice.Count > 0 ? gm.CurrentRewardChoice.Count : 3;
                    rows.Add(new Game2DRewardBoardView.Row
                    {
                        kind = Game2DRewardBoardView.RowKind.Relic,
                        title = choices > 1 ? "秘宝の報酬 (" + (c + 1) + "/" + choices + ")" : "秘宝の報酬",
                        sub = optCnt + " 択から 1 品",
                        accent = Game2DKit.Amber,
                    });
                }
                if (run != null && run.pendingWeaponIds.Count > 0)
                {
                    string wid = run.pendingWeaponIds[0];
                    var wItem = ItemDatabase.Instance != null ? ItemDatabase.Instance.GetItem(wid) : null;
                    string wName = ItemDatabase.DisplayNameOf(wid) ?? "新武器";
                    rows.Add(new Game2DRewardBoardView.Row
                    {
                        kind = Game2DRewardBoardView.RowKind.Weapon,
                        title = "新武器を比較",
                        sub = wName,
                        iconId = wid,
                        rarity = wItem != null ? wItem.rarity : ItemRarity.SILVER,
                        accent = Game2DKit.K5bSilver,
                    });
                }
                string inst = gm.BattleInstabilityLine();
                string note = !string.IsNullOrEmpty(boon) && !string.IsNullOrEmpty(inst) ? boon + "・" + inst : (!string.IsNullOrEmpty(boon) ? boon : inst);
                string bg = Battle.BattleBackdrops.NameForCurrent(gm.CurrentEnemy?.id);
                _rewardBoard.BeginSession(rows, bg, note, run != null ? run.playerHP : 0, run != null ? run.playerMaxHP : 1, LastStand.IsActive(run));
            }
            else if (run != null)
            {
                _rewardBoard.playerHp = run.playerHP;
                _rewardBoard.playerMaxHp = Mathf.Max(1, run.playerMaxHP);
                _rewardBoard.lastStandActive = LastStand.IsActive(run);
            }

            _rewardBoard.onClickRow = row =>
            {
                if (row == null || row.claimed) return;
                if (row.kind == Game2DRewardBoardView.RowKind.Gold)
                {
                    row.claimed = true;
                    Game2DSfx.DiceCoin(Mathf.Max(1, _lastCoinsGained));
                    int idx = -1;
                    for (int i = 0; i < _rewardBoard.Rows.Count; i++) if (ReferenceEquals(_rewardBoard.Rows[i], row)) { idx = i; break; }
                    _rewardBoard.NotifyRowsUpdated(idx, Game2DKit.Gold);
                    return;
                }
                Game2DSfx.Play("ui_confirm");
                _activeRewardRow = row;
                _rewardSub = row.kind == Game2DRewardBoardView.RowKind.Card ? RewardSub.Terminal
                           : row.kind == Game2DRewardBoardView.RowKind.Relic ? RewardSub.Choice
                           : RewardSub.Weapon;
                Refresh();
            };
            _rewardBoard.onSkipAll = () =>
            {
                if (run != null && run.pendingTerminalOffer.Count > 0 && !gm.TerminalOfferFromEvent) gm.ResolveTerminalReward(-1);
                gm.SkipPendingRewardChoices();
                if (run != null) while (run.pendingWeaponIds.Count > 0) Loadout.ResolvePendingWeapon(run, false);
                foreach (var r in _rewardBoard.Rows) r.claimed = true;
                _rewardBoard.StartRetract();
            };
            _rewardBoard.onFinish = () =>
            {
                _lastCoinsGained = 0;
                _rewardSessionOpen = false;
                _rewardSub = RewardSub.None;
                _activeRewardRow = null;
                gm.ConfirmReward();
                Refresh();
            };

            return new ScreenDef
            {
                id = "phase",
                jp = true,
                title = "戦利品",
                w = Game2DLayout.Width,
                h = Game2DLayout.Height,
                plate = true,
                bare = true,
                canvas = _rewardBoard,
            };
        }

        private ScreenDef RewardChoiceModal(GameManager gm)
        {
            var offer = gm.CurrentRewardChoice;
            bool relicPair = ItemSystem.AxisPool.SkipGoldFor(offer) > 0;
            var d = New(relicPair ? "秘宝を選ぶ" : "報酬", _lastCoinsGained > 0 ? "+" + _lastCoinsGained + "G" : null);
            string pickLine = offer.Count >= 3 ? "3 つから 1 つを受け取る。" : offer.Count == 2 ? "どちらか 1 つを受け取る。" : "受け取るか選ぶ。";
            d.body = relicPair ? pickLine + " 見送ればゴールドになる。" : pickLine;
            foreach (var id in offer) d.Items.Add(OfferRow(id));
            string runSub = RunSubInfo(gm.Run);
            d.w = 460; d.cards = true; d.sub = string.IsNullOrEmpty(runSub) ? null : runSub;
            d.buttons.Add(B("受け取る", "pick", true));
            if (relicPair) { d.buttons.Add(SkipButton(offer)); Advise(d, GameHooks.AdviceOffer, offer, "skip"); }
            int n = offer.Count;
            d.onAction = (act, sel) =>
            {
                if (act == "pick") gm.ResolveRewardChoice(Mathf.Clamp(sel, 0, n - 1));
                else if (act == "skip") gm.ResolveRewardChoice(-1);
                CompleteRewardSub();
                Refresh();
            };
            return AttachBag(d, gm, 9);
        }

        private ScreenDef Reward(GameManager gm) => RewardHub(gm);

        // ── 〈門〉 (Issue #70: 4 段階黒銀 EventScreenView バッファ確定フロー ＋ 10+B4 秘宝奉納ハイブリッド UI) ──

        public enum GateStep { Blood = 0, Relic = 1, Transfer = 2, Confirm = 3 }

        /// <summary>〈門〉の 4 段階バッファ確定状態（①〜③は仮選択の保持のみで消費せず、④「門をくぐる」で一括確定）。</summary>
        public sealed class GateRitualState
        {
            public GateStep Step = GateStep.Blood;
            public bool BloodAccepted;
            public bool BloodDecided;
            public int SelectedRelicIndex = -1;
            public bool RelicDecided;
            public bool TransferAccepted;
            public bool TransferDecided;

            public void Reset()
            {
                Step = GateStep.Blood;
                BloodAccepted = false;
                BloodDecided = false;
                SelectedRelicIndex = -1;
                RelicDecided = false;
                TransferAccepted = false;
                TransferDecided = false;
            }

            public void Sanitize(RunState run, List<int> relicCands)
            {
                bool ls = run != null && run.lastStandActive;
                if (ls)
                {
                    BloodAccepted = false;
                    SelectedRelicIndex = -1;
                    TransferAccepted = false;
                    return;
                }
                int demand = GateBoons.CalcBloodDemand(run != null ? run.playerMaxHP : 0);
                if (run == null || run.playerMaxHP - demand < 1) BloodAccepted = false;
                if (SelectedRelicIndex >= 0)
                {
                    var owned = run?.ownedPassiveItems;
                    if (owned == null || SelectedRelicIndex >= owned.Count || relicCands == null || !relicCands.Contains(SelectedRelicIndex))
                        SelectedRelicIndex = -1;
                }
                if (run == null || run.coins < GateBoons.TransferMinGold) TransferAccepted = false;
            }

            public void ChooseBlood(bool accept) { BloodAccepted = accept; BloodDecided = true; Step = GateStep.Relic; }
            public void ChooseRelic(int ownedIndex) { SelectedRelicIndex = ownedIndex; RelicDecided = true; Step = GateStep.Transfer; }
            public void SkipRelic() { SelectedRelicIndex = -1; RelicDecided = true; Step = GateStep.Transfer; }
            public void ChooseTransfer(bool accept) { TransferAccepted = accept; TransferDecided = true; Step = GateStep.Confirm; }
            public void RestartFromBlood() { Step = GateStep.Blood; }

            public bool StepBack()
            {
                if (Step == GateStep.Confirm) { Step = GateStep.Transfer; return true; }
                if (Step == GateStep.Transfer) { Step = GateStep.Relic; return true; }
                if (Step == GateStep.Relic) { Step = GateStep.Blood; return true; }
                return false;
            }

            public void CommitTo(GameManager gm)
            {
                if (gm == null) return;
                gm.OfferGateBlood(BloodAccepted);
                gm.OfferGateRelicAt(SelectedRelicIndex);
                gm.OfferGateTransfer(TransferAccepted);
                gm.CompleteGateRitual();
            }
        }

        private static readonly Color32 GateCostNoteCol = new Color32(246, 158, 146, 255);
        private static readonly Color32 GateBoonNoteCol = new Color32(138, 214, 146, 255);
        private static readonly Color32 GateInfoNoteCol = new Color32(180, 194, 226, 255);
        private static readonly Color32 GateSkipLineCol = new Color32(162, 168, 196, 255);
        private static readonly Color32 GateBodyLineCol = new Color32(224, 228, 244, 255);
        private static readonly Color32 GatePipCurCol   = new Color32(140, 214, 248, 255);
        private static readonly Color32 GatePipLitCol   = new Color32(236, 240, 255, 255);
        private static readonly Color32 GatePipDimCol   = new Color32(142, 148, 178, 255);

        private static EventScreenView.BarPip GateStepPip(string label, bool isCurrent, bool decided, bool offered)
        {
            if (isCurrent) return new EventScreenView.BarPip { text = "◎" + label, color = GatePipCurCol };
            if (!decided)  return new EventScreenView.BarPip { text = "○" + label, color = GatePipDimCol };
            return offered
                ? new EventScreenView.BarPip { text = "◆" + label, color = GatePipLitCol }
                : new EventScreenView.BarPip { text = "×" + label, color = GatePipDimCol };
        }

        private static void AppendColoredParagraph(List<string> lines, List<Color32> colors, string text, Color32 col)
        {
            var seg = EventPaging.BuildScrollLines(text, Game2DJpFont.Advance);
            for (int i = 0; i < seg.Count; i++)
            {
                lines.Add(seg[i]);
                colors.Add(col);
            }
        }

        /// <summary>〈門〉4 段階黒銀 <see cref="EventScreenView"/> を構築し、既定の初期選択インデックスを返す（単体テスト・実描画検証共用）。</summary>
        public static int PopulateGateStepView(
            EventScreenView v,
            RunState run,
            List<int> relicCands,
            GateRitualState state,
            int adviceBlood,
            int adviceRelic,
            int adviceTransfer,
            System.Action onOpenRelicPicker,
            System.Action onCommit,
            System.Action onStepChanged,
            System.Action onBag = null,
            System.Action onStatus = null)
        {
            if (v == null || run == null || state == null) return 0;
            if (relicCands == null) relicCands = new List<int>();
            state.Sanitize(run, relicCands);

            bool ls = run.lastStandActive;
            int demand = GateBoons.CalcBloodDemand(run.playerMaxHP);
            int atkAdd = GateBoons.CalcBloodAtkBonus(demand);
            bool canBlood = !ls && run.playerMaxHP - demand >= 1;
            bool canRelic = !ls && relicCands.Count > 0;
            bool canGold = !ls && run.coins >= GateBoons.TransferMinGold;
            int sh = GateBoons.CalcTransferShield(run.coins);
            int ch = GateBoons.CalcTransferCharge(run.coins);

            v.voidPalette = true;
            v.backdrop = "bg_floor7";
            v.backdropOffset = default;
            v.pageMark = null;
            v.lineColors = null;
            v.rollingLines = null;
            v.rollingBar = null;
            v.dieOverlay.Clear();
            v.onBag = onBag;
            v.onStatus = onStatus;
            v.buttons.Clear();

            var bar = new List<EventLayout.BarItem>(3)
            {
                new EventLayout.BarItem { icon = "heart", value = run.playerHP + "/" + run.playerMaxHP },
                new EventLayout.BarItem { icon = "coin", value = run.coins + "G" },
            };
            if (ls || state.Step == GateStep.Confirm)
                bar.Add(new EventLayout.BarItem { value = "最終確認" });
            else
                bar.Add(new EventLayout.BarItem { label = "工程", value = ((int)state.Step + 1) + "/3" });
            v.bar = bar;

            if (!ls)
            {
                v.barRightPips = new List<EventScreenView.BarPip>(3)
                {
                    GateStepPip("①血", state.Step == GateStep.Blood, state.BloodDecided, state.BloodAccepted && canBlood),
                    GateStepPip("②秘宝", state.Step == GateStep.Relic, state.RelicDecided, state.SelectedRelicIndex >= 0 && canRelic),
                    GateStepPip("③金貨", state.Step == GateStep.Transfer, state.TransferDecided, state.TransferAccepted && canGold),
                };
            }
            else
            {
                v.barRightPips = null;
            }

            if (ls)
            {
                v.title = "〈門〉 起動の確認";
                v.choiceColWidth = 176;
                v.lines = EventPaging.BuildScrollLines(
                    "地獄の果てに、大きな円盤が壁へ立てかけられている。\nラストスタンド中は門へ代償を捧げられない。\n追い風なしで門をくぐり、決戦へ踏み込む。",
                    Game2DJpFont.Advance);
                v.choices = new List<EventScreenView.Choice>
                {
                    new EventScreenView.Choice { name = "門をくぐる", note = "追い風なしで決戦へ進む" },
                };
                v.buttons.Add(new EventScreenView.Btn { label = "確定", action = "pick", primary = true });
                v.hint = "Enter 確定";
                v.onAction = (a, _) => { if (a == "pick") onCommit?.Invoke(); };
                return 0;
            }

            int initSel = 0;
            switch (state.Step)
            {
                case GateStep.Blood:
                {
                    v.title = "〈門〉 ① 外縁の再構成";
                    v.choiceColWidth = 216;
                    v.lines = EventPaging.BuildScrollLines(
                        "地獄の果てに、大きな円盤が壁へ立てかけられている。\n横の文が、不思議と読める ── 外縁を再構成するには、生物の血が必要らしい。\n捧げずとも門は動く。",
                        Game2DJpFont.Advance);
                    var cOffer = new EventScreenView.Choice
                    {
                        name = "血を捧げる",
                        disabled = !canBlood,
                        chips = new List<EventChoice.CostChip> { new EventChoice.CostChip { text = "最大HP-" + demand, storm = true, lethal = true } },
                        note = canBlood
                            ? "最大HP " + run.playerMaxHP + "→" + Mathf.Max(1, run.playerMaxHP - demand) + " (永久減少)\n決戦中 基礎攻撃 +" + atkAdd
                            : "最大HPが不足しており、これ以上削れない",
                        noteColors = canBlood ? new List<Color32> { GateCostNoteCol, GateBoonNoteCol } : null,
                    };
                    var cSkip = new EventScreenView.Choice
                    {
                        name = "血は捧げず次へ",
                        note = "追い風なしで次へ（ペナルティなし）",
                    };
                    if (adviceBlood != GameHooks.NoAdvice)
                    {
                        if (adviceBlood == 1 && canBlood) cOffer.name = "[ULTRA] " + cOffer.name;
                        else if (adviceBlood == 0) cSkip.name = "[ULTRA] " + cSkip.name;
                    }
                    v.choices = new List<EventScreenView.Choice> { cOffer, cSkip };
                    v.buttons.Add(new EventScreenView.Btn { label = "決める", action = "pick", primary = true });
                    v.hint = "1〜2 選択 / Enter 決定";
                    v.onAction = (a, sel) =>
                    {
                        if (a != "pick") return;
                        if (sel == 0)
                        {
                            if (!canBlood) return;
                            state.ChooseBlood(true);
                        }
                        else
                        {
                            state.ChooseBlood(false);
                        }
                        onStepChanged?.Invoke();
                    };
                    initSel = state.BloodDecided ? (state.BloodAccepted && canBlood ? 0 : 1) : (canBlood ? 0 : 1);
                    break;
                }

                case GateStep.Relic:
                {
                    v.title = "〈門〉 ② 起動";
                    v.choiceColWidth = 216;
                    bool hasPick = canRelic && state.SelectedRelicIndex >= 0;
                    string pickDisp = null, pickMeta = null, pickBoon = null;
                    if (hasPick)
                    {
                        string rid = run.ownedPassiveItems[state.SelectedRelicIndex];
                        var rdata = ItemDatabase.Instance?.GetItem(rid);
                        GateBoons.ResolveItem(rid, out int rk, out int rt);
                        pickDisp = ItemDatabase.DisplayNameOf(rdata, rid);
                        pickMeta = GateBoons.KindLabel(rk) + "・" + GateBoons.TierLabel(rt);
                        pickBoon = GateBoons.DescribeRelicBoon(rk, rt);
                    }
                    string step1Summary = state.BloodAccepted && canBlood
                        ? "① 血を捧げる印を刻んだ。"
                        : "① 血は捧げず、先へ進めることにした。";
                    v.lines = EventPaging.BuildScrollLines(
                        step1Summary + "\n次の文が浮かぶ ── 門を起動するには、核となる秘宝を 1 つ焚く必要があるらしい。\n焚いた秘宝は失われ、そのタグとレア度に応じた決戦中の加護へ変わる。",
                        Game2DJpFont.Advance);
                    var cOffer = new EventScreenView.Choice
                    {
                        name = "秘宝を選んで焚く",
                        disabled = !canRelic,
                        chips = new List<EventChoice.CostChip>
                        {
                            new EventChoice.CostChip { text = hasPick ? "選択中" : (canRelic ? "候補 " + relicCands.Count + "品" : "候補なし") }
                        },
                        note = hasPick
                            ? "選択中: 〈" + pickDisp + "〉(" + pickMeta + ") / 選び直し可\n" + pickBoon
                            : (canRelic
                                ? "旅装袋から秘宝を 1 品選び、加護を確認する\n(確定時に選んだ秘宝は失われる)"
                                : "門へ捧げられる秘宝を持っていない"),
                        noteColors = hasPick
                            ? new List<Color32> { GateInfoNoteCol, GateBoonNoteCol }
                            : (canRelic ? new List<Color32> { GateInfoNoteCol, GateCostNoteCol } : null),
                    };
                    var cSkip = new EventScreenView.Choice
                    {
                        name = "秘宝は捧げず次へ",
                        note = hasPick ? "仮選択を外し、秘宝を残したまま次へ（ペナルティなし）" : "秘宝を残したまま次へ（ペナルティなし）",
                    };
                    if (adviceRelic != GameHooks.NoAdvice)
                    {
                        if (adviceRelic >= 0 && run.ownedPassiveItems != null && adviceRelic < run.ownedPassiveItems.Count && canRelic)
                            cOffer.name = "[ULTRA] " + cOffer.name;
                        else if (adviceRelic < 0)
                            cSkip.name = "[ULTRA] " + cSkip.name;
                    }
                    v.choices = new List<EventScreenView.Choice> { cOffer, cSkip };
                    v.buttons.Add(new EventScreenView.Btn { label = "決める", action = "pick", primary = true });
                    v.hint = "1〜2 選択 / Enter 決定";
                    v.onAction = (a, sel) =>
                    {
                        if (a != "pick") return;
                        if (sel == 0)
                        {
                            if (!canRelic) return;
                            onOpenRelicPicker?.Invoke();
                        }
                        else
                        {
                            state.SkipRelic();
                            onStepChanged?.Invoke();
                        }
                    };
                    initSel = state.RelicDecided ? (hasPick ? 0 : 1) : (canRelic ? 0 : 1);
                    break;
                }

                case GateStep.Transfer:
                {
                    v.title = "〈門〉 ③ 転移";
                    v.choiceColWidth = 216;
                    string step2Summary;
                    if (canRelic && state.SelectedRelicIndex >= 0)
                    {
                        string rid = run.ownedPassiveItems[state.SelectedRelicIndex];
                        var rdata = ItemDatabase.Instance?.GetItem(rid);
                        step2Summary = "② 炉心へ焚く秘宝に〈" + ItemDatabase.DisplayNameOf(rdata, rid) + "〉を選んだ。";
                    }
                    else
                    {
                        step2Summary = "② 秘宝は捧げず、残したまま先へ進めることにした。";
                    }
                    v.lines = EventPaging.BuildScrollLines(
                        step2Summary + "\n最後の文 ── 転移の瞬間、残りの金貨をすべて注ぎ込めば位相を安定させられる。\n最低 " + GateBoons.TransferMinGold + "G 以上で有効。捧げずとも門は開く。",
                        Game2DJpFont.Advance);
                    string transferBoon = ch > 0
                        ? "各段開始 シールド +" + sh + "・充電 +" + ch
                        : "各段開始 シールド +" + sh;
                    var cOffer = new EventScreenView.Choice
                    {
                        name = "金貨を捧げる",
                        disabled = !canGold,
                        chips = new List<EventChoice.CostChip>
                        {
                            new EventChoice.CostChip
                            {
                                text = canGold ? run.coins + "G" : run.coins + "/" + GateBoons.TransferMinGold + "G",
                                storm = !canGold,
                                lethal = !canGold,
                            }
                        },
                        note = canGold
                            ? "所持金 " + run.coins + "G → 0G (全額消費)\n" + transferBoon
                            : "最低 " + GateBoons.TransferMinGold + "G 必要 (現在 " + run.coins + "G)",
                        noteColors = canGold ? new List<Color32> { GateCostNoteCol, GateBoonNoteCol } : null,
                    };
                    var cSkip = new EventScreenView.Choice
                    {
                        name = "金貨は捧げず次へ",
                        note = "金貨を残したまま最終確認へ（ペナルティなし）",
                    };
                    if (adviceTransfer != GameHooks.NoAdvice)
                    {
                        if (adviceTransfer == 1 && canGold) cOffer.name = "[ULTRA] " + cOffer.name;
                        else if (adviceTransfer == 0) cSkip.name = "[ULTRA] " + cSkip.name;
                    }
                    v.choices = new List<EventScreenView.Choice> { cOffer, cSkip };
                    v.buttons.Add(new EventScreenView.Btn { label = "決める", action = "pick", primary = true });
                    v.hint = "1〜2 選択 / Enter 決定";
                    v.onAction = (a, sel) =>
                    {
                        if (a != "pick") return;
                        if (sel == 0)
                        {
                            if (!canGold) return;
                            state.ChooseTransfer(true);
                        }
                        else
                        {
                            state.ChooseTransfer(false);
                        }
                        onStepChanged?.Invoke();
                    };
                    initSel = state.TransferDecided ? (state.TransferAccepted && canGold ? 0 : 1) : (canGold ? 0 : 1);
                    break;
                }

                default: // GateStep.Confirm
                {
                    v.title = "〈門〉 起動の確認";
                    v.choiceColWidth = 176;
                    var lines = new List<string>(6);
                    var cols = new List<Color32>(6);

                    if (state.BloodAccepted && canBlood)
                    {
                        AppendColoredParagraph(lines, cols,
                            "・① 血を捧げる: 最大HP " + run.playerMaxHP + "→" + Mathf.Max(1, run.playerMaxHP - demand) + " / 決戦中 基礎攻撃 +" + atkAdd,
                            GateBoonNoteCol);
                    }
                    else
                    {
                        AppendColoredParagraph(lines, cols,
                            "・① 血を捧げない: 外縁の追い風なし（最大HP " + run.playerMaxHP + " 保持）",
                            GateSkipLineCol);
                    }

                    if (canRelic && state.SelectedRelicIndex >= 0)
                    {
                        string rid = run.ownedPassiveItems[state.SelectedRelicIndex];
                        var rdata = ItemDatabase.Instance?.GetItem(rid);
                        GateBoons.ResolveItem(rid, out int rk, out int rt);
                        AppendColoredParagraph(lines, cols,
                            "・② 〈" + ItemDatabase.DisplayNameOf(rdata, rid) + "〉: " + GateBoons.DescribeRelicBoon(rk, rt),
                            GateBoonNoteCol);
                    }
                    else
                    {
                        AppendColoredParagraph(lines, cols,
                            "・② 秘宝を捧げない: 起動の追い風なし",
                            GateSkipLineCol);
                    }

                    if (state.TransferAccepted && canGold)
                    {
                        string transferBoon = ch > 0
                            ? "各段開始 シールド +" + sh + "・充電 +" + ch
                            : "各段開始 シールド +" + sh;
                        AppendColoredParagraph(lines, cols,
                            "・③ 全金貨 " + run.coins + "G: " + transferBoon,
                            GateBoonNoteCol);
                    }
                    else
                    {
                        AppendColoredParagraph(lines, cols,
                            "・③ 金貨を残す: 転移の追い風なし（" + run.coins + "G 保持）",
                            GateSkipLineCol);
                    }

                    AppendColoredParagraph(lines, cols,
                        "門の輪郭が定まった。確定すると代償が支払われ、決戦へ進む。",
                        GateBodyLineCol);

                    v.lines = lines;
                    v.lineColors = cols;
                    v.choices = new List<EventScreenView.Choice>
                    {
                        new EventScreenView.Choice { name = "門をくぐる", note = "この内容で代償を確定して進む" },
                        new EventScreenView.Choice { name = "① からやり直す", note = "仮選択を保持したまま工程 ① から見直す" },
                    };
                    v.buttons.Add(new EventScreenView.Btn { label = "確定", action = "pick", primary = true });
                    bool canScroll = lines.Count > EventPaging.LinesPerPage(Game2DJpFont.LineH);
                    v.hint = canScroll ? "1〜2 選択 / Enter 確定 / ホイール送り" : "1〜2 選択 / Enter 確定";
                    v.onAction = (a, sel) =>
                    {
                        if (a != "pick") return;
                        if (sel == 0)
                        {
                            onCommit?.Invoke();
                        }
                        else
                        {
                            state.RestartFromBlood();
                            onStepChanged?.Invoke();
                        }
                    };
                    initSel = 0;
                    break;
                }
            }
            return initSel;
        }

        /// <summary>〈門〉② 秘宝奉納ハイブリッド UI（10 構成 ＋ B4 ボタン）を <see cref="InventoryGridView"/> へ構築する（テスト・実描画検証共用）。</summary>
        public static void PopulateGateRelicOfferView(
            InventoryGridView view,
            RunState run,
            List<int> relicCands,
            int currentSelectedIdx,
            int advisedIdx,
            System.Action<int> onOffer,
            System.Action onCancel)
        {
            if (view == null || run == null) return;
            var owned = run.ownedPassiveItems;
            var offerMap = new Dictionary<string, int>();
            if (owned != null && relicCands != null)
            {
                for (int i = 0; i < relicCands.Count; i++)
                {
                    int oi = relicCands[i];
                    if (oi >= 0 && oi < owned.Count)
                    {
                        string id = owned[oi];
                        if (!string.IsNullOrEmpty(id) && !offerMap.ContainsKey(id))
                            offerMap[id] = oi;
                    }
                }
            }

            string initialKey = null;
            if (owned != null && currentSelectedIdx >= 0 && currentSelectedIdx < owned.Count && relicCands != null && relicCands.Contains(currentSelectedIdx))
                initialKey = owned[currentSelectedIdx];
            else if (owned != null && relicCands != null && relicCands.Count > 0 && relicCands[0] >= 0 && relicCands[0] < owned.Count)
                initialKey = owned[relicCands[0]];

            string advisedKey = (owned != null && advisedIdx >= 0 && advisedIdx < owned.Count && relicCands != null && relicCands.Contains(advisedIdx))
                ? owned[advisedIdx]
                : null;

            view.ConfigureGateOffer(new InventoryGridView.GateOfferConfig
            {
                title = "〈門〉 捧げる秘宝を選ぶ",
                backdrop = "bg_floor7",
                initialFocusKey = initialKey,
                advisedKey = advisedKey,
                resolveOfferIndex = card =>
                {
                    if (card == null || card.kind != ItemCardInfo.Kind.Relic || string.IsNullOrEmpty(card.key)) return -1;
                    return offerMap.TryGetValue(card.key, out int idx) ? idx : -1;
                },
                describeBoon = card =>
                {
                    if (card == null || string.IsNullOrEmpty(card.key)) return "";
                    GateBoons.ResolveItem(card.key, out int rk, out int rt);
                    return GateBoons.DescribeRelicBoon(rk, rt);
                },
                onOffer = onOffer,
                onCancel = onCancel,
            });
            view.ResetView(playAnim: false);
            view.SetItems(ItemCards.Collect(run));
            int deckN = run.terminalDeck != null ? run.terminalDeck.Count : 0;
            view.SetHudStatus(run.playerHP, run.playerMaxHP, run.provision, run.provisionCap, run.coins, run.weaponMaterials, deckN, readOnly: true);
        }

        private ScreenDef Gate(GameManager gm)
        {
            if (_gateRelicPick) return GateRelicPicker(gm);

            var run = gm.Run;
            var relicCands = gm.GetGateRelicCandidates();
            int advBlood = !run.lastStandActive ? Ask(GameHooks.AdviceGateBlood) : GameHooks.NoAdvice;
            int advRelic = !run.lastStandActive ? Ask(GameHooks.AdviceGateRelic) : GameHooks.NoAdvice;
            int advTransfer = !run.lastStandActive ? Ask(GameHooks.AdviceGateTransfer) : GameHooks.NoAdvice;

            _evBuilt = true;
            string selKey = "gate:" + (run.lastStandActive ? "ls" : ((int)_gateState.Step).ToString());
            int initSel = PopulateGateStepView(
                _evView,
                run,
                relicCands,
                _gateState,
                advBlood,
                advRelic,
                advTransfer,
                onOpenRelicPicker: () =>
                {
                    _gateRelicPick = true;
                    _gateRelicInit = true;
                    Game2DSfx.Play("ui_open");
                    Refresh();
                },
                onCommit: () =>
                {
                    _gateState.CommitTo(gm);
                    Refresh();
                },
                onStepChanged: () =>
                {
                    _evView.scrollLine = 0;
                    Refresh();
                },
                onBag: () => OpenBag(gm),
                onStatus: () => OpenStatus(gm));

            if (_evSelFor != selKey)
            {
                _evSelFor = selKey;
                _evView.scrollLine = 0;
                _evView.ResetSelection(initSel);
            }
            return null;
        }

        private void GateKeys(GameManager gm)
        {
            if (Game2DTutorial.Blocking || _evView.choices == null || _evView.choices.Count == 0) return;
            var v = _evView;
            int vis = EventPaging.LinesPerPage(Game2DJpFont.LineH);
            bool space = Input.GetKeyDown(KeyCode.Space);
            if (space) GameManager.ScreenUsedSpaceFrame = Time.frameCount;
            bool confirm = space || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);

            if (Input.GetKeyDown(KeyCode.I)) { Game2DSfx.Play("ui_click"); OpenBag(gm); return; }
            if (Input.GetKeyDown(KeyCode.C)) { Game2DSfx.Play("ui_click"); OpenStatus(gm); return; }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (gm.Run != null && !gm.Run.lastStandActive && _gateState.StepBack())
                {
                    Game2DSfx.Play("ui_click");
                    Refresh();
                }
                return;
            }

            bool pu = Input.GetKeyDown(KeyCode.PageUp), pd = Input.GetKeyDown(KeyCode.PageDown);
            bool lf = Input.GetKeyDown(KeyCode.LeftArrow), rt = Input.GetKeyDown(KeyCode.RightArrow);
            if (pu || pd) { if (v.ScrollBy(pu ? -vis : vis)) { Game2DSfx.Play("ui_click"); Game2DEventScreen.MarkDirty(); } return; }
            if (lf || rt) { if (v.ScrollBy(lf ? -1 : 1)) { Game2DSfx.Play("ui_click"); Game2DEventScreen.MarkDirty(); } return; }

            bool up = Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W);
            bool dn = Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S);
            if (up || dn)
            {
                int next = Mathf.Clamp(v.sel + (up ? -1 : 1), 0, v.choices.Count - 1);
                if (next != v.sel) { v.sel = next; Game2DSfx.Play("ui_hover", 0.7f); Game2DEventScreen.MarkDirty(); }
                return;
            }
            for (int i = 0; i < Mathf.Min(v.choices.Count, 9); i++)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1 + i) || Input.GetKeyDown(KeyCode.Keypad1 + i))
                {
                    if (v.sel != i) { v.sel = i; Game2DSfx.Play("ui_click"); Game2DEventScreen.MarkDirty(); }
                    return;
                }
            }
            if (confirm && v.sel >= 0 && v.sel < v.choices.Count)
            {
                if (v.choices[v.sel].disabled) { Game2DSfx.Error(); return; }
                Game2DSfx.Play("ui_confirm");
                v.onAction?.Invoke("pick", v.sel);
            }
        }

        private ScreenDef GateRelicPicker(GameManager gm)
        {
            var run = gm.Run;
            var relicCands = gm.GetGateRelicCandidates();
            if (_gateRelicInit)
            {
                _gateRelicInit = false;
                int advRelic = !run.lastStandActive ? Ask(GameHooks.AdviceGateRelic) : GameHooks.NoAdvice;
                PopulateGateRelicOfferView(
                    _gateRelicView,
                    run,
                    relicCands,
                    _gateState.SelectedRelicIndex,
                    advRelic,
                    onOffer: ownedIdx =>
                    {
                        _gateState.ChooseRelic(ownedIdx);
                        _gateRelicPick = false;
                        _evSelFor = null;
                        Refresh();
                    },
                    onCancel: () =>
                    {
                        _gateRelicPick = false;
                        Refresh();
                    });
            }
            return new ScreenDef
            {
                id = "gate_relic_offer",
                jp = true,
                bare = true,
                openPitch = 0.85f,
                w = Game2DLayout.Width,
                h = Game2DLayout.Height,
                canvas = _gateRelicView,
            };
        }
    }
}
