using System;
using GameLoop;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 第 5 層終端 (深さ 7・ヴェスカ戦直前) 専用の進入確認画面 (issue #59)。
    /// <list type="bullet">
    /// <item>枠や装飾罫線を持たない全画面暗幕 (<see cref="ScreenDef.bare"/> の <see cref="IModalCanvas"/>) の上に、
    /// <c>Resources/Game2D/EndingArt/cross.png.bytes</c>（星十字）を背景として敷き、見出し・HP・選択肢だけを浮かべる。</item>
    /// <item>操作: ボタンクリック / ← → A D で切替 / Enter・Space で実行 / Esc で戻る。</item>
    /// </list>
    /// </summary>
    public sealed class Game2DVescaConfirmView : IModalCanvas
    {
        public const string HeadlineText = "すべてを終わらせる時が来た";
        public const string ConfirmLabel = "踏み込む";
        public const string CancelLabel = "まだ戻る";

        public int playerHp;
        public int playerMaxHp;
        public Action onConfirm;
        public Action onCancel;

        private int _focus;      // 0 = 踏み込む, 1 = まだ戻る
        private int _hover = -1; // -1 = なし, 0 = 踏み込む, 1 = まだ戻る
        private RectInt _confirmRect;
        private RectInt _cancelRect;

        private const int CrossY = 84;
        private const int BtnW = 108, BtnH = 22, BtnGap = 18;

        private static KitSrc _crossSrc;
        private static bool _crossLoaded;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _crossSrc = null;
            _crossLoaded = false;
        }

        private static readonly int[] Bayer4 =
        {
             0,  8,  2, 10,
            12,  4, 14,  6,
             3, 11,  1,  9,
            15,  7, 13,  5,
        };

        private static readonly Color32
            CVoidBase    = new Color32(  7,   6,  11, 255),
            CAuraCol     = new Color32(126, 142, 186, 255),
            CHeadline    = new Color32(244, 246, 255, 255),
            COutline     = new Color32(  4,   4,   8, 255),
            CHpNormal    = new Color32(142, 174, 204, 255),
            CHpLow       = new Color32(236, 128, 122, 255),
            CBtnPriBody  = new Color32( 28,  27,  42, 255),
            CBtnPriBodyH = new Color32( 46,  44,  68, 255),
            CBtnPriRim   = new Color32(204, 210, 236, 255),
            CBtnPriRimH  = new Color32(246, 248, 255, 255),
            CBtnPriInk   = new Color32(246, 248, 255, 255),
            CBtnSubBody  = new Color32( 14,  13,  21, 255),
            CBtnSubBodyH = new Color32( 28,  27,  42, 255),
            CBtnSubRim   = new Color32( 86,  84, 108, 255),
            CBtnSubRimH  = new Color32(162, 166, 194, 255),
            CBtnSubInk   = new Color32(172, 172, 194, 255),
            CBtnSubInkH  = new Color32(232, 234, 248, 255);

        public static string BuildHpLabel(int hp, int maxHp)
            => "HP " + Mathf.Max(0, hp) + "/" + Mathf.Max(1, maxHp);

        private static KitSrc LoadCrossArt()
        {
            if (_crossLoaded) return _crossSrc;
            _crossLoaded = true;
            var ta = Resources.Load<TextAsset>("Game2D/EndingArt/cross.png");
            if (ta != null)
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
                if (tex.LoadImage(ta.bytes) && tex.width > 0 && tex.height > 0)
                    _crossSrc = KitSrc.From(tex);
                UnityEngine.Object.DestroyImmediate(tex);
                Resources.UnloadAsset(ta);
            }
            return _crossSrc;
        }

        public bool Draw(KitPix p, RectInt area, int glintTick)
        {
            int w = p.w, h = p.h;
            DrawVoidBackdrop(p, w, h);

            // 8fps の静かな呼吸 (0.86 .. 1.07)
            float pulse = 0.96f + 0.11f * Mathf.Sin(glintTick * 0.35f);

            // 星十字の背景（枠・飾りなし）
            DrawStarCrossField(p, w, h, w / 2, CrossY, pulse);

            // 見出し: 2 倍ドット字「すべてを終わらせる時が来た」
            int headY = 136;
            int headScale = 2;
            int headW = Game2DJpFont.WidthLarge(HeadlineText, headScale, 1);
            int maxHeadW = w - 24;
            if (headW > maxHeadW)
            {
                headW = Game2DJpFont.WidthLarge(HeadlineText, headScale, 0);
                if (headW > maxHeadW)
                {
                    headScale = 1;
                    headW = Game2DJpFont.Width(HeadlineText);
                    DrawOutlinedText(p, HeadlineText, (w - headW) / 2, headY + 6, CHeadline, COutline);
                }
                else
                {
                    DrawOutlinedLarge(p, HeadlineText, (w - headW) / 2, headY, headScale, 0, CHeadline, COutline);
                }
            }
            else
            {
                DrawOutlinedLarge(p, HeadlineText, (w - headW) / 2, headY, headScale, 1, CHeadline, COutline);
            }

            // HP のみ表示 (残量 30% 以下で落ち着いた赤味へ)
            string hpStr = BuildHpLabel(playerHp, playerMaxHp);
            int hpW = Game2DJpFont.Width(hpStr);
            bool lowHp = playerMaxHp > 0 && playerHp * 10 <= playerMaxHp * 3;
            Game2DJpFont.Draw(p, hpStr, (w - hpW) / 2, 174, lowHp ? CHpLow : CHpNormal);

            // 選択肢 2 つ: [踏み込む] / [まだ戻る]
            int btnY = 206;
            int leftX = w / 2 - BtnGap / 2 - BtnW;
            int rightX = w / 2 + BtnGap / 2;
            _confirmRect = new RectInt(leftX, btnY, BtnW, BtnH);
            _cancelRect = new RectInt(rightX, btnY, BtnW, BtnH);

            DrawButton(p, _confirmRect, ConfirmLabel, true, _hover == 0 || _focus == 0);
            DrawButton(p, _cancelRect, CancelLabel, false, _hover == 1 || _focus == 1);

            return true; // 8fps で星十字の淡い明滅を更新
        }

        private static void DrawVoidBackdrop(KitPix p, int w, int h)
        {
            // 完全不透明の漆黒暗幕（背後の地図・HUD 文字の透過混入を 100% 遮断）
            var px = p.px;
            float invHalfW = 2f / Mathf.Max(1, w);
            float invHalfH = 2f / Mathf.Max(1, h);
            for (int y = 0; y < h; y++)
            {
                float dy = (y - h * 0.5f) * invHalfH;
                int row = (h - 1 - y) * w;
                for (int x = 0; x < w; x++)
                {
                    float dx = (x - w * 0.5f) * invHalfW;
                    float dist = Mathf.Min(1f, Mathf.Sqrt(dx * dx + dy * dy));
                    byte r = (byte)(9 - Mathf.RoundToInt(4f * dist));
                    byte g = (byte)(8 - Mathf.RoundToInt(4f * dist));
                    byte b = (byte)(15 - Mathf.RoundToInt(6f * dist));
                    px[row + x] = new Color32(r, g, b, 255);
                }
            }
        }

        private static void DrawStarCrossField(KitPix p, int w, int h, int cx, int cy, float pulse)
        {
            // 淡いディザ光暈（星十字の周囲のみ）
            float rx = 132f, ry = 56f;
            int y0 = Mathf.Max(0, cy - (int)ry);
            int y1 = Mathf.Min(h, cy + (int)ry);
            int x0 = Mathf.Max(0, cx - (int)rx);
            int x1 = Mathf.Min(w, cx + (int)rx);
            for (int yy = y0; yy < y1; yy++)
            {
                float dy = Mathf.Abs(yy - cy) / ry;
                int row = (h - 1 - yy) * w;
                for (int xx = x0; xx < x1; xx++)
                {
                    float dx = Mathf.Abs(xx - cx) / rx;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    if (d >= 1f) continue;
                    float glow = Mathf.Pow(1f - d, 2.6f) * 0.24f * pulse;
                    float thr = Bayer4[((yy & 3) << 2) | (xx & 3)] / 16f * 0.36f;
                    if (glow > thr)
                    {
                        var dst = p.px[row + xx];
                        var c = BlendRgb(dst, CAuraCol, glow);
                        p.px[row + xx] = new Color32(c.r, c.g, c.b, dst.a);
                    }
                }
            }

            // 既存の星十字アート (EndingArt/cross.png) を段差なく合成
            var cross = LoadCrossArt();
            if (cross != null && cross.px != null)
            {
                int shiftX = cross.w / 2 - cx;
                int shiftY = cross.h / 2 - cy;
                int py0 = Mathf.Max(0, cy - 58);
                int py1 = Mathf.Min(h, cy + 58);
                for (int yy = py0; yy < py1; yy++)
                {
                    int sy = yy + shiftY;
                    if (sy < 0 || sy >= cross.h) continue;
                    int dstRow = (h - 1 - yy) * w;
                    int srcRow = sy * cross.w;
                    for (int xx = 0; xx < w; xx++)
                    {
                        int sx = xx + shiftX;
                        if (sx < 0 || sx >= cross.w) continue;
                        var sc = cross.px[srcRow + sx];
                        int maxC = Mathf.Max(sc.r, Mathf.Max(sc.g, sc.b));
                        if (maxC <= 6) continue;
                        float ramp = Mathf.Clamp01((maxC - 6) / 24f);
                        int nr = Mathf.Min(255, Mathf.RoundToInt((sc.r + 6f * ramp) * pulse));
                        int ng = Mathf.Min(255, Mathf.RoundToInt((sc.g + 8f * ramp) * pulse));
                        int nb = Mathf.Min(255, Mathf.RoundToInt((sc.b + 14f * ramp) * pulse));
                        var dst = p.px[dstRow + xx];
                        p.px[dstRow + xx] = new Color32(
                            (byte)Mathf.Max(dst.r, nr),
                            (byte)Mathf.Max(dst.g, ng),
                            (byte)Mathf.Max(dst.b, nb), 255);
                    }
                }
            }
            else
            {
                for (int dx = -64; dx <= 64; dx++)
                {
                    float t = 1f - Mathf.Abs(dx) / 64f;
                    p.Set(cx + dx, cy, BlendRgb(CVoidBase, CHeadline, t * t));
                }
                for (int dy = -28; dy <= 28; dy++)
                {
                    float t = 1f - Mathf.Abs(dy) / 28f;
                    p.Set(cx, cy + dy, BlendRgb(CVoidBase, CHeadline, t * t));
                }
            }
        }

        private static void DrawButton(KitPix p, RectInt r, string label, bool primary, bool lit)
        {
            Color32 body = primary ? (lit ? CBtnPriBodyH : CBtnPriBody) : (lit ? CBtnSubBodyH : CBtnSubBody);
            Color32 rim  = primary ? (lit ? CBtnPriRimH  : CBtnPriRim)  : (lit ? CBtnSubRimH  : CBtnSubRim);
            Color32 ink  = primary ? CBtnPriInk : (lit ? CBtnSubInkH : CBtnSubInk);

            p.Rect(r.x + 1, r.y + 1, r.width - 2, r.height - 2, body);
            OutlineRect(p, r.x, r.y, r.width, r.height, rim);

            int tw = Game2DJpFont.Width(label);
            int tx = r.x + (r.width - tw) / 2;
            int ty = r.y + (r.height - Game2DJpFont.Cell) / 2;
            DrawOutlinedText(p, label, tx, ty, ink, COutline);
        }

        private static void DrawOutlinedText(KitPix p, string s, int x, int y, Color32 fg, Color32 outline)
        {
            Game2DJpFont.Draw(p, s, x - 1, y, outline);
            Game2DJpFont.Draw(p, s, x + 1, y, outline);
            Game2DJpFont.Draw(p, s, x, y - 1, outline);
            Game2DJpFont.Draw(p, s, x, y + 1, outline);
            Game2DJpFont.Draw(p, s, x, y, fg);
        }

        private static void DrawOutlinedLarge(KitPix p, string s, int x, int y, int k, int track, Color32 fg, Color32 outline)
        {
            for (int oy = -1; oy <= 1; oy++)
                for (int ox = -1; ox <= 1; ox++)
                    if (ox != 0 || oy != 0)
                        Game2DJpFont.DrawLarge(p, s, x + ox, y + oy, k, track, outline);
            Game2DJpFont.DrawLarge(p, s, x, y, k, track, fg);
        }

        private static void OutlineRect(KitPix p, int x, int y, int w, int h, Color32 c)
        {
            p.Rect(x, y, w, 1, c);
            p.Rect(x, y + h - 1, w, 1, c);
            p.Rect(x, y, 1, h, c);
            p.Rect(x + w - 1, y, 1, h, c);
        }

        private static Color32 BlendRgb(Color32 dst, Color32 src, float a)
        {
            float inv = 1f - a;
            return new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt(dst.r * inv + src.r * a), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(dst.g * inv + src.g * a), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(dst.b * inv + src.b * a), 0, 255),
                255);
        }

        public void DrawOverlay(KitPix p) { }

        public bool Pointer(Vector2 local, bool inside, bool click)
        {
            int hv = -1;
            if (inside)
            {
                if (Hit(local, _confirmRect)) hv = 0;
                else if (Hit(local, _cancelRect)) hv = 1;
            }
            bool dirty = hv != _hover;
            if (dirty && hv >= 0) Game2DSfx.Play("ui_hover", 0.7f);
            _hover = hv;

            if (click)
            {
                if (hv == 0)
                {
                    _focus = 0;
                    Game2DSfx.Play("ui_confirm");
                    onConfirm?.Invoke();
                    return true;
                }
                if (hv == 1)
                {
                    _focus = 1;
                    onCancel?.Invoke();
                    return true;
                }
            }
            return dirty;
        }

        public bool Keys()
        {
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                onCancel?.Invoke();
                return true;
            }
            if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A)
                || Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D))
            {
                _focus = 1 - _focus;
                Game2DSfx.Play("ui_click");
                return true;
            }
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space))
            {
                GameManager.ScreenUsedSpaceFrame = Time.frameCount;
                if (_focus == 0)
                {
                    Game2DSfx.Play("ui_confirm");
                    onConfirm?.Invoke();
                }
                else
                {
                    onCancel?.Invoke();
                }
                return true;
            }
            return false;
        }

        private static bool Hit(Vector2 d, RectInt r)
            => d.x >= r.x && d.x < r.x + r.width && d.y >= r.y && d.y < r.y + r.height;
    }
}
