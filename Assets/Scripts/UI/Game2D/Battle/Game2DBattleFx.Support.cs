using System;
using System.Collections.Generic;
using System.Globalization;
using CombatSystem;
using GameLoop;
using ItemSystem;
using UnityEngine;

namespace UI.Game2D.Battle
{
    public partial class Game2DBattleFx
    {
        // =====================================================================
        //  援護軸 戦闘VFX v13 本実装
        //  - 2×2 アートドット格子バッファ (LcdGrid2x: 240×135 on 480×270, 毎フレーム GC 確保 0B)
        //  - パケット因果束ね ＆ 打ち上げ粒子上端到達 (0.100s) → 上空飛翔体落下 (0.112s) 厳密同期
        //  - 分岐A (矢): 光針A (28px / 34px) マルチニードル・シャワー ＋ 2×2 着弾十字閃光・青白火花
        //  - 分岐B (砲弾): 黒フチなし長尺コメット尾 ＋ 軌道残り火リボン ＋ 3種別専用着弾 (重砲 / 徹甲土煙 / ナパーム炎舌)
        //  - 下部「援護リレードック」＋ 左側ライブ装填プレート ＋ ボックス無し固定色 #ffe27a `XXXX  nnnHIT!` カウンタ
        // =====================================================================

        private const int SupGW = W / 2; // 240
        private const int SupGH = H / 2; // 135
        private const int SupGridLen = SupGW * SupGH; // 32400

        private const float SupUpAscentDur = 0.100f;
        private const float SupSkyDropDelay = 0.112f;
        private const float SupSfxThrottleSec = 0.042f;

        private const int SupDockMaxSlots = 14;
        private const int SupDockCx = 264;
        private const int SupDockBy0 = 234;
        private const int SupDockBh = 27;

        // ── 5段不透明 LCD ランプ (Tools/pixelfx/lab/lcd_frames.mjs 準拠) ──
        private static readonly Col[] SupRampWarm =
        {
            new Col(0x4a, 0x1c, 0x0c), // 0: #4a1c0c
            new Col(0xa8, 0x46, 0x1e), // 1: #a8461e
            new Col(0xe0, 0x78, 0x2c), // 2: #e0782c
            new Col(0xff, 0xb3, 0x47), // 3: #ffb347
            new Col(0xff, 0xf8, 0xe4), // 4: #fff8e4
        };

        private static readonly Col[] SupRampEarth =
        {
            new Col(0x1a, 0x12, 0x0c), // 0: #1a120c
            new Col(0x4a, 0x36, 0x26), // 1: #4a3626
            new Col(0x8a, 0x68, 0x44), // 2: #8a6844
            new Col(0xc8, 0xa8, 0x78), // 3: #c8a878
            new Col(0xf4, 0xe8, 0xd0), // 4: #f4e8d0
        };

        private static readonly Col[] SupRampCyan =
        {
            new Col(0x10, 0x22, 0x3c), // 0: #10223c
            new Col(0x26, 0x5c, 0x9e), // 1: #265c9e
            new Col(0x3a, 0xb4, 0xf2), // 2: #3ab4f2
            new Col(0x86, 0xed, 0xff), // 3: #86edff
            new Col(0xf4, 0xfe, 0xff), // 4: #f4feff
        };

        // ── UI / カウンタ固定色パレット ──
        private static readonly Col SupCounterCol = new Col(255, 226, 122); // #ffe27a 単一固定色
        private static readonly Col SupMissCol = new Col(192, 224, 240);    // 回避時 透過 MISS 表示色
        private static readonly Col SupEdgeCol = new Col(10, 8, 10);        // #0a080a
        private static readonly Color32 SupEdge32 = new Color32(10, 8, 10, 255);
        private static readonly Color32 SupWhite32 = new Color32(255, 255, 255, 255);
        private static readonly Color32 SupBone32 = new Color32(242, 236, 216, 255);
        private static readonly Color32 SupCyan32 = new Color32(120, 232, 255, 255);   // #78e8ff
        private static readonly Color32 SupGold32 = new Color32(244, 200, 92, 255);    // #f4c85c
        private static readonly Color32 SupGold2_32 = new Color32(255, 232, 160, 255); // #ffe8a0
        private static readonly Color32 SupBandBg32 = new Color32(16, 28, 48, 255);
        private static readonly Color32 SupBandHi32 = new Color32(98, 166, 238, 255);
        private static readonly Color32 SupBandLo32 = new Color32(12, 20, 36, 255);
        private static readonly Color32 SupSlotBg32 = new Color32(10, 18, 32, 255);
        private static readonly Color32 SupSlotRim32 = new Color32(48, 86, 134, 255);
        private static readonly Color32 SupTileInner32 = new Color32(18, 15, 16, 255);
        private static readonly Color32 SupPlateHi32 = new Color32(139, 122, 96, 255);
        private static readonly Color32 SupGaugeTrack32 = new Color32(10, 14, 22, 255);
        private static readonly Color32 SupAmmoBody32 = new Color32(24, 22, 28, 255);
        private static readonly Color32 SupAmmoHi32 = new Color32(168, 146, 94, 255);
        private static readonly Color32 SupAmmoLo32 = new Color32(14, 12, 16, 255);
        private static readonly Color32 SupBarEmpty32 = new Color32(38, 30, 30, 255);

        // ナパーム炎の 4 炎舌 ＆ 5 温度層 (BIG_LAYERS: 白熱芯は下層 30% のみ)
        private struct NapalmTongueSpec
        {
            public float ox, hMax, wBase, sway;
            public int seedOff;
            public NapalmTongueSpec(float ox, float hMax, float wBase, float sway, int seedOff)
            {
                this.ox = ox; this.hMax = hMax; this.wBase = wBase; this.sway = sway; this.seedOff = seedOff;
            }
        }

        private struct NapalmLayerSpec
        {
            public float lw, lh, heat;
            public NapalmLayerSpec(float lw, float lh, float heat)
            {
                this.lw = lw; this.lh = lh; this.heat = heat;
            }
        }

        private static readonly NapalmTongueSpec[] SupNapalmTongues =
        {
            new NapalmTongueSpec( 0.0f, 31.0f, 4.8f,  2.2f, 17),
            new NapalmTongueSpec(-3.4f, 22.0f, 3.6f, -2.8f, 31),
            new NapalmTongueSpec( 3.6f, 24.0f, 3.7f,  2.6f, 47),
            new NapalmTongueSpec(-1.4f, 16.0f, 3.2f,  1.8f, 61),
        };

        private static readonly NapalmLayerSpec[] SupBigLayers =
        {
            new NapalmLayerSpec(1.00f, 1.00f, 0.14f),
            new NapalmLayerSpec(0.84f, 0.92f, 0.30f),
            new NapalmLayerSpec(0.68f, 0.80f, 0.54f),
            new NapalmLayerSpec(0.46f, 0.60f, 0.78f),
            new NapalmLayerSpec(0.24f, 0.30f, 1.00f),
        };

        private static readonly string[] SupArrowDeltaLiterals =
        {
            "+0発", "+1発", "+2発", "+3発", "+4発", "+5発", "+6発", "+7発", "+8発", "+9発", "+10発"
        };

        private static readonly string[] SupRefundDeltaLiterals =
        {
            "装+0", "装+1", "装+2", "装+3", "装+4", "装+5"
        };

        // =====================================================================
        //  2×2 アートドット格子バッファ (LcdGrid2x)
        // =====================================================================

        private sealed class LcdGrid2x
        {
            private readonly Col[] _ramp;
            private readonly float[] _cov = new float[SupGridLen];
            private readonly float[] _heat = new float[SupGridLen];
            private readonly float[] _glow = new float[SupGridLen];
            private readonly bool[] _rim = new bool[SupGridLen];
            private int _dirtyX0 = SupGW, _dirtyX1 = -1, _dirtyY0 = SupGH, _dirtyY1 = -1;

            public LcdGrid2x(Col[] ramp)
            {
                _ramp = ramp;
            }

            public void Clear()
            {
                if (_dirtyX0 > _dirtyX1 || _dirtyY0 > _dirtyY1) return;
                int span = _dirtyX1 - _dirtyX0 + 1;
                for (int gy = _dirtyY0; gy <= _dirtyY1; gy++)
                {
                    int off = gy * SupGW + _dirtyX0;
                    Array.Clear(_cov, off, span);
                    Array.Clear(_heat, off, span);
                    Array.Clear(_glow, off, span);
                    Array.Clear(_rim, off, span);
                }
                _dirtyX0 = SupGW; _dirtyX1 = -1;
                _dirtyY0 = SupGH; _dirtyY1 = -1;
            }

            public void PutDot(int gx, int gy, float heatV, float covV = 1f, float glowV = 0f)
            {
                if ((uint)gx >= SupGW || (uint)gy >= SupGH) return;
                if (covV <= 0f && glowV <= 0f) return;
                int i = gy * SupGW + gx;
                if (covV > _cov[i]) _cov[i] = covV > 1f ? 1f : covV;
                if (heatV > _heat[i]) _heat[i] = heatV < 0f ? 0f : (heatV > 1f ? 1f : heatV);
                if (glowV > _glow[i]) _glow[i] = glowV > 1f ? 1f : glowV;
                if (gx < _dirtyX0) _dirtyX0 = gx;
                if (gx > _dirtyX1) _dirtyX1 = gx;
                if (gy < _dirtyY0) _dirtyY0 = gy;
                if (gy > _dirtyY1) _dirtyY1 = gy;
            }

            public void PutRim(int gx, int gy)
            {
                if ((uint)gx >= SupGW || (uint)gy >= SupGH) return;
                _rim[gy * SupGW + gx] = true;
                if (gx < _dirtyX0) _dirtyX0 = gx;
                if (gx > _dirtyX1) _dirtyX1 = gx;
                if (gy < _dirtyY0) _dirtyY0 = gy;
                if (gy > _dirtyY1) _dirtyY1 = gy;
            }

            public void AddGlowDisc(float gcx, float gcy, float grad, float peakGlow, float heatBias = 0.45f)
            {
                if (peakGlow <= 0.001f || grad <= 0.05f) return;
                int ri = Mathf.CeilToInt(grad);
                int x0 = Mathf.Max(0, (int)gcx - ri), x1 = Mathf.Min(SupGW - 1, (int)gcx + ri);
                int y0 = Mathf.Max(0, (int)gcy - ri), y1 = Mathf.Min(SupGH - 1, (int)gcy + ri);
                if (x0 > x1 || y0 > y1) return;
                if (x0 < _dirtyX0) _dirtyX0 = x0;
                if (x1 > _dirtyX1) _dirtyX1 = x1;
                if (y0 < _dirtyY0) _dirtyY0 = y0;
                if (y1 > _dirtyY1) _dirtyY1 = y1;

                float invR = 1f / Mathf.Max(0.5f, grad);
                for (int gy = y0; gy <= y1; gy++)
                {
                    float dy = (gy + 0.5f) - gcy;
                    int row = gy * SupGW;
                    for (int gx = x0; gx <= x1; gx++)
                    {
                        float dx = (gx + 0.5f) - gcx;
                        float d = Mathf.Sqrt(dx * dx + dy * dy) * invR;
                        if (d < 1f)
                        {
                            float g = peakGlow * Mathf.Pow(1f - d, 1.35f);
                            int i = row + gx;
                            if (g > _glow[i]) _glow[i] = g > 1f ? 1f : g;
                            float hb = heatBias * (1f - d * 0.6f);
                            if (_cov[i] <= 0.01f && hb > _heat[i]) _heat[i] = hb;
                        }
                    }
                }
            }

            public void FillBlob(float gcx, float gcy, float grad, float innerHeat, float outerHeat, float covV = 1f, float edgeSoft = 0.35f)
            {
                if (covV <= 0.001f || grad <= 0.05f) return;
                int ri = Mathf.CeilToInt(grad + 0.5f);
                int x0 = Mathf.Max(0, (int)gcx - ri), x1 = Mathf.Min(SupGW - 1, (int)gcx + ri);
                int y0 = Mathf.Max(0, (int)gcy - ri), y1 = Mathf.Min(SupGH - 1, (int)gcy + ri);
                if (x0 > x1 || y0 > y1) return;

                float invR = 1f / Mathf.Max(0.45f, grad);
                float softStart = 1f - edgeSoft;
                float softDen = Mathf.Max(0.05f, edgeSoft);
                for (int gy = y0; gy <= y1; gy++)
                {
                    float dy = (gy + 0.5f) - gcy;
                    for (int gx = x0; gx <= x1; gx++)
                    {
                        float dx = (gx + 0.5f) - gcx;
                        float d = Mathf.Sqrt(dx * dx + dy * dy) * invR;
                        if (d <= 1f)
                        {
                            float hv = outerHeat + (innerHeat - outerHeat) * Mathf.Pow(1f - d, 1.15f);
                            float cv = d < softStart ? covV : covV * Mathf.Max(0f, (1f - d) / softDen);
                            PutDot(gx, gy, hv, cv);
                        }
                    }
                }
            }

            public void CompositeTo(BattleCanvas c)
            {
                if (_dirtyX0 > _dirtyX1 || _dirtyY0 > _dirtyY1) return;
                int rmax = _ramp.Length - 1;

                // 孤立小粒子の背面 2×2 暗縁シルエット (本体・光輪を絶対に上書きしない)
                for (int gy = _dirtyY0; gy <= _dirtyY1; gy++)
                {
                    int rowI = gy * SupGW;
                    int py = gy * 2;
                    for (int gx = _dirtyX0; gx <= _dirtyX1; gx++)
                    {
                        int i = rowI + gx;
                        if (_rim[i] && _cov[i] < 0.15f && _glow[i] < 0.25f)
                            c.Rect(gx * 2, py, 2, 2, SupEdgeCol, 0.72f);
                    }
                }

                // 希薄網点を抑止した上で 4×4 Bayer 量子化・不透明 2×2 ドット直打ち
                for (int gy = _dirtyY0; gy <= _dirtyY1; gy++)
                {
                    int rowI = gy * SupGW;
                    int rowB = (gy & 3) * 4;
                    int py = gy * 2;
                    for (int gx = _dirtyX0; gx <= _dirtyX1; gx++)
                    {
                        int i = rowI + gx;
                        float ca = _cov[i];
                        float li = _glow[i];
                        if (ca < 0.16f && li < 0.26f) continue;

                        float th = (BattleCanvas.Bayer[rowB + (gx & 3)] + 0.5f) / 16f;
                        int s = -1;
                        if (ca >= 0.16f && ca >= th)
                        {
                            s = Mathf.RoundToInt(_heat[i] * rmax);
                            if (li > 0.55f && s < rmax) s++;
                        }
                        else if (li >= 0.26f && li > th)
                        {
                            s = Mathf.Max(1, Mathf.RoundToInt(li * 0.85f * rmax));
                        }

                        if (s >= 0)
                        {
                            if (s > rmax) s = rmax;
                            c.Rect(gx * 2, py, 2, 2, _ramp[s]);
                        }
                    }
                }
            }
        }

        // =====================================================================
        //  光針A (NEEDLE_A 28px / NEEDLE_FIN 34px) 静的事前生成スプライト
        // =====================================================================

        private sealed class NeedleSprite
        {
            public int w, h;
            public Color32[] px;
        }

        private static NeedleSprite _supNeedleA;
        private static NeedleSprite _supNeedleFin;

        private static void ResetSupportStatics()
        {
            _supNeedleA = null;
            _supNeedleFin = null;
        }

        private static void EnsureNeedleSprites()
        {
            if (_supNeedleA == null) _supNeedleA = BuildDoubleTaperedLightRod(28, 4, 105, false);
            if (_supNeedleFin == null) _supNeedleFin = BuildDoubleTaperedLightRod(34, 4, 140, true);
        }

