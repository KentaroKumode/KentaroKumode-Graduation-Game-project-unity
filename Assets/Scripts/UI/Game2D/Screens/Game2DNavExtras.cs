using System.Collections.Generic;
using GameLoop;
using MapSystem;
using MapSystem.FreeMove;
using UnityEngine;
using UnityEngine.UI;

namespace UI.Game2D
{
    /// <summary>
    /// 航行の計器 (2026-11-24 に作り直し・neon の配置 §A-1)。 液晶の安全域 (<see cref="LcdSafeArea"/>) の内側に、 戦闘・イベントの画面と同じ平たい暗い板と日本語の字で並べる。
    /// <list type="bullet">
    /// <item>上の帯: 天気と嵐の時計 / 経過ターン・近道の残り・2 行目 (説明・見つかっている時の警告・時限効果) / 所持金 (増減で点滅し、 増えた時は金の粒が上がって硬貨の音)</item>
    /// <item>右の列: [測量] [囮罠] [待つ] と、 航行アイテムの 3 枠 (V / B / N・〈前哨の旗〉を立てる)</item>
    /// <item>下の帯: HP (戦闘の画面の左下と同じ位置・同じ棒 = 戦闘に入っても HP だけが同じ所に残る) と物資 (行き先の見込みの分が点滅)</item>
    /// <item>左上: 持ち物のボタン (バッグの絵・押すと持ち物の画面)</item>
    /// </list>
    /// 旧い筐体の部品 (GOLD の入れ物・TRAP/FLARE/RECON のボタン盤・円いレーダー・資源バー・数字ドラム) は 2026-11-24 に削除 (GAME.md §24)。 戦闘中は 4 方向へ引っ込む (<see cref="Drive"/>)。
    /// <para>終点 (ボス・〈門〉) へ踏み出す前の確認の窓 (<see cref="ConfirmExit"/>)・持ち物の画面もここ。</para>
    /// </summary>
    public class Game2DNavExtras : MonoBehaviour
    {
        public Game2DScreen screen;
        public Game2DModal modal;
        [SerializeField] private RectTransform _top, _left, _right, _bottom;
        private RectTransform _btnTip;
        private Texture2D _tt, _tl, _tr, _tb, _tTip;
        // 位置 (GUI の 480×270 の dot・左上が原点)。 全部 LcdSafeArea (x 16〜464・y 9〜259) の内側
        private static readonly RectInt TopR = new RectInt(16, 9, 448, 39);
        /// <summary>上の帯のうち、 板の並ぶ 1 段目 (地図のクリックを通さない所)。 2 段目は知らせの板が出る時だけ。</summary>
        private static readonly RectInt TopHit = new RectInt(16, 9, 448, TopH);
        private const int TopH = 19, MsgX = 24, MsgY = 21, MsgH = 17;
        /// <summary>左上: 持ち物 (上 22×22) とステータス (下 22×22・間隔 4px) の 2 ボタン領域。</summary>
        private static readonly RectInt LeftR = new RectInt(16, 42, 22, 48);
        private static readonly RectInt BagHitR = new RectInt(16, 42, 22, 22);
        private static readonly RectInt StatusHitR = new RectInt(16, 68, 22, 22);
        /// <summary>右の列: 上端 [?] 手引きチップ + 操作 2 つ (測量 / 待つ) と所持している航行アイテム (最大 2 枠)。</summary>
        private static readonly RectInt RightR = new RectInt(416, 29, 48, 131);
        private const int RightBtnY0 = 13; // 測量/待つボタンの画面 Y = RightR.y + RightBtnY0 = 42 (既存位置厳守)
        private static readonly RectInt RightHelpR = new RectInt(452, 30, 11, 12);
        /// <summary>右列ボタン・枠ホバー時のヒント帯 (該当ボタンのすぐ左に右揃え表示・A-15)。</summary>
        private static readonly RectInt TipR = new RectInt(16, 42, 396, 96);
        /// <summary>下の帯: HP と物資。 HP の数と棒は戦闘の画面の左下 (<see cref="BattleLcdLayout.MBarX0"/>・<see cref="BattleLcdLayout.MBarY"/>・<see cref="BattleLcdLayout.MNumY"/>) と同じ所 (棒の黒い縁の分だけ左へ 1 dot)。</summary>
        private static readonly RectInt BottomR = new RectInt(BattleLcdLayout.LeftX, BattleLcdLayout.HpPlateY, 2 * PlateW + 4, BattleLcdLayout.HpPlateH);
        // 上の帯の中の区切り (帯の左上が原点)
        // 右の列の中: 操作のボタン (幅いっぱい・高さ 19・送り 21) → 航行アイテムの枠 (20×20・送り 25・所持品のみ最大 2 枠)
        private const int BtnH = 19, BtnStep = 21, Btns = 2, SlotTop = RightBtnY0 + 51;
        private const int SlotSize = 20, SlotPitch = 25, MaxSlots = 2;
        /// <summary>枠のキー。 W は視点の移動 (WASD) と重なるので V / B を割り当て (F は測量・Space は待つ)。</summary>
        private static readonly KeyCode[] SlotKeys = { KeyCode.V, KeyCode.B };
        private static readonly string[] SlotKeyNames = { KeyGlyph.V, KeyGlyph.B };
        private static readonly string[] BtnNames = { "測量", "待つ" };
        private int _hash = int.MinValue; private float _next; private float _e; private int _liquidTick = -1;
        private static bool _shown;
        private static Game2DNavExtras _instance;
        private int _invPage;
        /// <summary>持ち物の画面の頁: 0 = 升目 (2026-11-13) / 2 = ステータス (2026-11-09)。 ステータスの頁の _invPage は挑戦カードの頁。</summary>
        private int _invTab;
        private Game2DMapView _view;
        private RectInt _weatherRect, _axisRect, _weatherHelpRect, _axisHelpRect;
        private bool _hoverWeather, _hoverAxis, _hoverWeatherHelp, _hoverAxisHelp, _hoverRightHelp;
        private int _slotCount;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { _shown = false; _instance = null; }

        private RectInt RightHitRect()
        {
            int h = _slotCount > 0 ? SlotTop + (_slotCount - 1) * SlotPitch + SlotSize : RightBtnY0 + (Btns - 1) * BtnStep + BtnH;
            return new RectInt(RightR.x, RightR.y, RightR.width, h);
        }

        /// <summary>この dot (GUI の 480×270) がボタン・計器の上か (地図のクリック・ドラッグに渡さない)。</summary>
        public static bool Consumes(Vector2 d) => _shown && (In(d, TopHit) || In(d, LeftR) || In(d, _instance != null ? _instance.RightHitRect() : RightR) || In(d, BottomR));
        private static bool In(Vector2 d, RectInt r) => d.x >= r.x && d.x < r.x + r.width && d.y >= r.y && d.y < r.y + r.height;

        public void Build()
        {
            _top = Make("top", TopR); _left = Make("left", LeftR); _right = Make("right", RightR); _bottom = Make("bottom", BottomR);
        }

        private void Awake() { _instance = this; }

        /// <summary>上の帯 (天気・経過ターン・所持金) の RectTransform。 手引きの強調 (issue #109) が範囲を読む。 無ければ null。</summary>
        public static RectTransform TopBar => _instance != null ? _instance._top : null;
        /// <summary>手引きスポットライト用の実座標 (表示中のみ有効)。</summary>
        public static RectInt? WeatherFocusRect => _shown && _instance != null && _instance._weatherRect.width > 0 ? (RectInt?)_instance._weatherRect : null;
        public static RectInt? AxisFocusRect => _shown && _instance != null && _instance._axisRect.width > 0 ? (RectInt?)_instance._axisRect : null;
        public static RectInt? RightFocusRect => _shown && _instance != null ? (RectInt?)_instance.RightHitRect() : null;
        public static RectInt? BottomFocusRect => _shown && _instance != null ? (RectInt?)BottomR : null;

        /// <summary>シーンを builder で作り直していない時に、 新しく足した欄 (下の帯) を作り、 旧い欄 (状態の帯・2026-11-24 に上の帯へまとめた) を消す。</summary>
        private void EnsureParts()
        {
            if (_top == null) return;
            if (_right == null) _right = Make("right", RightR);
            if (_btnTip == null) { _btnTip = Make("btn_tip", TipR); _btnTip.gameObject.SetActive(false); }
            if (_bottom == null) _bottom = Make("bottom", BottomR);
            var old = transform.Find("status"); if (old != null) Destroy(old.gameObject);
        }

        private RectTransform Make(string name, RectInt r)
        {
            var go = new GameObject(name, typeof(RectTransform)); go.layer = 5;
            var rt = (RectTransform)go.transform; rt.SetParent(transform, false);
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 1); rt.anchoredPosition = new Vector2(r.x, -r.y); rt.sizeDelta = new Vector2(r.width, r.height);
            var ri = go.AddComponent<RawImage>(); ri.raycastTarget = false; ri.enabled = false;
            return rt;
        }

        private void OnDisable()
        {
            if (_invLocked) { _invLocked = false; Game2DModal.UnlockScreenInput(this); }
        }

