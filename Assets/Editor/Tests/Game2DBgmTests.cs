#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using CombatSystem;
using EventSystem;
using GameLoop;
using NUnit.Framework;
using UI.Game2D;

namespace AutoTest.EditorTests
{
    /// <summary>
    /// BGM 26 曲統合・イベント雰囲気分類・灰燼の王 P1/P2・ヴェスカ P4・RunClear OneShot・
    /// 2 層以降降下ロード (The North 非中断＆降下足音)・FloorClear 自動スキップ＆AshThroneMoment 維持の回帰テスト。
    /// </summary>
    [TestFixture]
    public sealed class Game2DBgmTests
    {
        private const string BgmDir = "Assets/Resources/Game2D/Bgm";

        private static EnemyData MakeEnemy(string id, bool elite = false, int maxHp = 100)
            => new EnemyData { id = id, displayName = id, elite = elite, maxHP = maxHp };

        // ── 1. 全 26 スロット定数と OGG アセット整合 ──

        [Test]
        public void AllSlots_Has26UniqueSlots_AndMatchesDeployedOggs()
        {
            Assert.That(Game2DBgm.AllSlots.Length, Is.EqualTo(26));
            var set = new HashSet<string>(Game2DBgm.AllSlots);
            Assert.That(set.Count, Is.EqualTo(26), "スロット定数に重複がある");

            Assert.That(File.Exists(Path.Combine(BgmDir, "bgm_loading.ogg")), Is.False,
                "1 層ロードは無音仕様のため bgm_loading.ogg は配置しない");

            foreach (var slot in Game2DBgm.AllSlots)
            {
                string p = Path.Combine(BgmDir, slot + ".ogg");
                Assert.That(File.Exists(p), Is.True, $"未配置の BGM ファイル: {p}");
                Assert.That(new FileInfo(p).Length, Is.GreaterThan(0), $"空ファイル: {p}");
            }

            var diskOggs = Directory.GetFiles(BgmDir, "*.ogg");
            Assert.That(diskOggs.Length, Is.EqualTo(26), "配置 OGG 数が 26 曲と一致しない");
            foreach (var f in diskOggs)
            {
                string name = Path.GetFileNameWithoutExtension(f);
                Assert.That(set.Contains(name), Is.True, $"定数未対応の OGG: {name}");
            }
        }

        [Test]
        public void OneShot_ContainsOnlyFloorClearGameOverRunClear()
        {
            var expected = new HashSet<string> { Game2DBgm.FloorClear, Game2DBgm.GameOver, Game2DBgm.RunClear };
            foreach (var slot in Game2DBgm.AllSlots)
            {
                Assert.That(Game2DBgm.IsOneShot(slot), Is.EqualTo(expected.Contains(slot)), $"OneShot 判定不一致: {slot}");
            }
            Assert.That(Game2DBgm.IsOneShot(null), Is.False);
            Assert.That(Game2DBgm.IsOneShot(""), Is.False);
        }

        // ── 2. 航行・嵐フェーズルーティング ──

        [Test]
        public void NavTrackFor_StormPhases_RouteCorrectly()
        {
            Assert.That(Game2DBgm.NavTrackFor(false, 0), Is.EqualTo(Game2DBgm.Nav));
            Assert.That(Game2DBgm.NavTrackFor(false, 3), Is.EqualTo(Game2DBgm.Nav));
            Assert.That(Game2DBgm.NavTrackFor(true, 0),  Is.EqualTo(Game2DBgm.Nav));
            Assert.That(Game2DBgm.NavTrackFor(true, 1),  Is.EqualTo(Game2DBgm.NavStormEarly));
            Assert.That(Game2DBgm.NavTrackFor(true, 2),  Is.EqualTo(Game2DBgm.NavStormEarly));
            Assert.That(Game2DBgm.NavTrackFor(true, 3),  Is.EqualTo(Game2DBgm.NavStormLate));
            Assert.That(Game2DBgm.NavTrackFor(true, 4),  Is.EqualTo(Game2DBgm.NavStormLate));
        }

        // ── 3. 戦闘・ボス・Ash King P1/P2・Vesca P1〜4 ──

