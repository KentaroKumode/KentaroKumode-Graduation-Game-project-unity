// 段取り 5 (流れ B): CPU 事前生成レイアウト (フラット int[] ML) + GPU 動的航行 (FreeMapGpu / MapSt)。
// unsafe / fixed / stackalloc を一切使わず、純粋な ulong/int パックで ILGPU 1.5.3 完全互換。
using System;
using ILGPU;
using MapSystem;
using MapSystem.FreeMove;

namespace GpuSim
{
    /// <summary>事前生成レイアウト配列 ML (1 層 = Stride 個の int = 1,536 B) のオフセット定義。</summary>
    public static class MLI
    {
        public const int MaxNodes = 50;
        public const int MaxDeg = 12;
        public const int MaxWp = 16;

        // ヘッダ (0..23)
        public const int Floor          = 0;
        public const int NodeCount      = 1;
        public const int Start          = 2;
        public const int Goal           = 3;
        public const int Storm          = 4;
        public const int Home           = 5;
        public const int TreasureNode   = 6;
        public const int HasFoe         = 7;
        public const int FoeProfileId   = 8;
        public const int Weather        = 9;
        public const int WpCount        = 10;
        public const int TerrLo         = 11;
        public const int TerrHi         = 12;
        public const int StormOffXLo    = 13;
        public const int StormOffXHi    = 14;
        public const int StormOffYLo    = 15;
        public const int StormOffYHi    = 16;
        public const int FullRadLo      = 17;
        public const int FullRadHi      = 18;
        public const int FinalRadLo     = 19;
        public const int FinalRadHi     = 20;
        public const int InitRevLo      = 21;
        public const int InitRevHi      = 22;

        public const int O_Waypoints    = 24;   // 4 ints (16 bytes)
        public const int O_PosX         = 28;   // 50 ints (float bits)
        public const int O_PosY         = 78;   // 50 ints (float bits)
        public const int O_Types        = 128;  // 13 ints (52 bytes)
        public const int O_Bands        = 141;  // 13 ints (52 bytes)
        public const int O_Deg          = 154;  // 13 ints (52 bytes)
        public const int O_Adj          = 167;  // 150 ints (600 bytes = 50 × 12)
        public const int O_EncA         = 317;  // 25 ints (50 shorts)
        public const int O_EncB         = 342;  // 25 ints (50 shorts)
        public const int Stride         = 384;
    }

    public partial struct MapSt
    {
        public const int MaxFam = 8;
        public const int MaxLure = 8;

        public int layoutIdx, floor, nodeCount;
        public ulong knownMask, doneMask, scoutedMask, relaysMask, rev0;
        public int me, prevNode, lastArrived, turn, dead;
        public int hasFoe, foeAlive, foeNode, foeMode, lastSeen, lose, chaseTurns, chaseRest, patrol, sinceSummon, foeFreezeTurns, alertLure;
        public int famCount;
        public ulong famPos;       // 8 × byte
        public ulong famTgt;       // 8 × byte (255 = -1, 254 = -2)
        public int famHoundMask;   // bit k = fam k is hound
        public int lureCount;
        public ulong lureNode;     // 8 × byte
        public ulong lureTurn;     // 8 × byte
        public int contact, pendingArrival, treasureTaken, freeMovesLeft;
        public int instability, stormShift;
        public int beaconLeft, beacon, beaconGranted, goalwardSteps;
        public int perksMask;
        public int lastEvent;
    }

    /// <summary>50 点分の byte 配列 (ILGPU 互換・7 ulong = 56 バイト)。</summary>
    public struct Bytes56
    {
        public ulong w0, w1, w2, w3, w4, w5, w6;

        public static void Fill255(ref Bytes56 b)
        {
            const ulong all = 0xFFFFFFFFFFFFFFFFUL;
            b.w0 = all; b.w1 = all; b.w2 = all; b.w3 = all; b.w4 = all; b.w5 = all; b.w6 = all;
        }

        public static int Get(ref Bytes56 b, int i)
        {
            int sh = (i & 7) << 3;
            ulong w = (i >> 3) switch { 0 => b.w0, 1 => b.w1, 2 => b.w2, 3 => b.w3, 4 => b.w4, 5 => b.w5, _ => b.w6 };
            return (int)((w >> sh) & 0xFFUL);
        }

        public static void Set(ref Bytes56 b, int i, int val)
        {
            int sh = (i & 7) << 3;
            ulong mask = ~(0xFFUL << sh);
            ulong bits = ((ulong)(uint)val & 0xFFUL) << sh;
            switch (i >> 3)
            {
                case 0: b.w0 = (b.w0 & mask) | bits; break;
                case 1: b.w1 = (b.w1 & mask) | bits; break;
                case 2: b.w2 = (b.w2 & mask) | bits; break;
                case 3: b.w3 = (b.w3 & mask) | bits; break;
                case 4: b.w4 = (b.w4 & mask) | bits; break;
                case 5: b.w5 = (b.w5 & mask) | bits; break;
                default: b.w6 = (b.w6 & mask) | bits; break;
            }
        }
    }

    public static class FreeMapGpu
    {
        public static int FoeSteps(int prof) => prof == 0 ? 0 : prof == 2 ? 2 : 1;
        public static int FamSteps(int prof) => prof == 0 ? 1 : prof == 1 ? 2 : 0;
        public static bool ProfSummons(int prof) => prof == 0;
        public static bool ProfHound(int prof) => prof == 1;

