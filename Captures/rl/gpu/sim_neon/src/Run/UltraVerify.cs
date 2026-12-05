// F の前倒し (Ultra GPU): 4 つの口 (秘宝の提示・店・イベント・端子報酬) のビット一致検証 + Tanh/Exp/Log 精度検査 + 速度測定 + GTRJ 出力。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using AutoTest;
using CombatSystem;
using EventSystem;
using GameLoop;
using ItemSystem;
using ItemSystem.PassiveSkills;
using ItemSystem.Shop;
using MapSystem;
using MapSystem.FreeMove;
using ILGPU;
using ILGPU.Runtime;

namespace GpuSim
{
    public static class UltraVerify
    {
        const BindingFlags PS = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        const BindingFlags PI = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        // =====================================================================
        //  --ultra-math: TanhF / TanhD / ExpD / LogD を 100 万点で本物と比較
        // =====================================================================
        static void KernelMath(Index1D i, ArrayView<float> xf, ArrayView<double> xd, ArrayView<float> outTf, ArrayView<double> outTd, ArrayView<double> outExp, ArrayView<double> outLog)
        {
            outTf[i] = UltraMath.TanhF(xf[i]);
            outTd[i] = UltraMath.TanhD(xd[i]);
            outExp[i] = UltraMath.ExpD(-Math.Abs(xd[i]));
            outLog[i] = UltraMath.LogD(Math.Abs(xd[i]) + 1e-6);
        }

        public static int MathTest(int n)
        {
            var r = new Random(7);
            var xf = new float[n]; var xd = new double[n];
            for (int i = 0; i < n; i++)
            {
                double v = (r.NextDouble() * 2.0 - 1.0) * 12.0;
                xf[i] = (float)v; xd[i] = v;
            }
            using var ctx = Gpu.NewContext();
            using var dev = ctx.GetPreferredDevice(false).CreateAccelerator(ctx);
            using var dxf = dev.Allocate1D(xf); using var dxd = dev.Allocate1D(xd);
            using var dtf = dev.Allocate1D<float>(n); using var dtd = dev.Allocate1D<double>(n);
            using var dexp = dev.Allocate1D<double>(n); using var dlog = dev.Allocate1D<double>(n);
            dev.LoadAutoGroupedStreamKernel<Index1D, ArrayView<float>, ArrayView<double>, ArrayView<float>, ArrayView<double>, ArrayView<double>, ArrayView<double>>(KernelMath)(n, dxf.View, dxd.View, dtf.View, dtd.View, dexp.View, dlog.View);
            dev.Synchronize();
            var gtf = dtf.GetAsArray1D(); var gtd = dtd.GetAsArray1D(); var gexp = dexp.GetAsArray1D(); var glog = dlog.GetAsArray1D();
            int badTf = 0, badTd = 0, badExp = 0, badLog = 0;
            long maxTf = 0, maxTd = 0, maxExp = 0, maxLog = 0;
            for (int i = 0; i < n; i++)
            {
                int rf = BitConverter.SingleToInt32Bits((float)Math.Tanh(xf[i]));
                int gf = BitConverter.SingleToInt32Bits(gtf[i]);
                if (rf != gf) { badTf++; long d = Math.Abs((long)rf - gf); if (d > maxTf) maxTf = d; }
                long rd = BitConverter.DoubleToInt64Bits(Math.Tanh(xd[i]));
                long gd = BitConverter.DoubleToInt64Bits(gtd[i]);
                if (rd != gd) { badTd++; long d = Math.Abs(rd - gd); if (d > maxTd) maxTd = d; }
                long re = BitConverter.DoubleToInt64Bits(Math.Exp(-Math.Abs(xd[i])));
                long ge = BitConverter.DoubleToInt64Bits(gexp[i]);
                if (re != ge) { badExp++; long d = Math.Abs(re - ge); if (d > maxExp) maxExp = d; }
                long rl = BitConverter.DoubleToInt64Bits(Math.Log(Math.Abs(xd[i]) + 1e-6));
                long gl = BitConverter.DoubleToInt64Bits(glog[i]);
                if (rl != gl) { badLog++; long d = Math.Abs(rl - gl); if (d > maxLog) maxLog = d; }
            }
            string s = $"[UltraMath {n} 点] TanhF 不一致 {badTf} ({badTf * 100.0 / n:F5}%・最大 {maxTf} ulp) | TanhD 不一致 {badTd} ({badTd * 100.0 / n:F4}%・最大 {maxTd} ulp) | ExpD 不一致 {badExp} (最大 {maxExp} ulp) | LogD 不一致 {badLog} (最大 {maxLog} ulp)";
            Console.WriteLine(s);
            File.WriteAllText(Path.Combine(Program.Work, "out_ultra_math.txt"), s + Environment.NewLine, new UTF8Encoding(false));
            return 0;
        }

        public struct UltraOutBuf
        {
            public ArrayView<float> OutSt, OutCfeats, OutLogits, OutLP, Work;
            public ArrayView<ushort> OutOwn, OutNOwn, OutCids, OutNC;
            public ArrayView<int> OutGreedy, OutStoch, OutBot, OutFlags;
            public ArrayView<double> PrBuf;
        }

