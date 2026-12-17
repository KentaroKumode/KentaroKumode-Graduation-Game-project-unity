using System;
using GameLoop;
using UnityEngine;

namespace UI.Game2D.Battle
{
    /// <summary>
    /// 非ボスの戦闘マス（通常・精鋭）突入時に表示する戦闘名カード（480×270 バッファへ直接描画）。
    /// <para><b>構成（案 A × 装飾 1 × 文字 ×3）</b>:
    /// 1. 事前ベイク済みの冷黒ノイズ背景（上部 1×1 細粒グレイン＋中央深黒帯＋下部ソフト霧＋左右ビネット）。<br/>
    /// 2. 画面中央に <see cref="EncounterPresets"/> の戦闘名のみ（<c>x8y12pxDenkiChip</c> ×3、2 文字時字間 6px / 3 文字以上 4px）と左右の極細 1px フェード横線。<br/>
    /// 3. 0.55 秒保持（末尾 0.06 秒で文字・線を抜く）後、同ノイズ背景をそのまま既存の <see cref="Blinds"/> で網目開放して戦闘画面へ繋ぐ。<br/>
    /// 4. クリック / Space / Enter で即スキップ（Esc は設定窓と競合するため除外）。BOT・バッチ実行時はスキップ。</para>
    /// </summary>
    public partial class Game2DBattleFx
    {
        private const float EcHoldDur = 0.55f;
        private const float EcFadeOutDur = 0.06f;
        private const float EcSkipGuard = 0.08f;
        private const int EcCenterX = W / 2;
        private const int EcCenterY = H / 2;
        private const int EcLineGap = 18;
        private const int EcLineMargin = 36;
        private const int EcLineMinLen = 46;
        private const int EcLineMaxLen = 115;

        /// <summary>非ボス戦闘名カードの全面保持中（<c>t &lt; 0.55s</c>）true。<see cref="Game2DHud"/> が外枠の航行計器を即非表示にするために読む。</summary>
        public static bool EncounterCardActive { get; private set; }

        private static uint[] _ecBg;

        private static void ResetEncounterCardStatics()
        {
            EncounterCardActive = false;
            _ecBg = null;
        }

        /// <summary>指定敵 ID が戦闘名カードの対象（非ボス）か。本編 8 ボス・ヴェスカ P1〜P4・<c>boss_layer0</c>・<c>boss_layer_tut</c> は除外。</summary>
        public static bool IsEncounterCardTarget(string enemyId)
            => !string.IsNullOrEmpty(enemyId) && !BossIds.IsBoss(enemyId) && !IsBossTitleTarget(enemyId);

        private bool _ecActive;
        private bool[] _ecMask;
        private int _ecW, _ecH, _ecX0, _ecY0;

        private bool IsHoldingEncounterCard => _ecActive && _phase == Phase.Intro && _t < EcHoldDur;

        /// <summary>戦闘マス突入時の非ボス戦であれば、ブラインド開放の前に戦闘名カードを挟む。</summary>
        public void StartEncounterCardIntro(string title, string enemyId)
        {
            ClearEncounterCard();
            if (_phase != Phase.Intro || !_introBlinds || HasBossTitle || GameHooks.BotDriving || Application.isBatchMode) return;
            if (string.IsNullOrEmpty(title) || !IsEncounterCardTarget(enemyId)) return;

            int k = 3;
            int track = title.Length <= 2 ? 6 : 4;
            if (!BuildMaskInternal(title, k, track, ref _ecMask, out _ecW, out _ecH, null, null, out _)) return;
            if (_ecW > W - 40)
            {
                if (!BuildMaskInternal(title, 2, 2, ref _ecMask, out _ecW, out _ecH, null, null, out _)) return;
            }

            _ecX0 = (W - _ecW) / 2;
            _ecY0 = Mathf.Clamp(EcCenterY - _ecH / 2, 16, H - _ecH - 16);
            EnsureEncounterCardBg();

            _revealT0 = EcHoldDur + 0.38f;
            _introEnd = _revealT0 + RevealDur + 0.07f;
            _introAppearSfxAt = EcHoldDur + 0.30f;
            _flashW = 0f;
            _landed = false;
            _ecActive = true;
            EncounterCardActive = true;
        }

