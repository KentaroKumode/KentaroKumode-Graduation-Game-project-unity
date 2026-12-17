using System;
using ItemSystem;
using UI.Game2D.Battle;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// ショップ刷新 (v9/v10 承認) の専用ピクセルアート演出・計器描画モジュール:
    /// <list type="bullet">
    /// <item>2×2 Ordered-Bayer ランタン呼吸光 (<c>(57, 44)</c>・背景木壁のみ照射)</item>
    /// <item>無枠浮遊・点滅ゴールド棚切替矢印 (<c>▶ 札</c> / <c>◀ 品</c>)</item>
    /// <item>面取りリベット付きアンティーク真鍮棚値札プレート</item>
    /// <item>上帯コンパクト物資キャニスター計器 (<c>56×19</c>・ミニバーなし) と Plan B 数量ステッパー</item>
    /// <item>モノリシック <c>254×28</c> 旋盤真鍮＆革サイトゲージ + 機械式深紅 <c>▽</c> 目標キャリッジ + 飛翔オーブ + 段階斜めガラス光沢の高速補給演出 (~0.88–1.18s)</item>
    /// </list>
    /// </summary>
    public static class Game2DShopRefillFx
    {
        // ── 承認パレット (v6/v7/v9/v10 厳密一致) ──
        private static readonly Color32 WhiteGold   = new Color32(255, 252, 232, 255);
        private static readonly Color32 GreenHi     = new Color32(160, 214, 160, 255);
        private static readonly Color32 BrassDeep   = new Color32( 84,  62,  32, 255);
        private static readonly Color32 CrimSpec    = new Color32(255, 198, 174, 255);
        private static readonly Color32 CrimHi      = new Color32(238,  78,  58, 255);
        private static readonly Color32 CrimMid     = new Color32(186,  42,  34, 255);
        private static readonly Color32 CrimDk      = new Color32(114,  22,  22, 255);
        private static readonly Color32 GlassRimDk  = new Color32( 12,   9,   7, 255);

        private static readonly int[] Bayer4 =
        {
             0,  8,  2, 10,
            12,  4, 14,  6,
             3, 11,  1,  9,
            15,  7, 13,  5,
        };

        // =========================================================================
        //  1. 2×2 ORDERED-BAYER BREATHING LANTERN LIGHT (57, 44)
        // =========================================================================

        private const int LanternW = 240, LanternH = 135;
        private const float LanternCx = 51f, LanternCy = 54f;
        private static float[] _lanternDist;

        private static void EnsureLanternDist()
        {
            if (_lanternDist != null) return;
            _lanternDist = new float[LanternW * LanternH];
            for (int by = 0; by < LanternH; by++)
            {
                float py = by * 2 + 1;
                float dy = (py - LanternCy) / 145f;
                int row = by * LanternW;
                for (int bx = 0; bx < LanternW; bx++)
                {
                    float px = bx * 2 + 1;
                    float dx = (px - LanternCx) / 265f;
                    _lanternDist[row + bx] = Mathf.Sqrt(dx * dx + dy * dy);
                }
            }
        }

        private static float SmoothStep01(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }

        /// <summary>3.36s 周期の有機的なランタン揺らぎ波 (-1..+1)。</summary>
        public static float LanternBreathWave(float tSec)
        {
            const float Period = 3.36f;
            float w = 2f * Mathf.PI / Period;
            float s = Mathf.Sin(tSec * w) * 0.72f
                    + Mathf.Sin(tSec * 2f * w + 0.7f) * 0.20f
                    + Mathf.Sin(tSec * 3f * w + 2.1f) * 0.08f;
            return Mathf.Clamp(s, -1f, 1f);
        }

        /// <summary>
        /// 厳密 2×2 格子・4×4 Ordered-Bayer 量子化のランタン呼吸光を背景木壁 (y=0..yLimit-1) のみに照射する。
        /// 商品アイコン・値札・HUD の描画前に呼ぶこと。
        /// </summary>
        public static void ApplyBreathingLantern2x2(KitPix p, int yLimit, float breath)
        {
            if (p == null || p.px == null || p.w <= 0 || p.h <= 0) return;
            EnsureLanternDist();
            breath = Mathf.Clamp(breath, -1f, 1f);
            int maxBy = Mathf.Min(LanternH, (Mathf.Min(p.h, yLimit) + 1) / 2);
            int maxBx = Mathf.Min(LanternW, (p.w + 1) / 2);
            float rMax = 1.00f + 0.26f * breath;
            const float Steps = 7f;

            for (int by = 0; by < maxBy; by++)
            {
                int dRow = by * LanternW;
                int bRow = (by & 3) * 4;
                int y0 = by * 2;
                int y1 = Mathf.Min(p.h, yLimit) - 1;
                for (int bx = 0; bx < maxBx; bx++)
                {
                    float d = _lanternDist[dRow + bx];
                    float uCur = SmoothStep01(1f - d / rMax);
                    float uBase = SmoothStep01(1f - d);
                    float delta = (uCur - uBase) * 1.45f + uCur * breath * 0.26f;
                    if (Mathf.Abs(delta) < 0.015f) continue;

                    float bayer = (Bayer4[bRow + (bx & 3)] + 0.5f) / 16f - 0.5f;
                    float q = Mathf.Round(delta * Steps + bayer * 0.85f) / Steps;
                    if (Mathf.Abs(q) < 0.01f) continue;

                    float mulR = Mathf.Clamp(1f + q * 0.62f, 0.66f, 1.34f);
                    float mulG = Mathf.Clamp(1f + q * 0.50f, 0.64f, 1.30f);
                    float mulB = Mathf.Clamp(1f + q * 0.24f, 0.66f, 1.18f);
                    float addR = Mathf.Max(0f, q * 30f);
                    float addG = Mathf.Max(0f, q * 18f);
                    float addB = Mathf.Max(0f, q * 4f);

                    int x0 = bx * 2;
                    for (int dy = 0; dy < 2; dy++)
                    {
                        int py = y0 + dy;
                        if (py > y1) break;
                        int pRow = (p.h - 1 - py) * p.w;
                        for (int dx = 0; dx < 2; dx++)
                        {
                            int px = x0 + dx;
                            if (px >= p.w) break;
                            var src = p.px[pRow + px];
                            int nr = (int)(src.r * mulR + addR);
                            int ng = (int)(src.g * mulG + addG);
                            int nb = (int)(src.b * mulB + addB);
                            p.px[pRow + px] = new Color32(
                                (byte)(nr > 255 ? 255 : (nr < 0 ? 0 : nr)),
                                (byte)(ng > 255 ? 255 : (ng < 0 ? 0 : ng)),
                                (byte)(nb > 255 ? 255 : (nb < 0 ? 0 : nb)),
                                src.a);
                        }
                    }
                }
            }

            // ランタン炎芯 2×2 パルス (56..59, 42..47)
            if (yLimit > 48)
            {
                if (breath > 0.25f)
                {
                    p.Rect(56, 44, 2, 2, WhiteGold);
                    p.Rect(58, 44, 2, 2, Game2DGaugeArt.Gold2);
                    p.Rect(56, 42, 2, 2, Game2DGaugeArt.Gold2);
                }
                else if (breath < -0.35f)
                {
                    p.Rect(56, 42, 4, 2, new Color32(196, 138, 48, 255));
                    p.Rect(56, 44, 4, 2, new Color32(238, 186, 82, 255));
                }
            }
        }

        // =========================================================================
        //  2. FLOATING BLINKING / BOBBING GOLD SHELF ARROWS (▶ 札 / ◀ 品)
        // =========================================================================

        private static readonly string[] ArrowRightGrid =
        {
            ".##........",
            ".###.......",
            ".####......",
            "..####.....",
            "...####....",
            "....####...",
            ".....####..",
            "......####.",
            ".....####..",
            "....####...",
            "...####....",
            "..####.....",
            ".####......",
            ".###.......",
            ".##........",
        };

        /// <summary>無枠・明滅＆微動するアンティーク金シェブロン矢印 (▶ 札 / ◀ 品)。</summary>
        public static void DrawFloatingShelfArrow(Game2DGaugeArt.PixTarget dst, int cx, int cy, bool right, float tSec, bool hovered, string label)
        {
            float pulse = 0.5f + 0.5f * Mathf.Sin(tSec * 5.2f);
            int dir = right ? 1 : -1;
            int bob = hovered ? 2 * dir : (pulse > 0.55f ? dir : 0);

            int gw = ArrowRightGrid[0].Length;
            int gh = ArrowRightGrid.Length;
            int ox = cx - gw / 2 + bob;
            int oy = cy - gh / 2;

            Color32 cHi, cMid, cDk;
            if (hovered)        { cHi = WhiteGold;              cMid = Game2DGaugeArt.Gold2;   cDk = Game2DGaugeArt.BrassHi; }
            else if (pulse > 0.65f) { cHi = WhiteGold;          cMid = Game2DGaugeArt.Gold2;   cDk = Game2DGaugeArt.Gold; }
            else if (pulse > 0.25f) { cHi = Game2DGaugeArt.Gold2; cMid = Game2DGaugeArt.Gold;  cDk = Game2DGaugeArt.BrassMid; }
            else                { cHi = Game2DGaugeArt.BrassHi; cMid = Game2DGaugeArt.BrassMid; cDk = Game2DGaugeArt.BrassDk; }

            // 柔らかい暖金ハロー (枠なし)
            if (hovered || pulse > 0.45f)
            {
                float ha = hovered ? 0.34f : (pulse - 0.45f) * 0.40f;
                for (int dy = -11; dy <= 11; dy++)
                {
                    float fy = dy / 11f;
                    for (int dx = -9; dx <= 9; dx++)
                    {
                        float fx = dx / 9f;
                        float d2 = fx * fx + fy * fy;
                        if (d2 < 1f) dst.Blend(cx + bob + dx, cy + dy, Game2DGaugeArt.Gold2, ha * (1f - d2));
                    }
                }
            }

            var rim = Game2DGaugeArt.AcquireRim(gw + 2, gh + 2);
            for (int dy = 0; dy < gh; dy++)
            {
                string row = ArrowRightGrid[dy];
                for (int dx = 0; dx < gw; dx++)
                {
                    int sx = right ? dx : (gw - 1 - dx);
                    if (row[sx] != '#') continue;
                    Color32 col;
                    if (dy <= 3 || (dy < gh / 2 && ((right && dx <= 4) || (!right && dx >= gw - 5)))) col = cHi;
                    else if (dy >= gh - 4) col = cDk;
                    else col = cMid;
                    rim.Set(dx + 1, dy + 1, col);
                }
            }
            rim.BlitWithRim(dst, ox - 1, oy - 1, gw + 2, gh + 2, Game2DGaugeArt.Edge);

            if (!string.IsNullOrEmpty(label))
            {
                int lw = Game2DJpFont.Width(label);
                int lx = cx - lw / 2 + (hovered ? bob : 0);
                int ly = oy + gh + 3;
                Color32 lcol = hovered ? WhiteGold : (pulse > 0.5f ? Game2DGaugeArt.Gold2 : Game2DGaugeArt.BrassHi);
                DrawOutlined1x(dst, label, lx, ly, lcol);
            }
        }

        // =========================================================================
        //  3. TOP-BAR COMPACT USER CANISTER PLATE (56×19, NO MINI BAR)
        // =========================================================================

        public const int CompactCanisterW = 56;

        /// <summary>ショップ上帯用のコンパクト物資キャニスタープレート (56×19・10×14 ユーザー缶 + 数値のみ・ミニバーなし)。</summary>
        public static int DrawCompactCanisterPlate(Game2DGaugeArt.PixTarget dst, int rx, int y, int sup, int cap)
        {
            const int W = CompactCanisterW;
            int x = rx - W;
            bool full = cap > 0 && sup >= cap;
            bool empty = sup <= 0;

            var rim = Game2DGaugeArt.AcquireRim(W + 2, 21);
            for (int dy = 1; dy <= 17; dy++)
                for (int dx = 1; dx < W - 1; dx++)
                {
                    if ((dy == 1 || dy == 17) && (dx == 1 || dx == W - 2)) continue;
                    Color32 col;
                    if (dy == 1)
                    {
                        if (dx <= 12) col = (dx == 4 || dx == 5) ? Game2DGaugeArt.BrassSpec : Game2DGaugeArt.BrassHi;
                        else col = (dx % 4 == 2 && dx < W - 3) ? Game2DGaugeArt.LeathStitch : Game2DGaugeArt.LeathHi;
                    }
                    else if (dy == 17) col = dx <= 12 ? Game2DGaugeArt.BrassShadow : Game2DGaugeArt.LeathShadow;
                    else if (dx == 1) col = dy < 10 ? Game2DGaugeArt.BrassHi : Game2DGaugeArt.BrassDk;
                    else if (dx == W - 2) col = dy < 10 ? Game2DGaugeArt.LeathMid : Game2DGaugeArt.LeathDk;
                    else if (dx == 15 && (dy == 2 || dy == 16)) col = Game2DGaugeArt.LeathDk;
                    else col = Game2DGaugeArt.LeathCavity;
                    rim.Set(dx, dy, col);
                }
            rim.Set(W - 3, 2, Game2DGaugeArt.BrassHi);
            rim.Set(W - 3, 16, Game2DGaugeArt.BrassShadow);
            rim.BlitWithRim(dst, x, y, W + 2, 21, Game2DGaugeArt.Edge);

            // ユーザー 10×14 キャニスターを左キャビティ (x+4, y+2) へ厳密配置
            dst.Rect(x + 3, y + 2, 13, 15, new Color32(22, 17, 15, 255));
            Game2DGaugeArt.DrawProvisionCanister(dst, x + 4, y + 2, empty);

            string ss = sup.ToString();
            string cs = "/" + cap;
            int totW = Game2DJpFont.Width(ss) + Game2DJpFont.Width(cs);
            int nx = x + 17 + Mathf.Max(0, (W - 20 - totW) / 2);
            dst.Text(ss, nx, y + 3, empty ? Game2DGaugeArt.RedHi : (full ? Game2DGaugeArt.Gold2 : Game2DGaugeArt.Bone));
            dst.Text(cs, nx + Game2DJpFont.Width(ss), y + 3, new Color32(162, 146, 126, 255));
            return W;
        }

        // =========================================================================
        //  4. DIMENSIONAL CHAMFERED ANTIQUE-BRASS SHELF PRICE PLAQUES (TagH=15)
        // =========================================================================

        /// <summary>
        /// v10 確定の面取りリベット付きアンティーク真鍮棚値札プレート (H=15)。
        /// 選択中もベタ黄色ではなく磨き真鍮枠＋深金茶凹み面＋白金文字で品格を保つ。
        /// </summary>
        public static bool DrawBrassPricePlaque(
            KitPix p, int cx, int y, int maxW, string priceText, ItemRarity? rarity,
            bool selected, bool hovered, bool disabled, bool soldOut, int glintTick,
            Func<KitPix, int, int, ItemRarity, bool, bool, int, bool> drawGem2x2)
        {
            const int H = 15;
            string txt = priceText ?? "";
            int gemW = (rarity.HasValue && !soldOut) ? 10 : 0;
            int gap = gemW > 0 ? 3 : 0;
            int maxTxtW = Mathf.Max(14, maxW - gemW - gap - 14);
            txt = Game2DJpFont.Clip(txt, maxTxtW);
            int tw = Game2DJpFont.Width(txt);
            int innerW = gemW + gap + tw;
            int w = Mathf.Min(maxW, Mathf.Max(36, innerW + (innerW + 16 <= maxW ? 16 : 12)));
            int x = cx - w / 2;
            var dst = new Game2DGaugeArt.PixTarget(p);

            // 棚板への 1px キャストシャドウ
            for (int dx = 2; dx < w - 2; dx++)
                dst.Blend(x + dx, y + H, new Color32(6, 4, 4, 255), 0.55f);

            Color32 rimTop, rimMid, rimBot, cavTop, cavMid, cavBot, rivHi, rivDk, txtCol;
            if (soldOut)
            {
                rimTop = new Color32(56, 48, 42, 255); rimMid = new Color32(38, 32, 28, 255); rimBot = new Color32(24, 20, 18, 255);
                cavTop = new Color32(14, 11, 10, 255); cavMid = new Color32(20, 16, 15, 255); cavBot = new Color32(16, 13, 12, 255);
                rivHi  = new Color32(72, 62, 54, 255); rivDk  = new Color32(24, 20, 18, 255);
                txtCol = new Color32(106, 96, 86, 255);
            }
            else if (selected && !disabled)
            {
                rimTop = Game2DGaugeArt.BrassSpec; rimMid = Game2DGaugeArt.BrassHi; rimBot = Game2DGaugeArt.BrassMid;
                cavTop = new Color32(34, 24, 12, 255); cavMid = new Color32(62, 44, 18, 255); cavBot = new Color32(44, 30, 14, 255);
                rivHi  = WhiteGold; rivDk = Game2DGaugeArt.BrassDk;
                txtCol = WhiteGold;
            }
            else if (hovered && !disabled)
            {
                rimTop = Game2DGaugeArt.BrassHi; rimMid = Game2DGaugeArt.BrassMid; rimBot = Game2DGaugeArt.BrassDk;
                cavTop = new Color32(22, 16, 12, 255); cavMid = new Color32(42, 33, 22, 255); cavBot = new Color32(30, 22, 16, 255);
                rivHi  = Game2DGaugeArt.BrassSpec; rivDk = Game2DGaugeArt.BrassShadow;
                txtCol = Game2DGaugeArt.Gold2;
            }
            else if (disabled)
            {
                rimTop = new Color32(90, 76, 58, 255); rimMid = new Color32(64, 54, 42, 255); rimBot = new Color32(40, 32, 26, 255);
                cavTop = new Color32(14, 12, 11, 255); cavMid = new Color32(24, 20, 18, 255); cavBot = new Color32(18, 15, 14, 255);
                rivHi  = new Color32(114, 98, 76, 255); rivDk = new Color32(30, 24, 20, 255);
                txtCol = new Color32(142, 132, 118, 255);
            }
            else
            {
                rimTop = Game2DGaugeArt.BrassMid; rimMid = Game2DGaugeArt.BrassDk; rimBot = Game2DGaugeArt.BrassShadow;
                cavTop = new Color32(16, 12, 10, 255); cavMid = new Color32(32, 25, 18, 255); cavBot = new Color32(24, 18, 14, 255);
                rivHi  = Game2DGaugeArt.BrassHi; rivDk = Game2DGaugeArt.BrassShadow;
                txtCol = Game2DGaugeArt.Gold;
            }

            var rim = Game2DGaugeArt.AcquireRim(w + 2, H + 2);
            bool selAct = selected && !disabled && !soldOut;
            for (int dy = 0; dy < H; dy++)
            {
                int inset = (dy == 0 || dy == H - 1) ? 1 : 0;
                for (int dx = inset; dx < w - inset; dx++)
                {
                    Color32 c;
                    if (dy == 0) c = dx < w - 3 ? rimTop : rimMid;
                    else if (dy == H - 1) c = rimBot;
                    else if (dx == 0) c = dy < H / 2 ? rimTop : rimMid;
                    else if (dx == w - 1) c = dy < H / 2 ? rimMid : rimBot;
                    else if (dy == 1) c = (selAct && dx >= 3 && dx <= w - 4) ? Game2DGaugeArt.BrassMid : cavTop;
                    else if (dy == H - 2) c = (selAct && dx >= 3 && dx <= w - 4) ? rimMid : cavBot;
                    else if (dx == 1 || dx == w - 2) c = (dx == 1 && dy < H - 3) ? rimMid : (dx == w - 2 ? cavBot : cavTop);
                    else c = dy <= H - 4 ? cavMid : cavBot;
                    rim.Set(dx + 1, dy + 1, c);
                }
            }
            rim.BlitWithRim(dst, x - 1, y - 1, w + 2, H + 2, Game2DGaugeArt.Edge);

            // 左右フランジ真鍮リベット + 上端中央真鍮ピン
            int my = y + H / 2;
            p.Set(x + 2, my - 1, rivHi); p.Set(x + 2, my, rivDk);
            p.Set(x + w - 3, my - 1, rivHi); p.Set(x + w - 3, my, rivDk);
            p.Set(cx, y - 1, Game2DGaugeArt.Edge); p.Set(cx, y, rivHi);

            int sx = x + (w - innerW) / 2;
            bool glint = false;
            if (gemW > 0 && drawGem2x2 != null)
                glint = drawGem2x2(p, sx, y + 2, rarity.Value, disabled, selAct, glintTick);
            Game2DJpFont.Draw(p, txt, sx + gemW + gap, y + 2, txtCol);
            return glint;
        }

        // =========================================================================
        //  5. PLAN B MECHANICAL PROVISION QUANTITY STEPPER
        // =========================================================================

        /// <summary>面取り機械式プッシュキー (`-`, `+`, `最大`)。</summary>
        public static void DrawMechKey(Game2DGaugeArt.PixTarget dst, int x, int y, int w, int h, string label,
            bool hovered, bool pressed, bool disabled, bool brassAccent = false)
        {
            var rim = Game2DGaugeArt.AcquireRim(w + 2, h + 2);
            for (int dy = 1; dy < h - 1; dy++)
                for (int dx = 1; dx < w - 1; dx++)
                {
                    if ((dy == 1 || dy == h - 2) && (dx == 1 || dx == w - 2)) continue;
                    Color32 col;
                    if (disabled)
                    {
                        col = dy == 1 ? new Color32(54, 50, 46, 255)
                            : dy == h - 2 ? new Color32(22, 20, 20, 255)
                            : (dx == 1 || dx == w - 2) ? new Color32(42, 38, 36, 255)
                            : new Color32(24, 22, 22, 255);
                    }
                    else if (pressed)
                    {
                        col = (dy == 1 || dx == 1) ? new Color32(14, 12, 14, 255)
                            : (dy == h - 2 || dx == w - 2) ? Game2DGaugeArt.BrassHi
                            : new Color32(30, 24, 18, 255);
                    }
                    else if (hovered)
                    {
                        col = dy == 1 ? (brassAccent ? Game2DGaugeArt.BrassSpec : Game2DKit.K5bAmberHi)
                            : dy == h - 2 ? Game2DGaugeArt.BrassShadow
                            : dx == 1 ? Game2DGaugeArt.BrassHi
                            : dx == w - 2 ? Game2DGaugeArt.BrassMid
                            : brassAccent ? new Color32(62, 48, 28, 255) : new Color32(50, 42, 30, 255);
                    }
                    else
                    {
                        col = dy == 1 ? (brassAccent ? Game2DGaugeArt.BrassHi : new Color32(132, 114, 84, 255))
                            : dy == h - 2 ? (brassAccent ? Game2DGaugeArt.BrassShadow : new Color32(24, 22, 24, 255))
                            : dx == 1 ? (brassAccent ? Game2DGaugeArt.BrassMid : new Color32(86, 76, 62, 255))
                            : dx == w - 2 ? (brassAccent ? Game2DGaugeArt.BrassDk : new Color32(52, 48, 46, 255))
                            : brassAccent ? new Color32(46, 36, 22, 255) : new Color32(34, 31, 30, 255);
                    }
                    rim.Set(dx, dy, col);
                }
            rim.BlitWithRim(dst, x, y, w + 2, h + 2, Game2DGaugeArt.Edge);

            int ty = y + (h - Game2DJpFont.Cell) / 2 + (pressed && !disabled ? 1 : 0);
            Color32 tCol = disabled ? new Color32(98, 92, 84, 255)
                : hovered ? Game2DGaugeArt.Gold2
                : brassAccent ? new Color32(246, 222, 152, 255) : Game2DGaugeArt.Bone;
            dst.TextC(label, x + w / 2, ty, tCol);
        }

        /// <summary>詳細ベイ左半分 (x=26..232, y=210, 206×19) に Plan B 数量ステッパーを描画し、各ボタンのヒット矩形を返す。</summary>
        public static void DrawCompactProvisionStepper(
            KitPix p, int x, int y, int curSup, int cap, int qty, int maxBuy,
            string hoverBtn, string pressBtn,
            out RectInt decR, out RectInt incR, out RectInt maxR)
        {
            const int W = 206, H = 19;
            var dst = new Game2DGaugeArt.PixTarget(p);
            bool blocked = curSup >= cap || maxBuy <= 0;
            int effQty = blocked ? 0 : Mathf.Clamp(qty, 1, maxBuy);
            bool canDec = !blocked && effQty > 1;
            bool canInc = !blocked && effQty < maxBuy;
            bool canMax = !blocked && effQty < maxBuy;

            // 凹みブロンズ鉄トレイ
            p.Rect(x, y, W, H, new Color32(20, 18, 17, 255));
            p.Rect(x, y, W, 1, new Color32(10, 9, 10, 255));
            p.Rect(x, y, 1, H, new Color32(10, 9, 10, 255));
            p.Rect(x + 1, y + H - 1, W - 1, 1, new Color32(72, 58, 38, 255));
            p.Rect(x + W - 1, y + 1, 1, H - 1, new Color32(72, 58, 38, 255));

            Game2DJpFont.Draw(p, "購入数", x + 5, y + 3, blocked ? new Color32(112, 104, 94, 255) : Game2DGaugeArt.DimC);

            // [-] (18x15)
            int bx = x + 44;
            decR = new RectInt(bx, y + 2, 18, 15);
            DrawMechKey(dst, decR.x, decR.y, decR.width, decR.height, "-",
                hovered: hoverBtn == "dec" && canDec, pressed: pressBtn == "dec" && canDec, disabled: !canDec);

            // アナログドラム風数量窓 `[ 4包 ]` (42x15)
            int wx = bx + 20, ww = 42;
            p.Rect(wx, y + 2, ww, 15, Game2DGaugeArt.Edge);
            for (int dy = 1; dy <= 13; dy++)
            {
                Color32 rowCol = (dy == 1 || dy == 13) ? new Color32(12, 10, 11, 255)
                    : (dy == 2 || dy == 12) ? new Color32(22, 19, 17, 255)
                    : (!blocked ? new Color32(34, 30, 24, 255) : new Color32(24, 22, 22, 255));
                p.Rect(wx + 1, y + 2 + dy, ww - 2, 1, rowCol);
            }
            p.Rect(wx + 1, y + 2, ww - 2, 1, Game2DGaugeArt.BrassDk);
            p.Rect(wx + 1, y + 16, ww - 2, 1, !blocked ? Game2DGaugeArt.BrassMid : new Color32(58, 52, 44, 255));
            if (blocked)
            {
                dst.TextC("0包", wx + ww / 2, y + 3, new Color32(110, 102, 92, 255));
            }
            else
            {
                string qs = effQty.ToString();
                int qw = Game2DJpFont.Width(qs) + 2 + Game2DJpFont.Width("包");
                int qx = wx + (ww - qw) / 2;
                Game2DJpFont.Draw(p, qs, qx, y + 3, Game2DGaugeArt.Gold2);
                Game2DJpFont.Draw(p, "包", qx + Game2DJpFont.Width(qs) + 2, y + 3, Game2DGaugeArt.Bone);
            }

            // [+] (18x15)
            int px = wx + ww + 2;
            incR = new RectInt(px, y + 2, 18, 15);
            DrawMechKey(dst, incR.x, incR.y, incR.width, incR.height, "+",
                hovered: hoverBtn == "inc" && canInc, pressed: pressBtn == "inc" && canInc, disabled: !canInc);

            // [最大] (36x15)
            int mx = px + 21;
            maxR = new RectInt(mx, y + 2, 36, 15);
            DrawMechKey(dst, maxR.x, maxR.y, maxR.width, maxR.height, "最大",
                hovered: hoverBtn == "max" && canMax, pressed: pressBtn == "max" && canMax, disabled: !canMax, brassAccent: true);
        }

        // =========================================================================
        //  6. FAST MONOLITHIC LIQUID GAUGE REFILL CHOREOGRAPHY (v6/v7/v9 確定)
        // =========================================================================

        public sealed class RefillFxState
        {
            public bool Active;
            public int FromSup, ToSup, Cap, GoldBefore, TotalCost, BoughtCount;
            public int OrbCount;
            public float Elapsed;
            public float EntryDur, OrbLaunchStart, OrbStagger, OrbFlight, LastImpactTime, SettleEnd, ExitDur, TotalDuration;
            public Vector2 OriginPx;

            public bool CanSkip => Active && Elapsed >= 0.16f;

            public void Start(int fromSup, int toSup, int cap, int goldBefore, int totalCost, int bought, RectInt originRect)
            {
                FromSup = Mathf.Max(0, fromSup);
                Cap = Mathf.Max(1, cap);
                ToSup = Mathf.Clamp(toSup, FromSup, Cap);
                GoldBefore = Mathf.Max(0, goldBefore);
                TotalCost = Mathf.Max(0, totalCost);
                BoughtCount = Mathf.Max(1, bought);
                OriginPx = new Vector2(originRect.x + originRect.width * 0.5f, originRect.y + originRect.height * 0.5f);

                EntryDur = 0.12f;
                OrbCount = Mathf.Clamp(BoughtCount, 1, 8);
                OrbFlight = 0.20f;
                OrbStagger = Mathf.Clamp(0.24f / OrbCount, 0.04f, 0.08f);
                OrbLaunchStart = 0.12f;
                LastImpactTime = OrbLaunchStart + (OrbCount - 1) * OrbStagger + OrbFlight;
                SettleEnd = LastImpactTime + 0.44f;
                ExitDur = 0.12f;
                TotalDuration = SettleEnd + ExitDur;
                Elapsed = 0f;
                Active = true;
            }

            public bool Step(float dt)
            {
                if (!Active) return false;
                Elapsed += Mathf.Clamp(dt, 0f, 0.05f);
                if (Elapsed >= TotalDuration)
                {
                    Active = false;
                    return true;
                }
                return true;
            }

            public void Skip()
            {
                Active = false;
                Elapsed = TotalDuration;
            }

            public float ComputeProgressFrac(out float sloshOut, out float impactFlashOut, out int tickBounceOut)
            {
                float gainedNorm = 0f;
                float sloshSum = 0f;
                float bestFlash = 0f;
                int bestBounce = 0;
                float perOrb = 1f / Mathf.Max(1, OrbCount);

                for (int oi = 0; oi < OrbCount; oi++)
                {
                    float impT = OrbLaunchStart + oi * OrbStagger + OrbFlight;
                    float dt = Elapsed - impT;
                    if (dt >= 0f)
                    {
                        float uS = Mathf.Clamp01(dt / 0.112f);
                        float uE = 1f - Mathf.Pow(1f - uS, 2.2f);
                        gainedNorm += perOrb * uE;
                        float df = dt / 0.04f;
                        sloshSum += 0.58f * Mathf.Exp(-df * 0.30f) * Mathf.Cos(df * 0.95f);
                        if (dt < 0.16f) bestFlash = Mathf.Max(bestFlash, 1f - dt / 0.16f);
                        if (dt < 0.04f) bestBounce = Mathf.Max(bestBounce, 3);
                        else if (dt < 0.08f) bestBounce = Mathf.Max(bestBounce, 1);
                    }
                }
                gainedNorm = Mathf.Clamp01(gainedNorm);
                sloshOut = Mathf.Clamp(sloshSum, -1.1f, 1.1f);
                impactFlashOut = bestFlash;
                tickBounceOut = bestBounce;
                return gainedNorm;
            }

            public int DisplaySup
            {
                get
                {
                    if (!Active) return ToSup;
                    float frac = ComputeProgressFrac(out _, out _, out _);
                    return Mathf.RoundToInt(Mathf.Lerp(FromSup, ToSup, frac));
                }
            }

            public int DisplayGold
            {
                get
                {
                    if (!Active) return Mathf.Max(0, GoldBefore - TotalCost);
                    float frac = ComputeProgressFrac(out _, out _, out _);
                    return Mathf.Max(0, Mathf.RoundToInt(GoldBefore - TotalCost * frac));
                }
            }
        }

        /// <summary>物資購入時の全画面ビネット＋モノリシック液体ゲージ回復オーバーレイを描画する。</summary>
        public static void DrawRefillOverlay(KitPix p, RefillFxState fx, float tSec)
        {
            if (p == null || fx == null || !fx.Active) return;

            const int GaugeCx = 240, GaugeCy = 112;
            const int Tw = 216;
            const int Tx0 = (GaugeCx - 127) + 24; // 137

            float frac = fx.ComputeProgressFrac(out float slosh, out float impactFlash, out int tickBounce);
            float curF = Mathf.Lerp(fx.FromSup, fx.ToSup, frac);
            float costF = fx.TotalCost * frac;
            int floatGain = Mathf.Max(0, Mathf.RoundToInt(curF) - fx.FromSup);

            float dimStrength;
            int gaugeDy;
            bool showHero = true;
            float glowStrength;

            if (fx.Elapsed < fx.EntryDur)
            {
                float u = Mathf.Clamp01(fx.Elapsed / Mathf.Max(0.001f, fx.EntryDur));
                dimStrength = Mathf.Clamp01(u * 1.5f);
                if (u < 0.33f) gaugeDy = Mathf.RoundToInt(Mathf.Lerp(26f, 6f, u / 0.33f));
                else if (u < 0.70f) gaugeDy = Mathf.RoundToInt(Mathf.Lerp(6f, -2f, (u - 0.33f) / 0.37f));
                else gaugeDy = Mathf.RoundToInt(Mathf.Lerp(-2f, 0f, (u - 0.70f) / 0.30f));
                glowStrength = (0.34f + 0.62f * (curF / fx.Cap)) * dimStrength;
            }
            else if (fx.Elapsed < fx.SettleEnd)
            {
                dimStrength = 1f;
                gaugeDy = 0;
                glowStrength = 0.34f + 0.62f * (curF / fx.Cap);
            }
            else
            {
                float u = Mathf.Clamp01((fx.Elapsed - fx.SettleEnd) / Mathf.Max(0.001f, fx.ExitDur));
                dimStrength = 1f - u;
                showHero = u < 0.72f;
                gaugeDy = Mathf.RoundToInt(u * u * 44f);
                glowStrength = 0.80f * (1f - u);
            }

            // 機械式深紅 ▽ 目標キャリッジのスライド (from -> to オーバーシュート着座)
            float fromR = fx.FromSup / (float)fx.Cap;
            float toR = fx.ToSup / (float)fx.Cap;
            float markerRatio;
            int markerKick = 0;
            float markerGlint = 0f;
            bool markerLocked = false;

            if (fx.Elapsed < 0.12f)
            {
                float mu = Mathf.Clamp01(fx.Elapsed / 0.10f);
                float over = mu < 0.82f ? Mathf.Lerp(fromR, toR + 0.03f, mu / 0.82f) : Mathf.Lerp(toR + 0.03f, toR, (mu - 0.82f) / 0.18f);
                markerRatio = Mathf.Clamp01(over);
            }
            else
            {
                markerRatio = toR;
                if (fx.Elapsed < 0.16f) { markerKick = -1; markerGlint = 0.90f; }
                else if (fx.Elapsed < 0.20f) { markerGlint = 0.40f; }
            }

            bool surgeActive = fx.Elapsed >= fx.OrbLaunchStart && fx.Elapsed < fx.LastImpactTime + 0.12f;
            bool settle = fx.Elapsed >= fx.LastImpactTime + 0.12f;
            float gleamU = -1f;
            float brassGlint = 0f;
            bool flashGold = false;
            bool isFull = fx.ToSup >= fx.Cap;
            float fullHalo = 0f;
            bool showFullStamp = false;

            if (fx.Elapsed >= fx.LastImpactTime + 0.08f)
            {
                float kf = (fx.Elapsed - (fx.LastImpactTime + 0.08f)) / 0.04f;
                markerLocked = true;
                if (kf < 1f) { markerKick = -1; markerGlint = 1f; }
                else if (kf <= 2.5f) { markerGlint = Mathf.Max(markerGlint, 1f - kf * 0.35f); }
                if (kf >= 1f && kf <= 8.5f) gleamU = (kf - 1f) / 6.5f;
                brassGlint = Mathf.Max(0f, 1f - Mathf.Abs(kf - 3f) * 0.28f);
                int kfi = Mathf.FloorToInt(kf);
                flashGold = kfi == 1 || kfi == 2 || kfi == 5 || kfi == 6 || kfi == 8 || kfi == 9;
                if (isFull && kf >= 1f)
                {
                    fullHalo = 1f;
                    showFullStamp = true;
                }
            }

            // 1) 全画面 (y=0..270) シネマティックビネット＋暖金バックライト
            ApplyVignetteAndGlow(p, p.h, dimStrength, GaugeCx, GaugeCy, glowStrength);

            if (!showHero) return;

            var dst = new Game2DGaugeArt.PixTarget(p);

            // 2) 発射点 (物資の包スロット) スター閃光
            for (int oi = 0; oi < fx.OrbCount; oi++)
            {
                float launchT = fx.OrbLaunchStart + oi * fx.OrbStagger;
                float dt = fx.Elapsed - launchT;
                if (dt >= 0f && dt < 0.12f)
                {
                    int rad = Mathf.Max(1, 3 - Mathf.FloorToInt(dt / 0.04f));
                    DrawPixelStar(dst, Mathf.RoundToInt(fx.OriginPx.x), Mathf.RoundToInt(fx.OriginPx.y), rad, WhiteGold, Game2DGaugeArt.Gold2);
                }
            }

            // 3) モノリシック 254×28 真鍮＆革サイトゲージ + 機械式赤 ▽ + 浮遊数値
            DrawHeroProvisionGauge(
                p, GaugeCx, GaugeCy + gaugeDy,
                curF, fx.FromSup, fx.ToSup, fx.Cap,
                costF, floatGain, tSec,
                slosh, impactFlash, surgeActive, settle,
                gleamU, brassGlint, tickBounce, flashGold,
                fullHalo, showFullStamp, impactFlash * 0.75f,
                markerRatio, markerKick, markerGlint, markerLocked);

            // 4) 飛翔黄金エリクサーオーブ & 着弾スパーク
            for (int oi = 0; oi < fx.OrbCount; oi++)
            {
                float launchT = fx.OrbLaunchStart + oi * fx.OrbStagger;
                float dt = fx.Elapsed - launchT;
                float stepTargetSup = Mathf.Lerp(fx.FromSup + 0.5f, fx.ToSup, fx.OrbCount <= 1 ? 1f : oi / (float)(fx.OrbCount - 1));
                int targetX = Tx0 + Mathf.Clamp(Mathf.RoundToInt((stepTargetSup / fx.Cap) * Tw), 4, Tw - 2);
                int targetY = GaugeCy + gaugeDy;

                if (dt >= 0f && dt < fx.OrbFlight)
                {
                    float u = dt / fx.OrbFlight;
                    float arcLift = 42f + (oi % 4) * 4f;
                    float oxP = fx.OriginPx.x + (targetX - fx.OriginPx.x) * Mathf.Pow(u, 0.90f);
                    float oyP = fx.OriginPx.y + (targetY - fx.OriginPx.y) * u - arcLift * Mathf.Sin(u * Mathf.PI);

                    // 3 点軌跡トレイル
                    int trCount = 0;
                    int t0x = 0, t0y = 0, t1x = 0, t1y = 0, t2x = 0, t2y = 0;
                    float[] lags = { 0.088f, 0.060f, 0.032f };
                    for (int li = 0; li < 3; li++)
                    {
                        float lt = dt - lags[li];
                        if (lt < 0f) continue;
                        float lu = lt / fx.OrbFlight;
                        int lx = Mathf.RoundToInt(fx.OriginPx.x + (targetX - fx.OriginPx.x) * Mathf.Pow(lu, 0.90f));
                        int ly = Mathf.RoundToInt(fx.OriginPx.y + (targetY - fx.OriginPx.y) * lu - arcLift * Mathf.Sin(lu * Mathf.PI));
                        if (trCount == 0) { t0x = lx; t0y = ly; }
                        else if (trCount == 1) { t1x = lx; t1y = ly; }
                        else { t2x = lx; t2y = ly; }
                        trCount++;
                    }
                    DrawElixirOrb(dst, oxP, oyP, trCount, t0x, t0y, t1x, t1y, t2x, t2y);
                }
                else if (dt >= fx.OrbFlight && dt < fx.OrbFlight + 0.20f)
                {
                    DrawImpactSparks(dst, targetX, targetY, (dt - fx.OrbFlight) / 0.20f);
                }
            }
        }

        /// <summary>全画面放射状ビネット＋暖金バックライト (v6/v9 確定式)。</summary>
        public static void ApplyVignetteAndGlow(KitPix p, int yCut, float dimStrength, int glowCx, int glowCy, float glowStrength)
        {
            if (p == null || p.px == null || dimStrength <= 0.001f) return;
            int w = p.w;
            int h = Mathf.Min(p.h, yCut);
            for (int y = 0; y < h; y++)
            {
                float dy = (y - glowCy) / 86f;
                float gdy = (y - glowCy) / 46f;
                float dy2 = dy * dy;
                float gdy2 = gdy * gdy;
                int row = (p.h - 1 - y) * w;
                for (int x = 0; x < w; x++)
                {
                    float dx = (x - glowCx) / 210f;
                    float d2 = dx * dx + dy2;
                    float vig = Mathf.Max(0.20f, 0.34f - 0.14f * Mathf.Min(1.3f, d2));
                    float mul = 1f - dimStrength * (1f - vig);
                    var src = p.px[row + x];
                    float nr = src.r * mul;
                    float ng = src.g * mul;
                    float nb = src.b * mul;
                    if (glowStrength > 0.01f)
                    {
                        float gdx = (x - glowCx) / 145f;
                        float gd2 = gdx * gdx + gdy2;
                        if (gd2 < 1.35f)
                        {
                            float ga = glowStrength * Mathf.Pow(Mathf.Max(0f, 1f - gd2 / 1.35f), 1.85f) * 0.32f;
                            nr += 242f * ga;
                            ng += 170f * ga;
                            nb += 46f * ga;
                        }
                    }
                    p.px[row + x] = new Color32(
                        (byte)(nr > 255f ? 255 : (int)nr),
                        (byte)(ng > 255f ? 255 : (int)ng),
                        (byte)(nb > 255f ? 255 : (int)nb),
                        255);
                }
            }
        }

        /// <summary>
        /// v9 確定モノリシック真鍮＆革サイトゲージ (<c>254×28</c>・タイト <c>14×16</c> ソケット + <c>216×20</c> 透過蜂蜜液体 + 機械式深紅 <c>▽</c> + 段階斜め光沢)。
        /// QA 検証からも直接呼べるステートレス描画器。
        /// </summary>
        public static void DrawHeroProvisionGauge(
            KitPix p, int cx, int cy,
            float curF, int fromSup, int toSup, int cap,
            float costF, int floatGain, float tSec,
            float slosh, float impactFlash, bool surgeActive, bool settle,
            float gleamU, float brassGlint, int tickBounce, bool flashGold,
            float fullHalo, bool showFullStamp, float medallionPulse,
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
            Color32 bSpec = Game2DGaugeArt.MixRgb(Game2DGaugeArt.BrassSpec, WhiteGold, brassGlint);
            Color32 bHi   = Game2DGaugeArt.MixRgb(Game2DGaugeArt.BrassHi,   Game2DGaugeArt.BrassSpec, brassGlint * 0.75f);
            Color32 bMid  = Game2DGaugeArt.MixRgb(Game2DGaugeArt.BrassMid,  Game2DGaugeArt.BrassHi,   brassGlint * 0.55f);

            // A. 下部キャストシャドウ
            for (int dx = 4; dx < TotalW - 4; dx++)
            {
                dst.Blend(gx0 + dx, botY + 2, new Color32(4, 3, 4, 255), 0.44f);
                dst.Blend(gx0 + dx, botY + 3, new Color32(4, 3, 4, 255), 0.22f);
            }

            // B. 連続モノリシック筐体 (254×28・1px 暗縁・ガラス窓内は抜く)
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
                    {
                        col = (px >= tx0 - 1 && px <= tx0 + Tw) ? Game2DGaugeArt.Edge : BrassDeep;
                    }
                    else if (dy == 25)
                    {
                        if (dx >= 7 && dx <= 19) col = Game2DGaugeArt.LeathDk;
                        else if (dx >= TotalW - 12 && dx <= TotalW - 7) col = Game2DGaugeArt.LeathDk;
                        else col = (dx < 8 || (dx >= 20 && dx <= 26) || dx >= TotalW - 15) ? bMid : Game2DGaugeArt.BrassDk;
                    }
                    else if (dy == 26) col = dx > 6 ? BrassDeep : Game2DGaugeArt.BrassDk;
                    else if (dy == 27) col = Game2DGaugeArt.BrassShadow;
                    else
                    {
                        if (dx < 6)
                        {
                            if (dx == 0) col = dy < 10 ? bHi : (dy < 18 ? bMid : Game2DGaugeArt.BrassDk);
                            else if (dx == 1) col = (dy == 4 || dy == 5) ? bSpec : (dy < 11 ? bHi : (dy < 18 ? bMid : BrassDeep));
                            else if (dx == 2 || dx == 3) col = dy < 11 ? Game2DGaugeArt.LeathHi : (dy < 18 ? Game2DGaugeArt.LeathMid : Game2DGaugeArt.LeathDk);
                            else if (dx == 4) col = dy < 16 ? Game2DGaugeArt.BrassDk : BrassDeep;
                            else col = Game2DGaugeArt.Edge;
                        }
                        else if (dx < 6 + SockW)
                        {
                            if (dy == 4) col = (dx >= 8 && dx <= 17) ? bMid : Game2DGaugeArt.BrassDk;
                            else if (dy == 5 || dy == 22) col = Game2DGaugeArt.Edge;
                            else if (dy == 23) col = (dx >= 8 && dx <= 17) ? Game2DGaugeArt.BrassDk : BrassDeep;
                            else if (dy == 6 || dx == 6) col = new Color32(14, 10, 9, 255);
                            else if (dy == 21 || dx == 6 + SockW - 1) col = new Color32(34, 26, 20, 255);
                            else col = new Color32(20, 15, 13, 255);
                        }
                        else if (dx < 6 + SockW + 4)
                        {
                            int lx = dx - (6 + SockW);
                            if (lx == 0) col = BrassDeep;
                            else if (lx == 1) col = (dy == 5 || dy == 6) ? bSpec : (dy < 12 ? bHi : (dy < 19 ? bMid : Game2DGaugeArt.BrassDk));
                            else if (lx == 2) col = dy < 14 ? bMid : Game2DGaugeArt.BrassDk;
                            else col = Game2DGaugeArt.Edge;
                        }
                        else
                        {
                            int rx = dx - (TotalW - 14);
                            if (rx == 0) col = Game2DGaugeArt.Edge;
                            else if (rx == 1) col = (dy == 5 || dy == 6) ? bSpec : (dy < 11 ? bHi : (dy < 18 ? bMid : Game2DGaugeArt.BrassDk));
                            else if (rx == 2) col = dy < 15 ? bMid : Game2DGaugeArt.BrassDk;
                            else if (rx == 3 || rx == 9) col = BrassDeep;
                            else if (rx >= 4 && rx <= 8)
                            {
                                bool stitch = rx == 4 && (dy % 4 == 2);
                                col = stitch ? Game2DGaugeArt.LeathStitch : (dy < 10 ? Game2DGaugeArt.LeathHi : (dy < 18 ? Game2DGaugeArt.LeathMid : Game2DGaugeArt.LeathDk));
                            }
                            else if (rx == 10) col = (dy == 5 || dy == 6) ? bSpec : (dy < 12 ? bHi : (dy < 18 ? bMid : Game2DGaugeArt.BrassDk));
                            else if (rx == 11) col = dy < 14 ? bMid : Game2DGaugeArt.BrassDk;
                            else col = dy < 16 ? Game2DGaugeArt.BrassDk : Game2DGaugeArt.BrassShadow;
                        }
                    }
                    rim.Set(dx + 1, dy + 1, col);
                }
            }
            // 4 本のピンポイント真鍮リベット
            int[] rivXs = { 3, 3, TotalW - 4, TotalW - 4 };
            int[] rivYs = { 7, 20, 7, 20 };
            for (int i = 0; i < 4; i++)
            {
                rim.Set(rivXs[i] + 1, rivYs[i] + 1, bSpec);
                rim.Set(rivXs[i] + 1, rivYs[i] + 2, Game2DGaugeArt.BrassShadow);
            }
            // ガラス領域には外縁を吐かないカスタム縁ブリット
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
                    if (adj) dst.Put(wx, wy, Game2DGaugeArt.Edge);
                }
            for (int ry = 0; ry < 30; ry++)
                for (int rx = 0; rx < TotalW + 2; rx++)
                    if (rim.occ[ry * rim.w + rx])
                        dst.Put(gx0 - 1 + rx, topY - 1 + ry, rim.px[ry * rim.w + rx]);

            // C. タイト 14×16 ソケット内のユーザー 10×14 キャニスター
            Game2DGaugeArt.DrawProvisionCanister(dst, sockX0 + 2, topY + 7, Mathf.RoundToInt(curF) <= 0);
            if (medallionPulse > 0.15f)
            {
                for (int dx = sockX0 + 1; dx < sockX0 + SockW - 1; dx++)
                {
                    dst.Blend(dx, topY + 6, Game2DGaugeArt.Gold2, medallionPulse * 0.45f);
                    dst.Blend(dx, topY + 21, Game2DGaugeArt.Gold2, medallionPulse * 0.35f);
                }
            }

            // D. 216×20 透過蜂蜜液体ガラス管 (DrawTranslucentLiquid2x2 系統 + 段階斜め光沢)
            float denom = Mathf.Max(1, cap);
            float curR = Mathf.Clamp01(curF / denom);
            float tgtR = settle ? curR : Mathf.Clamp01(toSup / denom);
            DrawLiquidCylinder20px(dst, tx0, ty0, Tw, Th, curR, tgtR, tSec, slosh, impactFlash, surgeActive, gleamU);

            // E. 上下外枠真鍮レールのみのガイド溝＆1/cap 刻印目盛り (液体を分断しない)
            for (int gx = tx0 + 2; gx < tx0 + Tw - 2; gx += 2)
                dst.Blend(gx, topY + 1, BrassDeep, 0.35f);
            for (int k = 1; k < cap; k++)
            {
                int gx = tx0 + Mathf.RoundToInt(Tw * k / denom);
                bool mid = k * 2 == cap;
                dst.Put(gx, ty0 - 2, mid ? bSpec : bHi);
                if (mid) dst.Put(gx, ty0 - 3, bSpec);
                dst.Put(gx, ty0 + Th + 1, mid ? bSpec : bHi);
                if (mid) dst.Put(gx, ty0 + Th + 2, bMid);
            }

            // F. ゲージ上空の無枠 3× 浮遊数値 + K2 コイン消費額 + 2× `+N`
            int curI = Mathf.RoundToInt(curF);
            string numS = curI.ToString();
            string slashS = "/" + cap;
            int numY = ty0 - 45 - tickBounce;
            Color32 numCol = flashGold ? Game2DGaugeArt.Gold2 : Game2DGaugeArt.Bone;

            int nx = tx0 + 2;
            nx += DrawOutlinedLarge(p, numS, nx, numY, 3, 2, numCol);
            DrawOutlined1x(dst, slashS, nx + 4, ty0 - 27, Game2DGaugeArt.DimC);

            int rxEnd = tx0 + Tw;
            string costS = Mathf.RoundToInt(costF) + "G";
            int cw = Game2DJpFont.Width(costS);
            DrawOutlined1x(dst, costS, rxEnd - cw, ty0 - 28, flashGold ? Game2DGaugeArt.Gold2 : Game2DGaugeArt.Gold);
            var coinSpr = Game2DKit.UiIcon("coin");
            if (coinSpr != null) dst.Sprite(coinSpr, rxEnd - cw - 15, ty0 - 28);

            if (floatGain > 0)
            {
                string gs = "+" + floatGain;
                int gwT = Game2DJpFont.WidthLarge(gs, 2, 1);
                int gainX = rxEnd - cw - 15 - 12 - gwT;
                DrawOutlinedLarge(p, gs, gainX, ty0 - 36 - Mathf.Min(2, tickBounce), 2, 1, GreenHi);
            }

            // G. 機械式深紅 ▽ 目標キャリッジ (上真鍮ガイドレール上にクランプ)
            float mr = Mathf.Clamp01(markerRatio);
            int mPx = tx0 + Mathf.Clamp(Mathf.RoundToInt(Tw * mr), 3, Tw - 2);
            DrawMechanicalTargetCarriage(dst, mPx, topY, markerKick, markerGlint, markerLocked);

            // H. 10/10 満タン真鍮スタンプ & 4 芒星きらめき
            if (showFullStamp)
            {
                int bx = cx - 28, by = botY + 6, bw = 56, bh = 15;
                p.Rect(bx - 1, by - 1, bw + 2, bh + 2, Game2DGaugeArt.Edge);
                p.Rect(bx, by, bw, bh, new Color32(48, 36, 16, 255));
                p.Rect(bx, by, bw, 1, Game2DGaugeArt.Gold2);
                p.Rect(bx, by + bh - 1, bw, 1, Game2DGaugeArt.Gold2);
                p.Rect(bx, by, 1, bh, Game2DGaugeArt.Gold2);
                p.Rect(bx + bw - 1, by, 1, bh, Game2DGaugeArt.Gold2);
                dst.TextC("満タン", cx, by + 2, WhiteGold);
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
                    DrawPixelStar(dst, cx + sdx[i], cy + sdy[i], sr, WhiteGold, Game2DGaugeArt.Gold2);
                }
            }
        }

        // ── 216×20 透過蜂蜜液体 + 段階ハードエッジ斜めガラス光沢 (v6 厳密再現) ──

        private static Color32[] _cylBuf;

        private static bool Eq32(Color32 a, Color32 b) => a.r == b.r && a.g == b.g && a.b == b.b;

        private static Color32 StepBrightenPixel(Color32 col, int tier)
        {
            var h = Game2DLiquidHpBar.HoneyOchre;
            if (tier >= 2)
            {
                if (Eq32(col, h.GlassBg) || Eq32(col, GlassRimDk)) return new Color32(96, 84, 68, 255);
                if (Eq32(col, h.RimDeep) || Eq32(col, h.ClearDk)) return h.SpecSoft;
                if (Eq32(col, h.BodyMid)) return h.Caustic;
                return WhiteGold;
            }
            if (Eq32(col, h.GlassBg) || Eq32(col, GlassRimDk)) return new Color32(54, 46, 36, 255);
            if (Eq32(col, h.RimDeep)) return h.ClearDk;
            if (Eq32(col, h.ClearDk)) return h.BodyMid;
            if (Eq32(col, h.BodyMid)) return h.GlowIn;
            if (Eq32(col, h.GlowIn)) return h.Caustic;
            return h.SpecHi;
        }

        private static uint HashU32(uint v)
        {
            v ^= v >> 16; v *= 0x7FEB352Du;
            v ^= v >> 15; v *= 0x846CA68Bu;
            v ^= v >> 16;
            return v;
        }

        private static void DrawLiquidCylinder20px(
            Game2DGaugeArt.PixTarget dst, int x0, int y0, int w, int h,
            float curR, float tgtR, float tSec,
            float slosh, float impactFlash, bool surgeActive, float gleamU)
        {
            if (_cylBuf == null || _cylBuf.Length < w * h) _cylBuf = new Color32[w * h];
            var palH = Game2DLiquidHpBar.HoneyOchre;
            var palG = Game2DLiquidHpBar.HoneyGhost;

            // 1) 空吹きガラス背景 + 上下 1px 破線反射
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    Color32 c = (y == 0 || y == h - 1) ? GlassRimDk : palH.GlassBg;
                    dst.Blend(x0 + x, y0 + y, c, (y == 0 || y == h - 1) ? 0.94f : 0.82f);
                    if (y == 2 && x >= 4 && x < w - 4)
                    {
                        int m = x % 24;
                        if (m != 0 && m != 1 && m != 2 && m != 13 && m != 14) { c = palH.GlassHi; dst.Put(x0 + x, y0 + y, c); }
                    }
                    else if (y == h - 3 && x >= 5 && x < w - 5)
                    {
                        int m = x % 28;
                        if (m != 0 && m != 1 && m != 2 && m != 3 && m != 15 && m != 16) { c = palH.GlassLo; dst.Put(x0 + x, y0 + y, c); }
                    }
                    _cylBuf[row + x] = c;
                }
            }

            // 2) HoneyGhost 到達予告帯 [curR .. tgtR]
            float fillF = curR * w;
            int tgtX = Mathf.Clamp(Mathf.RoundToInt(tgtR * w), 1, w - 1);
            if (tgtR > curR + 0.002f)
            {
                float gAlpha = surgeActive ? (0.44f + 0.10f * Mathf.Sin(tSec * 8.5f)) : 0.42f;
                int sxG = Mathf.Max(0, Mathf.RoundToInt(fillF) - 2);
                for (int y = 1; y < h - 1; y++)
                {
                    int row = y * w;
                    for (int x = sxG; x <= tgtX; x++)
                    {
                        Color32 c;
                        float a;
                        if (x == tgtX)
                        {
                            c = (y == 2 || y == h - 3) ? WhiteGold : palG.Caustic;
                            a = Mathf.Min(0.95f, gAlpha + 0.44f);
                        }
                        else
                        {
                            if (y == 2 && (x % 20) != 0 && (x % 20) != 1 && (x % 20) != 11) c = palG.SpecSoft;
                            else if (y <= 5 || y >= h - 2) c = palG.ClearDk;
                            else if (y == h - 4 || y == h - 3) c = palG.GlowIn;
                            else c = palG.BodyMid;
                            a = gAlpha * 0.85f;
                        }
                        dst.Blend(x0 + x, y0 + y, c, a);
                        _cylBuf[row + x] = c;
                    }
                }
            }

            // 3) 20px 透過蜂蜜液体本体 (DrawTranslucentLiquid2x2 光学層構造)
            if (curR > 0.002f)
            {
                float cy = (h - 1) * 0.5f, ry = h * 0.5f;
                bool isFull = curR >= 0.994f;
                float rxTip = isFull ? 0f : Mathf.Min(fillF * 0.45f, Mathf.Max(3f, 4.5f + Mathf.Abs(slosh) * 2.2f));
                float idleSw = Mathf.Sin(tSec * 2.4f) * 0.30f;

                for (int y = 0; y < h; y++)
                {
                    float yn = (y - cy) / ry;
                    int exI;
                    if (isFull) exI = w;
                    else
                    {
                        float ynG = Mathf.Clamp(yn - 0.14f, -0.98f, 0.98f);
                        float dome = Mathf.Sqrt(Mathf.Max(0f, 1f - ynG * ynG));
                        float waveY = Mathf.Sin(tSec * 3.8f - y * 0.36f) * (0.28f + 0.95f * Mathf.Abs(slosh));
                        float tiltY = (yn * 0.55f) - yn * slosh * 3.0f;
                        exI = Mathf.Clamp(Mathf.RoundToInt((fillF - rxTip * 0.58f) + rxTip * dome + idleSw + waveY + tiltY), 0, w);
                    }
                    if (exI <= 0) continue;
                    int sxI = ((y == 0 || y == h - 1) && fillF >= 6f) ? 2 : (((y == 1 || y == h - 2) && fillF >= 5f) ? 1 : 0);
                    int row = y * w;
                    int reach = impactFlash > 0.12f && !isFull ? (int)(26f * impactFlash) : 0;

                    for (int x = sxI; x < exI; x++)
                    {
                        int distL = x - sxI;
                        int distR = (exI - 1) - x;
                        float cWave = Mathf.Sin(x * 0.062f - tSec * 1.9f) * 0.62f + Mathf.Sin(x * 0.135f + tSec * 1.2f + 0.8f) * 0.38f;
                        float gWave = Mathf.Sin(x * 0.055f - tSec * 2.1f) * 0.70f + Mathf.Sin(x * 0.14f - tSec * 1.3f) * 0.30f;

                        Color32 col;
                        if (y == 0) col = (distL <= 3 || distR <= 2) ? palH.RimDeep : palH.ClearDk;
                        else if (y == h - 1 || distL == 0) col = palH.RimDeep;
                        else if (distL == 1) col = (y <= 2 || y >= h - 3) ? palH.RimDeep : palH.ClearDk;
                        else if (!isFull && distR == 0)
                        {
                            if ((surgeActive || impactFlash > 0.18f) && y >= 2 && y <= h - 3)
                                col = (y >= 3 && y <= h - 5) ? palH.SpecHi : palH.Caustic;
                            else
                                col = (y <= 2 || y >= h - 3) ? palH.ClearDk : (y < h / 2 ? palH.BodyMid : palH.GlowIn);
                        }
                        else if (!isFull && distR == 1 && (surgeActive || impactFlash > 0.18f) && y >= 3 && y <= h - 4)
                            col = y >= 6 ? palH.Caustic : palH.GlowIn;
                        else if (y == 1) col = palH.ClearDk;
                        else if (y == 2)
                            col = (distL >= 3 && distR >= 2) ? (gWave > 0.34f ? palH.SpecHi : (gWave > -0.32f ? palH.SpecSoft : palH.ClearDk)) : palH.ClearDk;
                        else if (y == 3 || y == 4)
                            col = (distL <= 2 || cWave <= 0.52f) ? palH.ClearDk : palH.BodyMid;
                        else if (y == 5 || y == 6)
                            col = (distL >= 2 && cWave > -0.38f) ? palH.BodyMid : palH.ClearDk;
                        else if (y >= 7 && y <= 9)
                            col = (distL >= 3 && cWave > 0.24f) ? palH.GlowIn : palH.BodyMid;
                        else if (y >= 10 && y <= 12)
                            col = distL <= 2 ? palH.BodyMid : ((y == 12 && cWave > 0.22f && distR >= 2) ? palH.Caustic : palH.GlowIn);
                        else if (y >= 13 && y <= 15)
                            col = distL <= 2 ? palH.BodyMid : (((y == 14 && cWave > -0.28f) || ((y == 13 || y == 15) && cWave > 0.08f)) && distR >= 2 ? palH.Caustic : palH.GlowIn);
                        else if (y == 16)
                            col = distL <= 2 ? palH.ClearDk : ((cWave > 0.18f && distR >= 2) ? palH.GlowIn : palH.BodyMid);
                        else if (y == 17)
                            col = (distL <= 2 || cWave < 0.25f) ? palH.ClearDk : palH.BodyMid;
                        else
                            col = distL <= 3 ? palH.RimDeep : palH.ClearDk;

                        // 着弾サージの暖色段階ハイライト (白濁させない)
                        if (reach > 0 && distR > 0 && distR < reach && y >= 2 && y <= h - 3)
                        {
                            if (distR < reach * 0.35f) col = StepBrightenPixel(col, 2);
                            else if (distR < reach * 0.78f) col = StepBrightenPixel(col, 1);
                        }

                        dst.Put(x0 + x, y0 + y, col);
                        _cylBuf[row + x] = col;
                    }
                }

                // 4) 上昇気泡 (1px クリスプ)
                int nb = surgeActive ? 18 : 9;
                int fillLim = Mathf.Clamp(Mathf.RoundToInt(fillF) - 3, 0, w - 4);
                for (int bi = 0; bi < nb; bi++)
                {
                    uint h1 = HashU32((uint)(bi * 2654435761u + 193u));
                    int bx = (surgeActive && bi < 7 && fillLim > 16)
                        ? Mathf.Max(4, fillLim - 2 - (int)((h1 >> 2) & 31u))
                        : Mathf.RoundToInt((0.03f + (h1 & 1023u) / 1023f * 0.93f) * w);
                    if (bx < 3 || bx >= fillLim) continue;
                    float spd = (surgeActive ? 0.45f : 0.20f) + ((h1 >> 10) & 255u) / 255f * 0.38f;
                    float ph = ((h1 >> 18) & 255u) / 255f;
                    float u = (tSec * spd + ph) % 1f;
                    int by = (h - 4) - (int)(u * (h - 7));
                    int pxB = bx + Mathf.RoundToInt(Mathf.Sin(tSec * 3.8f + bi * 1.9f) * 0.7f);
                    if (pxB >= 3 && pxB < fillLim && by >= 3 && by <= h - 4)
                    {
                        Color32 bcol = by <= 7 ? palH.Bubble : palH.SpecSoft;
                        dst.Put(x0 + pxB, y0 + by, bcol);
                        _cylBuf[by * w + pxB] = bcol;
                    }
                }
            }

            // 5) ハードエッジ 2 段階ピクセルアート斜めガラス光沢掃引 (3px 主帯 + 1px 隙 + 1px 副線)
            if (gleamU >= 0f && gleamU <= 1.25f)
            {
                float bandC = -18f + gleamU * (w + 44f);
                int[] ddxArr = { -1, 0, 1, 2, 4 };
                int[] tierArr = { 1, 2, 2, 1, 1 };
                for (int y = 1; y < h - 1; y++)
                {
                    int cxG = Mathf.RoundToInt(bandC - y * 0.75f);
                    int row = y * w;
                    for (int k = 0; k < 5; k++)
                    {
                        int gx = cxG + ddxArr[k];
                        if (gx >= 1 && gx < w - 1)
                            dst.Put(x0 + gx, y0 + y, StepBrightenPixel(_cylBuf[row + gx], tierArr[k]));
                    }
                }
            }
        }

        // ── 機械式スライド真鍮＆深紅 ▽ 目標キャリッジ (v7 厳密一致) ──

        private static void DrawMechanicalTargetCarriage(Game2DGaugeArt.PixTarget dst, int px, int topRailY, int latchKick, float latchGlint, bool lockedBright)
        {
            int y0 = topRailY + latchKick;
            Color32 bSpec = Game2DGaugeArt.MixRgb(Game2DGaugeArt.BrassSpec, WhiteGold, latchGlint);
            Color32 bHi   = Game2DGaugeArt.MixRgb(Game2DGaugeArt.BrassHi,   Game2DGaugeArt.BrassSpec, latchGlint * 0.8f);
            Color32 bMid  = Game2DGaugeArt.MixRgb(Game2DGaugeArt.BrassMid,  Game2DGaugeArt.BrassHi,   latchGlint * 0.6f);
            float cMixHi  = Mathf.Max(latchGlint * 0.7f, lockedBright ? 0.25f : 0f);
            float cMixMid = Mathf.Max(latchGlint * 0.6f, lockedBright ? 0.20f : 0f);
            Color32 cHi   = Game2DGaugeArt.MixRgb(CrimHi,  CrimSpec, cMixHi);
            Color32 cMid  = Game2DGaugeArt.MixRgb(CrimMid, CrimHi,   cMixMid);

            // ローカル座標系: dx ∈ [-5..+5] -> +6, dy ∈ [-9..+3] -> +10 (13×15 buffer)
            const int Ox = 6, Oy = 10;
            var rim = Game2DGaugeArt.AcquireRim(15, 16);

            // 1) 上端ローレット真鍮つまみ (dy = -9..-7)
            for (int dx = -2; dx <= 2; dx++)
            {
                rim.Set(Ox + dx, Oy - 9, dx == -1 ? bSpec : (dx <= 0 ? bHi : bMid));
                rim.Set(Ox + dx, Oy - 8, ((dx & 1) == 0) ? bHi : Game2DGaugeArt.BrassDk);
            }
            for (int dx = -1; dx <= 1; dx++)
                rim.Set(Ox + dx, Oy - 7, dx <= 0 ? bMid : Game2DGaugeArt.BrassDk);

            // 2) リベット付き真鍮サドルクランプ (dy = -6..+1)
            for (int dy = -6; dy <= 1; dy++)
            {
                int hw = dy == -6 ? 4 : (dy <= 0 ? 5 : 4);
                for (int dx = -hw; dx <= hw; dx++)
                {
                    Color32 c;
                    if (dy == -6) c = dx == -3 ? bSpec : (dx <= 1 ? bHi : bMid);
                    else if (dy == -5) c = dx <= -2 ? bHi : (dx <= 2 ? bMid : Game2DGaugeArt.BrassDk);
                    else if (dy >= -4 && dy <= -1)
                    {
                        if (Mathf.Abs(dx) == 5) c = dx < 0 ? bHi : Game2DGaugeArt.BrassShadow;
                        else if (Mathf.Abs(dx) == 4) c = dx < 0 ? bMid : Game2DGaugeArt.BrassDk;
                        else c = BrassDeep;
                    }
                    else if (dy == 0) c = dx < 0 ? bMid : Game2DGaugeArt.BrassDk;
                    else c = dx < 0 ? Game2DGaugeArt.BrassDk : Game2DGaugeArt.BrassShadow;
                    rim.Set(Ox + dx, Oy + dy, c);
                }
            }
            rim.Set(Ox - 4, Oy - 3, bSpec);
            rim.Set(Ox + 4, Oy - 3, bHi);

            // 3) 深紅エナメル下向き三角指針 ▽ (dy = -4..+3)
            int[] triHw = { 3, 3, 2, 2, 1, 1, 0, 0 };
            for (int i = 0; i < triHw.Length; i++)
            {
                int dy = -4 + i;
                int hwT = triHw[i];
                for (int dx = -hwT; dx <= hwT; dx++)
                {
                    Color32 c;
                    if (dy == -4) c = dx <= -1 ? CrimSpec : (dx <= 1 ? cHi : cMid);
                    else if (dx == -hwT && dy <= 0) c = cHi;
                    else if (dx == hwT && dy <= 1) c = CrimDk;
                    else if (dy >= 2) c = (dy == 2 && latchGlint > 0.25f) ? CrimSpec : (dy == 2 ? cHi : (latchGlint > 0.4f ? WhiteGold : cHi));
                    else c = (dx <= 0 && dy <= -1) ? cHi : cMid;
                    rim.Set(Ox + dx, Oy + dy, c);
                }
            }
            rim.BlitWithRim(dst, px - Ox, y0 - Oy, 15, 16, Game2DGaugeArt.Edge);

            if (latchGlint > 0.35f)
                DrawPixelStar(dst, px, y0 - 8, latchGlint > 0.65f ? 3 : 2, WhiteGold, Game2DGaugeArt.Gold2);
        }

        // ── 飛翔黄金オーブ・着弾スパーク・ピクセル星・袋文字ヘルパ ──

        private static void DrawElixirOrb(Game2DGaugeArt.PixTarget dst, float x, float y,
            int trCount, int t0x, int t0y, int t1x, int t1y, int t2x, int t2y)
        {
            var palH = Game2DLiquidHpBar.HoneyOchre;
            for (int i = 0; i < trCount; i++)
            {
                int tx = i == 0 ? t0x : (i == 1 ? t1x : t2x);
                int ty = i == 0 ? t0y : (i == 1 ? t1y : t2y);
                float alpha = 0.24f + 0.52f * (i / (float)Mathf.Max(1, trCount));
                int r = i < trCount / 2 ? 1 : 2;
                Color32 tc = r == 2 ? palH.Caustic : palH.GlowIn;
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                        if (dx * dx + dy * dy <= r * r)
                            dst.Blend(tx + dx, ty + dy, tc, alpha * 0.65f);
            }
            int ix = Mathf.RoundToInt(x), iy = Mathf.RoundToInt(y);
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    int d2 = dx * dx + dy * dy;
                    if (d2 <= 2) dst.Put(ix + dx, iy + dy, WhiteGold);
                    else if (d2 <= 5) dst.Put(ix + dx, iy + dy, palH.Caustic);
                }
        }

        private static void DrawImpactSparks(Game2DGaugeArt.PixTarget dst, int ix, int iy, float ageU)
        {
            if (ageU < 0f || ageU >= 1f) return;
            var palH = Game2DLiquidHpBar.HoneyOchre;
            if (ageU < 0.35f)
                DrawPixelStar(dst, ix, iy, ageU < 0.18f ? 4 : 2, WhiteGold, Game2DGaugeArt.Gold2);
            for (int k = 0; k < 8; k++)
            {
                float ang = (k * 45f + 18f) * Mathf.Deg2Rad;
                float dist = 3f + ageU * (15f + (k & 1) * 5f);
                int sx = Mathf.RoundToInt(ix + Mathf.Cos(ang) * dist);
                int sy = Mathf.RoundToInt(iy + Mathf.Sin(ang) * dist * 0.72f - 16f * ageU * (1f - ageU));
                Color32 col = (ageU < 0.45f && (k & 1) == 0) ? WhiteGold : (ageU < 0.75f ? Game2DGaugeArt.Gold2 : palH.GlowIn);
                dst.Put(sx, sy, col);
            }
        }

        public static void DrawPixelStar(Game2DGaugeArt.PixTarget dst, int cx, int cy, int r, Color32 colCore, Color32 colArm)
        {
            if (r <= 0) return;
            dst.Put(cx, cy, colCore);
            for (int d = 1; d <= r; d++)
            {
                Color32 c = d == 1 ? colCore : colArm;
                dst.Put(cx - d, cy, c); dst.Put(cx + d, cy, c);
                dst.Put(cx, cy - d, c); dst.Put(cx, cy + d, c);
            }
            if (r >= 3)
            {
                dst.Put(cx - 1, cy - 1, colArm); dst.Put(cx + 1, cy - 1, colArm);
                dst.Put(cx - 1, cy + 1, colArm); dst.Put(cx + 1, cy + 1, colArm);
            }
        }

        public static void DrawOutlined1x(Game2DGaugeArt.PixTarget dst, string text, int x, int y, Color32 col)
        {
            var e = Game2DGaugeArt.Edge;
            dst.Text(text, x - 1, y, e);
            dst.Text(text, x + 1, y, e);
            dst.Text(text, x, y - 1, e);
            dst.Text(text, x, y + 1, e);
            dst.Text(text, x + 1, y + 1, e);
            dst.Text(text, x, y, col);
        }

        private static int DrawOutlinedLarge(KitPix p, string text, int x, int y, int scale, int tracking, Color32 col)
        {
            var e = Game2DGaugeArt.Edge;
            Game2DJpFont.DrawLarge(p, text, x - 1, y, scale, tracking, e);
            Game2DJpFont.DrawLarge(p, text, x + 1, y, scale, tracking, e);
            Game2DJpFont.DrawLarge(p, text, x, y - 1, scale, tracking, e);
            Game2DJpFont.DrawLarge(p, text, x, y + 1, scale, tracking, e);
            Game2DJpFont.DrawLarge(p, text, x + 1, y + 1, scale, tracking, e);
            Game2DJpFont.DrawLarge(p, text, x, y + 2, scale, tracking, e);
            return Game2DJpFont.DrawLarge(p, text, x, y, scale, tracking, col);
        }

        // =========================================================================
        //  7. PURE STEPPER MATH HELPER (EditMode テスト対象)
        // =========================================================================

        /// <summary>現在物資・上限・単価・所持金・残在庫から購入可能な最大包数と有効数量を算出する。</summary>
        public static int ComputeMaxProvisionBuy(int provision, int provisionCap, int unitPrice, int coins, int packsLeft)
        {
            if (packsLeft <= 0) return 0;
            int space = Mathf.Max(0, provisionCap - provision);
            if (space <= 0) return 0;
            int byCoins = unitPrice > 0 ? Mathf.Max(0, coins / unitPrice) : space;
            return Mathf.Min(packsLeft, Mathf.Min(space, byCoins));
        }
    }
}
