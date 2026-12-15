using System;
using System.Collections.Generic;
using GameLoop;
using UnityEngine;

namespace UI.Game2D.Battle
{
    /// <summary>
    /// 致死着弾フレーム暗転・厳密 <c>2×2</c> dot Bayer 閃光の致死パリィ・拡大液体 HP バー (K5b 2×2) での蘇生／ラストスタンド裂断・
    /// 血痕死亡 (2f 反転 → 0.14s スナップ破断 → 1.00s 無音ホールド) → 敗北リザルト直接重畳へのハンドオフを一元描画する。
    /// </summary>
    public partial class Game2DBattleFx
    {
        public enum LethalMode
        {
            None,
            ParryLunge,
            ParryCue,
            ParrySuccess,
            Revive,
            Death,
        }

        private const int LethalHpOx = (W - Game2DLiquidHpBar.EnlargedW) / 2; // 112
        private const int LethalHpOy = 124;
        private const int LethalCx = EX, LethalCy = 136;
        private const int LethalCx2 = LethalCx / 2, LethalCy2 = LethalCy / 2; // 120, 68 (厳密 2×2 cell 座標)
        private const int ParryTitleY = 34;
        private const int LethalBarCy = LethalHpOy + Game2DLiquidHpBar.EnlargedH / 2; // 142
        private const float ParryLungeDur = 0.48f;
        private const float ParrySuccessDur = 0.88f;
        private const float DeathHoldEnd = 1.18f; // 0.04s inversion + 0.14s snap + 1.00s stark hold

        private static readonly Color32 CMidnight = new Color32(5, 4, 14, 255);
        private static readonly Color32 CBlood    = new Color32(196, 20, 24, 255);
        private static readonly Color32 CBloodHi  = new Color32(236, 46, 44, 255);
        private static readonly Color32 CWhiteHot = new Color32(255, 252, 244, 255);
        private static readonly Color32 CGoldOut  = new Color32(255, 198, 66, 255);
        private static readonly Color32 CGoldMid  = new Color32(255, 248, 198, 255);
        private static readonly Color32 CAmberOut = new Color32(240, 120, 48, 255);

        private LethalMode _lethalMode = LethalMode.None;
        private float _lethalT;
        private int _lethalFi;
        private float _parryCueElapsed, _parryCueTotal, _parryWindowSec;
        private int _parryWindowFrames, _parryDesperatePct;

        private LastStand.RevivalKind _reviveKind;
        private int _revBeforeHp, _revBeforeMax, _revAfterHp, _revAfterMax;
        private string _revItemId, _revLabel;
        private Game2DLiquidHpBar.SloshState _lethalLiquid;
        private float _deathPreDrainDur;
        private Action _onLethalComplete;

        private struct DustShard2x
        {
            public float x, y, vx, vy, delay, age, life;
            public Color32 col;
        }
        private readonly List<DustShard2x> _lethalShards = new List<DustShard2x>(256);
        private bool _lethalShatterSpawned;
        private bool _lethalCutSfxDone;
        private bool _deathHandoffSent;

        /// <summary>致死演出 (敵突進・暗転パリィ・蘇生・血痕死亡) が進行中か (死亡ハンドオフ待ち中は操作解放のため false)。</summary>
        public bool IsLethalSceneActive => _lethalMode != LethalMode.None && !_deathHandoffSent;
        /// <summary>致死暗転フレームの描画を継続中か (死亡ハンドオフ後も Game2DRunEndView が覆うまで血痕フレームを保持し、戦闘画面の 1f チラ見えを防ぐ)。</summary>
        private bool IsLethalBackdropLocked => _lethalMode != LethalMode.None && _lethalMode != LethalMode.ParryLunge;
        public LethalMode CurrentLethalMode => _lethalMode;
        /// <summary>直近の致死死亡演出が完了し、敗北リザルトへ背景を引き渡したか。</summary>
        public bool LethalDeathCompleted { get; private set; }
        /// <summary>パリィ突進 (0.48s) が着弾フレームに達したか (Game2DParryOverlay が入力時計を開始する合図)。</summary>
        public bool ParryImpactReached => _lethalMode == LethalMode.ParryCue || _lethalMode == LethalMode.ParrySuccess;

        public void ClearLethalScene()
        {
            _lethalMode = LethalMode.None;
            _lethalT = 0f;
            _lethalShards.Clear();
            _onLethalComplete = null;
            _lethalShatterSpawned = false;
            _lethalCutSfxDone = false;
            _deathHandoffSent = false;
        }

        public void ResetLethalDeathFlag() { LethalDeathCompleted = false; }

        /// <summary>致死パリィ開始: 先に敵の攻撃予備動作〜突進 (0.48s) を再生し、着弾フレームで純黒暗転 + 2×2 Bayer 閃光へ移行する。</summary>
        public void StartLethalParry(int windowFrames, float windowSec, float cueSec, int nextDesperatePct)
        {
            Init();
            ClearGuardFx();
            _lethalMode = LethalMode.ParryLunge;
            _lethalT = 0f;
            _lethalFi = 0;
            _parryCueElapsed = 0f;
            _parryCueTotal = Mathf.Max(0.2f, cueSec);
            _parryWindowSec = Mathf.Max(1f / 60f, windowSec);
            _parryWindowFrames = Mathf.Max(1, windowFrames);
            _parryDesperatePct = nextDesperatePct;
            _lethalShards.Clear();
            _onLethalComplete = null;
            Showing = true;
            Game2DSfx.PlayDelayed("slash_swing", 0.24f, 0.85f, 0.72f);
        }

        /// <summary>Game2DParryOverlay から毎フレーム呼ばれ、パリィ入力時計と同期させる。</summary>
        public void SyncParryCueProgress(float elapsed)
        {
            if (_lethalMode == LethalMode.ParryCue) _parryCueElapsed = elapsed;
        }

        /// <summary>パリィ成功: 白黒反転 2×2 曲線弾き斬撃 + PARRY!! + 〈決死〉表示 → 戦闘復帰。</summary>
        public void PlayLethalParrySuccess(int desperatePct, Action onComplete)
        {
            _lethalMode = LethalMode.ParrySuccess;
            _lethalT = 0f;
            _parryDesperatePct = desperatePct;
            _onLethalComplete = onComplete;
            _lethalShards.Clear();
            for (int i = 0; i < 44; i++)
            {
                float a = (i / 44f) * Mathf.PI * 2f + UnityEngine.Random.Range(-0.15f, 0.15f);
                float sp = UnityEngine.Random.Range(90f, 260f);
                _lethalShards.Add(new DustShard2x
                {
                    x = LethalCx, y = LethalCy,
                    vx = Mathf.Cos(a) * sp, vy = Mathf.Sin(a) * sp,
                    age = 0f, life = UnityEngine.Random.Range(0.20f, 0.44f),
                    col = (i % 3 == 0) ? CWhiteHot : CGoldMid,
                });
            }
            Game2DSfx.PlayOrFallback("parry_success", "decide", 1.0f, 1.0f, -1f, 1.25f);
        }

        /// <summary>暗転拡大 K5b 液体 HP バーでの蘇生 / ラストスタンド / 痛覚遮断剤演出を開始する。</summary>
        public void StartLethalRevive(LastStand.RevivalKind kind, int beforeHp, int beforeMax, int afterHp, int afterMax, Action onComplete)
        {
            Init();
            ClearGuardFx();
            _lethalMode = LethalMode.Revive;
            _lethalT = 0f;
            _lethalFi = 0;
            _reviveKind = kind;
            _revBeforeHp = Mathf.Max(1, beforeHp);
            _revBeforeMax = Mathf.Max(1, beforeMax);
            _revAfterHp = Mathf.Max(1, afterHp);
            _revAfterMax = Mathf.Max(1, afterMax);
            _onLethalComplete = onComplete;
            _lethalShards.Clear();
            _lethalShatterSpawned = false;
            _lethalCutSfxDone = false;
            _lethalLiquid.Reset(_revBeforeHp / (float)_revBeforeMax);
            _revItemId = kind == LastStand.RevivalKind.Torch ? "ちいさな灯火"
                       : kind == LastStand.RevivalKind.Fleuret ? SwordDanceSet.FleuretBallet
                       : kind == LastStand.RevivalKind.Gravestone ? DieIds.Gravestone
                       : null;
            _revLabel = kind == LastStand.RevivalKind.LastStand ? "ラストスタンド発動"
                      : kind == LastStand.RevivalKind.Torch ? "ちいさな灯火 発動"
                      : kind == LastStand.RevivalKind.Fleuret ? "フルーレ・バレエ 自壊復帰"
                      : kind == LastStand.RevivalKind.Gravestone ? "墓標の賽 発動"
                      : "痛覚遮断剤 発動";
            Showing = true;
        }

        /// <summary>血痕死亡演出 (2f 反転 → 0.14s スナップ破断 → 1.00s 無音ホールド) を開始し、完了時に敗北リザルトへ背景を引き渡す。</summary>
        public void StartLethalDeath(int beforeHp, int beforeMax, bool fromParryFail, Action onComplete)
        {
            Init();
            ClearGuardFx();
            EnsureDeathGeometryBuilt();
            _lethalMode = LethalMode.Death;
            _lethalT = 0f;
            _lethalFi = 0;
            _revBeforeHp = Mathf.Max(1, beforeHp);
            _revBeforeMax = Mathf.Max(1, beforeMax);
            _deathPreDrainDur = fromParryFail ? 0f : 0.26f;
            _lethalLiquid.Reset(_revBeforeHp / (float)_revBeforeMax);
            _onLethalComplete = onComplete;
            _lethalCutSfxDone = false;
            _deathHandoffSent = false;
            LethalDeathCompleted = false;
            Showing = true;
        }

