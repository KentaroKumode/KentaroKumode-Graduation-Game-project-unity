using System;
using System.Globalization;
using System.Reflection;
using UnityEngine;

namespace AutoTest.ParallelSweep
{
    /// <summary>親プロセスが 1 ワーカーへ渡す指示。
    ///
    /// <para>旧 Ultra の <c>UltraPortfolioCandidateJob</c> (合成シードと候補ポリシーを配っていた・2026-11-13 削除・#135)
    /// と違い、 <b>通常バッチと同じ <c>runIdx</c> の
    /// 区間を切り出すだけ</b>。 シードの作り方を変えないことが、 逐次版と digest が
    /// 一致する (＝並列版が正しいと言える) 唯一の根拠になっている。</para></summary>
    [Serializable]
    public sealed class RankMarginWorkerJob
    {
        public string label = "";
        /// <summary>焦点トラック名 (MetaPanelKind)。 <b>空文字なら Balanced アーム。</b></summary>
        public string focusTrack = "";
        /// <summary>配分を直接指定する (<c>"Shell:2,Output:3,…"</c>)。 <b>focusTrack より優先。</b>
        /// 「Balanced から 1 軸だけ −1」のような、 焦点 1 本では書けない配分を測るために要る。</summary>
        public string rankSpec = "";
        public int focusRank;
        public int runs;
        public int seedStart;
        /// <summary>AutoRunner の公開フィールド名と値。 <see cref="RankMarginWorkerConfig"/> 参照。</summary>
        public string[] configKeys = Array.Empty<string>();
        public string[] configValues = Array.Empty<string>();
        public string responsePath = "";
        public string progressPath = "";
        public string outputRoot = "";
        /// <summary>親が使ったビルドの指紋。 ワーカー側では検証しない (親が起動前に見る)。
        /// 応答へ写して残すことで、 **どのビルドで測った数字か**が結果ファイルだけで分かる。</summary>
        public string buildFingerprint = "";
        /// <summary>アイテム学習の 1 区間として走らせる時の出力先 (2026-11-04)。 空なら通常の測定。
        /// 指定すると探索 (ホールドアウト・サンプル加点) を学習バッチと同じに入れ、
        /// ラン毎の学習用記録 (<see cref="LearnRunFile"/>) をここへ書く。 <b>学習ファイルへは書かない</b>
        /// ── 合流は親が 1 か所でやる (プロセスごとに別の学習が育たないように)。</summary>
        public string learnRunsPath = "";
    }

    /// <summary>アイテム学習のラン 1 本分 (2026-11-04)。 <c>ItemLearningStats.IngestBatch</c> と
    /// <c>RunDataLogger.AppendBatch</c> が読む項目だけを持つ。 RunRec は HashSet / Dictionary を持ち
    /// JsonUtility で運べないので、 ここで配列へ詰め替える。</summary>
    [Serializable]
    public sealed class LearnRunRow
    {
        public int index;
        public int bandScore;
        public int reachedFloor;
        public bool isExploreRun;
        public long totalDamageDealt, totalDamageTaken, totalHealed, totalShieldGained;
        public string[] acquired = Array.Empty<string>();
        public string[] offered = Array.Empty<string>();
        public string[] exploreOffered = Array.Empty<string>();
        public string[] exploreAcquired = Array.Empty<string>();
        public string[] awakenedFormsKilled = Array.Empty<string>();
        // ── 診断用 (学習の合流には使わない・2026-11-04) ──
        public int deathFloor;
        public bool deathInBossFight;
        public string fatalEnemy = "";
        public int[] lowHpRiskSteps = Array.Empty<int>();
        // お金の流れ (診断用・2026-11-04)
        public int goldGained, coinsSpent, shopPurchases, shopBuyPassive, shopRerolls, shopRerollCoins, finalCoins, peakCoins, totalCombats;
        public LearnFightRow[] fights = Array.Empty<LearnFightRow>();
        /// <summary>金の内訳 (キー = 「深さ|経路」・2026-11-06)。</summary>
        public string[] goldKeys = Array.Empty<string>();
        public int[] goldVals = Array.Empty<int>();
        /// <summary>状態の記録 (10 列ずつ・AutoRunner.SnapState・2026-11-06)。</summary>
        public int[] stateSnaps = Array.Empty<int>();
        /// <summary>航行マップの層ごとの踏破 (4 列ずつ: 深さ, TileType, 数, 踏んだ数・2026-11-09)。</summary>
        public int[] mapVisit = Array.Empty<int>();
        /// <summary>[計装 2026-11-13] 嵐の層の不安定化 (12 列ずつ: 深さ, 累計, フェーズ, 内訳 取る / 激化 / 歩く / イベントのターン / 嵐を動かす,
        /// 崩れ始めた手番 (-1 = 崩れなかった), 嵐の中を歩いた歩数, 嵐で払った HP, 航行の手番・ボスの点の戦闘に入った時の値・AutoRunner.RunRec.stormLayers)。</summary>
        public int[] stormLayers = Array.Empty<int>();
        /// <summary>[計装 2026-11-14] 嵐の層の航行の判断 (10 列ずつ・列は AutoRunner.RunRec.stormNav と同じ。 第 2 巡で 5 → 10 列: ボスに入ったか・死んだ層も載る)。</summary>
        public int[] stormNav = Array.Empty<int>();
        /// <summary>[計装 2026-11-18] 嵐の層の HP と物資の流れ (12 列ずつ・列は AutoRunner.RunRec.layerFlow と同じ)。</summary>
        public int[] layerFlow = Array.Empty<int>();
        /// <summary>[計装 2026-11-10] ラン開始時に実際に入っていた整備パネルの段。</summary>
        public string metaRanks = "";
        /// <summary>[計装 2026-11-12] ラン開始時の職業 (lockWeaponFamily の測定では武器の家系)。</summary>
        public string startClass = "";
        /// <summary>[計装 2026-11-13] 深さ 6 (画面の第 4 層) の〈灰に埋もれた基地〉: 0 = 起きていない / 1 = 最初に踏んだイベントマスで起きた / 2 = 終点で安全弁が出した。</summary>
        public int ashBase;
        /// <summary>[計装 2026-11-13] 基地の版 (true = 再訪)・選んだ選択肢・起きた時の深さ 6 の航行の手番 (起きていなければ -1)・手記の最後の頁を開いたか。</summary>
        public bool ashBaseRevisit;
        public int ashBaseChoice = -1, ashBaseTurn = -1;
        public int chainMaxDepth, chainRepeats, chainGuardHits, rebootFired, overclockFired, detonateFired, justGuardFired, bleedSpendFired, bleedExecuteFired, burstFired, burstBreakFired, critOverflowFired, critExecuteFired, critRefireFired, focusAttempted, focusCritted, renkiSpentTotal, deckDisposeFired, deckShuffleFired, roleFormedFired, roleOmniFired, skipFired, skipGold, axisRerollFired, rewardPicks, rewardSkips, mainAxisPicks, weaponChainFired, weaponExecuteFired, weaponGaryoFired, weaponBashFired, guardEchoFired;
        public string chainPath = "", heatBurstInfo = "", attackSumInfo = "";
        public bool ashBaseOpened;
        /// <summary>[計装 2026-11-14] 〈徒労〉の記録 (AutoRunner.RunRec と同じ意味): 掛かった通常の戦闘の勝ち・止めた品のドロップ・開けた宝箱・〈徒労〉で空だった宝箱。</summary>
        public int toilNothingBattles, toilBlockedDrops, chestsOpened, toilEmptyChests;
        /// <summary>[計装 2026-11-17・引きの質] 入った店の棚 (AutoRunner.RunRec.shelves と同じ・最初の 8 回)。</summary>
        public string[] shelves = Array.Empty<string>();
        /// <summary>[計装 2026-11-17] ラン開始時に実際に効いていた方策の設定 (AutoRunner.PolicySignature)。</summary>
        public string policySig = "";

