using System;
using System.Collections.Generic;
using UnityEngine;
using Codex;
using CombatSystem;
using EventSystem;
using ItemSystem;
using ItemSystem.PassiveSkills;
using ItemSystem.Shop;
using MapSystem;

namespace GameLoop
{
    /// <summary>
    /// ゲームのメインループを制御するシングルトン。
    /// マップベース進行: 3レーン×10行のマップを探索し、タイルイベントを処理する。
    /// ビジュアル/UIは別コンポーネントがイベントを購読して実装する想定。
    /// </summary>
    public partial class GameManager : MonoBehaviour
    {
        // === シングルトン ===
        private static GameManager _instance;
        private static bool _shuttingDown;

        /// <summary>ゲーム進行の単一窓口。 アプリ終了中は null を返す。
        ///
        /// **getter に FindObjectOfType の復帰口がある理由 (2026-08-05):**
        /// 再生中にスクリプトが再コンパイルされるとドメインリロードで static だけが初期化され、
        /// シーン上の GameObject は生き残る。 すると <see cref="Awake"/> は二度と走らないので
        /// Instance だけが永久に null のままになり、 AutoRunner のラン走行が進行不能に陥って
        /// バッチが無限に空回りした (同日 2 度発生・いずれも 1 ランも完了せず)。
        /// CLAUDE.md のシングルトン規約 (_shuttingDown + RuntimeInitializeOnLoadMethod) に従う。</summary>
        public static GameManager Instance
        {
            get
            {
                if (_shuttingDown) return null;
                if (_instance == null) _instance = FindObjectOfType<GameManager>();
                return _instance;
            }
            private set { _instance = value; }
        }

        /// <summary>現在存在する GameManager インスタンス（未生成時に FindObjectOfType を走らせない・EditMode テスト/高頻度参照用）。</summary>
        public static GameManager Existing => _shuttingDown ? null : _instance;

        /// <summary>ドメインリロード無効設定でも static を必ず初期状態へ戻す。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _instance = null;
            _shuttingDown = false;
            CombatInputByScreen = false;
            ScreenUsedSpaceFrame = -1;
            InputBlockedByScreen = false;
            EventKeysByScreen = false;
            BattleResultHeldByScreen = false;
            NavOnly = false;
        }

        /// <summary>2026-06-28: 次ラン開始時に適用する職業。 UI / BOT が StartNewRun 前に書き込む。 デフォルト = 剣士。</summary>
        public static ClassType SelectedClass = ClassType.Swordsman;

        /// <summary>true の間、 5層裏ボス(シュヴァリエ)への置換を行わない。 **計測専用の一時遮断** で、
        /// 製品挙動を変えるものではない (既定 false)。 裏ボスはレイピア所持という
        /// BOT のアイテム運に依存して 5層の難度を二分するため、 バランス基準値の測定では
        /// 分散源=ノイズになる。 AutoRunner の基準値測定だけが true にする (2026-08-05)。</summary>
        public static bool SuppressLayer5HiddenBoss = false;

        /// <summary>**計測専用**: 5層撃破時に〈無銘の剣舞譜〉を強制付与する (既定 false・製品挙動は不変)。
        /// 「剣の舞 4 枚が完成すれば高難易度の 7 層を通せるのか」を切り分けるための実験用フラグ。
        /// 通常は 4 枚集約でしか入手できず、高難易度ほど揃う前に死ぬため自然発生を待って測れない。</summary>
        public static bool GrantBladeDanceOnFloor5Clear = false;

        /// <summary>**計測専用**: イベントマスを素通りにする (既定 false・製品挙動は不変・2026-11-05)。
        /// 確信の連鎖 (石板 → 啓示のエリート → 災厄の予兆の HP 半減) が層 1 で毎ラン起き、 層 1 の死亡を押し上げていた。
        /// 設計は変えずに、 バランス測定からイベントの影響を外すための退避口。
        /// 最終層へ進む資格は失わせない: 開始時に〈根拠のない確信〉を無償で渡し、 6 層 (4 層目) に入ったら〈真理〉を立てる。</summary>
        public static bool SuppressEvents = false;
        /// <summary>計測専用: 確信の連鎖 (預言者の石板 / 啓示 / 災厄の予兆) だけ抽選から外す (2026-11-06)。 確信の資格は SuppressEvents と同じく無償で与える。 他のイベントは動く。</summary>
        public static bool SuppressConvictionChain = false;

        // === ゲーム状態 ===
        public enum GamePhase
        {
            Title,
            RunStart,
            FloorIntro,       // 前哨基地処理、マップ表示
            MapNavigation,    // 移動先選択
            Combat,           // 戦闘中
            BattleResult,     // 戦闘結果
            Reward,           // 報酬獲得
            RestStop,         // 休憩（回復 or 強化）
            ShopVisit,        // ショップ
            EventEncounter,   // イベント発生
            TreasureOpen,     // 秘宝
            ExchangeTile,     // 交換マス（パッシブ1つ→上位Tierパッシブ）
            TrapTriggered,    // 罠発動
            GateRitual,       // 7層終端〈門〉での3つの代償 (旧 SinRitual)
            FloorClear,       // ボス撃破→次フロア
            RunClear,         // ラン完了
            GameOver,         // 敗北
            /// <summary>ヴェスカ撃破後の一択待ち。 **エンディング分岐はここだけ** (2026-08-17)。
            /// <see cref="ChooseRiftFate"/> を呼ぶまで進まない。 末尾に足すこと ── 既存値の番号を動かさない。</summary>
            RiftChoice,
        }