        // =====================================================================
        //  GPU カーネル: 4 つの口を並列評価 (特徴構築 + UMAC + greedy/stochastic)
        // =====================================================================
        static void KernelUltraPort(Index1D idx, int port, int wver, int buyOff, int curseOff,
            ArrayView<RunSt> RS, ArrayView<int> RT, ArrayView<int> UT, ArrayView<float> UFT, ArrayView<int> EvTbl, ArrayView<float> W,
            ArrayView<int> InI, ArrayView<float> InF, UltraOutBuf o)
        {
            RunSt rs = RS[idx];
            int so = idx * UWI.Msd;
            int oo = idx * UltraGpu.MaxOwned;
            int co = idx * UltraGpu.MaxCands;
            int fo = idx * UltraGpu.MaxCands * UWI.Mcd;
            int wo = idx * UltraGpu.WorkStride;

            UltraGpu.BuildState(ref rs, RT, o.OutSt, so);
            UltraGpu.BuildOwned(ref rs, RT, UT, o.OutOwn, oo, out int nOwned, out int oflag);
            o.OutNOwn[idx] = (ushort)nOwned;

            int nc = 0, botIdx = 0, cflag = 0;
            if (port == 0)
            {
                int ib = idx * 16;
                nc = UltraGpu.BuildOfferCands(ref rs, RT, UT, UFT, buyOff, curseOff, InI, ib + 2, InI[ib], InI[ib + 1],
                    o.OutCids, co, o.OutCfeats, fo, out botIdx, out cflag);
            }
            else if (port == 1)
            {
                int ib = idx * 16;
                nc = UltraGpu.BuildShopCands(ref rs, RT, UT, UFT, buyOff, InI[ib], InI[ib + 1], InI[ib + 2],
                    o.OutBot, idx * 24, o.OutCids, co, o.OutCfeats, fo, out botIdx, out cflag);
            }
            else if (port == 2)
            {
                int ib = idx * 16;
                nc = UltraGpu.BuildEventCands(ref rs, EvTbl, RT, UT, InI[ib], InI[ib + 1], InI[ib + 2], InI[ib + 3], InI[ib + 4], InI[ib + 5],
                    o.OutBot, idx * 24, o.OutCids, co, o.OutCfeats, fo, out botIdx, out cflag);
            }
            else
            {
                int ib = idx * 16;
                nc = UltraGpu.BuildTerminalCands(ref rs, RT, UT, InI, ib + 4, InI[ib], InF, ib + 2, InI[ib + 1],
                    InI[ib + 2], InI[ib + 3], InF[ib], InF[ib + 1],
                    o.OutCids, co, o.OutCfeats, fo, out botIdx, out cflag);
            }

            o.OutNC[idx] = (ushort)nc;
            o.OutFlags[idx] = oflag | cflag | (rs.runOver != 0 ? UltraGpu.FlagRunOver : 0);
            o.OutBot[idx * 24 + 23] = botIdx;

            UltraGpu.EvalLogits(W, W, 0, o.OutSt, so, o.OutOwn, oo, nOwned, o.OutCids, co, o.OutCfeats, fo, nc, o.OutLogits, co, o.Work, wo);
            CompatPrng prng = default;
            CompatPrng.Init(ref prng, unchecked(idx * 7919 + wver * 104729 + 12345));
            o.OutGreedy[idx] = UltraGpu.PickAction(o.OutLogits, co, nc, true, ref prng, o.PrBuf, co, out _);
            o.OutStoch[idx]  = UltraGpu.PickAction(o.OutLogits, co, nc, false, ref prng, o.PrBuf, co, out float lp);
            o.OutLP[idx] = lp;
        }

        // =====================================================================
        //  本物の RunState をランダム構築し、GPU の RunSt へ完全転写
        // =====================================================================
        static void BuildRandomRunState(Random rnd, RunState run, out RunSt rs, int[] passiveIds, int[] weaponIds, int[] consIds, int[] termIds)
        {
            int[] depths = { 0, 1, 3, 5, 6, 7 };
            int depth = depths[rnd.Next(depths.Length)];
            run.currentFloor = FloorPlan.OrdinalOf(depth);
            run.playerMaxHP = 50 + rnd.Next(80);
            run.playerHP = 1 + rnd.Next(run.playerMaxHP);
            run.coins = rnd.Next(250);
            run.provisionCap = 5 + rnd.Next(6);
            run.provision = rnd.Next(run.provisionCap + 1);
            run.weaponMaterials = rnd.Next(20);
            run.ownedPassiveItems.Clear();
            run.ownedConsumables.Clear();
            run.lockedAxes.Clear();
            run.terminalDeck.Clear();
            run.ownedFlags.Clear();
            run.timedBuffs.Clear();
            run.timedDebuffs.Clear();

            rs = default;
            rs.depth = depth; rs.currentFloor = run.currentFloor;
            rs.pmax = run.playerMaxHP; rs.php = run.playerHP;
            rs.coins = run.coins; rs.provisionCap = run.provisionCap; rs.provision = run.provision;
            rs.weaponMaterials = run.weaponMaterials;
            rs.equippedDiceId = RunTables.RT[RTI.ID_StartingDie];
            run.equippedDiceId = RunTables.NameByDieId[rs.equippedDiceId];

            // パッシブ 0..24 個 (重複なし)
            int np = rnd.Next(25);
            var used = new HashSet<int>();
            for (int i = 0; i < np; i++)
            {
                int id = passiveIds[rnd.Next(passiveIds.Length)];
                if (!used.Add(id)) continue;
                run.ownedPassiveItems.Add(RunTables.NameByItemId[id]);
                RunStOps.SetFx(ref rs, rs.nfx++, id);
                RunStOps.SetOwn(ref rs, id, true);
            }
            // ロック軸 0..4 個
            int nl = rnd.Next(5);
            var usedAx = new HashSet<int>();
            for (int i = 0; i < nl; i++)
            {
                int ax = 1 + rnd.Next(8);
                if (!usedAx.Add(ax)) continue;
                run.lockedAxes.Add(RunTables.NameByAxisId[ax]);
                rs.lockedAxes |= (uint)(ax & 0xFF) << (rs.lockCount * 8);
                rs.lockCount++;
            }
            // 消耗品 0..8 個
            int nco = rnd.Next(9);
            for (int i = 0; i < nco; i++)
            {
                int cid = consIds[rnd.Next(consIds.Length)];
                run.ownedConsumables.Add(RunTables.NameByConsId[cid]);
                RunStOps.AddCons(ref rs, cid, 1);
            }
            // 武器
            if (rnd.Next(5) != 0)
            {
                int wid = weaponIds[rnd.Next(weaponIds.Length)];
                run.equippedWeaponId = RunTables.NameByItemId[wid];
                run.weaponPlus = rnd.Next(4);
                rs.equippedWeaponId = wid;
                rs.weaponPlus = run.weaponPlus;
            }
            else { run.equippedWeaponId = ""; run.weaponPlus = 0; }
            // 山札 5..18 枚
            int nd = 5 + rnd.Next(14);
            for (int i = 0; i < nd; i++)
            {
                int tid = termIds[rnd.Next(termIds.Length)];
                run.terminalDeck.Add(RunTables.NameByTermId[tid]);
                RunStOps.SetDeck(ref rs, rs.deckCount++, tid);
            }
        }

