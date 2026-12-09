// 段取り 5 (流れ F): 1 ラン通しの本物の側の記録。 本物の AutoRunner (Super) の RunBatch をそのまま回し (Begin → コルーチン)、
// 1 Step (stepsPerYield = 1) ごとに局面が変わった所で RunState の要約のハッシュ (RunSum.Hash(RunRefHarness.Capture)) を記録する。
// GPU の側を直す時は、 ここで書き出した記録 (ファイル) と比べる (本物の側は 1 ラン 1 スレッドで重いので 1 回だけ取る)。
//   --run-ref <master> <count> <file>     本物だけ回して記録を書き出す (並べて回す時は master を変える・ラン番号はいつも 0..count-1)
//   --run-ref-show <file> [run]           記録の中身を出す (局面の列・集計)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using AutoTest;
using GameLoop;
using UnityEngine;

namespace GpuSim
{
    /// <summary>部屋ごとの RunSt の要約のハッシュ (GPU でも同じ式・インライン)。 比べる欄だけを畳む。</summary>
    public static class RunSum
    {
        public static ulong Fold(ulong h, ulong v) { h ^= v; h *= 0x100000001B3UL; h ^= h >> 29; return h; }

        public static ulong Hash(ref RunSt s)
        {
            ulong h = 0xCBF29CE484222325UL;
            h = Fold(h, (ulong)(uint)s.phase); h = Fold(h, (ulong)(uint)s.currentFloor); h = Fold(h, (ulong)(uint)s.depth);
            h = Fold(h, (ulong)(uint)s.php); h = Fold(h, (ulong)(uint)s.pmax); h = Fold(h, (ulong)(uint)s.coins);
            h = Fold(h, (ulong)(uint)s.weaponMaterials); h = Fold(h, (ulong)(uint)s.provision); h = Fold(h, (ulong)(uint)s.provisionCap);
            h = Fold(h, (ulong)(uint)s.gateFlaws); h = Fold(h, (ulong)(uint)s.gateBoon); h = Fold(h, (ulong)(uint)s.equippedWeaponId); h = Fold(h, (ulong)(uint)s.weaponPlus);
            h = Fold(h, (ulong)(uint)s.equippedDiceId); h = Fold(h, (ulong)(uint)s.deckCount);
            h = Fold(h, s.deck0); h = Fold(h, s.deck1); h = Fold(h, s.deck2); h = Fold(h, s.deck3); h = Fold(h, s.deck4); h = Fold(h, s.deck5);
            if ((s.deck6 | s.deck7 | s.deck8 | s.deck9) != 0UL) { h = Fold(h, s.deck6); h = Fold(h, s.deck7); h = Fold(h, s.deck8); h = Fold(h, s.deck9); }   // [まとめ 9] 49 枚目から (48 枚までの記録のハッシュは前と同じ)
            if ((s.deck10 | s.deck11) != 0UL) { h = Fold(h, s.deck10); h = Fold(h, s.deck11); }
            h = Fold(h, (ulong)(uint)s.nfx);
            h = Fold(h, s.fx0); h = Fold(h, s.fx1); h = Fold(h, s.fx2); h = Fold(h, s.fx3); h = Fold(h, s.fx4); h = Fold(h, s.fx5); h = Fold(h, s.fx6); h = Fold(h, s.fx7);
            h = Fold(h, s.fx8); h = Fold(h, s.fx9); h = Fold(h, s.fx10); h = Fold(h, s.fx11); h = Fold(h, s.fx12); h = Fold(h, s.fx13); h = Fold(h, s.fx14); h = Fold(h, s.fx15);
            if ((s.fx16 | s.fx17 | s.fx18 | s.fx19) != 0UL) { h = Fold(h, s.fx16); h = Fold(h, s.fx17); h = Fold(h, s.fx18); h = Fold(h, s.fx19); }
            h = Fold(h, s.cons0); h = Fold(h, s.cons1); h = Fold(h, s.cons2); h = Fold(h, s.cons3);
            h = Fold(h, (ulong)s.lockedAxes); h = Fold(h, (ulong)(uint)s.lockCount); h = Fold(h, s.ownedFlags);
            h = Fold(h, s.tBuff0); h = Fold(h, s.tBuff1); h = Fold(h, s.tDebuff0); h = Fold(h, s.tDebuff1);
            h = Fold(h, (ulong)(uint)s.terminalUpgrades); h = Fold(h, (ulong)(uint)s.convictionStage);
            h = Fold(h, (ulong)(uint)(s.layer6Unlocked | (s.layer7Unlocked << 1)));
            h = Fold(h, s.rng.c0); h = Fold(h, s.rng.c1); h = Fold(h, s.rng.c2); h = Fold(h, s.rng.c3); h = Fold(h, s.rng.c4); h = Fold(h, s.rng.c5); h = Fold(h, s.rng.c6); h = Fold(h, s.rng.c7);
            h = Fold(h, s.rng.c8); h = Fold(h, s.rng.c9); h = Fold(h, s.rng.c10); h = Fold(h, s.rng.c11); h = Fold(h, s.rng.c12); h = Fold(h, s.rng.c13); h = Fold(h, s.rng.c14); h = Fold(h, s.rng.c15);
            if (s.chal.diff != 0)
            {
                h = Fold(h, (ulong)(uint)s.chal.diff); h = Fold(h, (ulong)s.chal.debT);
                h = Fold(h, (ulong)s.chal.bufT); h = Fold(h, (ulong)(uint)(s.chal.sinBits & 0x7F));
                h = Fold(h, (ulong)(uint)s.chal.cRng);
            }
            return h;
        }
    }

    public static class RunRef
    {
        const BindingFlags P = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        const BindingFlags PS = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

        /// <summary>1 ランの記録。 rows = 局面が変わった所ごとに (前の局面, 今の局面, 深さ, 点, ハッシュ下位, 上位)。</summary>
        public sealed class Run
        {
            public int index, outcome, depthMax, vesca, cls, steps;
            public readonly List<int> rows = new List<int>();
            public const int RowW = 6;
            /// <summary>--full の時だけ: 行ごとの RunSt の全部 (RunRefHarness.Capture) と付け札 (戦闘なら敵の id など)。 区切りの突き合わせ (前の状態から 1 部屋だけ回して後の状態と比べる) に使う。</summary>
            public readonly List<RunSt> snaps = new List<RunSt>();
            public readonly List<string> tags = new List<string>();
            public string traj; public int udec;   // [まとめ 9] RL>T の行・判断の数
        }

