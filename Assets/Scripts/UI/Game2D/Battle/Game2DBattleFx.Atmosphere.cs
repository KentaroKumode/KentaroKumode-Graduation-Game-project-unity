using System;
using UnityEngine;

namespace UI.Game2D.Battle
{
    /// <summary>
    /// 戦闘画面のリアルタイム大気層 (480×270 ネイティブ 1×1、毎フレーム GC 確保 0B)。
    /// <para>階層ごとの光柱 (ゴッドレイ)／漂う地霧／背面＆前面 1×1 浮遊粒子／敵への 1px 指向性リムライト・反対側シャドウラップ・接地 AO を描画する。</para>
    /// <para>描画位置は <see cref="Game2DBattleFx.Frame"/> 内の背景〜敵の直後かつ <c>lcd.Draw*</c> (HUD) より必ず前。</para>
    /// </summary>
    public partial class Game2DBattleFx
    {
        private enum AtmoKind : byte
        {
            None = 0,
            Floor0,      // 古い倉庫 (天井隙間からの暖色光柱)
            Floor1,      // 第1層 洞窟 (左上からの斜光)
            Floor3,      // 第2層 毒沼 (苔の天蓋光＋濃い低層霧)
            Floor5,      // 第3層 氷窟 (冷青の斜光＋薄い靄)
            Floor6,      // 第4層 廃聖堂 (高窓の細光柱＋塵)
            Floor7,      // 第5層 虚空の門 (中央門の冷光輪＋無重力粒)
            Boss1,       // トレジャーゴブリン (右上→左下の日差し)
            Boss2,       // ゴブリン王 (燻った松明光＋煤)
            Boss3,       // 毒沼の主 (中央の毒霧＋胞子)
            Boss4,       // 鏡の双子 (完全対称の月光アーチ)
            Boss5,       // 審判官 (中央直下の法廷光柱)
            Chevalier,   // シュヴァリエ (曇天戦場の横風砂塵)
            King,        // 灰燼の王 (下端からの熾火照り返し＋上昇火の粉)
            Vesca,       // 遺物学者 (傾いた裂け目の淡い呼吸＋停止水滴)
            VescaFinal,  // ヴェスカ・天与 (淡紫の放射光脈動＋飛散粒子)
        }

        private struct AtmoRay
        {
            public float xTop, xBot, halfTop, halfBot, yEnd, alpha, phase;
            public AtmoRay(float xt, float xb, float ht, float hb, float ye, float a, float ph)
            { xTop = xt; xBot = xb; halfTop = ht; halfBot = hb; yEnd = ye; alpha = a; phase = ph; }
        }

        private struct AtmoPreset
        {
            public AtmoRay[] rays;
            public byte rayR, rayG, rayB;
            public bool hasRadialGlow;
            public float glowCx, glowCy, glowRx, glowRy, glowAlpha;
            public byte glowR, glowG, glowB;
            public bool hasRiftGlow;
            public bool hasUnderGlow;
            public float mistTopBack, mistAlphaBack, mistAlphaFront, mistSpeed;
            public byte mistR, mistG, mistB;
            public int backParts, frontParts;
            public float partVx, partVy, partSpeedVar, partSway;
            public byte partMode; // 0=drift, 1=rise_ember, 2=frozen_drop, 3=radial_p4
            public byte p1R, p1G, p1B, p2R, p2G, p2B;
            public float lightDx, lightDy; // 敵へ向かう光の「光源方向」単位ベクトル (例: 左上 = -0.7, -0.7)
            public bool backlit;           // 全周に薄く光が回る逆光 (鏡・門・ヴェスカ)
            public bool bottomLit;         // 下端から照らされる (灰燼の王)
            public byte rimR, rimG, rimB;
            public float rimAlpha;
            public byte shR, shG, shB;
            public float wrapAlpha, footAoAlpha;
            public bool hasFloorShadow;
        }

        private float _atmoT;
        private uint[] _dyingBgBuf;
        private static AtmoPreset[] _atmoPresets;
        private static float[] _atmoSin;

        private static AtmoKind ResolveAtmoKind(string bgName)
        {
            if (string.IsNullOrEmpty(bgName)) return AtmoKind.None;
            switch (bgName)
            {
                case "bg_floor0": return AtmoKind.Floor0;
                case "bg_floor1": return AtmoKind.Floor1;
                case "bg_floor3": return AtmoKind.Floor3;
                case "bg_floor5": return AtmoKind.Floor5;
                case "bg_floor6": return AtmoKind.Floor6;
                case "bg_floor7": return AtmoKind.Floor7;
                case BattleBackdrops.BossLayer1: return AtmoKind.Boss1;
                case BattleBackdrops.BossLayer2: return AtmoKind.Boss2;
                case BattleBackdrops.BossLayer3: return AtmoKind.Boss3;
                case BattleBackdrops.BossLayer4: return AtmoKind.Boss4;
                case BattleBackdrops.BossLayer5: return AtmoKind.Boss5;
                case BattleBackdrops.Chevalier:  return AtmoKind.Chevalier;
                case BattleBackdrops.King:       return AtmoKind.King;
                case BattleBackdrops.Vesca:      return AtmoKind.Vesca;
                case BattleBackdrops.VescaFinal: return AtmoKind.VescaFinal;
                default: return AtmoKind.None;
            }
        }

