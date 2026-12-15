using CombatSystem;
using GameLoop;
using UnityEngine;

namespace UI.Game2D.Battle
{
    /// <summary>
    /// 致死パリィの入力・進行コントローラ (描画はすべて <see cref="Game2DBattleFx"/> 液晶 480×270 の 2×2 dot 演出へ委譲・旧 OnGUI 撤去)。
    /// <list type="bullet">
    /// <item>敵の攻撃予備動作〜突進 (0.48s) をライブ舞台で再生し、着弾フレームで初めて純黒暗転 + 2×2 dot Bayer 閃光パリィへ移行する。</item>
    /// <item>成功時は 2×2 曲線弾き斬撃 → 戦闘復帰。失敗時は即座に本体を解決し、救済発動なら拡大 K5b 液体バー蘇生 / ラストスタンド裂断、救済無しなら血痕死亡 → 敗北リザルト重畳へ直結する。</item>
    /// </list>
    /// </summary>
    public class Game2DParryOverlay : MonoBehaviour
    {
        private static Game2DParryOverlay _inst;

        /// <summary>致死パリィ〜後続の暗転演出 (成功復帰・蘇生・血痕死亡) が進行中の間 true。</summary>
        public static bool Active => _inst != null && (_inst._active || (_inst._sim != null && _inst._sim.fx != null && _inst._sim.fx.IsLethalSceneActive));

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            if (_inst != null)
            {
                _inst._active = false;
                Game2DModal.UnlockScreenInput(_inst);
            }
            _inst = null;
        }

        private Game2DBattleSim _sim;
        private bool _active;
        private bool _cueStarted;
        private bool _parryGateChecked;
        private bool _resolved;
        private float _elapsed;
        private float _windowSec;
        private int _windowFrames;
        private int _succSoFar;
        private int _hpBeforeParry;
        private int _maxHpBeforeParry;

        private const float MaxDeltaSec = 0.05f;

        private void Awake()
        {
            _inst = this;
            _sim = GetComponent<Game2DBattleSim>();
        }

        private void OnEnable() { _inst = this; }

        private void OnDisable()
        {
            ClearState();
            if (_inst == this) _inst = null;
        }

        private void OnDestroy()
        {
            ClearState();
            if (_inst == this) _inst = null;
        }

        private void ClearState()
        {
            _active = false;
            _cueStarted = false;
            _parryGateChecked = false;
            _resolved = false;
            _elapsed = 0f;
            Game2DModal.UnlockScreenInput(this);
        }

