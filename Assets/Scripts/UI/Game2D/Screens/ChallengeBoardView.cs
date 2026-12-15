using System;
using System.Collections.Generic;
using MetaProgression;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 挑戦難易度選択（Lv.0〜10）の 100% 決定論 2D 平面 UI (<c>480×270</c>・<see cref="ScreenDef.bare"/> の <see cref="IModalCanvas"/>)。
    /// <para>整備盤 W2 (<see cref="MetaBoardView"/>) と完全に同一の鋳鉄筐体・古真鍮金具・Bayer 4×4 秩序ディザ文法で構成し、
    /// [整備盤] ↔ [挑戦] の切替を同一装置のパネル切替として継ぎ目なく繋ぐ。</para>
    /// <list type="bullet">
    /// <item>左: ガラス管＋古真鍮キャップの縦型危険度計器 (0〜10)。踏破済ダイヤ・上限ダイヤ・未解放錠前・熱光ディザ・Lv.10 過圧亀裂。</item>
    /// <item>右上: 2× ピクセル <c>Lv.N</c>＋等級名＋状態バッジ＋前段差分＋<see cref="ChallengeCards.Schedule"/> 実データ直結の枚数／Tier 内訳。</item>
    /// <item>中段: 円筒ヒートパイプ直交配線バス＋鉄クランプ＋真鍮 T 字分岐 → 5 連ソケット（開始〜4→5）の正面向きミニ挑戦カード（<see cref="Game2DChallengePickView"/> 準拠テーマ・Lv.10 大罪封鎖板）。</item>
    /// <item>操作: ↑/↓・W/S・←/→・ホイール・▲/▼・計器行クリック／ドラッグで即時切替＆保存、Enter/確定で整備盤へ戻る、Tab で整備盤切替、Esc で閉じる。</item>
    /// </list>
    /// </summary>
    public sealed class ChallengeBoardView : IModalCanvas
    {
        public const int W = Game2DLayout.Width, H = Game2DLayout.Height;

        public static readonly string[] GradeNames =
        {
            "静寂", "兆し", "歪み", "試練", "侵蝕", "熾火", "業火", "崩壊", "終末", "極限", "大罪"
        };

        // ── レイアウト定数 (render_planar_challenge_v2.py と 1:1 完全一致) ──
        private const int TopY = 8, TopH = 17;
        private const int GaugeYBot = 228, GaugeStep = 16, TubeCx = 45, GlassTop = 62, GlassBot = 233;
        private const int BusY = 94;
        private const int SockY = 103, SockW = 69, SockH = 132, SockHdrH = 14;
        private const int CavY = SockY + SockHdrH, CavH = SockH - SockHdrH; // 117..235 (118px)
        private static readonly int[] SlotXs = { 104, 178, 252, 326, 400 };
        private static readonly int[] SlotCxs = { 138, 212, 286, 360, 434 };
        private static readonly int[] HeaderSeamXs = { 158, 304 };
        private static readonly int[] GaugeCapYs = { 56, 234 };
        private static readonly int[] ClampXs = { 173, 247, 321, 395 };

        private static readonly RectInt MetaTabRect = new RectInt(19, TopY, 56, TopH);
        private static readonly RectInt HelpBtnRect = new RectInt(377, TopY + 2, 12, 12);
        private static readonly RectInt CloseBtnRect = new RectInt(391, TopY, 72, TopH);
        /// <summary>手引きスポットライト用: 左列 危険度ゲージの矩形。</summary>
        public static RectInt ChallengeFocusRect => new RectInt(12, 36, 80, 224);
        private static readonly RectInt UpBtnRect = new RectInt(16, 40, 70, 13);
        private static readonly RectInt DnBtnRect = new RectInt(16, 246, 70, 13);
        private static readonly RectInt BackBtnRect = new RectInt(104, 242, 74, 19);
        private static readonly RectInt ConfirmBtnRect = new RectInt(366, 242, 103, 19);

        // ── パレット (MetaBoardView W2 06 と完全統一 + Lv.10 暗紅黒曜変容) ──
        private static readonly Color32
            Ir0 = new Color32(12, 13, 13, 255),
            Ir1 = new Color32(19, 20, 20, 255),
            Ir2 = new Color32(26, 27, 26, 255),
            Ir3 = new Color32(38, 38, 36, 255),
            Ir4 = new Color32(49, 49, 47, 255),
            Ir5 = new Color32(61, 61, 59, 255),
            Ir6 = new Color32(75, 76, 71, 255),
            Ir7 = new Color32(96, 98, 90, 255),
            Iw4 = new Color32(60, 54, 42, 255),
            Iw5 = new Color32(78, 69, 52, 255),
            Iw6 = new Color32(98, 86, 62, 255),
            Iw7 = new Color32(128, 110, 76, 255),
            Ih4 = new Color32(68, 42, 34, 255),
            Ih5 = new Color32(92, 52, 38, 255),
            Ih6 = new Color32(122, 66, 44, 255),
            Ih7 = new Color32(162, 86, 52, 255),
            Is0 = new Color32(10, 6, 9, 255),
            Is1 = new Color32(17, 10, 14, 255),
            Is2 = new Color32(24, 14, 19, 255),
            Is3 = new Color32(38, 20, 26, 255),
            Is4 = new Color32(52, 26, 33, 255),
            Is5 = new Color32(68, 33, 41, 255),
            Is6 = new Color32(92, 42, 51, 255),
            Is7 = new Color32(126, 56, 66, 255),
            Isw4 = new Color32(72, 26, 36, 255),
            Isw5 = new Color32(98, 34, 46, 255),
            Isw6 = new Color32(134, 44, 58, 255),
            Isw7 = new Color32(182, 62, 74, 255),
            Br0 = new Color32(44, 34, 18, 255),
            Br1 = new Color32(74, 58, 32, 255),
            Br2 = new Color32(108, 86, 46, 255),
            Br3 = new Color32(158, 130, 72, 255),
            Br4 = new Color32(212, 178, 102, 255),
            Br5 = new Color32(246, 212, 126, 255),
            Cr0 = new Color32(44, 14, 20, 255),
            Cr1 = new Color32(78, 22, 30, 255),
            Cr2 = new Color32(118, 32, 42, 255),
            Cr3 = new Color32(168, 46, 56, 255),
            Cr4 = new Color32(224, 72, 78, 255),
            Cr5 = new Color32(255, 148, 146, 255),
            Sl0 = new Color32(11, 12, 13, 255),
            Sl1 = new Color32(16, 18, 19, 255),
            Sl2 = new Color32(21, 23, 24, 255),
            Sls0 = new Color32(10, 6, 9, 255),
            Sls1 = new Color32(16, 10, 14, 255),
            Sls2 = new Color32(22, 13, 18, 255),
            Lp0 = new Color32(104, 48, 14, 255),
            Lp1 = new Color32(196, 116, 28, 255),
            Lp2 = new Color32(248, 190, 74, 255),
            Lp3 = new Color32(255, 244, 196, 255),
            Lps0 = new Color32(112, 16, 28, 255),
            Lps1 = new Color32(206, 34, 48, 255),
            Lps2 = new Color32(252, 86, 92, 255),
            Lps3 = new Color32(255, 232, 236, 255),
            CInk = new Color32(217, 212, 196, 255),
            CIvory = new Color32(242, 234, 212, 255),
            CDim = new Color32(156, 154, 146, 255),
            CFaint = new Color32(98, 98, 94, 255),
            CAmber = new Color32(246, 206, 118, 255),
            CDebStripe = new Color32(224, 72, 68, 255),
            CDebLabel = new Color32(242, 118, 108, 255),
            CBufStripe = new Color32(104, 204, 128, 255),
            CBufLabel = new Color32(132, 226, 148, 255);

        private static readonly byte[] Bayer4 =
        {
            0, 8, 2, 10,
            12, 4, 14, 6,
            3, 11, 1, 9,
            15, 7, 13, 5
        };

        private static readonly string[] ArrowUp7x4 = { "...H...", "..HHH..", ".HHMHH.", "HHHHHHH" };
        private static readonly string[] ArrowDn7x4 = { "HHHHHHH", ".HHMHH.", "..HHH..", "...H..." };
        private static readonly string[] CursorL = { "...H", "..HH", ".HMH", "HMCH", ".HMH", "..HH", "...H" };
        private static readonly string[] PilotLampPat = { "  OOO  ", " OBBBO ", "OBLHLBO", "OBLWLBO", "OBGLLBO", " OBBBO ", "  OOO  " };
        private static readonly string[] ScrewPat = { " OOO ", "OHHMO", "OHSMO", "OMSDO", " OOO " };

        private struct TierTheme
        {
            public Color32 rimSel, rimUnsel, hi, mid, crestFill, bodySel, bodyUnsel, glow, pipeHi, pipeMid, pipeLo;
        }

        private static TierTheme ThemeFor(int tier)
        {
            if (tier >= ChallengeCards.SinTier)
                return new TierTheme
                {
                    rimSel = new Color32(236, 72, 78, 255), rimUnsel = new Color32(134, 44, 52, 255),
                    hi = new Color32(252, 118, 108, 255), mid = new Color32(164, 34, 44, 255),
                    crestFill = new Color32(52, 14, 20, 255), bodySel = new Color32(34, 16, 21, 255), bodyUnsel = new Color32(24, 14, 18, 255),
                    glow = new Color32(228, 52, 64, 255),
                    pipeHi = new Color32(252, 118, 122, 255), pipeMid = new Color32(198, 42, 54, 255), pipeLo = new Color32(114, 20, 32, 255),
                };
            if (tier == 3)
                return new TierTheme
                {
                    rimSel = new Color32(238, 128, 72, 255), rimUnsel = new Color32(142, 82, 52, 255),
                    hi = new Color32(252, 166, 108, 255), mid = new Color32(172, 82, 42, 255),
                    crestFill = new Color32(52, 28, 18, 255), bodySel = new Color32(38, 25, 20, 255), bodyUnsel = new Color32(28, 21, 18, 255),
                    glow = new Color32(238, 118, 62, 255),
                    pipeHi = new Color32(246, 154, 86, 255), pipeMid = new Color32(186, 88, 42, 255), pipeLo = new Color32(108, 46, 22, 255),
                };
            if (tier == 2)
                return new TierTheme
                {
                    rimSel = new Color32(236, 188, 92, 255), rimUnsel = new Color32(130, 108, 68, 255),
                    hi = new Color32(248, 208, 110, 255), mid = new Color32(168, 116, 42, 255),
                    crestFill = new Color32(48, 36, 18, 255), bodySel = new Color32(36, 31, 22, 255), bodyUnsel = new Color32(27, 25, 20, 255),
                    glow = new Color32(236, 188, 92, 255),
                    pipeHi = new Color32(238, 198, 104, 255), pipeMid = new Color32(174, 128, 50, 255), pipeLo = new Color32(98, 70, 26, 255),
                };
            return new TierTheme
            {
                rimSel = new Color32(212, 192, 138, 255), rimUnsel = new Color32(118, 112, 98, 255),
                hi = new Color32(232, 214, 164, 255), mid = new Color32(140, 128, 102, 255),
                crestFill = new Color32(38, 38, 42, 255), bodySel = new Color32(33, 35, 33, 255), bodyUnsel = new Color32(26, 28, 27, 255),
                glow = new Color32(224, 204, 148, 255),
                pipeHi = new Color32(196, 184, 146, 255), pipeMid = new Color32(132, 124, 98, 255), pipeLo = new Color32(76, 72, 58, 255),
            };
        }

        // ── コールバック & テスト用フック ──
        public Action onBack;
        public Action onClose;
        public Action<string> onError;

        /// <summary>[確かめ用] EditMode テストで MetaProgressManager を生成せず状態だけ差し替える口。</summary>
        public MetaProgressState StateOverride;
        /// <summary>[確かめ用] 保存呼び出しをフックする口。</summary>
        public Action OnSaveOverride;

        internal static Func<KeyCode, bool> KeyDown = Input.GetKeyDown;
        internal static Func<int, bool> MouseHeld = Input.GetMouseButton;
        internal static Func<float> Wheel = () => Input.mouseScrollDelta.y;

        // ── アニメーション・操作状態 ──
        private const float TransDur = 0.24f, SinTransDur = 0.34f, AnimFrameStep = 0.025f;
        private float _animFromLv = -1f, _animT0 = -10f, _animLastDraw = -10f;
        private bool _animActive, _sinFlashActive;
        private bool _draggingGauge, _dragWarnedLocked;

        // ホバー状態: 0=整備盤, 1=閉じる, 2=▲, 3=▼, 4=整備へ戻る, 5=この難易度で確定
        private int _hoverBtn = -1;
        private int _hoverRow = -1;

        // 静的筐体キャッシュ (d が変わった時だけ再生成・毎フレームは Array.Copy のみ)
        private KitPix _chassisBuf;
        private int _chassisCachedD = -1;

        private MetaProgressState ActiveState => StateOverride ?? MetaProgressManager.Instance?.State;

        private void SaveState()
        {
            if (OnSaveOverride != null) { OnSaveOverride(); return; }
            MetaProgressManager.Instance?.Save();
        }

        // ── 実データ直結の純粋計算ヘルパ (C-1 再発防止・EditMode テスト共有) ──

        public static int MaxSelectable(MetaProgressState st)
            => Math.Min(ChallengeCards.MaxDifficulty, (st != null ? st.challengeBest : 0) + 1);

        public static int ClampedDifficulty(MetaProgressState st)
        {
            if (st == null) return 0;
            return Math.Max(0, Math.Min(st.challengeDifficulty, MaxSelectable(st)));
        }

        /// <summary>難易度 <paramref name="difficulty"/> における 5 スロット (0..4) の Tier 配列 (0=なし, 1..3, 4=大罪)。</summary>
        public static int[] SlotTiers(int difficulty)
        {
            var tiers = new int[ChallengeCards.Slots];
            var sch = ChallengeCards.Schedule(difficulty);
            for (int i = 0; i < sch.Count; i++)
            {
                int s = sch[i].slot;
                if (s >= 0 && s < tiers.Length) tiers[s] = sch[i].tier;
            }
            return tiers;
        }

        /// <summary>難易度 <paramref name="difficulty"/> の合計試練カード枚数。</summary>
        public static int CardCount(int difficulty) => ChallengeCards.Schedule(difficulty).Count;

        /// <summary>難易度 <paramref name="difficulty"/> の枚数＋Tier 内訳文字列 (例: <c>試練 3枚（I×3）</c>)。</summary>
        public static string FormatTierSummary(int difficulty)
        {
            var tiers = SlotTiers(difficulty);
            int c1 = 0, c2 = 0, c3 = 0, c4 = 0;
            for (int i = 0; i < tiers.Length; i++)
            {
                if (tiers[i] == 1) c1++;
                else if (tiers[i] == 2) c2++;
                else if (tiers[i] == 3) c3++;
                else if (tiers[i] >= ChallengeCards.SinTier) c4++;
            }
            int tot = c1 + c2 + c3 + c4;
            if (tot == 0) return "試練カードを引かない";
            var parts = new List<string>(4);
            if (c1 > 0) parts.Add("I×" + c1);
            if (c2 > 0) parts.Add("II×" + c2);
            if (c3 > 0) parts.Add("III×" + c3);
            if (c4 > 0) parts.Add("大罪×" + c4);
            return "試練 " + tot + "枚（" + string.Join("・", parts) + "）";
        }

        /// <summary>前段 <c>d-1</c> から <c>d</c> へ増えた／昇格したスロットの要約文とアクセント色。</summary>
        public static string FormatDiffSummary(int difficulty, out Color32 col)
        {
            int d = Mathf.Clamp(difficulty, 0, ChallengeCards.MaxDifficulty);
            if (d <= 0) { col = CFaint; return "基準設定"; }
            var prev = SlotTiers(d - 1);
            var cur = SlotTiers(d);
            var order = new List<int>(5);
            var groups = new Dictionary<int, List<string>>(5);
            int maxNew = 0;
            for (int s = 0; s < ChallengeCards.Slots; s++)
            {
                if (cur[s] <= prev[s]) continue;
                int key = (prev[s] << 4) | cur[s];
                if (!groups.TryGetValue(key, out var list))
                {
                    list = new List<string>(3);
                    groups[key] = list;
                    order.Add(key);
                }
                list.Add(ChallengeCards.SlotNames[s]);
                if (cur[s] > maxNew) maxNew = cur[s];
            }
            if (order.Count == 0) { col = CFaint; return "基準設定"; }
            var parts = new List<string>(order.Count);
            for (int i = 0; i < order.Count; i++)
            {
                int key = order[i];
                int oldT = key >> 4, newT = key & 0xF;
                string slotsS = string.Join("・", groups[key]);
                parts.Add(oldT == 0
                    ? "+ " + slotsS + " " + ChallengeCards.Roman(newT)
                    : "▲ " + slotsS + " " + ChallengeCards.Roman(oldT) + "→" + ChallengeCards.Roman(newT));
            }
            col = ThemeFor(maxNew).hi;
            return string.Join(" / ", parts);
        }

        // ── 低レベル色・ピクセル演算 ──

        private static int GaugeYOf(int k) => GaugeYBot - k * GaugeStep;

        private static RectInt GaugeRowRect(int k) => new RectInt(12, GaugeYOf(k) - 7, 78, 15);

        private static byte HashPx(int x, int y, int seed)
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
            h = (h ^ (h >> 13)) * 1274126177u;
            return (byte)((h ^ (h >> 16)) & 0xFFu);
        }

        private static Color32 MixC(Color32 a, Color32 b, float t)
        {
            t = Mathf.Clamp01(t);
            return new Color32(
                (byte)Mathf.RoundToInt(a.r + (b.r - a.r) * t),
                (byte)Mathf.RoundToInt(a.g + (b.g - a.g) * t),
                (byte)Mathf.RoundToInt(a.b + (b.b - a.b) * t), 255);
        }

        private static Color32 Darken(Color32 c, float k)
            => new Color32((byte)(c.r * k), (byte)(c.g * k), (byte)(c.b * k), 255);

        private static void BlendPx(KitPix p, int x, int y, Color32 c, float a)
        {
            if (a <= 0f || x < 0 || y < 0 || x >= p.w || y >= p.h) return;
            int idx = (p.h - 1 - y) * p.w + x;
            if (a >= 1f) { p.px[idx] = new Color32(c.r, c.g, c.b, 255); return; }
            var d = p.px[idx];
            p.px[idx] = new Color32(
                (byte)(d.r + (c.r - d.r) * a),
                (byte)(d.g + (c.g - d.g) * a),
                (byte)(d.b + (c.b - d.b) * a), 255);
        }

        private static void AddPx(KitPix p, int x, int y, Color32 c, float a)
        {
            if (a <= 0f || x < 0 || y < 0 || x >= p.w || y >= p.h) return;
            int idx = (p.h - 1 - y) * p.w + x;
            var d = p.px[idx];
            p.px[idx] = new Color32(
                (byte)Mathf.Min(255, d.r + (int)(c.r * a)),
                (byte)Mathf.Min(255, d.g + (int)(c.g * a)),
                (byte)Mathf.Min(255, d.b + (int)(c.b * a)), 255);
        }

        private static void BlendRect(KitPix p, int x, int y, int rw, int rh, Color32 c, float a)
        {
            int x0 = Mathf.Max(0, x), y0 = Mathf.Max(0, y);
            int x1 = Mathf.Min(p.w, x + rw), y1 = Mathf.Min(p.h, y + rh);
            for (int yy = y0; yy < y1; yy++)
                for (int xx = x0; xx < x1; xx++)
                    BlendPx(p, xx, yy, c, a);
        }

        private static void AddRect(KitPix p, int x, int y, int rw, int rh, Color32 c, float a)
        {
            int x0 = Mathf.Max(0, x), y0 = Mathf.Max(0, y);
            int x1 = Mathf.Min(p.w, x + rw), y1 = Mathf.Min(p.h, y + rh);
            for (int yy = y0; yy < y1; yy++)
                for (int xx = x0; xx < x1; xx++)
                    AddPx(p, xx, yy, c, a);
        }

        private static void Outline(KitPix p, int x, int y, int rw, int rh, Color32 c)
        {
            p.Rect(x, y, rw, 1, c);
            p.Rect(x, y + rh - 1, rw, 1, c);
            p.Rect(x, y, 1, rh, c);
            p.Rect(x + rw - 1, y, 1, rh, c);
        }

        // ── マテリアルランプ & 鋳鉄/真鍮プリミティブ (06 共通文法) ──

        private static Color32 IrOf(bool isSin, int lvl) => isSin
            ? (lvl == 0 ? Is0 : lvl == 1 ? Is1 : lvl == 2 ? Is2 : lvl == 3 ? Is3 : lvl == 4 ? Is4 : lvl == 5 ? Is5 : lvl == 6 ? Is6 : Is7)
            : (lvl == 0 ? Ir0 : lvl == 1 ? Ir1 : lvl == 2 ? Ir2 : lvl == 3 ? Ir3 : lvl == 4 ? Ir4 : lvl == 5 ? Ir5 : lvl == 6 ? Ir6 : Ir7);

        private static Color32 BrOf(bool isSin, int lvl) => isSin
            ? (lvl == 0 ? Cr0 : lvl == 1 ? Cr1 : lvl == 2 ? Cr2 : lvl == 3 ? Cr3 : lvl == 4 ? Cr4 : Cr5)
            : (lvl == 0 ? Br0 : lvl == 1 ? Br1 : lvl == 2 ? Br2 : lvl == 3 ? Br3 : lvl == 4 ? Br4 : Br5);

        private static Color32 SlOf(bool isSin, int lvl) => isSin
            ? (lvl == 0 ? Sls0 : lvl == 1 ? Sls1 : Sls2)
            : (lvl == 0 ? Sl0 : lvl == 1 ? Sl1 : Sl2);

        private static float WarmFactor(int x, int y, int d, bool isSin, float pulse)
        {
            float lx = (x - 14f) / 118f, ly = (y - 16f) / 70f;
            float wf = Mathf.Max(0f, 1f - Mathf.Sqrt(lx * lx + ly * ly));
            if (d >= 4 && !isSin)
            {
                float gy = 232f - d * 17f;
                float gx = (x - 45f) / 68f, gdy = (y - (gy + 232f) * 0.5f) / 105f;
                float gw = Mathf.Max(0f, 1f - Mathf.Sqrt(gx * gx + gdy * gdy));
                float bw = Mathf.Max(0f, (y - 190f) / 90f) * 0.55f;
                float hs = (d - 3f) / 6f;
                wf = Mathf.Max(wf, Mathf.Max(gw, bw) * hs * (0.78f + 0.14f * pulse));
            }
            else if (isSin)
            {
                float gx = (x - 45f) / 74f, gy = (y - 140f) / 120f;
                float gw = Mathf.Max(0f, 1f - Mathf.Sqrt(gx * gx + gy * gy)) * 0.72f;
                float sx = (x - 434f) / 92f, sy = (y - 170f) / 105f;
                float sw = Mathf.Max(0f, 1f - Mathf.Sqrt(sx * sx + sy * sy)) * 0.85f;
                wf = Mathf.Max(wf, Mathf.Max(gw, sw) * (0.75f + 0.25f * pulse));
            }
            return Mathf.Min(1f, wf);
        }

        private static Color32 IronLit(int x, int y, int level, int d, bool isSin, float pulse)
        {
            int lvl = Mathf.Clamp(level, 4, 7);
            Color32 cool = IrOf(isSin, lvl);
            Color32 warm;
            if (isSin)
                warm = lvl == 4 ? Isw4 : lvl == 5 ? Isw5 : lvl == 6 ? Isw6 : Isw7;
            else if (d >= 6)
                warm = lvl == 4 ? Ih4 : lvl == 5 ? Ih5 : lvl == 6 ? Ih6 : Ih7;
            else if (d >= 4)
            {
                float t = ((d - 3) / 3f) * 0.65f;
                Color32 wLamp = lvl == 4 ? Iw4 : lvl == 5 ? Iw5 : lvl == 6 ? Iw6 : Iw7;
                Color32 wHeat = lvl == 4 ? Ih4 : lvl == 5 ? Ih5 : lvl == 6 ? Ih6 : Ih7;
                warm = MixC(wLamp, wHeat, t);
            }
            else
                warm = lvl == 4 ? Iw4 : lvl == 5 ? Iw5 : lvl == 6 ? Iw6 : Iw7;

            float wf = WarmFactor(x, y, d, isSin, pulse);
            if (wf <= 0.04f) return cool;
            float thresh = (Bayer4[((y & 3) << 2) | (x & 3)] + 0.5f) / 16f;
            return wf > thresh ? warm : cool;
        }

        private static void FillIronPlate(KitPix p, int x, int y, int rw, int rh, int baseLvl, bool wear, int d, bool isSin, float pulse)
        {
            for (int yy = y; yy < y + rh; yy++)
                for (int xx = x; xx < x + rw; xx++)
                {
                    int lvl = baseLvl;
                    if (wear)
                    {
                        byte h = HashPx(xx, yy, 17);
                        byte hRow = HashPx(xx / 3, yy, 91);
                        if (h < 10) lvl = Mathf.Max(4, baseLvl - 1);
                        else if (h > 248) lvl = Mathf.Min(6, baseLvl + 1);
                        else if (hRow < 12 && (h & 3) == 0) lvl = Mathf.Max(4, baseLvl - 1);
                    }
                    p.Set(xx, yy, IronLit(xx, yy, lvl, d, isSin, pulse));
                }
        }

        private static void DrawRivet4x4(KitPix p, int cx, int cy, bool brass, int d, bool isSin, float pulse)
        {
            Color32 o = brass ? BrOf(isSin, 0) : IrOf(isSin, 3);
            Color32 hi = brass ? BrOf(isSin, 4) : IronLit(cx + 1, cy + 1, 7, d, isSin, pulse);
            Color32 mid = brass ? BrOf(isSin, 2) : IronLit(cx + 2, cy + 1, 5, d, isSin, pulse);
            Color32 lo = brass ? BrOf(isSin, 1) : IrOf(isSin, 4);
            p.Set(cx + 1, cy, o); p.Set(cx + 2, cy, o);
            p.Set(cx, cy + 1, o); p.Set(cx + 1, cy + 1, hi); p.Set(cx + 2, cy + 1, mid); p.Set(cx + 3, cy + 1, o);
            p.Set(cx, cy + 2, o); p.Set(cx + 1, cy + 2, mid); p.Set(cx + 2, cy + 2, lo); p.Set(cx + 3, cy + 2, o);
            p.Set(cx + 1, cy + 3, o); p.Set(cx + 2, cy + 3, o);
        }

        private static void DrawScrew5x5(KitPix p, int cx, int cy, bool brass, bool isSin)
        {
            Color32 o = brass ? BrOf(isSin, 0) : IrOf(isSin, 0);
            Color32 hi = brass ? BrOf(isSin, 4) : IrOf(isSin, 7);
            Color32 mid = brass ? BrOf(isSin, 3) : IrOf(isSin, 6);
            Color32 lo = brass ? BrOf(isSin, 1) : IrOf(isSin, 4);
            Color32 slot = IrOf(isSin, 0);
            for (int dy = 0; dy < 5; dy++)
                for (int dx = 0; dx < 5; dx++)
                {
                    char ch = ScrewPat[dy][dx];
                    if (ch == ' ') continue;
                    Color32 c = ((dx == 1 && dy == 3) || (dx == 2 && dy == 2) || (dx == 3 && dy == 1))
                        ? slot
                        : (ch == 'O' ? o : ch == 'H' ? hi : ch == 'M' ? mid : ch == 'D' ? lo : slot);
                    p.Set(cx + dx, cy + dy, c);
                }
        }

        private static void DrawLouverVents(KitPix p, int x, int y, int count, int slitH, int pitch, int d, bool isSin, float pulse)
        {
            Color32 i0 = IrOf(isSin, 0), i2 = IrOf(isSin, 2);
            for (int i = 0; i < count; i++)
            {
                int sx = x + i * pitch;
                p.Rect(sx, y, 2, slitH, i0);
                p.Rect(sx + 1, y + 1, 1, slitH - 1, i2);
                p.Rect(sx, y + slitH, 2, 1, IronLit(sx, y + slitH, 6, d, isSin, pulse));
                p.Rect(sx + 2, y, 1, slitH + 1, IronLit(sx + 2, y, 6, d, isSin, pulse));
            }
        }

        private static void DrawPilotLamp(KitPix p, int cx, int cy, bool isSin)
        {
            Color32 i0 = IrOf(isSin, 0), b1 = BrOf(isSin, 1), b2 = BrOf(isSin, 2), b4 = BrOf(isSin, 4);
            Color32 l0 = isSin ? Lps0 : Lp0, l1 = isSin ? Lps1 : Lp1, l2 = isSin ? Lps2 : Lp2, l3 = isSin ? Lps3 : Lp3;
            for (int dy = 0; dy < 7; dy++)
                for (int dx = 0; dx < 7; dx++)
                {
                    char ch = PilotLampPat[dy][dx];
                    if (ch == ' ') continue;
                    Color32 c;
                    if (ch == 'B') c = (dx + dy <= 4) ? b4 : ((dx + dy >= 8) ? b1 : b2);
                    else c = ch == 'O' ? i0 : ch == 'L' ? l1 : ch == 'H' ? l2 : ch == 'W' ? l3 : l0;
                    p.Set(cx + dx, cy + dy, c);
                }
        }

        private static void DrawBevelPanel(KitPix p, int x, int y, int rw, int rh, int bodyLvl, int chamfer, int d, bool isSin, float pulse)
        {
            Color32 i0 = IrOf(isSin, 0), i3 = IrOf(isSin, 3);
            for (int yy = 0; yy < rh; yy++)
                for (int xx = 0; xx < rw; xx++)
                {
                    int cTl = xx + yy, cTr = (rw - 1 - xx) + yy, cBl = xx + (rh - 1 - yy), cBr = (rw - 1 - xx) + (rh - 1 - yy);
                    int md = Mathf.Min(Mathf.Min(cTl, cTr), Mathf.Min(cBl, cBr));
                    if (md < chamfer) continue;
                    int wx = x + xx, wy = y + yy;
                    if (xx == 0 || xx == rw - 1 || yy == 0 || yy == rh - 1 || md == chamfer)
                        p.Set(wx, wy, i0);
                    else if (yy == 1 || xx == 1 || cTl == chamfer + 1)
                        p.Set(wx, wy, IronLit(wx, wy, 6, d, isSin, pulse));
                    else if (yy == rh - 2 || xx == rw - 2 || cBr == chamfer + 1)
                        p.Set(wx, wy, i3);
                    else if (yy == 2 || xx == 2)
                        p.Set(wx, wy, IronLit(wx, wy, bodyLvl, d, isSin, pulse));
                    else
                    {
                        byte h = HashPx(wx, wy, 33);
                        int lvl = h < 14 ? bodyLvl - 1 : (h > 246 ? bodyLvl + 1 : bodyLvl);
                        p.Set(wx, wy, IronLit(wx, wy, Mathf.Clamp(lvl, 4, 6), d, isSin, pulse));
                    }
                }
        }

        private static void DrawRecessedBay(KitPix p, int x, int y, int rw, int rh, int rim, bool slateGrain, int d, bool isSin, float pulse)
        {
            Color32 i0 = IrOf(isSin, 0), i3 = IrOf(isSin, 3);
            Color32 s0 = SlOf(isSin, 0), s1 = SlOf(isSin, 1), s2 = SlOf(isSin, 2);
            Outline(p, x, y, rw, rh, i0);
            FillIronPlate(p, x + 1, y + 1, rw - 2, rh - 2, 5, true, d, isSin, pulse);
            for (int xx = x + 1; xx < x + rw - 1; xx++)
            {
                p.Set(xx, y + 1, IronLit(xx, y + 1, 6, d, isSin, pulse));
                p.Set(xx, y + rh - 2, i3);
            }
            for (int yy = y + 1; yy < y + rh - 1; yy++)
            {
                p.Set(x + 1, yy, IronLit(x + 1, yy, 6, d, isSin, pulse));
                p.Set(x + rw - 2, yy, i3);
            }
            int ix = x + rim, iy = y + rim, iw = rw - 2 * rim, ih = rh - 2 * rim;
            Outline(p, ix - 1, iy - 1, iw + 2, ih + 2, i0);
            for (int xx = ix; xx < ix + iw; xx++)
            {
                p.Set(xx, iy - 2, i3);
                p.Set(xx, iy + ih + 1, IronLit(xx, iy + ih + 1, 6, d, isSin, pulse));
            }
            for (int yy = iy; yy < iy + ih; yy++)
            {
                p.Set(ix - 2, yy, i3);
                p.Set(ix + iw + 1, yy, IronLit(ix + iw + 1, yy, 6, d, isSin, pulse));
            }
            for (int yy = iy; yy < iy + ih; yy++)
            {
                int dyT = yy - iy;
                for (int xx = ix; xx < ix + iw; xx++)
                {
                    int dxL = xx - ix;
                    Color32 c = (dyT == 0 || dxL == 0) ? s0 : ((dyT == 1 || dxL == 1) ? s1 : (slateGrain && HashPx(xx, yy, 77) < 18 ? s2 : s1));
                    p.Set(xx, yy, c);
                }
            }
        }

        private static void DrawCornerBracket(KitPix p, int x, int y, int corner, int size, int arm, bool brass, int d, bool isSin, float pulse)
        {
            // corner: 0=tl, 1=tr, 2=bl, 3=br
            int sx = (corner == 0 || corner == 2) ? 1 : -1;
            int sy = (corner == 0 || corner == 1) ? 1 : -1;
            int padDiag = arm + 4;
            bool InsideUv(int u, int v)
            {
                if (u < 0 || v < 0 || u >= size || v >= size) return false;
                if (!(u < arm || v < arm || (u + v) < padDiag)) return false;
                if (u + v < 2) return false;
                if ((u == size - 1 && v == arm - 1) || (v == size - 1 && u == arm - 1)) return false;
                return true;
            }
            bool InsideW(int wx, int wy) => InsideUv((wx - x) * sx, (wy - y) * sy);

            Color32 i0 = IrOf(isSin, 0), i3 = IrOf(isSin, 3);
            Color32 b1 = BrOf(isSin, 1), b2 = BrOf(isSin, 2), b3 = BrOf(isSin, 3), b4 = BrOf(isSin, 4);
            for (int v = 0; v < size; v++)
                for (int u = 0; u < size; u++)
                {
                    if (!InsideUv(u, v)) continue;
                    int wx = x + u * sx, wy = y + v * sy;
                    if (!(InsideW(wx - 1, wy) && InsideW(wx + 1, wy) && InsideW(wx, wy - 1) && InsideW(wx, wy + 1)))
                    {
                        p.Set(wx, wy, i0);
                        continue;
                    }
                    bool tl = !InsideW(wx, wy - 2) || !InsideW(wx - 2, wy);
                    bool br = !InsideW(wx, wy + 2) || !InsideW(wx + 2, wy);
                    Color32 c;
                    if (brass)
                        c = (tl && !br) ? ((u + v <= 5 && corner == 0) ? b4 : b3) : ((br && !tl) ? b1 : b2);
                    else
                        c = (tl && !br) ? IronLit(wx, wy, 6, d, isSin, pulse) : ((br && !tl) ? i3 : IronLit(wx, wy, 5, d, isSin, pulse));
                    p.Set(wx, wy, c);
                }

            if (size >= 13 && brass) DrawScrew5x5(p, x + 4 * sx - 2, y + 4 * sy - 2, true, isSin);
            else DrawRivet4x4(p, sx == 1 ? x + 2 : x - 5, sy == 1 ? y + 2 : y - 5, brass, d, isSin, pulse);
        }

        private enum BtnStyle { Normal, Primary, Active, Off, Gauge }

        private static void DrawHardwareBtn(KitPix p, int x, int y, int rw, int rh, BtnStyle state, bool rivet, int d, bool isSin, float pulse, bool hover = false)
        {
            Color32 topC, botC, hiC, loC, studC;
            if (isSin)
            {
                switch (state)
                {
                    case BtnStyle.Primary:
                        topC = hover ? new Color32(142, 36, 46, 255) : new Color32(118, 28, 36, 255);
                        botC = hover ? new Color32(94, 22, 30, 255) : new Color32(76, 18, 24, 255);
                        hiC = hover ? Cr5 : Cr4; loC = Cr0; studC = Cr5; break;
                    case BtnStyle.Active:
                        topC = new Color32(92, 24, 34, 255); botC = new Color32(60, 16, 22, 255);
                        hiC = Cr4; loC = Cr0; studC = Cr4; break;
                    case BtnStyle.Off:
                        topC = Is3; botC = Is2; hiC = Is4; loC = Is0; studC = Is4; break;
                    case BtnStyle.Gauge:
                        topC = Sls1; botC = Sls0; hiC = Is4; loC = Sls0; studC = Cr2; break;
                    default:
                        topC = hover ? Is6 : Is5; botC = hover ? Is5 : Is4;
                        hiC = hover ? Cr3 : Is6; loC = Is3; studC = hover ? Cr4 : Cr2; break;
                }
            }
            else
            {
                switch (state)
                {
                    case BtnStyle.Primary:
                        topC = hover ? new Color32(118, 86, 36, 255) : new Color32(96, 70, 28, 255);
                        botC = hover ? new Color32(82, 58, 22, 255) : new Color32(66, 46, 18, 255);
                        hiC = hover ? Br5 : Br4; loC = Br0; studC = Br5; break;
                    case BtnStyle.Active:
                        topC = new Color32(84, 64, 32, 255); botC = new Color32(58, 43, 21, 255);
                        hiC = Br4; loC = Br0; studC = Br4; break;
                    case BtnStyle.Off:
                        topC = Ir3; botC = Ir2; hiC = Ir4; loC = Ir0; studC = Ir4; break;
                    case BtnStyle.Gauge:
                        topC = Sl1; botC = Sl0; hiC = Ir4; loC = Sl0; studC = Br2; break;
                    default:
                        topC = hover ? Ir6 : Ir5; botC = hover ? Ir5 : Ir4;
                        hiC = hover ? Br3 : Ir6; loC = Ir3; studC = hover ? Br4 : Br2; break;
                }
            }

            Color32 i0 = IrOf(isSin, 0);
            if (state != BtnStyle.Gauge)
            {
                p.Rect(x + 1, y + rh, rw, 1, i0);
                p.Rect(x + rw, y + 1, 1, rh, i0);
            }
            int half = rh / 2;
            for (int yy = 0; yy < rh; yy++)
            {
                bool isTop = yy < half;
                int wy = y + yy;
                for (int xx = 0; xx < rw; xx++)
                {
                    if ((xx == 0 || xx == rw - 1) && (yy == 0 || yy == rh - 1)) continue;
                    int wx = x + xx;
                    if (xx == 0 || xx == rw - 1 || yy == 0 || yy == rh - 1) p.Set(wx, wy, i0);
                    else if (yy == 1 || xx == 1) p.Set(wx, wy, state == BtnStyle.Gauge ? loC : hiC);
                    else if (yy == rh - 2 || xx == rw - 2) p.Set(wx, wy, state == BtnStyle.Gauge ? hiC : loC);
                    else
                    {
                        Color32 c = (state == BtnStyle.Normal && !hover)
                            ? IronLit(wx, wy, isTop ? 5 : 4, d, isSin, pulse)
                            : (isTop ? topC : botC);
                        if ((state == BtnStyle.Normal || state == BtnStyle.Primary) && HashPx(wx, wy, 55) < 8) c = botC;
                        p.Set(wx, wy, c);
                    }
                }
            }
            if (rivet && rw >= 16 && rh >= 14)
            {
                p.Set(x + 2, y + 2, studC); p.Set(x + rw - 3, y + 2, studC);
                p.Set(x + 2, y + rh - 3, studC); p.Set(x + rw - 3, y + rh - 3, studC);
            }
        }

        private static void DrawBayerRadialGlow(KitPix p, int cx, int cy, int rx, int ry, Color32 colA, Color32 colB, float strength)
        {
            int y0 = Mathf.Max(0, cy - ry), y1 = Mathf.Min(p.h - 1, cy + ry);
            int x0 = Mathf.Max(0, cx - rx), x1 = Mathf.Min(p.w - 1, cx + rx);
            float invRx = 1f / Mathf.Max(1, rx), invRy = 1f / Mathf.Max(1, ry);
            for (int yy = y0; yy <= y1; yy++)
            {
                float dy = (yy - cy) * invRy;
                int rowBay = (yy & 3) << 2;
                for (int xx = x0; xx <= x1; xx++)
                {
                    float dx = (xx - cx) * invRx;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (dist >= 1f) continue;
                    float k = (1f - dist) * strength;
                    float thresh = (Bayer4[rowBay | (xx & 3)] + 0.5f) / 16f;
                    if (k > thresh) p.Set(xx, yy, k > thresh + 0.35f ? colA : colB);
                }
            }
        }

        private static void DrawDiamondCrest(KitPix p, int cx, int cy, int r, int tier, string roman, Color32 hiCol, Color32 edge)
        {
            var th = ThemeFor(tier);
            for (int dy = -r - 1; dy <= r + 1; dy++)
                for (int dx = -r - 1; dx <= r + 1; dx++)
                {
                    int md = Mathf.Abs(dx) + Mathf.Abs(dy);
                    if (md > r + 1) continue;
                    Color32 col = md == r + 1 ? edge : md == r ? hiCol : md == r - 1 ? th.mid : th.crestFill;
                    p.Set(cx + dx, cy + dy, col);
                }
            int pips = Mathf.Clamp(tier, 1, 4);
            int pw = pips * 4 - 2;
            for (int k = 0; k < pips; k++)
            {
                p.Rect(cx - pw / 2 + k * 4 - 1, cy - r - 5, 4, 4, edge);
                p.Rect(cx - pw / 2 + k * 4, cy - r - 4, 2, 2, hiCol);
            }
            int rw = Game2DJpFont.Width(roman);
            DrawTextShadow(p, roman, cx - rw / 2 + 1, cy - 6, hiCol, edge);
        }

        private static void DrawOrnateDivider(KitPix p, int x0, int x1, int y, Color32 lineCol, Color32 accent, Color32 edge)
        {
            int cx = (x0 + x1) / 2;
            p.Rect(x0, y, x1 - x0, 1, lineCol);
            p.Rect(x0, y + 1, x1 - x0, 1, edge);
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    int md = Mathf.Abs(dx) + Mathf.Abs(dy);
                    if (md <= 2) p.Set(cx + dx, y + dy, md <= 1 ? accent : lineCol);
                }
        }

        private static void DrawUiLockShaded(KitPix p, int ox, int oy, Color32 colHi, Color32 colBody, Color32 colDark, Color32 edge)
        {
            var ic = Game2DKit.UiIcon("lock");
            if (ic == null) { p.LockIcon(ox, oy, colBody); return; }
            for (int y = 0; y < ic.h; y++)
                for (int x = 0; x < ic.w; x++)
                    if (ic.px[y * ic.w + x].a >= 128)
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                                if (dx != 0 || dy != 0) p.Set(ox + x + dx, oy + y + dy, edge);
            for (int y = 0; y < ic.h; y++)
                for (int x = 0; x < ic.w; x++)
                {
                    if (ic.px[y * ic.w + x].a < 128) continue;
                    Color32 c;
                    if (y <= 3) c = y <= 2 ? colHi : colBody;
                    else if (x == 4 && (y == 6 || y == 7)) c = edge;
                    else if (y == 4 || x == 1) c = colHi;
                    else if (y >= 8 || x >= 7) c = colDark;
                    else c = colBody;
                    p.Set(ox + x, oy + y, c);
                }
        }

        private static void DrawKeycap(KitPix p, int x, int y, int w, int h, bool up, Color32 activeCol, bool isSin)
        {
            Color32 edge = IrOf(isSin, 0), topC = IrOf(isSin, 5), botC = IrOf(isSin, 4), hi = IrOf(isSin, 6), lo = IrOf(isSin, 3);
            p.Box(x, y, w, h, topC, edge);
            p.Rect(x + 1, y + h / 2, w - 2, h - h / 2 - 1, botC);
            p.Rect(x + 1, y + 1, w - 2, 1, hi);
            p.Rect(x + 1, y + 1, 1, h - 2, hi);
            p.Rect(x + 1, y + h - 2, w - 2, 1, lo);
            p.Rect(x + w - 2, y + 1, 1, h - 2, lo);
            int cx = x + w / 2, cy = y + h / 2;
            if (up)
            {
                // 5x3 ▲ (shadow then foreground)
                for (int row = 0; row < 3; row++)
                    for (int dx = -row; dx <= row; dx++)
                        p.Set(cx + dx, cy - 1 + row + 1, edge);
                for (int row = 0; row < 3; row++)
                    for (int dx = -row; dx <= row; dx++)
                        p.Set(cx + dx, cy - 1 + row, activeCol);
            }
            else
            {
                // 5x3 ▼ (shadow then foreground)
                for (int row = 0; row < 3; row++)
                    for (int dx = -(2 - row); dx <= (2 - row); dx++)
                        p.Set(cx + dx, cy - 1 + row + 1, edge);
                for (int row = 0; row < 3; row++)
                    for (int dx = -(2 - row); dx <= (2 - row); dx++)
                        p.Set(cx + dx, cy - 1 + row, activeCol);
            }
        }

        private static void DrawPattern(KitPix p, string[] pat, int ox, int oy, Color32 colH, Color32 colM, Color32 colC, Color32 edge)
        {
            for (int j = 0; j < pat.Length; j++)
                for (int i = 0; i < pat[j].Length; i++)
                    if (pat[j][i] != '.')
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                                if (dx != 0 || dy != 0) p.Set(ox + i + dx, oy + j + dy, edge);
            for (int j = 0; j < pat.Length; j++)
                for (int i = 0; i < pat[j].Length; i++)
                {
                    char ch = pat[j][i];
                    if (ch == '.') continue;
                    p.Set(ox + i, oy + j, ch == 'H' ? colH : (ch == 'M' ? colM : colC));
                }
        }

        // ── 文字描画 (影・1px 輪郭・2× 縦グラデーション輪郭) ──

        private static int DrawTextShadow(KitPix p, string s, int x, int y, Color32 col, Color32 shCol)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            Game2DJpFont.Draw((px, py) => p.Set(px + 1, py + 1, shCol), s, x, y);
            return Game2DJpFont.Draw(p, s, x, y, col);
        }

        private static int DrawTextShadowC(KitPix p, string s, int cx, int y, Color32 col, Color32 shCol)
            => DrawTextShadow(p, s, cx - Game2DJpFont.Width(s) / 2, y, col, shCol);

        private static int DrawTextShadowR(KitPix p, string s, int right, int y, Color32 col, Color32 shCol)
            => DrawTextShadow(p, s, right - Game2DJpFont.Width(s), y, col, shCol);

        private static int DrawTextOutline(KitPix p, string s, int x, int y, Color32 col, Color32 outCol)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            Game2DJpFont.Draw((px, py) =>
            {
                for (int oy = -1; oy <= 1; oy++)
                    for (int ox = -1; ox <= 1; ox++)
                        if (ox != 0 || oy != 0) p.Set(px + ox, py + oy, outCol);
            }, s, x, y);
            return Game2DJpFont.Draw(p, s, x, y, col);
        }

        private static int DrawTextOutlineC(KitPix p, string s, int cx, int y, Color32 col, Color32 outCol)
            => DrawTextOutline(p, s, cx - Game2DJpFont.Width(s) / 2, y, col, outCol);

        private static int DrawTextOutlineR(KitPix p, string s, int right, int y, Color32 col, Color32 outCol)
            => DrawTextOutline(p, s, right - Game2DJpFont.Width(s), y, col, outCol);

        private static int DrawText2xGradOutline(KitPix p, string s, int x, int y, Color32 colTop, Color32 colBot, Color32 outCol)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            Color32 colMid = MixC(colTop, colBot, 0.45f);
            // Pass 1: 1px outer outline around 2x scaled dots
            int cx = x;
            for (int n = 0; n < s.Length; n++)
            {
                int ox = cx;
                string chS = s[n].ToString();
                Game2DJpFont.Draw((px, py) =>
                {
                    int bx = ox + (px - ox) * 2, by = y + (py - y) * 2;
                    for (int dy = -1; dy <= 2; dy++)
                        for (int dx = -1; dx <= 2; dx++)
                            p.Set(bx + dx, by + dy, outCol);
                }, chS, ox, y);
                cx += Game2DJpFont.Advance(s[n]) * 2;
            }
            // Pass 2: 2x scaled gradient dots
            cx = x;
            for (int n = 0; n < s.Length; n++)
            {
                int ox = cx;
                string chS = s[n].ToString();
                Game2DJpFont.Draw((px, py) =>
                {
                    int ry = py - y;
                    Color32 c = ry <= 4 ? colTop : (ry <= 7 ? colMid : colBot);
                    p.Rect(ox + (px - ox) * 2, y + ry * 2, 2, 2, c);
                }, chS, ox, y);
                cx += Game2DJpFont.Advance(s[n]) * 2;
            }
            return cx - x;
        }

        // ── 静的筐体キャッシュ構築 (d 変更時のみ 1 回) ──

        private void EnsureChassisCache(int d)
        {
            if (_chassisBuf != null && _chassisCachedD == d) return;
            if (_chassisBuf == null) _chassisBuf = new KitPix(W, H);
            _chassisCachedD = d;

            var cv = _chassisBuf;
            bool isSin = d >= ChallengeCards.MaxDifficulty;
            const float staticPulse = 0.5f;
            Color32 i0 = IrOf(isSin, 0), i1 = IrOf(isSin, 1), i2 = IrOf(isSin, 2), i3 = IrOf(isSin, 3), i4 = IrOf(isSin, 4), i5 = IrOf(isSin, 5);

            // 0) 外筐・ベベル・内堀
            FillIronPlate(cv, 0, 0, W, H, 4, true, d, isSin, staticPulse);
            Outline(cv, 0, 0, W, H, i0);
            for (int xx = 1; xx < W - 1; xx++)
            {
                cv.Set(xx, 1, IronLit(xx, 1, 6, d, isSin, staticPulse));
                cv.Set(xx, 2, IronLit(xx, 2, 5, d, isSin, staticPulse));
                cv.Set(xx, H - 2, i3);
                cv.Set(xx, H - 3, i3);
            }
            for (int yy = 1; yy < H - 1; yy++)
            {
                cv.Set(1, yy, IronLit(1, yy, 6, d, isSin, staticPulse));
                cv.Set(2, yy, IronLit(2, yy, 5, d, isSin, staticPulse));
                cv.Set(W - 2, yy, i3);
                cv.Set(W - 3, yy, i3);
            }
            Outline(cv, 4, 4, W - 8, H - 8, i0);
            cv.Rect(5, 5, W - 10, H - 10, i2);

            // 1) 上部リベット顔面プレート + パイロットランプ + ルーバー + 古真鍮トリム帯
            DrawBevelPanel(cv, 6, 6, 468, 22, 5, 1, d, isSin, staticPulse);
            DrawPilotLamp(cv, 9, 13, isSin);
            for (int si = 0; si < HeaderSeamXs.Length; si++)
            {
                int sx = HeaderSeamXs[si];
                cv.Rect(sx, 7, 1, 20, i0);
                cv.Rect(sx + 1, 7, 1, 20, IronLit(sx + 1, 14, 6, d, isSin, staticPulse));
            }
            DrawRivet4x4(cv, 309, 8, false, d, isSin, staticPulse);
            DrawRivet4x4(cv, 309, 22, false, d, isSin, staticPulse);
            DrawLouverVents(cv, 319, 12, 5, 9, 4, d, isSin, staticPulse);
            DrawLouverVents(cv, 346, 12, 5, 9, 4, d, isSin, staticPulse);
            DrawRivet4x4(cv, 372, 8, false, d, isSin, staticPulse);
            DrawRivet4x4(cv, 372, 22, false, d, isSin, staticPulse);
            DrawRivet4x4(cv, 467, 8, true, d, isSin, staticPulse);
            DrawRivet4x4(cv, 467, 22, true, d, isSin, staticPulse);

            cv.Rect(6, 28, 468, 1, i0);
            for (int xx = 7; xx < 473; xx++)
            {
                float wf = WarmFactor(xx, 29, d, isSin, staticPulse);
                int bay = Bayer4[((29 & 3) << 2) | (xx & 3)];
                Color32 cTop = wf > 0.60f
                    ? (bay < 8 ? BrOf(isSin, 5) : BrOf(isSin, 4))
                    : (wf > 0.25f ? (bay < 10 ? BrOf(isSin, 4) : BrOf(isSin, 3)) : (xx % 7 != 0 ? BrOf(isSin, 3) : BrOf(isSin, 2)));
                cv.Set(xx, 29, cTop);
                cv.Set(xx, 30, wf < 0.45f ? BrOf(isSin, 1) : BrOf(isSin, 2));
            }
            cv.Rect(6, 31, 468, 1, i0);

            // 2) 左列: 計器凹スレート井戸 + 4 隅鉄金具
            DrawRecessedBay(cv, 6, 34, 90, 230, 4, true, d, isSin, staticPulse);
            DrawCornerBracket(cv, 7, 35, 0, 10, 4, false, d, isSin, staticPulse);
            DrawCornerBracket(cv, 94, 35, 1, 10, 4, false, d, isSin, staticPulse);
            DrawCornerBracket(cv, 7, 262, 2, 10, 4, false, d, isSin, staticPulse);
            DrawCornerBracket(cv, 94, 262, 3, 10, 4, false, d, isSin, staticPulse);

            // 3) 右上: リードアウト凹スレート井戸 + 4 隅真鍮金具
            DrawRecessedBay(cv, 100, 34, 374, 53, 4, true, d, isSin, staticPulse);
            DrawCornerBracket(cv, 101, 35, 0, 10, 4, true, d, isSin, staticPulse);
            DrawCornerBracket(cv, 472, 35, 1, 10, 4, true, d, isSin, staticPulse);
            DrawCornerBracket(cv, 101, 85, 2, 10, 4, true, d, isSin, staticPulse);
            DrawCornerBracket(cv, 472, 85, 3, 10, 4, true, d, isSin, staticPulse);

            // 4) 直交配線溝 + 消灯暗鉄パイプベース
            cv.Rect(96, 89, 377, 11, i2);
            cv.Rect(96, 89, 377, 1, i0);
            cv.Rect(96, 99, 377, 1, IronLit(280, 99, 6, d, isSin, staticPulse));
            for (int xx = 97; xx <= SlotCxs[4] + 1; xx++)
            {
                cv.Set(xx, BusY - 2, i0);
                cv.Set(xx, BusY - 1, i5);
                cv.Set(xx, BusY, i4);
                cv.Set(xx, BusY + 1, i3);
                cv.Set(xx, BusY + 2, i0);
                cv.Set(xx, BusY + 3, i1);
            }
            for (int i = 0; i < ChallengeCards.Slots; i++)
            {
                int cx = SlotCxs[i];
                for (int yy = BusY; yy <= 102; yy++)
                {
                    cv.Set(cx - 2, yy, i0);
                    cv.Set(cx - 1, yy, i5);
                    cv.Set(cx, yy, i4);
                    cv.Set(cx + 1, yy, i3);
                    cv.Set(cx + 2, yy, i0);
                }
            }

            // 5) 中下: 5 連ソケットデッキ
            DrawBevelPanel(cv, 100, 101, 374, 137, 4, 1, d, isSin, staticPulse);
            Color32 br3 = BrOf(isSin, 3);
            cv.Set(102, 103, br3); cv.Set(470, 103, br3); cv.Set(102, 234, br3); cv.Set(470, 234, br3);

            // 6) 下部操作バー + 中央キー案内溝
            DrawBevelPanel(cv, 100, 240, 374, 24, 4, 1, d, isSin, staticPulse);
            cv.Rect(182, 243, 180, 17, SlOf(isSin, 1));
            cv.Rect(182, 243, 180, 1, SlOf(isSin, 0));
            cv.Rect(182, 259, 180, 1, IronLit(270, 259, 6, d, isSin, staticPulse));
        }

        // ============================================================
        //  描画エントリ (IModalCanvas.Draw)
        // ============================================================

        public bool Draw(KitPix p, RectInt area, int glintTick)
        {
            var st = ActiveState;
            int best = st != null ? Mathf.Clamp(st.challengeBest, 0, ChallengeCards.MaxDifficulty) : 0;
            int maxSel = Math.Min(ChallengeCards.MaxDifficulty, best + 1);
            int d = st != null ? Mathf.Clamp(st.challengeDifficulty, 0, maxSel) : 0;
            bool isSin = d >= ChallengeCards.MaxDifficulty;

            // アニメーション時刻 (PlayMode は実時間・EditMode テストは glintTick で決定論駆動)
            float animT = Application.isPlaying ? Time.unscaledTime : glintTick * 0.125f;
            float pulse = 0.5f + 0.5f * Mathf.Sin(animT * 5.2f);

            float gaugeFillLv = d;
            float promoT = 1f;
            float flashA = 0f;
            if (_animActive)
            {
                float dur = _sinFlashActive ? SinTransDur : TransDur;
                float u = Mathf.Clamp01((Time.unscaledTime - _animT0) / dur);
                float inv = 1f - u;
                float ease = 1f - inv * inv * inv;
                gaugeFillLv = Mathf.Lerp(_animFromLv < 0f ? d : _animFromLv, d, ease);
                promoT = u;
                flashA = _sinFlashActive ? Mathf.Max(0f, 1f - u * 1.45f) : 0f;
                if (u >= 1f)
                {
                    _animActive = false;
                    _sinFlashActive = false;
                    gaugeFillLv = d;
                    promoT = 1f;
                    flashA = 0f;
                }
            }

            EnsureChassisCache(d);
            if (p.w == W && p.h == H)
                Array.Copy(_chassisBuf.px, p.px, W * H);
            else
                p.Rect(0, 0, p.w, p.h, IrOf(isSin, 0));

            Color32 i0 = IrOf(isSin, 0), i2 = IrOf(isSin, 2), i3 = IrOf(isSin, 3), i4 = IrOf(isSin, 4), i5 = IrOf(isSin, 5), i6 = IrOf(isSin, 6);
            Color32 br1 = BrOf(isSin, 1), br2 = BrOf(isSin, 2), br3 = BrOf(isSin, 3), br4 = BrOf(isSin, 4), br5 = BrOf(isSin, 5);
            Color32 sl0 = SlOf(isSin, 0), sl1 = SlOf(isSin, 1), sl2 = SlOf(isSin, 2);

            var sch = SlotTiers(d);
            var prevSch = d > 0 ? SlotTiers(d - 1) : null;

            // ── 1) 上部ヘッダボタン＆最高記録窓 ──
            DrawHardwareBtn(p, MetaTabRect.x, MetaTabRect.y, MetaTabRect.width, MetaTabRect.height, BtnStyle.Normal, true, d, isSin, pulse, hover: _hoverBtn == 0);
            DrawTextShadowC(p, "整備盤", MetaTabRect.x + MetaTabRect.width / 2, TopY + 3, _hoverBtn == 0 ? CIvory : CDim, i0);

            const int chW = 76;
            DrawHardwareBtn(p, 79, TopY, chW, TopH, BtnStyle.Active, true, d, isSin, pulse);
            string tCh = "挑戦 ", tLv = "Lv." + d;
            int tChW = Game2DJpFont.Width(tCh), tLvW = Game2DJpFont.Width(tLv);
            int cx0 = 79 + (chW - (tChW + tLvW)) / 2;
            DrawTextShadow(p, tCh, cx0, TopY + 3, CIvory, i0);
            DrawTextShadow(p, tLv, cx0 + tChW, TopY + 3, isSin ? new Color32(255, 168, 164, 255) : (d > 0 ? CAmber : CInk), i0);

            DrawHardwareBtn(p, 164, TopY, 134, TopH, BtnStyle.Gauge, false, d, isSin, pulse);
            Color32 dCol = isSin ? new Color32(255, 134, 130, 255) : CAmber;
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    if (Mathf.Abs(dx) + Mathf.Abs(dy) <= 2)
                        p.Set(172 + dx, TopY + 8 + dy, Mathf.Abs(dx) + Mathf.Abs(dy) <= 1 ? dCol : i0);
            int rx = 178;
            rx += DrawTextShadow(p, "最高記録 Lv." + best, rx, TopY + 3, dCol, i0);
            string capTxt = maxSel >= ChallengeCards.MaxDifficulty ? " (全解放)" : " (上限" + maxSel + ")";
            Game2DJpFont.Draw(p, capTxt, rx, TopY + 3, CDim);

            DrawHardwareBtn(p, CloseBtnRect.x, CloseBtnRect.y, CloseBtnRect.width, CloseBtnRect.height, BtnStyle.Normal, true, d, isSin, pulse, hover: _hoverBtn == 1);
            DrawTextShadowC(p, KeyGlyph.Esc + " 閉じる", CloseBtnRect.x + CloseBtnRect.width / 2, TopY + 3, CIvory, i0);
            p.HelpChip(HelpBtnRect, _hoverBtn == 6);

            // ── 2) 左列: 縦型ガラス＋真鍮 危険度計器 (0..10) ──
            bool upOn = d < maxSel;
            bool dnOn = d > 0;
            DrawHardwareBtn(p, UpBtnRect.x, UpBtnRect.y, UpBtnRect.width, UpBtnRect.height, upOn ? BtnStyle.Normal : BtnStyle.Off, false, d, isSin, pulse, hover: upOn && _hoverBtn == 2);
            Color32 upH = isSin ? new Color32(118, 62, 68, 255) : (upOn ? new Color32(248, 206, 110, 255) : new Color32(78, 78, 76, 255));
            Color32 upM = isSin ? new Color32(64, 32, 36, 255) : (upOn ? new Color32(166, 116, 46, 255) : new Color32(46, 46, 46, 255));
            DrawPattern(p, ArrowUp7x4, 48, 44, upH, upM, upH, i0);

            DrawHardwareBtn(p, DnBtnRect.x, DnBtnRect.y, DnBtnRect.width, DnBtnRect.height, dnOn ? BtnStyle.Normal : BtnStyle.Off, false, d, isSin, pulse, hover: dnOn && _hoverBtn == 3);
            Color32 dnH = isSin ? new Color32(248, 126, 122, 255) : (dnOn ? new Color32(248, 206, 110, 255) : new Color32(78, 78, 76, 255));
            Color32 dnM = isSin ? new Color32(168, 46, 54, 255) : (dnOn ? new Color32(166, 116, 46, 255) : new Color32(46, 46, 46, 255));
            DrawPattern(p, ArrowDn7x4, 48, 250, dnH, dnM, dnH, i0);

            // スレート背面へ滲む Bayer 4×4 秩序ディザ熱光
            if (isSin)
            {
                for (int yy = GlassTop - 4; yy < GlassBot + 4; yy++)
                {
                    int rowBay = (yy & 3) << 2;
                    for (int xx = 13; xx < 90; xx++)
                    {
                        float dist = Mathf.Abs(xx - TubeCx) / 28f;
                        if (dist < 1f)
                        {
                            float k = (1f - dist) * (0.58f + 0.20f * pulse);
                            if (k > (Bayer4[rowBay | (xx & 3)] + 0.5f) / 16f)
                                p.Set(xx, yy, dist < 0.45f ? new Color32(56, 16, 26, 255) : new Color32(34, 12, 22, 255));
                        }
                    }
                }
            }
            else if (d >= 4)
            {
                int fillYGlow = Mathf.RoundToInt(GaugeYBot - gaugeFillLv * GaugeStep);
                float hs = (d - 3f) / 6f;
                float denom = 18f + hs * 10f;
                int yStart = Mathf.Max(GlassTop, fillYGlow - 6);
                Color32 glowC = d >= 7 ? new Color32(54, 24, 16, 255) : new Color32(44, 28, 16, 255);
                for (int yy = yStart; yy < GlassBot + 2; yy++)
                {
                    int rowBay = (yy & 3) << 2;
                    for (int xx = 18; xx < 74; xx++)
                    {
                        float dist = Mathf.Abs(xx - TubeCx) / denom;
                        if (dist < 1f)
                        {
                            float k = (1f - dist) * hs * (0.48f + 0.12f * pulse);
                            if (k > (Bayer4[rowBay | (xx & 3)] + 0.5f) / 16f) p.Set(xx, yy, glowC);
                        }
                    }
                }
            }

            // ホバー行 (選択可能かつ非選択) の控えめな案内帯
            if (_hoverRow >= 0 && _hoverRow <= maxSel && _hoverRow != d)
            {
                int yh = GaugeYOf(_hoverRow);
                BlendRect(p, 12, yh - 6, 78, 13, isSin ? Cr2 : Ir6, 0.24f);
            }

            // 選択行のハイライト帯
            int ya = GaugeYOf(d);
            if (isSin)
            {
                p.Rect(12, ya - 6, 78, 13, new Color32(66, 18, 26, 255));
                p.Rect(12, ya - 6, 78, 1, Cr3);
                p.Rect(12, ya + 6, 78, 1, Cr1);
            }
            else if (d >= 4)
            {
                p.Rect(12, ya - 6, 78, 13, new Color32(48, 34, 20, 255));
                p.Rect(12, ya - 6, 78, 1, Br3);
                p.Rect(12, ya + 6, 78, 1, Br1);
            }
            else
            {
                p.Rect(12, ya - 6, 78, 13, new Color32(32, 34, 36, 255));
                p.Rect(12, ya - 6, 78, 1, Ir6);
                p.Rect(12, ya + 6, 78, 1, Ir3);
            }

            // ガラス管ハウジング (x=39..51, 内径 9px, 発光柱 7px)
            p.Box(39, GlassTop - 1, 13, GlassBot - GlassTop + 3, i3, i0);
            p.Rect(40, GlassTop, 11, GlassBot - GlassTop + 1, i0);
            p.Rect(41, GlassTop, 9, GlassBot - GlassTop + 1, new Color32(10, 11, 14, 255));

            int fillTopY = gaugeFillLv >= 9.95f ? GlassTop : Mathf.Clamp(Mathf.RoundToInt(GaugeYBot - gaugeFillLv * GaugeStep), GlassTop, GaugeYBot);
            if (gaugeFillLv <= 0.05f)
            {
                p.Rect(TubeCx - 1, GaugeYBot - 1, 3, 3, new Color32(96, 112, 128, 255));
                p.Set(TubeCx, GaugeYBot, new Color32(186, 204, 222, 255));
            }
            else
            {
                float invSpan = 1f / Mathf.Max(1, GlassBot - fillTopY);
                for (int yy = fillTopY; yy <= GlassBot; yy++)
                {
                    float t = 1f - (yy - fillTopY) * invSpan;
                    Color32 cOut, cMid, cIn, cCore;
                    if (isSin)
                    {
                        cOut = MixC(new Color32(116, 20, 62, 255), new Color32(218, 36, 54, 255), t);
                        cMid = MixC(new Color32(188, 36, 58, 255), new Color32(252, 86, 94, 255), t);
                        cIn = MixC(new Color32(244, 112, 118, 255), new Color32(255, 226, 230, 255), Mathf.Min(1f, t * 1.15f));
                        cCore = MixC(new Color32(255, 198, 206, 255), new Color32(255, 252, 254, 255), t);
                        float wave = 0.5f + 0.5f * Mathf.Sin(yy * 0.16f + animT * 9f);
                        cCore = MixC(cCore, new Color32(255, 255, 255, 255), wave * 0.35f);
                    }
                    else if (d >= 7)
                    {
                        cOut = MixC(new Color32(134, 34, 24, 255), new Color32(210, 62, 34, 255), t);
                        cMid = MixC(new Color32(198, 66, 28, 255), new Color32(246, 126, 46, 255), t);
                        cIn = MixC(new Color32(238, 126, 42, 255), new Color32(255, 202, 92, 255), t);
                        cCore = MixC(new Color32(252, 184, 74, 255), new Color32(255, 242, 184, 255), t);
                    }
                    else if (d >= 4)
                    {
                        cOut = MixC(new Color32(126, 62, 20, 255), new Color32(196, 96, 30, 255), t);
                        cMid = MixC(new Color32(178, 98, 32, 255), new Color32(242, 152, 52, 255), t);
                        cIn = MixC(new Color32(226, 148, 52, 255), new Color32(254, 212, 104, 255), t);
                        cCore = MixC(new Color32(248, 196, 88, 255), new Color32(255, 244, 198, 255), t);
                    }
                    else
                    {
                        cOut = MixC(new Color32(96, 74, 32, 255), new Color32(144, 108, 44, 255), t);
                        cMid = MixC(new Color32(144, 112, 48, 255), new Color32(198, 156, 68, 255), t);
                        cIn = MixC(new Color32(188, 150, 72, 255), new Color32(232, 196, 102, 255), t);
                        cCore = MixC(new Color32(218, 186, 104, 255), new Color32(248, 224, 148, 255), t);
                    }
                    p.Set(TubeCx - 3, yy, cOut); p.Set(TubeCx - 2, yy, cMid); p.Set(TubeCx - 1, yy, cIn);
                    p.Set(TubeCx, yy, cCore);
                    p.Set(TubeCx + 1, yy, cIn); p.Set(TubeCx + 2, yy, cMid); p.Set(TubeCx + 3, yy, cOut);
                }
                if (fillTopY > GlassTop)
                {
                    p.Rect(TubeCx - 2, fillTopY, 5, 1, new Color32(255, 246, 210, 255));
                    if (d >= 4 && !isSin)
                    {
                        int fl = Mathf.RoundToInt(Mathf.Sin(animT * 11f));
                        p.Set(TubeCx + fl, fillTopY - 1, new Color32(255, 228, 134, 255));
                        p.Set(TubeCx - fl, fillTopY - 2, new Color32(242, 134, 46, 255));
                        if (d >= 7) p.Set(TubeCx, fillTopY - 3, new Color32(252, 178, 72, 255));
                    }
                }
            }

            // 左ガラス内壁の 1px 縦スペキュラ反射＋右内壁の円筒影
            Color32 glassRefl = isSin ? new Color32(255, 232, 236, 255) : new Color32(226, 238, 248, 255);
            for (int yy = GlassTop + 1; yy < GlassBot; yy++)
            {
                if ((yy % 16) != (GaugeYBot % 16))
                {
                    BlendPx(p, 42, yy, glassRefl, yy < fillTopY ? 0.36f : 0.42f);
                    BlendPx(p, 49, yy, new Color32(0, 0, 0, 255), 0.35f);
                }
            }

            // 上下真鍮キャップ (マイクロリベット付)
            for (int ci = 0; ci < GaugeCapYs.Length; ci++)
            {
                int capY = GaugeCapYs[ci];
                p.Box(37, capY, 17, 6, br2, i0);
                p.Rect(38, capY + 1, 15, 1, br4);
                p.Rect(38, capY + 4, 15, 1, BrOf(isSin, 0));
                p.Rect(40, capY + 1, 3, 1, br5);
                p.Set(39, capY + 2, BrOf(isSin, 0)); p.Set(39, capY + 3, br3);
                p.Set(51, capY + 2, BrOf(isSin, 0)); p.Set(51, capY + 3, br3);
            }

            // Lv.10 上端過圧亀裂スパーク
            if (isSin)
            {
                Color32 crC = MixC(Cr4, new Color32(255, 236, 240, 255), pulse * 0.6f);
                p.Set(36, 58, crC); p.Set(35, 57, crC); p.Set(54, 59, crC); p.Set(55, 58, crC);
                p.Set(37, 64, crC); p.Set(36, 65, crC); p.Set(53, 66, crC); p.Set(54, 67, crC);
            }

            // 11 目盛り (0..10): 真鍮リブ・数字・現在カーソル／錠前／踏破済ダイヤ／上限ダイヤ
            for (int k = 0; k <= ChallengeCards.MaxDifficulty; k++)
            {
                int yk = GaugeYOf(k);
                bool active = k == d;
                bool locked = k > maxSel;
                bool cleared = k >= 1 && k <= best;
                bool frontier = k == best + 1 && k <= ChallengeCards.MaxDifficulty;

                Color32 ribC = active ? br4 : (locked ? i4 : br2);
                p.Rect(38, yk, 3, 1, ribC);
                p.Rect(50, yk, 3, 1, ribC);
                BlendPx(p, 41, yk, i0, 0.55f);
                BlendPx(p, 49, yk, i0, 0.55f);

                p.Rect(35, yk, 3, 1, active ? br4 : (locked ? i3 : i6));
                Color32 nc;
                if (active) nc = isSin ? new Color32(255, 246, 248, 255) : new Color32(255, 242, 206, 255);
                else if (locked) nc = k == 10 ? new Color32(152, 68, 76, 255) : new Color32(84, 84, 88, 255);
                else if (k == 10) nc = new Color32(246, 114, 112, 255);
                else if (k <= d) nc = isSin ? new Color32(232, 154, 158, 255) : new Color32(232, 204, 148, 255);
                else nc = CDim;
                DrawTextShadowR(p, k.ToString(), 33, yk - 6, nc, i0);

                if (active)
                {
                    Color32 ch, cm, cc, lc;
                    if (isSin)
                    {
                        ch = new Color32(255, 236, 238, 255); cm = new Color32(236, 62, 74, 255); cc = new Color32(255, 255, 255, 255);
                        lc = new Color32(255, 224, 226, 255);
                    }
                    else if (d >= 7)
                    {
                        ch = new Color32(255, 232, 162, 255); cm = new Color32(242, 114, 46, 255); cc = new Color32(255, 250, 226, 255);
                        lc = new Color32(255, 214, 134, 255);
                    }
                    else if (d >= 1)
                    {
                        ch = new Color32(255, 238, 176, 255); cm = new Color32(224, 156, 58, 255); cc = new Color32(255, 250, 228, 255);
                        lc = CAmber;
                    }
                    else
                    {
                        ch = new Color32(222, 226, 232, 255); cm = new Color32(124, 132, 144, 255); cc = new Color32(246, 248, 252, 255);
                        lc = CIvory;
                    }
                    DrawPattern(p, CursorL, 54, yk - 3, ch, cm, cc, i0);
                    DrawTextOutline(p, "Lv." + k, 60, yk - 6, lc, i0);
                }
                else if (locked)
                {
                    if (k == 10)
                        DrawUiLockShaded(p, 58, yk - 5, new Color32(168, 86, 94, 255), new Color32(112, 48, 56, 255), new Color32(68, 26, 34, 255), i0);
                    else
                        DrawUiLockShaded(p, 58, yk - 5, new Color32(128, 128, 126, 255), new Color32(86, 86, 88, 255), new Color32(54, 54, 58, 255), i0);
                }
                else if (cleared)
                {
                    bool isBest = k == best;
                    Color32 pHi = isBest ? new Color32(255, 226, 124, 255) : (isSin ? new Color32(214, 136, 140, 255) : Br4);
                    Color32 pLo = isBest ? Br2 : (isSin ? Cr1 : Br1);
                    const int cxp = 62;
                    for (int dy = -3; dy <= 3; dy++)
                        for (int dx = -3; dx <= 3; dx++)
                        {
                            int md = Mathf.Abs(dx) + Mathf.Abs(dy);
                            if (md == 3) p.Set(cxp + dx, yk + dy, i0);
                            else if (md == 2) p.Set(cxp + dx, yk + dy, pLo);
                            else if (md <= 1) p.Set(cxp + dx, yk + dy, pHi);
                        }
                }
                else if (frontier)
                {
                    const int cxp = 62;
                    Color32 fCol = k == 10 ? new Color32(246, 96, 102, 255) : CAmber;
                    for (int dy = -3; dy <= 3; dy++)
                        for (int dx = -3; dx <= 3; dx++)
                        {
                            int md = Mathf.Abs(dx) + Mathf.Abs(dy);
                            if (md == 3) p.Set(cxp + dx, yk + dy, i0);
                            else if (md == 2) p.Set(cxp + dx, yk + dy, fCol);
                            else if (md <= 1) p.Set(cxp + dx, yk + dy, sl0);
                        }
                }
            }

            // ── 3) 右上: 診断リードアウトプレート (Lv.N・等級名・状態バッジ・前段差分・枚数内訳・ルール説明) ──
            Color32 lvHi, lvLo, gradeC;
            if (isSin) { lvHi = new Color32(255, 232, 236, 255); lvLo = new Color32(228, 56, 72, 255); gradeC = new Color32(255, 148, 142, 255); }
            else if (d >= 7) { lvHi = new Color32(255, 224, 134, 255); lvLo = new Color32(234, 96, 46, 255); gradeC = new Color32(255, 198, 128, 255); }
            else if (d >= 4) { lvHi = new Color32(255, 228, 138, 255); lvLo = new Color32(224, 124, 48, 255); gradeC = new Color32(252, 224, 158, 255); }
            else if (d >= 1) { lvHi = new Color32(244, 224, 162, 255); lvLo = new Color32(176, 140, 74, 255); gradeC = CIvory; }
            else { lvHi = new Color32(218, 222, 228, 255); lvLo = new Color32(132, 138, 148, 255); gradeC = CInk; }

            int lvW = DrawText2xGradOutline(p, "Lv." + d, 112, 40, lvHi, lvLo, i0);
            int infoX = 112 + lvW + 8;
            int gW = DrawTextOutline(p, GradeNames[d], infoX, 40, gradeC, i0);

            string stLbl; Color32 stBg, stRim, stTxt;
            if (d == 0) { stLbl = "通常設定"; stBg = new Color32(32, 34, 38, 255); stRim = Ir6; stTxt = CInk; }
            else if (d <= best) { stLbl = "踏破済"; stBg = new Color32(54, 42, 20, 255); stRim = Br4; stTxt = CAmber; }
            else if (d <= maxSel)
            {
                if (isSin) { stLbl = "大罪解放"; stBg = new Color32(74, 18, 26, 255); stRim = Cr4; stTxt = new Color32(255, 218, 218, 255); }
                else { stLbl = "挑戦可能"; stBg = new Color32(22, 48, 34, 255); stRim = new Color32(96, 188, 122, 255); stTxt = new Color32(168, 242, 184, 255); }
            }
            else { stLbl = "Lv." + (d - 1) + " 踏破で解放"; stBg = new Color32(48, 20, 24, 255); stRim = new Color32(162, 62, 68, 255); stTxt = new Color32(236, 138, 138, 255); }

            int pillX = infoX + gW + 7;
            int pillW = Game2DJpFont.Width(stLbl) + 10;
            p.Box(pillX, 39, pillW, 14, stBg, stRim);
            Game2DJpFont.Draw(p, stLbl, pillX + (pillW - Game2DJpFont.Width(stLbl)) / 2, 40, stTxt);

            string diffTxt = FormatDiffSummary(d, out Color32 diffCol);
            DrawTextOutlineR(p, diffTxt, 461, 40, diffCol, i0);

            // 試練枚数＋Tier 内訳 (ChallengeCards.Schedule 実データ直結・C-1 完治)
            int c1 = 0, c2 = 0, c3 = 0, c4 = 0;
            for (int i = 0; i < ChallengeCards.Slots; i++)
            {
                if (sch[i] == 1) c1++;
                else if (sch[i] == 2) c2++;
                else if (sch[i] == 3) c3++;
                else if (sch[i] >= ChallengeCards.SinTier) c4++;
            }
            int tot = c1 + c2 + c3 + c4;
            if (tot == 0)
            {
                Game2DJpFont.Draw(p, "試練カードを引かない", infoX, 54, CDim);
            }
            else
            {
                Color32 baseC = isSin ? new Color32(248, 224, 226, 255) : CIvory;
                int cx = infoX;
                cx += Game2DJpFont.Draw(p, "試練 " + tot + "枚（", cx, 54, baseC);
                bool first = true;
                void EmitTierPart(string txt, Color32 col)
                {
                    if (!first) cx += Game2DJpFont.Draw(p, "・", cx, 54, CDim);
                    first = false;
                    cx += Game2DJpFont.Draw(p, txt, cx, 54, col);
                }
                if (c1 > 0) EmitTierPart("I×" + c1, ThemeFor(1).hi);
                if (c2 > 0) EmitTierPart("II×" + c2, ThemeFor(2).hi);
                if (c3 > 0) EmitTierPart("III×" + c3, ThemeFor(3).hi);
                if (c4 > 0) EmitTierPart("大罪×" + c4, ThemeFor(4).hi);
                Game2DJpFont.Draw(p, "）", cx, 54, baseC);
            }

            p.Rect(112, 67, 350, 1, br1);
            p.Rect(112, 68, 350, 1, sl0);

            if (d == 0)
            {
                Game2DJpFont.Draw(p, "挑戦カードなしで 5 層を踏破する。 Lv.1 以上で層の移り目ごとに札を引く。", 112, 70, CDim);
            }
            else if (isSin)
            {
                int cx = 112;
                cx += Game2DJpFont.Draw(p, "4→5 で七つの大罪を引く（恩恵なし・永続）", cx, 70, new Color32(252, 130, 126, 255));
                Game2DJpFont.Draw(p, "。 他 4 箇所は 2 枚から 1 枚を選ぶ。", cx, 70, new Color32(198, 168, 172, 255));
            }
            else
            {
                int cx = 112;
                cx += Game2DJpFont.Draw(p, "各層の移り目で 2 枚から 1 枚を選ぶ（", cx, 70, CInk);
                cx += Game2DJpFont.Draw(p, "− 試練", cx, 70, CDebLabel);
                cx += Game2DJpFont.Draw(p, " と ", cx, 70, CInk);
                cx += Game2DJpFont.Draw(p, "+ 恩恵", cx, 70, CBufLabel);
                Game2DJpFont.Draw(p, " を両方受ける）。", cx, 70, CInk);
            }

            // ── 4) 円筒ヒートパイプ通電＋クランプ＋真鍮 T 字分岐ブロック ──
            int lastActive = -1;
            int maxPromoCx = -1;
            for (int i = 0; i < ChallengeCards.Slots; i++)
            {
                if (sch[i] > 0) lastActive = i;
                if (prevSch != null && sch[i] > prevSch[i]) maxPromoCx = SlotCxs[i];
            }

            if (lastActive >= 0)
            {
                for (int i = 0; i <= lastActive; i++)
                {
                    int segT = 0;
                    for (int j = i; j < ChallengeCards.Slots; j++) if (sch[j] > segT) segT = sch[j];
                    var th = ThemeFor(segT);
                    Color32 pHi = segT >= 4 ? MixC(th.pipeHi, new Color32(255, 224, 226, 255), pulse * 0.45f) : th.pipeHi;
                    int segStart = i == 0 ? 97 : SlotCxs[i - 1];
                    int segEnd = SlotCxs[i];
                    for (int xx = segStart; xx <= segEnd; xx++)
                    {
                        p.Set(xx, BusY - 1, pHi);
                        p.Set(xx, BusY, th.pipeMid);
                        p.Set(xx, BusY + 1, th.pipeLo);
                    }
                }
                for (int i = 0; i < ChallengeCards.Slots; i++)
                {
                    int t = sch[i];
                    if (t <= 0) continue;
                    int cx = SlotCxs[i];
                    var th = ThemeFor(t);
                    Color32 pHi = t >= 4 ? MixC(th.pipeHi, new Color32(255, 232, 234, 255), pulse * 0.5f) : th.pipeHi;
                    for (int yy = BusY; yy <= 102; yy++)
                    {
                        p.Set(cx - 1, yy, pHi);
                        p.Set(cx, yy, th.pipeMid);
                        p.Set(cx + 1, yy, th.pipeLo);
                    }
                }
                if (promoT < 1f && maxPromoCx > 98)
                {
                    int pxHead = Mathf.RoundToInt(98f + (maxPromoCx - 98f) * Mathf.Min(1f, promoT * 1.45f));
                    Color32 pCol = isSin ? new Color32(255, 240, 244, 255) : new Color32(255, 248, 206, 255);
                    AddRect(p, Mathf.Max(98, pxHead - 12), BusY - 1, 14, 3, pCol, 0.85f);
                    p.Rect(Mathf.Max(98, pxHead - 4), BusY - 1, 6, 2, new Color32(255, 255, 255, 255));
                }
                else if (isSin)
                {
                    float u = (animT * 0.95f) % 1f;
                    int pxHead = Mathf.RoundToInt(98f + (SlotCxs[4] - 98f) * u);
                    AddRect(p, Mathf.Max(98, pxHead - 9), BusY - 1, 11, 3, new Color32(255, 162, 168, 255), 0.78f);
                    p.Rect(Mathf.Max(98, pxHead - 2), BusY - 1, 3, 2, new Color32(255, 250, 252, 255));
                }
            }

            // 左計器壁の鋳鉄グランド
            p.Box(93, BusY - 4, 6, 9, i5, i0);
            p.Rect(94, BusY - 3, 4, 1, IronLit(95, BusY - 3, 7, d, isSin, pulse));
            p.Rect(94, BusY + 3, 4, 1, i3);
            p.Rect(95, BusY - 1, 2, 3, d > 0 ? br4 : br1);

            // ソケット間のボルト留め鉄クランプ
            for (int ci = 0; ci < ClampXs.Length; ci++)
            {
                int clX = ClampXs[ci];
                p.Box(clX, BusY - 3, 4, 7, i5, i0);
                p.Rect(clX + 1, BusY - 2, 2, 1, IronLit(clX + 1, BusY - 2, 7, d, isSin, pulse));
                p.Set(clX + 1, BusY, br3); p.Set(clX + 2, BusY, br1);
                p.Rect(clX + 1, BusY + 2, 2, 1, i3);
                p.Rect(clX + 4, BusY - 2, 1, 5, i0);
            }

            // 各ソケット上の真鍮 T 字分岐ブロック
            for (int i = 0; i < ChallengeCards.Slots; i++)
            {
                int cx = SlotCxs[i];
                bool lit = sch[i] > 0;
                p.Box(cx - 3, BusY - 3, 7, 7, lit ? br3 : i5, i0);
                p.Rect(cx - 2, BusY - 2, 5, 1, lit ? br5 : i6);
                p.Rect(cx - 2, BusY + 2, 5, 1, lit ? br1 : i3);
                p.Set(cx, BusY, lit ? ThemeFor(sch[i]).hi : i2);
            }

            // ── 5) 5 連ソケット＆正面向きミニ挑戦カード ──
            int tremX = ((d == 8 || d == 9) && animT > 0f && ((int)(animT * 24f) % 9 == 0)) ? 1 : 0;

            for (int i = 0; i < ChallengeCards.Slots; i++)
            {
                int sx = SlotXs[i];
                int cx = SlotCxs[i];
                int t = sch[i];
                int oldT = prevSch != null ? prevSch[i] : t;
                bool isPromo = prevSch != null && t > oldT;

                // ソケット上部ヘッダプレート + 端子ラグ
                Color32 hdrBg = t >= 4 ? new Color32(52, 16, 24, 255) : (isPromo ? new Color32(46, 38, 24, 255) : i5);
                Color32 hdrHi = t >= 4
                    ? MixC(Cr4, Cr5, pulse * 0.5f)
                    : (isPromo ? ThemeFor(t).rimSel : (t > 0 ? IronLit(cx, SockY + 1, 6, d, isSin, pulse) : i6));
                p.Box(sx, SockY, SockW, SockHdrH, hdrBg, i0);
                p.Rect(sx + 1, SockY + 1, SockW - 2, 1, hdrHi);
                p.Rect(sx + 1, SockY + 1, 1, SockHdrH - 2, hdrHi);
                p.Rect(sx + SockW - 2, SockY + 1, 1, SockHdrH - 2, i3);
                p.Box(cx - 3, SockY - 1, 7, 3, t > 0 ? br3 : i4, i0);
                if (t > 0) p.Rect(cx - 1, SockY, 3, 1, ThemeFor(t).hi);

                string sname = ChallengeCards.SlotNames[i];
                if (isPromo)
                {
                    DrawTextShadow(p, sname, sx + 5, SockY + 2, ThemeFor(t).hi, i0);
                    string tag = oldT == 0 ? "NEW" : (t >= 4 ? "大罪" : "UP");
                    Color32 tCol = t >= 4 ? new Color32(255, 164, 158, 255) : new Color32(255, 236, 146, 255);
                    DrawTextShadowR(p, tag, sx + SockW - 5, SockY + 2, tCol, i0);
                }
                else
                {
                    DrawTextShadowC(p, sname, cx, SockY + 2, t > 0 ? CIvory : CFaint, i0);
                }

                // 凹スレート井戸
                p.Box(sx, CavY, SockW, CavH, sl1, i0);
                p.Rect(sx + 1, CavY + 1, SockW - 2, 1, sl0);
                p.Rect(sx + 1, CavY + 1, 1, CavH - 2, sl0);
                p.Rect(sx + 1, CavY + CavH - 2, SockW - 2, 1, i4);
                p.Rect(sx + SockW - 2, CavY + 1, 1, CavH - 2, i4);

                if (t == 0)
                {
                    // 空ソケット: 暗スレート粒＋4 隅古真鍮リテーナークリップ＋エンボス菱形レリーフ＋「なし」
                    for (int yy = CavY + 2; yy < CavY + CavH - 2; yy++)
                        for (int xx = sx + 2; xx < sx + SockW - 2; xx++)
                            if (HashPx(xx, yy, 77 + i) < 16) p.Set(xx, yy, sl2);

                    for (int ci = 0; ci < 4; ci++)
                    {
                        int bx = (ci == 0 || ci == 2) ? sx + 2 : sx + SockW - 3;
                        int by = (ci == 0 || ci == 1) ? CavY + 2 : CavY + CavH - 3;
                        int dx = (ci == 0 || ci == 2) ? 1 : -1;
                        int dy = (ci == 0 || ci == 1) ? 1 : -1;
                        for (int u = 0; u < 6; u++) { p.Set(bx + u * dx, by, br2); p.Set(bx, by + u * dy, br2); }
                        p.Set(bx + dx, by + dy, br4);
                        p.Set(bx + 2 * dx, by + dy, br1);
                        p.Set(bx + dx, by + 2 * dy, br1);
                    }

                    int dcy = CavY + 46;
                    for (int dy = -11; dy <= 11; dy++)
                        for (int dx = -11; dx <= 11; dx++)
                        {
                            int md = Mathf.Abs(dx) + Mathf.Abs(dy);
                            if (md == 11) p.Set(cx + dx, dcy + dy, (dx + dy < 0) ? sl0 : new Color32(34, 36, 38, 255));
                            else if (md == 10) p.Set(cx + dx, dcy + dy, (dx + dy < 0) ? new Color32(12, 13, 15, 255) : new Color32(24, 26, 28, 255));
                            else if (md == 5 || md == 6) p.Set(cx + dx, dcy + dy, new Color32(22, 24, 26, 255));
                        }
                    p.Rect(cx - 3, dcy, 7, 1, new Color32(48, 50, 54, 255));
                    string noneLbl = "なし";
                    Game2DJpFont.Draw(p, noneLbl, cx - Game2DJpFont.Width(noneLbl) / 2, dcy + 18, new Color32(68, 70, 74, 255));
                    continue;
                }

                // 稼働ミニ挑戦カード (65×112)
                var th = ThemeFor(t);
                bool cardSin = t >= ChallengeCards.SinTier;
                int lift = (isPromo && promoT < 1f) ? Mathf.RoundToInt(Mathf.Sin(promoT * Mathf.PI) * 2f) : 0;
                float flashCard = (isPromo && promoT < 1f) ? Mathf.Max(0f, 1f - promoT * 2f) : 0f;
                int strem = i == 4 ? tremX : 0;

                int cardX = sx + 2 + strem;
                int cardY = CavY + 3 - lift;
                const int cardW = SockW - 4; // 65
                const int cardH = CavH - 6;  // 112

                // 1px 接地影
                p.Rect(cardX + 1, cardY + cardH, cardW, 1, i0);
                p.Rect(cardX + cardW, cardY + 1, 1, cardH, i0);

                // 外側グロー (昇格枠／大罪枠)
                if (cardSin)
                {
                    float pm = 0.72f + 0.35f * pulse;
                    AddRect(p, cardX - 2, cardY - 2, cardW + 4, cardH + 4, new Color32(140, 26, 86, 255), 0.30f * pm);
                    AddRect(p, cardX - 1, cardY - 1, cardW + 2, cardH + 2, th.glow, 0.48f * pm);
                }
                else if (isPromo)
                {
                    float pm = 0.65f + 0.35f * pulse;
                    AddRect(p, cardX - 1, cardY - 1, cardW + 2, cardH + 2, th.glow, 0.34f * pm);
                }

                Color32 bodyC = (isPromo || cardSin) ? th.bodySel : th.bodyUnsel;
                Color32 rimC = cardSin
                    ? MixC(th.rimSel, new Color32(255, 224, 224, 255), pulse * 0.25f)
                    : (isPromo ? th.rimSel : MixC(th.rimUnsel, th.rimSel, 0.60f));
                p.DrawK5bFrame(cardX, cardY, cardW, cardH, bodyC, rimC, shadow: false);

                // 内側タロット額縁 + 4 隅フィリグリー鋲
                Color32 innerC = (isPromo || cardSin) ? th.mid : Darken(th.mid, 0.70f);
                Outline(p, cardX + 4, cardY + 4, cardW - 8, cardH - 8, innerC);
                Color32 filC = (isPromo || cardSin) ? th.hi : rimC;
                p.Set(cardX + 5, cardY + 5, filC);
                p.Set(cardX + cardW - 6, cardY + 5, filC);
                p.Set(cardX + 5, cardY + cardH - 6, filC);
                p.Set(cardX + cardW - 6, cardY + cardH - 6, filC);

                // 上部紋章室 + Bayer 4×4 放射ディザ後光
                p.Rect(cardX + 5, cardY + 5, cardW - 10, 41, Darken(th.crestFill, 0.78f));
                int crestCx = cardX + cardW / 2;
                int crestCy = cardY + 20;
                if (cardSin) DrawBayerRadialGlow(p, crestCx, crestCy, 24, 18, new Color32(132, 24, 42, 255), new Color32(76, 16, 48, 255), 0.88f + 0.24f * pulse);
                else if (t == 3) DrawBayerRadialGlow(p, crestCx, crestCy, 22, 16, new Color32(108, 46, 22, 255), new Color32(66, 30, 18, 255), 0.78f);
                else if (t == 2) DrawBayerRadialGlow(p, crestCx, crestCy, 20, 15, new Color32(86, 62, 24, 255), new Color32(56, 40, 18, 255), 0.72f);
                else DrawBayerRadialGlow(p, crestCx, crestCy, 18, 14, new Color32(58, 56, 54, 255), new Color32(42, 42, 44, 255), 0.65f);

                string rom = Game2DModal.ChallengeRomanOf(Mathf.Clamp(t, 1, 4));
                Color32 crestHi = cardSin ? MixC(th.hi, new Color32(255, 246, 236, 255), pulse * 0.30f) : th.hi;
                DrawDiamondCrest(p, crestCx, crestCy, 10, t, rom, crestHi, i0);

                string tLbl = cardSin ? "七つの大罪" : "TIER " + rom;
                DrawTextShadowC(p, tLbl, crestCx, cardY + 33, cardSin ? crestHi : CIvory, i0);

                DrawOrnateDivider(p, cardX + 7, cardX + cardW - 7, cardY + 47, innerC, (isPromo || cardSin) ? crestHi : th.mid, i0);

                int chX = cardX + 6;
                const int chWCard = cardW - 12; // 53px

                if (!cardSin)
                {
                    // 上室: − 試練 (3 連立体強度ピップ)
                    int dy1 = cardY + 51;
                    p.Box(chX, dy1, chWCard, 26, new Color32(52, 18, 22, 255), i0);
                    p.Rect(chX + 1, dy1 + 1, 2, 24, CDebStripe);
                    p.Rect(chX + 3, dy1 + 1, chWCard - 4, 1, new Color32(34, 12, 15, 255));
                    DrawTextShadow(p, "− 試練", chX + 6, dy1 + 2, CDebLabel, i0);
                    for (int seg = 0; seg < 3; seg++)
                    {
                        int bx = chX + 7 + seg * 14;
                        bool lit = seg < t;
                        p.Box(bx, dy1 + 16, 11, 6, lit ? CDebStripe : new Color32(28, 13, 16, 255), i0);
                        if (lit) { p.Rect(bx + 1, dy1 + 17, 9, 1, new Color32(255, 162, 148, 255)); p.Rect(bx + 1, dy1 + 20, 9, 1, new Color32(152, 34, 38, 255)); }
                        else p.Rect(bx + 1, dy1 + 17, 9, 1, new Color32(18, 8, 10, 255));
                    }

                    p.Rect(chX + 2, cardY + 79, chWCard - 4, 1, br1);

                    // 下室: + 恩恵 (3 連立体強度ピップ)
                    int dy2 = cardY + 82;
                    p.Box(chX, dy2, chWCard, 25, new Color32(18, 42, 28, 255), i0);
                    p.Rect(chX + 1, dy2 + 1, 2, 23, CBufStripe);
                    p.Rect(chX + 3, dy2 + 1, chWCard - 4, 1, new Color32(12, 26, 18, 255));
                    DrawTextShadow(p, "+ 恩恵", chX + 6, dy2 + 2, CBufLabel, i0);
                    for (int seg = 0; seg < 3; seg++)
                    {
                        int bx = chX + 7 + seg * 14;
                        bool lit = seg < t;
                        p.Box(bx, dy2 + 15, 11, 6, lit ? CBufStripe : new Color32(14, 26, 18, 255), i0);
                        if (lit) { p.Rect(bx + 1, dy2 + 16, 9, 1, new Color32(176, 248, 188, 255)); p.Rect(bx + 1, dy2 + 19, 9, 1, new Color32(54, 132, 74, 255)); }
                        else p.Rect(bx + 1, dy2 + 16, 9, 1, new Color32(10, 18, 12, 255));
                    }
                }
                else
                {
                    // 大罪カード (Tier IV): 4 連脈動深紅ピップ＋リベット封鎖「恩恵なし」鉄板＋四隅亀裂＆鉄鎖リンク
                    int dy1 = cardY + 51;
                    p.Box(chX, dy1, chWCard, 26, new Color32(72, 14, 22, 255), i0);
                    p.Rect(chX + 1, dy1 + 1, 2, 24, new Color32(248, 66, 74, 255));
                    DrawTextShadow(p, "− 大罪", chX + 6, dy1 + 2, new Color32(255, 168, 160, 255), i0);
                    Color32 barC = MixC(new Color32(232, 52, 64, 255), new Color32(255, 182, 186, 255), pulse * 0.45f);
                    for (int seg = 0; seg < 4; seg++)
                    {
                        int bx = chX + 6 + seg * 11;
                        p.Box(bx, dy1 + 16, 9, 6, barC, i0);
                        p.Rect(bx + 1, dy1 + 17, 7, 1, new Color32(255, 232, 234, 255));
                        p.Rect(bx + 1, dy1 + 20, 7, 1, new Color32(142, 22, 34, 255));
                    }

                    DrawOrnateDivider(p, chX + 2, chX + chWCard - 2, cardY + 79, Cr1, Cr4, i0);

                    int dy2 = cardY + 82;
                    p.Box(chX, dy2, chWCard, 25, new Color32(32, 16, 20, 255), i0);
                    Outline(p, chX + 1, dy2 + 1, chWCard - 2, 23, Cr1);
                    p.Rect(chX + 1, dy2 + 1, chWCard - 2, 1, new Color32(82, 30, 38, 255));
                    var crossC = new Color32(54, 20, 26, 255);
                    for (int k = 0; k < 21; k++)
                    {
                        int xx1 = chX + 4 + (k * (chWCard - 10)) / 20;
                        int xx2 = chX + chWCard - 5 - (k * (chWCard - 10)) / 20;
                        p.Set(xx1, dy2 + 2 + k, crossC);
                        p.Set(xx2, dy2 + 2 + k, crossC);
                    }
                    p.Set(chX + 2, dy2 + 2, Cr3); p.Set(chX + chWCard - 3, dy2 + 2, Cr3);
                    p.Set(chX + 2, dy2 + 22, Cr3); p.Set(chX + chWCard - 3, dy2 + 22, Cr3);
                    DrawTextOutlineC(p, "恩恵なし", crestCx, dy2 + 3, new Color32(242, 118, 122, 255), i0);
                    p.Box(chX + 8, dy2 + 17, chWCard - 16, 4, new Color32(22, 10, 14, 255), i0);
                    p.Rect(chX + 10, dy2 + 18, chWCard - 20, 2, Cr2);

                    Color32 crackC = MixC(Cr4, new Color32(255, 224, 228, 255), pulse * 0.55f);
                    p.Set(sx + 2, CavY + 2, crackC); p.Set(sx + 3, CavY + 3, crackC); p.Set(sx + 4, CavY + 2, crackC); p.Set(sx + 5, CavY + 4, crackC);
                    p.Set(sx + SockW - 3, CavY + 2, crackC); p.Set(sx + SockW - 4, CavY + 3, crackC); p.Set(sx + SockW - 5, CavY + 4, crackC);
                    p.Set(sx + 2, CavY + CavH - 3, crackC); p.Set(sx + 3, CavY + CavH - 4, crackC); p.Set(sx + 5, CavY + CavH - 5, crackC);
                    p.Set(sx + SockW - 3, CavY + CavH - 3, crackC); p.Set(sx + SockW - 4, CavY + CavH - 4, crackC);

                    for (int side = 0; side < 2; side++)
                    {
                        int lx = side == 0 ? cardX + 2 : cardX + cardW - 7;
                        int ly = cardY + cardH - 8;
                        p.Box(lx, ly, 5, 5, Is3, i0);
                        p.Set(lx + 1, ly + 1, Is7); p.Set(lx + 2, ly + 2, i0); p.Set(lx + 3, ly + 3, Is6);
                    }
                }

                if (flashCard > 0.02f)
                {
                    Color32 fCol = cardSin ? new Color32(255, 224, 228, 255) : new Color32(255, 244, 198, 255);
                    AddRect(p, cardX, cardY, cardW, cardH, fCol, flashCard * 0.55f);
                    Outline(p, cardX, cardY, cardW, cardH, fCol);
                }

                if (isPromo)
                {
                    Color32 bCol = cardSin ? new Color32(255, 174, 168, 255) : Br5;
                    p.Rect(sx + 1, CavY + 1, 5, 1, bCol); p.Rect(sx + 1, CavY + 1, 1, 5, bCol);
                    p.Rect(sx + SockW - 6, CavY + 1, 5, 1, bCol); p.Rect(sx + SockW - 2, CavY + 1, 1, 5, bCol);
                    p.Rect(sx + 1, CavY + CavH - 2, 5, 1, bCol); p.Rect(sx + 1, CavY + CavH - 6, 1, 5, bCol);
                    p.Rect(sx + SockW - 6, CavY + CavH - 2, 5, 1, bCol); p.Rect(sx + SockW - 2, CavY + CavH - 6, 1, 5, bCol);
                }
            }

            // ── 6) 下部操作バー (ボタン＋カスタム 5×3 ▲/▼ キーキャップ) ──
            DrawHardwareBtn(p, BackBtnRect.x, BackBtnRect.y, BackBtnRect.width, BackBtnRect.height, BtnStyle.Normal, true, d, isSin, pulse, hover: _hoverBtn == 4);
            DrawTextShadowC(p, "整備へ戻る", BackBtnRect.x + BackBtnRect.width / 2, 246, CIvory, i0);

            DrawHardwareBtn(p, ConfirmBtnRect.x, ConfirmBtnRect.y, ConfirmBtnRect.width, ConfirmBtnRect.height, BtnStyle.Primary, true, d, isSin, pulse, hover: _hoverBtn == 5);
            DrawTextShadowC(p, "この難易度で確定", ConfirmBtnRect.x + ConfirmBtnRect.width / 2, 246, new Color32(255, 248, 232, 255), i0);

            const string lbl1 = " 変更  Enter 決定  ", lbl2 = " 戻る";
            int totKw = 11 + 2 + 11 + Game2DJpFont.Width(lbl1) + Game2DJpFont.Width(KeyGlyph.Esc) + Game2DJpFont.Width(lbl2);
            int kx = 182 + (180 - totKw) / 2;
            Color32 keyCol = isSin ? new Color32(242, 198, 198, 255) : new Color32(206, 208, 200, 255);
            Color32 capCol = isSin ? Cr5 : CAmber;
            DrawKeycap(p, kx, 246, 11, 11, true, capCol, isSin); kx += 13;
            DrawKeycap(p, kx, 246, 11, 11, false, capCol, isSin); kx += 11;
            kx += Game2DJpFont.Draw(p, lbl1, kx, 246, keyCol);
            kx += Game2DJpFont.Draw(p, KeyGlyph.Esc, kx, 246, CIvory);
            Game2DJpFont.Draw(p, lbl2, kx, 246, keyCol);

            // ── 7) 決定論の上昇火の粉／大罪スパーク (Lv.4..10) ──
            if (d >= 4)
            {
                int nSp = isSin ? 20 : (5 + (d - 4) * 2);
                for (int i = 0; i < nSp; i++)
                {
                    int sx = (i * 83 + 29) % (W - 24) + 12;
                    float speed = 18f + (i % 5) * 7f;
                    int sy = (int)((H - 8) - ((animT * speed + i * 31f) % (H - 44)));
                    int ex = sx + Mathf.RoundToInt(Mathf.Sin(animT * 2.4f + i * 1.4f) * 2f);
                    Color32 ec;
                    if (isSin)
                        ec = (i % 4 == 0) ? new Color32(255, 228, 232, 255) : ((i % 2 == 0) ? new Color32(246, 72, 86, 255) : new Color32(172, 92, 208, 255));
                    else if (d >= 7)
                        ec = (i % 3 == 0) ? new Color32(255, 224, 122, 255) : new Color32(242, 108, 44, 255);
                    else
                        ec = (i % 2 == 0) ? new Color32(248, 198, 92, 255) : new Color32(222, 122, 44, 255);
                    BlendPx(p, ex, sy, ec, 0.82f);
                    BlendPx(p, ex, sy + 1, Darken(ec, 0.6f), 0.45f);
                }
            }

            // ── 8) Lv.10 深紅エッジビネット＋突入フラッシュ波 ──
            if (isSin)
            {
                float va = 0.22f + 0.10f * pulse;
                BlendRect(p, 0, 0, W, 4, new Color32(118, 12, 24, 255), va);
                BlendRect(p, 0, H - 4, W, 4, new Color32(118, 12, 24, 255), va);
                BlendRect(p, 0, 0, 4, H, new Color32(96, 12, 28, 255), va * 0.85f);
                BlendRect(p, W - 4, 0, 4, H, new Color32(96, 12, 28, 255), va * 0.85f);
                BlendRect(p, 0, 0, W, 10, new Color32(118, 12, 24, 255), va * 0.6f);
                BlendRect(p, 0, H - 10, W, 10, new Color32(118, 12, 24, 255), va * 0.6f);
                BlendRect(p, 0, 0, 10, H, new Color32(96, 12, 28, 255), va * 0.51f);
                BlendRect(p, W - 10, 0, 10, H, new Color32(96, 12, 28, 255), va * 0.51f);
            }

            if (flashA > 0.01f)
            {
                Color32 fCol = MixC(new Color32(224, 38, 56, 255), new Color32(255, 228, 234, 255), flashA * 0.85f);
                AddRect(p, 0, 0, W, H, fCol, flashA * 0.44f);
                AddRect(p, SlotXs[4] - 4, SockY - 4, SockW + 8, SockH + 8, new Color32(255, 236, 240, 255), flashA * 0.42f);
            }

            return d >= 4 || _animActive;
        }

        public void DrawOverlay(KitPix p) { }

        // ============================================================
        //  入力処理 (難易度選択・ロック判定・ドラッグ・キー)
        // ============================================================

        /// <summary>目標難易度 <paramref name="rawGoal"/> への変更を試みる (ロック中なら状態を壊さずエラー通知)。</summary>
        public bool TrySelectLevel(int rawGoal, bool suppressRepeatError = false)
        {
            var st = ActiveState;
            if (st == null) return false;
            int cur = ClampedDifficulty(st);
            int goal = Mathf.Clamp(rawGoal, 0, ChallengeCards.MaxDifficulty);
            int cap = MaxSelectable(st);
            if (goal > cap)
            {
                if (!suppressRepeatError)
                {
                    string msg = "難易度 " + goal + " は、 " + (goal - 1) + " を踏破すると選べる";
                    if (onError != null) onError(msg);
                    else Game2DSfx.Error();
                }
                if (st.challengeDifficulty > cap)
                {
                    st.challengeDifficulty = cap;
                    SaveState();
                    return true;
                }
                return false;
            }
            if (goal == cur && st.challengeDifficulty == goal) return false;

            float fromLv = cur;
            if (_animActive)
            {
                float dur = _sinFlashActive ? SinTransDur : TransDur;
                float u = Mathf.Clamp01((Time.unscaledTime - _animT0) / dur);
                float inv = 1f - u;
                fromLv = Mathf.Lerp(_animFromLv < 0f ? cur : _animFromLv, cur, 1f - inv * inv * inv);
            }

            st.challengeDifficulty = goal;
            SaveState();

            _animFromLv = fromLv;
            _animT0 = Time.unscaledTime;
            _animLastDraw = _animT0;
            _animActive = true;
            _sinFlashActive = goal >= ChallengeCards.MaxDifficulty && cur < ChallengeCards.MaxDifficulty;

            if (goal >= ChallengeCards.MaxDifficulty) Game2DSfx.PlayOrFallback("challenge_lv10", "ui_confirm", 1f, 1f, -1f, 0.85f);
            else Game2DSfx.Play("ui_click", 1f, 0.90f + goal * 0.025f);
            return true;
        }

        private bool StepLevel(int delta)
        {
            var st = ActiveState;
            if (st == null || delta == 0) return false;
            int cur = ClampedDifficulty(st);
            int next = cur + delta;
            if (next < 0) return false;
            if (next > ChallengeCards.MaxDifficulty) return false;
            return TrySelectLevel(next);
        }

        private void ConfirmAndBack()
        {
            var st = ActiveState;
            if (st != null)
            {
                st.challengeDifficulty = ClampedDifficulty(st);
                SaveState();
            }
            Game2DSfx.PlayOrFallback("challenge_confirm", "ui_confirm");
            onBack?.Invoke();
        }

        private static bool Hit(Vector2 pt, RectInt r)
            => pt.x >= r.x && pt.x < r.x + r.width && pt.y >= r.y && pt.y < r.y + r.height;

        private static int GaugeRowAtY(float y)
            => Mathf.Clamp(Mathf.RoundToInt((GaugeYBot - y) / (float)GaugeStep), 0, ChallengeCards.MaxDifficulty);

        public bool Pointer(Vector2 local, bool inside, bool click)
        {
            bool dirty = false;
            int hb = -1, hr = -1;
            if (inside)
            {
                if (Hit(local, MetaTabRect)) hb = 0;
                else if (Hit(local, HelpBtnRect)) hb = 6;
                else if (Hit(local, CloseBtnRect)) hb = 1;
                else if (Hit(local, UpBtnRect)) hb = 2;
                else if (Hit(local, DnBtnRect)) hb = 3;
                else if (Hit(local, BackBtnRect)) hb = 4;
                else if (Hit(local, ConfirmBtnRect)) hb = 5;
                else
                {
                    for (int k = 0; k <= ChallengeCards.MaxDifficulty; k++)
                        if (Hit(local, GaugeRowRect(k))) { hr = k; break; }
                }
            }

            if (hb != _hoverBtn || hr != _hoverRow)
            {
                if (hb >= 0 || (hr >= 0 && hr <= MaxSelectable(ActiveState))) Game2DSfx.Play("ui_hover", 0.7f);
                _hoverBtn = hb;
                _hoverRow = hr;
                dirty = true;
            }

            if (!inside || !MouseHeld(0))
            {
                _draggingGauge = false;
                _dragWarnedLocked = false;
            }
            else if (_draggingGauge && local.x >= 10f && local.x <= 92f && local.y >= 56f && local.y <= 242f)
            {
                int k = GaugeRowAtY(local.y);
                int cap = MaxSelectable(ActiveState);
                if (k <= cap)
                {
                    if (TrySelectLevel(k)) dirty = true;
                }
                else if (!_dragWarnedLocked)
                {
                    _dragWarnedLocked = true;
                    TrySelectLevel(k);
                    dirty = true;
                }
            }

            float wheel = Wheel();
            if (inside && wheel != 0f)
            {
                if (StepLevel(wheel > 0f ? 1 : -1)) dirty = true;
            }

            if (!click || !inside) return dirty;

            switch (hb)
            {
                case 0:
                    Game2DSfx.Play("ui_tab");
                    onBack?.Invoke();
                    return true;
                case 1:
                    onClose?.Invoke();
                    return true;
                case 2:
                    StepLevel(1);
                    return true;
                case 3:
                    StepLevel(-1);
                    return true;
                case 4:
                    Game2DSfx.Play("ui_click");
                    onBack?.Invoke();
                    return true;
                case 5:
                    ConfirmAndBack();
                    return true;
                case 6:
                    Game2DTutorial.OpenTopic(TutorialTopics.Challenge, withFocus: true);
                    return true;
            }

            if (hr >= 0)
            {
                int cap = MaxSelectable(ActiveState);
                _draggingGauge = true;
                _dragWarnedLocked = hr > cap;
                TrySelectLevel(hr);
                return true;
            }
            return dirty;
        }

        public bool Keys()
        {
            bool animDirty = false;
            if (_animActive)
            {
                float now = Time.unscaledTime;
                float dur = _sinFlashActive ? SinTransDur : TransDur;
                if (now - _animT0 >= dur)
                {
                    _animActive = false;
                    _sinFlashActive = false;
                    animDirty = true;
                }
                else if (now - _animLastDraw >= AnimFrameStep)
                {
                    _animLastDraw = now;
                    animDirty = true;
                }
            }

            if (KeyDown(KeyCode.Escape))
            {
                onClose?.Invoke();
                return false;
            }
            if (KeyDown(KeyCode.Tab))
            {
                Game2DSfx.Play("ui_tab");
                onBack?.Invoke();
                return false;
            }
            if (KeyDown(KeyCode.UpArrow) || KeyDown(KeyCode.W) || KeyDown(KeyCode.RightArrow) || KeyDown(KeyCode.D))
            {
                return StepLevel(1) || animDirty;
            }
            if (KeyDown(KeyCode.DownArrow) || KeyDown(KeyCode.S) || KeyDown(KeyCode.LeftArrow) || KeyDown(KeyCode.A))
            {
                return StepLevel(-1) || animDirty;
            }
            bool space = KeyDown(KeyCode.Space);
            if (KeyDown(KeyCode.Return) || KeyDown(KeyCode.KeypadEnter) || space)
            {
                if (space) GameLoop.GameManager.ScreenUsedSpaceFrame = Time.frameCount;
                ConfirmAndBack();
                return false;
            }
            return animDirty;
        }
    }
}