        private static void EnsureAtmoPresets()
        {
            if (_atmoPresets != null) return;
            _atmoSin = new float[256];
            for (int i = 0; i < 256; i++) _atmoSin[i] = Mathf.Sin(i * (Mathf.PI * 2f / 256f));
            var a = new AtmoPreset[(int)AtmoKind.VescaFinal + 1];

            a[(int)AtmoKind.Floor0] = new AtmoPreset
            {
                rays = new[] {
                    new AtmoRay(132, 92, 10, 26, 206, 0.16f, 0.0f),
                    new AtmoRay(334, 384, 10, 28, 204, 0.16f, 1.7f),
                    new AtmoRay(36, 76, 8, 20, 180, 0.10f, 3.1f),
                },
                rayR = 242, rayG = 223, rayB = 164,
                mistTopBack = 212, mistAlphaBack = 0.08f, mistAlphaFront = 0.0f, mistSpeed = 4f,
                mistR = 214, mistG = 167, mistB = 123,
                backParts = 20, frontParts = 10, partVx = 3.2f, partVy = 1.6f, partSpeedVar = 0.55f, partSway = 5f,
                p1R = 242, p1G = 223, p1B = 164, p2R = 214, p2G = 167, p2B = 123,
                lightDx = 0.0f, lightDy = -1.0f, rimR = 246, rimG = 228, rimB = 176, rimAlpha = 0.34f,
                shR = 32, shG = 38, shB = 48, wrapAlpha = 0.20f, footAoAlpha = 0.24f, hasFloorShadow = true,
            };
            a[(int)AtmoKind.Floor1] = new AtmoPreset
            {
                rays = new[] {
                    new AtmoRay(162, 264, 24, 58, 234, 0.19f, 0.4f),
                    new AtmoRay(392, 434, 18, 36, 214, 0.11f, 2.2f),
                },
                rayR = 240, rayG = 242, rayB = 164,
                mistTopBack = 206, mistAlphaBack = 0.11f, mistAlphaFront = 0.04f, mistSpeed = 5f,
                mistR = 214, mistG = 191, mistB = 123,
                backParts = 22, frontParts = 10, partVx = 4.0f, partVy = 2.0f, partSpeedVar = 0.6f, partSway = 6f,
                p1R = 244, p1G = 242, p1B = 180, p2R = 214, p2G = 191, p2B = 123,
                lightDx = -0.68f, lightDy = -0.73f, rimR = 244, rimG = 240, rimB = 174, rimAlpha = 0.38f,
                shR = 34, shG = 38, shB = 52, wrapAlpha = 0.22f, footAoAlpha = 0.24f, hasFloorShadow = true,
            };
            a[(int)AtmoKind.Floor3] = new AtmoPreset
            {
                rays = new[] {
                    new AtmoRay(138, 128, 14, 34, 224, 0.12f, 0.2f),
                    new AtmoRay(242, 246, 18, 42, 232, 0.14f, 1.9f),
                    new AtmoRay(348, 358, 14, 32, 220, 0.11f, 3.4f),
                },
                rayR = 188, rayG = 242, rayB = 164,
                mistTopBack = 166, mistAlphaBack = 0.28f, mistAlphaFront = 0.16f, mistSpeed = 7.5f,
                mistR = 186, mistG = 236, mistB = 154,
                backParts = 28, frontParts = 14, partVx = 2.6f, partVy = -3.8f, partSpeedVar = 0.65f, partSway = 9f,
                p1R = 204, p1G = 248, p1B = 154, p2R = 148, p2G = 196, p2B = 112,
                lightDx = 0.0f, lightDy = -1.0f, backlit = true, rimR = 194, rimG = 244, rimB = 162, rimAlpha = 0.36f,
                shR = 44, shG = 30, shB = 50, wrapAlpha = 0.24f, footAoAlpha = 0.22f, hasFloorShadow = true,
            };
            a[(int)AtmoKind.Floor5] = new AtmoPreset
            {
                rays = new[] {
                    new AtmoRay(210, 178, 22, 52, 230, 0.14f, 0.9f),
                    new AtmoRay(344, 320, 20, 46, 224, 0.12f, 2.7f),
                },
                rayR = 168, rayG = 190, rayB = 238,
                mistTopBack = 190, mistAlphaBack = 0.17f, mistAlphaFront = 0.08f, mistSpeed = 6f,
                mistR = 152, mistG = 182, mistB = 222,
                backParts = 24, frontParts = 12, partVx = -3.2f, partVy = 3.6f, partSpeedVar = 0.55f, partSway = 7f,
                p1R = 206, p1G = 222, p1B = 248, p2R = 140, p2G = 178, p2B = 216,
                lightDx = 0.55f, lightDy = -0.83f, rimR = 186, rimG = 210, rimB = 246, rimAlpha = 0.38f,
                shR = 32, shG = 30, shB = 48, wrapAlpha = 0.22f, footAoAlpha = 0.24f, hasFloorShadow = true,
            };
            a[(int)AtmoKind.Floor6] = new AtmoPreset
            {
                rays = new[] {
                    new AtmoRay(156, 212, 12, 34, 234, 0.17f, 0.1f),
                    new AtmoRay(312, 366, 12, 32, 230, 0.15f, 2.0f),
                    new AtmoRay(416, 456, 10, 26, 210, 0.10f, 3.8f),
                },
                rayR = 221, rayG = 210, rayB = 185,
                mistTopBack = 200, mistAlphaBack = 0.14f, mistAlphaFront = 0.06f, mistSpeed = 5f,
                mistR = 198, mistG = 180, mistB = 162,
                backParts = 24, frontParts = 11, partVx = 3.6f, partVy = 1.8f, partSpeedVar = 0.6f, partSway = 6f,
                p1R = 230, p1G = 220, p1B = 198, p2R = 178, p2G = 160, p2B = 146,
                lightDx = -0.58f, lightDy = -0.81f, rimR = 232, rimG = 222, rimB = 198, rimAlpha = 0.36f,
                shR = 32, shG = 36, shB = 48, wrapAlpha = 0.22f, footAoAlpha = 0.24f, hasFloorShadow = true,
            };
            a[(int)AtmoKind.Floor7] = new AtmoPreset
            {
                hasRadialGlow = true, glowCx = 218, glowCy = 118, glowRx = 118, glowRy = 86, glowAlpha = 0.19f,
                glowR = 148, glowG = 188, glowB = 226,
                mistTopBack = 208, mistAlphaBack = 0.12f, mistAlphaFront = 0.05f, mistSpeed = 3f,
                mistR = 108, mistG = 138, mistB = 168,
                backParts = 30, frontParts = 14, partMode = 2, partVx = 0.5f, partVy = -1.2f, partSpeedVar = 0.4f, partSway = 2.5f,
                p1R = 224, p1G = 238, p1B = 250, p2R = 128, p2G = 162, p2B = 198,
                lightDx = 0.0f, lightDy = -0.6f, backlit = true, rimR = 208, rimG = 228, rimB = 248, rimAlpha = 0.42f,
                shR = 10, shG = 14, shB = 24, wrapAlpha = 0.18f, footAoAlpha = 0.22f, hasFloorShadow = true,
            };
            a[(int)AtmoKind.Boss1] = new AtmoPreset
            {
                rays = new[] {
                    new AtmoRay(262, 198, 22, 54, 240, 0.22f, 0.0f),
                    new AtmoRay(314, 260, 14, 34, 232, 0.15f, 1.8f),
                },
                rayR = 244, rayG = 242, rayB = 172,
                mistTopBack = 208, mistAlphaBack = 0.10f, mistAlphaFront = 0.04f, mistSpeed = 4.5f,
                mistR = 214, mistG = 191, mistB = 123,
                backParts = 26, frontParts = 12, partVx = -2.8f, partVy = 2.6f, partSpeedVar = 0.6f, partSway = 6f,
                p1R = 248, p1G = 242, p1B = 176, p2R = 224, p2G = 196, p2B = 120,
                lightDx = 0.62f, lightDy = -0.78f, rimR = 248, rimG = 244, rimB = 178, rimAlpha = 0.42f,
                shR = 32, shG = 36, shB = 50, wrapAlpha = 0.22f, footAoAlpha = 0.24f, hasFloorShadow = true,
            };
            a[(int)AtmoKind.Boss2] = new AtmoPreset
            {
                rays = new[] {
                    new AtmoRay(162, 192, 14, 38, 228, 0.15f, 0.6f),
                    new AtmoRay(302, 276, 14, 36, 226, 0.14f, 2.5f),
                },
                rayR = 220, rayG = 206, rayB = 154,
                mistTopBack = 196, mistAlphaBack = 0.16f, mistAlphaFront = 0.07f, mistSpeed = 5.5f,
                mistR = 146, mistG = 126, mistB = 82,
                backParts = 26, frontParts = 12, partMode = 1, partVx = 2.4f, partVy = -8.5f, partSpeedVar = 0.7f, partSway = 7f,
                p1R = 236, p1G = 208, p1B = 140, p2R = 212, p2G = 132, p2B = 64,
                lightDx = -0.25f, lightDy = -0.96f, rimR = 228, rimG = 210, rimB = 156, rimAlpha = 0.40f,
                shR = 20, shG = 16, shB = 18, wrapAlpha = 0.24f, footAoAlpha = 0.26f, hasFloorShadow = true,
            };
            a[(int)AtmoKind.Boss3] = new AtmoPreset
            {
                rays = new[] {
                    new AtmoRay(176, 168, 16, 40, 234, 0.15f, 0.3f),
                    new AtmoRay(250, 250, 22, 52, 238, 0.18f, 1.7f),
                    new AtmoRay(328, 336, 16, 38, 232, 0.14f, 3.2f),
                },
                rayR = 188, rayG = 242, rayB = 164,
                mistTopBack = 160, mistAlphaBack = 0.32f, mistAlphaFront = 0.19f, mistSpeed = 8.5f,
                mistR = 188, mistG = 240, mistB = 152,
                backParts = 32, frontParts = 16, partVx = 2.2f, partVy = -4.8f, partSpeedVar = 0.7f, partSway = 10f,
                p1R = 198, p1G = 250, p1B = 140, p2R = 132, p2G = 188, p2B = 96,
                lightDx = 0.0f, lightDy = -1.0f, backlit = true, rimR = 194, rimG = 248, rimB = 152, rimAlpha = 0.40f,
                shR = 40, shG = 26, shB = 48, wrapAlpha = 0.24f, footAoAlpha = 0.22f, hasFloorShadow = true,
            };
            a[(int)AtmoKind.Boss4] = new AtmoPreset
            {
                rays = new[] {
                    new AtmoRay(240, 240, 24, 56, 240, 0.20f, 0.0f),
                    new AtmoRay(176, 152, 10, 24, 224, 0.10f, 1.5f),
                    new AtmoRay(304, 328, 10, 24, 224, 0.10f, 1.5f),
                },
                rayR = 216, rayG = 228, rayB = 240,
                mistTopBack = 198, mistAlphaBack = 0.16f, mistAlphaFront = 0.09f, mistSpeed = 3.2f,
                mistR = 186, mistG = 204, mistB = 232,
                backParts = 24, frontParts = 12, partVx = 0.0f, partVy = -2.2f, partSpeedVar = 0.5f, partSway = 4f,
                p1R = 228, p1G = 238, p1B = 252, p2R = 154, p2G = 176, p2B = 214,
                lightDx = 0.0f, lightDy = -1.0f, backlit = true, rimR = 222, rimG = 234, rimB = 250, rimAlpha = 0.44f,
                shR = 14, shG = 16, shB = 28, wrapAlpha = 0.20f, footAoAlpha = 0.18f, hasFloorShadow = true,
            };
            a[(int)AtmoKind.Boss5] = new AtmoPreset
            {
                rays = new[] {
                    new AtmoRay(240, 240, 23, 38, 226, 0.17f, 0.0f),
                    new AtmoRay(240, 240, 34, 54, 224, 0.07f, 1.4f),
                },
                rayR = 236, rayG = 232, rayB = 214,
                mistTopBack = 206, mistAlphaBack = 0.12f, mistAlphaFront = 0.05f, mistSpeed = 2.8f,
                mistR = 192, mistG = 196, mistB = 204,
                backParts = 24, frontParts = 12, partVx = 0.0f, partVy = 1.8f, partSpeedVar = 0.45f, partSway = 3.5f,
                p1R = 244, p1G = 240, p1B = 218, p2R = 168, p2G = 176, p2B = 196,
                lightDx = 0.0f, lightDy = -1.0f, rimR = 242, rimG = 238, rimB = 214, rimAlpha = 0.44f,
                shR = 14, shG = 16, shB = 28, wrapAlpha = 0.22f, footAoAlpha = 0.24f, hasFloorShadow = true,
            };
            a[(int)AtmoKind.Chevalier] = new AtmoPreset
            {
                rays = new[] {
                    new AtmoRay(124, 212, 34, 72, 226, 0.12f, 0.5f),
                    new AtmoRay(296, 386, 30, 66, 224, 0.10f, 2.4f),
                },
                rayR = 226, rayG = 216, rayB = 180,
                mistTopBack = 176, mistAlphaBack = 0.24f, mistAlphaFront = 0.14f, mistSpeed = 24f,
                mistR = 200, mistG = 180, mistB = 154,
                backParts = 28, frontParts = 14, partVx = 26f, partVy = 2.4f, partSpeedVar = 0.65f, partSway = 4f,
                p1R = 238, p1G = 228, p1B = 202, p2R = 176, p2G = 154, p2B = 136,
                lightDx = -0.76f, lightDy = -0.65f, rimR = 238, rimG = 228, rimB = 198, rimAlpha = 0.40f,
                shR = 34, shG = 38, shB = 50, wrapAlpha = 0.20f, footAoAlpha = 0.22f, hasFloorShadow = true,
            };
            a[(int)AtmoKind.King] = new AtmoPreset
            {
                hasUnderGlow = true,
                rayR = 236, rayG = 94, rayB = 38,
                mistTopBack = 184, mistAlphaBack = 0.24f, mistAlphaFront = 0.12f, mistSpeed = 10f,
                mistR = 124, mistG = 74, mistB = 62,
                backParts = 52, frontParts = 24, partMode = 1, partVx = 6.5f, partVy = -20f, partSpeedVar = 0.75f, partSway = 12f,
                p1R = 255, p1G = 166, p1B = 64, p2R = 236, p2G = 82, p2B = 32,
                lightDx = 0.0f, lightDy = 1.0f, bottomLit = true, rimR = 248, rimG = 116, rimB = 48, rimAlpha = 0.50f,
                shR = 14, shG = 12, shB = 18, wrapAlpha = 0.18f, footAoAlpha = 0.0f, hasFloorShadow = true,
            };
            a[(int)AtmoKind.Vesca] = new AtmoPreset
            {
                hasRiftGlow = true,
                rayR = 168, rayG = 178, rayB = 218,
                backParts = 30, frontParts = 14, partMode = 2, partVx = 0.0f, partVy = 0.0f, partSpeedVar = 0.25f, partSway = 1.2f,
                p1R = 226, p1G = 232, p1B = 246, p2R = 138, p2G = 146, p2B = 182,
                lightDx = 0.0f, lightDy = 0.0f, backlit = true, rimR = 204, rimG = 212, rimB = 236, rimAlpha = 0.42f,
                shR = 16, shG = 14, shB = 28, wrapAlpha = 0.14f, footAoAlpha = 0.0f, hasFloorShadow = false,
            };
            a[(int)AtmoKind.VescaFinal] = new AtmoPreset
            {
                hasRadialGlow = true, glowCx = 240, glowCy = 132, glowRx = 146, glowRy = 106, glowAlpha = 0.18f,
                glowR = 206, glowG = 182, glowB = 218,
                backParts = 36, frontParts = 16, partMode = 3, partVx = 0f, partVy = 0f, partSpeedVar = 0.65f, partSway = 2f,
                p1R = 244, p1G = 236, p1B = 244, p2R = 176, p2G = 152, p2B = 192,
                lightDx = 0.0f, lightDy = 0.0f, backlit = true, rimR = 236, rimG = 220, rimB = 240, rimAlpha = 0.46f,
                shR = 18, shG = 14, shB = 28, wrapAlpha = 0.14f, footAoAlpha = 0.0f, hasFloorShadow = false,
            };

            _atmoPresets = a;
        }

