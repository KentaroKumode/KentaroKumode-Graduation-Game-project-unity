using System;
using CombatSystem;
using ItemSystem.PassiveSkills;
using UnityEngine;

namespace UI.Game2D.Battle
{
    /// <summary>
    /// 戦闘 HUD 中左の 3 軸専用計器 (装填・臨界・充電、統一サイズ 108×18・左アイコン窓は整備盤/航行 4 枠ラックと完全統一した 1:1 spark_* 軸アイコン・
    /// 右端は実インク中央揃え Q3 `?` タグ) の描画およびリアルタイム物理/演出状態管理。
    /// </summary>
    public sealed class Game2DBattleGauges
    {
        public const int GaugeW = BattleLcdLayout.BattleGaugeW; // 108

        // ── Support (装填) アニメ状態 ──
        private struct BrassCasing
        {
            public bool active;
            public float x, y, vx, vy, age, life;
            public int spinSeed;
        }

        private int _prevAmmo = -1;
        private int _feedSlot = -1, _feedEnd = -1, _feedStage;
        private float _feedStageT;
        private int _fireSlotLo = -1, _fireSlotHi = -1, _fireStage;
        private float _fireT;
        private float _primeFlash, _glintPos = -99f, _glintIdleT;
        private int _supHousingDx, _supIconDy;
        private float _supKickT;
        private readonly BrassCasing[] _casings = new BrassCasing[12];
        private int _casingCursor;

        // ── Heat (臨界) アニメ状態 (3 段階熱曲線) ──
        private struct SmokePuff
        {
            public bool active;
            public float x, y, vx, vy, age, life;
            public bool steam;
            public byte size;
        }

        private struct EmberSpark
        {
            public bool active;
            public float x, y, vx, vy, age, life;
        }

        private int _prevMeter = -1;
        private float _finHeat, _burstFlash, _purgeT, _smokeEmitT, _heatClock;
        private uint _heatRng = 0x51a7c31du;
        private readonly SmokePuff[] _puffs = new SmokePuff[18];
        private int _puffCursor;
        private readonly EmberSpark[] _embers = new EmberSpark[14];
        private int _emberCursor;

        // ── Charge (充電) アニメ状態 ──
        private int _prevCharge = -1;
        private float _ignitionFlash;
        private float _chargeClock;

        public void Reset()
        {
            _prevAmmo = -1; _feedSlot = -1; _feedEnd = -1; _feedStage = 0; _feedStageT = 0f;
            _fireSlotLo = -1; _fireSlotHi = -1; _fireStage = 0; _fireT = 0f;
            _primeFlash = 0f; _glintPos = -99f; _glintIdleT = 0f; _supHousingDx = 0; _supIconDy = 0; _supKickT = 0f;
            Array.Clear(_casings, 0, _casings.Length);

            _prevMeter = -1; _finHeat = 0f; _burstFlash = 0f; _purgeT = 0f; _smokeEmitT = 0f; _heatClock = 0f;
            Array.Clear(_puffs, 0, _puffs.Length);
            Array.Clear(_embers, 0, _embers.Length);

            _prevCharge = -1; _ignitionFlash = 0f; _chargeClock = 0f;
        }

        private uint NextRng()
        {
            _heatRng ^= _heatRng << 13;
            _heatRng ^= _heatRng >> 17;
            _heatRng ^= _heatRng << 5;
            return _heatRng;
        }

        private float RngRange(float lo, float hi) => lo + (NextRng() & 0xFFFFu) / 65535f * (hi - lo);

        // =========================================================================
        //  UPDATE STEP
        // =========================================================================

        public void Step(float dt, bool hasSupport, int ammo, int cap, bool hasHeat, int meter, int thresh, bool hasCharge, int charge)
        {
            if (dt <= 0f) return;
            StepSupport(dt, hasSupport, ammo, cap);
            StepHeat(dt, hasHeat, meter, thresh);
            StepCharge(dt, hasCharge, charge);
        }

        private void StepSupport(float dt, bool active, int ammo, int cap)
        {
            if (!active) { _prevAmmo = -1; return; }
            int clamped = Mathf.Clamp(ammo, 0, Mathf.Max(1, cap));
            bool full = cap > 0 && clamped >= cap;

            if (_prevAmmo < 0)
            {
                _prevAmmo = clamped;
                if (full) _glintIdleT = 1.6f;
                return;
            }

            if (clamped > _prevAmmo)
            {
                // リロード装填: 増えた弾を順次上から落下挿入
                int firstNew = Mathf.Clamp(_prevAmmo, 0, 11);
                int lastNew = Mathf.Clamp(clamped - 1, 0, 11);
                if (_feedSlot < 0) { _feedSlot = firstNew; _feedEnd = lastNew; _feedStage = 0; _feedStageT = 0f; }
                else { _feedEnd = Mathf.Max(_feedEnd, lastNew); }

                if (full && _prevAmmo < cap)
                {
                    _primeFlash = 1f;
                    _supHousingDx = 1;
                    _supKickT = 0.07f;
                    _glintPos = -1.5f;
                    _glintIdleT = 0f;
                }
            }
            else if (clamped < _prevAmmo)
            {
                // 射撃・消費: マズルフラッシュ + -1px リコイル + 空薬莢排出
                _feedSlot = -1; _feedEnd = -1;
                _fireSlotLo = Mathf.Clamp(clamped, 0, 11);
                _fireSlotHi = Mathf.Clamp(_prevAmmo - 1, 0, 11);
                _fireStage = 0; _fireT = 0f;
                _supHousingDx = -1;
                _supKickT = 0.06f;
                for (int sl = _fireSlotLo; sl <= _fireSlotHi; sl++)
                    SpawnCasing(sl);
            }
            _prevAmmo = clamped;

            // リロード 4 段階進行 (0: -4px -> 1: -2px -> 2: +1px 着座衝撃 -> 3: 0px 収束)
            _supIconDy = 0;
            if (_feedSlot >= 0)
            {
                _feedStageT += dt;
                const float stageDur = 0.042f;
                while (_feedStageT >= stageDur && _feedSlot >= 0)
                {
                    _feedStageT -= stageDur;
                    _feedStage++;
                    if (_feedStage > 3)
                    {
                        _feedSlot++;
                        if (_feedSlot > _feedEnd) { _feedSlot = -1; _feedEnd = -1; _feedStage = 0; }
                        else { _feedStage = 0; }
                    }
                }
                if (_feedSlot >= 0 && _feedStage == 2) _supIconDy = 1;
            }

            // 発射マズルフラッシュ進行
            if (_fireSlotLo >= 0)
            {
                _fireT += dt;
                if (_fireT >= 0.11f) { _fireSlotLo = -1; _fireSlotHi = -1; }
                else _fireStage = _fireT < 0.055f ? 0 : 1;
            }

            if (_supKickT > 0f)
            {
                _supKickT -= dt;
                if (_supKickT <= 0f) _supHousingDx = 0;
            }

            if (_primeFlash > 0f) _primeFlash = Mathf.Max(0f, _primeFlash - dt / 0.24f);

            if (full)
            {
                if (_glintPos > -50f)
                {
                    _glintPos += dt * 22f;
                    if (_glintPos > 14f) { _glintPos = -99f; _glintIdleT = 0f; }
                }
                else
                {
                    _glintIdleT += dt;
                    if (_glintIdleT >= 2.8f) { _glintPos = -1.5f; _glintIdleT = 0f; }
                }
            }
            else
            {
                _glintPos = -99f;
                _glintIdleT = 0f;
            }

            for (int i = 0; i < _casings.Length; i++)
            {
                if (!_casings[i].active) continue;
                _casings[i].age += dt;
                if (_casings[i].age >= _casings[i].life) { _casings[i].active = false; continue; }
                _casings[i].x += _casings[i].vx * dt;
                _casings[i].y += _casings[i].vy * dt;
                _casings[i].vy += 92f * dt; // 放物線重力
            }
        }

        private void SpawnCasing(int slot)
        {
            int idx = _casingCursor++ % _casings.Length;
            float bx = 56f + slot * 3f;
            _casings[idx] = new BrassCasing
            {
                active = true,
                x = bx,
                y = 1f,
                vx = RngRange(14f, 28f),
                vy = RngRange(-36f, -24f),
                age = 0f,
                life = RngRange(0.26f, 0.36f),
                spinSeed = slot * 3 + idx,
            };
        }

