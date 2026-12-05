// [F-run] 1 ラン通しを GPU で回し、 本物の記録 (--run-ref・--full なし) と行の列で比べる。
//   --run-gpu <記録,記録,…> [ラン数の上限] [--budget N]   記録のラン番号を GPU で回して比べる (out_run_<名>.txt)
//   --run-diff <ラン番号> [行]                              そのランだけ本物を --full で取り直し (子のプロセス)、 最初に食い違った行 (または指定の行) の RunSt を比べる
// 戦闘の外のカーネル (Drv.KernelMain・ランごとに局面が戦闘になるまで Step を進める) と戦闘のカーネル (CombatBridge.KernelRunBasic/Term) をホストの輪で交互に起動する。
// RunSt はデバイスに置いたまま・ホストへ戻すのは各ランの状態 (Stat) だけ。 1 回の起動は Step の数 (budget) で刻む (目安 0.1 秒・--launch の考え)。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using AutoTest;
using GameLoop;
using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.CPU;
using MapSystem;
using MapSystem.FreeMove;

namespace GpuSim
{
    public static partial class RunDriver
    {
        static readonly int[] Depths = { 0, 1, 3, 5, 6, 7 };
        const int MaxRows = 2048;

        sealed class Tabs
        {
            public AutoRunner ar;
            public int[] DT; public float[] NF;
            public Dictionary<string, int> EnemyT;   // 戦闘の表の敵の id → 番号
        }

        // [まとめ 9] BOT の種類 (--bot super | ultra | ultra-sample)・重み (--weights)・軌跡 (--gtrj-out)
        public static int UMode; public static string UWeights, GtrjOut; public static int UWver;
        public static void ParseBot(string[] args)
        {
            int bi = Array.IndexOf(args, "--bot");
            string b = bi >= 0 ? args[bi + 1] : "super";
            UMode = b == "super" ? 0 : b == "ultra" ? 1 : b == "ultra-sample" ? 2 : b == "ultra-wire-sample" ? 3 : b == "ultra-nav-sample" ? 4 : throw new Exception("--bot は super / ultra / ultra-sample / ultra-wire-sample / ultra-nav-sample: " + b);
            int wi = Array.IndexOf(args, "--weights"); UWeights = wi >= 0 ? args[wi + 1] : DefaultWeights;
            int gi = Array.IndexOf(args, "--gtrj-out"); GtrjOut = gi >= 0 ? args[gi + 1] : null;
            int vi = Array.IndexOf(args, "--weights-ver"); UWver = vi >= 0 ? int.Parse(args[vi + 1]) : 0;
            if (UMode != 0) UltraTables.LoadWeights(UWeights, UWver);
        }
        /// <summary>本番の Ultra の重み (UltraMacroPolicy が読む Resources の写し・build_main と本体の Assets\Resources と同じ)。</summary>
        public const string DefaultWeights = @"C:\Users\kumod\My project\Captures\rl\gpu\work\merge8\w\rl_macro_ultra_max.bytes";
        public static string BotName => UMode == 0 ? "Super" : UMode == 1 ? "Ultra (最良の手)" : UMode == 2 ? "Ultra (確率で引く)" : UMode == 3 ? "Ultra (配線・確率で引く)" : "Ultra (航行・確率で引く)";

        static Tabs Setup(string log)
        {
            RunRef.InitReal(Path.Combine(Program.Work, log));
            var ar = RunRef.MakeRunner(0, 1, Path.Combine(RunRef.DataRoot, "out_rungpu"));
            ar.Begin(); ar.StopAllCoroutines();
            UnityEngine.Debug.unityLogger.logEnabled = false;
            TermBotTables.Check(ar); PassBotTables.Check(); ShopBotTables.Check(ar);
            MetaProgression.MetaProgressManager.Instance?.ResetAll();
            MetaAllocationPresets.ApplyLoadout(ar.rankMarginWorkerSpec, "gpu_ref");
            TileVerify.ApplyMapHooks(ar);
            RunTables.Build(); EventTables.Build(); PassBotTables.Build(); PostTables.Build(); ShopBotTables.Build(ar); EventRoomTables.Build(ar); TileTables.Build(ar);
            UltraTables.Build();   // [まとめ 9]
            // 戦闘の表 (SimTables.T/K・つなぎの B): SimTables.Build は武器・秘宝の無いランを読むので、 整備盤ありの素のランを始めてから作り、 ラン指定を外す
            var gm = GameManager.Instance;
            gm.StartNewRun(new RunSpec { id = "gpu_run", weapon = null, noStarterItems = true, noMetaBuffs = false, noRewards = true });
            for (int i = 0; i < 2; i++) Headless.Engine.Tick();
            CmbVerify.BuildTables();
            RunSpec.End();
            RunTables.Build();   // 素のランの間に作り直した RunTables を戻す (EventOnlyItemFilter などがラン指定を読む・賽の棚が空になった)
            {   // 戦闘名の危険度 (航行の層の表 NE): 本物は RunOne の頭で学習の帯の置き場へ読み直す (AutoRunner.Step.cs:219-223)
                var tr = typeof(AutoRunner).GetProperty("TierLearningRoot", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(ar) as string
                         ?? typeof(AutoRunner).GetField("TierLearningRoot", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(ar) as string;
                string before = EncounterDangerStats.RequestedRoot;
                if (tr != null) { string dr = Path.GetFullPath(tr); if (!string.Equals(before, dr, StringComparison.OrdinalIgnoreCase)) EncounterDangerStats.Reload(dr); }
                Console.WriteLine($"[run] 戦闘名の危険度: {before} → {EncounterDangerStats.RequestedRoot} (帯の置き場 {tr ?? "?"})");
            }
            var tb = new Tabs { ar = ar, NF = NavVerify.BuildNF(ar) };
            tb.EnemyT = new Dictionary<string, int>(); for (int i = 0; i < SimTables.EnemyIds.Length; i++) tb.EnemyT[SimTables.EnemyIds[i]] = i;
            tb.DT = BuildDT(ar, tb.EnemyT);
            return tb;
        }

        static int FB(float f) => BitConverter.SingleToInt32Bits(f);

        static int[] BuildDT(AutoRunner ar, Dictionary<string, int> enemyT)
        {
            var d = new int[DTI.N];
            for (int k = 0; k <= 8; k++)
            {
                var m = FloorModifierDatabase.Get(k);
                if (m == null) continue;
                d[DTI.FM + k * 4] = m.defeatDamageReduction; d[DTI.FM + k * 4 + 1] = m.perTurnSelfDamage; d[DTI.FM + k * 4 + 2] = m.enemyPerTurnHeal; d[DTI.FM + k * 4 + 3] = FB(m.critRatePctBonus);
            }
            for (int t = 0; t < 512; t++) d[DTI.Stage + t] = CombatSystem.Escalation.StageOf(t);
            int P(InstabilitySource s) => Instability.PointsOf(s);
            d[DTI.PtsB] = P(InstabilitySource.Battle); d[DTI.PtsE] = P(InstabilitySource.Elite); d[DTI.PtsP] = P(InstabilitySource.Pursuer);
            d[DTI.PtsEsc] = P(InstabilitySource.Escalation); d[DTI.PtsEvTurn] = P(InstabilitySource.EventTurns);
            for (int n = 1; n <= 12; n++)
            {
                if (Instability.PointsOf(InstabilitySource.Escalation, n) != n * d[DTI.PtsEsc]) throw new Exception("[F-run] エスカレーションの点が回数に比例しない");
                if (Instability.PointsOf(InstabilitySource.EventTurns, n) != n * d[DTI.PtsEvTurn]) throw new Exception("[F-run] イベントのターンの点が回数に比例しない");
            }
            string toil = EventSystem.TimedEffects.BattleBoonRule.ToilName;
            d[DTI.ToilIdx] = RunTables.DebuffIdByName.TryGetValue(toil, out int ti) ? ti : -1;
            d[DTI.ToilDown] = EventSystem.TimedEffects.BattleBoonRule.ToilCountsDown(GameHooks.ToilMode) ? 1 : 0;
            for (int l = 0; l < 32; l++) d[DTI.ToilRewardless + l] = ToilNavRule.RewardlessLeft(true, l, GameHooks.ToilMode);
            d[DTI.Vane] = RunTables.ItemIdByName[ItemIds.MacroVane];
            d[DTI.LureCons] = RunTables.ConsIdByName.TryGetValue(ItemIds.Lure, out int lc) ? lc : -1;
            d[DTI.HealMulBits] = FB(MetaProgression.MetaDebuffApplicator.GetHealMultiplier());
            d[DTI.DangerFloorBits] = FB(AutoRunner.DangerFloor); d[DTI.DangerCeilBits] = FB(AutoRunner.DangerCeil); d[DTI.SafetyBits] = FB(AutoRunner.SafetyFights);
            d[DTI.Hidden5] = enemyT.TryGetValue(BossIds.Layer5Hidden, out int h5) ? h5 + 1 : 0;
            d[DTI.Rapier] = RunTables.ItemIdByName[ItemIds.ChevalierRapier];
            d[DTI.NoPrune] = ar.navFearMacro == -1f ? 1 : 0;
            d[DTI.MapLowBits] = FB(EventSystem.EventWeights.MapLowFraction);
            EventSystem.TimedEffects.TimedEffectRegistry.Get("");   // 登録を済ませる
            foreach (var kv in RunTables.BuffIdByName) if (kv.Value < 16 && EventSystem.TimedEffects.TimedEffectRegistry.Get(kv.Key)?.Trigger == EventSystem.TimedEffects.TimedEffectTrigger.CombatStart) d[DTI.TimedStart + kv.Value] = 1;
            foreach (var kv in RunTables.DebuffIdByName) if (kv.Value < 16 && EventSystem.TimedEffects.TimedEffectRegistry.Get(kv.Key)?.Trigger == EventSystem.TimedEffects.TimedEffectTrigger.CombatStart) d[DTI.TimedStart + 16 + kv.Value] = 1;
            foreach (var kv in RunTables.BuffIdByName)   // 戦闘で消える時限バフの消える回 (TimedEffectManager.OnCombatStart / OnCombatEnd の順)
            {
                if (kv.Value >= 16) continue;
                var tg = EventSystem.TimedEffects.TimedEffectRegistry.Get(kv.Key)?.Trigger;
                d[DTI.TimedTrig + kv.Value] = tg == EventSystem.TimedEffects.TimedEffectTrigger.CombatStart ? 1 : tg == EventSystem.TimedEffects.TimedEffectTrigger.CombatEnd ? 2
                    : tg == EventSystem.TimedEffects.TimedEffectTrigger.OnRoll ? 3 : tg == EventSystem.TimedEffects.TimedEffectTrigger.OnTurnEnd ? 4 : 0;
            }
            d[DTI.StarIdx] = RunTables.BuffIdByName.TryGetValue(CxTables.Ids[3].id, out int kStar) ? kStar : -1;
            d[DTI.GazeIdx] = RunTables.BuffIdByName.TryGetValue(CxTables.Ids[4].id, out int kGaze) ? kGaze : -1;
            {
                var silver = GameLoop.Consumables.TacticPool(ItemSystem.ItemRarity.SILVER);
                if (silver.Count > 8) throw new Exception("〈行商人の見本箱〉の候補が 8 を超える");
                d[DTI.SampleN] = silver.Count;
                for (int k = 0; k < silver.Count; k++) d[DTI.SamplePool + k] = RunTables.ConsIdByName.TryGetValue(silver[k].id, out int sc) ? sc : throw new Exception("〈行商人の見本箱〉の候補が消耗品の表に無い: " + silver[k].id);
            }
            d[DTI.AshRevisit] = GameLoop.AshBaseEvent.AshKingBeatenEver() ? 1 : 0;
            d[DTI.ClockDie] = RunTables.DieIdByName.TryGetValue(DieIds.Clock, out int clockDieId) ? clockDieId : -1;
            for (int k = 0; k <= 8; k++) d[DTI.NodeDepthIdx + k] = Array.IndexOf(Depths, k);
            for (int k = 0; k <= 8; k++) { var m = FloorModifierDatabase.Get(k); d[DTI.FMDice + k] = m != null ? m.diceMaxBonus : 0; }
            for (int c = 0; c < 32; c++) d[DTI.HealRatio + c] = FB(c < RunTables.NameByConsId.Length ? Consumables.HealRatio(RunTables.NameByConsId[c]) : 0f);
            for (int k = 0; k < EventRoomTables.EnemyNames.Count && k < 256; k++) d[DTI.EvEnemy + k] = enemyT.TryGetValue(EventRoomTables.EnemyNames[k], out int ei) ? ei + 1 : 0;
            for (int k = 0; k < RunTables.NameByTermId.Length && k < 256; k++) { var nm = RunTables.NameByTermId[k]; var cd = nm != null ? CombatSystem.TerminalCards.All.Find(x => x.id == nm) : null; d[DTI.TermBasic + k] = cd == null || cd.basic ? 1 : 0; }
            for (int k = 0; k < SimTables.EnemyIds.Length && k < 256; k++)
            {
                string id = SimTables.EnemyIds[k]; var e = CombatSystem.EnemyDatabase.Get(id);
                int f = 0;
                if (BossIds.IsBoss(id)) f |= DTI.EF_Boss;
                if (id == BossIds.Layer6Ash) f |= DTI.EF_Ash;
                if (id == BossIds.Layer5Hidden) f |= DTI.EF_Hidden5;
                if (id.StartsWith(BossIds.Layer7Prefix)) f |= DTI.EF_Layer7;
                if (e != null && e.elite) f |= DTI.EF_Elite;
                d[DTI.EnemyFlags + k] = f;
            }
            if (SimTables.EnemyIds.Length > 256 || EventRoomTables.EnemyNames.Count > 256 || RunTables.NameByTermId.Length > 256 || RunTables.NameByConsId.Length > 32) throw new Exception("[F-run] DT の枠が足りない");
            return d;
        }

        sealed class Wallet : IFreeMapWallet
        {
            public int Provision { get; set; } = 10;
            public int Hp { get; set; } = 100;
            public void SpendProvision(int amount) { Provision = Math.Max(0, Provision - amount); }
            public bool PayHp(int amount) { Hp = Math.Max(0, Hp - amount); return Hp <= 0; }
        }

        /// <summary>ラン r (枠 ri) の 6 層の地図・航行の層の表・点の敵・使い魔の敵 (TileVerify.BuildLayouts と同じ作り)。</summary>
        // ── 地図を別のプロセスで並べて作る ──
        //   BuildRun は本物のゲームのコード (MapGenerator・GameRng は全体で 1 つの状態) を使うので、 同じプロセスの中では並べられない。
        //   同じ実行ファイルを --build-maps で P 本起動し、 ランを続きの塊に分けて作らせ、 ファイルで受け取る。 1 万ランで 19 秒・10 万ランで 156 秒かかっていた所。
        //   GPUSIM_MAP_PROCS: 本数 (1 = 今まで通り同じプロセスで)。 既定は 2,000 ラン以上で min(12, 論理コア / 2)。
        static int PerMl => Depths.Length * MLI.Stride; static int PerNe => Depths.Length * Nav.E_Stride; static int PerNec => Depths.Length * 50 * 3;
        static int sMapSeq;
        sealed class MapBatch { public int[] idx, ml, ne, nec, fam; public int mp; }
        static System.Threading.Tasks.Task<MapBatch> sNextMaps;
        static int[] sNextPrefetchIdx;
        public static bool ServePrefetch;
        public static void WaitPrefetch() { if (sNextMaps != null) { try { sNextMaps.GetAwaiter().GetResult(); } catch { } sNextMaps = null; } sNextPrefetchIdx = null; }

        sealed class SeedMapEntry { public int seed; public int[] ml, ne, nec, fam; public LinkedListNode<SeedMapEntry> node; }
        static readonly Dictionary<int, SeedMapEntry> sMapCache = new Dictionary<int, SeedMapEntry>();
        static readonly LinkedList<SeedMapEntry> sMapLru = new LinkedList<SeedMapEntry>();
        const int MaxMapCache = 30000;

        static int BuildMaps(int[] runIdx, int[] ml, int[] ne, int[] nec, int[] fam, Tabs tb, bool forceExternal = false)
        {
            int n = runIdx.Length;
            bool useCache = Serve && (ObsFor == null || ObsFor.Count == 0) && Environment.GetEnvironmentVariable("GPUSIM_NO_MAP_CACHE") != "1";
            var hitEntries = useCache ? new SeedMapEntry[n] : null;
            var seen = new Dictionary<int, int>(n);
            var uList = new List<int>(n);
            var mapOf = new int[n];
            if (useCache)
            {
                lock (sMapCache)
                {
                    for (int i = 0; i < n; i++)
                    {
                        int seed = runIdx[i];
                        if (sMapCache.TryGetValue(seed, out var ent))
                        {
                            sMapLru.Remove(ent.node);
                            sMapLru.AddLast(ent.node);
                            hitEntries[i] = ent;
                            mapOf[i] = -1;
                            continue;
                        }
                        if (!seen.TryGetValue(seed, out int ui)) { ui = uList.Count; seen[seed] = ui; uList.Add(seed); }
                        mapOf[i] = ui;
                    }
                }
                if (uList.Count == 0)
                {
                    System.Threading.Tasks.Parallel.For(0, n, i =>
                    {
                        var ent = hitEntries[i];
                        Array.Copy(ent.ml, 0, ml, i * PerMl, PerMl);
                        Array.Copy(ent.ne, 0, ne, i * PerNe, PerNe);
                        Array.Copy(ent.nec, 0, nec, i * PerNec, PerNec);
                        Array.Copy(ent.fam, 0, fam, i * Drv.FamW, Drv.FamW);
                    });
                    return 0;
                }
            }
            else
            {
                for (int i = 0; i < n; i++)
                {
                    int seed = runIdx[i];
                    if (!seen.TryGetValue(seed, out int ui)) { ui = uList.Count; seen[seed] = ui; uList.Add(seed); }
                    mapOf[i] = ui;
                }
                if (uList.Count == n) return BuildMapsCore(runIdx, ml, ne, nec, fam, tb, forceExternal);
            }
            int u = uList.Count;
            var uml = new int[u * PerMl]; var une = new int[u * PerNe]; var unec = new int[u * PerNec]; var ufam = new int[u * Drv.FamW];
            int procsUsed = BuildMapsCore(uList.ToArray(), uml, une, unec, ufam, tb, forceExternal);
            if (useCache)
            {
                lock (sMapCache)
                {
                    for (int ui = 0; ui < u; ui++)
                    {
                        int seed = uList[ui];
                        if (sMapCache.TryGetValue(seed, out var ex))
                        {
                            sMapLru.Remove(ex.node);
                            sMapLru.AddLast(ex.node);
                            continue;
                        }
                        while (sMapCache.Count >= MaxMapCache && sMapLru.First != null)
                        {
                            var old = sMapLru.First.Value;
                            sMapLru.RemoveFirst();
                            sMapCache.Remove(old.seed);
                        }
                        var ent = new SeedMapEntry { seed = seed, ml = new int[PerMl], ne = new int[PerNe], nec = new int[PerNec], fam = new int[Drv.FamW] };
                        Array.Copy(uml, ui * PerMl, ent.ml, 0, PerMl);
                        Array.Copy(une, ui * PerNe, ent.ne, 0, PerNe);
                        Array.Copy(unec, ui * PerNec, ent.nec, 0, PerNec);
                        Array.Copy(ufam, ui * Drv.FamW, ent.fam, 0, Drv.FamW);
                        ent.node = sMapLru.AddLast(ent);
                        sMapCache[seed] = ent;
                    }
                }
            }
            System.Threading.Tasks.Parallel.For(0, n, i =>
            {
                int ui = mapOf[i];
                if (ui < 0)
                {
                    var ent = hitEntries[i];
                    Array.Copy(ent.ml, 0, ml, i * PerMl, PerMl);
                    Array.Copy(ent.ne, 0, ne, i * PerNe, PerNe);
                    Array.Copy(ent.nec, 0, nec, i * PerNec, PerNec);
                    Array.Copy(ent.fam, 0, fam, i * Drv.FamW, Drv.FamW);
                }
                else
                {
                    Array.Copy(uml, ui * PerMl, ml, i * PerMl, PerMl);
                    Array.Copy(une, ui * PerNe, ne, i * PerNe, PerNe);
                    Array.Copy(unec, ui * PerNec, nec, i * PerNec, PerNec);
                    Array.Copy(ufam, ui * Drv.FamW, fam, i * Drv.FamW, Drv.FamW);
                }
            });
            return procsUsed;
        }

        static int BuildMapsCore(int[] runIdx, int[] ml, int[] ne, int[] nec, int[] fam, Tabs tb, bool forceExternal = false)
        {
            int n = runIdx.Length;
            int P = int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_MAP_PROCS"), out int pp) && pp > 0 ? pp : n >= 2000 ? Math.Min(12, Math.Max(1, Environment.ProcessorCount / 2)) : 1;
            P = Math.Min(P, Math.Max(1, n / 200));
            if (forceExternal && P < 1) P = 1;
            if (!forceExternal && P <= 1) { for (int ri = 0; ri < n; ri++) BuildRun(ri, runIdx[ri], ml, ne, nec, fam, tb.EnemyT); return 1; }
            string dir = Path.Combine(Program.Work, "maps_tmp"); Directory.CreateDirectory(dir);
            int seq = System.Threading.Interlocked.Increment(ref sMapSeq);
            string tag = $"{Environment.ProcessId}_{seq}_{DateTime.Now.Ticks}";
            var procs = new List<(System.Diagnostics.Process p, int lo, int cnt, string outp)>();
            var errs = new Dictionary<int, System.Text.StringBuilder>();
            var botArgs = new List<string> { "--bot", "super" };   // 地図の生成は BOT の重みに一切依存しないため super で起動して重み読み込みを省く
            for (int k = 0; k < P; k++)
            {
                int lo = (int)((long)n * k / P), hi = (int)((long)n * (k + 1) / P);
                string sp = Path.Combine(dir, $"{tag}_{k}.seeds"), op = Path.Combine(dir, $"{tag}_{k}.maps");
                using (var bw = new BinaryWriter(File.Create(sp))) { bw.Write(hi - lo); for (int i = lo; i < hi; i++) bw.Write(runIdx[i]); }
                var psi = new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                psi.ArgumentList.Add("--build-maps"); psi.ArgumentList.Add(sp); psi.ArgumentList.Add(op);
                string wk = Path.Combine(dir, $"{tag}_{k}_work"); Directory.CreateDirectory(wk);
                psi.Environment["GPUSIM_WORK"] = wk;   // 表の書き出し (tables.txt ほか) がぶつからないよう、 プロセスごとに作業の置き場を分ける
                foreach (var a in botArgs) psi.ArgumentList.Add(a);
                var p = System.Diagnostics.Process.Start(psi);
                var eb = new System.Text.StringBuilder(); errs[p.Id] = eb;
                p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (eb) { if (eb.Length < 4000) eb.AppendLine(e.Data); } };
                p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (eb) { if (eb.Length < 4000) eb.AppendLine(e.Data); } };
                p.BeginOutputReadLine(); p.BeginErrorReadLine();
                procs.Add((p, lo, hi - lo, op));
            }
            foreach (var (p, lo, cnt, op) in procs)
            {
                bool exited = p.WaitForExit(120_000);
                if (!exited)
                {
                    try { p.Kill(true); } catch { }
                    try { p.WaitForExit(5_000); } catch { }
                }
                else
                {
                    p.WaitForExit();
                }
                if (!exited || p.ExitCode != 0 || !File.Exists(op))
                {
                    if (!exited && !forceExternal)
                    {
                        Console.Error.WriteLine($"[warn] --build-maps worker timed out (lo={lo}, cnt={cnt}); building slice in-process");
                        for (int i = lo; i < lo + cnt; i++) BuildRun(i, runIdx[i], ml, ne, nec, fam, tb.EnemyT);
                        try { if (File.Exists(op)) File.Delete(op); File.Delete(Path.ChangeExtension(op, ".seeds")); Directory.Delete(Path.Combine(dir, Path.GetFileNameWithoutExtension(op) + "_work"), true); } catch { }
                        continue;
                    }
                    string tail; lock (errs[p.Id]) tail = errs[p.Id].ToString();
                    var lines = tail.Split('\n').Where(l => l.Contains("Exception") || l.Contains("   at ")).Take(12);
                    throw new Exception($"地図のプロセスが失敗 (timedOut={!exited}・終了コード {(exited ? p.ExitCode : -1)}・{op})\n" + string.Join("\n", lines));
                }
                using (var br = new BinaryReader(File.OpenRead(op)))
                {
                    if (br.ReadInt32() != cnt) throw new Exception("地図のファイルのラン数が合わない: " + op);
                    void Rd(int[] dst, int per) { var b = br.ReadBytes(cnt * per * 4); Buffer.BlockCopy(b, 0, dst, lo * per * 4, b.Length); }
                    Rd(ml, PerMl); Rd(ne, PerNe); Rd(nec, PerNec); Rd(fam, Drv.FamW);
                }
                File.Delete(op); File.Delete(Path.ChangeExtension(op, ".seeds"));
                try { Directory.Delete(Path.Combine(dir, Path.GetFileNameWithoutExtension(op) + "_work"), true); } catch { }
            }
            return P;
        }

