// [F-cmb] ランの中の戦闘の本物の側の付け札 (戦闘の頭の行・RunSt に無い物)。 RunRef.TagOf が呼ぶ。
//   戦闘の頭の行は StartCombatInternal の後 (RunCombatWithItems の前) に書かれるので、 ここで読む ctx の値は「本物の St の初めの値」。
using System;
using System.Linq;
using System.Reflection;
using System.Text;
using CombatSystem;
using GameLoop;
using ItemSystem.PassiveSkills;

namespace GpuSim
{
    public static class CmbRef
    {
        const BindingFlags P = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        static FieldInfo _dc;
        static bool _metaDumped;

        /// <summary>戦闘の頭の付け札 (key=value を ; で)。 enemy2 = 2 体目・seq = 戦闘の通番 (StartCombat の後の値)・storm = 嵐の段・in = 嵐の中。</summary>
        public static string StartTag(GameManager gm)
        {
            var cm = CombatManager.Instance; var ctx = PassiveSkillManager.Instance?.Context;
            if (cm == null || ctx == null) return "";
            if (!_metaDumped) { _metaDumped = true; MetaDump(); }
            _dc ??= typeof(CombatManager).GetField("playerDiceCount", P);
            var sb = new StringBuilder();
            var fm = gm.FreeMap;
            sb.Append($";enemy2={cm.SecondaryEnemy?.id ?? ""};seq={cm.RunCombatSequence};storm={(fm != null ? fm.StormPhase : 0)};in={(fm != null && fm.InStorm(fm.Me) ? 1 : 0)}");
            sb.Append($";sphp={cm.PlayerHP};spmax={cm.PlayerMaxHP};sehp={cm.EnemyHP};semax={cm.CurrentEnemy?.maxHP ?? 0};dc={_dc.GetValue(cm)};crit={BitConverter.SingleToInt32Bits(cm.PlayerCritBaseRate)}");
            sb.Append($";faces={(ctx.equippedDiceFaces != null ? string.Join(",", ctx.equippedDiceFaces) : "")};sh={ctx.consShield};shx={ctx.consShieldExpireTurn};dm={ctx.consDmgMultPct}/{ctx.consDmgMultTurnsLeft}");
            sb.Append($";arm={(ctx.polishArmed ? 1 : 0)}{(ctx.oathArmed ? 1 : 0)}{(ctx.oathBroken ? 1 : 0)}{(ctx.daggerArmed ? 1 : 0)};rk={ctx.rinkaiMeter};seal={ctx.sealedRoleMask};eb={ctx.enemyDiceTotalBonus};edef={ctx.enemyDefense};pdef={ctx.playerDefenseBase};pen={ctx.playerArmorPenBase}");
            sb.Append($";flee={(cm.FleeAllowed ? 1 : 0)};opener={Escalation.OpenerCutPct};chg={ctx.GetCharge()};kind={(int)ctx.currentEnemyKind}");
            return sb.ToString();
        }

        static readonly StringBuilder _tr = new StringBuilder();
        /// <summary>毎ターンの終わり (CombatManager.OnTurnEnd): ターン,自HP,敵HP,シールド,充電,会心の数え,切りの数え (CmbVerify が GPU の毎ターンと比べる)。</summary>
        public static void NoteTurn()
        {
            var cm = CombatManager.Instance; var ctx = PassiveSkillManager.Instance?.Context; if (cm == null || ctx == null) return;
            int crit = 0, shuf = 0; var rs = GameRng.CaptureState();
            for (int i = 0; i < rs.counterKeys.Count; i++) { if (rs.counterKeys[i] == "PassiveSkillManager.2") crit = rs.counterValues[i]; if (rs.counterKeys[i] == "terminal.shuffle") shuf = rs.counterValues[i]; }
            _tr.Append(_tr.Length == 0 ? "" : "/").Append($"{ctx.currentTurn},{cm.PlayerHP},{cm.EnemyHP},{ctx.consShield},{ctx.GetCharge()},{crit},{shuf},{ctx.enemyDiceTotal},{ctx.blockSumThisTurn},{(int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.MutualKeys.EnemyAtk)},{(int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.MutualKeys.EnemyAtkPreDefense)},{(int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.MutualKeys.HpLossFromEnemy)},{ctx.healAppliedTotal}");
        }
        public static string TakeTurns() { var s = ";tr=" + _tr; _tr.Clear(); return s; }

        /// <summary>整備盤の効果のうち値が 0 でない物 (引数なしの静的な getter・1 回だけ出す)。</summary>
        static void MetaDump()
        {
            foreach (var t in new[] { typeof(MetaProgression.MetaBuffApplicator), typeof(MetaProgression.MetaDebuffApplicator) })
            {
                var l = t.GetMethods(BindingFlags.Static | BindingFlags.Public).Where(m => m.GetParameters().Length == 0 && m.Name.StartsWith("Get")
                            && (m.ReturnType == typeof(int) || m.ReturnType == typeof(float) || m.ReturnType == typeof(bool)))
                         .Select(m => { object v; try { v = m.Invoke(null, null); } catch { v = "?"; } return (m.Name, v); })
                         .Where(x => !(x.v is int i && i == 0) && !(x.v is float f && f == 0f) && !(x.v is bool b && !b) && !(x.Name.Contains("Mult") && x.v is float f1 && f1 == 1f))
                         .Select(x => $"{x.Name}={x.v}");
                Console.WriteLine($"[cmb] {t.Name} の 0 でない値: " + string.Join(" ", l));
            }
        }
    }
}