        /// <summary>gen_support_projectile_sprites_v3.py の make_double_tapered_light_rod と 1:1 同一レシピ。</summary>
        private static NeedleSprite BuildDoubleTaperedLightRod(int length, int stepRows, int auraAlpha, bool midCore2px)
        {
            int maxX = (length - 1) / stepRows + 4;
            int fullW = maxX + 2;
            int fullH = length;
            var buf = new Color32[fullW * fullH];

            int tailEnd = Mathf.Max(4, Mathf.RoundToInt(length * 0.22f));
            int tipStart = length - Mathf.Max(4, Mathf.RoundToInt(length * 0.22f));

            void SetPx(int x, int y, byte r, byte g, byte b, int a)
            {
                if ((uint)x < (uint)fullW && (uint)y < (uint)fullH && a > 0)
                    buf[y * fullW + x] = new Color32(r, g, b, (byte)Mathf.Clamp(a, 0, 255));
            }

            for (int y = 0; y < fullH; y++)
            {
                float xf = 1.5f + (y / (float)stepRows);
                int cx = Mathf.RoundToInt(xf);

                if (y < tailEnd)
                {
                    float u = (y + 1) / (float)(tailEnd + 1);
                    if (u < 0.35f)
                        SetPx(cx, y, 42, 146, 248, (int)(130f + 80f * (u / 0.35f)));
                    else if (u < 0.72f)
                        SetPx(cx, y, 112, 232, 255, 235);
                    else
                        SetPx(cx, y, 214, 252, 255, 255);
                }
                else if (y >= tipStart)
                {
                    int rem = (length - 1) - y;
                    if (rem == 0)
                        SetPx(cx, y, 205, 248, 255, 245);
                    else if (rem <= 2)
                        SetPx(cx, y, 255, 255, 255, 255);
                    else
                    {
                        SetPx(cx, y, 255, 255, 255, 255);
                        if (auraAlpha > 0 && rem >= 4)
                            SetPx(cx - 1, y, 96, 224, 255, auraAlpha / 2);
                    }
                }
                else
                {
                    float midCenter = (tailEnd + tipStart) * 0.5f;
                    float midHalf = Mathf.Max(1f, (tipStart - tailEnd) * 0.5f);
                    float midU = 1f - Mathf.Abs((y - midCenter) / midHalf);
                    int aa = Mathf.RoundToInt(auraAlpha * (0.65f + 0.35f * midU));
                    if (midCore2px)
                    {
                        SetPx(cx, y, 255, 255, 255, 255);
                        SetPx(cx + 1, y, 216, 252, 255, 245);
                        SetPx(cx - 1, y, 72, 206, 255, aa);
                        SetPx(cx + 2, y, 48, 168, 250, (int)(aa * 0.75f));
                    }
                    else
                    {
                        SetPx(cx, y, 255, 255, 255, 255);
                        SetPx(cx - 1, y, 92, 224, 255, aa);
                        SetPx(cx + 1, y, 64, 196, 252, (int)(aa * 0.85f));
                    }
                }
            }

            // タイト bbox 切り出し (Image.crop(img.getbbox()) と完全同一)
            int bx0 = fullW, by0 = fullH, bx1 = -1, by1 = -1;
            for (int y = 0; y < fullH; y++)
            {
                for (int x = 0; x < fullW; x++)
                {
                    if (buf[y * fullW + x].a > 0)
                    {
                        if (x < bx0) bx0 = x;
                        if (x > bx1) bx1 = x;
                        if (y < by0) by0 = y;
                        if (y > by1) by1 = y;
                    }
                }
            }

            if (bx1 < bx0 || by1 < by0)
                return new NeedleSprite { w = fullW, h = fullH, px = buf };

            int cw = bx1 - bx0 + 1;
            int ch = by1 - by0 + 1;
            var cropped = new Color32[cw * ch];
            for (int y = 0; y < ch; y++)
                for (int x = 0; x < cw; x++)
                    cropped[y * cw + x] = buf[(by0 + y) * fullW + (bx0 + x)];

            return new NeedleSprite { w = cw, h = ch, px = cropped };
        }

        private void StampNeedleBlend(NeedleSprite spr, int x, int y, float alphaMul = 1f)
        {
            if (spr == null || spr.px == null || alphaMul <= 0.01f) return;
            int sw = spr.w, sh = spr.h;
            var sp = spr.px;
            bool forceBlend = alphaMul < 0.99f;
            for (int j = 0; j < sh; j++)
            {
                int py = y + j;
                if ((uint)py >= H) continue;
                int row = j * sw;
                for (int i = 0; i < sw; i++)
                {
                    int px = x + i;
                    if ((uint)px >= W) continue;
                    var c = sp[row + i];
                    if (c.a == 0) continue;
                    float a = (c.a / 255f) * alphaMul;
                    if (a <= 0.01f) continue;
                    _c.PutRgb(px, py, c.r, c.g, c.b, a, forceBlend || c.a < 235);
                }
            }
        }

        // =====================================================================
        //  データ構造 (すべて値型固定配列で事前確保・毎フレーム GC 確保 0B)
        // =====================================================================

        private enum SupCometKind : byte { Heavy = 0, Mortar = 1, Scatter = 2 }

        private struct SupGauges
        {
            public byte chalice; // 連射の銀杯 /7 (Cyan)
            public byte quiver;  // 無尽の矢筒 /3 (Cyan)
            public byte bugle;   // 進軍の角笛 /4 (Gold)
            public byte monocle; // 観測手の単眼鏡 /5 (Gold)
            public byte metro;   // 斉射のメトロノーム /3 (Gold)
            public byte fletch;  // 風切りの矢羽根 /5 (Gold)
            public byte sheaf;   // 予備の矢束 /75 (Gold)
            public bool valid;
        }

        private struct SupRawPkt
        {
            public SupportShotKind kind;
            public byte sourceId;
            public bool isIncendiary;
            public int startOffset;
            public int shotCount;
            public int ammoConsumed;
            public int ammoAfter;
            public SupGauges gaugesBefore;
        }

        private struct SupProj
        {
            public SupportShotKind kind;
            public int dmg, hpDealt, shotCount, ammoConsumed;
            public float launchAt, impactAt;
            public float x0, y0, tx, ty, arcH;
            public float prevX, prevY;
            public bool hasPrevPos;
            public bool isIncendiary, bigSiege, isFinisher, dodged;
            public bool launchedDone, landedDone;
            public SupGauges gaugesAfter;
        }

        private struct SupSchedEvent
        {
            public int slotIdx;
            public float popT;
            public float ammoT;
            public int ammoAfter;
            public string deltaStr;
            public bool isAmmoEvent;
            public bool popApplied;
            public bool ammoApplied;
            public SupGauges gaugesOnPop;
        }

        private struct SupBurst
        {
            public float t0;
            public float skyArriveT;
            public float x, y;
            public bool isFire;
            public bool fired;
            public bool skyFlashed;
        }

        private struct SupBaton
        {
            public int srcSlot;
            public int dstSlot;
            public float t0, t1;
        }

        private struct SupLaunchMote
        {
            public float x, y, vx, vy, t, life;
            public bool isFire, big;
        }

        private struct SupTrailMote
        {
            public float x, y, vx, vy, t, life;
            public bool big;
        }

        private struct SupBlastBall
        {
            public float x, y, vx, vy, r0, r1, delay, t, life;
            public bool core;
        }

        private struct SupDustPuff
        {
            public float x, y, vx, vy, r0, r1, t, life;
            public bool bright;
        }

        private struct SupNapalmFire
        {
            public float cx, baseY, t, life;
            public int seed;
        }

        private struct SupShockRing
        {
            public float x, y, rx0, rx1, ry0, ry1, t, life;
            public bool warm;
        }

        private struct SupRockDebris
        {
            public float x, y, vx, vy, t, life;
            public bool warm;
        }

        private struct SupArrowGlint
        {
            public float x, y, t, life;
            public bool big;
        }

        private struct SupArrowSpark
        {
            public float x, y, vx, vy, t, life;
        }

        private struct SupDockSlot
        {
            public byte sourceId;
            public int sx, sy;
            public float cx, topY;
            public KitSrc icon;
            public KitSrc frame;
            public string fallbackChar;
            public bool isOverflow;
            public string overflowLabel;
            public bool isAmmoRole;
            public float popTime;
            public string popDelta;
        }

        // ── インスタンスバッファ (InitSupport で 1 度だけ確保) ──
        private bool _supInited;
        private LcdGrid2x _supGridEarth;
        private LcdGrid2x _supGridWarm;
        private LcdGrid2x _supGridCyan;
        private LcdGrid2x _supGridLpWarm;
        private LcdGrid2x _supGridLpCyan;

        private SupRawPkt[] _supRawPkts;
        private SupGauges[] _supShotGaugesBuf;
        private byte[] _supOwnedSrcBuf;
        private sbyte[] _supSrcToSlot;

        private SupProj[] _supProjs;
        private int _supProjCount;

        private SupSchedEvent[] _supEvents;
        private int _supEventCount;

        private SupBurst[] _supBursts;
        private int _supBurstCount;

        private SupBaton[] _supBatons;
        private int _supBatonCount;

        private SupLaunchMote[] _supLaunchMotes;
        private int _supLaunchMoteCount;

        private SupTrailMote[] _supTrailMotes;
        private int _supTrailMoteCount;

        private SupBlastBall[] _supBlastBalls;
        private int _supBlastBallCount;

        private SupDustPuff[] _supDustPuffs;
        private int _supDustPuffCount;

        private SupNapalmFire[] _supNapalmFires;
        private int _supNapalmFireCount;

        private SupShockRing[] _supShockRings;
        private int _supShockRingCount;

        private SupRockDebris[] _supRockDebris;
        private int _supRockDebrisCount;

        private SupArrowGlint[] _supArrowGlints;
        private int _supArrowGlintCount;

        private SupArrowSpark[] _supArrowSparks;
        private int _supArrowSparkCount;

        private SupDockSlot[] _supDockSlots;
        private int _supDockCount;
        private int _supDockPitch = 23;
        private int _supDockBx0;
        private int _supDockBw;

        // ── 実行時再生ステート ──
        private uint _supRngState = 0x9E3779B9u;
        private float _supMaxImpact;
        private float _supEndAt;
        private float _supSkyFire;
        private float _supAmmoFlash;
        private float _supChipHp;
        private int _supAmmoCur;
        private int _supAmmoCap = SupportCore.DefaultCap;
        private int _supFinalAmmoAfterVolley = -1;
        private bool _supFinalAmmoApplied;
        private SupGauges _supLiveGauges;

        private int _supLandedCount;
        private int _supLandedDmg;
        private int _supMissCount;
        private float _supLastHitT = -10f;
        private float _supLastMissT = -10f;
        private float _supFinisherLandedT = -10f;
        private bool _supLastHitHeavy;
        private bool _supOverdrive;
        private int _supShakeStep;
        private int _supNapalmSeedSeq;

        private float _supLastHopSfxU = -10f;
        private float _supLastLaunchSfxU = -10f;
        private float _supLastHitSfxU = -10f;
        private float _supLastMissSfxU = -10f;

        // ── 文字描画・文字列キャッシュ (Draw 中のクロージャ・文字列確保ゼロ) ──
        private int _supCachedDmgVal = int.MinValue;
        private string _supCachedDmgStr = "0";
        private int _supCachedDmgW2;

        private int _supCachedHitVal = int.MinValue;
        private string _supCachedHitStr = "0HIT!";

        private int _supCachedAmmoCur = int.MinValue;
        private int _supCachedAmmoCap = int.MinValue;
        private string _supCachedAmmoStr = "装填0/12";
        private int _supCachedAmmoW;

        private float _supUiDark = 1f;
        private Col _supTxtCol;
        private Col _supTxtEdgeCol;
        private int _supTxtBaseX, _supTxtBaseY;
        private Action<int, int> _supPutFill1x;
        private Action<int, int> _supPutRim1_1x;
        private Action<int, int> _supPutRim2_1x;
        private Action<int, int> _supPutFill2x;
        private Action<int, int> _supPutRim2_2x;

        /// <summary>援護射撃中の敵 HP バー金色チップ減衰値 (Game2DBattleLcd.DrawBar が参照)。</summary>
        public int SupportChipHp => _phase == Phase.Support && _supChipHp > _ehp ? Mathf.RoundToInt(_supChipHp) : 0;

        private void InitSupport()
        {
            if (_supInited) return;
            _supInited = true;

            EnsureNeedleSprites();

            _supGridEarth = new LcdGrid2x(SupRampEarth);
            _supGridWarm = new LcdGrid2x(SupRampWarm);
            _supGridCyan = new LcdGrid2x(SupRampCyan);
            _supGridLpWarm = new LcdGrid2x(SupRampWarm);
            _supGridLpCyan = new LcdGrid2x(SupRampCyan);

            _supRawPkts = new SupRawPkt[160];
            _supShotGaugesBuf = new SupGauges[160];
            _supOwnedSrcBuf = new byte[32];
            _supSrcToSlot = new sbyte[32];

            _supProjs = new SupProj[640];
            _supEvents = new SupSchedEvent[200];
            _supBursts = new SupBurst[160];
            _supBatons = new SupBaton[48];

            _supLaunchMotes = new SupLaunchMote[256];
            _supTrailMotes = new SupTrailMote[512];
            _supBlastBalls = new SupBlastBall[96];
            _supDustPuffs = new SupDustPuff[96];
            _supNapalmFires = new SupNapalmFire[32];
            _supShockRings = new SupShockRing[48];
            _supRockDebris = new SupRockDebris[192];
            _supArrowGlints = new SupArrowGlint[32];
            _supArrowSparks = new SupArrowSpark[96];
            _supDockSlots = new SupDockSlot[SupDockMaxSlots];

            _supPutFill1x = SupPutFill1x;
            _supPutRim1_1x = SupPutRim1_1x;
            _supPutRim2_1x = SupPutRim2_1x;
            _supPutFill2x = SupPutFill2x;
            _supPutRim2_2x = SupPutRim2_2x;
        }

        private void ResetSupportState()
        {
            _supProjCount = 0;
            _supEventCount = 0;
            _supBurstCount = 0;
            _supBatonCount = 0;
            _supLaunchMoteCount = 0;
            _supTrailMoteCount = 0;
            _supBlastBallCount = 0;
            _supDustPuffCount = 0;
            _supNapalmFireCount = 0;
            _supShockRingCount = 0;
            _supRockDebrisCount = 0;
            _supArrowGlintCount = 0;
            _supArrowSparkCount = 0;
            _supDockCount = 0;
            _supLandedCount = 0;
            _supLandedDmg = 0;
            _supMissCount = 0;
            _supSkyFire = 0f;
            _supAmmoFlash = 0f;
            _supChipHp = 0f;
            _supLastHitT = -10f;
            _supLastMissT = -10f;
            _supFinisherLandedT = -10f;
            _supLastHitHeavy = false;
            _supOverdrive = false;
            _supFinalAmmoAfterVolley = -1;
            _supFinalAmmoApplied = false;
            if (_supInited)
            {
                _supGridEarth.Clear();
                _supGridWarm.Clear();
                _supGridCyan.Clear();
                _supGridLpWarm.Clear();
                _supGridLpCyan.Clear();
            }
        }

        // ── 決定論的軽量 Xorshift32 乱数 (GC ゼロ) ──
        private float SupRng01()
        {
            uint x = _supRngState;
            if (x == 0u) x = 0x9E3779B9u;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            _supRngState = x;
            return (x & 0xFFFFFFu) / 16777215f;
        }

        private float SupRng(float min, float max) => min + (max - min) * SupRng01();

        private static float SupHash01(int k, int seed)
        {
            unchecked
            {
                uint n = (uint)(k * 374761393 + seed * 668265263);
                n = (n ^ (n >> 13)) * 1274126177u;
                return ((n ^ (n >> 16)) & 0xFFFFu) / 65535f;
            }
        }

        /// <summary>Tools/pixelfx/src/fx/fire/_lib.js 準拠の滑らかな 1D Value Noise [-1, 1]。</summary>
        private static float SupVNoise(float x, int seed)
        {
            int i = Mathf.FloorToInt(x);
            float f = x - i;
            float u = f * f * (3f - 2f * f);
            float a = SupHash01(i, seed);
            float b = SupHash01(i + 1, seed + 0);
            return (a + (b - a) * u) * 2f - 1f;
        }

        // =====================================================================
        //  秘宝メタデータ解決 ＆ リレードック構築
        // =====================================================================

        private static bool TryGetSupportSourceId(string itemId, out byte srcId)
        {
            switch (itemId)
            {
                case ItemIds.SupportBeacon: srcId = SupportCore.SrcBeacon; return true;
                case ItemIds.SupportHipQuiver: srcId = SupportCore.SrcHipQuiver; return true;
                case ItemIds.SupportWatchBow: srcId = SupportCore.SrcWatchBow; return true;
                case ItemIds.SupportSignalTag: srcId = SupportCore.SrcSignalTag; return true;
                case ItemIds.SupportBandolier: srcId = SupportCore.SrcBandolier; return true;
                case ItemIds.SupportHammerBuckle: srcId = SupportCore.SrcHammerBuckle; return true;
                case ItemIds.SupportPowderPouch: srcId = SupportCore.SrcPowderPouch; return true;
                case ItemIds.SupportRivetPauldron: srcId = SupportCore.SrcRivetPauldron; return true;
                case ItemIds.SupportPedometer: srcId = SupportCore.SrcPedometer; return true;
                case ItemIds.SupportBugle: srcId = SupportCore.SrcBugle; return true;
                case ItemIds.SupportMonocle: srcId = SupportCore.SrcMonocle; return true;
                case ItemIds.SupportArrowSlit: srcId = SupportCore.SrcArrowSlit; return true;
                case ItemIds.SupportSpareSheaf: srcId = SupportCore.SrcSpareSheaf; return true;
                case ItemIds.SupportSmokeBomb: srcId = SupportCore.SrcSmokeBomb; return true;
                case ItemIds.SupportMetronome: srcId = SupportCore.SrcMetronome; return true;
                case ItemIds.SupportTwinMirror: srcId = SupportCore.SrcTwinMirror; return true;
                case ItemIds.SupportFletching: srcId = SupportCore.SrcFletching; return true;
                case ItemIds.SupportIronBall: srcId = SupportCore.SrcIronBall; return true;
                case ItemIds.SupportAimGear: srcId = SupportCore.SrcAimGear; return true;
                case ItemIds.SupportFlashPan: srcId = SupportCore.SrcFlashPan; return true;
                case ItemIds.SupportChalice: srcId = SupportCore.SrcChalice; return true;
                case ItemIds.SupportBottomlessQuiver: srcId = SupportCore.SrcBottomlessQuiver; return true;
                case ItemIds.SupportSiegeCannon: srcId = SupportCore.SrcSiegeCannon; return true;
                case ItemIds.SupportTwinMortar: srcId = SupportCore.SrcTwinMortar; return true;
                case ItemIds.SupportTuningFork: srcId = SupportCore.SrcTuningFork; return true;
                case ItemIds.SupportWarFan: srcId = SupportCore.SrcWarFan; return true;
                case TerminalIds.ReloadStand: srcId = SupportCore.SrcReloadStand; return true;
                case TerminalIds.CommandArrow: srcId = SupportCore.SrcCommandArrow; return true;
                default: srcId = SupportCore.SrcNone; return false;
            }
        }

