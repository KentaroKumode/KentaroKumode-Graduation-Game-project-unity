// [F-tac] 戦術の消耗品の CPU の側: 表 (T[TI.I_Tac])・突き合わせの持たせ方・本物の側の Snap・網羅。 GPU の側は TacGpu.cs。
using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSystem;
using GameLoop;
using ItemSystem;

namespace GpuSim
{
    public static class TacTables
    {
        /// <summary>Tac.K* の並び → 品の id。</summary>
        public static readonly string[] Ids =
        {
            ItemIds.TacticSwap, ItemIds.TacticOil, ItemIds.TacticAcid, ItemIds.TacticNeedle, ItemIds.TacticChisel, ItemIds.TacticSand, ItemIds.TacticOrb, ItemIds.TacticMercury,
            ItemIds.OldLetter, ItemIds.Lure,
        };
        public static int Kind(string id) => Array.IndexOf(Ids, id);
        /// <summary>St の消耗品の種類 (0..15 = RestB・16..25 = Tac)・無ければ −1。 RunSt の番号の対応 (T_RunMap) もこれ。</summary>
        public static int StKind(string id) { int k = Array.IndexOf(RestBTables.ConsIds, id); if (k >= 0) return k; k = Kind(id); return k >= 0 ? RestB.NK + k : -1; }

        static readonly Type AR = typeof(AutoTest.AutoRunner);
        const BindingFlags P = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic;
        static object C(string n) => AR.GetField(n, P).GetRawConstantValue();
        static float KeepNow() => (float)AR.GetMethod("TacticKeepValue", P).Invoke(null, new object[] { false });

        public static void Items(int[] it)
        {
            int b = TI.I_Tac;
            it[b + Tac.T_Mode] = RestBTables.ConsMode;
            float keep = KeepNow();
            if (keep != (int)keep || keep < 0) throw new Exception("取っておく値が整数でない: " + keep);
            it[b + Tac.T_Keep] = (int)keep;
            it[b + Tac.T_Seed] = 0;   // RefSuper の AutoRunner は Begin を呼ばない = _deckLaRunSeed 0 (RefSet で確かめる)
            for (int i = 0; i < 8; i++) it[b + Tac.T_Silver + i] = -1;
            var sample = Consumables.SampleBoxLendPool;
            if (sample.Length != AxGold.SampleBoxPoolCount || sample.Length > 8) throw new Exception("〈行商人の見本箱〉の候補の数が想定外");
            for (int i = 0; i < sample.Length; i++) { int sk = StKind(sample[i]); if (sk < 0) throw new Exception("〈行商人の見本箱〉の候補が表に無い: " + sample[i]); it[b + Tac.T_Silver + i] = sk; }
            // RunSt の消耗品の番号 (RunTables の consList = ItemDatabase の並びの消耗品) → St の種類
            var cons = new List<string>();
            foreach (var x in ItemDatabase.Instance.GetAllItems())
                if (x != null && !string.IsNullOrEmpty(x.internalName) && x.category == ItemCategory.Consumable && !cons.Contains(x.internalName)) cons.Add(x.internalName);
            if (cons.Count > 32) throw new Exception("消耗品が 32 種を超えた");
            if (RunTables.NameByConsId != null && string.Join(",", RunTables.NameByConsId) != string.Join(",", cons)) throw new Exception("RunTables の消耗品の番号と並びが違う");
            for (int cid = 0; cid < 32; cid++) it[b + Tac.T_RunMap + cid] = cid < cons.Count ? StKind(cons[cid]) : -1;
            it[b + Tac.T_AcidMin] = (int)C("TacticAcidMinDefense");
            it[b + Tac.T_SandMin] = (int)C("TacticSandMinStage");
            it[b + Tac.T_Samples] = (int)C("TacticSwapSamples");
            it[b + Tac.T_KeepPerFight] = BitConverter.SingleToInt32Bits((float)C("TacticKeepPerFight"));
            it[b + Tac.T_KeepBoss] = BitConverter.SingleToInt32Bits((float)C("TacticKeepBossAhead"));
            it[b + Tac.T_FightsNoShop] = (int)C("TacticFightsNoShop");
            it[b + Tac.T_SwapLive] = 1;   // v4c: Consumables.cs の SwapHand はログの有無にかかわらず常に実行
            // 見張り: 種類の表と本物が同じ
            var fam = new HashSet<string>();
            foreach (var x in Consumables.TacticPool()) fam.Add(x.id);
            for (int k = 0; k < Tac.NTactic; k++) { if (!fam.Remove(Ids[k])) throw new Exception("戦術の消耗品でない: " + Ids[k]); if (ItemIds.ConsTierOf(Ids[k]) > 1) throw new Exception("戦術の消耗品の Tier が 1 でない (OnConsumableUse の量)"); }
            if (fam.Count > 0) throw new Exception("移していない戦術の消耗品: " + string.Join(",", fam));
            if (ItemIds.ConsFamilyOf(ItemIds.Lure) != ItemIds.ConsLureFamily || ItemIds.ConsFamilyOf(ItemIds.OldLetter) == ItemIds.ConsTacticFamily) throw new Exception("囮罠・古い手紙の系統が想定外");
            if (RestBTables.ConsMode >= 5 && RefSuper.Runner != null && !RefSuper.Runner.v3.hpLedger) throw new Exception("取っておく値の × wDef (ledger でない) は移していない");
        }

