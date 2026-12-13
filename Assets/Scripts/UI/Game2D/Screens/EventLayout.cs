using System;
using System.Collections.Generic;
using EventSystem;

namespace UI.Game2D
{
    /// <summary>
    /// イベントの画面の配置 (2026-11-16・作者が見本 Captures/event_layout/sheet_v2.png で承認)。 寸法の式は<b>この 1 か所</b>で決める
    /// ── 描く側 (<see cref="EventScreenView"/>) と検算 (Tools/event_page_check) が同じ式を使う。 <b>UnityEngine に依存しない</b>。
    /// 単位は 480×270 の格子の dot。 字の送り幅・行送りは呼ぶ側が渡す (<see cref="Game2DJpFont.Advance"/>・<see cref="Game2DJpFont.LineH"/>)。
    ///
    /// <para>画面全体に背景の絵 → 左下に本文の板 (題・頁の位置・区切り線・本文 8 行・操作の行) → 右に選択肢の列
    /// (箱 = 番号・名前 1 行・右端に見せる代償の札。 選んでいる箱の下に説明の板 1〜2 行)。 選択肢は最後の頁だけ。</para>
    /// </summary>
    public static class EventLayout
    {
        public const int ScreenW = 480, ScreenH = 270;
        /// <summary>イベントの画面の左右の余白 (dot・<b>イベントだけの値</b>)。 上の帯・下の本文帯・右上の選択肢列はこの内側。 背景の絵だけは画面いっぱい。</summary>
        public const int EdgeX = 8;
        public const int SafeL = EdgeX, SafeR = ScreenW - EdgeX, SafeT = LcdSafeArea.T, SafeB = 262;

        // ── 上の帯 (航行の数値・K5b 枠 19px 高) ──
        /// <summary>帯の上端・高さ・左右の内側の余白・値と値の間・ラベルと値の間・アイコンと値の間。</summary>
        public const int BarY = 1, BarH = 19, BarPadX = 9, BarItemGap = 12, BarLabelGap = 4, BarIconGap = 3;
        public const int BarX = SafeL, BarW = SafeR - SafeL;

        // ── 下部 30% 全幅ナラティブ帯 (縦スクロール・y 177〜262) ──
        public const int PlateX = SafeL, PlateW = SafeR - SafeL, PlateH = 85, PlateY = 177;
        /// <summary>本文左端の余白 (x = PlateX + Pad = 20)。 右端はスクロールバー幅 (14px) と余白 (6px) を確保して BodyW = 432。</summary>
        public const int Pad = 12, ScrollReserve = 14;
        /// <summary>帯の上端から: 題の字の上端・本文の 1 行目の上端・下端余白。</summary>
        public const int TitleDy = 6, BodyDy = 25, BodyBotPad = 4;
        /// <summary>見出し行右端のボタン高さ・左右余白・ボタンの間。</summary>
        public const int OpH = 18, BtnPad = 8, BtnGap = 4;

        /// <summary>本文の折り返しの幅 (464 - 12 - 14 - 6 = 432)。</summary>
        public const int BodyW = PlateW - Pad - ScrollReserve - 6;
        /// <summary>見出し行のアクションボタン上端 (選択肢列の真下右寄せ・y = 180)。</summary>
        public static int OpY => PlateY + 3;

        // ── 右上の選択肢列 (背景アート x 0〜244, y 20〜176 を開けつつ「賽判定: NN%」も文字切れせず収容) ──
        public const int ColX = 246, ColW = SafeR - ColX;
        /// <summary>箱の高さと箱の間。</summary>
        public const int BoxH = 20, BoxGap = 3;
        /// <summary>箱の左端から番号・名前の字の左端。 札は箱の右端から ChipR 内側で右寄せ。</summary>
        public const int NumDx = 6, NameDx = 16, ChipR = 6;
        /// <summary>札と札の間・名前と札の間。</summary>
        public const int ChipGap = 5, NameChipGap = 4;
        /// <summary>砂時計の絵の幅と、 絵と数の間。</summary>
        public const int HourglassW = 7, HourglassGap = 2;
        /// <summary>説明の板: 行数の上限・内側の余白 (上下・左右)・選択箱直下の隙間。</summary>
        public const int NoteLines = 2, NotePadY = 2, NotePadX = 6, NoteGap = 2;
        public const int NoteW = ColW - 4 - 2 * NotePadX;
        /// <summary>選んでいる箱の左端の帯の幅。</summary>
        public const int SelBarW = 2;
        /// <summary>選択肢列の上下安全域 (上の帯の下〜本文帯の上・利用可能高さ 153px)。</summary>
        public const int ColSafeT = BarY + BarH + 2, ColSafeB = PlateY - 2;
        /// <summary>選択肢列の縦中央基準。</summary>
        public const int ColCenterY = (ColSafeT + ColSafeB) / 2;

