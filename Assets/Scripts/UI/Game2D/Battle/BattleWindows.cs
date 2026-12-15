using System.Collections.Generic;
using GameLoop;
using UnityEngine;

namespace UI.Game2D.Battle
{
    /// <summary>
    /// 戦闘の画面から開く窓 (道具・〈有効活用〉の捨て札・持ち物の画面) と、 端子の説明の「対象」の行。
    /// 2026-11-16 に旧い戦闘の HUD (Game2DBattleHud・液晶の外のパネル群) を消した時に、 新しい画面 (<see cref="Game2DBattleLcd"/>) が使う分だけを切り出した。
    /// 中身は旧 HUD のまま (窓は共通の板のモーダル <see cref="Game2DModal"/>・使うのは本体の関数 = BOT と同じ)。
    /// </summary>
    public sealed class BattleWindows
    {
        private readonly Game2DBattleSim sim;
        /// <summary>窓を閉じた・使った時に、 画面に描き直しを頼む (無ければ null)。</summary>
        private readonly System.Action _redraw;
        public BattleWindows(Game2DBattleSim sim, System.Action redraw) { this.sim = sim; _redraw = redraw; }

        /// <summary>持ち物の画面を開く。 消耗品はここの [使う] から使う (<see cref="UseFromBag"/>)。 戦闘の進行・乱数・判断待ちには触らない。</summary>
        public void OpenInventory()
        {
            if (GameHooks.BotDriving || Game2DModal.Active || Game2DParryOverlay.Active
                || CombatSystem.CombatManager.Instance?.PendingDecision?.kind == CombatSystem.TurnPauseKind.LethalParry) return;
            Game2DNavExtras.OpenInventoryInBattle(GameManager.Instance);      // 開閉音は modal.Open (openPitch=1.08) に一本化 (#156)
        }

        /// <summary>見開き本ステータス画面を開く (左上冒険者ボタン・キー C)。 戦闘の進行・乱数・判断待ちには触らない。</summary>
        public void OpenStatus()
        {
            if (GameHooks.BotDriving || Game2DModal.Active || Game2DParryOverlay.Active
                || CombatSystem.CombatManager.Instance?.PendingDecision?.kind == CombatSystem.TurnPauseKind.LethalParry) return;
            if (Game2DNavExtras.OpenStatusInBattle(GameManager.Instance)) Game2DSfx.Play("ui_click");
        }

        /// <summary>対象を取る端子の「対象: 〈◯◯〉」の行 (対象を取る端子でなければ null)。 解決の後は結果の対象を出す。</summary>
        public string TargetLine(int f)
        {
            string id = sim.board[f];
            // 〈有効活用〉(手札の持ち越しの規則): 捨て札から戻す 1 枚
            if (CombatSystem.TerminalCards.PicksDiscard(id))
            {
                if (sim.ShowingResult) return null;
                var disc = sim.Discard;
                if (disc == null || disc.Count == 0) return "捨て札が空 (戻すカードが無い)";
                if (!sim.IsRecaller(f)) return "出目に挿すと、 捨て札から戻す 1 枚を選べる";
                int r = sim.RecallOf(f);
                return r >= 0 ? "戻す: 〈" + CombatSystem.TerminalCards.DisplayNameOf(disc[r]) + "〉 (押して選び直す)" : null;
            }
            if (!CombatSystem.TerminalCards.PicksTarget(id)) return null;
            int t = -1;
            if (sim.ShowingResult)
            {
                var o = sim.lastOutcome;
                if (o == null || !o.fired.Contains(f)) return null;
                string bid = CombatSystem.TerminalCards.BaseOf(id);
                t = bid == CombatSystem.TerminalIds.Copier ? o.copyTarget : bid == CombatSystem.TerminalIds.BurnOut ? o.burnTarget : o.retainTarget;
            }
            else
            {
                if (!sim.IsPicker(f))
                    return CombatSystem.TerminalCards.BaseOf(id) == CombatSystem.TerminalIds.BurnOut      // 〈火葬〉(2026-11-14): 外す端子が無ければ挿しても不発
                        ? "出目に挿すと、 挿していない手札のカードを外す対象に選べる (外すカードが無いと発動しない)"
                        : "出目に挿すと、 挿していない手札のカードを対象に選べる";
                t = sim.TargetOf(f);
            }
            return t >= 0 && t < sim.board.Count ? "対象: 〈" + CombatSystem.TerminalCards.DisplayNameOf(sim.board[t]) + "〉" : "対象: なし (空けたカードが無い)";
        }