        public static LearnRunRow From(AutoRunner.RunRec r)
        {
            string[] A(System.Collections.Generic.HashSet<string> s)
            {
                if (s == null || s.Count == 0) return Array.Empty<string>();
                var a = new string[s.Count]; s.CopyTo(a); return a;
            }
            return new LearnRunRow
            {
                index = r.index, bandScore = r.bandScore, reachedFloor = r.reachedFloor,
                isExploreRun = r.isExploreRun,
                totalDamageDealt = r.totalDamageDealt, totalDamageTaken = r.totalDamageTaken,
                totalHealed = r.totalHealed, totalShieldGained = r.totalShieldGained,
                acquired = A(r.acquiredItemsEver), offered = A(r.offeredItemsEver),
                exploreOffered = A(r.exploreOfferedEver), exploreAcquired = A(r.exploreAcquiredEver),
                awakenedFormsKilled = A(r.awakenedFormsKilled),
                deathFloor = r.deathFloor, deathInBossFight = r.deathInBossFight, fatalEnemy = r.fatalEnemy ?? "",
                lowHpRiskSteps = r.lowHpRiskSteps != null ? (int[])r.lowHpRiskSteps.Clone() : Array.Empty<int>(),
                goldGained = r.totalGoldGained, coinsSpent = r.totalCoinsSpent, shopPurchases = r.shopPurchases,
                shopBuyPassive = r.shopBuyPassive, shopRerolls = r.shopRerolls, shopRerollCoins = r.shopRerollCoins,
                finalCoins = r.finalCoins, peakCoins = r.peakCoins, totalCombats = r.totalCombats,
                fights = Fights(r.combats),
                goldKeys = r.goldKeys ?? Array.Empty<string>(), goldVals = r.goldVals ?? Array.Empty<int>(),
                stateSnaps = r.stateSnaps != null ? r.stateSnaps.ToArray() : Array.Empty<int>(),
                mapVisit = r.mapVisit != null ? r.mapVisit.ToArray() : Array.Empty<int>(),
                stormLayers = r.stormLayers != null ? r.stormLayers.ToArray() : Array.Empty<int>(),
                stormNav = r.stormNav != null ? r.stormNav.ToArray() : Array.Empty<int>(),
                layerFlow = r.layerFlow != null ? r.layerFlow.ToArray() : Array.Empty<int>(),
                metaRanks = r.metaRanks ?? "",
                startClass = r.startClass ?? "",
                ashBase = r.ashBase, ashBaseRevisit = r.ashBaseRevisit, ashBaseChoice = r.ashBaseChoice, chainMaxDepth = r.chainMaxDepth, chainRepeats = r.chainRepeats, chainGuardHits = r.chainGuardHits, rebootFired = r.rebootFired, overclockFired = r.overclockFired, detonateFired = r.detonateFired, justGuardFired = r.justGuardFired, bleedSpendFired = r.bleedSpendFired, bleedExecuteFired = r.bleedExecuteFired, burstFired = r.burstFired, burstBreakFired = r.burstBreakFired, critOverflowFired = r.critOverflowFired, critExecuteFired = r.critExecuteFired, critRefireFired = r.critRefireFired, focusAttempted = r.focusAttempted, focusCritted = r.focusCritted, renkiSpentTotal = r.renkiSpentTotal, deckDisposeFired = r.deckDisposeFired, deckShuffleFired = r.deckShuffleFired, roleFormedFired = r.roleFormedFired, roleOmniFired = r.roleOmniFired, skipFired = r.skipFired, skipGold = r.skipGold, axisRerollFired = r.axisRerollFired, rewardPicks = r.rewardPicks, rewardSkips = r.rewardSkips, mainAxisPicks = r.mainAxisPicks, weaponChainFired = r.weaponChainFired, weaponExecuteFired = r.weaponExecuteFired, weaponGaryoFired = r.weaponGaryoFired, weaponBashFired = r.weaponBashFired, guardEchoFired = r.guardEchoFired, chainPath = r.chainPath ?? "", heatBurstInfo = r.heatBurstInfo ?? "", attackSumInfo = r.attackSumInfo ?? "", ashBaseTurn = r.ashBaseTurn,
                ashBaseOpened = r.ashBaseOpened,
                toilNothingBattles = r.toilNothingBattles, toilBlockedDrops = r.toilBlockedDrops, chestsOpened = r.chestsOpened, toilEmptyChests = r.toilEmptyChests,
                shelves = r.shelves != null ? r.shelves.ToArray() : Array.Empty<string>(), policySig = r.policySig ?? "",
            };
        }