        private void StepHeat(float dt, bool active, int meter, int thresh)
        {
            if (!active) { _prevMeter = -1; return; }
            _heatClock += dt;
            int safeThresh = Mathf.Max(1, thresh);
            float ratio = Mathf.Clamp01(meter / (float)safeThresh);
            var stage = Game2DGaugeArt.ClassifyHeatStage(meter, safeThresh);

            if (_prevMeter < 0)
            {
                _prevMeter = meter;
                _finHeat = stage == Game2DGaugeArt.HeatStage.Danger ? 0.90f : stage == Game2DGaugeArt.HeatStage.Warm ? 0.28f : 0f;
            }
            else
            {
                // 臨界到達 or 高熱からの急降下 (バースト解放) を検出
                bool hitCrit = meter >= safeThresh && _prevMeter < safeThresh;
                bool burstDrop = _prevMeter >= Mathf.CeilToInt(safeThresh * 0.70f) && meter <= Mathf.FloorToInt(safeThresh * 0.15f);
                if (hitCrit || burstDrop)
                {
                    _burstFlash = 1f;
                    _finHeat = 1f;
                    _purgeT = burstDrop ? 0.78f : 0.40f;
                    SpawnHeatBurstSparks();
                }
                _prevMeter = meter;
            }

            if (_burstFlash > 0f) _burstFlash = Mathf.Max(0f, _burstFlash - dt / 0.22f);
            if (_purgeT > 0f) _purgeT = Mathf.Max(0f, _purgeT - dt);

            float targetFinHeat = stage == Game2DGaugeArt.HeatStage.Danger
                ? Mathf.Lerp(0.82f, 1f, Mathf.Clamp01((ratio - 0.90f) / 0.10f))
                : stage == Game2DGaugeArt.HeatStage.Warm
                    ? Mathf.Lerp(0.20f, 0.36f, Mathf.Clamp01((ratio - 0.50f) / 0.40f))
                    : (_purgeT > 0f ? 0.45f * (_purgeT / 0.78f) : 0f);
            _finHeat = Mathf.MoveTowards(_finHeat, targetFinHeat, dt * (targetFinHeat > _finHeat ? 2.8f : 1.15f));

            // 煙/蒸気エミッタ (3 段階曲線: Cool=0 / Warm=薄い白蒸気を控えめに / Danger=濃黒煙+高圧白蒸気 / Purge=放出白蒸気)
            _smokeEmitT += dt;
            if (_purgeT > 0f)
            {
                if (_smokeEmitT >= 0.075f)
                {
                    _smokeEmitT = 0f;
                    SpawnSmoke(steam: true, size: (byte)(_purgeT > 0.35f ? 3 : 2), fast: true);
                }
            }
            else if (stage == Game2DGaugeArt.HeatStage.Danger)
            {
                if (_smokeEmitT >= 0.085f)
                {
                    _smokeEmitT = 0f;
                    bool isSteam = (NextRng() & 3u) == 0u;
                    byte sz = (byte)((NextRng() & 1u) == 0u ? 3 : 2);
                    SpawnSmoke(steam: isSteam, size: sz, fast: true);
                }
            }
            else if (stage == Game2DGaugeArt.HeatStage.Warm)
            {
                // Stage 2 (50–89%): 煙少なめ — 控えめな小白蒸気のみ緩やかに上昇
                if (_smokeEmitT >= 0.40f)
                {
                    _smokeEmitT = 0f;
                    SpawnSmoke(steam: true, size: 1, fast: false);
                }
            }

            for (int i = 0; i < _puffs.Length; i++)
            {
                if (!_puffs[i].active) continue;
                _puffs[i].age += dt;
                if (_puffs[i].age >= _puffs[i].life) { _puffs[i].active = false; continue; }
                _puffs[i].x += _puffs[i].vx * dt;
                _puffs[i].y += _puffs[i].vy * dt;
            }
            for (int i = 0; i < _embers.Length; i++)
            {
                if (!_embers[i].active) continue;
                _embers[i].age += dt;
                if (_embers[i].age >= _embers[i].life) { _embers[i].active = false; continue; }
                _embers[i].x += _embers[i].vx * dt;
                _embers[i].y += _embers[i].vy * dt;
                _embers[i].vy += 40f * dt;
            }
        }

        private void SpawnSmoke(bool steam, byte size, bool fast)
        {
            int idx = _puffCursor++ % _puffs.Length;
            int finIdx = (int)(NextRng() % 6u);
            float fx = 58.5f + finIdx * 6f;
            _puffs[idx] = new SmokePuff
            {
                active = true,
                x = fx + RngRange(-1f, 1f),
                y = 0f,
                vx = RngRange(fast ? -6f : -2.5f, fast ? 10f : 4f),
                vy = fast ? RngRange(-24f, -14f) : RngRange(-11f, -7f),
                age = 0f,
                life = fast ? RngRange(0.34f, 0.50f) : RngRange(0.38f, 0.55f),
                steam = steam,
                size = size,
            };
        }

        private void SpawnHeatBurstSparks()
        {
            for (int k = 0; k < 8; k++)
            {
                int idx = _emberCursor++ % _embers.Length;
                float ang = (k / 8f) * Mathf.PI * 2f + RngRange(-0.25f, 0.25f);
                float spd = RngRange(22f, 44f);
                _embers[idx] = new EmberSpark
                {
                    active = true,
                    x = 73f + RngRange(-14f, 14f),
                    y = 8f + RngRange(-3f, 3f),
                    vx = Mathf.Cos(ang) * spd,
                    vy = Mathf.Sin(ang) * spd - 10f,
                    age = 0f,
                    life = RngRange(0.22f, 0.36f),
                };
            }
        }

        private void StepCharge(float dt, bool active, int charge)
        {
            if (!active) { _prevCharge = -1; return; }
            _chargeClock += dt;
            if (_prevCharge < 0)
            {
                _prevCharge = charge;
            }
            else
            {
                if (_prevCharge < ChargeCore.OverchargeAt && charge >= ChargeCore.OverchargeAt)
                    _ignitionFlash = 1f;
                _prevCharge = charge;
            }
            if (_ignitionFlash > 0f) _ignitionFlash = Mathf.Max(0f, _ignitionFlash - dt / 0.25f);
        }

        // =========================================================================
        //  1. SUPPORT (装填) — 108×18 LINKED AMMO BELT + spark_role + Q3 `?`
        // =========================================================================

