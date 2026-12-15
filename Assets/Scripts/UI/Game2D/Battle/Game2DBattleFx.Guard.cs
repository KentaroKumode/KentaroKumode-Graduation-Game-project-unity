using System.Collections.Generic;
using UnityEngine;

namespace UI.Game2D.Battle
{
    /// <summary>
    /// 厳密 <c>LcdGrid2x</c> (240×135 → 480×270 の 2×2 dot) ドーンブリンガー風ガード＆ジャスト防御 VFX (v12 確定仕様) +
    /// 条件付きシールド粒子爆発反撃 (反撃ダメージ &gt; 0 の時のみ発火・剣斬撃なし・英語テキストなし)。
    /// </summary>
    public partial class Game2DBattleFx
    {
        private const int GuardW2 = W / 2, GuardH2 = H / 2; // 240 x 135
        private const float GuardCx2 = EX * 0.5f, GuardCy2 = 78f;
        private const float GuardCounterExplodeAt = 0.24f;

        private static readonly Color32[] GuardCyanRamp =
        {
            new Color32( 16,  48,  76, 255), // 0: Deep ice navy
            new Color32( 38, 116, 162, 255), // 1: Mid cerulean
            new Color32( 78, 186, 236, 255), // 2: Clear aqua (水色)
            new Color32(150, 232, 255, 255), // 3: Bright sky cyan
            new Color32(214, 248, 255, 255), // 4: Pale ice highlight
            new Color32(252, 255, 255, 255), // 5: White core
        };

        private static readonly Color32[] GuardGoldRamp =
        {
            new Color32( 58,  32,   8, 255), // 0: Deep bronze shadow
            new Color32(156,  86,  24, 255), // 1: Dawn amber
            new Color32(224, 152,  54, 255), // 2: Rich gold
            new Color32(255, 208, 114, 255), // 3: Bright dawn gold
            new Color32(255, 242, 188, 255), // 4: Morning light cream
            new Color32(255, 255, 255, 255), // 5: Pure white core
        };

        // 6 頂点ヒーターシールド正規化輪郭 (legend-dawnbringer.js / v12 準拠)
        private static readonly (float x, float y)[] HeaterVerts =
        {
            ( 0.00f, -1.04f),
            ( 0.84f, -0.76f),
            ( 0.76f,  0.14f),
            ( 0.00f,  1.06f),
            (-0.76f,  0.14f),
            (-0.84f, -0.76f),
        };

        private struct GuardSpark2x
        {
            public float x, y, vx, vy, age, life, grav;
            public Color32 col;
            public bool burstShard;
        }

        private bool _enemyAttackedTurn, _enemyJustGuardTurn;
        private int _enemyCounterDmgTurn, _enemyHpAfterCounter;

        private bool _guardActive, _guardJust, _guardImpacted;
        private float _guardAge, _guardHitAge, _guardDim, _guardFlash;
        private bool _guardCounterPending;
        private int _guardCounterDmg, _guardCounterTargetHp;
        private float _guardCounterBurstT = -1f;
        private readonly List<GuardSpark2x> _guardSparks = new List<GuardSpark2x>(96);

        private void ClearGuardFx()
        {
            _guardActive = false; _guardJust = false; _guardImpacted = false;
            _guardAge = 0f; _guardHitAge = 0f; _guardDim = 0f; _guardFlash = 0f;
            _guardCounterPending = false; _guardCounterDmg = 0; _guardCounterBurstT = -1f;
            _guardSparks.Clear();
        }

        private bool IsGuardCounterBusy => _guardCounterPending || (_guardCounterBurstT >= 0f && _guardCounterBurstT < 0.34f);

        /// <summary>ジャスト防御発動演出中の HP GUI アウトライン発光強度 (0..1)。着弾直後は 1.0 の白金ピーク、その後 0.96s にかけて減衰。</summary>
        public float JustGuardGlowStrength
        {
            get
            {
                if (!_guardActive || !_guardJust) return 0f;
                if (!_guardImpacted) return 0.72f;
                const float hold = 0.16f;
                const float dur = 0.96f;
                if (_guardHitAge <= hold) return 1f;
                float u = Mathf.Clamp01((_guardHitAge - hold) / (dur - hold));
                return (1f - u) * (1f - u);
            }
        }