        private static LearnFightRow[] Fights(System.Collections.Generic.List<AutoRunner.CombatRec> cs)
        {
            if (cs == null || cs.Count == 0) return Array.Empty<LearnFightRow>();
            var a = new LearnFightRow[cs.Count];
            for (int i = 0; i < cs.Count; i++)
            {
                var c = cs[i];
                a[i] = new LearnFightRow
                {
                    enemyId = c.enemyId ?? "", floor = c.floor, isBoss = c.isBoss, won = c.won, end = c.isFightEnd,
                    turns = c.turns, hpBefore = c.hpBefore, hpAfter = c.hpAfter, maxHp = c.playerMaxHpEnd,
                    dealt = c.damageDealt, taken = c.damageTaken, enemyMaxHp = c.enemyMaxHP,
                    key = c.encounterKey ?? "",
                    dmgParts = c.dmgParts ?? Array.Empty<int>(),
                    fbDecided = c.fbDecided, fbTurns = c.fbTurns, fbKillTurns = c.fbKillTurns,
                    hpLedger = c.hpLedger ?? Array.Empty<float>(), shownFloor = c.shownFloor,
                    axisAtStart = c.axisAtStart ?? Array.Empty<int>(),
                    mainPred = c.mainPred, mainPredCorr = c.mainPredCorr, mainActual = c.mainActual,
                    atkHist = c.atkHist ?? Array.Empty<int>(),
                    escRises = c.escRises, instEsc = c.instEsc, downs = c.downs,
                    heavyHits = c.heavyHits, heavyTaken = c.heavyTaken, heavyMax = c.heavyMax,
                    stormIn = c.stormIn, stormPhase = c.stormPhase, stormInst = c.stormInst,
                    maxTurnLanded = c.maxTurnLanded, maxTurnRequested = c.maxTurnRequested, held = c.held ?? Array.Empty<string>(),
                    fin = c.fin ?? Array.Empty<int>(),
                    lastCause = c.isFightEnd && !c.won ? (int)c.deathCause : -1,
                    takenSrc = TakenSrc(c.playerDamageBySource),
                };
            }
            return a;
        }

        /// <summary>[計装 2026-11-18] 被ダメの出どころ (DeathCause の番号ごとの量・0 の末尾は詰める)。</summary>
        private static int[] TakenSrc(System.Collections.Generic.Dictionary<ItemSystem.PassiveSkills.DeathCause, int> m)
        {
            if (m == null || m.Count == 0) return Array.Empty<int>();
            int n = 0;
            foreach (var kv in m) if (kv.Value != 0) n = Math.Max(n, (int)kv.Key + 1);
            var a = new int[n];
            foreach (var kv in m) if ((int)kv.Key >= 0 && (int)kv.Key < n) a[(int)kv.Key] = kv.Value;
            return a;
        }

        public AutoRunner.RunRec ToRunRec()
        {
            var r = new AutoRunner.RunRec
            {
                index = index, bandScore = bandScore, reachedFloor = reachedFloor, isExploreRun = isExploreRun,
                totalDamageDealt = totalDamageDealt, totalDamageTaken = totalDamageTaken,
                totalHealed = totalHealed, totalShieldGained = totalShieldGained,
            };
            r.acquiredItemsEver.UnionWith(acquired ?? Array.Empty<string>());
            r.offeredItemsEver.UnionWith(offered ?? Array.Empty<string>());
            r.exploreOfferedEver.UnionWith(exploreOffered ?? Array.Empty<string>());
            r.exploreAcquiredEver.UnionWith(exploreAcquired ?? Array.Empty<string>());
            r.awakenedFormsKilled.UnionWith(awakenedFormsKilled ?? Array.Empty<string>());
            return r;
        }
    }

    /// <summary>戦闘 1 回分の診断用の記録 (CombatRec の写し)。</summary>
    [Serializable]
    public sealed class LearnFightRow
    {
        public string enemyId = "";
        public int floor, turns, hpBefore, hpAfter, maxHp, dealt, taken, enemyMaxHp;
        public bool isBoss, won, end;
        public string key = "";   // 戦闘名の鍵 (EncounterDangerStats・2026-11-05)
        /// <summary>与ダメの内訳 [武器, 攻撃の出目, 攻撃+N, 主攻撃の与ダメ, 固定ダメ, 追撃, 出目由来の攻撃, 毒, 出血, 臨界の爆発] (2026-11-06)。
        /// 毒と爆発は固定ダメの内数、 出血は固定ダメの外 (敵 HP を直接引く)。</summary>
        public int[] dmgParts;
        /// <summary>[計装 2026-11-10] 配線を決めたターン数 / うち防ぎ切りの規則の対象 / うち今ターン撃破。</summary>
        public int fbDecided, fbTurns, fbKillTurns;
        /// <summary>[計装 2026-11-10] 敵の HP を実際に減らした量の経路別 (CombatSystem.EnemyHpLedger の添字)。 dmgParts とは数えた時点が違う
        /// (こちらは回避・シールド・踏みとどまり・はみ出しの後)。</summary>
        public float[] hpLedger;
        /// <summary>[計装 2026-11-10] 見せる層 (currentFloor)。 floor は深さ。</summary>
        public int shownFloor;
        /// <summary>[計装 2026-11-10] 段の開始時の偏重 6 軸の品の数 (会心・出血・毒・臨界・充電・シールド)。</summary>
        public int[] axisAtStart;
        /// <summary>[計装 2026-11-10 V3 mainCorr] 攻撃したターンの主攻撃の 見積もり / 比を掛けた見積もり / 実際 (DamageBreakdown[7] の増分) の合計。</summary>
        public float mainPred, mainPredCorr, mainActual;
        /// <summary>[計装 2026-11-10] 配線のターン数を攻撃の本数 0/1/2/3+ で数えたもの。</summary>
        public int[] atkHist;
        /// <summary>[計装 2026-11-10] 黎明の溜める形で、 攻撃したターンに乗った溜め (%)。</summary>
        /// <summary>[計装 2026-11-13] この戦闘でエスカレーションの段が上がった数 (ボス戦も) / そこから溜まった不安定化ポイント (end の行だけ)。</summary>
        public int escRises, instEsc;
        /// <summary>[計装 2026-11-14] この戦闘 (ヴェスカは段) でボスがダウンしたターンの数。 Tools/boss_loss_report.py が読む。</summary>
        public int downs;
        /// <summary>[計装 2026-11-14] この戦闘 (段) で撃たれた大技を受けた回数 / 大技で受けた HP の合計 (防御・シールドの後) / 最大の 1 発 (AutoRunner.CombatRecord と同じ)。</summary>
        public int heavyHits, heavyTaken, heavyMax;
        /// <summary>[計装 2026-11-14・嵐の航行] 戦闘が始まった時の嵐: -1 = 不安定化の時計の層でない / 0 = 嵐の外 / 1 = 嵐の中 (敵に〈嵐〉)。 と、 その時のフェーズ (0〜4)・不安定化の累計。</summary>
        public int stormIn = -1, stormPhase, stormInst;
        /// <summary>[計装 2026-11-17・体験の物差し] 1 ターンに敵の HP を減らした量の最大 (入った量 / 要求した量・AutoRunner.CombatRec と同じ)。</summary>
        public int maxTurnLanded, maxTurnRequested;
        /// <summary>[計装 2026-11-17] ボス戦の開始時の持ち物 (ボス戦の終わりの行だけ・それ以外は空)。</summary>
        public string[] held = Array.Empty<string>();
        /// <summary>[計装 2026-11-18] 戦闘の終わりの診断 (10 列・AutoRunner.CombatRec.fin と同じ)。</summary>
        public int[] fin = Array.Empty<int>();
        /// <summary>[計装 2026-11-18] 負けた戦闘のとどめの出どころ (ItemSystem.PassiveSkills.DeathCause の番号・勝った戦闘と途中の段は −1)。</summary>
        public int lastCause = -1;
        /// <summary>[計装 2026-11-18] この戦闘の被ダメの出どころ別の量 (DeathCause の番号が添字・CombatManager.BuildDamageBreakdown)。</summary>
        public int[] takenSrc = Array.Empty<int>();
    }