        private void OnDestroy()
        {
            if (_invLocked) { _invLocked = false; Game2DModal.UnlockScreenInput(this); }
            foreach (var t in new[] { _tt, _tl, _tr, _tb, _tTip }) if (t != null) Destroy(t);
            if (_instance == this) _instance = null;
        }

        /// <param name="e">引っ込み具合 0 = 出ている / 1 = 画面の外 (ばね。 行き過ぎはそのまま渡す)</param>
        public void Drive(float e)
        {
            _e = e;
            if (_top == null) return;
            EnsureParts();
            _top.anchoredPosition = new Vector2(TopR.x, -TopR.y + Mathf.Round(e * 40f));
            _bottom.anchoredPosition = new Vector2(BottomR.x, -BottomR.y - Mathf.Round(e * 40f));
            _left.anchoredPosition = new Vector2(LeftR.x - Mathf.Round(e * 60f), -LeftR.y);
            _right.anchoredPosition = new Vector2(RightR.x + Mathf.Round(e * 60f), -RightR.y);
            bool show = e < 0.995f; _shown = e < 0.05f;
            foreach (var rt in new[] { _top, _left, _right, _bottom }) rt.gameObject.SetActive(show);
            if (_btnTip != null)
            {
                _btnTip.anchoredPosition = new Vector2(TipR.x, -TipR.y);
                if (!show || e >= 0.05f) _btnTip.gameObject.SetActive(false);
            }
        }

        // ── 所持金 (2026-11-24・旧 GOLD の入れ物の振り込み) ──
        //   増えた時: 数字が明るく点滅し、 金の粒が数字から上がる。 硬貨の音 (Game2DSfx.DiceCoin・増えた量で段階) はここだけが鳴らす (#322)。 減った時は赤く点滅するだけ。

        private RunState _goldRun; private int _goldShown = -1; private float _goldFlashUntil; private bool _goldUp;
        private struct Mote { public float x, y, vy, t0; }
        private readonly List<Mote> _motes = new List<Mote>();
        private const float GoldFlashSec = 0.6f, MoteLife = 0.7f;

        /// <summary>今の所持金を知らせる (Game2DHud が毎フレーム呼ぶ・イベント中や戦闘中も含む)。 ランが替わった時は数え直す (点滅・音を出さない)。</summary>
        public void NoteGold(RunState run, bool allowVisual = true, bool playSfx = true)
        {
            if (run == null) return;
            if (run != _goldRun || _goldShown < 0)
            {
                _goldRun = run; _goldShown = run.coins;
                _vGold = new Vit { from = run.coins, shown = run.coins, on = false };
                _goldFlashUntil = 0f; _motes.Clear();
                return;
            }
            int d = run.coins - _goldShown;
            if (d == 0) return;
            if (allowVisual)
            {
                _vGold = new Vit { from = _goldShown, shown = run.coins, t0 = Time.unscaledTime, on = true };
                _goldUp = d > 0; _goldFlashUntil = Time.unscaledTime + GoldFlashSec;
            }
            else
            {
                _vGold = new Vit { from = run.coins, shown = run.coins, on = false };
                _goldFlashUntil = 0f; _motes.Clear();
            }
            _goldShown = run.coins;
            if (d <= 0) return;
            if (playSfx) Game2DSfx.DiceCoin(d);
            if (!allowVisual) return;
            int n = Mathf.Clamp(2 + d / 5, 2, 12), right = TopR.width - 6;
            for (int i = 0; i < n; i++)
                _motes.Add(new Mote { x = right - 4 - ((i * 7) % 28), y = 12, vy = 14f + (i * 5) % 9, t0 = Time.unscaledTime + i * 0.04f });
        }

        private bool Animating => Time.unscaledTime < _goldFlashUntil || _motes.Count > 0 || _vHp.on || _vSup.on || _vGold.on;

        // ── 数字の増減 (金・HP・物資): 変わった数字は一度に変わらず数えて動き、 増減の量を横に出す。 1 コマ = VitTick・VitLen コマで終わる ──
        //   HUD が隠れている間 (戦闘など) に変わった分は、 黙って今の値に合わせる (戦闘の中の増減は戦闘の HUD が見せている)。
        private const float VitTick = 0.04f; private const int VitLen = 24;
        private struct Vit { public int from, shown; public float t0; public bool on; }
        private Vit _vHp, _vSup, _vGold; private RunState _vitRun;
        private static int VitT(Vit v) => v.on ? Mathf.FloorToInt((Time.unscaledTime - v.t0) / VitTick) : int.MaxValue;
        /// <summary>今出す値 (数えている途中の値・6 コマで行き着く)。</summary>
        private static int VitNow(Vit v)
        {
            if (!v.on) return v.shown;
            int step = Mathf.Max(1, (Mathf.Abs(v.shown - v.from) + 5) / 6);
            return (int)Mathf.MoveTowards(v.from, v.shown, (VitT(v) + 1) * step);
        }
        private static void Track(ref Vit v, int now, bool quiet)
        {
            if (now != v.shown) v = new Vit { from = v.shown, shown = now, t0 = Time.unscaledTime, on = !quiet };
            else if (v.on && VitT(v) >= VitLen) v.on = false;
        }
        private void TrackVitals(RunState run, bool hidden)
        {
            if (run == null) return;
            bool quiet = hidden || run != _vitRun; _vitRun = run;
            Track(ref _vHp, run.playerHP, quiet); Track(ref _vSup, run.provision, quiet);
            if (_vGold.on && (hidden || VitT(_vGold) >= VitLen)) _vGold.on = false;
        }
        /// <summary>増減の量 (「+30」「-12」) を右端 xr に寄せて出す。 少し上がって、 終わりは暗くなる。</summary>
        private static void VitDelta(KitPix p, Vit v, int xr, int y, Color32 up, Color32 down)
        {
            int t = VitT(v), d = v.shown - v.from; if (t >= VitLen - 2 || d == 0) return;
            string s = (d > 0 ? "+" : "") + d; var c = t >= VitLen - 6 ? Game2DKit.Faint : d > 0 ? up : down;
            p.Text(s, xr - Game2DJpFont.Width(s), y - Mathf.Min(3, t / 2), c);
        }