        private static bool IsAmmoRoleSource(byte srcId)
            => srcId == SupportCore.SrcChalice || srcId == SupportCore.SrcBottomlessQuiver || srcId == SupportCore.SrcReloadStand;

        private static bool IsIncendiaryRecord(in SupportShotRecord rec)
        {
            if (rec.kind != SupportShotKind.Aftershock) return false;
            if (rec.sourceId == SupportCore.SrcFlashPan) return true;
            if (rec.sourceId != SupportCore.SrcNone) return false;
            return rec.basePower < SupportCore.TwinMortarShellFlat;
        }

        private static bool IsPrimaryOrEchoArrowSource(byte srcId)
            => srcId != SupportCore.SrcFletching && srcId != SupportCore.SrcSpareSheaf && srcId != SupportCore.SrcTuningFork;

        private static bool TryGetSlotGauge(in SupGauges g, byte srcId, int liveAmmo, out int val, out int max, out bool isCyan)
        {
            switch (srcId)
            {
                case SupportCore.SrcChalice:
                    val = g.chalice; max = SupportCore.ChaliceEvery; isCyan = true; return true;
                case SupportCore.SrcBottomlessQuiver:
                    val = Mathf.Clamp(liveAmmo, 0, SupportCore.BottomlessAmmoCost); max = SupportCore.BottomlessAmmoCost; isCyan = true; return true;
                case SupportCore.SrcBugle:
                    val = g.bugle; max = SupportCore.BugleEvery; isCyan = false; return true;
                case SupportCore.SrcMonocle:
                    val = g.monocle; max = SupportCore.MonocleEvery; isCyan = false; return true;
                case SupportCore.SrcMetronome:
                    val = g.metro; max = SupportCore.MetronomeMaxTurn; isCyan = false; return true;
                case SupportCore.SrcFletching:
                    val = g.fletch; max = SupportCore.FletchingLandingsNeed; isCyan = false; return true;
                case SupportCore.SrcSpareSheaf:
                    val = g.sheaf; max = SupportCore.SpareSheafDamageNeed; isCyan = false; return true;
                default:
                    val = 0; max = 0; isCyan = false; return false;
            }
        }

        private void BuildSupportDock(SupportItems ownedMask, IReadOnlyList<SupportShotRecord> shots, int startIndex, int end)
        {
            for (int i = 0; i < _supSrcToSlot.Length; i++) _supSrcToSlot[i] = -1;
            int ownedCount = 0;
            uint seenMask = 0u;

            // 1. ラン所持順で援護秘宝を収集
            var run = GameManager.Instance?.Run;
            var ownList = run?.ownedPassiveItems;
            if (ownList != null)
            {
                for (int i = 0; i < ownList.Count; i++)
                {
                    if (!TryGetSupportSourceId(ownList[i], out byte sid) || sid < 1 || sid > 26) continue;
                    uint bit = 1u << (sid - 1);
                    if ((seenMask & bit) != 0u) continue;
                    seenMask |= bit;
                    if (ownedCount < _supOwnedSrcBuf.Length) _supOwnedSrcBuf[ownedCount++] = sid;
                }
            }

            // 2. Context の SupportItems ビットマスクにあって未登録のものを補完
            for (byte sid = 1; sid <= 26; sid++)
            {
                uint bit = 1u << (sid - 1);
                if (((uint)ownedMask & bit) == 0u || (seenMask & bit) != 0u) continue;
                seenMask |= bit;
                if (ownedCount < _supOwnedSrcBuf.Length) _supOwnedSrcBuf[ownedCount++] = sid;
            }

            // 3. 合成テスト等で所持リストが空ならスライス内の発生源秘宝を補完、それでも 0 なら〈号令の一矢〉単独枠
            if (ownedCount == 0)
            {
                bool hasCmdArrow = false;
                for (int i = startIndex; i < end; i++)
                {
                    byte sid = shots[i].sourceId;
                    if (sid >= 1 && sid <= 26)
                    {
                        uint bit = 1u << (sid - 1);
                        if ((seenMask & bit) == 0u && ownedCount < _supOwnedSrcBuf.Length)
                        {
                            seenMask |= bit;
                            _supOwnedSrcBuf[ownedCount++] = sid;
                        }
                    }
                    else if (sid == SupportCore.SrcCommandArrow)
                    {
                        hasCmdArrow = true;
                    }
                }
                if (ownedCount == 0 && (hasCmdArrow || end > startIndex))
                {
                    _supOwnedSrcBuf[ownedCount++] = SupportCore.SrcCommandArrow;
                }
            }

            _supDockCount = Mathf.Min(SupDockMaxSlots, ownedCount);
            if (_supDockCount <= 0) return;

            bool hasOverflow = ownedCount > SupDockMaxSlots;
            int normalSlots = hasOverflow ? (SupDockMaxSlots - 1) : _supDockCount;
            _supDockPitch = _supDockCount <= 10 ? 23 : 21;
            int spanW = (_supDockCount - 1) * _supDockPitch + 20;
            const int padX = 6;
            _supDockBw = spanW + padX * 2;
            _supDockBx0 = SupDockCx - _supDockBw / 2;
            int firstX = _supDockBx0 + padX;

            var db = ItemDatabase.Instance;
            for (int idx = 0; idx < normalSlots; idx++)
            {
                byte sid = _supOwnedSrcBuf[idx];
                string itemId = SupportCore.ItemIdOfSource(sid);
                KitSrc icon = !string.IsNullOrEmpty(itemId) ? Game2DKit.ItemIcon(itemId) : null;
                KitSrc frame = null;
                if (db != null && !string.IsNullOrEmpty(itemId))
                {
                    var data = db.GetItem(itemId);
                    if (data != null) frame = Game2DKit.RarityFrame(data.rarity);
                }
                string disp = !string.IsNullOrEmpty(itemId) ? (ItemDatabase.DisplayNameOf(itemId) ?? itemId) : "?";
                string fb = !string.IsNullOrEmpty(disp) ? disp.Substring(0, 1) : "?";
                int sx = firstX + idx * _supDockPitch;
                int sy = SupDockBy0 + 3;

                _supDockSlots[idx] = new SupDockSlot
                {
                    sourceId = sid,
                    sx = sx,
                    sy = sy,
                    cx = sx + 10f,
                    topY = SupDockBy0 + 2f,
                    icon = icon,
                    frame = frame,
                    fallbackChar = fb,
                    isOverflow = false,
                    overflowLabel = null,
                    isAmmoRole = IsAmmoRoleSource(sid),
                    popTime = -10f,
                    popDelta = null,
                };
                if (sid < _supSrcToSlot.Length) _supSrcToSlot[sid] = (sbyte)idx;
            }

            if (hasOverflow)
            {
                int ovIdx = SupDockMaxSlots - 1;
                int ovCount = ownedCount - normalSlots;
                int sx = firstX + ovIdx * _supDockPitch;
                int sy = SupDockBy0 + 3;
                _supDockSlots[ovIdx] = new SupDockSlot
                {
                    sourceId = _supOwnedSrcBuf[ovIdx],
                    sx = sx,
                    sy = sy,
                    cx = sx + 10f,
                    topY = SupDockBy0 + 2f,
                    icon = null,
                    frame = null,
                    fallbackChar = "+",
                    isOverflow = true,
                    overflowLabel = "+" + ovCount.ToString(CultureInfo.InvariantCulture),
                    isAmmoRole = false,
                    popTime = -10f,
                    popDelta = null,
                };
                for (int k = normalSlots; k < ownedCount; k++)
                {
                    byte sid = _supOwnedSrcBuf[k];
                    if (sid < _supSrcToSlot.Length) _supSrcToSlot[sid] = (sbyte)ovIdx;
                }
            }
        }

        private static SupGauges BuildGaugeSnapshot(
            int chaliceProg, int liveAmmo, int weightedBattle, int landedBattle, int metroTurn, int windProg, int sheafProg)
        {
            const int bugleMaxHits = SupportCore.BugleEvery * (SupportCore.BugleFlatMax / SupportCore.BugleFlatAdd); // 32
            const int monocleMaxHits = SupportCore.MonocleEvery * (SupportCore.MonoclePctMax / SupportCore.MonoclePctAdd); // 40
            return new SupGauges
            {
                chalice = (byte)Mathf.Clamp(chaliceProg, 0, SupportCore.ChaliceEvery),
                quiver = (byte)Mathf.Clamp(liveAmmo, 0, SupportCore.BottomlessAmmoCost),
                bugle = (byte)(weightedBattle >= bugleMaxHits ? SupportCore.BugleEvery : (weightedBattle % SupportCore.BugleEvery)),
                monocle = (byte)(landedBattle >= monocleMaxHits ? SupportCore.MonocleEvery : (landedBattle % SupportCore.MonocleEvery)),
                metro = (byte)Mathf.Clamp(metroTurn, 0, SupportCore.MetronomeMaxTurn),
                fletch = (byte)Mathf.Clamp(windProg, 0, SupportCore.FletchingLandingsNeed),
                sheaf = (byte)Mathf.Clamp(sheafProg, 0, SupportCore.SpareSheafDamageNeed),
                valid = true,
            };
        }

        // =====================================================================
        //  PlaySupportVolley / FlushSupportVolley (パケット因果束ね ＆ v11/v13 スケジューラ)
        // =====================================================================

