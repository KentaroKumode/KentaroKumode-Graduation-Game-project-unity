using System;
using System.Collections.Generic;
using CombatSystem;
using GameLoop;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 山札一覧・除去・強化ビュー（<c>480×270</c>・<see cref="ScreenDef.bare"/> の <see cref="IModalCanvas"/>）。
    /// <list type="bullet">
    /// <item>グリッド画面: 実 <c>72×68</c> 戦闘手札（<see cref="BattleCardVisual"/> 共有描画）を 5 列 × 2 段 = 10 種同時表示・種別タブ（全部/攻撃/防御/補助）・重複 <c>×N</c> 真鍮バッジ・縦スクロールバー・下部常設詳細（<see cref="TermText"/> 用語下線＆吹き出し）。</item>
    /// <item>強化プレビュー画面（<see cref="Mode.RestUpgrade"/> 2 段階目）: 強化前・強化後の実 <c>72×68</c> 戦闘手札を厳密整数 2 倍（<c>144×136</c>）で横並び比較。ソケット枠・爪は通常金属のまま保ち、名前・変化した条件/充電数値・外周アウトライン・変化した効果数値トークンのみ翡翠緑で強調する。</item>
    /// </list>
    /// </summary>
    public sealed class TerminalDeckView : IModalCanvas
    {
        public const int W = Game2DLayout.Width, H = Game2DLayout.Height;
        public const int Cols = 5, VisibleRows = 2, PageSize = Cols * VisibleRows;

        public enum Mode
        {
            View,
            ShopRemove,
            RestRemove,
            EventRemove,
            RestUpgrade,
        }

        public sealed class CardGroup
        {
            public string id;
            public string displayName;
            public int count;
            public int firstDeckIndex;
            public TerminalDef def;
            public TerminalDef upgradedDef;
            public TerminalKind kind;
            public bool canRemove;
        }

        // ── レイアウト定数 (480×270 整数設計・モック 03 / 04 準拠) ──
        private const int TopBarH = 29;
        private const int GridX0 = 20, GridY0 = 41, GapX = 14, GapY = 12;
        private const int SbX = 458, SbY = 41, SbW = 6, SbH = 148;
        private const int BotX = 12, BotY = 198, BotW = 456, BotH = 66, BotDivX = 340;
        private const int OffPad = 5;
        private const float DoubleClickSec = 0.35f;

        private static readonly RectInt UpArrowHitR = new RectInt(SbX - 3, SbY - 9, SbW + 6, 9);
        private static readonly RectInt DnArrowHitR = new RectInt(SbX - 3, SbY + SbH, SbW + 6, 9);
        private static readonly RectInt ScrollTrackHitR = new RectInt(SbX - 3, SbY, SbW + 6, SbH);
        private static readonly RectInt PreviewBackBtnR = new RectInt(114, 240, 108, 21);
        private static readonly RectInt PreviewConfirmBtnR = new RectInt(238, 238, 128, 25);

        // ── パレット ──
        private static readonly Color32
            TopBarBg     = new Color32(10, 9, 13, 255),
            ShadowCol    = new Color32(4, 3, 6, 255),
            BotBg        = new Color32(17, 15, 16, 255),
            BotSep       = new Color32(54, 46, 38, 255),
            WarnOrange   = new Color32(194, 134, 98, 255),
            TabActBg     = new Color32(46, 36, 20, 255),
            TabIdleBase  = new Color32(18, 17, 22, 255),
            TabIdleRim   = new Color32(58, 54, 52, 255),
            EscBg        = new Color32(26, 22, 20, 255),
            EscBgHot     = new Color32(42, 34, 24, 255),
            QtyFill      = new Color32(56, 40, 18, 255),
            CrimsonBody  = new Color32(72, 28, 24, 255),
            CrimsonRim   = new Color32(242, 162, 110, 255),
            CrimsonHi    = new Color32(252, 198, 146, 255),
            EmeraldBody  = new Color32(28, 56, 36, 255),
            EmeraldRim   = new Color32(138, 224, 150, 255),
            EmeraldInk   = new Color32(242, 252, 240, 255),
            BeforeHdrCol = new Color32(176, 168, 152, 255),
            BeforeHdrLn  = new Color32(82, 74, 62, 255),
            AfterHdrLn   = new Color32(62, 136, 78, 255),
            EffBeforeBg  = new Color32(16, 14, 16, 255),
            EffBeforeRim = new Color32(62, 54, 48, 255),
            EffBeforeTop = new Color32(104, 88, 74, 255),
            EffAfterBg   = new Color32(15, 22, 17, 255),
            EffAfterRim  = new Color32(58, 124, 72, 255),
            ArrowTipLt   = new Color32(236, 255, 238, 255);

        private static readonly string[] UpgradeArrowRows =
        {
            "..............OO..........",
            "..............OHO.........",
            "..............OGHO........",
            "..............OGGHO.......",
            "..OO....OO....OGGGHO......",
            ".OABO..OABO...OGGGGHO.....",
            "..OABO..OABO..OGGGGGHO....",
            "...OABO..OABO.OGGGGGGHO...",
            "....OABO..OABOOGGGGGGGHO..",
            "....OABO..OABOOGGGGGGGGLO.",
            "....OABO..OABOOGGGGGGGHO..",
            "...OABO..OABO.OGGGGGGHO...",
            "..OABO..OABO..OGGGGGHO....",
            ".OABO..OABO...OGGGGHO.....",
            "..OO....OO....OGGGHO......",
            "..............OGGHO.......",
            "..............OGHO........",
            "..............OHO.........",
            "..............OO..........",
        };

        // ── コールバック & テスト用入力フック ──
        public Action onBack;
        public Action<int, string> onRemove;
        public Action<int, string> onUpgrade;

        /// <summary>[確かめ用] EditMode テストからキー・マウス状態・ホイールを差し替えるフック。</summary>
        public static Func<KeyCode, bool> KeyDown = Input.GetKeyDown;
        public static Func<int, bool> MouseHeld = Input.GetMouseButton;
        public static Func<float> Wheel = () => Input.mouseScrollDelta.y;

        // ── 状態 ──
        private RunState _run;
        private Mode _mode = Mode.View;
        private int _cost;
        private int _coins;
        private int _materials;
        private int _deckTotalCount;
        private string _backdropName;

        private readonly List<CardGroup> _allGroups = new List<CardGroup>();
        private readonly List<CardGroup> _filtered = new List<CardGroup>();
        private readonly int[] _tabCardCounts = new int[4]; // All, Attack, Block, Support

        private int _kindTab; // 0=All, 1=Attack, 2=Block, 3=Support
        private int _scrollRow;
        private int _sel;
        private bool _previewingUpgrade;
        private string _previewCardId;

        // ホバー・ドラッグ・ダブルクリック状態
        private bool _hoverEsc;
        private int _hoverTab = -1;
        private int _hoverCard = -1; // index into _filtered
        private bool _hoverPrimary;
        private bool _hoverPreviewBack;
        private bool _hoverScroll;
        private bool _hoverHelp;
        private bool _draggingScroll;
        private int _lastClickIdx = -1;
        private float _lastClickTime = -10f;

        // ヒット矩形 & 用語ホバー
        private RectInt _escRect;
        private RectInt _helpRect;
        private readonly RectInt[] _tabRects = new RectInt[4];
        private readonly List<(RectInt rect, int filtIdx)> _cardHitRects = new List<(RectInt, int)>(PageSize);
        private RectInt _primaryBtnRect;
        private readonly List<TermText.Hit> _termHits = new List<TermText.Hit>(16);
        private string _termHover;
        private RectInt _termHoverAt;

        // 描画バッファキャッシュ (暗転背景 + 2× 比較用オフスクリーンカード)
        private Color32[] _bgCache;
        private string _bgCacheKey;
        private KitPix _offCard;
        private int _animTickSeen = -1;

        // ── 儀式 3 (山札除去: 裁断＆2×2 Bayer 焚き火焼却) / 儀式 4 (カード強化: 収束融合＆翡翠刻印) ──
        private sealed class RemoveCeremonyState
        {
            public bool Active;
            public float Elapsed;
            public int DeckIndex;
            public string CardId, DisplayName;
            public TerminalDef Def;
            public RectInt SrcRect;
            public bool SlashSfx, BurnSfx;
            public KitPix CardBuf; // 72×68 クリーン単体カード (×N バッジなし)

            public const float LiftEnd = 0.24f;
            public const float SlashStart = 0.24f;
            public const float BurnStart = 0.44f;
            public const float BurnEnd = 1.04f;
            public const float TotalDuration = 1.24f;
            public const float SkipGrace = 0.15f;
            public bool CanSkip => Active && Elapsed >= SkipGrace;

            public void Reset()
            {
                Active = false;
                Elapsed = 0f;
                SlashSfx = BurnSfx = false;
            }
        }

        private sealed class UpgradeCeremonyState
        {
            public bool Active;
            public float Elapsed;
            public int DeckIndex;
            public string CardId, DisplayName;
            public TerminalDef BeforeDef, AfterDef;
            public string BeforeDesc, AfterDesc;
            public bool[] DeltaMask;
            public int MaterialsBefore, Cost;
            public bool FuseSfx, SheenSfx;
            public KitPix BeforeBuf, AfterBuf;

            public const float FuseTime = 0.36f;
            public const float TotalDuration = 1.28f;
            public const float SkipGrace = 0.15f;
            public bool CanSkip => Active && Elapsed >= SkipGrace;

            public void Reset()
            {
                Active = false;
                Elapsed = 0f;
                FuseSfx = SheenSfx = false;
            }
        }

        private readonly RemoveCeremonyState _removeCeremony = new RemoveCeremonyState();
        private readonly UpgradeCeremonyState _upgradeCeremony = new UpgradeCeremonyState();

        /// <summary>EditMode テスト用: true の時は除去・強化儀式を挟まず即コールバックを呼ぶ (実行時既定 false)。</summary>
        public bool InstantConfirmForTests;
        /// <summary>QA / テスト用: 焚き火アニメーション時刻のオーバーライド。</summary>
        public float? animTimeOverride;

        // ── 公開プロパティ (テスト・状態検査用) ──
        public Mode CurrentMode => _mode;
        public int KindTab => _kindTab;
        public int SelectedIndex => _sel;
        public int ScrollRow => _scrollRow;
        public bool IsPreviewingUpgrade => _previewingUpgrade;
        public bool CeremonyActive => _removeCeremony.Active || _upgradeCeremony.Active;
        public bool RemoveCeremonyActive => _removeCeremony.Active;
        public bool UpgradeCeremonyActive => _upgradeCeremony.Active;
        public float CeremonyElapsed => _removeCeremony.Active ? _removeCeremony.Elapsed : (_upgradeCeremony.Active ? _upgradeCeremony.Elapsed : 0f);
        public IReadOnlyList<CardGroup> AllGroups => _allGroups;
        public IReadOnlyList<CardGroup> FilteredGroups => _filtered;
        public CardGroup SelectedGroup => _sel >= 0 && _sel < _filtered.Count ? _filtered[_sel] : null;
        public int TabCardCount(int tab) => tab >= 0 && tab < 4 ? _tabCardCounts[tab] : 0;
        /// <summary>手引きスポットライト用: 山札カード一覧の矩形。</summary>
        public RectInt? GridFocusRect => !_previewingUpgrade
            ? (RectInt?)new RectInt(GridX0 - 4, GridY0 - 4, Cols * BattleLcdLayout.CardW + (Cols - 1) * GapX + 8, VisibleRows * BattleLcdLayout.CardH + GapY + 8)
            : null;

        /// <summary>新規表示時にタブ・スクロール・選択・プレビュー・儀式状態を初期化する。</summary>
        public void ResetView()
        {
            _kindTab = 0;
            _scrollRow = 0;
            _sel = 0;
            _previewingUpgrade = false;
            _previewCardId = null;
            _animTickSeen = -1;
            _removeCeremony.Reset();
            _upgradeCeremony.Reset();
            ClearHoverAndDrag();
        }

        /// <summary>QA・テスト用: 指定インデックスのカードで山札除去儀式を即開始する。</summary>
        public void DebugStartRemoveCeremony(int filteredIdx = 0)
        {
            if (_filtered.Count == 0) return;
            _sel = Mathf.Clamp(filteredIdx, 0, _filtered.Count - 1);
            _upgradeCeremony.Reset();
            BeginRemoveCeremony(_filtered[_sel], playSfx: false);
        }

        /// <summary>QA・テスト用: 指定インデックスのカードで強化融合儀式を即開始する。</summary>
        public void DebugStartUpgradeCeremony(int filteredIdx = 0)
        {
            if (_filtered.Count == 0) return;
            _sel = Mathf.Clamp(filteredIdx, 0, _filtered.Count - 1);
            _previewingUpgrade = true;
            _previewCardId = _filtered[_sel].id;
            _removeCeremony.Reset();
            BeginUpgradeCeremony(_filtered[_sel], playSfx: false);
        }

        /// <summary>QA・テスト用: 再生中の除去/強化儀式の経過秒を直接設定する。</summary>
        public void DebugSetCeremonyTime(float elapsedSec)
        {
            float clamped = Mathf.Max(0f, elapsedSec);
            if (_removeCeremony.Active) _removeCeremony.Elapsed = clamped;
            if (_upgradeCeremony.Active) _upgradeCeremony.Elapsed = clamped;
        }

        private void ClearHoverAndDrag()
        {
            _hoverEsc = false;
            _hoverTab = -1;
            _hoverCard = -1;
            _hoverPrimary = false;
            _hoverPreviewBack = false;
            _hoverScroll = false;
            _draggingScroll = false;
            _termHover = null;
            _lastClickIdx = -1;
            _lastClickTime = -10f;
        }

        /// <summary>ラン状態・モード・コスト・背景名を設定し、山札リストを構築する。</summary>
        public void Configure(RunState run, Mode mode, int cost = 0, string backdropName = null)
        {
            bool modeChanged = _mode != mode;
            _run = run;
            _mode = mode;
            _cost = Mathf.Max(0, cost);
            _coins = run != null ? run.coins : 0;
            _materials = run != null ? run.weaponMaterials : 0;
            _deckTotalCount = run?.terminalDeck != null ? run.terminalDeck.Count : 0;
            _backdropName = backdropName ?? DefaultBackdropFor(mode);

            if (modeChanged) ResetView();

            string prevSelId = SelectedGroup?.id;
            _allGroups.Clear();
            _allGroups.AddRange(BuildGroups(run, mode));

            Array.Clear(_tabCardCounts, 0, 4);
            for (int i = 0; i < _allGroups.Count; i++)
            {
                var g = _allGroups[i];
                _tabCardCounts[0] += g.count;
                int kIdx = KindToTab(g.kind);
                _tabCardCounts[kIdx] += g.count;
            }

            RebuildFiltered(prevSelId);

            if (_previewingUpgrade)
            {
                if (_mode != Mode.RestUpgrade || SelectedGroup == null || SelectedGroup.upgradedDef == null
                    || (_previewCardId != null && SelectedGroup.id != _previewCardId))
                {
                    _previewingUpgrade = false;
                    _previewCardId = null;
                }
            }
        }

        private static string DefaultBackdropFor(Mode mode)
        {
            if (mode == Mode.ShopRemove) return "shop_bg_counter";
            if (mode == Mode.RestRemove || mode == Mode.RestUpgrade) return "rest_bg";
            return null;
        }

        private static int KindToTab(TerminalKind k)
            => k == TerminalKind.Attack ? 1 : k == TerminalKind.Block ? 2 : 3;

        /// <summary>種別フィルタタブを切り替える (0=全部, 1=攻撃, 2=防御, 3=補助)。</summary>
        public void SetKindTab(int tab)
        {
            tab = Mathf.Clamp(tab, 0, 3);
            if (_kindTab == tab && !_previewingUpgrade) return;
            _kindTab = tab;
            _previewingUpgrade = false;
            _previewCardId = null;
            _scrollRow = 0;
            _sel = 0;
            ClearHoverAndDrag();
            RebuildFiltered(preserveId: null);
        }

        /// <summary>選択中のカードで 2 段階目の強化プレビューへ進む (<see cref="Mode.RestUpgrade"/> 専用)。</summary>
        public bool EnterUpgradePreview()
        {
            if (_mode != Mode.RestUpgrade) return false;
            var g = SelectedGroup;
            if (g == null || g.def == null || g.upgradedDef == null) return false;
            _previewingUpgrade = true;
            _previewCardId = g.id;
            ClearHoverAndDrag();
            return true;
        }

        /// <summary>強化プレビューからグリッド一覧へ戻る。</summary>
        public void ExitUpgradePreview()
        {
            if (!_previewingUpgrade) return;
            _previewingUpgrade = false;
            _previewCardId = null;
            ClearHoverAndDrag();
        }

        private void RebuildFiltered(string preserveId)
        {
            _filtered.Clear();
            for (int i = 0; i < _allGroups.Count; i++)
            {
                var g = _allGroups[i];
                if (_kindTab == 0 || KindToTab(g.kind) == _kindTab)
                    _filtered.Add(g);
            }
            if (_filtered.Count == 0)
            {
                _sel = -1;
                _scrollRow = 0;
                return;
            }
            if (!string.IsNullOrEmpty(preserveId))
            {
                int found = -1;
                for (int i = 0; i < _filtered.Count; i++)
                    if (_filtered[i].id == preserveId) { found = i; break; }
                if (found >= 0) _sel = found;
            }
            _sel = Mathf.Clamp(_sel, 0, _filtered.Count - 1);
            ClampScroll(ensureSelVisible: true);
        }

        private int TotalRows => (_filtered.Count + Cols - 1) / Cols;
        private int MaxScrollRow => Mathf.Max(0, TotalRows - VisibleRows);

        private void ClampScroll(bool ensureSelVisible)
        {
            int maxS = MaxScrollRow;
            if (ensureSelVisible && _sel >= 0 && _sel < _filtered.Count)
            {
                int selRow = _sel / Cols;
                if (selRow < _scrollRow) _scrollRow = selRow;
                else if (selRow >= _scrollRow + VisibleRows) _scrollRow = selRow - VisibleRows + 1;
            }
            _scrollRow = Mathf.Clamp(_scrollRow, 0, maxS);
        }

        // =====================================================================
        //  純粋計算ヘルパ (束ね・順序維持・強化後差分抽出・EditMode テスト共有)
        // =====================================================================

        /// <summary>
        /// 山札の重複カードを種類ごとに束ねる。
        /// 並びは <see cref="TerminalCards.All"/> 定義順を維持し、未知の ID（旧セーブ等）は末尾へ残す。
        /// <see cref="Mode.RestUpgrade"/> のみ <see cref="TerminalCards.CanUpgrade"/> のカードへ絞る。
        /// </summary>
        public static List<CardGroup> BuildGroups(RunState run, Mode mode)
            => BuildGroups(run?.terminalDeck, mode, run);

        public static List<CardGroup> BuildGroups(IReadOnlyList<string> deck, Mode mode, RunState run = null)
        {
            var result = new List<CardGroup>();
            if (deck == null || deck.Count == 0) return result;

            var counts = new Dictionary<string, int>(deck.Count);
            var firstIdx = new Dictionary<string, int>(deck.Count);
            var seenOrder = new List<string>(deck.Count);
            for (int i = 0; i < deck.Count; i++)
            {
                string id = deck[i];
                if (string.IsNullOrEmpty(id)) continue;
                if (counts.TryGetValue(id, out int c))
                {
                    counts[id] = c + 1;
                }
                else
                {
                    counts[id] = 1;
                    firstIdx[id] = i;
                    seenOrder.Add(id);
                }
            }

            var orderedIds = new List<string>(counts.Count);
            var added = new HashSet<string>();
            var all = TerminalCards.All;
            for (int i = 0; i < all.Count; i++)
            {
                string id = all[i].id;
                if (counts.ContainsKey(id) && added.Add(id))
                    orderedIds.Add(id);
            }
            for (int i = 0; i < seenOrder.Count; i++)
            {
                string id = seenOrder[i];
                if (added.Add(id))
                    orderedIds.Add(id);
            }

            bool upOnly = mode == Mode.RestUpgrade;
            bool isRemove = mode == Mode.ShopRemove || mode == Mode.RestRemove || mode == Mode.EventRemove;
            for (int i = 0; i < orderedIds.Count; i++)
            {
                string id = orderedIds[i];
                if (upOnly && !TerminalCards.CanUpgrade(id)) continue;
                var def = TerminalCards.Get(id);
                var upDef = upOnly ? TerminalCards.Get(TerminalIds.Upgraded(id)) : null;
                int fIdx = firstIdx[id];
                bool canRem = !isRemove || (run != null ? GameManager.CanRemoveTerminalAt(run, fIdx) : deck.Count > TerminalCards.MinDeckSize);
                result.Add(new CardGroup
                {
                    id = id,
                    displayName = TerminalCards.DisplayNameOf(id),
                    count = counts[id],
                    firstDeckIndex = fIdx,
                    def = def,
                    upgradedDef = upDef,
                    kind = def != null ? def.kind : TerminalKind.Support,
                    canRemove = canRem,
                });
            }
            return result;
        }

        private readonly struct DiffTok
        {
            public readonly int start, len;
            public readonly bool isNum;
            public DiffTok(int start, int len, bool isNum) { this.start = start; this.len = len; this.isNum = isNum; }
        }

        private static bool IsNumPrefix(char c) => c == '+' || c == '-' || c == '−' || c == '×' || c == '÷';
        private static bool IsAsciiDigit(char c) => c >= '0' && c <= '9';

        private static List<DiffTok> TokenizeForDiff(string s)
        {
            var list = new List<DiffTok>(s != null ? s.Length : 0);
            if (string.IsNullOrEmpty(s)) return list;
            int i = 0, n = s.Length;
            while (i < n)
            {
                int start = i;
                bool hasPrefix = IsNumPrefix(s[i]) && i + 1 < n && IsAsciiDigit(s[i + 1]);
                if (hasPrefix || IsAsciiDigit(s[i]))
                {
                    if (hasPrefix) i++;
                    while (i < n && IsAsciiDigit(s[i])) i++;
                    if (i + 1 < n && s[i] == '.' && IsAsciiDigit(s[i + 1]))
                    {
                        i++;
                        while (i < n && IsAsciiDigit(s[i])) i++;
                    }
                    if (i < n && (s[i] == '%' || s[i] == '％')) i++;
                    list.Add(new DiffTok(start, i - start, isNum: true));
                }
                else
                {
                    list.Add(new DiffTok(i, 1, isNum: false));
                    i++;
                }
            }
            return list;
        }

        private static bool TokEquals(string a, in DiffTok ta, string b, in DiffTok tb)
        {
            if (ta.len != tb.len || ta.isNum != tb.isNum) return false;
            return string.CompareOrdinal(a, ta.start, b, tb.start, ta.len) == 0;
        }

        private static bool[] ComputeLcsMatchedAfter(string before, List<DiffTok> bt, string after, List<DiffTok> at)
        {
            int n = bt.Count, m = at.Count;
            var matched = new bool[m];
            if (n == 0 || m == 0) return matched;
            var dp = new int[n + 1, m + 1];
            for (int i = n - 1; i >= 0; i--)
                for (int j = m - 1; j >= 0; j--)
                {
                    if (TokEquals(before, bt[i], after, at[j]))
                        dp[i, j] = dp[i + 1, j + 1] + 1;
                    else
                        dp[i, j] = dp[i + 1, j] >= dp[i, j + 1] ? dp[i + 1, j] : dp[i, j + 1];
                }
            int x = 0, y = 0;
            while (x < n && y < m)
            {
                if (TokEquals(before, bt[x], after, at[y]))
                {
                    matched[y] = true;
                    x++; y++;
                }
                else if (dp[x + 1, y] >= dp[x, y + 1]) x++;
                else y++;
            }
            return matched;
        }

        /// <summary>強化前後の説明文から、強化後に変化・追加された数値トークン（例: <c>+12</c>, <c>+3</c>, <c>×15</c>, <c>20%</c>）を出現順に抽出する。</summary>
        public static List<string> ExtractUpgradeDeltaTokens(string before, string after)
        {
            var res = new List<string>();
            if (string.IsNullOrEmpty(after)) return res;
            var bt = TokenizeForDiff(before ?? "");
            var at = TokenizeForDiff(after);
            var matched = ComputeLcsMatchedAfter(before ?? "", bt, after, at);
            for (int j = 0; j < at.Count; j++)
            {
                if (!matched[j] && at[j].isNum)
                    res.Add(after.Substring(at[j].start, at[j].len));
            }
            return res;
        }

        /// <summary>強化後の説明文 <paramref name="after"/> の各文字が緑強調対象かを返すマスク。変化した数値トークンがあればその位置のみ、無ければ新規追加句の非空白文字を強調する。</summary>
        public static bool[] BuildUpgradeHighlightMask(string before, string after)
        {
            if (string.IsNullOrEmpty(after)) return Array.Empty<bool>();
            var mask = new bool[after.Length];
            var bt = TokenizeForDiff(before ?? "");
            var at = TokenizeForDiff(after);
            var matched = ComputeLcsMatchedAfter(before ?? "", bt, after, at);
            bool anyNum = false;
            for (int j = 0; j < at.Count; j++)
            {
                if (!matched[j] && at[j].isNum)
                {
                    anyNum = true;
                    for (int k = 0; k < at[j].len; k++) mask[at[j].start + k] = true;
                }
            }
            if (!anyNum)
            {
                for (int j = 0; j < at.Count; j++)
                {
                    if (!matched[j])
                    {
                        for (int k = 0; k < at[j].len; k++)
                        {
                            char ch = after[at[j].start + k];
                            if (!char.IsWhiteSpace(ch)) mask[at[j].start + k] = true;
                        }
                    }
                }
            }
            return mask;
        }

        private static bool IsCondChangedFromBase(TerminalDef d)
        {
            if (d == null || !d.upgraded) return false;
            var b = TerminalCards.Get(d.baseId);
            return b != null && b.cond != d.cond;
        }

        private static bool IsChargeCostChangedFromBase(TerminalDef d)
        {
            if (d == null || !d.upgraded) return false;
            var b = TerminalCards.Get(d.baseId);
            return b != null && b.chargeCost != d.chargeCost;
        }

        // =====================================================================
        //  描画 (IModalCanvas.Draw / DrawOverlay)
        // =====================================================================

        public bool Draw(KitPix p, RectInt area, int glintTick)
        {
            _termHits.Clear();
            _cardHitRects.Clear();
            _primaryBtnRect = default;
            _helpRect = default;

            BlitBackdrop(p);

            if (_upgradeCeremony.Active)
                DrawUpgradeCeremonyBackdropHeader(p);
            else if (_previewingUpgrade && _mode == Mode.RestUpgrade && SelectedGroup != null && SelectedGroup.upgradedDef != null)
                DrawUpgradePreview(p, SelectedGroup);
            else
                DrawGridView(p);

            return _backdropName == "rest_bg" || CeremonyActive;
        }

        public void DrawOverlay(KitPix p)
        {
            if (_removeCeremony.Active)
            {
                DrawRemoveCeremonyOverlay(p);
                return;
            }
            if (_upgradeCeremony.Active)
            {
                DrawUpgradeCeremonyOverlay(p);
                return;
            }
            if (!string.IsNullOrEmpty(_termHover))
                TermText.Tip(p, _termHover, _termHoverAt, allowLeftClick: true);
        }

        private void BlitBackdrop(KitPix p)
        {
            if (_backdropName == "rest_bg")
            {
                float animT = animTimeOverride ?? Time.unscaledTime;
                Game2DRestFx.DrawPixelPerfectRestBg(p, animT, yLimit: H, drawEmbers: true, dimmedForDeck: true);
                return;
            }
            string key = _backdropName ?? "__scrim__";
            if (_bgCache == null || _bgCacheKey != key)
            {
                _bgCache = BuildDimmedBackdrop(_backdropName);
                _bgCacheKey = key;
            }
            if (p.w == W && p.h == H)
                Array.Copy(_bgCache, p.px, W * H);
            else
                p.Rect(0, 0, p.w, p.h, TopBarBg);
        }

        private static Color32[] BuildDimmedBackdrop(string screenName)
        {
            var px = new Color32[W * H];
            var src = !string.IsNullOrEmpty(screenName) ? Game2DKit.Art(screenName) : null;
            bool isRest = screenName == "rest_bg";
            float lum = 0.25f;
            float veilA = isRest ? 0.40f : 0.42f;
            float vig = isRest ? 0.44f : 0.38f;
            int vr = isRest ? 11 : 10, vg = 9, vb = isRest ? 13 : 14;
            float cx0 = W * 0.5f, cy0 = H * 0.5f;

            for (int y = 0; y < H; y++)
            {
                float dy = (y - cy0) / cy0;
                int dstRow = (H - 1 - y) * W;
                int srcRow = src != null ? (y * src.h / H) * src.w : 0;
                for (int x = 0; x < W; x++)
                {
                    float dx = (x - cx0) / cx0;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float v = Mathf.Clamp01(1f - vig * Mathf.Max(0f, dist - 0.35f));
                    int r, g, b;
                    if (src != null && src.px != null && src.w > 0 && src.h > 0)
                    {
                        var sc = src.px[srcRow + (x * src.w / W)];
                        r = (int)(sc.r * lum * v);
                        g = (int)(sc.g * lum * v);
                        b = (int)(sc.b * lum * v);
                        r = (int)(r + (vr - r) * veilA);
                        g = (int)(g + (vg - g) * veilA);
                        b = (int)(b + (vb - b) * veilA);
                    }
                    else
                    {
                        float bgV = 0.55f + 0.45f * v;
                        r = (int)(16 * bgV);
                        g = (int)(14 * bgV);
                        b = (int)(20 * bgV);
                    }
                    px[dstRow + x] = new Color32((byte)Mathf.Clamp(r, 0, 255), (byte)Mathf.Clamp(g, 0, 255), (byte)Mathf.Clamp(b, 0, 255), 255);
                }
            }
            return px;
        }

        // ── 1. 5×2 グリッド画面 (モック 03 準拠) ──

        private void DrawGridView(KitPix p)
        {
            // 1) 上部バー (y = 0..29)
            RectAlpha(p, 0, 0, W, TopBarH, TopBarBg, 0.86f);
            p.Rect(0, TopBarH, W, 1, Game2DKit.K5bGoldDim);
            RectAlpha(p, 0, TopBarH + 1, W, 2, ShadowCol, 0.55f);

            int headRight = DrawGridHeading(p);
            _helpRect = new RectInt(headRight + 5, 9, 11, 12);
            p.HelpChip(_helpRect, _hoverHelp);
            string escLabel = _mode == Mode.EventRemove ? KeyGlyph.Esc + " 抜かない" : KeyGlyph.Esc + " 戻る";
            _escRect = DrawEscButton(p, 468, 5, 19, escLabel, _hoverEsc);
            DrawKindTabs(p, _helpRect.xMax + 6, _escRect.x - 8);

            // 2) 中央 5×2 実戦闘手札グリッド (y = 39..188)
            if (_filtered.Count == 0)
            {
                string emptyMsg = _allGroups.Count == 0
                    ? (_mode == Mode.RestUpgrade ? "強化できるカードが無い。" : "山札は空。")
                    : "この種別のカードは無い。";
                int ew = Game2DJpFont.Width(emptyMsg);
                DrawTextShadow(p, emptyMsg, (W - ew) / 2, 106, Game2DKit.Dim);
            }
            else
            {
                int first = _scrollRow * Cols;
                int visibleCount = Mathf.Min(PageSize, _filtered.Count - first);

                // ヒット矩形を記録 (順序は左→右、上→下)
                for (int i = 0; i < visibleCount; i++)
                {
                    int filtIdx = first + i;
                    int col = i % Cols, row = i / Cols;
                    int cx = GridX0 + col * (BattleLcdLayout.CardW + GapX);
                    int cy = GridY0 + row * (BattleLcdLayout.CardH + GapY);
                    _cardHitRects.Add((new RectInt(cx, cy - 2, BattleLcdLayout.CardW, BattleLcdLayout.CardH + 2), filtIdx));
                }

                // 非選択カードを先に描き、選択中カードを最前面 (Z 順)
                for (int pass = 0; pass < 2; pass++)
                {
                    bool drawSelPass = pass == 1;
                    for (int i = 0; i < visibleCount; i++)
                    {
                        int filtIdx = first + i;
                        bool isSel = filtIdx == _sel;
                        if (isSel != drawSelPass) continue;

                        var g = _filtered[filtIdx];
                        int col = i % Cols, row = i / Cols;
                        int cx = GridX0 + col * (BattleLcdLayout.CardW + GapX);
                        int cy = GridY0 + row * (BattleLcdLayout.CardH + GapY) - (isSel ? 2 : 0);
                        bool isHover = !isSel && filtIdx == _hoverCard;
                        bool rare = g.def != null && g.def.rare;
                        bool up = g.def != null && g.def.upgraded;

                        Color32? outerHi = isSel ? (rare ? BattleCardVisual.RareGoldGl : BattleCardVisual.Bone)
                                         : isHover ? Game2DKit.K5bAmberHi
                                         : (Color32?)null;
                        Color32? nameCol = up ? BattleCardVisual.UpGreen : (Color32?)null;
                        Color32? condCol = IsCondChangedFromBase(g.def) ? BattleCardVisual.UpGreenHi : (Color32?)null;
                        Color32? chgCol = IsChargeCostChangedFromBase(g.def) ? BattleCardVisual.UpGreenHi : (Color32?)null;

                        BattleCardVisual.DrawUnwiredCard(
                            p, cx, cy, g.def,
                            isFocus: isSel,
                            castDropShadow: true,
                            outerHighlight: outerHi,
                            nameColOverride: nameCol,
                            condColOverride: condCol,
                            chargeColOverride: chgCol,
                            fallbackName: g.displayName);

                        if (g.count > 1)
                            DrawQtyBadge(p, cx + BattleLcdLayout.CardW + 5, cy - 3, g.count);

                        if (isSel)
                            DrawChevron(p, cx + BattleLcdLayout.CardW / 2, cy - (rare ? 5 : 4), BattleCardVisual.Bone, BattleCardVisual.RareGoldGl);
                    }
                }
            }

            // 3) 右端縦スクロールバー (11 種以上で稼働)
            int totRows = TotalRows;
            if (totRows > VisibleRows)
            {
                var upCol = _scrollRow > 0 ? Game2DKit.K5bGoldHi : Game2DKit.Faint;
                p.Set(SbX + 2, SbY - 4, upCol);
                p.Rect(SbX + 1, SbY - 3, 3, 1, upCol);

                p.ScrollBar(SbX, SbY, SbW, SbH, _scrollRow, VisibleRows, totRows, _hoverScroll || _draggingScroll);

                var dnCol = _scrollRow < MaxScrollRow ? Game2DKit.K5bGoldHi : Game2DKit.Faint;
                p.Rect(SbX + 1, SbY + SbH + 2, 3, 1, dnCol);
                p.Set(SbX + 2, SbY + SbH + 3, dnCol);
            }

            // 4) 下部常設詳細・操作帯 (y = 198..264)
            DrawBottomDetailBand(p);
        }

        private int DrawGridHeading(KitPix p)
        {
            int tx = 12;
            const int ty = 9;
            switch (_mode)
            {
                case Mode.View:
                    tx += DrawTextShadow(p, "山札", tx, ty, Game2DKit.Ivory);
                    tx += Game2DJpFont.Draw(p, " ", tx, ty, Game2DKit.Dim);
                    tx += DrawTextShadow(p, _deckTotalCount + "枚", tx, ty, Game2DKit.Gold);
                    return tx;

                case Mode.ShopRemove:
                    tx += DrawTextShadow(p, "抜くカードを選ぶ", tx, ty, Game2DKit.Ivory);
                    tx += Game2DJpFont.Draw(p, " — ", tx, ty, Game2DKit.K5bGoldMid);
                    if (_cost <= 0)
                    {
                        tx += DrawTextShadow(p, "無料", tx, ty, BattleCardVisual.UpGreen);
                    }
                    else
                    {
                        var coin = Game2DKit.UiIcon("coin");
                        if (coin != null)
                        {
                            p.Sprite(coin, tx, 10, coin.w, coin.h);
                            tx += coin.w + 2;
                        }
                        tx += DrawTextShadow(p, _cost + "G", tx, ty, _coins >= _cost ? Game2DKit.Gold : Game2DKit.Red);
                    }
                    return tx;

                case Mode.RestRemove:
                    tx += DrawTextShadow(p, "抜くカードを選ぶ", tx, ty, Game2DKit.Ivory);
                    tx += Game2DJpFont.Draw(p, " — ", tx, ty, Game2DKit.K5bGoldMid);
                    tx += DrawTextShadow(p, "休憩", tx, ty, Game2DKit.Gold);
                    return tx;

                case Mode.EventRemove:
                    tx += DrawTextShadow(p, "抜くカードを選ぶ", tx, ty, Game2DKit.Ivory);
                    return tx;

                case Mode.RestUpgrade:
                    tx += DrawTextShadow(p, "強化するカードを選ぶ", tx, ty, Game2DKit.Ivory);
                    tx += Game2DJpFont.Draw(p, " — ", tx, ty, Game2DKit.K5bGoldMid);
                    tx += DrawTextShadow(p, "素材 " + _cost, tx, ty, _materials >= _cost ? Game2DKit.Gold : Game2DKit.Red);
                    return tx;

                default:
                    return tx;
            }
        }

        private void DrawKindTabs(KitPix p, int minX, int maxX)
        {
            string[] labels = { "全部", "攻撃", "防御", "補助" };
            Color32[] cols = { Game2DKit.Gold, Game2DKit.Red, Game2DKit.Blue, Game2DTerminalLook.SupportCol };

            int[] widths = new int[4];
            string[] cntStrs = new string[4];
            int totalW = 0;
            for (int i = 0; i < 4; i++)
            {
                cntStrs[i] = _tabCardCounts[i].ToString();
                bool active = i == _kindTab;
                widths[i] = (active ? 0 : 5) + Game2DJpFont.Width(labels[i]) + 3 + Game2DJpFont.Width(cntStrs[i]) + 12;
                totalW += widths[i];
            }
            totalW += 4 * 3;

            int idealX = 148 + (258 - totalW) / 2;
            int tabX = Mathf.Clamp(idealX, minX, Mathf.Max(minX, maxX - totalW));
            const int tabY = 5, tabH = 19;

            for (int i = 0; i < 4; i++)
            {
                int tw = widths[i];
                bool active = i == _kindTab;
                bool hot = !active && i == _hoverTab;
                _tabRects[i] = new RectInt(tabX, tabY, tw, tabH);

                if (active)
                {
                    p.Box(tabX, tabY, tw, tabH, TabActBg, BattleCardVisual.Edge);
                    p.Rect(tabX + 1, tabY + 1, tw - 2, 1, Game2DKit.K5bAmberHi);
                    p.Rect(tabX + 1, tabY + 1, 1, tabH - 2, Game2DKit.K5bGoldHi);
                    p.Rect(tabX + tw - 2, tabY + 1, 1, tabH - 2, Game2DKit.K5bGoldMid);
                    p.Rect(tabX + 1, tabY + tabH - 2, tw - 2, 2, Game2DKit.K5bAmberHi);
                    int cx0 = tabX + 6;
                    cx0 += DrawTextShadow(p, labels[i], cx0, tabY + TextDy(tabH), Game2DKit.Ivory) + 3;
                    DrawTextShadow(p, cntStrs[i], cx0, tabY + TextDy(tabH), Game2DKit.Gold);
                }
                else
                {
                    var bg = Game2DTerminalLook.Mix(TabIdleBase, cols[i], hot ? 0.20f : 0.10f);
                    var rim = hot ? Game2DKit.K5bAmberHi : Game2DTerminalLook.Mix(TabIdleRim, cols[i], 0.42f);
                    p.Box(tabX, tabY, tw, tabH, bg, BattleCardVisual.Edge);
                    p.Rect(tabX + 1, tabY + 1, tw - 2, 1, rim);
                    p.Rect(tabX + 1, tabY + tabH - 2, tw - 2, 1, Game2DTerminalLook.Mix(rim, Game2DKit.Dark, 0.45f));
                    p.Rect(tabX + 4, tabY + 5, 2, 9, cols[i]);
                    int cx0 = tabX + 9;
                    cx0 += Game2DJpFont.Draw(p, labels[i], cx0, tabY + TextDy(tabH), hot ? Game2DKit.Ivory : Game2DKit.Ink) + 3;
                    Game2DJpFont.Draw(p, cntStrs[i], cx0, tabY + TextDy(tabH), Game2DTerminalLook.Mix(cols[i], BattleCardVisual.Bone, 0.35f));
                }
                tabX += tw + 4;
            }
        }

        private void DrawBottomDetailBand(KitPix p)
        {
            p.SubPane(BotX, BotY, BotW, BotH, BotBg, Game2DKit.K5bGoldMid);
            bool hasAction = _mode != Mode.View;
            int detailRight = hasAction ? BotDivX - 8 : BotX + BotW - 10;
            if (hasAction)
                p.Rect(BotDivX, BotY + 6, 1, BotH - 12, Game2DKit.K5bGoldDim);

            int dx = BotX + 10;
            int dy = BotY + 6;
            var g = SelectedGroup;

            if (g != null)
            {
                // 1 行目: カード名（種別色 / 強化済み翡翠緑）+ Marks + 所持 N枚 + 表示範囲
                Color32 nameCol = (g.def != null && g.def.upgraded)
                    ? BattleCardVisual.UpGreen
                    : Game2DTerminalLook.KindColor(g.kind);
                string ownedStr = "所持 " + g.count + "枚";
                string rangeStr = "";
                if (_filtered.Count > 0)
                {
                    int first = _scrollRow * Cols;
                    int last = Mathf.Min(_filtered.Count, first + PageSize);
                    rangeStr = (first + 1) + "–" + last + " / " + _filtered.Count + "種";
                }
                int rangeW = Game2DJpFont.Width(rangeStr);
                int rangeX = detailRight - rangeW;
                if (!string.IsNullOrEmpty(rangeStr))
                    Game2DJpFont.Draw(p, rangeStr, rangeX, dy, Game2DKit.Faint);

                int nx = dx + DrawTextShadow(p, g.displayName, dx, dy, nameCol) + 8;
                int ownedW = Game2DJpFont.Width(ownedStr);
                int marksMaxW = rangeX - 8 - ownedW - 8 - nx;
                if (g.def != null && marksMaxW > 16)
                {
                    string marks = Game2DTerminalLook.Marks(g.def, _run, withKind: g.def.DisplayName != Game2DTerminalLook.KindLabel(g.def.kind));
                    if (!string.IsNullOrEmpty(marks))
                    {
                        string clippedMarks = Game2DJpFont.Clip(marks, marksMaxW);
                        nx += Game2DJpFont.Draw(p, clippedMarks, nx, dy, Game2DKit.Dim) + 8;
                    }
                }
                if (nx + ownedW <= rangeX - 4)
                    Game2DJpFont.Draw(p, ownedStr, nx, dy, Game2DKit.Gold);

                p.Rect(dx, dy + 14, detailRight - dx, 1, BotSep);

                // 効果本文 (TermText 用語下線 + ホバー用語吹き出し)
                string desc = g.def != null ? g.def.description : "（不明なカード）";
                int descW = detailRight - dx - 2;
                int maxLines = hasAction ? 2 : 3;
                int lineStep = hasAction ? 13 : 14;
                DrawTermDeltaWrap(p, desc, deltaMask: null, dx, dy + 17, descW, maxLines, lineStep, centerLines: false, boxCenterX: 0, _termHits);

                // 注意行 (除去 / 強化モード)
                if (hasAction)
                {
                    string note;
                    Color32 noteCol;
                    if (_mode == Mode.RestUpgrade)
                    {
                        if (_materials < _cost)
                        {
                            note = "※ 素材が足りない（所持 " + _materials + " / 必要 " + _cost + "）";
                            noteCol = Game2DKit.Red;
                        }
                        else
                        {
                            note = "※ 同じカードが複数あれば 1 枚だけ強化する";
                            noteCol = Game2DKit.Dim;
                        }
                    }
                    else
                    {
                        if (!g.canRemove)
                        {
                            note = _deckTotalCount <= TerminalCards.MinDeckSize
                                ? "※ 山札が下限 (" + TerminalCards.MinDeckSize + "枚) のため抜けない"
                                : "※ 最後の攻撃カードのため抜けない";
                            noteCol = Game2DKit.Red;
                        }
                        else if (_mode == Mode.ShopRemove && _coins < _cost)
                        {
                            note = "※ 所持金が足りない（所持 " + _coins + "G / 必要 " + _cost + "G）";
                            noteCol = Game2DKit.Red;
                        }
                        else
                        {
                            note = "※ 抜いたカードは、このランの山札から消える";
                            noteCol = WarnOrange;
                        }
                    }
                    Game2DJpFont.Draw(p, Game2DJpFont.Clip(note, detailRight - dx), dx, BotY + BotH - 15, noteCol);
                }
                else if (Game2DJpFont.Lines(desc, descW).Count <= 2)
                {
                    // 用語凡例 1 行 (詳細欄右下に控えめに表示・3 行以上の長文カードとは重ならないようにする)
                    const string legHead = "緑字";
                    const string legRest = ": カーソルで説明 / クリックで詳しく";
                    int legW = Game2DJpFont.Width(legHead) + Game2DJpFont.Width(legRest);
                    int lx0 = detailRight - legW;
                    if (lx0 >= dx)
                    {
                        int ly0 = BotY + BotH - 14;
                        int hw = Game2DJpFont.Draw(p, legHead, lx0, ly0, TermText.Col);
                        Game2DJpFont.Draw(p, legRest, lx0 + hw, ly0, Game2DKit.Dim);
                    }
                }
            }
            else
            {
                string hint = _mode == Mode.RestUpgrade
                    ? "強化できるカードが無い。ESC で休憩へ戻る。"
                    : "表示するカードが無い。";
                Game2DJpFont.Draw(p, hint, dx, dy + 18, Game2DKit.Dim);
            }

            // 右操作エリア: 主ボタン単体 (重複する下部 [戻る] は置かず右上 [ESC 戻る] へ一本化)
            if (hasAction)
            {
                const int btnW = 112, btnH = 26;
                int btnX = BotDivX + (BotX + BotW - BotDivX - btnW) / 2;
                int btnY = BotY + (BotH - btnH) / 2;
                _primaryBtnRect = new RectInt(btnX, btnY, btnW, btnH);

                if (_mode == Mode.RestUpgrade)
                {
                    bool enabled = g != null && g.upgradedDef != null;
                    DrawStyledButton(p, _primaryBtnRect, "強化を確認", primary: true, hover: _hoverPrimary, disabled: !enabled,
                        rightVal: null, rightCoin: false, style: BtnStyle.Emerald);
                }
                else
                {
                    bool enabled = g != null && g.canRemove && (_mode != Mode.ShopRemove || _coins >= _cost);
                    string rightVal = _mode == Mode.ShopRemove ? (_cost <= 0 ? "無料" : _cost + "G") : null;
                    bool rightCoin = _mode == Mode.ShopRemove && _cost > 0;
                    DrawStyledButton(p, _primaryBtnRect, "抜く", primary: true, hover: _hoverPrimary, disabled: !enabled,
                        rightVal: rightVal, rightCoin: rightCoin, style: BtnStyle.Crimson);
                }
            }
        }

        // ── 2. 休憩での強化プレビュー画面 (モック 04 準拠 + ソケット金属維持ルール厳守) ──

        private void DrawUpgradePreview(KitPix p, CardGroup g)
        {
            var beforeDef = g.def;
            var afterDef = g.upgradedDef;

            // 1) 上部バー (y = 0..29)
            RectAlpha(p, 0, 0, W, TopBarH, TopBarBg, 0.86f);
            p.Rect(0, TopBarH, W, 1, Game2DKit.K5bGoldDim);
            RectAlpha(p, 0, TopBarH + 1, W, 2, ShadowCol, 0.55f);

            int tx = 12;
            tx += DrawTextShadow(p, "強化するカードを選ぶ", tx, 9, Game2DKit.Ivory);
            tx += Game2DJpFont.Draw(p, " — ", tx, 9, Game2DKit.K5bGoldMid);
            DrawTextShadow(p, "素材 " + _cost, tx, 9, _materials >= _cost ? Game2DKit.Gold : Game2DKit.Red);

            _escRect = DrawEscButton(p, 468, 5, 19, KeyGlyph.Esc + " 戻る", _hoverEsc);

            // 所持素材 M → M-N
            bool canAfford = _materials >= _cost;
            string mPrefix = "所持素材 ";
            string mCur = _materials.ToString();
            string mArrow = " → ";
            string mAfter = canAfford ? (_materials - _cost).ToString() : "不足";
            int matTotalW = Game2DJpFont.Width(mPrefix) + Game2DJpFont.Width(mCur) + Game2DJpFont.Width(mArrow) + Game2DJpFont.Width(mAfter);
            int mx = _escRect.x - 16 - matTotalW;
            mx += Game2DJpFont.Draw(p, mPrefix, mx, 9, Game2DKit.Dim);
            mx += Game2DJpFont.Draw(p, mCur, mx, 9, Game2DKit.Ink);
            mx += Game2DJpFont.Draw(p, mArrow, mx, 9, Game2DKit.Faint);
            DrawTextShadow(p, mAfter, mx, 9, canAfford ? Game2DKit.Amber : Game2DKit.Red);

            // 効果文の折り返し行数を先に見積もり、2行以下はモック 04 完全同一寸法、長文は 3 行まで綺麗に収める
            string beforeDesc = beforeDef != null ? (beforeDef.description ?? "") : "";
            string afterDesc = afterDef != null ? (afterDef.description ?? "") : "";
            var deltaMask = BuildUpgradeHighlightMask(beforeDesc, afterDesc);

            int effW = 156;
            bool centerEff = true;
            var bTry = Game2DJpFont.Lines(beforeDesc, effW - 10);
            var aTry = Game2DJpFont.Lines(afterDesc, effW - 10);
            int maxLinesUsed = Mathf.Max(bTry.Count, aTry.Count);
            if (maxLinesUsed > 2)
            {
                effW = 224;
                centerEff = false;
                bTry = Game2DJpFont.Lines(beforeDesc, effW - 10);
                aTry = Game2DJpFont.Lines(afterDesc, effW - 10);
                maxLinesUsed = Mathf.Max(bTry.Count, aTry.Count);
            }
            bool tallEff = maxLinesUsed >= 3;
            int cardY = tallEff ? 46 : 48;
            int hdrY = tallEff ? 30 : 32;
            int effY = tallEff ? 185 : 189;
            int effH = tallEff ? 38 : 30;
            int effLineStep = tallEff ? 12 : 13;

            // 2) 中央比較: 実 72×68 戦闘手札の厳密整数 2 倍 (144×136)
            const int scW = BattleLcdLayout.CardW * 2; // 144
            const int scH = BattleLcdLayout.CardH * 2; // 136
            const int leftX = 64, rightX = 272;
            const int leftCx = leftX + scW / 2;   // 136
            const int rightCx = rightX + scW / 2; // 344

            DrawCenteredHeaderWithLines(p, leftCx, hdrY, "強化前", BeforeHdrCol, BeforeHdrLn);
            DrawCenteredHeaderWithLines(p, rightCx, hdrY, "強化後", BattleCardVisual.UpGreen, AfterHdrLn);

            // 左カード影・右カード面取り追従翡翠オーラ
            RectAlpha(p, leftX + 3, cardY + 4, scW, scH, new Color32(4, 3, 7, 255), 0.50f);
            DrawEmeraldAura(p, rightX, cardY, scW, scH);

            EnsureOffscreenCardBuffer();

            // 強化前カード (通常金属・通常外縁)
            _offCard.Clear();
            BattleCardVisual.DrawUnwiredCard(
                _offCard, OffPad, OffPad, beforeDef,
                isFocus: false,
                castDropShadow: false,
                outerHighlight: null,
                nameColOverride: null,
                condColOverride: null,
                chargeColOverride: null,
                fallbackName: g.displayName);
            BlitScaled2x(_offCard, p, leftX - OffPad * 2, cardY - OffPad * 2);

            // 強化後カード: ソケット枠・爪は通常カード金属のまま保ち、名前・変化した条件/充電数値・外周アウトラインのみ緑強調
            bool condChanged = beforeDef != null && afterDef != null && beforeDef.cond != afterDef.cond;
            bool chgChanged = beforeDef != null && afterDef != null && beforeDef.chargeCost != afterDef.chargeCost;
            _offCard.Clear();
            BattleCardVisual.DrawUnwiredCard(
                _offCard, OffPad, OffPad, afterDef,
                isFocus: false,
                castDropShadow: false,
                outerHighlight: BattleCardVisual.UpGreen,
                nameColOverride: BattleCardVisual.UpGreen,
                condColOverride: condChanged ? BattleCardVisual.UpGreenHi : (Color32?)null,
                chargeColOverride: chgChanged ? BattleCardVisual.UpGreenHi : (Color32?)null,
                fallbackName: g.displayName + TerminalIds.UpgradeMark);
            BlitScaled2x(_offCard, p, rightX - OffPad * 2, cardY - OffPad * 2);

            // 中央金→緑ドット矢印
            DrawUpgradeArrow(p, W / 2, cardY + scH / 2);

            // 3) 各カード直下の効果箱 (TermText 下線＆吹き出し + 強化後差分緑強調)
            int lx0 = effW <= 160 ? leftCx - effW / 2 : 14;
            int rx0 = effW <= 160 ? rightCx - effW / 2 : W - 14 - effW;
            int bLineCnt = Mathf.Clamp(bTry.Count, 1, 3);
            int aLineCnt = Mathf.Clamp(aTry.Count, 1, 3);
            int bStartY = effY + Mathf.Max(1, (effH - (bLineCnt * effLineStep - (effLineStep - Game2DJpFont.Cell))) / 2);
            int aStartY = effY + Mathf.Max(1, (effH - (aLineCnt * effLineStep - (effLineStep - Game2DJpFont.Cell))) / 2);

            RectAlpha(p, lx0, effY, effW, effH, EffBeforeBg, 0.88f);
            Frame1(p, lx0, effY, effW, effH, EffBeforeRim);
            p.Rect(lx0 + 1, effY, effW - 2, 1, EffBeforeTop);
            DrawTermDeltaWrap(p, beforeDesc, deltaMask: null, lx0 + 5, bStartY, effW - 10, 3, effLineStep, centerEff, lx0 + effW / 2, _termHits);

            RectAlpha(p, rx0, effY, effW, effH, EffAfterBg, 0.90f);
            Frame1(p, rx0, effY, effW, effH, EffAfterRim);
            p.Rect(rx0 + 1, effY, effW - 2, 1, BattleCardVisual.UpGreen);
            DrawTermDeltaWrap(p, afterDesc, deltaMask: deltaMask, rx0 + 5, aStartY, effW - 10, 3, effLineStep, centerEff, rx0 + effW / 2, _termHits);

            // 4) 下部注記 + [選び直す] + [強化する 素材 N]
            string note = canAfford
                ? "※ 同じカードが複数あれば 1 枚だけ強化する"
                : "※ 素材が足りない（所持 " + _materials + " / 必要 " + _cost + "）";
            Game2DJpFont.Draw(p, note, (W - Game2DJpFont.Width(note)) / 2, tallEff ? 224 : 223, canAfford ? Game2DKit.Dim : Game2DKit.Red);

            DrawStyledButton(p, PreviewBackBtnR, "選び直す", primary: false, hover: _hoverPreviewBack, disabled: false,
                rightVal: null, rightCoin: false, style: BtnStyle.Gold);
            DrawStyledButton(p, PreviewConfirmBtnR, "強化する", primary: true, hover: _hoverPrimary, disabled: !canAfford,
                rightVal: "素材 " + _cost, rightCoin: false, style: BtnStyle.Emerald);
        }

        private void EnsureOffscreenCardBuffer()
        {
            int ow = BattleLcdLayout.CardW + OffPad * 2;
            int oh = BattleLcdLayout.CardH + OffPad * 2;
            if (_offCard == null || _offCard.w != ow || _offCard.h != oh)
                _offCard = new KitPix(ow, oh);
        }

        private static void BlitScaled2x(KitPix src, KitPix dst, int ox, int oy)
        {
            for (int sy = 0; sy < src.h; sy++)
            {
                int sRow = (src.h - 1 - sy) * src.w;
                for (int sx = 0; sx < src.w; sx++)
                {
                    var c = src.px[sRow + sx];
                    if (c.a == 0) continue;
                    int dx = ox + sx * 2, dy = oy + sy * 2;
                    if (c.a >= 250)
                        dst.Rect(dx, dy, 2, 2, new Color32(c.r, c.g, c.b, 255));
                    else
                        RectAlpha(dst, dx, dy, 2, 2, c, c.a / 255f);
                }
            }
        }

        // =====================================================================
        //  入力処理 (IModalCanvas.Pointer / Keys)
        // =====================================================================

        public bool Pointer(Vector2 local, bool inside, bool click)
        {
            if (CeremonyActive)
            {
                if (inside && click && CanSkipCeremony())
                {
                    SkipAndCompleteCeremony();
                    return true;
                }
                return false;
            }

            bool dirty = false;

            // スクロールバーのドラッグ継続
            if (_draggingScroll)
            {
                if (!MouseHeld(0))
                {
                    _draggingScroll = false;
                    dirty = true;
                }
                else if (inside)
                {
                    int target = ScrollRowFromY(local.y);
                    if (target != _scrollRow) { _scrollRow = target; dirty = true; }
                }
            }

            // マウスホイール (グリッド表示中)
            if (inside && !_previewingUpgrade && MaxScrollRow > 0)
            {
                float wy = Wheel();
                if (wy > 0.01f && _scrollRow > 0) { _scrollRow--; dirty = true; }
                else if (wy < -0.01f && _scrollRow < MaxScrollRow) { _scrollRow++; dirty = true; }
            }

            if (!inside)
            {
                if (_hoverEsc || _hoverHelp || _hoverTab >= 0 || _hoverCard >= 0 || _hoverPrimary || _hoverPreviewBack || _hoverScroll || _termHover != null)
                {
                    _hoverEsc = false; _hoverHelp = false; _hoverTab = -1; _hoverCard = -1;
                    _hoverPrimary = false; _hoverPreviewBack = false; _hoverScroll = false;
                    _termHover = null;
                    dirty = true;
                }
                return dirty;
            }

            int lx = Mathf.FloorToInt(local.x), ly = Mathf.FloorToInt(local.y);
            string tm = TermText.At(_termHits, lx, ly, out var ta);
            if (tm != _termHover) { _termHover = tm; _termHoverAt = ta; dirty = true; }

            if (TermText.TryOpenTopicOnInput(_termHover, allowLeftClick: true))
                return true;

            if (_previewingUpgrade)
                return PointerPreview(local, click, dirty);

            return PointerGrid(local, click, dirty);
        }

        private bool PointerGrid(Vector2 local, bool click, bool dirty)
        {
            bool hEsc = In(local, _escRect);
            if (hEsc != _hoverEsc) { if (hEsc) Game2DSfx.Play("ui_hover", 0.7f); _hoverEsc = hEsc; dirty = true; }

            bool hHelp = _helpRect.width > 0 && In(local, _helpRect);
            if (hHelp != _hoverHelp) { if (hHelp) Game2DSfx.Play("ui_hover", 0.7f); _hoverHelp = hHelp; dirty = true; }

            int hTab = -1;
            for (int i = 0; i < 4; i++)
                if (In(local, _tabRects[i])) { hTab = i; break; }
            if (hTab != _hoverTab) { if (hTab >= 0) Game2DSfx.Play("ui_hover", 0.7f); _hoverTab = hTab; dirty = true; }

            int hCard = -1;
            for (int i = 0; i < _cardHitRects.Count; i++)
                if (In(local, _cardHitRects[i].rect)) { hCard = _cardHitRects[i].filtIdx; break; }
            if (hCard != _hoverCard) { if (hCard >= 0) Game2DSfx.Play("ui_hover", 0.6f); _hoverCard = hCard; dirty = true; }

            bool hPrim = _primaryBtnRect.width > 0 && In(local, _primaryBtnRect);
            if (hPrim != _hoverPrimary) { if (hPrim) Game2DSfx.Play("ui_hover", 0.7f); _hoverPrimary = hPrim; dirty = true; }

            bool hScr = MaxScrollRow > 0 && (In(local, ScrollTrackHitR) || In(local, UpArrowHitR) || In(local, DnArrowHitR));
            if (hScr != _hoverScroll) { _hoverScroll = hScr; dirty = true; }

            if (!click) return dirty;

            if (hHelp) { Game2DTutorial.OpenTopic(TutorialTopics.Deck, withFocus: true); return true; }
            if (hEsc) { TriggerBack(); return true; }
            if (hTab >= 0)
            {
                if (hTab != _kindTab) { Game2DSfx.Play("ui_tab"); SetKindTab(hTab); }
                return true;
            }
            if (MaxScrollRow > 0)
            {
                if (In(local, UpArrowHitR))
                {
                    if (_scrollRow > 0) { _scrollRow--; Game2DSfx.Play("ui_click"); return true; }
                    return dirty;
                }
                if (In(local, DnArrowHitR))
                {
                    if (_scrollRow < MaxScrollRow) { _scrollRow++; Game2DSfx.Play("ui_click"); return true; }
                    return dirty;
                }
                if (In(local, ScrollTrackHitR))
                {
                    _draggingScroll = true;
                    int target = ScrollRowFromY(local.y);
                    if (target != _scrollRow) { _scrollRow = target; Game2DSfx.Play("ui_click"); }
                    return true;
                }
            }
            if (hPrim)
            {
                TriggerPrimaryFromGrid();
                return true;
            }
            if (hCard >= 0 && hCard < _filtered.Count)
            {
                float now = Time.unscaledTime;
                bool wasSel = hCard == _sel;
                bool isDbl = hCard == _lastClickIdx && (now - _lastClickTime) <= DoubleClickSec;
                _sel = hCard;
                _lastClickIdx = hCard;
                _lastClickTime = now;

                if (_mode == Mode.RestUpgrade && wasSel)
                {
                    Game2DSfx.Play("ui_click");
                    EnterUpgradePreview();
                    return true;
                }
                if (isDbl && (_mode == Mode.ShopRemove || _mode == Mode.RestRemove || _mode == Mode.EventRemove))
                {
                    _lastClickIdx = -1;
                    TriggerPrimaryFromGrid();
                    return true;
                }
                Game2DSfx.Play("ui_click");
                return true;
            }

            _lastClickIdx = -1;
            return dirty;
        }

        private bool PointerPreview(Vector2 local, bool click, bool dirty)
        {
            bool hEsc = In(local, _escRect);
            if (hEsc != _hoverEsc) { if (hEsc) Game2DSfx.Play("ui_hover", 0.7f); _hoverEsc = hEsc; dirty = true; }

            bool hBack = In(local, PreviewBackBtnR);
            if (hBack != _hoverPreviewBack) { if (hBack) Game2DSfx.Play("ui_hover", 0.7f); _hoverPreviewBack = hBack; dirty = true; }

            bool hConf = In(local, PreviewConfirmBtnR);
            if (hConf != _hoverPrimary) { if (hConf) Game2DSfx.Play("ui_hover", 0.7f); _hoverPrimary = hConf; dirty = true; }

            if (!click) return dirty;

            if (hEsc || hBack)
            {
                Game2DSfx.Play("ui_click");
                ExitUpgradePreview();
                return true;
            }
            if (hConf)
            {
                TriggerUpgradeConfirm();
                return true;
            }
            return dirty;
        }

        public bool Keys()
        {
            // 1) 山札除去 / カード強化 儀式のフレーム進行 & スキップ
            if (CeremonyActive)
            {
                bool skipKey = KeyDown(KeyCode.Return) || KeyDown(KeyCode.KeypadEnter)
                            || KeyDown(KeyCode.Space) || KeyDown(KeyCode.Escape);
                if (KeyDown(KeyCode.Space)) GameManager.ScreenUsedSpaceFrame = Time.frameCount;
                if (skipKey && CanSkipCeremony())
                {
                    SkipAndCompleteCeremony();
                    return true;
                }
                float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.05f);
                StepActiveCeremony(dt, playSfx: true);
                return true;
            }

            bool animDirty = false;
            if (_backdropName == "rest_bg")
            {
                int tick = Mathf.FloorToInt(Time.unscaledTime * 25f);
                if (tick != _animTickSeen) { _animTickSeen = tick; animDirty = true; }
            }

            if (_previewingUpgrade)
            {
                if (KeyDown(KeyCode.Escape) || KeyDown(KeyCode.Backspace))
                {
                    Game2DSfx.Play("ui_click");
                    ExitUpgradePreview();
                    return true;
                }
                if (KeyDown(KeyCode.Return) || KeyDown(KeyCode.KeypadEnter))
                {
                    TriggerUpgradeConfirm();
                    return true;
                }
                return animDirty;
            }

            if (KeyDown(KeyCode.Escape))
            {
                TriggerBack();
                return true;
            }

            // タブ切替 (Tab / 1-4)
            if (KeyDown(KeyCode.Tab))
            {
                bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                Game2DSfx.Play("ui_tab");
                SetKindTab((_kindTab + (shift ? 3 : 1)) % 4);
                return true;
            }
            if (KeyDown(KeyCode.Alpha1)) { Game2DSfx.Play("ui_tab"); SetKindTab(0); return true; }
            if (KeyDown(KeyCode.Alpha2)) { Game2DSfx.Play("ui_tab"); SetKindTab(1); return true; }
            if (KeyDown(KeyCode.Alpha3)) { Game2DSfx.Play("ui_tab"); SetKindTab(2); return true; }
            if (KeyDown(KeyCode.Alpha4)) { Game2DSfx.Play("ui_tab"); SetKindTab(3); return true; }

            if (_filtered.Count == 0) return animDirty;

            int next = _sel;
            if (KeyDown(KeyCode.LeftArrow) || KeyDown(KeyCode.A)) next = Mathf.Max(0, _sel - 1);
            else if (KeyDown(KeyCode.RightArrow) || KeyDown(KeyCode.D)) next = Mathf.Min(_filtered.Count - 1, _sel + 1);
            else if (KeyDown(KeyCode.UpArrow) || KeyDown(KeyCode.W)) next = Mathf.Max(0, _sel - Cols);
            else if (KeyDown(KeyCode.DownArrow) || KeyDown(KeyCode.S)) next = Mathf.Min(_filtered.Count - 1, _sel + Cols);
            else if (KeyDown(KeyCode.PageUp)) next = Mathf.Max(0, _sel - PageSize);
            else if (KeyDown(KeyCode.PageDown)) next = Mathf.Min(_filtered.Count - 1, _sel + PageSize);
            else if (KeyDown(KeyCode.Home)) next = 0;
            else if (KeyDown(KeyCode.End)) next = _filtered.Count - 1;

            if (next != _sel)
            {
                _sel = next;
                ClampScroll(ensureSelVisible: true);
                Game2DSfx.Play("ui_hover", 0.6f);
                return true;
            }

            if (KeyDown(KeyCode.Return) || KeyDown(KeyCode.KeypadEnter))
            {
                TriggerPrimaryFromGrid();
                return true;
            }
            return animDirty;
        }

        private void TriggerBack()
        {
            Game2DSfx.Play("ui_close");
            onBack?.Invoke();
        }

        private void TriggerPrimaryFromGrid()
        {
            var g = SelectedGroup;
            if (g == null) return;
            if (_mode == Mode.RestUpgrade)
            {
                Game2DSfx.Play("ui_click");
                EnterUpgradePreview();
            }
            else if (_mode == Mode.ShopRemove || _mode == Mode.RestRemove || _mode == Mode.EventRemove)
            {
                bool allowed = g.canRemove && (_mode != Mode.ShopRemove || _coins >= _cost);
                if (!allowed || InstantConfirmForTests)
                {
                    onRemove?.Invoke(g.firstDeckIndex, g.id);
                    return;
                }
                BeginRemoveCeremony(g, playSfx: true);
            }
        }

        private void TriggerUpgradeConfirm()
        {
            var g = SelectedGroup;
            if (g == null || _mode != Mode.RestUpgrade) return;
            if (_materials < _cost || g.upgradedDef == null || InstantConfirmForTests)
            {
                onUpgrade?.Invoke(g.firstDeckIndex, g.id);
                return;
            }
            BeginUpgradeCeremony(g, playSfx: true);
        }

        // =====================================================================
        //  儀式 3 (山札除去: 斜め裁断 + 2×2 Bayer 焚き火焼却) & 儀式 4 (カード強化融合)
        // =====================================================================

        private bool CanSkipCeremony()
            => (_removeCeremony.Active && _removeCeremony.CanSkip) || (_upgradeCeremony.Active && _upgradeCeremony.CanSkip);

        /// <summary>EditMode テスト・フレーム更新兼用: 儀式を dt 秒進め、完了したらコールバックを発火する。</summary>
        public bool StepActiveCeremony(float dt, bool playSfx = true)
        {
            if (_removeCeremony.Active)
            {
                _removeCeremony.Elapsed += Mathf.Clamp(dt, 0f, 0.05f);
                if (playSfx)
                {
                    if (!_removeCeremony.SlashSfx && _removeCeremony.Elapsed >= RemoveCeremonyState.SlashStart)
                    {
                        _removeCeremony.SlashSfx = true;
                        Game2DSfx.Play("slash_swing", 0.85f, 1.15f);
                        Game2DSfx.Play("hit_slash", 0.75f, 1.05f);
                    }
                    if (!_removeCeremony.BurnSfx && _removeCeremony.Elapsed >= RemoveCeremonyState.BurnStart)
                    {
                        _removeCeremony.BurnSfx = true;
                        Game2DSfx.Play("flare_launch", 0.55f, 1.15f);
                    }
                }
                if (_removeCeremony.Elapsed >= RemoveCeremonyState.TotalDuration)
                {
                    FinishRemoveCeremony();
                    return true;
                }
                return false;
            }
            if (_upgradeCeremony.Active)
            {
                _upgradeCeremony.Elapsed += Mathf.Clamp(dt, 0f, 0.05f);
                if (playSfx)
                {
                    if (!_upgradeCeremony.FuseSfx && _upgradeCeremony.Elapsed >= UpgradeCeremonyState.FuseTime)
                    {
                        _upgradeCeremony.FuseSfx = true;
                        Game2DSfx.Play("charge_shield_crit", 0.85f, 1.15f);
                    }
                    if (!_upgradeCeremony.SheenSfx && _upgradeCeremony.Elapsed >= UpgradeCeremonyState.FuseTime + 0.18f)
                    {
                        _upgradeCeremony.SheenSfx = true;
                        Game2DSfx.Play("decide", 0.68f, 1.22f);
                    }
                }
                if (_upgradeCeremony.Elapsed >= UpgradeCeremonyState.TotalDuration)
                {
                    FinishUpgradeCeremony();
                    return true;
                }
                return false;
            }
            return false;
        }

        private void SkipAndCompleteCeremony()
        {
            if (_removeCeremony.Active) FinishRemoveCeremony();
            else if (_upgradeCeremony.Active) FinishUpgradeCeremony();
        }

        private void FinishRemoveCeremony()
        {
            int idx = _removeCeremony.DeckIndex;
            string cid = _removeCeremony.CardId;
            _removeCeremony.Reset();
            onRemove?.Invoke(idx, cid);
        }

        private void FinishUpgradeCeremony()
        {
            int idx = _upgradeCeremony.DeckIndex;
            string cid = _upgradeCeremony.CardId;
            _upgradeCeremony.Reset();
            onUpgrade?.Invoke(idx, cid);
        }

        private void BeginRemoveCeremony(CardGroup g, bool playSfx)
        {
            if (g == null) return;
            RectInt srcR = default;
            for (int i = 0; i < _cardHitRects.Count; i++)
                if (_cardHitRects[i].filtIdx == _sel) { srcR = _cardHitRects[i].rect; break; }
            if (srcR.width <= 0)
            {
                int localIdx = Mathf.Clamp(_sel - _scrollRow * Cols, 0, PageSize - 1);
                int col = localIdx % Cols, row = localIdx / Cols;
                srcR = new RectInt(GridX0 + col * (BattleLcdLayout.CardW + GapX), GridY0 + row * (BattleLcdLayout.CardH + GapY), BattleLcdLayout.CardW, BattleLcdLayout.CardH);
            }

            if (_removeCeremony.CardBuf == null || _removeCeremony.CardBuf.w != BattleLcdLayout.CardW || _removeCeremony.CardBuf.h != BattleLcdLayout.CardH)
                _removeCeremony.CardBuf = new KitPix(BattleLcdLayout.CardW, BattleLcdLayout.CardH);
            else
                _removeCeremony.CardBuf.Clear();

            bool up = g.def != null && g.def.upgraded;
            BattleCardVisual.DrawUnwiredCard(
                _removeCeremony.CardBuf, 0, 0, g.def,
                isFocus: false,
                castDropShadow: false,
                outerHighlight: null,
                nameColOverride: up ? BattleCardVisual.UpGreen : (Color32?)null,
                condColOverride: IsCondChangedFromBase(g.def) ? BattleCardVisual.UpGreenHi : (Color32?)null,
                chargeColOverride: IsChargeCostChangedFromBase(g.def) ? BattleCardVisual.UpGreenHi : (Color32?)null,
                fallbackName: g.displayName);

            _removeCeremony.DeckIndex = g.firstDeckIndex;
            _removeCeremony.CardId = g.id;
            _removeCeremony.DisplayName = g.displayName;
            _removeCeremony.Def = g.def;
            _removeCeremony.SrcRect = srcR;
            _removeCeremony.Elapsed = 0f;
            _removeCeremony.SlashSfx = false;
            _removeCeremony.BurnSfx = false;
            _removeCeremony.Active = true;
            if (playSfx) Game2DSfx.Play("ui_click", 0.9f, 1.08f);
        }

        private void BeginUpgradeCeremony(CardGroup g, bool playSfx)
        {
            if (g == null || g.upgradedDef == null) return;
            int ow = BattleLcdLayout.CardW + OffPad * 2;
            int oh = BattleLcdLayout.CardH + OffPad * 2;
            if (_upgradeCeremony.BeforeBuf == null || _upgradeCeremony.BeforeBuf.w != ow || _upgradeCeremony.BeforeBuf.h != oh)
                _upgradeCeremony.BeforeBuf = new KitPix(ow, oh);
            else _upgradeCeremony.BeforeBuf.Clear();
            if (_upgradeCeremony.AfterBuf == null || _upgradeCeremony.AfterBuf.w != ow || _upgradeCeremony.AfterBuf.h != oh)
                _upgradeCeremony.AfterBuf = new KitPix(ow, oh);
            else _upgradeCeremony.AfterBuf.Clear();

            BattleCardVisual.DrawUnwiredCard(
                _upgradeCeremony.BeforeBuf, OffPad, OffPad, g.def,
                isFocus: false, castDropShadow: false, outerHighlight: null,
                nameColOverride: null, condColOverride: null, chargeColOverride: null,
                fallbackName: g.displayName);

            bool condChanged = g.def != null && g.upgradedDef != null && g.def.cond != g.upgradedDef.cond;
            bool chgChanged = g.def != null && g.upgradedDef != null && g.def.chargeCost != g.upgradedDef.chargeCost;
            BattleCardVisual.DrawUnwiredCard(
                _upgradeCeremony.AfterBuf, OffPad, OffPad, g.upgradedDef,
                isFocus: false, castDropShadow: false,
                outerHighlight: BattleCardVisual.UpGreen,
                nameColOverride: BattleCardVisual.UpGreen,
                condColOverride: condChanged ? BattleCardVisual.UpGreenHi : (Color32?)null,
                chargeColOverride: chgChanged ? BattleCardVisual.UpGreenHi : (Color32?)null,
                fallbackName: g.displayName + TerminalIds.UpgradeMark);

            string beforeDesc = g.def != null ? (g.def.description ?? "") : "";
            string afterDesc = g.upgradedDef != null ? (g.upgradedDef.description ?? "") : "";

            _upgradeCeremony.DeckIndex = g.firstDeckIndex;
            _upgradeCeremony.CardId = g.id;
            _upgradeCeremony.DisplayName = g.displayName;
            _upgradeCeremony.BeforeDef = g.def;
            _upgradeCeremony.AfterDef = g.upgradedDef;
            _upgradeCeremony.BeforeDesc = beforeDesc;
            _upgradeCeremony.AfterDesc = afterDesc;
            _upgradeCeremony.DeltaMask = BuildUpgradeHighlightMask(beforeDesc, afterDesc);
            _upgradeCeremony.MaterialsBefore = _materials;
            _upgradeCeremony.Cost = _cost;
            _upgradeCeremony.Elapsed = 0f;
            _upgradeCeremony.FuseSfx = false;
            _upgradeCeremony.SheenSfx = false;
            _upgradeCeremony.Active = true;
            if (playSfx) Game2DSfx.Play("ui_click", 0.9f, 1.12f);
        }

        private void DrawRemoveCeremonyOverlay(KitPix p)
        {
            var fx = _removeCeremony;
            if (!fx.Active || fx.CardBuf == null) return;

            const int Cx = 240, Cy = 126;
            const int Cw = BattleLcdLayout.CardW * 2; // 144
            const int Ch = BattleLcdLayout.CardH * 2; // 136
            float el = fx.Elapsed;

            // 背景暗転 + 元スロット隠し
            float dimS = Mathf.Clamp01(el / 0.20f) * 0.72f;
            if (el > RemoveCeremonyState.TotalDuration - 0.16f)
                dimS *= Mathf.Clamp01((RemoveCeremonyState.TotalDuration - el) / 0.16f);
            Game2DRestFx.DimScreenBands(p, dimS, dimS, dimS, 0, H);
            p.Rect(fx.SrcRect.x - 2, fx.SrcRect.y - 4, fx.SrcRect.width + 8, fx.SrcRect.height + 6, Game2DRestFx.Edge);

            if (el < RemoveCeremonyState.LiftEnd)
            {
                // 1× → 2× (72×68 → 144×136) 中央へ浮上拡大
                float u = Mathf.Clamp01(el / RemoveCeremonyState.LiftEnd);
                float ease = 1f - (1f - u) * (1f - u);
                int curW = Mathf.RoundToInt(BattleLcdLayout.CardW + BattleLcdLayout.CardW * ease);
                int curH = Mathf.RoundToInt(BattleLcdLayout.CardH + BattleLcdLayout.CardH * ease);
                int srcCx = fx.SrcRect.x + fx.SrcRect.width / 2;
                int srcCy = fx.SrcRect.y + fx.SrcRect.height / 2;
                int curCx = Mathf.RoundToInt(Mathf.Lerp(srcCx, Cx, ease));
                int curCy = Mathf.RoundToInt(Mathf.Lerp(srcCy, Cy, ease));
                int ox = curCx - curW / 2, oy = curCy - curH / 2;
                p.Rect(ox - 2, oy - 2, curW + 4, curH + 4, Game2DRestFx.Edge);
                BlitNearest(fx.CardBuf, p, ox, oy, curW, curH);
                return;
            }

            // 2× カード (144×136) 斜め裁断 + 2 分割ドリフト + 厳密 2×2 Bayer 焚き火焼却
            int dtSlash = Mathf.FloorToInt((el - RemoveCeremonyState.SlashStart) * 25f);
            int shX = dtSlash == 1 ? -2 : (dtSlash == 2 ? 2 : 0);
            int shY = dtSlash == 1 ? 1 : (dtSlash == 2 ? -1 : 0);

            float burnProg = el >= RemoveCeremonyState.BurnStart
                ? Mathf.Clamp01((el - RemoveCeremonyState.BurnStart) / (RemoveCeremonyState.BurnEnd - RemoveCeremonyState.BurnStart))
                : 0f;
            float splitSep = el >= RemoveCeremonyState.BurnStart
                ? Mathf.Min(9f, (el - RemoveCeremonyState.BurnStart) * 18.75f)
                : 0f;

            int ox0 = Cx - Cw / 2 + shX;
            int oy0 = Cy - Ch / 2 + shY;
            var charCol = new Color32(46, 22, 20, 255);
            var emberCol = new Color32(238, 92, 32, 255);

            if (burnProg < 0.99f)
            {
                int srcW = fx.CardBuf.w, srcH = fx.CardBuf.h;
                int dxNeg = -Mathf.RoundToInt(splitSep * 0.76f);
                int dyNeg = -Mathf.RoundToInt(splitSep * 0.65f) - Mathf.RoundToInt(burnProg * 5f);
                int dxPos = Mathf.RoundToInt(splitSep * 0.76f);
                int dyPos = Mathf.RoundToInt(splitSep * 0.65f) + Mathf.RoundToInt(burnProg * 3f);
                float front = burnProg * 108f;
                bool cutFlash = el >= RemoveCeremonyState.SlashStart && el < RemoveCeremonyState.BurnStart + 0.08f;

                for (int by = 0; by < Ch; by += 2)
                {
                    int sy = by >> 1;
                    int sRow = (srcH - 1 - sy) * srcW;
                    int bRow = (sy & 3) * 4;
                    float cy2 = by + 1f;
                    float yTerm = (cy2 - Ch * 0.5f) * 0.65f;
                    for (int bx = 0; bx < Cw; bx += 2)
                    {
                        int sx = bx >> 1;
                        var sc = fx.CardBuf.px[sRow + sx];
                        if (sc.a < 128) continue;

                        float cx2 = bx + 1f;
                        float signedD = (cx2 - Cw * 0.5f) * 0.76f + yTerm;
                        float absD = Mathf.Abs(signedD);
                        int dstX = ((ox0 + bx + (signedD < 0f ? dxNeg : dxPos)) >> 1) << 1;
                        int dstY = ((oy0 + by + (signedD < 0f ? dyNeg : dyPos)) >> 1) << 1;

                        Color32 outCol;
                        if (burnProg > 0f)
                        {
                            float wave = Mathf.Sin(cx2 * 0.14f + cy2 * 0.11f) * 5f + Mathf.Cos((cx2 - cy2) * 0.09f) * 4f;
                            float margin = (absD + wave) - front;
                            float bThr = (Game2DRestFx.Bayer4[bRow + (sx & 3)] - 7.5f) * 0.75f;
                            if (margin < -6.0f + bThr) continue;
                            if (margin < -1.5f + bThr) outCol = charCol;
                            else if (margin < 2.2f + bThr) outCol = emberCol;
                            else if (margin < 4.5f + bThr) outCol = ((sx + sy) & 1) != 0 ? Game2DRestFx.Gold2 : Game2DRestFx.WhiteGold;
                            else outCol = (cutFlash && absD < 2.6f) ? Game2DRestFx.WhiteGold : new Color32(sc.r, sc.g, sc.b, 255);
                        }
                        else
                        {
                            outCol = (cutFlash && absD < 2.6f) ? Game2DRestFx.WhiteGold : new Color32(sc.r, sc.g, sc.b, 255);
                        }

                        if (dstY >= TopBarH + 2 && dstY + 1 < H)
                            Game2DRestFx.Put2x(p, dstX >> 1, dstY >> 1, outCol);
                    }
                }
            }

            // 斜め鋼白フラッシュ一閃 (SlashStart .. +0.22s・カード中心 (Cx, Cy) 基準・ヘッダ帯へはみ出さない)
            if (dtSlash >= 0 && dtSlash <= 5)
            {
                float uSl = dtSlash / 5f;
                for (int step = -84; step <= 84; step += 2)
                {
                    float uP = (step + 84f) / 168f;
                    if (Mathf.Abs(uP - uSl) > 0.30f && dtSlash < 3) continue;
                    int sx = Mathf.RoundToInt(Cx - step * 0.84f);
                    int sy = Mathf.RoundToInt(Cy + step * 0.80f);
                    if (sy < TopBarH + 4 || sy >= H - 4) continue;
                    if (dtSlash <= 2)
                    {
                        Game2DRestFx.Put2x(p, sx >> 1, sy >> 1, Game2DRestFx.WhiteGold);
                        Game2DRestFx.Put2x(p, (sx + 2) >> 1, sy >> 1, Game2DRestFx.Gold2);
                    }
                    else
                    {
                        Game2DRestFx.Put2x(p, sx >> 1, sy >> 1, (step & 2) != 0 ? Game2DRestFx.Gold2 : Game2DRestFx.IronSpec);
                    }
                }
            }

            // 厳密 2×2 上昇火の粉 (34 粒)
            if (el >= RemoveCeremonyState.BurnStart)
            {
                int dtB = Mathf.FloorToInt((el - RemoveCeremonyState.BurnStart) * 25f);
                var ashCol = new Color32(126, 42, 24, 255);
                for (int idx = 0; idx < 34; idx++)
                {
                    int startOff = idx % 8;
                    if (dtB < startOff || dtB > 34) continue;
                    int age = dtB - startOff;
                    int ex0 = (idx * 19 + 7) % 130 - 65;
                    int ey0 = (idx * 23 + 11) % 116 - 58;
                    float spd = 0.8f + (idx % 5) * 0.25f;
                    int ex = Mathf.RoundToInt(Cx + ex0 + Mathf.Sin(age * 0.35f + idx) * 4f);
                    int ey = Mathf.RoundToInt(Cy + ey0 - age * spd * 2.2f);
                    if (ey < 20 || ey > 255) continue;
                    Color32 ec = age < 4 ? Game2DRestFx.WhiteGold : (age < 10 ? Game2DRestFx.Gold2 : (age < 18 ? emberCol : ashCol));
                    Game2DRestFx.Put2x(p, ex >> 1, ey >> 1, ec);
                }
            }

            // 焼却完了キャプション `山札から除去`
            if (el >= RemoveCeremonyState.BurnEnd - 0.08f)
            {
                const int bw = 84, bh = 18;
                int bx = Cx - bw / 2, by = Cy - bh / 2;
                p.Rect(bx - 1, by - 1, bw + 2, bh + 2, Game2DRestFx.Edge);
                p.Rect(bx, by, bw, bh, new Color32(42, 20, 20, 255));
                Frame1(p, bx, by, bw, bh, Game2DRestFx.CopHi);
                var dst = new Game2DGaugeArt.PixTarget(p);
                dst.TextC("山札から除去", Cx, by + 3, Game2DRestFx.WhiteGold);
            }
        }

        private void DrawUpgradeCeremonyBackdropHeader(KitPix p)
        {
            var fx = _upgradeCeremony;
            RectAlpha(p, 0, 0, W, TopBarH, TopBarBg, 0.86f);
            p.Rect(0, TopBarH, W, 1, Game2DKit.K5bGoldDim);
            RectAlpha(p, 0, TopBarH + 1, W, 2, ShadowCol, 0.55f);

            int tx = 12;
            tx += DrawTextShadow(p, "強化するカードを選ぶ", tx, 9, Game2DKit.Ivory);
            tx += Game2DJpFont.Draw(p, " — ", tx, 9, Game2DKit.K5bGoldMid);
            DrawTextShadow(p, "素材 " + fx.Cost, tx, 9, Game2DKit.Gold);

            _escRect = DrawEscButton(p, 468, 5, 19, KeyGlyph.Esc + " 戻る", false);

            bool fused = fx.Elapsed >= UpgradeCeremonyState.FuseTime;
            int afterMats = Mathf.Max(0, fx.MaterialsBefore - fx.Cost);
            if (fused)
            {
                string s = "所持素材 " + afterMats;
                int sw = Game2DJpFont.Width(s);
                DrawTextShadow(p, s, _escRect.x - 16 - sw, 9, Game2DRestFx.Gold2);
            }
            else
            {
                string mPrefix = "所持素材 ";
                string mCur = fx.MaterialsBefore.ToString();
                string mArrow = " → ";
                string mAfter = afterMats.ToString();
                int matTotalW = Game2DJpFont.Width(mPrefix) + Game2DJpFont.Width(mCur) + Game2DJpFont.Width(mArrow) + Game2DJpFont.Width(mAfter);
                int mx = _escRect.x - 16 - matTotalW;
                mx += Game2DJpFont.Draw(p, mPrefix, mx, 9, Game2DKit.Dim);
                mx += Game2DJpFont.Draw(p, mCur, mx, 9, Game2DKit.Ink);
                mx += Game2DJpFont.Draw(p, mArrow, mx, 9, Game2DKit.Faint);
                DrawTextShadow(p, mAfter, mx, 9, Game2DKit.Amber);
            }
        }

        private void DrawUpgradeCeremonyOverlay(KitPix p)
        {
            var fx = _upgradeCeremony;
            if (!fx.Active || fx.BeforeBuf == null || fx.AfterBuf == null) return;

            const int Cx = 240, Cy = 114;
            const int ScW = BattleLcdLayout.CardW * 2; // 144
            const int ScH = BattleLcdLayout.CardH * 2; // 136
            const int CardY = 46;
            const int LeftX = 64, RightX = 272;
            const int CenterCardX = Cx - ScW / 2; // 168
            float el = fx.Elapsed;

            if (el < UpgradeCeremonyState.FuseTime)
            {
                // 収束フェーズ (64 & 272 → 中央 168)
                float u = Mathf.Clamp01(el / UpgradeCeremonyState.FuseTime);
                float ease = u * u;
                int lx = Mathf.RoundToInt(Mathf.Lerp(LeftX, CenterCardX, ease));
                int rx = Mathf.RoundToInt(Mathf.Lerp(RightX, CenterCardX, ease));

                // 渦巻き収束する 2×2 翡翠スパーク 10 粒
                for (int k = 0; k < 10; k++)
                {
                    float ang = k * (Mathf.PI * 2f / 10f) + u * 1.4f;
                    float rad = (1f - u) * 76f;
                    int sx = Mathf.RoundToInt(Cx + Mathf.Cos(ang) * rad);
                    int sy = Mathf.RoundToInt(Cy + Mathf.Sin(ang) * rad * 0.7f);
                    Game2DRestFx.Put2x(p, sx >> 1, sy >> 1, (k & 1) != 0 ? Game2DRestFx.EmerSpec : Game2DRestFx.EmerHi);
                }

                BlitScaled2x(fx.BeforeBuf, p, lx - OffPad * 2, CardY - OffPad * 2);
                BlitScaled2x(fx.AfterBuf, p, rx - OffPad * 2, CardY - OffPad * 2);

                if (u > 0.65f)
                {
                    Color32 seamCol = u > 0.85f ? Game2DRestFx.EmerSpec : Game2DRestFx.EmerHi;
                    for (int dy = -66; dy <= 66; dy += 2)
                        Game2DRestFx.Put2x(p, Cx >> 1, (Cy + dy) >> 1, seamCol);
                }
                return;
            }

            // 融合・翡翠刻印フェーズ
            int dt = Mathf.FloorToInt((el - UpgradeCeremonyState.FuseTime) * 25f);
            int shX = dt == 0 ? -2 : (dt == 1 ? 2 : 0);
            int shY = dt == 0 ? 2 : (dt == 1 ? 0 : 0);

            // 厳密 2×2 翡翠バックライトハロー
            float glowA = Mathf.Max(0.14f, 0.45f * Mathf.Exp(-dt * 0.08f));
            int bcx = Cx >> 1, bcy = Cy >> 1;
            for (int ry = -42; ry <= 42; ry++)
                for (int rx = -46; rx <= 46; rx++)
                {
                    float d = Mathf.Sqrt((rx / 46f) * (rx / 46f) + (ry / 42f) * (ry / 42f));
                    if (d < 1f) Game2DRestFx.Blend2x(p, bcx + rx, bcy + ry, Game2DRestFx.EmerHi, (1f - d) * glowA);
                }

            int ox = CenterCardX + shX;
            int oy = CardY + shY;
            DrawEmeraldAura(p, ox, oy, ScW, ScH);
            BlitScaled2x(fx.AfterBuf, p, ox - OffPad * 2, oy - OffPad * 2);

            // 融合瞬間ホワイト-翡翠フラッシュ (dt <= 3・カード意匠を残す抑制アルファ)
            if (dt <= 3)
                RectAlpha(p, ox + 2, oy + 2, ScW - 4, ScH - 4, Game2DRestFx.EmerSpec, (4 - dt) * 0.13f);

            // 厳密 2×2 菱形翡翠ルーン衝撃波 (y >= 30 クランプ・1×1 混在ゼロ・ヘッダ/完了印と非干渉)
            if (dt <= 8)
            {
                int radB = 10 + dt * 5;
                Color32 rc = dt <= 2 ? Game2DRestFx.EmerSpec : (dt <= 5 ? Game2DRestFx.EmerHi : Game2DRestFx.EmerMid);
                for (int a = -radB; a <= radB; a++)
                {
                    int b = radB - Mathf.Abs(a);
                    if (bcy + b < 114) Game2DRestFx.Put2x(p, bcx + a, bcy + b, rc);
                    if (bcy - b >= 16) Game2DRestFx.Put2x(p, bcx + a, bcy - b, rc);
                    if (dt <= 4 && b > 1)
                    {
                        if (bcy + b - 1 < 114) Game2DRestFx.Put2x(p, bcx + a, bcy + b - 1, Game2DRestFx.EmerSpec);
                        if (bcy - b + 1 >= 16) Game2DRestFx.Put2x(p, bcx + a, bcy - b + 1, Game2DRestFx.EmerSpec);
                    }
                }
            }

            // 2 段階ハードエッジ斜め翡翠白フォイル光沢掃引 (dt = 3..18)
            if (dt >= 3 && dt <= 18)
            {
                float su = (dt - 3) / 14f;
                float gxC = ox - 24f + su * (ScW + 48f);
                int[] offs = { -5, -4, -3, -2, -1, 2, 3 };
                float[] alphas = { 0.38f, 0.80f, 0.92f, 0.80f, 0.45f, 0.52f, 0.32f };
                for (int dy = 2; dy < ScH - 2; dy++)
                {
                    int slant = (dy / 2) * 2;
                    int cxG = (int)(gxC - slant);
                    for (int k = 0; k < offs.Length; k++)
                    {
                        int pxG = cxG + offs[k];
                        if (pxG >= ox + 2 && pxG < ox + ScW - 2)
                        {
                            Color32 cg = (k >= 1 && k <= 3) ? Game2DRestFx.EmerSpec : Game2DRestFx.EmerHi;
                            BlendPx(p, pxG, oy + dy, cg, alphas[k]);
                        }
                    }
                }
            }

            // 強化後効果箱スナップイン (dt >= 3)
            if (dt >= 3)
            {
                int efDy = Mathf.Max(0, (6 - dt) * 3);
                int effW = 160;
                var aLines = Game2DJpFont.Lines(fx.AfterDesc ?? "", effW - 10);
                bool centerEff = true;
                if (aLines.Count > 2)
                {
                    effW = 224;
                    centerEff = false;
                    aLines = Game2DJpFont.Lines(fx.AfterDesc ?? "", effW - 10);
                }
                int effH = aLines.Count >= 3 ? 38 : 30;
                int effLineStep = aLines.Count >= 3 ? 12 : 13;
                int effX = Cx - effW / 2;
                int effY = 188 + efDy;
                int aCnt = Mathf.Clamp(aLines.Count, 1, 3);
                int aStartY = effY + Mathf.Max(1, (effH - (aCnt * effLineStep - (effLineStep - Game2DJpFont.Cell))) / 2);

                RectAlpha(p, effX, effY, effW, effH, EffAfterBg, 0.92f);
                Frame1(p, effX, effY, effW, effH, dt <= 7 ? (dt <= 5 ? Game2DRestFx.EmerSpec : Game2DRestFx.EmerHi) : EffAfterRim);
                p.Rect(effX + 1, effY, effW - 2, 1, BattleCardVisual.UpGreen);
                DrawTermDeltaWrap(p, fx.AfterDesc ?? "", fx.DeltaMask, effX + 5, aStartY, effW - 10, 3, effLineStep, centerEff, Cx, null);
            }

            // 翡翠＆金 `強化完了` スタンプ (dt >= 7)
            if (dt >= 7)
            {
                const int bw = 68, bh = 17;
                int bx = Cx - bw / 2, by = 232;
                p.Rect(bx - 1, by - 1, bw + 2, bh + 2, Game2DRestFx.Edge);
                p.Rect(bx, by, bw, bh, Game2DRestFx.EmerDeep);
                Frame1(p, bx, by, bw, bh, Game2DRestFx.EmerHi);
                var dst = new Game2DGaugeArt.PixTarget(p);
                dst.TextC("強化完了", Cx, by + 3, Game2DRestFx.EmerSpec);
            }

            // 厳密 2×2 4 芒星きらめき (dt >= 2)
            if (dt >= 2)
            {
                float st = (dt - 2) * 0.04f;
                int[] sdx = { -86, 86, -90, 88, 0 };
                int[] sdy = { -64, -62, 58, 60, -76 };
                float[] sph = { 0f, 0.22f, 0.48f, 0.72f, 0.35f };
                for (int i = 0; i < 5; i++)
                {
                    float suS = (st * 2.5f + sph[i]) % 1f;
                    int sr = (suS > 0.15f && suS < 0.50f) ? 2 : 1;
                    Game2DRestFx.DrawStar2x(p, Cx + sdx[i], Cy + sdy[i], sr, Game2DRestFx.EmerHi);
                }
            }
        }

        private static void BlitNearest(KitPix src, KitPix dst, int ox, int oy, int tw, int th)
        {
            if (src == null || tw <= 0 || th <= 0) return;
            for (int j = 0; j < th; j++)
            {
                int sy = Mathf.Clamp(j * src.h / th, 0, src.h - 1);
                int sRow = (src.h - 1 - sy) * src.w;
                for (int i = 0; i < tw; i++)
                {
                    int sx = Mathf.Clamp(i * src.w / tw, 0, src.w - 1);
                    var c = src.px[sRow + sx];
                    if (c.a >= 128) dst.Set(ox + i, oy + j, new Color32(c.r, c.g, c.b, 255));
                }
            }
        }

        private int ScrollRowFromY(float ly)
        {
            int maxS = MaxScrollRow;
            if (maxS <= 0) return 0;
            float t = Mathf.Clamp01((ly - SbY) / Mathf.Max(1f, SbH - 1f));
            return Mathf.Clamp(Mathf.RoundToInt(t * maxS), 0, maxS);
        }

        // =====================================================================
        //  小物描画ヘルパ (モック 03 / 04 準拠)
        // =====================================================================

        private enum BtnStyle { Gold, Crimson, Emerald }

        private static int TextDy(int h) => (h - Game2DJpFont.Cell + 1) / 2;

        private static bool In(Vector2 pt, RectInt r)
            => r.width > 0 && r.height > 0 && pt.x >= r.x && pt.x < r.xMax && pt.y >= r.y && pt.y < r.yMax;

        private static void BlendPx(KitPix p, int x, int y, Color32 c, float a)
        {
            if (x < 0 || y < 0 || x >= p.w || y >= p.h || a <= 0.004f) return;
            int idx = (p.h - 1 - y) * p.w + x;
            var d = p.px[idx];
            p.px[idx] = new Color32(
                (byte)(d.r + (c.r - d.r) * a),
                (byte)(d.g + (c.g - d.g) * a),
                (byte)(d.b + (c.b - d.b) * a),
                255);
        }

        private static void RectAlpha(KitPix p, int x, int y, int rw, int rh, Color32 c, float a)
        {
            int x0 = Mathf.Max(0, x), y0 = Mathf.Max(0, y);
            int x1 = Mathf.Min(p.w, x + rw), y1 = Mathf.Min(p.h, y + rh);
            for (int yy = y0; yy < y1; yy++)
                for (int xx = x0; xx < x1; xx++)
                    BlendPx(p, xx, yy, c, a);
        }

        private static void Frame1(KitPix p, int x, int y, int rw, int rh, Color32 c)
        {
            if (rw <= 0 || rh <= 0) return;
            p.Rect(x, y, rw, 1, c);
            p.Rect(x, y + rh - 1, rw, 1, c);
            p.Rect(x, y, 1, rh, c);
            p.Rect(x + rw - 1, y, 1, rh, c);
        }

        private static int DrawTextShadow(KitPix p, string s, int x, int y, Color32 c)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            Game2DJpFont.Draw(p, s, x + 1, y + 1, Game2DKit.Dark);
            return Game2DJpFont.Draw(p, s, x, y, c);
        }

        private static RectInt DrawEscButton(KitPix p, int rightX, int y, int h, string label, bool hot)
        {
            int w = Game2DJpFont.Width(label) + 16;
            int x = rightX - w;
            p.SubPane(x, y, w, h, hot ? EscBgHot : EscBg, hot ? Game2DKit.K5bAmberHi : Game2DKit.K5bGoldMid);
            Game2DJpFont.Draw(p, label, x + 8, y + TextDy(h), hot ? Game2DKit.Ivory : Game2DKit.Ink);
            return new RectInt(x, y, w, h);
        }

        private static void DrawQtyBadge(KitPix p, int rightX, int topY, int count)
        {
            if (count <= 1) return;
            string lbl = "×" + count;
            int bw = Game2DJpFont.Width(lbl) + 6;
            const int bh = 12;
            int bx = rightX - bw;
            int by = topY;
            RectAlpha(p, bx + 1, by + bh, bw, 2, ShadowCol, 0.60f);
            p.Box(bx, by, bw, bh, QtyFill, BattleCardVisual.Edge);
            p.Rect(bx + 1, by + 1, bw - 2, 1, Game2DKit.K5bAmberHi);
            p.Rect(bx + 1, by + 1, 1, bh - 2, Game2DKit.K5bGoldHi);
            p.Rect(bx + 1, by + bh - 2, bw - 2, 1, BattleCardVisual.RareGoldDk);
            p.Rect(bx + bw - 2, by + 1, 1, bh - 2, BattleCardVisual.RareGoldMd);
            DrawTextShadow(p, lbl, bx + (bw - Game2DJpFont.Width(lbl)) / 2, by, BattleCardVisual.RareGoldGl);
        }

        private static void DrawChevron(KitPix p, int cx, int tipY, Color32 fill, Color32 hi)
        {
            for (int row = 0; row < 4; row++)
            {
                int hw = row;
                int y = tipY - row;
                p.Set(cx - hw - 1, y, BattleCardVisual.Edge);
                p.Set(cx + hw + 1, y, BattleCardVisual.Edge);
                if (row == 0) p.Set(cx, y + 1, BattleCardVisual.Edge);
                for (int dx = -hw; dx <= hw; dx++)
                    p.Set(cx + dx, y, row == 3 ? hi : fill);
            }
            for (int dx = -4; dx <= 4; dx++)
                p.Set(cx + dx, tipY - 4, BattleCardVisual.Edge);
        }

        private static void DrawStyledButton(KitPix p, RectInt r, string label, bool primary, bool hover, bool disabled, string rightVal, bool rightCoin, BtnStyle style)
        {
            Color32 ink;
            if (disabled)
            {
                p.DrawK5bFrame(r.x, r.y, r.width, r.height, Game2DKit.OffBody, Game2DKit.K5bGoldDim, shadow: true);
                ink = Game2DKit.Dim;
            }
            else if (primary)
            {
                Color32 body, rim, hiLine;
                if (style == BtnStyle.Crimson)
                {
                    body = hover ? new Color32(92, 36, 30, 255) : CrimsonBody;
                    rim = hover ? CrimsonHi : CrimsonRim;
                    hiLine = CrimsonHi;
                    ink = BattleCardVisual.Bone;
                }
                else if (style == BtnStyle.Emerald)
                {
                    body = hover ? new Color32(36, 74, 46, 255) : EmeraldBody;
                    rim = hover ? BattleCardVisual.UpGreenHi : EmeraldRim;
                    hiLine = BattleCardVisual.UpGreenHi;
                    ink = EmeraldInk;
                }
                else
                {
                    body = hover ? new Color32(72, 56, 26, 255) : Game2DKit.GoBody;
                    rim = Game2DKit.K5bAmberHi;
                    hiLine = BattleCardVisual.RareGoldGl;
                    ink = Game2DKit.Ivory;
                }
                p.DrawK5bFrame(r.x, r.y, r.width, r.height, body, rim, shadow: true);
                p.Rect(r.x + 5, r.y + 2, r.width - 10, 1, hiLine);
            }
            else
            {
                p.DrawK5bFrame(r.x, r.y, r.width, r.height, hover ? Game2DKit.GoBody : Game2DKit.Off,
                    hover ? Game2DKit.K5bAmberHi : Game2DKit.K5bGoldMid, shadow: true);
                ink = hover ? Game2DKit.Ivory : Game2DKit.Ink;
            }

            int ty = r.y + TextDy(r.height);
            bool useShadow = primary && !disabled;
            if (!string.IsNullOrEmpty(rightVal))
            {
                if (useShadow) DrawTextShadow(p, label, r.x + 10, ty, ink);
                else Game2DJpFont.Draw(p, label, r.x + 10, ty, ink);

                int vw = Game2DJpFont.Width(rightVal);
                int vx = r.x + r.width - 10 - vw;
                Color32 valCol = disabled ? Game2DKit.Dim : Game2DKit.Gold;
                if (useShadow) DrawTextShadow(p, rightVal, vx, ty, valCol);
                else Game2DJpFont.Draw(p, rightVal, vx, ty, valCol);

                if (rightCoin)
                {
                    var coin = Game2DKit.UiIcon("coin");
                    if (coin != null)
                        p.Sprite(coin, vx - coin.w - 2, r.y + (r.height - coin.h) / 2, coin.w, coin.h);
                }
            }
            else
            {
                int lx = r.x + (r.width - Game2DJpFont.Width(label)) / 2;
                if (useShadow) DrawTextShadow(p, label, lx, ty, ink);
                else Game2DJpFont.Draw(p, label, lx, ty, ink);
            }
        }

        private static void DrawCenteredHeaderWithLines(KitPix p, int cx, int y, string label, Color32 col, Color32 lineCol)
        {
            int lw = Game2DJpFont.Width(label);
            DrawTextShadow(p, label, cx - lw / 2, y, col);
            for (int dx = 0; dx < 18; dx++)
            {
                float a = 1f - dx / 18f;
                BlendPx(p, cx - lw / 2 - 6 - dx, y + 6, lineCol, a);
                BlendPx(p, cx + lw / 2 + 5 + dx, y + 6, lineCol, a);
            }
        }

        private static void DrawEmeraldAura(KitPix p, int x, int y, int rw, int rh)
        {
            DrawAuraRing(p, x, y, rw, rh, 5, 0.09f);
            DrawAuraRing(p, x, y, rw, rh, 3, 0.16f);
        }

        private static void DrawAuraRing(KitPix p, int x, int y, int rw, int rh, int rad, float alpha)
        {
            RectAlpha(p, x - rad + 2, y - rad, rw + (rad - 2) * 2, rh + rad * 2, BattleCardVisual.UpGreen, alpha);
            RectAlpha(p, x - rad, y - rad + 2, rw + rad * 2, rh + (rad - 2) * 2, BattleCardVisual.UpGreen, alpha);
        }

        private static void DrawUpgradeArrow(KitPix p, int cx, int cy)
        {
            for (int dy = -12; dy <= 12; dy++)
                for (int dx = -15; dx <= 15; dx++)
                {
                    float d = Mathf.Sqrt(dx * dx / 225f + dy * dy / 144f);
                    if (d < 1f) BlendPx(p, cx + dx, cy + dy, BattleCardVisual.UpGreen, 0.18f * (1f - d));
                }

            int ax0 = cx - UpgradeArrowRows[0].Length / 2;
            int ay0 = cy - UpgradeArrowRows.Length / 2;
            for (int r = 0; r < UpgradeArrowRows.Length; r++)
            {
                string row = UpgradeArrowRows[r];
                for (int i = 0; i < row.Length; i++)
                {
                    char ch = row[i];
                    if (ch == '.') continue;
                    Color32 col = ch == 'O' ? BattleCardVisual.Edge
                                : ch == 'A' ? BattleCardVisual.RareGoldMd
                                : ch == 'B' ? BattleCardVisual.RareGoldHi
                                : ch == 'H' ? BattleCardVisual.UpGreenHi
                                : ch == 'G' ? BattleCardVisual.UpGreen
                                : ArrowTipLt;
                    p.Set(ax0 + i, ay0 + r, col);
                }
            }
            p.Set(cx - 5, cy - 13, BattleCardVisual.RareGoldGl);
            p.Set(cx + 7, cy - 12, BattleCardVisual.UpGreenHi);
            p.Set(cx + 11, cy + 11, BattleCardVisual.UpGreen);
            p.Set(cx - 8, cy + 12, BattleCardVisual.RareGoldHi);
        }

        /// <summary>折り返しテキストを TermText 下線・ヒット収集＋強化後差分マスク付きで描画する。</summary>
        private static int DrawTermDeltaWrap(
            KitPix p,
            string text,
            bool[] deltaMask,
            int x,
            int y,
            int maxW,
            int maxLines,
            int lineStep,
            bool centerLines,
            int boxCenterX,
            List<TermText.Hit> termHits)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            var lines = Game2DJpFont.Lines(text, maxW);
            int n = Mathf.Min(lines.Count, maxLines);
            int searchPos = 0;

            for (int i = 0; i < n; i++)
            {
                string rawLine = lines[i];
                int srcOff = -1;
                if (!string.IsNullOrEmpty(rawLine))
                {
                    int idx = text.IndexOf(rawLine, searchPos, StringComparison.Ordinal);
                    if (idx >= 0) { srcOff = idx; searchPos = idx + rawLine.Length; }
                }

                bool clipped = i == n - 1 && lines.Count > maxLines;
                string drawLine = clipped ? Game2DJpFont.Clip(rawLine + "…", maxW) : rawLine;
                int lx = centerLines ? boxCenterX - Game2DJpFont.Width(drawLine) / 2 : x;
                int ly = y + i * lineStep;
                int maxMaskLen = clipped ? Mathf.Max(0, drawLine.Length - 1) : drawLine.Length;
                DrawTermDeltaLine(p, drawLine, deltaMask, srcOff, maxMaskLen, lx, ly, termHits);
            }
            return n;
        }

        private static void DrawTermDeltaLine(
            KitPix p,
            string line,
            bool[] deltaMask,
            int srcOff,
            int maxMaskLen,
            int x,
            int y,
            List<TermText.Hit> termHits)
        {
            int cx = x;
            int linePos = 0;
            foreach (var (seg, term) in KeywordGlossary.Spans(line))
            {
                if (term != null)
                {
                    int w = Game2DJpFont.Draw(p, seg, cx, y, TermText.Col);
                    TermText.DrawUnderline(p, cx, y, w);
                    termHits?.Add(new TermText.Hit { r = new RectInt(cx, y, w, Game2DJpFont.LineH), term = term });
                    cx += w;
                }
                else if (deltaMask == null || srcOff < 0)
                {
                    cx += Game2DJpFont.Draw(p, seg, cx, y, Game2DKit.Ink);
                }
                else
                {
                    int pos = 0;
                    while (pos < seg.Length)
                    {
                        bool isDelta = IsDeltaChar(deltaMask, srcOff, maxMaskLen, linePos + pos);
                        int end = pos + 1;
                        while (end < seg.Length && IsDeltaChar(deltaMask, srcOff, maxMaskLen, linePos + end) == isDelta)
                            end++;
                        string run = (pos == 0 && end == seg.Length) ? seg : seg.Substring(pos, end - pos);
                        if (isDelta) cx += DrawTextShadow(p, run, cx, y, BattleCardVisual.UpGreen);
                        else cx += Game2DJpFont.Draw(p, run, cx, y, Game2DKit.Ink);
                        pos = end;
                    }
                }
                linePos += seg.Length;
            }
        }

        private static bool IsDeltaChar(bool[] mask, int srcOff, int maxMaskLen, int lineIdx)
        {
            if (lineIdx >= maxMaskLen) return false;
            int gi = srcOff + lineIdx;
            return gi >= 0 && gi < mask.Length && mask[gi];
        }
    }
}