        /// <summary>敵攻撃の 0 ダメ防御に先立ち、着弾直前 (0.06s 前) からヒーターシールドを立ち上げる。</summary>
        private void BeginGuardShieldPreRise(bool isJust)
        {
            _guardActive = true;
            _guardJust = isJust;
            _guardImpacted = false;
            _guardAge = 0f;
            _guardHitAge = 0f;
            _guardDim = 0f;
            _guardFlash = 0f;
            _guardCounterPending = false;
            _guardCounterBurstT = -1f;
        }

        /// <summary>敵攻撃の着弾フレームで 0 ダメ防御 (通常水色 / ジャスト金色) を炸裂させる。counterDmg &gt; 0 の時のみ粒子爆発反撃を予約。</summary>
        private void OnGuardShieldImpact(bool isJust, int counterDmg, int enemyHpAfterCounter)
        {
            if (!_guardActive) BeginGuardShieldPreRise(isJust);
            _guardJust = isJust;
            _guardImpacted = true;
            _guardHitAge = 0f;
            _guardFlash = isJust ? 0.90f : 0.72f;
            _guardDim = isJust ? 0.24f : 0f;
            _freeze = isJust ? 0.08f : 0.03f;
            _shake = isJust ? 1.05f : 0.45f;

            var ramp = isJust ? GuardGoldRamp : GuardCyanRamp;
            int n = isJust ? 36 : 18;
            for (int i = 0; i < n; i++)
            {
                float a = (i / (float)n) * Mathf.PI * 2f + UnityEngine.Random.Range(-0.18f, 0.18f);
                float sp = isJust ? UnityEngine.Random.Range(38f, 112f) : UnityEngine.Random.Range(28f, 72f);
                int ci = isJust ? UnityEngine.Random.Range(2, 6) : UnityEngine.Random.Range(3, 6);
                _guardSparks.Add(new GuardSpark2x
                {
                    x = GuardCx2,
                    y = GuardCy2 - 2f,
                    vx = Mathf.Cos(a) * sp,
                    vy = Mathf.Sin(a) * sp,
                    age = 0f,
                    life = isJust ? UnityEngine.Random.Range(0.24f, 0.52f) : UnityEngine.Random.Range(0.18f, 0.36f),
                    grav = isJust ? 0f : 120f,
                    col = ramp[ci],
                    burstShard = false,
                });
            }

            if (counterDmg > 0)
            {
                _guardCounterPending = true;
                _guardCounterDmg = counterDmg;
                _guardCounterTargetHp = Mathf.Max(0, enemyHpAfterCounter);
            }
            if (isJust) Game2DSfx.PlayOrFallback("just_guard", "block", 1.0f, 1.0f, -1f, 1.25f);
            else Game2DSfx.Play("block", 0.85f, 1.0f);
        }

        private void StepGuardFx(float dt)
        {
            if (_guardActive)
            {
                _guardAge += dt;
                if (_guardImpacted) _guardHitAge += dt;
                float dur = _guardJust ? 0.96f : 0.82f;
                if (_guardJust && _guardImpacted)
                {
                    const float freezeDur = 0.08f;
                    _guardDim = _guardHitAge < freezeDur
                        ? 0.24f
                        : 0.24f * Mathf.Clamp01(1f - (_guardHitAge - freezeDur) / 0.32f);
                }
                else _guardDim = 0f;

                if (_guardCounterPending && _guardImpacted && _guardHitAge >= GuardCounterExplodeAt)
                {
                    FireGuardCounterExplosion();
                }

                if (_guardAge >= dur)
                {
                    _guardActive = false;
                    _guardDim = 0f;
                }
            }
            if (_guardCounterBurstT >= 0f)
            {
                _guardCounterBurstT += dt;
                if (_guardCounterBurstT >= 0.42f) _guardCounterBurstT = -1f;
            }

            for (int i = _guardSparks.Count - 1; i >= 0; i--)
            {
                var sp = _guardSparks[i];
                sp.age += dt;
                if (sp.age >= sp.life) { _guardSparks.RemoveAt(i); continue; }
                float drag = sp.burstShard ? 0.92f : (_guardJust ? 0.97f : 1f);
                sp.vx *= drag;
                sp.vy = sp.vy * drag + sp.grav * dt;
                sp.x += sp.vx * dt;
                sp.y += sp.vy * dt;
                _guardSparks[i] = sp;
            }
        }

