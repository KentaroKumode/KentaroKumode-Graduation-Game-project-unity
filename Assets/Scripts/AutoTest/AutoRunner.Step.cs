using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using GameLoop;
using CombatSystem;
using MapSystem;
using EventSystem;
using ItemSystem;
using ItemSystem.Shop;

namespace AutoTest
{
    /// <summary>AutoRunner: 1 ランの実行 (RunOne) と 1 手の進行 (Step)。</summary>
    public partial class AutoRunner
    {
        /// <summary>[C1] ラン番号 (index) ごとに挑戦難易度を差し替えるフック (負 = 通常の IntendedChallengeDifficulty)。
        /// GpuSim --run-ref で複数難易度混在 (--difficulty 1-10 等) を GPU の DiffOfSeed(seed) と 1-bit 一致させるために使用する。</summary>
        [NonSerialized] public Func<int, int> challengeDifficultyOverride;

        private IEnumerator RunOne(int index)
        {
            var gm = GameManager.Instance;
            // 全ラン戦闘貪欲ルーチン（戦闘回避ルーチンは廃止）
            _curCombatAverse = false;

            // ビルド軸ペルソナ抽選 (2026-07-15)。RawTier = 従来動作、非RawTier は選好パッシブに Score+2 加点。
            if (_ascensionPersonaLock)
            {
                // 周回モード: ペルソナは RunAscension が固定済み。 抽選し直さない。
            }
            else if (useBuildPersonas)
            {
                // **決定論シード時はラン毎に派生シードで作り直す。** TickCount 由来の種を使い回すと
                // 同じマスターシードでもランに配られるペルソナ列が毎回変わり、 再現性が壊れる
                // (2026-07-29: A/B バッチが一致しなかった主因)。
                if (GameLoop.GameRng.IsSeeded)
                    _personaRng = new System.Random(
                        GameLoop.GameRng.Range(0, int.MaxValue, "autorun.persona", index));
                else if (_personaRng == null)
                    _personaRng = new System.Random(personaSeed == 0 ? System.Environment.TickCount : personaSeed);
                _currentPersona = BuildPersonaProfiles.Roll(rawTierRatio, _personaRng);
            }
            else
            {
                _currentPersona = BuildPersona.RawTier;
            }
            // メタバフ軸の一斉走査: ラン単位でラウンドロビン (等サンプル)。
            // ランダムではなく順送りにすることで、 中断しても軸ごとの本数が偏らない。
            if (metaBuffMode == MetaBuffMode.BuildFocused && sweepAllMetaAxes)
                _currentAxis = SweepAxes[index % SweepAxes.Length];
            else
                _currentAxis = metaAllocation;

            // 停止則のラン内実績。 **ランを跨いで持ち越さない** ── 持ち越すと run i の判断が
            //   それ以前のランに依存し、 チャンク分割と逐次で結果が変わる (決定性違反)。
            _rerollYieldSum = 0f; _rerollYieldN = 0;
            // [V3 mainCorr] 主攻撃の実績の比もランをまたいで持ち越さない
            ResetMainCorrRun();
            // [測定用の物差し 2026-11-10] 主攻撃 / 毒・出血・爆発・止血帯の倍率を本体へ (ラン終了時に 1 へ戻す)
            GameLoop.GameHooks.WeaponTierCap = System.Math.Max(0, weaponTierCap);
            GameLoop.GameHooks.PursuerNoReward = pursuerNoReward;                 // [測定 2026-11-12・#35]
            GameLoop.GameHooks.PursuerAtkMulOverride = pursuerAtkMul;
            GameLoop.GameHooks.PursuerHpAdd = pursuerHpAdd;
            GameLoop.GameHooks.PursuerSupplyOverride = pursuerSupply;
            GameLoop.GameHooks.PursuerLeavesTerritory = pursuerLeavesTerritory;   // [測定 2026-11-12] 縄張りの作り
            GameLoop.GameHooks.TerritoryTreasure = territoryTreasure;
            GameLoop.GameHooks.TerritoryKeepBypass = territoryKeepBypass;          // [測定 2026-11-13] 縄張りを避ける道の保証
            GameLoop.GameHooks.AshKingBeatenEver = ashKingBeatenEver;              // [測定 2026-11-13] 灰燼の王を倒したことがある記録として走るか (深さ 6 の基地の版)
            GameLoop.GameHooks.ToilMode = toilMode;                                // [測定 2026-11-14] 〈徒労〉の形 (王を倒すまで・既定 / 3 つ持ち / 層の間ずっと)
            GameLoop.GameHooks.ToilChestEmptyPct = toilChestEmptyPct;
            GameLoop.GameHooks.ToilDamageDownPct = System.Math.Max(0, toilDamageDownPct);   // [測定 2026-11-14] 〈徒労〉の戦闘のデバフ (与えるダメージ −N%・既定 50・0 で切れる)
            GameLoop.GameHooks.StormEnabled = stormEnabled;                        // [測定 2026-11-13] 天候の作り (嵐 / 旧い前線)
            GameLoop.GameHooks.StormClock = stormClock;                            // [測定 2026-11-13 二版] 嵐の時計 (不安定化 / 手番)
            GameLoop.GameHooks.TerminalHealMulOverride = System.Math.Max(0, terminalHealMul);   // [測定 2026-11-12・#102]
            GameLoop.GameHooks.TerminalArresterNeedOverride = System.Math.Max(0, terminalArresterNeed);
            GameLoop.GameHooks.TerminalFirstAidLeavesRunDeck = terminalFirstAidLeavesRunDeck;
            GameLoop.GameHooks.TerminalKillBonusNeedsAttack = terminalKillNeedsAttack;   // [測定 2026-11-13・#117]
            GameLoop.GameHooks.HandCarry = handCarry;                           // [測定 2026-11-13] 手札の持ち越し
            GameLoop.GameHooks.BossDownDisabled = !bossDown;                             // [測定 2026-11-13] ボスのダウン
            GameLoop.GameHooks.LethalParryEnabled = lethalParryEnabled;                  // [2026-11-26] 致死パリィ
            GameLoop.GameHooks.DownCancel = downCancelRule;                              // [測定 2026-11-14] ダウンが周期を取り消す条件
            GameLoop.GameHooks.DownBreak = downBreakRule;                                // [測定 2026-11-14] 目盛りの割れ方 (通常攻撃だけ / 旧い判定)
            GameLoop.GameHooks.DownCrackGrace = downCrackGrace;                          // [測定 2026-11-14] ひびの猶予
            GameLoop.GameHooks.DownCrackWeak = downCrackWeak;                            // [測定 2026-11-14] よろめきは弱い
            GameLoop.GameHooks.HeavyChargeNoAttack = heavyChargeNoAttack;                // [測定 2026-11-14] 大技のチャージは攻撃しない
            GameLoop.GameHooks.AshKingHeavyDisabled = !ashKingHeavy;                     // [測定 2026-11-14] 灰燼の王の大技〈業火〉
            GameLoop.GameHooks.BlazeTickEachTurn = blazeTickEachTurn;                    // [測定 2026-11-14] 烈炎の毎ターンの削り
            GameLoop.GameHooks.BlazeStack = blazeStackRule;                              // [測定 2026-11-14] 烈炎の積もり方 (シールド / 旧い防御 2 個以上)
            GameLoop.GameHooks.Depth3HeavyDisabled = !depth3Heavy;                       // [測定 2026-11-13] 深さ 3 のボスの大技
            GameLoop.GameHooks.VescaClockHeldAtStart = vescaClockHeld;                   // [測定 2026-11-13] 博士の時計 (StartNewRun が読む)
            CombatSystem.BossParams.Overrides = BossParamOverrides;                      // [測定 2026-11-14] ボスの機構の値 (bossParamSpec・空なら null = 本番と同じ)
            GameLoop.GameHooks.VescaDiceForce = System.Math.Max(0, vescaDiceForce);   // [測定 2026-11-11]   // [測定 2026-11-11] 武器の段の上限 (ラン終了時に 0 へ)
            CombatSystem.EnemyDamage.ProbeMainMult = ProbeMultClamp(probeMainMult);
            CombatSystem.EnemyDamage.ProbePassiveMult = ProbeMultClamp(probePassiveMult);
            _probeMainApplied = CombatSystem.EnemyDamage.ProbeMainMult; _probePassiveApplied = CombatSystem.EnemyDamage.ProbePassiveMult; _probeAppliedOnce = true;

            GameLoop.GoldIncome.RunByDepthSource.Clear();
            _cur = new RunRec
            {
                index = index, profile = "貪欲",
                persona = _currentPersona.ToString(),
                metaAxis = metaAllocation.ToString(),
            };
            GameLoop.ProvisionSystem.Stats.Reset(); // 物資の発生源別収支を1ラン単位で集計
            GameLoop.RunStats.ResetToil();          // [計装 2026-11-14] 〈徒労〉の記録を 1 ラン単位で
            Array.Copy(GameManager.InstabilityTotals, _runInstabilityAtStart, _runInstabilityAtStart.Length);   // [2026-11-14] 嵐の航行: このランの戦闘 1 回あたりの激化の見込み (読むだけ)
            _curLog.Clear();
            _exceptionFlag = false;
            _exceptionMsg = null;
            _lastResolvedEvent = null;
            _pendingEnemyName = null;
            _eventStuckCount = 0;
            _lastEventInfo = "";

            // タイトルへ戻す（前ランが RunClear/GameOver 停止のままなら）
            int guard = 0;
            while (gm.CurrentPhase != GameManager.GamePhase.Title && guard++ < 50)
            {
                // 前ランが一択待ちのまま止まっていたら答えてから閉じる (答えないと RunClear に進まない)
                if (gm.CurrentPhase == GameManager.GamePhase.RiftChoice)
                    gm.ChooseRiftFate(false);
                if (gm.CurrentPhase == GameManager.GamePhase.GameOver ||
                    gm.CurrentPhase == GameManager.GamePhase.RunClear)
                    gm.ReturnToTitle();
                // ReturnToTitle は同期遷移。完了済みなら不要な1フレーム待ちを挟まない。
                if (gm.CurrentPhase == GameManager.GamePhase.Title)
                    break;
                yield return null;
            }

            // メタ恒久進行の前処理 (パターン別)
            try
            {
                switch (metaPattern)
                {
                    case MetaPattern.Cowardly:
                        MetaProgression.MetaProgressManager.Instance?.ResetAll();
                        break;
                    case MetaPattern.FullProgression:
                        // 2026-07-28: MaxAllForTesting() は予算 36pt に対し全 108 段を立てる
                        // (v6 の固定予算モデルへの追従漏れ)。 実在する 36pt 配分プリセットへ置換。
                        // 既定は Balanced ＝ 予算を初めて使い切ったプレイヤーの標準形。
                        // §13-3 のボス調整はこの配分に対して行う。
                        // **配分スペックが指定されていればそちらを優先** (2026-09-10)。
                        //   整備パネルはオッズ比 14〜21 で全軸中最大なのに、 どの軸が効いているかの
                        //   内訳が無い。 drop-one アブレーション用の注入口。
                        if (_metaAblationSpec != null)
                        {
                            MetaProgression.MetaProgressManager.Instance?.ResetAll();
                            MetaAllocationPresets.ApplyLoadout(_metaAblationSpec, "ablation:" + curArmLabel);
                        }
                        else if (!string.IsNullOrWhiteSpace(metaRankSpec))
                        {
                            MetaProgression.MetaProgressManager.Instance?.ResetAll();
                            var lo = MetaAllocationPresets.ParseSpec(metaRankSpec);
                            // 解釈できない指定は赤で出す (ここで投げると下の挑戦・測定の口まで飛ばされる)。 並列は Bootstrap が先に止める
                            if (lo == null) Debug.LogError("[AutoRunner] metaRankSpec を解釈できない (未解禁で走る): " + metaRankSpec);
                            else MetaAllocationPresets.ApplyLoadout(lo, "spec:" + metaRankSpec);
                        }
                        else MetaAllocationPresets.Apply(metaAllocation);
                        break;
                    case MetaPattern.Untouched:
                        // 何もしない
                        break;
                }

                // 挑戦の難易度 (挑戦カード・§23-25)。 2026-11-10 に旧配点方式 (§15-2) を撤去 (#9)。
                //   優先: スイープの固定値 (_pendingChallengeDifficulty) → enableAllDebuffs (難易度 10) → challengeCardDifficulty。
                //   **周回モード中はここを飛ばす** ── AscensionLoop が難易度の唯一の所有者。
                if (!_ascensionPersonaLock)
                {
                    var stc = MetaProgression.MetaProgressManager.Instance?.State;
                    if (stc != null)
                    {
                        int ovDiff = challengeDifficultyOverride != null ? challengeDifficultyOverride(index) : -1;
                        stc.challengeDifficulty = ovDiff >= 0 ? ovDiff : IntendedChallengeDifficulty();   // Begin も同じ規則で先に入れる (#119)
                    }
                }
                else
                {
                    // 周回モード: **ここが ResetAll の直後**。 上の MetaAllocationPresets.Apply は
                    // ResetAll() で MetaProgressState を作り直すので、 挑戦構成の流し込みは
                    // 必ずこの位置で行う。 これより前に置くと毎ラン消える。
                    _ascension?.BeforeRun();
                }

                // 測定の差し込み口
                {
                    GameHooks.ProvisionMaxOverride = provisionMaxOverride;
                    GameHooks.EnemyArmorPenOverride = ParseEnemyArmorPen(enemyArmorPenSpec); // [#20/#41] 既定 "" = null (データの値)
                    GameHooks.ForcedChallengeCards = ParseChallengeForce(challengeForce);
                    GameHooks.ChooseChallengeCard = challengeCardPickByAxis ? BotHooks.ChooseChallengeByAxis : (System.Func<IReadOnlyList<string>, int>)null;
                }

            }
            catch (Exception e) { Debug.LogWarning($"[AutoRunner] Meta pattern={metaPattern}: {e.Message}"); }

            // **探索ランか否かをラン番号で決める (2026-08-17b)。** 乱数を使わないので再現する。
            //   探索ランは不偏な値付けだけに使い、 観測 lift の集計からは丸ごと外す。
            _isExploreRun = exploreHoldoutRate > 0f
                         && (index % 10) < Mathf.RoundToInt(exploreRunFraction * 10f);
            // 並列ワーカーと逐次実行で探索乱数列を完全一致させるため、ラン毎に決定論再シードする (GameRng は消費しない)
            _exploreRng = GameLoop.GameRng.IsSeeded
                ? new System.Random(GameLoop.GameRng.Range(0, int.MaxValue, "autorun.explore", index))
                : new System.Random(unchecked(12345 * 397 ^ index));
            if (_cur != null) _cur.isExploreRun = _isExploreRun;

            // **アイテム評価学習を挑戦スコア帯へ切り替える (2026-08-17)。**
            //   挑戦構成を流し込んだ直後・ラン開始前がこの位置。 帯が変わったときだけ読み直す。
            //   スイープはアームごとに pt が変わるので、 ここを通さないと
            //   **前のアームの序列で買い続ける**。 Tier 較正中は隔離領域を使うので触らない。
            if (!IsTierCalibration)
            {
                // 帯の固定 (botLearningBandOverride・#118) があればその帯を読む。 無ければ今の挑戦の点数の帯。
                try { LearnedPriorityProvider.SwitchToChallengeScore(BotLearningBandScore); }
                catch (Exception e) { Debug.LogWarning($"[AutoRunner] 学習帯の切替失敗: {e.Message}"); }
                // **手書きの序列で走ったランを数える** (#118)。 黙って落ちると、 帯のフォルダが無いだけでクリア率が 0% になる。
                _bandSwitchRuns++;
                if (LearnedPriorityProvider.UsingFallback) _fallbackRuns++;
                // **戦闘名の危険度も同じ帯へ読み直す** (2026-11-12・#119)。 これまではバッチ開始時の 1 回だけで、
                //   その時の帯 (前の測定が PlayerPrefs に残した難易度から決まる) のまま全ランを走っていた。
                //   encounter_danger.json は帯 0 にしか無いので、 残りが帯 16 以上だと危険度が空になり、 ワーカー単位で結果が割れた。
                //   帯が変わった時だけ読む (毎ランのファイル読みはしない)。
                try
                {
                    string dangerRoot = System.IO.Path.GetFullPath(TierLearningRoot);
                    if (!string.Equals(EncounterDangerStats.RequestedRoot, dangerRoot, StringComparison.OrdinalIgnoreCase))
                        EncounterDangerStats.Reload(dangerRoot);
                }
                catch (Exception e) { Debug.LogWarning($"[AutoRunner] 戦闘名の危険度の切替失敗: {e.Message}"); }
            }

            // 2026-06-28: BOT は職業をランダムに選択 (BOT 学習で全 4 職を均等にサンプル)
            GameLoop.GameManager.SelectedClass = (GameLoop.ClassType)GameLoop.GameRng.RangeAuto("AutoRunner.1", 0, 4);
            // 端子の山札 (ADR-0014): 戦闘後の端子の報酬を選ぶ (AutoRunner.Terminals)。
            GameHooks.ChooseTerminalReward = ChooseTerminalReward;
            // イベントの「山札から端子を抜く」(2026-11-21): 店・休憩で抜く時と同じ規則 (PruneTarget・山札を変えない腕は抜かない)
            GameHooks.ChooseTerminalRemoval = deck => terminalsLeaveDeck ? -1 : PruneTarget(GameManager.Instance?.Run);
            // イベントの値付けが読む端子の点 (戦闘の報酬の素の点・EventChoiceScorer.TerminalPoints)
            EventChoiceScorer.TerminalPoints = (d, r) => RewardBaseScore(d, r);
            if (UsesUltraModel)
            {
                var stUltra = MetaProgression.MetaProgressManager.Instance?.State;
                int effDiff = stUltra != null && !RunSpec.NoMeta
                    ? Mathf.Clamp(stUltra.challengeDifficulty, 0, MetaProgression.ChallengeCards.MaxDifficulty)
                    : 0;
                UltraMacroPolicy.EnsureLoadedForDifficulty(ultraProfile, effDiff);
                UltraSkillSampler.Configure(wiringSkill, ultraTempMacro, ultraTempWire, ultraTempNav,
                    ultraLogitCap, ultraKnowledgeSigma, ultraShopRerollCap);
                ulong runSeed = GameLoop.GameRng.IsSeeded ? GameLoop.GameRng.MasterSeed : 0xA5A5A5A5UL;
                UltraSkillSampler.BeginRun(index, runSeed);
            }
            else
            {
                UltraSkillSampler.Clear();
            }
            UltraMacroPolicy.Active = IsUltraMacroActive;
            BotHooks.NaiveItemScoring = (EffectiveWiringSkill == WiringSkill.Naive);
            gm.StartNewRun();
            // アイテム アブレーション: 開幕付与。 **StartNewRun の直後**でないと
            //   ownedPassiveItems がまだ存在しない。 AddPassiveItem は GameRng を
            //   1 つも消費しないので、 付与あり/なしで乱数列はずれない ＝ ペアが保たれる。
            if (!string.IsNullOrEmpty(_pendingGrantItemId) && gm.Run != null)
                ItemSystem.Helpers.PassiveAddHelper.AddPassiveItem(gm.Run, _pendingGrantItemId);
            // [測定の口] 最初の賽を指定する (ADR-0015 の賽の確かめ・既定は空 = 角の取れた賽)。 乱数は引かない。
            if (!string.IsNullOrEmpty(forceStartDie) && gm.Run != null) GameLoop.EquippedDie.Equip(gm.Run, forceStartDie);
            if (!string.IsNullOrEmpty(forceStartWeapon) && gm.Run != null) GameLoop.Loadout.SwapWeapon(gm.Run, forceStartWeapon);
            // [計装] 連鎖の計装を 0 へ (2026-11-19)
            ItemSystem.PassiveSkills.PassiveSkillManager.ChainMaxDepth = 0;
            ItemSystem.PassiveSkills.PassiveSkillManager.ChainRepeats = 0;
            ItemSystem.PassiveSkills.PassiveSkillManager.ChainGuardHits = 0;
            CombatSystem.CombatManager.RebootFired = CombatSystem.CombatManager.OverclockFired = CombatSystem.CombatManager.DetonateFired = CombatSystem.CombatManager.JustGuardFired = 0;
            CombatSystem.CombatManager.BleedSpendFired = CombatSystem.CombatManager.BleedExecuteFired = 0;
            CombatSystem.CombatManager.BurstFired = CombatSystem.CombatManager.BurstBreakFired = 0;
            CombatSystem.CombatManager.CritOverflowFired = CombatSystem.CombatManager.CritExecuteFired = CombatSystem.CombatManager.CritRefireFired = 0;
            CombatSystem.CombatManager.FocusAttempted = CombatSystem.CombatManager.FocusCritted = CombatSystem.CombatManager.RenkiSpentTotal = 0;
            CombatSystem.CombatManager.DeckDisposeFired = CombatSystem.CombatManager.DeckShuffleFired = 0;
            CombatSystem.CombatManager.RoleFormedFired = CombatSystem.CombatManager.RoleOmniFired = 0;
            CombatSystem.CombatManager.WeaponChainFired = CombatSystem.CombatManager.WeaponExecuteFired = CombatSystem.CombatManager.WeaponGaryoFired = CombatSystem.CombatManager.WeaponBashFired = CombatSystem.CombatManager.GuardEchoFired = 0;
            ItemSystem.AxisPool.RunSkips = ItemSystem.AxisPool.RunSkipGold = ItemSystem.AxisPool.RunAxisRerolls = ItemSystem.AxisPool.RunMainAxisPicks = 0;
            ItemSystem.PassiveSkills.PassiveSkillManager.ChainDeepestPath = "";
            ItemSystem.PassiveSkills.Keywords.Kw.HeatMaxBurstsOneAdd = 0;
            ItemSystem.PassiveSkills.Keywords.Kw.HeatMaxBurstsInfo = "";
            CombatSystem.CombatManager.AttackSumMax = 0;
            CombatSystem.CombatManager.AttackSumMaxInfo = "";

            // [計装 2026-11-10] 実際に入っていた整備パネルの段 (配点の指定が予算で切り詰められていないかを、 ランの記録で確かめる)
            if (_cur != null)
            {
                var mst = MetaProgression.MetaProgressManager.Instance?.State;
                if (mst != null)
                {
                    _cur.metaRanks = mst.DescribeBoard();   // 2026-11-23〜 整備盤 (開いたマス・置き方)・旧: 基礎整備・枠・モジュール
                }
                _cur.startClass = gm.Run != null ? gm.Run.playerClass.ToString() : "";
                _cur.policySig = PolicySignature();   // [計装 2026-11-17] 実際に効いていた方策の設定 (腕の取り違えを runs の記録で確かめる)
            }

            // [診断] 軸の品をまとめて開幕に配る (2026-11-07)。 軸に深く投資した構成が実際に強いかを因果で測る。
            if (!string.IsNullOrEmpty(axisPackageAxis) && gm.Run != null) GrantAxisPackage(index, gm.Run);
            // [診断] 武器を 1 本渡して装備させる (2026-11-07)。 GrantOne は AddPassiveItem + TryAutoEquip で、 乱数を使わない。
            if (!string.IsNullOrEmpty(grantStartWeapon) && gm.Run != null) { GrantOne(gm.Run, grantStartWeapon); _cur?.acquiredItemsEver.Add(grantStartWeapon); }

            // ランダム付与試行: このランの割り当てを引く。 引くだけで、 配るのは各層に着いてから。
            if (randomGrantTrial && gm.Run != null) RollGrantPlan(index, gm.Run);
            // 乖離調査 (2026-08-10): **ラン開始時点の構成**。 職業はここまでの
            //   GameRng 消費で決まるので、 ここが割れていれば乱数、 揃っていれば乱数より後の分岐。
            {
                var r = gm.Run;
                string pd = (r?.permanentDebuffs != null && r.permanentDebuffs.Count > 0)
                          ? string.Join("+", r.permanentDebuffs) : "なし";
                _probeRunConfig = $"{GameLoop.GameManager.SelectedClass}"
                                + $"/max{r?.playerMaxHP}"
                                + $"/整備盤HP+{MetaProgression.MetaProgressManager.Instance?.State?.BoardEffects?.hp ?? 0}"
                                + $"/メタ{metaBuffMode}"
                                + $"/恒久:{pd}";
            }
            _deckLaRunSeed = index;   // [#105] 山札の先読みの専用乱数もラン番号だけで決める
            ResetAblationRng(index);

            _prevCoins = gm.Run != null ? gm.Run.coins : 0;
            _prevMaterials = gm.Run != null ? gm.Run.weaponMaterials : 0;

            int iter = 0;
            int stall = 0;
            var lastPhase = gm.CurrentPhase;
            string lastNode = CurrentNodeId();
            int lastFloor = gm.Run?.Depth ?? 1;
            int lastHp = gm.Run?.playerHP ?? 0;
            // **番犬**: 1 ラン の実時間上限 (2026-08-10)。
            //   反復上限もストール検出も「状態が変わり続ける」形の固着には効かない
            //   ── 実際、 戦闘数が止まったまま 15 万フレーム回り続けるランが出た。
            //   バッチが 1 ラン で永久に止まると、 測定そのものが成立しない。
            float runStartRt = Time.realtimeSinceStartup;
            // (旧 Ultra の思考時間の控除と worker 待ちの空回りの除外は 2026-11-13 に削除・#135。 通常のランでは 0 / false だった)

            while (true)
            {
                if (_exceptionFlag)
                {
                    Finish(Outcome.Crash, $"例外: {_exceptionMsg}");
                    yield break;
                }
                // 到達した層の付与を配る。 計画は空のことがほとんどなので毎周でも安い。
                if (_grantPlan.Count > 0 || _grantGoldAmount > 0) ApplyDueGrants(gm);
                if (iter++ > maxIterationsPerRun)
                {
                    Finish(Outcome.Deadlock, $"反復上限超過 phase={gm.CurrentPhase} node={CurrentNodeId()}");
                    yield break;
                }
                if (runWatchdogSeconds > 0f
                    && Time.realtimeSinceStartup - runStartRt > runWatchdogSeconds)
                {
                    // **打ち切ったことを必ず残す。** 黙って捨てると、 集計だけ見て
                    //   「そういう分布なのだ」と読んでしまう。
                    Finish(Outcome.Deadlock,
                        $"番犬 {runWatchdogSeconds:F0}s 超過 phase={gm.CurrentPhase} node={CurrentNodeId()} "
                      + $"floor={gm.Run?.Depth ?? -1} 戦闘={_cur?.totalCombats ?? -1}");
                    yield break;
                }

                var phase = gm.CurrentPhase;
                heartbeat++;                 // 本体ループが生きている証拠 (外部観測用)
                lastPhaseSeen = phase.ToString();

                // 進展のないストール検出
                string node = CurrentNodeId();
                int fl = gm.Run?.Depth ?? 0;
                int hp = gm.Run?.playerHP ?? 0;
                if (phase == lastPhase && node == lastNode && fl == lastFloor && hp == lastHp)
                {
                    if (++stall > stallLimit)
                    {
                        string ev = phase == GameManager.GamePhase.EventEncounter && !string.IsNullOrEmpty(_lastEventInfo)
                            ? $" event=[{_lastEventInfo}]" : "";
                        Finish(Outcome.Deadlock, $"ストール phase={phase} node={node} floor={fl}{ev}");
                        yield break;
                    }
                }
                else stall = 0;

                // 5F突入時 (4→5) にチェーン進行状況をスナップショット
                if (fl == 5 && lastFloor != 5 && _cur != null && _cur.convictionStageAt5F < 0 && gm.Run != null)
                {
                    var rs = gm.Run;
                    _cur.convictionStageAt5F = rs.convictionStage;
                    var owned = rs.ownedPassiveItems;
                    _cur.hadConvictionItem5F = owned != null && owned.Contains(GameLoop.ConvictionSystem.IdConviction);
                    _cur.hadResolveAt5F     = owned != null && owned.Contains(GameLoop.ConvictionSystem.IdResolve);
                    _cur.hadTruthAt5F       = owned != null && owned.Contains(GameLoop.ConvictionSystem.IdTruth);
                    var flags = rs.ownedFlags;
                    _cur.hadFlagYogenAt5F    = flags != null && flags.Contains(GameLoop.ItemIds.HardshipProphecy);
                    _cur.hadFlagKakushinAt5F = flags != null && flags.Contains(GameLoop.ItemIds.HardshipConviction);
                }

                lastPhase = phase; lastNode = node; lastFloor = fl; lastHp = hp;

                // ラストスタンド発動検知
                TrackLastStand();
                TrackEconomy();

                bool finished = false;
                try
                {
                    using (BotTiming.Enter(TimingCatOf(phase)))   // [計装 2026-11-21] 所要の内訳
                        finished = Step(phase);
                }
                catch (Exception e)
                {
                    Finish(Outcome.Crash, $"Step例外 phase={phase}: {e.GetType().Name} {e.Message}");
                    yield break;
                }

                if (finished) yield break;

                // 高速化: 1フレームあたり複数 Step を回す。
                // GameManager は同期遷移なので問題ないが、UI/演出が必要な場合は stepsPerYield=1 にする。
                _innerStepCount++;
                if (_innerStepCount >= Mathf.Max(1, stepsPerYield))
                {
                    _innerStepCount = 0;
                    BotTiming.Enter(BotTiming.Cat.Frame);
                    yield return null;
                    BotTiming.Exit();
                }
            }
        }