        public static int PackPerks(int vision, int famSee, int beaconRange, bool goalwardHalf, bool ignoreSand, bool hailHpCut, bool beacon, bool sketch)
        {
            int m = 0;
            if (goalwardHalf) m |= 1;
            if (ignoreSand) m |= 2;
            if (hailHpCut) m |= 4;
            if (beacon) m |= 16;
            if (sketch) m |= 32;
            m |= (vision & 0xF) << 8;
            m |= (famSee & 0xF) << 12;
            m |= (beaconRange & 0xF) << 16;
            return m;
        }

        public static int VisionOf(int pm) => (pm >> 8) & 0xF;
        public static int FamSeeOf(int pm) => (pm >> 12) & 0xF;
        public static int BeaconRangeOf(int pm) => (pm >> 16) & 0xF;

        public static bool Bit(ulong mask, int i) => i >= 0 && i < 64 && (mask & (1UL << i)) != 0;
        public static ulong SetBit(ulong mask, int i) => (i >= 0 && i < 64) ? (mask | (1UL << i)) : mask;

        public static int GetByte8(ulong w, int i) => (int)((w >> (i << 3)) & 0xFFUL);
        public static ulong SetByte8(ulong w, int i, int v)
        {
            int sh = i << 3;
            return (w & ~(0xFFUL << sh)) | (((ulong)(uint)v & 0xFFUL) << sh);
        }

        // ── ML 読み取りヘルパ ──
        public static ulong ReadU64(ArrayView<int> ML, int loIdx)
            => ((ulong)(uint)ML[loIdx]) | (((ulong)(uint)ML[loIdx + 1]) << 32);

        public static double ReadF64(ArrayView<int> ML, int loIdx)
            => Interop.IntAsFloat(ReadU64(ML, loIdx));

        public static float ReadF32(ArrayView<int> ML, int idx)
            => Interop.IntAsFloat((uint)ML[idx]);

        public static int ReadPackedByte(ArrayView<int> ML, int secOff, int i)
            => (ML[secOff + (i >> 2)] >> ((i & 3) << 3)) & 0xFF;

        public static int Deg(ArrayView<int> ML, int b, int u) => ReadPackedByte(ML, b + MLI.O_Deg, u);
        public static int Adj(ArrayView<int> ML, int b, int u, int k) => ReadPackedByte(ML, b + MLI.O_Adj, u * MLI.MaxDeg + k);
        public static int NodeType(ArrayView<int> ML, int b, int u) => ReadPackedByte(ML, b + MLI.O_Types, u);
        public static int Waypoint(ArrayView<int> ML, int b, int k) => ReadPackedByte(ML, b + MLI.O_Waypoints, k);
        public static ulong TerrMask(ArrayView<int> ML, int b) => ReadU64(ML, b + MLI.TerrLo);

        // ── 嵐 (Storm + Instability・double で本物とビット一致) ──
        public static int InstabilityStart(int depth) => depth == 6 ? FreeMapParams.InstabilityDepth6Start : 0;
        public static int InstabilityPhase1At(int depth) => depth == 1 ? FreeMapParams.InstabilityDepth1Phase1At : FreeMapParams.InstabilityPhase1At;
        public static int StormTime(ArrayView<int> ML, int b, ref MapSt m)
            => ML[b + MLI.Storm] == 0 ? int.MinValue : (m.instability - InstabilityPhase1At(ML[b + MLI.Floor]));

        public static int StormPhaseOf(int s)
        {
            const int len1 = FreeMapParams.InstabilityPhase2At - FreeMapParams.InstabilityPhase1At;
            const int len2 = FreeMapParams.InstabilityPhase3At - FreeMapParams.InstabilityPhase2At;
            const int len3 = FreeMapParams.InstabilityPhase4At - FreeMapParams.InstabilityPhase3At;
            if (s < 0) return 0;
            if (s < len1) return 1;
            if (s < len1 + len2) return 2;
            if (s < len1 + len2 + len3) return 3;
            return 4;
        }

        public static int StormPhase(ArrayView<int> ML, int b, ref MapSt m)
            => ML[b + MLI.Storm] == 0 ? 0 : StormPhaseOf(StormTime(ML, b, ref m));

        public static bool Collapsing(ArrayView<int> ML, int b, ref MapSt m)
            => ML[b + MLI.Storm] != 0 && m.instability >= InstabilityPhase1At(ML[b + MLI.Floor]);