        private float GetAtmoScale(float bgMul)
        {
            if (_boss.InHeavy) return bgMul * 0.22f;
            if (HasBossTitle) return bgMul * 0.55f;
            return bgMul;
        }

        /// <summary>敵の背面に光柱・放射光・低層地霧・背面 1×1 粒子を描く。</summary>
        private void DrawAtmosphereBack(float bgMul)
        {
            var kind = ResolveAtmoKind(_bgName);
            if (kind == AtmoKind.None) return;
            EnsureAtmoPresets();
            float scale = GetAtmoScale(bgMul);
            if (scale <= 0.02f) return;
            ref readonly var p = ref _atmoPresets[(int)kind];
            float t = _atmoT;

            if (p.rays != null)
            {
                for (int ri = 0; ri < p.rays.Length; ri++)
                {
                    var r = p.rays[ri];
                    float pulse = 0.84f + 0.16f * Mathf.Sin(t * 0.85f + r.phase);
                    float aBase = r.alpha * pulse * scale;
                    if (aBase <= 0.01f) continue;
                    int yEnd = Mathf.Min(H, Mathf.RoundToInt(r.yEnd));
                    float invY = 1f / Mathf.Max(1f, r.yEnd);
                    for (int y = 0; y < yEnd; y++)
                    {
                        float vy = y * invY;
                        float vFade = 1f - vy * vy;
                        float xc = r.xTop + (r.xBot - r.xTop) * vy;
                        float hw = r.halfTop + (r.halfBot - r.halfTop) * vy;
                        int x0 = Mathf.Max(0, Mathf.FloorToInt(xc - hw));
                        int x1 = Mathf.Min(W - 1, Mathf.CeilToInt(xc + hw));
                        float invHw = 1f / Mathf.Max(1f, hw);
                        int byRow = (y & 3) * 4;
                        for (int x = x0; x <= x1; x++)
                        {
                            float dx = Mathf.Abs(x - xc) * invHw;
                            if (dx >= 1f) continue;
                            float edge = (1f - dx);
                            float a = aBase * vFade * edge * edge;
                            if (a * 1.35f > BattleCanvas.Bayer[byRow + (x & 3)] * (1f / 16f) * 0.34f)
                                PutAtmoAdd(x, y, p.rayR, p.rayG, p.rayB, a);
                        }
                    }
                }
            }

            if (p.hasRadialGlow)
            {
                float pulse = 0.82f + 0.18f * Mathf.Sin(t * 1.15f);
                float aBase = p.glowAlpha * pulse * scale;
                int y0 = Mathf.Max(0, Mathf.FloorToInt(p.glowCy - p.glowRy));
                int y1 = Mathf.Min(H - 1, Mathf.CeilToInt(p.glowCy + p.glowRy));
                int x0 = Mathf.Max(0, Mathf.FloorToInt(p.glowCx - p.glowRx));
                int x1 = Mathf.Min(W - 1, Mathf.CeilToInt(p.glowCx + p.glowRx));
                float invRx = 1f / p.glowRx, invRy = 1f / p.glowRy;
                for (int y = y0; y <= y1; y++)
                {
                    float dy = (y - p.glowCy) * invRy;
                    float dy2 = dy * dy;
                    int byRow = (y & 3) * 4;
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = (x - p.glowCx) * invRx;
                        float d2 = dx * dx + dy2;
                        if (d2 >= 1f) continue;
                        float f = 1f - d2;
                        float a = aBase * f * f;
                        if (a * 1.4f > BattleCanvas.Bayer[byRow + (x & 3)] * (1f / 16f) * 0.32f)
                            PutAtmoAdd(x, y, p.glowR, p.glowG, p.glowB, a);
                    }
                }
            }

