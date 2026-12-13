using System;
using System.Collections.Generic;
using GameLoop;
using MetaProgression;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 層移動時の挑戦カード選択 専用全画面カード UI (方式 2・<see cref="ScreenDef.bare"/> の <see cref="IModalCanvas"/>)。
    /// <list type="bullet">
    /// <item>通常 Tier I〜III: 暗転マップ上に縦長 2 枚の試練札を並列表示。上部に Tier ダイヤ紋章、中段に「− 試練（赤）」と「+ 恩恵（緑）」を上下分離配置。</item>
    /// <item>Tier IV（七つの大罪）: 深紅ビネット＋深紅枠＋大罪名＋下段「恩恵なし（永続）」フレーバー枠で差別化し、選択中は脈動する。</item>
    /// <item>操作: クリックで選択（選択中カードの再クリックまたは [受ける]/[背負う] で確定）、← → / A D で切替、Enter / Space で確定。</item>
    /// </list>
    /// </summary>
    public sealed class Game2DChallengePickView : IModalCanvas
    {
        public sealed class CardEntry
        {
            public int tier;
            public bool isSin;
            public string roman;
            public string title;
            public string debTitle;
            public string debEffect;
            public string bufTitle;
            public string bufEffect;
            public string flavor;
        }

        public readonly List<CardEntry> cards = new List<CardEntry>(2);
        public int tier;
        public bool isSin;
        public int remainingCount = 1;
        public string runInfo;
        public int adviceIndex = -1;
        public Action<int> onPick;

        private int _sel;
        private int _hoverCard = -1;
        private bool _hoverBtn;
        private readonly List<RectInt> _cardRects = new List<RectInt>(2);
        private RectInt _confirmRect;
        private string _sig;

        private const int CardW = 192, CardH = 174, CardY = 56, CardGap = 20;
        private const int BtnW = 104, BtnH = 22, BtnY = 236;

        private static readonly Color32 CEdge = new Color32(10, 8, 12, 255),
            CWhite = new Color32(255, 246, 226, 255),
            CHint = new Color32(148, 140, 130, 255),
            CSub = new Color32(178, 172, 160, 255),
            CSinSub = new Color32(214, 146, 140, 255),
            CHdrSub = new Color32(186, 174, 158, 255),
            CDebStripe = new Color32(224, 72, 68, 255),
            CDebLabel = new Color32(242, 118, 108, 255),
            CDebTextSel = new Color32(246, 224, 214, 255),
            CDebTextDim = new Color32(206, 188, 180, 255),
            CBufStripe = new Color32(104, 204, 128, 255),
            CBufLabel = new Color32(132, 226, 148, 255),
            CBufTextSel = new Color32(226, 244, 226, 255),
            CBufTextDim = new Color32(186, 206, 188, 255),
            CSinNoBuf = new Color32(176, 86, 92, 255),
            CSinFlavor = new Color32(158, 142, 138, 255),
            CAdvice = new Color32(118, 232, 255, 255);

        private struct TierTheme
        {
            public Color32 rimSel, rimUnsel, hi, mid, crestFill, bodySel, bodyUnsel, glow;
        }

        private static TierTheme ThemeFor(int t, bool sin)
        {
            if (sin || t >= ChallengeCards.SinTier)
                return new TierTheme
                {
                    rimSel = new Color32(232, 72, 76, 255),
                    rimUnsel = new Color32(126, 44, 52, 255),
                    hi = new Color32(252, 118, 108, 255),
                    mid = new Color32(164, 34, 44, 255),
                    crestFill = new Color32(52, 14, 20, 255),
                    bodySel = new Color32(34, 18, 22, 255),
                    bodyUnsel = new Color32(24, 16, 18, 255),
                    glow = new Color32(224, 54, 62, 72),
                };
            if (t == 3)
                return new TierTheme
                {
                    rimSel = new Color32(238, 128, 72, 255),
                    rimUnsel = new Color32(126, 76, 52, 255),
                    hi = new Color32(252, 166, 108, 255),
                    mid = new Color32(172, 82, 42, 255),
                    crestFill = new Color32(52, 28, 18, 255),
                    bodySel = new Color32(38, 26, 22, 255),
                    bodyUnsel = new Color32(26, 22, 22, 255),
                    glow = new Color32(238, 118, 62, 68),
                };
            if (t == 2)
                return new TierTheme
                {
                    rimSel = new Color32(236, 188, 92, 255),
                    rimUnsel = new Color32(118, 102, 74, 255),
                    hi = new Color32(248, 208, 110, 255),
                    mid = new Color32(168, 116, 42, 255),
                    crestFill = new Color32(48, 36, 18, 255),
                    bodySel = new Color32(36, 32, 24, 255),
                    bodyUnsel = new Color32(26, 28, 26, 255),
                    glow = new Color32(236, 188, 92, 64),
                };
            return new TierTheme
            {
                rimSel = new Color32(212, 192, 138, 255),
                rimUnsel = new Color32(108, 104, 96, 255),
                hi = new Color32(232, 214, 164, 255),
                mid = new Color32(140, 128, 102, 255),
                crestFill = new Color32(38, 38, 42, 255),
                bodySel = new Color32(34, 36, 34, 255),
                bodyUnsel = new Color32(26, 28, 28, 255),
                glow = new Color32(224, 204, 148, 56),
            };
        }

        /// <summary>提示内容が変わった時だけ選択・ホバー状態を初期化する。</summary>
        public void SyncOffer(IReadOnlyList<string> offer, int curTier, int remain, string subRunInfo, int advIdx)
        {
            tier = curTier;
            isSin = curTier >= ChallengeCards.SinTier;
            remainingCount = Mathf.Max(1, remain);
            runInfo = subRunInfo;
            adviceIndex = advIdx;

            string sig = curTier + "|" + remain + "|" + (offer != null ? string.Join(",", offer) : "");
            if (sig != _sig)
            {
                _sig = sig;
                _sel = 0;
                _hoverCard = -1;
                _hoverBtn = false;
            }

            cards.Clear();
            string rom = Game2DModal.ChallengeRomanOf(Mathf.Clamp(curTier, 1, 4));
            if (offer != null)
            {
                for (int i = 0; i < offer.Count; i++)
                {
                    ChallengeCards.Split(offer[i], out var deb, out var buf);
                    bool sinCard = buf == null && deb != null && ChallengeCards.IsSin(deb.kind);
                    string dName = deb != null ? ChallengeCards.Name(deb) : "";
                    string dEff = deb != null ? ChallengeCards.Effect(deb) : "";
                    string bName = buf != null ? ChallengeCards.Name(buf) : "";
                    string bEff = buf != null ? ChallengeCards.Effect(buf) : "";
                    string title = sinCard ? dName : (!string.IsNullOrEmpty(dName) ? dName + "の試練" : "試練 TIER " + rom);
                    cards.Add(new CardEntry
                    {
                        tier = sinCard ? 4 : Mathf.Clamp(curTier, 1, 4),
                        isSin = sinCard,
                        roman = sinCard ? "IV" : rom,
                        title = title,
                        debTitle = dName,
                        debEffect = dEff,
                        bufTitle = bName,
                        bufEffect = bEff,
                        flavor = sinCard ? FirstLine(ChallengeCards.Flavor(deb)) : null,
                    });
                }
            }
            if (cards.Count > 0) _sel = Mathf.Clamp(_sel, 0, cards.Count - 1);
        }

        private static string FirstLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            int nl = s.IndexOf('\n');
            return (nl >= 0 ? s.Substring(0, nl) : s).Trim();
        }

        public bool Draw(KitPix p, RectInt area, int glintTick)
        {
            // 1) 半透明暗転背景（背後の航行マップを薄く残す）＋ 大罪時は深紅ビネット
            p.Rect(0, 0, p.w, p.h, isSin ? new Color32(14, 6, 10, 214) : new Color32(8, 10, 12, 202));
            if (isSin)
            {
                BlendRect(p, 0, 0, p.w, 16, new Color32(90, 12, 18, 42));
                BlendRect(p, 0, 0, p.w, 10, new Color32(90, 12, 18, 56));
                BlendRect(p, 0, 0, p.w, 5, new Color32(90, 12, 18, 76));
                BlendRect(p, 0, p.h - 16, p.w, 16, new Color32(90, 12, 18, 42));
                BlendRect(p, 0, p.h - 10, p.w, 10, new Color32(90, 12, 18, 56));
                BlendRect(p, 0, p.h - 5, p.w, 5, new Color32(90, 12, 18, 76));
            }

            // 2) 上部 K5b ヘッダー帯 (y=10..34)
            var hdrBody = isSin ? new Color32(30, 16, 20, 255) : new Color32(26, 28, 28, 255);
            var hdrRim = isSin ? new Color32(186, 62, 68, 255) : new Color32(164, 144, 102, 255);
            p.DrawK5bFrame(18, 10, 444, 24, hdrBody, hdrRim, shadow: true);

            string hdrTitle = isSin ? "大罪をひとつ背負う" : "試練をひとつ選ぶ";
            Game2DJpFont.Draw(p, hdrTitle, 28, 16, isSin ? new Color32(252, 124, 114, 255) : new Color32(244, 226, 178, 255));

            string rom = Game2DModal.ChallengeRomanOf(Mathf.Clamp(tier, 1, 4));
            string hdrSub = (isSin ? "七つの大罪" : "Tier " + rom)
                          + (remainingCount > 1 ? "   残り " + remainingCount : "")
                          + (!string.IsNullOrEmpty(runInfo) ? "   " + runInfo : "");
            int sw = Game2DJpFont.Width(hdrSub);
            Game2DJpFont.Draw(p, hdrSub, 452 - sw, 16, CHdrSub);

            // 3) 説明サブ行
            string subNote = isSin ? "裏の恩恵は無い。 5 層の間、 背負った罪が効き続ける。" : "選んだ札のデバフとバフを、 両方受ける。";
            Game2DJpFont.Draw(p, subNote, (p.w - Game2DJpFont.Width(subNote)) / 2, 39, isSin ? CSinSub : CSub);

            // 4) 中央並列カード (通常 2 枚・1〜3 枚でも中央揃え)
            _cardRects.Clear();
            int n = cards.Count;
            if (n > 0)
            {
                int cw = n <= 2 ? CardW : Mathf.Min(CardW, (444 - (n - 1) * 12) / n);
                int gap = n <= 2 ? CardGap : 12;
                int totalW = n * cw + (n - 1) * gap;
                int x0 = (p.w - totalW) / 2;
                float pulse = isSin ? (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 4.5f)) : 0f;

                for (int i = 0; i < n; i++)
                {
                    int cx = x0 + i * (cw + gap);
                    bool selected = i == _sel;
                    bool hovered = i == _hoverCard;
                    int cy = CardY - (selected ? 4 : hovered ? 2 : 0);
                    _cardRects.Add(new RectInt(cx, cy, cw, CardH));
                    DrawCard(p, cards[i], cx, cy, cw, CardH, selected, hovered, i == adviceIndex, pulse);
                }
            }

            // 5) 下部主ボタン ([受ける] / [背負う]) + 操作ヒント (LcdSafeArea y<=259 内)
            int bx = (p.w - BtnW) / 2;
            _confirmRect = new RectInt(bx, BtnY, BtnW, BtnH);
            Color32 btnBody = isSin
                ? (_hoverBtn ? new Color32(102, 32, 36, 255) : new Color32(76, 26, 28, 255))
                : (_hoverBtn ? new Color32(88, 68, 32, 255) : new Color32(66, 52, 26, 255));
            Color32 btnRim = isSin
                ? (_hoverBtn ? new Color32(255, 132, 124, 255) : new Color32(242, 92, 88, 255))
                : (_hoverBtn ? new Color32(255, 224, 128, 255) : new Color32(240, 198, 92, 255));
            p.DrawK5bFrame(bx, BtnY, BtnW, BtnH, btnBody, btnRim, shadow: true);
            string bLbl = isSin ? "背負う" : "受ける";
            Game2DJpFont.Draw(p, bLbl, bx + (BtnW - Game2DJpFont.Width(bLbl)) / 2, BtnY + (BtnH - Game2DJpFont.Cell + 1) / 2, CWhite);

            string hint = "← → 選択 / Enter 決定";
            Game2DJpFont.Draw(p, hint, 22, BtnY + 5, CHint);

            // 大罪時は深紅脈動のため毎フレーム更新要求
            return isSin;
        }

        private static void DrawCard(KitPix p, CardEntry c, int x, int y, int w, int h,
            bool selected, bool hovered, bool advised, float pulse)
        {
            var th = ThemeFor(c.tier, c.isSin);
            bool hi = selected || hovered;

            // 外側ステップ後光 (選択中) または落下影
            if (selected)
            {
                float pm = c.isSin ? (0.80f + 0.35f * pulse) : 1f;
                BlendRect(p, x - 4, y - 4, w + 8, h + 8, WithAlpha(th.glow, (int)(28 * pm)));
                BlendRect(p, x - 3, y - 3, w + 6, h + 6, WithAlpha(th.glow, (int)(44 * pm)));
                BlendRect(p, x - 2, y - 2, w + 4, h + 4, WithAlpha(th.glow, (int)(66 * pm)));
                BlendRect(p, x - 1, y - 1, w + 2, h + 2, WithAlpha(th.glow, (int)(96 * pm)));
            }
            else
            {
                BlendRect(p, x + 2, y + 3, w, h, new Color32(8, 8, 10, 140));
            }

            var body = selected ? th.bodySel : th.bodyUnsel;
            var rim = selected ? th.rimSel : (hovered ? Lerp(th.rimUnsel, th.rimSel, 0.55f) : th.rimUnsel);
            p.DrawK5bFrame(x, y, w, h, body, rim, shadow: false);

            // 内側タロット額縁ライン
            var innerC = selected ? th.mid : new Color32(54, 52, 50, 255);
            p.Rect(x + 5, y + 5, w - 10, 1, innerC);
            p.Rect(x + 5, y + h - 6, w - 10, 1, innerC);
            p.Rect(x + 5, y + 5, 1, h - 10, innerC);
            p.Rect(x + w - 6, y + 5, 1, h - 10, innerC);

            // 上部ヘッダー帯
            BlendRect(p, x + 6, y + 6, w - 12, 46, WithAlpha(th.crestFill, 145));

            // ULTRA 助言バッジ (有効時のみ右上)
            if (advised)
            {
                const string adv = "ULTRA";
                int aw = Game2DJpFont.Width(adv);
                Game2DJpFont.Draw(p, adv, x + w - 10 - aw, y + 8, CAdvice);
            }

            // Tier ダイヤ紋章 (I..IV)
            var crestHi = hi ? (c.isSin ? Lerp(th.hi, CWhite, pulse * 0.25f) : th.hi) : th.rimUnsel;
            DrawDiamondCrest(p, x + w / 2, y + 25, 11, c.tier, crestHi, th.mid, th.crestFill, c.roman);

            // カードタイトル (大罪名または試練名)
            string titleClip = Game2DJpFont.Clip(c.title ?? "", w - 20);
            Game2DJpFont.Draw(p, titleClip, x + (w - Game2DJpFont.Width(titleClip)) / 2, y + 39,
                selected ? new Color32(250, 238, 214, 255) : new Color32(190, 184, 172, 255));

            DrawOrnateDivider(p, x + 10, x + w - 10, y + 53, innerC, selected ? th.hi : th.mid);

            // 上室: − 試練 / − 大罪の制約 (赤枠・大罪は長文の機械制約が切れないよう 3 行枠を確保)
            int debY = y + 57;
            int debH = c.isSin ? 60 : 48;
            BlendRect(p, x + 9, debY, w - 18, debH, new Color32(62, 20, 24, 165));
            p.Rect(x + 9, debY, 2, debH, CDebStripe);
            Game2DJpFont.Draw(p, c.isSin ? "− 大罪の制約" : "− 試練", x + 15, debY + 3, CDebLabel);
            string debBody = string.IsNullOrEmpty(c.debEffect) ? (c.debTitle ?? "") : c.debEffect;
            var dLines = Game2DJpFont.Lines(debBody, w - 26);
            int dMax = c.isSin ? 3 : 2;
            int dStep = c.isSin ? 13 : 14;
            for (int k = 0; k < dLines.Count && k < dMax; k++)
            {
                string ln = (k == dMax - 1 && dLines.Count > dMax) ? Game2DJpFont.Clip(dLines[k] + "…", w - 26) : dLines[k];
                Game2DJpFont.Draw(p, ln, x + 15, debY + 17 + k * dStep, selected ? CDebTextSel : CDebTextDim);
            }

            // 中央仕切り
            int midY = debY + debH + (c.isSin ? 4 : 6);
            DrawOrnateDivider(p, x + 14, x + w - 14, midY, new Color32(68, 62, 56, 255),
                c.isSin ? new Color32(152, 44, 52, 255) : new Color32(124, 112, 92, 255));

            // 下室: + 恩恵 (緑枠) または 大罪フレーバー
            int botY = midY + (c.isSin ? 4 : 6);
            int botH = (y + h - 8) - botY;
            if (!c.isSin && (!string.IsNullOrEmpty(c.bufEffect) || !string.IsNullOrEmpty(c.bufTitle)))
            {
                BlendRect(p, x + 9, botY, w - 18, botH, new Color32(20, 48, 32, 160));
                p.Rect(x + 9, botY, 2, botH, CBufStripe);
                string bufHdr = string.IsNullOrEmpty(c.bufTitle) ? "+ 恩恵" : "+ " + Game2DJpFont.Clip(c.bufTitle, w - 36);
                Game2DJpFont.Draw(p, bufHdr, x + 15, botY + 3, CBufLabel);
                string bufBody = string.IsNullOrEmpty(c.bufEffect) ? (c.bufTitle ?? "") : c.bufEffect;
                var bLines = Game2DJpFont.Lines(bufBody, w - 26);
                for (int k = 0; k < bLines.Count && k < 2; k++)
                {
                    string ln = (k == 1 && bLines.Count > 2) ? Game2DJpFont.Clip(bLines[k] + "…", w - 26) : bLines[k];
                    Game2DJpFont.Draw(p, ln, x + 15, botY + 18 + k * 14, selected ? CBufTextSel : CBufTextDim);
                }
            }
            else
            {
                BlendRect(p, x + 9, botY, w - 18, botH, new Color32(24, 14, 18, 180));
                Game2DJpFont.Draw(p, "恩恵なし（永続）", x + 15, botY + 2, CSinNoBuf);
                var sLines = Game2DJpFont.Lines(c.flavor ?? "", w - 26);
                for (int k = 0; k < sLines.Count && k < 2; k++)
                {
                    string ln = (k == 1 && sLines.Count > 2) ? Game2DJpFont.Clip(sLines[k] + "…", w - 26) : sLines[k];
                    Game2DJpFont.Draw(p, ln, x + 15, botY + 15 + k * 13, CSinFlavor);
                }
            }
        }

        private static void DrawDiamondCrest(KitPix p, int cx, int cy, int r, int tierCount,
            Color32 hiCol, Color32 midCol, Color32 fillCol, string roman)
        {
            for (int dy = -r - 1; dy <= r + 1; dy++)
                for (int dx = -r - 1; dx <= r + 1; dx++)
                {
                    int md = Mathf.Abs(dx) + Mathf.Abs(dy);
                    if (md > r + 1) continue;
                    Color32 col = md == r + 1 ? CEdge : md == r ? hiCol : md == r - 1 ? midCol : fillCol;
                    p.Set(cx + dx, cy + dy, col);
                }
            int pips = Mathf.Clamp(tierCount, 1, 4);
            int pw = pips * 4 - 2;
            for (int k = 0; k < pips; k++) p.Rect(cx - pw / 2 + k * 4, cy - r - 5, 2, 2, hiCol);
            int rw = Game2DJpFont.Width(roman);
            Game2DJpFont.Draw(p, roman, cx - rw / 2 + 1, cy - 6, hiCol);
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
            int hvCard = -1;
            bool hvBtn = false;
            if (inside)
            {
                for (int i = 0; i < _cardRects.Count; i++)
                    if (Hit(local, _cardRects[i])) { hvCard = i; break; }
                if (hvCard < 0 && _confirmRect.width > 0 && Hit(local, _confirmRect)) hvBtn = true;
            }
            bool dirty = hvCard != _hoverCard || hvBtn != _hoverBtn;
            if (dirty && (hvCard >= 0 || hvBtn)) Game2DSfx.Play("ui_hover", 0.7f);
            _hoverCard = hvCard;
            _hoverBtn = hvBtn;

            if (click && cards.Count > 0)
            {
                if (hvCard >= 0 && hvCard < cards.Count)
                {
                    if (_sel == hvCard)
                    {
                        Game2DSfx.Play("ui_confirm");
                        onPick?.Invoke(_sel);
                    }
                    else
                    {
                        _sel = hvCard;
                        Game2DSfx.Play("ui_click");
                    }
                    return true;
                }
                if (hvBtn)
                {
                    Game2DSfx.Play("ui_confirm");
                    onPick?.Invoke(Mathf.Clamp(_sel, 0, cards.Count - 1));
                    return true;
                }
            }
            return dirty;
        }

        public bool Keys()
        {
            if (cards.Count == 0) return false;
            if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A))
            {
                _sel = (_sel - 1 + cards.Count) % cards.Count;
                Game2DSfx.Play("ui_click");
                return true;
            }
            if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D))
            {
                _sel = (_sel + 1) % cards.Count;
                Game2DSfx.Play("ui_click");
                return true;
            }
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space))
            {
                GameManager.ScreenUsedSpaceFrame = Time.frameCount;
                Game2DSfx.Play("ui_confirm");
                onPick?.Invoke(Mathf.Clamp(_sel, 0, cards.Count - 1));
                return true;
            }
            return isSin && Time.frameCount % 4 == 0;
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
