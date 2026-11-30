using System;
using System.Collections.Generic;
using System.IO;

namespace AutoTest
{
    /// <summary>
    /// [速い学習の口・2026-11-28] ワーカーの中でマクロ方策の網を推論する (Python と 1 判断ごとにやり取りしない)。
    /// 重みの形式と計算は本番の推論器 (Assets/Scripts/AutoTest/Ultra/UltraMacroPolicy.cs) と同じ。 違いは、
    /// 重みをファイルの場所から読み直せることと、 候補ごとの点 (logit) を全部返すこと (確率で引くため)。
    /// </summary>
    internal static class RlLocalPolicy
    {
        /// <summary>読み込んだ重みの版 (Python が更新のたびに上げる)。 未読み込みは −1。</summary>
        public static int Version = -1;
        public static bool IsLoaded => Version >= 0;

        private static int _vocab, _emb, _msd, _mcd, _h;
        private static float[] _itemEmb, _enc0W, _enc0B, _enc2W, _enc2B, _sc0W, _sc0B, _sc2W, _sc2B;
        private static float[] _encIn, _h1, _e, _scIn;

        public static bool Load(string path, int version)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            byte[] raw = File.ReadAllBytes(path);
            if (raw.Length < 24 || raw[0] != (byte)'U' || raw[1] != (byte)'M' || raw[2] != (byte)'A' || raw[3] != (byte)'C') return false;
            using (var ms = new MemoryStream(raw))
            using (var br = new BinaryReader(ms))
            {
                br.ReadBytes(4);
                _vocab = br.ReadInt32(); _emb = br.ReadInt32(); _msd = br.ReadInt32(); _mcd = br.ReadInt32(); _h = br.ReadInt32();
                _itemEmb = Floats(br, _vocab * _emb);
                _enc0W = Floats(br, _h * (_msd + 2 * _emb)); _enc0B = Floats(br, _h);
                _enc2W = Floats(br, _h * _h); _enc2B = Floats(br, _h);
                _sc0W = Floats(br, _h * (_h + _emb + _mcd)); _sc0B = Floats(br, _h);
                _sc2W = Floats(br, _h); _sc2B = Floats(br, 1);
            }
            _encIn = new float[_msd + 2 * _emb]; _h1 = new float[_h]; _e = new float[_h]; _scIn = new float[_h + _emb + _mcd];
            UltraWirePolicy.LoadFromBytes(raw, UltraWirePolicy.ExpectedUmacBytes, version);
            UltraNavPolicy.LoadFromCombinedBytes(raw, version);
            Version = version;
            return true;
        }

        private static float[] Floats(BinaryReader br, int n) { var a = new float[n]; for (int i = 0; i < n; i++) a[i] = br.ReadSingle(); return a; }

        /// <summary>候補ごとの点を <paramref name="logits"/> へ書く (長さ ≧ 候補の数)。 計算の順序は UltraMacroPolicy.Choose と同じ。</summary>
        public static void Logits(float[] state, List<int> ownedIds, List<int> candIds, List<float[]> cands, float[] logits)
        {
            int emb = _emb, msd = _msd, mcd = _mcd, h = _h;
            var encIn = _encIn;
            Array.Clear(encIn, 0, encIn.Length);
            int stCopy = Math.Min(msd, state.Length);
            for (int i = 0; i < stCopy; i++) encIn[i] = state[i];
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
                int cfLen = Math.Min(mcd, cf.Length);
                for (int j = 0; j < cfLen; j++) scIn[h + emb + j] = cf[j];
                for (int j = cfLen; j < mcd; j++) scIn[h + emb + j] = 0f;
                float logit = _sc2B[0];
                for (int r = 0; r < h; r++)
                {
                    float acc = _sc0B[r]; int row = r * scInDim;
                    for (int c = 0; c < scInDim; c++) acc += _sc0W[row + c] * scIn[c];
                    logit += _sc2W[r] * (float)Math.Tanh(acc);
                }
                logits[ci] = logit;
            }
        }
    }
}
