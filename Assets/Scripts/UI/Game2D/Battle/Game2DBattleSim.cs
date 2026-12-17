using System.Collections.Generic;
using CombatSystem;
using GameLoop;
using UnityEngine;

namespace UI.Game2D.Battle
{
    /// <summary>
    /// 戦闘の流れ (<b>仮置き</b>・2026-10-31 に実戦闘へ接続)。 <see cref="CombatManager"/> の「人が操作するターン」
    /// (<see cref="CombatManager.BeginInteractiveTurn"/>) を進め、 <see cref="Game2DBattleFx"/> の演出と <see cref="Game2DBattleLcd"/> (液晶の中の戦闘の画面) をつなぐ。
    /// 1 ターン: 敵の攻撃が予告される → 自分のダイスが出る → (充電を払って振り直す) → 配線 → [GO!] → 自分の攻撃 → 敵の攻撃 → 次のターン。
    /// HP・出目・配線・ダメージはすべて本物で、 この部品は値を作らない (見せる順番と間だけを持つ)。
    /// 操作: [GO! / NEXT] ボタンか Space / 出目のクリックか 1〜9 / [REROLL] ボタンか E / Q = おまかせ。
    /// 端子の山札 (ADR-0014): 出目ごとの挿し先 (<see cref="slot"/>) と、 〈影写し〉〈火葬の剣〉〈有効活用〉の対象 (<see cref="target"/>) を持ち、
    /// 決定で AnswerWiringSlots へ渡す。 出目の個数に上限は置かない (振った個数だけ並べる)。
    /// BOT がランを動かしている間 (<see cref="GameHooks.BotDriving"/>) は手を出さない。
    /// </summary>
    public class Game2DBattleSim : MonoBehaviour
    {
        public Game2DBattleFx fx;

