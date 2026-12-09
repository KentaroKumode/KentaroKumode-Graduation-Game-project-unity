// GPU の起動・突き合わせ (Verify)・速さ (Bench)。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using ILGPU;
using ILGPU.Backends.EntryPoints;
using ILGPU.Backends.PTX;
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
                if (Environment.GetEnvironmentVariable("GPUSIM_MAXREG") is string mr && mr.Length > 0) MaxRegs = int.Parse(mr);   // [診断] 上限を変えて測る (0 = 付けない)
                _ks = LoadCachedStreamKernel<ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<int>, ArrayView<int>, ulong, int, int, int, int>(
                    _acc, AxTerm.Mode != 0 ? SimKernel.KernelSuperTerm : SimKernel.KernelSuper, MaxRegs, out _);
            }
            _t = _acc.Allocate1D(SimTables.T);
            _kk = _acc.Allocate1D(SimTables.K);
        }

        /// <summary>Super のカーネルの 1 本あたりのレジスタの上限 (ドライバーの JIT の CU_JIT_MAX_REGISTERS = ptxas の --maxrregcount)。 0 = 付けない。
        /// このカーネルは「SM に同時に載るワープの数」で速さが決まる (載る数を半分にすると速さは 6 割・PORTING §8-2)。 載る数 = SM のレジスタ 65,536 ÷ (1 本のレジスタ × 32)。
        /// 上限なしでは 145 本使って 13〜14 ワープ、 80 本なら 24 ワープ (群 = 1 ワープなので、 SM に載る群の上限 24 で頭打ち)。 溢れた値はスタックへ行くが、 載る数の方が効く。
        /// 80 は RTX 4080 で測って決めた値 (72〜96 が同じくらい・64 以下は遅くなる)。 ほかの GPU では GPUSIM_MAXREG で測り直す。 結果は変わらない (同じ PTX)。</summary>
        public static int MaxRegs = 80;

        public sealed class PreparedCubinKernel
        {
            public MethodInfo Method { get; internal set; }
            public int MaxRegs { get; internal set; }
            public int OptLevel { get; internal set; }
            public string CudaArch { get; internal set; }
            internal PTXCompiledKernel Compiled;
            internal string RealPtx;
            internal string EntryName;
            internal string CacheKey;
            internal string CacheFile;
            internal string PtxCacheFile;
            internal string FastIdxFile;
            internal string LegacyIdxFile;
            internal byte[] CubinBytes;
            public bool CacheHit { get; internal set; }
            public bool PtxCacheHit { get; internal set; }
        }

        static readonly FieldInfo sPtxBackingField = typeof(PTXCompiledKernel).GetField("<PTXAssembly>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance);
        static readonly FieldInfo sCudaModField = typeof(CudaKernel).GetField("modulePtr", BindingFlags.NonPublic | BindingFlags.Instance);
        static readonly FieldInfo sCudaFnField = typeof(CudaKernel).GetField("functionPtr", BindingFlags.NonPublic | BindingFlags.Instance);
        static readonly object sPtxasLock = new object();
        static bool sPtxasChecked;
        static string sPtxasPath;
        static volatile bool sPtxasIncompatible;
        static bool sAsmHashChecked;
        static string sAsmHash;
        static string sIlgpuHash;
        static OpCode[] sOp1;
        static OpCode[] sOp2;
        static readonly Dictionary<MethodBase, (string hash, List<MethodBase> deps)> sMethodDirectCache = new Dictionary<MethodBase, (string, List<MethodBase>)>();
        static readonly Dictionary<MethodInfo, string> sMethodClosureCache = new Dictionary<MethodInfo, string>();
        static readonly Dictionary<Type, string> sTypeLayoutCache = new Dictionary<Type, string>();

        static void EmptyStub0() { }
        static void EmptyStub1<T1>(T1 a1) { }
        static void EmptyStub2<T1, T2>(T1 a1, T2 a2) { }
        static void EmptyStub3<T1, T2, T3>(T1 a1, T2 a2, T3 a3) { }
        static void EmptyStub4<T1, T2, T3, T4>(T1 a1, T2 a2, T3 a3, T4 a4) { }
        static void EmptyStub5<T1, T2, T3, T4, T5>(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5) { }
        static void EmptyStub6<T1, T2, T3, T4, T5, T6>(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6) { }
        static void EmptyStub7<T1, T2, T3, T4, T5, T6, T7>(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7) { }
        static void EmptyStub8<T1, T2, T3, T4, T5, T6, T7, T8>(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8) { }
        static void EmptyStub9<T1, T2, T3, T4, T5, T6, T7, T8, T9>(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9) { }
        static void EmptyStub10<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10) { }
        static void EmptyStub11<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11) { }
        static void EmptyStub12<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12) { }
        static void EmptyStub13<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12, T13 a13) { }
        static void EmptyStub14<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12, T13 a13, T14 a14) { }
        static void EmptyStub15<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>(T1 a1, T2 a2, T3 a3, T4 a4, T5 a5, T6 a6, T7 a7, T8 a8, T9 a9, T10 a10, T11 a11, T12 a12, T13 a13, T14 a14, T15 a15) { }

        static MethodInfo BuildEmptyStubMethod(MethodInfo target)
        {
            var ps = target.GetParameters();
            if (ps.Length > 15) return null;
            var def = typeof(Gpu).GetMethod("EmptyStub" + ps.Length, BindingFlags.NonPublic | BindingFlags.Static);
            if (def == null) return null;
            if (ps.Length == 0) return def;
            var types = new Type[ps.Length];
            for (int i = 0; i < ps.Length; i++) types[i] = ps[i].ParameterType;
            return def.MakeGenericMethod(types);
        }

        static void EnsureOpTables()
        {
            if (sOp1 != null) return;
            var o1 = new OpCode[256];
            var o2 = new OpCode[256];
            foreach (var f in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (f.FieldType != typeof(OpCode)) continue;
                var op = (OpCode)f.GetValue(null);
                ushort v = (ushort)op.Value;
                if (v < 256) o1[v] = op;
                else if ((v & 0xFF00) == 0xFE00) o2[v & 0xFF] = op;
            }
            sOp2 = o2;
            sOp1 = o1;
        }

        static string GetIlgpuHash()
        {
            lock (sPtxasLock)
            {
                if (sIlgpuHash != null) return sIlgpuHash;
                try
                {
                    string loc2 = typeof(Context).Assembly.Location;
                    if (string.IsNullOrEmpty(loc2) || !File.Exists(loc2)) return sIlgpuHash = "ilgpu_153";
                    using var sha = SHA256.Create();
                    return sIlgpuHash = Convert.ToHexString(sha.ComputeHash(File.ReadAllBytes(loc2))).ToLowerInvariant();
                }
                catch { return sIlgpuHash = "ilgpu_153"; }
            }
        }

        static string GetTypeLayoutSig(Type t, HashSet<Type> visiting)
        {
            if (t == null) return "null";
            if (t.IsByRef) return "ref(" + GetTypeLayoutSig(t.GetElementType(), visiting) + ")";
            if (t.IsPointer) return "ptr(" + GetTypeLayoutSig(t.GetElementType(), visiting) + ")";
            if (t.IsArray) return "arr" + t.GetArrayRank() + "(" + GetTypeLayoutSig(t.GetElementType(), visiting) + ")";
            if (t.IsGenericParameter) return "gp:" + t.GenericParameterPosition + ":" + t.Name;
            if (sTypeLayoutCache.TryGetValue(t, out string cached)) return cached;
            if (!visiting.Add(t)) return t.FullName ?? t.Name;

            string res;
            if (t.IsPrimitive || t == typeof(void) || t == typeof(string) || t == typeof(decimal))
            {
                res = t.FullName ?? t.Name;
            }
            else if (t.IsEnum)
            {
                res = "enum:" + (t.FullName ?? t.Name) + ":" + Enum.GetUnderlyingType(t).Name;
            }
            else if (t.IsGenericType)
            {
                var ga = t.GetGenericArguments();
                var sbG = new StringBuilder();
                sbG.Append(t.GetGenericTypeDefinition().FullName ?? t.Name).Append('<');
                for (int i = 0; i < ga.Length; i++)
                {
                    if (i > 0) sbG.Append(',');
                    sbG.Append(GetTypeLayoutSig(ga[i], visiting));
                }
                sbG.Append('>');
                if (t.IsValueType && t.Assembly == typeof(Gpu).Assembly)
                {
                    var sla = t.StructLayoutAttribute;
                    if (sla != null) sbG.Append($"[L={(int)sla.Value},P={sla.Pack},S={sla.Size}]");
                    foreach (var fld in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                        sbG.Append('|').Append(fld.Name).Append(':').Append(GetTypeLayoutSig(fld.FieldType, visiting));
                }
                res = sbG.ToString();
            }
            else if (t.IsValueType && t.Assembly == typeof(Gpu).Assembly)
            {
                var sbS = new StringBuilder(128);
                sbS.Append("st:").Append(t.FullName ?? t.Name);
                var sla = t.StructLayoutAttribute;
                if (sla != null) sbS.Append($"[L={(int)sla.Value},P={sla.Pack},S={sla.Size}]");
                foreach (var fld in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                    sbS.Append('|').Append(fld.Name).Append(':').Append(GetTypeLayoutSig(fld.FieldType, visiting));
                using var sha = SHA256.Create();
                res = "st#" + Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(sbS.ToString()))).Substring(0, 24).ToLowerInvariant();
            }
            else
            {
                res = t.FullName ?? t.Name;
            }
            visiting.Remove(t);
            if (visiting.Count == 0) sTypeLayoutCache[t] = res;
            return res;
        }

        static string TypeSig(Type t) => GetTypeLayoutSig(t, new HashSet<Type>());

        static string MethodCanonicalSig(MethodBase mb)
        {
            var sb = new StringBuilder(96);
            sb.Append(TypeSig(mb.DeclaringType)).Append("::").Append(mb.Name);
            if (mb is MethodInfo gmi0 && gmi0.IsGenericMethod)
            {
                sb.Append('<');
                var ga = gmi0.GetGenericArguments();
                for (int i = 0; i < ga.Length; i++) { if (i > 0) sb.Append(','); sb.Append(TypeSig(ga[i])); }
                sb.Append('>');
            }
            sb.Append('(');
            var ps = mb.GetParameters();
            for (int i = 0; i < ps.Length; i++) { if (i > 0) sb.Append(','); sb.Append(TypeSig(ps[i].ParameterType)); }
            sb.Append(')');
            if (mb is MethodInfo mi) sb.Append(':').Append(TypeSig(mi.ReturnType));
            return sb.ToString();
        }

        static (string hash, List<MethodBase> deps) ComputeDirectMethodNode(MethodBase mb)
        {
            if (sMethodDirectCache.TryGetValue(mb, out var got)) return got;
            EnsureOpTables();
            var deps = new List<MethodBase>(8);
            var depSet = new HashSet<MethodBase>();
            void AddDep(MethodBase d)
            {
                if (d != null && d.Module.Assembly == typeof(Gpu).Assembly && depSet.Add(d)) deps.Add(d);
            }

            var sb = new StringBuilder(256);
            sb.Append(MethodCanonicalSig(mb)).Append("|impl=").Append((int)mb.MethodImplementationFlags).Append("|attr=").Append((int)mb.Attributes);
            if (mb.DeclaringType?.TypeInitializer is ConstructorInfo cctor && cctor != mb) AddDep(cctor);

            var body = mb.GetMethodBody();
            if (body != null)
            {
                sb.Append("|stk=").Append(body.MaxStackSize).Append("|init=").Append(body.InitLocals ? '1' : '0');
                foreach (var lv in body.LocalVariables)
                    sb.Append("|loc").Append(lv.LocalIndex).Append(lv.IsPinned ? "p:" : ":").Append(TypeSig(lv.LocalType));
                foreach (var eh in body.ExceptionHandlingClauses)
                    sb.Append($"|eh:{(int)eh.Flags},{eh.TryOffset},{eh.TryLength},{eh.HandlerOffset},{eh.HandlerLength}");

                byte[] il = body.GetILAsByteArray();
                if (il != null && il.Length > 0)
                {
                    Type[] tArgs = mb.DeclaringType != null && mb.DeclaringType.IsGenericType ? mb.DeclaringType.GetGenericArguments() : Type.EmptyTypes;
                    Type[] mArgs = mb is MethodInfo gmi && gmi.IsGenericMethod ? gmi.GetGenericArguments() : Type.EmptyTypes;
                    var mod = mb.Module;
                    int p = 0;
                    while (p < il.Length)
                    {
                        OpCode op;
                        byte b0 = il[p++];
                        if (b0 == 0xFE) { op = sOp2[il[p++]]; sb.Append("|FE:").Append((ushort)op.Value); }
                        else { op = sOp1[b0]; sb.Append('|').Append(b0); }

                        switch (op.OperandType)
                        {
                            case OperandType.InlineNone:
                                break;
                            case OperandType.ShortInlineBrTarget:
                            case OperandType.ShortInlineI:
                            case OperandType.ShortInlineVar:
                                sb.Append(':').Append(il[p++]);
                                break;
                            case OperandType.InlineVar:
                                sb.Append(':').Append(BitConverter.ToUInt16(il, p)); p += 2;
                                break;
                            case OperandType.InlineI:
                            case OperandType.InlineBrTarget:
                            case OperandType.ShortInlineR:
                                sb.Append(':').Append(BitConverter.ToInt32(il, p)); p += 4;
                                break;
                            case OperandType.InlineI8:
                            case OperandType.InlineR:
                                sb.Append(':').Append(BitConverter.ToInt64(il, p)); p += 8;
                                break;
                            case OperandType.InlineSwitch:
                            {
                                int cnt = BitConverter.ToInt32(il, p); p += 4;
                                sb.Append(":sw").Append(cnt);
                                for (int k = 0; k < cnt; k++) { sb.Append(',').Append(BitConverter.ToInt32(il, p)); p += 4; }
                                break;
                            }
                            case OperandType.InlineString:
                            {
                                int tok = BitConverter.ToInt32(il, p); p += 4;
                                try { sb.Append(":str=").Append(mod.ResolveString(tok)); } catch { sb.Append(":strtok=").Append(tok); }
                                break;
                            }
                            case OperandType.InlineSig:
                            {
                                int tok = BitConverter.ToInt32(il, p); p += 4;
                                try { sb.Append(":sig=").Append(Convert.ToHexString(mod.ResolveSignature(tok))); } catch { sb.Append(":sigtok=").Append(tok); }
                                break;
                            }
                            case OperandType.InlineType:
                            {
                                int tok = BitConverter.ToInt32(il, p); p += 4;
                                try
                                {
                                    var rt = mod.ResolveType(tok, tArgs, mArgs);
                                    sb.Append(":ty=").Append(TypeSig(rt));
                                    if (rt?.TypeInitializer != null) AddDep(rt.TypeInitializer);
                                }
                                catch { sb.Append(":tytok=").Append(tok); }
                                break;
                            }
                            case OperandType.InlineField:
                            {
                                int tok = BitConverter.ToInt32(il, p); p += 4;
                                try
                                {
                                    var rf = mod.ResolveField(tok, tArgs, mArgs);
                                    sb.Append(":fld=").Append(TypeSig(rf.DeclaringType)).Append('.').Append(rf.Name).Append(':').Append(TypeSig(rf.FieldType)).Append(':').Append((int)rf.Attributes);
                                    if (rf.IsLiteral) sb.Append('=').Append(Convert.ToString(rf.GetRawConstantValue(), CultureInfo.InvariantCulture));
                                    if (rf.IsStatic && rf.DeclaringType?.TypeInitializer != null) AddDep(rf.DeclaringType.TypeInitializer);
                                }
                                catch { sb.Append(":fldtok=").Append(tok); }
                                break;
                            }
                            case OperandType.InlineMethod:
                            {
                                int tok = BitConverter.ToInt32(il, p); p += 4;
                                try
                                {
                                    var rm = mod.ResolveMethod(tok, tArgs, mArgs);
                                    sb.Append(":call=").Append(MethodCanonicalSig(rm));
                                    AddDep(rm);
                                    if (rm.DeclaringType?.TypeInitializer != null) AddDep(rm.DeclaringType.TypeInitializer);
                                }
                                catch { sb.Append(":mtok=").Append(tok); }
                                break;
                            }
                            case OperandType.InlineTok:
                            {
                                int tok = BitConverter.ToInt32(il, p); p += 4;
                                try
                                {
                                    var mem = mod.ResolveMember(tok, tArgs, mArgs);
                                    if (mem is Type mt) { sb.Append(":mty=").Append(TypeSig(mt)); if (mt.TypeInitializer != null) AddDep(mt.TypeInitializer); }
                                    else if (mem is FieldInfo mf) { sb.Append(":mfld=").Append(TypeSig(mf.DeclaringType)).Append('.').Append(mf.Name).Append(':').Append(TypeSig(mf.FieldType)); if (mf.IsStatic && mf.DeclaringType?.TypeInitializer != null) AddDep(mf.DeclaringType.TypeInitializer); }
                                    else if (mem is MethodBase mm) { sb.Append(":mm=").Append(MethodCanonicalSig(mm)); AddDep(mm); }
                                    else sb.Append(":mtok=").Append(mem?.Name);
                                }
                                catch { sb.Append(":rawtok=").Append(tok); }
                                break;
                            }
                            default:
                                throw new NotSupportedException("Unsupported CIL OperandType: " + op.OperandType);
                        }
                    }
                }
            }
            using var sha = SHA256.Create();
            string h = Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant();
            var res = (h, deps);
            sMethodDirectCache[mb] = res;
            return res;
        }

        static string GetMethodClosureHash(MethodInfo root)
        {
            if (root == null) return null;
            lock (sPtxasLock)
            {
                if (sMethodClosureCache.TryGetValue(root, out string cached)) return cached;
                try
                {
                    var visited = new HashSet<MethodBase>();
                    var q = new Queue<MethodBase>();
                    visited.Add(root);
                    q.Enqueue(root);
                    using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    sha.AppendData(Encoding.UTF8.GetBytes("ir_closure_v2|" + GetIlgpuHash() + "|"));
                    while (q.Count > 0)
                    {
                        var cur = q.Dequeue();
                        var (h, deps) = ComputeDirectMethodNode(cur);
                        sha.AppendData(Encoding.ASCII.GetBytes(h));
                        sha.AppendData(new byte[] { (byte)'\n' });
                        for (int i = 0; i < deps.Count; i++)
                            if (visited.Add(deps[i])) q.Enqueue(deps[i]);
                    }
                    string res = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
                    sMethodClosureCache[root] = res;
                    return res;
                }
                catch
                {
                    return null;
                }
            }
        }

        static string GetAssembliesHash()
        {
            lock (sPtxasLock)
            {
                if (sAsmHashChecked) return sAsmHash;
                sAsmHashChecked = true;
                try
                {
                    string loc1 = typeof(Gpu).Assembly.Location;
                    string loc2 = typeof(Context).Assembly.Location;
                    if (string.IsNullOrEmpty(loc1) || !File.Exists(loc1) || string.IsNullOrEmpty(loc2) || !File.Exists(loc2))
                        return sAsmHash = null;
                    using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    sha.AppendData(File.ReadAllBytes(loc1));
                    sha.AppendData(File.ReadAllBytes(loc2));
                    return sAsmHash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
                }
                catch { return sAsmHash = null; }
            }
        }

        static string GetIrPtxCacheFile(string cacheDir, string cudaArch, MethodInfo method)
        {
            if (cacheDir == null) return null;
            string irHash = GetMethodClosureHash(method);
            if (irHash == null) return null;
            using var sha = SHA256.Create();
            string h = Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes($"{irHash}|{cudaArch}|O1"))).ToLowerInvariant();
            return Path.Combine(cacheDir, "ptx_" + h + ".ptx");
        }

        static string GetFastIdxFile(string cacheDir, string cudaArch, int maxRegs, int optLevel, MethodInfo method, out string legacyIdxFile)
        {
            legacyIdxFile = null;
            if (cacheDir == null) return null;
            string asmHash = GetAssembliesHash();
            if (asmHash != null)
            {
                string lsig = $"{asmHash}|{cudaArch}|regs={maxRegs}|opt={optLevel}|{method.DeclaringType?.FullName}|{method.MetadataToken}|{method}";
                using var lsha = SHA256.Create();
                string lh = Convert.ToHexString(lsha.ComputeHash(Encoding.UTF8.GetBytes(lsig))).ToLowerInvariant();
                legacyIdxFile = Path.Combine(cacheDir, "idx_" + lh + ".txt");
            }
            string irHash = GetMethodClosureHash(method);
            if (irHash == null) return legacyIdxFile;
            string sig = $"{irHash}|{cudaArch}|regs={maxRegs}|opt={optLevel}";
            using var sha = SHA256.Create();
            string h = Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(sig))).ToLowerInvariant();
            return Path.Combine(cacheDir, "ilidx_" + h + ".txt");
        }

        static void SaveFastIdx(PreparedCubinKernel spec)
        {
            if (string.IsNullOrEmpty(spec.CacheKey) || string.IsNullOrEmpty(spec.EntryName)) return;
            foreach (var target in new[] { spec.FastIdxFile, spec.LegacyIdxFile })
            {
                if (string.IsNullOrEmpty(target)) continue;
                string tmp = $"{target}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
                try
                {
                    File.WriteAllText(tmp, spec.CacheKey + "\n" + spec.EntryName, Encoding.ASCII);
                    File.Move(tmp, target, overwrite: true);
                }
                catch { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
            }
        }

        static void SavePtxCache(string ptxFile, string entryName, string realPtx)
        {
            if (string.IsNullOrEmpty(ptxFile) || string.IsNullOrEmpty(entryName) || string.IsNullOrEmpty(realPtx)) return;
            if (File.Exists(ptxFile)) return;
            string tmp = $"{ptxFile}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
            try
            {
                using (var sw = new StreamWriter(tmp, false, Encoding.ASCII, 65536))
                {
                    sw.Write("// ENTRY:");
                    sw.WriteLine(entryName);
                    sw.Write(realPtx);
                }
                File.Move(tmp, ptxFile, overwrite: true);
            }
            catch { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
        }

        static bool TryLoadPtxCache(string ptxFile, string[] fallbackDirs, out string entryName, out string realPtx)
        {
            entryName = null; realPtx = null;
            if (string.IsNullOrEmpty(ptxFile)) return false;
            string src = File.Exists(ptxFile) ? ptxFile : null;
            if (src == null && fallbackDirs != null)
            {
                string fn = Path.GetFileName(ptxFile);
                for (int d = 0; d < fallbackDirs.Length; d++)
                {
                    string fb = Path.Combine(fallbackDirs[d], fn);
                    if (File.Exists(fb)) { src = fb; break; }
                }
            }
            if (src == null) return false;
            try
            {
                string raw = File.ReadAllText(src, Encoding.ASCII);
                if (!raw.StartsWith("// ENTRY:", StringComparison.Ordinal)) return false;
                int nl = raw.IndexOf('\n');
                if (nl <= 9 || nl + 1 >= raw.Length) return false;
                entryName = raw.Substring(9, nl - 9).Trim();
                realPtx = raw.Substring(nl + 1);
                if (entryName.Length == 0 || realPtx.Length < 32) return false;
                if (!string.Equals(src, ptxFile, StringComparison.OrdinalIgnoreCase))
                    SavePtxCache(ptxFile, entryName, realPtx);
                return true;
            }
            catch { return false; }
        }

        static int GetJitOptLevel() => Environment.GetEnvironmentVariable("GPUSIM_FAST_JIT") == "1" ? 1 : 4;

        static string GetDefaultOsCacheDir()
            => OperatingSystem.IsWindows()
                ? Path.Combine(Program.DefaultWork, "ptx_cache")
                : (Directory.Exists("/dev/shm") ? "/dev/shm/gpusim_ptx_cache" : "/tmp/gpusim_cubin_cache");

        static string[] GetFallbackCacheDirs(string primaryDir)
        {
            var list = new List<string>(2);
            string pFull = primaryDir != null ? Path.GetFullPath(primaryDir) : null;
            void AddCand(string d)
            {
                if (string.IsNullOrEmpty(d) || !Directory.Exists(d)) return;
                string f = Path.GetFullPath(d);
                if (pFull != null && string.Equals(pFull, f, StringComparison.OrdinalIgnoreCase)) return;
                for (int i = 0; i < list.Count; i++)
                    if (string.Equals(list[i], f, StringComparison.OrdinalIgnoreCase)) return;
                list.Add(f);
            }
            if (OperatingSystem.IsWindows())
            {
                AddCand(Path.Combine(Program.DefaultWork, "ptx_cache"));
                AddCand(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GpuSim", "CubinCache"));
            }
            else
            {
                AddCand(Path.Combine(Program.DefaultWork, "ptx_cache"));
                AddCand("/tmp/gpusim_cubin_cache");
            }
            return list.Count > 0 ? list.ToArray() : null;
        }

        public static string GetCubinCacheDir()
        {
            if (Environment.GetEnvironmentVariable("GPUSIM_NO_PTX_CACHE") == "1" || Environment.GetEnvironmentVariable("GPUSIM_NO_CUBIN_CACHE") == "1")
                return null;
            string envPtx = Environment.GetEnvironmentVariable("GPUSIM_PTX_CACHE");
            string envCubin = Environment.GetEnvironmentVariable("GPUSIM_CUBIN_CACHE");
            string dir = !string.IsNullOrWhiteSpace(envPtx)
                ? envPtx.Trim()
                : !string.IsNullOrWhiteSpace(envCubin)
                    ? envCubin.Trim()
                    : GetDefaultOsCacheDir();
            try { Directory.CreateDirectory(dir); return dir; }
            catch { return null; }
        }

        static string FindPtxas()
        {
            lock (sPtxasLock)
            {
                if (sPtxasChecked) return sPtxasPath;
                sPtxasChecked = true;
                string exe = OperatingSystem.IsWindows() ? "ptxas.exe" : "ptxas";
                string envPtxas = Environment.GetEnvironmentVariable("GPUSIM_PTXAS");
                if (!string.IsNullOrWhiteSpace(envPtxas) && File.Exists(envPtxas.Trim())) return sPtxasPath = envPtxas.Trim();

                string pathEnv = Environment.GetEnvironmentVariable("PATH");
                if (!string.IsNullOrEmpty(pathEnv))
                {
                    foreach (var raw in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                    {
                        try { string cand = Path.Combine(raw.Trim(), exe); if (File.Exists(cand)) return sPtxasPath = cand; }
                        catch { }
                    }
                }

                string cudaPath = Environment.GetEnvironmentVariable("CUDA_PATH");
                if (!string.IsNullOrWhiteSpace(cudaPath))
                {
                    try { string cand = Path.Combine(cudaPath.Trim(), "bin", exe); if (File.Exists(cand)) return sPtxasPath = cand; }
                    catch { }
                }

                if (OperatingSystem.IsWindows())
                {
                    const string root = @"C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA";
                    if (Directory.Exists(root))
                    {
                        try
                        {
                            var dirs = Directory.GetDirectories(root, "v*")
                                .OrderByDescending(d => Version.TryParse(Path.GetFileName(d).TrimStart('v', 'V'), out var v) ? v : new Version(0, 0))
                                .ThenByDescending(d => d, StringComparer.OrdinalIgnoreCase);
                            foreach (var d in dirs)
                            {
                                string cand = Path.Combine(d, "bin", "ptxas.exe");
                                if (File.Exists(cand)) return sPtxasPath = cand;
                            }
                        }
                        catch { }
                    }
                }
                else
                {
                    if (File.Exists("/usr/local/cuda/bin/ptxas")) return sPtxasPath = "/usr/local/cuda/bin/ptxas";
                    try
                    {
                        if (Directory.Exists("/usr/local"))
                        {
                            var dirs = Directory.GetDirectories("/usr/local", "cuda-*")
                                .OrderByDescending(d => Version.TryParse(Path.GetFileName(d).Substring(5), out var v) ? v : new Version(0, 0))
                                .ThenByDescending(d => d, StringComparer.Ordinal);
                            foreach (var d in dirs)
                            {
                                string cand = Path.Combine(d, "bin", "ptxas");
                                if (File.Exists(cand)) return sPtxasPath = cand;
                            }
                        }
                    }
                    catch { }
                    if (File.Exists("/usr/bin/ptxas")) return sPtxasPath = "/usr/bin/ptxas";
                }
                return sPtxasPath = null;
            }
        }

        static bool IsIdentStart(char c) => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || c == '_';
        static bool IsIdentPart(char c) => IsIdentStart(c) || (c >= '0' && c <= '9');

        /// <summary>ILGPU はプロセス共通の通し番号を局所識別子 (_3037684, L_30377560 等) に振るため、 出現順の正規化を施した上で SHA-256 を取る。
        /// これにより別カーネルの編集や起動順の違いでも未変更カーネルは 100% キャッシュに当たり、 命令・定数・型・上限・SM が 1 ビットでも変われば別鍵になる。</summary>
        static string ComputeCubinCacheKey(string cudaArch, int maxRegs, int optLevel, string realPtx, string entryName)
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] hdr = Encoding.UTF8.GetBytes($"{cudaArch}|regs={maxRegs}|opt={optLevel}|{entryName}|");
            sha.AppendData(hdr);

            var map = new Dictionary<string, string>(4096, StringComparer.Ordinal);
            int n = realPtx.Length;
            byte[] buf = new byte[65536];
            int bPos = 0;
            void Flush() { if (bPos > 0) { sha.AppendData(buf, 0, bPos); bPos = 0; } }
            void PutStr(string s, int start, int len)
            {
                for (int k = 0; k < len; k++)
                {
                    char ch = s[start + k];
                    if (ch <= 0x7F)
                    {
                        if (bPos >= buf.Length) Flush();
                        buf[bPos++] = (byte)ch;
                    }
                    else
                    {
                        if (bPos + 2 > buf.Length) Flush();
                        buf[bPos++] = (byte)(ch & 0xFF);
                        buf[bPos++] = (byte)(ch >> 8);
                    }
                }
            }

            int lastEmit = 0, i = 0;
            while (i < n)
            {
                char c = realPtx[i];
                if (IsIdentStart(c) && (i == 0 || (realPtx[i - 1] != '.' && realPtx[i - 1] != '%' && realPtx[i - 1] != '$' && !IsIdentPart(realPtx[i - 1]))))
                {
                    int start = i;
                    i++;
                    while (i < n && IsIdentPart(realPtx[i])) i++;
                    if (i < n && realPtx[i] == '.') continue;
                    int lastDigit = i - 1;
                    if (realPtx[lastDigit] >= '0' && realPtx[lastDigit] <= '9')
                    {
                        int u = lastDigit;
                        while (u > start && realPtx[u] >= '0' && realPtx[u] <= '9') u--;
                        if (u > start && realPtx[u] == '_')
                        {
                            if (u - start == 2 && realPtx[start] == 's' && realPtx[start + 1] == 'm') continue;   // .target sm_80 等はそのまま残す
                            string tok = realPtx.Substring(start, i - start);
                            if (tok != entryName)
                            {
                                if (!map.TryGetValue(tok, out string rep))
                                {
                                    rep = realPtx.Substring(start, u - start) + "#" + map.Count.ToString();
                                    map[tok] = rep;
                                }
                                if (start > lastEmit) PutStr(realPtx, lastEmit, start - lastEmit);
                                PutStr(rep, 0, rep.Length);
                                lastEmit = i;
                            }
                        }
                    }
                }
                else i++;
            }
            if (lastEmit < n) PutStr(realPtx, lastEmit, n - lastEmit);
            Flush();
            return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
        }

        static bool IsValidCubin(byte[] b) => b != null && b.Length >= 16 && b[0] == 0x7F && b[1] == (byte)'E' && b[2] == (byte)'L' && b[3] == (byte)'F';

        static string BuildStubPtx(string realPtx, string entryName)
        {
            string marker = ".visible .entry " + entryName + "(";
            int idx = realPtx.IndexOf(marker, StringComparison.Ordinal);
            if (idx < 0) { marker = ".entry " + entryName + "("; idx = realPtx.IndexOf(marker, StringComparison.Ordinal); }
            if (idx < 0) return null;
            int openBrace = realPtx.IndexOf('{', idx);
            if (openBrace < 0) return null;

            var sb = new StringBuilder(openBrace - idx + 128);
            using (var sr = new StringReader(realPtx))
            {
                string ln;
                while ((ln = sr.ReadLine()) != null)
                {
                    string t = ln.TrimStart();
                    if (t.StartsWith(".version ", StringComparison.Ordinal) || t.StartsWith(".target ", StringComparison.Ordinal) || t.StartsWith(".address_size ", StringComparison.Ordinal))
                        sb.AppendLine(ln);
                    else if (t.StartsWith(".visible ", StringComparison.Ordinal) || t.StartsWith(".func ", StringComparison.Ordinal) || t.StartsWith(".entry ", StringComparison.Ordinal) || t.StartsWith(".const ", StringComparison.Ordinal) || t.StartsWith(".global ", StringComparison.Ordinal))
                        break;
                }
            }
            sb.Append(realPtx, idx, openBrace - idx);
            sb.AppendLine("{\n\tret;\n}");
            return sb.ToString();
        }

        static byte[] TryReadValidCubin(string primaryFile, string[] fallbackDirs, string key)
        {
            if (primaryFile != null && File.Exists(primaryFile))
            {
                try
                {
                    var b = File.ReadAllBytes(primaryFile);
                    if (IsValidCubin(b)) return b;
                }
                catch { }
            }
            if (fallbackDirs != null && !string.IsNullOrEmpty(key))
            {
                for (int d = 0; d < fallbackDirs.Length; d++)
                {
                    string fb = Path.Combine(fallbackDirs[d], key + ".cubin");
                    if (!File.Exists(fb)) continue;
                    try
                    {
                        var b = File.ReadAllBytes(fb);
                        if (IsValidCubin(b))
                        {
                            if (primaryFile != null)
                            {
                                string tmp = $"{primaryFile}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
                                try { File.WriteAllBytes(tmp, b); File.Move(tmp, primaryFile, overwrite: true); }
                                catch { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
                            }
                            return b;
                        }
                    }
                    catch { }
                }
            }
            return null;
        }

        static PreparedCubinKernel TryPrepareFromFastIdx(string cacheDir, string[] fallbackDirs, string arch, int mr, int opt, MethodInfo method, out string idxFile, out string legacyIdxFile, out string ptxFile)
        {
            idxFile = GetFastIdxFile(cacheDir, arch, mr, opt, method, out legacyIdxFile);
            ptxFile = GetIrPtxCacheFile(cacheDir, arch, method);
            if (cacheDir == null) return null;

            var cands = new List<string>(6);
            if (idxFile != null) cands.Add(idxFile);
            if (legacyIdxFile != null && legacyIdxFile != idxFile) cands.Add(legacyIdxFile);
            if (fallbackDirs != null)
            {
                for (int d = 0; d < fallbackDirs.Length; d++)
                {
                    if (idxFile != null) cands.Add(Path.Combine(fallbackDirs[d], Path.GetFileName(idxFile)));
                    if (legacyIdxFile != null) cands.Add(Path.Combine(fallbackDirs[d], Path.GetFileName(legacyIdxFile)));
                }
            }

            for (int c = 0; c < cands.Count; c++)
            {
                string f = cands[c];
                if (f == null || !File.Exists(f)) continue;
                try
                {
                    var lines = File.ReadAllLines(f, Encoding.ASCII);
                    if (lines.Length < 2) continue;
                    string key = lines[0].Trim();
                    string entryName = lines[1].Trim();
                    if (key.Length == 0 || entryName.Length == 0) continue;
                    string cacheFile = Path.Combine(cacheDir, key + ".cubin");
                    byte[] bytes = TryReadValidCubin(cacheFile, fallbackDirs, key);
                    if (bytes == null) continue;
                    var spec = new PreparedCubinKernel
                    {
                        Method = method,
                        MaxRegs = mr,
                        OptLevel = opt,
                        CudaArch = arch,
                        Compiled = null,
                        RealPtx = null,
                        EntryName = entryName,
                        CacheKey = key,
                        CacheFile = cacheFile,
                        PtxCacheFile = ptxFile,
                        FastIdxFile = idxFile,
                        LegacyIdxFile = legacyIdxFile,
                        CubinBytes = bytes,
                        CacheHit = true,
                        PtxCacheHit = ptxFile != null && File.Exists(ptxFile),
                    };
                    if ((idxFile != null && !File.Exists(idxFile)) || (legacyIdxFile != null && !File.Exists(legacyIdxFile)))
                        SaveFastIdx(spec);
                    return spec;
                }
                catch { }
            }
            return null;
        }

        static PreparedCubinKernel FinishPreparedFromPtxOrCompiled(PTXCompiledKernel ck, string realPtx, string entryName, bool ptxCacheHit, bool keepCompiledOnMainCtx, string cacheDir, string[] fallbackDirs, string idxFile, string legacyIdxFile, string ptxFile, string arch, int mr, int opt, MethodInfo method)
        {
            if (!ptxCacheHit && ptxFile != null)
                SavePtxCache(ptxFile, entryName, realPtx);
            string key = ComputeCubinCacheKey(arch, mr, opt, realPtx, entryName);
            string cacheFile = cacheDir != null ? Path.Combine(cacheDir, key + ".cubin") : null;
            byte[] cubin = TryReadValidCubin(cacheFile, fallbackDirs, key);
            bool hit = cubin != null;
            var spec = new PreparedCubinKernel
            {
                Method = method,
                MaxRegs = mr,
                OptLevel = opt,
                CudaArch = arch,
                Compiled = keepCompiledOnMainCtx ? ck : null,
                RealPtx = realPtx,
                EntryName = entryName,
                CacheKey = key,
                CacheFile = cacheFile,
                PtxCacheFile = ptxFile,
                FastIdxFile = idxFile,
                LegacyIdxFile = legacyIdxFile,
                CubinBytes = cubin,
                CacheHit = hit,
                PtxCacheHit = ptxCacheHit,
            };
            if (hit) SaveFastIdx(spec);
            return spec;
        }

        public static PreparedCubinKernel[] PrepareExplicitKernelsParallel(CudaAccelerator cudaAcc, IReadOnlyList<(MethodInfo method, int maxRegs)> items)
        {
            if (items == null || items.Count == 0) return Array.Empty<PreparedCubinKernel>();
            var res = new PreparedCubinKernel[items.Count];
            string cacheDir = GetCubinCacheDir();
            string[] fallbackDirs = GetFallbackCacheDirs(cacheDir);
            int opt = GetJitOptLevel();
            var archObj = cudaAcc.Architecture;
            string arch = $"sm_{archObj.Major}{archObj.Minor}";
            var idxFiles = new string[items.Count];
            var legacyIdxFiles = new string[items.Count];
            var ptxFiles = new string[items.Count];
            var misses = new List<int>(items.Count);

            for (int i = 0; i < items.Count; i++)
            {
                int mr = items[i].maxRegs > 0 ? items[i].maxRegs : 0;
                var hitSpec = TryPrepareFromFastIdx(cacheDir, fallbackDirs, arch, mr, opt, items[i].method, out string idxF, out string legIdxF, out string ptxF);
                idxFiles[i] = idxF;
                legacyIdxFiles[i] = legIdxF;
                ptxFiles[i] = ptxF;
                if (hitSpec != null) res[i] = hitSpec;
                else misses.Add(i);
            }
            if (misses.Count == 0) return res;

            var ilgpuMisses = new List<int>(misses.Count);
            for (int m = 0; m < misses.Count; m++)
            {
                int idx = misses[m];
                var item = items[idx];
                int mr = item.maxRegs > 0 ? item.maxRegs : 0;
                if (TryLoadPtxCache(ptxFiles[idx], fallbackDirs, out string cachedEntry, out string cachedPtx))
                {
                    res[idx] = FinishPreparedFromPtxOrCompiled(null, cachedPtx, cachedEntry, true, false, cacheDir, fallbackDirs, idxFiles[idx], legacyIdxFiles[idx], ptxFiles[idx], arch, mr, opt, item.method);
                }
                else
                {
                    ilgpuMisses.Add(idx);
                }
            }

            for (int m = 0; m < ilgpuMisses.Count; m++)
            {
                int idx = ilgpuMisses[m];
                var item = items[idx];
                int mr = item.maxRegs > 0 ? item.maxRegs : 0;
                var ep = EntryPointDescription.FromExplicitlyGroupedKernel(item.method);
                var ck = (PTXCompiledKernel)cudaAcc.Backend.Compile(ep, KernelSpecialization.Empty);
                res[idx] = FinishPreparedFromPtxOrCompiled(ck, ck.PTXAssembly, ck.Name, false, true, cacheDir, fallbackDirs, idxFiles[idx], legacyIdxFiles[idx], ptxFiles[idx], arch, mr, opt, item.method);
            }
            return res;
        }

        public static PreparedCubinKernel PrepareExplicitKernel(CudaAccelerator cudaAcc, MethodInfo method, int maxRegs)
            => PrepareExplicitKernelsParallel(cudaAcc, new[] { (method, maxRegs) })[0];

        static byte[] TryCompileViaPtxas(string ptxasPath, PreparedCubinKernel spec)
        {
            if (string.IsNullOrEmpty(ptxasPath) || sPtxasIncompatible || string.IsNullOrEmpty(spec.RealPtx)) return null;
            string dir = spec.CacheFile != null ? Path.GetDirectoryName(spec.CacheFile) : Path.GetTempPath();
            string tag = $"{spec.CacheKey}.{Environment.ProcessId}.{Guid.NewGuid():N}";
            string tmpPtx = Path.Combine(dir, tag + ".ptx");
            string tmpCubin = Path.Combine(dir, tag + ".cubin");
            try
            {
                File.WriteAllText(tmpPtx, spec.RealPtx, Encoding.ASCII);
                var psi = new ProcessStartInfo(ptxasPath)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                psi.ArgumentList.Add("-arch=" + spec.CudaArch);
                psi.ArgumentList.Add("-O" + spec.OptLevel);
                if (spec.MaxRegs > 0) psi.ArgumentList.Add("--maxrregcount=" + spec.MaxRegs);
                psi.ArgumentList.Add("-o");
                psi.ArgumentList.Add(tmpCubin);
                psi.ArgumentList.Add(tmpPtx);

                using var proc = Process.Start(psi);
                if (proc == null) return null;
                var outTask = proc.StandardOutput.ReadToEndAsync();
                var errTask = proc.StandardError.ReadToEndAsync();
                proc.WaitForExit();
                string stderr = errTask.GetAwaiter().GetResult();
                outTask.GetAwaiter().GetResult();
                if (proc.ExitCode != 0 || !File.Exists(tmpCubin))
                {
                    if (stderr != null && (stderr.Contains("Unsupported .version") || stderr.Contains("not defined for option 'gpu-name'")))
                        sPtxasIncompatible = true;
                    return null;
                }
                byte[] cubin = File.ReadAllBytes(tmpCubin);
                if (!IsValidCubin(cubin)) return null;
                if (spec.CacheFile != null)
                {
                    try { File.Move(tmpCubin, spec.CacheFile, overwrite: true); }
                    catch { }
                }
                return cubin;
            }
            catch { return null; }
            finally
            {
                try { if (File.Exists(tmpPtx)) File.Delete(tmpPtx); } catch { }
                try { if (File.Exists(tmpCubin)) File.Delete(tmpCubin); } catch { }
            }
        }

        static byte[] TryCompileViaCuLink(IntPtr cudaCtxPtr, PreparedCubinKernel spec)
        {
            if (string.IsNullOrEmpty(spec.RealPtx)) return null;
            try
            {
                cuCtxSetCurrent(cudaCtxPtr);
                var optList = new List<int>(2);
                var valList = new List<IntPtr>(2);
                if (spec.MaxRegs > 0) { optList.Add(0 /* CU_JIT_MAX_REGISTERS */); valList.Add((IntPtr)spec.MaxRegs); }
                if (spec.OptLevel != 4) { optList.Add(7 /* CU_JIT_OPTIMIZATION_LEVEL */); valList.Add((IntPtr)spec.OptLevel); }
                int e1 = cuLinkCreate_v2(optList.Count, optList.Count > 0 ? optList.ToArray() : null, valList.Count > 0 ? valList.ToArray() : null, out IntPtr state);
                if (e1 != 0 || state == IntPtr.Zero) return null;
                try
                {
                    byte[] ptxBytes = Encoding.ASCII.GetBytes(spec.RealPtx + (char)0);
                    int e2 = cuLinkAddData_v2(state, 1 /* CU_JIT_INPUT_PTX */, ptxBytes, (nuint)ptxBytes.Length, spec.EntryName, 0, null, null);
                    if (e2 != 0) return null;
                    int e3 = cuLinkComplete(state, out IntPtr cubinPtr, out nuint cubinSize);
                    if (e3 != 0 || cubinPtr == IntPtr.Zero || cubinSize == 0) return null;
                    var cubin = new byte[(int)cubinSize];
                    Marshal.Copy(cubinPtr, cubin, 0, cubin.Length);
                    if (!IsValidCubin(cubin)) return null;
                    if (spec.CacheFile != null)
                    {
                        string tmp = $"{spec.CacheFile}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
                        try
                        {
                            File.WriteAllBytes(tmp, cubin);
                            File.Move(tmp, spec.CacheFile, overwrite: true);
                        }
                        catch { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
                    }
                    return cubin;
                }
                finally { cuLinkDestroy(state); }
            }
            catch { return null; }
        }

        static void CompileCubinMiss(IntPtr cudaCtxPtr, string ptxasPath, PreparedCubinKernel spec)
        {
            byte[] cubin = TryCompileViaPtxas(ptxasPath, spec) ?? TryCompileViaCuLink(cudaCtxPtr, spec);
            spec.CubinBytes = cubin;
            if (cubin != null) SaveFastIdx(spec);
        }

        public static void PrecompileCubinsParallel(CudaAccelerator cudaAcc, IReadOnlyList<PreparedCubinKernel> specs)
        {
            if (specs == null || specs.Count == 0) return;
            var groups = specs.Where(s => s != null && s.CubinBytes == null).GroupBy(s => s.CacheKey, StringComparer.Ordinal).ToList();
            if (groups.Count == 0) return;
            string ptxasPath = FindPtxas();
            IntPtr ctxPtr = cudaAcc.NativePtr;
            if (groups.Count == 1)
            {
                var rep = groups[0].First();
                CompileCubinMiss(ctxPtr, ptxasPath, rep);
                foreach (var dup in groups[0]) { dup.CubinBytes = rep.CubinBytes; if (dup.CubinBytes != null) SaveFastIdx(dup); }
            }
            else
            {
                int dop = Math.Max(1, Math.Min(groups.Count, Environment.ProcessorCount));
                Parallel.ForEach(groups, new ParallelOptions { MaxDegreeOfParallelism = dop }, grp =>
                {
                    var rep = grp.First();
                    CompileCubinMiss(ctxPtr, ptxasPath, rep);
                    foreach (var dup in grp) { dup.CubinBytes = rep.CubinBytes; if (dup.CubinBytes != null) SaveFastIdx(dup); }
                });
                cuCtxSetCurrent(ctxPtr);
            }
        }

        static void EnsureRealPtx(CudaAccelerator cudaAcc, PreparedCubinKernel spec)
        {
            if (!string.IsNullOrEmpty(spec.RealPtx)) return;
            if (spec.PtxCacheFile != null && TryLoadPtxCache(spec.PtxCacheFile, GetFallbackCacheDirs(Path.GetDirectoryName(spec.PtxCacheFile)), out string entry, out string ptx))
            {
                spec.EntryName = entry;
                spec.RealPtx = ptx;
                spec.PtxCacheHit = true;
                return;
            }
            var ep = EntryPointDescription.FromExplicitlyGroupedKernel(spec.Method);
            var ck = (PTXCompiledKernel)cudaAcc.Backend.Compile(ep, KernelSpecialization.Empty);
            spec.Compiled = ck;
            spec.RealPtx = ck.PTXAssembly;
            spec.EntryName = ck.Name;
            if (spec.PtxCacheFile != null) SavePtxCache(spec.PtxCacheFile, spec.EntryName, spec.RealPtx);
        }

        public static Kernel LoadPreparedKernel(CudaAccelerator cudaAcc, PreparedCubinKernel spec)
        {
            cuCtxSetCurrent(cudaAcc.NativePtr);
            if (sCudaModField == null || sCudaFnField == null)
            {
                EnsureRealPtx(cudaAcc, spec);
                return cudaAcc.LoadKernel(spec.Compiled);
            }

            Kernel k = null;
            var emptyMi = BuildEmptyStubMethod(spec.Method);
            if (emptyMi != null)
            {
                var stubCk = cudaAcc.CompileKernel(EntryPointDescription.FromExplicitlyGroupedKernel(emptyMi));
                k = cudaAcc.LoadKernel(stubCk);
            }
            else
            {
                EnsureRealPtx(cudaAcc, spec);
                if (spec.Compiled == null)
                    spec.Compiled = (PTXCompiledKernel)cudaAcc.Backend.Compile(EntryPointDescription.FromExplicitlyGroupedKernel(spec.Method), KernelSpecialization.Empty);
                string stubPtx = sPtxBackingField != null ? BuildStubPtx(spec.RealPtx, spec.EntryName) : null;
                if (stubPtx == null)
                {
                    var kDirect = cudaAcc.LoadKernel(spec.Compiled);
                    if (spec.MaxRegs > 0 || spec.OptLevel != 4)
                        ReplaceModuleViaJit(kDirect, spec.RealPtx, spec.EntryName, spec.MaxRegs, spec.OptLevel);
                    return kDirect;
                }
                sPtxBackingField.SetValue(spec.Compiled, stubPtx);
                try { k = cudaAcc.LoadKernel(spec.Compiled); }
                finally { sPtxBackingField.SetValue(spec.Compiled, spec.RealPtx); }
            }

            IntPtr mod = IntPtr.Zero, fn = IntPtr.Zero;
            bool loaded = false;
            if (spec.CubinBytes != null)
            {
                int e1 = cuModuleLoadData(out mod, spec.CubinBytes);
                if (e1 == 0 && mod != IntPtr.Zero)
                {
                    int e2 = cuModuleGetFunction(out fn, mod, spec.EntryName);
                    if (e2 == 0 && fn != IntPtr.Zero) loaded = true;
                    else { cuModuleUnload(mod); mod = IntPtr.Zero; }
                }
                if (!loaded && spec.CacheHit)
                {
                    if (spec.CacheFile != null) { try { File.Delete(spec.CacheFile); } catch { } }
                    if (spec.FastIdxFile != null) { try { File.Delete(spec.FastIdxFile); } catch { } }
                    spec.CacheHit = false;
                    spec.CubinBytes = null;
                    EnsureRealPtx(cudaAcc, spec);
                    CompileCubinMiss(cudaAcc.NativePtr, FindPtxas(), spec);
                    if (spec.CubinBytes != null)
                    {
                        int r1 = cuModuleLoadData(out mod, spec.CubinBytes);
                        if (r1 == 0 && mod != IntPtr.Zero)
                        {
                            int r2 = cuModuleGetFunction(out fn, mod, spec.EntryName);
                            if (r2 == 0 && fn != IntPtr.Zero) loaded = true;
                            else { cuModuleUnload(mod); mod = IntPtr.Zero; }
                        }
                    }
                }
            }

            if (loaded)
            {
                cuModuleUnload((IntPtr)sCudaModField.GetValue(k));
                sCudaModField.SetValue(k, mod);
                sCudaFnField.SetValue(k, fn);
            }
            else
            {
                EnsureRealPtx(cudaAcc, spec);
                ReplaceModuleViaJit(k, spec.RealPtx, spec.EntryName, spec.MaxRegs, spec.OptLevel);
            }
            return k;
        }

        static void ReplaceModuleViaJit(Kernel k, string realPtx, string entryName, int maxRegs, int optLevel)
        {
            if (sCudaModField == null || sCudaFnField == null) throw new Exception("ILGPU の CudaKernel の欄が見つからない");
            var optList = new List<int>(2);
            var valList = new List<IntPtr>(2);
            if (maxRegs > 0) { optList.Add(0 /* CU_JIT_MAX_REGISTERS */); valList.Add((IntPtr)maxRegs); }
            if (optLevel != 4) { optList.Add(7 /* CU_JIT_OPTIMIZATION_LEVEL */); valList.Add((IntPtr)optLevel); }
            var img = Encoding.ASCII.GetBytes(realPtx + (char)0);
            int e = cuModuleLoadDataEx(out IntPtr mod, img, optList.Count, optList.Count > 0 ? optList.ToArray() : null, valList.Count > 0 ? valList.ToArray() : null);
            if (e != 0) throw new Exception("PTX の JIT に失敗: CUDA の誤り " + e);
            e = cuModuleGetFunction(out IntPtr fn, mod, entryName);
            if (e != 0) { cuModuleUnload(mod); throw new Exception("JIT したカーネルの入口が取れない: CUDA の誤り " + e); }
            cuModuleUnload((IntPtr)sCudaModField.GetValue(k));
            sCudaModField.SetValue(k, mod);
            sCudaFnField.SetValue(k, fn);
        }

        public static TLauncher LoadPreparedExplicitKernel<TLauncher>(CudaAccelerator cudaAcc, PreparedCubinKernel spec) where TLauncher : Delegate
            => LoadPreparedKernel(cudaAcc, spec).CreateLauncherDelegate<TLauncher>();

        public static Action<KernelConfig, T1, T2> LoadPreparedStreamKernel<T1, T2>(CudaAccelerator cudaAcc, PreparedCubinKernel spec)
            where T1 : struct where T2 : struct
        {
            var exp = LoadPreparedKernel(cudaAcc, spec).CreateLauncherDelegate<Action<AcceleratorStream, KernelConfig, T1, T2>>();
            return (cfg, a1, a2) => exp(cudaAcc.DefaultStream, cfg, a1, a2);
        }

        public static Action<KernelConfig, T1, T2, T3> LoadPreparedStreamKernel<T1, T2, T3>(CudaAccelerator cudaAcc, PreparedCubinKernel spec)
            where T1 : struct where T2 : struct where T3 : struct
        {
            var exp = LoadPreparedKernel(cudaAcc, spec).CreateLauncherDelegate<Action<AcceleratorStream, KernelConfig, T1, T2, T3>>();
            return (cfg, a1, a2, a3) => exp(cudaAcc.DefaultStream, cfg, a1, a2, a3);
        }

        public static Action<KernelConfig, T1, T2, T3, T4> LoadPreparedStreamKernel<T1, T2, T3, T4>(CudaAccelerator cudaAcc, PreparedCubinKernel spec)
            where T1 : struct where T2 : struct where T3 : struct where T4 : struct
        {
            var exp = LoadPreparedKernel(cudaAcc, spec).CreateLauncherDelegate<Action<AcceleratorStream, KernelConfig, T1, T2, T3, T4>>();
            return (cfg, a1, a2, a3, a4) => exp(cudaAcc.DefaultStream, cfg, a1, a2, a3, a4);
        }

        public static Action<KernelConfig, T1, T2, T3, T4, T5> LoadPreparedStreamKernel<T1, T2, T3, T4, T5>(CudaAccelerator cudaAcc, PreparedCubinKernel spec)
            where T1 : struct where T2 : struct where T3 : struct where T4 : struct where T5 : struct
        {
            var exp = LoadPreparedKernel(cudaAcc, spec).CreateLauncherDelegate<Action<AcceleratorStream, KernelConfig, T1, T2, T3, T4, T5>>();
            return (cfg, a1, a2, a3, a4, a5) => exp(cudaAcc.DefaultStream, cfg, a1, a2, a3, a4, a5);
        }

        public static Action<KernelConfig, T1, T2, T3, T4, T5, T6> LoadPreparedStreamKernel<T1, T2, T3, T4, T5, T6>(CudaAccelerator cudaAcc, PreparedCubinKernel spec)
            where T1 : struct where T2 : struct where T3 : struct where T4 : struct where T5 : struct where T6 : struct
        {
            var exp = LoadPreparedKernel(cudaAcc, spec).CreateLauncherDelegate<Action<AcceleratorStream, KernelConfig, T1, T2, T3, T4, T5, T6>>();
            return (cfg, a1, a2, a3, a4, a5, a6) => exp(cudaAcc.DefaultStream, cfg, a1, a2, a3, a4, a5, a6);
        }

        public static Action<KernelConfig, T1, T2, T3, T4, T5, T6, T7> LoadPreparedStreamKernel<T1, T2, T3, T4, T5, T6, T7>(CudaAccelerator cudaAcc, PreparedCubinKernel spec)
            where T1 : struct where T2 : struct where T3 : struct where T4 : struct where T5 : struct where T6 : struct where T7 : struct
        {
            var exp = LoadPreparedKernel(cudaAcc, spec).CreateLauncherDelegate<Action<AcceleratorStream, KernelConfig, T1, T2, T3, T4, T5, T6, T7>>();
            return (cfg, a1, a2, a3, a4, a5, a6, a7) => exp(cudaAcc.DefaultStream, cfg, a1, a2, a3, a4, a5, a6, a7);
        }

        public static Action<KernelConfig, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10> LoadPreparedStreamKernel<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(CudaAccelerator cudaAcc, PreparedCubinKernel spec)
            where T1 : struct where T2 : struct where T3 : struct where T4 : struct where T5 : struct where T6 : struct where T7 : struct where T8 : struct where T9 : struct where T10 : struct
        {
            var exp = LoadPreparedKernel(cudaAcc, spec).CreateLauncherDelegate<Action<AcceleratorStream, KernelConfig, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>>();
            return (cfg, a1, a2, a3, a4, a5, a6, a7, a8, a9, a10) => exp(cudaAcc.DefaultStream, cfg, a1, a2, a3, a4, a5, a6, a7, a8, a9, a10);
        }

        public static Action<KernelConfig, T1, T2, T3, T4, T5, T6, T7, T8, T9, T10> LoadCachedStreamKernel<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(
            Accelerator acc, Action<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10> action, int maxRegs, out bool cacheHit)
            where T1 : struct where T2 : struct where T3 : struct where T4 : struct where T5 : struct where T6 : struct where T7 : struct where T8 : struct where T9 : struct where T10 : struct
        {
            if (acc is CudaAccelerator cudaAcc && action.Target == null)
            {
                var spec = PrepareExplicitKernel(cudaAcc, action.Method, maxRegs);
                cacheHit = spec.CacheHit;
                if (spec.CubinBytes == null) PrecompileCubinsParallel(cudaAcc, new[] { spec });
                return LoadPreparedStreamKernel<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(cudaAcc, spec);
            }
            cacheHit = false;
            var k0 = acc.LoadStreamKernel<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(action);
            if (acc is CudaAccelerator && maxRegs > 0) LimitRegisters(k0, maxRegs);
            return k0;
        }

        /// <summary>読み込んだカーネルを、 同じ PTX のままレジスタの上限つきで JIT し直して差し替える。 ILGPU 1.5.3 には JIT の指定を渡す口が無いので、
        /// CudaKernel の private の欄 (modulePtr・functionPtr) を書き換える。 欄が無ければ止まる (ILGPU の版を上げる時はここを見直す)。</summary>
        public static void LimitRegisters(Delegate launcher, int maxRegs)
        {
            const BindingFlags fl = BindingFlags.NonPublic | BindingFlags.Instance;
            if (!launcher.TryGetKernel(out Kernel k) || !(k.CompiledKernel is PTXCompiledKernel ck)) throw new Exception("カーネルの実体が取れない (Gpu.LimitRegisters)");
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
            const BindingFlags fl = BindingFlags.NonPublic | BindingFlags.Instance;
            if (!launcher.TryGetKernel(out Kernel k)) return (-1, -1, -1, -1);
            var ff = k.GetType().GetField("functionPtr", fl); if (ff == null) return (-1, -1, -1, -1);
            var fn = (IntPtr)ff.GetValue(k);
            cuFuncGetAttribute(out int regs, 4 /* NUM_REGS */, fn); cuFuncGetAttribute(out int sh, 1 /* SHARED_SIZE_BYTES */, fn); cuFuncGetAttribute(out int loc, 3 /* LOCAL_SIZE_BYTES */, fn);
            cuOccupancyMaxActiveBlocksPerMultiprocessor(out int nb, fn, block, IntPtr.Zero);
            return (regs, sh, loc, nb);
        }
        [DllImport("nvcuda")] static extern int cuCtxSetCurrent(IntPtr ctx);
        [DllImport("nvcuda")] static extern int cuMemGetInfo_v2(out nuint free, out nuint total);
        [DllImport("nvcuda")] static extern int cuEventCreate(out IntPtr phEvent, uint flags);
        [DllImport("nvcuda")] static extern int cuEventDestroy_v2(IntPtr hEvent);
        [DllImport("nvcuda")] static extern int cuEventRecord(IntPtr hEvent, IntPtr hStream);
        [DllImport("nvcuda")] static extern int cuStreamWaitEvent(IntPtr hStream, IntPtr hEvent, uint flags);
        [DllImport("nvcuda")] static extern int cuEventSynchronize(IntPtr hEvent);
        [DllImport("nvcuda")] static extern int cuEventQuery(IntPtr hEvent);
        [DllImport("nvcuda")] static extern int cuStreamSynchronize(IntPtr hStream);
        [DllImport("nvcuda")] static extern int cuMemsetD32Async(IntPtr dstDevice, uint ui, nuint N, IntPtr hStream);
        [DllImport("nvcuda")] static extern int cuMemcpyHtoDAsync_v2(IntPtr dstDevice, IntPtr srcHost, nuint byteCount, IntPtr hStream);
        [DllImport("nvcuda")] static extern int cuMemcpyDtoHAsync_v2(IntPtr dstHost, IntPtr srcDevice, nuint byteCount, IntPtr hStream);
        [DllImport("nvcuda")] static extern int cuFuncGetAttribute(out int pi, int attrib, IntPtr hfunc);
        [DllImport("nvcuda")] static extern int cuOccupancyMaxActiveBlocksPerMultiprocessor(out int numBlocks, IntPtr func, int blockSize, IntPtr dynamicSMemSize);
        [DllImport("nvcuda")] static extern int cuModuleLoadData(out IntPtr module, byte[] image);
        [DllImport("nvcuda")] static extern int cuModuleLoadDataEx(out IntPtr module, byte[] image, int numOptions, int[] options, IntPtr[] optionValues);
        [DllImport("nvcuda")] static extern int cuModuleGetFunction(out IntPtr hfunc, IntPtr hmod, string name);
        [DllImport("nvcuda")] static extern int cuModuleUnload(IntPtr hmod);
        [DllImport("nvcuda")] static extern int cuLinkCreate_v2(int numOptions, int[] options, IntPtr[] optionValues, out IntPtr state);
        [DllImport("nvcuda")] static extern int cuLinkAddData_v2(IntPtr state, int type, byte[] data, nuint size, string name, int numOptions, int[] options, IntPtr[] optionValues);
        [DllImport("nvcuda")] static extern int cuLinkComplete(IntPtr state, out IntPtr cubinOut, out nuint sizeOut);
        [DllImport("nvcuda")] static extern int cuLinkDestroy(IntPtr state);

        public static void SetCurrentContext(CudaAccelerator cudaAcc)
        {
            if (cudaAcc != null) cuCtxSetCurrent(cudaAcc.NativePtr);
        }

        public static IntPtr GetStreamPtr(AcceleratorStream stream)
            => stream is CudaStream cs ? cs.StreamPtr : IntPtr.Zero;

        /// <summary>スレッド安全・単一ストリーム同期 (acc.Synchronize() と異なり他ストリームをブロックしない)。</summary>
        public static int SynchronizeStream(CudaAccelerator cudaAcc, AcceleratorStream stream)
        {
            if (cudaAcc == null) return -1;
            cuCtxSetCurrent(cudaAcc.NativePtr);
            return cuStreamSynchronize(GetStreamPtr(stream));
        }

        /// <summary>スレッド安全・単一ストリーム非同期 32-bit memset (カウンタ初期化等)。</summary>
        public static int MemsetD32Async(CudaAccelerator cudaAcc, IntPtr dstDevice, uint value, long count, AcceleratorStream stream)
        {
            if (cudaAcc == null || dstDevice == IntPtr.Zero || count <= 0) return 0;
            cuCtxSetCurrent(cudaAcc.NativePtr);
            return cuMemsetD32Async(dstDevice, value, (nuint)count, GetStreamPtr(stream));
        }

        /// <summary>スレッド安全・単一ストリーム非同期 D2H (ピン留めホストバッファ宛)。</summary>
        public static int CopyDtoHAsync(CudaAccelerator cudaAcc, IntPtr dstHostPinned, IntPtr srcDevice, long byteCount, AcceleratorStream stream)
        {
            if (cudaAcc == null || dstHostPinned == IntPtr.Zero || srcDevice == IntPtr.Zero || byteCount <= 0) return 0;
            cuCtxSetCurrent(cudaAcc.NativePtr);
            return cuMemcpyDtoHAsync_v2(dstHostPinned, srcDevice, (nuint)byteCount, GetStreamPtr(stream));
        }

        /// <summary>スレッド安全・単一ストリーム非同期 H2D (ピン留めホストバッファ元)。</summary>
        public static int CopyHtoDAsync(CudaAccelerator cudaAcc, IntPtr dstDevice, IntPtr srcHostPinned, long byteCount, AcceleratorStream stream)
        {
            if (cudaAcc == null || dstDevice == IntPtr.Zero || srcHostPinned == IntPtr.Zero || byteCount <= 0) return 0;
            cuCtxSetCurrent(cudaAcc.NativePtr);
            return cuMemcpyHtoDAsync_v2(dstDevice, srcHostPinned, (nuint)byteCount, GetStreamPtr(stream));
        }

        public static bool TryGetMemInfo(CudaAccelerator cudaAcc, out long freeBytes, out long totalBytes)
        {
            freeBytes = 0; totalBytes = 0;
            if (cudaAcc == null) return false;
            try
            {
                cuCtxSetCurrent(cudaAcc.NativePtr);
                if (cuMemGetInfo_v2(out nuint f, out nuint t) == 0 && t > 0)
                {
                    freeBytes = (long)f;
                    totalBytes = (long)t;
                    return true;
                }
            }
            catch { }
            totalBytes = cudaAcc.MemorySize;
            freeBytes = (long)(totalBytes * 0.75);
            return totalBytes > 0;
        }

        /// <summary>GPU ハードウェア構成・CUDA MPS 検出・波バッチ/ストリーム数の自動スケール (Option ②)。</summary>
        public readonly struct GpuHwProfile
        {
            public readonly bool IsCuda;
            public readonly string Name;
            public readonly string Arch;
            public readonly int SmCount;
            public readonly int EffectiveSmCount;
            public readonly long TotalVramBytes;
            public readonly long FreeVramBytes;
            public readonly double TotalVramGb;
            public readonly double FreeVramGb;
            public readonly bool IsMps;
            public readonly int MpsPct;
            /// <summary>永続 CUDA ストリームスロット数 (1..4)。 1 = 単一ストリーム決定論モード。</summary>
            public readonly int StreamSlots;
            /// <summary>明示指定 (0 = 自動, 1..8 = GPUSIM_STREAM_SLOTS 指定)。</summary>
            public readonly int ExplicitStreamSlots;
            /// <summary>GPUSIM_STREAM_SLOTS > 8 または GPUSIM_RUN_SLOTS の同時投入ラン数上限 (0 = 自動)。</summary>
            public readonly int RunAdmitCap;
            /// <summary>マルチストリーム波チャンクの既定バッチ幅 (n がこれを超えると複数波パイプラインを起動)。</summary>
            public readonly int DefaultWaveBatch;
            /// <summary>同時実行ラン数の自動上限。</summary>
            public readonly int AutoAdmitCap;

            public GpuHwProfile(
                bool isCuda, string name, string arch, int smCount, int effSmCount,
                long totalVram, long freeVram, bool isMps, int mpsPct,
                int streamSlots, int explicitSlots, int runAdmitCap, int defaultWaveBatch, int autoAdmitCap)
            {
                IsCuda = isCuda;
                Name = name ?? "CPU";
                Arch = arch ?? "cpu";
                SmCount = smCount;
                EffectiveSmCount = effSmCount;
                TotalVramBytes = totalVram;
                FreeVramBytes = freeVram;
                TotalVramGb = totalVram / (1024.0 * 1024.0 * 1024.0);
                FreeVramGb = freeVram / (1024.0 * 1024.0 * 1024.0);
                IsMps = isMps;
                MpsPct = mpsPct;
                StreamSlots = streamSlots;
                ExplicitStreamSlots = explicitSlots;
                RunAdmitCap = runAdmitCap;
                DefaultWaveBatch = defaultWaveBatch;
                AutoAdmitCap = autoAdmitCap;
            }

            public int AutoCmbWaveMin(int capT)
            {
                int effCap = IsMps && MpsPct > 0 && MpsPct < 100
                    ? Math.Max(64, (int)Math.Round(capT * (MpsPct / 100.0)))
                    : capT;
                return Math.Max(2048, effCap * 4);
            }

            public string Summary()
                => $"{Name} ({Arch}, SM={SmCount}{(IsMps ? $" eff={EffectiveSmCount} MPS={MpsPct}%" : "")}, VRAM={FreeVramGb:F1}/{TotalVramGb:F1}GB, streams={StreamSlots}{(ExplicitStreamSlots > 0 ? " explicit" : " auto")}, wave={DefaultWaveBatch})";
        }

        public static GpuHwProfile DetectHwProfile(Accelerator acc)
        {
            int explicitSlots = 0;
            int runAdmitCap = 0;
            if (int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_STREAM_SLOTS"), out int sslRaw) && sslRaw > 0)
            {
                if (sslRaw <= 8) explicitSlots = sslRaw;
                else runAdmitCap = sslRaw;
            }
            if (int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_RUN_SLOTS"), out int rslRaw) && rslRaw > 0)
                runAdmitCap = rslRaw;

            if (!(acc is CudaAccelerator cudaAcc))
            {
                return new GpuHwProfile(false, acc?.Name ?? "CPU", "cpu", 1, 1, 0, 0, false, 100, 1, explicitSlots, runAdmitCap, 49152, 49152);
            }

            int sm = Math.Max(1, cudaAcc.NumMultiprocessors);
            var archObj = cudaAcc.Architecture;
            string arch = $"sm_{archObj.Major}{archObj.Minor}";
            TryGetMemInfo(cudaAcc, out long freeB, out long totalB);
            if (totalB <= 0) totalB = cudaAcc.MemorySize;
            if (freeB <= 0) freeB = (long)(totalB * 0.75);
            double totalGb = totalB / (1024.0 * 1024.0 * 1024.0);
            double freeGb = freeB / (1024.0 * 1024.0 * 1024.0);

            int mpsPct = 100;
            string mpsPctEnv = Environment.GetEnvironmentVariable("CUDA_MPS_ACTIVE_THREAD_PERCENTAGE");
            if (int.TryParse(mpsPctEnv, out int parsedPct) && parsedPct > 0 && parsedPct <= 100)
                mpsPct = parsedPct;
            bool isMps = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CUDA_MPS_PIPE_DIRECTORY")) || mpsPct < 100;
            int effSm = Math.Max(8, (int)Math.Round(sm * (mpsPct / 100.0)));

            int streamSlots;
            if (explicitSlots > 0)
            {
                streamSlots = Math.Clamp(explicitSlots, 1, 4);
            }
            else if (isMps)
            {
                // 3-worker CUDA MPS on 95GB RTX PRO 6000 (~27-30GB/worker) safely supports 2 streams; smaller GPUs stay conservative at 1
                streamSlots = (totalGb >= 60.0 && freeGb >= 18.0) ? 2 : 1;
            }
            else
            {
                if (totalGb >= 64.0 && sm >= 120 && freeGb >= 32.0) streamSlots = 4;      // RTX PRO 6000 Blackwell (96GB, 188 SM) / H100 / A100-80GB
                else if (totalGb >= 24.0 && sm >= 80 && freeGb >= 14.0) streamSlots = 3;  // RTX 4090 / A100-40GB / L40S
                else if (totalGb >= 12.0 && freeGb >= 5.0) streamSlots = 2;               // RTX 4080 (16GB, 76 SM) / L4 / T4
                else streamSlots = 1;
            }

            int defaultWaveBatch;
            if (int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_WAVE_BATCH"), out int wbRaw) && wbRaw > 0)
                defaultWaveBatch = wbRaw;
            else if (totalGb >= 64.0 && !isMps)
                defaultWaveBatch = 16384;
            else if (totalGb >= 36.0 || (totalGb >= 60.0 && isMps))
                defaultWaveBatch = 12288;
            else
                defaultWaveBatch = 8192;

            int autoAdmitCap = (totalGb >= 64.0 && !isMps) ? 65536 : 49152;
            return new GpuHwProfile(true, cudaAcc.Name, arch, sm, effSm, totalB, freeB, isMps, mpsPct, streamSlots, explicitSlots, runAdmitCap, defaultWaveBatch, autoAdmitCap);
        }

        /// <summary>軽量なタイミング無効 CUDA イベント (ホスト同期バブル無しのストリーム間ハンドオフ用)。</summary>
        public sealed class CudaEvent : IDisposable
        {
            IntPtr _ev;
            readonly CudaAccelerator _cudaAcc;
            public bool Valid => _ev != IntPtr.Zero;

            public CudaEvent(CudaAccelerator cudaAcc)
            {
                _cudaAcc = cudaAcc;
                if (cudaAcc == null) return;
                cuCtxSetCurrent(cudaAcc.NativePtr);
                if (cuEventCreate(out IntPtr ev, 0x2u /* CU_EVENT_DISABLE_TIMING */) == 0)
                    _ev = ev;
            }

            public void Record(AcceleratorStream stream)
            {
                if (_ev == IntPtr.Zero) return;
                cuCtxSetCurrent(_cudaAcc.NativePtr);
                cuEventRecord(_ev, GetStreamPtr(stream));
            }

            public void WaitOnStream(AcceleratorStream stream)
            {
                if (_ev == IntPtr.Zero) return;
                cuCtxSetCurrent(_cudaAcc.NativePtr);
                cuStreamWaitEvent(GetStreamPtr(stream), _ev, 0u);
            }

            public void Synchronize()
            {
                if (_ev == IntPtr.Zero) return;
                cuCtxSetCurrent(_cudaAcc.NativePtr);
                cuEventSynchronize(_ev);
            }

            public bool IsReady()
            {
                if (_ev == IntPtr.Zero) return true;
                cuCtxSetCurrent(_cudaAcc.NativePtr);
                return cuEventQuery(_ev) == 0;
            }

            public void Dispose()
            {
                if (_ev != IntPtr.Zero)
                {
                    try { cuCtxSetCurrent(_cudaAcc.NativePtr); cuEventDestroy_v2(_ev); } catch { }
                    _ev = IntPtr.Zero;
                }
            }
        }

        /// <summary>固定サイズ・マルチスロットのピン留め H2D/D2H ステージングリング (PageLockedArray1D)。
        /// 16MB × 2 スロット (計 32MB 固定) で CPU memcpy と PCIe 非同期 DMA を完全オーバーラップする (3-worker MPS でも安全)。</summary>
        public sealed class PinnedStagingPool : IDisposable
        {
            public const int SlabBytes = 16 * 1024 * 1024;
            readonly CudaAccelerator _cudaAcc;
            readonly PageLockedArray1D<byte>[] _slabs;
            readonly IntPtr[] _slabPtrs;
            readonly CudaEvent[] _events;
            readonly int _slots;
            int _nextSlot;

            public bool Valid => _slabs != null && _slabPtrs != null && _slots > 0;

            public unsafe PinnedStagingPool(CudaAccelerator cudaAcc, int slots = 2)
            {
                _cudaAcc = cudaAcc;
                if (cudaAcc == null) return;
                _slots = Math.Clamp(slots, 2, 4);
                try
                {
                    _slabs = new PageLockedArray1D<byte>[_slots];
                    _slabPtrs = new IntPtr[_slots];
                    _events = new CudaEvent[_slots];
                    for (int i = 0; i < _slots; i++)
                    {
                        _slabs[i] = cudaAcc.AllocatePageLocked1D<byte>(SlabBytes);
                        fixed (byte* p = _slabs[i].Span) _slabPtrs[i] = (IntPtr)p;
                        _events[i] = new CudaEvent(cudaAcc);
                    }
                }
                catch
                {
                    Dispose();
                }
            }

            public unsafe bool UploadAsync<T>(MemoryBuffer1D<T, Stride1D.Dense> dst, T[] src, AcceleratorStream stream) where T : unmanaged
            {
                if (!Valid || src == null || src.Length == 0 || !(stream is CudaStream cs)) return false;
                long elemSize = System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
                long totalBytes = (long)src.Length * elemSize;
                if (totalBytes <= 0) return true;
                cuCtxSetCurrent(_cudaAcc.NativePtr);
                IntPtr streamPtr = cs.StreamPtr;
                long devBase = (long)dst.NativePtr;

                fixed (T* pSrcBase = src)
                {
                    byte* pSrc = (byte*)pSrcBase;
                    long off = 0;
                    while (off < totalBytes)
                    {
                        int chunk = (int)Math.Min(SlabBytes, totalBytes - off);
                        int sl = _nextSlot;
                        _nextSlot = (_nextSlot + 1) % _slots;
                        _events[sl].Synchronize();
                        IntPtr hostPtr = _slabPtrs[sl];
                        Buffer.MemoryCopy(pSrc + off, (void*)hostPtr, SlabBytes, chunk);
                        int rc = cuMemcpyHtoDAsync_v2((IntPtr)(devBase + off), hostPtr, (nuint)chunk, streamPtr);
                        if (rc != 0) return false;
                        _events[sl].Record(stream);
                        off += chunk;
                    }
                }
                return true;
            }

            public unsafe bool DownloadSlice<T>(MemoryBuffer1D<T, Stride1D.Dense> src, long srcElemOffset, T[] dst, int dstElemOffset, int elemCount, AcceleratorStream stream) where T : unmanaged
            {
                if (!Valid || dst == null || elemCount <= 0 || !(stream is CudaStream cs)) return false;
                long elemSize = System.Runtime.CompilerServices.Unsafe.SizeOf<T>();
                long totalBytes = (long)elemCount * elemSize;
                long devBase = (long)src.NativePtr + srcElemOffset * elemSize;
                cuCtxSetCurrent(_cudaAcc.NativePtr);
                IntPtr streamPtr = cs.StreamPtr;

                fixed (T* pDstBase = dst)
                {
                    byte* pDst = (byte*)pDstBase + (long)dstElemOffset * elemSize;
                    long issued = 0;
                    int inflightHead = 0, inflightCount = 0;
                    var qSlot = stackalloc int[4];
                    var qOff = stackalloc long[4];
                    var qLen = stackalloc int[4];

                    while (issued < totalBytes || inflightCount > 0)
                    {
                        while (issued < totalBytes && inflightCount < _slots)
                        {
                            int chunk = (int)Math.Min(SlabBytes, totalBytes - issued);
                            int sl = _nextSlot;
                            _nextSlot = (_nextSlot + 1) % _slots;
                            _events[sl].Synchronize();
                            IntPtr hostPtr = _slabPtrs[sl];
                            int rc = cuMemcpyDtoHAsync_v2(hostPtr, (IntPtr)(devBase + issued), (nuint)chunk, streamPtr);
                            if (rc != 0) return false;
                            _events[sl].Record(stream);
                            int tail = (inflightHead + inflightCount) & 3;
                            qSlot[tail] = sl;
                            qOff[tail] = issued;
                            qLen[tail] = chunk;
                            inflightCount++;
                            issued += chunk;
                        }
                        if (inflightCount > 0)
                        {
                            int sl = qSlot[inflightHead];
                            long off = qOff[inflightHead];
                            int len = qLen[inflightHead];
                            inflightHead = (inflightHead + 1) & 3;
                            inflightCount--;
                            _events[sl].Synchronize();
                            Buffer.MemoryCopy((void*)_slabPtrs[sl], pDst + off, len, len);
                        }
                    }
                }
                return true;
            }

            public void WaitAll()
            {
                if (!Valid) return;
                for (int i = 0; i < _slots; i++) _events[i]?.Synchronize();
            }

            public void Dispose()
            {
                if (_events != null)
                {
                    for (int i = 0; i < _events.Length; i++) { _events[i]?.Dispose(); _events[i] = null; }
                }
                if (_slabs != null)
                {
                    for (int i = 0; i < _slabs.Length; i++) { _slabs[i]?.Dispose(); _slabs[i] = null; }
                }
            }
        }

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
            var wHeld = new int[(AxWeapon.WMax + 1) * AxWeapon.WPlus];   // 第 3 波: 武器の網羅 (+強化スロット対応)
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
                for (int w = 1; w < wHeld.Length; w++)
                {
                    if (w == AxWeapon.WMax + 1) continue;
                    if (w > AxWeapon.WMax && wHeld[w] == 0) continue;
                    sb.Append($" {AxWeapon.LabelOf(w)} {wHeld[w]}");
                }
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
            sb.AppendLine($"戦闘 {c} ({Program.EnemyOf(c)})・持ち物 (所持の順): " + string.Join("・", Loadout.Ids(c, SimTables.T)) + "・武器: " + (AxWeapon.LabelOf(AxWeapon.Of(c, SimTables.T)) ?? "なし"));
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
