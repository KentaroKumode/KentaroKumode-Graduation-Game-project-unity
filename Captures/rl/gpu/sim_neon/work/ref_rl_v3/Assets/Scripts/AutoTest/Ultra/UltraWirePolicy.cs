using System;
using System.Collections.Generic;
using System.IO;
using CombatSystem;
using GameLoop;

namespace AutoTest
{
    /// <summary>
    /// Ultra の戦闘配線方策 (UWIR): Super (DeckSums + OptimalUtilityCore) が計算した候補の上位 K 個に対し、
    /// DeepSets (所持秘宝埋め込み) + 2 層 Tanh MLP の残差ロジットを足して再順位付けする。
    /// 出力層 (sc2W, sc2B) の初期値は 0 ── 未学習 (0) のときは候補 0 (= Super の最良手) の prior = 0 が最大となり、
    /// 1 ビット単位で Super と完全に同じ手を選ぶ。
    /// </summary>
    public static class UltraWirePolicy
    {
        public const int ExpectedUmacBytes = 24 + 68097 * 4; // 272,412 B
        public const int ExpectedUwirHeaderBytes = 32;
        public const int TotalFloats = 68097;
        public const int ExpectedUwirBytes = ExpectedUwirHeaderBytes + TotalFloats * 4; // 272,420 B
        public const int MaxWireCands = 6;

        public static bool IsLoaded { get; private set; }
        public static int Version { get; private set; } = -1;
        /// <summary>1 = ボス戦のみ (既定), 0 = 基本以外の札を含む全戦闘。</summary>
        public static int Scope { get; private set; } = 1;

        private static int _vocab, _emb, _msd, _mcd, _h;
        private static float[] _itemEmb, _enc0W, _enc0B, _enc2W, _enc2B, _sc0W, _sc0B, _sc2W, _sc2B;
        private static float[] _encIn, _h1, _e, _scIn, _stBuf, _logits;
        private static double[] _pr;
        private static float[][] _candBufs;
        private static float[] _logTab;

        public static void Clear()
        {
            IsLoaded = false;
            Version = -1;
            Scope = 1;
        }

        public static bool LoadFromBytes(byte[] raw, int offset, int version)
        {
            if (raw == null || offset < 0 || raw.Length < offset + ExpectedUwirBytes)
            {
                Clear();
                return false;
            }
            if (raw[offset] != (byte)'U' || raw[offset + 1] != (byte)'W' || raw[offset + 2] != (byte)'I' || raw[offset + 3] != (byte)'R')
            {
                Clear();
                return false;
            }
            using (var ms = new MemoryStream(raw, offset, raw.Length - offset, false))
            using (var br = new BinaryReader(ms))
            {
                br.ReadBytes(4);
                int fmtVer = br.ReadInt32();
                int scope = br.ReadInt32();
                int vocab = br.ReadInt32();
                int emb = br.ReadInt32();
                int msd = br.ReadInt32();
                int mcd = br.ReadInt32();
                int h = br.ReadInt32();
                if (fmtVer != 1 || vocab != 512 || emb != 32 || msd != 28 || mcd != 20 || h != 128)
                {
                    Clear();
                    return false;
                }
                _vocab = vocab; _emb = emb; _msd = msd; _mcd = mcd; _h = h;
                Scope = scope;
                _itemEmb = ReadFloats(br, _vocab * _emb);
                _enc0W = ReadFloats(br, _h * (_msd + 2 * _emb)); _enc0B = ReadFloats(br, _h);
                _enc2W = ReadFloats(br, _h * _h); _enc2B = ReadFloats(br, _h);
                _sc0W = ReadFloats(br, _h * (_h + _emb + _mcd)); _sc0B = ReadFloats(br, _h);
                _sc2W = ReadFloats(br, _h); _sc2B = ReadFloats(br, 1);
            }
            _encIn = new float[_msd + 2 * _emb];
            _h1 = new float[_h];
            _e = new float[_h];
            _scIn = new float[_h + _emb + _mcd];
            _stBuf = new float[_msd];
            _logits = new float[MaxWireCands];
            _pr = new double[MaxWireCands];
            if (_candBufs == null)
            {
                _candBufs = new float[MaxWireCands][];
                for (int i = 0; i < MaxWireCands; i++) _candBufs[i] = new float[_mcd];
            }
            EnsureLogTab();
            Version = version;
            IsLoaded = true;
            return true;
        }