        public enum P { ERoll, Await, PRoll, Wire, Support, PAttack, Dot, EAttack, Won, Lost }
        public static bool Active { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { Active = false; }

        private static ItemSystem.PassiveSkills.CombatContext Ctx => ItemSystem.PassiveSkills.PassiveSkillManager.Instance?.Context;
        private ItemSystem.PassiveSkills.CombatContext _battleCtx;
        private ItemSystem.PassiveSkills.CombatContext LiveCtx => Ctx ?? _battleCtx;

        private enum SupNext { None, BeginTurn, StartPRoll, WeaponOrAfter, AfterEnemy, TurnStartFinish, VescaTurnStartTransition }
        private SupNext _supNext;
        private int _supPlayedIdx;
        private int _pendingTsSupStart, _pendingTsSupCount;
        private int _pendingVescaPostSwapStart, _pendingVescaPostSwapCount;
        private bool _pendingVescaPostTurnStartFx;
        private EnemyData _displayedEnemy;
        private bool _hasEnemyAtDecision;
        private int _enemyAtDecision;
        private bool _turnCaptureActive, _atkHitSupFired, _powderPouchSupFired;
        private int _wiredRelicSupEnd, _atkHitSupEnd, _preTurnEndSupEnd;
        private int _postWeaponSupStart, _postWeaponSupCount;
        private int _turnEndSupStart, _turnEndSupCount, _turnEndSupHp;
        private int _queuedWeaponDealt;

        /// <summary>解決・援護・被弾・登場の演出再生中か（敵パネル・ツールチップの先行ジャンプ抑止に使用）。</summary>
        public bool Animating => phase == P.Support || phase == P.PAttack || phase == P.Dot || phase == P.EAttack || (fx != null && fx.IsIntro);
        /// <summary>現在画面に表示中の敵データ（演出・形態移行完了前の先行切替を防ぐ）。</summary>
        public EnemyData DisplayedEnemy => _displayedEnemy ?? CombatManager.Instance?.CurrentEnemy ?? GameManager.Instance?.CurrentEnemy;
        /// <summary>現在画面に表示中の敵 HP（演出中は fx 側の着弾同期値、それ以外は本体値）。</summary>
        public int DisplayedEnemyHp => fx != null && (Animating || phase == P.ERoll) ? fx.EnemyHp : (CombatManager.Instance != null ? CombatManager.Instance.EnemyHP : (fx != null ? fx.EnemyHp : 0));
        /// <summary>現在画面に表示中の敵最大 HP（演出中は fx 側のスナップショット値、それ以外は本体値）。</summary>
        public int DisplayedEnemyMaxHp => fx != null && (Animating || phase == P.ERoll) ? Mathf.Max(1, fx.EnemyMax) : Mathf.Max(1, CombatManager.Instance != null ? CombatManager.Instance.EnemyMaxHP : (fx != null ? fx.EnemyMax : 1));

        public P phase = P.ERoll;
        public float t;
        /// <summary>自分の出目 (振った個数だけ・添字 = ダイス番号)。 個数が変わると判断の写しで作り直す (<see cref="EnsureDice"/>)。</summary>
        public int[] pd = { 1, 1, 1 };
        /// <summary>敵の出目 (先頭 3 個)。 敵は 1 個しか引かない敵が多いので <see cref="enemyDiceCount"/> まで描く。</summary>
        public readonly int[] ed = { 1, 1, 1 };
        public int enemyDiceCount = 3;
        /// <summary>自分の出目の個数。</summary>
        public int DiceCount => pd.Length;
        public int turn = 1, playerHp, playerMax = 1, charge, eatk, lastTaken, stage, nextStageIn = -1;
        /// <summary>このターンの敵の防御と、 次の構えまでのターン (0 = このターンは構え / −1 = 構えない)。</summary>
        public int edef, guardIn = -1;
        /// <summary>次の大技までのターン (0 = このターンが大技 / −1 = 大技を持たない)。</summary>
        public int heavyIn = -1;
        /// <summary>ボスのダウン (2026-11-13・予告 MutualTurnTelegraph の写し): このターンはダウン / 後に続くダウンのターン数 /
        /// 次の目盛りの HP (−1 = 無し) / 目盛り (最大 HP の割合・null = ダウンしない敵) / 割った目盛りの数。</summary>
        public bool down; public int downPending, downNotchHp = -1, downBroken; public float[] downNotches;
        /// <summary>[2026-11-26] 混乱ゲージ: 今の値 / 満タン (0 = ゲージなし)。 / このボスはダウンを持つ (ゲージか旧い目盛り)。</summary>
        public int downGauge, downGaugeMax;
        public bool HasDown => downGaugeMax > 0 || downNotches != null;
        /// <summary>敵の残シールド・戦闘中最大シールド・吸収ダメージ反射率 (0 / 1.0 / 2.0)。 予告 MutualTurnTelegraph の写し。</summary>
        public int enemyShield, enemyShieldMax;
        public float enemyShieldReflectRate;

        /// <summary>敵への見込み削れ (cut) に対し、シールド吸収分と超過 HP 削れ分を計算する。</summary>
        public void SplitEnemyCut(int cut, out int shieldCut, out int hpCut)
        {
            cut = Mathf.Max(0, cut);
            int sh = Mathf.Max(0, enemyShield);
            shieldCut = Mathf.Min(sh, cut);
            hpCut = Mathf.Max(0, cut - shieldCut);
        }

        private void SyncEnemyShield(int shield, float reflectRate)
        {
            enemyShield = Mathf.Max(0, shield);
            if (enemyShield <= 0)
            {
                enemyShieldMax = 0;
                enemyShieldReflectRate = 0f;
            }
            else
            {
                enemyShieldMax = Mathf.Max(enemyShieldMax, enemyShield);
                enemyShieldReflectRate = Mathf.Max(0f, reflectRate);
            }
        }
        /// <summary>このターンのダウンは弱い (ひびで割れた・被ダメ ×1.5 なし) / 次のダウンは弱い / 目盛りごとのひびの入ったターン (−1 = なし) /
        /// 一番上のひびがひとりでに割れるターン (−1 = なし)・予告の写し (2026-11-14)。</summary>
        public bool downWeak, downNextWeak; public int[] downCracks; public int crackBreakTurn = -1;
        /// <summary>次のターンに来るダウンの種類 / 今割ったら次のターンのダウンの種類 (CombatSystem.DownKind の値・−1 = 無し・2026-11-26)。</summary>
        public int downNextKind = -1, downBreakNowKind = -1;
        /// <summary>このターンは大技のチャージで、 敵は攻撃しない (予告 MutualTurnTelegraph.enemyCharging の写し・2026-11-14)。</summary>
        public bool charging;
        /// <summary>灰燼の王の〈業火〉のターンの烈炎の分 (軽減無視・予告 MutualTurnTelegraph.heavyBurst の写し・2026-11-14)。 0 = 無し。</summary>
        public int burst;
        /// <summary>ヴェスカの天与 (2026-11-15・予告 MutualTurnTelegraph.tenyoGift の写し・TenyoHeavy.Gift の番号・0 = 無し)。 チャージのターンと大技のターンに、 どれが来るか。</summary>
        public int tenyo;
        public int version;
        public bool rolled;                  // 今のターンのダイスが出ているか (合計の表示に使う)
        /// <summary>振り直しの判断で止まっているか / 残り無料回数 / 賭場の賽所持。</summary>
        public bool canReroll; public int rerollCost; public int rerollsLeft; public bool gambleDie;
        /// <summary>武器の素の攻撃力 (本物)。</summary>
        public int baseAtk;

        private int[] _shownDice;            // 振り直しの判断の時に見せていた出目 (配線の判断で変わったかを見る)
        private int _hpBefore, _enemyBefore, _enemyMaxBefore, _combatSerial, _seenSerial = -1;
        private bool _eHit;
        private TurnResult _tr;
        /// <summary>1 ターンの攻撃演出キュー: コンボ非発動時は本体連撃・【再起動】を各 1 回に集約し、コンボ発動時は各撃のトレースを保持して青帯展開維持で連続再生する。</summary>
        private struct QueuedStrike
        {
            public int dmg, hpDrop, hitMultPct;
            public bool crit, isHologram, useCombo;
            public float delayAfterIdle;
            public (int dmg, bool crit)[] subHits;
            public AttackComboTrace trace;
        }
        private readonly Queue<QueuedStrike> _hitQ = new Queue<QueuedStrike>();
        private readonly BattleComboDock _combo = new BattleComboDock();
        private QueuedStrike _pendingNonCombo;
        private bool _hasPendingNonCombo;
        private float _idleGapT;

        /// <summary>完全版コンボ演出ドック (Game2DBattleLcd が描画・HP チップ減衰・入力ガードに参照)。</summary>
        public BattleComboDock ComboDock => _combo;
        // 毒・出血のダメージ (CombatManager.OnDotDamage)。 この画面が呼んだ処理の間だけ数える
        private bool _countDots; private int _poisonSeen, _bleedSeen;
        private int _poisonShown, _bleedPending, _mistPending;      // ターン頭に見せた毒 / 攻撃の後に見せる出血 / 敵の攻撃の前に見せる毒 (〈廃庭の霧吹き〉)

        public int Stage => stage;

        /// <summary>敵の周りに出す印 (2026-11-11): 頭上 = 攻撃の予告 (大技のターンは交差した剣)・右下 = デバフ (毒・出血)・左下 = バフ (構え)。
        /// 予告は敵の出目が見えてから出す (振る前は数字が無い)。</summary>
        private Game2DBattleFx.Marks Marks()
        {
            var m = new Game2DBattleFx.Marks();
            bool known = phase != P.ERoll && phase != P.Won && phase != P.Lost;
            if (known && !down && !charging) { m.intent = heavyIn == 0 ? 2 : 1; m.atk = eatk; m.guard = guardIn == 0; }   // ダウンとチャージのターンは攻撃の予告を出さない (印は絵が要る・仮置きは右の枠の文字)
            else if (known && charging) m.guard = guardIn == 0;
            var ctx = LiveCtx;
            if (ctx != null) { m.poison = ctx.EnemyPoison; m.bleed = ctx.enemyBleedStacks; }
            m.notches = downNotches; m.notchBroken = downBroken; m.cracks = downCracks;      // 敵の HP の棒の目盛り (液晶の中・2026-11-15)
            return m;
        }
        public int NextStageIn => nextStageIn;
        public int EnemyDiceSum { get { int s = 0; for (int i = 0; i < enemyDiceCount && i < ed.Length; i++) s += ed[i]; return s; } }

        public struct Wired { public int atk, aDice, blk, chg; }
        /// <summary>端子の見込み (解決後は結果) の値。 攻撃の種類に 1 個も挿さないターンは攻撃しないので 0。</summary>
        public Wired GetWired()
        {
            var o = ActivePreview;
            if (o == null) return new Wired();
            return new Wired { atk = o.attackDice > 0 ? baseAtk + o.attackAdd : 0, aDice = o.attackAdd, blk = o.blockAdd, chg = o.chargeAdd };
        }

        private void Touch() { version++; }

        /// <summary>液晶の中に描く新しい戦闘の画面 (<see cref="Game2DBattleLcd"/>・2026-11-16) を同じ GameObject に付ける (シーンには保存しない)。</summary>
        private void Awake()
        {
            if (GetComponent<Game2DBattleLcd>() == null) gameObject.AddComponent<Game2DBattleLcd>();
            if (GetComponent<Game2DParryOverlay>() == null) gameObject.AddComponent<Game2DParryOverlay>();
        }

        private bool _skipEnemyAnimAfterParry;

        /// <summary>[2026-11-26] 致死パリィオーバーレイが AnswerLethalParry を返した後に呼ばれる。</summary>
        public void OnLethalParryResolved(CombatManager cm, bool skipEnemyAnim = false)
        {
            _skipEnemyAnimAfterParry = skipEnemyAnim;
            if (Ctx != null) _battleCtx = Ctx;
            if (cm != null && !cm.IsAwaitingDecision) Resolve(cm);
            Touch();
        }

        private CombatManager _subscribedCm;
        private bool _dotSubscribed, _cueSubscribed, _relicSubscribed;
        private int _lastButtonFrame = -1;

        private void Subscribe()
        {
            var cm = CombatManager.Instance;
            if (cm != null && _subscribedCm != cm)
            {
                if (_subscribedCm != null) _subscribedCm.OnCombatStart -= OnCombatStart;
                cm.OnCombatStart += OnCombatStart;
                _subscribedCm = cm;
            }
            if (!_dotSubscribed)
            {
                CombatManager.OnDotDamage += OnDot;
                _dotSubscribed = true;
            }
            if (!_cueSubscribed)
            {
                CombatManager.OnCue += OnCombatCue;
                _cueSubscribed = true;
            }
            if (!_relicSubscribed)
            {
                ItemSystem.PassiveSkills.RelicFireProbe.OnRelicFired += OnRelicFired;
                _relicSubscribed = true;
            }
        }

        private void Unsubscribe()
        {
            if (_subscribedCm != null)
            {
                _subscribedCm.OnCombatStart -= OnCombatStart;
                _subscribedCm = null;
            }
            if (_dotSubscribed)
            {
                CombatManager.OnDotDamage -= OnDot;
                _dotSubscribed = false;
            }
            if (_cueSubscribed)
            {
                CombatManager.OnCue -= OnCombatCue;
                _cueSubscribed = false;
            }
            if (_relicSubscribed)
            {
                ItemSystem.PassiveSkills.RelicFireProbe.OnRelicFired -= OnRelicFired;
                _relicSubscribed = false;
            }
        }

        private bool _rinkaiBurstCaptured, _rinkaiSuperCaptured, _roleFiredCaptured;

        private void BeginTurnCapture()
        {
            if (Ctx != null) _battleCtx = Ctx;
            if (_turnCaptureActive) return;
            _turnCaptureActive = true;
            _skipEnemyAnimAfterParry = false;
            _rinkaiBurstCaptured = false;
            _rinkaiSuperCaptured = false;
            _roleFiredCaptured = false;
            LastStand.ClearLastTriggered();
            _atkHitSupFired = false;
            _powderPouchSupFired = false;
            _wiredRelicSupEnd = _supPlayedIdx;
            _atkHitSupEnd = _supPlayedIdx;
            _preTurnEndSupEnd = -1;
        }

        private void OnCombatCue(CombatManager.CombatCue cue, string _)
        {
            if (cue == CombatManager.CombatCue.RinkaiBurst || cue == CombatManager.CombatCue.RinkaiSuperBurst)
            {
                if (Application.isBatchMode || GameHooks.BotDriving) return;
                bool isSuper = cue == CombatManager.CombatCue.RinkaiSuperBurst;
                if (_turnCaptureActive)
                {
                    _rinkaiBurstCaptured = true;
                    if (isSuper) _rinkaiSuperCaptured = true;
                }
                else
                {
                    PlayRinkaiBurstSfx(isSuper, 0f);
                }
                return;
            }
            if (cue == CombatManager.CombatCue.Role)
            {
                if (_turnCaptureActive) _roleFiredCaptured = true;
                return;
            }
            if (!_turnCaptureActive || cue != CombatManager.CombatCue.TerminalFired) return;
            var shots = LiveCtx?.supportShots;
            if (shots != null) _preTurnEndSupEnd = shots.Count;
        }

        private static void PlayRinkaiBurstSfx(bool isSuper, float delaySec)
        {
            if (Application.isBatchMode || GameHooks.BotDriving) return;
            if (isSuper)
            {
                if (delaySec > 0f) Game2DSfx.PlayDelayedOrFallback("rinkai_super_burst", "sup_cannon_boom", delaySec, 0.95f, 1.0f, -1f, 0.82f);
                else Game2DSfx.PlayOrFallback("rinkai_super_burst", "sup_cannon_boom", 0.95f, 1.0f, -1f, 0.82f);
            }
            else
            {
                if (delaySec > 0f) Game2DSfx.PlayDelayedOrFallback("rinkai_burst", "sup_cannon_boom", delaySec, 0.82f, 1.0f, -1f, 1.08f);
                else Game2DSfx.PlayOrFallback("rinkai_burst", "sup_cannon_boom", 0.82f, 1.0f, -1f, 1.08f);
            }
        }

        private void FlushCapturedRinkaiSfx(float delaySec)
        {
            if (!_rinkaiBurstCaptured) return;
            bool isSuper = _rinkaiSuperCaptured;
            _rinkaiBurstCaptured = false;
            _rinkaiSuperCaptured = false;
            PlayRinkaiBurstSfx(isSuper, delaySec);
        }

        private void OnRelicFired(string id)
        {
            if (!_turnCaptureActive || string.IsNullOrEmpty(id)) return;
            var shots = LiveCtx?.supportShots;
            int cnt = shots != null ? shots.Count : _supPlayedIdx;
            if (id == ItemIds.SupportHipQuiver || id == ItemIds.SupportIronBall
                || id == ItemIds.SupportTwinMortar || id == ItemIds.SupportFlashPan)
            {
                _atkHitSupFired = true;
                _atkHitSupEnd = Mathf.Max(_atkHitSupEnd, cnt);
            }
            else if (id == ItemIds.SupportPowderPouch)
            {
                _powderPouchSupFired = true;
                if (!_atkHitSupFired) _wiredRelicSupEnd = Mathf.Max(_wiredRelicSupEnd, cnt);
            }
            else if (!_atkHitSupFired && (id == ItemIds.SupportMetronome || id == ItemIds.SupportWatchBow
                  || id == ItemIds.SupportSignalTag || id == ItemIds.SupportBandolier || id == ItemIds.SupportHammerBuckle))
            {
                _wiredRelicSupEnd = Mathf.Max(_wiredRelicSupEnd, cnt);
            }
        }

        private static int SumSupportHp(IReadOnlyList<SupportShotRecord> shots, int start, int count)
        {
            if (shots == null || count <= 0 || start < 0 || start >= shots.Count) return 0;
            int end = Mathf.Min(shots.Count, start + count), sum = 0;
            for (int i = start; i < end; i++) sum += Mathf.Max(0, shots[i].hpDealt);
            return sum;
        }

        private void ResetSupportTurnState()
        {
            _supNext = SupNext.None;
            _pendingTsSupStart = _pendingTsSupCount = 0;
            _pendingVescaPostSwapStart = _pendingVescaPostSwapCount = 0;
            _pendingVescaPostTurnStartFx = false;
            _hasEnemyAtDecision = false; _enemyAtDecision = 0;
            _turnCaptureActive = _atkHitSupFired = _powderPouchSupFired = false;
            _rinkaiBurstCaptured = _rinkaiSuperCaptured = false;
            _wiredRelicSupEnd = _atkHitSupEnd = 0; _preTurnEndSupEnd = -1;
            _postWeaponSupStart = _postWeaponSupCount = 0;
            _turnEndSupStart = _turnEndSupCount = _turnEndSupHp = 0;
            _queuedWeaponDealt = 0;
        }

        private void OnEnable()
        {
            Subscribe();
        }

        private void OnDisable()
        {
            Unsubscribe();
            ClearDragHover();
            _combo.Clear(); _hitQ.Clear(); _hasPendingNonCombo = false; _idleGapT = 0f;
            ResetSupportTurnState(); _battleCtx = null; _supPlayedIdx = 0; _displayedEnemy = null;
            if (fx != null) fx.ClearComboState();
            _lastButtonFrame = -1;
            Active = false; GameManager.CombatInputByScreen = false;
        }

        private void OnDestroy()
        {
            Unsubscribe();
        }

        private void OnCombatStart(string _) { _combatSerial++; }

        private void OnDot(CombatManager.DotKind kind, int dmg)
        {
            if (!_countDots) return;
            if (kind == CombatManager.DotKind.Poison) _poisonSeen += dmg; else _bleedSeen += dmg;
        }

        /// <summary>この画面が戦闘を受け持つ場面か。</summary>
        private static bool Wanted(GameManager gm)
        {
            if (gm == null || GameHooks.BotDriving || Application.isBatchMode) return false;
            var ph = gm.CurrentPhase;
            return ph == GameManager.GamePhase.Combat || ph == GameManager.GamePhase.BattleResult;
        }

        private void Update()
        {
            Subscribe();
            var gm = GameManager.Instance; var cm = CombatManager.Instance;
            bool want = fx != null && cm != null && Wanted(gm);
            GameManager.CombatInputByScreen = want && gm.CurrentPhase == GameManager.GamePhase.Combat;
            // 決着の演出 (攻撃・撃破) を流している間は、 GameManager の Space で結果を確定させない (NEXT / END が出てから)
            GameManager.BattleResultHeldByScreen = want && Active && phase != P.Won && phase != P.Lost;
            if (!want)
            {
                // 敗北血痕死亡から Game2DRunEndView へのハンドオフ中は、モーダルが画面を覆うまで fx.Show(false) を 1 フレーム待って戦闘/地図のチラ見えを防ぐ
                if (Active && gm != null && gm.CurrentPhase == GameManager.GamePhase.GameOver && !Game2DModal.Active && fx != null && fx.LethalDeathCompleted)
                    return;
                if (Active) { Active = false; _combo.Clear(); _hitQ.Clear(); _hasPendingNonCombo = false; _idleGapT = 0f; ResetSupportTurnState(); _battleCtx = null; _supPlayedIdx = 0; _displayedEnemy = null; fx.ClearComboState(); fx.SimDriven = false; if (Game2DBattleFx.Showing) fx.Show(false); fx.ReleaseSheets(); FxSheet.UnloadAfterBattle(); }      // 戦闘の画面を離れた: 層の一覧に無い絵 (保険・QA の口で読んだ物) を捨てる (層の絵は層を出るまで持つ・FxLayerPreload)
                return;
            }
            if (!Active)
            {
                Active = true; fx.SimDriven = true; _seenSerial = _combatSerial;
                fx.Show(true); EnterFight(cm);
            }
            else if (_seenSerial != _combatSerial && gm.CurrentPhase == GameManager.GamePhase.Combat)
            {
                // 続けて次の戦闘が始まった (激戦の 2 戦目・イベントの戦闘など)
                _seenSerial = _combatSerial; fx.NextEnemy(); EnterFight(cm);
            }
            fx.marks = Marks();
            if (fx.IsIntro) { t = 0; return; }      // 切り替わり・出現の演出が終わるまで、 ターンを始めない
            // 画面の外で戦闘が閉じた (逃走・強制決着など): 判断待ちのまま残らないよう、 決着の表示へ (開幕援護がまだ残っている間は先に流す)
            if (!cm.IsCombatActive && !cm.IsAwaitingDecision && (phase == P.ERoll || phase == P.PRoll || phase == P.Wire || (phase == P.Support && _supNext == SupNext.StartPRoll))
                && !(phase == P.ERoll && LiveCtx?.supportShots != null && _supPlayedIdx < LiveCtx.supportShots.Count))
            {
                if (cm.LastInteractiveResult.HasValue) _tr = cm.LastInteractiveResult.Value; else _tr.playerHPAfter = gm.Run != null ? gm.Run.playerHP : 0;
                EndFight(cm);
            }
            Keys();
            float dt = Mathf.Min(0.05f, Time.unscaledDeltaTime); t += dt;
            switch (phase)
            {
                case P.ERoll:
                {
                    var openShots = LiveCtx?.supportShots;
                    if (openShots != null && _supPlayedIdx < openShots.Count)
                    {
                        int st = _supPlayedIdx, cnt = openShots.Count - _supPlayedIdx;
                        _supPlayedIdx = openShots.Count;
                        _supNext = SupNext.BeginTurn;
                        phase = P.Support; t = 0;
                        fx.PlaySupportVolley(openShots, st, cnt);
                        Touch();
                        break;
                    }
                    if (cm.IsCombatActive && gm.CurrentPhase == GameManager.GamePhase.Combat) BeginTurn(cm);
                    break;
                }
                case P.PRoll:
                {
                    // 鋭角 3D 立方体ロール (BattleDiceCube3D・2026-12-12 統一待機帯＋大役リーチコマ回転タメ)。値は最初から本当の出目を持つ
                    var real = cm.PendingDecision?.playerDice;
                    if (real != null) EnsureDice(real.Length);
                    for (int i = 0; i < pd.Length; i++) pd[i] = real != null && i < real.Length ? real[i] : 0;
                    SyncRoll(cm);
                    if (t >= RollTotalDur) { SyncDecision(cm, false); phase = P.Wire; rolled = true; t = 0; TutorialOnWire(); }
                    Touch(); break;
                }
                case P.Support:
                {
                    if (t > 0.04f && (fx.IsIdle || fx.IsWon))
                    {
                        if ((_supNext == SupNext.StartPRoll || _supNext == SupNext.TurnStartFinish || _supNext == SupNext.VescaTurnStartTransition) && _pendingTsSupCount > 0)
                        {
                            var tsShots = LiveCtx?.supportShots;
                            int st = _pendingTsSupStart, cnt = _pendingTsSupCount;
                            _pendingTsSupCount = 0;
                            if (tsShots != null && cnt > 0 && fx.EnemyHp > 0)
                            {
                                t = 0;
                                fx.PlaySupportVolley(tsShots, st, cnt);
                                Touch();
                                break;
                            }
                        }
                        var next = _supNext;
                        _supNext = SupNext.None;
                        switch (next)
                        {
                            case SupNext.BeginTurn:
                                if (!cm.IsCombatActive)
                                {
                                    if (cm.LastInteractiveResult.HasValue) _tr = cm.LastInteractiveResult.Value;
                                    else _tr.playerHPAfter = gm.Run != null ? gm.Run.playerHP : playerHp;
                                    EndFight(cm);
                                }
                                else { phase = P.ERoll; t = 0; }
                                Touch();
                                break;
                            case SupNext.VescaTurnStartTransition:
                            {
                                bool moved = VescaStageMoved(cm);
                                _displayedEnemy = cm.CurrentEnemy;
                                if (_pendingVescaPostSwapCount > 0 && cm.IsCombatActive)
                                {
                                    int newMax = Mathf.Max(1, cm.EnemyMaxHP);
                                    int postHp = SumSupportHp(LiveCtx?.supportShots, _pendingVescaPostSwapStart, _pendingVescaPostSwapCount);
                                    fx.SetEnemyHp(Mathf.Clamp(cm.EnemyHP + postHp, 1, newMax), newMax);
                                    _pendingTsSupStart = _pendingVescaPostSwapStart;
                                    _pendingTsSupCount = _pendingVescaPostSwapCount;
                                    _pendingVescaPostSwapCount = 0;
                                }
                                else
                                {
                                    _pendingVescaPostSwapCount = 0;
                                    if (!moved && cm.IsCombatActive) fx.SetEnemyHp(cm.EnemyHP, cm.EnemyMaxHP);
                                }
                                if (!cm.IsCombatActive)
                                {
                                    if (moved) { _supNext = SupNext.TurnStartFinish; phase = P.Support; t = 0; }
                                    else FinishTurnEnd(cm);
                                }
                                else if (moved || _pendingTsSupCount > 0)
                                {
                                    _supNext = SupNext.StartPRoll;
                                    phase = P.Support; t = 0;
                                }
                                else
                                {
                                    if (_pendingVescaPostTurnStartFx) { _pendingVescaPostTurnStartFx = false; TurnStartFx(cm, 0); }
                                    Game2DSfx.DiceRoll(4, 0.45f, 0.55f);
                                    StartPlayerRoll(cm);
                                }
                                Touch();
                                break;
                            }
                            case SupNext.TurnStartFinish:
                                FinishTurnEnd(cm);
                                break;
                            case SupNext.StartPRoll:
                                if (_pendingVescaPostTurnStartFx)
                                {
                                    _pendingVescaPostTurnStartFx = false;
                                    TurnStartFx(cm, 0);
                                }
                                Game2DSfx.DiceRoll(4, 0.45f, 0.55f);
                                StartPlayerRoll(cm);
                                Touch();
                                break;
                            case SupNext.WeaponOrAfter:
                                StartWeaponOrAfter(cm);
                                break;
                            case SupNext.AfterEnemy:
                                FinishTurnEnd(cm);
                                break;
                            default:
                                AfterPlayerAttack(cm);
                                break;
                        }
                    }
                    break;
                }
                case P.PAttack:
                {
                    if (_combo.Active)
                    {
                        HandleComboSkipInput();
                        _combo.Tick(dt, fx);
                        fx.ComboUiActive = _combo.Active;
                        fx.ComboHoldDeath = _combo.HoldsEnemyDeath;
                        if (_combo.IsHoldingOpen)
                        {
                            if (fx.EnemyHp <= 0 || _hitQ.Count == 0)
                            {
                                _hitQ.Clear();
                                _combo.FinishReturn();
                                fx.ComboUiActive = _combo.Active;
                                fx.ComboHoldDeath = _combo.HoldsEnemyDeath;
                                break;
                            }
                            if (fx.IsIdle)
                            {
                                var peek = _hitQ.Peek();
                                _idleGapT += dt;
                                if (_idleGapT >= peek.delayAfterIdle || _combo.SkippedToEnd)
                                {
                                    var nx = _hitQ.Dequeue();
                                    _idleGapT = 0f;
                                    if (nx.useCombo) LaunchStrike(nx, isContinuation: true);
                                    else
                                    {
                                        _pendingNonCombo = nx;
                                        _hasPendingNonCombo = true;
                                        _combo.FinishReturn();
                                        fx.ComboUiActive = _combo.Active;
                                        fx.ComboHoldDeath = _combo.HoldsEnemyDeath;
                                    }
                                }
                            }
                            break;
                        }
                        if (_combo.Active) break;
                    }
                    fx.ComboUiActive = false;
                    fx.ComboHoldDeath = false;
                    if (fx.EnemyHp <= 0) { _hitQ.Clear(); _hasPendingNonCombo = false; }
                    if (_hasPendingNonCombo)
                    {
                        if (fx.IsIdle)
                        {
                            var nx = _pendingNonCombo;
                            _hasPendingNonCombo = false;
                            LaunchStrike(nx, isContinuation: false);
                        }
                        break;
                    }
                    if ((t > 0.05f || _combo.SkippedToEnd) && fx.IsIdle && _hitQ.Count > 0)
                    {
                        var peek = _hitQ.Peek();
                        _idleGapT += dt;
                        if (_idleGapT >= peek.delayAfterIdle || _combo.SkippedToEnd)
                        {
                            var nx = _hitQ.Dequeue();
                            _idleGapT = 0f;
                            LaunchStrike(nx, isContinuation: false);
                        }
                        break;
                    }
                    _idleGapT = 0f;
                    if ((t > 0.05f || _combo.SkippedToEnd) && (fx.IsIdle || fx.IsWon))
                    {
                        _hitQ.Clear();
                        _combo.Clear();
                        AfterPlayerAttack(cm);
                    }
                    break;
                }
                case P.Dot:
                    if (t > 0.05f && (fx.IsIdle || fx.IsWon)) AfterPlayerAttack(cm);
                    break;
                case P.EAttack:
                    if (!_eHit && fx.EnemyHitLanded)
                    {
                        _eHit = true;
                        // 致死着弾フレーム: パリィ外の蘇生/ラストスタンド、または真の死亡を暗転拡大液体 HP バーで再生
                        if (TryStartLethalOutcomeAtImpact(cm, fromFlame: false)) break;
                        playerHp = _tr.playerHPAfter + _flameHp;
                        Touch();
                    }
                    if (_flameShown && _flameHp > 0 && t >= Game2DBattleFx.FlameHitSec)
                    {
                        _flameHp = 0;
                        if (TryStartLethalOutcomeAtImpact(cm, fromFlame: true)) break;
                        playerHp = _tr.playerHPAfter;
                        Touch();
                    }
                    if (t > 0.1f && fx.IsIdle && !_flameShown && cm.IsCombatActive && BossFx.KindOf(cm.CurrentEnemy?.id) == BossFx.Kind.Judge)
                    {
                        // 審判官〈審判の炎〉(毎ターン末・#354): 敵の攻撃の後に流し、 終わるまで次のターンへ進まない。 炎の数字と HP の減りは炎の当たる拍子
                        _flameShown = true; fx.JudgeFlame(_flameHp); t = 0; break;
                    }
                    if (t > 0.1f && fx.IsIdle)
                    {
                        playerHp = _tr.playerHPAfter;
                        if (_turnEndSupCount > 0)
                        {
                            int st = _turnEndSupStart, cnt = _turnEndSupCount;
                            _turnEndSupCount = 0; _turnEndSupHp = 0;
                            var shots = LiveCtx?.supportShots;
                            if (shots != null && fx.EnemyHp > 0)
                            {
                                _supNext = SupNext.AfterEnemy;
                                phase = P.Support; t = 0;
                                fx.PlaySupportVolley(shots, st, cnt);
                                Touch();
                                break;
                            }
                        }
                        FinishTurnEnd(cm);
                    }
                    break;
                case P.Won:
                    // 撃破溶融 (1.0s) + 短い勝利余韻 (0.3s) の後、自動で吊り下げ報酬ボードへ移行 (クリック/Spaceで即スキップ可)
                    if (t >= 1.30f && !GameHooks.BotDriving && gm.CurrentPhase == GameManager.GamePhase.BattleResult)
                    {
                        gm.ConfirmBattleResult();
                    }
                    break;
            }
        }

        private void EnterFight(CombatManager cm)
        {
            phase = P.ERoll; t = 0; rolled = false;
            _combo.Clear(); _hitQ.Clear(); _hasPendingNonCombo = false; _idleGapT = 0f; fx.ClearComboState(); fx.ClearRoleFx();
            ResetSupportTurnState();
            _battleCtx = Ctx;
            _supPlayedIdx = 0;
            _poisonShown = _bleedPending = _mistPending = 0; _countDots = false;
            playerHp = cm.PlayerHP; playerMax = Mathf.Max(1, cm.PlayerMaxHP); baseAtk = cm.PlayerAttackPower;
            var openShots = _battleCtx?.supportShots;
            int openHp = openShots != null ? SumSupportHp(openShots, 0, openShots.Count) : 0;
            int initEnemyHp = openHp > 0 ? Mathf.Clamp(cm.EnemyHP + openHp, 1, Mathf.Max(1, cm.EnemyMaxHP)) : cm.EnemyHP;
            fx.SetEnemyHp(initEnemyHp, cm.EnemyMaxHP);
            fx.SetEnemyArt(cm.CurrentEnemy?.id);
            fx.StartBossTitleIntro(cm.CurrentEnemy?.id);
            var gm = GameManager.Instance;
            if (gm != null && !gm.IsNonTileCombat)
                fx.StartEncounterCardIntro(gm.CurrentEncounterTileTitle, cm.CurrentEnemy?.id);
            _displayedEnemy = cm.CurrentEnemy;
            fx.SetBackdrop(BattleBackdrops.NameForCurrent(cm.CurrentEnemy?.id));      // 層とボスの背景 (見せる層の番号 currentFloor で引く・2026-11-16)
            fx.WeaponIndex = WeaponIndexOf(GameManager.Instance?.Run?.equippedWeaponId);
            fx.WeaponSheetFamily = FxLayerPreload.WeaponFamilyOf(GameManager.Instance?.Run?.equippedWeaponId);      // 絵は層の頭で読んである (FxLayerPreload・戦闘の入りには読まない)
            _chevPhase = -1; _blazeStacks = 0; _flameShown = false; _vescaStage = BossIds.VescaStageOf(cm.CurrentEnemy?.id);
            SyncEnemyShield(0, 0f);
            for (int i = 0; i < slot.Length; i++) slot[i] = -1;
            board.Clear(); target = new int[0]; preview = null; lastOutcome = null; focusSlot = -1;
            ClearDragHover();
            Touch();
            // 手引き (issue #86): 「戦闘の形式」は初回戦闘の直前・「層とボス」は層の底のボスに着いた時
            Game2DTutorial.Request(TutorialTopics.CombatForm);
            var foe = GameManager.Instance?.CurrentEnemy;
            if (foe != null && BossIds.IsBoss(foe.id)) Game2DTutorial.Request(TutorialTopics.LayerBoss);
        }

        /// <summary>配線の判断に入った時 (ダイスを振り終えた時) の手引き: 「ダイスを振る」「敵の予告」「端子に挿す」(初回戦闘)。</summary>
        private void TutorialOnWire()
        {
            Game2DTutorial.Request(TutorialTopics.RollDice);
            Game2DTutorial.Request(TutorialTopics.Telegraph);
            Game2DTutorial.Request(TutorialTopics.Plug);
        }

        /// <summary>出目の個数を n に合わせる (挿し先は持ち越せる分だけ持ち越す)。 個数の上限は置かない。</summary>
        // ── 出目を振る動き (BattleDiceCube3D + 統一待機帯 + 大役リーチコマ回転タメ) ──
        /// <summary>新規ロールの通し番号 (ターン開始・振り直しごとに増加。Game2DBattleLcd の待機帯リセットに使用)。</summary>
        public int rollGeneration;
        /// <summary>大役リーチ (3 個ダイスでゾロ目または連番が成立) か。3 個目に角軸コマ回転タメ演出が入る。</summary>
        public bool IsBigReachRoll { get; private set; }
        /// <summary>振り始めからの連続経過秒 (振っていなければ -1)。</summary>
        public float RollElapsed => phase == P.PRoll ? t : -1f;
        /// <summary>振り始めからの秒 (24fps コマ丸め・互換用)。 振っていなければ -1。</summary>
        public float RollTime => phase == P.PRoll ? Mathf.Floor(t * Game2DDiceRoll.Fps) / Game2DDiceRoll.Fps : -1f;
        /// <summary>ダイス i の着地時刻 (秒)。 大役リーチ時は (0.30, 0.36, 1.00)、通常・対時は 0.28 + 0.08*i。</summary>
        public float DieLandTime(int i)
        {
            if (IsBigReachRoll)
            {
                if (i <= 0) return 0.30f;
                if (i == 1) return 0.36f;
                return 1.00f;
            }
            return 0.28f + Mathf.Min(Mathf.Max(0, i), 5) * 0.08f;
        }
        /// <summary>このロール全体が着地完了する時刻 (秒)。</summary>
        public float RollTotalDur => IsBigReachRoll ? 1.00f : (pd.Length > 0 ? DieLandTime(pd.Length - 1) : 0.44f);
        /// <summary>ダイス i が今転がっているか。</summary>
        public bool Rolling(int i) => phase == P.PRoll && t < DieLandTime(i);
        /// <summary>ダイスごとの、 90 度の区切りごとの目の列 (互換用)。</summary>
        public int[][] rollSeq;
        /// <summary>ダイスごとの 6 面値 ([0]=最終出目、[1..5]=他 5 面・BattleDiceCube3D 用)。</summary>
        public int[][] rollCubeFaces;

        private void StartPlayerRoll(CombatManager cm)
        {
            rollGeneration++;
            phase = P.PRoll;
            t = 0f;
            rolled = false;
            rollSeq = null;
            rollCubeFaces = null;
            IsBigReachRoll = false;
            fx?.ClearRoleFx();
            SyncRoll(cm);
        }

        private void SyncRoll(CombatManager cm = null)
        {
            if (cm == null) cm = CombatManager.Instance;
            var p = cm != null ? cm.PendingDecision : null;
            if (p != null && p.playerDice != null)
            {
                EnsureDice(p.playerDice.Length);
                for (int i = 0; i < pd.Length; i++) pd[i] = p.playerDice[i];
            }
            if (rollCubeFaces != null && rollCubeFaces.Length == pd.Length && rollSeq != null && rollSeq.Length == pd.Length) return;
            var ctx = Ctx;
            TakeRoles(p, ctx);
            IsBigReachRoll = pd.Length == 3 && roles.Count > 0 && YachtRoles.IsBig(roles[0]);
            var faces = ctx?.equippedDiceFaces;
            rollSeq = new int[pd.Length][];
            rollCubeFaces = new int[pd.Length][];
            for (int i = 0; i < pd.Length; i++)
            {
                rollSeq[i] = Game2DDiceRoll.MakeSeq(faces, pd[i]);
                var f6 = new int[6];
                f6[0] = Mathf.Clamp(pd[i], 1, 9);
                for (int k = 1; k < 6; k++)
                {
                    int v = faces != null && faces.Length > 0 ? faces[Random.Range(0, faces.Length)] : Random.Range(1, 7);
                    if (v == f6[0] && (faces == null || faces.Length > 1))
                        v = faces != null && faces.Length > 0 ? faces[(k * 2 + i) % faces.Length] : ((f6[0] + k) % 6) + 1;
                    f6[k] = Mathf.Clamp(v, 1, 9);
                }
                rollCubeFaces[i] = f6;
            }
        }

        private void EnsureDice(int n)
        {
            if (n < 0) n = 0;
            if (pd.Length == n && slot.Length == n) return;
            var np = new int[n]; var ns = new int[n];
            for (int i = 0; i < n; i++) { np[i] = i < pd.Length ? pd[i] : 1; ns[i] = i < slot.Length ? slot[i] : -1; }
            pd = np; slot = ns; Touch();
        }

        /// <summary>ターンを始める: 敵の攻撃が予告され、 自分のダイスが出たところ (最初の判断) で止まる。</summary>
        private void BeginTurn(CombatManager cm)
        {
            if (Ctx != null) _battleCtx = Ctx;
            ResetSupportTurnState();
            int supBeforeTs = LiveCtx?.supportShots != null ? LiveCtx.supportShots.Count : 0;
            _supPlayedIdx = supBeforeTs;
            BeginTurnCapture();
            _hpBefore = cm.PlayerHP; _enemyBefore = cm.EnemyHP; _enemyMaxBefore = cm.EnemyMaxHP; _chipBefore = LiveCtx?.dbgChipToHp ?? 0;
            if (_displayedEnemy == null) _displayedEnemy = cm.CurrentEnemy;
            rolled = false; _eHit = false; roles.Clear();
            _countDots = true; _poisonSeen = _bleedSeen = 0;
            bool paused = cm.BeginInteractiveTurn();
            if (Ctx != null) _battleCtx = Ctx;
            var tsShots = LiveCtx?.supportShots;
            int tsSupCount = tsShots != null ? Mathf.Max(0, tsShots.Count - supBeforeTs) : 0;
            int tsSupHp = tsSupCount > 0 ? SumSupportHp(tsShots, supBeforeTs, tsSupCount) : 0;
            var tsVescaPrev = cm.TurnStartVescaPrevEnemy;
            bool vescaTsSwapped = tsVescaPrev != null && tsSupCount > 0 && tsShots != null;
            int regen = vescaTsSwapped ? 0 : cm.EnemyHP - _enemyBefore + _poisonSeen + tsSupHp;      // ターン頭に敵が回復した量 (毒・ターン開始援護で減った分を足し戻す・〈灰の再生〉の絵を出すか)
            // 端子の山札: このターンの場 (常設 + 手札) を写す。 判断なしで解決したターンも、 発動の表示はこの並びの添字で読む
            TakeBoard(cm);
            // ターンの頭の毒: ここで見せて HP の表示を先に減らす (本当の HP は攻撃と一緒に減るので、 尽きる分は残す)
            _poisonShown = Mathf.Min(_poisonSeen, Mathf.Max(0, _enemyBefore + Mathf.Max(0, regen) - 1));
            _poisonSeen = _bleedSeen = 0;      // ここから先は判断への答えで入った分 (Resolve で読む)
            if (!paused)
            {
                if (tsSupCount > 0 && tsShots != null)
                {
                    _turnCaptureActive = false;
                    FlushCapturedRinkaiSfx(0f);
                    _countDots = false;
                    _supPlayedIdx = supBeforeTs + tsSupCount;
                    lastOutcome = null; preview = null;
                    _hitQ.Clear(); _combo.Clear(); _hasPendingNonCombo = false; _idleGapT = 0f; fx.ClearComboState();
                    _tr = cm.LastInteractiveResult ?? new TurnResult
                    {
                        playerHPAfter = cm.PlayerHP,
                        enemyHPAfter = cm.EnemyHP,
                        playerWon = cm.PlayerHP > 0 && cm.EnemyHP <= 0,
                    };
                    fx.FlushDot(); fx.FlushSupportVolley();
                    if (vescaTsSwapped)
                    {
                        _displayedEnemy = tsVescaPrev;
                        int prevMax = Mathf.Max(1, cm.TurnStartVescaPrevMaxHp > 0 ? cm.TurnStartVescaPrevMaxHp : _enemyMaxBefore);
                        int prevHp = cm.TurnStartVescaPrevHp > 0 ? cm.TurnStartVescaPrevHp : Mathf.Max(1, tsSupHp);
                        fx.SetEnemyHp(Mathf.Clamp(prevHp + _poisonShown, 1, prevMax), prevMax);
                        _supNext = SupNext.VescaTurnStartTransition;
                    }
                    else
                    {
                        int startMax = Mathf.Max(1, _enemyMaxBefore);
                        int startHp = Mathf.Clamp(cm.EnemyHP + _poisonShown + tsSupHp, 1, startMax);
                        fx.SetEnemyHp(startHp, startMax);
                        _supNext = SupNext.TurnStartFinish;
                    }
                    phase = P.Support; t = 0;
                    if (_poisonShown > 0)
                    {
                        fx.DotTick(false, _poisonShown);
                        _pendingTsSupStart = supBeforeTs;
                        _pendingTsSupCount = tsSupCount;
                    }
                    else
                    {
                        fx.PlaySupportVolley(tsShots, supBeforeTs, tsSupCount);
                    }
                    Touch();
                    return;
                }
                if (_poisonShown > 0) fx.DotTick(false, _poisonShown);
                Resolve(cm);
                return;
            }
            _turnCaptureActive = false;
            FlushCapturedRinkaiSfx(0f);
            _hasEnemyAtDecision = true;
            _enemyAtDecision = cm.EnemyHP;
            _enemyMaxBefore = cm.EnemyMaxHP > 0 ? cm.EnemyMaxHP : _enemyMaxBefore;
            _supPlayedIdx = supBeforeTs + tsSupCount;
            SyncDecision(cm, true);
            if (vescaTsSwapped)
            {
                _displayedEnemy = tsVescaPrev;
                int prevMax = Mathf.Max(1, cm.TurnStartVescaPrevMaxHp > 0 ? cm.TurnStartVescaPrevMaxHp : (tsVescaPrev.maxHP > 0 ? tsVescaPrev.maxHP : _enemyMaxBefore));
                int newStageDealt = Mathf.Max(0, cm.EnemyMaxHP - cm.EnemyHP);
                int prevVolleyHp = cm.TurnStartVescaPrevHp > 0 ? cm.TurnStartVescaPrevHp : Mathf.Max(1, tsSupHp - newStageDealt);
                int stage1Count = tsSupCount;
                if (newStageDealt > 0 && tsSupCount > 1)
                {
                    int acc = 0;
                    for (int i = 0; i < tsSupCount; i++)
                    {
                        acc += Mathf.Max(0, tsShots[supBeforeTs + i].hpDealt);
                        if (acc >= prevVolleyHp) { stage1Count = i + 1; break; }
                    }
                }
                _pendingVescaPostSwapStart = supBeforeTs + stage1Count;
                _pendingVescaPostSwapCount = Mathf.Max(0, tsSupCount - stage1Count);
                _pendingVescaPostTurnStartFx = true;
                fx.FlushDot(); fx.FlushSupportVolley();
                fx.SetEnemyHp(Mathf.Clamp(prevVolleyHp + _poisonShown, 1, prevMax), prevMax);
                _supNext = SupNext.VescaTurnStartTransition;
                phase = P.Support; t = 0;
                if (_poisonShown > 0)
                {
                    fx.DotTick(false, _poisonShown);
                    _pendingTsSupStart = supBeforeTs;
                    _pendingTsSupCount = stage1Count;
                }
                else
                {
                    fx.PlaySupportVolley(tsShots, supBeforeTs, stage1Count);
                }
                Touch();
                return;
            }
            if (_poisonShown > 0 || tsSupHp > 0 || regen > 0)
                fx.SetEnemyHp(Mathf.Clamp(cm.EnemyHP + _poisonShown + tsSupHp, 1, Mathf.Max(1, cm.EnemyMaxHP)), cm.EnemyMaxHP);
            TurnStartFx(cm, regen);
            _displayedEnemy = cm.CurrentEnemy;
            if (tsSupCount > 0 && tsShots != null)
            {
                _supNext = SupNext.StartPRoll;
                phase = P.Support; t = 0;
                if (_poisonShown > 0)
                {
                    fx.DotTick(false, _poisonShown);
                    _pendingTsSupStart = supBeforeTs;
                    _pendingTsSupCount = tsSupCount;
                }
                else
                {
                    fx.PlaySupportVolley(tsShots, supBeforeTs, tsSupCount);
                }
                Touch();
                return;
            }
            if (_poisonShown > 0) fx.DotTick(false, _poisonShown);
            Game2DSfx.DiceRoll(4, 0.45f, 0.55f);
            StartPlayerRoll(cm); Touch();
        }

        /// <summary>止まっている判断の中身を表示へ写す。 turnStart = ターンの頭 (挿し方を空から始める。 振り直しでは手元の挿し方を残す)。</summary>
        private void SyncDecision(CombatManager cm, bool turnStart)
        {
            if (Ctx != null) _battleCtx = Ctx;
            var p = cm.PendingDecision; if (p == null) return;
            var tele = p.tele;
            turn = tele.turn; eatk = tele.enemyAttackValue; stage = tele.escalationStage; edef = tele.enemyDefense; guardIn = tele.turnsToGuard; heavyIn = tele.turnsToHeavy;
            down = tele.enemyDown; charging = tele.enemyCharging; burst = tele.heavyBurst; tenyo = tele.tenyoGift; downPending = tele.downPending; downNotchHp = tele.downNextNotchHp; downNotches = tele.downNotches; downBroken = tele.downBroken;
            downWeak = tele.enemyDownWeak; downNextWeak = tele.downPendingHeadWeak; downCracks = tele.downCrackTurns; crackBreakTurn = tele.downCrackBreakTurn;
            downGauge = tele.downGauge; downGaugeMax = tele.downGaugeMax;
            downNextKind = HasDown ? tele.downNextKind : -1; downBreakNowKind = HasDown ? tele.downBreakNowKind : -1;
            if (HasDown) Game2DTutorial.Request(TutorialTopics.BossDown);      // 手引き「ボスのダウン」: 目盛りのあるボスとの初めての戦闘 (第 2 層のボスから)
            nextStageIn = tele.nextThresholdTurn > 0 ? tele.nextThresholdTurn - tele.turn : -1;
            if (stage >= 1) Game2DTutorial.Request(TutorialTopics.Long);      // 手引き「戦闘の長期化」: 敵の攻撃が初めて段を上げた (issue #86)
            var e = tele.enemyDice; enemyDiceCount = e != null ? Mathf.Min(3, e.Length) : 0;
            for (int i = 0; i < 3; i++) ed[i] = e != null && i < e.Length ? e[i] : 0;
            EnsureDice(p.playerDice != null ? p.playerDice.Length : 0);
            if (phase != P.PRoll) for (int i = 0; i < pd.Length; i++) pd[i] = p.playerDice[i];
            canReroll = p.kind == TurnPauseKind.Reroll; rerollCost = p.rerollCost; rerollsLeft = p.rerollsLeft;
            gambleDie = DiePassives.FreeRerollByDie(GameManager.Instance?.Run);
            var ctx = Ctx;
            charge = ctx != null ? ctx.GetCharge() : 0;
            // 振り直し判断の仮予告 (CombatManager.Mechanics) には enemyShield が入らないため、Reroll 中は ctx から補完する
            int sh = tele.enemyShield > 0 ? tele.enemyShield : (p.kind == TurnPauseKind.Reroll && ctx != null ? ctx.vescaShield : 0);
            float shRefl = tele.enemyShield > 0 ? tele.enemyShieldReflectRate : (p.kind == TurnPauseKind.Reroll && ctx != null ? ctx.vescaShieldReflectRate : 0f);
            SyncEnemyShield(sh, shRefl);
            _shownDice = p.playerDice != null ? (int[])p.playerDice.Clone() : null;
            TakeRoles(p, ctx);
            // ターンの頭は挿し方を空から (または おまかせ) / 振り直しの後は、 挿せなくなった出目だけ外す
            if (turnStart)
            {
                for (int i = 0; i < slot.Length; i++) slot[i] = -1;
                for (int s = 0; s < target.Length; s++) target[s] = -1;
                for (int s = 0; s < keepMark.Length; s++) keepMark[s] = false;
                lastOutcome = null; focusSlot = -1;
                rebootSel = ChargeCore.RebootNone; overclockOn = false;
                if (AutoWireOnTurnStart) AutoWire(false);
                if (!GameHooks.BotDriving && !Application.isBatchMode)
                {
                    if (!down)
                    {
                        if (heavyIn == 0) Game2DSfx.PlayDelayedOrFallback("boss_heavy_warn", "alert", 0.18f, 0.55f, 1.0f, -1f, 0.72f);      // 大技のターン予告 (#185)
                        if (guardIn == 0) Game2DSfx.PlayDelayedOrFallback("enemy_guard_warn", "block", 0.22f, 0.6f, 1.0f, -1f, 0.85f);       // 敵の構え予告 (#186)
                    }
                    if (cm.TerminalDeck != null && cm.TerminalDeck.state.StoppedCount > 0)
                        Game2DSfx.PlayDelayed("stall_terminal", 0.28f, 0.9f);                                                                // 端子停止 (#197)
                }
            }
            else ValidateSlots();
            RecomputePreview();
        }

        private static bool IsLethalParryBlocking => Game2DParryOverlay.Active || CombatManager.Instance?.PendingDecision?.kind == TurnPauseKind.LethalParry;

        private void Keys()
        {
            if (Game2DModal.Active || IsLethalParryBlocking) return;      // 窓 (敵の詳細・設定・道具) や致死パリィ中は戦闘を進めない
            // Space は配線の決定だけ。 戦闘結果の確定は GameManager の Space が受ける (両方で受けると次のフェーズまで流れる)
            if (Input.GetKeyDown(KeyCode.Space) && phase == P.Wire) { GameManager.ScreenUsedSpaceFrame = Time.frameCount; Button(); }
            if (Input.GetKeyDown(KeyCode.E)) Reroll();
            for (int i = 0; i < 9 && i < pd.Length; i++) if (Input.GetKeyDown(KeyCode.Alpha1 + i)) CycleWire(i);      // 10 個目以降はクリックで
            if (Input.GetKeyDown(KeyCode.Q)) AutoWire();
        }

        public bool CanOperate => phase == P.Wire && !IsLethalParryBlocking;
        public bool CanRerollNow
        {
            get
            {
                if (!CanOperate || !canReroll) return false;
                return rerollsLeft > 0 || (gambleDie && playerHp > DiePassives.GambleHpCost);
            }
        }
        public bool ButtonEnabled => (phase == P.Wire && !IsLethalParryBlocking) || phase == P.Won || phase == P.Lost;
        public string ButtonLabel => phase == P.Wire ? "決める" : phase == P.Won ? "次へ" : phase == P.Lost ? "終わる" : "…";

        /// <summary>決定ボタン (GO! → NEXT)。</summary>
        public void Button()
        {
            if (_lastButtonFrame == Time.frameCount) return;      // 同一フレームでの Space + クリック二重発火を防止
            var cm = CombatManager.Instance; var gm = GameManager.Instance;
            if (fx == null || cm == null || gm == null) return;
            if (phase == P.Wire && IsLethalParryBlocking) return;
            _lastButtonFrame = Time.frameCount;
            GameManager.ScreenUsedSpaceFrame = Time.frameCount;
            switch (phase)
            {
                case P.Wire:
                {
                    var p = cm.PendingDecision;
                    if (p == null) break;
                    if (p.kind == TurnPauseKind.Reroll)
                    {
                        // 振り直さない → 配線の判断へ。 出目が変わっていなければ (ふつうはそのまま) 続けて配線を渡す
                        int atkShown = eatk; bool downShown = down;
                        BeginTurnCapture();
                        cm.AnswerReroll(false);
                        if (!cm.IsAwaitingDecision) { Resolve(cm); break; }
                        if (cm.PendingDecision?.kind != TurnPauseKind.LethalParry) { _turnCaptureActive = false; FlushCapturedRinkaiSfx(0f); }
                        if (!SameDice(cm.PendingDecision.playerDice)) { SyncDecision(cm, false); Game2DSfx.PlayOrFallback("battle_state_shift", "ui_tab", 0.8f, 1.0f, -1f, 1.0f); Touch(); break; }
                        // 振り直しから配線へ進む時は必ず予告を写し直す (振り直しの判断の予告は仮組みで、 配線の予告と数字が違うことがある)。
                        //   攻撃の数字かダウンが変わったら、 人が見ないまま決めないよう、 写し直した所で止まる (もう一度押すと決まる)。
                        p = cm.PendingDecision;
                        SyncDecision(cm, false); Touch();
                        if (eatk != atkShown || down != downShown) { Game2DSfx.PlayOrFallback("battle_state_shift", "ui_tab", 0.8f, 1.0f, -1f, 1.0f); break; }
                    }
                    if (p.kind == TurnPauseKind.Wiring)
                    {
                        Game2DSfx.Play("decide");
                        if (RunSpec.Current == null && !Application.isBatchMode && !GameHooks.BotDriving)
                        {
                            TutorialSeen.Mark(TutorialTopics.Plug);
                            if (turn >= 2) TutorialSeen.Mark(TutorialTopics.RollDice);
                        }
                        int n = p.playerDice != null ? p.playerDice.Length : 0;
                        BeginTurnCapture();
                        cm.AnswerWiringSlots(BuildSlots(n), (int[])target.Clone(), (bool[])keepMark.Clone(), rebootSel, overclockOn, PlugRank(n));   // 残す印は本体が KeepFromMarks で直す (挿した端子には効かない)
                        if (!cm.IsAwaitingDecision) Resolve(cm);
                        else if (cm.PendingDecision?.kind != TurnPauseKind.LethalParry) { _turnCaptureActive = false; FlushCapturedRinkaiSfx(0f); }
                    }
                    break;
                }
                case P.Won:
                case P.Lost:
                    Game2DSfx.Play("ui_confirm");
                    if (gm.CurrentPhase == GameManager.GamePhase.BattleResult) gm.ConfirmBattleResult();
                    break;
            }
            Touch();
        }

        /// <summary>振り直し実行時に仮挿し・対象選択・充電トグルを自動解除する (「残す」印 keepMark は保持)。</summary>
        private void ClearWiringForReroll()
        {
            for (int i = 0; i < slot.Length; i++) slot[i] = -1;
            for (int s = 0; s < target.Length; s++) target[s] = -1;
            focusSlot = -1;
            rebootSel = ChargeCore.RebootNone;
            overclockOn = false;
            ClearDragHover();
        }

        /// <summary>全ダイスを振り直す (残り回数または〈賭場の賽〉HP −1。「決める」前なら仮挿し後でも自動解除して実行可能)。</summary>
        public void Reroll()
        {
            var cm = CombatManager.Instance;
            if (cm == null || !CanRerollNow) return;
            if (RunSpec.Current == null && !Application.isBatchMode && !GameHooks.BotDriving) TutorialSeen.Mark(TutorialTopics.RollDice);
            Game2DSfx.Play("decide"); Game2DSfx.DiceRoll();
            BeginTurnCapture();
            cm.AnswerReroll(true, -1);
            if (!cm.IsAwaitingDecision) { Resolve(cm); return; }
            if (cm.PendingDecision?.kind != TurnPauseKind.LethalParry) { _turnCaptureActive = false; FlushCapturedRinkaiSfx(0f); }
            if (cm.PlayerHP != playerHp) { _hpBefore += cm.PlayerHP - playerHp; playerHp = cm.PlayerHP; }
            ClearWiringForReroll();
            StartPlayerRoll(cm); SyncDecision(cm, false); Touch();
        }

        // ── 役 (ADR-0011) の表示 ──
        //   役は振り終えた出目と、 止まった面の段 (出目パーツの Tier) だけで決まる (端子の挿し方は関係しない)。 本体が役を適用するのは解決の時なので、
        //   判断の間は同じ判定 (YachtRoles.Evaluate・封じられた役は除く) で見込みを出し、 解決の後は本体の結果 (ctx.firedRolesThisTurn) に置き換える。

        /// <summary>このターンに成立する役 (判断の間は見込み・解決の後は適用された役)。 3 個の出目では高々 1 つ。 ターンの頭で空にする。</summary>
        public readonly List<RoleKind> roles = new List<RoleKind>(2);

        private void TakeRoles(TurnPause p, ItemSystem.PassiveSkills.CombatContext ctx)
        {
            roles.Clear();
            if (p == null || ctx == null || p.playerDice == null) return;
            var cmr = CombatManager.Instance;
            YachtRoles.Evaluate(cmr != null ? cmr.RoleDice(p.playerDice) : p.playerDice, p.playerFaceIdx, ctx.equippedFaceTiers, roles);   // 怠惰で引く前の目 (本体と同じ)
            for (int i = roles.Count - 1; i >= 0; i--)
                if ((ctx.sealedRoleMask & (1 << (int)roles[i])) != 0) roles.RemoveAt(i);      // 〈凶運〉で封じられた役は成立しても効かない (ResolveRoles と同じ)
        }

        /// <summary>出目 i が、 いま見せている役をつくる目か。</summary>
        public bool IsRoleDie(int i)
        {
            if (!rolled || i < 0 || i >= pd.Length) return false;
            foreach (var k in roles) if (k == RoleKind.Straight || YachtRoles.FaceOf(k) == pd[i]) return true;
            return false;
        }

        // ── 消耗品 (配線の判断の間だけ・逃げるコマンドは Battle HUD v2 で完全撤去) ──

        /// <summary>現在カードへ配線済みのダイス個数。</summary>
        public int PluggedDiceCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < slot.Length; i++) if (slot[i] >= 0) n++;
                return n;
            }
        }

        /// <summary>全ダイスが配線済み、または未配線の残りダイスがいずれの空きソケットにも挿せないか (FIGHT! ランプ全点灯条件)。</summary>
        public bool AllWirableDicePlugged
        {
            get
            {
                if (!CanOperate || slot.Length == 0 || board.Count == 0) return false;
                for (int d = 0; d < slot.Length; d++)
                {
                    if (slot[d] >= 0) continue;
                    for (int s = 0; s < board.Count; s++)
                        if (CanPlug(d, s)) return false;
                }
                return true;
            }
        }

        /// <summary>現在敵の防御値が基礎防御値から上昇している分 (大盾の構え +30 や装甲パッシブ等)。</summary>
        public int EnemyDefDelta
        {
            get
            {
                var e = DisplayedEnemy ?? CombatManager.Instance?.CurrentEnemy ?? GameManager.Instance?.CurrentEnemy;
                int baseDef = e != null ? e.defense : 0;
                return Mathf.Max(0, edef - baseDef);
            }
        }

        /// <summary>激化ゲージ G1 用: 現在段階 (-4..4)・次段までの進捗・倍率を返す。</summary>
        public void GetEscalationGauge(out int escStage, out int stepInStage, out int stepsPerStage, out float stageMult)
        {
            var e = DisplayedEnemy ?? CombatManager.Instance?.CurrentEnemy ?? GameManager.Instance?.CurrentEnemy;
            string profile = e != null ? e.EffectiveEscalationProfile : Escalation.ProfileStd;
            Escalation.StageProgress(profile, Mathf.Max(1, turn), out escStage, out stepInStage, out stepsPerStage, out stageMult);
        }

        /// <summary>消耗品を使える段か: ターンの判断 (振り直し・配線) で止まっている間だけ。 本体は CombatManager.Interactive のイテレーターで待っている。
        /// BOT が戦闘中に消耗品を使う所 (ターンの間・配線の方策の中) と同じく、 敵の攻撃が予告されてから、 そのターンが解決する前。</summary>
        public bool CanUseItems
        {
            get
            {
                var cm = CombatManager.Instance;
                return CanOperate && !IsLethalParryBlocking && cm != null && cm.IsCombatActive && cm.IsAwaitingDecision && cm.PendingDecision?.kind != TurnPauseKind.LethalParry;
            }
        }

        /// <summary>判断の間に消耗品を使う。 <b>本体の <see cref="Consumables.Use"/> をそのまま呼ぶ</b> (BOT と同じ関数・画面は値を作らない)。
        /// 使えたら HP・充電の表示を写し直す (シールド・与ダメは HUD が毎フレーム読み直す)。</summary>
        public bool UseItem(string id, int target = -1)
        {
            var gm = GameManager.Instance;
            if (!CanUseItems || gm?.Run == null) return false;
            int hp0 = CombatManager.Instance.PlayerHP;
            if (!Consumables.Use(gm.Run, id, target)) return false;
            AfterItem(hp0);
            return true;
        }

        /// <summary>〈シュヴァリエのレイピア〉のコントラタックを切り替える (消費しない)。 本体の <see cref="Consumables.TryUseRapier"/> を呼ぶ (BOT と同じ関数)。</summary>
        public bool UseRapier()
        {
            var gm = GameManager.Instance;
            if (!CanUseItems || gm?.Run == null) return false;
            int hp0 = CombatManager.Instance.PlayerHP;
            if (!Consumables.TryUseRapier(gm.Run)) return false;
            AfterItem(hp0);
            return true;
        }

        /// <summary>使った後の表示の写し。 回復した分はターンの頭の HP にも足す (敵の攻撃の演出で見せる被ダメ = 頭の HP − 解決後の HP を、 回復で小さく見せない)。</summary>
        private void AfterItem(int hpBefore)
        {
            var cm = CombatManager.Instance;
            if (cm != null) { _hpBefore += cm.PlayerHP - hpBefore; playerHp = cm.PlayerHP; playerMax = Mathf.Max(1, cm.PlayerMaxHP); }
            var ctx = Ctx;
            if (ctx != null) charge = ctx.GetCharge();
            // 戦術消耗品 (2026-11-20: 〈風替わりの羽根〉〈複製の水銀〉・〈帯革の薬嚢〉) で場の手札が変わったら、 場を取り直す。
            //   挿してあった出目は外す (同じ添字に別の端子が来るため)
            var dk = cm?.TerminalDeck;
            if (dk != null && !SameBoard(dk.board))
            {
                TakeBoard(cm);
                for (int i = 0; i < slot.Length; i++) slot[i] = -1;
            }
            // 消耗品 (瞬間研磨剤・鬼火の油・急所突きの針・毒瓶・レイピア等) 使用直後に敵ダメ予測を再計算する
            RecomputePreview();
            Touch();
        }

        private bool SameBoard(System.Collections.Generic.List<string> b)
        {
            if (b.Count != board.Count) return false;
            for (int i = 0; i < b.Count; i++) if (b[i] != board[i]) return false;
            return true;
        }

        /// <summary>出目 i の行き先を順に変える (dir = 1 で次・−1 で前)。 場の端子 → 挿さない の順で、 挿せない端子は飛ばす。</summary>
        public void CycleWire(int i, int dir = 1)
        {
            if (!CanOperate || i < 0 || i >= pd.Length) return;
            CycleSlot(i, dir >= 0 ? 1 : -1);
        }

        // ── 端子の山札 (ADR-0014) ──
        //   出目を場の端子 (常設 + 手札) へ 1 個ずつ挿す。 挿し方を変えるたびに TerminalCards.Resolve を状態の写しで呼んで見込みを出す
        //   (式は本体の 1 か所だけ ── ここは呼ぶだけ)。 決定で CombatManager.AnswerWiringSlots へ渡す。
        //   (旧い配線の画面 ── 攻撃・防御・充電・特殊の 4 択を出目ごとに回す ── は 2026-11-11 に削除。 戦闘は常に山札で戦う)

        /// <summary>ターンの頭に おまかせの挿し方を入れておくか。 false = 空 (全部「挿さない」) から選ぶ。</summary>
        private static readonly bool AutoWireOnTurnStart = false;      // const にすると「到達しないコード」の警告が出る

        /// <summary>出目ごとの挿し先 (場の添字・−1 = 挿さない)。 長さ = 出目の個数。</summary>
        public int[] slot = { -1, -1, -1 };
        /// <summary>〈影写し〉〈火葬の剣〉〈有効活用〉の対象 (添字 = その端子の場の位置・値 = 対象の場の位置・−1 = 選んでいない = 左端の候補)。 長さ = 場の枚数。</summary>
        public int[] target = new int[0];
        /// <summary>手札の規則 Pick (2026-11-13): 次のターンも手札に残す印 (添字 = 場の位置)。 挿していない手札の端子を押すと付け外しする。 長さ = 場の枚数。</summary>
        public bool[] keepMark = new bool[0];
        /// <summary>このターンの場の写し (添字 = 挿し先)。</summary>
        public readonly List<string> board = new List<string>();
        /// <summary>今の挿し方の見込み。 解決した後は結果 (<see cref="lastOutcome"/> と同じ)。 null あり。</summary>
        public TerminalOutcome preview;
        /// <summary>解決したターンの結果 (発動した端子を光らせる)。 次のターンの手札が来るまで残す。 null = 判断の前。</summary>
        public TerminalOutcome lastOutcome;
        /// <summary>説明を出す端子 (画面で押して選んだ端子の場の添字。 −1 = なし)。 ターンの頭に外す。</summary>
        public int focusSlot = -1;

        public bool ShowingResult => lastOutcome != null;

        private void TakeBoard(CombatManager cm)
        {
            board.Clear(); if (cm.TerminalDeck != null) board.AddRange(cm.TerminalDeck.board);
            boardSerial++;
            lastOutcome = null; preview = null;      // 前のターンの結果は前の場の添字なので持ち越さない
            ClearDragHover();
            for (int i = 0; i < slot.Length; i++) if (slot[i] >= board.Count) slot[i] = -1;
            target = new int[board.Count]; for (int s = 0; s < target.Length; s++) target[s] = -1;
            keepMark = new bool[board.Count];
        }

        /// <summary>見積もりに要る入力。 本体が判断の写しに詰めた盤面 (振り直しの判断でも配線の判断でも入っている) を使う。</summary>
        private bool TermInputs(out int[] dice, out TerminalEnv env, out TerminalBattleState st)
        {
            var cm = CombatManager.Instance; var p = cm != null ? cm.PendingDecision : null;
            dice = p?.playerDice; env = default; st = null;
            if (cm == null || cm.TerminalDeck == null || dice == null || board.Count == 0) return false;
            if (p.board != null) { env = p.terminalEnv; st = p.terminalState; }
            else env = cm.TerminalEnvNow(Ctx, p.tele.enemyAttackValue);
            if (st == null) st = cm.TerminalDeck.state;
            return true;
        }

        private int[] BuildSlots(int n)
        {
            SyncPlugSeq();
            var s = new int[n];
            for (int i = 0; i < n; i++) s[i] = i < slot.Length ? slot[i] : -1;
            return s;
        }

        // 撃の順 (2026-11-25・作者の決定): 攻撃の端子の撃は出目を挿した順に当たる。 slot が変わった出目に、 変わった時の通し番号を振る
        //   (挿し方を変える口が多いので、 前に見た slot と比べて拾う ── 外して挿し直すと最後になる)。
        private int[] _plugSeq = new int[0], _seenSlot = new int[0];
        private int _plugClock;
        private void SyncPlugSeq()
        {
            if (_plugSeq.Length != slot.Length)
            {
                System.Array.Resize(ref _plugSeq, slot.Length); int old = _seenSlot.Length;
                System.Array.Resize(ref _seenSlot, slot.Length); for (int i = old; i < slot.Length; i++) { _seenSlot[i] = -1; _plugSeq[i] = -1; }
            }
            for (int i = 0; i < slot.Length; i++)
                if (slot[i] != _seenSlot[i]) { _seenSlot[i] = slot[i]; _plugSeq[i] = slot[i] >= 0 ? ++_plugClock : -1; }
        }
        /// <summary>出目ごとの挿した順 (Resolve の plugRank・AnswerWiringSlots へ渡す)。</summary>
        private int[] PlugRank(int n)
        {
            SyncPlugSeq();
            var r = new int[n];
            for (int i = 0; i < n; i++) r[i] = i < _plugSeq.Length ? _plugSeq[i] : -1;
            return r;
        }
        /// <summary>札 s の撃の番号 (1 から・見込みで撃にならない札は 0)。 札の上に出す。</summary>
        public int HitNo(int s) { var o = ActivePreview; return o != null ? o.attackHitSlot.IndexOf(s) + 1 : 0; }

        // ── ドラッグ中の仮プレビュー (実盤面 slot / _plugSeq / preview を一切汚さずにキャッシュ保持) ──
        private TerminalOutcome _hoverPreview;
        private EnemyDamagePreview _enemyCutPreview, _hoverEnemyCutPreview;
        private int _hoverDie = -1, _hoverSlot = -1, _hoverVer = -1;
        private int[] _hoverSlotBuf = new int[0], _hoverRankBuf = new int[0];

        /// <summary>表示用の見込み (ドラッグ中の仮プレビューがあればそれ、 無ければ通常の preview)。 実判定・入力には使わない。</summary>
        public TerminalOutcome ActivePreview => _hoverPreview ?? preview;
        /// <summary>現在表示中の敵ダメージ確定下限予測 (ドラッグ中プレビュー優先・キャッシュ済み)。</summary>
        public EnemyDamagePreview ActiveEnemyDamagePreview => _hoverPreview != null ? _hoverEnemyCutPreview : _enemyCutPreview;
        /// <summary>現在ドラッグ中の仮プレビューが有効か。</summary>
        public bool HasDragPreview => _hoverPreview != null;

        private EnemyDamagePreview ComputeEnemyCutPreview(TerminalOutcome o, int[] dice, in TerminalEnv env)
        {
            var cm = CombatManager.Instance;
            var ctx = Ctx;
            if (cm == null || ctx == null || o == null || !cm.IsCombatActive) return default;
            var faceIdx = cm.PendingDecision?.playerFaceIdx ?? ctx.playerDiceFaceIdx;
            return cm.PreviewEnemyDamage(ctx, o, in env, dice, faceIdx);
        }

        /// <summary>ドラッグ中の仮プレビューを更新する。 die / card / version が同じなら再計算しない。</summary>
        public void SetDragHover(int die, int card)
        {
            if (!CanOperate || ShowingResult || die < 0 || card < 0)
            {
                ClearDragHover();
                return;
            }
            if (die == _hoverDie && card == _hoverSlot && version == _hoverVer) return;
            _hoverDie = die; _hoverSlot = card; _hoverVer = version;
            _hoverPreview = null;
            _hoverEnemyCutPreview = default;
            if (!CanPlugDie(die, card, out int bumped)) return;
            if (!TermInputs(out var dice, out var env, out var st)) return;
            int n = dice.Length;
            if (_hoverSlotBuf.Length != n) _hoverSlotBuf = new int[n];
            if (_hoverRankBuf.Length != n) _hoverRankBuf = new int[n];
            SyncPlugSeq();
            int nextRank = _plugClock + 1;
            for (int i = 0; i < n; i++)
            {
                _hoverSlotBuf[i] = i < slot.Length ? slot[i] : -1;
                _hoverRankBuf[i] = i < _plugSeq.Length ? _plugSeq[i] : -1;
            }
            if (bumped >= 0 && bumped < n) { _hoverSlotBuf[bumped] = -1; _hoverRankBuf[bumped] = -1; }
            if (die < n) { _hoverSlotBuf[die] = card; _hoverRankBuf[die] = nextRank; }
            _hoverPreview = TerminalCards.Resolve(board, _hoverSlotBuf, dice, env, st.Clone(), target, reboot: rebootSel, overclock: overclockOn, plugRank: _hoverRankBuf);
            _hoverEnemyCutPreview = ComputeEnemyCutPreview(_hoverPreview, dice, in env);
        }

        /// <summary>ドラッグ中の仮プレビューを破棄して通常の preview 表示へ戻す。</summary>
        public void ClearDragHover()
        {
            _hoverPreview = null;
            _hoverEnemyCutPreview = default;
            _hoverDie = _hoverSlot = -1;
            _hoverVer = -1;
        }

        private void RecomputePreview()
        {
            ClearDragHover();
            if (lastOutcome != null) { preview = lastOutcome; _enemyCutPreview = default; return; }
            if (!TermInputs(out var dice, out var env, out var st)) { preview = null; _enemyCutPreview = default; return; }
            preview = TerminalCards.Resolve(board, BuildSlots(dice.Length), dice, env, st.Clone(), target, reboot: rebootSel, overclock: overclockOn, plugRank: PlugRank(dice.Length));
            _enemyCutPreview = ComputeEnemyCutPreview(preview, dice, in env);
        }

        // ── 充電のコアアクション (2026-11-21・ChargeCore・仮置き) ──
        //   【再起動】(〈二股の導線〉): 押すたびに対象を「しない → 発動する攻撃・防御の端子を左から順に」と回す。 見込み (preview) は同じ指定で解く。
        //   【オーバークロック】(〈雷鳴の太鼓〉): 押すと入り切り。 条件 (攻撃の端子・充電 15 以上) を満たさなければ本体が使わない (見込みにも出ない)。

        /// <summary>再起動の対象 (場の添字・<see cref="ChargeCore.RebootNone"/> = しない)。 / オーバークロックを使う。 ターンの頭に戻す。</summary>
        public int rebootSel = ChargeCore.RebootNone;
        public bool overclockOn;

        private ChargeItems ChargeFlags => DeckSt?.chargeItems ?? ChargeItems.None;
        public bool HasReboot => (ChargeFlags & ChargeItems.Fork) != 0;
        public bool HasOverclock => (ChargeFlags & ChargeItems.Drum) != 0;

        /// <summary>再起動の対象を次へ回す (発動する攻撃・防御の端子だけ・最後の次は「しない」)。</summary>
        public void CycleReboot()
        {
            if (!CanOperate || !HasReboot) return;
            var cands = new List<int>();
            var o = TermInputs(out var dice, out var env, out var st) ? TerminalCards.Resolve(board, BuildSlots(dice.Length), dice, env, st.Clone(), target, plugRank: PlugRank(dice.Length)) : null;
            if (o != null)
                foreach (int s in o.fired)
                {
                    var d = TerminalCards.Get(board[s]);
                    if (d != null && (d.kind == TerminalKind.Attack || d.kind == TerminalKind.Block) && !cands.Contains(s)) cands.Add(s);
                }
            int i = cands.IndexOf(rebootSel);
            rebootSel = i + 1 < cands.Count ? cands[i + 1] : ChargeCore.RebootNone;
            Game2DSfx.PlayOrFallback("battle_state_shift", "ui_tab", 0.8f, 1.0f, -1f, 1.0f);
            RecomputePreview(); Touch();
        }

        public void ToggleOverclock()
        {
            if (!CanOperate || !HasOverclock) return;
            overclockOn = !overclockOn;
            Game2DSfx.PlayOrFallback("battle_state_shift", "ui_tab", 0.8f, 1.0f, -1f, 1.0f);
            RecomputePreview(); Touch();
        }

        /// <summary>見込みで再起動が成り立っている (充電が足り、 対象が発動する)。 / オーバークロックが成り立っている。</summary>
        public bool RebootLive { get { var o = ActivePreview; return o != null && o.rebootSlot >= 0; } }
        public bool OverclockLive { get { var o = ActivePreview; return o != null && o.overclock; } }
        /// <summary>右の列の札の文字 (仮)。</summary>
        public string RebootLabel => rebootSel < 0 || rebootSel >= board.Count ? "再起動:なし" : "再起動:" + board[rebootSel];
        public string OverclockLabel => "オーバークロック";

        // ── 毒の【起爆】(2026-11-21・PoisonCore・仮置き) ── 起爆は品が自動で起こす (押す札ではない)。 見込み (preview) の毒で、 このターン起爆するかを右の列に出す。
        //   〈蓋付きの毒指輪〉= 配線の後の毒が 24 以上で攻撃の端子あり / 〈劇毒の火薬庫〉= このターンに与えた毒 (端子の分を足す) が 8 以上。
        private PoisonItems PoisonFlags => DeckSt?.poisonItems ?? PoisonItems.None;
        public bool HasDetonate => (PoisonFlags & (PoisonItems.Ring | PoisonItems.Magazine)) != 0;
        private bool DetonateState(out string label)
        {
            label = "";
            if (!HasDetonate || !TermInputs(out _, out var env, out _)) return false;
            var o = ActivePreview;
            int add = o != null ? o.poison : 0;
            if ((PoisonFlags & PoisonItems.Ring) != 0)
            {
                int p = env.enemyPoison + add;
                label = "劇症 毒" + p + "/" + PoisonCore.RingNeed;
                return p >= PoisonCore.RingNeed && o != null && o.attackHits.Count > 0;
            }
            var ctx = Ctx;
            int g = (ctx != null ? ItemSystem.PassiveSkills.Effects.Psn.TurnN(ctx, ItemSystem.PassiveSkills.Effects.PoisonMagazine.GivenKey) : 0) + add;
            int mp = env.enemyPoison + add;
            label = "劇症 付与" + g + "/" + PoisonCore.MagazineGiven;
            return g >= PoisonCore.MagazineGiven && mp >= PoisonCore.MagazineMinPoison;
        }
        /// <summary>このターン起爆する見込み (金で出す)。 / 右の列の文字 (仮)。</summary>
        public bool DetonateLive => DetonateState(out _);
        public string DetonateLabel { get { DetonateState(out var l); return l; } }

        // ── シールドの【ジャスト防御】(2026-11-21・ShieldCore・仮置き) ── 見込み (preview) の防御 (ブロック + シールド) が予告ちょうど〜+許容幅なら右の列を金にする (表示だけ)。
        //   判定は本体と同じ CombatManager.JustGuardForecast。 敵が攻撃しないターン (予告 0) は出さない。
        private bool JustGuardState(out string label)
        {
            label = "";
            var cm = CombatManager.Instance; var ctx = Ctx; var o = ActivePreview;
            if (cm == null || ctx == null || o == null || !TermInputs(out _, out var env, out var st)) return false;
            bool live = cm.JustGuardForecast(ctx, o, in env, out int e, out int guard);
            if (e <= 0) return false;
            label = "ジャスト防御 " + guard + "/" + e + "+" + ShieldCore.Width(st.shieldItems);
            return live;
        }
        /// <summary>このターン敵の攻撃がある (予告 &gt; 0) なら出す。 / 成立の見込み (金で出す)。 / 右の列の文字 (仮)。</summary>
        public bool HasJustGuard => JustGuardState(out var l) || l.Length > 0;
        public bool JustGuardLive => JustGuardState(out _);
        public string JustGuardLabel { get { JustGuardState(out var l); return l; } }

        // ── 出血の撃ごとの出血 (2026-11-21・BleedCore・仮置き) ── 見込み (preview) の 5f が書いた撃ごとの出血の合計を右の列に出す (表示だけ)。
        //   〈血桜〉を持っていて 2 撃目以降に出血 12 以上が届く見込みなら金。
        private BleedItems BleedFlags => DeckSt?.bleedItems ?? BleedItems.None;
        public bool HasBleedHits => BleedFlags != BleedItems.None;
        private bool BleedState(out string label)
        {
            label = "";
            if (!HasBleedHits || !TermInputs(out _, out var env, out _)) return false;
            int sum = 0, b = env.enemyBleed; bool sakura = false;
            var o = ActivePreview;
            if (o != null)
                for (int h = 0; h < o.attackHitBleed.Count; h++)
                {
                    if (h >= 1 && b >= BleedCore.SakuraNeed && (BleedFlags & BleedItems.Sakura) != 0) sakura = true;
                    sum += o.attackHitBleed[h]; b += o.attackHitBleed[h];
                }
            label = "出血 " + env.enemyBleed + "+" + sum;
            return sakura;
        }
        /// <summary>〈血桜〉が働く見込み (金で出す)。 / 右の列の文字 (仮・今の出血 + この配線の撃ごとの出血)。</summary>
        public bool BleedLive => BleedState(out _);
        public string BleedLabel { get { BleedState(out var l); return l; } }

        // ── 臨界の爆発 (2026-11-21・HeatCore・仮置き) ── 見込み (preview) で、 本体と同じ HeatCore.Forecast を通した爆発の回数を右の列に出す (表示だけ)。
        //   文字 = 今の臨界/閾値 (+ この配線で爆発する回数)。 爆発する見込みなら金。
        private bool HeatState(out string label)
        {
            label = "";
            var ctx = Ctx;
            if (ctx == null || !TermInputs(out _, out _, out _)) return false;
            var s = ItemSystem.PassiveSkills.Keywords.Kw.HeatState(ctx);
            var o = ActivePreview;
            if (s.threshold <= 0 && (o == null || (o.heat <= 0 && o.heatGains.Count == 0))) return false;
            var f = o != null ? HeatCore.Forecast(s, o) : default;
            int n = f.burstsWired;
            bool hotNow = ItemSystem.PassiveSkills.Keywords.Kw.Overheated(ctx) || n > 0;
            int red = HeatCore.RedHeatAtk(o != null ? f.meterAfter : s.meter, hotNow);
            label = "臨界 " + s.meter + "/" + (s.threshold > 0 ? s.threshold : HeatCore.StartThreshold(s.items)) + (red > 0 ? " 攻+" + red : "") + (n > 0 ? " 爆発" + n : "");
            return n > 0;
        }
        /// <summary>臨界が動いている戦闘なら出す。 / 現在値メーター取得 (予測なし)。</summary>
        public bool HasHeat => HeatState(out var l) || l.Length > 0;
        public bool HeatLive => HeatState(out _);
        public string HeatLabel { get { HeatState(out var l); return l; } }
        public void GetHeatGauge(out int meter, out int threshold)
        {
            meter = 0; threshold = HeatCore.Threshold;
            var ctx = Ctx;
            if (ctx == null) return;
            var s = ItemSystem.PassiveSkills.Keywords.Kw.HeatState(ctx);
            meter = s.meter;
            threshold = s.threshold > 0 ? s.threshold : HeatCore.StartThreshold(s.items);
        }
        public int CurrentRenki => ItemSystem.PassiveSkills.Effects.Crit.Renki(Ctx);
        public int CurrentDisposed => DeckSt?.disposedTotal ?? 0;

        // ── 会心の超過会心率 (2026-11-21・CritCore・仮置き) ── 会心の品を持つ戦闘で、 配線の前に分かる会心率と会心倍率 (100% を超えた分は倍率に入る・PreviewHudStats) を右の列に出す (表示だけ)。
        //   100% 以上 (超えた分が倍率へ変わる) なら金。 配線で決まる品 (〈鷹匠の革手袋〉〈一の矢〉ほか) と撃ごとの分は入らない。
        public bool HasCrit => ItemSystem.PassiveSkills.AxisRules.Count(GameLoop.GameManager.Instance?.Run, ItemSystem.PassiveSkills.AxisRules.Crit) > 0 && CombatManager.Instance != null;
        public bool CritLive { get { if (!HasCrit) return false; var hs = CombatManager.Instance.PreviewHudStats(); return hs.critRate >= 1f || hs.roleForceCrit; } }
        public string CritLabel
        {
            get
            {
                if (!HasCrit) return "";
                var hs = CombatManager.Instance.PreviewHudStats();
                string t = "会心 " + Mathf.RoundToInt(hs.critRate * 100f) + "% ×" + hs.critMul.ToString("0.00");
                // 【練気】の数と、 この配線で【集中】になる時の集中の会心率と使う練気 (2026-11-23・仮置き・CritCore の同じ関数。 撃ごとの品と〈測量師の片眼鏡〉の乗算は入らない)
                var ctx = Ctx;
                var run = GameLoop.GameManager.Instance?.Run;
                int renki = ItemSystem.PassiveSkills.Effects.Crit.Renki(ctx);
                if (renki > 0) t += " 練" + renki;
                var f = CritCore.FocusOf(run);
                var o = ActivePreview;
                if (ctx != null && o != null && o.attackHits.Count == 1 && CritCore.FocusCount(f) >= CritCore.FocusNeedCount)
                {
                    float fr = CritCore.FocusedRate(hs.critRate, true, false, f, CritCore.CritRelicCount(run),
                        ItemSystem.PassiveSkills.Effects.QuickDrawArt.FocusRateBonus(ctx, run, CombatManager.Instance.EnemyDownNow));
                    if (fr > 0f) t += " 集中 " + Mathf.RoundToInt(fr * 100f) + "% (練-" + CritCore.RenkiSpend(renki + 1) + ")";
                }
                return t;
            }
        }

        // ── 山札の品 (2026-11-21・仮置き) ── 山札の品を持つ戦闘で、 この戦闘で使い捨てを使った回数 (+ この配線で使う数) を右の列に出す (表示だけ)。
        //   この配線で使い捨てを使うなら金。 〈再利用のるつぼ〉〈廃材組みの蒸気機関〉〈解体屋の袋〉が読む回数。
        private TerminalBattleState DeckSt => CombatManager.Instance?.TerminalDeck?.state;
        public bool HasDeckItems => DeckSt != null && DeckSt.deckItems != DeckItems.None;
        public bool DeckLive { get { var o = ActivePreview; return HasDeckItems && o != null && o.disposedNow > 0; } }
        public string DeckLabel
        {
            get
            {
                if (!HasDeckItems) return "";
                var o = ActivePreview;
                return "使い捨て " + DeckSt.disposedTotal + (o != null && o.disposedNow > 0 ? "+" + o.disposedNow : "")
                     + (o != null && o.damageMul != 1f ? " ×" + o.damageMul.ToString("0.00") : "");
            }
        }

        // ── 援護の軸 (SupportCore): 装填ゲージ・弾幕完成・配線見込み・ツールチップ ──
        private bool HasDedicatedSupportCard()
        {
            for (int i = 0; i < board.Count; i++)
            {
                string b = TerminalCards.BaseOf(board[i]);
                if (b == TerminalIds.ReloadStand || b == TerminalIds.CommandArrow) return true;
            }
            var deck = GameLoop.GameManager.Instance?.Run?.terminalDeck;
            if (deck != null)
            {
                for (int i = 0; i < deck.Count; i++)
                {
                    string b = TerminalCards.BaseOf(deck[i]);
                    if (b == TerminalIds.ReloadStand || b == TerminalIds.CommandArrow) return true;
                }
            }
            return false;
        }

        public bool HasSupport
        {
            get
            {
                if (DeckSt == null) return false;
                var ctx = LiveCtx;
                if (ctx != null && (ctx.supportState.items != SupportItems.None || ctx.supportState.ammo > 0 || ctx.supportState.battleShotsFired > 0))
                    return true;
                if (ItemSystem.PassiveSkills.AxisRules.Count(GameLoop.GameManager.Instance?.Run, ItemSystem.PassiveSkills.AxisRules.Support) > 0)
                    return true;
                if (HasDedicatedSupportCard()) return true;
                var o = ActivePreview;
                return o != null && (o.supportForecastShots > 0 || o.supportAmmoDelta != 0);
            }
        }

        private int ForecastAttackHitAmmoSpend(in SupportCore.State s, TerminalOutcome o, out bool isHeavy)
        {
            isHeavy = false;
            if (ShowingResult || o == null || o.attackHits.Count <= 0) return 0;
            int ammo = o.supportAmmoAfter;
            if (SupportCore.Has(s.items, SupportItems.IronBall) && !s.ironBallUsedTurn && ammo >= SupportCore.IronBallMinAmmo)
            {
                isHeavy = true;
                return ammo;
            }
            if (!s.heavyFiredTurn && !s.twinMortarSelfFiredTurn && SupportCore.Has(s.items, SupportItems.TwinMortar) && ammo >= SupportCore.TwinMortarSelfMinAmmo)
            {
                isHeavy = true;
                return (SupportCore.Has(s.items, SupportItems.SiegeCannon) && ammo >= SupportCore.SiegeHeavyAmmoNeed)
                    ? SupportCore.SiegeHeavyAmmoNeed : SupportCore.TwinMortarSelfMinAmmo;
            }
            if (!s.heavyFiredTurn && !s.flashPanUsedTurn && SupportCore.Has(s.items, SupportItems.FlashPan) && ammo >= SupportCore.FlashPanSelfAmmoCost)
                return SupportCore.FlashPanSelfAmmoCost;
            return 0;
        }

        private bool IsHeavyCannonForecast(in SupportCore.State s, TerminalOutcome o)
        {
            ForecastAttackHitAmmoSpend(in s, o, out bool heavy);
            return heavy;
        }

        public void GetSupportAmmoGauge(out int ammo, out int ammoAfter, out int cap)
        {
            var s = LiveCtx?.supportState ?? default;
            cap = SupportCore.AmmoCap(s.items);
            ammo = s.ammo;
            var o = ActivePreview;
            if (!ShowingResult && o != null)
            {
                int spend = ForecastAttackHitAmmoSpend(in s, o, out _);
                ammoAfter = Mathf.Max(0, o.supportAmmoAfter - spend);
            }
            else
                ammoAfter = ammo;
        }

        public bool SupportAmmoLive
        {
            get
            {
                if (!HasSupport) return false;
                var s = LiveCtx?.supportState ?? default;
                int cap = SupportCore.AmmoCap(s.items);
                var o = ActivePreview;
                return s.ammo >= cap
                    || (SupportCore.Has(s.items, SupportItems.BottomlessQuiver) && s.ammo >= SupportCore.BottomlessAmmoCost)
                    || (!ShowingResult && o != null && (o.supportAmmoDelta != 0 || ForecastAttackHitAmmoSpend(in s, o, out _) > 0))
                    || (SupportCore.Has(s.items, SupportItems.IronBall) && !s.ironBallUsedTurn && s.ammo >= SupportCore.IronBallMinAmmo)
                    || (SupportCore.Has(s.items, SupportItems.TwinMortar) && !s.heavyFiredTurn && !s.twinMortarSelfFiredTurn && s.ammo >= SupportCore.TwinMortarSelfMinAmmo)
                    || (SupportCore.Has(s.items, SupportItems.FlashPan) && !s.heavyFiredTurn && !s.flashPanUsedTurn && s.ammo >= SupportCore.FlashPanSelfAmmoCost);
            }
        }

        public bool HasSupportForecast
        {
            get
            {
                var o = ActivePreview;
                return HasSupport && o != null && o.supportForecastShots > 0;
            }
        }

        public bool SupportForecastLive => HasSupportForecast;
        public bool SupportLive => SupportForecastLive || SupportAmmoLive;

        public string SupportLabel
        {
            get
            {
                if (!HasSupport) return "";
                var s = LiveCtx?.supportState ?? default;
                int cap = SupportCore.AmmoCap(s.items);
                var o = ActivePreview;
                int delta = !ShowingResult && o != null ? o.supportAmmoDelta : 0;
                string dStr = delta != 0 ? (delta > 0 ? "+" + delta : delta.ToString()) : "";
                string aimStr = s.aimPct > 0 ? " 照+" + s.aimPct + "%" : "";
                return "装填 " + s.ammo + "/" + cap + dStr + aimStr;
            }
        }

        public string SupportForecastLabel
        {
            get
            {
                var o = ActivePreview;
                if (!HasSupport || o == null || o.supportForecastShots <= 0) return "";
                var s = LiveCtx?.supportState ?? default;
                bool heavy = IsHeavyCannonForecast(in s, o);
                return (heavy ? "重砲・援護 " : "援護 ") + o.supportForecastShots + "発 / +" + o.supportForecastDmg;
            }
        }

        /// <summary>前のターンに敵の攻撃で失った HP (基本カード〈応急処置〉のツールチップ表示用)。</summary>
        public int PrevTurnHpLoss => LiveCtx?.prevTurnEnemyHpLoss ?? 0;

        public List<string> SupportTipLines()
        {
            var l = new List<string>(8);
            if (!HasSupport) return l;
            var s = LiveCtx?.supportState ?? default;
            int cap = SupportCore.AmmoCap(s.items);
            int iw = BattleLcdLayout.TipMaxW - 10;
            l.Add("援護・装填 " + s.ammo + "/" + cap + (SupportCore.Has(s.items, SupportItems.SiegeCannon) ? " (2以上獲得+2)" : ""));
            l.AddRange(Game2DJpFont.Lines("札発動で装填増加・上限超えや専用札で射撃 ([?]で詳細)", iw));

            int bugle = SupportCore.BugleFlat(in s);
            int fletch = s.fletchingActiveTurn && SupportCore.Has(s.items, SupportItems.Fletching) ? SupportCore.FletchingFlatAdd : 0;
            int flat = bugle + s.sparkFlat + fletch;
            int heavyFlat = bugle * SupportCore.BugleHeavyMul + s.sparkFlat + fletch;
            int marshalPct = SupportCore.MarshalPct(in s);
            int dmgPct = SupportCore.CombatPct(in s) + SupportCore.TurnPct(in s) + marshalPct + s.gatePct;
            string pwrLine = "援護威力 +" + flat
                           + (SupportCore.Has(s.items, SupportItems.Bugle) && SupportCore.Has(s.items, SupportItems.IronBall) && bugle > 0 ? " (重砲+" + heavyFlat + ")" : "")
                           + "  援護与ダメ +" + dmgPct + "%"
                           + (marshalPct > 0 ? " (主攻+" + marshalPct + "%)" : "");
            l.AddRange(Game2DJpFont.Lines(pwrLine, iw));

            bool mono = SupportCore.Has(s.items, SupportItems.Monocle);
            bool hasFletch = SupportCore.Has(s.items, SupportItems.Fletching);
            string wPenStr = s.weaponPen > 0 ? "+武器貫通" + s.weaponPen : "";
            string penLine = (mono ? "貫通 75%" + wPenStr + "(砲弾100%)" : "貫通 50%" + wPenStr + "(砲弾100%)")
                           + (hasFletch ? "・風矢盾貫通(" + s.windProgress + "/" + SupportCore.FletchingLandingsNeed + ")" : "");
            l.AddRange(Game2DJpFont.Lines(penLine, iw));

            if (SupportCore.Has(s.items, SupportItems.AimGear) || s.aimPct > 0)
            {
                int nextAim = Mathf.Min(SupportCore.AimGearPctMax, s.aimPct + SupportCore.AimGearPctAdd);
                string aimLine = "照準の歯車: 次重砲倍率 +" + s.aimPct + "%"
                               + (s.aimPct < SupportCore.AimGearPctMax ? " (温存で+" + nextAim + "%)" : " (最大)");
                l.AddRange(Game2DJpFont.Lines(aimLine, iw));
            }

            if (SupportCore.Has(s.items, SupportItems.BottomlessQuiver) || SupportCore.Has(s.items, SupportItems.Chalice))
            {
                string relayLine = "";
                if (SupportCore.Has(s.items, SupportItems.BottomlessQuiver))
                    relayLine += "無尽: 秘宝装填時3消費→5発" + (s.reignitionsTurn > 0 ? "(今T" + s.reignitionsTurn + "周)" : "");
                if (SupportCore.Has(s.items, SupportItems.Chalice))
                    relayLine += (relayLine.Length > 0 ? "  " : "") + "銀杯: 還流" + s.chaliceProgress + "/" + SupportCore.ChaliceEvery;
                l.AddRange(Game2DJpFont.Lines(relayLine, iw));
            }

            return l;
        }

        public string SupportCardHint(int slotIdx, TerminalDef d)
        {
            if (d == null) return null;
            var s = LiveCtx?.supportState ?? default;
            int cap = SupportCore.AmmoCap(s.items);
            int sum = 0; bool plugged = false;
            for (int i = 0; i < slot.Length && i < pd.Length; i++)
                if (slot[i] == slotIdx) { sum += pd[i]; plugged = true; }
            if (d.baseId == TerminalIds.ReloadStand)
            {
                if (plugged)
                {
                    int halfUp = (sum + 1) / 2;
                    int rawGain = d.upgraded ? Mathf.Min(SupportCore.ReloadStandMaxUp, halfUp + SupportCore.ReloadStandUpBonus) : Mathf.Min(SupportCore.ReloadStandMax, halfUp);
                    int scaled = SupportCore.Has(s.items, SupportItems.SiegeCannon) ? SupportCore.ScaleAmmoGain(rawGain) : rawGain;
                    return "現在 装填 " + s.ammo + "/" + cap + " (この出目で 装填+" + scaled + ")";
                }
                return "現在 装填 " + s.ammo + "/" + cap + " (上限超過分は1T最大" + SupportCore.OverflowMaxPerTurn + "発まで自動発射)";
            }
            if (d.baseId == TerminalIds.CommandArrow)
            {
                int maxSpend = d.upgraded ? SupportCore.CommandArrowMaxSpendUp : SupportCore.CommandArrowMaxSpend;
                int curAmmo = !ShowingResult && ActivePreview != null && !plugged ? ActivePreview.supportAmmoAfter : s.ammo;
                int spend = Mathf.Min(maxSpend, curAmmo);
                return "現在 装填 " + s.ammo + "/" + cap + " (消費 " + spend + " → 援護矢 " + (spend * SupportCore.CommandArrowShotsPerAmmo) + "発)";
            }
            return null;
        }

        // 旧互換エイリアス
        public bool HasRoleItems => HasSupport;
        public bool RoleLive => SupportLive;
        public string RoleLabel => SupportLabel;

        /// <summary>出目 i を端子 s に挿せるか (挿せる数・払う充電・出目の条件)。 他の出目との関係を見る条件は、 そろう見込みがあれば通す
        /// (〈十字斬り〉の 1 個目を挿せるように)。 本当に発動するかは見込み (Resolve) が決める。</summary>
        public bool Accepts(int i, int s)
        {
            if (!TermInputs(out var dice, out var env, out var st) || i < 0 || i >= dice.Length || i >= slot.Length || s < 0 || s >= board.Count) return false;
            if (st.IsStopped(s)) return false;      // ヴェスカ〈停滞する時間〉で止まった端子は挿せない (Resolve も外す)
            var d = TerminalCards.Get(board[s]); if (d == null) return false;
            int used = 0;
            for (int j = 0; j < slot.Length; j++) if (j != i && slot[j] == s) used++;
            if (used >= d.capacity) return false;
            if (d.chargeCost > 0 && env.charge < d.chargeCost) return false;
            if (d.baseId == TerminalIds.BigDischarge && env.charge <= 0) return false;
            if (!TerminalCards.SituationOk(d, in env, st)) return false;      // 発動の条件 (〈応急箱〉〈身代わり札〉〈焼却斬り〉・条件の無視でも外れない)
            if (st.ignoreCond) return true;
            // 〈号令の剣〉: 他の出目が号令の剣に挿さっていれば、 その数だけ +1 (強化した〈号令の剣＋〉は挿した出目も +1・TerminalCards.Resolve の 1.)
            int v = dice[i];
            for (int j = 0; j < slot.Length && j < dice.Length; j++)
            {
                var gj = slot[j] >= 0 && slot[j] < board.Count ? TerminalCards.Get(board[slot[j]]) : null;
                if (gj != null && gj.baseId == TerminalIds.Grinder && j != i) v++;
            }
            if (d.baseId == TerminalIds.Grinder && d.upgraded) v++;
            switch (d.cond)
            {
                case TerminalCond.SameElsewhere:
                case TerminalCond.PairSame:
                    for (int j = 0; j < dice.Length; j++) if (j != i && dice[j] == dice[i]) return true;
                    return false;
                default: return TerminalCards.CondOk(d.cond, v);
            }
        }

        /// <summary>場の s が、 このターン止まっているか (ヴェスカ〈停滞する時間〉)。 画面が暗くして印を付けるのに使う。</summary>
        public bool IsStopped(int s)
            => TermInputs(out _, out _, out var st) ? st.IsStopped(s) : CombatManager.Instance?.TerminalDeck?.state.IsStopped(s) ?? false;

        /// <summary>端子 s にあと何個挿せるか (挿せる数 − 今挿している出目の数)。</summary>
        public int Remaining(int s)
        {
            var d = s >= 0 && s < board.Count ? TerminalCards.Get(board[s]) : null; if (d == null) return 0;
            int n = 0; for (int i = 0; i < slot.Length; i++) if (slot[i] == s) n++;
            return Mathf.Max(0, d.capacity - n);
        }

        private bool IsDie(int i) => i >= 0 && i < slot.Length;

        /// <summary>出目 die へ端子 s を挿せるか (画面のドラッグ用)。 fromDie = つかんで動かしている元の出目 (手札からなら −1)。
        /// die に別の端子が挿さっていれば入れ替え (前の端子は手札へ戻る) とみなす。</summary>
        public bool CanPlug(int die, int s, int fromDie = -1)
        {
            if (!CanOperate || !IsDie(die) || s < 0 || s >= board.Count) return false;
            int keepFrom = IsDie(fromDie) ? slot[fromDie] : -1, keepDie = slot[die];
            if (IsDie(fromDie)) slot[fromDie] = -1;
            slot[die] = -1;
            bool ok = Accepts(die, s);
            slot[die] = keepDie; if (IsDie(fromDie)) slot[fromDie] = keepFrom;
            return ok;
        }

        /// <summary>出目 die へ端子 s を挿す (fromDie からの移動なら元を外す)。 挿せなければ false (何も変えない)。</summary>
        public bool Plug(int die, int s, int fromDie = -1)
        {
            if (!CanPlug(die, s, fromDie)) return false;
            if (IsDie(fromDie) && fromDie != die) slot[fromDie] = -1;
            slot[die] = s;
            var d = TerminalCards.Get(board[s]);
            Game2DSfx.Play("wire", 1f, d != null ? 1f + (int)d.kind * 0.12f : 1f);
            RecomputePreview(); Touch();
            return true;
        }

        /// <summary>新しい戦闘の画面 (<see cref="Game2DBattleLcd"/>・出目をつかんで札へ運ぶ): 出目 die を札 s へ挿せるか。
        /// s がもう埋まっていれば、 先に挿さっていた出目 (後ろから) を 1 個床へ戻せば挿せるかを見て、 その出目を bumped に返す (入れ替え)。</summary>
        public bool CanPlugDie(int die, int s, out int bumped)
        {
            bumped = -1;
            if (!CanOperate || !IsDie(die) || s < 0 || s >= board.Count || slot[die] == s) return false;
            if (CanPlug(die, s)) return true;
            for (int j = slot.Length - 1; j >= 0; j--)
            {
                if (j == die || slot[j] != s) continue;
                slot[j] = -1; bool ok = CanPlug(die, s); slot[j] = s;
                if (ok) { bumped = j; return true; }
            }
            return false;
        }

        /// <summary>出目 die を札 s へ挿す (<see cref="CanPlugDie"/> の入れ替えを含む・前の挿し先からは外れる)。 挿せなければ false (何も変えない)。</summary>
        public bool PlugDie(int die, int s)
        {
            if (!CanPlugDie(die, s, out int b)) return false;
            if (b >= 0) slot[b] = -1;
            if (Plug(die, s)) return true;
            if (b >= 0) slot[b] = s;
            return false;
        }

        /// <summary>出目 die から端子を外す (手札へ戻す)。</summary>
        public void Unplug(int die)
        {
            if (!CanOperate || !IsDie(die) || slot[die] < 0) return;
            slot[die] = -1; Game2DSfx.Play("wire", 1f, 0.85f);
            RecomputePreview(); Touch();
        }

        /// <summary>まだ端子 s を挿していない出目のどれかに、 s を挿せるか (手札の USB の明暗)。</summary>
        public bool HandFits(int s)
        {
            for (int i = 0; i < slot.Length; i++) if (slot[i] != s && CanPlug(i, s)) return true;
            return false;
        }

        /// <summary>場が新しくなるたびに増える (画面が引いてくる動きを始める合図)。</summary>
        public int boardSerial;

        private void CycleSlot(int i, int dir)
        {
            int m = board.Count; if (m == 0 || !IsDie(i)) return;
            int n = m + 1, cur = slot[i] < 0 || slot[i] >= m ? m : slot[i];      // 並び: 0..m-1 → 挿さない (= m)
            for (int k = 1; k <= n; k++)
            {
                int c = ((cur + dir * k) % n + n) % n;
                if (c == m || Accepts(i, c)) { slot[i] = c == m ? -1 : c; break; }
            }
            var d = slot[i] >= 0 ? TerminalCards.Get(board[slot[i]]) : null;
            Game2DSfx.Play("wire", 1f, d != null ? 1f + (int)d.kind * 0.12f : 0.85f);
            RecomputePreview(); Touch();
        }

        /// <summary>振り直しで出目が変わった: 挿せなくなった出目を外す。</summary>
        private void ValidateSlots()
        {
            for (int i = 0; i < slot.Length; i++)
                if (slot[i] >= 0 && (slot[i] >= board.Count || !Accepts(i, slot[i]))) slot[i] = -1;
        }

        /// <summary>おまかせ (<see cref="TerminalWiring.Auto"/>) の挿し方にする (対象は選び直さない ── 選んでいなければ左端の候補)。</summary>
        public void AutoWire(bool sound = true)
        {
            if (sound && !CanOperate) return;
            if (!TermInputs(out var dice, out var env, out var st)) return;
            var w = TerminalWiring.Auto(board, dice, env, st);
            for (int i = 0; i < slot.Length; i++) slot[i] = w != null && i < w.Length ? w[i] : -1;
            focusSlot = -1;
            // 見込みは音の有無にかかわらず取り直す (2026-11-16: 音なしで呼ぶ口 ── ターンの頭・QaBattle ── の後に、 挿し方と見込みが食い違って
            // 画面が発動する札を「不発」と出した。 ターンの頭は SyncDecision がこの後にもう一度取り直すが、 同じ値なので害は無い)
            RecomputePreview(); Touch();
            if (sound) Game2DSfx.Play("wire", 1f, 1.1f);
        }

        /// <summary>説明を出す端子を選ぶ (画面が端子の行を押した時)。</summary>
        public void Focus(int s)
        {
            focusSlot = s >= 0 && s < board.Count ? s : -1; Touch();
            if (focusSlot >= 0) Game2DTutorial.Request(TutorialTopics.Kinds);      // 手引き「端子の種類」: 初めて端子の説明を開いた (issue #86)
        }

        // ── 〈影写し〉〈火葬の剣〉〈有効活用〉の対象 ──
        //   これらに出目を挿すと (見込みで発動すると)、 手札の「挿していない端子」が候補になる。 候補の USB をその端子の上へ落とすと対象が決まる。
        //   選んでいない・選んだ端子が候補でなくなった時は左端の候補 (候補が 1 枚なら自動でそれ)。 判定は見込み (Resolve) と同じ関数で行う。

        /// <summary>場の s が、 見込みで発動する対象を取る端子か。</summary>
        public bool IsPicker(int s)
        {
            var o = preview;
            return o != null && s >= 0 && s < board.Count && TerminalCards.PicksTarget(board[s]) && o.fired.Contains(s);
        }

        /// <summary>対象を取る端子 picker の、 今の対象 (場の添字・−1 = 候補なし)。 選んだ端子が候補ならそれ、 でなければ左端の候補。</summary>
        public int TargetOf(int picker)
        {
            var o = preview; if (o == null) return -1;
            int want = picker >= 0 && picker < target.Length ? target[picker] : -1;
            if (TerminalCards.IsCandidate(board, o, picker, want)) return want;
            var c = TerminalCards.TargetCandidates(board, o, picker);
            return c.Count > 0 ? c[0] : -1;
        }

        /// <summary>s が、 発動する対象を取る端子のどれかの候補か (印を付ける)。 chosen = どれかの今の対象になっている。</summary>
        public bool IsTargetCandidate(int s, out bool chosen)
        {
            chosen = false; bool any = false; var o = preview;
            if (o == null || ShowingResult) return false;
            for (int p = 0; p < board.Count; p++)
            {
                if (!IsPicker(p) || !TerminalCards.IsCandidate(board, o, p, s)) continue;
                any = true;
                if (TargetOf(p) == s) chosen = true;
            }
            return any;
        }

        // ── 〈有効活用〉(手札の持ち越しの規則): 捨て札から 1 枚を選ぶ ──
        //   対象は場ではなく捨て札 (場に見えていない) なので、 画面は窓で選ぶ (BattleWindows.OpenRecall)。 値は target[その端子の場の位置] = 捨て札の添字。
        //   選ばなければ本体の既定 (最後に捨てた 1 枚・TerminalDeckState.RecallPick)。 選んだ値も既定も、 本体と同じ関数で読む。

        // ── 手札の規則 Pick: 残す印 ──
        //   挿していない手札の端子を押す (つかんで動かさずに放す) と、 「次のターンも手札に残す」の印を付け外しする。
        //   挿すと印は効かない (挿した端子は捨て札へ)。 止まっている端子は印が無くても残るので付けられない。 常設は手札に無いので付けられない。

        /// <summary>手札の規則が Pick で、 場の s に残す印を付けられるか (手札の端子・止まっていない・判断の間)。</summary>
        public bool CanKeep(int s)
        {
            var dk = CombatManager.Instance?.TerminalDeck;
            if (!CanOperate || TerminalCards.CarryMode != HandCarryMode.Pick || dk == null || s < dk.permanent.Count || s >= board.Count || IsStopped(s)) return false;
            var d = TerminalCards.Get(board[s]);
            return d != null && !d.permanent;
        }

        /// <summary>場の s に残す印が付いていて、 いま挿していない (印が効く) か。</summary>
        public bool IsKept(int s)
        {
            if (s < 0 || s >= keepMark.Length || !keepMark[s]) return false;
            bool plugged = false;
            for (int i = 0; i < slot.Length; i++) if (slot[i] == s) plugged = true;
            if (!plugged) return true;
            // 繋ぎの賽 (ADR-0015): 挿した端子も、 印の付いた左から最初の 1 枚だけ残る (本体の KeepFromMarks と同じ選び方)。 使い捨ては残らない (2026-11-25)
            if (EquippedDie.IdOf(GameManager.Instance?.Run) != DieIds.Link || TerminalCards.Get(board[s])?.disposable == true) return false;
            for (int t = 0; t < s && t < keepMark.Length; t++)
            {
                if (!keepMark[t] || TerminalCards.Get(board[t])?.disposable == true) continue;
                for (int i = 0; i < slot.Length; i++) if (slot[i] == t) return false;   // もっと左に、 挿して印の付いた端子がある
            }
            return true;
        }

        /// <summary>場の s の残す印を付け外しする。 できなければ false。</summary>
        public bool ToggleKeep(int s)
        {
            if (!CanKeep(s) || s >= keepMark.Length) return false;
            keepMark[s] = !keepMark[s];
            Game2DSfx.Play("ui_click", 1f, keepMark[s] ? 1.2f : 0.9f);
            Touch();
            return true;
        }

        /// <summary>今の捨て札 (読むだけ)。 null あり。</summary>
        public List<string> Discard => CombatManager.Instance?.TerminalDeck?.discard;

        /// <summary>場の s が、 見込みで発動する〈有効活用〉(捨て札から選ぶ) か。 捨て札が空なら false (選ぶ操作を出さない)。</summary>
        public bool IsRecaller(int s)
        {
            var o = preview; var disc = Discard;
            return o != null && !ShowingResult && s >= 0 && s < board.Count && TerminalCards.PicksDiscard(board[s]) && o.fired.Contains(s)
                && disc != null && disc.Count > 0;
        }

        /// <summary>〈有効活用〉s が戻す捨て札の添字 (選んだ添字が正しければそれ・でなければ最後に捨てた 1 枚・空なら −1)。 本体の RecallPick と同じ選び方。</summary>
        public int RecallOf(int s)
        {
            var disc = Discard; if (disc == null || disc.Count == 0) return -1;
            int want = s >= 0 && s < target.Length ? target[s] : -1;
            return want >= 0 && want < disc.Count ? want : disc.Count - 1;
        }

        /// <summary>〈有効活用〉s が戻す 1 枚を捨て札の添字 idx にする。 できなければ false。</summary>
        public bool SetRecall(int s, int idx)
        {
            var disc = Discard;
            if (!CanOperate || !IsRecaller(s) || disc == null || idx < 0 || idx >= disc.Count || s >= target.Length) return false;
            target[s] = idx;
            Game2DSfx.Play("wire", 1f, 1.25f);
            Touch();
            return true;
        }

        /// <summary>候補 s を picker の対象にできるか (画面のドラッグ用)。</summary>
        public bool CanSetTarget(int picker, int s)
            => CanOperate && IsPicker(picker) && preview != null && TerminalCards.IsCandidate(board, preview, picker, s);

        /// <summary>候補 s を picker の対象にする (落とし直せば替わる)。 できなければ false。</summary>
        public bool SetTarget(int picker, int s)
        {
            if (!CanSetTarget(picker, s)) return false;
            target[picker] = s;
            Game2DSfx.Play("wire", 1f, 1.25f);
            RecomputePreview(); Touch();
            return true;
        }

        private bool SameDice(int[] d)
        {
            if (d == null || _shownDice == null || d.Length != _shownDice.Length) return false;
            for (int i = 0; i < d.Length; i++) if (d[i] != _shownDice[i]) return false;
            return true;
        }

        /// <summary>ターンが解決した: 配線援護 → 自分の攻撃 → 攻撃命中援護 → 出血/霧毒 → 敵の攻撃 → ターン終了援護 の順に見せる。</summary>
        private void Resolve(CombatManager cm)
        {
            ClearDragHover();
            if (Ctx != null) _battleCtx = Ctx;
            _turnCaptureActive = false;
            FlushCapturedRinkaiSfx(0.10f);
            _pendingTsSupCount = 0;
            if (RunSpec.Current == null && !Application.isBatchMode && !GameHooks.BotDriving)
            {
                TutorialSeen.Mark(TutorialTopics.Plug);
                if (turn >= 2) TutorialSeen.Mark(TutorialTopics.RollDice);
            }
            _tr = cm.LastInteractiveResult ?? default;
            // 端子の山札: 解決した結果を残す (発動した端子を光らせる・見込みの数字を結果に置き換える)
            if (cm.LastTerminalOutcome != null) { lastOutcome = cm.LastTerminalOutcome; preview = lastOutcome; }
            var ctx = LiveCtx;
            charge = ctx != null ? ctx.GetCharge() : charge;
            canReroll = false;
            // 役: 解決の後は、 本体が実際に適用した役 (CombatManager.ResolveRoles が積む) に置き換える。
            //   戦闘が閉じた (このターンで倒した・倒れた) 時は戦闘の情報が片付けられているので、 見込みのまま残す (役は解決の途中で適用済み)
            if (ctx != null && cm.IsCombatActive) { roles.Clear(); roles.AddRange(ctx.firedRolesThisTurn); }
            _countDots = false;
            // 手引き (issue #86): 「解決の順番」は最初の解決・「会心」「確定会心」は初めて出た時 (確定会心 = 会心確定の効果が立っていたターンの会心)
            Game2DTutorial.Request(TutorialTopics.Order);
            if (_tr.isCritical)
            {
                Game2DTutorial.Request(TutorialTopics.Crit);
                if (ctx != null && ctx.forceCritical) Game2DTutorial.Request(TutorialTopics.ForceCrit);
            }

            var shots = ctx?.supportShots;
            int totalSup = shots != null ? shots.Count : _supPlayedIdx;
            int s0 = Mathf.Clamp(_supPlayedIdx, 0, totalSup), s1 = s0, s2 = s0, s3 = totalSup;
            int firedCards = lastOutcome != null ? lastOutcome.fired.Count : 0;
            bool roleFired = _roleFiredCaptured || roles.Count > 0;
            _roleFiredCaptured = false;
            // 役演出は解決開始時 (ResolveRoles 実発動と同期) に並列再生し、配線開始のテンポを止めない
            if (fx != null && roles.Count > 0)
                fx.PlayRoleFx(roles[0]);
            if (!Application.isBatchMode && !GameHooks.BotDriving)
            {
                if (roleFired && (fx == null || roles.Count == 0))
                    Game2DSfx.PlayDelayed("role_fired", 0.04f, 0.95f);
                if (firedCards > 0)
                {
                    int nFire = Mathf.Min(firedCards, 4);
                    const float baseDelay = 0.10f;
                    for (int fi = 0; fi < nFire; fi++)
                        Game2DSfx.PlayDelayed("term_fire", baseDelay + fi * 0.08f, 0.92f, 1.0f + fi * 0.04f);
                }
            }
            if (ctx != null && ctx.supportWiredEndIdx >= s0)
            {
                s1 = Mathf.Clamp(ctx.supportWiredEndIdx, s0, s3);
                if (_atkHitSupFired)
                    s2 = Mathf.Clamp(Mathf.Max(_atkHitSupEnd, _preTurnEndSupEnd), s1, s3);
                else if (_preTurnEndSupEnd >= s1)
                    s2 = Mathf.Clamp(_preTurnEndSupEnd, s1, s3);
                else
                    s2 = s1;
            }
            else if (_atkHitSupFired)
            {
                s2 = Mathf.Clamp(Mathf.Max(_atkHitSupEnd, _preTurnEndSupEnd), s0, s3);
                int forecastWired = s0 + (lastOutcome != null ? Mathf.Max(0, lastOutcome.supportWiredShots) : 0);
                s1 = Mathf.Clamp(Mathf.Max(forecastWired, _wiredRelicSupEnd), s0, s2);
                if (shots != null)
                    for (int i = s0; i < s1; i++)
                        if (shots[i].kind == SupportShotKind.HeavyCannon || shots[i].kind == SupportShotKind.Aftershock) { s1 = i; break; }
            }
            else if (_preTurnEndSupEnd >= s0)
            {
                s1 = Mathf.Clamp(_preTurnEndSupEnd, s0, s3);
                s2 = s1;
            }
            else if (firedCards == 0)
            {
                s1 = _powderPouchSupFired ? Mathf.Clamp(_wiredRelicSupEnd, s0, s3) : s0;
                s2 = s1;
            }
            else
            {
                int forecastWired = s0 + (lastOutcome != null ? Mathf.Max(0, lastOutcome.supportWiredShots) : 0);
                s1 = Mathf.Clamp(Mathf.Max(forecastWired, _wiredRelicSupEnd), s0, s3);
                s2 = s1;
            }
            _supPlayedIdx = s3;

            int supWiredHp = SumSupportHp(shots, s0, s1 - s0);
            int supAtkHitHp = SumSupportHp(shots, s1, s2 - s1);
            int supTurnEndHp = SumSupportHp(shots, s2, s3 - s2);
            int supTotalHp = supWiredHp + supAtkHitHp + supTurnEndHp;

            // 与ダメージは HP の差で見せる (固定ダメを含む)。 ターンの頭に見せた毒・ターン開始援護は差し引き、 出血・〈廃庭の霧吹き〉の毒・各段の援護射撃は別の演出で見せる。
            // 形態が変わって HP が戻った時は結果の値で (出血・毒も分けない)
            int before = _hasEnemyAtDecision ? _enemyAtDecision : (_enemyBefore - _poisonShown);
            _hasEnemyAtDecision = false;
            int dealt = before - _tr.enemyHPAfter;
            _bleedPending = _bleedSeen; _mistPending = _poisonSeen;
            if (dealt < 0 || (cm.IsCombatActive && cm.EnemyMaxHP != _enemyMaxBefore))
            {
                dealt = _tr.totalDamage + _tr.fixedDamage + supTotalHp;
                _bleedPending = _mistPending = 0;
            }
            if (!cm.IsCombatActive && _tr.playerHPAfter <= 0 && _tr.totalDamage + _tr.fixedDamage == 0 && supTotalHp == 0)
            {
                dealt = 0; _bleedPending = _mistPending = 0;      // ターンの頭で力尽きた (刻限など): 攻撃は出ていない
            }
            _bleedPending = Mathf.Clamp(_bleedPending, 0, dealt); dealt -= _bleedPending;
            _mistPending = Mathf.Clamp(_mistPending, 0, dealt); dealt -= _mistPending;
            int weaponDealt = Mathf.Max(0, dealt - supTotalHp);

            _queuedWeaponDealt = weaponDealt;
            _postWeaponSupStart = s1; _postWeaponSupCount = s2 - s1;
            _turnEndSupStart = s2; _turnEndSupCount = s3 - s2; _turnEndSupHp = supTurnEndHp;

            fx.FlushDot(); fx.FlushSupportVolley(); fx.SetEnemyHp(before, _enemyMaxBefore);
            _hitQ.Clear(); _combo.Clear(); _hasPendingNonCombo = false; _idleGapT = 0f; fx.ClearComboState();
            if (s1 > s0 && shots != null)
            {
                _supNext = SupNext.WeaponOrAfter;
                phase = P.Support; t = 0;
                fx.PlaySupportVolley(shots, s0, s1 - s0);
            }
            else StartWeaponOrAfter(cm);
            Touch();
        }

        private void StartWeaponOrAfter(CombatManager cm)
        {
            if (_queuedWeaponDealt > 0 && fx.EnemyHp > 0)
            {
                int wd = _queuedWeaponDealt;
                _queuedWeaponDealt = 0;
                fx.HitMultPct = cm.LastHitMultPct;
                QueueHits(cm, wd);
                var first = _hitQ.Dequeue();
                phase = P.PAttack;
                LaunchStrike(first, isContinuation: false);
            }
            else
            {
                _queuedWeaponDealt = 0;
                AfterPlayerAttack(cm);
            }
            Touch();
        }

        private void LaunchStrike(QueuedStrike st, bool isContinuation)
        {
            if (st.useCombo && st.trace != null)
            {
                bool nextKeepsBand = _hitQ.Count > 0 && _hitQ.Peek().useCombo
                                  && _hitQ.Peek().trace != null && _hitQ.Peek().trace.ItemStepCount > 0;
                _combo.StartStrike(
                    st.trace,
                    st.dmg,
                    st.hpDrop,
                    fx.EnemyHp,
                    fx.WeaponIndex,
                    st.isHologram,
                    keepOpenAfter: nextKeepsBand && st.trace.ItemStepCount > 0,
                    isContinuation: isContinuation,
                    startFrame: Time.frameCount,
                    fx: fx);
                fx.ComboUiActive = _combo.Active;
                fx.ComboHoldDeath = _combo.HoldsEnemyDeath;
                t = 0f;
                Touch();
                return;
            }
            _combo.Clear();
            fx.ComboUiActive = false;
            fx.ComboHoldDeath = false;
            fx.HitMultPct = st.hitMultPct;
            fx.PlayerAttack(fx.WeaponIndex, st.crit, st.dmg, st.isHologram, st.subHits);
            t = 0f;
            Touch();
        }

        private void HandleComboSkipInput()
        {
            if (!_combo.CanSkip) return;
            if (Game2DModal.Active || Game2DTutorial.Blocking || IsLethalParryBlocking) return;
            if (_lastButtonFrame == Time.frameCount) return;
            bool pressed = Input.GetMouseButtonDown(0)
                        || Input.GetKeyDown(KeyCode.Space)
                        || Input.GetKeyDown(KeyCode.Return)
                        || Input.GetKeyDown(KeyCode.KeypadEnter);
            if (!pressed) return;
            if (_combo.TrySkip(Time.frameCount, fx))
            {
                GameManager.ScreenUsedSpaceFrame = Time.frameCount;
                Game2DBattleLcd.SuppressEnemyPanelClick();
                Touch();
            }
        }

        /// <summary>見せる与ダメ dealt を積む。コンボ発動条件を満たす撃があれば各撃の <see cref="AttackComboTrace"/> を保持して青帯展開維持で連続再生し、
        /// 非発動の通常攻撃は従来どおり本体連撃・【再起動】各最大 1 回へ集約してテンポを保護する。</summary>
        private readonly List<(int dmg, bool crit, bool isReboot)> _hitsBuf = new List<(int, bool, bool)>(8);
        private readonly List<(int dmg, bool crit)> _mainHitsBuf = new List<(int, bool)>(8), _rebHitsBuf = new List<(int, bool)>(4);
        private readonly List<(int dmg, bool crit, bool isReboot, AttackComboTrace trace)> _comboHitsBuf = new List<(int, bool, bool, AttackComboTrace)>(8);
        private readonly List<int> _comboHpDropsBuf = new List<int>(8);

        private void QueueHits(CombatManager cm, int dealt)
        {
            var traces = ComboAttribution.LastTurnTraces;
            bool hasTraces = ComboAttribution.LastTurnNumber == cm.LastHitsTurn
                          && cm.LastHitsTurn == _tr.turnNumber
                          && traces != null
                          && traces.Count == cm.LastHits.Count
                          && traces.Count > 0;
            if (hasTraces)
            {
                _comboHitsBuf.Clear();
                bool anyCombo = false;
                for (int i = 0; i < cm.LastHits.Count; i++)
                {
                    var h = cm.LastHits[i];
                    if (h.dmg <= 0) continue;
                    bool reb = i < cm.LastHitReboots.Count && cm.LastHitReboots[i];
                    var tr = traces[i];
                    if (BattleComboDock.ShouldPlay(tr)) anyCombo = true;
                    _comboHitsBuf.Add((h.dmg, h.crit, reb, tr));
                }
                if (anyCombo && _comboHitsBuf.Count > 0)
                {
                    _comboHpDropsBuf.Clear();
                    int cSum = 0;
                    for (int i = 0; i < _comboHitsBuf.Count; i++)
                    {
                        _comboHpDropsBuf.Add(_comboHitsBuf[i].dmg);
                        cSum += _comboHitsBuf[i].dmg;
                    }
                    int cDiff = dealt - cSum;
                    if (cDiff > 0)
                    {
                        _comboHpDropsBuf[_comboHpDropsBuf.Count - 1] += cDiff;
                    }
                    else if (cDiff < 0)
                    {
                        int remCut = -cDiff;
                        for (int i = _comboHpDropsBuf.Count - 1; remCut > 0 && i >= 0; i--)
                        {
                            int cut = System.Math.Min(_comboHpDropsBuf[i], remCut);
                            _comboHpDropsBuf[i] -= cut;
                            remCut -= cut;
                        }
                    }

                    bool hasPrev = false, prevReboot = false, prevCrit = false, prevCombo = false;
                    for (int k = 0; k < _comboHitsBuf.Count; k++)
                    {
                        var e = _comboHitsBuf[k];
                        bool useCombo = BattleComboDock.ShouldPlay(e.trace);
                        int hpDrop = _comboHpDropsBuf[k];
                        if (!useCombo && hpDrop <= 0) continue;
                        int dispDmg = useCombo ? e.dmg : hpDrop;
                        float delay = 0f;
                        if (hasPrev)
                        {
                            if (e.isReboot && !prevReboot)
                                delay = useCombo ? 0.04f : fx.ComputeRebootGapSeconds(fx.WeaponIndex, prevCrit);
                            else if (!useCombo && !prevCombo)
                                delay = 0.04f;
                        }
                        int multPct = e.trace != null ? Mathf.RoundToInt(e.trace.finalMult * 100f) : cm.LastHitMultPct;
                        _hitQ.Enqueue(new QueuedStrike
                        {
                            dmg = dispDmg,
                            hpDrop = hpDrop,
                            hitMultPct = multPct,
                            crit = e.crit,
                            isHologram = e.isReboot,
                            useCombo = useCombo,
                            delayAfterIdle = delay,
                            subHits = new[] { (dispDmg, e.crit) },
                            trace = e.trace,
                        });
                        hasPrev = true; prevReboot = e.isReboot; prevCrit = e.crit; prevCombo = useCombo;
                    }
                    if (_hitQ.Count > 0) return;
                }
            }

            var hits = _hitsBuf; hits.Clear();
            if (cm.LastHitsTurn == _tr.turnNumber)
            {
                for (int i = 0; i < cm.LastHits.Count; i++)
                {
                    var h = cm.LastHits[i];
                    bool reb = i < cm.LastHitReboots.Count && cm.LastHitReboots[i];
                    if (h.dmg > 0) hits.Add((h.dmg, h.crit, reb));
                }
            }
            if (hits.Count == 0)
            {
                _hitQ.Enqueue(new QueuedStrike { dmg = dealt, hpDrop = dealt, hitMultPct = cm.LastHitMultPct, crit = _tr.isCritical, isHologram = false, delayAfterIdle = 0f, subHits = new[] { (dealt, _tr.isCritical) } });
                return;
            }
            int sum = 0; foreach (var h in hits) sum += h.dmg;
            int diff = dealt - sum;
            if (diff > 0)
            {
                int lastIdx = hits.Count - 1;
                hits[lastIdx] = (hits[lastIdx].dmg + diff, hits[lastIdx].crit, hits[lastIdx].isReboot);
            }
            for (int i = hits.Count - 1; diff < 0 && i >= 0; i--)
            {
                int cut = System.Math.Min(hits[i].dmg, -diff);
                hits[i] = (hits[i].dmg - cut, hits[i].crit, hits[i].isReboot);
                diff += cut;
            }

            int mainDmg = 0, rebDmg = 0;
            bool mainCrit = false, rebCrit = false;
            _mainHitsBuf.Clear(); _rebHitsBuf.Clear();
            foreach (var h in hits)
            {
                if (h.dmg <= 0) continue;
                if (h.isReboot) { rebDmg += h.dmg; rebCrit |= h.crit; _rebHitsBuf.Add((h.dmg, h.crit)); }
                else { mainDmg += h.dmg; mainCrit |= h.crit; _mainHitsBuf.Add((h.dmg, h.crit)); }
            }

            if (mainDmg > 0)
            {
                _hitQ.Enqueue(new QueuedStrike
                {
                    dmg = mainDmg, hpDrop = mainDmg, hitMultPct = cm.LastHitMultPct, crit = mainCrit, isHologram = false, delayAfterIdle = 0f,
                    subHits = _mainHitsBuf.ToArray()
                });
            }
            if (rebDmg > 0)
            {
                float gap = mainDmg > 0 ? fx.ComputeRebootGapSeconds(fx.WeaponIndex, mainCrit) : 0f;
                _hitQ.Enqueue(new QueuedStrike
                {
                    dmg = rebDmg, hpDrop = rebDmg, hitMultPct = cm.LastHitMultPct, crit = rebCrit, isHologram = true, delayAfterIdle = gap,
                    subHits = _rebHitsBuf.ToArray()
                });
            }
            if (_hitQ.Count == 0)
            {
                _hitQ.Enqueue(new QueuedStrike { dmg = dealt, hpDrop = dealt, hitMultPct = cm.LastHitMultPct, crit = _tr.isCritical, isHologram = false, delayAfterIdle = 0f, subHits = new[] { (dealt, _tr.isCritical) } });
            }
        }

        /// <summary>自分の攻撃の後: 攻撃命中時の援護 (〈腰だめの矢筒〉〈轟きの鉄球〉重砲撃) → 出血 → 〈廃庭の霧吹き〉の毒 を順に見せてから、 敵の攻撃か決着へ。</summary>
        private void AfterPlayerAttack(CombatManager cm)
        {
            if (_postWeaponSupCount > 0)
            {
                int st = _postWeaponSupStart, cnt = _postWeaponSupCount;
                _postWeaponSupCount = 0;
                var shots = LiveCtx?.supportShots;
                if (shots != null && fx.EnemyHp > 0)
                {
                    _supNext = SupNext.None;
                    phase = P.Support; t = 0;
                    fx.PlaySupportVolley(shots, st, cnt);
                    Touch();
                    return;
                }
            }
            if (_bleedPending > 0) { fx.DotTick(true, _bleedPending); _bleedPending = 0; phase = P.Dot; t = 0; Touch(); return; }
            if (_mistPending > 0) { fx.DotTick(false, _mistPending); _mistPending = 0; phase = P.Dot; t = 0; Touch(); return; }
            bool swappedNow = _tr.enemyHPAfter > _enemyMaxBefore || (cm.IsCombatActive && cm.EnemyMaxHP != _enemyMaxBefore);
            int maxNow = _turnEndSupCount > 0 && swappedNow ? _enemyMaxBefore : (cm.EnemyMaxHP > 0 ? cm.EnemyMaxHP : _enemyMaxBefore);
            int counterHold = cm.LastTurnEnemyAttacked && cm.LastTurnShieldCounterDamage > 0 ? cm.LastTurnShieldCounterDamage : 0;
            int preTurnEndHp = _turnEndSupCount > 0
                ? (swappedNow ? Mathf.Clamp(_turnEndSupHp, 1, Mathf.Max(1, maxNow)) : Mathf.Clamp(_tr.enemyHPAfter + _turnEndSupHp + counterHold, 1, Mathf.Max(1, maxNow)))
                : (counterHold > 0 ? Mathf.Clamp(_tr.enemyHPAfter + counterHold, 1, Mathf.Max(1, maxNow)) : _tr.enemyHPAfter);
            fx.SetEnemyHp(preTurnEndHp, maxNow);
            var lctx = LiveCtx;
            if (lctx != null) SyncEnemyShield(lctx.vescaShield, lctx.vescaShieldReflectRate);
            // ヴェスカの段が移った (〈連続実験〉・2026-11-15): ターン終了援護が無い時はここで形態移行の演出を流す (ターン終了援護で倒した場合は FinishTurnEnd へ送る)
            if (_turnEndSupCount <= 0 && cm.IsCombatActive && VescaStageMoved(cm)) { phase = P.PAttack; t = 0; Touch(); return; }
            if (!cm.IsCombatActive && (_turnEndSupCount <= 0 || _tr.playerHPAfter <= 0) && counterHold <= 0)
            {
                _turnEndSupCount = 0; _turnEndSupHp = 0;
                EndFight(cm);
            }
            else StartEnemyAttack(cm);
        }

        private void FinishTurnEnd(CombatManager cm)
        {
            _turnEndSupCount = 0; _turnEndSupHp = 0;
            playerHp = _tr.playerHPAfter;
            fx.SetEnemyHp(_tr.enemyHPAfter, cm.EnemyMaxHP > 0 ? cm.EnemyMaxHP : _enemyMaxBefore);
            var lctx = LiveCtx;
            if (lctx != null) SyncEnemyShield(lctx.vescaShield, lctx.vescaShieldReflectRate);
            else if (!cm.IsCombatActive) SyncEnemyShield(0, 0f);
            if (cm.IsCombatActive && VescaStageMoved(cm))
            {
                _supNext = SupNext.AfterEnemy;
                phase = P.Support; t = 0;
                Touch();
                return;
            }
            if (!cm.IsCombatActive) EndFight(cm);
            else { phase = P.ERoll; t = 0; }
            Touch();
        }

        /// <summary>敵攻撃・審判の炎の着弾フレームで致死救済 (蘇生・ラストスタンド・痛覚遮断剤) または真の死亡が起きていれば暗転演出へ入る。</summary>
        private bool TryStartLethalOutcomeAtImpact(CombatManager cm, bool fromFlame)
        {
            if (fx == null || GameHooks.BotDriving || Application.isBatchMode) return false;
            var revKind = LastStand.LastTriggeredKind;
            if (revKind != LastStand.RevivalKind.None)
            {
                int bMax = LastStand.LastTriggeredBeforeMaxHp > 0 ? LastStand.LastTriggeredBeforeMaxHp : playerMax;
                int aHp = LastStand.LastTriggeredAfterHp;
                int aMax = Mathf.Max(1, LastStand.LastTriggeredAfterMaxHp);
                LastStand.ClearLastTriggered();
                fx.StartLethalRevive(revKind, Mathf.Max(1, _hpBefore), bMax, aHp, aMax, () =>
                {
                    playerHp = _tr.playerHPAfter;
                    playerMax = Mathf.Max(1, GameManager.Instance?.Run?.playerMaxHP ?? aMax);
                    FinishTurnEnd(cm);
                });
                return true;
            }
            if (!cm.IsCombatActive && _tr.playerHPAfter <= 0 && !fx.LethalDeathCompleted && (fromFlame || _flameHp <= 0))
            {
                fx.StartLethalDeath(Mathf.Max(1, _hpBefore), playerMax, fromParryFail: false, () =>
                {
                    EndFight(cm);
                });
                return true;
            }
            return false;
        }

        private void StartEnemyAttack(CombatManager cm)
        {
            if (_skipEnemyAnimAfterParry)
            {
                _skipEnemyAnimAfterParry = false;
                playerHp = _tr.playerHPAfter;
                playerMax = Mathf.Max(1, GameManager.Instance?.Run?.playerMaxHP ?? playerMax);
                FinishTurnEnd(cm);
                return;
            }
            lastTaken = Mathf.Max(0, _hpBefore - _tr.playerHPAfter);
            _flameShown = false;
            // ボスの演出 (2026-11-14・#350〜#354): チャージのターン = チャージ (攻撃しない) / 大技のターン = 大技 / それ以外 = 通常攻撃 (王・シュヴァリエは技の絵)
            var kind = BossFx.KindOf(cm.CurrentEnemy?.id);
            // 審判官: このターンの軽減無視で減った HP (= 〈審判の炎〉) は攻撃の数字から外し、 炎の絵で出す (尽きたターンは炎を流さないので外さない)
            _flameHp = kind == BossFx.Kind.Judge && cm.IsCombatActive ? Mathf.Clamp((LiveCtx?.dbgChipToHp ?? 0) - _chipBefore, 0, lastTaken) : 0;
            lastTaken -= _flameHp;
            bool enemyAtk = cm.LastTurnEnemyAttacked && !down && !charging;
            bool isJg = enemyAtk && cm.LastTurnJustGuard && lastTaken <= 0;
            int counterDmg = enemyAtk ? cm.LastTurnShieldCounterDamage : 0;
            int hpAfterCounter = Mathf.Max(0, _tr.enemyHPAfter + (_turnEndSupCount > 0 ? _turnEndSupHp : 0));
            if (kind != BossFx.Kind.None && charging) fx.BossCharge(kind, _blazeStacks, lastTaken, tenyo);
            else if (kind != BossFx.Kind.None && heavyIn == 0 && !down) fx.BossHeavy(kind, _blazeStacks, lastTaken, tenyo, isJg, counterDmg, hpAfterCounter);      // ヴェスカ 3・4 段目は天与 (tenyo)
            else fx.EnemyAttack(lastTaken, down ? null : kind == BossFx.Kind.King ? "move-king-attack" : kind == BossFx.Kind.Chevalier ? "move-chev-thrust" : null, enemyAtk, isJg, counterDmg, hpAfterCounter, isHeavy: heavyIn == 0 && !down);      // ダウンのターンは攻撃しないので技の絵は出さない
            phase = P.EAttack; t = 0; _eHit = false; Touch();
        }

        // ── ボスの演出の契機 (2026-11-14) ──
        private int _blazeStacks, _chevPhase = -1;
        private bool _flameShown;
        private int _chipBefore, _flameHp;

        /// <summary>ターンの頭 (判断で止まった所): 大技の取り消し・〈灰の再生〉・ヴェスカの遺物・シュヴァリエの構え。 値は読むだけ。</summary>
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>[実機の確認用] 戦闘が始め直されたことにする (QaBattle.Restart が戦闘中に別の戦闘を始めた時)。
        /// 戦闘開始の知らせ (OnCombatStart) の購読は OnEnable の時に CombatManager があった時だけ張られるので、 それに頼らず次の Update で入り直す。</summary>
        public void QaNewCombat() { _combatSerial++; }