        public static bool InStorm(ArrayView<int> ML, int b, int i, int s)
        {
            if (ML[b + MLI.Storm] == 0 || i < 0 || i >= ML[b + MLI.NodeCount] || i == ML[b + MLI.Goal] || s < 0) return false;
            const int len1 = FreeMapParams.InstabilityPhase2At - FreeMapParams.InstabilityPhase1At;
            const int len2 = FreeMapParams.InstabilityPhase3At - FreeMapParams.InstabilityPhase2At;
            const int len3 = FreeMapParams.InstabilityPhase4At - FreeMapParams.InstabilityPhase3At;
            if (s >= len1 + len2 + len3) return true;

            double r0 = ReadF64(ML, b + MLI.FullRadLo);
            double c0x = FreeMapParams.Width / 2.0, c0y = FreeMapParams.Height / 2.0;
            double r1 = r0 * FreeMapParams.StormPhase1EndRadius;
            double r2 = r0 * FreeMapParams.StormPhase2EndRadius;
            int goal = ML[b + MLI.Goal];
            double bx = ReadF32(ML, b + MLI.O_PosX + goal), by = ReadF32(ML, b + MLI.O_PosY + goal);
            double c2x = bx + ReadF64(ML, b + MLI.StormOffXLo);
            double c2y = by + ReadF64(ML, b + MLI.StormOffYLo);
            double cx, cy, r;
            if (s <= 0) { cx = c0x; cy = c0y; r = r0; }
            else if (s < len1)
            {
                double u = (double)s / len1;
                cx = c0x; cy = c0y; r = r0 + (r1 - r0) * u;
            }
            else if (s < len1 + len2)
            {
                double u = (double)(s - len1) / len2;
                cx = c0x + (c2x - c0x) * u;
                cy = c0y + (c2y - c0y) * u;
                r = r1 + (r2 - r1) * u;
            }
            else
            {
                double u = (double)(s - (len1 + len2)) / len3;
                cx = c2x + (bx - c2x) * u;
                cy = c2y + (by - c2y) * u;
                r = r2 + (ReadF64(ML, b + MLI.FinalRadLo) - r2) * u;
            }
            double dx = (double)ReadF32(ML, b + MLI.O_PosX + i) - cx;
            double dy = (double)ReadF32(ML, b + MLI.O_PosY + i) - cy;
            return Math.Sqrt(dx * dx + dy * dy) > r;
        }

        public static bool InStormNow(ArrayView<int> ML, int b, ref MapSt m, int i)
            => InStorm(ML, b, i, StormTime(ML, b, ref m));

        public static bool WeatherAt(ArrayView<int> ML, int b, ref MapSt m, int i, int wk)
            => ML[b + MLI.Weather] == wk && ML[b + MLI.Storm] != 0 && InStormNow(ML, b, ref m, i);

        public static int StormHpFor(ArrayView<int> ML, int b, ref MapSt m, int j)
        {
            if (!InStormNow(ML, b, ref m, j)) return 0;
            int baseHp = ML[b + MLI.Floor] == 1 ? FreeMapParams.StormHpDepth1 : FreeMapParams.StormHp;
            if (ML[b + MLI.Weather] != (int)WeatherKind.Hail) return baseHp;
            int cut = (m.perksMask & 4) != 0 ? 1 : 0;
            int h = baseHp + FreeMapParams.StormHailHp - cut;
            return h > 0 ? h : 0;
        }

        // ── BFS (50 点固定・安全版) ──
        public static void HopsFrom(ArrayView<int> ML, int b, int from, ref Bytes56 dist)
        {
            Bytes56.Fill255(ref dist);
            int n = ML[b + MLI.NodeCount];
            if (from < 0 || from >= n) return;
            Bytes56 q = default;
            int head = 0, tail = 0;
            Bytes56.Set(ref dist, from, 0);
            Bytes56.Set(ref q, tail++, from);
            while (head < tail)
            {
                int u = Bytes56.Get(ref q, head++);
                int nd = Bytes56.Get(ref dist, u) + 1;
                int deg = Deg(ML, b, u);
                for (int k = 0; k < deg; k++)
                {
                    int v = Adj(ML, b, u, k);
                    if (Bytes56.Get(ref dist, v) == 255) { Bytes56.Set(ref dist, v, nd); Bytes56.Set(ref q, tail++, v); }
                }
            }
        }

        public static void TerritoryHopsFrom(ArrayView<int> ML, int b, int from, ref Bytes56 dist)
        {
            Bytes56.Fill255(ref dist);
            ulong tm = TerrMask(ML, b);
            int n = ML[b + MLI.NodeCount];
            if (from < 0 || from >= n || !Bit(tm, from)) return;
            Bytes56 q = default;
            int head = 0, tail = 0;
            Bytes56.Set(ref dist, from, 0);
            Bytes56.Set(ref q, tail++, from);
            while (head < tail)
            {
                int u = Bytes56.Get(ref q, head++);
                int nd = Bytes56.Get(ref dist, u) + 1;
                int deg = Deg(ML, b, u);
                for (int k = 0; k < deg; k++)
                {
                    int v = Adj(ML, b, u, k);
                    if (Bit(tm, v) && Bytes56.Get(ref dist, v) == 255) { Bytes56.Set(ref dist, v, nd); Bytes56.Set(ref q, tail++, v); }
                }
            }
        }

        public static int StepToward(ArrayView<int> ML, int b, int from, int to)
        {
            if (from == to) return from;
            Bytes56 d = default;
            HopsFrom(ML, b, to, ref d);
            int df = Bytes56.Get(ref d, from);
            if (df == 255) return from;
            int best = from, bd = df;
            int deg = Deg(ML, b, from);
            for (int k = 0; k < deg; k++)
            {
                int v = Adj(ML, b, from, k);
                int dv = Bytes56.Get(ref d, v);
                if (dv < bd) { bd = dv; best = v; }
            }
            return best;
        }