        private void Update()
        {
            SyncInventoryInput();
            TrackVitals(GameManager.Instance?.Run, _top == null || _e > 0.5f);
            if (_top == null || _e > 0.5f) return;
            var gm = GameManager.Instance; if (gm == null) return;
            var sim = gm.CurrentPhase == GameManager.GamePhase.MapNavigation ? gm.FreeMap : null;
            var run = gm.Run;
            var slotItems = SlotItems(run);
            _slotCount = Mathf.Min(MaxSlots, slotItems.Count);
            bool free = sim != null && !Game2DModal.Active && !Game2DLoadingScreen.Blocking && !Battle.Game2DParryOverlay.Active;
            _hoverSlot = -1; _hoverBtn = -1; _hoverBag = false; _hoverStatus = false;
            _hoverWeather = false; _hoverAxis = false; _hoverWeatherHelp = false; _hoverAxisHelp = false; _hoverRightHelp = false;
            if (free && screen != null && Game2DPointer.TryDot(screen, out var hd))
            {
                _hoverBag = In(hd, BagHitR);
                _hoverStatus = In(hd, StatusHitR);
                _hoverWeatherHelp = _weatherHelpRect.width > 0 && In(hd, _weatherHelpRect);
                _hoverAxisHelp = _axisHelpRect.width > 0 && In(hd, _axisHelpRect);
                _hoverRightHelp = In(hd, RightHelpR);
                _hoverWeather = _weatherRect.width > 0 && In(hd, _weatherRect);
                _hoverAxis = _axisRect.width > 0 && In(hd, _axisRect);
                for (int i = 0; i < _slotCount; i++) if (In(hd, SlotRect(i))) _hoverSlot = i;
                for (int i = 0; i < Btns; i++) if (In(hd, BtnRect(i))) _hoverBtn = i;
            }
            if (free && Input.GetMouseButtonDown(0) && screen != null && Game2DPointer.TryDot(screen, out var dot))
            {
                if (_hoverWeatherHelp) Game2DTutorial.OpenTopic(TutorialTopics.Storm, withFocus: true);
                else if (_hoverAxisHelp) Game2DTutorial.OpenTopic(TutorialTopics.AxisLock, withFocus: true);
                else if (_hoverRightHelp) Game2DTutorial.OpenTopic(TutorialTopics.WalkLayer, withFocus: true);
                else if (_hoverBtn >= 0) PressButton(gm, sim, run, _hoverBtn);
                else if (In(dot, BagHitR)) { Game2DSfx.Play("ui_click"); OpenInventory(gm); }
                else if (In(dot, StatusHitR)) { Game2DSfx.Play("ui_click"); OpenStatus(gm); }
                else if (_hoverSlot >= 0) UseSlot(gm, _hoverSlot);
            }
            if (free && !Game2DTutorial.Blocking && Input.GetKeyDown(KeyCode.C)) { Game2DSfx.Play("ui_click"); OpenStatus(gm); }
            if (free) for (int i = 0; i < SlotKeys.Length; i++) if (Input.GetKeyDown(SlotKeys[i])) UseSlot(gm, i);
            int floor = run != null ? run.currentFloor : 1, passives = run?.ownedPassiveItems?.Count ?? 0, cons = run?.ownedConsumables?.Count ?? 0;
            int weather = sim != null ? (int)sim.Weather : 0, foe = sim != null && sim.HasFoe && sim.FoeAlive ? (int)sim.FoeMode : -1;
            // まとめて進んだターン (イベント・多めに休む・雪の前線): 「+N」を 2.5 秒だけ出す (#21 の待ち時間の代わり)
            if (sim != null)
            {
                if (_lastSim != sim) { _lastSim = sim; _lastTurn = sim.Turn; }
                if (sim.Turn - _lastTurn >= 2) { _jumpN = sim.Turn - _lastTurn; _jumpUntil = Time.unscaledTime + 2.5f; }
                _lastTurn = sim.Turn;
            }
            if (_view == null) _view = FindObjectOfType<Game2DMapView>();
            float pre = sim != null && _view != null ? _view.SupplyPreview : 0f;
            bool jump = Time.unscaledTime < _jumpUntil;
            bool chase = sim != null && sim.FoeAlive && sim.FoeMode == FoeMode.Chase;
            int blink = chase ? Mathf.FloorToInt(Time.unscaledTime * 2.5f) & 1 : 0;      // 見つかっている時の警告は 2.5 回/秒で明滅
            int preBlink = pre > 0f ? 1 + (Mathf.FloorToInt(Time.unscaledTime / 0.18f) & 1) : 0;      // 物資の見込みの点滅 (180ms ごと)
            int h = floor * 7 + passives * 31 + cons * 131 + (run != null ? run.playerHP * 389 + run.playerMaxHP * 13 + run.provision * 977 + run.provisionCap * 53 + run.coins * 7333 : 0)
                    + weather * 17 + (foe + 2) * 1009 + (sim != null ? sim.Version * 7919 : 0) + blink * 104729 + (_hoverSlot + 2) * 15485863 + (_hoverBtn + 2) * 179424673
                    + (jump ? 31 : 0) + preBlink * 49979687 + (Time.unscaledTime < _pressUntil ? 3 + _pressBtn * 5 : 0) + (_hoverBag ? 86028121 : 0) + (_hoverStatus ? 1299709 : 0)
                    + (_hoverWeather ? 19349663 : 0) + (_hoverAxis ? 83492791 : 0)
                    + (_hoverWeatherHelp ? 297121507 : 0) + (_hoverAxisHelp ? 433494437 : 0) + (_hoverRightHelp ? 591558727 : 0)
                    + _slotCount * 101 + Game2DJpFont.CharGap * 59;
            int lTick = Mathf.FloorToInt(Time.unscaledTime * 12f);
            if (h == _hash && Time.unscaledTime < _next && !Animating)
            {
                if (lTick != _liquidTick) { _liquidTick = lTick; RedrawBottom(sim, run, pre, preBlink == 1); }
                return;
            }
            _hash = h; _next = Time.unscaledTime + 0.5f; _liquidTick = lTick;
            RedrawTop(gm, sim, run, weather, blink == 0);
            RedrawLeft();
            RedrawRight(gm, sim, run);
            RedrawBtnTip(gm, sim, run);
            RedrawBottom(sim, run, pre, preBlink == 1);
        }

        // ── 上の帯: 天気・経過ターン・見つかっている時の警告 (issue #69 / #72)・所持金 ──
        //   状態の 1 行目 = 経過ターン (「ターン」とは書かない) と近道の残り (イベント「近道+N」・ただで動ける回数)。
        //   2 行目 = 優先順に 「ボタン・枠の説明 (乗せている時)」→「見つかっている時の ETA」→「時限効果」。
        //   まとめて進んだ分 (イベント・多めに休む) はターン数の横の「+N」(gui-needed.md #21)。

        private void RedrawTop(GameManager gm, FreeMapSim sim, RunState run, int weather, bool blinkOn)
        {
            Ensure(ref _tt, _top, TopR);
            var p = new KitPix(TopR.width, TopR.height);      // 板の無い所は透明 (地図が見える)
            int ty = (TopH - Game2DJpFont.Cell + 1) / 2;
            // ── 左: 天気 (絵 + 名前・嵐の層は嵐の時計も) → 経過ターン ──
            string wn = weather >= 0 && weather < WeatherNames.Length ? WeatherNames[weather] : "W" + weather;
            bool storm = sim != null && sim.StormMode;
            if (storm && weather == 0) wn = "嵐";                                                   // 嵐の層の種類なし (素の嵐・2026-11-13)
            string sv = null; int sph = 0;
            if (storm)      // 嵐の時計 (静かな間は「不安定の累計/崩れ始める境目」、 崩れ始めたら段と次の段までの不安定化ポイント)
            { sph = sim.StormPhase; int n = sim.StormTurnsToNext; sv = sph == 0 ? (sim.InstabilityMode ? sim.Instability + "/" + FreeMapParams.InstabilityPhase1AtOf(sim.Floor) : "まで" + n) : sph >= 4 ? "段4" : "段" + sph + " " + n; }
            int ww = 22 + Game2DJpFont.Width(wn) + (sv != null ? Game2DJpFont.Width(sv) + 4 : 0) + 17;
            p.PlateB(new RectInt(0, 0, ww, TopH), false, _hoverWeather);
            _weatherRect = new RectInt(TopR.x, TopR.y, ww, TopH);
            var localWeatherHelp = new RectInt(ww - 14, 3, 11, 12);
            _weatherHelpRect = new RectInt(TopR.x + localWeatherHelp.x, TopR.y + localWeatherHelp.y, localWeatherHelp.width, localWeatherHelp.height);
            string wIcon = storm && weather == 0 ? "sink" : (weather >= 0 && weather < WeatherIcons.Length ? WeatherIcons[weather] : "still");
            p.AnyIcon(wIcon, 6, 3, 13, Game2DKit.Ink);
            int wx = 22 + p_Text(p, wn, 22, ty, Game2DKit.Ink);
            if (sv != null) p.Text(sv, wx + 4, ty, sph == 0 ? Game2DKit.Ink : Game2DKit.Amber);
            p.HelpChip(localWeatherHelp, _hoverWeatherHelp);
            int leftEnd = ww;
            if (sim != null)
            {
                string tn = Mathf.Min(9999, sim.Turn).ToString(), plus = Time.unscaledTime < _jumpUntil ? "+" + _jumpN : null, free = sim.FreeMovesLeft > 0 ? "近道" + sim.FreeMovesLeft + "回" : null;
                int x0 = ww + 2, tw0 = 5 + Game2DJpFont.Width("ターン") + 4 + Game2DJpFont.Width(tn) + (plus != null ? Game2DJpFont.Width(plus) + 2 : 0) + (free != null ? Game2DJpFont.Width(free) + 4 : 0) + 5;
                p.PlateB(new RectInt(x0, 0, tw0, TopH));
                int tx = x0 + 5 + p_Text(p, "ターン", x0 + 5, ty, Game2DKit.Dim) + 4;
                tx += p_Text(p, tn, tx, ty, Game2DKit.Ink);
                if (plus != null) tx += 2 + p_Text(p, plus, tx + 2, ty, Game2DKit.Amber);      // まとめて進んだ分
                if (free != null) p.Text(free, tx + 4, ty, Game2DKit.Amber);                   // 時限バフ「近道」の残り
                leftEnd = x0 + tw0;
                // ── 2 段目: 知らせの板 (言うことがある時だけ)。 右列ボタン・枠の説明はボタンすぐ左 (_btnTip) に出すためここでは天気・出現・警告・時限効果のみ ──
                string line = null; var col = Game2DKit.Dim; bool alarm = false;
                if (_hoverWeather) { line = WeatherHint(sim, weather); col = Game2DKit.Ink; }
                else if (_hoverAxis) { line = AxisHint(run); col = Game2DKit.Ink; }
                else if (sim.FoeAlive && sim.FoeMode == FoeMode.Chase)
                {
                    // 見つかっている: こちらが動かなかった場合に最短で何ターンで捕まるか (§5-9・FreeMapSim.Eta)。 誰が来るかは出さない (性質は明かさない)
                    var eta = sim.Eta();
                    line = KeyGlyph.Bang + (eta.Valid ? "見つかった あと" + eta.turns + "ターンで捕まる" : "見つかった");
                    col = blinkOn ? Game2DKit.Red : Game2DKit.Dim; alarm = true;
                }
                if (string.IsNullOrEmpty(line))
                {
                    // 時限バフ / デバフ (説明を持つもの・2026-11-13・〈徒労〉〈開眼〉): 名前・残り・説明。 ほかに出す行が無い時だけ (いちばん後ろの優先)
                    string tl = TimedEffectLine(run);
                    if (tl != null) { line = tl; col = Game2DKit.Amber; }
                }
                if (!string.IsNullOrEmpty(line))
                {
                    line = Game2DJpFont.Clip(line, 400 - MsgX - 14); int mw = Game2DJpFont.Width(line) + 14;
                    p.PlateB(MsgX, MsgY, mw, MsgH, Game2DKit.Off, alarm && blinkOn ? Game2DKit.Red : Game2DKit.Dim, Game2DKit.PlateLo);
                    p.Text(line, MsgX + 7, MsgY + (MsgH - Game2DJpFont.Cell + 1) / 2, col);
                }
            }
            // ── 右: 出現キーワードの枠 (動的 4 枠ロック・full-item-rework-spec §1-5) → 所持金 ──
            int rx = TopR.width;
            _axisRect = default;
            _axisHelpRect = default;
            if (run != null)
            {
                float now = Time.unscaledTime;
                bool flash = now < _goldFlashUntil && (Mathf.FloorToInt((_goldFlashUntil - now) * 10f) & 1) == 0;      // 0.1 秒ごとに明滅
                var gc = flash ? (_goldUp ? Game2DKit.Ivory : Game2DKit.Red) : Game2DKit.Gold;
                string gs = (_vGold.on ? VitNow(_vGold) : run.coins) + "G"; int gw = 5 + 9 + Game2DJpFont.Width(run.coins + "G") + 5;      // 数えている間も板の幅は行き先の値で決める
                if (_vGold.on) VitDelta(p, _vGold, rx - 5, TopH + 5, Game2DKit.Gold, Game2DKit.Red);
                p.PlateB(new RectInt(rx - gw, 0, gw, TopH)); p.CoinIcon(rx - gw + 5, 6);
                p.Text(gs, rx - 5 - Game2DJpFont.Width(gs), ty, gc);
                for (int i = _motes.Count - 1; i >= 0; i--)
                {
                    var m = _motes[i]; float t = now - m.t0;
                    if (t > MoteLife) { _motes.RemoveAt(i); continue; }
                    if (t < 0f) continue;
                    int mx = Mathf.RoundToInt(m.x), my = Mathf.RoundToInt(m.y - m.vy * t);
                    p.Rect(mx, my, 1, 1, t < MoteLife * 0.6f ? Game2DKit.Gold : Game2DKit.Dim);      // 粒は 1 dot (大きさは変えない・終わりは暗く)
                }
                rx -= gw + 2;
                if (sim != null)
                {
                    bool lk = ItemSystem.AxisPool.IsLocked(run);
                    string axLabel = "出現";
                    string sl = ItemSystem.AxisPool.SlotsLabel(run);
                    int lockW = lk ? 2 + 7 : 0;      // 7×8 錠前アイコン + 隙間 2px
                    const int HelpExtra = 13;        // 隙間 2px + 11px [?] チップ
                    int fixedW = 5 + Game2DJpFont.Width(axLabel) + 4 + lockW + HelpExtra + 4;
                    int sw = fixedW + Game2DJpFont.Width(sl);
                    int maxSw = rx - leftEnd - 2;
                    if (sw > maxSw && maxSw > fixedW + 8)
                    {
                        sl = Game2DJpFont.Clip(sl, Mathf.Max(8, maxSw - fixedW));
                        sw = fixedW + Game2DJpFont.Width(sl);
                    }
                    int ax0 = rx - sw;
                    p.PlateB(new RectInt(ax0, 0, sw, TopH), false, _hoverAxis);
                    _axisRect = new RectInt(TopR.x + ax0, TopR.y, sw, TopH);
                    int sx = ax0 + 5 + p_Text(p, axLabel, ax0 + 5, ty, Game2DKit.Dim) + 4;
                    sx += p_Text(p, sl, sx, ty, lk ? Game2DKit.Amber : Game2DKit.Ink);
                    if (lk) p.LockIcon(sx + 2, ty + 1, Game2DKit.Amber);
                    var localAxisHelp = new RectInt(ax0 + sw - 14, 3, 11, 12);
                    _axisHelpRect = new RectInt(TopR.x + localAxisHelp.x, TopR.y + localAxisHelp.y, localAxisHelp.width, localAxisHelp.height);
                    p.HelpChip(localAxisHelp, _hoverAxisHelp);
                }
            }
            p.Apply(_tt);
        }

