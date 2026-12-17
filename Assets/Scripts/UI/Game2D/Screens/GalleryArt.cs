using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// ギャラリー／図鑑 (案 C ハイブリッド) 専用の 1×1 整数ドット描画ヘルパ。
    /// <list type="bullet">
    /// <item>上部 4 章真鍮ナビタブ (`1 品` / `2 本` / `3 実績` / `4 手引き`) ＋ `[ESC] 入口へ`</item>
    /// <item>木製標本ケース / 勲章ボード (胡桃木枠 + 真鍮角金具 + ビロード/フェルト凹面)</item>
    /// <item>画鋲留め羊皮紙鑑定票・条件票 (古紙グレイン + セピア二重罫線 + 真鍮画鋲)</item>
    /// <item>暗室書庫上の見開き古書 (`book.png` 9-slice 古紙ティント + 背表紙真紅栞リボン + `book2`/`book3` ページめくり)</item>
    /// <item>封蝋メダリオン (取得＝真紅金紋 / 未取得＝暗灰)</item>
    /// </list>
    /// </summary>
    public static class GalleryArt
    {
        public const int BookX = 12, BookY = 25, BookW = 456, BookH = 224;
        public const float FlipDuration = 0.135f;

        // ── 厳密離散ピクセルパレット (Round 1 案 A2/C1/C2 承認値 1:1) ──
        public static readonly Color32
            Edge      = new Color32( 11,   9,  12, 255),
            Rim       = new Color32(  9,   6,   4, 255),
            Bone      = new Color32(242, 236, 216, 255),
            Gold      = new Color32(244, 200,  92, 255),
            Gold2     = new Color32(255, 232, 160, 255),
            DimC      = new Color32(158, 144, 122, 255),
            OffC      = new Color32(104,  92,  78, 255),

            BrassSpec = new Color32(255, 244, 202, 255),
            BrassHi   = new Color32(242, 206, 124, 255),
            BrassMid  = new Color32(178, 142,  82, 255),
            BrassDk   = new Color32(112,  86,  48, 255),
            BrassShd  = new Color32( 62,  46,  26, 255),

            WoodHi    = new Color32( 96,  66,  42, 255),
            WoodMid   = new Color32( 68,  44,  28, 255),
            WoodDk    = new Color32( 44,  28,  18, 255),
            WoodShd   = new Color32( 26,  16,  11, 255),

            VelHi     = new Color32( 32,  44,  38, 255),
            VelMid    = new Color32( 22,  32,  28, 255),
            VelDk     = new Color32( 15,  22,  20, 255),
            VelRec    = new Color32( 10,  15,  14, 255),

            FeltHi    = new Color32( 54,  24,  26, 255),
            FeltMid   = new Color32( 38,  16,  18, 255),
            FeltDk    = new Color32( 24,  10,  12, 255),

            ParchHi   = new Color32(196, 170, 126, 255),
            ParchMid  = new Color32(176, 149, 108, 255),
            ParchDk   = new Color32(146, 121,  85, 255),
            ParchShd  = new Color32(112,  90,  62, 255),
            ParchSel  = new Color32(194, 166, 120, 255),

            InkMain   = new Color32( 26,  16,  10, 255),
            InkSub    = new Color32( 68,  48,  32, 255),
            InkDim    = new Color32(100,  78,  54, 255),
            InkHead   = new Color32(104,  34,  22, 255),
            InkTerm   = new Color32( 24,  66, 118, 255),

            WaxHi     = new Color32(198,  66,  54, 255),
            WaxMid    = new Color32(148,  34,  32, 255),
            WaxDk     = new Color32( 86,  18,  20, 255),

            GainFill  = new Color32( 24,  50,  30, 255),
            GainRim   = new Color32(138, 214, 146, 255),
            GainTxt   = new Color32(166, 240, 172, 255),
            BossFill  = new Color32( 56,  24,  20, 255),
            BossRim   = new Color32(228, 152, 118, 255);

        private static readonly string[] EscGlyph =
        {
            "1111..1111..1111",
            "1.....1.....1...",
            "111...1111..1...",
            "1........1..1...",
            "1111..1111..1111",
        };

        // ── 古書スプライトキャッシュ (StatusBookView と同手順 9-slice・初回 1 回のみ構築) ──
        private static KitSrc _bookSpread;
        private static KitSrc _flip2Right, _flip2Left, _flip3Right, _flip3Left;
        private static bool _bookTried;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _bookSpread = null;
            _flip2Right = _flip2Left = _flip3Right = _flip3Left = null;
            _bookTried = false;
        }

        public static void EnsureBookArt()
        {
            if (_bookTried) return;
            _bookTried = true;
            var book = Game2DKit.LoadResourceTex("Game2D/Materials/kit_gui/book");
            if (book != null && book.w >= 142 && book.h >= 169)
                _bookSpread = BuildAgedOpenBook(book);
            var b2 = Game2DKit.LoadResourceTex("Game2D/Materials/kit_gui/book2");
            var b3 = Game2DKit.LoadResourceTex("Game2D/Materials/kit_gui/book3");
            if (b2 != null)
            {
                _flip2Right = BuildAgedFlipFrame(b2, 162, 218, mirror: false);
                _flip2Left  = BuildAgedFlipFrame(b2, 162, 218, mirror: true);
            }
            if (b3 != null)
            {
                _flip3Right = BuildAgedFlipFrame(b3, 74, 218, mirror: false);
                _flip3Left  = BuildAgedFlipFrame(b3, 74, 218, mirror: true);
            }
        }

        private static KitSrc BuildAgedOpenBook(KitSrc raw)
        {
            const int cropX = 15, cropY = 13, sw = 127, sh = 156;
            const int halfW = BookW / 2;
            const int lx0 = 28, lx1 = 96;
            const int ty0 = 24, ty1 = 116;
            int mw = halfW - lx0 - (sw - lx1);
            int mh = BookH - ty0 - (sh - ty1);

            var spread = new KitSrc { w = BookW, h = BookH, px = new Color32[BookW * BookH] };
            var rng = new System.Random(42);

            for (int y = 0; y < BookH; y++)
            {
                int sy = y < ty0 ? y : (y < ty0 + mh ? ty0 + (y - ty0) * (ty1 - ty0) / mh : ty1 + (y - ty0 - mh));
                sy = Mathf.Clamp(sy, 0, sh - 1);
                float yb = Mathf.Max(0f, (y / (float)(BookH - 1) - 0.65f) / 0.35f);

                for (int rx = 0; rx < halfW; rx++)
                {
                    int sx = rx < lx0 ? rx : (rx < lx0 + mw ? lx0 + (rx - lx0) * (lx1 - lx0) / mw : lx1 + (rx - lx0 - mw));
                    sx = Mathf.Clamp(sx, 0, sw - 1);
                    var c = raw.px[(cropY + sy) * raw.w + (cropX + sx)];
                    if (c.a == 0) continue;

                    for (int side = 0; side < 2; side++)
                    {
                        int x = side == 0 ? (halfW - 1 - rx) : (halfW + rx);
                        float distSpine = Mathf.Abs(x - BookW * 0.5f) / (BookW * 0.5f);
                        float spineShade = Mathf.Max(0f, 1f - distSpine / 0.14f) * 0.11f;
                        float f = Mathf.Max(0.80f, 1f - spineShade - yb * 0.06f);
                        if (c.r > 195 && c.g > 175 && c.b > 130)
                        {
                            double roll = rng.NextDouble();
                            if (roll < 0.018) f *= 0.945f;
                            else if (roll < 0.028) f *= 1.03f;
                        }
                        spread.px[y * BookW + x] = new Color32(
                            (byte)Mathf.Clamp(Mathf.RoundToInt(c.r * 0.76f * f), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(c.g * 0.71f * f), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(c.b * 0.65f * f), 0, 255),
                            c.a);
                    }
                }
            }

            int[,] spots =
            {
                { 38, 198, 9, 5 }, { 205, 42, 7, 4 }, { 272, 196, 8, 5 },
                { 420, 48, 10, 5 }, { 414, 188, 7, 4 }, { 44, 52, 6, 4 },
            };
            for (int si = 0; si < spots.GetLength(0); si++)
            {
                int sx = spots[si, 0], sy = spots[si, 1], spw = spots[si, 2], sph = spots[si, 3];
                for (int dy = 0; dy < sph; dy++)
                    for (int dx = 0; dx < spw; dx++)
                    {
                        if ((dx == 0 || dx == spw - 1) && (dy == 0 || dy == sph - 1)) continue;
                        int px = sx + dx, py = sy + dy;
                        if (px < 0 || px >= BookW || py < 0 || py >= BookH) continue;
                        var q = spread.px[py * BookW + px];
                        if (q.a > 0 && q.r > 120)
                            spread.px[py * BookW + px] = new Color32((byte)(q.r * 0.94f), (byte)(q.g * 0.93f), (byte)(q.b * 0.91f), q.a);
                    }
            }
            return spread;
        }

        private static KitSrc BuildAgedFlipFrame(KitSrc raw, int dstW, int dstH, bool mirror)
        {
            int x0 = raw.w, y0 = raw.h, x1 = -1, y1 = -1;
            for (int y = 0; y < raw.h; y++)
                for (int x = 0; x < raw.w; x++)
                    if (raw.px[y * raw.w + x].a >= 128)
                    {
                        if (x < x0) x0 = x; if (x > x1) x1 = x;
                        if (y < y0) y0 = y; if (y > y1) y1 = y;
                    }
            if (x1 < x0 || y1 < y0) return null;
            int cw = x1 - x0 + 1, ch = y1 - y0 + 1;
            var dst = new KitSrc { w = dstW, h = dstH, px = new Color32[dstW * dstH] };
            for (int y = 0; y < dstH; y++)
            {
                int sy = y0 + Mathf.Clamp(y * ch / dstH, 0, ch - 1);
                for (int x = 0; x < dstW; x++)
                {
                    int sx0 = Mathf.Clamp(x * cw / dstW, 0, cw - 1);
                    int sx = x0 + (mirror ? (cw - 1 - sx0) : sx0);
                    var c = raw.px[sy * raw.w + sx];
                    if (c.a < 128) continue;
                    dst.px[y * dstW + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(c.r * 0.78f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(c.g * 0.73f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(c.b * 0.67f), 0, 255),
                        255);
                }
            }
            return dst;
        }

        private static void BlitSrc(KitPix p, KitSrc s, int x, int y)
        {
            if (s == null || s.px == null) return;
            for (int dy = 0; dy < s.h; dy++)
            {
                int py = y + dy;
                if (py < 0 || py >= p.h) continue;
                int sRow = dy * s.w;
                int dRow = (p.h - 1 - py) * p.w;
                for (int dx = 0; dx < s.w; dx++)
                {
                    int px = x + dx;
                    if (px < 0 || px >= p.w) continue;
                    var c = s.px[sRow + dx];
                    if (c.a >= 128) p.px[dRow + px] = new Color32(c.r, c.g, c.b, 255);
                }
            }
        }

        // ============================================================
        //  基本文字・枠パーツ
        // ============================================================

        public static void Frame1(KitPix p, int x, int y, int w, int h, Color32 c)
        {
            if (w <= 0 || h <= 0) return;
            p.Rect(x, y, w, 1, c);
            p.Rect(x, y + h - 1, w, 1, c);
            p.Rect(x, y, 1, h, c);
            p.Rect(x + w - 1, y, 1, h, c);
        }

        public static int TextOut(KitPix p, string s, int x, int y, Color32 c)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            Game2DJpFont.Draw((px, py) => p.Rect(px - 1, py - 1, 3, 3, Rim), s, x, y);
            return Game2DJpFont.Draw(p, s, x, y, c);
        }

        public static int TextInk(KitPix p, string s, int x, int y, Color32 c)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            return Game2DJpFont.Draw(p, s, x, y, c);
        }

        public static void TextInkR(KitPix p, string s, int xr, int y, Color32 c)
        {
            if (string.IsNullOrEmpty(s)) return;
            Game2DJpFont.Draw(p, s, xr - Game2DJpFont.Width(s), y, c);
        }

        /// <summary>面取り鍛造真鍮プレート (外周 1px #0B090C 厳守)。</summary>
        public static void DrawBrassPlate(KitPix p, int x, int y, int w, int h, bool active, Color32 fill, bool fuseBottom = false)
        {
            if (w <= 4 || h <= 4) return;
            Color32 hi = active ? BrassSpec : BrassHi;
            Color32 mid = active ? BrassHi : BrassMid;
            Color32 dk = active ? BrassMid : BrassDk;
            Color32 shd = active ? BrassDk : BrassShd;
            var bodyHi = new Color32((byte)Mathf.Min(255, fill.r + 14), (byte)Mathf.Min(255, fill.g + 11), (byte)Mathf.Min(255, fill.b + 8), 255);
            var bodyDk = new Color32((byte)Mathf.Max(0, fill.r - 8), (byte)Mathf.Max(0, fill.g - 7), (byte)Mathf.Max(0, fill.b - 6), 255);

            p.Rect(x + 1, y - 1, w - 2, 1, Edge);
            if (!fuseBottom) p.Rect(x + 1, y + h, w - 2, 1, Edge);
            p.Rect(x - 1, y + 1, 1, h - 2, Edge);
            p.Rect(x + w, y + 1, 1, h - 2, Edge);
            p.Set(x, y, Edge);
            p.Set(x + w - 1, y, Edge);
            if (!fuseBottom) { p.Set(x, y + h - 1, Edge); p.Set(x + w - 1, y + h - 1, Edge); }

            for (int dy = 0; dy < h; dy++)
            {
                int inset = (dy == 0 || (!fuseBottom && dy == h - 1)) ? 1 : 0;
                for (int dx = inset; dx < w - inset; dx++)
                {
                    Color32 col;
                    if (dy == 0) col = hi;
                    else if (!fuseBottom && dy == h - 1) col = shd;
                    else if (dx == inset) col = dy < h / 2 ? hi : mid;
                    else if (dx == w - inset - 1) col = dy < h / 2 ? dk : shd;
                    else if (dy == 1) col = bodyHi;
                    else if (!fuseBottom && dy == h - 2) col = bodyDk;
                    else col = fill;
                    p.Set(x + dx, y + dy, col);
                }
            }
            if (fuseBottom) p.Rect(x + 1, y + h - 1, w - 2, 2, fill);
        }

        /// <summary>右上 [ESC] キーキャップ + 戻るラベル。</summary>
        public static void DrawEscPill(KitPix p, int rightX, int y, string label, bool hovered, out RectInt hitRect)
        {
            int lw = Game2DJpFont.Width(label);
            int tx = rightX - lw;
            const int capW = 22, capH = 11, gap = 4;
            int cx = tx - gap - capW;
            p.Box(cx, y + 1, capW, capH, hovered ? new Color32(52, 42, 30, 255) : new Color32(32, 26, 20, 255), hovered ? BrassHi : BrassDk);
            p.Rect(cx + 1, y + 2, capW - 2, 1, hovered ? new Color32(76, 62, 44, 255) : new Color32(54, 44, 32, 255));
            p.Glyph(EscGlyph, cx + 3, y + 4, hovered ? Gold2 : Bone);
            TextOut(p, label, tx, y, hovered ? Gold2 : DimC);
            hitRect = new RectInt(cx - 3, y - 3, (rightX - cx) + 6, 18);
        }

        private static readonly string[] TabNums = { "1", "2", "3", "4" };
        private static readonly string[] TabNames = { "品", "本", "実績", "手引き" };

        /// <summary>4 画面共通の上部真鍮ナビタブ (`1 品` / `2 本` / `3 実績` / `4 手引き`) ＋ 収集数 ＋ `[ESC] 入口へ`。</summary>
        public static void DrawTopNavTabs(
            KitPix p, int activeIdx, int hoverTabIdx, string countTxt, bool hoverBack,
            RectInt[] tabHits, out RectInt backHit)
        {
            int tx = 12;
            for (int idx = 0; idx < 4; idx++)
            {
                bool on = idx == activeIdx;
                bool hv = !on && idx == hoverTabIdx;
                int tw = Game2DJpFont.Width(TabNames[idx]) + 28;
                int ty = on ? 7 : 10;
                int th = on ? 19 : 16;
                if (on)
                {
                    DrawBrassPlate(p, tx, ty, tw, th, active: true, fill: new Color32(56, 40, 24, 255), fuseBottom: true);
                    p.Rect(tx + 3, ty + 2, tw - 6, 1, Gold);
                    TextOut(p, TabNums[idx], tx + 6, ty + 3, BrassHi);
                    TextOut(p, TabNames[idx], tx + 16, ty + 3, Gold2);
                }
                else
                {
                    DrawBrassPlate(p, tx, ty, tw, th, active: hv, fill: hv ? new Color32(38, 29, 20, 255) : new Color32(22, 18, 15, 255), fuseBottom: false);
                    TextOut(p, TabNums[idx], tx + 6, ty + 2, hv ? BrassHi : OffC);
                    TextOut(p, TabNames[idx], tx + 16, ty + 2, hv ? Bone : DimC);
                }
                if (tabHits != null && idx < tabHits.Length) tabHits[idx] = new RectInt(tx, ty, tw, th);
                tx += tw + 4;
            }
            if (!string.IsNullOrEmpty(countTxt)) TextOut(p, countTxt, tx + 8, 11, Gold2);
            DrawEscPill(p, 466, 11, "入口へ", hoverBack, out backHit);
        }

        // ============================================================
        //  木製標本ケース / 勲章ボード (胡桃木枠 + 真鍮角金具 + 織物凹面)
        // ============================================================

        public static void DrawWoodenCabinet(KitPix p, int x, int y, int w, int h, Color32 feltHi, Color32 feltMid, Color32 feltDk)
        {
            if (w <= 12 || h <= 12) return;
            // 右下 2px 落影
            p.Rect(x + 2, y + h, w, 2, Edge);
            p.Rect(x + w, y + 2, 2, h, Edge);
            // 外周 1px 暗線
            Frame1(p, x - 1, y - 1, w + 2, h + 2, Edge);
            // 4px 胡桃木外枠
            p.Rect(x, y, w, h, WoodMid);
            p.Rect(x, y, w, 1, WoodHi);
            p.Rect(x, y, 1, h, WoodHi);
            p.Rect(x, y + h - 1, w, 1, WoodShd);
            p.Rect(x + w - 1, y, 1, h, WoodShd);
            p.Rect(x + 1, y + 1, w - 2, 1, WoodMid);
            p.Rect(x + 2, y + 2, w - 4, 1, WoodDk);
            p.Rect(x + 1, y + h - 2, w - 2, 1, WoodDk);
            for (int dx = 6; dx < w - 6; dx += 11)
            {
                p.Rect(x + dx, y + 1, 5, 1, WoodDk);
                p.Rect(x + dx + 2, y + h - 2, 6, 1, WoodShd);
            }
            // 内側ビロード / フェルト凹面
            int ix = x + 4, iy = y + 4, iw = w - 8, ih = h - 8;
            Frame1(p, ix - 1, iy - 1, iw + 2, ih + 2, Edge);
            p.Rect(ix, iy, iw, ih, feltMid);
            p.Rect(ix, iy, iw, 2, feltDk);
            p.Rect(ix, iy, 2, ih, feltDk);
            p.Rect(ix, iy + ih - 1, iw, 1, feltHi);
            p.Rect(ix + iw - 1, iy, 1, ih, feltHi);
            for (int yy = iy + 2; yy < iy + ih - 1; yy++)
            {
                int dRow = (p.h - 1 - yy) * p.w;
                if (yy < 0 || yy >= p.h) continue;
                for (int xx = ix + 2; xx < ix + iw - 1; xx++)
                {
                    if (xx < 0 || xx >= p.w) continue;
                    if (((xx + yy * 3) & 7) == 0) p.px[dRow + xx] = feltDk;
                    else if (((xx * 5 + yy) & 15) == 0) p.px[dRow + xx] = feltHi;
                }
            }
            // 四隅 8px 鍛造真鍮 L 字金具 + 鋲ハイライト
            DrawBrassCorner(p, x, y, 1, 1);
            DrawBrassCorner(p, x + w - 1, y, -1, 1);
            DrawBrassCorner(p, x, y + h - 1, 1, -1);
            DrawBrassCorner(p, x + w - 1, y + h - 1, -1, -1);
        }

        private static void DrawBrassCorner(KitPix p, int bx, int by, int dxS, int dyS)
        {
            Color32 hiH = dyS > 0 ? BrassHi : BrassDk;
            Color32 midH = dyS > 0 ? BrassMid : BrassShd;
            Color32 hiV = dxS > 0 ? BrassHi : BrassDk;
            Color32 midV = dxS > 0 ? BrassMid : BrassShd;
            for (int k = 0; k < 8; k++)
            {
                p.Set(bx + k * dxS, by, hiH);
                p.Set(bx + k * dxS, by + dyS, midH);
                p.Set(bx, by + k * dyS, hiV);
                p.Set(bx + dxS, by + k * dyS, midV);
            }
            p.Set(bx + 2 * dxS, by + 2 * dyS, BrassSpec);
        }

        // ============================================================
        //  画鋲留め羊皮紙鑑定票 / 条件票
        // ============================================================

        public static void DrawParchmentCard(KitPix p, int x, int y, int w, int h, bool pinned = true)
        {
            if (w <= 12 || h <= 12) return;
            p.Rect(x + 2, y + h, w - 1, 2, Edge);
            p.Rect(x + w, y + 2, 2, h - 1, Edge);
            Frame1(p, x - 1, y - 1, w + 2, h + 2, Edge);
            p.Rect(x, y, w, h, ParchMid);
            p.Rect(x, y, w, 1, ParchHi);
            p.Rect(x, y, 1, h, ParchHi);
            p.Rect(x, y + h - 1, w, 1, ParchShd);
            p.Rect(x + w - 1, y, 1, h, ParchShd);
            p.Rect(x + 1, y + h - 2, w - 2, 1, ParchDk);
            p.Rect(x + w - 2, y + 1, 1, h - 2, ParchDk);

            // 決定論的スパース紙繊維 (ハッシュ・GC ゼロ)
            for (int yy = y + 3; yy < y + h - 3; yy++)
            {
                if (yy < 0 || yy >= p.h) continue;
                int dRow = (p.h - 1 - yy) * p.w;
                for (int xx = x + 3; xx < x + w - 3; xx++)
                {
                    if (xx < 0 || xx >= p.w) continue;
                    uint hsh = (uint)(xx * 374761393 + yy * 668265263);
                    hsh = (hsh ^ (hsh >> 13)) * 1274126177u;
                    uint v = (hsh ^ (hsh >> 16)) & 1023u;
                    if (v < 15u) p.px[dRow + xx] = ParchDk;
                    else if (v < 24u) p.px[dRow + xx] = ParchHi;
                }
            }

            Frame1(p, x + 4, y + 4, w - 8, h - 8, ParchShd);
            if (pinned)
            {
                DrawThumbtack(p, x + 8, y + 8);
                DrawThumbtack(p, x + w - 9, y + 8);
            }
        }

        private static void DrawThumbtack(KitPix p, int px, int py)
        {
            p.Rect(px - 1, py - 1, 3, 3, Edge);
            p.Set(px, py, BrassMid);
            p.Set(px - 1, py - 1, BrassSpec);
            p.Set(px + 1, py + 1, BrassShd);
        }

        /// <summary>羊皮紙上のセピア [簡易 | 詳細] トグルピル (幅 58×14)。</summary>
        public static void DrawParchmentDescToggle(KitPix p, int x, int y, bool simpleMode, bool hovered, out RectInt hitRect)
        {
            const int w = 58, h = 14;
            p.Box(x, y, w, h, ParchDk, hovered ? InkHead : InkSub);
            if (simpleMode)
            {
                p.Rect(x + 1, y + 1, 28, h - 2, InkSub);
                TextInk(p, "簡易", x + 3, y + 1, ParchHi);
                TextInk(p, "詳細", x + 32, y + 1, InkSub);
            }
            else
            {
                p.Rect(x + 29, y + 1, 28, h - 2, InkSub);
                TextInk(p, "簡易", x + 3, y + 1, InkSub);
                TextInk(p, "詳細", x + 32, y + 1, ParchHi);
            }
            hitRect = new RectInt(x, y, w, h);
        }

        /// <summary>羊皮紙上の暗色写真台紙マウント (レア度枠・伝説グリン卜のコントラスト確保)。</summary>
        public static void DrawDarkMount(KitPix p, int x, int y, int s)
        {
            Frame1(p, x - 1, y - 1, s + 2, s + 2, ParchShd);
            p.Rect(x, y, s, s, new Color32(26, 20, 16, 255));
            p.Set(x - 1, y - 1, BrassMid);
            p.Set(x + s, y - 1, BrassMid);
            p.Set(x - 1, y + s, BrassMid);
            p.Set(x + s, y + s, BrassMid);
        }

        // ============================================================
        //  見開き古書 (本・手引き 案 C1) + 真紅栞リボン + ページめくり
        // ============================================================

        public static void DrawOpenBookSpread(KitPix p)
        {
            EnsureBookArt();
            if (_bookSpread != null)
            {
                BlitSrc(p, _bookSpread, BookX, BookY);
            }
            else
            {
                DrawParchmentCard(p, BookX, BookY, BookW, BookH, pinned: false);
                p.Rect(BookX + BookW / 2 - 2, BookY, 4, BookH, ParchShd);
            }
            // 背表紙の中央に真紅の燕尾栞リボン
            int spineX = BookX + BookW / 2;
            p.Rect(spineX - 3, BookY, 6, BookH + 6, Edge);
            p.Rect(spineX - 2, BookY, 4, BookH + 2, WaxMid);
            p.Rect(spineX - 1, BookY, 1, BookH, WaxHi);
            p.Rect(spineX - 2, BookY + BookH, 2, 6, WaxMid);
            p.Rect(spineX, BookY + BookH, 2, 6, WaxDk);
            p.Set(spineX - 1, BookY + BookH + 5, Edge);
            p.Set(spineX, BookY + BookH + 5, Edge);
        }

        public static void DrawFlipOverlay(KitPix p, float u, int dir)
        {
            EnsureBookArt();
            int step = u < 0.33f ? 0 : (u < 0.67f ? 1 : 2);
            if (dir < 0) step = 2 - step;
            int spineX = BookX + BookW / 2;
            if (step == 0 && _flip2Right != null)
                BlitSrc(p, _flip2Right, spineX - 2, BookY + 2);
            else if (step == 1)
            {
                var f3 = dir >= 0 ? _flip3Right : _flip3Left;
                if (f3 != null) BlitSrc(p, f3, dir >= 0 ? spineX - 4 : spineX - f3.w + 4, BookY + 2);
            }
            else if (step == 2 && _flip2Left != null)
                BlitSrc(p, _flip2Left, spineX - _flip2Left.w + 2, BookY + 2);
        }

        // ============================================================
        //  実績: 封蝋メダリオン & 9×9 一覧ダイヤ印
        // ============================================================

        public static void DrawWaxSeal(KitPix p, int cx, int cy, int r, bool unlocked)
        {
            Color32 hi = unlocked ? WaxHi : new Color32(96, 86, 74, 255);
            Color32 mid = unlocked ? WaxMid : new Color32(64, 56, 48, 255);
            Color32 dk = unlocked ? WaxDk : new Color32(38, 34, 30, 255);
            for (int dy = -r - 1; dy <= r + 1; dy++)
            {
                for (int dx = -r - 1; dx <= r + 1; dx++)
                {
                    float wob = (((dx * 3 + dy * 5) & 3) == 0) ? 0.6f : 0f;
                    float rad = Mathf.Sqrt(dx * dx + dy * dy);
                    if (rad > r + 1.0f + wob) continue;
                    Color32 col;
                    if (rad > r - 0.1f + wob) col = Edge;
                    else if (rad > r - 2.0f) col = (dx + dy) < 0 ? hi : dk;
                    else if (rad > r - 3.6f) col = mid;
                    else col = (dx + dy) > 2 ? dk : ((dx + dy) < -2 ? hi : mid);
                    p.Set(cx + dx, cy + dy, col);
                }
            }
            if (unlocked)
            {
                for (int k = -4; k <= 4; k++)
                {
                    p.Set(cx + k, cy, BrassHi);
                    p.Set(cx, cy + k, BrassHi);
                }
                p.Set(cx, cy, BrassSpec);
            }
            else
            {
                // 未取得時は控えめな凹みダイヤ印
                for (int k = -3; k <= 3; k++)
                {
                    p.Set(cx + k, cy, dk);
                    p.Set(cx, cy + k, dk);
                }
            }
        }

        public static void DrawAchPip(KitPix p, int cx, int cy, bool got, bool hidden)
        {
            for (int dy = -4; dy <= 4; dy++)
            {
                for (int dx = -4; dx <= 4; dx++)
                {
                    int d = Mathf.Abs(dx) + Mathf.Abs(dy);
                    if (d > 4) continue;
                    if (got)
                    {
                        Color32 c = d == 4 ? Edge
                            : d >= 2 ? (dx + dy <= 0 ? BrassHi : BrassMid)
                            : BrassSpec;
                        p.Set(cx + dx, cy + dy, c);
                    }
                    else if (hidden)
                    {
                        if (d == 4 && (Mathf.Abs(dx) % 2 == 0)) p.Set(cx + dx, cy + dy, BrassShd);
                        else if (d == 0) p.Set(cx, cy, BrassDk);
                    }
                    else
                    {
                        if (d == 4) p.Set(cx + dx, cy + dy, BrassDk);
                        else p.Set(cx + dx, cy + dy, new Color32(18, 10, 11, 255));
                    }
                }
            }
        }

        /// <summary>羊皮紙用の細縦スクロールバー。</summary>
        public static void DrawParchmentScrollbar(KitPix p, int x, int y0, int y1, int total, int view, int pos)
        {
            int h = y1 - y0 + 1;
            if (h <= 4 || total <= view) return;
            p.Rect(x, y0, 3, h, ParchDk);
            int thumbH = Mathf.Clamp(h * view / total, 10, h);
            int maxPos = Mathf.Max(1, total - view);
            int thumbY = y0 + (h - thumbH) * Mathf.Clamp(pos, 0, maxPos) / maxPos;
            p.Rect(x, thumbY, 3, thumbH, InkHead);
        }
    }
}
