// [F-run] 1 ラン通しの局面の切り替え (GPU)。 本物の AutoRunner.Step (AutoRunner.Step.cs:423-627) と同じ 1 Step の粒で、 戦闘の外の部屋を回す。
//   各部屋の入口 (RunStart.Begin・NavStep・TileRoom.Arrive/Step・ShopBot.Visit・EventRoom.Begin/Step・PostCombat.Step) はこのファイルの Step の中で
//   1 か所ずつだけ呼ぶ (ILGPU は全部をインラインにするので、 呼ぶ所が増えるとカーネルの読み込みが重い)。 受け渡しは「次にする事」(A*) の輪で回す。
//   戦闘は別のカーネル (CombatBridge.KernelRunBasic/Term): 戦闘を始めた Step で drv.cmb = 1 にして止まり、 ホストが戦闘を回して drv.cmb = 2 にする。
//   行 (本物の記録と同じ形: 前の局面・今の局面・深さ・点・RunSum.Hash) は Step の終わりに局面が変わっていれば書く。 擬似の行 100 = CombatEnd は戦闘の後の頭。
using System;
using ILGPU;
using MapSystem;
using MapSystem.FreeMove;

namespace GpuSim
{
    /// <summary>1 ラン通しの局面をまたぐ状態 (RunSt.drv)。</summary>
    public struct DrvSt
    {
        public NavSt nav;                 // AutoRunner の航行の BOT の状態 (層ごとに Begin)
        public int navLayout;             // nav を作った地図の番号 (層が変わったら作り直す)
        public int started, done, outcome; // outcome: 1 GameOver・2 RunClear・3 Deadlock (航行の行き詰まり)
        public int stop, stopSub, stopPhase; // 止まった理由 (Drv.S*)・担当の理由・止まった時の局面
        public int prevPhase;             // 前の行の局面 (本物の記録の prev)
        public int rows;                  // 書いた行の数
        public int cmb;                   // 0 なし・1 戦闘のカーネル待ち・2 戦闘が終わった (結果は co*)
        public int coWon, coTurns, coPhp, coFled, coEscRises;
        public PostCtx pcx;               // 戦闘の場の情報 (戦闘の頭で入れる・CInStorm は終わりに)
        public int inPursuer, inFamiliar, pursuerN, familiarN;
        public int instB, instE, instP, instEsc;   // このランで溜めた不安定化 (理由ごと・AutoRunner.StormEscalationPerFight の _runInstabilityAtStart からの差)
        public int ev;                    // 地図の操作の出来事 (FreeMapEvent) の受け渡し
        public int arg;                   // 次にする事の引数 (着いた点・イベントの安全弁)
        public int steps;                 // 回した Step の数
        public EvMap evm;                 // 最後に作ったイベントの地図の事実 (食い違いの道具が本物の ;evm= と比べる)
        public double nEsc, nFN, nFE; public int nToil, nHit; public float nDanger;   // 最後の航行の 1 手の入力 (食い違いの道具が本物の ;nav= と比べる)
        public int curNode;               // MapManager.CurrentNode (最後に起動した点・層の頭は出発点・追跡者 / 使い魔の後は今の点)
        public int act, stepOpen, guard;  // 今の Step の次にする事 (別の部屋のカーネルへ渡す)・Step の途中か・1 Step の中の手の数
        public ulong cc0, cc1, cc2, cc3;  // 〈呪物の賽〉の連番なしキーの数え (16 bit × 14・CurseGpu)
        public int sbLent;                // 〈行商人の見本箱〉が戦闘の頭で借りた消耗品の番号 + 1 (戦闘の頭の行に載せ、 戦闘のカーネルへは除いて渡す)
        public int sawRift, sawD6;        // 行を書く所で立てる印: 裂け目の局面 (= ヴェスカ撃破) の行・深さ 6 以上の行があった (行の置き場を持たない時の結果)
        public ulong tbSlot, tbFree; public int tbCnt, tbFreeN;   // run.timedBuffs (Dictionary) の枠の番号 (種類ごと 4 bit)・空き枠の積み (後から入れた物が先)・使った枠の数 → 列挙の順 (gazeFirst)
        public uint diagLockDepths; public int diagFlags;         // [diag-deep] 4 bytes lock depths + gate flags (not hashed by RunSum.Hash)
    }

    /// <summary>run.timedBuffs の列挙の順 (.NET の Dictionary: 消した枠は空きの積みへ・足す時は積みの上から、 無ければ新しい枠)。 〈時の凝視〉と〈星の加護〉の並び (cmb.gazeFirst) のため。
    /// 足すのは AddOrIncrement (EventEffectExecutor.cs:574) で値が 0 から上がった時・消すのは TimedEffectManager の 0 になった時 (列挙 = 枠の順)。</summary>
    public static class TbOrder
    {
        public static int Slot(ref RunSt s, int k) => (int)((s.drv.tbSlot >> (4 * k)) & 15UL);
        public static void Add(ref RunSt s, int k)
        {
            int slot;
            if (s.drv.tbFreeN > 0) { s.drv.tbFreeN--; slot = (int)((s.drv.tbFree >> (4 * s.drv.tbFreeN)) & 15UL); }
            else slot = s.drv.tbCnt++;
            s.drv.tbSlot = (s.drv.tbSlot & ~(15UL << (4 * k))) | ((ulong)(slot & 15) << (4 * k));
        }
        public static void Free(ref RunSt s, int k)
        {
            int f = s.drv.tbFreeN & 15;
            s.drv.tbFree = (s.drv.tbFree & ~(15UL << (4 * f))) | ((ulong)Slot(ref s, k) << (4 * f));
            s.drv.tbFreeN++;
        }
        /// <summary>時限バフを足す (AddOrIncrement)。</summary>
        public static void AddBuff(ref RunSt s, int k, int extra)
        {
            int v = RunStOps.GetTimedBuff(ref s, k);
            RunStOps.SetTimedBuff(ref s, k, v + extra);
            if (v <= 0 && v + extra > 0) Add(ref s, k);
        }
        /// <summary>枠 slot にある (値 &gt; 0 の) 種類・無ければ −1。</summary>
        public static int KindAt(ref RunSt s, int slot)
        {
            for (int k = 0; k < 16; k++) if (RunStOps.GetTimedBuff(ref s, k) > 0 && Slot(ref s, k) == slot) return k;
            return -1;
        }
        /// <summary>戦闘で消えた時限バフ (pre にあって今は無い・CombatStart は戦闘の頭で消し済み) を、 OnCombatEnd の順 (CombatEnd → OnRoll → OnTurnEnd の各回で枠の順) に消す。 trig = 種類ごとの TimedEffectTrigger。</summary>
        public static void FreeAfterCombat(ref RunSt s, ulong pre0, ulong pre1, ArrayView<int> DT)
        {
            for (int pass = 2; pass <= 4; pass++)
                for (int slot = 0; slot < s.drv.tbCnt; slot++)
                    for (int k = 0; k < 16; k++)
                    {
                        int was = RunStOps.GetByte16(pre0, pre1, k);
                        if (was > 0 && RunStOps.GetTimedBuff(ref s, k) <= 0 && Slot(ref s, k) == slot && DT[DTI.TimedTrig + k] == pass) Free(ref s, k);
                    }
        }
    }

    /// <summary>カーネルに渡す表の束 (構造体の中の ArrayView)。</summary>
    public struct DrvTabs
    {
        public ArrayView<int> RT, PT, TT, ML, NE, WS, ET, EV, ST, PC, DT, NEC, FAM, FT, Rows, Stat, RunIdx, SnapAt, SnapFT, Diff;
        public ArrayView<RunSt> Snap;
        public ArrayView<int> NT;   // [計測] GPUSIM_NAV_TIME: ランごとの航行の 1 歩の長さ (µs + 1)・長さ 1 なら測らない
        public ArrayView<int> RowX;   // 行ごとの不安定化の通算 (戦闘・精鋭・番人・エスカレーション・食い違いの道具)   // 行 SnapAt[i] を書いた直後の RunSt (食い違いの道具)
        public ArrayView<ulong> RK;
        public ArrayView<float> NF;
        public ArrayView<double> WD;
        public ArrayView<byte> WB;
        public ulong master;
        public int maxRows;
        public UltraCtx U;   // [まとめ 9] Ultra の束 (U.mode = 0 なら Super だけ・部屋のカーネルが U.i にランを入れて渡す)
        public ArrayView<ulong> Diag;
    }

    /// <summary>DT (ホストが本物から作る表) の並び。</summary>
    public static class DTI
    {
        public const int FM = 0;                 // 深さ 0..8 × 4 (敗北時の軽減・毎ターン自傷・敵の毎ターン回復・会心の加算の bits)
        public const int Stage = 40;             // Escalation.StageOf(t) (t = 0..511)
        public const int PtsB = 560, PtsE = 561, PtsP = 562, PtsEsc = 563, PtsEvTurn = 564;   // Instability.PointsOf (1 回ぶん)
        public const int ToilIdx = 565, ToilDown = 566, Vane = 567, LureCons = 568, HealMulBits = 569, DangerFloorBits = 570, DangerCeilBits = 571, SafetyBits = 572;
        public const int Hidden5 = 573, Rapier = 574, NoPrune = 575, MapLowBits = 576, NodeDepthIdx = 577;   // NodeDepthIdx: 深さ 0..8 → 地図の枠 0..5 (-1 = 無し)
        public const int ToilRewardless = 590;   // ToilNavRule.RewardlessLeft(true, left, mode) (left = 0..31)
        public const int HealRatio = 630;        // 消耗品の番号 (0..31) → HealRatio の bits
        public const int EvEnemy = 670;          // EventRoomTables.EnemyNames の番号 → 戦闘の表の敵の番号 + 1 (0..255)
        public const int TermBasic = 930;        // 札の番号 → 1 = 基本の札 (0..255)
        public const int EnemyFlags = 1190;      // 戦闘の表の敵の番号 → bit 1 ボス・2 灰燼の王・4 剣聖・8 7 層ボス・16 エリート (0..255)
        public const int AshRevisit = 1459;      // AshBaseEvent.AshKingBeatenEver() (ランの外の記録・起動時の値)
        public const int FMDice = 1450;          // 深さ 0..8: ActiveModifier.diceMaxBonus (cmb2 の RunSt.cmb.fmDiceMax)
        public const int TimedStart = 1460;      // 時限の効果の番号 (バフ 0..15・デバフ 16..31) → 1 = 戦闘の始まり (OnCombatStart) で 1 減る
        public const int TimedTrig = 1492;       // 時限バフの番号 0..15 → TimedEffectTrigger (1 CombatStart・2 CombatEnd・3 OnRoll・4 OnTurnEnd・0 ほか)
        public const int StarIdx = 1508, GazeIdx = 1509;   // 〈星の加護〉・〈時の凝視〉の時限バフの番号 (−1 = 無し)
        public const int SampleN = 1510, SamplePool = 1511;   // 〈行商人の見本箱〉の候補 (Consumables.TacticPool(SILVER)) の数と、 その RunTables の消耗品の番号 (8 まで)
        public const int ClockDie = 1519;        // 〈時計の賽〉の RunTables の賽の番号 (−1 = 無し)
        public const int N = 1520;
        public const int EF_Boss = 1, EF_Ash = 2, EF_Hidden5 = 4, EF_Layer7 = 8, EF_Elite = 16;
    }

    /// <summary>店のカーネルだけ別のクラス: Drv を直しても店の PTX が変わらず、 ドライバーの JIT のキャッシュに当たる (店の JIT は 2 分強)。</summary>
    public static class DrvShop
    {
        public static void KernelShop(Index1D i, ArrayView<RunSt> runs, DrvTabs t)
        {
            if (t.Stat[i] != Drv.StShop) return;
            RunSt s = runs[i];
            int next = Drv.ANone;
            if (s.drv.act == Drv.AOpenShop) { ShopGpu.OpenShop(ref s, t.RT, t.RK); DiagGpu.RecordShopShelf(ref s, t.RT, t.Diag, 0, 0, true); }
            else { ShopBot.Visit(ref s, t.RT, t.RK, t.PT, t.ST, Drv.UC(ref t, i)); if (s.phase != RunPhase.MapNavigation) next = Drv.Stop(ref s, Drv.SShop, s.phase); }
            s.drv.act = Drv.AfterAct(ref s, next);
            t.Stat[i] = Drv.BackStat(ref s);
            runs[i] = s;
        }

        public static void KernelShopSuper(Index1D i, ArrayView<RunSt> runs, DrvTabs t)
        {
            if (t.Stat[i] != Drv.StShop) return;
            RunSt s = runs[i];
            int next = Drv.ANone;
            if (s.drv.act == Drv.AOpenShop) { ShopGpu.OpenShop(ref s, t.RT, t.RK); DiagGpu.RecordShopShelf(ref s, t.RT, t.Diag, 0, 0, true); }
            else { ShopBot.VisitSuper(ref s, t.RT, t.RK, t.PT, t.ST, t.Diag); if (s.phase != RunPhase.MapNavigation) next = Drv.Stop(ref s, Drv.SShop, s.phase); }
            s.drv.act = Drv.AfterAct(ref s, next);
            t.Stat[i] = Drv.BackStat(ref s);
            runs[i] = s;
        }

