// 段取り 5 (流れ E): Super の航行の BOT 1 歩 (AutoRunner.FreeMap.cs の DoNavigateFree) の GPU 版。
// 戦闘・店・イベントなどは即時のダミー (NavDummy): 本物の側は GameManager.NavOnly で点の起動を省き、 同じダミーを検証の側で当てる。
// 今の BOT の判断は変えない。 〈補給線〉は常に使えない (MetaBuffApplicator.IsSupplyLineUnlocked = false)・縄張りの宝は取りに行かない (territoryTreasureHpMargin = 9)・測量の先出し (freeNavScout) は切れている。
using System;
using System.Runtime.CompilerServices;
using ILGPU;
using MapSystem;
using MapSystem.FreeMove;

namespace GpuSim
{
    public static class NavBot
    {
        public const int TR = 24;   // 1 歩の記録の int の数
        public const int MaxActions = 120;
        const int Inf = int.MaxValue;
        const int Chase = 2;

        static int Hd(ArrayView<byte> WB, int wb, int a, int c) => Nav.Hd(WB, wb, a, c);

        static bool Revealed(ref RunSt rs, int i) => FreeMapGpu.Bit(rs.map.knownMask | rs.map.rev0, i);
        static bool InTerr(ArrayView<int> ML, int b, int i) => FreeMapGpu.Bit(FreeMapGpu.TerrMask(ML, b), i);

        public static void Begin(ref NavSt ns)
        {
            ns.actions = 0; ns.sinceProgress = 0; ns.detourTarget = -1; ns.foeSeenAt = -1; ns.foeSeenStill = 0; ns.foeSeenTurn = -1; ns.foeSeenMove = 0;
            ns.prevNode = -1; ns.lastTarget = -1; ns.stallLockTarget = -1;
            ns.trail0 = -1; ns.trail1 = -1; ns.trail2 = -1; ns.trail3 = -1; ns.trailCnt = 0;
            ns.visited = 0; ns.surveyAt = 0; ns.act = 0; ns.done = 0; ns.doneReason = 0;
        }

        // ── 追跡者が見えているか (FreeMapSim.FoeVisible) ──
        static bool FoeVisible(ArrayView<int> ML, ArrayView<byte> WB, int b, int wb, ref RunSt rs)
        {
            if (rs.map.foeAlive == 0) return false;
            int f = rs.map.foeNode;
            if (Hd(WB, wb, rs.map.me, f) <= FreeMapGpu.VisionOf(rs.map.perksMask)) return true;
            if (FreeMapGpu.Bit(rs.map.scoutedMask, f)) return true;
            if (rs.map.beacon >= 0 && Hd(WB, wb, rs.map.beacon, f) <= FreeMapGpu.BeaconRangeOf(rs.map.perksMask)) return true;
            return false;
        }

        static void ObserveFoe(ArrayView<int> ML, ArrayView<byte> WB, int b, int wb, ref RunSt rs, ref NavSt ns)
        {
            if (rs.map.foeAlive == 0 || !FoeVisible(ML, WB, b, wb, ref rs) || rs.map.foeFreezeTurns > 0) return;
            if (rs.map.turn == ns.foeSeenTurn) return;
            ns.foeSeenTurn = rs.map.turn;
            if (ns.foeSeenAt == rs.map.foeNode)
            {
                if (rs.map.foeMode == Chase || InTerr(ML, b, rs.map.me)) ns.foeSeenStill++;
            }
            else { if (ns.foeSeenAt >= 0) ns.foeSeenMove = 1; ns.foeSeenAt = rs.map.foeNode; ns.foeSeenStill = 0; }
        }

        static bool FoeLooksStatic(ref NavSt ns) => ns.foeSeenMove == 0 && ns.foeSeenStill >= 2;

        // ── 捕まるまでの最短 (FreeMapSim.Eta・有効で turns を返す・無効は int.MaxValue) ──
        static int EtaTurns(ArrayView<int> ML, int b, ref RunSt rs)
        {
            int best = Inf;
            if (rs.map.foeAlive == 0 || rs.map.contact != 0) return best;
            if (!InTerr(ML, b, rs.map.me)) return best;   // Leashed
            Bytes56 d = default;
            FreeMapGpu.TerritoryHopsFrom(ML, b, rs.map.me, ref d);
            int prof = ML[b + MLI.FoeProfileId];
            int foeSteps = FreeMapGpu.FoeSteps(prof), famSteps = FreeMapGpu.FamSteps(prof);
            int dF = Bytes56.Get(ref d, rs.map.foeNode);
            if (rs.map.foeMode == Chase && foeSteps > 0 && dF != 255)
            {
                int t = (dF + foeSteps - 1) / foeSteps;
                if (rs.map.foeFreezeTurns > 0) t += rs.map.foeFreezeTurns;
                if (t < best) best = t;
            }
            for (int i = 0; i < rs.map.famCount; i++)
            {
                int pos = FreeMapGpu.GetByte8(rs.map.famPos, i), tgt = FreeMapGpu.GetByte8(rs.map.famTgt, i);
                int dp = Bytes56.Get(ref d, pos);
                if (famSteps <= 0 || dp == 255) continue;
                bool hound = (rs.map.famHoundMask & (1 << i)) != 0;
                bool chasing = hound ? rs.map.foeMode == Chase : tgt != 255 && tgt != 254;   // target >= 0
                if (!chasing) continue;
                int t = (dp + famSteps - 1) / famSteps;
                if (t < best) best = t;
            }
            return best;
        }

