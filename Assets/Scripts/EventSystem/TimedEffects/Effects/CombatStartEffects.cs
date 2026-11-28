using UnityEngine;
using GameLoop;
using ItemSystem.PassiveSkills;

namespace EventSystem.TimedEffects.Effects
{
    /// <summary>
    /// 解放者: 戦闘開始時、最大HPの10%分を上乗せして開始（実質一時的にHP+α）。
    /// </summary>
    public class LiberatorEffect : ITimedEffect
    {
        public string Id => "解放者";
        public TimedEffectTrigger Trigger => TimedEffectTrigger.CombatStart;

        public void Apply(CombatContext ctx, RunState run, CombatSystem.CombatManager combat)
        {
            if (combat == null) return;
            int bonus = Mathf.Max(1, Mathf.CeilToInt(combat.PlayerMaxHP * 0.1f));
            combat.GrantTemporaryHpBonus(bonus);
            if (Debug.unityLogger.logEnabled) Debug.Log($"[TimedEffect] 解放者: HP +{bonus}");
        }
    }

    /// <summary>
    /// 共助: 戦闘開始時、敵の最初の攻撃ダメージを半減するフラグを立てる。
    /// 実適用は CombatManager のダメージ計算で参照（ctx.halveFirstEnemyAttack）。
    /// </summary>
    public class MutualAidEffect : ITimedEffect
    {
        public string Id => "共助";
        public TimedEffectTrigger Trigger => TimedEffectTrigger.CombatStart;

        public void Apply(CombatContext ctx, RunState run, CombatSystem.CombatManager combat)
        {
            if (ctx == null) return;
            ctx.halveFirstEnemyAttack = true;
            Debug.Log("[TimedEffect] 共助: 敵の最初の攻撃を半減");
        }
    }

    /// <summary>
    /// 獣の絆: 戦闘開始時、被弾を1回無効化するチャージを与える。
    /// 実適用は CombatManager のダメージ計算（ctx.playerDamageNegateCharges）。
    /// </summary>
    public class BeastBondEffect : ITimedEffect
    {
        public string Id => "獣の絆";
        public TimedEffectTrigger Trigger => TimedEffectTrigger.CombatStart;

        public void Apply(CombatContext ctx, RunState run, CombatSystem.CombatManager combat)
        {
            if (ctx == null) return;
            ctx.playerDamageNegateCharges += 1;
            if (Debug.unityLogger.logEnabled) Debug.Log("[TimedEffect] 獣の絆: 被弾無効チャージ+1");
        }
    }

    /// <summary>
    /// 使命感（時限バフ）: カードに挿した出目を 1 つずつ +2。 次の 2 戦闘。 規則と数値の正本は <see cref="TimedDebuffRule"/>。
    /// <para>効果は端子の解決 (CombatSystem.TerminalCards.Resolve) が盤面 (TerminalEnv.cardDieBonus) を見て掛ける。
    /// ここの <see cref="Apply"/> は何もしない ── OnRoll に置くのは、 戦闘の終わりに 1 つ減らす扱い (〈罪悪感〉と同じ) に乗るため。</para>
    /// </summary>
    public class MissionEffect : ITimedEffect
    {
        public string Id => TimedDebuffRule.MissionName;
        public TimedEffectTrigger Trigger => TimedEffectTrigger.OnRoll;
        public void Apply(CombatContext ctx, RunState run, CombatSystem.CombatManager combat) { }
    }
}
