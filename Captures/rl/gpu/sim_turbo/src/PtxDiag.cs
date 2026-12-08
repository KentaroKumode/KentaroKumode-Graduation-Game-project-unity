// [診断] カーネルの PTX と、 ドライバーの JIT (ptxas と同じ物) の記録 (レジスタ数・スタックの大きさ) を出す。 CUDA Toolkit は要らない。
//   GpuSim --ptx        → work/ptx_super.ptx・work/ptx_info.txt (速さが落ちた時はまずここを見る・PORTING §8)
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using ILGPU.Backends.EntryPoints;
using ILGPU.Backends.PTX;
using ILGPU.Runtime;
using ILGPU.Runtime.Cuda;

namespace GpuSim
{
    public static class PtxDiag
    {
        static ILGPU.Runtime.Accelerator _acc;
        public static int Run()
        {
            using var ctx = Gpu.NewContext();   // Gpu.Init と同じ設定 (カーネルは読み込まない)
            using var acc = ctx.GetCudaDevice(0).CreateAccelerator(ctx);
            _acc = acc;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("St の大きさ " + Marshal.SizeOf<St>() + " バイト・欄 " + typeof(St).GetFields().Length);
            foreach (var f in typeof(St).GetFields()) sb.Append(Marshal.OffsetOf<St>(f.Name)).Append('=').Append(f.Name).Append(' ');   // PTX の番地 (s + N) を欄の名前に読み替える表
            sb.AppendLine();
            One("super", EntryPointDescription.FromExplicitlyGroupedKernel(typeof(SimKernel).GetMethod(nameof(SimKernel.KernelSuper))), sb);
            One("simple", EntryPointDescription.FromImplicitlyGroupedKernel(typeof(SimKernel).GetMethod(nameof(SimKernel.Kernel))), sb);
            One("term", EntryPointDescription.FromExplicitlyGroupedKernel(typeof(SimKernel).GetMethod(nameof(SimKernel.KernelSuperTerm))), sb);   // 第 3 波: 端子の流れ (term = true の Turn)
            Console.Write(sb);
            File.WriteAllText(Path.Combine(Program.Work, "ptx_info.txt"), sb.ToString());
            return 0;
        }

        /// <summary>[uwarp] GpuSim --ptx-uwarp: 1 ラン = 1 ワープの部屋のカーネルの PTX (work/ptx_uw_*.ptx) と、 合わせ・ワープの命令の数 (JIT はしない)。</summary>
        public static int RunUwarp()
        {
            using var ctx = Gpu.NewContext();
            using var acc = ctx.GetCudaDevice(0).CreateAccelerator(ctx);
            var sb = new System.Text.StringBuilder();
            foreach (var (nm, m) in new[] { ("tile", typeof(Drv).GetMethod(nameof(Drv.KernelTileW))), ("ev", typeof(Drv).GetMethod(nameof(Drv.KernelEvW))),
                                            ("shop", typeof(DrvShop).GetMethod(nameof(DrvShop.KernelShopW))), ("post", typeof(Drv).GetMethod(nameof(Drv.KernelPostW))) })
            {
                var ck = (PTXCompiledKernel)acc.CompileKernel(EntryPointDescription.FromExplicitlyGroupedKernel(m));
                string ptx = ck.PTXAssembly;
                File.WriteAllText(Path.Combine(Program.Work, "ptx_uw_" + nm + ".ptx"), ptx);
                sb.AppendLine($"[{nm}] PTX {ptx.Split('\n').Length} 行・bar.warp.sync {Regex.Matches(ptx, @"bar\.warp\.sync").Count}・bar.sync {Regex.Matches(ptx, @"\bbar\.sync|barrier\.sync").Count}"
                    + $"・shfl {Regex.Matches(ptx, @"\bshfl\.").Count}・vote {Regex.Matches(ptx, @"\bvote\.").Count}・行の例: " + Regex.Match(ptx, @"^.*bar\.warp\.sync.*$", RegexOptions.Multiline).Value.Trim());
            }
            Console.Write(sb);
            return 0;
        }