        private void StepLethalScene(float dt)
        {
            if (_lethalMode == LethalMode.None) return;
            _lethalT += dt;
            _lethalFi++;

            switch (_lethalMode)
            {
                case LethalMode.ParryLunge:
                    if (_lethalT >= ParryLungeDur)
                    {
                        _lethalMode = LethalMode.ParryCue;
                        _lethalT = 0f;
                        _parryCueElapsed = 0f;
                        Game2DSfx.PlayOrFallback("parry_cue", "ui_tab", 0.7f, 1.0f, -1f, 0.75f);
                    }
                    break;

                case LethalMode.ParryCue:
                    // 進行と決着は Game2DParryOverlay が駆動する
                    break;

                case LethalMode.ParrySuccess:
                    for (int i = _lethalShards.Count - 1; i >= 0; i--)
                    {
                        var sp = _lethalShards[i];
                        sp.age += dt;
                        if (sp.age >= sp.life) { _lethalShards.RemoveAt(i); continue; }
                        _lethalShards[i] = sp;
                    }
                    if (_lethalT >= ParrySuccessDur)
                    {
                        var cb = _onLethalComplete;
                        ClearLethalScene();
                        cb?.Invoke();
                    }
                    break;

                case LethalMode.Revive:
                    StepRevive(dt);
                    break;

                case LethalMode.Death:
                    StepDeath(dt);
                    break;
            }
        }

        private void StepRevive(float dt)
        {
            float totalDur = _reviveKind == LastStand.RevivalKind.Painkiller ? 1.25f : 2.00f;
            float dispHp, dispMax;
            EvalReviveBarState(_lethalT, out dispHp, out dispMax, out bool severedLeft);
            int units = severedLeft ? (Game2DLiquidHpBar.TroughMid - Game2DLiquidHpBar.TroughX0) / 2
                                    : (Game2DLiquidHpBar.TroughX1 - Game2DLiquidHpBar.TroughX0) / 2;
            _lethalLiquid.Step(dt, dispHp / Mathf.Max(1f, dispMax), units, trackContinuousDrain: true);

            if (_reviveKind == LastStand.RevivalKind.LastStand && !_lethalShatterSpawned && _lethalT >= 0.44f)
            {
                _lethalShatterSpawned = true;
                SpawnLastStandRightHalfDust();
                Game2DSfx.PlayOrFallback("last_stand_shatter", "hit_enemy", 0.95f, 1.0f, -1f, 0.80f);
            }
            else if (_revItemId != null && !_lethalShatterSpawned && _lethalT >= 0.72f)
            {
                _lethalShatterSpawned = true;
                SpawnItemIconShards();
                Game2DSfx.PlayOrFallback("revive_relic_break", "ui_cancel", 0.95f, 1.0f, -1f, 1.15f);
            }

            if (!_lethalCutSfxDone && _lethalT >= 1.00f)
            {
                _lethalCutSfxDone = true;
                if (_reviveKind == LastStand.RevivalKind.LastStand)
                    Game2DSfx.PlayOrFallback("last_stand_recover", "ui_confirm", 0.9f, 1.0f, -1f, 1.15f);
                else
                    Game2DSfx.PlayOrFallback("revive_recover", "ui_confirm", 0.9f, 1.0f, -1f, 1.15f);
            }

            for (int i = _lethalShards.Count - 1; i >= 0; i--)
            {
                var sh = _lethalShards[i];
                if (sh.delay > 0f) { sh.delay -= dt; _lethalShards[i] = sh; continue; }
                sh.age += dt;
                if (sh.age >= sh.life) { _lethalShards.RemoveAt(i); continue; }
                sh.x += sh.vx * dt;
                sh.y += sh.vy * dt;
                sh.vy += (_reviveKind == LastStand.RevivalKind.LastStand ? -26f : 185f) * dt;
                sh.vx *= 0.96f;
                _lethalShards[i] = sh;
            }

            // 後半 (1.2s 以降) のクリック/Space で早送り可能
            bool skip = _lethalT >= 1.15f && (Input.GetMouseButtonDown(0) || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return));
            if (_lethalT >= totalDur || skip)
            {
                var cb = _onLethalComplete;
                ClearLethalScene();
                cb?.Invoke();
            }
        }

