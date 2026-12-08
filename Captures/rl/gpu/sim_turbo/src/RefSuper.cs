// 段取り 3: 本物の BOT (AutoRunner・Super) の配線の方策を、 本物の戦闘に差す口。 BOT のコードは変えない ──
// AutoRunner を部品として立て (Begin は呼ばない・バッチを始めないため)、 Begin が Super の時に立てる旗 (AutoRunner.cs:1943・1969) だけ同じ値を入れ、
// 戦闘の頭の数え直し (RunCombatWithItems の AutoRunner.Combat.cs:87-93) を同じ順で行い、 私的な DeckWiringPlanPolicy を委譲で差す。
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using AutoTest;
using CombatSystem;
using UnityEngine;

namespace GpuSim
{
    public static class RefSuper
    {
        static AutoRunner _ar;
        public static AutoRunner Runner => _ar;
        static Func<int[], MutualTurnTelegraph, WiringPlan> _policy;
        static MethodInfo _endMainCorr, _prepare, _eval;
        static Func<int[], MutualTurnTelegraph, int, int[]> _reroll;   // 第 4 波 (振り直し): 本物の Super の振り直しの方策 (AutoRunner.MutualRerollPolicy・AutoRunner.Combat.cs:88)
        static FieldInfo _fbDecided, _fbTurns, _fbKillTurns, _fbUnavoid, _fbPrevHp, _fbPrevExp;
        const BindingFlags P = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        /// <summary>1 ターンの配線の判断 (本物の BOT が返した物)。 cand = TerminalWiring.Enumerate の並びでの番号 / rank = 撃の順 (plugRank) を 4 bit ずつ。</summary>
        public struct Decision { public int turn, cand, nCand, rank; public int[] rolls, slots; }
        public static readonly List<Decision> Log = new List<Decision>();
        public static bool Dump;
        /// <summary>true = 判断ごとに候補ごとの本物の効用を UsLog に積む (GPU の効用とビットで比べる・重い)。</summary>
        public static bool CollectUs;
        public static readonly List<float[]> UsLog = new List<float[]>();
        public static readonly StringBuilder DumpText = new StringBuilder();

        public static void Init()
        {
            if (_ar != null) return;
            _ar = new GameObject("AutoRunner").AddComponent<AutoRunner>();   // Awake = BotHooks.Install (本物のバッチと同じ)
            _ar.autoStart = false;
            _ar.wiringSkill = AutoRunner.WiringSkill.Super;
            var v = _ar.v3;
            v.superDefense = true; v.superConsumables = true; v.superNav = true; v.macroPlan = true; v.phase3Ranked = true;
            _ar.FreeBlockRule = true;
            var t = typeof(AutoRunner);
            _policy = (Func<int[], MutualTurnTelegraph, WiringPlan>)Delegate.CreateDelegate(typeof(Func<int[], MutualTurnTelegraph, WiringPlan>), _ar,
                t.GetMethod("DeckWiringPlanPolicy", P));
            _endMainCorr = t.GetMethod("EndCombatMainCorr", P);
            _bestU = t.GetMethod("BestUtilityOf", P); _expU = t.GetMethod("ExpectedBestUtilityAfterReroll", P);
            _reroll = (Func<int[], MutualTurnTelegraph, int, int[]>)Delegate.CreateDelegate(typeof(Func<int[], MutualTurnTelegraph, int, int[]>), _ar, t.GetMethod("MutualRerollPolicy", P));
            _prepare = t.GetMethod("PrepareDeckEval", P);
            foreach (var m in t.GetMethods(P)) if (m.Name == "EvalDeckWiring" && m.GetParameters().Length == 7) _eval = m;
            _fbDecided = t.GetField("_fbDecided", P); _fbTurns = t.GetField("_fbTurns", P); _fbKillTurns = t.GetField("_fbKillTurns", P);
            _fbUnavoid = t.GetField("_fbUnavoidSeen", P); _fbPrevHp = t.GetField("_fbPrevHp", P); _fbPrevExp = t.GetField("_fbPrevExpTaken", P);
        }

        /// <summary>戦闘の頭: RunCombatWithItems (AutoRunner.Combat.cs:87-93) と同じ数え直しをして方策を差す。 第 4 波: 振り直しも本物の Super の方策 (NoReroll なら振らない)。</summary>
        public static void BeginCombat(CombatManager cm)
        {
            cm.WiringPolicy = Policy;
            KeyTurn = -1;
            cm.RerollPolicy = NoReroll ? (d, tl, n) => null : (Func<int[], MutualTurnTelegraph, int, int[]>)Reroll;
            _fbDecided.SetValue(_ar, 0); _fbTurns.SetValue(_ar, 0); _fbKillTurns.SetValue(_ar, 0);
            _endMainCorr.Invoke(_ar, null);
            _fbUnavoid.SetValue(_ar, false); _fbPrevHp.SetValue(_ar, -1); _fbPrevExp.SetValue(_ar, 0);
        }