        [Test]
        public void BattleTrack_RoutesNormalElitePursuerAndAllBosses()
        {
            Assert.That(Game2DBgm.ResolveBattleTrack(true, MakeEnemy("slime", true), 50, 50, false, null), Is.EqualTo(Game2DBgm.Pursuer));
            Assert.That(Game2DBgm.ResolveBattleTrack(true, null, 0, 0, false, null), Is.EqualTo(Game2DBgm.Pursuer));
            Assert.That(Game2DBgm.ResolveBattleTrack(false, null, 0, 0, false, null), Is.EqualTo(Game2DBgm.Battle));
            Assert.That(Game2DBgm.ResolveBattleTrack(false, MakeEnemy("slime", false), 50, 50, false, null), Is.EqualTo(Game2DBgm.Battle));
            Assert.That(Game2DBgm.ResolveBattleTrack(false, MakeEnemy("slime_elite", true), 80, 80, false, null), Is.EqualTo(Game2DBgm.Elite));

            foreach (var id in new[] { BossIds.FarmBoss, BossIds.TutorialBoss, BossIds.Layer1Goblin, BossIds.Layer3Goblin, BossIds.Layer3Marsh, BossIds.Layer3Mirror })
                Assert.That(Game2DBgm.ResolveBattleTrack(false, MakeEnemy(id), 100, 100, false, null), Is.EqualTo(Game2DBgm.Boss), id);

            Assert.That(Game2DBgm.ResolveBattleTrack(false, MakeEnemy(BossIds.Layer5Judgment), 500, 500, false, null), Is.EqualTo(Game2DBgm.BossJudge));
            Assert.That(Game2DBgm.ResolveBattleTrack(false, MakeEnemy(BossIds.Layer5Hidden),   500, 500, false, null), Is.EqualTo(Game2DBgm.BossChevalier));

            Assert.That(Game2DBgm.ResolveBattleTrack(false, MakeEnemy(BossIds.VescaP1),    500, 500, false, null), Is.EqualTo(Game2DBgm.BossVesca));
            Assert.That(Game2DBgm.ResolveBattleTrack(false, MakeEnemy(BossIds.VescaP2),    500, 500, false, null), Is.EqualTo(Game2DBgm.BossVesca));
            Assert.That(Game2DBgm.ResolveBattleTrack(false, MakeEnemy(BossIds.VescaP3),    500, 500, false, null), Is.EqualTo(Game2DBgm.BossVesca));
            Assert.That(Game2DBgm.ResolveBattleTrack(false, MakeEnemy(BossIds.VescaFinal), 500, 500, false, null), Is.EqualTo(Game2DBgm.BossVescaFinal));
        }

        [Test]
        public void BattleTrack_AshKing_SwitchesAt50Pct_AndNeverMisfiresOnKillOrResult()
        {
            var ash = MakeEnemy(BossIds.Layer6Ash, false, 1000);

            // 戦闘中: HP > 50% は P1、HP <= 50% (生存) は P2
            Assert.That(Game2DBgm.ResolveBattleTrack(false, ash, 1000, 1000, false, null), Is.EqualTo(Game2DBgm.BossAsh));
            Assert.That(Game2DBgm.ResolveBattleTrack(false, ash, 501,  1000, false, Game2DBgm.BossAsh), Is.EqualTo(Game2DBgm.BossAsh));
            Assert.That(Game2DBgm.ResolveBattleTrack(false, ash, 500,  1000, false, Game2DBgm.BossAsh), Is.EqualTo(Game2DBgm.BossAshP2));
            Assert.That(Game2DBgm.ResolveBattleTrack(false, ash, 1,    1000, false, Game2DBgm.BossAshP2), Is.EqualTo(Game2DBgm.BossAshP2));

            // P1 (HP > 50%) から一撃撃破した瞬間・BattleResult で P2 が誤爆しないこと
            Assert.That(Game2DBgm.ResolveBattleTrack(false, ash, 0, 1000, false, Game2DBgm.BossAsh), Is.EqualTo(Game2DBgm.BossAsh));
            Assert.That(Game2DBgm.ResolveBattleTrack(false, ash, 0, 1000, true,  Game2DBgm.BossAsh), Is.EqualTo(Game2DBgm.BossAsh));

            // P2 から撃破した瞬間・BattleResult で P1 へ巻き戻らないこと
            Assert.That(Game2DBgm.ResolveBattleTrack(false, ash, 0, 1000, false, Game2DBgm.BossAshP2), Is.EqualTo(Game2DBgm.BossAshP2));
            Assert.That(Game2DBgm.ResolveBattleTrack(false, ash, 0, 1000, true,  Game2DBgm.BossAshP2), Is.EqualTo(Game2DBgm.BossAshP2));

            // 敗北リザルト時も戦闘中の曲をそのまま維持
            Assert.That(Game2DBgm.ResolveBattleTrack(false, ash, 600, 1000, true, Game2DBgm.BossAsh),   Is.EqualTo(Game2DBgm.BossAsh));
            Assert.That(Game2DBgm.ResolveBattleTrack(false, ash, 300, 1000, true, Game2DBgm.BossAshP2), Is.EqualTo(Game2DBgm.BossAshP2));

            // maxHp 0 の保護
            Assert.That(Game2DBgm.ResolveBattleTrack(false, ash, 0, 0, false, null), Is.EqualTo(Game2DBgm.BossAsh));
        }

