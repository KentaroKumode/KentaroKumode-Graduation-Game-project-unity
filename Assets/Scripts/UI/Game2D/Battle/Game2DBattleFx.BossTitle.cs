using System;
using GameLoop;
using UnityEngine;

namespace UI.Game2D.Battle
{
    /// <summary>
    /// 本編ボス 8 体の登場タイトル演出 (Phase.Intro 中に 480×270 バッファへ直接描画)。
    /// <para><b>演出フロー</b>:
    /// 1. 戦闘突入直後は無音 (<see cref="BossIntroHoldBgm"/> = true)・背景をやや暗転・ボスは黒シルエット (+ 極薄い 1px 輪郭リム) のみ。<br/>
    /// 2. 画面中央に既存 <see cref="Game2DJpFont.TryGetGlyph"/> (x8y12pxDenkiChip) の特大文字 (基準 ×6、横幅 450px 以内自動調整) が出現。<br/>
    /// 3. 各ボス固有の 1×1 粒度アニメで文字が消滅すると同時に、暗転解除・シルエットから実体化・BGM 即投入。</para>
    /// <para>除外: <c>boss_layer0</c> (古い宝箱)、<c>boss_layer_tut</c> (穴持たず)、ヴェスカ 2〜4 段、BOT / バッチ実行時。</para>
    /// </summary>
    public partial class Game2DBattleFx
    {
        private enum BossTitleKind : byte
        {
            None = 0,
            TreasureGoblin,
            GoblinKing,
            MarshLord,
            MirrorTwins,
            Judge,
            Chevalier,
            AshKing,
            Vesca,
        }

        private struct BossTitleParticle
        {
            public short x, y;
            public float vx, vy;
            public float t0, life;
            public byte variant;
        }

        private const float BtInDur = 0.16f;
        private const float BtHoldDur = 0.78f;
        private const float BtVanishDur = 0.88f;
        private const float BtRevealFrac = 0.68f;   // 消滅アニメ終盤 (68%) で暗転解除＋ボス実体化＋BGM を同期発火
        private const float BtRevealDur = 0.28f;
        private const float BtPostBeat = 0.20f;
        private const float BtSkipGuard = 0.10f;
        private const int BtMaxParticles = 320;

        /// <summary>ボス登場タイトルが実体化直前まで進みきる間 true。<see cref="Game2DBgm"/> が無音保持→即投入の合図に読む。</summary>
        public static bool BossIntroHoldBgm { get; private set; }

        private static void ResetBossTitleStatics() => BossIntroHoldBgm = false;

        /// <summary>指定敵 ID がボス登場タイトル演出の対象 (本編 8 ボス・ヴェスカは P1 のみ) か。</summary>
        public static bool IsBossTitleTarget(string enemyId)
            => TryResolveBossTitle(enemyId, out _, out _, out _, out _, out _, out _, out _, out _);

        private bool _btActive;
        private BossTitleKind _btKind;
        private float _btStartAt, _btVanishAt, _btRevealAt;
        private bool _btSfxEnter, _btSfxVanish, _btRevealed;
        private int _btW, _btH, _btX0, _btY0;
        private int _btSubW, _btSubH, _btSubX0, _btSubY0;
        private byte _btFgR, _btFgG, _btFgB;
        private byte _btAcR, _btAcG, _btAcB;
        private bool[] _btMask;
        private bool[] _btSubMask;
        private float[] _btField;
        private float[] _btColMelt;
        private float[] _btRowSpd, _btRowJit;
        private BossTitleParticle[] _btParts;
        private int _btPartCount;

        private bool HasBossTitle => _btActive && _btKind != BossTitleKind.None && _phase == Phase.Intro;

        /// <summary>本編 8 ボスなら無音・暗転・シルエット保持の登場タイトル演出を開始し、<see cref="_introEnd"/> を延長する。</summary>
        public void StartBossTitleIntro(string enemyId)
        {
            ClearBossTitle();
            if (_phase != Phase.Intro || GameHooks.BotDriving || Application.isBatchMode) return;
            if (!TryResolveBossTitle(enemyId, out var kind, out string text,
                out byte fr, out byte fg, out byte fb, out byte ar, out byte ag, out byte ab)) return;
            if (_btSpanStart == null) { _btSpanStart = new int[32]; _btSpanEnd = new int[32]; }

            if (kind == BossTitleKind.Chevalier)
            {
                if (!BuildMaskInternal(text, 5, 4, ref _btMask, out _btW, out _btH, _btSpanStart, _btSpanEnd, out _btSpanCount)) return;
                BuildMaskInternal("シュヴァリエ", 2, 3, ref _btSubMask, out _btSubW, out _btSubH, null, null, out _);
                int gap = _btSubH > 0 ? 10 : 0;
                int totalH = _btSubH + gap + _btH;
                int yTop = Mathf.Clamp(135 - totalH / 2, 16, H - totalH - 16);
                _btSubX0 = (W - _btSubW) / 2;
                _btSubY0 = yTop;
                _btX0 = (W - _btW) / 2;
                _btY0 = yTop + _btSubH + gap;
            }
            else
            {
                if (!BuildMaskInternal(text, 0, 0, ref _btMask, out _btW, out _btH, _btSpanStart, _btSpanEnd, out _btSpanCount)) return;
                _btSubW = _btSubH = 0;
                int cy = kind == BossTitleKind.MirrorTwins ? 114
                       : kind == BossTitleKind.Vesca ? 138 : 135;
                _btX0 = (W - _btW) / 2;
                _btY0 = Mathf.Clamp(cy - _btH / 2, 16, H - _btH - 16);
            }

            _btKind = kind;
            _btFgR = fr; _btFgG = fg; _btFgB = fb;
            _btAcR = ar; _btAcG = ag; _btAcB = ab;

            CarveBossTitleMask(kind);
            BakeBossTitleStyle(kind);
            PrepareBossTitleFields(kind);
            // ブラインドが開いた直後 (暗転＋シルエットの静寂を 1 拍見せてから) タイトルを出す
            _btStartAt = _revealT0 + 0.16f;
            _btVanishAt = _btStartAt + BtInDur + BtHoldDur;
            _btRevealAt = _btVanishAt + BtVanishDur * BtRevealFrac;
            float endAt = Mathf.Max(_btVanishAt + BtVanishDur, _btRevealAt + BtRevealDur) + BtPostBeat;
            if (endAt > _introEnd) _introEnd = endAt;

            _btSfxEnter = _btSfxVanish = _btRevealed = false;
            _landed = false;
            _btActive = true;
            BossIntroHoldBgm = true;
        }

        private void ClearBossTitle()
        {
            _btActive = false;
            _btKind = BossTitleKind.None;
            _btPartCount = 0;
            _btSubW = _btSubH = 0;
            _btSpanCount = 0;
            ClearBossTitleStyle();
            _btSfxEnter = _btSfxVanish = _btRevealed = false;
            BossIntroHoldBgm = false;
        }

