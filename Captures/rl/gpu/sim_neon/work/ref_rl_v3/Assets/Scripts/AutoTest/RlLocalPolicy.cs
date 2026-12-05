using System;
using System.Collections.Generic;
using System.IO;

namespace AutoTest
{
    /// <summary>
    /// [速い学習の口] ワーカーの中でマクロ方策 (UMAC + UATT 残差統合網) を推論する。
    /// 本番の推論器 (<see cref="UltraMacroPolicy"/>) と 100% 同じ実装を共有し、
    /// ファイルパスからの動的再読み込みと全候補ロジットの書き出し口を提供する。
    /// </summary>
    internal static class RlLocalPolicy
    {
        public static int Version = -1;
        public static bool IsLoaded => Version >= 0 && UltraMacroPolicy.IsLoaded;

        public static bool Load(string path, int version)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            byte[] raw = File.ReadAllBytes(path);
            if (!UltraMacroPolicy.LoadFromRawBytes(raw, version)) return false;
            Version = version;
            return true;
        }

        public static void Logits(float[] state, List<int> ownedIds, List<int> candIds, List<float[]> cands, float[] logits)
        {
            UltraMacroPolicy.EvalLogits(state, ownedIds, candIds, cands, logits);
        }
    }
}