        // ── 4. 全イベント雰囲気分類の完全網羅 ──

        [Test]
        public void EventClassification_ExplicitlyCoversAllEventsInBothLists_AndFallbacksUnknownToDark()
        {
            var allEvents = new List<EventDefinition>();
            allEvents.AddRange(EventParser.ParseAll(File.ReadAllText("Assets/Resources/Events/event_list.txt")));
            allEvents.AddRange(EventParser.ParseAll(File.ReadAllText("Assets/Resources/Events/event_list_observatory.txt")));

            Assert.That(allEvents.Count, Is.GreaterThanOrEqualTo(71), "イベント総数が想定より少ない");

            var valid = new HashSet<string> { Game2DBgm.EventDark, Game2DBgm.EventQuiet, Game2DBgm.EventWarm };
            var counts = new Dictionary<string, int>
            {
                { Game2DBgm.EventDark, 0 },
                { Game2DBgm.EventQuiet, 0 },
                { Game2DBgm.EventWarm, 0 },
            };

            foreach (var ev in allEvents)
            {
                Assert.That(Game2DBgm.TryGetExplicitEventTrack(ev.name, out var track), Is.True,
                    $"イベント '{ev.name}' が Game2DBgm.EventTracks に未登録");
                Assert.That(valid.Contains(track), Is.True, $"イベント '{ev.name}' の曲 '{track}' が不正");
                Assert.That(Game2DBgm.EventTrackFor(ev), Is.EqualTo(track));
                counts[track]++;
            }

            Assert.That(counts[Game2DBgm.EventDark],  Is.GreaterThan(0));
            Assert.That(counts[Game2DBgm.EventQuiet], Is.GreaterThan(0));
            Assert.That(counts[Game2DBgm.EventWarm],  Is.GreaterThan(0));

            // 未知・null は EventDark へフォールバック
            Assert.That(Game2DBgm.EventTrackFor(null), Is.EqualTo(Game2DBgm.EventDark));
            Assert.That(Game2DBgm.EventTrackForName(null), Is.EqualTo(Game2DBgm.EventDark));
            Assert.That(Game2DBgm.EventTrackForName(""), Is.EqualTo(Game2DBgm.EventDark));
            Assert.That(Game2DBgm.EventTrackForName("存在しないイベント名"), Is.EqualTo(Game2DBgm.EventDark));
        }

        // ── 5. エンディング・RunClear・ロード・施設・BOT 消音 ──

        [Test]
        public void EndingTrackFor_MapsAllEndingsWithoutGap()
        {
            Assert.That(Game2DEndingScreen.TrackFor(Endings.End1.id),   Is.EqualTo(Game2DBgm.End12));
            Assert.That(Game2DEndingScreen.TrackFor(Endings.End2.id),   Is.EqualTo(Game2DBgm.End12));
            Assert.That(Game2DEndingScreen.TrackFor(Endings.End3.id),   Is.EqualTo(Game2DBgm.End3));
            Assert.That(Game2DEndingScreen.TrackFor(Endings.EndGoodId), Is.EqualTo(Game2DBgm.EndGood));
            Assert.That(Game2DEndingScreen.TrackFor(Endings.EndTrueId), Is.EqualTo(Game2DBgm.EndTrue));
            Assert.That(Game2DEndingScreen.TrackFor(null),              Is.EqualTo(Game2DBgm.End12));
        }