        /// <summary>擬似の局面: 戦闘の終わり (OnCombatEnd・HandleCombatEnd の前)。 GameManager.GamePhase に無い番号。</summary>
        public const int CombatEndPhase = 100;
        /// <summary>[F-tile] 擬似の局面 (GPUSIM_ARRIVAL=1 の時だけ): 点に着いた (ActivateArrival の直前) / 着いた Step の終わり (局面が変わらなかった時)。</summary>
        public const int ArrivalPhase = 101, ArrivalEndPhase = 102, StartPhase = 103;   // [F-tile] 103 = ランの始まりの層の入りの終わり
        static bool _arrPending;   // [F-tile]
        static RunSt _startSnap; static int _startMe; static bool _startValid;   // [F-tile]
        static Run _cur;

        public static string DataRoot => Environment.GetEnvironmentVariable("GPUSIM_DATA") is string d && d.Length > 0 ? d : @"C:\Users\kumod\My project\Captures\rl\gpu\sim_full\work\data";   // GPUSIM_DATA: よそ (Colab) で回す時の置き場   // [F-cmb] 学習の写しは sim_full のを読む

        /// <summary>本物の起動 (Program の RefHarness.Init と違い、 ランの仕様を差さず・戦闘の終わりの通知も外さない)。</summary>
        public static void InitReal(string logPath)
        {
            Headless.Engine.DataPath = Path.Combine(DataRoot, "DiceBoundHeadless_Data");
            Headless.Engine.PersistentDataPath = Path.Combine(DataRoot, "persistent");
            Directory.CreateDirectory(Headless.Engine.PersistentDataPath);
            Headless.Engine.OpenLog(logPath);
            Resources.RegisterFactory("ItemDatabase", () =>
            {
                var db = ScriptableObject.CreateInstance<ItemSystem.ItemDatabase>();
                db.name = "ItemDatabase";
                db.itemsJsonFile = new TextAsset(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "items.json"))) { name = "items" };
                db.items.Add(new ItemSystem.ItemDatabase.ItemEntry());
                return db;
            });
            var asm = typeof(GameManager).Assembly;
            foreach (var stage in new[] { RuntimeInitializeLoadType.SubsystemRegistration, RuntimeInitializeLoadType.AfterAssembliesLoaded,
                                          RuntimeInitializeLoadType.BeforeSplashScreen, RuntimeInitializeLoadType.BeforeSceneLoad })
                Headless.Engine.RunInitializers(asm, stage);
            new GameObject("GameManager").AddComponent<GameManager>();
            new GameObject("MapManager").AddComponent<MapSystem.MapManager>();
            Headless.Engine.RunInitializers(asm, RuntimeInitializeLoadType.AfterSceneLoad);
            for (int i = 0; i < 3; i++) Headless.Engine.Tick();
        }

        /// <summary>本番の学習のワーカー (wt/rl-combat/Tools/rl/train_macro.py の BASE・RL の口は除く) と同じ設定。 masterSeed は 0。</summary>
        public static readonly string[] BaseCfg =
        {
            "masterSeed", "0000000000000000", "challengeSpec", "", "metaBuffMode", "1", "metaBuildAxis", "0",
            "sweepAllMetaAxes", "False", "enableAllDebuffs", "False", "itemPickMode", "1", "wiringSkill", "2",
            "shieldAbsorbsUnmitigable", "True", "forceNoRelic", "True", "forceTheoreticalRelic", "False",
            "lockWeaponFamily", "True", "useIttBeta", "True", "ittTimingMul", "False", "challengeScoreTarget", "0", "metaRankSpec", "",
            "robberyBlocksShops", "False", "robberySurcharge", "0", "robberyFinalShopOnly", "False",
            "robberyProvisionCost", "-1", "bossTraceFloor", "0", "gateBotPaysBlood", "True", "gateBotPaysRelics", "True",
            "gateBotPaysTransfer", "True", "rawTierRatio", "0.5", "suppressFacePartOffers", "False", "fightTraceRuns", "0",
            "suppressEvents", "False", "measureNoExplore", "True", "freeNavScout", "False", "navLearnedDanger", "False",
        };

        /// <summary>本番のワーカー (RankMarginWorkerBootstrap.LoadAndStart) と同じ形で AutoRunner を立てる。 ラン番号 = seedStart..seedStart+count-1。</summary>
        public static AutoRunner MakeRunner(int seedStart, int count, string outRoot)
        {
            GameHooks.MetaPersistenceDisabled = true;
            MetaProgression.MetaProgressManager.Instance?.Load();
            var ar = new GameObject("AutoRunner").AddComponent<AutoRunner>();
            ar.autoStart = false;
            var keys = new string[BaseCfg.Length / 2]; var vals = new string[keys.Length];
            for (int i = 0; i < keys.Length; i++) { keys[i] = BaseCfg[2 * i]; vals[i] = BaseCfg[2 * i + 1]; }
            AutoTest.ParallelSweep.RankMarginWorkerConfig.Apply(ar, keys, vals);
            if (ar.wiringSkill != AutoRunner.WiringSkill.Super) throw new Exception("wiringSkill 2 が Super でない: " + ar.wiringSkill);
            var spec = MetaLoadout.FromLegacy(MetaAllocationPresets.Ranks(ar.metaAllocation));
            { var bn = Environment.GetEnvironmentVariable("GPUSIM_BOARD"); if (!string.IsNullOrEmpty(bn)) spec = MetaLoadout.Board(bn) ?? throw new Exception("盤の名前が無い: " + bn); }   // [F-cmb] 整備盤を差し替えた記録 (empty = 整備盤の戦闘の効果なし・担当 cx の移す前の突き合わせ用)
            ar.runCount = 0; ar.learnBotAi = false; ar.learnTier = false; ar.writeRunsJsonl = false; ar.exitPlayModeWhenDone = false;
            ar.botLearningBandOverride = 0;   // 正本 band_0 ITT 基準へ固定 (diff 0..10 で GPU 表と 1-bit 一致)
            ar.stepsPerYield = 1;          // 1 Step ごとに 1 回 yield (局面の変わり目を全部見る・本番は 1000 = yield の位置だけの違い)
            ar.runsPerYield = 25;
            ar.runWatchdogSeconds = 0f;    // 実時間の番犬は切る (決定性・本番は 20 秒)
            ar.productionOutputRootOverride = outRoot;
            ar.rankMarginWorkerMode = true; ar.rankMarginWorkerLabel = "gpu_ref"; ar.rankMarginWorkerSpec = spec;
            ar.rankMarginWorkerRuns = count; ar.rankMarginWorkerSeedStart = seedStart;
            return ar;
        }

        public static int Record(ulong seedStart0, int count, string file)
        {
            int seedStart = (int)seedStart0;
            ulong master = 0;
            var sw = Stopwatch.StartNew();
            InitReal(Path.Combine(Program.Work, "runref_" + seedStart + ".log"));
            RunTables.Build();
            EventTables.Build();   // [F-ev] イベントの番号 (Capture の RunSt.ev)・イベントのフラグを先に登録
            var gm = GameManager.Instance;
            var ar = MakeRunner(seedStart, count, Path.Combine(DataRoot, "out_" + seedStart));
            if (RunDriver.ActiveDiffs != null && RunDriver.ActiveDiffs.Length > 0)
            {
                if (RunDriver.ActiveDiffs[0] > 0)
                    ar.challengeScoreTarget = RunDriver.ActiveDiffs[0] * 5;
                ar.challengeDifficultyOverride = RunDriver.DiffOfSeed;
            }
            ShopRef.Runner = ar;   // [F-shop]
            if (RunDriver.UMode != 0) UltraOn(ar);   // [まとめ 9] RL の口 (ワーカーの中の網) で Ultra を回す
            var recF = typeof(AutoRunner).GetField("_records", P);
            var curF = typeof(AutoRunner).GetField("_cur", P);
            FieldInfo idxF = null;
            // 集計 (報告用): 局面の数・戦闘の始めに持っていた消耗品・戦闘の中で減った消耗品
            var phaseN = new Dictionary<string, long>(); var heldAtCombat = new Dictionary<string, long>(); var usedInCombat = new Dictionary<string, long>();
            var enemyN = new Dictionary<string, long>();
            List<string> consAtStart = null;
            var prev = GameManager.GamePhase.Title;
            // T0 開幕即死 (turns==0) 対策: StartCombatInternal 内で FinishCombat → OnCombatEnd が同期発火した場合、
            //   Tick 末尾の ph != prev ポーリングが Combat を見逃すため、OnCombatStart 時点のスナップを控えておき
            //   OnCombatEnd 発火時にまだ prev != Combat のときだけ直前に prev>Combat 行を補完する。
            bool hasPendingCombatStart = false;
            RunSt pendingCmbSt = default; ulong pendingCmbHash = 0; int pendingCmbDepth = 0, pendingCmbNode = -1;
            List<string> pendingCmbCons = null; string pendingCmbEnemy = null;
            CombatSystem.CombatManager.Instance.OnCombatStart += enemyId =>
            {
                if (_cur == null || gm.Run == null || gm.CurrentPhase != GameManager.GamePhase.Combat) return;
                var stC = RunRefHarness.Capture(gm);
                CmbCapture.ApplyPre(ref stC.cmb);
                pendingCmbSt = stC;
                pendingCmbHash = RunSum.Hash(ref stC);
                pendingCmbDepth = gm.Run.Depth;
                pendingCmbNode = MapSystem.MapManager.Instance?.Sim != null ? MapSystem.MapManager.Instance.Sim.Me : -1;
                pendingCmbCons = new List<string>(gm.Run.ownedConsumables);
                pendingCmbEnemy = enemyId ?? CombatSystem.CombatManager.Instance?.CurrentEnemy?.id ?? "?";
                hasPendingCombatStart = true;
            };
            // 戦闘の終わりの擬似の行 (CombatEnd = 100): CombatManager.Finish の OnCombatEnd で、 GameManager.HandleCombatEnd より前に記録する
            //   (戦闘の部屋を「戦闘のカーネル (Finish まで)」と「戦闘の後 (HandleCombatEnd → 報酬)」に分けて突き合わせるため)。
            //   GameManager は StartNewRun のたびに -= してから += するので、 ここで 1 回入れれば毎ランこちらが先に呼ばれる。
            CombatSystem.CombatManager.Instance.OnCombatEnd += res =>
            {
                if (_cur == null || gm.Run == null) return;
                if (hasPendingCombatStart && prev != GameManager.GamePhase.Combat)
                {
                    hasPendingCombatStart = false;
                    _cur.rows.Add((int)prev); _cur.rows.Add((int)GameManager.GamePhase.Combat);
                    _cur.rows.Add(pendingCmbDepth); _cur.rows.Add(pendingCmbNode);
                    _cur.rows.Add((int)(uint)pendingCmbHash); _cur.rows.Add((int)(uint)(pendingCmbHash >> 32));
                    if (Full) { _cur.snaps.Add(pendingCmbSt); _cur.tags.Add(TagOf(gm, GameManager.GamePhase.Combat) + _navIn); }
                    string pkC = prev + ">" + GameManager.GamePhase.Combat;
                    phaseN[pkC] = phaseN.TryGetValue(pkC, out var pvC) ? pvC + 1 : 1;
                    if (pendingCmbDepth > _cur.depthMax) _cur.depthMax = pendingCmbDepth;
                    _cur.cls = (int)gm.Run.playerClass;
                    consAtStart = pendingCmbCons;
                    if (consAtStart != null) foreach (var c in consAtStart.Distinct()) heldAtCombat[c] = heldAtCombat.TryGetValue(c, out var hv) ? hv + 1 : 1;
                    enemyN[pendingCmbEnemy ?? "?"] = enemyN.TryGetValue(pendingCmbEnemy ?? "?", out var evC) ? evC + 1 : 1;
                    prev = GameManager.GamePhase.Combat;
                }
                var st2 = RunRefHarness.Capture(gm); ulong h2 = RunSum.Hash(ref st2);
                int nd = MapSystem.MapManager.Instance?.Sim != null ? MapSystem.MapManager.Instance.Sim.Me : -1;
                _cur.rows.Add((int)GameManager.GamePhase.Combat); _cur.rows.Add(CombatEndPhase); _cur.rows.Add(gm.Run.Depth); _cur.rows.Add(nd);
                _cur.rows.Add((int)(uint)h2); _cur.rows.Add((int)(uint)(h2 >> 32));
                if (Full)
                {
                    _cur.snaps.Add(st2);
                    _cur.tags.Add($"enemy={res.enemyId};won={(res.playerWon ? 1 : 0)};fled={(res.playerFled ? 1 : 0)};turns={res.totalTurns};php={res.playerHPRemaining};ehp={res.enemyHPRemaining};emax={res.enemyMaxHP};"
                                + $"dealt={res.damageDealt};taken={res.damageTaken};heal={res.healApplied};shield={res.shieldGained};hp0={res.playerHPAtStart};elite={(res.enemyElite ? 1 : 0)};death={(int)res.deathCause}" + CmbRef.TakeTurns()   // [F-cmb] tr=
                                + PostRef.Tag(gm));   // [F-post] 戦闘の後に要る場の情報 (点の種類・戦闘の種類・層のデバフなど)
                }
            };
            if (Environment.GetEnvironmentVariable("GPUSIM_ARRIVAL") == "1")   // [F-tile] 点に着いた所の擬似の行
                gm.OnFreeMapEvent += ev =>   // [F-tile]
                {   // [F-tile]
                    if (_cur == null || gm.Run == null || (ev & MapSystem.FreeMove.FreeMapEvent.Arrived) == 0) return;   // [F-tile]
                    if ((ev & (MapSystem.FreeMove.FreeMapEvent.Died | MapSystem.FreeMove.FreeMapEvent.FamiliarContact | MapSystem.FreeMove.FreeMapEvent.Caught)) != 0) return;   // [F-tile]
                    var st3 = RunRefHarness.Capture(gm); ulong h3 = RunSum.Hash(ref st3);   // [F-tile]
                    _cur.rows.Add((int)gm.CurrentPhase); _cur.rows.Add(ArrivalPhase); _cur.rows.Add(gm.Run.Depth); _cur.rows.Add(gm.FreeMap.LastArrived);   // [F-tile]
                    _cur.rows.Add((int)(uint)h3); _cur.rows.Add((int)(uint)(h3 >> 32));   // [F-tile]
                    if (Full) { _cur.snaps.Add(st3); _cur.tags.Add("ev=" + (int)ev); }   // [F-tile]
                    _arrPending = true;   // [F-tile]
                };   // [F-tile]
            if (Environment.GetEnvironmentVariable("GPUSIM_ARRIVAL") == "1")   // [F-tile] ランの始まりの層の入り (EnterFloor の SetPhase(MapNavigation) の直前・最初の航行の手より前)
                gm.OnFloorModifierApplied += _ =>   // [F-tile]
                {   // [F-tile]
                    if (gm.Run == null || gm.Run.currentFloor != 0) return;   // [F-tile] ランの始まりだけ (次のランの行の頭に入れる)
                    _startSnap = RunRefHarness.Capture(gm); _startSnap.phase = (int)GameManager.GamePhase.MapNavigation; _startMe = gm.FreeMap != null ? gm.FreeMap.Me : -1; _startValid = true;   // [F-tile]
                };   // [F-tile]
            CombatSystem.CombatManager.Instance.OnTurnEnd += _ => CmbRef.NoteTurn();   // [F-cmb] 毎ターンの値 (CombatEnd の付け札 tr=)
            ar.Begin();
            bool shopTrace = Environment.GetEnvironmentVariable("GPUSIM_SHOPTRACE") == "1";   // [F-shop] 本物の店の手順をログへ
            Console.WriteLine($"[run-ref] 学習: {LearnedPriorityProvider.LastLoadedSummary}・手書きの序列={LearnedPriorityProvider.UsingFallback}・欠け={typeof(AutoRunner).GetField("_learningGaps", P)?.GetValue(ar)}・整備盤: {MetaProgression.MetaProgressManager.Instance?.State?.DescribeBoard()}");
            var recs = (System.Collections.IList)recF.GetValue(ar);
            var runs = new List<Run>();
            Run cur = null; int curIdx = -1; _cur = null;
            long ticks = 0;
            int stuck = 0;
            var obsLines = new List<string>();   // [F-run]
            bool navIn = Environment.GetEnvironmentVariable("GPUSIM_NAVIN") == "1"; _navIn = "";   // [F-run]
            while (true)
            {
                if (navIn && gm.Run != null && gm.CurrentPhase == GameManager.GamePhase.MapNavigation) _navIn = NavInTag(ar, gm);   // [F-run] 航行の 1 手の前の入力 (次の行の付け札 ;nav=)
                Headless.Engine.Tick(); ticks++;
                UsProbe.Tick(ar, curIdx);   // [F-run] 調べ: GPUSIM_USPROBE の時だけ候補ごとの本物の効用
                if (gm.Run != null && curIdx != _cursedNoted && GameLoop.EquippedDie.IdOf(gm.Run) == GameLoop.DieIds.Cursed) { _cursedNoted = curIdx; Console.WriteLine($"[cursed] ラン {curIdx} が〈呪物の賽〉を装備した"); }   // [F-run] 呪物の賽のランを探す
                if (shopTrace) { UnityEngine.Debug.unityLogger.logEnabled = true; UnityEngine.Debug.unityLogger.filterLogType = UnityEngine.LogType.Log; }   // [F-shop]
                if (recs == null) recs = (System.Collections.IList)recF.GetValue(ar);
                var curRec = curF.GetValue(ar);
                if (curRec != null && idxF == null) idxF = curRec.GetType().GetField("index");
                int idx = curRec != null ? (int)idxF.GetValue(curRec) : -1;
                if (idx < seedStart || idx >= seedStart + count) idx = -1;   // 捨てラン (RankMarginWarmupSeed) は記録しない
                if (idx != curIdx && idx >= 0)
                {
                    if (cur != null) { FinishRun(cur, recs); runs.Add(cur); }
                    cur = new Run { index = idx }; curIdx = idx; prev = GameManager.GamePhase.Title; _cur = cur; hasPendingCombatStart = false;
                    obsLines.Add($"{idx} {ObservatoryState.Meetings} {(ObservatoryState.CopyHeld ? 1 : 0)}");   // [F-run] ランの頭のランの外の記録 (観測所)
                    if (_startValid)   // [F-tile] ランの始まりの層の入りの終わり (最初の航行の手より前) を 0 行目に
                    {   // [F-tile]
                        ulong h5 = RunSum.Hash(ref _startSnap);   // [F-tile]
                        cur.rows.Add((int)GameManager.GamePhase.Title); cur.rows.Add(StartPhase); cur.rows.Add(_startSnap.depth); cur.rows.Add(_startMe);   // [F-tile]
                        cur.rows.Add((int)(uint)h5); cur.rows.Add((int)(uint)(h5 >> 32));   // [F-tile]
                        if (Full) { cur.snaps.Add(_startSnap); cur.tags.Add("start"); }   // [F-tile]
                        _startValid = false;   // [F-tile]
                    }   // [F-tile]
                }
                if (cur == null) { if (++stuck > 100000) throw new Exception("ランが始まらない"); continue; }
                cur.steps++;
                var ph = gm.CurrentPhase;
                var r = gm.Run;
                if (ph != prev && r != null)
                {
                    var st = RunRefHarness.Capture(gm);
                    if (ph == GameManager.GamePhase.Combat) CmbCapture.ApplyPre(ref st.cmb);   // [F-cmb] StartCombatInternal の前の値
                    ulong h = RunSum.Hash(ref st);
                    int node = MapSystem.MapManager.Instance?.Sim != null ? MapSystem.MapManager.Instance.Sim.Me : -1;
                    cur.rows.Add((int)prev); cur.rows.Add((int)ph); cur.rows.Add(r.Depth); cur.rows.Add(node);
                    cur.rows.Add((int)(uint)h); cur.rows.Add((int)(uint)(h >> 32));
                    if (Full) { cur.snaps.Add(st); cur.tags.Add(TagOf(gm, ph) + _navIn); }   // [F-run] ;nav=
                    string pk = prev + ">" + ph; phaseN[pk] = phaseN.TryGetValue(pk, out var pv) ? pv + 1 : 1;
                    if (r.Depth > cur.depthMax) cur.depthMax = r.Depth;
                    if (ph == GameManager.GamePhase.RiftChoice) cur.vesca = 1;
                    cur.cls = (int)r.playerClass;
                    if (ph == GameManager.GamePhase.Combat)
                    {
                        hasPendingCombatStart = false;
                        consAtStart = new List<string>(r.ownedConsumables);
                        foreach (var c in consAtStart.Distinct()) heldAtCombat[c] = heldAtCombat.TryGetValue(c, out var hv) ? hv + 1 : 1;
                        string en = CombatSystem.CombatManager.Instance?.CurrentEnemy?.id ?? "?";
                        enemyN[en] = enemyN.TryGetValue(en, out var ev) ? ev + 1 : 1;
                    }
                    if (prev == GameManager.GamePhase.Combat && consAtStart != null)
                    {
                        var left = new List<string>(r.ownedConsumables);
                        foreach (var c in consAtStart) { if (!left.Remove(c)) usedInCombat[c] = usedInCombat.TryGetValue(c, out var uv) ? uv + 1 : 1; }
                        consAtStart = null;
                    }
                    prev = ph;
                }
                else if (_arrPending && r != null)   // [F-tile] 着いた Step で局面が変わらなかった: 終わりの擬似の行
                {   // [F-tile]
                    var st4 = RunRefHarness.Capture(gm); ulong h4 = RunSum.Hash(ref st4);   // [F-tile]
                    cur.rows.Add((int)ph); cur.rows.Add(ArrivalEndPhase); cur.rows.Add(r.Depth); cur.rows.Add(MapSystem.MapManager.Instance?.Sim != null ? MapSystem.MapManager.Instance.Sim.Me : -1);   // [F-tile]
                    cur.rows.Add((int)(uint)h4); cur.rows.Add((int)(uint)(h4 >> 32));   // [F-tile]
                    if (Full) { cur.snaps.Add(st4); cur.tags.Add(TagOf(gm, ph)); }   // [F-tile]
                }   // [F-tile]
                _arrPending = false;   // [F-tile]
                if (r != null) CmbCapture.NotePre(gm);   // [F-cmb]
                if (cur.index == seedStart + count - 1 && recs != null && recs.Count > 0 && (int)recs[recs.Count - 1].GetType().GetField("index").GetValue(recs[recs.Count - 1]) == cur.index) { FinishRun(cur, recs); runs.Add(cur); break; }
            }
            ar.StopAllCoroutines();
            Headless.Engine.FlushLog();   // [F-shop]
            double sec = sw.Elapsed.TotalSeconds;
            Save(file, master, runs);
            string ultraLine = RunDriver.UMode != 0 ? UltraOff(file, runs) : "";
            File.WriteAllLines(file + ".obs", obsLines);   // [F-run] ラン番号・ObservatoryState.Meetings・CopyHeld
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"[run-ref] seed {seedStart}〜・{runs.Count} ラン・{sec:F1} 秒 ({runs.Count / sec:F2} ラン/秒・tick {ticks})・BOT {RunDriver.BotName}");
            if (ultraLine.Length > 0) sb.AppendLine(ultraLine);
            sb.AppendLine($"  ヴェスカ撃破 {runs.Count(x => x.vesca != 0)}・終わり: " + string.Join(" ", runs.GroupBy(x => x.outcome).OrderBy(g => g.Key).Select(g => $"{(AutoRunner.Outcome)g.Key}={g.Count()}")));
            sb.AppendLine("  深さの最大: " + string.Join(" ", runs.GroupBy(x => x.depthMax).OrderBy(g => g.Key).Select(g => $"{g.Key}={g.Count()}")));
            sb.AppendLine("  局面の変わり目: " + string.Join(" ", phaseN.OrderByDescending(k => k.Value).Select(k => $"{k.Key}={k.Value}")));
            sb.AppendLine("  戦闘の始めに持っていた消耗品 (戦闘の数): " + string.Join(" ", heldAtCombat.OrderByDescending(k => k.Value).Select(k => $"{k.Key}={k.Value}")));
            sb.AppendLine("  戦闘の中で減った消耗品: " + string.Join(" ", usedInCombat.OrderByDescending(k => k.Value).Select(k => $"{k.Key}={k.Value}")));
            sb.AppendLine("  戦術の消耗品を使った回数 (AutoRunner.TacticUses): " + string.Join(" ", AutoRunner.TacticUses.Select(k => $"{k.Key}={k.Value}")));
            sb.AppendLine("  敵: " + string.Join(" ", enemyN.OrderByDescending(k => k.Value).Select(k => $"{k.Key}={k.Value}")));
            Console.Write(sb.ToString());
            if (ShopRef.UnknownCons.Count > 0) Console.WriteLine("[F-shop] 消耗品の表に無い所持の消耗品: " + string.Join(" ", ShopRef.UnknownCons));   // [F-shop]
            File.WriteAllText(file + ".txt", sb.ToString(), new System.Text.UTF8Encoding(false));
            return 0;
        }

        // =====================================================================
        //  [まとめ 9] Ultra の本物の記録: RL の口 (AutoRunner.Rl.cs・RlBridge.ChooseLocal) を同じプロセスで回す。
        //  RlBridge.EndRun はラン終わりに軌跡を標準出力 (RL>T|…) へ書き、 標準入力の返事を待つ。 返事が無いと Dead = true になり、
        //  2 ラン目からどの口も黙って Super に戻る (!RlBridge.Dead が条件)。 ここで標準入力をいつも "C" (続ける) を返す物に差し替え、
        //  RL>T の行は拾って軌跡 (GTRJ) に写す。 本物 (ref_root*) は書き換えない。
        // =====================================================================
        sealed class AlwaysContinue : TextReader { public override string ReadLine() => "C"; public override int Peek() => 'C'; }
        sealed class RlTap : TextWriter
        {
            readonly TextWriter _o; public RlTap(TextWriter o) { _o = o; }
            public override System.Text.Encoding Encoding => _o.Encoding;
            public override void Write(char c) => _o.Write(c);
            public override void Write(string s) { if (s != null && s.StartsWith("RL>", StringComparison.Ordinal)) { Tap(s); return; } _o.Write(s); }
            public override void WriteLine(string s) { if (s != null && s.StartsWith("RL>", StringComparison.Ordinal)) { Tap(s); return; } _o.WriteLine(s); }
            public override void Flush() => _o.Flush();
            static void Tap(string s)
            {
                if (!s.StartsWith("RL>T|", StringComparison.Ordinal)) { _otherRl++; return; }
                if (_cur == null) { _trajDropped++; return; }   // 捨てラン (RankMarginWarmupSeed) の軌跡
                if (_cur.traj != null) _trajTwice++;
                _cur.traj = s;
            }
        }
        static int _otherRl, _trajDropped, _trajTwice;
        static TextWriter _origOut;

        static void UltraOn(AutoRunner ar)
        {
#if NO_RL
            throw new Exception("NoRl ビルドでは UltraOn (RL の口) は使えない");
#else
            ar.rlMacroStdio = true; ar.rlShopStdio = true; ar.rlEventStdio = true; ar.rlTerminalStdio = true;
            ar.rlNavStdio = false; ar.rlStdio = false; ar.rlConsumableIds = false; ar.rlOwnedTerminals = false; ar.rlRepeatSeed = false;
            ar.rlLocalPolicy = true; ar.rlLocalWeights = RunDriver.UWeights; ar.rlLocalGreedy = RunDriver.UMode == 1;
            typeof(AutoRunner).Assembly.GetType("AutoTest.RlBridge")?.GetField("WireSampleOnly")?.SetValue(null, RunDriver.UMode == 3);
            typeof(AutoRunner).Assembly.GetType("AutoTest.RlBridge")?.GetField("NavSampleOnly")?.SetValue(null, RunDriver.UMode == 4);
            if (!File.Exists(RunDriver.UWeights)) throw new Exception("重みが無い: " + RunDriver.UWeights);
            // 重みの版 (手を引く乱数の種に入る・RlBridge.StartLocalRun)。 AutoRunner.Step.cs:239 は読んでいなければ版 0 で読むので、 先に --weights-ver の版で読んでおく (学習のワーカーは RlBridge の「W 場所|版」で読み直す)
            var lpT = typeof(AutoRunner).Assembly.GetType("AutoTest.RlLocalPolicy");
            if (!(bool)lpT.GetMethod("Load", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Invoke(null, new object[] { RunDriver.UWeights, RunDriver.UWver })) throw new Exception("重みを読めない: " + RunDriver.UWeights);
            Console.SetIn(new AlwaysContinue());
            _origOut = Console.Out; Console.SetOut(new RlTap(_origOut));
#endif
        }

        /// <summary>RL>T の行 (RlBridge.EndRun) を GTRJ に写し、 BOT が本当に Ultra だったかを数えた 1 行を返す。</summary>
        static string UltraOff(string file, List<Run> runs)
        {
            Console.Out.Flush(); Console.SetOut(_origOut);
            var bf = typeof(AutoRunner).Assembly.GetType("AutoTest.RlBridge");
            bool dead = (bool)bf.GetField("Dead").GetValue(null), local = (bool)bf.GetField("Local").GetValue(null), greedy = (bool)bf.GetField("LocalGreedy").GetValue(null);
            var lp = typeof(AutoRunner).Assembly.GetType("AutoTest.RlLocalPolicy");
            int ver = (int)lp.GetField("Version").GetValue(null);
            var gr = new List<UltraGpu.GtrjRun>(); var st = new List<float>(); var nOwn = new List<ushort>(); var nCand = new List<ushort>(); var act = new List<int>(); var bot = new List<int>(); var lps = new List<float>();
            var own = new List<ushort>(); var cid = new List<ushort>(); var cf = new List<float>();
            int noTraj = 0, zeroDec = 0; long decs = 0; var port = new long[7];
            foreach (var r in runs)
            {
                if (r.traj == null) { noTraj++; gr.Add(new UltraGpu.GtrjRun { seed = r.index, decOffset = (uint)act.Count, flags = (byte)UltraGpu.FlagRunOver, weightsVer = ver }); continue; }
                var p = r.traj.Split('|');
                int depth = int.Parse(p[1]); byte c3 = byte.Parse(p[2]), c5 = byte.Parse(p[3]), won = byte.Parse(p[4]); int wv = int.Parse(p[5]);
                var bin = Convert.FromBase64String(p[6]);
                using var br = new BinaryReader(new MemoryStream(bin));
                int nd = br.ReadInt32(); int fl = 0, off = act.Count;
                r.udec = nd; if (nd == 0) zeroDec++;
                for (int d = 0; d < nd; d++)
                {
                    int no = br.ReadInt32(); var o = new int[no]; for (int k = 0; k < no; k++) o[k] = br.ReadInt32();
                    int sl = br.ReadInt32(); var sv = new float[sl]; for (int k = 0; k < sl; k++) sv[k] = br.ReadSingle();
                    int n = br.ReadInt32(), cl = br.ReadInt32();
                    var ci = new int[n]; for (int k = 0; k < n; k++) ci[k] = br.ReadInt32();
                    var fv = new float[n * cl]; for (int k = 0; k < n * cl; k++) fv[k] = br.ReadSingle();
                    int pick = br.ReadInt32(); float lpv = br.ReadSingle(); int bb = br.ReadInt32();
                    if (d >= UltraGpu.MaxDecsPerRun) { fl |= UltraGpu.FlagDecOver; continue; }
                    if (no > UltraGpu.MaxOwned) fl |= UltraGpu.FlagOwnedOver;
                    if (n > UltraGpu.MaxCands) fl |= UltraGpu.FlagCandsOver;
                    for (int k = 0; k < UWI.Msd; k++) st.Add(k < sl ? sv[k] : 0f);
                    nOwn.Add((ushort)Math.Min(no, UltraGpu.MaxOwned)); nCand.Add((ushort)Math.Min(n, UltraGpu.MaxCands)); act.Add(pick); bot.Add(bb); lps.Add(lpv);
                    for (int k = 0; k < UltraGpu.MaxOwned; k++) own.Add((ushort)(k < no ? o[k] : 0));
                    for (int k = 0; k < UltraGpu.MaxCands; k++) cid.Add((ushort)(k < n ? ci[k] : 0));
                    for (int k = 0; k < UltraGpu.MaxCands; k++) for (int j = 0; j < UWI.Mcd; j++) cf.Add(k < n && j < cl ? fv[k * cl + j] : 0f);
                    float f0 = n > 0 ? fv[0] : 0f;   // 口: 最初の候補の 0 番 (提示 0・店 0.125/0.25/0.5/1・イベント -0.5・端子 -0.75/-1・休憩 -1.25・門 -1.5・挑戦 -1.75)
                    int pt = f0 == 0f || f0 == 0.75f ? 0 : f0 > 0f ? 1 : f0 == -0.5f ? 2 : f0 >= -1.0f ? 3 : f0 == -1.25f ? 4 : f0 == -1.5f ? 5 : 6; port[pt]++;
                }
                decs += nd;
                gr.Add(new UltraGpu.GtrjRun { seed = r.index, decOffset = (uint)off, decCount = (uint)(act.Count - off), depth = depth, weightsVer = wv, c3 = c3, c5 = c5, won = won, flags = (byte)fl });
            }
            if (Environment.GetEnvironmentVariable("GPUSIM_NO_GTRJ") != "1")   // 1 万ランのヴェスカの並べは軌跡を書かない (1 ラン約 0.27 MB)
            UltraGpu.WriteGtrj(file + ".gtrj", gr.ToArray(), ver, runs.Count > 0 ? runs[0].index : 0, st.ToArray(), nOwn.ToArray(), nCand.ToArray(), act.ToArray(), bot.ToArray(), lps.ToArray(), own.ToArray(), cid.ToArray(), cf.ToArray(), act.Count);
            string line = $"[ultra-ref] BOT の確かめ: RlBridge.Local={local}・LocalGreedy={greedy}・Dead={dead}・重みの版 {ver}・軌跡のあるラン {runs.Count - noTraj}/{runs.Count}・判断 0 のラン {zeroDec}・判断 {decs} (ラン平均 {decs / (double)Math.Max(1, runs.Count):F1})"
                        + $"・口ごと 提示 {port[0]}・店 {port[1]}・イベント {port[2]}・端子 {port[3]}・休憩 {port[4]}・門 {port[5]}" + (port[6] > 0 ? $"・挑戦 {port[6]}" : "") + $"・捨てランの軌跡 {_trajDropped}・2 回届いたラン {_trajTwice}・ほかの RL の行 {_otherRl}";
            if (dead || !local || noTraj > 0 || _otherRl > 0 || _trajTwice > 0) line += "  ← Ultra でない (止める)";
            Console.WriteLine(line);
            if (dead || !local || noTraj > 0 || _otherRl > 0) throw new Exception("本物の側が Ultra で回っていない: " + line);
            return line;
        }

        static void FinishRun(Run r, System.Collections.IList recs)
        {
            if (recs == null || recs.Count == 0) return;
            var rec = recs[recs.Count - 1];
            var t = rec.GetType();
            if ((int)t.GetField("index").GetValue(rec) != r.index) return;
            r.outcome = (int)t.GetField("outcome").GetValue(rec);
        }

        static string _navIn = "";   // [F-run]
        /// <summary>[F-run] DoNavigateFree の入力 (激化・戦闘のターンの平均 N/E・〈徒労〉・床の被弾・危険度)。 GPU の drv.nav* と比べる。</summary>
        static string NavInTag(AutoRunner ar, GameManager gm)
        {
            var t = typeof(AutoRunner); var run = gm.Run;
            try
            {
                double esc = (double)t.GetMethod("StormEscalationPerFight", P).Invoke(ar, null);
                double fn = (double)t.GetMethod("StormFightTurns", P).Invoke(ar, new object[] { run.Depth, 'N' }), fe = (double)t.GetMethod("StormFightTurns", P).Invoke(ar, new object[] { run.Depth, 'E' });
                int toil = (int)t.GetMethod("NavToilRewardless", P).Invoke(ar, new object[] { run });
                int hit = AutoRunner.EstimateFloorMaxHit(run);
                float dg = (float)t.GetMethod("FightBudgetDanger", PS).Invoke(null, new object[] { run, hit });
                var st0 = (long[])t.GetField("_runInstabilityAtStart", P).GetValue(ar);
                long D(MapSystem.FreeMove.InstabilitySource s) => GameManager.InstabilityTotals[(int)s] - st0[(int)s];
                return $";nav={esc:R},{fn:R},{fe:R},{toil},{hit},{dg:R},{D(MapSystem.FreeMove.InstabilitySource.Battle)},{D(MapSystem.FreeMove.InstabilitySource.Elite)},{D(MapSystem.FreeMove.InstabilitySource.Pursuer)},{D(MapSystem.FreeMove.InstabilitySource.Escalation)}";
            }
            catch (Exception e) { return ";nav=err:" + e.GetType().Name; }
        }

        /// <summary>--full: 行ごとに RunSt の全部を残す (重い・開発の区切りの突き合わせ用)。</summary>
        public static bool Full;
        static int _cursedNoted = -1;

        /// <summary>行の付け札: 戦闘 = 敵の id (2 体戦は + 2 体目)・点の種類。 GPU の側が部屋を始めるのに要る、 RunSt に無い物を書く。</summary>
        static string TagOf(GameManager gm, GameManager.GamePhase ph)
        {
            var mm = MapSystem.MapManager.Instance; var node = mm?.CurrentNode;
            string t = "node=" + (node != null ? ((int)node.EffectiveType).ToString() : "-");
            if (ph == GameManager.GamePhase.Combat)
            {
                var cm = CombatSystem.CombatManager.Instance;
                t += ";enemy=" + (cm?.CurrentEnemy?.id ?? "?");
                t += CmbRef.StartTag(gm);   // [F-cmb] 2 体目・戦闘の通番・嵐・本物の St の初めの値
            }
            if (ph == GameManager.GamePhase.EventEncounter) t += EventRoomRef.Tag(gm) + EventRoomRef.TagScores(gm);   // [F-ev] 地図の事実・本物の点
            t += EventRoomRef.TagAny();   // [F-ev] 前の行から選んだイベントの選択肢
            return t;
        }

        public static void Save(string f, ulong master, List<Run> runs)
        {
            if (Full) SaveFull(f + ".full", runs);
            using var w = new BinaryWriter(File.Create(f));
            w.Write(0x52554E46); w.Write(master); w.Write(runs.Count);
            foreach (var r in runs)
            {
                w.Write(r.index); w.Write(r.outcome); w.Write(r.depthMax); w.Write(r.vesca); w.Write(r.cls); w.Write(r.steps); w.Write(r.rows.Count);
                foreach (var v in r.rows) w.Write(v);
            }
        }

        static void SaveFull(string f, List<Run> runs)
        {
            using var w = new BinaryWriter(File.Create(f));
            int sz = System.Runtime.InteropServices.Marshal.SizeOf<RunSt>();
            w.Write(0x52554E53); w.Write(sz); w.Write(runs.Count);
            var buf = new byte[sz];
            foreach (var r in runs)
            {
                w.Write(r.index); w.Write(r.snaps.Count);
                for (int k = 0; k < r.snaps.Count; k++)
                {
                    var h = System.Runtime.InteropServices.GCHandle.Alloc(buf, System.Runtime.InteropServices.GCHandleType.Pinned);
                    System.Runtime.InteropServices.Marshal.StructureToPtr(r.snaps[k], h.AddrOfPinnedObject(), false); h.Free();
                    w.Write(buf); w.Write(r.tags[k] ?? "");
                }
            }
        }

        /// <summary>--full の記録を読む (Load の後に呼ぶ・RunSt の大きさが違えば止める)。</summary>
        public static void LoadFull(string f, List<Run> runs)
        {
            using var rd = new BinaryReader(File.OpenRead(f));
            if (rd.ReadInt32() != 0x52554E53) throw new Exception("全部の記録の形が違う: " + f);
            int sz = rd.ReadInt32(); int szNow = System.Runtime.InteropServices.Marshal.SizeOf<RunSt>();   // [F-run]
            if (sz != szNow && !(sz < szNow && Environment.GetEnvironmentVariable("GPUSIM_FULL_GROW") != "0")) throw new Exception($"RunSt の大きさが記録 ({sz}) と違う");   // [F-run] 末尾の drv だけが伸びた記録は 0 で埋めて読む
            int n = rd.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                int idx = rd.ReadInt32(), c = rd.ReadInt32();
                var r = runs[i]; if (r.index != idx) throw new Exception("全部の記録のラン番号が違う");
                for (int k = 0; k < c; k++)
                {
                    var buf = new byte[szNow]; Array.Copy(rd.ReadBytes(sz), buf, sz);   // [F-run]
                    var h = System.Runtime.InteropServices.GCHandle.Alloc(buf, System.Runtime.InteropServices.GCHandleType.Pinned);
                    r.snaps.Add(System.Runtime.InteropServices.Marshal.PtrToStructure<RunSt>(h.AddrOfPinnedObject())); h.Free();
                    r.tags.Add(rd.ReadString());
                }
            }
        }

        public static List<Run> Load(string f, out ulong master)
        {
            using var rd = new BinaryReader(File.OpenRead(f));
            if (rd.ReadInt32() != 0x52554E46) throw new Exception("記録の形が違う: " + f);
            master = rd.ReadUInt64(); int n = rd.ReadInt32();
            var l = new List<Run>(n);
            for (int i = 0; i < n; i++)
            {
                var r = new Run { index = rd.ReadInt32(), outcome = rd.ReadInt32(), depthMax = rd.ReadInt32(), vesca = rd.ReadInt32(), cls = rd.ReadInt32(), steps = rd.ReadInt32() };
                int c = rd.ReadInt32(); for (int k = 0; k < c; k++) r.rows.Add(rd.ReadInt32());
                l.Add(r);
            }
            return l;
        }

        public static int Show(string f, int run)
        {
            var runs = Load(f, out ulong master);
            Console.WriteLine($"master {master}・{runs.Count} ラン");
            foreach (var r in runs)
            {
                if (run >= 0 && r.index != run) continue;
                Console.WriteLine($"run {r.index}: 終わり {(AutoRunner.Outcome)r.outcome}・深さ {r.depthMax}・ヴェスカ {r.vesca}・職 {r.cls}・Step {r.steps}・変わり目 {r.rows.Count / Run.RowW}");
                if (run < 0) continue;
                for (int k = 0; k < r.rows.Count; k += Run.RowW)
                    Console.WriteLine($"  {k / Run.RowW,4}: {(GameManager.GamePhase)r.rows[k]} > {(r.rows[k + 1] == CombatEndPhase ? "CombatEnd" : ((GameManager.GamePhase)r.rows[k + 1]).ToString())}  深さ {r.rows[k + 2]} 点 {r.rows[k + 3]}  {(uint)r.rows[k + 5]:X8}{(uint)r.rows[k + 4]:X8}");
            }
            return 0;
        }
    }
}