        // 本物 CPU 側の UMAC 推論 (UltraMacroPolicy と演算順完全一致・全 logit 返却)
        static void CpuLogits(float[] W, float[] st, List<int> owned, List<int> cids, List<float[]> cfeats, float[] logits)
        {
            var encIn = new float[UWI.EncIn];
            for (int i = 0; i < UWI.Msd; i++) encIn[i] = st[i];
            int oCnt = 0;
            if (owned.Count > 0)
            {
                for (int j = 0; j < UWI.Emb; j++) encIn[UWI.Msd + UWI.Emb + j] = float.NegativeInfinity;
                for (int k = 0; k < owned.Count; k++)
                {
                    int oid = owned[k];
                    if (oid <= 0 || oid >= UWI.Vocab) continue;
                    int off = UWI.O_ItemEmb + oid * UWI.Emb;
                    for (int j = 0; j < UWI.Emb; j++)
                    {
                        float v = W[off + j];
                        encIn[UWI.Msd + j] += v;
                        if (v > encIn[UWI.Msd + UWI.Emb + j]) encIn[UWI.Msd + UWI.Emb + j] = v;
                    }
                    oCnt++;
                }
            }
            if (oCnt > 0) { float inv = 1f / oCnt; for (int j = 0; j < UWI.Emb; j++) encIn[UWI.Msd + j] *= inv; }
            else for (int j = 0; j < UWI.Emb; j++) encIn[UWI.Msd + UWI.Emb + j] = 0f;

            var h1 = new float[UWI.H];
            for (int r = 0; r < UWI.H; r++)
            {
                float acc = W[UWI.O_Enc0B + r]; int row = UWI.O_Enc0W + r * UWI.EncIn;
                for (int c = 0; c < UWI.EncIn; c++) acc += W[row + c] * encIn[c];
                h1[r] = (float)Math.Tanh(acc);
            }
            var e = new float[UWI.H];
            for (int r = 0; r < UWI.H; r++)
            {
                float acc = W[UWI.O_Enc2B + r]; int row = UWI.O_Enc2W + r * UWI.H;
                for (int c = 0; c < UWI.H; c++) acc += W[row + c] * h1[c];
                e[r] = (float)Math.Tanh(acc);
            }
            var scIn = new float[UWI.ScIn];
            for (int i = 0; i < UWI.H; i++) scIn[i] = e[i];
            for (int ci = 0; ci < cfeats.Count; ci++)
            {
                int cid = cids[ci];
                if (cid > 0 && cid < UWI.Vocab) { int off = UWI.O_ItemEmb + cid * UWI.Emb; for (int j = 0; j < UWI.Emb; j++) scIn[UWI.H + j] = W[off + j]; }
                else for (int j = 0; j < UWI.Emb; j++) scIn[UWI.H + j] = 0f;
                var cf = cfeats[ci];
                for (int j = 0; j < UWI.Mcd; j++) scIn[UWI.H + UWI.Emb + j] = cf[j];
                float logit = W[UWI.O_Sc2B];
                for (int r = 0; r < UWI.H; r++)
                {
                    float acc = W[UWI.O_Sc0B + r]; int row = UWI.O_Sc0W + r * UWI.ScIn;
                    for (int c = 0; c < UWI.ScIn; c++) acc += W[row + c] * scIn[c];
                    logit += W[UWI.O_Sc2W + r] * (float)Math.Tanh(acc);
                }
                logits[ci] = logit;
            }
        }

        static (int greedy, int stoch, float lp) CpuPick(float[] logits, int nc, int idx, int wver)
        {
            double mx = double.NegativeInfinity;
            for (int i = 0; i < nc; i++) if (logits[i] > mx) mx = logits[i];
            var pr = new double[nc]; double z = 0;
            for (int i = 0; i < nc; i++) { pr[i] = Math.Exp(logits[i] - mx); z += pr[i]; }
            int g = 0; for (int i = 1; i < nc; i++) if (logits[i] > logits[g]) g = i;
            var rng = new Random(unchecked(idx * 7919 + wver * 104729 + 12345));
            double u = rng.NextDouble() * z, c = 0; int s = nc - 1;
            for (int i = 0; i < nc; i++) { c += pr[i]; if (u < c) { s = i; break; } }
            float lp = (float)Math.Log(pr[s] / z);
            return (g, s, lp);
        }