        static bool HasLureAt(ref RunSt rs, int node)
        {
            for (int i = 0; i < rs.map.lureCount; i++) if (FreeMapGpu.GetByte8(rs.map.lureNode, i) == node) return true;
            return false;
        }

        // ── HP で歩ける歩数・嵐の HP ──
        static int HpWalkSteps(ArrayView<int> ML, int b, ref RunSt rs, float hpFrac)
        {
            if (rs.pmax <= 0) return 0;
            float hp = hpFrac >= 0f ? hpFrac * rs.pmax : rs.php;
            float reserve = rs.pmax * (Nav.LayerHasBoss(ML, b, ML[b + MLI.Goal]) ? 0.75f : 0.25f);
            int fl = (int)Math.Floor((double)((hp - reserve) / FreeMapParams.HpPerSupply));
            return fl > 0 ? fl : 0;
        }

        static int HpWalkStepsAfterStorm(ArrayView<int> ML, int b, ref RunSt rs, int stormHp)
        {
            if (stormHp <= 0 || rs.pmax <= 0) return HpWalkSteps(ML, b, ref rs, -1f);
            int left = rs.php - stormHp > 0 ? rs.php - stormHp : 0;
            return HpWalkSteps(ML, b, ref rs, left / (float)rs.pmax);
        }

        static int StormExitHp(ArrayView<int> ML, ArrayView<int> WS, ArrayView<byte> WB, int b, int ws, int wb, ref SvSt sv, int at)
        {
            var e = Nav.ExitEst(ML, WS, WB, b, ws, wb, ref sv, at, sv.points);
            return e.reachable != 0 ? (int)Math.Ceiling(e.hp - 1e-9) : 0;
        }

        static int NavSupply(ref RunSt rs) => rs.provision + rs.map.freeMovesLeft * FreeMapParams.MoveSupply;

        // ── NearestRefuel ──
        static int NearestRefuel(ArrayView<int> ML, ArrayView<int> WS, ArrayView<byte> WB, int b, int ws, int wb, ref RunSt rs, ref NavSt ns, int from, int exclude, bool useGoal, ref SvSt sv, int maxToGoal)
        {
            if (rs.coins < FreeMapParams.ProvisionPrice) return -1;
            int n = ML[b + MLI.NodeCount], goal = ML[b + MLI.Goal];
            int best = -1, bestH = Inf;
            for (int i = 0; i < n; i++)
            {
                if (FreeMapGpu.Bit(ns.act, i) || !Revealed(ref rs, i)) continue;
                if (FreeMapGpu.NodeType(ML, b, i) != (int)TileType.Shop) continue;
                if (i == exclude) continue;
                if (useGoal)
                {
                    int tg = sv.active != 0 ? WS[ws + Nav.W_EXH + i] : Hd(WB, wb, goal, i);
                    if (tg == Inf || tg >= maxToGoal) continue;
                }
                int h = Hd(WB, wb, from, i);
                if (h < bestH) { bestH = h; best = i; }
            }
            return best;
        }

        // ── SustainableAt ──
        static bool SustainableAt(ArrayView<int> ML, ArrayView<int> WS, ArrayView<byte> WB, int b, int ws, int wb, ref RunSt rs, ref NavSt ns, ref SvSt sv, int node, int supply)
        {
            int goal = ML[b + MLI.Goal];
            if (sv.active == 0)
            {
                int hg = Hd(WB, wb, node, goal);
                int stormHp0 = 0;   // 嵐の層でなければ 0 (嵐の層は必ず sv がある)
                if (hg != Inf && supply + HpWalkStepsAfterStorm(ML, b, ref rs, stormHp0) >= hg * FreeMapParams.MoveSupply + 1) return true;
                if (hg != Inf && supply >= hg * FreeMapParams.MoveSupply + 1) return true;
                SvSt none = default;
                int shop0 = NearestRefuel(ML, WS, WB, b, ws, wb, ref rs, ref ns, node, -1, false, ref none, Inf);
                return shop0 >= 0 && Hd(WB, wb, node, shop0) != Inf && supply >= Hd(WB, wb, node, shop0) * FreeMapParams.MoveSupply;
            }
            int eh = WS[ws + Nav.W_EXH + node];
            int stormHp = StormExitHp(ML, WS, WB, b, ws, wb, ref sv, node);
            bool stormSurvivable = stormHp <= 0 || rs.php > stormHp;
            int baseStormHp = Nav.StormHpAt(sv.floor);
            int sandExtra = (sv.sandActive != 0 && eh != Inf && stormHp > 0)
                ? FX.Ceil(FX.Div((float)stormHp, (float)(baseStormHp > 1 ? baseStormHp : 1))) * FreeMapParams.StormSandSupply
                : 0;
            int exitNeed = eh == Inf ? Inf : eh * FreeMapParams.MoveSupply + sandExtra + 1;
            if (stormSurvivable && exitNeed != Inf && supply + HpWalkStepsAfterStorm(ML, b, ref rs, stormHp) >= exitNeed) return true;
            if (stormSurvivable && exitNeed != Inf && supply >= exitNeed) return true;
            int shop = NearestRefuel(ML, WS, WB, b, ws, wb, ref rs, ref ns, node, -1, false, ref sv, Inf);
            int shopH = shop >= 0 ? Hd(WB, wb, node, shop) : Inf;
            int shopNeed = shop >= 0 && shopH != Inf ? Nav.SupplyOnPath(ML, WB, b, wb, ref sv, node, shop, shopH) : Inf;
            return shop >= 0 && shopNeed != Inf && supply >= shopNeed;
        }

