using UnityEngine;

namespace UI.Game2D.Battle
{
    /// <summary>
    /// v15 透明感ガラス管・液体 HP バー (ルビー / ラストスタンド黄金エリクサー) + 大ダメージ揺れ (HP 総量 3 割超) +
    /// ラストスタンド切断端の常時発光・小粒子パーティクル描画器。
    /// <list type="bullet">
    /// <item>通常戦闘 HUD / 航行 HUD: <c>1×1</c> dot (<see cref="DrawSmall1x(BattleCanvas,int,int,int,int,float,bool,ref SloshState,float)"/> / <see cref="DrawSmall1x(KitPix,int,int,int,int,float,bool,float)"/>)</item>
    /// <item>暗転拡大 HP バー (蘇生・ラストスタンド・致死): 厳密 <c>2×2</c> dot (<see cref="DrawEnlarged2x"/>)</item>
    /// </list>
    /// </summary>
    public static class Game2DLiquidHpBar
    {
        public const int EnlargedW = 256, EnlargedH = 36;
        public const int TroughX0 = 10, TroughY0 = 10, TroughX1 = 246, TroughY1 = 26, TroughMid = 128;

        public readonly struct Palette
        {
            public readonly Color32 RimDeep, ClearDk, BodyMid, GlowIn, Caustic, SpecHi, SpecSoft, Bubble, GlassBg, GlassHi, GlassLo;
            public Palette(Color32 rimDeep, Color32 clearDk, Color32 bodyMid, Color32 glowIn, Color32 caustic,
                Color32 specHi, Color32 specSoft, Color32 bubble, Color32 glassBg, Color32 glassHi, Color32 glassLo)
            {
                RimDeep = rimDeep; ClearDk = clearDk; BodyMid = bodyMid; GlowIn = glowIn; Caustic = caustic;
                SpecHi = specHi; SpecSoft = specSoft; Bubble = bubble; GlassBg = glassBg; GlassHi = glassHi; GlassLo = glassLo;
            }
        }

        // v15 承認パレット: 左端・上下を深い暗紅/暗琥珀で引き締め、y=1 ガラス反射の直下に暗い透明帯を挟み、下部内部に屈折コースティック光を集中させる
        public static readonly Palette Ruby = new Palette(
            rimDeep:  new Color32( 54,   6,  16, 255),
            clearDk:  new Color32( 96,  10,  26, 255),
            bodyMid:  new Color32(148,  16,  36, 255),
            glowIn:   new Color32(208,  28,  46, 255),
            caustic:  new Color32(252,  76,  66, 255),
            specHi:   new Color32(255, 240, 240, 255),
            specSoft: new Color32(224, 140, 148, 255),
            bubble:   new Color32(255, 224, 218, 255),
            glassBg:  new Color32( 13,   7,  11, 255),
            glassHi:  new Color32( 42,  32,  40, 255),
            glassLo:  new Color32( 24,  17,  24, 255));

        public static readonly Palette Amber = new Palette(
            rimDeep:  new Color32( 64,  28,   6, 255),
            clearDk:  new Color32(118,  54,  10, 255),
            bodyMid:  new Color32(178,  94,  18, 255),
            glowIn:   new Color32(234, 154,  36, 255),
            caustic:  new Color32(255, 224, 102, 255),
            specHi:   new Color32(255, 252, 232, 255),
            specSoft: new Color32(236, 188, 104, 255),
            bubble:   new Color32(255, 246, 206, 255),
            glassBg:  new Color32( 15,  11,   8, 255),
            glassHi:  new Color32( 48,  40,  28, 255),
            glassLo:  new Color32( 28,  22,  16, 255));

        // 敵頭上液体ガラス管パレット (v3 案A 確定: 深紅ガーネット液体)
        public static readonly Palette Garnet = new Palette(
            rimDeep:  new Color32( 42,   6,  18, 255),
            clearDk:  new Color32( 82,  10,  28, 255),
            bodyMid:  new Color32(136,  16,  40, 255),
            glowIn:   new Color32(196,  28,  52, 255),
            caustic:  new Color32(246,  80,  76, 255),
            specHi:   new Color32(255, 240, 240, 255),
            specSoft: new Color32(214, 134, 146, 255),
            bubble:   new Color32(255, 224, 218, 255),
            glassBg:  new Color32( 14,   8,  12, 255),
            glassHi:  new Color32( 44,  34,  42, 255),
            glassLo:  new Color32( 24,  18,  26, 255));

        // Tier 2-1A 案B: 休憩回復見込みの薄桃ゴースト液体パレット
        public static readonly Palette RoseGhost = new Palette(
            rimDeep:  new Color32( 62,  24,  34, 255),
            clearDk:  new Color32(104,  46,  62, 255),
            bodyMid:  new Color32(152,  74,  94, 255),
            glowIn:   new Color32(206, 118, 134, 255),
            caustic:  new Color32(246, 184, 184, 255),
            specHi:   new Color32(255, 246, 244, 255),
            specSoft: new Color32(228, 178, 186, 255),
            bubble:   new Color32(255, 236, 232, 255),
            glassBg:  new Color32( 13,   7,  11, 255),
            glassHi:  new Color32( 42,  32,  40, 255),
            glassLo:  new Color32( 24,  17,  24, 255));

        // Tier 2-1B 案C: 航行物資 1 ゲージ目盛り付き茶液パレット
        public static readonly Palette HoneyOchre = new Palette(
            rimDeep:  new Color32( 54,  34,  10, 255),
            clearDk:  new Color32(104,  68,  18, 255),
            bodyMid:  new Color32(156, 108,  28, 255),
            glowIn:   new Color32(208, 156,  48, 255),
            caustic:  new Color32(246, 208,  96, 255),
            specHi:   new Color32(255, 248, 218, 255),
            specSoft: new Color32(222, 188, 118, 255),
            bubble:   new Color32(255, 244, 204, 255),
            glassBg:  new Color32( 16,  12,   8, 255),
            glassHi:  new Color32( 46,  38,  28, 255),
            glassLo:  new Color32( 26,  22,  16, 255));

        // ショップ補給到達見込みの透過薄蜂蜜ゴースト液体パレット (v2/v6/v9 確定)
        public static readonly Palette HoneyGhost = new Palette(
            rimDeep:  new Color32( 56,  44,  24, 255),
            clearDk:  new Color32( 96,  76,  44, 255),
            bodyMid:  new Color32(146, 120,  74, 255),
            glowIn:   new Color32(196, 168, 114, 255),
            caustic:  new Color32(242, 224, 176, 255),
            specHi:   new Color32(255, 250, 236, 255),
            specSoft: new Color32(228, 212, 178, 255),
            bubble:   new Color32(255, 248, 226, 255),
            glassBg:  new Color32( 15,  11,   8, 255),
            glassHi:  new Color32( 44,  36,  28, 255),
            glassLo:  new Color32( 25,  21,  16, 255));

        // Tier 2-1C 案A: 援護【装填】透過シアン液体パレット
        public static readonly Palette SupportCyan = new Palette(
            rimDeep:  new Color32( 14,  44,  64, 255),
            clearDk:  new Color32( 26,  86, 124, 255),
            bodyMid:  new Color32( 46, 138, 188, 255),
            glowIn:   new Color32( 88, 198, 240, 255),
            caustic:  new Color32(162, 242, 255, 255),
            specHi:   new Color32(244, 255, 255, 255),
            specSoft: new Color32(166, 226, 246, 255),
            bubble:   new Color32(236, 252, 255, 255),
            glassBg:  new Color32(  9,  13,  18, 255),
            glassHi:  new Color32( 32,  44,  56, 255),
            glassLo:  new Color32( 18,  26,  34, 255));

        // Tier 2-1C 案A: 援護【装填】増加見込み用の透過エメラルドパレット
        public static readonly Palette Emerald = new Palette(
            rimDeep:  new Color32( 12,  48,  26, 255),
            clearDk:  new Color32( 24,  92,  48, 255),
            bodyMid:  new Color32( 44, 146,  78, 255),
            glowIn:   new Color32( 78, 206, 114, 255),
            caustic:  new Color32(154, 246, 162, 255),
            specHi:   new Color32(242, 255, 244, 255),
            specSoft: new Color32(156, 226, 178, 255),
            bubble:   new Color32(236, 255, 240, 255),
            glassBg:  new Color32( 10,  15,  12, 255),
            glassHi:  new Color32( 32,  46,  38, 255),
            glassLo:  new Color32( 18,  28,  22, 255));

        // 真鍮枠・真鍮留め具・シアン被膜の共通色 (v3 モック準拠)
        private static readonly Color32 BrassEdge   = new Color32( 10,   8,  10, 255),
                                        BrassHi     = new Color32(242, 206, 124, 255),
                                        BrassMid    = new Color32(178, 142,  82, 255),
                                        BrassDk     = new Color32(112,  86,  48, 255),
                                        BrassShadow = new Color32( 62,  46,  26, 255),
                                        BrassRivet  = new Color32(246, 206, 118, 255),
                                        CyanWhite   = new Color32(252, 255, 255, 255),
                                        CyanIce     = new Color32(214, 248, 255, 255),
                                        CyanPale    = new Color32(150, 232, 255, 255),
                                        CyanFrame   = new Color32( 78, 186, 236, 255),
                                        CyanDeep    = new Color32( 38, 116, 162, 255);

        private static readonly Color32[] GoldRamp =
        {
            new Color32( 58,  32,   8, 255),
            new Color32(156,  86,  24, 255),
            new Color32(224, 152,  54, 255),
            new Color32(255, 208, 114, 255),
            new Color32(255, 242, 188, 255),
            new Color32(255, 255, 255, 255),
        };

        private static readonly (float ux, float sp, float ph, float amp)[] Bubbles =
        {
            (0.10f, 0.20f, 0.14f, 0.45f),
            (0.24f, 0.17f, 0.63f, 0.55f),
            (0.39f, 0.23f, 0.35f, 0.45f),
            (0.55f, 0.19f, 0.82f, 0.55f),
            (0.71f, 0.22f, 0.24f, 0.45f),
            (0.85f, 0.18f, 0.71f, 0.50f),
        };

        private static readonly (float yRel, float vx, float vy, float period, float phase, float driftUp, bool bright)[] SeamEmitters2x =
        {
            ( 5f,  20f, -14f, 0.52f, 0.00f, -18f, true ),
            ( 9f,  34f,  -8f, 0.64f, 0.13f, -24f, false),
            (13f,  26f, -18f, 0.46f, 0.27f, -20f, true ),
            (17f,  40f,  -4f, 0.58f, 0.39f, -14f, false),
            (21f,  22f,  10f, 0.60f, 0.08f, -28f, true ),
            (25f,  30f,   6f, 0.50f, 0.44f, -22f, false),
            (29f,  18f,  14f, 0.66f, 0.21f, -30f, true ),
            (11f,  14f, -22f, 0.44f, 0.32f, -16f, true ),
            (23f,  16f,  -2f, 0.55f, 0.17f, -26f, false),
            (15f,  46f, -10f, 0.42f, 0.05f, -12f, true ),
        };