        [Test]
        public void PhaseRouting_RunClearOneShot_LoadingFloors_AndFacilities()
        {
            // RunClear: エンディング表示中はエンディング曲、閉じた後は keep ではなく bgm_run_clear (OneShot)
            Assert.That(Game2DBgm.ResolvePhaseTrack(false, false, GameManager.GamePhase.RunClear,
                false, -1, false, true, Game2DBgm.EndTrue, Game2DBgm.BossVescaFinal, false, null, 0, 0, null, false, 0),
                Is.EqualTo(Game2DBgm.EndTrue));
            Assert.That(Game2DBgm.ResolvePhaseTrack(false, false, GameManager.GamePhase.RunClear,
                false, -1, false, false, null, Game2DBgm.EndTrue, false, null, 0, 0, null, false, 0),
                Is.EqualTo(Game2DBgm.RunClear));

            // ロード画面: 0層(序層)・1層・中断セーブ復帰は無音(null)、2層以降降下は bgm_floor_clear
            Assert.That(Game2DLoadingScreen.IsDescentFloor(0, false), Is.False);
            Assert.That(Game2DLoadingScreen.IsDescentFloor(1, false), Is.False);
            Assert.That(Game2DLoadingScreen.IsDescentFloor(2, false), Is.True);
            Assert.That(Game2DLoadingScreen.IsDescentFloor(5, false), Is.True);
            Assert.That(Game2DLoadingScreen.IsDescentFloor(3, true),  Is.False, "中断セーブ復帰では降下演出を鳴らさない");

            Assert.That(Game2DBgm.ResolvePhaseTrack(false, false, GameManager.GamePhase.MapNavigation,
                true, 0, false, false, null, Game2DBgm.Nav, false, null, 0, 0, null, false, 0), Is.Null);
            Assert.That(Game2DBgm.ResolvePhaseTrack(false, false, GameManager.GamePhase.MapNavigation,
                true, 1, false, false, null, Game2DBgm.Nav, false, null, 0, 0, null, false, 0), Is.Null);
            Assert.That(Game2DBgm.ResolvePhaseTrack(false, false, GameManager.GamePhase.MapNavigation,
                true, 2, true,  false, null, Game2DBgm.Boss, false, null, 0, 0, null, false, 0), Is.EqualTo(Game2DBgm.FloorClear));
            Assert.That(Game2DBgm.ResolvePhaseTrack(false, false, GameManager.GamePhase.MapNavigation,
                true, 3, false, false, null, null, false, null, 0, 0, null, false, 0), Is.Null);

            // 施設・ゲート・リワード・ゲームオーバー・タイトル・BOT
            Assert.That(Game2DBgm.ResolvePhaseTrack(false, false, GameManager.GamePhase.ShopVisit,  false, -1, false, false, null, Game2DBgm.Nav, false, null, 0, 0, null, false, 0), Is.EqualTo(Game2DBgm.Shop));
            Assert.That(Game2DBgm.ResolvePhaseTrack(false, false, GameManager.GamePhase.RestStop,   false, -1, false, false, null, Game2DBgm.Nav, false, null, 0, 0, null, false, 0), Is.EqualTo(Game2DBgm.Rest));
            Assert.That(Game2DBgm.ResolvePhaseTrack(false, false, GameManager.GamePhase.GateRitual, false, -1, false, false, null, Game2DBgm.Nav, false, null, 0, 0, null, false, 0), Is.EqualTo(Game2DBgm.Gate));
            Assert.That(Game2DBgm.ResolvePhaseTrack(false, false, GameManager.GamePhase.RiftChoice, false, -1, false, false, null, Game2DBgm.BossVescaFinal, false, null, 0, 0, null, false, 0), Is.EqualTo(Game2DBgm.Gate));
            Assert.That(Game2DBgm.ResolvePhaseTrack(false, false, GameManager.GamePhase.Reward,     false, -1, false, false, null, Game2DBgm.BossJudge, false, null, 0, 0, null, false, 0), Is.EqualTo(Game2DBgm.BossJudge));
            Assert.That(Game2DBgm.ResolvePhaseTrack(false, false, GameManager.GamePhase.GameOver,   false, -1, false, false, null, Game2DBgm.Battle, false, null, 0, 0, null, false, 0), Is.EqualTo(Game2DBgm.GameOver));
            Assert.That(Game2DBgm.ResolvePhaseTrack(false, false, GameManager.GamePhase.Title,      false, -1, false, false, null, Game2DBgm.Nav, false, null, 0, 0, null, false, 0), Is.Null);
            Assert.That(Game2DBgm.ResolvePhaseTrack(true,  false, GameManager.GamePhase.MapNavigation, false, -1, false, false, null, Game2DBgm.Nav, false, null, 0, 0, null, false, 0), Is.Null);
            Assert.That(Game2DBgm.ResolvePhaseTrack(false, true,  GameManager.GamePhase.MapNavigation, false, -1, false, false, null, Game2DBgm.Nav, false, null, 0, 0, null, false, 0), Is.Null);
        }

        // ── 6. The North 非中断＆完了後自動クロスフェード＆非航行即切替 ──