        /// <summary>反撃ダメージ &gt; 0 の時のみ発火するシールド粒子爆発 (剣斬撃なし): 盾の結晶粒子が敵へ向けて爆散して着弾する。</summary>
        private void FireGuardCounterExplosion()
        {
            _guardCounterPending = false;
            _guardCounterBurstT = 0f;
            int dmg = _guardCounterDmg;
            bool isGold = _guardJust;
            var ramp = isGold ? GuardGoldRamp : GuardCyanRamp;

            // 盾の輪郭・中央から敵胴体 (EX/2, (FLOOR-66)/2) へ向けて 44 粒の 2×2 結晶粒子を爆散
            float targetX2 = EX * 0.5f, targetY2 = (FLOOR - 64) * 0.5f;
            for (int i = 0; i < 44; i++)
            {
                float a = (i / 44f) * Mathf.PI * 2f + UnityEngine.Random.Range(-0.15f, 0.15f);
                float r0 = UnityEngine.Random.Range(2f, 16f);
                float sx = GuardCx2 + Mathf.Cos(a) * r0;
                float sy = GuardCy2 + Mathf.Sin(a) * r0 * 0.95f;
                float spd = UnityEngine.Random.Range(55f, 155f);
                // 半数は敵の中心へ収束しながら爆散、半数は放射状に飛び散る
                float vx, vy;
                if ((i & 1) == 0)
                {
                    float dx = targetX2 - sx + UnityEngine.Random.Range(-14f, 14f);
                    float dy = targetY2 - sy + UnityEngine.Random.Range(-16f, 12f);
                    float len = Mathf.Max(1f, Mathf.Sqrt(dx * dx + dy * dy));
                    vx = (dx / len) * spd;
                    vy = (dy / len) * spd;
                }
                else
                {
                    vx = Mathf.Cos(a) * spd;
                    vy = Mathf.Sin(a) * spd - 22f;
                }
                _guardSparks.Add(new GuardSpark2x
                {
                    x = sx,
                    y = sy,
                    vx = vx,
                    vy = vy,
                    age = 0f,
                    life = UnityEngine.Random.Range(0.20f, 0.42f),
                    grav = 48f,
                    col = ramp[UnityEngine.Random.Range(2, 6)],
                    burstShard = true,
                });
            }

            _flashE = 1f;
            _recoilT = 0f;
            _recoilHeavy = isGold;
            _shake = Mathf.Max(_shake, isGold ? 0.95f : 0.65f);
            _ehp = Mathf.Min(_ehp, _guardCounterTargetHp);
            var dmgCol = isGold ? new Col(255, 232, 160) : new Col(150, 232, 255);
            _dmgs.Add(new Dmg { x = EX + 20, y = FLOOR - 108, v = dmg, c = dmgCol, crit = isGold, life = 1.0f });
            Game2DSfx.PlayOrFallback("guard_counter", "hit_enemy", 0.9f, isGold ? 1.08f : 1.0f, -1f, isGold ? 1.18f : 1.08f);
        }

        /// <summary>ジャスト防御ヒットストップ中の微暗転 (舞台のみ 24%・HUD より奥に掛ける)。</summary>
        private void ApplyGuardStageDim()
        {
            if (_guardDim <= 0.01f) return;
            float keep = 1f - _guardDim;
            var fb = _c.FB;
            for (int i = 0; i < W * H; i++)
            {
                uint v = fb[i];
                fb[i] = BattleCanvas.Pack(
                    (int)((v & 255) * keep),
                    (int)(((v >> 8) & 255) * keep),
                    (int)(((v >> 16) & 255) * keep));
            }
        }

