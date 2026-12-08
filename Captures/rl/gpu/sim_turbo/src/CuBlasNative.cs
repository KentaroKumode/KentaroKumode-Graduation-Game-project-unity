// Native CUDA cuBLAS dynamic loader and GEMM wrapper for Split-Phase Batched TensorCore UWIR.
// Cross-platform: Windows (cublas64_12.dll / cublas64_11.dll + CUDA/PyTorch auto-discovery)
// and Linux/Colab (libcublas.so.12 / libcublas.so.11 / libcublas.so + /usr/local/cuda & pip nvidia/torch).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using ILGPU.Runtime;
using ILGPU.Runtime.Cuda;

namespace GpuSim
{
    public static unsafe class CuBlasNative
    {
        public const int CUBLAS_STATUS_SUCCESS = 0;
        public const int CUBLAS_OP_N = 0;
        public const int CUBLAS_OP_T = 1;
        public const int CUDA_R_32F = 0;
        public const int CUBLAS_COMPUTE_32F = 68;
        public const int CUBLAS_COMPUTE_32F_FAST_TF32 = 77;
        public const int CUBLAS_GEMM_DEFAULT = -1;

        static readonly object sLock = new object();
        static readonly object sHandleLock = new object();
        static readonly Dictionary<string, (CudaAccelerator acc, CuBlasHandle handle)> sStreamHandles =
            new Dictionary<string, (CudaAccelerator, CuBlasHandle)>(StringComparer.Ordinal);
        static bool sProbed;
        static bool sAvailable;
        static IntPtr sLibHandle;
        static IntPtr sLtHandle;
        static string sLoadedPath;

        static delegate* unmanaged[Cdecl]<IntPtr*, int> pCreate;
        static delegate* unmanaged[Cdecl]<IntPtr, int> pDestroy;
        static delegate* unmanaged[Cdecl]<IntPtr, IntPtr, int> pSetStream;
        static delegate* unmanaged[Cdecl]<
            IntPtr, int, int, int, int, int,
            void*, IntPtr, int, int,
            IntPtr, int, int,
            void*, IntPtr, int, int,
            int, int, int> pGemmEx;
        static delegate* unmanaged[Cdecl]<
            IntPtr, int, int, int, int, int,
            void*, IntPtr, int, int, long,
            IntPtr, int, int, long,
            void*, IntPtr, int, int, long,
            int, int, int, int> pGemmStridedBatchedEx;

        public static bool IsAvailable
        {
            get
            {
                EnsureProbed();
                return sAvailable;
            }
        }

        public static bool HasStridedBatchedGemm
        {
            get
            {
                EnsureProbed();
                return sAvailable && pGemmStridedBatchedEx != null;
            }
        }

        public static string LoadedPath
        {
            get
            {
                EnsureProbed();
                return sLoadedPath;
            }
        }

