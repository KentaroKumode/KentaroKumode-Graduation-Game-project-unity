using System;
using CombatSystem;
using UnityEngine;

namespace UI.Game2D.Battle
{
    /// <summary>
    /// 戦闘ダイス役 19 種 (2026-12-12 v12 Sharp SSAA 1:1 承認版) の演出:
    /// - 全 19 種の <c>role-*.fxb.bytes</c> (FXB2 / 2×2 統一・24fps) 再生
    /// - 成立役カラーの控えめな 2×2 非対称周辺 Bayer オーバーレイ (待機帯〜確定余韻)
    /// - 役 4〈攻め〉・役 8〈癒し〉の画面全体 2×2 Bayer バフ/回復ウォッシュ
    /// - 役 7〈破砕〉の敵実シルエット鋼化＋2×2 明縁＋走査光沢＋白閃→粉砕
    /// - 役 2〈封じ・揃〉の敵石化ティント・役 3〈追撃〉の 2×2 ヒットフラッシュ
    /// - 役 5〈守り・揃〉5 連ガン要塞展開等のビート同期マイクロシェイク
    /// </summary>
    public partial class Game2DBattleFx
    {
        public struct RoleTheme
        {
            public Color32 hi;
            public Color32 mid;
            public Color32 lo;
            public Color32 bg;
            public string sheetName;
            public string sfx;
        }

        private static readonly RoleTheme ThemeNone = new RoleTheme
        {
            hi = new Color32(212, 200, 178, 255),
            mid = new Color32(146, 134, 114, 255),
            lo = new Color32(72, 64, 56, 255),
            bg = new Color32(18, 16, 20, 255),
            sheetName = null,
            sfx = null,
        };

        private static readonly RoleTheme[] FaceThemes =
        {
            // 0: unused
            ThemeNone,
            // 1: 特別 / 極 (holy gold)
            new RoleTheme { hi = new Color32(255, 250, 224, 255), mid = new Color32(240, 214, 138, 255), lo = new Color32(184, 146, 62, 255), bg = new Color32(34, 28, 18, 255), sfx = "slash_swing" },
            // 2: 封じ (null violet)
            new RoleTheme { hi = new Color32(222, 204, 255, 255), mid = new Color32(142, 108, 218, 255), lo = new Color32(68, 48, 112, 255), bg = new Color32(22, 16, 36, 255), sfx = "ui_confirm" },
            // 3: 追撃 (warm fire)
            new RoleTheme { hi = new Color32(255, 232, 168, 255), mid = new Color32(236, 132, 52, 255), lo = new Color32(152, 62, 26, 255), bg = new Color32(38, 20, 14, 255), sfx = "slash_swing" },
            // 4: 攻め (durandal crimson)
            new RoleTheme { hi = new Color32(255, 194, 182, 255), mid = new Color32(228, 66, 86, 255), lo = new Color32(118, 32, 58, 255), bg = new Color32(36, 14, 22, 255), sfx = "ui_confirm" },
            // 5: 守り (guardaqua cyan-ice)
            new RoleTheme { hi = new Color32(214, 246, 255, 255), mid = new Color32(56, 152, 204, 255), lo = new Color32(27, 78, 122, 255), bg = new Color32(12, 30, 52, 255), sfx = "ui_confirm" },
            // 6: 時間 (timebrass antique)
            new RoleTheme { hi = new Color32(246, 232, 178, 255), mid = new Color32(84, 168, 146, 255), lo = new Color32(38, 88, 84, 255), bg = new Color32(14, 28, 30, 255), sfx = "ui_tab" },
            // 7: 破砕 (steel ice)
            new RoleTheme { hi = new Color32(224, 238, 255, 255), mid = new Color32(96, 146, 202, 255), lo = new Color32(56, 74, 108, 255), bg = new Color32(18, 24, 38, 255), sfx = "hit_enemy" },
            // 8: 癒し (emerald mint)
            new RoleTheme { hi = new Color32(220, 255, 216, 255), mid = new Color32(78, 194, 112, 255), lo = new Color32(31, 104, 60, 255), bg = new Color32(14, 34, 22, 255), sfx = "ui_confirm" },
            // 9: 富 (goldcoin)
            new RoleTheme { hi = new Color32(255, 242, 172, 255), mid = new Color32(244, 194, 54, 255), lo = new Color32(168, 110, 20, 255), bg = new Color32(38, 24, 12, 255), sfx = "ui_confirm" },
            // 10: 連なり (emerald straight)
            new RoleTheme { hi = new Color32(220, 255, 216, 255), mid = new Color32(78, 194, 112, 255), lo = new Color32(31, 104, 60, 255), bg = new Color32(14, 34, 22, 255), sfx = "ui_confirm" },
        };