        /// <summary>援護射撃の一連の発射を VFX v13 仕様（パケット因果束ね・打ち上げ粒子上端到達後の上空落下・2×2 アートドット格子）で再生する。</summary>
        public void PlaySupportVolley(IReadOnlyList<SupportShotRecord> shots, int startIndex, int count)
        {
            if (shots == null || count <= 0 || startIndex < 0 || startIndex >= shots.Count) return;
            Init();
            FlushDot();
            FlushSupportVolley();

            int end = Mathf.Min(shots.Count, startIndex + count);
            int n = end - startIndex;
            if (n <= 0) return;

            ResetSupportState();
            _supRngState = (uint)(0x9E3779B9u ^ ((uint)startIndex * 747796405u) ^ ((uint)n * 2891336453u));
            _supChipHp = _ehp;
            _supShakeStep = 0;

            var ctx = ItemSystem.PassiveSkills.PassiveSkillManager.Instance?.Context;
            SupportItems ownedItems = ctx != null ? ctx.supportState.items : SupportItems.None;
            if (ownedItems == SupportItems.None && GameManager.Instance?.Run != null)
                ownedItems = SupportCore.ItemsOf(GameManager.Instance.Run);

            _supAmmoCap = SupportCore.AmmoCap(ownedItems);
            bool hasChalice = SupportCore.Has(ownedItems, SupportItems.Chalice);
            bool hasFletch = SupportCore.Has(ownedItems, SupportItems.Fletching);
            bool hasSheaf = SupportCore.Has(ownedItems, SupportItems.SpareSheaf);
            bool hasSiege = SupportCore.Has(ownedItems, SupportItems.SiegeCannon);

            BuildSupportDock(ownedItems, shots, startIndex, end);

            // 1. 戦闘開始 (i=0) から startIndex 直前までの累積中継ゲージを厳密復元
            int chaliceProg = 0, windProg = 0, sheafProg = 0, landedBattle = 0, weightedBattle = 0, metroTurn = 0;
            int volleyTurn = shots[startIndex].turn;
            ushort prevMetroPkt = 0;
            for (int i = 0; i < startIndex; i++)
            {
                var r = shots[i];
                if (r.turn == volleyTurn && r.sourceId == SupportCore.SrcMetronome)
                {
                    if (r.packetId != 0)
                    {
                        if (r.packetId != prevMetroPkt) { prevMetroPkt = r.packetId; metroTurn = Mathf.Min(SupportCore.MetronomeMaxTurn, metroTurn + 1); }
                    }
                    else if (i == 0 || shots[i - 1].sourceId != SupportCore.SrcMetronome || shots[i - 1].turn != r.turn)
                    {
                        metroTurn = Mathf.Min(SupportCore.MetronomeMaxTurn, metroTurn + 1);
                    }
                }
                // ヴェスカ〈解析演算〉等の回避弾のみ着弾カウントを除外（dodged == false && landed == 0 のシールド吸収は着弾成立扱い）
                if (r.dodged) continue;

                landedBattle++;
                weightedBattle += r.kind == SupportShotKind.HeavyCannon ? Mathf.Max(1, r.ammoConsumed * 2) : 1;
                if (r.kind == SupportShotKind.Arrow && IsPrimaryOrEchoArrowSource(r.sourceId))
                {
                    if (hasFletch)
                    {
                        windProg++;
                        if (windProg >= SupportCore.FletchingLandingsNeed) windProg -= SupportCore.FletchingLandingsNeed;
                    }
                    if (hasSheaf)
                    {
                        sheafProg += Mathf.Max(0, r.landed);
                        while (sheafProg >= SupportCore.SpareSheafDamageNeed) sheafProg -= SupportCore.SpareSheafDamageNeed;
                    }
                }
                if (hasChalice)
                {
                    chaliceProg++;
                    if (chaliceProg >= SupportCore.ChaliceEvery) chaliceProg -= SupportCore.ChaliceEvery;
                }
            }

            // 2. スライス [startIndex .. end) を packetId (0 時は連続同一 (kind, sourceId, isIncendiary)、HeavyCannon は 1発1パケット) で束ねる
            if (_supRawPkts.Length < n) _supRawPkts = new SupRawPkt[n + 16];
            if (_supShotGaugesBuf.Length < n) _supShotGaugesBuf = new SupGauges[n + 16];

            int rawPktCount = 0;
            int kCursor = 0;
            while (kCursor < n)
            {
                var first = shots[startIndex + kCursor];
                bool firstInc = IsIncendiaryRecord(in first);
                int pktLen = 1;
                if (first.kind != SupportShotKind.HeavyCannon)
                {
                    while (kCursor + pktLen < n)
                    {
                        var nxt = shots[startIndex + kCursor + pktLen];
                        if (nxt.kind == SupportShotKind.HeavyCannon) break;
                        bool same;
                        if (first.packetId != 0 || nxt.packetId != 0)
                        {
                            same = nxt.packetId == first.packetId && nxt.kind == first.kind;
                        }
                        else
                        {
                            same = nxt.kind == first.kind
                                && nxt.sourceId == first.sourceId
                                && IsIncendiaryRecord(in nxt) == firstInc
                                && (first.kind != SupportShotKind.Arrow || pktLen < 6);
                        }
                        if (!same) break;
                        pktLen++;
                    }
                }

                _supRawPkts[rawPktCount++] = new SupRawPkt
                {
                    kind = first.kind,
                    sourceId = first.sourceId,
                    isIncendiary = firstInc,
                    startOffset = kCursor,
                    shotCount = pktLen,
                    ammoConsumed = first.ammoConsumed,
                    ammoAfter = Mathf.Clamp(first.ammoAfter, 0, _supAmmoCap),
                };
                kCursor += pktLen;
            }

            // 発射直前の初期【装填】を最初のパケットから逆算
            var p0 = _supRawPkts[0];
            int preSpend = 0;
            if (p0.kind == SupportShotKind.HeavyCannon) preSpend = Mathf.Max(0, p0.ammoConsumed);
            else if (p0.sourceId == SupportCore.SrcMetronome) preSpend = SupportCore.MetronomeAmmoCost;
            else if (p0.sourceId == SupportCore.SrcBottomlessQuiver) preSpend = SupportCore.BottomlessAmmoCost;
            else if (p0.sourceId == SupportCore.SrcCommandArrow) preSpend = Mathf.Max(1, p0.shotCount / SupportCore.CommandArrowShotsPerAmmo);
            else if (p0.kind == SupportShotKind.Aftershock && p0.isIncendiary) preSpend = SupportCore.FlashPanSelfAmmoCost;
            _supAmmoCur = Mathf.Clamp(p0.ammoAfter + preSpend, 0, _supAmmoCap);
            _supLiveGauges = BuildGaugeSnapshot(chaliceProg, _supAmmoCur, weightedBattle, landedBattle, metroTurn, windProg, sheafProg);

            if (ctx != null && ReferenceEquals(shots, ctx.supportShots) && end == shots.Count)
                _supFinalAmmoAfterVolley = Mathf.Clamp(ctx.supportState.ammo, 0, _supAmmoCap);
            else
                _supFinalAmmoAfterVolley = _supRawPkts[rawPktCount - 1].ammoAfter;
            _supFinalAmmoApplied = false;

            // 3. 因果スケジュール構築 (打ち上げ粒子 0.100s → SKY_DROP_DELAY 0.112s → 飛翔体落下)
            float cursor = 0.05f;
            float maxImp = 0.05f;
            int evSerial = 0;

            for (int pktIdx = 0; pktIdx < rawPktCount; pktIdx++)
            {
                ref var pkt = ref _supRawPkts[pktIdx];
                bool isLastVolley = pktIdx == rawPktCount - 1;
                float dtHop = 0.024f + 0.165f * Mathf.Pow(0.76f, evSerial);
                float trigT = cursor;

                if (pkt.sourceId == SupportCore.SrcMetronome)
                    metroTurn = Mathf.Min(SupportCore.MetronomeMaxTurn, metroTurn + 1);

                pkt.gaugesBefore = BuildGaugeSnapshot(chaliceProg, pkt.ammoAfter, weightedBattle, landedBattle, metroTurn, windProg, sheafProg);

                // パケット内各論理ショット着弾後の中継ゲージと銀杯還流数を進める（回避弾は進行させない）
                int chaliceRefundsThisPkt = 0;
                bool pktAllDodged = true;
                for (int sIdx = 0; sIdx < pkt.shotCount; sIdx++)
                {
                    var rec = shots[startIndex + pkt.startOffset + sIdx];
                    if (!rec.dodged)
                    {
                        pktAllDodged = false;
                        landedBattle++;
                        weightedBattle += rec.kind == SupportShotKind.HeavyCannon ? Mathf.Max(1, rec.ammoConsumed * 2) : 1;
                        if (rec.kind == SupportShotKind.Arrow && IsPrimaryOrEchoArrowSource(rec.sourceId))
                        {
                            if (hasFletch)
                            {
                                windProg++;
                                if (windProg >= SupportCore.FletchingLandingsNeed) windProg -= SupportCore.FletchingLandingsNeed;
                            }
                            if (hasSheaf)
                            {
                                sheafProg += Mathf.Max(0, rec.landed);
                                while (sheafProg >= SupportCore.SpareSheafDamageNeed) sheafProg -= SupportCore.SpareSheafDamageNeed;
                            }
                        }
                        if (hasChalice)
                        {
                            chaliceProg++;
                            if (chaliceProg >= SupportCore.ChaliceEvery)
                            {
                                chaliceProg -= SupportCore.ChaliceEvery;
                                chaliceRefundsThisPkt++;
                            }
                        }
                    }
                    _supShotGaugesBuf[pkt.startOffset + sIdx] = BuildGaugeSnapshot(
                        chaliceProg, pkt.ammoAfter, weightedBattle, landedBattle, metroTurn, windProg, sheafProg);
                }

                // 発火スロット特定
                int slotIdx = (pkt.sourceId < _supSrcToSlot.Length) ? _supSrcToSlot[pkt.sourceId] : -1;
                if (slotIdx < 0 && pkt.kind == SupportShotKind.HeavyCannon && SupportCore.SrcIronBall < _supSrcToSlot.Length)
                    slotIdx = _supSrcToSlot[SupportCore.SrcIronBall];
                float burstX = (slotIdx >= 0 && slotIdx < _supDockCount) ? _supDockSlots[slotIdx].cx : SupDockCx;
                float burstY = (slotIdx >= 0 && slotIdx < _supDockCount) ? (_supDockSlots[slotIdx].topY - 3f) : (SupDockBy0 - 1f);
                bool isFire = pkt.kind != SupportShotKind.Arrow;

                if (_supBurstCount < _supBursts.Length)
                {
                    _supBursts[_supBurstCount++] = new SupBurst
                    {
                        t0 = trigT,
                        skyArriveT = trigT + SupUpAscentDur,
                        x = burstX,
                        y = burstY,
                        isFire = isFire,
                        fired = false,
                        skyFlashed = false,
                    };
                }

                float launchBase = trigT + SupSkyDropDelay;
                string deltaStr;

                if (pkt.kind == SupportShotKind.HeavyCannon)
                {
                    var rec = shots[startIndex + pkt.startOffset];
                    bool isDodged = rec.dodged;
                    bool bigSiege = rec.ammoConsumed >= SupportCore.SiegeHeavyAmmoNeed;
                    const float dur = 0.24f;
                    float imp = launchBase + dur;
                    AddSupProj(new SupProj
                    {
                        kind = SupportShotKind.HeavyCannon,
                        dmg = isDodged ? 0 : Mathf.Max(0, rec.landed),
                        hpDealt = isDodged ? 0 : Mathf.Max(0, rec.hpDealt),
                        shotCount = isDodged ? 0 : 1,
                        ammoConsumed = rec.ammoConsumed,
                        bigSiege = bigSiege,
                        isIncendiary = false,
                        isFinisher = isLastVolley,
                        dodged = isDodged,
                        launchAt = launchBase,
                        impactAt = imp,
                        tx = EX,
                        ty = FLOOR - 14f,
                        x0 = EX - 66f,
                        y0 = -64f,
                        arcH = 4f,
                        gaugesAfter = _supShotGaugesBuf[pkt.startOffset],
                    });
                    if (imp > maxImp) maxImp = imp;
                    deltaStr = "重砲!";
                    // 砲撃連鎖: 重砲着弾 imp + 0.015f で次の追撃秘宝がホップ
                    cursor = !isLastVolley ? (imp + 0.015f) : (cursor + 0.22f);
                }
                else if (pkt.kind == SupportShotKind.Aftershock && !pkt.isIncendiary)
                {
                    float lastImp = launchBase;
                    for (int si = 0; si < pkt.shotCount; si++)
                    {
                        var rec = shots[startIndex + pkt.startOffset + si];
                        bool isDodged = rec.dodged;
                        float offX = pkt.shotCount == 1 ? 4f : ((si & 1) == 0 ? -16f : 16f);
                        float lAt = launchBase + si * 0.036f;
                        float imp = lAt + 0.160f;
                        lastImp = imp;
                        AddSupProj(new SupProj
                        {
                            kind = SupportShotKind.Aftershock,
                            dmg = isDodged ? 0 : Mathf.Max(0, rec.landed),
                            hpDealt = isDodged ? 0 : Mathf.Max(0, rec.hpDealt),
                            shotCount = isDodged ? 0 : 1,
                            ammoConsumed = 0,
                            bigSiege = false,
                            isIncendiary = false,
                            isFinisher = isLastVolley && si == pkt.shotCount - 1,
                            dodged = isDodged,
                            launchAt = lAt,
                            impactAt = imp,
                            tx = EX + offX,
                            ty = FLOOR - 14f,
                            x0 = EX + offX - 42f,
                            y0 = -54f,
                            arcH = 3f,
                            gaugesAfter = _supShotGaugesBuf[pkt.startOffset + si],
                        });
                        if (imp > maxImp) maxImp = imp;
                    }
                    deltaStr = pkt.shotCount > 1
                        ? (pkt.shotCount == 2 ? "徹甲×2" : ("徹甲×" + pkt.shotCount.ToString(CultureInfo.InvariantCulture)))
                        : "徹甲!";
                    cursor = !isLastVolley ? (lastImp + 0.045f) : (cursor + Mathf.Max(0.040f, dtHop));
                }
                else if (pkt.kind == SupportShotKind.Aftershock)
                {
                    float lastImp = launchBase;
                    for (int si = 0; si < pkt.shotCount; si++)
                    {
                        var rec = shots[startIndex + pkt.startOffset + si];
                        bool isDodged = rec.dodged;
                        int fan = si % 3;
                        float tx = EX + (fan - 1) * 28f;
                        float ty = FLOOR - 10f - (1 - Mathf.Abs(fan - 1)) * 10f;
                        float lAt = launchBase + si * 0.022f;
                        float imp = lAt + 0.150f;
                        lastImp = imp;
                        AddSupProj(new SupProj
                        {
                            kind = SupportShotKind.Aftershock,
                            dmg = isDodged ? 0 : Mathf.Max(0, rec.landed),
                            hpDealt = isDodged ? 0 : Mathf.Max(0, rec.hpDealt),
                            shotCount = isDodged ? 0 : 1,
                            ammoConsumed = 0,
                            bigSiege = false,
                            isIncendiary = true,
                            isFinisher = isLastVolley && si == pkt.shotCount - 1,
                            dodged = isDodged,
                            launchAt = lAt,
                            impactAt = imp,
                            tx = tx,
                            ty = ty,
                            x0 = tx - 40f + (fan - 1) * 4f,
                            y0 = -46f - fan * 6f,
                            arcH = 3f,
                            gaugesAfter = _supShotGaugesBuf[pkt.startOffset + si],
                        });
                        if (imp > maxImp) maxImp = imp;
                    }
                    deltaStr = pkt.shotCount == 3 ? "散弾×3" : ("散弾×" + pkt.shotCount.ToString(CultureInfo.InvariantCulture));
                    cursor = !isLastVolley ? (lastImp + 0.045f) : (cursor + Mathf.Max(0.036f, dtHop));
                }
                else
                {
                    // 分岐A (矢): 光針A マルチニードル・シャワー ＆ 厳密 HP/HIT/ダメージ保存割り当て
                    int nSh = pkt.shotCount;
                    int nVis;
                    if (pktIdx >= 16)
                        nVis = Mathf.Min(10, nSh * 2 + 2);
                    else if (nSh == 1)
                        nVis = 4;
                    else if (nSh == 2)
                        nVis = 7;
                    else if (nSh == 3)
                        nVis = 10;
                    else
                        nVis = Mathf.Min(16, nSh * 3 + 1);
                    nVis = Mathf.Max(1, nVis);

                    int easeStep = Mathf.Min(evSerial, 10);
                    float dur = Mathf.Max(0.110f, 0.148f * Mathf.Pow(0.94f, easeStep));
                    float burstSpanT = Mathf.Max(0.024f, 0.050f * Mathf.Pow(0.88f, easeStep));
                    int centerShift = ((evSerial * 31) % 47) - 23;
                    float halfW = nSh == 1 ? 14f : (nSh <= 3 ? 26f : 38f);

                    int projBaseIdx = _supProjCount;
                    for (int vi = 0; vi < nVis; vi++)
                    {
                        float frac = nVis == 1 ? 0.5f : (vi / (float)(nVis - 1));
                        float tx = EX + centerShift + (frac - 0.5f) * 2f * halfW + SupRng(-4f, 4f);
                        tx = Mathf.Clamp(tx, EX - 58f, EX + 58f);
                        float ty = EY - 46f + ((vi * 29 + evSerial * 17) % 92);
                        float yStart = -32f - (vi % 5) * 5f;
                        float dropDy = ty - yStart;
                        float dropDx = dropDy / 4f;
                        float lAt = launchBase + frac * burstSpanT + SupRng(0f, 0.008f);
                        float imp = lAt + dur;
                        bool isFin = isLastVolley && vi == nVis - 1;

                        AddSupProj(new SupProj
                        {
                            kind = SupportShotKind.Arrow,
                            dmg = 0,
                            hpDealt = 0,
                            shotCount = 0,
                            isFinisher = isFin,
                            dodged = pktAllDodged,
                            launchAt = lAt,
                            impactAt = imp,
                            tx = tx,
                            ty = ty,
                            x0 = tx - dropDx,
                            y0 = yStart,
                            arcH = 0f,
                        });
                        if (imp > maxImp) maxImp = imp;
                    }

                    int actualVisAdded = _supProjCount - projBaseIdx;
                    if (actualVisAdded > 0)
                    {
                        // 全論理 SupportShotRecord (0..nSh-1) を漏れなくいずれか 1 本の視覚針へ += で厳密保存割り当て
                        for (int sIdx = 0; sIdx < nSh; sIdx++)
                        {
                            var rec = shots[startIndex + pkt.startOffset + sIdx];
                            int targetVi;
                            if (actualVisAdded == 1)
                                targetVi = 0;
                            else if (nSh == 1)
                                targetVi = isLastVolley ? (actualVisAdded - 1) : (actualVisAdded / 2);
                            else
                                targetVi = (sIdx * (actualVisAdded - 1)) / (nSh - 1);

                            int dst = projBaseIdx + Mathf.Clamp(targetVi, 0, actualVisAdded - 1);
                            if (!rec.dodged)
                            {
                                _supProjs[dst].dmg += Mathf.Max(0, rec.landed);
                                _supProjs[dst].hpDealt += Mathf.Max(0, rec.hpDealt);
                                _supProjs[dst].shotCount += 1;
                                _supProjs[dst].dodged = false;
                            }
                            else if (_supProjs[dst].shotCount == 0)
                            {
                                _supProjs[dst].dodged = true;
                            }
                            _supProjs[dst].gaugesAfter = _supShotGaugesBuf[pkt.startOffset + sIdx];
                        }
                    }

                    deltaStr = nSh < SupArrowDeltaLiterals.Length
                        ? SupArrowDeltaLiterals[nSh]
                        : ("+" + nSh.ToString(CultureInfo.InvariantCulture) + "発");
                    cursor += dtHop;
                }

                AddSupEvent(new SupSchedEvent
                {
                    slotIdx = slotIdx,
                    popT = trigT,
                    ammoT = trigT + 0.01f,
                    ammoAfter = pkt.ammoAfter,
                    deltaStr = deltaStr,
                    isAmmoEvent = false,
                    gaugesOnPop = pkt.gaugesBefore,
                });
                evSerial++;

                // 〈連射の銀杯〉還流イベント ＆ 〈無尽の矢筒〉へのシアン中継バトン弧
                if (chaliceRefundsThisPkt > 0 && (!isLastVolley || _supFinalAmmoAfterVolley > pkt.ammoAfter))
                {
                    int chaliceSlot = SupportCore.SrcChalice < _supSrcToSlot.Length ? _supSrcToSlot[SupportCore.SrcChalice] : -1;
                    int gainScaled = hasSiege && chaliceRefundsThisPkt >= SupportCore.SiegeAmmoBonusMinRaw
                        ? (chaliceRefundsThisPkt + SupportCore.SiegeAmmoBonusAdd)
                        : chaliceRefundsThisPkt;
                    int refAmmoAfter = Mathf.Clamp(pkt.ammoAfter + gainScaled, 0, _supAmmoCap);
                    float refT = cursor;
                    float refStep = Mathf.Max(0.026f, dtHop * 0.55f);

                    string refStr = gainScaled < SupRefundDeltaLiterals.Length
                        ? SupRefundDeltaLiterals[gainScaled]
                        : ("装+" + gainScaled.ToString(CultureInfo.InvariantCulture));
                    var refGauges = BuildGaugeSnapshot(chaliceProg, refAmmoAfter, weightedBattle, landedBattle, metroTurn, windProg, sheafProg);

                    AddSupEvent(new SupSchedEvent
                    {
                        slotIdx = chaliceSlot,
                        popT = refT,
                        ammoT = refT + 0.015f,
                        ammoAfter = refAmmoAfter,
                        deltaStr = refStr,
                        isAmmoEvent = true,
                        gaugesOnPop = refGauges,
                    });

                    if (!isLastVolley && _supRawPkts[pktIdx + 1].sourceId == SupportCore.SrcBottomlessQuiver)
                    {
                        int quiverSlot = SupportCore.SrcBottomlessQuiver < _supSrcToSlot.Length ? _supSrcToSlot[SupportCore.SrcBottomlessQuiver] : -1;
                        if (chaliceSlot >= 0 && quiverSlot >= 0 && _supBatonCount < _supBatons.Length)
                        {
                            _supBatons[_supBatonCount++] = new SupBaton
                            {
                                srcSlot = chaliceSlot,
                                dstSlot = quiverSlot,
                                t0 = refT,
                                t1 = refT + Mathf.Max(0.032f, dtHop * 0.85f),
                            };
                        }
                    }

                    cursor += refStep;
                    evSerial++;
                }
            }

            _supMaxImpact = maxImp;
            _supEndAt = maxImp + 0.56f;
            _phase = Phase.Support;
            _t = 0f;
            Showing = true;
            UpdateSupport(0f);
        }

        private void AddSupProj(in SupProj p)
        {
            if (_supProjs == null) return;
            if (_supProjCount >= _supProjs.Length)
                Array.Resize(ref _supProjs, _supProjs.Length * 2);
            _supProjs[_supProjCount++] = p;
        }

        private void AddSupEvent(in SupSchedEvent ev)
        {
            if (_supEvents == null) return;
            if (_supEventCount >= _supEvents.Length)
                Array.Resize(ref _supEvents, _supEvents.Length * 2);
            _supEvents[_supEventCount++] = ev;
        }

        /// <summary>中断・遷移時に未着弾の援護射撃があれば残り HP 減算・HIT数・累計ダメージを漏れなく即座に確定させる。</summary>
        public void FlushSupportVolley()
        {
            if (_supProjCount > 0)
            {
                for (int i = 0; i < _supProjCount; i++)
                {
                    ref var p = ref _supProjs[i];
                    if (!p.landedDone)
                    {
                        p.landedDone = true;
                        if (p.shotCount > 0)
                        {
                            _ehp = Mathf.Max(0, _ehp - p.hpDealt);
                            _supLandedCount += p.shotCount;
                            _supLandedDmg += p.dmg;
                        }
                    }
                }
            }
            ResetSupportState();
        }

        // =====================================================================
        //  フレーム進行 (UpdateSupport)
        // =====================================================================