        /// <summary>天気札にカーソルを乗せた時の 1 行説明。</summary>
        private static string WeatherHint(FreeMapSim sim, int weather)
        {
            bool storm = sim != null && sim.StormMode;
            if (storm)
            {
                switch ((WeatherKind)weather)
                {
                    case WeatherKind.Fog: return "霧の嵐: 輪の外でHP減少・離れた点が「?」に戻る";
                    case WeatherKind.Sand: return "砂の嵐: 輪の外でHP減少・物資の消費が増加";
                    case WeatherKind.Snow: return "雪の嵐: 輪の外でHP減少・移動に2ターンかかる";
                    case WeatherKind.Hail: return "雹の嵐: 輪の外でHP減少がさらに増える";
                    default: return "嵐: 輪の外へ歩くとHP減少 (不安定が溜まると縮む)";
                }
            }
            switch ((WeatherKind)weather)
            {
                case WeatherKind.Fog: return "霧: 前線内は離れた点が「?」に戻る";
                case WeatherKind.Sand: return "削る砂: 前線内は移動の物資消費が1.5倍";
                case WeatherKind.Snow: return "朱の雪: 前線内は移動に2ターンかかる";
                case WeatherKind.Hail: return "雹: 前線内は移動ごとにHP-1";
                case WeatherKind.Crumble: return "崩れる地平: 進むたびに前線内の道が崩れる";
                case WeatherKind.Sink: return "沈み続ける湖面: 進むたびに前線内の未使用の点が沈む";
                default: return "凪: 天候の影響なし";
            }
        }

        /// <summary>出現札にカーソルを乗せた時の 1 行説明。</summary>
        private static string AxisHint(RunState run)
        {
            if (ItemSystem.AxisPool.IsLocked(run))
                return "出現(ロック): 登録の4タグと枠外(金・なし)の品だけが出現";
            int cnt = run?.lockedAxes?.Count ?? 0;
            return "出現(" + cnt + "/4): 秘宝で登録、4枠でその4タグと枠外のみ出現";
        }

        private static readonly string[] HeartPx = { "##.##", "#####", "#####", ".###.", "..#.." };
        /// <summary>字を描いて幅を返す。</summary>
        private static int p_Text(KitPix p, string s, int x, int y, Color32 c) { p.Text(s, x, y, c); return Game2DJpFont.Width(s); }

        /// <summary>持っている時限デバフ → 時限バフの順で、 説明を持つ最初の 1 つを「〈名〉残りN 説明」の 1 行にする (無ければ null)。</summary>
        private static string TimedEffectLine(RunState run)
        {
            if (run == null) return null;
            foreach (var d in new[] { run.timedDebuffs, run.timedBuffs })
            {
                if (d == null) continue;
                foreach (var kv in d)
                {
                    if (kv.Value <= 0) continue;
                    string desc = EventSystem.TimedEffects.TimedEffectRegistry.DescriptionOf(kv.Key);
                    if (desc != null)   // 〈徒労〉の別の形 (LayerLong・2026-11-14) は減らないので残りを出さない
                        return EventSystem.TimedEffects.BattleBoonRule.ShowsCharges(kv.Key, GameLoop.GameHooks.ToilMode)
                            ? "〈" + kv.Key + "〉残り" + kv.Value + " " + desc : "〈" + kv.Key + "〉 " + desc;
                }
            }
            return null;
        }

        // ── 右の列: 操作 [測量] [囮罠] [待つ] (2026-11-24・旧 TRAP / FLARE / RECON のボタン盤と上の帯の [WAIT]) ──
        //   押すのはキーと同じ操作の関数 (音はその関数の合図が鳴らす・#321)。 押せない時は失敗の音 (#324)。

        private int _hoverBtn = -1, _pressBtn = -1; private float _pressUntil;

        private static RectInt BtnRect(int i) => new RectInt(RightR.x, RightR.y + RightBtnY0 + i * BtnStep, RightR.width, BtnH);

        private static bool CanAct(GameManager gm, FreeMapSim sim) => gm.CurrentPhase == GameManager.GamePhase.MapNavigation && sim != null && !sim.InFight && !sim.Dead && !Game2DLoadingScreen.Blocking;

        private static bool BtnEnabled(GameManager gm, FreeMapSim sim, RunState run, int i)
            => run != null && CanAct(gm, sim);

        private static string BtnHint(FreeMapSim sim, RunState run, int i)
        {
            switch (i)
            {
                case 0: return "測量 1ターンで" + FreeMapParams.SurveyRange + "歩先までを地図に書き込む " + KeyGlyph.F;
                default: return "待つ その場で1ターン " + KeyGlyph.Space;
            }
        }

        private void PressButton(GameManager gm, FreeMapSim sim, RunState run, int i)
        {
            _pressBtn = i; _pressUntil = Time.unscaledTime + 0.11f;
            if (!BtnEnabled(gm, sim, run, i)) { Game2DSfx.Error(); return; }
            switch (i)
            {
                case 0: gm.Survey(); break;
                default: gm.WaitTurn(); break;                         // 音は WaitTurn の合図 (GameManager.NavFx.Wait・キーの Space と同じ・#321)
            }
            _hash = int.MinValue;
        }