        private Game2DModal _modal;
        // ── 消耗品 (issue #11・gui-needed.md #31) ──
        //   持ち物の画面 (鞄) の [使う] から使う。 使えるのはターンの判断 (振り直し・配線) で止まっている間だけ (Game2DBattleSim.CanUseItems)。
        //   使うのは本体の Consumables.Use (BOT と同じ関数)。 使えない品 (HP が満ちている・戦闘の外でだけ使える・死翔で封じられた 等) は
        //   Consumables.BlockReason の理由を出す。 囮罠は航行の道具なので戦闘では使えない。
        //   〈シュヴァリエのレイピア〉(秘宝・消費しない) も同じ [使う] で切り替える (Consumables.TryUseRapier・BOT と同じ関数)。

        /// <summary>持ち物の画面の品 id を、 今この戦闘で使えない理由 (使えるなら null)。</summary>
        public string BagBlock(RunState run, string id)
        {
            if (run == null) return "使えない";
            if (!sim.CanUseItems) return "ターンの判断の間だけ使える";
            if (id == ItemIds.ChevalierRapier) return Consumables.CanUseRapier(run) ? null : "今は切り替えられない";
            if (ItemIds.ConsFamilyOf(id) == ItemIds.ConsLureFamily) return "航行中に使う";
            return Consumables.BlockReason(run, id);
        }

        /// <summary>持ち物の画面の [使う] (戦闘中)。 使えなければ理由を返す。 使えたら null で、 toast に足元の字。
        /// 〈複製の水銀〉は写す札を選ぶ窓へ替える (replaced = true・持ち物の画面は閉じる)。</summary>
        public string UseFromBag(string id, out string toast, out bool replaced)
        {
            toast = null; replaced = false;
            var run = GameManager.Instance?.Run;
            string why = BagBlock(run, id); if (why != null) return why;
            bool rapier = id == ItemIds.ChevalierRapier;
            if (!rapier && id == ItemIds.TacticMercury)
            {
                if (_modal == null) _modal = Object.FindObjectOfType<Game2DModal>();
                if (_modal == null) return "今は使えない";
                _modal.Replace(MercuryDef()); replaced = true; return null;
            }
            if (!(rapier ? sim.UseRapier() : sim.UseItem(id))) return "今は使えない";
            toast = rapier ? (Consumables.RapierContreOn() ? "構えた" : "構えを解いた") : "使った";
            _redraw?.Invoke();
            return null;
        }

        // ── 〈有効活用〉の窓 (捨て札から 1 枚・仮の見た目 = 道具の窓と同じ部品) ──
        //   開く: 〈有効活用〉を出目に挿した時 / 挿してある〈有効活用〉を押した (動かさずに放した) 時。 捨て札が空なら開かない。
        //   最初から「今戻る 1 枚」(選んでいなければ最後に捨てた 1 枚) を選んでおき、 その行に「戻す」の印を付ける。
        //   [これを戻す] = 選んだ行に決める / [閉じる] = 今の 1 枚のまま。 決めた値は sim.target[〈有効活用〉の場の位置] = 捨て札の添字。

        public void OpenRecall(int s)
        {
            if (!sim.CanOperate || !sim.IsRecaller(s)) return;
            if (_modal == null) _modal = Object.FindObjectOfType<Game2DModal>();
            if (_modal == null) return;
            _modal.Open(RecallDef(s));
        }

        private ScreenDef RecallDef(int s)
        {
            var disc = sim.Discard ?? new List<string>();
            int cur = sim.RecallOf(s);
            var ids = new List<string>(disc);
            var picker = new BattleCardPickerCanvas(ids, Mathf.Max(0, cur), cur, "戻す", "次T手札へ戻る対象");
            ScreenDef d = null;
            void SyncHeader() { if (d != null) d.pageMark = picker.PageCount > 1 ? (picker.Page + 1) + "/" + picker.PageCount : null; }
            void Confirm(int idx)
            {
                if (idx < 0 || idx >= ids.Count || !sim.SetRecall(s, idx)) { _modal.ShowError("今は選べない"); return; }
                _redraw?.Invoke();
                _modal.Close();
            }
            picker.onConfirm = Confirm;
            picker.onPageChanged = SyncHeader;
            d = new ScreenDef
            {
                id = "battle_recall", jp = true, plate = true, w = 460, h = ModalJpMetrics.MaxH,
                title = "〈" + CombatSystem.TerminalCards.DisplayNameOf(sim.board[s]) + "〉: 戻す 1 枚",
                sub = "捨て札 " + ids.Count + " 枚（次T手札へ）",
                canvas = picker,
            };
            SyncHeader();
            if (picker.PageCount > 1) d.buttons.Add(new ModalBtn { label = "次の頁", action = "page", left = true });
            d.buttons.Add(new ModalBtn { label = "これを戻す", action = "pick", primary = true });
            d.buttons.Add(new ModalBtn { label = "閉じる", action = "close", tip = "選ばずに閉じると、 最後に捨てた 1 枚が戻る" });
            d.onAction = (a, _) =>
            {
                if (a == "close") { _modal.Close(); return; }
                if (a == "page") { picker.NextPage(); SyncHeader(); return; }
                if (a == "pick") Confirm(picker.Selected);
            };
            return d;
        }

