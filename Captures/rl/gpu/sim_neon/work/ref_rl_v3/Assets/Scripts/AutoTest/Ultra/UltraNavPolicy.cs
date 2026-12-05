using System;
using System.Collections.Generic;
using System.IO;
using GameLoop;
using MapSystem;

namespace AutoTest
{
    public static class UltraNavPolicy
    {
        public const int ExpectedUnavHeaderBytes = 32;
        public const int TotalFloats = 68097;
        public const int ExpectedUnavBytes = ExpectedUnavHeaderBytes + TotalFloats * 4; // 272,420 B
        public const int MaxNavCands = 22;
        public static int ActiveMaxCands(int scope) => (scope & 1) != 0 ? 22 : 11;

        public static bool IsLoaded { get; private set; }
        public static int Version { get; private set; } = -1;
        public static int Scope { get; private set; } = 0;
        private static int _lastRunIdx = int.MinValue;
        private static int _navDecSeq;

        private static int _vocab, _emb, _msd, _mcd, _h;
        private static float[] _itemEmb, _enc0W, _enc0B, _enc2W, _enc2B, _sc0W, _sc0B, _sc2W, _sc2B;
        private static float[] _encIn, _h1, _e, _scIn, _logits;
        private static double[] _pr;
        private static float[][] _candBufs;

        public static void Clear()
        {
            IsLoaded = false;
            Version = -1;
            Scope = 0;
        }

        public static void ResetRunSeq()
        {
            _lastRunIdx = int.MinValue;
            _navDecSeq = 0;
        }

        public static bool LoadFromCombinedBytes(byte[] raw, int version = 0)
        {
            Clear();
            if (raw == null || raw.Length < UltraWirePolicy.ExpectedUmacBytes + ExpectedUnavBytes)
                return false;
            int off = UltraWirePolicy.ExpectedUmacBytes;
            while (off + 32 <= raw.Length)
            {
                if (raw[off] == (byte)'U' && raw[off + 1] == (byte)'N' && raw[off + 2] == (byte)'A' && raw[off + 3] == (byte)'V')
                    return LoadFromBytes(raw, off, version);
                if (raw[off] == (byte)'U' && raw[off + 1] == (byte)'W' && raw[off + 2] == (byte)'I' && raw[off + 3] == (byte)'R')
                {
                    off += UltraWirePolicy.ExpectedUwirBytes;
                    continue;
                }
                if (raw[off] == (byte)'U' && raw[off + 1] == (byte)'A' && raw[off + 2] == (byte)'T' && raw[off + 3] == (byte)'T')
                {
                    off += UltraMacroPolicy.ExpectedUattBytes;
                    continue;
                }
                break;
            }
            return false;
        }

        public static bool LoadFromBytes(byte[] raw, int offset, int version)
        {
            if (raw == null || offset < 0 || raw.Length < offset + ExpectedUnavBytes)
            {
                Clear();
                return false;
            }
            if (raw[offset] != (byte)'U' || raw[offset + 1] != (byte)'N' || raw[offset + 2] != (byte)'A' || raw[offset + 3] != (byte)'V')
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
            _logits = new float[MaxNavCands];
            _pr = new double[MaxNavCands];
            if (_candBufs == null || _candBufs.Length < MaxNavCands)
            {
                _candBufs = new float[MaxNavCands][];
                for (int i = 0; i < MaxNavCands; i++) _candBufs[i] = new float[_mcd];
            }
            Version = version;
            IsLoaded = true;
            return true;
        }

        private static float[] ReadFloats(BinaryReader br, int count)
        {
            var a = new float[count];
            for (int i = 0; i < count; i++) a[i] = br.ReadSingle();
            return a;
        }

        private static float ClampF(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);

        public static float[] CandBuffer(int ci) => _candBufs[ci];

