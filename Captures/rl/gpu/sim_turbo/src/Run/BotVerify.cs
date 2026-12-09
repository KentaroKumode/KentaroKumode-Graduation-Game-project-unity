// 段取り 5 (流れ F): 秘宝の BOT (PassBot) と端子の BOT (TermBot) の単体の突き合わせ。 本物 (本番のワーカーと同じ設定で Begin した AutoRunner) と
// ランダムな持ち物・山札・呪いの印の状態で、 買いの点・選んだ添字を比べる。   --verify-bots <件数>
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using AutoTest;
using GameLoop;
using ILGPU;
using ILGPU.Runtime;

namespace GpuSim
{
    public static class BotVerify
    {
        const int OutW = 8 + 6;   // BuyScore × 8 (bits) + ChooseOrSkip, ByBuyScore, Lowest, TermReward, Prune, (空き)
        const int InW = 4;        // o0 lo/hi, o1 lo/hi は RunSt と別に: [o0, o1, n, termOffers]

        static void Kernel(Index1D i, ArrayView<RunSt> st, ArrayView<long> inp, ArrayView<int> RT, ArrayView<int> PT, ArrayView<int> outp)
        {
            RunSt s = st[i];
            ulong o0 = (ulong)inp[i * InW], o1 = (ulong)inp[i * InW + 1]; int n = (int)inp[i * InW + 2]; ulong to = (ulong)inp[i * InW + 3];
            int b = i * OutW;
            for (int k = 0; k < 8; k++) outp[b + k] = k < n ? (int)Interop.FloatAsInt(PassBot.BuyScore(ref s, PassBot.OfferAt(o0, o1, k), RT, PT)) : 0;
            outp[b + 8] = PassBot.ChooseOrSkip(ref s, o0, o1, n, RT, PT, 0, default(UltraCtx));
            outp[b + 9] = PassBot.ChooseByBuyScore(ref s, o0, o1, n, RT, PT);
            outp[b + 10] = PassBot.ChooseLowestBuyScore(ref s, o0, o1, n, RT, PT);
            outp[b + 11] = TermBot.ChooseReward(ref s, to, 3, RT, 0, default(UltraCtx));
            outp[b + 12] = TermBot.PruneTarget(ref s, RT);
        }