        /// <summary>--build-maps &lt;シードのファイル&gt; &lt;出力&gt;: 地図だけ作って書く (BuildMaps が起動する)。</summary>
        public static int BuildMapsWorker(string seedsPath, string outPath)
        {
            SimTables.MapWorker = true;
            int[] idx; using (var br = new BinaryReader(File.OpenRead(seedsPath))) { int c = br.ReadInt32(); idx = new int[c]; for (int i = 0; i < c; i++) idx[i] = br.ReadInt32(); }
            var tb = Setup(Path.GetFileNameWithoutExtension(outPath) + ".log");
            int n = idx.Length;
            var ml = new int[n * PerMl]; var ne = new int[n * PerNe]; var nec = new int[n * PerNec]; var fam = new int[n * Drv.FamW];
            for (int ri = 0; ri < n; ri++) BuildRun(ri, idx[ri], ml, ne, nec, fam, tb.EnemyT);
            string tmp = outPath + ".tmp";
            using (var bw = new BinaryWriter(File.Create(tmp)))
            {
                bw.Write(n);
                foreach (var a in new[] { ml, ne, nec, fam }) { var b = new byte[a.Length * 4]; Buffer.BlockCopy(a, 0, b, 0, b.Length); bw.Write(b); }
            }
            File.Move(tmp, outPath, true);
            try { File.Delete(Path.Combine(Program.Work, Path.GetFileNameWithoutExtension(outPath) + ".log")); } catch { }
            return 0;
        }

        static void BuildRun(int ri, int runIndex, int[] ml, int[] ne, int[] nec, int[] fam, Dictionary<string, int> enemyT)
        {
            GameRng.BeginRun(runIndex);
            int Te(string id) => string.IsNullOrEmpty(id) ? 0 : enemyT.TryGetValue(id, out int k) ? k + 1 : 1 << 20;   // 表に無い敵は大きな番号 (つなぎが S_Enemy で止める)
            for (int di = 0; di < Depths.Length; di++)
            {
                int d = Depths[di], slot = ri * Depths.Length + di;
                var map = MapGenerator.Generate(d);
                if (!map.IsFreeMap) throw new Exception("航行の層でない: " + d);
                bool withFoe = FloorPlan.HasWanderer(d);
                var sim = new FreeMapSim(map.layout, new Wallet(), withFoe, withFoe ? FoeProfile.ForFloor(d) : null, null, FreeMapPerks.None);
                sim.ConfigureTerritory(!GameHooks.PursuerLeavesTerritory, GameHooks.TerritoryTreasure != TerritoryTreasureKind.None, GameHooks.TerritoryKeepBypass);
                sim.ConfigureStorm(GameHooks.StormClock);
                foreach (var n in map.GetAllNodes())
                {
                    if (n.type == TileType.Mystery || n.resolvedType != null) throw new Exception("[F-run] ？マスがある (移していない)");
                    if (n.isFalseMerchant) throw new Exception("[F-run] 偽の商人がある (移していない)");
                }
                MapLayoutBuilder.PackInto(ml, slot, map, sim);
                NavVerify.BuildNe(ne, slot, map, sim, d);
                for (int j = 0; j < map.layout.Count && j < 50; j++)
                {
                    var n = map.GetNodeByIndex(j);
                    long o = ((long)slot * 50 + j) * 3;
                    var ty = n.EffectiveType;
                    if (ty != TileType.Battle && ty != TileType.EliteBattle && ty != TileType.Boss) { nec[o + 2] = FB(1f); continue; }
                    string a = n.encounterEnemyA;
                    if (ty == TileType.Boss && string.IsNullOrEmpty(a)) a = FloorManager.BossIdForFloor(d, FloorManager.NodeRngIndex(d, n));
                    int e1 = Te(a), e2 = 0; float mul = 1f;
                    if (ty != TileType.Boss && !string.IsNullOrEmpty(n.encounterEnemyB))
                    {
                        var ea = CombatSystem.EnemyDatabase.Get(a); var eb = CombatSystem.EnemyDatabase.Get(n.encounterEnemyB);
                        e2 = Te(n.encounterEnemyB);
                        if (ea != null && eb != null && eb.maxHP > ea.maxHP) { int t = e1; e1 = e2; e2 = t; }
                        mul = EncounterPresets.Get(n.encounterId)?.RewardMultiplier ?? 2f;
                    }
                    nec[o] = e1; nec[o + 1] = e2; nec[o + 2] = FB(mul);
                }
            }
            for (int di = 0; di < Depths.Length; di++)
                for (int k = 0; k < Drv.FamPerFloor; k++)
                {
                    int d = Depths[di];
                    var e = FloorManager.PickEnemyForNode(d, d * 4096 + 3072 + k + 1, elite: false);
                    fam[ri * Drv.FamW + di * Drv.FamPerFloor + k] = e != null && enemyT.TryGetValue(e.id, out int q) ? q + 1 : 0;
                }
            for (int di = 0; di < Depths.Length; di++)
            {   // 追跡者 (BuildPursuerEnemy): 写しの元 = PickEnemyForNode(深さ, 深さ×4096+2048+回数×8, 精鋭)・性質は層の FoeProfile
                int d = Depths[di];
                if (!FloorPlan.HasWanderer(d)) continue;
                var prof = FoeProfile.ForFloor(d); int p1 = Array.IndexOf(CmbVerify.PursuerProfiles, prof.id) + 1;
                fam[ri * Drv.FamW + Drv.FamPProf + di] = p1;
                if (p1 <= 0) continue;
                for (int k = 0; k < Drv.PursPerFloor; k++)
                {
                    int idx = d * 4096 + 2048 + (k + 1) * 8;   // _pursuerFightCount は BuildPursuerEnemy の前に足す (k+1 回目)
                    var tpl = FloorManager.PickEnemyForNode(d, idx, elite: true);
                    if (tpl == null) continue;
                    string key = CmbVerify.PursuerKey(tpl.id, p1);
                    int po = ri * Drv.FamW + Drv.FamPurs + (di * Drv.PursPerFloor + k) * 2;
                    fam[po] = Te(key);
                    if (prof.id == "hound") fam[po + 1] = enemyT.ContainsKey(key + ":2") ? Te(key + ":2") : 0;
                    else if (prof.id == "summoner") { var c = FloorManager.PickEnemyForNode(d, idx + 1, elite: false); fam[po + 1] = c != null ? Te(c.id) : 0; }
                }
            }
            {   // 深さ 8 (Null Point) のボス: 本物は EnterFloor の GenerateFloor(8) → MoveToNode(bossNodeId) → StartBossTile (焼き付けた敵)
                // shortcut: 本番の記録では深さ 7 のボスの後に裂け目 (RiftChoice) で終わり、 深さ 8 には入らない。 作れなければ 0 (入ったら敵が無くて止まる)
                try
                {
                    var map8 = MapGenerator.Generate(8);
                    var bn = map8.GetNode(map8.bossNodeId);
                    FloorManager.EnsureEncounter(8, bn);
                    string bid = bn != null && !string.IsNullOrEmpty(bn.encounterEnemyA) ? bn.encounterEnemyA : FloorManager.BossIdForFloor(8, FloorManager.NodeRngIndex(8, bn));
                    fam[ri * Drv.FamW + Drv.FamBoss8] = Te(bid);
                }
                catch (Exception) { fam[ri * Drv.FamW + Drv.FamBoss8] = 0; }
                fam[ri * Drv.FamW + Drv.FamObs] = ObsFor.TryGetValue(runIndex, out int ob) ? ob : ObsEvOf(false, false);   // 〈さびれた観測所〉の版
            }
        }

        static Dictionary<int, int> ObsFor = new Dictionary<int, int>();
        /// <summary>BeginEventEncounter の観測所の版: 初めて / 再訪 / 写しを持つ再訪 (0x10000 = 上乗せあり)。 番号 + 1。</summary>
        static int ObsEvOf(bool revisit, bool copy)
        {
            bool withCopy = revisit && copy;
            string nm = !revisit ? GameManager.ObservatoryEventName : withCopy ? GameManager.ObservatoryRevisitCopyEventName : GameManager.ObservatoryRevisitEventName;
            var d = EventSystem.EventDatabase.GetByName(nm)
                ?? (withCopy ? EventSystem.EventDatabase.GetByName(GameManager.ObservatoryRevisitEventName) : null)
                ?? (revisit ? EventSystem.EventDatabase.GetByName(GameManager.ObservatoryEventName) : null);
            return d != null && EventTables.EvIdxById.TryGetValue(d.id, out int k) ? (k + 1) | (withCopy ? 0x10000 : 0) : 0;
        }

        public sealed class GpuRun { public int index; public int[] rows, rowx; public RunSt end; public RunSt snap; public int udec, uflags; public int[] uport; }