        public static int FoeStepToward(ArrayView<int> ML, int b, int from, int to)
        {
            ulong tm = TerrMask(ML, b);
            if (!Bit(tm, from)) return StepToward(ML, b, from, to);
            if (from == to) return from;
            Bytes56 d = default;
            if (Bit(tm, to))
            {
                TerritoryHopsFrom(ML, b, to, ref d);
                int df = Bytes56.Get(ref d, from);
                if (df != 255)
                {
                    int best = from, bd = df;
                    int deg = Deg(ML, b, from);
                    for (int k = 0; k < deg; k++)
                    {
                        int v = Adj(ML, b, from, k);
                        if (Bit(tm, v)) { int dv = Bytes56.Get(ref d, v); if (dv < bd) { bd = dv; best = v; } }
                    }
                    return best;
                }
            }
            HopsFrom(ML, b, to, ref d);
            int best2 = from, bd2 = Bytes56.Get(ref d, from);
            int deg2 = Deg(ML, b, from);
            for (int k = 0; k < deg2; k++)
            {
                int v = Adj(ML, b, from, k);
                if (Bit(tm, v)) { int dv = Bytes56.Get(ref d, v); if (dv < bd2) { bd2 = dv; best2 = v; } }
            }
            return best2;
        }

        public static bool HasRoad(ArrayView<int> ML, int b, int u, int v)
        {
            int n = ML[b + MLI.NodeCount];
            if (u < 0 || u >= n || v < 0 || v >= n) return false;
            int deg = Deg(ML, b, u);
            for (int k = 0; k < deg; k++) if (Adj(ML, b, u, k) == v) return true;
            return false;
        }

        // ── 初期化 ──
        public static void Init(ArrayView<int> ML, int layoutIdx, ref MapSt m, int perksMask)
        {
            int b = layoutIdx * MLI.Stride;
            m = default;
            m.layoutIdx = layoutIdx;
            m.floor = ML[b + MLI.Floor];
            m.nodeCount = ML[b + MLI.NodeCount];
            int st = ML[b + MLI.Start], gl = ML[b + MLI.Goal];
            m.me = st;
            m.prevNode = st;
            m.lastArrived = -1;
            m.knownMask = SetBit(0UL, st);
            if (ML[b + MLI.Storm] == 0) m.knownMask = SetBit(m.knownMask, gl);
            m.doneMask = SetBit(0UL, st);
            int stType = NodeType(ML, b, st);
            if (stType == (int)TileType.Outpost || stType == (int)TileType.SupplyDepot || stType == (int)TileType.Shop)
                m.relaysMask = SetBit(m.relaysMask, st);

            m.instability = ML[b + MLI.Storm] != 0 ? InstabilityStart(m.floor) : 0;
            m.hasFoe = ML[b + MLI.HasFoe];
            m.foeAlive = m.hasFoe;
            m.foeNode = ML[b + MLI.Home];
            m.foeMode = 0;
            m.lastSeen = -1;
            m.sinceSummon = 99;
            m.alertLure = -1;
            m.pendingArrival = -1;
            m.beacon = -1;
            if (m.hasFoe != 0 && ProfHound(ML[b + MLI.FoeProfileId]))
            {
                m.famCount = 1;
                m.famPos = SetByte8(0UL, 0, m.foeNode);
                m.famTgt = SetByte8(0UL, 0, 255); // -1
                m.famHoundMask = 1;
            }

            m.perksMask = perksMask;
            if ((perksMask & 16) != 0) { m.beaconLeft = 1; m.beaconGranted = 1; }
            if ((perksMask & 32) != 0)
            {
                double sx = ReadF32(ML, b + MLI.O_PosX + st), sy = ReadF32(ML, b + MLI.O_PosY + st);
                for (int i = 0; i < m.nodeCount; i++)
                {
                    double dx = (double)ReadF32(ML, b + MLI.O_PosX + i) - sx;
                    double dy = (double)ReadF32(ML, b + MLI.O_PosY + i) - sy;
                    if (dx * dx + dy * dy <= 25.0) m.knownMask = SetBit(m.knownMask, i);
                }
            }
            Reveal(ML, b, ref m, m.me, VisionOf(perksMask), false);
            m.rev0 = ReadU64(ML, b + MLI.InitRevLo) | m.knownMask;
        }

        public static void Reveal(ArrayView<int> ML, int b, ref MapSt m, int center, int range, bool scouting)
        {
            Bytes56 d = default;
            HopsFrom(ML, b, center, ref d);
            for (int i = 0; i < m.nodeCount; i++)
            {
                if (Bytes56.Get(ref d, i) <= range)
                {
                    m.knownMask = SetBit(m.knownMask, i);
                    if (scouting) m.scoutedMask = SetBit(m.scoutedMask, i);
                }
            }
        }

        public static void RevealView(ArrayView<int> ML, int b, ref MapSt m)
        {
            Reveal(ML, b, ref m, m.me, VisionOf(m.perksMask), false);
            if (m.beacon >= 0) Reveal(ML, b, ref m, m.beacon, BeaconRangeOf(m.perksMask), true);
            if (ML[b + MLI.Storm] != 0 && StormPhase(ML, b, ref m) >= 3) m.knownMask = SetBit(m.knownMask, ML[b + MLI.Goal]);
        }

        public static int AddInstability(ArrayView<int> ML, int b, ref MapSt m, int addPts)
        {
            if (ML[b + MLI.Storm] == 0 || m.dead != 0 || addPts == 0) return 0;
            int before = m.instability;
            int phBefore = StormPhase(ML, b, ref m);
            int next = before + addPts;
            if (next < 0) next = 0;
            m.instability = next;
            if (next == before) return 0;
            RevealView(ML, b, ref m);
            int ev = StormPhase(ML, b, ref m) != phBefore ? (int)FreeMapEvent.StormAdvanced : 0;
            if (ev != 0) m.rev0 |= m.knownMask;
            return ev;
        }

