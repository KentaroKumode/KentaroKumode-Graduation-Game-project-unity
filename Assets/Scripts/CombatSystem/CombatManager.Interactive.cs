using System.Collections.Generic;
using UnityEngine;

namespace CombatSystem
{
    /// <summary>人が操作するターンが止まっている判断の種類。</summary>
    public enum TurnPauseKind
    {
        /// <summary>振り直すか (全ダイス・充電を払う)。 <see cref="CombatManager.AnswerReroll"/> で答える。</summary>
        Reroll,
        /// <summary>配線 (出目 → 場の端子)。 <see cref="CombatManager.AnswerWiringSlots"/> で答える。</summary>
        Wiring,
        /// <summary>[2026-11-26] 致死パリィのタイミング判定。 <see cref="CombatManager.AnswerLethalParry"/> で答える。</summary>
        LethalParry,
    }

    /// <summary>人が操作するターンの「止まっている所」。 画面はこれを読んで出目・予告を出し、 答えを CombatManager へ返す。
    /// 中の配列はターンの途中の値そのもの (コピーではない) なので、 画面からは書き換えないこと。</summary>
    public sealed class TurnPause
    {
        public TurnPauseKind kind;
        /// <summary>今の出目 (添字 = ダイス番号)。</summary>
        public int[] playerDice;
        /// <summary>どの面に止まったか (出目パーツの判定用。 −1 = 面から降りている)。 null あり。</summary>
        public int[] playerFaceIdx;
        /// <summary>予告。 リロール中は敵ダイスの素の合計で組んだ近似 (配線の時に確定値へ組み直される)。</summary>
        public MutualTurnTelegraph tele;
        /// <summary>リロールの判断のとき: 振り直すと払う充電 (常に 0・互換用)。</summary>
        public int rerollCost;
        /// <summary>リロールの判断のとき: この戦闘の残り無料振り直し回数。</summary>
        public int rerollsLeft;

        /// <summary>端子の山札 (ADR-0014): 場の端子 (常設 + 手札) の名前。 振り直しの判断の時も配線の時も入っている
        /// (手札は振り直しでは変わらない・規則 6)。 書き換えないこと。</summary>
        public List<string> board;
        /// <summary>端子の見積もりに要る盤面 (画面が挿し方の結果を先に見せるのに使う)。 振り直しの判断の時は、 予告の近似の敵の攻撃で組む。</summary>
        public TerminalEnv terminalEnv;
        /// <summary>端子の戦闘中の状態 (溜まり・連続)。 見積もりは Clone した写しに掛けること。</summary>
        public TerminalBattleState terminalState;

        // ===== 答え (CombatManager が読む) =====
        internal bool reroll;
        /// <summary>目利きの賽 (ADR-0015): 振り直す時に残す目の添字 (−1 = 全部振る)。 目利きの賽を持たない時は読まない。</summary>
        internal int rerollKeep = -1;
        internal int[] slots;
        /// <summary>〈影写し〉〈火葬の剣〉〈有効活用〉の対象 (添字 = その端子の場の位置・値 = 対象の場の位置・−1 = 選ばない)。 null あり。</summary>
        internal int[] targets;
        /// <summary>手札の規則 Pick: 次のターンも手札に残す印 (添字 = 場の位置)。 null = 何も残さない。</summary>
        internal bool[] keep;
        /// <summary>〈二股の導線〉【再起動】の対象 (場の添字・<see cref="ChargeCore.RebootNone"/> = しない) / 〈雷鳴の太鼓〉【オーバークロック】を使う。</summary>
        internal int reboot = ChargeCore.RebootNone;
        internal bool overclock;
        /// <summary>撃の順 (2026-11-25): 出目ごとの挿した順 (<see cref="WiringPlan.plugRank"/> と同じ)。 null = 場の順。</summary>
        internal int[] plugRank;
        /// <summary>[2026-11-26] 致死パリィ: 猶予フレーム数 (60fps換算) / 猶予秒数 / これまでのラン内成功回数 / 判定結果。</summary>
        public int parryWindowFrames;
        public float parryWindowSeconds;
        public int parrySuccessCountSoFar;
        internal bool parrySucceeded;

        internal void Set(TurnPauseKind k, int[] dice, int[] faceIdx, MutualTurnTelegraph t)
        {
            kind = k; playerDice = dice; playerFaceIdx = faceIdx; tele = t;
            rerollCost = 0; rerollsLeft = 0; reroll = false; rerollKeep = -1; slots = null; targets = null; keep = null; board = null; terminalEnv = default; terminalState = null;
            reboot = ChargeCore.RebootNone; overclock = false; plugRank = null;
            parryWindowFrames = 0; parryWindowSeconds = 0f; parrySuccessCountSoFar = 0; parrySucceeded = false;
        }

        internal void SetLethalParry(int windowFrames, float windowSeconds, int successCountSoFar)
        {
            kind = TurnPauseKind.LethalParry;
            parryWindowFrames = windowFrames;
            parryWindowSeconds = windowSeconds;
            parrySuccessCountSoFar = successCountSoFar;
            parrySucceeded = false;
        }
    }