        private void StepDeath(float dt)
        {
            if (_lethalT < _deathPreDrainDur)
            {
                float u = Mathf.Clamp01(_lethalT / Mathf.Max(0.01f, _deathPreDrainDur));
                float cur = _revBeforeHp * (1f - u * u);
                _lethalLiquid.Step(dt, cur / Mathf.Max(1f, _revBeforeMax), (Game2DLiquidHpBar.TroughX1 - Game2DLiquidHpBar.TroughX0) / 2, trackContinuousDrain: true);
                return;
            }
            float resT = _lethalT - _deathPreDrainDur;
            if (!_lethalCutSfxDone)
            {
                _lethalCutSfxDone = true;
                Game2DSfx.Play("defeat");
            }
            if (_deathHandoffSent) return;
            // 0.35s 以降 (破断完了・静止ホールド中) ならクリック/Space で即敗北リザルトへ重畳可能
            bool skip = resT >= 0.35f && (Input.GetMouseButtonDown(0) || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return));
            if (resT >= DeathHoldEnd || skip)
            {
                // 最終の割れた真紅バー＋血痕フレームをそのまま Game2DRunEndView へ引き渡す (黒暗転・中継ぎテキスト・戦闘画面チラ見え一切なし!)
                // ※ここで ClearLethalScene() せず血痕フレームを保持し、Game2DRunEndView が画面を覆った後の Show(false) で解放する。
                _deathHandoffSent = true;
                Game2DRunEndView.SetPendingDefeatBackdrop(BuildDefeatSnapshotForRunEnd());
                LethalDeathCompleted = true;
                var cb = _onLethalComplete;
                _onLethalComplete = null;
                cb?.Invoke();
            }
        }

        private void EvalReviveBarState(float t, out float hp, out float maxHp, out bool severedLeft)
        {
            severedLeft = false;
            if (_reviveKind == LastStand.RevivalKind.LastStand)
            {
                if (t < 0.38f)
                {
                    float u = t / 0.38f;
                    hp = _revBeforeHp * (1f - u * u);
                    maxHp = _revBeforeMax;
                }
                else if (t < 0.44f)
                {
                    hp = 0f; maxHp = _revBeforeMax;
                }
                else if (t < 0.96f)
                {
                    severedLeft = true;
                    hp = 0f; maxHp = _revAfterMax;
                }
                else
                {
                    severedLeft = true;
                    float u = Mathf.Clamp01((t - 0.96f) / 0.66f);
                    float e = 1f - (1f - u) * (1f - u) * (1f - u);
                    hp = _revAfterHp * e;
                    maxHp = _revAfterMax;
                }
            }
            else if (_reviveKind == LastStand.RevivalKind.Painkiller)
            {
                float u = Mathf.Clamp01(t / 0.36f);
                hp = Mathf.Lerp(_revBeforeHp, _revAfterHp, u * u);
                maxHp = _revAfterMax;
            }
            else
            {
                if (t < 0.38f)
                {
                    float u = t / 0.38f;
                    hp = _revBeforeHp * (1f - u * u);
                    maxHp = _revBeforeMax;
                }
                else if (t < 0.95f)
                {
                    hp = 0f; maxHp = _revBeforeMax;
                }
                else
                {
                    float u = Mathf.Clamp01((t - 0.95f) / 0.65f);
                    float e = 1f - (1f - u) * (1f - u) * (1f - u);
                    hp = _revAfterHp * e;
                    maxHp = _revAfterMax;
                }
            }
        }

        private void SpawnLastStandRightHalfDust()
        {
            var mask = Game2DKit.K5bMask2x;
            for (int j = 0; j < Game2DLiquidHpBar.EnlargedH; j += 2)
                for (int i = Game2DLiquidHpBar.TroughMid; i < Game2DLiquidHpBar.EnlargedW; i += 4)
                {
                    bool isBorder = mask != null && Game2DKit.SampleK5b(mask, 48, 10, Game2DLiquidHpBar.EnlargedW, Game2DLiquidHpBar.EnlargedH, i, j);
                    bool isTrough = (j >= Game2DLiquidHpBar.TroughY0 && j < Game2DLiquidHpBar.TroughY1 && i < Game2DLiquidHpBar.TroughX1 && ((i + j) % 8 == 0));
                    if (!isBorder && !isTrough) continue;
                    float fracX = (i - Game2DLiquidHpBar.TroughMid) / (float)(Game2DLiquidHpBar.EnlargedW - Game2DLiquidHpBar.TroughMid);
                    _lethalShards.Add(new DustShard2x
                    {
                        x = LethalHpOx + i,
                        y = LethalHpOy + j,
                        vx = 24f + fracX * 76f + UnityEngine.Random.Range(-14f, 22f),
                        vy = UnityEngine.Random.Range(-42f, 28f),
                        delay = fracX * 0.22f,
                        age = 0f,
                        life = UnityEngine.Random.Range(0.42f, 0.78f),
                        col = isBorder ? (UnityEngine.Random.value < 0.5f ? CGoldMid : CGoldOut) : CAmberOut,
                    });
                }
        }

        private void SpawnItemIconShards()
        {
            var ic = !string.IsNullOrEmpty(_revItemId) ? Game2DKit.ItemIcon(_revItemId) : null;
            int ix0 = EX - 16, iy0 = LethalHpOy - 52;
            if (ic != null && ic.px != null)
            {
                for (int j = 0; j < 16; j += 2)
                    for (int i = 0; i < 16; i += 2)
                    {
                        var c = ic.px[(j * ic.h / 16) * ic.w + (i * ic.w / 16)];
                        if (c.a < 128) continue;
                        float dx = (i - 8) * 2f, dy = (j - 8) * 2f;
                        _lethalShards.Add(new DustShard2x
                        {
                            x = ix0 + i * 2, y = iy0 + j * 2,
                            vx = dx * UnityEngine.Random.Range(3.5f, 7.5f) + UnityEngine.Random.Range(-25f, 25f),
                            vy = dy * UnityEngine.Random.Range(2.5f, 6.0f) - UnityEngine.Random.Range(40f, 110f),
                            age = 0f, life = UnityEngine.Random.Range(0.38f, 0.70f),
                            col = new Color32(c.r, c.g, c.b, 255),
                        });
                    }
            }
            else
            {
                for (int k = 0; k < 28; k++)
                {
                    float a = (k / 28f) * Mathf.PI * 2f;
                    float sp = UnityEngine.Random.Range(45f, 125f);
                    _lethalShards.Add(new DustShard2x
                    {
                        x = EX, y = iy0 + 16,
                        vx = Mathf.Cos(a) * sp, vy = Mathf.Sin(a) * sp - 45f,
                        age = 0f, life = UnityEngine.Random.Range(0.35f, 0.65f),
                        col = (k % 2 == 0) ? CGoldMid : CWhiteHot,
                    });
                }
            }
        }

        /// <summary>致死暗転フレーム描画。画面全体を乗っ取った場合は true を返す (ParryLunge のみ舞台を活かして false)。</summary>
        private bool DrawLethalOverlay()
        {
            if (_lethalMode == LethalMode.None) return false;
            if (_lethalMode == LethalMode.ParryLunge)
            {
                // 突進最終 0.04s のみ紅フラッシュ + シェイク (暗転は着弾フレームの 0.48s で!)
                if (_lethalT >= ParryLungeDur - 0.04f)
                {
                    for (int y = 0; y < H; y += 2)
                        for (int x = 0; x < W; x += 2)
                            if (((x + y) & 2) == 0) _c.Rect(x, y, 2, 2, new Col(196, 20, 24), 0.50f, true);
                }
                return false;
            }

            FillScreen(CMidnight);
            switch (_lethalMode)
            {
                case LethalMode.ParryCue: DrawParryCue2x2(); break;
                case LethalMode.ParrySuccess: DrawParrySuccess2x2(); break;
                case LethalMode.Revive: DrawRevive2x2(); break;
                case LethalMode.Death: DrawDeath2x2(); break;
            }
            return true;
        }

        /// <summary>ParryLunge 中の敵突進ポーズオフセット (敵の突進アニメーションをライブ舞台上で再生)。</summary>
        private bool TryGetParryLungePose(out EPose pose)
        {
            if (_lethalMode != LethalMode.ParryLunge) { pose = default; return false; }
            if (_lethalT < 0.34f)
            {
                float u = _lethalT / 0.34f;
                float sm = u * u * (3f - 2f * u);
                pose = new EPose { y = Mathf.RoundToInt(-6f * sm), glow = u };
            }
            else
            {
                float u = Mathf.Clamp01((_lethalT - 0.34f) / 0.10f);
                pose = new EPose { y = Mathf.RoundToInt(-6f + 34f * (u * u)), glow = 1f };
            }
            return true;
        }

        // =====================================================================
        //  1. 厳密 2×2 dot 致死パリィ (純黒・背景HPバーなし・水平針収束 → Bayer白金閃光)
        // =====================================================================

        private void DrawParryCue2x2()
        {
            float cue = _parryCueTotal;
            float elapsed = Mathf.Clamp(_parryCueElapsed, 0f, cue + _parryWindowSec * 0.5f);
            float tn = Mathf.Clamp01(elapsed / cue);
            float halfWin = _parryWindowSec * 0.5f;
            float rem = cue - elapsed;
            bool inZone = Mathf.Abs(rem) <= halfWin;
            float zoneU = inZone ? Mathf.Clamp01(1f - Mathf.Max(0f, rem) / Mathf.Max(0.01f, halfWin)) : 0f;

            float prog = 0.60f * tn + 0.40f * tn * tn;
            int dist2 = Mathf.RoundToInt(102f * (1f - prog));

            if (!inZone)
            {
                if (dist2 > 2)
                {
                    int tailLen = Mathf.RoundToInt(30f * (1f - 0.30f * tn));
                    int midLen = Mathf.Max(6, tailLen / 2);
                    int tipLen = 6;
                    var cAmb = new Col(CAmberOut.r, CAmberOut.g, CAmberOut.b);
                    var cGld = new Col(CGoldOut.r, CGoldOut.g, CGoldOut.b);
                    var cWht = new Col(CWhiteHot.r, CWhiteHot.g, CWhiteHot.b);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        int headX2 = LethalCx2 + s * dist2;
                        for (int k = 0; k <= tailLen; k++)
                        {
                            int x2 = headX2 + s * k;
                            Col c = k <= tipLen ? cWht : (k <= midLen ? cGld : cAmb);
                            PutCell2(x2, LethalCy2, c);
                            if (k <= 4)
                            {
                                PutCell2(x2, LethalCy2 - 1, k <= 1 ? cGld : cAmb);
                                PutCell2(x2, LethalCy2 + 1, k <= 1 ? cGld : cAmb);
                            }
                        }
                        DrawAstroid2x2(headX2, LethalCy2, 8f, 5f, 1f, 0.44f, 0, CAmberOut, CGoldMid, CWhiteHot, 0.56f, 0.80f);
                    }
                }
                if (tn > 0.16f)
                {
                    float gu = (tn - 0.16f) / 0.84f;
                    DrawAstroid2x2(LethalCx2, LethalCy2, 5f + 14f * gu, 3f + 8f * gu, 0.48f + 0.52f * gu, 0.44f, 0, CGoldOut, CGoldMid, CWhiteHot, 0.58f, 0.82f);
                }
            }
            else
            {
                float snap = 1f - Mathf.Pow(1f - zoneU, 2.6f);
                DrawBayerBloom2x2(LethalCx2, LethalCy2, 86f + 44f * snap, 36f + 16f * snap, CAmberOut, CGoldOut, CGoldMid, 0.92f * snap);
                // 厳密 2×2 水平フラッシュ帯 (上下対称 3 cell: y2 = 67..69, 芯 y2 = 68)
                var cBarOut = new Col(CGoldMid.r, CGoldMid.g, CGoldMid.b);
                var cBarCor = new Col(CWhiteHot.r, CWhiteHot.g, CWhiteHot.b);
                for (int x2 = 0; x2 < GuardW2; x2++)
                {
                    PutCell2(x2, LethalCy2 - 1, cBarOut);
                    PutCell2(x2, LethalCy2 + 1, cBarOut);
                    PutCell2(x2, LethalCy2, cBarCor);
                }
                int diagLen = Mathf.RoundToInt(14f + 22f * snap);
                DrawAstroid2x2(LethalCx2, LethalCy2, 36f + 78f * snap, 14f + 22f * snap, 1f, 0.42f, diagLen, CGoldOut, CGoldMid, CWhiteHot, 0.66f, 0.86f);
            }

            // PARRY! は予告中〜成功中まで完全同一座標 (EX, ParryTitleY)・同一サイズ (scale=2, italic)・完全中央揃え
            var titleCol = inZone ? new Col(CWhiteHot.r, CWhiteHot.g, CWhiteHot.b) : new Col(150, 140, 128);
            Text35("PARRY!", EX, ParryTitleY, 2, titleCol, align: 1, italic: true);
            DrawCenterText1x("閃光が弾ける瞬間に クリック / Space", EX, 228, inZone ? CGoldMid : new Color32(106, 98, 90, 255));
        }

        private void DrawParrySuccess2x2()
        {
            if (_lethalT < 0.06f)
            {
                bool inv = _lethalT < 0.03f;
                FillScreen(inv ? CWhiteHot : CMidnight);
                DrawCurvedSlash2x2(LethalCx2, LethalCy2 + 16f, 78f, 40f, -2.55f, -0.59f, 3.0f,
                    inv ? new Color32(10, 8, 10, 255) : CGoldOut,
                    inv ? new Color32(10, 8, 10, 255) : CWhiteHot, 1f);
                Text35("PARRY!", EX, ParryTitleY, 2, inv ? new Col(10, 8, 10) : new Col(255, 232, 160), align: 1, italic: true, shadow: !inv);
                return;
            }
            float age = _lethalT - 0.06f;
            if (age < 0.30f)
            {
                float fa = 1f - age / 0.30f;
                DrawAstroid2x2(LethalCx2, LethalCy2, 96f * fa, 32f * fa, fa, 0.42f, Mathf.RoundToInt(24f * fa), CGoldOut, CGoldMid, CWhiteHot, 0.66f, 0.86f);
                DrawCurvedSlash2x2(LethalCx2, LethalCy2 + 15f, 74f, 38f, -2.52f, -0.62f, 2.8f, CGoldOut, CWhiteHot, fa);
            }
            for (int i = 0; i < _lethalShards.Count; i++)
            {
                var sp = _lethalShards[i];
                float su = sp.age / sp.life;
                int x2 = Mathf.RoundToInt((LethalCx + sp.vx * sp.age * (1f - 0.35f * su)) * 0.5f);
                int y2 = Mathf.RoundToInt((LethalCy + sp.vy * sp.age * (1f - 0.35f * su)) * 0.5f);
                PutCell2(x2, y2, new Col(sp.col.r, sp.col.g, sp.col.b));
            }
            // 予告時と完全同一座標 (EX, ParryTitleY)・同一サイズで灰色 → 金色へ切り替わる (縦横ズレ 0)
            Text35("PARRY!", EX, ParryTitleY, 2, new Col(255, 232, 160), align: 1, italic: true);
            DrawCenterText1x($"〈決死〉次ターン与ダメ +{_parryDesperatePct}%", EX, 228, new Color32(224, 160, 48, 255));
            if (_lethalT > 0.72f)
            {
                float a = Mathf.Clamp01((_lethalT - 0.72f) / 0.16f) * 0.65f;
                _c.Rect(0, 0, W, H, new Col(255, 232, 160), a, true);
            }
        }

        // =====================================================================
        //  2. 暗転拡大 K5b 2×2 液体 HP バー蘇生 / ラストスタンド裂断
        // =====================================================================

        private void DrawRevive2x2()
        {
            EvalReviveBarState(_lethalT, out float hp, out float maxHp, out bool severedLeft);
            bool isLs = _reviveKind == LastStand.RevivalKind.LastStand;
            bool isAmber = isLs && severedLeft;
            int shX = 0;
            if (_lethalT < 0.24f)
                shX = ((_lethalFi >> 1) & 1) == 0 ? 2 : -2;
            else if (isLs && _lethalT >= 0.42f && _lethalT < 0.56f)
                shX = ((Mathf.RoundToInt((1f - (_lethalT - 0.42f) / 0.14f) * 4f) * (((_lethalFi >> 1) & 1) == 0 ? 1 : -1)) / 2) * 2;

            float flash = 0f;
            if (_lethalT >= 0.95f && _lethalT < 1.15f) flash = (1f - (_lethalT - 0.95f) / 0.20f) * 0.75f;
            else if (isLs && _lethalT >= 0.40f && _lethalT < 0.50f) flash = 0.85f;

            Game2DLiquidHpBar.DrawEnlarged2x(_c, LethalHpOx + shX, LethalHpOy, hp, maxHp, isAmber, ref _lethalLiquid,
                flash: flash, severedLeftOnly: severedLeft, showMidTick: isLs && !severedLeft, labelOx: LethalHpOx);

            // ラストスタンド: 50% 切断閃光 + 切断端の常時発光 & 2×2 小粒子パーティクル
            if (isLs && _lethalT >= 0.38f && _lethalT < 0.52f)
            {
                int cutX = LethalHpOx + Game2DLiquidHpBar.TroughMid;
                float cu = 1f - (_lethalT - 0.38f) / 0.14f;
                int halfH = Mathf.RoundToInt(46f * cu);
                _c.Rect(cutX - 2, LethalBarCy - halfH, 4, halfH * 2, new Col(255, 224, 128), cu * 0.85f, true);
                _c.Rect(cutX, LethalBarCy - halfH, 2, halfH * 2, new Col(255, 255, 255), cu, true);
            }
            if (isLs && severedLeft)
            {
                int seamX = LethalHpOx + Game2DLiquidHpBar.TroughMid + shX;
                Game2DLiquidHpBar.DrawCutSeam2x(_c, seamX, LethalHpOy, _lethalT - 0.44f, _lethalFi);
                Game2DLiquidHpBar.DrawCutSeamParticles2x(_c, seamX, LethalHpOy, _lethalT - 0.44f);
            }

            // 壊れる救済アイテムアイコン (バー中央上・破砕前まで表示)
            if (_revItemId != null && _lethalT < 0.72f)
            {
                var ic = Game2DKit.ItemIcon(_revItemId);
                int shakeI = _lethalT >= 0.42f ? (((_lethalFi & 1) == 0 ? 2 : -2)) : 0;
                int ix0 = EX - 16 + shakeI, iy0 = LethalHpOy - 54;
                if (ic != null && ic.px != null)
                {
                    float flI = _lethalT >= 0.58f ? Mathf.Clamp01((_lethalT - 0.58f) / 0.14f) : 0f;
                    for (int j = 0; j < 16; j++)
                        for (int i = 0; i < 16; i++)
                        {
                            var c = ic.px[(j * ic.h / 16) * ic.w + (i * ic.w / 16)];
                            if (c.a < 128) continue;
                            var cc = new Col(
                                Mathf.Min(255f, c.r + (255f - c.r) * flI),
                                Mathf.Min(255f, c.g + (255f - c.g) * flI),
                                Mathf.Min(255f, c.b + (255f - c.b) * flI));
                            _c.Rect(ix0 + i * 2, iy0 + j * 2, 2, 2, cc);
                        }
                }
            }

            // 砕け散る 2×2 破片・ダスト粒子
            for (int i = 0; i < _lethalShards.Count; i++)
            {
                var sh = _lethalShards[i];
                if (sh.delay > 0f) continue;
                float a = 1f - sh.age / sh.life;
                Put2x(sh.x * 0.5f, sh.y * 0.5f, sh.col, a);
            }

            if (_lethalT >= 0.42f)
                DrawCenterText1x(_revLabel, EX, LethalHpOy + 54, isLs ? CGoldMid : CWhiteHot);

            if (_lethalT >= 1.75f && _reviveKind != LastStand.RevivalKind.Painkiller)
            {
                float a = Mathf.Clamp01((_lethalT - 1.75f) / 0.25f) * 0.65f;
                _c.Rect(0, 0, W, H, new Col(255, 240, 196), a, true);
            }
        }

        // =====================================================================
        //  3. 厳密 2×2 dot 血痕死亡 (2f 反転 → 0.14s スナップ破断 → 1.00s 静止ホールド)
        // =====================================================================

        private struct CleavedPiece
        {
            public int x0, y0, w, h; // 240×135 論理座標 (HP バー内部の半解像度)
            public bool[] mask;
            public float dx, dy, angDeg; // 480×270 最終移動量
        }

        private struct BloodClusterData
        {
            public float ox, oy, dx, dy;
            public int bx0, by0, bw, bh; // 240×135 局所バウンディングボックス
            public bool[] mask;
        }

        private static bool _deathGeoInit;
        private static CleavedPiece[] _deathPieces;
        private static BloodClusterData[] _bloodClusters;
        private static bool[] _cachedFinalBlood2x2; // 240×135

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetLethalDeathGeoStatics()
        {
            _deathGeoInit = false;
            _deathPieces = null;
            _bloodClusters = null;
            _cachedFinalBlood2x2 = null;
        }

        private void DrawDeath2x2()
        {
            if (_lethalT < _deathPreDrainDur)
            {
                float u = Mathf.Clamp01(_lethalT / Mathf.Max(0.01f, _deathPreDrainDur));
                float cur = _revBeforeHp * (1f - u * u);
                Game2DLiquidHpBar.DrawEnlarged2x(_c, LethalHpOx, LethalHpOy, cur, _revBeforeMax, false, ref _lethalLiquid);
                return;
            }

            EnsureDeathGeometryBuilt();
            float resT = _lethalT - _deathPreDrainDur;

            if (resT < 0.04f)
            {
                if (resT < 0.02f)
                {
                    // Frame 1: 全面真紅 + 黒の割れた K5b 破片 + 鋭い白斜め一閃
                    FillScreen(CBlood);
                    DrawCleavedPieces2x2(_c, LethalHpOx, LethalHpOy, 0.25f, CMidnight);
                    DrawDiagonalGash2x2(CWhiteHot);
                }
                else
                {
                    // Frame 2: 全面白閃光 + 真紅血痕(50%) + 黒の割れた K5b 破片(45%)
                    FillScreen(new Color32(255, 248, 244, 255));
                    DrawBloodClusters2x2(_c, 0.50f, 0, 0, CBlood);
                    DrawCleavedPieces2x2(_c, LethalHpOx, LethalHpOy, 0.45f, CMidnight);
                }
                return;
            }

            float age = resT - 0.04f;
            float snapU = Mathf.Clamp01(age / 0.14f);
            float ease = 1f - Mathf.Pow(1f - snapU, 5f);
            int sx = 0, sy = 0;
            if (age < 0.08f)
            {
                int mag = (Mathf.RoundToInt((1f - age / 0.08f) * 6f) / 2) * 2;
                sx = (_lethalFi & 1) == 0 ? mag : -mag;
                sy = ((_lethalFi >> 1) & 1) == 0 ? ((mag / 4) * 2) : -((mag / 4) * 2);
            }
            var colMain = age < 0.04f ? CBloodHi : CBlood;

            if (ease >= 0.999f && sx == 0 && sy == 0 && _cachedFinalBlood2x2 != null)
            {
                BlitMask2x2(_c, _cachedFinalBlood2x2, colMain);
            }
            else
            {
                DrawBloodClusters2x2(_c, ease, sx, sy, colMain);
            }
            // バー破片は常に血痕より手前 (周囲にノックアウト黒縁)
            DrawCleavedPieces2x2(_c, LethalHpOx + sx, LethalHpOy + sy, ease, CMidnight, padCells: 1);
            DrawCleavedPieces2x2(_c, LethalHpOx + sx, LethalHpOy + sy, ease, colMain);

            if (age < 0.06f)
            {
                var lineCol = age < 0.03f ? CWhiteHot : CBloodHi;
                Line2x((EX + 116 + sx) * 0.5f, (LethalBarCy - 88 + sy) * 0.5f,
                       (EX - 116 + sx) * 0.5f, (LethalBarCy + 88 + sy) * 0.5f, lineCol, 1f);
            }
        }

        /// <summary>1.00s 静止ホールド後の真紅血痕＋割れた K5b バーを 480×270 Color32[] (bottom-up KitPix 形式) に焼き出し、敗北リザルトへ引き渡す。</summary>
        private static Color32[] BuildDefeatSnapshotForRunEnd()
        {
            EnsureDeathGeometryBuilt();
            var px = new Color32[W * H];
            for (int i = 0; i < px.Length; i++) px[i] = CMidnight;

            // 240×135 合成マスク: 血痕 → 黒ノックアウト縁 (padCells: 1) → 全壊破片 (1.00s ホールド最終フレームと完全一致)
            var composed = new bool[GuardW2 * GuardH2];
            if (_cachedFinalBlood2x2 != null) Array.Copy(_cachedFinalBlood2x2, composed, composed.Length);
            StampCleavedIntoMask(composed, LethalHpOx, LethalHpOy, 1f, false, padCells: 1);
            StampCleavedIntoMask(composed, LethalHpOx, LethalHpOy, 1f, true, padCells: 0);

            for (int y2 = 0; y2 < GuardH2; y2++)
                for (int x2 = 0; x2 < GuardW2; x2++)
                {
                    if (!composed[y2 * GuardW2 + x2]) continue;
                    int py0 = y2 * 2, px0 = x2 * 2;
                    for (int dy = 0; dy < 2; dy++)
                    {
                        int row = (H - 1 - (py0 + dy)) * W;
                        px[row + px0] = CBlood;
                        px[row + px0 + 1] = CBlood;
                    }
                }
            return px;
        }

        private static void EnsureDeathGeometryBuilt()
        {
            if (_deathGeoInit) return;
            _deathGeoInit = true;
            BuildDeathPieces();
            BuildBloodClusters();

            // 1.00s 静止ホールドと BuildDefeatSnapshotForRunEnd() が 1 ドットもズレないよう、
            // ここは純粋な血痕最終マスクのみを保持し、手前ノックアウト黒縁は双方で同一の padCells: 1 を適用する。
            _cachedFinalBlood2x2 = new bool[GuardW2 * GuardH2];
            for (int c = 0; c < _bloodClusters.Length; c++)
                StampClusterIntoMask(_cachedFinalBlood2x2, _bloodClusters[c], 1f, 0, 0);
        }

        private static void BuildDeathPieces()
        {
            // 案 B (全壊破裂型): 固形中身 (isCore) を完全撤去し、空の K5b フレームと両端ケース破断＋鋭いガラス破片で構成する。
            // 8 箇所のフレーム破片 (左右 4 つの吹き飛ぶ角スタッド蓋 + 中央 4 節の空チューブ枠) + 4 枚の飛散破片 = 計 12 破片。
            int w2 = Game2DLiquidHpBar.EnlargedW / 2; // 128
            int h2 = Game2DLiquidHpBar.EnlargedH / 2; // 18
            var k5b = Game2DKit.K5bMask2x;
            var cidMap = new int[w2 * h2];
            for (int i = 0; i < cidMap.Length; i++) cidMap[i] = -1;

            for (int y = 0; y < h2; y++)
            {
                int xm = 64 + Mathf.RoundToInt((9 - y) * 1.45f); // 中央 '/' 斜め断絶スリット (y=1→76, y=9→64, y=16→54)
                int xl = 37 + Mathf.RoundToInt((9 - y) * 0.40f); // 左側二次クラック (y=1→40, y=16→34)
                int xr = 91 + Mathf.RoundToInt((9 - y) * 0.40f); // 右側二次クラック (y=1→94, y=16→88)
                for (int x = 0; x < w2; x++)
                {
                    bool isFrame = k5b != null
                        ? Game2DKit.SampleK5b(k5b, 48, 10, Game2DLiquidHpBar.EnlargedW, Game2DLiquidHpBar.EnlargedH, x * 2, y * 2)
                        : (x == 1 || x == w2 - 2 || y == 1 || y == h2 - 2);
                    if (!isFrame) continue;
                    if (Mathf.Abs(x - xm) <= 1) continue; // 鋭い斜め断絶スリット

                    // 左端ケース破断: 縦壁 (x=1) を中央 (y=7..10) で引き裂き、上下の角スタッドを別片として外向きへ吹き飛ばす
                    if (x <= 14)
                    {
                        if (y <= 6) cidMap[y * w2 + x] = 0;       // 左上角スタッド＋上端壁残片＋上枠端
                        else if (y >= 11) cidMap[y * w2 + x] = 1; // 左下角スタッド＋下端壁残片＋下枠端
                        else if (x <= 1 && (y == 8 || y == 9)) cidMap[y * w2 + x] = 8; // 吹き飛ぶ左縦壁破片
                        continue;
                    }
                    if (x == 15 || (y >= 13 && x == 16)) continue; // 左端蓋と本体間の破断ギャップ

                    // 右端ケース破断: 縦壁 (x=126) を中央 (y=7..10) で引き裂き、上下の角スタッドを外向きへ吹き飛ばす
                    if (x >= 113)
                    {
                        if (y <= 6) cidMap[y * w2 + x] = 6;       // 右上角スタッド＋上端壁残片＋上枠端
                        else if (y >= 11) cidMap[y * w2 + x] = 7; // 右下角スタッド＋下端壁残片＋下枠端
                        else if (x >= w2 - 2 && (y == 8 || y == 9)) cidMap[y * w2 + x] = 9; // 吹き飛ぶ右縦壁破片
                        continue;
                    }
                    if (x == 112 || (y <= 4 && x == 111)) continue; // 右端蓋と本体間の破断ギャップ

                    if (x == xl || x == xr) continue; // 左右二次クラックの裂け目

                    cidMap[y * w2 + x] = x < xl ? 2 : (x < xm ? 3 : (x < xr ? 4 : 5));
                }
            }

            // 中央 '/' 斬撃口の鋭いガラス破断エッジ＋飛散する縦壁／ガラス小破片 (中身は一切塗らず空洞を保つ)
            void StampShard(int pcid, params (int x, int y)[] pts)
            {
                for (int i = 0; i < pts.Length; i++)
                {
                    int px = pts[i].x, py = pts[i].y;
                    if (px >= 0 && px < w2 && py >= 0 && py < h2) cidMap[py * w2 + px] = pcid;
                }
            }
            StampShard(3,  (73, 2), (72, 2), (71, 3), (70, 4));          // 中央左・上斬撃口の斜めガラス牙
            StampShard(4,  (57, 15), (58, 15), (59, 14), (60, 13));      // 中央右・下斬撃口の斜めガラス牙
            StampShard(8,  (1, 7), (1, 8), (1, 9), (2, 8));              // 左端縦壁の飛散破片
            StampShard(9,  (126, 7), (126, 8), (126, 9), (125, 8));      // 右端縦壁の飛散破片
            StampShard(10, (68, 3), (69, 2), (69, 3), (70, 2));          // 中央斬撃から上方へ飛ぶ鋭いガラス片
            StampShard(11, (58, 14), (59, 14), (59, 15), (60, 13));      // 中央斬撃から下方へ飛ぶ鋭いガラス片

            // 最終移動量 (480×270) と回転角: 画面座標 (+x右, +y下) で左右 4 角スタッドが血痕噴出に押されて外向きにめくれ開く
            var targets = new (float dx, float dy, float ang)[]
            {
                (-21f, -12f,  15.0f), // 0: 左上角スタッド蓋 (左上へめくれ開く)
                (-24f,  15f, -19.0f), // 1: 左下角スタッド蓋 (左下へ強くめくれ開く)
                (-13f,   3f,  -4.5f), // 2: 左外側の空チューブ枠
                ( -7f,  -8f,  -8.5f), // 3: 中央左の斜め裂断空枠
                (  7f,   8f,   8.5f), // 4: 中央右の斜め裂断空枠
                ( 13f,  -3f,   4.5f), // 5: 右外側の空チューブ枠
                ( 25f, -15f, -19.0f), // 6: 右上角スタッド蓋 (右上へ強くめくれ開く)
                ( 20f,  12f,  14.0f), // 7: 右下角スタッド蓋 (右下へめくれ開く)
                (-60f, -24f,  34.0f), // 8: 吹き飛ぶ左縦壁破片 (左翼血痕外の暗部へ)
                ( 64f,  22f, -32.0f), // 9: 吹き飛ぶ右縦壁破片 (右翼血痕外の暗部へ)
                ( -2f, -38f, -28.0f), // 10: 中央斬撃の上方ガラス破片
                (  6f,  40f,  28.0f), // 11: 中央斬撃の下方ガラス破片
            };
            var list = new List<CleavedPiece>(targets.Length);
            for (int cid = 0; cid < targets.Length; cid++)
            {
                int minX = w2, maxX = -1, minY = h2, maxY = -1;
                for (int y = 0; y < h2; y++)
                    for (int x = 0; x < w2; x++)
                        if (cidMap[y * w2 + x] == cid)
                        {
                            if (x < minX) minX = x; if (x > maxX) maxX = x;
                            if (y < minY) minY = y; if (y > maxY) maxY = y;
                        }
                if (maxX < minX || maxY < minY) continue;
                int pw = maxX - minX + 1, ph = maxY - minY + 1;
                var m = new bool[pw * ph];
                for (int y = 0; y < ph; y++)
                    for (int x = 0; x < pw; x++)
                        m[y * pw + x] = cidMap[(minY + y) * w2 + (minX + x)] == cid;
                list.Add(new CleavedPiece
                {
                    x0 = minX, y0 = minY, w = pw, h = ph, mask = m,
                    dx = targets[cid].dx, dy = targets[cid].dy, angDeg = targets[cid].ang,
                });
            }
            _deathPieces = list.ToArray();
        }

        private static void BuildBloodClusters()
        {
            // 案 B (全壊破裂型) 非対称ハンドインク血痕 (SDF smin + 2 オクターブ価値ノイズ → 厳密 240×135 格子へ焼成)
            // 開口した左右端面・中央の斜め断絶スリット・上下二次クラックのそれぞれ内部から勢いよく噴き出す軌道で配置する。
            const int NoiseN = 64;
            var noise = new float[NoiseN * NoiseN];
            uint seed = 4242u;
            for (int i = 0; i < noise.Length; i++)
            {
                seed = seed * 1664525u + 1013904223u;
                noise[i] = ((seed >> 8) / 16777215f) * 2f - 1f;
            }

            float SampleNoise(float x, float y, float freq)
            {
                float u = x * freq, v = y * freq;
                int ix = Mathf.FloorToInt(u), iy = Mathf.FloorToInt(v);
                float fx = u - ix, fy = v - iy;
                float sx = fx * fx * (3f - 2f * fx), sy = fy * fy * (3f - 2f * fy);
                int x0 = ((ix % NoiseN) + NoiseN) % NoiseN, x1 = (x0 + 1) % NoiseN;
                int y0 = ((iy % NoiseN) + NoiseN) % NoiseN, y1 = (y0 + 1) % NoiseN;
                float n00 = noise[y0 * NoiseN + x0], n10 = noise[y0 * NoiseN + x1];
                float n01 = noise[y1 * NoiseN + x0], n11 = noise[y1 * NoiseN + x1];
                return Mathf.Lerp(Mathf.Lerp(n00, n10, sx), Mathf.Lerp(n01, n11, sx), sy);
            }

            float Fbm(float x, float y) => 0.62f * SampleNoise(x, y, 0.13f) + 0.38f * SampleNoise(x + 41.7f, y - 23.3f, 0.32f);
            float Smin(float a, float b, float k) { float h = Mathf.Max(k - Mathf.Abs(a - b), 0f) / k; return Mathf.Min(a, b) - h * h * k * 0.25f; }
            float SdCap(float px, float py, float ax, float ay, float bx, float by, float ra, float rb)
            {
                float pax = px - ax, pay = py - ay, bax = bx - ax, bay = by - ay;
                float t = Mathf.Clamp01((pax * bax + pay * bay) / (bax * bax + bay * bay + 1e-5f));
                float dx = pax - bax * t, dy = pay - bay * t;
                return Mathf.Sqrt(dx * dx + dy * dy + 1e-5f) - (ra + (rb - ra) * t);
            }

            BloodClusterData Bake(float ox, float oy, float dx, float dy, float k, float nAmp, float sx, float sy,
                (float ax, float ay, float bx, float by, float ra, float rb)[] caps,
                (float cx, float cy, float r)[] disks,
                (float hx, float hy, float hr)[] holes,
                (float bx, float by, float rx, float ry, float ang)[] blotches,
                (int px, int py)[] specks,
                int r2 = 48)
            {
                int bw = r2 * 2 + 1, bh = r2 * 2 + 1;
                var mask = new bool[bw * bh];
                for (int ly = -r2; ly <= r2; ly++)
                    for (int lx = -r2; lx <= r2; lx++)
                    {
                        float px = lx * 2f, py = ly * 2f;
                        float d = 1e6f;
                        for (int i = 0; i < caps.Length; i++)
                        {
                            var c = caps[i];
                            d = Smin(d, SdCap(px, py, c.ax, c.ay, c.bx, c.by, c.ra, c.rb), k);
                        }
                        for (int i = 0; i < disks.Length; i++)
                        {
                            var dk = disks[i];
                            d = Smin(d, Mathf.Sqrt((px - dk.cx) * (px - dk.cx) + (py - dk.cy) * (py - dk.cy) + 1e-5f) - dk.r, k);
                        }
                        d += Fbm(px + sx, py + sy) * nAmp;
                        for (int i = 0; i < holes.Length; i++)
                        {
                            var hl = holes[i];
                            float dh = Mathf.Sqrt((px - hl.hx) * (px - hl.hx) + (py - hl.hy) * (py - hl.hy) + 1e-5f) - hl.hr;
                            d = Mathf.Max(d, -dh);
                        }
                        bool hit = d <= 0f;
                        if (!hit)
                        {
                            for (int i = 0; i < blotches.Length; i++)
                            {
                                var b = blotches[i];
                                float ca = Mathf.Cos(-b.ang), sa = Mathf.Sin(-b.ang);
                                float u = (px - b.bx) * ca - (py - b.by) * sa;
                                float v = (px - b.bx) * sa + (py - b.by) * ca;
                                float bd = (Mathf.Sqrt((u / b.rx) * (u / b.rx) + (v / b.ry) * (v / b.ry) + 1e-5f) - 1f) * Mathf.Min(b.rx, b.ry) + Fbm(px + sx + 11f, py + sy - 7f) * 1.05f;
                                if (bd <= 0f) { hit = true; break; }
                            }
                        }
                        mask[(ly + r2) * bw + (lx + r2)] = hit;
                    }
                for (int i = 0; i < specks.Length; i++)
                {
                    int lx = Mathf.RoundToInt(specks[i].px * 0.5f) + r2;
                    int ly = Mathf.RoundToInt(specks[i].py * 0.5f) + r2;
                    if (lx >= 0 && lx < bw && ly >= 0 && ly < bh) mask[ly * bw + lx] = true;
                }
                return new BloodClusterData { ox = ox, oy = oy, dx = dx, dy = dy, bx0 = -r2, by0 = -r2, bw = bw, bh = bh, mask = mask };
            }

            _bloodClusters = new[]
            {
                // 1. Right Wing blowout — 破断開口した右端チューブ内部から上下角スタッドの間を抜けて右へ大きく噴き出す主血痕
                Bake(356, 139, 44, -3, 3.8f, 2.45f, 17, 9,
                    new[] { (-46f,2f,-22f,0f,3.0f,5.4f), (-22f,0f,-2f,-3f,5.4f,6.6f), (-2f,-3f,18f,-9f,6.4f,4.2f), (18f,-9f,36f,-11f,3.8f,2.0f), (-10f,-5f,4f,-16f,4.4f,3.2f), (-10f,4f,10f,7f,5.2f,4.2f), (10f,7f,25f,4f,3.8f,2.1f), (6f,9f,16f,21f,3.6f,2.0f) },
                    new[] { (-14f,0f,5.2f), (4f,-13f,3.3f), (30f,-10f,3.1f), (20f,5f,3.3f), (16f,22f,2.7f) },
                    new[] { (-26f,3f,2.2f), (-5f,2f,3.2f), (12f,-2f,3.4f), (5f,-10f,2.4f), (-8f,12f,2.5f) },
                    new[] { (43f,-13f,4.3f,2.4f,-0.24f), (49f,-4f,3.0f,1.7f,0.14f), (34f,8f,4.4f,2.5f,0.22f), (24f,-20f,3.6f,2.1f,-0.45f), (27f,23f,3.2f,1.9f,0.50f), (0f,25f,3.5f,2.0f,0.35f), (-13f,-22f,2.8f,1.8f,-0.58f), (42f,15f,2.5f,1.5f,0.35f), (-56f,0f,4.4f,2.1f,0.08f), (-42f,-7f,3.2f,1.8f,-0.18f) },
                    new[] { (53,-14), (57,-11), (52,3), (44,11), (34,-23), (34,27), (-64,2), (-52,7) }, 48),
                // 2. Left Wing blowout — 破断開口した左端チューブ内部からめくれた左角スタッドの間を抜けて左へ飛散する非対称飛沫群
                Bake(122, 144, -36, 3, 3.1f, 2.15f, 93, 34,
                    new[] { (38f,-2f,20f,1f,2.8f,4.8f), (20f,1f,8f,-1f,4.8f,4.6f), (14f,-3f,2f,-11f,3.8f,2.4f), (12f,4f,2f,11f,3.8f,2.4f) },
                    new[] { (16f,0f,4.2f), (24f,-4f,3.0f), (8f,5f,3.4f) },
                    new[] { (14f,2f,2.4f), (26f,-1f,2.0f) },
                    new[] { (-10f,2f,7.2f,3.9f,0.12f), (-27f,1f,5.6f,3.0f,-0.08f), (-42f,4f,3.8f,2.1f,0.10f), (-4f,-13f,3.8f,5.6f,-0.22f), (-20f,-11f,4.6f,2.6f,-0.35f), (-35f,-7f,2.9f,1.8f,-0.20f), (-2f,15f,4.8f,3.0f,0.42f), (-18f,16f,3.9f,2.3f,0.30f), (8f,-19f,3.2f,1.9f,-0.55f), (-31f,14f,2.5f,1.6f,0.38f), (48f,-1f,4.0f,2.0f,-0.08f), (36f,7f,3.0f,1.8f,0.18f) },
                    new[] { (-51,5), (-48,-4), (-41,-12), (-28,-19), (-39,19), (6,23), (56,-2), (46,-7) }, 48),
                // 3. Central '/' Slash Core & Top-Right Arterial Geyser — 中央断絶スリット内部から右上と横空洞へ噴き上がる主飛沫
                Bake(246, 138, 16, -20, 3.4f, 2.25f, 131, 67,
                    new[] { (-28f,21f,-8f,8f,4.8f,6.6f), (-8f,8f,8f,-8f,6.2f,4.6f), (8f,-8f,22f,-24f,4.2f,2.0f), (-14f,12f,16f,8f,5.0f,2.8f), (-18f,14f,-44f,12f,4.4f,2.2f), (-4f,2f,19f,-3f,3.6f,2.0f) },
                    new[] { (-10f,10f,5.6f), (6f,-5f,4.8f), (22f,-23f,2.8f), (-30f,13f,3.4f) },
                    new[] { (-4f,11f,3.2f), (-17f,14f,2.8f), (4f,-1f,2.5f), (10f,8f,2.4f) },
                    new[] { (31f,-33f,4.9f,2.3f,-0.80f), (42f,-44f,3.2f,1.6f,-0.82f), (19f,-29f,3.0f,1.9f,-0.95f), (31f,-17f,3.6f,1.9f,-0.58f), (-5f,-14f,3.1f,2.0f,-1.10f), (50f,-52f,2.1f,1.2f,-0.82f), (29f,9f,4.8f,2.3f,0.08f), (43f,6f,3.3f,1.7f,-0.05f), (-54f,13f,4.4f,2.1f,-0.08f), (-66f,11f,2.9f,1.6f,0.10f) },
                    new[] { (56,-58), (39,-25), (26,-38), (-12,-20), (52,8), (-73,13), (-44,5) }, 52),
                // 4. Central '/' Slash SW Arterial Geyser & Lower-Center Spray — 中央断絶スリット内部から左下と右空洞へ抜ける対飛沫
                Bake(232, 146, -16, 20, 3.4f, 2.25f, 179, 103,
                    new[] { (26f,-19f,6f,-6f,4.6f,6.2f), (6f,-6f,-10f,10f,6.0f,4.4f), (-10f,10f,-23f,25f,4.0f,2.0f), (14f,-10f,-20f,-4f,4.6f,2.6f), (16f,-12f,44f,-10f,4.4f,2.2f), (0f,4f,-19f,10f,3.6f,2.1f) },
                    new[] { (8f,-8f,5.2f), (-8f,8f,4.8f), (-22f,15f,2.9f), (30f,-11f,3.4f), (4f,15f,2.8f) },
                    new[] { (12f,-10f,3.0f), (-4f,6f,2.7f), (22f,-12f,2.4f) },
                    new[] { (-31f,33f,4.7f,2.4f,-0.78f), (-42f,43f,3.0f,1.6f,-0.80f), (-35f,18f,3.9f,2.1f,-0.42f), (-10f,30f,3.6f,2.1f,-1.05f), (9f,20f,3.0f,2.0f,0.90f), (-50f,50f,2.0f,1.2f,-0.80f), (54f,-11f,4.5f,2.1f,-0.06f), (66f,-9f,3.0f,1.6f,0.08f), (-32f,-2f,4.0f,2.0f,0.10f) },
                    new[] { (-55,55), (-45,25), (-20,37), (17,25), (74,-10), (-44,-1), (45,-2) }, 52),
                // 5. Upper-Left Rail Crack Vent — 左上二次クラックの裂け目から噴き上がる血痕
                Bake(188, 124, -10, -18, 2.5f, 1.75f, 211, 53,
                    new[] { (5f,10f,-2f,-1f,3.0f,4.1f), (-2f,-1f,-10f,-10f,3.7f,2.2f) },
                    new[] { (-4f,-3f,3.3f), (6f,11f,2.5f) },
                    new[] { (1f,4f,1.9f) },
                    new[] { (-18f,-15f,3.9f,2.1f,0.62f), (-6f,-21f,2.9f,1.8f,1.05f), (-25f,-4f,2.7f,1.6f,0.25f), (9f,-12f,2.6f,1.6f,1.20f) },
                    new[] { (-28,-21), (1,-27), (-31,-2) }, 34),
                // 6. Lower-Right Rail Crack Vent — 右下二次クラックの裂け目から噴き下ろす血痕
                Bake(292, 160, 12, 18, 2.5f, 1.70f, 257, 139,
                    new[] { (-5f,-10f,2f,1f,2.8f,3.9f), (2f,1f,10f,10f,3.5f,2.0f) },
                    new[] { (4f,3f,3.1f), (-6f,-11f,2.4f) },
                    new[] { (-1f,-4f,1.8f) },
                    new[] { (18f,14f,3.7f,2.0f,0.60f), (5f,20f,2.7f,1.6f,0.95f), (-10f,14f,2.4f,1.5f,1.15f), (24f,4f,2.5f,1.5f,0.20f) },
                    new[] { (26,19), (13,26), (31,3) }, 34),
            };
        }

        private static void StampClusterIntoMask(bool[] dst, in BloodClusterData cl, float progress, int shakeX, int shakeY)
        {
            int cx2 = Mathf.RoundToInt((cl.ox + cl.dx * progress + shakeX) * 0.5f);
            int cy2 = Mathf.RoundToInt((cl.oy + cl.dy * progress + shakeY) * 0.5f);
            for (int y = 0; y < cl.bh; y++)
            {
                int dy = cy2 + cl.by0 + y;
                if (dy < 0 || dy >= GuardH2) continue;
                int srcRow = y * cl.bw, dstRow = dy * GuardW2;
                for (int x = 0; x < cl.bw; x++)
                {
                    if (!cl.mask[srcRow + x]) continue;
                    int dx = cx2 + cl.bx0 + x;
                    if (dx >= 0 && dx < GuardW2) dst[dstRow + dx] = true;
                }
            }
        }

        private static void StampCleavedIntoMask(bool[] dst, int baseOx, int baseOy, float progress, bool val, int padCells)
        {
            if (_deathPieces == null) return;
            for (int p = 0; p < _deathPieces.Length; p++)
            {
                var pc = _deathPieces[p];
                float rad = pc.angDeg * progress * Mathf.Deg2Rad;
                float cos = Mathf.Cos(rad), sin = Mathf.Sin(rad);
                float pcx = baseOx * 0.5f + pc.x0 + pc.w * 0.5f + pc.dx * 0.5f * progress;
                float pcy = baseOy * 0.5f + pc.y0 + pc.h * 0.5f + pc.dy * 0.5f * progress;
                float hw = pc.w * 0.5f, hh = pc.h * 0.5f;
                for (int y = 0; y < pc.h; y++)
                    for (int x = 0; x < pc.w; x++)
                    {
                        if (!pc.mask[y * pc.w + x]) continue;
                        float lx = x - hw, ly = y - hh;
                        int rx = Mathf.RoundToInt(pcx + lx * cos - ly * sin);
                        int ry = Mathf.RoundToInt(pcy + lx * sin + ly * cos);
                        for (int oy = -padCells; oy <= padCells; oy++)
                            for (int ox = -padCells; ox <= padCells; ox++)
                            {
                                int gx = rx + ox, gy = ry + oy;
                                if (gx >= 0 && gx < GuardW2 && gy >= 0 && gy < GuardH2) dst[gy * GuardW2 + gx] = val;
                            }
                    }
            }
        }

        private static void DrawBloodClusters2x2(BattleCanvas c, float progress, int shakeX, int shakeY, Color32 col)
        {
            var cc = new Col(col.r, col.g, col.b);
            for (int idx = 0; idx < _bloodClusters.Length; idx++)
            {
                var cl = _bloodClusters[idx];
                int cx2 = Mathf.RoundToInt((cl.ox + cl.dx * progress + shakeX) * 0.5f);
                int cy2 = Mathf.RoundToInt((cl.oy + cl.dy * progress + shakeY) * 0.5f);
                for (int y = 0; y < cl.bh; y++)
                {
                    int dy = cy2 + cl.by0 + y;
                    if (dy < 0 || dy >= GuardH2) continue;
                    int row = y * cl.bw;
                    for (int x = 0; x < cl.bw; x++)
                    {
                        if (!cl.mask[row + x]) continue;
                        int dx = cx2 + cl.bx0 + x;
                        if (dx >= 0 && dx < GuardW2) c.Rect(dx * 2, dy * 2, 2, 2, cc);
                    }
                }
            }
        }

        private static void DrawCleavedPieces2x2(BattleCanvas c, int baseOx, int baseOy, float progress, Color32 col, int padCells = 0)
        {
            if (_deathPieces == null) return;
            var cc = new Col(col.r, col.g, col.b);
            for (int p = 0; p < _deathPieces.Length; p++)
            {
                var pc = _deathPieces[p];
                float rad = pc.angDeg * progress * Mathf.Deg2Rad;
                float cos = Mathf.Cos(rad), sin = Mathf.Sin(rad);
                float pcx = baseOx * 0.5f + pc.x0 + pc.w * 0.5f + pc.dx * 0.5f * progress;
                float pcy = baseOy * 0.5f + pc.y0 + pc.h * 0.5f + pc.dy * 0.5f * progress;
                float hw = pc.w * 0.5f, hh = pc.h * 0.5f;
                for (int y = 0; y < pc.h; y++)
                    for (int x = 0; x < pc.w; x++)
                    {
                        if (!pc.mask[y * pc.w + x]) continue;
                        float lx = x - hw, ly = y - hh;
                        int rx = Mathf.RoundToInt(pcx + lx * cos - ly * sin);
                        int ry = Mathf.RoundToInt(pcy + lx * sin + ly * cos);
                        if (padCells == 0)
                        {
                            if (rx >= 0 && rx < GuardW2 && ry >= 0 && ry < GuardH2) c.Rect(rx * 2, ry * 2, 2, 2, cc);
                        }
                        else
                        {
                            for (int oy = -padCells; oy <= padCells; oy++)
                                for (int ox = -padCells; ox <= padCells; ox++)
                                {
                                    int gx = rx + ox, gy = ry + oy;
                                    if (gx >= 0 && gx < GuardW2 && gy >= 0 && gy < GuardH2) c.Rect(gx * 2, gy * 2, 2, 2, cc);
                                }
                        }
                    }
            }
        }

        private void DrawDiagonalGash2x2(Color32 col)
        {
            var cc = new Col(col.r, col.g, col.b);
            int cx2 = EX / 2, cy2 = LethalBarCy / 2;
            for (int t = -74; t <= 74; t++)
            {
                float u = 1f - Mathf.Abs(t) / 74f;
                int half = Mathf.Max(1, Mathf.RoundToInt(3f * u));
                int x2 = cx2 + t;
                int y2 = cy2 - Mathf.RoundToInt(t * (54f / 74f));
                for (int dy = -half; dy <= half; dy++)
                    if (x2 >= 0 && x2 < GuardW2 && y2 + dy >= 0 && y2 + dy < GuardH2)
                        _c.Rect(x2 * 2, (y2 + dy) * 2, 2, 2, cc);
            }
        }

        // =====================================================================
        //  2×2 dot 共通プリミティブ (Bayer ブルーム・アストロイド星・曲線斬撃)
        // =====================================================================

        private void FillScreen(Color32 col)
        {
            uint packed = BattleCanvas.Pack(col.r, col.g, col.b);
            var fb = _c.FB;
            for (int i = 0; i < fb.Length; i++) fb[i] = packed;
        }

        private static void BlitMask2x2(BattleCanvas c, bool[] mask, Color32 col)
        {
            var cc = new Col(col.r, col.g, col.b);
            for (int y2 = 0; y2 < GuardH2; y2++)
            {
                int row = y2 * GuardW2;
                for (int x2 = 0; x2 < GuardW2; x2++)
                    if (mask[row + x2]) c.Rect(x2 * 2, y2 * 2, 2, 2, cc);
            }
        }

        private void PutCell2(int x2, int y2, Col col)
        {
            if (x2 >= 0 && x2 < GuardW2 && y2 >= 0 && y2 < GuardH2)
                _c.Rect(x2 * 2, y2 * 2, 2, 2, col);
        }

        private void DrawBayerBloom2x2(int cx2, int cy2, float rx2, float ry2, Color32 colOut, Color32 colMid, Color32 colIn, float strength)
        {
            if (strength <= 0.03f) return;
            rx2 = Mathf.Max(2f, rx2); ry2 = Mathf.Max(2f, ry2);
            int x0 = Mathf.Max(0, Mathf.FloorToInt(cx2 - rx2)), x1 = Mathf.Min(GuardW2 - 1, Mathf.CeilToInt(cx2 + rx2));
            int y0 = Mathf.Max(30, Mathf.FloorToInt(cy2 - ry2)), y1 = Mathf.Min(108, Mathf.CeilToInt(cy2 + ry2));
            var cOut = new Col(colOut.r, colOut.g, colOut.b);
            var cMid = new Col(colMid.r, colMid.g, colMid.b);
            var cIn  = new Col(colIn.r, colIn.g, colIn.b);
            for (int y2 = y0; y2 <= y1; y2++)
            {
                float dy = (y2 - cy2) / ry2;
                float dy2 = dy * dy;
                for (int x2 = x0; x2 <= x1; x2++)
                {
                    float dx = (x2 - cx2) / rx2;
                    float r = Mathf.Sqrt(dx * dx + dy2);
                    if (r >= 1f) continue;
                    float b = (BattleCanvas.Bayer[(y2 & 3) * 4 + (x2 & 3)] + 0.5f) / 16f;
                    float intensity = Mathf.Pow(1f - r, 1.85f) * strength;
                    if (intensity > 0.62f && (intensity - 0.45f) * 1.8f > b) PutCell2(x2, y2, cIn);
                    else if (intensity > 0.28f && (intensity - 0.15f) * 1.4f > b) PutCell2(x2, y2, cMid);
                    else if (intensity * 1.15f > b) PutCell2(x2, y2, cOut);
                }
            }
        }

        private void DrawAstroid2x2(int cx2, int cy2, float rx2, float ry2, float alpha, float p, int diagLen2,
            Color32 colOut, Color32 colMid, Color32 colCore, float coreThresh, float midThresh)
        {
            if (alpha <= 0.03f || rx2 < 2f || ry2 < 2f) return;
            rx2 = Mathf.Max(1f, rx2); ry2 = Mathf.Max(1f, ry2);
            int x0 = Mathf.Max(0, Mathf.FloorToInt(cx2 - rx2) - 1), x1 = Mathf.Min(GuardW2 - 1, Mathf.CeilToInt(cx2 + rx2) + 1);
            int y0 = Mathf.Max(31, Mathf.FloorToInt(cy2 - ry2) - 1), y1 = Mathf.Min(107, Mathf.CeilToInt(cy2 + ry2) + 1);
            var cOut = new Col(colOut.r, colOut.g, colOut.b);
            var cMid = new Col(colMid.r, colMid.g, colMid.b);
            var cCor = new Col(colCore.r, colCore.g, colCore.b);
            for (int y2 = y0; y2 <= y1; y2++)
                for (int x2 = x0; x2 <= x1; x2++)
                {
                    float u = Mathf.Abs(x2 - cx2), v = Mathf.Abs(y2 - cy2);
                    float d = Mathf.Pow(u / rx2, p) + Mathf.Pow(v / ry2, p);
                    if (d > 1f) continue;
                    if (alpha < 0.98f && alpha <= (BattleCanvas.Bayer[(y2 & 3) * 4 + (x2 & 3)] + 0.5f) / 16f) continue;
                    PutCell2(x2, y2, d <= coreThresh ? cCor : (d <= midThresh ? cMid : cOut));
                }
            // 厳密 1-cell 連続 45° 斜光 (切れ切れにならない純 2×2 ドット斜線)
            if (diagLen2 > 1)
            {
                for (int k = 1; k <= diagLen2; k++)
                {
                    float frac = k / (float)diagLen2;
                    Col dc = frac < 0.38f ? cCor : (frac < 0.72f ? cMid : cOut);
                    for (int sy = -1; sy <= 1; sy += 2)
                        for (int sx = -1; sx <= 1; sx += 2)
                        {
                            int gx = cx2 + sx * k, gy = cy2 + sy * k;
                            if (gy < 31 || gy > 107) continue;
                            if (alpha < 0.98f && alpha <= (BattleCanvas.Bayer[(gy & 3) * 4 + (gx & 3)] + 0.5f) / 16f) continue;
                            PutCell2(gx, gy, dc);
                        }
                }
            }
        }

        /// <summary>厳密 240×135 セル単位 SDF ラスタライズによる左右対称三日月斬撃 (半ドットズレ・スタンプ段差なし)。</summary>
        private void DrawCurvedSlash2x2(float cx2, float cy2, float rx2, float ry2, float a0, float a1, float maxHalfW, Color32 colOut, Color32 colCore, float alpha)
        {
            if (alpha <= 0.03f) return;
            var cOut = new Col(colOut.r, colOut.g, colOut.b);
            var cCor = new Col(colCore.r, colCore.g, colCore.b);
            int pad = Mathf.CeilToInt(maxHalfW) + 2;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(cx2 - rx2) - pad);
            int x1 = Mathf.Min(GuardW2 - 1, Mathf.CeilToInt(cx2 + rx2) + pad);
            int y0 = Mathf.Max(30, Mathf.FloorToInt(cy2 - ry2) - pad);
            int y1 = Mathf.Min(GuardH2 - 1, Mathf.CeilToInt(cy2 + ry2) + pad);
            float invSpan = 1f / Mathf.Max(0.01f, a1 - a0);
            for (int y2 = y0; y2 <= y1; y2++)
            {
                float ny = (y2 - cy2) / ry2;
                for (int x2 = x0; x2 <= x1; x2++)
                {
                    float nx = (x2 - cx2) / rx2;
                    float a = Mathf.Atan2(ny, nx);
                    if (a < a0 || a > a1) continue;
                    float u = (a - a0) * invSpan;
                    float halfW = maxHalfW * Mathf.Sin(u * Mathf.PI);
                    if (halfW < 0.45f) continue;
                    float ex = cx2 + Mathf.Cos(a) * rx2;
                    float ey = cy2 + Mathf.Sin(a) * ry2;
                    float dx = x2 - ex, dy = y2 - ey;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (dist > halfW) continue;
                    if (alpha < 0.98f && alpha <= (BattleCanvas.Bayer[(y2 & 3) * 4 + (x2 & 3)] + 0.5f) / 16f) continue;
                    PutCell2(x2, y2, dist <= halfW * 0.48f ? cCor : cOut);
                }
            }
        }

        private void DrawCenterText1x(string s, int cx, int y, Color32 col)
        {
            if (string.IsNullOrEmpty(s)) return;
            int x = cx - Game2DJpFont.Width(s) / 2;
            var edge = new Col(10, 8, 10);
            Game2DJpFont.Draw((px, py) => _c.Rect(px - 1, py - 1, 3, 3, edge), s, x, y);
            var cc = new Col(col.r, col.g, col.b);
            Game2DJpFont.Draw((px, py) => _c.Put(px, py, cc), s, x, y);
        }
    }
}