        public static RoleTheme RoleThemeOf(RoleKind? role)
        {
            if (!role.HasValue) return ThemeNone;
            var k = role.Value;
            int idx = (int)k;
            int face = k == RoleKind.Straight ? 10 : Mathf.Clamp(YachtRoles.FaceOf(k), 1, 9);
            var th = FaceThemes[face];
            th.sheetName = idx >= 0 && idx < FxLayerPreload.RoleSheetNames.Length
                ? FxLayerPreload.RoleSheetNames[idx]
                : null;
            return th;
        }

        // ── 厳密 2×2 (240×135) 周辺ポケットキャッシュ (GC ゼロ) ──
        private const int HalfW = W / 2, HalfH = H / 2;
        private static bool _roleTablesInit;
        private static float[] _pairPeriphHalf;
        private static float[] _triplePeriphHalf;
        private static float[] _washEdgeHalf;

        private static void EnsureRoleTables()
        {
            if (_roleTablesInit) return;
            _roleTablesInit = true;
            _pairPeriphHalf = new float[HalfW * HalfH];
            _triplePeriphHalf = new float[HalfW * HalfH];
            _washEdgeHalf = new float[HalfW * HalfH];

            var pairPockets = new (float cx, float cy, float rx, float ry, float rot, float st)[]
            {
                (442f, 224f, 158f, 84f, -0.22f, 0.64f),
                ( 38f,  46f, 146f, 74f, -0.26f, 0.58f),
                (446f,  42f, 110f, 52f,  0.22f, 0.36f),
            };
            var triplePockets = new (float cx, float cy, float rx, float ry, float rot, float st)[]
            {
                (434f, 220f, 182f, 96f, -0.24f, 0.90f),
                (322f, 258f, 150f, 50f,  0.10f, 0.58f),
                ( 32f,  48f, 166f, 88f, -0.32f, 0.80f),
                (448f,  42f, 126f, 60f,  0.26f, 0.50f),
                ( 44f, 238f, 128f, 58f,  0.16f, 0.48f),
            };

            for (int by = 0; by < HalfH; by++)
            {
                float fy = by * 2f + 1f;
                float nyP = (fy - 144f) / 112f;
                float nyW = (fy - 135f) / 135f;
                float botBias = Mathf.Clamp01((fy - 110f) / 160f) * 0.35f;
                int row = by * HalfW;
                for (int bx = 0; bx < HalfW; bx++)
                {
                    float fx = bx * 2f + 1f;
                    float nxP = (fx - 240f) / 184f;
                    float periph = Mathf.Pow(Mathf.Clamp01((Mathf.Sqrt(nxP * nxP + nyP * nyP) - 0.50f) / 0.44f), 1.15f);
                    _pairPeriphHalf[row + bx] = EvalPockets(fx, fy, pairPockets) * (0.14f + 0.86f * periph);
                    _triplePeriphHalf[row + bx] = EvalPockets(fx, fy, triplePockets) * (0.18f + 0.82f * periph);

                    float nxW = (fx - 240f) / 240f;
                    float rW = Mathf.Sqrt(nxW * nxW + nyW * nyW);
                    float edgeBias = Mathf.Pow(Mathf.Clamp01((rW - 0.28f) / 0.82f), 1.15f);
                    _washEdgeHalf[row + bx] = 0.22f + 0.68f * edgeBias + botBias;
                }
            }
        }

        private static float EvalPockets(float fx, float fy, (float cx, float cy, float rx, float ry, float rot, float st)[] pockets)
        {
            float best = 0f;
            for (int i = 0; i < pockets.Length; i++)
            {
                var pk = pockets[i];
                float dx = fx - pk.cx, dy = fy - pk.cy;
                float ca = Mathf.Cos(pk.rot), sa = Mathf.Sin(pk.rot);
                float u = (dx * ca + dy * sa) / pk.rx;
                float v = (-dx * sa + dy * ca) / pk.ry;
                float d2 = u * u + v * v;
                if (d2 >= 1f) continue;
                float g = Mathf.Pow(1f - d2, 1.65f) * pk.st;
                if (g > best) best = g;
            }
            return best;
        }