        /// <summary>LcdGrid2x (240×135 → 2×2 dot) ドーンブリンガー風ヒーターシールド＋粒子＋反撃爆散を描画する。</summary>
        private void DrawGuardOverlay2x()
        {
            if (!_guardActive && _guardSparks.Count == 0 && _guardCounterBurstT < 0f) return;

            if (_guardActive)
            {
                var ramp = _guardJust ? GuardGoldRamp : GuardCyanRamp;
                float riseDur = _guardJust ? 0.06f : 0.07f;
                float riseU = Mathf.Clamp01(_guardAge / riseDur);
                float riseE = 1f - (1f - riseU) * (1f - riseU) * (1f - riseU);
                float holdEnd = _guardJust ? 0.68f : 0.56f;
                float fadeDur = _guardJust ? 0.28f : 0.26f;
                float fade = _guardAge < holdEnd ? 1f : Mathf.Clamp01(1f - (_guardAge - holdEnd) / fadeDur);

                float s2Now, cy2Now, flNow, hwNow, uAnim;
                if (_guardJust)
                {
                    const float freezeDur = 0.08f;
                    bool inFreeze = _guardImpacted && _guardHitAge < freezeDur;
                    float pa = _guardImpacted ? Mathf.Max(0f, _guardHitAge - freezeDur) : 0f;
                    s2Now = 19.0f * (0.84f + 0.16f * riseE) + (inFreeze ? 1.2f : 0f);
                    cy2Now = GuardCy2 + (1f - riseE) * 5.0f;
                    flNow = inFreeze ? (_guardHitAge < 0.04f ? 0.90f : 0.45f) : (_guardImpacted ? Mathf.Max(0f, 0.45f - pa * 3.0f) : 0f);
                    hwNow = _guardImpacted ? (inFreeze ? 0.04f : Mathf.Clamp01(pa / 0.36f)) : 0f;
                    uAnim = _guardImpacted && !inFreeze ? pa / 0.80f : 0f;
                }
                else
                {
                    float recoil = _guardImpacted ? (1f - Mathf.Clamp01(_guardHitAge / 0.12f)) * 1.5f : 0f;
                    s2Now = 16.5f * (0.86f + 0.14f * riseE) + recoil * 0.25f;
                    cy2Now = GuardCy2 + (1f - riseE) * 5.0f + recoil;
                    flNow = _guardImpacted ? Mathf.Max(0f, 1f - _guardHitAge / 0.08f) * 0.72f : 0f;
                    hwNow = _guardImpacted ? Mathf.Clamp01(_guardHitAge / 0.34f) : 0f;
                    uAnim = _guardImpacted ? _guardHitAge / 0.76f : 0f;
                }

                DrawDawnbringerShield2x(GuardCx2, cy2Now, s2Now, ramp, uAnim, fade * riseE, _guardJust, flNow, hwNow);
            }

            // 条件付きシールド粒子爆発の瞬間菱形フラッシュ (LcdGrid2x 2×2 dot・剣斬撃なし)
            if (_guardCounterBurstT >= 0f && _guardCounterBurstT < 0.24f)
            {
                float bu = _guardCounterBurstT / 0.24f;
                float a = 1f - bu;
                var ramp = _guardJust ? GuardGoldRamp : GuardCyanRamp;
                float bx2 = EX * 0.5f, by2 = (FLOOR - 66) * 0.5f;
                float r = 4f + 22f * (1f - (1f - bu) * (1f - bu));
                // 菱形衝撃リング (2×2 dot)
                Line2x(bx2, by2 - r, bx2 + r, by2, bu < 0.35f ? ramp[5] : ramp[3], a);
                Line2x(bx2 + r, by2, bx2, by2 + r, bu < 0.35f ? ramp[5] : ramp[3], a);
                Line2x(bx2, by2 + r, bx2 - r, by2, bu < 0.35f ? ramp[5] : ramp[3], a);
                Line2x(bx2 - r, by2, bx2, by2 - r, bu < 0.35f ? ramp[5] : ramp[3], a);
                if (bu < 0.45f)
                {
                    float coreU = 1f - bu / 0.45f;
                    int arm = Mathf.RoundToInt(14f * coreU);
                    Line2x(bx2 - arm, by2, bx2 + arm, by2, ramp[5], coreU);
                    Line2x(bx2, by2 - arm, bx2, by2 + arm, ramp[5], coreU);
                }
            }

            // 2×2 dot シールド火花 & 反撃爆散粒子
            for (int i = 0; i < _guardSparks.Count; i++)
            {
                var sp = _guardSparks[i];
                float su = sp.age / sp.life;
                float a = sp.burstShard ? (1f - su * 0.72f) : (1f - su * (_guardJust ? 0.65f : 1f));
                Put2x(sp.x, sp.y, sp.col, a);
            }
        }

