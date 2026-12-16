using System;
using System.Collections.Generic;
using ItemSystem.PassiveSkills;
using UI.Game2D.Battle;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 戦闘 HUD (4 計器 + 3D 蝶番フラップ + ポケットボタン) および航行 HUD (気圧計・アナログ回転ドラム・
    /// 整備盤連動 4 枠軸ラック・物資水筒・ポケットコンパス) で共有する 1×1 dot 専用計器描画・状態管理ヘルパ。
    /// BattleCanvas (戦闘) と KitPix (航行/共通) の両作図面へ同一ピクセルレシピで書き出す。
    /// </summary>
    public static class Game2DGaugeArt
    {
        // ── 共有マテリアルパレット (v1–v11 確定値 1:1) ──
        public static readonly Color32 Edge         = new Color32( 11,   9,  12, 255);
        public static readonly Color32 Bone         = new Color32(242, 236, 216, 255);
        public static readonly Color32 Gold         = new Color32(244, 200,  92, 255);
        public static readonly Color32 Gold2        = new Color32(255, 232, 160, 255);
        public static readonly Color32 DimC         = new Color32(150, 140, 128, 255);
        public static readonly Color32 RedHi        = new Color32(248, 140, 110, 255);
        public static readonly Color32 ShieldTxt    = new Color32(124, 232, 255, 255);
        public static readonly Color32 Heavy        = new Color32(255, 179,  71, 255);

        public static readonly Color32 BrassShadow  = new Color32( 62,  46,  26, 255);
        public static readonly Color32 BrassDk      = new Color32(112,  86,  48, 255);
        public static readonly Color32 BrassMid     = new Color32(178, 142,  82, 255);
        public static readonly Color32 BrassHi      = new Color32(242, 206, 124, 255);
        public static readonly Color32 BrassRivet   = new Color32(246, 206, 118, 255);
        public static readonly Color32 BrassSpec    = new Color32(255, 244, 202, 255);

        public static readonly Color32 IronCavity   = new Color32( 13,  14,  17, 255);
        public static readonly Color32 IronWell     = new Color32( 21,  23,  25, 255);
        public static readonly Color32 IronDark     = new Color32( 35,  37,  38, 255);
        public static readonly Color32 IronDk       = new Color32( 54,  56,  66, 255);
        public static readonly Color32 IronMid      = new Color32( 55,  57,  56, 255);
        public static readonly Color32 IronHi       = new Color32( 86,  90,  86, 255);
        public static readonly Color32 IronSpec     = new Color32(134, 138, 132, 255);

        public static readonly Color32 BlueCavity   = new Color32( 11,  15,  21, 255);
        public static readonly Color32 BlueShadow   = new Color32( 21,  31,  44, 255);
        public static readonly Color32 BlueDk       = new Color32( 32,  48,  66, 255);
        public static readonly Color32 BlueMid      = new Color32( 48,  72,  96, 255);
        public static readonly Color32 BlueHi       = new Color32( 82, 114, 142, 255);
        public static readonly Color32 BlueSpec     = new Color32(136, 176, 206, 255);

        public static readonly Color32 FurnCavity   = new Color32( 16,  12,  13, 255);
        public static readonly Color32 FurnShadow   = new Color32( 28,  22,  24, 255);
        public static readonly Color32 FurnDk       = new Color32( 46,  38,  40, 255);
        public static readonly Color32 FurnMid      = new Color32( 68,  58,  58, 255);
        public static readonly Color32 FurnHi       = new Color32(102,  88,  86, 255);
        public static readonly Color32 FurnSpec     = new Color32(148, 132, 126, 255);
        public static readonly Color32 EmberDk      = new Color32(140,  52,  22, 255);
        public static readonly Color32 EmberMid     = new Color32(220, 100,  34, 255);
        public static readonly Color32 EmberHi      = new Color32(255, 174,  70, 255);
        public static readonly Color32 EmberSpec    = new Color32(255, 236, 160, 255);
        public static readonly Color32 FinHotSp     = new Color32(255, 204, 116, 255);
        public static readonly Color32 FinHotHi     = new Color32(246, 112,  52, 255);
        public static readonly Color32 FinCherry    = new Color32(188,  52,  34, 255);
        public static readonly Color32 FinHotDk     = new Color32(108,  26,  24, 255);

        public static readonly Color32 SlateCavity  = new Color32( 12,  14,  18, 255);
        public static readonly Color32 SlateShadow  = new Color32( 25,  27,  32, 255);
        public static readonly Color32 SlateDk      = new Color32( 40,  43,  50, 255);
        public static readonly Color32 SlateMid     = new Color32( 60,  64,  72, 255);
        public static readonly Color32 SlateHi      = new Color32( 88,  94, 104, 255);
        public static readonly Color32 CopperShd    = new Color32( 56,  26,  16, 255);
        public static readonly Color32 CopperDk     = new Color32(112,  52,  30, 255);
        public static readonly Color32 CopperMid    = new Color32(176,  86,  48, 255);
        public static readonly Color32 CopperHi     = new Color32(232, 138,  82, 255);
        public static readonly Color32 CopperSpec   = new Color32(252, 198, 138, 255);

        public static readonly Color32 ArcCore      = new Color32(244, 255, 255, 255);
        public static readonly Color32 ArcCyan      = new Color32(100, 236, 255, 255);
        public static readonly Color32 ArcBlue      = new Color32( 40, 132, 255, 255);
        public static readonly Color32 ArcDeep      = new Color32( 22,  66, 168, 255);

        public static readonly Color32 CyanWhite    = new Color32(252, 255, 255, 255);
        public static readonly Color32 CyanIce      = new Color32(214, 248, 255, 255);
        public static readonly Color32 CyanPale     = new Color32(150, 232, 255, 255);
        public static readonly Color32 CyanFrame    = new Color32( 78, 186, 236, 255);
        public static readonly Color32 CyanDeep     = new Color32( 38, 116, 162, 255);

        public static readonly Color32 LeathCavity  = new Color32( 18,  13,  10, 255);
        public static readonly Color32 LeathShadow  = new Color32( 36,  24,  18, 255);
        public static readonly Color32 LeathDk      = new Color32( 58,  38,  26, 255);
        public static readonly Color32 LeathMid     = new Color32( 86,  58,  38, 255);
        public static readonly Color32 LeathHi      = new Color32(124,  86,  56, 255);
        public static readonly Color32 LeathStitch  = new Color32(188, 152,  96, 255);

        public static readonly Color32 CrimsonRim   = new Color32(228,  84,  72, 255);

        // ── 8 軸正規カラー (v10 確定・整備盤 / 航行 4 枠ラック / 戦闘 3 ゲージ共通) ──
        public static readonly Color32 AxisPoisonCol  = new Color32(120, 240,  80, 255);
        public static readonly Color32 AxisBleedCol   = new Color32(240,  62,  62, 255);
        public static readonly Color32 AxisHeatCol    = new Color32(255, 140,  40, 255);
        public static readonly Color32 AxisChargeCol  = new Color32(255, 224,  68, 255);
        public static readonly Color32 AxisShieldCol  = new Color32(100, 226, 255, 255);
        public static readonly Color32 AxisSupportCol = new Color32( 88, 174, 244, 255);
        public static readonly Color32 AxisCritCol    = new Color32(255, 242, 166, 255);
        public static readonly Color32 AxisDeckCol    = new Color32(200, 192, 232, 255);

        private static readonly Color32 GlassBgRuby  = new Color32(13,  7, 11, 255);
        private static readonly Color32 GlassBgAmber = new Color32(15, 11,  8, 255);
        private static readonly Color32 GoldRamp2    = new Color32(224, 152,  54, 255);
        private static readonly Color32 GoldRamp3    = new Color32(255, 208, 114, 255);
        private static readonly Color32 GoldRamp4    = new Color32(255, 242, 188, 255);

        /// <summary>正規軸名 (AxisRules.*) から 8 軸カラーを返す。</summary>
        public static Color32 AxisColor(string axis) => axis switch
        {
            AxisRules.Poison  => AxisPoisonCol,
            AxisRules.Bleed   => AxisBleedCol,
            AxisRules.Heat    => AxisHeatCol,
            AxisRules.Charge  => AxisChargeCol,
            AxisRules.Shield  => AxisShieldCol,
            AxisRules.Support => AxisSupportCol,
            AxisRules.Crit    => AxisCritCol,
            AxisRules.Deck    => AxisDeckCol,
            _                 => Bone,
        };

        /// <summary>正規軸名 (AxisRules.*) から 16×16 整備盤 spark アイコンのファイル識別子を返す。</summary>
        public static string AxisSparkKey(string axis) => axis switch
        {
            AxisRules.Poison  => "spark_poison",
            AxisRules.Bleed   => "spark_bleed",
            AxisRules.Heat    => "spark_rinkai",
            AxisRules.Charge  => "spark_charge",
            AxisRules.Shield  => "spark_shield",
            AxisRules.Support => "spark_role",
            AxisRules.Crit    => "spark_crit",
            AxisRules.Deck    => "spark_deck",
            _                 => null,
        };

        public sealed class SparkGlyph
        {
            public KitSrc src;
            public int minX, minY, inkW, inkH;
            public bool[] mask;
        }

        private static readonly Dictionary<string, SparkGlyph> _sparkCache = new Dictionary<string, SparkGlyph>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _sparkCache.Clear();
        }

        /// <summary>Resources/Game2D/MetaBoard/icons/&lt;key&gt;.png.bytes を 16×16 1-bit グリフとしてキャッシュ読込する。</summary>
        public static SparkGlyph SparkIconByKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (_sparkCache.TryGetValue(key, out var cached)) return cached;
            SparkGlyph g = null;
            var ta = Resources.Load<TextAsset>("Game2D/MetaBoard/icons/" + key + ".png");
            if (ta != null && ta.bytes != null && ta.bytes.Length > 0)
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (tex.LoadImage(ta.bytes) && tex.width > 0 && tex.height > 0)
                {
                    var src = KitSrc.From(tex);
                    int w = src.w, h = src.h;
                    var m = new bool[w * h];
                    int x0 = w, x1 = -1, y0 = h, y1 = -1;
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                        {
                            bool on = src.px[y * w + x].a >= 128;
                            m[y * w + x] = on;
                            if (on)
                            {
                                if (x < x0) x0 = x; if (x > x1) x1 = x;
                                if (y < y0) y0 = y; if (y > y1) y1 = y;
                            }
                        }
                    if (x1 < x0) { x0 = 0; x1 = 0; y0 = 0; y1 = 0; }
                    g = new SparkGlyph { src = src, mask = m, minX = x0, minY = y0, inkW = x1 - x0 + 1, inkH = y1 - y0 + 1 };
                }
                if (Application.isPlaying) UnityEngine.Object.Destroy(tex);
                else UnityEngine.Object.DestroyImmediate(tex);
            }
            _sparkCache[key] = g;
            return g;
        }

        /// <summary>正規軸名 (AxisRules.*) から 16×16 1-bit spark グリフを取得する。</summary>
        public static SparkGlyph AxisSparkIcon(string axis) => SparkIconByKey(AxisSparkKey(axis));

        // ── 共通色演算 ──
        public static Color32 ScaleRgb(Color32 c, float f) => new Color32(
            (byte)Mathf.Clamp(Mathf.RoundToInt(c.r * f), 0, 255),
            (byte)Mathf.Clamp(Mathf.RoundToInt(c.g * f), 0, 255),
            (byte)Mathf.Clamp(Mathf.RoundToInt(c.b * f), 0, 255), 255);

        public static Color32 MixRgb(Color32 a, Color32 b, float t)
        {
            t = Mathf.Clamp01(t);
            return new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt(a.r + (b.r - a.r) * t), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(a.g + (b.g - a.g) * t), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(a.b + (b.b - a.b) * t), 0, 255), 255);
        }

        // ── ゼロアロケーション共通ピクセル作図面 (KitPix / BattleCanvas 両対応) ──
        public readonly struct PixTarget
        {
            private readonly KitPix _kp;
            private readonly BattleCanvas _bc;
            private readonly float _dark;

            public PixTarget(KitPix kp) { _kp = kp; _bc = null; _dark = 1f; }
            public PixTarget(BattleCanvas bc, float dark = 1f) { _kp = null; _bc = bc; _dark = dark; }

            public void Put(int x, int y, Color32 c)
            {
                if (_kp != null) _kp.Set(x, y, c);
                else if (_bc != null) _bc.PutRgb(x, y, c.r * _dark, c.g * _dark, c.b * _dark, 1f, false);
            }

            public void Blend(int x, int y, Color32 c, float a)
            {
                if (a <= 0f) return;
                if (a >= 0.999f) { Put(x, y, c); return; }
                if (_kp != null)
                {
                    if (x < 0 || y < 0 || x >= _kp.w || y >= _kp.h) return;
                    int i = (_kp.h - 1 - y) * _kp.w + x;
                    var d = _kp.px[i];
                    if (d.a == 0)
                    {
                        _kp.px[i] = new Color32(c.r, c.g, c.b, (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255));
                    }
                    else
                    {
                        float inv = 1f - a;
                        _kp.px[i] = new Color32(
                            (byte)Mathf.Clamp(Mathf.RoundToInt(d.r * inv + c.r * a), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(d.g * inv + c.g * a), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(d.b * inv + c.b * a), 0, 255), 255);
                    }
                }
                else if (_bc != null)
                {
                    _bc.PutRgb(x, y, c.r * _dark, c.g * _dark, c.b * _dark, a, false);
                }
            }

            public void Rect(int x, int y, int w, int h, Color32 c)
            {
                if (w <= 0 || h <= 0) return;
                if (_kp != null) _kp.Rect(x, y, w, h, c);
                else if (_bc != null) _bc.Rect(x, y, w, h, new Col(c.r * _dark, c.g * _dark, c.b * _dark));
            }

            public void HLine(int x, int y, int w, Color32 c) => Rect(x, y, w, 1, c);
            public void VLine(int x, int y, int h, Color32 c) => Rect(x, y, 1, h, c);

            public void Sprite(KitSrc src, int x, int y)
            {
                if (src == null || src.px == null) return;
                for (int j = 0; j < src.h; j++)
                    for (int i = 0; i < src.w; i++)
                    {
                        var c = src.px[j * src.w + i];
                        if (c.a >= 250) Put(x + i, y + j, new Color32(c.r, c.g, c.b, 255));
                        else if (c.a >= 16) Blend(x + i, y + j, c, c.a / 255f);
                    }
            }

            public void SpriteTinted(KitSrc src, int x, int y, Color32 tint)
            {
                if (src == null || src.px == null) return;
                for (int j = 0; j < src.h; j++)
                    for (int i = 0; i < src.w; i++)
                    {
                        var c = src.px[j * src.w + i];
                        if (c.a < 128) continue;
                        var t = new Color32((byte)(c.r * tint.r / 255), (byte)(c.g * tint.g / 255), (byte)(c.b * tint.b / 255), 255);
                        Put(x + i, y + j, t);
                    }
            }

            public int Text(string s, int x, int y, Color32 c)
            {
                if (string.IsNullOrEmpty(s)) return 0;
                if (_kp != null) return Game2DJpFont.Draw(_kp, s, x, y, c);
                if (_bc != null)
                {
                    var bc = _bc;
                    uint pk = BattleCanvas.Pack((int)(c.r * _dark), (int)(c.g * _dark), (int)(c.b * _dark));
                    return Game2DJpFont.Draw((px, py) =>
                    {
                        if (px < 0 || py < 0 || px >= BattleCanvas.W || py >= BattleCanvas.H) return;
                        if (bc.clipY0 >= 0 && (py < bc.clipY0 || py >= bc.clipY1)) return;
                        bc.FB[py * BattleCanvas.W + px] = pk;
                    }, s, x, y);
                }
                return 0;
            }

            public int TextC(string s, int cx, int y, Color32 c) => Text(s, cx - Game2DJpFont.Width(s) / 2, y, c);
            public int TextR(string s, int rx, int y, Color32 c) => Text(s, rx - Game2DJpFont.Width(s), y, c);
        }

        // ── 再利用可能な 8 近傍 1px 暗縁オートアウトラインバッファ (GC ゼロ) ──
        public sealed class RimBuffer
        {
            public int w, h;
            public Color32[] px;
            public bool[] occ;

            public RimBuffer(int maxW = 240, int maxH = 48)
            {
                w = maxW; h = maxH;
                px = new Color32[w * h];
                occ = new bool[w * h];
            }

            public void Begin(int rw, int rh)
            {
                if (rw > w || rh > h)
                {
                    w = Mathf.Max(w, rw);
                    h = Mathf.Max(h, rh);
                    px = new Color32[w * h];
                    occ = new bool[w * h];
                }
                Array.Clear(occ, 0, occ.Length);
            }

            public void Set(int x, int y, Color32 c)
            {
                if (x < 0 || y < 0 || x >= w || y >= h) return;
                int idx = y * w + x;
                px[idx] = c;
                occ[idx] = true;
            }

            public void Rect(int x, int y, int rw, int rh, Color32 c)
            {
                for (int yy = y; yy < y + rh; yy++)
                    for (int xx = x; xx < x + rw; xx++)
                        Set(xx, yy, c);
            }

            public void BlitWithRim(PixTarget dst, int ox, int oy, int rw, int rh, Color32 rimCol)
            {
                int mx = Mathf.Min(rw, w), my = Mathf.Min(rh, h);
                for (int y = 0; y < my; y++)
                    for (int x = 0; x < mx; x++)
                    {
                        if (!occ[y * w + x]) continue;
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                if (dx == 0 && dy == 0) continue;
                                int nx = x + dx, ny = y + dy;
                                bool inside = nx >= 0 && ny >= 0 && nx < mx && ny < my && occ[ny * w + nx];
                                if (!inside) dst.Put(ox + nx, oy + ny, rimCol);
                            }
                    }
                for (int y = 0; y < my; y++)
                    for (int x = 0; x < mx; x++)
                        if (occ[y * w + x])
                            dst.Put(ox + x, oy + y, px[y * w + x]);
            }

            /// <summary>ジャスト防御用: 通常の 1px 暗縁の代わりに夜明け黄金〜白金の流動アウトライン＋淡い外周 1px 光暈を描く。</summary>
            public void BlitWithJustGuardGlow(PixTarget dst, int ox, int oy, int rw, int rh, Color32 baseRimCol, float glowStrength, float tSec)
            {
                if (glowStrength <= 0.01f)
                {
                    BlitWithRim(dst, ox, oy, rw, rh, baseRimCol);
                    return;
                }
                int mx = Mathf.Min(rw, w), my = Mathf.Min(rh, h);
                float g = Mathf.Clamp01(glowStrength);
                // 1) 外周 2px 目の柔らかい黄金光暈 (強発光時のみ・暗背景/明背景のどちらでも輪郭発光を際立たせる)
                if (g >= 0.30f)
                {
                    float haloA = Mathf.Clamp01((g - 0.25f) * 0.55f);
                    Color32 haloCol = g >= 0.85f ? GoldRamp3 : GoldRamp2;
                    for (int y = 0; y < my; y++)
                        for (int x = 0; x < mx; x++)
                        {
                            if (!occ[y * w + x]) continue;
                            for (int dy = -2; dy <= 2; dy++)
                                for (int dx = -2; dx <= 2; dx++)
                                {
                                    if (Mathf.Abs(dx) <= 1 && Mathf.Abs(dy) <= 1) continue;
                                    if (Mathf.Abs(dx) == 2 && Mathf.Abs(dy) == 2) continue;
                                    int nx = x + dx, ny = y + dy;
                                    bool inside = nx >= 0 && ny >= 0 && nx < mx && ny < my && occ[ny * w + nx];
                                    if (!inside) dst.Blend(ox + nx, oy + ny, haloCol, haloA);
                                }
                        }
                }
                // 2) 1px 8 近傍アウトライン本体 (夜明け黄金〜白金 + 斜め掃引シマー)
                Color32 pureWhite = new Color32(255, 255, 255, 255);
                for (int y = 0; y < my; y++)
                    for (int x = 0; x < mx; x++)
                    {
                        if (!occ[y * w + x]) continue;
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                if (dx == 0 && dy == 0) continue;
                                int nx = x + dx, ny = y + dy;
                                bool inside = nx >= 0 && ny >= 0 && nx < mx && ny < my && occ[ny * w + nx];
                                if (inside) continue;
                                float wave = 0.5f + 0.5f * Mathf.Sin(nx * 0.18f - ny * 0.14f - tSec * 7.2f);
                                Color32 glowCol = g >= 0.88f
                                    ? MixRgb(GoldRamp4, pureWhite, 0.45f + 0.55f * wave)
                                    : MixRgb(GoldRamp2, GoldRamp4, 0.35f + 0.65f * wave);
                                dst.Put(ox + nx, oy + ny, MixRgb(baseRimCol, glowCol, g));
                            }
                    }
                // 3) 内側本体ピクセル
                for (int y = 0; y < my; y++)
                    for (int x = 0; x < mx; x++)
                        if (occ[y * w + x])
                            dst.Put(ox + x, oy + y, px[y * w + x]);
            }
        }

        private static readonly RimBuffer SharedRim = new RimBuffer(260, 56);
        public static RimBuffer AcquireRim(int rw, int rh) { SharedRim.Begin(rw, rh); return SharedRim; }

        // ── 1:1 Unscaled spark_* 軸アイコンのスタンプ (戦闘 3 ゲージ用・右下に 1px 暗影付き) ──
        public static void StampSparkIconCentered(PixTarget dst, SparkGlyph g, int bayX, int bayY, int bayW, int bayH, Color32 tint, bool twoTone = true, bool shadow = true)
        {
            if (g == null || g.src == null) return;
            int w = g.src.w, h = g.src.h;
            int ox = bayX + (bayW - g.inkW) / 2 - g.minX;
            int oy = bayY + (bayH - g.inkH) / 2 - g.minY;
            var lo = ScaleRgb(tint, 0.72f);
            var shDiag = new Color32(14, 12, 18, 255);

            if (shadow)
            {
                for (int y = g.minY; y < g.minY + g.inkH; y++)
                    for (int x = g.minX; x < g.minX + g.inkW; x++)
                    {
                        if (!g.mask[y * w + x]) continue;
                        if (x + 1 >= w || y + 1 >= h || !g.mask[(y + 1) * w + (x + 1)])
                            dst.Blend(ox + x + 1, oy + y + 1, shDiag, 0.76f);
                        if (y + 1 >= h || !g.mask[(y + 1) * w + x])
                            dst.Blend(ox + x, oy + y + 1, shDiag, 0.52f);
                    }
            }
            for (int y = g.minY; y < g.minY + g.inkH; y++)
                for (int x = g.minX; x < g.minX + g.inkW; x++)
                {
                    if (!g.mask[y * w + x]) continue;
                    bool edgeBr = twoTone && (x + 1 >= w || !g.mask[y * w + (x + 1)] || y + 1 >= h || !g.mask[(y + 1) * w + x]);
                    dst.Put(ox + x, oy + y, edgeBr ? lo : tint);
                }
        }

        // =========================================================================
        //  1. INK-CENTERED Q3 CHAMFERED DARK-BRONZE `?` TAG (v8 確定)
        // =========================================================================

        public enum Q3Housing { None, Iron, Blue, Slate, Brass }

        /// <summary>Q3 タグ内の '?' (実インク幅 5px・高 10px [y=1..10]) の正確な配置原点を返す (ユニットテスト検証用)。</summary>
        public static Vector2Int Q3InkOrigin(int tagX, int tagY, int tagW = 9, int tagH = 12)
            => new Vector2Int(tagX + (tagW - 5) / 2, tagY + (tagH - 12) / 2);

        /// <summary>計器内スロット (x, y, w, h) に 9×12 面取りダークブロンズ Q3 `?` タグを実インク中央揃えで描く。</summary>
        public static void DrawQ3Centered(PixTarget dst, int x, int y, int w, int h, bool hovered = false, Q3Housing housing = Q3Housing.Iron)
        {
            if (housing != Q3Housing.None)
            {
                Color32 cav = housing switch
                {
                    Q3Housing.Blue  => new Color32(14, 18, 24, 255),
                    Q3Housing.Iron  => new Color32(18, 15, 16, 255),
                    Q3Housing.Slate => new Color32(16, 17, 21, 255),
                    Q3Housing.Brass => new Color32(20, 17, 15, 255),
                    _               => new Color32(18, 17, 18, 255),
                };
                dst.Rect(x, y, w, h, cav);
            }

            int tw = Mathf.Min(9, w);
            int th = Mathf.Min(12, h);
            int tx = x + (w - tw + 1) / 2;
            int ty = y + (h - th) / 2;

            DrawQ3TagBody(dst, tx, ty, tw, th, hovered, outerRim: false);
        }

        /// <summary>独立配置の 9×12 面取りダークブロンズ Q3 `?` タグ (1px #0b090c 外縁付き・敵 HP 横および汎用 HelpChip 共通)。</summary>
        public static void DrawStandaloneQ3(PixTarget dst, RectInt hr, bool hovered = false)
        {
            if (hr.width < 6 || hr.height < 6) return;
            int tw = Mathf.Min(9, hr.width);
            int th = Mathf.Min(12, hr.height);
            int tx = hr.x + (hr.width - tw) / 2;
            int ty = hr.y + (hr.height - th) / 2;
            DrawQ3TagBody(dst, tx, ty, tw, th, hovered, outerRim: true);
        }

        private static void DrawQ3TagBody(PixTarget dst, int tx, int ty, int tw, int th, bool hovered, bool outerRim)
        {
            Color32 topC = hovered ? new Color32(244, 210, 128, 255) : new Color32(142, 116,  74, 255);
            Color32 midC = hovered ? new Color32( 72,  56,  32, 255) : new Color32( 38,  32,  24, 255);
            Color32 botC = hovered ? new Color32( 98,  74,  38, 255) : new Color32( 22,  18,  14, 255);
            Color32 sidC = hovered ? new Color32(162, 128,  68, 255) : new Color32( 80,  66,  44, 255);

            if (outerRim)
            {
                var rim = AcquireRim(tw + 2, th + 2);
                for (int dy = 0; dy < th; dy++)
                    for (int dx = 0; dx < tw; dx++)
                    {
                        if ((dy == 0 || dy == th - 1) && (dx == 0 || dx == tw - 1)) continue;
                        Color32 col = dy == 0 ? topC : dy == th - 1 ? botC : (dx == 0 || dx == tw - 1) ? sidC : midC;
                        rim.Set(dx + 1, dy + 1, col);
                    }
                rim.BlitWithRim(dst, tx - 1, ty - 1, tw + 2, th + 2, Edge);
            }
            else
            {
                for (int dy = 0; dy < th; dy++)
                    for (int dx = 0; dx < tw; dx++)
                    {
                        if ((dy == 0 || dy == th - 1) && (dx == 0 || dx == tw - 1)) continue;
                        Color32 col = dy == 0 ? topC : dy == th - 1 ? botC : (dx == 0 || dx == tw - 1) ? sidC : midC;
                        dst.Put(tx + dx, ty + dy, col);
                    }
            }

            Color32 qCol = hovered ? new Color32(255, 242, 184, 255) : new Color32(214, 196, 154, 255);
            var orig = Q3InkOrigin(tx, ty, tw, th);
            dst.Text("?", orig.x, orig.y, qCol);
        }

        // =========================================================================
        //  2. SHARED 22×22 EXPEDITION POCKET CLASP BUTTON (v4 確定・Bag / Status)
        // =========================================================================

        public static void DrawPocketButton22(PixTarget dst, int x, int y, KitSrc icon, bool hovered)
        {
            Color32 claspHi  = hovered ? BrassSpec : BrassHi;
            Color32 claspMid = hovered ? Game2DKit.K5bAmberHi : BrassMid;
            Color32 claspDk  = hovered ? BrassMid : BrassDk;
            Color32 frameHi  = hovered ? Game2DKit.K5bAmberHi : IronHi;
            Color32 frameMid = hovered ? BrassMid : IronMid;
            Color32 frameDk  = hovered ? BrassDk : IronDark;
            Color32 wellBg   = hovered ? new Color32(32, 26, 20, 255) : new Color32(20, 18, 19, 255);

            var rim = AcquireRim(22, 22);
            for (int dy = 1; dy <= 20; dy++)
                for (int dx = 1; dx <= 20; dx++)
                {
                    if ((dy == 1 || dy == 20) && (dx == 1 || dx == 20)) continue;
                    Color32 col;
                    if (dy == 1) col = (dx >= 5 && dx <= 16) ? claspHi : frameHi;
                    else if (dy == 2) col = (dx >= 6 && dx <= 15) ? claspMid : ((dx == 2 || dx == 19) ? claspHi : wellBg);
                    else if (dy == 20) col = frameDk;
                    else if (dy == 19) col = (dx == 2 || dx == 19) ? claspDk : ((dx >= 4 && dx <= 17) ? LeathDk : frameDk);
                    else if (dx == 1) col = dy <= 12 ? frameHi : frameMid;
                    else if (dx == 20) col = dy <= 10 ? frameMid : frameDk;
                    else col = wellBg;
                    rim.Set(dx, dy, col);
                }
            rim.Set(2, 19, claspMid);
            rim.Set(19, 19, claspDk);
            rim.BlitWithRim(dst, x, y, 22, 22, Edge);

            if (icon != null)
            {
                int ix = x + (22 - icon.w) / 2;
                int iy = y + (22 - icon.h) / 2;
                dst.Sprite(icon, ix, iy);
            }
        }

        // =========================================================================
        //  3. 3D HINGED AXLE FLAP STATE MACHINE & RENDERER (v5/v6 確定)
        // =========================================================================

        public struct HingedFlapState
        {
            public enum Phase { Hidden, Opening, Open, FlipOut, FlipIn, Closing }

            public Phase phase;
            public float thetaDeg;
            public float timer;
            public string shownLabel;
            public int shownTone;
            public string pendingLabel;
            public int pendingTone;
            public bool pendingVisible;
            public bool initialized;

            public const float OpenDur    = 0.14f;
            public const float CloseDur   = 0.12f;
            public const float FlipOutDur = 0.06f;
            public const float FlipInDur  = 0.08f;

            public bool IsAnimating => phase == Phase.Opening || phase == Phase.FlipOut || phase == Phase.FlipIn || phase == Phase.Closing;
            public bool ShouldDraw  => phase != Phase.Hidden && thetaDeg < 87f && !string.IsNullOrEmpty(shownLabel);
            public bool AxleFlash   => (phase == Phase.Opening && timer > OpenDur * 0.72f) || (phase == Phase.FlipIn && timer > FlipInDur * 0.65f);

            /// <summary>初期入場時など、フレーム 0 の不要なパタパタを防いで静かに同期する。</summary>
            public void SyncImmediate(bool visible, string label, int tone)
            {
                initialized = true;
                pendingVisible = visible;
                pendingLabel = label ?? "";
                pendingTone = tone;
                if (visible && !string.IsNullOrEmpty(label))
                {
                    phase = Phase.Open;
                    thetaDeg = 0f;
                    shownLabel = label;
                    shownTone = tone;
                }
                else
                {
                    phase = Phase.Hidden;
                    thetaDeg = 90f;
                    shownLabel = "";
                    shownTone = tone;
                }
                timer = 0f;
            }

            public bool Step(float dt, bool wantVisible, string wantLabel, int wantTone)
            {
                wantLabel = wantVisible ? (wantLabel ?? "") : "";
                if (!initialized) { SyncImmediate(wantVisible, wantLabel, wantTone); return false; }

                bool changed = false;
                pendingVisible = wantVisible;
                pendingLabel = wantLabel;
                pendingTone = wantTone;

                // 状態遷移トリガ
                if (wantVisible && !string.IsNullOrEmpty(wantLabel))
                {
                    if (phase == Phase.Hidden)
                    {
                        shownLabel = wantLabel;
                        shownTone = wantTone;
                        phase = Phase.Opening;
                        timer = 0f;
                        thetaDeg = 90f;
                        changed = true;
                    }
                    else if (phase == Phase.Closing)
                    {
                        if (shownLabel == wantLabel && shownTone == wantTone)
                        {
                            // 閉じかけから同じ値へ滑らかに再起立
                            phase = Phase.Opening;
                            timer = Mathf.Clamp01(1f - thetaDeg / 90f) * OpenDur;
                            changed = true;
                        }
                        else
                        {
                            // 閉じ切ってから新値へ反転
                            phase = Phase.FlipOut;
                            timer = Mathf.Clamp01(thetaDeg / 90f) * FlipOutDur;
                            changed = true;
                        }
                    }
                    else if ((phase == Phase.Open || phase == Phase.Opening || phase == Phase.FlipIn) && (shownLabel != wantLabel || shownTone != wantTone))
                    {
                        phase = Phase.FlipOut;
                        timer = Mathf.Clamp01(thetaDeg / 90f) * FlipOutDur;
                        changed = true;
                    }
                }
                else
                {
                    if (phase == Phase.Open || phase == Phase.Opening || phase == Phase.FlipIn)
                    {
                        phase = Phase.Closing;
                        timer = Mathf.Clamp01(thetaDeg / 90f) * CloseDur;
                        changed = true;
                    }
                    else if (phase == Phase.FlipOut)
                    {
                        phase = Phase.Closing;
                        timer = Mathf.Clamp01(thetaDeg / 90f) * CloseDur;
                        changed = true;
                    }
                }

                // 角度の進行
                if (dt > 0f && IsAnimating)
                {
                    timer += dt;
                    switch (phase)
                    {
                        case Phase.Opening:
                            if (timer >= OpenDur) { phase = Phase.Open; thetaDeg = 0f; timer = 0f; }
                            else { float u = EaseOutCubic(timer / OpenDur); thetaDeg = 90f * (1f - u); }
                            changed = true;
                            break;
                        case Phase.Closing:
                            if (timer >= CloseDur) { phase = Phase.Hidden; thetaDeg = 90f; timer = 0f; shownLabel = ""; }
                            else { float u = EaseInQuad(timer / CloseDur); thetaDeg = 90f * u; }
                            changed = true;
                            break;
                        case Phase.FlipOut:
                            if (timer >= FlipOutDur)
                            {
                                if (pendingVisible && !string.IsNullOrEmpty(pendingLabel))
                                {
                                    shownLabel = pendingLabel;
                                    shownTone = pendingTone;
                                    phase = Phase.FlipIn;
                                    timer = 0f;
                                    thetaDeg = 90f;
                                }
                                else
                                {
                                    phase = Phase.Hidden;
                                    thetaDeg = 90f;
                                    timer = 0f;
                                    shownLabel = "";
                                }
                            }
                            else { float u = EaseInQuad(timer / FlipOutDur); thetaDeg = 90f * u; }
                            changed = true;
                            break;
                        case Phase.FlipIn:
                            if (timer >= FlipInDur) { phase = Phase.Open; thetaDeg = 0f; timer = 0f; }
                            else { float u = EaseOutCubic(timer / FlipInDur); thetaDeg = 90f * (1f - u); }
                            changed = true;
                            break;
                    }
                }
                return changed || IsAnimating;
            }

            private static float EaseOutCubic(float u) { u = Mathf.Clamp01(u); float f = 1f - u; return 1f - f * f * f; }
            private static float EaseInQuad(float u)   { u = Mathf.Clamp01(u); return u * u; }
        }

        // 7×8 ソリッド塗りつぶし 2 トーン C3 シールド (v6 確定・枠貫通 0px)
        private static readonly string[] SolidC3Grid =
        {
            ".HHHHH.",
            "HSHHHHC",
            "HSHHHCC",
            "HHHHCCD",
            "HHHCCDD",
            ".HHCCD.",
            "..HCD..",
            "...D...",
        };

        private static readonly Color32[] FlapBuf = new Color32[64 * 16];
        private static readonly bool[] FlapOcc = new bool[64 * 16];

        /// <summary>HP バー上下真鍮レール上の 3×2 真鍮蝶番ナックル一対を描く (v5/v6 確定)。</summary>
        public static void DrawBrassHingeKnuckles(PixTarget dst, int x0, int x1, int yRail, bool isTop)
        {
            for (int k = 0; k < 2; k++)
            {
                int kx = k == 0 ? x0 : x1;
                if (isTop)
                {
                    dst.Put(kx,     yRail - 1, BrassHi);
                    dst.Put(kx + 1, yRail - 1, BrassSpec);
                    dst.Put(kx + 2, yRail - 1, BrassMid);
                    dst.Put(kx,     yRail,     BrassDk);
                    dst.Put(kx + 1, yRail,     BrassShadow);
                    dst.Put(kx + 2, yRail,     BrassDk);
                }
                else
                {
                    dst.Put(kx,     yRail,     BrassMid);
                    dst.Put(kx + 1, yRail,     BrassHi);
                    dst.Put(kx + 2, yRail,     BrassDk);
                    dst.Put(kx,     yRail + 1, BrassShadow);
                    dst.Put(kx + 1, yRail + 1, BrassMid);
                    dst.Put(kx + 2, yRail + 1, BrassShadow);
                }
            }
        }

        /// <summary>上開きダメージ/物資消費予測 `-N` フラップを描画する (axleRightX = 右端基準・HP 上レール軸に接地)。</summary>
        public static void DrawUpDamageFlap(PixTarget dst, int rightEdgeX, int axleY, string label, bool isRed, float thetaDeg, bool showHinges, bool axleFlash)
        {
            string txt = string.IsNullOrEmpty(label) ? "-0" : label;
            int netW = Game2DJpFont.Width(txt);
            int fw = Mathf.Clamp(netW + 8, 14, 62);
            const int fh = 14;
            int flapX = rightEdgeX - fw;

            if (!string.IsNullOrEmpty(label) && thetaDeg < 87f)
            {
                Array.Clear(FlapOcc, 0, fw * fh);
                Color32 accentHi = isRed ? new Color32(224, 84, 68, 255) : new Color32(88, 190, 232, 255);
                Color32 accentDk = isRed ? new Color32(126, 42, 38, 255) : new Color32(44, 108, 138, 255);
                Color32 txtCol   = isRed ? RedHi : ShieldTxt;

                for (int y = 1; y < fh; y++)
                {
                    bool ch = y == 1;
                    int x0 = ch ? 2 : 1;
                    int x1 = ch ? fw - 3 : fw - 2;
                    for (int x = x0; x <= x1; x++)
                    {
                        Color32 col = y == 1 ? accentHi : (x == x0 || x == x1) ? (y < fh - 2 ? accentDk : IronDark) : y == fh - 1 ? IronDark : IronCavity;
                        FlapBuf[y * fw + x] = col;
                        FlapOcc[y * fw + x] = true;
                    }
                }
                ApplyFlapRim(fw, fh);
                StampTextIntoFlap(txt, 4, 1, 2, 13, 3, fw - 3, fw, fh, txtCol, 0);

                Color32 specCol = isRed ? new Color32(255, 228, 200, 255) : CyanWhite;
                BlitFlap3D(dst, flapX, axleY, fw, fh, thetaDeg, dirDown: false, specCol);
            }

            if (showHinges)
            {
                int k0 = flapX + 2;
                int k1 = Mathf.Max(k0 + 4, flapX + fw - 5);
                DrawBrassHingeKnuckles(dst, k0, k1, axleY, isTop: true);
                if (axleFlash) dst.HLine(k0, axleY - 1, Mathf.Max(2, fw - 4), BrassSpec);
            }
        }

        /// <summary>背水の陣・通常共通: HP 数値フード右端の縦軸 (axleX) に真鍮縦蝶番で接続し、右へ横開き (scaleX = cos θ) するダメージ/回復予測フラップ。</summary>
        public static void DrawRightDamageFlap(PixTarget dst, int axleX, int topY, string label, bool isRed, float thetaDeg, bool showHinges, bool axleFlash, float justGuardGlow = 0f, float tSec = 0f, bool isHeal = false)
        {
            string txt = string.IsNullOrEmpty(label) ? "-0" : label;
            int netW = Game2DJpFont.Width(txt);
            int fw = Mathf.Clamp(netW + 8, 14, 62);
            const int fh = 14;

            if (!string.IsNullOrEmpty(label) && thetaDeg < 87f)
            {
                Array.Clear(FlapOcc, 0, fw * fh);
                Color32 accentHi = isHeal ? new Color32(102, 220, 134, 255) : isRed ? new Color32(224, 84, 68, 255) : new Color32(88, 190, 232, 255);
                Color32 accentDk = isHeal ? new Color32(42, 118, 66, 255) : isRed ? new Color32(126, 42, 38, 255) : new Color32(44, 108, 138, 255);
                Color32 txtCol   = isHeal ? new Color32(198, 255, 206, 255) : isRed ? RedHi : (justGuardGlow > 0.25f ? GoldRamp4 : ShieldTxt);

                for (int y = 1; y <= fh - 2; y++)
                {
                    bool ch = y == 1 || y == fh - 2;
                    int x1 = ch ? fw - 3 : fw - 2;
                    for (int x = 0; x <= x1; x++)
                    {
                        Color32 col = y == 1 ? accentHi
                            : x == x1 ? (y < fh - 3 ? accentHi : accentDk)
                            : y == fh - 2 ? accentDk
                            : x == 0 ? IronDark
                            : IronCavity;
                        FlapBuf[y * fw + x] = col;
                        FlapOcc[y * fw + x] = true;
                    }
                }
                ApplyFlapRim(fw, fh);
                StampTextIntoFlap(txt, 4, 1, 2, 13, 2, fw - 3, fw, fh, txtCol, 0);

                Color32 specCol = isHeal ? new Color32(220, 255, 224, 255) : isRed ? new Color32(255, 228, 200, 255) : CyanWhite;
                BlitFlap3DHorizontal(dst, axleX, topY, fw, fh, thetaDeg, specCol, justGuardGlow, tSec);
            }

            if (showHinges)
            {
                DrawBrassVerticalHingeKnuckles(dst, axleX - 1, topY + 2, topY + fh - 5);
                if (axleFlash) dst.VLine(axleX, topY + 2, fh - 4, BrassSpec);
            }
        }

        private static void DrawBrassVerticalHingeKnuckles(PixTarget dst, int xRail, int y0, int y1)
        {
            for (int i = 0; i < 2; i++)
            {
                int ky = i == 0 ? y0 : y1;
                dst.Put(xRail,     ky,     BrassHi);
                dst.Put(xRail + 1, ky,     BrassMid);
                dst.Put(xRail,     ky + 1, BrassSpec);
                dst.Put(xRail + 1, ky + 1, BrassHi);
                dst.Put(xRail,     ky + 2, BrassDk);
                dst.Put(xRail + 1, ky + 2, BrassShadow);
            }
        }

        private static Color32 JustGuardRimColor(int wx, int wy, float g, float tSec)
        {
            float wave = 0.5f + 0.5f * Mathf.Sin(wx * 0.18f - wy * 0.14f - tSec * 7.2f);
            Color32 glowCol = g >= 0.88f
                ? MixRgb(GoldRamp4, new Color32(255, 255, 255, 255), 0.45f + 0.55f * wave)
                : MixRgb(GoldRamp2, GoldRamp4, 0.35f + 0.65f * wave);
            return MixRgb(Edge, glowCol, Mathf.Clamp01(g));
        }

        private static void BlitFlap3DHorizontal(PixTarget dst, int axleX, int topY, int fw, int fh, float thetaDeg, Color32 specCol, float justGuardGlow = 0f, float tSec = 0f)
        {
            thetaDeg = Mathf.Clamp(thetaDeg, 0f, 90f);
            if (thetaDeg >= 87f) return;
            float rad = thetaDeg * Mathf.Deg2Rad;
            float cosT = Mathf.Cos(rad);
            float sinT = Mathf.Sin(rad);
            int projW = thetaDeg <= 0.5f ? fw : Mathf.Max(2, Mathf.RoundToInt(fw * cosT));
            float shade = 0.48f + 0.52f * cosT;
            float gleam = thetaDeg >= 12f ? sinT * 0.68f : 0f;
            bool jg = justGuardGlow > 0.01f;

            for (int px = 0; px < projW; px++)
            {
                int sx = projW == fw ? px : Mathf.Min(fw - 1, (int)((px + 0.5f) * fw / projW));
                int dstX = axleX + px;
                bool isOuterBevel = px == projW - 2;
                bool isOuterRim   = px == projW - 1;

                for (int sy = 0; sy < fh; sy++)
                {
                    int idx = sy * fw + sx;
                    if (!FlapOcc[idx]) continue;
                    Color32 col = FlapBuf[idx];
                    Color32 rimCol = jg ? JustGuardRimColor(dstX, topY + sy, justGuardGlow, tSec) : Edge;
                    if (col.r == Edge.r && col.g == Edge.g && col.b == Edge.b)
                        dst.Put(dstX, topY + sy, rimCol);
                    else if (isOuterRim && thetaDeg >= 12f)
                        dst.Put(dstX, topY + sy, rimCol);
                    else if (isOuterBevel && gleam > 0.05f)
                        dst.Put(dstX, topY + sy, MixRgb(ScaleRgb(col, shade), specCol, gleam));
                    else
                        dst.Put(dstX, topY + sy, thetaDeg > 1f ? ScaleRgb(col, shade) : col);
                }
            }
        }

        /// <summary>HP 数値フード右端の X 座標 (縦蝶番を据える基準)。</summary>
        public static int HpHoodRightX(int x, int w, int hp, int maxHp)
        {
            const int hpNumX = 17;
            int hpTextEnd = hpNumX + Game2DJpFont.Width(hp.ToString()) + Game2DJpFont.Width("/" + maxHp);
            int pad = hpTextEnd > 54 ? 2 : 4;
            return x + Mathf.Min(w - 4, hpTextEnd + pad);
        }

        /// <summary>下開きコンパクト 11px ソリッド C3 シールドフラップを描画する (22×11 / 27×11・HP 下レール軸に接地)。</summary>
        public static void DrawDownShieldFlap(PixTarget dst, int flapX, int axleY, string label, float thetaDeg, bool showHinges, bool axleFlash, float justGuardGlow = 0f, float tSec = 0f)
        {
            string txt = string.IsNullOrEmpty(label) ? "0" : label;
            int numW = Game2DJpFont.Width(txt);
            int gap = numW <= 6 ? 2 : 1;
            const int iconX = 3;
            int numX = iconX + 7 + gap;
            int fw = Mathf.Clamp(numX + numW + 4, 22, 62);
            const int fh = 12;

            if (!string.IsNullOrEmpty(label) && thetaDeg < 87f)
            {
                Array.Clear(FlapOcc, 0, fw * fh);
                for (int y = 0; y < 11; y++)
                {
                    bool ch = y == 10;
                    int x0 = ch ? 2 : 1;
                    int x1 = ch ? fw - 3 : fw - 2;
                    for (int x = x0; x <= x1; x++)
                    {
                        Color32 col;
                        if (y == 10) col = (x >= x0 + 1 && x <= x1 - 1) ? CyanFrame : CyanDeep;
                        else if (x == x0) col = y < 8 ? CyanFrame : CyanDeep;
                        else if (x == x1) col = CyanDeep;
                        else if (y == 0) col = new Color32(14, 24, 36, 255);
                        else col = new Color32(10, 17, 26, 255);
                        FlapBuf[y * fw + x] = col;
                        FlapOcc[y * fw + x] = true;
                    }
                }
                ApplyFlapRim(fw, fh);
                StampSolidC3IntoFlap(iconX, 1, fw, fh);
                StampTextIntoFlap(txt, numX, 0, 1, 11, numX, numX + numW, fw, fh, ShieldTxt, -1);

                BlitFlap3D(dst, flapX, axleY, fw, fh, thetaDeg, dirDown: true, CyanWhite, justGuardGlow, tSec);
            }

            if (showHinges)
            {
                int k0 = flapX + 2;
                int k1 = Mathf.Max(k0 + 4, flapX + fw - 5);
                DrawBrassHingeKnuckles(dst, k0, k1, axleY - 1, isTop: false);
                if (axleFlash) dst.HLine(k0, axleY, Mathf.Max(2, fw - 4), CyanIce);
            }
        }

        private static void ApplyFlapRim(int fw, int fh)
        {
            // 一旦現占有ピクセルの 8 近傍未占有箇所へ Edge を打つ
            for (int y = 0; y < fh; y++)
                for (int x = 0; x < fw; x++)
                {
                    if (FlapOcc[y * fw + x]) continue;
                    bool adj = false;
                    for (int dy = -1; dy <= 1 && !adj; dy++)
                        for (int dx = -1; dx <= 1 && !adj; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx >= 0 && ny >= 0 && nx < fw && ny < fh && FlapOcc[ny * fw + nx])
                            {
                                var nc = FlapBuf[ny * fw + nx];
                                if (nc.r != Edge.r || nc.g != Edge.g || nc.b != Edge.b) adj = true;
                            }
                        }
                    if (adj) { FlapBuf[y * fw + x] = Edge; FlapOcc[y * fw + x] = true; }
                }
        }

        private static void StampSolidC3IntoFlap(int ox, int oy, int fw, int fh)
        {
            Color32 cS = new Color32(232, 252, 255, 255);
            Color32 cH = new Color32(154, 234, 255, 255);
            Color32 cC = new Color32( 66, 172, 226, 255);
            Color32 cD = new Color32( 34, 114, 168, 255);
            Color32 rim = new Color32(10, 14, 22, 255);
            int gh = SolidC3Grid.Length, gw = SolidC3Grid[0].Length;
            // 右下 1px 暗影
            for (int dy = 0; dy < gh; dy++)
                for (int dx = 0; dx < gw; dx++)
                {
                    if (SolidC3Grid[dy][dx] == '.') continue;
                    for (int k = 0; k < 2; k++)
                    {
                        int nx = dx + (k == 0 ? 1 : 0), ny = dy + 1;
                        if (nx >= gw || ny >= gh || SolidC3Grid[ny][nx] == '.')
                        {
                            int fx = ox + nx, fy = oy + ny;
                            if (fx >= 0 && fy >= 0 && fx < fw && fy < fh) { FlapBuf[fy * fw + fx] = rim; FlapOcc[fy * fw + fx] = true; }
                        }
                    }
                }
            for (int dy = 0; dy < gh; dy++)
                for (int dx = 0; dx < gw; dx++)
                {
                    char ch = SolidC3Grid[dy][dx];
                    if (ch == '.') continue;
                    int fx = ox + dx, fy = oy + dy;
                    if (fx < 0 || fy < 0 || fx >= fw || fy >= fh) continue;
                    FlapBuf[fy * fw + fx] = ch == 'S' ? cS : ch == 'H' ? cH : ch == 'C' ? cC : cD;
                    FlapOcc[fy * fw + fx] = true;
                }
        }

        private static void StampTextIntoFlap(string s, int x, int y, int minSrcY, int maxSrcY, int minX, int maxX, int fw, int fh, Color32 col, int yShift)
        {
            Game2DJpFont.Draw((px, py) =>
            {
                if (py < minSrcY || py >= maxSrcY || px < minX || px >= maxX) return;
                int fy = py + yShift;
                if (px >= 0 && px < fw && fy >= 0 && fy < fh)
                {
                    FlapBuf[fy * fw + px] = col;
                    FlapOcc[fy * fw + px] = true;
                }
            }, s, x, y);
        }

        private static void BlitFlap3D(PixTarget dst, int axleX, int axleY, int fw, int fh, float thetaDeg, bool dirDown, Color32 specCol, float justGuardGlow = 0f, float tSec = 0f)
        {
            thetaDeg = Mathf.Clamp(thetaDeg, 0f, 90f);
            if (thetaDeg >= 87f) return;
            float rad = thetaDeg * Mathf.Deg2Rad;
            float cosT = Mathf.Cos(rad);
            float sinT = Mathf.Sin(rad);
            int projH = thetaDeg <= 0.5f ? fh : Mathf.Max(2, Mathf.RoundToInt(fh * cosT));
            float shade = 0.48f + 0.52f * cosT;
            float gleam = thetaDeg >= 12f ? sinT * 0.68f : 0f;
            bool jg = justGuardGlow > 0.01f;

            for (int py = 0; py < projH; py++)
            {
                int sy = dirDown
                    ? (projH == fh ? py : Mathf.Min(fh - 1, (int)((py + 0.5f) * fh / projH)))
                    : (projH == fh ? fh - 1 - py : Mathf.Clamp(fh - 1 - (int)((py + 0.5f) * fh / projH), 0, fh - 1));
                int dstY = dirDown ? axleY + py : axleY - 1 - py;
                bool isOuterBevel = py == projH - 2;
                bool isOuterRim   = py == projH - 1;

                for (int sx = 0; sx < fw; sx++)
                {
                    int idx = sy * fw + sx;
                    if (!FlapOcc[idx]) continue;
                    Color32 col = FlapBuf[idx];
                    Color32 rimCol = jg ? JustGuardRimColor(axleX + sx, dstY, justGuardGlow, tSec) : Edge;
                    if (col.r == Edge.r && col.g == Edge.g && col.b == Edge.b)
                        dst.Put(axleX + sx, dstY, rimCol);
                    else if (isOuterRim && thetaDeg >= 12f)
                        dst.Put(axleX + sx, dstY, rimCol);
                    else if (isOuterBevel && gleam > 0.05f)
                        dst.Put(axleX + sx, dstY, MixRgb(ScaleRgb(col, shade), specCol, gleam));
                    else
                        dst.Put(axleX + sx, dstY, thetaDeg > 1f ? ScaleRgb(col, shade) : col);
                }
            }
        }

        // =========================================================================
        //  4. BESPOKE HP GLASS-TUBE INSTRUMENT HOUSING (Battle w=78 / Map w=87)
        // =========================================================================

        /// <summary>
        /// 戦闘・航行共通の真鍮ガラス管＋鋳鉄カウンターフード HP 計器外装を描く。
        /// 液体中身 (x+5, y+19, effW, 6) と背水の陣破断シームは呼び出し側で Game2DLiquidHpBar により描画する。
        /// justGuardGlow &gt; 0 時は外周アウトラインが夜明け黄金〜白金で流動発光する。
        /// </summary>
        public static void DrawHpHousing(PixTarget dst, int x, int y, int w, int hp, int maxHp, bool lastStand, out int tubeX, out int tubeY, out int effW, float justGuardGlow = 0f, float tSec = 0f)
        {
            string hs = hp.ToString();
            string ms = "/" + maxHp;
            const int hpNumX = 17;
            int hpTextEnd = hpNumX + Game2DJpFont.Width(hs) + Game2DJpFont.Width(ms);
            int mainR = Mathf.Min(w - 4, hpTextEnd + (hpTextEnd > 54 ? 2 : 4));

            Color32 topHi  = lastStand ? BrassHi  : IronHi;
            Color32 topMid = lastStand ? BrassMid : IronMid;
            Color32 topDk  = lastStand ? BrassDk  : IronDark;

            var rim = AcquireRim(w + 6, 30);

            // 1) 左のハートメダリオンカラー (dx=2..15, dy=1..15)
            for (int dy = 1; dy <= 15; dy++)
            {
                int x0 = dy == 1 ? 4 : dy == 2 ? 3 : 2;
                for (int dx = x0; dx <= 15; dx++)
                {
                    Color32 col;
                    if (dy == 1) col = (dx == 4 || dx == 5) ? BrassSpec : BrassHi;
                    else if (dy == 2) col = dx <= 4 ? BrassHi : (dx >= 14 ? topHi : BrassMid);
                    else if (dx == 2) col = dy <= 12 ? BrassMid : BrassShadow;
                    else if (dx == 3 && (dy == 3 || dy == 14)) col = BrassDk;
                    else if (dy == 15) col = topDk;
                    else col = IronCavity;
                    rim.Set(dx, dy, col);
                }
            }
            rim.Set(3, 3, BrassHi);
            rim.Set(15, 2, BrassMid);

            // 2) 鋳鉄数値フード (dx=15..mainR, dy=2..15)
            for (int dy = 2; dy <= 15; dy++)
            {
                int x1 = lastStand
                    ? mainR - ((dy == 2 || dy == 7 || dy == 8 || dy == 9) ? 2 : (dy == 3 || dy == 6 || dy == 10 || dy == 14 || dy == 15) ? 1 : 0)
                    : (dy == 2 ? mainR - 2 : dy == 3 ? mainR - 1 : mainR);
                for (int dx = 15; dx <= x1; dx++)
                {
                    Color32 col;
                    if (dy == 2) col = topHi;
                    else if (dy == 3) col = dx >= x1 - 1 ? topMid : IronCavity;
                    else if (dx == x1) col = (lastStand && (dy == 5 || dy == 6 || dy == 11 || dy == 12)) ? GoldRamp3 : (dy < 11 ? topMid : topDk);
                    else if (dy == 14) col = IronCavity;
                    else if (dy == 15) col = topDk;
                    else col = IronCavity;
                    rim.Set(dx, dy, col);
                }
            }
            rim.Rect(4, 3, 11, 12, IronCavity);
            if (mainR - 2 > 15) rim.Rect(15, 3, (mainR - 2) - 15, 12, IronCavity);
            if (!lastStand)
            {
                rim.Set(mainR - 2, 2, BrassHi);
                rim.Set(mainR - 1, 3, BrassMid);
            }
            else
            {
                rim.Set(mainR - 1, 5, GoldRamp4);
                rim.Set(mainR - 2, 7, GoldRamp2);
                rim.Set(mainR - 1, 11, GoldRamp3);
            }

            // 3) ガラス管上部クランプ (dy=16)
            for (int dx = 5; dx <= 7; dx++) rim.Set(dx, 16, dx == 6 ? BrassMid : BrassDk);
            if (!lastStand) { rim.Set(w - 7, 16, BrassMid); rim.Set(w - 6, 16, BrassDk); }

            // 4) 下部露出真鍮ガラス管 (dy=17..26)
            const int tubeX0 = 5;
            int tubeX1 = w - 6;
            int innerW = tubeX1 - tubeX0 + 1;
            effW = lastStand ? innerW / 2 : innerW;

            // 左真鍮エンドキャップ (dx=1..4, dy=17..26)
            for (int dy = 17; dy <= 26; dy++)
            {
                int ly = dy - 17;
                bool top = ly == 0, bot = ly == 9;
                for (int dx = 0; dx < 4; dx++)
                {
                    if ((top || bot) && dx == 0) continue;
                    Color32 fc = top ? BrassHi : bot ? BrassShadow
                        : ly == 1 ? (dx == 0 ? BrassHi : dx == 3 ? BrassDk : BrassMid)
                        : (ly == 8 && dx == 0) ? BrassShadow
                        : (ly == 4 && dx == 2) ? BrassSpec
                        : (ly == 5 && dx == 2) ? BrassDk
                        : dx == 3 ? BrassMid : BrassDk;
                    rim.Set(1 + dx, dy, fc);
                }
            }

            // 上下露出真鍮レール + ガラス背景
            int railEnd = tubeX0 + effW;
            for (int dx = tubeX0; dx < railEnd; dx++)
            {
                int rel = dx - tubeX0;
                bool isTick = !lastStand && (rel == innerW / 4 || rel == innerW / 2 || rel == (3 * innerW) / 4);
                rim.Set(dx, 18, (lastStand && rel >= effW - 3) ? BrassSpec : BrassHi);
                rim.Set(dx, 25, isTick ? BrassMid : BrassShadow);
                Color32 gbg = lastStand ? GlassBgAmber : GlassBgRuby;
                for (int dy = 19; dy <= 24; dy++) rim.Set(dx, dy, gbg);
            }

            if (!lastStand)
            {
                for (int dy = 17; dy <= 26; dy++)
                {
                    int ly = dy - 17;
                    bool top = ly == 0, bot = ly == 9;
                    for (int dx = 0; dx < 4; dx++)
                    {
                        if ((top || bot) && dx == 3) continue;
                        Color32 fc = top ? BrassHi : bot ? BrassShadow
                            : ly == 1 ? (dx == 3 ? BrassHi : dx == 0 ? BrassDk : BrassMid)
                            : (ly == 8 && dx == 3) ? BrassShadow
                            : (ly == 4 && dx == 1) ? BrassSpec
                            : (ly == 5 && dx == 1) ? BrassDk
                            : dx == 0 ? BrassMid : BrassDk;
                        rim.Set(w - 5 + dx, dy, fc);
                    }
                }
            }
            else
            {
                int sx = tubeX0 + effW;
                rim.Set(sx, 18, BrassSpec); rim.Set(sx + 1, 18, BrassHi); rim.Set(sx + 2, 17, BrassMid); rim.Set(sx + 3, 17, BrassDk);
                rim.Set(sx, 25, BrassHi);   rim.Set(sx + 1, 25, BrassMid); rim.Set(sx + 2, 25, BrassDk); rim.Set(sx + 3, 26, BrassShadow); rim.Set(sx + 4, 26, BrassShadow);
            }

            rim.BlitWithJustGuardGlow(dst, x, y, w + 6, 30, Edge, justGuardGlow, tSec);

            // ハート & 数値テキスト (dy=4..13 に均等 1px 上下余白)
            var hrt = Game2DKit.HeartIcon(lastStand);
            if (hrt != null) dst.Sprite(hrt, x + 4, y + 3);
            dst.Text(hs, x + hpNumX, y + 3, lastStand ? Gold2 : Bone);
            dst.Text(ms, x + hpNumX + Game2DJpFont.Width(hs), y + 3, new Color32(162, 150, 132, 255));

            tubeX = x + tubeX0;
            tubeY = y + 19;
        }

        // =========================================================================
        //  5. ANALOG MECHANICAL ROLLING-DRUM DIGIT COUNTERS (v5/v6/v8 確定)
        // =========================================================================

        public struct AnalogDrumState
        {
            public int fromVal;
            public int targetVal;
            public float rollT;
            public bool initialized;
            public const float RollDur = 0.22f;

            public bool IsRolling => initialized && fromVal != targetVal && rollT < RollDur;

            public void SyncImmediate(int val)
            {
                fromVal = val; targetVal = val; rollT = RollDur; initialized = true;
            }

            public bool Step(float dt, int val)
            {
                if (!initialized) { SyncImmediate(val); return false; }
                if (val != targetVal)
                {
                    // 進行中に再変化した場合は現在の遷移先を起点にして滑らかへ繋ぐ
                    fromVal = IsRolling ? targetVal : fromVal;
                    targetVal = val;
                    rollT = 0f;
                    return true;
                }
                if (fromVal != targetVal)
                {
                    rollT += dt;
                    if (rollT >= RollDur)
                    {
                        fromVal = targetVal;
                        rollT = RollDur;
                        return true;
                    }
                    return true;
                }
                return false;
            }

            public float RollFrac => !IsRolling ? 0f : SmoothStep(rollT / RollDur);
            private static float SmoothStep(float u) { u = Mathf.Clamp01(u); return u * u * (3f - 2f * u); }
        }

        private static readonly Color32[] GoldDrumRows =
        {
            new Color32( 9,  7,  6, 255), new Color32(18, 14,  9, 255), new Color32(28, 22, 13, 255), new Color32(38, 30, 17, 255),
            new Color32(46, 36, 20, 255), new Color32(48, 38, 22, 255), new Color32(42, 33, 19, 255), new Color32(38, 30, 17, 255),
            new Color32(32, 25, 15, 255), new Color32(26, 20, 12, 255), new Color32(18, 14,  9, 255), new Color32(12,  9,  7, 255),
            new Color32( 8,  6,  5, 255),
        };

        private static readonly Color32[] SteelDrumRows =
        {
            new Color32( 9,  9, 11, 255), new Color32(16, 15, 16, 255), new Color32(24, 22, 21, 255), new Color32(32, 30, 27, 255),
            new Color32(38, 36, 32, 255), new Color32(40, 38, 34, 255), new Color32(36, 34, 30, 255), new Color32(32, 30, 27, 255),
            new Color32(27, 25, 23, 255), new Color32(22, 20, 19, 255), new Color32(16, 15, 16, 255), new Color32(11, 10, 12, 255),
            new Color32( 8,  8, 10, 255),
        };

        /// <summary>8×13 円筒オドメーター数字ドラム 1 桁分を描く (上下スリット曲面シェーディング＋縦回転ロール対応)。</summary>
        public static void DrawDrumCell(PixTarget dst, int x, int y, char ch, bool goldStyle, bool dim, char? rollNext, float rollFrac, Color32? activeColOverride = null)
        {
            var rows = goldStyle ? GoldDrumRows : SteelDrumRows;
            Color32 activeCol = activeColOverride ?? (goldStyle ? Gold2 : Bone);
            Color32 fgMain = dim ? (goldStyle ? new Color32(154, 128, 76, 255) : new Color32(116, 110, 100, 255)) : activeCol;

            for (int dy = 0; dy < 13; dy++)
            {
                Color32 c = rows[dy];
                dst.Put(x,     y + dy, ScaleRgb(c, 0.78f));
                dst.Put(x + 7, y + dy, ScaleRgb(c, 0.72f));
                for (int dx = 1; dx < 7; dx++) dst.Put(x + dx, y + dy, c);
            }

            if (rollNext.HasValue && rollFrac > 0.01f)
            {
                int shift = Mathf.RoundToInt(rollFrac * 12f);
                StampCurvedDigit(dst, x, y, ch, 1 - shift, fgMain);
                StampCurvedDigit(dst, x, y, rollNext.Value, 1 + 12 - shift, activeCol);
            }
            else
            {
                StampCurvedDigit(dst, x, y, ch, 1, fgMain);
            }
        }

        private static void StampCurvedDigit(PixTarget dst, int x, int y, char dch, int yOff, Color32 colBase)
        {
            if (!Game2DJpFont.TryGetGlyph(dch, out byte adv, out ushort[] glyphRows) || glyphRows == null) return;
            int ox = x + (8 - adv) / 2 + 1;
            for (int r = 0; r < glyphRows.Length; r++)
            {
                int bits = glyphRows[r];
                if (bits == 0) continue;
                int dy = r + yOff;
                if (dy < 0 || dy >= 13) continue;
                float f = (dy == 0 || dy == 12) ? 0.38f : (dy == 1 || dy == 11) ? 0.68f : (dy == 2 || dy == 10) ? 0.88f : 1f;
                Color32 sc = ScaleRgb(colBase, f);
                for (int i = 0; i < 16; i++)
                {
                    if (((bits >> (15 - i)) & 1) == 0) continue;
                    int px = ox + i;
                    if (px >= x + 1 && px <= x + 6) dst.Put(px, y + dy, sc);
                }
            }
        }

        /// <summary>左上アナログ機械式ターンドラムカウンタ (h=19・3桁〜4桁自動拡張・回転ロール・+N/近道N回対応)。</summary>
        public static int DrawAnalogTurnCounter(PixTarget dst, int x, int y, AnalogDrumState drum, string plusStr, string freeStr)
        {
            int curVal = Mathf.Max(0, drum.IsRolling ? drum.fromVal : drum.targetVal);
            int nxtVal = Mathf.Max(0, drum.targetVal);
            int nd = Mathf.Max(3, Mathf.Max(curVal.ToString().Length, nxtVal.ToString().Length));
            string sCur = curVal.ToString().PadLeft(nd, '0');
            string sNxt = nxtVal.ToString().PadLeft(nd, '0');
            float frac = drum.RollFrac;

            int drumsW = nd * 8 + (nd - 1);
            int lblW = Game2DJpFont.Width("ターン");
            int plusW = string.IsNullOrEmpty(plusStr) ? 0 : Game2DJpFont.Width(plusStr) + 3;
            int freeW = string.IsNullOrEmpty(freeStr) ? 0 : Game2DJpFont.Width(freeStr) + 4;
            int tw = 5 + lblW + 4 + drumsW + 4 + plusW + freeW + 3;

            int dx0 = 5 + lblW + 3;
            var rim = AcquireRim(tw + 2, 21);
            for (int dy = 1; dy <= 17; dy++)
                for (int dx = 1; dx < tw - 1; dx++)
                {
                    if ((dy == 1 || dy == 17) && (dx == 1 || dx == tw - 2)) continue;
                    Color32 col = dy == 1 ? IronHi : dy == 17 ? IronDark : dx == 1 ? (dy < 12 ? IronMid : IronDark) : dx == tw - 2 ? IronDark : new Color32(24, 25, 27, 255);
                    rim.Set(dx, dy, col);
                }
            rim.Set(2, 2, BrassMid);
            rim.Set(tw - 3, 2, BrassMid);
            for (int dy = 2; dy <= 16; dy++)
                for (int dx = dx0; dx < dx0 + drumsW + 2; dx++)
                {
                    Color32 col = dy == 2 ? Edge : dy == 16 ? IronMid : (dx == dx0 || dx == dx0 + drumsW + 1) ? IronDark : Edge;
                    rim.Set(dx, dy, col);
                }
            rim.BlitWithRim(dst, x, y, tw + 2, 21, Edge);

            int ty = y + (19 - Game2DJpFont.Cell + 1) / 2;
            dst.Text("ターン", x + 5, ty, DimC);

            bool sigStarted = false;
            for (int idx = 0; idx < nd; idx++)
            {
                char ch = sCur[idx], nx = sNxt[idx];
                if (ch != '0' || idx == nd - 1) sigStarted = true;
                int cx = x + dx0 + 1 + idx * 9;
                bool rollThis = frac > 0.01f && ch != nx;
                DrawDrumCell(dst, cx, y + 3, ch, goldStyle: false, dim: !sigStarted, rollNext: rollThis ? nx : (char?)null, rollFrac: rollThis ? frac : 0f);
                if (idx < nd - 1)
                {
                    for (int dy = 3; dy <= 15; dy++)
                        dst.Put(cx + 8, y + dy, (dy == 3 || dy == 15) ? BrassDk : (dy >= 5 && dy <= 11) ? IronMid : IronDark);
                }
            }

            int tx = x + dx0 + drumsW + 4;
            if (!string.IsNullOrEmpty(plusStr)) { tx += dst.Text(plusStr, tx, ty, Gold) + 3; }
            if (!string.IsNullOrEmpty(freeStr)) { dst.Text(freeStr, tx, ty, Gold); }
            return tw;
        }

        /// <summary>右上アナログ機械式ゴールドドラム金庫 (右端 rx・Kenney K2 (41,4) ui_coin + 4〜5 ドラム + 刻印真鍮 G キャップ)。</summary>
        public static int DrawAnalogGoldCounter(PixTarget dst, int rx, int y, AnalogDrumState drum, Color32? flashCol, out int leftX)
        {
            var coinSpr = Game2DKit.UiIcon("coin");
            int activeCoinW = coinSpr != null ? Mathf.Max(10, coinSpr.w - 2) : 12; // ui_coin 14x12 -> active 12x10
            int activeCoinH = coinSpr != null ? Mathf.Max(8, coinSpr.h - 2) : 10;

            int curVal = Mathf.Max(0, drum.IsRolling ? drum.fromVal : drum.targetVal);
            int nxtVal = Mathf.Max(0, drum.targetVal);
            int nd = Mathf.Max(4, Mathf.Max(curVal.ToString().Length, nxtVal.ToString().Length));
            string sCur = curVal.ToString().PadLeft(nd, '0');
            string sNxt = nxtVal.ToString().PadLeft(nd, '0');
            float frac = drum.RollFrac;

            int drumsW = nd * 8 + (nd - 1);
            int dx0 = 4 + activeCoinW + 2;
            int gx0 = dx0 + drumsW + 2;
            int gw = gx0 + 10 + 3;
            int x = rx - gw;
            leftX = x;

            var rim = AcquireRim(gw + 2, 21);
            for (int dy = 1; dy <= 17; dy++)
                for (int dx = 1; dx < gw - 1; dx++)
                {
                    if ((dy == 1 || dy == 17) && (dx == 1 || dx == gw - 2)) continue;
                    Color32 col;
                    if (dy == 1) col = (dx == 2 || dx == gw - 3) ? BrassSpec : BrassHi;
                    else if (dy == 17) col = BrassShadow;
                    else if (dx == 1) col = dy < 10 ? BrassHi : BrassMid;
                    else if (dx == gw - 2) col = dy < 10 ? BrassMid : BrassDk;
                    else if (dx >= gx0)
                        col = dy == 2 ? BrassHi : dy == 16 ? BrassShadow : dx == gx0 ? BrassDk : new Color32(46, 34, 18, 255);
                    else
                        col = new Color32(24, 18, 12, 255);
                    rim.Set(dx, dy, col);
                }
            rim.Set(2, 2, BrassSpec);
            rim.Set(gw - 3, 2, BrassSpec);
            for (int dy = 2; dy <= 16; dy++)
                for (int dx = dx0; dx < dx0 + drumsW + 2; dx++)
                {
                    Color32 col = dy == 2 ? Edge : dy == 16 ? BrassMid : (dx == dx0 || dx == dx0 + drumsW + 1) ? BrassDk : Edge;
                    rim.Set(dx, dy, col);
                }
            rim.BlitWithRim(dst, x, y, gw + 2, 21, Edge);

            // Kenney K2 (41, 4) 14x12 (active 12x10 + 1px shadow pad) を上下中央配置
            if (coinSpr != null)
            {
                int cy = y + (19 - activeCoinH) / 2;
                dst.Sprite(coinSpr, x + 3, cy - 1);
            }
            else
            {
                dst.Rect(x + 5, y + 5, 8, 8, Gold);
            }

            bool sigStarted = false;
            for (int idx = 0; idx < nd; idx++)
            {
                char ch = sCur[idx], nx = sNxt[idx];
                if (ch != '0' || idx == nd - 1) sigStarted = true;
                int cx = x + dx0 + 1 + idx * 9;
                bool rollThis = frac > 0.01f && ch != nx;
                DrawDrumCell(dst, cx, y + 3, ch, goldStyle: true, dim: !sigStarted, rollNext: rollThis ? nx : (char?)null, rollFrac: rollThis ? frac : 0f, activeColOverride: flashCol);
                if (idx < nd - 1)
                {
                    for (int dy = 3; dy <= 15; dy++)
                        dst.Put(cx + 8, y + dy, (dy >= 5 && dy <= 10) ? BrassHi : BrassDk);
                }
            }
            dst.Text("G", x + gx0 + 2, y + 4, flashCol ?? Gold);
            return gw;
        }

        /// <summary>ユーザー承認 10×14 物資キャニスター (ui_provision.png.bytes) を描く。empty=true で v9 準拠の脱彩クールトープ版へ変換する。</summary>
        public static void DrawProvisionCanister(PixTarget dst, int ox, int oy, bool empty = false)
        {
            var src = Game2DKit.UiIcon("provision");
            if (src == null || src.px == null) return;
            for (int y = 0; y < src.h; y++)
            {
                int row = y * src.w;
                for (int x = 0; x < src.w; x++)
                {
                    var c = src.px[row + x];
                    if (c.a < 128) continue;
                    if (!empty)
                    {
                        dst.Put(ox + x, oy + y, new Color32(c.r, c.g, c.b, 255));
                    }
                    else if (c.r <= 24 && c.g <= 24 && c.b <= 24)
                    {
                        dst.Put(ox + x, oy + y, new Color32(c.r, c.g, c.b, 255));
                    }
                    else
                    {
                        float lum = c.r * 0.30f + c.g * 0.59f + c.b * 0.11f;
                        dst.Put(ox + x, oy + y, new Color32(
                            (byte)Mathf.Min(255, (int)(lum * 0.72f + 12f)),
                            (byte)Mathf.Min(255, (int)(lum * 0.65f + 10f)),
                            (byte)Mathf.Min(255, (int)(lum * 0.58f + 10f)), 255));
                    }
                }
            }
        }

        public static void DrawProvisionCanister(KitPix p, int ox, int oy, bool empty = false)
            => DrawProvisionCanister(new PixTarget(p), ox, oy, empty);

        // =========================================================================
        //  6. PURE CLASSIFICATION & FORMATTING HELPERS (EditMode テスト対象)
        // =========================================================================

        public enum HeatStage { Cool = 0, Warm = 1, Danger = 2 }

        /// <summary>
        /// 臨界 (Heat) ゲージの 3 段階熱曲線分類:
        ///   - ratio &lt; 0.50 : Cool (冷却・煙なし・振動なし)
        ///   - 0.50 &lt;= ratio &lt; 0.90 : Warm (中熱・赤熱控えめ・煙少なめ・振動なし)
        ///   - ratio &gt;= 0.90 : Danger (危険・強赤熱・濃煙蒸気・内筒のみ縦振動)
        /// </summary>
        public static HeatStage ClassifyHeatStage(int meter, int thresh)
        {
            if (thresh <= 0) return HeatStage.Cool;
            float ratio = meter / (float)thresh;
            if (ratio >= 0.90f) return HeatStage.Danger;
            if (ratio >= 0.50f) return HeatStage.Warm;
            return HeatStage.Cool;
        }

        /// <summary>
        /// 航行 HUD 4 段階収縮気圧計のコンパクト数値と進捗割合 (0..1) を算出する。
        /// 累積不安定閾値: 18/30 -> 42/45 -> 52/60 -> 62/65 -> 最大 (Turns モードは 残NT / 最大)。
        /// </summary>
        public static void FormatBarometerReadout(bool stormMode, bool instabilityMode, int stormPhase, int instability, int turnsToNext, out string compactVal, out float progressFrac)
        {
            if (!stormMode) { compactVal = null; progressFrac = 0f; return; }
            if (stormPhase >= 4) { compactVal = "最大"; progressFrac = 1f; return; }
            if (instabilityMode)
            {
                int nextThresh = Mathf.Max(1, instability + Mathf.Max(0, turnsToNext));
                compactVal = instability + "/" + nextThresh;
                progressFrac = Mathf.Clamp01(instability / (float)nextThresh);
                return;
            }
            compactVal = "残" + Mathf.Max(0, turnsToNext) + "T";
            progressFrac = Mathf.Clamp01(stormPhase / 4f);
        }

        /// <summary>航行 HUD 気圧計のホバー 2 行目ディスパッチ文を構築する。</summary>
        public static string FormatBarometerHoverText(string weatherName, string weatherEffect, bool stormMode, bool instabilityMode, int stormPhase, int turnsToNext)
        {
            if (!stormMode) return weatherName + ": " + weatherEffect;
            if (stormPhase >= 4) return weatherName + "(最大収縮): " + weatherEffect;
            string unit = instabilityMode ? "不安定あと" + Mathf.Max(0, turnsToNext) : "あと" + Mathf.Max(0, turnsToNext) + "ターン";
            if (stormPhase <= 0) return weatherName + "(崩壊まで" + unit + "): " + weatherEffect;
            return weatherName + "(収縮" + stormPhase + "/4・次の収縮まで" + unit + "): " + weatherEffect;
        }
    }
}