        // ── 再生状態 ──
        private bool _roleFxActive;
        private RoleKind _roleFxKind;
        private RoleTheme _roleFxTheme;
        private FxSheet _roleFxSheet;
        private float _roleFxT;
        private float _roleFxDur;
        private int _roleShakeX, _roleShakeY;

        public bool IsRoleFxActive => _roleFxActive;

        /// <summary>解決開始時に 2×2 Sharp SSAA 1:1 役演出を解決アクションと並列再生する。</summary>
        public void PlayRoleFx(RoleKind role)
        {
            Init();
            EnsureRoleTables();
            _roleFxKind = role;
            _roleFxTheme = RoleThemeOf(role);
            _roleFxSheet = !string.IsNullOrEmpty(_roleFxTheme.sheetName) ? FxSheet.Load(_roleFxTheme.sheetName) : null;
            _roleFxT = 0f;
            _roleFxDur = _roleFxSheet != null ? Mathf.Max(_roleFxSheet.Duration, 1.05f) : 1.05f;
            _roleFxActive = true;
            _roleShakeX = _roleShakeY = 0;
            if (!Application.isBatchMode && !GameLoop.GameHooks.BotDriving)
                Game2DSfx.PlayDelayed("role_fired", 0.04f, 0.95f);
        }

        public void ClearRoleFx()
        {
            _roleFxActive = false;
            _roleFxSheet = null;
            _roleFxT = 0f;
            _roleShakeX = _roleShakeY = 0;
        }

        private void StepRoleFx(float dt)
        {
            if (!_roleFxActive) return;
            _roleFxT += dt;
            _roleShakeX = _roleShakeY = 0;
            int fi = Mathf.FloorToInt(_roleFxT * 24f);
            bool odd = (fi & 1) != 0;
            bool big = YachtRoles.IsBig(_roleFxKind);
            int face = _roleFxKind == RoleKind.Straight ? 10 : YachtRoles.FaceOf(_roleFxKind);

            if (face == 5)
            {
                // 役 5 守り: 外側へガン・ガン・ガン！5 連 (揃) / 単発 (対)
                if (big)
                {
                    float[] beats = { 0.04f, 0.20f, 0.36f, 0.52f, 0.68f };
                    for (int b = 0; b < beats.Length; b++)
                    {
                        if (_roleFxT >= beats[b] && _roleFxT < beats[b] + 0.08f)
                        {
                            int amp = 2 + (b / 2) * 2;
                            _roleShakeX = odd ? amp : -amp;
                            _roleShakeY = odd ? 2 : -2;
                            break;
                        }
                    }
                }
                else if (_roleFxT >= 0.04f && _roleFxT < 0.12f)
                {
                    _roleShakeX = odd ? 2 : -2;
                    _roleShakeY = odd ? 2 : -2;
                }
            }
            else if (face == 7)
            {
                float tb = big ? 0.46f : 0.38f;
                if (_roleFxT >= tb && _roleFxT < tb + 0.16f)
                    _roleShakeX = (big ? 6 : 4) * (odd ? 1 : -1);
            }
            else if (face == 2 && big)
            {
                if (_roleFxT >= 0.50f && _roleFxT < 0.62f)
                    _roleShakeX = odd ? 4 : -4;
            }
            else if (face == 3)
            {
                if (!big && _roleFxT >= 0.08f && _roleFxT < 0.22f)
                    _roleShakeX = odd ? 4 : -2;
                else if (big && ((_roleFxT >= 0.06f && _roleFxT < 0.16f) || (_roleFxT >= 0.20f && _roleFxT < 0.30f) || (_roleFxT >= 0.36f && _roleFxT < 0.50f)))
                {
                    _roleShakeX = odd ? 6 : -6;
                    _roleShakeY = odd ? 2 : -2;
                }
            }
            else if (face == 1 && big)
            {
                if (_roleFxT >= 0.12f && _roleFxT < 0.36f)
                {
                    _roleShakeX = odd ? 6 : -6;
                    _roleShakeY = odd ? 2 : -2;
                }
            }

            if (_roleFxT >= _roleFxDur + 0.06f)
                ClearRoleFx();
        }

        private void AddRoleShake(ref int sx, ref int sy)
        {
            if (!_roleFxActive) return;
            sx += _roleShakeX;
            sy += _roleShakeY;
        }

