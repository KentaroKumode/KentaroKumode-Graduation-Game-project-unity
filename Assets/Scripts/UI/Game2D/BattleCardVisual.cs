using CombatSystem;
using UI.Game2D.Battle;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 実戦闘手札（72×68・<see cref="BattleLcdLayout"/>）の共有描画ヘルパー。
    /// 戦闘画面（<see cref="Game2DBattleLcd"/>・<see cref="BattleCanvas"/>）と
    /// 山札一覧・除去・強化画面（<see cref="TerminalDeckView"/>・<see cref="KitPix"/>）が
    /// 100% 同一のカード枠・レア金装飾・62×36 絵窓・案B 改クランプ挿し口・新特性バッジを描画する。
    /// </summary>
    public static class BattleCardVisual
    {
        public readonly struct CardPal
        {
            public readonly Color32 deep, band, bandMid, body, mid, hi;
            public CardPal(Color32 deep, Color32 band, Color32 bandMid, Color32 body, Color32 mid, Color32 hi)
            { this.deep = deep; this.band = band; this.bandMid = bandMid; this.body = body; this.mid = mid; this.hi = hi; }
        }

        // sheet.png 準拠の渋色メタル 3 種別パレット (Game2DBattleLcd と完全一致)
        public static readonly CardPal CardPalAttack = new CardPal(
            new Color32(30, 10, 10, 255), new Color32(54, 19, 19, 255), new Color32(76, 28, 25, 255),
            new Color32(104, 36, 30, 255), new Color32(146, 66, 58, 255), new Color32(198, 122, 114, 255));
        public static readonly CardPal CardPalBlock = new CardPal(
            new Color32(11, 18, 34, 255), new Color32(22, 36, 58, 255), new Color32(33, 52, 82, 255),
            new Color32(46, 72, 104, 255), new Color32(72, 104, 138, 255), new Color32(125, 168, 197, 255));
        public static readonly CardPal CardPalSupport = new CardPal(
            new Color32(12, 32, 15, 255), new Color32(23, 54, 27, 255), new Color32(34, 76, 40, 255),
            new Color32(46, 94, 54, 255), new Color32(75, 138, 84, 255), new Color32(129, 197, 138, 255));

        public static readonly Color32
            Bone         = new Color32(242, 236, 216, 255),
            Gold2        = new Color32(255, 232, 160, 255),
            DimC         = new Color32(150, 140, 128, 255),
            Edge         = new Color32(10, 8, 10, 255),
            ArtBg        = new Color32(20, 17, 19, 255),
            RareGoldDk   = new Color32(96, 66, 22, 255),
            RareGoldMd   = new Color32(176, 132, 50, 255),
            RareGoldHi   = new Color32(232, 194, 108, 255),
            RareGoldGl   = new Color32(255, 244, 196, 255),
            RareTitleCol = new Color32(250, 238, 198, 255),
            WellFloor    = new Color32(24, 19, 21, 255),
            WellSh1      = new Color32(9, 7, 9, 255),
            WellSh2      = new Color32(16, 13, 15, 255),
            WellGroove   = new Color32(36, 29, 32, 255),
            UpGreen      = new Color32(114, 246, 134, 255),
            UpGreenHi    = new Color32(202, 254, 208, 255),
            UpGreenDk    = new Color32(38, 106, 52, 255);

        private static readonly string[] RareCrownRows =
        {
            ".......E.......",
            "....EE.G.EE....",
            "..EEMGMHMGMEE..",
            ".EMHGHHHHGHME..",
            "..EEDMDMDMDEE..",
        };

        /// <summary><see cref="KitPix"/> と <see cref="BattleCanvas"/> の双方へ 0 アロケーションで打てる描画先抽象。</summary>
        public readonly struct Surface
        {
            private readonly KitPix _pix;
            private readonly BattleCanvas _canvas;
            private readonly float _dark;
            private readonly bool _allowRim2;

            public Surface(KitPix pix)
            {
                _pix = pix;
                _canvas = null;
                _dark = 1f;
                _allowRim2 = false;
            }

            public Surface(BattleCanvas canvas, float dark)
            {
                _pix = null;
                _canvas = canvas;
                _dark = dark;
                _allowRim2 = true;
            }

            private Col ToCol(Color32 c)
                => _dark >= 0.999f ? new Col(c.r, c.g, c.b) : new Col(c.r * _dark, c.g * _dark, c.b * _dark);

            public void Px(int x, int y, Color32 c)
            {
                if (_pix != null) _pix.Set(x, y, c);
                else if (_canvas != null) _canvas.Put(x, y, ToCol(c));
            }

            public void Blend(int x, int y, Color32 c, float a)
            {
                if (a <= 0.004f) return;
                if (_pix != null)
                {
                    if (x < 0 || y < 0 || x >= _pix.w || y >= _pix.h) return;
                    int idx = (_pix.h - 1 - y) * _pix.w + x;
                    var d = _pix.px[idx];
                    int sa = Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255);
                    if (d.a == 0)
                    {
                        _pix.px[idx] = new Color32(c.r, c.g, c.b, (byte)sa);
                        return;
                    }
                    byte na = (byte)Mathf.Min(255, d.a + (sa * (255 - d.a)) / 255);
                    _pix.px[idx] = new Color32(
                        (byte)(d.r + (c.r - d.r) * a),
                        (byte)(d.g + (c.g - d.g) * a),
                        (byte)(d.b + (c.b - d.b) * a),
                        na);
                    return;
                }
                if (_canvas != null) _canvas.Put(x, y, ToCol(c), a);
            }

            public void Rect(int x, int y, int rw, int rh, Color32 c)
            {
                if (rw <= 0 || rh <= 0) return;
                if (_pix != null) _pix.Rect(x, y, rw, rh, c);
                else if (_canvas != null) _canvas.Rect(x, y, rw, rh, ToCol(c));
            }

            public void RectAlpha(int x, int y, int rw, int rh, Color32 c, float a)
            {
                if (rw <= 0 || rh <= 0 || a <= 0.004f) return;
                if (_pix != null)
                {
                    for (int j = 0; j < rh; j++)
                        for (int i = 0; i < rw; i++)
                            Blend(x + i, y + j, c, a);
                    return;
                }
                if (_canvas != null) _canvas.Rect(x, y, rw, rh, ToCol(c), a);
            }

            public void Txt(string text, int x, int y, Color32 col, bool edge)
            {
                if (string.IsNullOrEmpty(text)) return;
                var surf = this;
                if (edge)
                {
                    int rad = (_allowRim2 && BattleReadability.Outline) ? 2 : 1;
                    Game2DJpFont.Draw((px, py) =>
                    {
                        for (int dy = -rad; dy <= rad; dy++)
                            for (int dx = -rad; dx <= rad; dx++)
                                if (rad == 1 || BattleReadability.InRim2(dx, dy))
                                    surf.Px(px + dx, py + dy, Edge);
                    }, text, x, y);
                }
                Game2DJpFont.Draw((px, py) => surf.Px(px, py, col), text, x, y);
            }

            public void TxtC(string text, int cx, int y, Color32 col, bool edge)
                => Txt(text, cx - Game2DJpFont.Width(text) / 2, y, col, edge);

            public void StampArray(Color32[] img, int w, int h, int x, int y, float bright, bool bottomUp)
            {
                if (img == null) return;
                for (int j = 0; j < h; j++)
                {
                    int row = (bottomUp ? h - 1 - j : j) * w;
                    for (int i = 0; i < w; i++)
                    {
                        var c = img[row + i];
                        if (c.a < 128) continue;
                        Px(x + i, y + j, ScaleRgb(c, bright));
                    }
                }
            }

            public void StampKitSrc(KitSrc src, int x, int y, float bright = 1f)
            {
                if (src == null || src.px == null) return;
                for (int j = 0; j < src.h; j++)
                {
                    int row = j * src.w;
                    for (int i = 0; i < src.w; i++)
                    {
                        var c = src.px[row + i];
                        if (c.a < 8) continue;
                        var sc = ScaleRgb(c, bright);
                        if (c.a >= 250) Px(x + i, y + j, sc);
                        else Blend(x + i, y + j, sc, c.a / 255f);
                    }
                }
            }
        }

        public static CardPal KindCardPal(TerminalKind kind)
            => kind == TerminalKind.Attack ? CardPalAttack
             : kind == TerminalKind.Block ? CardPalBlock
             : CardPalSupport;

        public static Color32 ScaleCol(Color32 c, float m)
            => new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt(c.r * m), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(c.g * m), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(c.b * m), 0, 255), 255);

        public static Color32 ScaleRgb(Color32 c, float k)
            => k == 1f ? c : new Color32(
                (byte)Mathf.Min(255, c.r * k),
                (byte)Mathf.Min(255, c.g * k),
                (byte)Mathf.Min(255, c.b * k), 255);

        /// <summary>差し込み口に表示する純粋なダイス目制限の短縮表記。状況効果条件 (前T被弾・予告等) はソケットには出さない。</summary>
        public static string SocketCondShort(TerminalCond cond)
        {
            switch (cond)
            {
                case TerminalCond.AtMost3: return "3-";
                case TerminalCond.AtMost4: return "4-";
                case TerminalCond.AtLeast4: return "4+";
                case TerminalCond.AtLeast5: return "5+";
                case TerminalCond.AtLeast6: return "6";
                case TerminalCond.Even: return "偶";
                case TerminalCond.Odd: return "奇";
                case TerminalCond.SameElsewhere: return "同";
                case TerminalCond.PairSame: return "揃";
                default: return null;
            }
        }

        /// <summary>72×68 重厚メタルカード枠 (案1 コンパクト充実ボトム + sheet.png 渋色パレット + 立体銘板タイトル帯 + レア金装飾 + 落ち影)。</summary>
        public static void DrawCardFrame(
            in Surface s,
            RectInt r,
            CardPal pal,
            bool rare,
            int capacity,
            bool dim,
            bool stopped,
            bool isFocus,
            Color32? outerHighlight,
            string name,
            Color32 nameCol,
            bool castLeftShadow,
            bool castDropShadow = false)
        {
            float mul = stopped ? 0.48f : dim ? 0.62f : 1f;
            var deep = ScaleCol(pal.deep, mul);
            var band = ScaleCol(pal.band, mul);
            var bandMid = ScaleCol(pal.bandMid, mul);
            var body = ScaleCol(pal.body, mul);
            var mid = ScaleCol(pal.mid, mul);
            var hi = ScaleCol(pal.hi, mul);
            if (isFocus && !stopped && !dim)
            {
                hi = Game2DTerminalLook.Mix(hi, Bone, 0.30f);
                mid = Game2DTerminalLook.Mix(mid, Bone, 0.16f);
            }
            float gMul = stopped ? 0.52f : dim ? 0.65f : 1f;
            var gDk = ScaleCol(RareGoldDk, gMul);
            var gMd = ScaleCol(RareGoldMd, gMul);
            var gHi = ScaleCol(RareGoldHi, gMul);
            var gGl = ScaleCol(RareGoldGl, gMul);

            int x = r.x, y = r.y, w = r.width, h = r.height;
            // 0) 重なり用・接地用の柔らかい落ち影
            if (castLeftShadow)
            {
                s.RectAlpha(x - 3, y + 2, 3, h - 1, new Color32(6, 4, 8, 255), 0.52f);
                s.RectAlpha(x - 1, y + 1, 1, h, new Color32(6, 4, 8, 255), 0.76f);
                if (isFocus)
                {
                    s.RectAlpha(x - 4, y + 4, 4, h, new Color32(6, 4, 8, 255), 0.60f);
                    s.RectAlpha(x + w, y + 4, 3, h, new Color32(6, 4, 8, 255), 0.48f);
                }
            }
            else if (castDropShadow)
            {
                if (isFocus)
                {
                    s.RectAlpha(x - 3, y + 4, 3, h, new Color32(6, 4, 8, 255), 0.56f);
                    s.RectAlpha(x + w, y + 4, 3, h, new Color32(6, 4, 8, 255), 0.48f);
                    s.RectAlpha(x + 1, y + h + 1, w, 3, new Color32(6, 4, 8, 255), 0.55f);
                }
                else
                {
                    s.RectAlpha(x + 2, y + h + 1, w - 1, 2, new Color32(5, 4, 8, 255), 0.48f);
                    s.RectAlpha(x + w + 1, y + 2, 2, h, new Color32(5, 4, 8, 255), 0.40f);
                }
            }

            // 1) 外周輪郭 (ホバー／候補／強化後ハイライト時はレア金冠より先に描き冠が欠けないようにする)
            var rimCol = outerHighlight ?? Edge;
            s.Rect(x + 1, y - 1, w - 2, h + 2, rimCol);
            s.Rect(x - 1, y + 1, w + 2, h - 2, rimCol);
            if (outerHighlight.HasValue)
            {
                s.Rect(x + 1, y - 2, w - 2, 1, Edge);
                s.Rect(x + 1, y + h + 1, w - 2, 1, Edge);
                s.Rect(x - 2, y + 1, 1, h - 2, Edge);
                s.Rect(x + w + 1, y + 1, 1, h - 2, Edge);
            }
            s.Rect(x, y, w, h, Edge);

            // 2) 重厚な種別メタル本体 (四隅 1px 面取り)
            s.Rect(x + 2, y, w - 4, h, body);
            s.Rect(x, y + 2, w, h - 4, body);
            s.Rect(x + 1, y + 1, w - 2, h - 2, body);

            // 3) 外周ベベル (上/左にハイライト、右/下に深い影)
            s.Rect(x + 2, y, w - 4, 1, hi);
            s.Rect(x + 2, y + 1, w - 4, 1, mid);
            s.Rect(x, y + 2, 1, h - 4, mid);
            s.Rect(x + 1, y + 2, 1, h - 4, body);
            s.Rect(x + w - 1, y + 2, 1, h - 4, deep);
            s.Rect(x + w - 2, y + 2, 1, h - 4, band);
            s.Rect(x + 2, y + h - 1, w - 4, 1, deep);
            s.Rect(x + 2, y + h - 2, w - 4, 1, band);

            // 左右柱の縦彫り溝＋リベット
            s.Rect(x + 2, y + 18, 1, h - 22, deep);
            s.Rect(x + w - 3, y + 18, 1, h - 22, deep);
            s.Px(x + 2, y + 22, rare ? gHi : hi); s.Px(x + w - 3, y + 22, rare ? gMd : mid);
            s.Px(x + 2, y + 35, rare ? gHi : hi); s.Px(x + w - 3, y + 35, rare ? gMd : mid);
            s.Px(x + 2, y + 48, rare ? gHi : hi); s.Px(x + w - 3, y + 48, rare ? gMd : mid);

            // 4) 立体銘板タイトル帯 (x+3..w-4, y+3..y+15)
            var bandDk = Game2DTerminalLook.Mix(band, deep, 0.45f);
            var bandSheen = Game2DTerminalLook.Mix(bandMid, mid, 0.28f);
            var bandBotCatch = Game2DTerminalLook.Mix(body, rare ? gMd : mid, rare ? 0.35f : 0.20f);
            s.Rect(x + 3, y + 2, w - 6, 1, deep);
            s.Rect(x + 3, y + 3, w - 6, 13, band);
            s.Rect(x + 3, y + 3, w - 6, 1, deep);
            s.Rect(x + 4, y + 4, w - 8, 1, bandDk);
            s.Rect(x + 9, y + 5, w - 18, 8, bandMid);
            s.Rect(x + 12, y + 5, w - 24, 1, bandSheen);
            s.Rect(x + 14, y + 7, w - 28, 4, Game2DTerminalLook.Mix(bandMid, bandSheen, 0.30f));
            s.Rect(x + 4, y + 13, w - 8, 1, bandDk);
            s.Rect(x + 4, y + 14, w - 8, 1, bandBotCatch);
            s.Rect(x + 3, y + 15, w - 6, 1, deep);
            s.Rect(x + 3, y + 3, 1, 13, deep);
            s.Rect(x + w - 4, y + 3, 1, 13, deep);
            s.Rect(x + 4, y + 5, 1, 8, bandDk);
            s.Rect(x + w - 5, y + 5, 1, 8, bandDk);
            string clippedName = Game2DJpFont.Clip(name ?? "", w - 10);
            if (Game2DJpFont.Width(clippedName) <= w - 20)
            {
                if (rare)
                {
                    s.Px(x + 6, y + 8, gHi); s.Px(x + 6, y + 9, gMd); s.Px(x + 5, y + 8, gDk); s.Px(x + 7, y + 8, gGl);
                    s.Px(x + w - 7, y + 8, gHi); s.Px(x + w - 7, y + 9, gMd); s.Px(x + w - 8, y + 8, gGl); s.Px(x + w - 6, y + 8, gDk);
                }
                else
                {
                    s.Px(x + 6, y + 8, hi); s.Px(x + 6, y + 9, deep);
                    s.Px(x + w - 7, y + 8, mid); s.Px(x + w - 7, y + 9, deep);
                }
            }

            // 名前帯と絵窓の区切りモールディング
            s.Rect(x + 2, y + 16, w - 4, 1, rare ? gMd : mid);
            s.Rect(x + 4, y + 17, w - 8, 1, Edge);

            // 5) 絵窓 (62×36)
            s.Rect(x + BattleLcdLayout.ArtX - 1, y + BattleLcdLayout.ArtY - 1, BattleLcdLayout.ArtW + 2, BattleLcdLayout.ArtH + 2, Edge);
            s.Rect(x + BattleLcdLayout.ArtX, y + BattleLcdLayout.ArtY, BattleLcdLayout.ArtW, BattleLcdLayout.ArtH, ArtBg);

            // 6) 下部充実メタル底板 (1口/2口両対応の留め具装飾)
            s.Rect(x + 4, y + 55, w - 8, 1, rare ? gMd : mid);
            s.Rect(x + 4, y + 56, w - 8, 10, body);
            s.Rect(x + 5, y + 57, w - 10, 1, rare ? gHi : hi);
            s.Rect(x + 5, y + 58, w - 10, 6, Game2DTerminalLook.Mix(body, mid, 0.35f));
            s.Rect(x + 5, y + 64, w - 10, 1, deep);
            s.Rect(x + 4, y + 65, w - 8, 1, band);
            if (capacity <= 1)
            {
                for (int fi = 0; fi < 2; fi++)
                {
                    int fx0 = fi == 0 ? x + 7 : x + w - 21;
                    s.Rect(fx0, y + 59, 14, 4, band);
                    s.Rect(fx0, y + 59, 14, 1, deep);
                    s.Rect(fx0, y + 62, 14, 1, rare ? gMd : mid);
                    s.Px(fx0 + 2, y + 60, rare ? gHi : hi);
                    s.Px(fx0 + 11, y + 60, rare ? gHi : hi);
                    if (rare)
                    {
                        s.Rect(fx0 + 5, y + 60, 4, 2, gMd);
                        s.Px(fx0 + 6, y + 60, gGl); s.Px(fx0 + 7, y + 60, gHi);
                    }
                }
            }
            else
            {
                for (int fi = 0; fi < 2; fi++)
                {
                    int fx0 = fi == 0 ? x + 5 : x + w - 10;
                    s.Rect(fx0, y + 59, 5, 4, band);
                    s.Rect(fx0, y + 59, 5, 1, deep);
                    s.Rect(fx0, y + 62, 5, 1, rare ? gMd : mid);
                    s.Px(fx0 + 2, y + 60, rare ? gGl : hi);
                    s.Px(fx0 + 2, y + 61, rare ? gMd : mid);
                    s.Px(fx0 + 1, y + 60, rare ? gHi : mid);
                    s.Px(fx0 + 3, y + 60, rare ? gHi : mid);
                }
                int bx = x + w / 2 - 1;
                s.Rect(bx, y + 59, 2, 4, band);
                s.Px(bx, y + 60, rare ? gGl : hi); s.Px(bx + 1, y + 60, rare ? gHi : mid);
                s.Px(bx, y + 61, rare ? gMd : deep); s.Px(bx + 1, y + 61, rare ? gDk : deep);
            }

            // 7) 四隅金具 & レア金冠装飾
            if (rare)
            {
                DrawRareGoldOrnaments(s, x, y, w, h, gDk, gMd, gHi, gGl);
            }
            else
            {
                s.Px(x + 1, y + 1, hi); s.Px(x + 2, y + 1, mid); s.Px(x + 1, y + 2, mid);
                s.Px(x + w - 2, y + 1, mid); s.Px(x + w - 3, y + 1, body); s.Px(x + w - 2, y + 2, body);
                s.Px(x + 1, y + h - 2, mid); s.Px(x + w - 2, y + h - 2, deep);
            }

            // 8) カード名 (立体銘板の中央へ 1×1 ビットマップ字)
            s.TxtC(clippedName, x + w / 2, y + 3, nameCol, false);
        }

        public static void DrawRareGoldOrnaments(in Surface s, int x, int y, int w, int h, Color32 gDk, Color32 gMd, Color32 gHi, Color32 gGl)
        {
            // 左上金金具
            s.Px(x + 1, y, gHi); s.Px(x + 2, y, gHi); s.Px(x + 3, y, gHi); s.Px(x + 4, y, gMd); s.Px(x + 5, y, gDk);
            s.Px(x, y + 1, gHi); s.Px(x + 1, y + 1, gGl); s.Px(x + 2, y + 1, gHi); s.Px(x + 3, y + 1, gDk);
            s.Px(x, y + 2, gHi); s.Px(x + 1, y + 2, gHi); s.Px(x + 2, y + 2, gDk);
            s.Px(x, y + 3, gMd); s.Px(x + 1, y + 3, gDk); s.Px(x, y + 4, gDk);
            // 右上金金具
            s.Px(x + w - 2, y, gHi); s.Px(x + w - 3, y, gHi); s.Px(x + w - 4, y, gMd); s.Px(x + w - 5, y, gMd); s.Px(x + w - 6, y, gDk);
            s.Px(x + w - 1, y + 1, gMd); s.Px(x + w - 2, y + 1, gHi); s.Px(x + w - 3, y + 1, gMd); s.Px(x + w - 4, y + 1, gDk);
            s.Px(x + w - 1, y + 2, gMd); s.Px(x + w - 2, y + 2, gMd); s.Px(x + w - 3, y + 2, gDk);
            s.Px(x + w - 1, y + 3, gDk); s.Px(x + w - 2, y + 3, gDk); s.Px(x + w - 1, y + 4, gDk);
            // 左下金金具
            s.Px(x + 1, y + h - 1, gMd); s.Px(x + 2, y + h - 1, gMd); s.Px(x + 3, y + h - 1, gMd); s.Px(x + 4, y + h - 1, gDk);
            s.Px(x, y + h - 2, gHi); s.Px(x + 1, y + h - 2, gHi); s.Px(x + 2, y + h - 2, gDk);
            s.Px(x, y + h - 3, gMd); s.Px(x + 1, y + h - 3, gDk); s.Px(x, y + h - 4, gDk);
            // 右下金金具
            s.Px(x + w - 2, y + h - 1, gDk); s.Px(x + w - 3, y + h - 1, gMd); s.Px(x + w - 4, y + h - 1, gMd); s.Px(x + w - 5, y + h - 1, gDk);
            s.Px(x + w - 1, y + h - 2, gMd); s.Px(x + w - 2, y + h - 2, gMd); s.Px(x + w - 3, y + h - 2, gDk);
            s.Px(x + w - 1, y + h - 3, gDk); s.Px(x + w - 2, y + h - 3, gDk); s.Px(x + w - 1, y + h - 4, gDk);
            // 上辺の金ヘアライン
            s.Rect(x + 6, y, w - 12, 1, gMd);
            s.Px(x + 12, y, gHi); s.Px(x + w - 13, y, gHi);
            // 上端中央アンティーク金冠
            int cx = x + w / 2;
            for (int r = 0; r < RareCrownRows.Length; r++)
            {
                string row = RareCrownRows[r];
                int rx0 = cx - row.Length / 2;
                for (int i = 0; i < row.Length; i++)
                {
                    char ch = row[i];
                    if (ch == '.') continue;
                    Color32 cc = ch == 'E' ? Edge : ch == 'D' ? gDk : ch == 'M' ? gMd : ch == 'H' ? gHi : gGl;
                    s.Px(rx0 + i, y - 3 + r, cc);
                }
            }
        }

        /// <summary>62×36 実 CardArt を絵窓へ無拡縮 1:1 描画する (未配置時は種別略字フォールバック)。</summary>
        public static void DrawCardArt(in Surface s, RectInt r, TerminalDef d, bool dim, bool stopped)
        {
            if (d == null) return;
            var art = Game2DBattleLcd.CardArt(d.id);
            float k = stopped ? 0.45f : dim ? 0.55f : 1f;
            if (art != null)
                s.StampArray(art, BattleLcdLayout.ArtW, BattleLcdLayout.ArtH, r.x + BattleLcdLayout.ArtX, r.y + BattleLcdLayout.ArtY, k, bottomUp: true);
            else
                s.TxtC(Game2DTerminalLook.KindShort(d.kind), r.x + r.width / 2, r.y + BattleLcdLayout.ArtY + BattleLcdLayout.ArtH / 2 - 4, dim ? DimC : Bone, false);
        }

        /// <summary>案B 改: 四隅クランプ端子爪 + 左右の明るい金属レール接続 + 真の彫り込みくぼみ。</summary>
        public static void DrawStyleBSocket(
            in Surface s,
            RectInt sr,
            Color32 rimDk,
            Color32 rimMd,
            Color32 rimHi,
            Color32 rimGl,
            Color32 wellCatch,
            int pluggedVal,
            float dieBright,
            string condShort,
            Color32? condColOverride = null)
        {
            int sx = sr.x, sy = sr.y, sz = sr.width;
            // 外周黒縁
            s.Rect(sx - 1, sy - 1, sz + 2, sz + 2, Edge);
            // 上辺・下辺の彫り込み縁
            s.Rect(sx, sy, sz, 1, rimDk);
            s.Rect(sx, sy + sz - 1, sz, 1, rimHi);
            // 左辺・右辺の明るい金属レール
            s.Rect(sx, sy + 2, 1, sz - 4, rimHi);
            s.Rect(sx + sz - 1, sy + 2, 1, sz - 4, rimHi);
            s.Px(sx, sy + 3, rimGl); s.Px(sx, sy + sz - 4, rimMd);
            s.Px(sx + sz - 1, sy + 3, rimGl); s.Px(sx + sz - 1, sy + sz - 4, rimMd);
            // 左右中央の端子接点ラグ (sy+8..sy+11)
            s.Rect(sx - 1, sy + 8, 2, 4, rimHi);
            s.Px(sx - 1, sy + 9, rimGl); s.Px(sx, sy + 9, rimGl); s.Px(sx - 1, sy + 10, rimMd);
            s.Rect(sx + sz - 1, sy + 8, 2, 4, rimHi);
            s.Px(sx + sz, sy + 9, rimGl); s.Px(sx + sz - 1, sy + 9, rimGl); s.Px(sx + sz, sy + 10, rimMd);

            // 内側くぼみ (18×18)
            int ix = sx + 1, iy = sy + 1, iw = sz - 2, ih = sz - 2;
            s.Rect(ix, iy, iw, ih, WellFloor);
            s.Rect(ix, iy, iw, 1, WellSh1);
            s.Rect(ix, iy + 1, iw, 1, WellSh2);
            s.Rect(ix, iy, 1, ih, WellSh1);
            s.Rect(ix + 2, iy + ih - 1, iw - 2, 1, wellCatch);
            s.Rect(ix + iw - 1, iy + 2, 1, ih - 2, ScaleCol(wellCatch, 0.85f));

            if (pluggedVal > 0)
            {
                s.StampArray(Game2DDiceRoll.FaceImg(pluggedVal), Game2DDiceRoll.Face, Game2DDiceRoll.Face, ix, iy, dieBright, bottomUp: false);
            }
            else
            {
                int cx = ix + iw / 2, cy = iy + ih / 2;
                s.Rect(cx - 2, iy + 2, 4, 1, WellGroove);
                s.Rect(cx - 2, iy + ih - 3, 4, 1, WellGroove);
                s.Rect(ix + 3, cy - 1, 3, 1, WellGroove);
                s.Rect(ix + iw - 6, cy - 1, 3, 1, WellGroove);
                s.Rect(ix + 3, cy + 1, 3, 1, WellGroove);
                s.Rect(ix + iw - 6, cy + 1, 3, 1, WellGroove);
                s.Rect(cx - 1, cy - 1, 2, 2, new Color32(32, 26, 29, 255));
                if (!string.IsNullOrEmpty(condShort))
                    s.TxtC(condShort, cx, iy + 3, condColOverride ?? rimHi, true);
            }

            // 四隅クランプ端子爪
            DrawSocketClaw(s, sx, sy, 1, 1, rimGl, rimHi, rimMd, rimDk);
            DrawSocketClaw(s, sx + sz - 1, sy, -1, 1, rimHi, rimMd, rimMd, rimDk);
            DrawSocketClaw(s, sx, sy + sz - 1, 1, -1, rimHi, rimMd, rimMd, rimDk);
            DrawSocketClaw(s, sx + sz - 1, sy + sz - 1, -1, -1, rimMd, rimMd, rimDk, rimDk);
        }

        private static void DrawSocketClaw(in Surface s, int cx, int cy, int sx, int sy, Color32 cGl, Color32 cHi, Color32 cMd, Color32 cDk)
        {
            s.Px(cx - 2 * sx, cy - 1 * sy, Edge); s.Px(cx - 1 * sx, cy - 2 * sy, Edge);
            s.Px(cx, cy - 2 * sy, Edge); s.Px(cx + 1 * sx, cy - 2 * sy, Edge); s.Px(cx + 2 * sx, cy - 2 * sy, Edge);
            s.Px(cx - 2 * sx, cy, Edge); s.Px(cx - 2 * sx, cy + 1 * sy, Edge); s.Px(cx - 2 * sx, cy + 2 * sy, Edge);
            s.Px(cx - 1 * sx, cy - 1 * sy, cGl); s.Px(cx, cy - 1 * sy, cHi); s.Px(cx + 1 * sx, cy - 1 * sy, cHi); s.Px(cx + 2 * sx, cy - 1 * sy, cMd);
            s.Px(cx - 1 * sx, cy, cHi); s.Px(cx, cy, cMd); s.Px(cx + 1 * sx, cy, cDk);
            s.Px(cx - 1 * sx, cy + 1 * sy, cHi); s.Px(cx, cy + 1 * sy, cDk);
            s.Px(cx - 1 * sx, cy + 2 * sy, cMd);
        }

        /// <summary>
        /// 未配線時のカード特性バッジを絵窓左上へ描画する (戦闘手札・山札画面で完全共通)。
        /// <list type="bullet">
        /// <item>充電コスト (<c>chargeCost &gt; 0</c>): 箱なし <c>ui_bolt</c> ＋ 1px 暗縁付き数字 (<c>disposable</c> 併用時は隣に <c>ui_card_exile</c>)</item>
        /// <item>使い切り (<c>disposable</c>): <c>ui_card_exile</c> (単色ローズ＋1px 暗縁)</item>
        /// <item>常設 (<c>permanent</c>): <c>ui_card_pin</c> (単色氷青＋1px 暗縁)</item>
        /// </list>
        /// </summary>
        public static void DrawTraitBadge(in Surface s, RectInt cardRect, TerminalDef d, float bright = 1f, Color32? chargeColOverride = null)
        {
            if (d == null) return;
            int px = cardRect.x + BattleLcdLayout.ArtX + 1;
            int py = cardRect.y + BattleLcdLayout.ArtY + 1;

            if (d.chargeCost > 0)
            {
                var bolt = Game2DKit.UiIcon("bolt");
                int nx = px;
                if (bolt != null)
                {
                    s.StampKitSrc(bolt, px, py, bright);
                    nx = px + bolt.w;
                }
                string numStr = d.chargeCost.ToString();
                s.Txt(numStr, nx, py, ScaleRgb(chargeColOverride ?? Gold2, bright), true);
                if (d.disposable)
                {
                    var exile = Game2DKit.UiIcon("card_exile");
                    if (exile != null)
                        s.StampKitSrc(exile, nx + Game2DJpFont.Width(numStr) + 1, py, bright);
                }
            }
            else if (d.disposable)
            {
                var exile = Game2DKit.UiIcon("card_exile");
                if (exile != null) s.StampKitSrc(exile, px, py, bright);
            }
            else if (d.permanent)
            {
                var pin = Game2DKit.UiIcon("card_pin");
                if (pin != null) s.StampKitSrc(pin, px, py, bright);
            }
        }

        /// <summary>
        /// 山札一覧・除去・強化プレビュー用の未配線戦闘カード (72×68) を <see cref="KitPix"/> へ 1:1 描画する。
        /// 強化後ハイライト規則に従い、ソケット枠・四隅爪は常に通常カード金属のまま保ち、
        /// 差し替え可能なのは <paramref name="outerHighlight"/>・<paramref name="nameColOverride"/>・<paramref name="condColOverride"/>・<paramref name="chargeColOverride"/> のみ。
        /// </summary>
        public static void DrawUnwiredCard(
            KitPix p,
            int x,
            int y,
            TerminalDef d,
            bool isFocus = false,
            bool castDropShadow = true,
            Color32? outerHighlight = null,
            Color32? nameColOverride = null,
            Color32? condColOverride = null,
            Color32? chargeColOverride = null,
            string fallbackName = null)
        {
            if (p == null) return;
            var surf = new Surface(p);
            var r = new RectInt(x, y, BattleLcdLayout.CardW, BattleLcdLayout.CardH);
            var kind = d != null ? d.kind : TerminalKind.Support;
            var pal = KindCardPal(kind);
            bool rare = d != null && d.rare;
            int cap = d != null ? Mathf.Max(1, d.capacity) : 1;
            string name = d != null ? d.DisplayName : (fallbackName ?? "?");
            Color32 nameCol = nameColOverride ?? (rare ? RareTitleCol : Bone);

            DrawCardFrame(surf, r, pal, rare, cap, dim: false, stopped: false, isFocus: isFocus,
                outerHighlight: outerHighlight, name: name, nameCol: nameCol,
                castLeftShadow: false, castDropShadow: castDropShadow);

            if (d != null)
            {
                DrawCardArt(surf, r, d, dim: false, stopped: false);
            }
            else
            {
                surf.TxtC("?", r.x + r.width / 2, r.y + BattleLcdLayout.ArtY + BattleLcdLayout.ArtH / 2 - 4, DimC, false);
            }

            // ソケット枠・爪は常に通常カード金属 (強化後も緑着色しない)
            Color32 baseDk = rare ? RareGoldDk : pal.deep;
            Color32 baseMd = rare ? RareGoldMd : pal.mid;
            Color32 baseHi = rare ? RareGoldHi : pal.hi;
            Color32 baseGl = rare ? RareGoldGl : Game2DTerminalLook.Mix(pal.hi, Bone, 0.35f);
            Color32 wellCatch = ScaleCol(rare ? RareGoldDk : pal.body, 0.72f);
            string condShort = d != null ? SocketCondShort(d.cond) : null;

            for (int q = 0; q < cap; q++)
            {
                var sr = new RectInt(r.x + BattleLcdLayout.SockXOf(q, cap), r.y + BattleLcdLayout.SockY, BattleLcdLayout.SockSize, BattleLcdLayout.SockSize);
                string qCond = (q == 0 || (cap >= 2 && d != null && d.cond == TerminalCond.PairSame)) ? condShort : null;
                DrawStyleBSocket(surf, sr, baseDk, baseMd, baseHi, baseGl, wellCatch, pluggedVal: 0, dieBright: 1f, condShort: qCond, condColOverride: condColOverride);
            }

            DrawTraitBadge(surf, r, d, bright: 1f, chargeColOverride: chargeColOverride);
        }
    }
}
