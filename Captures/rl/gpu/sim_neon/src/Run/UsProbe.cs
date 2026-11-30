// [F-run] 食い違いの調べ: 本物のランの 1 つのターンの配線の判断で、 候補ごとの本物の効用 (AutoRunner.EvalDeckWiring) を書き出す。
//   GPUSIM_USPROBE=<ラン番号>:<敵の id>:<ターン> の時だけ働く (RunRef.Record の輪から Tick を呼ぶ)。 GPU の側は CmbVerify の GPUSIM_CMB_US。
using System;
using System.Collections.Generic;
using System.Reflection;
using AutoTest;
using CombatSystem;

namespace GpuSim
{
    public static class UsProbe
    {
        static int _run = -2, _turn; static string _enemy;
        static Func<int[], MutualTurnTelegraph, WiringPlan> _mine, _orig;
        static AutoRunner _ar;
        const BindingFlags P = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        public static void Tick(AutoRunner ar, int runIdx)
        {
            if (_run == -2)
            {
                var e = Environment.GetEnvironmentVariable("GPUSIM_USPROBE");
                if (string.IsNullOrEmpty(e)) { _run = -1; return; }
                var p = e.Split(':'); _run = int.Parse(p[0]); _enemy = p[1]; _turn = int.Parse(p[2]);
            }
            if (_run < 0) return;
            _cur = runIdx; _ar = ar;
            var cm0 = CombatManager.Instance;
            if (cm0 != null && !_sub) { _sub = true; cm0.OnTurnEnd += _ => Wrap(); }   // 戦闘は 1 Tick の中で回る = 方策の差し替えはターンの終わりに
        }
        static bool _sub; static int _cur = -1;

        static void Wrap()
        {
            if (_cur != _run) return;
            var cm = CombatManager.Instance; var ar = _ar;
            if (cm == null || cm.WiringPolicy == null || ReferenceEquals(cm.WiringPolicy, _mine)) return;
            _ar = ar; _orig = cm.WiringPolicy;
            _mine = (rolls, tele) =>
            {
                var plan = _orig(rolls, tele);
                Console.WriteLine($"[usprobe] T{tele.turn} {cm.CurrentEnemy?.id}");
                if (tele.turn == _turn && cm.CurrentEnemy != null && cm.CurrentEnemy.id == _enemy) Dump(cm, rolls, tele, plan);
                return plan;
            };
            cm.WiringPolicy = _mine;
        }

        static void Dump(CombatManager cm, int[] rolls, MutualTurnTelegraph tele, WiringPlan plan)
        {
            var t = typeof(AutoRunner);
            var deck = (TerminalDeckState)typeof(CombatManager).GetField("_deck", P).GetValue(cm);
            var cands = TerminalWiring.Enumerate(deck.board, rolls.Length, deck.state);
            var prep = t.GetMethod("PrepareDeckEval", P); MethodInfo eval = null;
            foreach (var m in t.GetMethods(P)) if (m.Name == "EvalDeckWiring" && m.GetParameters().Length == 7) eval = m;
            var ev = prep.Invoke(_ar, new object[] { rolls, tele });
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"[usprobe] T{tele.turn} 出目 {string.Join(",", rolls)} 場 {string.Join(",", deck.board)} 選んだ {(plan.slots != null ? string.Join(",", plan.slots) : "-")}");
            for (int i = 0; i < cands.Count; i++)
            {
                var a = new object[] { ev, rolls, cands[i], null, null, null, null };
                float u = (float)eval.Invoke(_ar, a);
                sb.AppendLine($"  {i} [{string.Join(",", cands[i])}] = {u:R}");
            }
            System.IO.File.WriteAllText(System.IO.Path.Combine(Program.Work, $"usprobe_{_run}_T{tele.turn}.txt"), sb.ToString(), new System.Text.UTF8Encoding(false));
        }
    }
}