        public void DrawSupport(Game2DGaugeArt.PixTarget dst, int x, int y, int ammo, int cap, bool qHover)
        {
            int gx = x + _supHousingDx;
            int gy = y;
            bool full = cap > 0 && ammo >= cap;
            float pf = _primeFlash;

            var rim = Game2DGaugeArt.AcquireRim(GaugeW + 2, 20);

            // 1) 左テーパー真鍮ノズル (dx=1..3)
            DrawSupportNose(rim);

            // 2) 左アイコン窓 (dx=4..19, 内腔 dx=5..18, dy=2..15 = 14×14 で spark_role 14×14 を無欠損収容)
            for (int dy = 1; dy <= 16; dy++)
                for (int dx = 4; dx <= 19; dx++)
                {
                    Color32 col;
                    if (dy == 1) col = full ? Game2DGaugeArt.BrassHi : Game2DGaugeArt.BlueHi;
                    else if (dy == 16) col = Game2DGaugeArt.BlueShadow;
                    else if (dx == 4) col = dy < 11 ? Game2DGaugeArt.BrassMid : Game2DGaugeArt.BrassDk;
                    else if (dx == 19) col = Game2DGaugeArt.BlueDk;
                    else col = Game2DGaugeArt.BlueCavity;
                    rim.Set(dx, dy, col);
                }

            // 3) 数値窓 (dx=20..52, "12/12" 中央揃え)
            for (int dy = 2; dy <= 15; dy++)
                for (int dx = 20; dx <= 52; dx++)
                {
                    Color32 col = dy == 2 ? Game2DGaugeArt.BlueHi
                        : dy == 15 ? Game2DGaugeArt.BlueShadow
                        : dx == 20 ? (dy < 12 ? Game2DGaugeArt.BlueMid : Game2DGaugeArt.BlueDk)
                        : Game2DGaugeArt.BlueCavity;
                    rim.Set(dx, dy, col);
                }
            rim.Set(21, 2, Game2DGaugeArt.BlueSpec);
            rim.Set(51, 2, Game2DGaugeArt.BlueSpec);

            // 4) 左右真鍮カラー (dx=53..54, dx=93..94, dy=1..16)
            for (int ci = 0; ci < 2; ci++)
            {
                int c0 = ci == 0 ? 53 : 93;
                for (int dy = 1; dy <= 16; dy++)
                    for (int dx = c0; dx <= c0 + 1; dx++)
                    {
                        Color32 col = dy == 1 ? ((full || pf > 0.2f) ? Game2DGaugeArt.BrassSpec : Game2DGaugeArt.BrassHi)
                            : dy == 2 ? Game2DGaugeArt.BrassHi
                            : dy == 16 ? Game2DGaugeArt.BrassShadow
                            : dy == 15 ? Game2DGaugeArt.BrassDk
                            : ((dy == 4 || dy == 13) && dx == c0) ? Game2DGaugeArt.BrassSpec
                            : ((dy == 5 || dy == 14) && dx == c0) ? Game2DGaugeArt.BrassShadow
                            : (dx == c0 ? Game2DGaugeArt.BrassMid : Game2DGaugeArt.BrassDk);
                        if (pf > 0.2f) col = Game2DGaugeArt.MixRgb(col, new Color32(255, 252, 224, 255), pf * 0.75f);
                        rim.Set(dx, dy, col);
                    }
            }

            // 5) 12 連装弾帯ベイ (dx=55..92, dy=1..16)
            for (int dy = 1; dy <= 16; dy++)
                for (int dx = 55; dx <= 92; dx++)
                {
                    bool pawls = dx == 67 || dx == 68 || dx == 79 || dx == 80;
                    Color32 col = dy == 1 ? (pawls ? (full ? Game2DGaugeArt.BrassSpec : Game2DGaugeArt.BrassHi) : Game2DGaugeArt.BlueHi)
                        : dy == 2 ? (pawls ? Game2DGaugeArt.BrassMid : Game2DGaugeArt.BlueMid)
                        : dy == 15 ? Game2DGaugeArt.BlueDk
                        : dy == 16 ? Game2DGaugeArt.BlueShadow
                        : Game2DGaugeArt.BlueCavity;
                    if (pf > 0.2f && (dy == 1 || dy == 2))
                        col = Game2DGaugeArt.MixRgb(col, new Color32(255, 246, 198, 255), pf * 0.75f);
                    rim.Set(dx, dy, col);
                }

            // 6) 右端 Q3 `?` タブ外装 (dx=95..106, dy=2..15)
            for (int dy = 2; dy <= 15; dy++)
            {
                int xEnd = (dy == 2 || dy == 15) ? 105 : 106;
                for (int dx = 95; dx <= xEnd; dx++)
                {
                    Color32 col;
                    if (dx == 95)
                        col = (dy == 4 || dy == 13) ? Game2DGaugeArt.BrassSpec : (dy == 5 || dy == 14) ? Game2DGaugeArt.BrassShadow : dy == 2 ? Game2DGaugeArt.BrassHi : dy == 15 ? Game2DGaugeArt.BrassShadow : Game2DGaugeArt.BrassMid;
                    else if (dy == 2) col = Game2DGaugeArt.BrassHi;
                    else if (dy == 15) col = Game2DGaugeArt.BrassShadow;
                    else if (dx == 106) col = dy < 10 ? Game2DGaugeArt.BrassMid : Game2DGaugeArt.BrassDk;
                    else if ((dx == 96 || dx == 105) && (dy == 3 || dy == 14)) col = Game2DGaugeArt.BrassDk;
                    else col = Game2DGaugeArt.BlueCavity;
                    rim.Set(dx, dy, col);
                }
            }

            rim.BlitWithRim(dst, gx, gy, GaugeW + 2, 20, Game2DGaugeArt.Edge);

            // 7) 統一軸アイコン spark_role (14×14・通常 steel-azure (88,174,244) → 満タン gold (255,224,114))
            Color32 iconTint = pf > 0.45f
                ? new Color32(255, 255, 232, 255)
                : (full ? new Color32(255, 224, 114, 255) : Game2DGaugeArt.AxisSupportCol);
            var roleGlyph = Game2DGaugeArt.AxisSparkIcon(AxisRules.Support);
            Game2DGaugeArt.StampSparkIconCentered(dst, roleGlyph, gx + 5, gy + 2 + _supIconDy, 14, 14, iconTint);

            // 8) 数値 & 実インク中央揃え Q3 `?`
            Color32 numCol = pf > 0.5f ? new Color32(255, 255, 232, 255) : (full ? Game2DGaugeArt.Gold2 : Game2DGaugeArt.Bone);
            dst.TextC(ammo + "/" + cap, gx + 36, gy + 3, numCol);
            Game2DGaugeArt.DrawQ3Centered(dst, gx + GaugeW - 12, gy + 3, 10, 12, hovered: qHover, housing: Game2DGaugeArt.Q3Housing.Blue);

            // 9) 12 連装ベルトリンク弾帯 (gx+55, gy+3, 38×11)
            int bx0 = gx + 55, by0 = gy + 3;
            dst.Rect(bx0, by0, 38, 11, new Color32(10, 14, 19, 255));
            dst.HLine(bx0, by0 + 1, 38, new Color32(16, 22, 30, 255));
            dst.HLine(bx0, by0 + 9, 38, new Color32(16, 22, 30, 255));
            for (int dx = 0; dx < 38; dx++)
            {
                bool ratchet = _feedSlot >= 0 && _feedStage == 2 && (dx % 3 == 2);
                dst.Put(bx0 + dx, by0 + 5, ratchet ? new Color32(72, 92, 114, 255) : new Color32(42, 54, 68, 255));
                dst.Put(bx0 + dx, by0 + 6, new Color32(22, 30, 40, 255));
            }

            const int slots = 12;
            int lit = Mathf.Clamp(ammo, 0, slots);
            for (int i = 0; i < slots; i++)
            {
                int lx = bx0 + 1 + i * 3;
                bool isFeed = _feedSlot == i;
                bool isQueuedAfterFeed = _feedSlot >= 0 && i > _feedSlot && i <= _feedEnd;
                bool isFire = _fireSlotLo >= 0 && i >= _fireSlotLo && i <= _fireSlotHi;

                if (isFeed && _feedStage == 0)
                {
                    dst.Rect(lx, by0 + 2, 2, 7, new Color32(17, 24, 33, 255));
                    DrawSingleCartridge(dst, lx, by0, full, -4, 0.25f, false, gy - 3, by0 + 9, gy + 1);
                    dst.Put(lx - 1, gy + 1, Game2DGaugeArt.BrassSpec);
                }
                else if (isFeed && _feedStage == 1)
                {
                    dst.Rect(lx, by0 + 2, 2, 7, new Color32(17, 24, 33, 255));
                    DrawSingleCartridge(dst, lx, by0, full, -2, 0.25f, false, gy - 2, by0 + 9, gy + 1);
                    dst.Put(lx, gy + 1, new Color32(255, 236, 152, 255));
                    dst.Put(lx + 1, gy + 1, Game2DGaugeArt.BrassHi);
                }
                else if (isFeed && _feedStage == 2)
                {
                    DrawSingleCartridge(dst, lx, by0, full, +1, 0.75f, false, by0, by0 + 10, null);
                    dst.Put(lx, gy + 1, new Color32(255, 255, 236, 255));
                    dst.Put(lx + 1, gy + 1, new Color32(255, 224, 118, 255));
                    dst.Put(lx, gy, new Color32(255, 244, 188, 255));
                    if (i < slots - 1) { dst.Put(lx + 2, by0 + 5, new Color32(148, 178, 204, 255)); dst.Put(lx + 2, by0 + 6, new Color32(42, 56, 72, 255)); }
                }
                else if (isFeed && _feedStage == 3)
                {
                    DrawSingleCartridge(dst, lx, by0, full, 0, 0.25f, false, by0, by0 + 10, null);
                    if (i < slots - 1) { dst.Put(lx + 2, by0 + 5, new Color32(92, 118, 144, 255)); dst.Put(lx + 2, by0 + 6, new Color32(30, 40, 52, 255)); }
                }
                else if (i < lit && !isQueuedAfterFeed)
                {
                    bool gHit = full && (_glintPos - i >= 0f && _glintPos - i < 1.6f);
                    DrawSingleCartridge(dst, lx, by0, full, 0, pf, gHit, by0, by0 + 10, null);
                    if (i < slots - 1)
                    {
                        dst.Put(lx + 2, by0 + 5, full ? new Color32(140, 120, 74, 255) : new Color32(74, 96, 118, 255));
                        dst.Put(lx + 2, by0 + 6, full ? new Color32(48, 40, 26, 255) : new Color32(30, 40, 52, 255));
                    }
                }
                else if (isFire && _fireStage == 0)
                {
                    dst.Rect(lx, by0 + 1, 2, 9, new Color32(255, 246, 198, 255));
                    dst.Put(lx, by0 + 1, new Color32(255, 255, 248, 255));
                    dst.Put(lx + 1, by0 + 2, new Color32(132, 236, 255, 255));
                    dst.Put(lx, gy + 1, new Color32(255, 252, 224, 255));
                    dst.Put(lx + 1, gy + 1, new Color32(255, 206, 92, 255));
                    dst.Put(lx, gy, new Color32(255, 226, 128, 255));
                    dst.Put(lx + 1, gy - 1, new Color32(255, 252, 224, 255));
                }
                else if (isFire && _fireStage == 1)
                {
                    dst.Rect(lx, by0 + 2, 2, 7, new Color32(56, 46, 36, 255));
                    dst.Put(lx, by0 + 5, new Color32(118, 126, 136, 255));
                    dst.Put(lx + 1, by0 + 5, new Color32(68, 76, 86, 255));
                    dst.Put(lx, by0 + 6, new Color32(44, 50, 60, 255));
                    dst.Put(lx + 1, by0 + 6, new Color32(24, 30, 38, 255));
                }
                else
                {
                    dst.Rect(lx, by0 + 2, 2, 7, new Color32(17, 24, 33, 255));
                    dst.Put(lx, by0 + 5, new Color32(72, 90, 112, 255));
                    dst.Put(lx + 1, by0 + 5, new Color32(44, 56, 72, 255));
                    dst.Put(lx, by0 + 6, new Color32(34, 44, 58, 255));
                    dst.Put(lx + 1, by0 + 6, new Color32(22, 28, 38, 255));
                    dst.Put(lx, by0 + 9, new Color32(30, 40, 52, 255));
                }
            }

            // 10) 回転しながら飛び出す空薬莢 (1×2 / 2×1 真鍮＋1px 暗影)
            for (int i = 0; i < _casings.Length; i++)
            {
                if (!_casings[i].active) continue;
                int ix = gx + Mathf.RoundToInt(_casings[i].x);
                int iy = gy + Mathf.RoundToInt(_casings[i].y);
                bool young = _casings[i].age < 0.12f;
                bool horiz = ((Mathf.FloorToInt(_casings[i].age * 24f) + _casings[i].spinSeed) & 1) == 0;
                Color32 cHi = young ? new Color32(255, 242, 162, 255) : new Color32(226, 174, 76, 255);
                Color32 cLo = young ? new Color32(182, 128,  46, 255) : new Color32(136,  92, 34, 255);
                if (horiz)
                {
                    dst.Put(ix, iy + 1, Game2DGaugeArt.Edge); dst.Put(ix + 1, iy + 1, Game2DGaugeArt.Edge);
                    dst.Put(ix, iy, cHi); dst.Put(ix + 1, iy, cLo);
                }
                else
                {
                    dst.Put(ix + 1, iy, Game2DGaugeArt.Edge); dst.Put(ix + 1, iy + 1, Game2DGaugeArt.Edge);
                    dst.Put(ix, iy, cHi); dst.Put(ix, iy + 1, cLo);
                }
            }
        }