        public static void KernelShopUltra(Index1D i, ArrayView<RunSt> runs, DrvTabs t)
        {
            if (t.Stat[i] != Drv.StShop) return;
            RunSt s = runs[i];
            int next = Drv.ANone;
            if (s.drv.act == Drv.AOpenShop) { ShopGpu.OpenShop(ref s, t.RT, t.RK); DiagGpu.RecordShopShelf(ref s, t.RT, t.Diag, 0, 0, true); }
            else { ShopBot.VisitUltra(ref s, t.RT, t.RK, t.PT, t.ST, Drv.UC(ref t, i)); if (s.phase != RunPhase.MapNavigation) next = Drv.Stop(ref s, Drv.SShop, s.phase); }
            s.drv.act = Drv.AfterAct(ref s, next);
            t.Stat[i] = Drv.BackStat(ref s);
            runs[i] = s;
        }

        /// <summary>[uwarp] KernelShop の 1 ラン = 1 ワープ版 (Ultra の時だけ・起動は n × 32 本)。 形は Drv.KernelTileW。</summary>
        public static void KernelShopW(ArrayView<RunSt> runs, DrvTabs t)
        {
            int i = Grid.IdxX, lane = Group.IdxX;
            var sJ = SharedMemory.Allocate<int>(UltraGpu.SJN);
            var sW = SharedMemory.Allocate<float>(UltraGpu.SWN);
            if (lane == 0) sJ[UltraGpu.SJ_Act] = t.Stat[i] == Drv.StShop ? 1 : 0;
            UltraGpu.WSync();
            if (sJ[UltraGpu.SJ_Act] == 0) return;
            t.U.SJ = sJ; t.U.SW = sW; t.U.warp = 1;
            if (lane == 0) { KernelShopUltra(i, runs, t); UltraGpu.WQuit(t.U); }
            else UltraGpu.Serve(t.U, lane);
        }
    }

    /// <summary>[速さ] 店に入っているランだけを詰めた q[0..count) で起動する版 (DrvShop と同じく別クラスにして PTX キャッシュを保つ)。</summary>
    public static class DrvShopQ
    {
        public static void KernelShopQ(Index1D ii, ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> q, int count)
        {
            if (ii >= count) return;
            DrvShop.KernelShop(q[ii], runs, t);
        }

        public static void KernelShopQX(ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> q, int count)
        {
            int ii = Grid.IdxX * Group.DimX + Group.IdxX;
            if (ii >= count) return;
            DrvShop.KernelShop(q[ii], runs, t);
        }

        public static void KernelShopSuperQX(ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> q, int count)
        {
            int ii = Grid.IdxX * Group.DimX + Group.IdxX;
            if (ii >= count) return;
            DrvShop.KernelShopSuper(q[ii], runs, t);
        }

        public static void KernelShopWQ(ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> q, int count)
        {
            int ii = Grid.IdxX, lane = Group.IdxX;
            var sJ = SharedMemory.Allocate<int>(UltraGpu.SJN);
            var sW = SharedMemory.Allocate<float>(UltraGpu.SWN);
            if (ii >= count) return;
            int i = q[ii];
            if (lane == 0) sJ[UltraGpu.SJ_Act] = t.Stat[i] == Drv.StShop ? 1 : 0;
            UltraGpu.WSync();
            if (sJ[UltraGpu.SJ_Act] == 0) return;
            t.U.SJ = sJ; t.U.SW = sW; t.U.warp = 1;
            if (lane == 0) { DrvShop.KernelShopUltra(i, runs, t); UltraGpu.WQuit(t.U); }
            else UltraGpu.Serve(t.U, lane);
        }
    }

    public static class Drv
    {
        // ── 止まった理由 (drv.stop) ──
        public const int SNone = 0, STile = 1, SShop = 2, SEvent = 3, SPost = 4, SCombat = 5, SRunOver = 6, SUnported = 7, SRows = 8, SGuard = 9, SStart = 10;
        public static readonly string[] StopNames = { "-", "小部屋 (tile)", "店 (shop)", "イベント (ev)", "戦闘の後 (post)", "戦闘 (cmb)", "入れ物があふれた (runOver)", "つなぎで移していない", "行の上限", "Step の中の手が多すぎる", "ランの始まり" };
        // つなぎで移していない (drv.stopSub, stop == SUnported)
        public const int UNavEffect = 1, UFleePrev = 2, UNoMap = 3, UPhase = 4, UEnemy = 5, UBossNode = 6, UCmbState = 7;
        public static readonly string[] UNames = { "-", "イベントの航行の効果 (地図を明かす・撒く…)", "逃げて直前の点へ (FleeToPrevious)", "地図が無い", "局面", "敵が表に無い", "ボスの点の戦闘 (安全弁)", "戦闘の受け渡しの状態" };
        // 次にする事
        internal const int ANone = 0, ANav = 1, AMapEv = 2, AArrive = 3, ATile = 4, AShop = 5, AOpenShop = 6, AEvBegin = 7, AEv = 8, AEvAfter = 9, APost = 10, APostAfter = 11, ACombat = 12, AStart = 13, ABoss = 14;
        // 戦闘の種類 (ACombat の arg)
        const int KNode = 0, KEvent = 1, KPursuer = 2, KFamiliar = 3, KBoss8 = 4;
        public const int FamPerFloor = 16, PursPerFloor = 32;
        public const int FamBoss8 = 6 * FamPerFloor, FamPProf = FamBoss8 + 1, FamObs = FamPProf + 6, FamPurs = FamObs + 1, FamW = FamPurs + 6 * PursPerFloor * 2;   // 追跡者: 性質 (6 層) と敵 (6 層 × 32 回 × 2 体)・使い魔 (6 層 × 16 回)
        public const int RowW = 6;
        const int Inf = int.MaxValue;

        static float FB(ArrayView<int> DT, int k) => Interop.IntAsFloat((uint)DT[k]);

        /// <summary>[まとめ 9] ラン i の Ultra の束。</summary>
        internal static UltraCtx UC(ref DrvTabs t, int i) { UltraCtx u = t.U; u.i = i; return u; }

        internal static int Stop(ref RunSt s, int why, int sub) { s.drv.stop = why; s.drv.stopSub = sub; s.drv.stopPhase = s.phase; return ANone; }

        static void Row(ref RunSt s, ref DrvTabs t, int i, int prev, int cur)
        {
            if (s.drv.rows >= t.maxRows) { if (s.drv.stop == 0) Stop(ref s, SRows, 0); return; }
            if (cur == RunPhase.RiftChoice) s.drv.sawRift = 1;
            if (s.depth >= 6) s.drv.sawD6 = 1;
            long o = ((long)i * t.maxRows + s.drv.rows) * RowW;
            if (o + RowW <= t.Rows.Length)   // 行の置き場を持たない時 (GPUSIM_NO_ROWS・学習) は書かない
            {
                ulong h = RunSum.Hash(ref s);
                t.Rows[o] = prev; t.Rows[o + 1] = cur; t.Rows[o + 2] = s.depth; t.Rows[o + 3] = s.map.layoutIdx >= 0 ? s.map.me : -1;
                t.Rows[o + 4] = (int)(uint)h; t.Rows[o + 5] = (int)(uint)(h >> 32);
            }
            if (t.SnapAt[i] == s.drv.rows) t.Snap[i] = s;
            else if (t.SnapAt[i] <= -100 && prev == RunPhase.FloorClear && cur == RunPhase.MapNavigation && s.depth == (-t.SnapAt[i] - 100))
            {
                RunSt snap = s;
                snap.drv.rows = s.drv.rows + 1;
                snap.drv.prevPhase = cur;
                snap.drv.navLayout = -1;
                t.Snap[i] = snap;
                if (t.SnapFT.Length >= (long)(i + 1) * 36)
                {
                    int fto = i * 36;
                    for (int fk = 0; fk < 36; fk++) t.SnapFT[fto + fk] = t.FT[fto + fk];
                }
                t.SnapAt[i] = -99;
            }
            long ox = ((long)i * t.maxRows + s.drv.rows) * 4; if (ox + 3 < t.RowX.Length) { t.RowX[ox] = s.drv.instB; t.RowX[ox + 1] = s.drv.instE; t.RowX[ox + 2] = s.drv.instP; t.RowX[ox + 3] = s.drv.instEsc; }   // 64 ランより多い時は置き場を取らない (読むのは食い違いの道具だけ)
            s.drv.rows++;
        }

        // =====================================================================
        //  カーネル: ランごとに局面が戦闘になるまで Step を進める (budget 回まで)
        // =====================================================================
        // ── Stat (ランごとの状態・ホストが毎回読む) ──
        public const int StGlue = 0, StCmbB = 1, StCmbT = 2, StDone = 3, StStop = 4, StNav = 11, StTile = 12, StShop = 13, StEv = 14, StPost = 15;

        /// <summary>次にする事 → それを回すカーネル (Stat)。 つなぎ (小さい物) は StGlue。</summary>
        static int FamilyOf(int act)
        {
            if (act == ANav) return StNav;
            if (act == AStart || act == AArrive || act == ATile) return StTile;
            if (act == AShop || act == AOpenShop) return StShop;
            if (act == AEvBegin || act == AEv) return StEv;
            if (act == APost) return StPost;
            return StGlue;
        }

        static int StatOf(ref RunSt s, ref DrvTabs t)
        {
            if (s.drv.done != 0) return StDone;
            if (s.drv.stop != 0) return StStop;
            if (s.drv.cmb == 1) return IsTermDeck(ref s, t.RT, t.DT) ? StCmbT : StCmbB;
            return FamilyOf(s.drv.act);
        }

        /// <summary>つなぎのカーネル: Step を始め (局面から最初の手)、 つなぎの手を回し、 Step の終わりに行を書く。 部屋の手になったら止めて、 その部屋のカーネルへ渡す (Stat)。
        /// 部屋ごとにカーネルを分けたのは、 1 つにまとめると PTX の JIT が 16 分かかったため (部屋のカーネルはドライバーの JIT のキャッシュに当たる)。</summary>
        public static void KernelGlue(Index1D i, ArrayView<RunSt> runs, DrvTabs t, int budget)
        {
            if (t.Stat[i] != StGlue) return;
            RunSt s = runs[i];
            // [分岐] 差し替えた判断の後の最初のつなぎで、 ランの乱数の塩 (戦闘の塩もここから取る) を混ぜ替えて、 先の未来を写しごとに変える
            if (t.U.BR.Length > 1 && t.U.S[i * UltraGpu.SStride + UltraGpu.SS_Branch] == 1)
            {
                ulong m = (ulong)(uint)t.U.BR[i * UltraGpu.BrW + UltraGpu.BR_Salt];
                if (m != 0) s.rng.salt = SimKernel.Salt(s.rng.salt ^ 0x9E3779B97F4A7C15UL, (int)(m * 2654435761UL));   // 塩 0 = 混ぜない (元のランの再現の確かめ)
                t.U.S[i * UltraGpu.SStride + UltraGpu.SS_Branch] = 2;
            }
            for (int k = 0; k < budget; k++)
            {
                if (s.drv.act == ANone)
                {
                    if (s.drv.stepOpen != 0) FinishStep(ref s, ref t, i);
                    if (s.drv.done != 0 || s.drv.stop != 0 || s.drv.cmb == 1) break;
                    int a = FirstAct(ref s);
                    if (s.drv.done != 0 || s.drv.stop != 0) break;
                    s.drv.act = a; s.drv.stepOpen = 1; s.drv.steps++; s.drv.guard = 0;
                }
                while (s.drv.act != ANone && FamilyOf(s.drv.act) == StGlue)
                {
                    int act = s.drv.act, next = ANone;
                    if (act == AMapEv) next = DoMapEvent(ref s, ref t, i);
                    else if (act == AEvAfter) next = DoEvAfter(ref s, ref t, i);
                    else if (act == APostAfter) next = DoPostAfter(ref s, ref t);
                    else if (act == ACombat) next = DoCombatStart(ref s, ref t, i);
                    else if (act == ABoss) { s.drv.arg = KNode; s.tile.enc = s.map.me; s.phase = RunPhase.Combat; next = ACombat; }
                    else next = Stop(ref s, SUnported, UPhase);
                    s.drv.act = AfterAct(ref s, next);
                }
                if (s.drv.done != 0 || s.drv.stop != 0) break;
                if (s.drv.act != ANone) break;   // 部屋のカーネルへ
                FinishStep(ref s, ref t, i);
                if (s.drv.cmb == 1)   // 戦闘のカーネルへは OnCombatStart の前の値・見本箱が借りる前の消耗品 (カーネルが同じ番号で借り直す)
                {
                    s.tBuff0 = s.cmb.preTBuff0; s.tBuff1 = s.cmb.preTBuff1; s.tDebuff0 = s.cmb.preTDebuff0; s.tDebuff1 = s.cmb.preTDebuff1;
                    if (s.drv.sbLent > 0) { RunStOps.AddCons(ref s, s.drv.sbLent - 1, -1); s.drv.sbLent = 0; }
                }
                if (s.drv.cmb == 1 || s.drv.done != 0 || s.drv.stop != 0) break;
            }
            t.Stat[i] = StatOf(ref s, ref t);
            runs[i] = s;
        }