        public static bool IsGoalward(ArrayView<int> ML, int b, ref MapSt m, int j)
        {
            Bytes56 g = default;
            HopsFrom(ML, b, ML[b + MLI.Goal], ref g);
            int gj = Bytes56.Get(ref g, j), gm = Bytes56.Get(ref g, m.me);
            return gj != 255 && gj < gm;
        }

        public static int SupplyFor(ArrayView<int> ML, int b, ref MapSt m, int j)
        {
            if (m.freeMovesLeft > 0) return 0;
            int c = FreeMapParams.MoveSupply;
            if (ML[b + MLI.Storm] != 0 && (m.perksMask & 2) == 0 && WeatherAt(ML, b, ref m, j, (int)WeatherKind.Sand))
                c += FreeMapParams.StormSandSupply;
            if ((m.perksMask & 1) != 0 && c > 0 && (m.goalwardSteps & 1) == 1 && IsGoalward(ML, b, ref m, j))
                c -= 1;
            return c;
        }

        public static int TurnsFor(ArrayView<int> ML, int b, ref MapSt m, int j)
        {
            if (m.freeMovesLeft > 0) return 0;
            if (ML[b + MLI.Storm] != 0) return WeatherAt(ML, b, ref m, j, (int)WeatherKind.Snow) ? FreeMapParams.StormSnowTurns : 1;
            return 1;
        }

        static bool PayWallet(ref RunSt rs, int cost, ArrayView<int> RT)
        {
            int pay = cost < rs.provision ? cost : (rs.provision > 0 ? rs.provision : 0);
            if (pay > 0) RunFlow.ReduceProvision(ref rs, pay, RT);
            int short_ = cost - pay;
            if (short_ <= 0) return false;
            rs.php -= short_ * FreeMapParams.HpPerSupply;
            if (rs.php <= 0) { rs.php = 0; return !RunFlow.TryGravestoneSurvive(ref rs, RT); }
            return false;
        }

        static bool PayHp(ref RunSt rs, int amount, ArrayView<int> RT)
        {
            if (amount <= 0) return false;
            rs.php -= amount;
            if (rs.php <= 0) { rs.php = 0; return !RunFlow.TryGravestoneSurvive(ref rs, RT); }
            return false;
        }

        // ── 移動 MoveTo ──
        public static int MoveTo(ArrayView<int> ML, int b, ref RunSt rs, int j, ArrayView<int> RT)
        {
            if (rs.map.dead != 0 || rs.map.contact != 0 || !HasRoad(ML, b, rs.map.me, j)) { rs.map.lastEvent = 0; return 0; }
            bool free = rs.map.freeMovesLeft > 0;
            int cost = SupplyFor(ML, b, ref rs.map, j);
            int turns = TurnsFor(ML, b, ref rs.map, j);
            int hail = ML[b + MLI.Storm] != 0 ? StormHpFor(ML, b, ref rs.map, j) : 0;
            int walk = (ML[b + MLI.Storm] != 0 && rs.map.freeMovesLeft <= 0) ? turns : 0;

            if (!free && (rs.map.perksMask & 1) != 0 && IsGoalward(ML, b, ref rs.map, j))
                rs.map.goalwardSteps++;

            int ev = 0;
            if (PayWallet(ref rs, cost, RT)) ev |= (int)FreeMapEvent.Died;
            if (hail > 0 && PayHp(ref rs, hail, RT)) ev |= (int)FreeMapEvent.Died;
            rs.map.prevNode = rs.map.me;
            rs.map.me = j;
            rs.map.knownMask = SetBit(rs.map.knownMask, j);
            rs.map.lastArrived = j;
            ev |= (int)FreeMapEvent.Arrived;
            if ((ev & (int)FreeMapEvent.Died) != 0) { rs.map.dead = 1; rs.map.lastEvent = ev; return ev; }
            if (walk > 0) ev |= AddInstability(ML, b, ref rs.map, walk);
            if (free)
            {
                rs.map.freeMovesLeft--;
                ev |= ContactWithoutTurn(ref rs.map, j);
                RevealView(ML, b, ref rs.map);
            }
            else ev |= PassTurns(ML, b, ref rs.map, turns, ref rs.runOver);
            if ((ev & ((int)FreeMapEvent.Caught | (int)FreeMapEvent.FamiliarContact)) != 0)
                rs.map.pendingArrival = j;
            rs.map.lastEvent = ev;
            return ev;
        }

        static int ContactWithoutTurn(ref MapSt m, int j)
        {
            int ev = 0;
            if (m.foeAlive != 0 && m.foeNode == j)
            {
                if (m.foeMode != 2) { ev |= (int)FreeMapEvent.Detected; m.chaseTurns = 0; }
                m.foeMode = 2; m.lastSeen = j; m.lose = 0; m.alertLure = -1;
                m.contact = 1;
                return ev | (int)FreeMapEvent.Caught;
            }
            for (int i = 0; i < m.famCount; i++)
                if (GetByte8(m.famPos, i) == j) { m.contact = 2; ev |= (int)FreeMapEvent.FamiliarContact; break; }
            return ev;
        }