        // === 公開プロパティ ===
        public GamePhase CurrentPhase { get; private set; } = GamePhase.Title;
        public RunState Run { get; private set; }
        public EnemyData CurrentEnemy { get; private set; }
        public CombatResult? LastCombatResult { get; private set; }

        /// <summary>激戦の2戦目かどうか</summary>
        public bool IsEliteSecondFight { get; private set; }

        /// <summary>現在フロアのバフ/デバフ</summary>
        public FloorModifier ActiveModifier { get; private set; }

        /// <summary>直近の MapNavigation 突入が中断セーブからの再開か（降下ロード演出・足音・ジングルを抑止するため）。</summary>
        public bool LastEntryWasResume { get; private set; }

        // === イベント ===
        public event Action<GamePhase> OnPhaseChanged;
        public event Action<RunState> OnRunStarted;
        public event Action<EnemyData> OnEnemyEncountered;
        /// <summary>ヴェスカ連戦のチェーン swap で次フォームへ切り替わったことを通知する。
        /// 戦闘自体は継続中だが、計測上は新エネミーとの戦闘扱いにしたい AutoRunner 等が拾う。</summary>
        public void RaiseEnemyEncountered(EnemyData e) => OnEnemyEncountered?.Invoke(e);
        public event Action<CombatResult> OnBattleEnded;
        public event Action<int> OnRewardGranted;
        public event Action<int> OnFloorAdvanced;
        /// <summary>5 層ボスを〈決意〉付きで倒し、 6 層へ降りる直前に 1 回だけ鳴る (2026-10-28)。
        /// 大穴の時空のずれが「記録が残らない」域に入る節目として、 GUI 1 枚を出す想定のフック。
        /// 発火の直後に FloorClear へ進む (待たない)。 UI 側で止めたいときは FloorClear の確定 (ConfirmFloorClear) を遅らせる。</summary>
        public event Action<RunState> OnDeepDescent;
        public event Action<RunState> OnRunCleared;
        public event Action<RunState> OnGameOver;
        public event Action<int> OnStarvationDamage;
        public event Action<TileType> OnTileActivated;
        public event Action<FloorModifier> OnFloorModifierApplied;

        // === 設定 ===
        [Header("ゲーム設定")]
        /// <summary>プレイヤーの基礎最大HP。 **SerializeField をやめてコード定数にした (2026-08-03)。**
        ///   経緯: 以前は `[SerializeField] int startingHP` で、 実効値はシーン側の 30 だった。
        ///   2026-07-28 に「30→50」としたつもりの変更は RunState.Initialize の**既定引数だけ**を
        ///   書き換えており、 StartNewRun がフィールドを渡す以上一度も効いていなかった。
        ///   さらにシーンの値を直接書き換えても、 エディタがメモリ上の旧値を保持していて反映されない。
        ///   正本ポリシー(実コードが唯一の正本)どおり、 ここを唯一の定義点にする。
        ///
        /// 経緯: 通常戦を 1T → 3〜4T にして敵がターンを得るようになり、 1 ランの総被ダメが
        /// 約 3 倍 (~101) に増えたため 30 → 100 とした。 その後 2026-08-04 の消費アイテム再編で
        /// 回復/シールドが常にショップに並ぶようになり、 **耐久の一部を消費アイテム側へ移した**ので
        /// 75 へ引き下げている ── 「回復を買うか強化を買うか」がショップの選択として立つようにするため。
        /// <para>2026-11-20: 75 → 85 (整備パネル刷新・system-overhaul-spec §1-2 A の「開始の最大 HP +10」。 設計書は今の値を 30 と書いていたが、 コードは 75 だったので差の分だけ動かした)。</para></summary>
        public const int BaseStartingHP = 85;

        [Header("デバッグ")]
        [SerializeField] private bool autoStartRun = false;
        [SerializeField] private bool logPhaseChanges = true;

        // === GateRitual 状態 (門の 3 工程それぞれが既に決まったか) ===
        private bool gateBloodResolved;
        private bool gateRelicResolved;
        private bool gateTransferResolved;

        // === EventEncounter: 選択肢確定後・フレーバー表示中フラグ ===
        private bool eventChoiceResolved;
        /// <summary>イベントの選択肢を選び終え、 結果の文を読んでいるところか (画面が「次へ」を出すのに読む)。</summary>
        public bool EventChoiceResolved => eventChoiceResolved;
        // 戦闘トリガで保留している場合、戦闘終了後に MapNavigation へ戻すフラグ
        private bool returnToMapAfterEventCombat;

        // === 戦闘後ドロップの 3 択 (2026-11-22・旧 2 択) ===
        // 各ドロップにつき、同カテゴリ・同レア度の候補 (最大 3)。プレイヤー/Botが1つ選ぶ (秘宝なら見送り換金も)。
        private readonly System.Collections.Generic.List<System.Collections.Generic.List<string>> pendingRewardChoices
            = new System.Collections.Generic.List<System.Collections.Generic.List<string>>();
        private int rewardChoiceIndex;

