using System;
using System.Collections.Generic;
using System.Globalization;

namespace AutoTest
{
    /// <summary>
    /// Ultra 4 頭モデル (UMAC+UATT / UWIR / UNAV) のロジット出力に対する有界合理性サンプラー (案 B)。
    /// <list type="bullet">
    /// <item><b>完全 1-bit 互換</b>: 全温度=0 かつ 知識バイアス σ=0 のとき (既定の <c>Ultra</c> および <c>UltraAdvisor</c>) は
    /// 従来の <c>argmax</c> と 1 ビット単位で同一の選択を行い、乱数も一切消費しない。</item>
    /// <item><b>GameRng 非消費</b>: 決定論 SplitMix64 PRNG を独自保持し、同一シード対比較 (McNemar) を壊さない。</item>
    /// <item><b>案 B（ラン単位のアイテム認識バイアス σ）</b>: ラン開始時に各アイテム・カード・武器・賽トークンへ
    /// 固定の認識誤差 <c>bias[tok] ~ N(0, σ)</c> を割り当て、取得系ポートは <c>+bias</c>、手放し系ポート (売却・交換出し・削除) は <c>-bias</c> で整合させる。</item>
    /// <item><b>暴走ガード</b>: 悪手上限カット (<c>LogitCap</c>)、ショップの非 argmax リロール上限 (<c>ShopNonArgmaxRerollCap</c>)、
    /// 戦闘配線の致死回避マスク (<c>blockedMask</c>) を備える。</item>
    /// </list>
    /// </summary>
    public static class UltraSkillSampler
    {
        // ── プリセット既定値 (2026-12-16 難易度0 同シード 1,000 ラン較正済み) ──
        //   Ultra 97.8% > SuperV2 72.1% (やりこみ層) > OptimalV2 49.9% (中堅層) > Naive 36.5% (初心者)
        //   出力スケール比 (UWIR L2=1.15 : UMAC L2=2.84 : UNAV L2=5.19) に合わせ Tw < Tm < Tn で均等弱体化。
        public const float SuperV2DefaultTempMacro      = 1.45f;
        public const float SuperV2DefaultTempWire       = 1.15f;
        public const float SuperV2DefaultTempNav        = 2.50f;
        public const float SuperV2DefaultLogitCap       = 8.50f;
        public const float SuperV2DefaultKnowledgeSigma = 2.80f;
        public const int   SuperV2DefaultShopRerollCap  = 1;

        public const float OptimalV2DefaultTempMacro      = 1.95f;
        public const float OptimalV2DefaultTempWire       = 2.00f;
        public const float OptimalV2DefaultTempNav        = 3.20f;
        public const float OptimalV2DefaultLogitCap       = 10.50f;
        public const float OptimalV2DefaultKnowledgeSigma = 4.50f;
        public const int   OptimalV2DefaultShopRerollCap  = 1;

        private const int VocabSize = 512;
        private const float MaxBiasZ = 2.5f;

        public static float TempMacro { get; private set; }
        public static float TempWire { get; private set; }
        public static float TempNav { get; private set; }
        public static float LogitCap { get; private set; }
        public static float KnowledgeSigma { get; private set; }
        public static int ShopNonArgmaxRerollCap { get; private set; } = -1;

        public static bool IsActive =>
            TempMacro > 0f || TempWire > 0f || TempNav > 0f || KnowledgeSigma > 0f;

        private static ulong _rngState = 0x9E3779B97F4A7C15UL;
        private static readonly float[] _tokenBias = new float[VocabSize];
        private static bool _hasBias;
        private static float[] _effBuf = new float[64];
        private static double[] _weightBuf = new double[64];
        private static bool _inShopSession;
        private static int _shopNonArgmaxRerolls;

        public readonly struct Snapshot
        {
            public readonly float TempMacro, TempWire, TempNav, LogitCap, KnowledgeSigma;
            public readonly int ShopNonArgmaxRerollCap;
            public readonly bool HasBias;
            public readonly bool InShopSession;
            public readonly int ShopNonArgmaxRerolls;

            public Snapshot(float tm, float tw, float tn, float cap, float ks, int rc, bool hb, bool inShop, int rr)
            {
                TempMacro = tm; TempWire = tw; TempNav = tn; LogitCap = cap; KnowledgeSigma = ks;
                ShopNonArgmaxRerollCap = rc; HasBias = hb; InShopSession = inShop; ShopNonArgmaxRerolls = rr;
            }
        }

        public static Snapshot Capture() =>
            new Snapshot(TempMacro, TempWire, TempNav, LogitCap, KnowledgeSigma,
                ShopNonArgmaxRerollCap, _hasBias, _inShopSession, _shopNonArgmaxRerolls);