        private void ClearEncounterCard()
        {
            _ecActive = false;
            _ecW = _ecH = 0;
            EncounterCardActive = false;
        }

        private void UpdateEncounterCard()
        {
            if (!_ecActive) return;
            EncounterCardActive = _phase == Phase.Intro && _t < EcHoldDur;
        }

        /// <summary>戦闘名カード再生中のスキップ入力を処理する（クリック / Space / Enter）。</summary>
        private bool TrySkipEncounterCard()
        {
            if (!_ecActive) return false;
            if (_t < EcSkipGuard) return false;
            if (Game2DModal.Active) return false;
            if (Input.GetMouseButtonDown(0) || Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return))
            {
                ClearEncounterCard();
                _introAppearSfxPending = false;
                _landed = true;
                _flashW = 0f;
                _flashE = 0f;
                _phase = Phase.Idle;
                _t = 0f;
                return true;
            }
            return false;
        }

        private void DrawEncounterCard()
        {
            if (!_ecActive || _ecBg == null || _c == null) return;
            var fb = _c.FB;
            Array.Copy(_ecBg, fb, W * H);

            float rem = EcHoldDur - _t;
            float a = rem < EcFadeOutDur ? Mathf.Clamp01(rem / EcFadeOutDur) : 1f;
            if (a <= 0.001f) return;

            int xL = _ecX0;
            int xR = _ecX0 + _ecW - 1;
            int len = Mathf.Clamp(xL - EcLineGap - EcLineMargin, EcLineMinLen, EcLineMaxLen);
            float linePeak = 0.56f * a;
            DrawEcHLineFade(xL - EcLineGap - len, xL - EcLineGap, EcCenterY, 188f, 192f, 198f, 0f, linePeak, 1.5f);
            DrawEcHLineFade(xR + EcLineGap, xR + EcLineGap + len, EcCenterY, 188f, 192f, 198f, linePeak, 0f, 1.5f);

            const byte fgR = 238, fgG = 240, fgB = 244;
            uint fgPk = BattleCanvas.Pack(fgR, fgG, fgB);
            bool opaque = a >= 0.999f;
            var mask = _ecMask;
            int mw = _ecW, mh = _ecH;
            for (int y = 0; y < mh; y++)
            {
                int py = _ecY0 + y;
                if (py < 0 || py >= H) continue;
                int mRow = y * mw;
                int fRow = py * W;
                for (int x = 0; x < mw; x++)
                {
                    if (!mask[mRow + x]) continue;
                    int px = _ecX0 + x;
                    if (px < 0 || px >= W) continue;
                    if (opaque) fb[fRow + px] = fgPk;
                    else _c.PutRgb(px, py, fgR, fgG, fgB, a, false);
                }
            }
        }

        private void DrawEcHLineFade(int x0, int x1, int y, float cr, float cg, float cb, float aStart, float aEnd, float gamma)
        {
            if (y < 0 || y >= H) return;
            if (x1 < x0)
            {
                int tx = x0; x0 = x1; x1 = tx;
                float ta = aStart; aStart = aEnd; aEnd = ta;
            }
            float invSpan = 1f / Mathf.Max(1, x1 - x0);
            int xa = Mathf.Max(0, x0);
            int xb = Mathf.Min(W - 1, x1);
            for (int x = xa; x <= xb; x++)
            {
                float s = Mathf.Pow((x - x0) * invSpan, gamma);
                float a = aStart + (aEnd - aStart) * s;
                if (a > 0.002f) _c.PutRgb(x, y, cr, cg, cb, a, false);
            }
        }