        /// <summary>敵本体描画直後: 役 7〈破砕〉の敵シルエット鋼化＆白閃、役 2〈封じ・揃〉の石化、役 3〈追撃〉の 2×2 ヒットフラッシュ。</summary>
        private void DrawRoleEnemySilhouette2x(int ecx, int efeet)
        {
            if (!_roleFxActive || _phase == Phase.Won || _art == null) return;
            int face = _roleFxKind == RoleKind.Straight ? 10 : YachtRoles.FaceOf(_roleFxKind);
            bool big = YachtRoles.IsBig(_roleFxKind);

            if (face == 7)
            {
                float tFlash = big ? 0.40f : 0.32f;
                float tBurst = big ? 0.46f : 0.38f;
                if (_roleFxT < tBurst)
                {
                    DrawArtSteelCoat2x(ecx, efeet, _roleFxT, tFlash, big);
                }
                else if (_roleFxT < tBurst + 0.16f)
                {
                    DrawArtHitFlash2x(ecx, efeet, 226, 240, 255, 0.78f);
                }
            }
            else if (face == 2 && big && _roleFxT >= 0.42f)
            {
                float k = Mathf.Clamp01((_roleFxT - 0.42f) / 0.22f) * 0.72f;
                if (_roleFxT > _roleFxDur - 0.30f) k *= Mathf.Clamp01((_roleFxDur - _roleFxT) / 0.30f);
                DrawArtPetrify2x(ecx, efeet, k);
            }
            else if (face == 3)
            {
                bool hit = (!big && _roleFxT >= 0.08f && _roleFxT < 0.22f)
                        || (big && ((_roleFxT >= 0.06f && _roleFxT < 0.16f) || (_roleFxT >= 0.20f && _roleFxT < 0.30f) || (_roleFxT >= 0.36f && _roleFxT < 0.50f)));
                if (hit) DrawArtHitFlash2x(ecx, efeet, 255, 240, 198, big ? 0.85f : 0.72f);
            }
        }

        private void DrawArtSteelCoat2x(int cx, int feet, float dtFx, float tFlash, bool isBig)
        {
            var s = _art;
            int jx = 0;
            if (dtFx >= 0.08f)
            {
                int freq = dtFx < 0.16f ? 50 : (dtFx >= tFlash - 0.10f ? 48 : 0);
                if (freq != 0) jx = (((int)(dtFx * freq) & 1) != 0) ? 2 : -2;
            }
            int bx = (cx - _artW + jx) & ~1;
            int by = (feet - _artH * 2) & ~1;
            float inK = Mathf.Clamp01(dtFx / 0.12f);
            bool wh = dtFx >= tFlash;
            float sweepPos = (dtFx / Mathf.Max(0.01f, tFlash)) * 160f - 40f;
            var fb = _c.FB;

            for (int j = 0; j < _artH; j++)
            {
                int sy0 = _artY0 + j;
                int py0 = by + j * 2;
                if (py0 < 0 || py0 >= H - 1) continue;
                int bRow = ((py0 >> 1) & 3) * 4;
                for (int i = 0; i < _artW; i++)
                {
                    int sx0 = _artX0 + i;
                    int o = (sy0 * s.w + sx0) * 4;
                    if (s.d[o + 3] < 128) continue;
                    int px0 = bx + i * 2;
                    if (px0 < 0 || px0 >= W - 1) continue;

                    uint packed;
                    if (wh)
                    {
                        float b = BattleCanvas.Bayer[bRow + ((px0 >> 1) & 3)] / 16f;
                        packed = b < 0.85f ? BattleCanvas.Pack(242, 248, 255) : BattleCanvas.Pack(150, 196, 244);
                    }
                    else
                    {
                        bool rim = sx0 == 0 || sx0 == s.w - 1 || sy0 == 0 || sy0 == s.h - 1
                            || s.d[(sy0 * s.w + sx0 - 1) * 4 + 3] < 128
                            || s.d[(sy0 * s.w + sx0 + 1) * 4 + 3] < 128
                            || s.d[((sy0 - 1) * s.w + sx0) * 4 + 3] < 128
                            || s.d[((sy0 + 1) * s.w + sx0) * 4 + 3] < 128;

                        float or = s.d[o], og = s.d[o + 1], ob = s.d[o + 2];
                        float lum = (0.299f * or + 0.587f * og + 0.114f * ob) / 255f;
                        float cr, cg, cb, k;
                        if (rim)
                        {
                            bool hiSide = (px0 + py0) < 410;
                            cr = hiSide ? 196f : 86f; cg = hiSide ? 224f : 134f; cb = hiSide ? 252f : 192f;
                            k = 0.92f * inK;
                        }
                        else
                        {
                            float dSw = Mathf.Abs(((px0 - 190f) + (py0 - 125f) * 0.7f) - sweepPos);
                            if (dSw < 9f)
                            {
                                cr = 196f; cg = 224f; cb = 252f; k = 0.85f * inK;
                            }
                            else if (lum > 0.48f)
                            {
                                cr = 130f; cg = 170f; cb = 216f; k = (isBig ? 0.78f : 0.65f) * inK;
                            }
                            else if (lum > 0.24f)
                            {
                                cr = 86f; cg = 134f; cb = 192f; k = (isBig ? 0.76f : 0.62f) * inK;
                            }
                            else
                            {
                                cr = 34f; cg = 48f; cb = 74f; k = (isBig ? 0.72f : 0.58f) * inK;
                            }
                        }
                        float ik = 1f - k;
                        packed = BattleCanvas.Pack(
                            Mathf.RoundToInt(or * ik + cr * k),
                            Mathf.RoundToInt(og * ik + cg * k),
                            Mathf.RoundToInt(ob * ik + cb * k));
                    }
                    int r0 = py0 * W + px0;
                    fb[r0] = packed; fb[r0 + 1] = packed;
                    fb[r0 + W] = packed; fb[r0 + W + 1] = packed;
                }
            }
        }

