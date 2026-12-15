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
            Dark = new Color32(0x05, 0x03, 0x02, 255), Off = new Color32(0x2a, 0x22, 0x18, 255), Well = new Color32(0x1f, 0x1a, 0x14, 255),
            Amber = new Color32(0xe0, 0xa0, 0x30, 255), Red = new Color32(0xf0, 0x76, 0x56, 255), Blue = new Color32(0x58, 0x94, 0xe4, 255), Gold = new Color32(0xd8, 0xb4, 0x3a, 255),
            Green = new Color32(0x6c, 0xc0, 0x6c, 255), Ivory = new Color32(0xe8, 0xdc, 0xc0, 255);

        /// <summary>旧 PixelLab 仮絵キットは廃止済み (常時 true)。 呼び出し互換のため定数のみ残置。</summary>
        public const bool Plain = true;
        public static void Reset() { }
        public static KitSrc Frame => null;
        public static KitSrc Btn => null;
        public static KitSrc Go => null;
        public static KitSrc Die => null;
        public static KitSrc Row => null;
        public static KitSrc Tab => null;
        public static KitSrc Chip => null;
        public static KitSrc Banner => null;
        public static KitSrc Slot => null;
        public static KitSrc LampOn => null;
        public static KitSrc LampOff => null;
        public static KitSrc Round => null;
        public static KitSrc Dial => null;
        public static KitSrc Gauge => null;
        public static KitSrc DieFace(int v) => null;
        /// <summary>アイコンのアトラスの中の位置 (旧アトラス廃止のため常に -1)。</summary>
        public static int IconIndex(string name) => -1;
        public static KitSrc Atlas => null;

        private static readonly Dictionary<string, KitSrc> _itemIcons = new Dictionary<string, KitSrc>();
        /// <summary>品のアイコン (Resources/Game2D/Icons/Items/&lt;id&gt;.png・16×16)。 無ければ null。 読み出しは 1 品 1 回。</summary>
        public static KitSrc ItemIcon(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (_itemIcons.TryGetValue(id, out var s)) return s;
            s = LoadReadable(Resources.Load<Texture2D>("Game2D/Icons/Items/" + id));
            if (s == null && GameLoop.EquippedDie.IsDie(id))      // 賽は全 20 種共通の 2:1 アイソメ 3D 立体アイコン (Game2DDiceIcons・16×16 RGBA)
                s = Game2DDiceIcons.Icon16(id);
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
            if (a != null) { var t = new Texture2D(2, 2, TextureFormat.RGBA32, false); t.LoadImage(a.bytes); s = KitSrc.From(t); if (Application.isPlaying) Object.Destroy(t); else Object.DestroyImmediate(t); }
            return _mono[name] = s;
        }

        private static readonly Dictionary<string, KitSrc> _art = new Dictionary<string, KitSrc>();
        private static readonly Dictionary<string, KitSrc> _uiIcons = new Dictionary<string, KitSrc>();
        private static bool[] _k5bMask1x, _k5bMask2x;
        private static bool _k5bInit1x, _k5bInit2x;
        private static KitSrc _heartRed, _heartGold;
        private static bool _heartRedInit, _heartGoldInit;

        /// <summary>Tier 2 共通 UI アイコン (Resources/Game2D/Icons/ui_&lt;name&gt;.png.bytes・案4 フチなし暗影＋2色)。 未配置時は null。</summary>
        public static KitSrc UiIcon(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (_uiIcons.TryGetValue(name, out var s)) return s;
            s = LoadPngBytes("Game2D/Icons/ui_" + name + ".png");
            _uiIcons[name] = s;
            return s;
        }

        /// <summary>HP 用 Kenney ハート (Resources/Game2D/Icons/heart_red.png.bytes / heart_gold.png.bytes・黒縁込み 12×10)。 未配置・読込不可時は null。</summary>
        public static KitSrc HeartIcon(bool gold)
        {
            if (gold)
            {
                if (_heartGoldInit) return _heartGold;
                _heartGoldInit = true;
                _heartGold = LoadPngBytes("Game2D/Icons/heart_gold.png");
                return _heartGold;
            }
            if (_heartRedInit) return _heartRed;
            _heartRedInit = true;
            _heartRed = LoadPngBytes("Game2D/Icons/heart_red.png");
            return _heartRed;
        }

        private static KitSrc LoadPngBytes(string resourcePath)
        {
            var a = Resources.Load<TextAsset>(resourcePath);
            if (a == null || a.bytes == null || a.bytes.Length == 0) return null;
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            KitSrc s = null;
            if (t.LoadImage(a.bytes) && t.width > 0 && t.height > 0) s = KitSrc.From(t);
            if (Application.isPlaying) Object.Destroy(t);
            else Object.DestroyImmediate(t);
            return s;
        }

        /// <summary>画面の絵 (Resources/Game2D/Gui/screens/&lt;name&gt;.png.bytes または Texture2D)。 色はそのまま打つ。 無ければ null。</summary>
        public static KitSrc Art(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (_art.TryGetValue(name, out var s)) return s;
            var a = Resources.Load<TextAsset>("Game2D/Gui/screens/" + name + ".png");
            if (a != null) { var t = new Texture2D(2, 2, TextureFormat.RGBA32, false); t.LoadImage(a.bytes); s = KitSrc.From(t); if (Application.isPlaying) Object.Destroy(t); else Object.DestroyImmediate(t); }
            else s = LoadReadable(Resources.Load<Texture2D>("Game2D/Gui/screens/" + name));
            return _art[name] = s;
        }

        // ── Kenney Fantasy UI Borders #009 (K5b) 統一枠パレット & 9-slice マスク ──
        public static readonly Color32 K5bGoldHi  = new Color32(224, 186, 108, 255),
                                       K5bAmberHi = new Color32(246, 206, 118, 255),
                                       K5bGoldMid = new Color32(158, 134, 92, 255),
                                       K5bGoldDim = new Color32(94, 82, 64, 255),
                                       K5bSilver  = new Color32(184, 176, 162, 255);

        /// <summary>K5b 1×1 dot (24×24・1px線・4×4角スタッド) の不透明マスク。 無ければ null。</summary>
        public static bool[] K5bMask1x
        {
            get
            {
                if (!_k5bInit1x) { _k5bInit1x = true; _k5bMask1x = BuildMask(Art("k5b_border_1x"), 24); }
                return _k5bMask1x;
            }
        }

        /// <summary>K5b 2×2 dot (48×48・2px線・8×8角スタッド) の不透明マスク。 無ければ null。</summary>
        public static bool[] K5bMask2x
        {
            get
            {
                if (!_k5bInit2x) { _k5bInit2x = true; _k5bMask2x = BuildMask(Art("k5b_border_2x"), 48); }
                return _k5bMask2x;
            }
        }

        private static bool[] BuildMask(KitSrc src, int expect)
        {
            if (src == null || src.px == null || src.w != expect || src.h != expect) return null;
            var m = new bool[expect * expect];
            for (int i = 0; i < m.Length; i++) m[i] = src.px[i].a >= 128;
            return m;
        }

        /// <summary>K5b 9-slice マスクの局所座標 (i, j) ∈ [0..rw-1]×[0..rh-1] が枠ドットか判定する。</summary>
        public static bool SampleK5b(bool[] mask, int size, int corner, int rw, int rh, int i, int j)
        {
            int ms = Mathf.Min(corner, Mathf.Min(rw / 2, rh / 2));
            int sx = i < ms ? i : (i >= rw - ms ? size - (rw - i) : size / 2);
            int sy = j < ms ? j : (j >= rh - ms ? size - (rh - j) : size / 2);
            return mask[sy * size + sx];
        }

        /// <summary>従来の PlateB hi 色から K5b 枠のアンティーク真鍮/金ティントへ変換する。</summary>
        public static Color32 K5bTintFromHi(Color32 hi)
        {
            if (hi.r == Amber.r && hi.g == Amber.g && hi.b == Amber.b) return K5bAmberHi;
            if (hi.r == Gold.r && hi.g == Gold.g && hi.b == Gold.b) return K5bGoldHi;
            if (hi.r == OffHi.r && hi.g == OffHi.g && hi.b == OffHi.b) return K5bGoldDim;
            if (hi.r == Faint.r && hi.g == Faint.g && hi.b == Faint.b) return K5bGoldDim;
            if (hi.r == Dim.r && hi.g == Dim.g && hi.b == Dim.b) return K5bGoldMid;
            if (hi.r == Khaki.r && hi.g == Khaki.g && hi.b == Khaki.b) return K5bGoldMid;
            if (hi.r == Red.r && hi.g == Red.g && hi.b == Red.b) return Red;
            if (hi.r == Ink.r && hi.g == Ink.g && hi.b == Ink.b) return K5bSilver;
            // その他 (戦闘HUDのGold2=255,232,160 / DimC / Bone など) は明るさ・色相を保ちつつ antique gold 域に寄せる
            if (hi.r >= 230 && hi.g >= 190) return K5bAmberHi;
            if (hi.r >= 200 && hi.g < 120) return hi;
            if (hi.r >= 170 && hi.g >= 150) return K5bGoldHi;
            if (hi.r <= 100 && hi.g <= 90) return K5bGoldDim;
            return K5bGoldMid;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _art.Clear(); _uiIcons.Clear(); _itemIcons.Clear(); _mono.Clear(); _frames.Clear();
            _k5bMask1x = null; _k5bMask2x = null; _k5bInit1x = false; _k5bInit2x = false; _glintSrc = null;
            _heartRed = null; _heartGold = null; _heartRedInit = false; _heartGoldInit = false;
        }

        // ── 戦闘の HUD と同じ板 (Game2DBattleLcd.Plate) の色: 店・休憩・設定・地図の HUD が使う ──
        public static readonly Color32 PlateEdge = new Color32(10, 8, 10, 255), PlateLo = new Color32(0x1a, 0x15, 0x0f, 255),
            GoBody = new Color32(0x3a, 0x2e, 0x16, 255), OffBody = new Color32(0x1a, 0x16, 0x12, 255), OffHi = new Color32(0x3a, 0x36, 0x2f, 255),
            Band = new Color32(0x38, 0x2c, 0x1c, 255), Khaki = new Color32(0x6a, 0x56, 0x38, 255);

        private static readonly Dictionary<string, KitSrc> _resTex = new Dictionary<string, KitSrc>();
        /// <summary>Resources 配下の Texture2D を非 readable でも読める KitSrc としてキャッシュ取得する (kit_gui/book 等)。</summary>
        internal static KitSrc LoadResourceTex(string resourcePath)
        {
            if (string.IsNullOrEmpty(resourcePath)) return null;
            if (_resTex.TryGetValue(resourcePath, out var cached)) return cached;
            var t = Resources.Load<Texture2D>(resourcePath);
            var s = LoadReadable(t);
            _resTex[resourcePath] = s;
            return s;
        }

        /// <summary>テクスチャを KitSrc にする。 取り込みで読み出し不可でも、 一度描き写して読む。 null なら null。</summary>
        private static KitSrc LoadReadable(Texture2D t)
        {
            if (t == null) return KitSrc.From(t);
            if (t.isReadable) return KitSrc.From(t);
            var rt = RenderTexture.GetTemporary(t.width, t.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active; Graphics.Blit(t, rt); RenderTexture.active = rt;
            var c = new Texture2D(t.width, t.height, TextureFormat.RGBA32, false); c.ReadPixels(new Rect(0, 0, t.width, t.height), 0, 0); c.Apply(false);
            RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
            var s = KitSrc.From(c); if (Application.isPlaying) Object.Destroy(c); else Object.DestroyImmediate(c);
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
            Rect(x + 1, y + 1, rw - 2, rh - 2, F(0x30, 0x27, 0x1d));
            Rect(x + 1, y + 1, rw - 2, 1, F(0x52, 0x45, 0x34)); Rect(x + 1, y + rh - 2, rw - 2, 1, F(0x1f, 0x1a, 0x14));
        }

        /// <summary>K5b 1×1 dot (Kenney #009) 枠を描く。 fillOpaque=true なら内側を body で不透明塗りし、
        /// 16×16 未満の極小部品は 4×4 角スタッドが干渉しないよう 1px 枠へ安全フォールバックする。</summary>
        public void DrawK5bFrame(int x, int y, int rw, int rh, Color32? body, Color32 tint, bool shadow = true)
        {
            if (rw <= 2 || rh <= 2) return;
            var mask = Game2DKit.K5bMask1x;
            if (mask == null || rw < 16 || rh < 16)
            {
                if (body.HasValue) Rect(x + 1, y + 1, rw - 2, rh - 2, body.Value);
                Rect(x, y, rw, 1, Game2DKit.PlateEdge); Rect(x, y + rh - 1, rw, 1, Game2DKit.PlateEdge);
                Rect(x, y, 1, rh, Game2DKit.PlateEdge); Rect(x + rw - 1, y, 1, rh, Game2DKit.PlateEdge);
                if (rw >= 4 && rh >= 4)
                {
                    Rect(x + 1, y + 1, rw - 2, 1, tint); Rect(x + 1, y + rh - 2, rw - 2, 1, tint);
                    Rect(x + 1, y + 1, 1, rh - 2, tint); Rect(x + rw - 2, y + 1, 1, rh - 2, tint);
                }
                return;
            }
            if (body.HasValue) Rect(x + 1, y + 1, rw - 2, rh - 2, body.Value);
            if (shadow)
            {
                for (int j = 0; j < rh; j++)
                    for (int i = 0; i < rw; i++)
                    {
                        if (!Game2DKit.SampleK5b(mask, 24, 5, rw, rh, i, j)) continue;
                        Set(x + i + 1, y + j, Game2DKit.PlateEdge);
                        Set(x + i, y + j + 1, Game2DKit.PlateEdge);
                        Set(x + i + 1, y + j + 1, Game2DKit.PlateEdge);
                        Set(x + i - 1, y + j, Game2DKit.PlateEdge);
                        Set(x + i, y + j - 1, Game2DKit.PlateEdge);
                    }
            }
            for (int j = 0; j < rh; j++)
                for (int i = 0; i < rw; i++)
                    if (Game2DKit.SampleK5b(mask, 24, 5, rw, rh, i, j))
                        Set(x + i, y + j, tint);
        }

        /// <summary>16px 未満の極小ボタン (13×13 等) 向けのアンティーク真鍮ミニキャップを描く (PlateEdge 外枠 + 真鍮ベベル + 4 隅 2×2 小スタッド + ホバー明転)。</summary>
        public void DrawK5bMiniCap(RectInt r, bool hot, bool disabled = false)
        {
            int x = r.x, y = r.y, rw = r.width, rh = r.height;
            if (rw <= 2 || rh <= 2) return;
            bool activeHot = hot && !disabled;
            var body = disabled ? Game2DKit.OffBody : activeHot ? Game2DKit.GoBody : Game2DKit.Off;
            if (rw < 6 || rh < 6) { Box(x, y, rw, rh, body, Game2DKit.PlateEdge); return; }
            var topBevel = disabled ? Game2DKit.K5bGoldDim : activeHot ? Game2DKit.K5bAmberHi : Game2DKit.K5bGoldMid;
            var botBevel = disabled ? Game2DKit.PlateLo : activeHot ? Game2DKit.K5bGoldHi : Game2DKit.K5bGoldDim;
            var stud = disabled ? Game2DKit.K5bGoldDim : activeHot ? Game2DKit.K5bAmberHi : Game2DKit.K5bGoldHi;

            // 外枠 1px (PlateEdge) + 内側本体塗り
            Box(x, y, rw, rh, body, Game2DKit.PlateEdge);
            // 内側真鍮ベベル (上・左を明、下・右を暗)
            Rect(x + 1, y + 1, rw - 2, 1, topBevel);
            Rect(x + 1, y + 1, 1, rh - 2, topBevel);
            Rect(x + 1, y + rh - 2, rw - 2, 1, botBevel);
            Rect(x + rw - 2, y + 1, 1, rh - 2, botBevel);
            // 4 隅 2×2 真鍮小スタッド (PlateEdge 枠の内側 [1..2] / [rw-3..rw-2])
            Rect(x + 1, y + 1, 2, 2, stud);
            Rect(x + rw - 3, y + 1, 2, 2, stud);
            Rect(x + 1, y + rh - 3, 2, 2, stud);
            Rect(x + rw - 3, y + rh - 3, 2, 2, stud);
        }

        /// <summary>戦闘・店・休憩・航行・設定で統一した K5b 1×1 dot 枠の板 (旧斜め落とし PlateB の置き換え)。</summary>
        public void PlateB(int x, int y, int rw, int rh, Color32 body, Color32 hi, Color32 lo, int cut = 2)
        {
            DrawK5bFrame(x, y, rw, rh, body, Game2DKit.K5bTintFromHi(hi), shadow: true);
        }
        /// <summary>板の決まった色: go = 主役 (暗い金の面 + 明るい金の K5b 枠)・hover = 琥珀の K5b 枠・off = 押せない (沈んだ面 + 暗い真鍮枠)。</summary>
        public void PlateB(RectInt r, bool go = false, bool hover = false, bool off = false)
            => PlateB(r.x, r.y, r.width, r.height, off ? Game2DKit.OffBody : go ? Game2DKit.GoBody : Game2DKit.Off,
                      off ? Game2DKit.OffHi : hover ? Game2DKit.Amber : go ? Game2DKit.Gold : Game2DKit.Dim, Game2DKit.PlateLo);

        /// <summary>窓の盤: K5b 1×1 dot アンティーク真鍮枠 + 暗い面 (Well)。</summary>
        public void Board(int x, int y, int rw, int rh)
        {
            DrawK5bFrame(x, y, rw, rh, Game2DKit.Well, Game2DKit.K5bGoldMid, shadow: true);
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
            {
                int py = y + j; if (py < 0 || py >= h) continue;
                int row = (h - 1 - py) * w;
                int srow = (j * s.h / th) * s.w;
                for (int i = 0; i < tw; i++)
                {
                    int px2 = x + i; if (px2 < 0 || px2 >= w) continue;
                    var c = s.px[srow + (i * s.w / tw)];
                    if (c.a < 8) continue;
                    if (c.a >= 250) px[row + px2] = new Color32(c.r, c.g, c.b, 255);
                    else
                    {
                        var d = px[row + px2];
                        int a = c.a, ia = 255 - a;
                        px[row + px2] = new Color32(
                            (byte)((d.r * ia + c.r * a) / 255),
                            (byte)((d.g * ia + c.g * a) / 255),
                            (byte)((d.b * ia + c.b * a) / 255),
                            (byte)Mathf.Max(d.a, a));
                    }
                }
            }
        }

        private void Put(int x, int y, Color32 c) { if (c.a >= 128) Set(x, y, new Color32(c.r, c.g, c.b, 255)); }

        /// <summary>枠の絵を 9 分割して、 w×h いっぱいに敷く (角はそのまま・辺はタイル・中は center)。</summary>
        public void NineSlice(KitSrc s, int b, Color32 center, int ox = 0, int oy = 0, int fw = -1, int fh = -1)
        {
            if (fw < 0) fw = w; if (fh < 0) fh = h;
            if (s == null) { DrawK5bFrame(ox, oy, fw, fh, center, Game2DKit.K5bGoldMid, shadow: true); return; }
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
        /// アイコン: Tier 2 共通カラーアイコン (Icons/ui_&lt;name&gt;) があれば優先してそのまま打ち、無ければ 1 色 (Icons/mono) か長方形＋頭文字へフォールバックする。
        /// </summary>
        public void AnyIcon(string name, int x, int y, int size, Color32 col)
        {
            var ui = Game2DKit.UiIcon(name);
            if (ui != null && ui.px != null && ui.w > 0 && ui.h > 0)
            {
                if (ui.w <= size && ui.h <= size)
                    Sprite(ui, x + (size - ui.w) / 2, y + (size - ui.h) / 2, ui.w, ui.h);
                else
                    Sprite(ui, x, y, size, size);
                return;
            }
            var m = Game2DKit.MonoIcon(name);
            if (m != null && m.w <= size && m.h <= size)
            {
                int ox = x + (size - m.w) / 2, oy = y + (size - m.h) / 2;
                for (int j = 0; j < m.h; j++) for (int i = 0; i < m.w; i++) if (m.px[j * m.w + i].a >= 128) Set(ox + i, oy + j, col);
                return;
            }
            Box(x, y, size, size, Game2DKit.Off, col);
            if (!string.IsNullOrEmpty(name)) { string t = name.Substring(0, Mathf.Min(name.Length, size >= 16 ? 3 : 2)); Text(t, x + (size - Game2DKit.TextWidth(t)) / 2, y + (size - 5) / 2, col); }
        }

        /// <summary>K5b 親窓の内部に馴染むアンティーク真鍮凹みサブペイン (詳細枠・台詞帯・2 列比較・手引き枠など・素の 1px Box 置き換え)。</summary>
        public void SubPane(int x, int y, int rw, int rh, Color32 fill, Color32? rimOverride = null)
        {
            if (rw <= 2 || rh <= 2) return;
            var rim = rimOverride ?? Game2DKit.K5bGoldDim;
            var rimDark = new Color32((byte)(rim.r * 62 / 100), (byte)(rim.g * 62 / 100), (byte)(rim.b * 62 / 100), 255);
            var corner = new Color32((byte)Mathf.Min(255, rim.r * 130 / 100), (byte)Mathf.Min(255, rim.g * 126 / 100), (byte)Mathf.Min(255, rim.b * 116 / 100), 255);
            Box(x, y, rw, rh, fill, Game2DKit.PlateEdge);
            if (rw < 6 || rh < 6) return;
            Rect(x + 1, y + 1, rw - 2, 1, rim);
            Rect(x + 1, y + 1, 1, rh - 2, rim);
            Rect(x + 1, y + rh - 2, rw - 2, 1, rimDark);
            Rect(x + rw - 2, y + 1, 1, rh - 2, rimDark);
            // 四隅の控えめな 2×2 真鍮角飾り
            Set(x + 1, y + 1, corner); Set(x + 2, y + 1, corner); Set(x + 1, y + 2, corner);
            Set(x + rw - 2, y + 1, corner); Set(x + rw - 3, y + 1, corner); Set(x + rw - 2, y + 2, corner);
            Set(x + 1, y + rh - 2, corner); Set(x + 2, y + rh - 2, corner); Set(x + 1, y + rh - 3, corner);
            Set(x + rw - 2, y + rh - 2, corner); Set(x + rw - 3, y + rh - 2, corner); Set(x + rw - 2, y + rh - 3, corner);
        }

        /// <summary>浮遊ツールチップ・吹き出し用のアンティーク真鍮縁＋1px 落影枠 (ItemTip / ItemTooltip / TermText.Tip 共通)。</summary>
        public void TipBox(int x, int y, int rw, int rh, Color32 fill, Color32 rim)
        {
            if (rw <= 2 || rh <= 2) return;
            // 右下 1px 落影
            Rect(x + 1, y + rh, rw, 1, Game2DKit.PlateEdge);
            Rect(x + rw, y + 1, 1, rh, Game2DKit.PlateEdge);
            SubPane(x, y, rw, rh, fill, rim);
        }

        /// <summary>統一規格の小型 [?] 手引きチップ (11〜12px 角・ホバーで琥珀枠＋金 '?'・Game2DBattleLcd.DrawHelpChip と同一)。</summary>
        public void HelpChip(RectInt r, bool hovered)
        {
            if (r.width < 6 || r.height < 6) return;
            var fill = hovered ? new Color32(54, 46, 30, 255) : new Color32(0x14, 0x10, 0x0c, 255);
            var rim = hovered ? Game2DKit.K5bAmberHi : Game2DKit.Dim;
            var ink = hovered ? Game2DKit.Gold : Game2DKit.Ivory;
            Box(r.x, r.y, r.width, r.height, fill, rim);
            int qx = r.x + (r.width - Game2DJpFont.Width("?")) / 2;
            int qy = r.y + (r.height - Game2DJpFont.Cell + 1) / 2;
            Game2DJpFont.Draw(this, "?", qx, qy, ink);
        }

        /// <summary>アンティーク真鍮縦スクロールバー (幅 3〜4px・凹み軌道 + ベベル摘み)。</summary>
        public void ScrollBar(int x, int y, int rw, int rh, int pos, int visible, int total, bool hot = false)
        {
            if (rw < 2 || rh < 6) return;
            // 凹み軌道
            Rect(x, y, rw, rh, Game2DKit.PlateEdge);
            if (rw >= 3) Rect(x + 1, y + 1, rw - 2, rh - 2, Game2DKit.OffBody);
            if (total <= visible || total <= 0) return;
            int innerH = Mathf.Max(4, rh - 2);
            int th = Mathf.Clamp(innerH * visible / total, 8, innerH);
            int maxPos = Mathf.Max(1, total - visible);
            int ty = y + 1 + (innerH - th) * Mathf.Clamp(pos, 0, maxPos) / maxPos;
            var body = hot ? Game2DKit.K5bAmberHi : Game2DKit.K5bGoldMid;
            var hi = hot ? Game2DKit.Ivory : Game2DKit.K5bGoldHi;
            var lo = hot ? Game2DKit.Gold : Game2DKit.K5bGoldDim;
            Rect(x, ty, rw, th, body);
            Rect(x, ty, rw, 1, hi);
            Rect(x, ty + th - 1, rw, 1, lo);
            if (rw >= 3) Rect(x, ty, 1, th, hi);
        }

        /// <summary>設定・挑戦スライダー用の凹み真鍮トラック (高さ 5px) + 面取り真鍮摘み (5×11px)。</summary>
        public void SliderTrack(int tx, int cy, int trackW, float ratio, bool hot, bool enabled)
        {
            ratio = Mathf.Clamp01(ratio);
            int ty = cy - 2;
            Rect(tx - 1, ty - 1, trackW + 2, 7, Game2DKit.PlateEdge);
            Rect(tx, ty, trackW, 5, Game2DKit.OffBody);
            Rect(tx, ty, trackW, 1, Game2DKit.PlateLo);
            int fill = Mathf.RoundToInt(trackW * ratio);
            if (fill > 0)
            {
                var fBody = enabled ? (hot ? Game2DKit.Amber : Game2DKit.Gold) : Game2DKit.K5bGoldDim;
                var fHi = enabled ? Game2DKit.K5bAmberHi : Game2DKit.K5bGoldMid;
                var fLo = enabled ? Game2DKit.Khaki : Game2DKit.PlateLo;
                Rect(tx, ty, fill, 5, fBody);
                Rect(tx, ty, fill, 1, fHi);
                Rect(tx, ty + 4, fill, 1, fLo);
            }
            // 面取り真鍮キャップ摘み (5×11px)
            int kx = tx + Mathf.Clamp(fill - 2, 0, Mathf.Max(0, trackW - 5));
            int ky = cy - 5;
            Rect(kx - 1, ky - 1, 7, 13, Game2DKit.PlateEdge);
            var kBody = !enabled ? Game2DKit.OffBody : hot ? Game2DKit.GoBody : Game2DKit.Off;
            var kHi = !enabled ? Game2DKit.K5bGoldDim : hot ? Game2DKit.K5bAmberHi : Game2DKit.K5bGoldHi;
            var kLo = !enabled ? Game2DKit.PlateLo : hot ? Game2DKit.Gold : Game2DKit.K5bGoldDim;
            Rect(kx, ky, 5, 11, kBody);
            Rect(kx, ky, 5, 1, kHi); Rect(kx, ky, 1, 11, kHi);
            Rect(kx, ky + 10, 5, 1, kLo); Rect(kx + 4, ky, 1, 11, kLo);
            Rect(kx + 2, ky + 2, 1, 7, kHi);
        }

        /// <summary>店・山札一覧用の木製＋真鍮装飾棚板 (4px 高・旧 3 本縞棚の置き換え)。</summary>
        public void ShelfBar(int x, int y, int rw)
        {
            if (rw < 6) return;
            Rect(x, y, rw, 1, Game2DKit.K5bGoldMid);
            Rect(x, y + 1, rw, 1, Game2DKit.Khaki);
            Rect(x, y + 2, rw, 1, Game2DKit.PlateLo);
            Rect(x, y + 3, rw, 1, Game2DKit.PlateEdge);
            // 左右端の真鍮留め具
            Rect(x, y, 2, 3, Game2DKit.K5bGoldHi); Set(x + 1, y + 2, Game2DKit.K5bGoldDim);
            Rect(x + rw - 2, y, 2, 3, Game2DKit.K5bGoldHi); Set(x + rw - 1, y + 2, Game2DKit.K5bGoldDim);
        }

        /// <summary>アンティーク真鍮チェックボックス (11×11・ui_check_on / ui_check_off)。</summary>
        public void CheckboxIcon(int x, int y, bool isChecked, bool focused = false)
        {
            var ic = Game2DKit.UiIcon(isChecked ? "check_on" : "check_off");
            if (ic != null)
            {
                Sprite(ic, x, y, ic.w, ic.h);
                if (focused && ic.w >= 4 && ic.h >= 4)
                {
                    Rect(x + 1, y + 1, ic.w - 2, 1, Game2DKit.K5bAmberHi);
                    Rect(x + 1, y + ic.h - 2, ic.w - 2, 1, Game2DKit.K5bAmberHi);
                    Rect(x + 1, y + 1, 1, ic.h - 2, Game2DKit.K5bAmberHi);
                    Rect(x + ic.w - 2, y + 1, 1, ic.h - 2, Game2DKit.K5bAmberHi);
                }
                return;
            }
            Box(x, y, 11, 11, Game2DKit.OffBody, focused ? Game2DKit.Amber : Game2DKit.Dim);
            if (isChecked) Rect(x + 3, y + 3, 5, 5, Game2DKit.Gold);
        }

        /// <summary>7×7 相当の 2 色金貨アイコン (ui_coin 9×9・影余白 1px を吸収して (x, y) へ配置)。</summary>
        public void CoinIcon(int x, int y)
        {
            var ic = Game2DKit.UiIcon("coin");
            if (ic != null) { Sprite(ic, x - 1, y - 1, ic.w, ic.h); return; }
            Rect(x + 1, y + 1, 5, 5, Game2DKit.Gold);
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

        /// <summary>錠前アイコンを描く (案4 カラー ui_lock 優先・未配置時は 7x8 フォールバック)。</summary>
        public void LockIcon(int x, int y, Color32 col)
        {
            var ic = Game2DKit.UiIcon("lock");
            if (ic != null) { Sprite(ic, x - 1, y - 1, ic.w, ic.h); return; }
            Glyph(LockGlyphRows, x, y, col, 1);
        }

        /// <summary>小さい絵 (文字列の行) を col で塗る。</summary>
        public void Glyph(string[] rows, int x, int y, Color32 col, int scale = 1)
        {
            for (int j = 0; j < rows.Length; j++) for (int i = 0; i < rows[j].Length; i++) if (rows[j][i] == '1') Rect(x + i * scale, y + j * scale, scale, scale, col);
        }

        public Texture2D Apply(Texture2D t) { t.SetPixels32(px); t.Apply(false); return t; }
    }
}
