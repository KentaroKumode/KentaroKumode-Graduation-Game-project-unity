using System.Collections.Generic;
using CombatSystem;
using GameLoop;
using UnityEngine;
using UI.Game2D.Battle;

namespace UI.Game2D
{
    /// <summary>
    /// 液晶の中に描く戦闘の画面 (2026-11-16・大規模改修の第 1 段・ブランチ battle-ui-lcd)。
    /// 旧画面 (Game2DBattleHud: 液晶の外の層に浮くパネル群 + 筐体の下の HP 帯・2026-11-16 に削除・GAME.md §24) をやめ、 戦闘の表示と操作を<b>液晶の中の 1 枚の絵</b>として描く
    /// (演出 <see cref="Game2DBattleFx"/> の作図面 480×270 へ、 敵・背景・演出と同じ dot で打つ ── 走査線などの液晶の効果も同じく掛かる)。
    /// 見本は Captures/ui_layout/scene/still.png・tip.png・turn.gif (座標の正本は <see cref="BattleLcdLayout"/>)。
    ///
    /// <para><b>作者が決めた配置</b>: 板・枠・帯で囲った領域を作らず、 関係のある物のそばに置く。 狙いを結ぶ線と自機の絵は無し。
    /// 敵の次の手と激化 = 敵の頭上 (<see cref="DrawHead"/>)。 敵の HP・ダウンの目盛り・この手で削れる分・混乱のゲージ = 敵の頭上の棒 (<see cref="DrawBar"/>)。
    /// 自分の HP・食われる分・守りで覆った分・シールド・充電の玉・振り直し = 左下。 「決める」= 右下 (字と下線だけ)。 山と捨て札の枚数 = 右上。
    /// 手札 = 下に並ぶカード (名前の帯・絵の窓・左下の出目の差し口)。 出目は振ると床に転がり、 つかんでカードへ運んで挿す。 挿したカードは少し持ち上がる。
    /// 出目をつかんでいる間は、 挿せないカードが暗くなる。 「残す」の印はカードの上。 カードに触ると全文の帯。
    /// 解決の間 (操作できない間) は手札が下へ引っ込み、 敵と HP の棒だけが残る。 敵の出目・敵の防御・ターンの数・激化の段の数字は常設しない (触った時の帯に出す)。</para>
    ///
    /// <para><b>仮置き</b> (作者が未決・情報と操作を落とさない最小の形): カードの枠 (見本と同じ単純な枠・<see cref="DrawCardFrame"/>)・カードの絵
    /// (絵が無い札は端子のマーク・<see cref="CardArt"/> が名前で引く口)・7 枚の時の並び (送りを詰めて重ねる)・2 個挿せる札 (差し口を 2 つ)・
    /// 役 (床の出目の上に字・役の出目に金の縁)・充電の支払い / 使い捨て / 常設の印 (帯の中だけ)・止まった札 (暗く + 横線 + 「停止」)・
    /// ボスの HP が大きい時 (棒は割合のまま)・出目が 4 個以上の時の床 (3 個ずつ上の段へ)・おまかせ / 道具 / 逃げる (右の列の字)・[持ち物] (左上の字)・
    /// 自分のステータス (会心・攻撃・防御・貫通 = 左下の HP に触った時の帯)・削れる分と食われる分の見込み (下の注意)。</para>
    ///
    /// <para><b>見込みの数 (仮)</b>: 本体に「この挿し方でいくら削れるか / いくら食われるか」を返す関数が無い。 ここで式を作らない (DAMAGE_CALC_REFERENCE が正本) ので、
    /// 削れる分 = 端子の見込みの攻撃値 (<see cref="Game2DBattleSim.GetWired"/> の atk・敵の防御・会心・倍率の前)、
    /// 食われる分 = 予告の攻撃値 (ブロックの前・防御の後) + 〈業火〉の烈炎、 覆った分 = 見込みのブロック + シールド (旧画面の資源バーの「守り」と同じ値) を出す。
    /// 本当の見込みは本体に関数を足してから差し替える。</para>
    ///
    /// <para>戦闘中は航行の計器 (下の帯の HP・物資など) を引っ込める (<see cref="Game2DHud"/>)。 道具・〈有効活用〉・持ち物の窓は <see cref="BattleWindows"/>。
    /// BOT がランを動かしている間は戦闘の流れ (<see cref="Game2DBattleSim"/>) が動かないので、 この画面も出ない。</para>
    /// </summary>
    public class Game2DBattleLcd : MonoBehaviour
    {
        public static Game2DBattleLcd Instance { get; private set; }
        /// <summary>新しい画面が戦闘を受け持っているか (戦闘の流れが動いている)。</summary>
        public static bool Drawing => Instance != null && Game2DBattleSim.Active;

        /// <summary>手引きの強調 (issue #109) が範囲を読む部品。</summary>
        public enum Part { Intent, Gauge, Ports, Stat, Ctl, Hand }

        private Game2DBattleSim _sim; private Game2DBattleFx _fx; private BattleWindows _win; private Game2DScreen _screen;

        // ── 色 (見本の ui_scene_mock.py の値) ──
        private static readonly Color32 Bone = new Color32(242, 236, 216, 255), Gold = new Color32(244, 200, 92, 255), Gold2 = new Color32(255, 232, 160, 255),
            DimC = new Color32(150, 140, 128, 255), Edge = new Color32(10, 8, 10, 255), RedC = new Color32(228, 88, 64, 255), RedHi = new Color32(248, 140, 110, 255),
            BlueC = new Color32(110, 170, 236, 255), GreenC = new Color32(104, 170, 108, 255), GreenHi = new Color32(160, 214, 160, 255), Chg = new Color32(232, 190, 80, 255),
            ChgDark = new Color32(92, 70, 24, 255), BarEmpty = new Color32(38, 30, 30, 255), CardBg = new Color32(26, 22, 24, 255), ArtBg = new Color32(20, 17, 19, 255),
            SockBg = new Color32(14, 12, 13, 255), TipBg = new Color32(30, 26, 28, 255), Heavy = new Color32(0xff, 0xb3, 0x47, 255), Faint = new Color32(80, 60, 56, 255),
            PipEmpty = new Color32(114, 96, 88, 255),
            NotchDone = new Color32(0x6a, 0x5a, 0x48, 255), Amber = Game2DKit.Amber,
            // 板 (Plate) の色: 面・明るい帯・暗い帯・押せない時の帯・くぼみ・琥珀の面の上の字
            PlateBody = Game2DKit.Off, PlateHi = Game2DKit.Dim, PlateLo = new Color32(0x1a, 0x15, 0x0f, 255), PlateFaint = Game2DKit.Faint,
            WellC = new Color32(0x14, 0x10, 0x0c, 255), Ink = Game2DKit.Dark, AmberLo = new Color32(0x8a, 0x5a, 0x14, 255),
            GreenLo = new Color32(70, 124, 78, 255), RedLo = new Color32(120, 40, 30, 255), ChgMid = new Color32(176, 128, 40, 255);
        private static readonly Color32 CandEdge = Game2DTerminalLook.Mix(Game2DKit.Ivory, Game2DKit.Off, 0.45f), ChosenEdge = Game2DKit.Ivory,
            KeepMark = Game2DTerminalLook.Mix(Game2DKit.Amber, Game2DKit.Ivory, 0.3f), StopMark = Game2DTerminalLook.Mix(Game2DKit.Blue, Game2DKit.Ivory, 0.45f),
            SupportHudCol = new Color32(0xd0, 0xa4, 0xe8, 255);

        // ── 状態 ──
        private Game2DSpring _spHand, _spStow, _spExtra; private bool _spInit;
        /// <summary>今のコマで描く ずれ (dot・ばねの値を 1 コマ <see cref="BattleLcdLayout.MaxStepPerFrame"/> までで追う): 手札 (下へ) / 左の列 (左へ) / 右の列 (右へ) / 上の行 (上へ) / 「決める」(右へ)。</summary>
        private int _handOff = BattleLcdLayout.HandHide, _peekOff = BattleLcdLayout.HandPeek, _leftOff, _rightOff, _topOff, _goOff;
        private const int LeftHide = 100, RightHide = 70, TopHide = 30;
        private Vector2 _mouse; private bool _hasMouse;
        private int _hoverCard = -1, _hoverRelic = -1, _hoverSupportRow = -9; private Zone _hoverZone;
        /// <summary>出目を画面の中央へ集める割合 (1 = 振っている間・0 = 床)。 振り終わったら <see cref="GatherBack"/> 秒で床へ戻る。</summary>
        private float _gather; private const float GatherBack = 0.25f;
        private int _dragDie = -1, _pressDie = -1, _pressCard = -1, _dragCard = -1; private bool _moved; private Vector2 _pressDot;
        private bool _fleeArmed;
        private CombatManager.HudStats _hs; private bool _hsKnown;
        private static int _releaseFrame = -10;
        private enum Zone { None, Head, Hp, Orb, Deck, Support }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            _releaseFrame = -10;
            _art.Clear();
            _noArt.Clear();
        }

        /// <summary>出目・カードをつかんでいる間、コンボ演出再生中、および離した/スキップした直後は true (敵の詳細の窓 Game2DEnemyPanel を開かない)。</summary>
        public static bool PointerBusy => Instance != null && (Instance._dragDie >= 0 || Instance._dragCard >= 0 || Instance._pressDie >= 0 || Instance._pressCard >= 0 || (Instance._sim != null && Instance._sim.ComboDock.Active) || Time.frameCount <= _releaseFrame + 1);

        /// <summary>コンボスキップのクリックが同フレーム・次フレームで敵詳細モーダルを開かないよう抑止する。</summary>
        public static void SuppressEnemyPanelClick() { _releaseFrame = Time.frameCount; }

        private void OnEnable() { Instance = this; }
        private void OnDisable()
        {
            if (Instance == this) Instance = null;
            if (_sim != null) _sim.ClearDragHover();
            if (_relicHooked) { ItemSystem.PassiveSkills.RelicFireProbe.OnRelicFired -= OnRelicFired; _relicHooked = false; }
        }

        private void Bind()
        {
            if (_sim == null) _sim = GetComponent<Game2DBattleSim>();
            if (_fx == null && _sim != null) _fx = _sim.fx;
            if (_win == null && _sim != null) _win = new BattleWindows(_sim, null);
            if (_screen == null) _screen = FindObjectOfType<Game2DScreen>();
        }

        // =====================================================================
        //  操作 (Update)
        // =====================================================================

        private void Update()
        {
            Bind();
            float dt = Mathf.Min(0.05f, Time.unscaledDeltaTime);
            if (!_spInit) { _spHand.Set(1f); _spStow.Set(0f); _spExtra.Set(1f); _spInit = true; }
            bool live = Drawing && _sim != null && _fx != null;
            bool handOn = live && !_fx.IsIntro && (_sim.phase == Game2DBattleSim.P.PRoll || _sim.phase == Game2DBattleSim.P.Wire);
            // 解決の間 (作者の決定「手札が引っ込み、 敵と HP の棒だけが残る」): 手札・床の出目に加えて、 左の列 (充電の玉・振り直す・シールド・補正)・右の列・上の行 (秘宝・持ち物・山と捨て札) も引っ込める。
            //   「決める」は 次へ / 終わる の間も出す (大技の格納の間だけ引っ込む)。 2026-11-16・実機確認で勝った後に玉が残った
            _spHand.Go(handOn ? 0f : 1f, handOn ? 0.05f : 0f); _spStow.Go(live && _fx.GuiStowed ? 1f : 0f, 0f); _spExtra.Go(handOn ? 0f : 1f, handOn ? 0.05f : 0f);
            _spHand.Step(dt); _spStow.Step(dt); _spExtra.Step(dt);
            float ex = Mathf.Max(_spStow.Value(1f, 0f), _spExtra.Value(1f, 0f));
            _handOff = StepTo(_handOff, Mathf.RoundToInt(_spHand.Value(1f, 0f) * BattleLcdLayout.HandHide));
            // 手札は、 触っていない間は半顔出し位置へ下げる (前のコマのマウスの位置で決める)。 今の札の上の端より下にマウスがある・出目か札を押す/つかんでいる間は即展開する
            bool handTouch = _dragDie >= 0 || _pressDie >= 0 || _dragCard >= 0 || _pressCard >= 0
                || (_hasMouse && _mouse.x >= BattleLcdLayout.HandX0 - 4 && _mouse.x <= BattleLcdLayout.HandX1 + 4 && _mouse.y >= BattleLcdLayout.HandY + _peekOff - BattleLcdLayout.Lift - 4);
            _peekOff = Mathf.RoundToInt(_peekF = Mathf.SmoothDamp(_peekF, handTouch ? 0 : BattleLcdLayout.HandPeek, ref _peekVel, PeekEase, Mathf.Infinity, dt));      // 出だしと止まり際をゆるめる
            _gather = live && _sim.phase == Game2DBattleSim.P.PRoll ? 1f : Mathf.Max(0f, _gather - dt / GatherBack);      // 振っている間は中央・止まったら床へ戻る
            _leftOff = StepTo(_leftOff, Mathf.RoundToInt(ex * LeftHide)); _rightOff = StepTo(_rightOff, Mathf.RoundToInt(ex * RightHide));
            _topOff = StepTo(_topOff, Mathf.RoundToInt(ex * TopHide)); _goOff = StepTo(_goOff, Mathf.RoundToInt(_spStow.Value(1f, 0f) * RightHide));
            if (!live) { CancelAll(); return; }
            // 自分のステータスは配線を決める間だけ読み直す (その後は本判定に取り込まれて二重に数えるので、 最後の値を出し続ける・旧画面と同じ)
            if (_sim.CanOperate && CombatManager.Instance != null) { _hs = CombatManager.Instance.PreviewHudStats(); _hsKnown = true; }
            if (!_sim.CanFlee) _fleeArmed = false;
            RefreshRelics();

            bool parry = Game2DParryOverlay.Active || CombatManager.Instance?.PendingDecision?.kind == TurnPauseKind.LethalParry;
            bool ready = !Stowed && !Game2DModal.Active && !parry && _screen != null;
            _hasMouse = ready && Game2DPointer.TryLcdDot(_screen, out _mouse);      // 湾曲を戻した液晶の dot (2026-11-16〜 変換は TryLcdDot の中・後掛けはしない)
            // 持ち物の画面 (見るだけ): キー I。 窓が出ている間・つかんでいる間・致死パリィ中は開かない (旧画面と同じ条件)
            if (ready && !PointerBusy && !Game2DTutorial.Blocking && Input.GetKeyDown(KeyCode.I)) OpenInventory();
            if (!_hasMouse) { _hoverCard = _hoverRelic = -1; _hoverZone = Zone.None; if (!ready) CancelAll(); _sim.ClearDragHover(); return; }
            if ((_pressDie >= 0 || _pressCard >= 0) && !Input.GetMouseButton(0) && !Input.GetMouseButtonUp(0)) { CancelAll(); return; }      // 画面の外で離した
            Pointer(_mouse);
            _sim.SetDragHover(_dragDie, _hoverCard);
        }