        private void DrawArtHitFlash2x(int cx, int feet, int fr, int fg, int fbCol, float ratio)
        {
            var s = _art;
            int bx = (cx - _artW) & ~1, by = (feet - _artH * 2) & ~1;
            uint packed = BattleCanvas.Pack(fr, fg, fbCol);
            var fb = _c.FB;
            for (int j = 0; j < _artH; j++)
            {
                int py0 = by + j * 2; if (py0 < 0 || py0 >= H - 1) continue;
                int bRow = ((py0 >> 1) & 3) * 4;
                for (int i = 0; i < _artW; i++)
                {
                    int o = ((_artY0 + j) * s.w + _artX0 + i) * 4;
                    if (s.d[o + 3] < 128) continue;
                    int px0 = bx + i * 2; if (px0 < 0 || px0 >= W - 1) continue;
                    if (BattleCanvas.Bayer[bRow + ((px0 >> 1) & 3)] / 16f >= ratio) continue;
                    int r0 = py0 * W + px0;
                    fb[r0] = packed; fb[r0 + 1] = packed;
                    fb[r0 + W] = packed; fb[r0 + W + 1] = packed;
                }
            }
        }

        private void DrawArtPetrify2x(int cx, int feet, float k)
        {
            if (k <= 0.02f) return;
            var s = _art;
            int bx = (cx - _artW) & ~1, by = (feet - _artH * 2) & ~1;
            var fb = _c.FB;
            float ik = 1f - k;
            for (int j = 0; j < _artH; j++)
            {
                int py0 = by + j * 2; if (py0 < 0 || py0 >= H - 1) continue;
                for (int i = 0; i < _artW; i++)
                {
                    int o = ((_artY0 + j) * s.w + _artX0 + i) * 4;
                    if (s.d[o + 3] < 128) continue;
                    int px0 = bx + i * 2; if (px0 < 0 || px0 >= W - 1) continue;
                    float or = s.d[o], og = s.d[o + 1], ob = s.d[o + 2];
                    float l = (0.299f * or + 0.587f * og + 0.114f * ob) / 255f;
                    float mul = 0.45f + 0.95f * l;
                    uint packed = BattleCanvas.Pack(
                        Mathf.RoundToInt(or * ik + Mathf.Min(255f, 124f * mul) * k),
                        Mathf.RoundToInt(og * ik + Mathf.Min(255f, 96f * mul) * k),
                        Mathf.RoundToInt(ob * ik + Mathf.Min(255f, 184f * mul) * k));
                    int r0 = py0 * W + px0;
                    fb[r0] = packed; fb[r0 + 1] = packed;
                    fb[r0 + W] = packed; fb[r0 + W + 1] = packed;
                }
            }
        }