        // === メタデバフ Lv5: 偽の商人戦の進行中フラグ ===
        private bool inFalseMerchantCombat;

        void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _shuttingDown = false;
            _instance = this;
            DontDestroyOnLoad(gameObject);
            // 中断セーブ (issue #84): 閉じる直前 (各シングルトンがまだ生きている間) に、 セーブできる時点なら書く。
            //   OnApplicationQuit では遅い ── 他のシングルトンが先に「終了中」へ入り Instance が null を返す。
            //   エディタの再生停止では呼ばれない (開発中に止めるたびにセーブが残らないように)。
            Application.wantsToQuit -= OnWantsToQuit;
            Application.wantsToQuit += OnWantsToQuit;
        }

        private bool OnWantsToQuit()
        {
            try { AutoSuspendOnQuit(); }
            catch (Exception e) { Debug.LogError($"[RunSave] 終了時の中断セーブで例外: {e}"); }
            return true;   // 終了は止めない
        }

        void OnApplicationQuit() => _shuttingDown = true;

        void Start()
        {
            // CombatManager のイベント購読。 **-= してから += する** (2026-11-05)。
            //   StartNewRun も同じ購読を張るので、 Start より先にランが始まる起動順 (並列ワーカー: 起動直後に
            //   ブートストラップが最初のランを始める) だと += が 2 回になり、 戦闘終了処理 (素材・物資・戦闘数・
            //   終了イベント) が 1 戦に 2 回走っていた。 エディタでは Start が先に済むので起きなかった。
            RebindCombatEnd();

            if (autoStartRun)
                StartNewRun();
        }

        private void RebindCombatEnd()
        {
            var cm = CombatManager.Instance;
            if (cm == null) return;
            cm.OnCombatEnd -= HandleCombatEnd;
            cm.OnCombatEnd += HandleCombatEnd;
        }

        void OnDestroy()
        {
            if (CombatManager.Instance != null)
                CombatManager.Instance.OnCombatEnd -= HandleCombatEnd;
            // 自分が現役なら静的参照も畳む。 破棄済み参照を残すと Unity の擬似 null 経由で
            // 「非 null だが使えない Instance」になり、 原因の分かりにくい停止を生む。
            if (_instance == this) { _instance = null; Application.wantsToQuit -= OnWantsToQuit; }
        }

        // ============================================================
        //  公開API — UI/外部から呼ばれる操作
        // ============================================================

        /// <summary>新しいランを開始</summary>
        public void StartNewRun() => StartNewRun(null);

        /// <summary>新しいランを開始。 <paramref name="spec"/> = ラン指定 (<see cref="RunSpec"/>・初期の持ち物・山札・シード・地図などを上書き)。 null なら本編 (今までと同じ)。</summary>
        public void StartNewRun(RunSpec spec)
        {
            // **戦闘終了イベントの購読をここで確実にする。**
            //   購読は Start() で 1 回だけ張っていたが、 それだと
            //   「GameManager の Start より後に CombatManager の実体が入れ替わる」順序で
            //   購読が宙に浮く。 実際 旧 Ultra の episode worker (2026-11-13 削除) で発生し、 戦闘は 13T 走って
            //   勝っているのに**誰も聞いていない**のでフェーズが Combat のまま止まった。
            //   ラン開始ごとに張り直せば、 起動順に依存しなくなる。
            //   `-=` を先に呼ぶので二重購読にはならない (未購読への -= は無害)。
            RebindCombatEnd();

            RunSpec.Begin(spec);     // 前の指定を外し、 指定のシードがあれば乱数をそのシードで始める (挑戦カード・整備盤を読む前)
            Run = new RunState();
            // ラン開始時の整備盤スナップショットを固定（Initialize 内の種火・開口枠も含め全ラン中この構成を参照する）
            Run.metaBoardSnapshot = RunSpec.NoMeta
                ? MetaProgression.MetaBoardSnapshot.Empty()
                : MetaProgression.MetaBoardSnapshot.Capture(MetaProgression.MetaProgressManager.Instance?.State);
            Run.Initialize(BaseStartingHP);
            BeginChallengeCards();   // 挑戦カードのランか (効果を読む前に決める)
            // 〈長引く負傷〉の閾値基準。 **ここで焼き付けて以降変えない** (§15-2 v4.0)
            Run.baseMaxHPAtRunStart = Run.playerMaxHP;

            // 2026-06-28: 職業セット + スターター消耗品 1 個配布
            Run.playerClass = SelectedClass;
            if (spec == null || !spec.noStarterItems)
            {
                string starterConsumable = ClassStarter.GetConsumableId(Run.playerClass);
                Run.TryAddConsumable(starterConsumable);
                Log($"職業: {Run.playerClass} → スターター消耗品「{starterConsumable}」を配布");
            }

            // ラン跨ぎで永続するスキル状態 (Nightfall の蓄積過剰ダメ等) と当ラン獲得トークン累計をリセット
            ItemSystem.PassiveSkills.PassiveSkillRegistry.ResetAllRunState();
            MetaProgression.MetaTokenEarner.ResetRunEarned();

            // **戦闘乱数の通し番号をラン単位に戻す (2026-08-10)。**
            //   CombatManager はシングルトンなので、 リセットしないとバッチ全体で
            //   増え続け、 同一シードでも「そのランがバッチの何番目か」で戦闘の乱数列が
            //   変わる。 決定性の前提が崩れ、 ペア比較と McNemar が成立しなくなる。
            CombatSystem.CombatManager.Instance?.ResetRunCombatSequence();
            CombatSystem.Escalation.BossFight = false;
            CombatSystem.Escalation.PhaseStartTurn = 1;

            // 2026-08-17: **初期ダイスの配布を廃止。** ダイスというアイテム種別自体が無くなり、
            //   面は DiceFaceParts.BaseFaces + 出目パーツ から組む (GatherPlayerCombatStats)。
            //   `dice_wood` を入れ続けると存在しない ID が acquiredItemsEver に混ざり、
            //   学習統計に幽霊エントリが残るだけだった。 equippedDiceId 自体はセーブ互換で残置。
            // 2026-11-18 (ADR-0015): 賽を 1 個装備する形へ戻した。 全員が最初の賽から始める。
            Run.equippedDiceId = ItemIds.StartingDie;

            // 初期武器: 職業固定 (2026-07-14 ランダム配布から変更 ── 出自選択画面の
            // 「メイン武器」表示と実体を一致させる。正本: ClassStarter.GetWeaponId)
            string starterWeapon = spec != null ? spec.weapon : ClassStarter.GetWeaponId(Run.playerClass);
            if (Run.ownedPassiveItems == null)
                Run.ownedPassiveItems = new System.Collections.Generic.List<string>();
            if (!string.IsNullOrEmpty(starterWeapon))
            {
                ItemSystem.Helpers.PassiveAddHelper.AddPassiveItem(Run, starterWeapon);
                Run.equippedWeaponId = starterWeapon;
                Log($"初期武器: {starterWeapon}");
            }
            // ラン指定の開始の山札 (空なら RunState.Initialize が入れた本編の開始の山札のまま)
            if (spec?.deck != null && spec.deck.Length > 0) Run.terminalDeck = new System.Collections.Generic.List<string>(spec.deck);

            // メタ恒久バフを適用（HP/Gold/初期素材を底上げ）
            MetaProgression.MetaBuffApplicator.ApplyToRunStart(Run, BaseStartingHP);

            // メタバフ〈開幕パッシブ〉(宝物庫): ノーマル枠から N 個獲得して所持。
            //   2026-09-10: 宝物庫が素材からパッシブへ変わり、 本数が r2/5/8/10 で増える。
            //   `PickPassiveItemForBossExtra` は `BuildDedupExclude` でラン内重複を除くので、
            //   付与済みの品は次の抽選から自動的に外れる。 抽選は `RangeAuto` (毎回進む) なので
            //   同じ品を引き続けることはない。
            {
                PendingStartingPassiveChoices.Clear();
                PendingEventPassiveOffers.Clear();
                PendingEventDiceOffers.Clear();
                ClearEventTerminalPending();
                int startPassives = spec != null && spec.noStarterItems ? 0 : MetaProgression.MetaBuffApplicator.GetStartingPassiveCount();   // ラン指定の「初期の持ち物なし」は配らない
                for (int sp = 0; sp < startPassives; sp++)
                {
                    // 宝物庫 r10 (極点): **何本目かで提示数が増える** (1 本目 1 択 / 2 本目 2 択 / 3 本目 3 択)。
                    //   offers=1 なら従来どおりランダム。
                    //   **提示は必ず offers 回引く** ── 引く回数を採否で変えると GameRng の
                    //   消費列が条件で変わり、 同一シードのペア比較が壊れる。
                    int offers = MetaProgression.MetaBuffApplicator.GetStartingPassiveOffers(sp);
                    var cands = new System.Collections.Generic.List<string>(offers);
                    for (int o = 0; o < offers; o++)
                    {
                        string cand = PickStartingPassive(cands);   // 同じ提示に同じ品を並べない
                        if (!string.IsNullOrEmpty(cand)) cands.Add(cand);
                    }
                    string id = null;
                    // 人が遊んでいる時は、 選ぶのを航行に入ってからの窓まで預ける (ResolveStartingPassive)。
                    //   提示の抽選はここで済ませるので、 乱数の消費は BOT と同じ。
                    if (cands.Count > 0 && GameHooks.ChooseStartingPassive == null && !GameHooks.BotDriving && !Application.isBatchMode)   // 1 択でも見送れるので預ける
                    {
                        PendingStartingPassiveChoices.Add(cands);
                        continue;
                    }
                    if (cands.Count > 0)
                    {
                        // BOT は GameHooks で差し込む (無ければ先頭)。
                        int pick = GameHooks.ChooseStartingPassive?.Invoke(cands) ?? 0;
                        if (pick < 0) { ItemSystem.AxisPool.TakeSkip(Run, cands, "開幕"); continue; }   // 見送り換金
                        id = cands[System.Math.Min(pick, cands.Count - 1)];
                    }
                    if (string.IsNullOrEmpty(id)) break;   // プール枯渇
                    if (Run.ownedPassiveItems == null)
                        Run.ownedPassiveItems = new System.Collections.Generic.List<string>();
                    ItemSystem.Helpers.PassiveAddHelper.AddPassiveItem(Run, id);
                    Log($"メタ報酬: 開幕の秘宝「{id}」を獲得 ({sp + 1}/{startPassives})");
                }
            }

            // 整備パネル〈戦術の懐刀〉(補助の枠・v4c): ランダムな護符・油 (cons_def / cons_dmg, T1〜T4 の 8 種) を 1 個 (1 品の重みは同じ・乱数は専用のキーなので他の抽選は変わらない)。
            //   (旧: 種火 r3 の開幕の品 2 つは、 種火が枠のモジュールになった時に外した・docs/GAME.md §15-1)
            if (MetaProgression.MetaBuffApplicator.HasTacticKnife() && (spec == null || !spec.noStarterItems))
            {
                var pool = Consumables.TacticKnifePool;
                if (pool.Length > 0)
                {
                    string cid = pool[GameRng.Range(0, pool.Length, "meta.tacticKnife")];
                    if (Run.TryAddConsumable(cid)) Log($"メタ報酬:〈戦術の懐刀〉護符・油「{cid}」を獲得");
                }
            }

            // [測定 2026-11-13] 博士の時計をランの最初から秘宝として持たせる (既定は何もしない・乱数は引かない)。
            //   開幕の秘宝の抽選の後に足す ── 時計は配布の山に入らないので抽選は変わらないが、 所持の並びを「武器 → 開幕の秘宝 → 時計」に保つ
            if (GameHooks.VescaClockHeldAtStart && spec == null) VescaClock.Take(Run);

            LastCombatResult = null;
            CurrentEnemy = null;
            LastEntryWasResume = false;
            IsEliteSecondFight = false;
            inFalseMerchantCombat = false;
            _inPursuerFight = false;
            _pursuerFightCount = 0;
            _inFamiliarFight = false;
            _familiarFightCount = 0;

            // 航行マップの消耗品: 囮罠 (2026-09-28・2026-10-18 に囮と罠を統合)
            GrantStartingMapTools(spec);

            SetPhase(GamePhase.RunStart);
            MetaProgression.Achievements.AchievementService.BeginRun(Run);
            OnRunStarted?.Invoke(Run);
            Log($"=== ラン開始 === HP:{Run.playerMaxHP}" + (spec != null ? $" (ラン指定 {spec.id})" : ""));

            EnterFloor();
        }

        /// <summary>マップ上のノードへ移動。
        ///
        /// <para><b>航行マップの層</b>（ターン制・2026-10-18）では道でつながった隣の点へ 1 歩動く
        /// （<see cref="MoveStep"/>）。 動くと 1 ターンが進み、 追跡者が 1 度動く。</para>
        ///
        /// <para>8 層は離散のまま、 1 手で隣へ動く。</para></summary>
        public void MoveToNode(string nodeId)
        {
            if (Debug.unityLogger.logEnabled) Debug.Log($"[GameManager] MoveToNode: {nodeId} (phase={CurrentPhase})");
            if (CurrentPhase != GamePhase.MapNavigation) return;

            var mm = MapManager.Instance;
            if (mm != null && mm.IsFreeMap)
            {
                MoveStep(nodeId);
                return;
            }

            var target = mm?.CurrentMap?.GetNode(nodeId);
            bool firstVisit = target != null && !target.visited;
            BeforeNodeEntered(firstVisit);

            mm.MoveTo(nodeId, Run.playerMaxHP);

            AfterNodeEntered();
        }

        /// <summary>点に入る前のフック (離散の 1 手 / 自由移動の到着で共通)。
        /// <paramref name="firstVisit"/> = この到着が未訪問ノードへの初回到達か（訪問済みマス往復による無限稼ぎ・歩数無限チャージ防止）。</summary>
        private void BeforeNodeEntered(bool firstVisit)
        {
            // マップ移動時系時限効果（翼の恩寵・警戒心・導きの光等）
            EventSystem.TimedEffects.TimedEffectManager.OnMapMove(Run);

            // 名前付き固有パッシブ（マップ移動時系。現状該当なし、フック確保）
            ItemSystem.PassiveItems.PassiveItemManager.OnMapMove(Run);

            // 移動で貯まる品が次の戦闘の開始時に読む歩数 (2026-10-31):
            // 未訪問マスの初回踏破のみ加算し、訪問済みマス往復による無限チャージ（測量師の片眼鏡等）を防ぐ
            if (firstVisit && Run != null) Run.stepsSinceBattle++;

            // メタ: ノード踏破トークン（未訪問マスの初回踏破のみ付与し、往復による無限稼ぎを防ぐ）
            if (firstVisit) MetaProgression.MetaTokenEarner.OnNodeVisited();
        }

        /// <summary>点に入った後の処理 (離散の 1 手 / 自由移動の到着で共通): 戦闘名の開示・
        /// 〈焦燥〉・絶望的な進軍 → タイル起動。</summary>
        private void AfterNodeEntered()
        {
            var mm = MapManager.Instance;

            // 戦闘名の開示 (2026-08-28)。 **到着した時点で、隣接ノードぶんだけ**開く。
            //   遠くからは見えないので「危険なプリセットを何手も前から迂回する」ことはできず、
            //   判断は必ず「いまのターンで、この分岐をどうするか」に閉じる。
            RevealAdjacentEncounters();

            // 挑戦デバフ 軸14〈焦燥〉: この層の踏破が閾値を超えたら、 1 マスごとに物資 −5。
            //   「長く彷徨うほど追い詰められる」形。 閾値以内なら一切効かないので、
            //   最短で降りるプレイには無害 ── 寄り道の対価としてだけ働く。
            Run.tilesThisFloor++;

            if (ProvisionSystem.ApplyArrival(Run))
            {
                Log("燃え尽き: 佯狂者の冠で最大HPが尽きてラン終了");
                EndRunAsGameOver($"{FormatDisplayFloorLabel()} — 佯狂者の冠に燃え尽きた");
                return;
            }

            ActivateTile(mm.CurrentNode);
        }

        private string FormatDisplayFloorLabel()
        {
            int f = Run != null ? Run.currentFloor : 0;
            return LayerTitles.FloorLabel(f);
        }

        private string BuildCombatDeathSummary(CombatResult result)
        {
            string floor = FormatDisplayFloorLabel();
            string enemyName = !string.IsNullOrEmpty(result.enemyDisplayName)
                ? result.enemyDisplayName
                : (CurrentEnemy?.displayName ?? "");
            string enemyId = !string.IsNullOrEmpty(result.enemyId)
                ? result.enemyId
                : (CurrentEnemy?.id ?? "");
            if (string.IsNullOrEmpty(enemyName))
                return $"{floor} — 戦闘で倒れた";

            switch (result.deathCause)
            {
                case ItemSystem.PassiveSkills.DeathCause.Judgment:
                    return $"{floor} — {enemyName}の業火に倒れた";
                case ItemSystem.PassiveSkills.DeathCause.Reflect:
                    return $"{floor} — {enemyName}の反射で倒れた";
                case ItemSystem.PassiveSkills.DeathCause.Burst:
                    return $"{floor} — {enemyName}の爆ぜ火に倒れた";
                case ItemSystem.PassiveSkills.DeathCause.Chip:
                    if (enemyId == BossIds.Layer5Judgment)
                        return $"{floor} — {enemyName}の審判の炎に倒れた";
                    if (enemyId == BossIds.Layer3Marsh)
                        return $"{floor} — {enemyName}の毒に倒れた";
                    return $"{floor} — {enemyName}の継続ダメージで倒れた";
                case ItemSystem.PassiveSkills.DeathCause.MassiveBleed:
                    return $"{floor} — {enemyName}の大出血で倒れた";
                case ItemSystem.PassiveSkills.DeathCause.Rift:
                    return $"{floor} — {enemyName}の裂け目に呑まれた";
                case ItemSystem.PassiveSkills.DeathCause.Erosion:
                    return $"{floor} — 蝕みで倒れた（{enemyName}戦）";
                case ItemSystem.PassiveSkills.DeathCause.Other:
                    if (BossIds.IsVesca(enemyId))
                        return $"{floor} — {enemyName}の処刑に倒れた";
                    return $"{floor} — {enemyName}に倒れた";
                default:
                    return $"{floor} — {enemyName}に倒れた";
            }
        }

        private string BuildEventDeathSummary(string eventName)
        {
            string floor = FormatDisplayFloorLabel();
            return !string.IsNullOrEmpty(eventName)
                ? $"{floor} — 〈{eventName}〉の代償で倒れた"
                : $"{floor} — イベントの代償で倒れた";
        }

        private string BuildFreeMapDeathSummary(string hpPayReason)
        {
            string floor = FormatDisplayFloorLabel();
            if (hpPayReason == MapSystem.FreeMove.FreeMapSim.HpReasonStorm)
                return $"{floor} — 嵐に呑まれた";
            if (hpPayReason == "雹")
                return $"{floor} — 雹に打たれて倒れた";
            return $"{floor} — 物資が尽きて倒れた";
        }

        private void EndRunAsGameOver(string deathSummary = null, string fatalEnemyId = null)
        {
            // 敗北終了時は未解決の選択キューを破棄し、GameOver 画面の上に選択窓が割り込むのを防ぐ
            Run?.pendingWeaponIds?.Clear();
            Run?.pendingTerminalOffer?.Clear();
            PendingStartingPassiveChoices.Clear();
            PendingEventPassiveOffers.Clear();
            PendingEventDiceOffers.Clear();
            ClearEventTerminalPending();
            PendingChallengeTiers.Clear();
            _challengeOffer = null;
            _entryHealPending = false;
            if (Run != null)
            {
                if (!string.IsNullOrEmpty(deathSummary))
                    Run.runDeathSummary = deathSummary;
                else if (string.IsNullOrEmpty(Run.runDeathSummary))
                    Run.runDeathSummary = $"{FormatDisplayFloorLabel()} — 力尽きた";
                RunChronicle.End(Run, RunChronicle.EndDeath, fatalEnemyId);
                Run.EndRun();
            }
            SetPhase(GamePhase.GameOver);
            OnGameOver?.Invoke(Run);
        }

        private void SetPhase(GamePhase newPhase)
        {
            var prev = CurrentPhase;
            CurrentPhase = newPhase;
            OnPhaseChanged?.Invoke(newPhase);

            if (logPhaseChanges)
                if (Debug.unityLogger.logEnabled) Debug.Log($"[GameManager] Phase: {prev} → {newPhase}");

            // ボスなし層 (2/4) は「前へ進める先が無くなった時点」が層クリア。
            // 2026-07-29: 抜け口ごとに差し込む方式は漏れがあり、 移動先なしで
            // デッドロックしていた (10000 ラン中 7078 件)。 MapNavigation へ入る瞬間に
            // 一元判定へ変更 ── 呼び出し元がどこであっても取りこぼさない。
            if (newPhase == GamePhase.MapNavigation && !_resolvingBosslessClear && IsBosslessFloorCleared())
            {
                _resolvingBosslessClear = true;
                try
                {
                    Log($"{Run.currentFloor}層 踏破 — この層にボスはいない");
                    HandleFloorClear();
                }
                finally { _resolvingBosslessClear = false; }
            }
        }

        private void Log(string msg)
        {
            if (logPhaseChanges)
                if (Debug.unityLogger.logEnabled) Debug.Log($"[GameManager] {msg}");
        }

        /// <summary>タイルタイプの日本語名</summary>
        public static string TileToJapanese(TileType type)
        {
            switch (type)
            {
                case TileType.Outpost:     return "前哨基地";
                case TileType.Battle:      return "戦闘";
                case TileType.EliteBattle: return "激戦";
                case TileType.Rest:        return "休憩";
                case TileType.Treasure:    return "秘宝";
                case TileType.Shop:        return "ショップ";
                case TileType.Event:       return "イベント";
                case TileType.Mystery:     return "？";
                case TileType.Exchange:    return "交換";
                case TileType.Trap:        return "罠";
                case TileType.Boss:        return "ボス";
                case TileType.Gate:        return "門";
                default:                   return type.ToString();
            }
        }

        // ============================================================
        //  デバッグ用キーバインド
        // ============================================================

        /// <summary>戦闘の入力を画面 (2D の戦闘) が受けている間 true。 Space / F でターンを自動で進めるキーを止める
        /// ── 画面の「人が操作するターン」の途中で <c>ExecuteTurn</c> が割り込まないように。</summary>
        public static bool CombatInputByScreen;

        /// <summary>画面が Space を使ったフレーム。 同じ押下が、 画面の操作で切り替わった次のフェーズ (報酬の確定など) まで流れないように。</summary>
        public static int ScreenUsedSpaceFrame = -1;

        /// <summary>画面が入力を丸ごと受けている間 true (ロード画面など)。 この間はキー入力を全部止める。</summary>
        public static bool InputBlockedByScreen;

        /// <summary>イベントのキー (1〜9 で選ぶ・Space で結果を閉じる) を画面 (Game2DPhaseScreens の頁送り) が受けている間 true (2026-11-13)。
        /// この間は下の EventEncounter のキーを読まない ── 読むと Space が結果の頁を飛ばして地図へ戻し、 数字が見えていない頁の選択肢を選ぶ。
        /// 選ぶ・閉じるは画面が同じ関数 (<see cref="ResolveEventChoice"/> / <see cref="ConfirmEventEncounter"/>) を呼ぶ。 BOT はキーを使わないので関わらない。</summary>
        public static bool EventKeysByScreen;

        /// <summary>戦闘の結果 (BattleResult) を画面がまだ見せている間 true (2026-11-11)。 戦闘はとどめの攻撃を解決した瞬間に
        /// BattleResult へ移るが、 画面はそこから攻撃・撃破の演出を流す。 この間に Space の確定が通ると、 演出の途中で報酬・層の終わりへ飛んでいた。</summary>
        public static bool BattleResultHeldByScreen;

        void Update()
        {
            if (InputBlockedByScreen || ScreenUsedSpaceFrame == Time.frameCount && Input.GetKeyDown(KeyCode.Space)) return;

            // 航行マップの通常操作ショートカット (Game2DNavExtras のボタン表記と連動: Space 待つ / F 測量 / L 囮罠)
            // 保留選択（挑戦カード・開幕秘宝・イベント提示・武器入替・端子報酬等）がある間は FreeMapForAction() が null を返し遮断する
            if (CurrentPhase == GamePhase.MapNavigation && FreeMapForAction() != null)
            {
                if (Input.GetKeyDown(KeyCode.Space)) { WaitTurn(); return; }
                if (Input.GetKeyDown(KeyCode.F)) { Survey(); return; }
                if (Input.GetKeyDown(KeyCode.L)) { Consumables.Use(Run, ItemIds.Lure); return; }
            }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (Input.GetKeyDown(KeyCode.G))
            {
                if (Debug.unityLogger.logEnabled) Debug.Log($"[GameManager] G pressed (phase={CurrentPhase})");
                if (CurrentPhase == GamePhase.Title)
                    StartNewRun();
                else
                    Debug.LogWarning($"[GameManager] G無視: フェーズが Title でない (現在={CurrentPhase})。/clear や autoStartRun=true で既に走っている可能性あり");
            }

            // マップナビゲーション: 数字キーで移動先選択 (デバッグ用)
            if (CurrentPhase == GamePhase.MapNavigation)
            {
                if (HasPendingMapSelection) return;
                var moves = MapManager.Instance?.GetAvailableMoves();
                if (moves != null)
                {
                    for (int i = 0; i < Mathf.Min(moves.Count, 9); i++)
                    {
                        if (Input.GetKeyDown(KeyCode.Alpha1 + i))
                        {
                            MoveToNode(moves[i].id);
                            return;
                        }
                    }
                }
                return;
            }

            // 〈門〉の 3 工程 (1=血 / 2=遺物 / 3=転移、 Space=残りを拒んで確定)
            if (CurrentPhase == GamePhase.GateRitual)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1) && !gateBloodResolved)
                {
                    OfferGateBlood(true);
                    gateBloodResolved = true;
                }
                if (Input.GetKeyDown(KeyCode.Alpha2) && !gateRelicResolved)
                {
                    OfferGateRelics(true);
                    gateRelicResolved = true;
                }
                if (Input.GetKeyDown(KeyCode.Alpha3) && !gateTransferResolved)
                {
                    OfferGateTransfer(true);
                    gateTransferResolved = true;
                }

                if (Input.GetKeyDown(KeyCode.Space))
                {
                    // 未解決の工程は拒んだ扱いで〈不完全な〜〉を確定
                    if (!gateBloodResolved)    OfferGateBlood(false);
                    if (!gateRelicResolved)    OfferGateRelics(false);
                    if (!gateTransferResolved) OfferGateTransfer(false);
                    CompleteGateRitual();
                }
                return;
            }

            // ShopVisit 中: Esc 退店、T 売買モード切替、S 売却対象切替、1-9 購入/売却
            if (CurrentPhase == GamePhase.ShopVisit)
            {
                if (Input.GetKeyDown(KeyCode.Escape))
                {
                    ExitShop();
                    return;
                }
                if (Input.GetKeyDown(KeyCode.T))
                {
                    ToggleShopSellMode();
                    return;
                }
                if (ShopSellMode && Input.GetKeyDown(KeyCode.S))
                {
                    CycleSellSource();
                    return;
                }
                for (int i = 0; i < 9; i++)
                {
                    if (Input.GetKeyDown(KeyCode.Alpha1 + i))
                    {
                        if (ShopSellMode) ShopSell(i);
                        else ShopBuy(i);
                        return;
                    }
                }
                return;
            }

            // EventEncounter 中: 1～9 で選択肢、Space でフレーバー読了 (画面が頁送りで受けている間は画面に任せる)
            if (CurrentPhase == GamePhase.EventEncounter)
            {
                if (EventKeysByScreen) return;
                if (!eventChoiceResolved)
                {
                    var ev = EventEncounter.Instance?.Current;
                    if (ev != null)
                    {
                        for (int i = 0; i < Mathf.Min(ev.choices.Count, 9); i++)
                        {
                            if (Input.GetKeyDown(KeyCode.Alpha1 + i))
                            {
                                ResolveEventChoice(i);
                                return;
                            }
                        }
                    }
                }
                else
                {
                    if (Input.GetKeyDown(KeyCode.Space))
                    {
                        ConfirmEventEncounter();
                        return;
                    }
                }
                return;
            }

            // 報酬フェーズで2択が残っている間: [1]/[2] で選択（Spaceでの確定は選び切ってから）
            if (CurrentPhase == GamePhase.Reward && HasPendingRewardChoice)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1)) { ResolveRewardChoice(0); return; }
                if (Input.GetKeyDown(KeyCode.Alpha2)) { ResolveRewardChoice(1); return; }
                if (Input.GetKeyDown(KeyCode.Alpha3)) { ResolveRewardChoice(2); return; }
                return;
            }

            // 交換マス: [1] 交換する / [Space] 交換せず通過
            if (CurrentPhase == GamePhase.ExchangeTile)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1) && CanExchangeTile) { DoExchangeTile(); return; }
                if (Input.GetKeyDown(KeyCode.Space)) { SkipExchangeTile(); return; }
                return;
            }

            if (Input.GetKeyDown(KeyCode.Space) && ScreenUsedSpaceFrame != Time.frameCount)
            {
                switch (CurrentPhase)
                {
                    case GamePhase.Combat:
                        if (!CombatInputByScreen && CombatManager.Instance.IsCombatActive)
                            CombatManager.Instance.ExecuteTurn();
                        break;
                    case GamePhase.BattleResult:
                        if (!BattleResultHeldByScreen) ConfirmBattleResult();
                        break;
                    case GamePhase.Reward:
                        ConfirmReward();
                        break;
                    case GamePhase.RestStop:
                        RestHeal();
                        break;
                    case GamePhase.TreasureOpen:
                    case GamePhase.TrapTriggered:
                        ConfirmTileEvent();
                        break;
                    case GamePhase.FloorClear:
                        ConfirmFloorClear();
                        break;
                    case GamePhase.RunClear:
                    case GamePhase.GameOver:
                        ReturnToTitle();
                        break;
                }
            }

            // ヴェスカ撃破後の一択。 UI が付くまでのキー入力口
            //   (Space での「次へ」に流されないよう、 上の分岐には入れない)。
            if (CurrentPhase == GamePhase.RiftChoice)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1)) ChooseRiftFate(false); // 閉じる → TRUE END
                if (Input.GetKeyDown(KeyCode.Alpha2)) ChooseRiftFate(true);  // 閉じない → GOOD END
            }

            if (Input.GetKeyDown(KeyCode.F) && CurrentPhase == GamePhase.Combat && !CombatInputByScreen)
            {
                if (CombatManager.Instance.IsCombatActive)
                    CombatManager.Instance.ExecuteFullCombat();
            }
#endif
        }
    }
}
