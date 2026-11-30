// GPU の起動・突き合わせ (Verify)・速さ (Bench)。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using ILGPU;
using ILGPU.Runtime;
using ILGPU.Runtime.Cuda;

namespace GpuSim
{
    public static class Gpu
    {
        static Context _ctx;
        static Accelerator _acc;
        static Action<Index1D, ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<int>, ulong, int, int, int, int> _k;
        static MemoryBuffer1D<int, Stride1D.Dense> _t, _out, _trace, _dbg;
        static Action<KernelConfig, ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<int>, ArrayView<int>, ulong, int, int, int, int> _ks;
        /// <summary>true = 段取り 3 (Super の配線・1 戦闘 = 1 ワープ)。</summary>
        public static bool Super;
        public static int[] LastDbg;
        static MemoryBuffer1D<ulong, Stride1D.Dense> _kk;
        public static string Name;
        public static Accelerator Acc => _acc;
        /// <summary>候補ごとの効用の書き出し: 1 ターンの幅 (候補の数) とターン数 (SimTables が T に入れた値)。</summary>
        public static int DbgStride => SimTables.T[TI.DbgStride];
        public static int DbgTurns => SimTables.T[TI.DbgTurns];

        /// <summary>ILGPU の設定はここ 1 か所。 **最適化は O1 (O2 にしない)**: O2 の CodePlacement (Aggressive) は副作用のある値も動かし、 メモリに置いた構造体
        /// (インラインにしない関数へ ref で渡す St) の load を同じ欄への store の後ろへ動かす (PTX で確かめた・シールドの組が 1% 食い違う・PORTING §8)。</summary>
        public static Context NewContext() { FX.RoundNearest(); return Context.Create(b => b.Cuda().Optimize(OptimizationLevel.O1)); }   // float の mul / add / sub は .rn (FX.cs)

        public static void Init()
        {
            if (_acc != null) return;
            _ctx = NewContext();
            Device dev = null;
            foreach (var d in _ctx) if (d.AcceleratorType == AcceleratorType.Cuda) dev = d;
            if (dev == null) throw new Exception("CUDA の装置が無い");
            Name = dev.Name;
            _acc = dev.CreateAccelerator(_ctx);
            // 使う方のカーネルだけ読み込む (読み込みの時間を短く)。 端子の流れ (AxTerm.Mode) は別のカーネル (SimKernel.KernelSuperTerm の注)
            if (!Super) _k = _acc.LoadAutoGroupedStreamKernel<Index1D, ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<int>, ulong, int, int, int, int>(SimKernel.Kernel);
            else
            {
                _ks = _acc.LoadStreamKernel<ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<int>, ArrayView<int>, ulong, int, int, int, int>(AxTerm.Mode != 0 ? SimKernel.KernelSuperTerm : SimKernel.KernelSuper);
                if (Environment.GetEnvironmentVariable("GPUSIM_MAXREG") is string mr && mr.Length > 0) MaxRegs = int.Parse(mr);   // [診断] 上限を変えて測る (0 = 付けない)
                if (MaxRegs > 0) LimitRegisters(_ks, MaxRegs);
            }
            _t = _acc.Allocate1D(SimTables.T);
            _kk = _acc.Allocate1D(SimTables.K);
        }

        /// <summary>Super のカーネルの 1 本あたりのレジスタの上限 (ドライバーの JIT の CU_JIT_MAX_REGISTERS = ptxas の --maxrregcount)。 0 = 付けない。
        /// このカーネルは「SM に同時に載るワープの数」で速さが決まる (載る数を半分にすると速さは 6 割・PORTING §8-2)。 載る数 = SM のレジスタ 65,536 ÷ (1 本のレジスタ × 32)。
        /// 上限なしでは 145 本使って 13〜14 ワープ、 80 本なら 24 ワープ (群 = 1 ワープなので、 SM に載る群の上限 24 で頭打ち)。 溢れた値はスタックへ行くが、 載る数の方が効く。
        /// 80 は RTX 4080 で測って決めた値 (72〜96 が同じくらい・64 以下は遅くなる)。 ほかの GPU では GPUSIM_MAXREG で測り直す。 結果は変わらない (同じ PTX)。</summary>
        public static int MaxRegs = 80;