        /// <summary>ラン番号の並びを GPU で回す。 snapAt[i] = 行の番号 (その行を書いた直後の RunSt を返す・-1 = 要らない)。</summary>
        static List<GpuRun> RunGpu(Tabs tb, int[] runIdx, int[] snapAt, int budget0, System.Text.StringBuilder log, out double gpuSec, out double compileSec, List<RunRef.Run> oracle = null, int[] br = null, bool capture = false, RunSt[] initRuns = null, int[] initFT = null, int[] snapAtOut = null, int[] snapFTOut = null)
        {
            int n = runIdx.Length;
            var sw = Stopwatch.StartNew();
            int[] ml = null, ne = null, nec = null, fam = null;
            int mp = 0; bool fromPrefetch = false;
            if (sNextMaps != null)
            {
                var pm = sNextMaps.GetAwaiter().GetResult();
                sNextMaps = null;
                if (pm != null && pm.idx.AsSpan().SequenceEqual(runIdx))
                {
                    ml = pm.ml; ne = pm.ne; nec = pm.nec; fam = pm.fam; mp = pm.mp; fromPrefetch = true;
                }
            }
            if (!fromPrefetch)
            {
                ml = new int[n * Depths.Length * MLI.Stride]; ne = new int[n * Depths.Length * Nav.E_Stride];
                nec = new int[n * Depths.Length * 50 * 3]; fam = new int[n * Drv.FamW];
                mp = BuildMaps(runIdx, ml, ne, nec, fam, tb);
            }
            log.AppendLine($"[run] 地図 {n * Depths.Length} 層・{sw.Elapsed.TotalSeconds:F1} 秒" + (fromPrefetch ? " (裏の先読み完了)" : mp > 1 ? $" (別のプロセス {mp} 本で並べて)" : ""));
            if (mp > 1 && Environment.GetEnvironmentVariable("GPUSIM_MAP_CHECK") == "1")
            {   // 確かめ: 同じプロセスの中で 1 本ずつ作った物とバイト単位で同じか
                var ml2 = new int[ml.Length]; var ne2 = new int[ne.Length]; var nec2 = new int[nec.Length]; var fam2 = new int[fam.Length];
                for (int ri = 0; ri < n; ri++) BuildRun(ri, runIdx[ri], ml2, ne2, nec2, fam2, tb.EnemyT);
                // O_EncA / O_EncB は突き合わせの道具 (TileVerify) だけが読む欄で、 敵の名前に出た順の番号 (プロセスごとに違う)。 カーネルは nec を読むので比べない
                foreach (var a in new[] { ml, ml2 })
                    for (int s = 0; s < n * Depths.Length; s++) Array.Clear(a, s * MLI.Stride + MLI.O_EncA, MLI.Stride - MLI.O_EncA);
                bool same = ml.AsSpan().SequenceEqual(ml2) && ne.AsSpan().SequenceEqual(ne2) && nec.AsSpan().SequenceEqual(nec2) && fam.AsSpan().SequenceEqual(fam2);
                log.AppendLine($"[run] 地図の確かめ: 並べて作った物と 1 本で作った物が {(same ? "全部同じ" : "違う")}");
                if (!same)
                {
                    foreach (var (nm, a, b, per) in new[] { ("ml", ml, ml2, PerMl), ("ne", ne, ne2, PerNe), ("nec", nec, nec2, PerNec), ("fam", fam, fam2, Drv.FamW) })
                    {
                        var bad = Enumerable.Range(0, n).Where(r => !a.AsSpan(r * per, per).SequenceEqual(b.AsSpan(r * per, per))).ToList();
                        int firstOff = bad.Count > 0 ? Enumerable.Range(0, per).First(k => a[bad[0] * per + k] != b[bad[0] * per + k]) : -1;
                        log.AppendLine($"  {nm}: 違うラン {bad.Count}/{n}・最初 {(bad.Count > 0 ? bad[0] : -1)} (欄 {firstOff})・例 " + string.Join(",", bad.Take(12)));
                    }
                    Console.Write(log);
                }
                if (!same) throw new Exception("並べて作った地図が 1 本で作った物と違う (GPUSIM_MAP_PROCS=1 で回す)");
            }

            bool useCpu = Environment.GetEnvironmentVariable("GPUSIM_RUN_CPU") == "1";
            // [常駐] Serve の時はコンテキスト・アクセラレーター・カーネルを 1 回目の呼び出しの後も持ち続ける (2 回目からカーネルの読み込みが要らない)
            Context ctx; Accelerator acc;
            if (Serve && sAcc != null) { ctx = sCtx; acc = sAcc; }
            else
            {
                ctx = useCpu ? Context.Create(b => b.CPU(new ILGPU.Runtime.CPU.CPUDevice(32, 1, 2)).IOOperations()) : Gpu.NewContext();   // 戦闘のカーネルは 32 糸のワープ
                if (useCpu) acc = ctx.CreateCPUAccelerator(0);
                else { Device devc = null; foreach (var d in ctx) if (d.AcceleratorType == AcceleratorType.Cuda) devc = d; acc = devc.CreateAccelerator(ctx); }
                if (Serve) { sCtx = ctx; sAcc = acc; }
            }
            using var _ctxD = Serve ? null : ctx;
            using var _acc = Serve ? null : acc;
            var swc = Stopwatch.StartNew();
            // 1 回の起動の上限 (GPUSIM_CMB_MAX_MS): Windows の WDDM (2 秒 TDR) ではカーネル自身が時計を見て 0.35 秒で区切るため、 戦闘数の上限 Chunk は n のまま一括で流せる。 Linux/Blackwell (maxNs==0) は退避コード自体を持たない QL 版を使う
            int maxMs = int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_CMB_MAX_MS"), out int mms) && mms >= 0 ? mms : (!useCpu && OperatingSystem.IsWindows() ? 350 : 0);
            ulong maxNs = (ulong)maxMs * 1_000_000UL;
            int kSlotB = maxNs == 0 ? 21 : 1, kSlotT = maxNs == 0 ? 22 : 2;
            Action<ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<RunSt>, ArrayView<int>, ArrayView<int>, ArrayView<int>, int, int, ArrayView<St>, ArrayView<int>, ArrayView<int>, ulong> fnB = maxNs == 0 ? CombatBridge.KernelRunBasicQL : CombatBridge.KernelRunBasicQ;
            Action<ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<RunSt>, ArrayView<int>, ArrayView<int>, ArrayView<int>, int, int, ArrayView<St>, ArrayView<int>, ArrayView<int>, ulong, WireCtx> fnT = maxNs == 0 ? CombatBridge.KernelRunTermQL : CombatBridge.KernelRunTermQ;
            // [cubin キャッシュ + 並列 ptxas/cuLink] ワープ単位の重いカーネル (kB・kT・航行・uwarp 4 部屋) は先に決定論順で PTX を出し、
            //   未キャッシュ分だけ並列コンパイルして .cubin を永続化してから 1 命令スタブ差し替えで読み込む (2 重 JIT をゼロ化)。
            bool navOld = Environment.GetEnvironmentVariable("GPUSIM_NAV_OLD") == "1";
            bool uw = UMode != 0 && Environment.GetEnvironmentVariable("GPUSIM_UWARP_OFF") != "1";
            var cudaAcc0 = !useCpu ? acc as ILGPU.Runtime.Cuda.CudaAccelerator : null;
            var cubinSpecs = new Dictionary<int, Gpu.PreparedCubinKernel>();
            int cubinHits = 0, cubinTotal = 0;
            var swLoad = Stopwatch.StartNew();
            bool loadLog = Environment.GetEnvironmentVariable("GPUSIM_LOAD_LOG") == "1";
            if (cudaAcc0 != null)
            {
                int navRegs = int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_NAV_REG"), out int nvr) ? nvr : 0;
                var reqs = new List<(int sl, MethodInfo mi, int maxRegs)>(8);
                void ReqCubin(int sl, MethodInfo mi, int maxRegs) { if (!(Serve && sK[sl] != null)) reqs.Add((sl, mi, maxRegs)); }
                if (oracle == null)
                {
                    ReqCubin(kSlotB, fnB.Method, CmbRegs);
                    ReqCubin(kSlotT, fnT.Method, CmbRegs);
                }
                if (!navOld)
                    ReqCubin(15, ((Action<ArrayView<RunSt>, DrvTabs, ArrayView<int>, int, ArrayView<int>, ulong, NavUltraCtx>)NavWarp.KernelRunNavQ).Method, navRegs);
                if (uw)
                {
                    ReqCubin(16, ((Action<ArrayView<RunSt>, DrvTabs, ArrayView<int>, int>)Drv.KernelTileWQ).Method, UwarpRegs);
                    ReqCubin(17, ((Action<ArrayView<RunSt>, DrvTabs, ArrayView<int>, int>)Drv.KernelEvWQ).Method, UwarpRegs);
                    ReqCubin(18, ((Action<ArrayView<RunSt>, DrvTabs, ArrayView<int>, int>)DrvShopQ.KernelShopWQ).Method, UwarpRegs);
                    ReqCubin(19, ((Action<ArrayView<RunSt>, DrvTabs, ArrayView<int>, int>)Drv.KernelPostWQ).Method, UwarpRegs);
                }
                var prepArr = Gpu.PrepareExplicitKernelsParallel(cudaAcc0, reqs.Select(r => (r.mi, r.maxRegs)).ToList());
                for (int q = 0; q < reqs.Count; q++)
                {
                    var sp = prepArr[q];
                    cubinSpecs[reqs[q].sl] = sp;
                    cubinTotal++;
                    if (sp.CacheHit) cubinHits++;
                }
                if (loadLog) { Console.WriteLine($"[load] cubin prepare {cubinTotal} (hit {cubinHits}/{cubinTotal}) {swLoad.Elapsed.TotalSeconds:F1}s"); Console.Out.Flush(); }
                Gpu.PrecompileCubinsParallel(cudaAcc0, prepArr);
                if (loadLog) { Console.WriteLine($"[load] cubin compile done {swLoad.Elapsed.TotalSeconds:F1}s"); Console.Out.Flush(); }
            }
            T KeepP<T>(int sl, Func<T> mk) where T : class => Keep(sl, mk);
            var kGather = oracle == null ? KeepP(0, () => acc.LoadAutoGroupedStreamKernel<Index1D, ArrayView<RunSt>, ArrayView<int>, ArrayView<int>, ArrayView<int>, int>(Drv.KernelGather)) : null;
            var kB = oracle == null ? KeepP(kSlotB, () => cubinSpecs.TryGetValue(kSlotB, out var sp)
                ? Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<RunSt>, ArrayView<int>, ArrayView<int>, ArrayView<int>, int, int, ArrayView<St>, ArrayView<int>, ArrayView<int>, ulong>>(cudaAcc0, sp)
                : CmbRegLimit(acc.LoadKernel<ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<RunSt>, ArrayView<int>, ArrayView<int>, ArrayView<int>, int, int, ArrayView<St>, ArrayView<int>, ArrayView<int>, ulong>(fnB), useCpu)) : null;
            if (loadLog) Console.WriteLine($"[load] kB done {swLoad.Elapsed.TotalSeconds:F1}s");
            var kT = oracle == null ? KeepP(kSlotT, () => cubinSpecs.TryGetValue(kSlotT, out var sp)
                ? Gpu.LoadPreparedExplicitKernel<Action<AcceleratorStream, KernelConfig, ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<RunSt>, ArrayView<int>, ArrayView<int>, ArrayView<int>, int, int, ArrayView<St>, ArrayView<int>, ArrayView<int>, ulong, WireCtx>>(cudaAcc0, sp)
                : CmbRegLimit(acc.LoadKernel<ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<RunSt>, ArrayView<int>, ArrayView<int>, ArrayView<int>, int, int, ArrayView<St>, ArrayView<int>, ArrayView<int>, ulong, WireCtx>(fnT), useCpu)) : null;
            if (loadLog) Console.WriteLine($"[load] kT done {swLoad.Elapsed.TotalSeconds:F1}s");
            using var dispScope = Serve ? null : new DispScope();
            MemoryBuffer1D<T, Stride1D.Dense> BConst<T>(int bslot, T[] src) where T : unmanaged
            {
                if (Serve)
                {
                    if (sBufs[bslot] is MemoryBuffer1D<T, Stride1D.Dense> have && have.Length == src.Length) return have;
                    sBufs[bslot]?.Dispose();
                    var nb = acc.Allocate1D(src); sBufs[bslot] = nb; return nb;
                }
                var b = acc.Allocate1D(src); dispScope.Add(b); return b;
            }
            MemoryBuffer1D<T, Stride1D.Dense> BCopy<T>(int bslot, T[] src) where T : unmanaged
            {
                if (Serve)
                {
                    if (sBufs[bslot] is MemoryBuffer1D<T, Stride1D.Dense> have && have.Length == src.Length) { have.CopyFromCPU(src); return have; }
                    sBufs[bslot]?.Dispose();
                    var nb = acc.Allocate1D(src); sBufs[bslot] = nb; return nb;
                }
                var b = acc.Allocate1D(src); dispScope.Add(b); return b;
            }
            MemoryBuffer1D<T, Stride1D.Dense> BWork<T>(int bslot, long len, bool zero = false) where T : unmanaged
            {
                if (len < 1) len = 1;
                if (Serve)
                {
                    if (!(sBufs[bslot] is MemoryBuffer1D<T, Stride1D.Dense> have) || have.Length != len)
                    {
                        sBufs[bslot]?.Dispose();
                        have = acc.Allocate1D<T>(len); sBufs[bslot] = have;
                    }
                    if (zero) have.MemSetToZero();
                    return have;
                }
                var b = acc.Allocate1D<T>(len); dispScope.Add(b);
                if (zero) b.MemSetToZero();
                return b;
            }
            var dRT = BConst(0, RunTables.RT); var dRK = BConst(1, RunTables.RKTable); var dPT = BConst(2, PassBotTables.PT); var dTT = BConst(3, TileTables.TT);
            var dML = BCopy(4, ml); var dNE = BCopy(5, ne); var dNF = BConst(6, tb.NF);
            bool shopTr = Environment.GetEnvironmentVariable("GPUSIM_SHOPTRACE_GPU") == "1";
            if (shopTr) ShopBotTables.ST[SBI.H_Trace] = 1;   // 調べる時だけ: GPU の店の手順を出す
            var dET = BConst(7, EventTables.EvTbl); var dEV = BConst(8, EventRoomTables.EV); var dST = shopTr ? BCopy(9, ShopBotTables.ST) : BConst(9, ShopBotTables.ST); var dPC = BConst(10, PostTables.PC);
            var dDT = BConst(11, tb.DT); var dNEC = BCopy(12, nec); var dFAM = BCopy(13, fam);
            // [裏の先読み] 今のバッチの地図を GPU へ載せ終えたら、 GPU が回っている裏で次バッチの地図を外部プロセスで先読みする
            if (Serve && ServePrefetch && sNextMaps == null && sNextPrefetchIdx != null && Environment.GetEnvironmentVariable("GPUSIM_NO_PREFETCH") != "1")
            {
                var pIdx = sNextPrefetchIdx; sNextPrefetchIdx = null;
                var pTb = tb;
                sNextMaps = System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        int pn = pIdx.Length;
                        var pml = new int[pn * Depths.Length * MLI.Stride]; var pne = new int[pn * Depths.Length * Nav.E_Stride];
                        var pnec = new int[pn * Depths.Length * 50 * 3]; var pfam = new int[pn * Drv.FamW];
                        int pmp = BuildMaps(pIdx, pml, pne, pnec, pfam, pTb, forceExternal: true);
                        return new MapBatch { idx = pIdx, ml = pml, ne = pne, nec = pnec, fam = pfam, mp = pmp };
                    }
                    catch { return null; }
                });
            }
            var dFT = initFT != null ? BCopy(14, initFT) : BWork<int>(14, (long)n * 36, true);
            // 行の記録 (1 ラン 2,048 行 × 6 語 = 49 KB): 学習 (--serve) では持たない (GPUSIM_NO_ROWS=1/0 で決める)。 結果 (ヴェスカ・深さ 6) は行を書く所の印 (drv.sawRift・sawD6) から読む
            bool noRows = Environment.GetEnvironmentVariable("GPUSIM_NO_ROWS") is string nrv && nrv.Length > 0 ? nrv == "1" : RowsOffDefault && oracle == null;
            var dRows = BWork<int>(15, noRows ? 1 : (long)n * MaxRows * Drv.RowW);
            var dStat = BWork<int>(16, n, true);
            var dIdx = BCopy(17, runIdx); var dSnapAt = BCopy(18, snapAt); var dSnap = BWork<RunSt>(19, n);
            var dWS = BWork<int>(20, navOld ? (long)n * Nav.WSN : 1); var dWD = BWork<double>(21, navOld ? (long)n * Nav.WDN : 1); var dWB = BWork<byte>(22, (long)n * Nav.WBN);
            var dRuns = initRuns != null ? BCopy(23, initRuns) : BWork<RunSt>(23, n, true);
            var dSnapFT = BWork<int>(61, snapFTOut != null ? (long)n * 36 : 1);
            var dRowX = BWork<int>(24, n <= 64 ? (long)n * MaxRows * 4 : 1);
            var dT = BConst(25, SimTables.T); var dK = BConst(26, SimTables.K); var dB = BConst(27, CmbVerify.B);
            int Chunk = Math.Min(n, int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_RUN_CHUNK"), out int chv) && chv > 0 ? chv : n);
            var dCI = BWork<int>(28, Chunk); var dCI2 = BWork<int>(29, maxNs > 0 ? Chunk : 1);
            var dCO = BWork<int>(30, (long)Chunk * CombatBridge.OutW); var dTr = BWork<int>(31, 1);
            var dCS = BWork<St>(32, maxNs > 0 ? n : 1); var dCA = BWork<int>(33, maxNs > 0 ? (long)n * CombatBridge.CaW : 1, true);
            var dQ = BWork<int>(34, (long)n * Drv.QBuckets); var dQCnt = BWork<int>(35, Drv.QBuckets); var dQHead = BWork<int>(36, 2);
            ArrayView<int> QView(int b) => dQ.View.SubView((long)b * n, n);
            bool navTime = Environment.GetEnvironmentVariable("GPUSIM_NAV_TIME") == "1" && !useCpu;   // [計測] 航行の 1 歩の長さ
            var dNT = BWork<int>(37, navTime ? n : 1);
            var tabs = new DrvTabs
            {
                RT = dRT.View, PT = dPT.View, TT = dTT.View, ML = dML.View, NE = dNE.View, WS = dWS.View, ET = dET.View, EV = dEV.View, ST = dST.View, PC = dPC.View,
                DT = dDT.View, NEC = dNEC.View, FAM = dFAM.View, FT = dFT.View, Rows = dRows.View, Stat = dStat.View, RunIdx = dIdx.View, SnapAt = dSnapAt.View, SnapFT = dSnapFT.View, Snap = dSnap.View, RowX = dRowX.View,
                RK = dRK.View, NF = dNF.View, WD = dWD.View, WB = dWB.View, master = 0UL, maxRows = MaxRows, NT = dNT.View,
            };
            // [まとめ 9] Ultra の置き場 (Super の時は 1 要素ずつ・読まない)
            bool ul = UMode != 0; int un = ul ? n : 1;
            bool wireSample = UMode == 3;
            bool navSample = UMode == 4;
            int macroMode = (wireSample || navSample) ? 1 : UMode;
            int wireMode = ul && UltraTables.WireLoaded ? (wireSample ? 2 : 1) : 0;
            int navMode = ul && UltraTables.NavLoaded ? (navSample ? 2 : 1) : 0;
            // [詰めた軌跡] 学習の軌跡 (--gtrj-out) は既定で詰めて書く (GTRJ v2・1 本の置き場から判断ごとに払い出す・64-bit 対応で大バッチもそのまま通る)。 GPUSIM_GTRJ_V1=1 で前の形
            bool compact = ul && GtrjOut != null && !capture && Environment.GetEnvironmentVariable("GPUSIM_GTRJ_V1") != "1";
            int maxDec = ul && !wireSample && !navSample && (capture || (GtrjOut != null && !compact)) ? UltraGpu.MaxDecsPerRun : 0; long dn = maxDec > 0 ? (long)n * maxDec : 1;
            int defTrjKb = wireSample ? 512 : 128;
            long plWords = compact ? (long)n * 256L * (int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_TRJ_KB"), out int tkb) && tkb > 0 ? tkb : defTrjKb) : 1L;
            var dPL = BWork<int>(38, plWords, compact); var dPLN = BWork<ulong>(39, 1, true);
            var dUW = BCopy(40, ul ? UltraTables.Weights : new float[1]); var dUT = ul ? BConst(41, UltraTables.UT) : BWork<int>(41, 1);
            var dUF = BWork<float>(42, (long)un * UltraGpu.FStride); var dU16 = BWork<ushort>(43, (long)un * UltraGpu.UStride);
            var dUS = BWork<int>(44, (long)un * UltraGpu.SStride, true); var dUI = BWork<int>(45, (long)un * UltraGpu.MaxCands);
            var dUPr = BWork<double>(46, (long)un * UltraGpu.MaxCands); var dUPrng = BWork<CompatPrng>(47, un);
            var dTF = BWork<float>(48, dn * UltraGpu.TFStride); var dTU = BWork<ushort>(49, dn * UltraGpu.UStride); var dTI = BWork<int>(50, dn * UltraGpu.TIStride);
            var dBR = br != null ? BCopy(51, br) : BWork<int>(51, 1);
            var dCmbQ = BWork<int>(52, Chunk); var dWorldIdx = BWork<int>(53, n);
            var dCmbHeadB = BWork<int>(54, 2); var dCmbHeadT = BWork<int>(55, 2);
            var dWW = BCopy(56, wireMode != 0 ? UltraTables.WireWeights : new float[1]);
            var dWS2 = BWork<int>(57, wireSample ? (long)un * UltraGpu.SStride : 1, true);
            var dNW = BCopy(58, navMode != 0 ? UltraTables.NavWeights : new float[1]);
            var dNS2 = BWork<int>(59, navMode != 0 ? (long)un * UltraGpu.SStride : 1, true);
            bool attOn = ul && UltraTables.AttLoaded;
            var dAW = BCopy(60, attOn ? UltraTables.AttWeights : new float[1]);
            var wctx = new WireCtx
            {
                W = dWW.View, UT = dUT.View, DT = dDT.View, RunIdx = dIdx.View, BR = dBR.View,
                PL = dPL.View, PC = dPLN.View, S = dWS2.View,
                plCap = compact && wireSample ? plWords : 0L,
                mode = wireMode, scope = UltraTables.WireScope, wver = UWver
            };
            AcceleratorStream streamCmb = null;
            if (!useCpu && oracle == null && acc is ILGPU.Runtime.Cuda.CudaAccelerator cudaAcc)
            {
                if (Serve) { sStreamCmb ??= cudaAcc.CreateStream(ILGPU.Runtime.Cuda.StreamFlags.CU_STREAM_NON_BLOCKING); streamCmb = sStreamCmb; }
                else { streamCmb = cudaAcc.CreateStream(ILGPU.Runtime.Cuda.StreamFlags.CU_STREAM_NON_BLOCKING); dispScope.Add(streamCmb); }
            }
            PageLockedArray1D<int> pinQCnt, pinQH;
            if (Serve)
            {
                sPinQCnt ??= acc.AllocatePageLocked1D<int>(Drv.QBuckets);
                sPinQH ??= acc.AllocatePageLocked1D<int>(2);
                pinQCnt = sPinQCnt; pinQH = sPinQH;
            }
            else
            {
                pinQCnt = acc.AllocatePageLocked1D<int>(Drv.QBuckets); dispScope.Add(pinQCnt);
                pinQH = acc.AllocatePageLocked1D<int>(2); dispScope.Add(pinQH);
            }
            tabs.U = new UltraCtx { PL = dPL.View, PC = dPLN.View, plCap = compact && !wireSample && !navSample ? plWords : 0L, BR = dBR.View, W = dUW.View, AW = dAW.View, UT = dUT.View, F = dUF.View, U16 = dU16.View, S = dUS.View, I = dUI.View, Pr = dUPr.View, Prng = dUPrng.View, TF = dTF.View, TU = dTU.View, TI = dTI.View,
                                    RunIdx = dIdx.View, mode = macroMode, wver = UWver, maxDec = maxDec,
                                    attLoaded = attOn ? 1 : 0, attFlags = attOn ? UltraTables.AttFlags : 0,
                                    netRep = int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_UNET_REP"), out int nrep) && nrep >= 1 ? nrep : 1 };
            var nuctx = new NavUltraCtx
            {
                NW = dNW.View, F = dUF.View, U16 = dU16.View, Pr = dUPr.View,
                UT = dUT.View, NS = dNS2.View, RunIdx = dIdx.View, BR = dBR.View,
                PL = dPL.View, PC = dPLN.View, plCap = compact && navSample ? plWords : 0L,
                mode = navMode, scope = UltraTables.NavScope, wver = UWver
            };
            log.AppendLine($"[run] BOT {BotName}" + (ul ? $"・重み {UWeights}・軌跡 {(maxDec > 0 ? GtrjOut : "なし")}" : ""));
            // 読み込み (カーネルごと・1 回目の起動で ILGPU の変換と PTX の JIT・Serve の 2 回目からは試しの起動も省く)
            bool needWarm = !(Serve && sWarmed && sWarmedUw == uw);
            var ct = new List<string>();
            var swk = Stopwatch.StartNew();
            var qDummy = dQ.View.SubView(0, 1);
            var kGlue = KeepP(3, () => acc.LoadAutoGroupedStreamKernel<Index1D, ArrayView<RunSt>, DrvTabs, int>(Drv.KernelGlue));
            var kGlueQ = KeepP(4, () => acc.LoadAutoGroupedStreamKernel<Index1D, ArrayView<RunSt>, DrvTabs, ArrayView<int>, int, int>(Drv.KernelGlueQ));
            var kBucket = KeepP(5, () => acc.LoadAutoGroupedStreamKernel<Index1D, ArrayView<int>, ArrayView<int>, ArrayView<int>, int>(Drv.KernelBucket));
            var kKeepStat = KeepP(6, () => acc.LoadAutoGroupedStreamKernel<Index1D, ArrayView<int>, ArrayView<int>, int, ArrayView<int>, ArrayView<int>, int>(Drv.KernelKeepStat));
            var kBucketSub = KeepP(23, () => acc.LoadAutoGroupedStreamKernel<Index1D, ArrayView<int>, int, ArrayView<int>, ArrayView<int>, ArrayView<int>, int>(Drv.KernelBucketSub));
            var kCopyQ = KeepP(24, () => acc.LoadAutoGroupedStreamKernel<Index1D, ArrayView<int>, ArrayView<int>, int>(Drv.KernelCopyQ));
            if (needWarm)
            {
                kGlue(1, dRuns.View.SubView(0, 1), tabs, 0);
                kGlueQ(1, dRuns.View.SubView(0, 1), tabs, qDummy, 0, 0);
                kBucket(1, dStat.View, dQ.View, dQCnt.View, 0);
                kBucketSub(1, qDummy, 0, dStat.View, dQ.View, dQCnt.View, 0);
                kCopyQ(1, qDummy, qDummy, 0);
                kKeepStat(1, qDummy, dStat.View, 0, qDummy, dQHead.View, 0);
                acc.Synchronize(); ct.Add($"つなぎ {swk.Elapsed.TotalSeconds:F0}"); swk.Restart();
            }
            int slot = 7;
            Action<int, ArrayView<int>> LoadQ(Action<Index1D, ArrayView<RunSt>, DrvTabs, ArrayView<int>, int> f, string nm)
            {
                var k = KeepP(slot++, () => acc.LoadAutoGroupedStreamKernel<Index1D, ArrayView<RunSt>, DrvTabs, ArrayView<int>, int>(f));
                if (needWarm) { k(1, dRuns.View.SubView(0, 1), tabs, qDummy, 0); acc.Synchronize(); ct.Add($"{nm} {swk.Elapsed.TotalSeconds:F0}"); swk.Restart(); }
                return (cnt, qv) => k(cnt, dRuns.View, tabs, qv, cnt);
            }
            // [まとめ 8] 航行は 1 ラン = 1 ワープ (NavWarp.KernelRunNavQ・常駐ワープがキューから引き抜く)。 GPUSIM_NAV_OLD=1 で前の 1 ラン 1 本
            Action<int, ArrayView<int>> kNavQ; Delegate navLauncher = null; int capNav = useCpu ? n : (Serve && sWarmed && sCapNav > 0 ? sCapNav : acc.NumMultiprocessors * 16);
            bool inOverlap = false; int navOverlapCap = capNav;
            if (navOld) kNavQ = LoadQ(Drv.KernelNavQ, "航行");
            else
            {
                var kw = KeepP(15, () => cubinSpecs.TryGetValue(15, out var sp)
                    ? Gpu.LoadPreparedStreamKernel<ArrayView<RunSt>, DrvTabs, ArrayView<int>, int, ArrayView<int>, ulong, NavUltraCtx>(cudaAcc0, sp)
                    : acc.LoadStreamKernel<ArrayView<RunSt>, DrvTabs, ArrayView<int>, int, ArrayView<int>, ulong, NavUltraCtx>(NavWarp.KernelRunNavQ));
                if (needWarm)
                {
                    kw(new KernelConfig(1, 32), dRuns.View.SubView(0, 1), tabs, qDummy, 0, dQHead.View, 0UL, nuctx); acc.Synchronize(); ct.Add($"航行 {swk.Elapsed.TotalSeconds:F0}");
                    if (loadLog) { Console.WriteLine($"[load] NavQ warm done {swLoad.Elapsed.TotalSeconds:F1}s"); Console.Out.Flush(); }
                    swk.Restart();
                    if (!useCpu) { var kin = Gpu.KernelInfo(kw, 32); if (kin.blocksPerSm > 0) capNav = kin.blocksPerSm * acc.NumMultiprocessors; }
                    if (Serve) sCapNav = capNav;
                }
                kNavQ = (cnt, qv) =>
                {
                    dQHead.View.MemSetToZero(acc.DefaultStream);
                    int cap = inOverlap ? navOverlapCap : capNav;
                    int blocks = useCpu ? cnt : Math.Min(cnt, Math.Max(1, cap));
                    kw(new KernelConfig(blocks, 32), dRuns.View, tabs, qv, cnt, dQHead.View, maxNs, nuctx);
                };
                navLauncher = kw;
            }
            // [uwarp] Ultra の時は、 判断を呼ぶ部屋のカーネル (小部屋・イベント・店・戦闘の後) を 1 ラン = 1 ワープで起動する (網の行を 32 本で分ける)。
            int wslot = 16;
            Action<int, ArrayView<int>> LoadWQ(Action<ArrayView<RunSt>, DrvTabs, ArrayView<int>, int> f, string nm)
            {
                int curSlot = wslot++;
                var kw = KeepP(curSlot, () =>
                {
                    if (cubinSpecs.TryGetValue(curSlot, out var sp))
                        return Gpu.LoadPreparedStreamKernel<ArrayView<RunSt>, DrvTabs, ArrayView<int>, int>(cudaAcc0, sp);
                    var k0 = acc.LoadStreamKernel<ArrayView<RunSt>, DrvTabs, ArrayView<int>, int>(f);
                    if (!useCpu && UwarpRegs > 0) Gpu.LimitRegisters(k0, UwarpRegs);
                    return k0;
                });
                if (needWarm)
                {
                    kw(new KernelConfig(1, 32), dRuns.View.SubView(0, 1), tabs, qDummy, 0); acc.Synchronize(); ct.Add($"{nm} {swk.Elapsed.TotalSeconds:F0}");
                    if (loadLog) { Console.WriteLine($"[load] {nm} warm done {swLoad.Elapsed.TotalSeconds:F1}s"); Console.Out.Flush(); }
                    swk.Restart();
                }
                return (cnt, qv) => kw(new KernelConfig(cnt, 32), dRuns.View, tabs, qv, cnt);
            }
            var kTileQ = uw ? LoadWQ(Drv.KernelTileWQ, "小部屋 (ワープ)") : LoadQ(Drv.KernelTileQ, "小部屋");
            var kEvQ = uw ? LoadWQ(Drv.KernelEvWQ, "イベント (ワープ)") : LoadQ(Drv.KernelEvQ, "イベント");
            var kShopQ = uw ? LoadWQ(DrvShopQ.KernelShopWQ, "店 (ワープ)") : LoadQ(DrvShopQ.KernelShopQ, "店");
            var kPostQ = uw ? LoadWQ(Drv.KernelPostWQ, "戦闘の後 (ワープ)") : LoadQ(Drv.KernelPostQ, "戦闘の後");
            compileSec = swc.Elapsed.TotalSeconds;
            string cubinInfo = cubinTotal > 0 ? $" (cubin hit {cubinHits}/{cubinTotal})" : "";
            log.AppendLine($"[run] カーネルの読み込み {compileSec:F1} 秒 (" + (ct.Count > 0 ? string.Join("・", ct) + " 秒" : "常駐再利用") + ")" + cubinInfo);
            Console.Write(log); Console.Out.Flush(); log.Clear();

            var swg = Stopwatch.StartNew();
            int budget = budget0; double worst = 0, cWorst = 0, cmbSec = 0; int launches = 0, cLaunches = 0, ovLaunches = 0; long combats = 0;
            bool prof = Environment.GetEnvironmentVariable("GPUSIM_RUN_PROF") == "1"; double nvLaunch = 0, nvSum = 0, nvMax = 0; long nvActive = 0; int nvLaunches = 0; var kt = new double[7]; double hostCmb = 0;
            bool cmbProf = Environment.GetEnvironmentVariable("GPUSIM_CMB_PROF") == "1" && oracle == null;
            bool cmbTime = Environment.GetEnvironmentVariable("GPUSIM_CMB_TIME") == "1" && oracle == null && !useCpu;
            double tmLaunch = 0, tmSumLat = 0, tmSumMax = 0, tmSumBot = 0, tmTailSec = 0; int tmTailN = 0, tmMinCnt = int.MaxValue, tmSms = acc.NumMultiprocessors;
            int capB = tmSms * 16, capT = tmSms * 16, tmSlots = 0;
            if (!useCpu && kB != null)
            {
                if (Serve && sWarmed && !cmbTime && sCapB > 0 && sCapT > 0) { capB = sCapB; capT = sCapT; tmSlots = capT; }
                else
                {
                    var kiB = Gpu.KernelInfo(kB, SuperWire.Lanes); if (kiB.blocksPerSm > 0) capB = kiB.blocksPerSm * tmSms;
                    var kiT = Gpu.KernelInfo(kT, SuperWire.Lanes); if (kiT.blocksPerSm > 0) capT = kiT.blocksPerSm * tmSms;
                    tmSlots = capT;
                    if (Serve) { sCapB = capB; sCapT = capT; }
                    if (cmbTime)
                    {
                        foreach (var (nm, ki) in new[] { ("基本", kiB), ("端子", kiT) })
                            log.AppendLine($"[cmbtime] 戦闘のカーネル ({nm}): レジスター {ki.regs}/本・共有メモリー {ki.shared} B/戦闘 (St {Interop.SizeOf<St>()} B)・局所メモリー {ki.local} B/本・SM あたり同時の戦闘 {ki.blocksPerSm} (= {ki.blocksPerSm} ワープ / 最大 48)");
                    }
                }
            }
            if (Serve) { sWarmed = true; sWarmedUw = uw; }
            int cmbWaveMin = int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_CMB_WAVE"), out int cwv) && cwv > 0 ? cwv : Math.Max(2048, capT * 4);
            bool allowOverlap = streamCmb != null && oracle == null && !cmbProf && !encStatSafe() && !prof && !cmbTime && !navTime && Environment.GetEnvironmentVariable("GPUSIM_NO_OVERLAP") != "1";
            bool encStatSafe() => Environment.GetEnvironmentVariable("GPUSIM_LOSS") == "1";
            int ovRsvCfg = int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_OVERLAP_RSV"), out int rsvv) && rsvv >= 0 ? rsvv : 2;
            int ovWSteps = int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_OVERLAP_WSTEPS"), out int wsv) && wsv >= 1 ? wsv : 2;
            var gSec = new double[128]; var gCnt = new long[128]; var gTurn = new long[128]; int[] keyA = null;
            bool encStat = Environment.GetEnvironmentVariable("GPUSIM_LOSS") == "1" && oracle == null; if (encStat) Enc.Clear();
            using var dKey = acc.Allocate1D<int>(cmbProf || encStat ? n * KeyW : 1);
            var kKey = cmbProf || encStat ? acc.LoadAutoGroupedStreamKernel<Index1D, ArrayView<RunSt>, ArrayView<int>>(KernelKey) : null;
            var qCnt = new int[Drv.QBuckets]; var qh = new int[2];
            void ReadQHead(MemoryBuffer1D<int, Stride1D.Dense> buf)
            {
                buf.View.CopyToPageLockedAsync(acc.DefaultStream, pinQH);
                acc.DefaultStream.Synchronize();
                qh[0] = pinQH[0]; qh[1] = pinQH[1];
            }

            void RunCombatGroup(ArrayView<int> qInit, int initCnt, bool term, int gid)
            {
                int targetStat = term ? Drv.StCmbT : Drv.StCmbB;
                int cap = useCpu ? initCnt : (term ? capT : capB);
                for (int f = 0; f < initCnt; f += Chunk)
                {
                    int cnt0 = Math.Min(Chunk, initCnt - f);
                    ArrayView<int> qCur = qInit.SubView(f, cnt0);
                    int rem = cnt0, ping = 0;
                    while (rem > 0)
                    {
                        var sc = Stopwatch.StartNew();
                        dQHead.View.MemSetToZero(acc.DefaultStream);
                        int blocks = useCpu ? rem : Math.Min(rem, Math.Max(1, cap));
                        if (term) kT(acc.DefaultStream, new KernelConfig(blocks, SuperWire.Lanes), dT.View, dK.View, dB.View, dRuns.View, qCur, dCO.View, dTr.View, rem, cmbTime ? -1 : 0, dCS.View, dCA.View, dQHead.View, maxNs, wctx);
                        else kB(acc.DefaultStream, new KernelConfig(blocks, SuperWire.Lanes), dT.View, dK.View, dB.View, dRuns.View, qCur, dCO.View, dTr.View, rem, cmbTime ? -1 : 0, dCS.View, dCA.View, dQHead.View, maxNs);
                        int popped = rem, paused = 0;
                        if (maxNs > 0)
                        {
                            ReadQHead(dQHead);
                            popped = Math.Min(qh[0], rem);
                            paused = qh[1];
                        }
                        if (popped > 0) kGather(popped, dRuns.View, qCur, dCO.View, dStat.View, popped);
                        acc.Synchronize(); cLaunches++; combats += popped - paused;
                        double tc = sc.Elapsed.TotalSeconds; cmbSec += tc; if (tc > cWorst) cWorst = tc;
                        if (cmbTime && popped > 0)
                        {
                            var co = new int[popped * CombatBridge.OutW]; dCO.View.SubView(0, popped * CombatBridge.OutW).CopyToCPU(co);
                            long sLat = 0, mx = 0, sb = 0;
                            for (int q = 0; q < popped; q++) { long l = co[q * CombatBridge.OutW + CombatBridge.OutTimeUs]; sLat += l; if (l > mx) mx = l; sb += co[q * CombatBridge.OutW + CombatBridge.OutBotUs]; }
                            tmLaunch += tc; tmSumLat += sLat / 1e6; tmSumMax += mx / 1e6; tmSumBot += sb / 1e6;
                            double ratio = tc > 0 ? mx / 1e6 / tc : 0; if (ratio > 0.8) { tmTailN++; tmTailSec += tc; }
                            if (popped < tmMinCnt) tmMinCnt = popped;
                        }
                        if (gid >= 0) gSec[gid] += tc;
                        if (popped >= rem && paused == 0) break;
                        var qNext = (ping & 1) == 0 ? dCI2.View : dCI.View;
                        ping++;
                        dQHead.View.MemSetToZero(acc.DefaultStream);
                        kKeepStat(rem, qCur, dStat.View, targetStat, qNext, dQHead.View, rem);
                        ReadQHead(dQHead);
                        rem = qh[0];
                        qCur = qNext.SubView(0, Math.Max(1, rem));
                    }
                    if (gid >= 0) gCnt[gid] += cnt0;
                }
            }

            // 初回のつなぎ: 全ランを StGlue → 最初の部屋 (AStart) へ進めてから圧縮ループに入る
            double kt0 = 0;
            var sl0 = Stopwatch.StartNew();
            void P(int k) { if (!prof) return; acc.Synchronize(); kt[k] += sl0.Elapsed.TotalSeconds - kt0; kt0 = sl0.Elapsed.TotalSeconds; }
            void ReadQCnt()
            {
                dQCnt.View.CopyToPageLockedAsync(acc.DefaultStream, pinQCnt);
                acc.DefaultStream.Synchronize();
                for (int b = 0; b < Drv.QBuckets; b++) qCnt[b] = pinQCnt[b];
            }
            void Bucket()
            {
                dQCnt.View.MemSetToZero(acc.DefaultStream);
                kBucket(n, dStat.View, dQ.View, dQCnt.View, n);
                ReadQCnt();
                P(0);
            }
            int worldSubN = 0;
            void BucketWorld()
            {
                dQCnt.View.MemSetToZero(acc.DefaultStream);
                kBucketSub(worldSubN, dWorldIdx.View, worldSubN, dStat.View, dQ.View, dQCnt.View, n);
                ReadQCnt();
            }
            void DrainRoom(int qb, int pk, int maxPass, Action<int, ArrayView<int>> fn, Action bucketFn)
            {
                for (int pass = 0; pass < maxPass && qCnt[qb] > 0; pass++)
                {
                    int c = qCnt[qb];
                    var qv = QView(qb);
                    fn(c, qv); P(pk);
                    kGlueQ(c, dRuns.View, tabs, qv, c, budget);
                    bucketFn();
                }
            }
            void RunWorldOnce(Action bucketFn)
            {
                if (qCnt[Drv.QGlue] > 0)
                {
                    int cg = qCnt[Drv.QGlue];
                    kGlueQ(cg, dRuns.View, tabs, QView(Drv.QGlue), cg, budget);
                    bucketFn();
                }
                // 戦闘の後 (BattleResult → Reward → MapNavigation の 2 段) を先に流し切ると、 直後の航行に全員が合流できる
                DrainRoom(Drv.QPost, 5, 2, kPostQ, bucketFn);
                if (qCnt[Drv.QNav] > 0)
                {
                    int cn = qCnt[Drv.QNav];
                    var qn = QView(Drv.QNav);
                    if (navTime)
                    {
                        dNT.MemSetToZero(); acc.Synchronize(); var sn = Stopwatch.StartNew();
                        kNavQ(cn, qn); acc.Synchronize(); double tn = sn.Elapsed.TotalSeconds;
                        var nt = dNT.GetAsArray1D(); long ns2 = 0, nmx = 0; int na = 0;
                        foreach (int v in nt) if (v > 0) { na++; ns2 += v - 1; if (v - 1 > nmx) nmx = v - 1; }
                        nvLaunch += tn; nvSum += ns2 / 1e6; nvMax += nmx / 1e6; nvActive += na; nvLaunches++;
                    }
                    else kNavQ(cn, qn);
                    P(1);
                    kGlueQ(cn, dRuns.View, tabs, qn, cn, budget);
                    bucketFn();
                }
                // 着いた小部屋・イベント・店も同じ巡のうちに MapNavigation / 戦闘待ちまで進めて航行の足並みを揃える
                DrainRoom(Drv.QTile, 2, 2, kTileQ, bucketFn);
                DrainRoom(Drv.QEv, 3, 3, kEvQ, bucketFn);
                DrainRoom(Drv.QShop, 4, 2, kShopQ, bucketFn);
                launches++;
            }
            kGlue(n, dRuns.View, tabs, budget);
            Bucket();

            for (int iter = 0; iter < 200000; iter++)
            {
                int wActive = qCnt[Drv.QWorld], cntB = qCnt[Drv.QCmbB], cntT = qCnt[Drv.QCmbT], cntCmb = cntB + cntT;
                if (wActive == 0 && cntCmb == 0) break;

                int alive = wActive + cntCmb;
                // [2 ストリーム並列] 戦闘が十分な波になった時点で、 戦闘待ちの集合 C (streamCmb) と航行・部屋の集合 W (DefaultStream・C∩W=∅) を同時に進める
                if (allowOverlap && wActive > 0 && cntCmb <= Chunk && (cntCmb >= cmbWaveMin || (alive < cmbWaveMin && cntCmb >= Math.Max(256, capT))))
                {
                    var slOv = Stopwatch.StartNew();
                    if (cntB > 0) { kCopyQ(cntB, QView(Drv.QCmbB), dCmbQ.View.SubView(0, cntB), cntB); dCmbHeadB.View.MemSetToZero(acc.DefaultStream); }
                    if (cntT > 0) { kCopyQ(cntT, QView(Drv.QCmbT), dCmbQ.View.SubView(cntB, cntT), cntT); dCmbHeadT.View.MemSetToZero(acc.DefaultStream); }
                    kCopyQ(wActive, QView(Drv.QWorld), dWorldIdx.View.SubView(0, wActive), wActive);
                    acc.DefaultStream.Synchronize();

                    int rsv = wActive >= tmSms * 2 ? ovRsvCfg : Math.Min(1, ovRsvCfg);
                    int ovCapB = Math.Max(tmSms, capB - rsv * tmSms);
                    int ovCapT = Math.Max(tmSms, capT - rsv * tmSms);
                    if (cntB > 0)
                    {
                        int blkB = Math.Min(cntB, Math.Max(1, ovCapB));
                        kB(streamCmb, new KernelConfig(blkB, SuperWire.Lanes), dT.View, dK.View, dB.View, dRuns.View, dCmbQ.View.SubView(0, cntB), dCO.View.SubView(0, (long)cntB * CombatBridge.OutW), dTr.View, cntB, 0, dCS.View, dCA.View, dCmbHeadB.View, maxNs);
                    }
                    if (cntT > 0)
                    {
                        int blkT = Math.Min(cntT, Math.Max(1, ovCapT));
                        kT(streamCmb, new KernelConfig(blkT, SuperWire.Lanes), dT.View, dK.View, dB.View, dRuns.View, dCmbQ.View.SubView(cntB, cntT), dCO.View.SubView((long)cntB * CombatBridge.OutW, (long)cntT * CombatBridge.OutW), dTr.View, cntT, 0, dCS.View, dCA.View, dCmbHeadT.View, maxNs, wctx);
                    }

                    worldSubN = wActive;
                    inOverlap = true;
                    navOverlapCap = rsv > 0 ? Math.Min(capNav, rsv * 3 * tmSms) : capNav;
                    int stepsToRun = cntCmb >= capT * 2 ? Math.Max(ovWSteps, Math.Min(6, cntCmb / Math.Max(1, capT))) : 1;
                    for (int ws = 0; ws < stepsToRun && qCnt[Drv.QWorld] > 0; ws++) RunWorldOnce(BucketWorld);
                    inOverlap = false;

                    streamCmb.Synchronize();
                    acc.DefaultStream.Synchronize();
                    double tOv = slOv.Elapsed.TotalSeconds;
                    cmbSec += tOv; if (tOv > cWorst) cWorst = tOv; if (tOv > worst) worst = tOv;
                    ovLaunches++;

                    int poppedB = cntB, pausedB = 0, poppedT = cntT, pausedT = 0;
                    if (cntB > 0)
                    {
                        if (maxNs > 0) { ReadQHead(dCmbHeadB); poppedB = Math.Min(qh[0], cntB); pausedB = qh[1]; }
                        if (poppedB > 0) kGather(poppedB, dRuns.View, dCmbQ.View.SubView(0, poppedB), dCO.View.SubView(0, (long)poppedB * CombatBridge.OutW), dStat.View, poppedB);
                        cLaunches++; combats += poppedB - pausedB;
                    }
                    if (cntT > 0)
                    {
                        if (maxNs > 0) { ReadQHead(dCmbHeadT); poppedT = Math.Min(qh[0], cntT); pausedT = qh[1]; }
                        if (poppedT > 0) kGather(poppedT, dRuns.View, dCmbQ.View.SubView(cntB, poppedT), dCO.View.SubView((long)cntB * CombatBridge.OutW, (long)poppedT * CombatBridge.OutW), dStat.View, poppedT);
                        cLaunches++; combats += poppedT - pausedT;
                    }
                    acc.DefaultStream.Synchronize();

                    if (cntB > 0 && (poppedB < cntB || pausedB > 0))
                    {
                        dQHead.View.MemSetToZero(acc.DefaultStream);
                        kKeepStat(cntB, dCmbQ.View.SubView(0, cntB), dStat.View, Drv.StCmbB, dCI.View, dQHead.View, cntB);
                        ReadQHead(dQHead);
                        if (qh[0] > 0) RunCombatGroup(dCI.View, qh[0], false, -1);
                    }
                    if (cntT > 0 && (poppedT < cntT || pausedT > 0))
                    {
                        dQHead.View.MemSetToZero(acc.DefaultStream);
                        kKeepStat(cntT, dCmbQ.View.SubView(cntB, cntT), dStat.View, Drv.StCmbT, dCI.View, dQHead.View, cntT);
                        ReadQHead(dQHead);
                        if (qh[0] > 0) RunCombatGroup(dCI.View, qh[0], true, -1);
                    }
                    kGlueQ(cntCmb, dRuns.View, tabs, dCmbQ.View.SubView(0, cntCmb), cntCmb, budget);
                    Bucket();
                    continue;
                }

                bool flushCmb = cntCmb > 0 && (
                    wActive == 0 ||
                    oracle != null ||
                    (cntCmb >= cmbWaveMin && cntCmb >= wActive * 3) ||
                    (cntCmb >= Math.Max(256, capT) && cntCmb >= wActive * 4) ||
                    (alive < Math.Max(256, capT) && cntCmb >= wActive * 8));

                if (!flushCmb)
                {
                    var sl = Stopwatch.StartNew();
                    RunWorldOnce(Bucket);
                    double t1 = sl.Elapsed.TotalSeconds; if (t1 > worst) worst = t1;
                    continue;
                }

                if (oracle != null)
                {
                    var swo = Stopwatch.StartNew();
                    var lbO = new int[cntB]; if (cntB > 0) QView(Drv.QCmbB).SubView(0, cntB).CopyToCPU(lbO);
                    var ltO = new int[cntT]; if (cntT > 0) QView(Drv.QCmbT).SubView(0, cntT).CopyToCPU(ltO);
                    var one = new RunSt[1]; var rw = new int[Drv.RowW];
                    foreach (int i in lbO.Concat(ltO))
                    {
                        dRuns.View.SubView(i, 1).CopyToCPU(one);
                        var r = oracle[i]; int k = one[0].drv.rows - 1, W = RunRef.Run.RowW;
                        dRows.View.SubView(((long)i * MaxRows + k) * Drv.RowW, Drv.RowW).CopyToCPU(rw);
                        bool ok = k >= 0 && (k + 1) * W < r.rows.Count && r.rows[(k + 1) * W + 1] == RunRef.CombatEndPhase;
                        for (int f = 0; ok && f < W; f++) if (r.rows[k * W + f] != rw[f]) ok = false;
                        if (!ok) { one[0].drv.stop = Drv.SCombat; one[0].drv.stopSub = 1 << 29; one[0].drv.stopPhase = one[0].phase; dStat.View.SubView(i, 1).CopyFromCPU(new[] { Drv.StStop }); }
                        else
                        {
                            InjectCombat(ref one[0], r.snaps[k], r.snaps[k + 1], CmbVerify.Tag(r.tags[k + 1]));
                            dStat.View.SubView(i, 1).CopyFromCPU(new[] { Drv.StGlue });
                        }
                        dRuns.View.SubView(i, 1).CopyFromCPU(one);
                        combats++;
                    }
                    hostCmb += swo.Elapsed.TotalSeconds;
                    kt0 = sl0.Elapsed.TotalSeconds;
                    if (cntB > 0) kGlueQ(cntB, dRuns.View, tabs, QView(Drv.QCmbB), cntB, budget);
                    if (cntT > 0) kGlueQ(cntT, dRuns.View, tabs, QView(Drv.QCmbT), cntT, budget);
                    Bucket();
                    continue;
                }

                int[] lb = null, lt = null;
                List<(List<int> lst, bool term, int g)> groups = null;
                if (cmbProf || encStat)
                {
                    lb = new int[cntB]; if (cntB > 0) QView(Drv.QCmbB).SubView(0, cntB).CopyToCPU(lb);
                    lt = new int[cntT]; if (cntT > 0) QView(Drv.QCmbT).SubView(0, cntT).CopyToCPU(lt);
                }
                if (!cmbProf)
                {
                    if (cntB > 0) RunCombatGroup(QView(Drv.QCmbB), cntB, false, -1);
                    if (cntT > 0) RunCombatGroup(QView(Drv.QCmbT), cntT, true, -1);
                }
                else
                {
                    kKey(n, dRuns.View, dKey.View); keyA = dKey.GetAsArray1D();
                    var gm = new SortedDictionary<int, List<int>>();
                    foreach (var (l0, tm) in new[] { (lb, false), (lt, true) })
                        foreach (int i in l0)
                        {
                            int g = ((tm ? 1 : 0) * 8 + Math.Clamp(keyA[i * KeyW], 0, 7)) * 8 + Math.Min(keyA[i * KeyW + 1] / 8, 7);
                            if (!gm.TryGetValue(g, out var gl)) gm[g] = gl = new List<int>();
                            gl.Add(i);
                        }
                    groups = gm.Select(kv => (kv.Value, kv.Key >= 64, kv.Key)).ToList();
                    foreach (var (lst, term, gid) in groups)
                    {
                        for (int f = 0; f < lst.Count; f += Chunk)
                        {
                            int cnt0 = Math.Min(Chunk, lst.Count - f);
                            dCI.View.SubView(0, cnt0).CopyFromCPU(lst.GetRange(f, cnt0).ToArray());
                            RunCombatGroup(dCI.View, cnt0, term, gid);
                        }
                    }
                }
                if (cmbProf || encStat)
                {
                    kKey(n, dRuns.View, dKey.View); var keyB = dKey.GetAsArray1D();
                    if (cmbProf) foreach (var (lst, _, gid) in groups) foreach (int i in lst) gTurn[gid] += keyB[i * KeyW + 2];
                    if (encStat)
                        foreach (int i in lb.Concat(lt))
                        {
                            int o = i * KeyW; var k = (keyB[o], keyB[o + 3]);
                            Enc.TryGetValue(k, out var a); bool lost = keyB[o + 4] == 0 && keyB[o + 5] == 0;
                            a.n++; a.turns += keyB[o + 2]; if (lost) { a.lose++; a.loseTurns += keyB[o + 2]; } if (keyB[o + 5] != 0) a.fled++;
                            Enc[k] = a;
                        }
                }
                kt0 = sl0.Elapsed.TotalSeconds;
                if (cntB > 0) kGlueQ(cntB, dRuns.View, tabs, QView(Drv.QCmbB), cntB, budget);
                if (cntT > 0) kGlueQ(cntT, dRuns.View, tabs, QView(Drv.QCmbT), cntT, budget);
                Bucket();
            }
            if (cmbTime)
            {
                double cap = tmSlots > 0 ? tmSlots : 1;
                log.AppendLine($"[cmbtime] 戦闘の起動 {cLaunches} 回・起動の秒の和 {tmLaunch:F1}・1 戦闘の長さの和 {tmSumLat:F1} 秒・起動ごとの最長の和 {tmSumMax:F1} 秒・配線の判断の和 {tmSumBot:F1} 秒 ({100 * tmSumBot / Math.Max(1e-9, tmSumLat):F1}%)");
                log.AppendLine($"[cmbtime] 平均の同時の戦闘 {tmSumLat / Math.Max(1e-9, tmLaunch):F0} (載せられる数 {cap:F0} = SM {tmSms} × {tmSlots / Math.Max(1, tmSms)})・最長の 1 戦闘が起動の 8 割を超えた起動 {tmTailN} 回 ({tmTailSec:F1} 秒 = 起動の秒の {100 * tmTailSec / Math.Max(1e-9, tmLaunch):F0}%)");
                log.AppendLine($"[cmbtime] 起動ごとの最長の和 ÷ 起動の秒の和 = {100 * tmSumMax / Math.Max(1e-9, tmLaunch):F0}% (100% に近いほど、 起動の長さが一番長い 1 戦闘で決まっている)");
            }
            if (cmbProf)
            {
                log.AppendLine("[run] 戦闘の組ごと (種類 深さ 秘宝の数: 戦闘数・秒・1 戦闘の ms・1 ターンの ms・1 戦闘のターン)");
                for (int g = 0; g < 128; g++)
                    if (gCnt[g] > 0)
                        log.AppendLine($"  {(g >= 64 ? "端子" : "基本")} 深さ{(g / 8) % 8} 秘宝{(g % 8) * 8}〜: {gCnt[g]}・{gSec[g]:F2}・{gSec[g] * 1000 / gCnt[g]:F3}・{gSec[g] * 1000 / Math.Max(1, gTurn[g]):F4}・{gTurn[g] / (double)gCnt[g]:F1}");
            }
            gpuSec = swg.Elapsed.TotalSeconds;
            if (navTime)
            {
                var ki = navLauncher != null ? Gpu.KernelInfo(navLauncher, 32) : (-1, -1, -1, -1);
                log.AppendLine($"[navtime] 航行のカーネル: レジスター {ki.Item1}/本・共有メモリー {ki.Item2} B/ワープ・局所メモリー {ki.Item3} B/本・SM あたり同時のワープ {ki.Item4}");
                log.AppendLine($"[navtime] 航行の起動 {nvLaunches} 回・起動の秒の和 {nvLaunch:F1}・航行したランの数の平均 {nvActive / (double)Math.Max(1, nvLaunches):F0}/巡・1 歩の長さの和 {nvSum:F1} 秒・起動ごとの最長の和 {nvMax:F1} 秒 (起動の秒の {100 * nvMax / Math.Max(1e-9, nvLaunch):F0}%)・1 歩の平均 {1e6 * nvSum / Math.Max(1, nvActive):F0} µs");
            }
            if (prof) log.AppendLine($"[run] カーネルごとの秒: つなぎ {kt[0]:F2}・航行 {kt[1]:F2}・小部屋 {kt[2]:F2}・イベント {kt[3]:F2}・店 {kt[4]:F2}・戦闘の後 {kt[5]:F2}・差し込み (ホスト) {hostCmb:F2}");
            log.AppendLine($"[run] GPU {gpuSec:F2} 秒・{n / gpuSec:F1} ラン/秒・戦闘の外の巡 {launches} 回 (1 巡 11 起動・最長の巡 {worst:F3} 秒)・戦闘の起動 {cLaunches} 回 ({combats} 戦闘・1 回 {Chunk} まで・計 {cmbSec:F1} 秒・最長 {cWorst:F3} 秒" + (ovLaunches > 0 ? $"・2ストリーム重ね合わせ {ovLaunches} 波" : "") + ")");
            var swp = Stopwatch.StartNew(); var pt0 = new double[6];
            var runs = dRuns.GetAsArray1D(); pt0[0] = swp.Elapsed.TotalSeconds;
            var rows = noRows ? null : dRows.GetAsArray1D(); pt0[1] = swp.Elapsed.TotalSeconds;
            bool anySnap = snapFTOut != null;
            if (!anySnap) { for (int i = 0; i < n; i++) if (snapAt[i] >= 0 || snapAt[i] <= -100) { anySnap = true; break; } }
            var snaps = anySnap ? dSnap.GetAsArray1D() : null;
            if (snapAtOut != null) dSnapAt.CopyToCPU(snapAtOut);
            if (snapFTOut != null) dSnapFT.CopyToCPU(snapFTOut);
            pt0[2] = swp.Elapsed.TotalSeconds;
            var rowx = n <= 64 ? dRowX.GetAsArray1D() : null;
            var us = ul ? (wireSample ? dWS2 : navSample ? dNS2 : dUS).GetAsArray1D() : null;
            var res = new List<GpuRun>(n);
            for (int i = 0; i < n; i++)
            {
                int rc = Math.Min(runs[i].drv.rows, MaxRows);
                var rr = noRows ? Array.Empty<int>() : new int[rc * Drv.RowW]; if (!noRows) Array.Copy(rows, (long)i * MaxRows * Drv.RowW, rr, 0, rr.Length);
                int[] rx = null; if (rowx != null) { rx = new int[rc * 4]; Array.Copy(rowx, (long)i * MaxRows * 4, rx, 0, rx.Length); }
                var g = new GpuRun { index = runIdx[i], rows = rr, rowx = rx, end = runs[i], snap = snaps != null ? snaps[i] : default };
                if (ul) { int so = i * UltraGpu.SStride; g.udec = us[so + UltraGpu.SS_Dec]; g.uflags = us[so + UltraGpu.SS_Flags]; g.uport = new[] { us[so + 3], us[so + 4], us[so + 5], us[so + 6], us[so + 7], us[so + 8] }; }
                res.Add(g);
            }
            pt0[3] = swp.Elapsed.TotalSeconds;
            if (!noRows)
            {   // 確かめ: 行から読んだ結果と、 行を書く所の印が同じか (行を持たない時に印だけで読むため)
                int bad = 0, W0 = Drv.RowW;
                foreach (var g in res)
                {
                    bool rv = false, rd = false; for (int x = 0; x < g.rows.Length / W0; x++) { if (g.rows[x * W0 + 1] == RunPhase.RiftChoice) rv = true; if (g.rows[x * W0 + 2] >= 6) rd = true; }
                    if (rv != (g.end.drv.sawRift != 0) || rd != (g.end.drv.sawD6 != 0)) bad++;
                }
                if (bad > 0) log.AppendLine($"[run] 注意: 行から読んだ結果と印が違うラン {bad}");
            }
            log.AppendLine($"[post] 取り出し: ランの状態 {pt0[0]:F2}・行 {pt0[1] - pt0[0]:F2}・写し {pt0[2] - pt0[1]:F2}・ランごとに詰める {pt0[3] - pt0[2]:F2} 秒 (RunSt {Interop.SizeOf<RunSt>()} B)");
            if (ul)
            {
                long dsum = 0; var pt = new long[6]; int zero = 0;
                foreach (var g in res) { dsum += g.udec; for (int k = 0; k < 6; k++) pt[k] += g.uport[k]; if (g.udec == 0) zero++; }
                log.AppendLine($"[run] Ultra の判断: {dsum} (ラン平均 {dsum / (double)Math.Max(1, n):F1}・判断 0 のラン {zero})・口ごと 提示 {pt[0]}・店 {pt[1]}・イベント {pt[2]}・端子 {pt[3]}・休憩 {pt[4]}・門 {pt[5]}");
            }
            if (br != null) dBR.CopyToCPU(br);   // 差し替えた判断の、 網が選んだ手・候補の数・口
            if (capture) { LastTI = dTI.GetAsArray1D(); LastTF0 = new float[(long)n * maxDec]; var tf = dTF.GetAsArray1D(); for (long d = 0; d < (long)n * maxDec; d++) LastTF0[d] = tf[d * UltraGpu.TFStride]; LastMaxDec = maxDec; }
            else if (maxDec > 0) WriteGpuGtrj(res, runIdx, dTF.GetAsArray1D(), dTU.GetAsArray1D(), dTI.GetAsArray1D(), maxDec, log);
            else if (compact)
            {
                const int PlChunkShift = 27, PlChunk = 1 << PlChunkShift;
                ulong usedU = dPLN.GetAsArray1D()[0];
                long words = (long)Math.Min(usedU, (ulong)plWords);
                int nChunks = words == 0 ? 0 : (int)((words + PlChunk - 1) >> PlChunkShift);
                var chunks = new int[nChunks][];
                for (int c = 0; c < nChunks; c++)
                {
                    long cOff = (long)c << PlChunkShift;
                    int cLen = (int)Math.Min(PlChunk, words - cOff);
                    chunks[c] = new int[cLen];
                    dPL.View.SubView(cOff, cLen).CopyToCPU(chunks[c]);
                }
                WriteGpuGtrjV2(res, runIdx, chunks, words, usedU > (ulong)plWords, log);
            }
            log.AppendLine($"[post] return の直前まで {swp.Elapsed.TotalSeconds:F2} 秒 (この後は置き場の後始末だけ)");
            return res;
        }

        /// <summary>計測用 (GPUSIM_CMB_PROF): ランごとの深さ・秘宝の数・直前の戦闘のターン数</summary>
        const int KeyW = 6;
        static void KernelKey(Index1D i, ArrayView<RunSt> r, ArrayView<int> o)
        {
            int b = i * KeyW; o[b] = r[i].depth; o[b + 1] = r[i].nfx; o[b + 2] = r[i].drv.coTurns;
            o[b + 3] = r[i].drv.pcx.enemyId; o[b + 4] = r[i].drv.coWon; o[b + 5] = r[i].drv.coFled;
        }
        /// <summary>GPUSIM_LOSS: (深さ, 敵) ごとの遭遇の数え (戦闘の頭の敵 1 体目)</summary>
        struct EncAcc { public long n, lose, fled, turns, loseTurns; }
        static readonly Dictionary<(int depth, int enemy), EncAcc> Enc = new();

        /// <summary>[まとめ 9] GPU の軌跡を GTRJ v1 へ (ランの終わり: depth・c3 = 5 層のボスを越えた (深さ 6 の行がある)・c5 = ヴェスカ (裂け目の行)・won = GameOver でない)。 止まったランは flags の bit3 (runOver)。</summary>
        static void WriteGpuGtrj(List<GpuRun> res, int[] runIdx, float[] tf, ushort[] tu, int[] ti, int maxDec, System.Text.StringBuilder log)
        {
            int n = res.Count; int W = Drv.RowW;
            var runs = new UltraGpu.GtrjRun[n];
            int nd = 0; foreach (var g in res) nd += Math.Min(g.udec, maxDec);
            var st = new float[nd * UWI.Msd]; var nOwn = new ushort[nd]; var nCand = new ushort[nd]; var act = new int[nd]; var bot = new int[nd]; var lp = new float[nd];
            var own = new ushort[nd * UltraGpu.MaxOwned]; var cid = new ushort[nd * UltraGpu.MaxCands]; var cf = new float[nd * UltraGpu.MaxCands * UWI.Mcd];
            int at = 0;
            for (int i = 0; i < n; i++)
            {
                var g = res[i]; int c = Math.Min(g.udec, maxDec);
                bool d6 = g.end.drv.sawD6 != 0, ves = g.end.drv.sawRift != 0;   // 行を書く所の印 (行の置き場が無くても読める)
                int fl = g.uflags | (g.end.drv.stop != 0 || g.end.drv.done == 0 ? UltraGpu.FlagRunOver : 0);
                runs[i] = new UltraGpu.GtrjRun { seed = runIdx[i], decOffset = (uint)at, decCount = (uint)c, depth = g.end.depth, weightsVer = UWver,
                                                 c3 = (byte)(d6 ? 1 : 0), c5 = (byte)(ves ? 1 : 0), won = (byte)(g.end.drv.outcome == 2 ? 1 : 0), flags = (byte)fl };
                for (int k = 0; k < c; k++, at++)
                {
                    int d = i * maxDec + k;
                    Array.Copy(tf, (long)d * UltraGpu.TFStride, st, (long)at * UWI.Msd, UWI.Msd);
                    Array.Copy(tf, (long)d * UltraGpu.TFStride + UWI.Msd, cf, (long)at * UltraGpu.MaxCands * UWI.Mcd, UltraGpu.MaxCands * UWI.Mcd);
                    lp[at] = tf[(long)d * UltraGpu.TFStride + UltraGpu.TF_Lp];
                    Array.Copy(tu, (long)d * UltraGpu.UStride, own, (long)at * UltraGpu.MaxOwned, UltraGpu.MaxOwned);
                    Array.Copy(tu, (long)d * UltraGpu.UStride + UltraGpu.MaxOwned, cid, (long)at * UltraGpu.MaxCands, UltraGpu.MaxCands);
                    long o = (long)d * UltraGpu.TIStride;
                    act[at] = ti[o + UltraGpu.TI_Act]; bot[at] = ti[o + UltraGpu.TI_Bot]; nOwn[at] = (ushort)ti[o + UltraGpu.TI_NOwn]; nCand[at] = (ushort)ti[o + UltraGpu.TI_NCand];
                }
            }
            UltraGpu.WriteGtrj(GtrjOut, runs, UWver, runIdx.Length > 0 ? runIdx[0] : 0, st, nOwn, nCand, act, bot, lp, own, cid, cf, nd);
            log.AppendLine($"[run] 軌跡 {GtrjOut}: {n} ラン・{nd} 判断");
        }

        /// <summary>[詰めた軌跡] 置き場の判断を、 ランごと・判断の順に並べて GTRJ v2 に書く (ラン 1 本の判断は払い出しの順 = 時間の順に並んでいる・64-bit チャンク対応)。</summary>
        static void WriteGpuGtrjV2(List<GpuRun> res, int[] runIdx, int[][] plChunks, long plLen, bool overflow, System.Text.StringBuilder log)
        {
            const int PlChunkShift = 27, PlChunkMask = (1 << PlChunkShift) - 1;
            int At(long idx) => plChunks[(int)(idx >> PlChunkShift)][(int)(idx & PlChunkMask)];
            int n = res.Count, Msd = UWI.Msd, Mcd = UWI.Mcd, H = UltraGpu.PL_Head;
            var recs = new List<long>(Math.Max(16, n * 64)); var cnt = new int[n];
            for (long off = 0; off < plLen;)
            {
                if (off + H > plLen) break;
                int r = At(off + UltraGpu.PL_Run);
                if ((uint)r >= (uint)n) break;
                int sz = At(off + UltraGpu.PL_Sizes), no = sz & 0xFF, nc = (sz >> 8) & 0xFF;
                if (nc <= 0 || nc > UltraGpu.MaxCands || no > UltraGpu.MaxOwned) break;
                int words = H + Msd + nc * Mcd + ((no + nc + 1) >> 1);
                if (off + words > plLen) break;
                recs.Add(off); cnt[r]++; off += words;
            }
            var start = new int[n + 1]; for (int i = 0; i < n; i++) start[i + 1] = start[i] + cnt[i];
            int nd = recs.Count; var order = new long[nd]; var fill = (int[])start.Clone();
            foreach (long off in recs) order[fill[At(off + UltraGpu.PL_Run)]++] = off;
            var ownRunOff = new long[n + 1]; var candRunOff = new long[n + 1];
            for (int i = 0; i < n; i++)
            {
                long ro = 0, rc = 0;
                for (int k = start[i]; k < start[i + 1]; k++) { int sz = At(order[k] + UltraGpu.PL_Sizes); ro += sz & 0xFF; rc += (sz >> 8) & 0xFF; }
                ownRunOff[i + 1] = ownRunOff[i] + ro;
                candRunOff[i + 1] = candRunOff[i] + rc;
            }
            long totOwn = ownRunOff[n], totCand = candRunOff[n];
            var st = new float[(long)nd * Msd]; var nOwn = new ushort[nd]; var nCand = new ushort[nd]; var act = new int[nd]; var bot = new int[nd]; var lp = new float[nd];
            var ownOff = new uint[nd]; var candOff = new uint[nd];
            var own = new ushort[totOwn]; var cid = new ushort[totCand]; var cf = new float[totCand * Mcd];
            int bad = 0;
            var runs = new UltraGpu.GtrjRun[n];
            System.Threading.Tasks.Parallel.For(0, n, i =>
            {
                var g = res[i];
                int fl = g.uflags | (g.end.drv.stop != 0 || g.end.drv.done == 0 ? UltraGpu.FlagRunOver : 0);
                int locBad = 0;
                if (cnt[i] != g.udec) { fl |= UltraGpu.FlagDecOver; locBad++; }   // 置き場が足りず書けなかった判断がある
                long po = ownRunOff[i], pc = candRunOff[i];
                for (int k = start[i]; k < start[i + 1]; k++)
                {
                    long off = order[k];
                    if (At(off + UltraGpu.PL_Dec) != k - start[i]) { fl |= UltraGpu.FlagDecOver; locBad++; }
                    int sz = At(off + UltraGpu.PL_Sizes), no = sz & 0xFF, nc = (sz >> 8) & 0xFF;
                    nOwn[k] = (ushort)no; nCand[k] = (ushort)nc; act[k] = At(off + UltraGpu.PL_Act); bot[k] = At(off + UltraGpu.PL_Bot); lp[k] = BitConverter.Int32BitsToSingle(At(off + UltraGpu.PL_Lp));
                    long w = off + H;
                    long sk = (long)k * Msd;
                    for (int q = 0; q < Msd; q++) st[sk + q] = BitConverter.Int32BitsToSingle(At(w++));
                    long ck = pc * Mcd;
                    for (int q = 0; q < nc * Mcd; q++) cf[ck + q] = BitConverter.Int32BitsToSingle(At(w++));
                    ownOff[k] = (uint)po; candOff[k] = (uint)pc;
                    int nid = no + nc;
                    for (int q = 0; q < nid; q += 2)
                    {
                        int v = At(w++); ushort a0 = (ushort)(v & 0xFFFF), a1 = (ushort)((v >> 16) & 0xFFFF);
                        if (q < no) own[po + q] = a0; else cid[pc + q - no] = a0;
                        if (q + 1 < nid) { if (q + 1 < no) own[po + q + 1] = a1; else cid[pc + q + 1 - no] = a1; }
                    }
                    po += no; pc += nc;
                }
                runs[i] = new UltraGpu.GtrjRun { seed = runIdx[i], decOffset = (uint)start[i], decCount = (uint)cnt[i], depth = g.end.depth, weightsVer = UWver,
                                                 c3 = (byte)(g.end.drv.sawD6 != 0 ? 1 : 0), c5 = (byte)(g.end.drv.sawRift != 0 ? 1 : 0), won = (byte)(g.end.drv.outcome == 2 ? 1 : 0), flags = (byte)fl };
                if (locBad > 0) System.Threading.Interlocked.Add(ref bad, locBad);
            });
            UltraGpu.WriteGtrjV2(GtrjOut, runs, UWver, runIdx.Length > 0 ? runIdx[0] : 0, st, nOwn, nCand, act, bot, lp, ownOff, candOff, own, cid, cf, nd);
            log.AppendLine($"[run] 軌跡 v2 {GtrjOut}: {n} ラン・{nd} 判断・置き場 {plLen * 4L / 1048576.0:F0} MB ({plLen * 4L / Math.Max(1, n) / 1024.0:F1} KB/ラン)" + (overflow || bad > 0 ? $"・**置き場が足りない/判断が欠けたラン {bad}** (GPUSIM_TRJ_KB を上げる)" : ""));
        }

        static readonly HashSet<string> NoInject = new HashSet<string> { "drv", "map", "post", "tile", "shop", "ev", "junk", "cmb" };
        /// <summary>本物の戦闘を差し込む: 戦闘の頭の行と CombatEnd の行の間で変わった欄 (StartCombatInternal と戦闘の中が書いた物) を本物の値にする。
        /// 戦闘の頭の行は StartCombatInternal の後なので、 その書く欄 (持ち越し・層の戦闘の数) と戦闘の乱数の数えは CombatEnd の値をそのまま。 HP は結果 (付け札) から HandleCombatEnd が書く。</summary>
        static void InjectCombat(ref RunSt g, RunSt a, RunSt b, Dictionary<string, string> tag)
        {
            object box = g;
            foreach (var f in typeof(RunSt).GetFields(BindingFlags.Instance | BindingFlags.Public))
            {
                if (NoInject.Contains(f.Name)) continue;
                object x = f.GetValue(a), y = f.GetValue(b);
                if (f.FieldType.IsValueType && !f.FieldType.IsPrimitive && !f.FieldType.IsEnum)
                {
                    object sub = f.GetValue(box);
                    foreach (var f2 in f.FieldType.GetFields(BindingFlags.Instance | BindingFlags.Public))
                        if (!Equals(f2.GetValue(x), f2.GetValue(y))) f2.SetValue(sub, f2.GetValue(y));
                    f.SetValue(box, sub);
                }
                else if (!Equals(x, y)) f.SetValue(box, y);
            }
            g = (RunSt)box;
            g.carriedShield = b.carriedShield; g.pendingConsShield = b.pendingConsShield; g.pendingConsShieldTurns = b.pendingConsShieldTurns;
            g.pendingConsDmgMultPct = b.pendingConsDmgMultPct; g.pendingConsDmgMultTurns = b.pendingConsDmgMultTurns; g.pendingStarterFlags = b.pendingStarterFlags;
            g.pendingRinkaiCarryover = b.pendingRinkaiCarryover; g.layerNormalFights = b.layerNormalFights; g.roleGoldBonusPct = b.roleGoldBonusPct;
            g.cmb.cShuffle = b.cmb.cShuffle; g.cmb.cCrit = b.cmb.cCrit; g.cmb.cDecree = b.cmb.cDecree; g.cmb.cStop = b.cmb.cStop; g.cmb.cOmni = b.cmb.cOmni; g.cmb.combatSeq = b.cmb.combatSeq;
            g.php = b.php;   // CombatEnd の行は HandleCombatEnd の前 (戦闘の中で run の HP を書く品があれば写す)
            g.drv.coWon = int.Parse(tag["won"]); g.drv.coTurns = int.Parse(tag["turns"]); g.drv.coPhp = int.Parse(tag["php"]);
            g.drv.cmb = 2;
        }

        static string PN(int p) => p == RunRef.CombatEndPhase ? "CombatEnd" : ((GameManager.GamePhase)p).ToString();
        static void Inc(Dictionary<string, int> d, string k, int by = 1) => d[k] = d.TryGetValue(k, out int v) ? v + by : by;
        static void Inc(Dictionary<int, int> d, int k) => d[k] = d.TryGetValue(k, out int v) ? v + 1 : 1;

        public static string StopName(RunSt e)
        {
            var dv = e.drv;
            string sub = dv.stopSub.ToString();
            if (dv.stop == Drv.STile && dv.stopSub > 0 && dv.stopSub < TileRoom.NStops) sub = TileRoom.StopNames[dv.stopSub];
            else if (dv.stop == Drv.SEvent && dv.stopSub > 0 && dv.stopSub < EventRoom.NStops) sub = EventRoom.StopNames[dv.stopSub] + (dv.stopSub == EventRoom.SEffect ? $" ({e.ev.stopTy})" : "");
            else if (dv.stop == Drv.SPost && dv.stopSub > 0 && dv.stopSub < PostCombat.NStops) sub = PostCombat.StopNames[dv.stopSub];
            else if (dv.stop == Drv.SUnported && dv.stopSub > 0 && dv.stopSub < Drv.UNames.Length) sub = Drv.UNames[dv.stopSub] + (dv.stopSub == Drv.UNavEffect ? (e.ev.stopTy >= 100 ? $" (枝の中・効果 {e.ev.stopTy - 100})" : $" (効果 {e.ev.stopTy})") : "");
            else if (dv.stop == Drv.SCombat)
            {
                if ((dv.stopSub & (1 << 29)) != 0) sub = "本物の戦闘を差し込めない (前の行が食い違った)";
                else if ((dv.stopSub & (1 << 30)) != 0) sub = "カーネルの見張り " + (dv.stopSub & 0xFFFF);
                else { var l = new List<string>(); for (int b = 0; b < CombatBridge.StopNames.Length; b++) if (((dv.stopSub >> b) & 1) != 0) l.Add(CombatBridge.StopNames[b]); sub = string.Join("+", l);
                       if ((dv.stopSub & CombatBridge.S_Die) != 0 && e.equippedDiceId >= 0 && e.equippedDiceId < RunTables.NameByDieId.Length) sub += " 〈" + RunTables.NameByDieId[e.equippedDiceId] + "〉";   // [まとめ 9]
                       if ((dv.stopSub & CombatBridge.S_Deck) != 0) sub += $" (山札 {e.deckCount} 枚)"; }
            }
            return Drv.StopNames[dv.stop] + ": " + sub;
        }

        /// <summary>--run-speed N: ラン 100000000..+N-1 (Super) を GPU だけで回してラン/秒を出す (本物の記録と比べない・観測所の版は既定)。</summary>
        public static int SpeedSeed0 = 100000000, SpeedCopies = 1;
        public static int[] CustomSeeds, NextCustomSeeds;

        static int[] ReadSeedFile(string path)
        {
            var list = new List<int>(4096);
            foreach (var raw in File.ReadAllLines(path))
            {
                var s = raw.Trim();
                if (s.Length == 0 || s[0] == '#') continue;
                foreach (var tok in s.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries))
                    list.Add(int.Parse(tok));
            }
            return list.ToArray();
        }

        static void ParseSeedSpec(string spec)
        {
            if (spec.StartsWith("@"))
            {
                var sp = spec.Substring(1).Split('|');
                CustomSeeds = ReadSeedFile(sp[0]);
                NextCustomSeeds = sp.Length > 1 && sp[1].Length > 0 && File.Exists(sp[1]) ? ReadSeedFile(sp[1]) : null;
                SpeedSeed0 = CustomSeeds.Length > 0 ? CustomSeeds[0] : 0;
            }
            else
            {
                CustomSeeds = null;
                NextCustomSeeds = null;
                SpeedSeed0 = int.Parse(spec);
            }
        }

        // [常駐] --serve: 学習の駆動 (train/train_gpu.py) が 1 回だけ起動し、 バッチごとに 1 行を送る。 ゲームの準備・GPU・カーネルは持ち続ける
        public static bool Serve;
        /// <summary>行の記録を既定で持たない (--serve = 学習の常駐)。</summary>
        public static bool RowsOffDefault;
        /// <summary>[uwarp] 1 ラン = 1 ワープの部屋のカーネルのレジスタの上限 (GPUSIM_UWARP_REG・0 = 付けない)。</summary>
        /// <summary>[速さ] GPUSIM_CMB_REG: 戦闘のカーネルのレジスターの上限 (0 = ILGPU のまま 255)。 同じ PTX をドライバーが上限つきで変換し直すだけ (命令は同じ・結果は変わらない)。</summary>
        static int CmbRegs => int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_CMB_REG"), out int r) ? r : 0;
        static T CmbRegLimit<T>(T k, bool useCpu) where T : Delegate { if (!useCpu && CmbRegs > 0) Gpu.LimitRegisters(k, CmbRegs); return k; }
        static int UwarpRegs => int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_UWARP_REG"), out int r) ? r : 0;
        static Context sCtx; static Accelerator sAcc; static readonly object[] sK = new object[32]; static Tabs sTabs;
        static readonly MemoryBuffer[] sBufs = new MemoryBuffer[64]; static bool sWarmed; static bool sWarmedUw; static int sCapB, sCapT, sCapNav;
        static AcceleratorStream sStreamCmb; static PageLockedArray1D<int> sPinQCnt, sPinQH;
        sealed class DispScope : IDisposable
        {
            readonly List<IDisposable> list = new List<IDisposable>(64);
            public void Add(IDisposable d) { if (d != null) list.Add(d); }
            public void Dispose() { for (int i = list.Count - 1; i >= 0; i--) list[i].Dispose(); }
        }
        static T Keep<T>(int slot, Func<T> make) where T : class
        {
            if (Serve && sK[slot] is T have) return have;
            var v = make(); if (Serve) sK[slot] = v; return v;
        }

        /// <summary>標準入力の 1 行 = 「ROLL ラン数 始めのシード 重み 版 出力の GTRJ」。 回し終えたら標準出力に「DONE 出力」(失敗は「FAIL 理由」)。 空行か EOF で終わる。</summary>
        public static int ServeLoop()
        {
            Serve = true; ServePrefetch = true; UMode = 2; RowsOffDefault = true;
            Console.WriteLine("READY"); Console.Out.Flush();
            string line;
            while ((line = Console.In.ReadLine()) != null && line.Trim().Length > 0)
            {
                var p = line.Trim().Split('\t');
                if (p[0] == "QUIT") break;
                try
                {
                    if (p[0] == "EVAL")
                    {
                        ServePrefetch = false;
                        int en = int.Parse(p[1]); ParseSeedSpec(p[2]); string ebot = p[3];
                        UMode = ebot == "super" ? 0 : ebot == "ultra" ? 1 : ebot == "ultra-sample" ? 2 : ebot == "ultra-wire-sample" ? 3 : ebot == "ultra-nav-sample" ? 4 : throw new Exception("bot: " + ebot);
                        UWeights = p.Length >= 5 && p[4].Length > 0 ? p[4] : DefaultWeights;
                        UWver = 0; SpeedCopies = 1; GtrjOut = null;
                        string rOut = p.Length >= 6 ? p[5] : "";
                        if (UMode != 0) UltraTables.LoadWeights(UWeights, 0);
                        Environment.SetEnvironmentVariable("GPUSIM_RUNS_OUT", rOut);
                        try { Speed(en); }
                        finally { Environment.SetEnvironmentVariable("GPUSIM_RUNS_OUT", null); CustomSeeds = null; NextCustomSeeds = null; ServePrefetch = true; }
                        Console.WriteLine("DONE " + rOut);
                        Console.Out.Flush();
                        continue;
                    }
                    if (p[0] == "VERIFY")
                    {
                        ServePrefetch = false; RowsOffDefault = false;
                        string refFiles = p[1], bot = p[2];
                        UMode = bot == "super" ? 0 : bot == "ultra" ? 1 : bot == "ultra-sample" ? 2 : bot == "ultra-wire-sample" ? 3 : bot == "ultra-nav-sample" ? 4 : throw new Exception("bot: " + bot);
                        UWeights = p.Length >= 4 && p[3].Length > 0 ? p[3] : DefaultWeights;
                        UWver = 0;
                        GtrjOut = p.Length >= 5 && p[4].Length > 0 ? p[4] : null;
                        if (UMode != 0) UltraTables.LoadWeights(UWeights, UWver);
                        sTabs ??= Setup("rungpu.log");
                        var refs = new List<RunRef.Run>();
                        foreach (var f in refFiles.Split(',')) refs.AddRange(RunRef.Load(f, out _));
                        refs = refs.OrderBy(r => r.index).ToList();
                        ObsFor = new Dictionary<int, int>();
                        foreach (var f in refFiles.Split(',')) if (File.Exists(f + ".obs")) foreach (var ln in File.ReadAllLines(f + ".obs")) { var q = ln.Split(' '); ObsFor[int.Parse(q[0])] = ObsEvOf(int.Parse(q[1]) > 0, q[2] == "1"); }
                        var log = new System.Text.StringBuilder();
                        var g = RunGpu(sTabs, refs.Select(r => r.index).ToArray(), Enumerable.Repeat(-1, refs.Count).ToArray(), 8, log, out double gsec, out _);
                        Console.Write(log);
                        Console.Write(Compare(refs, g, gsec));
                        Console.WriteLine("DONE " + refFiles);
                        RowsOffDefault = true; ServePrefetch = true;
                        Console.Out.Flush();
                        continue;
                    }
                    if (p[0] == "DUMP_CKPT")
                    {
                        ServePrefetch = false;
                        int dn = int.Parse(p[1]); ParseSeedSpec(p[2]); int pDepth = int.Parse(p[3]); string dbot = p[4];
                        UMode = dbot == "super" ? 0 : dbot == "ultra" ? 1 : dbot == "ultra-sample" ? 2 : throw new Exception("bot: " + dbot);
                        UWeights = p.Length >= 6 && p[5].Length > 0 ? p[5] : DefaultWeights;
                        UWver = 0; SpeedCopies = 1; GtrjOut = null;
                        string ckptOut = p[6];
                        string mode = p.Length >= 8 ? p[7] : "all";
                        string lostOut = p.Length >= 9 && p[8].Length > 0 ? p[8] : null;
                        if (UMode != 0) UltraTables.LoadWeights(UWeights, 0);
                        int saved, reached, ves;
                        try { DumpCkpt(dn, pDepth, ckptOut, mode, out saved, out reached, out ves, lostOut); }
                        finally { CustomSeeds = null; NextCustomSeeds = null; ServePrefetch = true; }
                        Console.WriteLine($"DONE {ckptOut}\t{saved}\t{reached}\t{ves}");
                        Console.Out.Flush();
                        continue;
                    }
                    if (p[0] == "FORK_ROLL")
                    {
                        ServePrefetch = false;
                        string ckptPath = p[1], selSpec = p[2];
                        int fk = int.Parse(p[3]);
                        UWeights = p[4]; UWver = int.Parse(p[5]);
                        GtrjOut = p[6].Length > 0 && p[6] != "-" ? p[6] : null;
                        string fbot = p.Length >= 8 && p[7].Length > 0 ? p[7] : "ultra-sample";
                        UMode = fbot == "super" ? 0 : fbot == "ultra" ? 1 : fbot == "ultra-sample" ? 2 : throw new Exception("bot: " + fbot);
                        string rOut = p.Length >= 9 ? p[8] : "";
                        if (UMode != 0) UltraTables.LoadWeights(UWeights, UWver);
                        Environment.SetEnvironmentVariable("GPUSIM_RUNS_OUT", rOut.Length > 0 ? rOut : null);
                        try { ForkRoll(ckptPath, selSpec, fk); }
                        finally { Environment.SetEnvironmentVariable("GPUSIM_RUNS_OUT", null); ServePrefetch = true; }
                        Console.WriteLine("DONE " + (GtrjOut ?? rOut));
                        Console.Out.Flush();
                        continue;
                    }
                    if ((p.Length < 6 || p.Length > 8) || p[0] != "ROLL") throw new Exception("命令の形: ROLL<TAB>ラン数<TAB>始めのシードまたは@file<TAB>重み<TAB>版<TAB>出力[<TAB>同じシードの本数[<TAB>wire|nav]] (" + line + ")");
                    int n = int.Parse(p[1]); ParseSeedSpec(p[2]); UWeights = p[3]; UWver = int.Parse(p[4]); GtrjOut = p[5];
                    SpeedCopies = p.Length >= 7 ? int.Parse(p[6]) : 1;
                    bool isWire = Environment.GetEnvironmentVariable("GPUSIM_WIRE_SAMPLE") == "1" || (p.Length >= 8 && p[7] == "wire");
                    bool isNav = Environment.GetEnvironmentVariable("GPUSIM_NAV_SAMPLE") == "1" || (p.Length >= 8 && p[7] == "nav");
                    UMode = isWire ? 3 : isNav ? 4 : 2;
                    UltraTables.LoadWeights(UWeights, UWver);
                    try { Speed(n); }
                    finally { CustomSeeds = null; NextCustomSeeds = null; }
                    Console.WriteLine("DONE " + GtrjOut);
                }
                catch (Exception e) { Console.WriteLine("FAIL " + e.Message.Replace('\n', ' ')); }
                Console.Out.Flush();
            }
            WaitPrefetch();
            return 0;
        }

        struct CkptRec
        {
            public int seed;
            public int meta;
            public RunSt snap;
            public int[] ft;
        }

        static string sCkptCachePath;
        static long sCkptCacheTicks;
        static CkptRec[] sCkptCache;

        static void DumpCkpt(int n, int pauseDepth, string ckptOut, string mode, out int saved, out int reached, out int ves, string lostOut = null)
        {
            var log = new System.Text.StringBuilder();
            var sw = Stopwatch.StartNew();
            var tb = Serve && sTabs != null ? sTabs : Setup("rungpu.log");
            if (Serve) sTabs = tb;
            ObsFor = new Dictionary<int, int>();
            if (CustomSeeds != null && CustomSeeds.Length != n)
                throw new Exception($"シード配列の長さ {CustomSeeds.Length} がラン数 {n} と合わない");
            var idx = new int[n];
            var snapAt = new int[n];
            int code = -(100 + pauseDepth);
            for (int j = 0; j < n; j++)
            {
                idx[j] = CustomSeeds != null ? CustomSeeds[j] : (SpeedSeed0 + j);
                snapAt[j] = code;
            }
            var snapAtOut = new int[n];
            var snapFTOut = new int[n * 36];
            sNextPrefetchIdx = null;
            var res = RunGpu(tb, idx, snapAt, 8, log, out double gsec, out _, snapAtOut: snapAtOut, snapFTOut: snapFTOut);
            int rsBytes = System.Runtime.CompilerServices.Unsafe.SizeOf<RunSt>();
            var keep = new List<int>(n / 4 + 16);
            var lostSeeds = lostOut != null ? new List<int>(n / 8 + 16) : null;
            reached = 0; ves = 0;
            for (int i = 0; i < n; i++)
            {
                var g = res[i];
                bool wonV = Vesca(g);
                if (wonV) ves++;
                else if (lostSeeds != null && g.end.drv.stop == 0) lostSeeds.Add(idx[i]);
                if (g.end.drv.stop != 0 || snapAtOut[i] != -99) continue;
                reached++;
                if (mode == "lost" && wonV) continue;
                if (mode == "won" && !wonV) continue;
                keep.Add(i);
            }
            if (lostSeeds != null)
            {
                string fullLost = Path.GetFullPath(lostOut);
                Directory.CreateDirectory(Path.GetDirectoryName(fullLost));
                File.WriteAllLines(fullLost, lostSeeds.Select(s => s.ToString()));
            }
            saved = keep.Count;
            string fullOut = Path.GetFullPath(ckptOut);
            Directory.CreateDirectory(Path.GetDirectoryName(fullOut));
            string tmp = fullOut + ".tmp";
            var oneSnap = new RunSt[1];
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(new[] { (byte)'G', (byte)'C', (byte)'K', (byte)'P' });
                bw.Write(1);
                bw.Write(saved);
                bw.Write(rsBytes);
                foreach (int i in keep)
                {
                    bool wonV = Vesca(res[i]);
                    int meta = (wonV ? 1 : 0) | ((pauseDepth & 0xFF) << 8);
                    bw.Write(idx[i]);
                    bw.Write(meta);
                    oneSnap[0] = res[i].snap;
                    fs.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(oneSnap.AsSpan()));
                    fs.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(snapFTOut.AsSpan(i * 36, 36)));
                }
            }
            File.Move(tmp, fullOut, true);
            log.AppendLine($"[ckpt] DUMP_CKPT depth={pauseDepth} mode={mode}: n={n} reached={reached} saved={saved} vesca={ves} ({100.0 * ves / Math.Max(1, n):F2}%) gpu={gsec:F2}s total={sw.Elapsed.TotalSeconds:F2}s");
            Console.Write(log);
        }

        static CkptRec[] LoadCkptBank(string ckptPath)
        {
            string full = Path.GetFullPath(ckptPath);
            long ticks = File.GetLastWriteTimeUtc(full).Ticks;
            if (sCkptCache != null && string.Equals(sCkptCachePath, full, StringComparison.OrdinalIgnoreCase) && sCkptCacheTicks == ticks)
                return sCkptCache;
            int expectRs = System.Runtime.CompilerServices.Unsafe.SizeOf<RunSt>();
            using var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
            using var br = new BinaryReader(fs);
            var mg = br.ReadBytes(4);
            if (mg.Length != 4 || mg[0] != 'G' || mg[1] != 'C' || mg[2] != 'K' || mg[3] != 'P')
                throw new Exception("GCKP でない: " + full);
            int ver = br.ReadInt32(), cnt = br.ReadInt32(), rsBytes = br.ReadInt32();
            if (ver != 1 || rsBytes != expectRs)
                throw new Exception($"GCKP 版/RunStサイズ不一致: ver={ver} rs={rsBytes} (期待 {expectRs})");
            var arr = new CkptRec[cnt];
            var oneSnap = new RunSt[1];
            var snapSpan = System.Runtime.InteropServices.MemoryMarshal.AsBytes(oneSnap.AsSpan());
            for (int i = 0; i < cnt; i++)
            {
                int seed = br.ReadInt32();
                int meta = br.ReadInt32();
                if (fs.Read(snapSpan) != rsBytes) throw new EndOfStreamException("GCKP snap 途中切れ");
                var ft = new int[36];
                var ftSpan = System.Runtime.InteropServices.MemoryMarshal.AsBytes(ft.AsSpan());
                if (fs.Read(ftSpan) != 144) throw new EndOfStreamException("GCKP ft 途中切れ");
                arr[i] = new CkptRec { seed = seed, meta = meta, snap = oneSnap[0], ft = ft };
            }
            sCkptCachePath = full; sCkptCacheTicks = ticks; sCkptCache = arr;
            return arr;
        }

        static void ForkRoll(string ckptPath, string selSpec, int K)
        {
            var log = new System.Text.StringBuilder();
            var sw = Stopwatch.StartNew();
            var tb = Serve && sTabs != null ? sTabs : Setup("rungpu.log");
            if (Serve) sTabs = tb;
            ObsFor = new Dictionary<int, int>();
            var bank = LoadCkptBank(ckptPath);
            if (bank.Length == 0) throw new Exception("空のチェックポイント: " + ckptPath);
            int[] sel;
            if (selSpec == "all")
            {
                sel = Enumerable.Range(0, bank.Length).ToArray();
            }
            else if (selSpec.StartsWith("@"))
            {
                sel = ReadSeedFile(selSpec.Substring(1));
            }
            else
            {
                var sp = selSpec.Split(':');
                int off = int.Parse(sp[0]);
                int cnt = sp.Length >= 2 ? int.Parse(sp[1]) : (bank.Length - off);
                sel = new int[cnt];
                for (int q = 0; q < cnt; q++) sel[q] = (off + q) % bank.Length;
            }
            K = Math.Max(1, K);
            int uCnt = sel.Length, n = uCnt * K;
            var idx = new int[n];
            var initRuns = new RunSt[n];
            var initFT = new int[n * 36];
            int[] br = K > 1 ? new int[n * UltraGpu.BrW] : null;
            for (int j = 0; j < n; j++)
            {
                var rec = bank[sel[j / K]];
                idx[j] = rec.seed;
                RunSt rs = rec.snap;
                if (rs.map.layoutIdx >= 0) rs.map.layoutIdx = j * 6 + (rs.map.layoutIdx % 6);
                rs.drv.navLayout = -1;
                initRuns[j] = rs;
                Array.Copy(rec.ft, 0, initFT, j * 36, 36);
                if (br != null) { br[j * UltraGpu.BrW + UltraGpu.BR_At] = -1; br[j * UltraGpu.BrW + UltraGpu.BR_PSalt] = j % K; }
            }
            sNextPrefetchIdx = null;
            var res = RunGpu(tb, idx, Enumerable.Repeat(-1, n).ToArray(), 8, log, out double gsec, out double csec, br: br, initRuns: initRuns, initFT: initFT);
            if (Environment.GetEnvironmentVariable("GPUSIM_RUNS_OUT") is string ro && ro.Length > 0)
            {
                var sb = new System.Text.StringBuilder("seed\tcopy\tvesca\tdepth\tstopped\trows_hash\n");
                for (int j = 0; j < n; j++)
                {
                    ulong h = 1469598103934665603UL; foreach (int v in res[j].rows) h = (h ^ (uint)v) * 1099511628211UL;
                    sb.Append(idx[j]).Append('\t').Append(j % K).Append('\t').Append(Vesca(res[j]) ? 1 : 0).Append('\t').Append(res[j].end.depth).Append('\t').Append(res[j].end.drv.stop != 0 ? 1 : 0).Append('\t').Append(h.ToString("x16")).Append('\n');
                }
                File.WriteAllText(ro, sb.ToString());
            }
            int ves = 0, stp = 0;
            foreach (var g in res) { if (g.end.drv.stop != 0) stp++; if (Vesca(g)) ves++; }
            log.AppendLine($"[fork]\tn={n}\tu={uCnt}\tK={K}\ttotal={sw.Elapsed.TotalSeconds:F2}\tcompile={csec:F2}\tgpu={gsec:F2}\trps_gpu={n / Math.Max(1e-9, gsec):F1}\tvesca={ves}\tvesca_pct={100.0 * ves / n:F2}\tstopped={stp}");
            Console.Write(log);
        }

        public static int Speed(int n)
        {
            var log = new System.Text.StringBuilder();
            var sw = Stopwatch.StartNew();
            var tb = Serve && sTabs != null ? sTabs : Setup("rungpu.log");
            if (Serve) sTabs = tb;
            double setup = sw.Elapsed.TotalSeconds;
            ObsFor = new Dictionary<int, int>();
            // 同じシードを K 本 (SpeedCopies): シード n/K 個をそれぞれ K 回並べ、 写しごとに手の引き方の乱数だけを変える (同じシードの平均を学習の基準にする)
            int K = Math.Max(1, SpeedCopies);
            if (n % K != 0) throw new Exception($"ラン数 {n} が写しの数 {K} で割り切れない");
            int uCnt = n / K;
            if (CustomSeeds != null && CustomSeeds.Length != uCnt)
                throw new Exception($"シード配列の長さ {CustomSeeds.Length} が必要シード数 {uCnt} (= {n} / {K}) と合わない");
            var idx = new int[n]; int[] br = null;
            if (K > 1) br = new int[n * UltraGpu.BrW];
            for (int j = 0; j < n; j++)
            {
                idx[j] = CustomSeeds != null ? CustomSeeds[j / K] : (SpeedSeed0 + j / K);
                if (br != null) { br[j * UltraGpu.BrW + UltraGpu.BR_At] = -1; br[j * UltraGpu.BrW + UltraGpu.BR_PSalt] = j % K; }
            }
            if (Serve && ServePrefetch)
            {
                if (CustomSeeds != null)
                {
                    if (NextCustomSeeds != null && NextCustomSeeds.Length == uCnt)
                    {
                        var nidx = new int[n];
                        for (int j = 0; j < n; j++) nidx[j] = NextCustomSeeds[j / K];
                        sNextPrefetchIdx = nidx;
                    }
                    else sNextPrefetchIdx = null;
                }
                else
                {
                    int stepSeed = uCnt;
                    var nidx = new int[n];
                    for (int j = 0; j < n; j++) nidx[j] = idx[j] + stepSeed;
                    sNextPrefetchIdx = nidx;
                }
            }
            else sNextPrefetchIdx = null;
            var res = RunGpu(tb, idx, Enumerable.Repeat(-1, n).ToArray(), 8, log, out double gsec, out double csec, br: br);
            double total = sw.Elapsed.TotalSeconds;
            log.AppendLine($"[post] RunGpu を出るまで {total - setup - csec - gsec:F2} 秒 (取り出し・GTRJ の書き出し・後始末を含む)");
            // GPUSIM_RUNS_OUT: ランごとの結果 (シード・写し・ヴェスカ・深さ・止まった) を TSV に (同じシードの対の評価が読む)
            if (Environment.GetEnvironmentVariable("GPUSIM_RUNS_OUT") is string ro && ro.Length > 0)
            {
                var sb = new System.Text.StringBuilder("seed\tcopy\tvesca\tdepth\tstopped\trows_hash\n");
                for (int j = 0; j < n; j++)
                {
                    ulong h = 1469598103934665603UL; foreach (int v in res[j].rows) h = (h ^ (uint)v) * 1099511628211UL;   // 全部の行 (局面・深さ・点・ランの状態の hash) の FNV
                    sb.Append(idx[j]).Append('\t').Append(j % K).Append('\t').Append(Vesca(res[j]) ? 1 : 0).Append('\t').Append(res[j].end.depth).Append('\t').Append(res[j].end.drv.stop != 0 ? 1 : 0).Append('\t').Append(h.ToString("x16")).Append('\n');
                }
                File.WriteAllText(ro, sb.ToString());
            }
            int W = Drv.RowW, ves = 0, stp = 0;
            foreach (var g in res) { if (g.end.drv.stop != 0) stp++; if (Vesca(g)) ves++; }
            // 測る道具 (colab_bench.sh) が拾う 1 行: 準備 (表) → カーネルの読み込み → GPU のラン → 結果の取り出し
            log.AppendLine($"[time]\tn={n}\ttotal={total:F2}\tsetup={setup:F2}\tcompile={csec:F2}\tgpu={gsec:F2}\tpost={total - setup - csec - gsec:F2}\trps_gpu={n / gsec:F1}\trps_total={n / total:F1}\tvesca={ves}\tvesca_pct={100.0 * ves / n:F2}\tstopped={stp}");
            {   // 止まったランの理由 (学習は止まったランで止まる・移す所を探す)
                int shown = 0;
                for (int j = 0; j < n && shown < 200; j++)
                {
                    var e = res[j].end; if (e.drv.stop == 0) continue; shown++;
                    log.AppendLine($"[stop] シード {idx[j]}・写し {j % K}・理由 {e.drv.stop} ({(e.drv.stop >= 0 && e.drv.stop < Drv.StopNames.Length ? Drv.StopNames[e.drv.stop] : "?")})・担当 {e.drv.stopSub} (0x{e.drv.stopSub:x})・局面 {e.drv.stopPhase}・深さ {e.depth}・行 {e.drv.rows}");
                }
            }
            if (Environment.GetEnvironmentVariable("GPUSIM_LOSS") == "1") LossReport(res, log);
            Console.Write(log);
            return 0;
        }

        /// <summary>GPUSIM_LOSS=1: ランの終わり方と、 負けたランが落ちた所 (深さ・戦闘の種類・敵) を数える。</summary>
        static void LossReport(List<GpuRun> res, System.Text.StringBuilder log)
        {
            int W = Drv.RowW, n = res.Count, ves = 0, clr = 0, dead = 0, stop = 0, other = 0;
            var lose = new List<GpuRun>();
            foreach (var g in res)
            {
                bool rift = Vesca(g);
                var e = g.end;
                if (e.drv.stop != 0) stop++; else if (rift) ves++; else if (e.drv.outcome == 1) lose.Add(g); else if (e.drv.outcome == 2) clr++; else if (e.drv.outcome == 3) dead++; else other++;
            }
            log.AppendLine($"[loss] {n} ラン: ヴェスカ撃破 {ves} ({100.0 * ves / n:F2}%)・負け {lose.Count}・撃破なしで終わり {clr}・行き詰まり {dead}・止まった {stop}・その他 {other}");
            string Kind(ref RunSt e)
            {
                int c = e.drv.pcx.ctx;
                if (e.drv.coWon != 0) return "戦闘の外";
                if ((c & PostCombat.CPursuer) != 0) return "追跡者";
                if ((c & PostCombat.CFamiliar) != 0) return "使い魔";
                if ((c & PostCombat.CEvent) != 0) return "イベント戦";
                return ((TileType)e.drv.pcx.nodeType).ToString();
            }
            string Enemy(ref RunSt e) { int k = e.drv.pcx.enemyId - 1; return k >= 0 && k < SimTables.EnemyIds.Length ? SimTables.EnemyIds[k] : "?"; }
            void Table(string title, Func<GpuRun, string> key)
            {
                log.AppendLine($"[loss] {title} (負け数・負けの中の % ・平均の 最大HP・秘宝の数・山札・最後の戦闘のターン)");
                foreach (var gr in lose.GroupBy(key).OrderByDescending(q => q.Count()))
                {
                    var l = gr.ToList();
                    log.AppendLine($"  {gr.Key}: {l.Count}・{100.0 * l.Count / Math.Max(1, lose.Count):F1}%・{l.Average(q => q.end.pmax):F0}・{l.Average(q => q.end.nfx):F1}・{l.Average(q => q.end.deckCount):F1}・{l.Average(q => q.end.drv.coTurns):F1}");
                }
            }
            Table("深さ", g => $"深さ{g.end.depth}");
            Table("深さ × 種類", g => { var e = g.end; return $"深さ{e.depth} {Kind(ref e)}"; });
            Table("深さ × 種類 × 敵", g => { var e = g.end; return $"深さ{e.depth} {Kind(ref e)} {Enemy(ref e)}"; });
            log.AppendLine("[loss] 遭遇 (深さ 敵: 戦闘数・負け・負けの率・全戦闘の平均ターン・負けた戦闘の平均ターン・逃げた) 負けの多い順 40 まで");
            foreach (var kv in Enc.Where(q => q.Value.lose > 0).OrderByDescending(q => q.Value.lose).Take(40))
            {
                var a = kv.Value; int k = kv.Key.enemy - 1; string nm = k >= 0 && k < SimTables.EnemyIds.Length ? SimTables.EnemyIds[k] : "?";
                log.AppendLine($"  深さ{kv.Key.depth} {nm}: {a.n}・{a.lose}・{100.0 * a.lose / a.n:F2}%・{a.turns / (double)a.n:F1}・{a.loseTurns / (double)a.lose:F1}・{a.fled}");
            }
            var ls = new HashSet<GpuRun>(lose); var win = res.Where(g => !ls.Contains(g)).ToList();
            if (win.Count > 0) log.AppendLine($"[loss] 負けでないランの終わり: 平均の 最大HP {win.Average(g => g.end.pmax):F0}・秘宝の数 {win.Average(g => g.end.nfx):F1}・山札 {win.Average(g => g.end.deckCount):F1}");
        }

        public static int Run(string[] args)
        {
            var sw0 = Stopwatch.StartNew();
            var files = args[1].Split(',');
            int max = args.Length > 2 && !args[2].StartsWith("--") ? int.Parse(args[2]) : 0;
            int bi = Array.IndexOf(args, "--budget"); int budget = bi >= 0 ? int.Parse(args[bi + 1]) : 8;
            bool useOracle = Array.IndexOf(args, "--oracle") >= 0;   // 戦闘は本物の結果を差し込む (記録に .full が要る)
            var refs = new List<RunRef.Run>();
            foreach (var f in files) { var l = RunRef.Load(f, out _); if (useOracle) RunRef.LoadFull(f + ".full", l); refs.AddRange(l); }
            refs = refs.OrderBy(r => r.index).ToList();
            int oi = Array.IndexOf(args, "--only");   // --only a,b,lo-hi: 調べるランを絞る (直した後の小さい確かめ)
            if (oi >= 0)
            {
                var keep = new HashSet<int>();
                foreach (var p in args[oi + 1].Split(',')) { var q = p.Split('-'); int lo = int.Parse(q[0]), hi = q.Length > 1 ? int.Parse(q[1]) : lo; for (int x = lo; x <= hi; x++) keep.Add(x); }
                refs = refs.Where(r => keep.Contains(r.index)).ToList();
            }
            if (max > 0 && refs.Count > max) refs = refs.Take(max).ToList();
            var log = new System.Text.StringBuilder();
            var tb = Setup("rungpu.log");
            log.AppendLine($"[run] 準備 {sw0.Elapsed.TotalSeconds:F1} 秒・{refs.Count} ラン (本物の記録 {string.Join(",", files.Select(Path.GetFileName))})");
            Console.Write(log); log.Clear();
            var runIdx = refs.Select(r => r.index).ToArray(); var snapAt = Enumerable.Repeat(-1, runIdx.Length).ToArray();
            ObsFor = new Dictionary<int, int>();
            foreach (var f in files) if (File.Exists(f + ".obs")) foreach (var ln in File.ReadAllLines(f + ".obs")) { var p = ln.Split(' '); ObsFor[int.Parse(p[0])] = ObsEvOf(int.Parse(p[1]) > 0, p[2] == "1"); }
            var g = RunGpu(tb, runIdx, snapAt, budget, log, out double gsec, out double csec, useOracle ? refs : null);
            Console.Write(log);
            var rep = Compare(refs, g, gsec);
            Console.Write(rep);
            string tag = Path.GetFileNameWithoutExtension(files[0]) + (files.Length > 1 ? "+" + (files.Length - 1) : "") + "_" + refs.Count + (useOracle ? "_oracle" : "") + (UMode == 1 ? "_ultra" : UMode == 2 ? "_ultras" : "");
            File.WriteAllText(Path.Combine(Program.Work, "out_run_" + tag + ".txt"), log.ToString() + rep, new System.Text.UTF8Encoding(false));
            return 0;
        }

        /// <summary>行の列・層の到達・ヴェスカの撃破を比べる。</summary>
        static string Compare(List<RunRef.Run> refs, List<GpuRun> g, double gsec)
        {
            int W = RunRef.Run.RowW;
            int full = 0, fullOk = 0, stopped = 0, stopPrefixOk = 0, bad = 0;
            long rowsRef = 0, rowsOk = 0;
            var stopN = new Dictionary<string, int>(); var badN = new Dictionary<string, int>(); var stopAt = new Dictionary<string, int>();
            int refVesca = 0, gpuVesca = 0, depthSame = 0, vescaSame = 0, endSame = 0;
            var refDepth = new Dictionary<int, int>(); var gpuDepth = new Dictionary<int, int>();
            var sb = new System.Text.StringBuilder(); int shown = 0;
            var firstBad = new List<(int run, int row)>(); var stopRuns = new List<string>();
            for (int i = 0; i < refs.Count; i++)
            {
                var r = refs[i]; var q = g[i]; var e = q.end;
                int nr = r.rows.Count / W, ng = q.rows.Length / W;
                rowsRef += nr;
                int k = 0;
                for (; k < nr && k < ng; k++)
                {
                    bool same = true;
                    for (int f = 0; f < W; f++) if (r.rows[k * W + f] != q.rows[k * W + f]) { same = false; break; }
                    if (!same) break;
                }
                rowsOk += k;
                bool isStop = e.drv.stop != 0;
                int gDepth = 0, gVesca = 0; for (int x = 0; x < ng; x++) { gDepth = Math.Max(gDepth, q.rows[x * W + 2]); if (q.rows[x * W + 1] == RunPhase.RiftChoice) gVesca = 1; }
                if (r.vesca != 0) refVesca++;
                if (isStop)
                {
                    stopped++;
                    string sn = StopName(e); Inc(stopN, sn); if (stopRuns.Count < 30) stopRuns.Add($"{r.index}:{k}");
                    if (k == ng) { stopPrefixOk++; Inc(stopAt, $"{PN(e.drv.stopPhase)}"); }
                    else { Inc(badN, $"止まる前に食い違い: 行 {k} {(k < nr ? PN(r.rows[k * W]) + ">" + PN(r.rows[k * W + 1]) : "(本物は終わり)")} / GPU {PN(q.rows[k * W]) + ">" + PN(q.rows[k * W + 1])}"); firstBad.Add((r.index, k)); }
                    continue;
                }
                full++;
                Inc(refDepth, r.depthMax); Inc(gpuDepth, gDepth);
                if (gVesca != 0) gpuVesca++;
                if (gDepth == r.depthMax) depthSame++;
                if (gVesca == r.vesca) vescaSame++;
                if (k == nr && k == ng) { fullOk++; if ((e.drv.outcome == 2) == (r.outcome != (int)AutoRunner.Outcome.GameOver)) endSame++; continue; }
                bad++;
                string where = k < nr && k < ng ? $"行 {k} 本物 {PN(r.rows[k * W])}>{PN(r.rows[k * W + 1])} GPU {PN(q.rows[k * W])}>{PN(q.rows[k * W + 1])}" : k >= ng ? $"GPU の行が {ng} で終わった (本物 {nr}・GPU の終わり {e.drv.outcome})" : $"本物の行が {nr} で終わった (GPU {ng})";
                string fld = "";
                if (k < nr && k < ng) { var l = new List<string>(); string[] fn = { "前", "今", "深さ", "点", "hash", "hash" }; for (int f = 0; f < W - 1; f++) if (r.rows[k * W + f] != q.rows[k * W + f]) l.Add(fn[f]); fld = string.Join("+", l.Distinct()); }
                Inc(badN, (k < nr ? PN(r.rows[k * W]) + ">" + PN(r.rows[k * W + 1]) : "終わり") + " : " + fld);
                firstBad.Add((r.index, k));
                if (shown++ < 15) sb.AppendLine($"  ラン {r.index}: {where} ({fld})");
            }
            var o = new System.Text.StringBuilder();
            o.AppendLine($"[run] {refs.Count} ラン: 最後まで回った {full} (行の列が全部一致 {fullOk}・食い違い {bad})・止まった {stopped} (止まるまで一致 {stopPrefixOk}・止まる前に食い違い {stopped - stopPrefixOk})");
            o.AppendLine($"  行: 本物 {rowsRef}・頭から一致 {rowsOk} ({100.0 * rowsOk / Math.Max(1, rowsRef):F1}%)");
            o.AppendLine($"  最後まで回ったランの 層の到達の一致 {depthSame}/{full}・ヴェスカの撃破の一致 {vescaSame}/{full}・終わりの一致 (行が全部一致したランの中) {endSame}/{fullOk}");
            o.AppendLine($"  ヴェスカの撃破: 本物 {refVesca}/{refs.Count} ({100.0 * refVesca / Math.Max(1, refs.Count):F1}%)・GPU (最後まで回ったラン) {gpuVesca}/{full}");
            o.AppendLine("  深さの最大 (最後まで回ったラン): 本物 " + string.Join(" ", refDepth.OrderBy(x => x.Key).Select(x => $"{x.Key}={x.Value}")) + " / GPU " + string.Join(" ", gpuDepth.OrderBy(x => x.Key).Select(x => $"{x.Key}={x.Value}")));
            o.AppendLine("  止まった理由: " + string.Join(" / ", stopN.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}")));
            o.AppendLine("  止まったラン (ラン:一致した行の数): " + string.Join(" ", stopRuns));
            o.AppendLine("  止まった局面 (止まるまで一致したラン): " + string.Join(" / ", stopAt.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}")));
            o.AppendLine("  最初の食い違いの種類: " + string.Join(" / ", badN.OrderByDescending(x => x.Value).Take(30).Select(x => $"{x.Key}={x.Value}")));
            o.AppendLine("  最初の食い違い (ラン:行): " + string.Join(" ", firstBad.Take(30).Select(x => $"{x.run}:{x.row}")));
            o.Append(sb);
            return o.ToString();
        }

        // =====================================================================
        //  --run-diff <ラン番号> [行]: 最初の食い違いの行の RunSt を本物と比べる
        // =====================================================================
        public static int Diff(string[] args)
        {
            // ラン番号はカンマ区切りで複数 (1 回の読み込みでまとめて調べる)・行の指定は 1 ランの時だけ
            var runList = args[1].Split(',').Select(int.Parse).ToArray();
            int row0 = runList.Length == 1 && args.Length > 2 && !args[2].StartsWith("--") ? int.Parse(args[2]) : -1;
            var procs = new List<Process>();
            foreach (int run in runList)
            {
                string f = Path.Combine(Program.Work, $"diff_{run}{(UMode == 1 ? "_u" : UMode == 2 ? "_us" : "")}.bin");
                if (File.Exists(f + ".full")) continue;
                while (procs.Count(p => !p.HasExited) >= 22) System.Threading.Thread.Sleep(200);   // 本物の側は 22 本まで
                var psi = new ProcessStartInfo(Environment.ProcessPath, $"--run-ref {run} 1 \"{f}\" --full" + (UMode != 0 ? $" --bot {(UMode == 1 ? "ultra" : "ultra-sample")} --weights \"{UWeights}\"" : "")) { UseShellExecute = false, RedirectStandardOutput = true }; psi.Environment["GPUSIM_NAVIN"] = "1";
                var p = Process.Start(psi); p.OutputDataReceived += (_, __) => { }; p.BeginOutputReadLine(); procs.Add(p);
            }
            foreach (var p in procs) { p.WaitForExit(); if (p.ExitCode != 0) throw new Exception("本物の記録を取れなかった"); }
            var refs = new List<RunRef.Run>();
            foreach (int run in runList) { string f = Path.Combine(Program.Work, $"diff_{run}{(UMode == 1 ? "_u" : UMode == 2 ? "_us" : "")}.bin"); var l = RunRef.Load(f, out _); RunRef.LoadFull(f + ".full", l); refs.Add(l[0]); }
            var log = new System.Text.StringBuilder();
            var tb = Setup("rundiff_" + runList[0] + (runList.Length > 1 ? "+" + (runList.Length - 1) : "") + ".log");
            int bi = Array.IndexOf(args, "--budget"); int budget = bi >= 0 ? int.Parse(args[bi + 1]) : 8;
            var orc = Array.IndexOf(args, "--oracle") >= 0 ? refs : null;
            ObsFor = new Dictionary<int, int>();
            foreach (int run in runList) { string f = Path.Combine(Program.Work, $"diff_{run}{(UMode == 1 ? "_u" : UMode == 2 ? "_us" : "")}.bin.obs"); if (File.Exists(f)) foreach (var ln in File.ReadAllLines(f)) { var p = ln.Split(' '); ObsFor[int.Parse(p[0])] = ObsEvOf(int.Parse(p[1]) > 0, p[2] == "1"); } }
            int W = RunRef.Run.RowW;
            var rowAt = Enumerable.Repeat(row0, runList.Length).ToArray();
            // まず行を回して最初の食い違いを探す (行の指定が無ければ)
            var g = RunGpu(tb, runList, rowAt, budget, log, out _, out _, orc);
            var outAll = new System.Text.StringBuilder();
            if (row0 < 0)
            {
                bool any = false;
                for (int x = 0; x < runList.Length; x++)
                {
                    var r = refs[x]; int nr = r.rows.Count / W, ng = g[x].rows.Length / W, k = 0;
                    for (; k < nr && k < ng; k++) { bool same = true; for (int q = 0; q < W; q++) if (r.rows[k * W + q] != g[x].rows[k * W + q]) same = false; if (!same) break; }
                    if (k >= ng) { rowAt[x] = -1; outAll.AppendLine($"[diff] ラン {runList[x]}: GPU の {ng} 行は全部一致 (本物 {nr} 行)・GPU の終わり: " + (g[x].end.drv.stop != 0 ? StopName(g[x].end) : "終わり " + g[x].end.drv.outcome)); }
                    else { rowAt[x] = k; any = true; }
                }
                if (any) g = RunGpu(tb, runList, rowAt, budget, log, out _, out _, orc);
            }
            Console.Write(log); Console.Write(outAll);
            for (int x = 0; x < runList.Length; x++) if (rowAt[x] >= 0) DiffOne(runList[x], rowAt[x], refs[x], g[x], log.ToString());
            return 0;
        }

        static void DiffOne(int run, int row, RunRef.Run r, GpuRun gx, string log)
        {
            var g = new[] { gx };
            int W = RunRef.Run.RowW; int nr = r.rows.Count / W, ng = g[0].rows.Length / W;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"[diff] ラン {run} 行 {row}: 本物 {(row < nr ? PN(r.rows[row * W]) + ">" + PN(r.rows[row * W + 1]) + $" 深さ {r.rows[row * W + 2]} 点 {r.rows[row * W + 3]} tag {r.tags[row]}" : "-")}");
            sb.AppendLine($"        GPU  {(row < ng ? PN(g[0].rows[row * W]) + ">" + PN(g[0].rows[row * W + 1]) + $" 深さ {g[0].rows[row * W + 2]} 点 {g[0].rows[row * W + 3]}" : "-")}  (GPU の行 {ng}・終わり: {(gx.end.drv.stop != 0 ? StopName(gx.end) : "終わり " + gx.end.drv.outcome)})");
            for (int k = Math.Max(0, row - 4); k < row; k++) sb.AppendLine($"  前の行 {k}: {PN(r.rows[k * W])}>{PN(r.rows[k * W + 1])} 点 {r.rows[k * W + 3]} tag {r.tags[k]}");
            if (row < nr && row < ng)
            {
                var a = r.snaps[row]; var b = g[0].snap;
                sb.AppendLine("  Compare: " + (RunRefHarness.Compare(in a, in b) ?? "一致"));
                sb.AppendLine($"  GPU の最後の航行の入力 nav={b.drv.nEsc:R},{b.drv.nFN:R},{b.drv.nFE:R},{b.drv.nToil},{b.drv.nHit},{b.drv.nDanger:R},{b.drv.instB},{b.drv.instE},{b.drv.instP},{b.drv.instEsc}");
                var m = b.drv.evm; sb.AppendLine($"  GPU の最後の evm={m.flags},{m.etaTurns},{m.etaWho},{m.hopsFoe},{m.toGoal},{m.supplies},{m.reveal},{m.scout}");
                var l = new List<string>(); DiffFields("", typeof(RunSt), a, b, l, 0);
                sb.AppendLine("  欄の違い (本物 / GPU・drv と行に関係ない欄を除く): " + string.Join("  ", l.Take(80)));
                if (row > 0) { var l2 = new List<string>(); DiffFields("", typeof(RunSt), r.snaps[row - 1], a, l2, 0); sb.AppendLine("  本物の前の行からの変化 (前 / 今): " + string.Join("  ", l2.Take(60))); }
            }
            if (g[0].rowx != null)
                for (int k = 0; k < Math.Min(nr, ng); k++)
                {
                    int ti = r.tags[k].IndexOf(";nav="); if (ti < 0) continue;
                    var pv = r.tags[k].Substring(ti + 5).Split(';')[0].Split(','); if (pv.Length < 10) continue;
                    string rv = $"{pv[6]},{pv[7]},{pv[8]},{pv[9]}", gv = $"{g[0].rowx[k * 4]},{g[0].rowx[k * 4 + 1]},{g[0].rowx[k * 4 + 2]},{g[0].rowx[k * 4 + 3]}";
                    if (rv != gv) { sb.AppendLine($"  不安定化の通算 (戦闘,精鋭,番人,エスカレーション) が最初に違う行 {k} {PN(r.rows[k * W])}>{PN(r.rows[k * W + 1])}: 本物 {rv} / GPU {gv} (本物は前の航行の 1 手の時点)"); break; }
                }
            Console.Write(sb);
            File.WriteAllText(Path.Combine(Program.Work, $"out_diff_{run}.txt"), log + sb, new System.Text.UTF8Encoding(false));
        }

        static readonly HashSet<string> SkipF = new HashSet<string> { "drv", "cmb", "post" };
        static void DiffFields(string pre, Type t, object a, object b, List<string> o, int depth)
        {
            foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public))
            {
                if (depth == 0 && SkipF.Contains(f.Name)) continue;
                object x = f.GetValue(a), y = f.GetValue(b);
                if (f.FieldType.IsValueType && !f.FieldType.IsPrimitive && !f.FieldType.IsEnum && depth < 3) { DiffFields(pre + f.Name + ".", f.FieldType, x, y, o, depth + 1); continue; }
                if (!Equals(x, y)) o.Add($"{pre}{f.Name}={Fmt(x)}/{Fmt(y)}");
            }
        }
        static string Fmt(object v) => v is ulong u ? u.ToString("X") : v is float fl ? fl.ToString("R") : v?.ToString() ?? "null";
    }
}
