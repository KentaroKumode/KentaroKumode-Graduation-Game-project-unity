using System.Collections.Generic;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// ランの終わりの画面の中身 (力尽きた・踏破。 全画面・<see cref="ScreenDef.bare"/> の窓に <see cref="ScreenDef.canvas"/> として置く)。
    /// 大きい題が降りて止まり、 細い線が左右へ伸び、 記録が 1 行ずつ数え上がり、 その回の秘宝が 1 つずつ並び、 最後に「もう一度潜る」「整備盤へ」「タイトルへ」の 3 ボタンが出る。
    /// 途中で押すと全部を一度に出す。 出し終わってから選ぶと <see cref="onRetry"/> / <see cref="onBoard"/> / <see cref="onDone"/>。 1 コマ = <see cref="Tick"/> 秒。 中身は <see cref="Game2DPhaseScreens"/> が入れる。
    /// </summary>
    public sealed class Game2DRunEndView : IModalCanvas
    {
        public bool clear; public string title, sub;
        /// <summary>踏破 (<see cref="clear"/> == true) 時に背面に暗調化して敷く結びの絵の名前 (<see cref="Game2DEndingScreen.ArtDir"/> 下)。 未指定・読込不可時は "cross" → "day" へフォールバック。</summary>
        public string backdropArt;
        /// <summary>敗北時に血痕死亡演出から直接引き継ぐ 480×270 背景 (bottom-up KitPix 形式)。 0.18s で乾いた血潮 (42%) へ沈めつつリザルトを直接重畳する。</summary>
        public Color32[] customBackdropPx;

        private static Color32[] _pendingDefeatBackdrop;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { _pendingDefeatBackdrop = null; }

        public static void SetPendingDefeatBackdrop(Color32[] px) { _pendingDefeatBackdrop = px; }
        public static Color32[] TakePendingDefeatBackdrop() { var r = _pendingDefeatBackdrop; _pendingDefeatBackdrop = null; return r; }
        /// <summary>記録の行 (見出し・値の前後の字・値)。 値は 0 から数え上がる。</summary>
        public readonly List<(string label, string pre, int value, string post)> rows = new List<(string, string, int, string)>();
        /// <summary>この回の戦記ハイライト (最大 2 行・空でも破綻しないミニマル受け口)。</summary>
        public readonly List<string> chronicleLines = new List<string>();
        /// <summary>その回の秘宝 (品の id)。</summary>
        public List<string> relics = new List<string>();
        public System.Action onRetry, onBoard, onDone;

        private const float Tick = 0.04f, BackdropDim = 0.30f;
        private const int TitleAt = 6, RowAt = 18, RowStep = 7, CountLen = 5, ChronStep = 6, MaxChronLines = 2, IconStep = 2, IconPitch = 22, PerRow = 16, MaxIcons = PerRow * 2;
        private const int BtnY = 236, BtnW = 96, BtnH = 21, BtnGap = 10;
        private static readonly string[] BtnLabels = { "もう一度潜る", "整備盤へ", "タイトルへ" };
        private float _t0 = -1f; private int _seen = -1, _lastTickSfx = -99, _sel, _hover = -1, _hoverRelic = -1;
        private readonly List<(RectInt r, string id)> _relicHits = new List<(RectInt, string)>(MaxIcons);
        private Color32[] _bgPx; private bool _bgTried;
        private int ChronCount
        {
            get
            {
                int c = 0;
                for (int i = 0; i < chronicleLines.Count && c < MaxChronLines; i++)
                    if (!string.IsNullOrWhiteSpace(chronicleLines[i])) c++;
                return c;
            }
        }
        private int ChronAt => RowAt + rows.Count * RowStep + 4;
        private int IconAt => ChronAt + (ChronCount > 0 ? ChronCount * ChronStep + 4 : 0);
        private int Shown => Mathf.Min(relics.Count, MaxIcons);
        private int BtnAt => IconAt + Shown * IconStep + 8;
        private int Now => _t0 < 0f ? 0 : Mathf.FloorToInt((Time.unscaledTime - _t0) / Tick);
        private static RectInt BtnRect(int screenW, int index)
        {
            int total = BtnLabels.Length * BtnW + (BtnLabels.Length - 1) * BtnGap;
            int x0 = (screenW - total) / 2;
            return new RectInt(x0 + index * (BtnW + BtnGap), BtnY, BtnW, BtnH);
        }
        private static readonly Color32 TitleFall = new Color32(0xb8, 0xaa, 0x94, 255), Flash = new Color32(255, 255, 235, 255),
            LabelOnArt = new Color32(0xb8, 0xa8, 0x8a, 255);

        private static bool IsIntroFloorRow((string label, string pre, int value, string post) r)
            => r.pre == "第 " && r.post == " 層" && r.value <= 0;

        private string GetChronicleLine(int slot)
        {
            int c = 0;
            for (int i = 0; i < chronicleLines.Count; i++)
            {
                var s = chronicleLines[i];
                if (string.IsNullOrWhiteSpace(s)) continue;
                if (c == slot) return s.Trim();
                c++;
            }
            return null;
        }

        private bool EnsureBackdrop(int w, int h)
        {
            if (!clear)
            {
                if (customBackdropPx != null && customBackdropPx.Length == w * h)
                {
                    _bgPx = customBackdropPx;
                    return true;
                }
                return false;
            }
            if (!_bgTried)
            {
                _bgTried = true;
                _bgPx = LoadBackdropArt(backdropArt, w, h)
                    ?? (backdropArt != "cross" ? LoadBackdropArt("cross", w, h) : null)
                    ?? (backdropArt != "day" ? LoadBackdropArt("day", w, h) : null);
            }
            return _bgPx != null && _bgPx.Length == w * h;
        }

        private static Color32[] LoadBackdropArt(string name, int w, int h)
        {
            if (string.IsNullOrEmpty(name) || w <= 0 || h <= 0) return null;
            var a = Resources.Load<TextAsset>(Game2DEndingScreen.ArtDir + name + ".png");
            if (a == null) return null;
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            bool ok = t.LoadImage(a.bytes);
            int sw = t.width, sh = t.height;
            Color32[] src = ok && sw > 0 && sh > 0 ? t.GetPixels32() : null;
            Object.Destroy(t);
            Resources.UnloadAsset(a);
            if (src == null) return null;
            int s = Mathf.Max(1, Mathf.Max(Mathf.CeilToInt((float)w / sw), Mathf.CeilToInt((float)h / sh)));
            int ox = (w - sw * s) / 2, oy = (h - sh * s) / 2;
            var dst = new Color32[w * h];
            var black = new Color32(0, 0, 0, 255);
            for (int y = 0; y < h; y++)
            {
                int ry = y - oy;
                for (int x = 0; x < w; x++)
                {
                    int rx = x - ox;
                    Color32 c = black;
                    if (rx >= 0 && ry >= 0 && rx < sw * s && ry < sh * s)
                    {
                        var sp = src[(sh - 1 - ry / s) * sw + rx / s];
                        c = new Color32(
                            (byte)(sp.r * BackdropDim + 0.5f),
                            (byte)(sp.g * BackdropDim + 0.5f),
                            (byte)(sp.b * BackdropDim + 0.5f),
                            255);
                    }
                    dst[(h - 1 - y) * w + x] = c;
                }
            }
            return dst;
        }

        private static void DrawText(KitPix p, string s, int x, int y, Color32 col, bool shadow)
        {
            if (shadow) p.Text(s, x + 1, y + 1, Game2DKit.Dark);
            p.Text(s, x, y, col);
        }

        private static void DrawRule(KitPix p, int cx, int y, int half, Color32 col)
        {
            int solid = half / 2, mid = half * 4 / 5;
            for (int dx = -half; dx <= half; dx++)
            {
                int adx = Mathf.Abs(dx);
                if (adx < solid || (adx < mid ? (dx & 1) == 0 : (dx & 3) == 0))
                    p.Set(cx + dx, y, col);
            }
        }

        private static void DimStrip(KitPix p, int x0, int y0, int w, int h, float mul)
        {
            int x1 = Mathf.Min(p.w, x0 + w), y1 = Mathf.Min(p.h, y0 + h);
            int xs = Mathf.Max(0, x0), ys = Mathf.Max(0, y0);
            for (int y = ys; y < y1; y++)
            {
                int row = (p.h - 1 - y) * p.w;
                for (int x = xs; x < x1; x++)
                {
                    var c = p.px[row + x];
                    p.px[row + x] = new Color32((byte)(c.r * mul), (byte)(c.g * mul), (byte)(c.b * mul), 255);
                }
            }
        }

        public bool Draw(KitPix p, RectInt area, int glintTick)
        {
            if (_t0 < 0f) _t0 = Time.unscaledTime;
            bool hasBg = EnsureBackdrop(p.w, p.h);
            if (hasBg)
            {
                if (!clear && customBackdropPx != null)
                {
                    // 血痕死亡ホールド (1.00s) から無切替で 0.18s かけて乾いた血潮 (42%) へ沈める
                    float dimU = Mathf.Clamp01((Time.unscaledTime - _t0) / 0.18f);
                    float mul = 1f - 0.58f * dimU;
                    for (int i = 0; i < _bgPx.Length; i++)
                    {
                        var sp = _bgPx[i];
                        p.px[i] = sp.r > 20
                            ? new Color32((byte)(5 + (sp.r - 5) * mul), (byte)(4 + (sp.g - 4) * mul), (byte)(14 + (sp.b - 14) * mul), 255)
                            : sp;
                    }
                }
                else
                {
                    System.Array.Copy(_bgPx, p.px, _bgPx.Length);
                }
            }

            int t = Now, cx = p.w / 2;
            int chronCount = ChronCount;
            bool hasChron = chronCount > 0;
            bool hasSub = !string.IsNullOrEmpty(sub);
            int titleY = hasChron ? 12 : 30;
            int lineY = hasChron ? 41 : 62;
            int subY = hasChron ? 45 : 67;
            int rowY0 = hasChron ? (hasSub ? 60 : 52) : 92;
            int rowPitch = hasChron ? 13 : 16;
            int relicCapY = hasChron ? 170 : 178;
            int relicY0 = hasChron ? 186 : 192;

            if (t >= TitleAt)      // 題: 上から 4 dot 降りて止まる・細い線が左右へ伸びる (端は網点で薄く)
            {
                int n = t - TitleAt, dy = n == 0 ? 4 : n == 1 ? 2 : n == 2 ? 1 : 0, half = Mathf.Min(120, (n + 1) * 24);
                int tx = cx - Game2DJpFont.WidthLarge(title, 2, 1) / 2;
                if (hasBg) Game2DJpFont.DrawLarge(p, title, tx + 1, titleY - dy + 1, 2, 1, Game2DKit.Dark);
                Game2DJpFont.DrawLarge(p, title, tx, titleY - dy, 2, 1, clear ? Game2DKit.Gold : TitleFall);
                DrawRule(p, cx, lineY, half, hasBg ? Game2DKit.Dim : Game2DKit.Faint);
                if (n >= 5 && hasSub)
                {
                    string subClip = Game2DJpFont.Clip(sub, p.w - 40);
                    var subCol = hasBg ? Game2DKit.Ivory : (clear ? Game2DKit.Ink : Game2DKit.Dim);
                    DrawText(p, subClip, cx - Game2DJpFont.Width(subClip) / 2, subY, subCol, hasBg);
                }
            }
            for (int i = 0; i < rows.Count; i++)      // 記録: 1 行ずつ・数字は数え上がる (序層は直表示)
            {
                int n = t - (RowAt + i * RowStep); if (n < 0) continue;
                var r = rows[i]; int y = rowY0 + i * rowPitch;
                bool introFloor = IsIntroFloorRow(r);
                int v = n >= CountLen ? r.value : r.value * (n + 1) / (CountLen + 1);
                string s = introFloor ? "序層" : r.pre + v + r.post;
                bool flash = introFloor ? n == 0 : n < CountLen;
                DrawText(p, r.label, cx - 64, y, hasBg ? LabelOnArt : Game2DKit.Dim, hasBg);
                DrawText(p, s, cx + 64 - Game2DJpFont.Width(s), y, flash ? Flash : (hasBg ? Game2DKit.Ivory : Game2DKit.Ink), hasBg);
            }
            if (hasChron && t >= ChronAt)      // 戦記ハイライト (最大 2 行・余白を保って中央揃え)
            {
                int rowEnd = rowY0 + rows.Count * rowPitch;
                int padY = chronCount == 1 ? 4 : 3;
                int linePitch = Game2DJpFont.Cell + 1;
                int bandH = 1 + padY + (chronCount - 1) * linePitch + Game2DJpFont.Cell + padY + 1;
                int slotH = relicCapY - rowEnd;
                int chronTop = Mathf.Max(rowEnd + 2, rowEnd + (slotH - bandH) / 2);
                int chronBot = chronTop + bandH - 1;
                if (hasBg) DimStrip(p, cx - 200, chronTop + 1, 400, bandH - 2, 0.55f);
                var ruleCol = hasBg ? Game2DKit.Dim : Game2DKit.Faint;
                DrawRule(p, cx, chronTop, 170, ruleCol);
                DrawRule(p, cx, chronBot, 170, ruleCol);
                int maxW = Mathf.Min(420, p.w - 40);
                int textY0 = chronTop + 1 + padY;
                for (int i = 0; i < chronCount; i++)
                {
                    int n = t - (ChronAt + i * ChronStep);
                    if (n < 0) break;
                    string line = GetChronicleLine(i);
                    if (string.IsNullOrEmpty(line)) continue;
                    string clipped = Game2DJpFont.Clip(line, maxW);
                    DrawText(p, clipped, cx - Game2DJpFont.Width(clipped) / 2, textY0 + i * linePitch, n == 0 ? Flash : Game2DKit.Ivory, hasBg);
                }
            }
            bool hasLegendaryGlint = false;
            _relicHits.Clear();
            if (Shown > 0 && t >= IconAt - 4)      // その回の秘宝: 1 つずつ並ぶ (置いた瞬間だけ白い)
            {
                const string cap = "この回の秘宝";
                DrawText(p, cap, cx - Game2DJpFont.Width(cap) / 2, relicCapY, Game2DKit.Dim, hasBg);
                var db = ItemSystem.ItemDatabase.Instance;
                for (int i = 0; i < Shown; i++)
                {
                    int n = t - (IconAt + i * IconStep); if (n < 0) break;
                    int inRow = Mathf.Min(PerRow, Shown - i / PerRow * PerRow), x = cx - (inRow * IconPitch - 4) / 2 + i % PerRow * IconPitch, y = relicY0 + i / PerRow * IconPitch - (n == 0 ? 2 : 0);
                    string relicId = relics[i];
                    if (n >= 2) _relicHits.Add((new RectInt(x - 1, y - 1, 20, 20), relicId));
                    bool relHv = n >= 2 && i == _hoverRelic;
                    p.Rect(x - 1, y - 1, 20, 20, relHv ? Game2DKit.Amber : Game2DKit.Dark); p.Rect(x, y, 18, 18, n < 2 ? Flash : Game2DKit.Off);
                    var ic = n >= 1 ? Game2DKit.ItemIcon(relicId) : null;      // 絵の無い品 (賽など) は板だけ
                    if (ic != null && ic.px != null && ic.w > 0 && ic.h > 0) p.Sprite(ic, x + 1, y + 1, 16, 16);
                    if (n >= 2 && db != null && !string.IsNullOrEmpty(relicId))
                    {
                        var data = db.GetItem(relicId);
                        if (data != null)
                        {
                            var fr = Game2DKit.RarityFrame(data.rarity);
                            if (fr != null)
                            {
                                p.Sprite(fr, x, y, 18, 18);
                                if (data.rarity == ItemSystem.ItemRarity.LEGENDARY)
                                {
                                    Game2DKit.FrameGlint(p, fr, x, y, glintTick);
                                    hasLegendaryGlint = true;
                                }
                            }
                        }
                    }
                }
                if (relics.Count > MaxIcons && t >= BtnAt - 8) { string more = "+" + (relics.Count - MaxIcons); DrawText(p, more, cx + (PerRow * IconPitch - 4) / 2 + 4, relicY0 + 24, Game2DKit.Dim, hasBg); }
            }
            if (t >= BtnAt)
            {
                for (int i = 0; i < BtnLabels.Length; i++)
                {
                    var b = BtnRect(p.w, i);
                    bool sel = i == _sel, hv = i == _hover;
                    p.PlateB(b, sel, hv);
                    string lab = BtnLabels[i];
                    p.Text(lab, b.x + (b.width - Game2DJpFont.Width(lab)) / 2, b.y + (b.height - Game2DJpFont.Cell + 1) / 2, sel || hv ? Game2DKit.Ink : Game2DKit.Dim);
                }
            }
            return hasLegendaryGlint;
        }

        public void DrawOverlay(KitPix p)
        {
            if (_hoverRelic < 0 || _hoverRelic >= _relicHits.Count) return;
            var hit = _relicHits[_hoverRelic];
            var db = ItemSystem.ItemDatabase.Instance;
            var data = db != null && !string.IsNullOrEmpty(hit.id) ? db.GetItem(hit.id) : null;
            string name = ItemSystem.ItemDatabase.DisplayNameOf(data, hit.id);
            string desc = data != null ? data.description : null;
            if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(desc)) return;
            const int Pad = 5, MaxW = 240, Margin = 6;
            int LH = Game2DJpFont.LineH;
            var descLines = string.IsNullOrEmpty(desc) ? new List<string>() : Game2DJpFont.Lines(desc, MaxW - Pad * 2);
            int maxDesc = Mathf.Min(descLines.Count, 4);
            int tw = Game2DJpFont.Width(name);
            for (int i = 0; i < maxDesc; i++) tw = Mathf.Max(tw, Game2DJpFont.Width(descLines[i]));
            int w = Mathf.Min(MaxW, tw + Pad * 2);
            int h = Pad * 2 + LH + (maxDesc > 0 ? 3 + maxDesc * LH : 0);
            int x = Mathf.Clamp(hit.r.x + hit.r.width / 2 - w / 2, Margin, p.w - Margin - w);
            int y = hit.r.y - h - 4;
            if (y < Margin) y = Mathf.Min(p.h - Margin - h, hit.r.yMax + 4);
            p.TipBox(x, y, w, h, Game2DKit.Dark, Game2DKit.K5bGoldMid);
            Game2DJpFont.Draw(p, Game2DJpFont.Clip(name, w - Pad * 2), x + Pad, y + Pad, Game2DKit.Amber);
            if (maxDesc > 0)
            {
                p.Rect(x + Pad, y + Pad + LH, w - Pad * 2, 1, Game2DKit.K5bGoldDim);
                for (int i = 0; i < maxDesc; i++)
                    TermText.Draw(p, descLines[i], x + Pad, y + Pad + LH + 3 + i * LH, Game2DKit.Ink, null);
            }
        }

        /// <summary>演出の途中なら全部を一度に出す。</summary>
        private void SkipReveal()
        {
            _t0 = Time.unscaledTime - (BtnAt + 1) * Tick;
            _seen = BtnAt + 1;
            _lastTickSfx = _seen;
            Game2DSfx.Play("ui_click");
        }

        /// <summary>押した: 出している途中なら全部を一度に出す。 出し終わっていれば選んだ導線を実行する。</summary>
        private void Press(int idx)
        {
            if (Now < BtnAt) { SkipReveal(); return; }
            Game2DSfx.Play("ui_confirm");
            switch (idx)
            {
                case 0: (onRetry ?? onDone)?.Invoke(); break;
                case 1: (onBoard ?? onDone)?.Invoke(); break;
                default: onDone?.Invoke(); break;
            }
        }

        public bool Pointer(Vector2 local, bool inside, bool click)
        {
            int hv = -1, hvRelic = -1;
            if (inside)
            {
                if (Now >= BtnAt)
                {
                    for (int i = 0; i < BtnLabels.Length; i++)
                    {
                        var b = BtnRect(Game2DLayout.Width, i);
                        if (local.x >= b.x && local.x < b.xMax && local.y >= b.y && local.y < b.yMax) { hv = i; break; }
                    }
                }
                if (hv < 0)
                {
                    for (int i = 0; i < _relicHits.Count; i++)
                    {
                        var r = _relicHits[i].r;
                        if (local.x >= r.x && local.x < r.xMax && local.y >= r.y && local.y < r.yMax) { hvRelic = i; break; }
                    }
                }
            }
            bool dirty = hv != _hover || hvRelic != _hoverRelic;
            if (hv != _hover)
            {
                _hover = hv;
                if (hv >= 0) { _sel = hv; Game2DSfx.Play("ui_hover", 0.7f); }
            }
            if (hvRelic != _hoverRelic)
            {
                _hoverRelic = hvRelic;
                if (hvRelic >= 0) Game2DSfx.Play("ui_hover", 0.55f);
            }
            if (click)
            {
                if (Now < BtnAt) { SkipReveal(); return true; }
                if (hv >= 0) { _sel = hv; Press(hv); return true; }
            }
            return dirty;
        }

        public bool Keys()
        {
            bool space = Input.GetKeyDown(KeyCode.Space);
            bool enter = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
            if (space) GameLoop.GameManager.ScreenUsedSpaceFrame = Time.frameCount;
            if (enter || space) { Press(_sel); return true; }
            if (Now >= BtnAt)
            {
                if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A))
                {
                    _sel = (_sel + BtnLabels.Length - 1) % BtnLabels.Length;
                    Game2DSfx.Play("ui_click");
                    return true;
                }
                if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D))
                {
                    _sel = (_sel + 1) % BtnLabels.Length;
                    Game2DSfx.Play("ui_click");
                    return true;
                }
            }
            int t = Now;
            if (t <= BtnAt + 1 && t != _seen)
            {
                if (_t0 >= 0f && _seen >= 0 && t <= BtnAt) PlayRevealTickSfx(t);
                _seen = t;
                return true;
            }      // 出している間は 1 コマごとに描き直す
            return false;
        }

        private void PlayRevealTickSfx(int t)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                int n = t - (RowAt + i * RowStep);
                if (n < 0 || n > CountLen) continue;
                var r = rows[i];
                bool single = IsIntroFloorRow(r) || r.value == 0;
                if (single)
                {
                    if (n == 0 && t - _lastTickSfx >= 2)
                    {
                        _lastTickSfx = t;
                        Game2DSfx.Play("count_tick", 0.55f, 1.0f);
                    }
                }
                else if ((n == CountLen || (n & 1) == 0) && t - _lastTickSfx >= 2)
                {
                    _lastTickSfx = t;
                    Game2DSfx.Play("count_tick", 0.65f, 0.96f + 0.03f * Mathf.Min(n, CountLen));
                }
                return;
            }
            if (Shown > 0 && t >= IconAt && t < IconAt + Shown * IconStep)
            {
                int dt = t - IconAt;
                int step = Shown > 8 ? IconStep * 2 : IconStep;
                if (dt % step == 0 && t - _lastTickSfx >= 2)
                {
                    _lastTickSfx = t;
                    Game2DSfx.Play("count_tick", 0.45f, 1.15f);
                }
            }
        }
    }
}