        private bool Stowed => _spStow.tgt > 0.5f || _spStow.x > 0.02f;
        /// <summary>大技の格納のばねの値 (0 = 出ている / 1 = 格納・QA の口 QaBattle が読む)。</summary>
        public float StowValue => _spStow.x;
        private bool HandUp => _handOff == 0 && _spHand.tgt < 0.5f;
        /// <summary>左右・上の列が出ているか (押せるか・触った時の帯を出してよいか)。</summary>
        private bool ExtrasUp => _leftOff == 0 && _rightOff == 0 && _topOff == 0;
        /// <summary>手札の上げ下げがおよそ落ち着くまでの秒 (SmoothDamp)。</summary>
        private const float PeekEase = 0.12f;
        private float _peekF = BattleLcdLayout.HandPeek, _peekVel;
        private static int StepTo(int cur, int target) => cur + Mathf.Clamp(target - cur, -BattleLcdLayout.MaxStepPerFrame, BattleLcdLayout.MaxStepPerFrame);


        private void CancelAll()
        {
            if (_dragDie >= 0 || _dragCard >= 0 || _pressDie >= 0 || _pressCard >= 0) _releaseFrame = Time.frameCount;
            _dragDie = _pressDie = _pressCard = _dragCard = -1; _moved = false;
            if (_sim != null) _sim.ClearDragHover();
        }

        private void Pointer(Vector2 d)
        {
            var sim = _sim;
            // つかんでいる間
            if (_pressDie >= 0 || _pressCard >= 0)
            {
                if (!sim.CanOperate || !HandUp) { CancelAll(); return; }
                if (!_moved && (d - _pressDot).sqrMagnitude > 9f)
                {
                    _moved = true;
                    if (_pressDie >= 0) _dragDie = _pressDie;
                    else if (_pressCard >= 0 && sim.IsTargetCandidate(_pressCard, out _)) _dragCard = _pressCard;      // カードを動かすのは対象を選ぶ時だけ
                }
                _hoverCard = CardAt(d, _dragDie >= 0 ? -1 : _pressCard);
                if (Input.GetMouseButtonUp(0)) Release(d);
                return;
            }
            _hoverCard = HandUp ? CardAt(d, -1) : -1;
            _hoverRelic = ExtrasUp ? RelicAt(d) : -1;
            int supRow = ExtrasUp && sim.CanOperate ? (SideOn(-10) && In(d, SideRect(-10)) ? -10 : SideOn(-9) && In(d, SideRect(-9)) ? -9 : 0) : 0;
            _hoverSupportRow = supRow != 0 ? supRow : -9;
            _hoverZone = supRow != 0 ? Zone.Support : In(d, HeadRect()) ? Zone.Head : ShowCharge && (In(d, ChargeRect()) || In(d, RerollRect())) ? Zone.Orb : In(d, HpRect()) ? Zone.Hp : In(d, DeckRect()) ? Zone.Deck : Zone.None;
            if (Input.GetMouseButtonDown(0))
            {
                int die = HandUp ? DieAt(d) : -1;
                if (die >= 0)
                {
                    if (sim.CanOperate) { _pressDie = die; _pressDot = d; _moved = false; }
                    else Game2DSfx.Play("ui_click");
                    return;
                }
                if (_hoverCard >= 0) { if (sim.CanOperate) { _pressCard = _hoverCard; _pressDot = d; _moved = false; } return; }
                if (ExtrasUp && In(d, InvRect())) { OpenInventory(); return; }
                if (ExtrasUp && sim.CanOperate && ShowCharge && (In(d, ChargeRect()) || In(d, RerollRect()))) { if (sim.CanRerollNow) sim.Reroll(); else Game2DSfx.Play("ui_click"); return; }
                if (ExtrasUp && sim.CanOperate)
                {
                    if (In(d, SideRect(0))) { sim.AutoWire(); return; }
                    if (In(d, SideRect(1))) { PressFlee(); return; }
                    if (sim.HasReboot && In(d, SideRect(-1))) { sim.CycleReboot(); return; }
                    if (sim.HasOverclock && In(d, SideRect(-2))) { sim.ToggleOverclock(); return; }
                }
                if (GoVisible && In(d, GoRect())) { if (sim.ButtonEnabled) { _fleeArmed = false; sim.Button(); } return; }
            }
            else if (Input.GetMouseButtonDown(1) && sim.CanOperate && HandUp)
            {
                int die = DieAt(d);
                if (die >= 0) { sim.CycleWire(die, -1); return; }
                if (_hoverCard >= 0) { for (int i = 0; i < sim.slot.Length; i++) if (sim.slot[i] == _hoverCard) sim.Unplug(i); }      // 札を右クリック = 挿した出目を床へ戻す
            }
        }

        private void Release(Vector2 d)
        {
            var sim = _sim; int die = _pressDie, card = _pressCard, dragDie = _dragDie, dragCard = _dragCard; bool moved = _moved;
            _pressDie = _pressCard = _dragDie = _dragCard = -1; _moved = false; _releaseFrame = Time.frameCount;
            sim.ClearDragHover();
            if (!moved)
            {
                // 押しただけ: 出目 = 行き先を順に変える (1〜9 キーと同じ) / 札 = 〈有効活用〉なら戻す 1 枚の窓・それ以外は「残す」の印の付け外し
                if (die >= 0) sim.CycleWire(die, 1);
                else if (card >= 0)
                {
                    if (sim.IsRecaller(card)) { if (_win != null) _win.OpenRecall(card); }
                    else if (sim.CanKeep(card)) sim.ToggleKeep(card);
                    else Game2DSfx.Play("ui_click");
                }
                return;
            }
            int over = CardAt(d, dragCard);
            if (dragDie >= 0)
            {
                if (over >= 0)
                {
                    if (sim.slot[dragDie] == over) return;
                    bool wasRecall = sim.IsRecaller(over);
                    if (sim.PlugDie(dragDie, over)) { if (!wasRecall && sim.IsRecaller(over) && _win != null) _win.OpenRecall(over); }
                    else Game2DSfx.Play("ui_click");      // 挿せない札: 出目は元の所に残る
                }
                else if (sim.slot[dragDie] >= 0) sim.Unplug(dragDie);      // 札の外で離した = 床へ戻す
                return;
            }
            if (dragCard >= 0 && over >= 0 && !sim.SetTarget(over, dragCard)) Game2DSfx.Play("ui_click");      // 候補の札を、 対象を取る札の上へ落とす = 対象に決める
        }

        /// <summary>逃げるは 2 度押しで確定 (旧画面と同じ)。</summary>
        private void PressFlee()
        {
            if (_fleeArmed) { _fleeArmed = false; if (!_sim.Flee()) Game2DSfx.Play("ui_click"); }
            else if (_sim.CanFlee) _fleeArmed = true;
            else Game2DSfx.Play("ui_click");
        }

        /// <summary>戦闘の窓 (持ち物の画面の [使う] が呼ぶ・<see cref="Screens.Game2DNavExtras"/>)。</summary>
        public BattleWindows Windows => _win;

        private void OpenInventory()
        {
            if (Game2DParryOverlay.Active || CombatManager.Instance?.PendingDecision?.kind == TurnPauseKind.LethalParry) return;
            if (_win != null) _win.OpenInventory();
        }

        // =====================================================================
        //  場所 (描くのと当たり判定で同じ関数を使う)
        // =====================================================================

        private static bool In(Vector2 d, RectInt r) => d.x >= r.x && d.x < r.x + r.width && d.y >= r.y && d.y < r.y + r.height;
        private int HandOff => _handOff + _peekOff;
        private int LeftOff => -_leftOff;
        private int RightOff => _rightOff;
        private int TopOff => -_topOff;

        private bool HasDie(int s) { for (int i = 0; i < _sim.slot.Length; i++) if (_sim.slot[i] == s && i != _dragDie) return true; return false; }

        /// <summary>カード s の範囲 (持ち上げ・引っ込めを含む)。</summary>
        private RectInt CardRect(int s)
        {
            BattleLcdLayout.CardPos(s, _sim.board.Count, out int x, out int arc);
            bool die = HasDie(s);      // サイコロを挿した札は、 手札が下へ隠れている間も上に出したまま (挿した目が見える)
            int y = BattleLcdLayout.HandY + arc + (die ? _handOff - BattleLcdLayout.Lift : HandOff);
            return new RectInt(x, y, BattleLcdLayout.CardW, BattleLcdLayout.CardH);
        }

        private static RectInt SockRect(RectInt card, int k)
            => new RectInt(card.x + BattleLcdLayout.SockX + k * BattleLcdLayout.SockStep, card.y + BattleLcdLayout.SockY, BattleLcdLayout.SockSize, BattleLcdLayout.SockSize);

        /// <summary>d の下のカード (重なっている時は右の札が手前)。 except = つかんでいる札。</summary>
        private int CardAt(Vector2 d, int except)
        {
            for (int s = _sim.board.Count - 1; s >= 0; s--) if (s != except && In(d, CardRect(s))) return s;
            return -1;
        }

        /// <summary>出目 i の今の場所 (床 か 挿した札の差し口の中)。</summary>
        private RectInt DieRect(int i)
        {
            int s = i < _sim.slot.Length ? _sim.slot[i] : -1;
            if (s >= 0 && s < _sim.board.Count)
            {
                int k = 0; for (int j = 0; j < i; j++) if (_sim.slot[j] == s) k++;
                var sr = SockRect(CardRect(s), k);
                return new RectInt(sr.x + 1, sr.y + 1, Game2DDiceRoll.Face, Game2DDiceRoll.Face);
            }
            BattleLcdLayout.FloorPos(i, out int x, out int y);
            return new RectInt(x, y, Game2DDiceRoll.Face, Game2DDiceRoll.Face);
        }

        private int DieAt(Vector2 d)
        {
            for (int i = _sim.DiceCount - 1; i >= 0; i--) if (In(d, DieRect(i))) return i;
            return -1;
        }

        private RectInt ChargeRect() => new RectInt(BattleLcdLayout.LeftX + LeftOff, BattleLcdLayout.ChgY, BattleLcdLayout.LeftW, BattleLcdLayout.ChgH);
        private RectInt RerollRect() => new RectInt(BattleLcdLayout.LeftX + LeftOff, BattleLcdLayout.RerollY, BattleLcdLayout.LeftW, BattleLcdLayout.RerollH);
        private static RectInt HpRect() => new RectInt(BattleLcdLayout.LeftX, BattleLcdLayout.HpPlateY, BattleLcdLayout.LeftW, BattleLcdLayout.HpPlateH);
        private RectInt DeckRect() { int w = DeckLay(0, 0, false); return new RectInt(BattleLcdLayout.DeckRight - w + RightOff, BattleLcdLayout.DeckY + TopOff, w, BattleLcdLayout.DeckH); }
        private RectInt InvRect() => new RectInt(BattleLcdLayout.InvX + LeftOff, BattleLcdLayout.InvY + TopOff, BattleLcdLayout.InvSize, BattleLcdLayout.InvSize);
        private RectInt HeadRect() => new RectInt(BattleMotion.EX - 70, HeadFeetNow + BattleLcdLayout.HeadNextDy - 2, 140, -BattleLcdLayout.HeadNextDy - 120 + 4);      // 前触れの行から棒の下まで
        /// <summary>頭上の表示の基準の足もと (敵の頭の高さに付いていく・体の揺れは含めない)。</summary>
        private int HeadFeetNow => _fx != null ? _fx.HeadFeetNow : BattleMotion.FloorY;