        public static void Restore(in Snapshot s)
        {
            TempMacro = s.TempMacro;
            TempWire = s.TempWire;
            TempNav = s.TempNav;
            LogitCap = s.LogitCap;
            KnowledgeSigma = s.KnowledgeSigma;
            ShopNonArgmaxRerollCap = s.ShopNonArgmaxRerollCap;
            _hasBias = s.HasBias;
            _inShopSession = s.InShopSession;
            _shopNonArgmaxRerolls = s.ShopNonArgmaxRerolls;
        }

        /// <summary>UltraAdvisor 用に一時的に完全 greedy (argmax) へ切り替える。Restore で復帰すること。</summary>
        public static Snapshot DisableTemporarily()
        {
            var snap = Capture();
            TempMacro = 0f;
            TempWire = 0f;
            TempNav = 0f;
            LogitCap = 0f;
            KnowledgeSigma = 0f;
            ShopNonArgmaxRerollCap = -1;
            _hasBias = false;
            _inShopSession = false;
            _shopNonArgmaxRerolls = 0;
            return snap;
        }

        public static void Clear()
        {
            TempMacro = 0f;
            TempWire = 0f;
            TempNav = 0f;
            LogitCap = 0f;
            KnowledgeSigma = 0f;
            ShopNonArgmaxRerollCap = -1;
            _hasBias = false;
            _inShopSession = false;
            _shopNonArgmaxRerolls = 0;
            Array.Clear(_tokenBias, 0, _tokenBias.Length);
        }

        /// <summary>技量プリセットと個別ノブ (負値 = プリセット既定を使用) から有効パラメータを確定する。</summary>
        public static void Configure(
            AutoRunner.WiringSkill skill,
            float tempMacroOverride,
            float tempWireOverride,
            float tempNavOverride,
            float logitCapOverride,
            float knowledgeSigmaOverride,
            int shopRerollCapOverride)
        {
            float dm = 0f, dw = 0f, dn = 0f, dc = 0f, ds = 0f;
            int dr = -1;
            if (skill == AutoRunner.WiringSkill.SuperV2)
            {
                dm = SuperV2DefaultTempMacro;
                dw = SuperV2DefaultTempWire;
                dn = SuperV2DefaultTempNav;
                dc = SuperV2DefaultLogitCap;
                ds = SuperV2DefaultKnowledgeSigma;
                dr = SuperV2DefaultShopRerollCap;
            }
            else if (skill == AutoRunner.WiringSkill.OptimalV2)
            {
                dm = OptimalV2DefaultTempMacro;
                dw = OptimalV2DefaultTempWire;
                dn = OptimalV2DefaultTempNav;
                dc = OptimalV2DefaultLogitCap;
                ds = OptimalV2DefaultKnowledgeSigma;
                dr = OptimalV2DefaultShopRerollCap;
            }

            TempMacro = tempMacroOverride >= 0f ? tempMacroOverride : dm;
            TempWire = tempWireOverride >= 0f ? tempWireOverride : dw;
            TempNav = tempNavOverride >= 0f ? tempNavOverride : dn;
            LogitCap = logitCapOverride >= 0f ? logitCapOverride : dc;
            KnowledgeSigma = knowledgeSigmaOverride >= 0f ? knowledgeSigmaOverride : ds;
            ShopNonArgmaxRerollCap = shopRerollCapOverride >= 0 ? shopRerollCapOverride : dr;

            if (KnowledgeSigma <= 0f)
            {
                _hasBias = false;
                Array.Clear(_tokenBias, 0, _tokenBias.Length);
            }
        }

