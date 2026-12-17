using System.Collections.Generic;
using CombatSystem;
using EventSystem;
using GameLoop;
using UnityEngine;

namespace UI.Game2D
{
    /// <summary>
    /// 場面の BGM を選んで鳴らす係 (#313・全 26 曲統合)。 実行時に 1 つ作る・シーンを跨いで残る。
    /// タイトルの曲は <see cref="TitleBgm"/> が鳴らし、 タイトル以外の場面をここが受け持つ。
    ///
    /// <para><b>選び方</b> (毎フレーム):
    /// <list type="bullet">
    /// <item>ロード画面 (<see cref="Game2DLoadingScreen"/>): 1 層以下・中断復帰は無音 (null) / 2 層以降への降下ロードは <see cref="FloorClear"/> (1 回・10.2 秒版)。
    /// ロード終了後に航行へ戻った際も再生中なら途中で切らず再生完了後に航行 BGM へ自動クロスフェードする (戦闘・施設・イベント等では即切替)。</item>
    /// <item>エンディング画面 (<see cref="Game2DEndingScreen"/>): END1〜2 = <see cref="End12"/> / END3 = <see cref="End3"/> / グッド = <see cref="EndGood"/> / 真END = <see cref="EndTrue"/>。</item>
    /// <item>戦闘・戦闘結果: 追跡者・使い魔 = <see cref="Pursuer"/> / 1〜2 層ボス = <see cref="Boss"/> / 3 層審判官 = <see cref="BossJudge"/> /
    /// 3 層裏シュヴァリエ = <see cref="BossChevalier"/> / 4 層灰燼の王 (HP&gt;50% = <see cref="BossAsh"/>, HP&lt;=50% = <see cref="BossAshP2"/>) /
    /// 5 層ヴェスカ 1〜3 形態 = <see cref="BossVesca"/> / 最終形態「天与」 = <see cref="BossVescaFinal"/> / 精鋭 = <see cref="Elite"/> / 通常 = <see cref="Battle"/>。</item>
    /// <item>施設・イベント: 店 = <see cref="Shop"/> / 休憩 = <see cref="Rest"/> / 〈門〉・裂け目一択 = <see cref="Gate"/> /
    /// イベント = 雰囲気別 3 種 (<see cref="EventDark"/> / <see cref="EventQuiet"/> / <see cref="EventWarm"/>、未知 ID は <see cref="EventDark"/>)。</item>
    /// <item>ジングル (OneShot): 2 層以降降下ロード (<see cref="FloorClear"/>) / 力尽きた (<see cref="GameOver"/>) / 踏破リザルト (<see cref="RunClear"/>)。4 層真実ルートの層クリア余韻画面 (<see cref="GameManager.GamePhase.FloorClear"/>) は無音で読ませ、次層降下ロードで <see cref="FloorClear"/> を再生する。</item>
    /// <item>航行: 通常 = <see cref="Nav"/> / 嵐 Phase 1〜2 = <see cref="NavStormEarly"/> / 嵐 Phase 3〜4 = <see cref="NavStormLate"/>。</item>
    /// </list>
    /// 曲は <c>Resources/Game2D/Bgm/&lt;名前&gt;.ogg</c> に置く。 無ければ何も鳴らさない。</para>
    ///
    /// <para><b>鳴らし方</b>: 2 本の AudioSource のクロスフェード (<see cref="Crossfade"/> 秒)。
    /// 音量 = <see cref="BaseVolume"/> × 設定の BGM の音量 (<see cref="GameSettings.Bgm01"/>)。
    /// メインの音量は AudioListener 側で掛かる。 BOT がランを動かしている間・バッチモードでは鳴らさない。</para>
    /// </summary>
    public class Game2DBgm : MonoBehaviour
    {
        // ── 全 26 スロット定数 (Assets/Resources/Game2D/Bgm/<slot>.ogg と 1 対 1 一致) ──
        public const string
            Nav             = "bgm_nav",
            NavStormEarly   = "bgm_nav_storm_early",
            NavStormLate    = "bgm_nav_storm_late",
            Battle          = "bgm_battle",
            Elite           = "bgm_elite",
            Pursuer         = "bgm_pursuer",
            Boss            = "bgm_boss",
            BossJudge       = "bgm_boss_judge",
            BossChevalier   = "bgm_boss_chevalier",
            BossAsh         = "bgm_boss_ash",
            BossAshP2       = "bgm_boss_ash_p2",
            BossVesca       = "bgm_boss_vesca",
            BossVescaFinal  = "bgm_boss_vesca_final",
            Shop            = "bgm_shop",
            Rest            = "bgm_rest",
            EventDark       = "bgm_event_dark",
            EventQuiet      = "bgm_event_quiet",
            EventWarm       = "bgm_event_warm",
            Gate            = "bgm_gate",
            End12           = "bgm_end_1_2",
            End3            = "bgm_end_3",
            EndGood         = "bgm_end_good",
            EndTrue         = "bgm_end_true",
            FloorClear      = "bgm_floor_clear",
            GameOver        = "bgm_gameover",
            RunClear        = "bgm_run_clear";

