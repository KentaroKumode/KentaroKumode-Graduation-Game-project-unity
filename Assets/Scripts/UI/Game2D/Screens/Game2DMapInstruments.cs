using System.Collections.Generic;
using MapSystem.FreeMove;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 航行 HUD (Game2DNavExtras) の専用計器描画・コンパス物理ヘルパ:
    ///   - 4 段階収縮気圧計 (v5 + v8 Q3 `?`)
    ///   - 2 行目ディスパッチ帯 (v4)
    ///   - 整備盤連動 4 枠軸チップソケットラック (v10 + v8 Q3 `?`)
    ///   - 統合 `[◎ 測量][?]` 操作バー (v5 + v8 Q3 `?`・待つ廃止)
    ///   - ステッチ革＆真鍮の物資水筒キット (v3 + v6 3D 蝶番 `-N`)
    ///   - 右下独立・円形真鍮ポケットコンパス (v11 Bresenham 針＋減衰ばね＋嵐の磁気干渉→ボス発見ロックオン)
    /// </summary>
    public static class Game2DMapInstruments
    {
        private static readonly string[] Compass16 =
        {
            "北", "北北東", "北東", "東北東", "東", "東南東", "南東", "南南東",
            "南", "南南西", "南西", "西南西", "西", "西北西", "北西", "北北西",
        };

        private static readonly string[] NorthGlyph4x4 =
        {
            "1001",
            "1101",
            "1011",
            "1001",
        };

        private static readonly string[] SurveyReticleGrid =
        {
            "...H....",
            ".H.H.H..",
            "..MHM...",
            "HHMWMHH.",
            "..MMM...",
            ".M.M.M..",
            "...M....",
        };

        private static readonly string[] CanteenIconGrid =
        {
            "...SBB...",
            "...BBK...",
            "..KMMBK..",
            ".HMLLMMK.",
            "HMLLDDMMK",
            "HMMDMMDMK",
            "HMDDMMMMK",
            "HMMMDMMMK",
            ".KMMMMMK.",
            "..KKKKK..",
        };

        // =========================================================================
        //  1. 4-STAGE CONTRACTION BAROMETER (Top-Left, h=19, Ink-Centered Q3 `?`)
        // =========================================================================

        public static int DrawBarometer(
            Game2DGaugeArt.PixTarget dst,
            int x, int y,
            string weatherIconName,
            string weatherName,
            bool stormMode,
            bool instabilityMode,
            int stormPhase,
            int instability,
            int turnsToNext,
            bool hovered,
            bool helpHover,
            out RectInt localHelpRect)
        {
            Game2DGaugeArt.FormatBarometerReadout(stormMode, instabilityMode, stormPhase, instability, turnsToNext, out string numStr, out float frac);
            int nameW = Game2DJpFont.Width(weatherName);
            int lampBlockW = stormMode ? 21 : 0;
            int numW = string.IsNullOrEmpty(numStr) ? 0 : Game2DJpFont.Width(numStr) + 3;
            int ww = 22 + nameW + lampBlockW + numW + 17;

            bool isCrit = stormMode && stormPhase >= 4;
            bool isWarn = stormMode && stormPhase >= 2;
            Color32 hiTop = hovered ? Game2DKit.K5bAmberHi : (isCrit ? new Color32(220, 74, 58, 255) : (isWarn ? Game2DGaugeArt.BrassHi : Game2DGaugeArt.IronHi));
            Color32 midBd = hovered ? Game2DGaugeArt.BrassMid : Game2DGaugeArt.IronMid;
            Color32 dkBot = hovered ? Game2DGaugeArt.BrassDk : Game2DGaugeArt.IronDark;
            Color32 cav   = hovered ? new Color32(22, 20, 22, 255) : new Color32(15, 17, 21, 255);

            var rim = Game2DGaugeArt.AcquireRim(ww + 2, 21);

            // 左の面取りアンティーク真鍮エンドキャップ (dx=1..3)
            for (int dy = 1; dy <= 17; dy++)
                for (int dx = 1; dx <= 3; dx++)
                {
                    if ((dy == 1 || dy == 17) && dx == 1) continue;
                    Color32 col = dy == 1 ? (hovered ? Game2DGaugeArt.BrassSpec : Game2DGaugeArt.BrassHi)
                        : dy == 17 ? Game2DGaugeArt.BrassShadow
                        : dx == 1 ? (dy < 10 ? Game2DGaugeArt.BrassHi : Game2DGaugeArt.BrassDk)
                        : (dx == 2 && (dy == 4 || dy == 13)) ? Game2DGaugeArt.BrassSpec
                        : (dx == 2 && (dy == 5 || dy == 14)) ? Game2DGaugeArt.BrassShadow
                        : (dy < 11 ? Game2DGaugeArt.BrassMid : Game2DGaugeArt.BrassDk);
                    rim.Set(dx, dy, col);
                }

            // ダークスレート鋳鉄本体 (dx=4..ww-2)
            for (int dy = 1; dy <= 17; dy++)
                for (int dx = 4; dx < ww - 1; dx++)
                {
                    if ((dy == 1 || dy == 17) && dx == ww - 2) continue;
                    Color32 col = dy == 1 ? hiTop
                        : dy == 17 ? dkBot
                        : dx == 4 ? Game2DGaugeArt.IronDark
                        : dx == 20 ? (dy < 13 ? Game2DGaugeArt.IronMid : Game2DGaugeArt.IronDark)
                        : dx == ww - 2 ? (dy < 12 ? midBd : dkBot)
                        : cav;
                    rim.Set(dx, dy, col);
                }
            rim.Set(5, 1, Game2DGaugeArt.BrassHi);
            rim.Set(ww - 3, 1, Game2DGaugeArt.BrassHi);
            rim.BlitWithRim(dst, x, y, ww + 2, 21, Game2DGaugeArt.Edge);

            // 天候 1:1 アイコン
            var wSpr = Game2DKit.UiIcon(weatherIconName);
            if (wSpr != null)
            {
                int ix = x + 4 + (16 - wSpr.w) / 2;
                int iy = y + 2 + (15 - wSpr.h) / 2;
                dst.Sprite(wSpr, ix, iy);
            }
            else
            {
                var mono = Game2DKit.MonoIcon(weatherIconName);
                if (mono != null) dst.SpriteTinted(mono, x + 5, y + 2, Game2DGaugeArt.Bone);
            }

            int ty = y + (19 - Game2DJpFont.Cell + 1) / 2;
            int cx = x + 23 + dst.Text(weatherName, x + 23, ty, Game2DGaugeArt.Bone);

            if (stormMode)
            {
                int lx = cx + 3;
                dst.Rect(lx, y + 3, 17, 13, Game2DGaugeArt.IronDark);
                dst.Rect(lx + 1, y + 4, 15, 11, new Color32(10, 11, 14, 255));

                // 4 つの 3×6 収縮段階ガラスランプ (amber -> orange -> crimson)
                for (int li = 0; li < 4; li++)
                {
                    int bx = lx + 1 + li * 4;
                    int by = y + 4;
                    bool lit = li < stormPhase;
                    if (!lit)
                    {
                        dst.Rect(bx, by, 3, 6, new Color32(20, 23, 28, 255));
                        dst.Put(bx, by, new Color32(50, 56, 68, 255));
                        dst.Put(bx + 1, by + 1, new Color32(32, 37, 45, 255));
                        dst.Put(bx + 2, by + 5, new Color32(12, 14, 18, 255));
                    }
                    else
                    {
                        Color32 cRim, cMid, cCore;
                        if (stormPhase >= 4)      { cRim = new Color32(168, 32, 32, 255); cMid = new Color32(244,  78, 58, 255); cCore = new Color32(255, 224, 212, 255); }
                        else if (stormPhase >= 2) { cRim = new Color32(182, 68, 20, 255); cMid = new Color32(252, 152, 48, 255); cCore = new Color32(255, 238, 174, 255); }
                        else                      { cRim = new Color32(158, 94, 22, 255); cMid = new Color32(248, 198, 68, 255); cCore = new Color32(255, 248, 208, 255); }
                        dst.Rect(bx, by, 3, 6, cRim);
                        dst.Rect(bx, by + 1, 2, 4, cMid);
                        dst.Put(bx + 1, by + 2, cCore);
                        dst.Put(bx + 1, by + 1, cCore);
                    }
                }

                // 2px 進捗ヘアラインバー (y+12..13, 15px)
                dst.Rect(lx + 1, y + 12, 15, 2, new Color32(14, 15, 19, 255));
                int fw = frac > 0.01f ? Mathf.Clamp(Mathf.RoundToInt(15f * frac), 1, 15) : 0;
                if (fw > 0)
                {
                    Color32 fHi = stormPhase >= 4 ? new Color32(255, 118, 92, 255) : stormPhase >= 2 ? new Color32(255, 192, 74, 255) : new Color32(250, 212, 92, 255);
                    Color32 fLo = stormPhase >= 4 ? new Color32(186,  40, 36, 255) : stormPhase >= 2 ? new Color32(196,  94, 28, 255) : new Color32(178, 122, 34, 255);
                    dst.HLine(lx + 1, y + 12, fw, fHi);
                    dst.HLine(lx + 1, y + 13, fw, fLo);
                }

                if (!string.IsNullOrEmpty(numStr))
                {
                    Color32 numCol = stormPhase >= 4 ? Game2DGaugeArt.RedHi : stormPhase >= 1 ? Game2DGaugeArt.Gold2 : Game2DGaugeArt.Bone;
                    dst.Text(numStr, lx + 19, ty, numCol);
                }
            }

            localHelpRect = new RectInt(x + ww - 14, y + 3, 11, 12);
            Game2DGaugeArt.DrawQ3Centered(dst, localHelpRect.x, localHelpRect.y, localHelpRect.width, localHelpRect.height, hovered: helpHover, housing: Game2DGaugeArt.Q3Housing.Slate);
            return ww;
        }

        // =========================================================================
        //  2. 2ND-ROW DISPATCH / CHASE ALARM STRIP (h=17)
        // =========================================================================

        public static int DrawDispatchStrip(Game2DGaugeArt.PixTarget dst, int x, int y, string text, Color32 textCol, bool alarm, bool alarmBright)
        {
            int mw = Game2DJpFont.Width(text) + 18;
            bool hotAlarm = alarm && alarmBright;
            Color32 pinHi  = alarm ? (hotAlarm ? new Color32(252, 114, 92, 255) : new Color32(186, 62, 54, 255)) : Game2DGaugeArt.BrassHi;
            Color32 pinMid = alarm ? (hotAlarm ? new Color32(212,  58, 46, 255) : new Color32(138, 40, 36, 255)) : Game2DGaugeArt.BrassMid;
            Color32 pinDk  = alarm ? new Color32(124,  28, 26, 255) : Game2DGaugeArt.BrassDk;
            Color32 railHi = alarm ? (hotAlarm ? new Color32(220,  72, 58, 255) : new Color32(150, 48, 42, 255)) : Game2DGaugeArt.IronHi;
            Color32 railLo = alarm ? new Color32(116,  32, 30, 255) : Game2DGaugeArt.IronDark;
            Color32 body   = alarm ? new Color32( 32,  14, 15, 255) : new Color32( 20, 21, 24, 255);

            var rim = Game2DGaugeArt.AcquireRim(mw + 2, 19);
            for (int dy = 1; dy <= 15; dy++)
                for (int dx = 1; dx < mw - 1; dx++)
                {
                    if ((dy == 1 || dy == 15) && (dx == 1 || dx == mw - 2)) continue;
                    Color32 col;
                    if (dx <= 3)
                    {
                        col = dy == 1 ? pinHi : dy == 15 ? pinDk : (dx == 2 && dy == 8) ? (alarm ? new Color32(255, 224, 200, 255) : Game2DGaugeArt.BrassSpec) : (dy < 11 ? pinMid : pinDk);
                    }
                    else if (dy == 1) col = railHi;
                    else if (dy == 15) col = railLo;
                    else if (dx == 4) col = Game2DGaugeArt.Edge;
                    else if (dx == mw - 2) col = railLo;
                    else col = body;
                    rim.Set(dx, dy, col);
                }
            rim.BlitWithRim(dst, x, y, mw + 2, 19, Game2DGaugeArt.Edge);
            int ty = y + (17 - Game2DJpFont.Cell + 1) / 2;
            dst.Text(text, x + 9, ty, textCol);
            return mw;
        }

        // =========================================================================
        //  3. METABOARD-LINKED 4-SLOT AXIS CHIP SOCKET RACK (104×19, v10 + v8 Q3)
        // =========================================================================

        public const int AxisRackW = 104;

        public static int DrawMetaBoardAxisRack(
            Game2DGaugeArt.PixTarget dst,
            int rx, int y,
            IReadOnlyList<string> axes,
            bool locked,
            int hoverSlot,
            bool qHover,
            out RectInt localRackRect,
            out RectInt localHelpRect,
            out int slotOriginX)
        {
            const int w = AxisRackW;
            int x = rx - w;
            localRackRect = new RectInt(x, y, w, 19);
            slotOriginX = x + 4;

            var rim = Game2DGaugeArt.AcquireRim(w + 2, 21);
            for (int dy = 1; dy <= 17; dy++)
                for (int dx = 1; dx < w - 1; dx++)
                {
                    if ((dy == 1 || dy == 17) && (dx == 1 || dx == w - 2)) continue;
                    Color32 col;
                    if (dy == 1)
                    {
                        if (dx >= 4 && dx <= 70)
                        {
                            int local = (dx - 4) % 17;
                            bool isPin = local == 4 || local == 6 || local == 8 || local == 10 || local == 12;
                            col = locked ? (isPin ? Game2DGaugeArt.BrassSpec : Game2DGaugeArt.BrassHi)
                                         : (isPin ? Game2DGaugeArt.IronSpec  : Game2DGaugeArt.IronHi);
                        }
                        else if (dx >= 71 && dx <= 85) col = locked ? Game2DGaugeArt.BrassHi : Game2DGaugeArt.IronHi;
                        else col = Game2DGaugeArt.IronHi;
                    }
                    else if (dy == 17)
                    {
                        if (dx >= 4 && dx <= 70)
                        {
                            int local = (dx - 4) % 17;
                            bool isPin = local == 4 || local == 6 || local == 8 || local == 10 || local == 12;
                            col = locked ? (isPin ? Game2DGaugeArt.BrassMid : Game2DGaugeArt.BrassShadow)
                                         : (isPin ? Game2DGaugeArt.IronMid  : Game2DGaugeArt.IronDark);
                        }
                        else if (dx >= 71 && dx <= 85) col = locked ? Game2DGaugeArt.BrassShadow : Game2DGaugeArt.IronDark;
                        else col = Game2DGaugeArt.IronDark;
                    }
                    else if (dx == 1) col = (locked && dy < 10) ? Game2DGaugeArt.BrassHi : Game2DGaugeArt.IronMid;
                    else if (dx == w - 2) col = Game2DGaugeArt.IronDk;
                    else if (dx == 85) col = (locked && dy < 11) ? Game2DGaugeArt.BrassMid : Game2DGaugeArt.IronDk;
                    else if (dx == 20 || dx == 37 || dx == 54 || dx == 71)
                        col = (locked && (dy == 2 || dy == 16)) ? Game2DGaugeArt.BrassMid : new Color32(36, 38, 46, 255);
                    else col = new Color32(22, 23, 28, 255);
                    rim.Set(dx, dy, col);
                }

            rim.Set(2, 4, locked ? Game2DGaugeArt.BrassSpec : Game2DGaugeArt.IronSpec);
            rim.Set(2, 5, Game2DGaugeArt.IronDark);
            rim.Set(2, 13, locked ? Game2DGaugeArt.BrassMid : Game2DGaugeArt.IronHi);
            rim.Set(2, 14, Game2DGaugeArt.IronDark);
            rim.BlitWithRim(dst, x, y, w + 2, 21, Game2DGaugeArt.Edge);

            // 4 つの整備盤チップソケット (dx=4, 21, 38, 55; dy=2..16 = 16×15)
            int count = axes != null ? axes.Count : 0;
            for (int i = 0; i < 4; i++)
            {
                int sx = x + 4 + i * 17;
                int sy = y + 2;
                if (i < count)
                {
                    bool isHov = hoverSlot == i;
                    DrawMetaBoardMiniChip(dst, sx, sy, axes[i], isHov);
                    if (isHov) dst.HLine(sx, y + 1, 16, Game2DGaugeArt.Gold2);
                }
                else
                {
                    DrawMetaBoardEmptySocket(dst, sx, sy);
                }
            }

            // ロック錠前チャンバ (dx=72..84, dy=3..15)
            dst.Rect(x + 72, y + 3, 12, 13, locked ? new Color32(34, 26, 16, 255) : new Color32(15, 16, 20, 255));
            dst.HLine(x + 72, y + 3, 12, locked ? Game2DGaugeArt.BrassMid : new Color32(10, 11, 14, 255));
            StampRecoloredLock(dst, x + 74, y + 4, locked);

            localHelpRect = new RectInt(x + w - 15, y + 3, 11, 13);
            Game2DGaugeArt.DrawQ3Centered(dst, localHelpRect.x, localHelpRect.y, localHelpRect.width, localHelpRect.height, hovered: qHover, housing: Game2DGaugeArt.Q3Housing.Iron);
            return w;
        }

        private static void DrawMetaBoardMiniChip(Game2DGaugeArt.PixTarget dst, int sx, int sy, string axis, bool hovered)
        {
            Color32 axisCol = Game2DGaugeArt.AxisColor(axis);
            var glyph = Game2DGaugeArt.AxisSparkIcon(axis);
            Color32 glassBase = new Color32(
                (byte)Mathf.Min(255, Mathf.FloorToInt(5f + axisCol.r * 0.09f)),
                (byte)Mathf.Min(255, Mathf.FloorToInt(6f + axisCol.g * 0.09f)),
                (byte)Mathf.Min(255, Mathf.FloorToInt(8f + axisCol.b * 0.09f)), 255);
            Color32 iconHi = Game2DGaugeArt.MixRgb(axisCol, new Color32(255, 254, 246, 255), 0.15f);
            Color32 iconLo = Game2DGaugeArt.ScaleRgb(iconHi, 0.86f);

            Color32 bezHi  = hovered ? Game2DGaugeArt.Gold2 : Game2DGaugeArt.MixRgb(new Color32(52, 54, 62, 255), axisCol, 0.42f);
            Color32 bezMid = hovered ? Game2DGaugeArt.Gold2 : Game2DGaugeArt.MixRgb(new Color32(32, 34, 40, 255), axisCol, 0.28f);
            Color32 bezDk  = hovered ? Game2DGaugeArt.Gold2 : Game2DGaugeArt.MixRgb(new Color32(20, 22, 26, 255), axisCol, 0.22f);

            for (int dy = 0; dy < 15; dy++)
            {
                dst.Put(sx,      sy + dy, dy < 8 ? bezHi : bezMid);
                dst.Put(sx + 15, sy + dy, dy < 8 ? bezMid : bezDk);
            }
            for (int dx = 0; dx < 16; dx++) dst.Put(sx + dx, sy + 14, bezDk);
            dst.Put(sx,      sy, hovered ? Game2DGaugeArt.Gold2 : Game2DGaugeArt.MixRgb(axisCol, new Color32(255, 252, 240, 255), 0.25f));
            dst.Put(sx + 15, sy, hovered ? Game2DGaugeArt.Gold2 : bezHi);

            // 14×14 暗室ドットマトリクス LCD ガラス窓 (dx=1..14, dy=0..13)
            for (int gy = 0; gy < 14; gy++)
            {
                bool evenRow = (gy & 1) == 0;
                for (int gx = 0; gx < 14; gx++)
                {
                    Color32 bg = glassBase;
                    if (evenRow && (gx & 1) == 0) bg = Game2DGaugeArt.ScaleRgb(bg, 0.78f);
                    else if (evenRow) bg = Game2DGaugeArt.ScaleRgb(bg, 0.88f);
                    if (gx + gy == 3) bg = Game2DGaugeArt.MixRgb(bg, new Color32(220, 232, 242, 255), 0.14f);
                    if (gy == 0 || gx == 0) bg = Game2DGaugeArt.ScaleRgb(bg, 0.62f);
                    dst.Put(sx + 1 + gx, sy + gy, bg);
                }
            }

            if (glyph == null || glyph.src == null) return;
            int gw = glyph.src.w, gh = glyph.src.h;
            bool MOn(int mx, int my) => mx >= 0 && mx < gw && my >= 0 && my < gh && glyph.mask[my * gw + mx];

            for (int gy = 0; gy < 14; gy++)
            {
                int my = gy + 1;
                bool evenRow = (gy & 1) == 0;
                for (int gx = 0; gx < 14; gx++)
                {
                    int mx = gx + 1;
                    int px = sx + 1 + gx, py = sy + gy;
                    if (MOn(mx, my)) dst.Put(px, py, evenRow ? iconLo : iconHi);
                    else if (MOn(mx - 1, my - 1)) dst.Blend(px, py, new Color32(6, 6, 8, 255), 0.65f);
                    else if (MOn(mx - 1, my) || MOn(mx + 1, my) || MOn(mx, my - 1) || MOn(mx, my + 1))
                        dst.Blend(px, py, axisCol, evenRow ? 0.18f : 0.28f);
                }
            }
        }

        private static void DrawMetaBoardEmptySocket(Game2DGaugeArt.PixTarget dst, int sx, int sy)
        {
            dst.Rect(sx, sy, 16, 15, new Color32(14, 15, 18, 255));
            dst.HLine(sx, sy, 16, new Color32(9, 10, 12, 255));
            dst.VLine(sx, sy, 15, new Color32(9, 10, 12, 255));
            dst.HLine(sx + 1, sy + 14, 15, new Color32(42, 44, 52, 255));
            dst.VLine(sx + 15, sy + 1, 14, new Color32(42, 44, 52, 255));
            for (int k = 0; k < 4; k++)
            {
                int gy = 3 + k * 3;
                dst.HLine(sx + 3, sy + gy, 10, new Color32(24, 26, 32, 255));
                dst.Put(sx + 2, sy + gy, new Color32(18, 20, 24, 255));
                dst.Put(sx + 13, sy + gy, new Color32(18, 20, 24, 255));
            }
            dst.Put(sx + 2, sy + 1, new Color32(36, 38, 46, 255)); dst.Put(sx + 13, sy + 1, new Color32(36, 38, 46, 255));
            dst.Put(sx + 2, sy + 13, new Color32(36, 38, 46, 255)); dst.Put(sx + 13, sy + 13, new Color32(36, 38, 46, 255));
        }

        private static void StampRecoloredLock(Game2DGaugeArt.PixTarget dst, int ox, int oy, bool locked)
        {
            var src = Game2DKit.UiIcon("lock");
            if (src == null || src.px == null) return;
            for (int y = 0; y < src.h; y++)
                for (int x = 0; x < src.w; x++)
                {
                    var c = src.px[y * src.w + x];
                    if (c.a < 128) continue;
                    int lum = (c.r + c.g + c.b) / 3;
                    Color32 col = locked
                        ? (lum > 175 ? new Color32(255, 240, 168, 255) : lum > 105 ? new Color32(232, 182, 74, 255) : lum > 45 ? new Color32(146, 100, 34, 255) : new Color32(16, 12, 14, 255))
                        : (lum > 175 ? new Color32(92, 96, 108, 255) : lum > 105 ? new Color32(64, 68, 78, 255) : lum > 45 ? new Color32(40, 42, 50, 255) : new Color32(14, 14, 18, 255));
                    dst.Put(ox + x, oy + y, col);
                }
        }

        // =========================================================================
        //  4. UNIFIED `[◎ 測量][?]` COMMAND BAR (64×19, v5 + v8 Q3, 待つ廃止)
        // =========================================================================

        public const int SurveyBarW = 64, SurveyBarH = 19;

        public static void DrawUnifiedSurveyBar(Game2DGaugeArt.PixTarget dst, int x, int y, bool enabled, bool hoverKey, bool hoverHelp, bool pressed)
        {
            const int w = SurveyBarW;
            bool actHov = enabled && hoverKey;
            bool actPrs = enabled && pressed;
            var rim = Game2DGaugeArt.AcquireRim(w + 2, 21);

            for (int dy = 1; dy <= 17; dy++)
                for (int dx = 1; dx <= 49; dx++)
                {
                    if ((dy == 1 || dy == 17) && dx == 1) continue;
                    Color32 col;
                    if (!enabled)
                    {
                        col = dy == 1 ? new Color32(62, 58, 52, 255) : dy == 17 ? new Color32(16, 14, 14, 255) : dx == 1 ? new Color32(48, 44, 40, 255) : new Color32(26, 24, 22, 255);
                    }
                    else if (actPrs)
                    {
                        col = dy == 1 ? new Color32(12, 10, 10, 255) : dy == 2 ? new Color32(22, 18, 16, 255) : dy == 17 ? new Color32(28, 24, 20, 255) : dx == 1 ? new Color32(18, 15, 14, 255) : new Color32(30, 25, 20, 255);
                    }
                    else if (actHov)
                    {
                        col = dy == 1 ? Game2DGaugeArt.BrassSpec : dy == 2 ? Game2DKit.K5bAmberHi : dy == 17 ? new Color32(24, 18, 12, 255) : dy == 16 ? Game2DGaugeArt.BrassShadow : dx == 1 ? (dy < 12 ? Game2DGaugeArt.BrassHi : Game2DGaugeArt.BrassDk) : new Color32(54, 44, 30, 255);
                    }
                    else
                    {
                        col = dy == 1 ? new Color32(132, 122, 104, 255) : dy == 2 ? new Color32(88, 80, 68, 255) : dy == 17 ? new Color32(18, 16, 16, 255) : dy == 16 ? new Color32(30, 27, 25, 255) : dx == 1 ? (dy < 12 ? new Color32(102, 94, 82, 255) : new Color32(44, 40, 36, 255)) : new Color32(46, 41, 36, 255);
                    }
                    rim.Set(dx, dy, col);
                }
            Color32 detC = !enabled ? Game2DGaugeArt.IronDark : actHov ? Game2DGaugeArt.BrassSpec : (actPrs ? Game2DGaugeArt.BrassDk : Game2DGaugeArt.BrassMid);
            rim.Set(2, 8 + (actPrs ? 1 : 0), detC);

            // 真鍮仕切りカラー (dx=50) + 右端ドック Q3 `?` (dx=51..62)
            for (int dy = 1; dy <= 17; dy++)
                for (int dx = 50; dx <= 62; dx++)
                {
                    if ((dy == 1 || dy == 17) && dx == 62) continue;
                    Color32 col;
                    if (dx == 50)
                        col = dy == 1 ? ((actHov || hoverHelp) ? Game2DGaugeArt.BrassSpec : Game2DGaugeArt.BrassHi) : dy == 17 ? Game2DGaugeArt.BrassShadow : (dy == 4 || dy == 14) ? Game2DGaugeArt.BrassHi : (dy < 12 ? Game2DGaugeArt.BrassMid : Game2DGaugeArt.BrassDk);
                    else if (dy == 1) col = hoverHelp ? Game2DKit.K5bAmberHi : Game2DGaugeArt.IronHi;
                    else if (dy == 17) col = hoverHelp ? Game2DGaugeArt.BrassDk : Game2DGaugeArt.IronDark;
                    else if (dx == 62) col = (hoverHelp && dy < 12) ? Game2DGaugeArt.BrassMid : Game2DGaugeArt.IronDark;
                    else col = new Color32(22, 20, 22, 255);
                    rim.Set(dx, dy, col);
                }

            rim.BlitWithRim(dst, x, y, w + 2, 21, Game2DGaugeArt.Edge);

            int dyOff = actPrs ? 1 : 0;
            Color32 txtCol = !enabled ? Game2DKit.Faint : (actHov || actPrs) ? Game2DGaugeArt.Gold2 : Game2DGaugeArt.Bone;
            Color32 retHi  = !enabled ? new Color32(110, 102, 88, 255) : actHov ? Game2DGaugeArt.BrassSpec : new Color32(232, 206, 138, 255);
            Color32 retMd  = !enabled ? new Color32(72, 66, 58, 255) : actHov ? Game2DKit.K5bAmberHi : new Color32(164, 136, 86, 255);
            Color32 retCo  = !enabled ? new Color32(128, 120, 108, 255) : new Color32(255, 248, 220, 255);
            DrawSurveyReticle(dst, x + 8, y + 5 + dyOff, retHi, retMd, retCo);
            dst.Text("測量", x + 20, y + 3 + dyOff, txtCol);

            Game2DGaugeArt.DrawQ3Centered(dst, x + 51, y + 3, 11, 12, hovered: hoverHelp, housing: Game2DGaugeArt.Q3Housing.Brass);
        }

        private static void DrawSurveyReticle(Game2DGaugeArt.PixTarget dst, int x, int y, Color32 hi, Color32 mid, Color32 core)
        {
            var sh = new Color32(14, 12, 18, 255);
            for (int dy = 0; dy < SurveyReticleGrid.Length; dy++)
                for (int dx = 0; dx < SurveyReticleGrid[dy].Length; dx++)
                    if (SurveyReticleGrid[dy][dx] != '.') dst.Put(x + dx + 1, y + dy + 1, sh);
            for (int dy = 0; dy < SurveyReticleGrid.Length; dy++)
                for (int dx = 0; dx < SurveyReticleGrid[dy].Length; dx++)
                {
                    char ch = SurveyReticleGrid[dy][dx];
                    if (ch == '.') continue;
                    dst.Put(x + dx, y + dy, ch == 'W' ? core : ch == 'H' ? hi : mid);
                }
        }

        // =========================================================================
        //  5. PROVISION FIELD CANTEEN KIT (87×28, v3 + v6 3D Hinged `-N`, 漢字なし)
        // =========================================================================

        public static void DrawProvisionHousing(Game2DGaugeArt.PixTarget dst, int x, int y, int w, int shownSup, int cap, Color32 numCol, out int barX, out int barY, out int innerW)
        {
            bool empty = shownSup <= 0;
            string ss = shownSup.ToString();
            string cs = "/" + cap;
            const int numX = 17;
            int mainR = Mathf.Min(w - 4, numX + Game2DJpFont.Width(ss) + Game2DJpFont.Width(cs) + 4);

            var rim = Game2DGaugeArt.AcquireRim(w + 2, 30);

            // 1) 左の真鍮留め具水筒メダリオン (dx=2..15, dy=1..15)
            for (int dy = 1; dy <= 15; dy++)
            {
                int x0 = dy == 1 ? 4 : dy == 2 ? 3 : 2;
                for (int dx = x0; dx <= 15; dx++)
                {
                    Color32 col = dy == 1 ? ((dx == 4 || dx == 5) ? Game2DGaugeArt.BrassSpec : Game2DGaugeArt.BrassHi)
                        : dy == 2 ? (dx <= 4 ? Game2DGaugeArt.BrassHi : (dx >= 14 ? Game2DGaugeArt.LeathHi : Game2DGaugeArt.BrassMid))
                        : dx == 2 ? (dy <= 11 ? Game2DGaugeArt.LeathHi : Game2DGaugeArt.LeathShadow)
                        : (dx == 3 && (dy == 3 || dy == 14)) ? Game2DGaugeArt.BrassDk
                        : dy == 15 ? Game2DGaugeArt.LeathDk
                        : Game2DGaugeArt.LeathCavity;
                    rim.Set(dx, dy, col);
                }
            }
            rim.Set(3, 3, Game2DGaugeArt.BrassHi);
            rim.Set(15, 2, Game2DGaugeArt.BrassMid);

            // 2) ステッチ革の数値フード (dx=15..mainR, dy=2..15)
            for (int dy = 2; dy <= 15; dy++)
            {
                int x1 = dy == 2 ? mainR - 2 : dy == 3 ? mainR - 1 : mainR;
                for (int dx = 15; dx <= x1; dx++)
                {
                    Color32 col = dy == 2 ? ((dx % 4 == 2 && dx < x1 - 2) ? Game2DGaugeArt.LeathStitch : Game2DGaugeArt.LeathHi)
                        : dy == 3 ? (dx >= x1 - 1 ? Game2DGaugeArt.LeathMid : Game2DGaugeArt.LeathCavity)
                        : dx == x1 ? (dy < 11 ? Game2DGaugeArt.LeathMid : Game2DGaugeArt.LeathDk)
                        : dy == 15 ? Game2DGaugeArt.LeathDk
                        : Game2DGaugeArt.LeathCavity;
                    rim.Set(dx, dy, col);
                }
            }
            rim.Rect(4, 3, 11, 12, Game2DGaugeArt.LeathCavity);
            if (mainR - 2 > 15) rim.Rect(15, 3, (mainR - 2) - 15, 12, Game2DGaugeArt.LeathCavity);
            rim.Set(mainR - 2, 2, Game2DGaugeArt.BrassHi);
            rim.Set(mainR - 1, 3, Game2DGaugeArt.BrassMid);

            // 3) 真鍮ベルト留めクランプ (dy=16)
            for (int dx = 5; dx <= 7; dx++) rim.Set(dx, 16, dx == 6 ? Game2DGaugeArt.BrassMid : Game2DGaugeArt.BrassDk);
            rim.Set(w - 7, 16, Game2DGaugeArt.BrassMid);
            rim.Set(w - 6, 16, Game2DGaugeArt.BrassDk);

            // 4) 下部革＆真鍮バックル配給バー (dy=17..26)
            const int barX0 = 5;
            int barX1 = w - 6;
            innerW = barX1 - barX0 + 1;
            for (int side = 0; side < 2; side++)
            {
                bool isLeft = side == 0;
                for (int dy = 17; dy <= 26; dy++)
                {
                    int ly = dy - 17;
                    bool top = ly == 0, bot = ly == 9;
                    for (int dx = 0; dx < 4; dx++)
                    {
                        bool outerCol = isLeft ? dx == 0 : dx == 3;
                        bool innerCol = isLeft ? dx == 3 : dx == 0;
                        bool midCol   = isLeft ? dx == 2 : dx == 1;
                        if ((top || bot) && outerCol) continue;
                        Color32 fc = top ? (!outerCol ? Game2DGaugeArt.BrassHi : Game2DGaugeArt.BrassMid)
                            : bot ? Game2DGaugeArt.BrassShadow
                            : innerCol ? (ly <= 2 ? Game2DGaugeArt.BrassHi : ly <= 6 ? Game2DGaugeArt.BrassMid : Game2DGaugeArt.BrassDk)
                            : (midCol && (ly == 2 || ly == 7)) ? Game2DGaugeArt.BrassSpec
                            : (midCol && (ly == 3 || ly == 8)) ? Game2DGaugeArt.LeathShadow
                            : outerCol ? (ly <= 3 ? Game2DGaugeArt.LeathHi : ly <= 6 ? Game2DGaugeArt.LeathMid : Game2DGaugeArt.LeathShadow)
                            : (ly <= 5 ? Game2DGaugeArt.LeathMid : Game2DGaugeArt.LeathDk);
                        int bx = isLeft ? (1 + dx) : (w - 5 + dx);
                        rim.Set(bx, dy, fc);
                    }
                }
            }
            var honeyBg = new Color32(16, 12, 8, 255);
            for (int dx = barX0; dx <= barX1; dx++)
            {
                rim.Set(dx, 18, Game2DGaugeArt.BrassHi);
                rim.Set(dx, 25, Game2DGaugeArt.BrassShadow);
                for (int dy = 19; dy <= 24; dy++) rim.Set(dx, dy, honeyBg);
            }
            rim.BlitWithRim(dst, x, y, w + 2, 30, Game2DGaugeArt.Edge);

            DrawCanteenIcon(dst, x + 5, y + 3, empty);
            dst.Text(ss, x + numX, y + 3, empty ? Game2DGaugeArt.RedHi : numCol);
            dst.Text(cs, x + numX + Game2DJpFont.Width(ss), y + 3, new Color32(162, 146, 126, 255));

            barX = x + barX0;
            barY = y + 19;
        }

        private static void DrawCanteenIcon(Game2DGaugeArt.PixTarget dst, int ox, int oy, bool empty)
        {
            for (int dy = 0; dy < CanteenIconGrid.Length; dy++)
                for (int dx = 0; dx < CanteenIconGrid[dy].Length; dx++)
                {
                    char ch = CanteenIconGrid[dy][dx];
                    if (ch == '.') continue;
                    Color32 c = empty
                        ? ch switch
                        {
                            'S' => new Color32(176, 156, 128, 255),
                            'B' => new Color32(122, 102,  82, 255),
                            'L' => new Color32(152, 134, 114, 255),
                            'H' => new Color32(132, 112,  94, 255),
                            'M' => new Color32( 98,  80,  66, 255),
                            'D' => new Color32( 64,  48,  40, 255),
                            _   => new Color32( 16,  13,  12, 255),
                        }
                        : ch switch
                        {
                            'S' => new Color32(255, 246, 206, 255),
                            'B' => new Color32(208, 160,  72, 255),
                            'L' => new Color32(252, 224, 132, 255),
                            'H' => new Color32(244, 198,  92, 255),
                            'M' => new Color32(196, 140,  52, 255),
                            'D' => new Color32(118,  66,  32, 255),
                            _   => new Color32( 16,  13,  12, 255),
                        };
                    dst.Put(ox + dx, oy + dy, c);
                }
        }

        // =========================================================================
        //  6. STANDALONE CIRCULAR BRASS POCKET COMPASS (34×36, v11 Final Cut)
        //     NO `出口 東` box, NO `縮尺 2倍` box — pure circular brass pocket watch!
        // =========================================================================

        public const int CompassW = 34, CompassH = 36;

        public static void ComputeExitBearing(FreeMapSim sim, out float bearingDeg, out bool exitHidden, out string dirName)
        {
            if (sim == null || sim.Layout == null)
            {
                bearingDeg = 0f; exitHidden = true; dirName = "？";
                return;
            }
            var lay = sim.Layout;
            var me = lay.pos[sim.Me];
            var ex = lay.pos[lay.goal];
            exitHidden = lay.storm && !sim.Known[lay.goal];
            float dx = (float)(ex.x - me.x);
            float dy = (float)(ex.y - me.y);
            bearingDeg = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg;
            float b = (Mathf.Atan2(dx, -dy) + Mathf.PI * 2f) % (Mathf.PI * 2f);
            int sec = Mathf.RoundToInt(b / (Mathf.PI * 2f / 16f)) % 16;
            dirName = exitHidden ? "？" : Compass16[sec];
        }

        public static float DampedSpringAngle(float startDeg, float targetDeg, float u)
        {
            if (u <= 0f) return startDeg;
            if (u >= 1f) return targetDeg;
            float diff = ((startDeg - targetDeg + 180f) % 360f + 360f) % 360f - 180f;
            return targetDeg + diff * Mathf.Exp(-4.3f * u) * Mathf.Cos(10.8f * u);
        }

        public struct PocketCompassState
        {
            public bool initialized;
            public bool lastHidden;
            public float startDeg;
            public float targetDeg;
            public float currentDeg;
            public float springT;
            public float lockFlash;
            public float clock;
            public string dirName;

            private const float SpringDur = 0.85f;

            public void Reset() { initialized = false; lockFlash = 0f; springT = SpringDur; }

            public void Step(float dt, FreeMapSim sim)
            {
                clock += dt;
                ComputeExitBearing(sim, out float trueDeg, out bool hidden, out dirName);
                if (!initialized)
                {
                    initialized = true;
                    lastHidden = hidden;
                    startDeg = trueDeg;
                    targetDeg = trueDeg;
                    currentDeg = hidden ? StormWanderDeg(clock) : trueDeg;
                    springT = SpringDur;
                    lockFlash = 0f;
                    return;
                }

                if (lockFlash > 0f) lockFlash = Mathf.Max(0f, lockFlash - dt / 0.45f);

                if (hidden)
                {
                    lastHidden = true;
                    currentDeg = StormWanderDeg(clock);
                    springT = SpringDur;
                    return;
                }

                if (lastHidden)
                {
                    // 嵐の未発見 → ボス発見ロックオン！黄金リング閃光＋現在迷走角から真方位へばねスナップ
                    lastHidden = false;
                    startDeg = currentDeg;
                    targetDeg = trueDeg;
                    springT = 0f;
                    lockFlash = 1f;
                }
                else
                {
                    float delta = Mathf.Abs(((trueDeg - targetDeg + 180f) % 360f + 360f) % 360f - 180f);
                    if (delta >= 2f)
                    {
                        startDeg = currentDeg;
                        targetDeg = trueDeg;
                        springT = 0f;
                    }
                }

                if (springT < SpringDur)
                {
                    springT = Mathf.Min(SpringDur, springT + dt);
                    currentDeg = DampedSpringAngle(startDeg, targetDeg, springT / SpringDur);
                }
                else
                {
                    // 待機中の微細な磁気揺らぎ (±1.8°)
                    currentDeg = targetDeg + 1.8f * Mathf.Sin(clock * 2.1f);
                }
            }

            public static float StormWanderDeg(float t)
            {
                float baseA = 35f + 68f * Mathf.Sin(1.85f * t) + 52f * Mathf.Sin(3.3f * t + 1.1f) + 22f * Mathf.Cos(6.4f * t);
                int fi = Mathf.FloorToInt(t * 25f);
                float twitch = (fi % 11 == 3 || fi % 11 == 4) ? 14f : (fi % 13 == 7 ? -11f : 0f);
                return baseA + twitch;
            }
        }

        /// <summary>独立した円形真鍮ポケットコンパス (34×36・29×29 ダイヤル＋上部真鍮竜頭＋Bresenham 1px 針) を描く。</summary>
        public static void DrawStandalonePocketCompass(Game2DGaugeArt.PixTarget dst, int ox, int oy, PocketCompassState st, bool hovered)
        {
            const int lcx = 17, lcy = 20; // ダイヤル半径 14.2 -> y=6..34 (rim 5..35), 竜頭 y=1..5 (rim 0..5), x=3..31 (rim 2..32)
            bool stormDrift = st.lastHidden;
            float lf = st.lockFlash;
            int fi = Mathf.FloorToInt(st.clock * 25f);
            bool tipGlint = !stormDrift ? ((st.clock % 3.2f) < 0.28f) : ((fi % 19) < 3);

            var rim = Game2DGaugeArt.AcquireRim(CompassW, CompassH);

            // 1) 上部懐中時計サスペンション竜頭ラグ (dx=lcx-3..lcx+3, dy=1..5)
            for (int dx = lcx - 3; dx <= lcx + 3; dx++)
            {
                int adx = Mathf.Abs(dx - lcx);
                if (adx <= 2) rim.Set(dx, 1, dx == lcx ? Game2DGaugeArt.BrassSpec : Game2DGaugeArt.BrassHi);
                if (adx == 3) rim.Set(dx, 2, Game2DGaugeArt.BrassMid);
                else if (adx == 2) rim.Set(dx, 2, Game2DGaugeArt.BrassHi);
                else rim.Set(dx, 2, new Color32(18, 16, 14, 255));
                if (adx <= 2) rim.Set(dx, 3, adx == 2 ? Game2DGaugeArt.BrassMid : new Color32(18, 16, 14, 255));
                if (adx <= 2) rim.Set(dx, 4, adx == 0 ? Game2DGaugeArt.BrassSpec : adx == 1 ? Game2DGaugeArt.BrassHi : Game2DGaugeArt.BrassDk);
                if (adx <= 2) rim.Set(dx, 5, adx == 0 ? Game2DGaugeArt.BrassHi : Game2DGaugeArt.BrassMid);
            }

            // 2) 円形 29×29 アンティーク真鍮ベゼル＋暗スレートガラス文字盤
            for (int dy = lcy - 14; dy <= lcy + 14; dy++)
                for (int dx = lcx - 14; dx <= lcx + 14; dx++)
                {
                    int rxd = dx - lcx, ryd = dy - lcy;
                    float d = Mathf.Sqrt(rxd * rxd + ryd * ryd);
                    if (d > 14.3f) continue;

                    Color32 col;
                    if (d >= 11.9f)
                    {
                        float lit = (-rxd - ryd) / Mathf.Max(1f, d);
                        if (lit > 0.55f)       col = d < 13.3f ? Game2DGaugeArt.BrassSpec : Game2DGaugeArt.BrassHi;
                        else if (lit > -0.10f) col = d < 13.1f ? Game2DGaugeArt.BrassHi   : Game2DGaugeArt.BrassMid;
                        else if (lit > -0.65f) col = d < 13.1f ? Game2DGaugeArt.BrassMid  : Game2DGaugeArt.BrassDk;
                        else                   col = d < 13.1f ? Game2DGaugeArt.BrassDk   : Game2DGaugeArt.BrassShadow;
                        if (hovered) col = Game2DGaugeArt.MixRgb(col, Game2DGaugeArt.BrassSpec, 0.25f);
                        if (lf > 0.15f) col = Game2DGaugeArt.MixRgb(col, new Color32(255, 248, 196, 255), lf * 0.75f);
                    }
                    else if (d >= 10.9f)
                    {
                        var groove = new Color32(10, 12, 15, 255);
                        col = lf > 0.15f ? Game2DGaugeArt.MixRgb(groove, new Color32(255, 226, 118, 255), lf * 0.75f) : groove;
                    }
                    else
                    {
                        if (d >= 8.2f && d <= 9.2f)
                        {
                            int angI = ((Mathf.RoundToInt(Mathf.Atan2(ryd, rxd) * Mathf.Rad2Deg) % 45) + 45) % 45;
                            if (lf > 0.15f) col = Game2DGaugeArt.MixRgb(new Color32(46, 40, 30, 255), new Color32(255, 232, 132, 255), lf);
                            else if (angI < 12) col = stormDrift ? new Color32(42, 38, 44, 255) : new Color32(52, 44, 34, 255);
                            else col = stormDrift ? new Color32(17, 17, 23, 255) : new Color32(16, 20, 26, 255);
                        }
                        else if (d >= 5.6f && d <= 7.2f && rxd < -1 && ryd < -1)
                        {
                            col = stormDrift ? new Color32(28, 30, 38, 255) : new Color32(34, 42, 52, 255);
                        }
                        else
                        {
                            col = stormDrift ? new Color32(17, 17, 23, 255) : new Color32(16, 20, 26, 255);
                        }
                    }
                    rim.Set(dx, dy, col);
                }

            // 方位目盛り (E/S/W + 45° 斜め目盛)
            rim.Set(lcx, lcy + 10, Game2DGaugeArt.BrassDk);  rim.Set(lcx, lcy + 9, Game2DGaugeArt.BrassDk);
            rim.Set(lcx + 10, lcy, Game2DGaugeArt.BrassMid); rim.Set(lcx + 9, lcy, Game2DGaugeArt.BrassDk);
            rim.Set(lcx - 10, lcy, Game2DGaugeArt.BrassMid); rim.Set(lcx - 9, lcy, Game2DGaugeArt.BrassDk);
            rim.Set(lcx - 7, lcy - 7, new Color32(58, 50, 38, 255));
            rim.Set(lcx + 7, lcy - 7, new Color32(58, 50, 38, 255));
            rim.Set(lcx - 7, lcy + 7, new Color32(58, 50, 38, 255));
            rim.Set(lcx + 7, lcy + 7, new Color32(58, 50, 38, 255));

            rim.BlitWithRim(dst, ox, oy, CompassW, CompassH, Game2DGaugeArt.Edge);

            // 北の極小 4×4 'N' マーク (文字盤上端 lcy-11..lcy-8・真北針先端と非干渉)
            int nx0 = ox + lcx - 2, ny0 = oy + lcy - 11;
            for (int r = 0; r < 4; r++)
                for (int c = 0; c < 4; c++)
                    if (NorthGlyph4x4[r][c] == '1')
                    {
                        dst.Put(nx0 + c + 1, ny0 + r + 1, new Color32(10, 12, 15, 255));
                        dst.Put(nx0 + c, ny0 + r, stormDrift ? Game2DGaugeArt.DimC : Game2DGaugeArt.Bone);
                    }

            int cx = ox + lcx, cy = oy + lcy;

            // 嵐の磁気干渉スタティックリップ
            if (stormDrift && (fi % 5) < 2)
            {
                float sang = ((fi * 53) % 360) * Mathf.Deg2Rad;
                dst.Put(Mathf.RoundToInt(cx + Mathf.Cos(sang) * 9.0f), Mathf.RoundToInt(cy + Mathf.Sin(sang) * 9.0f), new Color32(148, 114, 62, 255));
            }

            // 3) 厳密 1px Bresenham 磁針 + ガラス下 1px 落影
            float rad = st.currentDeg * Mathf.Deg2Rad;
            float ux = Mathf.Cos(rad), uy = Mathf.Sin(rad);
            int tx = Mathf.RoundToInt(cx + ux * 8.0f);
            int ty = Mathf.RoundToInt(cy + uy * 8.0f);
            int bx = Mathf.RoundToInt(cx - ux * 5.6f);
            int by = Mathf.RoundToInt(cy - uy * 5.6f);

            int fLen = BresenhamPoints(cx, cy, tx, ty, _needleFront);
            int bLen = BresenhamPoints(cx, cy, bx, by, _needleBack);

            // ガラス内側 1px 下落影
            for (int k = 1; k < fLen; k++) TryPutNeedleShadow(dst, _needleFront[k].x, _needleFront[k].y + 1, cx, cy, fLen, bLen);
            for (int k = 1; k < bLen; k++) TryPutNeedleShadow(dst, _needleBack[k].x, _needleBack[k].y + 1, cx, cy, fLen, bLen);

            // 鋼の平衡尾針
            int nb = Mathf.Max(1, bLen - 1);
            for (int k = 1; k < bLen; k++)
            {
                Color32 col = stormDrift
                    ? (k <= nb / 2 ? new Color32(74, 76, 86, 255) : new Color32(52, 54, 62, 255))
                    : (k <= nb / 2 ? new Color32(128, 136, 148, 255) : new Color32(82, 88, 98, 255));
                dst.Put(_needleBack[k].x, _needleBack[k].y, col);
            }

            // 出口側主針 (真紅＋ランタン金先端／嵐時は曇ったスレート琥珀)
            int nf = Mathf.Max(1, fLen - 1);
            for (int k = 1; k < fLen; k++)
            {
                Color32 col;
                if (stormDrift)
                    col = k >= nf - 1 ? (tipGlint ? new Color32(196, 152, 82, 255) : new Color32(156, 118, 64, 255))
                        : k >= nf / 2 ? new Color32(116, 94, 68, 255)
                        : new Color32(88, 72, 58, 255);
                else
                    col = k >= nf - 1 ? ((tipGlint || lf > 0.3f) ? new Color32(255, 250, 206, 255) : new Color32(255, 226, 128, 255))
                        : k >= 3 ? Game2DGaugeArt.MixRgb(new Color32(244, 78, 62, 255), new Color32(255, 240, 180, 255), lf * 0.75f)
                        : new Color32(194, 44, 40, 255);
                dst.Put(_needleFront[k].x, _needleFront[k].y, col);
            }

            // 4) 中央 3×3 アンティーク真鍮ピボットキャップ
            if (stormDrift)
            {
                dst.Put(cx - 1, cy - 1, Game2DGaugeArt.BrassMid); dst.Put(cx, cy - 1, Game2DGaugeArt.BrassHi);  dst.Put(cx + 1, cy - 1, Game2DGaugeArt.BrassDk);
                dst.Put(cx - 1, cy,     Game2DGaugeArt.BrassDk);  dst.Put(cx, cy,     Game2DGaugeArt.BrassMid); dst.Put(cx + 1, cy,     Game2DGaugeArt.BrassShadow);
                dst.Put(cx - 1, cy + 1, Game2DGaugeArt.BrassShadow); dst.Put(cx, cy + 1, Game2DGaugeArt.BrassShadow);
            }
            else
            {
                Color32 pSp = lf > 0.35f ? new Color32(255, 255, 232, 255) : Game2DGaugeArt.BrassSpec;
                dst.Put(cx - 1, cy - 1, Game2DGaugeArt.BrassHi);  dst.Put(cx, cy - 1, pSp);                    dst.Put(cx + 1, cy - 1, Game2DGaugeArt.BrassMid);
                dst.Put(cx - 1, cy,     Game2DGaugeArt.BrassMid); dst.Put(cx, cy,     Game2DGaugeArt.BrassHi); dst.Put(cx + 1, cy,     Game2DGaugeArt.BrassDk);
                dst.Put(cx - 1, cy + 1, Game2DGaugeArt.BrassDk);  dst.Put(cx, cy + 1, Game2DGaugeArt.BrassShadow);
            }
        }

        private static readonly Vector2Int[] _needleFront = new Vector2Int[24];
        private static readonly Vector2Int[] _needleBack  = new Vector2Int[24];

        private static int BresenhamPoints(int x0, int y0, int x1, int y1, Vector2Int[] buf)
        {
            int dx = Mathf.Abs(x1 - x0), dy = Mathf.Abs(y1 - y0);
            int sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1;
            int err = dx - dy, x = x0, y = y0, n = 0;
            while (n < buf.Length)
            {
                buf[n++] = new Vector2Int(x, y);
                if (x == x1 && y == y1) break;
                int e2 = 2 * err;
                if (e2 > -dy) { err -= dy; x += sx; }
                if (e2 < dx)  { err += dx; y += sy; }
            }
            return n;
        }

        private static void TryPutNeedleShadow(Game2DGaugeArt.PixTarget dst, int sx, int sy, int cx, int cy, int fLen, int bLen)
        {
            float dist = Mathf.Sqrt((sx - cx) * (sx - cx) + (sy - cy) * (sy - cy));
            if (dist >= 10.2f) return;
            for (int k = 0; k < fLen; k++) if (_needleFront[k].x == sx && _needleFront[k].y == sy) return;
            for (int k = 0; k < bLen; k++) if (_needleBack[k].x == sx && _needleBack[k].y == sy) return;
            dst.Put(sx, sy, new Color32(10, 12, 16, 255));
        }
    }
}