        /// <summary>ラン開始時に非 GameRng の決定論ストリームとラン固定アイテム認識バイアスを初期化する。</summary>
        public static void BeginRun(int runIndex, ulong masterSeed)
        {
            ulong idxU = (ulong)(uint)runIndex;
            _rngState = Mix64(masterSeed ^ (idxU * 0x9E3779B97F4A7C15UL) ^ 0xBF58476D1CE4E5B9UL);
            if (_rngState == 0UL) _rngState = 0x9E3779B97F4A7C15UL;
            _inShopSession = false;
            _shopNonArgmaxRerolls = 0;

            Array.Clear(_tokenBias, 0, _tokenBias.Length);
            if (KnowledgeSigma <= 0f)
            {
                _hasBias = false;
                return;
            }

            // 認識バイアス生成は行動ストリームと独立シードにし、意思決定順が変わっても同じランの認識表を保つ
            ulong bState = Mix64(masterSeed ^ (idxU * 0x94D049BB133111EBUL) ^ 0x517CC1B727220A95UL);
            if (bState == 0UL) bState = 0x94D049BB133111EBUL;
            float sig = KnowledgeSigma;

            // パッシブ秘宝 (1..229, 490..509)
            for (int tok = 1; tok < 230; tok++)
                _tokenBias[tok] = ClampBias(NextGaussian(ref bState)) * sig;
            for (int tok = UltraMacroPolicy.PassiveOverflowStart; tok < UltraMacroPolicy.PassiveOverflowEnd; tok++)
                _tokenBias[tok] = ClampBias(NextGaussian(ref bState)) * sig;

            // 武器 (230..255) & 賽 (256..275)
            for (int tok = 230; tok < 276; tok++)
                _tokenBias[tok] = ClampBias(NextGaussian(ref bState)) * sig;

            // 端子カード (基本 300..369・強化+ 370..439 は基本カードと強相関)
            for (int tok = 300; tok < 370; tok++)
                _tokenBias[tok] = ClampBias(NextGaussian(ref bState)) * sig;
            for (int k = 0; k < 70; k++)
            {
                float diff = ClampBias(NextGaussian(ref bState)) * sig;
                _tokenBias[370 + k] = 0.85f * _tokenBias[300 + k] + 0.15f * diff;
            }

            // 消耗品 (440..465)
            for (int tok = 440; tok < 466; tok++)
                _tokenBias[tok] = ClampBias(NextGaussian(ref bState)) * sig;

            _hasBias = true;
        }

        public static void BeginShop()
        {
            _inShopSession = true;
            _shopNonArgmaxRerolls = 0;
        }

        public static void EndShop()
        {
            _inShopSession = false;
            _shopNonArgmaxRerolls = 0;
        }

        /// <summary>テスト・診断用: 現在のランの特定トークン認識バイアス値を読む。</summary>
        public static float TokenBiasOf(int tok)
            => (tok >= 0 && tok < VocabSize) ? _tokenBias[tok] : 0f;

        /// <summary>UMAC+UATT (マクロ全 8 ポート) の候補選択。非アクティブ時は 1-bit 互換 argmax。</summary>
        public static int ChooseMacro(float[] logits, List<int> candIds, List<float[]> cands, int n)
        {
            if (n <= 1) return 0;
            if (!IsActive)
            {
                int best = 0;
                float bestVal = logits[0];
                for (int ci = 1; ci < n; ci++)
                {
                    if (logits[ci] > bestVal) { bestVal = logits[ci]; best = ci; }
                }
                return best;
            }

            EnsureBuffers(n);
            int argmax = 0;
            float bestEff = float.NegativeInfinity;
            for (int ci = 0; ci < n; ci++)
            {
                float v = logits[ci];
                if (_hasBias && candIds != null && ci < candIds.Count)
                {
                    int cid = candIds[ci];
                    if (cid > 0 && cid < VocabSize)
                    {
                        float b = _tokenBias[cid];
                        if (b != 0f)
                        {
                            float sign = KnowledgeSignForMacroCand(cands != null && ci < cands.Count ? cands[ci] : null);
                            v += b * sign;
                        }
                    }
                }
                _effBuf[ci] = v;
                if (v > bestEff) { bestEff = v; argmax = ci; }
            }

            if (TempMacro <= 0f) return argmax;

            bool blockNonArgmaxReroll = _inShopSession
                && ShopNonArgmaxRerollCap >= 0
                && _shopNonArgmaxRerolls >= ShopNonArgmaxRerollCap;

            uint blockedMask = 0u;
            if (blockNonArgmaxReroll && candIds != null && n <= 32)
            {
                for (int ci = 0; ci < n; ci++)
                {
                    if (ci == argmax || ci >= candIds.Count) continue;
                    int cid = candIds[ci];
                    if (cid == UltraMacroPolicy.TokShopReroll || cid == UltraMacroPolicy.TokShopAxisReroll)
                        blockedMask |= (1u << ci);
                }
            }

            // イベント安全柵 (f0 == -0.5): 進行鍵フラグ (cf[12]=flagP) の誤拒否と即死択 (cf[9]=EndangersLife) の誤踏みを防ぐ
            if (cands != null && n <= 32 && cands.Count >= n
                && cands[0] != null && cands[0].Length > 12
                && cands[0][0] < -0.45f && cands[0][0] > -0.55f)
            {
                // 1) 即死回避: 安全な選択肢が存在するなら EndangersLife 択を除外
                bool anySafe = false;
                for (int ci = 0; ci < n; ci++)
                {
                    var cf = cands[ci];
                    if (cf != null && cf.Length > 9 && cf[9] <= 0.5f) { anySafe = true; break; }
                }
                if (anySafe)
                {
                    for (int ci = 0; ci < n; ci++)
                    {
                        var cf = cands[ci];
                        if (cf != null && cf.Length > 9 && cf[9] > 0.5f)
                            blockedMask |= (1u << ci);
                    }
                }

                // 2) 本筋進行鍵の保護: argmax が進行鍵 (flagP=1) かつ生存択なら、非進行鍵択を除外 (5F_no_key の不自然な取りこぼし防止)
                var argCf = cands[argmax];
                if (argCf != null && argCf.Length > 12 && argCf[12] > 0.5f && ((blockedMask >> argmax) & 1u) == 0u)
                {
                    for (int ci = 0; ci < n; ci++)
                    {
                        var cf = cands[ci];
                        if (cf == null || cf.Length <= 12 || cf[12] <= 0.5f)
                            blockedMask |= (1u << ci);
                    }
                }

                // マスク後に argmax が除外されていた場合は非マスク内の最大値へ寄せ直す
                if (((blockedMask >> argmax) & 1u) != 0u)
                {
                    int newBest = -1;
                    float newBestEff = float.NegativeInfinity;
                    for (int ci = 0; ci < n; ci++)
                    {
                        if (((blockedMask >> ci) & 1u) != 0u) continue;
                        if (_effBuf[ci] > newBestEff) { newBestEff = _effBuf[ci]; newBest = ci; }
                    }
                    if (newBest >= 0) { argmax = newBest; bestEff = newBestEff; }
                    else blockedMask = 0u;
                }
            }

            int pick = SampleEff(n, argmax, bestEff, TempMacro, blockedMask);

            if (_inShopSession && pick != argmax && candIds != null && pick < candIds.Count)
            {
                int cid = candIds[pick];
                if (cid == UltraMacroPolicy.TokShopReroll || cid == UltraMacroPolicy.TokShopAxisReroll)
                    _shopNonArgmaxRerolls++;
            }
            return pick;
        }