        private static readonly (float yRel, float vx, float vy, float period, float phase, bool bright)[] SeamEmitters1x =
        {
            (0.5f,  9f,  -7f, 0.48f, 0.00f, true ),
            (2.0f, 14f,  -4f, 0.56f, 0.16f, false),
            (3.5f, 11f,  -9f, 0.42f, 0.29f, true ),
            (5.0f, 13f,  -2f, 0.52f, 0.38f, false),
            (1.5f,  7f, -11f, 0.60f, 0.11f, true ),
            (4.5f,  8f,  -6f, 0.46f, 0.24f, false),
        };

        public struct Droplet
        {
            public float x, y, life;
        }

        /// <summary>減衰ばねスロッシュ (k=40, c=6.2) + 大ダメージ時プレート揺れ + 残滴トレイル状態。</summary>
        public struct SloshState
        {
            public float time;
            public float slosh;
            public float sloshV;
            public float prevRatio;
            public bool hasPrev;
            public float shakeT;
            public float shakeDur;
            public float shakeAmp;
            public float dropCooldown;
            public Droplet[] droplets;
            public int dropCount;

            public void Reset(float initialRatio)
            {
                time = 0f; slosh = 0f; sloshV = 0f;
                prevRatio = Mathf.Clamp01(initialRatio); hasPrev = true;
                shakeT = 0f; shakeDur = 0f; shakeAmp = 0f; dropCooldown = 0f;
                dropCount = 0;
            }

            public void EnsureInit()
            {
                if (droplets == null) droplets = new Droplet[6];
            }

            /// <summary>被弾衝撃を加える。単発ダメージが最大 HP の 3 割超 (taken * 10 > maxHp * 3) で大揺れ + 強スロッシュ + 残滴 3 粒。</summary>
            public void TriggerDamage(int taken, int maxHp, float ratioAfter, int troughUnits)
            {
                EnsureInit();
                if (taken <= 0 || maxHp <= 0) return;
                bool heavy = taken * 10 > maxHp * 3;
                if (heavy)
                {
                    shakeAmp = 2.8f;
                    shakeDur = 0.25f;
                    shakeT = shakeDur;
                    sloshV = Mathf.Clamp(sloshV - 9.8f, -14f, 14f);
                    slosh = Mathf.Clamp(slosh - 0.38f, -1.1f, 1.1f);
                    SpawnDroplets(ratioAfter, troughUnits, 3);
                }
                else
                {
                    float frac = taken / (float)maxHp;
                    shakeAmp = 1.1f;
                    shakeDur = 0.12f;
                    shakeT = shakeDur;
                    sloshV = Mathf.Clamp(sloshV - (2.4f + frac * 14f), -10f, 10f);
                    if (frac > 0.12f) SpawnDroplets(ratioAfter, troughUnits, 1);
                }
                prevRatio = Mathf.Clamp01(ratioAfter);
                hasPrev = true;
            }

            public void TriggerHeal(int gained, int maxHp, float ratioAfter)
            {
                EnsureInit();
                if (gained <= 0 || maxHp <= 0) return;
                float frac = gained / (float)maxHp;
                sloshV = Mathf.Clamp(sloshV + 2.8f + frac * 8f, -12f, 12f);
                prevRatio = Mathf.Clamp01(ratioAfter);
                hasPrev = true;
            }

            private void SpawnDroplets(float ratioAfter, int troughUnits, int count)
            {
                EnsureInit();
                float baseX = Mathf.Clamp01(ratioAfter) * troughUnits + 2f;
                for (int i = 0; i < count; i++)
                {
                    int idx = dropCount < droplets.Length ? dropCount++ : (i % droplets.Length);
                    droplets[idx] = new Droplet
                    {
                        x = baseX + i * 2.6f + ((int)(time * 37f + i * 11) % 3),
                        y = 1.5f + ((i * 2 + (int)(time * 23f)) % 3),
                        life = 0.05f + i * 0.10f,
                    };
                }
            }

            /// <summary>減衰ばね (k=40, c=6.2)・揺れ・残滴を dt 秒進める。</summary>
            public void Step(float dt, float currentRatio, int troughUnits, bool trackContinuousDrain = false)
            {
                EnsureInit();
                dt = Mathf.Clamp(dt, 0f, 0.05f);
                time += dt;
                currentRatio = Mathf.Clamp01(currentRatio);

                if (trackContinuousDrain)
                {
                    if (!hasPrev || Mathf.Abs(currentRatio - prevRatio) > 0.45f)
                    {
                        slosh = 0f; sloshV = 0f; dropCount = 0;
                    }
                    else if (dt > 0.0001f)
                    {
                        float dr = (currentRatio - prevRatio) / dt;
                        sloshV += Mathf.Clamp(dr * 4.5f, -8f, 8f) * dt * 6f;
                        dropCooldown -= dt;
                        if (dr < -0.25f && dropCooldown <= 0f && dropCount < droplets.Length)
                        {
                            droplets[dropCount++] = new Droplet
                            {
                                x = currentRatio * troughUnits + 1.5f,
                                y = 3.0f + ((int)(time * 97f) % 5) * 1.1f,
                                life = 0.05f,
                            };
                            dropCooldown = 0.06f;
                        }
                    }
                    prevRatio = currentRatio;
                    hasPrev = true;
                }

                const float kSpring = 40f, cDamp = 6.2f;
                float acc = -kSpring * slosh - cDamp * sloshV;
                sloshV += acc * dt;
                slosh = Mathf.Clamp(slosh + sloshV * dt, -1.1f, 1.1f);

                if (shakeT > 0f) shakeT = Mathf.Max(0f, shakeT - dt);

                int w = 0;
                for (int i = 0; i < dropCount; i++)
                {
                    var d = droplets[i];
                    d.y += dt * 1.8f;
                    d.life += dt / 0.36f;
                    if (d.life < 1f) droplets[w++] = d;
                }
                dropCount = w;
            }

            public int ShakeOffsetX()
            {
                if (shakeT <= 0f || shakeDur <= 0f) return 0;
                float u = shakeT / shakeDur;
                int sign = ((int)(time * 42f) & 1) == 0 ? 1 : -1;
                return Mathf.RoundToInt(shakeAmp * u * u * sign);
            }

            public int ShakeOffsetY()
            {
                if (shakeT <= 0f || shakeDur <= 0f || shakeAmp < 2f) return 0;
                float u = shakeT / shakeDur;
                int sign = ((int)(time * 31f + 1) & 1) == 0 ? 1 : -1;
                return Mathf.RoundToInt(1.2f * u * u * sign);
            }
        }

        // =====================================================================
        //  1. 1×1 dot 小型 HUD 液体 HP バー (戦闘 HUD / 航行 HUD)
        // =====================================================================

        /// <summary>戦闘 HUD (BattleCanvas・1×1 dot) 用: 透明感ルビー/黄金液体 + 残滴 + 低 HP 鼓動。</summary>
        public static void DrawSmall1x(BattleCanvas c, int x0, int y0, int w, int h, float ratio, bool isAmber, ref SloshState st, float dark = 1f)
        {
            var pal = isAmber ? Amber : Ruby;
            DrawSmall1xCore(
                (px, py, col) => c.Put(px, py, ScaleCol(col, dark)),
                x0, y0, w, h, ratio, pal, st.time, st.slosh, st.droplets, st.dropCount);
        }

        /// <summary>航行 HUD (KitPix・1×1 dot) 用: 戦闘 HUD と同じ透明感ルビー/黄金液体。</summary>
        public static void DrawSmall1x(KitPix p, int x0, int y0, int w, int h, float ratio, bool isAmber, float time)
        {
            var pal = isAmber ? Amber : Ruby;
            DrawSmall1xCore((px, py, col) => p.Set(px, py, col), x0, y0, w, h, ratio, pal, time, 0f, null, 0);
        }

        private delegate void PutPx(int x, int y, Color32 col);
        private delegate void BlendPx(int x, int y, Color32 col, float alpha);

        private static float OrganicWave(int x, float tSec, float seed)
        {
            // 非周期の 3 周波合成 + 空間位相ずらしで広幅バー (212px 等) のタイリング感を排除
            float xf = x + seed * 17.3f;
            float w1 = Mathf.Sin(xf * 0.053f - tSec * 1.45f + 0.4f) * 0.46f;
            float w2 = Mathf.Sin(xf * 0.137f + tSec * 0.92f + 2.1f) * 0.34f;
            float w3 = Mathf.Sin(xf * 0.271f - tSec * 2.18f + 4.7f) * 0.20f;
            return w1 + w2 + w3;
        }

        private static float OrganicGlint(int x, float tSec)
        {
            float w1 = Mathf.Sin(x * 0.041f - tSec * 1.35f + 1.1f) * 0.52f;
            float w2 = Mathf.Sin(x * 0.113f + tSec * 0.78f + 3.4f) * 0.33f;
            float w3 = Mathf.Sin(x * 0.239f - tSec * 1.95f + 0.6f) * 0.15f;
            return w1 + w2 + w3;
        }

        private static uint HashU32(uint v)
        {
            v ^= v >> 16;
            v *= 0x7feb352du;
            v ^= v >> 15;
            v *= 0x846ca68bu;
            v ^= v >> 16;
            return v;
        }

        private static void DrawSmall1xCore(PutPx put, int x0, int y0, int w, int h, float ratio, in Palette pal,
            float tSec, float slosh, Droplet[] droplets, int dropCount, bool organicWide = false, int extraBubbles = 0)
        {
            if (w <= 0 || h <= 0) return;
            ratio = Mathf.Clamp01(ratio);

            // 1) 空ガラス管の背景 + 有機的な上/下ガラス反射
            var bgTop = new Color32((byte)Mathf.Max(0, pal.GlassBg.r - 5), (byte)Mathf.Max(0, pal.GlassBg.g - 3), (byte)Mathf.Max(0, pal.GlassBg.b - 4), 255);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    Color32 c = y == 0 ? bgTop : pal.GlassBg;
                    if (y == 1 && x >= 2 && x < w - 2)
                    {
                        bool streak = organicWide
                            ? (Mathf.Sin(x * 0.083f + 0.7f) + Mathf.Sin(x * 0.211f + 2.3f) * 0.55f > -0.35f)
                            : ((x % 18) != 0 && (x % 18) != 1 && (x % 18) != 10);
                        if (streak) c = pal.GlassHi;
                    }
                    else if (y == h - 2 && x >= 2 && x < w - 2)
                    {
                        bool streak = organicWide
                            ? (Mathf.Sin(x * 0.067f + 2.9f) + Mathf.Sin(x * 0.193f + 0.4f) * 0.50f > -0.25f)
                            : ((x % 22) != 0 && (x % 22) != 1 && (x % 22) != 2 && (x % 22) != 12);
                        if (streak) c = pal.GlassLo;
                    }
                    put(x0 + x, y0 + y, c);
                }