        private int _innerStepCount;

        private static BotTiming.Cat TimingCatOf(GameManager.GamePhase phase)
        {
            switch (phase)
            {
                case GameManager.GamePhase.MapNavigation: return BotTiming.Cat.Nav;
                case GameManager.GamePhase.Combat: return BotTiming.Cat.CombatBot;
                case GameManager.GamePhase.ShopVisit: return BotTiming.Cat.Shop;
                case GameManager.GamePhase.EventEncounter: return BotTiming.Cat.Event;
                default: return BotTiming.Cat.Rest;
            }
        }

        /// <summary>現フェーズに対する1アクション。ラン終了時 true。</summary>
        private bool Step(GameManager.GamePhase phase)
        {
            var gm = GameManager.Instance;

            switch (phase)
            {
                case GameManager.GamePhase.Title:
                case GameManager.GamePhase.RunStart:
                case GameManager.GamePhase.FloorIntro:
                    return false; // GameManager が即座に MapNavigation へ遷移

                case GameManager.GamePhase.MapNavigation:
                    return DoNavigate();

                case GameManager.GamePhase.Combat:
                    // **フェーズが Combat なのに戦闘が動いていない状態を可視化する。**
                    //   ここが起きると RunCombatWithItems は即 return し、 ループが空回りして
                    //   「ストール phase=Combat」としか出ない ── 理由が残らないので追えない。
                    //   バッチ中は filterLogType=Error なので Error で出す (Log は落ちる)。
                    {
                        var cmProbe = CombatManager.Instance;
                        if (cmProbe == null || !cmProbe.IsCombatActive)
                        {
                            if (++_combatInactiveStreak == 20)
                                Debug.LogError("[AutoRunner] 戦闘フェーズだが戦闘が非アクティブ: "
                                    + $"cm={(cmProbe == null ? "null" : "有")} "
                                    + $"enemy={(cmProbe?.CurrentEnemy?.id ?? "null")} "
                                    + $"node={CurrentNodeId()} floor={gm.Run?.Depth} "
                                    + $"gmEnemy={(gm.CurrentEnemy?.id ?? "null")} "
                                    // 開始処理が「入った」通番と「完了した」通番。 食い違えば
                                    // StartCombatInternal が途中で抜けている。
                                    + $"startEntered={cmProbe?.StartCombatEntered} "
                                    + $"startCompleted={cmProbe?.StartCombatCompleted} "
                                    // 開始処理が完了しているのに非アクティブ ＝ 一度始まって
                                    // すぐ終わった。 どちらの HP が尽きていたかで原因が割れる。
                                    + $"pHP={cmProbe?.PlayerHP} eHP={cmProbe?.EnemyHP} "
                                    + $"runHP={gm.Run?.playerHP}/{gm.Run?.playerMaxHP} "
                                    + $"eMax={cmProbe?.CurrentEnemy?.maxHP}");
                        }
                        else _combatInactiveStreak = 0;
                    }
                    RunCombatWithItems(gm);
                    return false;

                case GameManager.GamePhase.BattleResult:
                    // 6Fクリア時のビルド情報を後でサルベージできるよう、撃破直後にスナップショット
                    bool floor6BossWinPending = gm.LastCombatResult.HasValue
                        && gm.LastCombatResult.Value.playerWon
                        && MapManager.Instance?.CurrentNode != null
                        && MapManager.Instance.CurrentNode.type == TileType.Boss
                        && gm.Run != null && gm.Run.Depth == 6;
                    // (旧 TryDropRapierOnFloor4Boss は撤去。レイピアは 4F イベント「亡霊との決闘」 で正規配布される)
                    gm.ConfirmBattleResult();
                    if (floor6BossWinPending) Capture6FClearSnapshot(gm);
                    return false;

                case GameManager.GamePhase.Reward:
                    // 戦闘後ドロップの 3 択 (2026-11-22・旧 2 択)。 秘宝: 欲しい品 (BotHooks.WantsPassive) の中で買いの点が一番の品・無ければ見送り換金 (イベントの択と同じ BotHooks.ChooseOrSkip)。
                    //   消耗品: 未所持 > 寄せの軸の品 > 先頭。
                    while (gm.HasPendingRewardChoice)
                    {
                        var offer = gm.CurrentRewardChoice;
                        int pick = 0;
                        if (ItemSystem.AxisPool.SkipGoldFor(offer) > 0) pick = BotHooks.ChooseOrSkip(offer);
                        else
                        {
                            var owned = gm.Run?.ownedPassiveItems;
                            int bestS = -1;
                            for (int i = 0; i < offer.Count; i++)
                            {
                                int sc = (owned != null && owned.Contains(offer[i]) ? 0 : 2) + (!string.IsNullOrEmpty(buyAxisFocus) && IsAxisFocusItem(offer[i]) ? 1 + BotHooks.BranchAdj(offer[i]) : 0);
                                if (sc > bestS) { bestS = sc; pick = i; }
                            }
                        }
                        if (pick >= 0) _cur.rewardPicks++; else _cur.rewardSkips++;
                        gm.ResolveRewardChoice(pick);
                    }
                    gm.ConfirmReward();
                    return false;

                case GameManager.GamePhase.RestStop:
                {
                    if (IsUltraMacroActive && UltraMacroPolicy.UnshackledRest)
                    {
                        ExecuteUltraRest(gm, UltraMacroPolicy.Choose);
                        return false;
                    }
                    // 休憩は回復/多めに休む/武器強化/端子強化/端子除去から 1 つを選ぶ。
                    var run = gm.Run;
                    float hpR = run.playerMaxHP > 0 ? (float)run.playerHP / run.playerMaxHP : 1f;
                    int cost = GameManager.WeaponUpgradeCost(run);
                    bool greedyBossPrep = !_curCombatAverse && _curBossNear;
                    bool canUpgrade    = cost != int.MaxValue && run.weaponMaterials >= cost;
                    var sim = gm.FreeMap;
                    bool hasMap = sim != null;
                    bool hunted = hasMap && sim.FoeAlive && sim.FoeMode == MapSystem.FreeMove.FoeMode.Chase;
                    bool hasProv = run.provision >= MapSystem.FreeMove.FreeMapParams.RestMoreProvision;
                    bool inStorm = hasMap && sim.StormMode && sim.InStorm(sim.Me);
                    int stormDmg = inStorm ? MapSystem.FreeMove.FreeMapParams.StormHpAt(sim.Floor) * MapSystem.FreeMove.FreeMapParams.RestMoreTurns : 0;
                    bool stormBlocksMore = false;
                    if (inStorm && stormDmg > 0)
                    {
                        float bonus = run.nextRestHealBonusPct > 0 ? run.nextRestHealBonusPct / 100f : 0f;
                        float healMul = MetaProgression.MetaDebuffApplicator.GetHealMultiplier();
                        int healMoreAmt = UnityEngine.Mathf.CeilToInt(run.playerMaxHP * (MapSystem.FreeMove.FreeMapParams.RestMoreRatio + bonus) * healMul);
                        int hpAfterMore = System.Math.Min(run.playerMaxHP, run.playerHP + System.Math.Max(0, healMoreAmt));
                        float baseRatio = gm.ActiveModifier != null ? gm.ActiveModifier.restHealMultiplier : 0.3f;
                        float metaRestMul = 1f + MetaProgression.MetaBuffApplicator.GetRestHealPct() / 100f;
                        int healNormalAmt = UnityEngine.Mathf.CeilToInt(run.playerMaxHP * (baseRatio + bonus) * healMul * metaRestMul);
                        int hpAfterNormal = System.Math.Min(run.playerMaxHP, run.playerHP + System.Math.Max(0, healNormalAmt));
                        stormBlocksMore = hpAfterMore <= stormDmg || hpAfterMore - stormDmg <= hpAfterNormal;
                    }

                    if (!IsUltraMacroActive)
                    {
                        // Super 休憩方策 (Batch B 2026-12-05):
                        //   1. HP 十分 (>60%・ボス近接時は >=80%) かつ鍛造可能なら武器鍛造を優先
                        //   2. HP 60% 未満・非追跡・物資十分・嵐待機で致死/通常回復以下にならないなら多めに休む
                        //   3. 鍛造不可・HP 十分なら端子強化
                        //   4. HP 85% 以上なら基本端子を 1 枚除去
                        //   5. それ以外は通常回復
                        bool hpEnoughSuper = hpR > 0.60f && !(greedyBossPrep && hpR < 0.80f);
                        if (canUpgrade && hpEnoughSuper) { gm.RestUpgrade(); return false; }
                        if (hpR < 0.60f && hasMap && !hunted && hasProv && !stormBlocksMore) { gm.RestHealMore(); return false; }
                        if (!canUpgrade && hpEnoughSuper && TryRestUpgradeTerminal(gm)) return false;
                        if (hpR >= 0.85f && TryRestRemoveTerminal(gm)) return false;
                        gm.RestHeal();
                        return false;
                    }

                    // 旧休憩方策 (非自由化 Ultra の 1-bit 互換を維持)
                    bool richMaterials = canUpgrade && run.weaponMaterials >= (long)cost * 2L;
                    bool nextStepReachesT4 =
                        canUpgrade &&
                        !string.IsNullOrEmpty(run.equippedWeaponId) &&
                        ItemSystem.ItemDatabase.Instance?.GetItem(run.equippedWeaponId)?.tier == 3 &&
                        run.weaponPlus > 0;
                    int restPick;
                    if (nextStepReachesT4 && hpR > 0.25f)
                        restPick = RestUpgradeIndex;
                    else if (richMaterials && hpR > 0.30f)
                        restPick = RestUpgradeIndex;
                    else if (greedyBossPrep && hpR < 0.8f)
                        restPick = RestHealIndex;
                    else if (hpR <= 0.40f)
                        restPick = RestHealIndex;
                    else if (canUpgrade)
                        restPick = RestUpgradeIndex;
                    else
                        restPick = RestHealIndex;

                    bool hpEnough = hpR > 0.40f && !(greedyBossPrep && hpR < 0.8f);
                    if (!canUpgrade && hpEnough && TryRestUpgradeTerminal(gm)) return false;
                    if (restPick == RestUpgradeIndex) { gm.RestUpgrade(); return false; }

                    if (hpR >= 0.95f && TryRestRemoveTerminal(gm)) return false;
                    if (hpR < 0.6f && hasMap && !hunted && hasProv && !stormBlocksMore) { gm.RestHealMore(); return false; }
                    gm.RestHeal();
                    return false;
                }

                case GameManager.GamePhase.ShopVisit:
                    DoShop();
                    return false;

                case GameManager.GamePhase.EventEncounter:
                    DoEvent();
                    return false;

                case GameManager.GamePhase.TreasureOpen:
                case GameManager.GamePhase.TrapTriggered:
                    gm.ConfirmTileEvent();
                    return false;

                case GameManager.GamePhase.ExchangeTile:
                    // 交換は最低Tierパッシブ→上位の 2 択の厳密アップグレード。所持があれば必ず交換。
                    //   差し出す品は BotHooks.ChooseLowestBuyScore (買いの点が一番低い物)、 受け取る品は ChooseByBuyScore (点の高い方・2026-11-20)。
                    if (gm.CanExchangeTile) gm.DoExchangeTile();
                    else gm.SkipExchangeTile();
                    return false;

                case GameManager.GamePhase.GateRitual:
                    // **方針: 3 工程とも払う (既定)。** 欠陥は避けられる限り避ける。
                    //   払えないとき (最大HP を割る / 遺物が 2 個未満 / 物資 40 未満) だけ
                    //   〈不完全な〜〉が付く。
                    //
                    //   **これは方策であって最適解ではない。** 旧儀式では「払う方が
                    //   −4.33pt で一方的に損」という測定結果が出た前例がある。
                    //   門は代償も罰も別物なので再測定が要る ── 工程ごとに払う/払わないを
                    //   切り替えるアームを組んで McNemar で比べること (§15-1 の配点スイープと同じ形)。
                    if (!gateBotSkipsAll)
                    {
                        if (IsUltraMacroActive && UltraMacroPolicy.UnshackledGate)
                        {
                            ExecuteUltraGate(gm, UltraMacroPolicy.Choose);
                        }
                        else
                        {
                            // Batch B (3b_med_dotskip): 欠陥廃止により Super も DoT/Tank ビルドでは血を温存する BotDecideBlood を使う。
                            bool bloodOk = GameLoop.GateBoons.BotDecideBlood(gm.Run);
                            gm.OfferGateBlood(gateBotPaysBlood && bloodOk);
                            gm.OfferGateRelicAt(gateBotPaysRelics ? GameLoop.GateBoons.BotDecideRelicIndex(gm.Run) : -1);
                            gm.OfferGateTransfer(gateBotPaysTransfer && GameLoop.GateBoons.BotDecideTransfer(gm.Run));
                        }
                    }
                    // 素通り (gateBotSkipsAll) は**計測専用の対照群**。 工程を 1 つも解決しないので
                    //   代償も欠陥も無い ＝「門が無かったラン」。 製品では起こらない。
                    gm.CompleteGateRitual();
                    return false;

                case GameManager.GamePhase.FloorClear:
                    gm.ConfirmFloorClear();
                    return false;

                case GameManager.GamePhase.RiftChoice:
                    // ヴェスカ撃破後の一択 (2026-08-17)。 **必ず答えること** ── 放置すると
                    //   RunClear へ進まずバッチが止まる。
                    //   BOT は常に「閉じる」= TRUE END。 勝敗の計測値は分岐で変わらないので、 どちらでもよい。
                    gm.ChooseRiftFate(false);
                    return false;

                case GameManager.GamePhase.RunClear:
                    FinishClear();
                    return true;

                case GameManager.GamePhase.GameOver:
                    FinishGameOver();
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>Super BOT の〈門〉血の代償判断 (2026-12-05): 支払い後に HP 48 以上残るなら払う (dotTank ビルドでも拒否しない)。
        /// GateBoons.BotDecideBlood 本体は Ultra (GateUltra の特徴・事前知識) 互換のため変更しない。</summary>
        private static bool SuperDecideGateBlood(GameLoop.RunState run)
        {
            if (run == null || run.lastStandActive) return false;
            int demand = GameLoop.GateBoons.CalcBloodDemand(run.playerMaxHP);
            int afterMax = run.playerMaxHP - demand;
            if (afterMax < 1) return false;
            int afterHp = run.playerHP < afterMax ? run.playerHP : afterMax;
            return afterHp >= 48;
        }

        // ===== 行動方針: 前進貪欲 + 生存重視 =====
    }
}