        internal static int AfterAct(ref RunSt s, int next)
        {
            if (s.runOver != 0 && s.drv.stop == 0) Stop(ref s, SRunOver, s.runOver);
            if (s.drv.stop != 0 || s.drv.done != 0) return ANone;
            if (++s.drv.guard > 16) { Stop(ref s, SGuard, next); return ANone; }
            return next;
        }

        static void FinishStep(ref RunSt s, ref DrvTabs t, int i)
        {
            s.drv.stepOpen = 0;
            if (s.drv.stop != 0) return;   // 止まった Step の行は書かない (途中の状態)
            if (s.phase != s.drv.prevPhase) { Row(ref s, ref t, i, s.drv.prevPhase, s.phase); s.drv.prevPhase = s.phase; }
        }

        static int FirstAct(ref RunSt s)
        {
            if (s.drv.started == 0) return AStart;
            int ph = s.phase;
            if (ph == RunPhase.GameOver || ph == RunPhase.RunClear || ph == RunPhase.Title) { s.drv.done = 1; s.drv.outcome = ph == RunPhase.RunClear ? 2 : 1; return ANone; }
            if (ph == RunPhase.MapNavigation) return ANav;
            if (ph == RunPhase.Combat) { if (s.drv.cmb != 2) return Stop(ref s, SUnported, UCmbState); return APost; }
            if (ph == RunPhase.BattleResult || ph == RunPhase.Reward) return APost;
            if (ph == RunPhase.ShopVisit) return AShop;
            if (ph == RunPhase.EventEncounter) return AEv;
            if (ph == RunPhase.TreasureOpen || ph == RunPhase.TrapTriggered || ph == RunPhase.RestStop || ph == RunPhase.ExchangeTile
                || ph == RunPhase.GateRitual || ph == RunPhase.FloorClear || ph == RunPhase.RiftChoice) return ATile;
            return Stop(ref s, SUnported, UPhase);
        }

        internal static int BackStat(ref RunSt s) => s.drv.done != 0 ? StDone : s.drv.stop != 0 ? StStop : StGlue;

        // ── 部屋のカーネル (それぞれ 1 か所だけ部屋の入口を呼ぶ・終わったらつなぎへ戻す) ──
        public static void KernelNav(Index1D i, ArrayView<RunSt> runs, DrvTabs t)
        {
            if (t.Stat[i] != StNav) return;
            RunSt s = runs[i];
            s.drv.act = AfterAct(ref s, DoNav(ref s, ref t, i));
            t.Stat[i] = BackStat(ref s);
            runs[i] = s;
        }

        public static void KernelTile(Index1D i, ArrayView<RunSt> runs, DrvTabs t)
        {
            if (t.Stat[i] != StTile) return;
            RunSt s = runs[i];
            int act = s.drv.act, next;
            if (act == AStart) next = DoStart(ref s, ref t, i);
            else if (act == AArrive) next = DoArrive(ref s, ref t, i);
            else next = DoTile(ref s, ref t, i);
            s.drv.act = AfterAct(ref s, next);
            t.Stat[i] = BackStat(ref s);
            runs[i] = s;
        }

        public static void KernelEv(Index1D i, ArrayView<RunSt> runs, DrvTabs t)
        {
            if (t.Stat[i] != StEv) return;
            RunSt s = runs[i];
            int next = s.drv.act == AEvBegin ? DoEvBegin(ref s, ref t) : DoEv(ref s, ref t, i);
            s.drv.act = AfterAct(ref s, next);
            t.Stat[i] = BackStat(ref s);
            runs[i] = s;
        }

        public static void KernelPost(Index1D i, ArrayView<RunSt> runs, DrvTabs t)
        {
            if (t.Stat[i] != StPost) return;
            RunSt s = runs[i];
            s.drv.act = AfterAct(ref s, DoPost(ref s, ref t, i));
            t.Stat[i] = BackStat(ref s);
            runs[i] = s;
        }

        // ── [uwarp] Ultra の判断を呼ぶ部屋のカーネルの 1 ラン = 1 ワープ版 (Ultra の時だけ・起動は n × 32 本・NavWarp.KernelRunNav の形)。
        //    手順は lane 0 が元のカーネルの本体をそのまま回し、 lane 1〜31 は UltraGpu.Serve で待って網の行だけを受け持つ。
        //    部屋でないランは 32 本そろって帰る (lane 0 が Stat を読んで札に書き、 合わせてから全員が見る)。 lane 0 は本体の後に必ず WQuit (待っている本を帰す)。
        public static void KernelTileW(ArrayView<RunSt> runs, DrvTabs t)
        {
            int i = Grid.IdxX, lane = Group.IdxX;
            var sJ = SharedMemory.Allocate<int>(UltraGpu.SJN);
            var sW = SharedMemory.Allocate<float>(UltraGpu.SWN);
            if (lane == 0) sJ[UltraGpu.SJ_Act] = t.Stat[i] == StTile ? 1 : 0;
            UltraGpu.WSync();
            if (sJ[UltraGpu.SJ_Act] == 0) return;
            t.U.SJ = sJ; t.U.SW = sW; t.U.warp = 1;
            if (lane == 0) { KernelTile(i, runs, t); UltraGpu.WQuit(t.U); }
            else UltraGpu.Serve(t.U, lane);
        }

        public static void KernelEvW(ArrayView<RunSt> runs, DrvTabs t)
        {
            int i = Grid.IdxX, lane = Group.IdxX;
            var sJ = SharedMemory.Allocate<int>(UltraGpu.SJN);
            var sW = SharedMemory.Allocate<float>(UltraGpu.SWN);
            if (lane == 0) sJ[UltraGpu.SJ_Act] = t.Stat[i] == StEv ? 1 : 0;
            UltraGpu.WSync();
            if (sJ[UltraGpu.SJ_Act] == 0) return;
            t.U.SJ = sJ; t.U.SW = sW; t.U.warp = 1;
            if (lane == 0) { KernelEv(i, runs, t); UltraGpu.WQuit(t.U); }
            else UltraGpu.Serve(t.U, lane);
        }

        public static void KernelPostW(ArrayView<RunSt> runs, DrvTabs t)
        {
            int i = Grid.IdxX, lane = Group.IdxX;
            var sJ = SharedMemory.Allocate<int>(UltraGpu.SJN);
            var sW = SharedMemory.Allocate<float>(UltraGpu.SWN);
            if (lane == 0) sJ[UltraGpu.SJ_Act] = t.Stat[i] == StPost ? 1 : 0;
            UltraGpu.WSync();
            if (sJ[UltraGpu.SJ_Act] == 0) return;
            t.U.SJ = sJ; t.U.SW = sW; t.U.warp = 1;
            if (lane == 0) { KernelPost(i, runs, t); UltraGpu.WQuit(t.U); }
            else UltraGpu.Serve(t.U, lane);
        }

        // ── [速さ] 状態ごとの圧縮キュー (GPU 上で Stat から振り分け、 ホストへは要素数 qCnt だけ戻す) ──
        public const int QNav = 0, QTile = 1, QEv = 2, QShop = 3, QPost = 4, QGlue = 5, QCmbB = 6, QCmbT = 7, QWorld = 8, QBuckets = 9;

        public static void KernelBucket(Index1D i, ArrayView<int> stat, ArrayView<int> q, ArrayView<int> qCnt, int n)
        {
            if (i >= n) return;
            int st = stat[i];
            if (st == StDone || st == StStop) return;
            int b;
            if (st == StNav) b = QNav;
            else if (st == StTile) b = QTile;
            else if (st == StEv) b = QEv;
            else if (st == StShop) b = QShop;
            else if (st == StPost) b = QPost;
            else if (st == StGlue) b = QGlue;
            else if (st == StCmbB) b = QCmbB;
            else if (st == StCmbT) b = QCmbT;
            else return;
            int pos = Atomic.Add(ref qCnt[b], 1);
            q[b * n + pos] = i;
            if (b <= QGlue)
            {
                int wp = Atomic.Add(ref qCnt[QWorld], 1);
                q[QWorld * n + wp] = i;
            }
        }

        /// <summary>[2 ストリーム並列] 戦闘裏で動かす部分集合 subIdx[0..subCount) だけを振り分ける (戦闘中のランの Stat には一切触れない)。</summary>
        public static void KernelBucketSub(Index1D ii, ArrayView<int> subIdx, int subCount, ArrayView<int> stat, ArrayView<int> q, ArrayView<int> qCnt, int n)
        {
            if (ii >= subCount) return;
            int i = subIdx[ii];
            int st = stat[i];
            if (st == StDone || st == StStop) return;
            int b;
            if (st == StNav) b = QNav;
            else if (st == StTile) b = QTile;
            else if (st == StEv) b = QEv;
            else if (st == StShop) b = QShop;
            else if (st == StPost) b = QPost;
            else if (st == StGlue) b = QGlue;
            else if (st == StCmbB) b = QCmbB;
            else if (st == StCmbT) b = QCmbT;
            else return;
            int pos = Atomic.Add(ref qCnt[b], 1);
            q[b * n + pos] = i;
            if (b <= QGlue)
            {
                int wp = Atomic.Add(ref qCnt[QWorld], 1);
                q[QWorld * n + wp] = i;
            }
        }

        public static void KernelCopyQ(Index1D ii, ArrayView<int> src, ArrayView<int> dst, int count)
        {
            if (ii < count) dst[ii] = src[ii];
        }

        public static void KernelKeepStat(Index1D ii, ArrayView<int> qIn, ArrayView<int> stat, int targetStat, ArrayView<int> qOut, ArrayView<int> qCnt, int count)
        {
            if (ii >= count) return;
            int r = qIn[ii];
            if (stat[r] != targetStat) return;
            int pos = Atomic.Add(ref qCnt[0], 1);
            qOut[pos] = r;
        }

        public static void KernelGlueQ(Index1D ii, ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> q, int count, int budget)
        {
            if (ii >= count) return;
            KernelGlue(q[ii], runs, t, budget);
        }

        public static void KernelNavQ(Index1D ii, ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> q, int count)
        {
            if (ii >= count) return;
            KernelNav(q[ii], runs, t);
        }

        public static void KernelTileQ(Index1D ii, ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> q, int count)
        {
            if (ii >= count) return;
            KernelTile(q[ii], runs, t);
        }

        public static void KernelEvQ(Index1D ii, ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> q, int count)
        {
            if (ii >= count) return;
            KernelEv(q[ii], runs, t);
        }

        public static void KernelPostQ(Index1D ii, ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> q, int count)
        {
            if (ii >= count) return;
            KernelPost(q[ii], runs, t);
        }

        public static void KernelTileWQ(ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> q, int count)
        {
            int ii = Grid.IdxX, lane = Group.IdxX;
            var sJ = SharedMemory.Allocate<int>(UltraGpu.SJN);
            var sW = SharedMemory.Allocate<float>(UltraGpu.SWN);
            if (ii >= count) return;
            int i = q[ii];
            if (lane == 0) sJ[UltraGpu.SJ_Act] = t.Stat[i] == StTile ? 1 : 0;
            UltraGpu.WSync();
            if (sJ[UltraGpu.SJ_Act] == 0) return;
            t.U.SJ = sJ; t.U.SW = sW; t.U.warp = 1;
            if (lane == 0) { KernelTile(i, runs, t); UltraGpu.WQuit(t.U); }
            else UltraGpu.Serve(t.U, lane);
        }

        public static void KernelEvWQ(ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> q, int count)
        {
            int ii = Grid.IdxX, lane = Group.IdxX;
            var sJ = SharedMemory.Allocate<int>(UltraGpu.SJN);
            var sW = SharedMemory.Allocate<float>(UltraGpu.SWN);
            if (ii >= count) return;
            int i = q[ii];
            if (lane == 0) sJ[UltraGpu.SJ_Act] = t.Stat[i] == StEv ? 1 : 0;
            UltraGpu.WSync();
            if (sJ[UltraGpu.SJ_Act] == 0) return;
            t.U.SJ = sJ; t.U.SW = sW; t.U.warp = 1;
            if (lane == 0) { KernelEv(i, runs, t); UltraGpu.WQuit(t.U); }
            else UltraGpu.Serve(t.U, lane);
        }

        public static void KernelPostWQ(ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> q, int count)
        {
            int ii = Grid.IdxX, lane = Group.IdxX;
            var sJ = SharedMemory.Allocate<int>(UltraGpu.SJN);
            var sW = SharedMemory.Allocate<float>(UltraGpu.SWN);
            if (ii >= count) return;
            int i = q[ii];
            if (lane == 0) sJ[UltraGpu.SJ_Act] = t.Stat[i] == StPost ? 1 : 0;
            UltraGpu.WSync();
            if (sJ[UltraGpu.SJ_Act] == 0) return;
            t.U.SJ = sJ; t.U.SW = sW; t.U.warp = 1;
            if (lane == 0) { KernelPost(i, runs, t); UltraGpu.WQuit(t.U); }
            else UltraGpu.Serve(t.U, lane);
        }