    [Serializable]
    public sealed class LearnRunFile
    {
        public int seedStart;
        public LearnRunRow[] runs = Array.Empty<LearnRunRow>();
    }

    /// <summary>ワーカー 1 プロセス分の返答。</summary>
    [Serializable]
    public sealed class RankMarginWorkerResponse
    {
        public string label = "";
        public int seedStart;
        public int runs;
        public int valid;
        public int clears;
        public double stageSum;
        /// <summary>ラン毎の到達段。 <c>runIdx = seedStart + i</c>。 無効ランは −1。</summary>
        public int[] bandScores = Array.Empty<int>();
        /// <summary>ラン毎の <c>deterministicDigest</c>。 逐次版との突き合わせに使う。</summary>
        public string[] digests = Array.Empty<string>();
        public bool completedNormally;
        public string failureCode = "";
        public string buildFingerprint = "";
        /// <summary><b>ワーカーが実際に走った設定</b> (name=value を改行区切り)。
        /// 親が「送ったつもり」の値ではなく、 <b>適用後にフィールドへ入っていた値</b>を読む。
        /// 2026-09-13 に <c>useMutualAttackPipeline</c> の運び漏れで 170,000 ラン を
        /// 旧戦闘経路で測って捨てた ── 運搬は見えないと必ず漏れる。</summary>
        public string effectiveState = "";
        /// <summary>[2026-11-12 #118] アームの終わりに BOT が読んでいた学習 (帯のフォルダ名・序列の出どころ・危険度)。</summary>
        public string learningRead = "";
        /// <summary>[2026-11-12 #118] 手書きの序列 (学習データなし) で走ったか。 親はサマリーにはっきり出す。</summary>
        public bool learningFallback;
        // 救済の発動数。 **ログでは数えられない** ── バッチ中は logEnabled=false なので、
        //   「ログに出ていない＝発動していない」は成り立たない。 計数で返す。
        public long torchRevivals;
        public long lastStandRevivals;
        public long fleuretRevivals;
        /// <summary>救済で戻した HP の合計 (灯火・ラストスタンドのみ)。
        /// <b>「値を変えたのに効いていない」を数字で切り分けるために要る。</b>
        /// 発動数が同じでも配った HP が変わっていなければ、 変更が届いていない。</summary>
        public long revivalHpRestored;
        /// <summary>兵站 r10: 物資で払った回数と物資の総消費。</summary>
        public long provisionPayments;
        public long provisionSpent;
        /// <summary>金庫 r10: 層跨ぎの倍化回数 / 増えたゴールド / 上限に当たった回数。</summary>
        public long vaultDoublings;
        public long vaultGoldGained;
        public long vaultCapHits;
        /// <summary>被ダメの内訳 (CombatSystem.GuardDiag)。</summary>
        public long guardAtkBefore;
        public long guardAtkAfter;
        public long guardBlockSum;
        public long guardLossBase;
        public long guardAttacks;
        public long guardFullyBlocked;
        /// <summary>〈剛胆〉: エリート戦に入った回数 / 追加ドロップ数。</summary>
        public long valorEliteFights;
        public long valorEliteDrops;
        // 逐次版のレポート末尾と同じ数字を出すための計数。
        public long plunderDrops;
        public long robberyAttempts;
        public long robberyWins;
        public long robberyLosses;
        public long robberyLootTotal;
        /// <summary>強盗を撃った層の分布 (index 0 = 1層)。 **どこで誤爆しているかを数字で見る。**</summary>
        public long[] robberyByFloor = new long[7];
        /// <summary>ボス突入時の状態 (index = 層)。 休憩で戻らない資源の消耗を見る。</summary>
        public long[] bossEntryCount = new long[9];
        public long[] bossEntryProvision = new long[9];
        public long[] bossEntryProvisionTier = new long[9];
        public long[] bossEntryConsumables = new long[9];
        public long[] bossEntryHpPct = new long[9];
        public long[] bossEntryPassives = new long[9];
        public long[] bossEntryPower = new long[9];
        /// <summary>強盗の戦利品のうち実際に所持へ入った数 (重複スキップを除く)。</summary>
        public long robberyLootApplied;

        /// <summary>〈門〉の 3 工程 (2026-09-14)。 **「払った」と「払えなかった」を分ける。**
        /// accept=true を渡しても資源が足りなければ欠陥が付くので、
        /// 分けないとアームの結果が「払えた率 × 代償の重さ」の混合になる。</summary>
        public long gateReached;
        public long gateBloodPaid, gateRelicsPaid, gateTransferPaid;
        public long gateProvisionBefore, gateProvisionAfter;
        public long gateMaxHpPaid, gateRelicsBurned;