        private static void DrawSupportNose(Game2DGaugeArt.RimBuffer rim)
        {
            for (int dx = 1; dx <= 3; dx++)
            {
                int y0 = dx == 1 ? 5 : dx == 2 ? 3 : 2;
                int y1 = dx == 1 ? 12 : dx == 2 ? 14 : 15;
                for (int dy = y0; dy <= y1; dy++)
                {
                    Color32 col = dy == y0 ? (dx == 2 ? Game2DGaugeArt.BrassSpec : Game2DGaugeArt.BrassHi)
                        : dy == y0 + 1 ? (dx <= 2 ? Game2DGaugeArt.BrassHi : Game2DGaugeArt.BrassMid)
                        : dy == y1 ? Game2DGaugeArt.BrassShadow
                        : dy == y1 - 1 ? Game2DGaugeArt.BrassDk
                        : dx == 1 ? (dy <= 8 ? Game2DGaugeArt.BrassHi : Game2DGaugeArt.BrassDk)
                        : (dy <= 9 ? Game2DGaugeArt.BrassMid : Game2DGaugeArt.BrassDk);
                    rim.Set(dx, dy, col);
                }
            }
            rim.Set(2, 8, Game2DGaugeArt.BrassSpec);
            rim.Set(2, 9, Game2DGaugeArt.BrassShadow);
        }

        private static void DrawSingleCartridge(Game2DGaugeArt.PixTarget dst, int lx, int y0, bool full, int dyOff, float flash, bool glint, int clipTop, int clipBot, int? rimAboveY)
        {
            Color32 tipHi = full ? new Color32(255, 255, 232, 255) : new Color32(228, 252, 255, 255);
            Color32 tipLo = full ? new Color32(242, 188,  68, 255) : new Color32( 66, 176, 222, 255);
            Color32 warHi = full ? new Color32(255, 228, 120, 255) : new Color32(114, 220, 252, 255);
            Color32 warLo = full ? new Color32(196, 132,  36, 255) : new Color32( 38, 116, 160, 255);
            Color32 shlHi = full ? new Color32(255, 236, 152, 255) : new Color32(246, 210, 116, 255);
            Color32 shlLo = full ? new Color32(192, 140,  54, 255) : new Color32(172, 130,  58, 255);
            Color32 botHi = full ? new Color32(228, 174,  76, 255) : new Color32(212, 164,  78, 255);
            Color32 botLo = full ? new Color32(132,  92,  32, 255) : new Color32(118,  86,  38, 255);
            Color32 clHi  = full ? new Color32(188, 164, 112, 255) : new Color32(108, 138, 166, 255);
            Color32 clLo  = full ? new Color32(112,  90,  52, 255) : new Color32( 56,  74,  94, 255);
            Color32 clB1  = full ? new Color32(102,  82,  48, 255) : new Color32( 54,  70,  88, 255);
            Color32 clB2  = new Color32(26, 36, 48, 255);

            Color32 Tint(Color32 c)
            {
                if (flash > 0.01f) return Game2DGaugeArt.MixRgb(c, new Color32(255, 255, 238, 255), flash);
                if (glint) return Game2DGaugeArt.MixRgb(c, new Color32(255, 255, 244, 255), 0.75f);
                return c;
            }

            // 上端突出時の暗縁 (rimAboveY より上に出たドットのみ)
            if (rimAboveY.HasValue)
            {
                int topY = y0 + 1 + dyOff;
                int botY = Mathf.Min(rimAboveY.Value - 1, y0 + 9 + dyOff);
                int clampedTop = Mathf.Max(clipTop, topY);
                if (clampedTop <= botY)
                {
                    if (clampedTop - 1 < rimAboveY.Value)
                    {
                        dst.Put(lx, clampedTop - 1, Game2DGaugeArt.Edge);
                        dst.Put(lx + 1, clampedTop - 1, Game2DGaugeArt.Edge);
                    }
                    for (int py = clampedTop; py <= botY; py++)
                    {
                        dst.Put(lx - 1, py, Game2DGaugeArt.Edge);
                        dst.Put(lx + 2, py, Game2DGaugeArt.Edge);
                    }
                }
            }

            void PutRow(int rdy, Color32 cL, Color32 cR)
            {
                int py = y0 + rdy + dyOff;
                if (py < clipTop || py > clipBot) return;
                dst.Put(lx, py, Tint(cL));
                dst.Put(lx + 1, py, Tint(cR));
            }

            PutRow(1, tipHi, tipLo);
            PutRow(2, warHi, warLo);
            PutRow(3, Game2DGaugeArt.BrassSpec, Game2DGaugeArt.BrassDk);
            PutRow(4, shlHi, shlLo);
            if (dyOff != 0) { PutRow(5, shlHi, shlLo); PutRow(6, shlHi, shlLo); }
            PutRow(7, shlHi, shlLo);
            PutRow(8, botHi, botLo);
            PutRow(9, new Color32(186, 144, 72, 255), Game2DGaugeArt.BrassShadow);

            if (dyOff <= -2)
            {
                dst.Put(lx, y0 + 5, new Color32(86, 108, 132, 255)); dst.Put(lx + 1, y0 + 5, new Color32(52, 68, 86, 255));
                dst.Put(lx, y0 + 6, new Color32(42, 56,  72, 255)); dst.Put(lx + 1, y0 + 6, new Color32(22, 30, 40, 255));
            }
            else
            {
                dst.Put(lx, y0 + 5, flash >= 0.5f ? new Color32(255, 248, 206, 255) : clHi);
                dst.Put(lx + 1, y0 + 5, clLo);
                dst.Put(lx, y0 + 6, clB1);
                dst.Put(lx + 1, y0 + 6, clB2);
            }
        }

        // =========================================================================
        //  2. HEAT (臨界) — 108×18 FINNED CAST-IRON BOILER + 3-STAGE CURVE + spark_rinkai
        // =========================================================================