            if (p.hasRiftGlow)
            {
                float pulse = 0.76f + 0.24f * Mathf.Sin(t * 0.95f);
                float aBase = 0.21f * pulse * scale;
                for (int x = 36; x < W - 36; x++)
                {
                    float tx = 1f - Mathf.Abs(x - 240f) * (1f / 204f);
                    if (tx <= 0f) continue;
                    float rc = 132f + (x - 240f) * -0.142f;
                    float hr = 10f + tx * 24f;
                    int y0 = Mathf.Max(0, Mathf.FloorToInt(rc - hr));
                    int y1 = Mathf.Min(H - 1, Mathf.CeilToInt(rc + hr));
                    float invHr = 1f / hr;
                    float xEnv = tx * tx * aBase;
                    for (int y = y0; y <= y1; y++)
                    {
                        float dy = Mathf.Abs(y - rc) * invHr;
                        if (dy >= 1f) continue;
                        float a = xEnv * (1f - dy) * (1f - dy);
                        if (a * 1.4f > BattleCanvas.Bayer[(y & 3) * 4 + (x & 3)] * (1f / 16f) * 0.28f)
                            PutAtmoAdd(x, y, p.rayR, p.rayG, p.rayB, a);
                    }
                }
            }

            if (p.hasUnderGlow)
            {
                float pulse = 0.78f + 0.22f * Mathf.Sin(t * 1.35f);
                float aBase = 0.28f * pulse * scale;
                const int yStart = 188;
                float invH = 1f / (H - yStart);
                var sinLut = _atmoSin;
                const float RadToLut = 256f / (Mathf.PI * 2f);
                int shBase = (int)(t * 0.9f * RadToLut * 256f);
                const int dp = (int)(0.028f * RadToLut * 256f);
                for (int y = yStart; y < H; y++)
                {
                    float vy = (y - yStart) * invH;
                    float baseY = vy * vy * aBase;
                    int byRow = (y & 3) * 4;
                    int ph = shBase;
                    for (int x = 0; x < W; x++, ph += dp)
                    {
                        float wv = 0.72f + 0.28f * sinLut[(ph >> 8) & 255];
                        float a = baseY * wv;
                        if (a > BattleCanvas.Bayer[byRow + (x & 3)] * (0.20f / 16f))
                            PutAtmoAdd(x, y, p.rayR, p.rayG, p.rayB, a);
                    }
                }
            }