        // ── StepToward・StepAvoidingTerritory ──
        [MethodImpl(MethodImplOptions.NoInlining)]
        static int StepAvoidingTerritory(ArrayView<int> ML, ArrayView<int> WS, int b, int ws, int from, int to, out int hops, out int terrSteps)
        {
            hops = Inf; terrSteps = Inf;
            if (from == to) { hops = 0; terrSteps = 0; return from; }
            int n = ML[b + MLI.NodeCount];
            for (int i = 0; i < n; i++) { WS[ws + Nav.W_TC + i] = Inf; WS[ws + Nav.W_TD + i] = 0; }
            WS[ws + Nav.W_TC + to] = InTerr(ML, b, to) ? 1000 : 0;
            while (true)
            {
                int u = -1, cu = Inf;
                for (int i = 0; i < n; i++) if (WS[ws + Nav.W_TD + i] == 0 && WS[ws + Nav.W_TC + i] < cu) { cu = WS[ws + Nav.W_TC + i]; u = i; }
                if (u < 0) break;
                WS[ws + Nav.W_TD + u] = 1;
                if (u == from) continue;
                int deg = FreeMapGpu.Deg(ML, b, u);
                for (int k = 0; k < deg; k++)
                {
                    int v = FreeMapGpu.Adj(ML, b, u, k);
                    if (WS[ws + Nav.W_TD + v] != 0) continue;
                    int c = cu + 1 + (v != from && InTerr(ML, b, v) ? 1000 : 0);
                    if (c < WS[ws + Nav.W_TC + v]) WS[ws + Nav.W_TC + v] = c;
                }
            }
            int best = from, bc = Inf;
            int dg = FreeMapGpu.Deg(ML, b, from);
            for (int k = 0; k < dg; k++)
            {
                int v = FreeMapGpu.Adj(ML, b, from, k);
                int cv = WS[ws + Nav.W_TC + v];
                if (cv < bc) { bc = cv; best = v; }
            }
            if (best == from) return from;
            hops = bc % 1000 + 1; terrSteps = bc / 1000;
            return best;
        }

        static int TerritoryStepsOnShortest(ArrayView<int> ML, ArrayView<byte> WB, int b, int wb, int at, int target)
        {
            int c = 0, cur = at;
            for (int guard = 0; guard < 200 && cur != target; guard++)
            {
                int nx = Nav.NextStep(ML, WB, b, wb, cur, target);
                if (nx == cur) break;
                cur = nx;
                if (InTerr(ML, b, cur)) c++;
            }
            return c;
        }

        static int TerritoryAwareStep(ArrayView<int> ML, ArrayView<int> WS, ArrayView<byte> WB, int b, int ws, int wb, ref RunSt rs, ref NavSt ns, ref SvSt sv, int at, int target, int direct)
        {
            if (rs.map.foeAlive == 0 || target < 0 || target == at) return direct;   // Leashed は常に true
            if (Hd(WB, wb, at, target) == Inf) return direct;
            int step = StepAvoidingTerritory(ML, WS, b, ws, at, target, out int hops, out int terr);
            if (step == at || hops == Inf) return direct;
            if (step == direct || terr >= TerritoryStepsOnShortest(ML, WB, b, wb, at, target)) return direct;
            int extra = hops - Hd(WB, wb, at, target);
            bool afford = extra <= 3 && SustainableAt(ML, WS, WB, b, ws, wb, ref rs, ref ns, ref sv, target, rs.provision - hops * FreeMapParams.MoveSupply);
            return afford ? step : direct;
        }