        private static readonly string[] SideLabels = { "おまかせ", "逃げる" };
        /// <summary>k = 0・1: おまかせ・逃げる (消耗品は持ち物の画面から使う) / −1: 【再起動】(〈二股の導線〉) / −2: 【オーバークロック】(〈雷鳴の太鼓〉)・仮置き (2026-11-21)。
        /// −3: 【起爆】の見込み (〈蓋付きの毒指輪〉〈劇毒の火薬庫〉・押す札ではない・2026-11-21)。 −4: 【ジャスト防御】の見込み (防御/予告+許容幅・押す札ではない・2026-11-21)。
        /// −4 は数を出さず、 左の印をランプにする (成立の見込みで点く・2026-12-06 作者の決定)。 −5: 出血の見込み (今の出血 + この配線の撃ごとの出血・押す札ではない・2026-11-21)。 −6: 臨界の爆発の見込み (今の臨界/閾値 + この配線の爆発の回数・押す札ではない・2026-11-21)。</summary>
        private string SideLabel(int k) => k == -1 ? _sim.RebootLabel : k == -2 ? _sim.OverclockLabel : k == -3 ? _sim.DetonateLabel : k == -4 ? "ジャスト防御" : k == -5 ? _sim.BleedLabel : k == -6 ? _sim.HeatLabel : k == -7 ? _sim.CritLabel : k == -8 ? _sim.DeckLabel : k == -9 ? _sim.SupportLabel : k == -10 ? _sim.SupportForecastLabel : k == 1 && _fleeArmed ? "本当に?" : SideLabels[k];
        /// <summary>k &gt;= 0: 同じ幅の板のボタン。 k &lt; 0: 見込みの行 ── 出ている物だけを、 ボタンの上へ下から詰めて積む (幅は字に合わせて右寄せ)。</summary>
        private RectInt SideRect(int k)
        {
            if (k >= 0) return new RectInt(BattleLcdLayout.SideX + RightOff, BattleLcdLayout.SideY + k * BattleLcdLayout.SideStep, BattleLcdLayout.SideW, BattleLcdLayout.SideH);
            int pad = k == -9 ? 34 : k == -4 ? 12 : 10;
            int w = Game2DJpFont.Width(SideLabel(k)) + pad, row = 0;
            for (int j = -1; j > k; j--) if (SideOn(j)) row++;
            return new RectInt(BattleLcdLayout.SideRight - w + RightOff, BattleLcdLayout.ReadY - row * BattleLcdLayout.ReadStep, w, BattleLcdLayout.ReadH);
        }
        /// <summary>見込みの行 k (−1〜−10) を出すか。</summary>
        private bool SideOn(int k)
        {
            var s = _sim;
            switch (k)
            {
                case -1: return s.HasReboot; case -2: return s.HasOverclock; case -3: return s.HasDetonate; case -4: return s.HasJustGuard; case -5: return s.HasBleedHits;
                case -6: return s.HasHeat; case -7: return s.HasCrit; case -8: return s.HasDeckItems; case -9: return s.HasSupport; default: return s.HasSupportForecast;
            }
        }
        /// <summary>見込みの行 k が、 この配線で成り立つか (金で出す)。</summary>
        private bool SideLive(int k)
        {
            var s = _sim;
            switch (k)
            {
                case -1: return s.RebootLive; case -2: return s.OverclockLive; case -3: return s.DetonateLive; case -4: return s.JustGuardLive; case -5: return s.BleedLive;
                case -6: return s.HeatLive; case -7: return s.CritLive; case -8: return s.DeckLive; case -9: return s.SupportAmmoLive; default: return s.SupportForecastLive;
            }
        }
        private bool GoVisible => _sim.phase == Game2DBattleSim.P.Wire || _sim.phase == Game2DBattleSim.P.Won || _sim.phase == Game2DBattleSim.P.Lost;
        private RectInt GoRect() => new RectInt(BattleLcdLayout.GoX + _goOff, BattleLcdLayout.GoY, BattleLcdLayout.GoW, BattleLcdLayout.GoH);

        /// <summary>手引きの強調 (issue #109) の範囲 (格子の dot)。 部品が無ければ null。 escalation = 「戦闘の長期化」(激化は敵の頭上)。</summary>
        public RectInt? FocusRect(Part p, bool escalation)
        {
            if (!Drawing || _sim == null) return null;
            switch (p)
            {
                case Part.Intent: return HeadRect();
                case Part.Gauge: return escalation ? HeadRect() : new RectInt(BattleLcdLayout.LeftX, BattleLcdLayout.RerollY, BattleLcdLayout.LeftW, BattleLcdLayout.ChgY + BattleLcdLayout.ChgH - BattleLcdLayout.RerollY);
                case Part.Ports:
                {
                    int n = Mathf.Max(1, _sim.DiceCount); int x0 = 999, y0 = 999, x1 = 0, y1 = 0;
                    for (int i = 0; i < n; i++) { BattleLcdLayout.FloorPos(i, out int x, out int y); x0 = Mathf.Min(x0, x); y0 = Mathf.Min(y0, y); x1 = Mathf.Max(x1, x + 18); y1 = Mathf.Max(y1, y + 18); }
                    return new RectInt(x0, y0, x1 - x0, y1 - y0);
                }
                case Part.Stat: return HpRect();
                case Part.Ctl: return new RectInt(BattleLcdLayout.SideX, BattleLcdLayout.SideY, BattleLcdLayout.SideW, BattleLcdLayout.GoY + BattleLcdLayout.GoH - BattleLcdLayout.SideY);
                default: return new RectInt(BattleLcdLayout.HandX0, BattleLcdLayout.HandY - BattleLcdLayout.Lift, BattleLcdLayout.HandX1 - BattleLcdLayout.HandX0, BattleLcdLayout.SafeY1 + 2 - BattleLcdLayout.HandY + BattleLcdLayout.Lift);
            }
        }

        // =====================================================================
        //  描く (Game2DBattleFx.Frame から呼ばれる・作図面へ直接打つ)
        // =====================================================================

        private BattleCanvas _c; private float _dark = 1f;

