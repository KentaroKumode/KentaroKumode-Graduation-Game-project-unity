using GameLoop;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 設定の画面 (#85・<b>仮置き</b>・2026-11-11・docs/design/gui-needed.md #41)。 共通の板のモーダルに、 値ごとのスライダーを並べる。
    /// 頁: 画面 (明るさ・走査線・湾曲・色収差・ビネット・ノイズ・ブルーム・行間・字間) / 音 (メイン・BGM・SE)。 値の置き場・範囲・既定は <see cref="GameSettings"/>、
    /// 効かせるのは <see cref="Game2DSettingsApply"/>。 動かすとその場で効き、 閉じる時に保存する (次の起動でも効く)。
    /// <para>開き方: Esc (タイトル・航行・戦闘で、 ほかの窓が出ていない時)。 もう一度 Esc か「閉じる」で閉じる。
    /// 操作: バーを押す・引く / 選んだ行を [−] [+] か ← → (Shift で 10 ずつ)。 タイトルにはまだ設定のボタンの絵が無いので Esc だけ。</para>
    /// <para>[手引きをもう一度] は手引き (<see cref="Game2DTutorial"/>・issue #86) の見た印を全部消す。</para>
    /// </summary>
    public class Game2DSettingsPanel : MonoBehaviour
    {
        public Game2DModal modal;

        private static readonly GameSettings.Key[] ScreenKeys = { GameSettings.Key.Bright, GameSettings.Key.Scan, GameSettings.Key.Curve, GameSettings.Key.Chroma, GameSettings.Key.Vignette, GameSettings.Key.Noise,
                                                                  GameSettings.Key.Bloom, GameSettings.Key.LineGap, GameSettings.Key.CharGap };      // ブルーム (2026-11-17)・行間・字間 (2026-11-16)
        private static readonly GameSettings.Key[] SoundKeys = { GameSettings.Key.Master, GameSettings.Key.Bgm, GameSettings.Key.Se, GameSettings.Key.Parry };

        private static Game2DSettingsPanel _inst;
        private ScreenDef _def;
        private int _page;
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
                || Battle.Game2DParryOverlay.Active
                || CombatSystem.CombatManager.Instance?.PendingDecision?.kind == CombatSystem.TurnPauseKind.LethalParry) return false;
            var gm = GameManager.Instance; if (gm == null) return true;
            var ph = gm.CurrentPhase;
            return ph == GameManager.GamePhase.Title || ph == GameManager.GamePhase.MapNavigation || ph == GameManager.GamePhase.Combat;
        }

        private void Update()
        {
            if (modal == null) return;
            // ほかの画面 (場面の画面など) が窓を取った: こちらは閉じた扱いにする
            if (_def != null && !IsShown) { _def = null; Unlock(); GameSettings.Save(); }
            bool esc = Input.GetKeyDown(KeyCode.Escape);
            if (IsShown)
            {
                if (esc) { Close(); return; }
                bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                if (Input.GetKeyDown(KeyCode.LeftArrow)) Step(modal.Selected, shift ? -10 : -1);
                else if (Input.GetKeyDown(KeyCode.RightArrow)) Step(modal.Selected, shift ? 10 : 1);
                return;
            }
            if (esc && !modal.IsOpen && !Game2DModal.Active && CanOpenNow()) Open();      // Active = 閉じる途中の窓も含む (同じ Esc で別の窓を閉じた直後に開かない)
        }

        private GameSettings.Key[] Keys => _page == 0 ? ScreenKeys : _page == 1 ? SoundKeys : new GameSettings.Key[0];

        /// <summary>項目の束 (画面の頁): 液晶の効果・文字。 明るさと音は束なし。</summary>
        private static string GroupOf(GameSettings.Key k)
            => k == GameSettings.Key.LineGap || k == GameSettings.Key.CharGap ? "文字"
             : k == GameSettings.Key.Scan || k == GameSettings.Key.Curve || k == GameSettings.Key.Chroma || k == GameSettings.Key.Vignette || k == GameSettings.Key.Noise || k == GameSettings.Key.Bloom ? "液晶の効果" : null;

        /// <summary>ホーム画面の「SETTINGS」から開く (2026-11-16・<see cref="TitleMenuLayout"/>)。 Esc と同じ窓・同じ条件 (<see cref="CanOpenNow"/>・ほかの窓が出ていない)。 開いたら true。</summary>
        public static bool OpenFromMenu()
        {
            var s = _inst;
            if (s == null || s.modal == null || s.IsShown) return s != null && s.IsShown;
            if (s.modal.IsOpen || Game2DModal.Active || !CanOpenNow()) return false;
            s.Open();
            return true;
        }

        private void Open()
        {
            _page = 0;
            var gm = GameManager.Instance;
            if (gm == null || gm.CurrentPhase == GameManager.GamePhase.Title) { SpriteButton.LockInput(this); _lockedInput = true; }      // 後ろのタイトルのボタンを押さない
            Game2DModal.LockScreenInput(this); _lockedScreen = true;
            _def = Build(); modal.Open(_def);
        }

        private void Close()
        {
            if (IsShown) modal.Close();
            _def = null; Unlock(); GameSettings.Save();
        }

        private void Unlock()
        {
            if (_lockedInput) { SpriteButton.UnlockInput(this); _lockedInput = false; }
            if (_lockedScreen) { Game2DModal.UnlockScreenInput(this); _lockedScreen = false; }
        }

        private void Step(int row, int delta)
        {
            var keys = Keys; if (row < 0 || row >= keys.Length) return;
            GameSettings.Set(keys[row], GameSettings.Get(keys[row]) + delta);
            GameHooks.ManualParrySetting = GameSettings.ManualParry;
            Game2DSfx.Play("ui_click");
            Rebuild();
        }

        private void Rebuild() { _def = Build(); modal.Replace(_def); }

        private static string Effect(GameSettings.Key k)
        {
            int v = GameSettings.Get(k);
            if (k == GameSettings.Key.Parry) return v != 0 ? "手動" : "オート";
            if (k == GameSettings.Key.Master || k == GameSettings.Key.Bgm || k == GameSettings.Key.Se) return v >= 100 ? "最大" : "";
            if (k == GameSettings.Key.Bright) return v == 50 ? "標準" : "標準の ×" + GameSettings.Brightness.ToString("0.00");
            if (k == GameSettings.Key.LineGap || k == GameSettings.Key.CharGap) return v == GameSettings.Defs[(int)k].def ? "標準" : "+" + v + " dot";      // 標準 = 既定の値 (行間は 1・2026-11-17)
            if (v == 0) return "切";
            return v == 50 ? "標準" : "標準の ×" + GameSettings.FxScale(k).ToString("0.00");
        }

        private ScreenDef Build()
        {
            var keys = Keys;
            // 板の窓 (2026-12-07): 行き先は上の札 (画面・音・その他)・項目は束ねる・増減は選んだ行の溝の両端に付く。 高さは 3 頁とも同じ (札を替えても窓が動かない)
            var d = new ScreenDef
            {
                id = "settings_panel", jp = true, w = 472, h = ModalJpMetrics.MaxH, cols = 1, rowH = _page == 2 ? 0 : 13, plate = true,
                sliders = _page != 2, sliderNoTicks = true, segments = _page == 2, sliderNameW = 120, segW = 112,
                topTabs = new[] { "画面", "音", "その他" }, topTabActs = new[] { "page0", "page1", "page2" }, topTab = _page,
            };
            d.head.Add(new HeadSeg { value = "動かすとすぐ効く。 閉じると保存する", tone = Game2DKit.Dim });
            foreach (var k in keys)
            {
                var def = GameSettings.Defs[(int)k]; int v = GameSettings.Get(k);
                d.Items.Add(new ModalItem { name = def.name, count = v, max = def.max, numText = v.ToString(), desc = def.desc + " (" + def.min + "〜" + def.max + "・既定 " + def.def + ")", effect = Effect(k), group = GroupOf(k) });
            }
            // 中断セーブ (issue #84): 航行のマップで開いた時だけ。 押せない時 (選ぶものが残っている など) は押した時に理由を出す
            var gmNow = GameManager.Instance;
            bool canSuspendHere = gmNow != null && gmNow.CurrentPhase == GameManager.GamePhase.MapNavigation && gmNow.Run != null && gmNow.Run.isRunActive;
            if (_page == 2)
            {
                d.Items.Add(new ModalItem { name = "手引き", segs = new[] { "もう一度見る" }, effect = "見た印を消す。 その場面でまた出る" });
                if (canSuspendHere) d.Items.Add(new ModalItem { name = "このラン", segs = new[] { "中断して終える" }, effect = "保存してタイトルへ戻る" });
            }
            else d.buttons.Add(new ModalBtn { label = "既定に戻す", action = "reset", left = true });
            d.buttons.Add(new ModalBtn { label = "閉じる", action = "close", primary = true });
            if (_page != 2) d.footer = "バーを押す・引く / " + KeyGlyph.Left + KeyGlyph.Right + " で 1 ずつ (Shift で 10 ずつ) / " + KeyGlyph.Esc + " で閉じる";
            d.onAction = (a, sel) =>
            {
                switch (a)
                {
                    case "close": Close(); return;
                    case "seg" when sel == 0: a = "tutorial"; break;
                    case "seg":
                    case "suspend":
                    {
                        var gm = GameManager.Instance;
                        if (gm == null) return;
                        if (!gm.SuspendAndReturnToTitle(out var why)) { modal.ShowError(why ?? "保存できない"); return; }
                        Close();
                        return;
                    }
                    case "dec": Step(sel, -1); return;
                    case "inc": Step(sel, 1); return;
                    case "slide":
                        if (sel >= 0 && sel < keys.Length) GameSettings.Set(keys[sel], Game2DModal.SlideTarget);
                        break;
                    case "page0": case "page1": case "page2": _page = a[4] - '0'; break;
                    case "reset":
                        foreach (var k in keys) GameSettings.Set(k, GameSettings.Defs[(int)k].def);
                        modal.ShowToast("この頁を既定に戻した");
                        break;
                }
                switch (a)
                {
                    case "tutorial":      // 手引き (issue #86) の見た印を全部消す ── 次にその場面へ来た時にまた出る
                        Game2DTutorial.ResetAll();
                        modal.ShowToast("手引きの見た印を消した (その場面でまた出る)");
                        break;
                }
                Rebuild();
            };
            return d;
        }
    }
}
