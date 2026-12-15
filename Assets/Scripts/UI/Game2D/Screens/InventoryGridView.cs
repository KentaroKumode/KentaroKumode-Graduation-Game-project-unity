using System;
using System.Collections.Generic;
using GameLoop;
using UI.Game2D.Battle;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 持ち物の全画面バックパック風 UI (480×270・<see cref="ScreenDef.bare"/> + <see cref="IModalCanvas"/>)。
    /// Kenney <c>UI Pack - Pixel Adventure</c> を DICE BOUND の暗革・真鍮・濃革頁パレットへ色置換したモジュール部品
    /// (<c>Resources/Game2D/Gui/screens/inv_k_*.png.bytes</c>) で構成する (K2 改 × R1 濃革ダーク・上部持ち手なし)。
    /// <list type="bullet">
    /// <item>上蓋 (装備ライン): 武器 (32×32 + 名称・家系/段) ＋ 賽 (22×22 + 略称)</item>
    /// <item>本体下段: 秘宝 7 列×4 段 = 28 枠 (+ 超過時スクロールバー)</item>
    /// <item>右側外付けポケット (2 列): 上 = 消耗品 2×4 = 8 枠 (+ スクロール) / 下 = 小袋 (強化素材・大事な物) 2×2 = 4 枠</item>
    /// <item>右側詳細パネル (R1): [簡易 | 詳細] トグル (Tab / クリック・全画面共有・既定簡易) + 用語ホバー + 下部統一ボタン</item>
    /// <item>開閉演出: 初回オープン時のみ約 0.24 秒で本蓋＋サイド小蓋が展開 (任意入力で即スキップ・タブ復帰や使用時は再再生しない)</item>
    /// </list>
    /// </summary>
    public sealed class InventoryGridView : IModalCanvas
    {
        private enum Zone { Weapon = 0, Die = 1, Relic = 2, Consumable = 3, Pouch = 4 }

        private struct Entry
        {
            public Zone zone;
            public int index;
            public ItemCardInfo card;
        }

        private struct HitSlot
        {
            public int flatIndex;
            public RectInt rect;
        }

        private struct HitBtn
        {
            public string action;
            public string label;
            public bool primary;
            public RectInt rect;
        }

        // ── 状態 ──
        private ItemCardInfo _weapon;
        private ItemCardInfo _die;
        private readonly List<ItemCardInfo> _relics = new List<ItemCardInfo>();
        private readonly List<ItemCardInfo> _consumables = new List<ItemCardInfo>();
        private readonly List<ItemCardInfo> _pouch = new List<ItemCardInfo>();
        private readonly List<Entry> _entries = new List<Entry>();

        private int _focus = -1;
        private int _hover = -1;
        private int _hoverBtn = -1;
        private bool _hoverToggle;
        private bool _hoverHelp;
        private bool _preferFirst = true;

        private int _relicRowTop;
        private int _consRowTop;
        private int _pouchRowTop;

        private int _detailPage;
        private int _detailPages = 1;
        private string _detailCardKey;
        private bool _detailSimpleSnap;
        private readonly List<TermText.Hit> _terms = new List<TermText.Hit>(16);
        private string _termHover;
        private RectInt _termHoverAt;

        // 上部ステータス & 下部ボタン状態 (Game2DNavExtras から流し込む)
        private int _hp, _maxHp, _prov, _provCap = 10, _coins, _mats, _deckCount;
        private bool _readOnly;

        // 開閉アニメーション (0..1)
        private const float OpenAnimDur = 0.24f;
        private float _openT = 1f;
        private bool _animating;

        // 当たり判定キャッシュ (Draw で更新)
        private readonly List<HitSlot> _hitSlots = new List<HitSlot>(48);
        private readonly List<HitBtn> _hitBtns = new List<HitBtn>(4);
        private RectInt _toggleR, _toggleSimR, _toggleDetR, _folioBodyR, _relicAreaR, _consAreaR, _pouchAreaR, _helpR;

        /// <summary>手引きスポットライト用: [簡易|詳細] トグルの矩形。</summary>
        public RectInt? ToggleFocusRect => _toggleR.width > 0 ? (RectInt?)_toggleR : null;

        /// <summary>〈門〉② 秘宝奉納ハイブリッドモード（10 構成 ＋ B4 無枠ヘアライン儀式帯）の設定。</summary>
        public sealed class GateOfferConfig
        {
            public string title = "〈門〉 捧げる秘宝を選ぶ";
            public string backdrop = "bg_floor7";
            /// <summary>初期フォーカスしたい品キー（再選択時は現在の仮選択秘宝・未指定時は先頭の奉納可能秘宝）。</summary>
            public string initialFocusKey;
            /// <summary>Ultra 推奨秘宝キー（あれば左旅装袋上で控えめ枠案内を出す）。</summary>
            public string advisedKey;
            /// <summary>奉納可能なら ownedPassiveItems インデックス (&gt;= 0)、不可なら -1 を返す。</summary>
            public Func<ItemCardInfo, int> resolveOfferIndex;
            /// <summary>奉納可能な秘宝に対する決戦中の加護文言（GateBoons.DescribeRelicBoon 等）。</summary>
            public Func<ItemCardInfo, string> describeBoon;
            /// <summary>確定時（ownedPassiveItems インデックスを渡す）。</summary>
            public Action<int> onOffer;
            /// <summary>戻る時（仮選択を変えず工程 ② へ戻る）。</summary>
            public Action onCancel;
        }

        // ── 外部コールバック ──
        public System.Action onClose;
        public System.Action onFocusChanged;
        public System.Action<string> onButtonAction;
        public string emptyText = "何も持っていない。";

        /// <summary>テスト差し替え可能なキー入力取得（既定 Input.GetKeyDown）。</summary>
        public static Func<KeyCode, bool> KeyDown = Input.GetKeyDown;
        /// <summary>テスト差し替え可能なホイール取得（既定 Input.mouseScrollDelta.y）。</summary>
        public static Func<float> WheelDelta = () => Input.mouseScrollDelta.y;

        private GateOfferConfig _gateOffer;
        private RectInt _gateOfferBtnR;
        private RectInt _gateCancelBtnR;

        public bool IsGateOfferMode => _gateOffer != null;
        public RectInt GateOfferButtonRect => _gateOfferBtnR;
        public RectInt GateCancelButtonRect => _gateCancelBtnR;

        public ItemCardInfo Focused => _focus >= 0 && _focus < _entries.Count ? _entries[_focus].card : null;
        public int Count => _entries.Count;

        // ── レイアウト定数 (480×270・v11 K2 改 × R1 確定値) ──
        private const int BodyX = 12, BodyY = 40, BodyW = 196, BodyH = 206;
        private const int FlapX = BodyX - 3, FlapY = 30, FlapW = BodyW + 6;
        private const int StrapLeftX = BodyX + 3, StrapRightX = BodyX + BodyW - 11;
        private const int SideX = BodyX + BodyW - 4, SideW = 70;
        private const int ConsY = 40, ConsH = 122;
        private const int PouchY = 168, PouchH = 76;
        private const int RelicCols = 7, RelicVisRows = 4;
        private const int ConsCols = 2, ConsVisRows = 4;
        private const int PouchCols = 2, PouchVisRows = 2;
        private const int FolioX = 284, FolioY = 26, FolioW = 188, FolioH = 194;
        private const int BtnY = FolioY + FolioH + 8, BtnH = 20;

        // ── 色パレット (v11 準拠) ──
        private static readonly Color32 COut       = new Color32(14, 12, 16, 255);
        private static readonly Color32 CInk       = new Color32(238, 230, 210, 255);
        private static readonly Color32 CDim       = new Color32(184, 170, 144, 255);
        private static readonly Color32 CAmber     = new Color32(246, 206, 108, 255);
        private static readonly Color32 CFlav      = new Color32(156, 142, 118, 255);
        private static readonly Color32 CRule      = new Color32(78, 52, 34, 255);
        private static readonly Color32 CBrassMid  = new Color32(168, 126, 52, 255);
        private static readonly Color32 CBrassHi   = new Color32(236, 198, 102, 255);
        private static readonly Color32 CBrassSpec = new Color32(255, 244, 210, 255);
        private static readonly Color32 CBrassDk   = new Color32(90, 63, 28, 255);
        private static readonly Color32 CHp        = new Color32(242, 134, 134, 255);
        private static readonly Color32 CTopBar    = new Color32(18, 13, 12, 232);
        private static readonly Color32 CTopRule   = new Color32(112, 82, 44, 255);
        private static readonly Color32 CShadow    = new Color32(10, 6, 6, 140);
        private static readonly Color32 CStitch    = new Color32(128, 88, 56, 200);
        private static readonly Color32 CFlapSt    = new Color32(148, 106, 68, 210);
        private static readonly Color32 CScrollBg  = new Color32(26, 17, 13, 255);
        private static readonly Color32 CScrollTrk = new Color32(72, 50, 32, 180);
        private static readonly Color32 CTogBg     = new Color32(22, 16, 14, 255);
        private static readonly Color32 CTogOn     = new Color32(92, 60, 38, 255);
        private static readonly Color32 CRibbonOut = new Color32(115, 42, 45, 255);
        private static readonly Color32 CRibbonIn  = new Color32(150, 61, 61, 255);

        // ── #59 / #66 黒銀・白銀パレット（〈門〉秘宝奉納ハイブリッド 10 + B4 専用） ──
        private static readonly Color32 VInk       = new Color32(224, 228, 244, 255);
        private static readonly Color32 VDim       = new Color32(142, 148, 178, 255);
        private static readonly Color32 VFaint     = new Color32(104, 110, 140, 255);
        private static readonly Color32 VSel       = new Color32( 42,  44,  68, 255);
        private static readonly Color32 VSelBar    = new Color32(244, 246, 255, 255);
        private static readonly Color32 VGoldDim   = new Color32( 64,  68,  98, 255);
        private static readonly Color32 VGoldMid   = new Color32(124, 130, 166, 255);
        private static readonly Color32 VGoldHi    = new Color32(186, 194, 228, 255);
        private static readonly Color32 VAmberHi   = new Color32(236, 240, 255, 255);
        private static readonly Color32 VRim       = new Color32(  6,   6,  11, 255);
        private static readonly Color32 VBoonAcc   = new Color32(154, 226, 204, 255);
        private static readonly Color32 VHintCol   = new Color32(124, 130, 158, 255);
        private static readonly Color32 VAdviceCol = new Color32(118, 232, 255, 255);

        private static string _cachedGateBgKey;
        private static Color32[] _cachedGateBgPx;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _spritesLoaded = false;
            _cachedGateBgKey = null;
            _cachedGateBgPx = null;
            KeyDown = Input.GetKeyDown;
            WheelDelta = () => Input.mouseScrollDelta.y;
        }

        // ── スプライトキャッシュ ──
        private static KitSrc _sBody, _sFlap, _sPouch, _sFolio, _sMiniFlap, _sEar, _sRecess;
        private static KitSrc _sSlotEmp, _sSlotOcc, _sSlotDie, _sTag, _sBtn, _sBtnPri, _sEmblem;
        private static KitSrc _sStrapTop, _sStrapMid, _sStrapBot, _sStrapTopDk, _sBuckle;
        private static bool _spritesLoaded;

        private static void EnsureSprites()
        {
            if (_spritesLoaded) return;
            _spritesLoaded = true;
            _sBody       = Game2DKit.Art("inv_k_body");
            _sFlap       = Game2DKit.Art("inv_k_flap");
            _sPouch      = Game2DKit.Art("inv_k_pouch");
            _sFolio      = Game2DKit.Art("inv_k_folio");
            _sMiniFlap   = Game2DKit.Art("inv_k_mini_flap");
            _sEar        = Game2DKit.Art("inv_k_ear");
            _sRecess     = Game2DKit.Art("inv_k_recess");
            _sSlotEmp    = Game2DKit.Art("inv_k_slot_emp");
            _sSlotOcc    = Game2DKit.Art("inv_k_slot_occ");
            _sSlotDie    = Game2DKit.Art("inv_k_slot_die");
            _sTag        = Game2DKit.Art("inv_k_tag");
            _sBtn        = Game2DKit.Art("inv_k_btn");
            _sBtnPri     = Game2DKit.Art("inv_k_btn_pri");
            _sEmblem     = Game2DKit.Art("inv_k_emblem");
            _sStrapTop   = Game2DKit.Art("inv_k_strap_top");
            _sStrapMid   = Game2DKit.Art("inv_k_strap_mid");
            _sStrapBot   = Game2DKit.Art("inv_k_strap_bot");
            _sStrapTopDk = Game2DKit.Art("inv_k_strap_top_dk");
            _sBuckle     = Game2DKit.Art("inv_k_buckle");
        }

        // ── データ設定 ──

        /// <summary>〈門〉② 秘宝奉納ハイブリッドモードを設定する（null で通常モードへ戻す）。</summary>
        public void ConfigureGateOffer(GateOfferConfig cfg)
        {
            _gateOffer = cfg;
            if (cfg != null) onClose = cfg.onCancel;
        }

        public void ClearGateOffer() => _gateOffer = null;

        /// <summary>指定キーの品へフォーカスを移す（存在すれば true）。</summary>
        public bool FocusKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].card != null && _entries[i].card.key == key)
                {
                    SetFocus(i);
                    return true;
                }
            }
            return false;
        }

        /// <summary>現在フォーカス中の品が〈門〉へ奉納可能か判定し、可能なら ownedPassiveItems インデックスを返す。</summary>
        public bool CanOfferFocused(out int ownedIndex)
        {
            ownedIndex = -1;
            if (_gateOffer == null || _gateOffer.resolveOfferIndex == null) return false;
            var card = Focused;
            if (card == null) return false;
            int idx = _gateOffer.resolveOfferIndex(card);
            if (idx < 0) return false;
            ownedIndex = idx;
            return true;
        }

        /// <summary>〈門〉奉納モードの確定を実行する。奉納可能秘宝なら onOffer を発火して true、不可ならエラー音のみで false。</summary>
        public bool TryConfirmGateOffer()
        {
            if (!CanOfferFocused(out int idx))
            {
                Game2DSfx.Error();
                return false;
            }
            Game2DSfx.Play("ui_confirm");
            _gateOffer.onOffer?.Invoke(idx);
            return true;
        }

        public void SetHudStatus(int hp, int maxHp, int prov, int provCap, int coins, int mats, int deckCount, bool readOnly)
        {
            _hp = hp;
            _maxHp = maxHp;
            _prov = prov;
            _provCap = Mathf.Max(1, provCap);
            _coins = coins;
            _mats = mats;
            _deckCount = deckCount;
            _readOnly = readOnly;
        }

        public void SetItems(List<List<ItemCardInfo>> sections)
        {
            string keep = Focused?.key;
            int keepIdx = _focus;
            bool wantFirst = _preferFirst;
            _preferFirst = false;

            _weapon = null;
            _die = null;
            _relics.Clear();
            _consumables.Clear();
            _pouch.Clear();
            _entries.Clear();

            if (sections != null)
            {
                for (int s = 0; s < sections.Count; s++)
                {
                    var list = sections[s];
                    if (list == null) continue;
                    for (int i = 0; i < list.Count; i++)
                    {
                        var c = list[i];
                        if (c == null) continue;
                        switch (c.kind)
                        {
                            case ItemCardInfo.Kind.Weapon:
                                if (c.key == "#material") _pouch.Add(c);
                                else if (_weapon == null) _weapon = c;
                                else _pouch.Add(c);
                                break;
                            case ItemCardInfo.Kind.Dice:
                                if (_die == null) _die = c;
                                break;
                            case ItemCardInfo.Kind.Relic:
                                _relics.Add(c);
                                break;
                            case ItemCardInfo.Kind.Consumable:
                                _consumables.Add(c);
                                break;
                            case ItemCardInfo.Kind.Keepsake:
                                _pouch.Add(c);
                                break;
                        }
                    }
                }
            }

            if (_weapon != null) _entries.Add(new Entry { zone = Zone.Weapon, index = 0, card = _weapon });
            if (_die != null) _entries.Add(new Entry { zone = Zone.Die, index = 0, card = _die });
            for (int i = 0; i < _relics.Count; i++) _entries.Add(new Entry { zone = Zone.Relic, index = i, card = _relics[i] });
            for (int i = 0; i < _consumables.Count; i++) _entries.Add(new Entry { zone = Zone.Consumable, index = i, card = _consumables[i] });
            for (int i = 0; i < _pouch.Count; i++) _entries.Add(new Entry { zone = Zone.Pouch, index = i, card = _pouch[i] });

            _focus = -1;
            if (keep != null)
            {
                for (int i = 0; i < _entries.Count; i++)
                    if (_entries[i].card.key == keep) { _focus = i; break; }
                if (_focus < 0 && _entries.Count > 0) _focus = Mathf.Clamp(keepIdx, 0, _entries.Count - 1);
            }
            else if (wantFirst && _entries.Count > 0)
            {
                if (_gateOffer != null)
                {
                    if (!string.IsNullOrEmpty(_gateOffer.initialFocusKey))
                    {
                        for (int i = 0; i < _entries.Count; i++)
                            if (_entries[i].card != null && _entries[i].card.key == _gateOffer.initialFocusKey) { _focus = i; break; }
                    }
                    if (_focus < 0 && _gateOffer.resolveOfferIndex != null)
                    {
                        for (int i = 0; i < _entries.Count; i++)
                            if (_entries[i].zone == Zone.Relic && _entries[i].card != null && _gateOffer.resolveOfferIndex(_entries[i].card) >= 0) { _focus = i; break; }
                    }
                }
                // 初回オープン時は先頭の秘宝を自動選択 (無ければ武器→先頭)
                if (_focus < 0) _focus = FindFlat(Zone.Relic, 0);
                if (_focus < 0) _focus = 0;
            }
            if (_hover >= _entries.Count) _hover = -1;

            ClampScrolls();
            EnsureFocusedVisible();
            SyncDetailCard();
        }

        /// <summary>新規オープン時に呼ぶ。playAnim = true で初回開閉演出 (0.24 秒) を再生する。</summary>
        public void ResetView(bool playAnim = true)
        {
            _focus = -1;
            _hover = -1;
            _hoverBtn = -1;
            _hoverToggle = false;
            _relicRowTop = 0;
            _consRowTop = 0;
            _pouchRowTop = 0;
            _detailPage = 0;
            _detailPages = 1;
            _detailCardKey = null;
            _termHover = null;
            _preferFirst = true;
            if (playAnim) { _openT = 0f; _animating = true; }
            else { _openT = 1f; _animating = false; }
        }

        private int FindFlat(Zone z, int idx)
        {
            for (int i = 0; i < _entries.Count; i++)
                if (_entries[i].zone == z && _entries[i].index == idx) return i;
            return -1;
        }

        private void ClampScrolls()
        {
            int maxRel = Mathf.Max(0, (_relics.Count + RelicCols - 1) / RelicCols - RelicVisRows);
            int maxCon = Mathf.Max(0, (_consumables.Count + ConsCols - 1) / ConsCols - ConsVisRows);
            int maxPch = Mathf.Max(0, (_pouch.Count + PouchCols - 1) / PouchCols - PouchVisRows);
            _relicRowTop = Mathf.Clamp(_relicRowTop, 0, maxRel);
            _consRowTop = Mathf.Clamp(_consRowTop, 0, maxCon);
            _pouchRowTop = Mathf.Clamp(_pouchRowTop, 0, maxPch);
        }

        private void EnsureFocusedVisible()
        {
            if (_focus < 0 || _focus >= _entries.Count) return;
            var e = _entries[_focus];
            if (e.zone == Zone.Relic)
            {
                int r = e.index / RelicCols;
                if (r < _relicRowTop) _relicRowTop = r;
                else if (r >= _relicRowTop + RelicVisRows) _relicRowTop = r - RelicVisRows + 1;
            }
            else if (e.zone == Zone.Consumable)
            {
                int r = e.index / ConsCols;
                if (r < _consRowTop) _consRowTop = r;
                else if (r >= _consRowTop + ConsVisRows) _consRowTop = r - ConsVisRows + 1;
            }
            else if (e.zone == Zone.Pouch)
            {
                int r = e.index / PouchCols;
                if (r < _pouchRowTop) _pouchRowTop = r;
                else if (r >= _pouchRowTop + PouchVisRows) _pouchRowTop = r - PouchVisRows + 1;
            }
            ClampScrolls();
        }

        private void SyncDetailCard()
        {
            string k = Focused?.key;
            if (k != _detailCardKey || _detailSimpleSnap != ItemCardInfo.SimpleDescMode)
            {
                _detailCardKey = k;
                _detailSimpleSnap = ItemCardInfo.SimpleDescMode;
                _detailPage = 0;
            }
        }

        private void SetFocus(int f)
        {
            if (f == _focus) return;
            _focus = f;
            EnsureFocusedVisible();
            SyncDetailCard();
            onFocusChanged?.Invoke();
        }

        // ============================================================
        //  描画
        // ============================================================

        public bool Draw(KitPix p, RectInt area, int glintTick)
        {
            EnsureSprites();
            _hitSlots.Clear();
            _hitBtns.Clear();
            _terms.Clear();
            _toggleR = _toggleSimR = _toggleDetR = _folioBodyR = _helpR = default;
            _gateOfferBtnR = _gateCancelBtnR = default;

            if (_gateOffer != null)
                return DrawGateOfferHybrid(p, glintTick);

            bool glint = false;
            float t = _animating ? EaseOutCubic(_openT) : 1f;
            float flapP = Mathf.Clamp01(t / 0.82f);

            DrawTopStatusBar(p);
            glint |= DrawBackpack(p, flapP, glintTick);

            int slideDx = Mathf.RoundToInt((1f - t) * 28f);
            if (t > 0.15f)
            {
                glint |= DrawRightFolio(p, FolioX + slideDx, FolioY, glintTick);
                DrawActionButtons(p, FolioX + slideDx, BtnY);
            }

            // 最下段の操作案内
            string hint = !_readOnly && Focused != null && Focused.usable
                ? "矢印 選ぶ   Enter 使う   Tab 簡易/詳細   Space 頁   Esc 閉じる"
                : "矢印 選ぶ   Tab 簡易/詳細   Space 頁   Esc 閉じる";
            DrawTextOutline(p, hint, 10, 256, CDim);
            return glint;
        }

        public void DrawOverlay(KitPix p)
        {
            if (_animating && _openT < 0.9f) return;
            if (_termHover != null) { TermText.Tip(p, _termHover, _termHoverAt, allowLeftClick: true); return; }
            if (_hover < 0 || _hover == _focus || _hover >= _entries.Count) return;
            for (int i = 0; i < _hitSlots.Count; i++)
            {
                if (_hitSlots[i].flatIndex == _hover)
                {
                    var r = _hitSlots[i].rect;
                    ItemTooltip.Draw(p, _entries[_hover].card, new InventoryLayout.Box(r.x, r.y, r.width, r.height));
                    return;
                }
            }
        }

        private void DrawTopStatusBar(KitPix p)
        {
            BlendRect(p, 0, 0, 480, 17, CTopBar);
            p.Rect(0, 16, 480, 1, CTopRule);
            int tx = 8;
            var bag = Game2DKit.UiIcon("bag");
            if (bag != null) { p.Sprite(bag, tx, 0, 16, 16); tx += 18; }
            int titleW = DrawTextOutline(p, "持ち物", tx, 2, CAmber);
            _helpR = new RectInt(tx + titleW + 5, 2, 11, 12);
            p.HelpChip(_helpR, _hoverHelp);

            // 右寄せステータス (HP / 物資 / 所持金 / 素材)
            string hpStr = _hp + "/" + _maxHp;
            string provStr = "物資 " + _prov + "/" + _provCap;
            string coinStr = _coins + "G";
            string matStr = "素材 " + _mats;
            var heart = Game2DKit.HeartIcon(false);
            var coin = Game2DKit.UiIcon("coin");

            int totW = (heart != null ? 14 : 0) + Game2DJpFont.Width(hpStr) + 10
                     + Game2DJpFont.Width(provStr) + 10
                     + (coin != null ? 13 : 0) + Game2DJpFont.Width(coinStr) + 10
                     + Game2DJpFont.Width(matStr);
            int rx = Mathf.Max(_helpR.xMax + 8, 472 - totW);
            if (heart != null) { p.Sprite(heart, rx, 3, heart.w, heart.h); rx += 14; }
            rx += DrawTextOutline(p, hpStr, rx, 2, CHp) + 10;
            rx += DrawTextOutline(p, provStr, rx, 2, CInk) + 10;
            if (coin != null) { p.Sprite(coin, rx, 2, coin.w, coin.h); rx += 13; }
            rx += DrawTextOutline(p, coinStr, rx, 2, CAmber) + 10;
            DrawTextOutline(p, matStr, rx, 2, CDim);
        }

        private bool DrawBackpack(KitPix p, float flapP, int glintTick)
        {
            bool glint = false;
            bool interactive = !_animating || _openT >= 0.92f;

            // 1. 左の装飾ベルト留め耳
            DrawPanel9(p, BodyX - 7, 134, 11, 44, _sEar, 4, true);
            BlendRect(p, BodyX - 6, 146, 6, 2, new Color32(20, 13, 12, 200));
            DrawBrassStud(p, BodyX - 6, 140);

            // 2. 右側外付けポケット (上 = 消耗品 2×4 = 8枠 / 下 = 小袋 2×2 = 4枠)
            // --- 消耗品ポケット ---
            DrawPanel9(p, SideX, ConsY, SideW, ConsH, _sPouch, 9, true);
            int consFlapH = Mathf.RoundToInt(56f - 40f * flapP);
            int consFlapBot = ConsY - 2 + consFlapH;
            int w1x = SideX + 7, w1y = ConsY + 18, w1w = 56, w1h = 97;
            _consAreaR = new RectInt(SideX, ConsY, SideW, ConsH);
            if (flapP >= 0.60f)
            {
                DrawPanel9(p, w1x, w1y, w1w, w1h, _sRecess, 4, false);
                for (int r = 0; r < ConsVisRows; r++)
                {
                    int sy = w1y + 4 + r * 22;
                    if (sy < consFlapBot + 2) continue;
                    for (int c = 0; c < ConsCols; c++)
                    {
                        int idx = (_consRowTop + r) * ConsCols + c;
                        int sx = w1x + 4 + c * 22;
                        ItemCardInfo card = idx < _consumables.Count ? _consumables[idx] : null;
                        int flat = card != null ? FindFlat(Zone.Consumable, idx) : -1;
                        bool isFoc = flat >= 0 && flat == _focus;
                        bool isHov = flat >= 0 && flat == _hover && !isFoc;
                        glint |= DrawSlot(p, sx, sy, 21, 21, card, isFoc, isHov, false, false, glintTick);
                        if (interactive && flat >= 0) _hitSlots.Add(new HitSlot { flatIndex = flat, rect = new RectInt(sx, sy, 21, 21) });
                    }
                }
                int consRows = Mathf.Max(ConsVisRows, (_consumables.Count + ConsCols - 1) / ConsCols);
                DrawMiniScrollbar(p, w1x + 50, w1y + 5, 85, _consRowTop, ConsVisRows, consRows);
            }
            BlendRect(p, SideX + 4, consFlapBot, SideW - 6, 3, CShadow);
            DrawPanel9(p, SideX + 2, ConsY - 2, SideW - 2, consFlapH, _sMiniFlap, 4, false);
            int cnx = DrawTextOutline(p, "消耗品", SideX + 8, ConsY, CAmber);
            DrawTextOutline(p, " " + _consumables.Count, SideX + 8 + cnx, ConsY, CInk);
            DrawBrassStud(p, SideX + SideW - 11, ConsY + consFlapH - 11);

            // --- 小袋ポケット (強化素材 + 大事な物) ---
            DrawPanel9(p, SideX, PouchY, SideW, PouchH, _sPouch, 9, true);
            int pouchFlapH = Mathf.RoundToInt(42f - 26f * flapP);
            int pouchFlapBot = PouchY - 2 + pouchFlapH;
            int w2x = SideX + 7, w2y = PouchY + 18, w2w = 56, w2h = 51;
            _pouchAreaR = new RectInt(SideX, PouchY, SideW, PouchH);
            if (flapP >= 0.60f)
            {
                DrawPanel9(p, w2x, w2y, w2w, w2h, _sRecess, 4, false);
                for (int r = 0; r < PouchVisRows; r++)
                {
                    int sy = w2y + 4 + r * 22;
                    if (sy < pouchFlapBot + 2) continue;
                    for (int c = 0; c < PouchCols; c++)
                    {
                        int idx = (_pouchRowTop + r) * PouchCols + c;
                        int sx = w2x + 4 + c * 22;
                        ItemCardInfo card = idx < _pouch.Count ? _pouch[idx] : null;
                        int flat = card != null ? FindFlat(Zone.Pouch, idx) : -1;
                        bool isFoc = flat >= 0 && flat == _focus;
                        bool isHov = flat >= 0 && flat == _hover && !isFoc;
                        glint |= DrawSlot(p, sx, sy, 21, 21, card, isFoc, isHov, false, false, glintTick);
                        if (interactive && flat >= 0) _hitSlots.Add(new HitSlot { flatIndex = flat, rect = new RectInt(sx, sy, 21, 21) });
                    }
                }
                int pouchRows = Mathf.Max(PouchVisRows, (_pouch.Count + PouchCols - 1) / PouchCols);
                if (pouchRows > PouchVisRows) DrawMiniScrollbar(p, w2x + 50, w2y + 4, 43, _pouchRowTop, PouchVisRows, pouchRows);
            }
            BlendRect(p, SideX + 4, pouchFlapBot, SideW - 6, 3, CShadow);
            DrawPanel9(p, SideX + 2, PouchY - 2, SideW - 2, pouchFlapH, _sMiniFlap, 4, false);
            DrawTextOutline(p, "小袋", SideX + 10, PouchY, CAmber);
            DrawBrassStud(p, SideX + SideW - 11, PouchY + pouchFlapH - 11);

            // 3. 上部左右のショルダーベルト端 (ユーザー指定により中央の持ち手ハンドルは無し)
            DrawVerticalStrap(p, StrapLeftX, 22, 16, true, false, -1, true);
            DrawVerticalStrap(p, StrapRightX, 22, 16, true, false, -1, true);

            // 4. メイン下段本体 (秘宝専用 7×4 = 28枠)
            DrawPanel9(p, BodyX, BodyY, BodyW, BodyH, _sBody, 10, true);
            DrawStitchLine(p, BodyX + 12, BodyX + BodyW - 12, BodyY + BodyH - 6, CStitch);
            _relicAreaR = new RectInt(BodyX, 104, BodyW, BodyY + BodyH - 104);

            int flapH = Mathf.RoundToInt(190f - 122f * flapP);
            int flapBot = FlapY + flapH;

            int ix = BodyX + 10;
            const int RelY = 112;
            if (flapBot + 8 <= RelY)
                DrawSectionHeader(p, ix, RelY, 175, "秘宝", _relics.Count.ToString());

            for (int r = 0; r < RelicVisRows; r++)
            {
                int sy = RelY + 18 + r * 25;
                if (flapBot + 8 > sy) continue;
                for (int c = 0; c < RelicCols; c++)
                {
                    int idx = (_relicRowTop + r) * RelicCols + c;
                    int sx = ix + c * 24;
                    ItemCardInfo card = idx < _relics.Count ? _relics[idx] : null;
                    int flat = card != null ? FindFlat(Zone.Relic, idx) : -1;
                    bool isFoc = flat >= 0 && flat == _focus;
                    bool isHov = flat >= 0 && flat == _hover && !isFoc;
                    bool isAdv = _gateOffer != null && !string.IsNullOrEmpty(_gateOffer.advisedKey) && card != null && card.key == _gateOffer.advisedKey;
                    glint |= DrawSlot(p, sx, sy, 22, 22, card, isFoc, isHov, false, false, glintTick, isAdv);
                    if (interactive && flat >= 0) _hitSlots.Add(new HitSlot { flatIndex = flat, rect = new RectInt(sx, sy, 22, 22) });
                }
            }
            if (flapBot + 8 <= RelY + 18)
            {
                int totalRows = Mathf.Max(RelicVisRows, (_relics.Count + RelicCols - 1) / RelicCols);
                DrawBrassScrollbar(p, ix + RelicCols * 24 + 4, RelY + 18, 97, _relicRowTop, RelicVisRows, totalRows);
            }

            // 5. 上蓋フラップ (開閉アニメ対応・2本ベルト＋真鍮バックル・武器＋賽)
            BlendRect(p, BodyX + 3, flapBot, BodyW - 6, 5, new Color32(10, 6, 6, 155));
            DrawPanel9(p, FlapX, FlapY, FlapW, flapH, _sFlap, 10, false);
            DrawStitchLine(p, FlapX + 12, FlapX + FlapW - 12, flapBot - 6, CFlapSt);

            DrawVerticalStrap(p, StrapLeftX, FlapY + 2, flapH + 7, false, true, flapBot - 7, false);
            DrawVerticalStrap(p, StrapRightX, FlapY + 2, flapH + 7, false, true, flapBot - 7, false);

            if (flapP >= 0.92f)
            {
                // (a) 武器コンパートメント (x=26..142, y=38..86)
                var wBox = new RectInt(26, 38, 116, 48);
                int wFlat = _weapon != null ? FindFlat(Zone.Weapon, 0) : -1;
                DrawPanel9(p, wBox.x, wBox.y, wBox.width, wBox.height, _sRecess, 4, false);
                if (wFlat >= 0 && (wFlat == _focus || wFlat == _hover))
                    StrokeRect(p, wBox.x, wBox.y, wBox.width, wBox.height, wFlat == _focus ? CAmber : CInk);
                glint |= DrawSlot(p, 31, 43, 38, 38, _weapon, wFlat >= 0 && wFlat == _focus, wFlat >= 0 && wFlat == _hover && wFlat != _focus, true, false, glintTick);
                DrawTextOutline(p, "武器", 73, 43, CDim);
                if (_weapon != null)
                {
                    string wName = Game2DJpFont.Clip(_weapon.name ?? "", 65);
                    DrawTextOutline(p, wName, 73, 56, CAmber);
                    string wSub = (!string.IsNullOrEmpty(_weapon.family) && _weapon.tier > 0)
                        ? _weapon.family + "・段" + _weapon.tier
                        : !string.IsNullOrEmpty(_weapon.family) ? _weapon.family
                        : _weapon.tier > 0 ? "段" + _weapon.tier : "";
                    if (wSub.Length > 0) DrawTextOutline(p, wSub, 73, 69, CInk);
                    if (interactive && wFlat >= 0) _hitSlots.Add(new HitSlot { flatIndex = wFlat, rect = wBox });
                }
                else
                {
                    DrawTextOutline(p, "なし", 73, 56, CDim);
                }

                // (b) 賽コンパートメント (x=146..194, y=38..86)
                var dBox = new RectInt(146, 38, 48, 48);
                int dFlat = _die != null ? FindFlat(Zone.Die, 0) : -1;
                DrawPanel9(p, dBox.x, dBox.y, dBox.width, dBox.height, _sRecess, 4, false);
                if (dFlat >= 0 && (dFlat == _focus || dFlat == _hover))
                    StrokeRect(p, dBox.x, dBox.y, dBox.width, dBox.height, dFlat == _focus ? CAmber : CInk);
                DrawTextOutline(p, "賽", 146 + (48 - Game2DJpFont.Width("賽")) / 2, 40, CDim);
                glint |= DrawSlot(p, 159, 51, 22, 22, _die, dFlat >= 0 && dFlat == _focus, dFlat >= 0 && dFlat == _hover && dFlat != _focus, false, true, glintTick);
                if (_die != null)
                {
                    string dShort = ShortDieName(_die.name);
                    int dsw = Game2DJpFont.Width(dShort);
                    DrawTextOutline(p, dShort, 146 + (48 - dsw) / 2, 73, CInk);
                    if (interactive && dFlat >= 0) _hitSlots.Add(new HitSlot { flatIndex = dFlat, rect = dBox });
                }
            }
            else
            {
                // 閉じた／展開途中の蓋中央プレート
                int ex = BodyX + BodyW / 2 - 22, ey = FlapY + flapH / 2 - 12;
                DrawPanel9(p, ex, ey, 44, 24, _sEmblem, 5, false);
                const string Tag = "旅装袋";
                DrawTextOutline(p, Tag, BodyX + BodyW / 2 - Game2DJpFont.Width(Tag) / 2, ey + 6, CAmber);
            }

            return glint;
        }

        private static string ShortDieName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "賽";
            string s = name;
            if (s.EndsWith("の賽") && s.Length > 2) s = s.Substring(0, s.Length - 2);
            else if (s.EndsWith("賽") && s.Length > 1) s = s.Substring(0, s.Length - 1);
            return Game2DJpFont.Clip(s, 40);
        }

        private bool DrawRightFolio(KitPix p, int jx, int jy, int glintTick)
        {
            bool glint = false;
            DrawPanel9(p, jx, jy, FolioW, FolioH, _sFolio, 10, true);

            // 右上の深紅しおりリボン
            p.Rect(jx + FolioW - 22, jy - 3, 10, 14, CRibbonOut);
            p.Rect(jx + FolioW - 21, jy - 2, 8, 12, CRibbonIn);
            StrokeRect(p, jx + FolioW - 22, jy - 3, 10, 14, COut);
            p.Rect(jx + FolioW - 18, jy + 9, 2, 2, COut);

            int tx = jx + 14, ty = jy + 14, tw = FolioW - 28;
            int maxY = jy + FolioH - 12;

            var card = Focused;
            if (card == null)
            {
                string msg = _entries.Count == 0 ? emptyText : "升目を押すと、ここに詳しく出る。";
                Game2DJpFont.Wrap(p, msg, tx, ty + 4, tw, CDim);
                _detailPages = 1;
                _detailPage = 0;
                return false;
            }

            // ヘッダ: アイコン (18×18) + 品名
            p.Rect(tx + 1, ty + 1, 16, 16, new Color32(24, 18, 16, 255));
            var ic = card.iconId != null ? Game2DKit.ItemIcon(card.iconId) : null;
            if (ic != null) p.Sprite(ic, tx + 1, ty + 1, 16, 16);
            else if (!string.IsNullOrEmpty(card.glyph))
                Game2DJpFont.Draw(p, card.glyph, tx + 1 + (16 - Game2DJpFont.Width(card.glyph)) / 2, ty + 3, CInk);
            var fr = card.rarity >= 0 ? Game2DKit.RarityFrame((ItemSystem.ItemRarity)card.rarity) : null;
            if (fr != null)
            {
                p.Sprite(fr, tx, ty, 18, 18);
                if (card.rarity == (int)ItemSystem.ItemRarity.LEGENDARY) { Game2DKit.FrameGlint(p, fr, tx, ty, glintTick); glint = true; }
            }
            else StrokeRect(p, tx, ty, 18, 18, CBrassMid);

            string title = Game2DJpFont.Clip(card.name ?? "", tw - 22);
            DrawTextOutline(p, title, tx + 22, ty + 3, CAmber);
            ty += 21;

            // 付記行 (種類・レア度・タグ・売値等、1行に収まるよう整形)
            string metaLine = BuildCompactMeta(card, tw);
            if (!string.IsNullOrEmpty(metaLine))
            {
                DrawTextOutline(p, metaLine, tx, ty, CDim);
                ty += 14;
            }

            // [簡易 | 詳細] トグル + Tab切替 (全画面共通 ItemCardInfo.SimpleDescMode)
            const int TogHalf = 34, TogH = 13;
            int togW = TogHalf * 2 + 1;
            bool simple = ItemCardInfo.SimpleDescMode;
            _toggleR = new RectInt(tx, ty, togW, TogH);
            _toggleSimR = new RectInt(tx, ty, TogHalf, TogH);
            _toggleDetR = new RectInt(tx + TogHalf + 1, ty, TogHalf, TogH);

            p.Rect(tx, ty, togW, TogH, CTogBg);
            StrokeRect(p, tx, ty, togW, TogH, _hoverToggle ? CBrassHi : CBrassMid);
            if (simple) p.Rect(tx + 1, ty + 1, TogHalf - 1, TogH - 2, CTogOn);
            else p.Rect(tx + TogHalf + 1, ty + 1, TogHalf - 1, TogH - 2, CTogOn);
            p.Rect(tx + TogHalf, ty + 1, 1, TogH - 2, CBrassMid);
            DrawTextOutline(p, "簡易", tx + (TogHalf - Game2DJpFont.Width("簡易")) / 2, ty, simple ? CBrassSpec : CDim);
            DrawTextOutline(p, "詳細", tx + TogHalf + 1 + (TogHalf - Game2DJpFont.Width("詳細")) / 2, ty, !simple ? CBrassSpec : CDim);
            DrawTextOutline(p, "Tab切替", tx + togW + 6, ty, CDim);

            ty += 16;
            p.Rect(tx, ty, tw, 1, CRule);
            ty += 5;

            // 本文領域 (頁送り対応・用語ホバー対応・最下 1 行は用語凡例＋頁表示)
            int LH = Game2DJpFont.LineH;
            int bodyMaxY = maxY - LH;
            _folioBodyR = new RectInt(tx, ty, tw, Mathf.Max(14, bodyMaxY - ty));
            var bodyLines = BuildFolioBodyLines(card, tw);
            int bodyH = Mathf.Max(LH, bodyMaxY - ty);
            int effPerPage = Mathf.Max(1, bodyH / LH);
            var pages = InventoryLayout.Pages(bodyLines, effPerPage, l => l.text.Length == 0);
            _detailPages = pages.Count;
            _detailPage = Mathf.Clamp(_detailPage, 0, _detailPages - 1);

            var pg = pages[_detailPage];
            int cy = ty;
            for (int i = 0; i < pg.Count; i++)
            {
                var l = pg[i];
                if (l.text.Length == 0)
                {
                    if (l.role == 9) p.Rect(tx, cy + LH / 2, tw, 1, CRule);   // フレーバー区切り線
                    cy += (l.role == 9 ? 6 : 5);
                    continue;
                }
                if (cy + LH > bodyMaxY) break;
                Color32 col = l.role == 4 ? Game2DKit.Red
                            : l.role == 3 ? CFlav
                            : l.role == 1 ? CDim
                            : CInk;
                if (l.role == 2 || l.role == 1)
                    TermText.Draw(p, l.text, tx, cy, col, _terms);
                else
                    DrawTextOutline(p, l.text, tx, cy, col);
                cy += LH;
            }

            // 詳細欄最下段: 控えめな用語凡例 1 行 (頁がある時は左寄せ、右端に頁数)
            int footY = maxY - LH + 2;
            int pmW = 0;
            if (_detailPages > 1)
            {
                string pm = (_detailPage + 1) + "/" + _detailPages;
                pmW = Game2DJpFont.Width(pm) + 4;
                DrawTextOutline(p, pm, jx + FolioW - 14 - Game2DJpFont.Width(pm), footY, CDim);
            }
            const string legHead = "緑字";
            int legAvail = tw - pmW;
            string legFull = ": カーソルで説明 / クリックで詳しく";
            string legShort = ": 説明 / クリックで詳しく";
            int headW = Game2DJpFont.Width(legHead);
            string legRest = headW + Game2DJpFont.Width(legFull) <= legAvail ? legFull
                           : headW + Game2DJpFont.Width(legShort) <= legAvail ? legShort
                           : Game2DJpFont.Clip(legShort, Mathf.Max(8, legAvail - headW));
            Game2DJpFont.Draw(p, legHead, tx, footY, TermText.Col);
            Game2DJpFont.Draw(p, legRest, tx + headW, footY, CDim);
            return glint;
        }

        private static string BuildCompactMeta(ItemCardInfo card, int maxW)
        {
            var parts = card.MetaParts();
            string cur = "";
            for (int i = 0; i < parts.Count; i++)
            {
                string cand = cur.Length == 0 ? parts[i] : cur + "  " + parts[i];
                if (Game2DJpFont.Width(cand) <= maxW) cur = cand;
                else break;
            }
            return Game2DJpFont.Clip(cur, maxW);
        }

        private static List<ItemCardInfo.DetailLine> BuildFolioBodyLines(ItemCardInfo card, int tw)
        {
            var list = new List<ItemCardInfo.DetailLine>();
            void Add(string s, int role)
            {
                foreach (var ln in JpTextLayout.Lines(s, tw, Game2DJpFont.Advance))
                    list.Add(new ItemCardInfo.DetailLine { text = ln, role = role });
            }
            if (!string.IsNullOrEmpty(card.mark)) Add(card.mark, 4);
            if (!string.IsNullOrEmpty(card.block)) Add("今は使えない: " + card.block, 4);

            string desc = card.ActiveDescription;
            if (!string.IsNullOrEmpty(desc)) Add(desc, 2);

            // 詳細モード時のみ【】用語の定義注記を本文末尾へ追加 (簡易モードはホバー吹き出しで閲覧可)
            if (!ItemCardInfo.SimpleDescMode)
            {
                var kw = KeywordGlossary.In(desc);
                foreach (var k in kw)
                {
                    list.Add(new ItemCardInfo.DetailLine { text = "", role = 1 });
                    Add(k, 1);
                }
            }

            if (!string.IsNullOrEmpty(card.flavor))
            {
                list.Add(new ItemCardInfo.DetailLine { text = "", role = 9 });
                Add(card.flavor, 3);
            }
            return list;
        }

        private void DrawActionButtons(KitPix p, int bx, int by)
        {
            bool showUse = !_readOnly && Focused != null && Focused.usable;
            if (showUse)
            {
                // 3 ボタン構成: [使う(48)] [山札 N枚(76)] [閉じる(56)] (隙間4px・計188px ※ステータスは独立入口へ分離)
                AddBtn(bx, by, 48, BtnH, "use", "使う", true);
                AddBtn(bx + 52, by, 76, BtnH, "deck", "山札 " + _deckCount + "枚", false);
                AddBtn(bx + 132, by, 56, BtnH, "close", "閉じる", false);
            }
            else
            {
                // 2 ボタン構成: [山札 N枚(98)] [閉じる(84)] (隙間6px・計188px)
                AddBtn(bx, by, 98, BtnH, "deck", "山札 " + _deckCount + "枚", false);
                AddBtn(bx + 104, by, 84, BtnH, "close", "閉じる", false);
            }

            for (int i = 0; i < _hitBtns.Count; i++)
            {
                var b = _hitBtns[i];
                bool hov = i == _hoverBtn;
                DrawPanel9(p, b.rect.x, b.rect.y, b.rect.width, b.rect.height, (b.primary || hov) ? _sBtnPri : _sBtn, 5, true);
                if (hov) StrokeRect(p, b.rect.x, b.rect.y, b.rect.width, b.rect.height, CBrassHi);
                string lbl = Game2DJpFont.Clip(b.label, b.rect.width - 6);
                int tw = Game2DJpFont.Width(lbl);
                Color32 tc = (b.primary || hov) ? CBrassSpec : CInk;
                DrawTextOutline(p, lbl, b.rect.x + (b.rect.width - tw) / 2, b.rect.y + (b.rect.height - Game2DJpFont.Cell) / 2, tc);
            }
        }

        private void AddBtn(int x, int y, int w, int h, string action, string label, bool primary)
            => _hitBtns.Add(new HitBtn { action = action, label = label, primary = primary, rect = new RectInt(x, y, w, h) });

        // ============================================================
        //  入力 (マウス・ホイール・キーボード・開閉アニメ進行)
        // ============================================================

        public bool Pointer(Vector2 local, bool inside, bool click)
        {
            if (_animating && click)
            {
                _openT = 1f;
                _animating = false;
                return true;
            }
            int lx = Mathf.FloorToInt(local.x), ly = Mathf.FloorToInt(local.y);
            bool dirty = false;

            int hv = -1;
            int hb = -1;
            bool ht = false;
            bool hh = false;
            if (inside)
            {
                hh = _helpR.width > 0 && Contains(_helpR, lx, ly);
                if (!hh)
                    for (int i = 0; i < _hitBtns.Count; i++)
                        if (Contains(_hitBtns[i].rect, lx, ly)) { hb = i; break; }
                if (!hh && hb < 0)
                    ht = Contains(_toggleR, lx, ly);
                if (!hh && hb < 0 && !ht)
                {
                    for (int i = 0; i < _hitSlots.Count; i++)
                    {
                        var r = _hitSlots[i].rect;
                        if (lx >= r.x - 1 && lx < r.x + r.width + 1 && ly >= r.y - 1 && ly < r.y + r.height + 1)
                        { hv = _hitSlots[i].flatIndex; break; }
                    }
                }
            }

            if (hv != _hover) { if (hv >= 0) Game2DSfx.Play("ui_hover", 0.7f); _hover = hv; dirty = true; }
            if (hb != _hoverBtn)
            {
                bool playBtnHover = hb >= 0 && (_gateOffer == null || _hitBtns[hb].action != "gate_offer" || CanOfferFocused(out _));
                if (playBtnHover) Game2DSfx.Play("ui_hover", 0.7f);
                _hoverBtn = hb;
                dirty = true;
            }
            if (ht != _hoverToggle) { if (ht) Game2DSfx.Play("ui_hover", 0.6f); _hoverToggle = ht; dirty = true; }
            if (hh != _hoverHelp) { if (hh) Game2DSfx.Play("ui_hover", 0.7f); _hoverHelp = hh; dirty = true; }

            RectInt ta = default;
            string tm = (inside && !hh && hv < 0 && hb < 0 && !ht) ? TermText.At(_terms, lx, ly, out ta) : null;
            if (tm != _termHover) { _termHover = tm; _termHoverAt = ta; dirty = true; }

            if (!inside) return dirty;

            if (TermText.TryOpenTopicOnInput(_termHover, allowLeftClick: true))
                return true;

            // ホイール: 秘宝エリア / 消耗品ポケット / 小袋ポケット / 右詳細頁
            float wheel = WheelDelta != null ? WheelDelta() : 0f;
            if (wheel != 0f)
            {
                int dir = -(int)Mathf.Sign(wheel);
                if (Contains(_relicAreaR, lx, ly))
                {
                    int prev = _relicRowTop; _relicRowTop += dir; ClampScrolls();
                    if (_relicRowTop != prev) { _hover = -1; dirty = true; }
                }
                else if (Contains(_consAreaR, lx, ly))
                {
                    int prev = _consRowTop; _consRowTop += dir; ClampScrolls();
                    if (_consRowTop != prev) { _hover = -1; dirty = true; }
                }
                else if (Contains(_pouchAreaR, lx, ly))
                {
                    int prev = _pouchRowTop; _pouchRowTop += dir; ClampScrolls();
                    if (_pouchRowTop != prev) { _hover = -1; dirty = true; }
                }
                else if (Contains(_folioBodyR, lx, ly) && NextDetailPage())
                {
                    dirty = true;
                }
            }

            if (!click) return dirty;

            if (hh)
            {
                Game2DTutorial.OpenTopic(TutorialTopics.Inventory, withFocus: true);
                return true;
            }

            if (hb >= 0)
            {
                string act = _hitBtns[hb].action;
                if (act == "gate_offer")
                {
                    TryConfirmGateOffer();
                    return true;
                }
                if (act == "gate_cancel")
                {
                    Game2DSfx.Play("ui_click");
                    _gateOffer?.onCancel?.Invoke();
                    return true;
                }
                Game2DSfx.Play("ui_click");
                if (act == "close") onClose?.Invoke();
                else onButtonAction?.Invoke(act);
                return true;
            }
            if (ht)
            {
                bool targetSimple = Contains(_toggleSimR, lx, ly) ? true : Contains(_toggleDetR, lx, ly) ? false : !ItemCardInfo.SimpleDescMode;
                if (targetSimple == ItemCardInfo.SimpleDescMode) targetSimple = !ItemCardInfo.SimpleDescMode;
                ItemCardInfo.SimpleDescMode = targetSimple;
                SyncDetailCard();
                Game2DSfx.Play("ui_click");
                return true;
            }
            if (hv >= 0)
            {
                Game2DSfx.Play("ui_click");
                SetFocus(hv);
                return true;
            }
            if (Contains(_folioBodyR, lx, ly) && NextDetailPage())
            {
                Game2DSfx.Play("ui_click");
                return true;
            }
            return dirty;
        }

        public bool Keys()
        {
            var kd = KeyDown ?? Input.GetKeyDown;
            // 開閉アニメ進行 (任意キー押下で即スキップして入力をそのまま通す)
            bool animTick = false;
            if (_animating)
            {
                if (Input.anyKeyDown)
                {
                    _openT = 1f;
                    _animating = false;
                    animTick = true;
                }
                else
                {
                    _openT += Mathf.Min(0.05f, Time.unscaledDeltaTime) / OpenAnimDur;
                    if (_openT >= 1f) { _openT = 1f; _animating = false; }
                    return true;
                }
            }

            if (kd(KeyCode.Escape))
            {
                if (_gateOffer != null)
                {
                    Game2DSfx.Play("ui_click");
                    _gateOffer.onCancel?.Invoke();
                    return true;
                }
                onClose?.Invoke();
                return false;
            }

            if (kd(KeyCode.Tab))
            {
                ItemCardInfo.ToggleSimpleDescMode();
                SyncDetailCard();
                Game2DSfx.Play("ui_click");
                return true;
            }

            int dx = kd(KeyCode.LeftArrow) ? -1 : kd(KeyCode.RightArrow) ? 1 : 0;
            int dy = kd(KeyCode.UpArrow) ? -1 : kd(KeyCode.DownArrow) ? 1 : 0;
            if (dx != 0 || dy != 0)
            {
                int next = MoveFocus(dx, dy);
                if (next != _focus && next >= 0)
                {
                    Game2DSfx.Play("ui_hover", 0.7f);
                    SetFocus(next);
                    return true;
                }
                return animTick;
            }

            if (kd(KeyCode.Return) || kd(KeyCode.KeypadEnter))
            {
                if (_gateOffer != null)
                {
                    TryConfirmGateOffer();
                    return true;
                }
                if (!_readOnly && Focused != null && Focused.usable)
                {
                    onButtonAction?.Invoke("use");
                    return true;
                }
                if (NextDetailPage()) { Game2DSfx.Play("ui_click"); return true; }
            }

            if (kd(KeyCode.Space))
            {
                GameManager.ScreenUsedSpaceFrame = Time.frameCount;
                if (NextDetailPage()) { Game2DSfx.Play("ui_click"); return true; }
            }

            return animTick;
        }

        private bool NextDetailPage()
        {
            if (_detailPages <= 1) return false;
            _detailPage = (_detailPage + 1) % _detailPages;
            return true;
        }

        /// <summary>K2 改の 5 ゾーン (上蓋: 武器・賽 / 本体: 秘宝7列 / 右サイド: 消耗品2列・小袋2列) 間の矢印フォーカス遷移。</summary>
        private int MoveFocus(int dx, int dy)
        {
            if (_entries.Count == 0) return -1;
            if (_focus < 0 || _focus >= _entries.Count) return 0;
            var cur = _entries[_focus];

            switch (cur.zone)
            {
                case Zone.Weapon:
                    if (dx > 0) return FirstOf(Zone.Die, Zone.Consumable, Zone.Pouch) is int r1 && r1 >= 0 ? r1 : _focus;
                    if (dy > 0) return FirstOf(Zone.Relic, Zone.Consumable, Zone.Pouch) is int r2 && r2 >= 0 ? r2 : _focus;
                    return _focus;

                case Zone.Die:
                    if (dx < 0) return FirstOf(Zone.Weapon) is int l1 && l1 >= 0 ? l1 : _focus;
                    if (dx > 0) return FirstOf(Zone.Consumable, Zone.Pouch) is int r3 && r3 >= 0 ? r3 : _focus;
                    if (dy > 0)
                    {
                        if (_relics.Count > 0) return FindFlat(Zone.Relic, Mathf.Min(RelicCols - 1, _relics.Count - 1));
                        return FirstOf(Zone.Consumable, Zone.Pouch) is int r4 && r4 >= 0 ? r4 : _focus;
                    }
                    return _focus;

                case Zone.Relic:
                {
                    int r = cur.index / RelicCols, c = cur.index % RelicCols;
                    if (dx < 0) return c > 0 ? FindFlat(Zone.Relic, cur.index - 1) : _focus;
                    if (dx > 0)
                    {
                        if (c < RelicCols - 1 && cur.index + 1 < _relics.Count) return FindFlat(Zone.Relic, cur.index + 1);
                        // 右端から右サイドポケット (上段→消耗品 / 下段→小袋) へ渡る
                        if (r >= 2 && _pouch.Count > 0) return FindFlat(Zone.Pouch, 0);
                        if (_consumables.Count > 0) return FindFlat(Zone.Consumable, Mathf.Min(r * ConsCols, _consumables.Count - 1));
                        if (_pouch.Count > 0) return FindFlat(Zone.Pouch, 0);
                        return _focus;
                    }
                    if (dy < 0)
                    {
                        if (r > 0) return FindFlat(Zone.Relic, (r - 1) * RelicCols + c);
                        return c >= 5 ? (FirstOf(Zone.Die, Zone.Weapon) is int u1 && u1 >= 0 ? u1 : _focus)
                                      : (FirstOf(Zone.Weapon, Zone.Die) is int u2 && u2 >= 0 ? u2 : _focus);
                    }
                    if (dy > 0)
                    {
                        int nxt = (r + 1) * RelicCols + c;
                        if (nxt < _relics.Count) return FindFlat(Zone.Relic, nxt);
                        int lastRowStart = ((_relics.Count - 1) / RelicCols) * RelicCols;
                        if (r < (_relics.Count - 1) / RelicCols) return FindFlat(Zone.Relic, _relics.Count - 1);
                        return _focus;
                    }
                    return _focus;
                }

                case Zone.Consumable:
                {
                    int r = cur.index / ConsCols, c = cur.index % ConsCols;
                    if (dx < 0)
                    {
                        if (c > 0) return FindFlat(Zone.Consumable, cur.index - 1);
                        if (r == 0) return FirstOf(Zone.Die, Zone.Weapon, Zone.Relic) is int l2 && l2 >= 0 ? l2 : _focus;
                        if (_relics.Count > 0)
                        {
                            int tr = Mathf.Min(r - 1, (_relics.Count - 1) / RelicCols);
                            return FindFlat(Zone.Relic, Mathf.Min(tr * RelicCols + RelicCols - 1, _relics.Count - 1));
                        }
                        return FirstOf(Zone.Die, Zone.Weapon) is int l3 && l3 >= 0 ? l3 : _focus;
                    }
                    if (dx > 0) return (c < ConsCols - 1 && cur.index + 1 < _consumables.Count) ? FindFlat(Zone.Consumable, cur.index + 1) : _focus;
                    if (dy < 0) return r > 0 ? FindFlat(Zone.Consumable, (r - 1) * ConsCols + c) : _focus;
                    if (dy > 0)
                    {
                        int nxt = (r + 1) * ConsCols + c;
                        if (nxt < _consumables.Count) return FindFlat(Zone.Consumable, nxt);
                        if (r < (_consumables.Count - 1) / ConsCols) return FindFlat(Zone.Consumable, _consumables.Count - 1);
                        if (_pouch.Count > 0) return FindFlat(Zone.Pouch, Mathf.Min(c, _pouch.Count - 1));
                        return _focus;
                    }
                    return _focus;
                }

                case Zone.Pouch:
                {
                    int r = cur.index / PouchCols, c = cur.index % PouchCols;
                    if (dx < 0)
                    {
                        if (c > 0) return FindFlat(Zone.Pouch, cur.index - 1);
                        if (_relics.Count > 0)
                        {
                            int tr = Mathf.Min(2 + r, (_relics.Count - 1) / RelicCols);
                            return FindFlat(Zone.Relic, Mathf.Min(tr * RelicCols + RelicCols - 1, _relics.Count - 1));
                        }
                        return FirstOf(Zone.Weapon, Zone.Die) is int l4 && l4 >= 0 ? l4 : _focus;
                    }
                    if (dx > 0) return (c < PouchCols - 1 && cur.index + 1 < _pouch.Count) ? FindFlat(Zone.Pouch, cur.index + 1) : _focus;
                    if (dy < 0)
                    {
                        if (r > 0) return FindFlat(Zone.Pouch, (r - 1) * PouchCols + c);
                        if (_consumables.Count > 0) return FindFlat(Zone.Consumable, _consumables.Count - 1);
                        return FirstOf(Zone.Die, Zone.Weapon) is int u3 && u3 >= 0 ? u3 : _focus;
                    }
                    if (dy > 0)
                    {
                        int nxt = (r + 1) * PouchCols + c;
                        if (nxt < _pouch.Count) return FindFlat(Zone.Pouch, nxt);
                        return _focus;
                    }
                    return _focus;
                }
            }
            return _focus;
        }

        private int FirstOf(params Zone[] zones)
        {
            for (int i = 0; i < zones.Length; i++)
            {
                int f = FindFlat(zones[i], 0);
                if (f >= 0) return f;
            }
            return -1;
        }

        // ============================================================
        //  Kenney モジュール描画プリミティブ (1×1 ピクセル厳密 9-slice)
        // ============================================================

        private bool DrawSlot(KitPix p, int x, int y, int w, int h, ItemCardInfo card,
                              bool focused, bool hovered, bool isWeapon, bool velvet, int glintTick, bool advised = false)
        {
            bool glint = false;
            var bg = velvet ? _sSlotDie : card != null ? _sSlotOcc : _sSlotEmp;
            DrawPanel9(p, x, y, w, h, bg, 4, false);

            if (card != null)
            {
                var ic = card.iconId != null ? Game2DKit.ItemIcon(card.iconId) : null;
                var fr = card.rarity >= 0 ? Game2DKit.RarityFrame((ItemSystem.ItemRarity)card.rarity) : null;
                if (isWeapon)
                {
                    if (ic != null) p.Sprite(ic, x + (w - 32) / 2, y + (h - 32) / 2, 32, 32);
                    else if (!string.IsNullOrEmpty(card.glyph))
                        DrawTextOutline(p, card.glyph, x + (w - Game2DJpFont.Width(card.glyph)) / 2, y + (h - Game2DJpFont.Cell) / 2, CInk);
                    if (fr != null)
                    {
                        p.Sprite(fr, x + 1, y + 1, w - 2, h - 2);
                        if (card.rarity == (int)ItemSystem.ItemRarity.LEGENDARY)
                        {
                            // 武器枠 (36×36 = 18×18 の 2 倍) にも控えめな伝説ハイライトを回す
                            int step = glintTick & 15;
                            int gx = x + 1 + ((step * 5) % (w - 6));
                            p.Rect(gx, y + 1, 3, 2, CBrassSpec);
                            glint = true;
                        }
                    }
                }
                else
                {
                    if (ic != null) p.Sprite(ic, x + (w - 16) / 2, y + (h - 16) / 2, 16, 16);
                    else if (!string.IsNullOrEmpty(card.glyph))
                        DrawTextOutline(p, card.glyph, x + (w - Game2DJpFont.Width(card.glyph)) / 2, y + (h - Game2DJpFont.Cell) / 2, velvet ? Game2DKit.Ivory : CInk);
                    if (fr != null)
                    {
                        int fx = x + (w - 18) / 2, fy = y + (h - 18) / 2;
                        p.Sprite(fr, fx, fy, 18, 18);
                        if (card.rarity == (int)ItemSystem.ItemRarity.LEGENDARY) { Game2DKit.FrameGlint(p, fr, fx, fy, glintTick); glint = true; }
                    }
                    if (card.count >= 2)
                    {
                        string ns = ItemCardInfo.CountLabel(card.count, 16, Game2DJpFont.Advance);
                        if (ns != null)
                        {
                            int nw = Game2DJpFont.Width(ns);
                            DrawTextOutline(p, ns, x + w - 2 - nw, y + h - 12, new Color32(250, 244, 224, 255));
                        }
                        else p.Rect(x + w - 5, y + h - 5, 3, 3, CAmber);
                    }
                }
            }

            if (advised)
            {
                if (!focused) p.Ticks(x - 1, y - 1, w + 2, h + 2, VAdviceCol, 4);
                else p.Rect(x + w - 3, y + 1, 2, 2, VAdviceCol);
            }

            if (focused)
            {
                StrokeRect(p, x - 1, y - 1, w + 2, h + 2, CAmber);
                p.Set(x - 1, y - 1, CBrassSpec); p.Set(x + w, y - 1, CBrassSpec);
                p.Set(x - 1, y + h, CBrassSpec); p.Set(x + w, y + h, CBrassSpec);
            }
            else if (hovered)
            {
                StrokeRect(p, x - 1, y - 1, w + 2, h + 2, CInk);
            }
            return glint;
        }

        private void DrawSectionHeader(KitPix p, int x, int y, int w, string title, string countStr)
        {
            string full = title + " " + countStr;
            int pw = Game2DJpFont.Width(full) + 12;
            DrawPanel9(p, x, y, pw, 13, _sTag, 4, false);
            int nx = DrawTextOutline(p, title, x + 6, y, CAmber);
            DrawTextOutline(p, " " + countStr, x + 6 + nx, y, CInk);
            DrawStitchLine(p, x + pw + 4, x + w, y + 6, CStitch);
            BlendRect(p, x + pw + 4, y + 7, Mathf.Max(0, x + w - (x + pw + 4)), 1, new Color32(26, 16, 12, 140));
        }

        private static void DrawBrassScrollbar(KitPix p, int x, int y, int h, int top, int vis, int total)
        {
            p.Rect(x, y, 6, h, CScrollBg);
            StrokeRect(p, x, y, 6, h, COut);
            int innerH = h - 2;
            if (total <= vis)
            {
                // 全件収まっている時は控えめな全高バー
                p.Rect(x + 1, y + 1, 4, innerH, new Color32(72, 52, 30, 255));
                p.Rect(x + 1, y + 1, 1, innerH, new Color32(108, 82, 46, 255));
                return;
            }
            int thumbH = Mathf.Max(14, innerH * vis / total);
            int maxTop = Mathf.Max(1, total - vis);
            int thumbY = y + 1 + (innerH - thumbH) * top / maxTop;
            p.Rect(x + 1, thumbY, 4, thumbH, CBrassMid);
            p.Rect(x + 1, thumbY, 1, thumbH, CBrassHi);
            p.Rect(x + 4, thumbY, 1, thumbH, CBrassDk);
        }

        private static void DrawMiniScrollbar(KitPix p, int x, int y, int h, int top, int vis, int total)
        {
            BlendRect(p, x, y, 2, h, CScrollBg);
            if (total <= vis) { BlendRect(p, x, y, 2, h, CScrollTrk); return; }
            int thumbH = Mathf.Max(12, h * vis / total);
            int maxTop = Mathf.Max(1, total - vis);
            int thumbY = y + (h - thumbH) * top / maxTop;
            p.Rect(x, thumbY, 2, thumbH, CBrassMid);
            p.Rect(x, thumbY, 1, thumbH, CBrassHi);
        }

        private void DrawVerticalStrap(KitPix p, int x, int y, int h, bool capTop, bool capBot, int buckleY, bool lightTop)
        {
            BlendRect(p, x + 1, y + 1, 8, h, new Color32(10, 6, 6, 115));
            int curY = y;
            if (capTop)
            {
                var topSrc = lightTop ? _sStrapTop : _sStrapTopDk;
                if (topSrc != null) BlitSub(p, topSrc, 0, 0, 8, Mathf.Min(8, h), x, curY);
                curY += 8;
            }
            int endY = y + h - (capBot ? 8 : 0);
            while (curY < endY)
            {
                int hh = Mathf.Min(4, endY - curY);
                if (_sStrapMid != null) BlitSub(p, _sStrapMid, 0, 0, 8, hh, x, curY);
                curY += hh;
            }
            if (capBot && _sStrapBot != null)
                BlitSub(p, _sStrapBot, 0, 0, 8, Mathf.Min(8, h), x, y + h - 8);

            if (buckleY >= 0 && _sBuckle != null)
            {
                BlendRect(p, x, buckleY + 1, 10, 10, new Color32(10, 6, 6, 120));
                BlitSub(p, _sBuckle, 0, 0, 10, 10, x - 1, buckleY);
                p.Rect(x + 2, buckleY + 3, 4, 4, new Color32(32, 20, 14, 255));
                p.Rect(x + 3, buckleY + 4, 2, 2, CBrassHi);
            }
        }

        private static void DrawBrassStud(KitPix p, int x, int y)
        {
            BlendRect(p, x + 1, y + 1, 6, 6, new Color32(10, 6, 6, 120));
            p.Rect(x, y, 6, 6, COut);
            p.Rect(x + 1, y + 1, 4, 4, CBrassMid);
            p.Rect(x + 1, y + 1, 2, 2, CBrassHi);
            p.Rect(x + 4, y + 4, 1, 1, CBrassDk);
        }

        private static void DrawStitchLine(KitPix p, int x0, int x1, int y, Color32 col)
        {
            for (int x = x0; x < x1; x += 4)
            {
                BlendPx(p, x, y, col);
                if (x + 1 < x1) BlendPx(p, x + 1, y, col);
            }
        }

        /// <summary>Kenney タイルの中央 2px ストリップを繰り返す 9-slice 描画 (角の金具・欠けを歪ませない)。</summary>
        private static void DrawPanel9(KitPix p, int ox, int oy, int dw, int dh, KitSrc s, int b, bool shadow)
        {
            if (dw <= 0 || dh <= 0) return;
            if (shadow) BlendRect(p, ox + 2, oy + 3, dw, dh, new Color32(8, 5, 6, 120));
            if (s == null) { p.DrawK5bFrame(ox, oy, dw, dh, Game2DKit.Off, CBrassMid, shadow: false); return; }
            int bX = Mathf.Min(b, dw / 2), bY = Mathf.Min(b, dh / 2);
            int sw = s.w, sh = s.h;
            int cx0 = sw / 2 - 1, cy0 = sh / 2 - 1;

            // 中央塗り (2×2 中心ピクセルを敷く)
            for (int y = bY; y < dh - bY; y++)
            {
                int sy = cy0 + ((y - bY) & 1);
                for (int x = bX; x < dw - bX; x++)
                    PutAlpha(p, ox + x, oy + y, s.px[sy * sw + cx0 + ((x - bX) & 1)]);
            }
            // 上下辺
            for (int x = bX; x < dw - bX; x++)
            {
                int sx = cx0 + ((x - bX) & 1);
                for (int j = 0; j < bY; j++)
                {
                    PutAlpha(p, ox + x, oy + j, s.px[j * sw + sx]);
                    PutAlpha(p, ox + x, oy + dh - bY + j, s.px[(sh - bY + j) * sw + sx]);
                }
            }
            // 左右辺
            for (int y = bY; y < dh - bY; y++)
            {
                int sy = cy0 + ((y - bY) & 1);
                for (int i = 0; i < bX; i++)
                {
                    PutAlpha(p, ox + i, oy + y, s.px[sy * sw + i]);
                    PutAlpha(p, ox + dw - bX + i, oy + y, s.px[sy * sw + sw - bX + i]);
                }
            }
            // 4 角
            BlitSub(p, s, 0, 0, bX, bY, ox, oy);
            BlitSub(p, s, sw - bX, 0, bX, bY, ox + dw - bX, oy);
            BlitSub(p, s, 0, sh - bY, bX, bY, ox, oy + dh - bY);
            BlitSub(p, s, sw - bX, sh - bY, bX, bY, ox + dw - bX, oy + dh - bY);
        }

        private static void BlitSub(KitPix p, KitSrc s, int sx, int sy, int w, int h, int dx, int dy)
        {
            for (int j = 0; j < h; j++)
            {
                int srcY = sy + j; if (srcY < 0 || srcY >= s.h) continue;
                int row = srcY * s.w;
                for (int i = 0; i < w; i++)
                {
                    int srcX = sx + i; if (srcX < 0 || srcX >= s.w) continue;
                    PutAlpha(p, dx + i, dy + j, s.px[row + srcX]);
                }
            }
        }

        private static void PutAlpha(KitPix p, int x, int y, Color32 c)
        {
            if (c.a < 8 || x < 0 || y < 0 || x >= p.w || y >= p.h) return;
            if (c.a >= 250) { p.Set(x, y, new Color32(c.r, c.g, c.b, 255)); return; }
            BlendPx(p, x, y, c);
        }

        private static void BlendPx(KitPix p, int x, int y, Color32 c)
        {
            if (c.a == 0 || x < 0 || y < 0 || x >= p.w || y >= p.h) return;
            int idx = (p.h - 1 - y) * p.w + x;
            var d = p.px[idx];
            int a = c.a, ia = 255 - a;
            p.px[idx] = new Color32(
                (byte)((d.r * ia + c.r * a) / 255),
                (byte)((d.g * ia + c.g * a) / 255),
                (byte)((d.b * ia + c.b * a) / 255),
                255);
        }

        private static void BlendRect(KitPix p, int x, int y, int w, int h, Color32 c)
        {
            int x0 = Mathf.Max(0, x), y0 = Mathf.Max(0, y);
            int x1 = Mathf.Min(p.w, x + w), y1 = Mathf.Min(p.h, y + h);
            for (int yy = y0; yy < y1; yy++)
                for (int xx = x0; xx < x1; xx++)
                    BlendPx(p, xx, yy, c);
        }

        private static void StrokeRect(KitPix p, int x, int y, int w, int h, Color32 c)
        {
            p.Rect(x, y, w, 1, c);
            p.Rect(x, y + h - 1, w, 1, c);
            p.Rect(x, y, 1, h, c);
            p.Rect(x + w - 1, y, 1, h, c);
        }

        private static int DrawTextOutline(KitPix p, string s, int x, int y, Color32 col)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            Game2DJpFont.Draw(p, s, x - 1, y, COut);
            Game2DJpFont.Draw(p, s, x + 1, y, COut);
            Game2DJpFont.Draw(p, s, x, y - 1, COut);
            Game2DJpFont.Draw(p, s, x, y + 1, COut);
            Game2DJpFont.Draw(p, s, x + 1, y + 1, COut);
            return Game2DJpFont.Draw(p, s, x, y, col);
        }

        private static bool Contains(RectInt r, int x, int y)
            => r.width > 0 && r.height > 0 && x >= r.x && x < r.x + r.width && y >= r.y && y < r.y + r.height;

        private static float EaseOutCubic(float t)
        {
            float u = 1f - Mathf.Clamp01(t);
            return 1f - u * u * u;
        }

        // ============================================================
        //  〈門〉② 秘宝奉納ハイブリッド描画（10 構成 ＋ B4 無枠ヘアライン儀式帯）
        //  左旅装袋は DrawBackpack をそのまま共有し、上部ヘッダと右カラムのみ黒銀・白銀無枠で描く。
        // ============================================================

        private bool DrawGateOfferHybrid(KitPix p, int glintTick)
        {
            bool glint = false;

            // 1) 暗転した bg_floor7 全面 ＋ 右半分の黒鉛スクリム
            DrawGateOfferBackdrop(p, _gateOffer.backdrop);

            // 2) 上部黒銀・白銀ヘッダ (y=0..19・旅装袋ショルダーベルト上端 y=22 と 2px 分離)
            DrawGateOfferTopHeader(p);

            // 3) 左側旅装袋 (既存 InventoryGridView.DrawBackpack と 100% 共有)
            glint |= DrawBackpack(p, 1f, glintTick);

            // 4) 右側白銀無枠カラム (x=286..468, w=182) ＋ B4 無枠ヘアライン儀式帯ボタン
            glint |= DrawGateOfferRightPane(p, glintTick);

            // 5) 下部操作案内 (y=256・旅装袋下端 y=246 の下に余裕をもって配置)
            string hint = _detailPages > 1
                ? "矢印 選ぶ   Enter 捧げる   Tab 簡易・詳細   Space 頁   Esc 戻る"
                : "矢印 選ぶ   Enter 捧げる   Tab 簡易・詳細   Esc 戻る";
            DrawTextOutlineVoid(p, hint, 12, 256, VHintCol);
            return glint;
        }

        private static void DrawGateOfferBackdrop(KitPix p, string backdropName)
        {
            string key = string.IsNullOrEmpty(backdropName) ? "bg_floor7" : backdropName;
            int w = p.w, h = p.h;
            if (_cachedGateBgPx == null || _cachedGateBgKey != key || _cachedGateBgPx.Length != w * h)
            {
                _cachedGateBgKey = key;
                _cachedGateBgPx = new Color32[w * h];
                var src = BattleBackdrops.Load(key);
                bool hasSrc = src != null && w == BattleBackdrops.W && h == BattleBackdrops.H;
                for (int y = 0; y < h; y++)
                {
                    float dy = (y - h * 0.50f) / (h * 0.54f);
                    float topDim = y < 19 ? 0.20f : 0f;
                    float botDim = y >= 250 ? 0.16f : 0f;
                    int dstRow = (h - 1 - y) * w;
                    int srcRow = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        byte sr = 18, sg = 24, sb = 32;
                        if (hasSrc)
                        {
                            uint v = src[srcRow + x];
                            sr = (byte)v;
                            sg = (byte)(v >> 8);
                            sb = (byte)(v >> 16);
                        }
                        float dx = (x - w * 0.40f) / (w * 0.60f);
                        float dist = Mathf.Min(1f, Mathf.Sqrt(dx * dx * 0.7f + dy * dy));
                        float rightVeil = Mathf.Clamp01((x - 266f) / 28f) * 0.24f;
                        float dim = Mathf.Min(0.93f, 0.68f + 0.14f * dist + rightVeil + topDim + botDim);
                        float inv = 1f - dim;
                        _cachedGateBgPx[dstRow + x] = new Color32(
                            (byte)(sr * inv + 7f * dim),
                            (byte)(sg * inv + 7f * dim),
                            (byte)(sb * inv + 13f * dim),
                            255);
                    }
                }
            }
            Array.Copy(_cachedGateBgPx, p.px, _cachedGateBgPx.Length);
        }

        private void DrawGateOfferTopHeader(KitPix p)
        {
            DrawCompassStarVoid(p, 16, 9);
            string title = string.IsNullOrEmpty(_gateOffer.title) ? "〈門〉 捧げる秘宝を選ぶ" : _gateOffer.title;
            DrawTextOutlineVoid(p, title, 27, 4, VAmberHi);

            const int ebw = 56, ebh = 15;
            const int ebx = 468 - ebw, eby = 2;
            _gateCancelBtnR = new RectInt(ebx, eby, ebw, ebh);
            int btnIdx = _hitBtns.Count;
            AddBtn(ebx, eby, ebw, ebh, "gate_cancel", "ESC 戻る", false);
            bool hov = _hoverBtn == btnIdx;

            BlendRect(p, ebx + 1, eby + 1, ebw - 2, ebh - 2, hov ? new Color32(34, 36, 58, 220) : new Color32(14, 14, 23, 185));
            StrokeRect(p, ebx, eby, ebw, ebh, hov ? VGoldHi : new Color32(74, 78, 108, 255));
            const string escLbl = "ESC 戻る";
            DrawTextOutlineVoid(p, escLbl, ebx + (ebw - Game2DJpFont.Width(escLbl)) / 2, eby + 2, hov ? VSelBar : VDim);

            DrawFadingHRule(p, 10, 470, 19, VGoldDim, 20);
        }

        private bool DrawGateOfferRightPane(KitPix p, int glintTick)
        {
            const int rx = 286, rw = 182;
            const int hy = 32;
            bool glint = false;

            var card = Focused;
            if (card == null)
            {
                DrawTextOutlineVoid(p, "秘宝を選ぶとここに詳しく出る。", rx, hy + 16, VDim);
                _detailPages = 1;
                _detailPage = 0;
                DrawGateOfferButtonB4(p, rx, 223, rw, 22, false);
                return false;
            }

            // 4.1 見出し部 (y=32..68): 36×36 (16×16 厳密整数 2 倍 32×32 / 32×32 武器等倍 + 1px レア枠) + 2 段組み + [簡易|詳細]
            glint |= Draw2xRaritySlot(p, rx, hy, card, glintTick);

            int tx = rx + 36 + 8;   // x = 330, 幅 138px
            string nameClip = Game2DJpFont.Clip(card.name ?? "", rx + rw - tx);
            DrawTextOutlineVoid(p, nameClip, tx, hy + 3, VSelBar);

            // [簡易 | 詳細] トグル (下段右・x=415..468, y=51..66)
            const int togHalf = 26, togH = 15;
            const int togW = togHalf * 2 + 1;   // 53px
            int togX = rx + rw - togW;          // 415
            int togY = hy + 19;                 // 51
            bool simple = ItemCardInfo.SimpleDescMode;
            _toggleR = new RectInt(togX, togY, togW, togH);
            _toggleSimR = new RectInt(togX, togY, togHalf, togH);
            _toggleDetR = new RectInt(togX + togHalf + 1, togY, togHalf, togH);

            BlendRect(p, togX, togY, togW, togH, new Color32(13, 14, 22, 200));
            StrokeRect(p, togX, togY, togW, togH, _hoverToggle ? VGoldHi : VGoldDim);
            if (simple) p.Rect(togX + 1, togY + 1, togHalf - 1, togH - 2, VSel);
            else p.Rect(togX + togHalf + 1, togY + 1, togHalf - 1, togH - 2, VSel);
            p.Rect(togX + togHalf, togY + 1, 1, togH - 2, VGoldDim);
            Game2DJpFont.Draw(p, "簡易", togX + (togHalf - Game2DJpFont.Width("簡易")) / 2, togY + 2, simple ? VSelBar : VDim);
            Game2DJpFont.Draw(p, "詳細", togX + togHalf + 1 + (togHalf - Game2DJpFont.Width("詳細")) / 2, togY + 2, !simple ? VSelBar : VDim);

            // 下段左: 種別/軸・レア度
            string subMeta = BuildGateSubMeta(card, out Color32 subCol);
            int subMaxW = Mathf.Max(20, togX - 4 - tx);
            DrawTextOutlineVoid(p, Game2DJpFont.Clip(subMeta, subMaxW), tx, hy + 20, subCol);

            // 4.2 効果本文 (y=78..134・実 ActiveDescription・TermText 用語下線＋ホバー対応・長文時は 4 行/頁で頁送り)
            const int bodyY = 78;
            const int bodyH = 56;
            _folioBodyR = new RectInt(rx, bodyY - 3, rw, bodyH + 7);
            string desc = card.ActiveDescription;
            if (string.IsNullOrEmpty(desc)) desc = !string.IsNullOrEmpty(card.flavor) ? card.flavor : (!string.IsNullOrEmpty(card.mark) ? card.mark : "特別な効果は記されていない。");
            var descLines = JpTextLayout.Lines(desc, rw, Game2DJpFont.Advance);
            bool paged = descLines.Count > 4;
            int lineStep = paged ? 13 : Game2DJpFont.LineH;
            int startY = paged ? 75 : bodyY;
            const int perPage = 4;
            _detailPages = Mathf.Max(1, (descLines.Count + perPage - 1) / perPage);
            _detailPage = Mathf.Clamp(_detailPage, 0, _detailPages - 1);

            int startIdx = _detailPage * perPage;
            bool inParen = false;
            for (int i = 0; i < startIdx && i < descLines.Count; i++)
                UpdateParenState(descLines[i], ref inParen);

            for (int row = 0; row < perPage && startIdx + row < descLines.Count; row++)
            {
                string ln = descLines[startIdx + row];
                int yy = startY + row * lineStep;
                DrawTermLineVoid(p, ln, rx, yy, VInk, VDim, ref inParen, _terms);
            }
            if (_detailPages > 1)
            {
                string pm = (_detailPage + 1) + "/" + _detailPages;
                DrawTextOutlineVoid(p, pm, rx + rw - Game2DJpFont.Width(pm), 129, VDim);
            }

            // 4.3 区切り線 (y=144): 1px 白銀フェードヘアライン ＋ 中央コンパス星ダイヤ
            const int divY = 144;
            int midX = rx + rw / 2;
            DrawFadingHRule(p, rx, midX - 8, divY, VGoldDim, 14);
            DrawFadingHRule(p, midX + 9, rx + rw, divY, VGoldDim, 14);
            DrawDiamondDot(p, midX, divY, VGoldDim, VGoldHi);

            // 4.4 加護欄 (y=156..212)
            bool canOffer = CanOfferFocused(out _);
            if (canOffer)
            {
                int bxEnd = rx + DrawTextOutlineVoid(p, "完全な起動", rx, 156, VBoonAcc);
                DrawTextOutlineVoid(p, "決戦中の加護", bxEnd + 8, 156, VDim);

                string boonText = _gateOffer.describeBoon != null ? _gateOffer.describeBoon(card) : "";
                var boonLines = WrapBoonLines(boonText, rw);
                int bStep = boonLines.Count <= 2 ? 15 : 13;
                int bStartY = boonLines.Count <= 2 ? 175 : 172;
                int maxBoonLines = Mathf.Min(3, boonLines.Count);
                for (int k = 0; k < maxBoonLines; k++)
                    DrawTextOutlineVoid(p, Game2DJpFont.Clip(boonLines[k], rw), rx, bStartY + k * bStep, VSelBar);
            }
            else
            {
                string noMsg = card.kind == ItemCardInfo.Kind.Relic
                    ? "この品は〈門〉へ捧げられない"
                    : "秘宝のみ〈門〉へ捧げられる";
                var msgLines = JpTextLayout.Lines(noMsg, rw, Game2DJpFont.Advance);
                for (int k = 0; k < msgLines.Count && k < 2; k++)
                    DrawTextOutlineVoid(p, msgLines[k], rx, 174 + k * 15, VDim);
            }

            // 4.5 下部確定ボタン B4（無枠ヘアライン儀式帯・単体配置・x=286..468, y=223..245）
            DrawGateOfferButtonB4(p, rx, 223, rw, 22, canOffer);
            return glint;
        }

        private void DrawGateOfferButtonB4(KitPix p, int x, int y, int w, int h, bool enabled)
        {
            _gateOfferBtnR = new RectInt(x, y, w, h);
            int btnIdx = _hitBtns.Count;
            AddBtn(x, y, w, h, "gate_offer", "この秘宝を捧げる", enabled);
            bool lit = enabled && _hoverBtn == btnIdx;

            float midX = x + w * 0.5f;
            float halfW = Mathf.Max(1f, w * 0.5f);

            // 中央淡光帯 (y+1 .. y+h-2, 左右端へ向かってフェード)
            Color32 bandCol = !enabled
                ? new Color32(22, 24, 38, 255)
                : (lit ? new Color32(76, 86, 140, 255) : new Color32(46, 54, 90, 255));
            int bandMaxA = !enabled ? 44 : (lit ? 162 : 112);
            for (int px = x; px < x + w; px++)
            {
                float u = Mathf.Clamp01(1f - Mathf.Abs((px + 0.5f - midX) / halfW));
                int a = Mathf.RoundToInt(bandMaxA * u);
                if (a <= 0) continue;
                var c = new Color32(bandCol.r, bandCol.g, bandCol.b, (byte)a);
                for (int py = y + 1; py < y + h - 1; py++)
                    BlendPx(p, px, py, c);
            }

            // 上下フェード白銀 1px ヘアライン (y と y+h-1)
            Color32 lineCol = !enabled
                ? new Color32(86, 92, 126, 255)
                : (lit ? new Color32(250, 252, 255, 255) : new Color32(218, 224, 250, 255));
            int lineMaxA = !enabled ? 96 : (lit ? 255 : 232);
            for (int px = x; px < x + w; px++)
            {
                float u = Mathf.Clamp01(1f - Mathf.Abs((px + 0.5f - midX) / halfW));
                int a = Mathf.RoundToInt(lineMaxA * u);
                if (a <= 0) continue;
                var c = new Color32(lineCol.r, lineCol.g, lineCol.b, (byte)a);
                BlendPx(p, px, y, c);
                BlendPx(p, px, y + h - 1, c);
            }

            // 中央テキスト「この秘宝を捧げる」
            const string label = "この秘宝を捧げる";
            int lw = Game2DJpFont.Width(label);
            int tx = x + (w - lw) / 2;
            int ty = y + (h - Game2DJpFont.Cell) / 2;
            Color32 inkCol = !enabled ? VFaint : (lit ? new Color32(255, 255, 255, 255) : new Color32(246, 248, 255, 255));
            DrawTextOutlineVoid(p, label, tx, ty, inkCol);

            // 左右コンパスダイヤ (3×3 十字)
            int cy = y + h / 2;
            int dLeft = Mathf.Max(x + 14, tx - 20);
            int dRight = Mathf.Min(x + w - 15, tx + lw + 20);
            Color32 dCore = !enabled ? new Color32(94, 100, 132, 255) : VSelBar;
            Color32 dArm = !enabled ? new Color32(58, 62, 86, 255) : (lit ? VGoldHi : new Color32(146, 154, 192, 255));
            DrawSmallCrossDiamond(p, dLeft, cy, dArm, dCore);
            DrawSmallCrossDiamond(p, dRight, cy, dArm, dCore);
        }

        private static string BuildGateSubMeta(ItemCardInfo card, out Color32 col)
        {
            col = RarityColVoid(card.rarity);
            if (card.kind == ItemCardInfo.Kind.Relic)
            {
                GateBoons.ResolveItem(card.key, out int rk, out int rt);
                if (card.rarity >= 0) return GateBoons.KindLabel(rk) + "・" + GateBoons.TierLabel(rt);
                col = VDim;
                return "秘宝";
            }
            if (card.kind == ItemCardInfo.Kind.Weapon)
            {
                if (!string.IsNullOrEmpty(card.family) && card.tier > 0) return card.family + "・段" + card.tier;
                return card.kindLabel ?? "武器";
            }
            if (card.kind == ItemCardInfo.Kind.Dice)
            {
                return card.rarity >= 0 ? "賽・" + GateBoons.TierLabel(card.rarity) : "賽";
            }
            string head = card.kindLabel ?? ItemCardInfo.KindNames[(int)card.kind];
            if (card.rarity >= 0) return head + "・" + GateBoons.TierLabel(card.rarity);
            col = VDim;
            return head;
        }

        private static Color32 RarityColVoid(int rarity)
        {
            switch (rarity)
            {
                case 3: return new Color32(222, 184, 248, 255);
                case 2: return new Color32(236, 198, 116, 255);
                case 1: return new Color32(196, 204, 224, 255);
                case 0: return new Color32(198, 154, 120, 255);
                default: return VDim;
            }
        }

        private static bool Draw2xRaritySlot(KitPix p, int sx, int sy, ItemCardInfo card, int glintTick)
        {
            BlendRect(p, sx + 1, sy + 1, 34, 34, new Color32(14, 15, 24, 212));
            Color32 hi, lo, corner;
            switch (card.rarity)
            {
                case 3:
                    hi = new Color32(222, 178, 255, 255); lo = new Color32(168, 126, 224, 255); corner = new Color32(255, 232, 186, 255);
                    break;
                case 2:
                    hi = new Color32(236, 196, 102, 255); lo = new Color32(170, 134, 58, 255); corner = new Color32(252, 228, 152, 255);
                    break;
                case 1:
                    hi = new Color32(188, 198, 222, 255); lo = new Color32(122, 130, 156, 255); corner = new Color32(220, 228, 246, 255);
                    break;
                case 0:
                    hi = new Color32(190, 136, 96, 255); lo = new Color32(126, 84, 56, 255); corner = new Color32(216, 164, 122, 255);
                    break;
                default:
                    hi = VGoldMid; lo = VGoldDim; corner = VGoldHi;
                    break;
            }
            p.Rect(sx, sy, 36, 1, hi);
            p.Rect(sx, sy, 1, 36, hi);
            p.Rect(sx, sy + 35, 36, 1, lo);
            p.Rect(sx + 35, sy, 1, 36, lo);
            p.Set(sx, sy, corner); p.Set(sx + 35, sy, corner);
            p.Set(sx, sy + 35, corner); p.Set(sx + 35, sy + 35, corner);

            var ic = card.iconId != null ? Game2DKit.ItemIcon(card.iconId) : null;
            if (ic != null)
            {
                // 16×16 素材は厳密整数 2 倍 (32×32)、32×32 武器は等倍 (32×32)
                p.Sprite(ic, sx + 2, sy + 2, 32, 32);
            }
            else if (!string.IsNullOrEmpty(card.glyph))
            {
                int gw = Game2DJpFont.WidthLarge(card.glyph, 2, 0);
                int gh = Game2DJpFont.Cell * 2;
                int gx = sx + (36 - gw) / 2;
                int gy = sy + (36 - gh) / 2;
                Game2DJpFont.DrawLarge(p, card.glyph, gx, gy, 2, 0, VInk);
            }

            if (card.rarity == (int)ItemSystem.ItemRarity.LEGENDARY)
            {
                int step = glintTick & 15;
                int gx = sx + 2 + ((step * 4) % 30);
                p.Rect(gx, sy, 3, 1, VSelBar);
                return true;
            }
            return false;
        }

        private static void UpdateParenState(string s, ref bool inParen)
        {
            if (string.IsNullOrEmpty(s)) return;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '（' || s[i] == '(') inParen = true;
                else if (s[i] == '）' || s[i] == ')') inParen = false;
            }
        }

        private static void DrawTermLineVoid(KitPix p, string ln, int x, int y, Color32 baseCol, Color32 dimCol, ref bool inParen, List<TermText.Hit> hits)
        {
            if (string.IsNullOrEmpty(ln)) return;
            int cx = x;
            foreach (var (text, term) in KeywordGlossary.Spans(ln))
            {
                if (term != null && !inParen)
                {
                    int w = DrawTextOutlineVoid(p, text, cx, y, TermText.Col);
                    if (hits != null)
                    {
                        TermText.DrawUnderline(p, cx, y, w);
                        hits.Add(new TermText.Hit { r = new RectInt(cx, y, w, Game2DJpFont.LineH), term = term });
                    }
                    cx += w;
                }
                else
                {
                    for (int i = 0; i < text.Length; i++)
                    {
                        char ch = text[i];
                        if (ch == '（' || ch == '(') inParen = true;
                        Color32 col = inParen ? dimCol : baseCol;
                        cx += DrawTextOutlineVoid(p, ch.ToString(), cx, y, col);
                        if (ch == '）' || ch == ')') inParen = false;
                    }
                }
            }
        }

        /// <summary>加護文言を「・」区切り優先で maxW 幅へ自然に折り返す（単節超過時は JpTextLayout へフォールバック）。</summary>
        public static List<string> WrapBoonLines(string boonText, int maxW)
        {
            var result = new List<string>(3);
            if (string.IsNullOrEmpty(boonText)) return result;
            var clauses = boonText.Split('・');
            string cur = "";
            for (int i = 0; i < clauses.Length; i++)
            {
                string cl = clauses[i];
                if (string.IsNullOrEmpty(cl)) continue;
                string cand = cur.Length == 0 ? cl : cur + "・" + cl;
                if (cur.Length > 0 && Game2DJpFont.Width(cand) > maxW)
                {
                    AppendBoonChunk(result, cur, maxW);
                    cur = cl;
                }
                else
                {
                    cur = cand;
                }
            }
            if (cur.Length > 0) AppendBoonChunk(result, cur, maxW);
            return result;
        }

        private static void AppendBoonChunk(List<string> dst, string chunk, int maxW)
        {
            if (Game2DJpFont.Width(chunk) <= maxW) { dst.Add(chunk); return; }
            var wrapped = JpTextLayout.Lines(chunk, maxW, Game2DJpFont.Advance);
            for (int i = 0; i < wrapped.Count; i++) dst.Add(wrapped[i]);
        }

        private static void DrawCompassStarVoid(KitPix p, int cx, int cy)
        {
            for (int d = -4; d <= 4; d++)
            {
                int ad = Mathf.Abs(d);
                Color32 c = ad <= 1 ? VGoldHi : (ad <= 2 ? VGoldMid : VGoldDim);
                p.Set(cx + d, cy, c);
                p.Set(cx, cy + d, c);
            }
            p.Set(cx - 1, cy - 1, VGoldMid); p.Set(cx + 1, cy - 1, VGoldMid);
            p.Set(cx - 1, cy + 1, VGoldMid); p.Set(cx + 1, cy + 1, VGoldMid);
            p.Set(cx, cy, VAmberHi);
        }

        private static void DrawFadingHRule(KitPix p, int x0, int x1, int y, Color32 col, int fade)
        {
            for (int x = x0; x < x1; x++)
            {
                int d = Mathf.Min(x - x0, x1 - 1 - x);
                int a = d >= fade ? 215 : 215 * (d + 1) / (fade + 1);
                BlendPx(p, x, y, new Color32(col.r, col.g, col.b, (byte)a));
            }
        }

        private static void DrawDiamondDot(KitPix p, int cx, int cy, Color32 colMid, Color32 colHi)
        {
            p.Set(cx, cy - 2, VGoldDim); p.Set(cx - 2, cy, VGoldDim); p.Set(cx + 2, cy, VGoldDim); p.Set(cx, cy + 2, VGoldDim);
            p.Set(cx, cy - 1, colMid); p.Set(cx - 1, cy, colMid); p.Set(cx + 1, cy, colMid); p.Set(cx, cy + 1, colMid);
            p.Set(cx, cy, colHi);
        }

        private static void DrawSmallCrossDiamond(KitPix p, int cx, int cy, Color32 arm, Color32 core)
        {
            p.Set(cx, cy - 1, arm);
            p.Set(cx, cy + 1, arm);
            p.Set(cx - 1, cy, arm);
            p.Set(cx + 1, cy, arm);
            p.Set(cx, cy, core);
        }

        private static int DrawTextOutlineVoid(KitPix p, string s, int x, int y, Color32 col)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            for (int oy = -1; oy <= 1; oy++)
                for (int ox = -1; ox <= 1; ox++)
                    if (ox != 0 || oy != 0)
                        Game2DJpFont.Draw(p, s, x + ox, y + oy, VRim);
            return Game2DJpFont.Draw(p, s, x, y, col);
        }
    }
}