        /// <summary>読み込んだカーネルを、 同じ PTX のままレジスタの上限つきで JIT し直して差し替える。 ILGPU 1.5.3 には JIT の指定を渡す口が無いので、
        /// CudaKernel の private の欄 (modulePtr・functionPtr) を書き換える。 欄が無ければ止まる (ILGPU の版を上げる時はここを見直す)。</summary>
        public static void LimitRegisters(Delegate launcher, int maxRegs)
        {
            const System.Reflection.BindingFlags fl = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            if (!launcher.TryGetKernel(out Kernel k) || !(k.CompiledKernel is ILGPU.Backends.PTX.PTXCompiledKernel ck)) throw new Exception("カーネルの実体が取れない (Gpu.LimitRegisters)");
            var fm = k.GetType().GetField("modulePtr", fl); var ff = k.GetType().GetField("functionPtr", fl);
            if (fm == null || ff == null) throw new Exception("ILGPU の CudaKernel の欄が見つからない (Gpu.LimitRegisters・ILGPU の版を確かめる)");
            var img = Encoding.ASCII.GetBytes(ck.PTXAssembly + (char)0);
            int e = cuModuleLoadDataEx(out IntPtr mod, img, 1, new[] { 0 /* CU_JIT_MAX_REGISTERS */ }, new[] { (IntPtr)maxRegs });
            if (e != 0) throw new Exception("レジスタの上限つきの JIT に失敗: CUDA の誤り " + e);
            e = cuModuleGetFunction(out IntPtr fn, mod, ck.Name);
            if (e != 0) throw new Exception("JIT し直したカーネルの入口が取れない: CUDA の誤り " + e);
            cuModuleUnload((IntPtr)fm.GetValue(k));   // ILGPU が読み込んだ方は捨てる (k の Dispose は差し替えた方を捨てる)
            fm.SetValue(k, mod); ff.SetValue(k, fn);
        }
        /// <summary>[計測] 読み込んだカーネルのレジスターの数・静的な共有メモリー・局所メモリー (B)・群の大きさ block で SM に同時に載る群の数。</summary>
        public static (int regs, int shared, int local, int blocksPerSm) KernelInfo(Delegate launcher, int block)
        {
            const System.Reflection.BindingFlags fl = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            if (!launcher.TryGetKernel(out Kernel k)) return (-1, -1, -1, -1);
            var ff = k.GetType().GetField("functionPtr", fl); if (ff == null) return (-1, -1, -1, -1);
            var fn = (IntPtr)ff.GetValue(k);
            cuFuncGetAttribute(out int regs, 4 /* NUM_REGS */, fn); cuFuncGetAttribute(out int sh, 1 /* SHARED_SIZE_BYTES */, fn); cuFuncGetAttribute(out int loc, 3 /* LOCAL_SIZE_BYTES */, fn);
            cuOccupancyMaxActiveBlocksPerMultiprocessor(out int nb, fn, block, IntPtr.Zero);
            return (regs, sh, loc, nb);
        }
        [System.Runtime.InteropServices.DllImport("nvcuda")] static extern int cuFuncGetAttribute(out int pi, int attrib, IntPtr hfunc);
        [System.Runtime.InteropServices.DllImport("nvcuda")] static extern int cuOccupancyMaxActiveBlocksPerMultiprocessor(out int numBlocks, IntPtr func, int blockSize, IntPtr dynamicSMemSize);
        [System.Runtime.InteropServices.DllImport("nvcuda")] static extern int cuModuleLoadDataEx(out IntPtr module, byte[] image, int numOptions, int[] options, IntPtr[] optionValues);
        [System.Runtime.InteropServices.DllImport("nvcuda")] static extern int cuModuleGetFunction(out IntPtr hfunc, IntPtr hmod, string name);
        [System.Runtime.InteropServices.DllImport("nvcuda")] static extern int cuModuleUnload(IntPtr hmod);

        /// <summary>次の起動の戦闘数 (起動の大きさを決めていない時 = 手元の既定)。 手元の RTX 4080 (Windows の WDDM) は 1 回の起動が 2 秒を超えるとドライバーがリセットされる (TDR・DESIGN D5')。
        /// GPU をほかの仕事と分け合うと同じ戦闘数でも起動が延びるので、 前の起動の秒数を見て刻み直す: 目安 (Bench.Target・--launch・既定 0.1 秒) を超えたら半分・
        /// その 1/4 未満なら倍 (1,024〜2^24)。 クラウドの GPU では --launch で目安を大きくするか、 --chunk で大きさを決める (刻み直さない)。</summary>
        public static int NextChunk(int chunk, double lastSec, double target)
            => lastSec > target && chunk > 1024 ? chunk / 2 : lastSec < target / 4 && chunk < (1 << 24) ? chunk * 2 : chunk;