        public static int Run(int cases)
        {
            RunRef.InitReal(Path.Combine(Program.Work, "botverify.log"));
            var gm = GameManager.Instance;
            var ar = RunRef.MakeRunner(0, 1, Path.Combine(RunRef.DataRoot, "out_botverify"));
            ar.Begin(); ar.StopAllCoroutines();   // 学習の読み込みと BOT の旗 (Begin) だけ使う
            UnityEngine.Debug.unityLogger.logEnabled = false;
            MetaProgression.MetaProgressManager.Instance?.ResetAll();
            MetaAllocationPresets.ApplyLoadout(ar.rankMarginWorkerSpec, "gpu_ref");
            LearnedPriorityProvider.SwitchToChallengeScore(ar.botLearningBandOverride >= 0 ? ar.botLearningBandOverride : 0);
            TermBotTables.Check(ar); PassBotTables.Check();
            RunTables.Build(); PassBotTables.Build();
            var RT = RunTables.RT; var PT = PassBotTables.PT;
            var t = typeof(AutoRunner); const BindingFlags P = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, PS = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            var chooseTerm = t.GetMethod("ChooseTerminalReward", P, null, new[] { typeof(IReadOnlyList<string>), typeof(bool) }, null);
            var prune = t.GetMethod("PruneTarget", PS);
            var byBuy = typeof(BotHooks).GetMethod("ChooseByBuyScore", PS); var lowest = typeof(BotHooks).GetMethod("ChooseLowestBuyScore", PS);
            var passives = new List<string>(); var terms = new List<string>();
            for (int id = 1; id <= RT[RTI.N_Items]; id++) if (RT[RT[RTI.O_Items] + id * RTI.ItemStride + RTI.IF_Cat] == 0) passives.Add(RunTables.NameByItemId[id]);
            foreach (var td in CombatSystem.TerminalCards.All) if (td != null && !td.upgraded && RunTables.TermIdByName.ContainsKey(td.id)) terms.Add(td.id);
            var states = new RunSt[cases]; var inp = new long[cases * InW]; var exp = new int[cases * OutW];
            var rng = new Random(12345);
            gm.StartNewRun();
            var run = gm.Run;
            var baseDeck = new List<string>(run.terminalDeck);
            var sw = Stopwatch.StartNew();
            for (int c = 0; c < cases; c++)
            {
                run.ownedPassiveItems.Clear(); run.cursedOfferIds.Clear();
                if (!string.IsNullOrEmpty(run.equippedWeaponId)) run.ownedPassiveItems.Add(run.equippedWeaponId);
                int np = rng.Next(0, 30);
                for (int k = 0; k < np; k++) { var id = passives[rng.Next(passives.Count)]; if (!run.ownedPassiveItems.Contains(id)) run.ownedPassiveItems.Add(id); }
                run.terminalDeck.Clear(); run.terminalDeck.AddRange(baseDeck);
                int nt = rng.Next(0, 12);
                for (int k = 0; k < nt; k++) run.terminalDeck.Add(rng.Next(3) == 0 ? baseDeck[rng.Next(baseDeck.Count)] : terms[rng.Next(terms.Count)]);
                int n = rng.Next(1, 6);
                var offers = new List<string>(); ulong o0 = 0, o1 = 0;
                for (int k = 0; k < n; k++)
                {
                    string id = rng.Next(4) == 0 && run.ownedPassiveItems.Count > 0 ? run.ownedPassiveItems[rng.Next(run.ownedPassiveItems.Count)] : passives[rng.Next(passives.Count)];
                    offers.Add(id); if (rng.Next(5) == 0) run.cursedOfferIds.Add(id);
                    ulong v = (ulong)RunTables.ItemIdByName[id]; if (k < 4) o0 |= v << (k * 16); else o1 |= v << ((k - 4) * 16);
                }
                var tOff = new List<string>(); ulong to = 0;
                for (int k = 0; k < 3; k++) { var tid = terms[rng.Next(terms.Count)]; tOff.Add(tid); to |= (ulong)RunTables.TermIdByName[tid] << (k * 8); }
                states[c] = RunRefHarness.Capture(gm);
                inp[c * InW] = (long)o0; inp[c * InW + 1] = (long)o1; inp[c * InW + 2] = n; inp[c * InW + 3] = (long)to;
                int b = c * OutW;
                for (int k = 0; k < n; k++) exp[b + k] = BitConverter.SingleToInt32Bits(LearnedPriorityProvider.BuyScore(offers[k]));
                exp[b + 8] = BotHooks.ChooseOrSkip(offers);
                exp[b + 9] = (int)byBuy.Invoke(null, new object[] { offers });
                exp[b + 10] = (int)lowest.Invoke(null, new object[] { offers });
                exp[b + 11] = (int)chooseTerm.Invoke(ar, new object[] { tOff, false });
                exp[b + 12] = (int)prune.Invoke(null, new object[] { run });
            }
            double cpu = sw.Elapsed.TotalSeconds;
            using var ctx = Gpu.NewContext();
            using var dev = ctx.GetPreferredDevice(false).CreateAccelerator(ctx);
            using var dS = dev.Allocate1D(states); using var dI = dev.Allocate1D(inp); using var dRT = dev.Allocate1D(RT); using var dPT = dev.Allocate1D(PT);
            using var dO = dev.Allocate1D<int>(cases * OutW);
            var k1 = dev.LoadAutoGroupedStreamKernel<Index1D, ArrayView<RunSt>, ArrayView<long>, ArrayView<int>, ArrayView<int>, ArrayView<int>>(Kernel);
            k1(cases, dS.View, dI.View, dRT.View, dPT.View, dO.View); dev.Synchronize();
            var got = dO.GetAsArray1D();
            string[] names = { "BuyScore", "BuyScore", "BuyScore", "BuyScore", "BuyScore", "BuyScore", "BuyScore", "BuyScore", "ChooseOrSkip", "ChooseByBuyScore", "ChooseLowestBuyScore", "ChooseTerminalReward", "PruneTarget" };
            var bad = new int[13]; string first = null; int skips = 0, rejects = 0, prunes = 0;
            for (int c = 0; c < cases; c++)
            {
                if (exp[c * OutW + 8] < 0) skips++; if (exp[c * OutW + 11] < 0) rejects++; if (exp[c * OutW + 12] >= 0) prunes++;
                for (int k = 0; k < 13; k++)
                    if (exp[c * OutW + k] != got[c * OutW + k]) { bad[k]++; if (first == null) first = $"件 {c}: {names[k]}[{k}] 本物 {exp[c * OutW + k]} GPU {got[c * OutW + k]}"; }
            }
            int nb = 0; foreach (var x in bad) nb += x;
            string line = $"[bots] {cases} 件: 食い違い {nb} (" + string.Join(" ", Array.ConvertAll(new[] { 0, 8, 9, 10, 11, 12 }, k => $"{names[k]}={bad[k]}")) + $")・見送り {skips}・端子を受け取らない {rejects}・抜く {prunes}・本物 {cpu:F1} 秒";
            Console.WriteLine(line); if (first != null) Console.WriteLine("最初の食い違い: " + first);
            File.WriteAllText(Path.Combine(Program.Work, "out_bots.txt"), line + "\n" + (first ?? "") + "\n", new System.Text.UTF8Encoding(false));
            return nb == 0 ? 0 : 1;
        }
    }
}