        public void DrawHeat(Game2DGaugeArt.PixTarget dst, int x, int y, int meter, int thresh, float tSec, bool qHover)
        {
            int safeThresh = Mathf.Max(1, thresh);
            float ratio = Mathf.Clamp01(meter / (float)safeThresh);
            var stage = Game2DGaugeArt.ClassifyHeatStage(meter, safeThresh);
            bool danger90 = stage == Game2DGaugeArt.HeatStage.Danger || _burstFlash > 0.1f;
            bool warm50   = stage == Game2DGaugeArt.HeatStage.Warm;
            bool atCrit   = meter >= safeThresh;

            // Stage 3 (>=90%) のみ内筒が純粋に上下 (dy = -1/0/+1, dx = 0) 振動する! Stage 1/2 は 0px 静止!
            int barrelDy = 0;
            if (stage == Game2DGaugeArt.HeatStage.Danger)
            {
                int tick = Mathf.FloorToInt(_heatClock * 25f);
                int pat = tick % 6;
                barrelDy = pat == 0 ? -1 : pat == 2 ? 1 : pat == 4 ? (atCrit ? -1 : 0) : 0;
            }
            int slagPhase = Mathf.FloorToInt(_heatClock * 12f);

            float fh = _finHeat;
            // Stage 2 (Warm 50-89%): フィン根元だけ控えめに赤熱し、先端は暗い鋳鉄のまま保つ
            float rootHeat = warm50 ? Mathf.Clamp(fh, 0.22f, 0.36f) : fh;
            float tipHeat  = warm50 ? 0f : fh;

            Color32 fSp  = Game2DGaugeArt.MixRgb(Game2DGaugeArt.FurnSpec, Game2DGaugeArt.FinHotSp,  tipHeat);
            Color32 fHi  = Game2DGaugeArt.MixRgb(Game2DGaugeArt.FurnHi,   Game2DGaugeArt.FinHotHi,  tipHeat);
            Color32 fMid = Game2DGaugeArt.MixRgb(Game2DGaugeArt.FurnMid,  Game2DGaugeArt.FinCherry, rootHeat);
            Color32 fDk  = Game2DGaugeArt.MixRgb(Game2DGaugeArt.FurnDk,   Game2DGaugeArt.FinHotDk,  rootHeat);

            if (_burstFlash > 0.1f)
            {
                fSp  = Game2DGaugeArt.MixRgb(fSp,  new Color32(255, 255, 240, 255), _burstFlash);
                fHi  = Game2DGaugeArt.MixRgb(fHi,  new Color32(255, 244, 196, 255), _burstFlash);
                fMid = Game2DGaugeArt.MixRgb(fMid, new Color32(255, 196,  92, 255), _burstFlash);
            }

            // --- PASS 1: 振動する内筒＋放熱フィン (dx=55..92, dx=0 固定, dy=barrelDy のみ) ---
            int by = y + barrelDy;
            // 内筒領域 dx=55..92 の上下 1px 暗縁 (左右は静止銅カラーがクランプするため dx=55..92 内に閉じる)
            var barrelRim = Game2DGaugeArt.AcquireRim(GaugeW + 2, 20);
            for (int dy = 3; dy <= 14; dy++)
                for (int dx = 55; dx <= 92; dx++)
                {
                    Color32 col;
                    if (dy == 3) col = rootHeat > 0.18f ? fMid : Game2DGaugeArt.FurnHi;
                    else if (dy == 4) col = rootHeat > 0.18f ? fDk : Game2DGaugeArt.FurnMid;
                    else if (dy == 13) col = rootHeat > 0.18f ? fDk : Game2DGaugeArt.FurnDk;
                    else if (dy == 14) col = Game2DGaugeArt.FurnShadow;
                    else if (dy == 5 || dy == 12) col = (rootHeat > 0.30f && dx >= 56 && dx <= 91) ? fMid : Game2DGaugeArt.Edge;
                    else col = (dx >= 56 && dx <= 91) ? new Color32(24, 14, 14, 255) : Game2DGaugeArt.FurnDk;
                    barrelRim.Set(dx, dy, col);
                }

            // 6 本の放熱フィン (dx=58..89, dy=1..2 & dy=15..16)
            for (int k = 0; k < 6; k++)
            {
                int f0 = 58 + k * 6;
                for (int fx = f0; fx <= f0 + 1; fx++)
                {
                    barrelRim.Set(fx, 1,  fx == f0 ? fSp : fHi);
                    barrelRim.Set(fx, 2,  tipHeat > 0.65f ? fHi : fMid);
                    barrelRim.Set(fx, 15, tipHeat > 0.65f ? fMid : fDk);
                    barrelRim.Set(fx, 16, tipHeat > 0.40f ? fDk : Game2DGaugeArt.FurnShadow);
                }
            }
            // dx=55..92 内に厳密クリップして暗縁＋本体を転写
            for (int dy = 0; dy < 18; dy++)
                for (int dx = 55; dx <= 92; dx++)
                {
                    if (barrelRim.occ[dy * barrelRim.w + dx]) continue;
                    bool adj = (dx > 55 && barrelRim.occ[dy * barrelRim.w + (dx - 1)])
                            || (dx < 92 && barrelRim.occ[dy * barrelRim.w + (dx + 1)])
                            || (dy > 0  && barrelRim.occ[(dy - 1) * barrelRim.w + dx])
                            || (dy < 17 && barrelRim.occ[(dy + 1) * barrelRim.w + dx]);
                    if (adj) dst.Put(x + dx, by + dy, Game2DGaugeArt.Edge);
                }
            for (int dy = 0; dy < 18; dy++)
                for (int dx = 55; dx <= 92; dx++)
                    if (barrelRim.occ[dy * barrelRim.w + dx])
                        dst.Put(x + dx, by + dy, barrelRim.px[dy * barrelRim.w + dx]);

            // 36×6 溶融スリット (dx=56..91, dy=6..11 + barrelDy)
            int sx0 = x + 56, sy0 = by + 6;
            DrawThermalSlit(dst, sx0, sy0, 36, 6, ratio, danger90, warm50, tSec);

            int fillPx = Mathf.Clamp(Mathf.RoundToInt(36f * ratio), 0, 36);
            if (fillPx >= 3 && _burstFlash <= 0.1f)
            {
                dst.Put(sx0 + fillPx - 1, sy0 + 2 + (slagPhase & 1), new Color32(255, 252, 220, 255));
                if (danger90)
                {
                    int pulseX = (slagPhase * 5) % Mathf.Max(1, fillPx - 2);
                    dst.Put(sx0 + pulseX, sy0 + 2, new Color32(255, 255, 232, 255));
                    dst.Put(sx0 + pulseX + 1, sy0 + 3, new Color32(255, 236, 148, 255));
                }
            }
            if (_burstFlash > 0.1f)
            {
                Color32 fc1 = _burstFlash > 0.6f ? new Color32(255, 255, 244, 255) : new Color32(255, 242, 178, 255);
                Color32 fc2 = _burstFlash > 0.6f ? new Color32(255, 236, 152, 255) : new Color32(255, 186,  72, 255);
                dst.Rect(sx0, sy0, 36, 6, fc2);
                dst.Rect(sx0, sy0 + 1, 36, 4, fc1);
            }

            // --- PASS 2: 100% 静止する左筐体＋両銅クランプカラー (dx=53..54, 93..94)＋右 Q3 `?` タブ ---
            var statRim = Game2DGaugeArt.AcquireRim(GaugeW + 2, 20);
            // 左鋳鉄フランジ (dx=1..3, dy=2..15)
            for (int dy = 2; dy <= 15; dy++)
                for (int dx = 1; dx <= 3; dx++)
                {
                    Color32 col = dy == 2 ? (dx <= 2 ? Game2DGaugeArt.FurnSpec : Game2DGaugeArt.FurnHi)
                        : dy == 15 ? Game2DGaugeArt.FurnShadow
                        : dx == 1 ? (dy < 11 ? Game2DGaugeArt.FurnHi : Game2DGaugeArt.FurnDk)
                        : (dy < 12 ? Game2DGaugeArt.FurnMid : Game2DGaugeArt.FurnDk);
                    statRim.Set(dx, dy, col);
                }
            statRim.Set(2, 4, Game2DGaugeArt.FurnSpec); statRim.Set(2, 5, Game2DGaugeArt.FurnShadow);
            statRim.Set(2, 12, Game2DGaugeArt.FurnSpec); statRim.Set(2, 13, Game2DGaugeArt.FurnShadow);

            // 左アイコン窓 (dx=4..19, 内腔 14×14, dy=1..16)
            for (int dy = 1; dy <= 16; dy++)
                for (int dx = 4; dx <= 19; dx++)
                {
                    Color32 col = dy == 1 ? (danger90 ? fHi : Game2DGaugeArt.FurnHi)
                        : dy == 16 ? Game2DGaugeArt.FurnShadow
                        : dx == 4 ? Game2DGaugeArt.FurnShadow
                        : dx == 19 ? Game2DGaugeArt.FurnDk
                        : Game2DGaugeArt.FurnCavity;
                    statRim.Set(dx, dy, col);
                }

            // 数値窓 (dx=20..52, dy=2..15)
            for (int dy = 2; dy <= 15; dy++)
                for (int dx = 20; dx <= 52; dx++)
                {
                    Color32 col;
                    if (dy == 2) col = (atCrit || _burstFlash > 0.2f) ? fHi : danger90 ? ((dx & 1) == 0 ? fMid : Game2DGaugeArt.CopperHi) : Game2DGaugeArt.FurnHi;
                    else if (dy == 15) col = (atCrit || danger90) ? Game2DGaugeArt.FinHotDk : Game2DGaugeArt.FurnShadow;
                    else if (dx == 20) col = dy < 12 ? Game2DGaugeArt.FurnMid : Game2DGaugeArt.FurnDk;
                    else col = Game2DGaugeArt.FurnCavity;
                    statRim.Set(dx, dy, col);
                }
            statRim.Set(22, 2, danger90 ? fSp : Game2DGaugeArt.FurnSpec);
            statRim.Set(51, 2, danger90 ? fSp : Game2DGaugeArt.FurnSpec);

            // 左静止銅クランプカラー (dx=53..54, dy=2..15)
            DrawStationaryCopperCollar(statRim, 53, tipHeat, fSp, fHi);
            // 右静止銅クランプカラー (dx=93..94, dy=2..15)
            DrawStationaryCopperCollar(statRim, 93, tipHeat, fSp, fHi);

            // 右端静止 Q3 `?` タブ (dx=95..106, dy=2..15)
            for (int dy = 2; dy <= 15; dy++)
            {
                int xEnd = (dy == 2 || dy == 15) ? 105 : 106;
                for (int dx = 95; dx <= xEnd; dx++)
                {
                    Color32 col;
                    if (dx == 95)
                        col = (dy == 4 || dy == 13) ? Game2DGaugeArt.FurnSpec : (dy == 5 || dy == 14) ? Game2DGaugeArt.FurnShadow : dy == 2 ? Game2DGaugeArt.FurnHi : dy == 15 ? Game2DGaugeArt.FurnShadow : Game2DGaugeArt.FurnMid;
                    else if (dy == 2) col = (atCrit || _burstFlash > 0.3f) ? fMid : Game2DGaugeArt.FurnHi;
                    else if (dy == 15) col = Game2DGaugeArt.FurnShadow;
                    else if (dx == 106) col = dy < 10 ? Game2DGaugeArt.FurnMid : Game2DGaugeArt.FurnDk;
                    else if ((dx == 96 || dx == 105) && (dy == 3 || dy == 14)) col = Game2DGaugeArt.FurnDk;
                    else col = Game2DGaugeArt.FurnCavity;
                    statRim.Set(dx, dy, col);
                }
            }

            // 左ブロック (0..55) と右ブロック (92..107) を別々に暗縁転写 (中央内筒 dx=55..92 を上書きしない!)
            BlitSubRegionWithRim(dst, statRim, x, y, 0, 55, 0, 18);
            BlitSubRegionWithRim(dst, statRim, x, y, 92, 108, 0, 18);

            // 統一軸アイコン spark_rinkai (8×12・通常 molten orange (255,140,40) → >=90%/バースト amber-gold (255,226,120))
            Color32 flameTint = _burstFlash > 0.35f
                ? new Color32(255, 255, 232, 255)
                : (danger90 ? new Color32(255, 226, 120, 255) : Game2DGaugeArt.AxisHeatCol);
            var rinkaiGlyph = Game2DGaugeArt.AxisSparkIcon(AxisRules.Heat);
            Game2DGaugeArt.StampSparkIconCentered(dst, rinkaiGlyph, x + 5, y + 2, 14, 14, flameTint);

            // 数値 (静止) & Q3 `?` (静止)
            Color32 txtCol = _burstFlash > 0.45f ? new Color32(255, 255, 236, 255)
                : atCrit ? Game2DGaugeArt.Gold2
                : danger90 ? ((slagPhase & 1) == 0 ? new Color32(255, 224, 124, 255) : Game2DGaugeArt.EmberSpec)
                : Game2DGaugeArt.Bone;
            dst.TextC(meter + "/" + thresh, x + 36, y + 3, txtCol);
            Game2DGaugeArt.DrawQ3Centered(dst, x + GaugeW - 12, y + 3, 10, 12, hovered: qHover, housing: Game2DGaugeArt.Q3Housing.Iron);

            // --- PASS 3: 煙/蒸気プルーム & バースト火花 ---
            for (int i = 0; i < _puffs.Length; i++)
            {
                if (!_puffs[i].active) continue;
                int px = x + Mathf.RoundToInt(_puffs[i].x);
                int py = y + Mathf.RoundToInt(_puffs[i].y);
                float u = _puffs[i].age / _puffs[i].life;
                byte sz = u > 0.72f ? (byte)1 : _puffs[i].size;
                DrawSmokeBillow(dst, px, py, _puffs[i].steam, sz);
            }
            for (int i = 0; i < _embers.Length; i++)
            {
                if (!_embers[i].active) continue;
                int px = x + Mathf.RoundToInt(_embers[i].x);
                int py = y + Mathf.RoundToInt(_embers[i].y);
                float u = _embers[i].age / _embers[i].life;
                Color32 ec = u < 0.35f ? new Color32(255, 252, 220, 255) : u < 0.70f ? Game2DGaugeArt.EmberHi : Game2DGaugeArt.EmberMid;
                dst.Put(px, py, ec);
            }
        }