        /// <summary>全 26 BGM スロットの一覧（アセット整合・テスト検証の正本）。</summary>
        public static readonly string[] AllSlots =
        {
            Nav, NavStormEarly, NavStormLate,
            Battle, Elite, Pursuer,
            Boss, BossJudge, BossChevalier, BossAsh, BossAshP2, BossVesca, BossVescaFinal,
            Shop, Rest, EventDark, EventQuiet, EventWarm, Gate,
            End12, End3, EndGood, EndTrue,
            FloorClear, GameOver, RunClear,
        };

        /// <summary>曲の置き場所 (Resources の下)。</summary>
        public const string Folder = "Game2D/Bgm/";

        /// <summary>ループしない曲 (ジングル・OneShot)。</summary>
        private static readonly HashSet<string> OneShot = new HashSet<string> { FloorClear, GameOver, RunClear };

        /// <summary>指定スロットが OneShot (非ループ) か。</summary>
        public static bool IsOneShot(string track) => !string.IsNullOrEmpty(track) && OneShot.Contains(track);

        /// <summary>指定スロットが航行系 BGM か（降下ジングル再生中は途中で切らない対象）。</summary>
        public static bool IsNavTrack(string track)
            => track == Nav || track == NavStormEarly || track == NavStormLate;

        /// <summary>
        /// イベント名（<see cref="EventDefinition.name"/>）→ 雰囲気別イベント BGM 3 種。
        /// <c>event_list.txt</c>（68 件）および <c>event_list_observatory.txt</c>（3 件）の全 71 イベントを漏れなく分類。
        /// 未知・未定義のイベント名は <see cref="EventDark"/> へフォールバックする。
        /// </summary>
        private static readonly Dictionary<string, string> EventTracks = new Dictionary<string, string>
        {
            // ── EventDark (bgm_event_dark: 不穏・危険・陰鬱・襲撃・狂気・代償) ──
            { "ボロボロの盗賊",       EventDark },
            { "黒い気配",             EventDark },
            { "窮地の冒険者",         EventDark },
            { "連鎖する恐慌",         EventDark },
            { "大波",                 EventDark },
            { "預言者の石板",         EventDark },
            { "啓示",                 EventDark },
            { "災厄の予兆",           EventDark },
            { "亡霊との決闘",         EventDark },
            { "崩落した橋",           EventDark },
            { "陥没",                 EventDark },
            { "毒の霧",               EventDark },
            { "理不尽な落石",         EventDark },
            { "呪われた泉",           EventDark },
            { "裏切り者の墓",         EventDark },
            { "腐敗した旅団",         EventDark },
            { "二人の盗賊の死体",     EventDark },
            { "毒見の依頼",           EventDark },
            { "奴隷商人の檻",         EventDark },
            { "死人の宴",             EventDark },
            { "凍てついた商人",       EventDark },
            { "獣道の分かれ目",       EventDark },
            { "古い坑道",             EventDark },
            { "血に酔う者",           EventDark },
            { "切り伏せる男",         EventDark },
            { "再会の咆哮",           EventDark },
            { "最後の咆哮",           EventDark },
            { "間違いのない地図",     EventDark },

            // ── EventQuiet (bgm_event_quiet: 無常・静謐・哀愁・廃墟・追憶・観測所) ──
            { "放棄された補給基地",         EventQuiet },
            { "釣りをする老人",             EventQuiet },
            { "異国の旅人",                 EventQuiet },
            { "帰郷",                       EventQuiet },
            { "監視塔",                     EventQuiet },
            { "ちいさな灯火",               EventQuiet },
            { "埋もれた墓標",               EventQuiet },
            { "朽ちた英雄像",               EventQuiet },
            { "風化した日記",               EventQuiet },
            { "水底の鐘",                   EventQuiet },
            { "迷子の子供",                 EventQuiet },
            { "灯台の光",                   EventQuiet },
            { "歌う盲目の少女",             EventQuiet },
            { "巡礼者の石碑",               EventQuiet },
            { "賢者の問い",                 EventQuiet },
            { "天の川の夜",                 EventQuiet },
            { "凍結した時計塔",             EventQuiet },
            { "崩れた見張り台",             EventQuiet },
            { "焚き火の跡",                 EventQuiet },
            { "測量士の小屋",               EventQuiet },
            { "風鎮めの社",                 EventQuiet },
            { "置き去りの荷車",             EventQuiet },
            { "灰に埋もれた基地",           EventQuiet },
            { "灰に埋もれた基地・再訪",     EventQuiet },
            { "国破れて山河あり",           EventQuiet },
            { "兵どもが夢の跡",             EventQuiet },
            { "先客",                       EventQuiet },
            { "さびれた観測所",             EventQuiet },
            { "さびれた観測所・再訪",       EventQuiet },
            { "さびれた観測所・再訪・写し", EventQuiet },

            // ── EventWarm (bgm_event_warm: 温もり・希望・幸運・人情・交易・回復) ──
            { "吉兆",             EventWarm },
            { "老婆の商店",       EventWarm },
            { "埋蔵金の手がかり", EventWarm },
            { "迷い込んだ商隊",   EventWarm },
            { "落ちていた財布",   EventWarm },
            { "幸運の硬貨",       EventWarm },
            { "天啓の流星",       EventWarm },
            { "幸運な落とし物",   EventWarm },
            { "苗木",             EventWarm },
            { "復興の旗",         EventWarm },
            { "熱泉",             EventWarm },
            { "流れの鍛冶",       EventWarm },
            { "迷い犬",           EventWarm },
        };