        [Test]
        public void FloorClearHold_ContinuesDuringNav_TransitionsOnComplete_AndCutsOnNonNav()
        {
            // 再生中は航行系 3 種へ切り替えず FloorClear を維持
            Assert.That(Game2DBgm.ApplyFloorClearHold(Game2DBgm.Nav,           Game2DBgm.FloorClear, true), Is.EqualTo(Game2DBgm.FloorClear));
            Assert.That(Game2DBgm.ApplyFloorClearHold(Game2DBgm.NavStormEarly, Game2DBgm.FloorClear, true), Is.EqualTo(Game2DBgm.FloorClear));
            Assert.That(Game2DBgm.ApplyFloorClearHold(Game2DBgm.NavStormLate,  Game2DBgm.FloorClear, true), Is.EqualTo(Game2DBgm.FloorClear));

            // 再生完了後は自動で航行 BGM へ移行
            Assert.That(Game2DBgm.ApplyFloorClearHold(Game2DBgm.Nav,           Game2DBgm.FloorClear, false), Is.EqualTo(Game2DBgm.Nav));
            Assert.That(Game2DBgm.ApplyFloorClearHold(Game2DBgm.NavStormEarly, Game2DBgm.FloorClear, false), Is.EqualTo(Game2DBgm.NavStormEarly));
            Assert.That(Game2DBgm.ApplyFloorClearHold(Game2DBgm.NavStormLate,  Game2DBgm.FloorClear, false), Is.EqualTo(Game2DBgm.NavStormLate));

            // 戦闘・店・休憩・イベント・門・ゲームオーバー・タイトル(null)へは再生中でも即切替
            foreach (var interrupt in new[] { Game2DBgm.Battle, Game2DBgm.Elite, Game2DBgm.Pursuer, Game2DBgm.Boss, Game2DBgm.Shop, Game2DBgm.Rest, Game2DBgm.EventDark, Game2DBgm.EventQuiet, Game2DBgm.EventWarm, Game2DBgm.Gate, Game2DBgm.GameOver, null })
            {
                Assert.That(Game2DBgm.ApplyFloorClearHold(interrupt, Game2DBgm.FloorClear, true), Is.EqualTo(interrupt), $"非航行への即切替失敗: {interrupt ?? "null"}");
            }

            // 他曲へ切り替わった後に航行へ戻っても FloorClear が再発火しないこと
            Assert.That(Game2DBgm.ApplyFloorClearHold(Game2DBgm.Nav, Game2DBgm.Shop, true),  Is.EqualTo(Game2DBgm.Nav));
            Assert.That(Game2DBgm.ApplyFloorClearHold(Game2DBgm.Nav, Game2DBgm.Nav,  true),  Is.EqualTo(Game2DBgm.Nav));
            Assert.That(Game2DBgm.ApplyFloorClearHold(Game2DBgm.Nav, null,           false), Is.EqualTo(Game2DBgm.Nav));
        }

        [Test]
        public void AshThroneMoment_FloorClearPhase_IsSilent_ThenFloor5DescentTriggersAndRestartsFloorClear()
        {
            // 4 層灰燼の王 真実ルート: GamePhase.FloorClear (AshThroneMoment) 中は bgm_floor_clear を誤爆させず無音(null)へフェードアウト
            string afterAsh = Game2DBgm.ResolvePhaseTrack(
                false, false, GameManager.GamePhase.FloorClear,
                loadingShowing: false, loadingFloor: -1, loadingIsDescent: false,
                endingShowing: false, endingTrack: null,
                keep: Game2DBgm.BossAshP2,
                inPursuerOrFamiliar: false, enemy: null, enemyHp: 0, enemyMaxHp: 0,
                eventName: null, stormMode: false, stormPhase: 0);
            Assert.That(afterAsh, Is.Null, "AshThroneMoment (GamePhase.FloorClear) 中は静寂 (null) にし bgm_floor_clear を誤爆させない");

            // 読了後に「次の層へ」で 5 層降下ロードへ突入すると bgm_floor_clear へ遷移し確実に発火する
            string floor5Load = Game2DBgm.ResolvePhaseTrack(
                false, false, GameManager.GamePhase.MapNavigation,
                loadingShowing: true, loadingFloor: 5, loadingIsDescent: true,
                endingShowing: false, endingTrack: null,
                keep: afterAsh,
                inPursuerOrFamiliar: false, enemy: null, enemyHp: 0, enemyMaxHp: 0,
                eventName: null, stormMode: false, stormPhase: 0);
            Assert.That(floor5Load, Is.EqualTo(Game2DBgm.FloorClear));
            Assert.That(Game2DBgm.ShouldForceRestartFloorClear(floor5Load, loadingShowing: true, loadingIsDescent: true, descentSerial: 4, lastPlayedDescentSerial: 3), Is.True);

            // 同一降下シリアル中の後続フレームでは再発火しない（10.2s 再生完了後も再発火しない）
            Assert.That(Game2DBgm.ShouldForceRestartFloorClear(Game2DBgm.FloorClear, loadingShowing: true,  loadingIsDescent: true,  descentSerial: 4, lastPlayedDescentSerial: 4), Is.False);
            Assert.That(Game2DBgm.ShouldForceRestartFloorClear(Game2DBgm.FloorClear, loadingShowing: false, loadingIsDescent: false, descentSerial: 4, lastPlayedDescentSerial: 3), Is.False);
            Assert.That(Game2DBgm.ShouldForceRestartFloorClear(Game2DBgm.Nav,        loadingShowing: true,  loadingIsDescent: true,  descentSerial: 5, lastPlayedDescentSerial: 4), Is.False);
            Assert.That(Game2DBgm.ShouldForceRestartFloorClear(Game2DBgm.FloorClear, loadingShowing: true,  loadingIsDescent: true,  descentSerial: 0, lastPlayedDescentSerial: 0), Is.False);

            // NavOnly 等の連続降下（直前まで FloorClear 選択中）でも新シリアルなら頭から再発火する
            Assert.That(Game2DBgm.ShouldForceRestartFloorClear(Game2DBgm.FloorClear, loadingShowing: true,  loadingIsDescent: true,  descentSerial: 5, lastPlayedDescentSerial: 4), Is.True);
        }