        /// <summary>〈複製の水銀〉(2026-11-20): 写す手札の端子を選ぶ窓 (場の手札の端子・左から)。 選んで「写す」で使う。</summary>
        private ScreenDef MercuryDef()
        {
            var dk = CombatSystem.CombatManager.Instance?.TerminalDeck;
            var slots = new List<int>();
            var ids = new List<string>();
            if (dk != null)
                for (int s = dk.permanent.Count; s < dk.board.Count; s++)
                {
                    slots.Add(s);
                    ids.Add(dk.board[s]);
                }
            var picker = new BattleCardPickerCanvas(ids, 0, -1, null, null);
            ScreenDef d = null;
            void SyncHeader() { if (d != null) d.pageMark = picker.PageCount > 1 ? (picker.Page + 1) + "/" + picker.PageCount : null; }
            void Confirm(int idx)
            {
                if (idx < 0 || idx >= slots.Count) return;
                if (!sim.CanUseItems || !sim.UseItem(ItemIds.TacticMercury, slots[idx])) { _modal.ShowError("今は使えない"); return; }
                _modal.ShowToast("使った");
                _redraw?.Invoke();
                _modal.Close();
            }
            picker.onConfirm = Confirm;
            picker.onPageChanged = SyncHeader;
            d = new ScreenDef
            {
                id = "battle_mercury", jp = true, plate = true, w = 460, h = ModalJpMetrics.MaxH,
                title = "〈" + ItemIds.TacticMercury + "〉: 写すカード",
                sub = "1 枚選ぶ（写し+" + Consumables.MercuryCopies + "枚・戦闘中のみ）",
                canvas = picker,
            };
            SyncHeader();
            if (picker.PageCount > 1) d.buttons.Add(new ModalBtn { label = "次の頁", action = "page", left = true });
            d.buttons.Add(new ModalBtn { label = "写す", action = "pick", primary = true });
            d.buttons.Add(new ModalBtn { label = "やめる", action = "back" });
            d.onAction = (a, _) =>
            {
                if (a == "back") { _modal.Close(); return; }
                if (a == "page") { picker.NextPage(); SyncHeader(); return; }
                if (a == "pick") Confirm(picker.Selected);
            };
            return d;
        }

        /// <summary>戦闘中のカード選択キャンバス (4×2 ページング・実 62×36 カード絵等倍描画・下部常設詳細)。</summary>
        private sealed class BattleCardPickerCanvas : IModalCanvas
        {
            private const int Cols = 4, Rows = 2, PerPage = Cols * Rows;
            private const int CardW = 100, CardH = 60, GapX = 8, GapY = 6, DetailH = 50;
            private const float DoubleClickSec = 0.35f;

            private readonly List<string> _ids;
            private readonly int _marked;
            private readonly string _markBadge, _markNote;
            private readonly List<(RectInt r, int idx)> _hits = new List<(RectInt, int)>(PerPage);
            private readonly List<TermText.Hit> _terms = new List<TermText.Hit>();
            private int _sel, _page, _hover = -1, _lastClick = -1;
            private float _lastClickT = -10f;
            private string _termHover;
            private RectInt _termAt;

            public System.Action<int> onConfirm;
            public System.Action onPageChanged;

            public int Selected => _sel;
            public int Page => _page;
            public int PageCount => Mathf.Max(1, (_ids.Count + PerPage - 1) / PerPage);

            public BattleCardPickerCanvas(List<string> ids, int initialSel, int markedIdx, string markBadge, string markNote)
            {
                _ids = ids ?? new List<string>();
                _marked = markedIdx;
                _markBadge = markBadge;
                _markNote = markNote;
                _sel = _ids.Count > 0 ? Mathf.Clamp(initialSel, 0, _ids.Count - 1) : -1;
                _page = _sel >= 0 ? _sel / PerPage : 0;
            }

            public void NextPage()
            {
                if (PageCount <= 1) return;
                _page = (_page + 1) % PageCount;
                _sel = Mathf.Min(_ids.Count - 1, _page * PerPage);
                _hover = -1;
                Game2DSfx.Play("ui_click");
                onPageChanged?.Invoke();
            }