        /// <summary>診断: 戦闘の間に一度でも 0 でなくなった欄 (名前 → 見た値の例)。</summary>
        public static bool CollectFields;
        public static readonly SortedDictionary<string, SortedSet<string>> Fields = new SortedDictionary<string, SortedSet<string>>();

        static void Collect(string prefix, object o)
        {
            foreach (var f in o.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                var val = f.GetValue(o); if (val == null) continue;
                var ft = f.FieldType; string key = prefix + f.Name;
                if (ft.IsValueType && !ft.IsPrimitive && !ft.IsEnum) { Collect(key + ".", val); continue; }
                string sv;
                if (ft.IsArray) { var parts = new List<string>(); foreach (var x in (Array)val) parts.Add(Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture)); sv = "[" + string.Join(",", parts) + "]"; }
                else if (ft.IsValueType && val.Equals(Activator.CreateInstance(ft))) continue;
                else sv = val is float fv ? fv.ToString("R") : Convert.ToString(val, System.Globalization.CultureInfo.InvariantCulture);
                if (!Fields.TryGetValue(key, out var set)) Fields[key] = set = new SortedSet<string>();
                if (set.Count < 12) set.Add(sv);
            }
        }

        /// <summary>第 4 波: true = 振り直さない (第 3 波までの突き合わせ・--noreroll)。</summary>
        public static bool NoReroll;
        /// <summary>[計装] 振り直しの方策を呼んだ回数 / 振ると答えた回数 / 大事なターン (keyTurn) に呼んだ回数。</summary>
        public static long RerollCalls, RerollYes, RerollKeyCalls, RerollKeyEvals;
        /// <summary>[--us] このターンの最後の大事なターンの効用 (float のビット)・そのターン。</summary>
        public static int KeyCur, KeyEv, KeyTurn;
        static MethodInfo _bestU, _expU;   // RerollKeyEvals = 大事なターンに期待値を出した回数 (BestUtilityOf + 振り直した後の期待値)

        static int[] Reroll(int[] dice, MutualTurnTelegraph tele, int nth)
        {
            RerollCalls++;
            if (tele.downNotches != null) throw new Exception("ダウンの目盛り (downNotches) は移していない (GPU の振り直しの方策は混乱ゲージだけ)");
            bool planDown = tele.downNotches != null || tele.downGaugeMax > 0;
            if (planDown && ((tele.enemyDown && !tele.enemyDownWeak) || (tele.turnsToHeavy == 0 && tele.downBreakNowKind == (int)DownKind.Big)))
            {
                RerollKeyCalls++;
                var ctx = ItemSystem.PassiveSkills.PassiveSkillManager.Instance.Context;
                var formed = new List<RoleKind>();
                YachtRoles.Evaluate(dice, ctx.playerDiceFaceIdx, ctx.equippedFaceTiers, formed);
                if (ctx.rerollsThisTurn < 2 && formed.Count == 0 && ctx.GetCharge() >= CombatManager.RerollCostNow(ctx, dice.Length, nth))
                {
                    RerollKeyEvals++;
                    if (CollectUs)   // [--us] 方策が比べた 2 つの効用 (BestUtilityOf・ExpectedBestUtilityAfterReroll) を本物の関数で出し直す (Snap 107・108 で GPU とビットで比べる)
                    {
                        var faces = ctx.equippedDiceFaces != null && ctx.equippedDiceFaces.Length > 0 ? ctx.equippedDiceFaces : new[] { 1, 2, 3, 4, 5, 6 };
                        KeyCur = BitConverter.SingleToInt32Bits((float)_bestU.Invoke(_ar, new object[] { dice, tele }));
                        KeyEv = BitConverter.SingleToInt32Bits((float)_expU.Invoke(_ar, new object[] { dice.Length, faces, tele }));
                        KeyTurn = tele.turn;
                    }
                }
            }
            var pick = _reroll(dice, tele, nth);
            if (pick != null && pick.Length > 0) RerollYes++;
            return pick;
        }

