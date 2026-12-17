using System.Collections.Generic;
using Codex;
using GameLoop;
using MetaProgression.Achievements;
using UI.Game2D.Battle;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// ギャラリー／図鑑の画面と操作 (案 C ハイブリッド確定版・480×270 1:1 整数ドット)。
    /// <list type="bullet">
    /// <item><b>入口 (Entry)</b>: 現行の暗室書庫 (`bg_library`) ＋ K5b 真鍮枠 4 タイル (48×48 アイコン) を維持。</item>
    /// <item><b>上部 4 章タブ</b>: 4 画面共通で `1 品 / 2 本 / 3 実績 / 4 手引き` を真鍮インデックスタブ化 (クリック・1〜4 キーで横断切替、`Esc` で入口へ)。</item>
    /// <item><b>品 (Items — 案 A2)</b>: 左 = 深緑ビロード敷きの胡桃木製標本ケース (武器 54×54・4 列 / 秘宝・消耗品 36×36・6 列 + カテゴリジャンプチップ)、右 = 常設の画鋲留め羊皮紙鑑定票 (簡易/詳細トグル・用語下線クリック対応)。</item>
    /// <item><b>本・手引き (Books / Handbook — 案 C1)</b>: 暗化書庫の上に開いた古紙見開き本 (`book.png` + 真紅の燕尾栞リボン + `book2`/`book3` ページめくり演出)。左頁に目次、右頁に茶黒インクの本文。</item>
    /// <item><b>実績 (Achievements — 案 C2)</b>: 左 = 深紅フェルト張りの木製勲章ボード、右上 = 真鍮勲章額＋封蝋、右下 = 画鋲留めの羊皮紙達成条件票。</item>
    /// </list>
    /// </summary>
    public sealed class GalleryView
    {
        public enum Page { Entry = 0, Items = 1, Books = 2, Achievements = 3, Handbook = 4 }

        // ── 現行入口用パレット (Entry 維持) ──
        private static readonly Color32 Ink = new Color32(224, 212, 188, 255), Dim = new Color32(156, 140, 116, 255), Off = new Color32(102, 92, 78, 255),
            PlateCol = new Color32(20, 15, 11, 255), Edge = new Color32(108, 90, 62, 255), SelCol = new Color32(66, 46, 24, 255), BarCol = Game2DKit.K5bAmberHi,
            ShadowCol = new Color32(34, 26, 20, 255), Rim = new Color32(9, 6, 4, 255),
            NoBackdrop = new Color32(20, 15, 11, 255), KeyCapFill = new Color32(38, 32, 24, 255);

        // ── 公開互換定数 ──
        public const int L = 8, R = 472, T = 7, B = 259, Y0 = 30, Pad = 8, RowH = 15;
        private const int TopBarH = 19;
        private const byte TopA = 208;

        // 入口 4 タイル (現行維持)
        private const int TileW = 102, TileH = 108, TileGap = 10, TileY = 76, IconSize = 48;

        // 案 A2 品図鑑: 左ビロード標本ケース (x=12..288, y=26..258) / 右羊皮紙鑑定票 (x=296..468, y=28..258)
        public const int ItemCell = 36, WeaponCell = 54, CellGap = 6, HeadH = 15, SecGap = 10;
        private const int CabX = 12, CabY = 26, CabW = 276, CabH = 232;
        private const int GridX = 22, GridRight = 274, GridTop = 53, GridBot = 234, ViewH = GridBot - GridTop + 1;
        private const int CardX = 296, CardY = 28, CardW = 172, CardH = 230;

        // 案 C1 本・手引き (見開き古書: BookX=12, BookY=25, BookW=456, BookH=224)
        private const int BookTocX = 32, BookTocW = 190, BookTocTop = 56, BookTocPitch = 17, BookTocRows = 9;
        private const int BookBodyX = 258, BookBodyW = 186, BookBodyTop = 57, BookBodyBot = 212;

        // 案 C2 実績 (左深紅フェルト勲章ボード x=12..246 / 右真鍮額 y=28..120 / 右羊皮紙票 y=126..258)
        private const int AchBoardX = 12, AchBoardY = 26, AchBoardW = 234, AchBoardH = 232;
        private const int AchRowTop = 35, AchRowPitch = 17, AchListRows = 12;
        private const int AchPlaqueX = 254, AchPlaqueY = 28, AchPlaqueW = 214, AchPlaqueH = 92;
        private const int AchCardX = 254, AchCardY = 126, AchCardW = 214, AchCardH = 132;

        public Page page;
        /// <summary>入口で Esc (か「タイトルへ」) を押した ── 呼び手 (<see cref="Game2DGalleryScreen"/>) が閉じる。</summary>
        public bool closeRequested;
        /// <summary>古書ページめくり演出の再生中か (Game2DGalleryScreen が毎フレーム再描画するために参照)。</summary>
        public bool IsAnimating => IsFlipping;

        // ── データモデル ──
        private sealed class Cell { public ItemCardInfo card; public bool owned; public int sec, x, y, s; public List<ItemSystem.PassiveSkill> skills; }
        private sealed class Section { public string name; public int y, owned, total, firstCell; }
        private readonly List<Cell> _cells = new List<Cell>();
        private readonly List<Section> _secs = new List<Section>();
        private int _contentH, _itemOwned;

        private sealed class AchRow { public AchievementCategory cat; public AchievementDefinition def; public int defIdx = -1; }
        private readonly List<AchRow> _achRows = new List<AchRow>();
        private readonly List<int> _achRowOf = new List<int>();
        private readonly List<AchievementDefinition> _achDefs = new List<AchievementDefinition>();

        // ── 画面状態 ──
        private int _entrySel;
        private int _itemSel, _itemScroll, _detailScroll;
        private int _bookSel, _bookScroll, _bookListTop; private bool _bookBody;
        private int _achSel, _achTop;
        private int _hbSel, _hbScroll, _hbListTop; private bool _hbBody;

        // 古書ページめくり状態
        private float _flipT0 = -10f;
        private int _flipDir = 1;
        private bool IsFlipping => (page == Page.Books || page == Page.Handbook) && (Time.unscaledTime - _flipT0) < GalleryArt.FlipDuration;
        private void TriggerFlip(int dir) { _flipT0 = Time.unscaledTime; _flipDir = dir >= 0 ? 1 : -1; }

        // ── 当たり判定 ──
        private enum HitKind { Tile, Back, NavTab, CatChip, ItemCell, ItemGrid, DetailCard, DescToggle, BookRow, BookBody, BookList, AchRow, AchList, HandbookRow, HandbookBody, HandbookList }
        private struct Hit { public RectInt r; public HitKind kind; public int idx; }
        private readonly List<Hit> _hits = new List<Hit>(128);
        private readonly RectInt[] _tabRects = new RectInt[4];
        private readonly List<TermText.Hit> _terms = new List<TermText.Hit>(16);
        private string _termHover; private RectInt _termAt;
        private Hit? _hover;

        private Color32[] _bg, _bgDim;
        private KitPix _layer;
        private KitPix _glintBuf;
        private bool _glintDrawn;

        private static readonly string[] EscGlyph =
        {
            "1111..1111..1111",
            "1.....1.....1...",
            "111...1111..1...",
            "1........1..1...",
            "1111..1111..1111",
        };

        // ============================================================
        //  初期化・データ構築
        // ============================================================

        public void Reset()
        {
            page = Page.Entry; closeRequested = false; _entrySel = 0;
            _itemSel = 0; _itemScroll = 0; _detailScroll = 0;
            _bookSel = 0; _bookScroll = 0; _bookListTop = 0; _bookBody = false;
            _achSel = 0; _achTop = 0;
            _hbSel = 0; _hbScroll = 0; _hbListTop = 0; _hbBody = false;
            _flipT0 = -10f;
            _hover = null; _termHover = null;
            LoadItems(); LoadAchievements();
        }

        private static int FamilyOrder(string f)
            => f == ItemIds.FamilySword ? 0 : f == ItemIds.FamilyAxe ? 1 : f == ItemIds.FamilyDagger ? 2 : f == ItemIds.FamilyShield ? 3 : 9;

        private void LoadItems()
        {
            _cells.Clear(); _secs.Clear(); _contentH = 0; _itemOwned = 0;
            var db = ItemSystem.ItemDatabase.Instance;
            if (db == null) return;
            var all = db.GetAllItems();
            var cats = new[] { ItemSystem.ItemCategory.Weapon, ItemSystem.ItemCategory.Passive, ItemSystem.ItemCategory.Consumable };
            var names = new[] { "武器", "秘宝", "消耗品" };
            int y = 0;
            for (int k = 0; k < cats.Length; k++)
            {
                var list = new List<KeyValuePair<int, ItemSystem.CompleteItemData>>();
                for (int i = 0; i < all.Count; i++)
                {
                    var it = all[i];
                    if (it == null || it.category != cats[k]) continue;
                    if (!CodexRecord.ItemOwned(it.id) && ItemIds.HiddenInCodexUntilOwned(it.id)) continue;
                    list.Add(new KeyValuePair<int, ItemSystem.CompleteItemData>(i, it));
                }
                if (k == 0) list.Sort((a, b) => { int c = FamilyOrder(a.Value.family).CompareTo(FamilyOrder(b.Value.family)); if (c == 0) c = a.Value.tier.CompareTo(b.Value.tier); return c != 0 ? c : a.Key.CompareTo(b.Key); });
                else list.Sort((a, b) => { int c = ((int)a.Value.rarity).CompareTo((int)b.Value.rarity); return c != 0 ? c : a.Key.CompareTo(b.Key); });
                if (list.Count == 0) continue;

                var sec = new Section { name = names[k], y = y, total = list.Count, firstCell = _cells.Count };
                _secs.Add(sec);
                y += HeadH;
                int s = k == 0 ? WeaponCell : ItemCell;
                int gap = k == 0 ? 8 : CellGap;
                int pitch = s + gap;
                int cols = k == 0 ? 4 : 6;
                for (int i = 0; i < list.Count; i++)
                {
                    var it = list[i].Value;
                    bool owned = CodexRecord.ItemOwned(it.id);
                    if (owned) { sec.owned++; _itemOwned++; }
                    string cat = k == 0 ? "Weapon" : k == 2 ? "Consumable" : "Passive";
                    var card = ItemCardInfo.ForItem(it.id, ItemSystem.ItemDatabase.DisplayNameOf(it, it.id), cat, (int)it.rarity, it.description, it.flavorText,
                        it.axis, it.family, it.tier, null, null, 1, Game2DJpFont.Advance, it.simpleDescription);
                    List<ItemSystem.PassiveSkill> skills = null;
                    if (k == 0 && it.passiveSkills != null)
                        foreach (var ps in it.passiveSkills)
                        {
                            if (ps == null || ps.internalName == it.id || string.IsNullOrEmpty(ps.skillName)) continue;
                            (skills ??= new List<ItemSystem.PassiveSkill>()).Add(ps);
                        }
                    _cells.Add(new Cell { card = card, owned = owned, sec = _secs.Count - 1, s = s, x = (i % cols) * pitch, y = y + (i / cols) * pitch, skills = skills });
                }
                int rows = (list.Count + cols - 1) / cols;
                y += rows * pitch - gap + SecGap;
            }
            _contentH = Mathf.Max(0, y - SecGap);
        }

        private void LoadAchievements()
        {
            _achRows.Clear(); _achRowOf.Clear(); _achDefs.Clear();
            foreach (var c in AchievementCatalog.Categories)
            {
                var l = AchievementCatalog.InCategory(c);
                if (l.Count == 0) continue;
                _achRows.Add(new AchRow { cat = c });
                foreach (var d in l) { int idx = _achDefs.Count; _achRowOf.Add(_achRows.Count); _achDefs.Add(d); _achRows.Add(new AchRow { cat = c, def = d, defIdx = idx }); }
            }
        }

        private static int BookOpenCount() { int n = 0; foreach (var v in WorldVignettes.All) if (v != null && VignetteUnlockState.IsUnlocked(v)) n++; return n; }

        // ============================================================
        //  描画エントリ
        // ============================================================

        /// <summary>ギャラリー画面を描く。 伝説枠の光を描いた時は true (8fps 定期再描画の合図)。</summary>
        public bool Draw(KitPix p, int glintTick = 0)
        {
            if (_layer == null || _layer.w != p.w || _layer.h != p.h) _layer = new KitPix(p.w, p.h);
            _hits.Clear(); _terms.Clear(); _glintDrawn = false;
            Backdrop(p, dimmed: page != Page.Entry);
            switch (page)
            {
                case Page.Entry: DrawEntry(p); break;
                case Page.Items: DrawItems(p, glintTick); break;
                case Page.Books: DrawBooks(p); break;
                case Page.Achievements: DrawAch(p); break;
                case Page.Handbook: DrawHandbook(p); break;
            }
            if (_termHover != null) TermText.Tip(p, _termHover, _termAt, allowLeftClick: true);
            return _glintDrawn;
        }

        private void Backdrop(KitPix p, bool dimmed)
        {
            if (_bg == null)
            {
                var src = BattleBackdrops.Load(BattleBackdrops.Library);
                if (src != null && p.w == BattleBackdrops.W && p.h == BattleBackdrops.H)
                {
                    _bg = new Color32[p.w * p.h];
                    _bgDim = new Color32[p.w * p.h];
                    for (int y = 0; y < p.h; y++)
                        for (int x = 0; x < p.w; x++)
                        {
                            uint v = src[y * p.w + x];
                            byte r = (byte)v, g = (byte)(v >> 8), b = (byte)(v >> 16);
                            int dst = (p.h - 1 - y) * p.w + x;
                            _bg[dst] = new Color32(r, g, b, 255);
                            _bgDim[dst] = new Color32((byte)(r * 50 / 100), (byte)(g * 50 / 100), (byte)(b * 50 / 100), 255);
                        }
                }
            }
            var arr = dimmed ? _bgDim : _bg;
            if (arr != null && arr.Length == p.px.Length) System.Array.Copy(arr, p.px, arr.Length);
            else p.Rect(0, 0, p.w, p.h, NoBackdrop);
        }

        private void DrawSubPageNav(KitPix p, int activeTabIdx, string countTxt)
        {
            int hoverTab = -1;
            for (int i = 0; i < 4; i++) if (IsHover(HitKind.NavTab, i)) { hoverTab = i; break; }
            bool hoverBack = IsHover(HitKind.Back, 0);
            GalleryArt.DrawTopNavTabs(p, activeTabIdx, hoverTab, countTxt, hoverBack, _tabRects, out var backR);
            for (int i = 0; i < 4; i++) _hits.Add(new Hit { r = _tabRects[i], kind = HitKind.NavTab, idx = i });
            _hits.Add(new Hit { r = backR, kind = HitKind.Back });
        }

        // ============================================================
        //  入口 (Entry — 現行デザインを完全維持)
        // ============================================================

        private void TopBarEntry(KitPix p)
        {
            Shade(p, L, T, R - L, TopBarH, PlateCol, TopA, Game2DKit.K5bGoldMid);
            int ty = T + (TopBarH - Game2DJpFont.Cell + 1) / 2;
            Text(p, "GALLERY", L + 10, ty, Ink);
            const string backLabel = "タイトルへ";
            int lw = Game2DJpFont.Width(backLabel), rx = R - 10 - lw;
            const int capW = 22, capH = 11, capGap = 4;
            int capX = rx - capGap - capW, capY = T + (TopBarH - capH) / 2;
            bool hv = IsHover(HitKind.Back, 0);
            p.Box(capX, capY, capW, capH, KeyCapFill, hv ? Game2DKit.K5bAmberHi : Game2DKit.K5bGoldDim);
            p.Glyph(EscGlyph, capX + (capW - 16) / 2, capY + (capH - 5) / 2, hv ? Ink : Dim);
            Text(p, backLabel, rx, ty, hv ? Ink : Dim);
            _hits.Add(new Hit { r = new RectInt(capX - 3, T, (R - 10) - capX + 6, TopBarH), kind = HitKind.Back });
        }

        private void DrawEntry(KitPix p)
        {
            TopBarEntry(p);
            var names = new[] { "品", "本", "実績", "手引き" };
            var counts = new[]
            {
                _itemOwned + "/" + _cells.Count,
                BookOpenCount() + "/" + WorldVignettes.All.Count,
                AchievementService.UnlockedCount() + "/" + AchievementCatalog.All.Count,
                Game2DTutorialText.All.Length + "節",
            };
            int x0 = (Game2DLayout.Width - (4 * TileW + 3 * TileGap)) / 2;
            int hoverTile = -1;
            for (int k = 0; k < 4; k++) if (IsHover(HitKind.Tile, k)) { hoverTile = k; break; }
            int activeTile = hoverTile >= 0 ? hoverTile : _entrySel;
            for (int k = 0; k < 4; k++)
            {
                bool on = k == activeTile;
                int x = x0 + k * (TileW + TileGap), y = TileY;
                Shade(p, x, y, TileW, TileH, on ? SelCol : PlateCol, (byte)(on ? 232 : 212),
                    on ? Game2DKit.K5bGoldHi : Game2DKit.K5bGoldMid);
                if (on) p.Rect(x + 5, y + 2, TileW - 10, 2, BarCol);
                Text(p, (k + 1).ToString(), x + 7, y + 6, on ? BarCol : Dim);
                GalleryIcons.Draw(p, k, x + (TileW - IconSize) / 2, y + 14, on, Ink, Dim, Off, SelCol, ShadowCol);
                TextC(p, names[k], x + TileW / 2, y + 69, on ? Ink : Dim);
                TextC(p, counts[k], x + TileW / 2, y + 86, on ? Dim : Off);
                _hits.Add(new Hit { r = new RectInt(x, y, TileW, TileH), kind = HitKind.Tile, idx = k });
            }
            string hint = KeyGlyph.D1 + "〜" + KeyGlyph.D4 + " で選ぶ";
            int hw = Game2DJpFont.Width(hint);
            const int hintH = 20;
            Shade(p, L, B - hintH, hw + 16, hintH, PlateCol, 212, Game2DKit.K5bGoldDim);
            Text(p, hint, L + 8, B - hintH + (hintH - Game2DJpFont.Cell + 1) / 2, Dim);
        }

        // ============================================================
        //  品 (Items — 案 A2: 深緑ビロード標本ケース + 常設羊皮紙鑑定票)
        // ============================================================

        private void DrawItems(KitPix p, int glintTick)
        {
            DrawSubPageNav(p, 0, _itemOwned + "/" + _cells.Count);

            // 左: 深緑ビロード木製標本ケース
            GalleryArt.DrawWoodenCabinet(p, CabX, CabY, CabW, CabH, GalleryArt.VelHi, GalleryArt.VelMid, GalleryArt.VelDk);
            _hits.Add(new Hit { r = new RectInt(CabX, CabY, CabW, CabH), kind = HitKind.ItemGrid });

            // 上段カテゴリジャンプチップ (武器 / 秘宝 / 消耗品)
            int curSec = _cells.Count > 0 ? _cells[Mathf.Clamp(_itemSel, 0, _cells.Count - 1)].sec : 0;
            int sx = 20;
            const int subY = 33;
            for (int si = 0; si < _secs.Count; si++)
            {
                var sec = _secs[si];
                bool on = si == curSec;
                bool hv = !on && IsHover(HitKind.CatChip, si);
                string cnt = sec.owned + "/" + sec.total;
                int lw = Game2DJpFont.Width(sec.name);
                int tw = lw + 4 + Game2DJpFont.Width(cnt) + 10;
                p.Box(sx, subY, tw, 15,
                    on ? new Color32(38, 52, 44, 255) : hv ? new Color32(26, 36, 31, 255) : new Color32(16, 22, 20, 255),
                    on ? GalleryArt.BrassHi : hv ? GalleryArt.BrassMid : GalleryArt.BrassDk);
                GalleryArt.TextOut(p, sec.name, sx + 5, subY + 2, on ? GalleryArt.Gold2 : hv ? GalleryArt.Bone : GalleryArt.DimC);
                GalleryArt.TextOut(p, cnt, sx + 5 + lw + 4, subY + 2, on ? GalleryArt.Bone : GalleryArt.OffC);
                _hits.Add(new Hit { r = new RectInt(sx, subY, tw, 15), kind = HitKind.CatChip, idx = si });
                sx += tw + 4;
            }

            // 標本格子 (オフスクリーン _layer に描いてビューポートへクリップ合成)
            ClampItemScroll();
            System.Array.Clear(_layer.px, 0, _layer.px.Length);
            for (int si = 0; si < _secs.Count; si++)
            {
                var sec = _secs[si];
                int y = GridTop + sec.y - _itemScroll;
                if (si > 0)
                {
                    int shelfY = y - 7;
                    if (shelfY >= GridTop - 4 && shelfY <= GridBot)
                    {
                        _layer.Rect(18, shelfY, 260, 4, GalleryArt.WoodMid);
                        _layer.Rect(18, shelfY, 260, 1, GalleryArt.WoodHi);
                        _layer.Rect(18, shelfY + 3, 260, 1, GalleryArt.Edge);
                    }
                }
                if (y + HeadH < GridTop - 1 || y > GridBot + 1) continue;
                int nx = GridX + GalleryArt.TextOut(_layer, sec.name, GridX, y, GalleryArt.BrassHi);
                _layer.Rect(nx + 6, y + 6, Mathf.Max(0, GridRight - (nx + 6)), 1, GalleryArt.BrassDk);
            }
            for (int i = 0; i < _cells.Count; i++)
            {
                var c = _cells[i];
                int cx = GridX + c.x, cy = GridTop + c.y - _itemScroll;
                if (cy + c.s < GridTop - 2 || cy > GridBot + 2) continue;
                bool f = i == _itemSel;
                bool hv = !f && IsHover(HitKind.ItemCell, i);
                DrawSpecimenCell(_layer, c, cx, cy, c.s, f, hv, glintTick, onParchment: false);
                int top = Mathf.Max(cy, GridTop), bot = Mathf.Min(cy + c.s, GridBot + 1);
                if (bot > top) _hits.Add(new Hit { r = new RectInt(cx, top, c.s, bot - top), kind = HitKind.ItemCell, idx = i });
            }
            Composite(p, _layer, CabX + 5, GridTop - 2, CabW - 14, ViewH + 4);

            // ビロード枠右端スクロールバー
            DrawCabinetScrollbar(p, 279, GridTop, GridBot, _contentH, ViewH, _itemScroll, GalleryArt.VelRec);

            // 下部ガイド
            GalleryArt.TextOut(p, KeyGlyph.Up + KeyGlyph.Down + KeyGlyph.Left + KeyGlyph.Right + " 選ぶ  ホイール 送る", 22, 240, GalleryArt.DimC);

            // 右: 常設画鋲留め羊皮紙鑑定票
            DrawItemAppraisalCard(p, glintTick);
        }

        private void DrawItemAppraisalCard(KitPix p, int glintTick)
        {
            GalleryArt.DrawParchmentCard(p, CardX, CardY, CardW, CardH, pinned: true);
            _hits.Add(new Hit { r = new RectInt(CardX, CardY, CardW, CardH), kind = HitKind.DetailCard });

            GalleryArt.TextInk(p, "標本鑑定票", CardX + 14, CardY + 8, GalleryArt.InkHead);

            if (_cells.Count == 0)
            {
                p.Rect(CardX + 10, CardY + 23, CardW - 20, 1, GalleryArt.ParchShd);
                GalleryArt.TextInk(p, "収録品なし", CardX + 14, CardY + 34, GalleryArt.InkDim);
                return;
            }

            var c = _cells[Mathf.Clamp(_itemSel, 0, _cells.Count - 1)];
            bool hasSimple = c.owned && c.card.HasSimpleToggle;
            if (hasSimple)
            {
                GalleryArt.DrawParchmentDescToggle(p, CardX + CardW - 68, CardY + 7, ItemCardInfo.SimpleDescMode, IsHover(HitKind.DescToggle, 0), out var dtR);
                _hits.Add(new Hit { r = dtR, kind = HitKind.DescToggle });
            }
            p.Rect(CardX + 10, CardY + 23, CardW - 20, 1, GalleryArt.ParchShd);

            if (!c.owned)
            {
                DrawSpecimenCell(p, c, CardX + 12, CardY + 30, ItemCell, false, false, glintTick, onParchment: true);
                GalleryArt.TextInk(p, AchievementService.MaskText, CardX + 54, CardY + 32, GalleryArt.InkHead);
                GalleryArt.TextInk(p, "未発見の標本", CardX + 54, CardY + 48, GalleryArt.InkSub);
                p.Rect(CardX + 10, CardY + 74, CardW - 20, 1, GalleryArt.ParchShd);
                GalleryArt.TextInk(p, "まだ手に入れていない。", CardX + 12, CardY + 84, GalleryArt.InkDim);
                GalleryArt.TextInk(p, "探索で発見すると", CardX + 12, CardY + 100, GalleryArt.InkDim);
                GalleryArt.TextInk(p, "鑑定記録が記される。", CardX + 12, CardY + 114, GalleryArt.InkDim);
                return;
            }

            // 上段: 36×36 暗色台紙標本 + 名称・分類・簡潔付記
            DrawSpecimenCell(p, c, CardX + 12, CardY + 30, ItemCell, false, false, glintTick, onParchment: true);
            const int tx = CardX + 54;
            const int nameW = CardW - 64;
            GalleryArt.TextInk(p, Game2DJpFont.Clip(c.card.name, nameW), tx, CardY + 30, GalleryArt.InkMain);
            GalleryArt.TextInk(p, Game2DJpFont.Clip(KindLabel(c.card), nameW), tx, CardY + 45, GalleryArt.InkHead);
            string subMeta = BuildCompactMeta(c.card);
            if (!string.IsNullOrEmpty(subMeta))
                GalleryArt.TextInk(p, Game2DJpFont.Clip(subMeta, nameW), tx, CardY + 58, GalleryArt.InkSub);
            p.Rect(CardX + 10, CardY + 74, CardW - 20, 1, GalleryArt.ParchShd);

            // 中段: スクロール可能な効果・武器技・フレーバー
            int bodyW = CardW - 28;
            var ls = DetailLines(c, bodyW);
            const int bodyTop = CardY + 80;
            const int bodyBot = CardY + CardH - 24;
            const int LH = 14;
            int nl = Mathf.Max(1, (bodyBot - bodyTop) / LH);
            _detailScroll = Mathf.Clamp(_detailScroll, 0, Mathf.Max(0, ls.Count - nl));

            for (int i = 0; i < nl && _detailScroll + i < ls.Count; i++)
            {
                var l = ls[_detailScroll + i];
                int ty = bodyTop + i * LH;
                if (l.Value == -1)
                {
                    p.Rect(CardX + 10, ty + 6, CardW - 20, 1, GalleryArt.ParchDk);
                    continue;
                }
                if (string.IsNullOrEmpty(l.Key)) continue;
                if (l.Value == 5)
                {
                    int e = l.Key.IndexOf('〉');
                    if (l.Key.StartsWith("〈") && e > 0)
                    {
                        int nx = CardX + 12 + GalleryArt.TextInk(p, l.Key.Substring(0, e + 1), CardX + 12, ty, GalleryArt.InkHead);
                        GalleryArt.TextInk(p, l.Key.Substring(e + 1), nx, ty, GalleryArt.InkMain);
                        continue;
                    }
                    GalleryArt.TextInk(p, l.Key, CardX + 12, ty, GalleryArt.InkMain);
                }
                else if (l.Value == 2) TermLineParchment(p, l.Key, CardX + 12, ty);
                else GalleryArt.TextInk(p, l.Key, CardX + 12, ty, l.Value == 3 ? GalleryArt.InkDim : GalleryArt.InkSub);
            }
            if (ls.Count > nl)
                GalleryArt.DrawParchmentScrollbar(p, CardX + CardW - 9, bodyTop, bodyTop + nl * LH - 2, ls.Count, nl, _detailScroll);

            // 下部フッタ
            p.Rect(CardX + 10, CardY + CardH - 22, CardW - 20, 1, GalleryArt.ParchShd);
            string foot = hasSimple ? "Tab 簡易/詳細  用語クリック" : "ホイール 詳細送り  用語クリック";
            GalleryArt.TextInk(p, Game2DJpFont.Clip(foot, CardW - 22), CardX + 12, CardY + CardH - 17, GalleryArt.InkSub);
        }

        private static string KindLabel(ItemCardInfo c) { string r = ItemCardInfo.RarityName(c.rarity); return r != null ? c.kindLabel + " / " + r : c.kindLabel; }

        private static string BuildCompactMeta(ItemCardInfo c)
        {
            string rName = ItemCardInfo.RarityName(c.rarity);
            string combined = rName != null ? c.kindLabel + "・" + rName : c.kindLabel;
            string res = "";
            foreach (var part in c.MetaParts())
            {
                if (part == c.kindLabel || part == rName || part == combined) continue;
                res = res.Length == 0 ? part : res + " " + part;
            }
            return res;
        }

        private void DrawSpecimenCell(KitPix q, Cell c, int x, int y, int s, bool focused, bool hovered, int glintTick, bool onParchment)
        {
            int k = Mathf.Max(1, s / InventoryLayout.Cell), inner = s - 2 * k;
            var ic = Game2DKit.ItemIcon(c.card.iconId);
            if (ic != null && ic.px == null) ic = null;

            if (onParchment) GalleryArt.DrawDarkMount(q, x, y, s);
            else q.Rect(x, y, s, s, GalleryArt.VelRec);

            if (c.owned)
            {
                if (ic != null) q.Sprite(ic, x + k, y + k, inner, inner);
                else if (!string.IsNullOrEmpty(c.card.glyph))
                {
                    int gw = Game2DJpFont.Width(c.card.glyph) * k;
                    Game2DJpFont.DrawLarge(q, c.card.glyph, x + (s - gw) / 2, y + (s - Game2DJpFont.Cell * k) / 2, k, 0, GalleryArt.Bone);
                }
                var fr = c.card.rarity >= 0 ? Game2DKit.RarityFrame((ItemSystem.ItemRarity)c.card.rarity) : null;
                if (fr != null)
                {
                    q.Sprite(fr, x, y, s, s);
                    if (c.card.rarity == (int)ItemSystem.ItemRarity.LEGENDARY && fr.w > 0 && s % fr.w == 0)
                    {
                        if (s == fr.w) Game2DKit.FrameGlint(q, fr, x, y, glintTick);
                        else
                        {
                            if (_glintBuf == null || _glintBuf.w != fr.w || _glintBuf.h != fr.h) _glintBuf = new KitPix(fr.w, fr.h);
                            _glintBuf.Clear();
                            Game2DKit.FrameGlint(_glintBuf, fr, 0, 0, glintTick);
                            int u = s / fr.w;
                            for (int gy = 0; gy < fr.h; gy++)
                                for (int gx = 0; gx < fr.w; gx++)
                                {
                                    var gc = _glintBuf.px[(fr.h - 1 - gy) * fr.w + gx];
                                    if (gc.a >= 128) q.Rect(x + gx * u, y + gy * u, u, u, gc);
                                }
                        }
                        _glintDrawn = true;
                    }
                }
                else GalleryArt.Frame1(q, x, y, s, s, GalleryArt.DimC);
            }
            else
            {
                q.Rect(x + 1, y + 1, s - 2, s - 2, onParchment ? new Color32(36, 28, 22, 255) : new Color32(14, 18, 17, 255));
                if (ic != null) Silhouette(q, ic, x + k, y + k, inner, inner, onParchment ? new Color32(62, 50, 40, 255) : new Color32(28, 34, 32, 255));
                else
                {
                    const string g = "？"; int gw = Game2DJpFont.Width(g) * k;
                    Game2DJpFont.DrawLarge(q, g, x + (s - gw) / 2, y + (s - Game2DJpFont.Cell * k) / 2, k, 0, GalleryArt.OffC);
                }
                GalleryArt.Frame1(q, x, y, s, s, onParchment ? new Color32(84, 68, 52, 255) : new Color32(48, 56, 52, 255));
            }

            if (focused)
            {
                GalleryArt.Frame1(q, x - 2, y - 2, s + 4, s + 4, GalleryArt.Edge);
                GalleryArt.Frame1(q, x - 1, y - 1, s + 2, s + 2, GalleryArt.Gold2);
                q.Set(x - 2, y - 2, GalleryArt.BrassSpec); q.Set(x + s + 1, y - 2, GalleryArt.BrassSpec);
                q.Set(x - 2, y + s + 1, GalleryArt.BrassSpec); q.Set(x + s + 1, y + s + 1, GalleryArt.BrassSpec);
            }
            else if (hovered)
            {
                GalleryArt.Frame1(q, x - 1, y - 1, s + 2, s + 2, GalleryArt.Bone);
            }
        }

        private static List<KeyValuePair<string, int>> DetailLines(Cell c, int w)
        {
            var l = new List<KeyValuePair<string, int>>();
            void Add(string s, int role) { foreach (var x in Game2DJpFont.Lines(s, w)) l.Add(new KeyValuePair<string, int>(x, role)); }
            void Sep() { if (l.Count > 0 && l[l.Count - 1].Value != -1) l.Add(new KeyValuePair<string, int>("", -1)); }

            string actDesc = c.card.ActiveDescription;
            if (!string.IsNullOrEmpty(actDesc)) Add(actDesc, 2);
            if (c.skills != null && c.skills.Count > 0)
            {
                Sep();
                foreach (var ps in c.skills) Add("〈" + ps.skillName + "〉 " + ps.ResolveDescription(ItemCardInfo.SimpleDescMode), 5);
            }
            if (!string.IsNullOrEmpty(c.card.flavor))
            {
                Sep();
                Add(c.card.flavor, 3);
            }
            return l;
        }

        private void ClampItemScroll() => _itemScroll = Mathf.Clamp(_itemScroll, 0, Mathf.Max(0, _contentH - ViewH));

        private void RevealItem()
        {
            if (_cells.Count == 0) return;
            var c = _cells[Mathf.Clamp(_itemSel, 0, _cells.Count - 1)];
            int top = c.y - 2, bot = c.y + c.s + 2;
            var sec = _secs[c.sec];
            if (c.y - sec.y - HeadH < c.s) top = sec.y;
            if (top < _itemScroll) _itemScroll = top;
            else if (bot > _itemScroll + ViewH) _itemScroll = bot - ViewH;
            ClampItemScroll();
        }

        private void JumpToSection(int secIdx)
        {
            if (secIdx < 0 || secIdx >= _secs.Count) return;
            var sec = _secs[secIdx];
            _itemSel = Mathf.Clamp(sec.firstCell, 0, Mathf.Max(0, _cells.Count - 1));
            _detailScroll = 0;
            _itemScroll = sec.y;
            ClampItemScroll();
            Game2DSfx.Play("ui_click");
        }

        private int VerticalNeighbor(int dir)
        {
            var cur = _cells[_itemSel];
            int cx = cur.x + cur.s / 2, cy = cur.y + cur.s / 2, bestRow = int.MinValue, best = -1, bestDx = int.MaxValue;
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < _cells.Count; i++)
                {
                    var c = _cells[i]; int ccy = c.y + c.s / 2;
                    if (dir < 0 ? ccy >= cy : ccy <= cy) continue;
                    int rowKey = dir < 0 ? c.y : -c.y;
                    if (pass == 0) { if (rowKey > bestRow) bestRow = rowKey; continue; }
                    if (rowKey != bestRow) continue;
                    int dx = Mathf.Abs(c.x + c.s / 2 - cx);
                    if (dx < bestDx) { bestDx = dx; best = i; }
                }
            return best;
        }

        // ============================================================
        //  本 (Books — 案 C1: 暗室書庫上の見開き古書 + 真紅栞リボン)
        // ============================================================

        private void DrawBooks(KitPix p)
        {
            var all = WorldVignettes.All;
            int n = all.Count;
            DrawSubPageNav(p, 1, BookOpenCount() + "/" + n);
            GalleryArt.DrawOpenBookSpread(p);

            _bookSel = Mathf.Clamp(_bookSel, 0, Mathf.Max(0, n - 1));
            _hits.Add(new Hit { r = new RectInt(GalleryArt.BookX, GalleryArt.BookY, GalleryArt.BookW / 2, GalleryArt.BookH), kind = HitKind.BookList });
            _hits.Add(new Hit { r = new RectInt(GalleryArt.BookX + GalleryArt.BookW / 2, GalleryArt.BookY, GalleryArt.BookW / 2, GalleryArt.BookH), kind = HitKind.BookBody });

            // 左頁: 目次
            GalleryArt.TextInk(p, "書庫の記録", BookTocX, 36, GalleryArt.InkHead);
            GalleryArt.TextInkR(p, BookOpenCount() + " / " + n, BookTocX + BookTocW, 36, GalleryArt.InkDim);
            p.Rect(BookTocX, 50, BookTocW, 1, GalleryArt.ParchShd);

            if (_bookSel < _bookListTop) _bookListTop = _bookSel;
            else if (_bookSel >= _bookListTop + BookTocRows) _bookListTop = _bookSel - BookTocRows + 1;
            _bookListTop = Mathf.Clamp(_bookListTop, 0, Mathf.Max(0, n - BookTocRows));

            for (int i = 0; i < BookTocRows && _bookListTop + i < n; i++)
            {
                int k = _bookListTop + i;
                int ry = BookTocTop + i * BookTocPitch;
                var v = all[k];
                bool open = VignetteUnlockState.IsUnlocked(v);
                bool sel = k == _bookSel;
                bool hv = !sel && IsHover(HitKind.BookRow, k);
                if (sel)
                {
                    p.Rect(BookTocX - 2, ry - 1, BookTocW + 2, 15, GalleryArt.ParchSel);
                    p.Rect(BookTocX - 2, ry - 1, 3, 15, GalleryArt.WaxMid);
                    p.Rect(BookTocX - 2, ry + 13, BookTocW + 2, 1, GalleryArt.ParchShd);
                }
                else if (hv)
                {
                    GalleryArt.Frame1(p, BookTocX - 2, ry - 1, BookTocW + 2, 15, GalleryArt.ParchShd);
                }
                string no = (k + 1).ToString("00");
                GalleryArt.TextInk(p, no, BookTocX + 4, ry + 1, sel ? GalleryArt.InkHead : (open ? GalleryArt.InkDim : GalleryArt.ParchShd));
                string ttl = open ? v.title : AchievementService.MaskText;
                GalleryArt.TextInk(p, Game2DJpFont.Clip(ttl, BookTocW - 28), BookTocX + 22, ry + 1,
                    sel ? (open ? GalleryArt.InkMain : GalleryArt.InkSub) : (open ? GalleryArt.InkSub : GalleryArt.InkDim));
                if (open) p.Set(BookTocX + BookTocW - 4, ry + 6, sel ? GalleryArt.WaxMid : GalleryArt.ParchShd);
                _hits.Add(new Hit { r = new RectInt(BookTocX - 2, ry - 1, BookTocW + 2, BookTocPitch), kind = HitKind.BookRow, idx = k });
            }
            if (n > BookTocRows)
                GalleryArt.DrawParchmentScrollbar(p, BookTocX + BookTocW + 2, BookTocTop, BookTocTop + BookTocRows * BookTocPitch - 4, n, BookTocRows, _bookListTop);
            GalleryArt.TextInk(p, KeyGlyph.Up + KeyGlyph.Down + " 選ぶ   " + KeyGlyph.Right + " 本文へ", BookTocX, 220, GalleryArt.InkDim);

            // 右頁: 本文
            if (n > 0)
            {
                var cur = all[_bookSel];
                bool curOpen = VignetteUnlockState.IsUnlocked(cur);
                string epMark = "第 " + (_bookSel + 1) + " 篇";
                int epW = Game2DJpFont.Width(epMark);
                GalleryArt.TextInk(p, Game2DJpFont.Clip(curOpen ? cur.title : AchievementService.MaskText, BookBodyW - epW - 6), BookBodyX, 36, GalleryArt.InkHead);
                GalleryArt.TextInkR(p, epMark, BookBodyX + BookBodyW, 36, GalleryArt.InkDim);
                p.Rect(BookBodyX, 50, BookBodyW, 1, GalleryArt.ParchShd);

                const int LH = 14;
                int nl = Mathf.Max(1, (BookBodyBot - BookBodyTop) / LH);
                if (!curOpen)
                {
                    var hl = Game2DJpFont.Lines(VignetteUnlockState.Hint(cur), BookBodyW);
                    for (int i = 0; i < hl.Count && i < nl; i++)
                        GalleryArt.TextInk(p, hl[i], BookBodyX, BookBodyTop + i * LH, GalleryArt.InkSub);
                    GalleryArt.TextInk(p, "まだ読めない", BookBodyX, 220, GalleryArt.InkDim);
                }
                else
                {
                    var ls = BookLines(cur, BookBodyW);
                    _bookScroll = Mathf.Clamp(_bookScroll, 0, Mathf.Max(0, ls.Count - nl));
                    for (int i = 0; i < nl && _bookScroll + i < ls.Count; i++)
                        GalleryArt.TextInk(p, ls[_bookScroll + i], BookBodyX, BookBodyTop + i * LH, GalleryArt.InkMain);
                    GalleryArt.DrawParchmentScrollbar(p, BookBodyX + BookBodyW + 4, BookBodyTop, BookBodyTop + nl * LH - 2, ls.Count, nl, _bookScroll);
                    GalleryArt.TextInk(p, KeyGlyph.Up + KeyGlyph.Down + " スクロール   " + KeyGlyph.Left + " 目次へ", BookBodyX, 220, GalleryArt.InkDim);
                }
            }

            if (IsFlipping)
            {
                float u = Mathf.Clamp01((Time.unscaledTime - _flipT0) / GalleryArt.FlipDuration);
                GalleryArt.DrawFlipOverlay(p, u, _flipDir);
            }
        }

        private WorldVignettes.Vignette _linesFor; private int _linesW = -1, _linesAdv = -1; private List<string> _lines;
        private List<string> BookLines(WorldVignettes.Vignette v, int w)
        {
            int adv = Game2DJpFont.Advance('あ');
            if (_lines == null || _linesFor != v || _linesW != w || _linesAdv != adv)
            {
                _lines = Game2DJpFont.Lines(v.body ?? "", w);
                _linesFor = v; _linesW = w; _linesAdv = adv;
            }
            return _lines;
        }

        private static int BookBodyLinesVisible() => Mathf.Max(1, (BookBodyBot - BookBodyTop) / 14);

        // ============================================================
        //  手引き (Handbook — 案 C1: 同じ古紙見開き本で 38 節を閲覧)
        // ============================================================

        private Game2DTutorialText.Entry _hbLinesFor; private int _hbLinesW = -1, _hbLinesAdv = -1;
        private List<Game2DTutorialText.ReaderLine> _hbLines;

        private List<Game2DTutorialText.ReaderLine> HandbookLines(Game2DTutorialText.Entry e, int w)
        {
            int adv = Game2DJpFont.Advance('あ');
            if (_hbLines == null || _hbLinesFor != e || _hbLinesW != w || _hbLinesAdv != adv)
            {
                _hbLines = Game2DTutorialText.BuildReaderLines(e, w);
                _hbLinesFor = e; _hbLinesW = w; _hbLinesAdv = adv;
            }
            return _hbLines;
        }

        private int MaxHandbookScroll()
        {
            var all = Game2DTutorialText.All;
            if (all.Length == 0) return 0;
            var cur = all[Mathf.Clamp(_hbSel, 0, all.Length - 1)];
            return Mathf.Max(0, HandbookLines(cur, BookBodyW).Count - BookBodyLinesVisible());
        }

        private void DrawHandbook(KitPix p)
        {
            var all = Game2DTutorialText.All;
            int n = all.Length;
            DrawSubPageNav(p, 3, n + "節");
            GalleryArt.DrawOpenBookSpread(p);

            _hbSel = Mathf.Clamp(_hbSel, 0, Mathf.Max(0, n - 1));
            _hits.Add(new Hit { r = new RectInt(GalleryArt.BookX, GalleryArt.BookY, GalleryArt.BookW / 2, GalleryArt.BookH), kind = HitKind.HandbookList });
            _hits.Add(new Hit { r = new RectInt(GalleryArt.BookX + GalleryArt.BookW / 2, GalleryArt.BookY, GalleryArt.BookW / 2, GalleryArt.BookH), kind = HitKind.HandbookBody });

            // 左頁: 目次
            GalleryArt.TextInk(p, "探索の手引き", BookTocX, 36, GalleryArt.InkHead);
            GalleryArt.TextInkR(p, n + " 節", BookTocX + BookTocW, 36, GalleryArt.InkDim);
            p.Rect(BookTocX, 50, BookTocW, 1, GalleryArt.ParchShd);

            if (_hbSel < _hbListTop) _hbListTop = _hbSel;
            else if (_hbSel >= _hbListTop + BookTocRows) _hbListTop = _hbSel - BookTocRows + 1;
            _hbListTop = Mathf.Clamp(_hbListTop, 0, Mathf.Max(0, n - BookTocRows));

            for (int i = 0; i < BookTocRows && _hbListTop + i < n; i++)
            {
                int k = _hbListTop + i;
                int ry = BookTocTop + i * BookTocPitch;
                bool sel = k == _hbSel;
                bool hv = !sel && IsHover(HitKind.HandbookRow, k);
                if (sel)
                {
                    p.Rect(BookTocX - 2, ry - 1, BookTocW + 2, 15, GalleryArt.ParchSel);
                    p.Rect(BookTocX - 2, ry - 1, 3, 15, GalleryArt.WaxMid);
                    p.Rect(BookTocX - 2, ry + 13, BookTocW + 2, 1, GalleryArt.ParchShd);
                }
                else if (hv)
                {
                    GalleryArt.Frame1(p, BookTocX - 2, ry - 1, BookTocW + 2, 15, GalleryArt.ParchShd);
                }
                string no = (k + 1).ToString("00");
                GalleryArt.TextInk(p, no, BookTocX + 4, ry + 1, sel ? GalleryArt.InkHead : GalleryArt.InkDim);
                GalleryArt.TextInk(p, Game2DJpFont.Clip(all[k].title, BookTocW - 26), BookTocX + 22, ry + 1, sel ? GalleryArt.InkMain : GalleryArt.InkSub);
                _hits.Add(new Hit { r = new RectInt(BookTocX - 2, ry - 1, BookTocW + 2, BookTocPitch), kind = HitKind.HandbookRow, idx = k });
            }
            if (n > BookTocRows)
                GalleryArt.DrawParchmentScrollbar(p, BookTocX + BookTocW + 2, BookTocTop, BookTocTop + BookTocRows * BookTocPitch - 4, n, BookTocRows, _hbListTop);
            GalleryArt.TextInk(p, KeyGlyph.Up + KeyGlyph.Down + " 選ぶ   " + KeyGlyph.Right + " 本文へ", BookTocX, 220, GalleryArt.InkDim);

            // 右頁: 節本文
            if (n > 0)
            {
                var cur = all[_hbSel];
                string idxMark = (_hbSel + 1) + " / " + n;
                int idxW = Game2DJpFont.Width(idxMark);
                GalleryArt.TextInk(p, Game2DJpFont.Clip(cur.title, BookBodyW - idxW - 6), BookBodyX, 36, GalleryArt.InkHead);
                GalleryArt.TextInkR(p, idxMark, BookBodyX + BookBodyW, 36, GalleryArt.InkDim);
                p.Rect(BookBodyX, 50, BookBodyW, 1, GalleryArt.ParchShd);

                const int LH = 14;
                int nl = Mathf.Max(1, (BookBodyBot - BookBodyTop) / LH);
                var ls = HandbookLines(cur, BookBodyW);
                _hbScroll = Mathf.Clamp(_hbScroll, 0, Mathf.Max(0, ls.Count - nl));
                for (int i = 0; i < nl && _hbScroll + i < ls.Count; i++)
                    DrawEmLineParchment(p, ls[_hbScroll + i], BookBodyX, BookBodyTop + i * LH);
                GalleryArt.DrawParchmentScrollbar(p, BookBodyX + BookBodyW + 4, BookBodyTop, BookBodyTop + nl * LH - 2, ls.Count, nl, _hbScroll);
                GalleryArt.TextInk(p, KeyGlyph.Up + KeyGlyph.Down + " スクロール   " + KeyGlyph.Left + " 目次へ", BookBodyX, 220, GalleryArt.InkDim);
            }

            if (IsFlipping)
            {
                float u = Mathf.Clamp01((Time.unscaledTime - _flipT0) / GalleryArt.FlipDuration);
                GalleryArt.DrawFlipOverlay(p, u, _flipDir);
            }
        }

        private static void DrawEmLineParchment(KitPix p, Game2DTutorialText.ReaderLine ln, int x, int y)
        {
            if (string.IsNullOrEmpty(ln.text)) return;
            if (ln.dim || ln.em == null)
            {
                GalleryArt.TextInk(p, ln.text, x, y, ln.dim ? GalleryArt.InkDim : GalleryArt.InkMain);
                return;
            }
            int cx = x, i = 0, len = ln.text.Length;
            while (i < len)
            {
                bool on = i < ln.em.Length && ln.em[i];
                int j = i + 1;
                while (j < len && (j < ln.em.Length && ln.em[j]) == on) j++;
                cx += GalleryArt.TextInk(p, ln.text.Substring(i, j - i), cx, y, on ? GalleryArt.InkHead : GalleryArt.InkMain);
                i = j;
            }
        }

        // ============================================================
        //  実績 (Achievements — 案 C2: 深紅フェルト勲章ボード + 真鍮額 + 羊皮紙条件票)
        // ============================================================

        private void RevealAch()
        {
            if (_achDefs.Count == 0) return;
            int r = _achRowOf[Mathf.Clamp(_achSel, 0, _achDefs.Count - 1)];
            int want = r > 0 && _achRows[r - 1].def == null ? r - 1 : r;
            if (want < _achTop) _achTop = want;
            else if (r >= _achTop + AchListRows) _achTop = r - AchListRows + 1;
            _achTop = Mathf.Clamp(_achTop, 0, Mathf.Max(0, _achRows.Count - AchListRows));
        }

        private void DrawAch(KitPix p)
        {
            DrawSubPageNav(p, 2, AchievementService.UnlockedCount() + "/" + AchievementCatalog.All.Count);

            // 左: 深紅フェルト木製勲章ボード
            GalleryArt.DrawWoodenCabinet(p, AchBoardX, AchBoardY, AchBoardW, AchBoardH, GalleryArt.FeltHi, GalleryArt.FeltMid, GalleryArt.FeltDk);
            _hits.Add(new Hit { r = new RectInt(AchBoardX, AchBoardY, AchBoardW, AchBoardH), kind = HitKind.AchList });

            _achTop = Mathf.Clamp(_achTop, 0, Mathf.Max(0, _achRows.Count - AchListRows));
            for (int i = 0; i < AchListRows && _achTop + i < _achRows.Count; i++)
            {
                var row = _achRows[_achTop + i];
                int ry = AchRowTop + i * AchRowPitch;
                if (row.def == null)
                {
                    int nx = 22 + GalleryArt.TextOut(p, AchievementCatalog.CategoryName(row.cat), 22, ry + 1, GalleryArt.BrassHi);
                    p.Rect(nx + 6, ry + 7, Mathf.Max(0, 234 - (nx + 6)), 1, GalleryArt.BrassDk);
                    continue;
                }
                int k = row.defIdx;
                bool sel = k == _achSel;
                bool hv = !sel && IsHover(HitKind.AchRow, k);
                bool got = AchievementService.IsUnlocked(row.def.id);
                bool masked = AchievementService.IsMasked(row.def);
                if (sel)
                {
                    p.Box(19, ry - 1, 216, 16, new Color32(66, 36, 26, 255), GalleryArt.BrassHi);
                    p.Rect(20, ry, 2, 14, GalleryArt.Gold2);
                }
                else if (hv)
                {
                    GalleryArt.Frame1(p, 19, ry - 1, 216, 16, GalleryArt.BrassMid);
                }
                GalleryArt.DrawAchPip(p, 27, ry + 6, got, row.def.hidden);
                Color32 col = sel ? (masked ? GalleryArt.DimC : GalleryArt.Gold2) : (got ? GalleryArt.Bone : (masked ? GalleryArt.OffC : GalleryArt.DimC));
                GalleryArt.TextOut(p, Game2DJpFont.Clip(AchievementService.ShownName(row.def), 192), 38, ry + 1, col);
                _hits.Add(new Hit { r = new RectInt(19, ry - 1, 216, AchRowPitch), kind = HitKind.AchRow, idx = k });
            }
            DrawCabinetScrollbar(p, 239, AchRowTop, AchRowTop + AchListRows * AchRowPitch - 4, _achRows.Count, AchListRows, _achTop, GalleryArt.FeltDk);

            // 右上: 真鍮勲章額 + 封蝋
            GalleryArt.DrawBrassPlate(p, AchPlaqueX, AchPlaqueY, AchPlaqueW, AchPlaqueH, active: true, fill: new Color32(36, 22, 18, 255));
            // 右下: 画鋲留め羊皮紙条件票
            GalleryArt.DrawParchmentCard(p, AchCardX, AchCardY, AchCardW, AchCardH, pinned: true);

            if (_achDefs.Count == 0) return;
            var d = _achDefs[Mathf.Clamp(_achSel, 0, _achDefs.Count - 1)];
            bool g = AchievementService.IsUnlocked(d.id);
            GalleryArt.DrawWaxSeal(p, AchPlaqueX + 30, AchPlaqueY + 46, 18, g);

            const int tx = AchPlaqueX + 58;
            const int tw = AchPlaqueW - 66;
            GalleryArt.TextOut(p, AchievementCatalog.CategoryName(d.category), tx, AchPlaqueY + 8, GalleryArt.BrassHi);

            var titleLines = Game2DJpFont.Lines(AchievementService.ShownName(d), tw);
            int ty = AchPlaqueY + 23;
            int shownTitle = Mathf.Min(2, titleLines.Count);
            for (int i = 0; i < shownTitle; i++)
            {
                GalleryArt.TextOut(p, titleLines[i], tx, ty, g ? GalleryArt.Gold2 : GalleryArt.DimC);
                ty += 13;
            }
            if (shownTitle == 0) ty += 13;

            // 状態ピル + 隠し実績ピル
            int pillY = Mathf.Max(ty + 3, AchPlaqueY + 42);
            int sx = tx + DrawStatusPill(p, tx, pillY, g ? "取得済み" : "未取得",
                g ? GalleryArt.GainFill : new Color32(28, 24, 22, 255),
                g ? GalleryArt.GainRim : GalleryArt.OffC,
                g ? GalleryArt.GainTxt : GalleryArt.DimC);
            if (d.hidden)
                DrawStatusPill(p, sx + 5, pillY, "隠し実績", GalleryArt.BossFill, GalleryArt.BossRim, GalleryArt.BossRim);

            var at = g ? AchievementService.UnlockedAtUtc(d.id) : null;
            if (at.HasValue && pillY + 18 <= AchPlaqueY + AchPlaqueH - 13)
                GalleryArt.TextOut(p, "取得 " + at.Value.ToLocalTime().ToString("yyyy-MM-dd"), tx, pillY + 19, GalleryArt.DimC);

            // 右下羊皮紙: 実データの達成条件のみ記載
            GalleryArt.TextInk(p, "達成条件", AchCardX + 14, AchCardY + 12, GalleryArt.InkHead);
            p.Rect(AchCardX + 12, AchCardY + 27, AchCardW - 24, 1, GalleryArt.ParchShd);
            int cy = AchCardY + 36;
            int cw = AchCardW - 28;
            foreach (var ln in Game2DJpFont.Lines(AchievementService.ShownDescription(d), cw))
            {
                if (cy + 14 > AchCardY + AchCardH - 26) break;
                GalleryArt.TextInk(p, ln, AchCardX + 14, cy, g ? GalleryArt.InkMain : GalleryArt.InkSub);
                cy += 15;
            }
            p.Rect(AchCardX + 12, AchCardY + AchCardH - 26, AchCardW - 24, 1, GalleryArt.ParchShd);
            GalleryArt.TextInk(p, KeyGlyph.Up + KeyGlyph.Down + " 実績を選ぶ   1〜4 章切替", AchCardX + 14, AchCardY + AchCardH - 19, GalleryArt.InkDim);
        }

        private static int DrawStatusPill(KitPix p, int x, int y, string label, Color32 fill, Color32 rim, Color32 fg)
        {
            int pw = Game2DJpFont.Width(label) + 10;
            p.Box(x, y, pw, 15, fill, rim);
            GalleryArt.TextOut(p, label, x + 5, y + 1, fg);
            return pw;
        }

        // ============================================================
        //  操作 (Keys / Pointer / Wheel)
        // ============================================================

        public bool Keys()
        {
            bool esc = Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.Backspace);
            bool ok = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space);
            bool lf = Input.GetKeyDown(KeyCode.LeftArrow), rt = Input.GetKeyDown(KeyCode.RightArrow), up = Input.GetKeyDown(KeyCode.UpArrow), dn = Input.GetKeyDown(KeyCode.DownArrow);
            bool pu = Input.GetKeyDown(KeyCode.PageUp), pd = Input.GetKeyDown(KeyCode.PageDown);

            // 1〜4 キーは入口・4 章のどこからでも直接ジャンプ
            for (int k = 0; k < 4; k++)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1 + k) || Input.GetKeyDown(KeyCode.Keypad1 + k))
                {
                    var target = (Page)(k + 1);
                    if (page != target) { _entrySel = k; Go(target); return true; }
                    return false;
                }
            }

            switch (page)
            {
                case Page.Entry:
                    if (esc) { closeRequested = true; return true; }
                    if (lf || rt) { int s = Mathf.Clamp(_entrySel + (lf ? -1 : 1), 0, 3); if (s != _entrySel) { _entrySel = s; Game2DSfx.Play("ui_click"); } return true; }
                    if (ok) { Go((Page)(_entrySel + 1)); return true; }
                    return false;

                case Page.Items:
                    if (esc) { Back(); return true; }
                    if (_cells.Count == 0) return false;
                    if (Input.GetKeyDown(KeyCode.Tab)) { ItemCardInfo.ToggleSimpleDescMode(); _detailScroll = 0; Game2DSfx.Play("ui_click"); return true; }
                    if (pu || pd) { _detailScroll = Mathf.Max(0, _detailScroll + (pu ? -3 : 3)); return true; }
                    int to = _itemSel;
                    if (lf) to = Mathf.Max(0, _itemSel - 1);
                    else if (rt) to = Mathf.Min(_cells.Count - 1, _itemSel + 1);
                    else if (up || dn) { int j = VerticalNeighbor(up ? -1 : 1); if (j >= 0) to = j; }
                    else return false;
                    if (to != _itemSel) { _itemSel = to; _detailScroll = 0; Game2DSfx.Play("ui_hover", 0.7f); }
                    RevealItem();
                    return true;

                case Page.Books:
                {
                    int n = WorldVignettes.All.Count;
                    if (esc) { Back(); return true; }
                    if (_bookBody)
                    {
                        if (lf) { _bookBody = false; Game2DSfx.Play("ui_click"); return true; }
                        int nl = BookBodyLinesVisible();
                        if (up || dn) { _bookScroll += up ? -1 : 1; return true; }
                        if (pu || pd) { _bookScroll += (pu ? -1 : 1) * Mathf.Max(1, nl - 1); return true; }
                        return false;
                    }
                    if ((rt || ok) && n > 0 && VignetteUnlockState.IsUnlocked(WorldVignettes.All[_bookSel])) { _bookBody = true; Game2DSfx.Play("ui_click"); return true; }
                    if (rt || ok) { Game2DSfx.Error(); return true; }
                    if (up || dn)
                    {
                        int s = Mathf.Clamp(_bookSel + (up ? -1 : 1), 0, Mathf.Max(0, n - 1));
                        if (s != _bookSel) { int dir = s > _bookSel ? 1 : -1; _bookSel = s; _bookScroll = 0; TriggerFlip(dir); Game2DSfx.Play("ui_hover", 0.7f); }
                        return true;
                    }
                    return false;
                }

                case Page.Achievements:
                    if (esc) { Back(); return true; }
                    if ((up || dn || pu || pd) && _achDefs.Count > 0)
                    {
                        int step = pu || pd ? AchListRows - 1 : 1;
                        int s = Mathf.Clamp(_achSel + ((up || pu) ? -step : step), 0, _achDefs.Count - 1);
                        if (s != _achSel) { _achSel = s; Game2DSfx.Play("ui_hover", 0.7f); }
                        RevealAch();
                        return true;
                    }
                    return false;

                case Page.Handbook:
                {
                    int n = Game2DTutorialText.All.Length;
                    if (esc) { Back(); return true; }
                    if (_hbBody)
                    {
                        if (lf) { _hbBody = false; Game2DSfx.Play("ui_click"); return true; }
                        int nl = BookBodyLinesVisible();
                        if (up || dn) { _hbScroll = Mathf.Clamp(_hbScroll + (up ? -1 : 1), 0, MaxHandbookScroll()); return true; }
                        if (pu || pd) { _hbScroll = Mathf.Clamp(_hbScroll + (pu ? -1 : 1) * Mathf.Max(1, nl - 1), 0, MaxHandbookScroll()); return true; }
                        return false;
                    }
                    if ((rt || ok) && n > 0) { _hbBody = true; Game2DSfx.Play("ui_click"); return true; }
                    if ((up || dn || pu || pd) && n > 0)
                    {
                        int step = pu || pd ? Mathf.Max(1, BookTocRows - 1) : 1;
                        int s = Mathf.Clamp(_hbSel + ((up || pu) ? -step : step), 0, n - 1);
                        if (s != _hbSel) { int dir = s > _hbSel ? 1 : -1; _hbSel = s; _hbScroll = 0; TriggerFlip(dir); Game2DSfx.Play("ui_hover", 0.7f); }
                        return true;
                    }
                    return false;
                }
            }
            return false;
        }

        private void Go(Page pg)
        {
            var prev = page;
            page = pg; _hover = null; _termHover = null;
            Game2DSfx.Play("ui_confirm");
            if (pg == Page.Items) { _detailScroll = 0; RevealItem(); }
            if (pg == Page.Books) { _bookBody = false; if (prev == Page.Handbook) TriggerFlip(-1); }
            if (pg == Page.Achievements) RevealAch();
            if (pg == Page.Handbook) { _hbBody = false; if (prev == Page.Books) TriggerFlip(1); }
        }

        private void Back() { page = Page.Entry; _hover = null; _termHover = null; Game2DSfx.Play("ui_close"); }

        public bool Pointer(Vector2 dot, bool inside, bool click, float wheel)
        {
            Hit? h = null;
            if (inside)
                for (int i = _hits.Count - 1; i >= 0; i--)
                {
                    var r = _hits[i].r;
                    if (dot.x >= r.x && dot.x < r.x + r.width && dot.y >= r.y && dot.y < r.y + r.height) { h = _hits[i]; break; }
                }
            bool redraw = false;
            RectInt ta = default; string tm = inside ? TermText.At(_terms, Mathf.FloorToInt(dot.x), Mathf.FloorToInt(dot.y), out ta) : null;
            if (tm != _termHover) { _termHover = tm; _termAt = ta; redraw = true; }
            if (inside && TermText.TryOpenTopicOnInput(_termHover, allowLeftClick: true)) return true;
            if (!Same(h, _hover))
            {
                bool clickable = h.HasValue && (h.Value.kind == HitKind.Tile || h.Value.kind == HitKind.Back || h.Value.kind == HitKind.NavTab
                    || h.Value.kind == HitKind.CatChip || h.Value.kind == HitKind.ItemCell || h.Value.kind == HitKind.DescToggle
                    || h.Value.kind == HitKind.BookRow || h.Value.kind == HitKind.AchRow || h.Value.kind == HitKind.HandbookRow);
                if (clickable) Game2DSfx.Play("ui_hover", 0.5f);
                _hover = h; redraw = true;
            }
            if (Mathf.Abs(wheel) > 0.01f && inside) redraw |= Wheel(h, wheel > 0 ? -1 : 1);
            if (!click || !h.HasValue) return redraw;

            var hit = h.Value;
            switch (hit.kind)
            {
                case HitKind.Back: if (page == Page.Entry) closeRequested = true; else Back(); return true;
                case HitKind.Tile: _entrySel = hit.idx; Go((Page)(hit.idx + 1)); return true;
                case HitKind.NavTab:
                    var target = (Page)(hit.idx + 1);
                    if (page != target) { _entrySel = hit.idx; Go(target); return true; }
                    return redraw;
                case HitKind.CatChip: JumpToSection(hit.idx); return true;
                case HitKind.ItemCell:
                    if (_itemSel != hit.idx) { _itemSel = hit.idx; _detailScroll = 0; }
                    Game2DSfx.Play(_cells[hit.idx].owned ? "ui_click" : "ui_hover", 0.8f);
                    return true;
                case HitKind.DescToggle:
                    ItemCardInfo.ToggleSimpleDescMode(); _detailScroll = 0; Game2DSfx.Play("ui_click"); return true;
                case HitKind.BookRow:
                    if (hit.idx != _bookSel) { int dir = hit.idx > _bookSel ? 1 : -1; _bookSel = hit.idx; _bookScroll = 0; TriggerFlip(dir); }
                    _bookBody = false; Game2DSfx.Play("ui_click"); return true;
                case HitKind.BookBody:
                    if (WorldVignettes.All.Count > 0 && VignetteUnlockState.IsUnlocked(WorldVignettes.All[_bookSel]) && !_bookBody) { _bookBody = true; Game2DSfx.Play("ui_click"); return true; }
                    return redraw;
                case HitKind.AchRow: _achSel = hit.idx; Game2DSfx.Play("ui_click"); return true;
                case HitKind.HandbookRow:
                    if (hit.idx != _hbSel) { int dir = hit.idx > _hbSel ? 1 : -1; _hbSel = hit.idx; _hbScroll = 0; TriggerFlip(dir); }
                    _hbBody = false; Game2DSfx.Play("ui_click"); return true;
                case HitKind.HandbookBody:
                    if (Game2DTutorialText.All.Length > 0 && !_hbBody) { _hbBody = true; Game2DSfx.Play("ui_click"); return true; }
                    return redraw;
            }
            return redraw;
        }

        private bool Wheel(Hit? h, int dir)
        {
            var k = h.HasValue ? h.Value.kind : (HitKind)(-1);
            switch (page)
            {
                case Page.Items:
                    if (k == HitKind.DetailCard || k == HitKind.DescToggle) { _detailScroll = Mathf.Max(0, _detailScroll + dir); return true; }
                    _itemScroll += dir * (ItemCell + CellGap) / 2; ClampItemScroll(); return true;
                case Page.Books:
                    if (k == HitKind.BookList || k == HitKind.BookRow)
                    {
                        int n = WorldVignettes.All.Count, s = Mathf.Clamp(_bookSel + dir, 0, Mathf.Max(0, n - 1));
                        if (s != _bookSel) { _bookSel = s; _bookScroll = 0; _bookBody = false; TriggerFlip(dir); }
                        return true;
                    }
                    _bookScroll = Mathf.Max(0, _bookScroll + dir * 2); return true;
                case Page.Achievements:
                    if (k == HitKind.AchList || k == HitKind.AchRow) { _achTop = Mathf.Clamp(_achTop + dir * 2, 0, Mathf.Max(0, _achRows.Count - AchListRows)); return true; }
                    return false;
                case Page.Handbook:
                    if (k == HitKind.HandbookList || k == HitKind.HandbookRow)
                    {
                        int n = Game2DTutorialText.All.Length, s = Mathf.Clamp(_hbSel + dir, 0, Mathf.Max(0, n - 1));
                        if (s != _hbSel) { _hbSel = s; _hbScroll = 0; _hbBody = false; TriggerFlip(dir); }
                        return true;
                    }
                    _hbScroll = Mathf.Clamp(_hbScroll + dir * 2, 0, MaxHandbookScroll()); return true;
            }
            return false;
        }

        private static bool Same(Hit? a, Hit? b) => a.HasValue == b.HasValue && (!a.HasValue || (a.Value.kind == b.Value.kind && a.Value.idx == b.Value.idx));
        private bool IsHover(HitKind k, int idx) => _hover.HasValue && _hover.Value.kind == k && _hover.Value.idx == idx;

        // ============================================================
        //  描画補助
        // ============================================================

        private static int Text(KitPix p, string s, int x, int y, Color32 c)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            Game2DJpFont.Draw((px, py) => p.Rect(px - 1, py - 1, 3, 3, Rim), s, x, y);
            return Game2DJpFont.Draw(p, s, x, y, c);
        }

        private void TermLineParchment(KitPix p, string s, int x, int y)
        {
            int cx = x;
            foreach (var (t, term) in KeywordGlossary.Spans(s))
            {
                int w = GalleryArt.TextInk(p, t, cx, y, term != null ? GalleryArt.InkTerm : GalleryArt.InkMain);
                if (term != null)
                {
                    p.Rect(cx, y + Game2DJpFont.Cell, w, 1, GalleryArt.InkTerm);
                    _terms.Add(new TermText.Hit { r = new RectInt(cx, y, w, Game2DJpFont.LineH), term = term });
                }
                cx += w;
            }
        }

        private static void TextC(KitPix p, string s, int xc, int y, Color32 c) => Text(p, s, xc - Game2DJpFont.Width(s) / 2, y, c);

        private static void Shade(KitPix p, int x, int y, int w, int h, Color32 fill, byte a, Color32? edge)
        {
            int b = 255 - a;
            int i0 = edge.HasValue ? 1 : 0;
            for (int j = i0; j < h - i0; j++)
                for (int i = i0; i < w - i0; i++)
                {
                    int X = x + i, Y = y + j; if (X < 0 || Y < 0 || X >= p.w || Y >= p.h) continue;
                    int k = (p.h - 1 - Y) * p.w + X; var c = p.px[k];
                    p.px[k] = new Color32((byte)((c.r * b + fill.r * a) / 255), (byte)((c.g * b + fill.g * a) / 255), (byte)((c.b * b + fill.b * a) / 255), 255);
                }
            if (edge.HasValue) p.DrawK5bFrame(x, y, w, h, null, MapK5bTint(edge.Value), shadow: true);
        }

        private static Color32 MapK5bTint(Color32 c)
        {
            if (c.r == Edge.r && c.g == Edge.g && c.b == Edge.b) return Game2DKit.K5bGoldMid;
            if (c.r == Ink.r && c.g == Ink.g && c.b == Ink.b) return Game2DKit.K5bGoldHi;
            if (c.r == Dim.r && c.g == Dim.g && c.b == Dim.b) return Game2DKit.K5bAmberHi;
            return c;
        }

        private static void DrawCabinetScrollbar(KitPix p, int x, int y0, int y1, int total, int view, int pos, Color32 wellCol)
        {
            int h = y1 - y0 + 1;
            if (h <= 4 || total <= view) return;
            p.Rect(x, y0, 4, h, wellCol);
            GalleryArt.Frame1(p, x, y0, 4, h, GalleryArt.BrassShd);
            int innerH = h - 2;
            int thumbH = Mathf.Clamp(innerH * view / total, 12, innerH);
            int maxPos = Mathf.Max(1, total - view);
            int thumbY = y0 + 1 + (innerH - thumbH) * Mathf.Clamp(pos, 0, maxPos) / maxPos;
            p.Rect(x + 1, thumbY, 2, thumbH, GalleryArt.BrassHi);
        }

        private static void Silhouette(KitPix q, KitSrc s, int x, int y, int tw, int th, Color32 c)
        {
            for (int j = 0; j < th; j++)
                for (int i = 0; i < tw; i++)
                    if (s.px[(j * s.h / th) * s.w + (i * s.w / tw)].a >= 128) q.Set(x + i, y + j, c);
        }

        private static void Composite(KitPix p, KitPix layer, int x, int y, int w, int h)
        {
            for (int j = Mathf.Max(0, y); j < Mathf.Min(p.h, y + h); j++)
            {
                int row = (p.h - 1 - j) * p.w;
                for (int i = Mathf.Max(0, x); i < Mathf.Min(p.w, x + w); i++)
                {
                    var c = layer.px[row + i]; if (c.a != 0) p.px[row + i] = c;
                }
            }
        }
    }

    /// <summary>
    /// ギャラリーの入口の 4 つのアイコン (各 48×48・品 / 本 / 実績 / 手引き)。
    /// </summary>
    public static class GalleryIcons
    {
        public const string Dir = "Game2D/Gallery/";
        public static readonly string[] Names = { "icon_items", "icon_books", "icon_achievements", "icon_handbook" };
        private static readonly KitSrc[] _cache = new KitSrc[4];
        private static readonly bool[] _tried = new bool[4];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { for (int i = 0; i < 4; i++) { _cache[i] = null; _tried[i] = false; } }

        private static KitSrc Load(int k)
        {
            if (k < 0 || k >= Names.Length) return null;
            if (_tried[k]) return _cache[k];
            _tried[k] = true;
            var a = Resources.Load<TextAsset>(Dir + Names[k] + ".png");
            if (a == null) return null;
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (t.LoadImage(a.bytes)) _cache[k] = KitSrc.From(t);
            else Debug.LogWarning("[GalleryIcons] " + Names[k] + " を読めない");
            if (Application.isPlaying) Object.Destroy(t);
            else Object.DestroyImmediate(t);
            Resources.UnloadAsset(a);
            return _cache[k];
        }

        /// <summary>アイコン k (0 品 / 1 本 / 2 実績 / 3 手引き) を (x, y) に 48×48 で打つ。 on = 選んでいる升。</summary>
        public static void Draw(KitPix p, int k, int x, int y, bool on, Color32 ink, Color32 dim, Color32 off, Color32 sel, Color32 shadow)
        {
            var s = Load(k);
            if (s != null) { p.Sprite(s, x, y, 48, 48); return; }
            Color32 a = on ? ink : dim, b = on ? dim : off, c = on ? sel : shadow;
            switch (k)
            {
                case 0:
                {
                    var poly = new[] { new Vector2Int(10, 18), new Vector2Int(18, 8), new Vector2Int(30, 8), new Vector2Int(38, 18), new Vector2Int(24, 40) };
                    FillPoly(p, x, y, poly, c); PolyLine(p, x, y, poly, a);
                    Line(p, x + 10, y + 18, x + 38, y + 18, a); Line(p, x + 18, y + 8, x + 21, y + 18, b); Line(p, x + 30, y + 8, x + 27, y + 18, b);
                    Line(p, x + 21, y + 18, x + 24, y + 40, b); Line(p, x + 27, y + 18, x + 24, y + 40, b);
                    break;
                }
                case 1:
                    p.Box(x + 11, y + 7, 26, 35, c, a); p.Rect(x + 11, y + 7, 5, 35, b);
                    p.Rect(x + 33, y + 9, 4, 31, shadow); Line(p, x + 33, y + 9, x + 33, y + 39, a);
                    p.Rect(x + 19, y + 14, 12, 1, b); p.Rect(x + 19, y + 19, 12, 1, b); p.Rect(x + 19, y + 14, 1, 6, b); p.Rect(x + 30, y + 14, 1, 6, b);
                    break;
                case 2:
                {
                    var cup = new[] { new Vector2Int(13, 7), new Vector2Int(35, 7), new Vector2Int(33, 22), new Vector2Int(28, 27), new Vector2Int(20, 27), new Vector2Int(15, 22) };
                    FillPoly(p, x, y, cup, c); PolyLine(p, x, y, cup, a);
                    HalfEllipse(p, x + 11, y + 15, 5, 6, -1, a); HalfEllipse(p, x + 37, y + 15, 5, 6, 1, a);
                    p.Rect(x + 22, y + 27, 4, 8, b); p.Box(x + 16, y + 35, 16, 6, c, a);
                    break;
                }
                default:
                    p.Box(x + 5, y + 11, 19, 27, c, a); p.Box(x + 24, y + 11, 19, 27, c, a);
                    p.Rect(x + 23, y + 11, 2, 27, b); p.Rect(x + 5, y + 38, 38, 2, b);
                    p.Rect(x + 9, y + 16, 11, 1, b); p.Rect(x + 9, y + 21, 11, 1, b); p.Rect(x + 9, y + 26, 9, 1, b); p.Rect(x + 9, y + 31, 10, 1, b);
                    p.Rect(x + 28, y + 16, 11, 1, b); p.Rect(x + 28, y + 21, 11, 1, b); p.Rect(x + 28, y + 26, 8, 1, b);
                    p.Box(x + 33, y + 7, 5, 6, c, a);
                    break;
            }
        }

        private static void Line(KitPix p, int x0, int y0, int x1, int y1, Color32 c)
        {
            int dx = Mathf.Abs(x1 - x0), dy = -Mathf.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1, e = dx + dy;
            while (true)
            {
                p.Set(x0, y0, c);
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * e;
                if (e2 >= dy) { e += dy; x0 += sx; }
                if (e2 <= dx) { e += dx; y0 += sy; }
            }
        }

        private static void PolyLine(KitPix p, int ox, int oy, Vector2Int[] v, Color32 c)
        {
            for (int i = 0; i < v.Length; i++) { var a = v[i]; var b = v[(i + 1) % v.Length]; Line(p, ox + a.x, oy + a.y, ox + b.x, oy + b.y, c); }
        }

        private static void FillPoly(KitPix p, int ox, int oy, Vector2Int[] v, Color32 c)
        {
            int minY = int.MaxValue, maxY = int.MinValue, minX = int.MaxValue, maxX = int.MinValue;
            foreach (var q in v) { minY = Mathf.Min(minY, q.y); maxY = Mathf.Max(maxY, q.y); minX = Mathf.Min(minX, q.x); maxX = Mathf.Max(maxX, q.x); }
            for (int y = minY; y <= maxY; y++)
                for (int x = minX; x <= maxX; x++)
                {
                    bool inside = false; float px = x + 0.5f, py = y + 0.5f;
                    for (int i = 0, j = v.Length - 1; i < v.Length; j = i++)
                        if ((v[i].y > py) != (v[j].y > py) && px < (v[j].x - v[i].x) * (py - v[i].y) / (float)(v[j].y - v[i].y) + v[i].x) inside = !inside;
                    if (inside) p.Set(ox + x, oy + y, c);
                }
        }

        private static void HalfEllipse(KitPix p, int cx, int cy, int rx, int ry, int side, Color32 c)
        {
            for (int t = 0; t <= 64; t++)
            {
                float a = Mathf.PI * (t / 64f - 0.5f);
                p.Set(cx + side * Mathf.RoundToInt(Mathf.Cos(a) * rx), cy + Mathf.RoundToInt(Mathf.Sin(a) * ry), c);
            }
        }
    }
}
