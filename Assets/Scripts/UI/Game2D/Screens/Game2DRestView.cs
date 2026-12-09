using System.Collections.Generic;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 休憩の画面の中身 (2026-12-07・全画面・<see cref="ScreenDef.bare"/> の窓に <see cref="ScreenDef.canvas"/> として置く)。
    /// 背景の絵 → 上に題と手持ちの板 → 真ん中に、 選んでいるボタンの結果の見込みと決める板 → 下にアイコン付きのボタン 5 つ。
    /// ボタンを押すと選ぶだけ・決めるのは真ん中の板か Enter (誤って即決しない)。 中身 (できる・できない・見込み) は <see cref="Game2DPhaseScreens"/> が入れる。
    /// 絵は Resources/Game2D/Gui/screens (rest_bg と rest_*・仮の絵)。
    /// </summary>
    public sealed class Game2DRestView : IModalCanvas
    {
        public sealed class Opt
        {
            public string name, icon, note, desc, verb, warn; public Color32 noteTone = Game2DKit.Dim; public bool off;
            /// <summary>回復の見込み (0 = 回復しない)。</summary>
            public int hpGain;
        }

        public List<Opt> opts = new List<Opt>();
        public int sel, hp, maxHp, provision, materials;
        /// <summary>決めた (選んでいるボタンの番号)。</summary>
        public System.Action<int> onPick;
        private int _hover = -1; private bool _hoverGo;

        /// <summary>休憩フェーズ進入時の初回表示で、 初期選択と前回休憩のホバー・演出状態を初期化する。</summary>
        public void ResetForVisit(int initialSel)
        {
            sel = initialSel;
            _hover = -1;
            _hoverGo = false;
            _healT0 = -1f;
        }

        private const int BtnY = 184, BtnW = 84, BtnH = 68, PanelX = 18, PanelY = 130, PanelW = 444, PanelH = 48;
        private static readonly int[] BtnX = { 18, 106, 202, 290, 378 };
        private static readonly string[] Heart = { "##.##", "#####", "#####", ".###.", "..#.." };
        private static readonly Color32 HeartRed = new Color32(228, 88, 64, 255), BarEmpty = new Color32(38, 30, 30, 255), GreenLo = new Color32(70, 124, 78, 255), GreenHi = new Color32(160, 214, 160, 255);

        private static RectInt GoRect => new RectInt(PanelX + PanelW - 104, PanelY + 12, 94, 23);
        private static int Dy(int h) => (h - Game2DJpFont.Cell + 1) / 2;

        public bool Draw(KitPix p, RectInt area, int glintTick)
        {
            int hp = HealHp(out int ht);      // 演出の間は、 伸びている途中の HP を出す
            p.Sprite(Game2DKit.Art("rest_bg"), 0, 0, p.w, p.h);
            // 上: 題と手持ち
            var tr = new RectInt(16, 9, Game2DJpFont.Width("休憩") + 18, 19); p.PlateB(tr); Game2DJpFont.Draw(p, "休憩", tr.x + 9, tr.y + Dy(19), Game2DKit.Ink);
            int xr = p.w - 16;
            xr = Stat(p, xr, "素材", materials.ToString(), false); xr = Stat(p, xr, "物資", provision.ToString(), false); Stat(p, xr, hp.ToString(), "/" + maxHp, true);
            if (opts.Count == 0) return false;
            sel = Mathf.Clamp(sel, 0, opts.Count - 1); var o = opts[sel];
            // 真ん中: 結果の見込み
            p.PlateB(PanelX, PanelY, PanelW, PanelH, Game2DKit.Off, Game2DKit.Dim, Game2DKit.PlateLo);
            Game2DJpFont.Draw(p, o.name, PanelX + 10, PanelY + 7, Game2DKit.Ink);
            int midX = PanelX + 184, midW = 132;
            if (o.hpGain > 0)
            {
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(o.desc ?? "", midX - PanelX - 20), PanelX + 10, PanelY + 25, Game2DKit.Dim);
                int after = ht >= 0 ? _healTo : Mathf.Min(maxHp, hp + o.hpGain);      // 演出の間も、 行き先は決めた時の値のまま
                p.Bits(Heart, midX, PanelY + 11, HeartRed);
                int x = midX + 9; x += Game2DJpFont.Draw(p, hp.ToString(), x, PanelY + 7, Game2DKit.Ink) + 3;
                p.Rect(x, PanelY + 13, 5, 1, Game2DKit.Dim); p.Set(x + 3, PanelY + 12, Game2DKit.Dim); p.Set(x + 3, PanelY + 14, Game2DKit.Dim); x += 8;      // 矢印
                x += Game2DJpFont.Draw(p, after.ToString(), x, PanelY + 7, GreenHi); Game2DJpFont.Draw(p, "/" + maxHp, x, PanelY + 7, Game2DKit.Dim);
                string gain = "+" + (after - hp); Game2DJpFont.Draw(p, gain, midX + midW - Game2DJpFont.Width(gain), PanelY + 7, GreenHi);
                if (!string.IsNullOrEmpty(o.warn)) Game2DJpFont.Draw(p, Game2DJpFont.Clip(o.warn, midW + 8), midX, PanelY + 30, Game2DKit.Red);
                else
                {
                    p.Rect(midX - 1, PanelY + 27, midW + 2, 8, Game2DKit.PlateEdge); p.Rect(midX, PanelY + 28, midW, 6, BarEmpty);
                    if (maxHp > 0) { p.Rect(midX, PanelY + 28, midW * after / maxHp, 6, GreenLo); p.Rect(midX, PanelY + 28, midW * hp / maxHp, 6, Game2DKit.Green); }
                }
            }
            else      // 回復しない選択肢: 説明を 2 行まで (1 行目は選択肢名の右から始まるため GoRect に被らない幅で折り返す)
            {
                string desc = o.desc ?? "";
                int nameShift = Game2DJpFont.Width(o.name) + 12;
                int baseW = PanelW - 104 - 18;
                int firstW = Mathf.Max(40, baseW - nameShift);
                var firstLines = Game2DJpFont.Lines(desc, firstW);
                Color32 descCol = o.off ? Game2DKit.Red : Game2DKit.Dim;
                if (firstLines.Count > 0)
                {
                    string line1 = firstLines[0];
                    Game2DJpFont.Draw(p, line1, PanelX + 10 + nameShift, PanelY + 7, descCol);
                    if (firstLines.Count > 1)
                    {
                        int consumed = line1.Length;
                        while (consumed < desc.Length && (desc[consumed] == '\n' || desc[consumed] == '\r' || desc[consumed] == ' ' || desc[consumed] == '　')) consumed++;
                        string rest = consumed < desc.Length ? desc.Substring(consumed) : "";
                        var restLines = Game2DJpFont.Lines(rest, baseW);
                        if (restLines.Count > 0)
                        {
                            string line2 = restLines.Count > 1 ? Game2DJpFont.Clip(rest.Replace("\r", "").Replace("\n", " "), baseW) : restLines[0];
                            Game2DJpFont.Draw(p, line2, PanelX + 10, PanelY + 7 + 18, descCol);
                        }
                    }
                }
            }
            var go = GoRect;
            if (o.off) p.PlateB(go.x, go.y, go.width, go.height, Game2DKit.OffBody, Game2DKit.Dim, Game2DKit.PlateLo);
            else p.PlateB(go, true, _hoverGo, false);
            string verb = o.verb ?? "決める"; Game2DJpFont.Draw(p, verb, go.x + (go.width - Game2DJpFont.Width(verb)) / 2, go.y + Dy(go.height), o.off ? Game2DKit.Dim : Game2DKit.Ink);
            // 下: アイコン付きのボタン
            for (int i = 0; i < opts.Count && i < BtnX.Length; i++)
            {
                var b = opts[i]; var r = new RectInt(BtnX[i], BtnY, BtnW, BtnH);
                if (b.off) p.PlateB(r.x, r.y, r.width, r.height, Game2DKit.OffBody, Game2DKit.Dim, Game2DKit.PlateLo);
                else p.PlateB(r, i == sel, i == _hover && i != sel, false);
                if (i == sel) DrawFocusFrame(p, r, b.off ? Game2DKit.Ink : Game2DKit.Gold);
                var ic = Game2DKit.Art(b.icon);
                if (ic != null) for (int j = 0; j < 32; j++) for (int k = 0; k < 32; k++)
                {
                    var c = ic.px[(j * ic.h / 32) * ic.w + k * ic.w / 32]; if (c.a < 128) continue;
                    p.Set(r.x + 26 + k, r.y + 5 + j, b.off ? new Color32((byte)(c.r * 60 / 100), (byte)(c.g * 60 / 100), (byte)(c.b * 60 / 100), 255) : new Color32(c.r, c.g, c.b, 255));
                }
                string nm = Game2DJpFont.Clip(b.name, BtnW - 4), nt = Game2DJpFont.Clip(b.note ?? "", BtnW - 4);
                Game2DJpFont.Draw(p, nm, r.x + (BtnW - Game2DJpFont.Width(nm)) / 2, r.y + 40, b.off ? Game2DKit.Dim : Game2DKit.Ink);
                Game2DJpFont.Draw(p, nt, r.x + (BtnW - Game2DJpFont.Width(nt)) / 2, r.y + 53, b.noteTone);
            }
            if (ht >= 0) DrawHeal(p, hp, ht);
            return false;
        }

        /// <summary>選択中ボタンの全周強調枠 (PlateB の角 2 dot 落としに沿った全周明枠 + 上辺 2 dot 強調)。</summary>
        private static void DrawFocusFrame(KitPix p, RectInt r, Color32 col)
        {
            p.Rect(r.x + 2, r.y, r.width - 4, 2, col);
            p.Rect(r.x + 2, r.yMax - 1, r.width - 4, 1, col);
            p.Rect(r.x, r.y + 2, 1, r.height - 4, col);
            p.Rect(r.xMax - 1, r.y + 2, 1, r.height - 4, col);
            p.Set(r.x + 1, r.y + 1, col); p.Set(r.xMax - 2, r.y + 1, col);
            p.Set(r.x + 1, r.yMax - 2, col); p.Set(r.xMax - 2, r.yMax - 2, col);
        }

        // ── 回復の演出: 決めると背景が暗くなり、 大きいゲージが中央に出て、 HP が見込みの値まで伸びる。 伸びきったら少し置いてから、 本当に休む (onPick) ──
        private const float HealTick = 0.04f; private const int HealIn = 6, HealHold = 14;
        private float _healT0 = -1f; private int _healFrom, _healTo, _healSel;
        private bool Healing => _healT0 >= 0f;
        private int HealStep => Mathf.Max(1, Mathf.CeilToInt((_healTo - _healFrom) / 20f));      // 長くても 20 コマで伸びきる
        private int HealEnd => HealIn + Mathf.CeilToInt((_healTo - _healFrom) / (float)HealStep) + HealHold;
        /// <summary>今出す HP (演出の間は伸びている途中の値)。 tick = 演出のコマ (-1 = 演出なし)。</summary>
        private int HealHp(out int tick)
        {
            tick = Healing ? Mathf.FloorToInt((Time.unscaledTime - _healT0) / HealTick) : -1;
            return tick < 0 ? hp : Mathf.Min(_healTo, _healFrom + Mathf.Max(0, tick - HealIn) * HealStep);
        }

        private void DrawHeal(KitPix p, int cur, int t)
        {
            int f = t >= 2 ? 50 : 75;      // 背景の絵を暗くする (下の板とボタンはそのまま)
            for (int y = 0; y < PanelY - 2; y++) for (int x = 0; x < p.w; x++) { int i = (p.h - 1 - y) * p.w + x; var c = p.px[i]; p.px[i] = new Color32((byte)(c.r * f / 100), (byte)(c.g * f / 100), (byte)(c.b * f / 100), 255); }
            int gx = 120, gy = 44 + (t == 0 ? 4 : t == 1 ? 1 : 0), gw = 240, gh = 50; bool full = cur >= _healTo;
            p.PlateB(gx, gy, gw, gh, Game2DKit.Off, Game2DKit.Dim, Game2DKit.PlateLo);
            for (int j = 0; j < Heart.Length; j++) for (int i = 0; i < Heart[j].Length; i++) if (Heart[j][i] == '#') p.Rect(gx + 14 + i * 2, gy + 10 + j * 2, 2, 2, HeartRed);
            int nx = gx + 30; nx += Game2DJpFont.DrawLarge(p, cur.ToString(), nx, gy + 5, 2, 1, full && t % 4 >= 2 ? GreenHi : Game2DKit.Ink);
            Game2DJpFont.Draw(p, "/" + maxHp, nx + 3, gy + 14, Game2DKit.Dim);
            if (t >= HealIn) { string g = "+" + (cur - _healFrom); Game2DJpFont.DrawLarge(p, g, gx + gw - 14 - Game2DJpFont.WidthLarge(g, 2, 1), gy + 5 - Mathf.Min(4, (t - HealIn) / 2), 2, 1, GreenHi); }
            int bw = gw - 28; bool settle = full && t >= HealEnd - HealHold + 6;
            p.Rect(gx + 13, gy + 31, bw + 2, 11, Game2DKit.PlateEdge); p.Rect(gx + 14, gy + 32, bw, 9, BarEmpty);
            if (maxHp > 0) { p.Rect(gx + 14, gy + 32, bw * cur / maxHp, 9, settle ? Game2DKit.Green : t % 2 == 1 ? GreenHi : Game2DKit.Ink); p.Rect(gx + 14, gy + 32, bw * (settle ? cur : _healFrom) / maxHp, 9, Game2DKit.Green); }
        }

        /// <summary>手持ちの板 1 枚 (右端 xr から左へ)。 heart = ♥ + 数 + 暗い字。 戻り値 = 次の板の右端。</summary>
        private static int Stat(KitPix p, int xr, string a, string b, bool heart)
        {
            int w = Game2DJpFont.Width(a) + Game2DJpFont.Width(b) + (heart ? 23 : 18), x = xr - w;
            p.PlateB(new RectInt(x, 9, w, 19));
            if (heart) { p.Bits(Heart, x + 7, 16, HeartRed); int nx = x + 15; nx += Game2DJpFont.Draw(p, a, nx, 9 + Dy(19), Game2DKit.Ink); Game2DJpFont.Draw(p, b, nx, 9 + Dy(19), Game2DKit.Dim); }
            else { Game2DJpFont.Draw(p, a, x + 7, 9 + Dy(19), Game2DKit.Dim); Game2DJpFont.Draw(p, b, xr - 7 - Game2DJpFont.Width(b), 9 + Dy(19), Game2DKit.Ink); }
            return x - 2;
        }

        public void DrawOverlay(KitPix p) { }

        public bool Pointer(Vector2 local, bool inside, bool click)
        {
            if (Healing) return false;      // 演出の間は押せない
            int hv = -1; bool go = false;
            if (inside)
            {
                for (int i = 0; i < opts.Count && i < BtnX.Length; i++) if (local.x >= BtnX[i] && local.x < BtnX[i] + BtnW && local.y >= BtnY && local.y < BtnY + BtnH) hv = i;
                var g = GoRect; go = local.x >= g.x && local.x < g.x + g.width && local.y >= g.y && local.y < g.y + g.height;
            }
            bool dirty = hv != _hover || go != _hoverGo;
            if (dirty && (hv >= 0 || go)) Game2DSfx.Play("ui_hover", 0.7f);
            _hover = hv; _hoverGo = go;
            if (click && hv >= 0) { if (hv != sel) { sel = hv; Game2DSfx.Play("ui_click"); } return true; }
            if (click && go) { Pick(); return true; }
            return dirty;
        }

        public bool Keys()
        {
            if (Healing)      // 演出の間は毎フレーム描き直す。 終わったら本当に休む
            {
                HealHp(out int t); if (t >= HealEnd) { _healT0 = -1f; hp = _healTo; opts[_healSel].hpGain = 0; onPick?.Invoke(_healSel); }      // 窓が下がる間は、 回復したあとの値を出す
                return true;
            }
            if (opts.Count == 0) return false;
            if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A)) { sel = (sel + opts.Count - 1) % opts.Count; Game2DSfx.Play("ui_click"); return true; }
            if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D)) { sel = (sel + 1) % opts.Count; Game2DSfx.Play("ui_click"); return true; }
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Space)) { Pick(); return true; }
            return false;
        }

        private void Pick()
        {
            if (opts[sel].off) { Game2DSfx.Error(); return; }
            Game2DSfx.Play("ui_confirm");
            int after = Mathf.Min(maxHp, hp + opts[sel].hpGain);
            if (opts[sel].hpGain > 0 && after > hp) { _healFrom = hp; _healTo = after; _healSel = sel; _healT0 = Time.unscaledTime; return; }      // 回復する選択肢: 演出を見せてから休む
            onPick?.Invoke(sel);
        }
    }
}