        public static int Wait(ArrayView<int> ML, int b, ref RunSt rs, ArrayView<int> RT)
        {
            if (rs.map.dead != 0 || rs.map.contact != 0) { rs.map.lastEvent = 0; return 0; }
            int walk = ML[b + MLI.Storm] != 0 ? 1 : 0;
            int waitHp = InStormNow(ML, b, ref rs.map, rs.map.me) ? (ML[b + MLI.Floor] == 1 ? FreeMapParams.StormHpDepth1 : FreeMapParams.StormHp) : 0;
            if (waitHp > 0 && PayHp(ref rs, waitHp, RT)) { rs.map.dead = 1; rs.map.lastEvent = (int)FreeMapEvent.Died; return (int)FreeMapEvent.Died; }
            int ev = walk > 0 ? AddInstability(ML, b, ref rs.map, walk) : 0;
            ev |= PassTurns(ML, b, ref rs.map, 1, ref rs.runOver);
            rs.map.lastEvent = ev;
            return ev;
        }

        public static int Survey(ArrayView<int> ML, int b, ref RunSt rs, ArrayView<int> RT)
        {
            if (rs.map.dead != 0 || rs.map.contact != 0) { rs.map.lastEvent = 0; return 0; }
            int walk = ML[b + MLI.Storm] != 0 ? 1 : 0;
            int waitHp = InStormNow(ML, b, ref rs.map, rs.map.me) ? (ML[b + MLI.Floor] == 1 ? FreeMapParams.StormHpDepth1 : FreeMapParams.StormHp) : 0;
            if (waitHp > 0 && PayHp(ref rs, waitHp, RT)) { rs.map.dead = 1; rs.map.lastEvent = (int)FreeMapEvent.Died; return (int)FreeMapEvent.Died; }
            int ev = walk > 0 ? AddInstability(ML, b, ref rs.map, walk) : 0;
            Reveal(ML, b, ref rs.map, rs.map.me, FreeMapParams.SurveyRange, true);
            ev |= PassTurns(ML, b, ref rs.map, 1, ref rs.runOver);
            rs.map.lastEvent = ev;
            return ev;
        }

        public static int PlaceLure(ArrayView<int> ML, int b, ref RunSt rs)
        {
            if (rs.map.dead != 0 || rs.map.contact != 0) return 0;
            ulong nn = 0, nt = 0; int w = 0;
            for (int i = 0; i < rs.map.lureCount; i++)
            {
                int nd = GetByte8(rs.map.lureNode, i);
                if (nd == rs.map.me) continue;
                nn = SetByte8(nn, w, nd);
                nt = SetByte8(nt, w, GetByte8(rs.map.lureTurn, i));
                w++;
            }
            rs.map.lureNode = nn; rs.map.lureTurn = nt; rs.map.lureCount = w;
            if (rs.map.lureCount >= MapSt.MaxLure) { rs.runOver = 7; return 0; }
            rs.map.lureNode = SetByte8(rs.map.lureNode, rs.map.lureCount, rs.map.me);
            rs.map.lureTurn = SetByte8(rs.map.lureTurn, rs.map.lureCount, FreeMapParams.LureLife);
            rs.map.lureCount++;
            if (rs.map.foeAlive != 0 && rs.map.foeMode != 2)
            {
                Bytes56 d = default;
                HopsFrom(ML, b, rs.map.foeNode, ref d);
                if (Bytes56.Get(ref d, rs.map.me) <= FreeMapParams.LureNotice)
                {
                    rs.map.alertLure = rs.map.me;
                    rs.map.lastEvent = (int)FreeMapEvent.FoeAlerted;
                    return (int)FreeMapEvent.FoeAlerted;
                }
            }
            rs.map.lastEvent = 0;
            return 0;
        }

        public static void ResolveBodyFled(ArrayView<int> ML, int b, ref MapSt m)
        {
            m.contact = 0;
            m.pendingArrival = -1;
            if (m.me != m.prevNode && HasRoad(ML, b, m.me, m.prevNode)) m.me = m.prevNode;
            if (m.foeFreezeTurns < FreeMapParams.FleeFreezeTurns) m.foeFreezeTurns = FreeMapParams.FleeFreezeTurns;
            RevealView(ML, b, ref m);
        }

        public static void ResolveFamiliarFight(ArrayView<int> ML, int b, ref MapSt m, bool fled)
        {
            m.contact = 0;
            ulong np = 0, nt = 0; int nh = 0, w = 0;
            for (int i = 0; i < m.famCount; i++)
            {
                int pos = GetByte8(m.famPos, i), tgt = GetByte8(m.famTgt, i);
                bool hound = (m.famHoundMask & (1 << i)) != 0;
                if (pos == m.me)
                {
                    if (hound)
                    {
                        np = SetByte8(np, w, m.foeNode);
                        nt = SetByte8(nt, w, 255);
                        nh |= 1 << w;
                        w++;
                    }
                    continue;
                }
                np = SetByte8(np, w, pos);
                nt = SetByte8(nt, w, tgt);
                if (hound) nh |= 1 << w;
                w++;
            }
            m.famPos = np; m.famTgt = nt; m.famHoundMask = nh; m.famCount = w;
            if (fled)
            {
                m.pendingArrival = -1;
                if (m.me != m.prevNode && HasRoad(ML, b, m.me, m.prevNode)) m.me = m.prevNode;
                RevealView(ML, b, ref m);
            }
        }

        public static int PassTurnsExternal(ArrayView<int> ML, int b, ref RunSt rs, int n, ArrayView<int> RT)
            => PassTurnsExternalEx(ML, b, ref rs, n, FreeMapParams.InstabilityWalk * n, RT);   // [F-tile] FreeMapSim.PassTurnsExternal (休憩の多めに休む: 嵐待機HP → 歩行不安定化 → ターン)