        private void DrawDawnbringerShield2x(float cx2, float cy2, float s2, Color32[] ramp,
            float uAnim, float fade, bool isJust, float flash, float hitWave)
        {
            if (fade <= 0.02f || s2 < 4f) return;

            float[] px = new float[6], py = new float[6];
            for (int i = 0; i < 6; i++)
            {
                px[i] = cx2 + HeaterVerts[i].x * s2;
                py[i] = cy2 + HeaterVerts[i].y * s2;
            }

            // 1) ジャスト防御のみ: 外周回転八角ルーン枠 + 頂点ダイヤ鋲
            if (isJust && uAnim < 0.78f)
            {
                float cu = Mathf.Clamp01(uAnim / 0.78f);
                float octR = s2 * (1.30f + 0.34f * (1f - (1f - cu) * (1f - cu) * (1f - cu)));
                float rot = -Mathf.PI * 0.5f + cu * 0.22f;
                float octA = fade * (1f - 0.75f * Mathf.Max(0f, (cu - 0.45f) / 0.55f));
                var segCol = cu < 0.25f ? ramp[4] : ramp[3];
                var tipCol = cu < 0.40f ? ramp[5] : ramp[4];

                float[] ox = new float[8], oy = new float[8];
                for (int i = 0; i < 8; i++)
                {
                    float a = rot + i * (Mathf.PI * 2f / 8f);
                    ox[i] = cx2 + Mathf.Cos(a) * octR * 1.04f;
                    oy[i] = cy2 + Mathf.Sin(a) * octR * 0.94f;
                }
                for (int i = 0; i < 8; i++)
                {
                    int j = (i + 1) & 7;
                    float ax = ox[i], ay = oy[i], bx = ox[j], by = oy[j];
                    Line2x(ax, ay, ax + (bx - ax) * 0.32f, ay + (by - ay) * 0.32f, segCol, octA);
                    Line2x(ax + (bx - ax) * 0.68f, ay + (by - ay) * 0.68f, bx, by, segCol, octA);
                    Put2x(ax, ay, tipCol, octA);
                    if (octA > 0.45f)
                    {
                        Put2x(ax - 1f, ay, ramp[2], octA * 0.85f);
                        Put2x(ax + 1f, ay, ramp[2], octA * 0.85f);
                        Put2x(ax, ay - 1f, ramp[2], octA * 0.85f);
                        Put2x(ax, ay + 1f, ramp[2], octA * 0.85f);
                    }
                }
            }

            // 2) ジャスト防御のみ: 外周 8 方向放射光針
            if (isJust && uAnim < 0.46f)
            {
                float fu = uAnim / 0.46f;
                float rayA = fade * (1f - fu * fu);
                for (int i = 0; i < 8; i++)
                {
                    float a = (i / 8f) * Mathf.PI * 2f + Mathf.PI / 8f;
                    float d0 = s2 * (1.02f + 0.32f * fu);
                    float d1 = d0 + ((i & 1) == 0 ? 11.5f : 7.5f) * (1f - 0.45f * fu);
                    float x0 = cx2 + Mathf.Cos(a) * d0, y0 = cy2 + Mathf.Sin(a) * d0 * 0.94f;
                    float x1 = cx2 + Mathf.Cos(a) * d1, y1 = cy2 + Mathf.Sin(a) * d1 * 0.94f;
                    float xm = (x0 + x1) * 0.5f, ym = (y0 + y1) * 0.5f;
                    Line2x(x0, y0, xm, ym, ramp[5], rayA);
                    Line2x(xm, ym, x1, y1, ramp[3], rayA * 0.85f);
                }
            }

            // 3) ヒーターシールド本体 (240×135 厳密 Bayer 4×4 網点半透明四分割 + 斜め十字 + 十字紋 + 内ベベル)
            int minX = Mathf.Max(0, Mathf.FloorToInt(cx2 - s2 * 0.96f));
            int maxX = Mathf.Min(GuardW2 - 1, Mathf.CeilToInt(cx2 + s2 * 0.96f));
            int minY = Mathf.Max(0, Mathf.FloorToInt(cy2 - s2 * 1.12f));
            int maxY = Mathf.Min(GuardH2 - 1, Mathf.CeilToInt(cy2 + s2 * 1.12f));
            float crossY = -s2 * 0.16f;
            float crossVHalf = isJust ? 1.15f : 0.85f;
            float crossHHalf = isJust ? 1.10f : 0.85f;
            float crossHLim = s2 * 0.72f;
            float saltireCy = -s2 * 0.12f;

            // 辺の法線と長さを事前計算
            float[] ex = new float[6], ey = new float[6], invLen = new float[6];
            for (int i = 0; i < 6; i++)
            {
                int j = (i + 1) % 6;
                ex[i] = px[j] - px[i];
                ey[i] = py[j] - py[i];
                float l = Mathf.Sqrt(ex[i] * ex[i] + ey[i] * ey[i]);
                invLen[i] = l > 0.0001f ? 1f / l : 1f;
            }

            for (int y2 = minY; y2 <= maxY; y2++)
            {
                float ly = y2 - cy2;
                for (int x2 = minX; x2 <= maxX; x2++)
                {
                    float minD = 1e9f;
                    bool inside = true;
                    for (int i = 0; i < 6; i++)
                    {
                        float sd = (-(x2 - px[i]) * ey[i] + (y2 - py[i]) * ex[i]) * invLen[i];
                        if (sd < 0f) { inside = false; break; }
                        if (sd < minD) minD = sd;
                    }
                    if (!inside) continue;

                    float lx = x2 - cx2;
                    bool diagQ = (lx < 0f && ly < crossY) || (lx >= 0f && ly >= crossY);
                    int cidx = diagQ ? 2 : 1;
                    float opa = isJust ? (diagQ ? 0.50f : 0.30f) : (diagQ ? 0.38f : 0.22f);

                    if (minD > 2.2f && Mathf.Abs(Mathf.Abs(lx) * 0.92f - Mathf.Abs(ly - saltireCy) * 0.78f) < 0.72f)
                    {
                        cidx = isJust ? 3 : 2;
                        opa = isJust ? 0.62f : 0.44f;
                    }
                    if (Mathf.Abs(lx) < crossVHalf || (Mathf.Abs(ly - crossY) < crossHHalf && Mathf.Abs(lx) < crossHLim))
                    {
                        cidx = isJust ? 4 : 3;
                        opa = isJust ? 0.96f : 0.84f;
                    }
                    bool ulSpec = (lx * -0.7f + ly * -0.7f) > s2 * 0.28f;
                    if (minD >= 1.2f && minD < 2.5f)
                    {
                        cidx = ulSpec ? (isJust ? 4 : 3) : (isJust ? 2 : 1);
                        opa = isJust ? 0.84f : 0.64f;
                    }
                    else if (minD < 1.2f)
                    {
                        cidx = (ulSpec || flash > 0.4f) ? 5 : (isJust ? 4 : 3);
                        opa = isJust ? 0.99f : 0.94f;
                    }

                    if (flash > 0.15f)
                    {
                        cidx = Mathf.Min(5, cidx + (flash > 0.6f ? 2 : 1));
                        opa = Mathf.Min(1f, opa + flash * 0.28f);
                    }
                    opa *= fade;
                    if (opa <= 0.01f) continue;

                    float th = (BattleCanvas.Bayer[(y2 & 3) * 4 + (x2 & 3)] + 0.5f) / 16f;
                    if (opa >= th)
                    {
                        var col = ramp[cidx];
                        _c.Rect(x2 * 2, y2 * 2, 2, 2, new Col(col.r, col.g, col.b));
                    }
                }
            }

            // 4) 1 論理ドット (2×2 px) 外周輪郭線
            for (int i = 0; i < 6; i++)
            {
                int j = (i + 1) % 6;
                bool specSide = (i == 5 || i == 0);
                var rimCol = (flash > 0.35f || (isJust && specSide)) ? ramp[5] : (specSide ? ramp[4] : ramp[3]);
                Line2x(px[i], py[i], px[j], py[j], rimCol, fade * (isJust ? 0.98f : 0.92f));
            }

            // 5) 中央ダイヤ鋲 (240×135 セル)
            int br = isJust ? 3 : 2;
            int byC = Mathf.RoundToInt(cy2 - s2 * 0.16f);
            for (int dy = -br; dy <= br; dy++)
            {
                int span = br - Mathf.Abs(dy);
                for (int dx = -span; dx <= span; dx++)
                {
                    int manh = Mathf.Abs(dx) + Mathf.Abs(dy);
                    var col = manh <= 1 ? ramp[5] : (manh >= br ? ramp[4] : ramp[3]);
                    Put2x(cx2 + dx, byC + dy, col, fade * (isJust ? 0.99f : 0.90f));
                }
            }

            // 6) 中央鋲の鋭いスピンドル閃光 (盾を覆い隠さない 1 セル針)
            if (isJust && uAnim < 0.38f)
            {
                float gu = 1f - uAnim / 0.38f;
                int hx = Mathf.RoundToInt((28f + 20f * (1f - gu)) * gu);
                int hy = Mathf.RoundToInt((14f + 7f * (1f - gu)) * gu);
                if (hx >= 2) Line2x(cx2 - hx, byC, cx2 + hx, byC, ramp[5], fade * gu);
                if (hy >= 2) Line2x(cx2, byC - hy, cx2, byC + hy, ramp[5], fade * gu);
                int dg = Mathf.RoundToInt(8f * gu);
                if (dg >= 2)
                {
                    Line2x(cx2 - dg, byC - dg, cx2 + dg, byC + dg, ramp[4], fade * gu * 0.85f);
                    Line2x(cx2 - dg, byC + dg, cx2 + dg, byC - dg, ramp[4], fade * gu * 0.85f);
                }
            }
            else if (!isJust && uAnim < 0.16f)
            {
                float gu = 1f - uAnim / 0.16f;
                int hx = Mathf.RoundToInt(10f * gu), hy = Mathf.RoundToInt(6f * gu);
                if (hx >= 2) Line2x(cx2 - hx, byC, cx2 + hx, byC, ramp[5], fade * gu * 0.90f);
                if (hy >= 2) Line2x(cx2, byC - hy, cx2, byC + hy, ramp[4], fade * gu * 0.80f);
            }

            // 7) 相似ヒーターシールド衝撃波 (ジャスト防御は 2 重波)
            int waveCnt = isJust ? 2 : 1;
            for (int wi = 0; wi < waveCnt; wi++)
            {
                float wv = wi == 0 ? hitWave : (hitWave - 0.30f);
                if (wv <= 0.01f || wv >= 1f) continue;
                float ew = 1f - (1f - wv) * (1f - wv) * (1f - wv);
                float sc = 1.04f + (isJust ? 0.72f : 0.46f) * ew;
                float wa = (1f - wv * 0.88f) * fade;
                var wCol = wv < 0.25f ? ramp[5] : (wv < 0.58f ? ramp[4] : ramp[2]);
                for (int i = 0; i < 6; i++)
                {
                    int j = (i + 1) % 6;
                    Line2x(cx2 + (px[i] - cx2) * sc, cy2 + (py[i] - cy2) * sc,
                           cx2 + (px[j] - cx2) * sc, cy2 + (py[j] - cy2) * sc, wCol, wa);
                }
            }
        }