        // =====================================================================
        //  --verify-ultra <N> [--weights <bytes>] [--gtrj-out <path>]
        // =====================================================================
        public static int VerifyAll(int nPerPort, string weightsPath, string gtrjOut)
        {
            RunTables.Build();
            EventTables.Build();
            UltraTables.Build();
            UltraTables.LoadWeights(weightsPath, 0);
            RefSuper.Init();

            // ID プール
            var passList = new List<int>(); var wpnList = new List<int>();
            int nItems = RunTables.RT[RTI.N_Items], oItems = RunTables.RT[RTI.O_Items];
            for (int id = 1; id <= nItems; id++)
            {
                if (RunTables.RT[oItems + id * RTI.ItemStride + RTI.IF_Cat] == 1) wpnList.Add(id);
                else passList.Add(id);
            }
            var consList = new List<int>(); for (int c = 0; c < RunTables.RT[RTI.N_Cons]; c++) consList.Add(c);
            var termList = new List<int>(); for (int t = 0; t < RunTables.RT[RTI.N_Terms]; t++) termList.Add(t);
            int[] passArr = passList.ToArray(), wpnArr = wpnList.ToArray(), consArr = consList.ToArray(), termArr = termList.ToArray();

            var buildStateM = typeof(AutoRunner).GetMethod("BuildUltraState", PS);
            var buildOwnedM = typeof(AutoRunner).GetMethod("BuildUltraOwnedIds", PS);
            var scoreFlagM  = typeof(AutoRunner).GetMethod("ScoreFlagChoice", PI);

            using var ctx = Gpu.NewContext();
            using var dev = ctx.GetPreferredDevice(false).CreateAccelerator(ctx);
            using var dRT = dev.Allocate1D(RunTables.RT);
            using var dUT = dev.Allocate1D(UltraTables.UT);
            using var dUFT = dev.Allocate1D(UltraTables.UFT);
            using var dEv = dev.Allocate1D(EventTables.EvTbl);
            using var dW = dev.Allocate1D(UltraTables.Weights);

            using var dRS = dev.Allocate1D<RunSt>(nPerPort);
            using var dInI = dev.Allocate1D<int>(nPerPort * 16);
            using var dInF = dev.Allocate1D<float>(nPerPort * 16);
            using var dOutSt = dev.Allocate1D<float>(nPerPort * UWI.Msd);
            using var dOutOwn = dev.Allocate1D<ushort>(nPerPort * UltraGpu.MaxOwned);
            using var dOutNOwn = dev.Allocate1D<ushort>(nPerPort);
            using var dOutCids = dev.Allocate1D<ushort>(nPerPort * UltraGpu.MaxCands);
            using var dOutCfeats = dev.Allocate1D<float>(nPerPort * UltraGpu.MaxCands * UWI.Mcd);
            using var dOutNC = dev.Allocate1D<ushort>(nPerPort);
            using var dOutLg = dev.Allocate1D<float>(nPerPort * UltraGpu.MaxCands);
            using var dOutG = dev.Allocate1D<int>(nPerPort);
            using var dOutS = dev.Allocate1D<int>(nPerPort);
            using var dOutLP = dev.Allocate1D<float>(nPerPort);
            using var dOutBot = dev.Allocate1D<int>(nPerPort * 24);
            using var dOutFl = dev.Allocate1D<int>(nPerPort);
            using var dWork = dev.Allocate1D<float>((long)nPerPort * UltraGpu.WorkStride);
            using var dPr = dev.Allocate1D<double>(nPerPort * UltraGpu.MaxCands);

            var outBuf = new UltraOutBuf
            {
                OutSt = dOutSt.View, OutCfeats = dOutCfeats.View, OutLogits = dOutLg.View, OutLP = dOutLP.View, Work = dWork.View,
                OutOwn = dOutOwn.View, OutNOwn = dOutNOwn.View, OutCids = dOutCids.View, OutNC = dOutNC.View,
                OutGreedy = dOutG.View, OutStoch = dOutS.View, OutBot = dOutBot.View, OutFlags = dOutFl.View, PrBuf = dPr.View,
            };
            var kPort = dev.LoadAutoGroupedStreamKernel<Index1D, int, int, int, int,
                ArrayView<RunSt>, ArrayView<int>, ArrayView<int>, ArrayView<float>, ArrayView<int>, ArrayView<float>,
                ArrayView<int>, ArrayView<float>, UltraOutBuf>(KernelUltraPort);

            string[] portNames = { "0:秘宝提示(Offer)", "1:店(Shop)", "2:イベント(Event)", "3:端子報酬(Terminal)" };
            var summary = new StringBuilder();
            summary.AppendLine($"[Ultra Verify] weights={Path.GetFileName(weightsPath)} nPerPort={nPerPort}");
            int totalBad = 0;

            var gm = GameManager.Instance;
            var run = gm.Run;
            var db = ItemDatabase.Instance;
            var ar = RefSuper.Runner;
            EventChoiceScorer.TerminalPoints = null;
            EventChoiceScorer.AimEnd2 = false;
            typeof(MapManager).GetProperty("Sim")?.SetValue(MapManager.Instance, null);
            run.blockSeenSum = 0; run.blockSeenCount = 0;

            // ウォームアップ (JIT 除外のため)
            {
                var wRs = new RunSt[nPerPort];
                dRS.CopyFromCPU(wRs);
                kPort(1, 0, 0, UltraTables.UFT_BuyScoreOff, UltraTables.UFT_CursePenOff,
                    dRS.View, dRT.View, dUT.View, dUFT.View, dEv.View, dW.View, dInI.View, dInF.View, outBuf);
                dev.Synchronize();
            }

            for (int port = 0; port < 4; port++)
            {
                var rnd = new Random(100000 + port * 7919);
                var rsArr = new RunSt[nPerPort];
                var inI = new int[nPerPort * 16];
                var inF = new float[nPerPort * 16];
                var refSt = new float[nPerPort][];
                var refOwn = new List<int>[nPerPort];
                var refCids = new List<int>[nPerPort];
                var refCfeats = new List<float[]>[nPerPort];
                var refLg = new float[nPerPort][];
                var refG = new int[nPerPort];
                var refS = new int[nPerPort];
                var refLP = new float[nPerPort];
                var refBot = new int[nPerPort];

                for (int i = 0; i < nPerPort; i++)
                {
                    BuildRandomRunState(rnd, run, out rsArr[i], passArr, wpnArr, consArr, termArr);
                    refSt[i] = (float[])buildStateM.Invoke(null, new object[] { run });
                    refOwn[i] = (List<int>)buildOwnedM.Invoke(null, new object[] { run });
                    int ib = i * 16;
                    var cids = new List<int>();
                    var cfeats = new List<float[]>();
                    int botIdx = 0;

                    if (port == 0)
                    {
                        int nOff = 2 + rnd.Next(3);
                        var offers = new List<string>(nOff);
                        inI[ib + 0] = nOff;
                        int botBest = rnd.Next(nOff + 1) - 1;
                        inI[ib + 1] = botBest;
                        for (int k = 0; k < nOff; k++)
                        {
                            int pid = passArr[rnd.Next(passArr.Length)];
                            inI[ib + 2 + k] = pid;
                            offers.Add(RunTables.NameByItemId[pid]);
                        }
                        int lockCount = run.lockedAxes.Count;
                        int skipGold = AxisPool.SkipGoldFor(offers, run);
                        for (int k = 0; k < nOff; k++)
                        {
                            string id = offers[k]; var d = db.GetItem(id);
                            bool ranked = d != null && AxisPool.IsRanked(d.axis);
                            bool inLock = ranked && run.lockedAxes.Contains(d.axis);
                            bool newSlot = ranked && !inLock && lockCount < AxisPool.LockSlots;
                            float rarity = d != null ? ((int)d.rarity + 1) / 4f : 0f;
                            float axisCnt = ranked ? AxisRules.Count(run, d.axis) / 10f : 0f;
                            float buyScore = LearnedPriorityProvider.BuyScore(id) / 10f;
                            float cursed = BotHooks.CursePenalty(id) > 0f ? 1f : 0f;
                            float wants = BotHooks.WantsPassive(run, id) ? 1f : 0f;
                            cids.Add(UltraMacroPolicy.PassiveIndex(id));
                            cfeats.Add(new float[] { 0f, rarity, 0f, ranked ? 1f : 0f, axisCnt, inLock ? 1f : 0f, newSlot ? 1f : 0f, !ranked ? 1f : 0f, buyScore, cursed, wants, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f });
                        }
                        cids.Add(0);
                        cfeats.Add(new float[] { 0.75f, 0f, skipGold / 50f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, botBest < 0 ? 1f : 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f });
                        botIdx = (botBest >= 0 && botBest < nOff) ? botBest : nOff;
                    }
                    else if (port == 1)
                    {
                        int sc = 4 + rnd.Next(6);
                        rsArr[i].shop = default;
                        rsArr[i].shop.slotCount = sc;
                        rsArr[i].shop.rerollCount = rnd.Next(5);
                        int aff = run.coins;
                        int rrP = 10 + rsArr[i].shop.rerollCount * 5;
                        int effRr = rnd.Next(2) == 0 ? rrP : rrP + 10;
                        inI[ib + 0] = aff; inI[ib + 1] = rrP; inI[ib + 2] = effRr;
                        int lockCount = run.lockedAxes.Count;
                        int bestIdx = -1; float bestH = float.NegativeInfinity;
                        for (int k = 0; k < sc; k++)
                        {
                            bool isPass = rnd.Next(3) != 0;
                            int price = 10 + rnd.Next(120);
                            int itemId = isPass ? passArr[rnd.Next(passArr.Length)] : consArr[rnd.Next(consArr.Length)];
                            bool sold = rnd.Next(5) == 0;
                            ShopGpu.SetSlotRaw(ref rsArr[i].shop, k, ShopGpu.PackSlot(isPass ? ShopGpu.KindPassive : ShopGpu.KindCons, itemId + 1, price, price, 0, sold ? 1 : 0));
                            if (sold || price > aff) continue;
                            string name = isPass ? RunTables.NameByItemId[itemId] : RunTables.NameByConsId[itemId];
                            if (BotHooks.IsBanned(name)) continue;
                            var d = db.GetItem(name);
                            bool isHeal = !isPass && d != null && d.consFamily == "heal";
                            bool ranked = isPass && d != null && AxisPool.IsRanked(d.axis);
                            bool inLock = ranked && run.lockedAxes.Contains(d.axis);
                            bool newSlot = ranked && !inLock && lockCount < AxisPool.LockSlots;
                            float rarity = d != null ? ((int)d.rarity + 1) / 4f : 0f;
                            float axisCnt = ranked ? AxisRules.Count(run, d.axis) / 10f : 0f;
                            float scoreFeat = isPass ? LearnedPriorityProvider.BuyScore(name) / 10f : (d != null ? d.tier / 4f : 0.25f);
                            float wants = isPass ? (BotHooks.WantsPassive(run, name) ? 1f : 0f) : 0f;
                            int ci = cids.Count;
                            cids.Add(isPass ? UltraMacroPolicy.PassiveIndex(name) : 0);
                            cfeats.Add(new float[] { 0.25f, rarity, -price / 50f, ranked ? 1f : 0f, axisCnt, inLock ? 1f : 0f, newSlot ? 1f : 0f, (isPass && !ranked) ? 1f : 0f, scoreFeat, 0f, wants, isPass ? 0f : 0.25f, isHeal ? 1f : 0f, rsArr[i].shop.rerollCount / 5f, 0f, 0f, 0f, 0f, 0f, 0f });
                            float h = -100f;
                            if (isPass && wants > 0.5f) h = LearnedPriorityProvider.BuyScore(name) - price * 0.02f + 10f;
                            else if (!isPass && !isHeal && d != null && d.consFamily != "tactic" && run.coins >= price + 12) h = 1f + d.tier;
                            if (h > bestH) { bestH = h; bestIdx = ci; }
                        }
                        if (rsArr[i].shop.rerollCount < 5 && effRr <= run.coins && (ShopManager.RerollHardCap < 0 || rsArr[i].shop.rerollCount < ShopManager.RerollHardCap))
                        {
                            int ci = cids.Count;
                            cids.Add(0);
                            cfeats.Add(new float[] { 0.5f, 0f, -effRr / 50f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, rsArr[i].shop.rerollCount / 5f, 0f, 0f, 0f, 0f, 0f, 0f });
                            if (bestIdx < 0 && rsArr[i].shop.rerollCount < 3 && run.coins >= effRr + 15) { bestH = 0.5f; bestIdx = ci; }
                        }
                        int exitIdx = cids.Count;
                        cids.Add(0);
                        cfeats.Add(new float[] { 1.0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, rsArr[i].shop.rerollCount / 5f, 0f, 0f, 0f, 0f, 0f, 0f });
                        if (bestIdx < 0 || bestH < 0f) bestIdx = exitIdx;
                        botIdx = bestIdx;
                    }
                    else if (port == 2)
                    {
                        // 選択肢 2 個以上のイベントを選ぶ
                        int ei; EventDefinition def;
                        do { ei = rnd.Next(EventDatabase.All.Count); def = EventDatabase.All[ei]; }
                        while (def?.choices == null || def.choices.Count < 2);
                        int nCh = Math.Min(UTI.MaxChoices, def.choices.Count);
                        int selMask = 0;
                        for (int k = 0; k < nCh; k++) if (EventEncounter.IsChoiceSelectable(def, k, run)) selMask |= 1 << k;
                        if (selMask == 0) selMask = 1;
                        int botBest = rnd.Next(nCh);
                        int aimEnd2 = 0, caughtMask = 0;
                        inI[ib + 0] = ei; inI[ib + 1] = nCh; inI[ib + 2] = selMask; inI[ib + 3] = botBest; inI[ib + 4] = aimEnd2; inI[ib + 5] = caughtMask;
                        float mhp = Math.Max(1, run.playerMaxHP);
                        int botCi = -1;
                        for (int k = 0; k < nCh; k++)
                        {
                            var ch = def.choices[k];
                            if (ch == null || ((selMask >> k) & 1) == 0) continue;
                            if (aimEnd2 == 0 && EventChoiceScorer.GrantsRapier(ch)) continue;
                            float hpD = 0f, goldD = 0f, provD = 0f, maxHpD = 0f;
                            bool hasPass = false, hasCons = false, hasCombat = false, hasElite = false, hasDebuff = false, hasProb = false, hasBuff = false;
                            int specPass = 0;
                            if (ch.effects != null)
                            {
                                foreach (var e in ch.effects)
                                {
                                    if (e == null) continue;
                                    switch (e.type)
                                    {
                                        case EventEffectType.HpDelta: hpD += e.amount / mhp; break;
                                        case EventEffectType.HpFullHeal: hpD += (mhp - run.playerHP) / mhp; break;
                                        case EventEffectType.HpHalve: hpD -= (run.playerHP * 0.5f) / mhp; break;
                                        case EventEffectType.HpSetTo: hpD += (e.amount - run.playerHP) / mhp; break;
                                        case EventEffectType.MaxHpDelta: maxHpD += e.amount; break;
                                        case EventEffectType.GoldDelta: goldD += e.amount / 50f; break;
                                        case EventEffectType.HungerDelta:
                                        case EventEffectType.ProvisionDelta: provD += e.amount / 5f; break;
                                        case EventEffectType.MaterialDelta:
                                        case EventEffectType.GainConsumableItem: hasCons = true; break;
                                        case EventEffectType.GainPassiveItem:
                                        case EventEffectType.GainSpecificItem:
                                        case EventEffectType.OfferPassives:
                                        case EventEffectType.TradePassive:
                                            hasPass = true;
                                            if (specPass == 0 && !string.IsNullOrEmpty(e.param)) specPass = UltraMacroPolicy.PassiveIndex(e.param);
                                            break;
                                        case EventEffectType.EnterCombat: hasCombat = true; break;
                                        case EventEffectType.EnterEliteCombat: hasCombat = true; hasElite = true; break;
                                        case EventEffectType.TimedDebuff:
                                        case EventEffectType.PermanentDebuff:
                                        case EventEffectType.DiscardPassiveItem:
                                        case EventEffectType.DiscardFlag:
                                        case EventEffectType.ArmorDurabilityLoss: hasDebuff = true; break;
                                        case EventEffectType.Probability:
                                        case EventEffectType.DieRoll: hasProb = true; break;
                                        case EventEffectType.TimedBuff:
                                        case EventEffectType.NextShopDiscount:
                                        case EventEffectType.NextRestBonus:
                                        case EventEffectType.ForgeWeapon:
                                        case EventEffectType.Shortcut:
                                        case EventEffectType.RevealMap:
                                        case EventEffectType.RevealEncounters:
                                        case EventEffectType.RevealSupplies:
                                        case EventEffectType.OfferDieSwap: hasBuff = true; break;
                                    }
                                }
                            }
                            float sc = Math.Max(-2f, Math.Min(2f, EventChoiceScorer.Score(ch, run) / 50f));
                            float lethal = EventChoiceScorer.EndangersLife(ch, run) ? 1f : 0f;
                            float flagP = (int)scoreFlagM.Invoke(ar, new object[] { ch, run }) > 0 ? 1f : 0f;
                            if (k == botBest) botCi = cids.Count;
                            cids.Add(specPass);
                            cfeats.Add(new float[] { -0.5f, Math.Max(-1f, Math.Min(1f, hpD)), Math.Max(-2f, Math.Min(2f, goldD)), Math.Max(-1f, Math.Min(1f, provD)), hasPass ? 1f : 0f, hasCons ? 1f : 0f, hasElite ? 1f : (hasCombat ? 0.5f : 0f), hasDebuff ? 1f : 0f, sc, lethal, k == botBest ? 1f : 0f, Math.Min(2f, ch.TurnCost / 3f), flagP, hasProb ? 1f : 0f, 0f, 1f, 0f, hasBuff ? 1f : 0f, maxHpD > 0 ? 1f : (maxHpD < 0 ? -1f : 0f), 0f });
                        }
                        botIdx = botCi >= 0 ? botCi : 0;
                    }
                    else
                    {
                        int nOff = 3;
                        int botBest = rnd.Next(nOff + 1) - 1;
                        int shop = rnd.Next(2);
                        int total = run.terminalDeck.Count;
                        float shareNow = (float)rnd.NextDouble();
                        float blkShareNow = (float)rnd.NextDouble();
                        inI[ib + 0] = nOff; inI[ib + 1] = botBest; inI[ib + 2] = shop; inI[ib + 3] = total;
                        inF[ib + 0] = shareNow; inF[ib + 1] = blkShareNow;
                        for (int k = 0; k < nOff; k++)
                        {
                            int tid = termArr[rnd.Next(termArr.Length)];
                            float dsc = (float)(rnd.NextDouble() * 14.0 - 4.0);
                            inI[ib + 4 + k] = tid; inF[ib + 2 + k] = dsc;
                            string tname = RunTables.NameByTermId[tid];
                            var d = TerminalCards.Get(tname);
                            float rar = d == null ? 0f : d.rare ? 1f : d.basic ? 0.25f : 0.5f;
                            bool hasAxis = d != null && d.axis != null;
                            float axCnt = hasAxis ? AxisRules.Count(run, d.axis) / 10f : 0f;
                            int copies = 0; foreach (var x in run.terminalDeck) if (x == d.id) copies++;
                            float sc = Math.Max(-2f, Math.Min(2f, dsc / 5f));
                            cids.Add(UltraMacroPolicy.TerminalIndex(tname));
                            cfeats.Add(new float[] { -0.75f, rar, shop != 0 ? -0.5f : 0f, hasAxis ? 1f : 0f, axCnt, d != null && d.kind == TerminalKind.Attack ? 1f : 0f, d != null && d.kind == TerminalKind.Block ? 1f : 0f, d != null && d.disposable ? 1f : 0f, sc, Math.Min(2f, copies / 3f), k == botBest ? 1f : 0f, d != null && d.permanent ? 1f : 0f, shareNow, blkShareNow, 0f, 0f, 1f, 0f, Math.Min(2f, total / 15f), shop != 0 ? 1f : 0f });
                        }
                        cids.Add(0);
                        cfeats.Add(new float[] { -1.0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, botBest < 0 ? 1f : 0f, 0f, shareNow, blkShareNow, 0f, 0f, 1f, 1f, Math.Min(2f, total / 15f), shop != 0 ? 1f : 0f });
                        botIdx = (botBest >= 0 && botBest < nOff) ? botBest : nOff;
                    }

                    refCids[i] = cids; refCfeats[i] = cfeats; refBot[i] = botIdx;
                    var lg = new float[cids.Count];
                    CpuLogits(UltraTables.Weights, refSt[i], refOwn[i], cids, cfeats, lg);
                    refLg[i] = lg;
                    (refG[i], refS[i], refLP[i]) = CpuPick(lg, cids.Count, i, 0);
                }

                dRS.CopyFromCPU(rsArr); dInI.CopyFromCPU(inI); dInF.CopyFromCPU(inF);
                var sw = Stopwatch.StartNew();
                kPort(nPerPort, port, 0, UltraTables.UFT_BuyScoreOff, UltraTables.UFT_CursePenOff,
                    dRS.View, dRT.View, dUT.View, dUFT.View, dEv.View, dW.View, dInI.View, dInF.View, outBuf);
                dev.Synchronize();
                double sec = sw.Elapsed.TotalSeconds;

                var gSt = dOutSt.GetAsArray1D(); var gOwn = dOutOwn.GetAsArray1D(); var gNOwn = dOutNOwn.GetAsArray1D();
                var gCids = dOutCids.GetAsArray1D(); var gCfeats = dOutCfeats.GetAsArray1D(); var gNC = dOutNC.GetAsArray1D();
                var gLg = dOutLg.GetAsArray1D(); var gG = dOutG.GetAsArray1D(); var gS = dOutS.GetAsArray1D(); var gLP = dOutLP.GetAsArray1D();
                var gBot = dOutBot.GetAsArray1D(); var gFl = dOutFl.GetAsArray1D();

                int badSt = 0, badOwn = 0, badCf = 0, badLg = 0, badG = 0, badS = 0, badLP = 0;
                int shown = 0;
                for (int i = 0; i < nPerPort; i++)
                {
                    bool err = false;
                    for (int j = 0; j < UWI.Msd; j++)
                        if (BitConverter.SingleToInt32Bits(gSt[i * UWI.Msd + j]) != BitConverter.SingleToInt32Bits(refSt[i][j]))
                        { badSt++; err = true; if (shown++ < 5) Console.WriteLine($"  [p{port} #{i} st[{j}]] GPU={gSt[i*UWI.Msd+j]} CPU={refSt[i][j]}"); break; }
                    if (gNOwn[i] != refOwn[i].Count) { badOwn++; err = true; }
                    else for (int j = 0; j < gNOwn[i]; j++) if (gOwn[i * UltraGpu.MaxOwned + j] != refOwn[i][j]) { badOwn++; err = true; break; }
                    int nc = refCids[i].Count;
                    if (gNC[i] != nc) { badCf++; err = true; if (shown++ < 5) Console.WriteLine($"  [p{port} #{i} nc] GPU={gNC[i]} CPU={nc}"); }
                    else
                    {
                        for (int k = 0; k < nc; k++)
                        {
                            if (gCids[i * UltraGpu.MaxCands + k] != refCids[i][k]) { badCf++; err = true; break; }
                            for (int j = 0; j < UWI.Mcd; j++)
                                if (BitConverter.SingleToInt32Bits(gCfeats[(i * UltraGpu.MaxCands + k) * UWI.Mcd + j]) != BitConverter.SingleToInt32Bits(refCfeats[i][k][j]))
                                { badCf++; err = true; if (shown++ < 5) Console.WriteLine($"  [p{port} #{i} cf[{k},{j}] ei={inI[i*16]} fl={rsArr[i].currentFloor} hp={rsArr[i].php}/{rsArr[i].pmax} c={rsArr[i].coins}] GPU={gCfeats[(i*UltraGpu.MaxCands+k)*UWI.Mcd+j]:R} CPU={refCfeats[i][k][j]:R}"); goto doneCf; }
                        }
                        doneCf:;
                        for (int k = 0; k < nc; k++)
                            if (BitConverter.SingleToInt32Bits(gLg[i * UltraGpu.MaxCands + k]) != BitConverter.SingleToInt32Bits(refLg[i][k]))
                            { badLg++; err = true; if (shown++ < 5) Console.WriteLine($"  [p{port} #{i} lg[{k}]] GPU={gLg[i*UltraGpu.MaxCands+k]:R} CPU={refLg[i][k]:R}"); break; }
                    }
                    if (gG[i] != refG[i]) { badG++; err = true; }
                    if (gS[i] != refS[i]) { badS++; err = true; }
                    if (BitConverter.SingleToInt32Bits(gLP[i]) != BitConverter.SingleToInt32Bits(refLP[i])) { badLP++; err = true; }
                    if (err) totalBad++;
                }
                string line = $"  {portNames[port]}: {nPerPort} 判断・不一致 st={badSt} own={badOwn} cf={badCf} lg={badLg} greedy={badG} stoch={badS} lp={badLP} | GPU {sec * 1000:F1} ms ({nPerPort / Math.Max(sec, 1e-9):F0} 判断/秒)";
                Console.WriteLine(line);
                summary.AppendLine(line);

                // Port 0 の先頭 200 判断を GTRJ 書き出し確認
                if (port == 0 && !string.IsNullOrEmpty(gtrjOut))
                {
                    int m = Math.Min(200, nPerPort);
                    var gruns = new UltraGpu.GtrjRun[m];
                    var bots = new int[m];
                    for (int i = 0; i < m; i++)
                    {
                        gruns[i] = new UltraGpu.GtrjRun { seed = 100_000_000L + i, decOffset = (uint)i, decCount = 1, depth = rsArr[i].depth, weightsVer = 0, c3 = 1, c5 = 1, won = 1, flags = (byte)gFl[i] };
                        bots[i] = gBot[i * 24 + 23];
                    }
                    UltraGpu.WriteGtrj(gtrjOut, gruns, 0, 100_000_000L, gSt, gNOwn, gNC, gS, bots, gLP, gOwn, gCids, gCfeats, m);
                    Console.WriteLine($"  [GTRJ] 書き出し完了: {gtrjOut} ({m} ラン・{new FileInfo(gtrjOut).Length} B)");
                }
            }
            string outTxt = Path.Combine(Program.Work, "out_ultra_" + Path.GetFileNameWithoutExtension(weightsPath) + ".txt");
            File.WriteAllText(outTxt, summary.ToString(), new UTF8Encoding(false));
            return totalBad == 0 ? 0 : 1;
        }
    }
}