        static WiringPlan Policy(int[] rolls, MutualTurnTelegraph tele)
        {
            var deck = RefHarness.Deck;
            var cands = TerminalWiring.Enumerate(deck.board, rolls.Length, deck.state);
            if (Dump) DumpTurn(rolls, tele, cands);
            if (CollectFields)
            {
                var ev = _prepare.Invoke(_ar, new object[] { rolls, tele });
                Collect("st.", ev.GetType().GetField("st").GetValue(ev));
                Collect("env.", ev.GetType().GetField("env").GetValue(ev));
            }
            var plan = _policy(rolls, tele);
            if (Dump && Environment.GetEnvironmentVariable("GPUSIM_TACDUMP") == "1") { DumpText.AppendLine("(方策の後)"); DumpTurn(rolls, tele, TerminalWiring.Enumerate(deck.board, rolls.Length, deck.state)); }   // [F-tac] [診断]
            cands = TerminalWiring.Enumerate(deck.board, rolls.Length, deck.state);   // [F-tac] 方策の中の戦術の消耗品 (〈複製の水銀〉〈風替わりの羽根〉) が場を変える = 番号は方策の後の場で数える
            if (CollectUs)   // [rest-b] 方策の後で出す (方策の頭の PrepareSuperTurn が護符・回復を使って盤面を変える = 本物の判断はその後の盤面)
            {
                // 候補ごとの本物の効用 (EvalDeckWiring をそのまま呼ぶ・ChooseDeckWiring が重複の候補に写すのと同じ値)
                var ev = _prepare.Invoke(_ar, new object[] { rolls, tele });
                var us = new float[cands.Count];
                for (int i = 0; i < cands.Count; i++) us[i] = (float)_eval.Invoke(_ar, new object[] { ev, rolls, cands[i], null, null, null, null });
                UsLog.Add(us);
            }
            int idx = -1;
            if (plan.slots != null)
                for (int i = 0; i < cands.Count && idx < 0; i++)
                {
                    bool same = true;
                    for (int j = 0; j < rolls.Length; j++) if (cands[i][j] != plan.slots[j]) same = false;
                    if (same) idx = i;
                }
            int rank = 0;
            if (plan.plugRank != null) for (int j = 0; j < plan.plugRank.Length; j++) rank |= (plan.plugRank[j] & 15) << (4 * j);
            else rank = -1;
            if (plan.keep != null && AxDieTables.KindOf(AxDieTables.Die) != AxDie.K_Link) throw new Exception("手札の残す印が来た (BOT の既定は残さない・移していない)");   // [rest-c] 繋ぎの賽の印 (AddLinkDieKeep) は AxDie.LinkMark
            if (plan.targets != null && AxTerm.Mode == 0) throw new Exception("基本の札だけでは来ないはずの対象が来た");
            Log.Add(new Decision { turn = tele.turn, cand = idx, nCand = cands.Count, rank = rank, rolls = (int[])rolls.Clone(), slots = plan.slots });
            return plan;
        }

        /// <summary>診断: 効用の入力 (OptimalTurnState) の 0 でない欄と、 候補ごとの効用。</summary>
        static void DumpTurn(int[] rolls, MutualTurnTelegraph tele, List<int[]> cands)
        {
            var sb = DumpText;
            sb.Append("== T").Append(tele.turn).Append(" 出目 ").Append(string.Join(",", rolls)).Append(" 場 ").Append(string.Join(",", RefHarness.Deck.board)).AppendLine();
            sb.Append("  tele: ").AppendLine(NonDefault(tele));
            var ev = _prepare.Invoke(_ar, new object[] { rolls, tele });
            var st = ev.GetType().GetField("st").GetValue(ev);
            sb.Append("  st: ").AppendLine(NonDefault(st));
            sb.Append("  env: ").AppendLine(NonDefault(ev.GetType().GetField("env").GetValue(ev)));
            sb.Append("  us:");
            for (int i = 0; i < cands.Count; i++)
            {
                var args = new object[] { ev, rolls, cands[i], null, null, null, null };
                float u = (float)_eval.Invoke(_ar, args);
                sb.Append(' ').Append(i).Append('[').Append(string.Join(",", cands[i])).Append("]=").Append(u.ToString("R"));
                var oc = args[3]; if (oc != null) { var ot = oc.GetType(); sb.Append("(e").Append(ot.GetField("effDmg").GetValue(oc)).Append(",t").Append(ot.GetField("taken").GetValue(oc)).Append(')'); }   // 第 3 波: [診断] 与ダメと被ダメの見込み
            }
            sb.AppendLine();
        }

        static string NonDefault(object o)
        {
            var sb = new StringBuilder();
            foreach (var f in o.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                var val = f.GetValue(o);
                if (val == null) continue;
                var ft = f.FieldType;
                if (ft.IsValueType && !ft.IsPrimitive && !ft.IsEnum) { string inner = NonDefault(val); if (inner.Length > 0) sb.Append(f.Name).Append("{").Append(inner).Append("} "); continue; }
                if (ft.IsArray) { var a = (Array)val; var parts = new List<string>(); foreach (var x in a) parts.Add(Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture)); sb.Append(f.Name).Append("=[").Append(string.Join(",", parts)).Append("] "); continue; }
                if (ft.IsValueType && val.Equals(Activator.CreateInstance(ft))) continue;
                sb.Append(f.Name).Append('=').Append(val is float fv ? fv.ToString("R") : Convert.ToString(val, System.Globalization.CultureInfo.InvariantCulture)).Append(' ');
            }
            return sb.ToString();
        }
    }
}