#endif

        private void TurnStartFx(CombatManager cm, int regen)
        {
            var kind = BossFx.KindOf(cm.CurrentEnemy?.id);
            if (kind == BossFx.Kind.None) return;
            var ctx = Ctx;
            // 烈炎の数 (王の絵の ash)。 業火のターンは撃つ前の数 = ここで読んだ値
            _blazeStacks = ctx != null ? (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.BlazeBrand.StackKey) : 0;
            // ダウン (または周期がずれた) で大技が来なくなった: 待機を止めて暗幕を戻す
            if (fx.BossIdling && (down || heavyIn != 0)) fx.BossCancel();
            // (2026-11-15〜 絵はここで読まない: 層の頭で全部読んである・FxLayerPreload)
            bool vesca = kind == BossFx.Kind.Vesca || kind == BossFx.Kind.VescaFinal;
            if (vesca && VescaStageMoved(cm)) { }      // 敵の行動の間に段が移った (裂け目など): ターンの頭で形態移行の演出 (流れは止めない)
            if (kind == BossFx.Kind.King && regen > 0) fx.PlayMove("move-king-regen");
            if (kind == BossFx.Kind.Chevalier)
            {
                int ph = ItemSystem.PassiveSkills.Effects.SaintGeorgesPhases.PhaseOf(ctx);
                if (_chevPhase > 0 && ph > 0 && ph != _chevPhase) fx.PlayMove("move-chev-stance");
                _chevPhase = ph;
            }
            // 遺物は ctx から読む (2026-11-14 修正): 最初の判断が振り直しの時、 その予告は仮組み (CombatManager.Mechanics.cs の振り直しの予告) で
            //   drawnRelics を持たない (null)。 人が振り直せるターンはほぼ毎ターンこの形なので、 予告から読むと遺物の絵が一度も出なかった。
            //   抽選 (RelicScholar・OnTurnStart) は最初の判断より前に済んでいて、 ctx.vescaDrawnRelics は毎ターンの頭に作り直される
            var relics = ctx?.vescaDrawnRelics;
            if ((kind == BossFx.Kind.Vesca || kind == BossFx.Kind.VescaFinal) && relics != null && relics.Count > 0)
            {
                // 抽選された遺物: 種類 (攻撃 / 防御 / 妨害) で汎用の 3 本を出し分ける。 2 枚の時は続けて流す。
                // 種類は遺物の表 (VescaRelicPool.All の role) を名前で引く (名前を綴りで切らない)。 天与の 3 品の絵は、 遺物が 2026-08-16 に廃止されているので掛けない
                float at = 0f;
                foreach (var name in relics)
                {
                    var r = ItemSystem.PassiveSkills.Effects.VescaRelicPool.All.Find(x => x.name == name);
                    string sheet = r == null ? null : r.role == "攻撃" ? "move-relic-strike" : r.role == "防御" ? "move-relic-guard" : r.role == "妨害" ? "move-relic-hex" : null;
                    if (sheet == null) continue;
                    fx.PlayMove(sheet, at); at += Game2DBattleFx.MoveDuration(sheet);
                }
            }
        }

        private int _vescaStage;

        /// <summary>ヴェスカの段が、 前に見た段より進んでいたら、 形態移行の演出を流して true (1→2・2→3 = 砕ける / 3→4 = 信号が切れる)。</summary>
        private bool VescaStageMoved(CombatManager cm)
        {
            int st = BossIds.VescaStageOf(cm.CurrentEnemy?.id);
            if (st <= 0 || _vescaStage <= 0 || st <= _vescaStage) { if (st > 0) _vescaStage = st; return false; }
            _vescaStage = st;
            _displayedEnemy = cm.CurrentEnemy;
            fx.VescaTransition(st == 4, BattleBackdrops.NameForCurrent(cm.CurrentEnemy?.id), cm.CurrentEnemy?.id);      // 4 段へは信号が切れた所で背景も替える
            fx.SetEnemyHp(cm.EnemyHP, cm.EnemyMaxHP);
            return true;
        }

        private void EndFight(CombatManager cm)
        {
            _combo.Clear(); _hitQ.Clear(); _hasPendingNonCombo = false; _idleGapT = 0f;
            if (fx != null) fx.ClearComboState();
            // 戦闘を閉じた後の CombatManager の HP は戦闘の外の値に戻っているので、 最後のターンの結果で見せる
            playerHp = _tr.playerHPAfter;
            bool won = playerHp > 0;
            if (!won)
            {
                if (fx != null && !fx.LethalDeathCompleted && !GameHooks.BotDriving && !Application.isBatchMode)
                {
                    fx.StartLethalDeath(Mathf.Max(1, _hpBefore), Mathf.Max(1, playerMax), fromParryFail: false, () =>
                    {
                        CompleteDefeatToRunEnd();
                    });
                    phase = P.Lost; t = 0f; Touch();
                    return;
                }
                phase = P.Lost; t = 0f; Touch();
                CompleteDefeatToRunEnd();
                return;
            }
            phase = P.Won; t = 0f; Game2DSfx.Play("victory"); Touch();
        }

        private static void CompleteDefeatToRunEnd()
        {
            var gm = GameManager.Instance;
            if (!GameHooks.BotDriving && !Application.isBatchMode && gm != null && gm.CurrentPhase == GameManager.GamePhase.BattleResult)
                gm.ConfirmBattleResult();
        }

        /// <summary>装備中の武器 → 演出の武器の絵。 品名ではなく items.json の family / tier で選ぶ (id から構造を読まない・#130)。
        /// 竜閃 (family を持たない) は <see cref="ItemIds.Ryusen"/> で判定する。 当たる行が無ければ先頭 (剣)。</summary>
        private static int WeaponIndexOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return 0;
            int wi;
            if (id == ItemIds.Ryusen) wi = Game2DBattleFx.IndexOf(null, 0, true);
            else
            {
                var data = ItemSystem.ItemDatabase.Instance?.GetItem(id);
                wi = data != null ? Game2DBattleFx.IndexOf(data.family, data.tier, false) : -1;
            }
            return wi >= 0 ? wi : 0;
        }
    }
}
