using System.Collections.Generic;
using EventSystem;
using UI.Game2D.Battle;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// イベントの画面の絵 (v3: 上の帯 + 右上に選択肢列 + 下部 30% 全幅縦スクロール本文帯・アンティーク真鍮 K5b)。
    /// 液晶の中身 (480×270 の作図面) をまるごと描き、 背景の絵 (x 0〜274, y 20〜176) を広く見せる。
    /// 寸法は <see cref="EventLayout"/>。 液晶へ写すのは <see cref="Game2DEventScreen"/>。 中身は <see cref="Game2DPhaseScreens"/> が詰める。
    /// </summary>
    public sealed class EventScreenView
    {
        // ── 色 (アンティーク・チャコールセピア + 真鍮・琥珀 K5b パレット) ──
        private static readonly Color32 Ink = new Color32(232, 220, 196, 255), Rim = new Color32(9, 6, 4, 255), Dim = new Color32(162, 146, 122, 255),
            PlateFill = new Color32(20, 15, 11, 255), SelFill = new Color32(118, 86, 44, 255), SelBar = new Color32(255, 246, 214, 255),
            ChipCol = new Color32(224, 198, 128, 255), Gain = new Color32(138, 214, 146, 255), Warn = new Color32(242, 178, 86, 255),
            Bad = new Color32(246, 128, 114, 255), Off = new Color32(154, 144, 130, 255), NoBackdrop = new Color32(20, 15, 11, 255),
            VignetteCol = new Color32(10, 8, 6, 255), HairlineShadow = new Color32(32, 24, 16, 255);

        // ── 黒銀パレット (voidPalette = true・裂け目の前 RiftChoice 等の Null Point 場面用・#66) ──
        private static readonly Color32
            VInk = new Color32(224, 228, 244, 255), VDim = new Color32(142, 148, 178, 255),
            VPlateFill = new Color32(13, 13, 21, 255), VSelFill = new Color32(42, 44, 68, 255), VSelBar = new Color32(244, 246, 255, 255),
            VGoldDim = new Color32(62, 66, 94, 255), VGoldMid = new Color32(124, 130, 166, 255), VGoldHi = new Color32(186, 194, 228, 255),
            VAmberHi = new Color32(236, 240, 255, 255), VNoteTxt = new Color32(180, 194, 226, 255),
            VNoBackdrop = new Color32(7, 6, 12, 255), VVignetteCol = new Color32(6, 6, 11, 255), VHairlineShadow = new Color32(16, 16, 28, 255);

        private Color32 PInk => voidPalette ? VInk : Ink;
        private Color32 PDim => voidPalette ? VDim : Dim;
        private Color32 PPlateFill => voidPalette ? VPlateFill : PlateFill;
        private Color32 PSelFill => voidPalette ? VSelFill : SelFill;
        private Color32 PSelBar => voidPalette ? VSelBar : SelBar;
        private Color32 PGoldDim => voidPalette ? VGoldDim : Game2DKit.K5bGoldDim;
        private Color32 PGoldMid => voidPalette ? VGoldMid : Game2DKit.K5bGoldMid;
        private Color32 PGoldHi => voidPalette ? VGoldHi : Game2DKit.K5bGoldHi;
        private Color32 PAmberHi => voidPalette ? VAmberHi : Game2DKit.K5bAmberHi;
        private Color32 PNoteTxt => voidPalette ? VNoteTxt : Warn;
        private Color32 PVignette => voidPalette ? VVignetteCol : VignetteCol;
        private Color32 PHairlineShadow => voidPalette ? VHairlineShadow : HairlineShadow;

        private static readonly RectInt ScrollRect = new RectInt(456, 200, 14, 60);
        private const int ScrollBarX = 462, ScrollBarY = 202, ScrollBarW = 4, ScrollBarH = 54;

        /// <summary>結果ログ 1 行の種別 (語順整理・色分け共通): 0=判定/分岐, 1=得 (緑), 2=失/危険 (赤), 3=コスト/時間 (黄), 4=中立/案内。</summary>
        public static int ClassifyResultLog(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return 4;
            string s = raw.StartsWith("・") ? raw.Substring(1) : raw;
            if (s.StartsWith("確率分岐") || s.Contains("を振った:")) return s.EndsWith("→ 成功") ? 1 : s.EndsWith("→ 失敗") ? 2 : 0;
            if (s.Contains("ターンを使う")) return 3;
            if (s.Contains("戦闘発生") || s.Contains("デバフ獲得") || s.Contains("廃棄:") || s.Contains("失った")
                || s.Contains("半分を支払った") || s.Contains("耐久値減少") || s.Contains("成り立たなかった")
                || s.Contains("鍛えられなかった") || s.Contains("見つからなかった")) return 2;
            if (s.StartsWith("HP-") || s.StartsWith("最大HP-") || s.StartsWith("ゴールド-") || s.StartsWith("物資-") || s.StartsWith("武器強化素材-")) return 2;
            if (s.StartsWith("HP+") || s.StartsWith("HP全回復") || s.StartsWith("最大HP+") || s.StartsWith("ゴールド+") || s.StartsWith("物資+")
                || s.StartsWith("武器強化素材+") || s.Contains("獲得:") || s.Contains("バフ獲得") || s.Contains("武器を 1 段鍛えた")
                || s.Contains("次の店の値段") || s.Contains("次の休憩の回復") || s.Contains("に変わった") || s.Contains("に替えた")
                || s.Contains("を受け取った") || s.Contains("獲得ボーナス") || s.Contains("持ち帰った") || s.Contains("確信が芽吹いた")) return 1;
            return 4;
        }

        /// <summary>結果ログ種別に対応する表示色。</summary>
        public static Color32 ResultColorForKind(int kind) => kind switch
        {
            1 => Gain,
            2 => Bad,
            3 => Warn,
            0 => ChipCol,
            _ => ChipCol,
        };

        /// <summary>通常の本文色 (フレーバー行)。</summary>
        public static Color32 NarrativeColor => Ink;

        /// <summary><b>板と箱の標準濃さ</b> (0〜255)。 確認中は <see cref="QaPlateAlpha"/> で上書きできる (エディタと開発ビルドだけ)。</summary>
        public const byte PlateAlpha = 178;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>[確認用] 0 以上なら板の濃さを上書きする (<c>UI.Game2D.Battle.QaBattle.EventPlateAlpha</c> が立てる)。</summary>
        public static int QaPlateAlpha = -1;
        private static int ResolveAlpha(int fallback) => QaPlateAlpha >= 0 ? Mathf.Clamp(QaPlateAlpha, 0, 255) : fallback;
#else
        private static int ResolveAlpha(int fallback) => fallback;
#endif

        /// <summary>ターンの札の砂時計 (7×7・'#' を札の色で打つ)。 <b>仮の絵</b> (見本 mock2.py の HOURGLASS)。 アイコンのファイルへ差し替える時は
        /// <see cref="DrawHourglass"/> の 1 か所を直す。</summary>
        private static readonly string[] Hourglass = { "#######", " ##### ", "  ###  ", "   #   ", "  # #  ", " # # # ", "#######" };

        /// <summary><b>イベントの背景の絵の名前</b> (Resources/Game2D/Backdrops の名前)。 決めるのはここ 1 か所。
        /// 2026-11-16〜 イベントごとの絵 (対応表 Resources/<see cref="EventBackdropTable.ResourcePath"/>.txt・22 枚の ev_*)。 表に無いイベント (と ev が null) は、
        /// 今いる層の戦闘の背景 (<see cref="BattleBackdrops.ForFloor"/>・見せる層の番号 <c>RunState.currentFloor</c>)。 確認中は <c>QaBackdrop</c> が先 (エディタと開発ビルドだけ)。</summary>
        public static string BackdropName(EventDefinition ev)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!string.IsNullOrEmpty(QaBackdrop)) return QaBackdrop;