        static void Ensure(ref MemoryBuffer1D<int, Stride1D.Dense> b, long n)
        {
            if (b != null && b.Length >= n) return;
            b?.Dispose();
            b = _acc.Allocate1D<int>(Math.Max(1, n));
        }

        /// <summary>戦闘 first .. first+count-1 を GPU で回す。 戻り値 = out (count × OutStride)・trace (traceOn の時)。</summary>
        public static (int[] outp, int[] trace, double sec) Run(int first, int count, bool trace, int mode, bool fetch = true)
        {
            Init();
            Ensure(ref _out, (long)count * SimKernel.OutStride);
            Ensure(ref _trace, trace ? (long)count * SimKernel.MaxTrace * Snap.N : 1);
            if (Super) Ensure(ref _dbg, trace ? (long)count * DbgTurns * DbgStride : 1);
            var sw = Stopwatch.StartNew();
            if (!Super) _k(count, _t.View, _kk.View, _out.View, _trace.View, Program.MasterSeed, first, count, trace ? 1 : 0, mode);
            else
            {
                // 群 = 1 ワープ (32 本)。 St を群の共有メモリに 1 つ置くので、 群に 2 ワープ以上を入れない (KernelSuper の注)
                _ks(new KernelConfig(count, SuperWire.Lanes), _t.View, _kk.View, _out.View, _trace.View, _dbg.View, Program.MasterSeed, first, count, trace ? 1 : 0, mode);
            }
            _acc.Synchronize();
            double sec = sw.Elapsed.TotalSeconds;
            if (!fetch) return (null, null, sec);
            var o = new int[count * SimKernel.OutStride];
            _out.View.SubView(0, o.Length).CopyToCPU(o);
            for (int i = 0; i < count; i++)   // 見張り: 持ち物の入れ物 (Fx.MaxItems) を超えた戦闘 (Build の見張りを抜けた時の最後の止め)
                if (o[i * SimKernel.OutStride] < 0) throw new Exception(new[] { "", "持ち物が St.fx の " + Fx.MaxItems + " 枠を超えた・か端子の撃が 5 つになった (TO は 4 つまで)", "ボスの混乱が満ちた回数が満タンの表 (TI.GaugeTabLen " + TI.GaugeTabLen + ") を超えた", "効果の中の出来事が 4 つ (Fx.Raise2 は 3 つまで)" }[-o[i * SimKernel.OutStride] < 4 ? -o[i * SimKernel.OutStride] : 1] + " 戦闘がある: " + (first + i));
            int[] tr = null;
            if (trace) { tr = new int[count * SimKernel.MaxTrace * Snap.N]; _trace.View.SubView(0, tr.Length).CopyToCPU(tr); }
            if (trace && Super) { LastDbg = new int[(long)count * DbgTurns * DbgStride]; _dbg.View.SubView(0, LastDbg.Length).CopyToCPU(LastDbg); }
            return (o, tr, sec);
        }
    }

    public static class Verify
    {
        const int Batch = 2000;
        /// <summary>[診断] 突き合わせの最初の戦闘の番号 (--first・食い違った戦闘だけを回し直す時)。</summary>
        public static int First;