        // ── 7. FloorClear 自動スキップ（案 A: 4 層灰燼の王含む全層スキップ＆End3 の AshThroneMoment 維持） ──

        [Test]
        public void FloorClearAutoSkip_SkipsAllFloorsIncludingAshKing_PreservesEnd3AshThroneMoment_AndGuardsBotBatchEditMode()
        {
            var normalRun = new RunState { currentFloor = 1, lastBossId = BossIds.Layer1Goblin };
            Assert.That(Endings.AftermathOf(normalRun), Is.Null);
            Assert.That(GameManager.ShouldAutoSkipFloorClear(normalRun, botDriving: false, isBatchMode: false, isPlaying: true), Is.True);

            // 序層〜第 3 層・第 4 層灰燼の王を含む全層が自動スキップ対象
            foreach (var bossId in new[] { "", BossIds.FarmBoss, BossIds.Layer3Goblin, BossIds.Layer3Marsh, BossIds.Layer3Mirror, BossIds.Layer5Judgment, BossIds.Layer5Hidden, BossIds.Layer6Ash })
            {
                var r = new RunState { lastBossId = bossId };
                Assert.That(Endings.AftermathOf(r), Is.Null, $"AftermathOf が null であること: {bossId}");
                Assert.That(GameManager.ShouldAutoSkipFloorClear(r, false, false, true), Is.True, $"全層スキップ失敗: {bossId}");
            }

            // 4 層灰燼の王の真実ルートも案 A により FloorClear 確認窓をスキップする一方、End3（灰の玉座）冒頭の AshThroneMoment は維持される
            var ashRun = new RunState { currentFloor = 4, lastBossId = BossIds.Layer6Ash };
            Assert.That(Endings.AftermathOf(ashRun), Is.Null);
            Assert.That(GameManager.ShouldAutoSkipFloorClear(ashRun, botDriving: false, isBatchMode: false, isPlaying: true), Is.True,
                "案 A: 4 層灰燼の王撃破後も FloorClear は全層スキップする");
            Assert.That(Endings.End3.body, Does.StartWith(Endings.AshThroneMoment),
                "End3（灰の玉座）の冒頭 AshThroneMoment は改変せず保持されていること");

            // BOT / バッチ / EditMode (非再生) / null ではスキップしない (既存遷移互換)
            Assert.That(GameManager.ShouldAutoSkipFloorClear(normalRun, botDriving: true,  isBatchMode: false, isPlaying: true),  Is.False);
            Assert.That(GameManager.ShouldAutoSkipFloorClear(normalRun, botDriving: false, isBatchMode: true,  isPlaying: true),  Is.False);
            Assert.That(GameManager.ShouldAutoSkipFloorClear(normalRun, botDriving: false, isBatchMode: false, isPlaying: false), Is.False);
            Assert.That(GameManager.ShouldAutoSkipFloorClear(null,      botDriving: false, isBatchMode: false, isPlaying: true),  Is.False);
        }

        // ── 8. 降下足音 SE パラメータ＆音量・BOT/バッチ抑止 ──

