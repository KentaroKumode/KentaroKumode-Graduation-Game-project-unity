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
        public IReadOnlyList<string> lockedAxes;
        public string adviceBanner;
        public int sellPage, sellPages, sellTotalCount;

        // Plan B 物資まとめ買いステッパー用状態
        public int provisionUnitPrice = 2;
        public int provisionPacksLeft = 60;
        public int provisionQty = 1;

        // QA・演出制御用オーバーライド (通常プレイ時は null)
        public float? lanternBreathOverride;
        public float? animTimeOverride;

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

        /// <summary>現在選択中の有効な物資まとめ買い数量 (購入不可時は 0)。</summary>
        public int ProvisionQty => EffectiveProvisionQty();

        /// <summary>現在購入可能な物資の最大包数。</summary>
        public int ProvisionMaxBuy => Game2DShopRefillFx.ComputeMaxProvisionBuy(provision, provisionCap, provisionUnitPrice, coins, provisionPacksLeft);

        /// <summary>物資補給演出の進行状態 (QA・テスト参照用)。</summary>
        public Game2DShopRefillFx.RefillFxState RefillFx => _refillFx;

        // ── 内部 UI / 演出状態 ──
        private bool _showDialogue = true;
        private bool _suppressHoverUntilMove;
        private Vector2 _suppressMousePos;
        private Vector2 _lastPointerLocal;
        private bool _lastPointerInside;

        private int _hoverItem = -1;
        private int _hoverBtn = -1;
        private int _hoverKwSlot = -1;
        private int _kwSlotOriginX = -1;
        private bool _hoverKw, _hoverDeck, _hoverDescToggle, _hoverShopHelp, _hoverKwHelp, _hoverArrow;
        private string _hoverStepper, _pressStepper;
        private float _pressStepperUntil;
        private string _termHover;
        private RectInt _termHoverAt;

        private const float DoubleClickSec = 0.35f;
        private int _lastClickIdx = -1;
        private float _lastClickTime = -10f;

        private readonly List<RectInt> _itemR = new List<RectInt>(12);
        private readonly List<RectInt> _itemFxR = new List<RectInt>(12);
        private readonly List<RectInt> _btnR = new List<RectInt>(6);
        private readonly List<TermText.Hit> _termHits = new List<TermText.Hit>(16);
        private RectInt _titlePlateR, _arrowR, _kwR, _goldPillR, _deckPillR, _bottomBayR, _descToggleR, _shopHelpR, _kwHelpR;
        private RectInt _stepDecR, _stepIncR, _stepMaxR;

        // ── アナログゴールドドラム・25fps ランタン/矢印アニメ・水平棚パン・高速補給演出 ──
        private Game2DGaugeArt.AnalogDrumState _goldDrum;
        private readonly Game2DShopRefillFx.RefillFxState _refillFx = new Game2DShopRefillFx.RefillFxState();
        private int _animTickSeen = -1;
        private bool _panActive;
        private float _panT;
        private int _panDir;
        private const float PanDur = 0.20f;
        private KitPix _panFromPix, _panToPix;

        /// <summary>手引きスポットライト用: 上帯「出現」4 枠ラックの矩形。</summary>
        public RectInt? KwFocusRect => _kwR.width > 0 ? (RectInt?)_kwR : null;
        /// <summary>手引きスポットライト用: 棚切替の浮遊ゴールド矢印 (売却画面時は上帯プレート) の矩形。</summary>
        public RectInt? TabsFocusRect => _arrowR.width > 0
            ? (RectInt?)_arrowR
            : (_titlePlateR.width > 0 ? (RectInt?)_titlePlateR : null);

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

        // ── 承認済み v9/v10 カラーパレット & 2×2 レアリティ宝石定義 ──
        private static readonly RectInt MerchantFaceCrop = new RectInt(23, 0, 22, 22);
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
        private static readonly Color32 GreenHi = new Color32(160, 214, 160, 255);

        private static readonly Color32 NameBronze = new Color32(216, 156, 104, 255);
        private static readonly Color32 NameSilver = new Color32(212, 224, 232, 255);
        private static readonly Color32 NameGold = new Color32(242, 200, 80, 255);
        private static readonly Color32 NameLegendary = new Color32(232, 156, 255, 255);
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
            _hoverItem = _hoverBtn = _hoverKwSlot = -1;
            _hoverKw = _hoverDeck = _hoverShopHelp = _hoverKwHelp = _hoverArrow = false;
            _hoverStepper = _pressStepper = null;
            _termHover = null;
            _buyT0 = _sellT0 = -1f;
            _panActive = false;
            _refillFx.Active = false;
            _goldDrum.initialized = false;
            provisionQty = 1;
            ResetDoubleClick();
            ShowDialogue(welcomeLine, false);
        }

        /// <summary>タブ切替時の選択・ホバー初期化。</summary>
        public void ResetForTab(int newTab)
        {
            tab = newTab;
            _hoverItem = -1;
            _hoverArrow = false;
            _hoverKwSlot = -1;
            _hoverStepper = _pressStepper = null;
            _termHover = null;
            _suppressHoverUntilMove = false;
            _buyT0 = -1f;
            _sellT0 = -1f;
            _refillFx.Active = false;
            ResetDoubleClick();
            _showDialogue = false;
            sel = FirstSelectableIndex();
        }

        /// <summary>品棚 ⇔ カード棚の切替直前に呼び、離脱側の上段ステージを撮って 0.20s 水平木製屋台パンを開始する。</summary>
        public void BeginShelfPan(int fromTab, int toTab)
        {
            bool shelfPair = (fromTab == TabShelf && toTab == TabCards) || (fromTab == TabCards && toTab == TabShelf);
            if (!shelfPair) { _panActive = false; return; }
            if (_panFromPix == null) _panFromPix = new KitPix(Game2DLayout.Width, 176);
            else _panFromPix.Clear();
            float animT = animTimeOverride ?? Time.unscaledTime;
            float breath = lanternBreathOverride ?? Game2DShopRefillFx.LanternBreathWave(animT);
            RenderUpperStage(_panFromPix, fromTab, breath, 0, recordHits: false);
            _panActive = true;
            _panT = 0f;
            _panDir = toTab == TabCards ? 1 : -1;
        }

        /// <summary>物資まとめ買い数量を現在の所持金・空き容量・残在庫へ安全に収める。</summary>
        public void ClampProvisionQty()
        {
            int maxBuy = ProvisionMaxBuy;
            if (maxBuy <= 0) provisionQty = 1;
            else provisionQty = Mathf.Clamp(provisionQty, 1, maxBuy);
        }

        private int EffectiveProvisionQty()
        {
            int maxBuy = ProvisionMaxBuy;
            return maxBuy <= 0 ? 0 : Mathf.Clamp(provisionQty, 1, maxBuy);
        }

        /// <summary>物資まとめ買い購入時の高速モノリシック液体ゲージ回復演出を開始する (~0.88–1.18s)。</summary>
        public void PlayProvisionRefillFx(int provBefore, int provAfter, int cap, int goldBefore, int totalCost, int bought, int itemIdx)
        {
            _buyT0 = -1f;
            _sellT0 = -1f;
            RectInt origin = itemIdx >= 0 && itemIdx < _itemFxR.Count ? _itemFxR[itemIdx] : new RectInt(401, 121, 32, 32);
            _refillFx.Start(provBefore, provAfter, cap, goldBefore, totalCost, bought, origin);
            _goldDrum.SyncImmediate(goldBefore);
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
            _itemR.Clear();
            _itemFxR.Clear();
            _btnR.Clear();
            _termHits.Clear();
            _titlePlateR = _arrowR = _kwR = _goldPillR = _deckPillR = _shopHelpR = _kwHelpR = default;
            _stepDecR = _stepIncR = _stepMaxR = default;
            _kwSlotOriginX = -1;

            float animT = animTimeOverride ?? Time.unscaledTime;
            float breath = lanternBreathOverride ?? Game2DShopRefillFx.LanternBreathWave(animT);

            // 1. 背景＋ランタン呼吸光＋中央ステージ (棚⇔カードの 0.20s 水平パン中は 2 枚合成)
            if (_panActive && _panFromPix != null)
            {
                if (_panToPix == null) _panToPix = new KitPix(p.w, 176);
                else _panToPix.Clear();
                glint |= RenderUpperStage(_panToPix, tab, breath, glintTick, recordHits: true);
                // 下段ベース (y=176..269) は新タブ背景で塗る
                var bgLow = Game2DKit.Art(tab == TabShelf ? "shop_bg_shelf" : "shop_bg_counter");
                if (bgLow != null) p.Sprite(bgLow, 0, 0, p.w, p.h);
                else p.Rect(0, 0, p.w, p.h, new Color32(15, 14, 20, 255));
                CompositeHorizontalPan(p, _panFromPix, _panToPix, _panT / PanDur, _panDir);
            }
            else
            {
                var bg = Game2DKit.Art(tab == TabShelf ? "shop_bg_shelf" : "shop_bg_counter");
                if (bg != null) p.Sprite(bg, 0, 0, p.w, p.h);
                else p.Rect(0, 0, p.w, p.h, new Color32(15, 14, 20, 255));

                // 2×2 Ordered-Bayer ランタン呼吸光を背景木壁 (y=0..175) にのみ照射 (商品・値札・HUD の前!)
                Game2DShopRefillFx.ApplyBreathingLantern2x2(p, 176, breath);

                if (tab == TabShelf) glint |= DrawShelf(p, glintTick, recordHits: true);
                else if (tab == TabCards) glint |= DrawCards(p, glintTick, recordHits: true);
                else glint |= DrawSell(p, glintTick);
            }

            // 2. 上段 HUD (単一セクション板 + Q3 `?` / 右: 4枠軸ラック + ユーザーキャニスター + K2ゴールドドラム)
            DrawTopHud(p);

            // 3. 浮遊・点滅ゴールド棚切替矢印 (品棚右端 ▶ 札 / カード棚左端 ◀ 品・パン中と売却時は非表示)
            if (!_panActive && !_refillFx.Active)
            {
                var dst = new Game2DGaugeArt.PixTarget(p);
                if (tab == TabShelf)
                {
                    _arrowR = new RectInt(450, 82, 28, 44);
                    Game2DShopRefillFx.DrawFloatingShelfArrow(dst, 464, 102, right: true, animT, _hoverArrow, "札");
                }
                else if (tab == TabCards)
                {
                    _arrowR = new RectInt(16, 82, 28, 44);
                    Game2DShopRefillFx.DrawFloatingShelfArrow(dst, 30, 102, right: false, animT, _hoverArrow, "品");
                }
            }

            // 4. 下段ベイ (専用行商人台詞窓 ⇔ 品詳細 / 物資まとめ買い Plan B ステッパー)
            _bottomBayR = new RectInt(16, 176, 448, 58);
            int focus = FocusIndex;
            if (_showDialogue || focus < 0)
                DrawDialogueBottomBay(p, CurrentCount > 0);
            else
                glint |= DrawDetailBottomBay(p, focus, glintTick);

            // 5. 最下段アクションボタン帯
            DrawBottomButtons(p);

            // 6. 通常売買演出オーバーレイ (物資ゲージ演出は Bag/Status の上に被せるため DrawOverlay で描く)
            DrawFx(p);

            return glint;
        }

        private bool RenderUpperStage(KitPix target, int targetTab, float breath, int glintTick, bool recordHits)
        {
            var bg = Game2DKit.Art(targetTab == TabShelf ? "shop_bg_shelf" : "shop_bg_counter");
            if (bg != null)
            {
                int copyH = Mathf.Min(target.h, bg.h);
                int copyW = Mathf.Min(target.w, bg.w);
                for (int y = 0; y < copyH; y++)
                {
                    int sRow = y * bg.w;
                    int dRow = (target.h - 1 - y) * target.w;
                    for (int x = 0; x < copyW; x++)
                        target.px[dRow + x] = bg.px[sRow + x];
                }
            }
            else target.Rect(0, 0, target.w, target.h, new Color32(15, 14, 20, 255));

            Game2DShopRefillFx.ApplyBreathingLantern2x2(target, target.h, breath);
            if (targetTab == TabShelf) return DrawShelf(target, glintTick, recordHits);
            if (targetTab == TabCards) return DrawCards(target, glintTick, recordHits);
            return false;
        }

        private static void CompositeHorizontalPan(KitPix dst, KitPix fromPix, KitPix toPix, float uRaw, int dir)
        {
            float u = Mathf.Clamp01(uRaw);
            float ease = u * u * (3f - 2f * u);
            int w = dst.w;
            int h = Mathf.Min(dst.h, Mathf.Min(fromPix.h, toPix.h));
            int shift = Mathf.RoundToInt(ease * w);
            int seamX = dir > 0 ? (w - shift) : shift;

            for (int y = 0; y < h; y++)
            {
                int dRow = (dst.h - 1 - y) * w;
                int fRow = (fromPix.h - 1 - y) * fromPix.w;
                int tRow = (toPix.h - 1 - y) * toPix.w;
                for (int x = 0; x < w; x++)
                {
                    if (dir > 0)
                    {
                        if (x < seamX) dst.px[dRow + x] = fromPix.px[fRow + x + shift];
                        else dst.px[dRow + x] = toPix.px[tRow + (x - seamX)];
                    }
                    else
                    {
                        if (x < seamX) dst.px[dRow + x] = toPix.px[tRow + (w - seamX + x)];
                        else dst.px[dRow + x] = fromPix.px[fRow + (x - seamX)];
                    }
                }
            }
            // 木製露店の境目柱 4px
            if (seamX > 2 && seamX < w - 2)
            {
                dst.Rect(seamX - 2, 0, 1, h, Game2DGaugeArt.Edge);
                dst.Rect(seamX - 1, 0, 2, h, new Color32(42, 30, 20, 255));
                dst.Rect(seamX + 1, 0, 1, h, Game2DGaugeArt.Edge);
            }
        }

        public void DrawOverlay(KitPix p)
        {
            if (_refillFx.Active)
            {
                float animT = animTimeOverride ?? Time.unscaledTime;
                Game2DShopRefillFx.DrawRefillOverlay(p, _refillFx, animT);
                return;
            }
            if (_termHover != null)
            {
                TermText.Tip(p, _termHover, _termHoverAt, allowLeftClick: true);
                return;
            }
            if (_hoverKw && _kwR.width > 0)
            {
                string tip = ResolveAxisBannerText();
                if (!string.IsNullOrEmpty(tip))
                {
                    DrawKwBanner(p, tip, _kwR);
                    return;
                }
            }
            if (_hoverBtn >= 0 && _hoverBtn < buttons.Count && _hoverBtn < _btnR.Count)
            {
                string tip = buttons[_hoverBtn].tip;
                if (!string.IsNullOrEmpty(tip))
                    Game2DModal.ItemTip(p, SplitTip(tip), _btnR[_hoverBtn]);
            }
        }

        private string ResolveAxisBannerText()
        {
            if (lockedAxes != null && lockedAxes.Count > 0)
            {
                string slotNote = (_hoverKwSlot >= 0 && _hoverKwSlot < lockedAxes.Count)
                    ? "（枠" + (_hoverKwSlot + 1) + ": " + lockedAxes[_hoverKwSlot] + "）"
                    : "";
                string joined = string.Join("・", lockedAxes);
                return kwLocked
                    ? "出現ロック: " + joined + slotNote
                    : "出現(" + lockedAxes.Count + "/4): " + joined + slotNote;
            }
            return kwTip;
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

        // ── 上段 HUD (v10: ウェブ風 3 タブ廃止・単一セクションプレート + Q3 `?` / 右: 4枠軸ラック + ユーザーキャニスター + K2ゴールドドラム) ──

        private void DrawTopHud(KitPix p)
        {
            var dst = new Game2DGaugeArt.PixTarget(p);

            // 左: 単一セクションネームプレート (`品棚` / `カード棚` / `売却`) + 独立 Q3 `?`
            string title = tab == TabShelf ? "品棚" : tab == TabCards ? "カード棚" : "売却";
            int tw = Game2DJpFont.Width(title) + 14;
            _titlePlateR = new RectInt(16, 8, tw, 19);
            p.DrawK5bFrame(16, 8, tw, 19, new Color32(26, 22, 20, 255), Game2DKit.K5bGoldMid, shadow: true);
            Game2DJpFont.Draw(p, title, 16 + 7, 11, Game2DGaugeArt.Bone);

            _shopHelpR = new RectInt(16 + tw + 3, 11, 12, 12);
            p.HelpChip(_shopHelpR, _hoverShopHelp);

            // 右端から 1) Kenney K2 アナログゴールドドラム → 2) ユーザー 10×14 キャニスタープレート → 3) コンテキスト計器
            int xr = 464;
            int dispGold = coins;
            Color32? goldFlash = null;
            if (_refillFx.Active)
            {
                dispGold = _refillFx.DisplayGold;
            }
            else if (_sellT0 >= 0f)
            {
                int got = SellArrived(out bool flash);
                dispGold = _sellGoldBefore + (_sellCoins > 0 ? _sellGain * got / _sellCoins : _sellGain);
                if (flash) goldFlash = FlashCol;
            }
            else if (_buyT0 >= 0f && BuyTick < BuyFxLen && _buySpent > 0)
            {
                dispGold = _buyGoldBefore - Mathf.Min(_buySpent, (BuyTick + 1) * Mathf.Max(1, (_buySpent + 7) / 8));
                goldFlash = Game2DKit.Red;
            }

            if (!_goldDrum.initialized) _goldDrum.SyncImmediate(dispGold);
            else if (!_goldDrum.IsRolling && _goldDrum.targetVal != dispGold && _refillFx.Active) _goldDrum.SyncImmediate(dispGold);
            int gw = Game2DGaugeArt.DrawAnalogGoldCounter(dst, xr, 8, _goldDrum, goldFlash, out int goldLeftX);
            _goldPillR = new RectInt(goldLeftX, 8, gw, 19);
            xr = goldLeftX - 4;

            int dispProv = _refillFx.Active ? _refillFx.DisplaySup : provision;
            int cw = Game2DShopRefillFx.DrawCompactCanisterPlate(dst, xr, 8, dispProv, provisionCap);
            xr -= cw + 4;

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
            else if (tab == TabShelf && (lockedAxes != null || !string.IsNullOrEmpty(kwLabel)))
            {
                Game2DMapInstruments.DrawMetaBoardAxisRack(
                    dst, xr, 8, lockedAxes, kwLocked,
                    _hoverKw ? _hoverKwSlot : -1,
                    _hoverKwHelp,
                    out _kwR, out _kwHelpR, out _kwSlotOriginX);
            }
            else if (tab == TabCards)
            {
                int dispDeck = (_buyT0 >= 0f && _buyFlyDeck && BuyTick < FlyFrom + FlyLen) ? _buyDeckBefore : deckCount;
                Color32 deckCol = (_buyT0 >= 0f && _buyFlyDeck && BuyTick >= FlyFrom + FlyLen) ? Game2DKit.Green : (_hoverDeck ? Game2DKit.Ivory : Game2DKit.Ink);
                string dVal = dispDeck + "枚";
                int dw = Game2DJpFont.Width("山札") + 4 + Game2DJpFont.Width(dVal) + 14;
                xr -= dw;
                _deckPillR = new RectInt(xr, 8, dw, 19);
                p.DrawK5bFrame(xr, 8, dw, 19, new Color32(26, 22, 20, 255), _hoverDeck ? Game2DKit.K5bAmberHi : Game2DKit.K5bGoldMid, shadow: true);
                int dx = xr + 7;
                dx += Game2DJpFont.Draw(p, "山札", dx, 11, Game2DKit.Dim) + 4;
                Game2DJpFont.Draw(p, dVal, dx, 11, deckCol);
            }
        }

        // ── タブ 0: 棚 (上段: 秘宝 6 / 下段: 消耗品 3 + 賽 1 + 素材 1 + 補給 1・縦仕切りなし) ──

        private bool DrawShelf(KitPix p, int glintTick, bool recordHits)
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
                if (recordHits) _itemR.Add(hitR);

                bool isSel = i == sel;
                bool isFocus = i == focus;
                // A-6: 確定選択 (isSel) のみ持ち上げ + 金枠 + ▼。ホバーのみ (isFocus && !isSel) は控えめな細角印のみ
                bool lift = isSel && !e.soldOut;

                int ix = cx - 16;
                int iy = shelfY - 31 - (lift ? 2 : 0);
                if (recordHits) _itemFxR.Add(new RectInt(ix, iy, 32, 32));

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
                        int bx = 445 - bw;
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

        private bool DrawCards(KitPix p, int glintTick, bool recordHits)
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
                // A-6: 確定選択 (isSel) のみ持ち上げ・金枠・▼・磨き真鍮値札。ホバーのみは控えめな細枠プレビュー
                int cy0 = 52 - (isSel && !c.soldOut ? 3 : 0);

                if (recordHits)
                {
                    _itemR.Add(new RectInt(cx0, 48, CW, 126));
                    _itemFxR.Add(new RectInt(cx0, cy0, CW, CH));
                }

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
            if (tab == TabShelf && focusIdx >= 0 && focusIdx < shelfItems.Count
                && shelfItems[focusIdx].actionId == ActionPack && !shelfItems[focusIdx].soldOut)
            {
                DrawProvisionDetailBottomBay(p);
                return false;
            }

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

        /// <summary>物資の包選択時の専用詳細ベイ (v9/v10 確定: 左 Plan B 数量ステッパー + 右 ミニバー無しのクリーン数値予報)。</summary>
        private void DrawProvisionDetailBottomBay(KitPix p)
        {
            const int DX = 16, DY = 176, DW = 448, DH = 58;
            p.DrawK5bFrame(DX, DY, DW, DH, Game2DKit.OffBody, Game2DKit.K5bGoldMid, shadow: true);

            // ヘッダ: 物資の包 | 補給・単価 NG   残M包
            Game2DJpFont.Draw(p, "物資の包", DX + 10, DY + 3, Game2DGaugeArt.Gold2);
            string stockS = "残" + provisionPacksLeft + "包";
            int stockW = Game2DJpFont.Width(stockS);
            Game2DJpFont.Draw(p, stockS, DX + DW - 10 - stockW, DY + 3, Game2DGaugeArt.Gold);
            string unitS = "補給・単価" + provisionUnitPrice + "G";
            Game2DJpFont.Draw(p, unitS, DX + DW - 10 - stockW - 10 - Game2DJpFont.Width(unitS), DY + 3, Game2DGaugeArt.DimC);
            p.Rect(DX + 10, DY + 15, DW - 20, 1, Game2DKit.K5bGoldDim);

            int dispProv = _refillFx.Active ? _refillFx.FromSup : provision;
            int dispCap = _refillFx.Active ? _refillFx.Cap : provisionCap;
            int dispCoins = _refillFx.Active ? _refillFx.GoldBefore : coins;
            int maxBuy = _refillFx.Active ? Mathf.Max(1, _refillFx.BoughtCount) : ProvisionMaxBuy;
            int effQty = _refillFx.Active ? _refillFx.BoughtCount : EffectiveProvisionQty();
            bool fullNow = !_refillFx.Active && dispProv >= dispCap && dispCap > 0;
            bool noGold = !_refillFx.Active && !fullNow && dispCoins < provisionUnitPrice;

            // 左カラム: 簡潔説明 + Plan B 数量ステッパー (`購入数 [−] [N包] [+] [最大]`)
            if (fullNow)
                Game2DJpFont.Draw(p, "※ 物資は満タンのため買えない", DX + 10, DY + 19, Game2DGaugeArt.RedHi);
            else if (noGold)
                Game2DJpFont.Draw(p, "※ 所持金が足りない（単価 " + provisionUnitPrice + "G）", DX + 10, DY + 19, Game2DGaugeArt.RedHi);
            else
                Game2DJpFont.Draw(p, "1包につき物資を" + ItemSystem.Shop.ShopManager.ProvisionPackAmount + "補給（上限 " + dispCap + "）", DX + 10, DY + 19, Game2DGaugeArt.Bone);

            string activePress = Time.unscaledTime < _pressStepperUntil ? _pressStepper : null;
            Game2DShopRefillFx.DrawCompactProvisionStepper(
                p, DX + 10, DY + 34, dispProv, dispCap, effQty, maxBuy,
                _hoverStepper, activePress, out _stepDecR, out _stepIncR, out _stepMaxR);

            // 中央仕切り線
            p.Rect(238, DY + 19, 1, 34, new Color32(62, 50, 34, 255));

            // 右カラム: ミニバー無し・ユーザー 10×14 キャニスター + 購入前後数値 + 合計/残金
            Game2DGaugeArt.DrawProvisionCanister(p, 248, DY + 18, dispProv <= 0);
            int tx = 262;
            if (fullNow)
            {
                string curS = dispProv.ToString();
                tx += Game2DJpFont.Draw(p, curS, tx, DY + 20, Game2DGaugeArt.Gold2);
                Game2DJpFont.Draw(p, "/" + dispCap, tx, DY + 20, Game2DGaugeArt.DimC);
                string fullLbl = "満タン";
                Game2DJpFont.Draw(p, fullLbl, 454 - Game2DJpFont.Width(fullLbl), DY + 20, Game2DGaugeArt.Gold2);
                string remLbl = "残 " + dispCoins + "G";
                Game2DJpFont.Draw(p, remLbl, 454 - Game2DJpFont.Width(remLbl), DY + 38, Game2DGaugeArt.DimC);
            }
            else
            {
                int afterSup = _refillFx.Active ? _refillFx.ToSup : Mathf.Min(dispCap, dispProv + effQty * ItemSystem.Shop.ShopManager.ProvisionPackAmount);
                int totalCost = _refillFx.Active ? _refillFx.TotalCost : effQty * provisionUnitPrice;
                int remGold = Mathf.Max(0, dispCoins - totalCost);

                string curS = dispProv.ToString();
                tx += Game2DJpFont.Draw(p, curS, tx, DY + 20, Game2DGaugeArt.Bone) + 3;
                // 5px 右向き矢印 `→`
                p.Rect(tx, DY + 26, 5, 1, Game2DGaugeArt.DimC);
                p.Set(tx + 3, DY + 25, Game2DGaugeArt.DimC);
                p.Set(tx + 3, DY + 27, Game2DGaugeArt.DimC);
                tx += 8;

                string afterS = afterSup.ToString();
                tx += Game2DJpFont.Draw(p, afterS, tx, DY + 20, effQty > 0 ? GreenHi : Game2DGaugeArt.DimC);
                Game2DJpFont.Draw(p, "/" + dispCap, tx, DY + 20, Game2DGaugeArt.DimC);

                if (effQty > 0)
                {
                    string gainS = "+" + (afterSup - dispProv);
                    Game2DJpFont.Draw(p, gainS, 454 - Game2DJpFont.Width(gainS), DY + 20, GreenHi);
                }

                Game2DJpFont.Draw(p, "計", 248, DY + 38, Game2DGaugeArt.DimC);
                Game2DJpFont.Draw(p, totalCost + "G", 264, DY + 38, effQty > 0 ? Game2DGaugeArt.Gold : Game2DGaugeArt.RedHi);
                string remS = "残 " + remGold + "G";
                Game2DJpFont.Draw(p, remS, 454 - Game2DJpFont.Width(remS), DY + 38, Game2DGaugeArt.DimC);
            }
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
                if (e.soldOut) return null;
                if (e.actionId == ActionPack)
                {
                    if (_refillFx.Active) return _refillFx.TotalCost + "G";
                    int effQty = EffectiveProvisionQty();
                    return (effQty > 0 ? effQty * provisionUnitPrice : provisionUnitPrice) + "G";
                }
                return !string.IsNullOrEmpty(e.detailPriceText) ? e.detailPriceText : e.priceText;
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
            {
                if (sel < 0 || sel >= shelfItems.Count) return true;
                var e = shelfItems[sel];
                if (e.soldOut) return true;
                if (e.actionId == ActionPack) return ProvisionMaxBuy <= 0;
                return e.disabled;
            }
            if (tab == TabCards)
                return sel < 0 || sel >= cardItems.Count || cardItems[sel].disabled || cardItems[sel].soldOut;
            return sel < 0 || sel >= sellItems.Count;
        }

        private void DrawBottomButtons(KitPix p)
        {
            const int BY = 236, BH = 23, Gap = 4;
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
                widths[i] = Mathf.Max(b.primary ? 66 : 44, iconW + lw + vw + 14);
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
                // 有料リロール群 (rerollMark) と主ボタン (買う/売る) の間に広めの隙間 (9px) を空けて誤クリックを防ぐ
                if (prevWasPrimary && buttons[i].rerollMark) rx -= 9;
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
            return Game2DShopRefillFx.DrawBrassPricePlaque(
                p, cx, y, maxW, priceText, rarity, selected, hovered, disabled, soldOut, glintTick, DrawGem2x2);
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
            float dt = Mathf.Min(0.05f, Time.unscaledDeltaTime);

            // 1) 物資補給モノリシックゲージ高速演出
            if (_refillFx.Active)
            {
                _refillFx.Step(dt);
                _goldDrum.Step(dt, _refillFx.DisplayGold);
                dirty = true;
            }
            else
            {
                int goldTarget = coins;
                if (_sellT0 >= 0f)
                {
                    int got = SellArrived(out _);
                    goldTarget = _sellGoldBefore + (_sellCoins > 0 ? _sellGain * got / _sellCoins : _sellGain);
                }
                else if (_buyT0 >= 0f && BuyTick < BuyFxLen && _buySpent > 0)
                {
                    goldTarget = _buyGoldBefore - Mathf.Min(_buySpent, (BuyTick + 1) * Mathf.Max(1, (_buySpent + 7) / 8));
                }
                if (_goldDrum.Step(dt, goldTarget)) dirty = true;
            }

            // 2) 品棚 ⇔ カード棚 0.20s 水平木製屋台パン
            if (_panActive)
            {
                _panT += dt;
                if (_panT >= PanDur) { _panActive = false; _panT = 0f; }
                dirty = true;
            }

            // 3) 25fps ランタン呼吸光 & 浮遊矢印明滅ティック
            int animTick = Mathf.FloorToInt(Time.unscaledTime * 25f);
            if (animTick != _animTickSeen) { _animTickSeen = animTick; dirty = true; }

            if (_pressStepper != null && Time.unscaledTime >= _pressStepperUntil)
            {
                _pressStepper = null;
                dirty = true;
            }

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

            // 物資補給演出中のクリックはスキップ (0.16s 経過後) のみ受理し背後の誤操作を防ぐ
            if (_refillFx.Active)
            {
                if (inside && click && _refillFx.CanSkip)
                {
                    _refillFx.Skip();
                    _goldDrum.SyncImmediate(coins);
                    return true;
                }
                return false;
            }

            int hi = -1, hb = -1, hkwSlot = -1;
            bool hkw = false, hdk = false, hdt = false, hsh = false, hkh = false, harr = false;
            string hst = null;
            string tm = null;
            RectInt ta = default;

            if (inside)
            {
                hsh = Hit(local, _shopHelpR);
                hkh = Hit(local, _kwHelpR);
                harr = Hit(local, _arrowR);
                if (Hit(local, _stepDecR)) hst = "dec";
                else if (Hit(local, _stepIncR)) hst = "inc";
                else if (Hit(local, _stepMaxR)) hst = "max";
                for (int i = 0; i < _itemR.Count; i++) if (Hit(local, _itemR[i])) { hi = i; break; }
                for (int i = 0; i < _btnR.Count; i++) if (Hit(local, _btnR[i])) { hb = i; break; }
                hkw = Hit(local, _kwR);
                if (hkw && _kwSlotOriginX >= 0 && local.y >= _kwR.y + 2 && local.y < _kwR.y + 17)
                {
                    int relX = Mathf.FloorToInt(local.x) - _kwSlotOriginX;
                    if (relX >= 0 && relX < 4 * 17 && (relX % 17) < 16) hkwSlot = relX / 17;
                }
                hdk = Hit(local, _deckPillR);
                hdt = Hit(local, _descToggleR);
                tm = TermText.At(_termHits, Mathf.FloorToInt(local.x), Mathf.FloorToInt(local.y), out ta);
            }

            if (_suppressHoverUntilMove)
            {
                if (!inside || hi < 0 || (local - _suppressMousePos).sqrMagnitude > 9f)
                    _suppressHoverUntilMove = false;
            }

            bool dirty = hi != _hoverItem || hb != _hoverBtn || hkw != _hoverKw || hkwSlot != _hoverKwSlot
                      || hdk != _hoverDeck || hdt != _hoverDescToggle || hsh != _hoverShopHelp || hkh != _hoverKwHelp
                      || harr != _hoverArrow || hst != _hoverStepper || tm != _termHover;
            if (hi >= 0 && hi != _hoverItem && !_suppressHoverUntilMove)
            {
                Game2DSfx.Play("ui_hover", 0.65f);
                if (_showDialogue) { _showDialogue = false; dirty = true; }
            }
            else if ((harr && !_hoverArrow) || (hst != null && hst != _hoverStepper) || (hdk && !_hoverDeck) || (hdt && !_hoverDescToggle) || (hsh && !_hoverShopHelp) || (hkh && !_hoverKwHelp) || (hb >= 0 && hb != _hoverBtn && hb < buttons.Count && !IsButtonDisabled(buttons[hb])))
            {
                Game2DSfx.Play("ui_hover", 0.7f);
            }
            else if (hi >= 0 && !_suppressHoverUntilMove && _showDialogue)
            {
                _showDialogue = false;
                dirty = true;
            }

            _hoverItem = hi;
            _hoverBtn = hb;
            _hoverKw = hkw;
            _hoverKwSlot = hkwSlot;
            _hoverDeck = hdk;
            _hoverDescToggle = hdt;
            _hoverShopHelp = hsh;
            _hoverKwHelp = hkh;
            _hoverArrow = harr;
            _hoverStepper = hst;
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

            // 浮遊ゴールド矢印 (▶ 札 / ◀ 品) で品棚 ⇔ カード棚を水平パン切替
            if (harr)
            {
                ResetDoubleClick();
                int nextTab = tab == TabShelf ? TabCards : TabShelf;
                Game2DSfx.Play("ui_tab");
                onTab?.Invoke(nextTab);
                return true;
            }

            // Plan B 物資まとめ買いステッパーボタン ([−] [+] [最大])
            if (hst != null)
            {
                ResetDoubleClick();
                SelectProvisionPackEntry();
                _pressStepper = hst;
                _pressStepperUntil = Time.unscaledTime + 0.10f;
                int maxBuy = ProvisionMaxBuy;
                if (maxBuy <= 0) { Game2DSfx.Error(); return true; }
                int before = EffectiveProvisionQty();
                if (hst == "dec") provisionQty = Mathf.Max(1, before - 1);
                else if (hst == "inc") provisionQty = Mathf.Min(maxBuy, before + 1);
                else if (hst == "max") provisionQty = maxBuy;
                Game2DSfx.Play(provisionQty != before ? "ui_click" : "ui_hover", 0.8f);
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

        private void SelectProvisionPackEntry()
        {
            if (tab != TabShelf) return;
            for (int i = 0; i < shelfItems.Count; i++)
                if (shelfItems[i].actionId == ActionPack) { sel = i; _showDialogue = false; return; }
        }

        private bool IsProvisionDetailActive()
        {
            if (tab != TabShelf || _showDialogue) return false;
            int f = FocusIndex;
            return f >= 0 && f < shelfItems.Count && shelfItems[f].actionId == ActionPack && !shelfItems[f].soldOut;
        }

        public static bool IsTradeAction(string action)
            => action == "buy" || action == "buy_card" || action == "sell";

        private bool IsEntryDoubleClickable(int idx)
        {
            if (tab == TabShelf && idx >= 0 && idx < shelfItems.Count)
            {
                var e = shelfItems[idx];
                if (e.actionId == ActionPack) return !e.soldOut && ProvisionMaxBuy > 0;
                return !e.disabled && !e.soldOut;
            }
            if (tab == TabCards && idx >= 0 && idx < cardItems.Count)
                return !cardItems[idx].disabled && !cardItems[idx].soldOut;
            return false;
        }

        public bool Keys()
        {
            bool dirty = StepFx();

            // 物資補給演出中のキー入力はスキップのみ受理する
            if (_refillFx.Active)
            {
                bool skipKey = Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return)
                            || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Escape);
                if (Input.GetKeyDown(KeyCode.Space)) GameLoop.GameManager.ScreenUsedSpaceFrame = Time.frameCount;
                if (skipKey && _refillFx.CanSkip)
                {
                    _refillFx.Skip();
                    _goldDrum.SyncImmediate(coins);
                    return true;
                }
                return dirty;
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                ResetDoubleClick();
                Game2DSfx.Play("ui_click");
                onAction?.Invoke(tab == TabSell ? "close_sell" : "leave", sel);
                return true;
            }

            // Tab / E / Q: 品棚 ⇔ カード棚の水平パン切替 (売却中は元の棚へ戻る)
            if (Input.GetKeyDown(KeyCode.Tab) || Input.GetKeyDown(KeyCode.E) || Input.GetKeyDown(KeyCode.Q))
            {
                Game2DSfx.Play("ui_tab");
                if (tab == TabSell) onAction?.Invoke("close_sell", sel);
                else onTab?.Invoke(tab == TabShelf ? TabCards : TabShelf);
                return true;
            }
            if (Input.GetKeyDown(KeyCode.V))
            {
                ItemCardInfo.ToggleSimpleDescMode();
                Game2DSfx.Play("ui_click");
                return true;
            }

            // Plan B 物資数量ステッパー: キーボード (-/+, [/]) および詳細ベイ・物資の包ホバー中のホイール操作
            if (IsProvisionDetailActive())
            {
                int delta = 0;
                if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus) || Input.GetKeyDown(KeyCode.LeftBracket)) delta = -1;
                else if (Input.GetKeyDown(KeyCode.Plus) || Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus) || Input.GetKeyDown(KeyCode.RightBracket)) delta = 1;
                else if (_lastPointerInside && (Hit(_lastPointerLocal, _bottomBayR) || (_hoverItem >= 0 && _hoverItem < shelfItems.Count && shelfItems[_hoverItem].actionId == ActionPack)))
                {
                    float scroll = Input.mouseScrollDelta.y;
                    if (scroll > 0.05f) delta = 1;
                    else if (scroll < -0.05f) delta = -1;
                }
                if (delta != 0)
                {
                    int maxBuy = ProvisionMaxBuy;
                    if (maxBuy > 0)
                    {
                        SelectProvisionPackEntry();
                        int before = EffectiveProvisionQty();
                        provisionQty = Mathf.Clamp(before + delta, 1, maxBuy);
                        if (provisionQty != before)
                        {
                            _pressStepper = delta > 0 ? "inc" : "dec";
                            _pressStepperUntil = Time.unscaledTime + 0.08f;
                            Game2DSfx.Play("ui_click", 0.8f);
                            return true;
                        }
                    }
                }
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