        /// <summary>UWIR (戦闘配線・リロール・戦術消耗品) の候補選択。非アクティブ時は 1-bit 互換 argmax。</summary>
        public static int ChooseWire(float[] logits, int n, uint blockedMask = 0u)
        {
            if (n <= 1) return 0;
            if (!IsActive)
            {
                int best = 0;
                float bestVal = logits[0];
                for (int ci = 1; ci < n; ci++)
                {
                    if (logits[ci] > bestVal) { bestVal = logits[ci]; best = ci; }
                }
                return best;
            }

            EnsureBuffers(n);
            int argmax = -1;
            float bestEff = float.NegativeInfinity;
            for (int ci = 0; ci < n; ci++)
            {
                float v = logits[ci];
                _effBuf[ci] = v;
                if (ci < 32 && ((blockedMask >> ci) & 1u) != 0u) continue;
                if (v > bestEff) { bestEff = v; argmax = ci; }
            }
            if (argmax < 0)
            {
                // 全候補マスク時の安全弁: 通常の argmax へフォールバック
                argmax = 0;
                bestEff = _effBuf[0];
                for (int ci = 1; ci < n; ci++)
                    if (_effBuf[ci] > bestEff) { bestEff = _effBuf[ci]; argmax = ci; }
                blockedMask = 0u;
            }
            if (TempWire <= 0f) return argmax;
            return SampleEff(n, argmax, bestEff, TempWire, blockedMask);
        }

        /// <summary>UNAV (マップ航行ルート選択) の候補選択。非アクティブ時は 1-bit 互換 argmax。</summary>
        public static int ChooseNav(float[] logits, int n)
        {
            if (n <= 1) return 0;
            if (!IsActive)
            {
                int best = 0;
                float bestVal = logits[0];
                for (int ci = 1; ci < n; ci++)
                {
                    if (logits[ci] > bestVal) { bestVal = logits[ci]; best = ci; }
                }
                return best;
            }

            EnsureBuffers(n);
            int argmax = 0;
            float bestEff = logits[0];
            _effBuf[0] = bestEff;
            for (int ci = 1; ci < n; ci++)
            {
                float v = logits[ci];
                _effBuf[ci] = v;
                if (v > bestEff) { bestEff = v; argmax = ci; }
            }
            if (TempNav <= 0f) return argmax;
            return SampleEff(n, argmax, bestEff, TempNav, 0u);
        }

