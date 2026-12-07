using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace AutoTest.ParallelSweep
{
    /// <summary>r9/r10 比較の並列ワーカー。 Standalone Player の入口。
    ///
    /// <para><b>ゲームの計算は一切しない。</b> 通常の AutoRunner を組み立てて、
    /// 担当アーム・担当シード区間を走らせ、 集計を JSON で返すだけ。
    /// 逐次スイープと同じ <c>RunRankMarginArm</c> を通る。</para>
    ///
    /// <para><b>分割して良い根拠。</b> ラン i の結果は <c>runIdx</c> だけの関数である
    /// (<c>Tools/digest_cmp.py</c> で長さの違う 2 バッチの digest が 1,000/1,000 一致)。
    /// この前提が崩れると担当区間の並びで結果が変わるので、 親は必ず
    /// 逐次版と digest を突き合わせてから数字を採用すること。</para></summary>
    public sealed class RankMarginWorkerBootstrap : MonoBehaviour
    {
        public const string JobArgument = "--rank-margin-job";

        /// <summary>このプロセスが並列ワーカーか (2026-09-22)。 起動引数に <see cref="JobArgument"/> があれば true。
        /// <b>ワーカーは測定専用</b> ── 共有ファイル (BALANCE_CHANGELOG など) へ書いてはいけない。
        /// 22 プロセスが同じファイルへ追記して共有違反を起こし、 ビルド直下に 18MB 溜まっていた。</summary>
#if UNITY_EDITOR || DEVELOPMENT_BUILD || HEADLESS
        public static bool IsWorkerProcess
            => !string.IsNullOrEmpty(FindArgument(Environment.GetCommandLineArgs(), JobArgument));

        private RankMarginWorkerJob _job;
        private bool _terminalWritten;

        /// <summary>ワーカー (-batchmode の Player) は音を出さない (2026-11-04)。 -nographics でも音は鳴り、
        /// 22 プロセスが同時に効果音を出していた。 r9/r10・学習のどのワーカーもここを通る。
        /// pause は Game2DBoot が戻すので、 誰も触らない volume の方を 0 にする。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void MuteIfBatchPlayer()
        {
            if (Application.isBatchMode && !Application.isEditor) AudioListener.volume = 0f;
        }

        /// <summary>ワーカー (-batchmode の Player) はメタ進行を PlayerPrefs へ保存せず、 PlayerPrefs から読まない (2026-11-12・#119)。
        /// PlayerPrefs は 22 プロセスで共有されるので、 前の測定のワーカーが終了時に保存した挑戦の難易度が、 次の測定のワーカーの
        /// バッチ開始時の読み込み (学習の帯・戦闘名の危険度) に持ち込まれ、 同じ設定の繰り返しで結果がワーカー単位で割れていた。
        /// シーンの Awake (MetaProgressManager.Load) より前に立てる。 r9/r10・学習のどのワーカーもここを通る。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void IsolateMetaIfBatchPlayer()
        {
            if (Application.isBatchMode && !Application.isEditor) GameLoop.GameHooks.MetaPersistenceDisabled = true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void StartIfWorker()
        {
            string path = FindArgument(Environment.GetCommandLineArgs(), JobArgument);
            if (string.IsNullOrEmpty(path)) return;
            var go = new GameObject("[RankMargin Worker]");
            DontDestroyOnLoad(go);
            go.AddComponent<RankMarginWorkerBootstrap>().LoadAndStart(path);
        }

        private void LoadAndStart(string jobPath)
        {
            try
            {
                _job = JsonUtility.FromJson<RankMarginWorkerJob>(
                    File.ReadAllText(Path.GetFullPath(jobPath), Encoding.UTF8));
                if (_job == null) throw new InvalidDataException("job is null");
                if (_job.runs <= 0) throw new InvalidDataException("runs must be positive");
                if (string.IsNullOrWhiteSpace(_job.responsePath)
                    || string.IsNullOrWhiteSpace(_job.outputRoot))
                    throw new InvalidDataException("worker paths missing");

                MetaLoadout spec = BuildSpec(_job);

                Directory.CreateDirectory(Path.GetDirectoryName(
                    Path.GetFullPath(_job.responsePath)) ?? ".");
                Directory.CreateDirectory(Path.GetFullPath(_job.outputRoot));

                // **前の測定の残りを持ち込まない** (#119)。 BeforeSceneLoad で口は立ててあるが、 呼び出し順は保証されないので、
                //   ここで改めて立ててメタ進行を読み直す (PlayerPrefs を読まない、 まっさらな状態)。 挑戦の難易度は Begin が腕の指定から入れる。
                GameLoop.GameHooks.MetaPersistenceDisabled = true;
                MetaProgression.MetaProgressManager.Instance?.Load();

                var runnerObject = new GameObject("[RankMargin AutoRunner]");
                DontDestroyOnLoad(runnerObject);
                var runner = runnerObject.AddComponent<AutoRunner>();
                runner.autoStart = false;
                RankMarginWorkerConfig.Apply(runner, _job.configKeys, _job.configValues);
                // **配点の指定が無いジョブは、 設定の metaBuffMode から決める** (2026-11-05)。
                //   これまでは Balanced 固定で注入していたので、 学習・ITT の並列で metaBuffMode を
                //   BuildFocused(None) / Off にしても、 ワーカーは黙って Balanced で走っていた
                //   (サマリーの「配分: None」と「与ダメ メタ +0.210」が食い違って発覚)。
                //   Standard は Balanced なので従来の測定は変わらない。
                if (string.IsNullOrWhiteSpace(_job.rankSpec) && string.IsNullOrEmpty(_job.focusTrack))
                {
                    // 設定の metaRankSpec (A/B の腕で配点を変える) を優先する (2026-11-07)。
                    //   これまでは読んでおらず、 種火の腕 7 本がどれも Balanced で走って全ラン同一になっていた。
                    if (!string.IsNullOrWhiteSpace(runner.metaRankSpec))
                    {
                        spec = MetaAllocationPresets.ParseSpec(runner.metaRankSpec);
                        if (spec == null) throw new InvalidDataException("metaRankSpec を解釈できない: " + runner.metaRankSpec);
                    }
                    else spec = MetaLoadout.FromLegacy(MetaAllocationPresets.Ranks(runner.metaAllocation));
                }
                // **本体ループは空にする。** 逐次版と同じく、 アームは RunBatch 後段の
                //   分岐から回す。 ここで runCount を立てると素の N ラン が余計に走る。
                runner.runCount = 0;
                // 学習は絶対に更新しない。 ワーカーは凍結スナップショットを読むだけで、
                //   書き戻すと**プロセスごとに違う学習が育つ**。
                runner.learnBotAi = false;
                runner.learnTier = false;
                runner.writeRunsJsonl = false;
                runner.exitPlayModeWhenDone = false;
                runner.stepsPerYield = 1000;
                runner.runsPerYield = 25;
                runner.productionOutputRootOverride = Path.GetFullPath(_job.outputRoot);
                runner.learningWorker = !string.IsNullOrWhiteSpace(_job.learnRunsPath);

                // ── 付与試行モード (2026-09-17) ────────────────────────────────
                //   ランダム付与 ITT は Editor 逐次で 60,000 ラン ≈ 1.7 時間 かかる。
                //   アームの実体は RunBatch 後段の分岐なので、 **rankMarginWorkerMode を切って
                //   付与アームだけ回せば**そのまま並列化できる。 出力先は
                //   productionOutputRootOverride でプロセスごとに分かれるので、
                //   grant_trial/*.csv も衝突しない (後段でマージする)。
                //
                //   **配点 (spec) はこちらでも効かせる。** メタ配分は付与の効果量に効くので、
                //   逐次版 (Standard/Balanced) と同条件でなければ比較できない。
                if (runner.randomGrantTrial)
                {
                    runner.rankMarginWorkerMode = false;
                    runner.rankMarginWorkerSpec = spec;
                    runner.randomGrantRuns = _job.runs;
                    runner.BatchCompleted += OnGrantBatchCompleted;
                    runner.RankMarginArmProgress += done => WriteProgress(done, "running");
                    GameLoop.LastStand.ResetStats();
                    _effectiveState = RankMarginWorkerConfig.DescribeEffective(runner);
                    WriteProgress(0, "started");
                    runner.Begin();
                    _effectiveState += "learningRead(開始時)=" + runner.LearningReadEffective + "\n"
                    + "ultraLoaded(開始時)=" + runner.UltraLoadedResource + "\n"
                    + "metaPersistenceDisabled=" + GameLoop.GameHooks.MetaPersistenceDisabled + "\n";
                    return;
                }

                runner.rankMarginWorkerMode = true;
                runner.rankMarginWorkerLabel = _job.label ?? "";
                runner.rankMarginWorkerSpec = spec;
                runner.rankMarginWorkerRuns = _job.runs;
                runner.rankMarginWorkerSeedStart = _job.seedStart;
                runner.RankMarginArmCompleted += OnArmCompleted;
                runner.RankMarginArmProgress += done => WriteProgress(done, "running");

                GameLoop.LastStand.ResetStats();
                GameLoop.ProvisionPayment.ResetStats();
                MetaProgression.VaultBank.ResetStats();
                CombatSystem.GuardDiag.Reset();
                CombatSystem.TerminalDiag.Reset();
                TerminalPolicyDiag.Reset();
                CombatSystem.BossDownDiag.Reset();
                CombatSystem.LethalParryDiag.Reset();
                AutoTest.AutoRunner.ResetInstantDownDiag();   // [診断 2026-11-26] 大ダウンの取り逃し
                ItemSystem.PassiveSkills.PassiveSkillManager.EnemySkillFires.Clear();   // [計装 2026-11-27] 敵のパッシブが鳴った回数
                CombatSystem.HeavyHitDiag.Reset();   // [計装 2026-11-14] 大技の被ダメ
                GameLoop.NavDiag.Reset();
                CombatSystem.SkillDiag.Reset();
                CombatSystem.ShieldDiag.Reset();
                CombatSystem.DmgSourceDiag.Reset();
                CombatSystem.HpLossDiag.Reset();
                GameLoop.HpOutsideDiag.Reset();
                GameLoop.RunStats.PlunderDrops = 0;
                GameLoop.RunStats.ValorEliteDrops = 0;
                GameLoop.RunStats.ValorEliteFights = 0;
                ItemSystem.Shop.ShopManager.RobberyAttempts = 0;
                Array.Clear(ItemSystem.Shop.ShopManager.RobberyByFloor, 0,
                    ItemSystem.Shop.ShopManager.RobberyByFloor.Length);
                GameLoop.RunStats.RobberyWins = 0;
                GameLoop.RunStats.RobberyLosses = 0;
                GameLoop.RunStats.RobberyLootTotal = 0;
                GameLoop.RunStats.RobberyLootApplied = 0;
                GameLoop.RunStats.ResetBossEntryStats();
                GameLoop.RunStats.ResetGateStats();
                ItemSystem.PassiveSkills.CombatContext.ResetAttackBonusStats();
                GameLoop.SwordDanceSet.ResetStats();
                GameLoop.CombatRewards.ResetStats();
                AutoTest.AutoRunner.ResetGoldPressureStats();
                AutoTest.AutoRunner.ResetDangerStats();
                AutoTest.AutoRunner.ResetEndGoldStats();
                AutoTest.AutoRunner.ResetSurplusExitStats();
                AutoTest.AutoRunner.ResetRerollPathStats();
                AutoTest.AutoRunner.ResetRerollRuleStats();
                AutoTest.AutoRunner.ResetShopExitStats();
                GameLoop.RunStats.ResetRerollOutcome();
                ItemSystem.Shop.ShopManager.ResetRerollFailStats();
                GameLoop.GoldIncome.ResetStats();
                GameLoop.RunState.ResetConsumableStats();
                ItemSystem.Helpers.PassiveSourceAudit.Reset();
                ItemSystem.AxisPool.ResetStats();
                MetaProgression.ChallengeCards.ResetStats();
                ItemSystem.Shop.ShopManager.ResetSlotStats();
                ItemSystem.Shop.ShopManager.ResetSaleStats();
                ItemSystem.Helpers.PassiveAddHelper.ResetAcquiredStats();
                GameLoop.Consumables.ResetVescaPhaseStats();
                CombatSystem.BossDmgDiag.ResetPhaseEntry();

                // **Begin() の直前に読む。** Begin() は CombatManager の static を
                //   このフィールドで上書きするので、 ここの値がそのまま戦闘経路を決める。
                _effectiveState = RankMarginWorkerConfig.DescribeEffective(runner);

                WriteProgress(0, "started");
                runner.Begin();
                // **実際に読んだ学習の帯を残す** (2026-11-12・#118)。 Begin がバッチ開始時の学習を読んだ後の値。
                //   帯のフォルダが無いと手書きの序列へ落ちるので、 送った設定と並べて必ず出す。
                _effectiveState += "learningRead(開始時)=" + runner.LearningReadEffective + "\n"
                    + "ultraLoaded(開始時)=" + runner.UltraLoadedResource + "\n"
                    + "metaPersistenceDisabled=" + GameLoop.GameHooks.MetaPersistenceDisabled + "\n";
            }
            catch (AutoRunner.LearningMissingException ex)
            {
                // 学習データが欠けている測定は走らせない (failOnMissingLearning)。 親はこの失敗コードで腕ごと止まる。
                WriteFailure("LEARNING_MISSING", ex.Message);
                Application.Quit(3);
            }
            catch (Exception ex)
            {
                WriteFailure("BOOTSTRAP_FAILED", ex.GetType().Name + ": " + ex.Message);
                Application.Quit(2);
            }
        }

        /// <summary>整備パネルの構成を組む。 <b>逐次版と同じ関数を呼ぶ</b> ── 写すと必ずずれる。 旧い配点の指定は今の構造へ読み替わる (MetaLoadout.FromLegacy)。</summary>
        private static MetaLoadout BuildSpec(
            RankMarginWorkerJob job)
        {
            // **構成の直接指定が最優先** (今の構造の "stage:mid,main:Valor" も、 旧い "Shell:10,..." も)。
            if (!string.IsNullOrWhiteSpace(job.rankSpec))
            {
                var parsed = MetaAllocationPresets.ParseSpec(job.rankSpec);
                if (parsed == null)
                    throw new InvalidDataException("rankSpec を解釈できない: " + job.rankSpec);
                return parsed;
            }
            if (string.IsNullOrEmpty(job.focusTrack))
                return MetaLoadout.FromLegacy(MetaAllocationPresets.Ranks(MetaAllocationPresets.Preset.Balanced));
            if (!Enum.TryParse(job.focusTrack, true,
                out MetaProgression.MetaPanelKind focus))
                throw new InvalidDataException("unknown track: " + job.focusTrack);
            return MetaLoadout.FromLegacy(AutoRunner.BuildRankMarginArmSpec(focus, job.focusRank));
        }

        private string _effectiveState = "";

        /// <summary>付与試行モードの終了。 <b>bandScores は返さない</b> ──
        /// ITT の入力は grant_trial/*.csv の割り当て行であって、 このプロセスの
        /// クリア率ではない。 driver がプロセスの終了を待つためだけの response を書く。</summary>
        private void OnGrantBatchCompleted(string dir)
        {
            if (_terminalWritten) return;
            _terminalWritten = true;
            try
            {
                var response = new RankMarginWorkerResponse
                {
                    label = _job.label ?? "",
                    seedStart = _job.seedStart,
                    runs = _job.runs,
                    bandScores = new int[0],
                    effectiveState = _effectiveState,
                };
                var grantRunner = FindObjectOfType<AutoRunner>();
                if (grantRunner != null)
                {
                    response.learningRead = grantRunner.LearningReadEffective;
                    response.learningFallback = grantRunner.LearningFallbackEffective || grantRunner.FallbackRuns > 0;
                }
                File.WriteAllText(Path.GetFullPath(_job.responsePath),
                    JsonUtility.ToJson(response, true), new UTF8Encoding(false));
                WriteProgress(_job.runs, "done");
            }
            catch (Exception ex)
            {
                WriteFailure("GRANT_RESPONSE_FAILED", ex.GetType().Name + ": " + ex.Message);
                Application.Quit(2);
                return;
            }
            Application.Quit(0);
        }

        private void OnArmCompleted(AutoRunner.RankMarginArmTally tally)
        {
            if (_terminalWritten) return;
            _terminalWritten = true;
            // [計装 2026-11-04] 金の入手経路 (バッチ累計) を経路の集計に「金:」付きで混ぜて返す
            ItemSystem.Helpers.PassiveSourceAudit.Counts["航行:測量"] = (int)AutoTest.AutoRunner.FreeNavSurveys;   // [計装 2026-11-05]
            ItemSystem.Helpers.PassiveSourceAudit.Counts["航行:嵐の探す先なし"] = (int)AutoTest.AutoRunner.FreeNavStormSearchFallback;   // [計装 2026-11-14] 0 のはず
            foreach (var kv in GameLoop.HpOutsideDiag.Amount)   // [計装 2026-11-05] 戦闘の外の HP 減少
                ItemSystem.Helpers.PassiveSourceAudit.Counts["HP外:" + kv.Key] = (int)System.Math.Min(int.MaxValue, kv.Value);
            foreach (var kv in GameLoop.HpOutsideDiag.Hits)
                ItemSystem.Helpers.PassiveSourceAudit.Counts["HP外回:" + kv.Key] = (int)System.Math.Min(int.MaxValue, kv.Value);
            foreach (var kv in GameLoop.GoldIncome.BySource)
                ItemSystem.Helpers.PassiveSourceAudit.Counts["金:" + kv.Key] = (int)System.Math.Min(int.MaxValue, kv.Value);
            ItemSystem.AxisPool.WriteStats(ItemSystem.Helpers.PassiveSourceAudit.Counts);   // [計装 2026-11-21] 軸均等の抽選・見送り換金・4 枠ロック
            MetaProgression.ChallengeCards.WriteStats(ItemSystem.Helpers.PassiveSourceAudit.Counts);   // [計装 2026-11-22] 挑戦カードの裏と出現の枠 (枠の外 = 0 のはず)
            var runnerForDump = FindObjectOfType<AutoRunner>();
            runnerForDump?.CloseTurnAudit();
            // 並列アイテム学習: 担当区間のラン記録を書き出す。 先頭の捨てラン 1 本は除く (末尾 runs 本だけ)。
            //   書けなければ失敗として返す ── 記録が欠けたまま「完了」にすると、 親は黙って薄い学習を積む。
            if (tally != null && runnerForDump != null && !string.IsNullOrWhiteSpace(_job.learnRunsPath))
            {
                try
                {
                    var recs = runnerForDump.Records;
                    int n = Math.Min(_job.runs, recs.Count);
                    var file = new LearnRunFile { seedStart = _job.seedStart, runs = new LearnRunRow[n] };
                    for (int i = 0; i < n; i++) file.runs[i] = LearnRunRow.From(recs[recs.Count - n + i]);
                    WriteAtomic(_job.learnRunsPath, JsonUtility.ToJson(file, false));
                }
                catch (Exception ex)
                {
                    tally = null;
                    Debug.LogError("[RankMarginWorker] 学習記録の書き出しに失敗: " + ex.Message);
                }
            }
            try
            {
                // [計装] ヴェスカ連戦の段別 突入数 / 突入時 残HP%。
                //   BossDmgDiag は集めていたのに DumpPhaseEntry がどこからも呼ばれておらず、
                //   データが出口を持っていなかった。
                var _phaseN = new long[4];
                var _phaseHp = new double[4];
                CombatSystem.BossDmgDiag.ReadPhaseEntry(_phaseN, _phaseHp);

                RankMarginWorkerResponse response = tally == null
                    ? Failed("ARM_RETURNED_NULL", "")
                    : new RankMarginWorkerResponse
                    {
                        label = _job.label ?? "",
                        seedStart = _job.seedStart,
                        runs = _job.runs,
                        valid = tally.valid,
                        clears = tally.clears,
                        stageSum = tally.stageSum,
                        bandScores = tally.bandScores.ToArray(),
                        digests = tally.digests.ToArray(),
                        completedNormally = true,
                        failureCode = "",
                        buildFingerprint = _job.buildFingerprint ?? "",
                        effectiveState = _effectiveState,
                        torchRevivals = GameLoop.LastStand.RevivalCount[0],
                        lastStandRevivals = GameLoop.LastStand.RevivalCount[1],
                        fleuretRevivals = GameLoop.LastStand.RevivalCount[2],
                        revivalHpRestored = GameLoop.LastStand.RevivalHpRestored,
                        provisionPayments = GameLoop.ProvisionPayment.PaymentCount,
                        provisionSpent = GameLoop.ProvisionPayment.ProvisionSpentTotal,
                        vaultDoublings = MetaProgression.VaultBank.Doublings,
                        vaultGoldGained = MetaProgression.VaultBank.GoldGainedTotal,
                        vaultCapHits = MetaProgression.VaultBank.CapHits,
                        guardAtkBefore = CombatSystem.GuardDiag.AtkBefore,
                        guardAtkAfter = CombatSystem.GuardDiag.AtkAfter,
                        guardBlockSum = CombatSystem.GuardDiag.BlockSum,
                        guardLossBase = CombatSystem.GuardDiag.LossBase,
                        guardAttacks = CombatSystem.GuardDiag.Attacks,
                        guardFullyBlocked = CombatSystem.GuardDiag.FullyBlocked,
                        skillFights = (long[])CombatSystem.SkillDiag.Fights.Clone(),
                        skillDeaths = (long[])CombatSystem.SkillDiag.Deaths.Clone(),
                        skillTurns = (long[])CombatSystem.SkillDiag.Turns.Clone(),
                        skillHpLostPct = (double[])CombatSystem.SkillDiag.HpLostPct.Clone(),
                        valorEliteDrops = GameLoop.RunStats.ValorEliteDrops,
                        valorEliteFights = GameLoop.RunStats.ValorEliteFights,
                        plunderDrops = GameLoop.RunStats.PlunderDrops,
                        robberyAttempts = ItemSystem.Shop.ShopManager.RobberyAttempts,
                        robberyWins = GameLoop.RunStats.RobberyWins,
                        robberyLosses = GameLoop.RunStats.RobberyLosses,
                        robberyLootTotal = GameLoop.RunStats.RobberyLootTotal,
                        robberyByFloor = (long[])ItemSystem.Shop.ShopManager.RobberyByFloor.Clone(),
                        bossEntryCount = (long[])GameLoop.RunStats.BossEntryCount.Clone(),
                        bossEntryProvision = (long[])GameLoop.RunStats.BossEntryProvision.Clone(),
                        bossEntryProvisionTier = (long[])GameLoop.RunStats.BossEntryProvisionTierSum.Clone(),
                        bossEntryConsumables = (long[])GameLoop.RunStats.BossEntryConsumables.Clone(),
                        bossEntryHpPct = (long[])GameLoop.RunStats.BossEntryHpPct.Clone(),
                        bossEntryPassives = (long[])GameLoop.RunStats.BossEntryPassives.Clone(),
                        bossEntryPower = (long[])GameLoop.RunStats.BossEntryPower.Clone(),
                        robberyLootApplied = GameLoop.RunStats.RobberyLootApplied,
                        gateReached = GameLoop.RunStats.GateReached,
                        gateBloodPaid = GameLoop.RunStats.GateBloodPaid,
                        gateRelicsPaid = GameLoop.RunStats.GateRelicsPaid,
                        gateTransferPaid = GameLoop.RunStats.GateTransferPaid,
                        gateProvisionBefore = GameLoop.RunStats.GateProvisionBefore,
                        gateProvisionAfter = GameLoop.RunStats.GateProvisionAfter,
                        gateMaxHpPaid = GameLoop.RunStats.GateMaxHpPaid,
                        gateRelicsBurned = GameLoop.RunStats.GateRelicsBurned,
                        // [計装] atkBase の「パッシブ加算」を誰が積んだか。 key=SkillId。
                        damageBreakdown = (double[])CombatSystem.CombatStats.DamageBreakdown.Clone(),
                        damageBreakdown7F = (double[])CombatSystem.CombatStats.DamageBreakdown7F.Clone(),
                        attackBonus7FSkills = System.Linq.Enumerable.ToArray(
                            ItemSystem.PassiveSkills.CombatContext.AttackBonusBySkill7F.Keys),
                        attackBonus7FAmounts = System.Linq.Enumerable.ToArray(
                            ItemSystem.PassiveSkills.CombatContext.AttackBonusBySkill7F.Values),
                        attackBonus7FCalls = System.Linq.Enumerable.ToArray(
                            System.Linq.Enumerable.Select(
                                ItemSystem.PassiveSkills.CombatContext.AttackBonusBySkill7F.Keys,
                                k => ItemSystem.PassiveSkills.CombatContext.AttackBonusCalls7F[k])),
                        goldGained = GameLoop.GoldIncome.GainedTotal,
                        consumablesAcquired = GameLoop.RunState.ConsumablesAcquired,
                        combatTurnsTotal = 0,   // 総ターンは tally に無い。 今回の切り分けには不要
                        passiveSourceNames = System.Linq.Enumerable.ToArray(
                            ItemSystem.Helpers.PassiveSourceAudit.Counts.Keys),
                        passiveSourceCounts = System.Linq.Enumerable.ToArray(
                            System.Linq.Enumerable.Select(
                                ItemSystem.Helpers.PassiveSourceAudit.Counts.Values, v => (long)v)),
                        swordDanceTransforms = GameLoop.SwordDanceSet.Transforms,
                        passiveSlotsRolled = ItemSystem.Shop.ShopManager.PassiveSlotsRolled,
                        passiveSlotsLegendary = ItemSystem.Shop.ShopManager.PassiveSlotsLegendary,
                        danceSwaps = ItemSystem.Shop.ShopManager.DanceSwaps,
                        danceOffered = ItemSystem.Shop.ShopManager.DanceOffered,
                        danceAcquired = GameLoop.SwordDanceSet.Acquired,
                        offeredByRarity = (long[])ItemSystem.Shop.ShopManager.OfferedByRarity.Clone(),
                        acquiredByRarity = (long[])ItemSystem.Helpers.PassiveAddHelper.AcquiredByRarity.Clone(),
                        vescaPhaseConsumables = (long[])GameLoop.Consumables.VescaPhaseConsumables.Clone(),
                        vescaPhaseEntries = _phaseN, vescaPhaseHpSum = _phaseHp,
                        swordDanceByFloor = (long[])GameLoop.SwordDanceSet.TransformsByFloor.Clone(),
                        attackBonusSkills = System.Linq.Enumerable.ToArray(
                            ItemSystem.PassiveSkills.CombatContext.AttackBonusBySkill.Keys),
                        attackBonusAmounts = System.Linq.Enumerable.ToArray(
                            ItemSystem.PassiveSkills.CombatContext.AttackBonusBySkill.Values),
                        attackBonusCalls = System.Linq.Enumerable.ToArray(
                            System.Linq.Enumerable.Select(
                                ItemSystem.PassiveSkills.CombatContext.AttackBonusBySkill.Keys,
                                k => ItemSystem.PassiveSkills.CombatContext.AttackBonusCalls[k])),
                    };
                if (runnerForDump != null)
                {
                    // [2026-11-12 #118] アームの終わりに読んでいた学習。 手書きの序列で走ったランがあれば親がはっきり出す。
                    response.learningRead = runnerForDump.LearningReadEffective;
                    response.learningFallback = runnerForDump.LearningFallbackEffective || runnerForDump.FallbackRuns > 0;
                    response.effectiveState = (response.effectiveState ?? "")
                        + "learningRead(終了時)=" + response.learningRead + "\n"
                        + "ultraLoaded(終了時)=" + runnerForDump.UltraLoadedResource + "\n"
                        + "learningFallbackRuns=" + runnerForDump.FallbackRuns + "\n";
                }
                CombatSystem.BossCombatTrace.Flush();
                CombatSystem.FightTrace.Flush();
                CombatSystem.ShieldDiag.Export(out response.shieldSrcNames,
                                               out response.shieldSrcAmounts, out response.shieldSrcCounts);
                {
                    var bn = new List<string>(CombatSystem.SkillDiag.ByBoss.Keys);
                    response.bossNames = bn.ToArray();
                    response.bossStats = new long[bn.Count * 4];
                    for (int i = 0; i < bn.Count; i++)
                        Array.Copy(CombatSystem.SkillDiag.ByBoss[bn[i]], 0, response.bossStats, i * 4, 4);
                    var dn = new List<string>(CombatSystem.SkillDiag.BossDmg.Keys);
                    int F = CombatSystem.SkillDiag.BossDmgFields;
                    response.bossDmgNames = dn.ToArray();
                    response.bossDmg = new double[dn.Count * F];
                    for (int i = 0; i < dn.Count; i++)
                        Array.Copy(CombatSystem.SkillDiag.BossDmg[dn[i]], 0, response.bossDmg, i * F, F);
                    response.floorKind = (long[])CombatSystem.SkillDiag.ByFloorKind.Clone();
                    response.floorKindHpLost = (double[])CombatSystem.SkillDiag.ByFloorKindHpLost.Clone();
                    response.eliteReason = (double[])CombatSystem.SkillDiag.EliteReason.Clone();
                    response.finishCombatReentry = CombatSystem.SkillDiag.FinishCombatReentry;
                    {
                        var hn = new List<string>(CombatSystem.HpLossDiag.Stats.Keys);
                        int C = CombatSystem.HpLossDiag.Cells;
                        response.hpLossNames = hn.ToArray();
                        response.hpLoss = new double[hn.Count * C];
                        for (int i = 0; i < hn.Count; i++)
                            Array.Copy(CombatSystem.HpLossDiag.Stats[hn[i]], 0, response.hpLoss, i * C, C);
                    }
                    var dsAll = CombatSystem.DmgSourceDiag.Stats[0];
                    var dsBoss = CombatSystem.DmgSourceDiag.Stats[1];
                    var dsVesca = CombatSystem.DmgSourceDiag.Stats[2];
                    var dsn = new List<string>(dsAll.Keys);
                    int W = CombatSystem.DmgSourceDiag.Width;
                    response.dmgSrcNames = dsn.ToArray();
                    response.dmgSrcAll = new double[dsn.Count * W];
                    response.dmgSrcBoss = new double[dsn.Count * W];
                    response.dmgSrcVesca = new double[dsn.Count * W];
                    response.damageStages7F = (double[])CombatSystem.CombatStats.DamageStages7F.Clone();
                    response.cut7F = (double[])CombatSystem.GuardDiag.Cut7F.Clone();
                    response.stag7F = (double[])CombatSystem.GuardDiag.Stag7F.Clone();
                    {   // [計装 2026-11-12・#35] 追跡者に捕まった後
                        var nn = new List<string>(GameLoop.NavDiag.Rows.Keys);
                        int NW = GameLoop.NavDiag.Width;
                        response.navDiagNames = nn.ToArray();
                        response.navDiag = new double[nn.Count * NW];
                        for (int i = 0; i < nn.Count; i++) Array.Copy(GameLoop.NavDiag.Rows[nn[i]], 0, response.navDiag, i * NW, NW);
                    }
                    {   // [計装 2026-11-12] 端子ごとの使われ方
                        CombatSystem.TerminalDiag.FlushShop();   // [#106] 開いている来店を閉じてから写す
                        var tn = new List<string>(CombatSystem.TerminalDiag.Rows.Keys);
                        int TW = CombatSystem.TerminalDiag.Width;
                        response.termDiagNames = tn.ToArray();
                        response.termDiag = new double[tn.Count * TW];
                        for (int i = 0; i < tn.Count; i++) { var r = CombatSystem.TerminalDiag.Rows[tn[i]]; for (int c = 0; c < TW; c++) response.termDiag[i * TW + c] = r[c]; }
                        // [計装 #106] 場面ごとの提示・見送り / 代わりに取られた端子の組 / BOT の値付け
                        response.termScenes = (long[])CombatSystem.TerminalDiag.Scenes.Clone();
                        var pk = new List<string>(CombatSystem.TerminalDiag.Pairs.Keys);
                        response.termPairKeys = pk.ToArray();
                        response.termPairCounts = new long[pk.Count];
                        for (int i = 0; i < pk.Count; i++) response.termPairCounts[i] = CombatSystem.TerminalDiag.Pairs[pk[i]];
                        var pn = new List<string>(TerminalPolicyDiag.Rows.Keys);
                        int PW = TerminalPolicyDiag.Width;
                        response.termPolicyNames = pn.ToArray();
                        response.termPolicy = new double[pn.Count * PW];
                        for (int i = 0; i < pn.Count; i++) Array.Copy(TerminalPolicyDiag.Rows[pn[i]], 0, response.termPolicy, i * PW, PW);
                    }
                    for (int i = 0; i < dsn.Count; i++)
                    {
                        Array.Copy(dsAll[dsn[i]], 0, response.dmgSrcAll, i * W, W);
                        if (dsBoss.TryGetValue(dsn[i], out var bRow)) Array.Copy(bRow, 0, response.dmgSrcBoss, i * W, W);
                        if (dsVesca.TryGetValue(dsn[i], out var vRow)) Array.Copy(vRow, 0, response.dmgSrcVesca, i * W, W);
                    }
                }
                // [診断 2026-11-26] 大ダウンの取り逃し: 応答の隣に生の数と読める行を置く (応答の形は変えない)
                try
                {
                    File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_job.responsePath)) ?? ".", "inst_down_diag.txt"),
                        AutoTest.AutoRunner.InstantDownDiagRaw() + "\n" + AutoTest.AutoRunner.InstantDownDiagLine() + "\n");
                    // [計装 2026-11-27] 敵のパッシブが鳴った回数 (視点の入れ替えの廃止の網羅の見張り・「品の id|トリガー<TAB>回数」・ワーカーをまたいで足す)
                    var efs = new System.Text.StringBuilder();
                    foreach (var kv in ItemSystem.PassiveSkills.PassiveSkillManager.EnemySkillFires) efs.Append(kv.Key).Append('\t').Append(kv.Value).Append('\n');
                    File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_job.responsePath)) ?? ".", "enemy_skill_fires.txt"), efs.ToString());
                }
                catch (Exception) { }
                WriteAtomic(_job.responsePath, JsonUtility.ToJson(response, false));
                WriteProgress(response.valid, response.completedNormally ? "completed" : "failed");
            }
            catch (Exception ex)
            {
                Debug.LogError("[RankMarginWorker] 応答の書き出しに失敗: " + ex.Message);
            }
            Application.Quit(0);
        }

        private RankMarginWorkerResponse Failed(string code, string detail)
        {
            return new RankMarginWorkerResponse
            {
                label = _job != null ? (_job.label ?? "") : "",
                seedStart = _job != null ? _job.seedStart : 0,
                runs = _job != null ? _job.runs : 0,
                completedNormally = false,
                failureCode = code + (string.IsNullOrEmpty(detail) ? "" : ": " + detail),
                buildFingerprint = _job != null ? (_job.buildFingerprint ?? "") : "",
            };
        }

        private void WriteFailure(string code, string detail)
        {
            if (_terminalWritten) return;
            _terminalWritten = true;
            try
            {
                if (_job == null || string.IsNullOrWhiteSpace(_job.responsePath)) return;
                WriteAtomic(_job.responsePath, JsonUtility.ToJson(Failed(code, detail), false));
            }
            catch { }
        }

        private void WriteProgress(int completed, string state)
        {
            try
            {
                if (_job == null || string.IsNullOrWhiteSpace(_job.progressPath)) return;
                WriteAtomic(_job.progressPath,
                    "completed=" + completed + "\nstate=" + (state ?? "") + "\n");
            }
            catch { }
        }

        private static string FindArgument(string[] args, string name)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], name, StringComparison.Ordinal)
                    && i + 1 < args.Length) return args[i + 1];
                string prefix = name + "=";
                if (args[i] != null && args[i].StartsWith(prefix, StringComparison.Ordinal))
                    return args[i].Substring(prefix.Length);
            }
            return null;
        }

        private static void WriteAtomic(string path, string text)
        {
            string full = Path.GetFullPath(path);
            string directory = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            string temp = full + ".tmp";
            File.WriteAllText(temp, text ?? string.Empty, new UTF8Encoding(false));
            if (File.Exists(full)) File.Delete(full);
            File.Move(temp, full);
        }
#else
        public static bool IsWorkerProcess => false;
#endif
    }
}
