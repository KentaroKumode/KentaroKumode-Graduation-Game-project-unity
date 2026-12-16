using System;
using System.Collections.Generic;
using ItemSystem;
using UI.Game2D.Battle;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 休憩画面 (Plan A・承認版 v5/v7) および 4 行動儀式演出の専用ピクセルアート描画・ステートマシンモジュール:
    /// <list type="bullet">
    /// <item>ピクセルパーフェクト焚き火 (8 コマ手打ち炎・<c>rest_bg.png.bytes</c> 原格子 <c>x=even, y=ODD</c> 厳密ロック) + 2 光源 2×2 Ordered-Bayer 呼吸光</item>
    /// <item>Plan A クローム (金貨なし上部 HUD: ルビー/琥珀バイアル + ユーザー 10×14 携行缶 + 鋳鉄素材板 / 鍛造水平詳細レール / 真円 29×29 メダリオン＆18×18 統一アイコン付き赤銅・鋳鉄道具札)</item>
    /// <item>公式レアリティ表記 (<c>銀 / 銀+ / 金 / 伝説</c> + 5×5 宝石・開発用 <c>T2/T3/T4</c> は一切出さない)</item>
    /// <item>儀式 1: 一体型 254×28 真鍮ルビー(背水の陣: 琥珀) サイトゲージ HP 回復演出</item>
    /// <item>儀式 2: 鞄 (16,32) 飛び出し → 96×96 武器 3 打厳密 2×2 放射集中線衝撃波 (<c>240×135</c> 論理格子・1×1 混在ゼロ) → 鞄収納バウンス</item>
    /// </list>
    /// </summary>
    public static class Game2DRestFx
    {
        // =====================================================================
        //  1. 承認コアパレット (render_rest_v1_ab / v2 / v5 / v7 厳密一致)
        // =====================================================================

        public static readonly Color32 Edge        = new Color32( 10,   8,  10, 255);
        public static readonly Color32 Bone        = new Color32(244, 236, 218, 255);
        public static readonly Color32 DimC        = new Color32(158, 146, 128, 255);
        public static readonly Color32 DimDk       = new Color32(114, 102,  88, 255);
        public static readonly Color32 Gold        = new Color32(232, 186,  72, 255);
        public static readonly Color32 Gold2       = new Color32(248, 214, 104, 255);
        public static readonly Color32 WhiteGold   = new Color32(255, 250, 224, 255);
        public static readonly Color32 PureWhite   = new Color32(255, 255, 255, 255);
        public static readonly Color32 GreenHi     = new Color32(156, 220, 144, 255);
        public static readonly Color32 RedWarn     = new Color32(236,  92,  76, 255);

        // Burnished Copper (回復系道具札)
        public static readonly Color32 CopSpec     = new Color32(248, 198, 140, 255);
        public static readonly Color32 CopHi       = new Color32(208, 134,  76, 255);
        public static readonly Color32 CopMid      = new Color32(156,  86,  44, 255);
        public static readonly Color32 CopDk       = new Color32(104,  52,  28, 255);
        public static readonly Color32 CopDeep     = new Color32( 64,  30,  18, 255);
        public static readonly Color32 CopBodyHi   = new Color32( 68,  42,  30, 255);
        public static readonly Color32 CopBody     = new Color32( 50,  30,  22, 255);
        public static readonly Color32 CopBodyDk   = new Color32( 34,  20,  16, 255);

        // Forged Cast-Iron (鍛錬系道具札・水平レール・素材板)
        public static readonly Color32 IronSpec    = new Color32(196, 204, 212, 255);
        public static readonly Color32 IronHi      = new Color32(138, 144, 152, 255);
        public static readonly Color32 IronMid     = new Color32( 92,  96, 106, 255);
        public static readonly Color32 IronDk      = new Color32( 58,  60,  70, 255);
        public static readonly Color32 IronDeep    = new Color32( 36,  38,  46, 255);
        public static readonly Color32 IronBodyHi  = new Color32( 44,  44,  52, 255);
        public static readonly Color32 IronBody    = new Color32( 32,  32,  40, 255);
        public static readonly Color32 IronBodyDk  = new Color32( 22,  22,  28, 255);

        // 公式レアリティ色 (Game2DShopView.cs / render_rest_v5_jagged3.py 一致)
        public static readonly Color32 NameBronze    = new Color32(216, 156, 104, 255);
        public static readonly Color32 NameSilver    = new Color32(212, 224, 232, 255);
        public static readonly Color32 NameGold      = new Color32(242, 200,  80, 255);
        public static readonly Color32 NameLegendary = new Color32(232, 156, 255, 255);
        public static readonly Color32 BronzeDeep    = new Color32( 58,  34,  20, 255);
        public static readonly Color32 SilvDeep      = new Color32( 40,  46,  56, 255);
        public static readonly Color32 GoldDeep      = new Color32( 78,  54,  14, 255);
        public static readonly Color32 LegDeep       = new Color32( 68,  28,  92, 255);
        public static readonly Color32 LegMid        = new Color32(176,  88, 228, 255);
        public static readonly Color32 LegSpec       = new Color32(250, 222, 255, 255);

        // 翡翠刻印 (カード強化儀式)
        public static readonly Color32 EmerSpec      = new Color32(232, 255, 236, 255);
        public static readonly Color32 EmerHi        = new Color32(134, 246, 152, 255);
        public static readonly Color32 EmerMid       = new Color32( 64, 188,  98, 255);
        public static readonly Color32 EmerDk        = new Color32( 28,  98,  52, 255);
        public static readonly Color32 EmerDeep      = new Color32( 14,  48,  28, 255);

        // 深紅機械式ターゲットキャリッジ
        private static readonly Color32 BrassDeep    = new Color32( 84,  62,  32, 255);
        private static readonly Color32 CrimSpec     = new Color32(255, 198, 174, 255);
        private static readonly Color32 CrimHi       = new Color32(238,  78,  58, 255);
        private static readonly Color32 CrimMid      = new Color32(186,  42,  34, 255);
        private static readonly Color32 CrimDk       = new Color32(114,  22,  22, 255);

        public static readonly int[] Bayer4 =
        {
             0,  8,  2, 10,
            12,  4, 14,  6,
             3, 11,  1,  9,
            15,  7, 13,  5,
        };

        // =====================================================================
        //  2. ピクセルパーフェクト焚き火 (x=even, y=ODD) & 2 光源呼吸光
        // =====================================================================

        public const int CampfireAnchorX = 152;
        public const int CampfireAnchorY = 73;
        public const int CampfireFrameCount = 8;

        // rest_bg.png.bytes から直接抽出した 5 原色
        private static readonly Color32 FireW = new Color32(249, 226, 144, 255);
        private static readonly Color32 FireY = new Color32(246, 201, 123, 255);
        private static readonly Color32 FireO = new Color32(248, 185,  69, 255);
        private static readonly Color32 FireR = new Color32(206,  90,  70, 255);
        private static readonly Color32 FireD = new Color32(186, 125,  69, 255);

        public static readonly string[][] CampfireFrames8 =
        {
            new[] {
                "......d......", "......Y......", ".....YO......", ".....OW......",
                "....OOY......", "....OOO..O...", ".O..OOWO.O...", ".OOOOOWO.OO..",
                ".ROOOWWOOOR..", "..OOOWWWOYO..", ".OOWWWWWWWOO.", ".OWWOOWWWOOO.",
                "..OOWWWWWWOO.",
            },
            new[] {
                ".....d.......", "......Y..d...", ".....O.......", ".....YO......",
                "....OOWO.....", ".d..OOWO..O..", ".O.OOOWO.OO..", ".OOOOOWOOOO..",
                ".OOOWWWWWOO..", ".ROOWWWWOORO.", ".OOWWWWWWWOO.", ".OWWWOWWWOOO.",
                "..OOWWWWWWOO.",
            },
            new[] {
                ".......d.....", "......Y......", "......OY.....", "......WO.....",
                ".....OOWO..d.", "...O.OOYO..O.", "..OO.OOWO.OO.", "..OOOOWWOOOO.",
                ".ROOOWWWWOOR.", "..OOWWWWWOO..", ".OOWWWWWWWOO.", ".OWWOOWWWOOO.",
                "..OOWWWWWWOO.",
            },
            new[] {
                "........d....", ".......Y.....", "......YO.....", ".....OOW.....",
                "..d..OOWO....", "..O.OOOWO.O..", "..OOOOWWO.OO.", ".ROOOWWWOOOO.",
                "..OOWWWWWOO..", ".OOOWWWWOORO.", ".OOWWWWWWWOO.", ".OWWWOWWWOOO.",
                "..OOWWWWWWOO.",
            },
            new[] {
                ".............", "......d......", ".....YO......", ".....OOW.....",
                "....OOWO..d..", ".O..OOWOO.O..", ".OO.OOWWO.OO.", ".OOOOOWWWOOO.",
                ".ROOWWWWWWOR.", "..OOWWWWWWOO.", ".OOWWWWWWWOO.", ".OWWWOWWWOOO.",
                "..OOWWWWWWOO.",
            },
            new[] {
                ".....Y.......", ".....O...d...", "....OY.......", "....OWO......",
                ".d..OOWO.....", ".O..OOOWO.O..", ".OO.OOWWO.OO.", ".OOOOOWWOOOO.",
                ".OOOWWWWWOO..", ".ROOWWWWOORO.", ".OOWWWWWWWOO.", ".OWWOOWWWOOO.",
                "..OOWWWWWWOO.",
            },
            new[] {
                "......Y......", "......O......", ".....OY...d..", ".....OWO.....",
                "....OOWO.....", "..O.OOOWO.O..", "..OO.OOWO.OO.", ".ROOOOWWOOOO.",
                "..OOWWWWWOO..", "..OOWWWWOOR..", ".OOWWWWWWWOO.", ".OWWWOWWWOOO.",
                "..OOWWWWWWOO.",
            },
            new[] {
                "......d......", ".....Y.......", ".....OY......", ".....OOW.....",
                "....OOWO.....", ".O..OOWO..O..", ".OO.OOWWO.OO.", ".OOOOOWWOOOO.",
                ".ROOOWWWWOOR.", "..OOWWWWWOO..", ".OOWWWWWWWOO.", ".OWWOOWWWOOO.",
                "..OOWWWWWWOO.",
            },
        };

        private readonly struct PpEmberSeed
        {
            public readonly int xBase, ampCells, maxH;
            public readonly float phase, speed;
            public PpEmberSeed(int xb, float ph, float spd, int amp, int mh)
            { xBase = xb; phase = ph; speed = spd; ampCells = amp; maxH = mh; }
        }

        private static readonly PpEmberSeed[] PpEmberSeeds =
        {
            new PpEmberSeed(160, 0.04f, 18.0f, 2, 46),
            new PpEmberSeed(166, 0.22f, 22.0f, 3, 52),
            new PpEmberSeed(156, 0.41f, 16.0f, 2, 40),
            new PpEmberSeed(170, 0.58f, 20.0f, 3, 48),
            new PpEmberSeed(164, 0.76f, 24.0f, 2, 54),
            new PpEmberSeed(162, 0.90f, 17.0f, 2, 42),
        };

        private static KitSrc _cleanBgSrcRef;
        private static Color32[] _cleanBgPx;
        private static float[] _ppFireDist;
        private static float[] _ppLantDist;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _cleanBgSrcRef = null;
            _cleanBgPx = null;
            _ppFireDist = null;
            _ppLantDist = null;
            _profCache.Clear();
            _weaponOcc = null;
        }

        public static int CampfireFrameIndex(float tSec)
        {
            int idx = Mathf.FloorToInt(tSec * 8f) % CampfireFrameCount;
            return idx < 0 ? idx + CampfireFrameCount : idx;
        }

        public static float CampfireWave(float tSec)
        {
            float w = 0.52f * Mathf.Sin(tSec * 3.1f)
                    + 0.28f * Mathf.Sin(tSec * 6.7f + 0.9f)
                    + 0.20f * Mathf.Sin(tSec * 11.3f + 2.1f);
            return Mathf.Clamp(w, -1f, 1f);
        }

        public static float LanternWave(float tSec)
        {
            float w = 0.68f * Mathf.Sin(tSec * 1.85f + 1.4f)
                    + 0.32f * Mathf.Sin(tSec * 3.7f + 0.3f);
            return Mathf.Clamp(w, -1f, 1f);
        }

        private static float SmoothStep01(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }

        private static void EnsurePpFields()
        {
            if (_ppFireDist != null) return;
            _ppFireDist = new float[240 * 135];
            _ppLantDist = new float[240 * 135];
            for (int by = 0; by < 135; by++)
            {
                float py = by * 2 + 1;
                float fdy = (py - 91f) / 114f;
                float ldy = (py - 43f) / 92f;
                int row = by * 240;
                for (int bx = 0; bx < 240; bx++)
                {
                    float px = bx * 2;
                    float fdx = (px - 164f) / 168f;
                    float ldx = (px - 278f) / 108f;
                    _ppFireDist[row + bx] = Mathf.Sqrt(fdx * fdx + fdy * fdy);
                    _ppLantDist[row + bx] = Mathf.Sqrt(ldx * ldx + ldy * ldy);
                }
            }
        }

        private static Color32[] GetCleanCampBg(KitSrc src)
        {
            if (src == null || src.px == null || src.w != 480 || src.h != 270) return null;
            if (_cleanBgSrcRef == src && _cleanBgPx != null) return _cleanBgPx;
            var clean = new Color32[480 * 270];
            Array.Copy(src.px, clean, clean.Length);
            // 静的焼き込み炎 (x=152..177 even, y=75..98 odd pairs) を厳密な岩壁暗色で消去
            for (int gy = 75; gy < 99; gy += 2)
            {
                for (int gx = 152; gx < 178; gx += 2)
                {
                    var c = clean[gy * 480 + gx];
                    bool isFlame = (c.r > 230 && c.g > 165)
                                || (c.r == 206 && c.g == 90)
                                || ((gx == 162 || gx == 164) && gy <= 85 && c.r > 180);
                    if (!isFlame) continue;
                    Color32 bgC = (gy <= 79 && gx < 162) ? new Color32(63, 46, 53, 255)
                                : (gy <= 93 ? new Color32(20, 22, 28, 255) : new Color32(63, 46, 53, 255));
                    for (int dy = 0; dy < 2; dy++)
                        for (int dx = 0; dx < 2; dx++)
                            clean[(gy + dy) * 480 + (gx + dx)] = bgC;
                }
            }
            _cleanBgSrcRef = src;
            _cleanBgPx = clean;
            return _cleanBgPx;
        }

        /// <summary>
        /// <c>rest_bg.png.bytes</c> の原 2×2 格子 (<c>x=even, y=ODD</c>) へ完全ロックした焚き火 8 コマ・火の粉・ランタン・2 光源 Bayer 光を描画する。
        /// </summary>
        public static void DrawPixelPerfectRestBg(KitPix p, float tSec, int yLimit = 164, bool drawEmbers = true, bool dimmedForDeck = false)
        {
            if (p == null || p.px == null) return;
            var src = Game2DKit.Art("rest_bg");
            var clean = GetCleanCampBg(src);
            if (clean == null || p.w != 480 || p.h != 270)
            {
                if (src != null) p.Sprite(src, 0, 0, p.w, p.h);
                else p.Rect(0, 0, p.w, p.h, new Color32(18, 15, 18, 255));
                return;
            }

            // 1. クリーン済み背景を転送 (KitPix は下が先頭なので行反転コピー)
            for (int y = 0; y < 270; y++)
                Array.Copy(clean, y * 480, p.px, (269 - y) * 480, 480);

            // 2. 厳密 (x=2*bx, y=2*by+1) 格子上の 2 光源 4×4 Ordered-Bayer 呼吸光
            EnsurePpFields();
            float fw = CampfireWave(tSec);
            float lw = LanternWave(tSec);
            float rFire = 1.00f + 0.22f * fw;
            float rLant = 1.00f + 0.26f * lw;

            int limY = Mathf.Clamp(yLimit, 0, 270);
            int byMax = Mathf.Min(134, (limY + 1) / 2);
            const float Steps = 7f;

            for (int by = 0; by < byMax; by++)
            {
                int py0 = by * 2 + 1;
                if (py0 >= limY) break;
                int dRow = by * 240;
                int bRow = (by & 3) * 4;
                for (int bx = 0; bx < 240; bx++)
                {
                    float df = _ppFireDist[dRow + bx];
                    float dl = _ppLantDist[dRow + bx];

                    float uf = SmoothStep01(1f - df / rFire);
                    float uf0 = SmoothStep01(1f - df);
                    float dfVal = (uf - uf0) * 1.38f + uf * fw * 0.24f;

                    float ul = SmoothStep01(1f - dl / rLant);
                    float ul0 = SmoothStep01(1f - dl);
                    float dlVal = (ul - ul0) * 1.35f + ul * lw * 0.24f;

                    float delta = dfVal + dlVal * 0.85f;
                    if (Mathf.Abs(delta) < 0.015f) continue;

                    float qRaw = delta * Steps;
                    float qLo = Mathf.Floor(qRaw);
                    float frac = qRaw - qLo;
                    float thr = (Bayer4[bRow + (bx & 3)] + 0.5f) / 16f;
                    float q = (qLo + (frac > thr ? 1f : 0f)) / Steps;

                    float mulR = Mathf.Clamp(1f + q * 0.60f, 0.70f, 1.34f);
                    float mulG = Mathf.Clamp(1f + q * 0.46f, 0.68f, 1.28f);
                    float mulB = Mathf.Clamp(1f + q * 0.20f, 0.70f, 1.16f);
                    float addR = Mathf.Max(0f, q * 30f);
                    float addG = Mathf.Max(0f, q * 16f);
                    float addB = Mathf.Max(0f, q *  3f);

                    int px0 = bx * 2;
                    for (int dy = 0; dy < 2; dy++)
                    {
                        int py = py0 + dy;
                        if (py >= limY) break;
                        int row = (269 - py) * 480;
                        for (int dx = 0; dx < 2; dx++)
                        {
                            var s = p.px[row + px0 + dx];
                            int nr = (int)(s.r * mulR + addR);
                            int ng = (int)(s.g * mulG + addG);
                            int nb = (int)(s.b * mulB + addB);
                            p.px[row + px0 + dx] = new Color32(
                                (byte)(nr > 255 ? 255 : (nr < 0 ? 0 : nr)),
                                (byte)(ng > 255 ? 255 : (ng < 0 ? 0 : ng)),
                                (byte)(nb > 255 ? 255 : (nb < 0 ? 0 : nb)),
                                255);
                        }
                    }
                }
            }

            // 3. 8 コマ手打ち焚き火炎を厳密 (152 + 2*col, 73 + 2*row) に配置
            var grid = CampfireFrames8[CampfireFrameIndex(tSec)];
            for (int r = 0; r < grid.Length; r++)
            {
                int gy = CampfireAnchorY + r * 2;
                if (gy + 1 >= limY) break;
                string rowStr = grid[r];
                for (int c = 0; c < rowStr.Length; c++)
                {
                    char ch = rowStr[c];
                    if (ch == '.') continue;
                    Color32 fc = ch == 'W' ? FireW : ch == 'Y' ? FireY : ch == 'O' ? FireO : ch == 'R' ? FireR : FireD;
                    p.Rect(CampfireAnchorX + c * 2, gy, 2, 2, fc);
                }
            }

            // 4. 吊りランタン炎芯 2×2 パルス (x=276..281 even, y=39..42 odd pairs)
            if (limY > 43)
            {
                if (lw > 0.25f)
                {
                    p.Rect(276, 39, 6, 2, FireW);
                    p.Rect(278, 41, 4, 2, FireW);
                }
                else if (lw < -0.35f)
                {
                    p.Rect(276, 39, 6, 2, FireO);
                    p.Rect(278, 41, 4, 2, new Color32(217, 157, 82, 255));
                }
            }

            // 5. 厳密 (x=even, y=ODD) 格子ロック上昇 2×2 火の粉
            if (drawEmbers)
            {
                var emberDim = new Color32(122, 54, 42, 255);
                for (int i = 0; i < PpEmberSeeds.Length; i++)
                {
                    var s = PpEmberSeeds[i];
                    float u = (tSec * (s.speed / s.maxH) + s.phase) % 1f;
                    if (u < 0f) u += 1f;
                    int ex = Mathf.RoundToInt((s.xBase + Mathf.Sin(u * 7.5f + s.phase * 10f) * (s.ampCells * 2f)) * 0.5f) * 2;
                    int ey = Mathf.RoundToInt((77f - u * s.maxH - 1f) * 0.5f) * 2 + 1;
                    if (ey < 27 || ey > 75 || ey + 1 >= limY) continue;
                    Color32 col = u < 0.28f ? FireW : u < 0.56f ? FireO : u < 0.82f ? FireR : emberDim;
                    p.Rect(ex, ey, 2, 2, col);
                }
            }

            // 6. TerminalDeckView 用暗幕ビネット (焚き火がカード一覧の背後で静かに息づく)
            if (dimmedForDeck)
            {
                const float lum = 0.27f, veilA = 0.38f, vig = 0.44f;
                const float vr = 11f, vg = 9f, vb = 13f;
                for (int y = 0; y < 270; y++)
                {
                    float dy = (y - 135f) / 135f;
                    int row = (269 - y) * 480;
                    for (int x = 0; x < 480; x++)
                    {
                        float dx = (x - 240f) / 240f;
                        float v = Mathf.Clamp01(1f - vig * Mathf.Max(0f, Mathf.Sqrt(dx * dx + dy * dy) - 0.35f));
                        var sc = p.px[row + x];
                        float r = sc.r * lum * v;
                        float g = sc.g * lum * v;
                        float b = sc.b * lum * v;
                        r += (vr - r) * veilA;
                        g += (vg - g) * veilA;
                        b += (vb - b) * veilA;
                        p.px[row + x] = new Color32(
                            (byte)Mathf.Clamp((int)r, 0, 255),
                            (byte)Mathf.Clamp((int)g, 0, 255),
                            (byte)Mathf.Clamp((int)b, 0, 255),
                            255);
                    }
                }
            }
        }

        // =====================================================================
        //  3. 公式レアリティ表示・5×5 宝石・統一 18×18 行動アイコン & 10×10 素材
        // =====================================================================

        public static string OfficialRarityLabel(ItemRarity rarity, int plus = 0, bool evolved = false)
        {
            string baseLbl = rarity == ItemRarity.BRONZE ? "銅"
                           : rarity == ItemRarity.SILVER ? "銀"
                           : rarity == ItemRarity.GOLD ? "金"
                           : "伝説";
            if (plus > 0) baseLbl += "+";
            if (evolved) baseLbl += " 進化";
            return baseLbl;
        }

        public static Color32 OfficialRarityColor(ItemRarity rarity)
            => rarity == ItemRarity.BRONZE ? NameBronze
             : rarity == ItemRarity.SILVER ? NameSilver
             : rarity == ItemRarity.GOLD ? NameGold
             : NameLegendary;

        public static Color32 OfficialRarityDeep(ItemRarity rarity)
            => rarity == ItemRarity.BRONZE ? BronzeDeep
             : rarity == ItemRarity.SILVER ? SilvDeep
             : rarity == ItemRarity.GOLD ? GoldDeep
             : LegDeep;

        private static readonly string[] GemGrid5 =
        {
            ".OOO.",
            "OHLDO",
            "OLCMO",
            "ODMSO",
            ".OOO.",
        };

        public static void DrawRarityGem5x5(KitPix p, int ox, int oy, ItemRarity rarity)
        {
            Color32 cH, cL, cC, cM, cD, cS;
            if (rarity == ItemRarity.BRONZE)
            {
                cH = new Color32(252, 224, 192, 255); cL = NameBronze; cC = new Color32(188, 126, 80, 255);
                cM = new Color32(150, 92, 54, 255); cD = new Color32(104, 60, 34, 255); cS = new Color32(66, 36, 20, 255);
            }
            else if (rarity == ItemRarity.SILVER)
            {
                cH = new Color32(252, 255, 255, 255); cL = NameSilver; cC = new Color32(176, 194, 210, 255);
                cM = new Color32(132, 148, 166, 255); cD = new Color32(84, 96, 114, 255); cS = new Color32(56, 64, 78, 255);
            }
            else if (rarity == ItemRarity.GOLD)
            {
                cH = WhiteGold; cL = NameGold; cC = new Color32(222, 168, 48, 255);
                cM = new Color32(178, 124, 28, 255); cD = new Color32(122, 78, 18, 255); cS = new Color32(78, 48, 12, 255);
            }
            else
            {
                cH = LegSpec; cL = NameLegendary; cC = LegMid;
                cM = new Color32(138, 56, 192, 255); cD = new Color32(96, 32, 142, 255); cS = new Color32(60, 18, 92, 255);
            }

            for (int dy = 0; dy < 5; dy++)
            {
                string row = GemGrid5[dy];
                for (int dx = 0; dx < 5; dx++)
                {
                    char ch = row[dx];
                    if (ch == '.') continue;
                    Color32 col = ch == 'O' ? Edge : ch == 'H' ? cH : ch == 'L' ? cL : ch == 'C' ? cC : ch == 'M' ? cM : ch == 'D' ? cD : cS;
                    p.Set(ox + dx, oy + dy, col);
                }
            }
        }

        public static int RarityBadgeWidth(string text) => 6 + 5 + 4 + Game2DJpFont.Width(text ?? "") + 6;

        public static void DrawOfficialRarityBadge(KitPix p, int cx, int y, string text, ItemRarity rarity, int pop = 0)
        {
            int w = RarityBadgeWidth(text);
            const int h = 15;
            int x0 = cx - w / 2;
            int y0 = y - pop;
            Color32 bg = OfficialRarityDeep(rarity);
            Color32 baseCol = OfficialRarityColor(rarity);
            Color32 rim = pop > 0 ? (rarity == ItemRarity.LEGENDARY ? LegSpec : WhiteGold) : baseCol;
            Color32 tc = pop > 0 ? (rarity == ItemRarity.LEGENDARY ? LegSpec : WhiteGold) : baseCol;

            p.Rect(x0 - 1, y0 - 1, w + 2, h + 2, Edge);
            p.Rect(x0, y0, w, h, bg);
            p.Rect(x0, y0, w, 1, rim); p.Rect(x0, y0 + h - 1, w, 1, rim);
            p.Rect(x0, y0, 1, h, rim); p.Rect(x0 + w - 1, y0, 1, h, rim);
            DrawRarityGem5x5(p, x0 + 5, y0 + 5, rarity);
            Game2DJpFont.Draw(p, text ?? "", x0 + 14, y0 + 2, tc);
        }

        // 10×10 鋳鉄素材インゴットアイコン (render_rest_v1_ab.py MATERIAL_INGOT_10)
        private static readonly string[] MaterialIngot10 =
        {
            "..........",
            "...####...",
            "..#SSss#..",
            ".#SSssmm#.",
            ".#ssmmdd#.",
            "#SSssmmdd#",
            "#ssmmdddd#",
            "#mmddee##.",
            ".#######..",
            "..........",
        };

        public static void DrawMaterialIngot10(KitPix p, int ox, int oy, bool dim = false)
        {
            for (int y = 0; y < 10; y++)
            {
                string row = MaterialIngot10[y];
                for (int x = 0; x < 10; x++)
                {
                    char ch = row[x];
                    if (ch == '.') continue;
                    Color32 c = ch == '#' ? Edge
                              : ch == 'S' ? new Color32(236, 242, 248, 255)
                              : ch == 's' ? new Color32(184, 194, 206, 255)
                              : ch == 'm' ? new Color32(124, 132, 146, 255)
                              : ch == 'd' ? new Color32( 78,  84,  96, 255)
                              : new Color32( 48,  52,  62, 255);
                    if (dim && ch != '#') c = DimTone(c);
                    p.Set(ox + x, oy + y, c);
                }
            }
        }

        // 5 種統一 18×18 行動アイコン (render_rest_v2_ceremonies.py ICONS_18・全ピクセル半径 <= 10.6px)
        private static readonly string[] IconHeal18 =
        {
            ".......z...z......", "......v...v.......", ".......v...z......", ".....z..v.........",
            "...############...", "..#bBppPPppPPgb#..", ".#b#OOwOYOwOYO#k#.", ".##BBBBbbbgggkk##.",
            "..#Bbbbggggkkkk#..", "...#bgggkkkkkk#...", "....#ggkkkkkk#....", ".....########.....",
            "....#kggggggk#....", "...############...", "..#rR#O#r##O#Rr#..", "...#ROrO#dr#ROr#..",
            "....##########....", "..................",
        };
        private static readonly string[] IconMore18 =
        {
            "......######......", ".....#bBbbgk#.....", "....#b#.v..#k#....", "...#b##########...",
            "..#sSiiiiimmmnn#..", "..#ii#bOOYOOb#n#..", "..#sSiiiiimmmnn#..", "...#iiiimmmmnn#...",
            "....#iimmmmnn#....", ".....##mnnn##.....", "....#R#OYWY#R#....", "...#rROYWWYORr#...",
            "..##rROOYYOORr##..", ".#wd#rROOOORr#dw#.", "..#dd########dd#..", "...###.#rRr#.###..",
            ".......#####......", "..................",
        };
        private static readonly string[] IconForge18 =
        {
            "........W.........", "......W.Y.W.......", ".......#Y#..###...", "......#Ss#.#bBk#..",
            ".....#Ssi##b#k#...", "......###b#k#.....", "........#b#k#.....", "...#######k#......",
            ".##SSSSSSSii####..", "#SSssssiiiimmmnn#.", ".###sssiiiimmnnn#.", "....#ssiiiimmnn#..",
            ".....##iiimnn##...", "......#iimmn#.....", ".....#siimmnn#....", "....#ssiimmmnn#...",
            "...############...", "..................",
        };
        private static readonly string[] IconTrim18 =
        {
            "...........###....", "..........#bBb#...", "..######..#b.#g#..", ".#PPPPPp#..#g#k#..",
            ".#PqqqPp#...#S#...", ".#PpppPp#..#Ss#...", ".#PqqqP#..#Ssi##..", ".#Pppp#..#Ssi#bBb#",
            ".#Pp#p#.#Ssi#b#.#g", ".#P#...#Ssi#..#gk#", "..#...#Ssi#....##.", ".....#Ssi##.......",
            "....#Ssi##p#......", "...#Ssi#..#p#.....", "..#Ssi#...#Pp#....", "..###.....#####...",
            "..................", "..................",
        };
        private static readonly string[] IconUpgrade18 =
        {
            "........W.........", ".......WYW........", "......#WYW#.......", ".....#bBYBb#..W...",
            "..W...#bYb#..WYW..", ".WYW...#b#....W...", "..W..#######......", "....#bBBBBBbk#....",
            "...#b#PPPPP#k#....", "...#B#PpYpP#k#....", "...#B#PYWYp#k#....", "...#b#PpYpP#k#....",
            "...#g#PqqqP#k#....", "...#g#PpppP#k#....", "...#k#PPPPP#k#....", "....#kgggggk#.....",
            ".....#######......", "..................",
        };

        private static Color32 DimTone(Color32 c)
        {
            float lum = c.r * 0.30f + c.g * 0.59f + c.b * 0.11f;
            return new Color32(
                (byte)Mathf.Clamp((int)(lum * 0.56f + 10f), 0, 255),
                (byte)Mathf.Clamp((int)(lum * 0.52f +  9f), 0, 255),
                (byte)Mathf.Clamp((int)(lum * 0.50f +  9f), 0, 255),
                255);
        }

        private static Color32 IconPaletteColor(char ch)
        {
            switch (ch)
            {
                case '#': return Edge;
                case 'W': return WhiteGold;
                case 'Y': return new Color32(255, 224, 108, 255);
                case 'O': return new Color32(242, 146,  44, 255);
                case 'R': return new Color32(202,  64,  34, 255);
                case 'r': return new Color32(138,  34,  24, 255);
                case 'B': return Game2DGaugeArt.BrassSpec;
                case 'b': return Game2DGaugeArt.BrassHi;
                case 'g': return Game2DGaugeArt.BrassMid;
                case 'k': return Game2DGaugeArt.BrassDk;
                case 'C': return CopHi;
                case 'c': return CopMid;
                case 'u': return CopDk;
                case 'w': return new Color32(134,  84,  48, 255);
                case 'd': return new Color32( 84,  50,  30, 255);
                case 'D': return new Color32( 54,  32,  20, 255);
                case 'S': return new Color32(232, 238, 244, 255);
                case 's': return new Color32(176, 184, 196, 255);
                case 'i': return new Color32(118, 124, 138, 255);
                case 'm': return new Color32( 74,  78,  90, 255);
                case 'n': return new Color32( 44,  46,  56, 255);
                case 'P': return new Color32(246, 238, 218, 255);
                case 'p': return new Color32(218, 202, 168, 255);
                case 't': return new Color32(172, 152, 118, 255);
                case 'q': return new Color32(122, 102,  76, 255);
                case 'v': return new Color32(224, 214, 196, 255);
                default:  return new Color32(158, 146, 130, 255); // 'z'
            }
        }

        public static void DrawActionIcon18(KitPix p, string iconKey, int fallbackIndex, int ox, int oy, bool dim)
        {
            string[] grid;
            if (iconKey == "rest_heal") grid = IconHeal18;
            else if (iconKey == "rest_more") grid = IconMore18;
            else if (iconKey == "rest_forge") grid = IconForge18;
            else if (iconKey == "rest_trim") grid = IconTrim18;
            else if (iconKey == "rest_upgrade") grid = IconUpgrade18;
            else grid = fallbackIndex == 0 ? IconHeal18 : fallbackIndex == 1 ? IconMore18 : fallbackIndex == 2 ? IconForge18 : fallbackIndex == 3 ? IconTrim18 : IconUpgrade18;

            for (int y = 0; y < 18; y++)
            {
                string row = grid[y];
                for (int x = 0; x < 18; x++)
                {
                    char ch = row[x];
                    if (ch == '.') continue;
                    Color32 c = IconPaletteColor(ch);
                    if (dim && ch != '#') c = DimTone(c);
                    p.Set(ox + x, oy + y, c);
                }
            }
        }

        // =====================================================================
        //  4. PLAN A クローム (面取り板・真円メダリオン・上部 HUD・水平レール・道具札)
        // =====================================================================

        public static void DrawChamferPlate(
            KitPix p, int x, int y, int w, int h,
            Color32 topBevel, Color32 hiCol, Color32 midCol, Color32 dkCol,
            Color32 bodyHi, Color32 bodyMid, Color32 bodyDk,
            int cut = 2, bool rivets = true, bool shadow = true, Color32? specPin = null)
        {
            var dst = new Game2DGaugeArt.PixTarget(p);
            if (shadow)
            {
                for (int dx = cut + 1; dx < w - cut; dx++)
                {
                    dst.Blend(x + dx, y + h + 1, new Color32(4, 3, 4, 255), 0.48f);
                    dst.Blend(x + dx, y + h + 2, new Color32(4, 3, 4, 255), 0.22f);
                }
            }

            var rim = Game2DGaugeArt.AcquireRim(w + 2, h + 2);
            for (int dy = 0; dy < h; dy++)
            {
                int inset = (dy == 0 || dy == h - 1) ? cut
                          : ((dy == 1 || dy == h - 2) ? Mathf.Max(0, cut - 1) : 0);
                for (int dx = inset; dx < w - inset; dx++)
                {
                    Color32 col;
                    if (dy == 0) col = topBevel;
                    else if (dy == 1) col = (dx < inset + 3 || dx >= w - inset - 3) ? hiCol : midCol;
                    else if (dy == h - 1) col = dkCol;
                    else if (dy == h - 2) col = (dx < inset + 2 || dx >= w - inset - 2) ? dkCol : bodyDk;
                    else if (dx == inset) col = dy < h / 2 ? hiCol : midCol;
                    else if (dx == w - inset - 1) col = dy < h / 2 ? midCol : dkCol;
                    else if (dy == 2) col = bodyHi;
                    else if (dy >= h - 3) col = bodyDk;
                    else col = bodyMid;
                    rim.Set(dx + 1, dy + 1, col);
                }
            }
            rim.BlitWithRim(dst, x - 1, y - 1, w + 2, h + 2, Edge);

            if (rivets && w >= 18 && h >= 14)
            {
                Color32 rcol = specPin ?? topBevel;
                p.Set(x + 3, y + 3, rcol); p.Set(x + 3, y + 4, Edge);
                p.Set(x + w - 4, y + 3, rcol); p.Set(x + w - 4, y + 4, Edge);
                p.Set(x + 3, y + h - 4, rcol); p.Set(x + 3, y + h - 3, Edge);
                p.Set(x + w - 4, y + h - 4, rcol); p.Set(x + w - 4, y + h - 3, Edge);
            }
        }

        /// <summary>厳密 1:1 ユークリッド真円メダリオン (楕円潰れゼロ・外径 29px)。</summary>
        public static void DrawTrueCircleMedallion(KitPix p, int mcx, int mcy, float rIn, Color32 fillCol, Color32 rimHi, Color32 rimDk)
        {
            int lim = Mathf.CeilToInt(rIn + 2.5f);
            float rIn2 = rIn * rIn;
            float rRim2 = (rIn + 1.15f) * (rIn + 1.15f);
            float rInnerShadow2 = (rIn - 2.0f) * (rIn - 2.0f);
            Color32 recessCol = new Color32(
                (byte)Mathf.Max(0, fillCol.r - 8),
                (byte)Mathf.Max(0, fillCol.g - 7),
                (byte)Mathf.Max(0, fillCol.b - 7),
                255);

            for (int dy = -lim; dy <= lim; dy++)
            {
                for (int dx = -lim; dx <= lim; dx++)
                {
                    int d2 = dx * dx + dy * dy;
                    if (d2 <= rIn2)
                    {
                        bool topCrescent = dy < -rIn + 2.5f && d2 > rInnerShadow2;
                        p.Set(mcx + dx, mcy + dy, topCrescent ? recessCol : fillCol);
                    }
                    else if (d2 <= rRim2)
                    {
                        p.Set(mcx + dx, mcy + dy, (dx + dy < -2) ? rimDk : rimHi);
                    }
                }
            }
        }

        /// <summary>上部 HUD 用コンパクト真鍮キャップ付きルビー(背水の陣: 琥珀)液体バイアル (48×8)。</summary>
        public static void DrawCompactHpVial(KitPix p, int x, int y, int w, int h, float curR, float tgtR, bool lastStand, float tSec)
        {
            curR = Mathf.Clamp01(curR);
            tgtR = Mathf.Clamp(tgtR, curR, 1f);
            var pal = lastStand ? Game2DLiquidHpBar.Amber : Game2DLiquidHpBar.Ruby;
            var ghost = lastStand ? Game2DLiquidHpBar.HoneyGhost : Game2DLiquidHpBar.RoseGhost;

            p.Rect(x - 1, y - 1, w + 2, h + 2, Edge);
            int curPx = Mathf.RoundToInt(w * curR);
            int tgtPx = Mathf.RoundToInt(w * tgtR);
            int pulseStep = Mathf.FloorToInt(tSec * 10f);

            for (int dy = 0; dy < h; dy++)
            {
                for (int dx = 0; dx < w; dx++)
                {
                    Color32 col;
                    if (dx < curPx)
                    {
                        if (dy == 0 || dy == h - 1) col = pal.RimDeep;
                        else if (dy == 1) col = (dx >= 2 && dx < curPx - 2 && dx % 7 != 0) ? pal.SpecHi : pal.SpecSoft;
                        else if (dy == 2) col = pal.ClearDk;
                        else if (dy == h - 2) col = (dx > 1 && dx < curPx - 1) ? pal.Caustic : pal.BodyMid;
                        else if (dy == h - 3) col = pal.GlowIn;
                        else col = pal.BodyMid;
                        if (dx == 0 || dx == curPx - 1)
                            col = (dx == curPx - 1 && (dy == 1 || dy == 2 || dy == h - 2)) ? pal.SpecSoft : pal.ClearDk;
                    }
                    else if (dx < tgtPx)
                    {
                        if (dy == 0 || dy == h - 1) col = ghost.RimDeep;
                        else if (dy == 1) col = ghost.SpecSoft;
                        else if (dy >= h - 2) col = ((dx + pulseStep) % 4 != 0) ? ghost.GlowIn : ghost.BodyMid;
                        else col = ((dx + dy) & 1) == 0 ? ghost.BodyMid : ghost.ClearDk;
                        if (dx == tgtPx - 1) col = ghost.Caustic;
                    }
                    else
                    {
                        if (dy == 1) col = (dx % 3 != 0) ? pal.GlassHi : pal.GlassLo;
                        else if (dy == h - 1) col = pal.GlassLo;
                        else col = pal.GlassBg;
                    }
                    p.Set(x + dx, y + dy, col);
                }
            }

            // 左右真鍮エンドキャップ
            for (int cyOff = 0; cyOff < h + 2; cyOff++)
            {
                int by = y - 1 + cyOff;
                Color32 capCol = cyOff == 1 ? Game2DGaugeArt.BrassSpec
                               : cyOff < h / 2 ? Game2DGaugeArt.BrassHi
                               : cyOff < h ? Game2DGaugeArt.BrassMid : Game2DGaugeArt.BrassDk;
                p.Set(x - 2, by, Edge);
                p.Set(x - 1, by, capCol);
                p.Set(x + w, by, capCol);
                p.Set(x + w + 1, by, Edge);
            }
        }

        /// <summary>
        /// 休憩上部 HUD (金貨なし):
        /// 左 = [休憩 名板] + [独立 Q3 `?`] (左下 Bag/Status は Game2DModal が描くので重複させない)
        /// 右 = [HP ルビー/琥珀バイアル] [物資 10×14 ユーザーキャニスター] [素材 鋳鉄インゴット板]
        /// </summary>
        public static void DrawPlanATopHud(
            KitPix p, int hp, int maxHp, int? hpPreview, bool lastStand,
            int provision, int provCap, int materials,
            int provDelta, int matDelta, float tSec, bool helpHover,
            out RectInt helpRect, out RectInt matPlateRect)
        {
            var dst = new Game2DGaugeArt.PixTarget(p);

            // 左: 休憩 鍛造真鍮名板 (y=7..25・Bag y=32 と完全非干渉)
            int tw = Game2DJpFont.Width("休憩") + 22;
            DrawChamferPlate(p, 14, 7, tw, 18,
                Game2DGaugeArt.BrassSpec, Game2DGaugeArt.BrassHi, Game2DGaugeArt.BrassMid, BrassDeep,
                new Color32(52, 38, 28, 255), new Color32(38, 28, 22, 255), new Color32(24, 18, 15, 255),
                cut: 2, rivets: true);
            Game2DJpFont.Draw(p, "休憩", 25, 10, Bone);

            // 独立 Q3 `?` ボタン
            helpRect = new RectInt(14 + tw + 4, 10, 11, 12);
            Game2DGaugeArt.DrawStandaloneQ3(dst, helpRect, helpHover);

            // 右計器群 (xr = 466 から左詰め・金貨なし!)
            int xr = 466;

            // 1) 素材 (鋳鉄インゴット板)
            string matStr = materials.ToString();
            string matDstr = matDelta < 0 ? ("-" + Mathf.Abs(matDelta)) : "";
            int mw = 10 + 10 + 4 + Game2DJpFont.Width(matStr) + (matDstr.Length > 0 ? Game2DJpFont.Width(matDstr) + 3 : 0);
            int mx = xr - mw;
            matPlateRect = new RectInt(mx, 7, mw, 18);
            DrawChamferPlate(p, mx, 7, mw, 18,
                IronSpec, IronHi, IronMid, IronDeep,
                IronBodyHi, IronBody, IronBodyDk, cut: 2, rivets: false);
            DrawMaterialIngot10(p, mx + 5, 11);
            int nx = mx + 18;
            bool matShort = matDelta < 0 && materials < Mathf.Abs(matDelta);
            Game2DJpFont.Draw(p, matStr, nx, 10, matShort ? RedWarn : Bone);
            if (matDstr.Length > 0)
                Game2DJpFont.Draw(p, matDstr, nx + Game2DJpFont.Width(matStr) + 2, 10, matShort ? RedWarn : Gold2);
            xr = mx - 6;

            // 2) 物資 (ユーザー 10×14 ロスレス携行缶プレート)
            int cap = Mathf.Max(1, provCap);
            string pCur = provision.ToString();
            string pCap = "/" + cap;
            string pDstr = provDelta < 0 ? ("-" + Mathf.Abs(provDelta)) : "";
            int pw = 10 + 10 + 4 + Game2DJpFont.Width(pCur) + Game2DJpFont.Width(pCap) + (pDstr.Length > 0 ? Game2DJpFont.Width(pDstr) + 3 : 0);
            int px = xr - pw;
            DrawChamferPlate(p, px, 7, pw, 18,
                Game2DGaugeArt.BrassSpec, Game2DGaugeArt.BrassHi, Game2DGaugeArt.BrassMid, BrassDeep,
                new Color32(56, 38, 22, 255), new Color32(40, 28, 18, 255), new Color32(26, 18, 13, 255),
                cut: 2, rivets: false);
            Game2DGaugeArt.DrawProvisionCanister(dst, px + 5, 9, provision <= 0);
            nx = px + 18;
            Game2DJpFont.Draw(p, pCur, nx, 10, provision > 0 ? Gold2 : RedWarn);
            nx += Game2DJpFont.Width(pCur);
            Game2DJpFont.Draw(p, pCap, nx, 10, DimC);
            if (pDstr.Length > 0)
            {
                bool provShort = provision < Mathf.Abs(provDelta);
                Game2DJpFont.Draw(p, pDstr, nx + Game2DJpFont.Width(pCap) + 2, 10, provShort ? RedWarn : Gold2);
            }
            xr = px - 6;

            // 3) HP (コンパクト真鍮キャップ付きルビー/琥珀液体バイアル・回復予告 RoseGhost/HoneyGhost 連動)
            string hpA = hp.ToString();
            string hpB = "/" + maxHp;
            const int BarW = 48;
            int hw = 7 + 12 + 5 + BarW + 6 + Game2DJpFont.Width(hpA) + Game2DJpFont.Width(hpB) + 7;
            int hx = xr - hw;
            DrawChamferPlate(p, hx, 7, hw, 18,
                Game2DGaugeArt.BrassSpec, Game2DGaugeArt.BrassHi, Game2DGaugeArt.BrassMid, BrassDeep,
                new Color32(48, 24, 26, 255), new Color32(34, 18, 20, 255), new Color32(22, 12, 14, 255),
                cut: 2, rivets: false);
            var hIcon = Game2DKit.HeartIcon(lastStand);
            if (hIcon != null) p.Sprite(hIcon, hx + 6, 11, hIcon.w, hIcon.h);
            float denom = Mathf.Max(1, maxHp);
            float curR = hp / denom;
            float tgtR = (hpPreview.HasValue && hpPreview.Value > hp) ? (hpPreview.Value / denom) : curR;
            DrawCompactHpVial(p, hx + 22, 12, BarW, 8, curR, tgtR, lastStand, tSec);
            nx = hx + 22 + BarW + 6;
            Game2DJpFont.Draw(p, hpA, nx, 10, lastStand ? Gold2 : Bone);
            Game2DJpFont.Draw(p, hpB, nx + Game2DJpFont.Width(hpA), 10, DimC);
        }

        /// <summary>鍛造水平詳細レール本体 (x=13, y=148, w=454, h=36) + 真鍮ロケータ矢印 ▼ + 右端確定レバーボタン。</summary>
        public static void DrawPlanADetailRailChrome(
            KitPix p, int x0, int y0, int w, int h, int selCx,
            string verb, bool off, bool goHover, bool goPressed, out RectInt goRect)
        {
            var dst = new Game2DGaugeArt.PixTarget(p);
            int x1 = x0 + w;

            for (int x = x0 + 2; x < x1 - 2; x++)
            {
                dst.Blend(x, y0 + h + 1, new Color32(4, 3, 4, 255), 0.55f);
                dst.Blend(x, y0 + h + 2, new Color32(4, 3, 4, 255), 0.28f);
                dst.Blend(x, y0 - 2, new Color32(4, 3, 4, 255), 0.25f);
            }

            p.Rect(x0, y0 - 1, w, 1, Edge);
            p.Rect(x0, y0 + h, w, 1, Edge);
            p.Rect(x0 - 1, y0, 1, h, Edge);
            p.Rect(x1, y0, 1, h, Edge);

            // 上フランジ
            p.Rect(x0, y0,     w, 1, IronHi);
            p.Rect(x0, y0 + 1, w, 1, IronMid);
            p.Rect(x0, y0 + 2, w, 1, Edge);
            // 凹みチャネル
            p.Rect(x0, y0 + 3, w, 1, new Color32(22, 18, 18, 255));
            p.Rect(x0, y0 + 4, w, h - 8, new Color32(28, 24, 24, 255));
            p.Rect(x0, y0 + h - 4, w, 1, new Color32(38, 32, 30, 255));
            // 下フランジ
            p.Rect(x0, y0 + h - 3, w, 1, Edge);
            p.Rect(x0, y0 + h - 2, w, 1, IronDk);
            p.Rect(x0, y0 + h - 1, w, 1, IronDeep);

            // 左真鍮エンドクランプ
            for (int dy = 0; dy < h; dy++)
            {
                p.Set(x0,     y0 + dy, dy < 10 ? Game2DGaugeArt.BrassHi : Game2DGaugeArt.BrassMid);
                p.Set(x0 + 1, y0 + dy, (dy == 4 || dy == 5) ? Game2DGaugeArt.BrassSpec : (dy < 20 ? Game2DGaugeArt.BrassMid : Game2DGaugeArt.BrassDk));
                p.Set(x0 + 2, y0 + dy, Game2DGaugeArt.BrassDk);
                p.Set(x0 + 3, y0 + dy, Edge);
            }
            p.Set(x0 + 5, y0 + 7, IronSpec); p.Set(x0 + 5, y0 + 8, Edge);
            p.Set(x0 + 5, y0 + h - 9, IronSpec); p.Set(x0 + 5, y0 + h - 8, Edge);

            // 焚き火直上の上フランジ暖光反射
            for (int x = 88; x < 240; x++)
            {
                float dist = Mathf.Abs(x - 164) / 76f;
                if (dist < 1f) dst.Blend(x, y0, new Color32(252, 178, 86, 255), (1f - dist) * 0.45f);
            }

            // 下向き真鍮ロケータ指針 ▼
            int px = Mathf.Clamp(selCx, x0 + 16, x1 - 16);
            for (int dy = 0; dy < 4; dy++)
            {
                int half = 3 - dy;
                for (int dx = -half - 1; dx <= half + 1; dx++)
                {
                    if (Mathf.Abs(dx) == half + 1) p.Set(px + dx, y0 + h - 1 + dy, Edge);
                    else p.Set(px + dx, y0 + h - 1 + dy, dy == 0 ? Game2DGaugeArt.BrassSpec : (dy == 1 ? Gold2 : Game2DGaugeArt.BrassHi));
                }
            }
            p.Set(px, y0 + h + 3, Edge);

            // 右端一体型真鍮確定プレート (x = 358..462, y = y0+5..y0+30)
            int bx = x1 - 109, by = y0 + 5 + (goPressed ? 1 : 0), bw = 104, bh = 25;
            goRect = new RectInt(bx, y0 + 5, bw, bh);
            Color32 vc;
            if (off)
            {
                DrawChamferPlate(p, bx, by, bw, bh, IronMid, IronDk, IronDeep, Edge,
                    IronBody, IronBodyDk, new Color32(16, 16, 20, 255), cut: 2, rivets: true, shadow: false);
                vc = DimDk;
            }
            else if (goHover || goPressed)
            {
                DrawChamferPlate(p, bx, by, bw, bh, WhiteGold, Gold2, Game2DGaugeArt.BrassHi, Game2DGaugeArt.BrassDk,
                    new Color32(124, 84, 34, 255), new Color32(96, 62, 24, 255), new Color32(66, 40, 16, 255),
                    cut: 2, rivets: true, shadow: false, specPin: WhiteGold);
                vc = WhiteGold;
            }
            else
            {
                DrawChamferPlate(p, bx, by, bw, bh, Game2DGaugeArt.BrassSpec, Game2DGaugeArt.BrassHi, Game2DGaugeArt.BrassMid, BrassDeep,
                    new Color32(94, 62, 26, 255), new Color32(72, 46, 20, 255), new Color32(48, 30, 14, 255),
                    cut: 2, rivets: true, shadow: false);
                vc = Bone;
            }
            string vLabel = string.IsNullOrEmpty(verb) ? "決める" : verb;
            dst.TextC(vLabel, bx + bw / 2, by + 6, vc);
        }

        /// <summary>回復群と鍛錬群の間の鍛造菱形区切り (x = 195)。</summary>
        public static void DrawPlanAGroupDivider(KitPix p, int x, int btnY)
        {
            for (int dy = 0; dy < 46; dy += 2)
                p.Set(x, btnY + 10 + dy, (dy % 6 == 0) ? Game2DGaugeArt.BrassDk : IronDeep);
            for (int ddy = -2; ddy <= 2; ddy++)
            {
                int hw = 2 - Mathf.Abs(ddy);
                for (int ddx = -hw; ddx <= hw; ddx++)
                    p.Set(x + ddx, btnY + 32 + ddy, (ddx == 0 && ddy == -1) ? Game2DGaugeArt.BrassSpec : Game2DGaugeArt.BrassMid);
            }
        }

        /// <summary>Plan A v2 切欠き肩付き鍛冶道具札 (84×65・厳密 1:1 29×29 真円メダリオン + 18×18 統一アイコン)。</summary>
        public static void DrawPlanAToolPlate(
            KitPix p, int x, int y, int w, int h,
            string title, string note, Color32 noteCol,
            string iconKey, int fallbackIndex,
            bool isRecovery, bool selected, bool hovered, bool off)
        {
            var dst = new Game2DGaugeArt.PixTarget(p);
            int dyLift = selected ? -4 : (off ? 1 : (hovered ? -1 : 0));
            int py0 = y + dyLift;

            // キャストシャドウ
            int shY = py0 + h + (selected ? 4 : 1);
            for (int dx = 4; dx < w - 4; dx++)
            {
                dst.Blend(x + dx, shY, new Color32(2, 2, 4, 255), 0.55f);
                dst.Blend(x + dx, shY + 1, new Color32(2, 2, 4, 255), 0.30f);
            }

            Color32 rimSpec, rimHi, rimMid, rimDk, bHi, bMid, bDk;
            if (off)
            {
                rimSpec = IronMid; rimHi = IronDk; rimMid = IronDeep; rimDk = new Color32(24, 24, 30, 255);
                bHi = new Color32(28, 26, 30, 255); bMid = new Color32(22, 20, 24, 255); bDk = new Color32(16, 15, 18, 255);
            }
            else if (selected)
            {
                rimSpec = WhiteGold; rimHi = Gold2; rimMid = Game2DGaugeArt.BrassHi; rimDk = Game2DGaugeArt.BrassDk;
                if (isRecovery)
                { bHi = new Color32(96, 56, 34, 255); bMid = new Color32(72, 40, 24, 255); bDk = new Color32(48, 26, 18, 255); }
                else
                { bHi = new Color32(64, 62, 68, 255); bMid = new Color32(46, 46, 54, 255); bDk = new Color32(30, 30, 38, 255); }
            }
            else if (isRecovery)
            {
                rimSpec = hovered ? CopSpec : CopHi;
                rimHi   = hovered ? CopHi : CopMid;
                rimMid  = hovered ? CopMid : CopDk;
                rimDk   = CopDeep;
                bHi = CopBodyHi; bMid = CopBody; bDk = CopBodyDk;
            }
            else
            {
                rimSpec = hovered ? IronSpec : IronHi;
                rimHi   = hovered ? IronHi : IronMid;
                rimMid  = hovered ? IronMid : IronDk;
                rimDk   = IronDeep;
                bHi = IronBodyHi; bMid = IronBody; bDk = IronBodyDk;
            }

            var rim = Game2DGaugeArt.AcquireRim(w + 2, h + 2);
            int cx = w / 2;
            for (int dy = 0; dy < h; dy++)
            {
                int xl, xr;
                if (dy == 0) { xl = cx - 9; xr = cx + 9; }
                else if (dy == 1) { xl = cx - 10; xr = cx + 10; }
                else if (dy == 2) { xl = 5; xr = w - 5; }
                else if (dy == 3) { xl = 3; xr = w - 3; }
                else if (dy == 4) { xl = 1; xr = w - 1; }
                else if (dy == h - 1) { xl = 4; xr = w - 4; }
                else if (dy == h - 2) { xl = 2; xr = w - 2; }
                else if (dy == h - 3) { xl = 1; xr = w - 1; }
                else
                {
                    int notch = (dy >= 37 && dy <= 39) ? 1 : 0;
                    xl = notch; xr = w - notch;
                }

                for (int dx = xl; dx < xr; dx++)
                {
                    bool isTop = (dy == 0) || (dy == 2 && (dx < cx - 10 || dx >= cx + 10));
                    Color32 col;
                    if (isTop) col = rimSpec;
                    else if (dy == 1 || (dy == 3 && (dx < 6 || dx >= w - 6))) col = rimHi;
                    else if (dy == h - 1) col = rimDk;
                    else if (dy == h - 2) col = (dx < 5 || dx >= w - 5) ? rimDk : bDk;
                    else if (dx == xl) col = dy < 26 ? rimHi : rimMid;
                    else if (dx == xr - 1) col = dy < 26 ? rimMid : rimDk;
                    else if (dx == xl + 1 && dy > 3 && dy < h - 3) col = selected ? rimMid : bHi;
                    else if (dx == xr - 2 && dy > 3 && dy < h - 3) col = rimDk;
                    else if (dy == 38) col = selected ? Game2DGaugeArt.BrassDk : rimDk;
                    else if (dy < 38) col = dy < 10 ? bHi : bMid;
                    else col = bDk;
                    rim.Set(dx + 1, dy + 1, col);
                }
            }
            rim.BlitWithRim(dst, x - 1, py0 - 1, w + 2, h + 2, Edge);

            // 上部吊りラグのピン & 4 隅ミニリベット
            p.Rect(x + cx - 2, py0 + 1, 4, 2, selected ? WhiteGold : rimSpec);
            p.Rect(x + cx - 1, py0 + 3, 2, 1, Edge);
            p.Set(x + 5, py0 + 6, rimSpec); p.Set(x + 5, py0 + 7, Edge);
            p.Set(x + w - 6, py0 + 6, rimSpec); p.Set(x + w - 6, py0 + 7, Edge);
            p.Set(x + 5, py0 + h - 5, rimSpec); p.Set(x + 5, py0 + h - 4, Edge);
            p.Set(x + w - 6, py0 + h - 5, rimSpec); p.Set(x + w - 6, py0 + h - 4, Edge);

            // 厳密 1:1 29×29 真円メダリオン + 18×18 統一アイコン
            int mcx = x + w / 2, mcy = py0 + 21;
            Color32 dishBg = (selected && isRecovery) ? new Color32(26, 16, 14, 255)
                           : selected ? new Color32(20, 22, 30, 255)
                           : new Color32(18, 15, 17, 255);
            DrawTrueCircleMedallion(p, mcx, mcy, 12.6f, dishBg, selected ? rimMid : rimDk, Edge);
            DrawActionIcon18(p, iconKey, fallbackIndex, mcx - 9, mcy - 9, off);

            string nm = Game2DJpFont.Clip(title ?? "", w - 6);
            string nt = Game2DJpFont.Clip(note ?? "", w - 6);
            dst.TextC(nm, x + w / 2, py0 + 40, off ? DimDk : (selected ? WhiteGold : Bone));
            dst.TextC(nt, x + w / 2, py0 + 52, noteCol);
        }

        // =====================================================================
        //  5. 儀式 1: 一体型 254×28 真鍮ルビー / 琥珀 サイトゲージ HP 回復演出
        // =====================================================================

        public sealed class HealCeremonyState
        {
            public bool Active;
            public int FromHp, ToHp, MaxHp, SelIdx;
            public int ProvBefore, ProvCost;
            public bool LastStand;
            public float Elapsed;
            public int ImpactsPlayed;
            public bool GleamSfxPlayed;

            public const float TotalDuration = 1.08f;
            public const float SkipGrace = 0.16f;
            public const float OrbFlight = 0.20f;
            public static readonly float[] OrbLaunch = { 0.16f, 0.22f, 0.28f, 0.34f, 0.40f };
            public static readonly float[] OrbImpact = { 0.36f, 0.42f, 0.48f, 0.54f, 0.60f };

            public bool CanSkip => Active && Elapsed >= SkipGrace;

            public void Start(int fromHp, int toHp, int maxHp, int selIdx, int provBefore, int provCost, bool lastStand)
            {
                FromHp = Mathf.Max(0, fromHp);
                MaxHp = Mathf.Max(1, maxHp);
                ToHp = Mathf.Clamp(toHp, FromHp, MaxHp);
                SelIdx = selIdx;
                ProvBefore = Mathf.Max(0, provBefore);
                ProvCost = Mathf.Max(0, provCost);
                LastStand = lastStand;
                Elapsed = 0f;
                ImpactsPlayed = 0;
                GleamSfxPlayed = false;
                Active = true;
            }

            public void Reset()
            {
                Active = false;
                Elapsed = 0f;
                ImpactsPlayed = 0;
                GleamSfxPlayed = false;
            }

            /// <summary>進行を進め、完了したら true を返す。</summary>
            public bool Step(float dt, bool playSfx = true)
            {
                if (!Active) return false;
                Elapsed += Mathf.Clamp(dt, 0f, 0.05f);
                if (playSfx)
                {
                    while (ImpactsPlayed < OrbImpact.Length && Elapsed >= OrbImpact[ImpactsPlayed])
                    {
                        float pitch = 0.96f + ImpactsPlayed * 0.06f;
                        Game2DSfx.Play("count_tick", 0.55f, pitch);
                        ImpactsPlayed++;
                    }
                    if (!GleamSfxPlayed && Elapsed >= 0.66f)
                    {
                        GleamSfxPlayed = true;
                        Game2DSfx.Play("ui_confirm", 0.65f, ToHp >= MaxHp ? 1.18f : 1.05f);
                    }
                }
                if (Elapsed >= TotalDuration)
                {
                    Active = false;
                    return true;
                }
                return false;
            }

            public float CurrentHpFloat
            {
                get
                {
                    if (!Active) return ToHp;
                    if (Elapsed <= OrbImpact[0]) return FromHp;
                    if (Elapsed >= OrbImpact[OrbImpact.Length - 1]) return ToHp;
                    float u = (Elapsed - OrbImpact[0]) / (OrbImpact[OrbImpact.Length - 1] - OrbImpact[0]);
                    return Mathf.Lerp(FromHp, ToHp, u);
                }
            }

            public int DisplayHp => Mathf.RoundToInt(CurrentHpFloat);

            public int DisplayProvision
            {
                get
                {
                    if (ProvCost <= 0) return ProvBefore;
                    if (!Active || Elapsed >= 0.14f) return Mathf.Max(0, ProvBefore - ProvCost);
                    return ProvBefore;
                }
            }
        }

        private static void DrawRubyOrAmberCylinder216x20(
            Game2DGaugeArt.PixTarget dst, int tx0, int ty0, int tw, int th,
            float curR, float tgtR, bool lastStand, float tSec,
            float slosh, float impactFlash, bool surgeActive, float gleamU)
        {
            curR = Mathf.Clamp01(curR);
            tgtR = Mathf.Clamp(tgtR, curR, 1f);
            float curX = tw * curR;
            float tgtX = tw * tgtR;
            float fl = Mathf.Clamp01(impactFlash);
            var pal = lastStand ? Game2DLiquidHpBar.Amber : Game2DLiquidHpBar.Ruby;
            var ghost = lastStand ? Game2DLiquidHpBar.HoneyGhost : Game2DLiquidHpBar.RoseGhost;
            Color32 surgeTint = lastStand ? new Color32(255, 224, 118, 255) : new Color32(255, 86, 56, 255);
            int gStep = Mathf.FloorToInt(tSec * 14f);

            for (int dy = 0; dy < th; dy++)
            {
                float wave = Mathf.Abs(slosh) > 0.01f ? Mathf.Sin(dy * 0.65f + tSec * 12f) * slosh * 2.8f : 0f;
                float effCur = curX + wave;
                int py = ty0 + dy;
                for (int dx = 0; dx < tw; dx++)
                {
                    int px = tx0 + dx;
                    Color32 col;
                    if (dx < effCur)
                    {
                        if (dy == 0 || dy == th - 1) col = pal.RimDeep;
                        else if (dy == 1) col = pal.ClearDk;
                        else if (dy == 2) col = (dx >= 4 && dx < tw - 4 && dx % 9 != 0) ? pal.SpecHi : pal.SpecSoft;
                        else if (dy == 3) col = (dx >= 6 && dx < tw - 6 && dx % 5 != 0) ? pal.SpecSoft : pal.ClearDk;
                        else if (dy == 4 || dy == 5) col = pal.ClearDk;
                        else if (dy < 11) col = pal.BodyMid;
                        else if (dy < 15) col = pal.GlowIn;
                        else if (dy < 18)
                        {
                            float shimmer = Mathf.Sin(dx * 0.14f - tSec * 5.2f + dy * 0.9f);
                            col = shimmer > -0.15f ? pal.Caustic : pal.GlowIn;
                        }
                        else col = pal.BodyMid;

                        float distM = effCur - dx;
                        if (distM < 1.5f && dy >= 1 && dy <= th - 2)
                            col = (dy == 2 || dy == 3 || dy == 15 || dy == 16) ? pal.SpecHi : pal.Caustic;
                        else if (distM < 3.5f && dy >= 2 && dy <= th - 3)
                            col = Game2DGaugeArt.MixRgb(col, pal.Caustic, 0.45f);

                        if (fl > 0.04f)
                            col = Game2DGaugeArt.MixRgb(col, surgeTint, fl * 0.34f);
                        dst.Put(px, py, col);
                    }
                    else if (dx < tgtX)
                    {
                        if (dy == 0 || dy == th - 1) col = ghost.RimDeep;
                        else if (dy == 2) col = (dx % 3 != 0) ? ghost.SpecSoft : ghost.BodyMid;
                        else if (dy >= 15 && dy <= 17) col = ((dx + gStep) % 4 != 0) ? ghost.GlowIn : ghost.BodyMid;
                        else col = ((dx + dy) & 1) == 0 ? ghost.BodyMid : ghost.ClearDk;
                        if (tgtX - dx < 1.5f && dy >= 1 && dy <= th - 2) col = ghost.Caustic;
                        dst.Put(px, py, col);
                    }
                    else
                    {
                        if (dy == 0 || dy == th - 1) col = Edge;
                        else if (dy == 2) col = (dx % 4 != 0) ? pal.GlassHi : pal.GlassLo;
                        else if (dy == 3 || dy == th - 2) col = pal.GlassLo;
                        else col = pal.GlassBg;
                        dst.Put(px, py, col);
                    }
                }
            }

            // 上昇気泡
            if (curX > 16f)
            {
                int nBub = surgeActive ? 11 : 6;
                for (int i = 0; i < nBub; i++)
                {
                    float bxR = ((i * 37 + 13) % 91) / 95f;
                    int bx = tx0 + 6 + (int)(bxR * Mathf.Max(1f, curX - 14f));
                    float byU = (tSec * (1.2f + (i % 3) * 0.45f) + i * 0.27f) % 1f;
                    int by = ty0 + th - 3 - (int)(byU * (th - 6));
                    if (bx >= tx0 + 3 && bx < tx0 + (int)curX - 3 && by >= ty0 + 2 && by <= ty0 + th - 3)
                    {
                        dst.Put(bx, by, pal.Bubble);
                        if (i % 3 == 0 && by + 1 < ty0 + th - 2) dst.Put(bx + 1, by + 1, pal.SpecSoft);
                    }
                }
            }

            // 2 段階ハードエッジ斜めピクセルガラス光沢掃引
            if (gleamU >= 0f && gleamU <= 1.25f)
            {
                float gxCenter = tx0 - 16f + gleamU * (tw + 32f);
                int[] offs = { -4, -3, -2, -1, 0, 2, 3 };
                float[] alphas = { 0.42f, 0.85f, 0.95f, 0.85f, 0.48f, 0.55f, 0.35f };
                for (int dy = 1; dy < th - 1; dy++)
                {
                    int slant = (dy / 2) * 2;
                    int cxG = (int)(gxCenter - slant);
                    for (int k = 0; k < offs.Length; k++)
                    {
                        int pxG = cxG + offs[k];
                        if (pxG >= tx0 + 1 && pxG < tx0 + tw - 1)
                        {
                            Color32 cg = (k >= 1 && k <= 3) ? pal.SpecHi : pal.SpecSoft;
                            dst.Blend(pxG, ty0 + dy, cg, alphas[k]);
                        }
                    }
                }
            }
        }

        private static void DrawMechanicalCarriage(Game2DGaugeArt.PixTarget dst, int px, int topRailY, int latchKick, float latchGlint, bool lockedBright)
        {
            int y0 = topRailY + latchKick;
            Color32 bSpec = Game2DGaugeArt.MixRgb(Game2DGaugeArt.BrassSpec, WhiteGold, latchGlint);
            Color32 bHi   = Game2DGaugeArt.MixRgb(Game2DGaugeArt.BrassHi,   Game2DGaugeArt.BrassSpec, latchGlint * 0.8f);
            Color32 bMid  = Game2DGaugeArt.MixRgb(Game2DGaugeArt.BrassMid,  Game2DGaugeArt.BrassHi,   latchGlint * 0.6f);
            float cMixHi  = Mathf.Max(latchGlint * 0.7f, lockedBright ? 0.25f : 0f);
            float cMixMid = Mathf.Max(latchGlint * 0.6f, lockedBright ? 0.20f : 0f);
            Color32 cHi   = Game2DGaugeArt.MixRgb(CrimHi,  CrimSpec, cMixHi);
            Color32 cMid  = Game2DGaugeArt.MixRgb(CrimMid, CrimHi,   cMixMid);

            const int Ox = 6, Oy = 10;
            var rim = Game2DGaugeArt.AcquireRim(15, 16);
            for (int dx = -2; dx <= 2; dx++)
            {
                rim.Set(Ox + dx, Oy - 9, dx == -1 ? bSpec : (dx <= 0 ? bHi : bMid));
                rim.Set(Ox + dx, Oy - 8, ((dx & 1) == 0) ? bHi : Game2DGaugeArt.BrassDk);
            }
            for (int dx = -1; dx <= 1; dx++)
                rim.Set(Ox + dx, Oy - 7, dx <= 0 ? bMid : Game2DGaugeArt.BrassDk);
            for (int dy = -6; dy <= 1; dy++)
            {
                int hw = dy == -6 ? 4 : (dy <= 0 ? 5 : 4);
                for (int dx = -hw; dx <= hw; dx++)
                {
                    Color32 c;
                    if (dy == -6) c = dx == -3 ? bSpec : (dx <= 1 ? bHi : bMid);
                    else if (dy == -5) c = dx <= -2 ? bHi : (dx <= 2 ? bMid : Game2DGaugeArt.BrassDk);
                    else if (dy >= -4 && dy <= -1)
                        c = Mathf.Abs(dx) == 5 ? (dx < 0 ? bHi : Game2DGaugeArt.BrassShadow)
                          : Mathf.Abs(dx) == 4 ? (dx < 0 ? bMid : Game2DGaugeArt.BrassDk) : BrassDeep;
                    else if (dy == 0) c = dx < 0 ? bMid : Game2DGaugeArt.BrassDk;
                    else c = dx < 0 ? Game2DGaugeArt.BrassDk : Game2DGaugeArt.BrassShadow;
                    rim.Set(Ox + dx, Oy + dy, c);
                }
            }
            rim.Set(Ox - 4, Oy - 3, bSpec);
            rim.Set(Ox + 4, Oy - 3, bHi);

            int[] triHw = { 3, 3, 2, 2, 1, 1, 0, 0 };
            for (int i = 0; i < triHw.Length; i++)
            {
                int dy = -4 + i, hwT = triHw[i];
                for (int dx = -hwT; dx <= hwT; dx++)
                {
                    Color32 c = dy == -4 ? (dx <= -1 ? CrimSpec : (dx <= 1 ? cHi : cMid))
                              : (dx == -hwT && dy <= 0) ? cHi
                              : (dx == hwT && dy <= 1) ? CrimDk
                              : dy >= 2 ? ((dy == 2 && latchGlint > 0.25f) ? CrimSpec : (dy == 2 ? cHi : (latchGlint > 0.4f ? WhiteGold : cHi)))
                              : (dx <= 0 && dy <= -1 ? cHi : cMid);
                    rim.Set(Ox + dx, Oy + dy, c);
                }
            }
            rim.BlitWithRim(dst, px - Ox, y0 - Oy, 15, 16, Edge);
            if (latchGlint > 0.35f)
                Game2DShopRefillFx.DrawPixelStar(dst, px, y0 - 8, latchGlint > 0.65f ? 3 : 2, WhiteGold, Gold2);
        }

        private static void DrawHeroHpRecoveryGauge(
            KitPix p, int cx, int cy, float curF, int fromHp, int toHp, int maxHp,
            bool lastStand, int floatGain, float tSec,
            float slosh, float impactFlash, bool surgeActive, bool settle,
            float gleamU, float brassGlint, int tickBounce, bool flashGold,
            float fullHalo, bool showFullStamp, float heartPulse,
            float markerRatio, int markerKick, float markerGlint, bool markerLocked)
        {
            const int Tw = 216, Th = 20, SockW = 14;
            const int TotalW = 6 + SockW + 4 + Tw + 14; // 254
            int gx0 = cx - TotalW / 2;
            int sockX0 = gx0 + 6;
            int tx0 = sockX0 + SockW + 4;
            int ty0 = cy - Th / 2;
            int topY = ty0 - 4;
            int botY = ty0 + Th + 3;

            var dst = new Game2DGaugeArt.PixTarget(p);
            var pal = lastStand ? Game2DLiquidHpBar.Amber : Game2DLiquidHpBar.Ruby;
            Color32 bSpec = Game2DGaugeArt.MixRgb(Game2DGaugeArt.BrassSpec, WhiteGold, brassGlint);
            Color32 bHi   = Game2DGaugeArt.MixRgb(Game2DGaugeArt.BrassHi,   Game2DGaugeArt.BrassSpec, brassGlint * 0.75f);
            Color32 bMid  = Game2DGaugeArt.MixRgb(Game2DGaugeArt.BrassMid,  Game2DGaugeArt.BrassHi,   brassGlint * 0.55f);

            for (int dx = 4; dx < TotalW - 4; dx++)
            {
                dst.Blend(gx0 + dx, botY + 2, new Color32(4, 3, 4, 255), 0.45f);
                dst.Blend(gx0 + dx, botY + 3, new Color32(4, 3, 4, 255), 0.22f);
            }

            var rim = Game2DGaugeArt.AcquireRim(TotalW + 2, 30);
            for (int dy = 0; dy < 28; dy++)
            {
                int py = topY + dy;
                int lIn = (dy == 0 || dy == 27) ? 3 : (dy == 1 || dy == 26) ? 2 : (dy == 2 || dy == 25) ? 1 : 0;
                for (int dx = lIn; dx < TotalW - lIn; dx++)
                {
                    int px = gx0 + dx;
                    if (px >= tx0 && px < tx0 + Tw && py >= ty0 && py < ty0 + Th) continue;
                    Color32 col;
                    if (dy == 0)
                    {
                        col = dx < TotalW - 14 ? bHi : bMid;
                        if (dx == 4 || dx == 5 || dx == 22 || dx == 23 || dx == TotalW - 15 || dx == TotalW - 14) col = bSpec;
                    }
                    else if (dy == 1)
                    {
                        col = (dx < 8 || (dx >= 20 && dx <= 26) || dx >= TotalW - 16) ? bHi : bMid;
                        if (dx == 5 || dx == 23 || dx == TotalW - 14) col = bSpec;
                    }
                    else if (dy == 2)
                    {
                        if (dx >= 7 && dx <= 19) col = (dx % 4 == 1) ? Game2DGaugeArt.LeathStitch : Game2DGaugeArt.LeathHi;
                        else if (dx >= TotalW - 12 && dx <= TotalW - 7) col = Game2DGaugeArt.LeathHi;
                        else col = Game2DGaugeArt.BrassDk;
                    }
                    else if (dy == 3 || dy == 24)
                        col = (px >= tx0 - 1 && px <= tx0 + Tw) ? Edge : BrassDeep;
                    else if (dy == 25)
                    {
                        if ((dx >= 7 && dx <= 19) || (dx >= TotalW - 12 && dx <= TotalW - 7)) col = Game2DGaugeArt.LeathDk;
                        else col = (dx < 8 || (dx >= 20 && dx <= 26) || dx >= TotalW - 15) ? bMid : Game2DGaugeArt.BrassDk;
                    }
                    else if (dy == 26) col = dx > 6 ? BrassDeep : Game2DGaugeArt.BrassDk;
                    else if (dy == 27) col = Game2DGaugeArt.BrassShadow;
                    else if (dx < 6)
                    {
                        if (dx == 0) col = dy < 10 ? bHi : (dy < 18 ? bMid : Game2DGaugeArt.BrassDk);
                        else if (dx == 1) col = (dy == 4 || dy == 5) ? bSpec : (dy < 11 ? bHi : (dy < 18 ? bMid : BrassDeep));
                        else if (dx == 2 || dx == 3) col = dy < 11 ? Game2DGaugeArt.LeathHi : (dy < 18 ? Game2DGaugeArt.LeathMid : Game2DGaugeArt.LeathDk);
                        else if (dx == 4) col = dy < 16 ? Game2DGaugeArt.BrassDk : BrassDeep;
                        else col = Edge;
                    }
                    else if (dx < 6 + SockW)
                    {
                        if (dy == 4) col = (dx >= 8 && dx <= 17) ? bMid : Game2DGaugeArt.BrassDk;
                        else if (dy == 5 || dy == 22) col = Edge;
                        else if (dy == 23) col = (dx >= 8 && dx <= 17) ? Game2DGaugeArt.BrassDk : BrassDeep;
                        else if (dy == 6 || dx == 6) col = new Color32(14, 9, 11, 255);
                        else if (dy == 21 || dx == 6 + SockW - 1) col = lastStand ? new Color32(42, 30, 16, 255) : new Color32(38, 22, 24, 255);
                        else col = lastStand ? new Color32(28, 19, 11, 255) : new Color32(24, 12, 15, 255);
                    }
                    else if (dx < 6 + SockW + 4)
                    {
                        int lx = dx - (6 + SockW);
                        if (lx == 0) col = BrassDeep;
                        else if (lx == 1) col = (dy == 5 || dy == 6) ? bSpec : (dy < 12 ? bHi : (dy < 19 ? bMid : Game2DGaugeArt.BrassDk));
                        else if (lx == 2) col = dy < 14 ? bMid : Game2DGaugeArt.BrassDk;
                        else col = Edge;
                    }
                    else
                    {
                        int rx = dx - (TotalW - 14);
                        if (rx == 0) col = Edge;
                        else if (rx == 1) col = (dy == 5 || dy == 6) ? bSpec : (dy < 11 ? bHi : (dy < 18 ? bMid : Game2DGaugeArt.BrassDk));
                        else if (rx == 2) col = dy < 15 ? bMid : Game2DGaugeArt.BrassDk;
                        else if (rx == 3 || rx == 9) col = BrassDeep;
                        else if (rx >= 4 && rx <= 8)
                            col = (rx == 4 && dy % 4 == 2) ? Game2DGaugeArt.LeathStitch : (dy < 10 ? Game2DGaugeArt.LeathHi : (dy < 18 ? Game2DGaugeArt.LeathMid : Game2DGaugeArt.LeathDk));
                        else if (rx == 10) col = (dy == 5 || dy == 6) ? bSpec : (dy < 12 ? bHi : (dy < 18 ? bMid : Game2DGaugeArt.BrassDk));
                        else if (rx == 11) col = dy < 14 ? bMid : Game2DGaugeArt.BrassDk;
                        else col = dy < 16 ? Game2DGaugeArt.BrassDk : Game2DGaugeArt.BrassShadow;
                    }
                    rim.Set(dx + 1, dy + 1, col);
                }
            }
            int[] rivXs = { 3, 3, TotalW - 4, TotalW - 4 };
            int[] rivYs = { 7, 20, 7, 20 };
            for (int i = 0; i < 4; i++)
            {
                rim.Set(rivXs[i] + 1, rivYs[i] + 1, bSpec);
                rim.Set(rivXs[i] + 1, rivYs[i] + 2, Game2DGaugeArt.BrassShadow);
            }
            for (int ry = 0; ry < 30; ry++)
                for (int rx = 0; rx < TotalW + 2; rx++)
                {
                    if (rim.occ[ry * rim.w + rx]) continue;
                    int wx = gx0 - 1 + rx, wy = topY - 1 + ry;
                    if (wx >= tx0 && wx < tx0 + Tw && wy >= ty0 && wy < ty0 + Th) continue;
                    bool adj = (rx > 0 && rim.occ[ry * rim.w + rx - 1])
                            || (rx + 1 < TotalW + 2 && rim.occ[ry * rim.w + rx + 1])
                            || (ry > 0 && rim.occ[(ry - 1) * rim.w + rx])
                            || (ry + 1 < 30 && rim.occ[(ry + 1) * rim.w + rx]);
                    if (adj) dst.Put(wx, wy, Edge);
                }
            for (int ry = 0; ry < 30; ry++)
                for (int rx = 0; rx < TotalW + 2; rx++)
                    if (rim.occ[ry * rim.w + rx])
                        dst.Put(gx0 - 1 + rx, topY - 1 + ry, rim.px[ry * rim.w + rx]);

            var heart = Game2DKit.HeartIcon(lastStand);
            if (heart != null) p.Sprite(heart, sockX0 + 1, topY + 9, heart.w, heart.h);
            if (heartPulse > 0.12f)
            {
                for (int dx = sockX0 + 1; dx < sockX0 + SockW - 1; dx++)
                {
                    dst.Blend(dx, topY + 6, pal.Caustic, heartPulse * 0.55f);
                    dst.Blend(dx, topY + 21, pal.Caustic, heartPulse * 0.40f);
                }
            }

            float denom = Mathf.Max(1, maxHp);
            float curR = Mathf.Clamp01(curF / denom);
            float tgtR = settle ? curR : Mathf.Clamp01(toHp / denom);
            DrawRubyOrAmberCylinder216x20(dst, tx0, ty0, Tw, Th, curR, tgtR, lastStand, tSec, slosh, impactFlash, surgeActive, gleamU);

            for (int gx = tx0 + 2; gx < tx0 + Tw - 2; gx += 2)
                dst.Blend(gx, topY + 1, BrassDeep, 0.35f);
            for (int k = 1; k < 10; k++)
            {
                int gx = tx0 + Mathf.RoundToInt(Tw * k / 10f);
                bool mid = k == 5;
                dst.Put(gx, ty0 - 2, mid ? bSpec : bHi);
                if (mid) dst.Put(gx, ty0 - 3, bSpec);
                dst.Put(gx, ty0 + Th + 1, mid ? bSpec : bHi);
            }

            // 浮遊大型数値
            int curI = Mathf.RoundToInt(curF);
            string numS = curI.ToString();
            string slashS = "/" + maxHp;
            int numY = ty0 - 45 - tickBounce;
            Color32 numCol = (flashGold || lastStand) ? Gold2 : Bone;

            int nx = tx0 + 2;
            nx += DrawOutlinedLarge(p, numS, nx, numY, 3, 2, numCol);
            Game2DShopRefillFx.DrawOutlined1x(dst, slashS, nx + 4, ty0 - 27, DimC);

            if (floatGain > 0)
            {
                string gs = "+" + floatGain;
                int gwT = Game2DJpFont.WidthLarge(gs, 2, 1);
                DrawOutlinedLarge(p, gs, tx0 + Tw - gwT, ty0 - 36 - Mathf.Min(2, tickBounce), 2, 1, GreenHi);
            }

            float mr = Mathf.Clamp01(markerRatio);
            int mPx = tx0 + Mathf.Clamp(Mathf.RoundToInt(Tw * mr), 3, Tw - 2);
            DrawMechanicalCarriage(dst, mPx, topY, markerKick, markerGlint, markerLocked);

            if (showFullStamp)
            {
                int bx = cx - 28, by = botY + 6, bw = 56, bh = 15;
                p.Rect(bx - 1, by - 1, bw + 2, bh + 2, Edge);
                p.Rect(bx, by, bw, bh, lastStand ? new Color32(58, 42, 14, 255) : new Color32(56, 22, 24, 255));
                p.Rect(bx, by, bw, 1, Gold2); p.Rect(bx, by + bh - 1, bw, 1, Gold2);
                p.Rect(bx, by, 1, bh, Gold2); p.Rect(bx + bw - 1, by, 1, bh, Gold2);
                dst.TextC("全回復", cx, by + 2, WhiteGold);
            }

            if (fullHalo > 0.05f)
            {
                int[] sdx = { -136, 136, -96, 106, 18 };
                int[] sdy = { -12, -10, 20, 19, -24 };
                float[] sph = { 0f, 0.30f, 0.55f, 0.80f, 0.18f };
                for (int i = 0; i < 5; i++)
                {
                    float su = (tSec * 2.5f + sph[i]) % 1f;
                    int sr = (su > 0.15f && su < 0.45f) ? 3 : ((su > 0.05f && su < 0.65f) ? 2 : 1);
                    Game2DShopRefillFx.DrawPixelStar(dst, cx + sdx[i], cy + sdy[i], sr, WhiteGold, Gold2);
                }
            }
        }

        private static void DrawEmberOrb(KitPix p, int x, int y, int r, bool lastStand)
        {
            var pal = lastStand ? Game2DLiquidHpBar.Amber : Game2DLiquidHpBar.Ruby;
            int rIn2 = (r - 1) * (r - 1);
            int r2 = r * r;
            int rOut2 = (r + 1) * (r + 1);
            for (int dy = -r - 1; dy <= r + 1; dy++)
                for (int dx = -r - 1; dx <= r + 1; dx++)
                {
                    int d2 = dx * dx + dy * dy;
                    if (d2 <= rIn2) p.Set(x + dx, y + dy, WhiteGold);
                    else if (d2 <= r2) p.Set(x + dx, y + dy, ((dx + dy) & 1) != 0 ? pal.Caustic : Gold2);
                    else if (d2 <= rOut2) p.Set(x + dx, y + dy, pal.GlowIn);
                }
        }

        /// <summary>儀式 1 (休む / 多めに休む) の全画面暗転＋モノリシック 254×28 ルビー(琥珀) HP 回復オーバーレイ。</summary>
        public static void DrawHealCeremonyOverlay(KitPix p, HealCeremonyState fx, float tSec)
        {
            if (p == null || fx == null || !fx.Active) return;

            const int GaugeCx = 240, GaugeCy = 108;
            const int Tx0 = (GaugeCx - 127) + 24; // 137
            const int Tw = 216;
            const int FireOx = 164, FireOy = 90;

            float el = fx.Elapsed;
            float dimS = Mathf.Clamp01(el / 0.16f) * 0.66f;
            if (el > HealCeremonyState.TotalDuration - 0.14f)
                dimS *= Mathf.Clamp01((HealCeremonyState.TotalDuration - el) / 0.14f);

            // 全画面暗転 (上部 HUD はやや明るく保ち、下段レール＆道具札は深く落とす)
            DimScreenBands(p, dimS * 0.45f, dimS, Mathf.Min(0.84f, dimS * 1.18f), 28, 146);

            int gaugeDy = el < 0.12f ? Mathf.RoundToInt((1f - el / 0.12f) * 9f) : 0;

            float fromR = fx.FromHp / (float)fx.MaxHp;
            float toR = fx.ToHp / (float)fx.MaxHp;
            float mR;
            int mKick = 0;
            float mGlint = 0f;
            bool mLock = false;
            float lastImp = HealCeremonyState.OrbImpact[HealCeremonyState.OrbImpact.Length - 1];

            if (el < 0.06f)
            {
                mR = fromR;
            }
            else if (el < 0.24f)
            {
                float um = (el - 0.06f) / 0.18f;
                float ease = 1f - Mathf.Pow(1f - um, 3f) + 0.03f * Mathf.Sin(um * Mathf.PI);
                mR = fromR + (toR - fromR) * ease;
                mGlint = 0.4f;
            }
            else
            {
                mR = toR;
                if (el >= lastImp && el < lastImp + 0.08f) { mKick = 1; mGlint = 1f; }
                else if (el >= 0.24f && el < 0.32f) mGlint = 0.85f;
                mLock = el >= lastImp;
            }

            float impactFlash = 0f, slosh = 0f, heartPulse = 0f;
            int tickBounce = 0;
            for (int i = 0; i < HealCeremonyState.OrbImpact.Length; i++)
            {
                float dt = el - HealCeremonyState.OrbImpact[i];
                if (dt >= 0f && dt <= 0.24f)
                {
                    impactFlash = Mathf.Max(impactFlash, Mathf.Clamp01(1f - dt / 0.16f));
                    float df = dt / 0.04f;
                    slosh += Mathf.Exp(-df * 0.45f) * Mathf.Sin(df * 1.8f) * 0.9f;
                    if (dt < 0.04f) tickBounce = Mathf.Max(tickBounce, 2);
                    else if (dt < 0.08f) tickBounce = Mathf.Max(tickBounce, 1);
                    heartPulse = Mathf.Max(heartPulse, Mathf.Clamp01(1f - dt / 0.20f));
                }
            }

            bool surgeActive = el >= HealCeremonyState.OrbLaunch[0] && el <= lastImp + 0.16f;
            bool settle = el >= lastImp + 0.16f;
            float gleamU = (el >= lastImp + 0.06f && el <= lastImp + 0.42f) ? (el - (lastImp + 0.06f)) / 0.30f : -1f;
            float brassGlint = el >= lastImp ? Mathf.Clamp01(1f - Mathf.Abs(el - (lastImp + 0.14f)) / 0.22f) : 0f;
            bool flashGold = el >= lastImp + 0.08f && ((Mathf.FloorToInt(el * 25f) % 4) < 2);
            bool reachedFull = fx.ToHp >= fx.MaxHp && el >= lastImp + 0.10f;

            var dst = new Game2DGaugeArt.PixTarget(p);
            if (surgeActive)
            {
                Color32 haloC = fx.LastStand ? new Color32(214, 146, 36, 255) : new Color32(190, 56, 36, 255);
                for (int ry = -22; ry <= 22; ry += 2)
                    for (int rx = -130; rx <= 130; rx += 4)
                    {
                        float d = Mathf.Sqrt((rx / 130f) * (rx / 130f) + (ry / 22f) * (ry / 22f));
                        if (d < 1f) dst.Blend(GaugeCx + rx, GaugeCy + gaugeDy + ry, haloC, (1f - d) * 0.16f);
                    }
            }

            float curF = fx.CurrentHpFloat;
            DrawHeroHpRecoveryGauge(
                p, GaugeCx, GaugeCy + gaugeDy,
                curF, fx.FromHp, fx.ToHp, fx.MaxHp,
                fx.LastStand, Mathf.Max(0, Mathf.RoundToInt(curF) - fx.FromHp), tSec,
                slosh, impactFlash, surgeActive, settle,
                gleamU, brassGlint, tickBounce, flashGold,
                reachedFull ? 1f : 0f, reachedFull, heartPulse,
                mR, mKick, mGlint, mLock);

            // 焚き火 (164, 90) からルビー/琥珀液面へ飛翔するオーブ
            float menX = Tx0 + Tw * (curF / fx.MaxHp);
            for (int i = 0; i < HealCeremonyState.OrbLaunch.Length; i++)
            {
                float lf = HealCeremonyState.OrbLaunch[i];
                float imp = HealCeremonyState.OrbImpact[i];
                if (el >= lf && el < imp)
                {
                    float u = (el - lf) / HealCeremonyState.OrbFlight;
                    float arcLift = 24f + i * 3f;
                    int ox = Mathf.RoundToInt(FireOx + (i - 2) * 5 + (menX - FireOx) * u);
                    int oy = Mathf.RoundToInt(FireOy + (GaugeCy + gaugeDy - FireOy) * u - Mathf.Sin(u * Mathf.PI) * arcLift);
                    DrawEmberOrb(p, ox, oy, u > 0.35f ? 3 : 2, fx.LastStand);
                    float uPrev = Mathf.Max(0f, u - 0.16f);
                    int tx = Mathf.RoundToInt(FireOx + (i - 2) * 5 + (menX - FireOx) * uPrev);
                    int ty = Mathf.RoundToInt(FireOy + (GaugeCy + gaugeDy - FireOy) * uPrev - Mathf.Sin(uPrev * Mathf.PI) * arcLift);
                    p.Set(tx, ty, Gold2);
                }
                else if (el >= imp && el < imp + 0.16f)
                {
                    float ageU = (el - imp) / 0.16f;
                    int ix = Mathf.RoundToInt(menX);
                    int iy = GaugeCy + gaugeDy;
                    if (ageU < 0.45f)
                        Game2DShopRefillFx.DrawPixelStar(dst, ix, iy, ageU < 0.22f ? 3 : 2, WhiteGold, Gold2);
                    for (int k = 0; k < 6; k++)
                    {
                        float ang = (k * 60f + 15f) * Mathf.Deg2Rad;
                        float dist = 3f + ageU * 14f;
                        p.Set(Mathf.RoundToInt(ix + Mathf.Cos(ang) * dist),
                              Mathf.RoundToInt(iy + Mathf.Sin(ang) * dist * 0.72f),
                              ageU < 0.5f ? WhiteGold : Gold2);
                    }
                }
            }
        }

        // =====================================================================
        //  6. 儀式 2: 鍛える (鞄ポップアウト → 厳密 2×2 放射衝撃波 ×3 → 鞄帰還)
        // =====================================================================

        public const int BagRectX = 16, BagRectY = 32, BagRectW = 22, BagRectH = 22;
        public const int BagCenterX = BagRectX + BagRectW / 2; // 27
        public const int BagCenterY = BagRectY + BagRectH / 2; // 43
        public const int ForgeCenterX = 240, ForgeCenterY = 96;

        public sealed class ForgeCeremonyState
        {
            public bool Active;
            public Game2DRestView.ForgePreview Preview;
            public int MatsBefore, SelIdx;
            public float Elapsed;
            public bool Strike1Sfx, Strike2Sfx, Strike3Sfx, BagTuckSfx;

            public const float Phase1End    = 0.24f; // 鞄から飛び出し
            public const float Strike1Time  = 0.62f; // 打撃 1
            public const float Strike2Time  = 0.90f; // 打撃 2 (2段強化時は銀+/金+閃光)
            public const float Strike3Time  = 1.22f; // 強打撃 3 (進化/完成)
            public const float Phase2End    = 1.60f; // 鍛造フィニッシュ終了
            public const float TuckArrive   = 1.94f; // 鞄 (27,43) 着座
            public const float TotalDuration = 2.08f; // 鞄バウンス＆余韻
            public const float SkipGrace    = 0.20f;

            public bool CanSkip => Active && Elapsed >= SkipGrace;

            public int CurrentPhase
            {
                get
                {
                    if (!Active) return 0;
                    if (Elapsed < Phase1End) return 1;
                    if (Elapsed < Phase2End) return 2;
                    return 3;
                }
            }

            public void Start(Game2DRestView.ForgePreview preview, int matsBefore, int selIdx)
            {
                Preview = preview;
                MatsBefore = Mathf.Max(0, matsBefore);
                SelIdx = selIdx;
                Elapsed = 0f;
                Strike1Sfx = Strike2Sfx = Strike3Sfx = BagTuckSfx = false;
                Active = true;
            }

            public void Reset()
            {
                Active = false;
                Elapsed = 0f;
                Strike1Sfx = Strike2Sfx = Strike3Sfx = BagTuckSfx = false;
            }

            /// <summary>進行を進め、完了したら true を返す。</summary>
            public bool Step(float dt, bool playSfx = true)
            {
                if (!Active) return false;
                Elapsed += Mathf.Clamp(dt, 0f, 0.05f);
                if (playSfx)
                {
                    if (!Strike1Sfx && Elapsed >= Strike1Time)
                    {
                        Strike1Sfx = true;
                        Game2DSfx.Play("hit_shield", 0.58f, 0.95f);
                    }
                    if (!Strike2Sfx && Elapsed >= Strike2Time)
                    {
                        Strike2Sfx = true;
                        Game2DSfx.Play("hit_shield", 0.65f, 1.12f);
                    }
                    if (!Strike3Sfx && Elapsed >= Strike3Time)
                    {
                        Strike3Sfx = true;
                        Game2DSfx.Play("crit_shield", 0.62f, 1.05f);
                        if (Preview.beforeRarity != Preview.afterRarity)
                            Game2DSfx.Play("decide", 0.65f, 1.15f);
                    }
                    if (!BagTuckSfx && Elapsed >= TuckArrive)
                    {
                        BagTuckSfx = true;
                        Game2DSfx.Play("pot_close", 0.85f, 1.12f);
                    }
                }
                if (Elapsed >= TotalDuration)
                {
                    Active = false;
                    return true;
                }
                return false;
            }

            public int DisplayMaterials
            {
                get
                {
                    int cost = Mathf.Max(0, Preview.totalCost);
                    if (!Active) return Mathf.Max(0, MatsBefore - cost);
                    if (Elapsed < 0.28f || cost == 0) return MatsBefore;
                    if (Elapsed >= 0.62f) return Mathf.Max(0, MatsBefore - cost);
                    float u = (Elapsed - 0.28f) / 0.34f;
                    int spent = Mathf.Clamp(Mathf.CeilToInt(u * cost), 0, cost);
                    return Mathf.Max(0, MatsBefore - spent);
                }
            }
        }

        // ── 厳密 2×2 ピクセルロック FX プリミティブ (240×135 論理格子・1×1 混在ゼロ!) ──

        public static void Put2x(KitPix p, int bx, int by, Color32 col)
        {
            if (bx >= 0 && bx < 240 && by >= 0 && by < 135)
                p.Rect(bx * 2, by * 2, 2, 2, col);
        }

        public static void Blend2x(KitPix p, int bx, int by, Color32 col, float alpha)
        {
            if (bx < 0 || bx >= 240 || by < 0 || by >= 135 || alpha <= 0.004f) return;
            var dst = new Game2DGaugeArt.PixTarget(p);
            int x0 = bx * 2, y0 = by * 2;
            dst.Blend(x0, y0, col, alpha);
            dst.Blend(x0 + 1, y0, col, alpha);
            dst.Blend(x0, y0 + 1, col, alpha);
            dst.Blend(x0 + 1, y0 + 1, col, alpha);
        }

        public static void DrawStar2x(KitPix p, int cx1x, int cy1x, int sr, Color32 colOuter)
        {
            int bx = cx1x >> 1, by = cy1x >> 1;
            Put2x(p, bx, by, PureWhite);
            for (int k = 1; k <= sr; k++)
            {
                Color32 sc = k == 1 ? PureWhite : colOuter;
                Put2x(p, bx - k, by, sc); Put2x(p, bx + k, by, sc);
                Put2x(p, bx, by - k, sc); Put2x(p, bx, by + k, sc);
            }
        }

        // 角度プロファイル (render_rest_v7_clean_density.py _get_profile_2x 厳密移植)
        private const int AngBins = 360;
        private readonly struct RadialProf
        {
            public readonly float outSp, inNd, bandM, fineRay;
            public RadialProf(float o, float i, float b, float f) { outSp = o; inNd = i; bandM = b; fineRay = f; }
        }
        private static readonly Dictionary<int, RadialProf[]> _profCache = new Dictionary<int, RadialProf[]>();

        private static RadialProf[] GetProfile2x(float seedRot)
        {
            int key = Mathf.RoundToInt(seedRot * 1000f);
            if (_profCache.TryGetValue(key, out var arr)) return arr;
            arr = new RadialProf[AngBins];
            const float TwoPi = Mathf.PI * 2f;
            for (int i = 0; i < AngBins; i++)
            {
                float a = (i * TwoPi) / AngBins + seedRot;
                float clump = 0.54f
                            + 0.30f * Mathf.Sin(a * 5f + 0.4f)
                            + 0.22f * Mathf.Cos(a * 7f - 1.1f)
                            + 0.14f * Mathf.Sin(a * 3f + 2.0f);
                clump = Mathf.Clamp(clump, 0.06f, 1.15f);

                float n1 = 0.5f + 0.5f * Mathf.Cos(a * 17f + 0.7f);
                float n2 = 0.5f + 0.5f * Mathf.Sin(a * 29f - 1.8f);
                float n3 = 0.5f + 0.5f * Mathf.Cos(a * 43f + 2.5f);
                float outSp = (0.48f * Mathf.Pow(n1, 2.1f) + 0.34f * Mathf.Pow(n2, 2.6f) + 0.18f * Mathf.Pow(n3, 3.0f)) * clump;
                float inNd  = (0.50f * Mathf.Pow(n2, 2.8f) + 0.50f * Mathf.Pow(n3, 3.2f)) * (0.40f + 0.60f * clump);
                float bandM = clump * (0.52f + 0.48f * (0.60f * n1 + 0.40f * n2));
                float fineRay = Mathf.Max(Mathf.Pow(n2, 4.5f), Mathf.Pow(n3, 5.5f) * 0.95f) * (0.35f + 0.65f * clump);
                arr[i] = new RadialProf(outSp, inNd, bandM, fineRay);
            }
            _profCache[key] = arr;
            return arr;
        }

        /// <summary>厳密 2×2 ピクセルロック放射集中線衝撃波 (render_rest_v7_clean_density.py 完全移植・240×135 格子)。</summary>
        public static void DrawRadialShockwave2x(KitPix p, int cx1x, int cy1x, int dt, int tier, Color32 accent, float seedRot)
        {
            int maxDt = tier == 1 ? 6 : (tier == 2 ? 7 : 10);
            if (dt < 0 || dt > maxDt) return;

            int bcx = cx1x >> 1, bcy = cy1x >> 1;
            var prof = GetProfile2x(seedRot);
            float u = dt / (float)maxDt;

            float rMid, coreThick, outLen, inLen;
            if (tier == 1)
            {
                rMid = 11.0f + dt * 5.2f;
                coreThick = Mathf.Max(0f, 4.5f * (1f - u * 1.45f));
                outLen = 11.0f + dt * 1.9f;
                inLen = 8.0f * (1f - u * 0.38f) + dt * 0.6f;
            }
            else if (tier == 2)
            {
                rMid = 12.5f + dt * 6.2f;
                coreThick = Mathf.Max(0f, 5.5f * (1f - u * 1.40f));
                outLen = 14.0f + dt * 2.2f;
                inLen = 10.0f * (1f - u * 0.32f) + dt * 0.7f;
            }
            else
            {
                rMid = 13.5f + dt * 7.2f;
                coreThick = Mathf.Max(0f, 6.8f * (1f - u * 1.35f));
                outLen = 18.0f + dt * 2.6f;
                inLen = 12.0f * (1f - u * 0.28f) + dt * 0.9f;
            }

            float fade = Mathf.Max(0f, 1f - Mathf.Pow(u, 1.55f) * 0.88f);
            int rMaxB = Mathf.CeilToInt(rMid + coreThick + outLen + 1f);
            int rMinB = Mathf.Max(0, Mathf.FloorToInt(rMid - coreThick - inLen - 1f));
            int rMax2 = rMaxB * rMaxB, rMin2 = rMinB * rMinB;

            int by0 = Mathf.Max(14, bcy - rMaxB);
            int by1 = Mathf.Min(134, bcy + rMaxB);
            int bx0 = Mathf.Max(0, bcx - rMaxB);
            int bx1 = Mathf.Min(239, bcx + rMaxB);

            const float TwoPi = Mathf.PI * 2f;
            const float Inv2Pi = AngBins / TwoPi;
            Color32 cCore = dt <= 2 ? PureWhite : WhiteGold;
            Color32 cMid  = dt <= 2 ? WhiteGold : accent;
            Color32 cTip  = (tier == 3 || dt >= 2) ? accent : Gold2;
            float linePhase = Mathf.Clamp01((u - 0.14f) / 0.48f);

            for (int by = by0; by <= by1; by++)
            {
                int dy = by - bcy;
                int dy2 = dy * dy;
                int bRow = (by & 3) * 4;
                for (int bx = bx0; bx <= bx1; bx++)
                {
                    int dx = bx - bcx;
                    int d2 = dx * dx + dy2;
                    if (d2 > rMax2 || d2 < rMin2 || d2 == 0) continue;

                    float r = Mathf.Sqrt(d2);
                    float ang = Mathf.Atan2(dy, dx);
                    if (ang < 0f) ang += TwoPi;
                    int bIdx = ((int)(ang * Inv2Pi)) % AngBins;
                    var pr = prof[bIdx];

                    if (linePhase > 0.02f)
                    {
                        float rayCut = 0.08f + linePhase * 0.44f + Mathf.Max(0f, u - 0.65f) * 0.30f;
                        if (pr.fineRay < rayCut && (linePhase > 0.52f || pr.bandM < linePhase * 0.95f))
                            continue;
                    }

                    float cTh = coreThick * pr.bandM * (1f - linePhase * 0.78f);
                    float dr = r - rMid;
                    float intensity;
                    if (dr >= 0f)
                    {
                        float effSp = pr.outSp * (1f - linePhase) + (0.28f + 0.72f * pr.fineRay) * linePhase;
                        float reach = cTh + outLen * effSp;
                        if (dr > reach) continue;
                        if (dr <= cTh * 0.70f) intensity = 1f;
                        else
                        {
                            intensity = Mathf.Max(0f, 1f - (dr - cTh * 0.70f) / Mathf.Max(0.8f, reach - cTh * 0.70f));
                            intensity = Mathf.Pow(intensity, linePhase < 0.5f ? 0.85f : 0.65f);
                        }
                    }
                    else
                    {
                        float ad = -dr;
                        float effNd = pr.inNd * (1f - linePhase) + (0.18f + 0.82f * pr.fineRay) * linePhase;
                        float reach = cTh * 0.65f + inLen * effNd;
                        if (ad > reach) continue;
                        if (ad <= cTh * 0.45f) intensity = 1f;
                        else
                        {
                            intensity = Mathf.Max(0f, 1f - (ad - cTh * 0.45f) / Mathf.Max(0.8f, reach - cTh * 0.45f));
                            intensity = Mathf.Pow(intensity, 1.05f);
                        }
                    }

                    if (linePhase > 0.35f && pr.fineRay > 0.50f)
                        intensity = Mathf.Min(1f, intensity * 1.25f);

                    float val = intensity * fade;
                    if (val < 0.14f) continue;

                    float thr = (Bayer4[bRow + (bx & 3)] + 0.5f) / 16f;
                    if (val >= 0.58f) Put2x(p, bx, by, cCore);
                    else if (val >= 0.32f) Put2x(p, bx, by, ((val - 0.32f) / 0.26f > thr) ? cCore : cMid);
                    else if ((val - 0.14f) / 0.18f > thr) Put2x(p, bx, by, cTip);
                }
            }
        }

        private static readonly (int ox, int oy, float spd, int r0)[] SteamPuffs =
        {
            (-24,  0, 1.00f, 6), (-14, -4, 1.20f, 7), ( -4,  2, 0.90f, 5), (  6, -2, 1.10f, 7),
            ( 16,  1, 1.00f, 6), ( 26, -3, 0.85f, 5), (-18, -8, 1.15f, 6), ( 12, -7, 1.05f, 6),
            ( -8, -5, 1.25f, 7), ( 20, -6, 0.95f, 5),
        };

        /// <summary>厳密 2×2 ピクセルロック焼き入れ白蒸気 (render_rest_v7_clean_density.py 完全移植)。</summary>
        public static void DrawQuenchSteam2x(KitPix p, int cx1x, int cy1x, int age, Color32 tint)
        {
            if (age < 0 || age > 18) return;
            float u = age / 18f;
            int bcx = cx1x >> 1, bcy = cy1x >> 1;
            for (int idx = 0; idx < SteamPuffs.Length; idx++)
            {
                var sp = SteamPuffs[idx];
                int px = Mathf.RoundToInt(bcx + (sp.ox * 0.5f) * (1f + u * 0.45f) + Mathf.Sin(age * 0.45f + idx) * 1.2f);
                int py = Mathf.RoundToInt(bcy + (sp.oy * 0.5f) - age * sp.spd * 0.95f);
                int rad = Mathf.Max(1, Mathf.RoundToInt((sp.r0 * 0.5f) * (0.65f + u * 0.65f) * (1f - Mathf.Max(0f, (u - 0.55f) * 2.1f))));
                if (rad <= 0 || py < 14) continue;
                float alpha = Mathf.Max(0f, (1f - u) * 0.68f);
                for (int dy = -rad; dy <= rad; dy++)
                    for (int dx = -rad; dx <= rad; dx++)
                    {
                        if (dx * dx + dy * dy > rad * rad) continue;
                        float thr = (Bayer4[((py + dy) & 3) * 4 + ((px + dx) & 3)] + 0.5f) / 16f;
                        if (alpha > thr * 0.85f) Blend2x(p, px + dx, py + dy, tint, alpha * 0.72f);
                    }
            }
        }

        private static bool[] _weaponOcc;

        /// <summary>整数スナップ拡大武器描画 (16 / 32 / 64 / 96px・溶融 2×2 Bayer 赤熱 + 白熱 + レアリティ輪郭オーラ + 2 段階斜め刀身光沢)。</summary>
        private static void DrawHeroWeaponScaled(
            KitPix p, KitSrc src, int cx, int cy, int targetSize,
            float heat, float whiteHot, Color32? auraCol, float auraStr,
            float sheenU, Color32 sheenCol)
        {
            if (src == null || src.px == null || src.w <= 0 || src.h <= 0) return;
            var dst = new Game2DGaugeArt.PixTarget(p);
            int ox = cx - targetSize / 2;
            int oy = cy - targetSize / 2;

            // 96×96 時は元 32×32 セル基準の輪郭オーラ / 暗縁
            if (targetSize >= 64)
            {
                int cw = src.w, ch = src.h;
                int scale = Mathf.Max(1, targetSize / cw);
                if (_weaponOcc == null || _weaponOcc.Length < cw * ch) _weaponOcc = new bool[cw * ch];
                for (int j = 0; j < ch; j++)
                    for (int i = 0; i < cw; i++)
                        _weaponOcc[j * cw + i] = src.px[j * cw + i].a >= 128;

                Color32 rimCol = (auraCol.HasValue && auraStr > 0.06f) ? auraCol.Value
                               : (heat > 0.15f ? new Color32(255, 118, 34, 255) : Edge);
                float rimAlpha = (auraCol.HasValue && auraStr > 0.06f) ? auraStr * 0.72f
                               : (heat > 0.15f ? heat * 0.55f : 0.72f);

                for (int j = 0; j < ch; j++)
                    for (int i = 0; i < cw; i++)
                    {
                        if (_weaponOcc[j * cw + i]) continue;
                        bool adj = (i > 0 && _weaponOcc[j * cw + i - 1])
                                || (i + 1 < cw && _weaponOcc[j * cw + i + 1])
                                || (j > 0 && _weaponOcc[(j - 1) * cw + i])
                                || (j + 1 < ch && _weaponOcc[(j + 1) * cw + i]);
                        if (!adj) continue;
                        for (int dy = 0; dy < scale; dy++)
                            for (int dx = 0; dx < scale; dx++)
                                dst.Blend(ox + i * scale + dx, oy + j * scale + dy, rimCol, rimAlpha);
                    }
            }

            float invSize = 1f / Mathf.Max(1, targetSize);
            for (int y = 0; y < targetSize; y++)
            {
                int sy = Mathf.Clamp(y * src.h / targetSize, 0, src.h - 1);
                int sRow = sy * src.w;
                for (int x = 0; x < targetSize; x++)
                {
                    int sx = Mathf.Clamp(x * src.w / targetSize, 0, src.w - 1);
                    var c = src.px[sRow + sx];
                    if (c.a < 128) continue;
                    Color32 col = new Color32(c.r, c.g, c.b, 255);

                    if (heat > 0.02f)
                    {
                        float prog = ((targetSize - y) * 0.52f + x * 0.48f) * invSize;
                        float hLocal = Mathf.Clamp01(heat * 1.40f - prog * 0.38f);
                        float bThr = (Bayer4[((y >> 1) & 3) * 4 + ((x >> 1) & 3)] + 0.5f) / 16f;
                        if (hLocal > bThr * 0.82f)
                        {
                            float lum = (c.r * 0.30f + c.g * 0.59f + c.b * 0.11f) / 255f;
                            Color32 molt = lum > 0.55f ? new Color32(255, 232, 128, 255)
                                         : lum > 0.26f ? new Color32(252, 134,  34, 255)
                                         : new Color32(178,  42,  20, 255);
                            col = Game2DGaugeArt.MixRgb(col, molt, Mathf.Min(1f, hLocal * 0.94f));
                        }
                    }

                    if (whiteHot > 0.02f)
                        col = Game2DGaugeArt.MixRgb(col, WhiteGold, Mathf.Clamp01(whiteHot));

                    if (sheenU >= 0f && sheenU <= 1.25f)
                    {
                        float gxC = -24f + sheenU * (targetSize + 52f);
                        int slant = (y / 2) * 2;
                        float distG = Mathf.Abs(x - (gxC - slant));
                        if (distG < 4.5f) col = Game2DGaugeArt.MixRgb(col, sheenCol, 0.94f);
                        else if (distG < 8.5f) col = Game2DGaugeArt.MixRgb(col, sheenCol.r == WhiteGold.r && sheenCol.g == WhiteGold.g ? Gold2 : sheenCol, 0.45f);
                    }

                    p.Set(ox + x, oy + y, col);
                }
            }
        }

        private static void DrawAnimatedBagHighlight(KitPix p, int dyBounce, float glowAlpha, Color32 glowCol, bool starGlint)
        {
            var dst = new Game2DGaugeArt.PixTarget(p);
            int bx = BagRectX, by = BagRectY + dyBounce;

            if (glowAlpha > 0.02f)
            {
                int bcx = BagCenterX >> 1, bcy = (BagCenterY + dyBounce) >> 1;
                for (int rdy = -9; rdy <= 9; rdy++)
                    for (int rdx = -9; rdx <= 9; rdx++)
                    {
                        float d = Mathf.Sqrt(rdx * rdx + rdy * rdy) / 9f;
                        if (d < 1f) Blend2x(p, bcx + rdx, bcy + rdy, glowCol, (1f - d) * glowAlpha * 0.55f);
                    }
            }

            // 既存の鞄位置 (16, 32) をベース暗色で覆い、バウンス後の鞄ポケットボタンを再描画
            Game2DGaugeArt.DrawPocketButton22(dst, bx, by, Game2DKit.UiIcon("bag"), hovered: glowAlpha > 0.20f);

            if (glowAlpha > 0.25f)
            {
                Color32 rimCol = Game2DGaugeArt.MixRgb(glowCol, WhiteGold, glowAlpha * 0.6f);
                p.Rect(bx + 1, by, BagRectW - 2, 1, rimCol);
                p.Rect(bx + 1, by + BagRectH - 1, BagRectW - 2, 1, rimCol);
                p.Rect(bx, by + 1, 1, BagRectH - 2, rimCol);
                p.Rect(bx + BagRectW - 1, by + 1, 1, BagRectH - 2, rimCol);
            }

            if (starGlint)
                DrawStar2x(p, BagCenterX + 8, BagCenterY + dyBounce - 8, 2, glowCol);
        }

        /// <summary>儀式 2 (鍛える) のオーバーレイ描画: Phase 1 鞄飛び出し → Phase 2 厳密 2×2 放射衝撃波×3 → Phase 3 鞄帰還。</summary>
        public static void DrawForgeCeremonyOverlay(KitPix p, ForgeCeremonyState fx, RectInt matPlateRect, float tSec)
        {
            if (p == null || fx == null || !fx.Active) return;

            var fp = fx.Preview;
            float el = fx.Elapsed;

            bool rarityEvolved = fp.beforeRarity != fp.afterRarity;
            Color32 auraEnd = OfficialRarityColor(fp.afterRarity);
            Color32 sheenEnd = fp.afterRarity == ItemRarity.LEGENDARY ? LegSpec : WhiteGold;
            Color32 shockAccent = rarityEvolved ? auraEnd : Gold2;

            // 全画面シネマティック暗転 (Phase 3 終盤で軽く戻し、鞄収納を見せる)
            float dimS = Mathf.Clamp01(el / 0.16f) * 0.78f;
            if (el > ForgeCeremonyState.TuckArrive)
                dimS *= Mathf.Lerp(1f, 0.35f, Mathf.Clamp01((el - ForgeCeremonyState.TuckArrive) / (ForgeCeremonyState.TotalDuration - ForgeCeremonyState.TuckArrive)));
            DimScreenBands(p, dimS * 0.45f, dimS, Mathf.Min(0.88f, dimS * 1.15f), 28, 146);

            var beforeSpr = Game2DKit.ItemIcon(fp.beforeItemId);
            var afterSpr = Game2DKit.ItemIcon(fp.afterItemId) ?? beforeSpr;

            // ── Phase 1 (0.00..0.24s): 鞄 (16, 32) ポップアウト → 中央 (240, 96) ──
            if (el < ForgeCeremonyState.Phase1End)
            {
                float u = Mathf.Clamp01(el / ForgeCeremonyState.Phase1End);
                float ease = 1f - Mathf.Pow(1f - u, 2.2f);
                int bagDy = el < 0.08f ? -2 : (el < 0.14f ? -1 : 0);
                float bagGlow = Mathf.Clamp01(1f - el / 0.22f);
                DrawAnimatedBagHighlight(p, bagDy, bagGlow, Gold2, el < 0.14f);

                // 厳密 2×2 ゴールド軌跡スパーク (Bag -> Weapon の弧を明瞭に可視化)
                for (int k = 1; k <= 7; k++)
                {
                    float lu = ease * (1f - k * 0.125f);
                    if (lu <= 0.02f) continue;
                    int tx = Mathf.RoundToInt(Mathf.Lerp(BagCenterX, ForgeCenterX, lu));
                    int ty = Mathf.RoundToInt(Mathf.Lerp(BagCenterY, ForgeCenterY, lu) - Mathf.Sin(lu * Mathf.PI) * 26f);
                    Color32 tc = k <= 2 ? PureWhite : (k <= 4 ? WhiteGold : (k <= 6 ? Gold2 : new Color32(238, 112, 34, 255)));
                    Put2x(p, tx >> 1, ty >> 1, tc);
                    if (k == 2 || k == 4)
                        Put2x(p, (tx - 2) >> 1, (ty + 2) >> 1, Gold2);
                }

                int wx = Mathf.RoundToInt(Mathf.Lerp(BagCenterX, ForgeCenterX, ease));
                int wy = Mathf.RoundToInt(Mathf.Lerp(BagCenterY, ForgeCenterY, ease) - Mathf.Sin(ease * Mathf.PI) * 26f);
                int sz = u < 0.25f ? 16 : (u < 0.50f ? 32 : (u < 0.78f ? 64 : 96));
                DrawHeroWeaponScaled(p, beforeSpr, wx, wy, sz, 0f, 0f, Gold2, bagGlow * 0.55f, -1f, WhiteGold);
                return;
            }

            // ── Phase 3 (1.60..2.08s): 凱旋ホップ → 鞄 (27, 43) へ帰還収納＆バウンス ──
            if (el >= ForgeCeremonyState.Phase2End)
            {
                if (el < 1.68f)
                {
                    // 短い祝福ホップ (240, 88 -> 82)
                    float hu = (el - ForgeCeremonyState.Phase2End) / 0.08f;
                    int hopY = ForgeCenterY - Mathf.RoundToInt(Mathf.Sin(hu * Mathf.PI) * 6f);
                    DrawHeroWeaponScaled(p, afterSpr, ForgeCenterX, hopY, 96, 0f, 0f, auraEnd, 0.85f, -1f, sheenEnd);
                    DrawForgeHeaderText(p, fp.afterName, OfficialRarityLabel(fp.afterRarity, fp.afterPlus, rarityEvolved), fp.afterRarity, true, 0);
                    DrawForgeStatLines(p, fp, auraEnd, rarityEvolved, 0);
                }
                else if (el < ForgeCeremonyState.TuckArrive)
                {
                    // 鞄 (27, 43) への弧線帰還 + 厳密 2×2 レアリティ軌跡スパーク
                    float u = Mathf.Clamp01((el - 1.68f) / (ForgeCeremonyState.TuckArrive - 1.68f));
                    float ease = u * u * (3f - 2f * u);
                    DrawAnimatedBagHighlight(p, 0, u * 0.65f, auraEnd, false);

                    for (int k = 1; k <= 6; k++)
                    {
                        float lu = Mathf.Max(0f, ease - k * 0.065f);
                        int tx = Mathf.RoundToInt(Mathf.Lerp(ForgeCenterX, BagCenterX, lu));
                        int ty = Mathf.RoundToInt(Mathf.Lerp(ForgeCenterY - 4, BagCenterY, lu) - Mathf.Sin(lu * Mathf.PI) * 26f);
                        Color32 tc = k <= 2 ? PureWhite : (k <= 4 ? auraEnd : Gold2);
                        Put2x(p, tx >> 1, ty >> 1, tc);
                    }

                    int wx = Mathf.RoundToInt(Mathf.Lerp(ForgeCenterX, BagCenterX, ease));
                    int wy = Mathf.RoundToInt(Mathf.Lerp(ForgeCenterY - 4, BagCenterY, ease) - Mathf.Sin(ease * Mathf.PI) * 26f);
                    int sz = u < 0.25f ? 96 : (u < 0.55f ? 64 : (u < 0.82f ? 32 : 16));
                    DrawHeroWeaponScaled(p, afterSpr, wx, wy, sz, 0f, 0f, auraEnd, 0.90f, -1f, sheenEnd);
                }
                else
                {
                    // 鞄着座インパクト: 2px バウンス + 黄金/レアリティ縁パルス + 2×2 4芒星＆6火花!
                    float au = Mathf.Clamp01((el - ForgeCeremonyState.TuckArrive) / (ForgeCeremonyState.TotalDuration - ForgeCeremonyState.TuckArrive));
                    int bagDy = au < 0.30f ? 2 : (au < 0.65f ? -2 : 0);
                    float bagGlow = Mathf.Clamp01(1f - au * 0.65f);
                    DrawAnimatedBagHighlight(p, bagDy, bagGlow, auraEnd, true);

                    for (int k = 0; k < 6; k++)
                    {
                        float ang = (k * 60f - 25f) * Mathf.Deg2Rad;
                        float dist = 6f + au * 14f;
                        int sx = Mathf.RoundToInt(BagCenterX + Mathf.Cos(ang) * dist);
                        int sy = Mathf.RoundToInt(BagCenterY + bagDy + Mathf.Sin(ang) * dist);
                        Put2x(p, sx >> 1, sy >> 1, (k & 1) == 0 ? PureWhite : auraEnd);
                    }
                    DrawStar2x(p, BagCenterX, BagCenterY + bagDy - 12, au < 0.55f ? 2 : 1, auraEnd);
                }
                return;
            }

            // ── Phase 2 (0.24..1.60s): 溶融加熱 + 3 打厳密 2×2 放射集中線衝撃波 + 焼き入れ蒸気 ──
            int dt1 = Mathf.FloorToInt((el - ForgeCeremonyState.Strike1Time) * 25f);
            int dt2 = Mathf.FloorToInt((el - ForgeCeremonyState.Strike2Time) * 25f);
            int dt3 = Mathf.FloorToInt((el - ForgeCeremonyState.Strike3Time) * 25f);

            // 厳密 2px スナップ振動 (2×2 格子崩れ防止)
            int shX = 0, shY = 0;
            if (dt1 == 0) { shX = -2; shY = 2; }
            else if (dt1 == 1) { shX = 2; shY = 0; }
            else if (dt2 == 0) { shX = 2; shY = 2; }
            else if (dt2 == 1) { shX = -2; shY = 0; }
            else if (dt3 == 0) { shX = rarityEvolved ? 4 : 2; shY = 4; }
            else if (dt3 == 1) { shX = -2; shY = -2; }
            else if (dt3 == 2) { shX = 2; shY = 0; }

            float heat, whiteHot;
            if (el < ForgeCeremonyState.Strike1Time)
            {
                heat = Mathf.Clamp((el - 0.30f) / 0.32f, 0f, 0.82f);
                whiteHot = 0f;
            }
            else if (el < ForgeCeremonyState.Strike2Time)
            {
                heat = 0.90f;
                whiteHot = dt1 == 0 ? 0.30f : 0.08f;
            }
            else if (el < ForgeCeremonyState.Strike3Time)
            {
                float u3 = (el - ForgeCeremonyState.Strike2Time) / (ForgeCeremonyState.Strike3Time - ForgeCeremonyState.Strike2Time);
                heat = 0.96f;
                whiteHot = rarityEvolved ? Mathf.Clamp01(0.28f + u3 * 0.72f) : (dt2 == 0 ? 0.45f : 0.18f + u3 * 0.25f);
            }
            else
            {
                if (dt3 == 0) { heat = 1f; whiteHot = 1f; }
                else if (dt3 <= 3) { heat = Mathf.Max(0f, 0.88f - dt3 * 0.24f); whiteHot = Mathf.Max(0f, 0.78f - dt3 * 0.26f); }
                else { heat = Mathf.Max(0f, 0.24f - (dt3 - 3) * 0.05f); whiteHot = 0f; }
            }

            bool swapped = el >= ForgeCeremonyState.Strike3Time;
            var curSpr = swapped ? afterSpr : beforeSpr;

            // 1) 厳密 2×2 バックライトハロー
            if (heat > 0.08f || swapped)
            {
                Color32 haloCol = dt3 >= 2 ? auraEnd : new Color32(255, 118, 32, 255);
                float haloA = dt3 < 2 ? 0.28f * Mathf.Max(heat, whiteHot) : Mathf.Max(0.16f, 0.40f * Mathf.Exp(-dt3 * 0.08f));
                int bcx = ForgeCenterX >> 1, bcy = ForgeCenterY >> 1;
                for (int ry = -32; ry <= 32; ry++)
                    for (int rx = -44; rx <= 44; rx++)
                    {
                        float d = Mathf.Sqrt((rx / 44f) * (rx / 44f) + (ry / 32f) * (ry / 32f));
                        if (d < 1f) Blend2x(p, bcx + rx, bcy + ry, haloCol, (1f - d) * haloA);
                    }
            }

            // 2) 溶融上昇 2×2 火の粉 (RISING_HEAT_EMBERS[:14])
            if (heat > 0.20f)
            {
                int fi = Mathf.FloorToInt(el * 25f);
                for (int i = 0; i < 14; i++)
                {
                    int ex0 = -34 + (i * 17) % 69;
                    int ey0 = 32 - (i * 11) % 36;
                    float spd = 0.7f + (i % 4) * 0.28f;
                    int ph = (i * 7) % 14;
                    float ue = ((fi + ph) * 0.07f * spd) % 1f;
                    int bx = (ForgeCenterX + Mathf.RoundToInt(ex0 + Mathf.Sin(ue * 8f + ph) * 4f)) >> 1;
                    int by = (ForgeCenterY + Mathf.RoundToInt(ey0 - ue * 72f)) >> 1;
                    if (by >= 12 && by <= 78)
                        Put2x(p, bx, by, ue < 0.25f ? WhiteGold : (ue < 0.55f ? Gold2 : new Color32(238, 92, 32, 255)));
                }
            }

            // 3) 96×96 ヒーロー武器本体 (箱なし・金床なし・ハンマーなし!)
            float sheenU = (el >= ForgeCeremonyState.Strike3Time + 0.08f && el <= ForgeCeremonyState.Phase2End)
                ? (el - (ForgeCeremonyState.Strike3Time + 0.08f)) / 0.28f : -1f;
            float auraS = swapped ? Mathf.Clamp01((el - ForgeCeremonyState.Strike3Time) / 0.16f) : 0f;
            int wpnBob = (dt3 >= 4 && ((Mathf.FloorToInt(el * 25f) / 6) % 2 == 0)) ? -2 : 0;
            DrawHeroWeaponScaled(
                p, curSpr, ForgeCenterX + shX, ForgeCenterY + shY + wpnBob, 96,
                heat, whiteHot, auraS > 0f ? (Color32?)auraEnd : null, auraS, sheenU, sheenEnd);

            // 4) 右上素材プレートから武器芯へ飛ぶ鋳鉄インゴット (厳密 2px スナップ)
            int matSrcX = matPlateRect.width > 0 ? matPlateRect.x + 10 : 446;
            int matSrcY = matPlateRect.height > 0 ? matPlateRect.y + 9 : 16;
            int ingotCount = Mathf.Clamp(fp.totalCost, 1, 4);
            for (int idx = 0; idx < ingotCount; idx++)
            {
                float lf = 0.26f + idx * 0.08f;
                float imp = lf + 0.20f;
                if (el >= lf && el < imp)
                {
                    float u = (el - lf) / 0.20f;
                    int ix = Mathf.RoundToInt(Mathf.Lerp(matSrcX, ForgeCenterX, u) * 0.5f) * 2;
                    int iy = Mathf.RoundToInt((Mathf.Lerp(matSrcY, ForgeCenterY, u) - Mathf.Sin(u * Mathf.PI) * 24f) * 0.5f) * 2;
                    DrawMaterialIngot10(p, ix - 5, iy - 5);
                    Put2x(p, (ix + 6) >> 1, (iy - 2) >> 1, Gold2);
                }
            }

            // 5) 3 打エスカレーション厳密 2×2 放射集中線衝撃波 + 厳密 2×2 火花噴出
            DrawForgeStrike2x(p, ForgeCenterX + shX, ForgeCenterY + shY, dt1, 1, Gold2, 0.15f, false);
            DrawForgeStrike2x(p, ForgeCenterX + shX, ForgeCenterY + shY, dt2, 2, Gold2, 1.35f, false);
            DrawForgeStrike2x(p, ForgeCenterX + shX, ForgeCenterY + shY, dt3, 3, shockAccent, 2.55f, rarityEvolved);

            // 6) 打撃 3 後の厳密 2×2 焼き入れ白蒸気
            if (dt3 >= 2)
                DrawQuenchSteam2x(p, ForgeCenterX, ForgeCenterY + 8, dt3 - 2,
                    fp.afterRarity == ItemRarity.LEGENDARY ? LegSpec : new Color32(226, 236, 248, 255));

            // 7) 武器上部: 武器名 + 公式レアリティ宝石紋章 (T2/T3/T4 厳禁!)
            string curName, curRarText;
            ItemRarity curRar;
            int pop = 0;
            if (!swapped)
            {
                if (fp.hasIntermediatePlus && el >= ForgeCeremonyState.Strike2Time)
                {
                    curName = !string.IsNullOrEmpty(fp.midName) ? fp.midName : (fp.beforeName + "+");
                    curRar = fp.beforeRarity;
                    curRarText = OfficialRarityLabel(fp.beforeRarity, 1, false);
                    pop = (dt2 == 0 || dt2 == 1) ? 2 : 0;
                }
                else
                {
                    curName = fp.beforeName;
                    curRar = fp.beforeRarity;
                    curRarText = OfficialRarityLabel(fp.beforeRarity, fp.beforePlus, false);
                }
            }
            else
            {
                curName = fp.afterName;
                curRar = fp.afterRarity;
                curRarText = OfficialRarityLabel(fp.afterRarity, fp.afterPlus, rarityEvolved);
                pop = (dt3 == 0 || dt3 == 1) ? 2 : (dt3 == 2 ? 1 : 0);
            }
            DrawForgeHeaderText(p, curName, curRarText, curRar, swapped, pop);

            // 8) 武器下部: 防御/貫通増分 + 解禁パッシブ + 厳密 2×2 4 芒星きらめき
            if (dt3 >= 1)
            {
                int slide = Mathf.Max(0, (3 - dt3) * 2);
                DrawForgeStatLines(p, fp, auraEnd, rarityEvolved, slide);

                float st = (dt3 - 1) * 0.04f;
                int[] sdx = { -58, 60, -64, 62, 0 };
                int[] sdy = { -32, -28, 24, 26, -48 };
                float[] sph = { 0f, 0.25f, 0.50f, 0.75f, 0.18f };
                for (int i = 0; i < 5; i++)
                {
                    float su = (st * 2.6f + sph[i]) % 1f;
                    int sr = (su > 0.15f && su < 0.50f) ? 2 : 1;
                    DrawStar2x(p, ForgeCenterX + sdx[i], ForgeCenterY + sdy[i], sr, auraEnd);
                }
            }
        }

        private static void DrawForgeStrike2x(KitPix p, int cx, int cy, int dt, int tier, Color32 accent, float seedRot, bool rarityEvolved)
        {
            if (dt < 0) return;
            DrawRadialShockwave2x(p, cx, cy, dt, tier, accent, seedRot);

            if (dt <= 13)
            {
                int nSp = tier == 1 ? 10 : (tier == 2 ? 14 : 22);
                float mulV = tier == 1 ? 0.90f : (tier == 2 ? 1.15f : (rarityEvolved ? 1.42f : 1.24f));
                int baseMaxAge = tier == 1 ? 8 : (tier == 2 ? 10 : 14);
                const float TwoPi = Mathf.PI * 2f;

                for (int idx = 0; idx < nSp; idx++)
                {
                    int i = (idx * 36 / nSp) % 36;
                    float ang = i * (TwoPi / 36f);
                    float vx = Mathf.Cos(ang) * (2.6f + (i % 5) * 0.72f);
                    float vy = Mathf.Sin(ang) * (2.4f + ((i * 3) % 5) * 0.65f) - 1.4f;
                    float life = 0.65f + (i % 4) * 0.12f;
                    if (dt > (int)(life * baseMaxAge)) continue;

                    int bx = Mathf.RoundToInt((cx + vx * dt * mulV) * 0.5f);
                    int by = Mathf.RoundToInt((cy + vy * dt * mulV + 0.24f * dt * dt) * 0.5f);
                    if (by < 10 || by > 133) continue;
                    Color32 col = dt < 3 ? PureWhite
                                : (tier == 3 && rarityEvolved && (idx & 1) != 0) ? accent
                                : (dt < 6 ? Gold2 : new Color32(238, 112, 34, 255));
                    Put2x(p, bx, by, col);
                }
            }
        }

        private static void DrawForgeHeaderText(KitPix p, string name, string rarText, ItemRarity rarity, bool finished, int pop)
        {
            var dst = new Game2DGaugeArt.PixTarget(p);
            int nw = Game2DJpFont.Width(name ?? "");
            int bw = RarityBadgeWidth(rarText);
            const int gap = 8;
            int hx0 = ForgeCenterX - (nw + gap + bw) / 2;
            Color32 nameCol = finished ? OfficialRarityColor(rarity) : Bone;
            Game2DShopRefillFx.DrawOutlined1x(dst, name ?? "", hx0, 32 - pop, nameCol);
            DrawOfficialRarityBadge(p, hx0 + nw + gap + bw / 2, 30, rarText, rarity, pop);
        }

        private static void DrawForgeStatLines(KitPix p, Game2DRestView.ForgePreview fp, Color32 auraEnd, bool rarityEvolved, int slide)
        {
            var dst = new Game2DGaugeArt.PixTarget(p);
            string statLine = FormatForgeStatDelta(fp.defDelta, fp.armorPenDelta);
            if (!string.IsNullOrEmpty(statLine))
            {
                int sw1 = Game2DJpFont.Width(statLine);
                Game2DShopRefillFx.DrawOutlined1x(dst, statLine, ForgeCenterX - sw1 / 2, 144 + slide, GreenHi);
            }
            string subLine = !string.IsNullOrEmpty(fp.unlockedPassive)
                ? ("〈" + fp.unlockedPassive + "〉 解禁")
                : (rarityEvolved ? (OfficialRarityLabel(fp.afterRarity, fp.afterPlus, true) + " 達成") : "鍛造完了");
            int sw2 = Game2DJpFont.Width(subLine);
            Game2DShopRefillFx.DrawOutlined1x(dst, subLine, ForgeCenterX - sw2 / 2, 158 + slide, rarityEvolved ? auraEnd : NameGold);
        }

        public static string FormatForgeStatDelta(int defDelta, int armorPenDelta)
        {
            if (defDelta > 0 && armorPenDelta > 0) return "防御 +" + defDelta + "   貫通 +" + armorPenDelta;
            if (defDelta > 0) return "防御 +" + defDelta;
            if (armorPenDelta > 0) return "貫通 +" + armorPenDelta;
            return "";
        }

        public static string FormatForgeCompactStats(int defDelta, int armorPenDelta, string unlockedPassive)
        {
            string s = "";
            if (defDelta > 0) s += "防御+" + defDelta;
            if (armorPenDelta > 0) s += (s.Length > 0 ? "・" : "") + "貫通+" + armorPenDelta;
            if (!string.IsNullOrEmpty(unlockedPassive))
                s += (s.Length > 0 ? "・" : "") + unlockedPassive;
            return s;
        }

        // =====================================================================
        //  7. 共通ヘルパ
        // =====================================================================

        public static void DimScreenBands(KitPix p, float dimTop, float dimMid, float dimBot, int yTopEnd, int yBotStart)
        {
            float mTop = 1f - Mathf.Clamp01(dimTop);
            float mMid = 1f - Mathf.Clamp01(dimMid);
            float mBot = 1f - Mathf.Clamp01(dimBot);
            for (int y = 0; y < p.h; y++)
            {
                float mul = y < yTopEnd ? mTop : (y >= yBotStart ? mBot : mMid);
                int row = (p.h - 1 - y) * p.w;
                for (int x = 0; x < p.w; x++)
                {
                    var c = p.px[row + x];
                    p.px[row + x] = new Color32((byte)(c.r * mul), (byte)(c.g * mul), (byte)(c.b * mul), 255);
                }
            }
        }

        public static int DrawOutlinedLarge(KitPix p, string text, int x, int y, int scale, int tracking, Color32 col)
        {
            Game2DJpFont.DrawLarge(p, text, x - 1, y, scale, tracking, Edge);
            Game2DJpFont.DrawLarge(p, text, x + 1, y, scale, tracking, Edge);
            Game2DJpFont.DrawLarge(p, text, x, y - 1, scale, tracking, Edge);
            Game2DJpFont.DrawLarge(p, text, x, y + 1, scale, tracking, Edge);
            Game2DJpFont.DrawLarge(p, text, x + 1, y + 1, scale, tracking, Edge);
            Game2DJpFont.DrawLarge(p, text, x, y + 2, scale, tracking, Edge);
            return Game2DJpFont.DrawLarge(p, text, x, y, scale, tracking, col);
        }

        public static void DrawSmallArrowRight(KitPix p, int x, int midY, Color32 col)
        {
            p.Rect(x, midY, 5, 1, col);
            p.Set(x + 3, midY - 1, col);
            p.Set(x + 3, midY + 1, col);
        }
    }
}