        /// <summary>[計装 2026-09-14] atkBase の <c>パッシブ加算</c> の内訳。
        /// 3 つの配列は添字が対応する (SkillId / 合計加算量 / 発火回数)。
        /// <b>発火回数を一緒に返すのが要点</b> ── <c>RegisterSkill</c> は
        /// 別アイテム由来の同名スキルを重複登録して<b>その回数だけ発火させる</b>ので、
        /// 「1 回 +6 の筋力」が実は毎ターン何回鳴っているのかは回数でしか分からない。</summary>
        /// <summary>[計装] 剣の舞 4 枚集約が成立したラン数と、 成立した層の分布。</summary>
        /// <summary>[計装] atkBase の内訳 (全戦闘の累計)。
        /// [0]件数 [1]武器素火力 [2]攻撃端子出目 [3]パッシブ加算 [6]atkBase [7]与ダメ。
        /// <b>配線 : フラットの比をここから直接読む</b> (素火力は比から除く)。</summary>
        public double[] damageBreakdown = new double[20];
        /// <summary>[計装] エリートが何を余分に配っているかの切り分け用 (2026-09-14)。
        /// 報酬倍率 (ゴールド) を ×1.3〜×1.8 で振っても傾きが 2〜3pt しか動かなかったので、
        /// <b>主因はゴールドではない</b>。 取得物を経路別に数えて一意に決める。</summary>
        public long goldGained;
        public long consumablesAcquired;
        public long combatTurnsTotal;
        public string[] passiveSourceNames = Array.Empty<string>();
        public long[] passiveSourceCounts = Array.Empty<long>();
        public long swordDanceTransforms;
        /// <summary>[計装] パッシブ枠の総数 / LEGENDARY 帯を引いた数 / 剣の舞へ差し替えた数。</summary>
        public long passiveSlotsRolled, passiveSlotsLegendary, danceSwaps;
        public long danceOffered, danceAcquired;
        /// <summary>[計装] パッシブの提示/取得 (レアリティ別・index = ItemRarity)。</summary>
        public long[] offeredByRarity = new long[8];
        public long[] acquiredByRarity = new long[8];

        /// <summary>[計装] ヴェスカ連戦の段別 (0=p1..3=p4)。
        /// 突入数 / 突入時 残HP% の合計 / 消耗品使用数。
        /// <b>段の勝率だけでは「消耗させているか」が分からない。</b></summary>
        public long[] vescaPhaseEntries = new long[4];
        public double[] vescaPhaseHpSum = new double[4];
        public long[] vescaPhaseConsumables = new long[4];
        public long[] swordDanceByFloor = new long[9];

        public string[] attackBonusSkills = Array.Empty<string>();
        public long[] attackBonusAmounts = Array.Empty<long>();
        public long[] attackBonusCalls = Array.Empty<long>();
        /// <summary>[計装] 最終戦 (8 層) だけの内訳。 全戦闘の平均と混ぜないこと。</summary>
        public string[] attackBonus7FSkills = Array.Empty<string>();
        public long[] attackBonus7FAmounts = Array.Empty<long>();
        public long[] attackBonus7FCalls = Array.Empty<long>();
        /// <summary>[計装] 最終戦だけの atkBase 内訳 (CombatStats.DamageBreakdown7F)。</summary>
        public double[] damageBreakdown7F = new double[20];

        /// <summary>[計装 2026-09-19] 戦闘の種類別 (0 雑魚 / 1 エリート / 2 ボス) の結果 (CombatSystem.SkillDiag)。
        /// 配線方策を替えたアームどうしで、 どの戦闘で技量が効いているかを見る。</summary>
        public long[] skillFights = new long[3];
        public long[] skillDeaths = new long[3];
        public long[] skillTurns = new long[3];
        public double[] skillHpLostPct = new double[3];
        /// <summary>[計装 2026-09-19] シールドの出どころ別 (CombatSystem.ShieldDiag)。
        /// 名前ごとに [雑魚, エリート, ボス] の 3 要素を平らに並べる。</summary>
        public string[] shieldSrcNames = Array.Empty<string>();
        public long[] shieldSrcAmounts = Array.Empty<long>();
        public long[] shieldSrcCounts = Array.Empty<long>();
        /// <summary>[計装] ボス別 (SkillDiag.ByBoss)。 名前ごとに [戦闘数, 総ターン, 10T 未満, 死亡] の 4 要素。</summary>
        public string[] bossNames = Array.Empty<string>();
        public long[] bossStats = Array.Empty<long>();
        /// <summary>[計装] ボス別の敵HP の減り方 (SkillDiag.BossDmg)。 名前ごとに 9 要素。</summary>
        public string[] bossDmgNames = Array.Empty<string>();
        public double[] bossDmg = Array.Empty<double>();
        /// <summary>[計装] 与ダメ出どころ別 (DmgSourceDiag)。 名前ごとに Width 個、 全戦闘とボス戦で別配列。</summary>
        /// <summary>[計装] 層 × 種類別の戦闘 (SkillDiag.ByFloorKind / ByFloorKindHpLost をそのまま)。</summary>
        public long[] floorKind = Array.Empty<long>();
        public double[] floorKindHpLost = Array.Empty<double>();
        /// <summary>[計装] エリートを選んだ理由別 (SkillDiag.EliteReason をそのまま)。</summary>
        public double[] eliteReason = Array.Empty<double>();
        /// <summary>[計装] FinishCombat の再入回数 (SkillDiag.FinishCombatReentry)。
        /// <b>0 でなければ層別の戦闘数・死亡数が二重に積まれている</b>。</summary>
        public long finishCombatReentry;
        /// <summary>敵 HP の減りの経路・品別 (<see cref="CombatSystem.HpLossDiag"/>)。 名前 × (種類 3 × 層 5) を平らに並べる。</summary>
        public string[] hpLossNames = Array.Empty<string>();
        public double[] hpLoss = Array.Empty<double>();
        public string[] dmgSrcNames = Array.Empty<string>();
        public double[] dmgSrcAll = Array.Empty<double>();
        public double[] dmgSrcBoss = Array.Empty<double>();
        /// <summary>[計装 2026-11-11] ヴェスカ連戦だけの与ダメ増加の出どころ (dmgSrcNames と同じ並び) ・倍率の段 (CombatStats.DamageStages7F)・被ダメのカット (GuardDiag.Cut7F)。</summary>
        public double[] dmgSrcVesca = Array.Empty<double>();
        public double[] damageStages7F = Array.Empty<double>();
        public double[] cut7F = Array.Empty<double>();
        /// <summary>[計装 2026-11-12 #103] ヴェスカ〈停滞する時間〉で止まった端子 (GuardDiag.Stag7F・段 × 8 の並びはそちらの注記)。</summary>
        public double[] stag7F = Array.Empty<double>();
        /// <summary>[計装 2026-11-12] 端子ごとの使われ方 (<see cref="CombatSystem.TerminalDiag"/>)。 名前 × TerminalDiag.Width を平らに並べる。</summary>
        public string[] termDiagNames = Array.Empty<string>();
        public double[] termDiag = Array.Empty<double>();
        /// <summary>[計装 #106] 場面 (通常・エリート・ボス・店) ごとの [提示, 何も取らなかった] と、 末尾に終わったラン数 (<see cref="CombatSystem.TerminalDiag.Scenes"/>)。</summary>
        public long[] termScenes = Array.Empty<long>();
        /// <summary>[計装 #106] 「取られなかった端子 + タブ + 代わりに取られた端子」と回数 (<see cref="CombatSystem.TerminalDiag.Pairs"/>)。</summary>
        public string[] termPairKeys = Array.Empty<string>();
        public long[] termPairCounts = Array.Empty<long>();
        /// <summary>[計装 #106] BOT の端子の値付け (<see cref="TerminalPolicyDiag"/>)。 名前 × TerminalPolicyDiag.Width を平らに並べる。</summary>
        public string[] termPolicyNames = Array.Empty<string>();
        public double[] termPolicy = Array.Empty<double>();
        /// <summary>[計装 2026-11-12・#35] 追跡者に捕まった後の結果 (<see cref="GameLoop.NavDiag"/>)。 型の名前 × NavDiag.Width を平らに並べる。</summary>
        public string[] navDiagNames = Array.Empty<string>();
        public double[] navDiag = Array.Empty<double>();
    }