        // ── 航行アイテムの枠 (所持品のみ最大 2 枠: 〈前哨の旗〉・〈煙玉〉) ──
        //   枠に入るのは「使う」か「回数のある」航行アイテムだけ: 〈前哨の旗〉(押すと立てる)・〈煙玉〉(見つかる時に自動で弾ける・押しても何もしない)。
        //   ほかの品は持っているだけで効くので、 持ち物の画面 (秘宝) で読む。 絵は無いので、 名前の最後の 1 字で出す。

        private int _hoverSlot = -1;
        private bool _hoverBag, _hoverStatus;
        private FreeMapSim _lastSim; private int _lastTurn, _jumpN; private float _jumpUntil;

        private static RectInt SlotRect(int i) => new RectInt(RightR.x + RightR.width - SlotSize, RightR.y + SlotTop + i * SlotPitch, SlotSize, SlotSize);

        /// <summary>枠に入る品 (順番どおり)。 〈前哨の旗〉は〈先陣の軍旗〉へリワーク済みのため枠には出さない。</summary>
        private static List<string> SlotItems(RunState run)
        {
            return new List<string>();
        }

        /// <summary>その枠の品がまだこの層で使えるか。</summary>
        private static bool SlotReady(GameManager gm, FreeMapSim sim, string id)
        {
            if (sim == null) return false;
            if (id == ItemIds.NavOutpostFlag) return sim.Beacon < 0;
            return false;
        }

        private static string SlotHint(GameManager gm, FreeMapSim sim, RunState run, int i)
        {
            var items = SlotItems(run);
            if (i < 0 || i >= items.Count) return null;
            string id = items[i]; bool ready = SlotReady(gm, sim, id);
            if (id == ItemIds.NavOutpostFlag) return ready ? id + " 押すとここに立てる " + SlotKeyNames[i] : id + " この層は立て済み";
            return id;
        }

        private void UseSlot(GameManager gm, int i)
        {
            var items = SlotItems(gm.Run);
            if (i < 0 || i >= items.Count) return;
            if (items[i] == ItemIds.NavOutpostFlag)
            {
                if (gm.UseOutpostFlag()) Game2DSfx.Play("ui_confirm"); else Game2DSfx.Play("ui_click", 0.4f);
                _hash = int.MinValue;
            }
            else Game2DSfx.Play("ui_click", 0.4f);
        }

        private void RedrawRight(GameManager gm, FreeMapSim sim, RunState run)
        {
            if (_right == null) return;
            Ensure(ref _tr, _right, RightR);
            var p = new KitPix(RightR.width, RightR.height);
            p.HelpChip(new RectInt(RightHelpR.x - RightR.x, RightHelpR.y - RightR.y, RightHelpR.width, RightHelpR.height), _hoverRightHelp);
            for (int i = 0; i < Btns; i++)
            {
                var r = BtnRect(i); int y = r.y - RightR.y;
                bool on = BtnEnabled(gm, sim, run, i), hv = i == _hoverBtn, pr = i == _pressBtn && Time.unscaledTime < _pressUntil;
                if (pr) p.PlateB(0, y, RightR.width, BtnH, Game2DKit.Dark, Game2DKit.Amber, Game2DKit.PlateLo); else p.PlateB(new RectInt(0, y, RightR.width, BtnH), false, hv && on, !on);
                int ty = y + (BtnH - Game2DJpFont.Cell + 1) / 2;
                p.Text(BtnNames[i], 6, ty, on ? Game2DKit.Ink : Game2DKit.Faint);
            }
            var items = SlotItems(run);
            int count = Mathf.Min(MaxSlots, items.Count);
            for (int i = 0; i < count; i++)
            {
                var r = SlotRect(i); int x = r.x - RightR.x, y = r.y - RightR.y;
                string id = items[i];
                bool ready = SlotReady(gm, sim, id), hv = i == _hoverSlot;
                string tag = id == ItemIds.NavOutpostFlag ? SlotKeyNames[i] : "自動";
                int tagY = y + (SlotSize - Game2DJpFont.Cell) / 2 + 1;
                p.TextR(tag, x - 2, tagY, hv ? Game2DKit.Ink : Game2DKit.Dim);
                p.PlateB(new RectInt(x, y, SlotSize, SlotSize), false, hv, !ready && !hv);
                var icon = Game2DKit.ItemIcon(id);      // 品のアイコン (16×16・所持品の枠と同じ絵)
                if (icon != null && icon.px != null) p.Sprite(icon, x + (SlotSize - 16) / 2, y + (SlotSize - 16) / 2, 16, 16);
                else p.TextC(id.Substring(id.Length - 1), new RectInt(x, y, SlotSize, SlotSize), ready ? Game2DKit.Ink : Game2DKit.Faint);      // 絵が無い時だけ名前の最後の 1 字
                if (ready)
                {
                    // K5b 右下角スタッド ([16..19, 16..19]) を避けた内側 [13..14, 13..14] に 1px 黒縁付き 2×2 琥珀ドット
                    p.Rect(x + SlotSize - 8, y + SlotSize - 8, 4, 4, Game2DKit.PlateEdge);
                    p.Rect(x + SlotSize - 7, y + SlotSize - 7, 2, 2, Game2DKit.Amber);
                }
            }
            p.Apply(_tr);
        }

        /// <summary>右列ボタン・航行枠のホバー説明を、該当ボタンのすぐ左にアンカー描画する (A-15)。</summary>
        private void RedrawBtnTip(GameManager gm, FreeMapSim sim, RunState run)
        {
            if (_btnTip == null && _top != null) { _btnTip = Make("btn_tip", TipR); _btnTip.gameObject.SetActive(false); }
            if (_btnTip == null) return;
            string line = null;
            int y = 0;
            if (sim != null && _hoverBtn >= 0 && _hoverBtn < Btns)
            {
                line = BtnHint(sim, run, _hoverBtn);
                y = BtnRect(_hoverBtn).y - TipR.y + (BtnH - MsgH) / 2;
            }
            else if (sim != null && _hoverSlot >= 0)
            {
                line = SlotHint(gm, sim, run, _hoverSlot);
                y = SlotRect(_hoverSlot).y - TipR.y + (SlotSize - MsgH) / 2;
            }
            if (string.IsNullOrEmpty(line))
            {
                _btnTip.gameObject.SetActive(false);
                return;
            }
            _btnTip.gameObject.SetActive(true);
            Ensure(ref _tTip, _btnTip, TipR);
            var p = new KitPix(TipR.width, TipR.height);
            line = Game2DJpFont.Clip(line, TipR.width - 16);
            int mw = Game2DJpFont.Width(line) + 14;
            int mx = Mathf.Max(0, TipR.width - mw);
            y = Mathf.Clamp(y, 0, TipR.height - MsgH);
            p.PlateB(mx, y, mw, MsgH, Game2DKit.Off, Game2DKit.K5bGoldMid, Game2DKit.PlateLo);
            p.Text(line, mx + 7, y + (MsgH - Game2DJpFont.Cell + 1) / 2, Game2DKit.Ink);
            p.Apply(_tTip);
        }

        // ── 下の帯: HP と物資 ──
        //   HP は戦闘の画面の左下と同じ規則 (数 = 骨色・棒 = 黒い縁 + 暗い地 + 緑・上の 1 行は明るい緑)。 物資は同じ形の棒を右に並べ、 行き先の見込みの分を点滅させて数の横に −N。

        private static readonly Color32 BarEdge = new Color32(10, 8, 10, 255), BarEmpty = new Color32(38, 30, 30, 255), Bone = new Color32(242, 236, 216, 255),
            HpC = new Color32(104, 170, 108, 255), HpHi = new Color32(160, 214, 160, 255), HeartC = new Color32(228, 88, 64, 255), SupC = new Color32(0xd8, 0xa8, 0x2c, 255), SupHi = new Color32(0xf0, 0xc9, 0x3c, 255);
        /// <summary>下の帯の地 (neon の配置 §A-1 の暗い平たい帯 #15171C)。</summary>
        private const int BarW = BattleLcdLayout.MBarX1 - BattleLcdLayout.MBarX0, PlateW = BarW + 11, SupX = PlateW + 4;