        /// <summary>役 4〈攻め〉・役 8〈癒し〉の画面全体 2×2 Bayer バフ/回復ウォッシュ。</summary>
        private void ApplyFullscreenRoleWash2x()
        {
            if (!_roleFxActive) return;
            int face = _roleFxKind == RoleKind.Straight ? 10 : YachtRoles.FaceOf(_roleFxKind);
            if (face != 4 && face != 8) return;
            EnsureRoleTables();
            float fIn = Mathf.Clamp01(_roleFxT / 0.14f);
            float fOut = _roleFxT < 0.92f ? 1f : Mathf.Clamp01(1f - (_roleFxT - 0.92f) / 0.45f);
            float intensity = fIn * fOut;
            if (intensity <= 0.02f) return;

            bool strong = YachtRoles.IsBig(_roleFxKind);
            float steps = strong ? 4f : 3f, invSteps = 1f / steps;
            float mixK = strong ? 0.38f : 0.22f;
            float scrK = strong ? 0.28f : 0.16f;
            float mr = _roleFxTheme.mid.r, mg = _roleFxTheme.mid.g, mb = _roleFxTheme.mid.b;
            float hr = _roleFxTheme.hi.r / 255f, hg = _roleFxTheme.hi.g / 255f, hb = _roleFxTheme.hi.b / 255f;
            var fb = _c.FB;

            for (int by = 0; by < HalfH; by++)
            {
                float fy = by * 2f + 1f;
                float wave = 0.88f + 0.12f * Mathf.Sin(fy * 0.045f + _roleFxT * 8f);
                int bRow = (by & 3) * 4;
                int hRow = by * HalfW;
                int y0 = by * 2;
                int row0 = y0 * W, row1 = (y0 + 1) * W;
                for (int bx = 0; bx < HalfW; bx++)
                {
                    float field = Mathf.Clamp01(_washEdgeHalf[hRow + bx] * wave * intensity);
                    float b = BattleCanvas.Bayer[bRow + (bx & 3)] / 16f;
                    float q = Mathf.Clamp01(Mathf.Floor(field * steps + b) * invSteps);
                    if (q <= 0.001f) continue;
                    float mk = q * mixK, imk = 1f - mk, sk = q * scrK;
                    int x0 = bx * 2;
                    TintBlock2x(fb, row0, row1, x0, mr, mg, mb, hr, hg, hb, mk, imk, sk);
                }
            }
        }

        /// <summary>確定済みの役 FXB2 スプライトシート (Sharp SSAA 1:1) を UI・敵の前面へ貼る。</summary>
        private void DrawRoleSheetOverlay()
        {
            if (!_roleFxActive || _roleFxSheet == null) return;
            _roleFxSheet.Draw(_c, _roleFxT, _roleFxSheet.PivotX, _roleFxSheet.PivotY, false);
        }