    /// <summary>AutoRunner の設定をプロセス間で運ぶ。
    ///
    /// <para><b>なぜ反射か。</b> 逐次版の設定は EditorPrefs 由来の 20 個ほどのフィールドで、
    /// これを job 型に手で並べると<b>フィールドを増やした日に片方だけ古くなる</b>。
    /// 名前と値で運んでフィールドへ流し込めば、 運搬側は増減を知らなくて済む。</para>
    ///
    /// <para>対応する型は bool / int / float / string / enum のみ。 それ以外は捨てて警告を出す
    /// ── 黙って落とすと「設定したつもりが効いていない」という一番読めない事故になる。</para></summary>
    public static class RankMarginWorkerConfig
    {
        public static void Apply(AutoRunner runner, string[] keys, string[] values)
        {
            if (runner == null || keys == null || values == null) return;
            int n = Mathf.Min(keys.Length, values.Length);
            for (int i = 0; i < n; i++)
            {
                string key = keys[i];
                if (string.IsNullOrEmpty(key)) continue;
                // 「superAI.winHpWeight」のようにドットで入れ子のフィールドも指せる (2026-11-05)。
                object target = runner;
                string leaf = key;
                int dot = key.IndexOf('.');
                while (dot > 0 && target != null)
                {
                    var holder = target.GetType().GetField(leaf.Substring(0, dot), BindingFlags.Public | BindingFlags.Instance);
                    target = holder?.GetValue(target);
                    leaf = leaf.Substring(dot + 1);
                    dot = leaf.IndexOf('.');
                }
                FieldInfo f = target?.GetType().GetField(leaf,
                    BindingFlags.Public | BindingFlags.Instance);
                if (f == null)
                {
                    Debug.LogWarning("[RankMarginWorker] 未知の設定フィールド: " + key);
                    continue;
                }
                if (!TryConvert(f.FieldType, values[i], out object parsed))
                {
                    Debug.LogWarning("[RankMarginWorker] 変換できない設定: "
                        + key + "=" + values[i] + " (" + f.FieldType.Name + ")");
                    continue;
                }
                f.SetValue(target, parsed);
            }
        }