        /// <summary>戦闘のカーネルの結果をランへ (ii = 戦闘の並びの添字)。</summary>
        public static void KernelGather(Index1D ii, ArrayView<RunSt> runs, ArrayView<int> idx, ArrayView<int> outp, ArrayView<int> stat, int count)
        {
            if (ii >= count) return;
            int r = idx[ii];
            long o = (long)(int)ii * CombatBridge.OutW;
            if (outp[o + CombatBridge.OutPending] != 0) return;   // [区切り] 戦闘がまだ続く: ランは戦闘のまま (次の巡の起動が続きを回す)
            int stp = outp[o + CombatBridge.OutStop], ks = outp[o + CombatBridge.OutKStop];
            RunSt s = runs[r];
            s.drv.coFled = outp[o + CombatBridge.OutFled]; s.drv.coWon = outp[o + CombatBridge.OutWon]; s.drv.coTurns = outp[o + CombatBridge.OutTurns]; s.drv.coPhp = outp[o + CombatBridge.OutPhp]; s.drv.coEscRises = outp[o + CombatBridge.OutEscRises];
            s.drv.cmb = 2;
            if (stp != 0 || ks != 0) { s.drv.stop = SCombat; s.drv.stopSub = stp != 0 ? stp : (1 << 30) | ks; s.drv.stopPhase = s.phase; stat[r] = StStop; }
            else stat[r] = StGlue;
            runs[r] = s;
        }

        public static void KernelGatherX(ArrayView<RunSt> runs, ArrayView<int> idx, ArrayView<int> outp, ArrayView<int> stat, int count)
        {
            int ii = Grid.IdxX * Group.DimX + Group.IdxX;
            if (ii >= count) return;
            KernelGather(ii, runs, idx, outp, stat, count);
        }

        public static void KernelKeepStatX(ArrayView<int> qIn, ArrayView<int> stat, int targetStat, ArrayView<int> qOut, ArrayView<int> qCnt, int count)
        {
            int ii = Grid.IdxX * Group.DimX + Group.IdxX;
            if (ii >= count) return;
            KernelKeepStat(ii, qIn, stat, targetStat, qOut, qCnt, count);
        }

        public static void KernelNavQX(ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> q, int count)
        {
            int ii = Grid.IdxX * Group.DimX + Group.IdxX;
            if (ii >= count) return;
            KernelNav(q[ii], runs, t);
        }

        public static void KernelTileQX(ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> q, int count)
        {
            int ii = Grid.IdxX * Group.DimX + Group.IdxX;
            if (ii >= count) return;
            KernelTile(q[ii], runs, t);
        }

        public static void KernelEvQX(ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> q, int count)
        {
            int ii = Grid.IdxX * Group.DimX + Group.IdxX;
            if (ii >= count) return;
            KernelEv(q[ii], runs, t);
        }

        public static void KernelPostQX(ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> q, int count)
        {
            int ii = Grid.IdxX * Group.DimX + Group.IdxX;
            if (ii >= count) return;
            KernelPost(q[ii], runs, t);
        }

        static void PushBucket(int st, int i, ArrayView<int> qAll, ArrayView<int> qCnt, int qStride, int bankMask)
        {
            if (st == StDone || st == StStop) return;
            int b;
            if (st == StNav) b = QNav;
            else if (st == StTile) b = QTile;
            else if (st == StEv) b = QEv;
            else if (st == StShop) b = QShop;
            else if (st == StPost) b = QPost;
            else if (st == StGlue) b = QGlue;
            else if (st == StCmbB) b = QCmbB;
            else if (st == StCmbT) b = QCmbT;
            else return;
            int bank = (bankMask >> b) & 1;
            int pos = Atomic.Add(ref qCnt[b], 1);
            qAll[(long)(bank * 8 + b) * qStride + pos] = i;
        }

        /// <summary>融合つなぎカーネル: modeAndBase の下位 2 bit (bit0=バケットへ原子push, bit1=qInを読まず base+ii をそのまま使う・上位30bit=base)。
        /// これにより毎ステップの全体スキャン KernelBucket(n) を完全に廃止し、 32 B のピン留めカウンタ読出しだけで全状態を駆動する。</summary>
        public static void KernelGlueQX(ArrayView<RunSt> runs, DrvTabs t, ArrayView<int> qIn, int count, int budget, ArrayView<int> qAll, ArrayView<int> qCnt, int qStride, int bankMask, int modeAndBase)
        {
            int ii = Grid.IdxX * Group.DimX + Group.IdxX;
            if (ii >= count) return;
            int mode = modeAndBase & 3;
            int i = (mode & 2) != 0 ? ((modeAndBase >> 2) + ii) : qIn[ii];
            int st = t.Stat[i];
            if (st == StGlue)
            {
                KernelGlue(i, runs, t, budget);
                st = t.Stat[i];
            }
            if ((mode & 1) != 0) PushBucket(st, i, qAll, qCnt, qStride, bankMask);
        }

        static bool IsTermDeck(ref RunSt s, ArrayView<int> RT, ArrayView<int> DT) => true;

        // ── ランの始まり (AutoRunner.RunOne → StartNewRun → 最初の航行の手まで・本物の記録の行 0 は最初の航行の 1 手の後) ──
        static int DoStart(ref RunSt s, ref DrvTabs t, int i)
        {
            int diff = t.Diff.Length > i ? t.Diff[i] : 0;
            int r = RunStart.Begin(ref s, t.master, t.RunIdx[i], i * 6 + t.DT[DTI.NodeDepthIdx + 0], diff, t.RT, t.RK, t.PT, t.TT, t.ML, UC(ref t, i));
            uint savedLockDepths = s.drv.diagLockDepths;
            s.drv = default; s.drv.started = 1; s.drv.navLayout = -1; s.drv.prevPhase = RunPhase.Title;
            s.drv.diagLockDepths = savedLockDepths;
            // AutoRunner.RebuildRunRng: イベントの同点割りの System.Random の種 (GameRng.Range(0, int.MaxValue, "autorun.eventTiebreak", runIndex))
            s.ev.tieSeed = SimKernel.Range(0, int.MaxValue, SimKernel.Draw(s.rng.salt, t.RK[GpuSim.RK.AutoRunEventTiebreak], t.RunIdx[i])); s.ev.tieDraws = 0;
            s.ev.ashRevisit = t.DT[DTI.AshRevisit]; s.ev.lastRes = -1;
            s.ev.obsEv = t.FAM[i * FamW + FamObs];   // 〈さびれた観測所〉の版 (ホストが記録の .obs から)
            if (r != 0) return Stop(ref s, SStart, r);
            return s.phase == RunPhase.MapNavigation ? ANav : Stop(ref s, SStart, 100 + s.phase);
        }

        // ── 層の地図の番号 → ML/NE の枠 ──
        static int Base(ref RunSt s) => s.map.layoutIdx * MLI.Stride;


        // =====================================================================
        //  航行の 1 手 (AutoRunner.DoNavigate → DoNavigateFree・NavBot.Step のダミーを本物の点の起動へ替えた版)
        // =====================================================================
        static int DoNav(ref RunSt s, ref DrvTabs t, int i)
        {
            s.ev.stuck = 0;   // DoNavigate: _eventStuckCount = 0
            if (s.map.layoutIdx < 0) return Stop(ref s, SUnported, UNoMap);
            NavSt ns = s.drv.nav;
            int ws = i * Nav.WSN, wd = i * Nav.WDN, wb = i * Nav.WBN;
            int b = Base(ref s), e = s.map.layoutIdx * Nav.E_Stride;
            if (s.drv.navLayout != s.map.layoutIdx)
            {
                NavBot.Begin(ref ns);
                Nav.BuildHd(t.ML, b, t.WB, wb);
                s.drv.navLayout = s.map.layoutIdx;
                s.drv.curNode = s.map.me;   // 層の頭の CurrentNode = 出発点 (前哨基地)
            }
            NavInputs(ref s, ref ns, ref t, i);
            int kind = NavStep(t.ML, t.NE, t.NF, t.WS, t.WD, t.WB, t.RT, t.DT, t.TT, b, e, ws, wd, wb, ref s, ref ns);
            s.drv.nav = ns;
            if (kind == 4) { s.drv.done = 1; s.drv.outcome = 3; return ANone; }   // Finish(Deadlock)
            if (kind == 0) return ANone;   // 回復だけ (起きない) ・囮罠を置けなかった
            return AMapEv;
        }

        /// <summary>NavSt の入力 (NavVerify では層の頭で固定した値・ランの通しでは手ごとに RunSt から作る)。</summary>
        internal static void NavInputs(ref RunSt s, ref NavSt ns, ref DrvTabs t, int i)
        {
            var DT = t.DT;
            ns.ord = s.currentFloor;
            ns.vane = RunStOps.Owns(ref s, DT[DTI.Vane]) ? 1 : 0;
            ns.weaponMats = s.weaponMaterials;
            int left = DT[DTI.ToilIdx] >= 0 ? RunStOps.GetTimedDebuff(ref s, DT[DTI.ToilIdx]) : 0;
            ns.toil0 = DT[DTI.ToilRewardless + (left < 0 ? 0 : left > 31 ? 31 : left)];
            ns.toilDown = DT[DTI.ToilDown];
            ns.floorHit = FloorMaxHit(ref s, t.EV);
            ns.lures = DT[DTI.LureCons] >= 0 ? RunStOps.GetCons(ref s, DT[DTI.LureCons]) : 0;
            ns.noPrune = DT[DTI.NoPrune];
            ns.act = s.tile.actMask;   // 使い切った点 (MapNode.activated・NavBot のダミーの ns.act の代わり)
            // StormEscalationPerFight: 戦闘の数 = 勝ちで溜まった分 ÷ 1 回の量
            double fights = 0.0;
            if (DT[DTI.PtsB] > 0) fights += (double)s.drv.instB / DT[DTI.PtsB];
            if (DT[DTI.PtsE] > 0) fights += (double)s.drv.instE / DT[DTI.PtsE];
            if (DT[DTI.PtsP] > 0) fights += (double)s.drv.instP / DT[DTI.PtsP];
            double escN = DT[DTI.PtsEsc] > 0 ? (double)s.drv.instEsc / DT[DTI.PtsEsc] : 0.0;
            ns.esc = fights > 0 ? escN / fights : 0.0;
            ns.fturnsN = FightTurns(ref s, ref t, i, 0);
            ns.fturnsE = FightTurns(ref s, ref t, i, 1);
            s.drv.nEsc = ns.esc; s.drv.nFN = ns.fturnsN; s.drv.nFE = ns.fturnsE; s.drv.nToil = ns.toil0; s.drv.nHit = ns.floorHit; s.drv.nDanger = FightBudgetDanger(ref s, DT, ns.floorHit);
        }

        /// <summary>AutoRunner.StormFightTurns: 同じ深さの戦闘を優先・無ければどの深さでも・それも無ければ 0。</summary>
        static double FightTurns(ref RunSt s, ref DrvTabs t, int i, int kind)
        {
            int o = i * 36 + kind * 18;
            double sumA = 0; int nA = 0;
            for (int d = 0; d < 9; d++) { sumA += t.FT[o + d * 2]; nA += t.FT[o + d * 2 + 1]; }
            int dd = s.depth < 0 ? 0 : s.depth > 8 ? 8 : s.depth;
            int nD = t.FT[o + dd * 2 + 1];
            if (nD > 0) return (double)t.FT[o + dd * 2] / nD;
            return nA > 0 ? sumA / nA : 0;
        }

        /// <summary>AutoRunner.EstimateFloorMaxHit (M1: 挑戦カード〈猛攻〉/〈強欲〉の戦闘外倍率を適用)。</summary>
        static int FloorMaxHit(ref RunSt s, ArrayView<int> EV)
        {
            int d = s.depth < 0 ? 0 : s.depth > 8 ? 8 : s.depth;
            int worst = EV[EV[EVI.O_Hit] + d];
            if (s.chal.diff != 0 && worst > 0)
                worst = FX.RoundEven(FX.Mul((float)worst, Chal.OutOfCombatAtkMul(ref s)));
            float ratio = Interop.IntAsFloat((uint)EV[EVI.K_BlockCredit]);
            if (ratio > 0f && worst > 0)
            {
                float avg = s.blockSeenCount > 0 ? FX.Div((float)s.blockSeenSum, (float)s.blockSeenCount) : 0f;
                int w = FX.RoundEven(FX.Sub((float)worst, FX.Mul(avg, ratio)));
                worst = w > 1 ? w : 1;
            }
            return worst;
        }

        /// <summary>AutoRunner.FightBudgetDanger。</summary>
        internal static float FightBudgetDanger(ref RunSt s, ArrayView<int> DT, int floorHit)
        {
            float lo = FB(DT, DTI.DangerFloorBits), hi = FB(DT, DTI.DangerCeilBits);
            if (s.pmax <= 0) return lo;
            float maxHp = s.pmax;
            float avg = s.fightCount > 0 ? FX.Div((float)s.fightDamageSum, (float)s.fightCount) : 0f;
            float budget = FX.Mul(avg, FB(DT, DTI.SafetyBits));
            float tail = floorHit;
            float v = FX.Div(budget > tail ? budget : tail, maxHp);
            return v < lo ? lo : v > hi ? hi : v;
        }

