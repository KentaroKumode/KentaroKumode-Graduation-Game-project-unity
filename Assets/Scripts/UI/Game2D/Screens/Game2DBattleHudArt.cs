using System;
using UI.Game2D.Battle;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 戦闘 HUD v2 (Round 7/9 承認版) 専用の 1×1 dot 純ピクセルアート描画ヘルパ。
    /// <list type="bullet">
    /// <item>右コンソール 案 S1-B (独立プレート 3 枚: 振り直す [E] / オート配置 [Q] / 7 色内部電球発光 FIGHT! ランプ・1px 境界 Bayer・外周ぼかしゼロ)</item>
    /// <item>右上 山札カウンター真鍮リベット枠 (K3) ＋ 直下 激化ゲージ G1 (86×18・倍率 ×1.0..×2.3 ＋ 次段進捗セグメント)</item>
    /// <item>敵 HP 筐体 案 1 (自機 HP 対称の上下一体真鍮フード ＋ 縦蝶番 -N フラップ・ヴェスカ盾時は青鋼上書き)</item>
    /// <item>エネミー右バフ列用 鋼胸当てアイコン (+30 防御上昇・水色シールドと完全差別化)</item>
    /// </list>
    /// 全描画は <see cref="Game2DGaugeArt.PixTarget"/> 経由のゼロアロケーション 1×1 整数ドット。
    /// </summary>
    public static class Game2DBattleHudArt
    {
        public enum FightLampMode
        {
            Off = 0,
            Partial = 1,
            Flicker = 2,
            On = 3,
        }

        private static readonly Color32 Edge = Game2DGaugeArt.Edge;
        private static readonly Color32 Bone = Game2DGaugeArt.Bone;
        private static readonly Color32 Gold2 = Game2DGaugeArt.Gold2;
        private static readonly Color32 DimC = Game2DGaugeArt.DimC;
        private static readonly Color32 RedHi = Game2DGaugeArt.RedHi;
        private static readonly Color32 CyanPale = Game2DGaugeArt.CyanPale;
        private static readonly Color32 CyanIce = Game2DGaugeArt.CyanIce;
        private static readonly Color32 CyanFrame = Game2DGaugeArt.CyanFrame;
        private static readonly Color32 CyanDeep = Game2DGaugeArt.CyanDeep;
        private static readonly Color32 ShieldTxt = Game2DGaugeArt.ShieldTxt;
        private static readonly Color32 ChgCol = new Color32(106, 218, 255, 255);

        private static readonly Color32 BrassSpec = Game2DGaugeArt.BrassSpec;
        private static readonly Color32 BrassHi = Game2DGaugeArt.BrassHi;
        private static readonly Color32 BrassMid = Game2DGaugeArt.BrassMid;
        private static readonly Color32 BrassDk = Game2DGaugeArt.BrassDk;
        private static readonly Color32 BrassShd = Game2DGaugeArt.BrassShadow;
        private static readonly Color32 BrassRiv = Game2DGaugeArt.BrassRivet;

        private static readonly Color32 IrHi = new Color32(92, 96, 102, 255);
        private static readonly Color32 IrMid = new Color32(62, 66, 72, 255);
        private static readonly Color32 IrDk = new Color32(40, 43, 50, 255);
        private static readonly Color32 IrShd = new Color32(24, 26, 32, 255);
        private static readonly Color32 IrCav = new Color32(15, 16, 20, 255);

        private static readonly Color32 BlHi = new Color32(86, 120, 150, 255);
        private static readonly Color32 BlMid = new Color32(50, 74, 98, 255);
        private static readonly Color32 BlDk = new Color32(32, 48, 66, 255);
        private static readonly Color32 BlShd = new Color32(18, 28, 40, 255);

        // ── 厳密 7 色 内部電球発光クリムゾンパレット (Round 7 承認値 1:1) ──
        private static readonly Color32[] BulbOn =
        {
            new Color32( 74,  10,  18, 255), // C0: 四隅暗ルビー凹み影
            new Color32(142,  16,  24, 255), // C1: 暗真紅外周
            new Color32(204,  30,  30, 255), // C2: 真紅中域
            new Color32(246,  78,  44, 255), // C3: 緋橙＋導光ガラス縁
            new Color32(255, 148,  88, 255), // C4: 内部電球ハロー
            new Color32(255, 214, 158, 255), // C5: 白熱桃クリーム (電球コア＋外端文字)
            new Color32(255, 252, 238, 255), // C6: 白熱コア (中央文字 I-G-H)
        };

        private static readonly Color32[] BulbFlicker =
        {
            new Color32( 52,   8,  14, 255),
            new Color32(104,  14,  20, 255),
            new Color32(162,  24,  26, 255),
            new Color32(216,  58,  38, 255),
            new Color32(244, 118,  72, 255),
            new Color32(255, 184, 134, 255),
            new Color32(255, 234, 204, 255),
        };

        private static readonly Color32[] BulbPartial =
        {
            new Color32( 22,   8,  11, 255),
            new Color32( 44,  12,  16, 255),
            new Color32( 76,  18,  22, 255),
            new Color32(118,  28,  28, 255),
            new Color32(152,  46,  38, 255),
            new Color32(212,  92,  66, 255),
        };

        private static readonly Color32[] BulbOff =
        {
            new Color32( 12,   6,   9, 255),
            new Color32( 22,  10,  14, 255),
            new Color32( 34,  15,  19, 255),
            new Color32( 52,  24,  30, 255),
        };

        // map-prototype.html L1066 LMP_IGNITE = [0, 0.8, 0.15, 1, 0.6, 1] at 64ms/step
        private static readonly FightLampMode[] IgniteSequence =
        {
            FightLampMode.Off,
            FightLampMode.Flicker,
            FightLampMode.Partial,
            FightLampMode.On,
            FightLampMode.Flicker,
            FightLampMode.On,
        };
        private const float IgniteStepSec = 0.064f;

        /// <summary>全点灯切替後の経過秒から LMP_IGNITE (64ms 刻み) の離散点灯段階を返す。</summary>
        public static FightLampMode FightIgniteMode(float elapsedSinceFullLit)
        {
            if (elapsedSinceFullLit < 0f) return FightLampMode.Off;
            int idx = Mathf.FloorToInt(elapsedSinceFullLit / IgniteStepSec);
            if (idx < 0) return FightLampMode.Off;
            if (idx >= IgniteSequence.Length) return FightLampMode.On;
            return IgniteSequence[idx];
        }

        // 42×10 工業用透過ステンシル「FIGHT!」(全文字間 2px カーニング確保)
        private static readonly string[] FightStencil =
        {
            "######..####...######...##..##..######..##",
            "######..####..########..##..##..######..##",
            "##.......##...##........##..##....##....##",
            "#####....##...##..####..######....##....##",
            "#####....##...##..####..######....##....##",
            "##.......##...##....##..##..##....##....##",
            "##.......##...##....##..##..##....##......",
            "##.......##...##....##..##..##....##......",
            "##......####..########..##..##....##....##",
            "##......####...######...##..##....##....##",
        };
        private const int FightW = 42, FightH = 10;

        private static readonly string[] GlyphE =
        {
            "#####",
            "#....",
            "####.",
            "#....",
            "#####",
        };
        private static readonly string[] GlyphQ =
        {
            ".###.",
            "#...#",
            "#...#",
            "#..#.",
            ".##.#",
        };

        private static readonly string[] EscIcon9 =
        {
            ".......##",
            ".......##",
            ".....#.##",
            ".....#.##",
            "...#.#.##",
            "...#.#.##",
            ".#.#.#.##",
            ".#.#.#.##",
            "#########",
        };

        private static readonly string[] EnemySkull7x6 =
        {
            ".#####.",
            "#######",
            "##.#.##",
            "#######",
            ".#####.",
            "..#.#..",
        };

        // 鋼胸当て + 金紋章 (12×10): 敵防御上昇 (+30) 専用・水色シールドと完全差別化
        private static readonly string[] DefUpChestplate12 =
        {
            ".###....###.",
            "#SSS####SSS#",
            "#SSSMMMMSSS#",
            "#SMMGGGGMMS#",
            ".#MMGWWGMM#.",
            ".#MMGGGGMM#.",
            ".#DDMMMMDD#.",
            "..#DDWWDD#..",
            "..#DDDDDD#..",
            "...######...",
        };

        // 1px 境界専用 Bayer 2×2
        private static readonly int[] Bayer2 = { 0, 2, 3, 1 };

        // 1px 4 近傍文字フラグ (GC ゼロ静的キャッシュ)
        private static bool[] _fightMask;
        private static bool[] _fightNear;
        private static void EnsureFightMasks()
        {
            if (_fightMask != null) return;
            _fightMask = new bool[FightW * FightH];
            _fightNear = new bool[(FightW + 2) * (FightH + 2)];
            for (int j = 0; j < FightH; j++)
            {
                string row = FightStencil[j];
                for (int i = 0; i < FightW; i++)
                {
                    if (row[i] != '#') continue;
                    _fightMask[j * FightW + i] = true;
                    int ni = i + 1, nj = j + 1, nw = FightW + 2;
                    _fightNear[nj * nw + (ni - 1)] = true;
                    _fightNear[nj * nw + (ni + 1)] = true;
                    _fightNear[(nj - 1) * nw + ni] = true;
                    _fightNear[(nj + 1) * nw + ni] = true;
                }
            }
        }

        // =====================================================================
        //  1. 共通鍛造プレート＆控えめキーバッジ (案 S1-B / G1 共通)
        // =====================================================================

        public static void DrawCleanPlate(
            Game2DGaugeArt.PixTarget dst, int x, int y, int w, int h,
            Color32 hi, Color32 mid, Color32 dk, Color32 shd,
            Color32 bodyHi, Color32 body, Color32 bodyDk, int cut = 2)
        {
            if (w <= 4 || h <= 4) return;
            var rim = Game2DGaugeArt.AcquireRim(w + 2, h + 2);
            for (int dy = 0; dy < h; dy++)
            {
                int inset = (dy == 0 || dy == h - 1) ? cut
                          : ((dy == 1 || dy == h - 2) ? Mathf.Max(0, cut - 1) : 0);
                for (int dx = inset; dx < w - inset; dx++)
                {
                    Color32 col;
                    if (dy == 0) col = hi;
                    else if (dy == h - 1) col = shd;
                    else if (dx == inset) col = dy < h / 2 ? hi : mid;
                    else if (dx == w - inset - 1) col = dy < h / 2 ? dk : shd;
                    else if (dy == 1) col = bodyHi;
                    else if (dy == h - 2) col = bodyDk;
                    else col = body;
                    rim.Set(dx + 1, dy + 1, col);
                }
            }
            rim.BlitWithRim(dst, x - 1, y - 1, w + 2, h + 2, Edge);
        }

        private static void DrawQuietKeyBadge(Game2DGaugeArt.PixTarget dst, int x, int y, string[] glyph, Color32 rim, Color32 bg, Color32 fg)
        {
            dst.Rect(x, y, 9, 9, rim);
            dst.Rect(x + 1, y + 1, 7, 7, bg);
            dst.Put(x, y, bg);
            dst.Put(x + 8, y, bg);
            dst.Put(x, y + 8, bg);
            dst.Put(x + 8, y + 8, bg);
            for (int j = 0; j < glyph.Length; j++)
            {
                string row = glyph[j];
                for (int i = 0; i < row.Length; i++)
                    if (row[i] == '#') dst.Put(x + 2 + i, y + 2 + j, fg);
            }
        }

        // =====================================================================
        //  2. 右コンソール 案 S1-B (振り直す / オート配置 / 充電トグル / FIGHT!)
        // =====================================================================

        public static void DrawRerollPlate(
            Game2DGaugeArt.PixTarget dst, int x, int y, int w, int h,
            bool can, bool hovered, bool bandCue, int rerollsLeft, bool gambleDie, int gambleHpCost)
        {
            if (can)
            {
                Color32 hi = (hovered || bandCue) ? BrassSpec : BrassHi;
                Color32 mid = hovered ? BrassHi : BrassMid;
                DrawCleanPlate(dst, x, y, w, h, hi, mid, BrassDk, BrassShd,
                    new Color32(44, 34, 24, 255), new Color32(28, 22, 18, 255), new Color32(18, 15, 13, 255), cut: 2);
            }
            else
            {
                DrawCleanPlate(dst, x, y, w, h, IrMid, IrDk, IrShd, IrCav,
                    new Color32(24, 24, 28, 255), new Color32(18, 19, 22, 255), new Color32(13, 14, 17, 255), cut: 2);
            }

            DrawQuietKeyBadge(dst, x + 4, y + 4, GlyphE,
                can ? BrassDk : IrDk,
                can ? new Color32(20, 16, 14, 255) : new Color32(14, 15, 18, 255),
                can ? (bandCue ? BrassSpec : Gold2) : DimC);

            dst.Text("振り直す", x + 15, y + 3, can ? Bone : DimC);
            string cnt = rerollsLeft > 0 ? ("×" + rerollsLeft)
                       : gambleDie ? ("-" + gambleHpCost)
                       : "×0";
            Color32 cntCol = !can ? new Color32(84, 80, 78, 255)
                           : rerollsLeft > 0 ? ChgCol
                           : gambleDie ? RedHi : new Color32(84, 80, 78, 255);
            dst.TextR(cnt, x + w - 5, y + 3, cntCol);
        }

        public static void DrawAutoWirePlate(Game2DGaugeArt.PixTarget dst, int x, int y, int w, int h, bool can, bool hovered)
        {
            if (can)
            {
                Color32 hi = hovered ? CyanIce : BlHi;
                Color32 mid = hovered ? BlHi : BlMid;
                DrawCleanPlate(dst, x, y, w, h, hi, mid, BlDk, BlShd,
                    new Color32(24, 38, 54, 255), new Color32(16, 25, 36, 255), new Color32(11, 17, 25, 255), cut: 2);
            }
            else
            {
                DrawCleanPlate(dst, x, y, w, h, IrMid, IrDk, IrShd, IrCav,
                    new Color32(24, 24, 28, 255), new Color32(18, 19, 22, 255), new Color32(13, 14, 17, 255), cut: 2);
            }
            DrawQuietKeyBadge(dst, x + 4, y + 4, GlyphQ,
                can ? BlDk : IrDk,
                can ? new Color32(11, 18, 26, 255) : new Color32(14, 15, 18, 255),
                can ? CyanPale : DimC);
            dst.Text("オート配置", x + 15, y + 3, can ? Bone : DimC);
        }

        public static void DrawChargeTogglePlate(Game2DGaugeArt.PixTarget dst, int x, int y, int w, int h, string label, bool live, bool hovered, bool brightText)
        {
            if (live)
            {
                DrawCleanPlate(dst, x, y, w, h, hovered ? BrassSpec : BrassHi, BrassMid, BrassDk, BrassShd,
                    new Color32(44, 34, 22, 255), new Color32(30, 24, 18, 255), new Color32(20, 16, 14, 255), cut: 1);
            }
            else
            {
                DrawCleanPlate(dst, x, y, w, h, hovered ? BrassHi : IrHi, IrMid, IrDk, IrShd,
                    new Color32(26, 28, 34, 255), new Color32(20, 22, 26, 255), new Color32(14, 15, 18, 255), cut: 1);
            }
            dst.Rect(x + 4, y + 4, 2, h - 8, live ? Gold2 : IrDk);
            dst.Text(label, x + 9, y + 2, live ? Gold2 : (brightText ? Bone : DimC));
        }

        /// <summary>
        /// 案 S1-B 確定版: 厳密 7 色内部電球発光クリムゾン「FIGHT!」ランプボタン (76×36・1px 境界 Bayer・外周ぼかしゼロ)。
        /// </summary>
        public static void DrawFightLampButton(
            Game2DGaugeArt.PixTarget dst, int lx, int ly, int lw, int lh,
            FightLampMode mode, bool pressed, bool hovered)
        {
            bool isLit = mode == FightLampMode.On || mode == FightLampMode.Flicker;
            bool isPart = mode == FightLampMode.Partial;
            var pal = mode == FightLampMode.Flicker ? BulbFlicker : BulbOn;
            Color32 c0 = pal[0], c1 = pal[1], c2 = pal[2], c3 = pal[3];

            // 1) クリーン面取りベゼル (4 辺中央のみ内光反射・外縁 1px #0B090C 厳守)
            var rim = Game2DGaugeArt.AcquireRim(lw + 2, lh + 2);
            float cx = (lw - 1) * 0.5f;
            float cy = (lh - 1) * 0.5f;

            for (int dy = 0; dy < lh; dy++)
            {
                int inset = (dy == 0 || dy == lh - 1) ? 2 : ((dy == 1 || dy == lh - 2) ? 1 : 0);
                for (int dx = inset; dx < lw - inset; dx++)
                {
                    float nx = Mathf.Abs(dx - cx) / Mathf.Max(1f, cx);
                    float ny = Mathf.Abs(dy - cy) / Mathf.Max(1f, cy);
                    bool onTop = dy == 0;
                    bool onBot = dy == lh - 1;
                    bool onLft = dx == inset;
                    bool onRgt = dx == lw - inset - 1;
                    bool isOuter = onTop || onBot || onLft || onRgt;
                    bool isInnerLip = ((dy == 2 || dy == lh - 3) && dx >= 2 && dx <= lw - 3)
                                   || ((dx == 2 || dx == lw - 3) && dy >= 2 && dy <= lh - 3);

                    Color32 col;
                    if (isLit)
                    {
                        float along = (dx <= 2 || dx >= lw - 3) ? ny : nx;
                        if (isInnerLip)
                        {
                            col = along < 0.45f ? c3 : (along < 0.78f ? c2 : c0);
                        }
                        else if (isOuter)
                        {
                            if (onTop || onBot)
                                col = along < 0.35f ? c3 : (along < 0.78f ? BrassMid : BrassShd);
                            else
                                col = along < 0.40f ? c2 : (along < 0.75f ? BrassDk : BrassShd);
                            if (onTop && along < 0.50f)
                                col = hovered ? BrassSpec : BrassHi;
                        }
                        else
                        {
                            col = along < 0.58f ? c1 : new Color32(44, 20, 20, 255);
                        }
                    }
                    else if (isPart)
                    {
                        float along = (dx <= 2 || dx >= lw - 3) ? ny : nx;
                        if (isInnerLip)
                            col = along < 0.55f ? new Color32(84, 22, 24, 255) : new Color32(34, 16, 18, 255);
                        else if (isOuter)
                            col = (onTop && hovered) ? BrassHi
                                : (onTop || (onLft && dy < lh / 2)) ? IrHi
                                : (onBot || onRgt) ? IrShd : IrMid;
                        else
                            col = along < 0.55f ? new Color32(34, 22, 24, 255) : IrDk;
                    }
                    else
                    {
                        if (onTop) col = hovered ? BrassMid : IrHi;
                        else if (onBot) col = IrCav;
                        else if (onLft) col = dy < lh / 2 ? IrHi : IrMid;
                        else if (onRgt) col = IrShd;
                        else if (isInnerLip) col = IrShd;
                        else col = IrDk;
                    }
                    rim.Set(dx + 1, dy + 1, col);
                }
            }
            rim.BlitWithRim(dst, lx - 1, ly - 1, lw + 2, lh + 2, Edge);

            // 2) 1px 暗溝 ＋ 内部電球透過ガラス窓 (68×28)
            int ax = lx + 4, ay = ly + 4, aw = lw - 8, ah = lh - 8;
            dst.Rect(ax - 1, ay - 1, aw + 2, ah + 2, Edge);
            DrawInternalBulbLens(dst, ax, ay, aw, ah, mode, pressed);
        }

        private static void DrawInternalBulbLens(
            Game2DGaugeArt.PixTarget dst, int x, int y, int w, int h, FightLampMode mode, bool pressed)
        {
            EnsureFightMasks();
            float cx = (w - 1) * 0.5f;
            float cy = (h - 1) * 0.5f;
            int lx0 = (w - FightW) / 2;
            int ly0 = (h - FightH) / 2 + (pressed ? 1 : 0);

            for (int dy = 0; dy < h; dy++)
            {
                for (int dx = 0; dx < w; dx++)
                {
                    if ((dx == 0 || dx == w - 1) && (dy == 0 || dy == h - 1))
                    {
                        dst.Put(x + dx, y + dy, Edge);
                        continue;
                    }

                    int li = dx - lx0, lj = dy - ly0;
                    bool inLetter = li >= 0 && li < FightW && lj >= 0 && lj < FightH && _fightMask[lj * FightW + li];
                    bool nearLetter = !inLetter && li >= -1 && li <= FightW && lj >= -1 && lj <= FightH
                                   && _fightNear[(lj + 1) * (FightW + 2) + (li + 1)];

                    float nx = Mathf.Abs(dx - cx) / Mathf.Max(1f, cx);
                    float ny = Mathf.Abs(dy - cy) / Mathf.Max(1f, cy);
                    float rad = Mathf.Sqrt(nx * nx * (0.92f * 0.92f) + ny * ny * (1.18f * 1.18f));
                    int dEdge = Mathf.Min(Mathf.Min(dx, w - 1 - dx), Mathf.Min(dy, h - 1 - dy));
                    float b2 = (Bayer2[((dy & 1) << 1) | (dx & 1)] + 0.5f) * 0.25f;

                    Color32 col;
                    if (mode == FightLampMode.Off)
                    {
                        if (dEdge == 0)
                        {
                            bool edgeMid = ((dx == 0 || dx == w - 1) && dy >= 3 && dy <= h - 4)
                                        || ((dy == 0 || dy == h - 1) && dx >= 4 && dx <= w - 5);
                            col = (edgeMid && (dy == 0 || dx == 0)) ? BulbOff[3] : (edgeMid ? BulbOff[1] : BulbOff[0]);
                        }
                        else if (inLetter) col = BulbOff[0];
                        else if (rad < 0.72f) col = BulbOff[2];
                        else if (rad < 1.05f) col = BulbOff[1];
                        else col = BulbOff[0];
                    }
                    else if (mode == FightLampMode.Partial)
                    {
                        if (dEdge == 0)
                        {
                            float along = (dx == 0 || dx == w - 1) ? ny : nx;
                            col = along < 0.58f ? BulbPartial[2] : (along < 0.82f ? BulbPartial[1] : BulbPartial[0]);
                        }
                        else if (inLetter)
                        {
                            col = rad < 0.52f ? BulbPartial[5] : BulbPartial[4];
                        }
                        else
                        {
                            float t = Mathf.Clamp01(1f - rad / 1.12f);
                            int idx = Mathf.Clamp(Mathf.FloorToInt(t * 3f + (b2 - 0.5f) * 0.45f), 0, 3);
                            col = BulbPartial[idx];
                        }
                    }
                    else
                    {
                        var pal = mode == FightLampMode.Flicker ? BulbFlicker : BulbOn;
                        if (dEdge == 0)
                        {
                            float along = (dx == 0 || dx == w - 1) ? ny : nx;
                            if (pressed && dy == 0)
                                col = along < 0.65f ? pal[1] : pal[0];
                            else if (along < 0.36f) col = pal[4];
                            else if (along < 0.72f) col = pal[3];
                            else if (along < 0.90f) col = pal[2];
                            else col = pal[0];
                        }
                        else if (dEdge == 1)
                        {
                            float along = (dx == 1 || dx == w - 2) ? ny : nx;
                            col = along < 0.32f ? pal[2] : (along < 0.68f ? pal[1] : pal[0]);
                        }
                        else if (inLetter)
                        {
                            col = rad < 0.66f ? pal[6] : pal[5];
                        }
                        else
                        {
                            float boost = (nearLetter && rad < 0.78f) ? 0.14f : 0f;
                            float t = Mathf.Clamp01(1f - (rad - 0.06f) / 1.14f);
                            float lv = Mathf.Pow(t, 1.15f) * 5.05f + boost * 2.4f;
                            int bs = Mathf.FloorToInt(lv);
                            float frac = lv - bs;
                            int idx;
                            if (frac < 0.30f) idx = bs;
                            else if (frac > 0.70f) idx = bs + 1;
                            else idx = bs + (((frac - 0.30f) / 0.40f) > b2 ? 1 : 0);
                            col = pal[Mathf.Clamp(idx, 0, 5)];
                        }
                    }
                    dst.Put(x + dx, y + dy, col);
                }
            }
        }

        // =====================================================================
        //  3. 右上 山札真鍮リベット計器枠 (K3) ＆ 激化ゲージ G1 (86×18)
        // =====================================================================

        public static void DrawRivetedDeckHousing(Game2DGaugeArt.PixTarget dst, int x, int y, int w, int h)
        {
            if (w <= 6 || h <= 6) return;
            var rim = Game2DGaugeArt.AcquireRim(w + 2, h + 2);
            for (int dy = 0; dy < h; dy++)
            {
                bool ch = dy == 0 || dy == h - 1;
                int a0 = ch ? 2 : 0;
                int a1 = ch ? w - 3 : w - 1;
                for (int dx = a0; dx <= a1; dx++)
                {
                    Color32 col;
                    if (dy == 0) col = (dx == 2 || dx == 3) ? BrassSpec : BrassHi;
                    else if (dy == 1) col = (dx <= 2 || dx >= w - 3) ? BrassHi : BrassMid;
                    else if (dy == h - 1) col = BrassShd;
                    else if (dy == h - 2) col = BrassDk;
                    else if (dx == 0 || dx == w - 1) col = dy < 13 ? BrassMid : BrassDk;
                    else if (dx == 1 || dx == w - 2) col = Game2DGaugeArt.IronDark;
                    else col = Game2DGaugeArt.IronCavity;
                    rim.Set(dx + 1, dy + 1, col);
                }
            }
            rim.BlitWithRim(dst, x - 1, y - 1, w + 2, h + 2, Edge);
            dst.Put(x + 2, y + 2, BrassRiv);
            dst.Put(x + w - 3, y + 2, BrassRiv);
            dst.Put(x + 2, y + h - 3, BrassRiv);
            dst.Put(x + w - 3, y + h - 3, BrassRiv);
        }

        /// <summary>激化倍率のコンパクト文字列 (×1.0 / ×1.3 / ×1.6 / ×1.95 / ×2.3、負段階は +30%..+130%)。</summary>
        public static string FormatEscalationLabel(int stage, float stageMult)
        {
            if (stage < 0)
            {
                int pct = Mathf.RoundToInt((stageMult - 1f) * 100f);
                return "+" + Mathf.Max(0, pct) + "%";
            }
            int hundredths = Mathf.RoundToInt(stageMult * 100f);
            return (hundredths % 10 == 0)
                ? ("×" + (hundredths / 100f).ToString("0.0"))
                : ("×" + (hundredths / 100f).ToString("0.00"));
        }

        /// <summary>
        /// 右上 山札カウンター直下 (y=33, 幅 86×18) の激化ゲージ G1: 昇圧アイコン ＋ 倍率 ＋ 次段階までのセグメント進捗。
        /// </summary>
        public static void DrawEscalationG1(
            Game2DGaugeArt.PixTarget dst, int rightX, int y,
            int stage, int stepInStage, int stepsPerStage, float stageMult, bool hovered)
        {
            const int w = BattleLcdLayout.EscW;
            const int h = BattleLcdLayout.EscH;
            int x = rightX - w;

            Color32 fHi, fMid, fDk, fShd, bHi, bMid, bDk, icCol, txtCol, sHi, sMid, sDk;
            if (stage < 0)
            {
                fHi = hovered ? CyanIce : BlHi; fMid = BlMid; fDk = BlDk; fShd = BlShd;
                bHi = new Color32(18, 30, 42, 255); bMid = new Color32(12, 22, 32, 255); bDk = new Color32(9, 15, 22, 255);
                icCol = CyanIce; txtCol = CyanPale;
                sHi = CyanIce; sMid = new Color32(78, 192, 242, 255); sDk = new Color32(38, 112, 162, 255);
            }
            else if (stage == 0)
            {
                fHi = hovered ? BrassHi : IrHi; fMid = IrMid; fDk = IrDk; fShd = IrShd;
                bHi = new Color32(28, 28, 34, 255); bMid = new Color32(20, 20, 25, 255); bDk = new Color32(14, 14, 18, 255);
                icCol = new Color32(168, 164, 152, 255); txtCol = new Color32(204, 198, 184, 255);
                sHi = new Color32(244, 214, 130, 255); sMid = new Color32(204, 152, 62, 255); sDk = new Color32(122, 84, 34, 255);
            }
            else if (stage == 1)
            {
                fHi = hovered ? BrassSpec : BrassHi; fMid = BrassMid; fDk = BrassDk; fShd = BrassShd;
                bHi = new Color32(36, 30, 22, 255); bMid = new Color32(26, 22, 17, 255); bDk = new Color32(18, 15, 12, 255);
                icCol = Gold2; txtCol = Gold2;
                sHi = new Color32(255, 234, 148, 255); sMid = new Color32(238, 174, 62, 255); sDk = new Color32(146, 94, 30, 255);
            }
            else if (stage == 2)
            {
                fHi = hovered ? BrassSpec : new Color32(248, 168, 86, 255); fMid = new Color32(196, 116, 52, 255);
                fDk = new Color32(126, 68, 32, 255); fShd = new Color32(68, 36, 18, 255);
                bHi = new Color32(40, 26, 18, 255); bMid = new Color32(28, 19, 14, 255); bDk = new Color32(20, 13, 10, 255);
                icCol = new Color32(255, 190, 92, 255); txtCol = new Color32(255, 198, 108, 255);
                sHi = new Color32(255, 216, 124, 255); sMid = new Color32(246, 132, 46, 255); sDk = new Color32(156, 68, 24, 255);
            }
            else if (stage == 3)
            {
                fHi = hovered ? BrassSpec : new Color32(252, 122, 72, 255); fMid = new Color32(198, 72, 44, 255);
                fDk = new Color32(124, 38, 26, 255); fShd = new Color32(66, 20, 16, 255);
                bHi = new Color32(44, 20, 18, 255); bMid = new Color32(30, 15, 14, 255); bDk = new Color32(20, 10, 10, 255);
                icCol = new Color32(255, 132, 82, 255); txtCol = new Color32(255, 148, 104, 255);
                sHi = new Color32(255, 196, 122, 255); sMid = new Color32(238, 76, 44, 255); sDk = new Color32(148, 34, 24, 255);
            }
            else
            {
                fHi = hovered ? BulbOn[6] : new Color32(255, 138, 92, 255); fMid = new Color32(222, 54, 42, 255);
                fDk = new Color32(144, 26, 24, 255); fShd = new Color32(76, 14, 16, 255);
                bHi = new Color32(54, 18, 18, 255); bMid = new Color32(38, 13, 15, 255); bDk = new Color32(24, 9, 11, 255);
                icCol = new Color32(255, 238, 196, 255); txtCol = new Color32(255, 232, 182, 255);
                sHi = new Color32(255, 248, 220, 255); sMid = new Color32(246, 72, 46, 255); sDk = new Color32(158, 24, 26, 255);
            }

            DrawCleanPlate(dst, x, y, w, h, fHi, fMid, fDk, fShd, bHi, bMid, bDk, cut: 2);

            // 左: 9×9 右肩上がり昇圧アイコン
            for (int j = 0; j < EscIcon9.Length; j++)
            {
                string row = EscIcon9[j];
                for (int i = 0; i < row.Length; i++)
                    if (row[i] == '#') dst.Put(x + 4 + i, y + 4 + j, j == 8 ? fDk : icCol);
            }

            // 中央: 段階倍率テキスト
            dst.Text(FormatEscalationLabel(stage, stageMult), x + 15, y + 3, txtCol);

            // 右: 35×8 次段進捗セグメントゲージ
            int gx = x + 47, gy = y + 5, gw = 35, gh = 8;
            dst.Rect(gx, gy, gw, gh, Edge);
            dst.Rect(gx + 1, gy + 1, gw - 2, gh - 2, new Color32(16, 14, 16, 255));
            int innerW = gw - 2;
            int nSeg = Mathf.Clamp(stepsPerStage, 1, 8);
            int filled = (stage >= 4 || stage < 0) ? nSeg : Mathf.Clamp(stepInStage, 0, nSeg);
            for (int i = 0; i < nSeg; i++)
            {
                int sx0 = gx + 1 + (i * (innerW + 1)) / nSeg;
                int sx1 = gx + 1 + ((i + 1) * (innerW + 1)) / nSeg - 1;
                int sw = Mathf.Max(1, sx1 - sx0);
                if (i < filled)
                {
                    dst.Rect(sx0, gy + 1, sw, gh - 2, sMid);
                    dst.HLine(sx0, gy + 1, sw, sHi);
                    dst.HLine(sx0, gy + gh - 2, sw, sDk);
                }
                else
                {
                    dst.Rect(sx0, gy + 1, sw, gh - 2, new Color32(28, 26, 30, 255));
                    dst.HLine(sx0, gy + 1, sw, new Color32(38, 36, 42, 255));
                }
            }
        }

        // =====================================================================
        //  4. 敵 HP 案 1 上段真鍮フード (自機 HP 対称・ヴェスカ青鋼切替) ＆ 鋼胸当て (+30)
        // =====================================================================

        /// <summary>
        /// 敵 HP 案 1 の上段数値フード + 右縦蝶番 `-N` フラップを液体バー直上 (barY - 15) へ描く。
        /// ヴェスカ盾 (shield > 0) 時は上段フードを青鋼＋シアン残量へ切替 (下垂れゼロ・反射アイコンはエネミー右列へ分離済み)。
        /// </summary>
        public static void DrawEnemyHpHoodOption1(
            Game2DGaugeArt.PixTarget dst, int barX, int barY, int barW,
            int hp, int maxHp, int hpCut, int shield, int shieldCut,
            float keep, out int housingRightX)
        {
            housingRightX = barX + barW + 4;
            if (keep <= 0.02f) return;

            int hy = barY + BattleLcdLayout.EHoodDy; // barY - 15
            const int hh = BattleLcdLayout.EHoodH;   // 14
            bool hasShield = shield > 0;

            string mainTxt = hasShield ? shield.ToString() : hp.ToString();
            string subTxt = hasShield ? "" : ("/" + maxHp);
            int mainW = Game2DJpFont.Width(mainTxt);
            int subW = subTxt.Length > 0 ? Game2DJpFont.Width(subTxt) : 0;

            int contentW = hasShield ? (8 + mainW + 6) : (14 + mainW + subW + 6);
            int hoodW = Mathf.Clamp(contentW, 30, barW);
            int hoodX = barX;

            // 上段フード本体 (1px #0B090C 外縁付き)
            var rim = Game2DGaugeArt.AcquireRim(hoodW + 2, hh + 2);
            for (int dy = 0; dy < hh; dy++)
            {
                bool ch = dy == 0;
                int a0 = ch ? 2 : 0;
                int a1 = ch ? hoodW - 3 : hoodW - 1;
                for (int dx = a0; dx <= a1; dx++)
                {
                    Color32 col;
                    if (hasShield)
                    {
                        if (dy == 0) col = CyanIce;
                        else if (dy == 1) col = CyanFrame;
                        else if (dx == 0 || dx == hoodW - 1) col = dy < hh - 3 ? CyanFrame : CyanDeep;
                        else if (dy == hh - 1) col = Game2DGaugeArt.BlueShadow;
                        else col = Game2DGaugeArt.BlueCavity;
                    }
                    else
                    {
                        if (dy == 0) col = (dx == 2 || dx == 3) ? BrassSpec : BrassHi;
                        else if (dy == 1) col = (dx <= 2 || dx >= hoodW - 3) ? BrassHi : BrassMid;
                        else if (dx == 0 || dx == hoodW - 1) col = dy < 9 ? Game2DGaugeArt.IronHi : Game2DGaugeArt.IronMid;
                        else if (dy == hh - 1) col = Game2DGaugeArt.IronDark;
                        else col = Game2DGaugeArt.IronCavity;
                    }
                    rim.Set(dx + 1, dy + 1, col);
                }
            }
            // keep < 1 (撃破網点ディザ消滅) 対応: 敵 HP バーと同じ網点パターンでフードも抜く
            if (keep < 0.999f)
            {
                for (int dy = 0; dy < hh; dy++)
                    for (int dx = 0; dx < hoodW; dx++)
                    {
                        if (!rim.occ[(dy + 1) * rim.w + (dx + 1)]) continue;
                        if (BattleCanvas.Bayer[((hy + dy) & 3) * 4 + ((hoodX + dx) & 3)] / 16f < keep) continue;
                        rim.occ[(dy + 1) * rim.w + (dx + 1)] = false;
                    }
            }
            rim.BlitWithRim(dst, hoodX - 1, hy - 1, hoodW + 2, hh + 2, Edge);

            if (keep >= 0.999f)
            {
                if (hasShield)
                {
                    dst.Text(mainTxt, hoodX + 6, hy + 2, ShieldTxt);
                }
                else
                {
                    // 7×6 敵スカル紋章
                    int skx = hoodX + 4, sky = hy + 4;
                    for (int j = 0; j < EnemySkull7x6.Length; j++)
                    {
                        string row = EnemySkull7x6[j];
                        for (int i = 0; i < row.Length; i++)
                        {
                            if (row[i] != '#') continue;
                            bool rimPx = j == 0 || j == 5 || i == 0 || i == 6;
                            dst.Put(skx + i, sky + j, rimPx ? new Color32(190, 174, 152, 255) : Bone);
                        }
                    }
                    dst.Text(mainTxt, hoodX + 14, hy + 2, Bone);
                    dst.Text(subTxt, hoodX + 14 + mainW, hy + 2, DimC);
                }

                // 右縦蝶番 `-N` 削れ予測フラップ (与ダメ予測 > 0 の時のみ展開)
                int activeCut = hasShield ? shieldCut : hpCut;
                if (activeCut > 0)
                {
                    string cutTxt = "-" + activeCut;
                    int flapW = Mathf.Clamp(Game2DJpFont.Width(cutTxt) + 8, 16, 62);
                    int axleX = hoodX + hoodW + 1;
                    bool isBreak = hasShield && shieldCut >= shield;
                    Color32 accentHi = hasShield ? (isBreak ? new Color32(255, 214, 118, 255) : CyanFrame) : BrassHi;
                    Color32 accentDk = hasShield ? (isBreak ? BrassDk : CyanDeep) : BrassDk;
                    Color32 txtCol = hasShield ? (isBreak ? Gold2 : ShieldTxt) : Gold2;

                    var frim = Game2DGaugeArt.AcquireRim(flapW + 2, hh + 2);
                    for (int dy = 1; dy <= hh - 2; dy++)
                    {
                        bool ch = dy == 1 || dy == hh - 2;
                        int x1 = ch ? flapW - 3 : flapW - 2;
                        for (int dx = 0; dx <= x1; dx++)
                        {
                            Color32 col = dy == 1 ? accentHi
                                : dx == x1 ? (dy < hh - 3 ? accentHi : accentDk)
                                : dy == hh - 2 ? accentDk
                                : dx == 0 ? Game2DGaugeArt.IronDark
                                : Game2DGaugeArt.IronCavity;
                            frim.Set(dx + 1, dy + 1, col);
                        }
                    }
                    frim.BlitWithRim(dst, axleX - 1, hy - 1, flapW + 2, hh + 2, Edge);
                    dst.Text(cutTxt, axleX + 4, hy + 2, txtCol);

                    // 真鍮縦蝶番ナックル (2 個・自機 HP フラップと完全同一造形)
                    for (int k = 0; k < 2; k++)
                    {
                        int ky = k == 0 ? hy + 2 : hy + hh - 5;
                        dst.Put(axleX - 1, ky, BrassHi); dst.Put(axleX, ky, BrassMid);
                        dst.Put(axleX - 1, ky + 1, BrassSpec); dst.Put(axleX, ky + 1, BrassHi);
                        dst.Put(axleX - 1, ky + 2, BrassDk); dst.Put(axleX, ky + 2, BrassShd);
                    }
                    housingRightX = Mathf.Max(housingRightX, axleX + flapW);
                }
            }
        }

        /// <summary>エネミー右バフ列用: 鋼胸当て + 金紋章アイコン (12×10・敵防御上昇 +30 専用・水色シールドと完全差別化)。</summary>
        public static void DrawEnemyArmorUpIcon12(Game2DGaugeArt.PixTarget dst, int x, int y)
        {
            var steelHi = new Color32(206, 212, 222, 255);
            var steelMid = new Color32(132, 138, 150, 255);
            var steelDk = new Color32(72, 76, 86, 255);
            for (int j = 0; j < DefUpChestplate12.Length; j++)
            {
                string row = DefUpChestplate12[j];
                for (int i = 0; i < row.Length; i++)
                {
                    char ch = row[i];
                    if (ch == '.') continue;
                    Color32 col = ch == '#' ? Edge
                                : ch == 'S' ? steelHi
                                : ch == 'M' ? steelMid
                                : ch == 'D' ? steelDk
                                : ch == 'G' ? BrassHi : BrassSpec;
                    dst.Put(x + i, y + j, col);
                }
            }
        }
    }
}