        /// <summary>戦闘の条件を決める要のフィールドを、 <b>適用後の実値</b>で読み出す。
        /// 「送ったつもり」ではなく「入っていた値」を返すのが要点。</summary>
        public static string DescribeEffective(AutoRunner runner)
        {
            if (runner == null) return "";
            string[] watched =
            {
                "wiringSkill", "ultraProfile", "UltraLoadedResource", "metaBuffMode", "itemPickMode",
                "enableAllDebuffs",
                "shieldAbsorbsUnmitigable", "suppressFacePartOffers", "robberyBlocksShops",
                "challengeScoreTarget", "masterSeed", "rawTierRatio",
                "learnBotAi", "learnTier",
                // **2026-09-14: ここへ足し忘れて 60,000 ラン を捨てた。**
                //   自作ドライバが useIttBeta を送っておらず、 既定 false のまま走った
                //   (Editor の並列ランナーは True を運んでいた)。 アイテム評価の推定量が
                //   変わるので BOT の買い物が全層で変わり、 Balanced が 28.6% → 17.0% へ落ちた。
                //   監視リストに無い項目は<b>食い違っても画面に出ない</b> ──
                //   運ぶ可能性のあるフィールドは全部ここに並べること。
                "useIttBeta", "lockWeaponFamily", "metaBuildAxis", "sweepAllMetaAxes",
                "challengeSpec", "metaRankSpec", "MetaLoadoutApplied",
                "robberySurcharge", "robberyFinalShopOnly", "robberyProvisionCost", "bossTraceFloor",
                // 〈門〉の 3 工程 (2026-09-14)。 アームごとに切り替えるので**必ず印字する**
                //   ── 送ったつもりの値ではなく、 入っていた値を読む。
                "gateBotPaysBlood", "gateBotPaysRelics", "gateBotPaysTransfer", "gateBotSkipsAll",
                "gateRepairDrainPct", "gateIgnitionAttackCutPct", "gatePierceRate",
                "gateProvisionReserveFromFloor", "saberWaltzShopBias", "enemyAttackSpec", "enemyAttackMul", "enemyHpSpec", "eliteUpgradePctOverride", "eliteRewardMul", "flatAttackMul",
                // 航行配点のエリート評価 (2026-09-15)。 BOT の手そのものを変えるので必ず印字する。
                "eliteNavBase", "eliteNavHpBonus", "navEliteCost",
                // 戦闘報酬の配分 (2026-09-15)。 **3 つはセットで意味を持つ** ので 3 つとも印字する
                //   ── ドロップだけ運んで金を運び忘れると「供給が減っただけ」を測ることになる。
                "eliteDropRate", "normalDropRate", "combatGoldScale",

                // 低HP 忌避ゲート (2026-09-15)。 BOT が戦闘を踏むかどうかを直接決める。
                "navBlockCredit", "navSafetyFights", "navGoldComfort", "navTileDanger", "navDangerFloor", "valorSlayerOff", "saleBonusHiPct", "saleBonusLoPct", "rerollKeepsSale", "itemPriceAdd",
                // リロールの量と代金 (2026-09-17)。 **上限と価格は別々に運ぶ** ── 棚が 12 枠固定で
                //   リロールが補給を兼ねているので、 回数を削ると「金が浮く」と「供給が減る」が混ざる。
                "rerollHardCap", "rerollPriceScale",
                // 序列の単位 (2026-09-17)。 **RawPt は準パワーの単位ごと変える** ので
                //   PowerCuts も連動する ── 運び漏らすと別の序列で測ったことになる。
                "ittRawPt",
                // リロール停止則 (2026-09-17)。 **3 本はセット** ── 規則だけ運んで事前値を
                //   運び忘れると、 別の停止位置で測ったことになる。
                "rerollStopRule", "rerollShelfValue", "rerollPriorWeight",
                "phase3BeforeReroll", "rerollCurveFirst", "rerollCurveStep",
                // 計測でイベントを切っているか (2026-11-05)。 クリア率の意味が変わるので必ず印字する。
                "suppressEvents", "suppressConvictionChain", "freeNavScout", "navLearnedDanger", "navSnowball", "measureNoExplore",
                // 2026-11-10: 配線が与ダメの倍率を読むか (−1 = 技量に従う) と実効値・軸に寄せる方策・配布の有無 (配布は使わない前提を確かめる)
                "v3.readOutgoingMult", "ReadOutgoingMultEffective", "buyAxisFocus", "buyAxisFocusBonus", "buyBranchFocus", "botBanItemIds",
                "axisPackageAxis", "axisPackageCount", "v3.hpLedger", "predTrace",
                // 2026-11-10: 主攻撃の見積もりを実績の比で掛け直すか・2026-11-21: 最初の武器の指定
                "v3.mainCorr", "weaponTierCap", "forceStartWeapon", "vescaDiceForce",
                "pursuerNoReward", "pursuerAtkMul", "pursuerHpAdd", "pursuerSupply", "navFear", "navFearMacro", "navFearRange",
                // 2026-11-12: 縄張りの作り (追跡者が縄張りの外へ出るか・縄張りの宝の中身・BOT が宝を取りに行くしきい値)
                "pursuerLeavesTerritory", "territoryTreasure", "territoryTreasureHpMargin", "navTerritoryDetour",
                // 2026-11-13: 縄張りを避ける道の保証 (縄張りを削るか)
                "territoryKeepBypass",
                // 2026-11-13: 灰燼の王を倒したことがある記録として走るか (True = 深さ 6 の基地は再訪の版で手記を開いて深さ 7 へ・False = はじめて = 第 4 層のクリアで終わる)
                "ashKingBeatenEver",
                // 2026-11-13: 天候の作り (True = 嵐・False = 旧い前線で始点は左端 = main と同じ)
                "stormEnabled",
                // 2026-11-13 二版: 嵐の時計 (Instability = 不安定化ポイント・Turns = 手番で進む storm-boss の作り)
                "stormClock",
                // 2026-11-10: 測定用の物差し (主攻撃 / 毒・出血・爆発の倍率)。 送った値と、 ラン開始時に本体へ入れた値
                "probeMainMult", "ProbeMainMultApplied", "probePassiveMult", "ProbePassiveMultApplied",
                // 2026-11-12 (#107): 配線が収支で決まる敵のパッシブと〈吸血〉を読むか (−1 = 技量に従う) と実効値・内訳
                "v3.readEnemyPassives", "ReadEnemyPassivesEffective", "v3.enemyPassiveMask",
                // 2026-11-12 (#105): 山札の 2 ターン先読み (既定 OFF) と、 その範囲・候補数・標本数
                "deckLookahead", "deckLookaheadBossOnly", "deckLookaheadTopK", "deckLookaheadSamples", "deckLookaheadProbe",
                // 2026-11-12: 挑戦カードを 1 枚ずつ受ける測定の口 (〈金で殴る〉の BOT の値は 2026-11-22 に札ごと撤去)
                "challengeForce",
                // 2026-11-23: 品の知識を一部だけ持つ人 (ITT の N% を隠す)
                "ittMaskPct",
                // 2026-11-12 (#118): 挑戦の難易度 (v3_queue の腕が振る値) と、 BOT が読む学習の帯の固定・欠けたら止めるか
                "challengeCardDifficulty", "botLearningBandOverride", "failOnMissingLearning",
                // 2026-11-12 (#95 / #20 / #41 / #102 / #108): 腕ごとに切り替える測定の口。 送った値と、 ラン開始時に本体へ入れる値
                "enemyArmorPenSpec", "EnemyArmorPenOverrideApplied",
                "challengeCardPickByAxis",
                "terminalsLeaveDeck", "randomGrantTerminals",
                // 2026-11-12 (#102 第 2 弾): 端子の調整を元の値へ戻す腕 (0 / False = 今の値)
                "terminalHealMul", "terminalArresterNeed", "terminalFirstAidLeavesRunDeck",
                // 2026-11-13 (#117): 端子の撃破のボーナスを旧い条件 (攻撃したターンの主攻撃までの撃破だけ) へ戻す腕 (False = 今の作り)
                "terminalKillNeedsAttack",
                // 2026-11-13: 戦闘の規則の 3 つの口 (True = 新しい規則・3 つとも False = 旧い規則 = main と同じ)
                "handCarry", "handKeepPolicy", "EffectiveHandKeepPolicy", "bossDown", "depth3Heavy",
                // 2026-11-14 (#141): ボスのダウンの狙い方 (None = 既定・今まで / Aim = 大技が 2 ターン後なら待つ手も比べる)。 残す印の Planned は上の handKeepPolicy
                "downAimPolicy", "downAimGainShare",
                // 2026-11-26: BOT が「割る時でダウンの種類が決まる」規則を知っているか (True = 既定 / False = 旧い規則のつもりで見積もる・本体の規則は変えない)
                "downTimingAware",
                // 2026-11-26: 振り直しを大事なターン (大ダウン・今割れば大技が止まる) に集める (True = 既定 / False = 今までの振り直し)
                "downRerollPlan",
                // 2026-11-26: 混乱ゲージの温存のための攻撃 0 本の待ち (True = 既定・⑯)・支度の得の割合 (0.5 = 既定)
                "downGaugeNoAttackHold", "downGaugeReadyShare", "lethalParryEnabled",
                // 2026-11-27: END2 を狙う (True = レイピアを必ず取る / False = 既定・取らない)
                "aimEnd2",
                // 2026-11-14: ダウンが大技を取り消す条件 (ChargeOrHeavy = 既定 / Always = 旧い規則)・大技のチャージは攻撃しない (True = 既定)・大技の倍率の上書き (id:小技:大技)
                "downCancelRule", "heavyChargeNoAttack", "enemyHeavySpec",
                // 2026-11-14: 目盛りの割れ方 (MainAttackOnly = 既定・通常攻撃だけ / AnyDamage = 旧い判定)・ひびの猶予 (1 = 既定・0 = すぐ・−1 = ひびでは割れない)・よろめきは弱い (True = 既定)
                "downBreakRule", "downCrackGrace", "downCrackWeak",
                // 2026-11-14: 灰燼の王の大技〈業火〉(True = 既定 / False = 旧い予兆の形)・〈烈炎〉の毎ターンの削り (False = 既定 / True = 旧い形)
                "ashKingHeavy", "blazeTickEachTurn",
                // 2026-11-14: 〈烈炎〉の積もり方 (Shield = 既定・主攻撃をシールドで N 受けるごとに +1 / Guard2 = 旧い「防御 2 個以上」)。 N は bossParamSpec の BlazePerShield
                "blazeStackRule",
                // 2026-11-13: 博士の時計をランの最初から預かる腕 (False = 既定・イベントで選んだ時だけ)
                "vescaClockHeld",
                // 2026-11-14: 〈徒労〉の形 (UntilKing = 灰燼の王を倒すまで・既定 / Stacks = 旧い 3 つ持ち / LayerLong = 層の間ずっと) と、 別の形で宝箱が空になる確率 (%)
                "toilMode", "toilChestEmptyPct",
                // 2026-11-14: 〈徒労〉の戦闘のデバフ (与えるダメージ −N%・既定 50 (同日 0 から)・0 = なし)
                "toilDamageDownPct",
                // 2026-11-14: 航行が〈徒労〉を読むか (True = 既定・持っている間 通常の戦闘の点は報酬なし・False = 旧い動き)
                "navToilAware",
                // 2026-11-14 (#140 の 2): 航行が嵐を読むか (False = 旧い動き / True = 隠れたボスを探す・取る代償・値で切り上げ・嵐の HP を道の費用に)。 2026-11-18〜 既定 True (測定の基準 T2)
                "navStormAware",
                // 2026-11-14 (#140 の 2 第 2 巡): 嵐の航行の直し (道の死・嵐の中の戦闘の見積もり・戦闘の死・嵐の HP の重みの倍率)。 False / 1 = 第 1 巡と同じ。 2026-11-18〜 3 つとも既定 True (T2)
                "navStormExitDeath", "navStormFightModel", "navStormFightDeath", "navStormHpWeightMul",
                // 2026-11-18 (嵐の原因調査): 上限の見当の口 (ボスの位置を知る) と、 計画の 1 点の値段 (既定 false / 0 = 今までと同じ)
                "navStormOracleBoss", "navStormPointPrice", "navStormExitAtPts",
                // 2026-11-14: ボスの機構の値の差し替え (id:名前:値・灰燼の王の予兆 JudgmentDice / 憤怒 FuryAttack / 再生 RegrowthRate)。
                //   灰燼の王の基礎の攻撃・最大 HP は上の enemyAttackSpec / enemyHpSpec (boss_layer6:N)。 足りなかった enemyHpMul も並べる
                "bossParamSpec", "enemyHpMul",
                // 2026-11-13: 配線の旧の式が、 攻撃の端子に挿さない手にも武器の素火力を数える旧い挙動へ戻す腕 (False = 直した挙動)
                "v3.oldNoAttackBaseDmg",
                // 2026-11-12 (#134): Optimal の配線のミスの率 (0 = ミスなし・Super と素朴版は経路を通らない)
                "optimalMistakeRate",
                // 2026-11-17 (体験の物差し): 知識の段・アブレーションの口と、 腕ごとに振る序列の段・価格の差し引き。
                //   Super が Begin で立てる物 (v3 の各スイッチ) はここでは Begin の前の値なので、 ランの記録の policySig (Begin の後) で確かめる。
                "combatNaive", "ablateShop", "ablateShopScore", "ablateEvent", "ablateFreeNav",
                "optimalBuyTiers", "superBuyTiers", "ittPriceK", "superIttPriceK", "superOwnItt",
                "v3.superDefense", "v3.superConsumables", "v3.superNav", "v3.macroPlan", "v3.phase3Ranked",
            };
            var sb = new System.Text.StringBuilder();
            foreach (string name in watched)
            {
                // ドットで入れ子 (v3.xxx) も読む。 フィールドが無ければプロパティ (実効値) を読む。
                object target = runner; string leaf = name; bool missing = false;
                int dot = leaf.IndexOf('.');
                while (dot > 0 && target != null)
                {
                    FieldInfo pf = target.GetType().GetField(leaf.Substring(0, dot), BindingFlags.Public | BindingFlags.Instance);
                    if (pf == null) { missing = true; break; }
                    target = pf.GetValue(target);
                    leaf = leaf.Substring(dot + 1);
                    dot = leaf.IndexOf('.');
                }
                object val = null;
                if (!missing && target != null)
                {
                    FieldInfo f = target.GetType().GetField(leaf, BindingFlags.Public | BindingFlags.Instance);
                    if (f != null) val = f.GetValue(target) ?? "";
                    else
                    {
                        PropertyInfo pi = target.GetType().GetProperty(leaf, BindingFlags.Public | BindingFlags.Instance);
                        if (pi != null) val = pi.GetValue(target) ?? "";
                    }
                }
                sb.Append(name).Append('=')
                  .Append(val == null ? "<無>" : val.ToString())
                  .Append('\n');
            }
            return sb.ToString();
        }