        /// <summary>Consumables.TryUseBestHeal (戦闘の外)。 消耗品の並びの順は数でしか持たないので、 同じ割合の品が 2 種類あれば順が違いうる (表では割合が全部違う)。</summary>
        internal static bool TryUseBestHeal(ref RunSt s, ArrayView<int> DT, float urgency)
        {
            if (s.pmax <= 0) return false;
            float ratio = FX.Div((float)s.php, (float)s.pmax);
            if (ratio > urgency || ratio >= 1f) return false;
            float missing = FX.Sub(1f, ratio);
            int bestCover = -1, bestAny = -1; float bestCoverR = 99f, bestAnyR = -1f;
            for (int c = 0; c < RunStOps.MaxCons; c++)
            {
                if (RunStOps.GetCons(ref s, c) <= 0) continue;
                float r = FB(DT, DTI.HealRatio + c);
                if (r <= 0f) continue;
                if (r >= missing && r < bestCoverR) { bestCover = c; bestCoverR = r; }
                if (r > bestAnyR) { bestAny = c; bestAnyR = r; }
            }
            int pick = bestCover >= 0 ? bestCover : bestAny;
            if (pick < 0) return false;
            // HealPct (戦闘の外): 満タンなら使えない
            if (s.php >= s.pmax) return false;
            float hm = s.chal.diff != 0 ? Chal.HealMul(s.chal.debT, s.chal.bufT, s.chal.sinBits) : FB(DT, DTI.HealMulBits);
            float pct = FX.Mul(FB(DT, DTI.HealRatio + pick), hm);
            int a = FX.Ceil(FX.Mul((float)s.pmax, pct));
            s.php = s.php + a < s.pmax ? s.php + a : s.pmax;
            RunStOps.AddCons(ref s, pick, -1);
            return true;
        }