        /// <summary>
        /// マクロ候補が「手放す側」(交換出し・売却・カード削除) か「得る/残す側」かを候補特徴から判定する。
        /// 高評価と思い込んでいる品ほど取得しやすく、手放しにくくする整合性を保つ。
        /// </summary>
        private static float KnowledgeSignForMacroCand(float[] cf)
        {
            if (cf == null || cf.Length < 2) return 1f;
            float f0 = cf[0];
            float f1 = cf[1];
            // TradeAway (交換マス差し出し): f0 = -1.5, f1 <= 0.04
            if (f0 < -1.45f && f0 > -1.55f && f1 < 0.10f) return -1f;
            // Shop Sell Passive: f0 = -1.25, f1 = -0.5
            if (f0 < -1.20f && f0 > -1.30f && f1 < 0f) return -1f;
            // Rest Remove Terminal: f0 = -1.25, f1 = 0.8
            if (f0 < -1.20f && f0 > -1.30f && f1 > 0.70f) return -1f;
            // Shop Remove Terminal: f0 = -0.75, cf[8] = -1/15 < 0
            if (f0 < -0.70f && f0 > -0.80f && cf.Length > 8 && cf[8] < 0f) return -1f;
            return 1f;
        }

        private static int SampleEff(int n, int argmax, float bestEff, float temp, uint blockedMask)
        {
            double invT = 1.0 / temp;
            float cap = LogitCap;
            double sumW = 0.0;
            int eligible = 0;

            for (int ci = 0; ci < n; ci++)
            {
                if (ci < 32 && ((blockedMask >> ci) & 1u) != 0u)
                {
                    _weightBuf[ci] = 0.0;
                    continue;
                }
                float drop = bestEff - _effBuf[ci];
                if (cap > 0f && drop > cap)
                {
                    _weightBuf[ci] = 0.0;
                    continue;
                }
                double w = UltraMacroPolicy.ExpD(-drop * invT);
                _weightBuf[ci] = w;
                sumW += w;
                eligible++;
            }

            if (eligible <= 1 || sumW <= 0.0) return argmax;

            double u = NextUniform01(ref _rngState) * sumW;
            double acc = 0.0;
            int lastEligible = argmax;
            for (int ci = 0; ci < n; ci++)
            {
                double w = _weightBuf[ci];
                if (w <= 0.0) continue;
                lastEligible = ci;
                acc += w;
                if (u < acc) return ci;
            }
            return lastEligible;
        }

        private static void EnsureBuffers(int n)
        {
            if (_effBuf.Length < n) _effBuf = new float[n * 2];
            if (_weightBuf.Length < n) _weightBuf = new double[n * 2];
        }

        private static ulong Mix64(ulong z)
        {
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        private static ulong NextU64(ref ulong state)
        {
            state += 0x9E3779B97F4A7C15UL;
            return Mix64(state);
        }

        private static double NextUniform01(ref ulong state)
        {
            // 上位 53 ビットで [0, 1) の一様乱数を作る
            return (NextU64(ref state) >> 11) * (1.0 / (1UL << 53));
        }

        private static float NextGaussian(ref ulong state)
        {
            // Box-Muller (log 入力 0 を避けるため下限 1e-12)
            double u1 = NextUniform01(ref state);
            if (u1 < 1e-12) u1 = 1e-12;
            double u2 = NextUniform01(ref state);
            double r = Math.Sqrt(-2.0 * Math.Log(u1));
            double theta = 2.0 * Math.PI * u2;
            return (float)(r * Math.Cos(theta));
        }

        private static float ClampBias(float z)
            => z < -MaxBiasZ ? -MaxBiasZ : (z > MaxBiasZ ? MaxBiasZ : z);

        public static string DescribeActive()
        {
            if (!IsActive) return "greedy";
            var ci = CultureInfo.InvariantCulture;
            return $"Tm={TempMacro.ToString("0.##", ci)}/Tw={TempWire.ToString("0.##", ci)}/Tn={TempNav.ToString("0.##", ci)}/cap={LogitCap.ToString("0.##", ci)}/sig={KnowledgeSigma.ToString("0.##", ci)}/rrCap={ShopNonArgmaxRerollCap}";
        }

        public static string SignatureSuffix()
        {
            if (!IsActive) return "";
            var ci = CultureInfo.InvariantCulture;
            return " usamp=" + TempMacro.ToString("0.##", ci)
                 + "," + TempWire.ToString("0.##", ci)
                 + "," + TempNav.ToString("0.##", ci)
                 + ",c" + LogitCap.ToString("0.##", ci)
                 + ",k" + KnowledgeSigma.ToString("0.##", ci)
                 + ",r" + ShopNonArgmaxRerollCap;
        }
    }
}