            if (p.mistAlphaBack > 0.005f)
                DrawAtmoMist(p.mistTopBack, p.mistAlphaBack * scale, p.mistSpeed, p.mistR, p.mistG, p.mistB, t, 0f);

            if (p.backParts > 0)
                DrawAtmoParticles(in p, p.backParts, t, scale * 0.78f, 1009, false);
        }

        /// <summary>敵の前面 (HUD より必ず背面) に足首を包む薄い霧と前面 1×1 粒子を描く。</summary>
        private void DrawAtmosphereFront(float bgMul)
        {
            var kind = ResolveAtmoKind(_bgName);
            if (kind == AtmoKind.None) return;
            EnsureAtmoPresets();
            float scale = GetAtmoScale(bgMul);
            if (scale <= 0.02f) return;
            ref readonly var p = ref _atmoPresets[(int)kind];
            float t = _atmoT;

            if (p.mistAlphaFront > 0.005f)
                DrawAtmoMist(FLOOR - 16, p.mistAlphaFront * scale, p.mistSpeed * 1.35f, p.mistR, p.mistG, p.mistB, t, 2.3f);

            if (p.frontParts > 0)
                DrawAtmoParticles(in p, p.frontParts, t, scale * 1.0f, 4099, true);
        }

        private void DrawAtmoMist(float topY, float maxA, float speed, byte r, byte g, byte b, float t, float phaseOff)
        {
            if (maxA <= 0.005f) return;
            int y0 = Mathf.Max(0, Mathf.FloorToInt(topY));
            float invSpan = 1f / Mathf.Max(1f, H - y0);
            var fb = _c.FB;
            var sinLut = _atmoSin;
            var bayer = BattleCanvas.Bayer;
            const float RadToLut = 256f / (Mathf.PI * 2f);
            float sh1 = t * speed * 0.045f + phaseOff;
            float sh2 = -t * speed * 0.026f + phaseOff * 1.7f;
            const int dp1 = (int)(0.021f * RadToLut * 256f);
            const int dp2 = (int)(0.047f * RadToLut * 256f);
            const float BayScale = 0.24f / 16f;
            bool clampB = b < 220;

            for (int y = y0; y < H; y++)
            {
                float vy = (y - y0) * invSpan;
                float vArg = vy * 1.15f;
                if (vArg > 1f) vArg = 1f;
                float vEnv = Mathf.Sin(vArg * (Mathf.PI * 0.65f));
                float baseY = maxA * vEnv;
                if (baseY <= 0.004f) continue;
                int row = y * W;
                int byRow = (y & 3) * 4;
                int p1 = (int)((sh1 + vy * 1.8f) * RadToLut * 256f);
                int p2 = (int)((sh2 - vy * 2.6f) * RadToLut * 256f);
                for (int x = 0; x < W; x++, p1 += dp1, p2 += dp2)
                {
                    float wave = 0.56f + 0.28f * sinLut[(p1 >> 8) & 255] + 0.16f * sinLut[(p2 >> 8) & 255];
                    float a = baseY * wave;
                    if (a <= bayer[byRow + (x & 3)] * BayScale) continue;
                    uint dst = fb[row + x];
                    int dr = (int)(dst & 255u), dg = (int)((dst >> 8) & 255u), db = (int)((dst >> 16) & 255u);
                    float keep = 1f - a;
                    int nr = (int)(dr * keep + r * a + 0.5f);
                    int ng = (int)(dg * keep + g * a + 0.5f);
                    int nb = (int)(db * keep + b * a + 0.5f);
                    if (dr < 226 && nr > 226) nr = 226;
                    if (dg < 216 && ng > 216) ng = 216;
                    if (clampB && db < 196 && nb > 196) nb = 196;
                    fb[row + x] = (255u << 24) | ((uint)(nb > 255 ? 255 : nb) << 16) | ((uint)(ng > 255 ? 255 : ng) << 8) | (uint)(nr > 255 ? 255 : nr);
                }
            }
        }

