// GPU 版の段取り 1〜2 の入口。
//   GpuSim --ref <戦闘数>             本物だけ回して速さを測る (1 スレッド)
//   GpuSim --verify <戦闘数>          本物と CPU の写し (SimCombat) と GPU を同じシードで回し、 最初の食い違いを出す
//   GpuSim --bench <戦闘数>           GPU の 1 秒あたりの戦闘数 (--chunk <戦闘数> = 1 回の起動の大きさ。 手元の Windows は 1 回が 2 秒を超えるとドライバーがリセットされる)
//   GpuSim --verify-int <戦闘数>      patches を当てた本物 (GameRoot=work\ref_int でビルド) と GPU の整数の式 (mode 1) を突き合わせる
//   GpuSim --rounding <戦闘数>        丸めを整数の式 (patches の案) にした時に結果が変わる戦闘の数 (GPU の mode 0 と 1 で数える)
//   どれにも --super (本物の Super の配線) と --items bleed (出血の軸の秘宝を戦闘ごとに 1〜3 個・Loadout の式) を付けられる
//   --enemies <組> で回す敵を選ぶ (base = 既定の 13 種 / L1・L3・L5・L6 = その層の雑魚とエリート / normal = 移した敵の全部 / id,id,…)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace GpuSim
{
    public static class Program
    {
        public const ulong MasterSeed = 20261128UL;
        static string FindDefaultWorkDir()
        {
            string cur = AppContext.BaseDirectory;
            for (int d = 0; d <= 4 && !string.IsNullOrEmpty(cur); d++)
            {
                if (File.Exists(Path.Combine(cur, "GpuSim.csproj"))) return Path.Combine(cur, "work");
                cur = Path.GetDirectoryName(cur.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            }
            return Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "work");
        }
        internal static string DefaultWork => FindDefaultWorkDir();
        /// <summary>書き出しの場所 (既定 sim/work)。 環境変数 GPUSIM_WORK で変えられる (突き合わせを並べて回す時に ref.log・網羅の書き出しをぶつけない)。</summary>
        public static string Work => Environment.GetEnvironmentVariable("GPUSIM_WORK") is string w && w.Length > 0 ? w : FindDefaultWorkDir();

        public static int Main(string[] args)
        {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            // Linux (Colab・WSL): 直に呼ぶ CUDA の口 (DllImport "nvcuda" = 登録の数の上限・PTX の調べ) を libcuda.so.1 へ向ける
            if (!OperatingSystem.IsWindows())
                System.Runtime.InteropServices.NativeLibrary.SetDllImportResolver(typeof(Program).Assembly,
                    (name, asm, path) => name == "nvcuda" ? System.Runtime.InteropServices.NativeLibrary.Load("libcuda.so.1") : IntPtr.Zero);
            Directory.CreateDirectory(Work);
            string mode = args.Length > 0 ? args[0] : "--verify";
            // 段取り 5 (F): 1 ラン通しの本物の記録は戦闘 1 つの準備 (RefHarness.Init) を通さない
            if (mode == "--run-ref" || mode == "--run-speed" || mode == "--run-gpu" || mode == "--run-diff" || mode == "--branch" || mode == "--build-maps" || mode == "--diag-balance" || mode == "--diag-deep" || mode == "--probe-lost") RunDriver.ParseBot(args);
            if (mode == "--diag-balance") return RunDriver.DiagBalance(args);
            if (mode == "--diag-deep") return RunDriver.DiagDeep(args);
            if (mode == "--probe-lost") return RunDriver.ProbeLost(args);
            if (mode == "--build-maps") return args.Length >= 2 && args[1] == "--loop" ? RunDriver.BuildMapsWorkerLoop() : RunDriver.BuildMapsWorker(args[1], args[2]);   // 地図だけ (RunDriver.BuildMaps が並べて起動する / --loop 常駐ワーカー)
            if (mode == "--branch") return RunDriver.Branch(args);   // 分岐の先読みの診断 (BranchDiag.cs)   // [まとめ 9] --bot super|ultra|ultra-sample・--weights・--gtrj-out
            if (mode == "--run-ref") { RunRef.Full = Array.IndexOf(args, "--full") >= 0; return RunRef.Record(ulong.Parse(args[1]), int.Parse(args[2]), args[3]); }
            if (mode == "--verify-bots") return BotVerify.Run(int.Parse(args[1]));
            if (mode == "--verify-run-shop") return ShopBotVerify.Run(args);   // [F-shop]
            if (mode == "--verify-ev") return EventRoomVerify.Run(args[1], args.Length > 2 ? int.Parse(args[2]) : 0);   // [F-ev] イベントの部屋の区切りの突き合わせ
            if (mode == "--verify-tile") return TileVerify.Run(args[1], args.Length > 2 ? int.Parse(args[2]) : 0);   // [F-tile] 小部屋・ランの始まり・層の入り・点の起動の区切りの突き合わせ
            if (mode == "--verify-post") return PostVerify.Run(args[1], args.Length > 2 ? int.Parse(args[2]) : 0);   // [F-post] 戦闘の後の区切りの突き合わせ
            if (mode == "--run-speed") { int s0 = Array.IndexOf(args, "--seed0"); if (s0 >= 0) RunDriver.SpeedSeed0 = int.Parse(args[s0 + 1]); int cp = Array.IndexOf(args, "--copies"); if (cp >= 0) RunDriver.SpeedCopies = int.Parse(args[cp + 1]);
                // --repeat R: 常駐 (学習と同じ・カーネルと CUDA の文脈を持ち続ける) で R 回続けて回す。 2 回目からが学習の 1 回の更新の速さ
                int rp = Array.IndexOf(args, "--repeat"); int rep = rp >= 0 ? int.Parse(args[rp + 1]) : 1;
                if (rep > 1) RunDriver.Serve = true;
                int nn = int.Parse(args[1]);
                for (int r = 0; r < rep; r++) { RunDriver.ServePrefetch = r + 1 < rep; RunDriver.Speed(nn); RunDriver.SpeedSeed0 += nn / Math.Max(1, RunDriver.SpeedCopies); }
                RunDriver.WaitPrefetch();
                return 0; }   // [まとめ 8] 速さだけ (照合なし)
            if (mode == "--serve")
            {
                int di = Array.IndexOf(args, "--difficulty");
                if (di >= 0 && di + 1 < args.Length) RunDriver.SetDiffSpec(args[di + 1]);
                return RunDriver.ServeLoop();   // [常駐] 学習の駆動から 1 行ずつ「ROLL …」を受けて GTRJ を書く
            }
            if (mode == "--run-gpu") return RunDriver.Run(args);   // [F-run] 1 ラン通しを GPU で回して本物の記録と比べる
            if (mode == "--run-diff") return RunDriver.Diff(args);   // [F-run] 1 ランの最初の食い違いの行の RunSt を比べる
            if (mode == "--run-ref-show")return RunRef.Show(args[1], args.Length > 2 ? int.Parse(args[2]) : -1);
            if (mode == "--verify-run-combat") return CmbVerify.Run(args[1], args.Length > 2 ? int.Parse(args[2]) : 0);   // [F-cmb]
            if (mode == "--cmb-scan") { RunRef.InitReal(Path.Combine(Work, "cmbscan.log")); return CmbVerify.Scan(args[1]); }   // [F-cmb]
            if (mode == "--ptx-cmb") return PtxDiag.RunCmb();
            int n = args.Length > 1 && int.TryParse(args[1], out int parsedN) ? parsedN : 10000;
            RefHarness.Super = Gpu.Super = Array.IndexOf(args, "--super") >= 0;   // 段取り 3: 本物の Super の配線で回す
            RefSuper.NoReroll = Array.IndexOf(args, "--noreroll") >= 0;        // 第 4 波: 振り直さない (第 3 波までの突き合わせ)
            RefSuper.CollectUs = Array.IndexOf(args, "--us") >= 0;              // 候補ごとの効用もビットで比べる (重い)
            int itm = Array.IndexOf(args, "--items"); if (itm >= 0) SimTables.ItemAxis = args[itm + 1];   // 段取り 4a: 持たせる秘宝の軸 (bleed)
            int dk = Array.IndexOf(args, "--deck"); if (dk >= 0) AxTerm.Mode = args[dk + 1] == "term++" ? 4 : args[dk + 1] == "term+" ? 2 : args[dk + 1] == "term" ? 1 : throw new Exception("--deck は term か term+ か term++");   // [rest-d] term++ = 山札 17〜25 枚
   // 第 3 波: 秘宝の組 (--items) と基本でない札を同時に持たせる
            int lch = Array.IndexOf(args, "--launch"); if (lch >= 0) Bench.Target = double.Parse(args[lch + 1], System.Globalization.CultureInfo.InvariantCulture);   // 1 回の起動の目安の秒 (D5'・既定 0.1)
            int bts = Array.IndexOf(args, "--battles"); if (bts >= 0) RestATables.BattlesMax = int.Parse(args[bts + 1]);   // [rest-a] 戦闘ごとに run.totalBattles = 0〜N (〈審判の炎〉の罪)
            int stm = Array.IndexOf(args, "--storm"); if (stm >= 0) RestATables.StormMax = int.Parse(args[stm + 1]);       // [rest-a] 戦闘ごとに嵐の段 0〜N と居る点 (〈気圧計のペンダント〉・敵の〈嵐〉)
            int cns = Array.IndexOf(args, "--cons"); if (cns >= 0) RestBTables.ConsMode = args[cns + 1] == "mix" ? 1 : args[cns + 1] == "mix+" ? 2 : args[cns + 1] == "heal" ? 3 : args[cns + 1] == "pain" ? 4 : args[cns + 1] == "tac" ? 5 : args[cns + 1] == "tac+" ? 6 : throw new Exception("--cons は mix・mix+・heal・pain・tac・tac+");   // [F-tac] tac = mix + 戦術の消耗品 0〜3・tac+ = mix+ + 1〜4
            RestBTables.Hp1 = Array.IndexOf(args, "--hp1") >= 0;   // [rest-b] 戦闘の 1/4 を HP 1 で始める   // [rest-b] 戦闘ごとに消耗品を持たせる
            int fst = Array.IndexOf(args, "--first"); if (fst >= 0) Verify.First = int.Parse(args[fst + 1]);   // [診断] 突き合わせを戦闘 N から
            int ens = Array.IndexOf(args, "--enemies"); if (ens >= 0) SimTables.EnemySet = args[ens + 1];   // 第 2 波: 回す敵の組 (base / L1・L3・L5・L6 / normal / id,id,…)
            int wps = Array.IndexOf(args, "--weapons"); if (wps >= 0) AxWeapon.WeaponSet = args[wps + 1];   // 第 3 波: 回す武器 (all = 13 品 / id,id,…・無し = 武器なし)
            int chk = Array.IndexOf(args, "--chunk"); if (chk >= 0) Bench.Chunk = int.Parse(args[chk + 1]);   // --bench の 1 回の起動の戦闘数 (無ければ手元の既定・Bench.Chunk)
            SimTables.Diag = mode == "--verify";   // 品の網羅を数えるのは突き合わせの時だけ
            var sw = Stopwatch.StartNew();
            RefHarness.Init(Path.Combine(Work, "ref.log"));
            int hpa = Array.IndexOf(args, "--hp"); if (hpa >= 0) GameLoop.GameManager.Instance.Run.playerMaxHP = int.Parse(args[hpa + 1]);   // 第 2 波: 突き合わせだけの最大 HP (長い戦闘で働く敵のパッシブを通す・本物と GPU の両方に同じ値)
            // 第 3 波 (役): 賽 (--die DieIds の定数名か items.json の賽の id) と出目の数 (--dice)。 突き合わせだけの持たせ方 (本物と GPU の両方に同じ値)
            AxDieTables.Args(args, GameLoop.GameManager.Instance.Run);   // [rest-c] --die・--helpless (〈無力感〉)・--hdice N (挑戦カード〈重い賽〉の段)・--spark N (種火・役)・--sparkdeck N (種火・山札)
            CxTables.Args(args, GameLoop.GameManager.Instance.Run);   // --timed (時限の効果)・--meta (整備盤)・--flaws (門の欠け)   // [F-cx]
            int dca = Array.IndexOf(args, "--dice"); if (dca >= 0) RefHarness.DiceCount = int.Parse(args[dca + 1]);
            SimTables.Build();
            Console.WriteLine($"起動 {sw.Elapsed.TotalSeconds:F1} 秒・敵 {SimTables.EnemyIds.Length} 種: {string.Join(" ", SimTables.EnemyIds)}・賽 {GameLoop.EquippedDie.IdOf(GameLoop.GameManager.Instance.Run)} (面 {SimTables.T[TI.FaceCount]}・出目 {SimTables.T[TI.DiceCount]})");
            switch (mode)
            {
                case "--ref": return RefOnly(n);
                case "--verify": return Verify.Run(n, 0);
                case "--verify-int": return Verify.Run(n, 1);
                case "--bench": return Bench.Run(n);
                case "--ptx-uwarp": return PtxDiag.RunUwarp();   // [uwarp]
                case "--ptx": return PtxDiag.Run();   // [診断] PTX とレジスタ数 (PtxDiag.cs)
                case "--verify-run-a": return RunVerify.VerifyA(n);
                case "--verify-run-b": return MapVerify.VerifyB(n);
                case "--verify-run-c": return ShopVerify.VerifyC(n, MasterSeed);
                case "--nav-arr": return NavVerify.ArrTest();
                case "--nav-gain": return NavVerify.GainTest(n);
                case "--nav-exp": return NavVerify.ExpTest(n);
                case "--verify-run-e": return NavVerify.VerifyE(n, args);
                case "--nav-ref": return NavVerify.RefOnly(n, int.Parse(args[2]), args[3]);
                case "--verify-run-e-files": return NavVerify.VerifyFiles(args[1..]);
                case "--verify-run-d": return EventVerify.VerifyD(n, MasterSeed);
                case "--ultra-math": return UltraVerify.MathTest(n);
                case "--verify-ultra":
                {
                    int wa = Array.IndexOf(args, "--weights");
                    string wp = wa >= 0 ? args[wa + 1] : @"C:\Users\kumod\My project\Captures\rl\build_main\Resources\rl_macro_ultra_max.bytes";
                    int ga = Array.IndexOf(args, "--gtrj-out");
                    string gp = ga >= 0 ? args[ga + 1] : "";
                    return UltraVerify.VerifyAll(n, wp, gp);
                }
                case "--rounding": return Verify.Rounding(n);
                case "--fields":
                    RefHarness.Super = true; RefSuper.CollectFields = true;
                    for (int c = 0; c < n; c++) RefHarness.RunCombat(MasterSeed, c, EnemyOf(c), null);
                    using (var w = new StreamWriter(Path.Combine(Work, "fields.txt")))
                        foreach (var kv in RefSuper.Fields) w.WriteLine(kv.Key + " = " + string.Join(" | ", kv.Value));
                    Console.WriteLine("欄の数 " + RefSuper.Fields.Count);
                    return 0;
                case "--dump":
                    RefHarness.Super = true; RefSuper.Dump = true;
                    for (int c = 0; c < n; c++) { RefSuper.DumpText.AppendLine($"######## 戦闘 {c} ({EnemyOf(c)})"); RefHarness.RunCombat(MasterSeed, c, EnemyOf(c), new List<int[]>()); }
                    File.WriteAllText(Path.Combine(Work, "dump.txt"), RefSuper.DumpText.ToString());
                    return 0;
            }
            Console.Error.WriteLine("usage: GpuSim --ref|--verify|--bench|--rounding <n>");
            return 64;
        }

        public static string EnemyOf(int c) => SimTables.EnemyIds[c % SimTables.EnemyStarts];   // 第 4 波: 始める敵の数 (vesca1 = 段 1 だけ)

        static int RefOnly(int n)
        {
            var sw = Stopwatch.StartNew();
            int wins = 0; long turns = 0;
            for (int c = 0; c < n; c++)
            {
                var o = RefHarness.RunCombat(MasterSeed, c, EnemyOf(c), null);
                wins += o.win; turns += o.turns;
            }
            double s = sw.Elapsed.TotalSeconds;
            Console.WriteLine($"本物: {n} 戦闘 {s:F2} 秒 = {n / s:F0} 戦闘/秒 (1 スレッド)・勝ち {wins}・平均 {turns / (double)n:F1} ターン"
                              + $"・振り直しの方策 {RefSuper.RerollCalls} 回 (振る {RefSuper.RerollYes}・大事なターン {RefSuper.RerollKeyCalls})");
            return 0;
        }
    }
}