            public bool Draw(KitPix p, RectInt area, int glintTick)
            {
                _hits.Clear();
                _terms.Clear();
                if (_ids.Count == 0)
                {
                    Game2DJpFont.Draw(p, "選べるカードが無い。", area.x + 6, area.y + 6, Game2DKit.Dim);
                    return false;
                }
                int first = _page * PerPage;
                int cnt = Mathf.Min(PerPage, _ids.Count - first);
                int gridW = Cols * CardW + (Cols - 1) * GapX;
                int x0 = area.x + (area.width - gridW) / 2;
                int y0 = area.y + 3;
                var run = GameManager.Instance?.Run;

                for (int k = 0; k < cnt; k++)
                {
                    int idx = first + k;
                    string id = _ids[idx];
                    var td = CombatSystem.TerminalCards.Get(id);
                    var kc = td != null ? Game2DTerminalLook.KindColor(td.kind) : Game2DKit.Dim;
                    int col = k % Cols, row = k / Cols;
                    bool sel = idx == _sel, hv = idx == _hover;
                    int cx = x0 + col * (CardW + GapX);
                    int cy = y0 + row * (CardH + GapY) - (sel ? 1 : 0);
                    _hits.Add((new RectInt(cx, cy, CardW, CardH), idx));

                    var body = sel ? Game2DKit.Band : Game2DKit.OffBody;
                    var rim = sel ? Game2DKit.K5bAmberHi : hv ? Game2DKit.K5bGoldHi : Game2DKit.K5bGoldDim;
                    p.SubPane(cx, cy, CardW, CardH, body, rim);

                    var hdrCol = Game2DTerminalLook.Mix(kc, Game2DKit.Dark, 0.65f);
                    p.Rect(cx + 2, cy + 2, CardW - 4, 15, hdrCol);
                    string disp = CombatSystem.TerminalCards.DisplayNameOf(id);
                    bool marked = idx == _marked && !string.IsNullOrEmpty(_markBadge);
                    int badgeW = marked ? Game2DJpFont.Width(_markBadge) + 8 : 0;
                    int nameMaxW = CardW - 10 - (marked ? badgeW + 2 : 0);
                    Game2DJpFont.Draw(p, Game2DJpFont.Clip(disp, nameMaxW), cx + 5, cy + 3, sel || hv ? Game2DKit.Ivory : Game2DKit.Ink);
                    if (marked)
                    {
                        int bx = cx + CardW - 3 - badgeW;
                        p.Box(bx, cy + 3, badgeW, 13, Game2DKit.GoBody, Game2DKit.K5bAmberHi);
                        Game2DJpFont.Draw(p, _markBadge, bx + 4, cy + 4, Game2DKit.K5bAmberHi);
                    }

                    // 実 62×36 カード絵を 1:1 等倍描画 (CardArt は bottom-up)
                    const int aw = BattleLcdLayout.ArtW, ah = BattleLcdLayout.ArtH;
                    int ax = cx + (CardW - aw) / 2, ay = cy + 20;
                    p.Box(ax - 1, ay - 1, aw + 2, ah + 2, Game2DKit.Dark, sel ? Game2DKit.K5bGoldHi : Game2DKit.K5bGoldDim);
                    var art = Game2DBattleLcd.CardArt(id);
                    if (art != null && art.Length == aw * ah)
                    {
                        for (int j = 0; j < ah; j++)
                        {
                            int srow = (ah - 1 - j) * aw;
                            for (int i = 0; i < aw; i++)
                                p.Set(ax + i, ay + j, art[srow + i]);
                        }
                    }
                    else
                    {
                        string ks = td != null ? Game2DTerminalLook.KindShort(td.kind) : "?";
                        Game2DJpFont.Draw(p, ks, ax + (aw - Game2DJpFont.Width(ks)) / 2, ay + (ah - Game2DJpFont.Cell) / 2, kc);
                    }
                }

                // 下部常設詳細ペイン
                int dy = area.yMax - DetailH - 1;
                p.SubPane(area.x, dy, area.width, DetailH, Game2DKit.OffBody, Game2DKit.K5bGoldMid);
                int focus = _hover >= 0 && _hover < _ids.Count ? _hover : _sel;
                if (focus >= 0 && focus < _ids.Count)
                {
                    string fid = _ids[focus];
                    var td = CombatSystem.TerminalCards.Get(fid);
                    var kc = td != null ? Game2DTerminalLook.KindColor(td.kind) : Game2DKit.Ivory;
                    int padX = 7, iw = area.width - padX * 2;
                    string fn = CombatSystem.TerminalCards.DisplayNameOf(fid);
                    int nx = area.x + padX + Game2DJpFont.Draw(p, fn, area.x + padX, dy + 4, kc) + 8;
                    string marks = td != null ? Game2DTerminalLook.Marks(td, run, withKind: true) : null;
                    if (!string.IsNullOrEmpty(marks))
                        nx += Game2DJpFont.Draw(p, Game2DJpFont.Clip(marks, area.xMax - padX - nx), nx, dy + 4, Game2DKit.Dim) + 8;
                    if (focus == _marked && !string.IsNullOrEmpty(_markNote))
                    {
                        int nw = Game2DJpFont.Width(_markNote);
                        if (nx + nw <= area.xMax - padX) Game2DJpFont.Draw(p, _markNote, area.xMax - padX - nw, dy + 4, Game2DKit.K5bAmberHi);
                    }
                    p.Rect(area.x + padX, dy + 17, iw, 1, Game2DKit.K5bGoldDim);
                    if (td != null && !string.IsNullOrEmpty(td.description))
                        TermText.Wrap(p, td.description, area.x + padX, dy + 20, iw, Game2DKit.Ink, _terms, 2);
                }
                return false;
            }