        /// <summary>冷黒ノイズ背景（480×270・案 A）を決定論的シードで 1 回だけ生成する。</summary>
        private static void EnsureEncounterCardBg()
        {
            if (_ecBg != null && _ecBg.Length == W * H) return;
            var bg = new uint[W * H];

            int cw = W / 6 + 1;
            int ch = H / 6 + 1;
            var coarse = new float[cw * ch];
            uint seedC = 178u;
            bool hasSpareC = false;
            float spareC = 0f;
            for (int i = 0; i < coarse.Length; i++)
                coarse[i] = EcNextGaussian(ref seedC, ref hasSpareC, ref spareC);

            uint seedF = 101u;
            bool hasSpareF = false;
            float spareF = 0f;
            float invW = 1f / (W - 1f);
            float invH = 1f / (H - 1f);
            float scaleCx = (cw - 1f) * invW;
            float scaleCy = (ch - 1f) * invH;

            for (int y = 0; y < H; y++)
            {
                float v = y * invH;
                float tv = (v - 0.02f) / 0.24f;
                float topEnv = Mathf.Exp(-(tv * tv));
                float botEnv = EcSmoothstep(0.56f, 0.99f, v);
                float topVig = 1f - EcSmoothstep(0.08f, 0f, v) * 0.12f;
                float grainEnv = EcSmoothstep(0.46f, 0.04f, v);

                float fy = y * scaleCy;
                int cy0 = Mathf.Min(ch - 2, (int)fy);
                float ty = fy - cy0;
                int cRow0 = cy0 * cw;
                int cRow1 = cRow0 + cw;
                int fRow = y * W;

                for (int x = 0; x < W; x++)
                {
                    float dx = (x * invW - 0.5f) * 2f;
                    float dx2 = dx * dx;
                    float hBell = Mathf.Exp(-dx2 / 0.62f);
                    float edgeVig = 1f - EcSmoothstep(0.68f, 1.02f, Mathf.Abs(dx)) * 0.72f;

                    float topLift = topEnv * (0.45f + 0.55f * hBell);
                    float botLift = botEnv * (0.62f + 0.38f * Mathf.Exp(-dx2 / 0.90f));

                    float fx = x * scaleCx;
                    int cx0 = Mathf.Min(cw - 2, (int)fx);
                    float tx = fx - cx0;
                    float c0 = coarse[cRow0 + cx0] + (coarse[cRow0 + cx0 + 1] - coarse[cRow0 + cx0]) * tx;
                    float c1 = coarse[cRow1 + cx0] + (coarse[cRow1 + cx0 + 1] - coarse[cRow1 + cx0]) * tx;
                    float nCoarse = c0 + (c1 - c0) * ty;
                    float nFine = EcNextGaussian(ref seedF, ref hasSpareF, ref spareF);

                    float baseLum = 10f + 36f * topLift + 42f * botLift + nCoarse * (2.6f * topLift + 1.0f);
                    float gAmp = 1.6f + 6.2f * grainEnv * (0.45f + 0.55f * hBell);
                    float lum = Mathf.Clamp((baseLum + nFine * gAmp) * edgeVig * topVig, 2f, 78f);

                    int r = Mathf.Clamp((int)(lum * 0.96f), 0, 255);
                    int g = Mathf.Clamp((int)(lum * 0.98f), 0, 255);
                    int b = Mathf.Clamp((int)(lum * 1.04f), 0, 255);
                    bg[fRow + x] = BattleCanvas.Pack(r, g, b);
                }
            }
            _ecBg = bg;
        }

        private static float EcSmoothstep(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3f - 2f * t);
        }

        private static float EcNextGaussian(ref uint state, ref bool hasSpare, ref float spare)
        {
            if (hasSpare)
            {
                hasSpare = false;
                return spare;
            }
            float u1 = Mathf.Max(EcNextFloat01(ref state), 1e-6f);
            float u2 = EcNextFloat01(ref state);
            float mag = Mathf.Sqrt(-2f * Mathf.Log(u1));
            float ang = 6.2831853f * u2;
            spare = mag * Mathf.Sin(ang);
            hasSpare = true;
            return mag * Mathf.Cos(ang);
        }

        private static float EcNextFloat01(ref uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state & 0x00FFFFFFu) * (1f / 16777216f);
        }
    }
}
