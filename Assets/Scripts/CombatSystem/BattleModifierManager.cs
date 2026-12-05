using System.Collections.Generic;
using UnityEngine;
using ItemSystem.PassiveSkills;

namespace CombatSystem
{
    /// <summary>
    /// 戦場修飾子（Battle Modifier）マネージャー
    /// 
    /// 各戦闘開始時にランダムで1～2個の修飾子を選出し、
    /// CombatContextに適用する。修飾子は戦闘ルールを変化させる。
    /// 
    /// 修飾子一覧:
    /// - 豪雨(Downpour): 全ダイス最大値-2
    /// - 月蝕(LunarEclipse): 会心率+15%
    /// - 呪霧(CursedFog): scratchダメージ2倍
    /// - 血潮(BloodTide): 出血ダメージ2倍
    /// - 鉄壁(IronCurtain): 被ダメ上限5/ターン
    /// - 死闘(Deathmatch): 引き分けなし（同値はプレイヤー敗北）
    /// - 幸運(Fortune): 報酬2倍
    /// - 逆境(Adversity): 敵threat+3
    /// </summary>
    public class BattleModifierManager : MonoBehaviour
    {
        // ===== シングルトン (CLAUDE.md の規約: _shuttingDown + RuntimeInitializeOnLoadMethod・GameManager と同じ形) =====
        private static BattleModifierManager instance;
        private static bool _shuttingDown;

        /// <summary>ドメインリロード無効設定でも static を必ず初期状態へ戻す。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            _shuttingDown = false;
        }

        /// <summary>アプリ終了中は null を返す (終了中に新しい GameObject を作らない)。</summary>
        public static BattleModifierManager Instance
        {
            get
            {
                if (_shuttingDown) return null;
                if (instance == null)
                {
                    var go = new GameObject("[BattleModifierManager]");
                    instance = go.AddComponent<BattleModifierManager>();
                    DontDestroyOnLoad(go);
                }
                return instance;
            }
        }

        void Awake()
        {
            if (instance != null && instance != this) { Destroy(gameObject); return; }
            _shuttingDown = false;
            instance = this;
            DontDestroyOnLoad(gameObject);
        }

        void OnApplicationQuit() => _shuttingDown = true;

        /// <summary>
        /// 出血ダメージに対する修飾子効果を適用
        /// </summary>
        public static int ApplyBleedModifiers(CombatContext ctx, int baseBleed)
        {
            if (ctx == null) return baseBleed;

            // 血潮: 出血2倍
            if (ctx.HasModifier(BattleModifierId.BloodTide))
                baseBleed *= 2;

            return baseBleed;
        }

        void OnDestroy() { if (instance == this) instance = null; }
    }
}