        /// <summary>待機帯中〜確定余韻の控えめな役カラー 2×2 非対称周辺 Bayer オーバーレイ (Game2DBattleLcd から呼ぶ)。</summary>
        public static void ApplyRolePeripheralOverlay2x(BattleCanvas c, RoleKind role, float intensity, float tPhase)
        {
            if (c == null || intensity <= 0.02f) return;
            EnsureRoleTables();
            bool big = YachtRoles.IsBig(role);
            var th = RoleThemeOf(role);
            float[] fArr = big ? _triplePeriphHalf : _pairPeriphHalf;
            float steps = big ? 4f : 3f, invSteps = 1f / steps;
            float mixK = big ? 0.46f : 0.34f;
            float scrK = big ? 0.22f : 0.16f;
            float mr = th.mid.r, mg = th.mid.g, mb = th.mid.b;
            float hr = th.hi.r / 255f, hg = th.hi.g / 255f, hb = th.hi.b / 255f;
            float hmr = th.hi.r, hmg = th.hi.g, hmb = th.hi.b;
            float b0x = 432f + Mathf.Sin(tPhase * 2f + 214f * 0.05f) * 2f, b0y = 214f - tPhase * 2.6f;
            float b1x = 42f + Mathf.Sin(tPhase * 2f + 56f * 0.05f) * 2f, b1y = 56f - tPhase * 2.6f;
            var fb = c.FB;

            for (int by = 0; by < HalfH; by++)
            {
                float fy = by * 2f + 1f;
                int bRow = (by & 3) * 4;
                int hRow = by * HalfW;
                int y0 = by * 2;
                int row0 = y0 * W, row1 = (y0 + 1) * W;
                for (int bx = 0; bx < HalfW; bx++)
                {
                    float f = fArr[hRow + bx] * intensity;
                    if (!big && f <= 0.01f) continue;
                    float b = BattleCanvas.Bayer[bRow + (bx & 3)] / 16f;
                    int x0 = bx * 2;
                    if (f > 0.01f)
                    {
                        float q = Mathf.Clamp01(Mathf.Floor(Mathf.Clamp01(f) * steps + b) * invSteps);
                        if (q > 0.001f)
                            TintBlock2x(fb, row0, row1, x0, mr, mg, mb, mr / 255f, mg / 255f, mb / 255f, q * mixK, 1f - q * mixK, q * scrK);
                        if (big && f > 0.22f)
                        {
                            float deep = Mathf.Clamp01((f - 0.22f) / 0.54f);
                            float q2 = Mathf.Clamp01(Mathf.Floor(deep * 3f + b) / 3f);
                            if (q2 > 0.001f)
                                TintBlock2x(fb, row0, row1, x0, hmr, hmg, hmb, hr, hg, hb, q2 * 0.24f, 1f - q2 * 0.24f, q2 * 0.26f);
                        }
                    }
                    if (big)
                    {
                        float fx = bx * 2f + 1f;
                        float bk = Mathf.Max(EvalBokeh(fx, fy, b0x, b0y, 22f, 0.26f), EvalBokeh(fx, fy, b1x, b1y, 17f, 0.22f)) * intensity;
                        if (bk > 0.01f)
                        {
                            float qb = Mathf.Clamp01(Mathf.Floor(Mathf.Clamp01(bk) * 3f + b) / 3f);
                            if (qb > 0.001f)
                                TintBlock2x(fb, row0, row1, x0, hmr, hmg, hmb, hr, hg, hb, qb * 0.24f, 1f - qb * 0.24f, qb * 0.22f);
                        }
                    }
                }
            }
        }

        private static float EvalBokeh(float fx, float fy, float cx, float cy, float rad, float st)
        {
            float dx = (fx - cx) / rad, dy = (fy - cy) / rad;
            float d2 = dx * dx + dy * dy;
            if (d2 >= 1.15f) return 0f;
            float rd = Mathf.Sqrt(d2);
            float disc = Mathf.Clamp01(1f - Mathf.Clamp01((rd - 0.62f) / 0.38f)) * 0.64f;
            float rim = Mathf.Clamp01(1f - Mathf.Abs(rd - 0.88f) / 0.14f) * 0.34f;
            return Mathf.Max(disc, rim) * (st / 0.26f);
        }

        private static void TintBlock2x(uint[] fb, int row0, int row1, int x0,
            float mr, float mg, float mb, float hr, float hg, float hb,
            float mk, float imk, float sk)
        {
            for (int q = 0; q < 4; q++)
            {
                int idx = (q < 2 ? row0 : row1) + x0 + (q & 1);
                uint p = fb[idx];
                float r = (p & 255) * imk + mr * mk;
                float g = ((p >> 8) & 255) * imk + mg * mk;
                float bl = ((p >> 16) & 255) * imk + mb * mk;
                r = 255f - (255f - r) * (1f - hr * sk);
                g = 255f - (255f - g) * (1f - hg * sk);
                bl = 255f - (255f - bl) * (1f - hb * sk);
                fb[idx] = BattleCanvas.Pack(
                    r >= 255f ? 255 : (int)(r + 0.5f),
                    g >= 255f ? 255 : (int)(g + 0.5f),
                    bl >= 255f ? 255 : (int)(bl + 0.5f));
            }
        }