            public void DrawOverlay(KitPix p)
            {
                if (_termHover != null) TermText.Tip(p, _termHover, _termAt, allowLeftClick: true);
            }

            public bool Pointer(Vector2 local, bool inside, bool click)
            {
                int hv = -1;
                if (inside)
                {
                    int lx = Mathf.FloorToInt(local.x), ly = Mathf.FloorToInt(local.y);
                    for (int i = 0; i < _hits.Count; i++)
                    {
                        var r = _hits[i].r;
                        if (lx >= r.x && lx < r.xMax && ly >= r.y && ly < r.yMax) { hv = _hits[i].idx; break; }
                    }
                }
                bool dirty = hv != _hover;
                if (dirty)
                {
                    _hover = hv;
                    if (hv >= 0) Game2DSfx.Play("ui_hover", 0.7f);
                }
                RectInt ta = default;
                string tm = inside && hv < 0 ? TermText.At(_terms, Mathf.FloorToInt(local.x), Mathf.FloorToInt(local.y), out ta) : null;
                if (tm != _termHover) { _termHover = tm; _termAt = ta; dirty = true; }
                if (inside && TermText.TryOpenTopicOnInput(_termHover, allowLeftClick: true)) return true;

                if (inside && PageCount > 1)
                {
                    float wh = Input.mouseScrollDelta.y;
                    if (Mathf.Abs(wh) > 0.01f)
                    {
                        int next = (_page + (wh > 0f ? PageCount - 1 : 1)) % PageCount;
                        if (next != _page)
                        {
                            _page = next;
                            _sel = Mathf.Min(_ids.Count - 1, _page * PerPage);
                            _hover = -1;
                            Game2DSfx.Play("ui_click");
                            onPageChanged?.Invoke();
                            return true;
                        }
                    }
                }
                if (click && hv >= 0)
                {
                    float now = Time.unscaledTime;
                    bool dbl = hv == _lastClick && now - _lastClickT <= DoubleClickSec;
                    _lastClick = hv;
                    _lastClickT = now;
                    _sel = hv;
                    Game2DSfx.Play(dbl ? "ui_confirm" : "ui_click");
                    if (dbl) onConfirm?.Invoke(hv);
                    return true;
                }
                return dirty;
            }

            public bool Keys()
            {
                if (_ids.Count == 0) return false;
                int delta = 0;
                if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A)) delta = -1;
                else if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D)) delta = 1;
                else if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W)) delta = -Cols;
                else if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S)) delta = Cols;
                else if (PageCount > 1 && Input.GetKeyDown(KeyCode.PageDown)) { NextPage(); return true; }
                else if (PageCount > 1 && Input.GetKeyDown(KeyCode.PageUp))
                {
                    _page = (_page + PageCount - 1) % PageCount;
                    _sel = Mathf.Min(_ids.Count - 1, _page * PerPage);
                    _hover = -1;
                    Game2DSfx.Play("ui_click");
                    onPageChanged?.Invoke();
                    return true;
                }
                if (delta == 0) return false;
                int next = (_sel + delta + _ids.Count) % _ids.Count;
                if (next == _sel) return false;
                _sel = next;
                int np = _sel / PerPage;
                if (np != _page) { _page = np; onPageChanged?.Invoke(); }
                Game2DSfx.Play("ui_click");
                return true;
            }
        }
    }
}
