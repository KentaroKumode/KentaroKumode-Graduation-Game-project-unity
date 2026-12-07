using UnityEngine;
using EventSystem.TimedEffects;
using GameLoop;
using ItemSystem.PassiveSkills;

namespace ItemSystem.PassiveItems.Effects
{
    // 2026-07-18 死コード掃除: MemoryHourglass/ReapersBeads/StormCrest/SilentSwordbelt/FrenzyMedallion/
    //  SilentRobe/BlackSmokeTalisman/AzureEye/GuardianAngelBell の 9 effect を class ごと削除 (対応アイテム削除済み)

    /// <summary>黄金色の封蝋 (金・full-item-rework-ledger §⑨): 層に入るたび ゴールド +18。</summary>
    public class RoadMoneyBandEffect : ITimedEffect
    {
        private const int Gain = 18;
        public string Id => ItemIds.GoldWaxSeal;
        public TimedEffectTrigger Trigger => TimedEffectTrigger.OnFloorEnter;

        public void Apply(CombatContext ctx, RunState run, CombatSystem.CombatManager combat)
        {
            if (run == null) return;
            GameLoop.GoldIncome.Gain(run, Gain, ItemIds.GoldWaxSeal);
            if (Debug.unityLogger.logEnabled) Debug.Log($"[PassiveItem] 黄金色の封蝋: 層突入 ゴールド+{Gain} (所持 {run.coins})");
        }
    }
}