        private static void EnsureLogTab()
        {
            if (_logTab != null) return;
            _logTab = new float[1 << 16];
            for (int c = 0; c < _logTab.Length; c++) _logTab[c] = (float)Math.Log(1 + c);
        }

        private static float[] ReadFloats(BinaryReader br, int count)
        {
            var a = new float[count];
            for (int i = 0; i < count; i++) a[i] = br.ReadSingle();
            return a;
        }

        private static float MaxF(float a, float b) => a > b ? a : b;
        private static float MinF(float a, float b) => a < b ? a : b;

        public static float[] StateBuffer => _stBuf;
        public static float[] CandBuffer(int ci) => _candBufs[ci];
        public static float[] LogitBuffer => _logits;

        public static bool HasNonBasicDeck(RunState run)
        {
            var dk = run?.terminalDeck;
            if (dk == null) return false;
            for (int i = 0; i < dk.Count; i++)
            {
                var d = TerminalCards.Get(dk[i]);
                if (d != null && !d.basic) return true;
            }
            return false;
        }

        public static bool ShouldActivate(RunState run, string enemyId)
        {
            if (!IsLoaded || run == null || string.IsNullOrEmpty(enemyId)) return false;
            if (Scope == 1 && !BossIds.IsBoss(enemyId)) return false;
            return HasNonBasicDeck(run);
        }

        /// <summary>正規代表 (isCanon[i]) から効用降順・同点は添字昇順で最大 MaxWireCands 個を選ぶ。 先頭は必ず Super の最良手。</summary>
        public static int SelectTopK(float[] us, bool[] isCanon, int n, int best, int[] outIdx)
        {
            int nc = 0;
            for (int slot = 0; slot < MaxWireCands; slot++)
            {
                int pick = -1;
                float pickU = float.NegativeInfinity;
                for (int i = 0; i < n; i++)
                {
                    if (isCanon != null && !isCanon[i]) continue;
                    bool used = false;
                    for (int p = 0; p < nc; p++) if (outIdx[p] == i) { used = true; break; }
                    if (used) continue;
                    float u = us[i];
                    if (pick < 0 || u > pickU)
                    {
                        pick = i;
                        pickU = u;
                    }
                }
                if (pick < 0) break;
                outIdx[nc++] = pick;
            }
            if (nc > 0 && outIdx[0] != best)
            {
                int pos = -1;
                for (int p = 1; p < nc; p++) if (outIdx[p] == best) { pos = p; break; }
                if (pos > 0)
                {
                    for (int p = pos; p > 0; p--) outIdx[p] = outIdx[p - 1];
                    outIdx[0] = best;
                }
                else
                {
                    for (int p = Math.Min(nc, MaxWireCands - 1); p > 0; p--) outIdx[p] = outIdx[p - 1];
                    outIdx[0] = best;
                    if (nc < MaxWireCands) nc++;
                }
            }
            return nc;
        }

