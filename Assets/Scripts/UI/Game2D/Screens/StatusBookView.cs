using System;
using System.Collections.Generic;
using CombatSystem;
using EventSystem.TimedEffects;
using GameLoop;
using ItemSystem;
using ItemSystem.PassiveSkills;
using MetaProgression;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// ステータス画面専用の見開き本ネイティブ UI (<c>480×270</c>・<see cref="ScreenDef.bare"/> の <see cref="IModalCanvas"/>)。
    /// <para>旧職業選択の未使用素材 <c>Materials/kit_gui/book.png</c> (およびページめくり <c>book2.png</c>/<c>book3.png</c>・机 <c>desk.png</c>) を
    /// 古紙ティントで流用し、3 頁構成 (<c>状態</c> / <c>挑戦</c> / <c>整備盤</c>) を枠線レスの書面レイアウトで描く。</para>
    /// <list type="bullet">
    /// <item>状態 (1-2頁): 艶消しインク HP 目盛りバー、対称 38×38 武器プレート (32×32 原寸)、中央揃え 11×12 賽出目、整備盤流用 16×16 能力値アイコン付き 2 列台帳、出現タグ、バフ (青統一)・デバフ (赤統一)、欄外注記詳細。</item>
    /// <item>挑戦 (3-4頁): 難度 10 目盛り、見開き 3 枚＋ページ送り (最大 10 枚)、大罪の封蝋印、累計トラッカー付き欄外注記。</item>
    /// <item>整備盤 (5-6頁): <see cref="MetaBoardView.DrawSnapshotBoard"/> 共用の実体ポリオミノチップ＋内蔵液晶 (130×130 閲覧専用)、基礎補正合計、組込パネル索引、選択詳細。</item>
    /// </list>
    /// </summary>
    public sealed class StatusBookView : IModalCanvas
    {
        public const int W = Game2DLayout.Width;   // 480
        public const int H = Game2DLayout.Height;  // 270

        private const int BookX = 12, BookY = 24, BookW = 456, BookH = 224;
        private const int LeftX = 30, LeftY = 34, PageW = 196;
        private const int RightX = 254, RightY = 34;
        private const int PlateX = LeftX + (PageW - 130) / 2;   // 63
        private const int PlateY = LeftY + 18;                  // 52
        private const float FlipDuration = 0.135f;

        // ── 古紙・インク配色 (v7.3 確定パレット・約 76% 暖色ティント) ──
        private static readonly Color32
            CPaper    = new Color32(160, 134, 96, 255),
            CWashSel  = new Color32(176, 150, 110, 255),
            CWashSoft = new Color32(149, 124, 88, 255),
            CWashSin  = new Color32(158, 121, 96, 255),
            CInk      = new Color32(24, 15, 10, 255),
            CInkSub   = new Color32(64, 46, 30, 255),
            CInkDim   = new Color32(94, 73, 50, 255),
            CRule     = new Color32(124, 101, 71, 255),
            CRuleLt   = new Color32(138, 114, 81, 255),
            CHead     = new Color32(92, 32, 20, 255),
            CWaxRed   = new Color32(128, 34, 34, 255),
            CWaxHi    = new Color32(176, 68, 60, 255),
            CGood     = new Color32(16, 74, 34, 255),
            CBlueInk  = new Color32(18, 54, 100, 255),
            CGoldInk  = new Color32(112, 62, 10, 255),
            CDebHdr   = new Color32(120, 26, 28, 255),
            CBuffHdr  = new Color32(22, 58, 102, 255),
            CBuffBg   = new Color32(32, 56, 82, 255),
            CBuffRim  = new Color32(22, 38, 58, 255),
            CBuffPip  = new Color32(104, 184, 232, 255),
            CBuffTxt  = new Color32(224, 234, 242, 255),
            CBuffVal  = new Color32(154, 214, 246, 255),
            CDebBg    = new Color32(100, 32, 36, 255),
            CDebRim   = new Color32(64, 18, 22, 255),
            CDebPip   = new Color32(226, 98, 92, 255),
            CDebTxt   = new Color32(240, 226, 220, 255),
            CDebVal   = new Color32(246, 182, 172, 255),
            CDeskInk  = new Color32(236, 228, 208, 255),
            CDeskDim  = new Color32(176, 162, 140, 255),
            CDeskGold = new Color32(242, 204, 110, 255),
            CDeskOut  = new Color32(16, 12, 10, 255),
            CBlack    = new Color32(0, 0, 0, 255);

        // ── 静的キャッシュ (机・見開き本・ページめくり 2 コマ) ──
        private static Color32[] _deskCache;
        private static KitSrc _bookSpreadCache;
        private static KitSrc _flip2Right, _flip2Left, _flip3Right, _flip3Left;
        private static bool _artBuilt;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticCache()
        {
            _artBuilt = false;
            _deskCache = null;
            _bookSpreadCache = null;
            _flip2Right = _flip2Left = _flip3Right = _flip3Left = null;
        }

        public Action onClose;

        // ── 画面状態 ──
        private int _tab;           // 0 = 状態, 1 = 挑戦, 2 = 整備盤
        private int _statusFocus;   // 0..N-1 (0..5 = 6能力, 6 = 武器, 7 = 賽, 8.. = タグ/バフ/デバフ)
        private int _chPage;
        private int _chFocus;       // 0..2 (頁内の選択カード)
        private int _mbScroll;
        private int _mbFocus;       // 0..placements.Count-1

        private float _flipT0 = -10f;
        private int _flipDir = 1;   // +1: 右→左めくり, -1: 左→右めくり

        // ── ヒット領域 (毎 Draw で構築) ──
        private readonly RectInt[] _tabR = new RectInt[3];
        private RectInt _closeR, _chPrevR, _chNextR;
        private bool _hoverClose, _hoverChPrev, _hoverChNext;
        private int _hoverTab = -1;

        private struct HitEntry
        {
            public RectInt rect;
            public string title;
            public string modeTag;
            public List<(string text, Color32 col)> lines;
        }
        private readonly List<HitEntry> _statusHits = new List<HitEntry>(24);
        private readonly List<RectInt> _chCardHits = new List<RectInt>(3);
        private readonly List<(RectInt rect, int idx, string id)> _mbRowHits = new List<(RectInt, int, string)>(8);
        private readonly List<BoardPlacement> _mbPlacements = new List<BoardPlacement>(9);
        private readonly List<string> _mbStatTokens = new List<string>(18);

        private struct ChipInfo
        {
            public string label, val, detailTitle, detailBody, detailSub;
            public bool isBuff;
        }
        private readonly List<ChipInfo> _buffs = new List<ChipInfo>(12);
        private readonly List<ChipInfo> _debuffs = new List<ChipInfo>(12);

        public void ResetView(int startTab = 0)
        {
            _tab = Mathf.Clamp(startTab, 0, 2);
            _statusFocus = 0;
            _chPage = 0;
            _chFocus = 0;
            _mbScroll = 0;
            _mbFocus = 0;
            _flipT0 = -10f;
            _hoverTab = -1;
            _hoverClose = _hoverChPrev = _hoverChNext = false;
        }

        private void SwitchTab(int nextTab)
        {
            nextTab = ((nextTab % 3) + 3) % 3;
            if (nextTab == _tab) return;
            _flipDir = nextTab > _tab ? 1 : -1;
            if (_tab == 2 && nextTab == 0) _flipDir = 1;
            else if (_tab == 0 && nextTab == 2) _flipDir = -1;
            _tab = nextTab;
            _flipT0 = Time.unscaledTime;
            Game2DSfx.Play("ui_tab");
        }

        private bool IsFlipping => (Time.unscaledTime - _flipT0) >= 0f && (Time.unscaledTime - _flipT0) < FlipDuration;

        // ============================================================
        //  アート構築 (kit_gui/book + book2 + book3 + desk を 1 回だけ生成)
        // ============================================================

        private static void EnsureArt()
        {
            if (_artBuilt) return;
            _artBuilt = true;

            // 1) 木目机 (kit_gui/desk: 480×270 ネイティブ版は 1:1 転送、旧小画像は左半分を左右ミラー＋暗化 0.30/0.26/0.23)
            _deskCache = new Color32[W * H];
            var desk = Game2DKit.LoadResourceTex("Game2D/Materials/kit_gui/desk");
            if (desk != null && desk.w >= W && desk.h >= H)
            {
                for (int y = 0; y < H; y++)
                {
                    int srcRow = y * desk.w;
                    int dstRow = (H - 1 - y) * W;
                    for (int x = 0; x < W; x++)
                    {
                        var c = desk.px[srcRow + x];
                        _deskCache[dstRow + x] = new Color32(
                            (byte)Mathf.RoundToInt(c.r * 0.30f),
                            (byte)Mathf.RoundToInt(c.g * 0.26f),
                            (byte)Mathf.RoundToInt(c.b * 0.23f), 255);
                    }
                }
            }
            else if (desk != null && desk.w >= 126 && desk.h > 0)
            {
                const int srcX0 = 6, srcW = 120;
                for (int y = 0; y < H; y++)
                {
                    int sy = Mathf.Clamp(y * desk.h / H, 0, desk.h - 1);
                    int dstRow = (H - 1 - y) * W;
                    for (int x = 0; x < W; x++)
                    {
                        int halfX = x < 240 ? x : (W - 1 - x);
                        int sx = srcX0 + Mathf.Clamp(halfX * srcW / 240, 0, srcW - 1);
                        var c = desk.px[sy * desk.w + sx];
                        _deskCache[dstRow + x] = new Color32(
                            (byte)Mathf.RoundToInt(c.r * 0.30f),
                            (byte)Mathf.RoundToInt(c.g * 0.26f),
                            (byte)Mathf.RoundToInt(c.b * 0.23f), 255);
                    }
                }
            }
            else
            {
                var fallback = new Color32(22, 16, 13, 255);
                for (int i = 0; i < _deskCache.Length; i++) _deskCache[i] = fallback;
            }

            // 2) 見開き本 (kit_gui/book 右半 x=15..142, y=13..169 を 9-slice 拡張→左右ミラー→古紙ティント)
            var book = Game2DKit.LoadResourceTex("Game2D/Materials/kit_gui/book");
            if (book != null && book.w >= 142 && book.h >= 169)
            {
                _bookSpreadCache = BuildAgedOpenBook(book);
            }

            // 3) ページめくり 2 コマ (kit_gui/book2, book3 を高さスケール＋古紙ティント)
            var b2 = Game2DKit.LoadResourceTex("Game2D/Materials/kit_gui/book2");
            var b3 = Game2DKit.LoadResourceTex("Game2D/Materials/kit_gui/book3");
            if (b2 != null)
            {
                _flip2Right = BuildAgedFlipFrame(b2, 162, 218, mirror: false);
                _flip2Left  = BuildAgedFlipFrame(b2, 162, 218, mirror: true);
            }
            if (b3 != null)
            {
                _flip3Right = BuildAgedFlipFrame(b3, 74, 218, mirror: false);
                _flip3Left  = BuildAgedFlipFrame(b3, 74, 218, mirror: true);
            }
        }

        private static KitSrc BuildAgedOpenBook(KitSrc raw)
        {
            const int cropX = 15, cropY = 13, sw = 127, sh = 156;
            const int halfW = BookW / 2;   // 228
            const int lx0 = 28, lx1 = 96;
            const int ty0 = 24, ty1 = 116;
            int mw = halfW - lx0 - (sw - lx1);
            int mh = BookH - ty0 - (sh - ty1);

            var spread = new KitSrc { w = BookW, h = BookH, px = new Color32[BookW * BookH] };
            var rng = new System.Random(42);

            for (int y = 0; y < BookH; y++)
            {
                int sy = y < ty0 ? y : (y < ty0 + mh ? ty0 + (y - ty0) * (ty1 - ty0) / mh : ty1 + (y - ty0 - mh));
                sy = Mathf.Clamp(sy, 0, sh - 1);
                float yb = Mathf.Max(0f, (y / (float)(BookH - 1) - 0.65f) / 0.35f);

                for (int rx = 0; rx < halfW; rx++)
                {
                    int sx = rx < lx0 ? rx : (rx < lx0 + mw ? lx0 + (rx - lx0) * (lx1 - lx0) / mw : lx1 + (rx - lx0 - mw));
                    sx = Mathf.Clamp(sx, 0, sw - 1);
                    var c = raw.px[(cropY + sy) * raw.w + (cropX + sx)];
                    if (c.a == 0) continue;

                    // 右頁と左頁へ対称書き込み（背表紙中心で陰影・紙ムラを個別付与）
                    for (int side = 0; side < 2; side++)
                    {
                        int x = side == 0 ? (halfW - 1 - rx) : (halfW + rx);
                        float distSpine = Mathf.Abs(x - BookW * 0.5f) / (BookW * 0.5f);
                        float spineShade = Mathf.Max(0f, 1f - distSpine / 0.14f) * 0.11f;
                        float f = Mathf.Max(0.80f, 1f - spineShade - yb * 0.06f);
                        if (c.r > 195 && c.g > 175 && c.b > 130)
                        {
                            double roll = rng.NextDouble();
                            if (roll < 0.018) f *= 0.945f;
                            else if (roll < 0.028) f *= 1.03f;
                        }
                        spread.px[y * BookW + x] = new Color32(
                            (byte)Mathf.Clamp(Mathf.RoundToInt(c.r * 0.76f * f), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(c.g * 0.71f * f), 0, 255),
                            (byte)Mathf.Clamp(Mathf.RoundToInt(c.b * 0.65f * f), 0, 255),
                            c.a);
                    }
                }
            }

            // 紙端のごく控えめな古紙しみ (paper.png 調)
            int[,] spots = {
                { 38, 198, 9, 5 }, { 205, 42, 7, 4 }, { 272, 196, 8, 5 },
                { 420, 48, 10, 5 }, { 414, 188, 7, 4 }, { 44, 52, 6, 4 }
            };
            for (int si = 0; si < spots.GetLength(0); si++)
            {
                int sx = spots[si, 0], sy = spots[si, 1], spw = spots[si, 2], sph = spots[si, 3];
                for (int dy = 0; dy < sph; dy++)
                    for (int dx = 0; dx < spw; dx++)
                    {
                        if ((dx == 0 || dx == spw - 1) && (dy == 0 || dy == sph - 1)) continue;
                        int px = sx + dx, py = sy + dy;
                        if (px < 0 || px >= BookW || py < 0 || py >= BookH) continue;
                        var q = spread.px[py * BookW + px];
                        if (q.a > 0 && q.r > 120)
                            spread.px[py * BookW + px] = new Color32((byte)(q.r * 0.94f), (byte)(q.g * 0.93f), (byte)(q.b * 0.91f), q.a);
                    }
            }
            return spread;
        }

        private static KitSrc BuildAgedFlipFrame(KitSrc raw, int dstW, int dstH, bool mirror)
        {
            // 非透明領域をトリミングしてから目標サイズへニアレスト拡張＋古紙ティント
            int x0 = raw.w, y0 = raw.h, x1 = -1, y1 = -1;
            for (int y = 0; y < raw.h; y++)
                for (int x = 0; x < raw.w; x++)
                    if (raw.px[y * raw.w + x].a >= 128)
                    {
                        if (x < x0) x0 = x; if (x > x1) x1 = x;
                        if (y < y0) y0 = y; if (y > y1) y1 = y;
                    }
            if (x1 < x0 || y1 < y0) return null;
            int cw = x1 - x0 + 1, ch = y1 - y0 + 1;
            var dst = new KitSrc { w = dstW, h = dstH, px = new Color32[dstW * dstH] };
            for (int y = 0; y < dstH; y++)
            {
                int sy = y0 + Mathf.Clamp(y * ch / dstH, 0, ch - 1);
                for (int x = 0; x < dstW; x++)
                {
                    int sx0 = Mathf.Clamp(x * cw / dstW, 0, cw - 1);
                    int sx = x0 + (mirror ? (cw - 1 - sx0) : sx0);
                    var c = raw.px[sy * raw.w + sx];
                    if (c.a < 128) continue;
                    dst.px[y * dstW + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(c.r * 0.78f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(c.g * 0.73f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(c.b * 0.67f), 0, 255),
                        255);
                }
            }
            return dst;
        }

        // ============================================================
        //  描画エントリ (IModalCanvas.Draw)
        // ============================================================

        public bool Draw(KitPix p, RectInt area, int glintTick)
        {
            EnsureArt();
            var gm = GameManager.Instance;
            var run = gm?.Run;
            int challengeN = run?.challengePicks?.Count ?? 0;

            DrawBookShell(p, run, challengeN);

            bool needAnim = false;
            if (_tab == 0) DrawStatusPage(p, gm, run);
            else if (_tab == 1) DrawChallengePage(p, run);
            else needAnim |= DrawMetaBoardPage(p, run, glintTick);

            if (IsFlipping)
            {
                DrawFlipOverlay(p);
                needAnim = true;
            }
            return needAnim;
        }

        public void DrawOverlay(KitPix p) { }

        private void DrawBookShell(KitPix p, RunState run, int challengeN)
        {
            // 1) 木目机背景 (高速コピー)
            if (_deskCache != null && p.w == W && p.h == H)
                Array.Copy(_deskCache, p.px, _deskCache.Length);
            else
                p.Rect(0, 0, p.w, p.h, new Color32(18, 13, 11, 255));

            // 本の落ち影
            BlendRect(p, BookX + 3, BookY + 6, BookW, BookH, new Color32(6, 4, 4, 175));

            // 2) 上部 栞タブ (状態 / 挑戦 N / 整備盤)
            string[] tabLabels = { "状態", challengeN > 0 ? "挑戦 " + challengeN : "挑戦", "整備盤" };
            Color32[] tabHi = { new Color32(64, 80, 114, 255), new Color32(124, 44, 46, 255), new Color32(102, 80, 48, 255) };
            Color32[] tabLo = { new Color32(36, 46, 70, 255), new Color32(76, 24, 28, 255), new Color32(60, 46, 26, 255) };

            int tx = 28;
            for (int i = 0; i < 3; i++)
            {
                bool act = i == _tab;
                bool hov = i == _hoverTab;
                int tw = Game2DJpFont.Width(tabLabels[i]) + 20;
                if (act)
                {
                    _tabR[i] = new RectInt(tx, 5, tw, 23);
                    DrawRibbonTab(p, tx, 5, tw, 23, tabLabels[i], tabHi[i], tabLo[i], true, false);
                }
                else
                {
                    _tabR[i] = new RectInt(tx, 8, tw, 18);
                    DrawRibbonTab(p, tx, 8, tw, 18, tabLabels[i], hov ? Brighten(tabHi[i], 1.25f) : tabHi[i], hov ? Brighten(tabLo[i], 1.20f) : tabLo[i], false, hov);
                }
                tx += tw + 4;
            }

            // 3) 机右上 コンパクト資源帯
            if (run != null)
            {
                int rx = W - 14;
                string sMat = "素材 " + run.weaponMaterials;
                rx -= Game2DJpFont.Width(sMat);
                DrawTextOut(p, sMat, rx, 9, CDeskInk, CDeskOut);
                rx -= 8;

                string sCoin = run.coins + "G";
                rx -= Game2DJpFont.Width(sCoin);
                DrawTextOut(p, sCoin, rx, 9, CDeskGold, CDeskOut);
                var coinIc = Game2DKit.UiIcon("coin");
                if (coinIc != null) { rx -= coinIc.w + 2; BlitSrc(p, coinIc, rx, 10); }
                rx -= 8;

                string sProv = "物資 " + run.provision + "/" + run.provisionCap;
                rx -= Game2DJpFont.Width(sProv);
                DrawTextOut(p, sProv, rx, 9, CDeskInk, CDeskOut);
                rx -= 8;

                string flLabel = run.Depth <= 0 ? "準備層" : "第" + run.Depth + "層";
                string sFl = flLabel + " " + run.totalBattles + "戦";
                rx -= Game2DJpFont.Width(sFl);
                DrawTextOut(p, sFl, rx, 9, CDeskDim, CDeskOut);
            }

            // 4) 見開き本本体 (kit_gui/book 古紙版)
            if (_bookSpreadCache != null)
                BlitSrc(p, _bookSpreadCache, BookX, BookY);
            else
            {
                p.Rect(BookX, BookY, BookW, BookH, CPaper);
                StrokeRect(p, BookX, BookY, BookW, BookH, CBlack);
            }

            // アクティブ栞耳を本の上縁へ継ぎ目なく接続
            if (_tab >= 0 && _tab < 3)
            {
                var r = _tabR[_tab];
                p.Rect(r.x + 2, BookY, r.width - 4, 5, CPaper);
            }

            // 5) 背表紙下端の赤布栞紐 (燕尾カット)
            int sx = BookX + BookW / 2 - 3;
            int sy = BookY + BookH - 5;
            p.Rect(sx, sy, 7, 15, new Color32(58, 16, 18, 255));
            p.Rect(sx + 1, sy, 5, 13, new Color32(124, 34, 36, 255));
            p.Rect(sx + 2, sy, 1, 11, new Color32(154, 52, 50, 255));
            // 燕尾切り欠き
            if (_deskCache != null)
            {
                CopyDeskPx(p, sx + 3, sy + 12);
                CopyDeskPx(p, sx + 3, sy + 13);
                CopyDeskPx(p, sx + 2, sy + 14);
                CopyDeskPx(p, sx + 3, sy + 14);
                CopyDeskPx(p, sx + 4, sy + 14);
            }

            // 6) 机下端 ガイド + 閉じるボタン
            DrawTextOut(p, "矢印/マウス 詳細   Q/E 頁をめくる   Esc 閉じる", 16, 253, CDeskDim, CDeskOut);
            _closeR = new RectInt(W - 82, 249, 68, 18);
            p.PlateB(_closeR, false, _hoverClose);
            string cl = "閉じる";
            DrawTextOut(p, cl, _closeR.x + (_closeR.width - Game2DJpFont.Width(cl)) / 2, _closeR.y + 3, CDeskInk, CDeskOut);
        }

        private static void CopyDeskPx(KitPix p, int x, int y)
        {
            if (_deskCache == null || x < 0 || x >= W || y < 0 || y >= H) return;
            p.Set(x, y, _deskCache[(H - 1 - y) * W + x]);
        }

        private void DrawFlipOverlay(KitPix p)
        {
            float u = Mathf.Clamp01((Time.unscaledTime - _flipT0) / FlipDuration);
            int step = u < 0.33f ? 0 : (u < 0.67f ? 1 : 2);
            if (_flipDir < 0) step = 2 - step;
            int spineX = BookX + BookW / 2;
            if (step == 0 && _flip2Right != null)
                BlitSrc(p, _flip2Right, spineX - 2, BookY + 2);
            else if (step == 1)
            {
                var f3 = _flipDir >= 0 ? _flip3Right : _flip3Left;
                if (f3 != null) BlitSrc(p, f3, _flipDir >= 0 ? spineX - 4 : spineX - f3.w + 4, BookY + 2);
            }
            else if (step == 2 && _flip2Left != null)
                BlitSrc(p, _flip2Left, spineX - _flip2Left.w + 2, BookY + 2);
        }

        // ============================================================
        //  PAGE 0: 状態 (1-2 頁)
        // ============================================================

        private void DrawStatusPage(KitPix p, GameManager gm, RunState run)
        {
            _statusHits.Clear();
            if (run == null) return;

            var cm = CombatManager.Instance;
            var ctx = PassiveSkillManager.Instance?.Context;
            bool inBattle = gm != null && gm.CurrentPhase == GameManager.GamePhase.Combat && cm != null && ctx != null;
            var hs = inBattle ? cm.PreviewHudStats() : default;

            var weapon = !string.IsNullOrEmpty(run.equippedWeaponId) ? ItemDatabase.Instance?.GetItem(run.equippedWeaponId) : null;
            string dieId = EquippedDie.IdOf(run);
            var dieItem = !string.IsNullOrEmpty(dieId) ? ItemDatabase.Instance?.GetItem(dieId) : null;
            int[] dieFaces = EquippedDie.FacesOf(dieId);

            // 非戦闘基礎値（戦闘中は差分表示の基準にも使う）
            int baseWepAtk = weapon != null && weapon.attackPower > 0 ? weapon.attackPower : 2;
            int gateBloodAtk = GateBoons.BloodAtk(run.gateBoon);
            int baseAtk = baseWepAtk + gateBloodAtk;

            int wepDef = weapon != null ? weapon.DefenseAt(run.weaponPlus) : 0;
            int metaDef = MetaBuffApplicator.GetArmorDefense();
            int baseDef = DefenseFormula.PlayerBaseDefense + wepDef + metaDef;

            int basePen = weapon != null ? weapon.ArmorPenAt(run.weaponPlus) : 0;

            float wepCrit = weapon != null ? weapon.critRatePct : 0f;
            float dagPlusCrit = (run.weaponPlus > 0 && weapon != null && weapon.family == ItemIds.FamilyDagger) ? 5f : 0f;
            float metaCrit = MetaBuffApplicator.GetCritRatePctBonus() * 100f;
            int baseCritPct = Mathf.RoundToInt(wepCrit + dagPlusCrit + metaCrit);

            float baseCritMul = MetaBuffApplicator.GetCriticalMultiplier() + MetaBuffApplicator.GetCritDamageBonus();

            int metaOutPct = MetaBuffApplicator.GetOutgoingDamagePct();
            int spiritPct = MetaBuffApplicator.GetBattleSpiritPct(run);
            int pendingConsPct = Mathf.Max(0, run.pendingConsDmgMultPct) + (run.pendingPolishArmed ? 150 : 0);
            int baseOutPct = metaOutPct + spiritPct + pendingConsPct;

            // 表示値（戦闘中は実効値、非戦闘は基礎値）
            int curAtk = inBattle ? hs.attack : baseAtk;
            int curDef = inBattle ? hs.defense : baseDef;
            int curPen = inBattle ? hs.pen : basePen;
            int curCritPct = inBattle ? Mathf.RoundToInt(hs.critRate * 100f) : baseCritPct;
            float curCritMul = inBattle ? hs.critMul : baseCritMul;
            int curOutPct = inBattle ? hs.outgoingPct : baseOutPct;

            int dAtk = inBattle ? curAtk - baseAtk : 0;
            int dDef = inBattle ? curDef - baseDef : 0;
            int dPen = inBattle ? curPen - basePen : 0;
            int dCrit = inBattle ? curCritPct - baseCritPct : 0;
            float dMul = inBattle ? (float)Math.Round(curCritMul - baseCritMul, 1) : 0f;
            int dOut = inBattle ? curOutPct - baseOutPct : 0;

            int shield = inBattle ? Mathf.Max(0, ctx.consShield) : (Mathf.Max(0, run.carriedShield) + Mathf.Max(0, run.pendingConsShield));

            // ── 左頁 ──
            Game2DJpFont.Draw(p, "潜航者の記録", LeftX, LeftY, CHead);
            string modeStr = inBattle ? "戦闘実効" : "基礎数値";
            int modeW = Game2DJpFont.Width(modeStr) + 10;
            FillChamfer(p, LeftX + PageW - modeW, LeftY, modeW, 13, inBattle ? CBuffBg : CInkSub, inBattle ? CBuffRim : CInk);
            Game2DJpFont.Draw(p, modeStr, LeftX + PageW - modeW + 5, LeftY + 1, CBuffTxt);
            DrawOrnamentRule(p, LeftX, LeftY + 15, PageW);

            // HP バー (艶消しインク目盛りバー + 整備盤 chip_hp ハート)
            int hy = LeftY + 22;
            var hpIcon = MetaBoardArt.Get("icons/chip_hp", true);
            if (hpIcon != null) DrawMaskIcon(p, hpIcon, LeftX + 6, hy + 6, new Color32(148, 36, 38, 255), new Color32(56, 18, 18, 255));
            DrawJournalHpBar(p, LeftX + 16, hy + 1, 104, 10, run.playerHP, run.playerMaxHP, shield);
            string hpTxt = run.playerHP + "/" + run.playerMaxHP;
            int nx = Game2DJpFont.Draw(p, hpTxt, LeftX + 124, hy, CInk);
            if (shield > 0)
                Game2DJpFont.Draw(p, "+盾" + shield, LeftX + 126 + nx, hy, CBlueInk);
            else if (run.lastStandActive)
                Game2DJpFont.Draw(p, "背水", LeftX + 128 + nx, hy, CDebHdr);

            // 武器＋賽エリア (枠なし書面、38×38 対称プレートに 32×32 原寸武器)
            int wy = LeftY + 40;
            DrawWeaponPlate(p, LeftX, wy, weapon);

            int wx = LeftX + 44;
            string wName = weapon != null && !string.IsNullOrEmpty(weapon.displayName) ? weapon.displayName : "素手";
            string fam = weapon != null ? ItemCardInfo.FamilyName(weapon.family) : null;
            string tierTxt = "";
            if (!string.IsNullOrEmpty(fam)) tierTxt += fam;
            if (weapon != null && weapon.tier > 0) tierTxt += (tierTxt.Length > 0 ? "・段" : "段") + weapon.tier;
            if (run.weaponPlus > 0) tierTxt += "+" + run.weaponPlus;

            int twTier = Game2DJpFont.Width(tierTxt);
            string wClip = Game2DJpFont.Clip(wName, PageW - 44 - twTier - 4);
            Game2DJpFont.Draw(p, wClip, wx, wy + 1, CInk);
            if (!string.IsNullOrEmpty(tierTxt))
                Game2DJpFont.Draw(p, tierTxt, LeftX + PageW - twTier, wy + 1, CInkSub);

            // 武器固有スキル (非ステータス固有スキル名を 〈名前〉 で並べる)
            string skillLine = BuildWeaponSkillLine(weapon);
            if (!string.IsNullOrEmpty(skillLine))
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(skillLine, PageW - 44), wx, wy + 14, CHead);
            else if (weapon != null)
                Game2DJpFont.Draw(p, "固有効果なし", wx, wy + 14, CInkDim);

            p.Rect(wx, wy + 27, PageW - 44, 1, CRuleLt);

            // 賽行: 出目ボックスを右・下 +1px 拡張 (11×12) し、文字を完全中央揃え
            string dieShort = ShortDieLabel(EquippedDie.Label(dieId));
            int facesCount = dieFaces != null ? dieFaces.Length : 0;
            int facesW = facesCount > 0 ? facesCount * 12 - 1 : 0;
            int maxDieLblW = Mathf.Max(20, (PageW - 44) - facesW - 4);
            string dieText = "賽 " + Game2DJpFont.Clip(dieShort, maxDieLblW - Game2DJpFont.Width("賽 "));
            int dieAdv = Game2DJpFont.Draw(p, dieText, wx, wy + 29, CInkSub);
            if (dieFaces != null && dieFaces.Length > 0)
            {
                int fx = wx + dieAdv + 4;
                if (fx + facesW > LeftX + PageW) fx = LeftX + PageW - facesW;
                DrawDieFacePills(p, fx, wy + 29, dieFaces);
            }

            DrawOrnamentRule(p, LeftX, LeftY + 86, PageW);

            // ── 6 能力値 2 列台帳 (非対称 81px / 110px、実機 16×16 1-bit アイコン) ──
            int sy0 = LeftY + 93;
            Game2DJpFont.Draw(p, "能力と補正", LeftX, sy0, CHead);
            string parryStr = "パリィ " + run.lethalParrySuccessCount + "回";
            Game2DJpFont.Draw(p, parryStr, LeftX + PageW - Game2DJpFont.Width(parryStr), sy0, CInkSub);

            // 先にヒット一覧へ 6 能力を登録 (idx 0..5)
            int[] colX = { LeftX, LeftX + 86 };
            int[] colW = { 79, 110 };
            const int rowH = 24;
            p.Rect(LeftX + 81, sy0 + 18, 1, rowH * 3 - 6, CRuleLt);

            var statSpecs = new (int col, int row, KitSrc icon, string label, string val, string delta, Color32 dCol, string detTitle, List<(string, Color32)> detLines)[]
            {
                (0, 0, Game2DKit.MonoIcon("stat_atk"), "攻撃", curAtk.ToString(),
                    FormatIntDelta(dAtk), DeltaCol(dAtk, CGood),
                    "攻撃 " + curAtk + " の内訳",
                    BuildAtkDetail(wName, baseWepAtk, gateBloodAtk, dAtk, inBattle)),
                (0, 1, MetaBoardArt.Get("icons/unit_blk_tune", true), "防御", curDef.ToString(),
                    FormatIntDelta(dDef), DeltaCol(dDef, CBlueInk),
                    "防御 " + curDef + " の内訳",
                    BuildDefDetail(wepDef, metaDef, dDef, inBattle)),
                (0, 2, Game2DKit.MonoIcon("stat_pen"), "貫通", curPen.ToString(),
                    FormatIntDelta(dPen), DeltaCol(dPen, CGood),
                    "貫通 " + curPen + " の内訳",
                    BuildPenDetail(wName, basePen, dPen, inBattle)),
                (1, 0, MetaBoardArt.Get("icons/chip_crit", true), "会心率", curCritPct + "%",
                    FormatIntDelta(dCrit), DeltaCol(dCrit, CGood),
                    "会心率 " + curCritPct + "% の内訳",
                    BuildCritDetail(wepCrit, dagPlusCrit, metaCrit, dCrit, inBattle)),
                (1, 1, MetaBoardArt.Get("icons/spark_crit", true), "会心倍率", "×" + curCritMul.ToString("0.0"),
                    FormatMulDelta(dMul), DeltaCol(dMul >= 0f ? 1 : -1, CGood),
                    "会心倍率 ×" + curCritMul.ToString("0.0"),
                    BuildCritMulDetail(baseCritMul, dMul, inBattle)),
                (1, 2, Game2DKit.MonoIcon("stat_dmg_up"), "与ダメ", (curOutPct >= 0 ? "+" : "") + curOutPct + "%",
                    FormatIntDelta(dOut), DeltaCol(dOut, CGoldInk),
                    "与ダメ補正 " + (curOutPct >= 0 ? "+" : "") + curOutPct + "%",
                    BuildOutDetail(metaOutPct, spiritPct, pendingConsPct, dOut, inBattle ? hs.toilCutPct : 0, inBattle)),
            };

            for (int i = 0; i < statSpecs.Length; i++)
            {
                var st = statSpecs[i];
                int cx = colX[st.col], cw = colW[st.col];
                int cy = sy0 + 16 + st.row * rowH;
                var hitR = new RectInt(cx - 2, cy, cw + 3, rowH - 2);
                int myIdx = _statusHits.Count;
                _statusHits.Add(new HitEntry { rect = hitR, title = st.detTitle, modeTag = modeStr, lines = st.detLines });

                bool sel = _statusFocus == myIdx;
                if (sel)
                {
                    FillChamfer(p, cx - 3, cy, cw + 4, rowH - 3, CWashSel);
                    p.Rect(cx - 3, cy + rowH - 4, cw + 4, 1, CWaxRed);
                    p.Rect(cx - 3, cy + 5, 2, 9, CWaxRed);
                }
                else
                {
                    p.Rect(cx + 1, cy + rowH - 4, cw - 2, 1, CRuleLt);
                }

                if (st.icon != null)
                    DrawMaskIcon(p, st.icon, cx + 8, cy + 10, sel ? CHead : CInkSub);

                int lxTxt = cx + 17;
                int lwTxt = Game2DJpFont.Draw(p, st.label, lxTxt, cy + 4, sel ? CHead : CInkSub);

                int valW = Game2DJpFont.Width(st.val) + (!string.IsNullOrEmpty(st.delta) ? Game2DJpFont.Width(" " + st.delta) : 0);
                int vxStart = cx + cw - 2 - valW;
                if (vxStart - (lxTxt + lwTxt) >= 8)
                    DrawDottedLeader(p, lxTxt + lwTxt + 3, vxStart - 3, cy + 12, CRule);

                int vx = Game2DJpFont.Draw(p, st.val, vxStart, cy + 4, CInk);
                if (!string.IsNullOrEmpty(st.delta))
                    Game2DJpFont.Draw(p, " " + st.delta, vxStart + vx, cy + 4, st.dCol);
            }

            // 武器・賽のクリック詳細ヒット登録 (idx 6, 7)
            _statusHits.Add(new HitEntry
            {
                rect = new RectInt(LeftX, wy, PageW, 26),
                title = "武器〈" + wName + "〉",
                modeTag = tierTxt,
                lines = BuildWeaponDetail(weapon, run.weaponPlus),
            });
            _statusHits.Add(new HitEntry
            {
                rect = new RectInt(wx, wy + 27, PageW - 44, 15),
                title = "賽〈" + EquippedDie.Label(dieId) + "〉",
                modeTag = facesCount + "面",
                lines = BuildDieDetail(dieItem, dieFaces),
            });

            string p1 = "― 1 ―";
            Game2DJpFont.Draw(p, p1, LeftX + (PageW - Game2DJpFont.Width(p1)) / 2, LeftY + 183, CInkDim);

            // ── 右頁 ──
            // 1) 出現タグ (4 枠)
            int lockCount = run.lockedAxes != null ? run.lockedAxes.Count : 0;
            Game2DJpFont.Draw(p, "出現タグ", RightX, RightY, CHead);
            string lockLbl = AxisPool.LockSlots + "枠中" + Mathf.Min(lockCount, AxisPool.LockSlots) + "枠固定";
            Game2DJpFont.Draw(p, lockLbl, RightX + PageW - Game2DJpFont.Width(lockLbl), RightY, CInkSub);

            int slots = AxisPool.LockSlots;
            const int tagGap = 2;
            int usableW = PageW - tagGap * (slots - 1);
            int[] tagWs = new int[slots];
            int sumW = 0;
            for (int i = 0; i < slots; i++)
            {
                string axis0 = i < lockCount ? run.lockedAxes[i] : null;
                if (!string.IsNullOrEmpty(axis0))
                {
                    int cnt0 = CountOwnedAxis(run, axis0);
                    tagWs[i] = 10 + Game2DJpFont.Width(axis0) + 3 + Game2DJpFont.Width(cnt0.ToString()) + 4;
                }
                else
                {
                    tagWs[i] = 42;
                }
                sumW += tagWs[i];
            }
            if (sumW < usableW)
            {
                int rem = usableW - sumW;
                for (int i = 0; i < slots; i++)
                    tagWs[i] += rem / slots + (i < rem % slots ? 1 : 0);
            }
            else if (sumW > usableW)
            {
                int over = sumW - usableW;
                for (int i = 0; i < slots && over > 0; i++)
                {
                    int cut = Mathf.Min(over, Mathf.Max(0, tagWs[i] - 38));
                    tagWs[i] -= cut;
                    over -= cut;
                }
            }

            int axCursor = RightX;
            for (int i = 0; i < slots; i++)
            {
                int twSlot = tagWs[i];
                int ax = axCursor, ay = RightY + 15;
                axCursor += twSlot + tagGap;
                var tr = new RectInt(ax, ay, twSlot, 16);
                string axis = i < lockCount ? run.lockedAxes[i] : null;
                if (!string.IsNullOrEmpty(axis))
                {
                    int cnt = CountOwnedAxis(run, axis);
                    GetAxisColors(axis, out var pipCol, out var bgCol);
                    int myIdx = _statusHits.Count;
                    _statusHits.Add(new HitEntry
                    {
                        rect = tr,
                        title = "出現タグ〈" + axis + "〉",
                        modeTag = "所持 " + cnt,
                        lines = new List<(string, Color32)>
                        {
                            ("4 枠が埋まると出現する秘宝が固定される。", CInk),
                            ("現在このタグの秘宝を " + cnt + " 個所持。", CInkSub),
                        },
                    });
                    bool sel = _statusFocus == myIdx;
                    FillChamfer(p, ax, ay, twSlot, 16, bgCol, sel ? CWaxHi : new Color32(34, 22, 16, 255));
                    p.Rect(ax + 4, ay + 7, 3, 3, pipCol);
                    p.Rect(ax + 5, ay + 6, 1, 5, pipCol);
                    string cntS = cnt.ToString();
                    int cntW = Game2DJpFont.Width(cntS);
                    string shortAx = Game2DJpFont.Clip(axis, Mathf.Max(14, twSlot - 16 - cntW));
                    Game2DJpFont.Draw(p, shortAx, ax + 10, ay + 2, new Color32(234, 226, 212, 255));
                    Game2DJpFont.Draw(p, cntS, ax + twSlot - 4 - cntW, ay + 2, new Color32(242, 212, 138, 255));
                }
                else
                {
                    DrawDashedRect(p, ax, ay, twSlot, 16, CRule);
                    string emp = "空き";
                    Game2DJpFont.Draw(p, emp, ax + (twSlot - Game2DJpFont.Width(emp)) / 2, ay + 2, CInkDim);
                }
            }

            DrawOrnamentRule(p, RightX, RightY + 36, PageW);

            // 2) バフ・加護 (青統一) & デバフ・制約 (赤統一) 収集
            CollectStatusChips(run, ctx, inBattle ? hs.toilCutPct : 0);

            int by = RightY + 42;
            Game2DJpFont.Draw(p, "バフ・加護", RightX, by, CBuffHdr);
            if (_buffs.Count == 0)
            {
                Game2DJpFont.Draw(p, "発動中のバフ・加護なし", RightX + 2, by + 15, CInkDim);
            }
            else
            {
                DrawChipFlow(p, _buffs, RightX, by + 13, PageW, maxRows: 2);
            }

            int dy2 = RightY + 93;
            Game2DJpFont.Draw(p, "デバフ・制約", RightX, dy2, CDebHdr);
            if (_debuffs.Count == 0)
            {
                Game2DJpFont.Draw(p, "受けているデバフ・制約なし", RightX + 2, dy2 + 15, CInkDim);
            }
            else
            {
                DrawChipFlow(p, _debuffs, RightX, dy2 + 13, PageW, maxRows: 1);
            }

            // 3) 欄外注記 (フォーカス項目の詳細・枠なし)
            if (_statusHits.Count > 0)
                _statusFocus = Mathf.Clamp(_statusFocus, 0, _statusHits.Count - 1);

            int ny = RightY + 125;
            DrawOrnamentRule(p, RightX, ny, PageW);
            p.Rect(RightX + 1, ny + 8, 2, 46, CWaxRed);
            if (_statusFocus >= 0 && _statusFocus < _statusHits.Count)
            {
                var h = _statusHits[_statusFocus];
                int tagW2 = !string.IsNullOrEmpty(h.modeTag) ? Game2DJpFont.Width(h.modeTag) : 0;
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(h.title, PageW - 10 - tagW2), RightX + 7, ny + 7, CHead);
                if (tagW2 > 0)
                    Game2DJpFont.Draw(p, h.modeTag, RightX + PageW - tagW2, ny + 7, CBuffHdr);
                int lyLine = ny + 20;
                if (h.lines != null)
                {
                    for (int li = 0; li < h.lines.Count && lyLine <= ny + 45; li++)
                    {
                        var (txt, col) = h.lines[li];
                        int wrapped = Game2DJpFont.Wrap(p, txt, RightX + 7, lyLine, PageW - 8, col, Mathf.Max(1, (ny + 56 - lyLine) / 12));
                        lyLine += Mathf.Max(1, wrapped) * 12;
                    }
                }
            }

            string p2 = "― 2 ―";
            Game2DJpFont.Draw(p, p2, RightX + (PageW - Game2DJpFont.Width(p2)) / 2, RightY + 183, CInkDim);
        }

        private void DrawChipFlow(KitPix p, List<ChipInfo> list, int x0, int y0, int maxW, int maxRows)
        {
            int cx = x0, cy = y0, row = 0;
            for (int i = 0; i < list.Count; i++)
            {
                var ch = list[i];
                int tw = Game2DJpFont.Width(ch.label) + (!string.IsNullOrEmpty(ch.val) ? Game2DJpFont.Width(" " + ch.val) : 0);
                int w = tw + 14;
                if (cx > x0 && cx + w > x0 + maxW)
                {
                    row++;
                    if (row >= maxRows)
                    {
                        // 溢れた残数を控えめな +N で示す
                        string more = "+" + (list.Count - i);
                        int mw = Game2DJpFont.Width(more) + 8;
                        if (x0 + maxW - mw >= x0)
                            Game2DJpFont.Draw(p, more, x0 + maxW - mw + 2, cy + 2, CInkSub);
                        break;
                    }
                    cx = x0;
                    cy += 18;
                }
                var r = new RectInt(cx, cy, w, 15);
                int myIdx = _statusHits.Count;
                var dLines = new List<(string, Color32)> { (ch.detailBody, CInk) };
                if (!string.IsNullOrEmpty(ch.detailSub)) dLines.Add((ch.detailSub, CInkSub));
                _statusHits.Add(new HitEntry
                {
                    rect = r,
                    title = ch.detailTitle,
                    modeTag = ch.isBuff ? "バフ" : "デバフ",
                    lines = dLines,
                });
                bool sel = _statusFocus == myIdx;
                FillChamfer(p, cx, cy, w, 15, ch.isBuff ? CBuffBg : CDebBg, sel ? CWaxHi : (ch.isBuff ? CBuffRim : CDebRim));
                Color32 pip = ch.isBuff ? CBuffPip : CDebPip;
                p.Rect(cx + 4, cy + 6, 3, 3, pip);
                p.Rect(cx + 5, cy + 5, 1, 5, pip);
                int adv = Game2DJpFont.Draw(p, ch.label, cx + 10, cy + 2, ch.isBuff ? CBuffTxt : CDebTxt);
                if (!string.IsNullOrEmpty(ch.val))
                    Game2DJpFont.Draw(p, " " + ch.val, cx + 10 + adv, cy + 2, ch.isBuff ? CBuffVal : CDebVal);
                cx += w + 3;
            }
        }

        private void CollectStatusChips(RunState run, CombatContext ctx, int toilCutPct)
        {
            _buffs.Clear();
            _debuffs.Clear();
            if (run == null) return;

            // ── バフ・加護 (青統一) ──
            if (run.timedBuffs != null)
            {
                if (run.timedBuffs.TryGetValue(BattleBoonRule.InsightName, out int ins) && ins > 0)
                    _buffs.Add(new ChipInfo { isBuff = true, label = "開眼", val = "×" + ins, detailTitle = "〈開眼〉 残り " + ins + " 戦", detailBody = BattleBoonRule.InsightDescription });
                if (run.timedBuffs.TryGetValue(TimedDebuffRule.MissionName, out int mis) && mis > 0)
                    _buffs.Add(new ChipInfo { isBuff = true, label = "使命感", val = "×" + mis, detailTitle = "〈使命感〉 残り " + mis + " 戦", detailBody = TimedDebuffRule.MissionDescription });
            }
            if (run.pendingPolishArmed || (ctx != null && ctx.polishArmed))
                _buffs.Add(new ChipInfo { isBuff = true, label = "研磨", val = "+150%", detailTitle = "〈瞬間研磨剤〉", detailBody = "次の攻撃 1 撃の与ダメージ +150%。" });
            if (run.pendingOathArmed)
                _buffs.Add(new ChipInfo { isBuff = true, label = "聖紋", val = "待機", detailTitle = "〈不抜の聖紋〉", detailBody = "次戦闘で HP 80% 以上を維持中、被ダメージ -40%。" });
            if (run.pendingDaggerArmed)
                _buffs.Add(new ChipInfo { isBuff = true, label = "仕込刃", val = "待機", detailTitle = "〈仕込み刃〉", detailBody = "次戦闘の最初のロール敗北を無効化して反射する。" });
            if (run.pendingConsDmgMultPct > 0)
                _buffs.Add(new ChipInfo { isBuff = true, label = "油・膏薬", val = "+" + run.pendingConsDmgMultPct + "%", detailTitle = "消耗品 与ダメ加算", detailBody = "次戦闘で攻撃の最終与ダメージ +" + run.pendingConsDmgMultPct + "%。" });

            if (MetaBuffApplicator.IsLastStandUnlocked(run) && !run.lastStandActive)
                _buffs.Add(new ChipInfo { isBuff = true, label = "背水", val = "残", detailTitle = "〈ラストスタンド〉 未発動", detailBody = "致死被弾を 1 ランに 1 度だけ耐え、最大 HP を半減して復活する。" });

            int bAtk = GateBoons.BloodAtk(run.gateBoon);
            if (bAtk > 0)
                _buffs.Add(new ChipInfo { isBuff = true, label = "門・血攻", val = "+" + bAtk, detailTitle = "〈門〉完全な再構成", detailBody = "決戦中、基礎攻撃力 +" + bAtk + "。" });
            int rKind = GateBoons.RelicKind(run.gateBoon);
            if (rKind > 0)
            {
                int rTier = GateBoons.RelicTier(run.gateBoon);
                _buffs.Add(new ChipInfo { isBuff = true, label = "門・起動", val = GateBoons.KindLabel(rKind), detailTitle = "〈門〉完全な起動", detailBody = GateBoons.DescribeRelicBoon(rKind, rTier) });
            }
            int stSh = GateBoons.StageShield(run.gateBoon);
            if (stSh > 0)
                _buffs.Add(new ChipInfo { isBuff = true, label = "門・転移", val = "+盾" + stSh, detailTitle = "〈門〉完全な転移", detailBody = "決戦の各連戦開幕にシールド +" + stSh + "。" });

            int spirit = MetaBuffApplicator.GetBattleSpiritPct(run);
            if (spirit > 0)
                _buffs.Add(new ChipInfo { isBuff = true, label = "戦意", val = "+" + spirit + "%", detailTitle = "〈戦意〉 勝利累計 " + run.battleSpiritWins + " 戦", detailBody = "整備盤〈戦歴カウンタ〉による与ダメ +" + spirit + "%。" });
            if (run.nextShopHalfPrice)
                _buffs.Add(new ChipInfo { isBuff = true, label = "半額鈴", val = "次店", detailTitle = "〈商人の鈴〉", detailBody = "次のショップの全価格が半額になる。" });
            if (run.nextRestHealBonusPct > 0)
                _buffs.Add(new ChipInfo { isBuff = true, label = "休憩増", val = "+" + run.nextRestHealBonusPct + "%", detailTitle = "休憩回復ボーナス", detailBody = "次の休憩での回復量 +" + run.nextRestHealBonusPct + "%。" });

            // ── デバフ・制約 (赤統一) ──
            if (run.timedDebuffs != null)
            {
                if (run.timedDebuffs.TryGetValue(BattleBoonRule.ToilName, out int toil) && toil > 0)
                {
                    int cut = toilCutPct > 0 ? toilCutPct : MetaProgression.MetaDebuffApplicator.GetToilDamageCutPct();
                    _debuffs.Add(new ChipInfo
                    {
                        isBuff = false,
                        label = "徒労",
                        val = cut > 0 ? "-" + cut + "%" : "×" + toil,
                        detailTitle = "〈徒労〉",
                        detailBody = BattleBoonRule.DescriptionOf(BattleBoonRule.ToilName, GameHooks.ToilMode, cut),
                    });
                }
                if (run.timedDebuffs.TryGetValue(TimedDebuffRule.SentimentName, out int sent) && sent > 0)
                    _debuffs.Add(new ChipInfo { isBuff = false, label = "感傷", val = "×" + sent, detailTitle = "〈感傷〉 残り " + sent + " 戦", detailBody = TimedDebuffRule.SentimentDescription });
                if (run.timedDebuffs.TryGetValue(TimedDebuffRule.GuiltName, out int guilt) && guilt > 0)
                    _debuffs.Add(new ChipInfo { isBuff = false, label = "罪悪感", val = "×" + guilt, detailTitle = "〈罪悪感〉 残り " + guilt + " 戦", detailBody = TimedDebuffRule.GuiltDescription });
                if (run.timedDebuffs.TryGetValue(TimedDebuffRule.HelplessName, out int help) && help > 0)
                    _debuffs.Add(new ChipInfo { isBuff = false, label = "無力感", val = "×" + help, detailTitle = "〈無力感〉 残り " + help + " 戦", detailBody = TimedDebuffRule.HelplessDescription });
            }
            if (run.lastStandActive)
                _debuffs.Add(new ChipInfo { isBuff = false, label = "背水済", val = "HP半減", detailTitle = "〈ラストスタンド〉 発動済み", detailBody = "このランの復活は使用済み。最大 HP が半減している。" });
            if (run.shopRobberyDone)
                _debuffs.Add(new ChipInfo { isBuff = false, label = "強盗割増", val = "2倍", detailTitle = "ショップ強盗のペナルティ", detailBody = "以降のショップ価格が 2 倍に割増されている。" });
            if (run.madnessStack > 0)
                _debuffs.Add(new ChipInfo { isBuff = false, label = "狂気", val = "×" + run.madnessStack, detailTitle = "狂気スタック " + run.madnessStack, detailBody = "不安定化の進行に伴うペナルティが蓄積中。" });
            if (run.crownProvisionLocked)
                _debuffs.Add(new ChipInfo { isBuff = false, label = "物資固定", val = "", detailTitle = "物資増減の封印", detailBody = "このラン中は物資が増減しない状態。" });
            if (run.gateFlaws != GateFlaw.None)
                _debuffs.Add(new ChipInfo { isBuff = false, label = "門欠陥", val = "", detailTitle = "〈門〉の欠陥", detailBody = "儀式に由来する欠陥が課されている。" });
        }

        // ============================================================
        //  PAGE 1: 挑戦の契り (3-4 頁)
        // ============================================================

        private void DrawChallengePage(KitPix p, RunState run)
        {
            _chCardHits.Clear();
            _chPrevR = _chNextR = default;
            if (run == null) return;

            var picks = run.challengePicks;
            int total = picks != null ? picks.Count : 0;
            int diff = Mathf.Clamp(run.challengeDifficulty, 0, ChallengeCards.MaxDifficulty);

            // 左頁ヘッダ + 難度 10 目盛り
            Game2DJpFont.Draw(p, "挑戦の契り", LeftX, LeftY, CHead);
            string diffTxt = "難度 " + diff + "/" + ChallengeCards.MaxDifficulty;
            Game2DJpFont.Draw(p, diffTxt, LeftX + 68, LeftY, CInk);
            int px0 = LeftX + 124;
            for (int i = 0; i < ChallengeCards.MaxDifficulty; i++)
            {
                bool lit = i < diff;
                Color32 fill = lit ? (i == diff - 1 ? CDebBg : new Color32(122, 74, 28, 255)) : CWashSoft;
                Color32 rim = lit ? new Color32(42, 24, 16, 255) : CRule;
                FillChamfer(p, px0 + i * 7, LeftY + 3, 5, 7, fill, rim);
            }
            DrawOrnamentRule(p, LeftX, LeftY + 15, PageW);

            if (total == 0)
            {
                Game2DJpFont.Wrap(p, "このランでは挑戦カードを受けていない。", LeftX + 4, LeftY + 34, PageW - 8, CInkSub, 3);
                Game2DJpFont.Wrap(p, "ラン開始前の難易度設定で挑戦カードを選ぶと、試練と恩恵の組み合わせがここへ記録される。", LeftX + 4, LeftY + 62, PageW - 8, CInkDim, 5);
                Game2DJpFont.Draw(p, "0 枚", RightX, RightY, CInkSub);
                DrawOrnamentRule(p, RightX, RightY + 15, PageW);
                Game2DJpFont.Wrap(p, "挑戦カードを受けるほど難度が上がり、撃破時の報酬トークンも増える。", RightX + 4, RightY + 34, PageW - 8, CInkDim, 4);
                DrawPageNums(p, 3, 4);
                return;
            }

            const int perPage = 3;
            int pages = Mathf.Max(1, (total + perPage - 1) / perPage);
            _chPage = Mathf.Clamp(_chPage, 0, pages - 1);
            int first = _chPage * perPage;
            int onPage = Mathf.Min(perPage, total - first);
            _chFocus = Mathf.Clamp(_chFocus, 0, Mathf.Max(0, onPage - 1));

            int sinCount = 0;
            for (int i = 0; i < total; i++)
            {
                ChallengeCards.Split(picks[i], out var d0, out _);
                if (d0 != null && ChallengeCards.IsSin(d0.kind)) sinCount++;
            }

            // 右頁ヘッダ (枚数 + ページ送り)
            string countLbl = total + " 枚中 " + (first + 1) + "〜" + (first + onPage) + (sinCount > 0 ? "（大罪 " + sinCount + "）" : "");
            Game2DJpFont.Draw(p, countLbl, RightX, RightY, CInkSub);
            if (pages > 1)
            {
                string pgS = (_chPage + 1) + "/" + pages;
                int pgW = Game2DJpFont.Width(pgS);
                int nxR = RightX + PageW - 14;
                _chNextR = new RectInt(nxR, RightY - 1, 14, 13);
                _chPrevR = new RectInt(nxR - pgW - 18, RightY - 1, 14, 13);
                FillChamfer(p, _chPrevR.x, _chPrevR.y, _chPrevR.width, _chPrevR.height, _hoverChPrev ? CWashSel : CWashSoft, CRule);
                FillChamfer(p, _chNextR.x, _chNextR.y, _chNextR.width, _chNextR.height, _hoverChNext ? CWashSel : CWashSoft, CRule);
                Game2DJpFont.Draw(p, "<", _chPrevR.x + 4, _chPrevR.y + 1, CInk);
                Game2DJpFont.Draw(p, ">", _chNextR.x + 4, _chNextR.y + 1, CInk);
                Game2DJpFont.Draw(p, pgS, _chPrevR.x + 16, RightY, CInk);
            }
            DrawOrnamentRule(p, RightX, RightY + 15, PageW);

            // カード描画 (0, 1 = 左頁 / 2 = 右頁上)
            ChallengeCards.Card selDeb = null, selBuf = null;
            for (int k = 0; k < onPage; k++)
            {
                ChallengeCards.Split(picks[first + k], out var deb, out var buf);
                bool sel = k == _chFocus;
                if (sel) { selDeb = deb; selBuf = buf; }

                int cx = k < 2 ? LeftX : RightX;
                int cy = k == 0 ? LeftY + 22 : (k == 1 ? LeftY + 102 : RightY + 22);
                var r = new RectInt(cx, cy, PageW, 76);
                _chCardHits.Add(r);
                DrawChallengeEntry(p, r, deb, buf, run, sel);
            }

            // 右頁下: 欄外注記詳細 (選択カードの試練＋累計トラッカー＋恩恵/大罪フレーバー)
            int ny = RightY + 104;
            DrawOrnamentRule(p, RightX, ny, PageW);
            p.Rect(RightX + 1, ny + 8, 2, 62, CWaxRed);
            if (selDeb != null || selBuf != null)
            {
                string dName = selDeb != null ? ChallengeCards.Name(selDeb) : "";
                string bName = selBuf != null ? ChallengeCards.Name(selBuf) : "";
                string head = !string.IsNullOrEmpty(bName) ? "〈" + dName + "〉／〈" + bName + "〉" : "〈" + dName + "〉";
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(head, PageW - 8), RightX + 7, ny + 7, CHead);

                int ly2 = ny + 21;
                if (selDeb != null)
                {
                    int n1 = Game2DJpFont.Wrap(p, "試練: " + ChallengeCards.Effect(selDeb), RightX + 7, ly2, PageW - 8, CDebHdr, 2);
                    ly2 += Mathf.Max(1, n1) * 12;
                    string live = ChallengeLiveTracker(selDeb, run);
                    if (!string.IsNullOrEmpty(live) && ly2 <= ny + 58)
                    {
                        Game2DJpFont.Draw(p, Game2DJpFont.Clip("  " + live, PageW - 8), RightX + 7, ly2, CInkSub);
                        ly2 += 12;
                    }
                }
                if (selBuf != null && ly2 <= ny + 58)
                {
                    Game2DJpFont.Wrap(p, "恩恵: " + ChallengeCards.Effect(selBuf), RightX + 7, ly2 + 1, PageW - 8, CGood, Mathf.Max(1, (ny + 72 - ly2) / 12));
                }
                else if (selDeb != null && ChallengeCards.IsSin(selDeb.kind) && ly2 <= ny + 58)
                {
                    string flav = ChallengeCards.Flavor(selDeb);
                    if (!string.IsNullOrEmpty(flav))
                        Game2DJpFont.Wrap(p, flav, RightX + 7, ly2 + 2, PageW - 8, CInkSub, Mathf.Max(1, (ny + 72 - ly2) / 12));
                }
            }

            DrawPageNums(p, 3, 4);
        }

        private void DrawChallengeEntry(KitPix p, RectInt r, ChallengeCards.Card deb, ChallengeCards.Card buf, RunState run, bool sel)
        {
            bool isSin = deb != null && ChallengeCards.IsSin(deb.kind);
            int tier = deb?.tier ?? buf?.tier ?? 1;
            string tierLbl = isSin ? "大罪" : "Tier " + ChallengeCards.Roman(Mathf.Clamp(tier, 1, 3));

            if (isSin)
            {
                FillChamfer(p, r.x, r.y, r.width, r.height, sel ? CWashSel : CWashSin, CWaxRed);
                if (sel) p.Rect(r.x + 1, r.y + 2, 2, r.height - 4, CWaxRed);
                DrawWaxSeal(p, r.x + r.width - 10, r.y + 10);
            }
            else if (sel)
            {
                FillChamfer(p, r.x, r.y, r.width, r.height, CWashSel, CWaxRed);
                p.Rect(r.x + 1, r.y + 2, 2, r.height - 4, CWaxRed);
            }
            else
            {
                p.Rect(r.x + 2, r.y + r.height - 1, r.width - 4, 1, CRuleLt);
            }

            Color32 tbg = isSin ? CDebBg : CInkSub;
            int tw = Game2DJpFont.Width(tierLbl) + 8;
            FillChamfer(p, r.x + 6, r.y + 4, tw, 13, tbg);
            Game2DJpFont.Draw(p, tierLbl, r.x + 10, r.y + 5, new Color32(238, 226, 206, 255));

            string note = isSin ? "七つの大罪" : ChallengeShortNote(deb, run);
            if (!string.IsNullOrEmpty(note))
            {
                int nOff = isSin ? 22 : 6;
                Game2DJpFont.Draw(p, note, r.x + r.width - nOff - Game2DJpFont.Width(note), r.y + 5, isSin ? CDebHdr : CHead);
            }

            if (deb != null)
            {
                int dyName = isSin ? r.y + 19 : r.y + 21;
                int dyEff = isSin ? r.y + 31 : r.y + 34;
                p.Rect(r.x + 7, dyName + 4, 3, 3, CDebHdr);
                int tx = Game2DJpFont.Draw(p, "試練 ", r.x + 13, dyName, CDebHdr);
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(ChallengeCards.Name(deb), r.width - 18 - tx), r.x + 13 + tx, dyName, CInk);
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(ChallengeCards.Effect(deb), r.width - 18), r.x + 13, dyEff, CInkSub);
            }
            if (buf != null)
            {
                p.Rect(r.x + 7, r.y + 53, 3, 3, CGood);
                int bx = Game2DJpFont.Draw(p, "恩恵 ", r.x + 13, r.y + 49, CGood);
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(ChallengeCards.Name(buf), r.width - 18 - bx), r.x + 13 + bx, r.y + 49, CInk);
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(ChallengeCards.Effect(buf), r.width - 18), r.x + 13, r.y + 62, CInkSub);
            }
            else if (isSin)
            {
                string flav = ChallengeCards.Flavor(deb);
                if (!string.IsNullOrEmpty(flav))
                    Game2DJpFont.Wrap(p, flav, r.x + 13, r.y + 45, r.width - 20, CInkDim, 2);
            }
        }

        private static string ChallengeShortNote(ChallengeCards.Card deb, RunState run)
        {
            if (deb == null || run == null) return "";
            if (run.lingeringWoundLost > 0 && ChallengeCards.Name(deb).Contains("負傷"))
                return "現在 最大HP-" + run.lingeringWoundLost;
            return "";
        }

        private static string ChallengeLiveTracker(ChallengeCards.Card deb, RunState run)
        {
            if (deb == null || run == null) return null;
            if (run.lingeringWoundLost > 0 && ChallengeCards.Name(deb).Contains("負傷"))
                return "現在 最大HP-" + run.lingeringWoundLost + "（被ダメ累計 " + run.lingeringWoundDamageAccum + "）";
            if (deb.kind == ChallengeCards.SinGreed)
                return "現在の所持金: " + run.coins + "G";
            return null;
        }

        // ============================================================
        //  PAGE 2: 整備盤の控え (5-6 頁・実機 MetaBoardView 共用)
        // ============================================================

        private bool DrawMetaBoardPage(KitPix p, RunState run, int glintTick)
        {
            _mbRowHits.Clear();
            _mbPlacements.Clear();
            var snap = run?.metaBoardSnapshot ?? MetaBoardSnapshot.Empty();
            if (snap.ValidPlacements != null)
            {
                foreach (var q in snap.ValidPlacements)
                    if (q != null && MetaBoard.Get(q.id) != null) _mbPlacements.Add(q);
            }

            int openN = MetaBoard.OpenCount(snap.OpenMask);
            Game2DJpFont.Draw(p, "整備盤の控え", LeftX, LeftY, CHead);
            string openStr = "解放 " + openN + "/" + MetaBoard.Cells;
            Game2DJpFont.Draw(p, openStr, LeftX + PageW - Game2DJpFont.Width(openStr), LeftY, CInkSub);
            DrawOrnamentRule(p, LeftX, LeftY + 15, PageW);

            if (_mbPlacements.Count > 0)
                _mbFocus = Mathf.Clamp(_mbFocus, 0, _mbPlacements.Count - 1);
            else
                _mbFocus = 0;

            string selId = _mbFocus >= 0 && _mbFocus < _mbPlacements.Count ? _mbPlacements[_mbFocus].id : null;

            // 実機 130×130 金属基板＋ポリオミノ実体チップ＋内蔵液晶 (閲覧専用)
            BlendRect(p, PlateX + 3, PlateY + 3, 130, 130, new Color32(66, 50, 34, 165));
            bool hasLcd = MetaBoardView.DrawSnapshotBoard(p, PlateX, PlateY, snap, selId, glintTick);

            // 左頁下: 基礎補正合計 (枠なし)
            int ty = PlateY + 134;
            p.Rect(LeftX + 8, ty, PageW - 16, 1, CRuleLt);
            Game2DJpFont.Draw(p, "基礎補正", LeftX + 2, ty + 3, CHead);
            MetaBoardView.CollectSnapshotStats(snap.Effects, _mbStatTokens);
            string sumLine = _mbStatTokens.Count > 0 ? string.Join("  ", _mbStatTokens) : "基礎補正なし";
            Game2DJpFont.Draw(p, Game2DJpFont.Clip(sumLine, PageW - 4), LeftX + 2, ty + 15, _mbStatTokens.Count > 0 ? CInk : CInkDim);

            // 右頁: 組込パネル索引 + 欄外注記詳細
            Game2DJpFont.Draw(p, "組込パネル (" + _mbPlacements.Count + ")", RightX, RightY, CHead);
            Game2DJpFont.Draw(p, "閲覧専用", RightX + PageW - Game2DJpFont.Width("閲覧専用"), RightY, CInkSub);
            DrawOrnamentRule(p, RightX, RightY + 15, PageW);

            const int visibleRows = 4;
            if (_mbPlacements.Count == 0)
            {
                Game2DJpFont.Wrap(p, "このランでは整備パネルが組み込まれていない。", RightX + 2, RightY + 26, PageW - 4, CInkDim, 3);
            }
            else
            {
                int maxScroll = Mathf.Max(0, _mbPlacements.Count - visibleRows);
                _mbScroll = Mathf.Clamp(_mbScroll, 0, maxScroll);
                if (_mbFocus < _mbScroll) _mbScroll = _mbFocus;
                else if (_mbFocus >= _mbScroll + visibleRows) _mbScroll = _mbFocus - visibleRows + 1;

                int end = Mathf.Min(_mbPlacements.Count, _mbScroll + visibleRows);
                for (int i = _mbScroll; i < end; i++)
                {
                    var pl = _mbPlacements[i];
                    var def = MetaBoard.Get(pl.id);
                    if (def == null) continue;
                    int rowIdx = i - _mbScroll;
                    int py = RightY + 22 + rowIdx * 20;
                    var r = new RectInt(RightX - 1, py, PageW + 2, 18);
                    _mbRowHits.Add((r, i, pl.id));

                    bool sel = i == _mbFocus;
                    if (sel)
                    {
                        FillChamfer(p, r.x, r.y, r.width, r.height, CWashSel);
                        p.Rect(r.x, r.y + r.height - 1, r.width, 1, CWaxRed);
                        p.Rect(RightX + 2, py + 6, 2, 5, CWaxRed);
                        p.Rect(RightX + 4, py + 7, 1, 3, CWaxRed);
                        p.Rect(RightX + 5, py + 8, 1, 1, CWaxRed);
                    }
                    else
                    {
                        p.Rect(RightX + 2, py + 17, PageW - 4, 1, CRuleLt);
                        p.Rect(RightX + 3, py + 8, 2, 2, CRule);
                    }
                    string kind = PanelKindLabel(def);
                    Game2DJpFont.Draw(p, kind, RightX + 9, py + 3, sel ? CHead : CInkSub);
                    Game2DJpFont.Draw(p, Game2DJpFont.Clip(def.name, PageW - 50), RightX + 48, py + 3, CInk);
                }

                // スクロール位置インジケータ (5 枚以上ある場合)
                if (_mbPlacements.Count > visibleRows)
                {
                    int trackH = visibleRows * 20 - 4;
                    int thumbH = Mathf.Max(10, trackH * visibleRows / _mbPlacements.Count);
                    int thumbY = RightY + 22 + (trackH - thumbH) * _mbScroll / Mathf.Max(1, maxScroll);
                    p.Rect(RightX + PageW + 2, RightY + 22, 2, trackH, CRuleLt);
                    p.Rect(RightX + PageW + 2, thumbY, 2, thumbH, CHead);
                }
            }

            // 選択パネル詳細 (欄外注記)
            int ny = RightY + 106;
            DrawOrnamentRule(p, RightX, ny, PageW);
            p.Rect(RightX + 1, ny + 8, 2, 60, CWaxRed);
            var selDef = selId != null ? MetaBoard.Get(selId) : null;
            if (selDef != null)
            {
                string hdr = "〈" + selDef.name + "〉 " + PanelKindLabel(selDef) + "・" + MetaBoardView.ShapeLabel(selDef.shape);
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(hdr, PageW - 8), RightX + 7, ny + 7, CHead);
                int nLines = Game2DJpFont.Wrap(p, Game2DMetaPanel.Describe(selDef), RightX + 7, ny + 21, PageW - 8, CInk, 2);
                int lyNext = ny + 21 + Mathf.Max(1, nLines) * 13;
                string liveNote = PanelLiveStatus(selDef, run);
                if (!string.IsNullOrEmpty(liveNote) && lyNext <= ny + 54)
                {
                    Game2DJpFont.Draw(p, Game2DJpFont.Clip(liveNote, PageW - 8), RightX + 7, lyNext, CBlueInk);
                    lyNext += 13;
                }
                if (lyNext <= ny + 62)
                    Game2DJpFont.Draw(p, "組替はタイトルの整備盤から行う", RightX + 7, Mathf.Min(ny + 61, lyNext), CInkSub);
            }
            else
            {
                Game2DJpFont.Draw(p, "組替はタイトルの整備盤から行う", RightX + 7, ny + 12, CInkSub);
            }

            DrawPageNums(p, 5, 6);
            return hasLcd;
        }

        private static string PanelKindLabel(BoardPanelDef d)
        {
            if (d == null) return "基礎";
            if (!d.Module.HasValue) return "基礎";
            var slot = MetaPanel.SlotOf(d.Module.Value);
            return slot == MetaSlot.Main ? "主方針" : slot == MetaSlot.Spark ? "種火" : "補助";
        }

        private static string PanelLiveStatus(BoardPanelDef d, RunState run)
        {
            if (d == null || !d.Module.HasValue || run == null) return null;
            if (d.Module.Value == MetaModule.LastStand)
                return run.lastStandActive ? "状態: このランで発動済み" : "状態: このランで未発動（有効）";
            if (d.Module.Value == MetaModule.BattleSpirit)
                return "状態: 現在 " + run.battleSpiritWins + " 勝（与ダメ +" + MetaBuffApplicator.GetBattleSpiritPct(run) + "%）";
            return null;
        }

        // ============================================================
        //  入力 (ポインタ・ホイール・キーボード)
        // ============================================================

        public bool Pointer(Vector2 local, bool inside, bool click)
        {
            bool dirty = false;
            int prevTabHov = _hoverTab;
            bool prevClose = _hoverClose, prevChP = _hoverChPrev, prevChN = _hoverChNext;

            _hoverTab = -1;
            _hoverClose = _hoverChPrev = _hoverChNext = false;

            if (inside)
            {
                for (int i = 0; i < 3; i++)
                    if (Hit(local, _tabR[i])) { _hoverTab = i; break; }
                _hoverClose = Hit(local, _closeR);
                if (_tab == 1)
                {
                    _hoverChPrev = _chPrevR.width > 0 && Hit(local, _chPrevR);
                    _hoverChNext = _chNextR.width > 0 && Hit(local, _chNextR);
                }
            }

            if (_hoverTab != prevTabHov || _hoverClose != prevClose || _hoverChPrev != prevChP || _hoverChNext != prevChN)
                dirty = true;

            if (click && inside)
            {
                if (_hoverClose) { Game2DSfx.Play("ui_click"); onClose?.Invoke(); return true; }
                if (_hoverTab >= 0) { SwitchTab(_hoverTab); return true; }
                if (_tab == 1)
                {
                    if (_hoverChPrev) { _chPage = Mathf.Max(0, _chPage - 1); _chFocus = 0; Game2DSfx.Play("ui_click"); return true; }
                    if (_hoverChNext) { _chPage++; _chFocus = 0; Game2DSfx.Play("ui_click"); return true; }
                }
            }

            // ページ内のホバー／クリックでフォーカス即時更新
            if (inside)
            {
                if (_tab == 0)
                {
                    for (int i = 0; i < _statusHits.Count; i++)
                    {
                        if (Hit(local, _statusHits[i].rect))
                        {
                            if (_statusFocus != i) { _statusFocus = i; dirty = true; }
                            if (click) Game2DSfx.Play("ui_click");
                            break;
                        }
                    }
                }
                else if (_tab == 1)
                {
                    for (int i = 0; i < _chCardHits.Count; i++)
                    {
                        if (Hit(local, _chCardHits[i]))
                        {
                            if (_chFocus != i) { _chFocus = i; dirty = true; }
                            if (click) Game2DSfx.Play("ui_click");
                            break;
                        }
                    }
                }
                else if (_tab == 2)
                {
                    // 1) 右頁の組込パネル行
                    bool hitMb = false;
                    for (int i = 0; i < _mbRowHits.Count; i++)
                    {
                        if (Hit(local, _mbRowHits[i].rect))
                        {
                            if (_mbFocus != _mbRowHits[i].idx) { _mbFocus = _mbRowHits[i].idx; dirty = true; }
                            if (click) Game2DSfx.Play("ui_click");
                            hitMb = true;
                            break;
                        }
                    }
                    // 2) 左頁の 3×3 整備盤チップ直接ヒット
                    if (!hitMb)
                    {
                        var snap = GameManager.Instance?.Run?.metaBoardSnapshot;
                        string pid = MetaBoardView.HitTestSnapshotBoard(PlateX, PlateY, snap, local);
                        if (!string.IsNullOrEmpty(pid))
                        {
                            for (int i = 0; i < _mbPlacements.Count; i++)
                                if (_mbPlacements[i].id == pid)
                                {
                                    if (_mbFocus != i) { _mbFocus = i; dirty = true; }
                                    if (click) Game2DSfx.Play("ui_click");
                                    break;
                                }
                        }
                    }
                }
            }

            // ホイール: 挑戦ページ送り / 整備盤リスト移動
            float wh = Input.mouseScrollDelta.y;
            if (inside && Mathf.Abs(wh) > 0.05f)
            {
                int dir = wh > 0f ? -1 : 1;
                if (_tab == 1)
                {
                    int total = GameManager.Instance?.Run?.challengePicks?.Count ?? 0;
                    int pages = Mathf.Max(1, (total + 2) / 3);
                    int next = Mathf.Clamp(_chPage + dir, 0, pages - 1);
                    if (next != _chPage) { _chPage = next; _chFocus = 0; dirty = true; }
                }
                else if (_tab == 2 && _mbPlacements.Count > 1)
                {
                    int next = Mathf.Clamp(_mbFocus + dir, 0, _mbPlacements.Count - 1);
                    if (next != _mbFocus) { _mbFocus = next; dirty = true; }
                }
            }

            return dirty;
        }

        public bool Keys()
        {
            if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.C))
            {
                Game2DSfx.Play("ui_click");
                onClose?.Invoke();
                return true;
            }
            if (Input.GetKeyDown(KeyCode.Q)) { SwitchTab(_tab - 1); return true; }
            if (Input.GetKeyDown(KeyCode.E) || Input.GetKeyDown(KeyCode.Tab)) { SwitchTab(_tab + 1); return true; }
            if (Input.GetKeyDown(KeyCode.Alpha1)) { SwitchTab(0); return true; }
            if (Input.GetKeyDown(KeyCode.Alpha2)) { SwitchTab(1); return true; }
            if (Input.GetKeyDown(KeyCode.Alpha3)) { SwitchTab(2); return true; }

            bool up = Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W);
            bool dn = Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S);
            bool lf = Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A);
            bool rt = Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D);
            if (!up && !dn && !lf && !rt) return false;

            if (_tab == 0 && _statusHits.Count > 0)
            {
                int next = _statusFocus;
                if (_statusFocus < 6)
                {
                    int col = _statusFocus / 3, row = _statusFocus % 3;
                    if (up) row = (row + 2) % 3;
                    if (dn) row = (row + 1) % 3;
                    if (lf || rt) col = 1 - col;
                    next = col * 3 + row;
                }
                else
                {
                    next = (_statusFocus + (dn || rt ? 1 : -1) + _statusHits.Count) % _statusHits.Count;
                }
                if (next != _statusFocus) { _statusFocus = next; Game2DSfx.Play("ui_click"); return true; }
            }
            else if (_tab == 1)
            {
                int total = GameManager.Instance?.Run?.challengePicks?.Count ?? 0;
                if (total == 0) return false;
                int pages = Mathf.Max(1, (total + 2) / 3);
                int onPage = Mathf.Min(3, total - _chPage * 3);
                if (lf && _chPage > 0) { _chPage--; _chFocus = 0; Game2DSfx.Play("ui_click"); return true; }
                if (rt && _chPage < pages - 1) { _chPage++; _chFocus = 0; Game2DSfx.Play("ui_click"); return true; }
                if (up || dn)
                {
                    int next = (_chFocus + (dn ? 1 : -1) + onPage) % onPage;
                    if (next != _chFocus) { _chFocus = next; Game2DSfx.Play("ui_click"); return true; }
                }
            }
            else if (_tab == 2 && _mbPlacements.Count > 0)
            {
                if (up || dn)
                {
                    int next = (_mbFocus + (dn ? 1 : -1) + _mbPlacements.Count) % _mbPlacements.Count;
                    if (next != _mbFocus) { _mbFocus = next; Game2DSfx.Play("ui_click"); return true; }
                }
            }
            return false;
        }

        // ============================================================
        //  詳細文生成 (攻撃・防御・貫通・会心・倍率・与ダメ・武器・賽)
        // ============================================================

        private static List<(string, Color32)> BuildAtkDetail(string wName, int baseWepAtk, int gateBlood, int dAtk, bool inBattle)
        {
            var list = new List<(string, Color32)> { ("武器〈" + wName + "〉 " + baseWepAtk, CInk) };
            if (gateBlood > 0) list.Add(("門・血の祭壇 +" + gateBlood, CGood));
            if (inBattle && dAtk != 0) list.Add(("戦闘中補正 " + FormatIntDelta(dAtk), DeltaCol(dAtk, CGood)));
            list.Add(("攻撃札の出目へそのまま加算", CInkSub));
            return list;
        }

        private static List<(string, Color32)> BuildDefDetail(int wepDef, int metaDef, int dDef, bool inBattle)
        {
            var list = new List<(string, Color32)>
            {
                ("基本 " + DefenseFormula.PlayerBaseDefense + (wepDef > 0 ? " / 武器 +" + wepDef : "") + (metaDef > 0 ? " / 整備 +" + metaDef : ""), CInk),
            };
            if (inBattle && dDef != 0) list.Add(("戦闘中補正 " + FormatIntDelta(dDef), DeltaCol(dDef, CBlueInk)));
            list.Add(("被ダメ軽減に適用 (最大 60%)", CInkSub));
            return list;
        }

        private static List<(string, Color32)> BuildPenDetail(string wName, int basePen, int dPen, bool inBattle)
        {
            var list = new List<(string, Color32)> { ("武器〈" + wName + "〉 " + basePen, CInk) };
            if (inBattle && dPen != 0) list.Add(("戦闘中補正 " + FormatIntDelta(dPen), DeltaCol(dPen, CGood)));
            list.Add(("敵の防御から差し引いて計算", CInkSub));
            return list;
        }

        private static List<(string, Color32)> BuildCritDetail(float wepCrit, float dagPlus, float metaCrit, int dCrit, bool inBattle)
        {
            var list = new List<(string, Color32)>
            {
                ("武器 " + Mathf.RoundToInt(wepCrit) + "%" + (dagPlus > 0f ? " / 短剣強化 +" + Mathf.RoundToInt(dagPlus) + "%" : "") + (metaCrit > 0f ? " / 整備・挑戦 +" + Mathf.RoundToInt(metaCrit) + "%" : ""), CInk),
            };
            if (inBattle && dCrit != 0) list.Add(("戦闘中補正 " + FormatIntDelta(dCrit) + "%", DeltaCol(dCrit, CGood)));
            list.Add(("100% 超過分は会心倍率へ変換", CInkSub));
            return list;
        }

        private static List<(string, Color32)> BuildCritMulDetail(float baseMul, float dMul, bool inBattle)
        {
            var list = new List<(string, Color32)> { ("基本倍率 ×" + baseMul.ToString("0.0"), CInk) };
            if (inBattle && Mathf.Abs(dMul) >= 0.05f) list.Add(("戦闘中補正 " + FormatMulDelta(dMul), DeltaCol(dMul >= 0f ? 1 : -1, CGood)));
            list.Add(("会心発生時に攻撃ダメージへ乗算", CInkSub));
            return list;
        }

        private static List<(string, Color32)> BuildOutDetail(int metaPct, int spiritPct, int consPct, int dOut, int toilCut, bool inBattle)
        {
            var list = new List<(string, Color32)>();
            string baseParts = "";
            if (metaPct > 0) baseParts += "整備 +" + metaPct + "% ";
            if (spiritPct > 0) baseParts += "戦意 +" + spiritPct + "% ";
            if (consPct > 0) baseParts += "消耗品 +" + consPct + "%";
            list.Add((string.IsNullOrEmpty(baseParts) ? "基礎補正 +0%" : baseParts.Trim(), CInk));
            if (inBattle && dOut != 0) list.Add(("戦闘中補正 " + FormatIntDelta(dOut) + "%", DeltaCol(dOut, CGoldInk)));
            if (toilCut > 0) list.Add(("〈徒労〉最終ダメージ -" + toilCut + "%", CDebHdr));
            else list.Add(("ダメージ計算の加算倍率プール", CInkSub));
            return list;
        }

        private static List<(string, Color32)> BuildWeaponDetail(CompleteItemData weapon, int plus)
        {
            var list = new List<(string, Color32)>();
            if (weapon == null) { list.Add(("武器を装備していない。", CInkSub)); return list; }
            string desc = !string.IsNullOrEmpty(weapon.simpleDescription) ? weapon.simpleDescription : weapon.description;
            if (!string.IsNullOrEmpty(desc))
            {
                // 武器の1行目はスキルタグ行 (カード本体に BuildWeaponSkillLine で表示済み) なので役割文を優先表示
                var segs = desc.Split('\n');
                string roleLine = segs.Length >= 2 ? segs[1].Trim() : segs[0].Trim();
                if (!string.IsNullOrEmpty(roleLine)) list.Add((roleLine, CInk));
            }
            if (weapon.passiveSkills != null)
            {
                bool simple = ItemCardInfo.SimpleDescMode;
                for (int i = 0; i < weapon.passiveSkills.Count; i++)
                {
                    var ps = weapon.passiveSkills[i];
                    if (ps == null || ps.IsStatSkill || string.IsNullOrEmpty(ps.skillName)) continue;
                    string sdesc = ps.ResolveDescription(simple);
                    if (!string.IsNullOrEmpty(sdesc)) list.Add(("〈" + ps.skillName + "〉 " + sdesc, CInkSub));
                }
            }
            if (plus > 0) list.Add(("強化段階 +" + plus + " 適用中", CGood));
            return list;
        }

        private static List<(string, Color32)> BuildDieDetail(CompleteItemData dieItem, int[] faces)
        {
            var list = new List<(string, Color32)>();
            if (faces != null && faces.Length > 0) list.Add(("出目構成: " + string.Join("・", faces), CInk));
            string desc = dieItem != null ? (!string.IsNullOrEmpty(dieItem.simpleDescription) ? dieItem.simpleDescription : dieItem.description) : null;
            if (!string.IsNullOrEmpty(desc)) list.Add((desc.Replace("\n", " "), CInkSub));
            return list;
        }

        private static string BuildWeaponSkillLine(CompleteItemData weapon)
        {
            if (weapon == null) return "";
            var names = new List<string>(2);
            if (weapon.passiveSkills != null)
            {
                for (int i = 0; i < weapon.passiveSkills.Count; i++)
                {
                    var ps = weapon.passiveSkills[i];
                    if (ps == null || ps.IsStatSkill || string.IsNullOrEmpty(ps.skillName)) continue;
                    string tag = "〈" + ps.skillName + "〉";
                    if (!names.Contains(tag)) names.Add(tag);
                }
            }
            if (names.Count == 0 && !string.IsNullOrEmpty(weapon.skillName))
                names.Add("〈" + weapon.skillName + "〉");
            return string.Join("", names);
        }

        private static string ShortDieLabel(string label)
        {
            if (string.IsNullOrEmpty(label)) return "標準";
            string s = label;
            if (s.EndsWith("の賽") && s.Length > 2) s = s.Substring(0, s.Length - 2);
            else if (s.EndsWith("賽") && s.Length > 1) s = s.Substring(0, s.Length - 1);
            return s;
        }

        private static int CountOwnedAxis(RunState run, string axis)
        {
            if (run == null || run.ownedPassiveItems == null || string.IsNullOrEmpty(axis)) return 0;
            int n = 0;
            var db = ItemDatabase.Instance;
            for (int i = 0; i < run.ownedPassiveItems.Count; i++)
            {
                var it = db?.GetItem(run.ownedPassiveItems[i]);
                if (it != null && it.axis == axis) n++;
            }
            return n;
        }

        private static void GetAxisColors(string axis, out Color32 pip, out Color32 bg)
        {
            switch (axis)
            {
                case AxisRules.Bleed:   pip = new Color32(218, 76, 80, 255);  bg = new Color32(102, 32, 36, 255); return;
                case AxisRules.Heat:    pip = new Color32(232, 140, 56, 255); bg = new Color32(116, 60, 22, 255); return;
                case AxisRules.Support: pip = new Color32(86, 182, 228, 255); bg = new Color32(30, 68, 98, 255); return;
                case AxisRules.Poison:  pip = new Color32(116, 206, 108, 255); bg = new Color32(36, 84, 42, 255); return;
                case AxisRules.Charge:  pip = new Color32(240, 204, 86, 255); bg = new Color32(108, 86, 26, 255); return;
                case AxisRules.Shield:  pip = new Color32(118, 178, 232, 255); bg = new Color32(36, 62, 96, 255); return;
                case AxisRules.Crit:    pip = new Color32(236, 118, 168, 255); bg = new Color32(104, 34, 66, 255); return;
                case AxisRules.Deck:    pip = new Color32(178, 146, 232, 255); bg = new Color32(64, 46, 98, 255); return;
                default:                pip = new Color32(204, 184, 146, 255); bg = new Color32(74, 58, 42, 255); return;
            }
        }

        // ============================================================
        //  低レベル描画部品 (角落とし・装飾罫線・HPバー・武器枠・賽出目)
        // ============================================================

        private static void DrawPageNums(KitPix p, int leftNum, int rightNum)
        {
            string l = "― " + leftNum + " ―", r = "― " + rightNum + " ―";
            Game2DJpFont.Draw(p, l, LeftX + (PageW - Game2DJpFont.Width(l)) / 2, LeftY + 183, CInkDim);
            Game2DJpFont.Draw(p, r, RightX + (PageW - Game2DJpFont.Width(r)) / 2, RightY + 183, CInkDim);
        }

        /// <summary>賽の出目チップ (11×12: 右辺・下辺を +1px 拡張し、MJF2 数字 (w=5, y=1..10) を水平・垂直とも完全対称中央配置)。</summary>
        private static void DrawDieFacePills(KitPix p, int x, int y, int[] faces)
        {
            const int bh = 12;
            int cx = x;
            for (int i = 0; i < faces.Length; i++)
            {
                int f = faces[i];
                string s = f.ToString();
                int visW = Mathf.Max(4, Game2DJpFont.Width(s) - 1);
                int bw = Mathf.Max(11, visW + 6);
                FillChamfer(p, cx, y, bw, bh, new Color32(54, 40, 28, 255), new Color32(28, 19, 13, 255));
                Color32 col = f >= 6 ? new Color32(248, 218, 134, 255) : new Color32(234, 224, 206, 255);
                int tx = cx + (bw - visW) / 2;
                // MJF2 数字の可視行は y=1..10 (高さ10px) のため ty=y で 0..11 枠内の上下完全対称になる
                Game2DJpFont.Draw(p, s, tx, y, col);
                cx += bw + 1;
            }
        }

        private static void DrawJournalHpBar(KitPix p, int x, int y, int w, int h, int hp, int maxHp, int shield)
        {
            FillChamfer(p, x, y, w, h, new Color32(88, 68, 48, 255), new Color32(54, 38, 24, 255));
            p.Rect(x + 2, y + 1, w - 4, 1, new Color32(68, 52, 36, 255));

            int iw = w - 4, ih = h - 4, ix = x + 2, iy = y + 2;
            p.Rect(ix, iy, iw, ih, new Color32(108, 86, 62, 255));
            p.Rect(ix, iy, iw, 1, new Color32(86, 68, 48, 255));

            int fw = hp > 0 ? Mathf.Clamp(Mathf.RoundToInt(iw * (hp / (float)Mathf.Max(1, maxHp))), 1, iw) : 0;
            if (fw > 0)
            {
                p.Rect(ix, iy, fw, ih, new Color32(148, 38, 40, 255));
                p.Rect(ix, iy, fw, 1, new Color32(176, 60, 56, 255));
                if (ih >= 4) p.Rect(ix, iy + ih - 1, fw, 1, new Color32(112, 26, 28, 255));
                if (fw < iw) p.Rect(ix + fw - 1, iy, 1, ih, new Color32(96, 22, 24, 255));
            }
            if (shield > 0)
            {
                int sw = Mathf.Clamp(Mathf.RoundToInt(iw * (shield / (float)Mathf.Max(1, maxHp))), 4, iw / 2);
                int sx = Mathf.Min(ix + iw - sw, ix + fw);
                if (sx < ix + fw) sx = ix + iw - sw;
                p.Rect(sx, iy, sw, ih, new Color32(40, 82, 126, 255));
                p.Rect(sx, iy, sw, 1, new Color32(68, 122, 174, 255));
                if (ih >= 4) p.Rect(sx, iy + ih - 1, sw, 1, new Color32(26, 56, 90, 255));
                p.Rect(sx, iy, 1, ih, new Color32(24, 48, 76, 255));
            }
            // 25% 刻みインク目盛り
            for (int q = 1; q <= 3; q++)
            {
                int tx = ix + Mathf.RoundToInt(iw * (q * 0.25f));
                p.Rect(tx, iy + ih - 2, 1, 2, new Color32(54, 38, 24, 255));
            }
        }

        private static void DrawWeaponPlate(KitPix p, int x, int y, CompleteItemData weapon)
        {
            BlendRect(p, x + 2, y + 2, 38, 38, new Color32(114, 92, 64, 155));
            FillChamfer(p, x, y, 38, 38, new Color32(54, 38, 26, 255), new Color32(32, 22, 14, 255));
            Color32 rimCol = weapon != null ? RarityRimColor(weapon.rarity) : CRule;
            StrokeRect(p, x + 1, y + 1, 36, 36, rimCol);
            var pin = new Color32(206, 178, 134, 255);
            p.Set(x + 1, y + 1, pin); p.Set(x + 36, y + 1, pin);
            p.Set(x + 1, y + 36, pin); p.Set(x + 36, y + 36, pin);
            p.Rect(x + 2, y + 2, 34, 34, new Color32(26, 19, 16, 255));

            var ic = weapon != null ? Game2DKit.ItemIcon(weapon.id) : null;
            if (ic != null)
            {
                // 32×32 原寸のまま 1:1 描画 (16×16 武器も中央へ 2 倍せず 32×32 または原寸中央)
                if (ic.w == 32 && ic.h == 32) BlitSrc(p, ic, x + 3, y + 3);
                else p.Sprite(ic, x + 3, y + 3, 32, 32);
            }
            else
            {
                string g = weapon != null && !string.IsNullOrEmpty(weapon.displayName) ? weapon.displayName.Substring(0, 1) : "武";
                Game2DJpFont.Draw(p, g, x + (38 - Game2DJpFont.Width(g)) / 2, y + 13, CDeskInk);
            }
        }

        private static Color32 RarityRimColor(ItemRarity r) => r switch
        {
            ItemRarity.LEGENDARY => new Color32(152, 114, 156, 255),
            ItemRarity.GOLD      => new Color32(178, 138, 66, 255),
            ItemRarity.SILVER    => new Color32(142, 148, 154, 255),
            _                    => new Color32(138, 102, 74, 255),
        };

        private static void DrawRibbonTab(KitPix p, int x, int y, int w, int h, string lbl, Color32 colHi, Color32 colLo, bool active, bool hover)
        {
            p.Rect(x + 2, y, w - 4, 1, CBlack);
            p.Rect(x + 1, y + 1, w - 2, 1, CBlack);
            p.Rect(x, y + 2, w, h - 2, CBlack);
            Color32 body = active ? CPaper : colLo;
            p.Rect(x + 2, y + 1, w - 4, h - 1, body);
            p.Rect(x + 1, y + 2, w - 2, h - 2, body);
            p.Rect(x + 2, y + (active ? 2 : 1), w - 4, 2, colHi);
            for (int sx = x + 4; sx < x + w - 4; sx += 4)
                p.Rect(sx, y + (active ? 5 : 4), active ? 2 : 1, 1, active ? CRuleLt : colHi);
            int tx = x + (w - Game2DJpFont.Width(lbl)) / 2;
            if (active) Game2DJpFont.Draw(p, lbl, tx, y + 7, CInk);
            else DrawTextOut(p, lbl, tx, y + 5, hover ? CDeskInk : new Color32(220, 208, 188, 255), CDeskOut);
        }

        private static void FillChamfer(KitPix p, int x, int y, int w, int h, Color32 fill, Color32? rim = null)
        {
            if (w < 3 || h < 3) { p.Rect(x, y, w, h, fill); return; }
            p.Rect(x + 1, y, w - 2, h, fill);
            p.Rect(x, y + 1, w, h - 2, fill);
            if (rim.HasValue)
            {
                var r = rim.Value;
                p.Rect(x + 1, y, w - 2, 1, r);
                p.Rect(x + 1, y + h - 1, w - 2, 1, r);
                p.Rect(x, y + 1, 1, h - 2, r);
                p.Rect(x + w - 1, y + 1, 1, h - 2, r);
                p.Set(x + 1, y + 1, r); p.Set(x + w - 2, y + 1, r);
                p.Set(x + 1, y + h - 2, r); p.Set(x + w - 2, y + h - 2, r);
            }
        }

        private static void DrawOrnamentRule(KitPix p, int x, int y, int w)
        {
            int mid = x + w / 2;
            p.Rect(x + 4, y + 1, Mathf.Max(0, mid - x - 9), 1, CRule);
            p.Rect(mid + 6, y + 1, Mathf.Max(0, x + w - 4 - (mid + 6)), 1, CRule);
            p.Set(x + 1, y + 1, CRule);
            p.Set(x + w - 2, y + 1, CRule);
            p.Rect(mid, y, 1, 3, CHead);
            p.Rect(mid - 1, y + 1, 3, 1, CHead);
            p.Set(mid - 4, y + 1, CRule);
            p.Set(mid + 4, y + 1, CRule);
        }

        private static void DrawDottedLeader(KitPix p, int x0, int x1, int y, Color32 col)
        {
            for (int cx = x0; cx < x1; cx += 3) p.Set(cx, y, col);
        }

        private static void DrawDashedRect(KitPix p, int x, int y, int w, int h, Color32 col)
        {
            for (int dx = 2; dx < w - 2; dx += 4)
            {
                p.Rect(x + dx, y, 2, 1, col);
                p.Rect(x + dx, y + h - 1, 2, 1, col);
            }
            for (int dy = 2; dy < h - 2; dy += 4)
            {
                p.Rect(x, y + dy, 1, 2, col);
                p.Rect(x + w - 1, y + dy, 1, 2, col);
            }
        }

        private static void DrawWaxSeal(KitPix p, int cx, int cy)
        {
            var rim = new Color32(54, 14, 16, 255);
            int[] outHalf = { 2, 3, 4, 4, 4, 4, 3, 2 };
            for (int i = 0; i < outHalf.Length; i++)
                p.Rect(cx - outHalf[i], cy - 4 + i, outHalf[i] * 2 + 1, 1, rim);
            int[] inHalf = { 2, 3, 3, 3, 3, 2 };
            for (int i = 0; i < inHalf.Length; i++)
                p.Rect(cx - inHalf[i], cy - 3 + i, inHalf[i] * 2 + 1, 1, CWaxRed);
            p.Rect(cx - 2, cy - 2, 3, 1, CWaxHi);
            p.Rect(cx - 2, cy - 1, 1, 2, CWaxHi);
            p.Rect(cx, cy - 1, 2, 2, new Color32(230, 184, 152, 255));
        }

        private static void DrawMaskIcon(KitPix p, KitSrc src, int cx, int cy, Color32 col, Color32? outline = null)
        {
            if (src == null) return;
            // 非透明領域で中心合わせ (16×16 未トリム素材でも自動中央化)
            int x0 = src.w, y0 = src.h, x1 = -1, y1 = -1;
            for (int y = 0; y < src.h; y++)
                for (int x = 0; x < src.w; x++)
                    if (src.px[y * src.w + x].a >= 128)
                    {
                        if (x < x0) x0 = x; if (x > x1) x1 = x;
                        if (y < y0) y0 = y; if (y > y1) y1 = y;
                    }
            if (x1 < x0) return;
            int tw = x1 - x0 + 1, th = y1 - y0 + 1;
            int ox = cx - tw / 2, oy = cy - th / 2;

            if (outline.HasValue)
            {
                var oc = outline.Value;
                for (int y = 0; y < th; y++)
                    for (int x = 0; x < tw; x++)
                        if (src.px[(y0 + y) * src.w + (x0 + x)].a >= 128)
                        {
                            p.Set(ox + x - 1, oy + y, oc); p.Set(ox + x + 1, oy + y, oc);
                            p.Set(ox + x, oy + y - 1, oc); p.Set(ox + x, oy + y + 1, oc);
                        }
            }
            for (int y = 0; y < th; y++)
                for (int x = 0; x < tw; x++)
                    if (src.px[(y0 + y) * src.w + (x0 + x)].a >= 128)
                        p.Set(ox + x, oy + y, col);
        }

        private static void BlitSrc(KitPix p, KitSrc s, int ox, int oy)
        {
            if (s == null) return;
            for (int y = 0; y < s.h; y++)
            {
                int py = oy + y;
                if (py < 0 || py >= p.h) continue;
                int dstRow = (p.h - 1 - py) * p.w;
                int srcRow = y * s.w;
                for (int x = 0; x < s.w; x++)
                {
                    int px = ox + x;
                    if (px < 0 || px >= p.w) continue;
                    var c = s.px[srcRow + x];
                    if (c.a == 0) continue;
                    if (c.a == 255) p.px[dstRow + px] = c;
                    else
                    {
                        var d = p.px[dstRow + px];
                        int a = c.a, ia = 255 - a;
                        p.px[dstRow + px] = new Color32(
                            (byte)((c.r * a + d.r * ia) / 255),
                            (byte)((c.g * a + d.g * ia) / 255),
                            (byte)((c.b * a + d.b * ia) / 255), 255);
                    }
                }
            }
        }

        private static void BlendRect(KitPix p, int x, int y, int w, int h, Color32 col)
        {
            int x0 = Mathf.Max(0, x), y0 = Mathf.Max(0, y);
            int x1 = Mathf.Min(p.w, x + w), y1 = Mathf.Min(p.h, y + h);
            int a = col.a, ia = 255 - a;
            for (int py = y0; py < y1; py++)
            {
                int row = (p.h - 1 - py) * p.w;
                for (int px = x0; px < x1; px++)
                {
                    var d = p.px[row + px];
                    p.px[row + px] = new Color32(
                        (byte)((col.r * a + d.r * ia) / 255),
                        (byte)((col.g * a + d.g * ia) / 255),
                        (byte)((col.b * a + d.b * ia) / 255), 255);
                }
            }
        }

        private static void StrokeRect(KitPix p, int x, int y, int w, int h, Color32 col)
        {
            p.Rect(x, y, w, 1, col);
            p.Rect(x, y + h - 1, w, 1, col);
            p.Rect(x, y, 1, h, col);
            p.Rect(x + w - 1, y, 1, h, col);
        }

        private static void DrawTextOut(KitPix p, string s, int x, int y, Color32 col, Color32 outline)
        {
            Game2DJpFont.Draw(p, s, x - 1, y, outline);
            Game2DJpFont.Draw(p, s, x + 1, y, outline);
            Game2DJpFont.Draw(p, s, x, y - 1, outline);
            Game2DJpFont.Draw(p, s, x, y + 1, outline);
            Game2DJpFont.Draw(p, s, x, y, col);
        }

        private static bool Hit(Vector2 pt, RectInt r)
            => r.width > 0 && r.height > 0 && pt.x >= r.x && pt.x < r.x + r.width && pt.y >= r.y && pt.y < r.y + r.height;

        private static string FormatIntDelta(int d) => d == 0 ? "" : (d > 0 ? "+" + d : d.ToString());
        private static string FormatMulDelta(float d) => Mathf.Abs(d) < 0.05f ? "" : (d > 0f ? "+" + d.ToString("0.0") : d.ToString("0.0"));
        private static Color32 DeltaCol(int d, Color32 posCol) => d < 0 ? CDebHdr : posCol;

        private static Color32 Brighten(Color32 c, float k) => new Color32(
            (byte)Mathf.Clamp(Mathf.RoundToInt(c.r * k), 0, 255),
            (byte)Mathf.Clamp(Mathf.RoundToInt(c.g * k), 0, 255),
            (byte)Mathf.Clamp(Mathf.RoundToInt(c.b * k), 0, 255), c.a);
    }
}