        private Col C(Color32 c) => _dark >= 0.999f ? new Col(c.r, c.g, c.b) : new Col(c.r * _dark, c.g * _dark, c.b * _dark);
        /// <summary>網点で残す割合 (1 = 全部打つ・0 = 何も打たない)。 敵の棒を、 撃破の演出で敵が網点で抜けるのと一緒に抜く (<see cref="DrawBar"/>)。</summary>
        private float _keep = 1f;
        private bool Kept(int x, int y) => _keep >= 1f || BattleCanvas.Bayer[(y & 3) * 4 + (x & 3)] / 16f < _keep;
        private void Put(int x, int y, Col c) { if (Kept(x, y)) _c.Put(x, y, c); }
        private void Px(int x, int y, Color32 c) => Put(x, y, C(c));
        private void Rect(int x, int y, int w, int h, Color32 c)
        {
            if (w <= 0 || h <= 0) return;
            if (_keep >= 1f) { _c.Rect(x, y, w, h, C(c)); return; }
            var cc = C(c); for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) Put(x + i, y + j, cc);
        }
        private void Box(int x, int y, int w, int h, Color32 fill, Color32 edge) { Rect(x, y, w, h, edge); Rect(x + 1, y + 1, w - 2, h - 2, fill); }

        /// <summary>ドット字 (既定のフォント・Game2DJpFont)。 edge = 周り 8 方向に暗い縁取り (背景の上で読めるように)。
        /// 読みやすさの A (<see cref="BattleReadability.Outline"/>・2026-11-16・見比べ用) の間は、 縁取りを 2 ドット (半径 2・四隅を落とす) に太らせる。
        /// edge を使うのはカードの外の字 (右の列・右上・左上・左下・敵の HP の数・頭上の字) だけで、 カードと説明の帯の中の字 (edge = false) は変わらない。</summary>
        private void Txt(string s, int x, int y, Color32 col, bool edge = true)
        {
            if (string.IsNullOrEmpty(s)) return;
            if (edge)
            {
                var e = C(Edge); int r = BattleReadability.Outline ? 2 : 1;
                Game2DJpFont.Draw((px, py) => { for (int dy = -r; dy <= r; dy++) for (int dx = -r; dx <= r; dx++) if (r == 1 || BattleReadability.InRim2(dx, dy)) Put(px + dx, py + dy, e); }, s, x, y);
            }
            var cc = C(col); Game2DJpFont.Draw((px, py) => Put(px, py, cc), s, x, y);
        }
        private static readonly string[] CapNoteKeys = { "最大", "上限", "下限", "1 ターン", "1ターン", "1 戦闘", "1戦闘", "回まで", "ターンに 1 回", "各層", "最小" };

        private static bool IsCapNote(string s, int start, int len)
        {
            if (len <= 0) return false;
            for (int i = 0; i < CapNoteKeys.Length; i++)
                if (s.IndexOf(CapNoteKeys[i], start, len, System.StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        /// <summary>ツールチップ本文行 lines[head..n-1] の各文字について、 括弧内の安全弁注記 (最大・上限・1 ターン・1 戦闘など) に属するかを返す。
        /// 入れ子括弧・行またぎにも対応し、 括弧が無ければ null (0 割り当て)。</summary>
        private static bool[] BuildCapDimMask(List<string> lines, int head, int n, out int[] lineOff)
        {
            lineOff = null;
            bool hasOpen = false;
            int total = 0;
            for (int i = head; i < n; i++)
            {
                var s = lines[i];
                if (string.IsNullOrEmpty(s)) continue;
                total += s.Length;
                if (!hasOpen && (s.IndexOf('（') >= 0 || s.IndexOf('(') >= 0)) hasOpen = true;
            }
            if (!hasOpen || total == 0) return null;
            lineOff = new int[n];
            var buf = new char[total];
            int cur = 0;
            for (int i = head; i < n; i++)
            {
                lineOff[i] = cur;
                var s = lines[i];
                if (!string.IsNullOrEmpty(s)) { s.CopyTo(0, buf, cur, s.Length); cur += s.Length; }
            }
            string joined = new string(buf);
            bool[] mask = null;
            int depth = 0, start = -1;
            for (int idx = 0; idx < joined.Length; idx++)
            {
                char ch = joined[idx];
                if (ch == '（' || ch == '(')
                {
                    if (depth == 0) start = idx;
                    depth++;
                }
                else if (ch == '）' || ch == ')')
                {
                    if (depth > 0)
                    {
                        depth--;
                        if (depth == 0 && start >= 0)
                        {
                            if (IsCapNote(joined, start + 1, idx - start - 1))
                            {
                                if (mask == null) mask = new bool[total];
                                for (int k = start; k <= idx; k++) mask[k] = true;
                            }
                            start = -1;
                        }
                    }
                }
            }
            if (depth > 0 && start >= 0 && IsCapNote(joined, start + 1, joined.Length - start - 1))
            {
                if (mask == null) mask = new bool[total];
                for (int k = start; k < joined.Length; k++) mask[k] = true;
            }
            return mask;
        }

        /// <summary>吹き出しの本文の 1 行: ゲーム内用語を強調する (<see cref="TermText"/> と同じ色・吹き出しはポインタに付いて動くので、 用語の説明の吹き出しは出さない)。
        /// dimMask が指定された括弧内安全弁注記は DimC で淡色描画する。</summary>
        private void TxtTerms(string s, int x, int y, Color32 col, bool[] dimMask = null, int dimOff = 0)
        {
            if (string.IsNullOrEmpty(s)) return;
            int cx = x, pos = 0;
            foreach (var (t, term) in KeywordGlossary.Spans(s))
            {
                var baseCol = term != null ? TermText.Col : col;
                if (dimMask == null)
                {
                    Txt(t, cx, y, baseCol, false);
                    cx += Game2DJpFont.Width(t);
                    pos += t.Length;
                    continue;
                }
                int i = 0;
                while (i < t.Length)
                {
                    int gi = dimOff + pos + i;
                    bool dim = gi >= 0 && gi < dimMask.Length && dimMask[gi];
                    int j = i + 1;
                    while (j < t.Length)
                    {
                        int gj = dimOff + pos + j;
                        bool dimJ = gj >= 0 && gj < dimMask.Length && dimMask[gj];
                        if (dimJ != dim) break;
                        j++;
                    }
                    string seg = (i == 0 && j == t.Length) ? t : t.Substring(i, j - i);
                    Txt(seg, cx, y, dim ? DimC : baseCol, false);
                    cx += Game2DJpFont.Width(seg);
                    i = j;
                }
                pos += t.Length;
            }
        }
        private void TxtC(string s, int cx, int y, Color32 col, bool edge = true) => Txt(s, cx - Game2DJpFont.Width(s) / 2, y, col, edge);
        private void TxtR(string s, int right, int y, Color32 col, bool edge = true) => Txt(s, right - Game2DJpFont.Width(s), y, col, edge);

        private static Color32 ScaleRgb(Color32 c, float k)
            => k == 1f ? c : new Color32((byte)Mathf.Min(255, c.r * k), (byte)Mathf.Min(255, c.g * k), (byte)Mathf.Min(255, c.b * k), 255);

        /// <summary>絵 (Color32[]・w×h) を打つ。 透明 (α &lt; 128) は飛ばす。 k = 明るさ。 bottomUp = Unity GetPixels32 と同じ下の行から先頭の配列なら true。</summary>
        private void Stamp(Color32[] img, int w, int h, int x, int y, float k = 1f, bool bottomUp = false)
        {
            for (int j = 0; j < h; j++)
            {
                int row = (bottomUp ? h - 1 - j : j) * w;
                for (int i = 0; i < w; i++)
                {
                    var c = img[row + i]; if (c.a < 128) continue;
                    Px(x + i, y + j, ScaleRgb(c, k));
                }
            }
        }

        private void DrawDie(int x, int y, int v, float k = 1f) => Stamp(Game2DDiceRoll.FaceImg(v), Game2DDiceRoll.Face, Game2DDiceRoll.Face, x, y, k);

        /// <summary>読みやすさの A (2026-11-16・見比べ用): 床の出目の形 (不透明な画素) の周りに暗い縁を打つ ── 左と上は 1 ドット、 右と下は 2 ドット
        /// (= 1 ドットの落ち影)。 出目を打つ前に呼ぶ。 色は字の縁取りと同じ Edge・混色なし。</summary>
        private void DieRim(Color32[] img, int w, int h, int x, int y, bool bottomUp)
        {
            var e = C(Edge);
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    if (img[(bottomUp ? h - 1 - j : j) * w + i].a < 128) continue;
                    for (int dy = -1; dy <= 2; dy++) for (int dx = -1; dx <= 2; dx++)
                            if (!(dx == -1 && dy == 2) && !(dx == 2 && dy == -1)) Put(x + i + dx, y + j + dy, e);
                }
        }

        /// <summary>板: 黒い縁 1 + 帯 1 (上と左が hi・下と右が lo) + 面。 四隅は斜めに落とす (cut)。 半透明・拡大は使わない。</summary>
        private void Plate(int x, int y, int w, int h, Color32 body, Color32 hi, Color32 lo, int cut = 2)
        {
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    int d = Mathf.Min(Mathf.Min(i + j, (w - 1 - i) + j), Mathf.Min(i + (h - 1 - j), (w - 1 - i) + (h - 1 - j)));
                    if (d < cut) continue;
                    bool edge = i == 0 || j == 0 || i == w - 1 || j == h - 1 || d == cut;
                    Px(x + i, y + j, edge ? Edge : i == 1 || j == 1 || (d == cut + 1 && i + j == cut + 1) ? hi : i == w - 2 || j == h - 2 ? lo : body);
                }
        }
        private void Plate(RectInt r, Color32 body, Color32 hi, Color32 lo, int cut = 2) => Plate(r.x, r.y, r.width, r.height, body, hi, lo, cut);
        /// <summary>くぼみ: 上と左に暗い縁。</summary>
        private void Well(int x, int y, int w, int h, Color32 c) { Rect(x, y, w, h, c); Rect(x, y, w, 1, Edge); Rect(x, y, 1, h, Edge); }
        /// <summary>1 色の小さな絵 ('#' の所を打つ)。</summary>
        private void Mask(string[] m, int x, int y, Color32 c)
        {
            for (int j = 0; j < m.Length; j++) for (int i = 0; i < m[j].Length; i++) if (m[j][i] != ' ') Px(x + i, y + j, c);
        }
        private static readonly string[] HeartPx = { "## ##", "#####", "#####", " ### ", "  #  " }, BoltPx = { " ##", "## ", "###", " ##", "## " };

        private void Frame1(int x, int y, int w, int h, Color32 c)
        {
            Rect(x, y, w, 1, c); Rect(x, y + h - 1, w, 1, c); Rect(x, y, 1, h, c); Rect(x + w - 1, y, 1, h, c);
        }

        // ── 敵の頭上 ──

        /// <summary>敵の頭上 (Game2DBattleFx.DrawMarks の後・同じ間だけ呼ばれる): 予告の右に 〈業火〉の烈炎 と 激化の段の印・上の行に前触れ。
        /// ダウン・チャージのターン (予告の印が出ない) は予告の行に字で出す。 cx・feet = 敵の足もとの中心 (体の揺れ込み)。</summary>
        public void DrawHead(BattleCanvas c, int cx, int feet)
        {
            if (!Drawing || _sim == null || _fx == null) return;
            _c = c; _dark = _fx.LcdDark; _keep = 1f; var s = _sim; var m = _fx.marks;
            int yI = feet + BattleLcdLayout.HeadIntentDy, yN = feet + BattleLcdLayout.HeadNextDy, xr;
            if (m.intent > 0)
            {
                int tw = Game2DJpFont.Width(m.atk.ToString()), w = 12 + 3 + tw; xr = cx - w / 2 + w + 3;      // Game2DBattleFx.DrawMarks と同じ幅
                if (s.burst > 0) { string b = "+" + s.burst; Txt(b, xr, yI, Heavy); xr += Game2DJpFont.Width(b) + 3; }      // 〈業火〉の烈炎の分 (軽減無視)
            }
            else
            {
                // ダウン・チャージ・攻撃しない天与 (予告の印が無いターン): 字で
                string t = s.down ? (s.downWeak ? "よろめき" : "ダウン")
                         : s.charging ? (s.tenyo > 0 ? "チャージ " + TenyoHeavy.NameOf((TenyoHeavy.Gift)s.tenyo) : "チャージ")
                         : s.heavyIn == 0 && s.tenyo > 0 && s.eatk == 0 ? TenyoHeavy.NameOf((TenyoHeavy.Gift)s.tenyo) : null;
                if (t == null) { xr = cx + 4; }
                else { int w = Game2DJpFont.Width(t); Txt(t, cx - w / 2, yI, Heavy); xr = cx - w / 2 + w + 3; }
            }
            // 激化の段 (数字は出さない・小さな四角を 5 つ・点いている数が段)。 ラン指定で隠せる (チュートリアル・RunSpec.hide)
            for (int i = 0; !RunSpec.Hides(RunSpec.HideEscalation) && i < BattleLcdLayout.PipMax; i++)
            {
                int px = xr + i * BattleLcdLayout.PipStep, py = yI + 4;
                Rect(px - 1, py - 1, BattleLcdLayout.PipSize + 2, BattleLcdLayout.PipSize + 2, Edge);
                Rect(px, py, BattleLcdLayout.PipSize, BattleLcdLayout.PipSize, i < s.Stage ? RedC : PipEmpty);
            }
            // 前触れの行 (2026-12-06・作者: 文は要らない・記号 + 数字): 絵 (無ければ短い名) と数だけを並べる。 大技前触れは琥珀色＋T で通常攻撃の剣・数値と明確に分離する。
            var parts = new List<HeadTok>(4);
            if (s.downPending > 0) parts.Add(new HeadTok(null, s.downNextKind == (int)CombatSystem.DownKind.Resisted ? "次 無効" : s.downNextKind == (int)CombatSystem.DownKind.Stagger || (s.downNextKind < 0 && s.downNextWeak) ? "次 よろめき" : "次 ダウン", Heavy));
            else
            {
                if (s.guardIn == 1) parts.Add(new HeadTok("guard", "1T", BlueC));
                if (s.heavyIn >= 1 && (s.heavyIn == 1 || s.HasDown))
                {
                    var hc = s.heavyIn == 1 ? Heavy : Amber;
                    parts.Add(new HeadTok("heavy", s.heavyIn + "T", hc, hc));      // 大技まで何ターンか (琥珀アイコン + 単位 T)
                }
            }
            if (LethalParry.DesperateCountNow > 0) parts.Add(new HeadTok(null, "決死+" + LethalParry.DesperateBonusPctNow + "%", Heavy));
            if (s.down && (!s.downWeak || BossDown.TakenMulNow)) parts.Add(new HeadTok(null, "×" + BossDown.MulNow.ToString("0.0#"), Heavy));
            else if (s.crackBreakTurn >= 0) parts.Add(new HeadTok(null, "亀裂" + Mathf.Max(0, s.crackBreakTurn - s.turn + 1), Heavy));      // 割れるまでのターン (0 = このターン)
            else if (s.downNotchHp >= 0 && s.downCracks != null && s.downBroken < s.downCracks.Length && s.downCracks[s.downBroken] >= 0) parts.Add(new HeadTok(null, "亀裂", Heavy));
            const int gap = 6, iconW = 12 + 2;
            int total = -gap; foreach (var p in parts) total += gap + (p.icon != null ? iconW : 0) + Game2DJpFont.Width(p.text);
            int x = cx - total / 2;
            foreach (var p in parts)
            {
                if (p.icon != null) { _fx.StampIcon(p.icon, x, yN, p.iconTint); x += iconW; }
                Txt(p.text, x, yN, p.textCol); x += Game2DJpFont.Width(p.text) + gap;
            }
        }
        private readonly struct HeadTok
        {
            public readonly string icon, text;
            public readonly Color32 textCol;
            public readonly Color32? iconTint;
            public HeadTok(string icon, string text, Color32 textCol, Color32? iconTint = null)
            {
                this.icon = icon; this.text = text; this.textCol = textCol; this.iconTint = iconTint;
            }
        }

        // ── 敵の頭上の棒 ──

        /// <summary>敵の HP の棒 (旧 Game2DBattleFx.DrawEnemyHp の置き換え・新しい画面の間だけ): 棒・ダウンの目盛り・この手で削れる分 (金)・右に今の HP と −削れる分。
        /// 予告の行の下・頭のすぐ上。 その下に混乱の黄色いゲージ (ボスだけ・数字は頭上に触った時の板)。 体の揺れでは動かない。 大技の暗幕に合わせて暗くする。</summary>
        /// <param name="keep">網点で残す割合 (撃破の演出で敵の足もとが抜けるのと同じ値・Game2DBattleFx が渡す・ふだんは 1)。
        /// 2026-11-16: 敵が崩れて消えるのと一緒に、 敵の棒も網点で抜ける (勝った後は敵の棒を残さない ── 棒は敵の足もとに付いた敵の一部なので、 敵が居ない床に空の棒を残さない)。</param>
        public void DrawBar(BattleCanvas c, float keep = 1f)
        {
            if (_sim == null || _fx == null) return;
            _c = c; _dark = _fx.LcdDark; _keep = Mathf.Clamp01(keep);
            if (_dark <= 0.02f || _keep <= 0f) { _keep = 1f; return; }
            int ehp = _fx.EnemyHp, emax = Mathf.Max(1, _fx.EnemyMax);
            int x = BattleMotion.EX + BattleLcdLayout.EBarDx, y = HeadFeetNow + BattleLcdLayout.EBarDy, w = BattleLcdLayout.EBarW, h = BattleLcdLayout.EBarH;
            int inner = w - 2;
            Rect(x - 3, y - 1, w + 6, h + 2, Edge); Rect(x - 2, y, 2, h, PlateHi); Rect(x + w, y, 2, h, PlateHi);      // 両端の留め具
            if (_sim.downGaugeMax > 0)
            {
                int gy = y + h, gh = BattleLcdLayout.EGaugeH, gf = Mathf.Clamp(Mathf.RoundToInt(inner * _sim.downGauge / (float)_sim.downGaugeMax), 0, inner);      // 上の枠は HP の棒の下の枠と重ねる
                Rect(x, gy - 1, w, gh, Edge); Rect(x + 1, gy, inner, gh - 2, BarEmpty);
                if (gf > 0) Rect(x + 1, gy, gf, gh - 2, _sim.down ? Gold2 : Gold);
            }
            Rect(x, y, w, h, Edge); Rect(x + 1, y + 1, inner, h - 2, BarEmpty);
            int chipHp = _sim.ComboDock != null ? _sim.ComboDock.EnemyChipHp : 0;
            if (chipHp > ehp)
            {
                int chipW = Mathf.Clamp(Mathf.CeilToInt(inner * chipHp / (float)emax), 1, inner);
                Rect(x + 1, y + 1, chipW, h - 2, Gold2);
            }
            int fill = Mathf.Clamp(Mathf.CeilToInt(inner * ehp / (float)emax), ehp > 0 ? 1 : 0, inner);
            if (fill > 0) { Rect(x + 1, y + 1, fill, h - 2, RedC); Rect(x + 1, y + 1, fill, 1, RedHi); }
            // この手で削れる分 = 見込みの攻撃値 (Game2DBattleSim.GetWired の atk)。 判断の間だけ。
            //   2026-11-16 作者の決定「すべては攻撃力に統合」: 本体に見込みの関数は足さず、 敵の防御・会心・倍率の前の攻撃の値のまま出す (仮置きではない)
            int cut = _sim.CanOperate ? Mathf.Min(ehp, _sim.GetWired().atk) : 0;
            if (cut > 0 && fill > 0)
            {
                int cw = Mathf.Clamp(Mathf.RoundToInt(inner * cut / (float)emax), 1, fill);
                for (int i = 0; i < cw; i++) Rect(x + 1 + fill - cw + i, y + 1, 1, h - 2, ((i / 3) & 1) == 0 ? Gold : Gold2);
            }
            var m = _fx.marks;
            if (m.notches != null)
                for (int i = 0; i < m.notches.Length; i++)
                {
                    int nx = x + 1 + Mathf.Clamp(Mathf.RoundToInt(inner * m.notches[i]), 1, inner - 2);
                    bool cracked = i >= m.notchBroken && m.cracks != null && i < m.cracks.Length && m.cracks[i] >= 0;
                    if (cracked) { Rect(nx, y - 2, 1, 3, Heavy); Rect(nx, y + h - 1, 1, 3, Heavy); }
                    else { Rect(nx - 1, y - 2, 3, h + 4, Edge); Rect(nx, y - 1, 1, h + 2, i < m.notchBroken ? NotchDone : Gold2); }
                }
            int tx = x + w + BattleLcdLayout.ENumGap, ty = y + BattleLcdLayout.ENumDy;
            // 数は棒の右の小さい板の中 (今の HP と −削れる分)
            string hp = ehp.ToString(), cs = cut > 0 ? "-" + cut : null;
            int pw = Game2DJpFont.Width(hp) + (cs != null ? Game2DJpFont.Width(cs) + 4 : 0) + 8;
            Plate(tx, ty, pw, 15, WellC, PlateFaint, PlateLo, 1);
            Txt(hp, tx + 4, ty + 1, Bone, false);
            if (cs != null) Txt(cs, tx + 8 + Game2DJpFont.Width(hp), ty + 1, Gold2, false);
        }

        // ── 画面の残り (手札・床の出目・左下・右下・右上・左上・説明の帯) ──

        /// <summary>手札・出目・左下・右・上・説明の帯を打つ (敵の HP の棒の後・ダメージの数字の前)。</summary>
        public void DrawUi(BattleCanvas c)
        {
            if (!Drawing || _sim == null || _fx == null || _fx.IsIntro) return;
            _c = c; _dark = _fx.LcdDark; _keep = 1f; if (_dark <= 0.02f) return;
            var s = _sim;
            DrawPlayer();
            // 引っ込んだ部品は、 ずれで液晶の外へ出る。 1 コマの動きは MaxStepPerFrame まで (残像が 2 段に見えないように)
            if (_topOff < TopHide) { DrawRelics(); DrawInvAndDeck(); }
            if (_leftOff < LeftHide) DrawLeftCtl();
            DrawRight();
            if (_handOff < BattleLcdLayout.HandHide && s.board.Count > 0) for (int k = 0; k < s.board.Count; k++) DrawCard(k);
            if (_spHand.tgt < 0.5f) DrawFloor();      // 床の出目は札と一緒には動かさない (振り始めから見せる)
            if (s.ComboDock != null && s.ComboDock.Active) s.ComboDock.Draw(_c, _dark);
            DrawHint();
            DrawDragGhost();
            if (s.ComboDock == null || !s.ComboDock.Active) DrawTip();
        }

        /// <summary>左下: HP の板 (ハート・今/最大・食われる見込み・棒)。 棒の上の赤い縞 = 食われる分・青 = 覆った分。 解決の間・大技の格納の間も残す。</summary>
        private void DrawPlayer()
        {
            var s = _sim; int max = Mathf.Max(1, s.playerMax), hp = Mathf.Clamp(s.playerHp, 0, max);
            int px = BattleLcdLayout.LeftX, pw = BattleLcdLayout.LeftW, ny = BattleLcdLayout.MNumY;
            Plate(px, BattleLcdLayout.HpPlateY, pw, BattleLcdLayout.HpPlateH, PlateBody, PlateHi, PlateLo);
            Mask(HeartPx, px + 4, ny + 3, RedC);
            string hs = hp.ToString(); Txt(hs, px + 12, ny, Bone, false);
            int bx = BattleLcdLayout.HpBarX, by = BattleLcdLayout.MBarY, bw = BattleLcdLayout.HpBarW; const int bh = 5;
            Well(bx - 1, by - 1, bw + 2, bh + 2, BarEmpty);
            int e = Mathf.Clamp(Mathf.RoundToInt(bw * hp / (float)max), hp > 0 ? 1 : 0, bw);
            if (e > 0) { Rect(bx, by, e, bh, GreenC); Rect(bx, by, e, 1, GreenHi); Rect(bx, by + bh - 1, e, 1, GreenLo); }
            // 食われる分 (仮): 予告の攻撃値 (防御の後・ブロックの前) + 〈業火〉の烈炎。 覆った分 (仮): 見込みのブロック + シールド。 判断の間だけ
            int bite = !s.CanOperate || s.down || s.charging ? 0 : Mathf.Max(0, s.eatk) + Mathf.Max(0, s.burst);
            string net = null; Color32 netCol = RedC;
            if (bite > 0)
            {
                int cover = Guard();
                int wd = Mathf.Clamp(Mathf.RoundToInt(bw * Mathf.Min(bite, hp) / (float)max), 1, Mathf.Max(1, e));
                for (int j = 0; j < bh; j++) for (int i = 0; i < wd; i++) Px(bx + e - wd + i, by + j, (i + j) % 3 != 0 ? RedC : RedLo);
                if (cover > 0) { int cw = Mathf.Clamp(Mathf.RoundToInt(bw * Mathf.Min(cover, Mathf.Min(bite, hp)) / (float)max), 1, wd); Rect(bx + e - cw, by - 1, cw, bh + 2, BlueC); Rect(bx + e - cw, by - 1, cw, 1, Bone); }
                net = "-" + Mathf.Max(0, bite - cover); netCol = bite > cover ? RedC : BlueC;
            }
            int right = px + pw - 4, mx = px + 13 + Game2DJpFont.Width(hs); string ms = "/" + max;
            if (mx + Game2DJpFont.Width(ms) <= right - (net != null ? Game2DJpFont.Width(net) + 3 : 0)) Txt(ms, mx, ny, PlateHi, false);      // 入らない時は最大を省く
            if (net != null) TxtR(net, right, ny, netCol, false);
        }

        private int Shield => ItemSystem.PassiveSkills.PassiveSkillManager.Instance?.Context?.consShield ?? 0;
        private int Guard() => _sim.GetWired().blk + Shield;

        /// <summary>左下の残り: 「振り直す」の板・充電の板、 その上にシールド・与ダメの補正 (消耗品・〈徒労〉) の行。 大技の格納の間は左へ。</summary>
        private void DrawLeftCtl()
        {
            var s = _sim; int x = BattleLcdLayout.LeftX + LeftOff, w = BattleLcdLayout.LeftW; bool chg = ShowCharge;
            int rowY = (chg ? BattleLcdLayout.RerollY : BattleLcdLayout.HpPlateY) - BattleLcdLayout.LeftRowStep - 1;
            int sh = Shield;
            if (sh > 0) { Txt("シールド " + sh, x, rowY, BlueC); rowY -= BattleLcdLayout.LeftRowStep; }
            if (_hsKnown && (_hs.consOutgoingPct > 0 || _hs.toilCutPct > 0))
            {
                string add = (_hs.consOutgoingPct > 0 ? "与ダメ+" + _hs.consOutgoingPct + "%" : "")
                           + (_hs.toilCutPct > 0 ? (_hs.consOutgoingPct > 0 ? " " : "") + EventSystem.TimedEffects.BattleBoonRule.ToilName + "−" + _hs.toilCutPct + "%" : "");
                Txt(Game2DJpFont.Clip(add, 78), x, rowY, Gold2);
            }
            // 出番の無い時 (山札に充電の端子が無く充電も 0) は充電も振り直すも出さない
            if (!chg) return;
            // 振り直す: キーの絵 + 字 + 払う充電
            bool can = s.CanRerollNow; var rr = RerollRect(); var rc = can ? Bone : DimC;
            Plate(rr, PlateBody, can ? PlateHi : PlateFaint, PlateLo);
            Txt(KeyGlyph.E, rr.x + 3, rr.y + 2, rc, false); Txt("振り直す", rr.x + 18, rr.y + 2, rc, false);
            if (s.canReroll) TxtR("-" + s.rerollCost, rr.x + w - 4, rr.y + 2, can ? Chg : DimC, false);
            // 充電: 数の窓 + ランプ 10 個。 ランプ 1 個の明るさ = その位置を何巡ぶん満たしたか (0〜3・充電 30 で全部が満ちる)。 右の点 3 つ = 巡った回数
            var cr = ChargeRect(); int cy = cr.y, c = s.charge;
            Plate(cr, PlateBody, PlateHi, PlateLo);
            Mask(BoltPx, cr.x + 4, cy + 6, Chg);
            Well(cr.x + 9, cy + 3, 15, 12, WellC); TxtC(c.ToString(), cr.x + 17, cy + 3, Gold2, false);
            for (int i = 0; i < 10; i++)
            {
                int lx = cr.x + 27 + i * 4, lv = (c > i ? 1 : 0) + (c > 10 + i ? 1 : 0) + (c > 20 + i ? 1 : 0);
                Rect(lx, cy + 4, 3, 10, Edge); Rect(lx, cy + 5, 3, 8, lv == 0 ? ChgDark : lv == 1 ? ChgMid : lv == 2 ? Gold2 : Bone);
                if (lv >= 2) Px(lx, cy + 5, Bone);
            }
            for (int t = 0; t < 3; t++) Rect(cr.x + 69, cy + 4 + t * 4, 4, 2, t < Mathf.Min(3, (c + 9) / 10) ? Chg : ChgDark);
        }

        /// <summary>右の列の 1 個。 k &gt;= 0 = 板のボタン (on = 押せる)。 k &lt; 0 = 見込みの行: 左に色の印 (on = 成り立つ時は金)・押せる行 (再起動・オーバークロック) は板の面、 表示だけの行は暗い面。</summary>
        private void DrawSideItem(int k, Color32 col, bool on)
        {
            var r = SideRect(k);
            if (k >= 0) { Plate(r, PlateBody, on ? PlateHi : PlateFaint, PlateLo); Txt(SideLabel(k), r.x + 5, r.y + 2, col, false); return; }
            bool supHover = (k == -9 || k == -10) && _hoverZone == Zone.Support;
            Plate(r, k >= -2 ? PlateBody : WellC, supHover ? Bone : (k >= -2 ? PlateHi : (on ? Gold : PlateFaint)), PlateLo, 1);
            if (k == -9)
            {
                DrawSupportAmmoBar(r.x + 3, r.y + 4);
                string lbl = SideLabel(k);
                const string barrageTag = " 【弾幕完成】";
                if (lbl.EndsWith(barrageTag, System.StringComparison.Ordinal))
                {
                    string headStr = lbl.Substring(0, lbl.Length - barrageTag.Length);
                    Txt(headStr, r.x + 31, r.y + 1, col, false);
                    Txt(barrageTag, r.x + 31 + Game2DJpFont.Width(headStr), r.y + 1, BlueC, false);
                }
                else
                {
                    Txt(lbl, r.x + 31, r.y + 1, col, false);
                }
                return;
            }
            if (k == -4) { Rect(r.x + 2, r.y + 4, 4, 6, Edge); Rect(r.x + 3, r.y + 5, 2, 4, on ? Gold2 : ChgDark); if (on) Px(r.x + 3, r.y + 5, Bone); }      // ランプ
            else Rect(r.x + 2, r.y + 2, 2, r.height - 4, on ? Gold2 : PlateFaint);
            Txt(SideLabel(k), r.x + (k == -4 ? 8 : 6), r.y + 1, col, false);
        }

        /// <summary>援護の【装填】24dot ゲージ (上限 12 なら 1 装填 = 2dot、〈攻城の巨砲〉上限 24 なら 1 装填 = 1dot)。 配線見込みの増減も色分けして重ねる。</summary>
        private void DrawSupportAmmoBar(int gx, int gy)
        {
            _sim.GetSupportAmmoGauge(out int ammo, out int ammoAfter, out int cap, out bool barrageActive);
            const int inner = 24;
            Well(gx, gy, inner + 2, 6, BarEmpty);
            if (cap <= 0) return;
            int curW = Mathf.Clamp(Mathf.RoundToInt(inner * ammo / (float)cap), ammo > 0 ? 1 : 0, inner);
            int aftW = Mathf.Clamp(Mathf.RoundToInt(inner * ammoAfter / (float)cap), ammoAfter > 0 ? 1 : 0, inner);
            int baseW = Mathf.Min(curW, aftW);
            var fillCol = barrageActive ? BlueC : (ammo >= cap ? Gold2 : Chg);
            if (baseW > 0)
            {
                Rect(gx + 1, gy + 1, baseW, 4, fillCol);
                Rect(gx + 1, gy + 1, baseW, 1, barrageActive ? Bone : Gold2);
            }
            if (aftW > curW)
            {
                Rect(gx + 1 + curW, gy + 1, aftW - curW, 4, GreenHi);
            }
            else if (curW > aftW)
            {
                Rect(gx + 1 + aftW, gy + 1, curW - aftW, 4, RedHi);
            }
            if (cap > CombatSystem.SupportCore.DefaultCap)
            {
                Px(gx + 1 + inner / 2, gy, PlateHi);
                Px(gx + 1 + inner / 2, gy + 5, PlateHi);
            }
        }

        /// <summary>右: 操作のボタン (おまかせ・逃げる)・その上の見込みの行・「決める」(主のボタン)。</summary>
        private void DrawRight()
        {
            var s = _sim;
            if (s.CanOperate && _rightOff < RightHide)
            {
                DrawSideItem(0, Bone, true);
                DrawSideItem(1, _fleeArmed ? RedC : s.CanFlee ? Bone : DimC, s.CanFlee);
                // 見込みの行: 成り立つ時は金。 成り立たない時 ── 再起動・オーバークロックは選んでいれば白・選んでいなければ暗く / 起爆・ジャスト防御は暗く / ほかは白
                for (int k = -1; k >= -10; k--)
                {
                    if (!SideOn(k)) continue;
                    bool live = SideLive(k);
                    DrawSideItem(k, live ? Gold2 : k == -1 ? (s.rebootSel >= 0 ? Bone : DimC) : k == -2 ? (s.overclockOn ? Bone : DimC) : k >= -4 ? DimC : Bone, live);
                }
            }
            if (!GoVisible) return;
            bool en = s.ButtonEnabled;
            bool ready = en && (s.phase != Game2DBattleSim.P.Wire || AnyPlugged());
            var gr = GoRect(); var ink = ready ? Ink : en ? Bone : DimC; int cx = gr.x + gr.width / 2;
            Plate(gr, ready ? Amber : PlateBody, ready ? Gold2 : en ? PlateHi : PlateFaint, ready ? AmberLo : PlateLo, 3);
            for (int j = -4; j <= 4; j++) Rect(cx - 3, gr.y + 13 + j, 6 - Mathf.Abs(j), 1, ink);      // 進む印 (右向きの三角)
            TxtC(s.ButtonLabel, cx, gr.y + 26, ink, false);
        }

        private bool AnyPlugged() { foreach (var v in _sim.slot) if (v >= 0) return true; return false; }

        /// <summary>充電の玉と「振り直す」を出すか (2026-11-24・docs/GAME.md §23-35): 今の充電が 1 以上か、 ランの山札に充電の種類の端子がある時だけ。 出番の無いゲージは見せない。</summary>
        private bool ShowCharge
        {
            get
            {
                if (_sim.charge > 0) return true;
                var deck = GameManager.Instance?.Run?.terminalDeck;
                if (deck == null) return true;      // ランが無い戦闘 (単体の確認) は今までどおり出す
                foreach (var id in deck) if (TerminalCards.Get(id)?.kind == TerminalKind.Charge) return true;
                return false;
            }
        }

        // ── ラン指定の光る枠 (2026-11-24・チュートリアル・RunSpec.hints) ──
        //   今の敵・ターン (またはチャージ / 大技のターン) に合う行の部品を、 並びの順に 1 つずつ光らせる。 済んだ部品は飛ばす:
        //   出目 = どれかを挿した / 攻撃・防御・充電 = その種類の札に挿した / 振り直す = このターンに振り直した / 予告・充電の玉 = 1 秒見せた / 決める = 済まない (最後に置く)。
        //   光るのは判断の間だけ。 点滅は 8 コマ/秒の拍で 5 コマ点いて 3 コマ消える。 字は出さない。
        private string _hintKey; private float _hintAt;
        private const float HintLookSec = 1f;

        private void DrawHint()
        {
            var s = _sim; var foe = CombatManager.Instance?.CurrentEnemy;
            if (!s.CanOperate || !HandUp || foe == null) return;
            if (RunSpec.Current != null)
            {
                var parts = RunSpec.HintParts(foe.id, s.turn, s.charging, s.heavyIn == 0);
                if (parts == null) return;
                string key = foe.id + "/" + s.turn;
                if (key != _hintKey) { _hintKey = key; _hintAt = Time.unscaledTime; }
                float seen = Time.unscaledTime - _hintAt, look = 0f;
                foreach (var p in parts)
                {
                    bool done;
                    switch (p)
                    {
                        case RunSpec.PartIntent: case RunSpec.PartOrb: look += HintLookSec; done = seen >= look; break;
                        case RunSpec.PartDice: done = AnyPlugged(); break;
                        case RunSpec.PartAttack: done = KindPlugged(TerminalKind.Attack); break;
                        case RunSpec.PartBlock: done = KindPlugged(TerminalKind.Block); break;
                        case RunSpec.PartCharge: done = KindPlugged(TerminalKind.Charge); break;
                        case RunSpec.PartReroll: done = (ItemSystem.PassiveSkills.PassiveSkillManager.Instance?.Context?.rerollsThisTurn ?? 0) > 0; break;
                        default: done = false; break;
                    }
                    if (done) continue;
                    if ((int)(Time.unscaledTime * 8f) % 8 < 5)
                        foreach (var r in HintRects(p)) DrawHintFrame(r);
                    return;
                }
                return;
            }
            // 本編初回戦闘 1T 目の非ブロッキング 3 ステップ誘導 (「決める」押下または 1T 完了で TutorialTopics.Plug が立ち二度と出ない)
            if (s.turn != 1 || TutorialSeen.Has(TutorialTopics.Plug) || Game2DModal.Active || Game2DTutorial.Blocking) return;
            DrawFirstTurnGuide();
        }

        private void DrawFirstTurnGuide()
        {
            var s = _sim;
            bool blink = (int)(Time.unscaledTime * 8f) % 8 < 5;
            int h = Game2DJpFont.Cell + 6;
            if (!AnyPlugged())
            {
                if (_dragDie < 0)
                {
                    var dr = FocusRect(Part.Ports, false);
                    if (blink && dr.HasValue) DrawHintFrame(dr.Value);
                    const string text1 = "1/3 床のダイスをつかむ";
                    int bx = dr.HasValue ? dr.Value.x : BattleLcdLayout.FloorX;
                    int by = (dr.HasValue ? dr.Value.y : BattleLcdLayout.FloorY) - h - (s.rolled && s.roles.Count > 0 ? 18 : 6);
                    DrawHintBanner(text1, bx, by);
                    return;
                }
                bool anyCard = false;
                for (int c = 0; c < s.board.Count; c++)
                {
                    if (!s.CanPlugDie(_dragDie, c, out _)) continue;
                    anyCard = true;
                    if (blink) DrawHintFrame(CardRect(c));
                }
                if (!anyCard && blink)
                {
                    var hr = FocusRect(Part.Hand, false);
                    if (hr.HasValue) DrawHintFrame(hr.Value);
                }
                const string text2 = "2/3 カードへ挿す";
                int w2 = Game2DJpFont.Width(text2) + 10;
                DrawHintBanner(text2, (BattleLcdLayout.HandX0 + BattleLcdLayout.HandX1 - w2) / 2, BattleLcdLayout.HandY - BattleLcdLayout.Lift - h - 6);
                return;
            }
            if (blink && GoVisible) DrawHintFrame(GoRect());
            const string text3 = "3/3 「決める」を押す";
            int w3 = Game2DJpFont.Width(text3) + 10;
            int topY = BattleLcdLayout.SideY;
            for (int k = -1; k >= -10; k--) if (SideOn(k)) topY = Mathf.Min(topY, SideRect(k).y);
            DrawHintBanner(text3, BattleLcdLayout.SafeX1 + 1 - w3, topY - h - 5);
        }

        private void DrawHintFrame(RectInt r)
        {
            Frame1(r.x - 3, r.y - 3, r.width + 6, r.height + 6, Edge);
            Frame1(r.x - 2, r.y - 2, r.width + 4, r.height + 4, Amber);
        }

        private void DrawHintBanner(string text, int x, int y)
        {
            int w = Game2DJpFont.Width(text) + 10;
            int h = Game2DJpFont.Cell + 6;
            x = Mathf.Clamp(x, BattleLcdLayout.SafeX0, BattleLcdLayout.SafeX1 + 1 - w);
            y = Mathf.Clamp(y, BattleLcdLayout.SafeY0, BattleLcdLayout.SafeY1 + 1 - h);
            var bar = BarZone();
            if (new RectInt(x, y, w, h).Overlaps(bar)) y = Mathf.Clamp(bar.yMax + 2, BattleLcdLayout.SafeY0, BattleLcdLayout.SafeY1 + 1 - h);
            Rect(x - 1, y - 1, w + 2, h + 2, Edge);
            Box(x, y, w, h, TipBg, Amber);
            Txt(text, x + 5, y + 3, Gold2, false);
        }

        /// <summary>種類 k の札に出目を挿しているか。</summary>
        private bool KindPlugged(TerminalKind k)
        {
            foreach (var c in _sim.slot) if (c >= 0 && c < _sim.board.Count && TerminalCards.Get(_sim.board[c])?.kind == k) return true;
            return false;
        }

        /// <summary>光らせる部品の範囲 (札は、 その種類の札を全部)。</summary>
        private IEnumerable<RectInt> HintRects(string part)
        {
            TerminalKind k;
            switch (part)
            {
                case RunSpec.PartDice: { var r = FocusRect(Part.Ports, false); if (r.HasValue) yield return r.Value; yield break; }
                case RunSpec.PartIntent: yield return HeadRect(); yield break;
                case RunSpec.PartOrb: yield return ChargeRect(); yield break;
                case RunSpec.PartReroll: yield return RerollRect(); yield break;
                case RunSpec.PartGo: if (GoVisible) yield return GoRect(); yield break;
                case RunSpec.PartAttack: k = TerminalKind.Attack; break;
                case RunSpec.PartBlock: k = TerminalKind.Block; break;
                case RunSpec.PartCharge: k = TerminalKind.Charge; break;
                default: yield break;
            }
            for (int c = 0; c < _sim.board.Count; c++) if (TerminalCards.Get(_sim.board[c])?.kind == k) yield return CardRect(c);
        }

        /// <summary>右上: 山と捨て札 (と外した札) の枚数の板。 左上: 持ち物のボタン (袋の絵・航行の画面と同じ)。</summary>
        private void DrawInvAndDeck()
        {
            var dr = DeckRect();
            if (dr.width > 0) { Plate(dr, PlateBody, PlateHi, PlateLo); DeckLay(dr.x, dr.y, true); }
            var ir = InvRect(); bool can = !GameHooks.BotDriving;
            Plate(ir, PlateBody, can && _hasMouse && In(_mouse, ir) ? Amber : PlateHi, PlateLo);
            var m = Game2DKit.MonoIcon("bag"); var ic = can ? Bone : PlateFaint;
            if (m == null) TxtC("袋", ir.x + ir.width / 2, ir.y + 4, ic, false);
            else
            {
                int ox = ir.x + (ir.width - m.w) / 2, oy = ir.y + (ir.height - m.h) / 2;
                for (int j = 0; j < m.h; j++) for (int i = 0; i < m.w; i++) if (m.px[j * m.w + i].a >= 128) Px(ox + i, oy + j, ic);
            }
        }

        /// <summary>山の板の中身を左上 (x0, y) から並べ、 板の幅を返す (draw = false は幅だけ)。 山の印 + 山の数 | 捨 数 (| 外 数)。</summary>
        private int DeckLay(int x0, int y, bool draw)
        {
            var dk = CombatManager.Instance?.TerminalDeck; if (dk == null) return 0;
            int x = x0 + 4;
            if (draw) for (int j = 0; j < 3; j++) Rect(x, y + 4 + j * 3, 5, 1, PlateHi);
            x = DeckSeg(null, dk.draw.Count, x + 8, y, draw);
            x = DeckSeg("捨", dk.discard.Count, x, y, draw);
            if (dk.exiled.Count > 0) x = DeckSeg("外", dk.exiled.Count, x, y, draw);
            return x + 4 - x0;
        }
        private int DeckSeg(string label, int n, int x, int y, bool draw)
        {
            if (label != null)
            {
                if (draw) { Rect(x + 3, y + 3, 1, 9, PlateFaint); Txt(label, x + 7, y + 2, PlateHi, false); }
                x += 9 + Game2DJpFont.Width(label);
            }
            string s = n.ToString(); if (draw) Txt(s, x, y + 2, Bone, false);
            return x + Game2DJpFont.Width(s);
        }

        // ── カード ──

        private static readonly Dictionary<string, Color32[]> _art = new Dictionary<string, Color32[]>();
        private static readonly HashSet<string> _noArt = new HashSet<string>();
        /// <summary>カードの絵を札の名前で引く。 Resources/Game2D/CardArt/&lt;表示名&gt;.png (62×36・Unity GetPixels32 と同じ下の行から先頭) を読み、キャッシュする。</summary>
        public static Color32[] CardArt(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            id = TerminalCards.BaseOf(id);      // 強化した端子は基の端子と同じ絵 (2026-11-20)
            if (_noArt.Contains(id)) return null;
            if (_art.TryGetValue(id, out var a)) return a;
            string disp = TerminalCards.BaseDisplayNameOf(id);
            var t = Resources.Load<Texture2D>("Game2D/CardArt/" + disp);
            if (t == null && disp != id) t = Resources.Load<Texture2D>("Game2D/CardArt/" + id);
            if (t == null || t.width != BattleLcdLayout.ArtW || t.height != BattleLcdLayout.ArtH) { _noArt.Add(id); return null; }
            Color32[] px;
            if (t.isReadable) px = t.GetPixels32();
            else
            {
                var rt = RenderTexture.GetTemporary(t.width, t.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var prev = RenderTexture.active; Graphics.Blit(t, rt); RenderTexture.active = rt;
                var tmp = new Texture2D(t.width, t.height, TextureFormat.RGBA32, false);
                tmp.ReadPixels(new UnityEngine.Rect(0, 0, t.width, t.height), 0, 0); tmp.Apply(false);
                RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
                px = tmp.GetPixels32(); Object.Destroy(tmp);
            }
            return _art[id] = px;
        }

        /// <summary>カードの枠 (<b>仮</b>: 見本の card() と同じ単純な枠)。 枠の絵が決まったらここだけを差し替える (寸法は BattleLcdLayout)。</summary>
        private void DrawCardFrame(RectInt r, Color32 edge, Color32 band, string name, Color32 nameCol)
        {
            Rect(r.x - 1, r.y - 1, r.width + 2, r.height + 2, Edge);
            Rect(r.x, r.y, r.width, r.height, edge); Rect(r.x + 1, r.y + 1, r.width - 2, r.height - 2, CardBg);
            Rect(r.x + 1, r.y + 1, r.width - 2, BattleLcdLayout.BandH - 1, band);
            TxtC(Game2DJpFont.Clip(name, r.width - 4), r.x + r.width / 2, r.y + 1, nameCol, false);
            Rect(r.x + BattleLcdLayout.ArtX, r.y + BattleLcdLayout.ArtY, BattleLcdLayout.ArtW, BattleLcdLayout.ArtH, ArtBg);
        }

        private static Color32 Half(Color32 c) => new Color32((byte)(c.r / 2), (byte)(c.g / 2), (byte)(c.b / 2), 255);
        private readonly List<int> _cardDiceBuf = new List<int>(4);

        private void DrawCard(int s)
        {
            var sim = _sim; var d = TerminalCards.Get(sim.board[s]); if (d == null) return;
            var r = CardRect(s);
            var kc = Game2DTerminalLook.KindColor(d.kind);
            bool stopped = sim.IsStopped(s);
            bool dragging = _dragDie >= 0;
            int bumped = -1;
            bool fits = !stopped && (!dragging || sim.slot[_dragDie] == s || sim.CanPlugDie(_dragDie, s, out bumped));
            bool targetDrop = _dragCard >= 0 && _dragCard != s && sim.CanSetTarget(s, _dragCard);
            bool dim = stopped || (dragging && !fits) || (_dragCard >= 0 && !targetDrop && s != _dragCard);
            bool plugged = HasDie(s);
            var o = sim.ActivePreview; bool fires = o != null && o.fired.Contains(s);
            bool chosen = false, cand = sim.CanOperate && sim.IsTargetCandidate(s, out chosen);
            Color32 edge = kc, band = Game2DTerminalLook.Mix(kc, Game2DKit.Dark, 0.55f), nameCol = Bone;
            if (dim) { edge = Half(edge); band = Half(band); nameCol = DimC; }
            if (stopped) { edge = Faint; band = Game2DTerminalLook.Mix(kc, Game2DKit.Dark, 0.85f); }
            if (cand) edge = chosen ? ChosenEdge : CandEdge;
            if (targetDrop) edge = _hoverCard == s ? Game2DTerminalLook.Mix(ChosenEdge, Game2DKit.Ivory, 0.4f) : ChosenEdge;
            if (dragging && fits && _hoverCard == s) edge = Game2DTerminalLook.Mix(kc, Game2DKit.Ivory, 0.5f);
            else if (!dragging && _dragCard < 0 && _hoverCard == s) edge = Bone;      // 触っている札
            DrawCardFrame(r, edge, band, d.DisplayName, nameCol);
            // 絵 (Resources/Game2D/CardArt/*.png・万一欠落時のみ種別文字フォールバック。CardArt は下の行から並ぶため bottomUp: true)
            var art = CardArt(d.id);
            float k = dim ? 0.5f : 1f;
            if (art != null) Stamp(art, BattleLcdLayout.ArtW, BattleLcdLayout.ArtH, r.x + BattleLcdLayout.ArtX, r.y + BattleLcdLayout.ArtY, k, bottomUp: true);
            else TxtC(Game2DTerminalLook.KindShort(d.kind), r.x + r.width / 2, r.y + BattleLcdLayout.ArtY + BattleLcdLayout.ArtH / 2 - 4, dim ? DimC : Bone, false);
            // 差し口 (2 個挿せる札は 2 つ・仮)。 空なら出目の条件・挿すと出目
            int cap = Mathf.Max(1, d.capacity);
            var dice = _cardDiceBuf; dice.Clear();
            for (int i = 0; i < sim.slot.Length; i++) if (sim.slot[i] == s && i != _dragDie) dice.Add(i);
            for (int q = 0; q < cap; q++)
            {
                var sr = SockRect(r, q);
                Color32 sc = dim ? Half(kc) : kc;
                bool swapSock = dragging && fits && bumped >= 0 && q < dice.Count && dice[q] == bumped;
                if (dragging && fits && (dice.Count <= q || swapSock)) sc = _hoverCard == s ? Gold2 : Amber;      // 挿せる口・差し替え対象の口
                Rect(sr.x - 1, sr.y - 1, sr.width + 2, sr.height + 2, Edge);
                Box(sr.x, sr.y, sr.width, sr.height, SockBg, sc);
                if (q < dice.Count)
                {
                    int i = dice[q];
                    if (sim.phase != Game2DBattleSim.P.PRoll) DrawDie(sr.x + 1, sr.y + 1, sim.pd[i], plugged && !fires ? 0.6f : 1f);      // 挿したが発動しない = 暗く。 振っている間は、 挿した出目も画面の中央で回る (DrawFloor)
                    if (sim.IsRoleDie(i) && !swapSock) Frame1(sr.x, sr.y, sr.width, sr.height, Game2DKit.Gold);
                }
                else if (q == 0 && !string.IsNullOrEmpty(d.condLabel)) Txt(d.condLabel, sr.x + 2, sr.y + 4, dim ? Half(kc) : kc, false);
            }
            if (stopped) Rect(r.x + 2, r.y + BattleLcdLayout.ArtY + BattleLcdLayout.ArtH / 2, r.width - 4, 1, StopMark);      // 止まっている = 横切る 1 本の線
            //   撃の番号 (仮・2026-11-25): 攻撃の端子は挿した順に当たる。 絵の窓の左上に小さな札で 1 2 3 (液晶の字に ①②③ が無いので数字)
            int hitNo = d.kind == TerminalKind.Attack && (plugged || (sim.HasDragPreview && _hoverCard == s)) ? sim.HitNo(s) : 0;
            if (hitNo > 0) { int bx = r.x + BattleLcdLayout.ArtX + 1, by = r.y + BattleLcdLayout.ArtY + 1, bw = Game2DJpFont.Width(hitNo.ToString()) + 3; Box(bx, by, bw, Game2DJpFont.Cell + 2, Edge, Gold2); TxtC(hitNo.ToString(), bx + bw / 2, by + 1, Gold2, false); }
            // 札の上の印 (仮の字): 停止 / 対象・候補 / 不発 / 残す / 残り (2 個挿せる札)
            bool kept = sim.CanOperate && sim.IsKept(s);
            string label = stopped ? "停止" : cand ? (chosen ? "対象" : "候補") : plugged && !fires ? "不発" : kept ? "残す" : cap >= 2 && sim.Remaining(s) > 0 && plugged ? "残" + sim.Remaining(s) : null;
            if (label != null) TxtR(label, r.x + BattleLcdLayout.LabelRight, r.y + BattleLcdLayout.LabelY, stopped ? StopMark : kept ? Gold2 : cand && chosen ? Bone : label == "不発" ? DimC : KeepMark);      // 絵の窓の右上 (札の中)
        }

        // ── 床の出目 ──

        private readonly Color32[] _rollBuf = new Color32[Game2DDiceRoll.TexSize * Game2DDiceRoll.TexSize];

        /// <summary>回っている出目 (Game2DDiceRoll の 1 コマ・TexSize 四方・下の行から) を、 18×18 の左上 (x, y) に中心を合わせて打つ。</summary>
        private void DrawRolling(int i, int x, int y, bool rim = false)
        {
            var s = _sim; if (s.rollSeq == null || i >= s.rollSeq.Length) { if (rim) DieRim(Game2DDiceRoll.FaceImg(s.pd[i]), Game2DDiceRoll.Face, Game2DDiceRoll.Face, x, y, false); DrawDie(x, y, s.pd[i]); return; }
            Game2DDiceRoll.Render(_rollBuf, s.rollSeq[i], s.RollTime, Game2DDiceRoll.DurOf(i), false);
            int n = Game2DDiceRoll.TexSize, ox = x + Game2DDiceRoll.Face / 2 - Game2DDiceRoll.Reach, oy = y + Game2DDiceRoll.Face / 2 - Game2DDiceRoll.Reach;
            if (rim) DieRim(_rollBuf, n, n, ox, oy, true);
            for (int j = 0; j < n; j++)
                for (int k = 0; k < n; k++) { var c = _rollBuf[(n - 1 - j) * n + k]; if (c.a >= 128) Px(ox + k, oy + j, c); }
        }

        private void DrawFloor()
        {
            var s = _sim; int n = s.DiceCount; if (n == 0) return;
            for (int i = 0; i < n; i++)
            {
                bool rollPhase = s.phase == Game2DBattleSim.P.PRoll;
                if (i == _dragDie || (!rollPhase && i < s.slot.Length && s.slot[i] >= 0)) continue;
                BattleLcdLayout.FloorPos(i, out int x, out int y);
                if (_gather > 0f)
                {
                    BattleLcdLayout.RollPos(i, n, out int gx, out int gy); float u = _gather * _gather * (3f - 2f * _gather);
                    x = Mathf.RoundToInt(Mathf.Lerp(x, gx, u)); y = Mathf.RoundToInt(Mathf.Lerp(y, gy, u));
                }
                // 床の影 (網点・見本の楕円の影の代わり)
                for (int q = -1; q < Game2DDiceRoll.Face + 1; q++) if (((q + y) & 1) == 0) Px(x + q, y + Game2DDiceRoll.Face + 1, Edge);
                bool rim = BattleReadability.Outline;      // 読みやすさの A: 出目の周りに暗い縁と 1 ドットの落ち影
                if (s.Rolling(i)) DrawRolling(i, x, y, rim);
                else if (!s.rolled && s.phase != Game2DBattleSim.P.PRoll) { if (rim) { Rect(x - 1, y - 1, 20, 20, Edge); Rect(x + 1, y + 1, 19, 19, Edge); } Box(x, y, 18, 18, Game2DKit.Ivory, Edge); TxtC("?", x + 9, y + 3, Edge, false); }
                else { if (rim) DieRim(Game2DDiceRoll.FaceImg(s.pd[i]), Game2DDiceRoll.Face, Game2DDiceRoll.Face, x, y, false); DrawDie(x, y, s.pd[i]); }
                if (s.IsRoleDie(i)) Frame1(x - 1, y - 1, 20, 20, Game2DKit.Gold);
                if (_hoverCard < 0 && _hasMouse && In(_mouse, new RectInt(x, y, 18, 18)) && s.CanOperate) Frame1(x - 1, y - 1, 20, 20, Bone);
            }
            // 役 (仮): 床の出目の上に名前 (出目は金の縁)
            if (s.rolled && s.roles.Count > 0)
            {
                var k = s.roles[0]; int face = YachtRoles.FaceOf(k);
                string t = k == RoleKind.Straight ? "役 " + YachtRoles.NameOf(k)
                         : "役 " + YachtRoles.NameOf(k) + " (" + face + "・" + face + (YachtRoles.IsTriple(k) ? "・" + face : "") + ")";
                BattleLcdLayout.FloorPos(Mathf.Max(0, n - 1), out _, out int ty);
                Txt(t, BattleLcdLayout.FloorX, Mathf.Min(BattleLcdLayout.FloorY, ty) - 15, Gold);
            }
        }

        private void DrawDragGhost()
        {
            if (!_hasMouse) return;
            int mx = Mathf.FloorToInt(_mouse.x), my = Mathf.FloorToInt(_mouse.y);
            if (_dragDie >= 0 && _dragDie < _sim.DiceCount) DrawDie(mx - 9, my - 9, _sim.pd[_dragDie]);
            else if (_dragCard >= 0 && _dragCard < _sim.board.Count)
            {
                var d = TerminalCards.Get(_sim.board[_dragCard]); if (d == null) return;
                string dn = d.DisplayName;
                var kc = Game2DTerminalLook.KindColor(d.kind); int w = Game2DJpFont.Width(dn) + 8;
                Rect(mx - w / 2 - 1, my - 8, w + 2, 16, Edge); Box(mx - w / 2, my - 7, w, 14, Game2DTerminalLook.Mix(kc, Game2DKit.Dark, 0.55f), kc);
                TxtC(dn, mx, my - 6, Bone, false);
            }
        }

        // ── 説明の帯 ──

        /// <summary>敵の頭上の棒と、 その右の数 (今の HP・−削れる分) の範囲。 説明の帯はここに被せない。</summary>
        private RectInt BarZone()
        {
            int x = BattleMotion.EX + BattleLcdLayout.EBarDx, y = HeadFeetNow + BattleLcdLayout.EBarDy;
            int top = Mathf.Min(y - 3, y + BattleLcdLayout.ENumDy) - 1, bottom = Mathf.Max(y + BattleLcdLayout.EBarH + 3, y + BattleLcdLayout.ENumDy + Game2DJpFont.Cell + 2);
            return new RectInt(x - 2, top, BattleLcdLayout.EBarW + BattleLcdLayout.ENumGap + 64, bottom - top);
        }

        private void DrawTip()
        {
            if (_dragDie >= 0 || _dragCard >= 0 || !_hasMouse) return;
            List<string> lines = null; int head = 1; Color32 edge = DimC, headCol = Bone; RectInt anchor = default; bool above = true, dimCaps = false;
            if (_hoverCard >= 0 && _hoverCard < _sim.board.Count && HandUp)
            {
                var d = TerminalCards.Get(_sim.board[_hoverCard]); if (d == null) return;
                lines = CardTipLines(_hoverCard, d, out head); edge = headCol = Game2DTerminalLook.KindColor(d.kind); anchor = CardRect(_hoverCard); dimCaps = true;
            }
            else if (_hoverRelic >= 0 && _hoverRelic < _relics.Count && ExtrasUp)
            {
                lines = RelicTipLines(_relics[_hoverRelic], out head); edge = headCol = Chg; anchor = RelicRect(_hoverRelic); above = false; dimCaps = true;
            }
            else if (_hoverZone == Zone.Head) { lines = EnemyTipLines(out bool hasEnemyName); edge = RedC; headCol = hasEnemyName ? Gold2 : Bone; anchor = HeadRect(); above = false; }
            else if (_hoverZone == Zone.Hp) { lines = HpTipLines(); edge = GreenC; headCol = Bone; anchor = HpRect(); }
            else if (_hoverZone == Zone.Orb && ExtrasUp) { lines = OrbTipLines(); edge = headCol = Chg; anchor = ChargeRect(); }
            else if (_hoverZone == Zone.Deck && ExtrasUp) { lines = DeckTipLines(); edge = DimC; anchor = DeckRect(); above = false; }
            else if (_hoverZone == Zone.Support && ExtrasUp)
            {
                lines = _sim.SupportTipLines();
                edge = headCol = _sim.SupportLive ? Gold2 : SupportHudCol;
                anchor = SideRect(_hoverSupportRow == -10 && SideOn(-10) ? -10 : -9);
                above = true;
            }
            if (lines == null || lines.Count == 0) return;
            int n = Mathf.Min(BattleLcdLayout.TipLinesMax, lines.Count), lh = Game2DJpFont.LineH;
            int tw = 0; for (int i = 0; i < n; i++) tw = Mathf.Max(tw, Game2DJpFont.Width(lines[i]));
            int w = tw + 10, h = 6 + n * lh + 2;
            int x = Mathf.Clamp(anchor.x + anchor.width / 2 - w / 2, BattleLcdLayout.SafeX0, BattleLcdLayout.SafeX1 + 1 - w);
            int y = above ? anchor.y - h - 3 : anchor.y + anchor.height + 3;
            y = Mathf.Clamp(y, BattleLcdLayout.SafeY0, BattleLcdLayout.SafeY1 + 1 - h);
            // 敵の頭上の棒 (と右の数) に被るなら、 棒の上へ逃がす (2026-11-16・実機確認で行の多い帯が棒に被った)。 頭上の予告の行には被せない (体には重なってよい)
            var bar = BarZone();
            if (new RectInt(x, y, w, h).Overlaps(bar))
            {
                y = bar.y - h - 2;
                var hr = HeadRect();
                if (new RectInt(x, y, w, h).Overlaps(hr)) y = hr.yMax + 1;
            }
            Rect(x - 1, y - 1, w + 2, h + 2, Edge); Box(x, y, w, h, TipBg, edge);
            int[] capOff = null;
            bool[] capMask = dimCaps ? BuildCapDimMask(lines, head, n, out capOff) : null;
            for (int i = 0; i < n; i++)
            {
                if (i < head) Txt(lines[i], x + 5, y + 4 + i * lh, headCol, false);
                else TxtTerms(lines[i], x + 5, y + 4 + i * lh, Bone, capMask, capOff != null ? capOff[i] : 0);
            }
        }

        /// <summary>カードの全文 (旧画面の説明の帯と同じ中身): 名前 → 印 (種類・条件・レア・使い捨て・常設・軸) → 効果 → 止まっている / 残す / 対象。</summary>
        private List<string> CardTipLines(int f, TerminalDef d, out int head)
        {
            int iw = BattleLcdLayout.TipMaxW - 10; var run = GameManager.Instance?.Run; var sim = _sim;
            var l = new List<string> { d.DisplayName }; head = 1;
            bool withKind = d.DisplayName != Game2DTerminalLook.KindLabel(d.kind);
            string marks = Game2DTerminalLook.Marks(d, run, withKind);
            if (!string.IsNullOrEmpty(marks)) l.AddRange(Game2DJpFont.Lines(marks, iw));
            var body = new List<string>(Game2DJpFont.Lines(d.description, iw));
            var extra = new List<string>();
            if (sim.IsStopped(f)) extra.AddRange(Game2DJpFont.Lines(d.permanent ? "止まっている (このターンは挿せない)" : "止まっている (このターンは挿せない・次のターンまで手札に残る)", iw));
            if (sim.IsKept(f)) extra.AddRange(Game2DJpFont.Lines("次のターンへ残す ([押] で外す)", iw));
            else if (sim.CanKeep(f) && !sim.ShowingResult && sim.Remaining(f) > 0) extra.AddRange(Game2DJpFont.Lines("[押] 次のターンへ残す", iw));
            string tgt = _win != null ? _win.TargetLine(f) : null;
            if (tgt != null) extra.AddRange(Game2DJpFont.Lines(tgt, iw));
            if (!sim.ShowingResult && (d.baseId == TerminalIds.ReloadStand || d.baseId == TerminalIds.CommandArrow))
            {
                string supHint = sim.SupportCardHint(f, d);
                if (!string.IsNullOrEmpty(supHint)) extra.AddRange(Game2DJpFont.Lines(supHint, iw));
            }
            if (sim.IsTargetCandidate(f, out _)) extra.AddRange(Game2DJpFont.Lines("つかんで、 対象を取る札の上へ落とすと対象に決まる", iw));
            for (int q = 0; q < sim.board.Count && !sim.ShowingResult; q++)
                if (q != f && sim.IsPicker(q) && sim.TargetOf(q) == f) extra.AddRange(Game2DJpFont.Lines("〈" + TerminalCards.DisplayNameOf(sim.board[q]) + "〉の対象", iw));
            int over = l.Count + body.Count + extra.Count - BattleLcdLayout.TipLinesMax;
            if (over > 0) body.RemoveRange(Mathf.Max(0, body.Count - over), Mathf.Min(body.Count, over));      // 収まらない時は効果の末尾を削って、 状態の行を残す
            l.AddRange(body); l.AddRange(extra);
            return l;
        }

        /// <summary>敵の頭上に触った時: 先頭に敵名、続けて常設しない数 (敵の出目・攻撃・防御・ターン・激化の段と次の段まで・目盛りまで・不安定)。</summary>
        private List<string> EnemyTipLines(out bool hasEnemyName)
        {
            hasEnemyName = false;
            var s = _sim; var l = new List<string>();
            if (s.phase == Game2DBattleSim.P.ERoll) return l;
            var enemy = CombatManager.Instance?.CurrentEnemy ?? GameManager.Instance?.CurrentEnemy;
            if (enemy != null && !string.IsNullOrEmpty(enemy.displayName)) { l.Add(enemy.displayName); hasEnemyName = true; }
            var dice = new List<string>(); for (int i = 0; i < s.enemyDiceCount; i++) dice.Add(s.ed[i].ToString());
            l.Add("敵の出目 " + string.Join("・", dice) + " (計 " + s.EnemyDiceSum + ")");
            l.Add("攻撃 " + s.eatk + (s.burst > 0 ? " + 烈炎 " + s.burst : "") + "  防御 " + s.edef);
            l.Add("HP " + (_fx != null ? _fx.EnemyHp + "/" + _fx.EnemyMax : "-"));
            l.Add("ターン " + s.turn + "  激化 " + s.Stage + (s.NextStageIn >= 0 ? " (次まで " + s.NextStageIn + ")" : " (最大)"));
            if (s.downGaugeMax > 0) l.Add("混乱 " + s.downGauge + "/" + s.downGaugeMax + " (満ちるまで " + Mathf.Max(0, s.downGaugeMax - s.downGauge) + ")"
                + (s.downBreakNowKind == (int)CombatSystem.DownKind.Big ? " 今満たすと ダウン" : s.downBreakNowKind == (int)CombatSystem.DownKind.Stagger ? " 今満たすと よろめき"
                   : s.downBreakNowKind == (int)CombatSystem.DownKind.Resisted ? " 今満たすと 溜めで無効" : ""));
            int inst = GameManager.Instance != null ? GameManager.Instance.InstabilityFromEscalationThisCombat : 0;
            if (inst > 0) l.Add("不安定 +" + inst);
            return l;
        }

        /// <summary>左下の HP に触った時: HP・シールド・自分のステータス (旧画面のステータスの板)・見込みの内訳。</summary>
        private List<string> HpTipLines()
        {
            var s = _sim; var l = new List<string> { "HP " + s.playerHp + "/" + s.playerMax + (Shield > 0 ? "  シールド " + Shield : "") };
            if (_hsKnown)
            {
                l.Add("会心 " + Mathf.RoundToInt(_hs.critRate * 100f) + "% " + _hs.critMul.ToString("0.0") + "倍");
                l.Add("攻撃 " + _hs.attack + "  防御 " + _hs.defense + "  貫通 " + _hs.pen);
                if (_hs.consOutgoingPct > 0) l.Add("与ダメ +" + _hs.consOutgoingPct + "% (消耗品)");
                if (_hs.toilCutPct > 0) l.Add(EventSystem.TimedEffects.BattleBoonRule.ToilName + " 与えるダメージ −" + _hs.toilCutPct + "%");
            }
            if (s.CanOperate) l.Add("受ける見込み " + (s.down || s.charging ? 0 : s.eatk + s.burst) + " / 守り " + Guard() + " (目安)");
            return l;
        }

        private List<string> OrbTipLines()
        {
            var s = _sim; var l = new List<string> { "充電 " + s.charge };
            l.Add(s.canReroll ? "振り直す: 充電 " + s.rerollCost + " を払って全部の出目を振り直す (E)" : "いまは振り直せない");
            return l;
        }

        private static List<string> DeckTipLines()
        {
            var dk = CombatManager.Instance?.TerminalDeck; var l = new List<string>();
            if (dk == null) return l;
            l.Add("山札 " + dk.draw.Count + " 枚  捨て札 " + dk.discard.Count + " 枚");
            if (dk.exiled.Count > 0) l.Add("外した札 " + dk.exiled.Count + " 枚");
            return l;
        }

        // ── 秘宝の列 (#320 の左上の列を液晶の中へ移した・仮置き) ──
        //   中身は旧画面 (2026-11-16 に削除) の秘宝の列のまま。
        //   見え方は本体 (ItemSystem.PassiveSkills.RelicLookup) が品ごとに返す: 状態 = 光っている間は縁を光らせ絵を少し明るく・数・使用済みは暗く /
        //   出来事に反応する品 = 0.5 秒 (1 秒 8 コマの 4 コマ) 縁が光る / 【規則】の品 = 光らせない。

        private readonly List<string> _relics = new List<string>();
        private readonly Dictionary<string, float> _relicFlashAt = new Dictionary<string, float>();
        private int _relicSig = -1; private bool _relicHooked;
        private static readonly Color32 RelicGlow = new Color32(0xf0, 0xb4, 0x5a, 255);

        private void OnRelicFired(string id)
        {
            if (string.IsNullOrEmpty(id) || !Drawing || !_relics.Contains(id)) return;
            if (ItemSystem.PassiveSkills.RelicLookup.ModeOf(id, Env(), out _) != ItemSystem.PassiveSkills.RelicMode.Pulse) return;
            _relicFlashAt[id] = Time.unscaledTime;
            if (!GameHooks.BotDriving) Game2DSfx.Play("ui_tab", 0.5f, 1.3f);
        }

        private ItemSystem.PassiveSkills.RelicEnv Env()
        {
            var o = _sim != null ? _sim.ActivePreview : null;
            if (o != null && _sim.CanOperate) return new ItemSystem.PassiveSkills.RelicEnv { atkDice = o.attackDice, blockDice = o.blockDice };
            return ItemSystem.PassiveSkills.RelicEnv.Unknown;
        }

        private void RefreshRelics()
        {
            if (!_relicHooked) { ItemSystem.PassiveSkills.RelicFireProbe.OnRelicFired += OnRelicFired; _relicHooked = true; }
            var own = GameManager.Instance?.Run?.ownedPassiveItems;
            int sig = 17;
            if (own != null) unchecked { foreach (var id in own) sig = sig * 31 + (id ?? "").GetHashCode(); sig = sig * 31 + own.Count; }
            if (sig == _relicSig) return;
            _relicSig = sig; _relics.Clear();
            if (own == null) return;
            var db = ItemSystem.ItemDatabase.Instance;
            foreach (var id in own)
            {
                var data = db != null ? db.GetItem(id) : null;
                if (data != null && data.category == ItemSystem.ItemCategory.Weapon) continue;      // 武器は攻撃の絵で見えるので並べない
                if (!_relics.Contains(id)) _relics.Add(id);
            }
        }

        private static int RelicSlots => (BattleLcdLayout.RelicRight - BattleLcdLayout.RelicX) / BattleLcdLayout.RelicPitch;
        private RectInt RelicRect(int i) => new RectInt(BattleLcdLayout.RelicX + i * BattleLcdLayout.RelicPitch + LeftOff, BattleLcdLayout.RelicY + TopOff, 16, 16);
        private int RelicAt(Vector2 d)
        {
            int shown = _relics.Count <= RelicSlots ? _relics.Count : RelicSlots - 1;
            for (int i = 0; i < shown; i++) if (In(d, RelicRect(i))) return i;
            return -1;
        }

        private float RelicFlash(string id)
        {
            if (!_relicFlashAt.TryGetValue(id, out var t0)) return 0f;
            int step = (int)((Time.unscaledTime - t0) * 8f);
            return step < 0 || step >= 4 ? 0f : (4 - step) / 4f;
        }

        private void DrawRelics()
        {
            if (_relics.Count == 0) return;
            int slots = RelicSlots, n = _relics.Count, shown = n <= slots ? n : slots - 1, more = n - shown;
            var env = Env(); bool anyHidden = false;
            for (int i = 0; i < n; i++)
            {
                var id = _relics[i];
                var mode = ItemSystem.PassiveSkills.RelicLookup.ModeOf(id, env, out var v);
                float glow = mode == ItemSystem.PassiveSkills.RelicMode.State ? (v.lit ? 0.75f : 0f) : mode == ItemSystem.PassiveSkills.RelicMode.Pulse ? RelicFlash(id) : 0f;
                if (i >= shown) { if (glow > 0f) anyHidden = true; continue; }
                var r = RelicRect(i);
                var icon = Game2DKit.ItemIcon(id);
                float k = mode == ItemSystem.PassiveSkills.RelicMode.State && v.spent ? 0.45f : glow > 0f ? 1f + 0.15f * glow : 1f;
                Rect(r.x - 1, r.y - 1, 18, 18, Edge);
                if (icon != null) StampSrc(icon, r.x, r.y, 16, 16, k);
                else { string nm = ItemSystem.ItemDatabase.DisplayNameOf(id) ?? id; Txt(nm.Length > 0 ? nm.Substring(0, 1) : "?", r.x + 2, r.y + 2, Bone, false); }
                if (glow > 0f && !(mode == ItemSystem.PassiveSkills.RelicMode.State && v.spent))
                {
                    var gc = C(RelicGlow);
                    _c.Rect(r.x - 1, r.y - 1, 18, 1, gc, glow, true);
                    _c.Rect(r.x - 1, r.y + 16, 18, 1, gc, glow, true);
                    _c.Rect(r.x - 1, r.y, 1, 16, gc, glow, true);
                    _c.Rect(r.x + 16, r.y, 1, 16, gc, glow, true);
                }
                if (mode == ItemSystem.PassiveSkills.RelicMode.State && v.count >= 0) TxtR(v.count + (v.percent ? "%" : ""), r.x + 18, r.y + 7, Gold2);
                if (_hoverRelic == i) Rect(r.x, r.y + 17, 16, 1, Bone);
            }
            if (more > 0) Txt("+" + more, RelicRect(shown).x, RelicRect(shown).y + 2, anyHidden ? Chg : DimC);
        }

        /// <summary>KitSrc (上の行から) を w×h へ打つ (同じ大きさなら写すだけ・拡大縮小しない)。</summary>
        private void StampSrc(KitSrc s, int x, int y, int w, int h, float k)
        {
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    var c = s.px[(j * s.h / h) * s.w + (i * s.w / w)]; if (c.a < 128) continue;
                    Px(x + i, y + j, ScaleRgb(c, k));
                }
        }

        private static List<string> RelicTipLines(string id, out int head)
        {
            int iw = BattleLcdLayout.TipMaxW - 10;
            var data = ItemSystem.ItemDatabase.Instance?.GetItem(id);
            var l = new List<string>(Game2DJpFont.Lines(ItemSystem.ItemDatabase.DisplayNameOf(id) ?? id, iw)); head = l.Count;
            if (data != null)
            {
                bool any = false;
                if (data.passiveSkills != null) foreach (var ps in data.passiveSkills) if (!string.IsNullOrEmpty(ps.description)) { l.AddRange(Game2DJpFont.Lines(ps.description, iw)); any = true; }
                if (!any && !string.IsNullOrEmpty(data.description)) l.AddRange(Game2DJpFont.Lines(data.description, iw));
            }
            return l;
        }
    }
}