        public static int RunCmb()
        {
            using var ctx = Gpu.NewContext();
            using var acc = ctx.GetCudaDevice(0).CreateAccelerator(ctx);
            _acc = acc;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Console.WriteLine($"[diag] LoadStreamKernel NavQ start {sw.Elapsed.TotalSeconds:F1}s");
            var kNav = acc.LoadStreamKernel<ILGPU.ArrayView<RunSt>, DrvTabs, ILGPU.ArrayView<int>, int, ILGPU.ArrayView<int>, ulong, NavUltraCtx>(NavWarp.KernelRunNavQ);
            var ki = Gpu.KernelInfo(kNav, 32);
            Console.WriteLine($"[diag] LoadStreamKernel NavQ done {sw.Elapsed.TotalSeconds:F1}s | regs={ki.regs} shared={ki.shared} local={ki.local} blocksPerSm={ki.blocksPerSm}");
            return 0;
        }

        static void One(string name, EntryPointDescription ep, System.Text.StringBuilder sb)
        {
            var ck = (PTXCompiledKernel)_acc.CompileKernel(ep);
            string ptx = ck.PTXAssembly;
            File.WriteAllText(Path.Combine(Program.Work, "ptx_" + name + ".ptx"), ptx);
            int lines = ptx.Split('\n').Length;
            sb.AppendLine($"[{name}] PTX {lines} 行・call {Regex.Matches(ptx, @"^\s*call\b", RegexOptions.Multiline).Count}"
                + $"・ld/st {Regex.Matches(ptx, @"^\s*(ld|st)\.", RegexOptions.Multiline).Count}"
                + $"・mov {Regex.Matches(ptx, @"^\s*mov\.", RegexOptions.Multiline).Count}・bra {Regex.Matches(ptx, @"^\s*bra\b", RegexOptions.Multiline).Count}");
            // ドライバーの JIT の記録 (cuLinkCreate: CU_JIT_WALL_TIME 2・INFO_LOG_BUFFER 3・_SIZE_BYTES 4・LOG_VERBOSE 12)。 = ptxas -v の「Used N registers」
            const int N = 1 << 16;
            IntPtr buf = Marshal.AllocHGlobal(N);
            Marshal.WriteByte(buf, 0, 0);
            var opts = new int[] { 4, 3, 12, 2 };
            var vals = new IntPtr[] { (IntPtr)N, buf, (IntPtr)1, IntPtr.Zero };
            var img = System.Text.Encoding.ASCII.GetBytes(ptx + "\0");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int e1 = cuLinkCreate_v2(opts.Length, opts, vals, out IntPtr st);
            int e2 = cuLinkAddData_v2(st, 1 /* CU_JIT_INPUT_PTX */, img, (IntPtr)img.Length, name, 0, IntPtr.Zero, IntPtr.Zero);
            int e3 = cuLinkComplete(st, out IntPtr cubin, out IntPtr size);
            sb.AppendLine($"[{name}] JIT {sw.Elapsed.TotalSeconds:F1} 秒・err {e1}/{e2}/{e3}・cubin {(long)size} バイト: " + Marshal.PtrToStringAnsi(buf).Trim());
            cuLinkDestroy(st);
            Marshal.FreeHGlobal(buf);
        }

        [DllImport("nvcuda")] static extern int cuLinkCreate_v2(int numOptions, int[] options, [In, Out] IntPtr[] optionValues, out IntPtr state);
        [DllImport("nvcuda")] static extern int cuLinkAddData_v2(IntPtr state, int type, byte[] data, IntPtr size, string name, int numOptions, IntPtr options, IntPtr optionValues);
        [DllImport("nvcuda")] static extern int cuLinkComplete(IntPtr state, out IntPtr cubin, out IntPtr size);
        [DllImport("nvcuda")] static extern int cuLinkDestroy(IntPtr state);
    }
}