        /// <summary>大役リーチ (コマ回転タメ中) の集中ビネット (2×2 格子)。</summary>
        public static void ApplyReachFocusVignette2x(BattleCanvas c, int fcx, int fcy, float strength)
        {
            if (c == null || strength <= 0.01f) return;
            var fb = c.FB;
            for (int by = 0; by < HalfH; by++)
            {
                float fy = by * 2f + 1f;
                float dy = (fy - fcy) / 110f;
                float yMul = fy > 186f ? 0.45f : 1f;
                bool inBeamY = fy >= 24f && fy <= fcy + 28f;
                int bRow = (by & 3) * 4;
                int y0 = by * 2;
                int row0 = y0 * W, row1 = (y0 + 1) * W;
                for (int bx = 0; bx < HalfW; bx++)
                {
                    float fx = bx * 2f + 1f;
                    float dx = (fx - fcx) / 145f;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float b = BattleCanvas.Bayer[bRow + (bx & 3)] / 16f;
                    float dimRaw = Mathf.Clamp01((dist - 0.36f) / 0.85f) * 0.40f * strength * yMul;
                    float dimStep = Mathf.Clamp(Mathf.Floor(dimRaw * 4f + b) * 0.25f, 0f, 0.48f);
                    bool beam = inBeamY && Mathf.Abs(fx - fcx) < 25f && (1f - Mathf.Abs(fx - fcx) / 25f) * 0.34f * strength > b;
                    if (dimStep <= 0.001f && !beam) continue;
                    float mul = 1f - dimStep;
                    int x0 = bx * 2;
                    for (int q = 0; q < 4; q++)
                    {
                        int idx = (q < 2 ? row0 : row1) + x0 + (q & 1);
                        uint p = fb[idx];
                        int r = (int)((p & 255) * mul);
                        int g = (int)(((p >> 8) & 255) * mul);
                        int bl = (int)(((p >> 16) & 255) * mul);
                        if (beam) { r = Mathf.Min(255, r + 26); g = Mathf.Min(255, g + 20); bl = Mathf.Min(255, bl + 12); }
                        fb[idx] = BattleCanvas.Pack(r, g, bl);
                    }
                }
            }
        }

        /// <summary>2×2 格子着地ダスト (統一待機帯への着地時)。</summary>
        public static void DrawLandingDust2x(BattleCanvas c, int cx, int cy, float dtL, float scale = 0.85f)
        {
            if (c == null || dtL < 0f || dtL > 0.22f) return;
            float u = dtL / 0.22f, fade = 1f - u;
            uint cHi = BattleCanvas.Pack(224, 212, 186);
            uint cLo = BattleCanvas.Pack(144, 132, 114);
            var fb = c.FB;
            for (int k = 0; k < 6; k++)
            {
                float ang = -0.18f - k * 0.56f;
                float sp = (14f + (k % 3) * 5f) * scale;
                int px = Mathf.RoundToInt(cx + Mathf.Cos(ang) * sp * u * 1.45f) & ~1;
                int py = Mathf.RoundToInt(cy + Mathf.Sin(ang) * sp * u * 0.55f - (1f - u) * 2f) & ~1;
                if (fade > 0.42f || ((k + (int)(u * 10f)) & 1) == 0)
                {
                    if (px >= 0 && px < W - 1 && py >= 0 && py < H - 1)
                    {
                        uint col = fade > 0.55f ? cHi : cLo;
                        int idx = py * W + px;
                        fb[idx] = col; fb[idx + 1] = col; fb[idx + W] = col; fb[idx + W + 1] = col;
                    }
                }
            }
        }

        /// <summary>2×2 格子大役リーチ待機リング (1〜2 個目の下)。</summary>
        public static void DrawReachRing2x(BattleCanvas c, int cx, int cy, float rx, float ry, Color32 hi, Color32 mid, float pulse)
        {
            if (c == null) return;
            var fb = c.FB;
            for (int ring = 0; ring < 2; ring++)
            {
                float rrx = ring == 0 ? rx : rx * 1.24f;
                float rry = ring == 0 ? ry : ry * 1.24f;
                uint col = ring == 0 ? BattleCanvas.Pack(hi.r, hi.g, hi.b) : BattleCanvas.Pack(mid.r, mid.g, mid.b);
                int steps = Mathf.Max(20, (int)(rrx * 2.2f));
                for (int s = 0; s < steps; s++)
                {
                    if ((s & 1) != 0 && pulse <= 0.45f) continue;
                    float a = (s / (float)steps) * Mathf.PI * 2f;
                    int px = Mathf.RoundToInt(cx + Mathf.Cos(a) * rrx) & ~1;
                    int py = Mathf.RoundToInt(cy + Mathf.Sin(a) * rry) & ~1;
                    if (px >= 0 && px < W - 1 && py >= 0 && py < H - 1)
                    {
                        int idx = py * W + px;
                        fb[idx] = col; fb[idx + 1] = col; fb[idx + W] = col; fb[idx + W + 1] = col;
                    }
                }
            }
        }
    }
}