        public static void BuildNodeCand(bool revealed, TileType effType, int hopsFromMe, int hopsToGoal,
            float fightMeanDmg, float fightLoseProb, bool supplyEnough, bool inTerritory,
            bool stormActive, float stormProg, float subScore, float superBestScore, bool isSuperBest, float[] cf)
        {
            Array.Clear(cf, 0, 20);
            cf[0] = 0f;
            cf[1] = revealed ? 1f : 0f;
            if (revealed)
            {
                switch (effType)
                {
                    case TileType.Battle:      cf[2] = 1f; break;
                    case TileType.EliteBattle: cf[3] = 1f; break;
                    case TileType.Shop:        cf[4] = 1f; break;
                    case TileType.Rest:        cf[5] = 1f; break;
                    case TileType.Treasure:    cf[6] = 1f; break;
                    case TileType.Event:       cf[7] = 1f; break;
                    default:                   cf[8] = 1f; break;
                }
            }
            cf[9]  = Math.Min(20, Math.Max(0, hopsFromMe)) / 10f;
            cf[10] = hopsToGoal == int.MaxValue ? 2.5f : Math.Min(25, Math.Max(0, hopsToGoal)) / 10f;
            cf[11] = ClampF(fightMeanDmg, 0f, 2f);
            cf[12] = ClampF(fightLoseProb, 0f, 1f);
            cf[13] = supplyEnough ? 1f : 0f;
            cf[14] = inTerritory ? 1f : 0f;
            cf[15] = stormActive ? 1f : 0f;
            cf[16] = stormActive ? ClampF(stormProg, -1f, 1.5f) : 0f;
            cf[17] = ClampF(subScore, -5f, 5f);
            cf[18] = isSuperBest ? 1f : 0f;
            cf[19] = isSuperBest ? 0f : ClampF((subScore - superBestScore) * 2f, -10f, -1e-4f);
        }

        public static void BuildExitCand(int hopsToGoalNow, bool supplyEnough, bool stormActive, float stormProg,
            float superBestScore, bool isSuperBest, float[] cf)
        {
            Array.Clear(cf, 0, 20);
            cf[0]  = 1f;
            cf[9]  = hopsToGoalNow == int.MaxValue ? 2.5f : Math.Min(25, Math.Max(0, hopsToGoalNow)) / 10f;
            cf[10] = 0f;
            cf[13] = supplyEnough ? 1f : 0f;
            cf[15] = stormActive ? 1f : 0f;
            cf[16] = stormActive ? ClampF(stormProg, -1f, 1.5f) : 0f;
            cf[17] = 0f;
            cf[18] = isSuperBest ? 1f : 0f;
            cf[19] = isSuperBest ? 0f : ClampF((0f - superBestScore) * 2f, -10f, -1e-4f);
        }

        public static void EvalLogits(float[] state, List<int> ownedIds, List<float[]> cands, float[] logits)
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
            for (int j = 0; j < emb; j++) scIn[h + j] = 0f;
            for (int ci = 0; ci < cands.Count; ci++)
            {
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

        public static int PickAndRecord(float[] state, List<int> owned, List<int> candIds, List<float[]> cands,
            int totalCands, int runDepth, int superBestIdx, bool stochastic, bool recordTraj)
        {
            if (GameRng.RunIndex != _lastRunIdx)
            {
                _lastRunIdx = GameRng.RunIndex;
                _navDecSeq = 0;
            }
            int decSeq = _navDecSeq++;

            EvalLogits(state, owned, cands, _logits);
            double mx = double.NegativeInfinity;
            for (int i = 0; i < totalCands; i++) if (_logits[i] > mx) mx = _logits[i];
            double z = 0.0;
            for (int i = 0; i < totalCands; i++) { _pr[i] = Math.Exp((double)_logits[i] - mx); z += _pr[i]; }

            int pick = 0;
            if (!stochastic)
            {
                for (int i = 1; i < totalCands; i++) if (_logits[i] > _logits[pick]) pick = i;
            }
            else
            {
                int seed = unchecked(GameRng.RunIndex * 7919 + runDepth * 65537 + decSeq * 257 + Version * 104729 + 77777);
                var rng = new Random(seed);
                double u = rng.NextDouble() * z, c = 0.0;
                pick = totalCands - 1;
                for (int i = 0; i < totalCands; i++) { c += _pr[i]; if (u < c) { pick = i; break; } }
            }

            if (recordTraj)
            {
                float lp = (float)Math.Log(_pr[pick] / z);
                RlBridge.RecordExternalDecision(owned, state, candIds, cands, pick, lp, superBestIdx);
            }
            return pick;
        }
    }
}