        /// <summary>本物の側: 戦闘 c の戦術の消耗品 (RestBTables.RefSetCons の後・GPU の Tac.BattleStart と同じ式)。</summary>
        public static void RefSet(int c, RunState run)
        {
            if (RestBTables.ConsMode < 5) return;
            if (RefSuper.Runner != null)
            {
                if ((int)AR.GetField("_deckLaRunSeed", P).GetValue(RefSuper.Runner) != SimTables.T[SimTables.T[TI.ItemBase] + TI.I_Tac + Tac.T_Seed]) throw new Exception("_deckLaRunSeed が表と違う");
                if (!RefSuper.Runner.v3.hpLedger) throw new Exception("取っておく値の × wDef (ledger でない) は移していない");
            }
            if (KeepNow() != SimTables.T[SimTables.T[TI.ItemBase] + TI.I_Tac + Tac.T_Keep]) throw new Exception("取っておく値が表と違う (航行の地図を読む)");
            if (run.terminalDeck.Exists(id => !TerminalCards.Get(id).basic) && run.ownedPassiveItems.Contains(ItemIds.LinkPouch)) return;   // RestBTables.RefSetCons と同じ
            ulong v = Tac.TacOf(c, RestBTables.ConsMode);
            for (int k = 0; k < Tac.NK; k++) for (int q = 0; q < (int)((v >> (4 * k)) & 15); q++) run.ownedConsumables.Add(Ids[k]);
        }

        /// <summary>[Snap 158〜] (Tac.SnapField と同じ並び)。</summary>
        public static int[] Capture(ItemSystem.PassiveSkills.CombatContext ctx)
        {
            ulong v = 0;
            foreach (var id in GameManager.Instance.Run.ownedConsumables) { int k = Kind(id); if (k >= 0) v += 1UL << (4 * k); }
            var st = RefHarness.Deck.state;
            return new[] { (int)(uint)v, (int)(uint)(v >> 32),
                (ctx.GetAccumulated(CombatManager.TacticNeedleKey) > 0f ? 1 : 0) | ((int)ctx.GetAccumulated(CombatManager.TacticAcidKey) << 1) | (st.ignoreCond ? 256 : 0) | (st.doubleAll ? 512 : 0) };
        }

        static readonly long[] HeldF = new long[Tac.NK], UsedF = new long[Tac.NK], UsedN = new long[Tac.NK];
        static long Fights;
        /// <summary>GPU の書き出し (Tac.Write) から品ごとの網羅を足す (一致した戦闘は本物と同じ)。</summary>
        public static void Note(int[] go, int o)
        {
            ulong u = (uint)go[o] | ((ulong)(uint)go[o + 1] << 32), h = (uint)go[o + 2] | ((ulong)(uint)go[o + 3] << 32);
            if (h != 0) Fights++;
            for (int k = 0; k < Tac.NK; k++)
            {
                int hk = (int)((h >> (4 * k)) & 15), uk = (int)((u >> (4 * k)) & 15);
                if (hk > 0) HeldF[k]++;
                if (uk > 0) UsedF[k]++;
                UsedN[k] += uk;
            }
        }

        public static void Report()
        {
            if (Fights == 0 && RestBTables.ConsMode < 5) return;
            var sb = new System.Text.StringBuilder($"戦術の消耗品ほか: 持たせた戦闘 {Fights}\n戦術の消耗品の網羅 (持たせた戦闘 / 使った戦闘 / 使った回数):");
            for (int k = 0; k < Tac.NK; k++) sb.Append($" {Ids[k]} {HeldF[k]}/{UsedF[k]}/{UsedN[k]}");
            sb.Append("\n本物の BOT の戦術の消耗品を使った回数 (AutoRunner.TacticUses):");
            foreach (var kv in AutoTest.AutoRunner.TacticUses) sb.Append($" {kv.Key} {kv.Value}");
            Console.WriteLine(sb);
        }
    }
}