        [Test]
        public void DescentStepSfx_RespectsSe01_AndMutesInBotOrBatch()
        {
            int n = Game2DLoadingScreen.DescentStepFractions.Length;
            Assert.That(n, Is.GreaterThanOrEqualTo(3));
            for (int i = 0; i < n; i++)
            {
                float frac = Game2DLoadingScreen.DescentStepFractions[i];
                Assert.That(frac, Is.GreaterThan(0f).And.LessThan(1f));
                if (i > 0) Assert.That(frac, Is.GreaterThan(Game2DLoadingScreen.DescentStepFractions[i - 1]));
            }

            Assert.That(Game2DSfx.ComputeDescentStepParams(0, n, 1f, botDriving: true,  isBatchMode: false, out _, out _), Is.False);
            Assert.That(Game2DSfx.ComputeDescentStepParams(0, n, 1f, botDriving: false, isBatchMode: true,  out _, out _), Is.False);
            Assert.That(Game2DSfx.ComputeDescentStepParams(0, n, 0f, botDriving: false, isBatchMode: false, out _, out _), Is.False);
            Assert.That(Game2DSfx.ComputeDescentStepParams(n, n, 1f, botDriving: false, isBatchMode: false, out _, out _), Is.False);

            Assert.That(Game2DSfx.ComputeDescentStepParams(0, n, 1.0f, false, false, out float vFull, out float p0), Is.True);
            Assert.That(Game2DSfx.ComputeDescentStepParams(0, n, 0.5f, false, false, out float vHalf, out _), Is.True);
            Assert.That(vHalf, Is.EqualTo(vFull * 0.5f).Within(1e-4f));
            Assert.That(p0, Is.GreaterThan(0.5f).And.LessThan(1.0f), "落ち着いた低めの足音ピッチであること");
        }

        // ── 9. ギャラリー「本」閲覧時の TitleBgm 音量ダッキング (#309) ──

        [Test]
        public void TitleBgmDuck_FadesDownDuringGalleryBooks_AndRecoversSmoothly()
        {
            Assert.That(Game2DGalleryScreen.IsReadingBooks, Is.False);

            // 通常 (1.0) → ダッキング (0.35) へフェード
            float k = 1f;
            k = UI.TitleBgm.StepDuck(k, ducking: true, duckMul: 0.35f, fadeSec: 0.5f, dt: 0.25f);
            Assert.That(k, Is.EqualTo(0.5f).Within(1e-4f));
            k = UI.TitleBgm.StepDuck(k, ducking: true, duckMul: 0.35f, fadeSec: 0.5f, dt: 0.5f);
            Assert.That(k, Is.EqualTo(0.35f).Within(1e-4f));

            // 閲覧終了で 1.0 へ復帰
            k = UI.TitleBgm.StepDuck(k, ducking: false, duckMul: 0.35f, fadeSec: 0.5f, dt: 0.25f);
            Assert.That(k, Is.EqualTo(0.85f).Within(1e-4f));
            k = UI.TitleBgm.StepDuck(k, ducking: false, duckMul: 0.35f, fadeSec: 0.5f, dt: 0.5f);
            Assert.That(k, Is.EqualTo(1.0f).Within(1e-4f));

            // 境界値: 範囲外 duckMul クランプ / dt<=0 で変化なし / fadeSec=0 で即時
            Assert.That(UI.TitleBgm.StepDuck(1f, true, -0.5f, 0f, 0.016f), Is.EqualTo(0f).Within(1e-4f));
            Assert.That(UI.TitleBgm.StepDuck(0.6f, true, 0.35f, 0.5f, 0f), Is.EqualTo(0.6f).Within(1e-4f));

            // タイトル復帰時は停止後・フェード途中いずれでも曲頭から再再生、タイトル滞在中・タイトル外では発火しない
            Assert.That(UI.TitleBgm.ShouldRestartOnTitleReturn(wasInTitle: false, nowInTitle: true,  phaseStopped: true),  Is.True);
            Assert.That(UI.TitleBgm.ShouldRestartOnTitleReturn(wasInTitle: false, nowInTitle: true,  phaseStopped: false), Is.True);
            Assert.That(UI.TitleBgm.ShouldRestartOnTitleReturn(wasInTitle: true,  nowInTitle: true,  phaseStopped: true),  Is.True);
            Assert.That(UI.TitleBgm.ShouldRestartOnTitleReturn(wasInTitle: true,  nowInTitle: true,  phaseStopped: false), Is.False);
            Assert.That(UI.TitleBgm.ShouldRestartOnTitleReturn(wasInTitle: true,  nowInTitle: false, phaseStopped: false), Is.False);
            Assert.That(UI.TitleBgm.ShouldRestartOnTitleReturn(wasInTitle: false, nowInTitle: false, phaseStopped: true),  Is.False);
        }

        // ── 10. オーディオバス・設定カーブ・ジングルダッキング・クリップ補正 ──