        static void EnsureProbed()
        {
            if (sProbed) return;
            lock (sLock)
            {
                if (sProbed) return;
                sProbed = true;
                try
                {
                    string envPath = Environment.GetEnvironmentVariable("GPUSIM_CUBLAS_PATH");
                    if (string.Equals(envPath?.Trim(), "none", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(envPath?.Trim(), "off", StringComparison.OrdinalIgnoreCase))
                    {
                        sAvailable = false;
                        return;
                    }
                    if (OperatingSystem.IsWindows()) ProbeWindows();
                    else ProbeLinux();
                }
                catch
                {
                    sAvailable = false;
                }
            }
        }

        static bool TryBindLibrary(string pathOrName)
        {
            if (string.IsNullOrWhiteSpace(pathOrName)) return false;
            try
            {
                // When loading from a full directory path, preload cublasLt from the same folder first
                // so dependency resolution succeeds even when the folder is not on PATH / LD_LIBRARY_PATH.
                if (Path.IsPathRooted(pathOrName))
                {
                    if (!File.Exists(pathOrName)) return false;
                    string dir = Path.GetDirectoryName(pathOrName);
                    string fn = Path.GetFileName(pathOrName);
                    string ltName = null;
                    if (OperatingSystem.IsWindows())
                    {
                        if (fn.Contains("64_12", StringComparison.OrdinalIgnoreCase)) ltName = "cublasLt64_12.dll";
                        else if (fn.Contains("64_11", StringComparison.OrdinalIgnoreCase)) ltName = "cublasLt64_11.dll";
                    }
                    else
                    {
                        if (fn.Contains(".so.12", StringComparison.Ordinal)) ltName = "libcublasLt.so.12";
                        else if (fn.Contains(".so.11", StringComparison.Ordinal)) ltName = "libcublasLt.so.11";
                        else ltName = "libcublasLt.so";
                    }
                    if (ltName != null && dir != null)
                    {
                        string ltPath = Path.Combine(dir, ltName);
                        if (File.Exists(ltPath) && sLtHandle == IntPtr.Zero)
                            NativeLibrary.TryLoad(ltPath, out sLtHandle);
                    }
                }

                if (!NativeLibrary.TryLoad(pathOrName, out IntPtr lib)) return false;
                if (!NativeLibrary.TryGetExport(lib, "cublasCreate_v2", out IntPtr fnCreate) ||
                    !NativeLibrary.TryGetExport(lib, "cublasDestroy_v2", out IntPtr fnDestroy) ||
                    !NativeLibrary.TryGetExport(lib, "cublasSetStream_v2", out IntPtr fnSetStream) ||
                    !NativeLibrary.TryGetExport(lib, "cublasGemmEx", out IntPtr fnGemmEx))
                {
                    NativeLibrary.Free(lib);
                    return false;
                }

                sLibHandle = lib;
                sLoadedPath = pathOrName;
                pCreate = (delegate* unmanaged[Cdecl]<IntPtr*, int>)fnCreate;
                pDestroy = (delegate* unmanaged[Cdecl]<IntPtr, int>)fnDestroy;
                pSetStream = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, int>)fnSetStream;
                pGemmEx = (delegate* unmanaged[Cdecl]<
                    IntPtr, int, int, int, int, int,
                    void*, IntPtr, int, int,
                    IntPtr, int, int,
                    void*, IntPtr, int, int,
                    int, int, int>)fnGemmEx;
                if (NativeLibrary.TryGetExport(lib, "cublasGemmStridedBatchedEx", out IntPtr fnGemmSB))
                {
                    pGemmStridedBatchedEx = (delegate* unmanaged[Cdecl]<
                        IntPtr, int, int, int, int, int,
                        void*, IntPtr, int, int, long,
                        IntPtr, int, int, long,
                        void*, IntPtr, int, int, long,
                        int, int, int, int>)fnGemmSB;
                }
                sAvailable = true;
                return true;
            }
            catch
            {
                return false;
            }
        }

        static void ProbeWindows()
        {
            string envPath = Environment.GetEnvironmentVariable("GPUSIM_CUBLAS_PATH");
            if (!string.IsNullOrWhiteSpace(envPath) && TryBindLibrary(envPath.Trim())) return;

            if (TryBindLibrary("cublas64_12.dll")) return;
            if (TryBindLibrary("cublas64_11.dll")) return;

            var dirs = new List<string>(16);
            void AddDir(string d)
            {
                if (!string.IsNullOrWhiteSpace(d) && Directory.Exists(d)) dirs.Add(d);
            }

            string cudaPath = Environment.GetEnvironmentVariable("CUDA_PATH");
            if (!string.IsNullOrWhiteSpace(cudaPath)) AddDir(Path.Combine(cudaPath.Trim(), "bin"));

            const string cudaRoot = @"C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA";
            if (Directory.Exists(cudaRoot))
            {
                try
                {
                    foreach (var d in Directory.GetDirectories(cudaRoot, "v*").OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase))
                        AddDir(Path.Combine(d, "bin"));
                }
                catch { }
            }

            // Common PyTorch / pip nvidia-cublas locations (handles local Windows rigs without full CUDA Toolkit on PATH)
            void ScanSitePackages(string spDir)
            {
                if (string.IsNullOrWhiteSpace(spDir) || !Directory.Exists(spDir)) return;
                AddDir(Path.Combine(spDir, "torch", "lib"));
                AddDir(Path.Combine(spDir, "nvidia", "cublas", "bin"));
            }