            // 2) 透明感液体本体 (左端暗縁・y=1 ガラス反射・y=2 深い透明帯・下部コースティック発光・丸みメニスカス)
            if (ratio > 0.001f)
            {
                float fillF = Mathf.Max(3f, w * ratio);
                float cy = (h - 1) * 0.5f, ry = h * 0.5f;
                bool isFull = ratio >= 0.992f;
                float rxTip = isFull ? 0f : Mathf.Min(fillF * 0.45f, Mathf.Max(1.8f, 2.6f + slosh * 1.1f));
                float idleSwell = Mathf.Sin(tSec * 2.4f) * 0.22f;
                bool lowHp = ratio <= 0.25f;
                float lowPulse = lowHp ? 0.5f + 0.5f * Mathf.Sin(tSec * 6.5f) : 0f;

                for (int y = 0; y < h; y++)
                {
                    float yn = (y - cy) / ry;
                    int exI;
                    if (isFull) exI = w;
                    else
                    {
                        float ynG = Mathf.Clamp(yn - 0.14f, -0.98f, 0.98f);
                        float dome = Mathf.Sqrt(Mathf.Max(0f, 1f - ynG * ynG));
                        float waveY = Mathf.Sin(tSec * 3.2f - y * 0.55f) * (0.16f + 0.55f * Mathf.Abs(slosh));
                        float tiltY = (yn * 0.35f) - yn * slosh * 1.25f;
                        exI = Mathf.Clamp(Mathf.RoundToInt((fillF - rxTip * 0.60f) + rxTip * dome + idleSwell + waveY + tiltY), 0, w);
                    }
                    if (exI <= 0) continue;
                    int sxI = (y == 0 || y == h - 1) && fillF >= 4f ? 1 : 0;

                    for (int x = sxI; x < exI; x++)
                    {
                        int distL = x - sxI;
                        int distR = (exI - 1) - x;
                        float cWave = organicWide
                            ? OrganicWave(x, tSec, y * 0.17f)
                            : (Mathf.Sin(x * 0.16f - tSec * 2.0f) * 0.65f + Mathf.Sin(x * 0.29f + tSec * 1.3f + 0.8f) * 0.35f);
                        float gWave = organicWide
                            ? OrganicGlint(x, tSec)
                            : Mathf.Sin(x * 0.14f - tSec * 2.2f);
                        Color32 col;

                        if (y == 0)
                            col = (distL <= 1 || distR <= 1) ? pal.RimDeep : pal.ClearDk;
                        else if (y == h - 1)
                            col = pal.RimDeep;
                        else if (distL == 0)
                            col = (y <= 1 || y >= h - 2) ? pal.RimDeep : pal.ClearDk;
                        else if (distL == 1 && (y == 1 || y == h - 2))
                            col = pal.ClearDk;
                        else if (!isFull && distR == 0)
                            col = (y <= 1 || y >= h - 2) ? pal.ClearDk : (y <= h / 2 ? pal.BodyMid : pal.GlowIn);
                        else if (y == 1)
                        {
                            if (distL >= 2 && distR >= 2)
                                col = gWave > 0.28f ? pal.SpecHi : (gWave > -0.32f ? pal.SpecSoft : pal.ClearDk);
                            else if (distL >= 2 && distR == 1 && !isFull)
                                col = gWave > -0.2f ? pal.SpecSoft : pal.ClearDk;
                            else
                                col = pal.ClearDk;
                        }
                        else if (y == 2 && h >= 6)
                        {
                            float dThr = organicWide ? 0.32f : 0.50f;
                            col = (distL <= 1 || cWave <= dThr) ? pal.ClearDk : pal.BodyMid;
                        }
                        else if (y == h - 2)
                        {
                            float thr = lowHp ? -0.55f - 0.30f * lowPulse : (organicWide ? -0.14f : -0.22f);
                            if (distL <= 1) col = pal.BodyMid;
                            else if (distR >= 1 && cWave > thr) col = pal.Caustic;
                            else col = pal.GlowIn;
                        }
                        else
                        {
                            // 中層 (h >= 8 の拡大バーは不規則な揺らぎ濃淡を入れてタイリングを完全に崩す)
                            if (organicWide && h >= 8)
                            {
                                float bodyW = OrganicWave(x, tSec * 0.8f, y * 1.13f + 3.1f);
                                float hNoise = ((HashU32((uint)(x * 73856093 ^ y * 19349663)) & 255u) / 255f) - 0.5f;
                                float v = bodyW + hNoise * 0.28f + (y >= h - 3 ? 0.24f : -0.06f);
                                col = v > 0.44f ? pal.Caustic : (v > 0.04f ? pal.GlowIn : (v > -0.42f ? pal.BodyMid : pal.ClearDk));
                            }
                            else
                            {
                                col = (distL >= 2 && cWave > 0.10f) ? pal.GlowIn : pal.BodyMid;
                            }
                        }

                        put(x0 + x, y0 + y, col);
                    }
                }

                // 広幅拡大バー (h >= 8) または補給上昇演出 (extraBubbles > 0) の浮遊気泡 (不規則位置・上昇ループ)
                int nb = (organicWide && h >= 8 ? 9 : 0) + Mathf.Max(0, extraBubbles);
                if (nb > 0 && h >= 6)
                {
                    int fillLim = Mathf.Clamp(Mathf.RoundToInt(fillF) - 3, 0, w - 3);
                    int travel = Mathf.Max(1, h - 3);
                    for (int bi = 0; bi < nb; bi++)
                    {
                        uint h1 = HashU32((uint)(bi * 2654435761u + 97u));
                        float ux = 0.04f + (h1 & 1023u) / 1023f * 0.90f;
                        int bx = Mathf.RoundToInt(ux * w);
                        if (bx < 3 || bx >= fillLim) continue;
                        float spd = 0.32f + ((h1 >> 10) & 255u) / 255f * 0.42f;
                        float ph = ((h1 >> 18) & 255u) / 255f;
                        float u = (tSec * spd + ph) % 1f;
                        int by = h - 2 - Mathf.FloorToInt(u * travel);
                        int wobble = Mathf.RoundToInt(Mathf.Sin(tSec * 3.1f + bi * 1.9f) * 0.6f);
                        int pxB = bx + wobble;
                        if (pxB >= 2 && pxB < fillLim && by >= 1 && by <= h - 2)
                            put(x0 + pxB, y0 + by, (bi & 1) == 0 ? pal.Bubble : pal.SpecSoft);
                    }
                }
            }

            // 3) 急減時・大ダメージ時の残滴トレイル (1×1 dot)
            if (droplets != null && dropCount > 0)
            {
                for (int i = 0; i < dropCount; i++)
                {
                    var d = droplets[i];
                    int ix = Mathf.RoundToInt(d.x), iy = Mathf.RoundToInt(d.y);
                    if (ix >= 1 && ix < w - 1 && iy >= 1 && iy < h - 1 && d.life > 0f && d.life < 1f)
                    {
                        var dc = d.life < 0.42f ? pal.GlowIn : (d.life < 0.75f ? pal.BodyMid : pal.ClearDk);
                        put(x0 + ix, y0 + iy, dc);
                    }
                }
            }
        }

        // =====================================================================
        //  2. 1×1 dot ラストスタンド切断端の常時発光 + 小粒子パーティクル (小型 HUD 用)
        // =====================================================================

        public static void DrawLastStandSeam1x(BattleCanvas c, int seamX, int barY, int barH, float tSec, float dark = 1f)
            => DrawLastStandSeam1xCore((px, py, col) => c.Put(px, py, ScaleCol(col, dark)), seamX, barY, barH, tSec);

        public static void DrawLastStandSeam1x(KitPix p, int seamX, int barY, int barH, float tSec)
            => DrawLastStandSeam1xCore((px, py, col) => p.Set(px, py, col), seamX, barY, barH, tSec);

        private static void DrawLastStandSeam1xCore(PutPx put, int seamX, int barY, int barH, float tSec)
        {
            int tick = Mathf.FloorToInt(tSec * 16f);
            bool hi = (tick & 1) == 0;
            // 1×1 dot 発光切り口 (縦 1 dot 芯 + 左右の薄い琥珀縁)
            for (int dy = -1; dy <= barH; dy++)
            {
                int y = barY + dy;
                bool tip = dy == -1 || dy == barH;
                var core = tip ? GoldRamp[5] : (((dy + tick / 2) % 3 != 0) ? GoldRamp[5] : GoldRamp[4]);
                put(seamX, y, core);
                if (!tip)
                {
                    if (((dy + tick) & 1) == 0) put(seamX - 1, y, hi ? GoldRamp[3] : GoldRamp[2]);
                    if (((dy + tick + 1) & 1) == 0) put(seamX + 1, y, hi ? GoldRamp[2] : GoldRamp[1]);
                }
            }
            // 1×1 dot 小粒子パーティクル (常時右・上方向へ漂う)
            for (int i = 0; i < SeamEmitters1x.Length; i++)
            {
                var e = SeamEmitters1x[i];
                float u = ((tSec + e.phase) % e.period) / e.period;
                float age = u * e.period;
                int px = Mathf.RoundToInt(seamX + 1f + e.vx * age);
                int py = Mathf.RoundToInt(barY + e.yRel + e.vy * age - 6f * age * age);
                Color32 pc = u < 0.25f ? (e.bright ? GoldRamp[5] : GoldRamp[4])
                           : u < 0.60f ? (e.bright ? GoldRamp[4] : GoldRamp[3])
                           : u < 0.85f ? GoldRamp[2] : GoldRamp[1];
                put(px, py, pc);
            }
        }

        // =====================================================================
        //  2.5. 1×1 dot 敵頭上液体ガラス管 + ニキシー管混乱ゲージ + 自機被ダメ/守り透過変調 (Tier 1 v3 確定)
        // =====================================================================

        private static bool BayerKept(int px, int py, float keep)
            => keep >= 1f || BattleCanvas.Bayer[(py & 3) * 4 + (px & 3)] / 16f < keep;

        private static void PutK(BattleCanvas c, int px, int py, Color32 col, float dark, float keep)
        {
            if (BayerKept(px, py, keep)) c.Put(px, py, ScaleCol(col, dark));
        }

        private static void BlendK(BattleCanvas c, int px, int py, Color32 col, float alpha, float dark, float keep)
        {
            if (BayerKept(px, py, keep)) c.Put(px, py, ScaleCol(col, dark), alpha);
        }

        /// <summary>敵頭上液体ガラス管 HP バー (v3 案A: 真鍮枠＆真鍮留め具 + 深紅ガーネット液体 + 燻し金チップ減衰 + 透過金削れ見込み + ヴェスカシアン被膜連動)。</summary>
        public static void DrawEnemyLiquidBar1x(BattleCanvas c, int x, int y, int w, int h,
            int hp, int maxHp, int chipHp, int hpCut,
            int shield, int shieldMax, int shieldCut,
            float tSec, float dark = 1f, float keep = 1f)
        {
            if (w < 6 || h < 6 || keep <= 0f) return;
            DrawEnemyLiquidBar1xCore(
                (px, py, col) => PutK(c, px, py, col, dark, keep),
                (px, py, col, a) => BlendK(c, px, py, col, a, dark, keep),
                x, y, w, h, hp, maxHp, chipHp, hpCut, shield, shieldMax, shieldCut, tSec);
        }

        /// <summary>敵詳細パネル等 (KitPix・1×1 dot) 用: 敵頭上と同じ真鍮留め具付き液体ガラス管 HP バー + ヴェスカシアン被膜連動。</summary>
        public static void DrawEnemyLiquidBar1x(KitPix p, int x, int y, int w, int h,
            int hp, int maxHp, int chipHp, int hpCut,
            int shield, int shieldMax, int shieldCut,
            float tSec)
        {
            if (p == null || w < 6 || h < 6) return;
            DrawEnemyLiquidBar1xCore(
                (px, py, col) => p.Set(px, py, col),
                (px, py, col, a) => BlendKitPix(p, px, py, col, a),
                x, y, w, h, hp, maxHp, chipHp, hpCut, shield, shieldMax, shieldCut, tSec);
        }