        private void RedrawBottom(FreeMapSim sim, RunState run, float preFrac, bool blinkOn)
        {
            if (_bottom == null) return;
            Ensure(ref _tb, _bottom, BottomR);
            var p = new KitPix(BottomR.width, BottomR.height);
            if (run == null) { p.Apply(_tb); return; }
            // 戦闘の左下と同じ板 2 枚 (K5b 28px 高さに合わせて ny=4, by=18・HP バーは戦闘と同じ v15 透明感液体 + ラストスタンド発光切り口)
            const int ny = 4, by = 18, bh = 6;
            bool lastStand = LastStand.IsActive(run);
            p.PlateB(new RectInt(0, 0, PlateW, BottomR.height), lastStand); p.PlateB(new RectInt(SupX, 0, PlateW, BottomR.height));
            int max = Mathf.Max(1, run.playerMaxHP), hp = Mathf.Clamp(run.playerHP, 0, max);
            var heart = Game2DKit.HeartIcon(lastStand);
            int numX;
            if (heart != null)
            {
                p.Sprite(heart, 4, ny + 1, heart.w, heart.h);
                numX = 4 + heart.w + 1;
            }
            else
            {
                p.Bits(HeartPx, 5, ny + 3, lastStand ? Game2DKit.Gold : HeartC);
                numX = 13;
            }
            int hpT = VitT(_vHp), hpD = _vHp.shown - _vHp.from;
            int hx = numX + p_Text(p, Mathf.Clamp(VitNow(_vHp), 0, max).ToString(), numX, ny, hpT < 16 ? (hpD < 0 ? Game2DKit.Red : Game2DKit.Green) : (lastStand ? Game2DKit.Gold : Bone)); p.Text("/" + max, hx, ny, Game2DKit.Dim);
            int effW = lastStand ? (BarW + 1) / 2 : (BarW + 1);
            p.Rect(4, by - 1, effW + 2, bh + 2, BarEdge);
            Battle.Game2DLiquidHpBar.DrawSmall1x(p, 5, by, effW, bh, hp / (float)max, lastStand, Time.unscaledTime);
            int he = 5 + Mathf.RoundToInt((effW - 1) * Mathf.Clamp01(hp / (float)max));
            if (_vHp.on && hpD < 0)      // 減った分は白と赤で残り、 10 コマ目から縮む
            {
                int lagHp = Mathf.Max(hp, Mathf.Min(_vHp.from, max) - Mathf.Max(0, hpT - 10) * Mathf.Max(1, (-hpD + 5) / 6)), le = 5 + Mathf.RoundToInt((effW - 1) * lagHp / (float)max);
                if (le > he) p.Rect(he + (hp > 0 ? 1 : 0), by, le - he, bh, hpT % 2 == 0 ? Game2DKit.Ivory : Game2DKit.Red);
            }
            if (lastStand) Battle.Game2DLiquidHpBar.DrawLastStandSeam1x(p, 5 + effW, by, bh, Time.unscaledTime);
            if (_vHp.on) VitDelta(p, _vHp, PlateW - 5, ny + 3, Game2DKit.Green, Game2DKit.Red);
            int cap = Mathf.Max(1, run.provisionCap), sup = Mathf.Clamp(run.provision, 0, cap);
            int sx = SupX + 5 + p_Text(p, "物資", SupX + 5, ny, Game2DKit.Dim) + 4;
            int supT = VitT(_vSup);
            string sn = Mathf.Clamp(VitNow(_vSup), 0, cap).ToString(); sx += p_Text(p, sn, sx, ny, supT < 10 ? SupC : Bone);
            Battle.Game2DLiquidHpBar.DrawSupplyLiquidBar1x(p, SupX + 5, by, BarW + 1, bh, sup / (float)cap, cap, preFrac, blinkOn, Time.unscaledTime);
            int e = SupX + 5 + Mathf.RoundToInt(BarW * Mathf.Clamp01(sup / (float)cap));
            string preText = sim != null && _view != null ? _view.SupplyPreviewText : null;
            if (!string.IsNullOrEmpty(preText)) p.Text(preText, sx + 3, ny, Game2DKit.Red);
            else if (_vSup.on)
            {
                if (_vSup.shown < _vSup.from && supT < 6 && supT % 2 == 0) { int oe = SupX + 5 + Mathf.RoundToInt(BarW * Mathf.Min(_vSup.from, cap) / (float)cap); if (oe > e) p.Rect(e + (sup > 0 ? 1 : 0), by, oe - e, bh, Game2DKit.Ivory); }
                VitDelta(p, _vSup, SupX + PlateW - 5, ny + 3, SupC, SupC);
            }
            p.Apply(_tb);
        }

        /// <summary>戦闘の画面の左下と同じ棒 (黒い縁・暗い地・中身・上の 1 行は明るい色)。 中身の右端の x を返す (空なら x)。</summary>
        private static int Bar(KitPix p, int x, int y, float frac, Color32 fill, Color32 hi)
        {
            p.Rect(x - 1, y - 1, BarW + 3, 7, BarEdge); p.Rect(x, y, BarW + 1, 5, BarEmpty);
            int e = x + Mathf.RoundToInt(BarW * Mathf.Clamp01(frac));
            if (e > x) { p.Rect(x, y, e - x + 1, 5, fill); p.Rect(x, y, e - x + 1, 1, hi); }
            return e;
        }

        // ── 終点進入の確認 (issue #59・gui-needed.md #19) ──
        //   序層 (深さ 0・古い倉庫) は一本道かつ終点が〈古い宝箱〉のため確認を省く。
        //   第 1〜4 層は共通の板モーダルで「層の主の前」を確認し、第 5 層終端 (深さ 7・ヴェスカ直前) は
        //   枠なしの全画面星十字確認画面 (<see cref="Game2DVescaConfirmView"/>) で確かめる。

        /// <summary>終点ノードへ踏み出す際の確認UI種別。</summary>
        public enum ExitConfirmKind
        {
            Skip,
            NormalBoss,
            Vesca,
        }

        /// <summary>層の深さから進入確認の分岐種別を返す（純関数・単体テスト対象）。</summary>
        public static ExitConfirmKind ClassifyExitConfirm(int depth)
        {
            if (FloorPlan.IsFarm(depth)) return ExitConfirmKind.Skip;
            if (depth >= FloorPlan.LastFloor) return ExitConfirmKind.Vesca;
            return ExitConfirmKind.NormalBoss;
        }

        /// <summary>通常層（第 1〜4 層）の共通ボス進入確認モーダル定義を組み立てる。</summary>
        public static ScreenDef BuildNormalExitDef(int hp, int maxHp, int provision, int provisionCap,
            System.Action onGo, System.Action onCancel)
        {
            var d = new ScreenDef
            {
                id = "exit_jp",
                jp = true,
                plate = true,
                w = 340,
                title = "層の主の前",
                sub = "HP " + hp + "/" + maxHp + "  物資 " + provision + "/" + provisionCap,
                body = "この先は退路のないボス戦になる。\n未探索のマスへは二度と戻れない。",
                bodyLines = 3,
            };
            d.buttons.Add(new ModalBtn { label = "挑む", action = "go", primary = true });
            d.buttons.Add(new ModalBtn { label = "戻る", action = "close" });
            d.onAction = (a, _) =>
            {
                if (a == "go") onGo?.Invoke();
                else onCancel?.Invoke();
            };
            return d;
        }

        /// <summary>第 5 層終端（ヴェスカ直前）の固有確認画面定義を組み立てる。</summary>
        public static ScreenDef BuildVescaExitDef(int hp, int maxHp,
            System.Action onGo, System.Action onCancel)
        {
            var view = new Game2DVescaConfirmView
            {
                playerHp = hp,
                playerMaxHp = maxHp,
                onConfirm = onGo,
                onCancel = onCancel,
            };
            return new ScreenDef
            {
                id = "exit_vesca_jp",
                jp = true,
                bare = true,
                openPitch = 0.72f,
                w = Game2DLayout.Width,
                h = Game2DLayout.Height,
                canvas = view,
                onAction = (_, __) => { },
            };
        }

        /// <summary>終点への 1 歩を確かめる窓を出す。 出したら true (呼んだ側は動かない)。 序層・窓が無い・BOT が動かしている時は false (そのまま動いてよい)。</summary>
        public static bool ConfirmExit(GameManager gm, string nodeId, TileType goalType)
        {
            var me = _instance;
            if (me == null || me.modal == null || gm == null || gm.Run == null || GameHooks.BotDriving || Game2DModal.Active) return false;
            var run = gm.Run;
            var kind = ClassifyExitConfirm(run.Depth);
            if (kind == ExitConfirmKind.Skip) return false;

            ScreenDef d = kind == ExitConfirmKind.Vesca
                ? BuildVescaExitDef(run.playerHP, run.playerMaxHP,
                    onGo: () => { me.modal.CloseNow(); gm.MoveStep(nodeId); },
                    onCancel: () => me.modal.Close())
                : BuildNormalExitDef(run.playerHP, run.playerMaxHP, run.provision, run.provisionCap,
                    onGo: () => { me.modal.CloseNow(); gm.MoveStep(nodeId); },
                    onCancel: () => me.modal.Close());
            me.modal.Open(d);
            return true;
        }

        // ── 持ち物の画面 (航行中・2026-11-13 に升目の画面へ置き換え) ──
        //   持っている物を全部、 種類ごとの見出しの下にアイコンの升目で並べる (InventoryGridView)。 升目に乗せると吹き出し (品名 + 効果の説明文)、
        //   押すとフォーカスして右の欄に詳細 (フレーバー文まで)。 消耗品にフォーカスしている時だけ [使う] (回復はその場で・シールドや油は次の戦闘の開幕へ・囮罠はこの点に置く)。
        //   [ステータス] で今までのステータスの頁へ。 見るだけ ── 使う以外は状態を書かない。 BOT が動かしている間は開かない (開いていたら閉じる)。
        //   開いている間は GameManager のキー (Space で待つ・F・L・数字で動く) を止める (SyncInventoryInput)。