        /// <summary>NavBot.Step の本物の版。 戻り値: 0 = 何もしない・1 = 1 歩・2 = 囮罠・3 = 測量 (どれも出来事は s.drv.ev)・4 = 行き詰まり (Finish(Deadlock))。</summary>
        static int NavStep(ArrayView<int> ML, ArrayView<int> NE, ArrayView<float> NF, ArrayView<int> WS, ArrayView<double> WD, ArrayView<byte> WB, ArrayView<int> RT, ArrayView<int> DT, ArrayView<int> TT,
            int b, int e, int ws, int wd, int wb, ref RunSt rs, ref NavSt ns)
        {
            int n = ML[b + MLI.NodeCount], goal = ML[b + MLI.Goal];
            int at = rs.map.me;
            if (!FreeMapGpu.Bit(ns.visited, at)) { ns.visited = FreeMapGpu.SetBit(ns.visited, at); ns.sinceProgress = 0; } else ns.sinceProgress++;
            // 係数 (perks) は前の操作の時のまま決める (本物は RunFreeMapOp の頭でだけ SetPerks・GameManager.FreeMap.cs:162)
            NavBotX.ObserveFoe(ML, WB, b, wb, ref rs, ref ns);
            Nav.PushTrail(ref ns, at);
            if (++ns.actions > 2 * NavBot.MaxActions) return 4;
            // ── 回復 (Consumables.TryUseBestHeal を危険度まで) ──
            int floorHit = ns.floorHit;
            float danger = FightBudgetDanger(ref rs, DT, floorHit);
            for (int g = 0; g < 32; g++) if (!TryUseBestHeal(ref rs, DT, danger)) break;
            rs.tile.bossNear = 0;
            bool hasFoeChase = rs.map.foeAlive != 0 && rs.map.foeMode == 2;

            SvSt sv = default;
            Nav.BuildSv(ML, NE, NF, WS, WB, b, e, ws, wb, ref rs, ref sv);
            int exitHopsAt = sv.active != 0 ? WS[ws + Nav.W_EXH + at] : Nav.Hd(WB, wb, at, goal);

            // ── 捕捉されている: 囮罠 ──
            int eta = NavBotX.EtaTurns(ML, b, ref rs, out int _);
            if (eta != Inf && eta <= 3 && !NavBotX.HasLureAt(ref rs, at) && ns.lures > 0)
            {
                // Consumables.Use(囮罠) → TryPlaceLure (航行中で戦闘中でない) → 消費
                RunStOps.AddCons(ref rs, DT[DTI.LureCons], -1);
                ns.lures--;
                TileRoom.SetPerks(ref rs.map, TileRoom.PerksOf(ref rs, RT, TT));
                rs.drv.ev = FreeMapGpu.PlaceLure(ML, b, ref rs);
                rs.map.rev0 |= rs.map.knownMask;
                return 2;
            }

            bool surveyAffordable = !FreeMapGpu.Bit(ns.surveyAt, at) && Nav.CanSurveySafely(ML, b, ref rs);
            int target = -1;
            bool full = rs.provision >= rs.provisionCap;
            int exitStormHp = sv.active != 0 ? NavBotX.StormExitHp(ML, WS, WB, b, ws, wb, ref sv, at) : 0;
            int baseStormHp = Nav.StormHpAt(ML[b + MLI.Floor]);
            int exitSandExtra = (sv.sandActive != 0 && exitHopsAt != Inf && exitStormHp > 0)
                ? FX.Ceil(FX.Div((float)exitStormHp, (float)(baseStormHp > 1 ? baseStormHp : 1))) * FreeMapParams.StormSandSupply
                : 0;
            bool exitOk = exitHopsAt != Inf
                && (exitStormHp <= 0 || rs.php > exitStormHp)
                && NavBotX.NavSupply(ref rs) + NavBotX.HpWalkStepsAfterStorm(ML, b, ref rs, exitStormHp) >= exitHopsAt * FreeMapParams.MoveSupply + exitSandExtra + 1;
            int toGoalAt = sv.active != 0 ? WS[ws + Nav.W_EXH + at] : Nav.Hd(WB, wb, goal, at);
            int refuel = full ? NavBotX.NearestRefuel(ML, WS, WB, b, ws, wb, ref rs, ref ns, at, at, true, ref sv, toGoalAt)
                              : NavBotX.NearestRefuel(ML, WS, WB, b, ws, wb, ref rs, ref ns, at, at, false, ref sv, Inf);
            int refuelNeed = refuel >= 0 ? Nav.SupplyOnPath(ML, WB, b, wb, ref sv, at, refuel, Nav.Hd(WB, wb, at, refuel)) : Inf;
            bool refuelOk = refuel >= 0 && refuelNeed != Inf && NavBotX.NavSupply(ref rs) >= refuelNeed;
            bool survey = false;
            if (refuel < 0 && surveyAffordable && !hasFoeChase && rs.coins >= FreeMapParams.ProvisionPrice && ns.actions <= NavBot.MaxActions)
            {
                int unknown = 0;
                for (int k = 0; k < n; k++)
                {
                    int h = Nav.Hd(WB, wb, at, k);
                    if (!NavBotX.Revealed(ref rs, k) && h != Inf && h <= FreeMapParams.SurveyRange) unknown++;
                }
                if (unknown >= 2 && rs.map.dead == 0 && rs.map.contact == 0) survey = true;
            }
            bool toExit = false;
            if (!survey)
            {
                toExit = ns.actions > NavBot.MaxActions || exitHopsAt == Inf || (!exitOk && !refuelOk);
                if (!toExit && !exitOk && refuelOk) target = refuel;
                else if (!toExit)
                {
                    int m = Nav.MacroTarget(ML, NE, NF, WS, WD, WB, b, e, ws, wd, wb, ref rs, ref ns, ref sv, at, out float bestM);
                    target = m;
                    if (target < 0) toExit = true;
                }
                if (toExit)
                {
                    if (sv.active == 0) { target = goal; rs.tile.bossNear = 1; }
                    else
                    {
                        target = sv.boss >= 0 ? sv.boss : Nav.SearchTarget(ML, WS, WB, b, ws, wb, ref sv, at);
                        if (target < 0) target = goal;
                        rs.tile.bossNear = sv.boss >= 0 ? 1 : 0;
                    }
                }
                // S4: 次に向かう点の戦闘名が分からず、 近ければ測量してから決める
                if (!toExit && target >= 0 && ns.actions <= NavBot.MaxActions && Nav.Hd(WB, wb, at, target) <= FreeMapParams.SurveyRange && surveyAffordable && !hasFoeChase)
                {
                    int tt = FreeMapGpu.NodeType(ML, b, target);
                    bool tEnc = FreeMapGpu.Bit(rs.map.scoutedMask, target) || (target == goal && tt == (int)TileType.Boss);   // GameManager.Floor.cs:260 (boss.encounterRevealed = true)
                    bool unknownFight = !tEnc && (!NavBotX.Revealed(ref rs, target) || tt == (int)TileType.Battle || tt == (int)TileType.EliteBattle);
                    if (unknownFight && rs.map.dead == 0 && rs.map.contact == 0) survey = true;
                }
            }
            if (survey)
            {
                TileRoom.SetPerks(ref rs.map, TileRoom.PerksOf(ref rs, RT, TT));
                rs.drv.ev = FreeMapGpu.Survey(ML, b, ref rs, RT);
                rs.map.rev0 |= rs.map.knownMask;
                ns.surveyAt = FreeMapGpu.SetBit(ns.surveyAt, at);
                return 3;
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
            if (ns.actions <= NavBot.MaxActions && ns.stallLockTarget < 0)
            {
                hop = NavBotX.TerritoryAwareStep(ML, WS, WB, b, ws, wb, ref rs, ref ns, ref sv, at, target, hop);
                if (ns.detourTarget < 0 && stalled && rs.map.foeAlive != 0)
                {
                    ns.detourTarget = (target >= 0 && target != at) ? target : goal;
                    ns.sinceProgress = 0;
                }
                if (ns.detourTarget >= 0)
                {
                    int dd = NavBotX.DetourStep(ML, WS, WB, b, ws, wb, ref rs, ref ns, at, ns.detourTarget);
                    if (dd >= 0) hop = dd;
                    else hop = sv.active != 0 ? Nav.StormStep(ML, WS, WD, WB, b, ws, wd, wb, ref sv, at, ns.detourTarget) : Nav.NextStep(ML, WB, b, wb, at, ns.detourTarget);
                }
                else hop = NavBotX.AvoidFoeStep(ML, WB, b, wb, ref rs, ref ns, at, target, hop);
            }
            if (hop < 0 || hop == at || !FreeMapGpu.HasRoad(ML, b, at, hop) || rs.map.dead != 0 || rs.map.contact != 0) return 4;
            ns.prevNode = at;
            ns.lastTarget = toExit ? -1 : target;
            TileRoom.SetPerks(ref rs.map, TileRoom.PerksOf(ref rs, RT, TT));
            rs.drv.ev = FreeMapGpu.MoveTo(ML, b, ref rs, hop, RT);
            rs.map.rev0 |= rs.map.knownMask;   // MapManager.SyncFreeKnowledge
            return 1;
        }


        // =====================================================================
        //  地図の操作の出来事 (GameManager.HandleFreeMapEvent・NavOnly でない枝)
        // =====================================================================
        static int DoMapEvent(ref RunSt s, ref DrvTabs t, int i)
        {
            int ev = s.drv.ev; s.drv.ev = 0;
            if ((ev & (int)FreeMapEvent.Died) != 0) { s.isRunActive = 0; s.phase = RunPhase.GameOver; return ANone; }
            if ((ev & (int)FreeMapEvent.FamiliarContact) != 0) { s.drv.arg = KFamiliar; s.phase = RunPhase.Combat; return ACombat; }
            if ((ev & (int)FreeMapEvent.Caught) != 0) { s.drv.arg = KPursuer; s.phase = RunPhase.Combat; return ACombat; }
            if ((ev & (int)FreeMapEvent.Arrived) != 0) { s.drv.arg = s.map.lastArrived; return AArrive; }
            return ANone;
        }

        // ── 着いた点の起動 (GameManager.ActivateArrival → TileRoom.Arrive) ──
        static int DoArrive(ref RunSt s, ref DrvTabs t, int i)
        {
            s.drv.curNode = s.drv.arg;   // MapManager.NoteFreeArrival
            int r = TileRoom.Arrive(ref s, s.drv.arg, t.RT, t.RK, t.PT, t.TT, t.ML, UC(ref t, i));
            if (r == 0) return ANone;
            if (r == TileRoom.HCombat) { s.drv.arg = KNode; return ACombat; }
            if (r == TileRoom.HShop) return AOpenShop;
            if (r == TileRoom.HEvent) { s.drv.arg = 0; return AEvBegin; }
            if (r == TileRoom.HAshBase) { s.drv.arg = 1; return AEvBegin; }
            return Stop(ref s, STile, r);
        }

        // ── 小部屋の 1 手 (休憩・宝・罠・交換・門・層の終わり・裂け目) ──
        static int DoTile(ref RunSt s, ref DrvTabs t, int i)
        {
            int next = -1;
            if (s.phase == RunPhase.FloorClear)
            {
                int nf = s.currentFloor + 1;
                int nd = RunFlow.DepthOf(nf);
                int di = nd >= 0 && nd <= 8 ? t.DT[DTI.NodeDepthIdx + nd] : -1;
                if (di >= 0) next = i * 6 + di;
            }
            if (s.phase == RunPhase.FloorClear && RunFlow.DepthOf(s.currentFloor + 1) == 8 && s.depth < t.TT[TTI.MaxFloor]) return Depth8(ref s, ref t);
            int r = TileRoom.Step(ref s, next, t.RT, t.RK, t.PT, t.TT, t.ML, UC(ref t, i));
            if (r == 0) return ANone;
            if (r == TileRoom.HPursuer) { s.drv.arg = s.map.contact == 2 ? KFamiliar : KPursuer; return ACombat; }   // 休憩の「多めに休む」で捕まった (contact 2 = 使い魔)
            return Stop(ref s, STile, r);
        }

        /// <summary>ConfirmFloorClear → EnterFloor (深さ 8 = Null Point: 前哨基地の回復・物資は無い・地図を挟まずヴェスカ戦へ・MoveToNode(bossNodeId))。</summary>
        static int Depth8(ref RunSt s, ref DrvTabs t)
        {
            var RT = t.RT; var TT = t.TT;
            Chal.ApplyFloorToll(ref s);
            s.currentFloor++;
            s.depth = RunFlow.DepthOf(s.currentFloor);
            s.bossDefeated = 0;
            if (s.depth >= 7 && TT[TTI.ToilIdx] >= 0) RunStOps.SetTimedDebuff(ref s, TT[TTI.ToilIdx], 0);
            s.tilesThisFloor = 0;
            if (s.depth > TT[TTI.FarmFloor] && s.php < s.pmax) Chal.ApplyEntryHeal(ref s);
            if (RunStOps.Owns(ref s, RT[RTI.ID_GoldWax])) RunFlow.AddCoins(ref s, RT[RTI.C_RoadMoneyGold]);
            s.layerNormalFights = 0;
            s.map = default; s.map.layoutIdx = -1; s.map.floor = -1; s.map.me = -1;
            s.tile.actMask = 0UL;
            int fmOff = RT[RTI.O_FloorMod] + s.depth * RTI.FloorModStride;
            int maxHpFlat = RT[fmOff + RTI.FM_MaxHpFlat], maxHpBonus = RT[fmOff + RTI.FM_MaxHpBonus];
            if (maxHpFlat != 0) { s.pmax += maxHpFlat; s.php = s.pmax; }
            if (maxHpBonus != 0) { s.pmax += maxHpBonus; if (s.pmax < 1) s.pmax = 1; if (s.php > s.pmax) s.php = s.pmax; }
            s.phase = RunPhase.Combat;
            s.drv.arg = KBoss8;
            return ACombat;
        }

        // =====================================================================
        //  イベント (GameManager.BeginEventEncounter / AutoRunner.DoEvent / ConfirmEventEncounter → PassEventTurns)
        // =====================================================================
        static int DoEvBegin(ref RunSt s, ref DrvTabs t)
        {
            EvMap m = EvMapOf(ref s, ref t);
            int r = EventRoom.Begin(ref s, m, s.drv.arg != 0, t.RT, t.ET, t.EV, t.RK);
            FlushEvInst(ref s, ref t);
            if (r == EventRoom.SBoss) { s.ev.stop = 0; return ABoss; }
            if (r != 0) return Stop(ref s, SEvent, r);
            return ANone;
        }

        static int DoEv(ref RunSt s, ref DrvTabs t, int i)
        {
            EvMap m = EvMapOf(ref s, ref t);
            bool evWin = s.phase == RunPhase.BattleResult && s.post.stop == PostCombat.SEventWin;
            int instB0 = s.drv.instB;
            bool vaneHit = evWin && (s.post.ctx & PostCombat.CInstMode) != 0 && (s.post.ctx & PostCombat.CVaneStorm) != 0 && RunStOps.Owns(ref s, t.EV[EVI.K_Vane]);
            int r = EventRoom.Step(ref s, m, t.RT, t.ET, t.EV, t.RK, t.PT, t.ST, UC(ref t, i));
            if (r == EventRoom.SBoss) { s.ev.stop = 0; FlushEvInst(ref s, ref t); return ABoss; }
            if (r != 0) return Stop(ref s, SEvent, r);
            if (evWin && s.map.layoutIdx >= 0)
            {
                // GameManager.AddBattleWinInstability: 勝ちの +pts → 〈嵐読みの風見鶏〉の −VaneCalm を順に適用 (Phase 3 跨ぎの Goal 公開・0 下限クランプを 1-bit 一致させる)
                int b = Base(ref s);
                int winAdd = s.drv.instB - instB0;
                if (winAdd > 0) { FreeMapGpu.AddInstability(t.ML, b, ref s.map, winAdd); s.ev.instPts -= winAdd; }
                if (vaneHit) { int vc = t.EV[EVI.K_VaneCalm]; FreeMapGpu.AddInstability(t.ML, b, ref s.map, -vc); s.ev.instPts += vc; }
            }
            return AEvAfter;
        }

        static void FlushEvInst(ref RunSt s, ref DrvTabs t)
        {
            if (s.ev.instPts != 0 && s.map.layoutIdx >= 0) FreeMapGpu.AddInstability(t.ML, Base(ref s), ref s.map, s.ev.instPts);
            s.ev.instPts = 0;
        }

        static int DoEvAfter(ref RunSt s, ref DrvTabs t, int i)
        {
            FlushEvInst(ref s, ref t);
            if (s.phase == RunPhase.Combat) { s.drv.arg = KEvent; return ACombat; }
            if (s.phase != RunPhase.MapNavigation) return ANone;
            // PassEventTurns: 航行の効果 → ターン
            int n = s.ev.pendTurns; s.ev.pendTurns = 0;
            if (s.map.layoutIdx < 0) { s.ev.nav0 = -1; s.ev.nav1 = -1; return ANone; }
            int b = Base(ref s);
            for (int q = 0; q < 2; q++)   // 航行の効果は 1 つずつ RunFreeMapOp (SetPerks → 操作 → SyncFreeKnowledge・GameManager.Events.cs:256)
            {
                int ch = q == 0 ? s.ev.nav0 : s.ev.nav1;
                if (ch < 0) continue;
                int nr = ApplyEventNav(ref s, ref t, b, ch); if (nr != 0) { s.ev.stopTy = nr; return Stop(ref s, SUnported, UNavEffect); }
            }
            s.ev.nav0 = -1; s.ev.nav1 = -1;
            if (n <= 0) return ANone;
            TileRoom.SetPerks(ref s.map, TileRoom.PerksOf(ref s, t.RT, t.TT));   // ターンの RunFreeMapOp (GameManager.Events.cs:251)
            if (t.ML[b + MLI.Storm] != 0 && (s.map.dead != 0 || s.map.contact != 0)) return ANone;
            // FreeMapSim.PassEventTurns: 嵐待機HP (不安定化加算前の InStorm) → 不安定化 (イベントのターン) → ターン
            int instAdd = t.ML[b + MLI.Storm] != 0 ? t.DT[DTI.PtsEvTurn] * n : 0;
            int ev = FreeMapGpu.PassTurnsExternalEx(t.ML, b, ref s, n, instAdd, t.RT);
            s.map.rev0 |= s.map.knownMask;
            s.drv.ev = ev;
            return AMapEv;
        }

        /// <summary>GameManager.ApplyEventNav: 選んだ選択肢の航行の効果 (確率の枝の中の航行の効果・前線は移していない = false)。 どれもターンを使わず点は起動しない。</summary>
        static int ApplyEventNav(ref RunSt s, ref DrvTabs t, int b, int ch)
        {
            var ET = t.ET; var ML = t.ML;
            int co = ET[ETI.O_Choices] + ch * ETI.ChStride;
            int eOff = ET[co + ETI.CH_EffOff], eCnt = ET[co + ETI.CH_EffCnt];
            for (int k = 0; k < eCnt; k++)
            {
                int eo = ET[ETI.O_Effects] + (eOff + k) * ETI.EffStride;
                if ((ET[eo + ETI.EF_Flags] & ETI.EfF_PostCombat) != 0) continue;
                int ty = ET[eo + ETI.EF_Type], amt = ET[eo + ETI.EF_Amount];
                if (ty == EventGpu.ET_Probability || ty == EventGpu.ET_DieRoll)
                {
                    int bOff = ET[eo + ETI.EF_BrOff], bCnt = ET[eo + ETI.EF_BrCnt];
                    for (int bi = 0; bi < bCnt; bi++)
                    {
                        int bo = ET[ETI.O_Branches] + (bOff + bi) * ETI.BrStride;
                        for (int q = 0; q < ET[bo + ETI.BR_EffCnt]; q++)
                        {
                            int t2 = ET[ET[ETI.O_Effects] + (ET[bo + ETI.BR_EffOff] + q) * ETI.EffStride + ETI.EF_Type];
                            if (t2 >= EventGpu.ET_RevealMap && t2 <= EventGpu.ET_ShiftFront) return 100 + t2;   // 枝の中の航行の効果 (どの枝を引いたかを持っていない)
                        }
                    }
                    continue;
                }
                if (ty < EventGpu.ET_RevealMap || ty > EventGpu.ET_ShiftFront) continue;
                TileRoom.SetPerks(ref s.map, TileRoom.PerksOf(ref s, t.RT, t.TT));   // RunFreeMapOp の頭 (量が 0 の効果も操作は通る)
                int rr = ApplyEventNavOne(ref s, ref t, b, ty, amt);
                s.map.rev0 |= s.map.knownMask;   // RunFreeMapOp の SyncFreeKnowledge
                if (rr != 0) return rr;
            }
            return 0;
        }

        static int ApplyEventNavOne(ref RunSt s, ref DrvTabs t, int b, int ty, int amt)
        {
            var ML = t.ML;
            {
                int n = s.map.nodeCount;
                if (ty == EventGpu.ET_RevealMap || ty == EventGpu.ET_RevealEnc)
                {
                    if (amt <= 0) return 0;
                    Bytes56 d = default; FreeMapGpu.HopsFrom(ML, b, s.map.me, ref d);
                    for (int i = 0; i < n; i++)
                    {
                        if (Bytes56.Get(ref d, i) > amt) continue;
                        s.map.knownMask = FreeMapGpu.SetBit(s.map.knownMask, i);
                        if (ty == EventGpu.ET_RevealEnc) s.map.scoutedMask = FreeMapGpu.SetBit(s.map.scoutedMask, i);
                    }
                }
                else if (ty == EventGpu.ET_RevealSup)
                {
                    for (int i = 0; i < n; i++)
                    {
                        int nt = FreeMapGpu.NodeType(ML, b, i);
                        if (nt != (int)TileType.Shop && nt != (int)TileType.Rest) continue;
                        s.map.knownMask = FreeMapGpu.SetBit(s.map.knownMask, i); s.map.scoutedMask = FreeMapGpu.SetBit(s.map.scoutedMask, i);
                    }
                }
                else if (ty == EventGpu.ET_ShakeOff)
                {
                    if (s.map.foeAlive == 0) return 0;
                    s.map.foeMode = 0; s.map.lose = 0; s.map.chaseTurns = 0; s.map.alertLure = -1;
                    if (s.map.chaseRest < FreeMapParams.ChaseRest) s.map.chaseRest = FreeMapParams.ChaseRest;
                    ulong np = 0, nt = 0; int w = 0, hm = 0;
                    for (int i = 0; i < s.map.famCount; i++)
                    {
                        if ((s.map.famHoundMask & (1 << i)) == 0) continue;   // 放たれた使い魔は消える・猟犬は本体の元へ
                        np = FreeMapGpu.SetByte8(np, w, s.map.foeNode); nt = FreeMapGpu.SetByte8(nt, w, 255); hm |= 1 << w; w++;
                    }
                    s.map.famPos = np; s.map.famTgt = nt; s.map.famHoundMask = hm; s.map.famCount = w;
                }
                else if (ty == EventGpu.ET_PushPursuer)
                {
                    if (s.map.foeAlive == 0 || amt <= 0) return 0;
                    Bytes56 d = default; FreeMapGpu.HopsFrom(ML, b, s.map.me, ref d);
                    ulong terr = FreeMapGpu.TerrMask(ML, b);
                    bool leash = FreeMapGpu.Bit(terr, s.map.foeNode);
                    for (int st = 0; st < amt; st++)
                    {
                        int best = s.map.foeNode;
                        int deg = FreeMapGpu.Deg(ML, b, s.map.foeNode);
                        for (int a = 0; a < deg; a++)
                        {
                            int v = FreeMapGpu.Adj(ML, b, s.map.foeNode, a);
                            int dv = Bytes56.Get(ref d, v);
                            if (dv != 255 && dv > Bytes56.Get(ref d, best) && (!leash || FreeMapGpu.Bit(terr, v))) best = v;
                        }
                        if (best == s.map.foeNode) break;
                        s.map.foeNode = best;
                    }
                    for (int i = 0; i < s.map.famCount; i++) if ((s.map.famHoundMask & (1 << i)) != 0) s.map.famPos = FreeMapGpu.SetByte8(s.map.famPos, i, s.map.foeNode);
                }
                else if (ty == EventGpu.ET_PullPursuer)
                {
                    if (s.map.foeAlive == 0 || amt <= 0) return 0;
                    for (int st = 0; st < amt; st++)
                    {
                        int nx = FreeMapGpu.FoeStepToward(ML, b, s.map.foeNode, s.map.me);
                        if (nx == s.map.foeNode || nx == s.map.me) break;
                        s.map.foeNode = nx;
                    }
                }
                else if (ty == EventGpu.ET_Shortcut) { if (amt > 0) s.map.freeMovesLeft += amt; }
                else if (ty == EventGpu.ET_ShiftFront)
                {
                    // FreeMapSim.ShiftFront: 嵐の層 (不安定化の時計) = 累計 ±N (AddInstability(Shift, N)・0 未満にしない)。 嵐でない天候の層の前線は移していない
                    if (ML[b + MLI.Storm] != 0) { if (amt != 0) FreeMapGpu.AddInstability(ML, b, ref s.map, amt); }
                    else if (ML[b + MLI.Weather] != (int)WeatherKind.None && amt != 0) return ty;
                }
                else return ty;
            }
            return 0;
        }

        /// <summary>イベントの地図の事実 (EventRoomRef.Tag の GPU 版)。</summary>
        static EvMap EvMapOf(ref RunSt s, ref DrvTabs t)
        {
            EvMap m = default;
            if (s.map.layoutIdx < 0) return m;
            var ML = t.ML; int b = Base(ref s);
            int f = EventRoom.MMap | EventRoom.MFrontNegInf;
            if (s.map.foeAlive != 0) f |= EventRoom.MFoe;
            int eta = NavBotX.EtaTurns(ML, b, ref s, out int who);
            if (eta != Inf) { f |= EventRoom.MEta; m.etaTurns = eta; m.etaWho = who; }
            if (!FreeMapGpu.Bit(FreeMapGpu.TerrMask(ML, b), s.map.me)) f |= EventRoom.MOutside;   // Leashed && !InTerritory(Me) (追跡者が倒れていても縄張りは残る・本物の記録)
            bool storm = ML[b + MLI.Storm] != 0;
            if (storm) f |= EventRoom.MStorm | EventRoom.MInstMode;
            if (FreeMapGpu.InStormNow(ML, b, ref s.map, s.map.me)) f |= EventRoom.MInStorm;
            if (ML[b + MLI.Weather] != (int)WeatherKind.None) f |= EventRoom.MWeather;
            int n = s.map.nodeCount, kn = 0;
            for (int k = 0; k < n; k++) if (FreeMapGpu.Bit(s.map.knownMask, k)) kn++;
            if ((n > 0 ? (double)kn / n : 1.0) < (double)FB(t.DT, DTI.MapLowBits)) f |= EventRoom.MMapLow;
            m.flags = f;
            Bytes56 d = default; FreeMapGpu.HopsFrom(ML, b, s.map.me, ref d);
            int hf = s.map.foeNode >= 0 && s.map.foeNode < n ? Bytes56.Get(ref d, s.map.foeNode) : 255;
            m.hopsFoe = hf == 255 ? Inf : hf;
            Bytes56 g = default; FreeMapGpu.HopsFrom(ML, b, ML[b + MLI.Goal], ref g);
            int tg = Bytes56.Get(ref g, s.map.me); m.toGoal = tg == 255 ? Inf : tg;
            ulong rv = 0, sc = 0;
            for (int rg = 1; rg <= 8; rg++)
            {
                int fk = 0, fs = 0;
                for (int k = 0; k < n; k++) { int dk = Bytes56.Get(ref d, k); if (dk <= rg && !FreeMapGpu.Bit(s.map.knownMask, k)) fk++; if (dk <= rg && !FreeMapGpu.Bit(s.map.scoutedMask, k)) fs++; }
                rv |= (ulong)(uint)(fk > 255 ? 255 : fk) << ((rg - 1) * 8); sc |= (ulong)(uint)(fs > 255 ? 255 : fs) << ((rg - 1) * 8);
            }
            m.reveal = rv; m.scout = sc;
            for (int k = 0; k < n; k++)
            {
                int ty = FreeMapGpu.NodeType(ML, b, k);
                if (!FreeMapGpu.Bit(s.map.doneMask, k) && !FreeMapGpu.Bit(s.map.knownMask, k) && (ty == (int)TileType.Shop || ty == (int)TileType.Rest)) m.supplies++;
            }
            s.drv.evm = m;
            return m;
        }

        // =====================================================================
        //  戦闘を始める (StartBattleTile / StartBossTile / StartEventCombat / BeginPursuerFight / StartFamiliarFight)
        // =====================================================================
        static int DoCombatStart(ref RunSt s, ref DrvTabs t, int i)
        {
            int kind = s.drv.arg;
            var DT = t.DT;
            bool hasMap = s.map.layoutIdx >= 0;
            int b = hasMap ? Base(ref s) : 0;
            int di = s.depth >= 0 && s.depth <= 8 ? DT[DTI.NodeDepthIdx + s.depth] : -1;
            int e1 = 0, e2 = 0; float encMul = 1f;
            int me = hasMap ? s.map.me : -1;
            int cur = s.drv.curNode >= 0 && s.drv.curNode < s.map.nodeCount ? s.drv.curNode : me;
            int nodeTy = hasMap && cur >= 0 ? FreeMapGpu.NodeType(t.ML, b, cur) : -1;   // 追跡者・使い魔・イベントの戦闘の点の種類は CurrentNode (最後に起動した点)
            s.drv.inPursuer = 0; s.drv.inFamiliar = 0;
            if (kind == KNode)
            {
                int j = s.tile.enc >= 0 ? s.tile.enc : me;
                if (!hasMap || j < 0 || di < 0) return Stop(ref s, SUnported, UNoMap);
                long o = ((long)(i * 6 + di) * 50 + j) * 3;
                e1 = t.NEC[o]; e2 = t.NEC[o + 1]; encMul = Interop.IntAsFloat((uint)t.NEC[o + 2]);
                nodeTy = FreeMapGpu.NodeType(t.ML, b, j);
                if (nodeTy == (int)TileType.Boss && s.depth == 5 && RunStOps.Owns(ref s, DT[DTI.Rapier])) e1 = DT[DTI.Hidden5];   // 5 層の裏ボス
            }
            else if (kind == KEvent)
            {
                int en = s.ev.enemy - 1;
                e1 = en >= 0 && en < 256 ? DT[DTI.EvEnemy + en] : 0;
            }
            else if (kind == KFamiliar)
            {
                s.drv.familiarN++; s.drv.inFamiliar = 1;
                int k = s.drv.familiarN - 1; if (k >= FamPerFloor) k = FamPerFloor - 1;
                e1 = di >= 0 ? t.FAM[i * FamW + di * FamPerFloor + k] : 0;
            }
            else if (kind == KBoss8) { e1 = t.FAM[i * FamW + FamBoss8]; nodeTy = (int)TileType.Boss; }
            else
            {
                s.drv.pursuerN++; s.drv.inPursuer = 1;
                // BuildPursuerEnemy: その層の精鋭の写し × 性質 (表のキー CmbVerify.PursuerKey・ホストが (ラン, 深さ, 回数) で前もって引く)。 〈追っ手殺しの刃〉なら 2 体目なし
                int k = s.drv.pursuerN - 1; if (k >= PursPerFloor) k = PursPerFloor - 1;
                if (di >= 0) { int po = i * FamW + FamPurs + (di * PursPerFloor + k) * 2; e1 = t.FAM[po]; e2 = t.FAM[po + 1]; }
                // 〈追っ手殺しの刃〉→〈狩人の誓約剣〉(2026-12-11): 追跡者連戦無効は撤去済み
                s.cmb.pursuerProfile = di >= 0 ? t.FAM[i * FamW + FamPProf + di] : 0; s.cmb.pursuerFight = s.drv.pursuerN;
            }
            if (e1 <= 0) return Stop(ref s, SUnported, UEnemy);
            s.cmb.enemy1 = e1; s.cmb.enemy2 = e2;
            s.cmb.nodeType = (kind == KPursuer || kind == KFamiliar) ? (int)TileType.Battle : nodeTy;   // P1-19: 非タイル特殊戦は現在マスの Elite/Boss 種別を継承しない
            s.cmb.stormPhase = hasMap ? FreeMapGpu.StormPhase(t.ML, b, ref s.map) : 0;
            s.cmb.inStorm = hasMap && FreeMapGpu.InStormNow(t.ML, b, ref s.map, me) ? 1 : 0;
            s.cmb.pursuer = kind == KPursuer ? 1 : 0;
            s.cmb.fleeAllowed = kind == KNode ? (nodeTy == (int)TileType.Boss ? 0 : 1) : kind == KEvent ? 0 : 1;
            int d9 = s.depth < 0 ? 0 : s.depth > 8 ? 8 : s.depth;
            s.cmb.fmDiceMax = DT[DTI.FMDice + d9];
            s.cmb.runIndex = t.RunIdx[i];
            s.cmb.tacLayerBoss = 1; s.cmb.tacShopAhead = 0;
            if (hasMap)
            {
                int gty = FreeMapGpu.NodeType(t.ML, b, t.ML[b + MLI.Goal]);
                s.cmb.tacLayerBoss = gty == (int)TileType.Boss || gty == (int)TileType.Gate ? 1 : 0;   // AutoRunner.LayerHasBoss
                for (int q = 0; q < s.map.nodeCount; q++)
                    if (FreeMapGpu.NodeType(t.ML, b, q) == (int)TileType.Shop && !FreeMapGpu.Bit(s.tile.actMask, q) && NavBotX.Revealed(ref s, q)) { s.cmb.tacShopAhead = 1; break; }
            }
            s.cmb.fmDefeat = DT[DTI.FM + d9 * 4]; s.cmb.fmSelf = DT[DTI.FM + d9 * 4 + 1]; s.cmb.fmEnemyHeal = DT[DTI.FM + d9 * 4 + 2]; s.cmb.fmCritBits = DT[DTI.FM + d9 * 4 + 3];
            // 戦闘の後の場の情報 (PostRef.Tag の GPU 版・CInStorm は戦闘の終わりに)
            int c = 0;
            if (hasMap || kind == KBoss8) c |= PostCombat.CNode;
            if (kind == KEvent) c |= PostCombat.CEvent;
            if (kind == KPursuer) c |= PostCombat.CPursuer;
            if (kind == KFamiliar) c |= PostCombat.CFamiliar;
            if (hasMap && t.ML[b + MLI.Storm] != 0) c |= PostCombat.CInstMode;
            int ef = e1 - 1 < 256 ? DT[DTI.EnemyFlags + e1 - 1] : 0;
            if (kind != KPursuer)
            {
                if ((ef & DTI.EF_Ash) != 0) c |= PostCombat.CAshKing;
                if ((ef & DTI.EF_Hidden5) != 0) c |= PostCombat.CHidden5;
                if ((ef & DTI.EF_Layer7) != 0) c |= PostCombat.CLayer7 | PostCombat.CL7Lose;
            }
            s.drv.pcx.ctx = c; s.drv.pcx.nodeType = nodeTy; s.drv.pcx.effType = nodeTy;
            s.drv.pcx.encMulBits = (int)Interop.FloatAsInt(encMul); s.drv.pcx.enemyId = e1;
            // TimedEffectManager.OnCombatStart (StartCombatInternal): 戦闘の頭の行は 1 減った後。 戦闘のカーネルには前の値を渡す (cmb.preT* に控えて Step の後で戻す)
            s.cmb.preTBuff0 = s.tBuff0; s.cmb.preTBuff1 = s.tBuff1; s.cmb.preTDebuff0 = s.tDebuff0; s.cmb.preTDebuff1 = s.tDebuff1;
            // 〈行商人の見本箱〉の OnBattleStart (GoldEffects.cs:124-130): 消耗品が 0 なら銀の戦術の消耗品を 1 つ借りる (戦闘の頭の行は借りた後)
            s.drv.sbLent = 0;
            if (RunStOps.Owns(ref s, t.RT[RTI.ID_LinkSampleBox]) && (s.cons0 | s.cons1 | s.cons2 | s.cons3) == 0UL && DT[DTI.SampleN] > 0)
            {
                int cid = DT[DTI.SamplePool + RunRng.Range(ref s.rng, t.RK, RK.LinkSampleBox, 0, DT[DTI.SampleN])];
                RunStOps.AddCons(ref s, cid, 1); s.drv.sbLent = cid + 1;
            }
            for (int slot = 0; slot < s.drv.tbCnt; slot++)   // バフは列挙の順 (枠の順) に減らして 0 で消す (消す順が空きの積みの順)
            {
                int q = TbOrder.KindAt(ref s, slot);
                if (q >= 0 && DT[DTI.TimedStart + q] != 0) { int v = RunStOps.GetTimedBuff(ref s, q); RunStOps.SetTimedBuff(ref s, q, v - 1); if (v - 1 <= 0) TbOrder.Free(ref s, q); }
            }
            for (int q = 0; q < 16; q++)
                if (DT[DTI.TimedStart + 16 + q] != 0) { int v = RunStOps.GetTimedDebuff(ref s, q); if (v > 0) RunStOps.SetTimedDebuff(ref s, q, v - 1); }
            {   // 〈時の凝視〉が〈星の加護〉より時限バフの表の前 (CxBridge.TimedBits の gazeFirst・OnCombatStart の前の表)
                int ks = DT[DTI.StarIdx], kg = DT[DTI.GazeIdx];
                s.cmb.gazeFirst = ks >= 0 && kg >= 0 && RunStOps.GetByte16(s.cmb.preTBuff0, s.cmb.preTBuff1, ks) > 0 && RunStOps.GetByte16(s.cmb.preTBuff0, s.cmb.preTBuff1, kg) > 0
                    && TbOrder.Slot(ref s, kg) < TbOrder.Slot(ref s, ks) ? 1 : 0;
            }
            s.phase = RunPhase.Combat;
            s.drv.cmb = 1;
            return ANone;
        }

        // =====================================================================
        //  戦闘の後 (HandleCombatEnd → ConfirmBattleResult → 報酬)
        // =====================================================================
        static int DoPost(ref RunSt s, ref DrvTabs t, int i)
        {
            bool hasMap = s.map.layoutIdx >= 0;
            int b = hasMap ? Base(ref s) : -1;
            PostCombatOut co = default;
            if (s.phase == RunPhase.Combat)
            {
                bool boss = (t.DT[DTI.EnemyFlags + (s.cmb.enemy1 - 1 < 256 && s.cmb.enemy1 > 0 ? s.cmb.enemy1 - 1 : 0)] & DTI.EF_Boss) != 0 && s.drv.inPursuer == 0;
                // 戦闘の中のエスカレーションの不安定化 (NoteEscalationRise・ボス戦は溜めない・戦闘中に加算済みなので CombatEnd 行の前)
                if (hasMap && !boss && t.ML[b + MLI.Storm] != 0 && s.map.dead == 0)
                {
                    int rises = s.drv.coEscRises;
                    if (rises > 0)
                    {
                        int i0 = s.map.instability;
                        FreeMapGpu.AddInstability(t.ML, b, ref s.map, rises * t.DT[DTI.PtsEsc]);
                        s.drv.instEsc += s.map.instability - i0;
                    }
                }
                // 擬似の行 CombatEnd (CombatManager.Finish の OnCombatEnd・HandleCombatEnd の前)
                Row(ref s, ref t, i, RunPhase.Combat, RunRef.CombatEndPhase);
                s.drv.cmb = 0;
                TbOrder.FreeAfterCombat(ref s, s.cmb.preTBuff0, s.cmb.preTBuff1, t.DT);   // OnCombatEnd で 0 になって消えた時限バフの枠
                // 戦闘の記録 (AutoRunner の CombatRec: 終わった戦闘・ボスでない・追跡者でない・点が戦闘 / エリート)
                if (!boss && s.drv.inPursuer == 0 && (s.drv.pcx.effType == (int)TileType.Battle || s.drv.pcx.effType == (int)TileType.EliteBattle) && (s.drv.pcx.ctx & PostCombat.CEvent) == 0)
                {
                    int kind = s.drv.pcx.effType == (int)TileType.EliteBattle ? 1 : 0;
                    int d9 = s.depth < 0 ? 0 : s.depth > 8 ? 8 : s.depth;
                    int o = i * 36 + kind * 18 + d9 * 2;
                    t.FT[o] += s.drv.coTurns; t.FT[o + 1] += 1;
                }
                if (hasMap && FreeMapGpu.InStormNow(t.ML, b, ref s.map, s.map.me)) s.drv.pcx.ctx |= PostCombat.CInStorm;
                co.won = s.drv.coWon; co.turns = s.drv.coTurns; co.php = s.drv.coPhp; co.fled = s.drv.coFled;
            }
            int r = PostCombat.Step(ref s, co, s.drv.pcx, t.RT, t.RK, t.PT, t.PC, t.ML, b, UC(ref t, i));
            if (r == PostCombat.SEventWin)
            {
                if (hasMap && (s.post.ctx & PostCombat.CInstMode) != 0)
                {
                    int winPts = t.EV[EVI.K_InstWin];
                    if (RunStOps.Owns(ref s, t.EV[EVI.K_Tent]))
                    {
                        int tu = s.tentDepth == s.depth ? s.tentUses : 0;
                        if (tu < t.EV[EVI.K_TentActions]) winPts = winPts / 2;
                    }
                    int ptsAfter = s.map.instability + winPts;
                    if (FreeMapGpu.InStorm(t.ML, b, s.map.me, ptsAfter - FreeMapGpu.InstabilityPhase1At(t.ML[b + MLI.Floor])))
                        s.post.ctx |= PostCombat.CVaneStorm;
                }
                return AEv;   // イベントの戦闘の勝ち: 局面はそのまま EventRoom.Step
            }
            if (r != 0) return Stop(ref s, SPost, r);
            return APostAfter;
        }

        static int DoPostAfter(ref RunSt s, ref DrvTabs t)
        {
            int a = s.post.mapAct; s.post.mapAct = 0;
            bool hasMap = s.map.layoutIdx >= 0;
            int b = hasMap ? Base(ref s) : 0;
            if (a != 0)
            {
                s.drv.inPursuer = 0; s.drv.inFamiliar = 0;
                if (!hasMap) return Stop(ref s, SUnported, UNoMap);
                if (a == PostCombat.MFleeToPrevious) return Stop(ref s, SUnported, UFleePrev);
                if (a == PostCombat.MBodyWon) { s.map.contact = 0; s.map.foeAlive = 0; s.map.famCount = 0; s.map.famPos = 0; s.map.famTgt = 0; s.map.famHoundMask = 0; }
                else if (a == PostCombat.MBodyFled) FreeMapGpu.ResolveBodyFled(t.ML, b, ref s.map);
                else if (a == PostCombat.MFamiliarWon) FreeMapGpu.ResolveFamiliarFight(t.ML, b, ref s.map, false);
                else if (a == PostCombat.MFamiliarFled) FreeMapGpu.ResolveFamiliarFight(t.ML, b, ref s.map, true);
                s.map.rev0 |= s.map.knownMask;
                if (a != PostCombat.MBodyWon) s.drv.curNode = s.map.me;   // SyncCurrentNodeFromSim (逃げた・使い魔の後)
            }
            if (s.post.flushArrival != 0)
            {
                s.post.flushArrival = 0;
                if (s.phase == RunPhase.MapNavigation && hasMap)
                {
                    int p = s.map.pendingArrival; s.map.pendingArrival = -1;
                    if (p >= 0) { s.drv.arg = p; return AArrive; }
                }
            }
            return ANone;
        }

        /// <summary>勝ちの不安定化の通算 (PostCombat.WinInstability から・理由ごと)。</summary>
        public static void NoteWinInst(ref RunSt s, int pts, int delta, int instWin)
        {
            if ((s.post.ctx & PostCombat.CPursuer) != 0) s.drv.instP += delta;
            else if (pts == instWin) s.drv.instB += delta;
            else s.drv.instE += delta;
        }
    }

