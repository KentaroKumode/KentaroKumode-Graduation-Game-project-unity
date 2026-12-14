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
            ChgDark = new Color32(92, 70, 24, 255), BarEmpty = new Color32(38, 30, 30, 255), ArtBg = new Color32(20, 17, 19, 255),
            TipBg = new Color32(30, 26, 28, 255), Heavy = new Color32(0xff, 0xb3, 0x47, 255),
            Amber = Game2DKit.Amber,
            // 板 (Plate) の色: 面・明るい帯・暗い帯・押せない時の帯・くぼみ・琥珀の面の上の字
            PlateBody = Game2DKit.Off, PlateHi = Game2DKit.Dim, PlateLo = new Color32(0x1a, 0x15, 0x0f, 255), PlateFaint = Game2DKit.Faint,
            WellC = new Color32(0x14, 0x10, 0x0c, 255), Ink = Game2DKit.Dark, AmberLo = new Color32(0x8a, 0x5a, 0x14, 255),
            GreenLo = new Color32(70, 124, 78, 255), ChgMid = new Color32(176, 128, 40, 255),
            // ヴェスカシールド青 K5b タグ (案2)
            ShieldTagBody = new Color32(10, 22, 36, 255), ShieldTagRim = new Color32(78, 186, 236, 255),
            ShieldTxt = new Color32(124, 232, 255, 255), ShieldCut = new Color32(66, 174, 236, 255), ShieldBreak = new Color32(248, 252, 255, 255);
        private static readonly Color32 CandEdge = Game2DTerminalLook.Mix(Game2DKit.Ivory, Game2DKit.Off, 0.45f), ChosenEdge = Game2DKit.Ivory,
            KeepMark = Game2DTerminalLook.Mix(Game2DKit.Amber, Game2DKit.Ivory, 0.3f), StopMark = Game2DTerminalLook.Mix(Game2DKit.Blue, Game2DKit.Ivory, 0.45f),
            SupportHudCol = new Color32(0xd0, 0xa4, 0xe8, 255);

        // ── 状態 ──
        private Game2DSpring _spHand, _spStow, _spExtra; private bool _spInit;
        /// <summary>今のコマで描く ずれ (dot・ばねの値を 1 コマ <see cref="BattleLcdLayout.MaxStepPerFrame"/> までで追う): 手札 (下へ) / 左の列 (左へ) / 右の列 (右へ) / 上の行 (上へ) / 「決める」(右へ)。</summary>
        private int _handOff = BattleLcdLayout.HandHide, _peekOff = BattleLcdLayout.HandPeek, _leftOff, _rightOff, _topOff, _goOff;
        private const int LeftHide = 100, RightHide = 70, TopHide = 30;
        private Vector2 _mouse; private bool _hasMouse;
        private int _hoverCard = -1, _hoverRelic = -1; private Zone _hoverZone;
        /// <summary>出目を画面の中央へ集める割合 (互換保持・統一待機帯では _bandOpen を使用)。</summary>
        private float _gather; private const float GatherBack = 0.25f;
        // ── 統一待機帯 (A-3 案 A + 挙動 2: 中央ロール着地 → 帯展開と同時に 0.15s 左スライド、右へ役名＋ガイド文) ──
        private const int BandY0 = 138, BandY1 = 188, BandCy = 163, BandHalfH = 25;
        private const int BandDieY = 163, BandFloorY = 175;
        private const float BandSlideDur = 0.15f;
        private const float BandDissolveDur = 0.12f, BandGlideDur = 0.28f, BandPeriphFadeDur = 0.55f;
        private int _bandRollGen = -1;
        private bool _bandCommitted;
        private float _bandWaitT, _bandCommitT = 99f, _bandOpen;
        private bool _bandRoleFxFired, _bandHasLastRole;
        private RoleKind _bandLastRole;
        private bool BandWaiting => _sim != null && _sim.phase == Game2DBattleSim.P.Wire && _sim.rolled && !_bandCommitted;
        private int _dragDie = -1, _pressDie = -1, _pressCard = -1, _dragCard = -1; private bool _moved; private Vector2 _pressDot;
        private bool _fleeArmed;
        private CombatManager.HudStats _hs; private bool _hsKnown;
        private Game2DLiquidHpBar.SloshState _hpSlosh;
        private int _trackedHp = -1, _trackedMaxHp = -1;
        private static int _releaseFrame = -10;
        private enum Zone { None, Head, Hp, Orb, Deck, Support, Heat }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            _releaseFrame = -10;
            _art.Clear();
            _noArt.Clear();
        }

        /// <summary>出目・カードをつかんでいる間、コンボ演出・解決/援護演出再生中、および離した/スキップした直後は true (敵の詳細の窓 Game2DEnemyPanel を開かない)。</summary>
        public static bool PointerBusy => Instance != null && (Instance._dragDie >= 0 || Instance._dragCard >= 0 || Instance._pressDie >= 0 || Instance._pressCard >= 0 || (Instance._sim != null && (Instance._sim.ComboDock.Active || Instance._sim.Animating)) || Time.frameCount <= _releaseFrame + 1);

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
                || (_hasMouse && _mouse.x >= BattleLcdLayout.HandX0 - 4 && _mouse.x <= BattleLcdLayout.HandX1 + 4 && _mouse.y >= BattleLcdLayout.HandY + _peekOff - BattleLcdLayout.HoverLift - 4);
            _peekOff = Mathf.RoundToInt(_peekF = Mathf.SmoothDamp(_peekF, handTouch ? 0 : BattleLcdLayout.HandPeek, ref _peekVel, PeekEase, Mathf.Infinity, dt));      // 出だしと止まり際をゆるめる
            _gather = live && _sim.phase == Game2DBattleSim.P.PRoll ? 1f : Mathf.Max(0f, _gather - dt / GatherBack);      // 振っている間は中央・止まったら床へ戻る
            _leftOff = StepTo(_leftOff, Mathf.RoundToInt(ex * LeftHide)); _rightOff = StepTo(_rightOff, Mathf.RoundToInt(ex * RightHide));
            _topOff = StepTo(_topOff, Mathf.RoundToInt(ex * TopHide)); _goOff = StepTo(_goOff, Mathf.RoundToInt(_spStow.Value(1f, 0f) * RightHide));
            if (!live) { CancelAll(); ResetBandState(); _trackedHp = -1; _trackedMaxHp = -1; _relicBooted = false; _visRelics.Clear(); _relicFlashAt.Clear(); return; }
            StepBandState(dt);
            int curMax = Mathf.Max(1, _sim.playerMax), curHp = Mathf.Clamp(_sim.playerHp, 0, curMax);
            float curRatio = curHp / (float)curMax;
            if (_fx.IsIntro || _trackedHp < 0 || _trackedMaxHp != curMax)
            {
                _hpSlosh.Reset(curRatio);
                _trackedHp = curHp; _trackedMaxHp = curMax;
            }
            else if (curHp != _trackedHp)
            {
                int delta = _trackedHp - curHp;
                if (delta > 0) _hpSlosh.TriggerDamage(delta, curMax, curRatio, BattleLcdLayout.HpBarW);
                else _hpSlosh.TriggerHeal(-delta, curMax, curRatio);
                _trackedHp = curHp;
            }
            _hpSlosh.Step(dt, curRatio, BattleLcdLayout.HpBarW);
            // 自分のステータスは配線を決める間だけ読み直す (その後は本判定に取り込まれて二重に数えるので、 最後の値を出し続ける・旧画面と同じ)
            if (_sim.CanOperate && CombatManager.Instance != null) { _hs = CombatManager.Instance.PreviewHudStats(); _hsKnown = true; }
            if (!_sim.CanFlee) _fleeArmed = false;
            RefreshRelics();
            StepRelics(Time.unscaledTime, dt);

            bool parry = Game2DParryOverlay.Active || CombatManager.Instance?.PendingDecision?.kind == TurnPauseKind.LethalParry;
            bool ready = !Stowed && !Game2DModal.Active && !parry && _screen != null;
            _hasMouse = ready && Game2DPointer.TryLcdDot(_screen, out _mouse);      // 湾曲を戻した液晶の dot (2026-11-16〜 変換は TryLcdDot の中・後掛けはしない)
            // 持ち物の画面 (キー I) / ステータス見開き本 (キー C): 窓が出ている間・つかんでいる間・致死パリィ中は開かない
            if (ready && !PointerBusy && !Game2DTutorial.Blocking && Input.GetKeyDown(KeyCode.I)) OpenInventory();
            else if (ready && !PointerBusy && !Game2DTutorial.Blocking && Input.GetKeyDown(KeyCode.C)) OpenStatus();
            if (!_hasMouse) { _hoverCard = _hoverRelic = -1; _hoverZone = Zone.None; if (!ready) CancelAll(); _sim.ClearDragHover(); return; }
            if ((_pressDie >= 0 || _pressCard >= 0) && !Input.GetMouseButton(0) && !Input.GetMouseButtonUp(0)) { CancelAll(); return; }      // 画面の外で離した
            Pointer(_mouse);
            _sim.SetDragHover(_dragDie, _hoverCard);
        }

        private bool Stowed => _spStow.tgt > 0.5f || _spStow.x > 0.02f;
        /// <summary>大技の格納のばねの値 (0 = 出ている / 1 = 格納・QA の口 QaBattle が読む)。</summary>
        public float StowValue => _spStow.x;
        /// <summary>手札が収納中または収納済みか (解決フェーズ・援護射撃フェーズの間 true)。</summary>
        public bool IsHandStowing => _spHand.tgt >= 0.5f;
        private bool HandUp => _handOff == 0 && _spHand.tgt < 0.5f;
        /// <summary>左右・上の列が出ているか (押せるか・触った時の帯を出してよいか)。</summary>
        private bool ExtrasUp => _leftOff == 0 && _rightOff == 0 && _topOff == 0;
        /// <summary>手札の上げ下げがおよそ落ち着くまでの秒 (SmoothDamp)。</summary>
        private const float PeekEase = 0.12f;
        private float _peekF = BattleLcdLayout.HandPeek, _peekVel;
        private static int StepTo(int cur, int target) => cur + Mathf.Clamp(target - cur, -BattleLcdLayout.MaxStepPerFrame, BattleLcdLayout.MaxStepPerFrame);


        private void ResetBandState()
        {
            _bandRollGen = -1;
            _bandCommitted = false;
            _bandWaitT = 0f;
            _bandCommitT = 99f;
            _bandOpen = 0f;
            _bandRoleFxFired = false;
            _bandHasLastRole = false;
        }

        private void StepBandState(float dt)
        {
            if (_sim == null) return;
            if (_sim.rollGeneration != _bandRollGen)
            {
                _bandRollGen = _sim.rollGeneration;
                _bandCommitted = false;
                _bandWaitT = 0f;
                _bandCommitT = 99f;
                _bandOpen = 0f;
                _bandRoleFxFired = false;
                _bandHasLastRole = false;
            }
            if (_sim.phase == Game2DBattleSim.P.PRoll)
            {
                float openStart = Mathf.Max(0f, _sim.RollTotalDur - 0.10f);
                _bandOpen = Mathf.Clamp01((_sim.t - openStart) / 0.10f);
                if (_sim.roles.Count > 0) { _bandHasLastRole = true; _bandLastRole = _sim.roles[0]; }
            }
            else if (_sim.phase == Game2DBattleSim.P.Wire)
            {
                if (!_bandCommitted)
                {
                    if (_sim.roles.Count > 0) { _bandHasLastRole = true; _bandLastRole = _sim.roles[0]; }
                    // キー操作 (1〜9 / Q) や自動配線で既にダイスが挿さっていれば即確定
                    if (AnyPlugged()) { CommitRollBand(true); return; }
                    _bandWaitT += dt;
                    _bandOpen = Mathf.Min(1f, _bandOpen + dt / 0.08f);
                }
                else
                {
                    _bandCommitT += dt;
                    _bandOpen = Mathf.Clamp01(1f - _bandCommitT / BandDissolveDur);
                }
            }
            else
            {
                _bandOpen = 0f;
                _bandCommitT = 99f;
            }
        }

        /// <summary>統一待機帯を確定解除: 帯 0.12s 消去・他ダイス床滑空・成立役 FXB2 を 1 回再生する。</summary>
        private void CommitRollBand(bool playRoleFx = true)
        {
            if (_bandCommitted) return;
            _bandCommitted = true;
            _bandCommitT = 0f;
            if (_sim != null && _sim.roles.Count > 0)
            {
                _bandHasLastRole = true;
                _bandLastRole = _sim.roles[0];
                if (playRoleFx && !_bandRoleFxFired && _fx != null)
                {
                    _bandRoleFxFired = true;
                    _fx.PlayRoleFx(_sim.roles[0]);
                }
            }
        }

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
            bool supHit = ExtrasUp && sim.CanOperate && sim.HasSupport && In(d, SupportGaugeRect());
            bool heatHit = ExtrasUp && sim.CanOperate && sim.HasHeat && In(d, HeatGaugeRect());
            _hoverZone = supHit ? Zone.Support : heatHit ? Zone.Heat : In(d, HeadRect()) ? Zone.Head : (ShowCharge && In(d, ChargeRect())) || (ShowReroll && In(d, RerollRect())) ? Zone.Orb : In(d, HpRect()) ? Zone.Hp : In(d, DeckRect()) ? Zone.Deck : Zone.None;
            if (Input.GetMouseButtonDown(0))
            {
                if (ExtrasUp && sim.CanOperate)
                {
                    if (sim.HasSupport && In(d, SupportHelpRect())) { Game2DTutorial.OpenTopic(TutorialTopics.Support); return; }
                    if (sim.HasHeat && In(d, HeatHelpRect())) { Game2DTutorial.OpenTopic(TutorialTopics.Rinkai); return; }
                }
                int die = HandUp ? DieAt(d) : -1;
                if (die >= 0)
                {
                    if (sim.CanOperate) { CommitRollBand(); _pressDie = die; _pressDot = d; _moved = false; }
                    else Game2DSfx.Play("ui_click");
                    return;
                }
                if (_hoverCard >= 0) { if (sim.CanOperate) { CommitRollBand(); _pressCard = _hoverCard; _pressDot = d; _moved = false; } return; }
                if (ExtrasUp && In(d, InvRect())) { OpenInventory(); return; }
                if (ExtrasUp && In(d, StatusRect())) { OpenStatus(); return; }
                if (ExtrasUp && sim.CanOperate && ShowReroll && In(d, RerollRect())) { if (sim.CanRerollNow) sim.Reroll(); else Game2DSfx.Play("ui_click"); return; }
                if (ExtrasUp && sim.CanOperate)
                {
                    if (In(d, SideRect(1))) { PressFlee(); return; }
                    if (!BandWaiting)
                    {
                        if (In(d, SideRect(0))) { CommitRollBand(); sim.AutoWire(); return; }
                        if (sim.HasReboot && In(d, SideRect(-1))) { CommitRollBand(); sim.CycleReboot(); return; }
                        if (sim.HasOverclock && In(d, SideRect(-2))) { CommitRollBand(); sim.ToggleOverclock(); return; }
                    }
                }
                if (GoVisible && In(d, GoRect())) { if (sim.ButtonEnabled) { CommitRollBand(false); _fleeArmed = false; sim.Button(); } return; }
            }
            else if (Input.GetMouseButtonDown(1) && sim.CanOperate && HandUp)
            {
                int die = DieAt(d);
                if (die >= 0) { CommitRollBand(); sim.CycleWire(die, -1); return; }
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
                    else if (sim.IsStopped(card)) Game2DSfx.Error();      // 止まったカードを押した (#210)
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
                    else Game2DSfx.Error();      // 挿せない札（停止カード含む）: 出目は元の所に残る (#209・#210)
                }
                else if (sim.slot[dragDie] >= 0) sim.Unplug(dragDie);      // 札の外で離した = 床へ戻す
                return;
            }
            if (dragCard >= 0 && over >= 0 && !sim.SetTarget(over, dragCard)) Game2DSfx.Error();      // 候補の札を、 対象を取る札の上へ落とす = 対象に決める (#209)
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

        private void OpenStatus()
        {
            if (Game2DParryOverlay.Active || CombatManager.Instance?.PendingDecision?.kind == TurnPauseKind.LethalParry) return;
            if (_win != null) _win.OpenStatus();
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

        /// <summary>手札が展開状態か (半顔出し中はホバー最前面リフト・左右逃げを掛けない)。</summary>
        private bool HandExpanded => _peekOff <= 16;

        /// <summary>現在最前面へ持ち上げて強調するカード番号 (-1 = なし)。</summary>
        private int FocusCard => HandExpanded && _sim != null && _hoverCard >= 0 && _hoverCard < _sim.board.Count ? _hoverCard : -1;

        /// <summary>ホバーによる左右逃げ・持ち上げを含めない基準のカード範囲 (ヒットテスト安定用)。</summary>
        private RectInt CardRectBase(int s)
        {
            BattleLcdLayout.CardPos(s, _sim.board.Count, out int x, out int arc);
            bool die = HasDie(s);      // サイコロを挿した札は、 手札が下へ隠れている間も上に出したまま (挿した目が見える)
            int y = BattleLcdLayout.HandY + arc + (die ? _handOff - BattleLcdLayout.Lift : HandOff);
            return new RectInt(x, y, BattleLcdLayout.CardW, BattleLcdLayout.CardH);
        }

        /// <summary>カード s の表示範囲 (持ち上げ・ホバー最前面リフト・左右逃げ・引っ込めを含む)。</summary>
        private RectInt CardRect(int s)
        {
            int focus = FocusCard;
            int spread = focus >= 0 ? BattleLcdLayout.HoverSpread : 0;
            BattleLcdLayout.CardPos(s, _sim.board.Count, focus, spread, out int x, out int arc);
            bool die = HasDie(s);
            int baseY = BattleLcdLayout.HandY + arc + (die ? _handOff - BattleLcdLayout.Lift : HandOff);
            if (s == focus) baseY -= BattleLcdLayout.HoverLift;
            return new RectInt(x, baseY, BattleLcdLayout.CardW, BattleLcdLayout.CardH);
        }

        private static RectInt SockRect(RectInt card, int k, int cap = 1)
            => new RectInt(card.x + BattleLcdLayout.SockXOf(k, cap), card.y + BattleLcdLayout.SockY, BattleLcdLayout.SockSize, BattleLcdLayout.SockSize);

        /// <summary>d の下のカード (描画 Z 順の逆順。ホバー中カードはリフト後矩形で吸着し境界チラつきを防ぐ)。 except = つかんでいる札。</summary>
        private int CardAt(Vector2 d, int except)
        {
            int count = _sim.board.Count;
            int focus = FocusCard;
            if (focus >= 0 && focus != except && In(d, CardRect(focus))) return focus;
            if (!HandExpanded)
            {
                // 半顔出し時: 常時露出している挿し済み札が手前、半顔出し札が奥
                for (int s = count - 1; s >= 0; s--) if (s != except && HasDie(s) && In(d, CardRectBase(s))) return s;
                for (int s = count - 1; s >= 0; s--) if (s != except && !HasDie(s) && In(d, CardRectBase(s))) return s;
                return -1;
            }
            for (int s = count - 1; s >= 0; s--) if (s != except && In(d, CardRectBase(s))) return s;
            return -1;
        }

        /// <summary>ロール演出中のダイス i (n 個中) の着地中心座標 (画面中央)。</summary>
        private static void BandRollDiePos(int i, int n, out int cx, out int cy)
        {
            int step = n > 1 ? Mathf.Min(56, 260 / (n - 1)) : 0;
            cx = 240 + Mathf.RoundToInt((i - (n - 1) * 0.5f) * step);
            cy = BandDieY;
        }

        /// <summary>待機帯上のダイス i (n 個中) の現在中心座標 (中央着地から BandSlideDur で左列へスライド)。</summary>
        private void BandWaitDiePos(int i, int n, out int cx, out int cy)
        {
            BandRollDiePos(i, n, out int rx, out cy);
            int step = n > 1 ? Mathf.Min(38, 120 / (n - 1)) : 0;
            int lx = 126 + Mathf.RoundToInt((i - (n - 1) * 0.5f) * step);
            float u = Mathf.Clamp01(_bandWaitT / BandSlideDur);
            float e = 1f - (1f - u) * (1f - u) * (1f - u);
            cx = Mathf.RoundToInt(Mathf.Lerp(rx, lx, e));
        }

        /// <summary>出目 i の今の場所 (待機帯・床・挿した札の差し口の中)。</summary>
        private RectInt DieRect(int i)
        {
            if (BandWaiting)
            {
                BandWaitDiePos(i, _sim.DiceCount, out int bx, out int by);
                return new RectInt(bx - 14, by - 14, 28, 28);
            }
            int s = i < _sim.slot.Length ? _sim.slot[i] : -1;
            if (s >= 0 && s < _sim.board.Count)
            {
                var td = TerminalCards.Get(_sim.board[s]);
                int cap = td != null ? Mathf.Max(1, td.capacity) : 1;
                int k = 0; for (int j = 0; j < i; j++) if (_sim.slot[j] == s) k++;
                var sr = SockRect(CardRect(s), k, cap);
                return new RectInt(sr.x + 1, sr.y + 1, Game2DDiceRoll.Face, Game2DDiceRoll.Face);
            }
            BattleLcdLayout.FloorPos(i, out int x, out int y);
            return new RectInt(x - 1, y - 1, 20, 20);
        }

        private int DieAt(Vector2 d)
        {
            for (int i = _sim.DiceCount - 1; i >= 0; i--) if (In(d, DieRect(i))) return i;
            return -1;
        }

        private RectInt ChargeRect() => new RectInt(BattleLcdLayout.LeftX + LeftOff, BattleLcdLayout.ChgY, BattleLcdLayout.LeftW, BattleLcdLayout.ChgH);
        private RectInt RerollRect() => new RectInt(BattleLcdLayout.LeftX + LeftOff, ShowCharge ? BattleLcdLayout.RerollY : BattleLcdLayout.ChgY, BattleLcdLayout.LeftW, BattleLcdLayout.RerollH);
        private static RectInt HpRect() => new RectInt(BattleLcdLayout.LeftX, BattleLcdLayout.HpPlateY, BattleLcdLayout.LeftW, BattleLcdLayout.HpPlateH);
        private RectInt DeckRect() { int w = DeckLay(0, 0, false); return new RectInt(BattleLcdLayout.DeckRight - w + RightOff, BattleLcdLayout.DeckY + TopOff, w, BattleLcdLayout.DeckH); }
        private RectInt InvRect() => new RectInt(BattleLcdLayout.InvX + LeftOff, BattleLcdLayout.InvY + TopOff, BattleLcdLayout.InvSize, BattleLcdLayout.InvSize);
        private RectInt StatusRect() => new RectInt(BattleLcdLayout.StatusX + LeftOff, BattleLcdLayout.StatusY + TopOff, BattleLcdLayout.StatusSize, BattleLcdLayout.StatusSize);
        private RectInt HeadRect()
        {
            int top = HeadFeetNow + BattleLcdLayout.HeadNextDy - 3;
            int bot = HeadFeetNow + BattleLcdLayout.EBarDy + BattleLcdLayout.EBarH + BattleLcdLayout.EGaugeH + 2;
            return new RectInt(BattleMotion.EX - 70, top, 200, bot - top);      // 前触れの行からニキシー管・右シールドタグまで
        }
        /// <summary>頭上の表示の基準の足もと (敵の頭の高さに付いていく・体の揺れは含めない)。</summary>
        private int HeadFeetNow => _fx != null ? _fx.HeadFeetNow : BattleMotion.FloorY;

        private static readonly string[] SideLabels = { "おまかせ", "逃げる" };
        /// <summary>k = 0・1: おまかせ・逃げる / −1: 【再起動】(〈二股の導線〉) / −2: 【オーバークロック】(〈雷鳴の太鼓〉)。予測パネルは廃止し操作ボタン専用とする。</summary>
        private string SideLabel(int k) => k == -1 ? _sim.RebootLabel : k == -2 ? _sim.OverclockLabel : k == 1 && _fleeArmed ? "本当に?" : SideLabels[k];
        /// <summary>k == 0: おまかせ (右下の主補助ボタン)。 k == 1: 逃げる (右上へ物理分離)。 k &lt; 0: 操作トグル (−1/−2・おまかせの上へ下から詰める)。</summary>
        private RectInt SideRect(int k)
        {
            if (k == 1) return new RectInt(BattleLcdLayout.FleeX + RightOff, BattleLcdLayout.FleeY + TopOff, BattleLcdLayout.FleeW, BattleLcdLayout.FleeH);
            if (k >= 0) return new RectInt(BattleLcdLayout.SideX + RightOff, BattleLcdLayout.SideY, BattleLcdLayout.SideW, BattleLcdLayout.SideH);
            int w = Game2DJpFont.Width(SideLabel(k)) + 18, row = 0;
            for (int j = -1; j > k; j--) if (SideOn(j)) row++;
            return new RectInt(BattleLcdLayout.SideRight - w + RightOff, BattleLcdLayout.ReadY - row * BattleLcdLayout.ReadStep, w, BattleLcdLayout.ReadH);
        }
        /// <summary>右列の操作トグル k (−1・−2) を出すか。</summary>
        private bool SideOn(int k)
        {
            var s = _sim;
            return k == -1 ? s.HasReboot : k == -2 && s.HasOverclock;
        }
        /// <summary>右列の操作トグル k が有効化されているか (金で出す)。</summary>
        private bool SideLive(int k)
        {
            var s = _sim;
            return k == -1 ? s.RebootLive : k == -2 && s.OverclockLive;
        }
        private const int GaugeHelpW = 12;
        private int LeftGaugeWidth()
        {
            int rw = 94;
            if (_sim.HasSupport)
            {
                _sim.GetSupportAmmoGauge(out int ammo, out _, out int cap);
                rw = Mathf.Max(rw, 34 + Game2DJpFont.Width("装填" + ammo + "/" + cap) + 6 + GaugeHelpW);
            }
            if (_sim.HasHeat)
            {
                _sim.GetHeatGauge(out int meter, out int thresh);
                rw = Mathf.Max(rw, 34 + Game2DJpFont.Width("臨界" + meter + "/" + thresh) + 6 + GaugeHelpW);
            }
            return rw;
        }
        /// <summary>左列の援護【装填】現在値ゲージの矩形 (射撃演出中の左側 (16, 86) と位置を統一)。</summary>
        private RectInt SupportGaugeRect() => new RectInt(BattleLcdLayout.LeftX + LeftOff, 86, LeftGaugeWidth(), 18);
        /// <summary>左列の臨界現在値ゲージの矩形 (援護と枠幅を揃え、援護表示時は直下へ並べる)。</summary>
        private RectInt HeatGaugeRect() => new RectInt(BattleLcdLayout.LeftX + LeftOff, _sim.HasSupport ? 106 : 86, LeftGaugeWidth(), 18);
        private RectInt SupportHelpRect() { var r = SupportGaugeRect(); return new RectInt(r.xMax - 12, r.y + 3, 10, 12); }
        private RectInt HeatHelpRect() { var r = HeatGaugeRect(); return new RectInt(r.xMax - 12, r.y + 3, 10, 12); }
        private bool GoVisible => _sim.phase == Game2DBattleSim.P.Wire;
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
                    for (int i = 0; i < n; i++) { var r = DieRect(i); x0 = Mathf.Min(x0, r.x); y0 = Mathf.Min(y0, r.y); x1 = Mathf.Max(x1, r.xMax); y1 = Mathf.Max(y1, r.yMax); }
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

        /// <summary>板: K5b 1×1 dot 枠 (Kenney #009) + 1px 黒影縁 + 面。 16×16 未満の極小板は 1px 枠へ安全フォールバック。</summary>
        private void Plate(int x, int y, int w, int h, Color32 body, Color32 hi, Color32 lo, int cut = 2)
            => PlateTint(x, y, w, h, body, Game2DKit.K5bTintFromHi(hi));

        /// <summary>板: K5b 1×1 dot 枠を任意の直接色 tint (青シールドタグ等) で描画する。</summary>
        private void PlateTint(int x, int y, int w, int h, Color32 body, Color32 tint)
        {
            if (w <= 2 || h <= 2) return;
            var mask = Game2DKit.K5bMask1x;
            if (mask == null || w < 16 || h < 16)
            {
                Rect(x, y, w, h, Edge);
                Rect(x + 1, y + 1, w - 2, h - 2, body);
                if (w >= 4 && h >= 4)
                {
                    Rect(x + 1, y + 1, w - 2, 1, tint); Rect(x + 1, y + h - 2, w - 2, 1, tint);
                    Rect(x + 1, y + 1, 1, h - 2, tint); Rect(x + w - 2, y + 1, 1, h - 2, tint);
                }
                return;
            }
            Rect(x + 1, y + 1, w - 2, h - 2, body);
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    if (!Game2DKit.SampleK5b(mask, 24, 5, w, h, i, j)) continue;
                    Px(x + i + 1, y + j, Edge);
                    Px(x + i, y + j + 1, Edge);
                    Px(x + i + 1, y + j + 1, Edge);
                    Px(x + i - 1, y + j, Edge);
                    Px(x + i, y + j - 1, Edge);
                }
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                    if (Game2DKit.SampleK5b(mask, 24, 5, w, h, i, j))
                        Px(x + i, y + j, tint);
        }
        private void Plate(RectInt r, Color32 body, Color32 hi, Color32 lo, int cut = 2) => Plate(r.x, r.y, r.width, r.height, body, hi, lo, cut);
        /// <summary>くぼみ: 上と左に暗い縁。</summary>
        private void Well(int x, int y, int w, int h, Color32 c) { Rect(x, y, w, h, c); Rect(x, y, w, 1, Edge); Rect(x, y, 1, h, Edge); }
        /// <summary>1 色の小さな絵 ('#' の所を打つ)。</summary>
        private void Mask(string[] m, int x, int y, Color32 c)
        {
            for (int j = 0; j < m.Length; j++) for (int i = 0; i < m[j].Length; i++) if (m[j][i] != ' ') Px(x + i, y + j, c);
        }
        /// <summary>BSprite (上の行が先頭・RGBA) を _keep / _dark 対応で 1 dot ずつ打つ (mul = RGB 明度倍率)。</summary>
        private void StampSprite(BSprite s, int x, int y, float mul = 1f)
        {
            if (s == null) return;
            for (int j = 0; j < s.h; j++)
                for (int i = 0; i < s.w; i++)
                {
                    int k = (j * s.w + i) * 4;
                    byte a = s.d[k + 3];
                    if (a < 8) continue;
                    if (a >= 250)
                        Px(x + i, y + j, ScaleRgb(new Color32(s.d[k], s.d[k + 1], s.d[k + 2], 255), mul));
                    else if (Kept(x + i, y + j))
                    {
                        float d = _dark * mul;
                        _c.Put(x + i, y + j, d >= 0.999f ? new Col(s.d[k], s.d[k + 1], s.d[k + 2]) : new Col(s.d[k] * d, s.d[k + 1] * d, s.d[k + 2] * d), a / 255f);
                    }
                }
        }
        private static readonly string[] BoltPx = { " ##", "## ", "###", " ##", "## " };

        // 激化 5×5 ダイヤ灯火パレット (段階 1..5: 淡金→金橙→橙→炎→真紅白熱)
        private static readonly Color32 PipOffEdge = new Color32(42, 38, 44, 255), PipOffHi = new Color32(88, 82, 90, 255), PipOffMid = new Color32(66, 62, 68, 255);
        private static readonly Color32[] PipHi   = { new Color32(248, 232, 168, 255), new Color32(255, 230, 144, 255), new Color32(255, 222, 122, 255), new Color32(255, 212, 120, 255), new Color32(255, 252, 232, 255) };
        private static readonly Color32[] PipTop  = { new Color32(224, 196, 118, 255), new Color32(248, 182,  66, 255), new Color32(252, 152,  54, 255), new Color32(248,  94,  56, 255), new Color32(255, 138,  60, 255) };
        private static readonly Color32[] PipMid  = { new Color32(176, 146,  78, 255), new Color32(208, 128,  32, 255), new Color32(224,  94,  26, 255), new Color32(214,  38,  42, 255), new Color32(232,  38,  44, 255) };
        private static readonly Color32[] PipDark = { new Color32(108,  86,  44, 255), new Color32(136,  72,  18, 255), new Color32(152,  48,  16, 255), new Color32(140,  18,  28, 255), new Color32(150,  16,  30, 255) };

        /// <summary>激化段階の 5×5 ダイヤ灯火 (案4: フチなし＋右下 1px 半透明暗影・段階 0..5 で冷鉄→淡金→橙→炎→真紅白熱＋段階 5 火花)。</summary>
        private void DrawDiamondPip(int cx, int cy, int idx, bool lit, bool maxSpark)
        {
            for (int dy = -3; dy <= 3; dy++)
                for (int dx = -3; dx <= 3; dx++)
                {
                    int md = Mathf.Abs(dx) + Mathf.Abs(dy);
                    if (md == 3)
                    {
                        if (dx >= 0 && dy >= 0 && Kept(cx + dx, cy + dy))
                            _c.Put(cx + dx, cy + dy, new Col(14f * _dark, 12f * _dark, 18f * _dark), 0.72f);
                    }
                    else if (md <= 2)
                    {
                        Color32 col;
                        if (!lit)
                        {
                            if (md == 2) col = PipOffEdge;
                            else if ((dx == 0 && dy == -1) || (dx == -1 && dy == 0)) col = PipOffHi;
                            else col = PipOffMid;
                        }
                        else
                        {
                            int k = Mathf.Clamp(idx, 0, PipHi.Length - 1);
                            if (dx == 0 && dy == 0) col = PipHi[k];
                            else if ((dx == 2 && dy == 0) || (dx == 1 && dy == 1) || (dx == 0 && dy == 2)) col = PipDark[k];
                            else if ((dx == 1 && dy == 0) || (dx == 0 && dy == 1)) col = PipMid[k];
                            else col = PipTop[k];
                        }
                        Px(cx + dx, cy + dy, col);
                    }
                }
            if (maxSpark)
            {
                Px(cx, cy - 3, new Color32(255, 242, 184, 255));
                Px(cx - 2, cy - 2, new Color32(248, 126, 48, 255));
                Px(cx + 2, cy - 2, new Color32(248, 126, 48, 255));
            }
        }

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
                int iw = _fx.IconWidth(m.intent == 2 ? "heavy" : "attack");
                int tw = Game2DJpFont.Width(m.atk.ToString()), w = iw + 2 + tw; xr = cx - w / 2 + w + 4;      // Game2DBattleFx.DrawMarks と同じ幅
                if (s.burst > 0) { string b = "+" + s.burst; Txt(b, xr, yI, Heavy); xr += Game2DJpFont.Width(b) + 4; }      // 〈業火〉の烈炎の分 (軽減無視)
            }
            else
            {
                // ダウン・チャージ・攻撃しない天与 (予告の印が無いターン): 字で
                string t = s.down ? (s.downWeak ? "よろめき" : "ダウン")
                         : s.charging ? (s.tenyo > 0 ? "チャージ " + TenyoHeavy.NameOf((TenyoHeavy.Gift)s.tenyo) : "チャージ")
                         : s.heavyIn == 0 && s.tenyo > 0 && s.eatk == 0 ? TenyoHeavy.NameOf((TenyoHeavy.Gift)s.tenyo) : null;
                if (t == null) { xr = cx + 4; }
                else { int w = Game2DJpFont.Width(t); Txt(t, cx - w / 2, yI, Heavy); xr = cx - w / 2 + w + 4; }
            }
            // 激化の段 (5×5 ダイヤ灯火・段階 0..5)。 ラン指定で隠せる (チュートリアル・RunSpec.hide)
            for (int i = 0; !RunSpec.Hides(RunSpec.HideEscalation) && i < BattleLcdLayout.PipMax; i++)
            {
                int pcx = xr + 3 + i * BattleLcdLayout.PipStep, pcy = yI + 5;
                DrawDiamondPip(pcx, pcy, i, i < s.Stage, s.Stage >= BattleLcdLayout.PipMax && i == BattleLcdLayout.PipMax - 1);
            }
            // 前触れの行 (2026-12-06・作者: 文は要らない・記号 + 数字): 絵 (無ければ短い名) と数だけを並べる。 大技アイコンは元の銀刃+赤柄 PNG のまま描画。
            var parts = new List<HeadTok>(4);
            if (s.downPending > 0) parts.Add(new HeadTok(null, s.downNextKind == (int)CombatSystem.DownKind.Resisted ? "次 無効" : s.downNextKind == (int)CombatSystem.DownKind.Stagger || (s.downNextKind < 0 && s.downNextWeak) ? "次 よろめき" : "次 ダウン", Heavy));
            else
            {
                if (s.guardIn == 1) parts.Add(new HeadTok("guard", "1T", BlueC));
                if (s.heavyIn >= 1 && (s.heavyIn == 1 || s.HasDown))
                {
                    var hc = s.heavyIn == 1 ? Heavy : Amber;
                    parts.Add(new HeadTok("heavy", s.heavyIn + "T", hc));
                }
            }
            if (LethalParry.DesperateCountNow > 0) parts.Add(new HeadTok(null, "決死+" + LethalParry.DesperateBonusPctNow + "%", Heavy));
            if (s.down && (!s.downWeak || BossDown.TakenMulNow)) parts.Add(new HeadTok(null, "×" + BossDown.MulNow.ToString("0.0#"), Heavy));
            else if (s.crackBreakTurn >= 0) parts.Add(new HeadTok(null, "亀裂" + Mathf.Max(0, s.crackBreakTurn - s.turn + 1), Heavy));      // 割れるまでのターン (0 = このターン)
            else if (s.downNotchHp >= 0 && s.downCracks != null && s.downBroken < s.downCracks.Length && s.downCracks[s.downBroken] >= 0) parts.Add(new HeadTok(null, "亀裂", Heavy));
            const int gap = 6;
            int total = -gap;
            foreach (var p in parts) total += gap + (p.icon != null ? _fx.IconWidth(p.icon) + 2 : 0) + Game2DJpFont.Width(p.text);
            int x = cx - total / 2;
            foreach (var p in parts)
            {
                if (p.icon != null)
                {
                    int iw = _fx.IconWidth(p.icon), ih = _fx.IconHeight(p.icon);
                    _fx.StampIcon(p.icon, x, yN + (Game2DJpFont.Cell - ih) / 2, p.iconTint);
                    x += iw + 2;
                }
                Txt(p.text, x, yN, p.textCol); x += Game2DJpFont.Width(p.text) + gap;
            }
            // 敵名 (常時表示: 前触れが無い時は yN、ある時はその 13px 上へ配置。上段秘宝 y=10..28 とは非干渉)
            var enemy = s.DisplayedEnemy ?? (CombatManager.Instance?.CurrentEnemy ?? GameManager.Instance?.CurrentEnemy);
            if (enemy != null && !string.IsNullOrEmpty(enemy.displayName))
            {
                string ename = Game2DJpFont.Clip(enemy.displayName, 160);
                int nameY = parts.Count == 0 ? yN : (yN - 13 >= 30 ? yN - 13 : -1);
                if (nameY >= 28)
                {
                    TxtC(ename, cx, nameY, new Color32(226, 214, 192, 255), true);
                }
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
            int chipHp = Mathf.Max(_sim.ComboDock != null ? _sim.ComboDock.EnemyChipHp : 0, _fx.SupportChipHp);
            // この手で削れる分 = 見込みの攻撃値。 シールドがある時はシールド吸収分と超過 HP 削れ分へ分割する
            int rawCut = _sim.CanOperate ? _sim.GetWired().atk : 0;
            _sim.SplitEnemyCut(rawCut, out int shieldCut, out int hpCut);
            hpCut = Mathf.Min(ehp, hpCut);
            int sh = _sim.enemyShield, shMax = _sim.enemyShieldMax;

            // 敵 HP バー (v3 案A: 6px 液体ガラス管 × 真鍮枠＆真鍮留め具 + 燻し金チップ + 透過金削れ + ヴェスカシアン被膜連動)
            Game2DLiquidHpBar.DrawEnemyLiquidBar1x(_c, x, y, w, h, ehp, emax, chipHp, hpCut, sh, shMax, shieldCut, _hpSlosh.time, _dark, _keep);

            // ボス混乱 (ダウン) ゲージ: 平常時フィラメント可視ニキシー管 (全高 5px・HP バー直下へ一体収容)
            if (_sim.downGaugeMax > 0)
            {
                Game2DLiquidHpBar.DrawNixieGauge1x(_c, x, y + h, w, _sim.downGauge / (float)_sim.downGaugeMax, _sim.down, _hpSlosh.time, _dark, _keep);
            }

            // 右端 K5b 数値タグ (h = 16 で真鍮/青 K5b 角スタッド発火)
            int tx = x + w + BattleLcdLayout.ENumGap, ty = y + BattleLcdLayout.ENumDy;
            if (sh > 0)
            {
                // ヴェスカシールド案2: 青 K5b 枠 + 水色文字 (#7CE8FF) でシールド残量上書き + 反射アイコン (% 文字なし)
                string shTxt = sh.ToString();
                string cs = shieldCut > 0 ? "-" + shieldCut : null;
                int pw = Mathf.Max(16, Game2DJpFont.Width(shTxt) + (cs != null ? Game2DJpFont.Width(cs) + 4 : 0) + 10);
                PlateTint(tx, ty, pw, BattleLcdLayout.ENumH, ShieldTagBody, ShieldTagRim);
                Txt(shTxt, tx + 5, ty + 2, ShieldTxt, false);
                if (cs != null) Txt(cs, tx + 9 + Game2DJpFont.Width(shTxt), ty + 2, shieldCut >= sh ? ShieldBreak : ShieldCut, false);
                if (_sim.enemyShieldReflectRate > 0f)
                {
                    var refl = Game2DBattleFx.GetIcon(_sim.enemyShieldReflectRate > 1.5f ? "reflect_200" : "reflect_100");
                    if (refl != null) StampSprite(refl, tx + pw + 3, ty + (BattleLcdLayout.ENumH - refl.h) / 2);
                }
            }
            else
            {
                string hpCur = ehp.ToString(), cs = hpCut > 0 ? "-" + hpCut : null;
                int curW = Game2DJpFont.Width(hpCur);
                int pw = Mathf.Max(16, curW + (cs != null ? Game2DJpFont.Width(cs) + 4 : 0) + 10);
                Plate(tx, ty, pw, BattleLcdLayout.ENumH, WellC, PlateHi, PlateLo, 1);
                Txt(hpCur, tx + 5, ty + 2, Bone, false);
                if (cs != null) Txt(cs, tx + 9 + curW, ty + 2, Gold2, false);
            }
        }

        // ── 画面の残り (手札・床の出目・左下・右下・右上・左上・説明の帯) ──

        /// <summary>手札・出目・左下・右・上・説明の帯を打つ (敵の HP の棒の後・ダメージの数字の前)。</summary>
        public void DrawUi(BattleCanvas c)
        {
            if (!Drawing || _sim == null || _fx == null || _fx.IsIntro) return;
            _c = c; _dark = _fx.LcdDark; _keep = 1f; if (_dark <= 0.02f) return;
            var s = _sim;
            if (_spHand.tgt < 0.5f) DrawBandBackdrop();      // 統一待機帯の下地を HUD の奥へ描き、右列ボタン・状態を暗転させない
            DrawPlayer();
            // 引っ込んだ部品は、 ずれで液晶の外へ出る。 1 コマの動きは MaxStepPerFrame まで (残像が 2 段に見えないように)
            if (_topOff < TopHide) { DrawRelics(); DrawInvAndDeck(); }
            if (_leftOff < LeftHide) DrawLeftCtl();
            DrawRight();
            if (_handOff < BattleLcdLayout.HandHide && s.board.Count > 0) DrawHandCards();
            if (_spHand.tgt < 0.5f) DrawFloor();      // 鋭角 3D 出目・役バッジ
            if (s.ComboDock != null && s.ComboDock.Active) s.ComboDock.Draw(_c, _dark);
            DrawHint();
        }

        /// <summary>ドラッグ中ダイス・吹き出し (役 FXB2 シートより前面に描く)。</summary>
        public void DrawDragAndTip(BattleCanvas c)
        {
            if (!Drawing || _sim == null || _fx == null || _fx.IsIntro) return;
            _c = c; _dark = _fx.LcdDark; _keep = 1f; if (_dark <= 0.02f) return;
            DrawDragGhost();
            if (_sim.ComboDock == null || !_sim.ComboDock.Active) DrawTip();
        }

        /// <summary>左下: HP の板 (K5b + 透明感液体バー + 大ダメージ 3 割超スロッシュ揺れ + ラストスタンド発光切り口)。 解決の間・大技の格納の間も残す。</summary>
        private void DrawPlayer()
        {
            var s = _sim; int max = Mathf.Max(1, s.playerMax), hp = Mathf.Clamp(s.playerHp, 0, max);
            bool lastStand = LastStand.IsActive(GameManager.Instance?.Run);
            int sx = _hpSlosh.ShakeOffsetX(), sy = _hpSlosh.ShakeOffsetY();
            int px = BattleLcdLayout.LeftX + sx, pw = BattleLcdLayout.LeftW, ny = BattleLcdLayout.MNumY + sy;
            Plate(px, BattleLcdLayout.HpPlateY + sy, pw, BattleLcdLayout.HpPlateH, PlateBody, lastStand ? Gold : PlateHi, PlateLo);
            // 共通フラットハート (Kenney (39,10) 12×10・K5b 左上 4×4 角スタッド y=232..236 非干渉で y=237..246 配置)
            var heartIc = Game2DBattleFx.GetIcon(lastStand ? "heart_gold" : "heart_red");
            if (heartIc != null) StampSprite(heartIc, px + 3, ny + 1);
            string hs = hp.ToString(); Txt(hs, px + 15, ny, lastStand ? Gold2 : Bone, false);
            int bx = BattleLcdLayout.HpBarX + sx, by = BattleLcdLayout.MBarY + sy, bw = BattleLcdLayout.HpBarW; const int bh = 6;
            int effW = lastStand ? bw / 2 : bw;
            Well(bx - 1, by - 1, effW + 2, bh + 2, BarEmpty);
            Game2DLiquidHpBar.DrawSmall1x(_c, bx, by, effW, bh, hp / (float)max, lastStand, ref _hpSlosh, _dark);
            int e = Mathf.Clamp(Mathf.RoundToInt(effW * hp / (float)max), hp > 0 ? 1 : 0, effW);
            // 食われる分 (bite) と 守り覆い (cover): Sheet 3 案A (v15 液体ガラス管透過維持の暗ワイン変調 + シアン結晶被膜)
            int bite = !s.CanOperate || s.down || s.charging ? 0 : Mathf.Max(0, s.eatk) + Mathf.Max(0, s.burst);
            string net = null; Color32 netCol = RedC;
            if (bite > 0)
            {
                int cover = Guard();
                int wd = Mathf.Clamp(Mathf.RoundToInt(effW * Mathf.Min(bite, hp) / (float)max), 1, Mathf.Max(1, e));
                int cw = cover > 0 ? Mathf.Clamp(Mathf.RoundToInt(effW * Mathf.Min(cover, Mathf.Min(bite, hp)) / (float)max), 1, wd) : 0;
                Game2DLiquidHpBar.DrawPlayerPreviewOverlay1x(_c, bx, by, effW, bh, e, wd, cw, lastStand, _dark);
                net = "-" + Mathf.Max(0, bite - cover); netCol = bite > cover ? RedHi : ShieldTxt;
            }
            if (lastStand) Game2DLiquidHpBar.DrawLastStandSeam1x(_c, bx + effW, by, bh, _hpSlosh.time, _dark);
            int right = px + pw - 3, mx = px + 15 + Game2DJpFont.Width(hs); string ms = "/" + max;
            if (mx + Game2DJpFont.Width(ms) <= right - (net != null ? Game2DJpFont.Width(net) : 0)) Txt(ms, mx, ny, PlateHi, false);      // 入らない時は最大を省く
            if (net != null) TxtR(net, right, ny, netCol, false);
        }

        private int Shield => ItemSystem.PassiveSkills.PassiveSkillManager.Instance?.Context?.consShield ?? 0;
        private int Guard() => _sim.GetWired().blk + Shield;

        /// <summary>左下の残り: 「振り直す」の板・充電の板、 その上にシールド・与ダメの補正 (消耗品・〈徒労〉) の行。 大技の格納の間は左へ。</summary>
        private void DrawLeftCtl()
        {
            var s = _sim; int x = BattleLcdLayout.LeftX + LeftOff, w = BattleLcdLayout.LeftW; bool chg = ShowCharge, showRr = ShowReroll;
            int topPlateY = chg && showRr ? BattleLcdLayout.RerollY : (chg || showRr ? BattleLcdLayout.ChgY : BattleLcdLayout.HpPlateY);
            int rowY = topPlateY - BattleLcdLayout.LeftRowStep - 1;
            int sh = Shield;
            if (sh > 0) { Txt("シールド " + sh, x, rowY, BlueC); rowY -= BattleLcdLayout.LeftRowStep; }
            if (_hsKnown && (_hs.consOutgoingPct > 0 || _hs.toilCutPct > 0))
            {
                string add = (_hs.consOutgoingPct > 0 ? "与ダメ+" + _hs.consOutgoingPct + "%" : "")
                           + (_hs.toilCutPct > 0 ? (_hs.consOutgoingPct > 0 ? " " : "") + EventSystem.TimedEffects.BattleBoonRule.ToilName + "−" + _hs.toilCutPct + "%" : "");
                Txt(Game2DJpFont.Clip(add, 78), x, rowY, Gold2);
            }
            if (showRr)
            {
                bool can = s.CanRerollNow; var rr = RerollRect(); var rc = can ? Bone : DimC;
                bool rrHover = can && _hasMouse && ExtrasUp && _dragDie < 0 && _dragCard < 0 && In(_mouse, rr);
                bool bandCue = BandWaiting && can;
                Plate(rr, PlateBody, rrHover ? Gold2 : (bandCue ? Amber : (can ? PlateHi : PlateFaint)), PlateLo);
                Txt(KeyGlyph.E, rr.x + 5, rr.y + 4, bandCue ? Gold2 : rc, false); Txt("振り直す", rr.x + 19, rr.y + 4, rc, false);
                if (s.canReroll)
                {
                    if (s.rerollsLeft > 0) TxtR("×" + s.rerollsLeft, rr.x + w - 5, rr.y + 4, can ? Chg : DimC, false);
                    else if (s.gambleDie) TxtR("HP-" + DiePassives.GambleHpCost, rr.x + w - 5, rr.y + 4, can ? RedHi : DimC, false);
                }
            }
            if (!chg) { DrawLeftResourceGauges(); return; }
            // 充電: 数の窓 + 10 室区切り金プラズマ液体ガラス管 + 枠付き 3 周ドット (充電 > 0 または充電軸所持時のみ表示)
            var cr = ChargeRect(); int cy = cr.y, c = s.charge;
            Plate(cr, PlateBody, PlateHi, PlateLo);
            var boltIc = Game2DBattleFx.GetIcon("ui_bolt");
            if (boltIc != null) StampSprite(boltIc, cr.x + 2, cy + 4);
            else Mask(BoltPx, cr.x + 4, cy + 8, Chg);
            Well(cr.x + 10, cy + 4, 14, 13, WellC); TxtC(c.ToString(), cr.x + 18, cy + 5, Gold2, false);
            Game2DLiquidHpBar.DrawChargeCells1x(_c, cr.x + 25, cy + 5, c, _hpSlosh.time, _dark);
            DrawLeftResourceGauges();
        }

        /// <summary>左列の自側リソース現在値ゲージ (援護【装填】・臨界メーター。枠幅統一＋右端 [?] で詳細手引きへ遷移)。</summary>
        private void DrawLeftResourceGauges()
        {
            var s = _sim;
            if (!s.CanOperate) return;
            if (s.HasSupport)
            {
                s.GetSupportAmmoGauge(out int ammo, out _, out int cap);
                var r = SupportGaugeRect();
                bool hv = _hoverZone == Zone.Support;
                Plate(r.x, r.y, r.width, r.height, PlateBody, hv ? Bone : PlateHi, PlateLo, 1);
                Game2DLiquidHpBar.DrawSupportAmmoLiquid1x(_c, r.x + 5, r.y + 6, 24, 6, ammo, ammo, cap, false, _hpSlosh.time, _dark);
                Txt("装填" + ammo + "/" + cap, r.x + 34, r.y + 3, ammo >= cap ? Gold2 : Bone, false);
                DrawHelpChip(SupportHelpRect());
            }
            if (s.HasHeat)
            {
                s.GetHeatGauge(out int meter, out int thresh);
                var r = HeatGaugeRect();
                bool hv = _hoverZone == Zone.Heat;
                Plate(r.x, r.y, r.width, r.height, PlateBody, hv ? Bone : PlateHi, PlateLo, 1);
                Well(r.x + 5, r.y + 5, 24, 8, BarEmpty);
                int fw = thresh > 0 ? Mathf.Clamp(Mathf.RoundToInt(22f * meter / thresh), meter > 0 ? 1 : 0, 22) : 0;
                if (fw > 0) Rect(r.x + 6, r.y + 6, fw, 6, meter >= thresh ? Gold2 : Heavy);
                Txt("臨界" + meter + "/" + thresh, r.x + 34, r.y + 3, meter >= thresh ? Gold2 : Bone, false);
                DrawHelpChip(HeatHelpRect());
            }
        }

        private void DrawHelpChip(RectInt hr)
        {
            bool h = _hasMouse && ExtrasUp && _dragDie < 0 && _dragCard < 0 && In(_mouse, hr);
            Box(hr.x, hr.y, hr.width, hr.height, h ? new Color32(54, 46, 30, 255) : WellC, h ? Gold2 : DimC);
            TxtC("?", hr.x + hr.width / 2, hr.y, h ? Gold2 : Bone, false);
        }

        /// <summary>右の列の 1 個。 k == 0 = おまかせ (K5b ボタン) / k == 1 = 逃げる (右上へ物理分離した控えめな暗紅ボタン) / k == -1,-2 = 押せるトグル (K5b)。</summary>
        private void DrawSideItem(int k, Color32 col, bool on)
        {
            var r = SideRect(k);
            bool canHover = _hasMouse && ExtrasUp && _dragDie < 0 && _dragCard < 0 && In(_mouse, r);
            if (k == 0)
            {
                Plate(r, PlateBody, on && canHover ? Amber : (on ? PlateHi : PlateFaint), PlateLo);
                TxtC(SideLabel(k), r.x + r.width / 2, r.y + 4, col, false);
                return;
            }
            if (k == 1)
            {
                // 逃げる: 右上へ分離・暗紅ユーティリティボタン (通常は控えめ、2 度押し待機時は明紅警告)
                var body = _fleeArmed ? new Color32(72, 22, 22, 255) : new Color32(34, 20, 20, 255);
                var rim = _fleeArmed ? RedHi : (on && canHover ? RedHi : (on ? new Color32(148, 72, 66, 255) : PlateFaint));
                Rect(r.x + 1, r.y + r.height, r.width, 1, Edge);
                Rect(r.x + r.width, r.y + 1, 1, r.height, Edge);
                Box(r.x, r.y, r.width, r.height, body, Edge);
                Frame1(r.x + 1, r.y + 1, r.width - 2, r.height - 2, rim);
                TxtC(SideLabel(k), r.x + r.width / 2, r.y + 3, _fleeArmed ? Bone : (on ? new Color32(236, 178, 168, 255) : DimC), false);
                return;
            }
            bool togHover = (k == -1 || k == -2) && canHover;
            Plate(r, PlateBody, togHover ? Amber : PlateHi, PlateLo, 1);
            Game2DLiquidHpBar.DrawForecastCapsule1x(_c, r.x + 5, r.y + 2, on, _hpSlosh.time, _dark);
            Txt(SideLabel(k), r.x + 12, r.y + 2, col, false);
        }

        /// <summary>右: 操作ボタン専用 (逃げる / 待機帯解除後におまかせ・再起動・オーバークロック / 決める)。</summary>
        private void DrawRight()
        {
            var s = _sim;
            if (s.CanOperate && _rightOff < RightHide)
            {
                DrawSideItem(1, _fleeArmed ? RedHi : s.CanFlee ? Bone : DimC, s.CanFlee);
                if (!BandWaiting)
                {
                    DrawSideItem(0, Bone, true);
                    for (int k = -1; k >= -2; k--)
                    {
                        if (!SideOn(k)) continue;
                        bool live = SideLive(k);
                        DrawSideItem(k, live ? Gold2 : k == -1 ? (s.rebootSel >= 0 ? Bone : DimC) : (s.overclockOn ? Bone : DimC), live);
                    }
                }
            }
            if (!GoVisible) return;
            bool en = s.ButtonEnabled;
            bool ready = en && (s.phase != Game2DBattleSim.P.Wire || AnyPlugged());
            var gr = GoRect(); var ink = ready ? Ink : en ? Bone : DimC; int cx = gr.x + gr.width / 2;
            bool goHover = en && _hasMouse && _dragDie < 0 && _dragCard < 0 && In(_mouse, gr);
            var readyBody = new Color32(236, 178, 66, 255);
            Plate(gr, ready ? readyBody : PlateBody, goHover ? (ready ? Bone : Amber) : (ready ? Gold2 : en ? PlateHi : PlateFaint), ready ? AmberLo : PlateLo, 3);
            for (int j = -4; j <= 4; j++) Rect(cx - 3, gr.y + 14 + j, 6 - Mathf.Abs(j), 1, ink);      // 進む印 (右向きの三角)
            TxtC(s.ButtonLabel, cx, gr.y + 27, ink, false);
        }

        private bool AnyPlugged() { foreach (var v in _sim.slot) if (v >= 0) return true; return false; }

        /// <summary>充電ゲージを出すか (充電 > 0 または充電軸の秘宝/専用カード所持時のみ表示)。</summary>
        private bool ShowCharge
        {
            get
            {
                if (_sim.charge > 0) return true;
                var run = GameManager.Instance?.Run;
                if (run == null) return false;
                if (ItemSystem.PassiveSkills.AxisRules.Count(run, ItemSystem.PassiveSkills.AxisRules.Charge) > 0) return true;
                var deck = run.terminalDeck;
                if (deck != null) foreach (var id in deck) if (TerminalCards.Get(id)?.axis == ItemSystem.PassiveSkills.AxisRules.Charge) return true;
                return false;
            }
        }

        /// <summary>振り直しボタンを出すか (残り無料回数 > 0 または〈賭場の賽〉所持時)。</summary>
        private bool ShowReroll => _sim != null && (_sim.rerollsLeft > 0 || _sim.gambleDie);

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
                        case RunSpec.PartCharge: done = KindPlugged(TerminalKind.Support); break;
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
                    string text1 = BandWaiting ? "1/3 ダイスをつかむ" : "1/3 床のダイスをつかむ";
                    int w1 = Game2DJpFont.Width(text1) + 14;
                    int bx = BandWaiting ? 240 - w1 / 2 : (dr.HasValue ? dr.Value.x : BattleLcdLayout.FloorX);
                    int by = BandWaiting ? BandY0 - h - 6 : (dr.HasValue ? dr.Value.y : BattleLcdLayout.FloorY) - h - (s.rolled && s.roles.Count > 0 ? 18 : 6);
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
                int w2 = Game2DJpFont.Width(text2) + 14;
                DrawHintBanner(text2, (BattleLcdLayout.HandX0 + BattleLcdLayout.HandX1 - w2) / 2, BattleLcdLayout.HandY - BattleLcdLayout.Lift - h - 6);
                return;
            }
            if (blink && GoVisible) DrawHintFrame(GoRect());
            const string text3 = "3/3 「決める」を押す";
            int w3 = Game2DJpFont.Width(text3) + 14;
            int topY = BattleLcdLayout.SideY;
            for (int k = -1; k >= -10; k--) if (SideOn(k)) topY = Mathf.Min(topY, SideRect(k).y);
            DrawHintBanner(text3, BattleLcdLayout.SafeX1 + 1 - w3, topY - h - 5);
        }

        private void DrawHintFrame(RectInt r)
        {
            int fx = r.x - 2, fy = r.y - 2, fw = r.width + 4, fh = r.height + 4;
            int arm = Mathf.Clamp(Mathf.Min(fw, fh) / 4, 4, 7);
            // 外側 1px 暗影 + 琥珀 1px ガイド線
            Frame1(fx - 1, fy - 1, fw + 2, fh + 2, Edge);
            Frame1(fx, fy, fw, fh, Amber);
            // 四隅の 2px 厚アンティーク金 L 字ブラケット + 角端 1px ハイライト
            Rect(fx, fy, arm, 2, Gold2); Rect(fx, fy, 2, arm, Gold2); Px(fx, fy, Bone);
            Rect(fx + fw - arm, fy, arm, 2, Gold2); Rect(fx + fw - 2, fy, 2, arm, Gold2); Px(fx + fw - 1, fy, Bone);
            Rect(fx, fy + fh - 2, arm, 2, Gold2); Rect(fx, fy + fh - arm, 2, arm, Gold2); Px(fx, fy + fh - 1, Bone);
            Rect(fx + fw - arm, fy + fh - 2, arm, 2, Gold2); Rect(fx + fw - 2, fy + fh - arm, 2, arm, Gold2); Px(fx + fw - 1, fy + fh - 1, Bone);
        }

        private void DrawHintBanner(string text, int x, int y)
        {
            int w = Game2DJpFont.Width(text) + 14;
            int h = Game2DJpFont.Cell + 6;
            x = Mathf.Clamp(x, BattleLcdLayout.SafeX0, BattleLcdLayout.SafeX1 + 1 - w);
            y = Mathf.Clamp(y, BattleLcdLayout.SafeY0, BattleLcdLayout.SafeY1 + 1 - h);
            var bar = BarZone();
            if (new RectInt(x, y, w, h).Overlaps(bar)) y = Mathf.Clamp(bar.yMax + 2, BattleLcdLayout.SafeY0, BattleLcdLayout.SafeY1 + 1 - h);
            Plate(x, y, w, h, TipBg, Amber, PlateLo);
            Txt(text, x + 7, y + 3, Gold2, false);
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
                case RunSpec.PartCharge: k = TerminalKind.Support; break;
                default: yield break;
            }
            for (int c = 0; c < _sim.board.Count; c++) if (TerminalCards.Get(_sim.board[c])?.kind == k) yield return CardRect(c);
        }

        /// <summary>右上: 山と捨て札 (と外した札) の枚数の板。 左上: 持ち物のボタン (袋の絵・航行の画面と同じ)。</summary>
        private void DrawInvAndDeck()
        {
            var dr = DeckRect();
            if (dr.width > 0) { Plate(dr, PlateBody, PlateHi, PlateLo); DeckLay(dr.x, dr.y, true); }
            // コンボ演出中は BattleComboDock が同じ左上バッグ位置 (InvX, InvY) でパルス描画するため二重描画を防ぐ
            if (_sim != null && _sim.ComboDock != null && _sim.ComboDock.Active) return;
            var ir = InvRect(); bool can = !GameHooks.BotDriving;
            Plate(ir, PlateBody, can && _hasMouse && In(_mouse, ir) ? Amber : PlateHi, PlateLo);
            var bagIc = Game2DBattleFx.GetIcon("ui_bag");
            if (bagIc != null)
            {
                StampSprite(bagIc, ir.x + (ir.width - bagIc.w) / 2, ir.y + (ir.height - bagIc.h) / 2, can ? 1f : 0.45f);
            }
            else
            {
                var m = Game2DKit.MonoIcon("bag"); var ic = can ? Bone : PlateFaint;
                if (m == null) TxtC("袋", ir.x + ir.width / 2, ir.y + 4, ic, false);
                else
                {
                    int ox = ir.x + (ir.width - m.w) / 2, oy = ir.y + (ir.height - m.h) / 2;
                    for (int j = 0; j < m.h; j++) for (int i = 0; i < m.w; i++) if (m.px[j * m.w + i].a >= 128) Px(ox + i, oy + j, ic);
                }
            }

            // 持ち物直下の独立ステータスボタン (I-3 冒険者・22×22・見開き本ステータス)
            var sr = StatusRect();
            Plate(sr, PlateBody, can && _hasMouse && In(_mouse, sr) ? Amber : PlateHi, PlateLo);
            var stIc = Game2DBattleFx.GetIcon("ui_status");
            if (stIc != null)
            {
                StampSprite(stIc, sr.x + (sr.width - stIc.w) / 2, sr.y + (sr.height - stIc.h) / 2, can ? 1f : 0.45f);
            }
            else
            {
                var ms = Game2DKit.MonoIcon("status"); var ic = can ? Bone : PlateFaint;
                if (ms == null) TxtC("状", sr.x + sr.width / 2, sr.y + 4, ic, false);
                else
                {
                    int ox = sr.x + (sr.width - ms.w) / 2, oy = sr.y + (sr.height - ms.h) / 2;
                    for (int j = 0; j < ms.h; j++) for (int i = 0; i < ms.w; i++) if (ms.px[j * ms.w + i].a >= 128) Px(ox + i, oy + j, ic);
                }
            }
        }

        /// <summary>山の板の中身を左上 (x0, y) から並べ、 板の幅を返す (draw = false は幅だけ)。 山・捨て札 (・除外) のアイコン + 枚数。</summary>
        private int DeckLay(int x0, int y, bool draw)
        {
            var dk = CombatManager.Instance?.TerminalDeck; if (dk == null) return 0;
            int x = x0 + 5;
            x = DeckSeg("ui_deck", null, dk.draw.Count, x, y, draw, false);
            x = DeckSeg("ui_discard", "捨", dk.discard.Count, x, y, draw, true);
            if (dk.exiled.Count > 0) x = DeckSeg("ui_exile", "外", dk.exiled.Count, x, y, draw, true);
            return x + 5 - x0;
        }
        private int DeckSeg(string iconName, string fallbackLabel, int n, int x, int y, bool draw, bool sep)
        {
            if (sep)
            {
                if (draw) Rect(x + 2, y + 5, 1, 9, PlateFaint);
                x += 5;
            }
            var ic = Game2DBattleFx.GetIcon(iconName);
            if (ic != null)
            {
                if (draw) StampSprite(ic, x, y + (BattleLcdLayout.DeckH - ic.h) / 2);
                x += ic.w + 2;
            }
            else if (fallbackLabel == null)
            {
                if (draw) for (int j = 0; j < 3; j++) Rect(x + 1, y + 6 + j * 3, 5, 1, PlateHi);
                x += 8;
            }
            else
            {
                if (draw) Txt(fallbackLabel, x + 2, y + 4, PlateHi, false);
                x += 4 + Game2DJpFont.Width(fallbackLabel);
            }
            string s = n.ToString(); if (draw) Txt(s, x, y + 4, Bone, false);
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

        // ── 新カード枠パレット (sheet.png 準拠の渋色メタル 3 種別 + レア用アンティーク金装飾) ──
        private readonly struct CardPal
        {
            public readonly Color32 deep, band, bandMid, body, mid, hi;
            public CardPal(Color32 deep, Color32 band, Color32 bandMid, Color32 body, Color32 mid, Color32 hi)
            { this.deep = deep; this.band = band; this.bandMid = bandMid; this.body = body; this.mid = mid; this.hi = hi; }
        }
        private static readonly CardPal CardPalAttack = new CardPal(
            new Color32(30, 10, 10, 255), new Color32(54, 19, 19, 255), new Color32(76, 28, 25, 255),
            new Color32(104, 36, 30, 255), new Color32(146, 66, 58, 255), new Color32(198, 122, 114, 255));
        private static readonly CardPal CardPalBlock = new CardPal(
            new Color32(11, 18, 34, 255), new Color32(22, 36, 58, 255), new Color32(33, 52, 82, 255),
            new Color32(46, 72, 104, 255), new Color32(72, 104, 138, 255), new Color32(125, 168, 197, 255));
        private static readonly CardPal CardPalSupport = new CardPal(
            new Color32(12, 32, 15, 255), new Color32(23, 54, 27, 255), new Color32(34, 76, 40, 255),
            new Color32(46, 94, 54, 255), new Color32(75, 138, 84, 255), new Color32(129, 197, 138, 255));
        private static readonly Color32 RareGoldDk = new Color32(96, 66, 22, 255), RareGoldMd = new Color32(176, 132, 50, 255),
            RareGoldHi = new Color32(232, 194, 108, 255), RareGoldGl = new Color32(255, 244, 196, 255),
            RareTitleCol = new Color32(250, 238, 198, 255),
            WellFloor = new Color32(24, 19, 21, 255), WellSh1 = new Color32(9, 7, 9, 255),
            WellSh2 = new Color32(16, 13, 15, 255), WellGroove = new Color32(36, 29, 32, 255);

        private static readonly string[] RareCrownRows =
        {
            ".......E.......",
            "....EE.G.EE....",
            "..EEMGMHMGMEE..",
            ".EMHGHHHHGHME..",
            "..EEDMDMDMDEE..",
        };

        private static CardPal KindCardPal(TerminalKind kind)
            => kind == TerminalKind.Attack ? CardPalAttack : kind == TerminalKind.Block ? CardPalBlock : CardPalSupport;

        private static Color32 ScaleCol(Color32 c, float m)
            => new Color32((byte)Mathf.Clamp(Mathf.RoundToInt(c.r * m), 0, 255),
                           (byte)Mathf.Clamp(Mathf.RoundToInt(c.g * m), 0, 255),
                           (byte)Mathf.Clamp(Mathf.RoundToInt(c.b * m), 0, 255), 255);

        /// <summary>差し込み口に表示する純粋なダイス目制限の短縮表記。状況効果条件 (前T被弾・予告等) はソケットには出さない。</summary>
        private static string SocketCondShort(TerminalCond cond)
        {
            switch (cond)
            {
                case TerminalCond.AtMost3: return "3-";
                case TerminalCond.AtMost4: return "4-";
                case TerminalCond.AtLeast4: return "4+";
                case TerminalCond.AtLeast5: return "5+";
                case TerminalCond.AtLeast6: return "6";
                case TerminalCond.Even: return "偶";
                case TerminalCond.Odd: return "奇";
                case TerminalCond.SameElsewhere: return "同";
                case TerminalCond.PairSame: return "揃";
                default: return null;
            }
        }

        private void RectAlpha(int x, int y, int w, int h, Color32 col, float a)
        {
            if (w <= 0 || h <= 0 || a <= 0.001f) return;
            _c.Rect(x, y, w, h, C(col), a);
        }

        /// <summary>手札全枚を Z 順どおりに描画する: 半顔出し時は挿し済み札が最前面、展開時はホバー／ドラッグ対象が最前面。</summary>
        private void DrawHandCards()
        {
            int count = _sim.board.Count;
            if (!HandExpanded)
            {
                for (int k = 0; k < count; k++) if (!HasDie(k)) DrawCard(k, false);
                for (int k = 0; k < count; k++) if (HasDie(k)) DrawCard(k, false);
                return;
            }
            int focus = FocusCard;
            for (int k = 0; k < count; k++) if (k != focus) DrawCard(k, false);
            if (focus >= 0 && focus < count) DrawCard(focus, true);
        }

        /// <summary>72×68 重厚メタルカード枠 (案1 コンパクト充実ボトム + sheet.png 渋色パレット + 立体銘板タイトル帯 + レア金装飾 + 落ち影)。</summary>
        private void DrawCardFrame(RectInt r, CardPal pal, bool rare, int capacity, bool dim, bool stopped, bool isFocus, Color32? outerHighlight, string name, Color32 nameCol, bool castLeftShadow)
        {
            float mul = stopped ? 0.48f : dim ? 0.62f : 1f;
            var deep = ScaleCol(pal.deep, mul);
            var band = ScaleCol(pal.band, mul);
            var bandMid = ScaleCol(pal.bandMid, mul);
            var body = ScaleCol(pal.body, mul);
            var mid = ScaleCol(pal.mid, mul);
            var hi = ScaleCol(pal.hi, mul);
            if (isFocus && !stopped && !dim)
            {
                hi = Game2DTerminalLook.Mix(hi, Bone, 0.30f);
                mid = Game2DTerminalLook.Mix(mid, Bone, 0.16f);
            }
            float gMul = stopped ? 0.52f : dim ? 0.65f : 1f;
            var gDk = ScaleCol(RareGoldDk, gMul);
            var gMd = ScaleCol(RareGoldMd, gMul);
            var gHi = ScaleCol(RareGoldHi, gMul);
            var gGl = ScaleCol(RareGoldGl, gMul);

            int x = r.x, y = r.y, w = r.width, h = r.height;
            // 0) 重なり用の柔らかい落ち影
            if (castLeftShadow)
            {
                RectAlpha(x - 3, y + 2, 3, h - 1, new Color32(6, 4, 8, 255), 0.52f);
                RectAlpha(x - 1, y + 1, 1, h, new Color32(6, 4, 8, 255), 0.76f);
            }
            if (isFocus)
            {
                RectAlpha(x - 4, y + 4, 4, h, new Color32(6, 4, 8, 255), 0.60f);
                RectAlpha(x + w, y + 4, 3, h, new Color32(6, 4, 8, 255), 0.48f);
            }

            // 1) 外周輪郭 (ホバー／候補ハイライト時はレア金冠より先に描き冠が欠けないようにする)
            var rimCol = outerHighlight ?? Edge;
            Rect(x + 1, y - 1, w - 2, h + 2, rimCol);
            Rect(x - 1, y + 1, w + 2, h - 2, rimCol);
            if (outerHighlight.HasValue)
            {
                Rect(x + 1, y - 2, w - 2, 1, Edge);
                Rect(x + 1, y + h + 1, w - 2, 1, Edge);
                Rect(x - 2, y + 1, 1, h - 2, Edge);
                Rect(x + w + 1, y + 1, 1, h - 2, Edge);
            }
            Rect(x, y, w, h, Edge);

            // 2) 重厚な種別メタル本体 (四隅 1px 面取り)
            Rect(x + 2, y, w - 4, h, body);
            Rect(x, y + 2, w, h - 4, body);
            Rect(x + 1, y + 1, w - 2, h - 2, body);

            // 3) 外周ベベル (上/左にハイライト、右/下に深い影)
            Rect(x + 2, y, w - 4, 1, hi);
            Rect(x + 2, y + 1, w - 4, 1, mid);
            Rect(x, y + 2, 1, h - 4, mid);
            Rect(x + 1, y + 2, 1, h - 4, body);
            Rect(x + w - 1, y + 2, 1, h - 4, deep);
            Rect(x + w - 2, y + 2, 1, h - 4, band);
            Rect(x + 2, y + h - 1, w - 4, 1, deep);
            Rect(x + 2, y + h - 2, w - 4, 1, band);

            // 左右柱の縦彫り溝＋リベット
            Rect(x + 2, y + 18, 1, h - 22, deep);
            Rect(x + w - 3, y + 18, 1, h - 22, deep);
            int[] rivets = { 22, 35, 48 };
            for (int ri = 0; ri < rivets.Length; ri++)
            {
                Px(x + 2, y + rivets[ri], rare ? gHi : hi);
                Px(x + w - 3, y + rivets[ri], rare ? gMd : mid);
            }

            // 4) 立体銘板タイトル帯 (x+3..w-4, y+3..y+15: ベタ塗り解消・彫り込み陰影＋中央金属光沢＋両端リベット)
            var bandDk = Game2DTerminalLook.Mix(band, deep, 0.45f);
            var bandSheen = Game2DTerminalLook.Mix(bandMid, mid, 0.28f);
            var bandBotCatch = Game2DTerminalLook.Mix(body, rare ? gMd : mid, rare ? 0.35f : 0.20f);
            Rect(x + 3, y + 2, w - 6, 1, deep);
            Rect(x + 3, y + 3, w - 6, 13, band);
            // 銘板の上端落ち影 (y+3..4) と下端彫り溝 (y+14..15)
            Rect(x + 3, y + 3, w - 6, 1, deep);
            Rect(x + 4, y + 4, w - 8, 1, bandDk);
            // 中央の水平プレート光沢帯 (両端は暗めに落として銘板の丸みを出す)
            Rect(x + 9, y + 5, w - 18, 8, bandMid);
            Rect(x + 12, y + 5, w - 24, 1, bandSheen);
            Rect(x + 14, y + 7, w - 28, 4, Game2DTerminalLook.Mix(bandMid, bandSheen, 0.30f));
            Rect(x + 4, y + 13, w - 8, 1, bandDk);
            Rect(x + 4, y + 14, w - 8, 1, bandBotCatch);
            Rect(x + 3, y + 15, w - 6, 1, deep);
            // 左右の段差溝＋銘板両端の固定鋲 (5〜6文字の長い名前で干渉する場合は鋲を自動省略)
            Rect(x + 3, y + 3, 1, 13, deep);
            Rect(x + w - 4, y + 3, 1, 13, deep);
            Rect(x + 4, y + 5, 1, 8, bandDk);
            Rect(x + w - 5, y + 5, 1, 8, bandDk);
            string clippedName = Game2DJpFont.Clip(name, w - 10);
            if (Game2DJpFont.Width(clippedName) <= w - 20)
            {
                if (rare)
                {
                    Px(x + 6, y + 8, gHi); Px(x + 6, y + 9, gMd); Px(x + 5, y + 8, gDk); Px(x + 7, y + 8, gGl);
                    Px(x + w - 7, y + 8, gHi); Px(x + w - 7, y + 9, gMd); Px(x + w - 8, y + 8, gGl); Px(x + w - 6, y + 8, gDk);
                }
                else
                {
                    Px(x + 6, y + 8, hi); Px(x + 6, y + 9, deep);
                    Px(x + w - 7, y + 8, mid); Px(x + w - 7, y + 9, deep);
                }
            }

            // 名前帯と絵窓の区切りモールディング
            Rect(x + 2, y + 16, w - 4, 1, rare ? gMd : mid);
            Rect(x + 4, y + 17, w - 8, 1, Edge);

            // 5) 絵窓 (62×36)
            Rect(x + BattleLcdLayout.ArtX - 1, y + BattleLcdLayout.ArtY - 1, BattleLcdLayout.ArtW + 2, BattleLcdLayout.ArtH + 2, Edge);
            Rect(x + BattleLcdLayout.ArtX, y + BattleLcdLayout.ArtY, BattleLcdLayout.ArtW, BattleLcdLayout.ArtH, ArtBg);

            // 6) 下部充実メタル底板 (案1: 空洞を排したソリッド段付き金属板 + 1口/2口両対応の留め具装飾)
            Rect(x + 4, y + 55, w - 8, 1, rare ? gMd : mid);
            Rect(x + 4, y + 56, w - 8, 10, body);
            Rect(x + 5, y + 57, w - 10, 1, rare ? gHi : hi);
            Rect(x + 5, y + 58, w - 10, 6, Game2DTerminalLook.Mix(body, mid, 0.35f));
            Rect(x + 5, y + 64, w - 10, 1, deep);
            Rect(x + 4, y + 65, w - 8, 1, band);
            if (capacity <= 1)
            {
                // 1口用: 左右に幅 14px の埋め込み小銘板＋リベット (レアは中央金インレイ)
                int[] fxList = { x + 7, x + w - 21 };
                for (int fi = 0; fi < fxList.Length; fi++)
                {
                    int fx0 = fxList[fi];
                    Rect(fx0, y + 59, 14, 4, band);
                    Rect(fx0, y + 59, 14, 1, deep);
                    Rect(fx0, y + 62, 14, 1, rare ? gMd : mid);
                    Px(fx0 + 2, y + 60, rare ? gHi : hi);
                    Px(fx0 + 11, y + 60, rare ? gHi : hi);
                    if (rare)
                    {
                        Rect(fx0 + 5, y + 60, 4, 2, gMd);
                        Px(fx0 + 6, y + 60, gGl); Px(fx0 + 7, y + 60, gHi);
                    }
                }
            }
            else
            {
                // 2口用: 外側フランク (x+5..10 / x+w-11..w-6) に小型留め具プレート＋鋲 + 中央ブリッジに連結スタッド
                int[] fxList = { x + 5, x + w - 10 };
                for (int fi = 0; fi < fxList.Length; fi++)
                {
                    int fx0 = fxList[fi];
                    Rect(fx0, y + 59, 5, 4, band);
                    Rect(fx0, y + 59, 5, 1, deep);
                    Rect(fx0, y + 62, 5, 1, rare ? gMd : mid);
                    Px(fx0 + 2, y + 60, rare ? gGl : hi);
                    Px(fx0 + 2, y + 61, rare ? gMd : mid);
                    Px(fx0 + 1, y + 60, rare ? gHi : mid);
                    Px(fx0 + 3, y + 60, rare ? gHi : mid);
                }
                // 2連ソケット中央ブリッジ (x+34..37) の上下連結スタッド
                int bx = x + w / 2 - 1;
                Rect(bx, y + 59, 2, 4, band);
                Px(bx, y + 60, rare ? gGl : hi); Px(bx + 1, y + 60, rare ? gHi : mid);
                Px(bx, y + 61, rare ? gMd : deep); Px(bx + 1, y + 61, rare ? gDk : deep);
            }

            // 7) 四隅金具 & レア金冠装飾
            if (rare)
            {
                DrawRareGoldOrnaments(x, y, w, h, gDk, gMd, gHi, gGl);
            }
            else
            {
                Px(x + 1, y + 1, hi); Px(x + 2, y + 1, mid); Px(x + 1, y + 2, mid);
                Px(x + w - 2, y + 1, mid); Px(x + w - 3, y + 1, body); Px(x + w - 2, y + 2, body);
                Px(x + 1, y + h - 2, mid); Px(x + w - 2, y + h - 2, deep);
            }

            // 8) カード名 (立体銘板の中央へ 1×1 ビットマップ字)
            TxtC(clippedName, x + w / 2, y + 3, nameCol, false);
        }

        private void DrawRareGoldOrnaments(int x, int y, int w, int h, Color32 gDk, Color32 gMd, Color32 gHi, Color32 gGl)
        {
            // 左上金金具
            Px(x + 1, y, gHi); Px(x + 2, y, gHi); Px(x + 3, y, gHi); Px(x + 4, y, gMd); Px(x + 5, y, gDk);
            Px(x, y + 1, gHi); Px(x + 1, y + 1, gGl); Px(x + 2, y + 1, gHi); Px(x + 3, y + 1, gDk);
            Px(x, y + 2, gHi); Px(x + 1, y + 2, gHi); Px(x + 2, y + 2, gDk);
            Px(x, y + 3, gMd); Px(x + 1, y + 3, gDk); Px(x, y + 4, gDk);
            // 右上金金具
            Px(x + w - 2, y, gHi); Px(x + w - 3, y, gHi); Px(x + w - 4, y, gMd); Px(x + w - 5, y, gMd); Px(x + w - 6, y, gDk);
            Px(x + w - 1, y + 1, gMd); Px(x + w - 2, y + 1, gHi); Px(x + w - 3, y + 1, gMd); Px(x + w - 4, y + 1, gDk);
            Px(x + w - 1, y + 2, gMd); Px(x + w - 2, y + 2, gMd); Px(x + w - 3, y + 2, gDk);
            Px(x + w - 1, y + 3, gDk); Px(x + w - 2, y + 3, gDk); Px(x + w - 1, y + 4, gDk);
            // 左下金金具
            Px(x + 1, y + h - 1, gMd); Px(x + 2, y + h - 1, gMd); Px(x + 3, y + h - 1, gMd); Px(x + 4, y + h - 1, gDk);
            Px(x, y + h - 2, gHi); Px(x + 1, y + h - 2, gHi); Px(x + 2, y + h - 2, gDk);
            Px(x, y + h - 3, gMd); Px(x + 1, y + h - 3, gDk); Px(x, y + h - 4, gDk);
            // 右下金金具
            Px(x + w - 2, y + h - 1, gDk); Px(x + w - 3, y + h - 1, gMd); Px(x + w - 4, y + h - 1, gMd); Px(x + w - 5, y + h - 1, gDk);
            Px(x + w - 1, y + h - 2, gMd); Px(x + w - 2, y + h - 2, gMd); Px(x + w - 3, y + h - 2, gDk);
            Px(x + w - 1, y + h - 3, gDk); Px(x + w - 2, y + h - 3, gDk); Px(x + w - 1, y + h - 4, gDk);
            // 上辺の金ヘアライン
            Rect(x + 6, y, w - 12, 1, gMd);
            Px(x + 12, y, gHi); Px(x + w - 13, y, gHi);
            // 上端中央アンティーク金冠 (半顔出し状態でも最上端で即判別可)
            int cx = x + w / 2;
            for (int r = 0; r < RareCrownRows.Length; r++)
            {
                string row = RareCrownRows[r];
                int rx0 = cx - row.Length / 2;
                for (int i = 0; i < row.Length; i++)
                {
                    char ch = row[i];
                    if (ch == '.') continue;
                    Color32 cc = ch == 'E' ? Edge : ch == 'D' ? gDk : ch == 'M' ? gMd : ch == 'H' ? gHi : gGl;
                    Px(rx0 + i, y - 3 + r, cc);
                }
            }
        }

        /// <summary>案B 改: 四隅クランプ端子爪 + 左右の明るい金属レール接続 + 真の彫り込みくぼみ。</summary>
        private void DrawStyleBSocket(RectInt sr, Color32 rimDk, Color32 rimMd, Color32 rimHi, Color32 rimGl, Color32 wellCatch, int pluggedVal, float dieBright, string condShort)
        {
            int sx = sr.x, sy = sr.y, sz = sr.width;
            // 外周黒縁 (四隅爪と左右レールの背景分離)
            Rect(sx - 1, sy - 1, sz + 2, sz + 2, Edge);
            // 上辺・下辺の彫り込み縁
            Rect(sx, sy, sz, 1, rimDk);
            Rect(sx, sy + sz - 1, sz, 1, rimHi);
            // 左辺・右辺の明るい金属レール (暗抜け解消: 爪同士を明るい金属レール＋中央接点ラグで接続)
            Rect(sx, sy + 2, 1, sz - 4, rimHi);
            Rect(sx + sz - 1, sy + 2, 1, sz - 4, rimHi);
            Px(sx, sy + 3, rimGl); Px(sx, sy + sz - 4, rimMd);
            Px(sx + sz - 1, sy + 3, rimGl); Px(sx + sz - 1, sy + sz - 4, rimMd);
            // 水平導線と噛み合う左右中央の明るい端子接点ラグ (sy+8..sy+11)
            Rect(sx - 1, sy + 8, 2, 4, rimHi);
            Px(sx - 1, sy + 9, rimGl); Px(sx, sy + 9, rimGl); Px(sx - 1, sy + 10, rimMd);
            Rect(sx + sz - 1, sy + 8, 2, 4, rimHi);
            Px(sx + sz, sy + 9, rimGl); Px(sx + sz - 1, sy + 9, rimGl); Px(sx + sz, sy + 10, rimMd);

            // 内側くぼみ (18×18): 上2px・左1px の深い落ち影＋暖暗鉄底面＋下/右内縁反射光
            int ix = sx + 1, iy = sy + 1, iw = sz - 2, ih = sz - 2;
            Rect(ix, iy, iw, ih, WellFloor);
            Rect(ix, iy, iw, 1, WellSh1);
            Rect(ix, iy + 1, iw, 1, WellSh2);
            Rect(ix, iy, 1, ih, WellSh1);
            Rect(ix + 2, iy + ih - 1, iw - 2, 1, wellCatch);
            Rect(ix + iw - 1, iy + 2, 1, ih - 2, ScaleCol(wellCatch, 0.85f));

            if (pluggedVal > 0)
            {
                DrawDie(ix, iy, pluggedVal, dieBright);
            }
            else
            {
                // 空スロット底面の機械端子接点溝
                int cx = ix + iw / 2, cy = iy + ih / 2;
                Rect(cx - 2, iy + 2, 4, 1, WellGroove);
                Rect(cx - 2, iy + ih - 3, 4, 1, WellGroove);
                Rect(ix + 3, cy - 1, 3, 1, WellGroove);
                Rect(ix + iw - 6, cy - 1, 3, 1, WellGroove);
                Rect(ix + 3, cy + 1, 3, 1, WellGroove);
                Rect(ix + iw - 6, cy + 1, 3, 1, WellGroove);
                Rect(cx - 1, cy - 1, 2, 2, new Color32(32, 26, 29, 255));
                if (!string.IsNullOrEmpty(condShort))
                    TxtC(condShort, cx, iy + 3, rimHi, true);
            }

            // 四隅クランプ端子爪 (挿したダイスの四隅をしっかり抱え込む)
            DrawSocketClaw(sx, sy, 1, 1, rimGl, rimHi, rimMd, rimDk);
            DrawSocketClaw(sx + sz - 1, sy, -1, 1, rimHi, rimMd, rimMd, rimDk);
            DrawSocketClaw(sx, sy + sz - 1, 1, -1, rimHi, rimMd, rimMd, rimDk);
            DrawSocketClaw(sx + sz - 1, sy + sz - 1, -1, -1, rimMd, rimMd, rimDk, rimDk);
        }

        private void DrawSocketClaw(int cx, int cy, int sx, int sy, Color32 cGl, Color32 cHi, Color32 cMd, Color32 cDk)
        {
            // 外黒縁
            Px(cx - 2 * sx, cy - 1 * sy, Edge); Px(cx - 1 * sx, cy - 2 * sy, Edge);
            Px(cx, cy - 2 * sy, Edge); Px(cx + 1 * sx, cy - 2 * sy, Edge); Px(cx + 2 * sx, cy - 2 * sy, Edge);
            Px(cx - 2 * sx, cy, Edge); Px(cx - 2 * sx, cy + 1 * sy, Edge); Px(cx - 2 * sx, cy + 2 * sy, Edge);
            // 金属爪本体
            Px(cx - 1 * sx, cy - 1 * sy, cGl); Px(cx, cy - 1 * sy, cHi); Px(cx + 1 * sx, cy - 1 * sy, cHi); Px(cx + 2 * sx, cy - 1 * sy, cMd);
            Px(cx - 1 * sx, cy, cHi); Px(cx, cy, cMd); Px(cx + 1 * sx, cy, cDk);
            Px(cx - 1 * sx, cy + 1 * sy, cHi); Px(cx, cy + 1 * sy, cDk);
            Px(cx - 1 * sx, cy + 2 * sy, cMd);
        }

        private readonly List<int> _cardDiceBuf = new List<int>(4);

        private void DrawCard(int s, bool isFocus)
        {
            var sim = _sim; var d = TerminalCards.Get(sim.board[s]); if (d == null) return;
            var r = CardRect(s);
            var pal = KindCardPal(d.kind);
            bool stopped = sim.IsStopped(s);
            bool dragging = _dragDie >= 0;
            int bumped = -1;
            bool fits = !stopped && (!dragging || sim.slot[_dragDie] == s || sim.CanPlugDie(_dragDie, s, out bumped));
            bool targetDrop = _dragCard >= 0 && _dragCard != s && sim.CanSetTarget(s, _dragCard);
            bool dim = stopped || (dragging && !fits) || (_dragCard >= 0 && !targetDrop && s != _dragCard);
            bool plugged = HasDie(s);
            var o = sim.ActivePreview; bool fires = o != null && o.fired.Contains(s);
            bool chosen = false, cand = sim.CanOperate && sim.IsTargetCandidate(s, out chosen);

            Color32? outerHi = null;
            if (cand) outerHi = chosen ? ChosenEdge : CandEdge;
            if (targetDrop) outerHi = _hoverCard == s ? Game2DTerminalLook.Mix(ChosenEdge, Game2DKit.Ivory, 0.4f) : ChosenEdge;
            if (dragging && fits && _hoverCard == s) outerHi = Gold2;
            else if (!dragging && _dragCard < 0 && isFocus && !stopped) outerHi = d.rare ? RareGoldGl : Bone;

            Color32 nameCol = stopped ? DimC : dim ? DimC : (d.rare ? RareTitleCol : Bone);
            int cap = Mathf.Max(1, d.capacity);
            DrawCardFrame(r, pal, d.rare, cap, dim, stopped, isFocus, outerHi, d.DisplayName, nameCol, s > 0 || isFocus);

            // 絵 (Resources/Game2D/CardArt/*.png・62×36 無拡縮 1:1)
            var art = CardArt(d.id);
            float k = stopped ? 0.45f : dim ? 0.55f : 1f;
            if (art != null) Stamp(art, BattleLcdLayout.ArtW, BattleLcdLayout.ArtH, r.x + BattleLcdLayout.ArtX, r.y + BattleLcdLayout.ArtY, k, bottomUp: true);
            else TxtC(Game2DTerminalLook.KindShort(d.kind), r.x + r.width / 2, r.y + BattleLcdLayout.ArtY + BattleLcdLayout.ArtH / 2 - 4, dim ? DimC : Bone, false);

            // 中央下差し口 (1口 or 2口中央対称・案B 改)
            var dice = _cardDiceBuf; dice.Clear();
            for (int i = 0; i < sim.slot.Length; i++) if (sim.slot[i] == s && i != _dragDie) dice.Add(i);

            float sMul = stopped ? 0.50f : dim ? 0.62f : 1f;
            Color32 baseDk = ScaleCol(d.rare ? RareGoldDk : pal.deep, sMul);
            Color32 baseMd = ScaleCol(d.rare ? RareGoldMd : pal.mid, sMul);
            Color32 baseHi = ScaleCol(d.rare ? RareGoldHi : pal.hi, sMul);
            Color32 baseGl = ScaleCol(d.rare ? RareGoldGl : Game2DTerminalLook.Mix(pal.hi, Bone, 0.35f), sMul);
            Color32 wellCatch = ScaleCol(d.rare ? RareGoldDk : pal.body, 0.72f * sMul);
            string condShort = SocketCondShort(d.cond);

            for (int q = 0; q < cap; q++)
            {
                var sr = SockRect(r, q, cap);
                bool swapSock = dragging && fits && bumped >= 0 && q < dice.Count && dice[q] == bumped;
                bool targetSock = dragging && fits && (dice.Count <= q || swapSock);
                int pVal = 0;
                float dBright = 1f;
                bool roleHighlight = false;
                if (q < dice.Count)
                {
                    int di = dice[q];
                    if (sim.phase != Game2DBattleSim.P.PRoll)
                    {
                        pVal = sim.pd[di];
                        // 未発動 (不発・2口の1個目途中など) でも灰色にくすみすぎないよう 0.90f に留め、発動時は完全 1.0f で床ダイスと同等の鮮やかさを維持
                        dBright = plugged && !fires ? 0.90f : 1f;
                    }
                    roleHighlight = sim.IsRoleDie(di) && !swapSock;
                }
                Color32 rDk = baseDk, rMd = baseMd, rHi = baseHi, rGl = baseGl;
                if (targetSock)
                {
                    var tc = _hoverCard == s ? Gold2 : Amber;
                    rDk = RareGoldDk; rMd = Amber; rHi = tc; rGl = Bone;
                }
                else if (roleHighlight)
                {
                    rDk = RareGoldDk; rMd = RareGoldMd; rHi = Game2DKit.Gold; rGl = RareGoldGl;
                }
                string qCond = (q == 0 || (cap >= 2 && d.cond == TerminalCond.PairSame)) ? condShort : null;
                DrawStyleBSocket(sr, rDk, rMd, rHi, rGl, wellCatch, pVal, dBright, qCond);
            }

            if (stopped) Rect(r.x + 6, r.y + BattleLcdLayout.ArtY + 13, r.width - 12, 1, StopMark);      // 止まっている = 横切る 1 本の線
            // 撃の番号 (左上・重なり非干渉)
            int hitNo = d.kind == TerminalKind.Attack && (plugged || (sim.HasDragPreview && _hoverCard == s)) ? sim.HitNo(s) : 0;
            int labelX = r.x + BattleLcdLayout.LabelLeft;
            if (hitNo > 0)
            {
                int bx = r.x + BattleLcdLayout.ArtX + 1, by = r.y + BattleLcdLayout.ArtY + 1, bw = Game2DJpFont.Width(hitNo.ToString()) + 4;
                Rect(bx - 1, by - 1, bw + 2, Game2DJpFont.Cell + 2, Edge);
                Rect(bx, by, bw, Game2DJpFont.Cell, new Color32(28, 22, 18, 255));
                Rect(bx, by, bw, 1, RareGoldHi); Rect(bx, by + Game2DJpFont.Cell - 1, bw, 1, RareGoldMd);
                Rect(bx, by, 1, Game2DJpFont.Cell, RareGoldHi); Rect(bx + bw - 1, by, 1, Game2DJpFont.Cell, RareGoldMd);
                TxtC(hitNo.ToString(), bx + bw / 2, by, RareGoldGl, false);
                labelX = bx + bw + 3;
            }
            // 札の印 (左寄せ: 右隣カードと重なっても読める)
            bool kept = sim.CanOperate && sim.IsKept(s);
            string label = stopped ? "停止" : cand ? (chosen ? "対象" : "候補") : plugged && !fires ? "不発" : kept ? "残す" : cap >= 2 && sim.Remaining(s) > 0 && plugged ? "残" + sim.Remaining(s) : null;
            if (label != null)
            {
                Txt(label, labelX, r.y + BattleLcdLayout.LabelY, stopped ? StopMark : kept ? Gold2 : cand && chosen ? Bone : label == "不発" ? DimC : KeepMark);
            }
            else if (hitNo == 0)
            {
                // 未配線時の特性バッジ (充電コスト / 使い捨て / 常設): ホバー前でも手札の戦略特性を一目で識別できる
                string prop = d.chargeCost > 0 ? (d.disposable ? "充" + d.chargeCost + "使" : "充" + d.chargeCost)
                            : d.disposable ? "使"
                            : d.permanent ? "常"
                            : null;
                if (prop != null)
                {
                    Color32 propCol = d.chargeCost > 0 ? Gold2 : d.disposable ? Heavy : BlueC;
                    int px = r.x + BattleLcdLayout.ArtX + 1, py = r.y + BattleLcdLayout.ArtY + 1;
                    int pw = Game2DJpFont.Width(prop) + 4;
                    Rect(px - 1, py - 1, pw + 2, Game2DJpFont.Cell + 1, Edge);
                    Rect(px, py, pw, Game2DJpFont.Cell - 1, new Color32(22, 18, 20, 255));
                    Frame1(px, py, pw, Game2DJpFont.Cell - 1, ScaleCol(propCol, 0.72f));
                    TxtC(prop, px + pw / 2, py, propCol, false);
                }
            }
        }

        // ── 統一待機帯 ＋ 鋭角 3D 立方体ダイス (v12 Sharp SSAA 1:1 承認版) ──

        private static DiceSkin CurrentDiceSkin()
            => Game2DDiceSkins.Of(EquippedDie.IdOf(GameManager.Instance?.Run));

        private static int CurrentRoleHealBonus()
            => DiePassives.RoleHealBonus(GameManager.Instance?.Run);

        /// <summary>統一待機帯の下地・役周辺オーバーレイ (DrawRight・手札の奥に描き、右列ボタンや状態バッジを暗転させない)。</summary>
        private void DrawBandBackdrop()
        {
            var s = _sim; int n = s.DiceCount; if (n == 0) return;
            bool rollPhase = s.phase == Game2DBattleSim.P.PRoll;
            bool wirePhase = s.phase == Game2DBattleSim.P.Wire;
            bool hasRole = s.roles.Count > 0;
            RoleKind? activeRole = hasRole ? (RoleKind?)s.roles[0] : null;
            var th = Game2DBattleFx.RoleThemeOf(activeRole);

            // 1) 大役リーチ (コマ回転タメ 0.38..0.94s) の集中ビネット OR 成立役カラーの控えめな 2×2 周辺 Bayer オーバーレイ
            if (rollPhase && s.IsBigReachRoll && s.t >= 0.34f && s.t < 0.96f)
            {
                float fIn = Mathf.Clamp01((s.t - 0.34f) / 0.10f);
                float fOut = s.t < 0.84f ? 1f : Mathf.Clamp01(1f - (s.t - 0.84f) / 0.12f);
                BandRollDiePos(2, n, out int r2x, out int r2y);
                Game2DBattleFx.ApplyReachFocusVignette2x(_c, r2x, r2y, fIn * fOut);
            }
            if ((hasRole || _bandHasLastRole) && (rollPhase || wirePhase))
            {
                RoleKind periphRole = hasRole ? s.roles[0] : _bandLastRole;
                bool big = YachtRoles.IsBig(periphRole);
                float baseStr = big ? 0.78f : 0.60f;
                float intensity = 0f;
                if (rollPhase && hasRole)
                {
                    float start = Mathf.Max(0f, s.RollTotalDur - 0.08f);
                    intensity = Mathf.Clamp01((s.t - start) / 0.08f) * baseStr;
                }
                else if (BandWaiting && hasRole)
                {
                    intensity = baseStr * (0.90f + 0.10f * Mathf.Sin(_bandWaitT * 4.2f));
                }
                else if (_bandCommitted && _bandCommitT < BandPeriphFadeDur)
                {
                    intensity = baseStr * (1f - _bandCommitT / BandPeriphFadeDur);
                }
                if (intensity > 0.02f)
                    Game2DBattleFx.ApplyRolePeripheralOverlay2x(_c, periphRole, intensity, Time.unscaledTime);
            }

            // 2) クリーンな統一待機帯 (背景線ゼロ・役なしでも必ず表示・掴みで 0.12s 消去)
            if (_bandOpen > 0.02f && (rollPhase || wirePhase))
                DrawUnifiedWaitingBand(activeRole, th, _bandOpen);
        }

        private void DrawFloor()
        {
            var s = _sim; int n = s.DiceCount; if (n == 0) return;
            var skin = CurrentDiceSkin();
            bool rollPhase = s.phase == Game2DBattleSim.P.PRoll;
            bool wirePhase = s.phase == Game2DBattleSim.P.Wire;
            bool hasRole = s.roles.Count > 0;
            RoleKind? activeRole = hasRole ? (RoleKind?)s.roles[0] : null;
            var th = Game2DBattleFx.RoleThemeOf(activeRole);

            // 3) 大役リーチ時の 1〜2 個目の下 2×2 待機リング (0.38..0.94s)
            if (rollPhase && s.IsBigReachRoll && s.t >= 0.38f && s.t < 0.96f)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(s.t * 16f);
                for (int ri = 0; ri < 2 && ri < n; ri++)
                {
                    BandRollDiePos(ri, n, out int rx, out _);
                    Game2DBattleFx.DrawReachRing2x(_c, rx, BandFloorY, 15f + pulse * 3f, 5.2f + pulse * 1.1f, th.hi, th.mid, pulse);
                }
            }

            // 4) 全ダイスを鋭角 3D 立方体で描画 (飛行 / コマ回転タメ / 帯上待機 24px / 床滑空 24→19px / 床静止 19px)
            for (int i = 0; i < n; i++)
            {
                if (i == _dragDie || (!rollPhase && i < s.slot.Length && s.slot[i] >= 0)) continue;
                int bx, by;
                if (rollPhase) BandRollDiePos(i, n, out bx, out by);
                else BandWaitDiePos(i, n, out bx, out by);
                int faceVal = Mathf.Clamp(s.pd[i], 1, 9);
                int[] cubeFaces = (s.rollCubeFaces != null && i < s.rollCubeFaces.Length) ? s.rollCubeFaces[i] : null;

                if (rollPhase)
                {
                    float tLand = s.DieLandTime(i);
                    bool isBigDie2 = s.IsBigReachRoll && i == 2;
                    if (isBigDie2)
                    {
                        DrawBigReachDie2(skin, cubeFaces, faceVal, bx, by, s.t, th);
                    }
                    else if (s.t < tLand)
                    {
                        float u = Mathf.Clamp01(s.t / Mathf.Max(0.01f, tLand));
                        float sx0 = bx - 88f + i * 28f, sy0 = by - 72f;
                        float cx = Mathf.Lerp(sx0, bx, u);
                        float arcH = u < 0.72f ? Mathf.Sin(u / 0.72f * Mathf.PI) * 42f : Mathf.Sin((u - 0.72f) / 0.28f * Mathf.PI) * 9f;
                        float cy = Mathf.Lerp(sy0, by, u) - arcH;
                        float rem = 1f - u;
                        float ang = (540f + i * 90f) * rem * rem;
                        var axis = (i & 1) == 0 ? new Vector3(0.85f, 0.72f, 0.28f) : new Vector3(-0.78f, 0.82f, -0.24f);
                        var rMat = BattleDiceCube3D.Mat3.Mul(BattleDiceCube3D.Mat3.AxisAngle(axis, ang), BattleDiceCube3D.RRest);
                        float shK = Mathf.Clamp01(1f - arcH / 70f);
                        BattleDiceCube3D.DrawEllipticalShadow(_c, Mathf.RoundToInt(cx), BandFloorY, 12f * (0.55f + 0.45f * shK), 3.6f * (0.55f + 0.45f * shK), 0.36f * shK);
                        if (cubeFaces != null)
                            BattleDiceCube3D.RenderToCanvas(_c, skin, cubeFaces, rMat, 22.5f, 52, Mathf.RoundToInt(cx), Mathf.RoundToInt(cy), darkMul: _dark);
                        else
                            BattleDiceCube3D.DrawSettled(_c, skin, faceVal, 24f, Mathf.RoundToInt(cx), Mathf.RoundToInt(cy), darkMul: _dark);
                    }
                    else
                    {
                        float dtL = s.t - tLand;
                        int bounceY = dtL < 0.06f ? 2 : dtL < 0.11f ? -1 : 0;
                        float flK = dtL < 0.10f ? (1f - dtL / 0.10f) * 0.55f : 0f;
                        BattleDiceCube3D.DrawEllipticalShadow(_c, bx, BandFloorY, 12.5f, 3.6f, 0.38f);
                        Game2DBattleFx.DrawLandingDust2x(_c, bx, BandFloorY, dtL, 0.85f);
                        BattleDiceCube3D.DrawSettled(_c, skin, faceVal, 24f, bx, by + bounceY, flashCol: Bone, flashK: flK, darkMul: _dark);
                    }
                    continue;
                }

                if (!s.rolled)
                {
                    BattleLcdLayout.FloorPos(i, out int fx, out int fy);
                    Box(fx, fy, 18, 18, Game2DKit.Ivory, Edge); TxtC("?", fx + 9, fy + 3, Edge, false);
                    continue;
                }

                if (BandWaiting)
                {
                    bool hover = _hoverCard < 0 && _hasMouse && In(_mouse, DieRect(i)) && s.CanOperate;
                    int lift = hover ? -2 : 0;
                    float flK = _bandWaitT < 0.10f ? (1f - _bandWaitT / 0.10f) * 0.45f : 0f;
                    BattleDiceCube3D.DrawEllipticalShadow(_c, bx, BandFloorY, 12.5f, 3.6f, hover ? 0.28f : 0.38f);
                    if (_bandWaitT < 0.22f) Game2DBattleFx.DrawLandingDust2x(_c, bx, BandFloorY, _bandWaitT, 0.85f);
                    Color32? halo = hover ? (Color32?)Bone : (s.IsRoleDie(i) ? (Color32?)th.hi : null);
                    BattleDiceCube3D.DrawSettled(_c, skin, faceVal, 24f, bx, by + lift, flashCol: hasRole ? th.hi : Bone, flashK: flK, haloCol: halo, darkMul: _dark);
                    continue;
                }

                // 確定済み: 他ダイスは 0.28s で帯 (24px) → 床 (19px) へ滑空。押下中未ドラッグのダイスはその場に留める
                BattleLcdLayout.FloorPos(i, out int fx0, out int fy0);
                int flCx = fx0 + 9, flCy = fy0 + 9;
                if (_pressDie == i && _dragDie < 0)
                {
                    int holdX = _bandCommitT < 0.08f ? bx : flCx;
                    int holdY = _bandCommitT < 0.08f ? by - 2 : flCy - 2;
                    float holdEdge = _bandCommitT < 0.08f ? 24f : 19f;
                    BattleDiceCube3D.DrawEllipticalShadow(_c, holdX, holdY + 12, holdEdge * 0.48f, 3.2f, 0.30f);
                    BattleDiceCube3D.DrawSettled(_c, skin, faceVal, holdEdge, holdX, holdY, haloCol: Bone, darkMul: _dark);
                    continue;
                }
                if (_bandCommitT < BandGlideDur)
                {
                    float u = Mathf.Clamp01(_bandCommitT / BandGlideDur);
                    float e = 1f - (1f - u) * (1f - u);
                    float arc = Mathf.Sin(u * Mathf.PI) * 14f;
                    int cx = Mathf.RoundToInt(Mathf.Lerp(bx, flCx, e));
                    int cy = Mathf.RoundToInt(Mathf.Lerp(by, flCy, e) - arc);
                    float edgePx = Mathf.Lerp(24f, 19f, e);
                    int shY = Mathf.RoundToInt(Mathf.Lerp(BandFloorY, flCy + 10, e));
                    BattleDiceCube3D.DrawEllipticalShadow(_c, cx, shY, edgePx * 0.48f, 3.2f, 0.32f);
                    Color32? halo = s.IsRoleDie(i) ? (Color32?)th.hi : null;
                    BattleDiceCube3D.DrawSettled(_c, skin, faceVal, edgePx, cx, cy, haloCol: halo, darkMul: _dark);
                }
                else
                {
                    bool hover = _hoverCard < 0 && _hasMouse && In(_mouse, DieRect(i)) && s.CanOperate;
                    // A-3 本体に 1px 暗縁取りと床楕円影があるため、非ホバー・非役時の二重 Edge ハローは不要
                    BattleDiceCube3D.DrawEllipticalShadow(_c, flCx, flCy + 9, 11.5f, 4.2f, hover ? 0.44f : 0.58f);
                    Color32? halo = hover ? (Color32?)Bone : (s.IsRoleDie(i) ? (Color32?)th.hi : null);
                    BattleDiceCube3D.DrawSettled(_c, skin, faceVal, 19f, flCx, flCy + (hover ? -1 : 0), haloCol: halo, darkMul: _dark);
                }
            }

            // 5) 確定後・床ダイス上のコンパクト役バッジ (実数値準拠 ShortBadge)
            if (s.rolled && _bandCommitted && hasRole)
            {
                var k = s.roles[0];
                string badge = YachtRoles.ShortBadge(k, CurrentRoleHealBonus());
                BattleLcdLayout.FloorPos(Mathf.Max(0, n - 1), out _, out int ty);
                int by = Mathf.Min(BattleLcdLayout.FloorY, ty) - 17;
                int bw = Game2DJpFont.Width(badge) + 10;
                int bx = BattleLcdLayout.FloorX;
                _c.Rect(bx, by, bw, 14, C(th.bg), 0.88f, false);
                Frame1(bx, by, bw, 14, th.mid);
                Txt(badge, bx + 5, by + 2, th.hi, false);
            }
        }

        private void DrawBigReachDie2(DiceSkin skin, int[] cubeFaces, int faceVal, int bx, int by, float t, Game2DBattleFx.RoleTheme th)
        {
            const float tFly = 0.38f, tSpinEnd = 0.82f, tCollapseEnd = 1.00f;
            const float spinEdge = 22.5f; // 透視投影で正面 24×24 (着地サイズ) に完全一致
            if (t < tFly)
            {
                float u = Mathf.Clamp01(t / tFly);
                BattleDiceCube3D.TopSpinPose(0f, spinEdge, bx, BandFloorY, out var rSpin0, out float sxEnd, out float syEnd, out _);
                float cx = Mathf.Lerp(bx + 115f, sxEnd, u);
                float cy = Mathf.Lerp(by - 72f, syEnd, u) - Mathf.Sin(u * Mathf.PI) * 34f;
                float rem = 1f - u;
                var rTumble = BattleDiceCube3D.Mat3.Mul(BattleDiceCube3D.Mat3.AxisAngle(new Vector3(0.75f, 0.88f, 0.30f), 420f * rem * rem), rSpin0);
                var rMat = u > 0.70f ? BattleDiceCube3D.Mat3.Slerp(rTumble, rSpin0, (u - 0.70f) / 0.30f) : rTumble;
                float shK = Mathf.Clamp01(0.45f + 0.55f * u);
                BattleDiceCube3D.DrawEllipticalShadow(_c, Mathf.RoundToInt(cx), BandFloorY, 12f * shK, 3.6f * shK, 0.34f * shK);
                if (cubeFaces != null) BattleDiceCube3D.RenderToCanvas(_c, skin, cubeFaces, rMat, spinEdge, 52, Mathf.RoundToInt(cx), Mathf.RoundToInt(cy), darkMul: _dark);
                else BattleDiceCube3D.DrawSettled(_c, skin, faceVal, 24f, Mathf.RoundToInt(cx), Mathf.RoundToInt(cy), darkMul: _dark);
            }
            else if (t < tSpinEnd)
            {
                float u = Mathf.Clamp01((t - tFly) / (tSpinEnd - tFly));
                BattleDiceCube3D.TopSpinPose(u, spinEdge, bx, BandFloorY, out var rMat, out float cx, out float cy, out float wobDeg);
                BattleDiceCube3D.DrawEllipticalShadow(_c, bx, BandFloorY, 11f + wobDeg * 0.14f, 4.0f, 0.42f);
                BattleDiceCube3D.DrawViewfinderCorners(_c, bx, Mathf.RoundToInt(cy), 21, 21, th.hi, 6);
                if (cubeFaces != null) BattleDiceCube3D.RenderToCanvas(_c, skin, cubeFaces, rMat, spinEdge, 54, Mathf.RoundToInt(cx), Mathf.RoundToInt(cy), darkMul: _dark);
                else BattleDiceCube3D.DrawSettled(_c, skin, faceVal, 24f, Mathf.RoundToInt(cx), Mathf.RoundToInt(cy), darkMul: _dark);
            }
            else
            {
                float s = Mathf.Clamp01((t - tSpinEnd) / (tCollapseEnd - tSpinEnd));
                BattleDiceCube3D.TopSpinPose(1f, spinEdge, bx, BandFloorY, out var rEnd, out float xEnd, out float yEnd, out _);
                BattleDiceCube3D.CollapsePose(s, rEnd, xEnd, yEnd, bx, by, out var rMat, out float cx, out float cy);
                BattleDiceCube3D.DrawEllipticalShadow(_c, Mathf.RoundToInt(cx), BandFloorY, 12.5f, 3.8f, 0.40f);
                float flK = s > 0.88f ? (s - 0.88f) / 0.12f * 0.55f : 0f;
                if (cubeFaces != null) BattleDiceCube3D.RenderToCanvas(_c, skin, cubeFaces, rMat, spinEdge, 54, Mathf.RoundToInt(cx), Mathf.RoundToInt(cy), flashCol: th.hi, flashK: flK, darkMul: _dark);
                else BattleDiceCube3D.DrawSettled(_c, skin, faceVal, 24f, Mathf.RoundToInt(cx), Mathf.RoundToInt(cy), flashCol: th.hi, flashK: flK, darkMul: _dark);
            }
        }

        private void DrawUnifiedWaitingBand(RoleKind? role, Game2DBattleFx.RoleTheme th, float openK)
        {
            float e = openK * openK * (3f - 2f * openK);
            int halfH = Mathf.Max(2, Mathf.RoundToInt(BandHalfH * e));
            int y0 = BandCy - halfH, y1 = BandCy + halfH;
            int h = y1 - y0;
            // A-3 案 A: 帯高 50px (敵 HP y=137 / 臨界 / 手札 y=192 と完全非干渉)・左列ダイス 3 個 / 右列 役名＋ガイド文
            _c.Rect(0, y0, BattleCanvas.W, h, C(th.bg), 0.86f * e, false);
            var cOut = C(Edge);
            var cHi = C(th.hi);
            var cMid = C(th.mid);
            _c.Rect(0, y0 - 1, BattleCanvas.W, 1, cOut, e, false);
            _c.Rect(0, y0, BattleCanvas.W, 1, cHi, e, false);
            _c.Rect(0, y0 + 1, BattleCanvas.W, 1, cMid, 0.85f * e, false);
            _c.Rect(0, y1 - 2, BattleCanvas.W, 1, cMid, 0.85f * e, false);
            _c.Rect(0, y1 - 1, BattleCanvas.W, 1, cHi, e, false);
            _c.Rect(0, y1, BattleCanvas.W, 1, cOut, e, false);

            if (openK < 0.65f) return;
            // A-3 挙動 2: PRoll 中 (中央着地時) は右列テキストを出さず、Wire で左スライド後に表示する
            float textK = _sim != null && _sim.phase == Game2DBattleSim.P.PRoll
                ? 0f
                : BandWaiting ? Mathf.Clamp01((_bandWaitT - 0.06f) / 0.09f) : 1f;
            if (textK <= 0.10f) return;
            _c.Rect(202, y0 + 8, 1, Mathf.Max(4, h - 16), cMid, 0.65f * textK, false);

            string title, sub;
            Color32 titleCol = th.hi, subCol = Bone;
            const int TextX = 216, TextMaxW = 250;
            if (!role.HasValue)
            {
                title = "役なし";
                sub = "ダイスをつかんでカードへ挿す";
                subCol = DimC;
            }
            else
            {
                var k = role.Value;
                if (k == RoleKind.Straight) title = "《 連番 》 連なり";
                else title = (YachtRoles.IsTriple(k) ? "《 ゾロ目 》 " : "《 対 》 ") + YachtRoles.ThemeOf(YachtRoles.FaceOf(k));
                sub = Game2DJpFont.Clip(YachtRoles.DescribeEffect(k, CurrentRoleHealBonus()), TextMaxW);
            }
            Txt(Game2DJpFont.Clip(title, TextMaxW), TextX, BandY0 + 10, titleCol, true);
            Txt(Game2DJpFont.Clip(sub, TextMaxW), TextX, BandY0 + 27, subCol, true);
        }

        private void DrawDragGhost()
        {
            if (!_hasMouse) return;
            int mx = Mathf.FloorToInt(_mouse.x), my = Mathf.FloorToInt(_mouse.y);
            if (_dragDie >= 0 && _dragDie < _sim.DiceCount)
            {
                var skin = CurrentDiceSkin();
                Color32? halo = _sim.IsRoleDie(_dragDie) && _sim.roles.Count > 0 ? (Color32?)Game2DBattleFx.RoleThemeOf(_sim.roles[0]).hi : (Color32?)Bone;
                BattleDiceCube3D.DrawEllipticalShadow(_c, mx + 2, my + 12, 11f, 3.2f, 0.32f);
                BattleDiceCube3D.DrawSettled(_c, skin, _sim.pd[_dragDie], 22f, mx, my, haloCol: halo, darkMul: _dark);
            }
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

        /// <summary>敵の頭上の棒と、 その右の K5b 数値タグ (・反射アイコン) とニキシー管の範囲。 説明の帯はここに被せない。</summary>
        private RectInt BarZone()
        {
            int x = BattleMotion.EX + BattleLcdLayout.EBarDx, y = HeadFeetNow + BattleLcdLayout.EBarDy;
            int top = Mathf.Min(y - 2, y + BattleLcdLayout.ENumDy - 1);
            int bottom = Mathf.Max(y + BattleLcdLayout.EBarH + BattleLcdLayout.EGaugeH + 2, y + BattleLcdLayout.ENumDy + BattleLcdLayout.ENumH + 1);
            return new RectInt(x - 5, top, BattleLcdLayout.EBarW + BattleLcdLayout.ENumGap + 104, bottom - top);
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
            else if (_hoverRelic >= 0 && _hoverRelic < _visRelics.Count && ExtrasUp)
            {
                var vr = _visRelics[_hoverRelic];
                lines = RelicTipLines(vr.id, out head); edge = headCol = Chg; anchor = RelicAnimRect(vr); above = false; dimCaps = true;
            }
            else if (_hoverZone == Zone.Head) { lines = EnemyTipLines(out bool hasEnemyName); edge = RedC; headCol = hasEnemyName ? Gold2 : Bone; anchor = HeadRect(); above = false; }
            else if (_hoverZone == Zone.Hp) { lines = HpTipLines(); edge = GreenC; headCol = Bone; anchor = HpRect(); }
            else if (_hoverZone == Zone.Orb && ExtrasUp) { lines = OrbTipLines(); edge = headCol = Chg; anchor = ChargeRect(); }
            else if (_hoverZone == Zone.Deck && ExtrasUp) { lines = DeckTipLines(); edge = DimC; anchor = DeckRect(); above = false; }
            else if (_hoverZone == Zone.Support && ExtrasUp)
            {
                lines = _sim.SupportTipLines();
                edge = headCol = _sim.SupportLive ? Gold2 : SupportHudCol;
                anchor = SupportGaugeRect();
                above = false;
            }
            else if (_hoverZone == Zone.Heat && ExtrasUp)
            {
                _sim.GetHeatGauge(out int meter, out int thresh);
                lines = new List<string>
                {
                    "臨界 " + meter + "/" + thresh,
                    "攻撃の出目で蓄積・満ちると爆発 ([?]で詳細)"
                };
                edge = headCol = meter >= thresh ? Gold2 : Heavy;
                anchor = HeatGaugeRect();
                above = false;
            }
            if (lines == null || lines.Count == 0) return;
            int n = Mathf.Min(BattleLcdLayout.TipLinesMax, lines.Count), lh = Game2DJpFont.LineH;
            int tw = 0; for (int i = 0; i < n; i++) tw = Mathf.Max(tw, Game2DJpFont.Width(lines[i]));
            int w = tw + 10, h = 6 + n * lh + 2;
            bool sideGauge = _hoverZone == Zone.Support || _hoverZone == Zone.Heat;
            int x = sideGauge
                ? Mathf.Clamp(anchor.xMax + 4, BattleLcdLayout.SafeX0, BattleLcdLayout.SafeX1 + 1 - w)
                : Mathf.Clamp(anchor.x + anchor.width / 2 - w / 2, BattleLcdLayout.SafeX0, BattleLcdLayout.SafeX1 + 1 - w);
            int y = sideGauge
                ? Mathf.Clamp(anchor.y, BattleLcdLayout.SafeY0, BattleLcdLayout.SafeY1 + 1 - h)
                : Mathf.Clamp(above ? anchor.y - h - 3 : anchor.y + anchor.height + 3, BattleLcdLayout.SafeY0, BattleLcdLayout.SafeY1 + 1 - h);
            // B-3: 戦闘カードホバー時、待機ダイス群と中央敵シルエットへの遮蔽を避けて横の空きへ寄せる
            if (_hoverCard >= 0 && !BandWaiting)
            {
                var diceZone = new RectInt(BattleLcdLayout.FloorX - 2, BattleLcdLayout.FloorY - 4, 108, 28);
                if (new RectInt(x, y, w, h).Overlaps(diceZone))
                {
                    int rightX = Mathf.Min(BattleLcdLayout.SafeX1 + 1 - w, diceZone.xMax + 4);
                    if (rightX >= diceZone.xMax + 2) x = rightX;
                    else y = Mathf.Max(BattleLcdLayout.SafeY0, diceZone.y - h - 3);
                }
            }
            // 待機帯のロール直後にカードへ触った時、3 個のダイスと役テキストに吹き出しが被らないよう帯の上へ逃がす
            if (BandWaiting && _hoverCard >= 0)
            {
                var band = new RectInt(0, BandY0 - 2, BattleCanvas.W, BandY1 - BandY0 + 4);
                if (new RectInt(x, y, w, h).Overlaps(band))
                {
                    y = Mathf.Clamp(BandY0 - h - 4, BattleLcdLayout.SafeY0, BattleLcdLayout.SafeY1 + 1 - h);
                }
            }
            // 敵の頭上の棒 (と右の数) に被るなら、 横または上へ逃がす (待機帯中は下へ落とさず横か上へ逃がす)
            var bar = BarZone();
            if (new RectInt(x, y, w, h).Overlaps(bar))
            {
                if (BandWaiting && _hoverCard >= 0 && bar.x - w - 3 >= BattleLcdLayout.SafeX0 && anchor.x + anchor.width / 2 < BattleMotion.EX)
                {
                    x = bar.x - w - 3;
                }
                else
                {
                    y = Mathf.Max(BattleLcdLayout.SafeY0, bar.y - h - 2);
                    var hr = HeadRect();
                    if (new RectInt(x, y, w, h).Overlaps(hr))
                    {
                        if (hr.y - h - 2 >= BattleLcdLayout.SafeY0) y = hr.y - h - 2;
                        else if (!BandWaiting) y = hr.yMax + 1;
                    }
                }
            }
            DrawTipBox(x, y, w, h, TipBg, edge);
            int[] capOff = null;
            bool[] capMask = dimCaps ? BuildCapDimMask(lines, head, n, out capOff) : null;
            for (int i = 0; i < n; i++)
            {
                if (i < head) Txt(lines[i], x + 5, y + 4 + i * lh, headCol, false);
                else TxtTerms(lines[i], x + 5, y + 4 + i * lh, Bone, capMask, capOff != null ? capOff[i] : 0);
            }
        }

        /// <summary>浮遊ツールチップ用のアンティーク真鍮ベベル＋1px 落影枠 (KitPix.TipBox と同系)。</summary>
        private void DrawTipBox(int x, int y, int w, int h, Color32 fill, Color32 rim)
        {
            if (w <= 2 || h <= 2) return;
            // 右下 1px 落影
            Rect(x + 1, y + h, w, 1, Edge);
            Rect(x + w, y + 1, 1, h, Edge);
            // 外枠 1px 暗縁 + 内側塗り
            Box(x, y, w, h, fill, Edge);
            if (w < 6 || h < 6) return;
            var rimDark = new Color32((byte)(rim.r * 62 / 100), (byte)(rim.g * 62 / 100), (byte)(rim.b * 62 / 100), 255);
            var corner = new Color32((byte)Mathf.Min(255, rim.r * 130 / 100), (byte)Mathf.Min(255, rim.g * 126 / 100), (byte)Mathf.Min(255, rim.b * 116 / 100), 255);
            // 内側ベベル (上・左を明、下・右を暗)
            Rect(x + 1, y + 1, w - 2, 1, rim);
            Rect(x + 1, y + 1, 1, h - 2, rim);
            Rect(x + 1, y + h - 2, w - 2, 1, rimDark);
            Rect(x + w - 2, y + 1, 1, h - 2, rimDark);
            // 四隅の 2×2 明るめ角飾り (KitPix.SubPane と同一配置)
            Px(x + 1, y + 1, corner); Px(x + 2, y + 1, corner); Px(x + 1, y + 2, corner);
            Px(x + w - 2, y + 1, corner); Px(x + w - 3, y + 1, corner); Px(x + w - 2, y + 2, corner);
            Px(x + 1, y + h - 2, corner); Px(x + 2, y + h - 2, corner); Px(x + 1, y + h - 3, corner);
            Px(x + w - 2, y + h - 2, corner); Px(x + w - 3, y + h - 2, corner); Px(x + w - 2, y + h - 3, corner);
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
            if (!sim.ShowingResult && d.baseId == TerminalIds.Charge)
            {
                int loss = sim.PrevTurnHpLoss;
                extra.Add("前ターン被弾: " + loss + (loss > 0 ? " (最大 " + loss + " 回復)" : " (回復なし)"));
            }
            if (sim.IsKept(f)) extra.AddRange(Game2DJpFont.Lines("次のターンへ残す (クリックで外す)", iw));
            else if (sim.CanKeep(f) && !sim.ShowingResult && sim.Remaining(f) > 0) extra.AddRange(Game2DJpFont.Lines("クリック: 次のターンへ残す", iw));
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
            var enemy = s != null ? s.DisplayedEnemy : (CombatManager.Instance?.CurrentEnemy ?? GameManager.Instance?.CurrentEnemy);
            if (enemy != null && !string.IsNullOrEmpty(enemy.displayName)) { l.Add(enemy.displayName); hasEnemyName = true; }
            var dice = new List<string>(); for (int i = 0; i < s.enemyDiceCount; i++) dice.Add(s.ed[i].ToString());
            l.Add("敵の出目 " + string.Join("・", dice) + " (計 " + s.EnemyDiceSum + ")");
            l.Add("攻撃 " + s.eatk + (s.burst > 0 ? " + 烈炎 " + s.burst : "") + "  防御 " + s.edef);
            string hpLine = "HP " + (_fx != null ? _fx.EnemyHp + "/" + _fx.EnemyMax : "-");
            if (s.enemyShield > 0)
            {
                hpLine += "  シールド " + s.enemyShield;
                if (s.enemyShieldReflectRate > 0f)
                    hpLine += " (反射 " + Mathf.RoundToInt(s.enemyShieldReflectRate * 100f) + "%)";
            }
            l.Add(hpLine);
            l.Add("ターン " + s.turn + "  激化 " + s.Stage + (s.NextStageIn >= 0 ? " (あと " + s.NextStageIn + "T で敵攻撃↑)" : " (最大・敵攻撃↑)"));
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
                l.Add("会心 " + Mathf.RoundToInt(_hs.critRate * 100f) + "% " + _hs.critMul.ToString("0.0") + "倍" + (s.CurrentRenki > 0 ? "  練気 " + s.CurrentRenki : ""));
                l.Add("攻撃 " + _hs.attack + "  防御 " + _hs.defense + "  貫通 " + _hs.pen);
                if (s.HasDeckItems && s.CurrentDisposed > 0) l.Add("使い捨て使用 " + s.CurrentDisposed + "回");
                if (_hs.consOutgoingPct > 0) l.Add("与ダメ +" + _hs.consOutgoingPct + "% (消耗品)");
                if (_hs.toilCutPct > 0) l.Add(EventSystem.TimedEffects.BattleBoonRule.ToilName + " 与えるダメージ −" + _hs.toilCutPct + "%");
            }
            if (s.CanOperate) l.Add("受ける見込み " + (s.down || s.charging ? 0 : s.eatk + s.burst) + " / 守り " + Guard() + " (目安)");
            return l;
        }

        private List<string> OrbTipLines()
        {
            var s = _sim; var l = new List<string>();
            if (ShowCharge) l.Add("充電 " + s.charge);
            if (s.canReroll && s.rerollsLeft > 0) l.Add("振り直す: 残り " + s.rerollsLeft + " 回 (E)");
            else if (s.canReroll && s.gambleDie) l.Add("振り直す: HP −" + DiePassives.GambleHpCost + " で振り直す (E)");
            else l.Add("いまは振り直せない");
            l.Add("役: 同2(対) / 同3(ゾロ目) / 3連番(連なり)");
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

        // ── 秘宝の列 (2.A 発動中のみ表示 + 18×18 RarityFrame + 2px 間隔 + ポップイン/退出/左詰め) ──
        //   RelicMode.State: !v.spent && (v.lit || v.count > 0) の間のみ表示。1 戦闘 1 回消費時は 0.30s 暗転通知 → フェード退出 → 残存秘宝が滑らかに左詰め。
        //   RelicMode.Pulse: RelicFireProbe 発火時に白金フラッシュでポップイン → 約 0.85s 保持 → フェード退出。
        //   RelicMode.Quiet (【規則】) および未発動品: 上段へは出さず、全所持一覧は左上バッグから閲覧する。

        private sealed class RelicSlotAnim
        {
            public string id;
            public float x;            // RelicX からの現在相対 x (dot・滑らかに左詰め補間)
            public float enterAt;      // ポップイン開始時刻 (初期シード時は -10f)
            public float exitAt;       // 退出開始時刻 (<0 ならアクティブ)
            public float flareAt;      // 1px 拡張フラッシュ輪の開始時刻
            public bool spentExit;     // 1 戦闘 1 回消費による 0.30s 暗転→退出か
            public bool isPulse;
            public bool isSpent;
            public int count;
            public int lastCount;
            public bool percent;
            public float glow;
            public ItemSystem.ItemRarity? rarity;
            public int targetSlot;     // 0..RelicSlots-1 (-1 = フェード退出中または溢れ)
        }

        private const float RelicPopInSec = 0.18f;
        private const float RelicPulseHoldSec = 0.85f;
        private const float RelicSpentDimSec = 0.30f;
        private const float RelicFadeOutSec = 0.26f;
        private const float RelicFlareSec = 0.24f;
        private const float RelicSlideSpeed = 95f;     // 20px / 95 ≈ 0.21s (60fps で ~1.6px/frame <= MaxStepPerFrame)

        private readonly List<string> _relics = new List<string>();
        private readonly Dictionary<string, float> _relicFlashAt = new Dictionary<string, float>();
        private readonly List<RelicSlotAnim> _visRelics = new List<RelicSlotAnim>(24);
        private readonly HashSet<string> _activeScratch = new HashSet<string>();
        private int _relicSig = -1; private bool _relicHooked; private bool _relicBooted;
        private int _relicOverflowCount; private bool _relicOverflowLit;
        private static readonly Color32 RelicGlow = new Color32(0xf6, 0xce, 0x66, 255);
        private static readonly Color32 RelicPulseCol = new Color32(0xff, 0xf6, 0xbc, 255);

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
            if (own == null) { _visRelics.Clear(); _relicBooted = false; return; }
            var db = ItemSystem.ItemDatabase.Instance;
            foreach (var id in own)
            {
                var data = db != null ? db.GetItem(id) : null;
                if (data != null && data.category == ItemSystem.ItemCategory.Weapon) continue;      // 武器は攻撃の絵で見えるので並べない
                if (!_relics.Contains(id)) _relics.Add(id);
            }
            for (int i = _visRelics.Count - 1; i >= 0; i--)
                if (!_relics.Contains(_visRelics[i].id)) _visRelics.RemoveAt(i);
            if (_relics.Count == 0) _relicBooted = false;
        }

        private static int RelicSlots => Mathf.Max(1, (BattleLcdLayout.RelicRight - BattleLcdLayout.RelicX) / BattleLcdLayout.RelicPitch);
        private RectInt RelicRect(int i) => new RectInt(BattleLcdLayout.RelicX + i * BattleLcdLayout.RelicPitch + LeftOff, BattleLcdLayout.RelicY + TopOff, 18, 18);
        private RectInt RelicAnimRect(RelicSlotAnim vr) => new RectInt(BattleLcdLayout.RelicX + Mathf.RoundToInt(vr.x) + LeftOff, BattleLcdLayout.RelicY + TopOff, 18, 18);

        private int RelicAt(Vector2 d)
        {
            for (int i = 0; i < _visRelics.Count; i++)
            {
                var vr = _visRelics[i];
                if (vr.targetSlot < 0) continue;
                if (In(d, RelicAnimRect(vr))) return i;
            }
            return -1;
        }

        private RelicSlotAnim FindVisRelic(string id)
        {
            for (int i = 0; i < _visRelics.Count; i++) if (_visRelics[i].id == id) return _visRelics[i];
            return null;
        }

        private void StepRelics(float now, float dt)
        {
            if (_relics.Count == 0) { _visRelics.Clear(); _relicOverflowCount = 0; return; }
            var env = Env();
            var db = ItemSystem.ItemDatabase.Instance;
            _activeScratch.Clear();

            // 1) 発動中の State / Pulse を走査して追加・更新 (Quiet と非発動は除外)
            for (int i = 0; i < _relics.Count; i++)
            {
                var id = _relics[i];
                var mode = ItemSystem.PassiveSkills.RelicLookup.ModeOf(id, env, out var v);
                if (mode == ItemSystem.PassiveSkills.RelicMode.Quiet) continue;

                bool active = false;
                bool isPulse = mode == ItemSystem.PassiveSkills.RelicMode.Pulse;
                float glow = 0f;
                float pulseT0 = -10f;
                if (!isPulse)
                {
                    active = !v.spent && (v.lit || v.count > 0);
                    glow = v.lit ? 0.65f : (v.count > 0 ? 0.45f : 0f);
                }
                else if (_relicFlashAt.TryGetValue(id, out pulseT0))
                {
                    float age = now - pulseT0;
                    if (age >= 0f && age < RelicPulseHoldSec)
                    {
                        active = true;
                        glow = Mathf.Lerp(1.0f, 0.55f, age / RelicPulseHoldSec);
                    }
                }

                if (!active) continue;
                _activeScratch.Add(id);

                var slot = FindVisRelic(id);
                var data = db != null ? db.GetItem(id) : null;
                ItemSystem.ItemRarity? rar = data != null ? (ItemSystem.ItemRarity?)data.rarity : null;

                if (slot == null)
                {
                    slot = new RelicSlotAnim
                    {
                        id = id,
                        x = -1f,      // 後段で初期スロット位置を確定
                        enterAt = isPulse ? pulseT0 : (_relicBooted ? now : -10f),
                        exitAt = -1f,
                        flareAt = (_relicBooted || isPulse) ? (isPulse ? pulseT0 : now) : -10f,
                        spentExit = false,
                        isPulse = isPulse,
                        isSpent = false,
                        count = isPulse ? -1 : v.count,
                        lastCount = isPulse ? -1 : v.count,
                        percent = !isPulse && v.percent,
                        glow = glow,
                        rarity = rar,
                        targetSlot = -1,
                    };
                    _visRelics.Add(slot);
                }
                else
                {
                    bool reviving = slot.exitAt >= 0f;
                    slot.exitAt = -1f;
                    slot.spentExit = false;
                    slot.isSpent = false;
                    slot.isPulse = isPulse;
                    slot.rarity = rar;
                    slot.glow = glow;
                    if (reviving) { slot.enterAt = now; slot.flareAt = isPulse ? pulseT0 : now; }
                    if (isPulse)
                    {
                        if (pulseT0 > slot.flareAt + 0.01f) slot.flareAt = pulseT0;
                        slot.count = -1;
                        slot.percent = false;
                    }
                    else
                    {
                        if (v.count > slot.lastCount && slot.lastCount >= 0 && _relicBooted) slot.flareAt = now;
                        slot.count = v.count;
                        slot.lastCount = v.count;
                        slot.percent = v.percent;
                    }
                }
            }

            // 2) 非発動になったエントリの退出開始＆完了削除
            for (int i = _visRelics.Count - 1; i >= 0; i--)
            {
                var sl = _visRelics[i];
                if (_activeScratch.Contains(sl.id)) continue;
                if (sl.exitAt < 0f)
                {
                    var mode = ItemSystem.PassiveSkills.RelicLookup.ModeOf(sl.id, env, out var v);
                    bool spent = mode == ItemSystem.PassiveSkills.RelicMode.State && v.spent;
                    sl.exitAt = now;
                    sl.spentExit = spent;
                    sl.isSpent = spent;
                    sl.glow = 0f;
                }
                float exitDur = sl.spentExit ? (RelicSpentDimSec + RelicFadeOutSec) : RelicFadeOutSec;
                if (now - sl.exitAt >= exitDur)
                    _visRelics.RemoveAt(i);
            }

            // 3) 整列順: State を先・Pulse を右端側へ (同種内は既存順維持)
            //    スロット確保対象 = アクティブ中 + spentExit の暗転保持 0.30s 中
            int maxSlots = RelicSlots;
            int totalKeep = 0;
            for (int i = 0; i < _visRelics.Count; i++)
            {
                var sl = _visRelics[i];
                bool holdsSlot = sl.exitAt < 0f || (sl.spentExit && (now - sl.exitAt) < RelicSpentDimSec);
                if (holdsSlot) totalKeep++;
            }
            int shownCap = totalKeep <= maxSlots ? maxSlots : maxSlots - 1;
            _relicOverflowCount = Mathf.Max(0, totalKeep - shownCap);
            _relicOverflowLit = false;

            int assign = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                bool wantPulse = pass == 1;
                for (int i = 0; i < _visRelics.Count; i++)
                {
                    var sl = _visRelics[i];
                    if (sl.isPulse != wantPulse) continue;
                    bool holdsSlot = sl.exitAt < 0f || (sl.spentExit && (now - sl.exitAt) < RelicSpentDimSec);
                    if (!holdsSlot) { sl.targetSlot = -1; continue; }
                    if (assign < shownCap)
                    {
                        sl.targetSlot = assign++;
                        float targetX = sl.targetSlot * BattleLcdLayout.RelicPitch;
                        if (sl.x < 0f || !_relicBooted) sl.x = targetX;
                        else sl.x = Mathf.MoveTowards(sl.x, targetX, RelicSlideSpeed * dt);
                    }
                    else
                    {
                        sl.targetSlot = -1;
                        if (sl.glow > 0f) _relicOverflowLit = true;
                    }
                }
            }
            _relicBooted = true;
        }

        private void DrawRelics()
        {
            if (_visRelics.Count == 0) return;
            float now = Time.unscaledTime;
            int glintTick = Mathf.FloorToInt(now * 24f);
            int maxSlots = RelicSlots;
            int shownSlots = _relicOverflowCount > 0 ? maxSlots - 1 : maxSlots;

            // 先に退出フェード中を描き、アクティブ・左詰め中の秘宝を前面に重ねる
            for (int layer = 0; layer < 2; layer++)
            {
                bool drawActiveLayer = layer == 1;
                for (int i = 0; i < _visRelics.Count; i++)
                {
                    var sl = _visRelics[i];
                    bool isFadingOut = sl.exitAt >= 0f && (!sl.spentExit || (now - sl.exitAt) >= RelicSpentDimSec);
                    if (isFadingOut == drawActiveLayer) continue;
                    if (!isFadingOut && sl.targetSlot < 0) continue;
                    if (sl.x < 0f) continue;

                    float alpha = 1f;
                    float yOff = 0f;
                    if (sl.exitAt >= 0f)
                    {
                        float eAge = now - sl.exitAt;
                        if (sl.spentExit && eAge < RelicSpentDimSec)
                        {
                            alpha = 0.92f;
                            yOff = 0f;
                        }
                        else
                        {
                            float fAge = sl.spentExit ? (eAge - RelicSpentDimSec) : eAge;
                            float u = Mathf.Clamp01(fAge / RelicFadeOutSec);
                            alpha = 1f - u;
                            yOff = u * 4f;
                        }
                    }
                    else
                    {
                        float inAge = now - sl.enterAt;
                        if (inAge >= 0f && inAge < RelicPopInSec)
                        {
                            float u = inAge / RelicPopInSec;
                            float eu = 1f - (1f - u) * (1f - u) * (1f - u);
                            alpha = Mathf.Lerp(0.35f, 1f, eu);
                            yOff = -(1f - eu) * 5f;
                        }
                    }
                    if (alpha <= 0.02f) continue;

                    float flare = 0f;
                    float flAge = now - sl.flareAt;
                    if (flAge >= 0f && flAge < RelicFlareSec && !sl.isSpent)
                        flare = 1f - flAge / RelicFlareSec;

                    int xi = BattleLcdLayout.RelicX + Mathf.RoundToInt(sl.x) + LeftOff;
                    int yi = BattleLcdLayout.RelicY + Mathf.RoundToInt(yOff) + TopOff;

                    // 1) ポップイン / Pulse 発火 / 数増加時の 1px 拡張フラッシュ輪
                    if (flare > 0.05f)
                    {
                        int ex = Mathf.RoundToInt((1f - flare) * 4f);
                        var fc = C(RelicPulseCol);
                        float fa = flare * 0.78f * alpha;
                        _c.Rect(xi - 1 - ex, yi - 1 - ex, 20 + ex * 2, 1, fc, fa, true);
                        _c.Rect(xi - 1 - ex, yi + 18 + ex, 20 + ex * 2, 1, fc, fa, true);
                        _c.Rect(xi - 1 - ex, yi - ex, 1, 18 + ex * 2, fc, fa, true);
                        _c.Rect(xi + 18 + ex, yi - ex, 1, 18 + ex * 2, fc, fa, true);
                    }

                    // 2) 控えめな落影 + 18×18 暗井戸 (明暗どちらの背景でも視認性確保)
                    _c.Rect(xi + 1, yi + 1, 18, 18, C(Edge), 0.62f * alpha, false);
                    _c.Rect(xi, yi, 18, 18, new Col(16, 14, 18), 0.90f * alpha, false);

                    // 3) 16×16 秘宝アイコン本体
                    var icon = Game2DKit.ItemIcon(sl.id);
                    float bright = sl.isSpent ? 0.48f : (sl.isPulse ? 1.12f : (sl.glow > 0f ? 1.06f : 1f));
                    if (icon != null) StampSrcAlpha(icon, xi + 1, yi + 1, 16, 16, bright, alpha);
                    else if (alpha > 0.35f)
                    {
                        string nm = ItemSystem.ItemDatabase.DisplayNameOf(sl.id) ?? sl.id;
                        Txt(nm.Length > 0 ? nm.Substring(0, 1) : "?", xi + 3, yi + 3, Bone, false);
                    }

                    // 4) 18×18 RarityFrame (銅/銀/金/伝説 + 伝説回転光沢)
                    var frame = sl.rarity.HasValue ? Game2DKit.RarityFrame(sl.rarity.Value) : null;
                    if (frame != null)
                    {
                        StampSrcAlpha(frame, xi, yi, 18, 18, sl.isSpent ? 0.58f : (1f + 0.14f * sl.glow), alpha);
                        if (sl.rarity.Value == ItemSystem.ItemRarity.LEGENDARY && !sl.isSpent && alpha > 0.7f)
                        {
                            // 18×18 枠外周を走る控えめな伝説ハイライト光点
                            int per = (glintTick + i * 11) % 68;
                            int gx = per < 18 ? per : per < 35 ? 17 : per < 52 ? 17 - (per - 35) : 0;
                            int gy = per < 18 ? 0 : per < 35 ? per - 17 : per < 52 ? 17 : 17 - (per - 51);
                            _c.Put(xi + gx, yi + gy, new Col(255, 252, 232), 0.85f * alpha, true);
                        }
                    }
                    else
                    {
                        var ec = C(Edge);
                        _c.Rect(xi, yi, 18, 1, ec, alpha, false);
                        _c.Rect(xi, yi + 17, 18, 1, ec, alpha, false);
                        _c.Rect(xi, yi + 1, 1, 16, ec, alpha, false);
                        _c.Rect(xi + 17, yi + 1, 1, 16, ec, alpha, false);
                    }

                    // 5) 発動中の金発光リム + ポップイン瞬間の白金フラッシュ
                    if (sl.glow > 0.02f && !sl.isSpent)
                    {
                        var gc = C(flare > 0.25f ? RelicPulseCol : RelicGlow);
                        float ga = sl.glow * alpha * 0.62f;
                        _c.Rect(xi, yi, 18, 1, gc, ga, true);
                        _c.Rect(xi, yi + 17, 18, 1, gc, ga, true);
                        _c.Rect(xi, yi + 1, 1, 16, gc, ga, true);
                        _c.Rect(xi + 17, yi + 1, 1, 16, gc, ga, true);
                    }
                    if (flare > 0.45f)
                        _c.Rect(xi + 1, yi + 1, 16, 16, new Col(255, 250, 224), (flare - 0.45f) * 0.85f * alpha, true);

                    // 6) State カウント数値 (右下・消費済みや透過退出終盤は非表示)
                    if (!sl.isPulse && !sl.isSpent && sl.count >= 0 && alpha > 0.35f)
                        TxtR(sl.count + (sl.percent ? "%" : ""), xi + 18, yi + 8, Gold2);

                    // 7) ホバー下線
                    if (_hoverRelic == i && !isFadingOut)
                        Rect(xi + 1, yi + 18, 16, 1, Bone);
                }
            }

            if (_relicOverflowCount > 0)
            {
                var or = RelicRect(shownSlots);
                Txt("+" + _relicOverflowCount, or.x, or.y + 3, _relicOverflowLit ? Chg : DimC);
            }
        }

        /// <summary>KitSrc (上の行から) を w×h へアルファ付きで打つ (2.A 秘宝列のフェード・RarityFrame 合成用)。</summary>
        private void StampSrcAlpha(KitSrc s, int x, int y, int w, int h, float k, float alpha)
        {
            if (alpha <= 0.01f) return;
            for (int j = 0; j < h; j++)
            {
                int sy = (j * s.h / h) * s.w;
                for (int i = 0; i < w; i++)
                {
                    var c = s.px[sy + (i * s.w / w)];
                    if (c.a < 16) continue;
                    float fa = (c.a / 255f) * alpha;
                    if (fa >= 0.99f) Px(x + i, y + j, ScaleRgb(c, k));
                    else _c.Put(x + i, y + j, C(ScaleRgb(c, k)), fa, false);
                }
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