        private void DrawAtmoParticles(in AtmoPreset p, int count, float t, float alphaMul, int seed, bool front)
        {
            float spdMul = front ? 1.28f : 1.0f;
            for (int i = 0; i < count; i++)
            {
                float r0 = BtHash01(i, 1, seed);
                float r1 = BtHash01(i, 2, seed);
                float r2 = BtHash01(i, 3, seed);
                float r3 = BtHash01(i, 4, seed);
                float sp = (1f - p.partSpeedVar * 0.5f + r2 * p.partSpeedVar) * spdMul;
                float fx, fy, a;

                if (p.partMode == 3)
                {
                    // ヴェスカ P4: 中央から緩やかに外周へ漂い出す破片粒
                    float life = (r0 + t * (0.09f + r2 * 0.14f) * spdMul) % 1f;
                    float ang = r1 * Mathf.PI * 2f + life * 0.35f;
                    float dist = 28f + life * life * 210f;
                    fx = 240f + Mathf.Cos(ang) * dist;
                    fy = 132f + Mathf.Sin(ang) * dist * 0.68f;
                    a = Mathf.Sin(life * Mathf.PI);
                }
                else if (p.partMode == 2)
                {
                    // 第5層・ヴェスカ: ほぼ静止したまま微かに揺れ明滅する微粒子・停止水滴
                    fx = 12f + r0 * (W - 24f) + Mathf.Sin(t * (0.4f + r2 * 0.5f) + r3 * 6.28f) * p.partSway + t * p.partVx * sp;
                    fy = 18f + r1 * (H - 36f) + Mathf.Cos(t * (0.35f + r2 * 0.4f) + r3 * 6.28f) * (p.partSway * 0.6f) + t * p.partVy * sp;
                    fx = ((fx % W) + W) % W;
                    fy = ((fy % H) + H) % H;
                    a = 0.45f + 0.55f * Mathf.Sin(t * (0.9f + r2 * 1.1f) + r3 * 6.28f);
                }
                else
                {
                    // 通常浮遊・上昇火の粉
                    float bx = r0 * W + t * p.partVx * sp;
                    float by = r1 * H + t * p.partVy * sp;
                    fx = ((bx + Mathf.Sin(t * (0.7f + r2 * 0.8f) + r3 * 6.28f) * p.partSway) % W + W) % W;
                    fy = ((by % H) + H) % H;
                    a = 0.55f + 0.45f * Mathf.Sin(t * (1.2f + r2 * 1.4f) + r3 * 6.28f);
                    if (p.partMode == 1) a *= Mathf.Clamp01(fy * (1f / 110f)); // 火の粉は上端近くでのみ減衰
                }

                float fa = a * alphaMul * (0.62f + 0.38f * r3);
                if (fa <= 0.03f) continue;
                int ix = Mathf.RoundToInt(fx), iy = Mathf.RoundToInt(fy);
                bool bright = (i & 1) == 0;
                byte cr = bright ? p.p1R : p.p2R;
                byte cg = bright ? p.p1G : p.p2G;
                byte cb = bright ? p.p1B : p.p2B;
                PutAtmoAdd(ix, iy, cr, cg, cb, fa);
                // 停止水滴 (i%5==0) だけ 1px 上に極薄い尾、火の粉 (i%7==0) は 1px 下に残り火の尾
                if (p.partMode == 2 && (i % 5 == 0))
                    PutAtmoAdd(ix, iy - 1, p.p2R, p.p2G, p.p2B, fa * 0.48f);
                else if (p.partMode == 1 && (i % 7 == 0))
                    PutAtmoAdd(ix, iy + 1, p.p2R, p.p2G, p.p2B, fa * 0.52f);
            }
        }