        private static bool TryConvert(Type type, string raw, out object parsed)
        {
            parsed = null;
            raw = raw ?? "";
            if (type == typeof(string)) { parsed = raw; return true; }
            if (type == typeof(bool))
            {
                if (!bool.TryParse(raw, out bool b)) return false;
                parsed = b; return true;
            }
            if (type == typeof(int))
            {
                if (!int.TryParse(raw, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int v)) return false;
                parsed = v; return true;
            }
            if (type == typeof(float))
            {
                if (!float.TryParse(raw, NumberStyles.Float,
                    CultureInfo.InvariantCulture, out float v)) return false;
                parsed = v; return true;
            }
            if (type.IsEnum)
            {
                // 手札の規則 (2026-11-13): 旧い bool の指定 (handCarry=True / False) を読めるように、 True = All・False = Off
                if (type == typeof(CombatSystem.HandCarryMode))
                {
                    if (string.Equals(raw, "True", StringComparison.OrdinalIgnoreCase)) { parsed = CombatSystem.HandCarryMode.All; return true; }
                    if (string.Equals(raw, "False", StringComparison.OrdinalIgnoreCase)) { parsed = CombatSystem.HandCarryMode.Off; return true; }
                }
                // 名前でも番号でも受ける。 親は番号 (EditorPrefs の生値) を書く。
                if (int.TryParse(raw, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int num))
                { parsed = Enum.ToObject(type, num); return true; }
                try { parsed = Enum.Parse(type, raw, true); return true; }
                catch { return false; }
            }
            return false;
        }
    }
}