        private void Update()
        {
            if (Application.isBatchMode || GameHooks.BotDriving)
            {
                if (_active) ClearState();
                return;
            }
            var cm = CombatManager.Instance;
            var p = cm != null ? cm.PendingDecision : null;
            var fx = _sim != null ? _sim.fx : null;
            float dt = Mathf.Min(Time.unscaledDeltaTime, MaxDeltaSec);

            if (_active && Input.GetKeyDown(KeyCode.Space))
                GameManager.ScreenUsedSpaceFrame = Time.frameCount;

            // 決着済み (成功斬撃 / 蘇生 / 血痕死亡の演出中) は Game2DBattleFx 側の完了コールバックを待つ
            if (_resolved)
            {
                if (fx == null || !fx.IsLethalSceneActive) ClearState();
                return;
            }

            if (p != null && p.kind == TurnPauseKind.LethalParry)
            {
                if (!_active)
                {
                    _active = true;
                    _cueStarted = false;
                    _parryGateChecked = false;
                    _resolved = false;
                    _elapsed = 0f;
                    _windowFrames = Mathf.Max(1, p.parryWindowFrames);
                    _windowSec = Mathf.Max(1f / 60f, p.parryWindowSeconds);
                    _succSoFar = p.parrySuccessCountSoFar;
                    _hpBeforeParry = cm != null ? Mathf.Max(1, cm.PlayerHP) : 1;
                    _maxHpBeforeParry = cm != null ? Mathf.Max(1, cm.PlayerMaxHP) : 1;
                    Game2DModal.LockScreenInput(this);
                    if (fx != null)
                        fx.StartLethalParry(_windowFrames, _windowSec, LethalParry.CueDurationSeconds, LethalParry.DesperateBonusPct(_succSoFar + 1));
                    return;
                }

                // 敵の突進アニメーション (0.48s) が着弾フレームに達するまで入力時計を動かさない (暗転タイミング厳守)
                if (fx != null && !fx.ParryImpactReached)
                    return;

                // 初回致死パリィ瞬間ゲート: 着弾暗転直後・収束閃光カウント開始前に 1 頁手引きを差し込む
                // 閉じ操作フレームまで Game2DTutorial.Blocking が入力を完全遮断し、次フレームから t=0 で開始する
                if (!_cueStarted)
                {
                    if (!_parryGateChecked)
                    {
                        _parryGateChecked = true;
                        if (Game2DTutorial.TryOpenParryGate())
                        {
                            fx?.SyncParryCueProgress(0f);
                            return;
                        }
                    }
                    if (Game2DTutorial.Blocking)
                    {
                        fx?.SyncParryCueProgress(0f);
                        return;
                    }
                    _cueStarted = true;
                    _elapsed = 0f;
                    fx?.SyncParryCueProgress(0f);
                    return;
                }

                if (Game2DTutorial.Blocking)
                    return;

                _elapsed += dt;
                fx?.SyncParryCueProgress(_elapsed);
                float target = LethalParry.CueDurationSeconds;
                float halfWin = _windowSec * 0.5f;

                bool pressed = _elapsed >= 0.04f && (Input.GetMouseButtonDown(0) || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter));
                if (pressed)
                {
                    float diff = Mathf.Abs(_elapsed - target);
                    ResolveParry(cm, fx, diff <= halfWin);
                }
                else if (_elapsed > target + halfWin)
                {
                    ResolveParry(cm, fx, false);
                }
            }
            else if (_active)
            {
                ClearState();
            }
        }

        private void ResolveParry(CombatManager cm, Game2DBattleFx fx, bool ok)
        {
            _resolved = true;
            if (ok)
            {
                int bonusPct = LethalParry.DesperateBonusPct(_succSoFar + 1);
                if (fx != null)
                {
                    fx.PlayLethalParrySuccess(bonusPct, () =>
                    {
                        ClearState();
                        if (cm != null && cm.PendingDecision?.kind == TurnPauseKind.LethalParry)
                        {
                            cm.AnswerLethalParry(true);
                            _sim?.OnLethalParryResolved(cm, skipEnemyAnim: true);
                        }
                    });
                }
                else
                {
                    ClearState();
                    if (cm != null && cm.PendingDecision?.kind == TurnPauseKind.LethalParry)
                    {
                        cm.AnswerLethalParry(true);
                        _sim?.OnLethalParryResolved(cm, skipEnemyAnim: true);
                    }
                }
                return;
            }

            // パリィ失敗: 暗転を維持したまま本体を解決し、救済 (蘇生・ラストスタンド・痛覚遮断剤) か真の死亡 (血痕破断) へ直結する
            LastStand.ClearLastTriggered();
            if (cm != null && cm.PendingDecision?.kind == TurnPauseKind.LethalParry)
                cm.AnswerLethalParry(false);

            var revKind = LastStand.LastTriggeredKind;
            int afterHp = LastStand.LastTriggeredAfterHp;
            int afterMax = LastStand.LastTriggeredAfterMaxHp;
            int beforeMax = LastStand.LastTriggeredBeforeMaxHp > 0 ? LastStand.LastTriggeredBeforeMaxHp : _maxHpBeforeParry;
            LastStand.ClearLastTriggered();

            if (fx != null && revKind != LastStand.RevivalKind.None)
            {
                fx.StartLethalRevive(revKind, _hpBeforeParry, beforeMax, afterHp, Mathf.Max(1, afterMax), () =>
                {
                    ClearState();
                    _sim?.OnLethalParryResolved(cm, skipEnemyAnim: true);
                });
                return;
            }

            var tr = cm?.LastInteractiveResult;
            bool dead = cm != null && !cm.IsCombatActive && ((tr.HasValue ? tr.Value.playerHPAfter : cm.PlayerHP) <= 0);
            if (fx != null && dead)
            {
                fx.StartLethalDeath(_hpBeforeParry, _maxHpBeforeParry, fromParryFail: true, () =>
                {
                    ClearState();
                    _sim?.OnLethalParryResolved(cm, skipEnemyAnim: true);
                });
                return;
            }

            ClearState();
            _sim?.OnLethalParryResolved(cm, skipEnemyAnim: true);
        }
    }
}
