using System.Collections.Generic;
using UnityEngine;

namespace ItemSystem.PassiveSkills
{
    /// <summary>
    /// パッシブスキルの発動管理マネージャー
    /// 
    /// 役割:
    /// - 装備中アイテムのパッシブスキルを収集
    /// - トリガー発火時に該当スキルを一括実行
    /// - CombatContext の生成・管理
    /// 
    /// 使い方（戦闘システム側）:
    /// <code>
    /// // 戦闘開始時
    /// var manager = PassiveSkillManager.Instance;
    /// manager.BeginCombat(playerMaxHP);
    /// manager.FireTrigger(PassiveSkillTrigger.OnBattleStart);
    /// 
    /// // 各ターン
    /// manager.FireTrigger(PassiveSkillTrigger.OnTurnStart);
    /// // ...ダイスロール...
    /// manager.Context.playerDice = rolledDice;
    /// manager.FireTrigger(PassiveSkillTrigger.OnPostRoll);
    /// // ...ダメージ計算...
    /// manager.FireTrigger(PassiveSkillTrigger.OnPreDealDamage);
    /// </code>
    /// </summary>
    public class PassiveSkillManager : MonoBehaviour
    {
        // ===== シングルトン (CLAUDE.md の規約: _shuttingDown + RuntimeInitializeOnLoadMethod・GameManager と同じ形) =====
        private static PassiveSkillManager instance;
        private static bool _shuttingDown;

        /// <summary>ドメインリロード無効設定でも static を必ず初期状態へ戻す。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            _shuttingDown = false;
        }

        /// <summary>パッシブの単一窓口。 アプリ終了中は null を返す。 無ければ作る。</summary>
        public static PassiveSkillManager Instance
        {
            get
            {
                if (_shuttingDown)
                    return null;

                if (instance == null)
                {
                    var go = new GameObject("[PassiveSkillManager]");
                    instance = go.AddComponent<PassiveSkillManager>();
                    DontDestroyOnLoad(go);
                }
                return instance;
            }
        }

        // ===== 戦闘コンテキスト =====
        private CombatContext context;
        public CombatContext Context => context;

        // ===== アクティブなスキル一覧 =====
        /// <summary>
        /// 現在有効なスキル群（トリガーごとにグループ化）
        /// O(1)でトリガーに該当するスキルだけを取得できる
        /// </summary>
        private Dictionary<PassiveSkillTrigger, List<IPassiveSkillEffect>> activeSkillsByTrigger 
            = new Dictionary<PassiveSkillTrigger, List<IPassiveSkillEffect>>();

        /// <summary>アクティブなスキル名一覧（デバッグ・UI用）</summary>
        private List<string> activeSkillNames = new List<string>();

        /// <summary>現在「発動している」プレイヤーパッシブスキル数（装備武器/ダイス由来＋所持パッシブ＋刻印で
        /// この戦闘に実際に登録された数。インベントリにあるだけの未装備品は含まない）。共鳴が参照する。</summary>
        public int ActivePlayerSkillCount => activeSkillNames.Count;
        /// <summary>この戦闘に登録されたプレイヤーパッシブの ID (計装用・読み取り専用)。</summary>
        public IReadOnlyList<string> ActivePlayerSkillIds => activeSkillNames;

        /// <summary>internalName → 日本語表示名のマッピング</summary>
        private Dictionary<string, string> skillDisplayNames = new Dictionary<string, string>();

        // ===== 敵スキル管理 =====
        private Dictionary<PassiveSkillTrigger, List<IPassiveSkillEffect>> enemySkillsByTrigger
            = new Dictionary<PassiveSkillTrigger, List<IPassiveSkillEffect>>();
        private List<string> enemySkillNames = new List<string>();