        public static int PassTurnsExternalEx(ArrayView<int> ML, int b, ref RunSt rs, int n, int instAdd, ArrayView<int> RT)
        {
            if (rs.map.dead != 0 || rs.map.contact != 0 || n <= 0) return 0;
            int ev = 0;
            if (ML[b + MLI.Storm] != 0 && InStormNow(ML, b, ref rs.map, rs.map.me))
            {
                int baseHp = ML[b + MLI.Floor] == 1 ? FreeMapParams.StormHpDepth1 : FreeMapParams.StormHp;
                int waitHp = baseHp * n;
                if (PayHp(ref rs, waitHp, RT)) { rs.map.dead = 1; return (int)FreeMapEvent.Died; }
            }
            if (instAdd != 0 && ML[b + MLI.Storm] != 0)
                ev |= AddInstability(ML, b, ref rs.map, instAdd);
            return ev | PassTurns(ML, b, ref rs.map, n, ref rs.runOver);
        }

        static int PassTurns(ArrayView<int> ML, int b, ref MapSt m, int n, ref int runOver)
        {
            int ev = 0;
            for (int k = 0; k < n; k++)
            {
                m.turn++;
                ev |= (int)FreeMapEvent.TurnPassed;
                ev |= FoeTurn(ML, b, ref m, ref runOver);
                TickLures(ref m);
                if (m.contact != 0) break;
            }
            RevealView(ML, b, ref m);
            return ev;
        }

        static void TickLures(ref MapSt m)
        {
            ulong nn = 0, nt = 0; int w = 0;
            for (int i = 0; i < m.lureCount; i++)
            {
                int t = GetByte8(m.lureTurn, i) - 1;
                if (t <= 0) continue;
                nn = SetByte8(nn, w, GetByte8(m.lureNode, i));
                nt = SetByte8(nt, w, t);
                w++;
            }
            m.lureNode = nn; m.lureTurn = nt; m.lureCount = w;
        }

        static bool HasLureAt(ref MapSt m, int node)
        {
            for (int i = 0; i < m.lureCount; i++) if (GetByte8(m.lureNode, i) == node) return true;
            return false;
        }

        static bool Look(ArrayView<int> ML, int b, ref MapSt m, ref int ev)
        {
            if (m.foeAlive == 0 || m.chaseRest > 0 || !Bit(TerrMask(ML, b), m.me)) return false;
            Bytes56 d = default;
            HopsFrom(ML, b, m.me, ref d);
            if (Bytes56.Get(ref d, m.foeNode) > FreeMapParams.DetectRange) return false;
            if (m.foeMode != 2) { ev |= (int)FreeMapEvent.Detected; m.chaseTurns = 0; }
            m.foeMode = 2; m.lastSeen = m.me; m.lose = 0; m.alertLure = -1;
            return true;
        }

        static int NearestLureFromFoe(ArrayView<int> ML, int b, ref MapSt m)
        {
            if (m.lureCount == 0) return -1;
            Bytes56 d = default;
            HopsFrom(ML, b, m.foeNode, ref d);
            int best = -1, bd = 255;
            for (int i = 0; i < m.lureCount; i++)
            {
                int ln = GetByte8(m.lureNode, i);
                int nd = Bytes56.Get(ref d, ln);
                if (nd <= FreeMapParams.LureNotice && nd < bd) { bd = nd; best = ln; }
            }
            return best;
        }

        static bool StepOnLure(ref MapSt m)
        {
            for (int i = 0; i < m.lureCount; i++)
            {
                if (GetByte8(m.lureNode, i) != m.foeNode) continue;
                ulong nn = 0, nt = 0; int w = 0;
                for (int k = 0; k < m.lureCount; k++)
                {
                    if (k == i) continue;
                    nn = SetByte8(nn, w, GetByte8(m.lureNode, k));
                    nt = SetByte8(nt, w, GetByte8(m.lureTurn, k));
                    w++;
                }
                m.lureNode = nn; m.lureTurn = nt; m.lureCount = w;
                m.foeFreezeTurns = FreeMapParams.LureHoldTurns;
                m.alertLure = -1;
                return true;
            }
            return false;
        }

        static int ComputeFoeStep(ArrayView<int> ML, int b, ref MapSt m)
        {
            if (m.foeMode == 2)
                return m.lastSeen >= 0 ? FoeStepToward(ML, b, m.foeNode, m.lastSeen) : m.foeNode;
            if (m.alertLure >= 0 && m.foeNode != m.alertLure && HasLureAt(ref m, m.alertLure))
                return FoeStepToward(ML, b, m.foeNode, m.alertLure);
            int wpN = ML[b + MLI.WpCount];
            int t = wpN > 0 ? Waypoint(ML, b, m.patrol % wpN) : ML[b + MLI.Home];
            if (m.foeNode == t)
            {
                m.patrol++;
                t = wpN > 0 ? Waypoint(ML, b, m.patrol % wpN) : ML[b + MLI.Home];
            }
            int step = FoeStepToward(ML, b, m.foeNode, t);
            if (step == m.foeNode && m.foeNode != t && wpN > 0)
            {
                for (int k = 1; k < wpN; k++)
                {
                    m.patrol++;
                    t = Waypoint(ML, b, m.patrol % wpN);
                    if (t == m.foeNode) continue;
                    step = FoeStepToward(ML, b, m.foeNode, t);
                    if (step != m.foeNode) break;
                }
            }
            return step;
        }