        private InventoryGridView _grid;
        private StatusBookView _statusBook;
        private TerminalDeckView _deckView;
        private bool _invLocked; private int _invShownFrame = -1;
        /// <summary>戦闘の画面から開いた: 消耗品の [使う] は戦闘の口 (<see cref="Battle.BattleWindows.UseFromBag"/>) を通す。</summary>
        private bool _invBattle;
        /// <summary>判断モーダル・イベント中から閲覧専用で開いた: [使う] を隠し、閉じたら元画面へ戻す。</summary>
        private bool _invReadOnly;
        private System.Action _invOnClose;

        /// <summary>持ち物・ステータス見開き本の画面が開いているか。</summary>
        public static bool IsInventoryShown => _instance != null && _instance.InventoryShown;

        /// <summary>戦闘の画面 (<see cref="Game2DBattleLcd"/> の [持ち物]・キー I) から持ち物の画面を開く。 開いたら true。
        /// 戦闘の進行・乱数・判断待ちには触らない ── 窓が出ている間は戦闘の画面と <see cref="Battle.Game2DBattleSim"/> が窓を見て止まり、
        /// GameManager のキーは <see cref="SyncInventoryInput"/> が止める (地図と同じ作り)。 BOT が動かしている間は開かない。</summary>
        public static bool OpenInventoryInBattle(GameManager gm)
        {
            var me = _instance;
            if (me == null || gm == null || gm.CurrentPhase != GameManager.GamePhase.Combat) return false;
            if (Battle.Game2DParryOverlay.Active || CombatSystem.CombatManager.Instance?.PendingDecision?.kind == CombatSystem.TurnPauseKind.LethalParry) return false;
            return me.OpenInventory(gm, battle: true, readOnly: false, onClose: null);
        }

        /// <summary>戦闘の画面の左上ステータスボタンまたはキー C から見開き本ステータス画面を開く。</summary>
        public static bool OpenStatusInBattle(GameManager gm, int startTab = 0)
        {
            var me = _instance;
            if (me == null || gm == null || gm.CurrentPhase != GameManager.GamePhase.Combat) return false;
            if (Battle.Game2DParryOverlay.Active || CombatSystem.CombatManager.Instance?.PendingDecision?.kind == CombatSystem.TurnPauseKind.LethalParry) return false;
            return me.OpenStatus(gm, battle: true, readOnly: false, onClose: null, startTab: startTab);
        }

        /// <summary>ショップ・休憩・〈門〉・秘宝/賽選択・イベントの左上バッグから閲覧専用で持ち物を開く。閉じたら onClose で元画面へ復帰する。</summary>
        public static bool OpenInventoryReadOnly(GameManager gm, System.Action onClose)
        {
            var me = _instance;
            if (me == null || gm == null || gm.Run == null || GameHooks.BotDriving) return false;
            return me.OpenInventory(gm, battle: false, readOnly: true, onClose: onClose);
        }

        /// <summary>ショップ・休憩・〈門〉・秘宝/賽選択・イベントの左上ステータスボタンまたは C キーから見開き本ステータス画面を開く。</summary>
        public static bool OpenStatusReadOnly(GameManager gm, System.Action onClose, int startTab = 0)
        {
            var me = _instance;
            if (me == null || gm == null || gm.Run == null || GameHooks.BotDriving) return false;
            return me.OpenStatus(gm, battle: false, readOnly: true, onClose: onClose, startTab: startTab);
        }

        private bool OpenStatus(GameManager gm, bool battle = false, bool readOnly = false, System.Action onClose = null, int startTab = 0)
        {
            if (modal == null || gm == null || gm.Run == null || GameHooks.BotDriving) return false;
            _invBattle = battle;
            _invReadOnly = readOnly;
            _invOnClose = onClose;
            if (_statusBook == null)
                _statusBook = new StatusBookView { onClose = CloseInventory };
            else
                _statusBook.onClose = CloseInventory;
            _statusBook.ResetView(startTab);
            var def = StatusBookScreen();
            if ((readOnly || InventoryShown) && modal.IsOpen) modal.Replace(def);
            else modal.Open(def);
            return true;
        }

        private ScreenDef StatusBookScreen()
            => new ScreenDef { id = "status_book", jp = true, bare = true, w = Game2DLayout.Width, h = Game2DLayout.Height, canvas = _statusBook };

        private bool OpenInventory(GameManager gm, bool battle = false, bool readOnly = false, System.Action onClose = null)
        {
            if (modal == null || gm.Run == null || GameHooks.BotDriving) return false;
            _invBattle = battle;
            _invReadOnly = readOnly;
            _invOnClose = onClose;
            _invTab = 0; _invPage = 0;
            if (_grid == null)
                _grid = new InventoryGridView { onClose = CloseInventory, onButtonAction = a => HandleInventoryAction(GameManager.Instance, a) };
            else
            {
                _grid.onClose = CloseInventory;
                _grid.onButtonAction = a => HandleInventoryAction(GameManager.Instance, a);
            }
            _grid.ResetView(playAnim: true);
            if ((readOnly || InventoryShown) && modal.IsOpen) modal.Replace(Inventory(gm));
            else modal.Open(Inventory(gm));
            return true;
        }

        private void CloseInventory()
        {
            var cb = _invOnClose;
            _invOnClose = null;
            _invReadOnly = false;
            if (cb != null) cb();
            else modal?.Close();
        }

        /// <summary>持ち物・山札・ステータス見開き本のいずれかが出ているか。</summary>
        private bool InventoryShown => modal != null && modal.IsOpen && modal.Current != null
                                       && ((_grid != null && modal.Current.canvas == _grid)
                                           || (_statusBook != null && modal.Current.canvas == _statusBook)
                                           || (_deckView != null && modal.Current.canvas == _deckView)
                                           || modal.Current.id == "status_jp"
                                           || modal.Current.id == "deck_jp");

        /// <summary>出ている間は GameManager のキーを止める。 BOT が動き出した・致死パリィ開始時は閉じる。</summary>
        private void SyncInventoryInput()
        {
            bool shown = InventoryShown;
            bool parry = Battle.Game2DParryOverlay.Active || CombatSystem.CombatManager.Instance?.PendingDecision?.kind == CombatSystem.TurnPauseKind.LethalParry;
            if (shown && (GameHooks.BotDriving || parry)) { CloseInventory(); shown = false; }
            if (shown)
            {
                if (!_invLocked) { Game2DModal.LockScreenInput(this); _invLocked = true; }
                _invShownFrame = Time.frameCount;
                bool isBook = _statusBook != null && modal.Current.canvas == _statusBook;
                if (!Game2DTutorial.Blocking && Input.GetKeyDown(KeyCode.I))
                {
                    Game2DSfx.Play("ui_click");
                    if (isBook) OpenInventory(GameManager.Instance, _invBattle, _invReadOnly, _invOnClose);
                    else CloseInventory();
                    return;
                }
                if (!isBook && !Game2DTutorial.Blocking && Input.GetKeyDown(KeyCode.C))
                {
                    Game2DSfx.Play("ui_click");
                    OpenStatus(GameManager.Instance, _invBattle, _invReadOnly, _invOnClose);
                    return;
                }
                // 旧ステータス頁の Esc は升目へ戻る (升目・見開き本・山札ビューの Esc は各キャンバスが処理)
                if (modal.Current.id == "status_jp" && !Game2DTutorial.Blocking && Input.GetKeyDown(KeyCode.Escape))
                {
                    _invTab = 0; _invPage = 0;
                    modal.Replace(Inventory(GameManager.Instance));
                }
            }
            else if (_invLocked && Time.frameCount > _invShownFrame + 1)      // 閉じた次のフレームまで止め続ける (閉じた時の Esc・Space が GameManager に届かない)
            {
                _invLocked = false;
                _invReadOnly = false;
                _invOnClose = null;
                Game2DModal.UnlockScreenInput(this);
            }
        }

        private static string InventorySubLine(RunState run)
            => "HP " + run.playerHP + "/" + run.playerMaxHP + "  物資 " + run.provision + "  所持金 " + run.coins + "G  素材 " + run.weaponMaterials;

        private ScreenDef Inventory(GameManager gm)
        {
            if (_invTab == 1) return DeckView(gm);
            if (_invTab == 2)
            {
                if (_statusBook == null) _statusBook = new StatusBookView { onClose = CloseInventory };
                return StatusBookScreen();
            }
            var run = gm.Run;
            var cards = ItemCards.Collect(run);
            if (_invBattle)      // 戦闘中: 使えない理由は戦闘の口が決める。 〈シュヴァリエのレイピア〉(秘宝) も [使う] で切り替える
            {
                var bw = Game2DBattleLcd.Instance?.Windows;
                foreach (var sec in cards) foreach (var c in sec)
                {
                    if (c.key == ItemIds.ChevalierRapier) c.usable = true;
                    if (c.usable) c.block = bw != null ? bw.BagBlock(run, c.key) : "今は使えない";
                }
            }
            _grid.SetItems(cards);
            int deckN = run.terminalDeck != null ? run.terminalDeck.Count : 0;
            _grid.SetHudStatus(run.playerHP, run.playerMaxHP, run.provision, run.provisionCap, run.coins, run.weaponMaterials, deckN, _invReadOnly);
            var d = new ScreenDef { id = "inventory_grid", jp = true, bare = true, openPitch = 1.08f, w = Game2DLayout.Width, h = Game2DLayout.Height, canvas = _grid };
            d.onAction = (a, _) => HandleInventoryAction(gm, a);
            return d;
        }

