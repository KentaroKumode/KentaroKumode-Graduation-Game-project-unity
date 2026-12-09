using UnityEngine;

namespace MetaProgression
{
    /// <summary>
    /// トークン獲得式と各種獲得イベントの集約。
    /// 進行に比例した獲得（リセマラ無効化）:
    ///   floor   : フロア到達ごとに +10
    ///   node    : マップノード踏破ごとに +1
    ///   enemy   : 敵撃破ごとに +2
    ///   event   : イベント発見ごとに +3
    /// </summary>
    public static class MetaTokenEarner
    {
        public const int TokensPerFloor = 10;
        public const int TokensPerNode = 1;
        public const int TokensPerEnemy = 2;
        public const int TokensPerEvent = 3;

        private static int _fallbackRunEarnedTokens;

        /// <summary>現在のランで獲得したトークン累計（リザルト表示用・RunState.runEarnedTokens に永続化）。</summary>
        public static int RunEarnedTokens
        {
            get
            {
                var run = GameLoop.GameManager.Instance?.Run;
                return run != null ? run.runEarnedTokens : _fallbackRunEarnedTokens;
            }
        }

        /// <summary>新規ラン開始時に当ラン獲得トークン累計を 0 へ戻す。</summary>
        public static void ResetRunEarned()
        {
            _fallbackRunEarnedTokens = 0;
            var run = GameLoop.GameManager.Instance?.Run;
            if (run != null) run.runEarnedTokens = 0;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _fallbackRunEarnedTokens = 0;

        public static void OnFloorReached(int floor)
        {
            // フロア到達は currentFloor を渡すので、毎フロア +10 (ファーム層 = 0 は数えない・2026-11-05)
            if (floor < 1) return;
            Award(TokensPerFloor, $"フロア{floor}到達");
        }

        /// <summary>未訪問ノードの初回踏破時にのみ呼ぶ（訪問済みマスの往復による無限トークン稼ぎを防止）。</summary>
        public static void OnNodeVisited()
        {
            Award(TokensPerNode, "ノード踏破");
        }

        public static void OnEnemyDefeated()
        {
            Award(TokensPerEnemy, "敵撃破");
        }

        public static void OnEventEncountered()
        {
            Award(TokensPerEvent, "イベント発見");
        }

        private static void Award(int amount, string reason)
        {
            var mgr = MetaProgressManager.Instance;
            if (mgr == null || GameLoop.RunSpec.NoRewards) return;   // ラン指定の「報酬なし」(チュートリアル) はトークンも出さない
            var run = GameLoop.GameManager.Instance?.Run;
            if (run != null) run.runEarnedTokens += amount;
            else _fallbackRunEarnedTokens += amount;
            mgr.AddTokens(amount);
            Debug.Log($"[MetaToken] +{amount} ({reason})  累計={mgr.State.tokens}");
        }
    }
}