        private static void DrawEnemyLiquidBar1xCore(PutPx put, BlendPx blend, int x, int y, int w, int h,
            int hp, int maxHp, int chipHp, int hpCut,
            int shield, int shieldMax, int shieldCut,
            float tSec)
        {
            if (w < 6 || h < 6) return;
            maxHp = Mathf.Max(1, maxHp);
            hp = Mathf.Clamp(hp, 0, maxHp);
            int inner = w - 2, th = h - 2;
            int tx = x + 1, ty = y + 1;

            // 1) 外周 1px 黒縁 (面取り留め具 + 本体枠)
            for (int px = x - 3; px <= x + w + 2; px++)
            {
                put(px, y - 1, BrassEdge);
                put(px, y + h, BrassEdge);
            }
            for (int py = y; py < y + h; py++)
            {
                bool corner = py == y || py == y + h - 1;
                put(corner ? x - 4 : x - 5, py, BrassEdge);
                put(corner ? x + w + 3 : x + w + 4, py, BrassEdge);
            }

            // 2) 左右 4×h 面取り真鍮留め具 (中央リベット付き)
            int rivetY = y + Mathf.Max(2, (h - 1) / 2);
            for (int py = y; py < y + h; py++)
            {
                int dy = py - y;
                bool top = dy == 0, bot = dy == h - 1;
                // 左留め具 (x-4..x-1)
                for (int dx = 0; dx < 4; dx++)
                {
                    if ((top || bot) && dx == 0) continue;
                    Color32 fc;
                    if (top) fc = BrassHi;
                    else if (bot) fc = BrassShadow;
                    else if (dy == 1) fc = dx == 0 ? BrassHi : (dx == 3 ? BrassDk : BrassMid);
                    else if (dy == h - 2 && dx == 0) fc = BrassShadow;
                    else if (py == rivetY && dx == 2) fc = BrassRivet;
                    else if (py == rivetY + 1 && dx == 2) fc = BrassMid;
                    else if (dx == 3) fc = BrassMid;
                    else fc = BrassDk;
                    put(x - 4 + dx, py, fc);
                }
                // 右留め具 (x+w..x+w+3・左右対称)
                for (int dx = 0; dx < 4; dx++)
                {
                    if ((top || bot) && dx == 3) continue;
                    Color32 fc;
                    if (top) fc = BrassHi;
                    else if (bot) fc = BrassShadow;
                    else if (dy == 1) fc = dx == 3 ? BrassHi : (dx == 0 ? BrassDk : BrassMid);
                    else if (dy == h - 2 && dx == 3) fc = BrassShadow;
                    else if (py == rivetY && dx == 1) fc = BrassRivet;
                    else if (py == rivetY + 1 && dx == 1) fc = BrassMid;
                    else if (dx == 0) fc = BrassMid;
                    else fc = BrassDk;
                    put(x + w + dx, py, fc);
                }
            }

            // 3) 本体真鍮上下・左右枠
            for (int px = tx; px < tx + inner; px++)
            {
                put(px, y, BrassHi);
                put(px, y + h - 1, BrassShadow);
            }
            for (int py = y; py < y + h; py++)
            {
                put(x, py, BrassDk);
                put(x + w - 1, py, BrassDk);
            }

            // 4) 空ガラス管背景 + 深紅ガーネット液体 (DrawSmall1xCore と同一光学構造)
            float ratio = hp / (float)maxHp;
            DrawSmall1xCore(put, tx, ty, inner, th, ratio, Garnet, tSec, 0f, null, 0);

            int fill = Mathf.Clamp(Mathf.CeilToInt(inner * hp / (float)maxHp), hp > 0 ? 1 : 0, inner);

            // 5) 燻し金チップ減衰 (コンボ/援護着弾直後の残像帯)
            if (chipHp > hp)
            {
                int chipW = Mathf.Clamp(Mathf.CeilToInt(inner * chipHp / (float)maxHp), 1, inner);
                int c0 = Mathf.Clamp(fill, 0, inner);
                for (int i = c0; i < chipW; i++)
                {
                    bool tip = i == chipW - 1;
                    for (int dy = 0; dy < th; dy++)
                    {
                        Color32 cc;
                        if (dy == 0) cc = new Color32(54, 42, 34, 255);
                        else if (dy == 1) cc = tip ? new Color32(146, 130, 110, 255) : new Color32(64, 52, 48, 255);
                        else if (dy == 2) cc = tip ? new Color32(84, 68, 54, 255) : new Color32(118, 94, 70, 255);
                        else if (dy == th - 2) cc = tip ? new Color32(124, 98, 70, 255) : new Color32(180, 148, 100, 255);
                        else if (dy == th - 1) cc = new Color32(48, 36, 28, 255);
                        else cc = tip ? new Color32(106, 84, 62, 255) : new Color32(152, 122, 84, 255);
                        put(tx + i, ty + dy, cc);
                    }
                }
            }

            // 6) 透過金削れ見込み + 白金区切り (本体 HP が削られる見込みがある時のみ)
            if (hpCut > 0 && fill > 0)
            {
                int cw = hpCut >= hp ? fill : Mathf.Clamp(Mathf.RoundToInt(inner * hpCut / (float)maxHp), 1, fill);
                int cutStart = fill - cw;
                for (int i = cutStart; i < fill; i++)
                {
                    int local = i - cutStart;
                    bool stripe = (local & 3) == 0;
                    for (int dy = 0; dy < th; dy++)
                    {
                        Color32 cc;
                        if (i == cutStart && cutStart > 0)
                            cc = (dy == 1 || dy == th - 2) ? new Color32(255, 252, 232, 255) : new Color32(255, 232, 160, 255);
                        else if (dy == 0) cc = new Color32(112, 66, 14, 255);
                        else if (dy == 1) cc = stripe ? new Color32(246, 204, 110, 255) : new Color32(255, 252, 228, 255);
                        else if (dy == 2) cc = stripe ? new Color32(208, 142, 42, 255) : new Color32(164, 98, 22, 255);
                        else if (dy == th - 2) cc = new Color32(255, 224, 112, 255);
                        else if (dy == th - 1) cc = new Color32(94, 46, 12, 255);
                        else cc = stripe ? new Color32(255, 210, 102, 255) : new Color32(226, 154, 42, 255);
                        put(tx + i, ty + dy, cc);
                    }
                }
                if (cutStart > 0)
                {
                    put(tx + cutStart, y, new Color32(255, 232, 160, 255));
                    put(tx + cutStart, y + h - 1, new Color32(244, 200, 92, 255));
                }
            }

            // 7) ヴェスカシールド: 液体ガラス管シアン結晶被膜連動 (自機案Aと同言語・本体深紅液体＆超過削れを透過)
            if (shield > 0)
            {
                int shMax = Mathf.Max(1, Mathf.Max(shieldMax, shield));
                int shW = Mathf.Clamp(Mathf.CeilToInt(inner * shield / (float)shMax), 1, inner);
                int shCutW = shieldCut > 0
                    ? (shieldCut >= shield ? shW : Mathf.Clamp(Mathf.RoundToInt(inner * shieldCut / (float)shMax), 1, shW))
                    : 0;
                int shKeepW = shW - shCutW;

                for (int i = 0; i < shW; i++)
                {
                    int px = tx + i;
                    bool isCut = i >= shKeepW;
                    bool isCap = i == shW - 1;
                    bool isDiv = shCutW > 0 && shKeepW > 0 && i == shKeepW;

                    // 上下真鍮枠をシアン結晶枠 (削れ域は白金破線) へ変調
                    Color32 topCol = !isCut ? CyanIce : (((i & 1) == 0) ? CyanWhite : new Color32(255, 232, 160, 255));
                    Color32 botCol = !isCut ? CyanFrame : (((i & 1) == 0) ? CyanPale : CyanDeep);
                    put(px, y, topCol);
                    put(px, y + h - 1, botCol);

                    // 管内上下の結晶反射縁
                    put(px, ty, isCut ? CyanPale : CyanFrame);
                    put(px, ty + 1, (isCut || isCap || isDiv) ? CyanWhite : CyanIce);
                    put(px, ty + th - 1, isCut ? CyanFrame : CyanDeep);

                    // 管内中段 (ty+2..ty+th-2): 透過淡青グレーズ / 区切り線 / 右端キャップ
                    for (int dy = 2; dy < th - 1; dy++)
                    {
                        if (isDiv)
                            put(px, ty + dy, dy == 3 ? new Color32(255, 232, 160, 255) : CyanWhite);
                        else if (isCap)
                            put(px, ty + dy, dy == 2 ? CyanIce : CyanPale);
                        else
                            blend(px, ty + dy, isCut ? CyanIce : CyanFrame, isCut ? 0.42f : 0.34f);
                    }
                }
            }
        }

        /// <summary>ボス混乱 (ダウン) ゲージ: 平常時フィラメント可視ニキシー管 (IN-9 / IN-13 風・全高 5px = 上下 1px スモークガラス壁 + 中身 3px 真空管 + 左右 3×5 真鍮フェルール)。</summary>
        public static void DrawNixieGauge1x(BattleCanvas c, int x, int y, int w, float ratio, bool isDown,
            float tSec, float dark = 1f, float keep = 1f)
        {
            if (w < 6 || keep <= 0f) return;
            DrawNixieGauge1xCore((px, py, col) => PutK(c, px, py, col, dark, keep), x, y, w, ratio, isDown, tSec);
        }

        /// <summary>敵詳細パネル等 (KitPix・1×1 dot) 用: 敵頭上と同じフィラメント可視ニキシー管混乱ゲージ (全高 5px + 下端 1px 黒縁)。</summary>
        public static void DrawNixieGauge1x(KitPix p, int x, int y, int w, float ratio, bool isDown, float tSec)
        {
            if (p == null || w < 6) return;
            DrawNixieGauge1xCore((px, py, col) => p.Set(px, py, col), x, y, w, ratio, isDown, tSec);
        }