        private void UpdateSupport(float dt)
        {
            if (dt > 0f)
            {
                _supShakeStep++;
                _supSkyFire = Mathf.Max(0f, _supSkyFire - dt * 3.2f);
                _supAmmoFlash = Mathf.Max(0f, _supAmmoFlash - dt * 5.5f);
                // Game2DBattleFx.Tick で既に dt*5 減衰しているため追加で dt*7 減衰させ v12 の dt*12 減衰と一致させる
                _shake = Mathf.Max(0f, _shake - dt * 7f);
                if (_supChipHp > _ehp)
                    _supChipHp = Mathf.Max(_ehp, _supChipHp - (_eMax * 0.52f) * dt);
                else
                    _supChipHp = _ehp;
            }

            // 1. スロットホップ・マイクロポップ・ライブ装填の時刻同期
            for (int i = 0; i < _supEventCount; i++)
            {
                ref var ev = ref _supEvents[i];
                if (!ev.popApplied && _t >= ev.popT)
                {
                    ev.popApplied = true;
                    if (ev.slotIdx >= 0 && ev.slotIdx < _supDockCount)
                    {
                        _supDockSlots[ev.slotIdx].popTime = ev.popT;
                        _supDockSlots[ev.slotIdx].popDelta = ev.deltaStr;
                    }
                    if (ev.isAmmoEvent && ev.gaugesOnPop.valid)
                        _supLiveGauges = ev.gaugesOnPop;

                    if (_clockU - _supLastHopSfxU >= SupSfxThrottleSec)
                    {
                        _supLastHopSfxU = _clockU;
                        if (ev.isAmmoEvent)
                            Game2DSfx.Play("coin_few_1", 0.46f, 1.22f);
                        else
                            Game2DSfx.Play("count_tick", 0.38f, Mathf.Clamp(0.96f + i * 0.025f, 0.96f, 1.42f));
                    }
                }
                if (!ev.ammoApplied && _t >= ev.ammoT)
                {
                    ev.ammoApplied = true;
                    if (ev.ammoAfter != _supAmmoCur)
                    {
                        _supAmmoFlash = 1f;
                        _supAmmoCur = ev.ammoAfter;
                        _supLiveGauges.quiver = (byte)Mathf.Clamp(_supAmmoCur, 0, SupportCore.BottomlessAmmoCost);
                    }
                }
            }

            // 2. 上向き打ち上げ粒子の発射 ＆ 上端到達 (0.100s) 同期
            for (int i = 0; i < _supBurstCount; i++)
            {
                ref var pb = ref _supBursts[i];
                if (!pb.fired && _t >= pb.t0)
                {
                    pb.fired = true;
                    int nMotes = pb.isFire ? 5 : 4;
                    float targetSkyX = (EX - 46f) + (pb.x - SupDockCx) * 0.35f;
                    for (int m = 0; m < nMotes; m++)
                    {
                        if (_supLaunchMoteCount >= _supLaunchMotes.Length) break;
                        float spread = (m - (nMotes - 1) * 0.5f) / Mathf.Max(1f, (nMotes - 1) * 0.5f);
                        float stagger = m * 0.005f;
                        float maxDur = Mathf.Max(0.072f, SupUpAscentDur - stagger - 0.004f);
                        float durM = SupRng(Mathf.Min(0.078f, maxDur), maxDur);
                        float x0M = pb.x + spread * 6f;
                        float y0M = pb.y - SupRng(0f, 4f);
                        float x1M = targetSkyX + spread * 20f + SupRng(-6f, 6f);
                        float y1M = -16f - SupRng(0f, 12f);
                        _supLaunchMotes[_supLaunchMoteCount++] = new SupLaunchMote
                        {
                            x = x0M,
                            y = y0M,
                            vx = (x1M - x0M) / durM,
                            vy = (y1M - y0M) / durM,
                            isFire = pb.isFire,
                            big = (m & 1) == 0,
                            t = -stagger,
                            life = durM + 0.015f,
                        };
                    }
                }
                if (!pb.skyFlashed && _t >= pb.skyArriveT)
                {
                    pb.skyFlashed = true;
                    // v13b 確定仕様: 砲火系の上空暖色照り返しのみ残し、矢系の天井青ディザパッチは出さない
                    if (pb.isFire)
                        _supSkyFire = Mathf.Max(_supSkyFire, 0.72f);
                }
            }

            // 3. 飛翔中の砲弾コメット背後サブステップ残り火リボン (trail_motes)
            if (dt > 0f)
            {
                for (int i = 0; i < _supProjCount; i++)
                {
                    ref var p = ref _supProjs[i];
                    if (!p.launchedDone || p.landedDone || p.kind == SupportShotKind.Arrow) continue;
                    float dur = Mathf.Max(0.01f, p.impactAt - p.launchAt);
                    float u = Cl((_t - p.launchAt) / dur, 0f, 1f);
                    EvalSupSkyDrop(in p, u, out float hx, out float hy);
                    float px0 = p.hasPrevPos ? p.prevX : hx;
                    float py0 = p.hasPrevPos ? p.prevY : hy;
                    p.prevX = hx; p.prevY = hy; p.hasPrevPos = true;

                    int nSub = p.kind == SupportShotKind.HeavyCannon ? 5 : (p.isIncendiary ? 2 : 3);
                    float spreadR = p.kind == SupportShotKind.HeavyCannon ? 5.0f : (p.isIncendiary ? 2.4f : 3.4f);
                    for (int s = 0; s < nSub; s++)
                    {
                        if (p.dodged && (s & 1) != 0) continue;
                        if (_supTrailMoteCount >= _supTrailMotes.Length) break;
                        float fu = (s + 0.5f) / nSub;
                        float mx = px0 + (hx - px0) * fu + SupRng(-spreadR, spreadR);
                        float my = py0 + (hy - py0) * fu + SupRng(-spreadR, spreadR);
                        if (my >= -8f)
                        {
                            _supTrailMotes[_supTrailMoteCount++] = new SupTrailMote
                            {
                                x = mx,
                                y = my,
                                vx = SupRng(-16f, 16f),
                                vy = SupRng(-28f, -6f),
                                big = p.kind == SupportShotKind.HeavyCannon && s == 0,
                                t = 0f,
                                life = p.kind == SupportShotKind.HeavyCannon ? SupRng(0.24f, 0.38f) : SupRng(0.18f, 0.30f),
                            };
                        }
                    }
                }
            }

            // 4. 飛翔体の落下開始 ＆ 着弾処理
            for (int i = 0; i < _supProjCount; i++)
            {
                ref var p = ref _supProjs[i];
                if (!p.launchedDone && _t >= p.launchAt)
                {
                    p.launchedDone = true;
                    if (p.kind == SupportShotKind.HeavyCannon)
                    {
                        Game2DSfx.Play("flare_launch", 0.88f, p.bigSiege ? 0.72f : 0.80f);
                        _supLastLaunchSfxU = _clockU;
                    }
                    else if (p.kind == SupportShotKind.Aftershock)
                    {
                        if (_clockU - _supLastLaunchSfxU >= SupSfxThrottleSec)
                        {
                            Game2DSfx.Play("flare_launch", 0.70f, p.isIncendiary ? 1.08f : 0.95f);
                            _supLastLaunchSfxU = _clockU;
                        }
                    }
                    else if ((p.shotCount > 0 || p.dodged) && _clockU - _supLastLaunchSfxU >= 0.115f)
                    {
                        Game2DSfx.Play("slash_swing", 0.36f, Mathf.Clamp(1.42f + _supLandedCount * 0.002f, 1.42f, 1.68f));
                        _supLastLaunchSfxU = _clockU;
                    }
                }

                if (!p.landedDone && _t >= p.impactAt)
                {
                    p.landedDone = true;
                    bool isHeavyProj = p.kind != SupportShotKind.Arrow && !p.isIncendiary;

                    if (p.shotCount > 0 && !p.dodged)
                    {
                        _ehp = Mathf.Max(0, _ehp - p.hpDealt);
                        _supLandedCount += p.shotCount;
                        _supLandedDmg += p.dmg;
                        _supLastHitT = _t;
                        _supLastHitHeavy = isHeavyProj;
                        if (_supLandedCount >= 26) _supOverdrive = true;
                        if (p.gaugesAfter.valid)
                        {
                            _supLiveGauges = p.gaugesAfter;
                            _supLiveGauges.quiver = (byte)Mathf.Clamp(_supAmmoCur, 0, SupportCore.BottomlessAmmoCost);
                        }

                        if (p.kind == SupportShotKind.HeavyCannon)
                        {
                            Game2DSfx.Play("flare_burst", 0.95f, p.bigSiege ? 0.76f : 0.84f);
                            Game2DSfx.Play("crit_axe", 0.86f, p.bigSiege ? 0.78f : 0.85f);
                            _supLastHitSfxU = _clockU;

                            _flashE = Mathf.Max(_flashE, 0.88f);
                            _shake = Mathf.Max(_shake, p.bigSiege ? 3.6f : 3.2f);
                            _guiShake = Mathf.Max(_guiShake, p.bigSiege ? 0.80f : 0.60f);
                            _freeze = Mathf.Max(_freeze, p.bigSiege ? 0.070f : 0.055f);
                            TriggerRecoil(true);
                            SpawnHeavyCannonImpact(p.tx, p.ty, p.bigSiege);
                        }
                        else if (p.kind == SupportShotKind.Aftershock)
                        {
                            if (_clockU - _supLastHitSfxU >= SupSfxThrottleSec)
                            {
                                Game2DSfx.Play("flare_burst", p.isIncendiary ? 0.68f : 0.55f, p.isIncendiary ? 1.18f : 0.92f);
                                if (!p.isIncendiary) Game2DSfx.Play("hit_axe", 0.82f, 0.94f);
                                _supLastHitSfxU = _clockU;
                            }

                            if (p.isIncendiary)
                            {
                                _flashE = Mathf.Max(_flashE, 0.52f);
                                _shake = Mathf.Max(_shake, 1.2f);
                                TriggerRecoil(false);
                                SpawnNapalmImpact(p.tx, p.ty);
                            }
                            else
                            {
                                _flashE = Mathf.Max(_flashE, 0.74f);
                                _shake = Mathf.Max(_shake, 2.0f);
                                _guiShake = Mathf.Max(_guiShake, 0.42f);
                                TriggerRecoil(true);
                                SpawnMortarImpact(p.tx, p.ty);
                            }
                        }
                        else
                        {
                            if (_clockU - _supLastHitSfxU >= SupSfxThrottleSec || p.isFinisher)
                            {
                                float pitch = Mathf.Clamp(1.22f + _supLandedCount * 0.0022f, 1.22f, 1.52f);
                                float vol = p.isFinisher ? 0.68f : (_supLandedCount > 24 ? 0.46f : 0.60f);
                                Game2DSfx.Play("hit_slash", vol, pitch);
                                _supLastHitSfxU = _clockU;
                            }
                            _flashE = Mathf.Max(_flashE, p.isFinisher ? 0.65f : 0.34f);
                            _shake = Mathf.Max(_shake, p.isFinisher ? 1.6f : (_supOverdrive ? 0.70f : 0.42f));
                            if (p.isFinisher)
                            {
                                _freeze = Mathf.Max(_freeze, 0.040f);
                                TriggerRecoil(true);
                            }
                            else if (_recoilT < 0f)
                            {
                                TriggerRecoil(false);
                            }
                        }
                    }
                    else if (p.dodged)
                    {
                        _supMissCount++;
                        _supLastMissT = _t;
                        if (_clockU - _supLastMissSfxU >= 0.11f)
                        {
                            Game2DSfx.Play("slash_swing", 0.24f, 1.72f);
                            _supLastMissSfxU = _clockU;
                        }
                    }

                    // 矢の 2×2 着弾十字閃光 (arrow_glints) ＆ 青白火花 (arrow_sparks) — 回避弾は抑止
                    if (p.kind == SupportShotKind.Arrow && !p.dodged)
                    {
                        SpawnArrowImpact(p.tx, p.ty, p.shotCount > 0, p.isFinisher);
                    }

                    if (p.isFinisher && _supFinisherLandedT < 0f)
                        _supFinisherLandedT = _t;
                }
            }

            if (!_supFinalAmmoApplied && _t >= _supMaxImpact + 0.02f)
            {
                _supFinalAmmoApplied = true;
                if (_supFinalAmmoAfterVolley >= 0 && _supFinalAmmoAfterVolley != _supAmmoCur)
                {
                    _supAmmoFlash = 0.85f;
                    _supAmmoCur = _supFinalAmmoAfterVolley;
                    _supLiveGauges.quiver = (byte)Mathf.Clamp(_supAmmoCur, 0, SupportCore.BottomlessAmmoCost);
                }
            }

            // 5. 全パーティクル進行 (in-place コンパクション・GC ゼロ)
            if (dt > 0f)
            {
                StepSupportParticles(dt);
            }

            if (_t >= _supEndAt)
            {
                FlushSupportVolley();
                _phase = _ehp <= 0 ? Phase.Dying : Phase.Idle;
                _t = 0f;
            }
        }

        private void SpawnHeavyCannonImpact(float tx, float ty, bool bigSiege)
        {
            // 1. 放射状爆炎球クラスター (通常 11 個 = 1 core + 10 radial / 大攻城 14 個 = 1 core + 13 radial、life 0.18..0.24s)
            if (_supBlastBallCount < _supBlastBalls.Length)
            {
                _supBlastBalls[_supBlastBallCount++] = new SupBlastBall
                {
                    x = tx,
                    y = ty - 18f,
                    vx = 0f,
                    vy = -22f,
                    r0 = bigSiege ? 14.5f : 13.0f,
                    r1 = bigSiege ? 25.0f : 22.0f,
                    delay = 0f,
                    t = 0f,
                    life = 0.19f,
                    core = true,
                };
            }
            int radialCount = bigSiege ? 13 : 10;
            float rScale = bigSiege ? 1.15f : 1.0f;
            for (int fb = 0; fb < radialCount; fb++)
            {
                if (_supBlastBallCount >= _supBlastBalls.Length) break;
                float frac = radialCount <= 1 ? 0.5f : (fb / (float)(radialCount - 1));
                float ang = -Mathf.PI * (0.04f + 0.92f * frac) + SupRng(-0.08f, 0.08f);
                float spd = SupRng(115f, 210f) * rScale;
                _supBlastBalls[_supBlastBallCount++] = new SupBlastBall
                {
                    x = tx + Mathf.Cos(ang) * SupRng(10f, 22f),
                    y = ty - 8f + Mathf.Sin(ang) * SupRng(6f, 18f),
                    vx = Mathf.Cos(ang) * spd,
                    vy = Mathf.Sin(ang) * spd - 24f,
                    r0 = 6.0f * rScale,
                    r1 = SupRng(10.5f, 14.5f) * rScale,
                    delay = (fb % 3) * 0.008f,
                    t = 0f,
                    life = SupRng(0.18f, 0.24f),
                    core = false,
                };
            }

            // 2. 暖色衝撃波リング 2 本
            if (_supShockRingCount < _supShockRings.Length)
            {
                _supShockRings[_supShockRingCount++] = new SupShockRing
                {
                    x = tx,
                    y = FLOOR - 2f,
                    rx0 = 10f,
                    rx1 = bigSiege ? 76f : 66f,
                    ry0 = 3f,
                    ry1 = bigSiege ? 16f : 14f,
                    warm = true,
                    t = 0f,
                    life = 0.22f,
                };
            }
            if (_supShockRingCount < _supShockRings.Length)
            {
                _supShockRings[_supShockRingCount++] = new SupShockRing
                {
                    x = tx,
                    y = ty - 10f,
                    rx0 = 5f,
                    rx1 = bigSiege ? 36f : 30f,
                    ry0 = 5f,
                    ry1 = bigSiege ? 32f : 26f,
                    warm = true,
                    t = 0f,
                    life = 0.16f,
                };
            }

            // 3. 赤熱破片 (warm = true)
            int debN = bigSiege ? 18 : 14;
            for (int d = 0; d < debN; d++)
            {
                if (_supRockDebrisCount >= _supRockDebris.Length) break;
                float dx = SupRng(-1f, 1f) * (bigSiege ? 118f : 105f);
                _supRockDebris[_supRockDebrisCount++] = new SupRockDebris
                {
                    x = tx + dx * 0.25f,
                    y = FLOOR - 2f,
                    vx = dx * 1.7f,
                    vy = -(175f + SupRng(0f, 210f)),
                    warm = true,
                    t = 0f,
                    life = 0.30f,
                };
            }
        }