        /// <summary>曲の音量 (設定の BGM の音量を掛ける前・TitleBgm の既定と同じ。戦闘 -16 LUFS → 実効 -24.9 LUFS / 探索 -18 LUFS → 実効 -26.9 LUFS)。</summary>
        public const float BaseVolume = 0.36f;
        /// <summary>曲を替える時のクロスフェードの秒。</summary>
        public const float Crossfade = 0.8f;

        private static Game2DBgm _instance;
        private static bool _shuttingDown;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { _shuttingDown = false; _instance = null; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (_shuttingDown || _instance != null || Application.isBatchMode) return;
            foreach (var old in Resources.FindObjectsOfTypeAll<Game2DBgm>())
            {
                if (old == null || old.gameObject == null) continue;
                old.StopAllSources();
                Destroy(old.gameObject);
            }
            var go = new GameObject("Game2DBgm") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<Game2DBgm>();
        }

        private void StopAllSources()
        {
            if (_a != null) _a.Stop();
            if (_b != null) _b.Stop();
        }

        private void OnDisable() { StopAllSources(); }
        private void OnApplicationQuit() { _shuttingDown = true; StopAllSources(); Destroy(gameObject); }
        private void OnDestroy() { StopAllSources(); if (_instance == this) _instance = null; }

        /// <summary>いま鳴らそうとしている曲の名前 (確認用・null = 何も選んでいない)。 曲が Resources に無ければ選んでいても鳴らない。</summary>
        public static string Current => _instance != null ? _instance._want : null;

        private AudioSource _a, _b;      // _a = 今の曲 / _b = 入れ替わりの曲
        private string _want, _playing;
        private float _xf = 1f;          // クロスフェードの進み (1 = 済み)
        private float _xfDur = Crossfade;
        private bool _wasBossIntroHold;
        private int _lastDescentSerial;
        private readonly Dictionary<string, AudioClip> _clips = new Dictionary<string, AudioClip>();
        private UI.Game2D.Battle.Game2DBattleSim _battleSim;