        private static void DrawNixieGauge1xCore(PutPx put, int x, int y, int w, float ratio, bool isDown, float tSec)
        {
            if (w < 6) return;
            ratio = Mathf.Clamp01(ratio);
            int inner = w - 2;
            int tx = x + 1;
            int lit = ratio <= 0.0001f ? 0 : Mathf.Clamp(Mathf.RoundToInt(inner * ratio), 1, inner);
            bool hot = isDown || ratio >= 0.85f;

            // 1) 外周 1px 黒縁 (下端・左右フェルール外端・フェルール/管境界)
            for (int px = x - 3; px <= x + w + 2; px++)
                put(px, y + 5, BrassEdge);
            for (int dy = 0; dy < 5; dy++)
            {
                put(x - 4, y + dy, BrassEdge);
                put(x, y + dy, BrassEdge);
                put(x + w - 1, y + dy, BrassEdge);
                put(x + w + 3, y + dy, BrassEdge);
            }

            // 2) 左右 3×5 真鍮フェルール留め具 (中央リベット付き)
            for (int dy = 0; dy < 5; dy++)
            {
                Color32 baseC = dy == 0 ? BrassHi : dy == 1 ? BrassMid : dy == 4 ? BrassShadow : BrassDk;
                for (int dx = 0; dx < 3; dx++)
                {
                    Color32 lc = (dy == 2 && dx == 1) ? BrassRivet : baseC;
                    put(x - 3 + dx, y + dy, lc);
                    put(x + w + dx, y + dy, lc);
                }
            }

            // 3) スモークガラス壁 + 3px 真空管 + 常時可視連続直線フィラメント & 6px 電極支持リング + 点灯プラズマ (案C: 白熱1px直線芯 + 濃赤極薄ハロー + 先端点光)
            var glassTopBase = new Color32(56, 48, 54, 255);
            var glassTopHi   = new Color32(94, 84, 92, 255);
            var glassTopSoft = new Color32(72, 64, 70, 255);
            var glassBotBase = new Color32(34, 28, 32, 255);
            var vacBg        = new Color32(14, 10, 13, 255);
            var vacSheen     = new Color32(26, 20, 24, 255);

            for (int i = 0; i < inner; i++)
            {
                int px = tx + i;
                bool isAnchor = i == 0 || i == inner - 1;
                bool isRing = !isAnchor && (i % 6 == 3);

                // 上縁スモークガラス反射 (未点灯基準・点灯中も先端以外は暗スモーク維持)
                int gm = i % 14;
                Color32 topGlass = (gm >= 2 && gm <= 6) ? glassTopHi : (gm == 7 ? glassTopSoft : glassTopBase);
                Color32 botGlass = glassBotBase;

                if (i < lit)
                {
                    int d = (lit - 1) - i;
                    Color32 r1, r2, r3;
                    if (d == 0)
                    {
                        r1 = new Color32(176, 78, 24, 255);
                        r2 = new Color32(255, 255, 244, 255);
                        r3 = new Color32(148, 62, 20, 255);
                        topGlass = new Color32(108, 68, 52, 255);
                    }
                    else
                    {
                        r1 = hot ? new Color32(92, 30, 14, 255) : new Color32(72, 22, 12, 255);
                        r2 = hot ? new Color32(255, 234, 166, 255) : new Color32(255, 204, 102, 255);
                        r3 = hot ? new Color32(76, 24, 12, 255) : new Color32(58, 18, 11, 255);
                    }
                    put(px, y, topGlass);
                    put(px, y + 1, r1);
                    put(px, y + 2, r2);
                    put(px, y + 3, r3);
                    put(px, y + 4, botGlass);
                }
                else if (lit > 0 && i == lit)
                {
                    // 先端直後 1px のみ控えめな熱余光
                    put(px, y, topGlass);
                    put(px, y + 1, new Color32(44, 18, 12, 255));
                    put(px, y + 2, new Color32(164, 96, 56, 255));
                    put(px, y + 3, new Color32(34, 14, 11, 255));
                    put(px, y + 4, botGlass);
                }
                else
                {
                    // 平常時・未点灯域: 連続 1px 直線金属フィラメント + 6px 間隔支持リング + 両端アンカーピン
                    Color32 r1 = isAnchor ? new Color32(86, 72, 62, 255)
                               : isRing   ? new Color32(58, 48, 44, 255)
                               : ((gm >= 4 && gm <= 6) ? vacSheen : vacBg);
                    Color32 r2 = isAnchor ? new Color32(158, 140, 122, 255)
                               : isRing   ? new Color32(136, 120, 106, 255)
                               : new Color32(112, 96, 84, 255);
                    Color32 r3 = isAnchor ? new Color32(74, 60, 52, 255)
                               : isRing   ? new Color32(50, 40, 38, 255)
                               : vacBg;
                    put(px, y, topGlass);
                    put(px, y + 1, r1);
                    put(px, y + 2, r2);
                    put(px, y + 3, r3);
                    put(px, y + 4, botGlass);
                }
            }
        }

        /// <summary>自機 HP 板内部の被ダメ見込み (bite) と守り覆い (cover) の透過描画 (Sheet 3 案A)。
        /// v15 液体ガラス管の上から重ね、y=1 ガラス反射と y=4 コースティックを保った暗ワイン変調 + シアン結晶被膜で表現する (ラストスタンド半幅でも安全動作)。</summary>
        public static void DrawPlayerPreviewOverlay1x(BattleCanvas c, int bx, int by, int effW, int bh,
            int hpFillW, int biteW, int coverW, bool isAmber, float dark = 1f)
        {
            if (effW <= 0 || bh < 4 || hpFillW <= 0 || biteW <= 0) return;
            hpFillW = Mathf.Clamp(hpFillW, 1, effW);
            biteW = Mathf.Clamp(biteW, 1, hpFillW);
            coverW = Mathf.Clamp(coverW, 0, biteW);

            int biteX0 = hpFillW - biteW;
            int coverX0 = hpFillW - coverW;

            // 1) 未防御の被弾見込み帯 [biteX0 .. coverX0 - 1]: 暗ワイン/暗琥珀変調 + 切断面ハイライト + 赤点線縁
            if (coverX0 > biteX0)
            {
                var rimTopDot = new Color32(204, 56, 48, 255);
                var rimTopHi  = new Color32(252, 118, 96, 255);
                var rimBotDot = new Color32(156, 38, 38, 255);
                var rimBotHi  = new Color32(224, 74, 62, 255);
                var cutHi     = new Color32(255, 224, 214, 255);
                var cutMid    = new Color32(244, 108, 92, 255);

                var wTop = isAmber ? new Color32(68, 28, 12, 255) : new Color32(52, 14, 24, 255);
                var wMid = isAmber ? new Color32(102, 46, 18, 255) : new Color32(82, 22, 32, 255);
                var wCau = isAmber ? new Color32(148, 72, 24, 255) : new Color32(124, 34, 42, 255);
                var wBot = isAmber ? new Color32(38, 16, 8, 255) : new Color32(30, 8, 16, 255);
                var wSpc = isAmber ? new Color32(198, 152, 108, 255) : new Color32(174, 108, 118, 255);
                var wSpcHi = isAmber ? new Color32(240, 214, 178, 255) : new Color32(236, 196, 198, 255);

                for (int i = biteX0; i < coverX0; i++)
                {
                    int px = bx + i;
                    int rel = i - biteX0;
                    bool isCut = rel == 0 && biteX0 > 0;

                    // 上下の赤点線縁
                    if (rel == 0)
                    {
                        c.Put(px, by - 1, ScaleCol(rimTopHi, dark));
                        c.Put(px, by + bh, ScaleCol(rimBotHi, dark));
                    }
                    else if ((rel & 1) == 0)
                    {
                        c.Put(px, by - 1, ScaleCol(rimTopDot, dark));
                        c.Put(px, by + bh, ScaleCol(rimBotDot, dark));
                    }

                    // 管内 6 行: ガラス反射 (y=1) とコースティック (y=bh-2) の階調を保持しつつ暗ワイン化
                    c.Put(px, by, ScaleCol(isCut ? (isAmber ? Amber.ClearDk : Ruby.ClearDk) : wTop, dark));
                    if (isCut)
                    {
                        c.Put(px, by + 1, ScaleCol(cutHi, dark));
                        for (int dy = 2; dy < bh - 2; dy++) c.Put(px, by + dy, ScaleCol(cutMid, dark));
                        c.Put(px, by + bh - 2, ScaleCol(cutHi, dark));
                        c.Put(px, by + bh - 1, ScaleCol(isAmber ? Amber.RimDeep : Ruby.RimDeep, dark));
                    }
                    else
                    {
                        // y=1 ガラス反射を元の液体の明度から読み取って維持
                        bool brightRefl = false, softRefl = false;
                        if (px >= 0 && px < BattleCanvas.W && by + 1 >= 0 && by + 1 < BattleCanvas.H)
                        {
                            uint fb = c.FB[(by + 1) * BattleCanvas.W + px];
                            int gr = (int)((fb >> 8) & 255);
                            if (gr >= (int)(175 * dark)) brightRefl = true;
                            else if (gr >= (int)(90 * dark)) softRefl = true;
                        }
                        c.Put(px, by + 1, ScaleCol(brightRefl ? wSpcHi : (softRefl ? wSpc : wTop), dark));
                        c.Put(px, by + 2, ScaleCol(wTop, dark));
                        for (int dy = 3; dy < bh - 2; dy++) c.Put(px, by + dy, ScaleCol(wMid, dark));
                        c.Put(px, by + bh - 2, ScaleCol(rel <= 2 ? new Color32(204, 64, 58, 255) : wCau, dark));
                        c.Put(px, by + bh - 1, ScaleCol(wBot, dark));
                    }
                }
            }

            // 2) 守りで覆った帯 [coverX0 .. hpFillW - 1]: 上端シアン結晶枠 + 管内淡青透過グレーズ
            if (coverW > 0)
            {
                for (int i = coverX0; i < hpFillW; i++)
                {
                    int px = bx + i;
                    bool leftEdge = i == coverX0;
                    bool rightEdge = i == hpFillW - 1;

                    // 上端クリスタル縁 (by-1) & 下端シアン縁 (by+bh)
                    c.Put(px, by - 1, ScaleCol((leftEdge || rightEdge) ? CyanWhite : CyanIce, dark));
                    c.Put(px, by + bh, ScaleCol(CyanFrame, dark));

                    // 管内上反射 & 下深シアン
                    c.Put(px, by, ScaleCol(CyanFrame, dark));
                    c.Put(px, by + 1, ScaleCol(leftEdge ? CyanWhite : CyanIce, dark));
                    c.Put(px, by + bh - 1, ScaleCol(CyanDeep, dark));

                    // 管内中段: 既存ルビー/黄金液体の上から淡青グレーズを透過ブレンド
                    for (int dy = 2; dy < bh - 1; dy++)
                    {
                        if (leftEdge)
                            c.Put(px, by + dy, ScaleCol(dy == 2 ? CyanPale : CyanFrame, dark));
                        else
                            c.Put(px, by + dy, ScaleCol(CyanFrame, dark), 0.36f);
                    }
                }
            }
        }

        /// <summary>自機 HP 板内部の攻撃前回復見込み (役〈癒し〉・端子回復等) をエメラルド透過液体として [curFillW .. healFillW) へ描画する。</summary>
        public static void DrawPlayerHealPreview1x(BattleCanvas c, int bx, int by, int effW, int bh,
            int curFillW, int healFillW, float dark = 1f)
        {
            if (effW <= 0 || bh < 4 || healFillW <= curFillW) return;
            curFillW = Mathf.Clamp(curFillW, 0, effW);
            healFillW = Mathf.Clamp(healFillW, curFillW + 1, effW);

            var pal = Emerald;
            for (int i = curFillW; i < healFillW; i++)
            {
                int px = bx + i;
                bool rightTip = i == healFillW - 1;
                bool leftSeam = i == curFillW && curFillW > 0;

                c.Put(px, by - 1, ScaleCol(rightTip ? pal.SpecHi : pal.GlowIn, dark), 0.78f);
                c.Put(px, by + bh, ScaleCol(pal.BodyMid, dark), 0.78f);

                c.Put(px, by, ScaleCol(pal.ClearDk, dark), 0.82f);
                c.Put(px, by + 1, ScaleCol((rightTip || leftSeam) ? pal.SpecHi : pal.SpecSoft, dark), 0.85f);
                for (int dy = 2; dy < bh - 2; dy++)
                    c.Put(px, by + dy, ScaleCol(rightTip ? pal.Caustic : pal.BodyMid, dark), 0.80f);
                c.Put(px, by + bh - 2, ScaleCol(rightTip ? pal.SpecHi : pal.Caustic, dark), 0.86f);
                c.Put(px, by + bh - 1, ScaleCol(pal.RimDeep, dark), 0.82f);
            }
        }

