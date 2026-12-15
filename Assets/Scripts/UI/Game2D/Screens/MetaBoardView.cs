using System.Collections.Generic;
using MetaProgression;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 整備盤の画面の部品の絵 (2026-11-23・PixelLab・部品表 Captures/ui/meta_board/parts.md)。 Resources/Game2D/MetaBoard/&lt;名前&gt;.png.bytes を読む
    /// (シーンに絵を挿さない・Game2DIcons と同じ読み方)。 マスの絵は透明な余白を切り落として持つ (置く時にマスの真ん中へ寄せる)。
    /// </summary>
    internal static class MetaBoardArt
    {
        private static readonly Dictionary<string, KitSrc> _cache = new Dictionary<string, KitSrc>();
        private static readonly Dictionary<string, Vector2Int> _iconCenters = new Dictionary<string, Vector2Int>();

        /// <summary>部品の絵 (無ければ null・呼ぶ側は長方形で代える)。 trim = 透明な余白を切り落とす。</summary>
        public static KitSrc Get(string name, bool trim = true)
        {
            string key = name + (trim ? "#t" : "");
            if (_cache.TryGetValue(key, out var s)) return s;
            var ta = Resources.Load<TextAsset>("Game2D/MetaBoard/" + name + ".png");
            if (ta != null)
            {
                var t = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
                if (t.LoadImage(ta.bytes)) s = KitSrc.From(t);
                if (Application.isPlaying) Object.Destroy(t); else Object.DestroyImmediate(t);
                if (s != null && trim) s = Trim(s);
            }
            _cache[key] = s;
            return s;
        }

        private static KitSrc Trim(KitSrc s)
        {
            int x0 = s.w, y0 = s.h, x1 = -1, y1 = -1;
            for (int y = 0; y < s.h; y++) for (int x = 0; x < s.w; x++) if (s.px[y * s.w + x].a >= 128) { x0 = Mathf.Min(x0, x); y0 = Mathf.Min(y0, y); x1 = Mathf.Max(x1, x); y1 = Mathf.Max(y1, y); }
            if (x1 < 0) return s;
            var r = new KitSrc { w = x1 - x0 + 1, h = y1 - y0 + 1 };
            r.px = new Color32[r.w * r.h];
            for (int y = 0; y < r.h; y++) System.Array.Copy(s.px, (y0 + y) * s.w + x0, r.px, y * r.w, r.w);
            return r;
        }

        private static string ChipAssetName(string shape) => shape switch
        {
            "1" => "chip_1", "I2" => "chip_i2", "I3" => "chip_i3", "L3" => "chip_l",
            "T" => "chip_t", "O" => "chip_o", "S" => "chip_s", "Z" => "chip_z",
            _ => "chip_1",
        };

        /// <summary>90 度時計回り回転 (1 回)。</summary>
        private static KitSrc RotateCw90(KitSrc s)
        {
            var r = new KitSrc { w = s.h, h = s.w, px = new Color32[s.w * s.h] };
            for (int y = 0; y < s.h; y++)
                for (int x = 0; x < s.w; x++)
                    r.px[x * r.w + (s.h - 1 - y)] = s.px[y * s.w + x];
            return r;
        }

        /// <summary>チップ専用ドット絵 (Resources/Game2D/MetaBoard/chip_*.png.bytes) をトリム＆時計回り rot 回転して返す。
        /// chip_l のみ原画が MetaBoard.ShapeCells("L3") に対し +90° (rot=1) 向きのため、基準を -90° (+3) 補正する。</summary>
        public static KitSrc ChipSprite(string shape, int rot)
        {
            int r = ((rot % 4) + 4) % 4;
            string key = "chip#" + shape + "#" + r;
            if (_cache.TryGetValue(key, out var cached)) return cached;
            var baseSrc = Get(ChipAssetName(shape), trim: true);
            if (baseSrc == null) { _cache[key] = null; return null; }
            int cwSteps = shape == "L3" ? (r + 3) & 3 : r;
            var cur = baseSrc;
            for (int i = 0; i < cwSteps; i++) cur = RotateCw90(cur);
            _cache[key] = cur;
            return cur;
        }

        /// <summary>形状ごとの物理回転中心 (ChipSprite(shape, rot) のローカル座標)。
        /// T字 = 3マスと1マスの接合部、L字 = 内側の角、I2/S/Z = 中央ブリッジ、1/I3/O = 中心。</summary>
        public static Vector2 ChipPivotLocal(string shape, int rot)
        {
            var baseSp = ChipSprite(shape, 0);
            float w = baseSp != null ? baseSp.w : 26f;
            float h = baseSp != null ? baseSp.h : 26f;
            Vector2 p = shape switch
            {
                "1"  => new Vector2(12.5f, 12.5f),
                "I2" => new Vector2(28.5f, 12.5f),
                "I3" => new Vector2(44.5f, 12.5f),
                "L3" => new Vector2(24.5f, 32.5f),
                "T"  => new Vector2(44.5f, 24.5f),
                "O"  => new Vector2(28.5f, 28.5f),
                "S"  => new Vector2(44.5f, 28.5f),
                "Z"  => new Vector2(44.5f, 28.5f),
                _    => new Vector2((w - 1f) * 0.5f, (h - 1f) * 0.5f),
            };
            int steps = ((rot % 4) + 4) % 4;
            for (int i = 0; i < steps; i++)
            {
                float nx = (h - 1f) - p.y;
                float ny = p.x;
                p = new Vector2(nx, ny);
                float tmp = w; w = h; h = tmp;
            }
            return p;
        }

        public static bool IsLcdCavity(Color32 c) => c.a >= 128 && c.r == 0 && c.g == 0 && c.b == 0;
        public static bool IsAccentKey(Color32 c) => c.a >= 128 && c.g >= 200 && c.r <= 40 && c.b <= 40;

        /// <summary>チップ内の黒液晶領域に 16×16 アイコンが 1px もはみ出さず収まる最適中心 (ChipSprite ローカル座標)。</summary>
        public static Vector2Int ChipIconCenter(string shape, int rot)
        {
            int r = ((rot % 4) + 4) % 4;
            string key = shape + "#" + r;
            if (_iconCenters.TryGetValue(key, out var hit)) return hit;
            var s = ChipSprite(shape, r);
            if (s == null) return new Vector2Int(13, 13);
            long sx = 0, sy = 0, cnt = 0;
            for (int y = 0; y < s.h; y++)
                for (int x = 0; x < s.w; x++)
                    if (IsLcdCavity(s.px[y * s.w + x])) { sx += x; sy += y; cnt++; }
            float avgX = cnt > 0 ? sx / (float)cnt : s.w * 0.5f;
            float avgY = cnt > 0 ? sy / (float)cnt : s.h * 0.5f;

            int bestIn = -1, bestPad = -1;
            float bestDist = float.MaxValue;
            var best = new Vector2Int(s.w / 2, s.h / 2);
            for (int cy = 8; cy <= s.h - 8; cy++)
            {
                for (int cx = 8; cx <= s.w - 8; cx++)
                {
                    int inside = 0;
                    for (int dy = -8; dy < 8; dy++)
                        for (int dx = -8; dx < 8; dx++)
                            if (IsLcdCavity(s.px[(cy + dy) * s.w + (cx + dx)])) inside++;
                    if (inside < bestIn) continue;
                    int pad = 0;
                    for (int dy = -9; dy <= 8; dy++)
                        for (int dx = -9; dx <= 8; dx++)
                        {
                            int lx = cx + dx, ly = cy + dy;
                            if (lx >= 0 && ly >= 0 && lx < s.w && ly < s.h && IsLcdCavity(s.px[ly * s.w + lx])) pad++;
                        }
                    float dist = (cx - avgX) * (cx - avgX) + (cy - avgY) * (cy - avgY);
                    if (inside > bestIn || (inside == bestIn && (pad > bestPad + 6 || (Mathf.Abs(pad - bestPad) <= 6 && dist < bestDist))))
                    {
                        bestIn = inside; bestPad = pad; bestDist = dist; best = new Vector2Int(cx, cy);
                    }
                }
            }
            _iconCenters[key] = best;
            return best;
        }

        /// <summary>2×2 の面の縁 (明るいドット) を軸の色に染めた写し。 明るさは元のドットのまま (色だけ替える)。</summary>
        public static KitSrc Tinted(string name, Color32 c)
        {
            string key = name + "#" + c.r + "," + c.g + "," + c.b;
            if (_cache.TryGetValue(key, out var s)) return s;
            var b = Get(name);
            if (b == null) return null;
            int maxL = 1; foreach (var p in b.px) if (p.a >= 128) maxL = Mathf.Max(maxL, p.r + p.g + p.b);
            s = new KitSrc { w = b.w, h = b.h, px = new Color32[b.px.Length] };
            for (int i = 0; i < b.px.Length; i++)
            {
                var p = b.px[i]; int l = p.r + p.g + p.b;
                int x = i % b.w, y = i / b.w, edge = Mathf.Min(Mathf.Min(x, y), Mathf.Min(b.w - 1 - x, b.h - 1 - y));
                if (p.a < 128 || edge > 3 || l * 100 < maxL * 55) { s.px[i] = p; continue; }      // 外側 4 dot の明るいドット (縁) だけ染める
                float k = l / (float)maxL;
                s.px[i] = new Color32((byte)(c.r * k), (byte)(c.g * k), (byte)(c.b * k), 255);
            }
            _cache[key] = s;
            return s;
        }

        /// <summary>明るさを保ったまま、 色だけ <paramref name="c"/> へ寄せた写し (緑の面を灰とはっきり分ける・2026-11-23)。</summary>
        public static KitSrc Recolor(string name, Color32 c)
        {
            string key = name + "#re" + c.r + "," + c.g + "," + c.b;
            if (_cache.TryGetValue(key, out var s)) return s;
            var b = Get(name);
            if (b == null) return null;
            int maxL = 1; foreach (var q in b.px) if (q.a >= 128) maxL = Mathf.Max(maxL, q.r + q.g + q.b);
            s = new KitSrc { w = b.w, h = b.h, px = new Color32[b.px.Length] };
            for (int i = 0; i < b.px.Length; i++)
            {
                var q = b.px[i]; if (q.a < 128) { s.px[i] = q; continue; }
                float k = Mathf.Clamp01((q.r + q.g + q.b) / (float)maxL * 1.15f);
                s.px[i] = new Color32((byte)(c.r * k), (byte)(c.g * k), (byte)(c.b * k), 255);
            }
            _cache[key] = s;
            return s;
        }

        /// <summary>絵の平均の色 (棚の形の小さな絵に使う)。</summary>
        public static Color32 Mean(KitSrc s, Color32 fallback)
        {
            if (s == null) return fallback;
            long r = 0, g = 0, b = 0, n = 0;
            foreach (var p in s.px) if (p.a >= 128) { r += p.r; g += p.g; b += p.b; n++; }
            return n == 0 ? fallback : new Color32((byte)(r / n), (byte)(g / n), (byte)(b / n), 255);
        }
    }

    /// <summary>
    /// 整備盤の画面の中身 (2026-11-23・docs/GAME.md §15-1)。 窓 (<see cref="Game2DModal"/>) の中を自分で描く部品 (<see cref="IModalCanvas"/>)。
    /// <para>左: 3×3 の盤 (置いたパネル・閉じたマスは錠と値段) と盤全体の効果の合計。 右上: 形で絞るタブと棚。 右下: 選んだパネルの名前・形・効果と [回す] [置く] [外す] [買う]。</para>
    /// <para>操作: 棚で選ぶ → 盤の上に影 (置ける = 白・置けない = 赤) がポインタ / 矢印で動く → R / 右クリックで 90 度回す → クリック / Enter で置く。
    /// 置いたパネルをクリックで外す。 閉じたマスをクリック → 「開けますか？」の確かめ (Enter / はい)。 Esc で閉じる (確かめの間は確かめを閉じる)。</para>
    /// <para>ゲームの処理は <see cref="MetaProgressManager"/> と <see cref="MetaBoard"/> の口だけ (置ける判定・回転・購入・開放)。</para>
    /// </summary>
    public sealed class MetaBoardView : IModalCanvas
    {
        // ── 寸法 (480×270 bare 全画面コンソール W2・chip_panel 130×130 の実測ソケット座標: offset=20, 26×26, gap=6) ──
        public const int W = Game2DLayout.Width, H = Game2DLayout.Height;
        private const int PlateX = 21, PlateY = 43, PlateS = 130, CellX = PlateX + 20, CellY = PlateY + 20, Pitch = 32, CellS = 26, Gap = Pitch - CellS;
        private const int BoardClipX0 = 6, BoardClipX1 = 164, BoardClipY0 = 32, BoardClipY1 = 264;
        private const int SumX = 22, SumY = 214, SumW = 128, SumBottom = 256;
        private const int RightColX = 167;
        private const int TopBtnY = 8, TopBtnH = 17;
        private const int TabX0 = 171, TabY = 35, TabH = 15;
        private const int ShelfX = 180, ShelfW = 274, ShelfY = 61, RowPitch = 18, RowH = 17, ShelfRows = 5;
        private const int ScrollX = 458, ScrollY = 68, ScrollW = 4, ScrollH = 76;
        private const int DetX = 173, DetY = 165, DetW = 294, DetH = 50, DetWrapW = 280;
        /// <summary>詳細説明の折り返し幅 (dot)。</summary>
        public const int DetailWrapWidth = DetWrapW;
        private const int BtnX0 = 170, BtnY = 223, BtnH = 20, BtnGap = 4;
        private static readonly int[] BtnWidths = { 71, 71, 71, 76 };
        private const int HintX = 174, HintY = 250, HintMaxW = 294;
        private static readonly string ControlHint = KeyGlyph.R + "/右クリック:回転  クリック:配置・外す  閉鎖マス:開放";

        // ── W2 鋳鉄・古真鍮・スレートパレット (06_workbench_w2_03base_redblue 準拠) ──
        private static readonly Color32
            Ir0 = new Color32(12, 13, 13, 255),
            Ir2 = new Color32(26, 27, 26, 255),
            Ir3 = new Color32(38, 38, 36, 255),
            Ir4 = new Color32(49, 49, 47, 255),
            Ir5 = new Color32(61, 61, 59, 255),
            Ir6 = new Color32(75, 76, 71, 255),
            Ir7 = new Color32(96, 98, 90, 255),
            Iw4 = new Color32(60, 54, 42, 255),
            Iw5 = new Color32(78, 69, 52, 255),
            Iw6 = new Color32(98, 86, 62, 255),
            Iw7 = new Color32(128, 110, 76, 255),
            Br0 = new Color32(44, 34, 18, 255),
            Br1 = new Color32(74, 58, 32, 255),
            Br2 = new Color32(108, 86, 46, 255),
            Br3 = new Color32(158, 130, 72, 255),
            Br4 = new Color32(212, 178, 102, 255),
            Br5 = new Color32(246, 212, 126, 255),
            Sl0 = new Color32(11, 12, 13, 255),
            Sl1 = new Color32(16, 18, 19, 255),
            Sl2 = new Color32(21, 23, 24, 255),
            Sl3 = new Color32(27, 29, 30, 255),
            TxtDim = new Color32(158, 160, 154, 255),
            TxtFaint = new Color32(102, 104, 100, 255),
            TxtBtnOff = new Color32(126, 130, 124, 255),
            TxtHint = new Color32(196, 200, 192, 255);

        private static readonly byte[] Bayer4 = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };

        private static Color32[] _bgFlipped;
        private static bool _bgLoaded;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetBgStatics() { _bgFlipped = null; _bgLoaded = false; }

        /// <summary>W2 背景素材 (Resources/Game2D/MetaBoard/workbench_bg.png.bytes) が 480×270 で読み込めるか。</summary>
        public static bool HasWorkbenchBackground()
        {
            var src = MetaBoardArt.Get("workbench_bg", false);
            return src != null && src.w == W && src.h == H && src.px != null;
        }

        private static void EnsureBg()
        {
            if (_bgLoaded) return;
            var src = MetaBoardArt.Get("workbench_bg", false);
            if (src != null && src.w == W && src.h == H && src.px != null)
            {
                _bgFlipped = new Color32[W * H];
                for (int y = 0; y < H; y++)
                    System.Array.Copy(src.px, y * W, _bgFlipped, (H - 1 - y) * W, W);
                _bgLoaded = true;
            }
        }

        private static readonly string[] TabNames = { "全部", "1", "2", "3", "T", "2×2", "S・Z" };

        private int _tab, _top, _sel = -1, _hoverRow = -1, _hoverBtn = -1, _hoverTab = -1;
        private bool _hoverHelp;
        private static readonly RectInt HelpBtnR = new RectInt(136, TopBtnY + 2, 12, 12);
        /// <summary>手引きスポットライト用: 左 3×3 整備盤プレートの矩形。</summary>
        public static RectInt GridFocusRect => new RectInt(PlateX, PlateY, PlateS, PlateS);
        private int _rot, _ar = 1, _ac = 1;          // 影の回転と、 影の左上 (盤の行・列)
        private bool _ghostOn;                        // 影を盤の上に出している (ポインタが盤の上か、 キーで動かした)
        private int _confirmCell = -1, _confirmHover = -1;
        private readonly List<BoardPanelDef> _list = new List<BoardPanelDef>();
        private readonly RectInt[] _btnR = new RectInt[6];
        private readonly RectInt[] _confirmR = new RectInt[2];

        /// <summary>Esc で呼ぶ (窓を閉じる)。</summary>
        public System.Action onClose;
        /// <summary>「挑戦」を押した時 (挑戦の窓へ)。</summary>
        public System.Action onChallenge;

        /// <summary>[確かめ用] EditMode テストで MetaProgressManager を生成せず状態だけ差し替える口。</summary>
        public MetaProgressState StateOverride;

        /// <summary>キー・マウスの押下 (既定は Input)。 確かめで差し替える (PlayMode で実際の入力の代わりに押す)。</summary>
        internal static System.Func<KeyCode, bool> KeyDown = Input.GetKeyDown;
        internal static System.Func<int, bool> MouseDown = Input.GetMouseButtonDown;
        internal static System.Func<float> Wheel = () => Input.mouseScrollDelta.y;

        private static MetaProgressManager Mgr => MetaProgressManager.Instance;
        private MetaProgressState St => StateOverride ?? Mgr?.State;

        public MetaBoardView() { Rebuild(); }

        private static int TabOf(BoardPanelDef d) => d.shape switch { "1" => 1, "I2" => 2, "I3" or "L3" => 3, "T" => 4, "O" => 5, "S" or "Z" => 6, _ => 0 };

        private void Rebuild()
        {
            string keep = Selected?.id;
            _list.Clear();
            foreach (var d in MetaBoard.All) if (_tab == 0 || TabOf(d) == _tab) _list.Add(d);
            _sel = keep != null ? _list.FindIndex(d => d.id == keep) : -1;
            _top = Mathf.Clamp(_top, 0, Mathf.Max(0, _list.Count - ShelfRows));
        }

        private BoardPanelDef Selected => _sel >= 0 && _sel < _list.Count ? _list[_sel] : null;
        private bool Unknown(BoardPanelDef d) => d.FromAchievement && !(St?.OwnsPanel(d.id) ?? false);

        // ── 盤の判定 (MetaBoard の口) ──

        private BoardPlacement Ghost => Selected != null ? new BoardPlacement(Selected.id, _rot, _ar, _ac) : null;

        /// <summary>影の置き方が盤に収まるように左上を寄せる (はみ出す分だけ戻す)。</summary>
        private void ClampAnchor()
        {
            if (Selected == null) return;
            var cells = MetaBoard.Rotated(Selected.shape, _rot);
            int hr = 0, hc = 0; foreach (var c in cells) { hr = Mathf.Max(hr, c.r); hc = Mathf.Max(hc, c.c); }
            _ar = Mathf.Clamp(_ar, 0, MetaBoard.Size - 1 - hr); _ac = Mathf.Clamp(_ac, 0, MetaBoard.Size - 1 - hc);
        }

        /// <summary>影がその場所に置けるか (持っている・開いたマスだけ・ほかのパネルと重ならない)。 PlacePanel と同じ条件。</summary>
        private bool GhostFits()
        {
            var st = St; var g = Ghost;
            if (st == null || g == null || !st.OwnsPanel(g.id)) return false;
            int m = MetaBoard.MaskOf(MetaBoard.CellsOf(g));
            if (m == 0 || (m & ~st.boardOpenMask) != 0) return false;
            foreach (var q in st.ValidPlacements) if (q.id != g.id && (MetaBoard.MaskOf(MetaBoard.CellsOf(q)) & m) != 0) return false;
            return true;
        }

        private string PanelAt(int cell)
        {
            var st = St; if (st == null) return null;
            foreach (var q in st.ValidPlacements) if (System.Array.IndexOf(MetaBoard.CellsOf(q), cell) >= 0) return q.id;
            return null;
        }

        private static RectInt CellRect(int cell) => new RectInt(CellX + (cell % 3) * Pitch, CellY + (cell / 3) * Pitch, CellS, CellS);

        // ── 描く ──

        private static KitSrc FaceOf(BoardPanelDef d)
        {
            switch (d.shape)
            {
                case "1": return MetaBoardArt.Get("face_gray");
                case "I2": return MetaBoardArt.Get("face_blue");
                case "I3": case "L3": return MetaBoardArt.Recolor("face_green", new Color32(0x7c, 0xb0, 0x6a, 255));
                case "T": return MetaBoardArt.Get("face_amber");
                case "S": case "Z": return MetaBoardArt.Get("face_purple");
                case "O": return MetaBoardArt.Tinted("face_spark", SparkColor(d.Module));
                default: return MetaBoardArt.Get("face_gray");
            }
        }

        /// <summary>チップ縁のキー色と内蔵液晶アイコンの統一カラー (形状別・2×2 オーバーロードは深紅統一・S/Z は紫維持)。</summary>
        private static Color32 AccentOf(BoardPanelDef d)
        {
            if (d == null) return Game2DKit.Ink;
            return d.shape switch
            {
                "1" => new Color32(0xc8, 0xc0, 0xac, 255),
                "I2" => new Color32(0x58, 0xb0, 0xe0, 255),
                "I3" or "L3" => new Color32(0x74, 0xc8, 0x70, 255),
                "T" => new Color32(0xe6, 0xa4, 0x38, 255),
                "O" => SparkColor(d.Module),
                "S" or "Z" => new Color32(0xb8, 0x7c, 0xdc, 255),
                _ => Game2DKit.Ink,
            };
        }

        /// <summary>オーバーロード種火の統一外枠カラー (深紅 #E45448)。</summary>
        private static Color32 SparkColor(MetaModule? m) => m.HasValue ? new Color32(0xe4, 0x54, 0x48, 255) : Game2DKit.Ink;

        /// <summary>内蔵 LCD ガラス＆グリフの発光色 (2×2 種火 O チップは外枠を深紅統一のまま、内窓のみ各軸の正規カラーへ同期)。</summary>
        public static Color32 LcdTintOf(BoardPanelDef d, Color32 fallbackAccent)
        {
            if (d != null && d.shape == "O" && d.Module.HasValue)
            {
                string kw = MetaPanel.SparkKeyword(d.Module.Value);
                if (!string.IsNullOrEmpty(kw))
                    return Game2DGaugeArt.AxisColor(SparkStarterPicker.AxisOf(kw));
            }
            return fallbackAccent;
        }

        /// <summary>回転アニメーション中のチップ描画 (形状別物理ピボット固定・EaseOutBack 回転＋浮き影＋液晶スタティック・完全不透明)。</summary>
        private static void DrawChipRotated(KitPix p, BoardPanelDef d, int targetRot, float pivWx, float pivWy, float relAngleDeg, float liftPx, Color32 accent, bool invalidGhost, int noiseFrame, uint noiseSeed)
        {
            if (d == null) return;
            var src = MetaBoardArt.ChipSprite(d.shape, targetRot);
            if (src == null) return;

            Color32 rimCol = invalidGhost ? Game2DKit.Red : Brighten(accent, 1.18f);
            Color32 lcdTint = invalidGhost ? Game2DKit.Red : LcdTintOf(d, accent);
            Color32 beamCol = Brighten(lcdTint, 1.45f);
            Color32 glassBase = new Color32(
                (byte)Mathf.Min(255, 5 + lcdTint.r * (invalidGhost ? 24 : 6) / 255),
                (byte)Mathf.Min(255, 6 + lcdTint.g * 6 / 255),
                (byte)Mathf.Min(255, 8 + lcdTint.b * 6 / 255), 255);

            var pivL = MetaBoardArt.ChipPivotLocal(d.shape, targetRot);
            float rad = relAngleDeg * Mathf.Deg2Rad;
            float cos = Mathf.Cos(rad), sin = Mathf.Sin(rad);
            float minRx = float.MaxValue, maxRx = float.MinValue, minRy = float.MaxValue, maxRy = float.MinValue;
            for (int ci = 0; ci < 4; ci++)
            {
                float cx0 = (ci == 1 || ci == 3 ? src.w - 1 : 0) - pivL.x;
                float cy0 = (ci >= 2 ? src.h - 1 : 0) - pivL.y;
                float rx = cx0 * cos - cy0 * sin;
                float ry = cx0 * sin + cy0 * cos;
                if (rx < minRx) minRx = rx; if (rx > maxRx) maxRx = rx;
                if (ry < minRy) minRy = ry; if (ry > maxRy) maxRy = ry;
            }
            const int clipX0 = BoardClipX0, clipX1 = BoardClipX1, clipY0 = BoardClipY0, clipY1 = BoardClipY1;
            int minX = Mathf.Max(clipX0, Mathf.FloorToInt(pivWx + minRx - 2f));
            int maxX = Mathf.Min(clipX1, Mathf.CeilToInt(pivWx + maxRx + 2f));
            int minY = Mathf.Max(clipY0, Mathf.FloorToInt(pivWy - liftPx + minRy - 2f));
            int maxY = Mathf.Min(clipY1, Mathf.CeilToInt(pivWy - liftPx + maxRy + 2f));

            // 1. 浮き上がりドロップシャドウ
            int shOffY = Mathf.Max(1, Mathf.RoundToInt(liftPx + 1.5f));
            int shMinY = Mathf.Max(clipY0, Mathf.FloorToInt(pivWy + minRy - 2f) + shOffY);
            int shMaxY = Mathf.Min(clipY1, Mathf.CeilToInt(pivWy + maxRy + 2f) + shOffY);
            for (int py = shMinY; py <= shMaxY; py++)
            {
                float dy = (py - shOffY) - pivWy;
                for (int px = minX; px <= maxX; px++)
                {
                    float dx = (px - 1) - pivWx;
                    int sx = Mathf.RoundToInt(dx * cos + dy * sin + pivL.x);
                    int sy = Mathf.RoundToInt(-dx * sin + dy * cos + pivL.y);
                    if (sx >= 0 && sy >= 0 && sx < src.w && sy < src.h && src.px[sy * src.w + sx].a >= 128)
                        Blend(p, px, py, Game2DKit.Dark, 0.45f);
                }
            }

            // 2. 回転チップ本体 (完全不透明・黒液晶内は方向再同期中の水平ノイズ)
            float drawPy = pivWy - liftPx;
            for (int py = minY; py <= maxY; py++)
            {
                float dy = py - drawPy;
                bool evenRow = (py & 1) == 0;
                uint rowHash = LcdHash(0, py, noiseFrame, noiseSeed);
                bool hotLine = (rowHash & 7u) == 0u;
                for (int px = minX; px <= maxX; px++)
                {
                    float dx = px - pivWx;
                    int sx = Mathf.RoundToInt(dx * cos + dy * sin + pivL.x);
                    int sy = Mathf.RoundToInt(-dx * sin + dy * cos + pivL.y);
                    if (sx < 0 || sy < 0 || sx >= src.w || sy >= src.h) continue;
                    var c = src.px[sy * src.w + sx];
                    if (c.a < 128) continue;

                    Color32 outCol;
                    if (MetaBoardArt.IsAccentKey(c))
                    {
                        outCol = rimCol;
                    }
                    else if (MetaBoardArt.IsLcdCavity(c))
                    {
                        outCol = evenRow
                            ? new Color32((byte)Mathf.Max(0, glassBase.r - 2), (byte)Mathf.Max(0, glassBase.g - 2), (byte)Mathf.Max(0, glassBase.b - 2), 255)
                            : glassBase;
                        uint h = LcdHash(px, py, noiseFrame, noiseSeed);
                        int r8 = (int)(h & 255u);
                        if (hotLine && r8 < 185)
                        {
                            var nc = r8 < 45 ? beamCol : lcdTint;
                            float a = r8 < 45 ? 0.80f : 0.44f;
                            outCol = new Color32((byte)(outCol.r + (nc.r - outCol.r) * a), (byte)(outCol.g + (nc.g - outCol.g) * a), (byte)(outCol.b + (nc.b - outCol.b) * a), 255);
                        }
                        else if (r8 < 102)
                        {
                            float a = (r8 & 1) == 0 ? 0.54f : 0.24f;
                            outCol = new Color32((byte)(outCol.r + (lcdTint.r - outCol.r) * a), (byte)(outCol.g + (lcdTint.g - outCol.g) * a), (byte)(outCol.b + (lcdTint.b - outCol.b) * a), 255);
                        }
                    }
                    else
                    {
                        outCol = invalidGhost
                            ? new Color32((byte)((c.r * 2 + Game2DKit.Red.r) / 3), (byte)(c.g * 2 / 3), (byte)(c.b * 2 / 3), 255)
                            : new Color32(c.r, c.g, c.b, 255);
                    }
                    p.Set(px, py, outCol);
                }
            }
        }

        /// <summary>差し込み先ソケットのガイド枠を盤面上に描く (持ち上げ中のチップの下に見える着地ガイド)。</summary>
        private static void DrawTargetSlots(KitPix p, int[] cells, Color32 col)
        {
            if (cells == null) return;
            foreach (int c in cells)
            {
                var r = CellRect(c);
                for (int i = 0; i < 4; i++)
                {
                    p.Set(r.x + i, r.y, col); p.Set(r.x, r.y + i, col);
                    p.Set(r.xMax - 1 - i, r.y, col); p.Set(r.xMax - 1, r.y + i, col);
                    p.Set(r.x + i, r.yMax - 1, col); p.Set(r.x, r.yMax - 1 - i, col);
                    p.Set(r.xMax - 1 - i, r.yMax - 1, col); p.Set(r.xMax - 1, r.yMax - 1 - i, col);
                }
            }
        }

        /// <summary>配置前ゴーストの四隅に照準ブラケットを描く (透過を使わず配置済みチップと明確に区別する)。</summary>
        private static void DrawGhostBrackets(KitPix p, BoardPlacement pl, string shape, Color32 col)
        {
            var src = MetaBoardArt.ChipSprite(shape, pl.rot);
            if (src == null) return;
            int x0 = CellX + pl.col * Pitch - 1;
            int y0 = CellY + pl.row * Pitch - 1;
            int x1 = x0 + src.w + 1;
            int y1 = y0 + src.h + 1;
            for (int i = 0; i < 4; i++)
            {
                p.Set(x0 + i, y0, col); p.Set(x0, y0 + i, col);
                p.Set(x1 - i, y0, col); p.Set(x1, y0 + i, col);
                p.Set(x0 + i, y1, col); p.Set(x0, y1 - i, col);
                p.Set(x1 - i, y1, col); p.Set(x1, y1 - i, col);
            }
        }

        /// <summary>1:1 ドット絵をそのまま打つ (chip_panel 用)。</summary>
        private static void Blit(KitPix p, KitSrc s, int ox, int oy)
        {
            if (s == null) return;
            for (int y = 0; y < s.h; y++)
                for (int x = 0; x < s.w; x++)
                {
                    var c = s.px[y * s.w + x];
                    if (c.a >= 128) p.Set(ox + x, oy + y, new Color32(c.r, c.g, c.b, 255));
                }
        }

        private static uint LcdHash(int x, int y, int tick, uint seed)
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + tick * 1442695041) ^ (seed * 2246822519u);
            h = (h ^ (h >> 13)) * 1274126177u;
            return h ^ (h >> 16);
        }

        /// <summary>チップ専用ドット絵 + 内蔵液晶ディスプレイ描画 (配置済みソケット座標用・案C 暗室ドットLCDハイブリッド)。</summary>
        private static void DrawChip(KitPix p, BoardPlacement pl, BoardPanelDef d, Color32 accent, float alpha, bool invalidGhost, int noiseTick, uint noiseSeed, int glintTick = 0)
        {
            if (pl == null || d == null) return;
            DrawChipAt(p, d, pl.rot, CellX + pl.col * Pitch, CellY + pl.row * Pitch, accent, alpha, invalidGhost, noiseTick, noiseSeed, liftedShadow: false, glintTick: glintTick);
        }

        private static Color32 MixC(Color32 a, Color32 b, float t)
            => new Color32(
                (byte)Mathf.Clamp(a.r + (b.r - a.r) * t, 0, 255),
                (byte)Mathf.Clamp(a.g + (b.g - a.g) * t, 0, 255),
                (byte)Mathf.Clamp(a.b + (b.b - a.b) * t, 0, 255), 255);

        /// <summary>チップ専用ドット絵 + 内蔵液晶ディスプレイ描画 (案C: 暗室バックライト＋2pxドット格子＋斜めガラス反射＋1px液晶厚み影＋強走査線発光＋8fps微弱走査)。</summary>
        private static void DrawChipAt(KitPix p, BoardPanelDef d, int rot, int ox, int oy, Color32 accent, float alpha, bool invalidGhost, int noiseTick, uint noiseSeed, bool liftedShadow, int glintTick = 0, float insertBootU = -1f, float insertRimBoost = 0f, bool insertDimLcd = false, int shadowDx = 1, int shadowDy = 3, int clipX0 = BoardClipX0, int clipX1 = BoardClipX1, int clipY0 = BoardClipY0, int clipY1 = BoardClipY1)
        {
            if (d == null) return;
            var src = MetaBoardArt.ChipSprite(d.shape, rot);
            if (src == null) return;

            if (liftedShadow)
            {
                for (int y = 0; y < src.h; y++)
                    for (int x = 0; x < src.w; x++)
                    {
                        if (src.px[y * src.w + x].a < 128) continue;
                        int sx = ox + x + shadowDx, sy = oy + y + shadowDy;
                        if (sx >= clipX0 && sx <= clipX1 && sy >= clipY0 && sy <= clipY1)
                            Blend(p, sx, sy, Game2DKit.Dark, 0.44f);
                    }
            }

            bool noiseOn = noiseTick >= 0 && noiseTick < LcdNoiseLen;
            bool bootOn = insertBootU >= 0f && insertBootU <= 1.01f;
            Color32 rimCol = invalidGhost ? Game2DKit.Red
                : (insertRimBoost > 0.01f ? MixC(accent, new Color32(255, 252, 240, 255), Mathf.Clamp01(insertRimBoost))
                : (noiseOn && noiseTick < 2 ? Brighten(accent, 1.28f) : accent));
            Color32 lcdTint = invalidGhost ? Game2DKit.Red : LcdTintOf(d, accent);
            Color32 lcdBase = MixC(new Color32(10, 12, 13, 255), lcdTint, invalidGhost ? 0.28f : 0.20f);
            if (insertDimLcd) lcdBase = Darken(lcdBase, 0.55f);
            Color32 glareCol = new Color32(235, 244, 248, 255);

            bool LcdAt(int lx, int ly) => lx >= 0 && ly >= 0 && lx < src.w && ly < src.h && MetaBoardArt.IsLcdCavity(src.px[ly * src.w + lx]);

            // 液晶領域の上下端を拾う (走査線リフレッシュの起点・終点)
            int lcdY0 = src.h, lcdY1 = -1;
            for (int y = 0; y < src.h; y++)
                for (int x = 0; x < src.w; x++)
                    if (MetaBoardArt.IsLcdCavity(src.px[y * src.w + x]))
                    {
                        if (y < lcdY0) lcdY0 = y;
                        if (y > lcdY1) lcdY1 = y;
                    }
            int lcdH = Mathf.Max(1, lcdY1 - lcdY0);
            int liveScanY = !noiseOn && !bootOn && !insertDimLcd && lcdY1 >= lcdY0 ? lcdY0 + ((glintTick * 3) % (lcdH + 8)) : -99;

            // Pass 1: チップ外装・ピン・アクセント縁・案C液晶ガラス基板 (ドット格子＋斜めガラス反射＋凹みベゼル影＋微弱常時走査)
            for (int y = 0; y < src.h; y++)
            {
                int py = oy + y;
                if (py < clipY0 || py > clipY1) continue;
                bool evenRow = (py & 1) == 0;
                for (int x = 0; x < src.w; x++)
                {
                    int px = ox + x;
                    if (px < clipX0 || px > clipX1) continue;
                    var c = src.px[y * src.w + x];
                    if (c.a < 128) continue;
                    Color32 outCol;
                    if (MetaBoardArt.IsAccentKey(c))
                    {
                        outCol = rimCol;
                    }
                    else if (MetaBoardArt.IsLcdCavity(c))
                    {
                        Color32 bg = lcdBase;
                        // 消灯ドットマトリクス格子 (2pxピッチ)
                        if ((x & 1) == 0 && evenRow) bg = Darken(bg, 0.72f);
                        else if (evenRow) bg = Darken(bg, 0.82f);
                        else if ((x & 1) == 0) bg = Darken(bg, 0.90f);
                        // セルごとの斜めガラス映り込みハイライト
                        int diag = (x % Pitch) + (y % Pitch);
                        if (diag == 10 || diag == 11) bg = MixC(bg, glareCol, 0.17f);
                        else if (diag == 14) bg = MixC(bg, glareCol, 0.10f);
                        // 凹みガラスの内縁影 (上・左2px暗影／下・右1px微光)
                        if (!LcdAt(x, y - 1) || !LcdAt(x - 1, y)) bg = Darken(bg, 0.32f);
                        else if (!LcdAt(x, y - 2)) bg = Darken(bg, 0.60f);
                        else if (!LcdAt(x, y + 1) || !LcdAt(x + 1, y)) bg = MixC(bg, lcdTint, 0.15f);
                        // 8fps 常時微弱走査バー
                        if (y == liveScanY) bg = MixC(bg, lcdTint, 0.14f);
                        outCol = bg;
                    }
                    else
                    {
                        outCol = invalidGhost
                            ? new Color32((byte)((c.r * 2 + Game2DKit.Red.r) / 3), (byte)(c.g * 2 / 3), (byte)(c.b * 2 / 3), 255)
                            : new Color32(c.r, c.g, c.b, 255);
                    }
                    if (alpha >= 0.99f) p.Set(px, py, outCol);
                    else Blend(p, px, py, outCol, alpha);
                }
            }

            if (lcdY1 < lcdY0) return;

            // Pass 2: 液晶キャビティ内クリップ限定で、占有する各マスの中央に 1 つずつ正立アイコン (案C: 1pxガラス厚み落ち影＋強走査線＋ソフト発光) + 回転ノイズ再描画
            var icon = MetaBoardArt.Get("icons/" + d.id, false);
            var rotCells = MetaBoard.Rotated(d.shape, rot);
            int iconOff = (CellS - 16) / 2;   // (26 - 16) / 2 = 5 -> 各マス (3..22) の中央 [5..20] に 2px 余白で収まる
            bool IconAt(int lx, int ly)
            {
                if (icon == null || rotCells == null) return false;
                for (int k = 0; k < rotCells.Length; k++)
                {
                    int ux = lx - (rotCells[k].c * Pitch + iconOff);
                    int uy = ly - (rotCells[k].r * Pitch + iconOff);
                    if (ux >= 0 && uy >= 0 && ux < icon.w && uy < icon.h && icon.px[uy * icon.w + ux].a >= 128)
                        return true;
                }
                return false;
            }

            Color32 iconHi = MixC(lcdTint, new Color32(255, 252, 240, 255), 0.18f + 0.35f * Mathf.Clamp01(insertRimBoost));
            Color32 iconLo = Darken(iconHi, 0.68f);
            Color32 beamCol = Brighten(lcdTint, 1.45f);
            int bootScanY = bootOn ? lcdY0 + Mathf.RoundToInt(lcdH * Mathf.Clamp01(insertBootU)) : 9999;
            int scanY = -99;
            if (noiseOn && noiseTick >= 2 && noiseTick <= 5)
            {
                float prog = (noiseTick - 1) / 4.5f;
                scanY = lcdY0 + Mathf.RoundToInt(lcdH * prog);
            }

            for (int y = lcdY0; y <= lcdY1; y++)
            {
                int py = oy + y;
                if (py < clipY0 || py > clipY1) continue;
                bool evenRow = (py & 1) == 0;
                uint rowHash = noiseOn ? LcdHash(0, y, noiseTick, noiseSeed) : 0u;
                bool hotLine = noiseOn && (rowHash & 7u) == 0u;
                int rowShift = 0;
                if (noiseOn && noiseTick >= 2 && noiseTick <= 5 && y < scanY && scanY - y <= 3)
                    rowShift = (rowHash & 3u) == 1u ? -1 : (rowHash & 3u) == 2u ? 1 : 0;

                for (int x = 0; x < src.w; x++)
                {
                    int px = ox + x;
                    if (px < clipX0 || px > clipX1) continue;
                    if (!MetaBoardArt.IsLcdCavity(src.px[y * src.w + x])) continue;

                    if (insertDimLcd)
                    {
                        if (IconAt(x, y)) Blend(p, px, py, lcdTint, 0.25f * alpha);
                        continue;
                    }

                    if (bootOn)
                    {
                        if (Mathf.Abs(y - bootScanY) <= 1)
                        {
                            var bcol = MixC(lcdTint, new Color32(255, 254, 246, 255), y == bootScanY ? 0.72f : 0.35f);
                            Blend(p, px, py, bcol, (y == bootScanY ? 0.92f : 0.55f) * alpha);
                            continue;
                        }
                        if (y > bootScanY) continue;
                        if (IconAt(x, y))
                        {
                            var col = evenRow ? iconLo : iconHi;
                            if (bootScanY - y <= 4) col = MixC(col, new Color32(255, 254, 246, 255), 0.45f * (1f - (bootScanY - y) / 5f));
                            if (alpha >= 0.99f) p.Set(px, py, col); else Blend(p, px, py, col, alpha);
                        }
                        else if (IconAt(x - 1, y - 1))
                            Blend(p, px, py, Game2DKit.Dark, 0.65f * alpha);
                        else if (IconAt(x - 1, y) || IconAt(x + 1, y) || IconAt(x, y - 1) || IconAt(x, y + 1))
                            Blend(p, px, py, lcdTint, (evenRow ? 0.16f : 0.28f) * alpha);
                        continue;
                    }

                    if (!noiseOn)
                    {
                        if (IconAt(x, y))
                        {
                            var col = evenRow ? iconLo : iconHi;
                            if (y == liveScanY) col = MixC(col, new Color32(255, 255, 250, 255), 0.25f);
                            if (alpha >= 0.99f) p.Set(px, py, col); else Blend(p, px, py, col, alpha);
                        }
                        else if (IconAt(x - 1, y - 1))
                        {
                            // 液晶ガラス厚みによる右下 1px 落ち影
                            Blend(p, px, py, Game2DKit.Dark, 0.65f * alpha);
                        }
                        else if (IconAt(x - 1, y) || IconAt(x + 1, y) || IconAt(x, y - 1) || IconAt(x, y + 1))
                        {
                            Blend(p, px, py, lcdTint, (evenRow ? 0.16f : 0.28f) * alpha);
                        }
                        continue;
                    }

                    uint h = LcdHash(x, y, noiseTick, noiseSeed);
                    int r8 = (int)(h & 255u);

                    // Tick 0..1: 信号ロスト・横走査グリッチ＆スノーノイズ
                    if (noiseTick < 2)
                    {
                        bool syncBand = noiseTick == 1 && y >= lcdY0 && y <= lcdY0 + 2;
                        if (syncBand && r8 < 220)
                            Blend(p, px, py, beamCol, 0.85f * alpha);
                        else if (hotLine && r8 < 185)
                            Blend(p, px, py, r8 < 45 ? beamCol : lcdTint, (r8 < 45 ? 0.82f : 0.45f) * alpha);
                        else if (r8 < (noiseTick == 0 ? 115 : 88))
                            Blend(p, px, py, lcdTint, ((r8 & 1) == 0 ? 0.58f : 0.24f) * alpha);
                        continue;
                    }

                    // Tick 2..5: 上から下へ走査線リフレッシュビームが走り、通過後から正立アイコンが浮かぶ
                    if (noiseTick <= 5)
                    {
                        if (y == scanY || (y == scanY - 1 && r8 < 165))
                        {
                            if (r8 < 235) Blend(p, px, py, beamCol, (y == scanY ? 0.92f : 0.50f) * alpha);
                        }
                        else if (y < scanY - 1)
                        {
                            int sx = x + rowShift;
                            bool on = IconAt(sx, y);
                            if (on)
                            {
                                var col = (scanY - y <= 2) ? Brighten(lcdTint, 1.2f) : (evenRow ? iconLo : iconHi);
                                if (alpha >= 0.99f) p.Set(px, py, col); else Blend(p, px, py, col, alpha);
                            }
                            else if (IconAt(sx - 1, y) || IconAt(sx + 1, y) || IconAt(sx, y - 1) || IconAt(sx, y + 1))
                            {
                                Blend(p, px, py, lcdTint, 0.18f * alpha);
                            }
                            else if (noiseTick <= 3 && r8 < 14)
                            {
                                Blend(p, px, py, lcdTint, 0.35f * alpha);
                            }
                        }
                        else
                        {
                            int thresh = noiseTick == 2 ? 105 : noiseTick == 3 ? 84 : noiseTick == 4 ? 64 : 44;
                            if (hotLine && r8 < thresh + 70)
                                Blend(p, px, py, lcdTint, 0.42f * alpha);
                            else if (r8 < thresh)
                                Blend(p, px, py, lcdTint, ((r8 & 3) == 0 ? 0.52f : 0.22f) * alpha);
                        }
                        continue;
                    }

                    // Tick 6: 収束フレーム (正立アイコン確定 + 下端 1 本の微弱ノイズ残滓)
                    if (IconAt(x, y))
                    {
                        var col = evenRow ? iconLo : iconHi;
                        if (alpha >= 0.99f) p.Set(px, py, col); else Blend(p, px, py, col, alpha);
                    }
                    else if (IconAt(x - 1, y) || IconAt(x + 1, y) || IconAt(x, y - 1) || IconAt(x, y + 1))
                    {
                        Blend(p, px, py, lcdTint, 0.17f * alpha);
                    }
                    else if (y >= lcdY1 - 2 && r8 < 55)
                    {
                        Blend(p, px, py, lcdTint, 0.30f * alpha);
                    }
                }
            }
        }

        /// <summary>絵をマスの箱の真ん中に、 箱からはみ出す所を切って打つ (縮めない)。</summary>
        private static void Center(KitPix p, KitSrc s, RectInt box)
        {
            if (s == null) { p.Box(box.x, box.y, box.width, box.height, Game2DKit.Off, Game2DKit.Faint); return; }
            int ox = box.x + (box.width - s.w) / 2, oy = box.y + (box.height - s.h) / 2;
            for (int y = 0; y < s.h; y++) for (int x = 0; x < s.w; x++)
            {
                int px = ox + x, py = oy + y; if (px < box.x || py < box.y || px >= box.xMax || py >= box.yMax) continue;
                var c = s.px[y * s.w + x]; if (c.a >= 128) p.Set(px, py, new Color32(c.r, c.g, c.b, 255));
            }
        }

        private const int Band = 6;      // 面の絵の縁の帯 (この内側を中の模様として敷き詰める)

        /// <summary>パネル 1 枚を形で描く: マスと、 同じパネルの隣り合うマスの間 (溝) を 1 つの面にして、 外周だけに縁を描く。
        /// 縁は面の絵の縁の帯 (外から何 dot か) を、 中は面の絵の内側を敷き詰めて打つ (絵を縮めない)。
        /// alpha &lt; 1 は半透明 (影)。 edge が付くと、 外周 2 dot をその色へ edgeA の割合で寄せる。</summary>
        private static void DrawShape(KitPix p, int[] cells, KitSrc face, float alpha, Color32? edge, float edgeA)
        {
            if (cells == null || cells.Length == 0) return;
            int S = 3 * Pitch; var m = new bool[S * S];
            void Mark(int x0, int y0, int w, int h) { for (int y = y0; y < y0 + h; y++) for (int x = x0; x < x0 + w; x++) if (x >= 0 && y >= 0 && x < S && y < S) m[y * S + x] = true; }
            bool Has(int r, int c) => r >= 0 && c >= 0 && r < 3 && c < 3 && System.Array.IndexOf(cells, r * 3 + c) >= 0;
            foreach (int c in cells)
            {
                int r = c / 3, k = c % 3, x = k * Pitch, y = r * Pitch;
                Mark(x, y, CellS, CellS);
                if (Has(r, k + 1)) Mark(x + CellS, y, Gap, CellS);                       // 右の溝
                if (Has(r + 1, k)) Mark(x, y + CellS, CellS, Gap);                       // 下の溝
                if (Has(r, k + 1) && Has(r + 1, k) && Has(r + 1, k + 1)) Mark(x + CellS, y + CellS, Gap, Gap);   // 2×2 の真ん中
            }
            for (int y = 0; y < S; y++) for (int x = 0; x < S; x++)
            {
                if (!m[y * S + x]) continue;
                int dt = 0, db = 0, dl = 0, dr = 0;
                while (dt < Band && y - dt - 1 >= 0 && m[(y - dt - 1) * S + x]) dt++;
                while (db < Band && y + db + 1 < S && m[(y + db + 1) * S + x]) db++;
                while (dl < Band && x - dl - 1 >= 0 && m[y * S + x - dl - 1]) dl++;
                while (dr < Band && x + dr + 1 < S && m[y * S + x + dr + 1]) dr++;
                int d = Mathf.Min(Mathf.Min(dt, db), Mathf.Min(dl, dr));
                Color32 c;
                if (face == null) c = Game2DKit.Faint;
                else if (d >= Band) c = Inner(face);
                else if (d == dt) c = face.px[d * face.w + face.w / 2];
                else if (d == db) c = face.px[(face.h - 1 - d) * face.w + face.w / 2];
                else if (d == dl) c = face.px[(face.h / 2) * face.w + d];
                else c = face.px[(face.h / 2) * face.w + face.w - 1 - d];
                if (c.a < 128) c = face.px[(face.h / 2) * face.w + face.w / 2];
                int px = CellX + x, py = CellY + y;
                if (edge.HasValue && d < 2) Blend(p, px, py, edge.Value, edgeA);
                else if (alpha >= 1f) p.Set(px, py, new Color32(c.r, c.g, c.b, 255));
                else Blend(p, px, py, c, alpha);
            }
        }

        private static readonly Dictionary<KitSrc, Color32> _inner = new Dictionary<KitSrc, Color32>();
        /// <summary>面の中の色 = 縁の帯の内側で一番多い色 (中の模様 (鋲など) を敷き詰めると形の中に点が並ぶので、 中は 1 色で塗る)。</summary>
        private static Color32 Inner(KitSrc f)
        {
            if (_inner.TryGetValue(f, out var c)) return c;
            var n = new Dictionary<int, int>(); int best = 0; c = f.px[(f.h / 2) * f.w + f.w / 2];
            for (int y = Band; y < f.h - Band; y++) for (int x = Band; x < f.w - Band; x++)
            {
                var q = f.px[y * f.w + x]; if (q.a < 128) continue;
                int k = q.r << 16 | q.g << 8 | q.b; n.TryGetValue(k, out int v); n[k] = ++v;
                if (v > best) { best = v; c = q; }
            }
            _inner[f] = c;
            return c;
        }

        private static void Blend(KitPix p, int x, int y, Color32 c, float a)
        {
            if (x < 0 || y < 0 || x >= p.w || y >= p.h) return;
            int i = (p.h - 1 - y) * p.w + x; var d = p.px[i];
            p.px[i] = new Color32((byte)(d.r + (c.r - d.r) * a), (byte)(d.g + (c.g - d.g) * a), (byte)(d.b + (c.b - d.b) * a), 255);
        }

        private static void AddC(KitPix p, int x, int y, Color32 c, float a)
        {
            if (x < 0 || y < 0 || x >= p.w || y >= p.h || a <= 0.001f) return;
            int i = (p.h - 1 - y) * p.w + x; var d = p.px[i];
            p.px[i] = new Color32(
                (byte)Mathf.Min(255, d.r + Mathf.RoundToInt(c.r * a)),
                (byte)Mathf.Min(255, d.g + Mathf.RoundToInt(c.g * a)),
                (byte)Mathf.Min(255, d.b + Mathf.RoundToInt(c.b * a)), 255);
        }

        private static Color32 Vivid(Color32 c)
        {
            int hi = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
            int lo = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
            if (hi <= lo) return Brighten(c, 1.15f);
            byte Ch(byte v) => (byte)Mathf.Clamp(Mathf.RoundToInt(lo * 0.65f + (v - lo) * 1.32f), 0, 255);
            return new Color32(Ch(c.r), Ch(c.g), Ch(c.b), 255);
        }

        /// <summary>半透明に重ねる (影)。 tint の色へ寄せてから a の割合で混ぜる。</summary>
        private static void Overlay(KitPix p, KitSrc s, RectInt box, Color32 tint, float a)
        {
            if (s == null) return;
            int ox = box.x + (box.width - s.w) / 2, oy = box.y + (box.height - s.h) / 2;
            for (int y = 0; y < s.h; y++) for (int x = 0; x < s.w; x++)
            {
                var c = s.px[y * s.w + x]; if (c.a < 128) continue;
                int px = ox + x, py = oy + y; if (px < 0 || py < 0 || px >= p.w || py >= p.h) continue;
                int i = (p.h - 1 - py) * p.w + px; var d = p.px[i];
                float l = (c.r + c.g + c.b) / 765f;
                byte Mix(byte dst, byte t) => (byte)Mathf.Clamp(dst + (t * (0.6f + 0.4f * l) - dst) * a, 0, 255);
                p.px[i] = new Color32(Mix(d.r, tint.r), Mix(d.g, tint.g), Mix(d.b, tint.b), 255);
            }
        }

        private enum BtnStyle { Normal, Primary, Active, Off, Gauge }

        private static int TextDy(int h) => (h - Game2DJpFont.Cell + 1) / 2;

        private static byte HashPx(int x, int y, int seed)
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
            h = (h ^ (h >> 13)) * 1274126177u;
            return (byte)((h ^ (h >> 16)) & 0xFFu);
        }

        private static float WarmFactor(int x, int y)
        {
            float dx = (x - 14f) / 118f, dy = (y - 16f) / 70f;
            return Mathf.Max(0f, 1f - Mathf.Sqrt(dx * dx + dy * dy));
        }

        private static Color32 IronLit(int x, int y, int level)
        {
            Color32 cool = level == 4 ? Ir4 : level == 5 ? Ir5 : level == 6 ? Ir6 : Ir7;
            Color32 warm = level == 4 ? Iw4 : level == 5 ? Iw5 : level == 6 ? Iw6 : Iw7;
            float wf = WarmFactor(x, y);
            if (wf <= 0.04f) return cool;
            float thresh = (Bayer4[((y & 3) << 2) | (x & 3)] + 0.5f) / 16f;
            return wf > thresh ? warm : cool;
        }

        private static void DrawHardwareBtn(KitPix p, int x, int y, int rw, int rh, BtnStyle state, bool rivet, bool hover = false)
        {
            Color32 topC, botC, hiC, loC, studC;
            switch (state)
            {
                case BtnStyle.Primary:
                    topC = hover ? new Color32(118, 86, 36, 255) : new Color32(96, 70, 28, 255);
                    botC = hover ? new Color32(82, 58, 22, 255) : new Color32(66, 46, 18, 255);
                    hiC = hover ? Br5 : Br4; loC = Br0; studC = Br5;
                    break;
                case BtnStyle.Active:
                    topC = new Color32(84, 64, 32, 255); botC = new Color32(58, 43, 21, 255);
                    hiC = Br4; loC = Br0; studC = Br4;
                    break;
                case BtnStyle.Off:
                    topC = Ir3; botC = Ir2; hiC = Ir4; loC = Ir0; studC = Ir4;
                    break;
                case BtnStyle.Gauge:
                    topC = Sl1; botC = Sl0; hiC = Ir4; loC = Sl0; studC = Br2;
                    break;
                default: // Normal
                    topC = hover ? Ir6 : Ir5;
                    botC = hover ? Ir5 : Ir4;
                    hiC = hover ? Br3 : Ir6;
                    loC = Ir3;
                    studC = hover ? Br4 : Br2;
                    break;
            }

            if (state != BtnStyle.Gauge)
            {
                p.Rect(x + 1, y + rh, rw, 1, Ir0);
                p.Rect(x + rw, y + 1, 1, rh, Ir0);
            }

            int half = rh / 2;
            for (int yy = 0; yy < rh; yy++)
            {
                bool isTop = yy < half;
                int wy = y + yy;
                for (int xx = 0; xx < rw; xx++)
                {
                    if ((xx == 0 || xx == rw - 1) && (yy == 0 || yy == rh - 1)) continue;
                    int wx = x + xx;
                    if (xx == 0 || xx == rw - 1 || yy == 0 || yy == rh - 1)
                        p.Set(wx, wy, Ir0);
                    else if (yy == 1 || xx == 1)
                        p.Set(wx, wy, state == BtnStyle.Gauge ? loC : hiC);
                    else if (yy == rh - 2 || xx == rw - 2)
                        p.Set(wx, wy, state == BtnStyle.Gauge ? hiC : loC);
                    else
                    {
                        Color32 c = (state == BtnStyle.Normal && !hover)
                            ? IronLit(wx, wy, isTop ? 5 : 4)
                            : (isTop ? topC : botC);
                        if ((state == BtnStyle.Normal || state == BtnStyle.Primary) && HashPx(wx, wy, 55) < 8)
                            c = botC;
                        p.Set(wx, wy, c);
                    }
                }
            }

            if (rivet && rw >= 16 && rh >= 14)
            {
                p.Set(x + 2, y + 2, studC);
                p.Set(x + rw - 3, y + 2, studC);
                p.Set(x + 2, y + rh - 3, studC);
                p.Set(x + rw - 3, y + rh - 3, studC);
            }
        }

        private static void DrawShadowText(KitPix p, string s, int x, int y, Color32 col)
        {
            if (string.IsNullOrEmpty(s)) return;
            Game2DJpFont.Draw((px, py) => p.Set(px + 1, py + 1, Ir0), s, x, y);
            Game2DJpFont.Draw(p, s, x, y, col);
        }

        private static void DrawShadowTextC(KitPix p, string s, int x, int y, int rw, int rh, Color32 col)
        {
            int w = Game2DKit.TextWidth(s);
            DrawShadowText(p, s, x + (rw - w) / 2, y + TextDy(rh), col);
        }

        private static void DrawShadowTextR(KitPix p, string s, int right, int y, Color32 col)
            => DrawShadowText(p, s, right - Game2DKit.TextWidth(s), y, col);

        private static void DrawTextCentered(KitPix p, string s, int x, int y, int rw, int rh, Color32 col)
            => p.Text(s, x + (rw - Game2DKit.TextWidth(s)) / 2, y + TextDy(rh), col);

        private static void Token(KitPix p, int x, int y) => Center(p, MetaBoardArt.Get("token"), new RectInt(x, y, 12, 10));

        private static void TokenOutlined(KitPix p, int x, int y)
        {
            var s = MetaBoardArt.Get("token");
            if (s == null) return;
            int ox = x + (12 - s.w) / 2, oy = y + (10 - s.h) / 2;
            for (int sy = 0; sy < s.h; sy++)
                for (int sx = 0; sx < s.w; sx++)
                    if (s.px[sy * s.w + sx].a >= 128)
                    {
                        p.Set(ox + sx - 1, oy + sy, Ir0);
                        p.Set(ox + sx + 1, oy + sy, Ir0);
                        p.Set(ox + sx, oy + sy - 1, Ir0);
                        p.Set(ox + sx, oy + sy + 1, Ir0);
                    }
            for (int sy = 0; sy < s.h; sy++)
                for (int sx = 0; sx < s.w; sx++)
                {
                    var c = s.px[sy * s.w + sx];
                    if (c.a >= 128) p.Set(ox + sx, oy + sy, new Color32(c.r, c.g, c.b, 255));
                }
        }

        private static void DrawBuyLabelCrisp(KitPix p, int bx, int by, int bw, int bh, int cost)
        {
            const string prefix = "買う";
            int pW = Game2DKit.TextWidth(prefix);
            string cS = cost.ToString();
            int cW = Game2DKit.TextWidth(cS);
            int total = pW + 3 + cW + 2 + 11;
            int tx0 = bx + (bw - total) / 2;
            int ty = by + TextDy(bh);
            DrawShadowText(p, prefix, tx0, ty, Game2DKit.Ivory);
            DrawShadowText(p, cS, tx0 + pW + 3, ty, new Color32(255, 224, 108, 255));
            TokenOutlined(p, tx0 + pW + 3 + cW + 1, by + (bh - 10) / 2);
        }

        private static void DrawChipPanelSeating(KitPix p, KitSrc panelArt, int plateX, int plateY, int bdx, int bdy)
        {
            // 凹みマウント井戸 + 下・右キャッチベベル
            p.Rect(plateX - 1, plateY - 1, PlateS + 2, PlateS + 2, Sl0);
            p.Rect(plateX - 1, plateY + PlateS + 1, PlateS + 2, 1, Ir6);
            p.Rect(plateX + PlateS + 1, plateY - 1, 1, PlateS + 2, Ir6);

            // 4 隅の段差鉄リテーナーラグ + 真鍮位置決めピン
            for (int ci = 0; ci < 4; ci++)
            {
                int sx = (ci == 0 || ci == 2) ? 1 : -1;
                int sy = (ci == 0 || ci == 1) ? 1 : -1;
                int cx = (ci == 0 || ci == 2) ? plateX - 1 : plateX + PlateS;
                int cy = (ci == 0 || ci == 1) ? plateY - 1 : plateY + PlateS;
                for (int v = 0; v < 6; v++)
                    for (int u = 0; u < 6; u++)
                        if (u + v <= 5)
                        {
                            int wx = cx + u * sx, wy = cy + v * sy;
                            Color32 c = (u + v == 5) ? Ir0 : (u + v == 4 ? (ci == 0 ? Ir6 : Ir4) : Ir5);
                            p.Set(wx, wy, c);
                        }
                p.Set(cx + 2 * sx, cy + 2 * sy, Br3);
            }

            // chip_panel 本体の 1px/2px 接地影
            if (panelArt != null)
            {
                for (int sy = 0; sy < panelArt.h; sy++)
                    for (int sx = 0; sx < panelArt.w; sx++)
                        if (panelArt.px[sy * panelArt.w + sx].a >= 128)
                        {
                            p.Set(plateX + bdx + sx + 1, plateY + bdy + sy + 1, Ir0);
                            p.Set(plateX + bdx + sx + 1, plateY + bdy + sy + 2, Ir0);
                        }
                Blit(p, panelArt, plateX + bdx, plateY + bdy);
            }
            else
            {
                p.NineSlice(MetaBoardArt.Get("board_plate", false), 18, Game2DKit.Off, plateX + bdx, plateY + bdy, PlateS, PlateS);
            }
        }

        private static void DrawIronScrollBar(KitPix p, int x, int y, int rw, int rh, int pos, int visible, int total)
        {
            p.Rect(x, y, rw, rh, Game2DKit.PlateEdge);
            if (rw >= 3) p.Rect(x + 1, y + 1, rw - 2, rh - 2, new Color32(18, 19, 21, 255));
            if (total <= visible || total <= 0) return;
            int innerH = Mathf.Max(4, rh - 2);
            int th = Mathf.Clamp(innerH * visible / total, 8, innerH);
            int maxPos = Mathf.Max(1, total - visible);
            int ty = y + 1 + (innerH - th) * Mathf.Clamp(pos, 0, maxPos) / maxPos;
            var body = new Color32(74, 76, 72, 255);
            var hi = Game2DKit.K5bGoldHi;
            var lo = new Color32(28, 29, 31, 255);
            p.Rect(x, ty, rw, th, body);
            p.Rect(x, ty, rw, 1, hi);
            p.Rect(x, ty + th - 1, rw, 1, lo);
            if (rw >= 3) p.Rect(x, ty, 1, th, hi);
        }

        private static void BlitDimmedIcon(KitPix p, KitSrc ic, int ox, int oy, float mul)
        {
            if (ic == null) return;
            for (int sy = 0; sy < ic.h; sy++)
                for (int sx = 0; sx < ic.w; sx++)
                {
                    var c = ic.px[sy * ic.w + sx];
                    if (c.a < 128) continue;
                    Blend(p, ox + sx, oy + sy, new Color32((byte)(c.r * mul), (byte)(c.g * mul), (byte)(c.b * mul), 255), c.a / 255f);
                }
        }

        private static RectInt TabRectAt(int idx)
        {
            int tx = TabX0;
            for (int i = 0; i < TabNames.Length; i++)
            {
                int w = Mathf.Max(24, Game2DKit.TextWidth(TabNames[i]) + 8);
                if (i == idx) return new RectInt(tx, TabY, w, TabH);
                tx += w + 2;
            }
            return default;
        }

        public bool Draw(KitPix p, RectInt area, int glintTick)
        {
            EnsureBg();
            if (_bgFlipped != null && p.w == W && p.h == H)
                System.Array.Copy(_bgFlipped, p.px, _bgFlipped.Length);
            else
                p.Rect(0, 0, p.w, p.h, Ir0);

            var st = St; if (st == null) return false;
            if (_confirmCell >= 0 && MetaBoard.OpenCost(st.boardOpenMask, _confirmCell) < 0) _confirmCell = -1;      // 確かめの間に開いた・順番が来ていない (操作の確認で見つけた)

            // ── 1) 上部リベットヘッダ (y=8..24・06 準拠) ──
            DrawHardwareBtn(p, 19, TopBtnY, 56, TopBtnH, BtnStyle.Active, rivet: true);
            DrawShadowTextC(p, "整備盤", 19, TopBtnY, 56, TopBtnH, Game2DKit.Ivory);

            DrawHardwareBtn(p, 79, TopBtnY, 52, TopBtnH, BtnStyle.Gauge, rivet: false);
            int gx0 = 84, gy0 = TopBtnY + (TopBtnH - 11) / 2;
            for (int c = 0; c < MetaBoard.Cells; c++)
            {
                int cx = gx0 + (c % 3) * 4, cy = gy0 + (c / 3) * 4;
                bool isOpen = (st.boardOpenMask & (1 << c)) != 0;
                Color32 cellCol = isOpen ? Game2DKit.Gold : (MetaBoard.OpenCost(st.boardOpenMask, c) >= 0 ? Game2DKit.Amber : Ir4);
                p.Rect(cx, cy, 3, 3, cellCol);
            }
            DrawShadowText(p, MetaBoard.OpenCount(st.boardOpenMask) + "/9", gx0 + 15, TopBtnY + TextDy(TopBtnH), Game2DKit.Ivory);
            p.HelpChip(HelpBtnR, _hoverHelp);

            string closeLbl = KeyGlyph.Esc + " 閉じる";
            int closeW = Mathf.Max(72, Game2DKit.TextWidth(closeLbl) + 12);
            int closeX = 463 - closeW;
            _btnR[5] = new RectInt(closeX, TopBtnY, closeW, TopBtnH);
            DrawHardwareBtn(p, closeX, TopBtnY, closeW, TopBtnH, BtnStyle.Normal, rivet: true, hover: _hoverBtn == 5);
            DrawShadowTextC(p, closeLbl, closeX, TopBtnY, closeW, TopBtnH, Game2DKit.Ivory);

            bool spend = (_fx == Fx.Open || _fx == Fx.Buy) && FxT < 12;      // 払った直後: 一度に変わらず、 赤い字で減っていく
            int shownTok = spend ? _fxTokens - Mathf.Min(_fxSpent, (FxT + 1) * Mathf.Max(1, (_fxSpent + 7) / 8)) : st.tokens;
            string tokStr = shownTok.ToString();
            int maxTokW = Mathf.Max(Game2DKit.TextWidth(tokStr), Game2DKit.TextWidth(st.tokens.ToString()));
            if (spend) maxTokW = Mathf.Max(maxTokW, Game2DKit.TextWidth(_fxTokens.ToString()));
            int tokW = Mathf.Max(58, maxTokW + 24);
            int tokX = closeX - 5 - tokW;
            DrawHardwareBtn(p, tokX, TopBtnY, tokW, TopBtnH, BtnStyle.Gauge, rivet: false);
            Token(p, tokX + 5, TopBtnY + (TopBtnH - 10) / 2);
            DrawShadowTextR(p, tokStr, tokX + tokW - 6, TopBtnY + TextDy(TopBtnH), spend ? Game2DKit.Red : Game2DKit.Gold);

            int chalLv = Mathf.Clamp(st.challengeDifficulty, 0, ChallengeCards.MaxDifficulty);
            string chalPre = "挑戦 ", chalVal = "Lv." + chalLv;
            int chalPreW = Game2DKit.TextWidth(chalPre), chalValW = Game2DKit.TextWidth(chalVal);
            int chalW = Mathf.Max(68, chalPreW + chalValW + 12);
            int chalX = tokX - 5 - chalW;
            _btnR[4] = new RectInt(chalX, TopBtnY, chalW, TopBtnH);
            DrawHardwareBtn(p, chalX, TopBtnY, chalW, TopBtnH, BtnStyle.Normal, rivet: true, hover: _hoverBtn == 4);
            int cTx = chalX + (chalW - (chalPreW + chalValW)) / 2;
            int cTy = TopBtnY + TextDy(TopBtnH);
            DrawShadowText(p, chalPre, cTx, cTy, Game2DKit.Ink);
            Color32 lvCol = chalLv >= ChallengeCards.MaxDifficulty ? new Color32(255, 168, 164, 255) : (chalLv > 0 ? Game2DKit.Amber : Game2DKit.Ink);
            DrawShadowText(p, chalVal, cTx + chalPreW, cTy, lvCol);

            // ── 2) 左上: 物理着座 chip_panel (PlateX=21, PlateY=43) + ソケット状態 + 液晶チップ ──
            EvalInsertBoardOffset(out int bdx, out int bdy);
            var panelArt = MetaBoardArt.Get("chip_panel", false);
            DrawChipPanelSeating(p, panelArt, PlateX, PlateY, bdx, bdy);

            var uiLock = Game2DKit.UiIcon("lock");
            for (int c = 0; c < MetaBoard.Cells; c++)
            {
                var r0 = CellRect(c);
                var r = new RectInt(r0.x + bdx, r0.y + bdy, r0.width, r0.height);
                bool open = (st.boardOpenMask & (1 << c)) != 0;
                if (!open)
                {
                    int cost = MetaBoard.OpenCost(st.boardOpenMask, c);
                    if (cost >= 0)
                    {
                        bool afford = st.tokens >= cost;
                        p.Rect(r.x + 1, r.y + 1, r.width - 2, r.height - 2, new Color32(0x24, 0x25, 0x26, 255));
                        Outline(p, new RectInt(r.x + 1, r.y + 1, r.width - 2, r.height - 2), afford ? Game2DKit.K5bGoldDim : new Color32(0x4a, 0x3c, 0x2c, 255));
                        p.Ticks(r.x + 1, r.y + 1, r.width - 2, r.height - 2, afford ? Game2DKit.Amber : Game2DKit.K5bGoldMid, 3);
                        if (uiLock != null) p.Sprite(uiLock, r.x + (r.width - uiLock.w) / 2, r.y + 2, uiLock.w, uiLock.h);
                        else p.LockIcon(r.x + (r.width - 7) / 2, r.y + 2, afford ? Game2DKit.Gold : Game2DKit.Dim);
                        string s = cost.ToString();
                        int tw = Mathf.Max(1, Game2DKit.TextWidth(s) - Game2DJpFont.CharGap);
                        int costX = r.x + (r.width - tw) / 2;
                        p.Rect(r.x + 2, r.y + 13, r.width - 4, 11, new Color32(0x12, 0x10, 0x0e, 255));
                        p.Text(s, costX, r.y + 13, afford ? Game2DKit.Gold : Game2DKit.Red);
                    }
                    else
                    {
                        p.Rect(r.x + 1, r.y + 1, r.width - 2, r.height - 2, new Color32(0x16, 0x16, 0x15, 255));
                        for (int hy = r.y + 3; hy < r.yMax - 3; hy += 3) p.Rect(r.x + 2, hy, r.width - 4, 1, new Color32(0x10, 0x10, 0x10, 255));
                        Outline(p, new RectInt(r.x + 1, r.y + 1, r.width - 2, r.height - 2), new Color32(0x2a, 0x2a, 0x28, 255));
                        if (uiLock != null) BlitDimmedIcon(p, uiLock, r.x + (r.width - uiLock.w) / 2, r.y + (r.height - uiLock.h) / 2, 0.52f);
                        else Center(p, MetaBoardArt.Get("cell_locked"), r);
                    }
                }
                else if (panelArt == null)
                {
                    Center(p, MetaBoardArt.Get(PanelAt(c) == null ? "cell_empty" : "cell_base"), r);
                }
            }
            // 案A 基板溝バス通電 (chip_panel の溝 14/49/81/115 に沿って走る電流パルス・チップ下に敷く)
            if (_insertAnimOn) DrawInsertBus(p, bdx, bdy);
            int placedTick = PlacedNoiseTick();
            bool hasLiveLcd = _insertAnimOn;
            BoardPlacement insertPl = null;
            BoardPanelDef insertDef = null;
            foreach (var q in st.ValidPlacements)
            {
                var d = MetaBoard.Get(q.id);
                if (d == null) continue;
                if (_insertAnimOn && q.id == _insertPanelId)
                {
                    insertPl = q; insertDef = d;
                    hasLiveLcd = true;
                    continue;
                }
                int nt = (_placedNoiseId == q.id && placedTick >= 0) ? placedTick : -1;
                DrawChipAt(p, d, q.rot, CellX + q.col * Pitch + bdx, CellY + q.row * Pitch + bdy, AccentOf(d), 1f, false, nt, _placedNoiseSeed, false, glintTick);
                hasLiveLcd = true;
            }
            if (insertPl != null && insertDef != null)
            {
                DrawInsertChip(p, insertPl, insertDef, bdx, bdy, glintTick);
                DrawInsertImpactFx(p, bdx, bdy);
            }
            else if (_insertAnimOn)
            {
                DrawInsertImpactFx(p, bdx, bdy);
            }
            // 持ち上げ中プレビュー: 下の差し込み先ソケットにガイド枠を出し、上にはピボット固定のまま持ち上げたチップを描く
            if (_ghostOn && Selected != null && !Unknown(Selected) && _confirmCell < 0)
            {
                bool ok = GhostFits();
                var g = Ghost;
                var cells = g != null ? MetaBoard.CellsOf(g) : null;
                if (g != null && cells != null)
                {
                    hasLiveLcd = true;
                    var acc = AccentOf(Selected);
                    var guideCol = ok ? Game2DKit.Ivory : Game2DKit.Red;
                    DrawTargetSlots(p, cells, guideCol);
                    if (TryEvalRotAnim(out float relAngle, out float liftPx, out int rotNoiseFrame))
                    {
                        float pwx = _holdActive ? _holdX : ChipPivotWorld(Selected.shape, g.rot, g.row, g.col).x;
                        float pwy = _holdActive ? _holdY : ChipPivotWorld(Selected.shape, g.rot, g.row, g.col).y;
                        DrawChipRotated(p, Selected, g.rot, pwx, pwy, relAngle, liftPx, ok ? Brighten(acc, 1.12f) : Game2DKit.Red, !ok, rotNoiseFrame, _ghostNoiseSeed);
                    }
                    else if (_holdActive)
                    {
                        var pivL = MetaBoardArt.ChipPivotLocal(Selected.shape, g.rot);
                        int ox = Mathf.RoundToInt(_holdX - pivL.x);
                        int oy = Mathf.RoundToInt(_holdY - pivL.y) - 2;
                        DrawChipAt(p, Selected, g.rot, ox, oy, ok ? Brighten(acc, 1.12f) : Game2DKit.Red, 1f, !ok, GhostNoiseTick(), _ghostNoiseSeed, liftedShadow: true, glintTick: glintTick);
                    }
                    else
                    {
                        DrawChip(p, g, Selected, ok ? Brighten(acc, 1.12f) : Game2DKit.Red, 1f, !ok, GhostNoiseTick(), _ghostNoiseSeed, glintTick);
                        DrawGhostBrackets(p, g, Selected.shape, guideCol);
                    }
                }
            }

            // ── 3) 左下: 盤の効果テレメトリプレート ──
            DrawShadowText(p, "盤の効果", 22, 195, Game2DKit.Gold);
            p.Rect(20, 208, 130, 1, Br1);
            p.Rect(20, 209, 130, 1, Sl0);
            DrawBoardSummary(p, st, _fx == Fx.Place && FxT < 20 && _fxChanged ? Game2DKit.Green : Game2DKit.Ivory);

            // ── 4) 右上: 形状フィルタタブ + ページ計数 ──
            for (int i = 0; i < TabNames.Length; i++)
            {
                var r = TabRectAt(i);
                bool active = i == _tab;
                bool hov = i == _hoverTab && !active;
                DrawHardwareBtn(p, r.x, r.y, r.width, r.height, active ? BtnStyle.Active : BtnStyle.Normal, rivet: false, hover: hov);
                DrawShadowTextC(p, TabNames[i], r.x, r.y, r.width, r.height, (active || hov) ? Game2DKit.Ivory : TxtDim);
            }
            string cntS = _list.Count == 0 ? "0/0" : (_top + 1) + "-" + Mathf.Min(_list.Count, _top + ShelfRows) + "/" + _list.Count;
            int cntW = Game2DKit.TextWidth(cntS) + 8;
            DrawHardwareBtn(p, 469 - cntW, TabY, cntW, TabH, BtnStyle.Gauge, rivet: false);
            p.TextR(cntS, 465, TabY + TextDy(TabH), TxtDim);

            // ── 5) 右中: 5 行パーツラック + 鋳鉄スクロールバー ──
            for (int k = 0; k < ShelfRows; k++)
            {
                int i = _top + k; if (i >= _list.Count) break;
                var d = _list[i]; var r = ShelfRow(k);
                bool sel = i == _sel, own = st.OwnsPanel(d.id), unknown = Unknown(d), placed = st.ValidPlacements.Exists(q => q.id == d.id);
                if (sel)
                {
                    int halfH = RowH / 2;
                    p.Rect(r.x + 1, r.y + 1, r.width - 2, halfH - 1, new Color32(58, 47, 28, 255));
                    p.Rect(r.x + 1, r.y + halfH, r.width - 2, RowH - halfH - 1, new Color32(44, 35, 20, 255));
                    p.Rect(r.x, r.y, r.width, 1, Br4);
                    p.Rect(r.x, r.y + RowH - 1, r.width, 1, Br0);
                    p.Rect(r.x, r.y, 1, RowH, Br4);
                    p.Rect(r.x + r.width - 1, r.y, 1, RowH, Br0);
                    p.Rect(r.x + 1, r.y + 2, 2, RowH - 4, Game2DKit.K5bAmberHi);
                }
                else
                {
                    bool hov = i == _hoverRow && !unknown;
                    Color32 bgC = unknown ? Sl1 : (hov ? new Color32(34, 36, 38, 255) : (k % 2 == 0 ? Sl3 : Sl2));
                    p.Rect(r.x, r.y, r.width, RowH - 1, bgC);
                    if (hov) p.Rect(r.x + 1, r.y, r.width - 2, 1, Ir6);
                    if (k < ShelfRows - 1) p.Rect(r.x + 1, r.y + RowH - 1, r.width - 2, 1, Sl0);
                }

                var acc = AccentOf(d);
                var shapeCol = unknown ? Ir3 : (placed || own || sel ? acc : Darken(acc, 0.68f));
                MiniShape(p, d, r.x + 6, r.y + (RowH - 13) / 2, shapeCol, unknown);

                var ink = unknown ? TxtFaint : (placed || sel ? Game2DKit.Ivory : (own ? Game2DKit.Ink : TxtDim));
                if (i == _hoverRow && !sel && !unknown) ink = Game2DKit.Ivory;
                int ty = r.y + TextDy(RowH);
                var rowIconCol = d.shape == "O"
                    ? ((placed || sel || own || i == _hoverRow) ? LcdTintOf(d, ink) : Darken(LcdTintOf(d, ink), 0.72f))
                    : ink;
                if (!unknown) Icon(p, d, r.x + 29, r.y + (RowH - 16) / 2, rowIconCol, false);
                string rowName = unknown ? "？？？" : Game2DJpFont.Clip(d.name, ShelfW - 48 - 40);
                p.Text(rowName, r.x + 48, ty, ink);

                if (placed)
                {
                    int bx0 = r.x + r.width - 27, by0 = r.y + (RowH - 12) / 2;
                    p.Box(bx0, by0, 22, 12, new Color32(26, 54, 36, 255), new Color32(94, 176, 102, 255));
                    DrawTextCentered(p, "盤", bx0, by0, 22, 12, Game2DKit.Ivory);
                }
                else if (own) p.TextR("持", r.x + r.width - 8, ty, Game2DKit.Ink);
                else if (unknown) p.TextR("実績", r.x + r.width - 6, ty, TxtFaint);
                else
                {
                    p.TextR(d.cost.ToString(), r.x + r.width - 18, ty, st.tokens >= d.cost ? Game2DKit.Gold : Game2DKit.Red);
                    Token(p, r.x + r.width - 16, r.y + (RowH - 10) / 2);
                }
            }
            DrawIronScrollBar(p, ScrollX, ScrollY, ScrollW, ScrollH, _top, ShelfRows, _list.Count);

            // ── 6) 右下: 診断スレート詳細モニタ (3 行折り返し無欠損表示・横幅 280px) ──
            var s2 = Selected;
            if (s2 == null)
            {
                p.Rect(DetX + 1, DetY + 1, 2, DetH - 2, Ir5);
                DrawDetailWrapped(p, "棚からパネルを選ぶと、 盤の上に影が出る。 R・右クリックで回す・クリック・Enter で置く。 閉じたマスを押すと開ける。", DetX + 7, DetY + 4, DetWrapW, DetH - 6, TxtDim);
            }
            else if (Unknown(s2))
            {
                p.Rect(DetX + 1, DetY + 1, 2, DetH - 2, Ir5);
                DrawDetailWrapped(p, "？？？ ― 実績〈" + (MetaProgression.Achievements.AchievementCatalog.Get(s2.achievement)?.displayName ?? s2.achievement) + "〉で手に入る。", DetX + 7, DetY + 4, DetWrapW, DetH - 6, TxtDim);
            }
            else
            {
                var acc2 = AccentOf(s2);
                p.Rect(DetX + 1, DetY + 1, 2, DetH - 2, acc2);
                Icon(p, s2, DetX + 7, DetY, LcdTintOf(s2, acc2), false);
                string shp = ShapeName(s2.shape);
                int shpW = Game2DKit.TextWidth(shp);
                p.Text(Game2DJpFont.Clip(s2.name, DetW - 36 - shpW), DetX + 26, DetY + 2, Game2DKit.Ivory);
                p.TextR(shp, DetX + DetW - 6, DetY + 2, acc2);
                p.Rect(DetX + 7, DetY + 15, DetW - 13, 1, Br1);
                p.Rect(DetX + 7, DetY + 16, DetW - 13, 1, Sl0);
                DrawDetailWrapped(p, Game2DMetaPanel.Describe(s2), DetX + 7, DetY + 17, DetWrapW, 36, Game2DKit.Ivory);
            }

            // ── 7) 右下端: 4 ハードウェアスイッチ + 常設 1 行操作ヒント ──
            string[] labels = { KeyGlyph.R + " 回す", "置く", "外す", "買う" };
            int bx = BtnX0;
            for (int i = 0; i < 4; i++)
            {
                int bw = BtnWidths[i];
                _btnR[i] = new RectInt(bx, BtnY, bw, BtnH);
                bool on = ButtonOn(i);
                BtnStyle style = !on ? BtnStyle.Off : (i == 3 ? BtnStyle.Primary : BtnStyle.Normal);
                DrawHardwareBtn(p, bx, BtnY, bw, BtnH, style, rivet: true, hover: on && i == _hoverBtn);
                if (i == 3 && on && s2 != null)
                    DrawBuyLabelCrisp(p, bx, BtnY, bw, BtnH, s2.cost);
                else if (on)
                    DrawShadowTextC(p, labels[i], bx, BtnY, bw, BtnH, Game2DKit.Ivory);
                else
                    DrawTextCentered(p, labels[i], bx, BtnY, bw, BtnH, TxtBtnOff);
                bx += bw + BtnGap;
            }
            Game2DJpFont.Draw(p, Game2DJpFont.Clip(ControlHint, HintMaxW), HintX, HintY, TxtHint);
            DrawFx(p);
            return hasLiveLcd;
        }

        // ── 手応え: マスを開ける (白く光り、 錠が左右に割れて落ち、 金色の枠が広がる)・パネルを買う (行が白から金に光る)・
        //    盤へはめる (置いたマスが白く光り、 四隅の印が締まる)。 通貨は減っている間だけ赤い。 1 コマ = FxTick 秒・FxLen コマで終わる ──
        private enum Fx { None, Open, Buy, Place }
        private const float FxTick = 0.04f; private const int FxLen = 24;
        private Fx _fx; private float _fxT0; private int _fxSeen = -1, _fxCell, _fxRow, _fxTokens, _fxSpent; private int[] _fxCells; private bool _fxChanged;
        private int FxT => Mathf.FloorToInt((Time.unscaledTime - _fxT0) / FxTick);
        private void StartFx(Fx k, int tokensBefore) { _fx = k; _fxT0 = Time.unscaledTime; _fxSeen = -1; _fxTokens = tokensBefore; _fxSpent = tokensBefore - (St?.tokens ?? tokensBefore); }
        /// <summary>演出の間は 1 コマごとに描き直す。</summary>
        private bool FxStep()
        {
            if (_fx == Fx.None) return false;
            int t = FxT; if (t >= FxLen) { _fx = Fx.None; return true; }
            if (t == _fxSeen) return false;
            _fxSeen = t; return true;
        }

        // ── 持ち上げ状態＋ピボット固定回転イージング (EaseOutBack 0.20s) + 内蔵液晶の走査線ノイズ再描画 ──
        private const float RotAnimDur = 0.20f, RotFrameStep = 0.016f;
        private bool _holdActive, _rotAnimOn;
        private float _holdX, _holdY;
        private float _rotAnimT0 = -10f, _rotAnimLastDraw = -10f;
        private float _rotStartAngle;
        private float _debugRotU = -1f;

        private const float LcdTick = 0.036f;
        private const int LcdNoiseLen = 7;
        private float _ghostNoiseT0 = -10f, _placedNoiseT0 = -10f;
        private int _ghostNoiseSeen = -1, _placedNoiseSeen = -1, _debugGhostNoiseTick = -1;
        private uint _ghostNoiseSeed = 1u, _placedNoiseSeed = 101u;
        private string _placedNoiseId;

        private static Vector2 ChipPivotWorld(string shape, int rot, int row, int col)
        {
            var piv = MetaBoardArt.ChipPivotLocal(shape, rot);
            return new Vector2(CellX + col * Pitch + piv.x, CellY + row * Pitch + piv.y);
        }

        /// <summary>持ち上げ中のピボット座標 (wx, wy) に最も近い 3×3 ソケット配置 (_ar, _ac) を選ぶ。</summary>
        private void SnapAnchorToPivot(string shape, int rot, float wx, float wy)
        {
            var cells = MetaBoard.Rotated(shape, rot);
            int maxR = 0, maxC = 0;
            foreach (var c in cells) { if (c.r > maxR) maxR = c.r; if (c.c > maxC) maxC = c.c; }
            int bestR = 0, bestC = 0;
            float bestD2 = float.MaxValue;
            for (int r = 0; r <= MetaBoard.Size - 1 - maxR; r++)
                for (int c = 0; c <= MetaBoard.Size - 1 - maxC; c++)
                {
                    var pw = ChipPivotWorld(shape, rot, r, c);
                    float d2 = (pw.x - wx) * (pw.x - wx) + (pw.y - wy) * (pw.y - wy);
                    if (d2 < bestD2) { bestD2 = d2; bestR = r; bestC = c; }
                }
            _ar = bestR; _ac = bestC;
        }

        private static float EaseOutBack(float u)
        {
            const float s = 1.20f;
            float f = u - 1f;
            return 1f + (s + 1f) * f * f * f + s * f * f;
        }

        private bool TryEvalRotAnim(out float relAngleDeg, out float liftPx, out int noiseFrame)
        {
            relAngleDeg = liftPx = 0f; noiseFrame = 0;
            if (!_rotAnimOn && _debugRotU < 0f) return false;
            float u = _debugRotU >= 0f ? Mathf.Clamp01(_debugRotU) : (Time.unscaledTime - _rotAnimT0) / RotAnimDur;
            if (_debugRotU < 0f && u >= 1f) return false;
            float eRot = EaseOutBack(u);
            relAngleDeg = _rotStartAngle * (1f - eRot);
            liftPx = 2.0f + 1.5f * Mathf.Sin(Mathf.PI * u);
            noiseFrame = Mathf.FloorToInt(u * 10f);
            return true;
        }

        private void StartGhostNoise(int startTick = 0)
        {
            _debugGhostNoiseTick = -1;
            _ghostNoiseT0 = Time.unscaledTime - startTick * LcdTick;
            _ghostNoiseSeen = -1;
            _ghostNoiseSeed++;
        }

        private void StartPlacedNoise(string id)
        {
            _placedNoiseId = id;
            _placedNoiseT0 = Time.unscaledTime;
            _placedNoiseSeen = -1;
            _placedNoiseSeed++;
        }

        private int GhostNoiseTick()
        {
            if (_debugGhostNoiseTick >= 0) return _debugGhostNoiseTick;
            if (_ghostNoiseT0 < 0f) return -1;
            int t = Mathf.FloorToInt((Time.unscaledTime - _ghostNoiseT0) / LcdTick);
            return t >= 0 && t < LcdNoiseLen ? t : -1;
        }

        private int PlacedNoiseTick()
        {
            if (string.IsNullOrEmpty(_placedNoiseId) || _placedNoiseT0 < 0f) return -1;
            int t = Mathf.FloorToInt((Time.unscaledTime - _placedNoiseT0) / LcdTick);
            return t >= 0 && t < LcdNoiseLen ? t : -1;
        }

        private bool LcdStep()
        {
            bool dirty = false;
            if (_rotAnimOn)
            {
                float now = Time.unscaledTime;
                if (now - _rotAnimT0 >= RotAnimDur)
                {
                    _rotAnimOn = false;
                    // 回転着地の瞬間に走査線リフレッシュビーム (Tick 2) へ接続し、正立アイコンを浮かび上がらせる
                    StartGhostNoise(startTick: 2);
                    dirty = true;
                }
                else if (now - _rotAnimLastDraw >= RotFrameStep)
                {
                    _rotAnimLastDraw = now;
                    dirty = true;
                }
            }
            if (_ghostNoiseT0 >= 0f)
            {
                int t = Mathf.FloorToInt((Time.unscaledTime - _ghostNoiseT0) / LcdTick);
                if (t >= LcdNoiseLen) { _ghostNoiseT0 = -10f; _ghostNoiseSeen = -1; dirty = true; }
                else if (t != _ghostNoiseSeen) { _ghostNoiseSeen = t; dirty = true; }
            }
            if (_placedNoiseT0 >= 0f)
            {
                int t = Mathf.FloorToInt((Time.unscaledTime - _placedNoiseT0) / LcdTick);
                if (t >= LcdNoiseLen) { _placedNoiseT0 = -10f; _placedNoiseSeen = -1; _placedNoiseId = null; dirty = true; }
                else if (t != _placedNoiseSeen) { _placedNoiseSeen = t; dirty = true; }
            }
            if (_insertAnimOn)
            {
                float now = Time.unscaledTime;
                float dur = _insertHeavy ? InsertAnimDurHeavy : InsertAnimDurStd;
                if (now - _insertT0 >= dur)
                {
                    _insertAnimOn = false;
                    _insertPanelId = null;
                    dirty = true;
                }
                else if (now - _insertLastDraw >= InsertFrameStep)
                {
                    _insertLastDraw = now;
                    dirty = true;
                }
            }
            return dirty;
        }

        // ── 案A 差し込み演出 (メカニカル圧入＋盤面沈み＋chip_panel溝バス通電＋高圧アーク＋チップ色パーティクル＋液晶スキャンブート) ──
        private struct PinPt { public int x, y, nx, ny; }
        private struct BusPx { public byte x, y; public short dist; }
        private struct InsertSpark { public float x0, y0, vx, vy, life, delay; public byte tier; }
        private struct InsertArc { public float t0, dur; public Vector2Int[] pts; }

        private const float InsertPressDur = 0.08f, InsertAnimDurStd = 0.42f, InsertAnimDurHeavy = 0.62f, InsertFrameStep = 0.016f;
        private static readonly int[] BusLines = { 14, 49, 81, 115 };
        private static readonly Vector2Int[] CornerNodes = { new Vector2Int(14, 14), new Vector2Int(115, 14), new Vector2Int(14, 115), new Vector2Int(115, 115) };

        private bool _insertAnimOn, _insertHeavy;
        private float _insertT0 = -10f, _insertLastDraw = -10f;
        private string _insertPanelId;
        private int _insertStartOx, _insertStartOy, _insertTargetOx, _insertTargetOy, _insertCellCount;
        private Color32 _insertAccent, _insertVivid;
        private uint _insertSeed = 1u;
        private readonly List<PinPt> _insertPins = new List<PinPt>(64);
        private readonly List<BusPx> _insertBus = new List<BusPx>(820);
        private readonly bool[] _insertBusMask = new bool[PlateS * PlateS];
        private readonly int[] _insertCornerDist = new int[4];
        private readonly List<InsertSpark> _insertSparks = new List<InsertSpark>(64);
        private readonly List<InsertArc> _insertArcs = new List<InsertArc>(16);

        private static uint NextRng(ref uint s) { s ^= s << 13; s ^= s >> 17; s ^= s << 5; return s; }
        private static float RngF(ref uint s, float lo, float hi) => lo + (NextRng(ref s) & 0xFFFFu) / 65535f * (hi - lo);

        private void StartInsertAnim(BoardPlacement pl, BoardPanelDef d, int startOx, int startOy)
        {
            if (pl == null || d == null) return;
            var rotCells = MetaBoard.Rotated(d.shape, pl.rot);
            if (rotCells == null || rotCells.Length == 0) return;

            _insertAnimOn = true;
            _insertT0 = Time.unscaledTime;
            _insertLastDraw = _insertT0;
            _insertPanelId = d.id;
            _insertStartOx = startOx;
            _insertStartOy = startOy;
            _insertTargetOx = CellX + pl.col * Pitch;
            _insertTargetOy = CellY + pl.row * Pitch;
            _insertCellCount = rotCells.Length;
            _insertHeavy = _insertCellCount >= 4;
            _insertAccent = AccentOf(d);
            _insertVivid = Vivid(_insertAccent);
            _insertSeed = (_insertSeed * 1664525u) + 1013904223u;

            // 占有セル集合 (3×3)
            var occ = new bool[3, 3];
            for (int i = 0; i < rotCells.Length; i++)
            {
                int r = pl.row + rotCells[i].r, c = pl.col + rotCells[i].c;
                if (r >= 0 && r < 3 && c >= 0 && c < 3) occ[r, c] = true;
            }

            // 1) 外周ピン接点 (chip_panel ローカル 0..129)
            _insertPins.Clear();
            int[] pinOffs = { 4, 10, 15, 21 };
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++)
                {
                    if (!occ[r, c]) continue;
                    int cx0 = 20 + c * Pitch, cy0 = 20 + r * Pitch;
                    int cx1 = cx0 + CellS - 1, cy1 = cy0 + CellS - 1;
                    if (r == 0 || !occ[r - 1, c]) foreach (int o in pinOffs) _insertPins.Add(new PinPt { x = cx0 + o, y = cy0 - 1, nx = 0, ny = -1 });
                    if (r == 2 || !occ[r + 1, c]) foreach (int o in pinOffs) _insertPins.Add(new PinPt { x = cx0 + o, y = cy1 + 1, nx = 0, ny = 1 });
                    if (c == 0 || !occ[r, c - 1]) foreach (int o in pinOffs) _insertPins.Add(new PinPt { x = cx0 - 1, y = cy0 + o, nx = -1, ny = 0 });
                    if (c == 2 || !occ[r, c + 1]) foreach (int o in pinOffs) _insertPins.Add(new PinPt { x = cx1 + 1, y = cy0 + o, nx = 1, ny = 0 });
                }

            // 2) chip_panel 溝ネットワーク (x,y in {14,49,81,115}, 範囲 14..115) への BFS 距離場
            System.Array.Clear(_insertBusMask, 0, _insertBusMask.Length);
            var dist = new short[PlateS * PlateS];
            for (int i = 0; i < dist.Length; i++) dist[i] = -1;
            for (int k = 0; k < BusLines.Length; k++)
            {
                int bl = BusLines[k];
                for (int t = 14; t <= 115; t++)
                {
                    _insertBusMask[t * PlateS + bl] = true;
                    _insertBusMask[bl * PlateS + t] = true;
                }
            }
            var qx = new int[1024];
            var qy = new int[1024];
            int head = 0, tail = 0;
            void SeedBus(int bx, int by)
            {
                int idx = by * PlateS + bx;
                if (_insertBusMask[idx] && dist[idx] < 0) { dist[idx] = 0; qx[tail] = bx; qy[tail] = by; tail++; }
            }
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++)
                {
                    if (!occ[r, c]) continue;
                    int gx0 = BusLines[c], gx1 = BusLines[c + 1], gy0 = BusLines[r], gy1 = BusLines[r + 1];
                    for (int x = gx0; x <= gx1; x++)
                    {
                        if (r == 0 || !occ[r - 1, c]) SeedBus(x, gy0);
                        if (r == 2 || !occ[r + 1, c]) SeedBus(x, gy1);
                    }
                    for (int y = gy0; y <= gy1; y++)
                    {
                        if (c == 0 || !occ[r, c - 1]) SeedBus(gx0, y);
                        if (c == 2 || !occ[r, c + 1]) SeedBus(gx1, y);
                    }
                }
            int[] dxs = { 1, -1, 0, 0 }, dys = { 0, 0, 1, -1 };
            while (head < tail)
            {
                int x = qx[head], y = qy[head]; head++;
                short nd = (short)(dist[y * PlateS + x] + 1);
                for (int dir = 0; dir < 4; dir++)
                {
                    int nx = x + dxs[dir], ny = y + dys[dir];
                    if (nx < 14 || nx > 115 || ny < 14 || ny > 115) continue;
                    int nidx = ny * PlateS + nx;
                    if (_insertBusMask[nidx] && dist[nidx] < 0) { dist[nidx] = nd; qx[tail] = nx; qy[tail] = ny; tail++; }
                }
            }
            _insertBus.Clear();
            for (int y = 14; y <= 115; y++)
                for (int x = 14; x <= 115; x++)
                {
                    short d0 = dist[y * PlateS + x];
                    if (d0 >= 0) _insertBus.Add(new BusPx { x = (byte)x, y = (byte)y, dist = d0 });
                }
            for (int k = 0; k < 4; k++)
            {
                int d0 = dist[CornerNodes[k].y * PlateS + CornerNodes[k].x];
                _insertCornerDist[k] = d0 >= 0 ? d0 : 999;
            }

            // 3) チップ色クリスプ 1px/2px スパーク粒子
            _insertSparks.Clear();
            uint rng = _insertSeed ^ 0x9E3779B9u;
            int sparkCount = _insertCellCount >= 4 ? 38 : (_insertCellCount == 3 ? 18 : (_insertCellCount == 2 ? 12 : 7));
            if (_insertPins.Count > 0)
            {
                for (int i = 0; i < sparkCount; i++)
                {
                    var pp = _insertPins[(int)(NextRng(ref rng) % (uint)_insertPins.Count)];
                    float tx = -pp.ny, ty = pp.nx;
                    float spd = _insertHeavy ? RngF(ref rng, 32f, 82f) : RngF(ref rng, 22f, 52f);
                    float spread = RngF(ref rng, -0.68f, 0.68f);
                    float vx = (pp.nx + tx * spread) * spd;
                    float vy = (pp.ny + ty * spread) * spd - (_insertHeavy ? RngF(ref rng, 10f, 26f) : RngF(ref rng, 5f, 14f));
                    float life = _insertHeavy ? RngF(ref rng, 0.20f, 0.36f) : RngF(ref rng, 0.13f, 0.22f);
                    float delay = _insertHeavy ? RngF(ref rng, 0f, 0.045f) : RngF(ref rng, 0f, 0.015f);
                    byte tier = (byte)(_insertHeavy ? (i % 3 == 0 ? 2 : 1) : 0);
                    _insertSparks.Add(new InsertSpark { x0 = pp.x, y0 = pp.y, vx = vx, vy = vy, life = life, delay = delay, tier = tier });
                }
            }
            if (_insertHeavy)
            {
                int[] cdx = { -1, 1, -1, 1 }, cdy = { -1, -1, 1, 1 };
                for (int k = 0; k < 4; k++)
                {
                    float arrT = _insertCornerDist[k] / 360f;
                    float baseAng = Mathf.Atan2(cdy[k], cdx[k]);
                    for (int s = 0; s < 3; s++)
                    {
                        float ang = baseAng + RngF(ref rng, -0.9f, 0.9f);
                        float spd = RngF(ref rng, 26f, 54f);
                        _insertSparks.Add(new InsertSpark
                        {
                            x0 = CornerNodes[k].x, y0 = CornerNodes[k].y,
                            vx = Mathf.Cos(ang) * spd, vy = Mathf.Sin(ang) * spd - 8f,
                            life = RngF(ref rng, 0.16f, 0.26f), delay = arrT, tier = 1,
                        });
                    }
                }
            }

            // 4) 4 マス限定: ピン周辺の高圧 1px マイクロアーク
            _insertArcs.Clear();
            if (_insertHeavy && _insertPins.Count > 0)
            {
                for (int k = 0; k < 14; k++)
                {
                    var pp = _insertPins[(int)(NextRng(ref rng) % (uint)_insertPins.Count)];
                    float t0 = RngF(ref rng, 0f, 0.11f);
                    float dur = RngF(ref rng, 0.045f, 0.085f);
                    int len = 6 + (int)(NextRng(ref rng) % 6u);
                    float tx = -pp.ny, ty = pp.nx;
                    var pts = new Vector2Int[len + 1];
                    pts[0] = new Vector2Int(pp.x, pp.y);
                    float cx = pp.x, cy = pp.y;
                    for (int s = 1; s <= len; s++)
                    {
                        int jitter = (int)(NextRng(ref rng) % 3u) - 1;
                        cx += pp.nx + tx * jitter * 0.85f;
                        cy += pp.ny + ty * jitter * 0.85f;
                        pts[s] = new Vector2Int(Mathf.RoundToInt(cx), Mathf.RoundToInt(cy));
                    }
                    _insertArcs.Add(new InsertArc { t0 = t0, dur = dur, pts = pts });
                }
            }
        }

        private void EvalInsertBoardOffset(out int bdx, out int bdy)
        {
            bdx = 0; bdy = 0;
            if (!_insertAnimOn) return;
            float t = Time.unscaledTime - _insertT0;
            if (t < InsertPressDur) return;
            float dt = t - InsertPressDur;
            if (_insertHeavy)
            {
                if (dt < 0.032f) { bdy = 2; bdx = (((int)(dt * 120f)) & 1) == 0 ? -1 : 1; }
                else if (dt < 0.072f) { bdy = 1; }
            }
            else if (_insertCellCount == 3)
            {
                if (dt < 0.036f) bdy = 1;
            }
        }

        private void DrawInsertBus(KitPix p, int bdx, int bdy)
        {
            float t = Time.unscaledTime - _insertT0;
            if (t < InsertPressDur) return;
            float dt = t - InsertPressDur;
            float maxReach = _insertHeavy ? 140f : (_insertCellCount == 3 ? 56f : (_insertCellCount == 2 ? 36f : 18f));
            float speed = _insertHeavy ? 360f : (_insertCellCount >= 2 ? 240f : 170f);
            float head1 = dt * speed;
            float tailLen = _insertHeavy ? 32f : (_insertCellCount >= 2 ? 16f : 10f);
            float head2 = _insertHeavy ? (dt - 0.075f) * (speed * 0.90f) : -999f;
            float fadeAll = Mathf.Clamp01(1f - Mathf.Max(0f, dt - (_insertHeavy ? 0.30f : 0.16f)) / 0.18f);
            if (fadeAll <= 0.01f) return;

            var hotCol = MixC(_insertVivid, new Color32(255, 254, 245, 255), 0.72f);
            float hotTail = _insertHeavy ? 6f : 3f;
            float persistDur = _insertHeavy ? 0.18f : 0.09f;

            for (int i = 0; i < _insertBus.Count; i++)
            {
                var bp = _insertBus[i];
                if (bp.dist > maxReach) continue;
                float inten = 0f, hot = 0f;
                if (bp.dist <= head1 && head1 - bp.dist <= tailLen)
                {
                    float u = 1f - (head1 - bp.dist) / tailLen;
                    inten = Mathf.Max(inten, Mathf.Pow(u, 0.70f) * (1f - bp.dist / (maxReach * 1.18f)));
                    if (head1 - bp.dist <= hotTail) hot = Mathf.Max(hot, 1f - (head1 - bp.dist) / hotTail);
                }
                if (_insertHeavy && head2 > 0f && bp.dist <= head2 && head2 - bp.dist <= 22f)
                {
                    float u2 = 1f - (head2 - bp.dist) / 22f;
                    inten = Mathf.Max(inten, 0.78f * Mathf.Pow(u2, 0.80f) * (1f - bp.dist / (maxReach * 1.18f)));
                    if (head2 - bp.dist <= 3.5f) hot = Mathf.Max(hot, 0.70f * (1f - (head2 - bp.dist) / 3.5f));
                }
                if (bp.dist <= 2 && dt < persistDur)
                {
                    float g = 1f - dt / persistDur;
                    inten = Mathf.Max(inten, g * (_insertHeavy ? 1f : 0.72f));
                    if (dt < 0.05f) hot = Mathf.Max(hot, 1f - dt / 0.05f);
                }
                inten *= fadeAll;
                if (inten <= 0.04f) continue;

                int wx = PlateX + bp.x + bdx, wy = PlateY + bp.y + bdy;
                var col = MixC(_insertVivid, hotCol, Mathf.Clamp01(hot));
                AddC(p, wx, wy, col, Mathf.Min(1f, inten * (_insertHeavy ? 1.15f : 0.85f)));
                if (_insertHeavy && inten > 0.32f)
                {
                    float ha = inten * 0.28f;
                    int x = bp.x, y = bp.y;
                    if (x + 1 < PlateS && !_insertBusMask[y * PlateS + (x + 1)]) AddC(p, wx + 1, wy, _insertVivid, ha);
                    if (x - 1 >= 0 && !_insertBusMask[y * PlateS + (x - 1)]) AddC(p, wx - 1, wy, _insertVivid, ha);
                    if (y + 1 < PlateS && !_insertBusMask[(y + 1) * PlateS + x]) AddC(p, wx, wy + 1, _insertVivid, ha);
                    if (y - 1 >= 0 && !_insertBusMask[(y - 1) * PlateS + x]) AddC(p, wx, wy - 1, _insertVivid, ha);
                }
            }

            if (_insertHeavy)
            {
                for (int k = 0; k < 4; k++)
                {
                    int dn = _insertCornerDist[k];
                    float delta = head1 - dn;
                    if (delta < 0f || delta > 26f) continue;
                    float cf = (1f - delta / 26f) * fadeAll;
                    var ccol = MixC(_insertVivid, hotCol, cf * 0.75f);
                    int cx = PlateX + CornerNodes[k].x + bdx, cy = PlateY + CornerNodes[k].y + bdy;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                            AddC(p, cx + dx, cy + dy, ccol, cf * (dx == 0 && dy == 0 ? 1f : 0.52f));
                }
            }
        }

        private void DrawInsertChip(KitPix p, BoardPlacement pl, BoardPanelDef d, int bdx, int bdy, int glintTick)
        {
            float t = Time.unscaledTime - _insertT0;
            if (t < InsertPressDur)
            {
                // ガイド枠を表示しつつ、持ち上げ位置から水平整列→垂直圧入
                var cells = MetaBoard.CellsOf(pl);
                if (cells != null) DrawTargetSlots(p, cells, MixC(_insertAccent, Game2DKit.Ivory, 0.55f));
                float u = Mathf.Clamp01(t / InsertPressDur);
                int cx, cy;
                float lift;
                bool dimLcd;
                if (u < 0.38f)
                {
                    float uh = u / 0.38f;
                    float e = 1f - (1f - uh) * (1f - uh);
                    cx = Mathf.RoundToInt(Mathf.Lerp(_insertStartOx, _insertTargetOx, e));
                    float startLift = Mathf.Clamp(_insertTargetOy - _insertStartOy, 3f, 8f);
                    lift = Mathf.Lerp(startLift, 4f, e);
                    cy = Mathf.RoundToInt(_insertTargetOy - lift);
                    dimLcd = false;
                }
                else
                {
                    float uv = (u - 0.38f) / 0.62f;
                    float e = uv * uv;
                    cx = _insertTargetOx;
                    lift = 4f * (1f - e);
                    cy = Mathf.RoundToInt(_insertTargetOy - lift);
                    dimLcd = true;
                }
                int sdx = Mathf.Max(1, Mathf.RoundToInt(lift * 0.45f));
                int sdy = Mathf.Max(1, Mathf.RoundToInt(lift * 0.95f));
                DrawChipAt(p, d, pl.rot, cx, cy, _insertAccent, 1f, false, -1, 0u, lift > 0.5f, glintTick, insertBootU: -1f, insertRimBoost: 0f, insertDimLcd: dimLcd, shadowDx: sdx, shadowDy: sdy);
                return;
            }

            float dt = t - InsertPressDur;
            float bootDur = _insertHeavy ? 0.22f : 0.16f;
            float rimBoost = Mathf.Clamp01(1f - dt / (_insertHeavy ? 0.16f : 0.08f));
            int tx = _insertTargetOx + bdx, ty = _insertTargetOy + bdy;
            if (dt < 0.025f)
            {
                DrawChipAt(p, d, pl.rot, tx, ty, _insertAccent, 1f, false, -1, 0u, false, glintTick, insertBootU: -1f, insertRimBoost: 1f, insertDimLcd: true);
            }
            else if (dt < bootDur)
            {
                float bu = (dt - 0.025f) / (bootDur - 0.025f);
                DrawChipAt(p, d, pl.rot, tx, ty, _insertAccent, 1f, false, -1, 0u, false, glintTick, insertBootU: bu, insertRimBoost: rimBoost, insertDimLcd: false);
            }
            else
            {
                DrawChipAt(p, d, pl.rot, tx, ty, _insertAccent, 1f, false, -1, 0u, false, glintTick, insertBootU: -1f, insertRimBoost: rimBoost * 0.5f, insertDimLcd: false);
            }
        }

        private void DrawInsertImpactFx(KitPix p, int bdx, int bdy)
        {
            float t = Time.unscaledTime - _insertT0;
            if (t < InsertPressDur) return;
            float dt = t - InsertPressDur;
            const int cX0 = PlateX - 2, cX1 = PlateX + PlateS + 1, cY0 = PlateY - 2, cY1 = PlateY + PlateS + 2;
            var hotCol = MixC(_insertVivid, new Color32(255, 254, 246, 255), 0.72f);

            // 1) 外周ピン接点フラッシュ
            float pinDur = _insertHeavy ? 0.12f : 0.065f;
            if (dt < pinDur)
            {
                float pf = 1f - dt / pinDur;
                var pcol = MixC(_insertVivid, hotCol, pf);
                for (int i = 0; i < _insertPins.Count; i++)
                {
                    var pp = _insertPins[i];
                    int gx = PlateX + pp.x + bdx, gy = PlateY + pp.y + bdy;
                    if (gx >= cX0 && gx <= cX1 && gy >= cY0 && gy <= cY1)
                        AddC(p, gx, gy, pcol, pf * (_insertHeavy ? 1.05f : 0.75f));
                    if (_insertHeavy && pf > 0.40f)
                    {
                        int gx2 = gx + pp.nx, gy2 = gy + pp.ny;
                        if (gx2 >= cX0 && gx2 <= cX1 && gy2 >= cY0 && gy2 <= cY1)
                            AddC(p, gx2, gy2, _insertVivid, (pf - 0.40f) * 1.25f);
                    }
                }
            }

            // 2) 4 マス限定 高圧 1px マイクロアーク
            for (int i = 0; i < _insertArcs.Count; i++)
            {
                var arc = _insertArcs[i];
                if (dt < arc.t0 || dt > arc.t0 + arc.dur || arc.pts == null) continue;
                float af = 1f - (dt - arc.t0) / arc.dur;
                for (int k = 0; k < arc.pts.Length; k++)
                {
                    int gx = PlateX + arc.pts[k].x + bdx, gy = PlateY + arc.pts[k].y + bdy;
                    if (gx >= cX0 && gx <= cX1 && gy >= cY0 && gy <= cY1)
                    {
                        var acol = ((k & 1) == 0 && af > 0.35f) ? hotCol : _insertVivid;
                        Blend(p, gx, gy, acol, Mathf.Min(1f, 0.65f + af * 0.35f));
                    }
                }
            }

            // 3) チップ色クリスプ 1px/2px スパーク粒子
            float grav = _insertHeavy ? 85f : 60f;
            for (int i = 0; i < _insertSparks.Count; i++)
            {
                var sp = _insertSparks[i];
                float st = dt - sp.delay;
                if (st < 0f || st > sp.life) continue;
                float u = st / sp.life;
                if (u > 0.80f && (((int)(st * 90f)) & 1) == 0) continue;
                float drag = 1f - 0.38f * u;
                float fx = sp.x0 + sp.vx * st * drag;
                float fy = sp.y0 + sp.vy * st * drag + 0.5f * grav * st * st;
                int ix = PlateX + Mathf.RoundToInt(fx) + bdx;
                int iy = PlateY + Mathf.RoundToInt(fy) + bdy;

                Color32 headCol, tailCol;
                float sa;
                if (u < 0.22f)
                {
                    headCol = MixC(_insertVivid, new Color32(255, 254, 246, 255), 0.72f * (1f - u / 0.22f));
                    tailCol = _insertVivid;
                    sa = 1f;
                }
                else if (u < 0.70f)
                {
                    headCol = Brighten(_insertVivid, 1.12f);
                    tailCol = _insertVivid;
                    sa = 0.96f;
                }
                else
                {
                    headCol = _insertAccent;
                    tailCol = Darken(_insertAccent, 0.60f);
                    sa = Mathf.Clamp01(1f - (u - 0.70f) / 0.30f);
                }

                if (ix >= cX0 && ix <= cX1 && iy >= cY0 && iy <= cY1)
                    Blend(p, ix, iy, headCol, sa);

                if (sp.tier >= 1 && u < 0.68f)
                {
                    float vmag = Mathf.Max(1f, Mathf.Sqrt(sp.vx * sp.vx + sp.vy * sp.vy));
                    float ux = sp.vx / vmag, uy = sp.vy / vmag;
                    int tx1 = PlateX + Mathf.RoundToInt(fx - ux) + bdx, ty1 = PlateY + Mathf.RoundToInt(fy - uy) + bdy;
                    if (tx1 >= cX0 && tx1 <= cX1 && ty1 >= cY0 && ty1 <= cY1) Blend(p, tx1, ty1, tailCol, sa * 0.88f);
                    if (sp.tier == 2)
                    {
                        int tx2 = PlateX + Mathf.RoundToInt(fx - ux * 2f) + bdx, ty2 = PlateY + Mathf.RoundToInt(fy - uy * 2f) + bdy;
                        if (tx2 >= cX0 && tx2 <= cX1 && ty2 >= cY0 && ty2 <= cY1) Blend(p, tx2, ty2, tailCol, sa * 0.52f);
                    }
                }
                if (sp.tier == 2 && u < 0.45f)
                {
                    float ha = sa * 0.34f;
                    if (ix + 1 <= cX1 && ix + 1 >= cX0 && iy >= cY0 && iy <= cY1) AddC(p, ix + 1, iy, _insertVivid, ha);
                    if (ix - 1 >= cX0 && ix - 1 <= cX1 && iy >= cY0 && iy <= cY1) AddC(p, ix - 1, iy, _insertVivid, ha);
                    if (iy + 1 <= cY1 && iy + 1 >= cY0 && ix >= cX0 && ix <= cX1) AddC(p, ix, iy + 1, _insertVivid, ha);
                    if (iy - 1 >= cY0 && iy - 1 <= cY1 && ix >= cX0 && ix <= cX1) AddC(p, ix, iy - 1, _insertVivid, ha);
                }
            }
        }
        private static void Flash(KitPix p, RectInt r, Color32 c, float a) { for (int y = r.y; y < r.yMax; y++) for (int x = r.x; x < r.xMax; x++) Blend(p, x, y, c, a); }
        private static void Outline(KitPix p, RectInt r, Color32 c) { p.Rect(r.x, r.y, r.width, 1, c); p.Rect(r.x, r.yMax - 1, r.width, 1, c); p.Rect(r.x, r.y, 1, r.height, c); p.Rect(r.xMax - 1, r.y, 1, r.height, c); }
        private void DrawFx(KitPix p)
        {
            if (_fx == Fx.None) return; int t = FxT;
            if (_fx == Fx.Open)
            {
                var r = CellRect(_fxCell);
                if (t < 3) { Flash(p, r, Game2DKit.Ivory, 0.8f - 0.25f * t); return; }
                int n = t - 2; var lk = MetaBoardArt.Get("cell_locked");      // 錠の左右が割れて落ちる (盤の台の中だけ)
                if (lk != null)
                {
                    int ox = r.x + (r.width - lk.w) / 2, oy = r.y + (r.height - lk.h) / 2;
                    for (int j = 0; j < lk.h; j++) for (int i = 0; i < lk.w; i++)
                    {
                        var c = lk.px[j * lk.w + i]; if (c.a < 128) continue; bool left = i < lk.w / 2;
                        int x = ox + i + Mathf.RoundToInt((left ? -1.2f : 1.4f) * n), y = oy + j + Mathf.RoundToInt((left ? -2.5f : -2f) * n + 0.4f * n * (n + 1));
                        if (x >= PlateX && x < PlateX + PlateS && y >= PlateY && y < PlateY + PlateS) p.Set(x, y, new Color32(c.r, c.g, c.b, 255));
                    }
                }
                int g = (t - 3) * 3; if (g < 16) Outline(p, new RectInt(r.x - g, r.y - g, r.width + 2 * g, r.height + 2 * g), g < 9 ? Game2DKit.Gold : Game2DKit.Faint);
            }
            else if (_fx == Fx.Buy)
            {
                int k = _fxRow - _top; if (t < 4 && k >= 0 && k < ShelfRows) Flash(p, ShelfRow(k), t < 2 ? Game2DKit.Ivory : Game2DKit.Gold, 0.45f - 0.1f * t);
            }
            // Fx.Place の盤面演出は案A (DrawInsertBus / DrawInsertChip / DrawInsertImpactFx) へ統合済み
        }
        /// <summary>盤全体の BoardStats 全 18 項目 (0 以外) と稼働モジュール名を集める。</summary>
        private static void CollectBoardSummary(MetaProgressState st, List<string> parts, List<string> mods)
        {
            parts.Clear(); mods.Clear();
            if (st == null) return;
            var e = st.BoardEffects;
            if (e != null)
            {
                if (e.hp > 0) parts.Add("HP+" + e.hp);
                if (e.defense > 0) parts.Add("防御+" + e.defense);
                if (e.damagePct > 0) parts.Add("与ダメ+" + e.damagePct + "%");
                if (e.critPct > 0) parts.Add("会心+" + e.critPct + "%");
                if (e.chargeOpening > 0) parts.Add("開始充電+" + e.chargeOpening);
                if (e.blockTurn1 > 0) parts.Add("1Tブロック+" + e.blockTurn1);
                if (e.handTurn1 > 0) parts.Add("1T手札+" + e.handTurn1);
                if (e.freeRerolls > 0) parts.Add("無料振直+" + e.freeRerolls);
                if (e.saleSlots > 0) parts.Add("特売+" + e.saleSlots);
                if (e.gold > 0) parts.Add("開幕+" + e.gold + "G");
                if (e.skipCashPct > 0) parts.Add("見送換金+" + e.skipCashPct + "%");
                if (e.materialCutPct > 0) parts.Add("素材-" + e.materialCutPct + "%");
                if (e.restHealPct > 0) parts.Add("休憩回復+" + e.restHealPct + "%");
                if (e.outpostSupplyPct > 0) parts.Add("基地補給+" + e.outpostSupplyPct + "%");
                if (e.vision > 0) parts.Add("視界+" + e.vision);
                if (e.openerFights > 0) parts.Add(e.openerAtkCutPct > 0 ? "初戦" + e.openerFights + "回敵-" + e.openerAtkCutPct + "%" : "初戦" + e.openerFights + "回");
                if (e.farmOffer > 0) parts.Add("支給提示+" + e.farmOffer);
                if (e.lockHp > 0) parts.Add("ロックHP+" + e.lockHp);
            }
            foreach (var q in st.ValidPlacements) { var d = MetaBoard.Get(q.id); if (d?.Module != null) mods.Add(d.name); }
        }

        /// <summary>トークン単位で幅 maxW に収まるよう行詰めする (項目の途中で不自然に折り返さない)。</summary>
        private static void PackSummaryTokens(List<string> tokens, string sep, int maxW, List<string> dst)
        {
            string cur = "";
            foreach (var tok in tokens)
            {
                if (string.IsNullOrEmpty(tok)) continue;
                if (cur.Length == 0) cur = tok;
                else if (Game2DJpFont.Width(cur + sep + tok) <= maxW) cur += sep + tok;
                else { dst.Add(cur); cur = tok; }
            }
            if (cur.Length > 0) dst.Add(cur);
        }

        /// <summary>盤左下ボックス (SumX, SumY, SumW, 下端 SumBottom) の領域内に収まるよう全効果合計を描画する。</summary>
        private static void DrawBoardSummary(KitPix p, MetaProgressState st, Color32 col)
        {
            var parts = new List<string>();
            var mods = new List<string>();
            CollectBoardSummary(st, parts, mods);
            var lines = new List<string>();
            if (parts.Count == 0 && mods.Count == 0) lines.Add("効果なし");
            else
            {
                if (parts.Count > 0) PackSummaryTokens(parts, " ", SumW, lines);
                if (mods.Count > 0) PackSummaryTokens(mods, "・", SumW, lines);
            }
            int sumH = SumBottom - SumY;      // 256 - 214 = 42 dot (左下真鍮金具に干渉しないスレート窓内)
            int fontH = Game2DJpFont.Cell, pitch = Game2DJpFont.LineH;
            if (lines.Count > 1 && (lines.Count - 1) * pitch + fontH > sumH)
                pitch = Mathf.Max(fontH, (sumH - fontH) / (lines.Count - 1));
            int maxLines = Mathf.Max(1, (sumH - fontH) / pitch + 1);
            int nl = Mathf.Min(lines.Count, maxLines);
            for (int i = 0; i < nl; i++)
            {
                string s = i == nl - 1 && lines.Count > nl ? Game2DJpFont.Clip(lines[i] + "…", SumW) : Game2DJpFont.Clip(lines[i], SumW);
                Game2DJpFont.Draw(p, s, SumX, SumY + i * pitch, col);
            }
        }

        /// <summary>盤の下の効果の行 (はめる前の文を覚えて、 変わったかを見る)。</summary>
        private string SumText()
        {
            var st = St; if (st == null) return "";
            var parts = new List<string>(); var mods = new List<string>();
            CollectBoardSummary(st, parts, mods);
            return string.Join("|", parts) + "||" + string.Join("|", mods);
        }

        /// <summary>詳細領域 (maxH) に収まるよう全行を描画する (行間設定が大きい場合は行送りを詰めて 3 行まで無欠損表示し、それでも収まらない場合のみ末尾に「…」を付ける)。</summary>
        private static void DrawDetailWrapped(KitPix p, string text, int x, int y, int maxW, int maxH, Color32 col)
        {
            if (string.IsNullOrEmpty(text) || maxH < Game2DJpFont.Cell) return;
            var lines = Game2DJpFont.Lines(text, maxW);
            if (lines.Count == 0) return;
            int fontH = Game2DJpFont.Cell;
            int pitch = Game2DJpFont.LineH;
            if (lines.Count > 1 && (lines.Count - 1) * pitch + fontH > maxH)
                pitch = Mathf.Max(fontH, (maxH - fontH) / (lines.Count - 1));
            int maxLines = Mathf.Max(1, (maxH - fontH) / pitch + 1);
            int nl = Mathf.Min(lines.Count, maxLines);
            for (int i = 0; i < nl; i++)
            {
                string s = i == nl - 1 && lines.Count > nl ? Game2DJpFont.Clip(lines[i] + "…", maxW) : lines[i];
                Game2DJpFont.Draw(p, s, x, y + i * pitch, col);
            }
        }

        private static void DimCanvas(KitPix p, float mul)
        {
            var arr = p.px;
            for (int i = 0; i < arr.Length; i++)
            {
                var c = arr[i];
                if (c.a == 0) continue;
                arr[i] = new Color32((byte)(c.r * mul), (byte)(c.g * mul), (byte)(c.b * mul), c.a);
            }
        }

        public void DrawOverlay(KitPix p)
        {
            if (_confirmCell < 0 || St == null) return;
            int cost = MetaBoard.OpenCost(St.boardOpenMask, _confirmCell);
            if (cost < 0) return;
            DimCanvas(p, 0.45f);
            const int boxW = 192, boxH = 68, cBtnW = 78, cBtnH = 20, cBtnGap = 8;
            var box = new RectInt((p.w - boxW) / 2, (p.h - boxH) / 2, boxW, boxH);
            p.Rect(box.x + 2, box.y + 2, box.width, box.height, Ir0);
            p.Box(box.x, box.y, box.width, box.height, Ir4, Ir0);
            p.Rect(box.x + 1, box.y + 1, box.width - 2, 1, Br3);
            p.Rect(box.x + 1, box.y + 1, 1, box.height - 2, Br3);
            p.Rect(box.x + 1, box.y + box.height - 2, box.width - 2, 1, Br0);
            p.Rect(box.x + box.width - 2, box.y + 1, 1, box.height - 2, Br0);
            p.Box(box.x + 4, box.y + 4, box.width - 8, 26, Sl1, Ir0);
            p.Set(box.x + 2, box.y + 2, Br4);
            p.Set(box.x + box.width - 3, box.y + 2, Br4);
            p.Set(box.x + 2, box.y + box.height - 3, Br4);
            p.Set(box.x + box.width - 3, box.y + box.height - 3, Br4);

            string q = "開けますか？ " + cost;
            int qw = Game2DKit.TextWidth(q);
            int qx = box.x + (box.width - qw - 13) / 2;
            DrawShadowText(p, q, qx, box.y + 11, Game2DKit.Ivory);
            TokenOutlined(p, qx + qw + 1, box.y + 12);

            bool afford = St.tokens >= cost;
            int btnX0 = box.x + (box.width - (cBtnW * 2 + cBtnGap)) / 2;
            for (int i = 0; i < 2; i++)
            {
                _confirmR[i] = new RectInt(btnX0 + i * (cBtnW + cBtnGap), box.y + 38, cBtnW, cBtnH);
                bool on = i == 1 || afford;
                BtnStyle style = !on ? BtnStyle.Off : (i == 0 ? BtnStyle.Primary : BtnStyle.Normal);
                DrawHardwareBtn(p, _confirmR[i].x, _confirmR[i].y, cBtnW, cBtnH, style, rivet: true, hover: on && i == _confirmHover);
                string lbl = i == 0 ? (afford ? "開ける" : "足りない") : "やめる";
                if (on) DrawShadowTextC(p, lbl, _confirmR[i].x, _confirmR[i].y, cBtnW, cBtnH, Game2DKit.Ivory);
                else DrawTextCentered(p, lbl, _confirmR[i].x, _confirmR[i].y, cBtnW, cBtnH, TxtBtnOff);
            }
        }

        /// <summary>ステータス見開き本（閲覧専用）向けに、ラン固定の <see cref="MetaBoardSnapshot"/> をタイトル整備盤と同一の実体チップ＋液晶で 130×130 描画する。</summary>
        internal static bool DrawSnapshotBoard(KitPix p, int plateX, int plateY, MetaBoardSnapshot snap, string selectedPanelId, int glintTick)
        {
            int openMask = snap != null ? snap.OpenMask : 0;
            var panelArt = MetaBoardArt.Get("chip_panel", false);
            if (panelArt != null) Blit(p, panelArt, plateX, plateY);
            else p.NineSlice(MetaBoardArt.Get("board_plate", false), 18, Game2DKit.Off, plateX, plateY, PlateS, PlateS);

            int cx0 = plateX + 20, cy0 = plateY + 20;
            for (int c = 0; c < MetaBoard.Cells; c++)
            {
                var r = new RectInt(cx0 + (c % 3) * Pitch, cy0 + (c / 3) * Pitch, CellS, CellS);
                bool open = (openMask & (1 << c)) != 0;
                if (!open)
                {
                    p.Rect(r.x + 2, r.y + 2, r.width - 4, r.height - 4, new Color32(0x1c, 0x1a, 0x18, 255));
                    for (int hy = r.y + 3; hy < r.yMax - 3; hy += 3)
                        p.Rect(r.x + 3, hy, r.width - 6, 1, new Color32(0x12, 0x11, 0x10, 255));
                    Center(p, MetaBoardArt.Get("cell_locked"), r);
                }
                else if (panelArt == null)
                {
                    Center(p, MetaBoardArt.Get("cell_empty"), r);
                }
            }

            if (snap == null || snap.ValidPlacements == null || snap.ValidPlacements.Count == 0) return false;
            int clipX0 = plateX, clipX1 = plateX + PlateS - 1, clipY0 = plateY, clipY1 = plateY + PlateS - 1;
            bool hasLcd = false;
            foreach (var q in snap.ValidPlacements)
            {
                if (q == null) continue;
                var d = MetaBoard.Get(q.id);
                if (d == null) continue;
                bool isSel = !string.IsNullOrEmpty(selectedPanelId) && q.id == selectedPanelId;
                DrawChipAt(p, d, q.rot, cx0 + q.col * Pitch, cy0 + q.row * Pitch,
                    AccentOf(d), 1f, false, -1, 0u, false, glintTick,
                    insertBootU: -1f, insertRimBoost: isSel ? 0.55f : 0f, insertDimLcd: false,
                    clipX0: clipX0, clipX1: clipX1, clipY0: clipY0, clipY1: clipY1);
                hasLcd = true;
            }
            return hasLcd;
        }

        /// <summary>閲覧専用スナップショット盤 (plateX, plateY, 130×130) 上のクリック・ホバー位置にあるパネル id を返す。</summary>
        internal static string HitTestSnapshotBoard(int plateX, int plateY, MetaBoardSnapshot snap, Vector2 local)
        {
            if (snap == null || snap.ValidPlacements == null) return null;
            int cx0 = plateX + 20, cy0 = plateY + 20;
            for (int c = 0; c < MetaBoard.Cells; c++)
            {
                int rx = cx0 + (c % 3) * Pitch, ry = cy0 + (c / 3) * Pitch;
                if (local.x >= rx && local.x < rx + CellS && local.y >= ry && local.y < ry + CellS)
                {
                    foreach (var q in snap.ValidPlacements)
                        if (q != null && System.Array.IndexOf(MetaBoard.CellsOf(q), c) >= 0) return q.id;
                    return null;
                }
            }
            return null;
        }

        /// <summary>スナップショットの BoardStats から 0 以外の全補正トークンを収集する (見開き本 整備盤頁共用)。</summary>
        internal static void CollectSnapshotStats(BoardStats e, List<string> parts)
        {
            parts.Clear();
            if (e == null) return;
            if (e.hp > 0) parts.Add("HP+" + e.hp);
            if (e.defense > 0) parts.Add("防+" + e.defense);
            if (e.damagePct > 0) parts.Add("与ダメ+" + e.damagePct + "%");
            if (e.critPct > 0) parts.Add("会心+" + e.critPct + "%");
            if (e.chargeOpening > 0) parts.Add("充電+" + e.chargeOpening);
            if (e.blockTurn1 > 0) parts.Add("1T盾+" + e.blockTurn1);
            if (e.handTurn1 > 0) parts.Add("1T札+" + e.handTurn1);
            if (e.freeRerolls > 0) parts.Add("振直+" + e.freeRerolls);
            if (e.saleSlots > 0) parts.Add("特売+" + e.saleSlots);
            if (e.gold > 0) parts.Add("+" + e.gold + "G");
            if (e.skipCashPct > 0) parts.Add("換金+" + e.skipCashPct + "%");
            if (e.materialCutPct > 0) parts.Add("素材-" + e.materialCutPct + "%");
            if (e.restHealPct > 0) parts.Add("休憩+" + e.restHealPct + "%");
            if (e.outpostSupplyPct > 0) parts.Add("補給+" + e.outpostSupplyPct + "%");
            if (e.vision > 0) parts.Add("視界+" + e.vision);
            if (e.openerFights > 0) parts.Add(e.openerAtkCutPct > 0 ? "初戦敵-" + e.openerAtkCutPct + "%" : "初戦" + e.openerFights);
            if (e.farmOffer > 0) parts.Add("支給+" + e.farmOffer);
            if (e.lockHp > 0) parts.Add("ロックHP+" + e.lockHp);
        }

        internal static string ShapeLabel(string shape) => ShapeName(shape);

        private static string ShapeName(string shape) => shape switch
        {
            "1" => "1 マス", "I2" => "2 マス", "I3" => "3 マス (I)", "L3" => "3 マス (L)", "T" => "4 マス (T)", "O" => "4 マス (2×2)", "S" => "4 マス (S)", "Z" => "4 マス (Z)", _ => shape,
        };

        /// <summary>パネルの 1 bit アイコン (16×16・Resources/Game2D/MetaBoard/icons/&lt;id&gt;) を col で打つ。 outline = 面の上で読めるよう暗い縁を 1 dot 付ける。</summary>
        private static void Icon(KitPix p, BoardPanelDef d, int x, int y, Color32 col, bool outline)
        {
            var s = MetaBoardArt.Get("icons/" + d.id, false); if (s == null) return;
            bool On(int ix, int iy) => ix >= 0 && iy >= 0 && ix < s.w && iy < s.h && s.px[iy * s.w + ix].a >= 128;
            if (outline)
                for (int iy = -1; iy <= s.h; iy++) for (int ix = -1; ix <= s.w; ix++)
                    if (!On(ix, iy) && (On(ix - 1, iy) || On(ix + 1, iy) || On(ix, iy - 1) || On(ix, iy + 1))) p.Set(x + ix, y + iy, Game2DKit.Dark);
            for (int iy = 0; iy < s.h; iy++) for (int ix = 0; ix < s.w; ix++) if (On(ix, iy)) p.Set(x + ix, y + iy, col);
        }

        /// <summary>形の真ん中 (画面の dot)。 マスの中心の平均が形の外 (どのマスにも溝にも乗らない) に落ちたら、 そこに一番近いマスの中心。</summary>
        private static Vector2Int ShapeMid(int[] cells)
        {
            float mr = 0, mc = 0; foreach (int c in cells) { mr += c / 3; mc += c % 3; } mr /= cells.Length; mc /= cells.Length;
            var pt = new Vector2Int(CellX + Mathf.RoundToInt(mc * Pitch) + CellS / 2, CellY + Mathf.RoundToInt(mr * Pitch) + CellS / 2);
            int best = cells[0]; float bd = float.MaxValue;
            foreach (int c in cells)
            {
                var r = CellRect(c);
                if (pt.x >= r.x - Gap && pt.x < r.xMax + Gap && pt.y >= r.y - Gap && pt.y < r.yMax + Gap) return pt;
                float dd = (c / 3 - mr) * (c / 3 - mr) + (c % 3 - mc) * (c % 3 - mc); if (dd < bd) { bd = dd; best = c; }
            }
            var b = CellRect(best); return new Vector2Int(b.x + CellS / 2, b.y + CellS / 2);
        }

        /// <summary>棚の形の小さな絵 (1 マス 6 dot (暗い縁つき) + 隙間 1)。 hollow = 未解禁 (縁だけ)。</summary>
        private static void MiniShape(KitPix p, BoardPanelDef d, int x, int y, Color32 col, bool hollow)
        {
            var cells = MetaBoard.Rotated(d.shape, 0);
            int hr = 0; foreach (var c in cells) hr = Mathf.Max(hr, c.r);
            int oy = y + (2 - (hr + 1)) * 3;      // 1 段の形は縦の真ん中へ
            foreach (var c in cells)
            {
                int cx = x + c.c * 7, cy = oy + c.r * 7;
                if (hollow) p.Box(cx, cy, 6, 6, Game2DKit.Dark, Game2DKit.Faint); else p.Box(cx, cy, 6, 6, col, Game2DKit.Dark);
            }
        }

        private static Color32 Darken(Color32 c, float k) => new Color32((byte)(c.r * k), (byte)(c.g * k), (byte)(c.b * k), 255);
        private static Color32 Brighten(Color32 c, float k) => new Color32((byte)Mathf.Min(255, c.r * k), (byte)Mathf.Min(255, c.g * k), (byte)Mathf.Min(255, c.b * k), 255);

        private RectInt ShelfRow(int k) => new RectInt(ShelfX, ShelfY + k * RowPitch, ShelfW, RowH);

        private bool ButtonOn(int i)
        {
            var st = St; var d = Selected; if (st == null || d == null) return false;
            bool own = st.OwnsPanel(d.id);
            switch (i)
            {
                case 0: return own;
                case 1: return own && GhostFitsSomewhere();
                case 2: return st.ValidPlacements.Exists(q => q.id == d.id);
                case 3: return !own && !d.FromAchievement && st.tokens >= d.cost;
                default: return false;
            }
        }

        /// <summary>[置く] を押せるか: 影が今の場所に置ける (影を盤に出していなければ、 どこかに置ける所がある)。</summary>
        private bool GhostFitsSomewhere()
        {
            if (_ghostOn && GhostFits()) return true;
            int keepR = _ar, keepC = _ac;
            for (_ar = 0; _ar < 3; _ar++) for (_ac = 0; _ac < 3; _ac++) if (GhostFits()) { _ar = keepR; _ac = keepC; return true; }
            _ar = keepR; _ac = keepC; return false;
        }

        // ── 操作 ──

        private void Select(int i)
        {
            if (i == _sel) return;
            _sel = i; _rot = 0; _rotAnimOn = false; _holdActive = false; ClampAnchor();
            StartGhostNoise(startTick: 2);
            Game2DSfx.Play("ui_click");
        }

        private void Rotate()
        {
            var sel = Selected;
            if (sel == null || Unknown(sel)) return;
            if (!_holdActive)
            {
                var pw = ChipPivotWorld(sel.shape, _rot, _ar, _ac);
                _holdX = pw.x; _holdY = pw.y; _holdActive = true;
            }
            float startAng = -90f;
            if (_rotAnimOn && TryEvalRotAnim(out float curAng, out _, out _))
                startAng = curAng - 90f;
            // ピボット座標 (_holdX, _holdY) は一切動かさず、持ち上げたその場で純粋に 90° 回転する
            _rot = (_rot + 1) % 4;
            SnapAnchorToPivot(sel.shape, _rot, _holdX, _holdY);
            _ghostOn = true;
            _rotStartAngle = startAng;
            _rotAnimT0 = Time.unscaledTime;
            _rotAnimLastDraw = _rotAnimT0;
            _rotAnimOn = true;
            _debugRotU = -1f;
            _ghostNoiseT0 = -10f;
            _ghostNoiseSeed++;
            Game2DSfx.Play("ui_hover", 0.7f);
        }

        private void Place(bool searchIfBad = false)
        {
            var g = Ghost; if (g == null) return;
            if (!_ghostOn || (searchIfBad && !GhostFits()))
            {   // 影を出していない時は、 置ける最初の所へ (盤の左上から)
                for (int r = 0; r < 3; r++) for (int c = 0; c < 3; c++) { _ar = r; _ac = c; ClampAnchor(); if (GhostFits()) goto found; }
                Game2DSfx.Play("ui_error"); return;
                found: g = Ghost;
            }
            string sumBefore = SumText();
            var d = MetaBoard.Get(g.id);
            int startOx = CellX + g.col * Pitch;
            int startOy = CellY + g.row * Pitch - 5;
            if (_holdActive && d != null)
            {
                var pivL = MetaBoardArt.ChipPivotLocal(d.shape, g.rot);
                startOx = Mathf.RoundToInt(_holdX - pivL.x);
                startOy = Mathf.RoundToInt(_holdY - pivL.y) - 2;
            }
            if (GhostFits() && Mgr.TryPlacePanel(g))
            {
                bool heavy = d != null && d.CellCount >= 4;
                Game2DSfx.Play("ui_confirm", heavy ? 1.15f : 0.95f);
                _ghostOn = false; _holdActive = false; _rotAnimOn = false;
                _fxCells = MetaBoard.CellsOf(g); _fxChanged = SumText() != sumBefore;
                StartFx(Fx.Place, St.tokens);
                StartInsertAnim(g, d, startOx, startOy);
            }
            else Game2DSfx.Play("ui_error");
        }

        private void Remove(string id)
        {
            if (id == null) return;
            if (_insertAnimOn && _insertPanelId == id) { _insertAnimOn = false; _insertPanelId = null; }
            Mgr.RemovePanel(id);
            Game2DSfx.Play("ui_click");
        }

        private void Buy()
        {
            var d = Selected; if (d == null) return;
            int before = St?.tokens ?? 0;
            if (Mgr.TryBuyPanel(d.id)) { Game2DSfx.Play("ui_confirm"); _fxRow = _sel; StartFx(Fx.Buy, before); } else Game2DSfx.Play("ui_error");
        }

        private void Press(int b)
        {
            if (!ButtonOn(b) && b != 4 && b != 5) { Game2DSfx.Play("ui_error"); return; }
            switch (b)
            {
                case 0: Rotate(); break;
                case 1: Place(searchIfBad: true); break;      // [置く] は影が置けない所なら置ける最初の所へ (Enter・クリックは影の所だけ)
                case 2: Remove(Selected?.id); break;
                case 3: Buy(); break;
                case 4: Game2DSfx.Play("ui_tab"); onChallenge?.Invoke(); break;
                case 5: onClose?.Invoke(); break;
            }
        }

        private int CellAt(int x, int y)
        {
            for (int c = 0; c < MetaBoard.Cells; c++) { var r = CellRect(c); if (x >= r.x - 2 && y >= r.y - 2 && x < r.xMax + 2 && y < r.yMax + 2) return c; }
            return -1;
        }

        public bool Pointer(Vector2 local, bool inside, bool click)
        {
            int x = Mathf.FloorToInt(local.x), y = Mathf.FloorToInt(local.y);
            bool dirty = false;
            if (_confirmCell >= 0)
            {
                int h = -1; for (int i = 0; i < 2; i++) if (inside && _confirmR[i].Contains(new Vector2Int(x, y))) h = i;
                if (h != _confirmHover) { _confirmHover = h; dirty = true; }
                if (click && h >= 0) { if (h == 0) ConfirmOpen(); else { _confirmCell = -1; Game2DSfx.Play("ui_click"); } return true; }
                return dirty;
            }
            int hb = -1; for (int i = 0; i < _btnR.Length; i++) if (inside && _btnR[i].Contains(new Vector2Int(x, y))) hb = i;
            bool hHelp = inside && HelpBtnR.Contains(new Vector2Int(x, y));
            int hr = -1; for (int k = 0; k < ShelfRows; k++) if (inside && ShelfRow(k).Contains(new Vector2Int(x, y)) && _top + k < _list.Count) hr = _top + k;
            int ht = -1; for (int i = 0; i < TabNames.Length; i++) if (inside && TabRectAt(i).Contains(new Vector2Int(x, y))) { ht = i; break; }
            if (hb != _hoverBtn || hr != _hoverRow || ht != _hoverTab || hHelp != _hoverHelp)
            {
                if (hHelp && !_hoverHelp) Game2DSfx.Play("ui_hover", 0.7f);
                _hoverBtn = hb; _hoverRow = hr; _hoverTab = ht; _hoverHelp = hHelp; dirty = true;
            }
            int cell = inside ? CellAt(x, y) : -1;
            bool onPlate = inside && x >= PlateX && x < PlateX + PlateS && y >= PlateY && y < PlateY + PlateS;
            if (onPlate && Selected != null && !Unknown(Selected) && (St?.OwnsPanel(Selected.id) ?? false))
            {   // 持ち上げたチップのピボットをポインタ位置へ追従させ、下の差し込み先ソケットを更新
                if (!_ghostOn || !_holdActive || Mathf.Abs(local.x - _holdX) >= 0.5f || Mathf.Abs(local.y - _holdY) >= 0.5f)
                {
                    _holdX = local.x; _holdY = local.y; _holdActive = true; _ghostOn = true;
                    SnapAnchorToPivot(Selected.shape, _rot, _holdX, _holdY);
                    dirty = true;
                }
            }
            else if (_ghostOn && inside && !onPlate && x < RightColX) { _ghostOn = false; _holdActive = false; _rotAnimOn = false; dirty = true; }
            if (inside && MouseDown(1)) { Rotate(); return true; }
            float wheel = Wheel();
            if (inside && wheel != 0f && x >= RightColX) { int t = Mathf.Clamp(_top - (int)Mathf.Sign(wheel), 0, Mathf.Max(0, _list.Count - ShelfRows)); if (t != _top) { _top = t; dirty = true; } }
            if (!click) return dirty;
            if (hHelp) { Game2DTutorial.OpenTopic(TutorialTopics.MetaPanel, withFocus: true); return true; }
            if (hb >= 0) { Press(hb); return true; }
            if (ht >= 0) { _tab = ht; _top = 0; Rebuild(); Game2DSfx.Play("ui_click"); return true; }
            if (hr >= 0) { Select(hr); return true; }
            if (inside && _list.Count > ShelfRows && x >= ScrollX - 2 && x < ScrollX + ScrollW + 2 && y >= ScrollY - 2 && y < ScrollY + ScrollH + 2)
            {
                int maxTop = Mathf.Max(1, _list.Count - ShelfRows);
                float ratio = Mathf.Clamp01((y - ScrollY) / (float)Mathf.Max(1, ScrollH - 1));
                int nextTop = Mathf.Clamp(Mathf.RoundToInt(ratio * maxTop), 0, maxTop);
                if (nextTop != _top) { _top = nextTop; Game2DSfx.Play("ui_click"); }
                return true;
            }
            if (cell >= 0)
            {
                var st = St; if (st == null) return true;
                if ((st.boardOpenMask & 1 << cell) == 0)
                {
                    if (MetaBoard.OpenCost(st.boardOpenMask, cell) >= 0) { _confirmCell = cell; _confirmHover = -1; Game2DSfx.Play("ui_click"); }
                    else Game2DSfx.Play("ui_error");
                    return true;
                }
                // 置いたパネルの上を押したら外す (選んでいるパネルが同じ所に置いてあっても、 置き直しでなく外す・操作の確認で見つけた)
                string pid = PanelAt(cell);
                if (pid != null) { Remove(pid); _ghostOn = false; _holdActive = false; _rotAnimOn = false; return true; }
                if (Selected != null && St.OwnsPanel(Selected.id) && _ghostOn && GhostFits()) { Place(); return true; }
                Game2DSfx.Play("ui_error");
                return true;
            }
            if (onPlate && Selected != null && St != null && St.OwnsPanel(Selected.id) && _ghostOn)
            {   // 溝の上 (T接合部・L内角・2×2中央など) にポインタがある状態でのクリックも素直に差し込む
                if (GhostFits()) { Place(); return true; }
                Game2DSfx.Play("ui_error");
                return true;
            }
            return dirty;
        }

        private void ConfirmOpen()
        {
            int c = _confirmCell; _confirmCell = -1;
            int before = St?.tokens ?? 0;
            if (c >= 0 && Mgr.TryOpenCell(c)) { Game2DSfx.Play("ui_confirm"); _fxCell = c; StartFx(Fx.Open, before); } else Game2DSfx.Play("ui_error");
        }

        public bool Keys() { bool fx = FxStep(); bool lcd = LcdStep(); return KeysCore() || fx || lcd; }

        private bool KeysCore()
        {
            if (_confirmCell >= 0)
            {
                if (KeyDown(KeyCode.Escape)) { _confirmCell = -1; return true; }
                if (KeyDown(KeyCode.Return) || KeyDown(KeyCode.KeypadEnter)) { ConfirmOpen(); return true; }
                return false;
            }
            if (KeyDown(KeyCode.Escape)) { onClose?.Invoke(); return false; }
            if (KeyDown(KeyCode.R)) { Rotate(); return true; }
            int dx = KeyDown(KeyCode.LeftArrow) ? -1 : KeyDown(KeyCode.RightArrow) ? 1 : 0;
            int dy = KeyDown(KeyCode.UpArrow) ? -1 : KeyDown(KeyCode.DownArrow) ? 1 : 0;
            if (dx != 0 || dy != 0)
            {
                if (Selected != null && !Unknown(Selected) && St.OwnsPanel(Selected.id))
                {   // 影を動かす (キーボード操作時もピボット座標をソケットへ同期)
                    if (!_ghostOn) { _ghostOn = true; } else { _ar += dy; _ac += dx; }
                    ClampAnchor();
                    var pw = ChipPivotWorld(Selected.shape, _rot, _ar, _ac);
                    _holdX = pw.x; _holdY = pw.y; _holdActive = true;
                    Game2DSfx.Play("ui_hover", 0.7f); return true;
                }
                if (dy != 0 && _list.Count > 0)
                {   // 棚を選ぶ
                    int s = Mathf.Clamp((_sel < 0 ? -1 : _sel) + dy, 0, _list.Count - 1);
                    Select(s); if (_sel < _top) _top = _sel; if (_sel >= _top + ShelfRows) _top = _sel - ShelfRows + 1;
                    return true;
                }
                return false;
            }
            if (KeyDown(KeyCode.Return) || KeyDown(KeyCode.KeypadEnter))
            {
                var d = Selected; if (d == null) return false;
                if (!St.OwnsPanel(d.id)) Buy(); else Place();
                return true;
            }
            if (KeyDown(KeyCode.Tab)) { _tab = (_tab + 1) % TabNames.Length; _top = 0; Rebuild(); return true; }
            return false;
        }

        // ── 確かめ用 (スクリーンショット) ──

        /// <summary>[確かめ用] 棚の選択と影の場所を置く (EditMode の確かめ・スクリーンショット)。</summary>
        internal void DebugGhost(string id, int rot, int row, int col)
        {
            _tab = 0; Rebuild(); _sel = _list.FindIndex(d => d.id == id); _rot = rot; _ar = row; _ac = col; ClampAnchor(); _ghostOn = _sel >= 0; _holdActive = false; _rotAnimOn = false; _debugRotU = -1f; _ghostNoiseT0 = -10f; _debugGhostNoiseTick = -1;
        }
        /// <summary>[確かめ用] 影チップの内蔵液晶ノイズ演出コマを固定指定する (-1 = 通常)。</summary>
        internal void DebugGhostNoise(int tick) { _debugGhostNoiseTick = tick; }
        /// <summary>[確かめ用] 開けますか？ の確かめを出す。</summary>
        internal void DebugConfirm(int cell) { _confirmCell = cell; }
    }
}