        public static void BuildState(in TerminalEnv env, TerminalDeckState deck, int runDepth,
            int[] rolls, float critP, int enemyDef, int myPen, bool isBoss, bool isVesca, int turn,
            bool enemyDown, int downGauge, int downGaugeMax, int downToHeavy, int downHeavyAtk, float dFull, float[] v)
        {
            EnsureLogTab();
            float mhp = (float)(env.maxHp > 1 ? env.maxHp : 1);
            float emh = (float)(env.enemyMaxHp > 1 ? env.enemyMaxHp : 1);
            int ehpC = env.enemyHp > 0 ? env.enemyHp : 0;
            float logEhp = ehpC < _logTab.Length ? _logTab[ehpC] : (float)Math.Log(1 + ehpC);
            int nd = rolls.Length;
            int dSum = rolls[0] + (nd > 1 ? rolls[1] : 0) + (nd > 2 ? rolls[2] : 0);
            int chgCap = env.chargeCap > 0 ? env.chargeCap : 9999;

            v[0]  = (float)env.hp / mhp;
            v[1]  = mhp / 100f;
            v[2]  = (float)env.enemyHp / emh;
            v[3]  = logEhp / 10f;
            v[4]  = (float)env.enemyAttack / mhp;
            v[5]  = (float)(env.shield > 0 ? env.shield : 0) / mhp;
            v[6]  = critP;
            v[7]  = (float)enemyDef / 20f;
            v[8]  = (float)myPen / 20f;
            v[9]  = (float)(turn < 20 ? turn : 20) / 20f;
            v[10] = isBoss ? 1f : 0f;
            v[11] = isVesca ? 1f : 0f;
            v[12] = (float)env.charge / 30f;
            v[13] = MinF(2f, (float)env.charge / (float)(chgCap > 1 ? chgCap : 1));
            v[14] = MinF(2f, (float)env.enemyPoison / 50f);
            v[15] = MinF(2f, (float)env.enemyBleed / 50f);
            v[16] = enemyDown ? -1f : (downGaugeMax > 0 ? (float)downGauge / (float)downGaugeMax : 0f);
            v[17] = downGaugeMax > 0 && downToHeavy >= 0 ? MinF(1f, (float)downToHeavy / 5f) : -0.25f;
            v[18] = (float)downHeavyAtk / mhp;
            v[19] = (float)nd / 3f;
            v[20] = (float)dSum / 18f;
            v[21] = (float)deck.board.Count / 10f;
            v[22] = (float)deck.draw.Count / 20f;
            v[23] = (float)deck.discard.Count / 20f;
            v[24] = (float)deck.state.disposedTotal / 10f;
            v[25] = (float)deck.state.firedTotal / 20f;
            v[26] = (float)runDepth / 8f;
            v[27] = MinF(3f, dFull / 50f);
        }

        public static void BuildCand(in TerminalEnv env, List<string> board,
            TerminalOutcome o, int downGauge, int downGaugeMax, int gaugePips, float u, float u0, int ci, out int cid, float[] cf)
        {
            float mhp = (float)(env.maxHp > 1 ? env.maxHp : 1);
            float eh = (float)(env.enemyHp > 1 ? env.enemyHp : 1);
            float du = u - u0;
            float tPrior = MaxF(4f, 0.08f * mhp);
            float prior = ci == 0 ? 0f : MaxF(-10f, du / tPrior);
            cid = (o != null && o.fired.Count > 0 && o.fired[0] >= 0 && o.fired[0] < board.Count)
                ? UltraMacroPolicy.TerminalIndex(board[o.fired[0]]) : 0;

            int aHits = o != null ? o.attackHits.Count : 0;
            int nReb = o != null ? o.rebooted.Count : 0;
            bool fills = downGaugeMax > 0 && downGauge + gaugePips >= downGaugeMax;
            float spec = 0f;
            if (o != null)
            {
                if (o.enemyStunNext) spec += 1f;
                if (o.overclock) spec += 0.5f;
                if (nReb > 0) spec += 0.5f;
                if (o.retreatStage > 0) spec += 0.5f;
            }

            cf[0]  = ci == 0 ? 0f : MaxF(-5f, du / mhp);
            cf[1]  = ci == 0 ? 1f : 0f;
            cf[2]  = (float)(o != null ? o.attackDice : 0) / 3f;
            cf[3]  = (float)(o != null ? o.blockDice : 0) / 3f;
            cf[4]  = (float)aHits / 4f;
            cf[5]  = MinF(2f, (float)(o != null ? o.attackAdd : 0) / eh);
            cf[6]  = (float)(o != null ? o.attackAdd : 0) / 100f;
            cf[7]  = (float)(o != null ? o.blockAdd : 0) / mhp;
            cf[8]  = (float)(o != null ? o.chargeAdd - o.chargeSpend : 0) / 15f;
            cf[9]  = (float)(o != null ? o.shield - o.shieldSpend : 0) / mhp;
            cf[10] = (float)(o != null ? o.heal - o.selfDamage : 0) / mhp;
            cf[11] = (float)(o != null ? o.poison : 0) / 20f;
            cf[12] = (float)(o != null ? o.heat + (o.attackPips >> 1) : 0) / 20f;
            cf[13] = (float)(o != null ? o.bleedOnHit : 0) / 10f;
            cf[14] = (float)(o != null ? o.disposedNow : 0) / 3f;
            cf[15] = (float)(o != null ? o.firedNonBasic : 0) / 4f;
            cf[16] = (float)gaugePips / 20f;
            cf[17] = fills ? 1f : 0f;
            cf[18] = spec;
            cf[19] = prior;
        }