        [Test]
        public void AudioBalanceArchitecture_MixerGroups_PerceptualSettings_EventDuck_AndClipGains()
        {
            // AudioMixer と BGM / SFX バスが Resources から解決できること
            Assert.That(Game2DAudioBus.Mixer, Is.Not.Null, "Game2DAudioMixer が未配置");
            Assert.That(Game2DAudioBus.BgmGroup, Is.Not.Null, "BGM ミキサーグループが未定義");
            Assert.That(Game2DAudioBus.SfxGroup, Is.Not.Null, "SFX ミキサーグループが未定義");

            // 音量設定は min=0 (完全消音可) かつ聴感カーブが単調増加すること
            foreach (var key in new[] { UI.GameSettings.Key.Master, UI.GameSettings.Key.Bgm, UI.GameSettings.Key.Se })
                Assert.That(UI.GameSettings.Defs[(int)key].min, Is.EqualTo(0), $"{key} は 0 で消音できること");
            Assert.That(UI.GameSettings.Perceptual01(0),   Is.EqualTo(0f).Within(1e-5f));
            Assert.That(UI.GameSettings.Perceptual01(100), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(UI.GameSettings.Perceptual01(50),  Is.GreaterThan(0.25f).And.LessThan(0.45f));
            Assert.That(UI.GameSettings.Perceptual01(80),  Is.GreaterThan(UI.GameSettings.Perceptual01(50)));

            // ジングル再生中ダッキング: 素早く減衰し、hold 後に 1.0 へ復帰
            float k = 1f, hold = 1.0f;
            k = Game2DBgm.StepEventDuck(k, ref hold, targetMul: 0.22f, attackSec: 0.1f, releaseSec: 0.8f, dt: 0.1f);
            Assert.That(k, Is.EqualTo(0.22f).Within(1e-4f));
            Assert.That(hold, Is.EqualTo(0.9f).Within(1e-4f));
            k = Game2DBgm.StepEventDuck(k, ref hold, targetMul: 0.22f, attackSec: 0.1f, releaseSec: 0.8f, dt: 0.9f);
            Assert.That(k, Is.EqualTo(0.22f).Within(1e-4f));
            Assert.That(hold, Is.EqualTo(0f).Within(1e-4f));
            k = Game2DBgm.StepEventDuck(k, ref hold, targetMul: 0.22f, attackSec: 0.1f, releaseSec: 0.8f, dt: 0.4f);
            Assert.That(k, Is.GreaterThan(0.5f).And.LessThan(1f));
            k = Game2DBgm.StepEventDuck(k, ref hold, targetMul: 0.22f, attackSec: 0.1f, releaseSec: 0.8f, dt: 0.6f);
            Assert.That(k, Is.EqualTo(1f).Within(1e-4f));

            // クリップ補正: Phase 1 / Phase 2A コアは 1.0、未置換の Phase 2B レガシー低音量クリップはプラス補正を持つ
            Assert.That(Game2DSfx.ClipGainOf("hit_slash"),         Is.EqualTo(1f).Within(1e-4f));
            Assert.That(Game2DSfx.ClipGainOf("crit_axe"),          Is.EqualTo(1f).Within(1e-4f));
            Assert.That(Game2DSfx.ClipGainOf("sup_cannon_boom"),   Is.EqualTo(1f).Within(1e-4f));
            Assert.That(Game2DSfx.ClipGainOf("sup_cannon_launch"), Is.EqualTo(1f).Within(1e-4f));
            Assert.That(Game2DSfx.ClipGainOf("sup_ap_hit"),        Is.EqualTo(1f).Within(1e-4f));
            Assert.That(Game2DSfx.ClipGainOf("sup_fire_pillar"),   Is.EqualTo(1f).Within(1e-4f));
            Assert.That(Game2DSfx.ClipGainOf("sup_reload_click"),  Is.EqualTo(1f).Within(1e-4f));
            Assert.That(Game2DSfx.ClipGainOf("ui_hover"),          Is.GreaterThan(1f));
            Assert.That(Game2DSfx.ClipGainOf("enemy_appear"),      Is.GreaterThan(1.5f));
            Assert.That(Game2DSfx.ClipGainOf("ui_cancel"),         Is.GreaterThan(1.8f));
            Assert.That(Game2DSfx.ClipGainOf("node_hover"),        Is.GreaterThan(1.8f));
        }

        [Test]
        public void RuntimeAudioSingletons_DoNotUseHideAndDontSave_PreventingEditorZombieLeaks()
        {
            string[] files =
            {
                "Assets/Scripts/UI/Game2D/Game2DBgm.cs",
                "Assets/Scripts/UI/Game2D/Game2DSettingsApply.cs",
                "Assets/Scripts/UI/Game2D/Game2DSfx.cs",
                "Assets/Scripts/UI/Game2D/Battle/FxLayerPreload.cs",
                "Assets/Scripts/Codex/CodexRecorder.cs",
            };
            foreach (var f in files)
            {
                string src = File.ReadAllText(f);
                Assert.That(src, Does.Not.Contain("HideFlags.HideAndDontSave"),
                    $"{f} に HideFlags.HideAndDontSave が残存（エディタ Play 終了後にゾンビ残留・BGM 多重再生の原因）");
            }
        }
    }
}
#endif
