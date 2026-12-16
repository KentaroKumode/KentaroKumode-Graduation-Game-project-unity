using System.Collections.Generic;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 航行の古地図の 1 画面 (480×270 の dot) を描くための基本道具 (パレット・PNG アイコン読込・点・線・円・文字)。
    /// アイコンと旅人コマは <c>Assets/Resources/Game2D/Icons/Map/*.png</c> から読み込んでキャッシュする。
    /// </summary>
    public partial class Game2DMapView
    {
        public const int W = 480, H = 270;
        /// <summary>古地図の二重外罫 (5px / 8px) の内側描画領域。 天候・測量・嵐の輪はこの内側へ収める。</summary>
        private const int ChartMinX = 9, ChartMaxX = W - 10, ChartMinY = 9, ChartMaxY = H - 10;
        /// <summary>文字・記号まわりの dot の大きさ (480×270 の画面では 2)。</summary>
        public const int Pxs = 2;

        private Color32[] _buf;
        private Texture2D _tex;

        // ── 古地図パレット ──
        //   層ごとに変わる色だけを Lc に持ち、全層共通のアクセント色 (縄張り・ボス・嵐・光) は静的定数に集約する。
        private struct Lc
        {
            public Color32 bg, fill2, band2, band3;
            public Color32 river, landE, border, grid;
            public Color32 inkDark, inkMid, road, nodeInk, nodeDone;
            public Color32 hi, mid, dim;
            public int seed;
            public bool rhumb, redCloak;
        }

        // 全層共通の古地図インク・演出色
        private static readonly Color32 InkDim = Hex("#7a705c"), InkMid = Hex("#a89b80"), InkHi = Hex("#d9ccb0"), InkHot = Hex("#ffebb8"), InkRed = Hex("#8a2f24");
        private static readonly Color32 ColWarn = Hex("#d9b86c"), ColLanternCore = Hex("#ffe9b8"), ColLanternDim = Hex("#f2be6b");
        private static readonly Color32 ColBoss = Hex("#661c16"), ColBossHi = Hex("#8f2c23");
        private static readonly Color32 ColRoadTerr = Hex("#78251e"), ColTerrWash = Hex("#4a110e"), ColTerrHatch = Hex("#70201a"), ColTerrEdge = Hex("#822820"), ColTerrInk = Hex("#802d25");
        private static readonly Color32 ColStormEdge = Hex("#9c4920"), ColStormEmber = Hex("#d98032");
        private static readonly Color32 PureWhite = new Color32(255, 255, 255, 255), CrispGold = new Color32(245, 198, 92, 255);

        private static Color32 Hex(string h) => new Color32(System.Convert.ToByte(h.Substring(1, 2), 16), System.Convert.ToByte(h.Substring(3, 2), 16), System.Convert.ToByte(h.Substring(5, 2), 16), 255);

        private static Lc Theme(int seed, string b0, string b1, string b2, string b3, string river, string fleck, string road, string node, bool rhumb = false, bool redCloak = false)
        {
            Color32 c0 = Hex(b0), c1 = Hex(b1), c2 = Hex(b2), c3 = Hex(b3), cr = Hex(river), cf = Hex(fleck), cn = Hex(node);
            return new Lc
            {
                seed = seed, rhumb = rhumb, redCloak = redCloak,
                bg = c0, fill2 = c1, band2 = c2, band3 = c3,
                river = cr, landE = cf,
                border = Mix(c3, cn, 0.25f), grid = Mix(c0, c2, 0.55f),
                inkDark = Mix(c0, new Color32(0, 0, 0, 255), 0.55f), inkMid = Mix(c2, cr, 0.45f),
                road = Hex(road), nodeInk = cn, nodeDone = Mix(c1, cn, 0.30f),
                hi = Mix(cn, PureWhite, 0.52f), mid = Mix(cn, PureWhite, 0.24f), dim = Mix(c2, cn, 0.65f),
            };
        }

        private static readonly Lc[] Pals =
        {
            default,
            Theme(17, "#14120c", "#201d14", "#2e291d", "#3c3526", "#58503c", "#6c624a", "#7e7458", "#b5a887"),              // Floor 0・1 (序層・第 1 層): 暗オリーブ羊皮紙
            Theme(23, "#10110c", "#1a1c13", "#24271b", "#2f3222", "#4a4f38", "#5e6346", "#55523d", "#8a8668"),              // Floor 2    (第 2 層): 暗苔羊皮紙
            Theme(23, "#10110c", "#1a1c13", "#24271b", "#2f3222", "#4a4f38", "#5e6346", "#55523d", "#8a8668"),              // Floor 3    (第 2 層): 暗苔羊皮紙
            Theme(31, "#130f0c", "#1f1913", "#2a221a", "#362b21", "#524536", "#665644", "#5c4f3e", "#8f8169"),              // Floor 4    (第 3 層): 暗煤羊皮紙
            Theme(31, "#130f0c", "#1f1913", "#2a221a", "#362b21", "#524536", "#665644", "#5c4f3e", "#8f8169"),              // Floor 5    (第 3 層): 暗煤羊皮紙
            Theme(29, "#0f0d0b", "#181512", "#221e19", "#2b251f", "#453d33", "#5c5042", "#524739", "#877a63"),              // Floor 6    (第 4 層): 黒墨・石版
            Theme(43, "#171514", "#24211f", "#312d2a", "#3d3834", "#59524c", "#6e665e", "#5e574f", "#948c7e", true, true),  // Floor 7    (第 5 層): 燻製灰褐 × 方位線
        };

        private Lc _lc = Pals[1];

        private static readonly int[] Bayer = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

        // ── PNG アセット読込 (Resources/Game2D/Icons/Map/*.png) ──
        private const string MapIconRoot = "Game2D/Icons/Map/";
        private static readonly Dictionary<string, string[]> _iconCache = new Dictionary<string, string[]>();
        private static readonly Dictionary<string, KitSrc> _spriteCache = new Dictionary<string, KitSrc>();

        private static Color32[] ReadTexPixels(Texture2D tex, out int w, out int h)
        {
            w = tex.width; h = tex.height;
            if (tex.isReadable) return tex.GetPixels32();
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active; Graphics.Blit(tex, rt); RenderTexture.active = rt;
            var tmp = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tmp.ReadPixels(new UnityEngine.Rect(0, 0, w, h), 0, 0); tmp.Apply(false);
            RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
            var px = tmp.GetPixels32(); Object.Destroy(tmp);
            return px;
        }

        /// <summary>単色マップアイコン (Resources/Game2D/Icons/Map/&lt;name&gt;.png) をマスク行配列として返す。 画面見出し等からも共用。</summary>
        internal static string[] IconRows(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (_iconCache.TryGetValue(name, out var cached)) return cached;
            var tex = Resources.Load<Texture2D>(MapIconRoot + name);
            if (tex == null) { _iconCache[name] = null; return null; }
            var px = ReadTexPixels(tex, out int w, out int h);
            var rows = new string[h];
            var chars = new char[w];
            for (int r = 0; r < h; r++)
            {
                int srcRow = (h - 1 - r) * w;
                for (int c = 0; c < w; c++) chars[c] = px[srcRow + c].a >= 128 ? '1' : '0';
                rows[r] = new string(chars);
            }
            return _iconCache[name] = rows;
        }

        /// <summary>カラーマップ用スプライト (pawn / pawn_crimson 等) を PNG から読み込んでキャッシュする。</summary>
        private static KitSrc MapSprite(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (_spriteCache.TryGetValue(name, out var cached)) return cached;
            var tex = Resources.Load<Texture2D>(MapIconRoot + name);
            if (tex == null) return _spriteCache[name] = null;
            var px = ReadTexPixels(tex, out int w, out int h);
            return _spriteCache[name] = new KitSrc { w = w, h = h, px = px };
        }

        private void BlitSprite(KitSrc s, int x0, int y0)
        {
            if (s == null || s.px == null) return;
            for (int r = 0; r < s.h; r++)
            {
                int srcRow = (s.h - 1 - r) * s.w;
                for (int c = 0; c < s.w; c++)
                {
                    var p = s.px[srcRow + c];
                    if (p.a >= 128) Put(x0 + c, y0 + r, p);
                }
            }
        }

        // =====================================================================
        //  テクスチャ・点・四角
        // =====================================================================

        private void EnsureCanvas()
        {
            if (_tex != null) return;
            _buf = new Color32[W * H];
            _tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Game2DMapView" };
            Fill(_lc.bg); Upload();
        }

        private void Fill(Color32 c) { for (int i = 0; i < _buf.Length; i++) _buf[i] = c; }

        private void Upload()
        {
            _tex.GetRawTextureData<Color32>().CopyFrom(_buf);
            _tex.Apply(false);
        }

        private void Put(int x, int y, Color32 c)
        {
            if (x < 0 || y < 0 || x >= W || y >= H) return;
            _buf[(H - 1 - y) * W + x] = c;
        }

        private void PutChart(int x, int y, Color32 c)
        {
            if (x < ChartMinX || y < ChartMinY || x > ChartMaxX || y > ChartMaxY) return;
            _buf[(H - 1 - y) * W + x] = c;
        }

        /// <summary>下の色と混ぜて置く (淡い塗り用・ボスの点の赤い霞)。</summary>
        private void PutA(int x, int y, Color32 c, float a)
        {
            if (x < 0 || y < 0 || x >= W || y >= H) return;
            int i = (H - 1 - y) * W + x; var d = _buf[i];
            _buf[i] = new Color32((byte)(d.r + (c.r - d.r) * a), (byte)(d.g + (c.g - d.g) * a), (byte)(d.b + (c.b - d.b) * a), 255);
        }

        private void PutChartA(int x, int y, Color32 c, float a)
        {
            if (x < ChartMinX || y < ChartMinY || x > ChartMaxX || y > ChartMaxY || a <= 0f) return;
            int i = (H - 1 - y) * W + x; var d = _buf[i];
            _buf[i] = new Color32((byte)(d.r + (c.r - d.r) * a), (byte)(d.g + (c.g - d.g) * a), (byte)(d.b + (c.b - d.b) * a), 255);
        }

        private KitPix _jpPix;
        private string _jpPixText;

        /// <summary>日本語のドット字 (<see cref="Game2DJpFont"/>) を地図へ写す。 (x, y) は字の左上 (下向き)。 戻り値 = 幅。
        /// 同じ文字列が続く間は焼いた絵を使い回す (ホバー中は毎フレーム同じ名前を描くため)。</summary>
        private int JpText(string s, int x, int y, Color32 col)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int w = Mathf.Max(1, Game2DJpFont.Width(s)), h = Game2DJpFont.Cell;
            if (_jpPix == null || _jpPixText != s || _jpPix.w != w)
            {
                _jpPix = new KitPix(w, h);
                Game2DJpFont.Draw(_jpPix, s, 0, 0, new Color32(255, 255, 255, 255));
                _jpPixText = s;
            }
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                    if (_jpPix.px[(h - 1 - j) * w + i].a > 0) Put(x + i, y + j, col);
            return w;
        }

        private void Rect(int x, int y, int w, int h, Color32 c)
        {
            for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) Put(x + i, y + j, c);
        }

        private void RectChart(int x, int y, int w, int h, Color32 c)
        {
            for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) PutChart(x + i, y + j, c);
        }

        private void BoxOutline(int x, int y, int w, int h, Color32 c)
        {
            for (int i = x; i < x + w; i++) { Put(i, y, c); Put(i, y + h - 1, c); }
            for (int j = y; j < y + h; j++) { Put(x, j, c); Put(x + w - 1, j, c); }
        }

        private static Color32 Mix(Color32 a, Color32 b, float t)
            => new Color32((byte)Mathf.Round(a.r + (b.r - a.r) * t), (byte)Mathf.Round(a.g + (b.g - a.g) * t), (byte)Mathf.Round(a.b + (b.b - a.b) * t), 255);

        // =====================================================================
        //  字・絵
        // =====================================================================

        public enum Align { Left, Center, Right }

        /// <summary>字 (既定のフォント・GameFont・2026-11-11 に旧 3×5 の字の 2 倍から変更)。 (x, y) は文字の縦の中心。</summary>
        private void Text(string s, float x, float y, Color32 col, Align align = Align.Center)
        {
            int w = Game2DJpFont.Width(s);
            int x0 = Mathf.RoundToInt(align == Align.Left ? x : align == Align.Right ? x - w : x - w / 2f);
            int y0 = Mathf.RoundToInt(y - Game2DJpFont.Cell / 2f);
            Game2DJpFont.Draw((px, py) => Rect(px, py, 1, 1, col), s, x0, y0);
        }

        private void TextShadow(string s, float x, float y, Color32 col, Color32 shadow, Align align = Align.Left)
        {
            int w = Game2DJpFont.Width(s);
            int x0 = Mathf.RoundToInt(align == Align.Left ? x : align == Align.Right ? x - w : x - w / 2f);
            int y0 = Mathf.RoundToInt(y - Game2DJpFont.Cell / 2f);
            Game2DJpFont.Draw((px, py) => Put(px + 1, py + 1, shadow), s, x0, y0);
            Game2DJpFont.Draw((px, py) => Put(px, py, col), s, x0, y0);
        }

        /// <summary>行の文字列で描いた絵 (HTML の glyph)。 (x, y) は絵の中心、 u は 1 マスの大きさ。</summary>
        private void Glyph(string[] rows, float x, float y, Color32 col, int u = 1)
        {
            if (rows == null || rows.Length == 0) return;
            int h = rows.Length, w = rows[0].Length;
            int x0 = Mathf.FloorToInt(x - w * u / 2f + 0.001f), y0 = Mathf.FloorToInt(y - h * u / 2f + 0.001f);
            for (int r = 0; r < h; r++) for (int c = 0; c < w; c++) if (rows[r][c] == '1') Rect(x0 + c * u, y0 + r * u, u, u, col);
        }

        // =====================================================================
        //  線・円・塗り
        // =====================================================================

        private static bool DashOn(int i, int[] dash)
        {
            if (dash == null || dash.Length == 0) return true;
            int per = 0; foreach (int d in dash) per += d;
            int k = i % per;
            for (int d = 0; d < dash.Length; d++) { if (k < dash[d]) return d % 2 == 0; k -= dash[d]; }
            return true;
        }

        /// <summary>楕円の輪郭 (HTML の lellipse): 隣り合う dot が途切れないよう角度を細かく刻む。</summary>
        private void Ellipse(Vector2 c, float ra, float rb, float rot, Color32 col, int[] dash = null)
        {
            int n = Mathf.Max(24, Mathf.CeilToInt(Mathf.PI * 2 * Mathf.Max(ra, rb) * 2));
            float co = Mathf.Cos(rot), si = Mathf.Sin(rot);
            int lx = int.MinValue, ly = int.MinValue, i = 0;
            for (int k = 0; k < n; k++)
            {
                float t = (float)k / n * Mathf.PI * 2, ex = Mathf.Cos(t) * ra, ey = Mathf.Sin(t) * rb;
                int x = Mathf.FloorToInt(c.x + ex * co - ey * si), y = Mathf.FloorToInt(c.y + ex * si + ey * co);
                if (x == lx && y == ly) continue;
                lx = x; ly = y;
                if (DashOn(i++, dash)) Put(x, y, col);
            }
        }

        /// <summary>塗りつぶしの円を、 下の色と混ぜて塗る。</summary>
        private void Disc(float cx, float cy, float R, Color32 col, float alpha)
        {
            int ix = Mathf.FloorToInt(cx), iy = Mathf.FloorToInt(cy), n = Mathf.CeilToInt(R);
            float r2 = R * R;
            for (int y = -n; y <= n; y++) for (int x = -n; x <= n; x++) if (x * x + y * y <= r2) PutA(ix + x, iy + y, col, alpha);
        }

        // =====================================================================
        //  古地図描画プリミティブ (フラット刻印・手描き点線・ゼロブルーム発光・上昇粒)
        // =====================================================================

        /// <summary>静的な任意バッファへのアルファ合成 (Ground 焼成用)。</summary>
        private static void PutBufA(Color32[] dst, int x, int y, Color32 c, float a)
        {
            if (x < 0 || y < 0 || x >= W || y >= H || a <= 0f) return;
            int i = (H - 1 - y) * W + x; var d = dst[i];
            dst[i] = new Color32((byte)(d.r + (c.r - d.r) * a), (byte)(d.g + (c.g - d.g) * a), (byte)(d.b + (c.b - d.b) * a), 255);
        }

        private static void BoxOutlineBuf(Color32[] dst, int x, int y, int w, int h, Color32 c)
        {
            for (int i = x; i < x + w; i++) { PutBufA(dst, i, y, c, 1f); PutBufA(dst, i, y + h - 1, c, 1f); }
            for (int j = y; j < y + h; j++) { PutBufA(dst, x, j, c, 1f); PutBufA(dst, x + w - 1, j, c, 1f); }
        }

        /// <summary>完全フラットなインク押印 (黒丸ステッカー・黒フチ・影・ハイライト無し)。</summary>
        private void FlatGlyph(string[] rows, float cx, float cy, Color32 col, float alpha = 0.92f)
        {
            if (rows == null || rows.Length == 0) return;
            int h = rows.Length, w = rows[0].Length;
            int x0 = Mathf.FloorToInt(cx - w / 2f + 0.001f);
            int y0 = Mathf.FloorToInt(cy - h / 2f + 0.001f);
            for (int r = 0; r < h; r++)
            {
                string row = rows[r];
                for (int c = 0; c < w; c++)
                    if (row[c] == '1') PutA(x0 + c, y0 + r, col, alpha);
            }
        }

        /// <summary>ホバー先ノードのゼロブルーム強発光 (案D): 刻印全体を純白で塗り、外周 1px のみパキッとした暖金の縁を置く。</summary>
        private void LitGlyph(string[] rows, float cx, float cy)
        {
            if (rows == null || rows.Length == 0) return;
            int h = rows.Length, w = rows[0].Length;
            int x0 = Mathf.FloorToInt(cx - w / 2f + 0.001f);
            int y0 = Mathf.FloorToInt(cy - h / 2f + 0.001f);
            for (int r = 0; r < h; r++)
            {
                string row = rows[r];
                for (int c = 0; c < w; c++)
                {
                    if (row[c] != '1') continue;
                    if (c == 0 || row[c - 1] != '1') Put(x0 + c - 1, y0 + r, CrispGold);
                    if (c == w - 1 || row[c + 1] != '1') Put(x0 + c + 1, y0 + r, CrispGold);
                    if (r == 0 || rows[r - 1][c] != '1') Put(x0 + c, y0 + r - 1, CrispGold);
                    if (r == h - 1 || rows[r + 1][c] != '1') Put(x0 + c, y0 + r + 1, CrispGold);
                }
            }
            for (int r = 0; r < h; r++)
            {
                string row = rows[r];
                for (int c = 0; c < w; c++)
                    if (row[c] == '1') Put(x0 + c, y0 + r, PureWhite);
            }
        }

        private static float TrailWobble(float t, int seed, float amp)
            => Mathf.Sin(t * Mathf.PI) * (((seed & 1) == 0 ? 1f : -1f) * amp * 0.85f + amp * 0.45f * Mathf.Sin(t * 6.5f + seed * 1.9f));

        /// <summary>手描きS字カーブの 1px インク点線 (全層で統一した dash=(2,3))。</summary>
        private void InkTrail(Vector2 a, Vector2 b, Color32 col, int seed, float amp = 2.2f, float alpha = 0.80f)
        {
            float dx = b.x - a.x, dy = b.y - a.y, dist = Mathf.Sqrt(dx * dx + dy * dy);
            if (dist < 1f) return;
            int steps = Mathf.Max(6, Mathf.FloorToInt(dist * 1.4f));
            float nx = -dy / dist, ny = dx / dist;
            int lx = int.MinValue, ly = int.MinValue, idx = 0;
            for (int k = 0; k <= steps; k++)
            {
                float t = (float)k / steps, wob = TrailWobble(t, seed, amp);
                int px = Mathf.RoundToInt(a.x + dx * t + nx * wob), py = Mathf.RoundToInt(a.y + dy * t + ny * wob);
                if (px == lx && py == ly) continue;
                lx = px; ly = py;
                if ((idx++ % 5) < 2) PutA(px, py, col, alpha);
            }
        }

        /// <summary>ホバー先の道を、元の 2px 点線の位置そのまま上書きし、上方向へ 1px ドット粒を昇らせる。</summary>
        private void DrawLuminousTrail(Vector2 a, Vector2 b, int seed, float amp, float time)
        {
            InkTrail(a, b, ColLanternCore, seed, amp, 0.96f);
            float dx = b.x - a.x, dy = b.y - a.y, dist = Mathf.Sqrt(dx * dx + dy * dy);
            if (dist < 1f) return;
            float nx = -dy / dist, ny = dx / dist;
            int sparkCount = Mathf.Clamp(Mathf.RoundToInt(dist / 6.5f), 6, 12);
            for (int s = 0; s < sparkCount; s++)
            {
                float baseT = (s + 0.5f) / sparkCount;
                float life = (time * 0.62f + H2d(s, seed, 313)) % 1f;
                float wob = TrailWobble(baseT, seed, amp);
                int sx = Mathf.RoundToInt(a.x + dx * baseT + nx * wob + Mathf.Sin(life * 5.2f + s * 2.1f) * 1.2f);
                int sy = Mathf.RoundToInt(a.y + dy * baseT + ny * wob - (1.5f + life * 9.5f));
                float fade = 1f - life;
                PutA(sx, sy, fade > 0.45f ? ColLanternCore : ColLanternDim, Mathf.Clamp01(fade * 1.15f));
            }
        }

        /// <summary>ホバー先ノードから上方向 (dy < 0) へ高密度に昇る純粋な 1px 火の粉 (案D・根元は純白→上へ暖金、グロー無し)。</summary>
        private void DrawRisingNodeSparks(float cx, float cy, int seed, float time)
        {
            const int Count = 16;
            for (int s = 0; s < Count; s++)
            {
                float speed = 0.52f + H2d(s, seed, 419) * 0.30f;
                float life = (time * speed + H2d(s, seed, 521)) % 1f;
                float ox = (H2d(s, seed, 709) - 0.5f) * 16f + Mathf.Sin(life * 4.8f + s * 1.7f) * 1.1f;
                float rise = 4.5f + life * 17.5f;
                int sx = Mathf.RoundToInt(cx + ox);
                int sy = Mathf.RoundToInt(cy - rise);
                float fade = 1f - life;
                if (fade > 0.52f) Put(sx, sy, PureWhite);
                else PutA(sx, sy, CrispGold, Mathf.Clamp01(fade * 1.85f));
            }
        }

        // ── 見た目専用ノイズ (GameRng を一切引かない決定論ハッシュ) ──

        private static float H2d(int x, int y, int seed)
        {
            unchecked
            {
                uint v = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
                v = (v ^ (v >> 13)) * 1274126177u;
                return (v ^ (v >> 16)) / 4294967296f;
            }
        }

        private static float VNoise(float x, float y, float scale, int seed)
        {
            float fx = x / scale, fy = y / scale;
            int ix = Mathf.FloorToInt(fx), iy = Mathf.FloorToInt(fy);
            float tx = fx - ix, ty = fy - iy;
            tx = tx * tx * (3f - 2f * tx);
            ty = ty * ty * (3f - 2f * ty);
            float a = H2d(ix, iy, seed), b = H2d(ix + 1, iy, seed);
            float c = H2d(ix, iy + 1, seed), d = H2d(ix + 1, iy + 1, seed);
            return (a + (b - a) * tx) * (1f - ty) + (c + (d - c) * tx) * ty;
        }

        private static float FbmSmooth(float x, float y, int seed)
            => 0.62f * VNoise(x, y, 76f, seed) + 0.28f * VNoise(x, y, 34f, seed + 11) + 0.10f * VNoise(x, y, 14f, seed + 29);
    }
}
