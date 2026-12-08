namespace UI.Game2D
{
    /// <summary>
    /// 液晶の中に描く戦闘の画面 (<see cref="Game2DBattleLcd"/>・2026-11-16 の大規模改修 第 1 段) の場所と大きさ (480×270 の dot・左上が原点)。
    /// 見本は Captures/ui_layout/scene/still.png (描いた道具 = wt/hb の Tools/pixelfx/lab/ui_scene_mock.py の <c>cpos</c>・<c>FLOOR</c>・<c>EB</c>・<c>MB</c>・<c>ORB</c>・<c>card()</c>)。
    /// 見本は敵の足もとが y 188 だが、 ゲームの敵 (BattleMotion.FloorY = 204) に合わせて、 床の出目と棒を下げ、 札の行を 2 dot 下げた。
    /// <para><b>カードの寸法はここの 1 か所だけ</b> (枠の絵は未決 ── 候補は Captures/ui_layout/card_frames/v2/・64×58 に変わる可能性がある)。
    /// 枠の絵を差し替える時は <see cref="CardW"/>〜<see cref="SockY"/> を変え、 描き方は <see cref="Game2DBattleLcd"/> の DrawCardFrame だけを差し替える。</para>
    /// <b>UnityEngine に依存しない</b> (数だけ)。
    /// </summary>
    public static class BattleLcdLayout
    {
        // ── 端から安全に見える範囲 (2026-11-16・実機確認で端の物が切れた) ──
        //   液晶のシェーダ (Assets/Shaders/Game2DLcdScreen.shader の frag の頭・樽型の湾曲 「元 = 中心 × (1 + k·r²) / (1 + k·(2 − f))」)。 k = _Curve は
        //   Assets/Settings/Game2DLcdScreen.mat で 0.07 (設定の「湾曲」で 0〜2 倍・上限 0.2)。 式の置き場は Game2DPointer.LcdDot。
        //   f = _CurveFit = 1 (既定・2026-11-16 作者の決定): 縁の中央がちょうど絵の端に合い、 <b>絵は 1 dot も画面の外へ出ない</b> (四隅は画面の背景色の楔・横 13 × 縦 7 dot ほど)。
        //     この矩形は、 もう欠けを避けるためではなく、 四隅の楔と見た目の余白のための値 (旧い合わせ方の時に決めた値をそのまま使っている)。
        //   旧い合わせ方 f = 0 (四隅を絵の端に合わせ、 見える範囲は長方形・見比べ用 QaBattle.LcdCurveFit(0)) で見える範囲は、 上下は x 240 で y 8〜261・x 96 で y 5〜264 /
        //     左右は y 135 で x 15〜464・y 200 で x 11〜468 (縁の中央で左右 14.7・上下 8.3 dot が外へ出る)。 この矩形はそれを避けるために決めた値。
        /// <summary>安全に見える矩形 (左・上・右・下の端の dot・含む)。</summary>
        public const int SafeX0 = 16, SafeY0 = 9, SafeX1 = 464, SafeY1 = 259;
        /// <summary>液晶の中で動かす部品 (手札の引っ込み・格納) の 1 コマの最大の移動 (dot)。 液晶の残像 (シェーダの _Ghost・前のコマを 38% で lighten) が
        /// 離れた 2 段に見えないよう、 1 コマで大きく飛ばさない (2026-11-16・実機確認で手札が 2 段に見えた)。</summary>
        public const int MaxStepPerFrame = 6;

        // ── カード (仮の枠: 見本と同じ単純な枠をコードで描く) ──
        /// <summary>カードの大きさ。</summary>
        public const int CardW = 64, CardH = 52;
        /// <summary>名前の帯の高さ (上から)。</summary>
        public const int BandH = 14;
        /// <summary>絵の窓 (カードの左上から): 位置と大きさ。</summary>
        public const int ArtX = 1, ArtY = 14, ArtW = 62, ArtH = 36;
        /// <summary>出目の差し口 (カードの左上から・左下に置く)。 中に 18×18 の出目 (<see cref="Game2DDiceRoll.Face"/>) が入る。 2 個挿せる札は右へ <see cref="SockStep"/> ずらして 2 つ目を置く (仮)。</summary>
        public const int SockX = 1, SockY = 31, SockSize = 20, SockStep = 21;
        /// <summary>挿したカードを持ち上げる量 (dot)。 2026-11-16: 5 → 3 (札の底を安全な範囲に入れるために行を上げ、 敵の棒との間を詰めた)。</summary>
        public const int Lift = 3;
        /// <summary>手札の並び: 左端・右端 (この間に並べる)・基準の送り・行の上端 (弧の分を足す)。</summary>
        public const int HandX0 = 96, HandX1 = 426, HandStep = 66, HandY = 207;      // 2026-11-16: 216 → 207 (真ん中の札の底 y 258・端の札は弧で y 260)
        /// <summary>弧 (端ほど下げる) の最大。 5 枚の時に見本の [2, 1, 0, 1, 2]。</summary>
        public const int Arc = 2;
        /// <summary>手札に触っていない間に下げる量 (2026-12-08 B-1: 名前帯 14px + 絵の上部 12px が常時見え、 敵の足もと y 232 に被らない半顔出し位置 y 233)。 マウスを手札に乗せる・出目や札を押す、 で上がる。</summary>
        public const int HandPeek = 26;
        /// <summary>敵の立ち位置を、 演出の元の床 (BattleMotion.FloorY) から下げる量 (2026-12-06 作者・手札を隠す代わり)。 武器の絵と当たりの演出も同じだけ下げる (Game2DBattleFx)。</summary>
        public const int EnemyDrop = 28;
        /// <summary>解決の間に手札を引っ込める距離 (下へ・画面の外まで)。</summary>
        public const int HandHide = 66;
        /// <summary>札の印 (「残す」「停止」「不発」など) の字の右端と上端 (カードの左上から・絵の窓の右上の角)。
        /// 2026-11-16: 札の上 (上端 − 13) に置いていたが、 敵の HP の棒を足もとの上 (y 197〜) へ上げたので、 持ち上げた札の上の字が棒と棒の右の数と同じ行に並んで重なった。
        /// 窓の右上は端子のマーク (窓の中央 17×17) の右で空いている (字 2 つ = 16 dot まで)。</summary>
        public const int LabelRight = ArtX + ArtW - 1, LabelY = ArtY + 1;

        // ── 床の出目 ──
        /// <summary>1 個目の出目の左上と送り。 3 個で 1 段・4 個目からは上の段へ (仮)。 右端は敵の左下の「構え」の字 (x 170〜・Game2DBattleFx.DrawMarks) にかからない所まで。</summary>
        public const int FloorX = 96, FloorY = 162, FloorStepX = 24, FloorZig = 6, FloorRowStep = 26, FloorPerRow = 3;

        // ── 敵の棒 (頭上・2026-12-06 作者: HP の棒は頭上・その下に混乱の黄色いゲージ) ──
        /// <summary>棒 (枠 1 dot + 中身 5 dot) の左端と上端 (敵の体の中心・足もとからのずれ) と幅。</summary>
        /// 上端は頭上の基準の足もとから (頭の上 11 dot)。 そのすぐ下に混乱のゲージ (枠 1 dot + 中身 2 dot・ボスだけ)。 体の上の端 (−120) までに収める。
        public const int EBarDx = -50, EBarDy = -131, EBarW = 102, EBarH = 7, EGaugeH = 4;
        /// <summary>数字の左端 (棒の右端から) と上端 (棒の上端から)。</summary>
        public const int ENumGap = 5, ENumDy = -4;

        // ── 左下: 自分 ──
        /// <summary>自分の HP の棒 (左端・右端・中身の上端)。</summary>
        public const int MBarX0 = 16, MBarX1 = 92, MBarY = 252;
        /// <summary>HP の数字の行の上端。</summary>
        public const int MNumY = 238;
        /// <summary>左下の板 (振り直す・充電・HP) の左端と幅。 板は 黒い縁 1 + 帯 1 + 面・四隅を斜めに落とす (<see cref="Game2DBattleLcd"/> の Plate)。</summary>
        public const int LeftX = 16, LeftW = 78;
        /// <summary>HP の板の上端と高さ。 数字と棒の行は <see cref="MNumY"/>・<see cref="MBarY"/> のまま (航行の下の帯と同じ高さ) で、 棒は板の中 (<see cref="HpBarX"/> から幅 <see cref="HpBarW"/>)。</summary>
        public const int HpPlateY = 235, HpPlateH = 25, HpBarX = 20, HpBarW = 70;
        /// <summary>充電の板 (数の窓 + ランプ 10 個 + 巡った回数の点 3 つ) と、 その上の「振り直す」の板の上端と高さ。</summary>
        public const int ChgY = 215, ChgH = 18, RerollY = 197, RerollH = 16;
        /// <summary>シールドの行・与ダメの補正の行の送り (左下の板の上に積む・どちらも出す物がある時だけ)。</summary>
        public const int LeftRowStep = 13;

        // ── 右 ──
        /// <summary>「決める」の板 (主のボタン・押せる時は琥珀の面)。 手札の右 (<see cref="HandX1"/>) から安全な範囲の右端まで。</summary>
        public const int GoX = 428, GoY = 212, GoW = 36, GoH = 46;
        /// <summary>右の列の操作 (おまかせ・逃げる) の板: 左端・幅・1 個目の上端・送り・高さ。 消耗品は持ち物の画面から使う。</summary>
        public const int SideX = 408, SideW = 56, SideY = 171, SideStep = 17, SideH = 16;
        /// <summary>操作の上に積む見込みの行 (再起動・ジャスト防御など・出ている物だけを下から詰める): 右端・1 行目の上端・送り・高さ。</summary>
        public const int SideRight = 464, ReadY = 155, ReadStep = 15, ReadH = 14;
        /// <summary>山と捨て札の枚数の板 (右上・右端と上端と高さ)。</summary>
        public const int DeckRight = 464, DeckY = 9, DeckH = 15;

        // ── 左上 ──
        /// <summary>持ち物のボタン (袋の絵・航行の画面と同じ) の左上と一辺、 秘宝の列の左端・上端・送り・右の止め。</summary>
        public const int InvX = 16, InvY = 9, InvSize = 20, RelicX = 52, RelicY = 9, RelicPitch = 18, RelicRight = 380;

        // ── 敵の頭上 ──
        /// <summary>予告の行 (Game2DBattleFx.DrawMarks と同じ行・足もとから) と、 その上の前触れの行。 予告の行の下に HP の棒 (EBarDy)。</summary>
        public const int HeadIntentDy = -147, HeadNextDy = -161;
        /// <summary>激化の段の印 (小さな四角) の大きさ・送り・最大の段。</summary>
        public const int PipSize = 4, PipStep = 6, PipMax = 5;

        // ── 説明の帯 ──
        public const int TipMaxW = 220, TipLinesMax = 7;

        // ── 完全版コンボ演出 (v4 モック準拠・480×270 整数 dot・HP 板/右下バッグ非干渉) ──
        /// <summary>コンボ青帯の中央 x と下端 y (左下 HP 板 x=16..94 と右下バッグ x=436..458 の間に収める)。</summary>
        public const int ComboBandCx = 260, ComboBandBottom = 261;
        /// <summary>解決フェーズ中のコンボ発動時のみ表示する右下バッグ (左上持ち物ボタンは変えない)。</summary>
        public const int ComboBagX = 436, ComboBagY = 236, ComboBagSize = 22;
        public const int ComboBagCx = ComboBagX + ComboBagSize / 2, ComboBagCy = ComboBagY + ComboBagSize / 2;
        /// <summary>1 段/2 段時の青帯上端・アイコン行 y・コールアウト y・計算式 y。</summary>
        public const int ComboBandY0Row1 = 233, ComboBandY0Row2 = 213;
        public const int ComboIconYRow1 = 237, ComboIconYRow2 = 216, ComboPitchYRow2 = 22;
        public const int ComboCalloutY0Row1 = 211, ComboCalloutY0Row2 = 192, ComboCalloutH = 16;
        public const int ComboFormulaY0Row1 = 186, ComboFormulaY0Row2 = 167, ComboFormulaH = 22;
        /// <summary>固定幅 2 スロット計算式の既定寸法 (基礎 52 + × 15 + 倍率 35 + 左右余白 4×2 = 110px)。</summary>
        public const int ComboFormSlotH = 16, ComboFormPadX = 4, ComboFormWLeft = 52, ComboFormWOp = 15, ComboFormWRight = 35;
        /// <summary>青帯の最大表示枠数 (20 枠 = 10×2。21 個以上は先頭 19 個 + 20 枠目に +N 集約バッジ)。</summary>
        public const int ComboMaxSlots = 20, ComboCols2Row = 10;

        /// <summary>カード i (m 枚中) の左上 x と、 弧の分の下げ。 5 枚の時に見本の cpos (96 + 66i) と同じ。 枚数が多い時は送りを詰める (重ねる・仮)。</summary>
        public static void CardPos(int i, int m, out int x, out int arcDy)
        {
            if (m <= 0) { x = HandX0; arcDy = 0; return; }
            int avail = HandX1 - HandX0;
            int step = m > 1 ? System.Math.Min(HandStep, (avail - CardW) / (m - 1)) : HandStep;
            int total = CardW + (m - 1) * step, x0 = HandX0 + (avail - total) / 2;
            x = x0 + i * step;
            float half = (m - 1) / 2f;
            arcDy = half <= 0f ? 0 : (int)System.Math.Round(Arc * System.Math.Abs(i - half) / half);
        }

        /// <summary>振っている間の出目 i (n 個中) の左上 (2026-12-06 作者: 画面の中央に並べる)。 2 倍で回る立方体 (幅 60 dot ほど) が重なりすぎない送り。 多い時は詰める。</summary>
        public const int RollCy = 120, RollStep = 56;
        public static void RollPos(int i, int n, out int x, out int y)
        {
            int step = n > 1 ? System.Math.Min(RollStep, (SafeX1 - SafeX0 - 60) / (n - 1)) : 0;
            x = 240 + (int)System.Math.Round((i - (n - 1) / 2.0) * step) - 9; y = RollCy - 9;
        }

        /// <summary>床の出目 i (n 個中) の左上。</summary>
        public static void FloorPos(int i, out int x, out int y)
        {
            int row = i / FloorPerRow, col = i % FloorPerRow;
            x = FloorX + col * FloorStepX + (row % 2) * (FloorStepX / 2);
            y = FloorY - row * FloorRowStep + ((col & 1) == 1 ? FloorZig : 0);
        }
    }
}
