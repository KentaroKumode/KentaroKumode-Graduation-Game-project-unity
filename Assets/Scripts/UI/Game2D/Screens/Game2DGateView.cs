using System;
using System.Collections.Generic;
using GameLoop;
using ItemSystem;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 5 層終端・ヴェスカ 4 連戦前の〈門〉専用全画面 3 祭壇 UI (案 A: 石碑カード型・<see cref="ScreenDef.bare"/> の <see cref="IModalCanvas"/>)。
    /// <list type="bullet">
    /// <item>挑戦カード選択 (<see cref="Game2DChallengePickView"/>) と兄弟デザインの縦長 K5b 石碑カードを 3 基横並び表示。</item>
    /// <item>① 外縁の再構成 (血 → 完全な再構成) / ② 起動 (秘宝 1 個 → 完全な起動) / ③ 転移 (全金貨 → 完全な転移)。</item>
    /// <item>捧げる祭壇は各軸テーマ色で点灯・3px 浮上し、② は選択した秘宝を <see cref="Game2DKit.RarityFrame"/> 付きで台座に飾る。</item>
    /// <item>操作: 祭壇クリックで切替（②は秘宝選択を開く）、← → / A D で祭壇移動、↓ で [門をくぐる]、Space / Enter で実行。</item>
    /// </list>
    /// </summary>
    public sealed class Game2DGateView : IModalCanvas
    {
        public sealed class AltarEntry
        {
            public string num;
            public string title;
            public string subTitle;
            public string boonHeader;
            public bool canOffer;
            public bool offered;
            public string statusLabel;
            public string costText;
            public string boonText;
            public string actionHint;
            public string adviceLabel;
            // ② 秘宝祭壇用
            public string relicIconId;
            public ItemRarity? relicRarity;
        }

        public readonly AltarEntry[] altars = new AltarEntry[3]
        {
            new AltarEntry(), new AltarEntry(), new AltarEntry()
        };

        public int playerHp;
        public int playerMaxHp;
        public int coins;
        public bool lastStandActive;

        /// <summary>祭壇 i (0..2) を押した時のコールバック（①③は切替、②は秘宝選択）。</summary>
        public Action<int> onAltarClick;
        /// <summary>[門をくぐる] 確定時のコールバック。</summary>
        public Action onConfirm;

        private int _focus;          // 0..2 = 祭壇 ①..③, 3 = [門をくぐる]
        private int _hoverAltar = -1;
        private bool _hoverBtn;
        private readonly RectInt[] _altarRects = new RectInt[3];
        private RectInt _confirmRect;

        private const int CardW = 138, CardH = 175, CardGap = 10, CardY = 54;
        private const int BtnW = 124, BtnH = 22, BtnY = 236;

        private static readonly Color32 CEdge = new Color32(10, 8, 12, 255),
            CWhite = new Color32(255, 246, 226, 255),
            CBone = new Color32(238, 232, 214, 255),
            CSub = new Color32(198, 190, 174, 255),
            CHint = new Color32(182, 174, 158, 255),
            CGoldHi = new Color32(248, 214, 118, 255),
            CStoneBody = new Color32(26, 27, 30, 255),
            CStoneRim = new Color32(114, 110, 104, 255),
            CStoneRimHover = new Color32(182, 172, 148, 255),
            CStoneCrest = new Color32(32, 32, 36, 255),
            CStoneHi = new Color32(156, 150, 140, 255),
            CDisBody = new Color32(22, 20, 22, 255),
            CDisRim = new Color32(82, 76, 78, 255),
            CRedStripe = new Color32(226, 78, 76, 255),
            CRedStripeDim = new Color32(166, 74, 76, 255),
            CRedLabel = new Color32(255, 148, 138, 255),
            CRedLabelDim = new Color32(236, 152, 142, 255),
            CBufStripe = new Color32(94, 214, 168, 255),
            CBufStripeDim = new Color32(86, 162, 132, 255),
            CBufLabel = new Color32(158, 244, 204, 255),
            CBufLabelDim = new Color32(154, 224, 188, 255),
            CDimText = new Color32(206, 200, 190, 255),
            CDimBufText = new Color32(206, 218, 212, 255),
            CAdvice = new Color32(118, 232, 255, 255);

        private struct AltarTheme
        {
            public Color32 rimLit, bodyLit, hiLit, crestLit, glow;
        }

        private static AltarTheme ThemeFor(int index)
        {
            if (index == 0) // ① 血の祭壇 (紅)
                return new AltarTheme
                {
                    rimLit = new Color32(226, 78, 80, 255),
                    bodyLit = new Color32(38, 20, 24, 255),
                    hiLit = new Color32(252, 134, 124, 255),
                    crestLit = new Color32(56, 18, 24, 255),
                    glow = new Color32(224, 58, 66, 255),
                };
            if (index == 1) // ② 秘宝の祭壇 (黄金)
                return new AltarTheme
                {
                    rimLit = new Color32(240, 194, 92, 255),
                    bodyLit = new Color32(38, 32, 22, 255),
                    hiLit = new Color32(255, 228, 134, 255),
                    crestLit = new Color32(54, 40, 18, 255),
                    glow = new Color32(242, 192, 84, 255),
                };
            // ③ 金貨・転移の祭壇 (蒼金: シールド＆充電)
            return new AltarTheme
            {
                rimLit = new Color32(108, 198, 228, 255),
                bodyLit = new Color32(22, 32, 38, 255),
                hiLit = new Color32(168, 234, 252, 255),
                crestLit = new Color32(20, 42, 52, 255),
                glow = new Color32(94, 188, 224, 255),
            };
        }

        public void ResetFocus()
        {
            _focus = 0;
            _hoverAltar = -1;
            _hoverBtn = false;
        }

        public bool Draw(KitPix p, RectInt area, int glintTick)
        {
            bool needGlint = false;

            // 1) 高不透明暗転背景（背後の 5 層マップの文字透けを防ぎつつ儀式感の深紅暗幕ビネット）
            p.Rect(0, 0, p.w, p.h, new Color32(10, 9, 14, 236));
            BlendRect(p, 0, 0, p.w, 16, new Color32(52, 14, 22, 68));
            BlendRect(p, 0, 0, p.w, 6, new Color32(52, 14, 22, 92));
            BlendRect(p, 0, p.h - 16, p.w, 16, new Color32(52, 14, 22, 68));
            BlendRect(p, 0, p.h - 6, p.w, 6, new Color32(52, 14, 22, 92));

            // 2) 上部 K5b ヘッダー帯 (y=10..34・左端 x=16..64 は共通バッグ＋ステータスアイコン横並び用)
            p.DrawK5bFrame(68, 10, 394, 24, new Color32(28, 24, 26, 255), new Color32(176, 146, 94, 255), shadow: true);
            Game2DJpFont.Draw(p, "〈門〉 決戦前の儀式", 76, 16, new Color32(248, 228, 178, 255));

            int litCount = 0;
            for (int i = 0; i < 3; i++) if (altars[i].canOffer && altars[i].offered) litCount++;
            string hdrSub = "HP " + playerHp + "/" + playerMaxHp + "  所持金 " + coins + "G  捧げ物 " + litCount + "/3";
            int sw = Game2DJpFont.Width(hdrSub);
            Game2DJpFont.Draw(p, hdrSub, 452 - sw, 16, CSub);

            // 3) サブ説明 1 行
            string subNote = lastStandActive
                ? "ラストスタンド中は門へ代償を捧げられない。 そのまま決戦へ踏み込む。"
                : "捧げた代償はヴェスカ 4 連戦の強化に変わる。 拒んでも欠陥は付かない。";
            Game2DJpFont.Draw(p, subNote, (p.w - Game2DJpFont.Width(subNote)) / 2, 36,
                lastStandActive ? new Color32(236, 152, 142, 255) : CSub);

            // 4) 中央 3 基の石碑カード (138×176, 間隔 10 → 合計 434px, x0=23)
            int totalW = 3 * CardW + 2 * CardGap;
            int x0 = (p.w - totalW) / 2;
            for (int i = 0; i < 3; i++)
            {
                var a = altars[i];
                bool lit = a.canOffer && a.offered;
                bool hovered = _hoverAltar == i;
                bool focused = _focus == i;
                int lift = lit ? 3 : ((hovered || focused) ? 1 : 0);
                int cx = x0 + i * (CardW + CardGap);
                int cy = CardY - lift;
                _altarRects[i] = new RectInt(cx, cy, CardW, CardH);
                if (DrawAltarCard(p, i, a, cx, cy, CardW, CardH, lit, hovered, focused, glintTick))
                    needGlint = true;
            }

            // 5) 下部主ボタン [門をくぐる] + 左ヒント (ボタン x=178..302 と十分離間)
            int bx = (p.w - BtnW) / 2;
            _confirmRect = new RectInt(bx, BtnY, BtnW, BtnH);
            bool btnHi = _hoverBtn || _focus == 3;
            BlendRect(p, bx - 2, BtnY - 2, BtnW + 4, BtnH + 4, new Color32(242, 194, 86, btnHi ? (byte)76 : (byte)46));
            var btnBody = btnHi ? new Color32(96, 72, 32, 255) : new Color32(74, 56, 26, 255);
            var btnRim = btnHi ? new Color32(255, 228, 134, 255) : new Color32(244, 202, 98, 255);
            p.DrawK5bFrame(bx, BtnY, BtnW, BtnH, btnBody, btnRim, shadow: true);
            const string bLbl = "門をくぐる";
            Game2DJpFont.Draw(p, bLbl, bx + (BtnW - Game2DJpFont.Width(bLbl)) / 2, BtnY + (BtnH - Game2DJpFont.Cell + 1) / 2, CWhite);

            const string hint = "祭壇押下: 切替 / ②秘宝";
            Game2DJpFont.Draw(p, hint, 22, BtnY + 6, CHint);

            return needGlint;
        }

        private static bool DrawAltarCard(KitPix p, int index, AltarEntry a, int x, int y, int w, int h,
            bool lit, bool hovered, bool focused, int glintTick)
        {
            var th = ThemeFor(index);
            bool hi = hovered || focused;
            bool needGlint = false;

            // 外側ステップ後光（点灯時またはフォーカス時） / 落影
            if (lit)
            {
                BlendRect(p, x - 3, y - 3, w + 6, h + 6, WithAlpha(th.glow, hi ? 44 : 32));
                BlendRect(p, x - 2, y - 2, w + 4, h + 4, WithAlpha(th.glow, hi ? 64 : 50));
                BlendRect(p, x - 1, y - 1, w + 2, h + 2, WithAlpha(th.glow, hi ? 96 : 78));
            }
            else
            {
                if (hi && a.canOffer)
                    BlendRect(p, x - 1, y - 1, w + 2, h + 2, new Color32(216, 194, 140, 48));
                BlendRect(p, x + 2, y + 3, w, h, new Color32(8, 8, 10, 145));
            }

            Color32 body = !a.canOffer ? CDisBody : (lit ? th.bodyLit : CStoneBody);
            Color32 rim = !a.canOffer ? (hi ? CStoneRim : CDisRim)
                        : (lit ? (hi ? Lerp(th.rimLit, CWhite, 0.25f) : th.rimLit)
                               : (hi ? CStoneRimHover : CStoneRim));
            p.DrawK5bFrame(x, y, w, h, body, rim, shadow: false);

            // 内側石碑額縁ライン
            Color32 innerC = lit
                ? new Color32((byte)(th.rimLit.r / 2 + 24), (byte)(th.rimLit.g / 2 + 18), (byte)(th.rimLit.b / 2 + 14), 255)
                : (hi ? new Color32(82, 78, 72, 255) : new Color32(54, 52, 54, 255));
            p.Rect(x + 5, y + 5, w - 10, 1, innerC);
            p.Rect(x + 5, y + h - 6, w - 10, 1, innerC);
            p.Rect(x + 5, y + 5, 1, h - 10, innerC);
            p.Rect(x + w - 6, y + 5, 1, h - 10, innerC);

            // 上部クレスト帯 (y+6..y+49)
            BlendRect(p, x + 6, y + 6, w - 12, 44, WithAlpha(lit ? th.crestLit : CStoneCrest, 180));
            Game2DJpFont.Draw(p, a.num ?? "", x + 10, y + 8, lit ? th.hiLit : CHint);

            if (!string.IsNullOrEmpty(a.adviceLabel))
            {
                string adv = Game2DJpFont.Clip(a.adviceLabel, 46);
                int aw = Game2DJpFont.Width(adv);
                Game2DJpFont.Draw(p, adv, x + w - 9 - aw, y + 8, CAdvice);
            }

            // 中央紋章（① 血杯 / ② 秘宝台座 + RarityFrame / ③ 金貨天秤）
            int midX = x + w / 2;
            if (index == 0)
            {
                DrawChaliceEmblem(p, midX, y + 17, lit);
            }
            else if (index == 1)
            {
                int rx = midX - 9, ry = y + 8;
                if (lit && !string.IsNullOrEmpty(a.relicIconId))
                {
                    BlendRect(p, rx - 2, ry - 2, 22, 22, new Color32(248, 206, 108, 74));
                    p.Rect(rx, ry, 18, 18, new Color32(18, 16, 22, 255));
                    var ic = Game2DKit.ItemIcon(a.relicIconId);
                    if (ic != null) p.Sprite(ic, rx + 1, ry + 1, 16, 16);
                    if (a.relicRarity.HasValue)
                    {
                        var fr = Game2DKit.RarityFrame(a.relicRarity.Value);
                        if (fr != null)
                        {
                            p.Sprite(fr, rx, ry, 18, 18);
                            if (a.relicRarity.Value == ItemRarity.LEGENDARY)
                            {
                                Game2DKit.FrameGlint(p, fr, rx, ry, glintTick);
                                needGlint = true;
                            }
                        }
                    }
                }
                else
                {
                    // 未選択時も祭壇①(血杯)・③(天秤)と揃えた手描き秘宝台座紋章を描画（仮置き [+] 四角を廃止）
                    DrawRelicPedestalEmblem(p, midX, y + 17, hi && a.canOffer);
                }
            }
            else
            {
                DrawScaleEmblem(p, midX, y + 17, lit);
            }

            // 祭壇名・副題
            string tClip = Game2DJpFont.Clip(a.title ?? "", w - 18);
            Game2DJpFont.Draw(p, tClip, midX - Game2DJpFont.Width(tClip) / 2, y + 28, lit ? CWhite : new Color32(182, 178, 170, 255));
            string sClip = Game2DJpFont.Clip(a.subTitle ?? "", w - 18);
            Game2DJpFont.Draw(p, sClip, midX - Game2DJpFont.Width(sClip) / 2, y + 39, lit ? th.hiLit : CHint);

            // 装飾仕切り (y+53)
            DrawOrnateDivider(p, x + 10, x + w - 10, y + 53, innerC, lit ? th.hiLit : CStoneRim);

            // 状態インジケータ (ボタンと誤認させないフラットな状態表示: ◆ 捧げる / ○ 未選択 / × 不可)
            DrawStatusBadge(p, midX, y + 57, a.statusLabel ?? (lit ? "捧げる" : "未選択"), lit, a.canOffer, th.rimLit);

            // 上室: [−] 代償 (y+73..y+109, 高さ 37px, 最大 2 行・赤緑色覚にも分離する記号＋高輝度パレット)
            int by1 = y + 73, bh1 = 37;
            BlendRect(p, x + 9, by1, w - 18, bh1, lit ? new Color32(66, 22, 26, 184) : new Color32(38, 24, 26, 178));
            p.Rect(x + 9, by1, 2, bh1, lit ? CRedStripe : CRedStripeDim);
            Game2DJpFont.Draw(p, "[−] 代償", x + 14, by1 + 2, lit ? CRedLabel : CRedLabelDim);
            DrawWrappedLines(p, a.costText ?? "", x + 14, by1 + 14, w - 26, 2, 11, lit ? CBone : CDimText);

            // 下室: [+] 完全な再構成 / 起動 / 転移 (y+113..y+156, 高さ 44px, 最大 3 行)
            int by2 = y + 113, bh2 = 44;
            BlendRect(p, x + 9, by2, w - 18, bh2, lit ? new Color32(18, 56, 46, 184) : new Color32(20, 36, 34, 178));
            p.Rect(x + 9, by2, 2, bh2, lit ? CBufStripe : CBufStripeDim);
            string boonHdrRaw = a.boonHeader ?? "+ 強化";
            if (boonHdrRaw.StartsWith("+ ")) boonHdrRaw = "[+] " + boonHdrRaw.Substring(2);
            string boonHdr = Game2DJpFont.Clip(boonHdrRaw, w - 26);
            Game2DJpFont.Draw(p, boonHdr, x + 14, by2 + 2, lit ? CBufLabel : CBufLabelDim);
            DrawWrappedLines(p, a.boonText ?? "", x + 14, by2 + 14, w - 26, 3, 10, lit ? CWhite : CDimBufText);

            // カード下部アクション案内（内側下枠 y+169 の上へ余裕をもって配置）
            string act = Game2DJpFont.Clip(a.actionHint ?? "", w - 18);
            Color32 actCol = !a.canOffer ? new Color32(158, 126, 126, 255) : (lit ? th.hiLit : (hi ? CGoldHi : CBone));
            Game2DJpFont.Draw(p, act, midX - Game2DJpFont.Width(act) / 2, y + 158, actCol);

            return needGlint;
        }

        private static void DrawWrappedLines(KitPix p, string text, int x, int y, int maxW, int maxLines, int stepY, Color32 col)
        {
            if (string.IsNullOrEmpty(text)) return;
            var lines = new List<string>(maxLines + 2);
            var paras = text.Split('\n');
            for (int pi = 0; pi < paras.Length; pi++)
            {
                var sub = Game2DJpFont.Lines(paras[pi], maxW);
                for (int si = 0; si < sub.Count; si++) lines.Add(sub[si]);
            }
            int effStep = (maxLines >= 3 && lines.Count <= 2) ? Mathf.Max(stepY, 12) : stepY;
            for (int k = 0; k < lines.Count && k < maxLines; k++)
            {
                string ln = (k == maxLines - 1 && lines.Count > maxLines)
                    ? Game2DJpFont.Clip(lines[k] + "…", maxW)
                    : Game2DJpFont.Clip(lines[k], maxW);
                Game2DJpFont.Draw(p, ln, x, y + k * effStep, col);
            }
        }

        private static void DrawStatusBadge(KitPix p, int cx, int y, string label, bool lit, bool canOffer, Color32 accent)
        {
            // ボタン風の箱枠を廃し、小型ランプ付きの状態ラベルとして描画する (クリック先は祭壇本体であることを明確化)
            int tw = Game2DJpFont.Width(label);
            int totalW = 9 + tw;
            int sx = cx - totalW / 2;
            int dy = y + 5;
            if (lit)
            {
                // 点灯ダイヤランプ + 発光ラベル
                int bw = Mathf.Max(58, Mathf.Min(116, totalW + 14));
                BlendRect(p, cx - bw / 2, y + 1, bw, 12, WithAlpha(accent, 52));
                p.Set(sx + 2, dy - 2, accent);
                p.Rect(sx + 1, dy - 1, 3, 3, CWhite);
                p.Set(sx + 2, dy + 2, accent);
                p.Set(sx, dy, accent); p.Set(sx + 4, dy, accent);
                Game2DJpFont.Draw(p, label, sx + 9, y + 2, CWhite);
            }
            else if (!canOffer)
            {
                var c = new Color32(204, 132, 132, 255);
                p.Set(sx + 1, dy - 1, c); p.Set(sx + 3, dy - 1, c);
                p.Set(sx + 2, dy, c);
                p.Set(sx + 1, dy + 1, c); p.Set(sx + 3, dy + 1, c);
                Game2DJpFont.Draw(p, label, sx + 9, y + 2, c);
            }
            else
            {
                var c = new Color32(168, 162, 150, 255);
                p.Rect(sx + 1, dy - 2, 3, 1, c);
                p.Rect(sx + 1, dy + 2, 3, 1, c);
                p.Rect(sx, dy - 1, 1, 3, c);
                p.Rect(sx + 4, dy - 1, 1, 3, c);
                Game2DJpFont.Draw(p, label, sx + 9, y + 2, c);
            }
        }

        private static readonly string[] RelicPat =
        {
            ".....HH.....",
            "....HMMH....",
            "...HMMMMH...",
            "..HMHGGHMH..",
            "...HMMMMH...",
            "....HMMH....",
            ".....HH.....",
            "..G......G..",
            ".GGg....gGG.",
            "..GGGGGGGG..",
            "....GggG....",
            "..GGGGgggg..",
        };

        private static void DrawRelicPedestalEmblem(KitPix p, int cx, int cy, bool hi)
        {
            Color32 cH = hi ? new Color32(255, 236, 152, 255) : new Color32(174, 164, 146, 255);
            Color32 cM = hi ? new Color32(236, 186, 78, 255) : new Color32(124, 116, 104, 255);
            Color32 cG = hi ? new Color32(216, 174, 88, 255) : new Color32(138, 130, 118, 255);
            Color32 cLo = hi ? new Color32(136, 104, 48, 255) : new Color32(84, 78, 72, 255);
            DrawPatternEmblem(p, RelicPat, cx - 6, cy - 6, cH, cM, cG, cLo);
        }

        private static readonly string[] ChalicePat =
        {
            ".....H......",
            "....HMH.....",
            "...HMMMH....",
            "....MMM.....",
            ".GGGGGGGGGG.",
            "..GGMMMMGG..",
            "...GMMMMG...",
            "....GggG....",
            ".....Gg.....",
            ".....Gg.....",
            "....GGgg....",
            "..GGGGgggg..",
        };

        private static void DrawChaliceEmblem(KitPix p, int cx, int cy, bool lit)
        {
            Color32 hi = lit ? new Color32(252, 128, 118, 255) : new Color32(142, 134, 128, 255);
            Color32 mid = lit ? new Color32(212, 48, 56, 255) : new Color32(96, 90, 86, 255);
            Color32 gold = lit ? new Color32(224, 186, 102, 255) : new Color32(112, 106, 98, 255);
            Color32 gLo = lit ? new Color32(144, 110, 52, 255) : new Color32(74, 70, 66, 255);
            DrawPatternEmblem(p, ChalicePat, cx - 6, cy - 6, hi, mid, gold, gLo);
        }

        private static readonly string[] ScalePat =
        {
            ".....HH.....",
            "..HHHHHHHH..",
            "....H..H....",
            "..H.H..H.H..",
            ".H..H..H..H.",
            "HHHH....HHHH",
            ".LLL....LLL.",
            ".....LL.....",
            "....LLLL....",
            "..LLLLLLLL..",
        };

        private static void DrawScaleEmblem(KitPix p, int cx, int cy, bool lit)
        {
            Color32 hi = lit ? new Color32(168, 234, 252, 255) : new Color32(142, 136, 122, 255);
            Color32 lo = lit ? new Color32(84, 168, 206, 255) : new Color32(88, 84, 78, 255);
            DrawPatternEmblem(p, ScalePat, cx - 6, cy - 5, hi, lo, hi, lo);
        }

        private static void DrawPatternEmblem(KitPix p, string[] pat, int ox, int oy, Color32 cH, Color32 cM, Color32 cG, Color32 cLo)
        {
            for (int j = 0; j < pat.Length; j++)
            {
                string row = pat[j];
                for (int i = 0; i < row.Length; i++)
                    if (row[i] != '.') p.Set(ox + i + 1, oy + j + 1, CEdge);
            }
            for (int j = 0; j < pat.Length; j++)
            {
                string row = pat[j];
                for (int i = 0; i < row.Length; i++)
                {
                    char ch = row[i];
                    if (ch == '.') continue;
                    Color32 col = ch == 'H' ? cH : (ch == 'M' ? cM : (ch == 'G' ? cG : cLo));
                    p.Set(ox + i, oy + j, col);
                }
            }
        }

        private static void DrawOrnateDivider(KitPix p, int x0, int x1, int y, Color32 lineCol, Color32 accent)
        {
            int cx = (x0 + x1) / 2;
            p.Rect(x0, y, x1 - x0, 1, lineCol);
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    int md = Mathf.Abs(dx) + Mathf.Abs(dy);
                    if (md <= 2) p.Set(cx + dx, y + dy, md <= 1 ? accent : lineCol);
                }
        }

        public void DrawOverlay(KitPix p) { }

        public bool Pointer(Vector2 local, bool inside, bool click)
        {
            int hvAltar = -1;
            bool hvBtn = false;
            if (inside)
            {
                for (int i = 0; i < 3; i++)
                    if (Hit(local, _altarRects[i])) { hvAltar = i; break; }
                if (hvAltar < 0 && _confirmRect.width > 0 && Hit(local, _confirmRect)) hvBtn = true;
            }
            bool dirty = hvAltar != _hoverAltar || hvBtn != _hoverBtn;
            if (dirty && (hvAltar >= 0 || hvBtn)) Game2DSfx.Play("ui_hover", 0.7f);
            _hoverAltar = hvAltar;
            _hoverBtn = hvBtn;

            if (click)
            {
                if (hvAltar >= 0)
                {
                    _focus = hvAltar;
                    onAltarClick?.Invoke(hvAltar);
                    return true;
                }
                if (hvBtn)
                {
                    _focus = 3;
                    Game2DSfx.Play("ui_confirm");
                    onConfirm?.Invoke();
                    return true;
                }
            }
            return dirty;
        }

        public bool Keys()
        {
            if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A))
            {
                _focus = _focus >= 3 ? 2 : (_focus + 2) % 3;
                Game2DSfx.Play("ui_click");
                return true;
            }
            if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D))
            {
                _focus = _focus >= 3 ? 0 : (_focus + 1) % 3;
                Game2DSfx.Play("ui_click");
                return true;
            }
            if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S))
            {
                if (_focus < 3) { _focus = 3; Game2DSfx.Play("ui_click"); return true; }
                return false;
            }
            if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W))
            {
                if (_focus == 3) { _focus = 1; Game2DSfx.Play("ui_click"); return true; }
                return false;
            }
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space))
            {
                GameManager.ScreenUsedSpaceFrame = Time.frameCount;
                if (_focus >= 0 && _focus < 3)
                {
                    onAltarClick?.Invoke(_focus);
                }
                else
                {
                    Game2DSfx.Play("ui_confirm");
                    onConfirm?.Invoke();
                }
                return true;
            }
            return false;
        }

        private static bool Hit(Vector2 d, RectInt r)
            => d.x >= r.x && d.x < r.x + r.width && d.y >= r.y && d.y < r.y + r.height;

        private static Color32 WithAlpha(Color32 c, int a)
            => new Color32(c.r, c.g, c.b, (byte)Mathf.Clamp(a, 0, 255));

        private static Color32 Lerp(Color32 a, Color32 b, float k)
            => new Color32(
                (byte)Mathf.RoundToInt(Mathf.Lerp(a.r, b.r, k)),
                (byte)Mathf.RoundToInt(Mathf.Lerp(a.g, b.g, k)),
                (byte)Mathf.RoundToInt(Mathf.Lerp(a.b, b.b, k)), 255);

        private static void BlendRect(KitPix p, int x, int y, int rw, int rh, Color32 col)
        {
            int a = col.a;
            if (a <= 0) return;
            int inv = 255 - a;
            int x0 = Mathf.Max(0, x), y0 = Mathf.Max(0, y);
            int x1 = Mathf.Min(p.w, x + rw), y1 = Mathf.Min(p.h, y + rh);
            for (int py = y0; py < y1; py++)
            {
                int row = (p.h - 1 - py) * p.w;
                for (int px = x0; px < x1; px++)
                {
                    var d = p.px[row + px];
                    byte outA = d.a >= 255 ? (byte)255 : (byte)Mathf.Min(255, d.a + (255 - d.a) * a / 255);
                    p.px[row + px] = new Color32(
                        (byte)((d.r * inv + col.r * a) / 255),
                        (byte)((d.g * inv + col.g * a) / 255),
                        (byte)((d.b * inv + col.b * a) / 255),
                        outA);
                }
            }
        }
    }
}