        /// <summary>Phase.Intro 中の SFX・BGM 解除・実体化フラッシュを時刻 <see cref="_t"/> に同期して発火する。</summary>
        private void UpdateBossTitle()
        {
            if (!_btActive) return;
            bool allowSfx = !GameHooks.BotDriving && !Application.isBatchMode;

            if (!_btSfxEnter && _t >= _btStartAt)
            {
                _btSfxEnter = true;
                if (allowSfx) PlayBossTitleEnterSfx(_btKind);
                if (_btKind == BossTitleKind.AshKing || _btKind == BossTitleKind.GoblinKing || _btKind == BossTitleKind.MarshLord)
                    _shake = Mathf.Max(_shake, 0.7f);
            }

            if (!_btSfxVanish)
            {
                float uOff = _btKind == BossTitleKind.GoblinKing ? 0.34f
                           : _btKind == BossTitleKind.Vesca ? 0.04f
                           : _btKind == BossTitleKind.MirrorTwins ? 0.10f : 0f;
                if (_t >= _btVanishAt + BtVanishDur * uOff)
                {
                    _btSfxVanish = true;
                    if (allowSfx) PlayBossTitleVanishSfx(_btKind);
                    if (_btKind == BossTitleKind.GoblinKing) _shake = Mathf.Max(_shake, 2.2f);
                    else if (_btKind == BossTitleKind.Chevalier) _shake = Mathf.Max(_shake, 1.1f);
                }
            }

            if (!_btRevealed && _t >= _btRevealAt)
            {
                _btRevealed = true;
                BossIntroHoldBgm = false;
                _landed = true;
                _flashE = 0.62f;
                bool heavy = _btKind == BossTitleKind.AshKing || _btKind == BossTitleKind.GoblinKing
                          || _btKind == BossTitleKind.MarshLord;
                float pitch = (heavy || _btKind == BossTitleKind.Vesca) ? 0.86f : 1.0f;
                _shake = Mathf.Max(_shake, heavy ? 1.5f : 0.8f);
                if (allowSfx) Game2DSfx.Play("enemy_appear", 0.88f, pitch);
            }
        }

        private static void PlayBossTitleEnterSfx(BossTitleKind kind)
        {
            switch (kind)
            {
                case BossTitleKind.TreasureGoblin:
                    Game2DSfx.Play("ui_open", 0.48f, 1.05f); break;
                case BossTitleKind.MirrorTwins:
                case BossTitleKind.Chevalier:
                case BossTitleKind.Judge:
                case BossTitleKind.Vesca:
                    Game2DSfx.PlayOrFallback("parry_cue", "ui_tab", 0.42f, 0.68f, 0.42f, 0.68f); break;
                default:
                    Game2DSfx.PlayOrFallback("boss_heavy_warn", "alert", 0.36f, 0.70f, 0.30f, 0.70f); break;
            }
        }

        private static void PlayBossTitleVanishSfx(BossTitleKind kind)
        {
            switch (kind)
            {
                case BossTitleKind.AshKing:
                    Game2DSfx.PlayOrFallback("sup_fire_pillar", "hit_enemy", 0.56f, 0.90f, 0.50f, 0.70f); break;
                case BossTitleKind.Chevalier:
                    Game2DSfx.Play("slash_swing", 0.84f, 1.16f); break;
                case BossTitleKind.Vesca:
                    Game2DSfx.PlayOrFallback("parry_cue", "ui_click", 0.46f, 0.52f, 0.42f, 0.58f); break;
                case BossTitleKind.GoblinKing:
                    Game2DSfx.PlayOrFallback("sup_cannon_boom", "hit_enemy", 0.74f, 0.84f, 0.65f, 0.68f); break;
                case BossTitleKind.Judge:
                    Game2DSfx.PlayOrFallback("parry_cue", "ui_confirm", 0.62f, 0.86f, 0.50f, 0.82f); break;
                case BossTitleKind.MirrorTwins:
                    Game2DSfx.PlayOrFallback("parry_success", "ui_confirm", 0.48f, 1.18f, 0.45f, 1.15f); break;
                case BossTitleKind.MarshLord:
                    Game2DSfx.Play("hit_enemy", 0.46f, 0.54f); break;
                case BossTitleKind.TreasureGoblin:
                    Game2DSfx.Play("ui_confirm", 0.56f, 1.28f); break;
            }
        }

        /// <summary>ボス登場タイトル中の背景暗転倍率 (1 = 通常、0.40〜0.52 = 暗転)。</summary>
        private float GetBossTitleBgMul()
        {
            if (!_btActive) return 1f;
            bool darkStage = _btKind == BossTitleKind.AshKing || _btKind == BossTitleKind.Vesca;
            float baseDim = darkStage ? 0.54f : 0.40f;
            if (_t < _btRevealAt) return baseDim;
            float u = Cl((_t - _btRevealAt) / BtRevealDur, 0f, 1f);
            float ease = 1f - (1f - u) * (1f - u);
            return baseDim + (1f - baseDim) * ease;
        }

        /// <summary>ボス登場タイトル中の黒シルエット濃さ (1 = 完全黒) と 1px 輪郭リム濃さを返す。</summary>
        private void GetBossTitleSilhouette(out float sil, out float rimA)
        {
            if (!_btActive) { sil = 0f; rimA = 0f; return; }
            if (_t < _btRevealAt) { sil = 1f; rimA = 1f; return; }
            float u = Cl((_t - _btRevealAt) / BtRevealDur, 0f, 1f);
            float ease = u * u * (3f - 2f * u);
            sil = 1f - ease;
            rimA = Cl(1f - u * 1.4f, 0f, 1f);
        }

        /// <summary>暗い背景上でもボスの黒シルエット輪郭 (王冠・角・マント) が読める極薄い 1px リムを描く。</summary>
        private void DrawBossSilhouetteRim(int cx, int feet, float rimA)
        {
            if (rimA <= 0.02f || _art == null) return;
            var s = _art;
            int bx = cx - _artW / 2, by = feet - _artH;
            bool darkStage = _btKind == BossTitleKind.AshKing || _btKind == BossTitleKind.Vesca;
            float a = rimA * (darkStage ? 0.46f : 0.28f);
            float rr = _btAcR * 0.55f + 110f;
            float rg = _btAcG * 0.55f + 110f;
            float rb = _btAcB * 0.55f + 110f;
            for (int j = 0; j < _artH; j++)
            {
                int sy = _artY0 + j;
                int py = by + j;
                if (py < 0 || py >= H) continue;
                for (int i = 0; i < _artW; i++)
                {
                    int sx = _artX0 + i;
                    int o = (sy * s.w + sx) * 4;
                    if (s.d[o + 3] < 128) continue;
                    bool edge = sx == 0 || sx == s.w - 1 || sy == 0 || sy == s.h - 1
                             || s.d[o - 4 + 3] < 128 || s.d[o + 4 + 3] < 128
                             || s.d[o - s.w * 4 + 3] < 128 || s.d[o + s.w * 4 + 3] < 128;
                    if (edge) _c.PutRgb(bx + i, py, rr, rg, rb, a, true);
                }
            }
        }

        /// <summary>登場タイトル再生中のスキップ入力を処理する (スキップ時は即暗転解除・BGM 復帰して true)。</summary>
        private bool TrySkipBossTitle()
        {
            if (!_btActive) return false;
            if (_t < _btStartAt + BtSkipGuard) return false;
            if (Game2DModal.Active) return false;
            if (Input.GetMouseButtonDown(0) || Input.GetKeyDown(KeyCode.Space)
                || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.Escape))
            {
                ClearBossTitle();
                _landed = true;
                _flashE = 0f;
                _phase = Phase.Idle;
                _t = 0f;
                return true;
            }
            return false;
        }

        private static bool TryResolveBossTitle(string id, out BossTitleKind kind, out string text,
            out byte fr, out byte fg, out byte fb, out byte ar, out byte ag, out byte ab)
        {
            kind = BossTitleKind.None; text = null;
            fr = fg = fb = 236; ar = ag = ab = 200;
            switch (id)
            {
                case BossIds.Layer1Goblin:
                    kind = BossTitleKind.TreasureGoblin; text = "トレジャーゴブリン";
                    fr = 246; fg = 224; fb = 152; ar = 255; ag = 248; ab = 204; return true;
                case BossIds.Layer3Goblin:
                    kind = BossTitleKind.GoblinKing; text = "ゴブリン王";
                    fr = 236; fg = 220; fb = 178; ar = 188; ag = 162; ab = 118; return true;
                case BossIds.Layer3Marsh:
                    kind = BossTitleKind.MarshLord; text = "毒沼の主";
                    fr = 226; fg = 236; fb = 192; ar = 178; ag = 244; ab = 76; return true;
                case BossIds.Layer3Mirror:
                    kind = BossTitleKind.MirrorTwins; text = "鏡の双子";
                    fr = 230; fg = 238; fb = 250; ar = 172; ag = 204; ab = 246; return true;
                case BossIds.Layer5Judgment:
                    kind = BossTitleKind.Judge; text = "審判官";
                    fr = 244; fg = 238; fb = 210; ar = 255; ag = 250; ab = 216; return true;
                case BossIds.Layer5Hidden:
                    kind = BossTitleKind.Chevalier; text = "サン=ジョリオラ";
                    fr = 248; fg = 240; fb = 220; ar = 255; ag = 252; ab = 244; return true;
                case BossIds.Layer6Ash:
                    kind = BossTitleKind.AshKing; text = "灰燼の王";
                    fr = 244; fg = 234; fb = 214; ar = 238; ag = 82; ab = 22; return true;
                case BossIds.VescaP1:
                    kind = BossTitleKind.Vesca; text = "遺物学者";
                    fr = 240; fg = 238; fb = 250; ar = 206; ag = 216; ab = 255; return true;
                default:
                    return false;
            }
        }