        private static void DrawStationaryCopperCollar(Game2DGaugeArt.RimBuffer rim, int c0, float tipHeat, Color32 fSp, Color32 fHi)
        {
            for (int dy = 2; dy <= 15; dy++)
                for (int dx = c0; dx <= c0 + 1; dx++)
                {
                    Color32 col = dy == 2 ? (tipHeat > 0.2f ? fSp : Game2DGaugeArt.CopperHi)
                        : dy == 3 ? (tipHeat > 0.2f ? fHi : Game2DGaugeArt.CopperMid)
                        : dy == 15 ? Game2DGaugeArt.CopperShd
                        : dy == 14 ? Game2DGaugeArt.CopperDk
                        : ((dy == 5 || dy == 12) && dx == c0) ? (tipHeat > 0.2f ? fSp : Game2DGaugeArt.CopperSpec)
                        : (dx == c0 ? Game2DGaugeArt.CopperMid : Game2DGaugeArt.CopperDk);
                    rim.Set(dx, dy, col);
                }
        }

        private static void BlitSubRegionWithRim(Game2DGaugeArt.PixTarget dst, Game2DGaugeArt.RimBuffer rim, int ox, int oy, int x0, int x1, int y0, int y1)
        {
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                {
                    if (!rim.occ[y * rim.w + x]) continue;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            int nx = x + dx, ny = y + dy;
                            bool inside = nx >= x0 && nx < x1 && ny >= y0 && ny < y1 && rim.occ[ny * rim.w + nx];
                            if (!inside) dst.Put(ox + nx, oy + ny, Game2DGaugeArt.Edge);
                        }
                }
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                    if (rim.occ[y * rim.w + x])
                        dst.Put(ox + x, oy + y, rim.px[y * rim.w + x]);
        }

        private static void DrawThermalSlit(Game2DGaugeArt.PixTarget dst, int x0, int y0, int w, int h, float ratio, bool hot, bool warm, float tSec)
        {
            float speed = hot ? 5.6f : warm ? 4.4f : 3.5f;
            for (int dy = 0; dy < h; dy++)
                for (int dx = 0; dx < w; dx++)
                {
                    Color32 bg = (dy == 0 || dy == h - 1) ? new Color32(16, 10, 10, 255) : new Color32(24, 15, 14, 255);
                    if (dy == 1 && (dx % 5) != 0) bg = new Color32(34, 22, 20, 255);
                    dst.Put(x0 + dx, y0 + dy, bg);
                }

            int fill = ratio > 0.001f ? Mathf.Clamp(Mathf.RoundToInt(w * ratio), 1, w) : 0;
            for (int dx = 0; dx < fill; dx++)
            {
                float u = dx / (float)Mathf.Max(1, w - 1);
                bool nearTip = dx >= fill - 2;
                float wave = Mathf.Sin(dx * 0.35f - tSec * speed);
                for (int dy = 0; dy < h; dy++)
                {
                    Color32 col;
                    if (dy == 0 || dy == h - 1)
                        col = (hot && u > 0.55f) ? (nearTip ? new Color32(218, 98, 28, 255) : new Color32(156, 56, 18, 255))
                            : (nearTip ? new Color32(128, 44, 16, 255) : new Color32(92, 32, 14, 255));
                    else if (dy == 1)
                        col = (nearTip && (hot || ratio >= 0.7f)) ? new Color32(255, 246, 204, 255)
                            : (hot && u > 0.6f) ? new Color32(255, 218, 108, 255)
                            : (wave > -0.2f ? new Color32(242, 156, 52, 255) : new Color32(210, 118, 34, 255));
                    else if (dy == 2 || dy == 3)
                        col = nearTip ? (hot ? new Color32(255, 252, 224, 255) : new Color32(255, 224, 128, 255))
                            : (hot && u > 0.5f) ? (dy == 2 ? new Color32(255, 234, 146, 255) : new Color32(252, 186, 66, 255))
                            : ((dy == 2 || wave > 0f) ? new Color32(252, 186, 66, 255) : new Color32(228, 134, 38, 255));
                    else
                        col = nearTip ? new Color32(232, 138, 40, 255) : new Color32(178, 78, 22, 255);
                    dst.Put(x0 + dx, y0 + dy, col);
                }
            }
            // 1/3・2/3 の鋳鉄スリット目盛
            for (int t = 1; t <= 2; t++)
            {
                int tx = x0 + (t * w) / 3;
                dst.Put(tx, y0, Game2DGaugeArt.FurnDk);
                dst.Put(tx, y0 + h - 1, Game2DGaugeArt.FurnDk);
            }
        }

        private static readonly Color32 SmokeRim  = new Color32( 22,  18,  24, 255);
        private static readonly Color32 SmokeSoot = new Color32( 62,  56,  62, 255);
        private static readonly Color32 SmokeGrey = new Color32(112, 106, 110, 255);
        private static readonly Color32 SteamMid  = new Color32(186, 182, 176, 255);
        private static readonly Color32 SteamHi   = new Color32(244, 240, 232, 255);

        private static void DrawSmokeBillow(Game2DGaugeArt.PixTarget dst, int px, int py, bool steam, byte size)
        {
            if (steam)
            {
                if (size >= 3)
                {
                    dst.Put(px - 1, py + 1, SmokeRim); dst.Put(px, py + 1, SmokeGrey); dst.Put(px + 1, py + 1, SmokeGrey); dst.Put(px + 2, py + 1, SmokeRim);
                    dst.Put(px - 1, py, SmokeGrey);    dst.Put(px, py, SteamHi);       dst.Put(px + 1, py, SteamHi);       dst.Put(px + 2, py, SteamMid);
                    dst.Put(px, py - 1, SteamHi);      dst.Put(px + 1, py - 1, SteamMid);
                }
                else if (size == 2)
                {
                    dst.Put(px - 1, py + 1, SmokeRim); dst.Put(px, py + 1, SmokeGrey); dst.Put(px + 1, py + 1, SmokeRim);
                    dst.Put(px - 1, py, SteamMid);     dst.Put(px, py, SteamHi);       dst.Put(px + 1, py, SteamMid);
                }
                else
                {
                    dst.Put(px, py + 1, SmokeGrey);
                    dst.Put(px, py, SteamHi);
                }
            }
            else
            {
                if (size >= 3)
                {
                    dst.Put(px - 1, py + 1, SmokeRim);  dst.Put(px, py + 1, SmokeSoot); dst.Put(px + 1, py + 1, SmokeSoot); dst.Put(px + 2, py + 1, SmokeRim);
                    dst.Put(px - 1, py, SmokeSoot);     dst.Put(px, py, SmokeGrey);     dst.Put(px + 1, py, SmokeSoot);     dst.Put(px + 2, py, SmokeRim);
                    dst.Put(px, py - 1, SmokeGrey);     dst.Put(px + 1, py - 1, SmokeSoot);
                }
                else if (size == 2)
                {
                    dst.Put(px - 1, py, SmokeRim);      dst.Put(px, py, SmokeGrey);     dst.Put(px + 1, py, SmokeSoot);
                    dst.Put(px - 1, py + 1, SmokeRim);  dst.Put(px, py + 1, SmokeSoot); dst.Put(px + 1, py + 1, SmokeRim);
                }
                else
                {
                    dst.Put(px, py, SmokeSoot); dst.Put(px + 1, py, SmokeRim);
                }
            }
        }

        // =========================================================================
        //  3. CHARGE (充電) — 108×18 COPPER CAPACITOR + COOL-BLUE OVERCHARGE + spark_charge
        // =========================================================================