        static int FirstSafeNeighbor(ArrayView<int> ML, ArrayView<byte> WB, int b, int wb, int at, int target, int avoid, int fallback)
        {
            int best = -1, bd = Inf;
            int deg = FreeMapGpu.Deg(ML, b, at);
            for (int k = 0; k < deg; k++)
            {
                int c = FreeMapGpu.Adj(ML, b, at, k);
                int tc = Hd(WB, wb, target, c);
                if (c == avoid || tc == Inf) continue;
                if (tc < bd || (tc == bd && c < best)) { bd = tc; best = c; }
            }
            return best >= 0 ? best : fallback;
        }

        static double DangerAt(ArrayView<int> ML, ArrayView<byte> WB, int b, int wb, ref RunSt rs, bool foeVis, bool staticFoe, int visFamMask, int node)
        {
            if (!InTerr(ML, b, node)) return 0.0;
            double d = 0.0;
            if (foeVis)
            {
                if (staticFoe)
                {
                    if (node == rs.map.foeNode) d += 12.0;
                }
                else
                {
                    int df = Hd(WB, wb, rs.map.foeNode, node);
                    int step = df == Inf ? 99 : df;
                    if (step <= 2) d += (3 - step) * 4.0;
                }
            }
            if (visFamMask != 0)
            {
                for (int k = 0; k < rs.map.famCount; k++)
                {
                    if ((visFamMask & (1 << k)) == 0) continue;
                    int fp = FreeMapGpu.GetByte8(rs.map.famPos, k);
                    int df = Hd(WB, wb, fp, node);
                    int fs = df == Inf ? 99 : df;
                    if (fs == 0) d += 12.0;
                    else if (fs == 1) d += 5.0;
                }
            }
            if (ML[b + MLI.Storm] != 0 && rs.php <= FreeMapGpu.StormHpFor(ML, b, ref rs.map, node))
                d += 100.0;
            return d;
        }