        private void SpawnMortarImpact(float tx, float ty)
        {
            // 徹甲弾: 火炎爆発ゼロ・硬質衝撃波リング 2 本 (warm = false) ＋ RAMP_EARTH 土煙 8 個 ＋ 岩破片
            float byM = Mathf.Min(FLOOR, ty + 4f);
            if (_supShockRingCount < _supShockRings.Length)
            {
                _supShockRings[_supShockRingCount++] = new SupShockRing
                {
                    x = tx, y = byM, rx0 = 3.5f, rx1 = 28.0f, ry0 = 1.5f, ry1 = 7.0f, warm = false, t = 0f, life = 0.20f
                };
            }
            if (_supShockRingCount < _supShockRings.Length)
            {
                _supShockRings[_supShockRingCount++] = new SupShockRing
                {
                    x = tx, y = byM - 6f, rx0 = 2.0f, rx1 = 13.5f, ry0 = 2.0f, ry1 = 13.5f, warm = false, t = 0f, life = 0.12f
                };
            }
            for (int dp = 0; dp < 8; dp++)
            {
                if (_supDustPuffCount >= _supDustPuffs.Length) break;
                float side = dp < 4 ? -1f : 1f;
                float kOut = ((dp % 4) + 1) / 4f;
                _supDustPuffs[_supDustPuffCount++] = new SupDustPuff
                {
                    x = tx + side * (5f + kOut * 16f),
                    y = byM - SupRng(0f, 4f),
                    vx = side * (38f + kOut * 78f) + SupRng(-8f, 8f),
                    vy = -SupRng(14f, 42f),
                    r0 = 3.0f,
                    r1 = SupRng(5.2f, 7.8f),
                    bright = (dp & 1) == 0,
                    t = 0f,
                    life = SupRng(0.26f, 0.36f),
                };
            }
            for (int d = 0; d < 9; d++)
            {
                if (_supRockDebrisCount >= _supRockDebris.Length) break;
                float dx = SupRng(-1f, 1f) * 80f;
                _supRockDebris[_supRockDebrisCount++] = new SupRockDebris
                {
                    x = tx + dx * 0.2f,
                    y = byM,
                    vx = dx * 1.5f,
                    vy = -(140f + SupRng(0f, 160f)),
                    warm = false,
                    t = 0f,
                    life = 0.36f,
                };
            }
        }

        private void SpawnNapalmImpact(float tx, float ty)
        {
            // 焼夷散弾: 燃焼ナパームプール ＋ 5層温度分布 4 炎舌 ＋ ちぎれ炎塊パフ 4 個 (life = 0.46s) ＋ 点火小火花 4 粒
            if (_supNapalmFireCount < _supNapalmFires.Length)
            {
                _supNapalmFires[_supNapalmFireCount++] = new SupNapalmFire
                {
                    cx = tx,
                    baseY = Mathf.Min(FLOOR + 2f, ty + 6f),
                    seed = (int)(Mathf.Abs(tx) * 7f) + (++_supNapalmSeedSeq) * 13 + 1,
                    t = 0f,
                    life = 0.46f,
                };
            }
            for (int sp = 0; sp < 4; sp++)
            {
                if (_supRockDebrisCount >= _supRockDebris.Length) break;
                float dx = SupRng(-36f, 36f);
                _supRockDebris[_supRockDebrisCount++] = new SupRockDebris
                {
                    x = tx + dx * 0.2f,
                    y = ty,
                    vx = dx * 1.3f,
                    vy = -SupRng(110f, 210f),
                    warm = true,
                    t = 0f,
                    life = 0.32f,
                };
            }
        }

        private void SpawnArrowImpact(float tx, float ty, bool isPrimary, bool isFin)
        {
            if ((isPrimary || (_supArrowGlintCount < 22 && SupRng01() < 0.60f)) && _supArrowGlintCount < _supArrowGlints.Length)
            {
                _supArrowGlints[_supArrowGlintCount++] = new SupArrowGlint
                {
                    x = tx, y = ty, big = isPrimary, t = 0f, life = 0.070f
                };
            }
            if (_supArrowSparkCount < 76)
            {
                int nSp = isPrimary ? (isFin ? 5 : 3) : (SupRng01() < 0.70f ? 1 : 0);
                for (int s = 0; s < nSp && _supArrowSparkCount < 76; s++)
                {
                    float ang = SupRng(-Mathf.PI * 0.95f, -Mathf.PI * 0.05f);
                    float spd = SupRng(90f, isFin ? 185f : 155f);
                    _supArrowSparks[_supArrowSparkCount++] = new SupArrowSpark
                    {
                        x = tx + SupRng(-2f, 2f),
                        y = ty + SupRng(-2f, 2f),
                        vx = Mathf.Cos(ang) * spd,
                        vy = Mathf.Sin(ang) * spd - 22f,
                        t = 0f,
                        life = SupRng(0.15f, 0.23f),
                    };
                }
            }
        }

        private void StepSupportParticles(float stepDt)
        {
            int w = 0;
            for (int i = 0; i < _supLaunchMoteCount; i++)
            {
                var lp = _supLaunchMotes[i];
                float prevT = lp.t;
                lp.t += stepDt;
                if (lp.t > 0f)
                {
                    float dtEff = prevT >= 0f ? stepDt : lp.t;
                    lp.x += lp.vx * dtEff;
                    lp.y += lp.vy * dtEff;
                }
                if (lp.t < lp.life && lp.y > -24f)
                    _supLaunchMotes[w++] = lp;
            }
            _supLaunchMoteCount = w;

            w = 0;
            float drag20 = Mathf.Max(0f, 1f - 2.0f * stepDt);
            for (int i = 0; i < _supTrailMoteCount; i++)
            {
                var tm = _supTrailMotes[i];
                tm.t += stepDt;
                tm.x += tm.vx * stepDt;
                tm.y += tm.vy * stepDt;
                tm.vx *= drag20;
                if (tm.t < tm.life)
                    _supTrailMotes[w++] = tm;
            }
            _supTrailMoteCount = w;

            w = 0;
            float drag30 = Mathf.Max(0f, 1f - 3.0f * stepDt);
            float drag25 = Mathf.Max(0f, 1f - 2.5f * stepDt);
            for (int i = 0; i < _supBlastBallCount; i++)
            {
                var bb = _supBlastBalls[i];
                bb.t += stepDt;
                if (bb.t > bb.delay)
                {
                    bb.x += bb.vx * stepDt;
                    bb.y += bb.vy * stepDt;
                    bb.vx *= drag30;
                    bb.vy *= drag25;
                }
                if (bb.t < bb.delay + bb.life)
                    _supBlastBalls[w++] = bb;
            }
            _supBlastBallCount = w;

            w = 0;
            float drag36 = Mathf.Max(0f, 1f - 3.6f * stepDt);
            for (int i = 0; i < _supDustPuffCount; i++)
            {
                var dp = _supDustPuffs[i];
                dp.t += stepDt;
                dp.x += dp.vx * stepDt;
                dp.y += dp.vy * stepDt;
                dp.vx *= drag36;
                dp.vy *= drag30;
                if (dp.t < dp.life)
                    _supDustPuffs[w++] = dp;
            }
            _supDustPuffCount = w;

            w = 0;
            for (int i = 0; i < _supNapalmFireCount; i++)
            {
                var nf = _supNapalmFires[i];
                nf.t += stepDt;
                if (nf.t < nf.life)
                    _supNapalmFires[w++] = nf;
            }
            _supNapalmFireCount = w;

            w = 0;
            for (int i = 0; i < _supShockRingCount; i++)
            {
                var sr = _supShockRings[i];
                sr.t += stepDt;
                if (sr.t < sr.life)
                    _supShockRings[w++] = sr;
            }
            _supShockRingCount = w;

            w = 0;
            for (int i = 0; i < _supRockDebrisCount; i++)
            {
                var rd = _supRockDebris[i];
                rd.t += stepDt;
                rd.x += rd.vx * stepDt;
                rd.y += rd.vy * stepDt;
                rd.vy += 640f * stepDt;
                if (rd.y > FLOOR)
                {
                    rd.y = FLOOR;
                    rd.vy *= -0.32f;
                    rd.vx *= 0.62f;
                }
                if (rd.t < rd.life)
                    _supRockDebris[w++] = rd;
            }
            _supRockDebrisCount = w;

            w = 0;
            for (int i = 0; i < _supArrowGlintCount; i++)
            {
                var ag = _supArrowGlints[i];
                ag.t += stepDt;
                if (ag.t < ag.life)
                    _supArrowGlints[w++] = ag;
            }
            _supArrowGlintCount = w;

            w = 0;
            float drag22 = Mathf.Max(0f, 1f - 2.2f * stepDt);
            for (int i = 0; i < _supArrowSparkCount; i++)
            {
                var asp = _supArrowSparks[i];
                asp.t += stepDt;
                asp.x += asp.vx * stepDt;
                asp.y += asp.vy * stepDt;
                asp.vy += 380f * stepDt;
                asp.vx *= drag22;
                if (asp.t < asp.life)
                    _supArrowSparks[w++] = asp;
            }
            _supArrowSparkCount = w;
        }

        // =====================================================================
        //  描画 1: 舞台エフェクト層 (敵の上・HPバー/UI の奥)
        // =====================================================================

        private static void EvalSupSkyDrop(in SupProj p, float u, out float x, out float y)
        {
            float ug = u * (0.72f + 0.28f * u);
            x = p.x0 + (p.tx - p.x0) * ug;
            y = p.y0 + (p.ty - p.y0) * ug - p.arcH * 4f * u * (1f - u);
        }

        private void DrawSupportEffects()
        {
            if (_phase != Phase.Support || !_supInited) return;

            _supGridEarth.Clear();
            _supGridWarm.Clear();
            _supGridCyan.Clear();

            // 砲火系の上空暖色照り返し (sky_cyan の天井パッチは出さない)
            if (_supSkyFire > 0.04f)
                _supGridWarm.AddGlowDisc((EX - 12f) * 0.5f, 0f, 60f, _supSkyFire * 0.62f, 0.60f);

            // (A) 焼夷散弾ナパーム炎
            for (int i = 0; i < _supNapalmFireCount; i++)
            {
                ref var nf = ref _supNapalmFires[i];
                DrawSupNapalmFire2x(_supGridWarm, nf.cx, nf.baseY, nf.t, nf.life, nf.seed);
            }

            // (B) 重砲撃 放射状爆炎球クラスター
            for (int i = 0; i < _supBlastBallCount; i++)
            {
                ref var bb = ref _supBlastBalls[i];
                if (bb.t < bb.delay) continue;
                float u = (bb.t - bb.delay) / bb.life;
                float rad = bb.r0 + (bb.r1 - bb.r0) * (1f - (1f - u) * (1f - u));
                float gxB = bb.x * 0.5f, gyB = bb.y * 0.5f;
                if (bb.core && u < 0.48f)
                {
                    _supGridWarm.FillBlob(gxB, gyB, rad, 1.0f, 0.58f, 1.0f - u * 0.35f, 0.18f);
                }
                else
                {
                    float inH = Mathf.Max(0.08f, 1.0f - u * 1.02f);
                    float outH = Mathf.Max(0f, 0.64f - u * 0.80f);
                    float cov = u < 0.65f ? 1.0f : Mathf.Max(0f, (1.0f - u) / 0.35f);
                    _supGridWarm.FillBlob(gxB, gyB, rad, inH, outH, cov, 0.20f);
                }
            }

            // (C) 徹甲弾 土煙クラスター (RAMP_EARTH)
            for (int i = 0; i < _supDustPuffCount; i++)
            {
                ref var dp = ref _supDustPuffs[i];
                float u = dp.t / dp.life;
                float rad = dp.r0 + (dp.r1 - dp.r0) * (1f - (1f - u) * (1f - u));
                float fade = 1f - u * 0.45f;
                float inH = (dp.bright ? 0.86f : 0.60f) * fade;
                float outH = (dp.bright ? 0.44f : 0.26f) * fade;
                float cov = u < 0.58f ? 1.0f : Mathf.Max(0f, (1.0f - u) / 0.42f);
                _supGridEarth.FillBlob(dp.x * 0.5f, dp.y * 0.5f, rad, inH, outH, cov, 0.20f);
            }

            // (D) 衝撃波リング
            for (int i = 0; i < _supShockRingCount; i++)
            {
                ref var sr = ref _supShockRings[i];
                float u = sr.t / sr.life;
                float ease = 1f - (1f - u) * (1f - u);
                float rx = sr.rx0 + (sr.rx1 - sr.rx0) * ease;
                float ry = sr.ry0 + (sr.ry1 - sr.ry0) * ease;
                float gcx = sr.x * 0.5f, gcy = sr.y * 0.5f;
                var tgtG = sr.warm ? _supGridWarm : _supGridEarth;
                int steps = Mathf.Max(24, (int)(rx * 4.5f));
                float cov = Mathf.Max(0f, 1f - u * 0.95f);
                float hv = Mathf.Max(0.35f, 1f - u * 0.65f);
                float stepAng = (Mathf.PI * 2f) / steps;
                for (int si = 0; si < steps; si++)
                {
                    float ang = si * stepAng;
                    int gx = Mathf.RoundToInt(gcx + Mathf.Cos(ang) * rx);
                    int gy = Mathf.RoundToInt(gcy + Mathf.Sin(ang) * ry);
                    tgtG.PutDot(gx, gy, hv, cov);
                }
            }

            // (E) 2×2 岩片・赤熱破片
            for (int i = 0; i < _supRockDebrisCount; i++)
            {
                ref var rd = ref _supRockDebris[i];
                float u = rd.t / rd.life;
                int gx = Mathf.RoundToInt(rd.x * 0.5f);
                int gy = Mathf.RoundToInt(rd.y * 0.5f);
                var tgtG = rd.warm ? _supGridWarm : _supGridEarth;
                float hv = rd.warm ? Mathf.Max(0.25f, 0.95f - u * 0.65f) : 0.65f;
                float cov = u < 0.7f ? 1f : Mathf.Max(0f, (1f - u) / 0.3f);
                tgtG.PutDot(gx, gy, hv, cov);
            }

            // (F) 砲弾軌道残り火リボン (trail_motes)
            for (int i = 0; i < _supTrailMoteCount; i++)
            {
                ref var tm = ref _supTrailMotes[i];
                float u = tm.t / tm.life;
                int gx = Mathf.RoundToInt(tm.x * 0.5f);
                int gy = Mathf.RoundToInt(tm.y * 0.5f);
                float hv = Mathf.Max(0.05f, 0.95f - u * 0.90f);
                float cov = Mathf.Max(0f, 1f - u * 0.92f);
                _supGridWarm.PutDot(gx, gy, hv, cov, 0.35f * (1f - u));
                if (tm.big && u < 0.45f)
                    _supGridWarm.PutDot(gx + 1, gy, hv * 0.8f, cov * 0.85f);
            }

            // (F2) 矢の 2×2 着弾十字閃光・青白火花 (RAMP_CYAN)
            for (int i = 0; i < _supArrowGlintCount; i++)
            {
                ref var ag = ref _supArrowGlints[i];
                float u = ag.t / ag.life;
                int gx = Mathf.RoundToInt(ag.x * 0.5f);
                int gy = Mathf.RoundToInt(ag.y * 0.5f);
                _supGridCyan.PutDot(gx, gy, 1.0f, 1.0f);
                if (ag.big && u < 0.55f)
                {
                    _supGridCyan.PutDot(gx - 1, gy, 0.72f, 0.88f);
                    _supGridCyan.PutDot(gx + 1, gy, 0.72f, 0.88f);
                    _supGridCyan.PutDot(gx, gy - 1, 0.72f, 0.88f);
                    _supGridCyan.PutDot(gx, gy + 1, 0.72f, 0.88f);
                }
            }

            for (int i = 0; i < _supArrowSparkCount; i++)
            {
                ref var asp = ref _supArrowSparks[i];
                float u = asp.t / asp.life;
                int gx = Mathf.RoundToInt(asp.x * 0.5f);
                int gy = Mathf.RoundToInt(asp.y * 0.5f);
                float hv = u < 0.32f ? 1.0f : (u < 0.68f ? 0.78f : 0.55f);
                float cov = u < 0.72f ? 1.0f : Mathf.Max(0.22f, (1f - u) / 0.28f);
                _supGridCyan.PutRim(gx, gy);
                _supGridCyan.PutDot(gx, gy, hv, cov);
                if (u < 0.55f)
                {
                    int txs = Mathf.RoundToInt((asp.x - asp.vx * 0.012f) * 0.5f);
                    int tys = Mathf.RoundToInt((asp.y - asp.vy * 0.012f) * 0.5f);
                    if (txs != gx || tys != gy)
                        _supGridCyan.PutDot(txs, tys, 0.58f, cov * 0.75f);
                }
            }

            // (G) 砲弾飛翔体コメット尾 (黒フチなし + 着弾後 0.075s 自然収縮 / 回避弾は透過通過フェード)
            for (int i = 0; i < _supProjCount; i++)
            {
                ref var p = ref _supProjs[i];
                if (_t < p.launchAt || p.kind == SupportShotKind.Arrow) continue;
                var cKind = p.kind == SupportShotKind.HeavyCannon
                    ? SupCometKind.Heavy
                    : (p.isIncendiary ? SupCometKind.Scatter : SupCometKind.Mortar);

                if (!p.landedDone)
                {
                    float dur = Mathf.Max(0.01f, p.impactAt - p.launchAt);
                    float u = Cl((_t - p.launchAt) / dur, 0f, 1f);
                    EvalSupSkyDrop(in p, u, out float hx, out float hy);
                    EvalSupSkyDrop(in p, Mathf.Max(0f, u - 0.08f), out float px0, out float py0);
                    float dxV = hx - px0, dyV = hy - py0;
                    float vl = Mathf.Max(0.001f, Mathf.Sqrt(dxV * dxV + dyV * dyV));
                    float ts = p.dodged ? 0.55f : 1.0f;
                    float cs = p.dodged ? 0.45f : 1.0f;
                    DrawSupComet2x(_supGridWarm, hx, hy, dxV / vl, dyV / vl, cKind, ts, _t, cs);
                }
                else if (p.dodged && _t - p.impactAt < 0.095f)
                {
                    float postU = (_t - p.impactAt) / 0.095f;
                    EvalSupSkyDrop(in p, 0.92f, out float px0, out float py0);
                    float dxV = p.tx - px0, dyV = p.ty - py0;
                    float vl = Mathf.Max(0.001f, Mathf.Sqrt(dxV * dxV + dyV * dyV));
                    float ux = dxV / vl, uy = dyV / vl;
                    float pass = postU * 26f;
                    float fade = Mathf.Max(0f, 1f - postU);
                    DrawSupComet2x(_supGridWarm, p.tx + ux * pass, p.ty + uy * pass, ux, uy, cKind, Mathf.Max(0.15f, 0.55f * fade), _t, 0.45f * fade);
                }
                else if (!p.dodged && _t - p.impactAt < 0.075f)
                {
                    float postU = (_t - p.impactAt) / 0.075f;
                    EvalSupSkyDrop(in p, 0.92f, out float px0, out float py0);
                    float dxV = p.tx - px0, dyV = p.ty - py0;
                    float vl = Mathf.Max(0.001f, Mathf.Sqrt(dxV * dxV + dyV * dyV));
                    DrawSupComet2x(_supGridWarm, p.tx, p.ty, dxV / vl, dyV / vl, cKind, Mathf.Max(0.15f, 1f - postU), _t);
                }
            }

            // Earth -> Warm -> Cyan の厳密描画順で 2×2 量子化スタンプ
            _supGridEarth.CompositeTo(_c);
            _supGridWarm.CompositeTo(_c);
            _supGridCyan.CompositeTo(_c);

            // 鋭利な 光針A / NEEDLE_FIN を合成後の上にスタンプ（回避弾は半透明透過で敵をすり抜けて消える）
            EnsureNeedleSprites();
            for (int i = 0; i < _supProjCount; i++)
            {
                ref var p = ref _supProjs[i];
                if (p.kind != SupportShotKind.Arrow || _t < p.launchAt) continue;
                var spr = p.isFinisher ? _supNeedleFin : _supNeedleA;
                if (!p.landedDone)
                {
                    float dur = Mathf.Max(0.01f, p.impactAt - p.launchAt);
                    float u = Cl((_t - p.launchAt) / dur, 0f, 1f);
                    EvalSupSkyDrop(in p, u, out float hx, out float hy);
                    StampNeedleBlend(spr, Mathf.RoundToInt(hx) - (spr.w - 2), Mathf.RoundToInt(hy) - (spr.h - 1), p.dodged ? 0.48f : 1f);
                }
                else if (p.dodged && _t - p.impactAt < 0.085f)
                {
                    float postU = (_t - p.impactAt) / 0.085f;
                    float hx = p.tx + (p.tx - p.x0) * (postU * 0.22f);
                    float hy = p.ty + (p.ty - p.y0) * (postU * 0.22f);
                    StampNeedleBlend(spr, Mathf.RoundToInt(hx) - (spr.w - 2), Mathf.RoundToInt(hy) - (spr.h - 1), 0.48f * (1f - postU));
                }
            }
        }

