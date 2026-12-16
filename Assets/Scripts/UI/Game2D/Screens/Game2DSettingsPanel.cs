using System.Collections.Generic;
using GameLoop;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 設定の画面 (#85・2026-12-11・単一ページ 2 列レイアウト・docs/design/gui-needed.md #41)。
    /// 左列に画面 (明るさ・走査線・湾曲・色収差・ビネット・ノイズ・ブルーム・行間・字間)、 右列に音 (メイン・BGM・SE) とその他 (パリィ・手引きを読む・自動手引きリセット・中断セーブ) を 1 画面へ収める。
    /// 値の置き場・範囲・既定は <see cref="GameSettings"/>、 効かせるのは <see cref="Game2DSettingsApply"/>。 動かすとその場で効き、 閉じる時に保存する (次の起動でも効く)。
    /// <para>開き方: Esc (タイトル・航行・戦闘で、 ほかの窓が出ていない時) かタイトルの「SETTINGS」。 もう一度 Esc か「閉じる」で閉じる。
    /// 操作: バーを押す・引く / [−] [+] / ↑↓ 選択 / Tab 列切替 / ← → 増減 (Shift で 10 ずつ) / Enter・Space 実行。</para>
    /// <para>[手引きを読む] で全節の辞書画面を開き、 [もう一度見る] で自動手引き (<see cref="Game2DTutorial"/>) の見た印を全部消す。</para>
    /// </summary>
    public class Game2DSettingsPanel : MonoBehaviour
    {
        public Game2DModal modal;

        private static readonly GameSettings.Key[] ScreenKeys = { GameSettings.Key.Bright, GameSettings.Key.Scan, GameSettings.Key.Curve, GameSettings.Key.Chroma, GameSettings.Key.Vignette, GameSettings.Key.Noise,
                                                                  GameSettings.Key.Bloom, GameSettings.Key.LineGap, GameSettings.Key.CharGap };      // ブルーム (2026-11-17)・行間・字間 (2026-11-16)
        private static readonly GameSettings.Key[] CrtKeys = { GameSettings.Key.Scan, GameSettings.Key.Curve, GameSettings.Key.Chroma, GameSettings.Key.Vignette, GameSettings.Key.Noise, GameSettings.Key.Bloom };
        private static readonly GameSettings.Key[] SoundKeys = { GameSettings.Key.Master, GameSettings.Key.Bgm, GameSettings.Key.Se };

        private static bool IsCrispMode()
        {
            for (int i = 0; i < CrtKeys.Length; i++)
                if (GameSettings.Get(CrtKeys[i]) != 0) return false;
            return true;
        }

        private static Game2DSettingsPanel _inst;
        private ScreenDef _def;
        private bool _handbookOpen;
        private SettingsCanvas _settings;
        private readonly HandbookCanvas _handbook = new HandbookCanvas();
        private bool _lockedInput, _lockedScreen;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            if (_inst != null) { SpriteButton.UnlockInput(_inst); Game2DModal.UnlockScreenInput(_inst); }
            _inst = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Attach()
        {
            var m = FindObjectOfType<Game2DModal>();
            if (m != null && m.GetComponent<Game2DSettingsPanel>() == null) m.gameObject.AddComponent<Game2DSettingsPanel>().modal = m;
        }

        private void Awake() { _inst = this; GameHooks.ManualParrySetting = GameSettings.ManualParry; }
        private void OnDisable() { Unlock(); }
        private void OnDestroy() { Unlock(); if (_inst == this) _inst = null; }

        /// <summary>この画面が窓を使っているか。</summary>
        public bool IsShown => modal != null && _def != null && modal.IsOpen && modal.Current == _def;

        private static bool CanOpenNow()
        {
            if (Application.isBatchMode || GameHooks.BotDriving || Game2DLoadingScreen.Blocking || Game2DBoot.Busy
                || ClassSelect.ClassSelectView.IsOpen || ClassSelect.ClassSelectView.BlocksSettings
                || Battle.Game2DParryOverlay.Active
                || CombatSystem.CombatManager.Instance?.PendingDecision?.kind == CombatSystem.TurnPauseKind.LethalParry) return false;
            var gm = GameManager.Instance; if (gm == null) return true;
            var ph = gm.CurrentPhase;
            return ph == GameManager.GamePhase.Title || ph == GameManager.GamePhase.MapNavigation || ph == GameManager.GamePhase.Combat;
        }

        private static bool CanSuspendHere()
        {
            var gm = GameManager.Instance;
            return gm != null && gm.CurrentPhase == GameManager.GamePhase.MapNavigation && gm.Run != null && gm.Run.isRunActive;
        }

        private void Update()
        {
            if (modal == null) return;
            // ほかの画面 (場面の画面など) が窓を取った: こちらは閉じた扱いにする
            if (_def != null && !IsShown) { _def = null; _handbookOpen = false; Unlock(); GameSettings.Save(); }
            bool esc = Input.GetKeyDown(KeyCode.Escape);
            if (IsShown)
            {
                if (esc)
                {
                    if (_handbookOpen) { _handbookOpen = false; _settings?.ClearTransient(); Game2DSfx.Play("ui_close"); Rebuild(); return; }
                    Close(); return;
                }
                return;      // 設定・手引き辞書のキー入力は各 IModalCanvas.Keys に任せる
            }
            if (esc && !modal.IsOpen && !Game2DModal.Active && CanOpenNow()) Open();      // Active = 閉じる途中の窓も含む (同じ Esc で別の窓を閉じた直後に開かない)
        }

        /// <summary>ホーム画面の「SETTINGS」から開く (2026-11-16・<see cref="TitleMenuLayout"/>)。 Esc と同じ窓・同じ条件 (<see cref="CanOpenNow"/>・ほかの窓が出ていない)。 開いたら true。</summary>
        public static bool OpenFromMenu()
        {
            var s = _inst;
            if (s == null || s.modal == null || s.IsShown) return s != null && s.IsShown;
            if (s.modal.IsOpen || Game2DModal.Active || !CanOpenNow()) return false;
            s.Open();
            return true;
        }

        private void EnsureSettingsCanvas()
        {
            if (_settings == null) _settings = new SettingsCanvas(OpenHandbook, ResetTutorial, SuspendRun);
        }

        private void Open()
        {
            _handbookOpen = false;
            EnsureSettingsCanvas();
            _settings.Reset(CanSuspendHere());
            var gm = GameManager.Instance;
            if (gm == null || gm.CurrentPhase == GameManager.GamePhase.Title) { SpriteButton.LockInput(this); _lockedInput = true; }      // 後ろのタイトルのボタンを押さない
            Game2DModal.LockScreenInput(this); _lockedScreen = true;
            _def = Build(); modal.Open(_def);
        }

        private void Close()
        {
            if (IsShown) modal.Close();
            _def = null; _handbookOpen = false; Unlock(); GameSettings.Save();
        }

        private void Unlock()
        {
            if (_lockedInput) { SpriteButton.UnlockInput(this); _lockedInput = false; }
            if (_lockedScreen) { Game2DModal.UnlockScreenInput(this); _lockedScreen = false; }
        }

        private static void SetParry(bool manual)
        {
            int next = manual ? 1 : 0;
            if (GameSettings.Get(GameSettings.Key.Parry) == next) return;
            GameSettings.Set(GameSettings.Key.Parry, next);
            GameHooks.ManualParrySetting = GameSettings.ManualParry;
            Game2DSfx.Play("ui_click");
        }

        private void OpenHandbook()
        {
            _handbookOpen = true;
            _handbook.Reset();
            Game2DSfx.Play("ui_open");
            Rebuild();
        }

        private void ResetTutorial()
        {
            // 手引き (issue #86) の見た印を全部消す ── 次にその場面へ来た時にまた出る
            Game2DTutorial.ResetAll();
            Game2DSfx.Play("ui_click");
            modal.ShowToast("手引きの見た印を消した (その場面でまた出る)");
        }

        private void SuspendRun()
        {
            // 中断セーブ (issue #84): 航行のマップで開いた時だけ。 押せない時 (選ぶものが残っている など) は押した時に理由を出す
            var gm = GameManager.Instance;
            if (gm == null) return;
            if (!gm.SuspendAndReturnToTitle(out var why)) { modal.ShowError(why ?? "保存できない"); return; }
            Close();
        }

        private void Rebuild() { _def = Build(); modal.Replace(_def); }

        private static string Effect(GameSettings.Key k)
        {
            int v = GameSettings.Get(k);
            if (k == GameSettings.Key.Parry) return v != 0 ? "手動" : "オート";
            if (k == GameSettings.Key.Master || k == GameSettings.Key.Bgm || k == GameSettings.Key.Se) return v <= 0 ? "消音" : (v >= 100 ? "最大" : "");
            if (k == GameSettings.Key.Bright) return v == 50 ? "標準" : "標準の ×" + GameSettings.Brightness.ToString("0.00");
            if (k == GameSettings.Key.LineGap || k == GameSettings.Key.CharGap) return v == GameSettings.Defs[(int)k].def ? "標準" : "+" + v + " dot";      // 標準 = 既定の値 (行間は 1・2026-11-17)
            if (v == 0) return "切";
            int def = GameSettings.Defs[(int)k].def;
            return v == def ? "標準" : "強さ " + v + "%";
        }

        private ScreenDef Build()
        {
            if (_handbookOpen) return BuildHandbook();
            EnsureSettingsCanvas();
            _settings.SetCanSuspend(CanSuspendHere());
            var d = new ScreenDef
            {
                id = "settings_panel", jp = true, plate = true, w = 472, h = ModalJpMetrics.MaxH,
                title = "設定", sub = "動かすとすぐ効く・閉じると保存",
                canvas = _settings,
                footer = null,
            };
            d.buttons.Add(new ModalBtn { label = IsCrispMode() ? "標準 CRT" : "くっきり表示", action = "crt_preset", left = true });
            d.buttons.Add(new ModalBtn { label = "既定に戻す", action = "reset", left = true });
            d.buttons.Add(new ModalBtn { label = KeyGlyph.Esc + " 閉じる", action = "close", primary = true });
            d.onAction = (a, _) =>
            {
                if (a == "close") { Close(); return; }
                if (a == "crt_preset")
                {
                    bool toStandard = IsCrispMode();
                    foreach (var k in CrtKeys) GameSettings.Set(k, toStandard ? GameSettings.Defs[(int)k].def : 0);
                    Rebuild();
                    modal.ShowToast(toStandard ? "標準 CRT (既定 25) に戻した" : "くっきり表示 (CRT 効果をすべて切) にした");
                    return;
                }
                if (a == "reset")
                {
                    foreach (var k in ScreenKeys) GameSettings.Set(k, GameSettings.Defs[(int)k].def);
                    foreach (var k in SoundKeys) GameSettings.Set(k, GameSettings.Defs[(int)k].def);
                    Rebuild();
                    modal.ShowToast("既定に戻した");
                }
            };
            return d;
        }

        private ScreenDef BuildHandbook()
        {
            var d = new ScreenDef
            {
                id = "settings_handbook", jp = true, w = 472, h = ModalJpMetrics.MaxH, plate = true,
                title = "手引き", sub = "全 " + Game2DTutorialText.All.Length + " 節",
                canvas = _handbook,
                footer = KeyGlyph.Up + KeyGlyph.Down + " 選択・スクロール  " + KeyGlyph.Left + KeyGlyph.Right + " 切替  " + KeyGlyph.Esc + " 設定へ戻る",
            };
            d.buttons.Add(new ModalBtn { label = "設定へ戻る", action = "back", left = true });
            d.buttons.Add(new ModalBtn { label = "閉じる", action = "close", primary = true });
            d.onAction = (a, _) =>
            {
                if (a == "back") { _handbookOpen = false; _settings?.ClearTransient(); Rebuild(); return; }
                if (a == "close") { Close(); return; }
            };
            return d;
        }

        /// <summary>単一ページ 2 列 (左: 画面 9 スライダー / 右: 音 3 スライダー + その他 3〜4 操作) ＋下部詳細帯の設定キャンバス。</summary>
        private sealed class SettingsCanvas : IModalCanvas
        {
            private const int ColGap = 6, GapY = 4, DescH = 28;
            private const int SliderRowH = 15, CapSize = 13, TrackW = 96, BtnBlockW = 112;
            private const int LeftCount = 9, SoundCount = 3;
            private const int IdxParry = LeftCount + SoundCount;     // 12
            private const int IdxHandbook = IdxParry + 1;            // 13
            private const int IdxResetTut = IdxParry + 2;            // 14
            private const int IdxSuspend = IdxParry + 3;             // 15

            private struct SliderHit
            {
                public int idx, trackX, trackW;
                public GameSettings.Key key;
                public RectInt row, minus, plus, trackHit;
            }

            private struct OtherHit
            {
                public int idx;
                public RectInt row, btn0, btn1;
            }

            private readonly System.Action _onOpenHandbook, _onResetTutorial, _onSuspend;
            private bool _canSuspend;
            private int _sel;
            private int _hoverItem = -1, _hoverSub = -1;
            private int _dragIdx = -1;
            private Vector2 _lastPointer;
            private bool _hasLastPointer;
            private readonly List<SliderHit> _sliderHits = new List<SliderHit>(LeftCount + SoundCount);
            private readonly List<OtherHit> _otherHits = new List<OtherHit>(4);

            public SettingsCanvas(System.Action onOpenHandbook, System.Action onResetTutorial, System.Action onSuspend)
            {
                _onOpenHandbook = onOpenHandbook;
                _onResetTutorial = onResetTutorial;
                _onSuspend = onSuspend;
            }

            private int RightCount => SoundCount + (_canSuspend ? 4 : 3);
            private int TotalCount => LeftCount + RightCount;

            public void Reset(bool canSuspend)
            {
                _canSuspend = canSuspend;
                _sel = 0;
                ClearTransient();
            }

            public void SetCanSuspend(bool canSuspend)
            {
                _canSuspend = canSuspend;
                if (_sel >= TotalCount) _sel = TotalCount - 1;
                if (_hoverItem >= TotalCount) { _hoverItem = -1; _hoverSub = -1; }
            }

            public void ClearTransient()
            {
                _hoverItem = -1;
                _hoverSub = -1;
                _dragIdx = -1;
                _hasLastPointer = false;
            }

            private static int TextDy(int h) => (h - Game2DJpFont.Cell + 1) / 2;
            private static bool In(RectInt r, Vector2 p) => r.width > 0 && r.height > 0 && p.x >= r.x && p.x < r.x + r.width && p.y >= r.y && p.y < r.y + r.height;

            private static bool TryGetSliderKey(int idx, out GameSettings.Key key)
            {
                if (idx >= 0 && idx < LeftCount) { key = ScreenKeys[idx]; return true; }
                if (idx >= LeftCount && idx < LeftCount + SoundCount) { key = SoundKeys[idx - LeftCount]; return true; }
                key = default;
                return false;
            }

            public bool Draw(KitPix p, RectInt area, int glintTick)
            {
                _sliderHits.Clear();
                _otherHits.Clear();
                _sel = Mathf.Clamp(_sel, 0, TotalCount - 1);
                if (_hoverItem >= TotalCount) { _hoverItem = -1; _hoverSub = -1; }
                if (_dragIdx >= LeftCount + SoundCount) _dragIdx = -1;

                int colH = Mathf.Max(60, area.height - DescH - GapY);
                int topY = area.y;
                int lw = (area.width - ColGap) / 2;
                int rw = area.width - lw - ColGap;
                int lx = area.x;
                int rx = lx + lw + ColGap;
                int descY = topY + colH + GapY;

                int activeIdx = _dragIdx >= 0 ? _dragIdx : (_hoverItem >= 0 ? _hoverItem : _sel);
                bool leftFocused = _sel < LeftCount;

                // ── 左列: 画面 (9 スライダー) ──
                p.SubPane(lx, topY, lw, colH, Game2DKit.Dark, leftFocused ? Game2DKit.K5bGoldHi : Game2DKit.K5bGoldDim);
                Game2DJpFont.Draw(p, "画面", lx + 6, topY + 3, activeIdx < LeftCount ? Game2DKit.Gold : Game2DKit.Ivory);
                p.Rect(lx + 5, topY + 15, lw - 10, 1, Game2DKit.K5bGoldDim);
                for (int i = 0; i < ScreenKeys.Length; i++)
                    DrawSliderRow(p, i, ScreenKeys[i], lx, lw, topY + 18 + i * SliderRowH, activeIdx);

                // ── 右列: 音 (3 スライダー) + その他 (3〜4 操作) ──
                p.SubPane(rx, topY, rw, colH, Game2DKit.Dark, !leftFocused ? Game2DKit.K5bGoldHi : Game2DKit.K5bGoldDim);
                Game2DJpFont.Draw(p, "音", rx + 6, topY + 3, activeIdx >= LeftCount && activeIdx < IdxParry ? Game2DKit.Gold : Game2DKit.Ivory);
                p.Rect(rx + 5, topY + 15, rw - 10, 1, Game2DKit.K5bGoldDim);
                for (int i = 0; i < SoundKeys.Length; i++)
                    DrawSliderRow(p, LeftCount + i, SoundKeys[i], rx, rw, topY + 18 + i * SliderRowH, activeIdx);

                Game2DJpFont.Draw(p, "その他", rx + 6, topY + 67, activeIdx >= IdxParry ? Game2DKit.Gold : Game2DKit.Ivory);
                p.Rect(rx + 5, topY + 79, rw - 10, 1, Game2DKit.K5bGoldDim);

                int btnH = _canSuspend ? 18 : 19;
                int pitch = _canSuspend ? 19 : 22;
                int oy = topY + (_canSuspend ? 83 : 85);
                int btnX = rx + rw - 5 - BtnBlockW;

                DrawParryRow(p, rx, rw, oy, btnX, BtnBlockW, btnH, activeIdx);
                DrawActionRow(p, IdxHandbook, "手引き", "手引きを読む", rx, rw, oy + pitch, btnX, BtnBlockW, btnH, activeIdx);
                DrawActionRow(p, IdxResetTut, "自動手引き", "もう一度見る", rx, rw, oy + pitch * 2, btnX, BtnBlockW, btnH, activeIdx);
                if (_canSuspend)
                    DrawActionRow(p, IdxSuspend, "このラン", "中断して終える", rx, rw, oy + pitch * 3, btnX, BtnBlockW, btnH, activeIdx);

                // ── 下部コンテキスト詳細帯 ──
                DrawInfoStrip(p, area.x, descY, area.width, DescH, activeIdx);
                return false;
            }

            private void DrawSliderRow(KitPix p, int idx, GameSettings.Key key, int colX, int colW, int ry, int activeIdx)
            {
                var def = GameSettings.Defs[(int)key];
                int v = GameSettings.Get(key);
                bool sel = idx == _sel;
                bool hv = idx == _hoverItem;
                bool drag = idx == _dragIdx;
                bool active = idx == activeIdx;

                int nameX = colX + 7;
                int minusX = colX + 52;
                int tx = colX + 69;
                int plusX = tx + TrackW + 4;
                int valRight = colX + colW - 5;
                int ty = ry + TextDy(SliderRowH);
                int cy = ry + SliderRowH / 2;

                var rowR = new RectInt(colX + 2, ry, colW - 4, SliderRowH);
                var minusR = new RectInt(minusX, ry + 1, CapSize, CapSize);
                var plusR = new RectInt(plusX, ry + 1, CapSize, CapSize);
                var trackHit = new RectInt(tx - 3, ry, TrackW + 6, SliderRowH);
                _sliderHits.Add(new SliderHit { idx = idx, key = key, row = rowR, minus = minusR, plus = plusR, trackHit = trackHit, trackX = tx, trackW = TrackW });

                if (active || sel)
                {
                    p.Rect(colX + 3, ry, colW - 6, SliderRowH, active ? Game2DKit.Band : Game2DKit.OffBody);
                    p.Rect(colX + 3, ry, 2, SliderRowH, sel ? Game2DKit.Gold : Game2DKit.K5bGoldMid);
                }

                var nameCol = active ? Game2DKit.Amber : sel ? Game2DKit.Ink : Game2DKit.Ivory;
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(def.name, minusX - nameX - 2), nameX, ty, nameCol);

                float ratio = def.max > def.min ? (float)(v - def.min) / (def.max - def.min) : 0f;
                bool isOffFx = Effect(key) == "切";
                p.SliderTrack(tx, cy, TrackW, ratio, active || drag, active || drag || !isOffFx);

                if (active)
                {
                    bool minOff = v <= def.min;
                    bool maxOff = v >= def.max;
                    DrawStepCap(p, minusR, false, hv && _hoverSub == 0 && !minOff, minOff);
                    DrawStepCap(p, plusR, true, hv && _hoverSub == 1 && !maxOff, maxOff);
                }

                if (isOffFx)
                {
                    Game2DJpFont.Draw(p, "切", valRight - Game2DJpFont.Width("切"), ty, active ? Game2DKit.Dim : Game2DKit.Faint);
                }
                else
                {
                    string num = v.ToString();
                    bool lit = v > def.min || key == GameSettings.Key.LineGap || key == GameSettings.Key.CharGap;
                    var numCol = active ? Game2DKit.K5bAmberHi : lit ? Game2DKit.Gold : Game2DKit.Dim;
                    Game2DJpFont.Draw(p, num, valRight - Game2DJpFont.Width(num), ty, numCol);
                }
            }

            private static void DrawStepCap(KitPix p, RectInt r, bool plus, bool hot, bool off)
            {
                p.DrawK5bMiniCap(r, hot, off);
                var symCol = off ? Game2DKit.Faint : hot ? Game2DKit.Ivory : Game2DKit.Ink;
                int cy = r.y + r.height / 2;
                p.Rect(r.x + 4, cy, 5, 1, symCol);
                if (plus) p.Rect(r.x + 6, cy - 2, 1, 5, symCol);
            }

            private void DrawParryRow(KitPix p, int rx, int rw, int by, int btnX, int blockW, int btnH, int activeIdx)
            {
                const int SegGap = 4;
                int segW = (blockW - SegGap) / 2;
                var b0 = new RectInt(btnX, by, segW, btnH);
                var b1 = new RectInt(btnX + segW + SegGap, by, blockW - segW - SegGap, btnH);
                var rowR = new RectInt(rx + 2, by, rw - 4, btnH);
                _otherHits.Add(new OtherHit { idx = IdxParry, row = rowR, btn0 = b0, btn1 = b1 });

                bool sel = _sel == IdxParry;
                bool hv = _hoverItem == IdxParry;
                bool active = activeIdx == IdxParry;
                if (active || sel)
                {
                    p.Rect(rx + 3, by, rw - 6, btnH, active ? Game2DKit.Band : Game2DKit.OffBody);
                    p.Rect(rx + 3, by, 2, btnH, sel ? Game2DKit.Gold : Game2DKit.K5bGoldMid);
                }

                var nameCol = active ? Game2DKit.Amber : sel ? Game2DKit.Ink : Game2DKit.Ivory;
                Game2DJpFont.Draw(p, Game2DJpFont.Clip("パリィ", btnX - (rx + 7) - 3), rx + 7, by + TextDy(btnH), nameCol);

                bool manual = GameSettings.ManualParry;
                DrawToggleCap(p, b0, "手動", manual, hv && _hoverSub == 0);
                DrawToggleCap(p, b1, "オート", !manual, hv && _hoverSub == 1);
            }

            private static void DrawToggleCap(KitPix p, RectInt b, string label, bool on, bool hover)
            {
                p.PlateB(b, on, hover, false);
                var tc = on ? Game2DKit.K5bAmberHi : hover ? Game2DKit.Ivory : Game2DKit.Ink;
                string clip = Game2DJpFont.Clip(label, b.width - 8);
                Game2DJpFont.Draw(p, clip, b.x + (b.width - Game2DJpFont.Width(clip)) / 2, b.y + TextDy(b.height), tc);
            }

            private void DrawActionRow(KitPix p, int idx, string label, string btnLabel, int rx, int rw, int by, int btnX, int blockW, int btnH, int activeIdx)
            {
                var b = new RectInt(btnX, by, blockW, btnH);
                var rowR = new RectInt(rx + 2, by, rw - 4, btnH);
                _otherHits.Add(new OtherHit { idx = idx, row = rowR, btn0 = b });

                bool sel = _sel == idx;
                bool hv = _hoverItem == idx;
                bool active = activeIdx == idx;
                if (active || sel)
                {
                    p.Rect(rx + 3, by, rw - 6, btnH, active ? Game2DKit.Band : Game2DKit.OffBody);
                    p.Rect(rx + 3, by, 2, btnH, sel ? Game2DKit.Gold : Game2DKit.K5bGoldMid);
                }

                var nameCol = active ? Game2DKit.Amber : sel ? Game2DKit.Ink : Game2DKit.Ivory;
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(label, btnX - (rx + 7) - 3), rx + 7, by + TextDy(btnH), nameCol);

                bool bHot = (hv && _hoverSub == 0) || (sel && _hoverItem < 0);
                var body = bHot ? new Color32(0x3e, 0x33, 0x24, 255) : new Color32(0x33, 0x2a, 0x1f, 255);
                var hi = bHot ? Game2DKit.Amber : new Color32(0xb2, 0xa0, 0x82, 255);
                p.PlateB(b.x, b.y, b.width, b.height, body, hi, Game2DKit.PlateLo, 2);
                var tc = bHot ? Game2DKit.Ivory : Game2DKit.Ink;
                string clip = Game2DJpFont.Clip(btnLabel, b.width - 8);
                Game2DJpFont.Draw(p, clip, b.x + (b.width - Game2DJpFont.Width(clip)) / 2, b.y + TextDy(b.height), tc);
            }

            private static void DrawInfoStrip(KitPix p, int x, int y, int w, int h, int idx)
            {
                p.SubPane(x, y, w, h, Game2DKit.OffBody, Game2DKit.K5bGoldMid);
                int tx = x + 6, maxW = w - 12;
                int y1 = y + 3, y2 = y + 15;

                string title, status, desc;
                Color32 statusCol = Game2DKit.Ink;

                if (TryGetSliderKey(idx, out var key))
                {
                    var def = GameSettings.Defs[(int)key];
                    int v = GameSettings.Get(key);
                    string eff = Effect(key);
                    title = def.name;
                    if (key == GameSettings.Key.Master || key == GameSettings.Key.Bgm || key == GameSettings.Key.Se)
                    {
                        status = v + "%" + (eff.Length > 0 ? " (" + eff + ")" : "");
                    }
                    else if (eff == "切")
                    {
                        status = "切";
                        statusCol = Game2DKit.Dim;
                    }
                    else
                    {
                        status = eff.Length > 0 ? v + " (" + eff + ")" : v.ToString();
                    }
                    desc = def.desc + " (" + def.min + "〜" + def.max + "・既定 " + def.def + ")";
                }
                else if (idx == IdxParry)
                {
                    bool manual = GameSettings.ManualParry;
                    title = "パリィ";
                    status = manual ? "手動 ── 致死攻撃を手動タイミングで回避" : "オート ── 致死攻撃を確率で自動回避";
                    desc = GameSettings.Defs[(int)GameSettings.Key.Parry].desc;
                }
                else if (idx == IdxHandbook)
                {
                    title = "手引き";
                    status = "全 " + Game2DTutorialText.All.Length + " 節を目次から自由に読む";
                    desc = "押すか Enter で手引き辞書を開く。";
                }
                else if (idx == IdxResetTut)
                {
                    title = "自動手引き";
                    status = "見た印を消す。 その場面でまた出る";
                    desc = "各場面で自動表示される手引きを最初から見直す。";
                }
                else
                {
                    title = "このラン";
                    status = "中断して保存し、 タイトルへ戻る";
                    desc = "航行マップ中のみ実行できる。 次回タイトルから再開可能。";
                }

                int tw = Game2DJpFont.Draw(p, title, tx, y1, Game2DKit.Gold);
                int sx = tx + tw + 8;
                int remW = x + w - 6 - sx;
                if (remW > 8 && !string.IsNullOrEmpty(status))
                    Game2DJpFont.Draw(p, Game2DJpFont.Clip(status, remW), sx, y1, statusCol);
                if (!string.IsNullOrEmpty(desc))
                    Game2DJpFont.Draw(p, Game2DJpFont.Clip(desc, maxW), tx, y2, Game2DKit.Ink);
            }

            public void DrawOverlay(KitPix p) { }

            public bool Pointer(Vector2 local, bool inside, bool click)
            {
                if (_dragIdx >= 0)
                {
                    if (!Input.GetMouseButton(0))
                    {
                        _dragIdx = -1;
                        if (inside) { _lastPointer = local; _hasLastPointer = true; }
                        return true;
                    }
                    if (!inside) return false;
                    _lastPointer = local;
                    _hasLastPointer = true;
                    return SetSliderFromX(_dragIdx, local.x);
                }

                if (!inside)
                {
                    _hasLastPointer = false;
                    if (_hoverItem >= 0 || _hoverSub >= 0) { _hoverItem = -1; _hoverSub = -1; return true; }
                    return false;
                }

                bool moved = !_hasLastPointer || (local - _lastPointer).sqrMagnitude > 0.25f;
                if (moved) { _lastPointer = local; _hasLastPointer = true; }

                bool dirty = false;
                if (moved || click)
                {
                    int hv = -1, hsub = -1;
                    for (int i = 0; i < _sliderHits.Count; i++)
                    {
                        var h = _sliderHits[i];
                        if (In(h.minus, local)) { hv = h.idx; hsub = 0; break; }
                        if (In(h.plus, local)) { hv = h.idx; hsub = 1; break; }
                        if (In(h.row, local)) { hv = h.idx; hsub = -1; break; }
                    }
                    if (hv < 0)
                    {
                        for (int i = 0; i < _otherHits.Count; i++)
                        {
                            var h = _otherHits[i];
                            if (In(h.btn0, local)) { hv = h.idx; hsub = 0; break; }
                            if (In(h.btn1, local)) { hv = h.idx; hsub = 1; break; }
                            if (In(h.row, local)) { hv = h.idx; hsub = -1; break; }
                        }
                    }
                    if (hv != _hoverItem || hsub != _hoverSub)
                    {
                        if (!click && ((hv >= 0 && hv != _hoverItem) || (hsub >= 0 && hsub != _hoverSub)))
                            Game2DSfx.Play("ui_hover", 0.5f);
                        _hoverItem = hv;
                        _hoverSub = hsub;
                        dirty = true;
                    }
                }

                if (!click) return dirty;

                bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                for (int i = 0; i < _sliderHits.Count; i++)
                {
                    var h = _sliderHits[i];
                    if (In(h.minus, local))
                    {
                        _sel = h.idx;
                        StepSlider(h.key, shift ? -10 : -1);
                        return true;
                    }
                    if (In(h.plus, local))
                    {
                        _sel = h.idx;
                        StepSlider(h.key, shift ? 10 : 1);
                        return true;
                    }
                    if (In(h.trackHit, local))
                    {
                        _sel = h.idx;
                        _dragIdx = h.idx;
                        Game2DSfx.Play("ui_click");
                        SetSliderFromX(h.idx, local.x);
                        return true;
                    }
                    if (In(h.row, local))
                    {
                        if (_sel != h.idx) { _sel = h.idx; Game2DSfx.Play("ui_click"); return true; }
                        return dirty;
                    }
                }

                for (int i = 0; i < _otherHits.Count; i++)
                {
                    var h = _otherHits[i];
                    if (h.idx == IdxParry)
                    {
                        if (In(h.btn0, local)) { _sel = IdxParry; SetParry(true); return true; }
                        if (In(h.btn1, local)) { _sel = IdxParry; SetParry(false); return true; }
                        if (In(h.row, local))
                        {
                            if (_sel != IdxParry) { _sel = IdxParry; Game2DSfx.Play("ui_click"); return true; }
                            return dirty;
                        }
                    }
                    else
                    {
                        if (In(h.btn0, local)) { _sel = h.idx; TriggerAction(h.idx); return true; }
                        if (In(h.row, local))
                        {
                            if (_sel != h.idx) { _sel = h.idx; Game2DSfx.Play("ui_click"); return true; }
                            return dirty;
                        }
                    }
                }

                return dirty;
            }

            public bool Keys()
            {
                bool up = Input.GetKeyDown(KeyCode.UpArrow);
                bool dn = Input.GetKeyDown(KeyCode.DownArrow);
                bool lf = Input.GetKeyDown(KeyCode.LeftArrow);
                bool rt = Input.GetKeyDown(KeyCode.RightArrow);
                bool tab = Input.GetKeyDown(KeyCode.Tab);
                bool enter = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
                bool space = Input.GetKeyDown(KeyCode.Space);

                if (tab)
                {
                    _hoverItem = -1; _hoverSub = -1;
                    if (_sel < LeftCount) _sel = LeftCount + Mathf.Clamp(_sel, 0, RightCount - 1);
                    else _sel = Mathf.Clamp(_sel - LeftCount, 0, LeftCount - 1);
                    Game2DSfx.Play("ui_hover", 0.7f);
                    return true;
                }

                if (up || dn)
                {
                    _hoverItem = -1; _hoverSub = -1;
                    int delta = up ? -1 : 1;
                    if (_sel < LeftCount) _sel = (_sel + delta + LeftCount) % LeftCount;
                    else _sel = LeftCount + ((_sel - LeftCount + delta + RightCount) % RightCount);
                    Game2DSfx.Play("ui_hover", 0.7f);
                    return true;
                }

                if (lf || rt)
                {
                    bool hadHover = _hoverItem >= 0 || _hoverSub >= 0;
                    _hoverItem = -1; _hoverSub = -1;
                    if (TryGetSliderKey(_sel, out var key))
                    {
                        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                        return StepSlider(key, (lf ? -1 : 1) * (shift ? 10 : 1)) || hadHover;
                    }
                    if (_sel == IdxParry)
                    {
                        bool prev = GameSettings.ManualParry;
                        SetParry(lf);
                        return GameSettings.ManualParry != prev || hadHover;
                    }
                    return hadHover;
                }

                if (enter || space)
                {
                    if (space) GameManager.ScreenUsedSpaceFrame = Time.frameCount;
                    _hoverItem = -1; _hoverSub = -1;
                    if (_sel == IdxParry) { SetParry(!GameSettings.ManualParry); return true; }
                    if (_sel >= IdxHandbook && _sel < TotalCount) { TriggerAction(_sel); return true; }
                }

                return false;
            }

            private static bool StepSlider(GameSettings.Key key, int delta)
            {
                int before = GameSettings.Get(key);
                GameSettings.Set(key, before + delta);
                if (GameSettings.Get(key) == before) return false;
                Game2DSfx.Play("ui_click");
                return true;
            }

            private bool SetSliderFromX(int idx, float localX)
            {
                for (int i = 0; i < _sliderHits.Count; i++)
                {
                    var h = _sliderHits[i];
                    if (h.idx != idx) continue;
                    var def = GameSettings.Defs[(int)h.key];
                    float u = Mathf.Clamp01((localX - h.trackX) / Mathf.Max(1f, h.trackW));
                    int target = Mathf.Clamp(def.min + Mathf.RoundToInt(u * (def.max - def.min)), def.min, def.max);
                    int before = GameSettings.Get(h.key);
                    if (target == before) return false;
                    GameSettings.Set(h.key, target);
                    return true;
                }
                return false;
            }

            private void TriggerAction(int idx)
            {
                if (idx == IdxHandbook) _onOpenHandbook?.Invoke();
                else if (idx == IdxResetTut) _onResetTutorial?.Invoke();
                else if (idx == IdxSuspend) _onSuspend?.Invoke();
            }
        }

        /// <summary>設定モーダル内の全節手引き辞書キャンバス (<see cref="Game2DTutorialText.All"/> を目次＋本文で閲覧)。</summary>
        private sealed class HandbookCanvas : IModalCanvas
        {
            private const int ListW = 132, RowH = 15, Pad = 6;
            private int _sel, _listTop, _scroll, _hoverRow = -1, _lastRows = 10, _lastBodyLines = 10, _lastBodyW = 280;
            private bool _focusBody;
            private RectInt _listRect, _bodyRect;
            private readonly List<(RectInt r, int idx)> _rowHits = new List<(RectInt, int)>();
            private Game2DTutorialText.Entry _cacheEntry; private int _cacheW = -1, _cacheAdv = -1;
            private List<Game2DTutorialText.ReaderLine> _cacheLines;

            public void Reset() { _sel = 0; _listTop = 0; _scroll = 0; _hoverRow = -1; _focusBody = false; }

            private List<Game2DTutorialText.ReaderLine> LinesOf(Game2DTutorialText.Entry e, int w)
            {
                int adv = Game2DJpFont.Advance('あ');
                if (_cacheLines == null || _cacheEntry != e || _cacheW != w || _cacheAdv != adv)
                {
                    _cacheLines = Game2DTutorialText.BuildReaderLines(e, w);
                    _cacheEntry = e; _cacheW = w; _cacheAdv = adv;
                }
                return _cacheLines;
            }

            private int MaxScroll()
            {
                var all = Game2DTutorialText.All;
                if (all.Length == 0) return 0;
                var cur = all[Mathf.Clamp(_sel, 0, all.Length - 1)];
                return Mathf.Max(0, LinesOf(cur, _lastBodyW).Count - _lastBodyLines);
            }

            public bool Draw(KitPix p, RectInt area, int glintTick)
            {
                _rowHits.Clear();
                var all = Game2DTutorialText.All;
                int n = all.Length, LH = Game2DJpFont.LineH;
                _sel = Mathf.Clamp(_sel, 0, Mathf.Max(0, n - 1));

                // 左: 節の目次
                _listRect = new RectInt(area.x, area.y, ListW, area.height);
                p.SubPane(_listRect.x, _listRect.y, _listRect.width, _listRect.height, Game2DKit.Dark, !_focusBody ? Game2DKit.K5bGoldHi : Game2DKit.K5bGoldDim);
                int rows = Mathf.Max(1, (_listRect.height - 6) / RowH);
                _lastRows = rows;
                if (_sel < _listTop) _listTop = _sel; else if (_sel >= _listTop + rows) _listTop = _sel - rows + 1;
                _listTop = Mathf.Clamp(_listTop, 0, Mathf.Max(0, n - rows));
                for (int i = 0; i < rows && _listTop + i < n; i++)
                {
                    int k = _listTop + i, ry = _listRect.y + 3 + i * RowH;
                    var rr = new RectInt(_listRect.x + 2, ry, _listRect.width - 9, RowH);
                    _rowHits.Add((rr, k));
                    bool sel = k == _sel, hv = k == _hoverRow;
                    if (sel)
                    {
                        p.Rect(rr.x, rr.y, rr.width, rr.height, _focusBody ? Game2DKit.OffBody : Game2DKit.Band);
                        p.Rect(rr.x, rr.y, 2, rr.height, _focusBody ? Game2DKit.Dim : Game2DKit.Gold);
                    }
                    else if (hv) p.Rect(rr.x, rr.y, rr.width, rr.height, Game2DKit.OffBody);
                    var col = sel ? (_focusBody ? Game2DKit.Ivory : Game2DKit.Ink) : hv ? Game2DKit.Ink : Game2DKit.Dim;
                    Game2DJpFont.Draw(p, Game2DJpFont.Clip(all[k].title, rr.width - 8), rr.x + 5, ry + (RowH - Game2DJpFont.Cell + 1) / 2, col);
                }
                if (n > rows) Scrollbar(p, _listRect.xMax - 4, _listRect.y + 4, _listRect.yMax - 4, n, rows, _listTop, !_focusBody);

                // 右: 選んだ節の全文
                int rx = _listRect.xMax + 4, rw = area.xMax - rx;
                _bodyRect = new RectInt(rx, area.y, rw, area.height);
                p.SubPane(_bodyRect.x, _bodyRect.y, _bodyRect.width, _bodyRect.height, Game2DKit.Dark, _focusBody ? Game2DKit.K5bGoldHi : Game2DKit.K5bGoldDim);
                if (n == 0) return false;
                var cur = all[_sel];
                int bw = rw - Pad * 2 - 6;
                _lastBodyW = bw;
                string mark = (_sel + 1) + "/" + n;
                int mw = Game2DJpFont.Width(mark);
                Game2DJpFont.Draw(p, Game2DJpFont.Clip(cur.title, bw - mw - 6), rx + Pad, area.y + 4, Game2DKit.Ivory);
                Game2DJpFont.Draw(p, mark, _bodyRect.xMax - Pad - mw, area.y + 4, Game2DKit.Dim);
                p.Rect(rx + Pad, area.y + 18, rw - Pad * 2, 1, Game2DKit.K5bGoldDim);

                int top = area.y + 22, bot = area.yMax - 4;
                int nl = Mathf.Max(1, (bot - top) / LH);
                _lastBodyLines = nl;
                var lines = LinesOf(cur, bw);
                _scroll = Mathf.Clamp(_scroll, 0, Mathf.Max(0, lines.Count - nl));
                for (int i = 0; i < nl && _scroll + i < lines.Count; i++)
                {
                    var ln = lines[_scroll + i];
                    if (string.IsNullOrEmpty(ln.text)) continue;
                    int ly = top + i * LH;
                    if (ln.dim || ln.em == null) { Game2DJpFont.Draw(p, ln.text, rx + Pad, ly, ln.dim ? Game2DKit.Dim : Game2DKit.Ink); continue; }
                    int cx = rx + Pad, j = 0, len = ln.text.Length;
                    while (j < len)
                    {
                        bool on = j < ln.em.Length && ln.em[j];
                        int k2 = j + 1;
                        while (k2 < len && (k2 < ln.em.Length && ln.em[k2]) == on) k2++;
                        cx += Game2DJpFont.Draw(p, ln.text.Substring(j, k2 - j), cx, ly, on ? Game2DKit.Gold : Game2DKit.Ink);
                        j = k2;
                    }
                }
                if (lines.Count > nl) Scrollbar(p, _bodyRect.xMax - 4, top, bot - 1, lines.Count, nl, _scroll, _focusBody);
                return false;
            }

            public void DrawOverlay(KitPix p) { }

            public bool Pointer(Vector2 local, bool inside, bool click)
            {
                bool dirty = false;
                int hv = -1;
                if (inside)
                    for (int i = 0; i < _rowHits.Count; i++)
                        if (In(_rowHits[i].r, local)) { hv = _rowHits[i].idx; break; }
                if (hv != _hoverRow)
                {
                    if (hv >= 0) Game2DSfx.Play("ui_hover", 0.5f);
                    _hoverRow = hv; dirty = true;
                }
                float wheel = inside ? Input.mouseScrollDelta.y : 0f;
                if (Mathf.Abs(wheel) > 0.01f)
                {
                    int dir = wheel > 0 ? -1 : 1;
                    int n = Game2DTutorialText.All.Length;
                    if (In(_listRect, local) && n > 0)
                    {
                        int s = Mathf.Clamp(_sel + dir, 0, n - 1);
                        if (s != _sel) { _sel = s; _scroll = 0; _focusBody = false; dirty = true; }
                    }
                    else
                    {
                        int ns = Mathf.Clamp(_scroll + dir * 2, 0, MaxScroll());
                        if (ns != _scroll) { _scroll = ns; dirty = true; }
                    }
                }
                if (!click || !inside) return dirty;
                if (hv >= 0)
                {
                    if (_sel != hv) { _sel = hv; _scroll = 0; }
                    _focusBody = false; Game2DSfx.Play("ui_click"); return true;
                }
                if (In(_bodyRect, local) && !_focusBody)
                {
                    _focusBody = true; Game2DSfx.Play("ui_click"); return true;
                }
                return dirty;
            }

            public bool Keys()
            {
                int n = Game2DTutorialText.All.Length;
                if (n == 0) return false;
                bool up = Input.GetKeyDown(KeyCode.UpArrow), dn = Input.GetKeyDown(KeyCode.DownArrow);
                bool lf = Input.GetKeyDown(KeyCode.LeftArrow), rt = Input.GetKeyDown(KeyCode.RightArrow);
                bool pu = Input.GetKeyDown(KeyCode.PageUp), pd = Input.GetKeyDown(KeyCode.PageDown);
                bool ok = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter);
                if (_focusBody)
                {
                    if (lf) { _focusBody = false; Game2DSfx.Play("ui_click"); return true; }
                    int max = MaxScroll();
                    if (up || dn) { int ns = Mathf.Clamp(_scroll + (up ? -1 : 1), 0, max); if (ns != _scroll) { _scroll = ns; return true; } return false; }
                    if (pu || pd) { int ns = Mathf.Clamp(_scroll + (pu ? -1 : 1) * Mathf.Max(1, _lastBodyLines - 1), 0, max); if (ns != _scroll) { _scroll = ns; return true; } return false; }
                    return false;
                }
                if (rt || ok) { _focusBody = true; Game2DSfx.Play("ui_click"); return true; }
                if (up || dn || pu || pd)
                {
                    int step = pu || pd ? Mathf.Max(1, _lastRows - 1) : 1;
                    int s = Mathf.Clamp(_sel + ((up || pu) ? -step : step), 0, n - 1);
                    if (s != _sel) { _sel = s; _scroll = 0; Game2DSfx.Play("ui_hover", 0.7f); return true; }
                }
                return false;
            }

            private static bool In(RectInt r, Vector2 p) => p.x >= r.x && p.x < r.x + r.width && p.y >= r.y && p.y < r.y + r.height;

            private static void Scrollbar(KitPix p, int x, int y0, int y1, int total, int view, int pos, bool active)
            {
                int len = y1 - y0 + 1;
                if (len <= 0) return;
                p.ScrollBar(x - 1, y0, 3, len, pos, view, total, active);
            }
        }
    }
}