        /// <summary>mode 0 = そのままの本物と / mode 1 = patches を当てた本物 (GameRoot を差し替えてビルドした物) と突き合わせる。</summary>
        public static int Run(int n, int mode)
        {
            Gpu.Init();
            Console.WriteLine("GPU: " + Gpu.Name + "・式 mode " + mode + "・SoftF の自己検査の食い違い: " + SoftF.SelfTest(200000)
                              + "・FX (PTX の .rn) の自己検査の食い違い: " + FX.SelfTest(Gpu.Acc, 1 << 20));
            int ok = 0, bad = 0; string first = null;
            var wins = new int[2]; long turns = 0, decisions = 0, usCompared = 0;
            var held = new int[Band.End]; var firedN = new int[Band.End];
            var heldC = new int[32 * AxTerm.CardWords]; var firedC = new int[32 * AxTerm.CardWords];   // 端子の流れ: 札ごと (TerminalCards.All の添字・秘宝の番号とは別の印)
            long nItems = 0; int maxItems = 0;   // 持たせた品の数 (平均・最大)
            var eHeld = new int[EnemyTables.Names.Length]; var eFired = new int[EnemyTables.Names.Length];   // 第 2 波: 敵のパッシブの網羅
            var bHeld = new int[BossTables.Names.Length]; var bFiredN = new int[BossTables.Names.Length]; var bMech = new int[BossTables.MechNames.Length]; int bFights = 0;   // 第 3 波: ボスの網羅
            var wHeld = new int[AxWeapon.WMax + 1];   // 第 3 波: 武器の網羅
            var vFiredN = new int[64]; int vFights = 0;   // 第 4 波: ヴェスカの網羅 (vFired 32 + vFired2 32)
            for (int b0 = First; b0 < First + n; b0 += Batch)
            {
                int cnt = Math.Min(Batch, First + n - b0);
                var (go, gt, _) = Gpu.Run(b0, cnt, true, mode);
                for (int i = 0; i < cnt; i++)
                {
                    int c = b0 + i;
                    var tr = new List<int[]>();
                    RefSuper.UsLog.Clear();
                    var r = RefHarness.RunCombat(Program.MasterSeed, c, Program.EnemyOf(c), tr);
                    wins[0] += r.win; turns += r.turns;
                    decisions += RefSuper.Log.Count;
                    // 段取り 4a: 品ごとの網羅 (持たせた戦闘の数 / GPU で状態を動かした戦闘の数)
                    var own = Loadout.Ids(c, SimTables.T);
                    foreach (var id in own) held[ItemReg.Code[id]]++;
                    nItems += own.Count; if (own.Count > maxItems) maxItems = own.Count;
                    { int w = AxWeapon.Of(c, SimTables.T); if (w > 0) { wHeld[w]++; foreach (int code in AxWeapon.SkillsOf(w)) held[code]++; } }   // 第 3 波: 武器と技の網羅
                    if (AxTerm.Mode != 0) { var seen = new HashSet<int>(); foreach (var id in AxTerm.DeckIds(c, out _)) { int g = SimTables.CardCode(id, true); if (seen.Add(g)) heldC[g]++; } }
                    for (int code = 1; code < Band.End; code++) if (((uint)go[i * SimKernel.OutStride + SimKernel.OutFired + (code >> 5)] >> (code & 31) & 1) != 0) firedN[code]++;
                    for (int g = 0; g < firedC.Length; g++) if (((uint)go[i * SimKernel.OutStride + SimKernel.OutCard + (g >> 5)] >> (g & 31) & 1) != 0) firedC[g]++;
                    { int ef = SimTables.T[TI.EnemyBase + (c % SimTables.T[TI.EnemyStarts]) * TI.EnemyStride + TI.E_Flags] | PairTables.Flags2(c) /* [rest-a] */, eg = go[i * SimKernel.OutStride + SimKernel.OutEnemy];
                      for (int b = 0; b < eHeld.Length; b++) { if ((ef >> b & 1) != 0) eHeld[b]++; if ((eg >> b & 1) != 0) eFired[b]++; } }
                    { int eb0 = TI.EnemyBase + (c % SimTables.T[TI.EnemyStarts]) * TI.EnemyStride, bf = SimTables.T[eb0 + TI.E_BossFlags], bg = go[i * SimKernel.OutStride + SimKernel.OutBoss];
                      bool mech = SimTables.T[eb0 + TI.E_GaugeMax] > 0 || SimTables.T[eb0 + TI.E_HeavyPeriod] > 0; if (mech) bFights++;
                      for (int b = 0; b < bHeld.Length; b++) { if ((bf >> b & 1) != 0) bHeld[b]++; if ((bf >> b & 1) != 0 && (bg >> b & 1) != 0) bFiredN[b]++; }
                      if (mech) for (int k = 0; k < bMech.Length; k++) if ((bg >> (16 + k) & 1) != 0) bMech[k]++;
                      if (SimTables.T[eb0 + TI.E_VStage] != 0) { vFights++; for (int k = 0; k < 64; k++) if (((uint)go[i * SimKernel.OutStride + SimKernel.OutVesca + (k >> 5)] >> (k & 31) & 1) != 0) vFiredN[k]++; } }
                    AxDieTables.Count(go, i);   // [rest-c] 賽・振り直しの残りの起きた回数
                    RestBTables.Note(go, i * SimKernel.OutStride + SimKernel.OutRB);   // [rest-b]
                    TacTables.Note(go, i * SimKernel.OutStride + SimKernel.OutTac);   // [F-tac]
                    string why = Compare(c, r, tr, go, gt, i);
                    if (why == null && RefSuper.CollectUs) why = CompareUs(c, i, ref usCompared);
                    if (why == null) { ok++; continue; }
                    bad++;
                    if (first == null) { first = why; Console.WriteLine("最初の食い違い: " + why); Dump(c, tr, gt, i); }
                }
                Console.WriteLine($"  {b0 + cnt} 戦闘まで: 一致 {ok}・食い違い {bad}");
            }
            Console.WriteLine($"突き合わせ: {n} 戦闘・一致 {ok}・食い違い {bad}・本物の勝ち {wins[0]}・平均 {turns / (double)n:F2} ターン"
                              + (Gpu.Super ? $"・配線の判断 {decisions} 回 (選んだ候補と撃の順を毎回比べた)" : "")
                              + (Gpu.Super ? $"・振り直しの判断 {RefSuper.RerollCalls} 回 (振る {RefSuper.RerollYes}・大事なターン {RefSuper.RerollKeyCalls}・うち期待値 {RefSuper.RerollKeyEvals}・毎ターンの回数を比べた)" : "")
                              + (RefSuper.CollectUs ? $"・候補ごとの効用をビットで比べた数 {usCompared}" : "")
                              + (ItemReg.Pool.Count > 0 ? $"・持ち物 平均 {nItems / (double)n:F2} 品・最大 {maxItems} 品 (入れ物 {Fx.MaxItems})" : ""));
            if (AxGeneric.WideTurns > 0) Console.WriteLine($"〈無銘の剣舞譜〉で撃が 3 つ以上のターン (もう 1 回を入れて撃の輪が 6〜8): {AxGeneric.WideTurns}");
            RestBTables.Report();   // [rest-b]
            TacTables.Report();   // [F-tac]
            if (RefHarness.FoundryRerollCombats > 0) Console.WriteLine($"〈打ち直し〉で振り直した戦闘: {RefHarness.FoundryRerollCombats}");
            if (PairTables.On) Console.WriteLine(PairTables.Report());   // [rest-a]
            if (RestATables.Report() != null) Console.WriteLine(RestATables.Report());   // [rest-a]
            AxDieTables.Report();   // [rest-c]
            RestD.Print();   // [rest-d]
            if (AxWeapon.On)
            {
                // 第 3 波: 武器ごとの持たせた戦闘と、 技ごとの網羅 (持たせた戦闘 / GPU で状態を動かした戦闘)
                var sb = new StringBuilder("武器ごとの戦闘:");
                for (int w = 1; w <= AxWeapon.WMax; w++) sb.Append($" {AxWeapon.Ids[w]} {wHeld[w]}");
                sb.Append("\n技ごとの網羅 (持たせた戦闘 / GPU で状態を動かした戦闘):");
                int zero = 0; var zl = new List<string>();
                for (int code = Band.Weapon; code <= AxWeapon.Last; code++)
                {
                    if (ItemReg.Id[code] == null) continue;
                    sb.Append($"\n  {code,3} {ItemReg.Id[code]}: {held[code]} / {firedN[code]}");
                    if (held[code] > 0 && firedN[code] == 0) { zero++; zl.Add(ItemReg.Id[code]); }
                }
                sb.Append($"\n網羅で 0 の技 (持たせたのに): {zero} 個" + (zero > 0 ? " (" + string.Join("・", zl) + ")" : ""));
                Console.WriteLine(sb);
                File.WriteAllText(Path.Combine(Program.Work, "coverage_weapon_" + (SimTables.ItemAxis ?? "none") + "_" + AxWeapon.WeaponSet.Replace(',', '_') + (SimTables.EnemySet != null ? "_" + SimTables.EnemySet.Replace(',', '_') : "") + ".txt"), sb.ToString());
            }
            if (AxTerm.Mode != 0)
            {
                // 端子の流れ: 札ごとの網羅 (持たせた戦闘 / GPU で発動した戦闘・番号 = TerminalCards.All の添字)
                var sb = new StringBuilder("札ごとの網羅 (持たせた戦闘 / GPU で発動した戦闘):");
                int zero = 0; var zl = new List<string>();
                foreach (int g in AxTerm.PoolCodes) { sb.Append($"\n  {g,3} {CombatSystem.TerminalCards.All[g].id}: {heldC[g]} / {firedC[g]}"); if (firedC[g] == 0) { zero++; zl.Add(CombatSystem.TerminalCards.All[g].id); } }
                sb.Append($"\n網羅で 0 の札: {zero} 種" + (zero > 0 ? " (" + string.Join("・", zl) + ")" : ""));
                Console.WriteLine(sb);
                File.WriteAllText(Path.Combine(Program.Work, "coverage_cards_" + SimTables.ItemAxis + (SimTables.EnemySet != null ? "_" + SimTables.EnemySet.Replace(',', '_') : "") + ".txt"), sb.ToString());
            }
            {
                string ec = EnemyTables.Coverage(eHeld, eFired, out int ez);
                Console.WriteLine(ec);
                if (bFights > 0) { string bc = BossTables.Coverage(bHeld, bFiredN, bFights, bMech, out _); Console.WriteLine(bc); ec += "\n" + bc; }
                if (vFights > 0) { string vc = VescaTables.Coverage(vFiredN, vFights, out _); Console.WriteLine(vc); ec += "\n" + vc; }   // 第 4 波
                File.WriteAllText(Path.Combine(Program.Work, "coverage_enemy_" + (SimTables.EnemySet ?? "base").Replace(',', '_') + (SimTables.ItemAxis != null ? "_" + SimTables.ItemAxis : "") + ".txt"), ec);
            }
            if (ItemReg.Pool.Count > 0)
            {
                var sb = new StringBuilder("品ごとの網羅 (持たせた戦闘 / GPU で状態を動かした戦闘):");
                int zero = 0; var zl = new List<string>();
                foreach (int code in ItemReg.Pool) { sb.Append($"\n  {code,3} {ItemReg.Id[code]}: {held[code]} / {firedN[code]}"); if (firedN[code] == 0) { zero++; zl.Add(ItemReg.Id[code]); } }
                sb.Append($"\n網羅で 0 の品: {zero} 品" + (zero > 0 ? " (" + string.Join("・", zl) + ")" : ""));
                Console.WriteLine(sb);
                File.WriteAllText(Path.Combine(Program.Work, "coverage_" + SimTables.ItemAxis + (SimTables.EnemySet != null ? "_" + SimTables.EnemySet.Replace(',', '_') : "") + ".txt"), sb.ToString());
            }
            return bad == 0 ? 0 : 1;
        }