        /// <summary>被弾帯と重なる回復バッファ領域 [curFillW .. healFillW) の上端に控えめなエメラルド目盛りを添え、回復後に削られる構造を視認させる。</summary>
        public static void DrawPlayerHealRim1x(BattleCanvas c, int bx, int by, int effW,
            int curFillW, int healFillW, float dark = 1f)
        {
            if (effW <= 0 || healFillW <= curFillW) return;
            curFillW = Mathf.Clamp(curFillW, 0, effW);
            healFillW = Mathf.Clamp(healFillW, curFillW + 1, effW);
            for (int i = curFillW; i < healFillW; i++)
            {
                bool edge = i == curFillW || i == healFillW - 1;
                c.Put(bx + i, by - 1, ScaleCol(edge ? Emerald.SpecHi : Emerald.GlowIn, dark));
            }
        }

        // =====================================================================
        //  2.6. Tier 2-1 共通液体ガラス管バー群 (1A 案B 休憩 / 1B 案C 航行物資 / 1C 案A 戦闘装填・充電・見込み)
        // =====================================================================

        private static void BlendKitPix(KitPix p, int x, int y, Color32 col, float a)
        {
            if (x < 0 || y < 0 || x >= p.w || y >= p.h) return;
            int idx = (p.h - 1 - y) * p.w + x;
            var d = p.px[idx];
            float inv = 1f - a;
            p.px[idx] = new Color32(
                (byte)(d.r * inv + col.r * a),
                (byte)(d.g * inv + col.g * a),
                (byte)(d.b * inv + col.b * a), 255);
        }

        private static void DrawMiniBrassCaps(KitPix p, int x0, int y0, int w, int h)
        {
            p.Rect(x0 - 3, y0 - 1, w + 6, h + 2, BrassEdge);
            p.Rect(x0, y0 - 2, w, 1, BrassEdge);
            p.Rect(x0, y0 + h + 1, w, 1, BrassEdge);
            p.Rect(x0, y0 - 1, w, 1, BrassMid);
            p.Rect(x0, y0 + h, w, 1, BrassDk);
            for (int dy = 0; dy < h; dy++)
            {
                var c = dy == 0 ? BrassHi : (dy == h - 1 ? BrassShadow : BrassMid);
                var inner = dy == 0 ? BrassHi : BrassDk;
                p.Set(x0 - 2, y0 + dy, c);
                p.Set(x0 - 1, y0 + dy, inner);
                p.Set(x0 + w, y0 + dy, inner);
                p.Set(x0 + w + 1, y0 + dy, c);
            }
        }

        /// <summary>Tier 2-1A 案B: 休憩画面の回復見込みバー (144×6) ＆ 回復演出拡大バー (212×9)。
        /// 広幅バーは非周期合成波＋不規則気泡でタイリングを排除し、現在 HP (ルビー/ラストスタンド金) ＋薄桃ゴースト到達予告＋白金到達線を描く。</summary>
        public static void DrawRestLiquidBar1x(KitPix p, int x0, int y0, int w, int h,
            float curRatio, float targetRatio, bool isAmber, float time, bool brassCaps, bool pulseSurge)
        {
            if (w <= 2 || h <= 2) return;
            curRatio = Mathf.Clamp01(curRatio);
            targetRatio = Mathf.Clamp01(targetRatio);
            if (brassCaps) DrawMiniBrassCaps(p, x0, y0, w, h);
            else p.Rect(x0 - 1, y0 - 1, w + 2, h + 2, BrassEdge);

            var mainPal = isAmber ? Amber : Ruby;
            // 1) 空ガラス管 + 回復先ゴースト (targetRatio > curRatio の時だけ薄桃透過で下敷き描画)
            DrawSmall1xCore((px, py, col) => p.Set(px, py, col), x0, y0, w, h, 0f, mainPal, time, 0f, null, 0, organicWide: true);
            if (targetRatio > curRatio + 0.002f)
            {
                float ghostAlpha = pulseSurge ? (0.56f + 0.14f * Mathf.Sin(time * 9f)) : 0.56f;
                int startX = Mathf.Clamp(Mathf.RoundToInt(w * curRatio) - 1, 0, w);
                DrawSmall1xCore((px, py, col) =>
                {
                    if (px >= x0 + startX) BlendKitPix(p, px, py, col, ghostAlpha);
                }, x0, y0, w, h, targetRatio, RoseGhost, time * 0.85f, 0f, null, 0, organicWide: true);
            }

            // 2) 現在 HP 本体 (有機揺らぎ液体 + 拡大バー時はランダム気泡込み)
            if (curRatio > 0.001f)
            {
                int curLim = Mathf.Clamp(Mathf.RoundToInt(w * curRatio), 0, w);
                DrawSmall1xCore((px, py, col) =>
                {
                    if (px <= x0 + curLim + 1) p.Set(px, py, col);
                }, x0, y0, w, h, curRatio, mainPal, time, 0f, null, 0, organicWide: true);
            }

            // 3) 回復見込み境界シマー＆到達目標 1px 白金マーカー
            if (targetRatio > curRatio + 0.002f)
            {
                int bx = Mathf.Clamp(Mathf.RoundToInt(w * curRatio), 1, w - 2);
                int tx = Mathf.Clamp(Mathf.RoundToInt(w * targetRatio) - 1, 1, w - 1);
                var shimmer = new Color32(255, 236, 224, 255);
                var tipHi = new Color32(255, 246, 228, 255);
                var tipMid = new Color32(246, 198, 178, 255);
                for (int y = 1; y < h - 1; y++)
                {
                    if (curRatio > 0.001f) BlendKitPix(p, x0 + bx, y0 + y, shimmer, 0.65f);
                    p.Set(x0 + tx, y0 + y, (y == 1 || y == h - 2) ? tipHi : tipMid);
                }
            }
        }

        /// <summary>航行 HUD 物資バー (77×6・HP バー同高)。分断線なしの連続透過蜂蜜茶液体ガラス管 + 外枠ベゼルのみの 1/cap 刻印目盛り + 消費予告暗透過。</summary>
        public static void DrawSupplyLiquidBar1x(KitPix p, int x0, int y0, int w, int h,
            float ratio, int cap, float spendFrac, bool blinkOn, float time,
            float slosh = 0f, int extraBubbles = 0)
        {
            if (w <= 2 || h <= 2) return;
            ratio = Mathf.Clamp01(ratio);
            p.Rect(x0 - 1, y0 - 1, w + 2, h + 2, BrassEdge);
            DrawSmall1xCore((px, py, col) => p.Set(px, py, col), x0, y0, w, h, ratio, HoneyOchre, time, slosh, null, 0, organicWide: true, extraBubbles: extraBubbles);

            // 消費予告 (-N: 戦闘 HP の bite と同じ暗透過切り抜き + 左端明線)
            int endX = ratio > 0.001f ? Mathf.Clamp(Mathf.RoundToInt(w * ratio), 1, w) : 0;
            if (spendFrac > 0f && endX > 1)
            {
                int sw = Mathf.Min(endX, Mathf.Max(3, Mathf.RoundToInt(w * spendFrac)));
                int sx0 = Mathf.Max(0, endX - sw);
                var cutCol = blinkOn ? new Color32(255, 246, 212, 255) : new Color32(236, 184, 96, 255);
                var rimRed = blinkOn ? new Color32(220, 62, 50, 255) : new Color32(140, 26, 22, 255);
                var dimBody = new Color32(44, 14, 14, 255);
                for (int y = 0; y < h; y++)
                    for (int x = sx0; x < endX; x++)
                    {
                        if (x == sx0) BlendKitPix(p, x0 + x, y0 + y, cutCol, 0.78f);
                        else if (y == 0 || y == h - 1) BlendKitPix(p, x0 + x, y0 + y, rimRed, 0.76f);
                        else BlendKitPix(p, x0 + x, y0 + y, dimBody, blinkOn ? 0.56f : 0.70f);
                    }
            }

            // 1/cap 刻印目盛り: 液体を分断せず外枠上下ベゼル (y0-1, y0+h) にのみ 1px 真鍮刻みを打つ (v2 確定)
            int divs = cap > 1 ? cap : 10;
            if (divs > 16) divs = Mathf.Max(2, divs / 2);
            var tickTop = new Color32(118, 92, 54, 255);
            var tickMid = new Color32(178, 142, 82, 255);
            var tickBot = new Color32( 70, 54, 34, 255);
            for (int k = 1; k < divs; k++)
            {
                int dx = Mathf.RoundToInt(w * k / (float)divs);
                if (dx <= 0 || dx >= w - 1) continue;
                bool mid = k * 2 == divs;
                p.Set(x0 + dx, y0 - 1, mid ? tickMid : tickTop);
                p.Set(x0 + dx, y0 + h, mid ? tickTop : tickBot);
            }
        }

        /// <summary>Tier 2-1C 案A: 戦闘 HUD＆援護オーバーレイ共通の援護【装填】ミニ液体ガラス管 (24×6・外縁込み 26×8)。</summary>
        public static void DrawSupportAmmoLiquid1x(BattleCanvas c, int gx, int gy, int innerW, int innerH,
            int ammo, int ammoAfter, int cap, bool flashWhite, float tSec, float dark = 1f)
        {
            if (innerW <= 2 || innerH <= 2) return;
            // 外周 1px 黒縁 (gx..gx+innerW+1, gy..gy+innerH+1)
            c.Rect(gx, gy, innerW + 2, innerH + 2, ScaleCol(BrassEdge, dark));
            int tx = gx + 1, ty = gy + 1;
            float curR = cap > 0 ? Mathf.Clamp01(ammo / (float)cap) : 0f;
            float aftR = cap > 0 ? Mathf.Clamp01(ammoAfter / (float)cap) : 0f;
            float baseR = Mathf.Min(curR, aftR);
            var mainPal = ammo >= cap && cap > 0 ? Amber : SupportCyan;

            // 1) 空ガラス管
            DrawSmall1xCore((px, py, col) => c.Put(px, py, ScaleCol(col, dark)), tx, ty, innerW, innerH, 0f, mainPal, tSec, 0f, null, 0, organicWide: false);

            // 2) 増加見込み (エメラルド透過液体を下敷き)
            if (aftR > curR + 0.002f)
            {
                DrawSmall1xCore((px, py, col) => c.Put(px, py, ScaleCol(col, dark)), tx, ty, innerW, innerH, aftR, Emerald, tSec, 0f, null, 0, organicWide: false);
            }

            // 3) 現在装填量本体 (または消費後の残り)
            if (curR > 0.001f)
            {
                int drawLim = Mathf.Clamp(Mathf.RoundToInt(innerW * (aftR < curR ? curR : baseR)), 1, innerW);
                DrawSmall1xCore((px, py, col) =>
                {
                    if (px < tx + drawLim) c.Put(px, py, ScaleCol(flashWhite ? new Color32(255, 252, 236, 255) : col, dark));
                }, tx, ty, innerW, innerH, aftR < curR ? curR : baseR, mainPal, tSec, 0f, null, 0, organicWide: false);
            }

            // 4) 消費見込み (curR > aftR: 赤暗透過カット)
            if (curR > aftR + 0.002f)
            {
                int x0 = Mathf.Clamp(Mathf.RoundToInt(innerW * aftR), 0, innerW - 1);
                int x1 = Mathf.Clamp(Mathf.RoundToInt(innerW * curR), x0 + 1, innerW);
                for (int y = 0; y < innerH; y++)
                    for (int x = x0; x < x1; x++)
                    {
                        var col = (x == x0) ? new Color32(255, 210, 196, 255) : (y == 0 || y == innerH - 1) ? new Color32(180, 42, 40, 255) : new Color32(148, 36, 38, 255);
                        c.Put(tx + x, ty + y, ScaleCol(col, dark), x == x0 ? 0.85f : 0.65f);
                    }
            }

            // 5) 拡張上限 (〈攻城の巨砲〉 cap > 12) の中央真鍮目盛り
            if (cap > CombatSystem.SupportCore.DefaultCap)
            {
                c.Put(tx + innerW / 2, gy, ScaleCol(BrassHi, dark));
                c.Put(tx + innerW / 2, gy + innerH + 1, ScaleCol(BrassHi, dark));
            }
        }

