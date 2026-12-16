using System.Collections.Generic;
using EventSystem.TimedEffects;
using GameLoop;
using ItemSystem.PassiveSkills;

namespace ItemSystem.PassiveItems
{
    /// <summary>
    /// 名前付き固有パッシブアイテムの効果適用オーケストレータ。
    /// CombatManager のフックから呼ばれ、Run.ownedPassiveItems を走査して該当する
    /// 永続効果を Apply する（チャージ消費なし）。
    /// </summary>
    public static class PassiveItemManager
    {
        public static void OnCombatStart(CombatContext ctx, RunState run, CombatSystem.CombatManager combat)
            => Apply(TimedEffectTrigger.CombatStart, ctx, run, combat);

        public static void OnRoll(CombatContext ctx, RunState run, CombatSystem.CombatManager combat)
            => Apply(TimedEffectTrigger.OnRoll, ctx, run, combat);

        public static void OnTurnEnd(CombatContext ctx, RunState run, CombatSystem.CombatManager combat)
            => Apply(TimedEffectTrigger.OnTurnEnd, ctx, run, combat);

        public static void OnCombatEnd(CombatContext ctx, RunState run, CombatSystem.CombatManager combat)
            => Apply(TimedEffectTrigger.CombatEnd, ctx, run, combat);

        public static void OnMapMove(RunState run)
            => Apply(TimedEffectTrigger.OnMapMove, null, run, null);

        public static void OnFloorEnter(RunState run)
            => Apply(TimedEffectTrigger.OnFloorEnter, null, run, null);

        private static void Apply(TimedEffectTrigger trigger, CombatContext ctx, RunState run,
            CombatSystem.CombatManager combat)
        {
            if (run == null || run.ownedPassiveItems == null) return;
            PassiveItemRegistry.EnsureInitialized();

            // 同じアイテムを複数所持している可能性に対応（List なので重複あり得る）
            // 効果はそのまま重複適用される（複数回 Apply）
            // 〈昇華〉済み永久パッシブ（グリッド外）も owned と同様に発動させる。
            ApplyList(run.ownedPassiveItems, trigger, ctx, run, combat);
            ApplyList(run.ascendedPassiveIds, trigger, ctx, run, combat);
        }

        private static void ApplyList(List<string> items, TimedEffectTrigger trigger, CombatContext ctx,
            RunState run, CombatSystem.CombatManager combat)
        {
            if (items == null) return;
            for (int i = 0; i < items.Count; i++)
            {
                string id = items[i];
                var effect = PassiveItemRegistry.Get(id);
                if (effect == null || effect.Trigger != trigger) continue;
                bool diagOn = !CombatSystem.CombatPreview.Active && CombatSystem.CombatDiag.DiagnosticsEnabled;
                var dsBefore = diagOn ? CombatSystem.DmgSourceDiag.Take(ctx) : default;
                // [計装 2026-11-05] ctx は戦闘の外 (層に入る時など) では null
                int hlFixed = diagOn && ctx != null ? ctx.fixedDamageToEnemy : 0;
                int hlPend = diagOn && ctx != null ? (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Keywords.Kw.PendingEnemyDamageKey) : 0;
                int ledHp = diagOn && ctx != null ? ctx.enemyCurrentHP : 0;   // [計装 2026-11-10]
                effect.Apply(ctx, run, combat);
                if (diagOn)
                {
                    if (ctx != null) CombatSystem.EnemyHpLedger.NoteCtxSource("品:" + id, ledHp, ctx.enemyCurrentHP);
                    CombatSystem.DmgSourceDiag.Attribute(id, dsBefore, ctx);
                    if (ctx != null)
                        CombatSystem.HpLossDiag.NoteSource(id, ctx.fixedDamageToEnemy - hlFixed,
                            (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Keywords.Kw.PendingEnemyDamageKey) - hlPend);
                }
            }
        }
    }
}
