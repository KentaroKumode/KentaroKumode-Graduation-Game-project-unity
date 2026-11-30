using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace AutoTest
{
    /// <summary>
    /// 強化学習の口 (ブランチ rl-combat)。 ワーカーを標準入出力で外の方策 (train.py / train_macro.py) につなぐ。
    /// <para>戦闘配線: <c>RL&gt;d|局面|候補0;候補1;…|botBest</c> → 番号。 戦闘終: <c>RL&gt;e|hp|maxHp|won</c></para>
    /// <para>マクロ (秘宝提示・見送り): <c>RL&gt;m|ラン状態|所持ID,…|id0:特徴;…;0:見送り特徴|botBest</c> → 番号。 ラン終: <c>RL&gt;r|depth|c3|c5|won</c></para>
    /// </summary>
    public static class RlBridge
    {
        /// <summary>相手 (外の方策) が居なくなった。 以後は今の BOT で続ける。</summary>
        public static bool Dead;
        /// <summary>マクロ RL (秘宝提示・見送り換金) を標準入出力で外の方策に委ねるか。</summary>
        public static bool MacroActive;
        /// <summary>[先読みの試作] 答えの行が "R&lt;塩&gt;:&lt;番号&gt;" の時、 番号の手を選ぶ前にこの口で乱数を替える (AutoRunner が差し込む)。</summary>
        public static Action<ulong> OnResalt;
        /// <summary>持ち物の集合に端子の山札も入れる (<c>AutoRunner.rlOwnedTerminals</c>・既定 切)。</summary>
        public static bool OwnedTerminals;
        /// <summary>[速い学習の口・2026-11-28] マクロの判断をワーカーの中の網 (<see cref="RlLocalPolicy"/>) で選び、 1 ランの軌跡をラン終わりにまとめて送る (AutoRunner.rlLocalPolicy)。</summary>
        public static bool Local;
        /// <summary>[速い学習の口] 確率で引かず、 いちばん点の高い手を選ぶ。</summary>
        public static bool LocalGreedy;
        /// <summary>[UWIR 学習] true のときマクロは最良の手を選び軌跡には書かず、 戦闘配線の判断だけを軌跡に書く。</summary>
        public static bool WireSampleOnly;
        /// <summary>[UNAV 学習] true のときマクロ・配線は最良の手を選び軌跡には書かず、 マップ航行の判断だけを軌跡に書く。</summary>
        public static bool NavSampleOnly;
        private static System.Random _localRng;
        private static readonly System.IO.MemoryStream _traj = new System.IO.MemoryStream(1 << 18);
        private static readonly System.IO.BinaryWriter _tw = new System.IO.BinaryWriter(_traj);
        private static int _nDec;
        private static float[] _lg = new float[64];
        private static double[] _pr = new double[64];

        private static void StartLocalRun()
        {
            _inRun = true; _nDec = 0;
            _traj.SetLength(0); _tw.Write(0);   // 先頭の 4 バイトは判断の数 (ラン終わりに書き直す)
            _localRng = new System.Random(unchecked(GameLoop.GameRng.RunIndex * 7919 + RlLocalPolicy.Version * 104729 + 12345));
        }

        internal static void RecordExternalDecision(List<int> ownedIds, float[] state, List<int> candIds, List<float[]> cands, int pick, float lp, int botBest)
        {
            if (!_inRun) StartLocalRun();
            int n = cands.Count;
            _tw.Write(ownedIds.Count); for (int i = 0; i < ownedIds.Count; i++) _tw.Write(ownedIds[i]);
            _tw.Write(state.Length); for (int i = 0; i < state.Length; i++) _tw.Write(state[i]);
            int cl = n > 0 ? cands[0].Length : 0;
            _tw.Write(n); _tw.Write(cl);
            for (int i = 0; i < n; i++) _tw.Write(candIds[i]);
            for (int i = 0; i < n; i++) { var cf = cands[i]; for (int j = 0; j < cl; j++) _tw.Write(j < cf.Length ? cf[j] : 0f); }
            _tw.Write(pick); _tw.Write(lp); _tw.Write(botBest);
            _nDec++;
        }

        /// <summary>[速い学習の口] 網で点を付けて手を選び、 軌跡に書く。 書く物: 所持 ID・局面・候補 ID・候補の特徴・選んだ手・その対数確率・BOT の手。</summary>
        private static int ChooseLocal(float[] state, List<int> ownedIds, List<int> candIds, List<float[]> cands, int botBest)
        {
            if (!_inRun) StartLocalRun();
            int n = cands.Count;
            if (_lg.Length < n) { _lg = new float[n * 2]; _pr = new double[n * 2]; }
            RlLocalPolicy.Logits(state, ownedIds, candIds, cands, _lg);
            if (WireSampleOnly || NavSampleOnly)
            {
                int gPick = 0;
                for (int i = 1; i < n; i++) if (_lg[i] > _lg[gPick]) gPick = i;
                return gPick;
            }
            double mx = double.NegativeInfinity;
            for (int i = 0; i < n; i++) if (_lg[i] > mx) mx = _lg[i];
            double z = 0;
            for (int i = 0; i < n; i++) { _pr[i] = Math.Exp(_lg[i] - mx); z += _pr[i]; }
            int pick = 0;
            if (LocalGreedy) { for (int i = 1; i < n; i++) if (_lg[i] > _lg[pick]) pick = i; }
            else
            {
                double u = _localRng.NextDouble() * z, c = 0; pick = n - 1;
                for (int i = 0; i < n; i++) { c += _pr[i]; if (u < c) { pick = i; break; } }
            }
            float lp = (float)Math.Log(_pr[pick] / z);
            _tw.Write(ownedIds.Count); for (int i = 0; i < ownedIds.Count; i++) _tw.Write(ownedIds[i]);
            _tw.Write(state.Length); for (int i = 0; i < state.Length; i++) _tw.Write(state[i]);
            int cl = n > 0 ? cands[0].Length : 0;
            _tw.Write(n); _tw.Write(cl);
            for (int i = 0; i < n; i++) _tw.Write(candIds[i]);
            for (int i = 0; i < n; i++) { var cf = cands[i]; for (int j = 0; j < cl; j++) _tw.Write(j < cf.Length ? cf[j] : 0f); }
            _tw.Write(pick); _tw.Write(lp); _tw.Write(botBest);
            _nDec++;
            return pick;
        }
        private static bool _inFight;
        private static bool _inRun;
        private static readonly StringBuilder _sb = new StringBuilder(4096);
        private static Dictionary<string, int> _passiveIdx;
        private static Dictionary<string, int> _terminalIdx;
        private static Dictionary<string, int> _consumableIdx;

        /// <summary>全パッシブ ID を Ordinal 昇順で 1..V に割り当てる (0 = 見送り / 未知)。</summary>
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

        /// <summary>全端子 baseId を Ordinal 昇順で 300..511 に割り当てる (パッシブ 1..~250 と衝突しない共有語彙)。</summary>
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

        /// <summary>全消耗品 (戦術消耗品・護符・回復薬など) を Ordinal 昇順で 440..511 に割り当てる (パッシブ・端子と非衝突)。</summary>
        public static int ConsumableIndex(string id)
        {
            if (string.IsNullOrEmpty(id)) return 0;
            if (_consumableIdx == null)
            {
                _consumableIdx = new Dictionary<string, int>(StringComparer.Ordinal);
                var db = ItemSystem.ItemDatabase.Instance;
                var list = new List<string>();
                if (db != null)
                {
                    foreach (var it in db.GetAllItems())
                        if (it != null && it.IsConsumable && !string.IsNullOrEmpty(it.id)) list.Add(it.id);
                }
                list.Sort(StringComparer.Ordinal);
                for (int i = 0; i < list.Count && 440 + i < 512; i++) _consumableIdx[list[i]] = 440 + i;
            }
            return _consumableIdx.TryGetValue(id, out int idx) ? idx : 0;
        }

        public static int Choose(float[] state, List<float[]> cands, int botBest)
        {
            _inFight = true;
            _sb.Clear(); _sb.Append("RL>d|");
            Join(state); _sb.Append('|');
            for (int i = 0; i < cands.Count; i++) { if (i > 0) _sb.Append(';'); Join(cands[i]); }
            _sb.Append('|').Append(botBest);
            Console.Out.WriteLine(_sb.ToString()); Console.Out.Flush();
            string line = Console.In.ReadLine();
            if (line == null) { Dead = true; return botBest; }
            return int.TryParse(line.Trim(), out int k) && k >= 0 && k < cands.Count ? k : botBest;
        }

        public static void EndFight(int hp, int maxHp, bool won)
        {
            if (!_inFight) return;
            _inFight = false;
            Console.Out.WriteLine("RL>e|" + hp + "|" + maxHp + "|" + (won ? 1 : 0)); Console.Out.Flush();
        }

        public static int ChooseMacro(float[] state, List<int> ownedIds, List<int> candIds, List<float[]> cands, int botBest)
        {
            if (Local && RlLocalPolicy.IsLoaded && cands != null && cands.Count > 0) return ChooseLocal(state, ownedIds, candIds, cands, botBest);
            _inRun = true;
            _sb.Clear(); _sb.Append("RL>m|");
            Join(state); _sb.Append('|');
            for (int i = 0; i < ownedIds.Count; i++) { if (i > 0) _sb.Append(','); _sb.Append(ownedIds[i]); }
            _sb.Append('|');
            for (int i = 0; i < cands.Count; i++)
            {
                if (i > 0) _sb.Append(';');
                _sb.Append(candIds[i]).Append(':');
                Join(cands[i]);
            }
            _sb.Append('|').Append(botBest);
            Console.Out.WriteLine(_sb.ToString()); Console.Out.Flush();
            string line = Console.In.ReadLine();
            if (line == null) { Dead = true; return botBest; }
            line = line.Trim();
            if (line.Length > 2 && line[0] == 'R')
            {
                int colon = line.IndexOf(':');
                if (colon > 1 && ulong.TryParse(line.Substring(1, colon - 1), out ulong salt)) { OnResalt?.Invoke(salt); line = line.Substring(colon + 1); }
            }
            return int.TryParse(line, out int k) && k >= 0 && k < cands.Count ? k : botBest;
        }

        public static void EndRun(int depth, bool cleared3, bool cleared5, bool won)
        {
            if (Local && RlLocalPolicy.IsLoaded)
            {
                // 判断の無かったランも送る (母数から黙って落とさない)。 送った後、 Python の返事 (C = 続ける・W 場所|版 = 重みを読み直す) を待つ
                if (!_inRun) StartLocalRun();
                _inRun = false;
                _tw.Flush();
                long len = _traj.Length;
                _traj.Position = 0; _tw.Write(_nDec); _tw.Flush(); _traj.Position = len;
                string b64 = Convert.ToBase64String(_traj.GetBuffer(), 0, (int)len);
                Console.Out.WriteLine($"RL>T|{depth}|{(cleared3 ? 1 : 0)}|{(cleared5 ? 1 : 0)}|{(won ? 1 : 0)}|{RlLocalPolicy.Version}|{b64}");
                Console.Out.Flush();
                if (Dead) return;
                string reply = Console.In.ReadLine();
                if (reply == null) { Dead = true; return; }
                if (reply.StartsWith("W ", StringComparison.Ordinal))
                {
                    int bar = reply.LastIndexOf('|');
                    if (bar > 2 && int.TryParse(reply.Substring(bar + 1), out int ver)) RlLocalPolicy.Load(reply.Substring(2, bar - 2), ver);
                }
                return;
            }
            if (!_inRun) return;
            _inRun = false;
            Console.Out.WriteLine($"RL>r|{depth}|{(cleared3 ? 1 : 0)}|{(cleared5 ? 1 : 0)}|{(won ? 1 : 0)}");
            Console.Out.Flush();
        }

        private static void Join(float[] v)
        {
            for (int i = 0; i < v.Length; i++) { if (i > 0) _sb.Append(','); _sb.Append(v[i].ToString("0.####", CultureInfo.InvariantCulture)); }
        }
    }
}