        /// <summary>帯に並べる値 1 つ。 icon = "heart"/"coin"/"hourglass" (null なら無し)・label = 暗い字・value = 明るい字・warn = 警告色。</summary>
        public struct BarItem { public string icon, label, value; public bool warn; }

        /// <summary>帯アイコンの正確な描画幅 (heart = 12px・coin/hourglass = 9px)。</summary>
        public static int BarIconW(string icon)
        {
            if (string.IsNullOrEmpty(icon)) return 0;
            return icon == "heart" ? 12 : 9;
        }

        /// <summary>値 1 つの幅。</summary>
        public static int BarItemW(BarItem it, Func<char, int> adv)
        {
            int iw = BarIconW(it.icon);
            return (iw > 0 ? iw + BarIconGap : 0)
                 + (string.IsNullOrEmpty(it.label) ? 0 : Width(it.label, adv) + BarLabelGap)
                 + Width(it.value, adv);
        }

        /// <summary>帯の中身の幅 (左右の余白を含む)。 これが <see cref="BarW"/> 以下なら収まる。</summary>
        public static int BarContentW(List<BarItem> items, Func<char, int> adv)
        {
            int w = 2 * BarPadX;
            if (items == null) return w;
            for (int i = 0; i < items.Count; i++) w += BarItemW(items[i], adv) + (i > 0 ? BarItemGap : 0);
            return w;
        }

        /// <summary>字を高さ h の箱の上下の真ん中に置く下げ幅 (cell = 字の高さ)。</summary>
        public static int TextDy(int h, int cell) => (h - cell + 1) / 2;

        /// <summary>本文ビューポートに同時表示できる行数 (56 / lineH: 標準 14 で 4 行・最大 16 で 3 行)。</summary>
        public static int BodyLinesFit(int lineH) => (PlateY + PlateH - BodyBotPad - (PlateY + BodyDy)) / lineH;

        /// <summary>説明の板の高さ (行 0 = 板を出さない)。</summary>
        public static int NoteH(int lines, int lineH) => lines <= 0 ? 0 : lines * lineH + 2 * NotePadY;

        /// <summary>列の高さ (箱 n 個 + 選択箱直下の説明板 noteH)。</summary>
        public static int ColumnH(int n, int noteH) => n <= 0 ? 0 : n * BoxH + (n - 1) * BoxGap + (noteH > 0 ? NoteGap + noteH : 0);

        /// <summary>列の上端。 列の真ん中を <see cref="ColCenterY"/> に置き、 [<see cref="ColSafeT"/>, <see cref="ColSafeB"/>] 内に収める。
        /// maxNoteH = どの箱を選んでも足りるよう取る説明の板の高さ (選びかえで列の上端が動かないように)。</summary>
        public static int ColumnTop(int n, int maxNoteH)
        {
            int h = ColumnH(n, maxNoteH);
            int y = ColCenterY - h / 2;
            if (y + h > ColSafeB) y = ColSafeB - h;
            if (y < ColSafeT) y = ColSafeT;
            return y;
        }

        /// <summary>列が上の帯と本文帯の間の安全域に収まるか。</summary>
        public static bool ColumnFits(int n, int maxNoteH) => ColumnTop(n, maxNoteH) >= ColSafeT && ColumnTop(n, maxNoteH) + ColumnH(n, maxNoteH) <= ColSafeB;

        /// <summary>札 1 枚の幅。</summary>
        public static int ChipW(EventChoice.CostChip c, Func<char, int> adv) => (c.turns ? HourglassW + HourglassGap : 0) + Width(c.text, adv);

        /// <summary>札を並べた幅 (札の間を含む)。 無ければ 0。</summary>
        public static int ChipsW(List<EventChoice.CostChip> chips, Func<char, int> adv)
        {
            if (chips == null || chips.Count == 0) return 0;
            int w = 0;
            foreach (var c in chips) w += ChipW(c, adv);
            return w + (chips.Count - 1) * ChipGap;
        }

        /// <summary>名前に使える幅 (札の幅 chipsW を引いた残り)。 これを超える名前は末尾を「…」で切る。</summary>
        public static int NameRoom(int chipsW) => ColW - NameDx - ChipR - (chipsW > 0 ? chipsW + NameChipGap : 0);

        public static int Width(string s, Func<char, int> adv)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int w = 0; foreach (var ch in s) w += adv(ch);
            return w;
        }
    }
}