        private void Put2x(float x2, float y2, Color32 col, float alpha = 1f)
        {
            int ix = Mathf.RoundToInt(x2), iy = Mathf.RoundToInt(y2);
            if (ix < 0 || ix >= GuardW2 || iy < 0 || iy >= GuardH2) return;
            if (alpha < 0.99f)
            {
                float th = (BattleCanvas.Bayer[(iy & 3) * 4 + (ix & 3)] + 0.5f) / 16f;
                if (alpha < th) return;
            }
            _c.Rect(ix * 2, iy * 2, 2, 2, new Col(col.r, col.g, col.b));
        }

        private void Line2x(float x0, float y0, float x1, float y1, Color32 col, float alpha = 1f)
        {
            int ax0 = Mathf.RoundToInt(x0), ay0 = Mathf.RoundToInt(y0);
            int ax1 = Mathf.RoundToInt(x1), ay1 = Mathf.RoundToInt(y1);
            int dx = Mathf.Abs(ax1 - ax0), dy = -Mathf.Abs(ay1 - ay0);
            int sx = ax0 < ax1 ? 1 : -1, sy = ay0 < ay1 ? 1 : -1;
            int err = dx + dy;
            for (int step = 0; step < 600; step++)
            {
                Put2x(ax0, ay0, col, alpha);
                if (ax0 == ax1 && ay0 == ay1) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; ax0 += sx; }
                if (e2 <= dx) { err += dx; ay0 += sy; }
            }
        }
    }
}