        // ── ジングル再生中 (victory / defeat) の一時ダッキング ──
        private float _duckK = 1f;
        private float _duckTarget = 1f;
        private float _duckHold;
        private float _duckAttack = 0.08f;
        private float _duckRelease = 0.85f;

        /// <summary>ジングル再生中など、一時的に BGM 音量を <paramref name="targetMul"/> 倍へ下げ <paramref name="holdSec"/> 秒保持したのち滑らかに復帰させる。</summary>
        public static void Duck(float targetMul, float holdSec, float attackSec = 0.08f, float releaseSec = 0.85f)
        {
            if (_instance == null) return;
            float tgt = Mathf.Clamp01(targetMul);
            if (_instance._duckHold <= 0f || tgt < _instance._duckTarget) _instance._duckTarget = tgt;
            _instance._duckHold = Mathf.Max(_instance._duckHold, Mathf.Max(0f, holdSec));
            _instance._duckAttack = Mathf.Max(0.01f, attackSec);
            _instance._duckRelease = Mathf.Max(0.05f, releaseSec);
        }

        /// <summary>一時ダッキング係数を 1 ステップ進める（EditMode テスト検証用の純粋関数）。</summary>
        public static float StepEventDuck(float current, ref float holdSec, float targetMul, float attackSec, float releaseSec, float dt)
        {
            float d = Mathf.Max(0f, dt);
            if (holdSec > 0f)
            {
                holdSec = Mathf.Max(0f, holdSec - d);
                float rate = attackSec > 0.001f ? 1f / attackSec : 1000f;
                return Mathf.MoveTowards(current, Mathf.Clamp01(targetMul), rate * d);
            }
            float rel = releaseSec > 0.001f ? 1f / releaseSec : 1000f;
            return Mathf.MoveTowards(current, 1f, rel * d);
        }

        private void Awake()
        {
            if (_instance != null && _instance != this) { Destroy(gameObject); return; }
            _instance = this;
            _a = gameObject.AddComponent<AudioSource>(); _b = gameObject.AddComponent<AudioSource>();
            var grp = Game2DAudioBus.BgmGroup;
            foreach (var s in new[] { _a, _b })
            {
                s.playOnAwake = false; s.spatialBlend = 0f; s.loop = true; s.volume = 0f;
                if (grp != null) s.outputAudioMixerGroup = grp;
            }
        }

        private AudioClip Clip(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (!_clips.TryGetValue(name, out var c)) { c = Resources.Load<AudioClip>(Folder + name); _clips[name] = c; }
            return c;
        }

        // ── 純粋ルーティング関数群 (ランタイム・EditMode テスト共通) ──

        /// <summary>航行フェーズの曲を選ぶ (通常 = bgm_nav / 嵐 Phase 1〜2 = bgm_nav_storm_early / Phase 3〜4 = bgm_nav_storm_late)。</summary>
        public static string NavTrackFor(bool stormMode, int stormPhase)
        {
            if (!stormMode || stormPhase <= 0) return Nav;
            return stormPhase >= 3 ? NavStormLate : NavStormEarly;
        }

        /// <summary>ロード画面の曲を選ぶ (1 層以下・中断セーブ復帰は無音 null / 2 層以降への降下ロードは bgm_floor_clear)。</summary>
        public static string LoadingTrackFor(int currentFloor, bool isDescentLoad)
            => isDescentLoad && currentFloor >= 2 ? FloorClear : null;

        /// <summary>イベント名に対する明示分類を引く（テスト網羅検査用）。未登録なら false。</summary>
        public static bool TryGetExplicitEventTrack(string eventName, out string track)
        {
            if (!string.IsNullOrEmpty(eventName) && EventTracks.TryGetValue(eventName, out track))
                return true;
            track = null;
            return false;
        }

        /// <summary>イベント名からイベント BGM を返す。未登録・null は <see cref="EventDark"/> へフォールバック。</summary>
        public static string EventTrackForName(string eventName)
            => TryGetExplicitEventTrack(eventName, out var track) ? track : EventDark;

