using UnityEngine;

namespace MetaProgression
{
    /// <summary>
    /// メタ進行のシングルトン。State の保持・購入処理・保存/ロードを担当。
    ///
    /// 整備盤 (2026-11-23・MetaBoard): トークンで盤のマスとパネルを買い切り、 パネルは無料で置き直す。
    ///   ・旧 58 段トラックの API (TryPurchase / NextLevel ほか) は 2026-11-13 に削除 (#132・読んでいたのは旧 SkillTreeView だけ)。
    /// </summary>
    public class MetaProgressManager : MonoBehaviour
    {
        private const string PrefsKey = "MetaProgressState_v1";
#if UNITY_EDITOR
        /// <summary>エディタ起動時にメタ進行を毎回初期化＋トークン 3000 付与するオプトイン鍵 (既定 false = 本番と同じロード経路)。</summary>
        public const string EditorResetMetaPrefsKey = "DiceBound_EditorResetMeta";
#endif

        private static MetaProgressManager _instance;
        private static bool _shuttingDown;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { _shuttingDown = false; _instance = null; }

        public static MetaProgressManager Instance
        {
            get
            {
                if (_shuttingDown) return null;
                if (_instance == null)
                {
                    var go = new GameObject("MetaProgressManager");
                    _instance = go.AddComponent<MetaProgressManager>();
                    if (Application.isPlaying) DontDestroyOnLoad(go);
                    else go.hideFlags = HideFlags.HideAndDontSave;
                }
                return _instance;
            }
        }

        public MetaProgressState State { get; private set; }

        /// <summary>今ある管理 (作らない・EditMode のテストで GameObject を作らないため)。</summary>
        public static MetaProgressManager Existing => _shuttingDown ? null : _instance;

        public System.Action OnStateChanged;

        void Awake()
        {
            if (_instance != null && _instance != this) { Destroy(gameObject); return; }
            _shuttingDown = false;
            _instance = this;
            Load();
        }

        void OnApplicationQuit() { _shuttingDown = true; Save(); }
        void OnDestroy() { if (_instance == this) _instance = null; }

        // ============================================================
        //  保存・ロード
        // ============================================================

        /// <summary>PlayerPrefs を <see cref="BackedPrefs"/> の置き場として渡す口。</summary>
        private sealed class PlayerPrefsStore : IPrefsStore
        {
            public static readonly PlayerPrefsStore I = new PlayerPrefsStore();
            public bool HasKey(string key) => PlayerPrefs.HasKey(key);
            public string GetString(string key) => PlayerPrefs.GetString(key, "");
            public void SetString(string key, string value) => PlayerPrefs.SetString(key, value);
            public void DeleteKey(string key) => PlayerPrefs.DeleteKey(key);
        }

        /// <summary>記録として読める JSON か (JsonUtility が例外を出さず、 null を返さない)。</summary>
        private static bool IsValidStateJson(string json)
        {
            try { return JsonUtility.FromJson<MetaProgressState>(json) != null; }
            catch (System.Exception ex)
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (!GameLoop.GameHooks.BotDriving) Debug.LogWarning($"[MetaProgress] IsValidStateJson 例外: {ex.Message}");
#else
                _ = ex;
#endif
                return false;
            }
        }

        /// <summary>直近の読み込みがどの経路を通ったか (G-25)。 画面への知らせは未実装 ── 出すならここを読む (Backup / CorruptReset の時)。</summary>
        public BackedPrefs.LoadSource LastLoadSource { get; private set; } = BackedPrefs.LoadSource.Empty;

        public void Save()
        {
            if (State == null) return;
            // 並列ワーカーは保存しない (PlayerPrefs は全プロセスで共有され、 次の測定へ状態が持ち込まれる・GameHooks の説明)
            if (GameLoop.GameHooks.MetaPersistenceDisabled) return;
            if (GameLoop.SaveGuard.Suppressed) return;      // 実機の確認中は書かない (手元の State はそのまま)
            var json = JsonUtility.ToJson(State);
#if UNITY_EDITOR
            if (UnityEditor.EditorPrefs.GetBool(EditorResetMetaPrefsKey, false))
                PlayerPrefs.SetString(PrefsKey, json);
            else
                BackedPrefs.Save(PlayerPrefsStore.I, PrefsKey, json, IsValidStateJson);
#else
            // 1 つ前の値を控え (鍵.bak) に残してから書く (G-25・BackedPrefs)。
            BackedPrefs.Save(PlayerPrefsStore.I, PrefsKey, json, IsValidStateJson);
#endif
            PlayerPrefs.Save();
        }