        /// <summary>Tier 2-1C 案A: 充電板の 10 室区切り金プラズマ液体ガラス管 (42×11) + 枠付き 3 周ドット (x0+43..47)。</summary>
        public static void DrawChargeCells1x(BattleCanvas c, int x0, int y0, int charge, float tSec, float dark = 1f)
        {
            // 外枠 42×11 (黒縁) + 内部 40×9 (暗ガラス)
            c.Rect(x0, y0, 42, 11, ScaleCol(BrassEdge, dark));
            var glassBg = ScaleCol(new Color32(12, 14, 20, 255), dark);
            var divCol  = ScaleCol(new Color32(16, 12, 14, 255), dark);
            var offSpec = ScaleCol(new Color32(42, 46, 58, 255), dark);
            c.Rect(x0 + 1, y0 + 1, 40, 9, glassBg);

            float pulse = 0.5f + 0.5f * Mathf.Sin(tSec * 4.2f);
            for (int i = 0; i < 10; i++)
            {
                int lx = x0 + 1 + i * 4;
                int lv = (charge > i ? 1 : 0) + (charge > 10 + i ? 1 : 0) + (charge > 20 + i ? 1 : 0);
                if (lv == 0)
                {
                    c.Put(lx + 1, y0 + 2, offSpec);
                }
                else if (lv == 1)
                {
                    c.Rect(lx, y0 + 1, 3, 9, ScaleCol(new Color32(118, 62, 14, 255), dark));
                    c.Rect(lx, y0 + 3, 3, 5, ScaleCol(new Color32(196, 128, 32, 255), dark));
                    c.Rect(lx + 1, y0 + 6, 2, 2, ScaleCol(new Color32(248, 202, 84, 255), dark));
                    c.Put(lx + 1, y0 + 2, ScaleCol(new Color32(244, 212, 148, 255), dark));
                }
                else if (lv == 2)
                {
                    c.Rect(lx, y0 + 1, 3, 9, ScaleCol(new Color32(186, 112, 22, 255), dark));
                    c.Rect(lx, y0 + 3, 3, 5, ScaleCol(new Color32(248, 198, 72, 255), dark));
                    c.Rect(lx + 1, y0 + 5, 2, 3, ScaleCol(new Color32(255, 246, 186, 255), dark));
                    c.Put(lx + 1, y0 + 2, ScaleCol(new Color32(255, 255, 244, 255), dark));
                }
                else
                {
                    // 3 周満充電: 白金プラズマ発光
                    byte gHi = (byte)(242 + Mathf.RoundToInt(13f * pulse));
                    c.Rect(lx, y0 + 1, 3, 9, ScaleCol(new Color32(226, 168, 56, 255), dark));
                    c.Rect(lx, y0 + 2, 3, 7, ScaleCol(new Color32(255, gHi, 184, 255), dark));
                    c.Rect(lx + 1, y0 + 3, 1, 5, ScaleCol(new Color32(255, 255, 255, 255), dark));
                }
                if (i < 9) c.Rect(lx + 3, y0 + 1, 1, 9, divCol);
            }

            // 右端 3 周ドット (枠付き 5×3 ×3)
            int laps = Mathf.Min(3, (charge + 9) / 10);
            int px0 = x0 + 43;
            for (int t = 0; t < 3; t++)
            {
                int py = y0 + t * 4;
                c.Rect(px0, py, 5, 3, ScaleCol(BrassEdge, dark));
                var pipCol = t < laps
                    ? new Color32(250, 222, 120, 255)
                    : new Color32(44, 38, 34, 255);
                c.Rect(px0 + 1, py + 1, 3, 1, ScaleCol(pipCol, dark));
            }
        }

        /// <summary>Tier 2-1C 案A: 右列見込み行の 3×10 埋め込みガラスカプセルインジケータ (外縁込み 5×12)。</summary>
        public static void DrawForecastCapsule1x(BattleCanvas c, int x, int y, bool on, float tSec, float dark = 1f)
        {
            c.Rect(x, y, 5, 12, ScaleCol(BrassEdge, dark));
            if (on)
            {
                bool spark = ((int)(tSec * 6f) & 1) == 0;
                c.Rect(x + 1, y + 1, 3, 10, ScaleCol(new Color32(178, 102, 24, 255), dark));
                c.Rect(x + 2, y + 2, 1, 8, ScaleCol(new Color32(255, 224, 104, 255), dark));
                c.Put(x + 2, y + 2, ScaleCol(spark ? new Color32(255, 255, 242, 255) : new Color32(255, 242, 188, 255), dark));
                c.Put(x + 1, y + 9, ScaleCol(new Color32(118, 56, 12, 255), dark));
                c.Put(x + 3, y + 9, ScaleCol(new Color32(118, 56, 12, 255), dark));
            }
            else
            {
                c.Rect(x + 1, y + 1, 3, 10, ScaleCol(new Color32(24, 18, 16, 255), dark));
                c.Put(x + 2, y + 2, ScaleCol(new Color32(62, 54, 48, 255), dark));
                c.Put(x + 2, y + 9, ScaleCol(new Color32(36, 30, 28, 255), dark));
            }
        }

        /// <summary>暗転拡大 HP バー (256×36・K5b 2×2 dot 枠 + v15 透明感ルビー/黄金液体 + 残滴 + 任意で半分切断)。</summary>
        public static void DrawEnlarged2x(BattleCanvas c, int ox, int oy, float hp, float maxHp,
            bool isAmber, ref SloshState st, float flash = 0f, bool severedLeftOnly = false, bool showMidTick = false,
            string labelHp = null, string labelMax = null, int labelOx = -1)
        {
            ox = (ox / 2) * 2;
            oy = (oy / 2) * 2;
            int textOx = labelOx >= 0 ? (labelOx / 2) * 2 : ox;
            var pal = isAmber ? Amber : Ruby;
            float ratio = Mathf.Clamp01(hp / Mathf.Max(1f, maxHp));
            int tw = severedLeftOnly ? (TroughMid - TroughX0) : (TroughX1 - TroughX0);
            int th = TroughY1 - TroughY0;

            DrawTranslucentLiquid2x2(c, ox + TroughX0, oy + TroughY0, tw, th, ratio, pal, st.time, st.slosh, flash, st.droplets, st.dropCount);

            if (!severedLeftOnly && showMidTick)
            {
                var tickCol = new Col(255, 232, 160);
                c.Rect(ox + TroughMid - 2, oy + TroughY0, 2, 4, tickCol);
                c.Rect(ox + TroughMid - 2, oy + TroughY1 - 4, 2, 4, tickCol);
            }

            DrawK5b2xFrame(c, ox, oy, EnlargedW, EnlargedH, new Color32(214, 180, 114, 255), flash, severedLeftOnly ? TroughMid : -1);

            // HP ラベル (バー中央上・1×1 dot フォント。バー揺れ中でも文字は固定して LCD 残像ブレを防ぐ)
            string hTxt = labelHp ?? Mathf.RoundToInt(hp).ToString();
            string mTxt = labelMax ?? (" / " + Mathf.RoundToInt(maxHp));
            const string prefix = "HP  ";
            int totalW = Game2DJpFont.Width(prefix) + Game2DJpFont.Width(hTxt) + Game2DJpFont.Width(mTxt);
            int centerX = severedLeftOnly ? (textOx + TroughX0 + tw / 2) : (textOx + EnlargedW / 2);
            int tx = centerX - totalW / 2;
            int ty = oy - 16;
            DrawCanvasText(c, prefix, tx, ty, new Color32(150, 140, 128, 255));
            tx += Game2DJpFont.Width(prefix);
            var hCol = hp > 0.01f ? (severedLeftOnly ? new Color32(255, 232, 160, 255) : new Color32(246, 240, 224, 255)) : new Color32(228, 88, 64, 255);
            DrawCanvasText(c, hTxt, tx, ty, hCol);
            tx += Game2DJpFont.Width(hTxt);
            DrawCanvasText(c, mTxt, tx, ty, severedLeftOnly ? new Color32(248, 140, 110, 255) : new Color32(150, 140, 128, 255));
        }

        /// <summary>K5b 2×2 dot 枠を BattleCanvas へ描画する (clipWidth > 0 で左半分のみ切り出し)。</summary>
        public static void DrawK5b2xFrame(BattleCanvas c, int ox, int oy, int w, int h, Color32 col, float flash = 0f, int clipWidth = -1)
        {
            var mask = Game2DKit.K5bMask2x;
            int maxI = clipWidth > 0 ? Mathf.Min(w, clipWidth) : w;
            Col cc = flash > 0.01f
                ? new Col(Mathf.Min(255f, col.r + 255f * flash), Mathf.Min(255f, col.g + 255f * flash), Mathf.Min(255f, col.b + 255f * flash))
                : new Col(col.r, col.g, col.b);
            if (mask == null)
            {
                c.Rect(ox, oy, maxI, 2, cc); c.Rect(ox, oy + h - 2, maxI, 2, cc);
                c.Rect(ox, oy, 2, h, cc); if (clipWidth <= 0) c.Rect(ox + w - 2, oy, 2, h, cc);
                return;
            }
            for (int j = 0; j < h; j += 2)
                for (int i = 0; i < maxI; i += 2)
                    if (Game2DKit.SampleK5b(mask, 48, 10, w, h, i, j))
                        c.Rect(ox + i, oy + j, 2, 2, cc);
        }