    /// <summary>NavBot の内側の関数 (NavBot.cs は private のまま・同じ式の写し)。</summary>
    public static class NavBotX
    {
        const int Inf = int.MaxValue;
        const int Chase = 2;
        static int Hd(ArrayView<byte> WB, int wb, int a, int c) => Nav.Hd(WB, wb, a, c);
        public static bool Revealed(ref RunSt rs, int i) => FreeMapGpu.Bit(rs.map.rev0, i);
        static bool InTerr(ArrayView<int> ML, int b, int i) => FreeMapGpu.Bit(FreeMapGpu.TerrMask(ML, b), i);

        static bool FoeVisible(ArrayView<int> ML, ArrayView<byte> WB, int b, int wb, ref RunSt rs)
        {
            if (rs.map.foeAlive == 0) return false;
            int f = rs.map.foeNode;
            if (Hd(WB, wb, rs.map.me, f) <= FreeMapGpu.VisionOf(rs.map.perksMask)) return true;
            if (FreeMapGpu.Bit(rs.map.scoutedMask, f)) return true;
            if (rs.map.beacon >= 0 && Hd(WB, wb, rs.map.beacon, f) <= FreeMapGpu.BeaconRangeOf(rs.map.perksMask)) return true;
            return false;
        }

        public static void ObserveFoe(ArrayView<int> ML, ArrayView<byte> WB, int b, int wb, ref RunSt rs, ref NavSt ns)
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