        public static void EvalLogits(float[] state, List<int> ownedIds, List<int> candIds, List<float[]> cands, float[] logits)
        {
            int emb = _emb, msd = _msd, mcd = _mcd, h = _h;
            var encIn = _encIn;
            Array.Clear(encIn, 0, encIn.Length);
            for (int i = 0; i < msd; i++) encIn[i] = state[i];
            int oCnt = 0;
            if (ownedIds != null && ownedIds.Count > 0)
            {
                for (int j = 0; j < emb; j++) encIn[msd + emb + j] = float.NegativeInfinity;
                for (int k = 0; k < ownedIds.Count; k++)
                {
                    int oid = ownedIds[k];
                    if (oid <= 0 || oid >= _vocab) continue;
                    int off = oid * emb;
                    for (int j = 0; j < emb; j++)
                    {
                        float v = _itemEmb[off + j];
                        encIn[msd + j] += v;
                        if (v > encIn[msd + emb + j]) encIn[msd + emb + j] = v;
                    }
                    oCnt++;
                }
            }
            if (oCnt > 0) { float inv = 1f / oCnt; for (int j = 0; j < emb; j++) encIn[msd + j] *= inv; }
            else for (int j = 0; j < emb; j++) encIn[msd + emb + j] = 0f;

            int encInDim = msd + 2 * emb;
            for (int r = 0; r < h; r++)
            {
                float acc = _enc0B[r]; int row = r * encInDim;
                for (int c = 0; c < encInDim; c++) acc += _enc0W[row + c] * encIn[c];
                _h1[r] = (float)Math.Tanh(acc);
            }
            for (int r = 0; r < h; r++)
            {
                float acc = _enc2B[r]; int row = r * h;
                for (int c = 0; c < h; c++) acc += _enc2W[row + c] * _h1[c];
                _e[r] = (float)Math.Tanh(acc);
            }

            int scInDim = h + emb + mcd;
            var scIn = _scIn;
            for (int i = 0; i < h; i++) scIn[i] = _e[i];
            for (int ci = 0; ci < cands.Count; ci++)
            {
                int cid = (candIds != null && ci < candIds.Count) ? candIds[ci] : 0;
                if (cid > 0 && cid < _vocab) { int off = cid * emb; for (int j = 0; j < emb; j++) scIn[h + j] = _itemEmb[off + j]; }
                else for (int j = 0; j < emb; j++) scIn[h + j] = 0f;
                var cf = cands[ci];
                for (int j = 0; j < mcd; j++) scIn[h + emb + j] = cf[j];
                float rawLogit = _sc2B[0];
                for (int r = 0; r < h; r++)
                {
                    float acc = _sc0B[r]; int row = r * scInDim;
                    for (int c = 0; c < scInDim; c++) acc += _sc0W[row + c] * scIn[c];
                    rawLogit += _sc2W[r] * (float)Math.Tanh(acc);
                }
                logits[ci] = cf[19] + rawLogit;
            }
        }

        public static int PickAndRecord(List<int> owned, List<int> candIds, List<float[]> cands, int nc,
            int combatSeq, int turn, bool stochastic, bool recordTraj)
        {
            EvalLogits(_stBuf, owned, candIds, cands, _logits);
            double mx = double.NegativeInfinity;
            for (int i = 0; i < nc; i++) if (_logits[i] > mx) mx = _logits[i];
            double z = 0.0;
            for (int i = 0; i < nc; i++) { _pr[i] = Math.Exp((double)_logits[i] - mx); z += _pr[i]; }

            int pick = 0;
            if (!stochastic)
            {
                for (int i = 1; i < nc; i++) if (_logits[i] > _logits[pick]) pick = i;
            }
            else
            {
                int seed = unchecked(GameRng.RunIndex * 7919 + combatSeq * 65537 + turn * 257 + Version * 104729 + 54321);
                var rng = new Random(seed);
                double u = rng.NextDouble() * z, c = 0.0;
                pick = nc - 1;
                for (int i = 0; i < nc; i++) { c += _pr[i]; if (u < c) { pick = i; break; } }
            }

            if (recordTraj)
            {
                float lp = (float)Math.Log(_pr[pick] / z);
                RlBridge.RecordExternalDecision(owned, _stBuf, candIds, cands, pick, lp, 0);
            }
            return pick;
        }
    }
}