        /// <summary>イベント定義からイベント BGM を返す。null・未登録は <see cref="EventDark"/>。</summary>
        public static string EventTrackFor(EventDefinition ev)
            => EventTrackForName(ev?.name);

        /// <summary>
        /// 戦闘・戦闘結果フェーズの曲を選ぶ。
        /// 灰燼の王は戦闘中かつ HP &gt; 0 かつ HP &lt;= 50% で <see cref="BossAshP2"/> へ切り替え、
        /// 撃破瞬間 (HP &lt;= 0) や <see cref="GameManager.GamePhase.BattleResult"/> では P1→P2 誤爆・P2→P1 巻き戻しを防ぐ。
        /// ヴェスカは <see cref="BossIds.VescaStageOf"/> で 1〜3 形態 (<see cref="BossVesca"/>) と 最終形態「天与」(<see cref="BossVescaFinal"/>) を判定する。
        /// </summary>
        public static string ResolveBattleTrack(
            bool inPursuerOrFamiliar,
            EnemyData enemy,
            int enemyHp,
            int enemyMaxHp,
            bool isBattleResult,
            string keep)
        {
            if (inPursuerOrFamiliar) return Pursuer;
            if (enemy == null) return Battle;

            string id = enemy.id;
            if (id == BossIds.Layer6Ash)
            {
                if (isBattleResult || enemyHp <= 0)
                {
                    if (keep == BossAsh || keep == BossAshP2) return keep;
                    return enemyHp > 0 && enemyMaxHp > 0 && (long)enemyHp * 2L <= enemyMaxHp ? BossAshP2 : BossAsh;
                }
                return enemyMaxHp > 0 && (long)enemyHp * 2L <= enemyMaxHp ? BossAshP2 : BossAsh;
            }

            int vescaStage = BossIds.VescaStageOf(id);
            if (vescaStage > 0)
                return vescaStage >= 4 ? BossVescaFinal : BossVesca;

            if (id == BossIds.Layer5Judgment) return BossJudge;
            if (id == BossIds.Layer5Hidden)   return BossChevalier;
            if (BossIds.IsBoss(id))           return Boss;
            return enemy.elite ? Elite : Battle;
        }

        /// <summary>
        /// 降下ジングル (<see cref="FloorClear"/>) の再生完了待ちルール:
        /// 2 層以降降下ロードで再生開始した <see cref="FloorClear"/> がまだ再生中の間は、
        /// 航行系 BGM (<see cref="Nav"/> / <see cref="NavStormEarly"/> / <see cref="NavStormLate"/>) へ切り替えず最後まで流し、
        /// 再生終了後に自動で航行 BGM へクロスフェードする。戦闘・施設・イベント・ゲームオーバー・無音等へは即座に切り替える。
        /// </summary>
        public static string ApplyFloorClearHold(string desiredTrack, string currentPlayingTrack, bool isFloorClearPlaying)
        {
            if (currentPlayingTrack == FloorClear && isFloorClearPlaying && IsNavTrack(desiredTrack))
                return FloorClear;
            return desiredTrack;
        }

        /// <summary>
        /// 新しい 2 層以降降下ロード（<see cref="Game2DLoadingScreen.DescentSerial"/> が前回発火時より進んだ）へ突入したか。
        /// 連続降下（NavOnly 等）で直前まで <see cref="FloorClear"/> が選択されていた場合でも、新降下ロードの頭で確実に再発火させる。
        /// 同一シリアルのロード滞在中・再生完了後・航行中は false（再発火しない）。
        /// </summary>
        public static bool ShouldForceRestartFloorClear(
            string resolvedTrack, bool loadingShowing, bool loadingIsDescent,
            int descentSerial, int lastPlayedDescentSerial)
        {
            return resolvedTrack == FloorClear
                && loadingShowing
                && loadingIsDescent
                && descentSerial > 0
                && descentSerial != lastPlayedDescentSerial;
        }