        /// <summary>PushGuiFx の白飛び判定 (230,220,200) を誤爆させない控えめ加算。</summary>
        private void PutAtmoAdd(int x, int y, byte r, byte g, byte b, float a)
        {
            if ((uint)x >= (uint)W || (uint)y >= (uint)H || a <= 0.004f) return;
            var fb = _c.FB;
            int idx = y * W + x;
            uint dst = fb[idx];
            int dr = (int)(dst & 255u), dg = (int)((dst >> 8) & 255u), db = (int)((dst >> 16) & 255u);
            int nr = dr + (int)(r * a + 0.5f);
            int ng = dg + (int)(g * a + 0.5f);
            int nb = db + (int)(b * a + 0.5f);
            if (dr < 226 && nr > 226) nr = 226;
            if (dg < 216 && ng > 216) ng = 216;
            if (db < 196 && b < 220 && nb > 196) nb = 196;
            fb[idx] = (255u << 24) | ((uint)(nb > 255 ? 255 : nb) << 16) | ((uint)(ng > 255 ? 255 : ng) << 8) | (uint)(nr > 255 ? 255 : nr);
        }

        /// <summary>敵の足もとに 1×1 楕円テーパーの接地影 (AO) を描く (無重力虚空のヴェスカ戦では描かない)。</summary>
        private void DrawEnemyFloorShadow(int cx, int feet)
        {
            var kind = ResolveAtmoKind(_bgName);
            if (kind != AtmoKind.None)
            {
                EnsureAtmoPresets();
                if (!_atmoPresets[(int)kind].hasFloorShadow) return;
            }
            float rx = Mathf.Max(22f, BodyW * 0.56f);
            const float ry = 6.5f;
            float invRx = 1f / rx, invRy = 1f / ry;
            int hw = Mathf.CeilToInt(rx);
            for (int j = -6; j <= 7; j++)
            {
                int py = feet + 1 + j;
                if ((uint)py >= (uint)H) continue;
                float dy = j * invRy;
                float dy2 = dy * dy;
                if (dy2 >= 1f) continue;
                int byRow = (py & 3) * 4;
                for (int i = -hw; i <= hw; i++)
                {
                    int px = cx + i;
                    if ((uint)px >= (uint)W) continue;
                    float dx = i * invRx;
                    float d2 = dx * dx + dy2;
                    if (d2 >= 1f) continue;
                    float str = (1f - d2);
                    float a = 0.58f * str * str + 0.14f * str;
                    if (a * 1.4f > BattleCanvas.Bayer[byRow + (px & 3)] * (1f / 16f) * 0.45f)
                        _c.PutRgb(px, py, 2f, 2f, 4f, a, false);
                }
            }
        }