            string conda = Environment.GetEnvironmentVariable("CONDA_PREFIX");
            if (!string.IsNullOrWhiteSpace(conda))
            {
                AddDir(Path.Combine(conda, "Library", "bin"));
                ScanSitePackages(Path.Combine(conda, "Lib", "site-packages"));
            }
            string venv = Environment.GetEnvironmentVariable("VIRTUAL_ENV");
            if (!string.IsNullOrWhiteSpace(venv))
                ScanSitePackages(Path.Combine(venv, "Lib", "site-packages"));

            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(localApp))
            {
                string pkgRoot = Path.Combine(localApp, "Packages");
                if (Directory.Exists(pkgRoot))
                {
                    try
                    {
                        foreach (var pyPkg in Directory.GetDirectories(pkgRoot, "PythonSoftwareFoundation.Python.*"))
                        {
                            string lp = Path.Combine(pyPkg, "LocalCache", "local-packages");
                            if (!Directory.Exists(lp)) continue;
                            foreach (var pyVer in Directory.GetDirectories(lp, "Python*").OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase))
                                ScanSitePackages(Path.Combine(pyVer, "site-packages"));
                        }
                    }
                    catch { }
                }
                string progPy = Path.Combine(localApp, "Programs", "Python");
                if (Directory.Exists(progPy))
                {
                    try
                    {
                        foreach (var pyVer in Directory.GetDirectories(progPy, "Python*").OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase))
                            ScanSitePackages(Path.Combine(pyVer, "Lib", "site-packages"));
                    }
                    catch { }
                }
            }

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrEmpty(appData))
            {
                string roPy = Path.Combine(appData, "Python");
                if (Directory.Exists(roPy))
                {
                    try
                    {
                        foreach (var pyVer in Directory.GetDirectories(roPy, "Python*").OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase))
                            ScanSitePackages(Path.Combine(pyVer, "site-packages"));
                    }
                    catch { }
                }
            }

            foreach (var d in dirs)
            {
                if (TryBindLibrary(Path.Combine(d, "cublas64_12.dll"))) return;
                if (TryBindLibrary(Path.Combine(d, "cublas64_11.dll"))) return;
            }
        }

        static void ProbeLinux()
        {
            string envPath = Environment.GetEnvironmentVariable("GPUSIM_CUBLAS_PATH");
            if (!string.IsNullOrWhiteSpace(envPath) && TryBindLibrary(envPath.Trim())) return;

            if (TryBindLibrary("libcublas.so.12")) return;
            if (TryBindLibrary("libcublas.so.11")) return;
            if (TryBindLibrary("libcublas.so")) return;

            var dirs = new List<string>(16);
            void AddDir(string d)
            {
                if (!string.IsNullOrWhiteSpace(d) && Directory.Exists(d)) dirs.Add(d);
            }

            string cudaPath = Environment.GetEnvironmentVariable("CUDA_PATH");
            if (!string.IsNullOrWhiteSpace(cudaPath)) AddDir(Path.Combine(cudaPath.Trim(), "lib64"));
            AddDir("/usr/local/cuda/lib64");
            AddDir("/usr/local/cuda/targets/x86_64-linux/lib");
            if (Directory.Exists("/usr/local"))
            {
                try
                {
                    foreach (var d in Directory.GetDirectories("/usr/local", "cuda-*").OrderByDescending(x => x, StringComparer.Ordinal))
                        AddDir(Path.Combine(d, "lib64"));
                }
                catch { }
            }
            AddDir("/usr/lib/x86_64-linux-gnu");
            AddDir("/usr/lib64");

            foreach (var pyRoot in new[] { "/usr/local/lib", "/usr/lib" })
            {
                if (!Directory.Exists(pyRoot)) continue;
                try
                {
                    foreach (var py in Directory.GetDirectories(pyRoot, "python3*").OrderByDescending(x => x, StringComparer.Ordinal))
                    {
                        AddDir(Path.Combine(py, "dist-packages", "nvidia", "cublas", "lib"));
                        AddDir(Path.Combine(py, "dist-packages", "torch", "lib"));
                        AddDir(Path.Combine(py, "site-packages", "nvidia", "cublas", "lib"));
                        AddDir(Path.Combine(py, "site-packages", "torch", "lib"));
                    }
                }
                catch { }
            }

            foreach (var d in dirs)
            {
                if (TryBindLibrary(Path.Combine(d, "libcublas.so.12"))) return;
                if (TryBindLibrary(Path.Combine(d, "libcublas.so.11"))) return;
                if (TryBindLibrary(Path.Combine(d, "libcublas.so"))) return;
            }
        }

        public static bool TryCreate(out IntPtr handle)
        {
            handle = IntPtr.Zero;
            if (!IsAvailable) return false;
            IntPtr h = IntPtr.Zero;
            int st = pCreate(&h);
            if (st != CUBLAS_STATUS_SUCCESS || h == IntPtr.Zero) return false;
            handle = h;
            return true;
        }

        public static void Destroy(IntPtr handle)
        {
            if (handle != IntPtr.Zero && IsAvailable)
                pDestroy(handle);
        }

        public static bool SetStream(IntPtr handle, IntPtr streamPtr)
        {
            if (handle == IntPtr.Zero || !IsAvailable) return false;
            return pSetStream(handle, streamPtr) == CUBLAS_STATUS_SUCCESS;
        }

        /// <summary>
        /// Computes row-major C[M, N] = alpha * A[M, K] @ B[N, K]^T + beta * C[M, N] directly on CUDA device pointers.
        /// Row strides: A has stride lda (>= K), B has stride ldb (>= K), C has stride ldc (>= N).
        /// Column-major equivalence: C^T[N, M] = B^T[N, K]^T @ A^T[K, M] -> transa=OP_T, transb=OP_N, m=N, n=M, k=K.
        /// </summary>
        public static int GemmRowMajorABt(
            IntPtr handle,
            int M, int N, int K,
            IntPtr A, int lda,
            IntPtr B, int ldb,
            IntPtr C, int ldc,
            bool useTf32,
            float alpha = 1f,
            float beta = 0f)
        {
            float a = alpha, b = beta;
            int computeType = useTf32 ? CUBLAS_COMPUTE_32F_FAST_TF32 : CUBLAS_COMPUTE_32F;
            return pGemmEx(
                handle,
                CUBLAS_OP_T, CUBLAS_OP_N,
                N, M, K,
                &a,
                B, CUDA_R_32F, ldb,
                A, CUDA_R_32F, lda,
                &b,
                C, CUDA_R_32F, ldc,
                computeType,
                CUBLAS_GEMM_DEFAULT);
        }

        /// <summary>
        /// Computes row-major C[M, N] = alpha * A[M, K] @ B[K, N] + beta * C[M, N] directly on CUDA device pointers.
        /// Row strides: A has stride lda (>= K), B has stride ldb (>= N), C has stride ldc (>= N).
        /// Column-major equivalence: C^T[N, M] = B^T[N, K] @ A^T[K, M] -> transa=OP_N, transb=OP_N, m=N, n=M, k=K.
        /// </summary>
        public static int GemmRowMajorAB(
            IntPtr handle,
            int M, int N, int K,
            IntPtr A, int lda,
            IntPtr B, int ldb,
            IntPtr C, int ldc,
            bool useTf32,
            float alpha = 1f,
            float beta = 0f)
        {
            float a = alpha, b = beta;
            int computeType = useTf32 ? CUBLAS_COMPUTE_32F_FAST_TF32 : CUBLAS_COMPUTE_32F;
            return pGemmEx(
                handle,
                CUBLAS_OP_N, CUBLAS_OP_N,
                N, M, K,
                &a,
                B, CUDA_R_32F, ldb,
                A, CUDA_R_32F, lda,
                &b,
                C, CUDA_R_32F, ldc,
                computeType,
                CUBLAS_GEMM_DEFAULT);
        }

        /// <summary>
        /// Computes batched row-major C_i[M, N] = alpha * A_i[M, K] @ B_i[N, K]^T + beta * C_i[M, N] for i in 0..batchCount-1.
        /// Note: strideA, strideB, strideC are element counts (floats), matching cuBLAS convention.
        /// </summary>
        public static int GemmStridedBatchedRowMajorABt(
            IntPtr handle,
            int M, int N, int K,
            IntPtr A, int lda, long strideA,
            IntPtr B, int ldb, long strideB,
            IntPtr C, int ldc, long strideC,
            int batchCount,
            bool useTf32,
            float alpha = 1f,
            float beta = 0f)
        {
            if (pGemmStridedBatchedEx == null) return -1;
            float a = alpha, b = beta;
            int computeType = useTf32 ? CUBLAS_COMPUTE_32F_FAST_TF32 : CUBLAS_COMPUTE_32F;
            return pGemmStridedBatchedEx(
                handle,
                CUBLAS_OP_T, CUBLAS_OP_N,
                N, M, K,
                &a,
                B, CUDA_R_32F, ldb, strideB,
                A, CUDA_R_32F, lda, strideA,
                &b,
                C, CUDA_R_32F, ldc, strideC,
                batchCount,
                computeType,
                CUBLAS_GEMM_DEFAULT);
        }

        /// <summary>
        /// Computes batched row-major C_i[M, N] = alpha * A_i[M, K] @ B_i[K, N] + beta * C_i[M, N] for i in 0..batchCount-1.
        /// Note: strideA, strideB, strideC are element counts (floats), matching cuBLAS convention.
        /// </summary>
        public static int GemmStridedBatchedRowMajorAB(
            IntPtr handle,
            int M, int N, int K,
            IntPtr A, int lda, long strideA,
            IntPtr B, int ldb, long strideB,
            IntPtr C, int ldc, long strideC,
            int batchCount,
            bool useTf32,
            float alpha = 1f,
            float beta = 0f)
        {
            if (pGemmStridedBatchedEx == null) return -1;
            float a = alpha, b = beta;
            int computeType = useTf32 ? CUBLAS_COMPUTE_32F_FAST_TF32 : CUBLAS_COMPUTE_32F;
            return pGemmStridedBatchedEx(
                handle,
                CUBLAS_OP_N, CUBLAS_OP_N,
                N, M, K,
                &a,
                B, CUDA_R_32F, ldb, strideB,
                A, CUDA_R_32F, lda, strideA,
                &b,
                C, CUDA_R_32F, ldc, strideC,
                batchCount,
                computeType,
                CUBLAS_GEMM_DEFAULT);
        }

        /// <summary>
        /// Dedicated stream-bound cuBLAS handle wrapper.
        /// Giving each concurrent CUDA stream (e.g. "combat" on streamCmb vs "world" on DefaultStream) its own CuBlasHandle
        /// eliminates cublasSetStream_v2 race conditions and redundant stream re-binding overhead.
        /// </summary>
        public sealed class CuBlasHandle : IDisposable
        {
            readonly CudaAccelerator _cudaAcc;
            IntPtr _handle;
            IntPtr _boundStreamPtr;
            bool _streamBound;

            internal CuBlasHandle(CudaAccelerator cudaAcc, IntPtr handle)
            {
                _cudaAcc = cudaAcc;
                _handle = handle;
            }

            public IntPtr Handle => _handle;
            public IntPtr BoundStreamPtr => _boundStreamPtr;
            public bool Valid => _handle != IntPtr.Zero;

            public bool BindStream(IntPtr streamPtr)
            {
                if (_handle == IntPtr.Zero) return false;
                if (_streamBound && _boundStreamPtr == streamPtr) return true;
                Gpu.SetCurrentContext(_cudaAcc);
                if (!SetStream(_handle, streamPtr)) return false;
                _boundStreamPtr = streamPtr;
                _streamBound = true;
                return true;
            }

            public bool BindStream(AcceleratorStream stream)
                => BindStream(Gpu.GetStreamPtr(stream));

            public int GemmRowMajorABt(
                int M, int N, int K,
                IntPtr A, int lda,
                IntPtr B, int ldb,
                IntPtr C, int ldc,
                bool useTf32,
                float alpha = 1f,
                float beta = 0f)
                => CuBlasNative.GemmRowMajorABt(_handle, M, N, K, A, lda, B, ldb, C, ldc, useTf32, alpha, beta);

            public int GemmRowMajorAB(
                int M, int N, int K,
                IntPtr A, int lda,
                IntPtr B, int ldb,
                IntPtr C, int ldc,
                bool useTf32,
                float alpha = 1f,
                float beta = 0f)
                => CuBlasNative.GemmRowMajorAB(_handle, M, N, K, A, lda, B, ldb, C, ldc, useTf32, alpha, beta);

            public int GemmStridedBatchedRowMajorABt(
                int M, int N, int K,
                IntPtr A, int lda, long strideA,
                IntPtr B, int ldb, long strideB,
                IntPtr C, int ldc, long strideC,
                int batchCount,
                bool useTf32,
                float alpha = 1f,
                float beta = 0f)
                => CuBlasNative.GemmStridedBatchedRowMajorABt(_handle, M, N, K, A, lda, strideA, B, ldb, strideB, C, ldc, strideC, batchCount, useTf32, alpha, beta);

            public int GemmStridedBatchedRowMajorAB(
                int M, int N, int K,
                IntPtr A, int lda, long strideA,
                IntPtr B, int ldb, long strideB,
                IntPtr C, int ldc, long strideC,
                int batchCount,
                bool useTf32,
                float alpha = 1f,
                float beta = 0f)
                => CuBlasNative.GemmStridedBatchedRowMajorAB(_handle, M, N, K, A, lda, strideA, B, ldb, strideB, C, ldc, strideC, batchCount, useTf32, alpha, beta);

            public void Dispose()
            {
                IntPtr h = _handle;
                if (h != IntPtr.Zero)
                {
                    _handle = IntPtr.Zero;
                    _streamBound = false;
                    _boundStreamPtr = IntPtr.Zero;
                    try
                    {
                        Gpu.SetCurrentContext(_cudaAcc);
                        Destroy(h);
                    }
                    catch { }
                }
            }
        }

        public static bool TryCreateHandle(CudaAccelerator cudaAcc, AcceleratorStream initialStream, out CuBlasHandle handle)
        {
            handle = null;
            if (cudaAcc == null || !IsAvailable) return false;
            lock (sHandleLock)
            {
                Gpu.SetCurrentContext(cudaAcc);
                if (!TryCreate(out IntPtr raw)) return false;
                var h = new CuBlasHandle(cudaAcc, raw);
                if (initialStream != null && !h.BindStream(initialStream))
                {
                    h.Dispose();
                    return false;
                }
                handle = h;
                return true;
            }
        }

        /// <summary>
        /// Gets or creates a dedicated persistent CuBlasHandle for a logical slot (e.g. "combat" vs "world")
        /// and ensures it is bound to <paramref name="stream"/>. Thread-safe across distinct slotTags.
        /// </summary>
        public static CuBlasHandle GetOrCreateStreamHandle(CudaAccelerator cudaAcc, AcceleratorStream stream, string slotTag)
        {
            if (cudaAcc == null || !IsAvailable) return null;
            string key = string.IsNullOrEmpty(slotTag) ? "default" : slotTag;
            CuBlasHandle h;
            lock (sHandleLock)
            {
                if (sStreamHandles.TryGetValue(key, out var entry))
                {
                    if (ReferenceEquals(entry.acc, cudaAcc) && entry.handle != null && entry.handle.Valid)
                    {
                        h = entry.handle;
                    }
                    else
                    {
                        entry.handle?.Dispose();
                        sStreamHandles.Remove(key);
                        h = null;
                    }
                }
                else
                {
                    h = null;
                }

                if (h == null)
                {
                    Gpu.SetCurrentContext(cudaAcc);
                    if (!TryCreate(out IntPtr raw)) return null;
                    h = new CuBlasHandle(cudaAcc, raw);
                    sStreamHandles[key] = (cudaAcc, h);
                }
            }
            if (!h.BindStream(stream)) return null;
            return h;
        }

        public static void ReleaseStreamHandle(string slotTag)
        {
            if (string.IsNullOrEmpty(slotTag)) return;
            lock (sHandleLock)
            {
                if (sStreamHandles.TryGetValue(slotTag, out var entry))
                {
                    sStreamHandles.Remove(slotTag);
                    entry.handle?.Dispose();
                }
            }
        }

        public static void ReleaseAllStreamHandles()
        {
            lock (sHandleLock)
            {
                foreach (var kv in sStreamHandles)
                    kv.Value.handle?.Dispose();
                sStreamHandles.Clear();
            }
        }
    }
}