        private void HandleInventoryAction(GameManager gm, string a)
        {
            if (gm == null || gm.Run == null) return;
            var run = gm.Run;
            switch (a)
            {
                case "close": CloseInventory(); return;
                case "deck": _invTab = 1; _invPage = 0; break;
                case "tab": OpenStatus(gm, _invBattle, _invReadOnly, _invOnClose); return;
                case "use":
                {
                    var c = _grid.Focused;
                    if (_invReadOnly || c == null || !c.usable) return;
                    if (_invBattle)
                    {
                        var bw = Game2DBattleLcd.Instance?.Windows;
                        string toast = null; bool replaced = false;
                        string err = bw == null ? "今は使えない" : bw.UseFromBag(c.key, out toast, out replaced);
                        if (err != null) { modal.ShowError(err); return; }
                        if (replaced) return;      // 写す札を選ぶ窓に替わった
                        Game2DSfx.PlayConsumable(c.key); modal.ShowToast(toast);
                        break;
                    }
                    string why = Consumables.BlockReason(run, c.key);
                    if (why != null) { modal.ShowError(why); return; }
                    if (Consumables.Use(run, c.key)) { Game2DSfx.PlayConsumable(c.key); modal.ShowToast("使った"); }
                    else { modal.ShowError("今は使えない"); return; }
                    break;
                }
            }
            modal.Replace(Inventory(gm));
        }

        // ── 山札の頁 (持ち物窓からいつでも確認できる読み取り専用カード一覧・TerminalDeckView 統一) ──

        private ScreenDef DeckView(GameManager gm)
        {
            if (_deckView == null) _deckView = new TerminalDeckView();
            _deckView.ResetView();
            _deckView.Configure(gm.Run, TerminalDeckView.Mode.View, cost: 0, backdropName: null);
            _deckView.onBack = () =>
            {
                _invTab = 0;
                _invPage = 0;
                modal.Replace(Inventory(gm));
            };
            return new ScreenDef
            {
                id = "deck_jp",
                jp = true,
                bare = true,
                w = TerminalDeckView.W,
                h = TerminalDeckView.H,
                canvas = _deckView,
                onAction = (_, __) => { },      // Esc は TerminalDeckView 自身が受ける
            };
        }

        // ── ステータスの頁: 会心率・攻撃 (武器)・会心倍率・与ダメ・防御・貫通と、 受けている挑戦カード (2026-11-09) ──
        //   HP と シールドは計器に出ているので載せない。 戦闘の外では、 直近の戦闘で読んだ値 (CombatManager.PreviewHudStats)。

        private ScreenDef Status(GameManager gm)
        {
            var run = gm.Run;
            var cm = CombatSystem.CombatManager.Instance;
            var hs = cm != null ? cm.PreviewHudStats() : default;
            bool inBattle = gm.CurrentPhase == GameManager.GamePhase.Combat;
            var weapon = ItemSystem.ItemDatabase.Instance?.GetItem(run.equippedWeaponId);
            int deckN = run.terminalDeck != null ? run.terminalDeck.Count : 0;
            var d = new ScreenDef { id = "status_jp", jp = true, plate = true, w = 460, cols = 1, rowH = Game2DModal.ChallengeRowH,
                title = "ステータス",
                sub = (inBattle ? "この戦闘" : "直近の戦闘") + "  " + InventorySubLine(run) };
            string wname = weapon != null && !string.IsNullOrEmpty(weapon.displayName) ? weapon.displayName : "なし";
            // まだ一度も戦闘の文脈が無い時は数字を出さない (0% や ×0.0 は間違った値に見える)
            bool known = ItemSystem.PassiveSkills.PassiveSkillManager.Instance?.Context != null;
            d.body = known
                ? "武器 " + wname + "  攻撃 " + hs.attack + "  会心率 " + Mathf.RoundToInt(hs.critRate * 100f) + "%  会心倍率 ×" + hs.critMul.ToString("0.0")
                  + "\n与ダメ " + (hs.outgoingPct >= 0 ? "+" : "") + hs.outgoingPct + "%  防御 " + hs.defense + "  貫通 " + hs.pen
                  + (hs.toilCutPct > 0 ? "  〈" + EventSystem.TimedEffects.BattleBoonRule.ToilName + "〉与ダメ −" + hs.toilCutPct + "%" : "")   // 〈徒労〉の戦闘のデバフ (2026-11-14)
                : "武器 " + wname + "  攻撃 ―  会心率 ―  会心倍率 ―\n与ダメ ―  防御 ―  貫通 ―  (戦闘に入ると出る)";
            d.bodyLines = 2;
            int pages = 1;
            if (run.challengePicks.Count > 0)
            {
                const int perPage = 3;   // 2 段の行が窓に収まる数
                pages = (run.challengePicks.Count + perPage - 1) / perPage; _invPage = Mathf.Clamp(_invPage, 0, pages - 1);
                for (int i = _invPage * perPage; i < Mathf.Min(run.challengePicks.Count, (_invPage + 1) * perPage); i++)
                {
                    MetaProgression.ChallengeCards.Split(run.challengePicks[i], out var deb, out var buf);
                    int tier = deb?.tier ?? buf?.tier ?? 1;
                    if (deb == null && buf == null) continue;   // 廃止したカードの古いセーブ (知らない id) は出さない
                    d.Items.Add(Game2DPhaseScreens.SinOrCardItem(Mathf.Clamp(tier, 1, 4), deb, buf));
                }
                d.footer = "受けている挑戦カード " + run.challengePicks.Count + " 枚 (同じ種類はランで 1 度だけ)";
            }
            else d.footer = "挑戦カードはまだ受けていない";
            d.buttons.Add(new ModalBtn { label = "持ち物へ", action = "tab", primary = true });
            d.buttons.Add(new ModalBtn { label = "山札 " + deckN + "枚", action = "deck" });
            if (pages > 1) d.buttons.Add(new ModalBtn { label = "次の頁 " + (_invPage + 1) + "/" + pages, action = "page" });
            d.buttons.Add(new ModalBtn { label = "閉じる", action = "close" });
            d.onAction = (a, sel) =>
            {
                if (a == "close") { CloseInventory(); return; }
                if (a == "tab") { _invTab = 0; _invPage = 0; }
                if (a == "deck") { _invTab = 1; _invPage = 0; }
                if (a == "page") _invPage = (_invPage + 1) % pages;
                modal.Replace(Inventory(gm));
            };
            return d;
        }

        private static void Ensure(ref Texture2D tex, RectTransform rt, RectInt r)
        {
            if (rt != null) rt.sizeDelta = new Vector2(r.width, r.height);      // シーンに保存された大きさが古くても、 絵の大きさに合わせる (引き延ばし防止)
            if (tex != null || rt == null) return;
            tex = new Texture2D(r.width, r.height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Game2DNavExtras" };
            var ri = rt.GetComponent<RawImage>(); if (ri != null) { ri.texture = tex; ri.enabled = true; }
        }

        private static readonly string[] WeatherIcons = { "still", "fog", "still", "sand", "snow", "hail", "crumble", "sink" };      // WeatherKind: None, Fog, (2 = 旧 沈む静寂・空き), Sand, Snow, Hail, Crumble, Sink
        private static readonly string[] WeatherNames = { "凪", "霧", "静寂", "砂", "雪", "雹", "崩れ", "沈み" };

        /// <summary>共通の左上バッグアイコン (22×22)。マップ・判断モーダル・イベントで同一描画する。</summary>
        public static void DrawBagButton(KitPix p, int x, int y, bool hover)
        {
            p.PlateB(new RectInt(x, y, 22, 22), false, hover);
            p.AnyIcon("bag", x + 3, y + 3, 16, Game2DKit.Ink);
        }

        /// <summary>共通の左上ステータスアイコン (22×22・I-3 冒険者)。鞄の直下 (〈門〉のみ右横) に同一描画する。</summary>
        public static void DrawStatusButton(KitPix p, int x, int y, bool hover)
        {
            p.PlateB(new RectInt(x, y, 22, 22), false, hover);
            p.AnyIcon("status", x + 3, y + 3, 16, Game2DKit.Ink);
        }

        /// <summary>左上のボタン列: 上 = 持ち物 (鞄) / 下 = ステータス (冒険者・見開き本)。</summary>
        private void RedrawLeft()
        {
            Ensure(ref _tl, _left, LeftR);
            var p = new KitPix(LeftR.width, LeftR.height);
            DrawBagButton(p, 0, 0, _hoverBag);
            DrawStatusButton(p, 0, 26, _hoverStatus);
            p.Apply(_tl);
        }
    }
}