        /// <summary>敵スプライトの 1×1 シルエットへ指向性リムライト・反対側シャドウラップ・足もと接地 AO を掛ける。</summary>
        private void ApplyEnemyAtmosphereLighting(int cx, int feet, float flash, float sil, float darkMul)
        {
            if (_art == null || sil >= 0.85f || flash >= 0.65f) return;
            var kind = ResolveAtmoKind(_bgName);
            if (kind == AtmoKind.None) return;
            EnsureAtmoPresets();
            float att = (1f - sil) * (1f - Mathf.Clamp01(flash / 0.65f)) * darkMul;
            if (_boss.InHeavy) att *= 0.35f;
            if (att <= 0.05f) return;

            ref readonly var p = ref _atmoPresets[(int)kind];
            var s = _art;
            int bx = cx - _artW / 2, by = feet - _artH;
            var fb = _c.FB;
            float invH = 1f / Mathf.Max(1, _artH - 1);
            int aoRows = Mathf.Clamp(_artH / 12, 6, 12);

            for (int j = 0; j < _artH; j++)
            {
                int py = by + j;
                if ((uint)py >= (uint)H) continue;
                int sy = _artY0 + j;
                int sRow = sy * s.w;
                int fbRow = py * W;
                int byRow = (py & 3) * 4;
                int distBot = (_artH - 1) - j;
                bool inAo = p.footAoAlpha > 0.01f && distBot < aoRows;
                float aoK = inAo ? (1f - distBot / (float)aoRows) * p.footAoAlpha * att : 0f;
                float ny = j * invH;

                for (int i = 0; i < _artW; i++)
                {
                    int px = bx + i;
                    if ((uint)px >= (uint)W) continue;
                    int sx = _artX0 + i;
                    int o = (sRow + sx) * 4;
                    if (s.d[o + 3] < 128) continue;

                    bool oL = sx == 0 || s.d[o - 4 + 3] < 128;
                    bool oR = sx == s.w - 1 || s.d[o + 4 + 3] < 128;
                    bool oT = sy == 0 || s.d[o - s.w * 4 + 3] < 128;
                    bool oB = sy == s.h - 1 || s.d[o + s.w * 4 + 3] < 128;
                    bool isEdge = oL || oR || oT || oB;
                    if (!isEdge && !inAo) continue;

                    uint dst = fb[fbRow + px];
                    float r = dst & 255u, g = (dst >> 8) & 255u, b = (dst >> 16) & 255u;

                    if (inAo)
                    {
                        float bay = BattleCanvas.Bayer[byRow + (px & 3)] * (1f / 16f);
                        if (aoK * 1.8f > bay * 0.45f)
                        {
                            float k = 1f - aoK;
                            r = r * k + p.shR * aoK;
                            g = g * k + p.shG * aoK;
                            b = b * k + p.shB * aoK;
                        }
                    }

                    if (isEdge)
                    {
                        // 外向き法線の簡易推定
                        float nx = (oR ? 1f : 0f) - (oL ? 1f : 0f);
                        float nyE = (oB ? 1f : 0f) - (oT ? 1f : 0f);
                        float rim = 0f;
                        if (p.backlit)
                        {
                            rim = oT ? 0.92f : (oL || oR ? 0.62f * (1f - ny * 0.35f) : 0.25f);
                        }
                        else if (p.bottomLit)
                        {
                            float dot = nyE * 1f;
                            if (dot > 0f) rim = dot * (0.45f + 0.55f * ny);
                            else if ((oL || oR) && ny > 0.35f) rim = (ny - 0.35f) * 0.72f;
                        }
                        else
                        {
                            float dot = nx * p.lightDx + nyE * p.lightDy;
                            if (dot > 0.1f) rim = Mathf.Min(1f, dot);
                        }

                        if (rim > 0.05f)
                        {
                            float ra = rim * p.rimAlpha * att;
                            r += (p.rimR - r) * ra;
                            g += (p.rimG - g) * ra;
                            b += (p.rimB - b) * ra;
                        }
                        else if (p.wrapAlpha > 0.01f && !p.backlit)
                        {
                            // 光源と反対側の縁を舞台の影色へ薄く馴染ませる
                            float sa = p.wrapAlpha * att;
                            r += (p.shR - r) * sa;
                            g += (p.shG - g) * sa;
                            b += (p.shB - b) * sa;
                        }
                    }

                    fb[fbRow + px] = BattleCanvas.Pack(
                        Mathf.Clamp((int)(r + 0.5f), 0, 255),
                        Mathf.Clamp((int)(g + 0.5f), 0, 255),
                        Mathf.Clamp((int)(b + 0.5f), 0, 255));
                }
            }
        }
    }
}
