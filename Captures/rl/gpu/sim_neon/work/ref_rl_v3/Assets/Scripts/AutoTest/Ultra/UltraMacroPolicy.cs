using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace AutoTest
{
    /// <summary>Ultra の用途別プロファイル (将来的に HIGH-MAX / LOW の重みを差し替え追加できる)。</summary>
    public enum UltraProfile
    {
        /// <summary>対ヴェスカ最強勝率 (標準難易度・既定)。</summary>
        Max = 0,
        /// <summary>最高難易度 (難易度 10・七つの大罪) 対ヴェスカ用 (未配置時は Max へフォールバック)。</summary>
        HighMax = 1,
        /// <summary>3 層ボス用 (未配置時は Max へフォールバック)。</summary>
        Low = 2,
    }

    /// <summary>
    /// 強化学習済み MacroPolicy (DeepSets Embedding + 2 層 Tanh MLP) の純 C# 決定論推論器。
    /// Python / GPU 一切不要で、Unity Editor と DiceBoundHeadless の両方から 0.05ms 未満で動く。
    /// </summary>
    public static class UltraMacroPolicy
    {
        public static bool Active;
        public static UltraProfile LoadedProfile { get; private set; } = UltraProfile.Max;
        public static bool IsLoaded => _loaded;

        private static bool _loaded;
        private static int _vocab, _emb, _msd, _mcd, _h;
        private static float[] _itemEmb, _enc0W, _enc0B, _enc2W, _enc2B, _sc0W, _sc0B, _sc2W, _sc2B;

        private static Dictionary<string, int> _passiveIdx;
        private static Dictionary<string, int> _terminalIdx;

        public static string ResourceNameOf(UltraProfile p)
        {
            switch (p)
            {
                case UltraProfile.HighMax: return "rl_macro_ultra_high_max";
                case UltraProfile.Low:     return "rl_macro_ultra_low";
                default:                   return "rl_macro_ultra_max";
            }
        }

        /// <summary>指定プロファイルの重みを読み込む。未配置なら Max へフォールバック。成功時 true。</summary>
        public static bool EnsureLoaded(UltraProfile profile = UltraProfile.Max)
        {
            if (_loaded && LoadedProfile == profile) return true;
            byte[] raw = ReadBytes(ResourceNameOf(profile));
            UltraProfile actual = profile;
            if (raw == null && profile != UltraProfile.Max)
            {
                raw = ReadBytes(ResourceNameOf(UltraProfile.Max));
                actual = UltraProfile.Max;
            }
            if (raw == null || raw.Length < 24)
            {
                Debug.LogWarning($"[UltraMacroPolicy] 重みファイルが見つからない: {ResourceNameOf(profile)}.bytes");
                return false;
            }
            if (raw[0] != (byte)'U' || raw[1] != (byte)'M' || raw[2] != (byte)'A' || raw[3] != (byte)'C')
            {
                Debug.LogError("[UltraMacroPolicy] 重みヘッダ不正");
                return false;
            }
            using (var ms = new MemoryStream(raw))
            using (var br = new BinaryReader(ms))
            {
                br.ReadBytes(4);
                _vocab = br.ReadInt32();
                _emb   = br.ReadInt32();
                _msd   = br.ReadInt32();
                _mcd   = br.ReadInt32();
                _h     = br.ReadInt32();
                _itemEmb = ReadFloats(br, _vocab * _emb);
                _enc0W   = ReadFloats(br, _h * (_msd + 2 * _emb));
                _enc0B   = ReadFloats(br, _h);
                _enc2W   = ReadFloats(br, _h * _h);
                _enc2B   = ReadFloats(br, _h);
                _sc0W    = ReadFloats(br, _h * (_h + _emb + _mcd));
                _sc0B    = ReadFloats(br, _h);
                _sc2W    = ReadFloats(br, _h);
                _sc2B    = ReadFloats(br, 1);
            }
            UltraWirePolicy.LoadFromBytes(raw, UltraWirePolicy.ExpectedUmacBytes, 0);
            UltraNavPolicy.LoadFromCombinedBytes(raw, 0);
            _loaded = true;
            LoadedProfile = actual;
            return true;
        }

        private static float[] ReadFloats(BinaryReader br, int count)
        {
            var a = new float[count];
            for (int i = 0; i < count; i++) a[i] = br.ReadSingle();
            return a;
        }

        private static byte[] ReadBytes(string resName)
        {
            // 1. Headless / ビルド隣 Resources/
            string file = resName + ".bytes";
            string p1 = Path.Combine(AppContext.BaseDirectory ?? "", "Resources", file);
            if (File.Exists(p1)) return File.ReadAllBytes(p1);
#if !HEADLESS
            // 2. Unity Resources.Load
            var ta = Resources.Load<TextAsset>(resName);
            if (ta != null && ta.bytes != null && ta.bytes.Length > 0) return ta.bytes;
#endif
            // 3. Editor Assets/Resources/
            if (!string.IsNullOrEmpty(Application.dataPath))
            {
                string p2 = Path.Combine(Application.dataPath, "Resources", file);
                if (File.Exists(p2)) return File.ReadAllBytes(p2);
            }
            return null;
        }

        /// <summary>全パッシブ ID を Ordinal 昇順で 1..V に割り当てる (train_macro.py / RlBridge と完全一致)。</summary>
        public static int PassiveIndex(string id)
        {
            if (string.IsNullOrEmpty(id)) return 0;
            if (_passiveIdx == null)
            {
                _passiveIdx = new Dictionary<string, int>(StringComparer.Ordinal);
                var db = ItemSystem.ItemDatabase.Instance;
                var list = new List<string>();
                if (db != null)
                {
                    foreach (var it in db.GetAllItems())
                        if (it != null && it.IsPassive && !string.IsNullOrEmpty(it.id)) list.Add(it.id);
                }
                list.Sort(StringComparer.Ordinal);
                for (int i = 0; i < list.Count; i++) _passiveIdx[list[i]] = i + 1;
            }
            return _passiveIdx.TryGetValue(id, out int idx) ? idx : 0;
        }

        /// <summary>全端子 baseId を Ordinal 昇順で 300..511 に割り当てる (train_macro.py / RlBridge と完全一致)。</summary>
        public static int TerminalIndex(string id)
        {
            if (string.IsNullOrEmpty(id)) return 0;
            if (_terminalIdx == null)
            {
                _terminalIdx = new Dictionary<string, int>(StringComparer.Ordinal);
                var set = new HashSet<string>(StringComparer.Ordinal);
                foreach (var d in CombatSystem.TerminalCards.All)
                    if (d != null && !string.IsNullOrEmpty(d.baseId)) set.Add(d.baseId);
                var list = new List<string>(set);
                list.Sort(StringComparer.Ordinal);
                for (int i = 0; i < list.Count && 300 + i < 512; i++) _terminalIdx[list[i]] = 300 + i;
            }
            var def = CombatSystem.TerminalCards.Get(id);
            string key = def != null && !string.IsNullOrEmpty(def.baseId) ? def.baseId : id;
            return _terminalIdx.TryGetValue(key, out int idx) ? idx : 0;
        }

        /// <summary>候補集合から greedy (argmax) で 1 つ選ぶ。未ロード時は botBest を返す。</summary>
        public static int Choose(float[] state, List<int> ownedIds, List<int> candIds, List<float[]> cands, int botBest)
        {
            if (!_loaded || cands == null || cands.Count == 0) return botBest;
            int emb = _emb, msd = _msd, mcd = _mcd, h = _h;

            // 1. DeepSets mean + max pooling over owned passives
            var encIn = new float[msd + 2 * emb];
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
            if (oCnt > 0)
            {
                float inv = 1f / oCnt;
                for (int j = 0; j < emb; j++) encIn[msd + j] *= inv;
            }
            else
            {
                for (int j = 0; j < emb; j++) encIn[msd + emb + j] = 0f;
            }

            // 2. Encoder MLP: Linear -> Tanh -> Linear -> Tanh
            var h1 = new float[h];
            int encInDim = msd + 2 * emb;
            for (int r = 0; r < h; r++)
            {
                float acc = _enc0B[r];
                int row = r * encInDim;
                for (int c = 0; c < encInDim; c++) acc += _enc0W[row + c] * encIn[c];
                h1[r] = (float)Math.Tanh(acc);
            }
            var e = new float[h];
            for (int r = 0; r < h; r++)
            {
                float acc = _enc2B[r];
                int row = r * h;
                for (int c = 0; c < h; c++) acc += _enc2W[row + c] * h1[c];
                e[r] = (float)Math.Tanh(acc);
            }

            // 3. Score each candidate: [e, item_emb(cid), cand_f] -> Linear -> Tanh -> Linear(1)
            int scInDim = h + emb + mcd;
            var scIn = new float[scInDim];
            for (int i = 0; i < h; i++) scIn[i] = e[i];

            int best = 0;
            float bestLogit = float.NegativeInfinity;
            for (int ci = 0; ci < cands.Count; ci++)
            {
                int cid = (candIds != null && ci < candIds.Count) ? candIds[ci] : 0;
                if (cid > 0 && cid < _vocab)
                {
                    int off = cid * emb;
                    for (int j = 0; j < emb; j++) scIn[h + j] = _itemEmb[off + j];
                }
                else
                {
                    for (int j = 0; j < emb; j++) scIn[h + j] = 0f;
                }
                var cf = cands[ci];
                int cfLen = Math.Min(mcd, cf.Length);
                for (int j = 0; j < cfLen; j++) scIn[h + emb + j] = cf[j];
                for (int j = cfLen; j < mcd; j++) scIn[h + emb + j] = 0f;

                float logit = _sc2B[0];
                for (int r = 0; r < h; r++)
                {
                    float acc = _sc0B[r];
                    int row = r * scInDim;
                    for (int c = 0; c < scInDim; c++) acc += _sc0W[row + c] * scIn[c];
                    logit += _sc2W[r] * (float)Math.Tanh(acc);
                }
                if (logit > bestLogit) { bestLogit = logit; best = ci; }
            }
            return best;
        }
    }
}
