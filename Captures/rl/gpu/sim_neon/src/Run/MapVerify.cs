// 段取り 5 (流れ B): CPU 事前生成レイアウト (フラット int[] ML) + GPU FreeMapGpu の 5,000 層突き合わせ (全 6 深さ 0,1,3,5,6,7)。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using GameLoop;
using MapSystem;
using MapSystem.FreeMove;
using ILGPU;
using ILGPU.Runtime;

namespace GpuSim
{
    public static class MapLayoutBuilder
    {
        static readonly Dictionary<string, short> _enemyIdMap = new Dictionary<string, short>();
        static short _nextEnemyId = 1;

        static short EnemyIdOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return 0;
            if (_enemyIdMap.TryGetValue(id, out short v)) return v;
            v = _nextEnemyId++;
            _enemyIdMap[id] = v;
            return v;
        }

        static int ProfileIdOf(FoeProfile p)
            => p == null ? 3 : p.id == "summoner" ? 0 : p.id == "hound" ? 1 : p.id == "sprinter" ? 2 : 3;

        static void WriteU64(int[] ml, int idx, ulong v)
        {
            ml[idx] = (int)(uint)(v & 0xFFFFFFFFUL);
            ml[idx + 1] = (int)(uint)(v >> 32);
        }

        static void WriteF64(int[] ml, int idx, double v)
            => WriteU64(ml, idx, (ulong)BitConverter.DoubleToInt64Bits(v));

        static void WritePackedByte(int[] ml, int secOff, int i, int val)
        {
            int sh = (i & 3) << 3;
            ml[secOff + (i >> 2)] = (ml[secOff + (i >> 2)] & ~(0xFF << sh)) | ((val & 0xFF) << sh);
        }

        static void WritePackedShort(int[] ml, int secOff, int i, short val)
        {
            int sh = (i & 1) << 4;
            ml[secOff + (i >> 1)] = (ml[secOff + (i >> 1)] & ~(0xFFFF << sh)) | (((ushort)val) << sh);
        }

