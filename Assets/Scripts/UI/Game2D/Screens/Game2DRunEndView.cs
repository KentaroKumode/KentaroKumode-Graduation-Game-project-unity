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
        /// <summary>記録の行 (見出し・値の前後の字・値)。 値は 0 から数え上がる。</summary>
        public readonly List<(string label, string pre, int value, string post)> rows = new List<(string, string, int, string)>();
        /// <summary>その回の秘宝 (品の id)。</summary>
        public List<string> relics = new List<string>();
        public System.Action onRetry, onBoard, onDone;

        private const float Tick = 0.04f;
        private const int TitleAt = 6, RowAt = 18, RowStep = 7, CountLen = 5, IconStep = 2, IconPitch = 22, PerRow = 16, MaxIcons = PerRow * 2;
        private const int BtnY = 236, BtnW = 96, BtnH = 21, BtnGap = 10;
        private static readonly string[] BtnLabels = { "もう一度潜る", "整備盤へ", "タイトルへ" };
        private float _t0 = -1f; private int _seen = -1, _sel, _hover = -1;
        private int IconAt => RowAt + rows.Count * RowStep + 4;
        private int Shown => Mathf.Min(relics.Count, MaxIcons);
        private int BtnAt => IconAt + Shown * IconStep + 8;
        private int Now => _t0 < 0f ? 0 : Mathf.FloorToInt((Time.unscaledTime - _t0) / Tick);
        private static RectInt BtnRect(int screenW, int index)
        {
            int total = BtnLabels.Length * BtnW + (BtnLabels.Length - 1) * BtnGap;
            int x0 = (screenW - total) / 2;
            return new RectInt(x0 + index * (BtnW + BtnGap), BtnY, BtnW, BtnH);
        }
        private static readonly Color32 TitleFall = new Color32(0xd9, 0xcf, 0xc0, 255), Flash = new Color32(255, 255, 235, 255);

        public bool Draw(KitPix p, RectInt area, int glintTick)
        {
            if (_t0 < 0f) _t0 = Time.unscaledTime;
            int t = Now, cx = p.w / 2;
            if (t >= TitleAt)      // 題: 上から 4 dot 降りて止まる・細い線が左右へ伸びる (端は網点で薄く)
            {
                int n = t - TitleAt, dy = n == 0 ? 4 : n == 1 ? 2 : n == 2 ? 1 : 0, half = Mathf.Min(120, (n + 1) * 24);
                Game2DJpFont.DrawLarge(p, title, cx - Game2DJpFont.WidthLarge(title, 2, 1) / 2, 30 - dy, 2, 1, clear ? Game2DKit.Gold : TitleFall);
                for (int dx = -half; dx <= half; dx++) if (Mathf.Abs(dx) < 60 || (Mathf.Abs(dx) < 96 ? (dx & 1) == 0 : (dx & 3) == 0)) p.Set(cx + dx, 62, Game2DKit.Faint);
                if (n >= 5 && !string.IsNullOrEmpty(sub)) p.Text(sub, cx - Game2DJpFont.Width(sub) / 2, 67, Game2DKit.Dim);
            }
            for (int i = 0; i < rows.Count; i++)      // 記録: 1 行ずつ・数字は数え上がる
            {
                int n = t - (RowAt + i * RowStep); if (n < 0) continue;
                var r = rows[i]; int y = 92 + i * 16, v = n >= CountLen ? r.value : r.value * (n + 1) / (CountLen + 1);
                string s = r.pre + v + r.post;
                p.Text(r.label, cx - 64, y, Game2DKit.Dim); p.Text(s, cx + 64 - Game2DJpFont.Width(s), y, n < CountLen ? Flash : Game2DKit.Ink);
            }
            if (Shown > 0 && t >= IconAt - 4)      // その回の秘宝: 1 つずつ並ぶ (置いた瞬間だけ白い)
            {
                const string cap = "この回の秘宝"; p.Text(cap, cx - Game2DJpFont.Width(cap) / 2, 178, Game2DKit.Faint);
                for (int i = 0; i < Shown; i++)
                {
                    int n = t - (IconAt + i * IconStep); if (n < 0) break;
                    int inRow = Mathf.Min(PerRow, Shown - i / PerRow * PerRow), x = cx - (inRow * IconPitch - 4) / 2 + i % PerRow * IconPitch, y = 192 + i / PerRow * IconPitch - (n == 0 ? 2 : 0);
                    p.Rect(x - 1, y - 1, 20, 20, Game2DKit.Dark); p.Rect(x, y, 18, 18, n < 2 ? Flash : Game2DKit.Off);
                    var ic = n >= 1 ? Game2DKit.ItemIcon(relics[i]) : null;      // 絵の無い品 (賽など) は板だけ
                    if (ic != null) for (int j = 0; j < ic.h && j < 16; j++) for (int k = 0; k < ic.w && k < 16; k++) { var c = ic.px[j * ic.w + k]; if (c.a >= 128) p.Set(x + 1 + k, y + 1 + j, new Color32(c.r, c.g, c.b, 255)); }
                }
                if (relics.Count > MaxIcons && t >= BtnAt - 8) { string more = "+" + (relics.Count - MaxIcons); p.Text(more, cx + (PerRow * IconPitch - 4) / 2 + 4, 216, Game2DKit.Dim); }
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
            return false;
        }

        public void DrawOverlay(KitPix p) { }

        /// <summary>演出の途中なら全部を一度に出す。</summary>
        private void SkipReveal()
        {
            _t0 = Time.unscaledTime - (BtnAt + 1) * Tick;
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
            int hv = -1;
            if (inside && Now >= BtnAt)
            {
                for (int i = 0; i < BtnLabels.Length; i++)
                {
                    var b = BtnRect(Game2DLayout.Width, i);
                    if (local.x >= b.x && local.x < b.xMax && local.y >= b.y && local.y < b.yMax) { hv = i; break; }
                }
            }
            bool dirty = hv != _hover;
            if (dirty)
            {
                _hover = hv;
                if (hv >= 0) { _sel = hv; Game2DSfx.Play("ui_hover", 0.7f); }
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
            int t = Now; if (t <= BtnAt + 1 && t != _seen) { _seen = t; return true; }      // 出している間は 1 コマごとに描き直す
            return false;
        }
    }
}