        /// <summary>FreeMapSim.Eta (who: 0 追跡者・1 猟犬・2 使い魔)。</summary>
        public static int EtaTurns(ArrayView<int> ML, int b, ref RunSt rs, out int who)
        {
            int best = Inf; who = -1;
            if (rs.map.foeAlive == 0 || rs.map.contact != 0) return best;
            if (!InTerr(ML, b, rs.map.me)) return best;
            Bytes56 d = default;
            FreeMapGpu.TerritoryHopsFrom(ML, b, rs.map.me, ref d);
            int prof = ML[b + MLI.FoeProfileId];
            int foeSteps = FreeMapGpu.FoeSteps(prof), famSteps = FreeMapGpu.FamSteps(prof);
            int dF = Bytes56.Get(ref d, rs.map.foeNode);
            if (rs.map.foeMode == Chase && foeSteps > 0 && dF != 255)
            {
                int t = (dF + foeSteps - 1) / foeSteps;
                if (rs.map.foeFreezeTurns > 0) t += rs.map.foeFreezeTurns;
                if (t < best) { best = t; who = 0; }
            }
            for (int i = 0; i < rs.map.famCount; i++)
            {
                int pos = FreeMapGpu.GetByte8(rs.map.famPos, i), tgt = FreeMapGpu.GetByte8(rs.map.famTgt, i);
                int dp = Bytes56.Get(ref d, pos);
                if (famSteps <= 0 || dp == 255) continue;
                bool hound = (rs.map.famHoundMask & (1 << i)) != 0;
                bool chasing = hound ? rs.map.foeMode == Chase : tgt != 255 && tgt != 254;
                if (!chasing) continue;
                int t = (dp + famSteps - 1) / famSteps;
                if (t < best) { best = t; who = hound ? 1 : 2; }
            }
            return best;
        }

        public static bool HasLureAt(ref RunSt rs, int node)
        {
            for (int i = 0; i < rs.map.lureCount; i++) if (FreeMapGpu.GetByte8(rs.map.lureNode, i) == node) return true;
            return false;
        }

        static int HpWalkSteps(ArrayView<int> ML, int b, ref RunSt rs, float hpFrac)
        {
            if (rs.pmax <= 0) return 0;
            float hp = hpFrac >= 0f ? hpFrac * rs.pmax : rs.php;
            float reserve = rs.pmax * (Nav.LayerHasBoss(ML, b, ML[b + MLI.Goal]) ? 0.75f : 0.25f);
            int fl = (int)Math.Floor((double)((hp - reserve) / FreeMapParams.HpPerSupply));
            return fl > 0 ? fl : 0;
        }

        public static int HpWalkStepsAfterStorm(ArrayView<int> ML, int b, ref RunSt rs, int stormHp)
        {
            if (stormHp <= 0 || rs.pmax <= 0) return HpWalkSteps(ML, b, ref rs, -1f);
            int left = rs.php - stormHp > 0 ? rs.php - stormHp : 0;
            return HpWalkSteps(ML, b, ref rs, left / (float)rs.pmax);
        }

        public static int StormExitHp(ArrayView<int> ML, ArrayView<int> WS, ArrayView<byte> WB, int b, int ws, int wb, ref SvSt sv, int at)
        {
            var e = Nav.ExitEst(ML, WS, WB, b, ws, wb, ref sv, at, sv.points);
            return e.reachable != 0 ? (int)Math.Ceiling(e.hp - 1e-9) : 0;
        }

        public static int NavSupply(ref RunSt rs) => rs.provision + rs.map.freeMovesLeft * FreeMapParams.MoveSupply;

        /// <summary>NearestRefuel (使った点 = s.tile.actMask・本物の MapNode.activated)。</summary>
        public static int NearestRefuel(ArrayView<int> ML, ArrayView<int> WS, ArrayView<byte> WB, int b, int ws, int wb, ref RunSt rs, ref NavSt ns, int from, int exclude, bool useGoal, ref SvSt sv, int maxToGoal)
        {
            if (rs.coins < FreeMapParams.ProvisionPrice) return -1;
            int n = ML[b + MLI.NodeCount], goal = ML[b + MLI.Goal];
            int best = -1, bestH = Inf;
            for (int i = 0; i < n; i++)
            {
                if (FreeMapGpu.Bit(rs.tile.actMask, i) || !Revealed(ref rs, i)) continue;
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

        static bool SustainableAt(ArrayView<int> ML, ArrayView<int> WS, ArrayView<byte> WB, int b, int ws, int wb, ref RunSt rs, ref NavSt ns, ref SvSt sv, int node, int supply)
        {
            int goal = ML[b + MLI.Goal];
            if (sv.active == 0)
            {
                int hg = Hd(WB, wb, node, goal);
                if (hg != Inf && supply + HpWalkStepsAfterStorm(ML, b, ref rs, 0) >= hg * FreeMapParams.MoveSupply + 1) return true;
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

        public static int TerritoryAwareStep(ArrayView<int> ML, ArrayView<int> WS, ArrayView<byte> WB, int b, int ws, int wb, ref RunSt rs, ref NavSt ns, ref SvSt sv, int at, int target, int direct)
        {
            if (rs.map.foeAlive == 0 || target < 0 || target == at) return direct;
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

        public static int AvoidFoeStep(ArrayView<int> ML, ArrayView<byte> WB, int b, int wb, ref RunSt rs, ref NavSt ns, int at, int target, int preferred)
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
            if (!InTerr(ML, b, preferred)) return preferred;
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

        public static int DetourStep(ArrayView<int> ML, ArrayView<int> WS, ArrayView<byte> WB, int b, int ws, int wb, ref RunSt rs, ref NavSt ns, int at, int target)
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
    }
}
