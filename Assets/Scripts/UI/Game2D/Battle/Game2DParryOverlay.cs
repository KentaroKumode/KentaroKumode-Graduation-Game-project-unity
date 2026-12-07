using CombatSystem;
using GameLoop;
using UnityEngine;

namespace UI.Game2D.Battle
{
    /// <summary>
    /// [2026-11-26] 致死パリィのタイミング判定オーバーレイ。
    /// CombatManager が TurnPauseKind.LethalParry で停止している間だけ表示し、
    /// 約 0.60 秒の予兆タメで外円が目標円へ縮む演出を出す。
    /// 入力は最初の 1 回のみ有効（早押し即失敗＝連打無効）。左クリック / Space / Enter 対応。
    /// </summary>
    public class Game2DParryOverlay : MonoBehaviour
    {
        private static Game2DParryOverlay _inst;

        /// <summary>致死パリィオーバーレイが表示・入力受付中（結果フィードバック中を含む）の間 true。</summary>
        public static bool Active => _inst != null && _inst._active;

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
        private float _elapsed;
        private float _windowSec;
        private int _windowFrames;
        private int _succSoFar;
        private bool _resolved;
        private bool _resultOk;
        private float _feedbackLeft;
        private Texture2D _whiteTex;
        private GUIStyle _labelStyle;
        private string _promptText;
        private string _resultText;

        private const float FeedbackSeconds = 0.35f;
        private const float MaxDeltaSec = 0.05f;

        private void Awake()
        {
            _inst = this;
            _sim = GetComponent<Game2DBattleSim>();
        }

        private void OnEnable()
        {
            _inst = this;
        }

        private void OnDisable()
        {
            ClearState();
            if (_inst == this) _inst = null;
        }

        private void OnDestroy()
        {
            ClearState();
            if (_inst == this) _inst = null;
            if (_whiteTex != null) { Destroy(_whiteTex); _whiteTex = null; }
        }

        private void ClearState()
        {
            _active = false;
            _resolved = false;
            _resultOk = false;
            _elapsed = 0f;
            _feedbackLeft = 0f;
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
            float dt = Mathf.Min(Time.unscaledDeltaTime, MaxDeltaSec);

            if (_active && Input.GetKeyDown(KeyCode.Space))
                GameManager.ScreenUsedSpaceFrame = Time.frameCount;

            if (_feedbackLeft > 0f)
            {
                _feedbackLeft -= dt;
                if (_feedbackLeft <= 0f)
                {
                    bool ok = _resultOk;
                    ClearState();
                    if (cm != null && cm.PendingDecision?.kind == TurnPauseKind.LethalParry)
                    {
                        cm.AnswerLethalParry(ok);
                        _sim?.OnLethalParryResolved(cm);
                    }
                }
                return;
            }

            if (p != null && p.kind == TurnPauseKind.LethalParry)
            {
                if (!_active)
                {
                    _active = true;
                    _resolved = false;
                    _resultOk = false;
                    _elapsed = 0f;
                    _windowFrames = Mathf.Max(1, p.parryWindowFrames);
                    _windowSec = Mathf.Max(1f / 60f, p.parryWindowSeconds);
                    _succSoFar = p.parrySuccessCountSoFar;
                    _promptText = $"PARRY! ({_windowFrames}f)";
                    Game2DModal.LockScreenInput(this);
                    // 配線確定のクリック / Space と同一フレームで誤爆して即 MISS にならないよう、開始フレームは入力を読まない
                    return;
                }

                _elapsed += dt;
                float target = LethalParry.CueDurationSeconds;
                float halfWin = _windowSec * 0.5f;

                bool pressed = _elapsed >= 0.08f && (Input.GetMouseButtonDown(0) || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter));
                if (pressed && !_resolved)
                {
                    // 最初の 1 回のみ有効（早押し即失敗＝連打無効）
                    float diff = Mathf.Abs(_elapsed - target);
                    Finish(diff <= halfWin);
                }
                else if (!_resolved && _elapsed > target + halfWin)
                {
                    Finish(false);
                }
            }
            else if (_active)
            {
                ClearState();
            }
        }

        private void Finish(bool ok)
        {
            _resolved = true;
            _resultOk = ok;
            _resultText = ok ? $"PARRY!!  〈決死〉+{LethalParry.DesperateBonusPct(_succSoFar + 1)}%" : "MISS...";
            _feedbackLeft = FeedbackSeconds;
            Game2DSfx.Play(ok ? "decide" : "ui_cancel");
        }

        private void EnsureTex()
        {
            if (_whiteTex != null) return;
            _whiteTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            _whiteTex.SetPixel(0, 0, Color.white);
            _whiteTex.Apply();
        }

        private void OnGUI()
        {
            if (!_active) return;
            EnsureTex();

            float sw = Screen.width, sh = Screen.height;
            float cx = sw * 0.5f, cy = sh * 0.48f;
            float targetR = Mathf.Min(sw, sh) * 0.11f;
            float startR = targetR * 2.8f;

            // 暗幕
            GUI.color = new Color(0f, 0f, 0f, 0.52f);
            GUI.DrawTexture(new Rect(0, 0, sw, sh), _whiteTex);

            if (_labelStyle == null)
            {
                _labelStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            }

            if (!_resolved)
            {
                float tNorm = Mathf.Clamp01(_elapsed / LethalParry.CueDurationSeconds);
                float curR = Mathf.Lerp(startR, targetR, tNorm);
                float halfWin = _windowSec * 0.5f;
                bool inZone = Mathf.Abs(_elapsed - LethalParry.CueDurationSeconds) <= halfWin;

                // 目標円（ターゲット）
                DrawRing(cx, cy, targetR, 4f, inZone ? new Color(1f, 0.92f, 0.35f, 1f) : new Color(0.95f, 0.35f, 0.30f, 0.9f));
                // 縮むリング
                DrawRing(cx, cy, curR, 5f, inZone ? new Color(1f, 1f, 0.65f, 1f) : new Color(1f, 0.85f, 0.55f, 0.95f));

                _labelStyle.fontSize = Mathf.Max(18, (int)(sh * 0.032f));
                GUI.color = Color.white;
                GUI.Label(new Rect(cx - 220, cy - targetR - 56, 440, 40), _promptText, _labelStyle);
                _labelStyle.fontSize = Mathf.Max(13, (int)(sh * 0.020f));
                GUI.color = new Color(0.9f, 0.9f, 0.9f, 0.85f);
                GUI.Label(new Rect(cx - 220, cy + targetR + 18, 440, 32), "クリック / Space / Enter（1回のみ）", _labelStyle);
            }
            else
            {
                _labelStyle.fontSize = Mathf.Max(26, (int)(sh * 0.052f));
                GUI.color = _resultOk ? new Color(1f, 0.92f, 0.35f, 1f) : new Color(0.95f, 0.30f, 0.30f, 1f);
                GUI.Label(new Rect(cx - 280, cy - 30, 560, 60), _resultText, _labelStyle);
            }
            GUI.color = Color.white;
        }

        private void DrawRing(float cx, float cy, float radius, float thickness, Color col)
        {
            GUI.color = col;
            const int segs = 48;
            for (int i = 0; i < segs; i++)
            {
                float a = (i / (float)segs) * Mathf.PI * 2f;
                float x = cx + Mathf.Cos(a) * radius;
                float y = cy + Mathf.Sin(a) * radius;
                GUI.DrawTexture(new Rect(x - thickness * 0.5f, y - thickness * 0.5f, thickness, thickness), _whiteTex);
            }
        }
    }
}