        private static void DrawTranslucentLiquid2x2(BattleCanvas c, int tx0, int ty0, int tw, int th, float ratio,
            in Palette pal, float tSec, float slosh, float flash, Droplet[] droplets, int dropCount)
        {
            int cw = tw / 2, ch = th / 2;
            if (cw <= 0 || ch <= 0) return;

            var bgTop = new Color32((byte)Mathf.Max(0, pal.GlassBg.r - 5), (byte)Mathf.Max(0, pal.GlassBg.g - 3), (byte)Mathf.Max(0, pal.GlassBg.b - 4), 255);
            for (int y = 0; y < ch; y++)
                for (int x = 0; x < cw; x++)
                {
                    Color32 cell = y == 0 ? bgTop : pal.GlassBg;
                    if (y == 1 && x >= 2 && x < cw - 2)
                    {
                        int m = x % 22;
                        if (m != 0 && m != 1 && m != 2 && m != 13 && m != 14) cell = pal.GlassHi;
                    }
                    else if (y == ch - 2 && x >= 2 && x < cw - 2)
                    {
                        int m = x % 26;
                        if (m != 0 && m != 1 && m != 2 && m != 3 && m != 15 && m != 16) cell = pal.GlassLo;
                    }
                    PutCell2x(c, tx0 + x * 2, ty0 + y * 2, cell, flash);
                }

            if (ratio > 0.001f)
            {
                float fillF = Mathf.Max(3f, cw * Mathf.Min(1f, ratio));
                float cy = (ch - 1) * 0.5f, ry = ch * 0.5f;
                bool isFull = ratio >= 0.992f;
                float rxTip = isFull ? 0f : Mathf.Min(fillF * 0.50f, Mathf.Max(2.6f, 4.0f + slosh * 1.3f));
                float idleSwell = Mathf.Sin(tSec * 2.4f) * 0.30f;

                for (int y = 0; y < ch; y++)
                {
                    float yn = (y - cy) / ry;
                    int exI;
                    if (isFull) exI = cw;
                    else
                    {
                        float ynG = Mathf.Clamp(yn - 0.14f, -0.98f, 0.98f);
                        float dome = Mathf.Sqrt(Mathf.Max(0f, 1f - ynG * ynG));
                        float waveY = Mathf.Sin(tSec * 3.0f - y * 0.36f) * (0.20f + 0.52f * Mathf.Abs(slosh));
                        float tiltY = (yn * 0.45f) - yn * slosh * 1.45f;
                        exI = Mathf.Clamp(Mathf.RoundToInt((fillF - rxTip * 0.62f) + rxTip * dome + idleSwell + waveY + tiltY), 0, cw);
                    }
                    if (exI <= 0) continue;
                    int sxI = (y == 0 || y == ch - 1) && fillF >= 4f ? 1 : 0;

                    for (int x = sxI; x < exI; x++)
                    {
                        int distL = x - sxI, distR = (exI - 1) - x;
                        float cWave = Mathf.Sin(x * 0.11f - tSec * 1.9f) * 0.65f + Mathf.Sin(x * 0.21f + tSec * 1.2f + 0.8f) * 0.35f;
                        float gWave = Mathf.Sin(x * 0.10f - tSec * 2.1f);
                        Color32 col;

                        if (y == 0)
                            col = (distL <= 1 || distR <= 1) ? pal.RimDeep : pal.ClearDk;
                        else if (y == ch - 1)
                            col = pal.RimDeep;
                        else if (distL == 0)
                            col = (y <= 1 || y >= ch - 2) ? pal.RimDeep : pal.ClearDk;
                        else if (distL == 1 && (y == 1 || y == ch - 2))
                            col = pal.ClearDk;
                        else if (!isFull && distR == 0)
                            col = (y <= 1 || y >= ch - 2) ? pal.ClearDk : (y <= 4 ? pal.BodyMid : pal.GlowIn);
                        else if (y == 1)
                        {
                            if (distL >= 2 && distR >= 2)
                                col = gWave > 0.35f ? pal.SpecHi : (gWave > -0.35f ? pal.SpecSoft : pal.ClearDk);
                            else if (distL >= 2 && distR == 1 && !isFull)
                                col = gWave > -0.2f ? pal.SpecSoft : pal.ClearDk;
                            else
                                col = pal.ClearDk;
                        }
                        else if (y == 2)
                            col = (distL <= 1 || cWave <= 0.55f) ? pal.ClearDk : pal.BodyMid;
                        else if (y == 3)
                            col = (distL >= 2 && cWave > -0.45f) ? pal.BodyMid : pal.ClearDk;
                        else if (y == 4)
                            col = (distL >= 2 && cWave > 0.25f) ? pal.GlowIn : pal.BodyMid;
                        else if (y == 5 || y == 6)
                        {
                            if (distL <= 1) col = pal.BodyMid;
                            else if (y == 6 && cWave > 0.18f && distR >= 2) col = pal.Caustic;
                            else col = pal.GlowIn;
                        }
                        else if (y == 7)
                        {
                            if (distL <= 1) col = pal.ClearDk;
                            else if (distR >= 1 && cWave > -0.30f) col = pal.Caustic;
                            else col = pal.GlowIn;
                        }
                        else
                        {
                            if (distL <= 1) col = pal.RimDeep;
                            else if (cWave > 0.15f && distR >= 2) col = pal.GlowIn;
                            else col = pal.BodyMid;
                        }

                        PutCell2x(c, tx0 + x * 2, ty0 + y * 2, col, flash);
                    }
                }

                // 気泡 (上部の深い透明帯を昇る小さな白点)
                int maxBx = Mathf.Max(3, (int)(fillF - rxTip * 0.65f) - 1);
                for (int i = 0; i < Bubbles.Length; i++)
                {
                    var b = Bubbles[i];
                    float bxBase = (((b.ux + tSec * 0.022f) % 0.90f) + 0.05f) * cw;
                    if (bxBase < 3f || bxBase >= maxBx) continue;
                    float bu = (tSec * b.sp + b.ph) % 1f;
                    int by = Mathf.RoundToInt((ch - 2.6f) - bu * (ch - 4.4f));
                    int bx = Mathf.RoundToInt(bxBase + Mathf.Sin(tSec * 2.1f + b.ph * 9f) * b.amp);
                    if (by >= 2 && by <= ch - 3 && bx >= 2 && bx < maxBx)
                        PutCell2x(c, tx0 + bx * 2, ty0 + by * 2, by <= 4 ? pal.Bubble : pal.SpecSoft, flash);
                }
            }

            if (droplets != null && dropCount > 0)
            {
                for (int i = 0; i < dropCount; i++)
                {
                    var d = droplets[i];
                    int ix = Mathf.RoundToInt(d.x), iy = Mathf.RoundToInt(d.y);
                    if (ix >= 1 && ix < cw - 1 && iy >= 1 && iy < ch - 1 && d.life > 0f && d.life < 1f)
                    {
                        var dc = d.life < 0.42f ? pal.GlowIn : (d.life < 0.75f ? pal.BodyMid : pal.ClearDk);
                        PutCell2x(c, tx0 + ix * 2, ty0 + iy * 2, dc, flash);
                    }
                }
            }
        }

        /// <summary>暗転拡大 HP バー (2×2 dot) のラストスタンド切断端の常時発光 + 連続 2×2 小粒子。</summary>
        public static void DrawCutSeam2x(BattleCanvas c, int seamX, int oy, float tLocal, int fi)
        {
            int sx2 = Mathf.RoundToInt(seamX * 0.5f);
            int cy2 = Mathf.RoundToInt((oy + EnlargedH * 0.5f) * 0.5f);
            float pulse = 0.5f + 0.5f * Mathf.Sin(tLocal * 14f);

            float r2Max = 6.5f + 1.2f * pulse;
            for (int dy = -8; dy <= 8; dy++)
                for (int dx = -8; dx <= 8; dx++)
                {
                    float dist = Mathf.Sqrt(dx * dx * 1.3225f + dy * dy * 0.5184f);
                    if (dist >= r2Max) continue;
                    float lv = Mathf.Pow(1f - dist / r2Max, 1.8f) * (0.48f + 0.16f * pulse);
                    Put2xBayer(c, sx2 + dx, cy2 + dy, dist > 3.5f ? GoldRamp[1] : GoldRamp[2], lv);
                }

            int y20 = (oy + 2) / 2, y21 = (oy + EnlargedH - 2) / 2;
            for (int y2 = y20; y2 < y21; y2++)
            {
                Put2xBayer(c, sx2 - 1, y2, GoldRamp[2], 0.52f + 0.18f * pulse);
                Put2xBayer(c, sx2 + 1, y2, GoldRamp[2], 0.52f + 0.18f * pulse);
                var core = ((y2 + fi / 3) % 4 != 0) ? GoldRamp[5] : GoldRamp[4];
                Put2xBayer(c, sx2, y2, core, 1f);
            }
            Put2xBayer(c, sx2, y20, GoldRamp[5], 1f);
            Put2xBayer(c, sx2, y21 - 1, GoldRamp[5], 1f);
        }

        public static void DrawCutSeamParticles2x(BattleCanvas c, int seamX, int oy, float tLocal)
        {
            for (int i = 0; i < SeamEmitters2x.Length; i++)
            {
                var e = SeamEmitters2x[i];
                float u = ((tLocal + e.phase) % e.period) / e.period;
                float age = u * e.period;
                float px = seamX + e.vx * age + Mathf.Sin(age * 9f + i) * 2f;
                float py = (oy + e.yRel) + e.vy * age + e.driftUp * age * age;
                int x2 = Mathf.RoundToInt(px * 0.5f), y2 = Mathf.RoundToInt(py * 0.5f);
                Color32 col; float a;
                if (u < 0.22f) { col = e.bright ? GoldRamp[5] : GoldRamp[4]; a = 1f; }
                else if (u < 0.54f) { col = e.bright ? GoldRamp[4] : GoldRamp[3]; a = 0.95f; }
                else if (u < 0.80f) { col = GoldRamp[2]; a = 0.72f; }
                else { col = GoldRamp[1]; a = 0.40f; }
                Put2xBayer(c, x2, y2, col, a);
            }
        }

        private static void Put2xBayer(BattleCanvas c, int x2, int y2, Color32 col, float alpha)
        {
            if (x2 < 0 || x2 >= BattleCanvas.W / 2 || y2 < 0 || y2 >= BattleCanvas.H / 2) return;
            if (alpha < 0.99f)
            {
                float th = (BattleCanvas.Bayer[(y2 & 3) * 4 + (x2 & 3)] + 0.5f) / 16f;
                if (alpha < th) return;
            }
            c.Rect(x2 * 2, y2 * 2, 2, 2, new Col(col.r, col.g, col.b));
        }

        private static void PutCell2x(BattleCanvas c, int px, int py, Color32 col, float flash)
        {
            Col cc = flash > 0.05f
                ? new Col(Mathf.Min(255f, col.r + 255f * flash * 0.52f), Mathf.Min(255f, col.g + 255f * flash * 0.52f), Mathf.Min(255f, col.b + 255f * flash * 0.52f))
                : new Col(col.r, col.g, col.b);
            c.Rect(px, py, 2, 2, cc);
        }

        private static Col ScaleCol(Color32 col, float dark)
            => dark >= 0.999f ? new Col(col.r, col.g, col.b) : new Col(col.r * dark, col.g * dark, col.b * dark);

        private static void DrawCanvasText(BattleCanvas c, string s, int x, int y, Color32 col)
        {
            if (string.IsNullOrEmpty(s)) return;
            var edge = new Col(10, 8, 10);
            Game2DJpFont.Draw((px, py) => c.Rect(px - 1, py - 1, 3, 3, edge), s, x, y);
            var cc = new Col(col.r, col.g, col.b);
            Game2DJpFont.Draw((px, py) => c.Put(px, py, cc), s, x, y);
        }
    }
}
