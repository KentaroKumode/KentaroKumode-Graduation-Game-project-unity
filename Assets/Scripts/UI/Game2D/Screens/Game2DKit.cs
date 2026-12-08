using System.Collections.Generic;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>読み出した絵 (上の行が先頭)。</summary>
    public sealed class KitSrc
    {
        public int w, h; public Color32[] px;

        public static KitSrc From(Texture2D t)
        {
            if (t == null) return null;
            var s = new KitSrc { w = t.width, h = t.height, px = new Color32[t.width * t.height] };
            var p = t.GetPixels32();
            for (int y = 0; y < s.h; y++) System.Array.Copy(p, (s.h - 1 - y) * s.w, s.px, y * s.w, s.w);
            return s;
        }
    }

    public static class Game2DKit
    {
        public static readonly Color32 Ink = new Color32(0xd9, 0xd4, 0xc4, 255), Dim = new Color32(0x8b, 0x7a, 0x60, 255), Faint = new Color32(0x5a, 0x55, 0x48, 255),
            Dark = new Color32(0x05, 0x03, 0x02, 255), Off = new Color32(0x2a, 0x22, 0x18, 255), Well = new Color32(0x1c, 0x22, 0x1e, 255),
            Amber = new Color32(0xe0, 0xa0, 0x30, 255), Red = new Color32(0xe0, 0x60, 0x3c, 255), Blue = new Color32(0x4a, 0x86, 0xd8, 255), Gold = new Color32(0xd8, 0xb4, 0x3a, 255),
            Green = new Color32(0x6c, 0xc0, 0x6c, 255), Ivory = new Color32(0xe8, 0xdc, 0xc0, 255);

        private static KitSrc _frame, _btn, _go, _die, _row, _tab, _chip, _banner, _slot, _lampOn, _lampOff, _round, _dial, _gauge, _atlas; private static KitSrc[] _dice = new KitSrc[6];
        private static string[] _iconNames = new string[0]; private static bool _init;
        /// <summary>true の間は、 生成した絵を一切使わず、 長方形 + 文字だけで描く (仮置きの見た目の確認用・2026-10-24)。 絵を戻す時は false。</summary>
        public const bool Plain = true;
        public static void Reset() { _init = false; }
        private static void Init()
        {
            if (_init) return; _init = true;
            if (Plain) return;
            var a = Game2DKitAssets.Instance; if (a == null) return;
            _frame = KitSrc.From(a.frameTex); _btn = KitSrc.From(a.btnTex); _go = KitSrc.From(a.goTex); _die = KitSrc.From(a.dieTex);
            _row = KitSrc.From(a.rowTex); _tab = KitSrc.From(a.tabTex); _chip = KitSrc.From(a.chipTex); _banner = KitSrc.From(a.bannerTex); _slot = KitSrc.From(a.slotTex);
            _lampOn = KitSrc.From(a.lampOnTex); _lampOff = KitSrc.From(a.lampOffTex); _round = KitSrc.From(a.roundTex); _dial = KitSrc.From(a.dialTex); _gauge = KitSrc.From(a.gaugeTex);
            _atlas = KitSrc.From(a.iconAtlas); _iconNames = string.IsNullOrEmpty(a.iconNames) ? new string[0] : a.iconNames.Split(',');
            for (int i = 0; i < 6; i++) _dice[i] = a.diceTex != null && i < a.diceTex.Length ? KitSrc.From(a.diceTex[i]) : null;
        }
        public static KitSrc Frame { get { if (Plain) return null; Init(); return _frame; } }
        public static KitSrc Btn { get { if (Plain) return null; Init(); return _btn; } }
        public static KitSrc Go { get { if (Plain) return null; Init(); return _go; } }
        public static KitSrc Die { get { if (Plain) return null; Init(); return _die; } }
        public static KitSrc Row { get { if (Plain) return null; Init(); return _row; } }
        public static KitSrc Tab { get { if (Plain) return null; Init(); return _tab; } }
        public static KitSrc Chip { get { if (Plain) return null; Init(); return _chip; } }
        public static KitSrc Banner { get { if (Plain) return null; Init(); return _banner; } }
        public static KitSrc Slot { get { if (Plain) return null; Init(); return _slot; } }
        public static KitSrc LampOn { get { if (Plain) return null; Init(); return _lampOn; } }
        public static KitSrc LampOff { get { if (Plain) return null; Init(); return _lampOff; } }
        public static KitSrc Round { get { if (Plain) return null; Init(); return _round; } }
        public static KitSrc Dial { get { if (Plain) return null; Init(); return _dial; } }
        public static KitSrc Gauge { get { if (Plain) return null; Init(); return _gauge; } }
        public static KitSrc DieFace(int v) { if (Plain) return null; Init(); return v >= 1 && v <= 6 ? _dice[v - 1] : null; }
        /// <summary>アイコンのアトラスの中の位置 (見つからなければ -1)。</summary>
        public static int IconIndex(string name) { if (Plain) return -1; Init(); if (_atlas == null || name == null) return -1; return System.Array.IndexOf(_iconNames, name); }
        public static KitSrc Atlas { get { if (Plain) return null; Init(); return _atlas; } }

        private static readonly Dictionary<string, KitSrc> _itemIcons = new Dictionary<string, KitSrc>();
        /// <summary>品のアイコン (Resources/Game2D/Icons/Items/&lt;id&gt;.png・16×16)。 無ければ null。 読み出しは 1 品 1 回。</summary>
        public static KitSrc ItemIcon(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (_itemIcons.TryGetValue(id, out var s)) return s;
            s = LoadReadable(Resources.Load<Texture2D>("Game2D/Icons/Items/" + id));
            if (s == null && GameLoop.EquippedDie.IsDie(id))      // 賽は絵のファイルを持たない: 賽ごとの材質の面 (5 の目・18×18) の真ん中 16×16 をアイコンにする
            {
                var img = Game2DDiceSkins.Of(id).Img(5); s = new KitSrc { w = 16, h = 16, px = new Color32[256] };
                for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++) s.px[y * 16 + x] = img[(y + 1) * Game2DDiceRoll.Face + x + 1];
            }
            _itemIcons[id] = s;
            return s;
        }

        private static readonly Dictionary<string, KitSrc> _mono = new Dictionary<string, KitSrc>();
        /// <summary>1 色の絵 (Resources/Game2D/Icons/mono/&lt;name&gt;.png.bytes・Kenney の 1-bit 素材・Tools/kenney/bake_kenney.py)。 描く時に色を乗せる。 無ければ null。</summary>
        public static KitSrc MonoIcon(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (_mono.TryGetValue(name, out var s)) return s;
            var a = Resources.Load<TextAsset>("Game2D/Icons/mono/" + name + ".png");
            if (a != null) { var t = new Texture2D(2, 2, TextureFormat.RGBA32, false); t.LoadImage(a.bytes); s = KitSrc.From(t); Object.Destroy(t); }
            return _mono[name] = s;
        }

        private static readonly Dictionary<string, KitSrc> _art = new Dictionary<string, KitSrc>();
        /// <summary>画面の絵 (Resources/Game2D/Gui/screens/&lt;name&gt;.png.bytes・宝箱・休憩の背景とボタンの絵)。 色はそのまま打つ。 無ければ null。</summary>
        public static KitSrc Art(string name)
        {
            if (_art.TryGetValue(name, out var s)) return s;
            var a = Resources.Load<TextAsset>("Game2D/Gui/screens/" + name + ".png");
            if (a != null) { var t = new Texture2D(2, 2, TextureFormat.RGBA32, false); t.LoadImage(a.bytes); s = KitSrc.From(t); Object.Destroy(t); }
            return _art[name] = s;
        }

        // ── 戦闘の HUD と同じ板 (Game2DBattleLcd.Plate) の色: 店・休憩・設定・地図の HUD が使う ──
        public static readonly Color32 PlateEdge = new Color32(10, 8, 10, 255), PlateLo = new Color32(0x1a, 0x15, 0x0f, 255),
            GoBody = new Color32(0x3a, 0x2e, 0x16, 255), OffBody = new Color32(0x1a, 0x16, 0x12, 255), OffHi = new Color32(0x3a, 0x36, 0x2f, 255),
            Band = new Color32(0x2c, 0x34, 0x30, 255), Khaki = new Color32(0x6a, 0x56, 0x38, 255);

        /// <summary>テクスチャを KitSrc にする。 取り込みで読み出し不可でも、 一度描き写して読む。 null なら null。</summary>
        private static KitSrc LoadReadable(Texture2D t)
        {
            if (t == null) return KitSrc.From(t);
            if (t.isReadable) return KitSrc.From(t);
            var rt = RenderTexture.GetTemporary(t.width, t.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active; Graphics.Blit(t, rt); RenderTexture.active = rt;
            var c = new Texture2D(t.width, t.height, TextureFormat.RGBA32, false); c.ReadPixels(new Rect(0, 0, t.width, t.height), 0, 0); c.Apply(false);
            RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
            var s = KitSrc.From(c); Object.Destroy(c);
            return s;
        }

        private static readonly Dictionary<ItemSystem.ItemRarity, KitSrc> _frames = new Dictionary<ItemSystem.ItemRarity, KitSrc>();
        /// <summary>レアリティの枠 (Resources/Game2D/Icons/Frames/frame_*.png・18×18・2026-11-08)。 銅・銀・金は icon_flame.png の絵、
        /// 伝説は手描きの偏光の絵。 品のアイコン (16×16) を 1 ドット内側に置き、 その上に重ねる。 該当なし・絵が無ければ null。</summary>
        public static KitSrc RarityFrame(ItemSystem.ItemRarity r)
        {
            if (_frames.TryGetValue(r, out var s)) return s;
            string n = r == ItemSystem.ItemRarity.BRONZE ? "bronze" : r == ItemSystem.ItemRarity.SILVER ? "silver"
                     : r == ItemSystem.ItemRarity.GOLD ? "gold" : r == ItemSystem.ItemRarity.LEGENDARY ? "legendary" : null;
            s = n == null ? null : LoadReadable(Resources.Load<Texture2D>("Game2D/Icons/Frames/frame_" + n));
            if (s != null && s.px == null) s = null;
            _frames[r] = s;
            return s;
        }

        private static KitSrc _glintSrc; private static int[] _glintPath;
        private static readonly float[] GlintA = { 1f, 0.85f, 0.6f, 0.38f, 0.2f };
        /// <summary>伝説の枠の光 (2026-11-08)。 向かい合わせの 2 つの光が、 枠の線のドットだけを左上から時計回りに回り続ける。
        /// 1 コマ (tick) に 4 ドット進む・頭は 2 度足して白く飛ばし、 尾 4 ドットは薄く。 加算は枠の色に白を足して作る。</summary>
        public static void FrameGlint(KitPix p, KitSrc frame, int x, int y, int tick)
        {
            if (frame == null || frame.px == null) return;
            if (_glintSrc != frame)
            {
                var pts = new List<KeyValuePair<float, int>>();
                float cx = (frame.w - 1) * 0.5f, cy = (frame.h - 1) * 0.5f;
                for (int j = 0; j < frame.h; j++)
                    for (int i = 0; i < frame.w; i++)
                        if (frame.px[j * frame.w + i].a >= 128)
                            pts.Add(new KeyValuePair<float, int>((Mathf.Atan2(j - cy, i - cx) + Mathf.PI * 0.75f + Mathf.PI * 2f) % (Mathf.PI * 2f), j * frame.w + i));
                pts.Sort((a, b) => a.Key.CompareTo(b.Key));
                _glintPath = new int[pts.Count]; for (int k = 0; k < pts.Count; k++) _glintPath[k] = pts[k].Value;
                _glintSrc = frame;
            }
            int n = _glintPath.Length; if (n == 0) return;
            int half = n / 2, head = (tick * 4) % n;
            for (int o = 0; o < 2; o++)
                for (int t = 0; t < GlintA.Length; t++)
                {
                    int pos = _glintPath[(((head + o * half - t) % n) + n) % n];
                    var c = frame.px[pos]; float a = GlintA[t] * (t == 0 ? 2f : 1f);
                    p.Set(x + pos % frame.w, y + pos / frame.w, new Color32(
                        (byte)Mathf.Min(255, c.r + 255f * a), (byte)Mathf.Min(255, c.g + 250f * a), (byte)Mathf.Min(255, c.b + 242f * a), 255));
                }
        }

        /// <summary>字の幅 (既定のフォント・GameFont)。 scale は旧 3×5 の字の名残で、 今は使わない。</summary>
        public static int TextWidth(string s, int scale = 1) => Game2DJpFont.Width(s);
    }

    /// <summary>1 枚のテクスチャへ dot を打つ道具 (上が先頭の座標)。</summary>
    public sealed class KitPix
    {
        public readonly int w, h; public readonly Color32[] px;
        public KitPix(int w, int h) { this.w = w; this.h = h; px = new Color32[w * h]; }
        public void Clear() => System.Array.Clear(px, 0, px.Length);

        public void Set(int x, int y, Color32 c) { if (x >= 0 && y >= 0 && x < w && y < h) px[(h - 1 - y) * w + x] = c; }
        public void Rect(int x, int y, int rw, int rh, Color32 c) { for (int j = 0; j < rh; j++) for (int i = 0; i < rw; i++) Set(x + i, y + j, c); }
        public void Box(int x, int y, int rw, int rh, Color32 fill, Color32 edge) { Rect(x, y, rw, rh, edge); Rect(x + 1, y + 1, rw - 2, rh - 2, fill); }

        /// <summary>字を描く (既定のフォント・GameFont・2026-11-11 に旧 3×5 の字から変更)。 (x, y) は字の枠 (高さ <see cref="Game2DJpFont.Cell"/>) の左上。
        /// scale は旧 3×5 の字の名残で、 今は使わない (ドット字は拡大しない)。</summary>
        public void Text(string s, int x, int y, Color32 c, int scale = 1) { if (!string.IsNullOrEmpty(s)) Game2DJpFont.Draw(this, s, x, y, c); }
        public void TextC(string s, RectInt r, Color32 c, int scale = 1) { Text(s, r.x + (r.width - Game2DKit.TextWidth(s)) / 2, r.y + (r.height - Game2DJpFont.Cell) / 2 + 1, c); }
        public void TextR(string s, int right, int y, Color32 c, int scale = 1) { Text(s, right - Game2DKit.TextWidth(s, scale), y, c, scale); }

        /// <summary>幅 maxW (dot) に収まるよう、 空白で折り返して描く。 戻り値 = 描いた行数。</summary>
        public int Wrap(string s, int x, int y, int maxW, Color32 c, int lineH = 8)
        {
            int per = Mathf.Max(1, (maxW + 1) / 4), lines = 0; var words = s.Split(' '); var cur = "";
            foreach (var wd in words)
            {
                if (cur.Length > 0 && cur.Length + 1 + wd.Length > per) { Text(cur, x, y + lines * lineH, c); lines++; cur = wd; }
                else cur = cur.Length == 0 ? wd : cur + " " + wd;
            }
            if (cur.Length > 0) { Text(cur, x, y + lines * lineH, c); lines++; }
            return lines;
        }

        /// <summary>行・タブ・計器の台 (暗い金属の板): 縁・上の照り・下の影つき。 mul = 明るさ (1 = 標準)。</summary>
        public void Plate(int x, int y, int rw, int rh, float mul = 1f)
        {
            Color32 F(int r, int g, int b) => new Color32((byte)Mathf.Min(255, r * mul), (byte)Mathf.Min(255, g * mul), (byte)Mathf.Min(255, b * mul), 255);
            Rect(x, y, rw, rh, Game2DKit.Dark);
            Rect(x + 1, y + 1, rw - 2, rh - 2, F(0x2c, 0x34, 0x30));
            Rect(x + 1, y + 1, rw - 2, 1, F(0x4a, 0x54, 0x4c)); Rect(x + 1, y + rh - 2, rw - 2, 1, F(0x1c, 0x22, 0x1e));
        }

        /// <summary>戦闘と同じ板: 黒い縁 1 + 帯 1 (上と左が hi・下と右が lo) + 面。 四隅は斜めに落とす (cut)。 式は Game2DBattleLcd.Plate と同じ。</summary>
        public void PlateB(int x, int y, int rw, int rh, Color32 body, Color32 hi, Color32 lo, int cut = 2)
        {
            for (int j = 0; j < rh; j++)
                for (int i = 0; i < rw; i++)
                {
                    int d = Mathf.Min(Mathf.Min(i + j, (rw - 1 - i) + j), Mathf.Min(i + (rh - 1 - j), (rw - 1 - i) + (rh - 1 - j)));
                    if (d < cut) continue;
                    bool edge = i == 0 || j == 0 || i == rw - 1 || j == rh - 1 || d == cut;
                    Set(x + i, y + j, edge ? Game2DKit.PlateEdge : i == 1 || j == 1 || (d == cut + 1 && i + j == cut + 1) ? hi : i == rw - 2 || j == rh - 2 ? lo : body);
                }
        }
        /// <summary>板の決まった色: go = 主役 (暗い金の面 + 金の帯)・hover = 琥珀の帯・off = 押せない (沈んだ面)。</summary>
        public void PlateB(RectInt r, bool go = false, bool hover = false, bool off = false)
            => PlateB(r.x, r.y, r.width, r.height, off ? Game2DKit.OffBody : go ? Game2DKit.GoBody : Game2DKit.Off,
                      off ? Game2DKit.OffHi : hover ? Game2DKit.Amber : go ? Game2DKit.Gold : Game2DKit.Dim, Game2DKit.PlateLo);

        /// <summary>窓の盤: 黒い外枠 (角 2 dot 落とし) + カーキの細い線 + 面。</summary>
        public void Board(int x, int y, int rw, int rh)
        {
            Rect(x + 2, y, rw - 4, rh, Game2DKit.PlateEdge); Rect(x, y + 2, rw, rh - 4, Game2DKit.PlateEdge); Rect(x + 1, y + 1, rw - 2, rh - 2, Game2DKit.PlateEdge);
            Rect(x + 2, y + 1, rw - 4, rh - 2, Game2DKit.Khaki); Rect(x + 1, y + 2, rw - 2, rh - 4, Game2DKit.Khaki);
            Rect(x + 2, y + 2, rw - 4, rh - 4, Game2DKit.Well);
        }

        /// <summary>四隅の照準 (選んでいる品の印・長さ n)。</summary>
        public void Ticks(int x, int y, int rw, int rh, Color32 c, int n = 5)
        {
            for (int i = 0; i < n; i++)
            {
                Set(x + i, y, c); Set(x, y + i, c); Set(x + rw - 1 - i, y, c); Set(x + rw - 1, y + i, c);
                Set(x + i, y + rh - 1, c); Set(x, y + rh - 1 - i, c); Set(x + rw - 1 - i, y + rh - 1, c); Set(x + rw - 1, y + rh - 1 - i, c);
            }
        }

        /// <summary>'#' の所を col で打つ小さな絵。</summary>
        public void Bits(string[] rows, int x, int y, Color32 col)
        {
            for (int j = 0; j < rows.Length; j++) for (int i = 0; i < rows[j].Length; i++) if (rows[j][i] == '#') Set(x + i, y + j, col);
        }

        /// <summary>絵を (x, y) へ tw×th に最近傍で合わせて打つ (透明は飛ばす)。 色・明るさは変えない。</summary>
        public void Sprite(KitSrc s, int x, int y, int tw, int th)
        {
            if (s == null) { Box(x, y, tw, th, Game2DKit.Off, Game2DKit.Dark); return; }
            for (int j = 0; j < th; j++)
                for (int i = 0; i < tw; i++)
                {
                    var c = s.px[(j * s.h / th) * s.w + (i * s.w / tw)]; if (c.a < 128) continue;
                    Set(x + i, y + j, new Color32(c.r, c.g, c.b, 255));
                }
        }

        private void Put(int x, int y, Color32 c) { if (c.a >= 128) Set(x, y, new Color32(c.r, c.g, c.b, 255)); }

        /// <summary>枠の絵を 9 分割して、 w×h いっぱいに敷く (角はそのまま・辺はタイル・中は center)。</summary>
        public void NineSlice(KitSrc s, int b, Color32 center, int ox = 0, int oy = 0, int fw = -1, int fh = -1)
        {
            if (fw < 0) fw = w; if (fh < 0) fh = h;
            if (s == null) { Box(ox, oy, fw, fh, center, new Color32(0x6a, 0x56, 0x38, 255)); return; }
            Rect(ox, oy, fw, fh, center);
            int mw = s.w - 2 * b, mh = s.h - 2 * b;
            for (int x = b; x < fw - b; x++)
                for (int j = 0; j < b; j++)
                {
                    int sx = b + ((x - b) % mw);
                    Put(ox + x, oy + j, s.px[j * s.w + sx]); Put(ox + x, oy + fh - b + j, s.px[(s.h - b + j) * s.w + sx]);
                }
            for (int y = b; y < fh - b; y++)
                for (int i = 0; i < b; i++)
                {
                    int sy = b + ((y - b) % mh);
                    Put(ox + i, oy + y, s.px[sy * s.w + i]); Put(ox + fw - b + i, oy + y, s.px[sy * s.w + s.w - b + i]);
                }
            for (int j = 0; j < b; j++)
                for (int i = 0; i < b; i++)
                {
                    Put(ox + i, oy + j, s.px[j * s.w + i]); Put(ox + fw - b + i, oy + j, s.px[j * s.w + s.w - b + i]);
                    Put(ox + i, oy + fh - b + j, s.px[(s.h - b + j) * s.w + i]); Put(ox + fw - b + i, oy + fh - b + j, s.px[(s.h - b + j) * s.w + s.w - b + i]);
                }
        }

        /// <summary>
        /// アイコン: PixelLab で作った絵 (アトラス) にあればそれを size×size に最近傍で合わせて、 色を変えずに打つ。 無ければ地図のノードの絵 (17×17・1 色) を col で塗る。
        /// </summary>
        public void AnyIcon(string name, int x, int y, int size, Color32 col)
        {
            if (Game2DKit.Plain)          // 1 色の絵 (Kenney・あれば) か、 長方形 + 名前の頭文字
            {
                var m = Game2DKit.MonoIcon(name);
                if (m != null && m.w <= size && m.h <= size)
                {
                    int ox = x + (size - m.w) / 2, oy = y + (size - m.h) / 2;
                    for (int j = 0; j < m.h; j++) for (int i = 0; i < m.w; i++) if (m.px[j * m.w + i].a >= 128) Set(ox + i, oy + j, col);
                    return;
                }
                Box(x, y, size, size, Game2DKit.Off, col);
                if (!string.IsNullOrEmpty(name)) { string t = name.Substring(0, Mathf.Min(name.Length, size >= 16 ? 3 : 2)); Text(t, x + (size - Game2DKit.TextWidth(t)) / 2, y + (size - 5) / 2, col); }
                return;
            }
            int k = Game2DKit.IconIndex(name);
            if (k < 0) { Icon(name, x, y, col, 1); return; }          // 生成した絵が無い名前だけ、 地図のノードの絵を col で塗る
            var a = Game2DKit.Atlas; int cols = a.w / 48, cx = (k % cols) * 48, cy = (k / cols) * 48;
            for (int j = 0; j < size; j++)
                for (int i = 0; i < size; i++)
                {
                    var c = a.px[(cy + j * 48 / size) * a.w + cx + i * 48 / size]; if (c.a < 128) continue;
                    Set(x + i, y + j, new Color32(c.r, c.g, c.b, 255));          // 生成した絵の色のまま
                }
        }

        /// <summary>ゲージ: 生成した帯の絵を、 そのまま台として w×h に敷き、 frac ぶんの塗り (fill の色) を台の内側へ上から描く。 絵の色は変えない。</summary>
        public void GaugeBar(KitSrc g, int x, int y, int bw, int bh, float frac, Color32 fill)
        {
            frac = Mathf.Clamp01(frac);
            if (g == null) { Box(x, y, bw, bh, Game2DKit.Off, Game2DKit.Dark); Rect(x + 1, y + 1, Mathf.RoundToInt((bw - 2) * frac), bh - 2, fill); return; }
            int th = Mathf.Max(8, g.h * bw / g.w), oy = y - (th - bh) / 2;      // 縦横の比は絵のまま
            Sprite(g, x, oy, bw, th);
            int bandTop = oy + 7 * th / g.h + 1, bandH = Mathf.Max(2, 11 * th / g.h - 2);      // 絵の中の帯の位置 (絵の 7〜18 行目)
            Rect(x + 3, bandTop, Mathf.RoundToInt((bw - 6) * frac), bandH, fill);
        }

        /// <summary>ノードのアイコン (17×17・'1' の所を col で塗る)。 scale 倍 (整数)。</summary>
        public void Icon(string name, int x, int y, Color32 col, int scale = 1)
        {
            var rows = Game2DMapView.IconRows(name); if (rows == null) return;
            for (int j = 0; j < rows.Length; j++) for (int i = 0; i < rows[j].Length; i++) if (rows[j][i] == '1') Rect(x + i * scale, y + j * scale, scale, scale, col);
        }

        /// <summary>出現キーワード 4 枠ロック用の 7x8 ピクセル錠前アイコンを描く。</summary>
        private static readonly string[] LockGlyphRows =
        {
            "..111..",
            ".1...1.",
            ".1...1.",
            "1111111",
            "111.111",
            "111.111",
            "1111111",
            "1111111",
        };

        /// <summary>7x8 ピクセル錠前アイコンを描く（鍵穴部は背景色を保つ）。</summary>
        public void LockIcon(int x, int y, Color32 col) => Glyph(LockGlyphRows, x, y, col, 1);

        /// <summary>小さい絵 (文字列の行) を col で塗る。</summary>
        public void Glyph(string[] rows, int x, int y, Color32 col, int scale = 1)
        {
            for (int j = 0; j < rows.Length; j++) for (int i = 0; i < rows[j].Length; i++) if (rows[j][i] == '1') Rect(x + i * scale, y + j * scale, scale, scale, col);
        }

        public Texture2D Apply(Texture2D t) { t.SetPixels32(px); t.Apply(false); return t; }
    }
}