#endif
            if (ev != null && !string.IsNullOrEmpty(ev.name) && Table().TryGetValue(ev.name, out var art)) return art;
            return BattleBackdrops.ForFloor(GameLoop.GameManager.Instance?.Run?.currentFloor ?? MapSystem.FreeMove.FloorPlan.FarmFloor);
        }

        // 対応表 (一度読んだら持っておく)
        private static Dictionary<string, string> _table;
        private static readonly Dictionary<string, KitSrc> _endingArtCache = new Dictionary<string, KitSrc>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _table = null;
            _endingArtCache.Clear();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            QaBackdrop = null; QaPlateAlpha = -1;
#endif
        }

        private static Dictionary<string, string> Table()
        {
            if (_table != null) return _table;
            var a = Resources.Load<TextAsset>(EventBackdropTable.ResourcePath);
            if (a == null) { Debug.LogWarning("[EventScreenView] Resources/" + EventBackdropTable.ResourcePath + ".txt が無い (イベントの背景は層の絵になる)"); return _table = new Dictionary<string, string>(); }
            var bad = new List<string>();
            _table = EventBackdropTable.Parse(a.text, bad);
            foreach (var l in bad) Debug.LogWarning("[EventScreenView] イベントの背景の対応表の読めない行: " + l);
            Resources.UnloadAsset(a);
            return _table;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>[確認用] 空でなければ、 どのイベントでもこの絵 (Game2D/Backdrops の名前) を出す (<c>UI.Game2D.Battle.QaBattle.EventBackdrop</c> が立てる・null で元へ)。</summary>
        public static string QaBackdrop;
#endif

        public sealed class Choice
        {
            public string name;
            public List<EventChoice.CostChip> chips;
            /// <summary>選べない (名前を暗く・札を赤く)。</summary>
            public bool disabled;
            /// <summary>ターンの札を警告の色に (捕捉されていて、 使うターンのうちに捕まる見込み・または嵐の中で待機ダメージを受ける)。</summary>
            public bool warnTurns;
            /// <summary>選んでいる時の説明を危険 (赤) で出す (嵐の待機ダメージで致死圏)。</summary>
            public bool dangerNote;
            /// <summary>選んでいる時に箱の下に出す説明 (改行で行を分ける・null = 板を出さない)。</summary>
            public string note;
            /// <summary>注釈行ごとの任意色 (null または範囲外は既定の注釈色・代償赤/加護緑の2色分離用)。</summary>
            public List<Color32> noteColors;
            /// <summary>2 個振りダイスチェック選択肢の仕様 (null = 通常選択肢)。</summary>
            public EventDieCheckSpec? dieCheck;
        }

        public struct BarPip { public string text; public Color32 color; }

        public sealed class Btn { public string label, action; public bool primary; }

        // ── 中身 (Game2DPhaseScreens が詰める) ──
        public string backdrop, title, pageMark, hint;
        /// <summary>true で黒銀（Null Point）パレットへ切替（裂け目の前 #66）。false は既定の真鍮 K5b。</summary>
        public bool voidPalette;
        /// <summary>背景絵の表示オフセット (dot)。星十字を左上の開放領域へ寄せる等の微調整に使う。</summary>
        public Vector2Int backdropOffset;
        /// <summary>選択肢列の幅上書き (dot・0 以下で既定 <see cref="EventLayout.ColW"/>)。短い選択肢の場面で背景を広く見せる用途 (#66)。</summary>
        public int choiceColWidth;

        private int ActiveColW => choiceColWidth > 0 ? Mathf.Clamp(choiceColWidth, 80, EventLayout.ColW) : EventLayout.ColW;
        private int ActiveColX => EventLayout.SafeR - ActiveColW;
        private int ActiveNoteW => ActiveColW - 4 - 2 * EventLayout.NotePadX;
        public List<string> lines = new List<string>();
        /// <summary>ダイスロール再生中に本文帯へ残す導入文 (着地フレームで自動的に lines へ切り替わる)。</summary>
        public List<string> rollingLines;
        /// <summary>ダイスロール再生中に上部バーへ残す事前スナップショット (HP・物資などの先バレ防止)。</summary>
        public List<EventLayout.BarItem> rollingBar;
        /// <summary>行ごとの色 (結果頁で得失を色分けする時に指定・null または範囲外は既定の本文色 Ink)。</summary>
        public List<Color32> lineColors;
        /// <summary>上の帯の値 (航行の数値・左から HP・物資・ゴールド・素材・ターン・捕捉中)。 null か空なら帯を出さない。</summary>
        public List<EventLayout.BarItem> bar;
        /// <summary>上の帯の右端に並べる進捗ランプ等 (〈門〉の ①血・②秘宝・③金貨 用・null または空なら出さない)。</summary>
        public List<BarPip> barRightPips;
        /// <summary>選択肢 (null か空 = 右の列を出さず背景を見せる)。</summary>
        public List<Choice> choices;
        public readonly List<Btn> buttons = new List<Btn>();
        /// <summary>2 個振りダイス演出オーバーレイ (v8b)。</summary>
        public readonly EventDieCheckOverlay dieOverlay = new EventDieCheckOverlay();
        /// <summary>選んでいる箱。 画面 (Game2DPhaseScreens) がイベントの替わり目で戻す。</summary>
        public int sel;
        /// <summary>本文縦スクロールの先頭行番号 (0 起点)。</summary>
        public int scrollLine;
        /// <summary>ボタンが押された (action, 選んでいる箱)。</summary>
        public System.Action<string, int> onAction;
        /// <summary>左上バッグアイコン押下時のコールバック (持ち物を閲覧専用で開く)。</summary>
        public System.Action onBag;
        /// <summary>左上ステータスアイコン押下時のコールバック (見開き本ステータスを開く)。</summary>
        public System.Action onStatus;

        private static readonly RectInt BagRect = new RectInt(16, 24, 22, 22);
        private static readonly RectInt StatusRect = new RectInt(16, 50, 22, 22);
        private readonly List<RectInt> _boxR = new List<RectInt>(), _btnR = new List<RectInt>();
        private RectInt _dieCardR, _dieHelpR;
        private int _hoverBox = -1, _hoverBtn = -1, _lastVisible = EventPaging.TextLines;
        private bool _hoverScroll, _dragScroll, _hoverBag, _hoverStatus, _hoverDieHelp;

        /// <summary>手引きスポットライト用: イベント 2D 賽ロール内訳カードの矩形。</summary>
        public RectInt? EventDiceFocusRect => !dieOverlay.IsActive && _dieCardR.width > 0 ? (RectInt?)_dieCardR : null;

        // ── 絵 ──

        /// <summary>480×270 をまるごと描く。 area・glintTick は使わない (呼び手の形に合わせた名残)。</summary>
        public bool Draw(KitPix p, RectInt area, int glintTick)
        {
            int LH = Game2DJpFont.LineH, cell = Game2DJpFont.Cell;
            Backdrop(p);
            BottomVignette(p);
            TopBar(p, cell);
            NarrativeBand(p, LH, cell);
            // 選択肢の列 (右上・本文帯より上・ダイス演出中は隠す)
            _boxR.Clear();
            _dieCardR = _dieHelpR = default;
            if (!dieOverlay.IsActive && onBag != null) Game2DNavExtras.DrawBagButton(p, BagRect.x, BagRect.y, _hoverBag);
            if (!dieOverlay.IsActive && onStatus != null) Game2DNavExtras.DrawStatusButton(p, StatusRect.x, StatusRect.y, _hoverStatus);
            if (!dieOverlay.IsActive && choices != null && choices.Count > 0)
            {
                Column(p, LH, cell);
                DrawHoverChoiceNote(p, LH);
            }
            if (dieOverlay.IsActive) dieOverlay.Draw(p);
            return false;
        }

        /// <summary>ダイス演出のフレーム更新。再描画が必要なら true。</summary>
        public bool TickOverlay(float dt) => dieOverlay.Tick(dt);

        /// <summary>下部シネマティックビネット (y 158〜270・全幅 480px・alpha 32→232 へ滑らか遷移)。</summary>
        private void BottomVignette(KitPix p)
        {
            const int yStart = 158;
            int yBand = EventLayout.PlateY;
            int yEnd = p.h - 1;
            int bandTopA = ResolveAlpha(184);
            int bandBotA = ResolveAlpha(232);
            var vig = PVignette;
            for (int y = yStart; y < p.h; y++)
            {
                int a;
                if (y < yBand)
                {
                    float t = (y - yStart) / (float)Mathf.Max(1, yBand - yStart);
                    a = 32 + Mathf.RoundToInt(t * (bandTopA - 32));
                }
                else
                {
                    float t = (y - yBand) / (float)Mathf.Max(1, yEnd - yBand);
                    a = bandTopA + Mathf.RoundToInt(t * (bandBotA - bandTopA));
                }
                int b = 255 - a;
                int row = (p.h - 1 - y) * p.w;
                for (int x = 0; x < p.w; x++)
                {
                    var c = p.px[row + x];
                    p.px[row + x] = new Color32(
                        (byte)((c.r * b + vig.r * a) / 255),
                        (byte)((c.g * b + vig.g * a) / 255),
                        (byte)((c.b * b + vig.b * a) / 255), 255);
                }
            }
        }

        /// <summary>下部 30% 全幅ナラティブ帯 (y 177〜262): ヘアライン + コンパス星 + 見出し・右寄せボタン + 縦スクロール本文ビューポート。</summary>
        private void NarrativeBand(KitPix p, int LH, int cell)
        {
            int py = EventLayout.PlateY;
            // 上端ヘアライン + 下影ヘアライン
            p.Rect(EventLayout.PlateX, py, 4, 1, PGoldDim);
            p.Rect(12, py, 456, 1, PGoldMid);
            p.Rect(468, py, 4, 1, PGoldDim);
            p.Rect(12, py + 1, 456, 1, PHairlineShadow);
            // 9×9 コンパス星 (中心 18, 189)
            DrawCompassStar(p, 18, 189);
            // 見出し行右寄せアクションボタン (選択肢列の真下・y 180)
            bool rolling = dieOverlay.IsRolling;
            int oy = EventLayout.OpY, ty = oy + EventLayout.TextDy(EventLayout.OpH, cell);
            _btnR.Clear();
            int bx = EventLayout.SafeR - 4;
            if (!rolling)
            {
                for (int i = buttons.Count - 1; i >= 0; i--)
                {
                    int bw = Mathf.Max(28, Game2DJpFont.Width(buttons[i].label) + 2 * EventLayout.BtnPad);
                    bx -= bw;
                    _btnR.Insert(0, new RectInt(bx, oy, bw, EventLayout.OpH));
                    bx -= EventLayout.BtnGap;
                }
            }
            int btnLeft = _btnR.Count > 0 ? _btnR[0].x : EventLayout.SafeR - 4;
            if (choices != null && choices.Count > 0) sel = Mathf.Clamp(sel, 0, choices.Count - 1);
            if (!rolling)
            {
                for (int i = 0; i < buttons.Count; i++)
                {
                    var b = buttons[i]; var r = _btnR[i]; bool off = IsOff(b), hv = i == _hoverBtn && !off;
                    var bTint = off ? PGoldDim : hv ? PAmberHi : b.primary ? PGoldHi : PGoldMid;
                    int ba = b.primary && !off ? 218 : off ? 160 : 178;
                    Shade(p, r.x, r.y, r.width, r.height, b.primary && !off ? PSelFill : PPlateFill, bTint, ba, shadow: true);
                    int labelX = r.x + (r.width - Game2DJpFont.Width(b.label)) / 2;
                    Text(p, b.label, labelX, ty, off ? Off : b.primary ? PSelBar : PDim);
                }
            }
            // 見出し題 (x 28, y 183) + 控えめな操作案内 (ボタン左へ綺麗に収める)
            int titleX = 28, titleY = py + EventLayout.TitleDy;
            int titleMaxW = Mathf.Max(60, btnLeft - titleX - 8);
            int titleEnd = titleX + Text(p, Game2DJpFont.Clip(title ?? "", titleMaxW), titleX, titleY, PAmberHi);
            string showHint = rolling ? "クリック / Enter スキップ" : hint;
            if (!string.IsNullOrEmpty(showHint))
            {
                int hintLeft = titleEnd + 12, hintRight = btnLeft - 10, avail = hintRight - hintLeft;
                if (avail >= 28)
                {
                    string h = Game2DJpFont.Clip(showHint, avail);
                    int hw = Game2DJpFont.Width(h);
                    Text(p, h, hintRight - hw, titleY, PDim);
                }
            }
            // 本文縦スクロールビューポート (x 20, y 202..258)
            var activeLines = rolling && rollingLines != null && rollingLines.Count > 0 ? rollingLines : lines;
            var activeCols = rolling ? null : lineColors;
            int visible = EventPaging.LinesPerPage(LH);
            _lastVisible = visible;
            int total = activeLines != null ? activeLines.Count : 0;
            int maxScroll = Mathf.Max(0, total - visible);
            scrollLine = Mathf.Clamp(scrollLine, 0, maxScroll);
            int bodyX = EventLayout.PlateX + EventLayout.Pad, bodyY = py + EventLayout.BodyDy;
            for (int k = 0; k < visible && scrollLine + k < total; k++)
            {
                int idx = scrollLine + k;
                string ln = activeLines[idx];
                if (string.IsNullOrEmpty(ln)) continue;
                var col = activeCols != null && idx < activeCols.Count ? activeCols[idx] : PInk;
                Text(p, ln, bodyX, bodyY + k * LH, col);
            }
            if (total > visible)
            {
                p.ScrollBar(ScrollBarX, ScrollBarY, ScrollBarW, ScrollBarH, scrollLine, visible, total, _hoverScroll || _dragScroll);
                if (scrollLine < maxScroll) DrawDownChevron(p, 464, 259);
            }
        }

        /// <summary>9×9 コンパス星 (中心 cx, cy)。</summary>
        private void DrawCompassStar(KitPix p, int cx, int cy)
        {
            p.Set(cx, cy - 4, PGoldDim); p.Set(cx, cy + 4, PGoldDim);
            p.Set(cx - 4, cy, PGoldDim); p.Set(cx + 4, cy, PGoldDim);
            p.Set(cx, cy - 3, PGoldMid); p.Set(cx, cy + 3, PGoldMid);
            p.Set(cx - 3, cy, PGoldMid); p.Set(cx + 3, cy, PGoldMid);
            p.Set(cx, cy - 2, PGoldHi); p.Set(cx, cy + 2, PGoldHi);
            p.Set(cx - 2, cy, PGoldHi); p.Set(cx + 2, cy, PGoldHi);
            p.Set(cx - 2, cy - 2, PGoldDim); p.Set(cx + 2, cy - 2, PGoldDim);
            p.Set(cx - 2, cy + 2, PGoldDim); p.Set(cx + 2, cy + 2, PGoldDim);
            p.Set(cx - 1, cy - 1, PGoldMid); p.Set(cx + 1, cy - 1, PGoldMid);
            p.Set(cx - 1, cy + 1, PGoldMid); p.Set(cx + 1, cy + 1, PGoldMid);
            p.Set(cx, cy - 1, PAmberHi); p.Set(cx, cy + 1, PAmberHi);
            p.Set(cx - 1, cy, PAmberHi); p.Set(cx + 1, cy, PAmberHi);
            p.Set(cx, cy, PSelBar);
        }

        /// <summary>スクロール下端の小さな下向き v シェブロン (中心 cx, cy)。</summary>
        private void DrawDownChevron(KitPix p, int cx, int cy)
        {
            var col = PAmberHi;
            p.Set(cx - 2, cy - 1, col); p.Set(cx + 2, cy - 1, col);
            p.Set(cx - 1, cy, col); p.Set(cx + 1, cy, col);
            p.Set(cx, cy + 1, col);
        }

        /// <summary>上の帯: 半透明板にアイコン付き航行値を並べる。</summary>
        private void TopBar(KitPix p, int cell)
        {
            var activeBar = dieOverlay.IsRolling && rollingBar != null && rollingBar.Count > 0 ? rollingBar : bar;
            bool hasLeft = activeBar != null && activeBar.Count > 0;
            bool hasRight = !dieOverlay.IsRolling && barRightPips != null && barRightPips.Count > 0;
            if (!hasLeft && !hasRight) return;
            Shade(p, EventLayout.BarX, EventLayout.BarY, EventLayout.BarW, EventLayout.BarH, PPlateFill, PGoldDim, alpha: 175, shadow: false);
            int ty = EventLayout.BarY + EventLayout.TextDy(EventLayout.BarH, cell);
            int right = EventLayout.BarX + EventLayout.BarW - EventLayout.BarPadX;
            if (hasRight)
            {
                int rx = right;
                for (int i = barRightPips.Count - 1; i >= 0; i--)
                {
                    var pip = barRightPips[i];
                    if (string.IsNullOrEmpty(pip.text)) continue;
                    int pw = Game2DJpFont.Width(pip.text);
                    rx -= pw;
                    Text(p, pip.text, rx, ty, pip.color);
                    rx -= 8;
                }
                right = Mathf.Max(EventLayout.BarX + EventLayout.BarPadX, rx);
            }
            if (!hasLeft) return;
            int x = EventLayout.BarX + EventLayout.BarPadX;
            foreach (var it in activeBar)
            {
                int w = EventLayout.BarItemW(it, Game2DJpFont.Advance);
                if (x + w > right) break;
                int tx = x;
                if (!string.IsNullOrEmpty(it.icon))
                {
                    DrawBarIcon(p, it.icon, tx, EventLayout.BarY, EventLayout.BarH);
                    tx += EventLayout.BarIconW(it.icon) + EventLayout.BarIconGap;
                }
                if (!string.IsNullOrEmpty(it.label)) { Text(p, it.label, tx, ty, it.warn ? Warn : PDim); tx += Game2DJpFont.Width(it.label) + EventLayout.BarLabelGap; }
                Text(p, it.value, tx, ty, it.warn ? Warn : PInk);
                x += w + EventLayout.BarItemGap;
            }
        }

        private static void DrawBarIcon(KitPix p, string icon, int x, int barY, int barH)
        {
            if (icon == "heart")
            {
                var ic = Game2DKit.HeartIcon(false);
                if (ic != null) { p.Sprite(ic, x, barY + (barH - ic.h) / 2, ic.w, ic.h); return; }
                p.Rect(x + 2, barY + (barH - 6) / 2, 8, 6, Bad);
                return;
            }
            if (icon == "coin")
            {
                var ic = Game2DKit.UiIcon("coin");
                if (ic != null) { p.Sprite(ic, x, barY + (barH - ic.h) / 2, ic.w, ic.h); return; }
                p.Rect(x + 1, barY + (barH - 7) / 2, 7, 7, ChipCol);
                return;
            }
            if (icon == "hourglass")
            {
                var ic = Game2DKit.UiIcon("hourglass");
                if (ic != null) { p.Sprite(ic, x, barY + (barH - ic.h) / 2, ic.w, ic.h); return; }
                DrawHourglass(p, x + 1, barY + (barH - 7) / 2, ChipCol);
            }
        }

        private void Column(KitPix p, int LH, int cell)
        {
            int n = choices.Count, maxNoteH = 0;
            foreach (var c in choices)
                maxNoteH = Mathf.Max(maxNoteH, c.dieCheck.HasValue ? EventDieCheckOverlay.BreakdownCardH : EventLayout.NoteH(NoteLinesOf(c).Count, LH));
            int y = EventLayout.ColumnTop(n, maxNoteH), x = ActiveColX, w = ActiveColW;
            sel = Mathf.Clamp(sel, 0, n - 1);
            for (int i = 0; i < n; i++)
            {
                var c = choices[i]; bool on = i == sel, hv = i == _hoverBox, isDie = c.dieCheck.HasValue;
                var r = new RectInt(x, y, w, EventLayout.BoxH); _boxR.Add(r);
                Color32 boxFill = isDie ? (on ? EventDieCheckOverlay.ChkSelFill : EventDieCheckOverlay.ChkFill) : (on ? PSelFill : PPlateFill);
                Color32 boxEdge = isDie
                    ? (on ? EventDieCheckOverlay.ChkBorderSel : hv ? PAmberHi : EventDieCheckOverlay.ChkBorder)
                    : (c.disabled ? (on ? Bad : PGoldDim) : (on ? PAmberHi : hv ? PGoldHi : PGoldMid));
                Shade(p, r.x, r.y, r.width, r.height, boxFill, boxEdge, alpha: on ? (isDie ? 224 : 218) : (c.disabled ? 196 : isDie ? 196 : 178), shadow: true);
                if (on) p.Rect(r.x + 2, r.y + (isDie ? 3 : 4), EventLayout.SelBarW, Mathf.Max(2, r.height - (isDie ? 6 : 8)), isDie ? EventDieCheckOverlay.ChkBar : PSelBar);
                int ty = y + EventLayout.TextDy(EventLayout.BoxH, cell);
                Text(p, (i + 1).ToString(), x + EventLayout.NumDx, ty, c.disabled ? Off : on ? (isDie ? EventDieCheckOverlay.ChkBar : PSelBar) : PDim);
                // 札 (右寄せ: ダイスチェック時は右端に成功率%、その左に既存コスト札)
                int cx = x + w - EventLayout.ChipR;
                int rightUsed = 0;
                if (isDie)
                {
                    var dc = c.dieCheck.Value;
                    string pctTxt = "賽判定: " + Mathf.RoundToInt(Mathf.Clamp01(dc.chance) * 100f) + "%";
                    int pw = Game2DJpFont.Width(pctTxt);
                    cx -= pw;
                    Text(p, pctTxt, cx, ty, c.disabled ? Bad : EventDieCheckOverlay.ChanceChipColor(dc.chance));
                    cx -= EventLayout.ChipGap;
                    rightUsed += pw;
                }
                if (c.chips != null && c.chips.Count > 0)
                {
                    if (rightUsed > 0) rightUsed += EventLayout.ChipGap;
                    rightUsed += EventLayout.ChipsW(c.chips, Game2DJpFont.Advance);
                    for (int k = c.chips.Count - 1; k >= 0; k--)
                    {
                        var ch = c.chips[k];
                        cx -= EventLayout.ChipW(ch, Game2DJpFont.Advance);
                        var col = c.disabled ? Bad : (ch.storm ? (ch.lethal ? Bad : Warn) : (ch.turns && c.warnTurns ? Warn : ChipCol));
                        int tx = cx;
                        if (ch.turns) { DrawHourglass(p, tx, ty + 2, col); tx += EventLayout.HourglassW + EventLayout.HourglassGap; }
                        Text(p, ch.text, tx, ty, col);
                        cx -= EventLayout.ChipGap;
                    }
                }
                int room = Mathf.Max(24, w - EventLayout.NameDx - EventLayout.ChipR - (rightUsed > 0 ? rightUsed + EventLayout.NameChipGap : 0));
                Text(p, Game2DJpFont.Clip(c.name ?? "", room), x + EventLayout.NameDx, ty, c.disabled ? (on ? PDim : Off) : on ? PSelBar : PInk);
                // 選んでいる箱の直下の説明 (ダイスチェック時は 62px 内訳カード、通常は半透明凹み SubPane)
                if (on)
                {
                    if (isDie)
                    {
                        y += EventLayout.BoxH + EventLayout.NoteGap;
                        _dieCardR = new RectInt(x + 2, y, w - 4, EventDieCheckOverlay.BreakdownCardH);
                        EventDieCheckOverlay.DrawBreakdownCard(p, _dieCardR.x, _dieCardR.y, _dieCardR.width, c.dieCheck.Value, c.note);
                        _dieHelpR = new RectInt(_dieCardR.xMax - 15, _dieCardR.y + 40, 11, 12);
                        p.HelpChip(_dieHelpR, _hoverDieHelp);
                        y += EventDieCheckOverlay.BreakdownCardH + EventLayout.BoxGap;
                        continue;
                    }
                    var nl = NoteLinesOf(c);
                    if (nl.Count > 0)
                    {
                        y += EventLayout.BoxH + EventLayout.NoteGap;
                        int nh = EventLayout.NoteH(nl.Count, LH);
                        bool badNote = c.disabled || c.dangerNote;
                        ShadeSubPane(p, x + 2, y, w - 4, nh, PPlateFill, 214, badNote ? Bad : PGoldDim);
                        for (int k = 0; k < nl.Count; k++)
                        {
                            var nc = (!badNote && c.noteColors != null && k < c.noteColors.Count) ? c.noteColors[k] : (badNote ? Bad : PNoteTxt);
                            Text(p, nl[k], x + 2 + EventLayout.NotePadX, y + EventLayout.NotePadY + k * LH, nc);
                        }
                        y += nh + EventLayout.BoxGap;
                        continue;
                    }
                }
                y += EventLayout.BoxH + EventLayout.BoxGap;
            }
        }

        /// <summary>非選択の選択肢へマウスを乗せた時、左余白に注釈（不可理由・代償詳細・賽判定条件）を浮かべて即座に確認できるようにする。</summary>
        private void DrawHoverChoiceNote(KitPix p, int LH)
        {
            if (_hoverBox < 0 || _hoverBox == sel || choices == null || _hoverBox >= choices.Count || _hoverBox >= _boxR.Count) return;
            var c = choices[_hoverBox];
            var nl = NoteLinesOf(c);
            if (nl.Count == 0 && c.dieCheck.HasValue)
            {
                var dc = c.dieCheck.Value;
                nl.Add("賽判定: " + EventDieCheckMath.ConditionTag(dc.kind, dc.target) + " (選択で詳細)");
            }
            if (nl.Count == 0) return;
            int maxLineW = 0;
            for (int i = 0; i < nl.Count; i++) maxLineW = Mathf.Max(maxLineW, Game2DJpFont.Width(nl[i]));
            int colX = ActiveColX;
            int nw = Mathf.Min(colX - 18, maxLineW + EventLayout.NotePadX * 2 + 4);
            int nh = EventLayout.NoteH(nl.Count, LH);
            int nx = Mathf.Max(8, colX - nw - 6);
            int ny = Mathf.Clamp(_boxR[_hoverBox].y, 24, Mathf.Max(24, EventLayout.PlateY - nh - 4));
            bool badNote = c.disabled || c.dangerNote;
            var edgeCol = badNote ? Bad : c.dieCheck.HasValue ? EventDieCheckOverlay.ChkBorderSel : PGoldHi;
            var txtCol = badNote ? Bad : c.dieCheck.HasValue ? EventDieCheckOverlay.ChkBar : PNoteTxt;
            ShadeSubPane(p, nx, ny, nw, nh, PPlateFill, 226, edgeCol);
            for (int k = 0; k < nl.Count; k++)
            {
                var nc = (!badNote && !c.dieCheck.HasValue && c.noteColors != null && k < c.noteColors.Count) ? c.noteColors[k] : txtCol;
                Text(p, Game2DJpFont.Clip(nl[k], nw - EventLayout.NotePadX * 2), nx + EventLayout.NotePadX, ny + EventLayout.NotePadY + k * LH, nc);
            }
        }

        /// <summary>字を打つ: 先に周り 1 dot (8 方向) を暗い縁取り (<see cref="Rim"/>)、 その上に字 (結末の画面の本文と同じ対処)。 戻り値 = 幅。</summary>
        private static int Text(KitPix p, string s, int x, int y, Color32 c)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            Game2DJpFont.Draw((px, py) => p.Rect(px - 1, py - 1, 3, 3, Rim), s, x, y);
            return Game2DJpFont.Draw(p, s, x, y, c);
        }

        private List<string> NoteLinesOf(Choice c)
        {
            var l = string.IsNullOrEmpty(c.note) ? new List<string>() : Game2DJpFont.Lines(c.note, ActiveNoteW);
            if (l.Count > EventLayout.NoteLines) l.RemoveRange(EventLayout.NoteLines, l.Count - EventLayout.NoteLines);
            return l;
        }

        /// <summary>砂時計の絵を打つ (左上 x, y 相当・案4 カラー ui_hourglass 9×10 優先、未配置時のみ 7×7 フォールバック)。</summary>
        private static void DrawHourglass(KitPix p, int x, int y, Color32 c)
        {
            var ic = Game2DKit.UiIcon("hourglass");
            if (ic != null) { p.Sprite(ic, x - 1, y - 1, ic.w, ic.h); return; }
            for (int j = 0; j < Hourglass.Length; j++)
                for (int i = 0; i < Hourglass[j].Length; i++)
                    if (Hourglass[j][i] == '#') p.Set(x + i, y + j, c);
        }

        private static KitSrc LoadEndingArt(string relName)
        {
            if (string.IsNullOrEmpty(relName)) return null;
            if (_endingArtCache.TryGetValue(relName, out var cached)) return cached;
            KitSrc s = null;
            var ta = Resources.Load<TextAsset>("Game2D/" + relName + ".png");
            if (ta != null)
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
                if (tex.LoadImage(ta.bytes) && tex.width > 0 && tex.height > 0) s = KitSrc.From(tex);
                UnityEngine.Object.DestroyImmediate(tex);
                Resources.UnloadAsset(ta);
            }
            _endingArtCache[relName] = s;
            return s;
        }

        /// <summary>背景の絵を 1 画素ずつそのまま写す (<see cref="BattleBackdrops.Load"/> または <c>EndingArt/*</c>)。 読めなければ暗い地。</summary>
        private void Backdrop(KitPix p)
        {
            var fallbackBg = voidPalette ? VNoBackdrop : NoBackdrop;
            if (!string.IsNullOrEmpty(backdrop) && backdrop.StartsWith("EndingArt/", System.StringComparison.Ordinal))
            {
                var art = LoadEndingArt(backdrop);
                p.Rect(0, 0, p.w, p.h, fallbackBg);
                if (art == null || art.px == null) return;
                bool exactFull = art.w == p.w && art.h == p.h && backdropOffset.x == 0 && backdropOffset.y == 0;
                if (exactFull)
                {
                    for (int y = 0; y < p.h; y++)
                    {
                        int dstRow = (p.h - 1 - y) * p.w;
                        int srcRow = y * art.w;
                        for (int x = 0; x < p.w; x++)
                        {
                            var sc = art.px[srcRow + x];
                            p.px[dstRow + x] = new Color32(sc.r, sc.g, sc.b, 255);
                        }
                    }
                    return;
                }
                int ox = (p.w - art.w) / 2 + backdropOffset.x;
                int oy = (p.h - art.h) / 2 + backdropOffset.y;
                for (int y = 0; y < p.h; y++)
                {
                    int sy = y - oy;
                    if (sy < 0 || sy >= art.h) continue;
                    int dstRow = (p.h - 1 - y) * p.w;
                    int srcRow = sy * art.w;
                    for (int x = 0; x < p.w; x++)
                    {
                        int sx = x - ox;
                        if (sx < 0 || sx >= art.w) continue;
                        var sc = art.px[srcRow + sx];
                        if (sc.r > fallbackBg.r || sc.g > fallbackBg.g || sc.b > fallbackBg.b)
                            p.px[dstRow + x] = new Color32(
                                (byte)Mathf.Max(fallbackBg.r, sc.r),
                                (byte)Mathf.Max(fallbackBg.g, sc.g),
                                (byte)Mathf.Max(fallbackBg.b, sc.b), 255);
                    }
                }
                return;
            }
            var src = BattleBackdrops.Load(backdrop);
            if (src == null || p.w != BattleBackdrops.W || p.h != BattleBackdrops.H) { p.Rect(0, 0, p.w, p.h, fallbackBg); return; }
            for (int y = 0; y < p.h; y++)
                for (int x = 0; x < p.w; x++)
                {
                    uint v = src[y * p.w + x];      // BattleCanvas.Pack: r | g << 8 | b << 16 (上の行から)
                    p.px[(p.h - 1 - y) * p.w + x] = new Color32((byte)v, (byte)(v >> 8), (byte)(v >> 16), 255);
                }
        }

        /// <summary>板・箱: 地の色を alpha の濃さで重ね、 K5b 1×1 dot 枠を描く。</summary>
        private static void Shade(KitPix p, int x, int y, int w, int h, Color32 fill, Color32 edge, int alpha = PlateAlpha, bool shadow = true)
        {
            int a = ResolveAlpha(alpha), b = 255 - a;
            for (int j = 1; j < h - 1; j++)
                for (int i = 1; i < w - 1; i++)
                {
                    int X = x + i, Y = y + j; if (X < 0 || Y < 0 || X >= p.w || Y >= p.h) continue;
                    int k = (p.h - 1 - Y) * p.w + X; var c = p.px[k];
                    p.px[k] = new Color32((byte)((c.r * b + fill.r * a) / 255), (byte)((c.g * b + fill.g * a) / 255), (byte)((c.b * b + fill.b * a) / 255), 255);
                }
            p.DrawK5bFrame(x, y, w, h, null, edge, shadow);
        }

        /// <summary>半透明凹みサブペイン (注釈カード用・KitPix.SubPane 準拠の真鍮ベベル + 4 隅 2×2 角飾り)。</summary>
        private static void ShadeSubPane(KitPix p, int x, int y, int w, int h, Color32 fill, int alpha, Color32 rim)
        {
            if (w <= 2 || h <= 2) return;
            int a = ResolveAlpha(alpha), b = 255 - a;
            for (int j = 1; j < h - 1; j++)
                for (int i = 1; i < w - 1; i++)
                {
                    int X = x + i, Y = y + j; if (X < 0 || Y < 0 || X >= p.w || Y >= p.h) continue;
                    int k = (p.h - 1 - Y) * p.w + X; var c = p.px[k];
                    p.px[k] = new Color32((byte)((c.r * b + fill.r * a) / 255), (byte)((c.g * b + fill.g * a) / 255), (byte)((c.b * b + fill.b * a) / 255), 255);
                }
            var rimDark = new Color32((byte)(rim.r * 62 / 100), (byte)(rim.g * 62 / 100), (byte)(rim.b * 62 / 100), 255);
            var corner = new Color32((byte)Mathf.Min(255, rim.r * 130 / 100), (byte)Mathf.Min(255, rim.g * 126 / 100), (byte)Mathf.Min(255, rim.b * 116 / 100), 255);
            p.Rect(x, y, w, 1, Game2DKit.PlateEdge); p.Rect(x, y + h - 1, w, 1, Game2DKit.PlateEdge);
            p.Rect(x, y, 1, h, Game2DKit.PlateEdge); p.Rect(x + w - 1, y, 1, h, Game2DKit.PlateEdge);
            if (w < 6 || h < 6) return;
            p.Rect(x + 1, y + 1, w - 2, 1, rim); p.Rect(x + 1, y + 1, 1, h - 2, rim);
            p.Rect(x + 1, y + h - 2, w - 2, 1, rimDark); p.Rect(x + w - 2, y + 1, 1, h - 2, rimDark);
            p.Set(x + 1, y + 1, corner); p.Set(x + 2, y + 1, corner); p.Set(x + 1, y + 2, corner);
            p.Set(x + w - 2, y + 1, corner); p.Set(x + w - 3, y + 1, corner); p.Set(x + w - 2, y + 2, corner);
            p.Set(x + 1, y + h - 2, corner); p.Set(x + 2, y + h - 2, corner); p.Set(x + 1, y + h - 3, corner);
            p.Set(x + w - 2, y + h - 2, corner); p.Set(x + w - 3, y + h - 2, corner); p.Set(x + w - 2, y + h - 3, corner);
        }

        // ── 操作 ──

        /// <summary>本文を delta 行分スクロールする。 位置が変わった時だけ true。</summary>
        public bool ScrollBy(int delta)
        {
            if (lines == null || delta == 0) return false;
            int vis = Mathf.Max(1, _lastVisible > 0 ? _lastVisible : EventPaging.LinesPerPage(Game2DJpFont.LineH));
            int maxScroll = Mathf.Max(0, lines.Count - vis);
            int next = Mathf.Clamp(scrollLine + delta, 0, maxScroll);
            if (next == scrollLine) return false;
            scrollLine = next;
            return true;
        }

        public bool Pointer(Vector2 local, bool inside, bool click, float wheel = 0f, bool held = false)
        {
            if (dieOverlay.IsRolling)
            {
                if (click) return dieOverlay.SkipToVerdict();
                return false;
            }
            bool redraw = false;
            int vis = Mathf.Max(1, _lastVisible > 0 ? _lastVisible : EventPaging.LinesPerPage(Game2DJpFont.LineH));
            int maxScroll = lines != null ? Mathf.Max(0, lines.Count - vis) : 0;
            bool canScroll = maxScroll > 0;
            if (inside && canScroll && Mathf.Abs(wheel) > 0.01f)
                redraw |= ScrollBy(wheel > 0f ? -1 : 1);

            bool hs = inside && canScroll && Hit(local, ScrollRect);
            if (hs != _hoverScroll) { _hoverScroll = hs; redraw = true; }
            if (!held) _dragScroll = false;
            if (click && hs) _dragScroll = true;
            if (_dragScroll && canScroll)
            {
                float frac = Mathf.Clamp01((local.y - ScrollBarY) / (float)ScrollBarH);
                int next = Mathf.Clamp(Mathf.RoundToInt(frac * maxScroll), 0, maxScroll);
                if (next != scrollLine) { scrollLine = next; redraw = true; }
                if (click) return true;
            }

            int hb = -1, hk = -1;
            bool hBag = false, hSt = false, hDieHelp = false;
            if (inside && !_dragScroll)
            {
                hBag = onBag != null && Hit(local, BagRect);
                hSt = onStatus != null && Hit(local, StatusRect);
                hDieHelp = !dieOverlay.IsActive && _dieHelpR.width > 0 && Hit(local, _dieHelpR);
                for (int i = 0; i < _boxR.Count; i++) if (Hit(local, _boxR[i])) { hb = i; break; }
                for (int i = 0; i < _btnR.Count && i < buttons.Count; i++) if (Hit(local, _btnR[i])) { hk = i; break; }
            }
            if (hb != _hoverBox || hk != _hoverBtn || hBag != _hoverBag || hSt != _hoverStatus || hDieHelp != _hoverDieHelp)
            {
                if ((hb >= 0 && hb != _hoverBox) || (hk >= 0 && hk != _hoverBtn) || (hBag && !_hoverBag) || (hSt && !_hoverStatus) || (hDieHelp && !_hoverDieHelp)) Game2DSfx.Play("ui_hover", 0.7f);
                _hoverBox = hb; _hoverBtn = hk; _hoverBag = hBag; _hoverStatus = hSt; _hoverDieHelp = hDieHelp; redraw = true;
            }
            if (!click || _dragScroll) return redraw;
            if (hDieHelp)
            {
                Game2DTutorial.OpenTopic(TutorialTopics.EventDice, withFocus: true);
                return true;
            }
            if (hBag && onBag != null)
            {
                Game2DSfx.Play("ui_click");
                onBag();
                return true;
            }
            if (hSt && onStatus != null)
            {
                Game2DSfx.Play("ui_click");
                onStatus();
                return true;
            }
            if (hb >= 0)
            {
                // 箱を押すと選ぶだけ (確定は [選ぶ])
                if (hb != sel) { sel = hb; Game2DSfx.Play("ui_click"); }
                return true;
            }
            if (hk >= 0)
            {
                var b = buttons[hk];
                if (IsOff(b)) { Game2DSfx.Error(); return redraw; }
                Game2DSfx.Play(b.primary ? "ui_confirm" : "ui_click");
                onAction?.Invoke(b.action, sel);
                return true;
            }
            return redraw;
        }

        /// <summary>[選ぶ] は、 選んでいる箱が選べない時は暗く出して押しても何もしない (失敗の音)。</summary>
        private bool IsOff(Btn b) => b.action == "pick" && choices != null && sel >= 0 && sel < choices.Count && choices[sel].disabled;

        private static bool Hit(Vector2 d, RectInt r) => d.x >= r.x && d.x < r.x + r.width && d.y >= r.y && d.y < r.y + r.height;

        /// <summary>替わり目 (別のイベント・導入 → 結果) で、 ホバーと選んでいる箱を戻す。 first = 最初に選んでおく箱。</summary>
        public void ResetSelection(int first) { sel = first; _hoverBox = _hoverBtn = -1; _hoverScroll = _dragScroll = _hoverDieHelp = false; }
    }
}