    /// <summary>CombatManager: 人が操作するターン。 <see cref="ExecuteTurn"/> (方策が決める) と同じ本体を、 判断の所で止めながら進める。
    ///
    /// <para>使い方: <see cref="BeginInteractiveTurn"/> → <see cref="PendingDecision"/> を読んで画面に出す →
    /// <see cref="AnswerReroll"/> / <see cref="AnswerWiringSlots"/> で答える → 判断が無くなったらターンが解決し、
    /// <see cref="OnTurnEnd"/> が鳴る (結果は <see cref="LastInteractiveResult"/>)。</para></summary>
    public partial class CombatManager
    {
        /// <summary>止まる側の経路か。 イテレーターの中だけが読む (方策の経路では常に false = 一度も止まらない)。</summary>
        private bool _interactiveTurn;
        private IEnumerator<TurnPause> _activeTurn;
        private readonly TurnPause _pause = new TurnPause();
        /// <summary>ターンの本体が最後に書く結果。</summary>
        private TurnResult _stepResult;

        /// <summary>人の判断待ちで止まっているか。</summary>
        public bool IsAwaitingDecision => _activeTurn != null;

        /// <summary>止まっている判断 (無ければ null)。</summary>
        public TurnPause PendingDecision => _activeTurn != null ? _pause : null;

        /// <summary>人が操作したターンの直近の結果。</summary>
        public TurnResult? LastInteractiveResult { get; private set; }

        /// <summary>人が操作するターンを始める。 最初の判断で止まれば true (判断なしで解決したターンなら false)。</summary>
        public bool BeginInteractiveTurn()
        {
            if (!isCombatActive) { Debug.LogError("[CombatManager] No active combat!"); return false; }
            if (_activeTurn != null) return true;
            TurnStartVescaPrevEnemy = null;
            TurnStartVescaPrevHp = 0;
            TurnStartVescaPrevMaxHp = 0;
            _interactiveTurn = true;
            _activeTurn = ExecuteTurnMutualSteps();
            return Advance();
        }

        /// <summary>リロールの判断に答える。 true = 振り直す (払えなければ振らずに配線へ進む)。
        /// keepDie = 目利きの賽を持つ時に残す目の添字 (−1 = 全部振る・目利きの賽を持たなければ読まない)。</summary>
        public void AnswerReroll(bool reroll, int keepDie = -1)
        {
            if (_activeTurn == null || _pause.kind != TurnPauseKind.Reroll) return;
            _pause.reroll = reroll;
            _pause.rerollKeep = keepDie;
            Advance();
        }

        /// <summary>端子の山札 (ADR-0014) の配線に答える。 出目ごとの挿し先 (場の端子の添字・−1 = 挿さない)。 規則に合わない挿し方は挿さなかった扱いになる。
        /// targets = 〈影写し〉〈火葬の剣〉〈有効活用〉の対象 (添字 = その端子の場の位置・値 = 対象の場の位置)。 null / −1 / 候補でない対象は左端の候補。
        /// keep = 手札の規則 Pick の、 次のターンも手札に残す印 (添字 = 場の位置・null = 何も残さない)。 BOT の WiringPlan.keep と同じ口。
        /// reboot / overclock = 充電のコアアクション (〈二股の導線〉の再起動の対象・〈雷鳴の太鼓〉のオーバークロック・品が無ければ無視)。
        /// plugRank = 出目ごとの挿した順 (撃の順・2026-11-25・BOT の WiringPlan.plugRank と同じ口)。 null = 場の順。</summary>
        public void AnswerWiringSlots(int[] slots, int[] targets = null, bool[] keep = null, int reboot = ChargeCore.RebootNone, bool overclock = false, int[] plugRank = null)
        {
            if (_activeTurn == null || _pause.kind != TurnPauseKind.Wiring) return;
            _pause.slots = slots; _pause.targets = targets; _pause.keep = keep; _pause.reboot = reboot; _pause.overclock = overclock; _pause.plugRank = plugRank;
            Advance();
        }

        /// <summary>[2026-11-26] 致死パリィの判定結果 (成功=true / 失敗=false) を返してターンを進める。</summary>
        public void AnswerLethalParry(bool succeeded)
        {
            if (_activeTurn == null || _pause.kind != TurnPauseKind.LethalParry) return;
            _pause.parrySucceeded = succeeded;
            Advance();
        }

        /// <summary>次の判断まで進める。 止まれば true、 ターンが解決したら false。</summary>
        private bool Advance()
        {
            if (_activeTurn.MoveNext()) return true;
            _activeTurn = null;
            _interactiveTurn = false;
            LastInteractiveResult = _stepResult;
            return false;
        }

        /// <summary>目利きの賽 (ADR-0015): keep を除いた添字 (keep が範囲外なら全部)。</summary>
        public static int[] AllDiceIndexExcept(int n, int keep)
        {
            if (keep < 0 || keep >= n) return AllDiceIndex(n);
            var a = new int[n - 1];
            for (int i = 0, j = 0; i < n; i++) if (i != keep) a[j++] = i;
            return a;
        }

        private static int[] AllDiceIndex(int n)
        {
            var a = new int[n];
            for (int i = 0; i < n; i++) a[i] = i;
            return a;
        }
    }
}