        /// <summary>候補ごとの効用 (本物の EvalDeckWiring / GPU) をビットで比べる。 候補が 32 を超える判断は比べない (GPU の書き出しが 32 まで)。</summary>
        static string CompareUs(int c, int i, ref long compared)
        {
            for (int t = 0; t < RefSuper.UsLog.Count; t++)
            {
                var us = RefSuper.UsLog[t];
                int turn = RefSuper.Log[t].turn;
                if (turn - 1 >= Gpu.DbgTurns) continue;   // 書き出しのターン数の外 (端子の流れは 64 ターンまで)
                for (int j = 0; j < us.Length && j < Gpu.DbgStride; j++)
                {
                    int g = Gpu.LastDbg[((long)i * Gpu.DbgTurns + (turn - 1)) * Gpu.DbgStride + j];
                    if (BitConverter.SingleToInt32Bits(us[j]) != g)
                        return $"戦闘 {c} ({Program.EnemyOf(c)})・{turn} ターン目・候補 {j} の効用: 本物 {us[j]:R} / GPU {BitConverter.Int32BitsToSingle(g):R}";
                    compared++;
                }
            }
            return null;
        }

        static string Compare(int c, CombatOut r, List<int[]> tr, int[] go, int[] gt, int i)
        {
            int o = i * SimKernel.OutStride;
            int gTurns = go[o + 1];
            int nt = Math.Min(tr.Count, gTurns);
            for (int t = 0; t < nt; t++)
                for (int f = 0; f < Snap.N; f++)
                {
                    int g = gt[((long)i * SimKernel.MaxTrace + t) * Snap.N + f];
                    if (tr[t][f] != g) return $"戦闘 {c} ({Program.EnemyOf(c)})・{t + 1} ターン目・{Snap.Names[f]}: 本物 {Fmt(f, tr[t][f])} / GPU {Fmt(f, g)}";
                }
            if (tr.Count != gTurns) return $"戦闘 {c} ({Program.EnemyOf(c)})・ターン数: 本物 {tr.Count} / GPU {gTurns}";
            if (r.win != go[o] || r.playerHp != go[o + 2] || r.enemyHp != go[o + 3])
                return $"戦闘 {c}・結果: 本物 勝ち{r.win} HP{r.playerHp}/{r.enemyHp} / GPU 勝ち{go[o]} HP{go[o + 2]}/{go[o + 3]}";
            ulong gh = (uint)go[o + 4] | ((ulong)(uint)go[o + 5] << 32);
            if (gh != r.hash) return $"戦闘 {c}・ハッシュだけ違う";
            return null;
        }