        public void Load()
        {
            // 並列ワーカーは PlayerPrefs を読まず、 まっさらな状態から始める (GameHooks.MetaPersistenceDisabled)
            if (GameLoop.GameHooks.MetaPersistenceDisabled)
            {
                State = new MetaProgressState();
                State.EnsurePanelInitialized();
                return;
            }
#if UNITY_EDITOR
            // オプトイン時のみエディタ起動ごとにメタ進行を初期化＋デバッグトークン 3000 付与 (既定 false = 本番と同じロード経路)。
            if (UnityEditor.EditorPrefs.GetBool(EditorResetMetaPrefsKey, false))
            {
                GameLoop.SaveGuard.DeleteKey(PrefsKey);
                State = new MetaProgressState();
                State.tokens = 3000;
                State.EnsurePanelInitialized();
                return;
            }
#endif
            // 鍵が無い = 初回 (空で始める・控えは見ない)。 鍵があるのに読めない = 壊れた値を退避して控えから・控えも駄目なら空で (G-25)。
            var src = BackedPrefs.Load(PlayerPrefsStore.I, PrefsKey, IsValidStateJson, out var json, out var note);
            LastLoadSource = src;
            State = null;
            if (json != null)
            {
                try { State = JsonUtility.FromJson<MetaProgressState>(json); }
                catch (System.Exception e) { Debug.LogError($"[MetaProgress] 確かめた値が読めない (起きないはず): {e.Message}"); }
            }
            if (State == null) State = new MetaProgressState();
            if (src == BackedPrefs.LoadSource.Backup) Debug.LogWarning($"[MetaProgress] {note}");
            else if (src == BackedPrefs.LoadSource.CorruptReset) Debug.LogError($"[MetaProgress] {note}");
            if (src == BackedPrefs.LoadSource.Backup || src == BackedPrefs.LoadSource.CorruptReset) GameLoop.SaveGuard.Save();   // 退避した値をディスクへ (SaveGuard の間は書かない)
            State.MigrateFromLegacyTrackIfNeeded();
            State.MigrateFromPointPanelIfNeeded();   // 旧い 24 点の整備パネルの分を全額返す (2026-11-20)
            State.MigrateToBoardIfNeeded();          // 旧い基礎整備・作戦の枠を全額返し、 遺物 10・素材 5 トークンに換える (2026-11-23)
            State.EnsurePanelInitialized();
        }

        public void ResetAll()
        {
            State = new MetaProgressState();
            // 控えも消す (残すと、 やり直した後に古い値が戻る道ができる)。 退避した壊れた値 (.corrupt) は残す。
            if (!GameLoop.SaveGuard.Suppressed) BackedPrefs.DeleteAll(PlayerPrefsStore.I, PrefsKey);
            OnStateChanged?.Invoke();
        }

        // ============================================================
        //  トークン
        // ============================================================

        public void AddTokens(int amount)
        {
            if (State == null || amount <= 0) return;
            State.tokens += amount;
            OnStateChanged?.Invoke();
            Save();
        }

        // ============================================================
        //  整備盤 (2026-11-23・docs/GAME.md §15-1・MetaBoard)
        // ============================================================

        /// <summary>マスを開くトークン (開けられなければ −1・<see cref="MetaBoard.OpenCost"/>)。</summary>
        public int CellOpenCost(int cell) => State == null ? -1 : MetaBoard.OpenCost(State.boardOpenMask, cell);

        /// <summary>マスを開く (中心 → 辺 → 角の順・開けた個数で値段が上がる)。</summary>
        public bool TryOpenCell(int cell)
        {
            int cost = CellOpenCost(cell);
            if (cost < 0) return false;
            return TrySpendBoard(cost, () => State.boardOpenMask |= 1 << cell, $"盤のマス {cell}");
        }

        /// <summary>パネルを買う (常設の物だけ・実績のパネルは実績で手に入る)。</summary>
        public bool TryBuyPanel(string id)
        {
            var d = MetaBoard.Get(id);
            if (State == null || d == null || d.FromAchievement || State.OwnsPanel(id)) return false;
            return TrySpendBoard(d.cost, () => State.GrantPanel(id), $"パネル {d.name}");
        }

        /// <summary>持っているパネルを置く・置き直す (無料)。</summary>
        public bool TryPlacePanel(BoardPlacement p)
        {
            if (State == null || !State.PlacePanel(p)) return false;
            Changed();
            Achievements.AchievementService.NoteBoardChanged(State);   // 実績〈一枚目〉
            return true;
        }

        /// <summary>パネルを盤から外す (無料)。</summary>
        public void RemovePanel(string id)
        {
            if (State == null) return;
            State.RemovePanel(id);
            Changed();
        }

        /// <summary>実績を解いた時: その実績のパネルを持たせる (AchievementService.Unlock が呼ぶ)。</summary>
        public void GrantAchievementPanels(string achievementId)
        {
            if (State == null) return;
            bool any = false;
            foreach (var d in MetaBoard.ForAchievement(achievementId))
                if (!State.OwnsPanel(d.id)) { State.GrantPanel(d.id); any = true; Debug.Log($"[MetaProgress] 実績 {achievementId} でパネル〈{d.name}〉を手に入れた"); }
            if (any) Changed();
        }

        private bool TrySpendBoard(int cost, System.Action apply, string what)
        {
            if (State == null || cost < 0 || State.tokens < cost) return false;
            State.tokens -= cost;
            apply();
            State.BoardChanged();
            Changed();
            Achievements.AchievementService.NoteBoardChanged(State);   // 盤の実績
            Debug.Log($"[MetaProgress] {what} を買った (-{cost}): {State.DescribeBoard()}");
            return true;
        }

        private void Changed() { OnStateChanged?.Invoke(); Save(); }

        // ============================================================
        //  挑戦 (docs/GAME.md §23-25)
        // ============================================================

        // [削除 2026-11-12] SetChallengeMax ── 挑戦の難易度を最大 / 0 にする口。 呼ぶ所が 0 件だった
        //   (AutoRunner は challengeDifficulty を直接書く)。
    }
}
