using System.Collections.Generic;
using GameLoop;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 設定の画面 (#85・<b>仮置き</b>・2026-11-11・docs/design/gui-needed.md #41)。 共通の板のモーダルに、 値ごとのスライダーを並べる。
    /// 頁: 画面 (明るさ・走査線・湾曲・色収差・ビネット・ノイズ・ブルーム・行間・字間) / 音 (メイン・BGM・SE) / その他 (パリィ・手引きを読む・自動手引きリセット・中断セーブ)。
    /// 値の置き場・範囲・既定は <see cref="GameSettings"/>、 効かせるのは <see cref="Game2DSettingsApply"/>。 動かすとその場で効き、 閉じる時に保存する (次の起動でも効く)。
    /// <para>開き方: Esc (タイトル・航行・戦闘で、 ほかの窓が出ていない時) かタイトルの「SETTINGS」。 もう一度 Esc か「閉じる」で閉じる。
    /// 操作: バーを押す・引く / 選んだ行を [−] [+] か ← → (Shift で 10 ずつ)。</para>
    /// <para>[手引きを読む] で全節の辞書画面を開き、 [もう一度見る] で自動手引き (<see cref="Game2DTutorial"/>) の見た印を全部消す。</para>
    /// </summary>
    public class Game2DSettingsPanel : MonoBehaviour
    {
        public Game2DModal modal;

        private static readonly GameSettings.Key[] ScreenKeys = { GameSettings.Key.Bright, GameSettings.Key.Scan, GameSettings.Key.Curve, GameSettings.Key.Chroma, GameSettings.Key.Vignette, GameSettings.Key.Noise,
                                                                  GameSettings.Key.Bloom, GameSettings.Key.LineGap, GameSettings.Key.CharGap };      // ブルーム (2026-11-17)・行間・字間 (2026-11-16)
        private static readonly GameSettings.Key[] SoundKeys = { GameSettings.Key.Master, GameSettings.Key.Bgm, GameSettings.Key.Se };

        private static Game2DSettingsPanel _inst;
        private ScreenDef _def;
        private int _page;
        private bool _handbookOpen;
        private readonly HandbookCanvas _handbook = new HandbookCanvas();
        private bool _lockedInput, _lockedScreen;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            if (_inst != null) { SpriteButton.UnlockInput(_inst); Game2DModal.UnlockScreenInput(_inst); }
            _inst = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Attach()
        {
            var m = FindObjectOfType<Game2DModal>();
            if (m != null && m.GetComponent<Game2DSettingsPanel>() == null) m.gameObject.AddComponent<Game2DSettingsPanel>().modal = m;
        }

        private void Awake() { _inst = this; GameHooks.ManualParrySetting = GameSettings.ManualParry; }
        private void OnDisable() { Unlock(); }
        private void OnDestroy() { Unlock(); if (_inst == this) _inst = null; }

        /// <summary>この画面が窓を使っているか。</summary>
        public bool IsShown => modal != null && _def != null && modal.IsOpen && modal.Current == _def;

        private static bool CanOpenNow()
        {
            if (Application.isBatchMode || GameHooks.BotDriving || Game2DLoadingScreen.Blocking || Game2DBoot.Busy
                || ClassSelect.ClassSelectView.IsOpen || ClassSelect.ClassSelectView.BlocksSettings
                || Battle.Game2DParryOverlay.Active
                || CombatSystem.CombatManager.Instance?.PendingDecision?.kind == CombatSystem.TurnPauseKind.LethalParry) return false;
            var gm = GameManager.Instance; if (gm == null) return true;
            var ph = gm.CurrentPhase;
            return ph == GameManager.GamePhase.Title || ph == GameManager.GamePhase.MapNavigation || ph == GameManager.GamePhase.Combat;
        }

        private void Update()
        {
            if (modal == null) return;
            // ほかの画面 (場面の画面など) が窓を取った: こちらは閉じた扱いにする
            if (_def != null && !IsShown) { _def = null; _handbookOpen = false; Unlock(); GameSettings.Save(); }
            bool esc = Input.GetKeyDown(KeyCode.Escape);
            if (IsShown)
            {
                if (esc)
                {
                    if (_handbookOpen) { _handbookOpen = false; Game2DSfx.Play("ui_close"); Rebuild(); return; }
                    Close(); return;
                }
                if (_handbookOpen) return;      // 手引き辞書表示中のキー入力は HandbookCanvas.Keys に任せる
                bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                if (Input.GetKeyDown(KeyCode.LeftArrow)) Step(modal.Selected, shift ? -10 : -1);
                else if (Input.GetKeyDown(KeyCode.RightArrow)) Step(modal.Selected, shift ? 10 : 1);
                return;
            }
            if (esc && !modal.IsOpen && !Game2DModal.Active && CanOpenNow()) Open();      // Active = 閉じる途中の窓も含む (同じ Esc で別の窓を閉じた直後に開かない)
        }

        private GameSettings.Key[] Keys => _page == 0 ? ScreenKeys : _page == 1 ? SoundKeys : new GameSettings.Key[0];

        /// <summary>項目の束 (画面の頁): 液晶の効果・文字。 明るさと音は束なし。</summary>
        private static string GroupOf(GameSettings.Key k)
            => k == GameSettings.Key.LineGap || k == GameSettings.Key.CharGap ? "文字"
             : k == GameSettings.Key.Scan || k == GameSettings.Key.Curve || k == GameSettings.Key.Chroma || k == GameSettings.Key.Vignette || k == GameSettings.Key.Noise || k == GameSettings.Key.Bloom ? "液晶の効果" : null;

        /// <summary>ホーム画面の「SETTINGS」から開く (2026-11-16・<see cref="TitleMenuLayout"/>)。 Esc と同じ窓・同じ条件 (<see cref="CanOpenNow"/>・ほかの窓が出ていない)。 開いたら true。</summary>
        public static bool OpenFromMenu()
        {
            var s = _inst;
            if (s == null || s.modal == null || s.IsShown) return s != null && s.IsShown;
            if (s.modal.IsOpen || Game2DModal.Active || !CanOpenNow()) return false;
            s.Open();
            return true;
        }

        private void Open()
        {
            _page = 0; _handbookOpen = false;
            var gm = GameManager.Instance;
            if (gm == null || gm.CurrentPhase == GameManager.GamePhase.Title) { SpriteButton.LockInput(this); _lockedInput = true; }      // 後ろのタイトルのボタンを押さない
            Game2DModal.LockScreenInput(this); _lockedScreen = true;
            _def = Build(); modal.Open(_def);
        }

        private void Close()
        {
            if (IsShown) modal.Close();
            _def = null; _handbookOpen = false; Unlock(); GameSettings.Save();
        }

        private void Unlock()
        {
            if (_lockedInput) { SpriteButton.UnlockInput(this); _lockedInput = false; }
            if (_lockedScreen) { Game2DModal.UnlockScreenInput(this); _lockedScreen = false; }
        }

        private void Step(int row, int delta)
        {
            if (_page == 2)
            {
                if (row != 0) return;
                SetParry(delta < 0);
                Rebuild();
                return;
            }
            var keys = Keys; if (row < 0 || row >= keys.Length) return;
            GameSettings.Set(keys[row], GameSettings.Get(keys[row]) + delta);
            GameHooks.ManualParrySetting = GameSettings.ManualParry;
            Game2DSfx.Play("ui_click");
            Rebuild();
        }

        private static void SetParry(bool manual)
        {
            int next = manual ? 1 : 0;
            if (GameSettings.Get(GameSettings.Key.Parry) == next) return;
            GameSettings.Set(GameSettings.Key.Parry, next);
            GameHooks.ManualParrySetting = GameSettings.ManualParry;
            Game2DSfx.Play("ui_click");
        }

        private void Rebuild() { _def = Build(); modal.Replace(_def); }

        private static string Effect(GameSettings.Key k)
        {
            int v = GameSettings.Get(k);
            if (k == GameSettings.Key.Parry) return v != 0 ? "手動" : "オート";
            if (k == GameSettings.Key.Master || k == GameSettings.Key.Bgm || k == GameSettings.Key.Se) return v >= 100 ? "最大" : "";
            if (k == GameSettings.Key.Bright) return v == 50 ? "標準" : "標準の ×" + GameSettings.Brightness.ToString("0.00");
            if (k == GameSettings.Key.LineGap || k == GameSettings.Key.CharGap) return v == GameSettings.Defs[(int)k].def ? "標準" : "+" + v + " dot";      // 標準 = 既定の値 (行間は 1・2026-11-17)
            if (v == 0) return "切";
            return v == 50 ? "標準" : "標準の ×" + GameSettings.FxScale(k).ToString("0.00");
        }

        private ScreenDef Build()
        {
            if (_handbookOpen) return BuildHandbook();
            var keys = Keys;
            // 板の窓 (2026-12-07): 行き先は上の札 (画面・音・その他)・項目は束ねる・増減は選んだ行の溝の両端に付く。 高さは 3 頁とも同じ (札を替えても窓が動かない)
            var d = new ScreenDef
            {
                id = "settings_panel", jp = true, w = 472, h = ModalJpMetrics.MaxH, cols = 1, rowH = _page == 2 ? 0 : 13, plate = true,
                sliders = _page != 2, sliderNoTicks = true, segments = _page == 2, sliderNameW = 120, segW = 112,
                topTabs = new[] { "画面", "音", "その他" }, topTabActs = new[] { "page0", "page1", "page2" }, topTab = _page,
            };
            // 中断セーブ (issue #84): 航行のマップで開いた時だけ。 押せない時 (選ぶものが残っている など) は押した時に理由を出す
            var gmNow = GameManager.Instance;
            bool canSuspendHere = gmNow != null && gmNow.CurrentPhase == GameManager.GamePhase.MapNavigation && gmNow.Run != null && gmNow.Run.isRunActive;
            d.head.Add(new HeadSeg
            {
                value = _page != 2
                    ? "動かすとすぐ効く。 閉じると保存する"
                    : canSuspendHere ? "操作・手引き・中断セーブ (閉じると保存)" : "操作・手引き (閉じると保存)",
                tone = Game2DKit.Dim,
            });
            foreach (var k in keys)
            {
                var def = GameSettings.Defs[(int)k]; int v = GameSettings.Get(k);
                d.Items.Add(new ModalItem { name = def.name, count = v, max = def.max, numText = v.ToString(), desc = def.desc + " (" + def.min + "〜" + def.max + "・既定 " + def.def + ")", effect = Effect(k), group = GroupOf(k) });
            }
            if (_page == 2)
            {
                bool manualParry = GameSettings.ManualParry;
                d.Items.Add(new ModalItem
                {
                    name = "パリィ",
                    segs = new[] { "手動", "オート" },
                    segOn = manualParry ? 0 : 1,
                    effect = manualParry ? "致死攻撃を手動タイミングで回避" : "致死攻撃を確率で自動回避",
                });
                d.Items.Add(new ModalItem { name = "手引き", segs = new[] { "手引きを読む" }, effect = "全節を目次から自由に読む" });
                d.Items.Add(new ModalItem { name = "自動手引き", segs = new[] { "もう一度見る" }, effect = "見た印を消す。 その場面でまた出る" });
                if (canSuspendHere) d.Items.Add(new ModalItem { name = "このラン", segs = new[] { "中断して終える" }, effect = "保存してタイトルへ戻る" });
            }
            else d.buttons.Add(new ModalBtn { label = "既定に戻す", action = "reset", left = true });
            d.buttons.Add(new ModalBtn { label = "閉じる", action = "close", primary = true });
            d.footer = _page != 2
                ? "バーを押す・引く / " + KeyGlyph.Left + KeyGlyph.Right + " で 1 ずつ (Shift で 10 ずつ) / " + KeyGlyph.Esc + " で閉じる"
                : KeyGlyph.Left + KeyGlyph.Right + " でパリィ切替 / " + KeyGlyph.Esc + " で閉じる";
            d.onAction = (a, sel) =>
            {
                switch (a)
                {
                    case "close": Close(); return;
                    case "seg" when sel == 0:
                        SetParry(Game2DModal.SegTarget == 0);
                        break;
                    case "seg" when sel == 1:
                        _handbookOpen = true;
                        _handbook.Reset();
                        Game2DSfx.Play("ui_open");
                        Rebuild();
                        return;
                    case "seg" when sel == 2: a = "tutorial"; break;
                    case "seg":
                    case "suspend":
                    {
                        var gm = GameManager.Instance;
                        if (gm == null) return;
                        if (!gm.SuspendAndReturnToTitle(out var why)) { modal.ShowError(why ?? "保存できない"); return; }
                        Close();
                        return;
                    }
                    case "dec": Step(sel, -1); return;
                    case "inc": Step(sel, 1); return;
                    case "slide":
                        if (sel >= 0 && sel < keys.Length) GameSettings.Set(keys[sel], Game2DModal.SlideTarget);
                        break;
                    case "page0": case "page1": case "page2": _page = a[4] - '0'; break;
                    case "reset":
                        foreach (var k in keys) GameSettings.Set(k, GameSettings.Defs[(int)k].def);
                        modal.ShowToast("この頁を既定に戻した");
                        break;
                }
                switch (a)
                {
                    case "tutorial":      // 手引き (issue #86) の見た印を全部消す ── 次にその場面へ来た時にまた出る
                        Game2DTutorial.ResetAll();
                        modal.ShowToast("手引きの見た印を消した (その場面でまた出る)");
                        break;
                }
                Rebuild();
            };
            return d;
        }

        private ScreenDef BuildHandbook()
        {
            var d = new ScreenDef
            {
                id = "settings_handbook", jp = true, w = 472, h = ModalJpMetrics.MaxH, plate = true,
                title = "手引き", sub = "全 " + Game2DTutorialText.All.Length + " 節",
                canvas = _handbook,
                footer = KeyGlyph.Up + KeyGlyph.Down + " 選択・スクロール  " + KeyGlyph.Left + KeyGlyph.Right + " 切替  " + KeyGlyph.Esc + " 設定へ戻る",
            };
            d.buttons.Add(new ModalBtn { label = "設定へ戻る", action = "back", left = true });
            d.buttons.Add(new ModalBtn { label = "閉じる", action = "close", primary = true });
            d.onAction = (a, _) =>
            {
                if (a == "back") { _handbookOpen = false; Rebuild(); return; }
                if (a == "close") { Close(); return; }
            };
            return d;
        }

        /// <summary>設定モーダル内の全節手引き辞書キャンバス (<see cref="Game2DTutorialText.All"/> を目次＋本文で閲覧)。</summary>
        private sealed class HandbookCanvas : IModalCanvas
        {
            private const int ListW = 132, RowH = 15, Pad = 6;
            private int _sel, _listTop, _scroll, _hoverRow = -1, _lastRows = 10, _lastBodyLines = 10, _lastBodyW = 280;
            private bool _focusBody;
            private RectInt _listRect, _bodyRect;
            private readonly List<(RectInt r, int idx)> _rowHits = new List<(RectInt, int)>();
            private Game2DTutorialText.Entry _cacheEntry; private int _cacheW = -1, _cacheAdv = -1;
            private List<Game2DTutorialText.ReaderLine> _cacheLines;

            public void Reset() { _sel = 0; _listTop = 0; _scroll = 0; _hoverRow = -1; _focusBody = false; }

            private List<Game2DTutorialText.ReaderLine> LinesOf(Game2DTutorialText.Entry e, int w)
            {
                int adv = Game2DJpFont.Advance('あ');
                if (_cacheLines == null || _cacheEntry != e || _cacheW != w || _cacheAdv != adv)
                {
                    _cacheLines = Game2DTutorialText.BuildReaderLines(e, w);
                    _cacheEntry = e; _cacheW = w; _cacheAdv = adv;
                }
                return _cacheLines;
            }

            private int MaxScroll()
            {
                var all = Game2DTutorialText.All;
                if (all.Length == 0) return 0;
                var cur = all[Mathf.Clamp(_sel, 0, all.Length - 1)];
                return Mathf.Max(0, LinesOf(cur, _lastBodyW).Count - _lastBodyLines);
            }

            public bool Draw(KitPix p, RectInt area, int glintTick)
            {
                _rowHits.Clear();
                var all = Game2DTutorialText.All;
                int n = all.Length, LH = Game2DJpFont.LineH;
                _sel = Mathf.Clamp(_sel, 0, Mathf.Max(0, n - 1));

                // 左: 節の目次
                _listRect = new RectInt(area.x, area.y, ListW, area.height);
                p.Box(_listRect.x, _listRect.y, _listRect.width, _listRect.height, Game2DKit.Dark, !_focusBody ? Game2DKit.Dim : Game2DKit.PlateEdge);
                int rows = Mathf.Max(1, (_listRect.height - 6) / RowH);
                _lastRows = rows;
                if (_sel < _listTop) _listTop = _sel; else if (_sel >= _listTop + rows) _listTop = _sel - rows + 1;
                _listTop = Mathf.Clamp(_listTop, 0, Mathf.Max(0, n - rows));
                for (int i = 0; i < rows && _listTop + i < n; i++)
                {
                    int k = _listTop + i, ry = _listRect.y + 3 + i * RowH;
                    var rr = new RectInt(_listRect.x + 2, ry, _listRect.width - 9, RowH);
                    _rowHits.Add((rr, k));
                    bool sel = k == _sel, hv = k == _hoverRow;
                    if (sel)
                    {
                        p.Rect(rr.x, rr.y, rr.width, rr.height, _focusBody ? Game2DKit.OffBody : Game2DKit.Band);
                        p.Rect(rr.x, rr.y, 2, rr.height, _focusBody ? Game2DKit.Dim : Game2DKit.Gold);
                    }
                    else if (hv) p.Rect(rr.x, rr.y, rr.width, rr.height, Game2DKit.OffBody);
                    var col = sel ? (_focusBody ? Game2DKit.Ivory : Game2DKit.Ink) : hv ? Game2DKit.Ink : Game2DKit.Dim;
                    Game2DJpFont.Draw(p, Game2DJpFont.Clip(all[k].title, rr.width - 8), rr.x + 5, ry + (RowH - Game2DJpFont.Cell + 1) / 2, col);
                }
                if (n > rows) Scrollbar(p, _listRect.xMax - 4, _listRect.y + 4, _listRect.yMax - 4, n, rows, _listTop);

                // 右: 選んだ節の全文
                int rx = _listRect.xMax + 4, rw = area.xMax - rx;
                _bodyRect = new RectInt(rx, area.y, rw, area.height);
                p.Box(_bodyRect.x, _bodyRect.y, _bodyRect.width, _bodyRect.height, Game2DKit.Dark, _focusBody ? Game2DKit.Gold : Game2DKit.PlateEdge);
                if (n == 0) return false;
                var cur = all[_sel];
                int bw = rw - Pad * 2 - 6;
                _lastBodyW = bw;
                string mark = (_sel + 1) + "/" + n;
                int mw = Game2DJpFont.Width(mark);
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(cur.title, bw - mw - 6), rx + Pad, area.y + 4, Game2DKit.Ivory);
                Game2DJpFont.Draw(p, mark, _bodyRect.xMax - Pad - mw, area.y + 4, Game2DKit.Dim);
                p.Rect(rx + Pad, area.y + 18, rw - Pad * 2, 1, Game2DKit.Faint);

                int top = area.y + 22, bot = area.yMax - 4;
                int nl = Mathf.Max(1, (bot - top) / LH);
                _lastBodyLines = nl;
                var lines = LinesOf(cur, bw);
                _scroll = Mathf.Clamp(_scroll, 0, Mathf.Max(0, lines.Count - nl));
                for (int i = 0; i < nl && _scroll + i < lines.Count; i++)
                {
                    var ln = lines[_scroll + i];
                    if (string.IsNullOrEmpty(ln.text)) continue;
                    int ly = top + i * LH;
                    if (ln.dim || ln.em == null) { Game2DJpFont.Draw(p, ln.text, rx + Pad, ly, ln.dim ? Game2DKit.Dim : Game2DKit.Ink); continue; }
                    int cx = rx + Pad, j = 0, len = ln.text.Length;
                    while (j < len)
                    {
                        bool on = j < ln.em.Length && ln.em[j];
                        int k2 = j + 1;
                        while (k2 < len && (k2 < ln.em.Length && ln.em[k2]) == on) k2++;
                        cx += Game2DJpFont.Draw(p, ln.text.Substring(j, k2 - j), cx, ly, on ? Game2DKit.Gold : Game2DKit.Ink);
                        j = k2;
                    }
                }
                if (lines.Count > nl) Scrollbar(p, _bodyRect.xMax - 4, top, bot - 1, lines.Count, nl, _scroll);
                return false;
            }

            public void DrawOverlay(KitPix p) { }

            public bool Pointer(Vector2 local, bool inside, bool click)
            {
                bool dirty = false;
                int hv = -1;
                if (inside)
                    for (int i = 0; i < _rowHits.Count; i++)
                        if (In(_rowHits[i].r, local)) { hv = _rowHits[i].idx; break; }
                if (hv != _hoverRow)
                {
                    if (hv >= 0) Game2DSfx.Play("ui_hover", 0.5f);
                    _hoverRow = hv; dirty = true;
                }
                float wheel = inside ? Input.mouseScrollDelta.y : 0f;
                if (Mathf.Abs(wheel) > 0.01f)
                {
                    int dir = wheel > 0 ? -1 : 1;
                    int n = Game2DTutorialText.All.Length;
                    if (In(_listRect, local) && n > 0)
                    {
                        int s = Mathf.Clamp(_sel + dir, 0, n - 1);
                        if (s != _sel) { _sel = s; _scroll = 0; _focusBody = false; dirty = true; }
                    }
                    else
                    {
                        int ns = Mathf.Clamp(_scroll + dir * 2, 0, MaxScroll());
                        if (ns != _scroll) { _scroll = ns; dirty = true; }
                    }
                }
                if (!click || !inside) return dirty;
                if (hv >= 0)
                {
                    if (_sel != hv) { _sel = hv; _scroll = 0; }
                    _focusBody = false; Game2DSfx.Play("ui_click"); return true;
                }
                if (In(_bodyRect, local) && !_focusBody)
                {
                    _focusBody = true; Game2DSfx.Play("ui_click"); return true;
                }
                return dirty;
            }

            public bool Keys()
            {
                int n = Game2DTutorialText.All.Length;
                if (n == 0) return false;
                bool up = Input.GetKeyDown(KeyCode.UpArrow), dn = Input.GetKeyDown(KeyCode.DownArrow);
                bool lf = Input.GetKeyDown(KeyCode.LeftArrow), rt = Input.GetKeyDown(KeyCode.RightArrow);
                bool pu = Input.GetKeyDown(KeyCode.PageUp), pd = Input.GetKeyDown(KeyCode.PageDown);
                bool ok = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
                if (_focusBody)
                {
                    if (lf) { _focusBody = false; Game2DSfx.Play("ui_click"); return true; }
                    int max = MaxScroll();
                    if (up || dn) { int ns = Mathf.Clamp(_scroll + (up ? -1 : 1), 0, max); if (ns != _scroll) { _scroll = ns; return true; } return false; }
                    if (pu || pd) { int ns = Mathf.Clamp(_scroll + (pu ? -1 : 1) * Mathf.Max(1, _lastBodyLines - 1), 0, max); if (ns != _scroll) { _scroll = ns; return true; } return false; }
                    return false;
                }
                if (rt || ok) { _focusBody = true; Game2DSfx.Play("ui_click"); return true; }
                if (up || dn || pu || pd)
                {
                    int step = pu || pd ? Mathf.Max(1, _lastRows - 1) : 1;
                    int s = Mathf.Clamp(_sel + ((up || pu) ? -step : step), 0, n - 1);
                    if (s != _sel) { _sel = s; _scroll = 0; Game2DSfx.Play("ui_hover", 0.7f); return true; }
                }
                return false;
            }

            private static bool In(RectInt r, Vector2 p) => p.x >= r.x && p.x < r.x + r.width && p.y >= r.y && p.y < r.y + r.height;

            private static void Scrollbar(KitPix p, int x, int y0, int y1, int total, int view, int pos)
            {
                int len = y1 - y0 + 1;
                if (len <= 0) return;
                p.Rect(x, y0, 2, len, Game2DKit.PlateEdge);
                if (total <= view) return;
                int h = Mathf.Max(8, len * view / total);
                int ty = y0 + (len - h) * Mathf.Clamp(pos, 0, total - view) / (total - view);
                p.Rect(x, ty, 2, h, Game2DKit.Ink);
            }
        }
    }
}