        static bool FamiliarSeesMe(ArrayView<int> ML, int b, ref MapSt m, int pos)
        {
            if (!Bit(TerrMask(ML, b), m.me)) return false;
            Bytes56 d = default;
            HopsFrom(ML, b, pos, ref d);
            return Bytes56.Get(ref d, m.me) <= FamSeeOf(m.perksMask);
        }

        static int FoeTurn(ArrayView<int> ML, int b, ref MapSt m, ref int runOver)
        {
            int ev = 0;
            int prof = ML[b + MLI.FoeProfileId];
            if (m.foeAlive != 0)
            {
                if (m.chaseRest > 0) m.chaseRest--;
                bool seen = Look(ML, b, ref m, ref ev);
                if (!seen && m.foeMode == 2 && (!Bit(TerrMask(ML, b), m.me) || ++m.lose > FreeMapParams.QuietLose))
                {
                    m.foeMode = 0; m.lose = 0; ev |= (int)FreeMapEvent.FoeLost;
                }
                if (m.foeMode == 2 && ++m.chaseTurns > FreeMapParams.ChaseGiveUp)
                {
                    m.foeMode = 0; m.chaseTurns = 0; m.chaseRest = FreeMapParams.ChaseRest;
                    ev |= (int)FreeMapEvent.FoeLost;
                }
                if (m.foeMode != 2)
                {
                    if (m.alertLure >= 0 && !HasLureAt(ref m, m.alertLure)) m.alertLure = -1;
                    int lure = NearestLureFromFoe(ML, b, ref m);
                    if (lure >= 0) { if (m.alertLure != lure) ev |= (int)FreeMapEvent.FoeAlerted; m.alertLure = lure; }
                }
                if (m.foeFreezeTurns > 0) m.foeFreezeTurns--;
                else
                {
                    int steps = FoeSteps(prof);
                    for (int k = 0; k < steps; k++)
                    {
                        m.foeNode = ComputeFoeStep(ML, b, ref m);
                        if (StepOnLure(ref m)) { ev |= (int)FreeMapEvent.LureTriggered; break; }
                        if (m.foeNode == m.me) break;
                    }
                }
                if (m.foeAlive != 0 && m.foeNode == m.me) { m.contact = 1; ev |= (int)FreeMapEvent.Caught; }
                else Look(ML, b, ref m, ref ev);

                if (ProfSummons(prof) && m.foeMode == 2 && ++m.sinceSummon >= FreeMapParams.SummonEvery)
                {
                    m.sinceSummon = 0;
                    if (m.famCount >= MapSt.MaxFam) { runOver = 6; }
                    else
                    {
                        m.famPos = SetByte8(m.famPos, m.famCount, m.foeNode);
                        m.famTgt = SetByte8(m.famTgt, m.famCount, m.lastSeen < 0 ? 255 : m.lastSeen);
                        m.famCount++;
                        ev |= (int)FreeMapEvent.FamiliarLaunched;
                    }
                }
            }
            ev |= FamiliarsTurn(ML, b, ref m, prof);
            return ev;
        }

        static int FamiliarsTurn(ArrayView<int> ML, int b, ref MapSt m, int prof)
        {
            int ev = 0;
            if (m.famCount == 0) return 0;
            int fSteps = FamSteps(prof);
            bool vanished = false;
            for (int i = 0; i < m.famCount; i++)
            {
                int pos = GetByte8(m.famPos, i);
                int tgtRaw = GetByte8(m.famTgt, i);
                int tgt = tgtRaw == 255 ? -1 : tgtRaw == 254 ? -2 : tgtRaw;
                bool hound = (m.famHoundMask & (1 << i)) != 0;
                if (hound) tgt = m.foeMode == 2 ? m.lastSeen : m.foeNode;
                for (int k = 0; k < fSteps; k++)
                {
                    if (FamiliarSeesMe(ML, b, ref m, pos)) tgt = m.me;
                    if (tgt < 0) break;
                    int np = FoeStepToward(ML, b, pos, tgt);
                    if (np == pos && pos != tgt && !hound) { tgt = pos; break; }
                    pos = np;
                    if (pos == m.me) break;
                }
                if (!hound && pos == tgt && pos != m.me && !FamiliarSeesMe(ML, b, ref m, pos))
                {
                    tgt = -2;
                    vanished = true;
                }
                m.famPos = SetByte8(m.famPos, i, pos);
                m.famTgt = SetByte8(m.famTgt, i, tgt == -1 ? 255 : tgt == -2 ? 254 : tgt);
            }
            if (vanished)
            {
                ulong np = 0, nt = 0; int nh = 0, w = 0;
                for (int i = 0; i < m.famCount; i++)
                {
                    int tgtRaw = GetByte8(m.famTgt, i);
                    if (tgtRaw == 254) continue;
                    np = SetByte8(np, w, GetByte8(m.famPos, i));
                    nt = SetByte8(nt, w, tgtRaw);
                    if ((m.famHoundMask & (1 << i)) != 0) nh |= 1 << w;
                    w++;
                }
                m.famPos = np; m.famTgt = nt; m.famHoundMask = nh; m.famCount = w;
                ev |= (int)FreeMapEvent.FamiliarVanished;
            }
            for (int i = 0; i < m.famCount; i++)
                if (GetByte8(m.famPos, i) == m.me && m.contact == 0) { m.contact = 2; ev |= (int)FreeMapEvent.FamiliarContact; break; }
            return ev;
        }
    }
}