        private static void DrawSupComet2x(
            LcdGrid2x grid, float hx, float hy, float ux, float uy, SupCometKind kind, float tailScale, float tSim, float covScale = 1f)
        {
            float ghx = hx * 0.5f, ghy = hy * 0.5f;
            float headR, tailLen;
            if (kind == SupCometKind.Heavy)
            {
                headR = 3.2f;
                tailLen = 48.0f * tailScale;
            }
            else if (kind == SupCometKind.Mortar)
            {
                headR = 2.1f;
                tailLen = 35.0f * tailScale;
            }
            else
            {
                headR = 1.5f;
                tailLen = 22.0f * tailScale;
            }

            float txEnd = ghx - ux * tailLen;
            float tyEnd = ghy - uy * tailLen;
            int pad = Mathf.CeilToInt(headR + 3f);
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ghx, txEnd)) - pad);
            int x1 = Mathf.Min(SupGW - 1, Mathf.CeilToInt(Mathf.Max(ghx, txEnd)) + pad);
            int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ghy, tyEnd)) - pad);
            int y1 = Mathf.Min(SupGH - 1, Mathf.CeilToInt(Mathf.Max(ghy, tyEnd)) + pad);
            float pxU = -uy, pyU = ux;

            if (tailLen > 0.1f)
            {
                for (int gy = y0; gy <= y1; gy++)
                {
                    float dy = ghy - (gy + 0.5f);
                    for (int gx = x0; gx <= x1; gx++)
                    {
                        float dx = ghx - (gx + 0.5f);
                        float s = dx * ux + dy * uy;
                        if (s < -0.5f || s > tailLen) continue;
                        float t = Mathf.Max(0f, s / tailLen);
                        float wave = SupVNoise(s * 0.38f - tSim * 26f, 11) * (0.95f * t);
                        float perp = Mathf.Abs((dx * pxU + dy * pyU) - wave);
                        float jit = SupVNoise(s * 0.75f - tSim * 32f, 23) * 0.35f * t;
                        float outerR = Mathf.Max(0.25f, headR * Mathf.Pow(1f - t, 0.88f) + 0.35f * (1f - t) + jit);
                        if (perp > outerR) continue;

                        float rU = perp / Mathf.Max(0.25f, outerR);
                        float hAxial = Mathf.Pow(1f - t, 0.95f);
                        float hRad = 1f - Mathf.Pow(rU, 1.45f);
                        float heatV = hAxial * (0.25f + 0.75f * hRad);
                        if (t < 0.24f && rU < 0.45f && heatV < 0.92f) heatV = 0.92f;
                        float covV = Mathf.Min(1f, Mathf.Pow(1f - t, 0.85f) * (1.15f - 0.55f * rU)) * covScale;
                        grid.PutDot(gx, gy, heatV, covV, 0.45f * (1f - t) * covScale);
                    }
                }
            }

            grid.AddGlowDisc(ghx, ghy, headR + 2.6f, 0.72f * covScale, 0.55f);
            grid.FillBlob(ghx, ghy, headR, 1.0f, 0.52f, covScale, 0.22f);
            grid.FillBlob(ghx + ux * 0.4f, ghy + uy * 0.4f, Mathf.Max(0.9f, headR * 0.55f), 1.0f, 0.92f, covScale, 0.10f);
        }

        private static void DrawSupNapalmFire2x(LcdGrid2x grid, float cx480, float baseY480, float age, float life, int seed)
        {
            float u = age / life;
            if (u < 0f || u >= 1f) return;
            float gcx = cx480 * 0.5f;
            float gby = baseY480 * 0.5f;

            float erupt;
            if (u < 0.14f)
            {
                float k = 1f - u / 0.14f;
                erupt = 1f - k * k * k;
            }
            else if (u < 0.62f)
            {
                erupt = 1f + 0.08f * SupVNoise(age * 16f, seed);
            }
            else
            {
                erupt = Mathf.Max(0f, 1f - Mathf.Pow((u - 0.62f) / 0.38f, 1.35f));
            }

            // 1. 地面に広がる燃焼ナパームプール
            float poolHw = (7.5f + 2.0f * Mathf.Min(1f, u * 4f)) * (1f - Mathf.Max(0f, (u - 0.72f) / 0.28f) * 0.6f);
            int hwCeil = Mathf.CeilToInt(poolHw);
            for (int dxI = -hwCeil; dxI <= hwCeil; dxI++)
            {
                float qx = Mathf.Abs(dxI) / Mathf.Max(1f, poolHw);
                if (qx > 1f) continue;
                float lickH = (2.4f * (1f - qx * qx) + 1.1f * Mathf.Max(0f, SupVNoise(dxI * 0.6f - age * 22f, seed + 3))) * erupt;
                int rCeil = Mathf.CeilToInt(lickH);
                int gx = Mathf.RoundToInt(gcx + dxI);
                for (int r = 0; r <= rCeil; r++)
                {
                    float hv = (0.82f - 0.45f * qx - 0.18f * r) * Mathf.Min(1f, 1.25f - u * 0.55f);
                    grid.PutDot(gx, Mathf.RoundToInt(gby - r), hv, 0.95f);
                }
            }

            grid.AddGlowDisc(gcx, gby - 9.0f * erupt, 12.0f * erupt + 2.0f, 0.58f * erupt, 0.45f);

            // 2. BIG_LAYERS 5層温度分布を持つ非対称 S字うねりの炎舌 4 本
            float coolShift = Mathf.Max(0f, (u - 0.55f) / 0.45f) * 0.32f;
            for (int ti = 0; ti < SupNapalmTongues.Length; ti++)
            {
                var tg = SupNapalmTongues[ti];
                int tSeed = seed * 13 + tg.seedOff;
                float hCur = tg.hMax * erupt * (0.88f + 0.14f * SupVNoise(age * 11f, tSeed));
                float wCur = tg.wBase * (0.75f + 0.25f * erupt);
                if (hCur < 1.5f) continue;

                float slowWander = SupVNoise(age * 6f, tSeed + 9);
                for (int li = 0; li < SupBigLayers.Length; li++)
                {
                    var ly = SupBigLayers[li];
                    float L = hCur * ly.lh;
                    float effHeat = Mathf.Max(0f, ly.heat - coolShift);
                    int rMax = Mathf.CeilToInt(L);
                    float invL = 1f / Mathf.Max(1f, L);
                    for (int rI = 0; rI <= rMax; rI++)
                    {
                        float v = Mathf.Min(1f, rI * invL);
                        float waveLick = SupVNoise(rI * 0.34f - age * 28f, tSeed + 5);
                        float pinch = 1f + 0.38f * waveLick * (0.3f + 0.7f * v);
                        float footSwell = Mathf.Min(1f, (rI + 1.4f) / 3f);
                        float half = wCur * ly.lw * Mathf.Pow(Mathf.Max(0f, 1f - v), 0.72f) * footSwell * pinch;
                        if (half < 0.32f) continue;

                        float sCurve = tg.sway * Mathf.Pow(v, 1.5f) * slowWander
                                     + SupVNoise(rI * 0.22f - age * 24f, tSeed + 11) * (2.4f * v);
                        float cxRow = gcx + tg.ox + sCurve;
                        int gy = Mathf.RoundToInt(gby - rI);
                        int gx0 = Mathf.RoundToInt(cxRow - half);
                        int gx1 = Mathf.RoundToInt(cxRow + half);
                        float cov = v < 0.78f ? 0.96f : Mathf.Max(0.35f, 1f - (v - 0.78f) / 0.25f);
                        for (int gx = gx0; gx <= gx1; gx++)
                            grid.PutDot(gx, gy, effHeat, cov);
                    }
                }
            }

            // 3. 頂部からちぎれて上昇しながら冷える炎塊パフ 4 個
            for (int pI = 0; pI < 4; pI++)
            {
                int pSeed = seed * 29 + pI * 7;
                float rawPh = age * 3.4f + pI * 0.27f;
                float phase = rawPh - Mathf.Floor(rawPh);
                if (u > 0.82f && phase < 0.35f) continue;

                float pyG = gby - (14f + phase * 22f) * Mathf.Max(0.45f, erupt);
                float pxG = gcx + SupVNoise(pI * 3.1f, pSeed) * 5f + Mathf.Sin(age * 14f + pI * 2f) * 2.2f;
                float pRad = Mathf.Max(0.7f, 2.3f * (1f - phase * 0.72f) * erupt);
                float pHeat = Mathf.Max(0.05f, (0.78f - phase * 0.68f) - coolShift * 0.5f);
                float pCov = Mathf.Max(0f, (1f - Mathf.Pow(phase, 1.4f)) * Mathf.Min(1f, (1f - u) * 2.8f));
                if (pCov > 0.12f)
                    grid.FillBlob(pxG, pyG, pRad, pHeat, Mathf.Max(0f, pHeat - 0.32f), pCov, 0.45f);
            }
        }

        // =====================================================================
        //  描画 2: UI / 打ち上げ粒子 / ボックス無し `XXXX  nnnHIT!` カウンタ
        // =====================================================================

        private void ComputeSupportShake(out int sx, out int sy)
        {
            if (_shake > 0.15f)
            {
                float ang = _supShakeStep * 2.4f;
                // 2px 偶数単位スナップ (2×2 アートドット格子を絶対に半ドットずらさない)
                sx = Mathf.RoundToInt(Mathf.Cos(ang) * _shake * 0.5f) * 2;
                sy = Mathf.RoundToInt(Mathf.Sin(ang * 1.3f) * _shake * 0.5f) * 2;
            }
            else
            {
                sx = 0;
                sy = 0;
            }
        }

        private void DrawSupportOverlay(Game2DBattleLcd lcd)
        {
            if (_phase != Phase.Support || !_supInited || _comboUiActive) return;

            _supUiDark = LcdDark;
            bool handStowed = !SimDriven || lcd == null || lcd.IsHandStowing;

            // 1. 左側コンパクト・ライブ装填プレート (x=16, y=86)
            if (handStowed && _supUiDark > 0.02f)
            {
                DrawSupportLiveAmmoPlate();
                DrawSupportRelayDock();
            }

            // 2. スロット上端から画面上端外へ突き抜ける 2×2 打ち上げ粒子
            if (_supLaunchMoteCount > 0)
            {
                _supGridLpWarm.Clear();
                _supGridLpCyan.Clear();
                for (int i = 0; i < _supLaunchMoteCount; i++)
                {
                    ref var lp = ref _supLaunchMotes[i];
                    if (lp.t < 0f) continue;
                    var tgt = lp.isFire ? _supGridLpWarm : _supGridLpCyan;
                    int gx = Mathf.RoundToInt(lp.x * 0.5f);
                    int gy = Mathf.RoundToInt(lp.y * 0.5f);

                    // ヘッド周囲の十字 2×2 暗縁
                    tgt.PutRim(gx, gy);
                    tgt.PutRim(gx - 1, gy);
                    tgt.PutRim(gx + 1, gy);
                    tgt.PutRim(gx, gy - 1);
                    tgt.PutRim(gx, gy + 1);

                    // 十字星ヘッド (big) または単ドットヘッド
                    tgt.PutDot(gx, gy, 1.0f, 1.0f);
                    if (lp.big)
                    {
                        tgt.PutDot(gx - 1, gy, 0.72f, 0.92f);
                        tgt.PutDot(gx + 1, gy, 0.72f, 0.92f);
                        tgt.PutDot(gx, gy - 1, 0.72f, 0.92f);
                        tgt.PutDot(gx, gy + 1, 0.72f, 0.92f);
                    }

                    // 5〜6 段尾引き
                    int nWk = lp.isFire ? 6 : 5;
                    for (int st = 1; st <= nWk; st++)
                    {
                        int wx = Mathf.RoundToInt((lp.x - lp.vx * 0.0055f * st) * 0.5f);
                        int wy = Mathf.RoundToInt((lp.y - lp.vy * 0.0055f * st) * 0.5f);
                        float wf = 1f - st / (float)(nWk + 1);
                        tgt.PutDot(wx, wy, 0.25f + 0.60f * wf, 0.35f + 0.65f * wf);
                    }
                }
                _supGridLpWarm.CompositeTo(_c);
                _supGridLpCyan.CompositeTo(_c);
            }

            // 3. ボックス無し `XXXX  nnnHIT!` カウンタ
            DrawSupportBoxlessCounter();
        }

        private void DrawSupportLiveAmmoPlate()
        {
            if (_supAmmoCur != _supCachedAmmoCur || _supAmmoCap != _supCachedAmmoCap)
            {
                _supCachedAmmoCur = _supAmmoCur;
                _supCachedAmmoCap = _supAmmoCap;
                _supCachedAmmoStr = "装填" + _supAmmoCur.ToString(CultureInfo.InvariantCulture) + "/" + _supAmmoCap.ToString(CultureInfo.InvariantCulture);
                _supCachedAmmoW = Game2DJpFont.Width(_supCachedAmmoStr);
            }

            const int rx = 16, ry = 86, rh = 15;
            int rw = Mathf.Max(84, 33 + _supCachedAmmoW + 4);
            Color32 hi = _supAmmoFlash > 0.25f ? SupCyan32 : SupAmmoHi32;
            SupPlate(rx, ry, rw, rh, SupAmmoBody32, hi, SupAmmoLo32, 1);
            SupWell(rx + 4, ry + 4, 26, 6, SupBarEmpty32);

            int fillDots = Mathf.Clamp(Mathf.RoundToInt((_supAmmoCur / (float)Mathf.Max(1, _supAmmoCap)) * 24f), 0, 24);
            if (fillDots > 0)
            {
                Color32 barCol = _supAmmoFlash > 0.4f ? SupWhite32 : (_supAmmoCur >= 3 ? SupGold32 : SupCyan32);
                SupRect(rx + 5, ry + 5, fillDots, 4, barCol);
            }
            Color32 txtCol = _supAmmoFlash > 0.35f ? SupWhite32 : SupGold2_32;
            SupTxt1x(_supCachedAmmoStr, rx + 33, ry + 1, txtCol, outlineRadius: 0);
        }

        private void DrawSupportRelayDock()
        {
            if (_supDockCount <= 0) return;

            Color32 bandHi = _supOverdrive ? SupGold2_32 : SupBandHi32;
            SupPlate(_supDockBx0, SupDockBy0, _supDockBw, SupDockBh, SupBandBg32, bandHi, SupBandLo32, 2);

            int latestSlot = -1;
            float latestT = -10f;
            for (int i = 0; i < _supDockCount; i++)
            {
                float pt = _supDockSlots[i].popTime;
                float dtP = _t - pt;
                if (dtP >= 0f && dtP < 0.16f && pt > latestT)
                {
                    latestT = pt;
                    latestSlot = i;
                }
            }

            for (int idx = 0; idx < _supDockCount; idx++)
            {
                ref var sl = ref _supDockSlots[idx];
                int sx = sl.sx;
                int sy = sl.sy;
                float dtP = _t - sl.popTime;
                bool isAct = dtP >= 0f && dtP < 0.16f;
                int hopY = isAct ? -Mathf.RoundToInt(4f * Mathf.Sin(Mathf.Min(1f, dtP / 0.14f) * Mathf.PI)) : 0;

                Color32 uiCol = sl.isAmmoRole ? SupCyan32 : SupGold2_32;

                SupRect(sx - 1, sy - 1, 22, 22, SupSlotBg32);
                Color32 baseRim = isAct ? (dtP < 0.035f ? SupWhite32 : uiCol) : SupSlotRim32;
                SupFrame1(sx - 1, sy - 1, 22, 22, baseRim);

                float brightK = isAct ? 1.15f : 0.80f;
                float flashW = (isAct && dtP < 0.035f) ? 0.50f : 0f;
                DrawSupSlotTile(in sl, sx, sy + hopY, brightK, flashW);

                if (isAct)
                {
                    SupFrame1(sx - 1, sy + hopY - 1, 22, 22, dtP < 0.035f ? SupWhite32 : uiCol);
                    if (dtP < 0.032f)
                        SupGlint(sx + 10, sy + hopY - 2, 3, SupWhite32, uiCol);
                }

                // 下部 18×2 中継/装填マイクロゲージ
                if (!sl.isOverflow && TryGetSlotGauge(in _supLiveGauges, sl.sourceId, _supAmmoCur, out int gVal, out int gMax, out bool isCyan) && gMax > 0)
                {
                    SupRect(sx + 1, SupDockBy0 + SupDockBh - 4, 18, 2, SupGaugeTrack32);
                    int fw = Mathf.Clamp(Mathf.RoundToInt((gVal / (float)gMax) * 18f), 0, 18);
                    if (fw > 0)
                        SupRect(sx + 1, SupDockBy0 + SupDockBh - 4, fw, 2, isCyan ? SupCyan32 : SupGold32);
                }
            }

            // 〈連射の銀杯〉→〈無尽の矢筒〉シアン中継バトン粒子弧
            for (int i = 0; i < _supBatonCount; i++)
            {
                ref var bt = ref _supBatons[i];
                if (_t < bt.t0 || _t > bt.t1) continue;
                if ((uint)bt.srcSlot >= (uint)_supDockCount || (uint)bt.dstSlot >= (uint)_supDockCount) continue;

                float u = (_t - bt.t0) / Mathf.Max(0.005f, bt.t1 - bt.t0);
                ref var s0 = ref _supDockSlots[bt.srcSlot];
                ref var s1 = ref _supDockSlots[bt.dstSlot];
                float x0 = s0.sx + 10f, y0 = s0.sy + 2f;
                float x1 = s1.sx + 10f, y1 = s1.sy + 2f;
                float mx = (x0 + x1) * 0.5f, my = Mathf.Min(y0, y1) - 10f;
                for (int s = 0; s < 4; s++)
                {
                    float tu = Mathf.Max(0f, u - s * 0.14f);
                    float iu = 1f - tu;
                    int px = Mathf.RoundToInt(iu * iu * x0 + 2f * iu * tu * mx + tu * tu * x1);
                    int py = Mathf.RoundToInt(iu * iu * y0 + 2f * iu * tu * my + tu * tu * y1);
                    int sz = s == 0 ? 3 : 2;
                    Color32 col = s == 0 ? SupWhite32 : SupCyan32;
                    _c.Rect(px - 1, py - 1, sz, sz, SupToCol(col), 1f - s * 0.22f, true);
                }
            }

            // 直近発火スロット 1 箇所の真上に 1 行マイクロポップ (1px 暗縁付き)
            if (latestSlot >= 0)
            {
                ref var sl = ref _supDockSlots[latestSlot];
                if (!string.IsNullOrEmpty(sl.popDelta))
                {
                    float dtP = _t - sl.popTime;
                    Color32 uiCol = sl.isAmmoRole ? SupCyan32 : SupGold2_32;
                    int tw = Game2DJpFont.Width(sl.popDelta);
                    int dyP = -Mathf.RoundToInt(2f * Mathf.Min(1f, dtP / 0.10f));
                    int txL = sl.sx + 10 - tw / 2;
                    int tyL = SupDockBy0 - 15 + dyP;
                    SupTxt1x(sl.popDelta, txL, tyL, dtP < 0.04f ? SupWhite32 : uiCol, outlineRadius: 1);
                }
            }
        }

        private void DrawSupSlotTile(in SupDockSlot sl, int x, int y, float k, float flashWhite)
        {
            SupRect(x, y, 20, 20, SupEdge32);
            if (sl.isOverflow)
            {
                SupRect(x + 1, y + 1, 18, 18, new Color32(28, 44, 72, 255));
                SupFrame1(x + 1, y + 1, 18, 18, flashWhite > 0.1f ? SupWhite32 : SupGold32);
                string lbl = sl.overflowLabel ?? "+1";
                int tw = Game2DJpFont.Width(lbl);
                SupTxt1x(lbl, x + (20 - tw) / 2, y + 4, flashWhite > 0.1f ? SupWhite32 : SupGold2_32, outlineRadius: 0);
                return;
            }

            SupRect(x + 2, y + 2, 16, 16, SupTileInner32);
            if (sl.icon != null)
            {
                SupStampKitSrc(sl.icon, x + 2, y + 2, 16, 16, k, flashWhite);
            }
            else
            {
                int tw = Game2DJpFont.Width(sl.fallbackChar);
                SupTxt1x(sl.fallbackChar, x + 2 + (16 - tw) / 2, y + 4, flashWhite > 0.2f ? SupWhite32 : SupBone32, outlineRadius: 0);
            }

            if (sl.frame != null)
            {
                SupStampKitSrc(sl.frame, x + 1, y + 1, 18, 18, k, flashWhite);
            }
            else
            {
                float r = Mathf.Min(255f, SupPlateHi32.r * k);
                float g = Mathf.Min(255f, SupPlateHi32.g * k);
                float b = Mathf.Min(255f, SupPlateHi32.b * k);
                if (flashWhite > 0.01f)
                {
                    r += (255f - r) * flashWhite;
                    g += (248f - g) * flashWhite;
                    b += (226f - b) * flashWhite;
                }
                SupFrame1(x + 1, y + 1, 18, 18, new Color32((byte)r, (byte)g, (byte)b, 255));
            }
        }

        private void DrawSupportBoxlessCounter()
        {
            if (_supLandedCount <= 0 && _supMissCount <= 0) return;

            bool finished = (_supFinisherLandedT > 0f && _t >= _supFinisherLandedT) || (_t >= _supMaxImpact);
            float finDt = finished ? Mathf.Max(0f, _t - (_supFinisherLandedT > 0f ? _supFinisherLandedT : _supMaxImpact)) : 0f;

            // 全弾着弾/通過完了後 0.44s まで保持し、0.44..0.56s で点滅消去
            if (finished && finDt > 0.56f) return;
            if (finished && finDt > 0.44f && (((int)(finDt * 32f)) & 1) == 0) return;

            const int baseY = 122;
            if (_supLandedCount <= 0)
            {
                // 全弾回避時: `0  nnnHIT!` を抑止し、透過 MISS を表示
                const string missStr = "MISS";
                float dtMiss = _t - _supLastMissT;
                int dyMiss = (dtMiss >= 0f && dtMiss < 0.075f) ? -2 : 0;
                int mw2 = Game2DJpFont.Width(missStr) * 2;
                int mx0 = EX - mw2 / 2;
                int my0 = baseY + dyMiss;
                _supTxtBaseX = mx0;
                _supTxtBaseY = my0;
                _supTxtEdgeCol = SupEdgeCol;
                _supTxtCol = SupMissCol;
                Game2DJpFont.Draw(_supPutRim2_2x, missStr, mx0, my0);
                Game2DJpFont.Draw(_supPutFill2x, missStr, mx0, my0);
                return;
            }

            const int anchorRight = EX + 8;
            float dtHit = _t - _supLastHitT;

            int dyDmg = 0, dyHit = 0;
            if (finished)
            {
                dyDmg = finDt < 0.035f ? 3 : (finDt < 0.075f ? -2 : 0);
                dyHit = finDt < 0.055f ? -2 : 0;
            }
            else if (dtHit >= 0f && dtHit < 0.075f)
            {
                int amp = _supLastHitHeavy ? 2 : 1;
                dyDmg = dtHit < 0.038f ? -amp : 0;
                dyHit = dtHit < 0.042f ? -2 : 0;
            }

            if (_supLandedDmg != _supCachedDmgVal)
            {
                _supCachedDmgVal = _supLandedDmg;
                _supCachedDmgStr = _supLandedDmg.ToString(CultureInfo.InvariantCulture);
                _supCachedDmgW2 = Game2DJpFont.Width(_supCachedDmgStr) * 2;
            }
            if (_supLandedCount != _supCachedHitVal)
            {
                _supCachedHitVal = _supLandedCount;
                _supCachedHitStr = _supLandedCount.ToString(CultureInfo.InvariantCulture) + "HIT!";
            }

            int dx0 = anchorRight - _supCachedDmgW2;
            int dy0 = baseY + dyDmg;

            // `XXXX`: scale=2、斜体なし、単一固定色 #ffe27a、半径 2px の #0a080a 暗縁取り (BattleReadability.InRim2)
            _supTxtBaseX = dx0;
            _supTxtBaseY = dy0;
            _supTxtEdgeCol = SupEdgeCol;
            _supTxtCol = SupCounterCol;
            Game2DJpFont.Draw(_supPutRim2_2x, _supCachedDmgStr, dx0, dy0);
            Game2DJpFont.Draw(_supPutFill2x, _supCachedDmgStr, dx0, dy0);

            // `nnnHIT!`: scale=1、x=EX+13, y=132+dyHit、単一固定色 #ffe27a、半径 2px の #0a080a 暗縁取り
            int hx0 = EX + 13;
            int hy0 = 132 + dyHit;
            Game2DJpFont.Draw(_supPutRim2_1x, _supCachedHitStr, hx0, hy0);
            Game2DJpFont.Draw(_supPutFill1x, _supCachedHitStr, hx0, hy0);

            if (_supMissCount > 0 && _t - _supLastMissT < 0.45f)
            {
                _supTxtCol = SupMissCol;
                Game2DJpFont.Draw(_supPutRim2_1x, "MISS", hx0, hy0 + 11);
                Game2DJpFont.Draw(_supPutFill1x, "MISS", hx0, hy0 + 11);
            }
        }

        // =====================================================================
        //  ゼロ確保 UI プリミティブ ＆ フォント描画コールバック
        // =====================================================================

        private Col SupToCol(Color32 c)
            => _supUiDark >= 0.999f ? new Col(c.r, c.g, c.b) : new Col(c.r * _supUiDark, c.g * _supUiDark, c.b * _supUiDark);

        private void SupPut(int x, int y, Color32 c) => _c.Put(x, y, SupToCol(c));

        private void SupRect(int x, int y, int w, int h, Color32 c)
        {
            if (w <= 0 || h <= 0) return;
            _c.Rect(x, y, w, h, SupToCol(c));
        }

        private void SupFrame1(int x, int y, int w, int h, Color32 c)
        {
            SupRect(x, y, w, 1, c);
            SupRect(x, y + h - 1, w, 1, c);
            SupRect(x, y, 1, h, c);
            SupRect(x + w - 1, y, 1, h, c);
        }

        private void SupWell(int x, int y, int w, int h, Color32 c)
        {
            SupRect(x, y, w, h, c);
            SupRect(x, y, w, 1, SupEdge32);
            SupRect(x, y, 1, h, SupEdge32);
        }

        private void SupGlint(int cx, int cy, int arm, Color32 colCore, Color32 colTip)
        {
            if (arm <= 0) return;
            SupPut(cx, cy, colCore);
            for (int d = 1; d <= arm; d++)
            {
                Color32 c = (d == 1 && arm >= 2) ? colCore : colTip;
                SupPut(cx - d, cy, c);
                SupPut(cx + d, cy, c);
                SupPut(cx, cy - d, c);
                SupPut(cx, cy + d, c);
            }
        }

        private void SupPlate(int x, int y, int w, int h, Color32 body, Color32 hi, Color32 lo, int cut)
        {
            Col cEdge = SupToCol(SupEdge32), cHi = SupToCol(hi), cLo = SupToCol(lo), cBody = SupToCol(body);
            for (int j = 0; j < h; j++)
            {
                int py = y + j;
                if ((uint)py >= H) continue;
                for (int i = 0; i < w; i++)
                {
                    int px = x + i;
                    if ((uint)px >= W) continue;
                    int d = Mathf.Min(Mathf.Min(i + j, (w - 1 - i) + j), Mathf.Min(i + (h - 1 - j), (w - 1 - i) + (h - 1 - j)));
                    if (d < cut) continue;
                    bool isEdge = i == 0 || j == 0 || i == w - 1 || j == h - 1 || d == cut;
                    Col cc = isEdge ? cEdge
                           : (i == 1 || j == 1 || (d == cut + 1 && i + j == cut + 1)) ? cHi
                           : (i == w - 2 || j == h - 2) ? cLo
                           : cBody;
                    _c.Put(px, py, cc);
                }
            }
        }

        private void SupStampKitSrc(KitSrc s, int x, int y, int tw, int th, float k, float flashWhite)
        {
            if (s == null || s.px == null) return;
            bool hasFlash = flashWhite > 0.01f;
            for (int j = 0; j < th; j++)
            {
                int sy = (j * s.h) / th;
                for (int i = 0; i < tw; i++)
                {
                    var p = s.px[sy * s.w + (i * s.w) / tw];
                    if (p.a < 128) continue;
                    float r = p.r * k; if (r > 255f) r = 255f;
                    float g = p.g * k; if (g > 255f) g = 255f;
                    float b = p.b * k; if (b > 255f) b = 255f;
                    if (hasFlash)
                    {
                        r += (255f - r) * flashWhite;
                        g += (248f - g) * flashWhite;
                        b += (226f - b) * flashWhite;
                    }
                    _c.PutRgb(x + i, y + j, r * _supUiDark, g * _supUiDark, b * _supUiDark, 1f, false);
                }
            }
        }

        private void SupTxt1x(string s, int x, int y, Color32 col, int outlineRadius)
        {
            if (string.IsNullOrEmpty(s)) return;
            if (outlineRadius == 1)
            {
                _supTxtEdgeCol = SupToCol(SupEdge32);
                Game2DJpFont.Draw(_supPutRim1_1x, s, x, y);
            }
            else if (outlineRadius >= 2)
            {
                _supTxtEdgeCol = SupToCol(SupEdge32);
                Game2DJpFont.Draw(_supPutRim2_1x, s, x, y);
            }
            _supTxtCol = SupToCol(col);
            Game2DJpFont.Draw(_supPutFill1x, s, x, y);
        }

        private void SupPutFill1x(int px, int py) => _c.Put(px, py, _supTxtCol);

        private void SupPutRim1_1x(int px, int py)
        {
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (dx != 0 || dy != 0) _c.Put(px + dx, py + dy, _supTxtEdgeCol);
        }

        private void SupPutRim2_1x(int px, int py)
        {
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    if (BattleReadability.InRim2(dx, dy)) _c.Put(px + dx, py + dy, _supTxtEdgeCol);
        }

        private void SupPutFill2x(int px, int py)
        {
            int rx = _supTxtBaseX + (px - _supTxtBaseX) * 2;
            int ry = _supTxtBaseY + (py - _supTxtBaseY) * 2;
            _c.Rect(rx, ry, 2, 2, _supTxtCol);
        }

        private void SupPutRim2_2x(int px, int py)
        {
            int rx = _supTxtBaseX + (px - _supTxtBaseX) * 2;
            int ry = _supTxtBaseY + (py - _supTxtBaseY) * 2;
            // 2×2 ドット字の周囲 2px 暗縁取り (四隅 (-2,-2), (3,-2), (-2,3), (3,3) を落とした BattleReadability.InRim2 準拠)
            for (int oy = -2; oy <= 3; oy++)
            {
                int dy = oy < 0 ? oy : (oy > 1 ? oy - 1 : 0);
                for (int ox = -2; ox <= 3; ox++)
                {
                    int dx = ox < 0 ? ox : (ox > 1 ? ox - 1 : 0);
                    if (BattleReadability.InRim2(dx, dy))
                        _c.Put(rx + ox, ry + oy, _supTxtEdgeCol);
                }
            }
        }
    }
}
