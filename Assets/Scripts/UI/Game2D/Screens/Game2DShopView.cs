using System.Collections.Generic;
using ItemSystem;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 枠なし全画面・一人称木製露店ショップ (<c>480×270</c>・<see cref="ScreenDef.bare"/> + <see cref="IModalCanvas"/>)。
    /// 上部の 3 タブ (<c>棚 / カード / 売る</c>) と所持状況、7 色・厳密 2×2 背景 (<c>shop_bg_shelf</c> / <c>shop_bg_counter</c>) 上の無枠商品・
    /// 2×2 レアリティ宝石入り値札、下段ベイの二面切替 (専用行商人台詞窓 ⇔ 品詳細)、および売買エフェクトを描画・操作する。
    /// </summary>
    public sealed class Game2DShopView : IModalCanvas
    {
        public const int TabShelf = 0;
        public const int TabCards = 1;
        public const int TabSell = 2;

        public const int ActionPack = -3;

        public sealed class ShelfEntry
        {
            public int col, row;
            public int actionId;          // 0..10 = ShopInventory slot index, -3 = 物資の包
            public string name, axis, kindLabel, groupLabel, priceText, detailPriceText, desc, simpleDesc, iconId, badgeText;
            public ItemRarity? rarity;
            public bool soldOut, disabled, isSupply, advised;
        }

        public sealed class CardEntry
        {
            public int slotIndex;
            public CombatSystem.TerminalKind kind;
            public string id, name, kindLabel, marksText, shortEffect, priceText, desc;
            public Color32 kindColor;
            public bool rare, soldOut, disabled, advised;
        }

        public sealed class SellRowEntry
        {
            public int pageLocalIndex;
            public string name, baseName, kindLabel, priceText, desc, simpleDesc, iconId;
            public ItemRarity? rarity;
            public bool advised;
        }

        public sealed class ActionBtn
        {
            public string label, value, action, tip;
            public bool left, primary, disabled, selValue, rerollMark, danger, advised;
        }

        // ── 外部 (Game2DPhaseScreens) から流し込む状態 ──
        public int tab;
        public int sel = -1;
        public int coins, provision, provisionCap, deckCount;
        public string kwLabel, kwTip;
        public bool kwLocked;
        public string adviceBanner;
        public int sellPage, sellPages, sellTotalCount;

        public string merchantSpeaker = "行商人";
        public string merchantLine = "";
        public bool dialogueWarn;

        public readonly List<ShelfEntry> shelfItems = new List<ShelfEntry>();
        public readonly List<CardEntry> cardItems = new List<CardEntry>();
        public readonly List<SellRowEntry> sellItems = new List<SellRowEntry>();
        public readonly List<ActionBtn> buttons = new List<ActionBtn>();

        public System.Action<int> onTab;
        public System.Action<string, int> onAction;
        public System.Action<int> onDoubleClick;

        // ── 内部 UI / 演出状態 ──
        private bool _showDialogue = true;
        private bool _suppressHoverUntilMove;
        private Vector2 _suppressMousePos;
        private Vector2 _lastPointerLocal;
        private bool _lastPointerInside;

        private int _hoverTab = -1;
        private int _hoverItem = -1;
        private int _hoverBtn = -1;
        private bool _hoverKw, _hoverDeck, _hoverDescToggle, _hoverShopHelp, _hoverKwHelp;
        private string _termHover;
        private RectInt _termHoverAt;

        private const float DoubleClickSec = 0.35f;
        private int _lastClickIdx = -1;
        private float _lastClickTime = -10f;

        private readonly List<RectInt> _tabR = new List<RectInt>(3);
        private readonly List<RectInt> _itemR = new List<RectInt>(12);
        private readonly List<RectInt> _itemFxR = new List<RectInt>(12);
        private readonly List<RectInt> _btnR = new List<RectInt>(6);
        private readonly List<TermText.Hit> _termHits = new List<TermText.Hit>(16);
        private RectInt _kwR, _goldPillR, _deckPillR, _bottomBayR, _descToggleR, _shopHelpR, _kwHelpR;

        /// <summary>手引きスポットライト用: 上帯「出現」ピルの矩形。</summary>
        public RectInt? KwFocusRect => _kwR.width > 0 ? (RectInt?)_kwR : null;
        /// <summary>手引きスポットライト用: 上帯タブ群 (棚/カード/売る) の矩形。</summary>
        public RectInt? TabsFocusRect => _tabR.Count > 0
            ? (RectInt?)new RectInt(_tabR[0].x, _tabR[0].y, _tabR[_tabR.Count - 1].xMax - _tabR[0].x, _tabR[0].height)
            : null;

        // ── 売買演出 (BuyFx / SellFx) ──
        private const float FxTickSec = 0.033f;
        private float _buyT0 = -1f;
        private RectInt _buyRect;
        private int _buyTab, _buyGoldBefore, _buySpent, _buyDeckBefore, _buyTickSeen;
        private bool _buyFlyDeck;
        private Color32[] _buyCardArt;

        private float _sellT0 = -1f;
        private RectInt _sellRect;
        private int _sellTab, _sellGoldBefore, _sellGain, _sellCoins, _sellTickSeen;

        private const int BuyFxLen = 12, FlyFrom = 3, FlyLen = 9, FlyGlow = 8;
        private const int SellGap = 2, SellFly = 10, SellMaxCoins = 8;

        // ── 承認済み v9b カラーパレット & 2×2 レアリティ宝石定義 ──
        private static readonly RectInt MerchantFaceCrop = new RectInt(23, 0, 22, 22);
        private static readonly string[] TabLabels = { "棚", "カード", "売る" };
        private static readonly string[] CoinGlyph = { "..###..", ".#####.", "##.#.##", "##.#.##", "##.#.##", ".#####.", "..###.." };
        private static readonly Color32 CoinLo = new Color32(0x6b, 0x5a, 0x1e, 255);
        private static readonly Color32 FlashCol = new Color32(0xff, 0xf8, 0xd8, 255);
        private static readonly Color32 HaloGold = new Color32(0xff, 0xd8, 0x58, 255);
        private static readonly Color32 AdviceInk = new Color32(0x58, 0xe0, 0xf0, 255);
        private static readonly Color32 AdviceBack = new Color32(0x06, 0x1c, 0x24, 255);
        private static readonly Color32 ShadowTint = new Color32(8, 5, 6, 255);
        private static readonly Color32 SoldSmudge = new Color32(10, 8, 10, 255);
        private static readonly Color32 DialogueBody = new Color32(24, 19, 16, 255);
        private static readonly Color32 PortraitBack = new Color32(14, 11, 13, 255);
        private static readonly Color32 DangerBody = new Color32(0x48, 0x1c, 0x16, 255);

        private static readonly Color32 NameBronze = new Color32(216, 156, 104, 255);
        private static readonly Color32 NameSilver = new Color32(212, 224, 232, 255);
        private static readonly Color32 NameGold = new Color32(242, 200, 80, 255);
        private static readonly Color32 NameLegendary = new Color32(232, 156, 255, 255);
        private static readonly Color32 TabIdleInk = new Color32(198, 186, 164, 255);
        private static readonly Color32 ShelfHeadingCol = new Color32(212, 198, 172, 255);
        private static readonly Color32 HintSubCol = new Color32(198, 186, 164, 255);
        private static readonly Color32 BtnDisabledInk = new Color32(158, 148, 132, 255);

        private static readonly string[] GemFacet = { ".OOO.", "OHLDO", "OLCMO", "ODMSO", ".OOO." };

        private struct GemPal
        {
            public Color32 o, h, l, m, c, d, s;
        }

        private static readonly GemPal GemBronze = new GemPal
        {
            o = new Color32(28, 12, 8, 255), h = new Color32(248, 214, 180, 255), l = new Color32(214, 152, 106, 255),
            m = new Color32(168, 108, 66, 255), c = new Color32(190, 128, 82, 255), d = new Color32(120, 72, 40, 255),
            s = new Color32(80, 32, 18, 255),
        };
        private static readonly GemPal GemSilver = new GemPal
        {
            o = new Color32(20, 24, 34, 255), h = new Color32(248, 252, 255, 255), l = new Color32(208, 220, 238, 255),
            m = new Color32(150, 164, 186, 255), c = new Color32(182, 196, 216, 255), d = new Color32(96, 108, 128, 255),
            s = new Color32(56, 64, 82, 255),
        };
        private static readonly GemPal GemGold = new GemPal
        {
            o = new Color32(34, 20, 6, 255), h = new Color32(255, 252, 224, 255), l = new Color32(252, 228, 122, 255),
            m = new Color32(222, 174, 56, 255), c = new Color32(246, 208, 88, 255), d = new Color32(162, 112, 34, 255),
            s = new Color32(98, 58, 16, 255),
        };
        private static readonly GemPal GemLegendary = new GemPal
        {
            o = new Color32(34, 14, 48, 255), h = new Color32(255, 255, 255, 255), l = new Color32(176, 242, 255, 255),
            m = new Color32(236, 152, 255, 255), c = new Color32(218, 126, 255, 255), d = new Color32(140, 84, 226, 255),
            s = new Color32(86, 40, 138, 255),
        };

        /// <summary>新規入店時の初期化。初回は下段ベイに行商人台詞窓を展開し、棚アイテムを邪魔しない。</summary>
        public void ResetForVisit(string welcomeLine)
        {
            tab = TabShelf;
            sel = -1;
            _hoverTab = _hoverItem = _hoverBtn = -1;
            _hoverKw = _hoverDeck = _hoverShopHelp = _hoverKwHelp = false;
            _termHover = null;
            _buyT0 = _sellT0 = -1f;
            ResetDoubleClick();
            ShowDialogue(welcomeLine, false);
        }

        /// <summary>タブ切替時の選択・ホバー初期化。</summary>
        public void ResetForTab(int newTab)
        {
            tab = newTab;
            _hoverItem = -1;
            _termHover = null;
            _suppressHoverUntilMove = false;
            _buyT0 = -1f;
            _sellT0 = -1f;
            ResetDoubleClick();
            _showDialogue = false;
            sel = FirstSelectableIndex();
        }

        /// <summary>下段ベイを行商人の台詞窓へ切り替え、次の品ホバー・選択まで台詞を見せる。</summary>
        public void ShowDialogue(string line, bool warn = false)
        {
            merchantLine = line ?? "";
            dialogueWarn = warn;
            _showDialogue = true;
            if (_lastPointerInside && _hoverItem >= 0)
            {
                _suppressHoverUntilMove = true;
                _suppressMousePos = _lastPointerLocal;
            }
        }

        /// <summary>下段ベイを品詳細モードへ強制切替する (QA・検証用)。</summary>
        public void ShowDetailFor(int index)
        {
            sel = index;
            _showDialogue = false;
            _suppressHoverUntilMove = false;
        }

        public bool IsDialogueVisible => _showDialogue;

        public void ResetDoubleClick()
        {
            _lastClickIdx = -1;
            _lastClickTime = -10f;
        }

        /// <summary>購入演出を開始する (購入直前のスロット矩形から火花・カード飛行・所持金減算)。</summary>
        public void PlayBuyFx(int itemIdx, int goldBefore, int spent, bool flyToDeck = false, int deckBefore = 0, string cardId = null)
        {
            _buyTab = tab;
            _buyRect = itemIdx >= 0 && itemIdx < _itemFxR.Count ? _itemFxR[itemIdx] : new RectInt(224, 110, 32, 32);
            _buyGoldBefore = goldBefore;
            _buySpent = Mathf.Max(0, spent);
            _buyFlyDeck = flyToDeck;
            _buyDeckBefore = deckBefore;
            _buyCardArt = flyToDeck && !string.IsNullOrEmpty(cardId) ? Game2DBattleLcd.CardArt(cardId) : null;
            _buyT0 = Time.unscaledTime;
            _buyTickSeen = -1;
        }

        /// <summary>売却演出を開始する (売却行から硬貨が所持金ピルへ飛び、着弾ごとに増加)。</summary>
        public void PlaySellFx(int itemIdx, int goldBefore, int gain)
        {
            _sellTab = tab;
            _sellRect = itemIdx >= 0 && itemIdx < _itemFxR.Count ? _itemFxR[itemIdx] : new RectInt(180, 80, 160, 21);
            _sellGoldBefore = goldBefore;
            _sellGain = Mathf.Max(0, gain);
            _sellCoins = Mathf.Clamp(gain, gain > 0 ? 1 : 0, SellMaxCoins);
            _sellT0 = Time.unscaledTime;
            _sellTickSeen = -1;
        }

        public int CurrentCount => tab == TabShelf ? shelfItems.Count : tab == TabCards ? cardItems.Count : sellItems.Count;

        public void ClampSelection()
        {
            int n = CurrentCount;
            if (n <= 0) { sel = -1; return; }
            if (sel >= n) sel = n - 1;
            if (tab != TabShelf && sel < 0) sel = 0;
        }

        private int FirstSelectableIndex()
        {
            if (tab == TabShelf)
            {
                for (int i = 0; i < shelfItems.Count; i++) if (!shelfItems[i].soldOut) return i;
                return shelfItems.Count > 0 ? 0 : -1;
            }
            if (tab == TabCards)
            {
                for (int i = 0; i < cardItems.Count; i++) if (!cardItems[i].soldOut) return i;
                return cardItems.Count > 0 ? 0 : -1;
            }
            return sellItems.Count > 0 ? 0 : -1;
        }

        private int FocusIndex
        {
            get
            {
                int n = CurrentCount;
                if (n <= 0) return -1;
                if (!_suppressHoverUntilMove && _hoverItem >= 0 && _hoverItem < n) return _hoverItem;
                return sel >= 0 && sel < n ? sel : -1;
            }
        }

        private static int Dy(int h) => (h - Game2DJpFont.Cell + 1) / 2;

        // ============================================================
        //  描画
        // ============================================================

        public bool Draw(KitPix p, RectInt area, int glintTick)
        {
            bool glint = false;
            _tabR.Clear();
            _itemR.Clear();
            _itemFxR.Clear();
            _btnR.Clear();
            _termHits.Clear();
            _kwR = _goldPillR = _deckPillR = _shopHelpR = _kwHelpR = default;

            // 1. 7 色・厳密 2×2 背景 (棚タブのみ上段木棚あり、カード・売るはカウンターのみ)
            var bg = Game2DKit.Art(tab == TabShelf ? "shop_bg_shelf" : "shop_bg_counter");
            if (bg != null) p.Sprite(bg, 0, 0, p.w, p.h);
            else p.Rect(0, 0, p.w, p.h, new Color32(15, 14, 20, 255));

            // 2. 上段 HUD (タブ 3 つ + 右揃え所持状況)
            DrawTopHud(p);

            // 3. 中央コンテンツ
            if (tab == TabShelf) glint |= DrawShelf(p, glintTick);
            else if (tab == TabCards) glint |= DrawCards(p, glintTick);
            else glint |= DrawSell(p, glintTick);

            // 4. 下段ベイ (専用行商人台詞窓 ⇔ 品詳細・A-7 で 3 行説明の行間確保のため 176..234 へ拡張)
            _bottomBayR = new RectInt(16, 176, 448, 58);
            int focus = FocusIndex;
            if (_showDialogue || focus < 0)
                DrawDialogueBottomBay(p, CurrentCount > 0);
            else
                glint |= DrawDetailBottomBay(p, focus, glintTick);

            // 5. 最下段アクションボタン帯
            DrawBottomButtons(p);

            // 6. 売買演出オーバーレイ
            DrawFx(p);

            return glint;
        }

        public void DrawOverlay(KitPix p)
        {
            if (_termHover != null)
            {
                TermText.Tip(p, _termHover, _termHoverAt, allowLeftClick: true);
                return;
            }
            if (_hoverKw && !string.IsNullOrEmpty(kwTip) && _kwR.width > 0)
            {
                DrawKwBanner(p, kwTip, _kwR);
                return;
            }
            if (_hoverBtn >= 0 && _hoverBtn < buttons.Count && _hoverBtn < _btnR.Count)
            {
                string tip = buttons[_hoverBtn].tip;
                if (!string.IsNullOrEmpty(tip))
                    Game2DModal.ItemTip(p, SplitTip(tip), _btnR[_hoverBtn]);
            }
        }

        /// <summary>「出現」ホバー説明を HUD 直下の空き帯 (y=28..43) に 1 行コンパクト帯で表示し、上段秘宝の遮蔽を防ぐ (B-3)。</summary>
        private static void DrawKwBanner(KitPix p, string tip, RectInt anchor)
        {
            const int H = 15;
            int maxW = 448 - 12;
            string line = Game2DJpFont.Clip(tip, maxW);
            int w = Game2DJpFont.Width(line) + 12;
            int x = Mathf.Clamp(anchor.x + (anchor.width - w) / 2, 16, 464 - w);
            int y = anchor.yMax + 1;
            p.Box(x, y, w, H, new Color32(18, 16, 18, 255), Game2DKit.K5bGoldHi);
            int colon = line.IndexOf(": ");
            if (colon > 0)
            {
                string head = line.Substring(0, colon + 2);
                string rest = line.Substring(colon + 2);
                int hx = x + 6;
                hx += Game2DJpFont.Draw(p, head, hx, y + 2, Game2DKit.Amber);
                Game2DJpFont.Draw(p, rest, hx, y + 2, Game2DKit.Ivory);
            }
            else
            {
                Game2DJpFont.Draw(p, line, x + 6, y + 2, Game2DKit.Ivory);
            }
        }

        private static ModalItem SplitTip(string tip)
        {
            int k = tip.IndexOf(": ");
            return k > 0 ? new ModalItem { name = tip.Substring(0, k), desc = tip.Substring(k + 2) } : new ModalItem { name = tip };
        }

        // ── 上段 HUD ──

        private void DrawTopHud(KitPix p)
        {
            int tx = 16;
            for (int i = 0; i < TabLabels.Length; i++)
            {
                string label = TabLabels[i];
                int tw = Game2DJpFont.Width(label) + 16;
                var r = new RectInt(tx, 8, tw, 19);
                _tabR.Add(r);
                bool active = i == tab;
                bool hover = i == _hoverTab && !active;
                if (active)
                {
                    p.DrawK5bFrame(r.x, r.y, r.width, r.height, Game2DKit.GoBody, Game2DKit.K5bGoldHi, shadow: true);
                    Game2DJpFont.Draw(p, label, r.x + 8, r.y + 3, Game2DKit.Ivory);
                }
                else
                {
                    p.DrawK5bFrame(r.x, r.y, r.width, r.height, Game2DKit.Off, hover ? Game2DKit.K5bAmberHi : Game2DKit.K5bGoldMid, shadow: true);
                    Game2DJpFont.Draw(p, label, r.x + 8, r.y + 3, hover ? Game2DKit.Ivory : TabIdleInk);
                }
                tx += tw + 3;
            }

            _shopHelpR = new RectInt(tx + 1, 11, 12, 12);
            p.HelpChip(_shopHelpR, _hoverShopHelp);

            // 右端から所持金・物資・コンテキストピルを配置
            int xr = 464;
            int dispGold = coins;
            Color32 goldCol = Game2DKit.Gold;
            if (_sellT0 >= 0f)
            {
                int got = SellArrived(out bool flash);
                dispGold = _sellGoldBefore + (_sellCoins > 0 ? _sellGain * got / _sellCoins : _sellGain);
                if (flash) goldCol = FlashCol;
            }
            else if (_buyT0 >= 0f && BuyTick < BuyFxLen && _buySpent > 0)
            {
                dispGold = _buyGoldBefore - Mathf.Min(_buySpent, (BuyTick + 1) * Mathf.Max(1, (_buySpent + 7) / 8));
                goldCol = Game2DKit.Red;
            }

            string gStr = dispGold + "G";
            int gw = 12 + 4 + Game2DJpFont.Width(gStr) + 13;
            xr -= gw;
            _goldPillR = new RectInt(xr, 8, gw, 19);
            p.DrawK5bFrame(xr, 8, gw, 19, Game2DKit.Off, Game2DKit.K5bGoldMid, shadow: true);
            p.CoinIcon(xr + 6, 12);
            Game2DJpFont.Draw(p, gStr, xr + 21, 11, goldCol);
            xr -= 4;

            string pStr = provision + "/" + provisionCap;
            int pw = Game2DJpFont.Width("物資") + 4 + Game2DJpFont.Width(pStr) + 14;
            xr -= pw;
            p.DrawK5bFrame(xr, 8, pw, 19, Game2DKit.Off, Game2DKit.K5bGoldMid, shadow: true);
            int lx = xr + 7;
            lx += Game2DJpFont.Draw(p, "物資", lx, 11, Game2DKit.Dim) + 4;
            Game2DJpFont.Draw(p, pStr, lx, 11, Game2DKit.Ink);
            xr -= 4;

            int maxLeftW = Mathf.Max(40, xr - (_shopHelpR.xMax + 5));
            if (!string.IsNullOrEmpty(adviceBanner))
            {
                string adv = Game2DJpFont.Clip(adviceBanner, maxLeftW - 14 - Game2DJpFont.Width("ULTRA") - 4);
                int aw = Game2DJpFont.Width("ULTRA") + 4 + Game2DJpFont.Width(adv) + 14;
                xr -= aw;
                p.DrawK5bFrame(xr, 8, aw, 19, AdviceBack, AdviceInk, shadow: true);
                int ax = xr + 7;
                ax += Game2DJpFont.Draw(p, "ULTRA", ax, 11, AdviceInk) + 4;
                Game2DJpFont.Draw(p, adv, ax, 11, Game2DKit.Ivory);
            }
            else if (tab == TabShelf && !string.IsNullOrEmpty(kwLabel))
            {
                int lockW = kwLocked ? 10 : 0;
                const int HelpExtra = 13; // 隙間 2px + 11px [?] チップ
                int prefixW = Game2DJpFont.Width("出現") + 3 + lockW + HelpExtra + 12;
                string kwText = Game2DJpFont.Clip(kwLabel, Mathf.Max(16, maxLeftW - prefixW));
                int kwW = prefixW + Game2DJpFont.Width(kwText);
                xr -= kwW;
                _kwR = new RectInt(xr, 8, kwW, 19);
                p.DrawK5bFrame(xr, 8, kwW, 19, Game2DKit.Off, _hoverKw ? Game2DKit.K5bAmberHi : Game2DKit.K5bGoldMid, shadow: true);
                int kx = xr + 7;
                kx += Game2DJpFont.Draw(p, "出現", kx, 11, Game2DKit.Dim) + 3;
                if (kwLocked)
                {
                    p.LockIcon(kx + 1, 13, Game2DKit.Amber);
                    kx += 10;
                }
                Game2DJpFont.Draw(p, kwText, kx, 11, kwLocked ? Game2DKit.Amber : Game2DKit.Ink);
                _kwHelpR = new RectInt(_kwR.xMax - 15, _kwR.y + 3, 11, 12);
                p.HelpChip(_kwHelpR, _hoverKwHelp);
            }
            else if (tab == TabCards)
            {
                int dispDeck = (_buyT0 >= 0f && _buyFlyDeck && BuyTick < FlyFrom + FlyLen) ? _buyDeckBefore : deckCount;
                Color32 deckCol = (_buyT0 >= 0f && _buyFlyDeck && BuyTick >= FlyFrom + FlyLen) ? Game2DKit.Green : (_hoverDeck ? Game2DKit.Ivory : Game2DKit.Ink);
                string dVal = dispDeck + "枚";
                int dw = Game2DJpFont.Width("山札") + 4 + Game2DJpFont.Width(dVal) + 14;
                xr -= dw;
                _deckPillR = new RectInt(xr, 8, dw, 19);
                p.DrawK5bFrame(xr, 8, dw, 19, Game2DKit.Off, _hoverDeck ? Game2DKit.K5bAmberHi : Game2DKit.K5bGoldMid, shadow: true);
                int dx = xr + 7;
                dx += Game2DJpFont.Draw(p, "山札", dx, 11, Game2DKit.Dim) + 4;
                Game2DJpFont.Draw(p, dVal, dx, 11, deckCol);
            }
        }

        // ── タブ 0: 棚 (上段: 秘宝 6 / 下段: 消耗品 3 + 賽 1 + 素材 1 + 補給 1・縦仕切りなし) ──

        private bool DrawShelf(KitPix p, int glintTick)
        {
            bool glint = false;
            // 段見出し (壁板に馴染むドロップシャドウ付き・暗い木壁上でも視認できる明度)
            DrawTextShadow(p, "秘宝", 86, 30, ShelfHeadingCol);

            string prevRow1Group = null;
            for (int i = 0; i < shelfItems.Count; i++)
            {
                var e = shelfItems[i];
                if (e.row == 1 && !string.IsNullOrEmpty(e.groupLabel) && e.groupLabel != prevRow1Group)
                {
                    int gx = e.col == 5 ? 386 : 84 + e.col * 61 + 2;
                    DrawTextShadow(p, e.groupLabel, gx, 106, ShelfHeadingCol);
                    prevRow1Group = e.groupLabel;
                }
            }

            int focus = FocusIndex;
            for (int i = 0; i < shelfItems.Count; i++)
            {
                var e = shelfItems[i];
                int cellX = 84 + e.col * 61;
                const int CellW = 56;
                int cx = cellX + CellW / 2;
                int shelfY = e.row == 0 ? 74 : 154;
                int tagY = e.row == 0 ? 81 : 159;

                var hitR = new RectInt(cellX, e.row == 0 ? 40 : 116, CellW, e.row == 0 ? 58 : 60);
                _itemR.Add(hitR);

                bool isSel = i == sel;
                bool isFocus = i == focus;
                // A-6: 確定選択 (isSel) のみ持ち上げ + 金枠 + ▼。ホバーのみ (isFocus && !isSel) は控えめな細角印のみ
                bool lift = isSel && !e.soldOut;

                int ix = cx - 16;
                int iy = shelfY - 31 - (lift ? 2 : 0);
                _itemFxR.Add(new RectInt(ix, iy, 32, 32));

                if (!e.soldOut)
                {
                    DrawContactShadow2x2(p, cx, shelfY, 14);
                    var icon = Game2DKit.ItemIcon(e.iconId);
                    if (icon != null)
                        BlitSpriteScaled(p, icon, ix, iy, 2, e.disabled);
                    else
                        p.SubPane(ix, iy, 32, 32, Game2DKit.Off, Game2DKit.K5bGoldDim);

                    if (isSel)
                    {
                        p.Ticks(ix - 3, iy - 3, 38, 38, e.disabled ? Game2DKit.Ink : Game2DKit.Gold, 5);
                    }
                    else if (isFocus)
                    {
                        p.Ticks(ix - 2, iy - 2, 36, 36, Game2DKit.K5bGoldMid, 3);
                    }

                    if (!string.IsNullOrEmpty(e.badgeText) && e.col == 5 && e.row == 1)
                    {
                        int bw = Game2DJpFont.Width(e.badgeText) + 6;
                        int bx = 450 - bw;
                        p.Box(bx, 105, bw, 13, new Color32(22, 18, 16, 255), Game2DKit.K5bGoldDim);
                        Game2DJpFont.Draw(p, e.badgeText, bx + 3, 106, e.disabled ? Game2DKit.Dim : Game2DKit.Amber);
                    }
                }
                else
                {
                    BlendRect(p, cx - 12, shelfY - 3, 24, 2, SoldSmudge, 0.45f);
                    if (isSel)
                        p.Ticks(cx - 17, shelfY - 32, 34, 34, Game2DKit.Dim, 4);
                    else if (isFocus)
                        p.Ticks(cx - 16, shelfY - 31, 32, 32, Game2DKit.Faint, 3);
                }

                bool tagSelected = isSel && !e.disabled && !e.soldOut;
                bool tagHover = isFocus && !isSel && !e.soldOut;
                glint |= DrawPriceTag(p, cx, tagY, CellW + 3, e.priceText, e.rarity, tagSelected, tagHover, e.disabled, e.soldOut, glintTick);

                if (e.advised)
                    DrawAdviceBox(p, new RectInt(ix - 2, iy - 2, 36, 36));
            }
            return glint;
        }

        // ── タブ 1: カード (報酬提示カードと同一フレーム・A-5 / A-6) ──

        private bool DrawCards(KitPix p, int glintTick)
        {
            bool glint = false;
            // B-4: 木壁上で読める明色 + 暗縁影
            DrawTextOutline(p, "カードの棚", 86, 32, ShelfHeadingCol);

            int n = cardItems.Count;
            if (n == 0)
            {
                p.SubPane(114, 86, 290, 44, Game2DKit.OffBody, Game2DKit.K5bGoldDim);
                string empty = "並んでいるカードが無い。";
                Game2DJpFont.Draw(p, empty, 114 + (290 - Game2DJpFont.Width(empty)) / 2, 102, Game2DKit.Dim);
                return false;
            }

            const int CW = 104, CH = 100, Gap = 19;
            int totalW = n * CW + (n - 1) * Gap;
            int startX = n == 3 ? 88 : 88 + (350 - totalW) / 2;
            int focus = FocusIndex;

            for (int i = 0; i < n; i++)
            {
                var c = cardItems[i];
                int cx0 = startX + i * (CW + Gap);
                int cx = cx0 + CW / 2;
                bool isSel = i == sel;
                bool isFocus = i == focus;
                // A-6: 確定選択 (isSel) のみ持ち上げ・金枠・▼・黄値札。ホバーのみは控えめな細枠プレビュー
                int cy0 = 52 - (isSel && !c.soldOut ? 3 : 0);

                _itemR.Add(new RectInt(cx0, 48, CW, 126));
                _itemFxR.Add(new RectInt(cx0, cy0, CW, CH));

                if (c.soldOut)
                {
                    BlendRect(p, cx0 + 4, 152, CW - 8, 4, ShadowTint, 0.50f);
                    p.SubPane(cx0, 52, CW, CH, Game2DKit.OffBody, Game2DKit.K5bGoldDim);
                    int sw = Game2DJpFont.Width("売切");
                    Game2DJpFont.Draw(p, "売切", cx - sw / 2, 52 + (CH - Game2DJpFont.Cell) / 2, Game2DKit.Faint);
                    if (isSel)
                        p.Ticks(cx0 - 3, 49, CW + 6, CH + 6, Game2DKit.Dim, 5);
                    else if (isFocus)
                        p.Ticks(cx0 - 2, 50, CW + 4, CH + 4, Game2DKit.Faint, 3);
                }
                else
                {
                    Game2DModal.DrawShopTerminalCard(
                        p, cx0, cy0, CW, CH,
                        c.kind, c.rare, isSel, isFocus && !isSel, c.disabled,
                        c.name, c.kindLabel, c.marksText, Game2DBattleLcd.CardArt(c.id));
                }

                ItemRarity? cardGem = c.rare ? ItemRarity.GOLD : (ItemRarity?)null;
                glint |= DrawPriceTag(p, cx, 159, CW, c.priceText, cardGem, isSel && !c.disabled && !c.soldOut, isFocus && !isSel && !c.soldOut, c.disabled, c.soldOut, glintTick);

                if (c.advised)
                    DrawAdviceBox(p, new RectInt(cx0 - 2, cy0 - 2, CW + 4, CH + 4));
            }
            return glint;
        }

        // ── タブ 2: 売る (2 列 × 5 行・インベントリ枠付き一覧) ──

        private bool DrawSell(KitPix p, int glintTick)
        {
            bool glint = false;
            string head = sellPages > 1 ? "持ち物を売る（" + (sellPage + 1) + "/" + sellPages + " 頁）" : "持ち物を売る";
            DrawTextShadow(p, head, 86, 32, Game2DKit.Dim);
            if (sellItems.Count > 0)
            {
                const string Note = "売値は範囲内で決定・同品は1つずつ売却";
                DrawTextShadow(p, Note, 444 - Game2DJpFont.Width(Note), 32, Game2DKit.Faint);
            }
            else
            {
                p.SubPane(114, 86, 290, 44, Game2DKit.OffBody, Game2DKit.K5bGoldDim);
                string empty = "売れる物を持っていない。";
                Game2DJpFont.Draw(p, empty, 114 + (290 - Game2DJpFont.Width(empty)) / 2, 102, Game2DKit.Dim);
                return false;
            }

            const int RW = 175, RH = 21, GapX = 8, GapY = 3;
            int focus = FocusIndex;
            for (int i = 0; i < sellItems.Count; i++)
            {
                var s = sellItems[i];
                int col = i % 2, row = i / 2;
                int rx = 86 + col * (RW + GapX);
                int ry = 49 + row * (RH + GapY);
                var r = new RectInt(rx, ry, RW, RH);
                _itemR.Add(r);
                _itemFxR.Add(r);

                bool isSel = i == sel;
                bool isFocus = i == focus;
                if (isSel)
                    p.DrawK5bFrame(rx, ry, RW, RH, Game2DKit.GoBody, Game2DKit.K5bGoldHi, shadow: true);
                else if (isFocus)
                    p.SubPane(rx, ry, RW, RH, new Color32(42, 34, 24, 255), Game2DKit.K5bAmberHi);
                else
                    p.SubPane(rx, ry, RW, RH, Game2DKit.Off, Game2DKit.K5bGoldDim);

                int ix = rx + 4, iy = ry + 1;
                var fr = s.rarity.HasValue ? Game2DKit.RarityFrame(s.rarity.Value) : null;
                var ic = Game2DKit.ItemIcon(s.iconId);
                if (fr != null)
                {
                    p.Rect(ix + 1, iy + 1, 16, 16, Game2DKit.OffBody);
                    if (ic != null) p.Sprite(ic, ix + 1, iy + 1, 16, 16);
                    p.Sprite(fr, ix, iy, 18, 18);
                    if (s.rarity.Value == ItemRarity.LEGENDARY)
                    {
                        Game2DKit.FrameGlint(p, fr, ix, iy, glintTick);
                        glint = true;
                    }
                }
                else
                {
                    p.Box(ix, iy, 18, 18, Game2DKit.OffBody, Game2DKit.K5bGoldDim);
                    if (ic != null) p.Sprite(ic, ix + 1, iy + 1, 16, 16);
                }

                int pw = string.IsNullOrEmpty(s.priceText) ? 0 : Game2DJpFont.Width(s.priceText);
                int maxNameW = Mathf.Max(20, RW - 26 - 7 - (pw > 0 ? pw + 6 : 0));
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(s.name ?? "", maxNameW), rx + 26, ry + 4, isSel || isFocus ? Game2DKit.Ivory : Game2DKit.Ink);
                if (pw > 0)
                    Game2DJpFont.Draw(p, s.priceText, rx + RW - 7 - pw, ry + 4, Game2DKit.Gold);

                if (s.advised)
                    DrawAdviceBox(p, r);
            }
            return glint;
        }

        // ── 下段ベイ: モード A = 専用行商人台詞窓 ──

        private void DrawDialogueBottomBay(KitPix p, bool hasItems)
        {
            const int DX = 16, DY = 176, DW = 448, DH = 58;
            p.DrawK5bFrame(DX, DY, DW, DH, DialogueBody, dialogueWarn ? Game2DKit.Amber : Game2DKit.K5bGoldHi, shadow: true);

            // 46×46 真鍮ベゼル内に 22×22 @ 2× = 44×44 行商人ポートレート
            const int PX = DX + 6, PY = DY + 6;
            p.Box(PX, PY, 46, 46, PortraitBack, Game2DKit.K5bGoldMid);
            var portrait = Game2DModal.LoadEnemyPortrait("shady_merchant");
            if (portrait != null)
                BlitCroppedScaled(p, portrait, MerchantFaceCrop, PX + 1, PY + 1, 2);

            int tx = PX + 52;
            Game2DJpFont.Draw(p, merchantSpeaker ?? "行商人", tx, DY + 6, Game2DKit.Amber);
            if (hasItems)
            {
                const string Hint = "品を指すと詳細へ";
                Game2DJpFont.Draw(p, Hint, DX + DW - 10 - Game2DJpFont.Width(Hint), DY + 6, HintSubCol);
            }
            int textW = DX + DW - 10 - tx;
            p.Rect(tx, DY + 20, textW, 1, Game2DKit.K5bGoldDim);

            string line = string.IsNullOrEmpty(merchantLine) ? "「……品物は揃っている」" : merchantLine;
            var lines = Game2DJpFont.Lines(line, textW);
            int nl = Mathf.Min(2, lines.Count);
            for (int i = 0; i < nl; i++)
            {
                string s = i == nl - 1 && lines.Count > nl ? Game2DJpFont.Clip(lines[i] + "…", textW) : lines[i];
                Color32 col = dialogueWarn && i > 0 ? Game2DKit.Amber : Game2DKit.Ivory;
                Game2DJpFont.Draw(p, s, tx, DY + 25 + i * 14, col);
            }
        }

        // ── 下段ベイ: モード B = 品詳細 (A-4: 品名横の色付き [タグ] / A-7: 3 行行間・下線確保) ──

        private bool DrawDetailBottomBay(KitPix p, int focusIdx, int glintTick)
        {
            _descToggleR = default;
            string name = "", axis = null, kindLabel = "", priceStr = "", desc = "", simpleDesc = null;
            ItemRarity? rarity = null;
            bool soldOut = false, disabled = false;
            Color32? nameColOverride = null;

            if (tab == TabShelf && focusIdx < shelfItems.Count)
            {
                var e = shelfItems[focusIdx];
                name = e.name;
                axis = e.axis;
                kindLabel = e.kindLabel;
                priceStr = !string.IsNullOrEmpty(e.detailPriceText) ? e.detailPriceText : e.priceText;
                desc = e.soldOut ? "売り切れ。" : (e.desc ?? "");
                simpleDesc = e.soldOut ? null : e.simpleDesc;
                rarity = e.rarity;
                soldOut = e.soldOut;
                disabled = e.disabled;
            }
            else if (tab == TabCards && focusIdx < cardItems.Count)
            {
                var c = cardItems[focusIdx];
                name = c.name;
                kindLabel = string.IsNullOrEmpty(c.kindLabel)
                    ? (c.rare ? "カード・レア" : "カード")
                    : "カード・" + c.kindLabel + (c.rare ? "・レア" : "");
                priceStr = c.priceText;
                desc = c.soldOut ? "売り切れ。" : (c.desc ?? "");
                rarity = c.rare ? ItemRarity.GOLD : (ItemRarity?)null;
                soldOut = c.soldOut;
                disabled = c.disabled;
                nameColOverride = c.kindColor;
            }
            else if (tab == TabSell && focusIdx < sellItems.Count)
            {
                var s = sellItems[focusIdx];
                name = s.name;
                kindLabel = s.kindLabel;
                priceStr = s.priceText;
                desc = s.desc ?? "";
                simpleDesc = s.simpleDesc;
                rarity = s.rarity;
            }
            else
            {
                DrawDialogueBottomBay(p, false);
                return false;
            }

            const int DX = 16, DY = 176, DW = 448, DH = 58, Pad = 10;
            p.DrawK5bFrame(DX, DY, DW, DH, Game2DKit.OffBody, Game2DKit.K5bGoldMid, shadow: true);

            int hy = DY + 3;
            int rx = DX + DW - Pad;
            if (!string.IsNullOrEmpty(priceStr))
            {
                rx -= Game2DJpFont.Width(priceStr);
                Color32 pCol = soldOut ? Game2DKit.Faint : disabled ? Game2DKit.Red : Game2DKit.Gold;
                Game2DJpFont.Draw(p, priceStr, rx, hy, pCol);
            }
            if (!string.IsNullOrEmpty(kindLabel))
            {
                rx -= Game2DJpFont.Width(kindLabel) + 10;
                Game2DJpFont.Draw(p, kindLabel, rx, hy, Game2DKit.Dim);
            }
            if (!soldOut && (!string.IsNullOrEmpty(simpleDesc) || KeywordGlossary.HasSimpleSkillIn(desc)))
            {
                rx -= 51 + 8;
                Game2DModal.DrawDescTogglePill(p, rx, DY + 2, _hoverDescToggle, out _descToggleR);
            }

            int lx = DX + Pad;
            bool glint = false;
            if (rarity.HasValue && !soldOut)
            {
                glint |= DrawGem2x2(p, lx, hy + 1, rarity.Value, false, false, glintTick);
                lx += 14;
            }
            string axisTag = !soldOut && !string.IsNullOrEmpty(axis) ? "[" + axis + "]" : null;
            int axisTagW = axisTag != null ? Game2DJpFont.Width(axisTag) + 6 : 0;
            int maxNameW = Mathf.Max(20, rx - lx - 8 - axisTagW);
            Color32 nameCol = soldOut ? Game2DKit.Faint : (nameColOverride ?? RarityNameColor(rarity));
            string clippedName = Game2DJpFont.Clip(name ?? "", maxNameW);
            lx += Game2DJpFont.Draw(p, clippedName, lx, hy, nameCol);
            if (axisTag != null)
                Game2DJpFont.Draw(p, axisTag, lx + 6, hy, Game2DModal.AxisColor(axis));

            int textW = DW - Pad * 2;
            p.Rect(DX + Pad, DY + 15, textW, 1, Game2DKit.K5bGoldDim);

            string showDesc = (!soldOut && ItemCardInfo.SimpleDescMode && !string.IsNullOrEmpty(simpleDesc)) ? simpleDesc : desc;
            if (!string.IsNullOrEmpty(showDesc))
            {
                var lines = Game2DJpFont.Lines(showDesc, textW);
                int maxLines = lines.Count <= 2 ? 2 : 3;
                int nl = Mathf.Min(lines.Count, maxLines);
                var drawn = new List<string>(nl);
                for (int i = 0; i < nl; i++)
                    drawn.Add(i == nl - 1 && lines.Count > nl ? Game2DJpFont.Clip(lines[i] + "…", textW) : lines[i]);

                // A-7: 3 行時も pitch=13 (y=193, 206, 219 / 下線 230 / 下枠 232) で行間とキーワード下線を両立
                int y0 = nl <= 2 ? DY + 20 : DY + 17;
                int pitch = nl <= 2 ? 15 : 13;
                var descCol = soldOut ? Game2DKit.Dim : Game2DKit.Ink;
                var dimCol = soldOut ? Game2DKit.Faint : Game2DKit.Dim;
                var warnCol = soldOut ? Game2DKit.Dim : new Color32(242, 162, 108, 255);
                var mask = Game2DModal.BuildCapDimMask(drawn, nl);
                bool inWarn = false;
                for (int i = 0; i < nl; i++)
                {
                    if (drawn[i].StartsWith("※")) inWarn = true;
                    Game2DModal.DrawTermLineDimmed(p, drawn[i], DX + Pad, y0 + i * pitch, inWarn ? warnCol : descCol, dimCol, inWarn ? null : (mask != null ? mask[i] : null), _termHits, underline: true);
                }
            }
            return glint;
        }

        // ── 最下段ボタン帯 ──

        private string ResolveButtonValue(ActionBtn b)
        {
            if (b == null) return null;
            if (!b.selValue) return b.value;
            if (tab == TabShelf)
            {
                if (sel < 0 || sel >= shelfItems.Count) return null;
                var e = shelfItems[sel];
                return e.soldOut ? null : (!string.IsNullOrEmpty(e.detailPriceText) ? e.detailPriceText : e.priceText);
            }
            if (tab == TabCards)
            {
                if (sel < 0 || sel >= cardItems.Count) return null;
                var c = cardItems[sel];
                return c.soldOut ? null : c.priceText;
            }
            if (sel < 0 || sel >= sellItems.Count) return null;
            return sellItems[sel].priceText;
        }

        private bool IsButtonDisabled(ActionBtn b)
        {
            if (b == null) return true;
            if (b.disabled) return true;
            if (!b.selValue) return false;
            if (tab == TabShelf)
                return sel < 0 || sel >= shelfItems.Count || shelfItems[sel].disabled || shelfItems[sel].soldOut;
            if (tab == TabCards)
                return sel < 0 || sel >= cardItems.Count || cardItems[sel].disabled || cardItems[sel].soldOut;
            return sel < 0 || sel >= sellItems.Count;
        }

        private void DrawBottomButtons(KitPix p)
        {
            const int BY = 236, BH = 23, Gap = 5;
            int n = buttons.Count;
            var widths = new int[n];
            var vals = new string[n];
            for (int i = 0; i < n; i++)
            {
                var b = buttons[i];
                vals[i] = ResolveButtonValue(b);
                int iconW = b.rerollMark ? Game2DModal.MarkW(Game2DModal.MarkReroll) + 3 : 0;
                int lw = string.IsNullOrEmpty(b.label) ? 0 : Game2DJpFont.Width(b.label);
                int vw = string.IsNullOrEmpty(vals[i]) ? 0 : 5 + Game2DJpFont.Width(vals[i]);
                widths[i] = Mathf.Max(b.primary ? 68 : 56, iconW + lw + vw + 18);
                _btnR.Add(default);
            }

            int lx = 16, rx = 464;
            for (int i = 0; i < n; i++)
            {
                if (!buttons[i].left) continue;
                _btnR[i] = new RectInt(lx, BY, widths[i], BH);
                lx += widths[i] + Gap;
            }
            bool prevWasPrimary = false;
            for (int i = n - 1; i >= 0; i--)
            {
                if (buttons[i].left) continue;
                // 有料リロール群 (rerollMark) と主ボタン (買う/売る) の間に広めの隙間を空けて誤クリックを防ぐ
                if (prevWasPrimary && buttons[i].rerollMark) rx -= 10;
                rx -= widths[i];
                _btnR[i] = new RectInt(rx, BY, widths[i], BH);
                rx -= Gap;
                prevWasPrimary = buttons[i].primary;
            }

            for (int i = 0; i < n; i++)
            {
                var b = buttons[i];
                var r = _btnR[i];
                bool off = IsButtonDisabled(b);
                bool hv = i == _hoverBtn && !off;

                Color32 body = off ? Game2DKit.OffBody
                             : b.danger ? DangerBody
                             : b.primary ? Game2DKit.GoBody
                             : Game2DKit.Off;
                Color32 rim = off ? Game2DKit.K5bGoldDim
                            : hv ? Game2DKit.K5bAmberHi
                            : b.danger ? Game2DKit.Red
                            : b.primary ? Game2DKit.K5bGoldHi
                            : Game2DKit.K5bGoldMid;
                p.DrawK5bFrame(r.x, r.y, r.width, r.height, body, rim, shadow: true);

                int iconW = b.rerollMark ? Game2DModal.MarkW(Game2DModal.MarkReroll) + 3 : 0;
                int lw = string.IsNullOrEmpty(b.label) ? 0 : Game2DJpFont.Width(b.label);
                int vw = string.IsNullOrEmpty(vals[i]) ? 0 : 5 + Game2DJpFont.Width(vals[i]);
                int tw = iconW + lw + vw;
                int sx = r.x + (r.width - tw) / 2;
                int ty = r.y + Dy(r.height);

                Color32 ink = off ? BtnDisabledInk : b.danger ? Game2DKit.Ivory : (b.primary || hv ? Game2DKit.Ivory : Game2DKit.Ink);
                if (b.rerollMark)
                {
                    Game2DModal.DrawMark(p, Game2DModal.MarkReroll, sx, r.y, r.height, off ? BtnDisabledInk : Game2DKit.K5bGoldHi, off);
                    sx += iconW;
                }
                if (!string.IsNullOrEmpty(b.label))
                    sx += Game2DJpFont.Draw(p, b.label, sx, ty, ink);
                if (!string.IsNullOrEmpty(vals[i]))
                    Game2DJpFont.Draw(p, vals[i], sx + 5, ty, off ? BtnDisabledInk : Game2DKit.Gold);

                if (b.advised)
                    DrawAdviceBox(p, r);
            }
        }

        // ── 2×2 ファセット宝石・値札・ヘルパー ──

        private static Color32 RarityNameColor(ItemRarity? r)
        {
            if (!r.HasValue) return Game2DKit.Ivory;
            switch (r.Value)
            {
                case ItemRarity.BRONZE:    return NameBronze;
                case ItemRarity.SILVER:    return NameSilver;
                case ItemRarity.GOLD:      return NameGold;
                case ItemRarity.LEGENDARY: return NameLegendary;
                default:                   return Game2DKit.Ivory;
            }
        }

        private static bool DrawGem2x2(KitPix p, int x, int y, ItemRarity rarity, bool dim, bool darkBezel, int glintTick)
        {
            GemPal pal;
            bool isLeg = false;
            switch (rarity)
            {
                case ItemRarity.BRONZE:    pal = GemBronze; break;
                case ItemRarity.SILVER:    pal = GemSilver; break;
                case ItemRarity.GOLD:      pal = GemGold; break;
                case ItemRarity.LEGENDARY: pal = GemLegendary; isLeg = true; break;
                default: return false;
            }
            bool sparkle = isLeg && !dim && ((glintTick & 7) == 0 || (glintTick & 7) == 1);
            var bezel = new Color32(14, 10, 10, 255);
            for (int j = 0; j < 5; j++)
            {
                string row = GemFacet[j];
                for (int i = 0; i < 5; i++)
                {
                    char ch = row[i];
                    if (ch == '.') continue;
                    Color32 c;
                    if (darkBezel && ch == 'O') c = bezel;
                    else if (sparkle && (ch == 'L' || ch == 'C')) c = pal.h;
                    else
                    {
                        switch (ch)
                        {
                            case 'O': c = pal.o; break;
                            case 'H': c = pal.h; break;
                            case 'L': c = pal.l; break;
                            case 'M': c = pal.m; break;
                            case 'C': c = pal.c; break;
                            case 'D': c = pal.d; break;
                            default:  c = pal.s; break;
                        }
                    }
                    if (dim) c = new Color32((byte)(c.r >> 1), (byte)(c.g >> 1), (byte)(c.b >> 1), 255);
                    p.Rect(x + i * 2, y + j * 2, 2, 2, c);
                }
            }
            return isLeg && !dim;
        }

        private static bool DrawPriceTag(KitPix p, int cx, int y, int maxW, string priceText, ItemRarity? rarity,
            bool selected, bool hovered, bool disabled, bool soldOut, int glintTick)
        {
            const int TagH = 15;
            string txt = priceText ?? "";
            int gemW = (rarity.HasValue && !soldOut) ? 10 : 0;
            int gap = gemW > 0 ? 3 : 0;
            int maxTxtW = Mathf.Max(14, maxW - gemW - gap - 8);
            txt = Game2DJpFont.Clip(txt, maxTxtW);
            int tw = Game2DJpFont.Width(txt);
            int innerW = gemW + gap + tw;
            int w = Mathf.Min(maxW, innerW + (innerW + 10 <= maxW ? 10 : 8));
            int x = cx - w / 2;

            if (soldOut)
            {
                p.Box(x, y, w, TagH, new Color32(20, 16, 15, 255), new Color32(46, 38, 32, 255));
                Game2DJpFont.Draw(p, txt, cx - tw / 2, y + 2, Game2DKit.Faint);
                return false;
            }

            Color32 txtCol;
            if (selected && !disabled)
            {
                p.Box(x, y, w, TagH, Game2DKit.Gold, Game2DKit.PlateEdge);
                p.Rect(x + 1, y + 1, w - 2, 1, Game2DKit.K5bAmberHi);
                p.Rect(x + 1, y + TagH - 2, w - 2, 1, Game2DKit.Khaki);
                txtCol = Game2DKit.Dark;
            }
            else
            {
                var body = disabled ? new Color32(24, 20, 17, 255) : hovered ? new Color32(40, 32, 24, 255) : new Color32(34, 27, 21, 255);
                var rim = disabled ? new Color32(72, 62, 52, 255) : hovered ? Game2DKit.K5bGoldMid : new Color32(112, 92, 62, 255);
                var bot = new Color32(26, 20, 16, 255);
                p.Box(x, y, w, TagH, body, Game2DKit.PlateEdge);
                p.Rect(x + 1, y + 1, w - 2, 1, rim);
                p.Rect(x + 1, y + TagH - 2, w - 2, 1, bot);
                p.Rect(x + 1, y + 1, 1, TagH - 2, rim);
                p.Rect(x + w - 2, y + 1, 1, TagH - 2, bot);
                txtCol = disabled ? BtnDisabledInk : Game2DKit.Gold;
            }

            // 値札上端の真鍮ピン 1px
            p.Set(cx, y, selected ? Game2DKit.K5bGoldHi : Game2DKit.K5bGoldMid);

            int sx = x + (w - innerW) / 2;
            bool glint = false;
            if (gemW > 0)
                glint = DrawGem2x2(p, sx, y + 2, rarity.Value, disabled, selected && !disabled, glintTick);
            Game2DJpFont.Draw(p, txt, sx + gemW + gap, y + 2, txtCol);
            return glint;
        }

        private static void DrawTextShadow(KitPix p, string s, int x, int y, Color32 col)
        {
            Game2DJpFont.Draw(p, s, x + 1, y + 1, Game2DKit.PlateEdge);
            Game2DJpFont.Draw(p, s, x, y, col);
        }

        private static void DrawTextOutline(KitPix p, string s, int x, int y, Color32 col)
        {
            var e = Game2DKit.PlateEdge;
            Game2DJpFont.Draw(p, s, x - 1, y, e);
            Game2DJpFont.Draw(p, s, x + 1, y, e);
            Game2DJpFont.Draw(p, s, x, y - 1, e);
            Game2DJpFont.Draw(p, s, x, y + 1, e);
            Game2DJpFont.Draw(p, s, x + 1, y + 1, e);
            Game2DJpFont.Draw(p, s, x, y, col);
        }

        private static void DrawAdviceBox(KitPix p, RectInt r)
        {
            int x = r.x - 1, y = r.y - 1, w = r.width + 2, h = r.height + 2;
            p.Rect(x, y, w, 1, AdviceInk);
            p.Rect(x, y + h - 1, w, 1, AdviceInk);
            p.Rect(x, y, 1, h, AdviceInk);
            p.Rect(x + w - 1, y, 1, h, AdviceInk);
            int tw = Game2DJpFont.Width("ULTRA") + 4;
            int th = Game2DJpFont.Cell + 2;
            int ty = Mathf.Max(2, y - th + 1);
            p.Rect(x, ty, tw, th, AdviceInk);
            p.Rect(x + 1, ty + 1, tw - 2, th - 2, AdviceBack);
            Game2DJpFont.Draw(p, "ULTRA", x + 2, ty + 1, AdviceInk);
        }

        private static void DrawContactShadow2x2(KitPix p, int cx, int cy, int rx)
        {
            float invRx2 = 1f / (rx * rx + 0.0001f);
            for (int dy = -2; dy <= 2; dy += 2)
            {
                for (int dx = -rx; dx <= rx; dx += 2)
                {
                    if (dx * dx * invRx2 + (dy * dy) / 5.5f <= 1f)
                    {
                        int bx = ((cx + dx) >> 1) << 1;
                        int by = ((cy + dy) >> 1) << 1;
                        BlendRect(p, bx, by, 2, 2, ShadowTint, 0.56f);
                    }
                }
            }
        }

        private static void BlendRect(KitPix p, int x, int y, int rw, int rh, Color32 col, float alpha)
        {
            int x0 = Mathf.Max(0, x), y0 = Mathf.Max(0, y);
            int x1 = Mathf.Min(p.w, x + rw), y1 = Mathf.Min(p.h, y + rh);
            int a = Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255);
            int ia = 255 - a;
            for (int py = y0; py < y1; py++)
            {
                int row = (p.h - 1 - py) * p.w;
                for (int px = x0; px < x1; px++)
                {
                    var d = p.px[row + px];
                    p.px[row + px] = new Color32(
                        (byte)((d.r * ia + col.r * a) / 255),
                        (byte)((d.g * ia + col.g * a) / 255),
                        (byte)((d.b * ia + col.b * a) / 255),
                        255);
                }
            }
        }

        private static void BlitSpriteScaled(KitPix p, KitSrc src, int x, int y, int scale, bool dim)
        {
            if (src == null || src.px == null) return;
            for (int j = 0; j < src.h; j++)
            {
                int srow = j * src.w;
                for (int i = 0; i < src.w; i++)
                {
                    var c = src.px[srow + i];
                    if (c.a < 16) continue;
                    byte r = dim ? (byte)(c.r >> 1) : c.r;
                    byte g = dim ? (byte)(c.g >> 1) : c.g;
                    byte b = dim ? (byte)(c.b >> 1) : c.b;
                    if (c.a >= 250)
                        p.Rect(x + i * scale, y + j * scale, scale, scale, new Color32(r, g, b, 255));
                    else
                        BlendRect(p, x + i * scale, y + j * scale, scale, scale, new Color32(r, g, b, 255), c.a / 255f);
                }
            }
        }

        private static void BlitCroppedScaled(KitPix p, KitSrc src, RectInt crop, int x, int y, int scale)
        {
            int cw = crop.width > 0 ? crop.width : src.w;
            int ch = crop.height > 0 ? crop.height : src.h;
            for (int j = 0; j < ch; j++)
            {
                int sy = Mathf.Clamp(crop.y + j, 0, src.h - 1);
                int srow = sy * src.w;
                for (int i = 0; i < cw; i++)
                {
                    int sx = Mathf.Clamp(crop.x + i, 0, src.w - 1);
                    var c = src.px[srow + sx];
                    if (c.a < 16) continue;
                    if (c.a >= 250)
                        p.Rect(x + i * scale, y + j * scale, scale, scale, new Color32(c.r, c.g, c.b, 255));
                    else
                        BlendRect(p, x + i * scale, y + j * scale, scale, scale, new Color32(c.r, c.g, c.b, 255), c.a / 255f);
                }
            }
        }

        private static void BlitCardArt(KitPix p, Color32[] art, int ax, int ay, bool dim)
        {
            const int AW = BattleLcdLayout.ArtW, AH = BattleLcdLayout.ArtH;
            if (art == null || art.Length < AW * AH)
            {
                p.Rect(ax, ay, AW, AH, Game2DKit.OffBody);
                return;
            }
            for (int j = 0; j < AH; j++)
            {
                int sy = AH - 1 - j;
                int srow = sy * AW;
                int py = ay + j;
                if (py < 0 || py >= p.h) continue;
                int drow = (p.h - 1 - py) * p.w;
                for (int i = 0; i < AW; i++)
                {
                    int px2 = ax + i;
                    if (px2 < 0 || px2 >= p.w) continue;
                    var c = art[srow + i];
                    p.px[drow + px2] = dim
                        ? new Color32((byte)(c.r >> 1), (byte)(c.g >> 1), (byte)(c.b >> 1), 255)
                        : new Color32(c.r, c.g, c.b, 255);
                }
            }
        }

        // ── 売買演出 ──

        private int BuyTick => Mathf.FloorToInt((Time.unscaledTime - _buyT0) / FxTickSec);
        private int BuyEnd => _buyFlyDeck ? FlyFrom + FlyLen + FlyGlow : BuyFxLen;
        private int SellTick => Mathf.FloorToInt((Time.unscaledTime - _sellT0) / FxTickSec);

        private int SellArrived(out bool now)
        {
            int t = SellTick, got = 0;
            now = false;
            for (int i = 0; i < _sellCoins; i++)
            {
                int n = t - 1 - i * SellGap - SellFly;
                if (n >= 0) got++;
                if (n == 0 || n == 1) now = true;
            }
            return got;
        }

        private bool StepFx()
        {
            bool dirty = false;
            if (_buyT0 >= 0f)
            {
                int t = BuyTick;
                if (t >= BuyEnd) { _buyT0 = -1f; dirty = true; }
                else if (t != _buyTickSeen) { _buyTickSeen = t; dirty = true; }
            }
            if (_sellT0 >= 0f)
            {
                int t = SellTick;
                if (t >= 1 + Mathf.Max(0, _sellCoins - 1) * SellGap + SellFly + 4) { _sellT0 = -1f; dirty = true; }
                else if (t != _sellTickSeen) { _sellTickSeen = t; dirty = true; }
            }
            return dirty;
        }

        private void DrawFx(KitPix p)
        {
            if (_buyT0 >= 0f && _buyTab == tab)
            {
                int t = BuyTick;
                var r = _buyRect;
                if (t < 3)
                {
                    // 無枠棚に馴染む円形 2×2 フラッシュ (四角い板に見えないように)
                    int fcx = r.x + r.width / 2, fcy = r.y + r.height / 2;
                    int rad = Mathf.Max(10, Mathf.Min(r.width, r.height) / 2 - t * 2);
                    float fa = 0.55f - 0.17f * t;
                    for (int dy = -rad; dy <= rad; dy += 2)
                        for (int dx = -rad; dx <= rad; dx += 2)
                            if (dx * dx + dy * dy <= rad * rad)
                                BlendRect(p, ((fcx + dx) >> 1) << 1, ((fcy + dy) >> 1) << 1, 2, 2, t == 0 ? FlashCol : HaloGold, fa);
                }
                var rng = new System.Random(r.x * 31 + r.y * 17 + 7);
                for (int k = 0; k < 10; k++)
                {
                    float vx = ((float)rng.NextDouble() - 0.5f) * 9f;
                    float vy = -(float)rng.NextDouble() * 6f + 0.5f;
                    int life = 5 + rng.Next(6);
                    if (t >= life) continue;
                    int px = ((int)(r.x + r.width * 0.5f + vx * (t + 1)) >> 1) << 1;
                    int py = ((int)(r.y + r.height * 0.5f + vy * (t + 1) + 0.18f * (t + 1) * (t + 2)) >> 1) << 1;
                    p.Rect(px, py, 2, 2, (t & 1) == 1 ? HaloGold : FlashCol);
                }
                if (_buyFlyDeck && _deckPillR.width > 0)
                {
                    int n = t - FlyFrom;
                    if (n >= 0 && n < FlyLen)
                    {
                        float u = n / (float)(FlyLen - 1);
                        float fx = Mathf.Lerp(r.x + r.width * 0.5f, _deckPillR.x + _deckPillR.width * 0.5f, u);
                        float fy = Mathf.Lerp(r.y + r.height * 0.5f, _deckPillR.y + _deckPillR.height * 0.5f, u) - 24f * Mathf.Sin(u * Mathf.PI);
                        int x = Mathf.RoundToInt(fx) - 5, y = Mathf.RoundToInt(fy) - 4;
                        p.Box(x - 1, y - 1, 12, 10, Game2DKit.Off, Game2DKit.K5bGoldHi);
                        if (_buyCardArt != null)
                        {
                            for (int j = 0; j < 8; j++)
                                for (int i = 0; i < 10; i++)
                                {
                                    int sy = BattleLcdLayout.ArtH - 1 - (j * BattleLcdLayout.ArtH / 8);
                                    int sx = i * BattleLcdLayout.ArtW / 10;
                                    p.Set(x + i, y + j, _buyCardArt[sy * BattleLcdLayout.ArtW + sx]);
                                }
                        }
                    }
                    int a2 = n - FlyLen;
                    if (a2 >= 0 && a2 < 3)
                    {
                        var col = a2 < 2 ? Game2DKit.Green : Game2DKit.Faint;
                        p.Ticks(_deckPillR.x - a2, _deckPillR.y - a2, _deckPillR.width + a2 * 2, _deckPillR.height + a2 * 2, col, 4);
                    }
                }
            }

            if (_sellT0 >= 0f && _sellTab == tab)
            {
                int t = SellTick;
                var r = _sellRect;
                if (t < 3)
                    BlendRect(p, r.x, r.y, r.width, r.height, t == 0 ? FlashCol : Game2DKit.Gold, 0.55f - 0.14f * t);
                if (_goldPillR.width > 0)
                {
                    int tx = _goldPillR.x + 11, ty = _goldPillR.y + 9;
                    for (int k = 0; k < _sellCoins; k++)
                    {
                        int n = t - 1 - k * SellGap;
                        if (n < 0 || n >= SellFly) continue;
                        float u = n / (float)(SellFly - 1);
                        float lift = 14f + (k * 5) % 12;
                        int cx = Mathf.RoundToInt(Mathf.Lerp(r.x + r.width - 14, tx, u));
                        int cy = Mathf.RoundToInt(Mathf.Lerp(r.y + r.height * 0.5f, ty, u) - lift * Mathf.Sin(u * Mathf.PI));
                        float c = Mathf.Cos(n * 0.9f + k);
                        float wd = Mathf.Max(0.18f, Mathf.Abs(c));
                        for (int j = 0; j < 7; j++)
                        {
                            for (int i = 0; i < 7; i++)
                            {
                                char ch = CoinGlyph[j][i];
                                bool body = ch == '#';
                                bool inner = j > 0 && j < 6 && i > 0 && i < 6;
                                if (!body && !inner) continue;
                                p.Set(cx + Mathf.RoundToInt((i - 3) * wd), cy + j - 3, body ? (c < 0 ? CoinLo : Game2DKit.Gold) : CoinLo);
                            }
                        }
                    }
                }
            }
        }

        // ============================================================
        //  入力 (マウス & キーボード)
        // ============================================================

        private static bool Hit(Vector2 pt, RectInt r)
            => r.width > 0 && r.height > 0 && pt.x >= r.x && pt.x < r.xMax && pt.y >= r.y && pt.y < r.yMax;

        public bool Pointer(Vector2 local, bool inside, bool click)
        {
            _lastPointerInside = inside;
            if (inside) _lastPointerLocal = local;

            int ht = -1, hi = -1, hb = -1;
            bool hkw = false, hdk = false, hdt = false, hsh = false, hkh = false;
            string tm = null;
            RectInt ta = default;

            if (inside)
            {
                hsh = Hit(local, _shopHelpR);
                hkh = Hit(local, _kwHelpR);
                for (int i = 0; i < _tabR.Count; i++) if (Hit(local, _tabR[i])) { ht = i; break; }
                for (int i = 0; i < _itemR.Count; i++) if (Hit(local, _itemR[i])) { hi = i; break; }
                for (int i = 0; i < _btnR.Count; i++) if (Hit(local, _btnR[i])) { hb = i; break; }
                hkw = Hit(local, _kwR);
                hdk = Hit(local, _deckPillR);
                hdt = Hit(local, _descToggleR);
                tm = TermText.At(_termHits, Mathf.FloorToInt(local.x), Mathf.FloorToInt(local.y), out ta);
            }

            if (_suppressHoverUntilMove)
            {
                if (!inside || hi < 0 || (local - _suppressMousePos).sqrMagnitude > 9f)
                    _suppressHoverUntilMove = false;
            }

            bool dirty = ht != _hoverTab || hi != _hoverItem || hb != _hoverBtn || hkw != _hoverKw || hdk != _hoverDeck || hdt != _hoverDescToggle || hsh != _hoverShopHelp || hkh != _hoverKwHelp || tm != _termHover;
            if (hi >= 0 && hi != _hoverItem && !_suppressHoverUntilMove)
            {
                Game2DSfx.Play("ui_hover", 0.65f);
                if (_showDialogue) { _showDialogue = false; dirty = true; }
            }
            else if ((ht >= 0 && ht != _hoverTab) || (hdk && !_hoverDeck) || (hdt && !_hoverDescToggle) || (hsh && !_hoverShopHelp) || (hkh && !_hoverKwHelp) || (hb >= 0 && hb != _hoverBtn && hb < buttons.Count && !IsButtonDisabled(buttons[hb])))
            {
                Game2DSfx.Play("ui_hover", 0.7f);
            }
            else if (hi >= 0 && !_suppressHoverUntilMove && _showDialogue)
            {
                _showDialogue = false;
                dirty = true;
            }

            _hoverTab = ht;
            _hoverItem = hi;
            _hoverBtn = hb;
            _hoverKw = hkw;
            _hoverDeck = hdk;
            _hoverDescToggle = hdt;
            _hoverShopHelp = hsh;
            _hoverKwHelp = hkh;
            _termHover = tm;
            _termHoverAt = ta;

            if (inside && TermText.TryOpenTopicOnInput(_termHover, allowLeftClick: true))
                return true;

            if (!inside || !click) return dirty;

            if (hkh)
            {
                ResetDoubleClick();
                Game2DTutorial.OpenTopic(TutorialTopics.AxisLock, withFocus: true);
                return true;
            }

            if (hsh)
            {
                ResetDoubleClick();
                Game2DTutorial.OpenTopic(TutorialTopics.Shop, withFocus: true);
                return true;
            }

            if (hdt)
            {
                ResetDoubleClick();
                ItemCardInfo.ToggleSimpleDescMode();
                Game2DSfx.Play("ui_click");
                return true;
            }

            if (hdk)
            {
                ResetDoubleClick();
                Game2DSfx.Play("ui_click");
                onAction?.Invoke("deck", sel);
                return true;
            }

            // タブ切替
            if (ht >= 0)
            {
                ResetDoubleClick();
                if (ht != tab)
                {
                    Game2DSfx.Play("ui_tab");
                    onTab?.Invoke(ht);
                }
                return true;
            }

            // 下段アクションボタン
            if (hb >= 0 && hb < buttons.Count)
            {
                ResetDoubleClick();
                var b = buttons[hb];
                if (IsButtonDisabled(b)) { Game2DSfx.Error(); return true; }
                if (!IsTradeAction(b.action)) Game2DSfx.Play(b.primary ? "ui_confirm" : "ui_click");
                onAction?.Invoke(b.action, sel);
                return true;
            }

            // 商品 / カード / 売却行のクリック (ダブルクリック購入対応)
            if (hi >= 0 && hi < CurrentCount)
            {
                _showDialogue = false;
                _suppressHoverUntilMove = false;
                float now = Time.unscaledTime;
                bool canDbl = (tab == TabShelf || tab == TabCards)
                              && IsEntryDoubleClickable(hi)
                              && hi == _lastClickIdx
                              && (now - _lastClickTime) <= DoubleClickSec;
                if (sel != hi) sel = hi;
                if (canDbl)
                {
                    ResetDoubleClick();
                    onDoubleClick?.Invoke(hi);
                }
                else
                {
                    _lastClickIdx = hi;
                    _lastClickTime = now;
                    Game2DSfx.Play("ui_click");
                }
                return true;
            }

            // 台詞窓クリックで品詳細へ戻す (品を選択済みの時)
            if (_showDialogue && Hit(local, _bottomBayR) && sel >= 0 && sel < CurrentCount)
            {
                _showDialogue = false;
                _suppressHoverUntilMove = false;
                Game2DSfx.Play("ui_click");
                return true;
            }

            ResetDoubleClick();
            return dirty;
        }

        public static bool IsTradeAction(string action)
            => action == "buy" || action == "buy_card" || action == "sell";

        private bool IsEntryDoubleClickable(int idx)
        {
            if (tab == TabShelf && idx >= 0 && idx < shelfItems.Count)
                return !shelfItems[idx].disabled && !shelfItems[idx].soldOut;
            if (tab == TabCards && idx >= 0 && idx < cardItems.Count)
                return !cardItems[idx].disabled && !cardItems[idx].soldOut;
            return false;
        }

        public bool Keys()
        {
            bool dirty = StepFx();

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                ResetDoubleClick();
                Game2DSfx.Play("ui_click");
                onAction?.Invoke("leave", sel);
                return true;
            }

            if (Input.GetKeyDown(KeyCode.Tab) || Input.GetKeyDown(KeyCode.E))
            {
                Game2DSfx.Play("ui_tab");
                onTab?.Invoke((tab + 1) % 3);
                return true;
            }
            if (Input.GetKeyDown(KeyCode.Q))
            {
                Game2DSfx.Play("ui_tab");
                onTab?.Invoke((tab + 2) % 3);
                return true;
            }
            if (Input.GetKeyDown(KeyCode.V))
            {
                ItemCardInfo.ToggleSimpleDescMode();
                Game2DSfx.Play("ui_click");
                return true;
            }

            bool lf = Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A);
            bool rt = Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D);
            bool up = Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W);
            bool dn = Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S);
            if (lf || rt || up || dn)
            {
                if (MoveSelection(lf ? -1 : rt ? 1 : 0, up ? -1 : dn ? 1 : 0))
                {
                    _showDialogue = false;
                    _suppressHoverUntilMove = false;
                    ResetDoubleClick();
                    Game2DSfx.Play("ui_click");
                    return true;
                }
            }

            bool space = Input.GetKeyDown(KeyCode.Space);
            if (space) GameLoop.GameManager.ScreenUsedSpaceFrame = Time.frameCount;
            if (space || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
            {
                string primaryAct = tab == TabShelf ? "buy" : tab == TabCards ? "buy_card" : "sell";
                for (int i = 0; i < buttons.Count; i++)
                {
                    if (buttons[i].action == primaryAct)
                    {
                        if (IsButtonDisabled(buttons[i])) { Game2DSfx.Error(); return true; }
                        if (!IsTradeAction(primaryAct)) Game2DSfx.Play("ui_confirm");
                        onAction?.Invoke(primaryAct, sel);
                        return true;
                    }
                }
            }

            return dirty;
        }

        private bool MoveSelection(int dx, int dy)
        {
            int n = CurrentCount;
            if (n <= 0) return false;
            if (sel < 0 || sel >= n) { sel = FirstSelectableIndex(); return sel >= 0; }

            if (tab == TabShelf)
            {
                var cur = shelfItems[sel];
                int targetCol = ((cur.col + dx) % 6 + 6) % 6;
                int targetRow = dy != 0 ? (cur.row == 0 ? 1 : 0) : cur.row;
                int best = FindShelfAt(targetCol, targetRow);
                if (best < 0 && dx != 0)
                {
                    for (int step = 1; step < 6; step++)
                    {
                        int c = ((targetCol + dx * step) % 6 + 6) % 6;
                        best = FindShelfAt(c, targetRow);
                        if (best >= 0) break;
                    }
                }
                if (best >= 0 && best != sel) { sel = best; return true; }
                return false;
            }
            if (tab == TabCards)
            {
                int delta = dx != 0 ? dx : dy;
                int next = ((sel + delta) % n + n) % n;
                if (next != sel) { sel = next; return true; }
                return false;
            }
            // TabSell: 2 cols × up to 5 rows
            int col = sel % 2, row = sel / 2;
            int rows = (n + 1) / 2;
            if (dx != 0) col = 1 - col;
            if (dy != 0) row = ((row + dy) % rows + rows) % rows;
            int cand = row * 2 + col;
            if (cand >= n) cand = n - 1;
            if (cand != sel) { sel = cand; return true; }
            return false;
        }

        private int FindShelfAt(int col, int row)
        {
            for (int i = 0; i < shelfItems.Count; i++)
                if (shelfItems[i].col == col && shelfItems[i].row == row) return i;
            return -1;
        }
    }
}