        static string Fmt(int f, int v) => f >= 8 && f <= 10 ? $"{v >> 24}枚[{(v & 0xFFFFFF):X6}]" : v.ToString();

        static void Dump(int c, List<int[]> tr, int[] gt, int i)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"戦闘 {c} ({Program.EnemyOf(c)})・持ち物 (所持の順): " + string.Join("・", Loadout.Ids(c, SimTables.T)) + "・武器: " + (AxWeapon.Ids[AxWeapon.Of(c, SimTables.T)] ?? "なし"));
            sb.AppendLine(string.Join(" | ", Snap.Names));
            for (int t = 0; t < Math.Max(tr.Count, 1) && t < SimKernel.MaxTrace; t++)
            {
                var g = new int[Snap.N];
                for (int f = 0; f < Snap.N; f++) g[f] = gt[((long)i * SimKernel.MaxTrace + t) * Snap.N + f];
                sb.AppendLine("本物 " + (t < tr.Count ? string.Join(",", tr[t]) : "-"));
                sb.AppendLine("GPU  " + string.Join(",", g));
            }
            if (Gpu.Super && Gpu.LastDbg != null)
            {
                // 段取り 3: 本物の候補ごとの効用 (同じ戦闘を記録つきで回し直す) と GPU の効用
                RefSuper.DumpText.Clear(); RefSuper.Dump = true;
                RefHarness.RunCombat(Program.MasterSeed, c, Program.EnemyOf(c), new List<int[]>());
                RefSuper.Dump = false;
                sb.AppendLine("---- 本物の盤面と候補ごとの効用 ----").Append(RefSuper.DumpText);
                sb.AppendLine("---- GPU の候補ごとの効用 ----");
                for (int t = 0; t < tr.Count && t < Gpu.DbgTurns; t++)
                {
                    sb.Append("T").Append(t + 1).Append(':');
                    for (int j = 0; j < Math.Min(Gpu.DbgStride, 96); j++)
                        sb.Append(' ').Append(j).Append('=').Append(BitConverter.Int32BitsToSingle(Gpu.LastDbg[((long)i * Gpu.DbgTurns + t) * Gpu.DbgStride + j]).ToString("R"));
                    sb.AppendLine();
                }
            }
            File.WriteAllText(Path.Combine(Program.Work, "mismatch.txt"), sb.ToString());
        }

        /// <summary>丸めを patches の整数の式 (mode 1) にした時、 結果 (勝敗・ターン・HP) が変わる戦闘の数。</summary>
        public static int Rounding(int n)
        {
            int diff = 0, winFlip = 0;
            for (int b0 = 0; b0 < n; b0 += 100000)
            {
                int cnt = Math.Min(100000, n - b0);
                var a = Gpu.Run(b0, cnt, false, 0).outp;
                var b = Gpu.Run(b0, cnt, false, 1).outp;
                for (int i = 0; i < cnt; i++)
                {
                    int o = i * SimKernel.OutStride;
                    if (a[o] != b[o]) winFlip++;
                    if (a[o] != b[o] || a[o + 1] != b[o + 1] || a[o + 2] != b[o + 2] || a[o + 3] != b[o + 3]) diff++;
                }
            }
            Console.WriteLine($"整数の式にすると結果が変わる戦闘: {diff} / {n}・うち勝敗が変わる {winFlip}");
            // 式どうしの直接の比較: 段階の倍率 (表の全部) × 生の攻撃 0..199 で、 float の式と整数の式の丸めが分かれる組
            var T = SimTables.T; var sb = new StringBuilder(); int nd = 0;
            for (int c = 0; c < 20; c++)
                for (int raw = 0; raw < 200; raw++)
                {
                    uint cb = (uint)T[TI.Curves + c];
                    int a = SoftF.ToInt(SoftF.MulBits(cb, SoftF.MulToBits((uint)T[TI.OneBits], raw)), 2);
                    int pct = SoftF.ToInt(SoftF.MulToBits(cb, 100), 2);
                    int b = (int)SimKernel.RoundDivEven((long)raw * pct * 10000, 1000000);
                    if (a != b) { nd++; if (sb.Length < 300) sb.Append($" ×{BitConverter.Int32BitsToSingle((int)cb)}・{raw}: {a}/{b}"); }
                }
            Console.WriteLine($"段階の倍率 × 生の攻撃 0..199 (4,000 組) で丸めが分かれる組: {nd}" + sb);
            return 0;
        }
    }

    public static class Bench
    {
        /// <summary>1 回の起動の目安の秒 (--launch・DESIGN D5')。 手元の RTX 4080 (Windows の WDDM) は 1 回の起動が 2 秒を超えるとドライバーがリセットされる (TDR) ので、
        /// 既定は 0.1 秒 (GPU を分け合って 10 倍に延びても 2 秒に届かない)。 クラウドの GPU では --launch で大きくする。</summary>
        public static double Target = 0.1;
        /// <summary>1 回の起動の戦闘数 (--chunk)。 0 = Target 秒ほどになる大きさを測って決め、 起動のたびに刻み直す (Gpu.NextChunk)。 与えた時は刻み直さない。</summary>
        public static int Chunk;

        public static int Run(int n)
        {
            Gpu.Init();
            Gpu.Run(0, 4096, false, 0);   // 読み込みと JIT
            int chunk = Chunk > 0 ? Chunk : 1 << 16;
            if (Chunk <= 0)
            {
                var (_, _, s0) = Gpu.Run(0, chunk, false, 0, false);
                while (chunk > 1024 && s0 > Target) { chunk /= 2; s0 = Gpu.Run(0, chunk, false, 0, false).sec; }   // 重いカーネル (端子の流れ) は小さく刻む
                while (chunk < (1 << 24) && s0 * 2 < Target) { chunk *= 2; s0 = Gpu.Run(0, chunk, false, 0, false).sec; }
            }
            var sw = Stopwatch.StartNew(); double maxLaunch = 0, best = 0; int done = 0, chunk0 = chunk;
            while (done < n)
            {
                int cnt = Math.Min(chunk, n - done);
                var r = Gpu.Run(done, cnt, false, 0, false);
                if (r.sec > maxLaunch) maxLaunch = r.sec;
                if (cnt == chunk && cnt / r.sec > best) best = cnt / r.sec;   // 最速の起動 (端数の起動は数えない)
                done += cnt;
                if (Chunk <= 0) chunk = Gpu.NextChunk(chunk, r.sec, Target);
            }
            double s = sw.Elapsed.TotalSeconds;
            Console.WriteLine($"GPU ({Gpu.Name}): {n} 戦闘 {s:F2} 秒 = {n / s:F0} 戦闘/秒・1 回の起動 {chunk0} 戦闘・最長 {maxLaunch:F3} 秒・最速の起動 {best:F0} 戦闘/秒");
            if (Gpu.Super)
            {
                // 1 戦闘 = 1 ワープなので、 戦闘の長さのばらつきはワープの中に出ない。 50 ターンを超える戦闘 (〈狂暴化〉の枝を通る) の数を添える
                var os = Gpu.Run(0, 1 << 18, false, 0).outp; int longs = 0; long st = 0;
                for (int j = 0; j < (1 << 18); j++) { int tj = os[j * SimKernel.OutStride + 1]; st += tj; if (tj > 50) longs++; }
                Console.WriteLine($"平均 {st / (double)(1 << 18):F2} ターン・50 ターンを超える戦闘 {longs} / {1 << 18}");
                return 0;
            }
            // ばらつき: 32 本のワープは一番長い戦闘のターン数まで回る。 平均ターン ÷ ワープの最長の平均 = 糸が働いている割合
            var o = Gpu.Run(0, 1 << 20, false, 0).outp; long sumT = 0, sumMax = 0;
            for (int w = 0; w < (1 << 20) / 32; w++)
            {
                int mx = 0;
                for (int j = 0; j < 32; j++) { int t = o[(w * 32 + j) * SimKernel.OutStride + 1]; sumT += t; if (t > mx) mx = t; }
                sumMax += mx * 32L;
            }
            Console.WriteLine($"ターンのばらつき: 平均 {sumT / (double)(1 << 20):F2} ターン・ワープの最長の平均 {sumMax / (double)(1 << 20):F2}・働いている糸の割合 {100.0 * sumT / sumMax:F0}%");
            return 0;
        }
    }
}