        public static void PackInto(int[] ml, int slot, FloorMap map, FreeMapSim sim)
        {
            var L = map.layout;
            if (L.Count > MLI.MaxNodes) throw new Exception($"nodeCount {L.Count} > {MLI.MaxNodes}");
            int b = slot * MLI.Stride;
            ml[b + MLI.Floor]        = L.floor;
            ml[b + MLI.NodeCount]    = L.Count;
            ml[b + MLI.Start]        = L.start;
            ml[b + MLI.Goal]         = L.goal;
            ml[b + MLI.Storm]        = L.storm ? 1 : 0;
            ml[b + MLI.Home]         = sim.Home;
            ml[b + MLI.TreasureNode] = sim.TreasureNode;
            ml[b + MLI.HasFoe]       = sim.HasFoe ? 1 : 0;
            ml[b + MLI.FoeProfileId] = ProfileIdOf(sim.Profile);
            ml[b + MLI.Weather]      = (int)sim.Weather;

            ulong tMask = 0;
            foreach (int t in sim.Territory) if (t >= 0 && t < 64) tMask |= 1UL << t;
            WriteU64(ml, b + MLI.TerrLo, tMask);
            ulong initRev = 0;
            for (int i = 0; i < L.Count && i < 64; i++)
                if (i == L.start || (i == L.goal && !L.storm) || i == L.fixedEvent || i == L.gate)
                    initRev |= 1UL << i;
            WriteU64(ml, b + MLI.InitRevLo, initRev);
            WriteF64(ml, b + MLI.StormOffXLo, L.stormOffset.x);
            WriteF64(ml, b + MLI.StormOffYLo, L.stormOffset.y);
            WriteF64(ml, b + MLI.FullRadLo, L.storm ? Storm.FullRadius(L) : 0.0);
            WriteF64(ml, b + MLI.FinalRadLo, L.storm ? Storm.FinalRadius(L) : 0.0);

            int wpN = sim.Waypoints.Count;
            if (wpN > MLI.MaxWp) throw new Exception($"wpCount {wpN} > {MLI.MaxWp}");
            ml[b + MLI.WpCount] = wpN;
            for (int i = 0; i < wpN; i++) WritePackedByte(ml, b + MLI.O_Waypoints, i, sim.Waypoints[i]);

            for (int i = 0; i < L.Count; i++)
            {
                ml[b + MLI.O_PosX + i] = BitConverter.SingleToInt32Bits((float)L.pos[i].x);
                ml[b + MLI.O_PosY + i] = BitConverter.SingleToInt32Bits((float)L.pos[i].y);
                var node = map.GetNodeByIndex(i);
                FloorManager.EnsureEncounter(L.floor, node);
                WritePackedByte(ml, b + MLI.O_Types, i, (int)node.EffectiveType);
                WritePackedByte(ml, b + MLI.O_Bands, i, node.Band >= 0 ? node.Band : 0);
                WritePackedShort(ml, b + MLI.O_EncA, i, EnemyIdOf(node.encounterEnemyA));
                WritePackedShort(ml, b + MLI.O_EncB, i, EnemyIdOf(node.encounterEnemyB));

                int deg = L.adj[i].Count;
                if (deg > MLI.MaxDeg) throw new Exception($"deg[{i}]={deg} > {MLI.MaxDeg}");
                WritePackedByte(ml, b + MLI.O_Deg, i, deg);
                for (int k = 0; k < deg; k++)
                    WritePackedByte(ml, b + MLI.O_Adj, i * MLI.MaxDeg + k, L.adj[i][k]);
            }
        }
    }

    public static class MapVerify
    {
        sealed class TestWallet : IFreeMapWallet
        {
            public int Provision { get; set; }
            public int Hp { get; set; }
            public void SpendProvision(int amount) { Provision = Math.Max(0, Provision - amount); }
            public bool PayHp(int amount) { Hp = Math.Max(0, Hp - amount); return Hp <= 0; }
        }

        static void KernelRunB(Index1D i, ArrayView<int> ML, ArrayView<int> perksArr, ArrayView<int> RT, ArrayView<MapSt> outMaps, ArrayView<ulong> outStormMask, ArrayView<int> outHpProv)
        {
            int seed = i;
            int b = seed * MLI.Stride;
            RunSt rs = default;
            rs.pmax = 85;
            rs.php = 85;
            rs.provisionCap = 10;
            rs.provision = 10;
            FreeMapGpu.Init(ML, seed, ref rs.map, perksArr[seed]);

            uint h = (uint)(seed * 2654435761U + 17U);
            for (int step = 0; step < 30; step++)
            {
                if (rs.map.dead != 0) break;
                if (rs.map.contact == 1) { FreeMapGpu.ResolveBodyFled(ML, b, ref rs.map); continue; }
                if (rs.map.contact == 2) { FreeMapGpu.ResolveFamiliarFight(ML, b, ref rs.map, true); continue; }

                h = h * 1664525U + 1013904223U;
                int op = (int)(h % 10U);
                if (op == 0) FreeMapGpu.Survey(ML, b, ref rs);
                else if (op == 1) FreeMapGpu.Wait(ML, b, ref rs);
                else if (op == 2) FreeMapGpu.PlaceLure(ML, b, ref rs);
                else if (op == 3) FreeMapGpu.AddInstability(ML, b, ref rs.map, 3);
                else
                {
                    int deg = FreeMapGpu.Deg(ML, b, rs.map.me);
                    if (deg > 0)
                    {
                        int pick = (int)((h >> 8) % (uint)deg);
                        int nxt = FreeMapGpu.Adj(ML, b, rs.map.me, pick);
                        FreeMapGpu.MoveTo(ML, b, ref rs, nxt, RT);
                    }
                }
            }

            ulong sMask = 0;
            for (int v = 0; v < rs.map.nodeCount; v++)
                if (FreeMapGpu.InStormNow(ML, b, ref rs.map, v)) sMask |= 1UL << v;

            outMaps[seed] = rs.map;
            outStormMask[seed] = sMask;
            outHpProv[seed * 2 + 0] = rs.php;
            outHpProv[seed * 2 + 1] = rs.provision;
        }

        public static int VerifyB(int n)
        {
            RunTables.Build();
            int[] depths = { 0, 1, 3, 5, 6, 7 };
            var ml = new int[n * MLI.Stride];
            var perksArr = new int[n];
            var refMaps = new MapSt[n];
            var refStormMask = new ulong[n];
            var refHpProv = new int[n * 2];

            GameRng.SetMasterSeed(Program.MasterSeed);
            GameHooks.StormEnabled = true;
            GameHooks.StormClock = StormClock.Instability;
            GameHooks.PursuerLeavesTerritory = false;
            GameHooks.TerritoryKeepBypass = true;
            UnityEngine.Debug.unityLogger.logEnabled = false;

            var swGen = Stopwatch.StartNew();
            var sims = new FreeMapSim[n];
            var wallets = new TestWallet[n];
            for (int i = 0; i < n; i++)
            {
                int floor = depths[i % depths.Length];
                GameRng.BeginRun(i);
                var map = MapGenerator.Generate(floor);
                bool withFoe = FloorPlan.HasWanderer(floor);
                bool nightRing = (i & 1) != 0;
                bool birdComp  = (i & 2) != 0;
                bool smokeBall = (i & 4) != 0;
                bool mapSketch = (i & 8) != 0;
                bool oiledBoot = (i & 16) != 0;
                bool mirrorCh  = (i & 32) != 0;
                var perks = new FreeMapPerks
                {
                    smokeCharges = smokeBall ? 1 : 0,
                    sketchRadius = mapSketch ? NavItems.SketchRadius : 0,
                    familiarSee  = mirrorCh ? NavItems.MirrorFamiliarSee : FreeMapParams.FamiliarSee,
                    vision       = nightRing ? NavItems.NightVision : FreeMapParams.Vision,
                    goalwardHalf = birdComp,
                    ignoreSand   = oiledBoot,
                    hailHpCut    = oiledBoot ? 1 : 0,
                };
                perksArr[i] = FreeMapGpu.PackPerks(perks.vision, perks.familiarSee, perks.beaconRange,
                    perks.goalwardHalf, perks.ignoreSand, perks.hailHpCut > 0, smokeBall, false, mapSketch);

                var w = new TestWallet { Provision = 10, Hp = 85 };
                var sim = new FreeMapSim(map.layout, w, withFoe, withFoe ? FoeProfile.ForFloor(floor) : null, null, perks);
                sim.ConfigureTerritory(true, true, true);
                sim.ConfigureStorm(StormClock.Instability);
                if (MapManager.IsRelayType(map.layout.types[map.layout.start])) sim.AddRelayPoint(map.layout.start);

                MapLayoutBuilder.PackInto(ml, i, map, sim);
                sims[i] = sim;
                wallets[i] = w;
            }
            double genSec = swGen.Elapsed.TotalSeconds;

            var swCpu = Stopwatch.StartNew();
            for (int i = 0; i < n; i++)
            {
                var sim = sims[i];
                var w = wallets[i];
                uint h = (uint)(i * 2654435761U + 17U);
                for (int step = 0; step < 30; step++)
                {
                    if (sim.Dead) break;
                    if (sim.Contact == FreeMapSim.ContactKind.Body) { sim.ResolveBodyFled(); continue; }
                    if (sim.Contact == FreeMapSim.ContactKind.Familiar) { sim.ResolveFamiliarFight(true); continue; }

                    h = h * 1664525U + 1013904223U;
                    int op = (int)(h % 10U);
                    if (op == 0) sim.Survey();
                    else if (op == 1) sim.Wait();
                    else if (op == 2) sim.PlaceLure();
                    else if (op == 3) sim.AddInstability(InstabilitySource.Treasure, 1);
                    else
                    {
                        var nb = sim.Neighbors(sim.Me);
                        if (nb.Count > 0)
                        {
                            int pick = (int)((h >> 8) % (uint)nb.Count);
                            sim.MoveTo(nb[pick]);
                        }
                    }
                }
                MapSt rm = default;
                rm.me = sim.Me; rm.prevNode = sim.PrevNode; rm.turn = sim.Turn; rm.dead = sim.Dead ? 1 : 0;
                rm.foeAlive = sim.FoeAlive ? 1 : 0; rm.foeNode = sim.FoeNode; rm.foeMode = (int)sim.FoeMode;
                rm.lastSeen = sim.LastSeen; rm.foeFreezeTurns = sim.FoeFreezeTurns;
                rm.famCount = sim.Familiars.Count;
                for (int k = 0; k < rm.famCount && k < MapSt.MaxFam; k++)
                {
                    rm.famPos = FreeMapGpu.SetByte8(rm.famPos, k, sim.Familiars[k].pos);
                    int t = sim.Familiars[k].target;
                    rm.famTgt = FreeMapGpu.SetByte8(rm.famTgt, k, t < 0 ? 255 : t);
                    if (sim.Familiars[k].hound) rm.famHoundMask |= 1 << k;
                }
                rm.lureCount = sim.Lures.Count;
                for (int k = 0; k < rm.lureCount && k < MapSt.MaxLure; k++)
                {
                    rm.lureNode = FreeMapGpu.SetByte8(rm.lureNode, k, sim.Lures[k].node);
                    rm.lureTurn = FreeMapGpu.SetByte8(rm.lureTurn, k, sim.Lures[k].turnsLeft);
                }
                rm.contact = (int)sim.Contact; rm.pendingArrival = sim.PendingArrival;
                rm.instability = sim.Instability; rm.smokeLeft = sim.SmokeLeft;
                ulong km = 0, sm = 0, stMask = 0;
                for (int v = 0; v < sim.Layout.Count; v++)
                {
                    if (sim.Known[v]) km |= 1UL << v;
                    if (sim.Scouted[v]) sm |= 1UL << v;
                    if (sim.InStorm(v)) stMask |= 1UL << v;
                }
                rm.knownMask = km; rm.scoutedMask = sm;
                refMaps[i] = rm;
                refStormMask[i] = stMask;
                refHpProv[i * 2 + 0] = w.Hp;
                refHpProv[i * 2 + 1] = w.Provision;
            }
            double cpuSec = swCpu.Elapsed.TotalSeconds;

            using var ctx = Gpu.NewContext();
            using var dev = ctx.GetPreferredDevice(false).CreateAccelerator(ctx);
            using var dML = dev.Allocate1D(ml);
            using var dP = dev.Allocate1D(perksArr);
            using var dRT = dev.Allocate1D(RunTables.RT);
            using var dOut = dev.Allocate1D<MapSt>(n);
            using var dStm = dev.Allocate1D<ulong>(n);
            using var dHp = dev.Allocate1D<int>(n * 2);
            var kernel = dev.LoadAutoGroupedStreamKernel<Index1D, ArrayView<int>, ArrayView<int>, ArrayView<int>, ArrayView<MapSt>, ArrayView<ulong>, ArrayView<int>>(KernelRunB);

            kernel(n, dML.View, dP.View, dRT.View, dOut.View, dStm.View, dHp.View);
            dev.Synchronize();
            var swGpu = Stopwatch.StartNew();
            kernel(n, dML.View, dP.View, dRT.View, dOut.View, dStm.View, dHp.View);
            dev.Synchronize();
            double gpuSec = swGpu.Elapsed.TotalSeconds;

            var gpuMaps = dOut.GetAsArray1D();
            var gpuStm = dStm.GetAsArray1D();
            var gpuHp = dHp.GetAsArray1D();

            int ok = 0, bad = 0;
            string firstDiff = null;
            for (int i = 0; i < n; i++)
            {
                string diff = CompareMap(in refMaps[i], in gpuMaps[i], refStormMask[i], gpuStm[i], refHpProv[i * 2], gpuHp[i * 2], refHpProv[i * 2 + 1], gpuHp[i * 2 + 1]);
                if (diff == null) ok++;
                else { bad++; if (firstDiff == null) firstDiff = $"floorIdx={i} (depth={depths[i % depths.Length]}): {diff}"; }
            }
            int mstSize = Marshal.SizeOf<MapSt>();
            int runSize = Marshal.SizeOf<RunSt>();
            string line = $"[Flow B] {n} 層 (全 6 深さ・各 30 手): 一致 {ok} / 不一致 {bad}・ML={MLI.Stride * 4}B/層 MapSt={mstSize}B RunSt={runSize}B・CPU生成 {n / genSec:F0} 層/秒 ({genSec:F2}s)・GPU航行 {n / gpuSec:F0} 層/秒 ({gpuSec * 1000:F2}ms)・CPU航行 {n / cpuSec:F0} 層/秒 ({cpuSec:F2}s)";
            Console.WriteLine(line);
            if (firstDiff != null) Console.WriteLine("最初の食い違い: " + firstDiff);
            File.WriteAllText(Path.Combine(Program.Work, "out_flow_b.txt"), line + (firstDiff != null ? "\n" + firstDiff : "") + "\n");
            return bad == 0 ? 0 : 1;
        }

        static string CompareMap(in MapSt a, in MapSt b, ulong aStm, ulong bStm, int aHp, int bHp, int aPr, int bPr)
        {
            if (aHp != bHp) return $"hp: ref={aHp} gpu={bHp}";
            if (aPr != bPr) return $"prov: ref={aPr} gpu={bPr}";
            if (a.me != b.me) return $"me: ref={a.me} gpu={b.me}";
            if (a.prevNode != b.prevNode) return $"prevNode: ref={a.prevNode} gpu={b.prevNode}";
            if (a.turn != b.turn) return $"turn: ref={a.turn} gpu={b.turn}";
            if (a.dead != b.dead) return $"dead: ref={a.dead} gpu={b.dead}";
            if (a.instability != b.instability) return $"instability: ref={a.instability} gpu={b.instability}";
            if (aStm != bStm) return $"inStormMask: ref={aStm:X} gpu={bStm:X}";
            if (a.knownMask != b.knownMask) return $"knownMask: ref={a.knownMask:X} gpu={b.knownMask:X}";
            if (a.scoutedMask != b.scoutedMask) return $"scoutedMask: ref={a.scoutedMask:X} gpu={b.scoutedMask:X}";
            if (a.foeAlive != b.foeAlive) return $"foeAlive: ref={a.foeAlive} gpu={b.foeAlive}";
            if (a.foeNode != b.foeNode) return $"foeNode: ref={a.foeNode} gpu={b.foeNode}";
            if (a.foeMode != b.foeMode) return $"foeMode: ref={a.foeMode} gpu={b.foeMode}";
            if (a.lastSeen != b.lastSeen) return $"lastSeen: ref={a.lastSeen} gpu={b.lastSeen}";
            if (a.foeFreezeTurns != b.foeFreezeTurns) return $"foeFreeze: ref={a.foeFreezeTurns} gpu={b.foeFreezeTurns}";
            if (a.contact != b.contact) return $"contact: ref={a.contact} gpu={b.contact}";
            if (a.pendingArrival != b.pendingArrival) return $"pendingArrival: ref={a.pendingArrival} gpu={b.pendingArrival}";
            if (a.smokeLeft != b.smokeLeft) return $"smokeLeft: ref={a.smokeLeft} gpu={b.smokeLeft}";
            if (a.famCount != b.famCount || a.famPos != b.famPos || a.famTgt != b.famTgt || a.famHoundMask != b.famHoundMask)
                return $"fam: ref=({a.famCount},{a.famPos:X},{a.famTgt:X},{a.famHoundMask}) gpu=({b.famCount},{b.famPos:X},{b.famTgt:X},{b.famHoundMask})";
            if (a.lureCount != b.lureCount || a.lureNode != b.lureNode || a.lureTurn != b.lureTurn)
                return $"lure: ref=({a.lureCount},{a.lureNode:X},{a.lureTurn:X}) gpu=({b.lureCount},{b.lureNode:X},{b.lureTurn:X})";
            return null;
        }
    }
}
