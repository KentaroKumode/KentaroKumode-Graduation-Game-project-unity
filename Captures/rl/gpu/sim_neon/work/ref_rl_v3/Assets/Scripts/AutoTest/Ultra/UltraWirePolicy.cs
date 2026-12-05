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
        public const int MaxWireCands = 10;
        public const int MaxWireOwned = 96;
        public const int TokKeepRoll   = 297;
        public const int TokReroll     = 298;
        public const int TokHoldTactic = 299;

        public static int ActiveMaxCands(int scope) => (scope & 2) != 0 ? 10 : 6;

        public static float PriorScale(int scope)
        {
            int pct = (scope >> 8) & 0xFF;
            return pct == 0 ? 1f : (float)pct * 0.01f;
        }

        public static bool IsLoaded { get; private set; }
        public static int Version { get; private set; } = -1;
        /// <summary>bit 0 (1): ボス戦のみ, 0: 基本以外の札を含む全戦闘。 bit 1 (2): 拡張装備トークン (武器・全20賽・門恩恵 + 強化＋端子 + 上位10候補)。</summary>
        public static int Scope { get; private set; } = 1;

        private static int _vocab, _emb, _msd, _mcd, _h;
        private static float[] _itemEmb, _enc0W, _enc0B, _enc2W, _enc2B, _sc0W, _sc0B, _sc2W, _sc2B;
        private static float[] _encIn, _h1, _e, _scIn, _stBuf, _logits;
        private static double[] _pr;
        private static float[][] _candBufs;
        private static float[] _logTab;

        private static List<int> _combatOwned;
        private static RunState _combatOwnedRun;
        private static int _combatOwnedScope = -1;
        private static bool _combatOwnedValid;

        public static void Clear()
        {
            IsLoaded = false;
            Version = -1;
            Scope = 1;
            EndCombat();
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
            if (_candBufs == null || _candBufs.Length < MaxWireCands)
            {
                _candBufs = new float[MaxWireCands][];
                for (int i = 0; i < MaxWireCands; i++) _candBufs[i] = new float[_mcd];
            }
            EnsureLogTab();
            EndCombat();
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

        private const double Ln2H = 0.6931471805599453094;
        private const double Ln2L = 2.319046813846299558e-17;

        private static double TanhD(double x)
        {
            if (x >= 19.1) return 1.0;
            if (x <= -19.1) return -1.0;
            double u = 2.0 * x;
            double au = u < 0.0 ? -u : u;
            if (au <= 0.35)
            {
                double em1 = u * (1.0 + u * (0.5 + u * (0.16666666666666666 + u * (0.041666666666666664
                    + u * (0.008333333333333333 + u * (0.001388888888888889 + u * (0.0001984126984126984
                    + u * (2.48015873015873e-5 + u * (2.7557319223985893e-6 + u * (2.755731922398589e-7
                    + u * (2.505210838544172e-8 + u * 2.08767569878681e-9)))))))))));
                return em1 / (em1 + 2.0);
            }
            if (u > 0.0) { double e = UltraMacroPolicy.ExpD(-u); return (1.0 - e) / (1.0 + e); }
            else         { double e = UltraMacroPolicy.ExpD(u);  return (e - 1.0) / (e + 1.0); }
        }

        private static float TanhF(float x)
        {
            if (x >= 10.0f) return 1.0f;
            if (x <= -10.0f) return -1.0f;
            return (float)TanhD((double)x);
        }

        private static double LogD(double x)
        {
            if (x <= 0.0) return double.NegativeInfinity;
            if (x == 1.0) return 0.0;
            ulong bits = (ulong)BitConverter.DoubleToInt64Bits(x);
            int k = (int)((bits >> 52) & 0x7FFUL) - 1023;
            ulong mbits = (bits & 0x000FFFFFFFFFFFFFUL) | (1023UL << 52);
            double m = BitConverter.Int64BitsToDouble((long)mbits);
            if (m >= 1.4142135623730951) { m *= 0.5; k++; }
            double u = (m - 1.0) / (m + 1.0);
            double u2 = u * u;
            double poly = 1.0 + u2 * (0.3333333333333333 + u2 * (0.2 + u2 * (0.14285714285714285
                + u2 * (0.1111111111111111 + u2 * (0.09090909090909091 + u2 * (0.07692307692307693
                + u2 * (0.06666666666666667 + u2 * 0.058823529411764705)))))));
            return 2.0 * u * poly + k * Ln2H + k * Ln2L;
        }

        public static float[] StateBuffer => _stBuf;
        public static float[] CandBuffer(int ci) => _candBufs[ci];
        public static float[] LogitBuffer => _logits;

        public static void BeginCombat(RunState run)
        {
            if (!IsLoaded || run == null)
            {
                EndCombat();
                return;
            }
            _combatOwned = BuildCombatOwnedIds(run);
            _combatOwnedRun = run;
            _combatOwnedScope = Scope;
            _combatOwnedValid = true;
        }

        public static void EndCombat()
        {
            _combatOwnedValid = false;
            _combatOwnedRun = null;
            _combatOwnedScope = -1;
        }

        public static List<int> CombatOwnedIds(RunState run)
        {
            if (_combatOwnedValid && ReferenceEquals(_combatOwnedRun, run) && _combatOwnedScope == Scope && _combatOwned != null)
                return _combatOwned;
            return BuildCombatOwnedIds(run);
        }

        /// <summary>
        /// 戦闘開始時の所持トークン列を構築する。 GpuSim.UltraWireGpu.InitCombat と要素・順序・上限とも 1 ビット完全一致。
        /// extWire == false: パッシブ秘宝 (1..229) のみ、上限 64。
        /// extWire == true ((Scope &amp; 2) != 0): パッシブ (1..229) → 武器×plus (230..255) → 賽 (256..275) → 門恩恵 (510, 470..509, 511)、上限 96。
        /// </summary>
        public static List<int> BuildCombatOwnedIds(RunState run)
        {
            bool extWire = (Scope & 2) != 0;
            int cap = extWire ? MaxWireOwned : 64;
            var owned = new List<int>(extWire ? 48 : 32);
            if (run == null) return owned;

            if (run.ownedPassiveItems != null)
            {
                for (int i = 0; i < run.ownedPassiveItems.Count; i++)
                {
                    int idx = UltraMacroPolicy.PassiveIndex(run.ownedPassiveItems[i]);
                    if (idx > 0 && owned.Count < cap) owned.Add(idx);
                }
            }
            if (!extWire) return owned;

            int wTok = UltraMacroPolicy.WeaponTokenIndex(run.equippedWeaponId, run.weaponPlus);
            if (wTok > 0 && owned.Count < cap) owned.Add(wTok);

            int dTok = UltraMacroPolicy.DieTokenIndex(EquippedDie.IdOf(run));
            if (dTok > 0 && owned.Count < cap) owned.Add(dTok);

            if (run.gateBoon != 0)
            {
                if (GateBoons.BloodAtk(run.gateBoon) > 0 && owned.Count < cap)
                    owned.Add(UltraMacroPolicy.TokGateBoonBlood);
                int rk = GateBoons.RelicKind(run.gateBoon);
                if (rk >= 1 && rk <= 10 && owned.Count < cap)
                    owned.Add(UltraMacroPolicy.GateRelicBoonToken(rk, GateBoons.RelicTier(run.gateBoon)));
                if ((GateBoons.StageShield(run.gateBoon) > 0 || GateBoons.StageCharge(run.gateBoon) > 0) && owned.Count < cap)
                    owned.Add(UltraMacroPolicy.TokGateBoonTransfer);
            }
            return owned;
        }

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
            if ((Scope & 1) != 0 && !BossIds.IsBoss(enemyId)) return false;
            return HasNonBasicDeck(run);
        }

        /// <summary>正規代表 (isCanon[i]) から効用降順・同点は添字昇順で最大 ActiveMaxCands(Scope) 個を選ぶ。 先頭は必ず Super の最良手。</summary>
        public static int SelectTopK(float[] us, bool[] isCanon, int n, int best, int[] outIdx)
            => SelectTopK(us, isCanon, n, best, outIdx, ActiveMaxCands(Scope), null);

        public static int SelectTopK(float[] us, bool[] isCanon, int n, int best, int[] outIdx, int kCap)
            => SelectTopK(us, isCanon, n, best, outIdx, kCap, null);

        public static int SelectTopK(float[] us, bool[] isCanon, int n, int best, int[] outIdx, int kCap, TerminalOutcome[] touts)
        {
            if (kCap > MaxWireCands) kCap = MaxWireCands;
            if (outIdx != null && kCap > outIdx.Length) kCap = outIdx.Length;
            int nc = 0;
            for (int slot = 0; slot < kCap; slot++)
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
                    for (int p = Math.Min(nc, kCap - 1); p > 0; p--) outIdx[p] = outIdx[p - 1];
                    outIdx[0] = best;
                    if (nc < kCap) nc++;
                }
            }
            if ((Scope & 4) != 0 && touts != null && nc >= 9)
            {
                int bestChgIdx = -1, bestSupIdx = -1;
                float bestChgU = float.NegativeInfinity, bestSupU = float.NegativeInfinity;
                for (int i = 0; i < n; i++)
                {
                    if (i == best) continue;
                    if (isCanon != null && !isCanon[i]) continue;
                    var to = touts[i];
                    if (to == null) continue;
                    float u = us[i];
                    if (to.chargeAdd > to.chargeSpend && (bestChgIdx < 0 || u > bestChgU))
                    {
                        bestChgIdx = i;
                        bestChgU = u;
                    }
                    if (to.attackDice == 0 && (bestSupIdx < 0 || u > bestSupU))
                    {
                        bestSupIdx = i;
                        bestSupU = u;
                    }
                }
                bool hasChg = false;
                for (int p = 0; p < 8; p++)
                {
                    var to = touts[outIdx[p]];
                    if (to != null && to.chargeAdd > to.chargeSpend) { hasChg = true; break; }
                }
                if (!hasChg && bestChgIdx >= 0)
                {
                    if (nc == 10 && outIdx[8] != bestChgIdx) outIdx[9] = outIdx[8];
                    outIdx[8] = bestChgIdx;
                }
                if (nc == 10)
                {
                    bool hasSup = false;
                    for (int p = 0; p < 9; p++)
                    {
                        var to = touts[outIdx[p]];
                        if (to != null && to.attackDice == 0) { hasSup = true; break; }
                    }
                    if (!hasSup && bestSupIdx >= 0) outIdx[9] = bestSupIdx;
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
            float prior = ci == 0 ? 0f : (MaxF(-10f, du / tPrior) * PriorScale(Scope));
            cid = (o != null && o.fired.Count > 0 && o.fired[0] >= 0 && o.fired[0] < board.Count)
                ? ((Scope & 2) != 0
                    ? UltraMacroPolicy.TerminalFullIndex(board[o.fired[0]])
                    : UltraMacroPolicy.TerminalIndex(board[o.fired[0]]))
                : 0;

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

            bool ext = (Scope & 2) != 0;
            int encInDim = msd + 2 * emb;
            for (int r = 0; r < h; r++)
            {
                float acc = _enc0B[r]; int row = r * encInDim;
                for (int c = 0; c < encInDim; c++) acc += _enc0W[row + c] * encIn[c];
                _h1[r] = ext ? TanhF(acc) : (float)Math.Tanh(acc);
            }
            for (int r = 0; r < h; r++)
            {
                float acc = _enc2B[r]; int row = r * h;
                for (int c = 0; c < h; c++) acc += _enc2W[row + c] * _h1[c];
                _e[r] = ext ? TanhF(acc) : (float)Math.Tanh(acc);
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
                    rawLogit += _sc2W[r] * (ext ? TanhF(acc) : (float)Math.Tanh(acc));
                }
                logits[ci] = cf[19] + rawLogit;
            }
        }

        public static void BuildRerollCands(int maxHp, int turnAttempt, int cost, int charge, int nd, int diceSum,
            bool appraiserKeep, float gain, float costWorth, float margin, bool supWant,
            out int cid0, out int cid1, float[] cf0, float[] cf1)
        {
            float mhp = (float)(maxHp > 1 ? maxHp : 1);
            float pScale = PriorScale(Scope);
            cid0 = supWant ? TokReroll : TokKeepRoll;
            cid1 = supWant ? TokKeepRoll : TokReroll;
            float f2  = (float)turnAttempt / 3f;
            float f3  = (float)cost / 10f;
            float f4  = (float)charge / 20f;
            float f5  = (float)(charge - cost) / 20f;
            float f6  = (float)nd / 3f;
            float f7  = (float)diceSum / 18f;
            float f8  = appraiserKeep ? 1f : 0f;
            float f9  = gain / mhp;
            float f10 = costWorth / mhp;
            float f11 = margin / mhp;
            float f12 = supWant ? 1f : 0f;

            float absM = margin < 0f ? -margin : margin;
            float denom = MaxF(4f, 0.08f * mhp);
            float rawP = (-absM) / denom;
            float clampedP = rawP < -6f ? -6f : (rawP > -0.15f ? -0.15f : rawP);
            float p1 = clampedP * pScale;

            FillRerollCf(cf0, 1f, f2, f3, f4, f5, f6, f7, f8, f9, f10, f11, f12, 0f);
            FillRerollCf(cf1, 0f, f2, f3, f4, f5, f6, f7, f8, f9, f10, f11, f12, p1);
        }

        private static void FillRerollCf(float[] cf, float isSup, float f2, float f3, float f4, float f5, float f6,
            float f7, float f8, float f9, float f10, float f11, float f12, float prior)
        {
            cf[0]  = -2f;
            cf[1]  = isSup;
            cf[2]  = f2;
            cf[3]  = f3;
            cf[4]  = f4;
            cf[5]  = f5;
            cf[6]  = f6;
            cf[7]  = f7;
            cf[8]  = f8;
            cf[9]  = f9;
            cf[10] = f10;
            cf[11] = f11;
            cf[12] = f12;
            cf[13] = 0f; cf[14] = 0f; cf[15] = 0f; cf[16] = 0f; cf[17] = 0f; cf[18] = 0f;
            cf[19] = prior;
        }

        public static void BuildTacticCand(int maxHp, int ci, bool isHold, float keepVal, float gainJ,
            float netAdv, float supAdv, int cntJ, bool isBoss, bool isElite, bool shopAhead, float[] cf)
        {
            float mhp = (float)(maxHp > 1 ? maxHp : 1);
            float pScale = PriorScale(Scope);
            cf[0] = -3f;
            cf[1] = ci == 0 ? 1f : 0f;
            cf[2] = keepVal / mhp;
            cf[3] = isHold ? 0f : (gainJ / mhp);
            cf[4] = netAdv / mhp;
            cf[5] = isHold ? 0f : ((float)cntJ / 4f);
            cf[6] = isBoss ? 1f : 0f;
            cf[7] = isElite ? 1f : 0f;
            cf[8] = shopAhead ? 1f : 0f;
            for (int k = 9; k <= 18; k++) cf[k] = 0f;
            if (ci == 0)
            {
                cf[19] = 0f;
            }
            else
            {
                float diff = netAdv - supAdv;
                float absD = diff < 0f ? -diff : diff;
                float denom = MaxF(4f, 0.08f * mhp);
                float rawP = (-absD) / denom;
                float clampedP = rawP < -6f ? -6f : (rawP > -0.15f ? -0.15f : rawP);
                cf[19] = clampedP * pScale;
            }
        }

        public static int Choose(List<int> owned, List<int> candIds, List<float[]> cands, int nc)
        {
            EvalLogits(_stBuf, owned, candIds, cands, _logits);
            int pick = 0;
            for (int i = 1; i < nc; i++)
                if (_logits[i] > _logits[pick]) pick = i;
            return pick;
        }

        public static int PickAndRecord(List<int> owned, List<int> candIds, List<float[]> cands, int nc,
            int combatSeq, int turn, bool stochastic, bool recordTraj, int subStep = 0)
        {
            EvalLogits(_stBuf, owned, candIds, cands, _logits);
            bool ext = (Scope & 2) != 0;
            double mx = double.NegativeInfinity;
            for (int i = 0; i < nc; i++) if (_logits[i] > mx) mx = _logits[i];
            double z = 0.0;
            for (int i = 0; i < nc; i++)
            {
                double x = (double)_logits[i] - mx;
                _pr[i] = ext ? UltraMacroPolicy.ExpD(x) : Math.Exp(x);
                z += _pr[i];
            }

            int pick = 0;
            if (!stochastic)
            {
                for (int i = 1; i < nc; i++) if (_logits[i] > _logits[pick]) pick = i;
            }
            else
            {
                int turnKey = subStep == 0 ? turn : (turn * 32 + subStep);
                int seed = unchecked(GameRng.RunIndex * 7919 + combatSeq * 65537 + turnKey * 257 + Version * 104729 + 54321);
                var rng = new Random(seed);
                double u = rng.NextDouble() * z, c = 0.0;
                pick = nc - 1;
                for (int i = 0; i < nc; i++) { c += _pr[i]; if (u < c) { pick = i; break; } }
            }

            if (recordTraj)
            {
                double ratio = _pr[pick] / z;
                float lp = (float)(ext ? LogD(ratio) : Math.Log(ratio));
                RlBridge.RecordExternalDecision(owned, _stBuf, candIds, cands, pick, lp, 0);
            }
            return pick;
        }
    }
}