        // ===== スキル発動追跡（今ターン中に実際にExecuteされたスキル） =====
        private HashSet<string> triggeredPlayerSkills = new HashSet<string>();
        private HashSet<string> triggeredEnemySkills = new HashSet<string>();
        private readonly HashSet<string> _seenItemIds = new HashSet<string>();
        private readonly HashSet<string> _seenSkillIds = new HashSet<string>();
        private readonly HashSet<string> _registeredSkillIds = new HashSet<string>();
        private readonly HashSet<string> _seenEnemySkillIds = new HashSet<string>();
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string, PassiveSkillTrigger), string> _enemyFireKeys
            = new System.Collections.Concurrent.ConcurrentDictionary<(string, PassiveSkillTrigger), string>();

        void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _shuttingDown = false;
            instance = this;
            DontDestroyOnLoad(gameObject);
        }

        // ===========================================================
        //  装備スキルの収集
        // ===========================================================

        /// <summary>
        /// 装備中の全アイテムからパッシブスキルを収集・登録
        /// 装備変更時に呼び出す
        /// </summary>
        public void RefreshActiveSkills(List<CompleteItemData> equippedItems)
        {
            ClearActiveSkills();
            skillOwner.Clear();

            if (equippedItems == null) return;

            // 2026-06-22 リワーク:
            //   同名パッシブ → 1 回のみ発動 (HashSet で dedup)
            //   (同家系の Lv 違いの抑制は 2026-11-12 に削除。 段付きの id を持つ品がもう無い)
            _seenItemIds.Clear();
            _seenSkillIds.Clear();
            int collectedCount = 0;
            for (int i = 0; i < equippedItems.Count; i++)
            {
                var item = equippedItems[i];
                if (item == null) continue;
                if (!string.IsNullOrEmpty(item.internalName) && !_seenItemIds.Add(item.internalName)) continue;
                if (item.passiveSkills == null) continue;
                for (int j = 0; j < item.passiveSkills.Count; j++)
                {
                    var ps = item.passiveSkills[j];
                    if (string.IsNullOrEmpty(ps.internalName)) continue;
                    collectedCount++;
                    _seenSkillIds.Add(ps.internalName);
                    if (!string.IsNullOrEmpty(item.internalName) && !skillOwner.ContainsKey(ps.internalName))
                        skillOwner[ps.internalName] = item.internalName;      // 発動の表示 (#320)
                    if (_registeredSkillIds.Contains(ps.internalName)) continue;
                    RegisterSkill(ps.internalName);
                    if (!string.IsNullOrEmpty(ps.skillName))
                        skillDisplayNames[ps.internalName] = ps.skillName;
                }
            }

            if (Debug.unityLogger.logEnabled) Debug.Log($"[PassiveSkillManager] Active skills refreshed: {activeSkillNames.Count} skills (収集{collectedCount}, 同名抑制後{_seenSkillIds.Count})");
        }

        /// <summary>効果 (スキルの internalName) → その効果を持つ品の id (最初に見つけた品・<see cref="RefreshActiveSkills"/> が作る)。 秘宝の発動の表示 (#320) が読む。</summary>
        private readonly Dictionary<string, string> skillOwner = new Dictionary<string, string>();
        /// <summary>効果の持ち主の品の id (無ければ null・武器の段階式で足した効果など)。</summary>
        public string OwnerItemOf(string skillId) => !string.IsNullOrEmpty(skillId) && skillOwner.TryGetValue(skillId, out var id) ? id : null;

        /// <summary>internalName を直接指定してスキルを登録（武器の段階式動的付与用）。</summary>
        public void AddSkillById(string internalName, string displayName = null)
        {
            RegisterSkill(internalName);
            if (!string.IsNullOrEmpty(displayName))
                skillDisplayNames[internalName] = displayName;
        }

        private void RegisterSkill(string skillName)
        {
            var effect = PassiveSkillRegistry.Get(skillName);
            if (effect == null)
            {
                // 未実装スキルはスキップ（将来追加予定）
                Debug.LogWarning($"[PassiveSkillManager] Unregistered skill: {skillName}");
                return;
            }

            // 同名スキルでも別アイテム由来であれば重複登録を許可 → 合算動作。
            // アイテム単位の重複排除は RefreshActiveSkills 側で行う。
            activeSkillNames.Add(skillName);
            _registeredSkillIds.Add(skillName);

            // トリガーごとに分類して格納（同じ effect インスタンスを複数回追加することで N 回発火）
            var triggers = effect.Triggers;
            for (int i = 0; i < triggers.Length; i++)
            {
                var trigger = triggers[i];
                if (!activeSkillsByTrigger.TryGetValue(trigger, out var list))
                    activeSkillsByTrigger[trigger] = list = new List<IPassiveSkillEffect>();

                list.Add(effect);
            }
        }

        private void ClearActiveSkills()
        {
            activeSkillsByTrigger.Clear();
            activeSkillNames.Clear();
            _registeredSkillIds.Clear();
            skillDisplayNames.Clear();
        }

        // ===========================================================
        //  戦闘ライフサイクル
        // ===========================================================

        /// <summary>
        /// 戦闘開始（CombatContext生成）
        /// </summary>
        public void BeginCombat(int playerMaxHP, int enemyMaxHP = 0, int playerDiceMax = 6, int enemyDiceMax = 6, int enemyThreat = 0)
        {
            context = new CombatContext(playerMaxHP, enemyMaxHP, enemyThreat);
            // 〈一点読みの片眼〉の代価の印 (戦闘の情報を作った直後・品の OnBattleStart より前)
            Effects.PinpointEye.ApplyCost(context, GameLoop.GameManager.Instance?.Run);

            // ダイス設定値を設定
            context.playerDiceMax = playerDiceMax;
            context.enemyDiceMax = enemyDiceMax;
            
            triggeredPlayerSkills.Clear();
            triggeredEnemySkills.Clear();
            if (Debug.unityLogger.logEnabled) Debug.Log($"[PassiveSkillManager] Combat started. Player skills: {activeSkillNames.Count}, Enemy skills: {enemySkillNames.Count}");
            if (Debug.unityLogger.logEnabled) Debug.Log($"[PassiveSkillManager] Dice setup - Player: d{playerDiceMax}, Enemy: d{enemyDiceMax}, Threat: {enemyThreat}");
        }

        /// <summary>
        /// 敵のパッシブスキルを登録（戦闘開始前に呼ぶ）
        /// </summary>
        public void RegisterEnemySkills(List<CombatSystem.EnemyPassiveEntry> entries)
        {
            ClearEnemySkills();
            if (entries == null) return;

            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                var effect = PassiveSkillRegistry.Get(entry.internalName);
                if (effect == null)
                {
                    Debug.LogWarning($"[PassiveSkillManager] Unknown enemy skill: {entry.internalName}");
                    continue;
                }
                if (!_seenEnemySkillIds.Add(entry.internalName)) continue;
                enemySkillNames.Add(entry.internalName);

                // 日本語表示名を保存
                if (!string.IsNullOrEmpty(entry.skillName))
                    skillDisplayNames[entry.internalName] = entry.skillName;

                var triggers = effect.Triggers;
                for (int j = 0; j < triggers.Length; j++)
                {
                    var trigger = triggers[j];
                    if (!enemySkillsByTrigger.TryGetValue(trigger, out var list))
                        enemySkillsByTrigger[trigger] = list = new List<IPassiveSkillEffect>();
                    list.Add(effect);
                }
            }
        }

        private void ClearEnemySkills()
        {
            enemySkillsByTrigger.Clear();
            enemySkillNames.Clear();
            _seenEnemySkillIds.Clear();
        }

        private static string EnemyFireKey(string skillId, PassiveSkillTrigger trigger)
        {
            var key = (skillId, trigger);
            if (!_enemyFireKeys.TryGetValue(key, out string fk))
                _enemyFireKeys[key] = fk = skillId + "|" + trigger;
            return fk;
        }

        /// <summary>プレビュー実行中のみ一時的にコンテキストを差し替える（必ず finally で戻す）。</summary>
        internal CombatContext SwapContextForPreview(CombatContext simCtx)
        {
            var prev = context;
            context = simCtx;
            return prev;
        }

        /// <summary>
        /// 敵スキルのトリガー発火
        /// 2026-11-27〜 視点は入れ替えない (欄は名前どおり)
        /// </summary>
        public void FireEnemyTrigger(PassiveSkillTrigger trigger)
        {
            if (context == null) return;
            // 静寂のローブ等で敵パッシブが無効化されているターン中はスキップ
            if (context.enemyPassivesDisabledTurns > 0) return;
            if (!enemySkillsByTrigger.TryGetValue(trigger, out var skills)) return;

            bool preview = CombatSystem.CombatPreview.Active;
            int ledgerHpBefore = preview ? 0 : context.enemyCurrentHP;   // [計装 2026-11-10] 敵自身の効果による敵 HP の増減

            // 2026-11-27: 視点の入れ替え (SwapPerspective) は廃止。 敵のパッシブは欄を名前どおりの意味で読み書きする
            //   (player* = プレイヤー・enemy* = 敵自身・docs/perspective-swap-removal-approval.md)
            // ボスのダウン (2026-11-13): 「ダウン中は発動しない」を名乗ったパッシブだけを、 ダウンのターンに鳴らさない (一覧は BossDownPassives・いまは空)
            bool down = CombatSystem.BossDown.ActiveNow;
            for (int i = 0; i < skills.Count; i++)
            {
                string sid = skills[i].SkillId;
                if (down && CombatSystem.BossDownPassives.SkipsDuringDown(sid)) continue;
                try
                {
                    CombatContext.CurrentSkillId = sid;
                    skills[i].Execute(trigger, context);
                    CombatContext.CurrentSkillId = "";
                    if (!preview)
                    {
                        triggeredEnemySkills.Add(sid);
                        if (CombatSystem.CombatDiag.DiagnosticsEnabled)
                        {
                            string fk = EnemyFireKey(sid, trigger);   // [計装 2026-11-27] 敵のパッシブが鳴った回数
                            EnemySkillFires[fk] = EnemySkillFires.TryGetValue(fk, out long fc) ? fc + 1 : 1;
                        }
                    }
                }
                catch (System.Exception e)
                {
                    Debug.LogError($"[PassiveSkillManager] Error in enemy skill '{sid}': {e.Message}");
                }
            }
            if (!preview) CombatSystem.EnemyHpLedger.NoteEnemyTriggerDelta(context.enemyCurrentHP - ledgerHpBefore);
        }

        /// <summary>[計装 2026-11-27] 敵のパッシブが鳴った回数 (「品の id|トリガー」ごと・バッチ累計・結果を変えない)。
        /// 視点の入れ替えの廃止 (docs/perspective-swap-removal-approval.md) で、 書き換えたクラスが検証の中で十分に通ったかを見る。</summary>
        public static readonly Dictionary<string, long> EnemySkillFires = new Dictionary<string, long>();

        /// <summary>
        /// 新しいターンを開始
        /// </summary>
        public void BeginTurn()
        {
            if (context == null) return;
            context.BeginNewTurn();
            context.TickStatuses(StatusTick.TurnStart); // #3 統一フレーム: 炎上等のDOT/減衰を一括（fixedDamage 0化後）

            // 今ターンの発動追跡をリセット
            triggeredPlayerSkills.Clear();
            triggeredEnemySkills.Clear();

            FireTrigger(PassiveSkillTrigger.OnTurnStart);
        }

        /// <summary>
        /// 戦闘終了（CombatContext破棄）
        /// </summary>
        public void EndCombat()
        {
            FireTrigger(PassiveSkillTrigger.OnBattleEnd);
            ClearEnemySkills();
            context = null;
            Debug.Log("[PassiveSkillManager] Combat ended.");
        }

        // ===========================================================
        //  トリガー発火（コアロジック）
        // ===========================================================

        /// <summary>
        /// 指定トリガーに反応する全スキルを実行
        /// 計算量: O(そのトリガーに登録されたスキル数)
        /// </summary>
        public void FireTrigger(PassiveSkillTrigger trigger)
        {
            if (context == null) return;
            if (!activeSkillsByTrigger.TryGetValue(trigger, out var skills)) return;

            bool preview = CombatSystem.CombatPreview.Active;
            for (int i = 0; i < skills.Count; i++)
            {
                try
                {
                    CombatContext.CurrentSkillId = skills[i].SkillId;
                    bool diagOn = !preview && CombatSystem.CombatDiag.DiagnosticsEnabled;
                    var dsBefore = diagOn ? CombatSystem.DmgSourceDiag.Take(context) : default;
                    int hlFixed = diagOn ? context.fixedDamageToEnemy : 0;                                              // [計装 2026-11-05]
                    int hlPend = diagOn ? (int)context.GetAccumulated(Keywords.Kw.PendingEnemyDamageKey) : 0;
                    int ledHp = diagOn ? context.enemyCurrentHP : 0;   // [計装 2026-11-10] ctx を通した削りの品別
                    bool probe = !preview && RelicFireProbe.Active && RelicFireProbe.Wants(skills[i]); ulong fp = probe ? RelicFireProbe.Take(context) : 0;      // 秘宝の発動の表示 (#320・画面が見ている時だけ・見え方を持つ品は見張らない)
                    bool comboRec = !preview && CombatSystem.ComboAttribution.Recording;
                    if (comboRec) CombatSystem.ComboAttribution.BeginSkillScope(context);
                    try { skills[i].Execute(trigger, context); }
                    finally { if (comboRec) CombatSystem.ComboAttribution.EndSkillScope(skills[i].SkillId, trigger, context, this); }
                    if (probe) RelicFireProbe.After(skills[i].SkillId, fp, context);
                    if (diagOn)
                    {
                        CombatSystem.EnemyHpLedger.NoteCtxSource(skills[i].SkillId, ledHp, context.enemyCurrentHP);
                        CombatSystem.DmgSourceDiag.Attribute(skills[i].SkillId, dsBefore, context);
                        CombatSystem.HpLossDiag.NoteSource(skills[i].SkillId, context.fixedDamageToEnemy - hlFixed,
                            (int)context.GetAccumulated(Keywords.Kw.PendingEnemyDamageKey) - hlPend);
                    }
                    CombatContext.CurrentSkillId = "";
                    if (!preview) triggeredPlayerSkills.Add(skills[i].SkillId);
                }
                catch (System.Exception e)
                {
                    Debug.LogError($"[PassiveSkillManager] Error in skill '{skills[i].SkillId}': {e.Message}");
                }
            }
        }

        /// <summary>連鎖の深さと、 この連鎖で既に働いた品 (2026-10-31 アイテム再編)。</summary>
        private int _kwDepth;
        private readonly HashSet<string> _kwFired = new HashSet<string>();
        /// <summary>[計装 2026-11-19] 連鎖の深さの最大 / 同じ品が 1 つの連鎖で 2 度以上働いた回数 / 網に掛かった回数。 BOT がランの始めに 0 へ戻す。</summary>
        public static int ChainMaxDepth, ChainRepeats, ChainGuardHits;
        /// <summary>[計装 2026-11-19] いちばん深くなった時の並び (「出来事:品(量) → …」)。 BOT がランの始めに空にする。</summary>
        public static string ChainDeepestPath = "";
        private readonly List<(PassiveSkillTrigger trigger, int amount, string skillId)> _kwPath
            = new List<(PassiveSkillTrigger, int, string)>();
        /// <summary>不具合の網 (遊びの決まりではない): 連鎖がこの深さに達したら、 そこで止めてエラーを出す。 正しく作られた品なら届かない深さ。</summary>
        public const int ChainGuardDepth = 200;

        private string FormatChainPath(PassiveSkillTrigger trigger, int amount)
        {
            if (_kwPath.Count == 0) return " → " + trigger + "(" + amount + ")";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < _kwPath.Count; i++)
            {
                if (i > 0) sb.Append(" → ");
                var p = _kwPath[i];
                sb.Append(p.trigger).Append('(').Append(p.amount).Append("):").Append(p.skillId);
            }
            sb.Append(" → ").Append(trigger).Append('(').Append(amount).Append(')');
            return sb.ToString();
        }

        /// <summary>キーワードの出来事を配る。 量は <see cref="Keywords.Kw.EventAmount"/> で読める。
        ///
        /// <para>同じ品が 1 つの連鎖で何度働いてもよい (2026-11-19・作者の決定で旧い決まり「同じ品は 1 つの連鎖で 1 度だけ」を削除)。
        /// 書かれていない決まりで止めず、 輪は品の文の制限 (回数・割合・資源を使い切る) だけで止める。
        /// 2026-11-19 の測定 (① を外した 4,300 ラン) で、 今の品では止まらない輪は出なかった。 <see cref="ChainGuardDepth"/> は不具合の網。</para></summary>
        public void RaiseKeyword(PassiveSkillTrigger trigger, int amount)
        {
            if (context == null || amount <= 0) return;
            if (!activeSkillsByTrigger.TryGetValue(trigger, out var skills) || skills.Count == 0) return;
            bool preview = CombatSystem.CombatPreview.Active;
            bool diagOn = !preview && CombatSystem.CombatDiag.DiagnosticsEnabled;
            if (diagOn && _kwDepth == 0) _kwFired.Clear();
            if (_kwDepth >= ChainGuardDepth)
            {
                if (diagOn) ChainGuardHits++;
                Debug.LogError($"[PassiveSkillManager] 連鎖が {ChainGuardDepth} 段に達した ({trigger})。 止まらない輪を作る品の組み合わせがある (不具合)");
                return;
            }
            _kwDepth++;
            if (diagOn && _kwDepth > ChainMaxDepth) { ChainMaxDepth = _kwDepth; ChainDeepestPath = FormatChainPath(trigger, amount); }
            float prevAmount = context.GetAccumulated(Keywords.Kw.AmountKey);
            try
            {
                for (int i = 0; i < skills.Count; i++)
                {
                    var s = skills[i];
                    string sid = s.SkillId;
                    if (diagOn && !_kwFired.Add(sid)) ChainRepeats++;   // 計装だけ (止めない)
                    context.accumulatedValues[Keywords.Kw.AmountKey] = amount;
                    try
                    {
                        CombatContext.CurrentSkillId = sid;
                        if (diagOn) _kwPath.Add((trigger, amount, sid));
                        bool probe = !preview && RelicFireProbe.Active && RelicFireProbe.Wants(s); ulong fp = probe ? RelicFireProbe.Take(context) : 0;      // 秘宝の発動の表示 (#320)
                        bool comboRec = !preview && CombatSystem.ComboAttribution.Recording;
                        if (comboRec) CombatSystem.ComboAttribution.BeginSkillScope(context);
                        try { s.Execute(trigger, context); }
                        finally { if (comboRec) CombatSystem.ComboAttribution.EndSkillScope(sid, trigger, context, this); }
                        if (probe) RelicFireProbe.After(sid, fp, context);
                        CombatContext.CurrentSkillId = "";
                        if (!preview) triggeredPlayerSkills.Add(sid);
                    }
                    catch (System.Exception e)
                    {
                        Debug.LogError($"[PassiveSkillManager] Error in skill '{sid}' ({trigger}): {e.Message}");
                    }
                    finally { if (diagOn && _kwPath.Count > 0) _kwPath.RemoveAt(_kwPath.Count - 1); }
                }
            }
            finally
            {
                context.accumulatedValues[Keywords.Kw.AmountKey] = prevAmount;
                _kwDepth--;
            }
        }

        // ===========================================================
        //  ダイスロール統合
        // ===========================================================

        /// <summary>
        /// ダイスロール後にパッシブスキルを適用する統合メソッド
        /// 戦闘システムはこれ1つを呼べばよい
        /// </summary>
        public void ProcessPostRoll(int[] playerDice, int[] enemyDice)
        {
            if (context == null) return;

            // ダイス値を設定
            context.playerDice = playerDice;
            context.enemyDice = enemyDice;

            // 敵ダイスへの制約適用（処刑/正義への妄執）
            ApplyDiceOverrides(enemyDice);

            // 合計計算（ダイス出目→各種ダイス補正までを集約。リロール時と共通）
            RecomputeDiceTotals(playerDice, enemyDice);

            // パッシブスキル実行（OnPostRoll）
            FireTrigger(PassiveSkillTrigger.OnPostRoll);

            // ロール勝負は無い (ADR-0009 相互攻撃モデル・GAME.md §6)。 ここで出目の合計を比べて勝敗を決め、
            //   引き分けなら両者のダイスを振り直していた処理は旧ロール勝負の残りなので外した (2026-11-12 #112)。
            //   - 振り直しは RerollPhase (プレイヤーの判断) の後に出目を黙って入れ替え、 playerFaceIdx を同期せず、
            //     怠惰・〈打ち直し〉・〈天与の指輪〉・メタの出目加算・OnPostRoll の加算も乗らなかった。
            //   - playerWonRoll / playerLostRoll は CombatManager が攻撃の計算の直前と収支の確定後に上書きする
            //     (CombatManager.Turn.cs の ExecuteTurnMutual)。 その間に読む効果は無い。
            //   - プレイヤー側に OnRollWin/Lose/Draw を持つ効果は無い (敵の収支トリガーは CombatManager が FireEnemyTrigger で鳴らす)。
        }

        /// <summary>
        /// ダメージ計算にパッシブスキルを適用する統合メソッド
        /// 
        /// 処理順序:
        /// 1. バフによるダメージボーナス加算
        /// 2. ダメージ計算前スキル（OnPreDealDamage / OnPreReceiveDamage）
        /// 3. ダメージシールド適用
        /// 4. 追撃ダメージスキル
        /// 5. 無効化チェック
        /// 6. 全ダメージ合算（メイン＋追撃＋固定）
        /// 7. クリティカル判定（合算後に1回だけロール、全ダメージに適用）
        /// 8. ダメージ確定後トリガー
        /// </summary>
        /// <param name="baseDamage">基本ダメージ（ダイス差）</param>
        /// <param name="pursuitDamage">追撃ダメージ（余剰ダイスのリロール合計）</param>
        /// <param name="critBaseRate">武器 + 層補正の会心率 (小数・0.11 = 11%)。 敵の攻撃では 0</param>
        /// <param name="attackerIsEnemy">**敵の攻撃を処理するときは必ず true**。 会心判定を丸ごと飛ばす。
        ///
        /// 敵の攻撃 (CombatManager の敵攻撃分岐) もこの同じ関数を通る。 会心率は
        /// レガシー分子 / `context.critRatePctAdd` / メタ精密 の合算で作られるが、 **これらは全て
        /// プレイヤー側の値**なので、 敵の攻撃がプレイヤーの会心率で会心し、 プレイヤーの
        /// `criticalMultiplier` で増幅されていた。
        ///
        /// enemies.json の criticalNumerator を全て 0 にしても止まらない ── 分子は
        /// 加算項の 1 つでしかないため。 **敵会心の全廃 (§6-10) はこのフラグで担保する。**
        /// 実測 (2026-08-08・500ラン): 遺物〈会心倍率+135%〉で倍率が 2.0→4.7 になると
        /// 1〜4層の戦闘死が 43 → 97 件へ倍増し、 致死敵がトレジャーゴブリン/ハーピィ/オークと
        /// いった雑魚で埋まった。 遺物なし (72件) より悪いという反転が起きていた。</param>
        /// <param name="fireEnemyDealTriggers">**1 体目の敵の攻撃のときだけ true** (CombatManager.Turn.cs)。
        /// ブロックを引いた後に 1 以上残るなら、 敵の <c>OnPreDealDamage</c> (〈剛力〉〈闇技〉〈研ぎ澄まし〉〈反撃態勢〉) を
        /// ここで鳴らす。 プレイヤーの被ダメ軽減 (OnPreReceiveDamage) より前 ── 敵が足した分にもプレイヤーの軽減が掛かる。
        /// 2 体目・〈連撃〉の 2 回目には鳴らさない (別の敵 / 1 回目の写し)。 2026-11-11 (#104)。</param>
        /// <returns>(totalDamage: クリティカル適用済み合計ダメージ, fixedDamage: 別枠固定ダメージ, isCritical)</returns>
        public (int totalDamage, int fixedDamage, bool isCritical) ProcessDamage(
            int baseDamage, int pursuitDamage, float critBaseRate = 0f, bool attackerIsEnemy = false,
            bool fireEnemyDealTriggers = false)
        {
            if (context == null) return (baseDamage + pursuitDamage, 0, false);

            context.baseDamage = baseDamage;
            context.finalDamage = baseDamage;
            context.pursuitDamage = pursuitDamage;

            // 1. バフによるダメージボーナス（メインダメージに加算）
            int dmgBonus = (int)context.GetBuff("damageBonus");
            context.finalDamage += dmgBonus;
            if (!attackerIsEnemy && dmgBonus > 0 && CombatSystem.ComboAttribution.Recording)
                CombatSystem.ComboAttribution.NoteHitBase("", "バフ", false, dmgBonus);

            // 1b. 敵の与ダメ補正 (敵の攻撃の計算の中だけ・2026-11-11 #104)。
            //   呼び手が playerWonRoll = false / playerLostRoll = true にしてあるので、 敵視点では playerWonRoll = true
            //   (= この敵が攻撃している)。 finalDamage は視点スワップされないので、 敵のパッシブが足した分がこの攻撃に乗る。
            //   旧: CombatManager が敵の攻撃の前 (playerWonRoll がプレイヤー攻撃用のまま) に鳴らしており、
            //   条件が立たず、 立っても直後のこの関数の finalDamage = baseDamage に上書きされていた。
            if (attackerIsEnemy && fireEnemyDealTriggers && context.finalDamage > 0)
                FireEnemyTrigger(PassiveSkillTrigger.OnPreDealDamage);

            // 2. ダメージ計算前スキル（ダメージ値を増減するパッシブ）
            if (context.playerWonRoll)
                FireTrigger(PassiveSkillTrigger.OnPreDealDamage);
            else
                FireTrigger(PassiveSkillTrigger.OnPreReceiveDamage);

            // 3. 追撃ダメージスキル
            FireTrigger(PassiveSkillTrigger.OnPrePursuitDamage);
            // 敵の「追撃ダメージを受けない」(〈飛翔〉〈不動〉): プレイヤーの攻撃の計算の中で鳴らす (2026-11-11 #104)。
            //   立てた nullifyPursuitDamage (perTurn) を CombatManager.Turn.cs が見て、 役〈追撃〉の追加ダメージを入れない。
            //   (ctx.pursuitDamage はいま書き手が無く常に 0。 下の 4. の 0 化はその枠のためのもの。)
            if (!attackerIsEnemy)
                FireEnemyTrigger(PassiveSkillTrigger.OnPrePursuitDamage);

            // 4. 無効化チェック
            if (context.nullifyPursuitDamage)
            {
                context.pursuitDamage = 0;
            }

            // [診断] 段 B: damageBonus + OnPreDealDamage の通過後
            bool diag = CombatSystem.CombatStats.DiagWinAttack;
            if (diag) { CombatSystem.CombatStats.Stage(0, 1); CombatSystem.CombatStats.Stage(1, baseDamage); CombatSystem.CombatStats.Stage(2, context.finalDamage); }

            // 5. 全ダメージ合算（メイン＋追撃）
            int totalDamage = context.finalDamage + context.pursuitDamage;
            if (diag) CombatSystem.CombatStats.Stage(3, totalDamage);   // 段 C

            // 6. クリティカル判定（合算後に1回だけ）
            //
            // **敵の攻撃では会心判定を丸ごと飛ばす** (§6-10 敵会心の全廃)。
            //   下の critAdd はプレイヤー側の会心率ソース (レガシー分子 / critRatePctAdd / メタ精密) を
            //   合算するので、 敵の攻撃に通すとプレイヤーの会心率で敵が会心し、
            //   プレイヤーの criticalMultiplier で増幅される。 引数の説明を参照。
            if (attackerIsEnemy)
            {
                context.isCritical = false;
            }
            else
            {
            FireTrigger(PassiveSkillTrigger.OnCriticalCheck);
            float dsBuffCrit = context.GetBuff(CombatContext.CritRateBuffKey);
            context.critRatePctAdd += dsBuffCrit;
            if (dsBuffCrit > 0f) CombatSystem.DmgSourceDiag.Note("会心率バフ(月蝕/レイピア)", CombatSystem.DmgSourceDiag.CritRate, dsBuffCrit);

            if (context.critSuppressed)
            {
                context.isCritical = false;   // 無心の刃など: 会心そのものを封印
                context.lastCritAddPct = 0f;
            }
            else
            {
                // 2026-09-19: 会心率を % に統一。 旧「分子 (1 = 5.5%)」は武器・層・〈心眼〉・バフの全経路から撤去した。
                float critAdd = critBaseRate
                                + context.critRatePctAdd
                                + MetaProgression.MetaBuffApplicator.GetCritRatePctBonus();

                // 挑戦デバフ〈俊敏〉: 会心率 −10/−20/−30 ポイント。
                // 逓減は 2026-09-15 に撤去したので、 加算合計から引くのと実効率から引くのは同値。
                // **加算側で引く形を維持する** ── 下限 0 のクランプがここに要るのは変わらない。
                critAdd = System.Math.Max(0f,
                    critAdd);
                // 乗算の会心率の枠 (〈測量師の片眼鏡〉・2026-11-23): 加算の合計に (1 + 乗算の上乗せ) を掛ける
                critAdd *= 1f + System.Math.Max(0f, context.hitCritRateMulAdd);
                // 【集中】(2026-11-23・CritCore.FocusedRate): 集中の品 3 つ以上・攻撃の端子 1 枚の撃・照準器のもう 1 回でない・集中の会心率 1% 以上なら、 会心率から賭け金を引いた率で振る。
                //   集中にならない時は賭け金も集中の効果も働かない (会心率はそのまま)
                context.hitIsFocused = false;
                if (context.IsRealHit && context.hitCount == 1 && !context.isRefireHit)
                {
                    var frun = GameLoop.GameManager.Instance?.Run;
                    var fitems = CombatSystem.CritCore.FocusOf(frun);
                    if (CombatSystem.CritCore.FocusCount(fitems) >= CombatSystem.CritCore.FocusNeedCount)
                    {
                        float bonus = Effects.QuickDrawArt.FocusRateBonus(context, frun, CombatSystem.CombatManager.Instance?.EnemyDownNow ?? false);
                        float fr = CombatSystem.CritCore.FocusedRate(critAdd, true, false, fitems, CombatSystem.CritCore.CritRelicCount(frun), bonus);
                        if (fr > 0f)
                        {
                            context.hitIsFocused = true;
                            critAdd = fr;
                            CombatSystem.CombatManager.FocusAttempted++;   // [計装]
                            if (Debug.unityLogger.logEnabled) Debug.Log($"[集中] 集中の会心率 {fr:P0} (練気 {Effects.Crit.Renki(context)})");
                        }
                    }
                }

                // 逓減撤去後は実質クランプのみ。 【集中】は実効会心率の上限 80% でクランプ (80% 超過分は EffectiveMul で倍率に変換)。
                float critRate = CombatContext.ResolveCritRate(critAdd);
                if (context.hitIsFocused && critRate > CombatSystem.CritCore.FocusMaxRate)
                    critRate = CombatSystem.CritCore.FocusMaxRate;
                GameLoop.GameHooks.OnCritRateResolved?.Invoke(critAdd, critRate);

                //   critSkipRoll: 乱数を引かない撃 (2026-11-23 から立てる所は無い・〈必殺の照準器〉のもう 1 回も実際の会心率で振る)
                context.isCritical = !context.critSkipRoll && critRate > 0f && GameLoop.GameRng.Value("PassiveSkillManager.2") < critRate;
                context.lastCritAddPct = critAdd;
            }
            }   // ← if (attackerIsEnemy) の else 閉じ

            // 末那識など: 会心強制（乱数・会心率capを無視して確定）。 forceCritThisHit はこの 1 撃だけ (〈抜き打ちの作法〉など)。
            // **敵の攻撃には効かせない** ── forceCritical もプレイヤー側のフラグ。
            if ((context.forceCritical || context.forceCritThisHit) && !attackerIsEnemy) context.isCritical = true;
            // 〈銑鉄棍〉【規則】: 会心しなかった撃に、 会心率 1% につき与ダメージ +1% (100% を上限に数える・与ダメ % の池へ足す。 池は撃ごとに戻すので同じ % が重ならない)
            if (context.critToDamage && !context.isCritical && !attackerIsEnemy && context.lastCritAddPct > 0f)
            {
                float clubOut = System.Math.Min(1f, context.lastCritAddPct);
                context.AddOutgoingPct(clubOut);
                if (CombatSystem.ComboAttribution.Recording)
                    CombatSystem.ComboAttribution.NoteHitOutgoing(GameLoop.ItemIds.CritIronClub, ItemDatabase.DisplayNameOf(GameLoop.ItemIds.CritIronClub), true, clubOut);
            }

            if (!attackerIsEnemy && CombatSystem.ComboAttribution.Recording)
                CombatSystem.ComboAttribution.NoteHitPreCritBase(totalDamage);

            bool comboEnteredCrit = false;
            if (context.isCritical && totalDamage > 0)
            {
                comboEnteredCrit = true;
                if (!attackerIsEnemy)
                {
                    // 【練気】(2026-11-23): 会心で +1、 集中会心ならその後で半分 (切り上げ) を使う。 OnCriticalDamage の品 (集中会心の品・〈白刃の鏡砥〉) が読むので先に
                    int spent = Effects.Crit.GainOnCrit(context);
                    //   【練気】の基礎の効果 (answer9 案 A): 会心した撃の会心倍率 +0.06 × 練気 (+1 した後・集中会心は使う前・会心の秘宝を持たない戦闘は 0)
                    if (Effects.Crit.HitRenki(context) > 0 && CombatSystem.CritCore.CritRelicCount(GameLoop.GameManager.Instance?.Run) > 0)
                    {
                        float renkiAdd = CombatSystem.CritCore.RenkiMulPer * Effects.Crit.HitRenki(context);
                        context.criticalMultiplier += renkiAdd;
                        if (CombatSystem.ComboAttribution.Recording)
                            CombatSystem.ComboAttribution.NoteHitCritMul("", "練気", false, renkiAdd);
                    }
                    if (context.hitIsFocused)
                    {
                        CombatSystem.CombatManager.FocusCritted++; CombatSystem.CombatManager.RenkiSpentTotal += spent;   // [計装]
                        if (Debug.unityLogger.logEnabled) Debug.Log($"[集中会心] 練気 {Effects.Crit.HitRenki(context)} → {spent} 使う (残 {Effects.Crit.Renki(context)})");
                    }
                    Effects.Crit.Note(context);   // このターンの会心の数・会心を出したターン (会心の軸の品が読む)
                }
                FireTrigger(PassiveSkillTrigger.OnCriticalDamage);
                // 敵側の会心耐性 (〈回帰性真理〉= 倍率 −0.5)。 **会心倍率が実際に乗る唯一の地点**なので
                //   ここで引く。 criticalMultiplier 自体を下げると BeginNewTurn の再構築と
                //   その後の加算 (メタ精密 r10 還元・物資系) に押し流される。
                //   下限 1.0 ── 会心が通常攻撃より弱くなるのは倒錯するため。
                //   超過会心率 (100% を超えた分・1% ごとに +0.01・〈寸鉄〉で 2 倍) も、 ここで乗せる (CritCore.EffectiveMul・BOT と画面も同じ関数)
                float effCritMul = CombatSystem.CritCore.EffectiveMul(context.criticalMultiplier, context.EffectiveEnemyCritMultReduction, context.lastCritAddPct,
                    context.critExcessDouble, context.hitIsFocused);
                if (!attackerIsEnemy && CombatSystem.ComboAttribution.Recording)
                    CombatSystem.ComboAttribution.NoteHitCritResolved(true, effCritMul, context.EffectiveEnemyCritMultReduction,
                        CombatSystem.CritCore.ExcessMul(context.lastCritAddPct, context.critExcessDouble, context.hitIsFocused));
                if (!attackerIsEnemy && context.lastCritAddPct > (context.hitIsFocused ? CombatSystem.CritCore.FocusMaxRate : 1f)) CombatSystem.CombatManager.CritOverflowFired++;   // [計装] 超過会心率が倍率になった会心
                totalDamage = (int)(totalDamage * effCritMul);
                if (!attackerIsEnemy) context.accumulatedValues[Keywords.Kw.LastCritMulKey] = effCritMul;   // 〈白濁の義眼〉が読む (2026-11-20)
                // [診断] 会心倍率は 3.0 固定ではない (メタ精密 r10 の逓減還元・一点集中 等)。
                // 実測の平均を取らないと会心係数を 1+p×2 で見積もれない。
                if (diag) { CombatSystem.CombatStats.Stage(16, context.criticalMultiplier); CombatSystem.CombatStats.Stage(17, 1); }
            }
            else if (totalDamage > 0 && !attackerIsEnemy
                     && context.nonCritOutgoingMultiplier > 0f)
            {
                // 鈍器キーワード: 非会心攻撃のみ乗算 (isCritical=false 確定後に適用)
                //
                // **!attackerIsEnemy が要る (2026-09-08 修正)。** 上の会心側と同じ罠 ──
                //   ADR-0009 相互攻撃モデルでは 1 ターンの中でプレイヤーの攻撃 (CombatManager
                //   ExecuteTurnMutual の psm.ProcessDamage) と敵の攻撃 (同 attackerIsEnemy: true) が
                //   **両方この関数を通る**。 敵の攻撃は上で isCritical=false に確定されるので
                //   必ずこの else へ落ちるが、 nonCritOutgoingMultiplier は [perTurn] で
                //   ターン頭にしかリセットされない ── つまりプレイヤーが同ターンに乗せた
                //   鈍器の倍率が、 **そのまま敵の攻撃を増幅していた**。 Bludgeon_4 なら被ダメ ×2.2。
                //
                //   実測 (2026-09-08 / ランダム付与 30,000ラン・因果 ITT):
                //     Bludgeon_1 (+20%)  band +0.134  被ダメ/戦 -0.41
                //     Bludgeon_2 (+40%)  band +0.056  被ダメ/戦 +0.09
                //     Bludgeon_3 (+70%)  band -0.125  被ダメ/戦 +0.63
                //     Bludgeon_4(+120%)  band -0.365  被ダメ/戦 +0.66
                //   **倍率が上がるほど被ダメが増える**という、効果の向きと逆の並びが出ていた。
                //   会心との衝突を疑ったが交互作用は +0.024 ± 0.036 で、 原因はこちらだった。
                //   相互攻撃モデルが既定になった 2026-07-27 に生まれたはず (両側が毎ターン攻撃するため)。
                totalDamage = (int)(totalDamage * (1f + context.nonCritOutgoingMultiplier));
                if (diag) CombatSystem.CombatStats.Stage(18, 1);
            }
            // 〈一点読みの片眼〉の代価: 会心しなかった攻撃の与ダメ −45%。
            bool comboPinCut = !context.isCritical && totalDamage > 0 && !attackerIsEnemy
                && context.GetAccumulated(Effects.PinpointEye.NonCritCutKey) > 0f;
            if (comboPinCut)
                totalDamage = totalDamage * Effects.PinpointEye.NonCritKeepPct / 100;
            // 【集中】失敗の反動 (2026-11-26 パチンコ化): 与ダメ −30%・このターンの被ダメージ +25%。
            bool comboFocusCut = false;
            if (!context.isCritical && !attackerIsEnemy && context.hitIsFocused)
            {
                if (totalDamage > 0) { comboFocusCut = true; totalDamage = totalDamage * CombatSystem.CritCore.FocusMissKeepPct / 100; }
                context.accumulatedValues[CombatSystem.CritCore.FocusMissVulnTurnKey] = context.currentTurn;
            }
            if (!comboEnteredCrit && !attackerIsEnemy && CombatSystem.ComboAttribution.Recording)
            {
                if (comboPinCut || comboFocusCut)
                    CombatSystem.ComboAttribution.NoteHitNonCritPenalties(comboPinCut, comboFocusCut);
                CombatSystem.ComboAttribution.NoteHitCritResolved(false, 1f, 0f, 0f);
            }
            if (diag) CombatSystem.CombatStats.Stage(4, totalDamage);   // 段 D

            // 8. ダメージ確定後トリガー
            context.finalDamage = totalDamage; // 確定値をコンテキストに反映
            if (context.playerWonRoll)
                FireTrigger(PassiveSkillTrigger.OnPostDealDamage);
            else
                FireTrigger(PassiveSkillTrigger.OnPostReceiveDamage);

            // 蒼白の槍騎士: 軽減無視ダメージ(fixedDamageToEnemy)を増幅
            if (context.fixedDamageMultiplier > 1f && context.fixedDamageToEnemy > 0)
                context.fixedDamageToEnemy = UnityEngine.Mathf.CeilToInt(context.fixedDamageToEnemy * context.fixedDamageMultiplier);

            return (totalDamage, context.fixedDamageToEnemy, context.isCritical);
        }

        /// <summary>プレビュー用の ProcessPostRoll（複製コンテキストに対してのみ実行）。</summary>
        internal void PreviewProcessPostRoll(int[] playerDice, int[] enemyDice)
        {
            if (context == null) return;
            context.playerDice = playerDice;
            context.enemyDice = enemyDice;
            ApplyDiceOverrides(enemyDice);
            RecomputeDiceTotals(playerDice, enemyDice);
            FireTrigger(PassiveSkillTrigger.OnPostRoll);
        }

        /// <summary>プレビュー用のプレイヤー主攻撃 ProcessDamage（乱数なし・案 A 確定下限会心・計装/ログなし）。
        /// 確定会心 (forceCritical / forceCritThisHit / critRate &gt;= 1.0) のみ会心倍率を適用し、確率会心 (0 &lt; p &lt; 1) は非会心側で下限算出する。</summary>
        internal (int totalDamage, int fixedDamage, bool isCritical) PreviewProcessDamage(
            int baseDamage, int pursuitDamage, float critBaseRate = 0f)
        {
            if (context == null) return (baseDamage + pursuitDamage, 0, false);

            context.baseDamage = baseDamage;
            context.finalDamage = baseDamage;
            context.pursuitDamage = pursuitDamage;

            int dmgBonus = (int)context.GetBuff("damageBonus");
            context.finalDamage += dmgBonus;

            if (context.playerWonRoll)
                FireTrigger(PassiveSkillTrigger.OnPreDealDamage);
            else
                FireTrigger(PassiveSkillTrigger.OnPreReceiveDamage);

            FireTrigger(PassiveSkillTrigger.OnPrePursuitDamage);
            FireEnemyTrigger(PassiveSkillTrigger.OnPrePursuitDamage);

            if (context.nullifyPursuitDamage)
                context.pursuitDamage = 0;

            int totalDamage = context.finalDamage + context.pursuitDamage;

            FireTrigger(PassiveSkillTrigger.OnCriticalCheck);
            context.critRatePctAdd += context.GetBuff(CombatContext.CritRateBuffKey);

            if (context.critSuppressed)
            {
                context.isCritical = false;
                context.lastCritAddPct = 0f;
            }
            else
            {
                float critAdd = System.Math.Max(0f,
                    critBaseRate
                    + context.critRatePctAdd
                    + MetaProgression.MetaBuffApplicator.GetCritRatePctBonus());
                critAdd *= 1f + System.Math.Max(0f, context.hitCritRateMulAdd);

                context.hitIsFocused = false;
                if (context.IsRealHit && context.hitCount == 1 && !context.isRefireHit)
                {
                    var frun = GameLoop.GameManager.Instance?.Run;
                    var fitems = CombatSystem.CritCore.FocusOf(frun);
                    if (CombatSystem.CritCore.FocusCount(fitems) >= CombatSystem.CritCore.FocusNeedCount)
                    {
                        float bonus = Effects.QuickDrawArt.FocusRateBonus(context, frun, CombatSystem.CombatManager.Instance?.EnemyDownNow ?? false);
                        float fr = CombatSystem.CritCore.FocusedRate(critAdd, true, false, fitems, CombatSystem.CritCore.CritRelicCount(frun), bonus);
                        if (fr > 0f)
                        {
                            context.hitIsFocused = true;
                            critAdd = fr;
                        }
                    }
                }

                float critRate = CombatContext.ResolveCritRate(critAdd);
                if (context.hitIsFocused && critRate > CombatSystem.CritCore.FocusMaxRate)
                    critRate = CombatSystem.CritCore.FocusMaxRate;

                // 案 A (確定下限): 確率会心 (0 < critRate < 1) は非会心側で評価する。
                context.isCritical = !context.critSkipRoll && critRate >= 1f;
                context.lastCritAddPct = critAdd;
            }

            if (context.forceCritical || context.forceCritThisHit)
                context.isCritical = true;

            if (context.critToDamage && !context.isCritical && context.lastCritAddPct > 0f)
                context.AddOutgoingPct(System.Math.Min(1f, context.lastCritAddPct));

            if (context.isCritical && totalDamage > 0)
            {
                Effects.Crit.GainOnCrit(context);
                if (Effects.Crit.HitRenki(context) > 0 && CombatSystem.CritCore.CritRelicCount(GameLoop.GameManager.Instance?.Run) > 0)
                    context.criticalMultiplier += CombatSystem.CritCore.RenkiMulPer * Effects.Crit.HitRenki(context);
                Effects.Crit.Note(context);
                FireTrigger(PassiveSkillTrigger.OnCriticalDamage);
                float effCritMul = CombatSystem.CritCore.EffectiveMul(
                    context.criticalMultiplier,
                    context.EffectiveEnemyCritMultReduction,
                    context.lastCritAddPct,
                    context.critExcessDouble,
                    context.hitIsFocused);
                totalDamage = (int)(totalDamage * effCritMul);
                context.accumulatedValues[Keywords.Kw.LastCritMulKey] = effCritMul;
            }
            else if (totalDamage > 0 && context.nonCritOutgoingMultiplier > 0f)
            {
                totalDamage = (int)(totalDamage * (1f + context.nonCritOutgoingMultiplier));
            }

            if (!context.isCritical && totalDamage > 0 && context.GetAccumulated(Effects.PinpointEye.NonCritCutKey) > 0f)
                totalDamage = totalDamage * Effects.PinpointEye.NonCritKeepPct / 100;

            if (!context.isCritical && context.hitIsFocused)
            {
                if (totalDamage > 0) totalDamage = totalDamage * CombatSystem.CritCore.FocusMissKeepPct / 100;
                context.accumulatedValues[CombatSystem.CritCore.FocusMissVulnTurnKey] = context.currentTurn;
            }

            context.finalDamage = totalDamage;
            if (context.playerWonRoll)
                FireTrigger(PassiveSkillTrigger.OnPostDealDamage);
            else
                FireTrigger(PassiveSkillTrigger.OnPostReceiveDamage);

            if (context.fixedDamageMultiplier > 1f && context.fixedDamageToEnemy > 0)
                context.fixedDamageToEnemy = UnityEngine.Mathf.CeilToInt(context.fixedDamageToEnemy * context.fixedDamageMultiplier);

            return (totalDamage, context.fixedDamageToEnemy, context.isCritical);
        }

        /// <summary>プレビュー用の敵攻撃 ProcessDamage (attackerIsEnemy: true・会心なし・乱数なし・計装/ログなし)。</summary>
        internal int PreviewProcessEnemyDamage(int baseDamage, bool fireEnemyDealTriggers = true)
        {
            if (context == null) return System.Math.Max(0, baseDamage);

            context.baseDamage = baseDamage;
            context.finalDamage = baseDamage;
            context.pursuitDamage = 0;

            int dmgBonus = (int)context.GetBuff("damageBonus");
            context.finalDamage += dmgBonus;

            if (fireEnemyDealTriggers && context.finalDamage > 0)
                FireEnemyTrigger(PassiveSkillTrigger.OnPreDealDamage);

            FireTrigger(PassiveSkillTrigger.OnPreReceiveDamage);
            FireTrigger(PassiveSkillTrigger.OnPrePursuitDamage);

            if (context.nullifyPursuitDamage)
                context.pursuitDamage = 0;

            int totalDamage = context.finalDamage + context.pursuitDamage;
            context.isCritical = false;
            context.finalDamage = totalDamage;
            FireTrigger(PassiveSkillTrigger.OnPostReceiveDamage);
            return System.Math.Max(0, totalDamage);
        }

        // ===========================================================
        //  ユーティリティ
        // ===========================================================

        /// <summary>
        /// ダイス出目の合計を計算し、各種ダイス補正（enemyDiceDebuff /
        /// enemyDiceTotalBonus / bossDiceBonus）を適用する。
        /// OnPostRoll パッシブによる加算はここでは扱わない。
        /// </summary>
        private void RecomputeDiceTotals(int[] playerDice, int[] enemyDice)
        {
            context.playerDiceTotal = Sum(playerDice);
            context.enemyDiceTotal = Sum(enemyDice);
            context.rawEnemyDiceTotal = context.enemyDiceTotal;   // [計装] 加算前を控える

            // 瞬間研磨剤 (剣士スターター) は 2026-07-27 に「与ダメージ+150%」へ変更。
            // 旧実装は playerDiceTotal 加算だったが、相互攻撃モデル (ADR-0009) では
            // 自攻撃が playerAttackPower + 攻撃端子の出目合計 で決まるため一切効かなかった。
            // 消費点は CombatManager.ApplyWinDamageModifiers (outgoingDamageMultiplier) へ移設。

            context.enemyDiceTotal = EnemyDiceTotalFrom(context.enemyDiceTotal);
        }

        /// <summary>敵ダイスの素の合計 sum に、 **振る前から決まっている補正** (敵ダイスのデバフ・減算・星火燎原などの加算・ボス威風) を掛けた値。
        /// **式はここだけ** ── <see cref="RecomputeDiceTotals"/> と、 振り直しの判断の予告 (CombatManager.RerollPhase) の 2 か所が呼ぶ。
        /// 敵のパッシブのこのターンの上乗せ (OnPreRoll で積む enemyDiceTotalTurnBonus) もここで入る。</summary>
        public int EnemyDiceTotalFrom(int sum)
        {
            int total = sum;
            // 敵ダイスデバフ（正義への妄執など）
            int enemyDebuff = (int)context.GetBuff("enemyDiceDebuff");
            if (enemyDebuff > 0)
                total = System.Math.Max(0, total - enemyDebuff);

            // 沈黙の剣帯 等: 床なし減算（負値許容＝大差勝ち→基礎ダメ激増）
            if (context.enemyDiceTotalPenalty != 0)
                total -= context.enemyDiceTotalPenalty;
            // 敵スタンス（ADR-0005）の弱ロールは「面を縮めて実際に振る」方式（CombatManager の RollDice 時）。
            // ＝ここでの合計いじりは無し（事後倍率にしない方針）。

            // 星火燎原 等: 敵(ボス)ダイス合計への加算（勝敗判定前＝ロールを実際に押し上げる）
            if (context.enemyDiceTotalBonus > 0)
                total += context.enemyDiceTotalBonus;
            // ボス威風（別枠・固定）
            if (context.bossDiceBonus > 0)
                total += context.bossDiceBonus;
            // このターンだけの上乗せ (敵のパッシブが OnPreRoll で積む)。 減らす時 (サン・ジョルジュの第 1 形態) は 0 で止める
            int turnBonus = context.enemyDiceTotalTurnBonus;
            total = turnBonus < 0 ? System.Math.Max(0, total + turnBonus) : total + turnBonus;
            return total;
        }

        private void ApplyDiceOverrides(int[] enemyDice)
        {
            if (context.pendingDiceOverrides.Count == 0 || enemyDice == null || enemyDice.Length == 0)
                return;

            foreach (var req in context.pendingDiceOverrides)
            {
                int targetIndex = FindDiceIndex(enemyDice, req.target);
                if (targetIndex >= 0)
                {
                    enemyDice[targetIndex] = req.fixedValue;
                }
            }
            context.pendingDiceOverrides.Clear();
        }

        private int FindDiceIndex(int[] dice, DiceOverrideRequest.TargetDice target)
        {
            if (dice == null || dice.Length == 0) return -1;

            int resultIndex = 0;
            for (int i = 1; i < dice.Length; i++)
            {
                if (target == DiceOverrideRequest.TargetDice.Lowest && dice[i] < dice[resultIndex])
                    resultIndex = i;
                else if (target == DiceOverrideRequest.TargetDice.Highest && dice[i] > dice[resultIndex])
                    resultIndex = i;
            }
            return resultIndex;
        }

        private static int Sum(int[] arr)
        {
            if (arr == null) return 0;
            int total = 0;
            for (int i = 0; i < arr.Length; i++)
                total += arr[i];
            return total;
        }

        /// <summary>戦闘中かどうか</summary>
        public bool IsInCombat => context != null;

        void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        void OnApplicationQuit()
        {
            _shuttingDown = true;
        }
    }
}