        private static bool BuildMaskInternal(string text, int fixedK, int fixedTrack,
            ref bool[] dst, out int outW, out int outH, int[] spanS, int[] spanE, out int spanCount)
        {
            outW = outH = spanCount = 0;
            if (string.IsNullOrEmpty(text)) return false;
            int cell = Mathf.Max(8, Game2DJpFont.Cell);
            int baseW = 0;
            for (int i = 0; i < text.Length; i++)
            {
                Game2DJpFont.TryGetGlyph(text[i], out byte adv, out _);
                baseW += adv;
            }
            if (baseW <= 0) return false;

            int k, track;
            if (fixedK > 0)
            {
                k = fixedK;
                track = fixedTrack;
            }
            else
            {
                k = 6;
                while (k > 2 && baseW * k + k * (text.Length - 1) > 450) k--;
                track = k;
            }
            int rawW = baseW * k + track * Mathf.Max(0, text.Length - 1);
            int rawH = cell * k;

            var tmp = new bool[rawW * rawH];
            int cx = 0;
            int minX = rawW, maxX = -1, minY = rawH, maxY = -1;
            int recSpans = (spanS != null && spanE != null) ? Mathf.Min(text.Length, spanS.Length) : 0;
            for (int ci = 0; ci < text.Length; ci++)
            {
                int xStart = cx;
                if (Game2DJpFont.TryGetGlyph(text[ci], out byte adv, out ushort[] rows) && rows != null)
                {
                    int rLen = Mathf.Min(cell, rows.Length);
                    for (int r = 0; r < rLen; r++)
                    {
                        int bits = rows[r];
                        if (bits == 0) continue;
                        for (int b = 0; b < 16; b++)
                        {
                            if (((bits >> (15 - b)) & 1) == 0) continue;
                            int bx0 = cx + b * k;
                            int by0 = r * k;
                            if (bx0 >= rawW || by0 >= rawH) continue;
                            int bx1 = Mathf.Min(rawW, bx0 + k);
                            int by1 = Mathf.Min(rawH, by0 + k);
                            if (bx0 < minX) minX = bx0;
                            if (bx1 - 1 > maxX) maxX = bx1 - 1;
                            if (by0 < minY) minY = by0;
                            if (by1 - 1 > maxY) maxY = by1 - 1;
                            for (int py = by0; py < by1; py++)
                            {
                                int rowOff = py * rawW;
                                for (int px = bx0; px < bx1; px++) tmp[rowOff + px] = true;
                            }
                        }
                    }
                    if (ci < recSpans) { spanS[ci] = xStart; spanE[ci] = cx + adv * k; }
                    cx += adv * k + track;
                }
                else
                {
                    int step = (cell / 2) * k;
                    if (ci < recSpans) { spanS[ci] = xStart; spanE[ci] = cx + step; }
                    cx += step + track;
                }
            }
            if (maxX < minX || maxY < minY) return false;

            outW = maxX - minX + 1;
            outH = maxY - minY + 1;
            for (int ci = 0; ci < recSpans; ci++) { spanS[ci] -= minX; spanE[ci] -= minX; }
            spanCount = recSpans;
            int n = outW * outH;
            if (dst == null || dst.Length < n) dst = new bool[n];
            for (int y = 0; y < outH; y++)
            {
                int srcOff = (minY + y) * rawW + minX;
                int dstOff = y * outW;
                for (int x = 0; x < outW; x++) dst[dstOff + x] = tmp[srcOff + x];
            }
            return true;
        }

        private static uint BtHash(uint x)
        {
            x ^= x >> 16; x *= 0x7feb352du;
            x ^= x >> 15; x *= 0x846ca68bu;
            x ^= x >> 16;
            return x;
        }

        private static float BtHash01(int a, int b, int seed)
            => (BtHash((uint)(a * 374761393 ^ b * 668265263 ^ seed * 1442695041)) & 0xFFFFu) / 65535f;