        static int AvoidFoeStep(ArrayView<int> ML, ArrayView<byte> WB, int b, int wb, ref RunSt rs, ref NavSt ns, int at, int target, int preferred)
        {
            if (rs.map.foeAlive == 0) return preferred;
            int visFamMask = 0;
            int visR = FreeMapGpu.VisionOf(rs.map.perksMask);
            int bcnR = FreeMapGpu.BeaconRangeOf(rs.map.perksMask);
            for (int k = 0; k < rs.map.famCount; k++)
            {
                int fp = FreeMapGpu.GetByte8(rs.map.famPos, k);
                bool sees = Hd(WB, wb, rs.map.me, fp) <= visR
                    || FreeMapGpu.Bit(rs.map.scoutedMask, fp)
                    || (rs.map.beacon >= 0 && Hd(WB, wb, rs.map.beacon, fp) <= bcnR);
                if (sees && InTerr(ML, b, fp)) visFamMask |= 1 << k;
            }
            bool foeVis = FoeVisible(ML, WB, b, wb, ref rs);
            if (!foeVis && visFamMask == 0) return preferred;
            if (!InTerr(ML, b, preferred)) return preferred;   // Leashed
            bool staticFoe = foeVis && FoeLooksStatic(ref ns);
            bool canMove = rs.map.dead == 0 && rs.map.contact == 0;
            if (preferred >= 0 && canMove && FreeMapGpu.HasRoad(ML, b, at, preferred)
                && DangerAt(ML, WB, b, wb, ref rs, foeVis, staticFoe, visFamMask, preferred) <= 0.0)
                return preferred;
            if (staticFoe && visFamMask == 0)
                return preferred != rs.map.foeNode ? preferred : FirstSafeNeighbor(ML, WB, b, wb, at, target, rs.map.foeNode, preferred);
            int best = preferred; double bestScore = double.NegativeInfinity;
            double baseline = Hd(WB, wb, target, at);
            bool chased = rs.map.foeMode == Chase;
            if (!canMove) return best;
            int deg = FreeMapGpu.Deg(ML, b, at);
            for (int k = 0; k < deg; k++)
            {
                int c = FreeMapGpu.Adj(ML, b, at, k);
                int tc = Hd(WB, wb, target, c);
                if (chased && c != preferred && !(tc < baseline)) continue;
                double danger = DangerAt(ML, WB, b, wb, ref rs, foeVis, staticFoe, visFamMask, c);
                double progress = tc == Inf ? -50 : baseline - tc;
                double backPen = (c == ns.prevNode && c != preferred) ? 1.5 : 0.0;
                double score = progress * 2.0 - danger - backPen + (c == preferred ? 0.01 : 0.0);
                if (score > bestScore + 1e-9) { bestScore = score; best = c; }
            }
            return best;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int DetourStep(ArrayView<int> ML, ArrayView<int> WS, ArrayView<byte> WB, int b, int ws, int wb, ref RunSt rs, ref NavSt ns, int at, int target)
        {
            int foe = FoeVisible(ML, WB, b, wb, ref rs) ? rs.map.foeNode : ns.foeSeenAt;
            if (foe < 0) return -1;
            int keep = FoeLooksStatic(ref ns) ? 0 : 2;
            int n = ML[b + MLI.NodeCount];
            for (int i = 0; i < n; i++) WS[ws + Nav.W_DIST + i] = Inf;
            int head = 0, tail = 0;
            WS[ws + Nav.W_DIST + target] = 0; WS[ws + Nav.W_Q + tail++] = target;
            while (head < tail)
            {
                int u = WS[ws + Nav.W_Q + head++];
                int deg = FreeMapGpu.Deg(ML, b, u);
                for (int k = 0; k < deg; k++)
                {
                    int v = FreeMapGpu.Adj(ML, b, u, k);
                    if (WS[ws + Nav.W_DIST + v] != Inf) continue;
                    if (v != at && Blocked(ML, WB, b, wb, foe, keep, target, v)) continue;
                    WS[ws + Nav.W_DIST + v] = WS[ws + Nav.W_DIST + u] + 1; WS[ws + Nav.W_Q + tail++] = v;
                }
            }
            int best = -1, bd = Inf;
            int dg = FreeMapGpu.Deg(ML, b, at);
            for (int k = 0; k < dg; k++)
            {
                int c = FreeMapGpu.Adj(ML, b, at, k);
                int dc = WS[ws + Nav.W_DIST + c];
                if (Blocked(ML, WB, b, wb, foe, keep, target, c) || dc == Inf) continue;
                if (dc < bd || (dc == bd && c < best)) { bd = dc; best = c; }
            }
            return best;
        }

        static bool Blocked(ArrayView<int> ML, ArrayView<byte> WB, int b, int wb, int foe, int keep, int target, int v)
        {
            int dv = Hd(WB, wb, foe, v);
            return v != target && dv != Inf && dv <= keep && InTerr(ML, b, v);
        }

        // =====================================================================
        //  NavOnly の起こったことの処理 (GameManager.HandleFreeMapEvent の NavOnly の枝) とダミーの点の起動
        // =====================================================================
        public static void HandleEvent(ArrayView<int> ML, int b, ref RunSt rs, ref NavSt ns, int ev)
        {
            if ((ev & (int)FreeMapEvent.Died) != 0) { ns.done = 1; ns.doneReason = 2; return; }
            int goal = ML[b + MLI.Goal];
            if ((ev & (int)FreeMapEvent.FamiliarContact) != 0)
            {
                FreeMapGpu.ResolveFamiliarFight(ML, b, ref rs.map, false);
                if ((ev & (int)FreeMapEvent.Arrived) == 0) return;
                if ((ev & (int)FreeMapEvent.Caught) == 0) TakePending(ref rs.map);
            }
            if ((ev & (int)FreeMapEvent.Caught) != 0)
            {
                if ((ev & (int)FreeMapEvent.Arrived) != 0 && rs.map.lastArrived == goal)
                {
                    rs.map.contact = 0; rs.map.foeAlive = 0; rs.map.famCount = 0; rs.map.famPos = 0; rs.map.famTgt = 0; rs.map.famHoundMask = 0;   // ResolveBodyWon
                    TakePending(ref rs.map);
                }
                else { FreeMapGpu.ResolveBodyFled(ML, b, ref rs.map); return; }
            }
            if ((ev & (int)FreeMapEvent.Arrived) != 0)
            {
                int k = rs.map.lastArrived;
                rs.map.doneMask = FreeMapGpu.SetBit(rs.map.doneMask, k);
                int ty = FreeMapGpu.NodeType(ML, b, k);
                if (ty == (int)TileType.Boss || ty == (int)TileType.Gate) { ns.done = 1; ns.doneReason = 1; return; }
                Dummy(ML, b, ref rs, ref ns, k, ty);
            }
        }

        static void TakePending(ref MapSt m)
        {
            int p = m.pendingArrival;
            m.pendingArrival = -1;
        }

        /// <summary>即時のダミーの点の起動 (検証だけの規則・本物の側の NavDummy と同じ)。</summary>
        static void Dummy(ArrayView<int> ML, int b, ref RunSt rs, ref NavSt ns, int k, int ty)
        {
            if (ty == (int)TileType.Outpost) return;
            if (ty == (int)TileType.Shop)
            {
                while (rs.provision < rs.provisionCap && rs.coins >= FreeMapParams.ProvisionPrice) { rs.provision++; rs.coins -= FreeMapParams.ProvisionPrice; }
                return;
            }
            if (FreeMapGpu.Bit(ns.act, k)) return;
            ns.act = FreeMapGpu.SetBit(ns.act, k);
            switch (ty)
            {
                case (int)TileType.Battle:
                    rs.coins += 10; DummyHp(ref rs, -(rs.pmax * 6 / 100 > 1 ? rs.pmax * 6 / 100 : 1)); FreeMapGpu.AddInstability(ML, b, ref rs.map, FreeMapParams.InstabilityWin); break;
                case (int)TileType.EliteBattle:
                    rs.coins += 20; DummyHp(ref rs, -(rs.pmax * 12 / 100 > 1 ? rs.pmax * 12 / 100 : 1)); FreeMapGpu.AddInstability(ML, b, ref rs.map, FreeMapParams.InstabilityKill); break;
                case (int)TileType.Treasure:
                    rs.coins += 5; FreeMapGpu.AddInstability(ML, b, ref rs.map, FreeMapParams.InstabilityTake); break;
                case (int)TileType.Rest: DummyHp(ref rs, rs.pmax * 3 / 10); break;
                case (int)TileType.Trap: DummyHp(ref rs, -2); break;
                case (int)TileType.SupplyDepot: rs.provision = rs.provision + 2 < rs.provisionCap ? rs.provision + 2 : rs.provisionCap; break;
            }
        }

        static void DummyHp(ref RunSt rs, int delta)
        {
            int h = rs.php + delta;
            if (h > rs.pmax) h = rs.pmax;
            if (h < 1) h = 1;
            rs.php = h;
        }

        static void Dbg(int at, int eh, int esh, bool exitOk, int refuel, bool refuelOk, ref RunSt rs, ref SvSt sv, ArrayView<int> WS, int ws)
        {
            Interop.WriteLine("[gpu] at {0} exitHops {1} stormHp {2} exitOk {3} refuel {4} refuelOk {5} supply {6} php {7} coins {8}", at, eh, esh, exitOk ? 1 : 0, refuel, refuelOk ? 1 : 0, NavSupply(ref rs), rs.php, rs.coins);
        }

        // =====================================================================
        //  1 歩 (DoNavigateFree)。 kind: 1 = 1 歩動いた (hop)・2 = 囮罠・3 = 測量・4 = 終わり (行動の上限・動けない)
        // =====================================================================
        public static int Step(ArrayView<int> ML, ArrayView<int> NE, ArrayView<float> NF, ArrayView<int> WS, ArrayView<double> WD, ArrayView<byte> WB, ArrayView<int> RT,
            int b, int e, int ws, int wd, int wb, ref RunSt rs, ref NavSt ns, out int hopOut, out int macroOut, out int sv0, out int sv1, out int sv2, out int lk, out int bm, out int x0, out int c0, out int rh, out int p0, out int p1, out int p2, out int p3)
        {
            hopOut = -1; macroOut = -2; sv0 = -2; sv1 = 0; sv2 = 0; lk = 17; bm = 0; x0 = 0; c0 = 0; rh = 0; p0 = 0; p1 = 0; p2 = 0; p3 = 0;
            for (int i = 0; i < ML[b + MLI.NodeCount]; i++) { var l0 = Nav.LookOf(ML, NE, b, e, ref rs, i); lk = lk * 31 + (int)BitConverter.DoubleToInt64Bits(l0.mean) * 7 + (int)BitConverter.DoubleToInt64Bits(l0.lose) * 3 + (int)BitConverter.DoubleToInt64Bits(l0.sd); }
            int n = ML[b + MLI.NodeCount], start = ML[b + MLI.Start], goal = ML[b + MLI.Goal];
            int at = rs.map.me;
            if (!FreeMapGpu.Bit(ns.visited, at)) { ns.visited = FreeMapGpu.SetBit(ns.visited, at); ns.sinceProgress = 0; } else ns.sinceProgress++;
            ObserveFoe(ML, WB, b, wb, ref rs, ref ns);
            Nav.PushTrail(ref ns, at);
            if (++ns.actions > 2 * MaxActions) { ns.done = 1; ns.doneReason = 3; return 4; }
            bool hasFoeChase = rs.map.foeAlive != 0 && rs.map.foeMode == Chase;

            SvSt sv = default;
            Nav.BuildSv(ML, NE, NF, WS, WB, b, e, ws, wb, ref rs, ref sv);
            if (sv.active != 0) { sv0 = sv.boss; sv1 = sv.nCand; int hsh = 17; for (int i = 0; i < n; i++) hsh = hsh * 31 + WS[ws + Nav.W_EXH + i]; sv2 = hsh; int h2 = 17; for (int t = -1; t <= 36; t++) for (int i = 0; i < n; i++) h2 = h2 * 31 + (Nav.InStormAt(ref sv, WS, ws, i, t + sv.phase1At) ? 1 : 0); rh = h2; }
            if (sv.active != 0)
            {
                Nav.MakeCtx(NE, NF, e, ref ns, ref rs, ns.ord < 0 ? 0 : ns.ord > 5 ? 5 : ns.ord, out Nav.StormCtx pc);
                for (int k = 0; k < 4; k++)
                {
                    int from = (at + k * 7) % n, c = (at * 3 + k * 11 + 1) % n;
                    MacroSim m = default; m.hp = 0.3f + 0.1f * k; m.coins = 50; m.supply = 5; m.cap = 8; m.pts = sv.points + k * 3; m.hpTail = 1; m.trackVar = 1; m.var_ = 0.01f * k;
                    bool crev = Revealed(ref rs, c); int cty = FreeMapGpu.NodeType(ML, b, c);
                    bool ok = Nav.StormWalkG(ML, WS, WB, b, ws, wb, ref sv, ref pc, from, c, crev, cty, ref m, out float loss);
                    p0 = p0 * 31 + (ok ? 1 : 0); p0 = p0 * 31 + (int)Interop.FloatAsInt(loss); p0 = p0 * 31 + (int)Interop.FloatAsInt(m.hp); p0 = p0 * 31 + (int)Interop.FloatAsInt(m.pts); p0 = p0 * 31 + (int)Interop.FloatAsInt(m.stormMul); p0 = p0 * 31 + (int)Interop.FloatAsInt(m.stormAdd);
                    Nav.StormArriveG(NF, ref pc, cty, crev, ref m);
                    p1 = (int)Interop.FloatAsInt(m.pts);
                    var ex = Nav.ExitEst(ML, WS, WB, b, ws, wb, ref sv, c, FX.RoundEven(m.pts));
                    p2 = p2 * 31 + ex.reachable; p2 = p2 * 31 + (int)BitConverter.DoubleToInt64Bits(ex.hp); p2 = p2 * 31 + (int)BitConverter.DoubleToInt64Bits(ex.hpVar);
                    p3 = p3 * 31 + (int)Interop.FloatAsInt(Nav.ExitCost(ref pc, ex, ref m));
                }
            }
            int exitHopsAt = sv.active != 0 ? WS[ws + Nav.W_EXH + at] : Hd(WB, wb, at, goal);

            // ── 捕捉されている: 囮罠 ──
            int eta = EtaTurns(ML, b, ref rs);
            if (eta != Inf && eta <= 3 && !HasLureAt(ref rs, at) && ns.lures > 0)
            {
                ns.lures--;
                int pe = FreeMapGpu.PlaceLure(ML, b, ref rs);
                rs.map.rev0 |= rs.map.knownMask;
                HandleEvent(ML, b, ref rs, ref ns, pe);
                return 2;
            }

            bool surveyAffordable = !FreeMapGpu.Bit(ns.surveyAt, at) && Nav.CanSurveySafely(ML, b, ref rs);
            // ── 行き先 ──
            int target = -1;
            bool full = rs.provision >= rs.provisionCap;
            int exitStormHp = sv.active != 0 ? StormExitHp(ML, WS, WB, b, ws, wb, ref sv, at) : 0;
            int baseStormHp = Nav.StormHpAt(ML[b + MLI.Floor]);
            int exitSandExtra = (sv.sandActive != 0 && exitHopsAt != Inf && exitStormHp > 0)
                ? FX.Ceil(FX.Div((float)exitStormHp, (float)(baseStormHp > 1 ? baseStormHp : 1))) * FreeMapParams.StormSandSupply
                : 0;
            bool exitOk = exitHopsAt != Inf
                && (exitStormHp <= 0 || rs.php > exitStormHp)
                && NavSupply(ref rs) + HpWalkStepsAfterStorm(ML, b, ref rs, exitStormHp) >= exitHopsAt * FreeMapParams.MoveSupply + exitSandExtra + 1;
            int toGoalAt = sv.active != 0 ? WS[ws + Nav.W_EXH + at] : Hd(WB, wb, goal, at);
            int refuel = full ? NearestRefuel(ML, WS, WB, b, ws, wb, ref rs, ref ns, at, at, true, ref sv, toGoalAt)
                              : NearestRefuel(ML, WS, WB, b, ws, wb, ref rs, ref ns, at, at, false, ref sv, Inf);
            int refuelNeed = refuel >= 0 ? Nav.SupplyOnPath(ML, WB, b, wb, ref sv, at, refuel, Hd(WB, wb, at, refuel)) : Inf;
            bool refuelOk = refuel >= 0 && refuelNeed != Inf && NavSupply(ref rs) >= refuelNeed;
            if (refuel < 0 && surveyAffordable && !hasFoeChase && rs.coins >= FreeMapParams.ProvisionPrice && ns.actions <= MaxActions)
            {
                int unknown = 0;
                for (int i = 0; i < n; i++)
                {
                    int h = Hd(WB, wb, at, i);
                    if (!Revealed(ref rs, i) && h != Inf && h <= FreeMapParams.SurveyRange) unknown++;
                }
                if (unknown >= 2 && rs.map.dead == 0 && rs.map.contact == 0)
                {
                    int ev = FreeMapGpu.Survey(ML, b, ref rs, RT);
                    rs.map.rev0 |= rs.map.knownMask;
                    ns.surveyAt = FreeMapGpu.SetBit(ns.surveyAt, at);
                    HandleEvent(ML, b, ref rs, ref ns, ev);
                    return 3;
                }
            }
            if (ns.dbg != 0) Dbg(at, exitHopsAt, exitStormHp, exitOk, refuel, refuelOk, ref rs, ref sv, WS, ws);
            bool toExit = ns.actions > MaxActions || exitHopsAt == Inf || (!exitOk && !refuelOk);
            if (!toExit && !exitOk && refuelOk) target = refuel;
            else if (!toExit)
            {
                int m = Nav.MacroTarget(ML, NE, NF, WS, WD, WB, b, e, ws, wd, wb, ref rs, ref ns, ref sv, at, out float bestM);
                macroOut = m; x0 = WS[ws + Nav.W_TMP]; c0 = WS[ws + Nav.W_TMP + 1]; bm = sv.active != 0 ? (int)Interop.FloatAsInt(bestM) : 0;
                target = m;
                if (target < 0) toExit = true;
            }
            if (toExit)
            {
                if (sv.active == 0) target = goal;
                else
                {
                    target = sv.boss >= 0 ? sv.boss : Nav.SearchTarget(ML, WS, WB, b, ws, wb, ref sv, at);
                    if (target < 0) target = goal;
                }
            }
            // S4: 次に向かう点の戦闘名が分からず、 近ければ測量してから決める
            if (!toExit && target >= 0 && ns.actions <= MaxActions && Hd(WB, wb, at, target) <= FreeMapParams.SurveyRange && surveyAffordable && !hasFoeChase)
            {
                bool tEnc = FreeMapGpu.Bit(rs.map.scoutedMask, target);
                int tt = FreeMapGpu.NodeType(ML, b, target);
                bool unknownFight = !tEnc && (!Revealed(ref rs, target) || tt == (int)TileType.Battle || tt == (int)TileType.EliteBattle);
                if (unknownFight && rs.map.dead == 0 && rs.map.contact == 0)
                {
                    int ev = FreeMapGpu.Survey(ML, b, ref rs, RT);
                    rs.map.rev0 |= rs.map.knownMask;
                    ns.surveyAt = FreeMapGpu.SetBit(ns.surveyAt, at);
                    HandleEvent(ML, b, ref rs, ref ns, ev);
                    return 3;
                }
            }
            // ── 次の 1 歩 ──
            bool stalled = ns.sinceProgress >= 10 || Nav.IsOscillating(ref ns);
            if (ns.detourTarget >= 0 && !Nav.IsStillValidTarget(ML, WB, b, wb, ref ns, ref sv, at, goal, ns.detourTarget)) ns.detourTarget = -1;
            if (ns.stallLockTarget >= 0 && !Nav.IsStillValidTarget(ML, WB, b, wb, ref ns, ref sv, at, goal, ns.stallLockTarget)) ns.stallLockTarget = -1;
            if (stalled && rs.map.foeAlive == 0 && ns.stallLockTarget < 0)
            {
                ns.stallLockTarget = (target >= 0 && target != at) ? target : goal;
                ns.sinceProgress = 0;
            }
            if (rs.map.foeAlive == 0 && ns.stallLockTarget >= 0)
                target = ns.stallLockTarget;

            int hop = sv.active != 0 ? Nav.StormStep(ML, WS, WD, WB, b, ws, wd, wb, ref sv, at, target) : Nav.NextStep(ML, WB, b, wb, at, target);
            if (ns.actions <= MaxActions && ns.stallLockTarget < 0)
            {
                hop = TerritoryAwareStep(ML, WS, WB, b, ws, wb, ref rs, ref ns, ref sv, at, target, hop);
                if (ns.detourTarget < 0 && stalled && rs.map.foeAlive != 0)
                {
                    ns.detourTarget = (target >= 0 && target != at) ? target : goal;
                    ns.sinceProgress = 0;
                }
                if (ns.detourTarget >= 0)
                {
                    int dd = DetourStep(ML, WS, WB, b, ws, wb, ref rs, ref ns, at, ns.detourTarget);
                    if (dd >= 0) hop = dd;
                    else hop = sv.active != 0 ? Nav.StormStep(ML, WS, WD, WB, b, ws, wd, wb, ref sv, at, ns.detourTarget) : Nav.NextStep(ML, WB, b, wb, at, ns.detourTarget);
                }
                else hop = AvoidFoeStep(ML, WB, b, wb, ref rs, ref ns, at, target, hop);
            }
            if (hop < 0 || hop == at || !FreeMapGpu.HasRoad(ML, b, at, hop) || rs.map.dead != 0 || rs.map.contact != 0)
            {
                ns.done = 1; ns.doneReason = 4; hopOut = hop; return 4;
            }
            ns.prevNode = at;
            ns.lastTarget = toExit ? -1 : target;
            hopOut = hop;
            int mev = FreeMapGpu.MoveTo(ML, b, ref rs, hop, RT);
            rs.map.rev0 |= rs.map.knownMask;
            HandleEvent(ML, b, ref rs, ref ns, mev);
            return 1;
        }
    }
}