        public void DrawCharge(Game2DGaugeArt.PixTarget dst, int x, int y, int charge, float tSec, bool qHover)
        {
            bool over = charge >= ChargeCore.OverchargeAt;
            float fl = _ignitionFlash;

            Color32 railSp  = over ? new Color32(220, 252, 255, 255) : Game2DGaugeArt.CopperSpec;
            Color32 railHi  = over ? new Color32(104, 218, 255, 255) : Game2DGaugeArt.CopperHi;
            Color32 railMid = over ? new Color32( 62, 138, 206, 255) : Game2DGaugeArt.CopperMid;
            Color32 railDk  = over ? new Color32( 34,  74, 126, 255) : Game2DGaugeArt.CopperDk;
            Color32 railShd = over ? new Color32( 18,  38,  72, 255) : Game2DGaugeArt.CopperShd;
            Color32 slCav   = over ? new Color32( 10,  16,  26, 255) : Game2DGaugeArt.SlateCavity;
            Color32 slHi    = over ? new Color32( 92, 146, 188, 255) : Game2DGaugeArt.SlateHi;
            Color32 slMid   = over ? new Color32( 54,  84, 114, 255) : Game2DGaugeArt.SlateMid;
            Color32 slDk    = over ? new Color32( 34,  52,  76, 255) : Game2DGaugeArt.SlateDk;
            Color32 slShd   = over ? new Color32( 20,  32,  48, 255) : Game2DGaugeArt.SlateShadow;

            if (fl > 0.01f)
            {
                railSp = Game2DGaugeArt.MixRgb(railSp, new Color32(255, 255, 255, 255), fl);
                railHi = Game2DGaugeArt.MixRgb(railHi, new Color32(230, 252, 255, 255), fl);
            }

            var rim = Game2DGaugeArt.AcquireRim(GaugeW + 2, 20);

            // 1) 左アノード銅端子ラグ (dx=1..3, dy=5..12)
            for (int dy = 5; dy <= 12; dy++)
                for (int dx = 1; dx <= 3; dx++)
                {
                    Color32 col = dy == 5 ? railSp : dy == 6 ? railHi : dy == 12 ? railShd : dy == 11 ? railDk : dx == 1 ? (dy < 9 ? railHi : railMid) : dx == 3 ? railDk : railMid;
                    rim.Set(dx, dy, col);
                }
            rim.Set(1, 6, railSp);

            // 2) 電極ヘッド・アイコン窓 (dx=4..19, 内腔 14×14, dy=1..16 でユーザー作 spark_charge 10×14 を無欠損収容)
            for (int dy = 1; dy <= 16; dy++)
                for (int dx = 4; dx <= 19; dx++)
                {
                    if ((dy == 1 || dy == 16) && dx == 4) continue;
                    Color32 col = dy == 1 ? railHi : dy == 16 ? railShd : dx == 4 ? (dy < 11 ? railMid : railDk) : dx == 19 ? slDk : slCav;
                    rim.Set(dx, dy, col);
                }

            // 3) 数値カウンター窓 (dx=20..36, dy=2..15)
            for (int dy = 2; dy <= 15; dy++)
                for (int dx = 20; dx <= 36; dx++)
                {
                    Color32 col = dy == 2 ? slHi : dy == 15 ? slShd : dx == 20 ? (dy < 12 ? slMid : slDk) : dx == 36 ? slDk : slCav;
                    rim.Set(dx, dy, col);
                }
            rim.Set(21, 2, over ? railHi : railMid);
            rim.Set(35, 2, over ? railHi : railMid);

            // 4) 左右銅バスバークランプ (dx=37..38, dx=93..94, dy=1..16)
            for (int ci = 0; ci < 2; ci++)
            {
                int c0 = ci == 0 ? 37 : 93;
                for (int dy = 1; dy <= 16; dy++)
                    for (int dx = c0; dx <= c0 + 1; dx++)
                    {
                        Color32 col = dy == 1 ? railSp : dy == 2 ? railHi : dy == 16 ? railShd : dy == 15 ? railDk
                            : ((dy == 4 || dy == 13) && dx == c0) ? railSp
                            : ((dy == 5 || dy == 14) && dx == c0) ? railShd
                            : (dx == c0 ? railMid : railDk);
                        rim.Set(dx, dy, col);
                    }
            }

            // 5) 10 セルプラズマ槽 + 周回ピップ (dx=39..92, dy=1..16)
            for (int dy = 1; dy <= 16; dy++)
                for (int dx = 39; dx <= 92; dx++)
                {
                    Color32 col;
                    if (dy == 1) col = (dx % 4 != 3) ? railHi : railMid;
                    else if (dy == 2) col = railMid;
                    else if (dy == 3) col = dx < 81 ? Game2DGaugeArt.Edge : slShd;
                    else if (dy == 15) col = railDk;
                    else if (dy == 16) col = railShd;
                    else if (dx == 81) col = slShd;
                    else if (dx >= 89) col = ((dx == 90 || dx == 91) && (dy == 7 || dy == 10)) ? slShd : (dx == 89 ? slDk : slMid);
                    else col = slCav;
                    rim.Set(dx, dy, col);
                }

            // 6) 右端 Q3 `?` タブ (dx=95..106, dy=2..15)
            for (int dy = 2; dy <= 15; dy++)
            {
                int xEnd = (dy == 2 || dy == 15) ? 105 : 106;
                for (int dx = 95; dx <= xEnd; dx++)
                {
                    Color32 col;
                    if (dx == 95)
                        col = (dy == 4 || dy == 13) ? railSp : (dy == 5 || dy == 14) ? railShd : dy == 2 ? railHi : dy == 15 ? railShd : railMid;
                    else if (dy == 2) col = railHi;
                    else if (dy == 15) col = railShd;
                    else if (dx == 106) col = dy < 10 ? railMid : railDk;
                    else col = slCav;
                    rim.Set(dx, dy, col);
                }
            }

            rim.BlitWithRim(dst, x, y, GaugeW + 2, 20, Game2DGaugeArt.Edge);

            // 7) 統一軸アイコン spark_charge (ユーザー作 10×14 雷・通常 volt-yellow (255,224,68) → Overcharge ice-cyan (160,246,255))
            Color32 boltTint = fl > 0.3f
                ? new Color32(244, 255, 255, 255)
                : (over ? new Color32(160, 246, 255, 255) : Game2DGaugeArt.AxisChargeCol);
            var chgGlyph = Game2DGaugeArt.AxisSparkIcon(AxisRules.Charge);
            Game2DGaugeArt.StampSparkIconCentered(dst, chgGlyph, x + 5, y + 2, 14, 14, boltTint);

            // 8) 数値 & 10 セルキャパシタ & Q3 `?`
            Color32 numCol = fl > 0.3f ? new Color32(244, 255, 255, 255) : (over ? new Color32(198, 248, 255, 255) : (charge > 0 ? Game2DGaugeArt.Bone : Game2DGaugeArt.DimC));
            dst.TextC(charge.ToString(), x + 28, y + 3, numCol);
            DrawChargeCells(dst, x + 39, y + 4, charge, tSec, fl);
            Game2DGaugeArt.DrawQ3Centered(dst, x + GaugeW - 12, y + 3, 10, 12, hovered: qHover, housing: over ? Game2DGaugeArt.Q3Housing.Blue : Game2DGaugeArt.Q3Housing.Slate);

            // 9) 過充電 (>=10) 常時パチパチ青電撃アーク＆スパーク
            if (over) DrawOverchargeBlueSparks(dst, x, y, Mathf.FloorToInt(_chargeClock * 24f));
        }