        private void PrepareBossTitleFields(BossTitleKind kind)
        {
            int w = _btW, h = _btH, n = w * h;
            if (_btField == null || _btField.Length < n) _btField = new float[n];
            if (_btParts == null) _btParts = new BossTitleParticle[BtMaxParticles];
            _btPartCount = 0;

            int seed = (int)kind * 97 + 13;
            var nA = new float[n];
            var nB = new float[n];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    nA[y * w + x] = BtHash01(x / 2, y / 2, seed);
            for (int pass = 0; pass < 2; pass++)
            {
                var src = pass == 0 ? nA : nB;
                var dst = pass == 0 ? nB : nA;
                for (int y = 0; y < h; y++)
                {
                    int ym = y > 0 ? y - 1 : 0, yp = y < h - 1 ? y + 1 : h - 1;
                    for (int x = 0; x < w; x++)
                    {
                        int xm = x > 0 ? x - 1 : 0, xp = x < w - 1 ? x + 1 : w - 1;
                        dst[y * w + x] = (src[ym * w + xm] + src[ym * w + x] + src[ym * w + xp]
                                        + src[y * w + xm] + src[y * w + x] + src[y * w + xp]
                                        + src[yp * w + xm] + src[yp * w + x] + src[yp * w + xp]) * (1f / 9f);
                    }
                }
            }

            if (kind == BossTitleKind.AshKing)
            {
                for (int i = 0; i < n; i++) nB[i] = _btMask[i] ? 1f : 0f;
                var dTmp = new float[n];
                for (int pass = 0; pass < 2; pass++)
                {
                    var src = pass == 0 ? nB : dTmp;
                    var dst = pass == 0 ? dTmp : nB;
                    for (int y = 0; y < h; y++)
                    {
                        int ym = y > 1 ? y - 2 : 0, yp = y < h - 2 ? y + 2 : h - 1;
                        for (int x = 0; x < w; x++)
                        {
                            int xm = x > 1 ? x - 2 : 0, xp = x < w - 2 ? x + 2 : w - 1;
                            dst[y * w + x] = (src[ym * w + x] + src[yp * w + x] + src[y * w + xm] + src[y * w + xp] + src[y * w + x]) * 0.2f;
                        }
                    }
                }
                for (int y = 0; y < h; y++)
                {
                    float yGrad = (1f - y / (float)Mathf.Max(1, h - 1)) * 0.30f;
                    int row = y * w;
                    for (int x = 0; x < w; x++)
                        _btField[row + x] = Mathf.Clamp01(nB[row + x] * 0.42f + nA[row + x] * 0.44f + yGrad - 0.12f);
                }
                SpawnParticlesFromMask(kind, 280, seed + 1);
            }
            else if (kind == BossTitleKind.Vesca)
            {
                // 静止・位相差消失: 外側から内側への 1×1 細ノイズ侵食＋2px 水平層ごとの位相ズレ
                var nsCoarse = BakeSmoothNoise(w, h, 5, 707);
                var nsFine = BakeSmoothNoise(w, h, 2, 709);
                float invHalfW = 1f / Mathf.Max(1f, w * 0.5f);
                for (int y = 0; y < h; y++)
                {
                    int row = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        float edgeD = 1f - Mathf.Abs(x - w * 0.5f) * invHalfW;
                        float nm = nsCoarse[row + x] * 0.62f + nsFine[row + x] * 0.38f;
                        _btField[row + x] = edgeD * 0.42f + nm * 0.58f;
                    }
                }
                if (_btRowSpd == null || _btRowSpd.Length < h) { _btRowSpd = new float[h]; _btRowJit = new float[h]; }
                for (int y = 0; y < h; y++)
                {
                    int band = y >> 1;
                    _btRowSpd[y] = 3.5f + BtHash01(band, 1, 909) * 14.5f;
                    _btRowJit[y] = BtHash01(band, 2, 909) * 0.22f;
                }
                SpawnParticlesFromMask(kind, 150, seed + 8);
            }
            else if (kind == BossTitleKind.MarshLord)
            {
                if (_btColMelt == null || _btColMelt.Length < w) _btColMelt = new float[w];
                for (int x = 0; x < w; x++)
                    _btColMelt[x] = 0.55f * BtHash01(x / 3, 7, seed) + 0.45f * BtHash01(x, 8, seed);
                for (int i = 0; i < n; i++) _btField[i] = nA[i];
                SpawnParticlesFromMask(kind, 130, seed + 3);
            }
            else if (kind == BossTitleKind.Judge)
            {
                for (int y = 0; y < h; y++)
                {
                    int row = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        float nx = Mathf.Abs(x - w * 0.5f) / Mathf.Max(1f, w * 0.5f);
                        _btField[row + x] = Mathf.Clamp01((1f - nx) * 0.65f + nA[row + x] * 0.35f);
                    }
                }
                SpawnParticlesFromMask(kind, 150, seed + 4);
            }
            else if (kind == BossTitleKind.TreasureGoblin)
            {
                for (int y = 0; y < h; y++)
                {
                    int row = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        float nx = x / (float)Mathf.Max(1, w - 1);
                        _btField[row + x] = Mathf.Clamp01(nx * 0.60f + nA[row + x] * 0.40f);
                    }
                }
                SpawnParticlesFromMask(kind, 140, seed + 5);
            }
            else if (kind == BossTitleKind.MirrorTwins)
            {
                // 双子の中央 (剣の合わせ目) から左右対称にほどける
                for (int y = 0; y < h; y++)
                {
                    int row = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        float nx = Mathf.Abs(x - w * 0.5f) / Mathf.Max(1f, w * 0.5f);
                        _btField[row + x] = Mathf.Clamp01(nx * 0.62f + nA[row + x] * 0.38f);
                    }
                }
                SpawnParticlesFromMask(kind, 84, seed + 6);
            }
            else if (kind == BossTitleKind.GoblinKing)
            {
                for (int y = 0; y < h; y++)
                {
                    int row = y * w;
                    float ny = y / (float)Mathf.Max(1, h - 1); // 下端 (接地面) から上へ砕け散る
                    for (int x = 0; x < w; x++)
                        _btField[row + x] = Mathf.Clamp01((1f - ny) * 0.45f + nA[row + x] * 0.55f);
                }
                SpawnParticlesFromMask(kind, 180, seed + 7);
            }
            else if (kind == BossTitleKind.Chevalier)
            {
                for (int y = 0; y < h; y++)
                {
                    int row = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        float nx = Mathf.Abs(x - w * 0.5f) / Mathf.Max(1f, w * 0.5f);
                        _btField[row + x] = Mathf.Clamp01((1f - nx) * 0.55f + nA[row + x] * 0.45f);
                    }
                }
            }
        }

        private void SpawnParticlesFromMask(BossTitleKind kind, int targetCount, int seed)
        {
            int w = _btW, h = _btH;
            int total = 0;
            for (int i = 0; i < w * h; i++) if (_btMask[i]) total++;
            if (total == 0) return;

            int stride = Mathf.Max(1, total / Mathf.Min(targetCount, BtMaxParticles));
            int seen = 0, pi = 0;
            for (int y = 0; y < h && pi < BtMaxParticles; y++)
            {
                int row = y * w;
                for (int x = 0; x < w && pi < BtMaxParticles; x++)
                {
                    if (!_btMask[row + x]) continue;
                    if (seen++ % stride != 0) continue;
                    float r1 = BtHash01(x, y, seed);
                    float r2 = BtHash01(x, y, seed + 17);
                    float r3 = BtHash01(x, y, seed + 31);
                    var p = new BossTitleParticle { x = (short)x, y = (short)y, variant = (byte)(r3 * 3f) };
                    switch (kind)
                    {
                        case BossTitleKind.AshKing:
                            p.t0 = _btField[row + x] * 0.80f;
                            p.life = 0.28f + r1 * 0.42f;
                            p.vx = -8f + r2 * 26f;
                            p.vy = -(42f + r1 * 72f);
                            break;
                        case BossTitleKind.MarshLord:
                            p.t0 = _btColMelt[x] * 0.40f + r1 * 0.25f;
                            p.life = 0.36f + r2 * 0.36f;
                            p.vx = (r3 - 0.5f) * 6f;
                            p.vy = 26f + r1 * 48f;
                            break;
                        case BossTitleKind.Judge:
                            p.t0 = 0.16f + _btField[row + x] * 0.58f;
                            p.life = 0.28f + r1 * 0.32f;
                            p.vx = (r2 - 0.5f) * 10f;
                            p.vy = -(16f + r1 * 28f); // 光の柱へ静かに昇る
                            break;
                        case BossTitleKind.TreasureGoblin:
                            p.t0 = _btField[row + x] * 0.68f;
                            p.life = 0.26f + r1 * 0.34f;
                            p.vx = 38f + r2 * 64f;
                            p.vy = -22f + r1 * 38f;
                            break;
                        case BossTitleKind.MirrorTwins:
                            p.t0 = _btField[row + x] * 0.60f;
                            p.life = 0.22f + r2 * 0.22f;
                            p.vx = 0f; p.vy = 0f;
                            break;
                        case BossTitleKind.GoblinKing:
                            p.t0 = 0.32f + r1 * 0.14f;
                            p.life = 0.32f + r2 * 0.30f;
                            p.vx = ((x < w / 2 ? -1f : 1f) * (24f + r1 * 68f)) + (r3 - 0.5f) * 18f;
                            p.vy = -(22f + r2 * 48f);
                            break;
                        case BossTitleKind.Vesca:
                            p.t0 = 0.14f + r1 * 0.42f;
                            p.life = 0.26f + r2 * 0.38f;
                            p.vx = 0f; p.vy = 0f;
                            p.variant = (byte)((pi % 3 == 0) ? 1 : 0);
                            break;
                    }
                    _btParts[pi++] = p;
                }
            }
            _btPartCount = pi;
        }

        /// <summary>Phase.Intro 中のボス登場タイトルを描画する (UI の前面・ブラインドの背面)。</summary>
        private void DrawBossTitle()
        {
            if (!_btActive || _phase != Phase.Intro) return;
            float lt = _t - _btStartAt;
            if (lt < 0f) return;
            float totalDur = BtInDur + BtHoldDur + BtVanishDur;
            if (lt >= totalDur) return;

            float inK = Cl(lt / BtInDur, 0f, 1f);
            float holdT = Cl((lt - BtInDur) / BtHoldDur, 0f, 1f);
            float u = Cl((lt - BtInDur - BtHoldDur) / BtVanishDur, 0f, 1f);

            // 文字背後の控えめな暗幕 (舞台暗転に自然に乗せ、実体化に合わせてスッと抜ける)
            float veilEnv = u > 0f ? Cl(1f - u * 1.15f, 0f, 1f) : inK;
            int veilTop = (_btSubH > 0 ? _btSubY0 : _btY0) - 22;
            int extraBot = _btKind == BossTitleKind.MirrorTwins ? 48 : 0;
            DrawTitleVeil(veilTop, _btY0 + _btH + 22 + extraBot, 18, 0.35f * veilEnv);

            float motifFade;
            if (u <= 0f) motifFade = inK;
            else
            {
                float rate = _btKind == BossTitleKind.MirrorTwins ? 1.4f
                           : _btKind == BossTitleKind.Vesca ? 1.45f
                           : _btKind == BossTitleKind.AshKing ? 2.0f
                           : _btKind == BossTitleKind.Judge || _btKind == BossTitleKind.TreasureGoblin ? 2.2f
                           : _btKind == BossTitleKind.MarshLord ? 3.0f
                           : _btKind == BossTitleKind.Chevalier ? 3.8f : 2.5f;
                motifFade = Cl(1f - u * rate, 0f, 1f);
            }

            // 背面モチーフ (後光・天秤・レイピア・懐中時計・鏡軸)
            if (_btKind == BossTitleKind.Vesca && u > 0f) DrawVescaWatchPhase(u);
            else DrawBtDots(_btBackDots, _btBackCount, 0, motifFade);

            int snapY = (u <= 0f && inK < 0.30f) ? 3 : 0;
            if (_btSubH > 0)
            {
                float subFade = u <= 0f ? inK : Cl(1f - u * 3.8f, 0f, 1f);
                DrawTitleSub(snapY, subFade);
            }

            if (u <= 0f)
            {
                DrawTitleSolid(_btX0, _btY0 + snapY, inK, true);
                if (_btKind == BossTitleKind.MirrorTwins && holdT > 0.04f)
                {
                    float rk = Cl((holdT - 0.04f) / 0.36f, 0f, 1f);
                    DrawMirrorReflection(rk, 0f);
                }
            }
            else
            {
                switch (_btKind)
                {
                    case BossTitleKind.AshKing:        DrawVanishAsh(u); break;
                    case BossTitleKind.MirrorTwins:    DrawVanishMirror(u); break;
                    case BossTitleKind.Chevalier:      DrawVanishChevalier(u); break;
                    case BossTitleKind.Vesca:          DrawVanishVesca(u); break;
                    case BossTitleKind.Judge:          DrawVanishJudge(u); break;
                    case BossTitleKind.MarshLord:      DrawVanishMarsh(u); break;
                    case BossTitleKind.GoblinKing:     DrawVanishGoblinKing(u); break;
                    case BossTitleKind.TreasureGoblin: DrawVanishTreasure(u); break;
                }
            }

            // 前面モチーフ (硬貨・毒滴・毒泡・白羽・星芒・停止水滴)
            DrawBtDots(_btFrontDots, _btFrontCount, snapY, motifFade);
            if (_btKind == BossTitleKind.AshKing) DrawAshAmbientSparks(lt, motifFade);
        }

        private void DrawTitleVeil(int yTop, int yBot, int feather, float maxA)
        {
            if (maxA <= 0.005f) return;
            var fb = _c.FB;
            int ya = Mathf.Max(0, yTop), yb = Mathf.Min(H, yBot);
            for (int y = ya; y < yb; y++)
            {
                int d = Mathf.Min(y - yTop, yBot - 1 - y);
                float a = Mathf.Min(1f, d / (float)Mathf.Max(1, feather)) * maxA;
                float keep = 1f - a;
                int row = y * W;
                for (int x = 0; x < W; x++)
                {
                    uint p = fb[row + x];
                    int r = (int)((p & 255u) * keep);
                    int g = (int)(((p >> 8) & 255u) * keep);
                    int b = (int)(((p >> 16) & 255u) * keep);
                    fb[row + x] = (255u << 24) | ((uint)b << 16) | ((uint)g << 8) | (uint)r;
                }
            }
        }

        private void DrawTitleSub(int dy, float alpha)
        {
            if (alpha <= 0.01f || _btSubMask == null || _btSubH <= 0) return;
            int w = _btSubW, h = _btSubH, ox = _btSubX0, oy = _btSubY0 + dy;
            var fb = _c.FB;
            uint rimPk = BattleCanvas.Pack(14, 9, 15);
            uint fgPk = BattleCanvas.Pack(232, 218, 198);
            bool full = alpha >= 0.999f;
            for (int y = 0; y < h; y++)
            {
                int py = oy + y; if (py < -1 || py > H) continue;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    if (!_btSubMask[row + x]) continue;
                    int px = ox + x;
                    if (!full && BattleCanvas.Bayer[((py + 16) & 3) * 4 + ((px + 16) & 3)] / 16f >= alpha) continue;
                    if (x == 0 || !_btSubMask[row + x - 1]) PutPk(fb, px - 1, py, rimPk);
                    if (x == w - 1 || !_btSubMask[row + x + 1]) PutPk(fb, px + 1, py, rimPk);
                    if (y == 0 || !_btSubMask[row - w + x]) PutPk(fb, px, py - 1, rimPk);
                    if (y == h - 1 || !_btSubMask[row + w + x]) PutPk(fb, px, py + 1, rimPk);
                }
            }
            for (int y = 0; y < h; y++)
            {
                int py = oy + y; if (py < 0 || py >= H) continue;
                int row = y * w; int fbRow = py * W;
                for (int x = 0; x < w; x++)
                {
                    if (!_btSubMask[row + x]) continue;
                    int px = ox + x; if (px < 0 || px >= W) continue;
                    if (!full && BattleCanvas.Bayer[(py & 3) * 4 + (px & 3)] / 16f >= alpha) continue;
                    fb[fbRow + px] = fgPk;
                }
            }
        }

        private void DrawTitleSolid(int ox, int oy, float alpha, bool rim)
        {
            int w = _btW, h = _btH;
            var fb = _c.FB;
            var col = _btCol;
            uint rimPk = _btRimPk;
            uint shPk = BattleCanvas.Pack(4, 3, 9);
            bool full = alpha >= 0.999f;

            if (rim)
            {
                for (int y = 0; y < h; y++)
                {
                    int py = oy + y; if (py < -1 || py > H) continue;
                    int row = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        if (!_btMask[row + x]) continue;
                        if (!full && BattleCanvas.Bayer[((py + 16) & 3) * 4 + ((ox + x + 16) & 3)] / 16f >= alpha) continue;
                        int px = ox + x;
                        if (x == 0 || !_btMask[row + x - 1]) PutPk(fb, px - 1, py, rimPk);
                        if (x == w - 1 || !_btMask[row + x + 1]) PutPk(fb, px + 1, py, rimPk);
                        if (y == 0 || !_btMask[row - w + x]) PutPk(fb, px, py - 1, rimPk);
                        if (y == h - 1 || !_btMask[row + w + x]) PutPk(fb, px, py + 1, _btDropShadow1 ? shPk : rimPk);
                    }
                }
            }
            for (int y = 0; y < h; y++)
            {
                int py = oy + y; if (py < 0 || py >= H) continue;
                int row = y * w;
                int fbRow = py * W;
                for (int x = 0; x < w; x++)
                {
                    if (!_btMask[row + x]) continue;
                    int px = ox + x; if (px < 0 || px >= W) continue;
                    if (!full && BattleCanvas.Bayer[(py & 3) * 4 + (px & 3)] / 16f >= alpha) continue;
                    fb[fbRow + px] = col[row + x];
                }
            }
        }

        private bool IsMaskOuter(int x, int y, int row)
            => x == 0 || !_btMask[row + x - 1] || x == _btW - 1 || !_btMask[row + x + 1]
            || y == 0 || !_btMask[row - _btW + x] || y == _btH - 1 || !_btMask[row + _btW + x];

        private static void PutPk(uint[] fb, int x, int y, uint pk)
        {
            if ((uint)x < (uint)W && (uint)y < (uint)H) fb[y * W + x] = pk;
        }

        private static void PutRim4(uint[] fb, int px, int py, uint rimPk)
        {
            PutPk(fb, px - 1, py, rimPk);
            PutPk(fb, px + 1, py, rimPk);
            PutPk(fb, px, py - 1, rimPk);
            PutPk(fb, px, py + 1, rimPk);
        }

        private void DrawVanishAsh(float u)
        {
            int w = _btW, h = _btH, ox = _btX0, oy = _btY0;
            var fb = _c.FB;
            var cols = _btCol;
            uint rimPk = _btRimPk;
            uint hotPk = BattleCanvas.Pack(255, 178, 62);
            uint embPk = BattleCanvas.Pack(_btAcR, _btAcG, _btAcB);
            uint ashPk = BattleCanvas.Pack(58, 34, 30);
            uint smokePk = BattleCanvas.Pack(116, 102, 108);
            float cut = u * 1.10f - 0.04f;

            for (int y = 0; y < h; y++)
            {
                int py = oy + y; int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    if (_btMask[row + x] && _btField[row + x] > cut + 0.07f && IsMaskOuter(x, y, row))
                        PutRim4(fb, ox + x, py, rimPk);
                }
            }
            for (int y = 0; y < h; y++)
            {
                int py = oy + y; if (py < 0 || py >= H) continue;
                int row = y * w; int fbRow = py * W;
                for (int x = 0; x < w; x++)
                {
                    if (!_btMask[row + x]) continue;
                    int px = ox + x; if (px < 0 || px >= W) continue;
                    float fv = _btField[row + x];
                    if (fv > cut + 0.10f) fb[fbRow + px] = cols[row + x];
                    else if (fv > cut + 0.045f) fb[fbRow + px] = hotPk;
                    else if (fv > cut) fb[fbRow + px] = embPk;
                    else if (fv > cut - 0.045f) fb[fbRow + px] = ashPk;
                }
            }
            for (int i = 0; i < _btPartCount; i++)
            {
                var p = _btParts[i];
                float age = u - p.t0;
                if (age < 0f || age >= p.life) continue;
                float k = age / p.life;
                int px = ox + p.x + Mathf.RoundToInt(p.vx * age + Mathf.Sin(age * 20f + i) * 3f);
                int py = oy + p.y + Mathf.RoundToInt(p.vy * age);
                uint col = p.variant == 0 ? (k < 0.45f ? hotPk : embPk)
                         : (p.variant == 1 ? embPk : (k > 0.6f ? ashPk : smokePk));
                PutPk(fb, px, py, col);
            }
        }

        private void DrawMirrorReflection(float strength, float u)
        {
            int w = _btW, h = _btH, ox = _btX0;
            int lineY = _btY0 + h + 4;
            int rx0 = Mathf.Max(8, ox - 36), rx1 = Mathf.Min(W - 8, ox + w + 36);
            if (lineY >= 0 && lineY < H)
            {
                for (int x = rx0; x < rx1; x++)
                {
                    float fade = Mathf.Min(1f, Mathf.Min(x - rx0, rx1 - 1 - x) / 42f) * strength * 0.85f;
                    _c.PutRgb(x, lineY, 226f, 238f, 255f, fade, false);
                }
            }
            float amp = 0.45f + u * 3.0f;
            float phase = u * 16f;
            int maxDy = Mathf.RoundToInt(h * Mathf.Clamp01(strength * 1.15f));
            for (int dy = 0; dy < maxDy; dy++)
            {
                int py = lineY + 2 + dy;
                if (py >= H) break;
                int srcY = h - 1 - dy;
                int wob = Mathf.RoundToInt(Mathf.Sin(dy * 0.30f - phase) * amp);
                float a = strength * (0.56f * (1f - dy / (float)Mathf.Max(1, h + 12)));
                int row = srcY * w;
                for (int x = 0; x < w; x++)
                {
                    if (!_btMask[row + x]) continue;
                    int px = ox + x + wob;
                    if (px < 0 || px >= W) continue;
                    if (u > 0f && _btField[row + x] < u * 1.06f) continue;
                    _c.PutRgb(px, py, 172f, 194f, 228f, a, false);
                }
            }
        }

        private void DrawVanishMirror(float u)
        {
            int w = _btW, h = _btH, ox = _btX0, oy = _btY0;
            var fb = _c.FB;
            var cols = _btCol;
            uint rimPk = _btRimPk;
            float cut = u * 1.06f;

            for (int y = 0; y < h; y++)
            {
                int py = oy + y; int row = y * w;
                for (int x = 0; x < w; x++)
                    if (_btMask[row + x] && _btField[row + x] >= cut && IsMaskOuter(x, y, row))
                        PutRim4(fb, ox + x, py, rimPk);
            }
            for (int y = 0; y < h; y++)
            {
                int py = oy + y; if (py < 0 || py >= H) continue;
                int row = y * w; int fbRow = py * W;
                for (int x = 0; x < w; x++)
                {
                    if (!_btMask[row + x] || _btField[row + x] < cut) continue;
                    int px = ox + x; if (px < 0 || px >= W) continue;
                    fb[fbRow + px] = _btField[row + x] < cut + 0.04f ? BattleCanvas.Pack(255, 255, 255) : cols[row + x];
                }
            }
            DrawMirrorReflection(Cl(1f - u * 0.9f, 0f, 1f), u);

            for (int i = 0; i < _btPartCount; i++)
            {
                var p = _btParts[i];
                float age = u - p.t0;
                if (age < 0f || age >= p.life) continue;
                float k = Mathf.Sin((age / p.life) * Mathf.PI);
                DrawCrossSparkle(ox + p.x, oy + p.y, k);
                int ry = oy + h + 4 + (h - 1 - p.y);
                if (ry < H && (i & 1) == 0) DrawCrossSparkle(ox + p.x, ry, k * 0.85f);
            }
        }

        private void DrawCrossSparkle(int cx, int cy, float k)
        {
            if (k < 0.12f) return;
            int arm = k > 0.72f ? 4 : (k > 0.40f ? 3 : 2);
            _c.PutRgb(cx, cy, 255f, 255f, 255f, 1f, true);
            for (int d = 1; d <= arm; d++)
            {
                float a = Mathf.Min(1f, k * (1.15f - d / (arm + 1.2f)));
                _c.PutRgb(cx - d, cy, 232f, 244f, 255f, a, true);
                _c.PutRgb(cx + d, cy, 232f, 244f, 255f, a, true);
                _c.PutRgb(cx, cy - d, 232f, 244f, 255f, a, true);
                _c.PutRgb(cx, cy + d, 232f, 244f, 255f, a, true);
            }
        }

        private void DrawVanishChevalier(float u)
        {
            int w = _btW, h = _btH, ox = _btX0, oy = _btY0;
            var fb = _c.FB;
            var cols = _btCol;
            uint rimPk = _btRimPk;

            float slideU = Cl((u - 0.30f) / 0.70f, 0f, 1f);
            float ease = slideU * slideU * (3f - 2f * slideU);
            int shiftX = Mathf.RoundToInt(ease * 38f);
            int shiftY = Mathf.RoundToInt(ease * 8f);
            float cut = slideU * 1.12f;
            bool split = u >= 0.12f;

            for (int pass = 0; pass < 2; pass++)
            {
                for (int y = 0; y < h; y++)
                {
                    int row = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        if (!_btMask[row + x]) continue;
                        if (slideU > 0f && _btField[row + x] < cut) continue;
                        float cutY = h * 0.68f - (x / (float)Mathf.Max(1, w)) * (h * 0.36f);
                        bool upper = y < cutY;
                        if (split && u < 0.30f && Mathf.Abs(y - cutY) < 0.85f) continue;
                        int px = ox + x + (upper ? shiftX : -shiftX);
                        int py = oy + y + (upper ? -shiftY : shiftY);
                        if (pass == 0)
                        {
                            if (IsMaskOuter(x, y, row)) PutRim4(fb, px, py, rimPk);
                        }
                        else
                        {
                            bool nearCut = split && Mathf.Abs(y - cutY) < 1.8f && u < 0.45f;
                            PutPk(fb, px, py, nearCut ? BattleCanvas.Pack(255, 255, 255) : cols[row + x]);
                        }
                    }
                }
            }

            // 3px -> 1px 鋭利な斜め白一閃
            if (u < 0.24f)
            {
                float fk = Cl(u / 0.08f, 0f, 1f);
                float fa = u < 0.12f ? 1f : Cl(1f - (u - 0.12f) / 0.12f, 0f, 1f);
                int lx0 = ox - 36, ly0 = oy + Mathf.RoundToInt(h * 0.78f);
                int lx1 = ox + w + 36, ly1 = oy + Mathf.RoundToInt(h * 0.22f);
                int ex = Mathf.RoundToInt(Mathf.Lerp(lx0, lx1, fk));
                int ey = Mathf.RoundToInt(Mathf.Lerp(ly0, ly1, fk));
                int lw = u < 0.10f ? 3 : 1;
                _c.Line(lx0, ly0, ex, ey, new Col(255, 246, 214), lw, fa * 0.55f, true);
                _c.Line(lx0, ly0, ex, ey, new Col(255, 255, 255), 1, fa, true);
            }
        }

        private void DrawVescaWatchPhase(float u)
        {
            if (u >= 0.72f || _btBackDots == null || _btBackCount <= 0) return;
            if (u < 0.04f) { DrawBtDots(_btBackDots, _btBackCount, 0, 1f); return; }
            if (u < 0.09f) { DrawBtDots(_btBackDots, _btBackCount, 0, 1.15f); return; }

            const float Inv255 = 1f / 255f;
            const int cx = W / 2, cy = 138;
            float cutR = 215f * (1f - Mathf.Pow(Cl((u - 0.08f) / 0.60f, 0f, 1f), 1.15f));
            bool hasRing = u >= 0.10f;
            for (int i = 0; i < _btBackCount; i++)
            {
                var d = _btBackDots[i];
                float dx = d.x - cx, dy = d.y - cy;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                if (r > cutR + 6f) continue;
                float wa = Cl((cutR - r) * (1f / 22f), 0f, 1f);
                float ringHi = hasRing ? Cl(1f - Mathf.Abs(r - cutR) * (1f / 6f), 0f, 1f) * 0.75f : 0f;
                float mul = wa + ringHi;
                if (mul > 0.005f) _c.PutRgb(d.x, d.y, d.r, d.g, d.b, d.a * Inv255 * mul, d.add != 0);
            }
        }

        private void DrawTitleSolidInverted(int ox, int oy)
        {
            int w = _btW, h = _btH;
            var fb = _c.FB;
            var cols = _btCol;
            uint rimPk = BattleCanvas.Pack(232, 238, 255);
            const float Inv255 = 1f / 255f;
            for (int y = 0; y < h; y++)
            {
                int py = oy + y; if (py < -1 || py > H) continue;
                int row = y * w;
                for (int x = 0; x < w; x++)
                    if (_btMask[row + x] && IsMaskOuter(x, y, row))
                        PutRim4(fb, ox + x, py, rimPk);
            }
            for (int y = 0; y < h; y++)
            {
                int py = oy + y; if ((uint)py >= (uint)H) continue;
                int row = y * w; int fbRow = py * W;
                for (int x = 0; x < w; x++)
                {
                    if (!_btMask[row + x]) continue;
                    int px = ox + x; if ((uint)px >= (uint)W) continue;
                    uint pk = cols[row + x];
                    float lum = ((pk & 255u) * 0.25f + ((pk >> 8) & 255u) * 0.35f + ((pk >> 16) & 255u) * 0.40f) * Inv255;
                    float il = Cl(1f - lum, 0f, 1f);
                    byte r = (byte)Mathf.Clamp(Mathf.RoundToInt(10f + Mathf.Pow(il, 1.35f) * 212f), 0, 255);
                    byte g = (byte)Mathf.Clamp(Mathf.RoundToInt(10f + Mathf.Pow(il, 1.30f) * 222f), 0, 255);
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(22f + Mathf.Pow(il, 1.20f) * 230f), 0, 255);
                    fb[fbRow + px] = BattleCanvas.Pack(r, g, b);
                }
            }
        }

        private void DrawVanishVesca(float u)
        {
            int w = _btW, h = _btH, ox = _btX0, oy = _btY0;
            if (u < 0.04f) { DrawTitleSolid(ox, oy, 1f, true); return; }
            if (u < 0.09f) { DrawTitleSolidInverted(ox, oy); return; }

            var fb = _c.FB;
            var cols = _btCol;
            uint hiPk = BattleCanvas.Pack(232, 240, 255);
            uint midPk = BattleCanvas.Pack(146, 158, 198);
            uint rimPk = _btRimPk;

            if (u < 0.86f)
            {
                float eu = Cl((u - 0.09f) / 0.62f, 0f, 1f);
                float pulse = eu * 0.65f + (Mathf.Floor(eu * 6f) * (1f / 6f)) * 0.35f;
                float pulsePow = Mathf.Pow(pulse, 1.35f);
                int gx0 = Mathf.Max(4, ox - 16);
                int gx1 = Mathf.Min(W - 4, ox + w + 16);

                for (int y = 0; y < h; y++)
                {
                    float jit = _btRowJit[y];
                    float ru = Cl((eu - jit) / Mathf.Max(0.25f, 1f - jit), 0f, 1f);
                    if (ru >= 0.99f) continue;
                    int gy = oy + y; if ((uint)gy >= (uint)H) continue;
                    int dir = ((y >> 1) & 1) == 0 ? 1 : -1;
                    int shift = Mathf.RoundToInt(dir * _btRowSpd[y] * pulsePow);
                    float cut = ru * 1.18f - 0.08f;

                    if (y % 7 == 0 && ru > 0.20f && ru < 0.72f)
                    {
                        float ga = Mathf.Sin(((ru - 0.20f) / 0.52f) * Mathf.PI) * 0.28f;
                        for (int gx = gx0; gx < gx1; gx += 2)
                            _c.PutRgb(gx, gy, 186f, 200f, 236f, ga, true);
                    }

                    int row = y * w; int fbRow = gy * W;
                    int byRow = (gy & 3) * 4;
                    bool showGhost = ru > 0.10f && ru < 0.55f;
                    float ghostA = showGhost ? 0.30f * (1f - ru / 0.55f) : 0f;
                    int halfShift = shift / 2;

                    for (int x = 0; x < w; x++)
                    {
                        if (!_btMask[row + x]) continue;
                        float fv = _btField[row + x];
                        if (fv < cut) continue;
                        int px = ox + x + shift; if ((uint)px >= (uint)W) continue;
                        float margin = fv - cut;
                        if (margin < 0.055f)
                        {
                            fb[fbRow + px] = hiPk;
                        }
                        else if (margin < 0.14f)
                        {
                            fb[fbRow + px] = (BattleCanvas.Bayer[byRow + (px & 3)] / 16f < margin / 0.14f) ? midPk : rimPk;
                        }
                        else
                        {
                            if (showGhost && ((x + y) & 3) == 0)
                            {
                                int gpx = ox + x - halfShift;
                                if ((uint)gpx < (uint)W) _c.PutRgb(gpx, gy, 124f, 134f, 174f, ghostA, true);
                            }
                            fb[fbRow + px] = cols[row + x];
                        }
                    }
                }
            }

            // 空中で静止したまま静かに点滅して消える 1×1 水滴・微粒子
            for (int i = 0; i < _btPartCount; i++)
            {
                var p = _btParts[i];
                float age = u - p.t0;
                if (age < 0f || age >= p.life) continue;
                float sa = Mathf.Pow(Mathf.Sin((age / p.life) * Mathf.PI), 0.7f);
                int px = ox + p.x, py = oy + p.y;
                if (p.variant == 1)
                {
                    _c.PutRgb(px, py, 242f, 248f, 255f, sa * 0.92f, true);
                    _c.PutRgb(px, py - 1, 176f, 196f, 238f, sa * 0.42f, true);
                }
                else
                {
                    _c.PutRgb(px, py, 196f, 210f, 244f, sa * 0.78f, true);
                }
            }
        }

        private void DrawVanishJudge(float u)
        {
            int w = _btW, h = _btH, ox = _btX0, oy = _btY0;
            var fb = _c.FB;
            var cols = _btCol;
            uint rimPk = _btRimPk;
            uint dustPk = BattleCanvas.Pack(242, 236, 198);
            float eu = Cl((u - 0.16f) / 0.84f, 0f, 1f);
            float cut = eu * 1.06f;

            for (int pass = 0; pass < 2; pass++)
            {
                for (int y = 0; y < h; y++)
                {
                    int py = oy + y; int row = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        if (!_btMask[row + x] || _btField[row + x] < cut) continue;
                        if (pass == 0) { if (IsMaskOuter(x, y, row)) PutRim4(fb, ox + x, py, rimPk); }
                        else PutPk(fb, ox + x, py, _btField[row + x] < cut + 0.04f ? BattleCanvas.Pack(255, 255, 240) : cols[row + x]);
                    }
                }
            }
            // 3px -> 1px の鮮明な水平審判光線＋中央星芒
            if (u < 0.34f)
            {
                float ba = u < 0.10f ? u / 0.10f : 1f - (u - 0.10f) / 0.24f;
                int half = Mathf.RoundToInt((w * 0.5f + 72f) * Cl(u / 0.10f, 0f, 1f));
                int my = oy + h / 2;
                int bh = u < 0.14f ? 3 : 1;
                _c.Rect(W / 2 - half, my - bh / 2, half * 2, bh, new Col(_btAcR, _btAcG, _btAcB), ba * 0.72f, true);
                _c.Rect(W / 2 - half, my, half * 2, 1, new Col(255, 255, 255), ba, true);
                DrawCrossSparkle(W / 2, my, ba);
            }
            for (int i = 0; i < _btPartCount; i++)
            {
                var p = _btParts[i];
                float age = u - p.t0;
                if (age < 0f || age >= p.life) continue;
                PutPk(fb, ox + p.x + Mathf.RoundToInt(p.vx * age), oy + p.y + Mathf.RoundToInt(p.vy * age), dustPk);
            }
        }

        private void DrawVanishMarsh(float u)
        {
            int w = _btW, h = _btH, ox = _btX0, oy = _btY0;
            var fb = _c.FB;
            var cols = _btCol;
            uint rimPk = _btRimPk;
            uint acPk = BattleCanvas.Pack(_btAcR, _btAcG, _btAcB);
            uint dkPk = BattleCanvas.Pack(64, 24, 84);

            for (int pass = 0; pass < 2; pass++)
            {
                for (int x = 0; x < w; x++)
                {
                    float melt = Mathf.Max(0f, u * 1.48f - _btColMelt[x] * 0.45f);
                    if (melt >= 1.05f) continue;
                    int drop = Mathf.RoundToInt(melt * melt * 26f);
                    int keepBot = h - Mathf.RoundToInt(melt * h); // 下端からドロッと溶け落ちる
                    int px = ox + x;
                    for (int y = 0; y < keepBot; y++)
                    {
                        if (!_btMask[y * w + x]) continue;
                        int py = oy + y + drop;
                        if (pass == 0)
                        {
                            if (IsMaskOuter(x, y, y * w) || y >= keepBot - 1) PutRim4(fb, px, py, rimPk);
                        }
                        else
                        {
                            bool isDrip = (keepBot - y <= 5) || (melt > 0.25f && _btField[y * w + x] < melt * 0.72f);
                            PutPk(fb, px, py, isDrip ? acPk : cols[y * w + x]);
                        }
                    }
                }
            }
            for (int i = 0; i < _btPartCount; i++)
            {
                var p = _btParts[i];
                float age = u - p.t0;
                if (age < 0f || age >= p.life) continue;
                int px = ox + p.x + Mathf.RoundToInt(p.vx * age);
                int py = oy + p.y + Mathf.RoundToInt(p.vy * age + 100f * age * age);
                PutPk(fb, px, py, acPk);
                PutPk(fb, px, py - 1, dkPk);
                PutPk(fb, px, py - 2, rimPk);
            }
        }

        private void DrawVanishGoblinKing(float u)
        {
            int w = _btW, h = _btH, ox = _btX0, oy = _btY0;
            var fb = _c.FB;
            if (u < 0.34f)
            {
                int jx = u < 0.10f ? (((int)(u * 80f) & 1) == 0 ? 2 : -2) : 0;
                float du = Cl((u - 0.10f) / 0.24f, 0f, 1f);
                int drop = Mathf.RoundToInt(du * du * 44f);
                DrawTitleSolid(ox + jx, oy + drop, 1f, true);
                return;
            }
            float su = Cl((u - 0.34f) / 0.66f, 0f, 1f);
            int slamY = oy + 44;
            var cols = _btCol;
            uint fgPk = BattleCanvas.Pack(156, 140, 114);
            uint dustPk = BattleCanvas.Pack(_btAcR, _btAcG, _btAcB);
            uint rimPk = _btRimPk;
            float cut = su * 1.18f;

            if (cut < 1.05f)
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int y = 0; y < h; y++)
                    {
                        int py = slamY + y; int row = y * w;
                        for (int x = 0; x < w; x++)
                        {
                            if (!_btMask[row + x] || _btField[row + x] < cut) continue;
                            if (pass == 0) { if (IsMaskOuter(x, y, row)) PutRim4(fb, ox + x, py, rimPk); }
                            else PutPk(fb, ox + x, py, _btField[row + x] < cut + 0.05f ? dustPk : cols[row + x]);
                        }
                    }
                }
            }
            for (int i = 0; i < _btPartCount; i++)
            {
                var p = _btParts[i];
                float age = u - p.t0;
                if (age < 0f || age >= p.life) continue;
                int px = ox + p.x + Mathf.RoundToInt(p.vx * age);
                int py = slamY + p.y + Mathf.RoundToInt(p.vy * age + 130f * age * age);
                PutPk(fb, px, py, p.variant == 0 ? fgPk : dustPk);
            }
        }

        private void DrawVanishTreasure(float u)
        {
            int w = _btW, h = _btH, ox = _btX0, oy = _btY0;
            var fb = _c.FB;
            var cols = _btCol;
            uint fgPk = BattleCanvas.Pack(_btFgR, _btFgG, _btFgB);
            uint rimPk = _btRimPk;
            uint glintPk = BattleCanvas.Pack(_btAcR, _btAcG, _btAcB);
            float cut = u * 1.08f;

            for (int pass = 0; pass < 2; pass++)
            {
                for (int y = 0; y < h; y++)
                {
                    int py = oy + y; int row = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        if (!_btMask[row + x]) continue;
                        float fv = _btField[row + x];
                        if (fv < cut) continue;
                        if (pass == 0) { if (IsMaskOuter(x, y, row)) PutRim4(fb, ox + x, py, rimPk); }
                        else PutPk(fb, ox + x, py, fv < cut + 0.05f ? glintPk : cols[row + x]);
                    }
                }
            }
            // 明るい洞窟背景でも埋もれない 1px 暗縁付き金粉/コインきらめき粒
            for (int i = 0; i < _btPartCount; i++)
            {
                var p = _btParts[i];
                float age = u - p.t0;
                if (age < 0f || age >= p.life) continue;
                int px = ox + p.x + Mathf.RoundToInt(p.vx * age);
                int py = oy + p.y + Mathf.RoundToInt(p.vy * age + Mathf.Sin(age * 22f + i) * 3f);
                bool blink = ((int)(age * 28f) + i) % 3 == 0;
                PutPk(fb, px + 1, py + 1, rimPk);
                PutPk(fb, px, py, blink ? glintPk : fgPk);
                if (p.variant == 0)
                {
                    PutPk(fb, px + 1, py, fgPk);
                    PutPk(fb, px, py + 1, blink ? glintPk : BattleCanvas.Pack(196, 148, 52));
                }
            }
        }
    }
}