        /// <summary>フェーズ・画面状態から鳴らすべき BGM を決定する純粋関数（<see cref="Want"/> の本体・テスト検証用）。</summary>
        public static string ResolvePhaseTrack(
            bool botDriving,
            bool isBatchMode,
            GameManager.GamePhase phase,
            bool loadingShowing,
            int loadingFloor,
            bool loadingIsDescent,
            bool endingShowing,
            string endingTrack,
            string keep,
            bool inPursuerOrFamiliar,
            EnemyData enemy,
            int enemyHp,
            int enemyMaxHp,
            string eventName,
            bool stormMode,
            int stormPhase)
        {
            if (botDriving || isBatchMode) return null;
            if (phase == GameManager.GamePhase.Title) return null;      // タイトルは TitleBgm
            if (loadingShowing) return LoadingTrackFor(loadingFloor, loadingIsDescent);
            if (endingShowing) return endingTrack;
            switch (phase)
            {
                case GameManager.GamePhase.Combat:
                    return ResolveBattleTrack(inPursuerOrFamiliar, enemy, enemyHp, enemyMaxHp, isBattleResult: false, keep);
                case GameManager.GamePhase.BattleResult:
                    return ResolveBattleTrack(inPursuerOrFamiliar, enemy, enemyHp, enemyMaxHp, isBattleResult: true, keep);
                case GameManager.GamePhase.Reward:         return keep;
                case GameManager.GamePhase.ShopVisit:      return Shop;
                case GameManager.GamePhase.RestStop:       return Rest;
                case GameManager.GamePhase.EventEncounter: return EventTrackForName(eventName);
                case GameManager.GamePhase.GateRitual:
                case GameManager.GamePhase.RiftChoice:     return Gate;
                case GameManager.GamePhase.FloorClear:     return null; // 4層 AshThroneMoment は静寂で読ませ、次層(5層)降下ロード開始で bgm_floor_clear を鳴らす
                case GameManager.GamePhase.GameOver:       return GameOver;
                case GameManager.GamePhase.RunClear:       return RunClear;
                default:
                    return NavTrackFor(stormMode, stormPhase);
            }
        }

        private void ReadBattleState(GameManager gm, bool isBattleResult, out EnemyData enemy, out int hp, out int maxHp)
        {
            if (UI.Game2D.Battle.Game2DBattleSim.Active)
            {
                if (_battleSim == null) _battleSim = FindObjectOfType<UI.Game2D.Battle.Game2DBattleSim>();
                if (_battleSim != null)
                {
                    enemy = _battleSim.DisplayedEnemy;
                    hp = _battleSim.DisplayedEnemyHp;
                    maxHp = _battleSim.DisplayedEnemyMaxHp;
                    return;
                }
            }
            var cm = CombatManager.Existing;
            if (cm != null && cm.CurrentEnemy != null && (cm.IsCombatActive || isBattleResult))
            {
                enemy = cm.CurrentEnemy;
                hp = cm.EnemyHP;
                maxHp = cm.EnemyMaxHP;
                return;
            }
            enemy = gm != null ? gm.CurrentEnemy : null;
            hp = enemy != null ? enemy.maxHP : 0;
            maxHp = enemy != null ? enemy.maxHP : 0;
        }

        /// <summary>今の場面で鳴らす曲の名前。 null = 何も鳴らさない (タイトル・1 層ロード・BOT)。 <paramref name="keep"/> = 前の曲のまま。</summary>
        private string Want(string keep)
        {
            if (GameHooks.BotDriving || Application.isBatchMode) return null;
            var gm = GameManager.Instance;
            if (gm == null) return null;

            var ph = gm.CurrentPhase;
            EnemyData enemy = null;
            int enemyHp = 0, enemyMaxHp = 0;
            bool inPursuer = false;
            if (ph == GameManager.GamePhase.Combat || ph == GameManager.GamePhase.BattleResult)
            {
                inPursuer = gm.InPursuerCombat || gm.InFamiliarCombat;
                ReadBattleState(gm, ph == GameManager.GamePhase.BattleResult, out enemy, out enemyHp, out enemyMaxHp);
            }

            string evName = ph == GameManager.GamePhase.EventEncounter && EventEncounter.Instance != null
                ? EventEncounter.Instance.Current?.name
                : null;
            var sim = gm.FreeMap;
            bool stormMode = sim != null && sim.StormMode;
            int stormPhase = sim != null ? sim.StormPhase : 0;

            return ResolvePhaseTrack(
                GameHooks.BotDriving,
                Application.isBatchMode,
                ph,
                Game2DLoadingScreen.Showing,
                Game2DLoadingScreen.ActiveFloor,
                Game2DLoadingScreen.IsDescentLoad,
                Game2DEndingScreen.Showing,
                Game2DEndingScreen.Track,
                keep,
                inPursuer,
                enemy,
                enemyHp,
                enemyMaxHp,
                evName,
                stormMode,
                stormPhase);
        }