        private static void DrawChargeCells(Game2DGaugeArt.PixTarget dst, int x0, int y0, int charge, float tSec, float ignitionFlash)
        {
            bool over = charge >= ChargeCore.OverchargeAt;
            dst.Rect(x0, y0, 42, 11, Game2DGaugeArt.Edge);
            Color32 glassBg = over ? new Color32(10, 14, 24, 255) : new Color32(12, 14, 20, 255);
            Color32 divCol  = over ? new Color32(12, 16, 26, 255) : new Color32(16, 12, 14, 255);
            Color32 offSpec = new Color32(42, 46, 58, 255);
            dst.Rect(x0 + 1, y0 + 1, 40, 9, glassBg);
            float pulse = 0.5f + 0.5f * Mathf.Sin(tSec * 5.2f);

            Color32 Fl(Color32 c) => ignitionFlash > 0.01f ? Game2DGaugeArt.MixRgb(c, new Color32(244, 255, 255, 255), ignitionFlash) : c;

            for (int i = 0; i < 10; i++)
            {
                int lx = x0 + 1 + i * 4;
                int lv = (charge > i ? 1 : 0) + (charge > 10 + i ? 1 : 0) + (charge > 20 + i ? 1 : 0);
                if (lv == 0)
                {
                    dst.Put(lx + 1, y0 + 2, offSpec);
                }
                else if (!over)
                {
                    dst.Rect(lx, y0 + 1, 3, 9, Fl(new Color32(118, 62, 14, 255)));
                    dst.Rect(lx, y0 + 3, 3, 5, Fl(new Color32(196, 128, 32, 255)));
                    dst.Rect(lx + 1, y0 + 6, 2, 2, Fl(new Color32(248, 202, 84, 255)));
                    dst.Put(lx + 1, y0 + 2, Fl(new Color32(244, 212, 148, 255)));
                }
                else if (lv == 1)
                {
                    dst.Rect(lx, y0 + 1, 3, 9, Fl(new Color32(24, 76, 184, 255)));
                    dst.Rect(lx, y0 + 3, 3, 5, Fl(new Color32(52, 162, 252, 255)));
                    dst.Rect(lx + 1, y0 + 6, 2, 2, Fl(new Color32(126, 240, 255, 255)));
                    dst.Put(lx + 1, y0 + 2, Fl(new Color32(228, 252, 255, 255)));
                }
                else if (lv == 2)
                {
                    dst.Rect(lx, y0 + 1, 3, 9, Fl(new Color32(42, 132, 246, 255)));
                    dst.Rect(lx, y0 + 3, 3, 5, Fl(new Color32(116, 236, 255, 255)));
                    dst.Rect(lx + 1, y0 + 5, 2, 3, Fl(new Color32(240, 255, 255, 255)));
                    dst.Put(lx + 1, y0 + 2, new Color32(255, 255, 255, 255));
                }
                else
                {
                    byte bHi = (byte)(240 + Mathf.RoundToInt(15f * pulse));
                    dst.Rect(lx, y0 + 1, 3, 9, Fl(new Color32(84, 206, 255, 255)));
                    dst.Rect(lx, y0 + 2, 3, 7, Fl(new Color32(208, bHi, 255, 255)));
                    dst.Rect(lx + 1, y0 + 3, 1, 5, new Color32(255, 255, 255, 255));
                }
                if (i < 9) dst.Rect(lx + 3, y0 + 1, 1, 9, divCol);
            }

            int laps = Mathf.Min(3, (charge + 9) / 10);
            int px0 = x0 + 44;
            for (int t = 0; t < 3; t++)
            {
                int py = y0 + t * 4;
                dst.Rect(px0, py, 5, 3, Game2DGaugeArt.Edge);
                Color32 pipCol = t < laps
                    ? Fl(over ? new Color32(132, 242, 255, 255) : new Color32(250, 222, 120, 255))
                    : (over ? new Color32(34, 42, 56, 255) : new Color32(44, 38, 34, 255));
                dst.Rect(px0 + 1, py + 1, 3, 1, pipCol);
            }
        }

        private static uint Hash32(uint n)
        {
            n = (n ^ (n >> 16)) * 0x45d9f3bu;
            n = (n ^ (n >> 16)) * 0x45d9f3bu;
            return n ^ (n >> 16);
        }

        private static void DrawJaggedSegment(Game2DGaugeArt.PixTarget dst, int x0, int y0, int x1, int y1, bool bright)
        {
            int steps = Mathf.Max(Mathf.Abs(x1 - x0), Mathf.Abs(y1 - y0), 1);
            for (int s = 0; s <= steps; s++)
            {
                int px = Mathf.RoundToInt(x0 + (x1 - x0) * (s / (float)steps));
                int py = Mathf.RoundToInt(y0 + (y1 - y0) * (s / (float)steps));
                if ((s & 1) == 0) dst.Put(px, py + 1, Game2DGaugeArt.ArcBlue);
                bool isNode = s == 0 || s == steps;
                dst.Put(px, py, (bright && (isNode || s % 3 == 0)) ? Game2DGaugeArt.ArcCore : Game2DGaugeArt.ArcCyan);
            }
        }

        private static void DrawOverchargeBlueSparks(Game2DGaugeArt.PixTarget dst, int x, int y, int f)
        {
            float pulse = 0.5f + 0.5f * Mathf.Sin(f * 0.45f);

            // 1) 上下バスバーレール上を走る電撃ブルー光沢
            int gx1 = 39 + ((f * 5) % 52);
            int gx2 = 91 - ((f * 4 + 19) % 52);
            for (int k = 0; k < 2; k++)
            {
                int gx = k == 0 ? gx1 : gx2;
                int gy = k == 0 ? 1 : 16;
                dst.Put(x + gx - 1, y + gy, Game2DGaugeArt.ArcBlue);
                dst.Put(x + gx,     y + gy, Game2DGaugeArt.ArcCyan);
                dst.Put(x + gx + 1, y + gy, (f & 1) == 0 ? Game2DGaugeArt.ArcCore : Game2DGaugeArt.ArcCyan);
                dst.Put(x + gx + 2, y + gy, Game2DGaugeArt.ArcBlue);
            }

            if (f % 3 != 0) { dst.Put(x + 1, y + 6, f % 6 == 1 ? Game2DGaugeArt.ArcCore : Game2DGaugeArt.ArcCyan); dst.Put(x + 2, y + 5, Game2DGaugeArt.ArcBlue); }
            if (f % 4 < 2)  { dst.Put(x + 37, y + 1, Game2DGaugeArt.ArcCyan); dst.Put(x + 37, y + 4, Game2DGaugeArt.ArcCore); }
            else            { dst.Put(x + 93, y + 1, Game2DGaugeArt.ArcCyan); dst.Put(x + 93, y + 13, Game2DGaugeArt.ArcCore); }

            // 2) 数値窓上下の青反射チック
            Color32 rimC = pulse > 0.55f ? Game2DGaugeArt.ArcCyan : Game2DGaugeArt.ArcBlue;
            dst.Put(x + 21, y + 2, rimC); dst.Put(x + 35, y + 2, rimC);
            dst.Put(x + 21, y + 15, Game2DGaugeArt.ArcDeep); dst.Put(x + 35, y + 15, Game2DGaugeArt.ArcDeep);

            // 3) 2 コマ保持の鋭角 1px 電撃ブルー放電アーク
            uint burst = (uint)(f / 2);
            uint h1 = Hash32(burst * 7919u + 13u);
            uint h2 = Hash32(burst * 4421u + 97u);
            uint h3 = Hash32(burst * 3571u + 41u);

            bool firedRail = false;
            if (h1 % 5u < 4u)
            {
                firedRail = true;
                int ax0 = 38 + (int)(h1 % 34u);
                int span = 10 + (int)((h1 >> 4) % 10u);
                int ax1 = Mathf.Min(93, ax0 + span);
                int mid1 = ax0 + span / 3;
                int mid2 = ax0 + (2 * span) / 3;
                int dy1 = ((h1 >> 8) & 1u) != 0 ? -2 : -1;
                int dy2 = dy1 == -2 ? -1 : -2;
                bool br = (f & 1) == 0;
                DrawJaggedSegment(dst, x + ax0, y + 1, x + mid1, y + dy1, br);
                DrawJaggedSegment(dst, x + mid1, y + dy1, x + mid2, y + dy2, br);
                DrawJaggedSegment(dst, x + mid2, y + dy2, x + ax1, y + 1, br);
            }
            if (h2 % 4u < 3u || !firedRail)
            {
                int bx0 = 39 + (int)(h2 % 38u);
                int span = 8 + (int)((h2 >> 5) % 10u);
                int bx1 = Mathf.Min(92, bx0 + span);
                int mid = (bx0 + bx1) / 2;
                bool br = (f & 1) == 1;
                DrawJaggedSegment(dst, x + bx0, y + 16, x + mid, y + 18, br);
                DrawJaggedSegment(dst, x + mid, y + 18, x + bx1, y + 16, br);
            }
            if (h3 % 3u == 0u)
            {
                DrawJaggedSegment(dst, x + 1, y + 6, x - 1, y + 4, true);
                DrawJaggedSegment(dst, x - 1, y + 4, x + 2, y + 2, true);
                DrawJaggedSegment(dst, x + 2, y + 2, x + 6, y + 3, true);
            }
            else if (h3 % 3u == 1u)
            {
                bool br = (f & 1) == 0;
                DrawJaggedSegment(dst, x + 1, y + 11, x - 2, y + 9, br);
                DrawJaggedSegment(dst, x - 2, y + 9, x + 1, y + 7, br);
            }
            if (burst % 3u == 1u)
            {
                int cx0 = 43 + (int)((h1 >> 10) % 24u);
                DrawJaggedSegment(dst, x + cx0, y + 2, x + cx0 + 4, y + 7, true);
                DrawJaggedSegment(dst, x + cx0 + 4, y + 7, x + cx0 + 1, y + 11, true);
                DrawJaggedSegment(dst, x + cx0 + 1, y + 11, x + cx0 + 6, y + 15, true);
            }

            // 4) 端子周囲から弾ける 1×1 電撃スパーク
            EmitSpark(dst, x, y, f,  2,  4, -0.7f, -0.8f, 7, 0);
            EmitSpark(dst, x, y, f, 37,  0, -0.3f, -0.7f, 6, 2);
            EmitSpark(dst, x, y, f, 65, 17,  0.4f,  0.6f, 8, 4);
            EmitSpark(dst, x, y, f, 93,  1,  0.6f, -0.6f, 7, 1);
            EmitSpark(dst, x, y, f, 79,  0,  0.2f, -0.8f, 6, 5);
            EmitSpark(dst, x, y, f,  0, 12, -0.6f,  0.5f, 8, 3);
        }

        private static void EmitSpark(Game2DGaugeArt.PixTarget dst, int x, int y, int f, int ex, int ey, float vx, float vy, int period, int ph)
        {
            int age = (f + ph) % period;
            if (age >= 5) return;
            int px = Mathf.RoundToInt(x + ex + vx * age);
            int py = Mathf.RoundToInt(y + ey + vy * age);
            dst.Put(px, py, age == 0 ? Game2DGaugeArt.ArcCore : age <= 2 ? Game2DGaugeArt.ArcCyan : Game2DGaugeArt.ArcBlue);
        }
    }
}
