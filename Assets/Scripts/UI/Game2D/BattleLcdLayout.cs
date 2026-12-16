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

        // ── カード (72×68 案1 コンパクト充実メタル枠 + 中央下クランプ差し口 + 5枚〜軽重ね扇カーブ) ──
        /// <summary>カードの大きさ (下側拡張で 62×36 の絵を 81% 非遮蔽に保ちつつ、ソケット横の空洞を排した充実メタル底板)。</summary>
        public const int CardW = 72, CardH = 68;
        /// <summary>名前の帯の高さ (上端から)。</summary>
        public const int BandH = 16;
        /// <summary>絵の窓 (カードの左上から): 位置と大きさ (既存 62×36 CardArt 無拡縮 1:1)。</summary>
        public const int ArtX = 5, ArtY = 18, ArtW = 62, ArtH = 36;
        /// <summary>出目の差し口 (カード中央下・20×20)。 2 個挿せる札は中央対称に 2 つ並べる (<see cref="SockXOf"/>)。</summary>
        public const int SockX = 26, SockY = 46, SockSize = 20, SockGap = 4, SockStep = SockSize + SockGap;
        /// <summary>挿したカードを持ち上げる量 (dot・半顔出し時も挿し済み札は展開位置より Lift だけ上で常時露出)。</summary>
        public const int Lift = 3;
        /// <summary>ホバー／ドラッグ対象カードの最前面リフト量 (dot) と、両隣カードを左右へ逃がす幅 (dot)。</summary>
        public const int HoverLift = 6, HoverSpread = 6;
        /// <summary>手札の並び: 左端・右端 (画面中心 240 に対し完全左右対称 96..384)・基準の送り (72幅で64送り=8px軽重ね)・展開時の上端。</summary>
        public const int HandX0 = 96, HandX1 = 384, HandStep = 64, HandY = 192;
        /// <summary>弧 (中央が高く端ほど下がる二次カーブ) の最大下げ量。</summary>
        public const int Arc = 4;
        /// <summary>手札に触っていない間に下げる量 (展開 HandY=192 + HandPeek=40 = y 232。敵足もと y 232 に被らず、レア金冠・名前帯・絵上部 20px が常時見える)。</summary>
        public const int HandPeek = 40;
        /// <summary>解決の間に手札を引っ込める距離 (下へ・レア金冠 3px ごと画面外へ収納)。</summary>
        public const int HandHide = 78;
        /// <summary>札の印 (「残す」「停止」「不発」など) の左端と上端 (左寄せ配置により右隣カードと重なっても隠れない)。</summary>
        public const int LabelLeft = ArtX + 2, LabelRight = ArtX + ArtW - 1, LabelY = ArtY + 1;

        /// <summary>差し口 k (cap 個中) のカード左上からの x。</summary>
        public static int SockXOf(int k, int cap)
        {
            if (cap <= 1) return (CardW - SockSize) / 2;
            int total = cap * SockSize + (cap - 1) * SockGap;
            return (CardW - total) / 2 + k * SockStep;
        }

        /// <summary>敵の立ち位置を、 演出の元の床 (BattleMotion.FloorY) から下げる量 (2026-12-06 作者・手札を隠す代わり)。 武器の絵と当たりの演出も同じだけ下げる (Game2DBattleFx)。</summary>
        public const int EnemyDrop = 28;

        // ── 床の出目 ──
        /// <summary>1 個目の出目の左上と送り。 3 個で 1 段・4 個目からは上の段へ (仮)。 右端は敵の左下の「構え」の字 (x 170〜・Game2DBattleFx.DrawMarks) にかからない所まで。</summary>
        public const int FloorX = 96, FloorY = 162, FloorStepX = 24, FloorZig = 6, FloorRowStep = 26, FloorPerRow = 3;

        // ── 敵の棒 (頭上・案1 上下一体真鍮フード: 上段 14px フード + 8px 液体ガラス管 + 直下 5px ニキシー管) ──
        /// <summary>棒 (真鍮枠上下 1px + 中身 6px 液体ガラス管 = 8px) の左端と上端 (敵の体の中心・足もとからのずれ) と幅。
        /// 直下に混乱のニキシー管ゲージ (全高 5px = 上下 1px スモークガラス壁 + 中身 3px 真空管・ボスだけ)。</summary>
        public const int EBarDx = -51, EBarDy = -131, EBarW = 102, EBarH = 8, EGaugeH = 5;
        /// <summary>案1 上段 HP 数値フードの高さ・バー上端からのずれ・右端から行動予告までの余白。</summary>
        public const int EHoodH = 14, EHoodDy = -15, EIntentGap = 11, EIntentDy = -7;
        /// <summary>右端 K5b 数値タグ (互換定数)。</summary>
        public const int ENumGap = 7, ENumDy = -3, ENumH = 16;

        // ── 左下: 自分 (K5b 1×1 dot 方針 B-1・HP 板専用) / 中左: 軸リソースゲージ (装填・臨界・充電) ──
        /// <summary>自分の HP の棒 (左端・右端・中身の上端)。</summary>
        public const int MBarX0 = 16, MBarX1 = 92, MBarY = 250;
        /// <summary>HP の数字の行の上端。</summary>
        public const int MNumY = 236;
        /// <summary>左列の板 (HP・軸リソースゲージ) の左端と HP 板の幅 (K5b 1×1 dot 枠)。</summary>
        public const int LeftX = 16, LeftW = 78;
        /// <summary>HP の板の上端と高さ。 数字と棒の行は <see cref="MNumY"/>・<see cref="MBarY"/> (航行の下の帯・報酬盤と同じ高さ) で、 棒は板の中 (<see cref="HpBarX"/> から幅 <see cref="HpBarW"/>)。</summary>
        public const int HpPlateY = 232, HpPlateH = 28, HpBarX = 20, HpBarW = 70;
        /// <summary>戦闘 HUD 専用の HP 計器アンカー (y=220..246 常時固定・直下に 11px 下開きシールドフラップ y=246..257 を収容しシールド 0↔N で上下ブレ 0px)。</summary>
        public const int BattleHpPlateY = 220, BattleMNumY = 223, BattleMBarY = 239, BattleHpTubeX = LeftX + 5, BattleHpTubeW = LeftW - 10;
        /// <summary>戦闘 HUD 左下 HP 計器の直上に出す任意補正行 (与ダメ+...% / 徒労) の y (待機帯下端 188 と BattleHpPlateY=220 の間へ非干渉配置)。</summary>
        public const int BattleModLineY = 205;
        /// <summary>中左の軸リソースゲージ (装填・臨界・充電) の統一幅・高さ・ピッチ・起点 y (1.B: 1〜2 個は y=74 起点、3 個同時は y=60 起点で Status 下端 57〜待機帯上端 120 に収容)。</summary>
        public const int BattleGaugeW = 108, AxisGaugeH = 18, AxisGaugeStep = 20, AxisGaugeY2 = 74, AxisGaugeY3 = 60;
        /// <summary>充電ゲージの既定上端と高さ (中左の軸リソーススタックへ統合)。</summary>
        public const int ChgY = AxisGaugeY2, ChgH = AxisGaugeH;
        /// <summary>シールドの行・与ダメの補正の行の送り (左下 HP 板の直上へ積む・どちらも出す物がある時だけ)。</summary>
        public const int LeftRowStep = 16;

        /// <summary>中左の軸リソースゲージ (装填 / 臨界 / 充電) のスロット <paramref name="slotIndex"/> の上端 y。</summary>
        public static int AxisGaugeY(int slotIndex, int activeCount)
            => (activeCount >= 3 ? AxisGaugeY3 : AxisGaugeY2) + slotIndex * AxisGaugeStep;

        // ── 右コンソール (案 S1-B: 独立プレート 3 枚・常時表示・左下 HP 16..94 と左右対称の 386..464) ──
        /// <summary>右コンソール全体の占有領域 (幅 78・高さ 85・待機帯 y=120..170 の 4px 下へ非干渉配置)。</summary>
        public const int ConsoleX = 386, ConsoleY = 174, ConsoleW = 78, ConsoleH = 85;
        /// <summary>上段: 「振り直す」独立プレート ([E] + 振り直す + 残数/賭場-1)。</summary>
        public const int RerollX = 388, RerollY = 178, RerollW = 76, RerollH = 18;
        /// <summary>中段: 「オート配置」独立プレート ([Q] + オート配置)。</summary>
        public const int SideX = 388, SideY = 199, SideW = 76, SideH = 18, SideStep = 21;
        /// <summary>下段: 「FIGHT!」内部電球発光クリムゾンランプ (y=223..259・左下自機 HP y=220..256 と高さ揃い)。</summary>
        public const int GoX = 388, GoY = 223, GoW = 76, GoH = 36;
        /// <summary>統一待機帯 (1.B: -18px 上昇 y=120..170・床ダイス FloorY=162 維持・右コンソール y=174 と完全非干渉)。</summary>
        public const int BandY0 = 120, BandY1 = 170, BandDiceCx = 100, BandDividerX = 178, BandTextX = 188;
        /// <summary>右コンソール直上へ積む充電トグル (再起動・オーバークロック・下から積む): 右端・1 行目上端 (RerollY=178 の上)・送り・高さ。</summary>
        public const int SideRight = 464, ReadY = 156, ReadStep = 18, ReadH = 16;
        /// <summary>右上 山札／使用済／廃棄 (K3・真鍮リベット計器枠: 右端・上端・高さ)。</summary>
        public const int DeckRight = 464, DeckY = 9, DeckH = 21;
        /// <summary>右上 激化ゲージ G1 (山札直下・幅 86px 左右揃え・倍率 + 次段階進捗セグメント)。</summary>
        public const int EscRight = 464, EscY = 33, EscW = 86, EscH = 18;

        // ── 左上 ──
        /// <summary>持ち物のボタン (袋の絵・航行の画面と同じ) の左上と一辺、 直下のステータスボタン、 発動中秘宝の列の左端・上端・送り (18×18 RarityFrame + 2px 間隔 = 20px)・右の止め。</summary>
        public const int InvX = 16, InvY = 9, InvSize = 22, StatusX = InvX, StatusY = InvY + InvSize + 4, StatusSize = InvSize, RelicX = 46, RelicY = 10, RelicPitch = 20, RelicRight = 380;

        // ── 敵の頭上 ──
        /// <summary>予告の行 (Game2DBattleFx.DrawMarks と同じ行・足もとから) と、 その上の前触れの行 (16px アイコン非干渉)。 予告の行の下に HP の棒 (EBarDy)。</summary>
        public const int HeadIntentDy = -147, HeadNextDy = -163;
        /// <summary>激化の段の印 (5×5 ダイヤ灯火) の大きさ・送り・最大の段。</summary>
        public const int PipSize = 5, PipStep = 6, PipMax = 5;

        // ── 説明の帯 ──
        public const int TipMaxW = 220, TipLinesMax = 7;

        // ── 完全版コンボ演出 (v8 最終モック準拠・480×270 整数 dot・左上単一バッグ統一 / HP 板非干渉) ──
        /// <summary>コンボ青帯の中央 x と下端 y (左下 HP 板 x=16..94 から右へ離し、左辺の飛行路と右安全端を確保する)。</summary>
        public const int ComboBandCx = 260, ComboBandBottom = 261;
        /// <summary>コンボ展開・回収先となる左上単一バッグ (持ち物ボタン <see cref="InvX"/>・<see cref="InvY"/>・<see cref="InvSize"/> と完全統一)。</summary>
        public const int ComboBagX = InvX, ComboBagY = InvY, ComboBagSize = InvSize;
        public const int ComboBagCx = InvX + InvSize / 2, ComboBagCy = InvY + InvSize / 2;
        /// <summary>1 段/2 段時の青帯上端・アイコン行 y・計算式 y (名前バー廃止により青帯との間に 32px の完全無遮蔽飛行空間を確保)。</summary>
        public const int ComboBandY0Row1 = 233, ComboBandY0Row2 = 213;
        public const int ComboIconYRow1 = 237, ComboIconYRow2 = 216, ComboPitchYRow2 = 22;
        public const int ComboFormulaY0Row1 = 182, ComboFormulaY0Row2 = 162, ComboFormulaH = 22;
        /// <summary>固定幅 3 スロット計算式の既定最小寸法 ([剣 N] 42 + × 15 + [M%] 38 + = 13 + [R] 34 + 左右余白 6×2 = 154px・K5b 5×5 角スタッド非干渉)。</summary>
        public const int ComboFormSlotH = 16, ComboFormPadX = 6, ComboFormWLeft = 42, ComboFormWOp = 15, ComboFormWRight = 38, ComboFormWEq = 13, ComboFormWRes = 34;
        /// <summary>青帯の最大表示枠数 (20 枠 = 10×2。21 個以上は先頭 19 個 + 20 枠目に +N 集約バッジ)。</summary>
        public const int ComboMaxSlots = 20, ComboCols2Row = 10;

        /// <summary>カード i (m 枚中) の左上 x と、 弧の分の下げ。 5 枚時から 8px 軽重ね＋二次カーブで扇状に並べる。</summary>
        public static void CardPos(int i, int m, out int x, out int arcDy) => CardPos(i, m, -1, 0, out x, out arcDy);

        /// <summary>カード i (m 枚中) の左上 x と弧の下げ。 focusIdx &gt;= 0 のとき両隣を spread だけ左右へ逃がし、手札安全領域 [HandX0..HandX1-CardW] にクランプする。</summary>
        public static void CardPos(int i, int m, int focusIdx, int spread, out int x, out int arcDy)
        {
            if (m <= 0) { x = HandX0; arcDy = 0; return; }
            int avail = HandX1 - HandX0;
            int step = m > 1 ? System.Math.Min(HandStep, (avail - CardW) / (m - 1)) : HandStep;
            int total = CardW + (m - 1) * step, x0 = HandX0 + (avail - total) / 2;
            int dx = 0;
            if (focusIdx >= 0 && spread > 0 && i != focusIdx)
            {
                int dir = i < focusIdx ? -1 : 1;
                dx = dir * (System.Math.Abs(i - focusIdx) == 1 ? spread : spread / 2);
            }
            int rawX = x0 + i * step + dx;
            x = System.Math.Max(HandX0, System.Math.Min(HandX1 - CardW, rawX));
            float half = (m - 1) / 2f;
            float u = half <= 0f ? 0f : System.Math.Abs(i - half) / half;
            arcDy = (int)System.Math.Round(Arc * u * u);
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