        private bool IsTrackActivelyPlaying(string track)
        {
            if (_playing != track) return false;
            if (_xf < 1f) return _b != null && _b.clip != null && _b.isPlaying;
            return _a != null && _a.clip != null && _a.isPlaying;
        }

        private float Vol => BaseVolume * GameSettings.Bgm01 * _duckK;

        private static bool ShouldHoldBgmForBossIntro()
        {
            if (GameHooks.BotDriving || Application.isBatchMode) return false;
            if (UI.Game2D.Battle.Game2DBattleFx.BossIntroHoldBgm) return true;
            var gm = GameManager.Instance;
            if (gm != null && gm.CurrentPhase == GameManager.GamePhase.Combat && !UI.Game2D.Battle.Game2DBattleSim.Active)
            {
                var cm = CombatManager.Existing;
                string id = cm != null && cm.CurrentEnemy != null ? cm.CurrentEnemy.id : gm.CurrentEnemy?.id;
                return UI.Game2D.Battle.Game2DBattleFx.IsBossTitleTarget(id);
            }
            return false;
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            _duckK = StepEventDuck(_duckK, ref _duckHold, _duckTarget, _duckAttack, _duckRelease, dt);

            string raw = Want(_want);
            bool bossHold = ShouldHoldBgmForBossIntro();
            if (bossHold)
            {
                if (!string.IsNullOrEmpty(raw)) Clip(raw); // 静寂中にボス曲を事前ロードして解除時の頭切れ・遅延を防ぐ
                raw = null;
                _wasBossIntroHold = true;
            }
            string w = ApplyFloorClearHold(raw, _playing, IsTrackActivelyPlaying(FloorClear));
            int descentSerial = Game2DLoadingScreen.DescentSerial;
            bool forceRestart = ShouldForceRestartFloorClear(
                w, Game2DLoadingScreen.Showing, Game2DLoadingScreen.IsDescentLoad,
                descentSerial, _lastDescentSerial);
            if (w != _want || forceRestart)
            {
                _want = w;
                if (forceRestart) _lastDescentSerial = descentSerial;
                if (w == null && bossHold) _xfDur = 0.22f;
                else if (w != null && _wasBossIntroHold) { _xfDur = 0.08f; _wasBossIntroHold = false; }
                else { _xfDur = Crossfade; if (w != null) _wasBossIntroHold = false; }
                Switch(w, forceRestart);
            }
            if (_xf < 1f)
            {
                _xf = Mathf.Min(1f, _xf + dt / Mathf.Max(0.01f, _xfDur));
                _a.volume = Vol * (1f - _xf); _b.volume = _b.clip != null ? Vol * _xf : 0f;
                if (_xf >= 1f) { _a.Stop(); _a.clip = null; var t = _a; _a = _b; _b = t; }
            }
            else if (_a.isPlaying) _a.volume = Vol;      // 設定の BGM の音量を変えた時にすぐ効く
        }

        /// <summary>曲を替える (クロスフェード)。 同じ曲なら何もしない (<paramref name="forceRestart"/> = true 時は新降下ロード用に頭から再発火)。 曲が無ければ今の曲を消していく。</summary>
        private void Switch(string name, bool forceRestart = false)
        {
            var c = Clip(name);
            string now = c != null ? name : null;
            if (!forceRestart && now == _playing) return;
            _playing = now;
            if (_xf < 1f) { _a.Stop(); var t = _a; _a = _b; _b = t; }      // 替えている途中なら、 入ってきていた方を今の曲にする
            _b.Stop(); _b.clip = c; _b.loop = c != null && !OneShot.Contains(name); _b.volume = 0f;
            if (c != null) _b.Play();
            _xf = 0f;
        }
    }
}
