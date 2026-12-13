using System;
using System.Collections.Generic;
using GameLoop;
using UI.Game2D.Battle;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 戦闘勝利後の吊り下げ式報酬ボード UI (PixelLab #1 看板 + #14 天井滑車・双ロープ・同位置クリック 1 段巻き上げ)。
    /// <list type="bullet">
    /// <item>敵撃破の背景を暗く残したまま、天井の左右滑車 (64×94・左右対称) と連動スクロールする縄 (8×32) で木製看板 (272×208) が降下する。</item>
    /// <item>行を獲得・解決するたびに看板を 1 行ピッチ (22 dot) だけ巻き上げ、カーソルを動かさず連続クリックで全報酬を回収できる。</item>
    /// <item>全行の回収完了 (またはスキップ) で上端へ巻き上げて退場し、<see cref="onFinish"/> を呼ぶ。</item>
    /// </list>
    /// </summary>
    public sealed class Game2DRewardBoardView : IModalCanvas
    {
        public enum RowKind { Gold, Card, Relic, Weapon }

        public sealed class Row
        {
            public RowKind kind;
            public string title;
            public string sub;
            public string iconId;
            public ItemSystem.ItemRarity? rarity;
            public Color32 accent;
            public bool claimed;
        }

        // 倍解像度 1px UI 密度 (2026-12-11 量子化看板 A 272×208・滑車 P0 64×101・シームレス縄 8×36・等倍 1:1 描画)
        private const int BoardW = 272, BoardH = 208;
        private const int BoardX = (Game2DLayout.Width - BoardW) / 2; // 104
        private const int RingLx = 66, RingRx = 206, RingY = 20, RibbonCy = 48;
        private const int InnerX0 = 48, InnerX1 = 224, InnerW = InnerX1 - InnerX0; // 176
        private const int Row0LocalY = 70, RowH = 20, RowGap = 2, Pitch = RowH + RowGap; // 22 dot
        private const int YClickTop = 116;
        private const int YInitBoard = YClickTop - Row0LocalY; // 46
        private const int PulleyW = 64, PulleyH = 101, PulRopeCxL = 49, PulRopeCxR = 14, PulMountY = -51;
        private const int RopeW = 8, RopeH = 36;
        private static readonly string[] FallbackHeart = { "##.##", "#####", "#####", ".###.", "..#.." };

        // 旧 v4 モック承認コイン (7×7・2× 回転描画)
        private static readonly uint[,] CoinArt =
        {
            { 0,        0,        0x42250a, 0x42250a, 0x42250a, 0,        0        },
            { 0,        0x411b02, 0xfffde4, 0xfffde4, 0xfefbbc, 0x321a06, 0        },
            { 0x411b02, 0xfffde4, 0xfefbbc, 0xf8d94e, 0xe9d385, 0xfefbbc, 0x7a461a },
            { 0x411b02, 0xfefbbc, 0xf8d94e, 0xf8d94e, 0xf8d94e, 0xe9d385, 0x7a461a },
            { 0x411b02, 0xfefbbc, 0xe9d385, 0xf8d94e, 0xf8d94e, 0xfefbbc, 0xc2692d },
            { 0,        0x7a461a, 0xe9d385, 0xe9d385, 0xfefbbc, 0xc2692d, 0        },
            { 0,        0,        0x7a461a, 0x7a461a, 0xc2692d, 0,        0        },
        };

        private const float DropDur = 0.62f;
        private const float WinchDur = 0.26f;
        private const float RetractDur = 0.36f;

        private static readonly Color32 CEdge = new Color32(10, 8, 10, 255),
            CRowBg = new Color32(40, 33, 25, 255),
            CRowRim = new Color32(104, 90, 72, 255),
            CRowHover = new Color32(58, 46, 28, 255),
            CRowHoverSheen = new Color32(124, 94, 44, 255),
            CRowDone = new Color32(26, 22, 19, 255),
            CRowDoneRim = new Color32(66, 58, 48, 255),
            CGold2 = new Color32(250, 222, 120, 255),
            CRibbonTxt = new Color32(244, 226, 178, 255),
            CBone = new Color32(242, 236, 216, 255),
            CDim = new Color32(190, 180, 164, 255),
            CFaint = new Color32(126, 116, 102, 255),
            CWhite = new Color32(255, 252, 240, 255);

        private struct Spark
        {
            public float x, y, vx, vy, age, life;
            public Color32 col;
        }

        private readonly List<Row> _rows = new List<Row>(4);
        private readonly List<Spark> _sparks = new List<Spark>(48);
        private readonly List<RectInt> _rowRects = new List<RectInt>(4);
        private RectInt _skipRect;

        public string backdropName;
        public string noteLine;
        public int playerHp, playerMaxHp;
        public bool lastStandActive;

        public Action<Row> onClickRow;
        public Action onSkipAll;
        public Action onFinish;

        private enum AnimState { Dropping, Idle, Retracting, Done }
        private AnimState _state = AnimState.Dropping;
        private float _stateT;
        private float _lastTime;

        // 巻き上げアニメーション (複数回連続回収でも滑らかに追従)
        private float _winchCur;      // 現在の巻き上げ距離 (dot)
        private float _winchFrom;
        private float _winchTo;
        private float _winchT = 1f;   // 0..1
        private float _retractStartY;
        private float _boardY = -BoardH;
        private int _swayX;

        private int _sel;
        private int _hoverRow = -1;
        private bool _hoverSkip;
        private bool _finishSent;

        public IReadOnlyList<Row> Rows => _rows;
        public bool IsRetracting => _state == AnimState.Retracting || _state == AnimState.Done;

        /// <summary>新規勝利報酬セッションの開始。上からロープ降下演出を始める。</summary>
        public void BeginSession(List<Row> rows, string backdrop, string note, int hp, int maxHp, bool lastStand)
        {
            _rows.Clear();
            if (rows != null) _rows.AddRange(rows);
            _sparks.Clear();
            backdropName = backdrop;
            noteLine = note;
            playerHp = hp;
            playerMaxHp = Mathf.Max(1, maxHp);
            lastStandActive = lastStand;

            _state = AnimState.Dropping;
            _stateT = 0f;
            _lastTime = Time.unscaledTime;
            _winchCur = _winchFrom = _winchTo = 0f;
            _winchT = 1f;
            _boardY = -BoardH;
            _swayX = 0;
            _sel = FirstUnclaimedIndex();
            _hoverRow = -1;
            _hoverSkip = false;
            _finishSent = false;

            // 降下着地時の滑車砂埃用に初回スパーク予約 (着地フレームで発火)
            _landSparkDone = false;
        }

        private bool _landSparkDone;

        /// <summary>サブ選択画面から戻った時や即時回収時に呼ぶ。未回収先頭行まで 1 段巻き上げ、全回収なら自動退場する。</summary>
        public void NotifyRowsUpdated(int claimedIndex = -1, Color32? sparkCol = null)
        {
            _lastTime = Time.unscaledTime;
            if (claimedIndex >= 0 && claimedIndex < _rows.Count)
            {
                var c = sparkCol ?? _rows[claimedIndex].accent;
                SpawnSparks(BoardX + BoardW / 2, YClickTop + RowH / 2, c, 14);
            }
            int next = FirstUnclaimedIndex();
            if (next < 0)
            {
                StartRetract();
                return;
            }
            _sel = next;
            float targetWinch = Mathf.Min(next, Mathf.Max(0, _rows.Count - 1)) * Pitch;
            if (Mathf.Abs(targetWinch - _winchTo) > 0.5f)
            {
                _winchFrom = _winchCur;
                _winchTo = targetWinch;
                _winchT = 0f;
                Game2DSfx.Play("ui_tab", 0.55f, 1.12f);
            }
        }

        public void StartRetract()
        {
            if (_state == AnimState.Retracting || _state == AnimState.Done) return;
            _state = AnimState.Retracting;
            _stateT = 0f;
            _retractStartY = _boardY;
            _lastTime = Time.unscaledTime;
            Game2DSfx.Play("ui_tab", 0.5f, 0.92f);
        }

        private int FirstUnclaimedIndex()
        {
            for (int i = 0; i < _rows.Count; i++) if (!_rows[i].claimed) return i;
            return -1;
        }

        private void StepAnim()
        {
            float now = Time.unscaledTime;
            float dt = Mathf.Clamp(now - _lastTime, 0f, 0.05f);
            _lastTime = now;
            _stateT += dt;

            if (_state == AnimState.Dropping)
            {
                float u = Mathf.Clamp01(_stateT / DropDur);
                float curY;
                if (u < 0.62f)
                {
                    float p = u / 0.62f;
                    curY = -BoardH + (YInitBoard + 10f + BoardH) * (p * p);
                }
                else if (u < 0.82f)
                {
                    if (!_landSparkDone)
                    {
                        _landSparkDone = true;
                        SpawnSparks(BoardX + RingLx, YInitBoard + RingY, CDim, 6);
                        SpawnSparks(BoardX + RingRx, YInitBoard + RingY, CDim, 6);
                        Game2DSfx.Play("ui_click", 0.65f, 0.85f);
                    }
                    float p = (u - 0.62f) / 0.20f;
                    curY = YInitBoard + 10f - 14f * Mathf.Sin(p * Mathf.PI * 0.5f);
                }
                else
                {
                    float p = (u - 0.82f) / 0.18f;
                    curY = YInitBoard - 4f * Mathf.Cos(p * Mathf.PI * 1.5f) * (1f - p);
                }
                _boardY = curY;
                _swayX = (Mathf.RoundToInt(Mathf.Sin(u * Mathf.PI * 3f) * 2f * (1f - u)) / 2) * 2;
                if (u >= 1f)
                {
                    _state = AnimState.Idle;
                    _stateT = 0f;
                    _boardY = YInitBoard - _winchCur;
                    _swayX = 0;
                    if (FirstUnclaimedIndex() < 0) StartRetract();
                }
            }
            else if (_state == AnimState.Idle)
            {
                if (_winchT < 1f)
                {
                    _winchT = Mathf.Min(1f, _winchT + dt / WinchDur);
                    float step;
                    if (_winchT < 0.78f)
                    {
                        float p = _winchT / 0.78f;
                        float e = 1f - (1f - p) * (1f - p) * (1f - p);
                        step = Mathf.Lerp(_winchFrom, _winchTo + 2f, e);
                    }
                    else
                    {
                        float p = (_winchT - 0.78f) / 0.22f;
                        step = Mathf.Lerp(_winchTo + 2f, _winchTo, p);
                    }
                    _winchCur = step;
                    _swayX = (Mathf.RoundToInt(Mathf.Sin(_winchT * Mathf.PI * 2f) * 1.5f * (1f - _winchT)) / 2) * 2;
                }
                else
                {
                    _winchCur = _winchTo;
                    _swayX = 0;
                }
                _boardY = YInitBoard - _winchCur;
            }
            else if (_state == AnimState.Retracting)
            {
                float u = Mathf.Clamp01(_stateT / RetractDur);
                _boardY = Mathf.Lerp(_retractStartY, -BoardH - 20f, u * u);
                _swayX = 0;
                if (u >= 1f)
                {
                    _state = AnimState.Done;
                    if (!_finishSent)
                    {
                        _finishSent = true;
                        onFinish?.Invoke();
                    }
                }
            }

            // パーティクル更新
            for (int i = _sparks.Count - 1; i >= 0; i--)
            {
                var sp = _sparks[i];
                sp.age += dt;
                if (sp.age >= sp.life) { _sparks.RemoveAt(i); continue; }
                sp.x += sp.vx * dt;
                sp.y += sp.vy * dt;
                sp.vy += 150f * dt;
                _sparks[i] = sp;
            }
        }

        private void SpawnSparks(float cx, float cy, Color32 col, int n)
        {
            for (int i = 0; i < n; i++)
            {
                float a = (i / (float)Mathf.Max(1, n)) * Mathf.PI * 2f + ((i * 37) % 11) * 0.14f;
                float spd = 28f + ((i * 53) % 64);
                _sparks.Add(new Spark
                {
                    x = cx + ((i * 19) % 60) - 30f,
                    y = cy + ((i * 7) % 10) - 5f,
                    vx = Mathf.Cos(a) * spd,
                    vy = Mathf.Sin(a) * spd - 24f,
                    age = 0f,
                    life = 0.24f + ((i * 13) % 20) * 0.01f,
                    col = (i % 4 == 0) ? CWhite : col,
                });
            }
        }

        public bool Draw(KitPix p, RectInt area, int glintTick)
        {
            DrawDimmedBackdrop(p);
            DrawPlayerHudMini(p);

            int bx = BoardX + _swayX;
            int by = Mathf.RoundToInt(_boardY);
            float ropeScroll = _boardY;

            // 1) 双ロープと天井滑車 (左=正像・右=左右反転・倍解像度 1:1 描画)
            DrawPulleyAndRope(p, bx + RingLx, by + RingY + 2, ropeScroll, flipRight: false);
            DrawPulleyAndRope(p, bx + RingRx, by + RingY + 2, ropeScroll, flipRight: true);

            // 2) 木製吊り看板 (倍解像度 272×208 は 1:1 描画・旧 136×104 時は 2× 自動フォールバック)
            var boardArt = Game2DKit.Art("reward_board");
            if (boardArt != null)
            {
                if (boardArt.w >= BoardW) Blit1x(p, boardArt, bx, by, flipX: false, flash: 0f);
                else Blit2x(p, boardArt, bx, by, flipX: false, flash: 0f);
            }
            else p.Board(bx + 24, by + 24, BoardW - 48, BoardH - 48);

            // 3) 紺リボン題字「戦利品」
            const string title = "戦利品";
            DrawOutlineText(p, title, bx + (BoardW - Game2DJpFont.Width(title)) / 2, by + RibbonCy - 6, CRibbonTxt);

            // 4) 報酬行 (最大 4 行・旧 v4 承認スタイル: 種別アイコン＋平凹み枠・選択行のみ琥珀強調)
            _rowRects.Clear();
            int innerX = bx + InnerX0 + 4;
            int rowW = InnerW - 8;
            float coinPhase = Time.unscaledTime * 5f;
            for (int i = 0; i < _rows.Count; i++)
            {
                var r = _rows[i];
                int ry = by + Row0LocalY + i * Pitch;
                var rect = new RectInt(innerX, ry, rowW, RowH);
                _rowRects.Add(rect);
                if (ry + RowH < 0 || ry >= p.h) continue;

                bool active = !r.claimed && _state == AnimState.Idle;
                bool isSel = active && i == _sel;
                bool isHv = active && i == _hoverRow;
                bool hi = isSel || isHv;
                var body = r.claimed ? CRowDone : (hi ? CRowHover : CRowBg);
                var rim = r.claimed ? CRowDoneRim : (hi ? Game2DKit.Amber : CRowRim);
                DrawFlatRowPlate(p, rect.x, rect.y, rect.width, rect.height, body, rim, hi);

                // 左 18×18 種別アイコン (旧 v4 承認デザイン: 回転コイン / 青カード / 秘宝 / 武器)
                int ix = rect.x + 3, iy = rect.y + 1;
                DrawRowIcon(p, r, ix, iy, coinPhase);

                int ty = rect.y + (RowH - Game2DJpFont.Cell + 1) / 2;
                string status = r.claimed ? "獲得済" : (string.IsNullOrEmpty(r.sub) ? "" : r.sub);
                int statusW = string.IsNullOrEmpty(status) ? 0 : Game2DJpFont.Width(status);
                int titleX = rect.x + 25;
                int titleMaxW = rect.width - 28 - (statusW > 0 ? statusW + 6 : 0);
                string tClip = Game2DJpFont.Clip(r.title ?? "", Mathf.Max(24, titleMaxW));
                var titleCol = r.claimed ? CFaint : (hi ? CGold2 : CBone);
                if (r.claimed) Game2DJpFont.Draw(p, tClip, titleX, ty, titleCol);
                else DrawOutlineText(p, tClip, titleX, ty, titleCol);
                if (statusW > 0)
                    Game2DJpFont.Draw(p, status, rect.x + rect.width - 5 - statusW, ty, r.claimed ? Game2DKit.Green : CDim);
            }

            // 5) 補足行 (〈徒労〉/〈開眼〉/ 不安定化) & スキップ進むボタン (看板の下・LcdSafeArea y<=259 内で 5px 以上分離)
            _skipRect = default;
            if (_state == AnimState.Idle && FirstUnclaimedIndex() >= 0)
            {
                string skipLabel = "残りをスキップ";
                int sw = Game2DJpFont.Width(skipLabel) + 18;
                int sx = (p.w - sw) / 2;
                int sy = Mathf.Clamp(by + BoardH - 32, 210, 220);
                _skipRect = new RectInt(sx, sy, sw, 19);
                p.PlateB(_skipRect, false, _hoverSkip, false);
                Game2DJpFont.Draw(p, skipLabel, sx + 9, sy + (19 - Game2DJpFont.Cell + 1) / 2, _hoverSkip ? CWhite : CDim);
            }
            if (!string.IsNullOrEmpty(noteLine))
            {
                const int NoteBandY = 244, NoteBandH = 15, NotePadX = 6;
                int noteMinX = BattleLcdLayout.LeftX + BattleLcdLayout.LeftW + 8;
                int noteMaxRight = LcdSafeArea.R - 4;
                int noteMaxW = Mathf.Max(24, noteMaxRight - noteMinX - NotePadX * 2);
                string clip = Game2DJpFont.Clip(noteLine, noteMaxW);
                int tw = Game2DJpFont.Width(clip);
                int tx = Mathf.Clamp((p.w - tw) / 2, noteMinX + NotePadX, noteMaxRight - NotePadX - tw);
                BlendRect(p, tx - NotePadX, NoteBandY, tw + NotePadX * 2, NoteBandH, new Color32(10, 8, 10, 196));
                DrawOutlineText(p, clip, tx, NoteBandY + 2, CDim);
            }

            // 6) スパーク粒子 (2×2 dot)
            for (int i = 0; i < _sparks.Count; i++)
            {
                var sp = _sparks[i];
                int sx = (Mathf.RoundToInt(sp.x) / 2) * 2;
                int sy = (Mathf.RoundToInt(sp.y) / 2) * 2;
                p.Rect(sx, sy, 2, 2, sp.col);
            }
            return false;
        }

        public void DrawOverlay(KitPix p) { }

        public bool Pointer(Vector2 local, bool inside, bool click)
        {
            if (_state == AnimState.Dropping && click)
            {
                // 降下中のクリックは着地へ早送り
                _state = AnimState.Idle;
                _stateT = 0f;
                _boardY = YInitBoard - _winchCur;
                _swayX = 0;
                return true;
            }
            if (_state != AnimState.Idle) return false;

            int hv = -1;
            bool hvSkip = false;
            if (inside)
            {
                for (int i = 0; i < _rowRects.Count && i < _rows.Count; i++)
                    if (!_rows[i].claimed && Hit(local, _rowRects[i])) { hv = i; break; }
                if (hv < 0 && _skipRect.width > 0 && Hit(local, _skipRect)) hvSkip = true;
            }
            bool dirty = hv != _hoverRow || hvSkip != _hoverSkip;
            if (dirty && (hv >= 0 || hvSkip)) Game2DSfx.Play("ui_hover", 0.7f);
            _hoverRow = hv;
            _hoverSkip = hvSkip;

            if (click)
            {
                if (hv >= 0 && hv < _rows.Count && !_rows[hv].claimed)
                {
                    _sel = hv;
                    onClickRow?.Invoke(_rows[hv]);
                    return true;
                }
                if (hvSkip)
                {
                    Game2DSfx.Play("ui_click");
                    onSkipAll?.Invoke();
                    return true;
                }
            }
            return dirty;
        }

        public bool Keys()
        {
            bool wasAnimating = _state != AnimState.Idle || _winchT < 1f || _sparks.Count > 0;
            StepAnim();
            bool nowAnimating = _state != AnimState.Idle || _winchT < 1f || _sparks.Count > 0;

            if (_state == AnimState.Dropping && (Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return)))
            {
                _state = AnimState.Idle; _stateT = 0f; _boardY = YInitBoard - _winchCur; _swayX = 0;
                return true;
            }
            if (_state == AnimState.Idle && _rows.Count > 0)
            {
                if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W))
                {
                    MoveSel(-1); Game2DSfx.Play("ui_click"); return true;
                }
                if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S))
                {
                    MoveSel(1); Game2DSfx.Play("ui_click"); return true;
                }
                if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Space))
                {
                    GameManager.ScreenUsedSpaceFrame = Time.frameCount;
                    if (_sel >= 0 && _sel < _rows.Count && !_rows[_sel].claimed) onClickRow?.Invoke(_rows[_sel]);
                    else if (FirstUnclaimedIndex() >= 0) onClickRow?.Invoke(_rows[FirstUnclaimedIndex()]);
                    else StartRetract();
                    return true;
                }
                if (Input.GetKeyDown(KeyCode.Escape))
                {
                    Game2DSfx.Play("ui_click");
                    onSkipAll?.Invoke();
                    return true;
                }
            }
            // 液体 HP バーの微揺れも含め、アニメ中または毎フレーム 12Hz で再描画
            return wasAnimating || nowAnimating || Time.frameCount % 5 == 0;
        }

        private void MoveSel(int dir)
        {
            if (_rows.Count == 0) return;
            for (int k = 1; k <= _rows.Count; k++)
            {
                int idx = (_sel + dir * k + _rows.Count * 4) % _rows.Count;
                if (!_rows[idx].claimed) { _sel = idx; return; }
            }
        }

        private void DrawDimmedBackdrop(KitPix p)
        {
            var src = !string.IsNullOrEmpty(backdropName) ? BattleBackdrops.Load(backdropName) : null;
            if (src != null && p.w == BattleBackdrops.W && p.h == BattleBackdrops.H)
            {
                for (int y = 0; y < p.h; y++)
                    for (int x = 0; x < p.w; x++)
                    {
                        uint v = src[y * p.w + x];
                        byte r = (byte)(((v) & 0xff) * 46 / 100);
                        byte g = (byte)(((v >> 8) & 0xff) * 46 / 100);
                        byte b = (byte)(((v >> 16) & 0xff) * 46 / 100);
                        p.px[(p.h - 1 - y) * p.w + x] = new Color32(r, g, b, 255);
                    }
            }
            else
            {
                p.Rect(0, 0, p.w, p.h, new Color32(14, 11, 9, 255));
            }
        }

        private void DrawPlayerHudMini(KitPix p)
        {
            int px = BattleLcdLayout.LeftX, py = BattleLcdLayout.HpPlateY, pw = BattleLcdLayout.LeftW, ph = BattleLcdLayout.HpPlateH;
            p.PlateB(new RectInt(px, py, pw, ph), lastStandActive);
            int ny = BattleLcdLayout.MNumY;
            var heart = Game2DKit.HeartIcon(lastStandActive);
            int numX;
            if (heart != null)
            {
                p.Sprite(heart, px + 4, ny + 1, heart.w, heart.h);
                numX = px + 4 + heart.w + 1;
            }
            else
            {
                p.Bits(FallbackHeart, px + 4, ny + 3, lastStandActive ? Game2DKit.Gold : Game2DKit.Red);
                numX = px + 12;
            }
            string hs = playerHp.ToString();
            Game2DJpFont.Draw(p, hs, numX, ny, lastStandActive ? Game2DKit.Gold : CBone);
            Game2DJpFont.Draw(p, "/" + playerMaxHp, numX + Game2DJpFont.Width(hs), ny, CDim);
            int bx = BattleLcdLayout.HpBarX, by = BattleLcdLayout.MBarY, bw = BattleLcdLayout.HpBarW;
            int effW = lastStandActive ? bw / 2 : bw;
            p.Rect(bx - 1, by - 1, effW + 2, 8, CEdge);
            Game2DLiquidHpBar.DrawSmall1x(p, bx, by, effW, 6, playerHp / (float)Mathf.Max(1, playerMaxHp), lastStandActive, Time.unscaledTime);
            if (lastStandActive) Game2DLiquidHpBar.DrawLastStandSeam1x(p, bx + effW, by, 6, Time.unscaledTime);
        }

        private static void DrawPulleyAndRope(KitPix p, int cx, int yEnd, float scrollPx, bool flipRight)
        {
            var rope = Game2DKit.Art("reward_rope");
            var pulley = Game2DKit.Art("reward_pulley");
            bool hiRes = pulley != null && pulley.w >= PulleyW;
            int rcx = flipRight ? PulRopeCxR : PulRopeCxL;
            int pulOx = cx - rcx;
            int pulH = hiRes ? pulley.h : 94;
            int yStart = PulMountY + pulH - 12;
            int ropeW = rope != null && rope.w >= RopeW ? rope.w : RopeW;
            int ropeH = rope != null && rope.h >= 16 ? rope.h : RopeH;
            int rx0 = cx - ropeW / 2;
            int scroll = Mathf.RoundToInt(scrollPx) % ropeH;
            if (scroll < 0) scroll += ropeH;
            int yBot = Mathf.Min(p.h, yEnd);

            if (rope != null && rope.w > 0 && rope.h > 0)
            {
                for (int y = Mathf.Max(0, yStart); y < yBot; y++)
                {
                    int sy = (y - scroll) % ropeH;
                    if (sy < 0) sy += ropeH;
                    int srcY = sy * rope.h / ropeH;
                    for (int i = 0; i < ropeW; i++)
                    {
                        int si = flipRight ? (rope.w - 1 - (i * rope.w / ropeW)) : (i * rope.w / ropeW);
                        var c = rope.px[srcY * rope.w + si];
                        if (c.a >= 128) p.Set(rx0 + i, y, new Color32(c.r, c.g, c.b, 255));
                    }
                }
            }
            else
            {
                for (int y = Mathf.Max(0, yStart); y < yBot; y += 2)
                    p.Rect(cx - 2, y, 4, 2, ((y - scroll) & 4) == 0 ? Game2DKit.K5bGoldMid : Game2DKit.K5bGoldDim);
            }

            if (pulley != null)
            {
                float glint = (Mathf.Abs(Mathf.RoundToInt(scrollPx)) % 12 < 2) ? 0.14f : 0f;
                if (hiRes) Blit1x(p, pulley, pulOx, PulMountY, flipRight, glint);
                else Blit2x(p, pulley, pulOx, PulMountY, flipRight, glint);
            }
        }

        private static void DrawFlatRowPlate(KitPix p, int x, int y, int w, int h, Color32 body, Color32 rim, bool highlight)
        {
            p.Rect(x + 1, y + 1, w - 2, h - 2, body);
            p.Rect(x + 1, y, w - 2, 1, rim);
            p.Rect(x + 1, y + h - 1, w - 2, 1, rim);
            p.Rect(x, y + 1, 1, h - 2, rim);
            p.Rect(x + w - 1, y + 1, 1, h - 2, rim);
            if (highlight) p.Rect(x + 1, y + 1, w - 2, 1, CRowHoverSheen);
        }

        private static void DrawRowIcon(KitPix p, Row r, int ix, int iy, float coinPhase)
        {
            float dimMul = r.claimed ? 0.48f : 1f;
            switch (r.kind)
            {
                case RowKind.Gold:
                    DrawWell18(p, ix, iy, new Color32(24, 19, 14, 255));
                    DrawSpinningCoin(p, ix + 9, iy + 9, r.claimed ? 0f : coinPhase, dimMul);
                    break;
                case RowKind.Card:
                    DrawWell18(p, ix, iy, new Color32(20, 24, 34, 255));
                    p.Rect(ix + 3, iy + 2, 12, 14, ScaleColor(Game2DKit.Blue, dimMul));
                    p.Rect(ix + 4, iy + 3, 10, 12, ScaleColor(new Color32(28, 34, 48, 255), dimMul));
                    p.Rect(ix + 5, iy + 5, 8, 6, ScaleColor(CGold2, dimMul));
                    break;
                case RowKind.Relic:
                {
                    DrawWell18(p, ix, iy, new Color32(22, 19, 16, 255));
                    var ic = Game2DKit.ItemIcon(string.IsNullOrEmpty(r.iconId) ? "一閃の極意" : r.iconId);
                    if (ic != null) BlitScaledDim(p, ic, ix + 1, iy + 1, 16, 16, dimMul);
                    var fr = Game2DKit.RarityFrame(r.rarity ?? ItemSystem.ItemRarity.GOLD);
                    if (fr != null) BlitScaledDim(p, fr, ix, iy, 18, 18, r.claimed ? 0.55f : 1f);
                    break;
                }
                case RowKind.Weapon:
                {
                    DrawWell18(p, ix, iy, new Color32(20, 22, 26, 255));
                    var ic = Game2DKit.ItemIcon(string.IsNullOrEmpty(r.iconId) ? "銀の長剣" : r.iconId);
                    if (ic != null) BlitScaledDim(p, ic, ix + 1, iy + 1, 16, 16, dimMul);
                    var fr = Game2DKit.RarityFrame(r.rarity ?? ItemSystem.ItemRarity.SILVER);
                    if (fr != null) BlitScaledDim(p, fr, ix, iy, 18, 18, r.claimed ? 0.55f : 1f);
                    break;
                }
            }
        }

        private static void DrawWell18(KitPix p, int x, int y, Color32 bg)
        {
            p.Rect(x, y, 18, 18, bg);
            p.Rect(x, y, 18, 1, CEdge);
            p.Rect(x, y + 17, 18, 1, new Color32(58, 48, 38, 255));
            p.Rect(x, y, 1, 18, CEdge);
            p.Rect(x + 17, y, 1, 18, new Color32(58, 48, 38, 255));
        }

        private static void DrawSpinningCoin(KitPix p, int cx, int cy, float phase, float dimMul)
        {
            float c = Mathf.Cos(phase);
            float wd = Mathf.Max(0.22f, Mathf.Abs(c));
            float mul = (c < 0f ? 0.78f : 1f) * dimMul;
            for (int j = 0; j < 7; j++)
            {
                int dy = (j - 3) * 2;
                for (int i = 0; i < 7; i++)
                {
                    uint v = CoinArt[j, i];
                    if (v == 0) continue;
                    byte r = (byte)Mathf.Clamp(Mathf.RoundToInt(((v >> 16) & 0xff) * mul), 0, 255);
                    byte g = (byte)Mathf.Clamp(Mathf.RoundToInt(((v >> 8) & 0xff) * mul), 0, 255);
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt((v & 0xff) * mul), 0, 255);
                    int dx = Mathf.RoundToInt((i - 3) * wd * 2f);
                    p.Rect(cx + dx - 1, cy + dy - 1, 2, 2, new Color32(r, g, b, 255));
                }
            }
        }

        private static Color32 ScaleColor(Color32 c, float mul)
            => mul >= 0.999f ? c : new Color32((byte)(c.r * mul), (byte)(c.g * mul), (byte)(c.b * mul), c.a);

        private static void Blit1x(KitPix p, KitSrc src, int ox, int oy, bool flipX, float flash)
        {
            int sw = src.w, sh = src.h;
            for (int sy = 0; sy < sh; sy++)
            {
                int dy = oy + sy;
                if (dy < 0 || dy >= p.h) continue;
                int row = sy * sw;
                for (int sx = 0; sx < sw; sx++)
                {
                    int dx = ox + (flipX ? (sw - 1 - sx) : sx);
                    if (dx < 0 || dx >= p.w) continue;
                    var c = src.px[row + sx];
                    if (c.a < 128) continue;
                    Color32 col = flash > 0.01f
                        ? new Color32(
                            (byte)Mathf.Min(255, c.r + (255 - c.r) * flash),
                            (byte)Mathf.Min(255, c.g + (250 - c.g) * flash),
                            (byte)Mathf.Min(255, c.b + (232 - c.b) * flash), 255)
                        : new Color32(c.r, c.g, c.b, 255);
                    p.Set(dx, dy, col);
                }
            }
        }

        private static void BlitScaledDim(KitPix p, KitSrc src, int ox, int oy, int tw, int th, float mul)
        {
            if (src == null || src.w <= 0 || src.h <= 0 || tw <= 0 || th <= 0) return;
            for (int j = 0; j < th; j++)
            {
                int dy = oy + j;
                if (dy < 0 || dy >= p.h) continue;
                int srow = (j * src.h / th) * src.w;
                for (int i = 0; i < tw; i++)
                {
                    int dx = ox + i;
                    if (dx < 0 || dx >= p.w) continue;
                    var c = src.px[srow + (i * src.w / tw)];
                    if (c.a < 128) continue;
                    p.Set(dx, dy, ScaleColor(new Color32(c.r, c.g, c.b, 255), mul));
                }
            }
        }

        private static void Blit2x(KitPix p, KitSrc src, int ox, int oy, bool flipX, float flash)
        {
            int sw = src.w, sh = src.h;
            for (int sy = 0; sy < sh; sy++)
            {
                int dy = oy + sy * 2;
                if (dy + 1 < 0 || dy >= p.h) continue;
                int row = sy * sw;
                for (int sx = 0; sx < sw; sx++)
                {
                    int dx = ox + (flipX ? (sw - 1 - sx) : sx) * 2;
                    if (dx + 1 < 0 || dx >= p.w) continue;
                    var c = src.px[row + sx];
                    if (c.a < 128) continue;
                    Color32 col = flash > 0.01f
                        ? new Color32(
                            (byte)Mathf.Min(255, c.r + (255 - c.r) * flash),
                            (byte)Mathf.Min(255, c.g + (250 - c.g) * flash),
                            (byte)Mathf.Min(255, c.b + (232 - c.b) * flash), 255)
                        : new Color32(c.r, c.g, c.b, 255);
                    p.Rect(dx, dy, 2, 2, col);
                }
            }
        }

        private static void BlendRect(KitPix p, int x, int y, int rw, int rh, Color32 col)
        {
            int a = col.a, inv = 255 - a;
            int x0 = Mathf.Max(0, x), y0 = Mathf.Max(0, y);
            int x1 = Mathf.Min(p.w, x + rw), y1 = Mathf.Min(p.h, y + rh);
            for (int py = y0; py < y1; py++)
            {
                int row = (p.h - 1 - py) * p.w;
                for (int px = x0; px < x1; px++)
                {
                    var d = p.px[row + px];
                    p.px[row + px] = new Color32(
                        (byte)((d.r * inv + col.r * a) / 255),
                        (byte)((d.g * inv + col.g * a) / 255),
                        (byte)((d.b * inv + col.b * a) / 255), 255);
                }
            }
        }

        private static void DrawOutlineText(KitPix p, string s, int x, int y, Color32 col)
        {
            if (string.IsNullOrEmpty(s)) return;
            Game2DJpFont.Draw((px, py) => p.Rect(px - 1, py - 1, 3, 3, CEdge), s, x, y);
            Game2DJpFont.Draw(p, s, x, y, col);
        }

        private static bool Hit(Vector2 d, RectInt r) => d.x >= r.x && d.x < r.x + r.width && d.y >= r.y && d.y < r.y + r.height;
    }
}
