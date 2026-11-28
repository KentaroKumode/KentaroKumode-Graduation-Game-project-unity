// 戦闘の規則 (手札の持ち越し・ボスのダウン) の検算。 python Tools/rules_check/run.py
using System;
using System.Collections.Generic;
using System.Linq;
using CombatSystem;
using ItemSystem.PassiveSkills.Effects;

static class T
{
    static int fails;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "OK   " : "FAIL ") + what); if (!ok) fails++; }

    /// <summary>2026-11-13 より前の DrawTurn の捨て方 (旧い規則の写し・SplitHand の旧い側と一致するかを見る)。</summary>
    static void OldSplit(List<string> hand0, List<string> board, int perm, bool[] stopped, string retained, List<string> keep, List<string> disc)
    {
        var hand = new List<string>(hand0);
        var held = new List<string>();
        if (stopped != null) for (int s = perm; s < board.Count && s < stopped.Length; s++) if (stopped[s]) held.Add(board[s]);
        foreach (var id in held) if (hand.Remove(id)) keep.Add(id);
        bool kept = false;
        foreach (var id in hand) { if (!kept && retained != null && id == retained) { kept = true; continue; } disc.Add(id); }
        if (kept) keep.Add(retained);
    }

    static TerminalOutcome Fired(params int[] slots) { var o = new TerminalOutcome(); o.fired.AddRange(slots); return o; }

    static int Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var names = new[] { TerminalIds.Attack, TerminalIds.Block, TerminalIds.Charge, TerminalIds.Igniter, TerminalIds.Detonator, TerminalIds.Retainer, TerminalIds.Fuse };

        // ---- 1. 旧い規則: SplitHand(carry=false) は旧い DrawTurn と全件一致 ----
        var rnd = new Random(7); int same = 0, N = 20000;
        for (int t = 0; t < N; t++)
        {
            int perm = rnd.Next(2); var board = new List<string>();
            for (int i = 0; i < perm; i++) board.Add(TerminalIds.Mains);
            int h = 1 + rnd.Next(7);
            for (int i = 0; i < h; i++) board.Add(names[rnd.Next(names.Length)]);
            var hand = board.Skip(perm).ToList();
            if (rnd.Next(3) == 0 && hand.Count > 0) hand.RemoveAt(rnd.Next(hand.Count));   // FinishTurn が使い捨てを外した
            bool[] st = rnd.Next(2) == 0 ? null : Enumerable.Range(0, board.Count).Select(_ => rnd.Next(4) == 0).ToArray();
            string ret = rnd.Next(2) == 0 ? null : names[rnd.Next(names.Length)];
            var k1 = new List<string>(); var d1 = new List<string>(); var k2 = new List<string>(); var d2 = new List<string>();
            OldSplit(hand, board, perm, st, ret, k1, d1);
            TerminalDeckState.SplitHand(hand, board, perm, st, ret, new List<string> { names[0] }, HandCarryMode.Off, k2, d2);
            if (k1.SequenceEqual(k2) && d1.SequenceEqual(d2)) same++;
        }
        Check(same == N, $"旧い規則の分け方が旧い DrawTurn と一致 ({same}/{N})");

        // ---- 2. 持ち越し: 挿した端子だけが捨て札へ・残りは順のまま ----
        {
            var board = new List<string> { TerminalIds.Mains, TerminalIds.Attack, TerminalIds.Block, TerminalIds.Attack, TerminalIds.Charge, TerminalIds.Fuse };
            var used = TerminalDeckState.UsedFromHand(board, 1, Fired(0, 1, 4));   // 常設 (0) は数えない
            Check(used.SequenceEqual(new[] { TerminalIds.Attack, TerminalIds.Charge }), "挿した端子の数え方 (常設は除く)");
            var hand = board.Skip(1).ToList(); var k = new List<string>(); var d = new List<string>();
            TerminalDeckState.SplitHand(hand, board, 1, null, TerminalIds.Fuse, used, HandCarryMode.All, k, d);
            Check(k.SequenceEqual(new[] { TerminalIds.Block, TerminalIds.Attack, TerminalIds.Fuse }) && d.SequenceEqual(new[] { TerminalIds.Attack, TerminalIds.Charge }),
                  "持ち越し: 挿さなかった 3 枚が残り、 挿した 2 枚が捨て札へ");
        }

        // ---- 3. 本体の山札で回す ----
        foreach (bool carry in new[] { false, true })
        {
            GameLoop.GameHooks.HandCarry = carry ? HandCarryMode.All : HandCarryMode.Off; GameLoop.GameRng.Reset();
            var dk = new TerminalDeckState();
            var deck = new List<string> { "攻撃", "攻撃", "防御", "防御", "充電", "牽制斬り", "小盾", "火薬樽", "片刃斬り", "雷溜め" };
            dk.BeginBattle(deck);
            bool ok = true; int carriedSum = 0;
            for (int turn = 1; turn <= 12; turn++)
            {
                dk.DrawTurn(TerminalCards.HandSize);
                if (dk.hand.Count != TerminalCards.HandSize) ok = false;
                int total = dk.draw.Count + dk.discard.Count + dk.hand.Count + dk.permanent.Count + dk.exiled.Count;
                if (total != deck.Count) ok = false;
                carriedSum += dk.LastCarriedCount;
                // 手札の先頭 2 枚を挿したことにする
                dk.FinishTurn(Fired(dk.permanent.Count, dk.permanent.Count + 1));
            }
            Check(ok, (carry ? "持ち越し" : "旧い規則") + ": 毎ターン手札 5 枚・端子の総数は変わらない");
            Check(carry ? carriedSum == 11 * 3 : carriedSum == 0, (carry ? "持ち越し" : "旧い規則") + $": 持ち越した枚数の合計 {carriedSum} (持ち越しは 2 ターン目から毎ターン 3 枚)");
        }
        {
            GameLoop.GameHooks.HandCarry = HandCarryMode.All;
            var dk = new TerminalDeckState();
            dk.BeginBattle(new List<string> { "攻撃", "攻撃", "防御", "防御", "充電", "牽制斬り", "小盾", "雷溜め" });
            dk.DrawTurn(TerminalCards.HandSize + 2);   // 〈先読み〉の分で 7 枚
            dk.FinishTurn(Fired(0));
            dk.DrawTurn(TerminalCards.HandSize);
            Check(dk.hand.Count == 6 && dk.LastDrawnCount == 0, $"規定の枚数を超えて残った手札は捨てない・引かない (手札 {dk.hand.Count}・引いた {dk.LastDrawnCount})");
            var rb = new List<string> { TerminalIds.Retainer, TerminalIds.Attack };
            var ro = TerminalCards.Resolve(rb, new[] { 0 }, new[] { 4 }, new TerminalEnv(), new TerminalBattleState());
            Check(ro.retainTarget == -1 && ro.recall && ro.blockAdd == 4, "持ち越しの規則の〈有効活用〉: 場の端子は対象に取らず、 出目をブロックに入れて捨て札から戻す");
            // 戻す 1 枚: 選んだ添字 / 選ばなければ最後に捨てた 1 枚 / 空なら効果なし
            var disc = new List<string> { "攻撃", "牽制斬り", "防御" };
            Check(TerminalDeckState.RecallPick(disc, 1) == "牽制斬り" && TerminalDeckState.RecallPick(disc, -1) == "防御" && TerminalDeckState.RecallPick(disc, 9) == "防御"
                  && TerminalDeckState.RecallPick(new List<string>(), 0) == null, "〈有効活用〉の戻す 1 枚の選び方");
            {
                var dk2 = new TerminalDeckState();
                dk2.BeginBattle(new List<string> { "攻撃", "攻撃", "防御", "防御", "充電", "牽制斬り", "小盾", "雷溜め", "片刃斬り", "包帯", "受け流し" });
                dk2.DrawTurn(TerminalCards.HandSize);
                dk2.FinishTurn(Fired(0, 1, 2));
                dk2.DrawTurn(TerminalCards.HandSize);          // 3 枚が捨て札へ
                string want = dk2.discard[0];
                int discBefore = dk2.discard.Count;
                dk2.recallNext = TerminalDeckState.RecallPick(dk2.discard, 0);
                dk2.FinishTurn(Fired(0));
                dk2.DrawTurn(TerminalCards.HandSize);
                Check(dk2.hand.Count == TerminalCards.HandSize && dk2.hand.Contains(want) && dk2.LastDrawnCount == 0 && dk2.discard.Count == discBefore,
                      $"戻した端子は手札の枚数に数える (引いた {dk2.LastDrawnCount} 枚・捨て札 {discBefore}→{dk2.discard.Count})");
                var keep = new List<string> { "a", "b", "c", "d", "e" }; var d3 = new List<string> { "x" };
                Check(!TerminalDeckState.ApplyRecall("x", keep, d3, 5) && d3.Count == 1 && keep.Count == 5, "手札が規定の枚数なら戻さない (上限を超えない)");
            }
            GameLoop.GameHooks.HandCarry = HandCarryMode.Off;
            Check(TerminalCards.Resolve(rb, new[] { 0 }, new[] { 4 }, new TerminalEnv(), new TerminalBattleState()).retainTarget == 1,
                  "旧い規則では〈有効活用〉が空けた端子を残す");
            GameLoop.GameHooks.HandCarry = HandCarryMode.All;
        }

        // ---- 3b. 手札の規則 Pick (残す印) ----
        {
            // 何も残さない Pick は Off と同じ: 同じ山札を同じ順で回し、 毎ターンの手札・捨て札・乱数の回数が一致する
            string Run(HandCarryMode mode, bool markFirstUnplugged, out int shuffles, out int keptTotal)
            {
                GameLoop.GameHooks.HandCarry = mode; GameLoop.GameRng.Reset();
                var dk = new TerminalDeckState();
                var deck = new List<string> { "攻撃", "攻撃", "防御", "防御", "充電", "牽制斬り", "小盾", "火薬樽", "片刃斬り", "雷溜め", "包帯" };
                dk.BeginBattle(deck);
                var log = new System.Text.StringBuilder(); keptTotal = 0; bool ok = true;
                for (int turn = 1; turn <= 15; turn++)
                {
                    dk.DrawTurn(TerminalCards.HandSize);
                    if (dk.hand.Count != TerminalCards.HandSize) ok = false;
                    if (dk.draw.Count + dk.discard.Count + dk.hand.Count + dk.permanent.Count + dk.exiled.Count != deck.Count) ok = false;
                    keptTotal += dk.LastKept.Count;
                    log.Append(string.Join(",", dk.hand)).Append('/').Append(string.Join(",", dk.discard)).Append(';');
                    var o = Fired(dk.permanent.Count, dk.permanent.Count + 1);   // 手札の先頭 2 枚を挿した
                    if (markFirstUnplugged)
                    {
                        var marks = new bool[dk.board.Count]; marks[dk.permanent.Count + 2] = true;
                        dk.keepNext.AddRange(TerminalDeckState.KeepFromMarks(dk.board, dk.permanent.Count, o, marks));
                    }
                    dk.FinishTurn(o);
                }
                shuffles = GameLoop.GameRng.Count("terminal.shuffle");
                return ok ? log.ToString() : "NG";
            }
            string a = Run(HandCarryMode.Off, false, out int shA, out _);
            string b = Run(HandCarryMode.Pick, false, out int shB, out _);
            Check(a != "NG" && a == b && shA == shB, $"Pick で何も残さない時は Off と同じ (手札・捨て札・切る乱数 {shA}/{shB} 回)");
            string c = Run(HandCarryMode.Pick, true, out _, out int kept);
            Check(c != "NG" && kept == 14, $"Pick: 印を付けた端子だけ残る (2 ターン目から毎ターン 1 枚・計 {kept})・手札 5 枚と端子の総数は保たれる");
            // 挿した端子・止まった端子には印が付いても残さない
            var bd = new List<string> { "攻撃", "防御", "充電" };
            var o2 = Fired(0); o2.stopped = new[] { false, true, false };
            var km = TerminalDeckState.KeepFromMarks(bd, 0, o2, new[] { true, true, true });
            Check(km.Count == 1 && km[0] == "充電", "挿した端子・止まった端子には残す印が効かない");
            // 〈有効活用〉と重なった時: 印で残した分が先・手札が規定の枚数に満ちたら戻さない
            GameLoop.GameHooks.HandCarry = HandCarryMode.Pick;
            var keep = new List<string> { "攻撃", "防御", "充電", "牽制斬り" }; var disc = new List<string> { "小盾", "雷溜め" };
            bool r1 = TerminalDeckState.ApplyRecall("雷溜め", keep, disc, 5);
            bool r2 = TerminalDeckState.ApplyRecall("小盾", keep, disc, 5);
            Check(r1 && !r2 && keep.Count == 5 && disc.Count == 1, "印で残した分の後に〈有効活用〉・手札は規定の枚数を超えない");
            GameLoop.GameHooks.HandCarry = HandCarryMode.All;
        }

        // ---- 4. ボスのダウン ----
        {
            var n = new[] { 0.75f, 0.5f, 0.25f };
            Check(BossDown.NotchHp(1000, 0.75f) == 750 && BossDown.NotchHp(505, 0.66f) == 333, "目盛りの HP (切り捨て)");
            var st = new BossDownState(); st.Reset(n);
            Check(st.NoteTurnEnd(800, 1000) == 0 && !st.BeginTurn(), "目盛りの手前ではダウンしない");
            Check(st.NoteTurnEnd(750, 1000) == 1 && st.BeginTurn() && st.pending == 0, "ちょうど目盛りで割れ、 次のターンがダウン");
            Check(st.NoteTurnEnd(700, 1000) == 0 && !st.BeginTurn(), "割った目盛りはもう数えない");
            Check(st.NoteTurnEnd(200, 1000) == 2 && st.BeginTurn() && st.BeginTurn() && !st.BeginTurn(), "1 ターンで 2 つ割ると 2 ターン続けてダウン");
            var s2 = new BossDownState(); s2.Reset(n);
            s2.NoteTurnEnd(740, 1000); s2.BeginTurn();
            s2.NoteTurnEnd(490, 1000);
            Check(s2.BeginTurn(), "ダウン中に次の目盛りを割ると、 続けてもう 1 ターン");
            Check(s2.NoteTurnEnd(0, 1000) == 0, "倒れたターンは数えない");
            Check(BossDown.NextTurnIsDown(n, 1000, 0, 0, 750) && !BossDown.NextTurnIsDown(n, 1000, 0, 0, 751) && BossDown.NextTurnIsDown(n, 1000, 1, 1, 740),
                  "次のターンがダウンかの判定 (BOT と本体の共通の関数)");
            Check(BossDown.ApplyTaken(10, true) == 20 && BossDown.ApplyTaken(7, true) == 14 && BossDown.ApplyTaken(7, false) == 7 && BossDown.ApplyTaken(0, true) == 0,
                  "受けるダメージ ×2.0 (切り捨て・2026-11-26 に 1.5 から)");
            var s3 = new BossDownState(); s3.Reset(null);
            Check(!s3.Enabled && s3.NoteTurnEnd(1, 1000) == 0 && !s3.BeginTurn(), "目盛りの無い敵はダウンしない");
        }

        // ---- 4c. 割る時を選ぶ規則 (2026-11-26・DownCancelRule.Timed・BossDown.Classify) ----
        {
            var T = DownCancelRule.Timed;
            // 引数は「山場まで何ターンか」(大技・構え・予兆・−1 = 持たない)
            Check(BossDown.Classify(T, false, false, 0, -1, -1) == DownKind.Big, "山場のターンに来た通常攻撃の分 = 大ダウン");
            Check(BossDown.Classify(T, true, false, 0, -1, -1) == DownKind.Resisted, "山場のターンに来たひびの分 = 無効");
            Check(BossDown.Classify(T, false, false, 1, -1, -1) == DownKind.Resisted && BossDown.Classify(T, true, false, 1, -1, -1) == DownKind.Resisted,
                  "チャージのターンに来た分 = 溜め中は怯まない (無効)");
            Check(BossDown.Classify(T, false, false, 2, -1, -1) == DownKind.Stagger && BossDown.Classify(T, true, false, 3, -1, -1) == DownKind.Stagger,
                  "小技のターンに来た分 = よろめき (通常攻撃でもひびでも)");
            Check(BossDown.Classify(T, false, false, -1, -1, -1) == DownKind.Big && BossDown.Classify(T, true, false, -1, -1, -1) == DownKind.Stagger,
                  "周期を持たない敵は今までどおり (ダウン・ひびはよろめき)");
            Check(BossDown.Classify(T, false, true, 2, -1, -1) == DownKind.Big, "延長の分は大ダウンのまま");
            Check(BossDown.Classify(T, false, false, 3, 0, -1) == DownKind.Big && BossDown.Classify(T, false, false, 3, 1, -1) == DownKind.Resisted,
                  "構えの周期も同じ数え方");
            Check(BossDown.Classify(DownCancelRule.ChargeOrHeavy, false, false, 1, -1, -1) == DownKind.Big
                  && BossDown.Classify(DownCancelRule.ChargeOrHeavy, true, false, 0, -1, -1) == DownKind.Stagger, "旧い規則は種類がひびかどうかだけ");
            Check(BossDown.CancelsCycle(T, 0, -1, -1) && !BossDown.CancelsCycle(T, 1, -1, -1) && !BossDown.CancelsCycle(T, 2, -1, -1),
                  "新しい規則で周期を頭に戻すのは山場のターンだけ");

            // まとめて割る: 1 ターンだけ・数を持つ
            var n = new[] { 0.75f, 0.5f, 0.25f };
            var m = new BossDownState(); m.Reset(n, merge: true);
            Check(m.NoteMainHit(200, 1000, 50, 5, out _, out _) == 3 && m.pending == 1 && m.BeginTurn() && m.countNow == 3 && !m.BeginTurn(),
                  "まとめて 3 つ割ってもダウンは 1 ターン (数は 3)");
            var m2 = new BossDownState(); m2.Reset(n, merge: true);
            m2.NoteMainHit(740, 1000, 50, 5, out _, out _);
            m2.NoteTurnEndCracks(490, 1000, 5, 0, true, out _);   // 同じターンのひび (猶予 0 = すぐ割れる)
            Check(m2.pending == 1 && m2.BeginTurn() && m2.countNow == 2 && !m2.downWeakNow, "同じターンの通常攻撃とひびは 1 つのダウン (通常攻撃の分があれば弱くない)");
            var m3 = new BossDownState(); m3.Reset(n, merge: true);
            m3.NoteMainHit(740, 1000, 50, 5, out _, out _); m3.BeginTurn();
            m3.NoteMainHit(490, 1000, 50, 6, out _, out _);
            Check(m3.pending == 1 && m3.BeginTurn() && m3.countNow == 1, "別のターンに割った分は別のダウン");
            var old = new BossDownState(); old.Reset(n);
            Check(old.NoteMainHit(200, 1000, 50, 5, out _, out _) == 3 && old.pending == 3, "まとめない (旧い規則) は割った数だけターンが続く");

            // 倍率: 1 つ ×1.5・2 つ ×2.0 (切り捨て)
            BossDown.ExtraNotchesNow = 0; BossDown.TakenBonusPctNow = 0;
            bool one = BossDown.ApplyTaken(10, true) == 20;
            BossDown.ExtraNotchesNow = 1; bool two = BossDown.ApplyTaken(10, true) == 25;
            BossDown.ExtraNotchesNow = 2; bool three = BossDown.ApplyTaken(10, true) == 30 && BossDown.ApplyTaken(10, false) == 10;
            BossDown.ExtraNotchesNow = 0;
            Check(one && two && three, "まとめて割った分の倍率 (×2.0 から +0.5 ずつ・よろめきには付かない)");

            // 延長 (〈柱折りの発破筒〉) は延長の印つきで前に入る
            var x = new BossDownState(); x.Reset(n, merge: true); x.ResetBuffs();
            x.NoteMainHit(740, 1000, 50, 5, out _, out _); x.ExtendNext(); x.BeginTurn();
            x.TakeBuffs(out _, out _, out bool ext);
            Check(ext && x.pending == 1 && x.PendingHeadExt, "延長の分は印つきで次に入る");
        }

        // ---- 4d. 割った瞬間に効く規則 (2026-11-26・DownCancelRule.Instant・GAME.md §23-36) ----
        {
            Check(BossDown.ClassifyInstant(0, -1, -1) == DownKind.Big, "大技のターンに割る = 大技を止めて次のターンは大ダウン");
            Check(BossDown.ClassifyInstant(1, -1, -1) == DownKind.Resisted, "チャージのターンに割る = 溜め中は怯まない");
            Check(BossDown.ClassifyInstant(2, -1, -1) == DownKind.Stagger && BossDown.ClassifyInstant(4, -1, -1) == DownKind.Stagger, "小技のターンに割る = よろめき (このターンの行動だけ)");
            Check(BossDown.ClassifyInstant(-1, -1, -1) == DownKind.Big, "周期を持たない敵は大ダウン");
            Check(BossDown.IsTimedFamily(DownCancelRule.Instant) && BossDown.Classify(DownCancelRule.Instant, true, false, 0, -1, -1) == DownKind.Resisted
                  && BossDown.Classify(DownCancelRule.Instant, true, false, 1, -1, -1) == DownKind.Resisted && BossDown.Classify(DownCancelRule.Instant, true, false, 2, -1, -1) == DownKind.Stagger,
                  "ひびは次のターンによろめき (大技・チャージのターンなら無効)");
            var n = new[] { 0.75f, 0.5f, 0.25f };
            var a = new BossDownState(); a.Reset(n, merge: true);
            int d = a.BreakByMainHit(400, 1000, 50, 5, out _, out _);
            a.PushBig(d, true);
            Check(d == 2 && a.pending == 1 && a.resetCycleNext && a.BeginTurn() && a.extNow && a.countNow == 2 && !a.interruptNow,
                  "大技を止めたら次のターンに大ダウン (まとめて 2 つ・周期を戻す印・行動キャンセルの印は次のターンで消える)");
            var b = new BossDownState(); b.Reset(n, merge: true);
            Check(b.BreakByMainHit(700, 1000, 50, 5, out _, out _) == 1 && b.pending == 0, "割っただけでは待ちに積まない (よろめき・無効は次のターンに何も残さない)");
        }

        // ---- 4b. 博士の「止まらない時計」(2026-11-13): ヴェスカの各段に目盛り 0.80 を 1 つ足す ----
        //   段ごとの目盛りと 0.80 は BossParams (UnityEngine 依存でここではコンパイルしない) の写し。 BossParams.DownNotches(id, true) は
        //   ヴェスカの段でだけ BossDown.WithExtraNotch(表の値, VescaClockNotch) を返し、 ダウンを止めた口 (bossDown=False) では表の値が null。
        //   「時計あり」= 秘宝〈止まらない時計〉を持っている (VescaClock.Held = ownedPassiveItems・2026-11-13 にフラグから秘宝へ)。
        //   持ち方 (items.json・除外の集合) の検算は Tools/event_branch_check の「時計:」の行。
        {
            const float clock = 0.80f;
            var stages = new[] { ("p1", new[] { 0.60f }), ("p2", new[] { 0.50f }), ("p3", new[] { 0.40f }), ("最終", new[] { 0.50f }) };
            const int maxHp = 2000;
            foreach (var (name, baseN) in stages)
            {
                var withClock = BossDown.WithExtraNotch(baseN, clock);
                Check(withClock.Length == baseN.Length + 1 && withClock[0] == clock && withClock[1] == baseN[0] && baseN.Length == 1 && baseN[0] != clock,
                      $"時計あり {name}: 目盛りが 1 つ増え、 80% が先頭 (大きい順)・元の表は書き換えない");
                // 時計あり: 80% を下回ったターンの次のターンにダウン
                var a = new BossDownState(); a.Reset(withClock);
                bool before = a.NoteTurnEnd(BossDown.NotchHp(maxHp, clock) + 1, maxHp) == 0 && !a.BeginTurn();
                bool hit = a.NoteTurnEnd(BossDown.NotchHp(maxHp, clock) - 1, maxHp) == 1 && a.BeginTurn() && a.pending == 0;
                bool next = a.NoteTurnEnd(BossDown.NotchHp(maxHp, baseN[0]), maxHp) == 1 && a.BeginTurn();
                Check(before && hit && next, $"時計あり {name}: 80% の手前ではダウンせず・下回った次のターンにダウン・元の目盛りでももう一度ダウン");
                // 時計なし: 今までと同じ (80% を下回ってもダウンしない・元の目盛りで 1 回)
                var b = new BossDownState(); b.Reset(baseN);
                Check(b.NoteTurnEnd(BossDown.NotchHp(maxHp, clock) - 1, maxHp) == 0 && !b.BeginTurn()
                      && b.NoteTurnEnd(BossDown.NotchHp(maxHp, baseN[0]), maxHp) == 1 && b.BeginTurn() && b.notches.Length == 1,
                      $"時計なし {name}: 今までと同じ (80% では何も起きない)");
            }
            // bossDown=False (目盛りの表が null): 時計があっても何も足さない
            var off = BossDown.WithExtraNotch(null, clock);
            var c = new BossDownState(); c.Reset(off);
            Check(off == null && !c.Enabled && c.NoteTurnEnd(1, maxHp) == 0 && !c.BeginTurn(), "bossDown=False: 時計があっても目盛りは生えず、 ダウンしない");
            // 足す位置: 大きい順を保つ (途中・末尾)
            var mid = BossDown.WithExtraNotch(new[] { 0.9f, 0.5f }, clock);
            var tail = BossDown.WithExtraNotch(new[] { 0.9f, 0.85f }, clock);
            Check(mid.Length == 3 && mid[0] == 0.9f && mid[1] == clock && mid[2] == 0.5f && tail[2] == clock, "足す目盛りは大きい順の位置に入る");
        }

        // ---- 5. 端子の旧 id (対応表は 2026-11-14 に削除): 旧い名前は無い端子・山札から外れる ----
        {
            var deckOld = new List<string> { "攻撃", "保持器", "防御" };
            int dropped = TerminalCards.DropUnknownIds(deckOld);
            var deckNow = TerminalCards.StartingDeck(); deckNow.Add(TerminalIds.Retainer);
            int keptNow = deckNow.Count;
            Check(TerminalCards.Get("保持器") == null && TerminalCards.Get(TerminalIds.Retainer) != null
                  && dropped == 1 && deckOld.Count == 2 && deckOld[0] == "攻撃" && deckOld[1] == "防御"
                  && TerminalCards.DropUnknownIds(deckNow) == 0 && deckNow.Count == keptNow,
                  "旧 id「保持器」は無い端子 (解決しない)。 山札から外れ、 今の id だけの山札は変わらない");
        }

        // ---- 6. 〈剥ぎ取り〉は攻撃の端子 (2026-11-13・ユーザーの決定) ----
        //   撃破のボーナスを配る所 (CombatManager.FinishTerminalTurn / GrantTerminalKillBonus) は UnityEngine 依存でここでは動かせない。
        //   ここで見るのは、 その判定が読む値 (発動・攻撃の個数) が〈賞金狩り〉ほか 3 つと同じになること。
        {
            var sd = TerminalCards.Get(TerminalIds.Stripper);
            Check(sd != null && sd.kind == TerminalKind.Attack && sd.rare && !sd.disposable && sd.cond == TerminalCond.None
                  && sd.description.StartsWith("出目を攻撃に。") && sd.description.Contains(TerminalCards.StripperChoices + " つ増える"),
                  "〈剥ぎ取り〉: 攻撃の種類・レア・条件なし・説明文は「出目を攻撃に。…」");
            var b = new List<string> { TerminalIds.Stripper, TerminalIds.LootBox, TerminalIds.Block };
            var o1 = TerminalCards.Resolve(b, new[] { 0, -1, 2 }, new[] { 5, 3, 4 }, new TerminalEnv(), new TerminalBattleState());
            Check(o1.attackAdd == 5 && o1.attackDice == 1 && o1.supportDice == 0 && o1.kindOfDie[0] == DiceTerminal.Attack && o1.Fired(b, TerminalIds.Stripper),
                  $"挿すと出目が攻撃になる (攻撃 {o1.attackAdd}・攻撃の個数 {o1.attackDice})");
            var o2 = TerminalCards.Resolve(b, new[] { 1, -1, 2 }, new[] { 5, 3, 4 }, new TerminalEnv(), new TerminalBattleState());
            Check(o1.attackDice > 0 && o2.attackDice > 0 && o2.Fired(b, TerminalIds.LootBox),
                  "撃破のボーナスを主攻撃で配る条件 (発動・攻撃の個数 > 0) が〈賞金狩り〉と同じ");
            var o3 = TerminalCards.Resolve(b, new[] { -1, -1, 2 }, new[] { 5, 3, 4 }, new TerminalEnv(), new TerminalBattleState());
            Check(!o3.Fired(b, TerminalIds.Stripper) && o3.attackDice == 0, "挿さなければ発動しない (撃破のボーナスの印が立たない = 選択肢は増えない)");
            var bt = new List<string> { TerminalIds.Stripper, TerminalIds.Transformer };
            var o4 = TerminalCards.Resolve(bt, new[] { 0, 1 }, new[] { 4, 2 }, new TerminalEnv(), new TerminalBattleState());
            Check(o4.attackAdd == 8, $"〈剛腕〉が攻撃の端子として 2 倍にする (攻撃 {o4.attackAdd})");
            Check(TerminalCards.StripperChoices == 1, "倒すと増える選択肢の数は 1");
        }

        // ---- 7. 使い捨て (2026-11-14・作者の決定): 使った戦闘の間は山札に戻らず、 次の戦闘ではまた山札にある (〈応急箱〉も同じ) ----
        {
            GameLoop.GameHooks.HandCarry = HandCarryMode.Pick; GameLoop.GameRng.Reset();   // 既定の手札の規則 (上の項目が切り替えたまま)
            var once = TerminalCards.All.Where(d => d.disposable).Select(d => d.id).ToList();
            Check(TerminalCards.All.All(d => !TerminalCards.LeavesRunDeck(d)),
                  "既定では、 使ってランの山札から抜ける端子は無い (使い捨て " + once.Count + " 種: " + string.Join("・", once) + ")");
            var runDeck = new List<string> { TerminalIds.FirstAid, TerminalIds.Attack, TerminalIds.Block, TerminalIds.Attack, TerminalIds.Block, TerminalIds.Charge, TerminalIds.Attack };
            var dk = new TerminalDeckState();
            dk.BeginBattle(runDeck);
            bool used = false, cameBack = false;
            for (int t = 0; t < 12; t++)
            {
                dk.DrawTurn(TerminalCards.HandSize);
                if (used && dk.board.Contains(TerminalIds.FirstAid)) cameBack = true;
                int fa = dk.board.IndexOf(TerminalIds.FirstAid);
                var w = new int[] { -1, -1, -1 };
                if (fa >= 0 && !used) w[0] = fa;
                var o = TerminalCards.Resolve(dk.board, w, new[] { 3, 2, 1 }, new TerminalEnv { hp = 10, maxHp = 50 }, dk.state);
                if (fa >= 0 && !used) used = o.Fired(dk.board, TerminalIds.FirstAid) && o.heal == 3 * TerminalCards.FirstAidMul;
                dk.FinishTurn(o);
            }
            Check(used && !cameBack && dk.exiled.Contains(TerminalIds.FirstAid) && !dk.draw.Contains(TerminalIds.FirstAid) && !dk.discard.Contains(TerminalIds.FirstAid),
                  "〈応急箱〉: 使った戦闘の間は山札・捨て札・手札に戻らない");
            Check(runDeck.Count == 7 && runDeck.Contains(TerminalIds.FirstAid), "〈応急箱〉: ランの山札からは抜けない");
            dk.BeginBattle(runDeck);
            Check(dk.draw.Contains(TerminalIds.FirstAid) && dk.exiled.Count == 0, "〈応急箱〉: 次の戦闘ではまた山札にある");
            Check(!TerminalCards.Get(TerminalIds.FirstAid).description.Contains("抜ける"), "〈応急箱〉の説明文に「ランの山札から抜ける」が無い");
        }

        // ---- 8. 〈影写し〉(2026-11-14): 写しは次のターンの手札に入る (引く 5 枚とは別・次のターンは 1 枚多い) ----
        {
            GameLoop.GameHooks.HandCarry = HandCarryMode.Pick; GameLoop.GameRng.Reset();   // 既定の手札の規則 (上の項目が切り替えたまま)
            var runDeck = new List<string> { TerminalIds.Copier, TerminalIds.Igniter, TerminalIds.Attack, TerminalIds.Block, TerminalIds.Charge,
                                             TerminalIds.Attack, TerminalIds.Block };
            var dk = new TerminalDeckState();
            dk.BeginBattle(runDeck);
            bool done = false;
            for (int t = 0; t < 20 && !done; t++)
            {
                dk.DrawTurn(TerminalCards.HandSize);
                int cp = dk.board.IndexOf(TerminalIds.Copier);
                int tg = dk.board.IndexOf(TerminalIds.Igniter);
                if (cp < 0 || tg < 0) { dk.FinishTurn(TerminalCards.Resolve(dk.board, new[] { -1, -1, -1 }, new[] { 1, 2, 3 }, new TerminalEnv(), dk.state)); continue; }
                var want = new int[dk.board.Count]; for (int i = 0; i < want.Length; i++) want[i] = -1; want[cp] = tg;
                var o = TerminalCards.Resolve(dk.board, new[] { cp, -1, -1 }, new[] { 4, 2, 3 }, new TerminalEnv(), dk.state, want);
                Check(o.Fired(dk.board, TerminalIds.Copier) && o.copyTarget == tg, "〈影写し〉が選んだ対象 (〈牽制斬り〉) を写す");
                int discBefore = dk.discard.Count;
                dk.FinishTurn(o);
                Check(dk.discard.Count == discBefore && dk.copyNext == TerminalIds.Igniter, "写しは捨て札へ入らず、 次のターンの手札へ控える");
                dk.DrawTurn(TerminalCards.HandSize);
                Check(dk.hand.Count == TerminalCards.HandSize + 1 && dk.LastDrawnCount == TerminalCards.HandSize && dk.hand[dk.hand.Count - 1] == TerminalIds.Igniter
                      && dk.copyNext == null,
                      $"次のターンは 5 枚引いたうえで写しが 1 枚足される (手札 {dk.hand.Count} 枚・引いた {dk.LastDrawnCount} 枚・最後 〈{dk.hand[dk.hand.Count - 1]}〉)");
                int igBefore = dk.hand.Count(x => x == TerminalIds.Igniter);
                dk.FinishTurn(TerminalCards.Resolve(dk.board, new[] { -1, -1, -1 }, new[] { 1, 2, 3 }, new TerminalEnv(), dk.state));
                dk.DrawTurn(TerminalCards.HandSize);
                Check(dk.hand.Count == TerminalCards.HandSize, "使わなければ、 その次のターンはほかの手札と同じに捨て札へ (手札は 5 枚に戻る)");
                int total = dk.draw.Count(x => x == TerminalIds.Igniter) + dk.discard.Count(x => x == TerminalIds.Igniter) + dk.hand.Count(x => x == TerminalIds.Igniter);
                Check(total == 2 && igBefore >= 1, $"写しはこの戦闘の山札に残る (〈牽制斬り〉が山・捨て札・手札に {total} 枚)");
                dk.BeginBattle(runDeck);
                Check(dk.draw.Count(x => x == TerminalIds.Igniter) == 1 && dk.copyNext == null, "戦闘が終われば写しは消える (次の戦闘の山札は元のまま)");
                done = true;
            }
            Check(done, "〈影写し〉と〈牽制斬り〉が同じ手札に来た");
            Check(!TerminalCards.Get(TerminalIds.Copier).description.Contains("山札に加える") && TerminalCards.Get(TerminalIds.Copier).description.Contains("次のターンの手札"),
                  "〈影写し〉の説明文は「次のターンの手札に加える」");
        }

        // ---- 9. 〈火葬の剣〉(2026-11-14・作者の決定): 出目 ×2 を攻撃に・空けた手札の端子を 1 枚この戦闘から外す・候補 0 では不発で消費しない ----
        {
            GameLoop.GameHooks.HandCarry = HandCarryMode.Pick; GameLoop.GameRng.Reset();
            var bd = TerminalCards.Get(TerminalIds.BurnOut);
            Check(bd != null && bd.kind == TerminalKind.Attack && bd.disposable && !bd.rare && TerminalCards.BurnOutMul == 2
                  && bd.description == "出目 ×2 を攻撃に。挿さずに空けた手札のカードを 1 枚、この戦闘から外す。",
                  "〈火葬の剣〉: 攻撃の種類・使い捨て・コモン・説明文");
            var env = new TerminalEnv();
            // 挿すと出目 ×2 が攻撃に入り、 選んだ空けた端子が外れる
            var b = new List<string> { TerminalIds.BurnOut, TerminalIds.Charge, TerminalIds.Block };
            var o = TerminalCards.Resolve(b, new[] { 0, 2, -1 }, new[] { 5, 3, 1 }, env, new TerminalBattleState(), new[] { 1, -1, -1 });
            Check(o.Fired(b, TerminalIds.BurnOut) && o.attackAdd == 10 && o.attackDice == 1 && o.supportDice == 0 && o.burnTarget == 1 && o.kindOfDie[0] == DiceTerminal.Attack,
                  $"出目 5 → 攻撃 {o.attackAdd} (×2)・攻撃の個数 {o.attackDice}・外す 〈{(o.burnTarget >= 0 ? b[o.burnTarget] : "-")}〉");
            // 山札で: 外した端子と〈火葬の剣〉はこの戦闘から外れ、 次の戦闘では両方戻る
            var dk = new TerminalDeckState();
            var runDeck = new List<string> { TerminalIds.BurnOut, TerminalIds.Charge, TerminalIds.Block };
            dk.BeginBattle(runDeck);
            dk.DrawTurn(TerminalCards.HandSize);
            int bs = dk.board.IndexOf(TerminalIds.BurnOut), cs = dk.board.IndexOf(TerminalIds.Charge), ks = dk.board.IndexOf(TerminalIds.Block);
            var want = new int[dk.board.Count]; for (int i = 0; i < want.Length; i++) want[i] = -1; want[bs] = cs;
            var od = TerminalCards.Resolve(dk.board, new[] { bs, ks, -1 }, new[] { 4, 2, 6 }, env, dk.state, want);
            dk.FinishTurn(od);
            Check(od.attackAdd == 8 && dk.exiled.Contains(TerminalIds.BurnOut) && dk.exiled.Contains(TerminalIds.Charge) && !dk.hand.Contains(TerminalIds.Charge),
                  "対象の端子と〈火葬の剣〉がこの戦闘から外れる");
            dk.DrawTurn(TerminalCards.HandSize);
            Check(!dk.board.Contains(TerminalIds.Charge) && !dk.board.Contains(TerminalIds.BurnOut), "この戦闘の次のターンには出てこない");
            dk.BeginBattle(runDeck);
            Check(dk.draw.Count == 3 && dk.exiled.Count == 0, "次の戦闘では両方とも山札にある");
            // 候補 0: 外す端子が無いターンは不発 (出目を外す・攻撃にならない・使い捨てを消費しない)
            var b0 = new List<string> { TerminalIds.BurnOut, TerminalIds.Attack };
            var o0 = TerminalCards.Resolve(b0, new[] { 0, 1, -1 }, new[] { 5, 3, 1 }, env, new TerminalBattleState());
            Check(!o0.Fired(b0, TerminalIds.BurnOut) && o0.slotOfDie[0] == -1 && o0.attackAdd == 3 && o0.attackDice == 1 && o0.burnTarget == -1,
                  $"候補 0 では不発 (出目は外れる・攻撃は〈攻撃〉の 3 だけ = {o0.attackAdd})");
            var dk0 = new TerminalDeckState();
            dk0.BeginBattle(new List<string> { TerminalIds.BurnOut, TerminalIds.Attack });
            dk0.DrawTurn(TerminalCards.HandSize);
            int b0s = dk0.board.IndexOf(TerminalIds.BurnOut), a0s = dk0.board.IndexOf(TerminalIds.Attack);
            var w0 = new int[] { b0s, a0s, -1 };
            var od0 = TerminalCards.Resolve(dk0.board, w0, new[] { 5, 3, 1 }, env, dk0.state);
            dk0.FinishTurn(od0);
            Check(!dk0.exiled.Contains(TerminalIds.BurnOut) && dk0.exiled.Count == 0, "不発の時は使い捨てを消費しない (この戦闘から外れない)");
            // 常設・止まった端子は候補にならない (今の IsCandidate のまま)
            var bp = new List<string> { TerminalIds.Mains, TerminalIds.BurnOut };
            var op = TerminalCards.Resolve(bp, new[] { 1, -1, -1 }, new[] { 4, 1, 1 }, env, new TerminalBattleState());
            Check(!op.Fired(bp, TerminalIds.BurnOut) && op.attackAdd == 0, "常設 (〈千刃〉) しか空いていなければ不発");
            var stS = new TerminalBattleState { stopped = new[] { false, true } };
            var bst = new List<string> { TerminalIds.BurnOut, TerminalIds.Charge };
            var ost = TerminalCards.Resolve(bst, new[] { 0, -1, -1 }, new[] { 4, 1, 1 }, env, stS);
            Check(!ost.Fired(bst, TerminalIds.BurnOut), "止まった端子しか空いていなければ不発");
            // ほかの「倍にする」端子との重なり (出目 4 を〈火葬の剣〉に・空けた〈充電〉を外す)
            int Atk(List<string> bb, int[] w, int[] dice) => TerminalCards.Resolve(bb, w, dice, env, new TerminalBattleState()).attackAdd;
            int alone = Atk(new List<string> { TerminalIds.BurnOut, TerminalIds.Charge }, new[] { 0, -1, -1 }, new[] { 4, 1, 1 });
            int tf = Atk(new List<string> { TerminalIds.BurnOut, TerminalIds.Transformer, TerminalIds.Charge }, new[] { 0, 1, -1 }, new[] { 4, 2, 1 });
            int db = Atk(new List<string> { TerminalIds.BurnOut, TerminalIds.Doubler, TerminalIds.Charge }, new[] { 0, 1, -1 }, new[] { 4, 6, 1 });
            int both = Atk(new List<string> { TerminalIds.BurnOut, TerminalIds.Doubler, TerminalIds.Transformer, TerminalIds.Charge }, new[] { 0, 1, 2 }, new[] { 4, 6, 2 });
            int gr = Atk(new List<string> { TerminalIds.BurnOut, TerminalIds.Grinder, TerminalIds.Charge }, new[] { 0, 1, -1 }, new[] { 4, 2, 1 });
            var dbo = TerminalCards.Resolve(new List<string> { TerminalIds.BurnOut, TerminalIds.Doubler, TerminalIds.Charge, TerminalIds.Block }, new[] { 0, 1, -1 }, new[] { 4, 6, 1 }, env, new TerminalBattleState());
            Check(alone == 8 && tf == 12 && db == 16 && both == 24 && gr == 12 && dbo.burnTarget == 2,
                  $"重なり (出目 4): 単独 {alone} / +〈剛腕〉 {tf} / +〈残響〉 {db} (外すのは 1 枚 = 〈{(dbo.burnTarget >= 0 ? "充電" : "-")}〉) / +両方 {both} / +〈号令の剣〉(出目 2 を挿す・他の出目 +1 → (4+1)×2 + 2) {gr}");
        }

        // ---- 10. #141 BOT のダウンの狙いと残す印 (AutoTest.DownKeepRules は本物をコンパイル) ----
        {
            // 10a. 残した端子は次のターンに引く枚数を減らす (本体の DrawTurn: 手札が規定の枚数になるまでしか引かない)
            GameLoop.GameHooks.HandCarry = HandCarryMode.Pick; GameLoop.GameRng.Reset();
            var dk = new TerminalDeckState();
            var runDeck = new List<string>();
            for (int i = 0; i < 4; i++) { runDeck.Add(TerminalIds.Attack); runDeck.Add(TerminalIds.Block); runDeck.Add(TerminalIds.Charge); }
            dk.BeginBattle(runDeck);
            dk.DrawTurn(TerminalCards.HandSize);
            var o = TerminalCards.Resolve(dk.board, new[] { 0, -1, -1 }, new[] { 3, 1, 1 }, new TerminalEnv(), dk.state);
            var marks = new bool[dk.board.Count]; marks[1] = marks[2] = true;
            dk.keepNext.AddRange(TerminalDeckState.KeepFromMarks(dk.board, dk.permanent.Count, o, marks));
            dk.FinishTurn(o);
            dk.DrawTurn(TerminalCards.HandSize);
            Check(dk.LastKept.Count == 2 && dk.LastDrawnCount == TerminalCards.HandSize - 2 && dk.hand.Count == TerminalCards.HandSize,
                  $"残す印で 2 枚残すと、 次のターンに新しく引くのは {dk.LastDrawnCount} 枚 (手札 {dk.hand.Count} 枚)");

            // 10b. 旧い規則 (downCancelRule = Always・どのダウンでも起点が戻る) の待つ得の式 = シミュレーションの平均 (戦闘の終わりを周期の中で一様と見る)。 旧い周期の規則の写し
            const int P = 3; const float H = 2.0f, W = 0.7f, B = 10f;
            float F(int c) => c > 0 && c % P == 0 ? H * B : W * B;      // 周期の c ターン目の攻撃
            foreach (int c1 in new[] { 1, 2, 3 })                         // 次のターン (T+1) の周期の位置
            {
                // 今割る: T+1 がダウン (0)・T+1+j は周期の j ターン目。 待つ: T+1 は c1・T+2 がダウン・T+2+j は j ターン目
                float Seq(bool hold, int j) => hold ? (j == 1 ? F(c1) : j == 2 ? 0f : F(j - 2)) : (j == 1 ? 0f : F(j - 1));
                double mean = 0;
                for (int nEnd = 2; nEnd <= P + 1; nEnd++)
                {
                    double a = 0, h = 0;
                    for (int j = 1; j <= nEnd; j++) { a += Seq(false, j); h += Seq(true, j); }
                    mean += a - h;
                }
                mean /= P;
                var cyc = new List<int>(); for (int j = 0; j < P; j++) cyc.Add((int)F(c1 + j));
                float g = AutoTest.DownKeepRules.HoldGain((int)F(c1), cyc, 1f);
                Check(Math.Abs(g - mean) < 1e-3, $"旧い規則 (Always) の待つ得の式 (次のターンが周期の {c1} ターン目) {g:0.00} = シミュレーションの平均 {mean:0.00}");
            }
            var cy = new List<int> { 7, 20, 7 };
            Check(AutoTest.DownKeepRules.HoldGain(7, cy, 0.2f) > 0f && AutoTest.DownKeepRules.HoldGain(20, new List<int> { 20, 7, 7 }, 0.2f) < 0f
                  && Math.Abs(AutoTest.DownKeepRules.HoldGain(7, cy, 0.2f) - 0.2f * (34f / 3f - 7f)) < 1e-4,
                  "旧い規則 (Always) の待つ得: 次のターンが溜めなら正・大技なら負・帳簿の割引を掛ける");
            Check(AutoTest.DownKeepRules.HoldEligible(true, 2, false, true, false, 760, 750, 30f)
                  && !AutoTest.DownKeepRules.HoldEligible(true, 1, false, true, false, 760, 750, 30f)      // 大技が次のターン = 今割れば重なる
                  && !AutoTest.DownKeepRules.HoldEligible(true, 2, false, false, false, 760, 750, 30f)     // 今割れる手が無い
                  && !AutoTest.DownKeepRules.HoldEligible(true, 2, false, true, true, 740, 750, 30f)       // この手は割る
                  && !AutoTest.DownKeepRules.HoldEligible(true, 2, false, true, false, 790, 750, 30f)      // 次のターンに割れる見込みが無い
                  && !AutoTest.DownKeepRules.HoldEligible(true, 2, true, true, false, 760, 750, 30f)       // 何もしなくても次はダウン
                  && !AutoTest.DownKeepRules.HoldEligible(false, 2, false, true, false, 760, 750, 30f),    // 大技の無い敵
                  "旧い規則 (Always) の待つ手の条件 (大技が 2 ターン後・今割れる手がある・この手は割らない・次のターンに割れる見込み)");

            // 10c. 残す印 Planned
            Check(AutoTest.DownKeepRules.BlockSlotsNeeded(20, 3.5f, 3) == 3 && AutoTest.DownKeepRules.BlockSlotsNeeded(6, 3.5f, 3) == 2
                  && AutoTest.DownKeepRules.BlockSlotsNeeded(0, 3.5f, 3) == 0, "大技の守りに要る口の数 (攻撃 ÷ 出目の平均・出目の数まで)");
            AutoTest.DownKeepRules.KeepCard C(int slot, TerminalKind kind, float worth, bool condFree = true, bool before = false, int cap = 1)
                => new AutoTest.DownKeepRules.KeepCard { slot = slot, kind = kind, worth = worth, condFree = condFree, keptBeforeUnused = before, capacity = cap };
            var R = AutoTest.DownKeepRules.KeepReason.None;
            var cards = new List<AutoTest.DownKeepRules.KeepCard>
                { C(1, TerminalKind.Attack, 1f), C(2, TerminalKind.Attack, 3f), C(3, TerminalKind.Block, 2f), C(4, TerminalKind.Attack, 2f, before: true), C(5, TerminalKind.Support, 3f) };
            var r1 = AutoTest.DownKeepRules.PlanKeep(cards, 3, true, false, 1, 0, 0, 1.5f, true);
            Check(r1[0] == AutoTest.DownKeepRules.KeepReason.DownAttack && r1[1] == AutoTest.DownKeepRules.KeepReason.DownAttack && r1[2] == R && r1[3] == R && r1[4] == R,
                  "次がダウン: 攻撃の端子を常設と合わせて出目の数まで (点の高い順)・前に残して使わなかった端子とほかの種類は残さない");
            var r2 = AutoTest.DownKeepRules.PlanKeep(cards, 3, false, true, 0, 0, 2, 1.5f, true);
            Check(r2[2] == AutoTest.DownKeepRules.KeepReason.HeavyBlock && r2[4] == AutoTest.DownKeepRules.KeepReason.Leftover && r2[1] == AutoTest.DownKeepRules.KeepReason.Leftover
                  && r2[0] == R && r2[3] == R,
                  "次が大技: 防御の端子 (常設と合わせて要る口まで) + 出目を挿し切って余った、 平均より点の高い端子 (残す口は出目の数まで)");
            var r3 = AutoTest.DownKeepRules.PlanKeep(cards, 3, false, false, 0, 0, 0, 1.5f, false);
            Check(r3.All(x => x == R), "当てが無い (ダウンでも大技でもなく、 出目が余っていた) なら何も残さない");
            var many = new List<AutoTest.DownKeepRules.KeepCard>();
            for (int i = 0; i < 6; i++) many.Add(C(i, TerminalKind.Support, 3f));
            many.Add(C(6, TerminalKind.Attack, 3f, condFree: false));
            var r4 = AutoTest.DownKeepRules.PlanKeep(many, 3, false, false, 0, 0, 0, 1.5f, true);
            Check(r4.Count(x => x != R) == 3 && r4[6] == R, "余った端子を残すのは出目の数まで・条件のある端子は残さない");

            // 10d. 〈有効活用〉の当て
            var kinds = new List<TerminalKind> { TerminalKind.Attack, TerminalKind.Block, TerminalKind.Support, TerminalKind.Block };
            var worths = new List<float> { 2f, 1f, 3f, 1f };
            Check(AutoTest.DownKeepRules.RecallIndex(kinds, worths, null) == 2 && AutoTest.DownKeepRules.RecallIndex(kinds, worths, TerminalKind.Attack) == 0
                  && AutoTest.DownKeepRules.RecallIndex(kinds, worths, TerminalKind.Block) == 3
                  && AutoTest.DownKeepRules.RecallIndex(kinds, worths, TerminalKind.Charge) == 2
                  && AutoTest.DownKeepRules.RecallIndex(new List<TerminalKind>(), new List<float>(), TerminalKind.Attack) == -1,
                  "〈有効活用〉: 当ての種類の中で点の最大 (同点は後に捨てた方)・無ければ全体で・当てが無ければ今までと同じ");
        }

        // 11. ダウンの大技の取り消し (2026-11-14・作者の決定): チャージか大技のターンに重なったダウンだけが大技を消し、 周期を頭に戻す
        {
            Check(!BossDown.CancelsCycle(DownCancelRule.ChargeOrHeavy, 2, -1, -1) && !BossDown.CancelsCycle(DownCancelRule.ChargeOrHeavy, 3, -1, -1)
                  && BossDown.CancelsCycle(DownCancelRule.ChargeOrHeavy, 1, -1, -1) && BossDown.CancelsCycle(DownCancelRule.ChargeOrHeavy, 0, -1, -1)
                  && !BossDown.CancelsCycle(DownCancelRule.ChargeOrHeavy, -1, -1, -1)
                  && BossDown.CancelsCycle(DownCancelRule.ChargeOrHeavy, 2, 1, -1) && BossDown.CancelsCycle(DownCancelRule.ChargeOrHeavy, -1, -1, 0)
                  && BossDown.CancelsCycle(DownCancelRule.Always, 2, -1, -1) && BossDown.CancelsCycle(DownCancelRule.Always, -1, -1, -1),
                  "取り消す条件: 小技のターン (大技まで 2 以上) は取り消さない・チャージ (1) と大技 (0) は取り消す・構えと予兆も同じ・Always はいつも");
            // 本体の進め方の写し (CombatManager.BeginBossDownTurn): ダウンのターンの頭に、 起点を動かす前の周期で判定し、 取り消すなら起点 = そのターン
            string Seq(int P, int n, int[] downs, DownCancelRule rule)
            {
                int off = 0; var r = new List<string>();
                for (int t = 1; t <= n; t++)
                {
                    int c = t - off;
                    if (downs.Contains(t)) { if (BossDown.CancelsCycle(rule, HeavyCycle.TurnsToHeavy(P, c), -1, -1)) off = t; r.Add("ダウン"); continue; }
                    r.Add(HeavyCycle.TurnsToHeavy(P, c) == 0 ? "大" : HeavyCycle.IsCharge(P, c) ? "チャージ" : "小");
                }
                return string.Join("|", r);
            }
            string a1 = Seq(4, 8, new[] { 2 }, DownCancelRule.ChargeOrHeavy);
            Check(a1 == "小|ダウン|チャージ|大|小|小|チャージ|大", "作者の例 (周期 4 = 小|小|チャージ|大): 1 ターン目に割る → " + a1 + " (次の小技だけ消え、 チャージ・大技は予定どおり)");
            string a2 = Seq(4, 8, new[] { 3 }, DownCancelRule.ChargeOrHeavy);
            Check(a2 == "小|小|ダウン|小|小|チャージ|大|小", "チャージのターンのダウン: 大技は消え、 周期は明けたターンから頭 → " + a2);
            string a3 = Seq(4, 8, new[] { 4 }, DownCancelRule.ChargeOrHeavy);
            Check(a3 == "小|小|チャージ|ダウン|小|小|チャージ|大", "大技のターンのダウン: 大技は消え、 周期は明けたターンから頭 → " + a3);
            string a4 = Seq(4, 9, new[] { 2, 3 }, DownCancelRule.ChargeOrHeavy);
            Check(a4 == "小|ダウン|ダウン|小|小|チャージ|大|小|小", "2 ターン続くダウンは 1 ターンずつ判定 (小技のダウンは周期そのまま・次のチャージのダウンで取り消し) → " + a4);
            string o1 = Seq(4, 8, new[] { 2 }, DownCancelRule.Always);
            Check(o1 == "小|ダウン|小|小|チャージ|大|小|小", "Always (旧い規則): どのダウンでも周期は頭から → " + o1);
            string p3 = Seq(3, 7, new[] { 1 }, DownCancelRule.ChargeOrHeavy);
            Check(p3 == "ダウン|チャージ|大|小|チャージ|大|小", "周期 3: 小技のターンのダウンは周期を動かさない → " + p3);

            // 周期の倍率: 小技 → チャージ (攻撃しない = 0) → 大技。 旧い値・旧い作り (チャージも攻撃) に戻すと旧い並び
            float[] F(int per, float hm, float lm, bool noAtk) => Enumerable.Range(1, per + 1).Select(c => HeavyCycle.Factor(per, c, hm, hm, lm, noAtk)).ToArray();
            // 2026-11-14 (作者の決定): データの既定の周期は 5 (小技・小技・小技・チャージ・大技)。 旧い値・旧い作りは周期 3
            var fn = F(5, 3.0f, 0.8f, true); var fo = F(3, 2.0f, 0.7f, false);
            Check(fn[0] == 0.8f && fn[1] == 0.8f && fn[2] == 0.8f && fn[3] == 0f && fn[4] == 3.0f && fn[5] == 0.8f,
                  $"新しい並び (データの既定 周期 5): 小技 ×{fn[0]} ×3・チャージ ×{fn[3]} (攻撃しない)・大技 ×{fn[4]}");
            Check(fo[0] == 0.7f && fo[1] == 0.7f && fo[2] == 2.0f, $"旧い値と旧い作り (周期 3): ×{fo[0]}・×{fo[1]}・×{fo[2]} (チャージも小技の倍率で攻撃)");
            Check(HeavyCycle.Factor(0, 2, 3f, 3f, 0.8f, true) == 1f && HeavyCycle.Factor(3, 0, 3f, 3f, 0.8f, true) == 0.8f && HeavyCycle.TurnsToHeavy(3, 0) == -1
                  && !HeavyCycle.IsCharge(1, 1) && HeavyCycle.Factor(1, 1, 3f, 3f, 0.8f, true) == 3f,
                  "大技の無い敵は 1・起点のターン (周期の 0 番目) は小技・周期 1 にはチャージが無い");

            // 新しい規則の待つ得 = シミュレーションの平均 (戦闘の終わりを周期の中で一様と見る)
            const int P = 3; const float Hh = 30f, Wl = 8f;
            float Base(int c) => HeavyCycle.TurnsToHeavy(P, c) == 0 ? Hh : HeavyCycle.IsCharge(P, c) ? 0f : Wl;
            foreach (int c1 in new[] { 1, 2, 3 })
            {
                // T+1 の周期の位置が c1 (起点 0 として T = c1 − 1)。 ダウン d の後の攻撃を本体の進め方で並べる
                float Sum(int d, int nEnd)
                {
                    int off = 0; float sum = 0f; int T0 = c1 - 1;
                    for (int t = T0 + 1; t <= T0 + nEnd; t++)
                    {
                        int c = t - off;
                        if (t == d) { if (BossDown.CancelsCycle(DownCancelRule.ChargeOrHeavy, HeavyCycle.TurnsToHeavy(P, c), -1, -1)) off = t; continue; }
                        sum += Base(c);
                    }
                    return sum;
                }
                double mean = 0;
                for (int nEnd = 12; nEnd < 12 + P; nEnd++) mean += Sum(c1, nEnd) - Sum(c1 + 1, nEnd);
                mean /= P;
                var cyc = new List<int>(); for (int j = 0; j < P; j++) cyc.Add((int)Base(c1 + j));
                float g = AutoTest.DownKeepRules.HoldGainChargeOrHeavy((int)Base(c1), (int)Base(c1 + 1), (int)Base(c1 + 2), cyc,
                                                                       HeavyCycle.IsCharge(P, c1), HeavyCycle.IsCharge(P, c1 + 1), 1f);
                Check(Math.Abs(g - mean) < 1e-3, $"新しい規則の待つ得 (次のターンが周期の {c1} ターン目) {g:0.00} = シミュレーションの平均 {mean:0.00}");
            }
            Check(AutoTest.DownKeepRules.HoldEligibleChargeOrHeavy(true, 2, false, true, false, 760, 750, 30f)
                  && AutoTest.DownKeepRules.HoldEligibleChargeOrHeavy(true, 1, false, true, false, 760, 750, 30f)
                  && !AutoTest.DownKeepRules.HoldEligibleChargeOrHeavy(true, 0, false, true, false, 760, 750, 30f)       // 次のターンが大技 = 待つとダウンは小技に落ちる
                  && !AutoTest.DownKeepRules.HoldEligibleChargeOrHeavy(true, 3, false, true, false, 760, 750, 30f)       // 待っても小技に落ちる
                  && !AutoTest.DownKeepRules.HoldEligibleChargeOrHeavy(true, 2, true, true, false, 760, 750, 30f)
                  && !AutoTest.DownKeepRules.HoldEligibleChargeOrHeavy(false, 2, false, true, false, 760, 750, 30f),
                  "新しい規則の待つ手の条件 (待つとダウンがチャージか大技に重なる = T+1 から見て大技まで 2 か 1)");
        }

        // 12. 灰燼の王の大技〈業火〉(2026-11-14・作者の決定): 周期は旧〈業火の予兆〉の数え方・1 ターン前はチャージ (攻撃しない)・業火 = 攻撃 ×2 + 烈炎 × 5 (軽減無視)・撃ったら烈炎 0
        {
            Escalation.HeavyCycleOffset = 0;
            Check(HeavyCycle.BlazeBurst(0, 5) == 0 && HeavyCycle.BlazeBurst(3, 5) == 15 && HeavyCycle.BlazeBurst(6, 5) == 30,
                  "業火の烈炎の分 = 烈炎の数 × 5 (0 / 3 / 6 → 0 / 15 / 30)");
            float heavyF = HeavyCycle.FactorAt(4, 0, 2.0f, 2.0f, 1.0f, true);
            int atk = 21;
            Check(heavyF == 2.0f && (int)(atk * heavyF) + HeavyCycle.BlazeBurst(3, 5) == 57,
                  $"業火のダメージ = 攻撃 ×2 + 烈炎 × 5 (攻撃 21・烈炎 3 → 42 + 15 = {(int)(atk * heavyF) + HeavyCycle.BlazeBurst(3, 5)})");
            Check(HeavyCycle.BlazeStacksAfter(6, true) == 0 && HeavyCycle.BlazeStacksAfter(6, false) == 6, "撃った後は烈炎 0・撃たなかった (ダウンで取り消し) 時は持ち越す");
            string Row(float r, int n)
            {
                var L = new List<string>();
                for (int t = 1; t <= n; t++)
                {
                    int to = EmberOmenTiming.TurnsToOmen(t, r);
                    float f = HeavyCycle.FactorAt(EmberOmenTiming.PeriodFor(r), to, 2.0f, 2.0f, 1.0f, true);
                    L.Add(to == 0 ? "業火" : f == 0f ? "チャージ" : "小");
                }
                return string.Join("|", L);
            }
            string hi = Row(0.8f, 9), lo = Row(0.5f, 7);
            Check(hi == "業火|小|小|チャージ|業火|小|小|チャージ|業火", "HP > 50%: 4 ターンごと (T1/5/9)・1 ターン前はチャージ (攻撃 0) → " + hi);
            Check(lo == "業火|小|チャージ|業火|小|チャージ|業火", "HP ≤ 50%: 3 ターンごと (T1/4/7) に加速 → " + lo);
            // ダウン: チャージ (T4) のダウンは業火を取り消し、 周期は明けたターンから頭 (次の業火は T8)。 小技 (T2) のダウンは周期そのまま (次の業火は T5)
            bool c4 = BossDown.CancelsCycle(DownCancelRule.ChargeOrHeavy, EmberOmenTiming.TurnsToOmen(4, 0.8f), -1, EmberOmenTiming.TurnsToOmen(4, 0.8f));
            bool c2 = BossDown.CancelsCycle(DownCancelRule.ChargeOrHeavy, EmberOmenTiming.TurnsToOmen(2, 0.8f), -1, EmberOmenTiming.TurnsToOmen(2, 0.8f));
            int next2 = EmberOmenTiming.NextOmen(2, 0.8f);
            Escalation.HeavyCycleOffset = 4;
            int next4 = EmberOmenTiming.NextOmen(4, 0.8f);
            bool t5 = EmberOmenTiming.IsOmen(5, 0.8f), t8 = EmberOmenTiming.IsOmen(8, 0.8f), ch7 = EmberOmenTiming.TurnsToOmen(7, 0.8f) == 1;
            Escalation.HeavyCycleOffset = 0;
            Check(c4 && !c2 && next2 == 5 && next4 == 8 && !t5 && t8 && ch7,
                  "王のダウン: チャージのターンのダウンは業火を取り消して T8 へ (T7 がチャージ)・小技のダウンは周期そのまま (T5)");
        }

        // 13. 大技の周期の口 (2026-11-14・enemyHeavySpec の 4 つ目): 周期 2・4・5 の並び・ダウンの取り消し・待つ得・口の読み方
        {
            Escalation.HeavyCycleOffset = 0;
            string Row(int P, int n)
            {
                var L = new List<string>();
                for (int c = 1; c <= n; c++)
                {
                    float f = HeavyCycle.Factor(P, c, 3.0f, 3.0f, 0.8f, true);
                    L.Add(HeavyCycle.TurnsToHeavy(P, c) == 0 ? "大" : f == 0f ? "チャージ(0)" : "小");
                }
                return string.Join("|", L);
            }
            string r4 = Row(4, 8), r5 = Row(5, 10), r2 = Row(2, 4);
            Check(r4 == "小|小|チャージ(0)|大|小|小|チャージ(0)|大", "周期 4: 小・小・チャージ(0)・大 → " + r4);
            Check(r5 == "小|小|小|チャージ(0)|大|小|小|小|チャージ(0)|大", "周期 5: 小・小・小・チャージ(0)・大 → " + r5);
            Check(r2 == "チャージ(0)|大|チャージ(0)|大", "周期 2: チャージ(0)・大 (小技なし) → " + r2);
            string r6 = Row(6, 6), r7 = Row(7, 7);
            float m6 = HeavyCycle.CycleMean(6, 0.8f, 3.0f, true), m7 = HeavyCycle.CycleMean(7, 0.8f, 3.0f, true);
            var sp67 = HeavyCycle.ParseSpec("*:0.8:3.0:6,boss_layer7:0.8:3.0:7");
            bool can67 = true;
            foreach (int P in new[] { 6, 7 })
                for (int c = 1; c <= P; c++)
                    can67 &= BossDown.CancelsCycle(DownCancelRule.ChargeOrHeavy, HeavyCycle.TurnsToHeavy(P, c), -1, -1) == (c >= P - 1);
            Check(r6 == "小|小|小|小|チャージ(0)|大" && r7 == "小|小|小|小|小|チャージ(0)|大" && Math.Abs(m6 - 6.2f / 6) < 1e-4 && Math.Abs(m7 - 7.0f / 7) < 1e-4
                  && sp67.Count == 2 && sp67[0].period == 6 && sp67[1].period == 7 && can67,
                  $"周期 6・7: {r6} / {r7}・1 周期の平均 ×{m6:0.00} / ×{m7:0.00}・口で読める・取り消しはチャージか大技のターンだけ");
            float m3 = HeavyCycle.CycleMean(3, 0.8f, 3.0f, true), m4 = HeavyCycle.CycleMean(4, 0.8f, 3.0f, true), m5 = HeavyCycle.CycleMean(5, 0.8f, 3.0f, true);
            Check(Math.Abs(m3 - 3.8f / 3) < 1e-4 && Math.Abs(m4 - 4.6f / 4) < 1e-4 && Math.Abs(m5 - 5.4f / 5) < 1e-4,
                  $"1 周期の平均: 周期 3 ×{m3:0.00}・4 ×{m4:0.00}・5 ×{m5:0.00} (大技の山 ×3.0 は残る)");
            // ダウンの取り消し: チャージか大技のターンだけ (周期 4・5 でも)
            bool Cancels(int P, int c) => BossDown.CancelsCycle(DownCancelRule.ChargeOrHeavy, HeavyCycle.TurnsToHeavy(P, c), -1, -1);
            Check(!Cancels(4, 1) && !Cancels(4, 2) && Cancels(4, 3) && Cancels(4, 4) && !Cancels(5, 1) && !Cancels(5, 3) && Cancels(5, 4) && Cancels(5, 5)
                  && Cancels(2, 1) && Cancels(2, 2),
                  "ダウンの取り消し (周期 4・5・2): 小技のターンは取り消さない・チャージと大技は取り消す (周期 2 はどのターンも)");
            // 本体の進め方の写し (11 の Seq と同じ): 周期 5 でチャージのダウン → 明けてから 小・小・小・チャージ・大
            string Seq(int P, int n, int[] downs)
            {
                int off = 0; var r = new List<string>();
                for (int t = 1; t <= n; t++)
                {
                    int c = t - off;
                    if (downs.Contains(t)) { if (BossDown.CancelsCycle(DownCancelRule.ChargeOrHeavy, HeavyCycle.TurnsToHeavy(P, c), -1, -1)) off = t; r.Add("ダウン"); continue; }
                    r.Add(HeavyCycle.TurnsToHeavy(P, c) == 0 ? "大" : HeavyCycle.IsCharge(P, c) ? "チャージ" : "小");
                }
                return string.Join("|", r);
            }
            string s5 = Seq(5, 10, new[] { 4 }), s5b = Seq(5, 10, new[] { 2 }), s2 = Seq(2, 6, new[] { 1 });
            Check(s5 == "小|小|小|ダウン|小|小|小|チャージ|大|小", "周期 5・チャージのダウン: 大技は消え、 明けたターンから頭 → " + s5);
            Check(s5b == "小|ダウン|小|チャージ|大|小|小|小|チャージ|大", "周期 5・小技のダウン: 周期はそのまま → " + s5b);
            Check(s2 == "ダウン|チャージ|大|チャージ|大|チャージ", "周期 2・チャージのダウン: 頭から (チャージ・大) → " + s2);
            // 待つ得の式 (DownKeepRules.HoldGainChargeOrHeavy) は周期によらずシミュレーションの平均と一致する
            foreach (int P in new[] { 2, 4, 5, 6, 7 })
            {
                float Base(int c) => HeavyCycle.TurnsToHeavy(P, c) == 0 ? 30f : HeavyCycle.IsCharge(P, c) ? 0f : 8f;
                for (int c1 = 1; c1 <= P; c1++)
                {
                    float Sum(int d, int nEnd)
                    {
                        int off = 0; float sum = 0f; int T0 = c1 - 1;
                        for (int t = T0 + 1; t <= T0 + nEnd; t++)
                        {
                            int c = t - off;
                            if (t == d) { if (BossDown.CancelsCycle(DownCancelRule.ChargeOrHeavy, HeavyCycle.TurnsToHeavy(P, c), -1, -1)) off = t; continue; }
                            sum += Base(c);
                        }
                        return sum;
                    }
                    double mean = 0;
                    for (int nEnd = 20; nEnd < 20 + P; nEnd++) mean += Sum(c1, nEnd) - Sum(c1 + 1, nEnd);
                    mean /= P;
                    var cyc = new List<int>(); for (int j = 0; j < P; j++) cyc.Add((int)Base(c1 + j));
                    float g = AutoTest.DownKeepRules.HoldGainChargeOrHeavy((int)Base(c1), (int)Base(c1 + 1), (int)Base(c1 + 2), cyc,
                                                                           HeavyCycle.IsCharge(P, c1), HeavyCycle.IsCharge(P, c1 + 1), 1f);
                    Check(Math.Abs(g - mean) < 1e-3, $"周期 {P}・待つ得 (次のターンが周期の {c1} ターン目) {g:0.00} = シミュレーションの平均 {mean:0.00}");
                }
            }
            // 口の読み方: 周期は省略できる・1 以上の整数だけ・読めない項目は飛ばす
            var bad = new List<string>();
            var sp = HeavyCycle.ParseSpec("*:0.8:3.0:4, boss_layer7:0.7:1.75 ,boss_layer5:0.8:3:0,x:1:2:2.5,y:1,boss_layer5_hidden:0.8:3.0:2", bad);
            Check(sp.Count == 3 && sp[0].id == "*" && sp[0].period == 4 && sp[0].heavy == 3.0f && sp[1].id == "boss_layer7" && sp[1].period == 0 && sp[1].light == 0.7f
                  && sp[2].period == 2 && bad.Count == 3,
                  $"enemyHeavySpec の読み方: 周期 4 / 省略 (= データのまま) / 周期 2 を読み、 周期 0・小数・欄不足の 3 項目は飛ばす (読めた {sp.Count}・飛ばした {bad.Count})");
        }

        // 14. 目盛りを割れるのは通常攻撃だけ・ひび・弱いダウン (2026-11-14・作者の決定)
        {
            var NN = new[] { 0.75f, 0.5f }; const int M = 1000;
            // 毒で下回っても割れない → 次のターンの通常攻撃で割れる (満額)
            var a = new BossDownState(); a.Reset(NN);
            int c1 = a.NoteTurnEndCracks(740, M, 3, 1, true, out int nc1);
            bool noDown1 = !a.BeginTurn();
            int m1 = a.NoteMainHit(735, M, 5, 4, out int cb1, out int cw1);
            bool down1 = a.BeginTurn() && !a.downWeakNow;
            Check(c1 == 0 && nc1 == 1 && noDown1 && m1 == 1 && cb1 == 1 && cw1 == 1 && down1,
                  "毒で目盛りを下回ってもその場では割れない (ひび) → 次のターンの通常攻撃で割れ、 満額のダウン (ひびから 1 ターン)");
            // 主攻撃のダメージ 0 (回避) では割れない → 猶予 1 が切れて、 次のターンの終わりにひとりでに割れる (弱いダウン)
            var b = new BossDownState(); b.Reset(NN);
            b.NoteTurnEndCracks(740, M, 3, 1, true, out _); b.BeginTurn();
            int m2 = b.NoteMainHit(740, M, 0, 4, out _, out _);
            int c2 = b.NoteTurnEndCracks(738, M, 4, 1, true, out _);
            bool weak2 = b.BeginTurn() && b.downWeakNow;
            Check(m2 == 0 && c2 == 1 && weak2 && b.broken == 1, "主攻撃 0 では割れない・ひびは次のターンの終わりにひとりでに割れ、 弱いダウン (被ダメ ×1.5 なし)");
            // 回復で目盛りの上へ戻ってもひびは消えない (2026-11-14・作者の決定): 上にいる間の通常攻撃では割れず、 猶予が切れたらひびとして割れる (弱い)
            var h = new BossDownState(); h.Reset(NN);
            h.NoteTurnEndCracks(740, M, 3, 1, true, out _); h.BeginTurn();
            int m3 = h.NoteMainHit(755, M, 5, 4, out _, out _);                 // 回復で 760 へ戻った後の通常攻撃 (HP 755 > 750)
            int c3 = h.NoteTurnEndCracks(755, M, 4, 1, true, out int nc3);
            bool w3 = h.BeginTurn() && h.downWeakNow;
            Check(m3 == 0 && c3 == 1 && nc3 == 0 && w3, "回復で目盛りの上へ戻ってもひびは消えない・上にいる間の通常攻撃では割れず、 猶予が切れた T4 の終わりにひびとして割れる (弱いダウン)");
            // 猶予 2 / 猶予 0 / ひびでは割れない (負)
            var g2 = new BossDownState(); g2.Reset(NN);
            bool g2a = g2.NoteTurnEndCracks(740, M, 3, 2, true, out _) == 0 && g2.NoteTurnEndCracks(740, M, 4, 2, true, out _) == 0
                    && g2.NoteTurnEndCracks(740, M, 5, 2, true, out _) == 1;
            var g0 = new BossDownState(); g0.Reset(NN);
            bool g0a = g0.NoteTurnEndCracks(740, M, 3, 0, true, out _) == 1 && g0.BeginTurn() && g0.downWeakNow;
            var gn = new BossDownState(); gn.Reset(NN);
            bool gna = gn.NoteTurnEndCracks(740, M, 3, -1, true, out _) == 0 && gn.NoteTurnEndCracks(700, M, 9, -1, true, out _) == 0
                    && gn.TopCracked && gn.NoteMainHit(690, M, 10, 10, out _, out _) == 1 && gn.BeginTurn() && !gn.downWeakNow;
            Check(g2a && g0a && gna, "猶予 2 = 2 ターン後の終わりに割れる・猶予 0 = そのターンの終わりに割れる (弱い)・負 = ひびでは割れず、 通常攻撃で割れる (満額)");
            // downCrackWeak=False: ひびのダウンも満額
            var w = new BossDownState(); w.Reset(NN);
            bool wa = w.NoteTurnEndCracks(740, M, 3, 0, false, out _) == 1 && w.BeginTurn() && !w.downWeakNow;
            Check(wa, "downCrackWeak=False: ひびで割れたダウンも被ダメ ×1.5 (満額)");
            // 〈骨溶かしの黒油〉(2026-11-20): 毒のターンに入った強いひびは割れても満額・次のひび (毒なし) は弱いまま
            var bo = new BossDownState(); bo.Reset(NN);
            bool boa = bo.NoteTurnEndCracks(740, M, 3, 0, true, out _, strongNew: true) == 1 && bo.BeginTurn() && !bo.downWeakNow
                    && bo.NoteTurnEndCracks(480, M, 4, 0, true, out _) == 1 && bo.BeginTurn() && bo.downWeakNow;
            Check(boa, "〈骨溶かしの黒油〉: 毒のターンのひびは割れても満額のダウン・毒の無いターンのひびは弱いダウン");
            // 1 回の主攻撃で 2 つまたぐ → 2 ターン続けて満額のダウン / 通常攻撃 → ひびの順に積む
            var t2 = new BossDownState(); t2.Reset(NN);
            bool two = t2.NoteMainHit(400, M, 600, 1, out _, out _) == 2 && t2.BeginTurn() && !t2.downWeakNow && t2.BeginTurn() && !t2.downWeakNow && !t2.BeginTurn();
            var mix = new BossDownState(); mix.Reset(NN);
            bool mixed = mix.NoteMainHit(700, M, 300, 1, out _, out _) == 1 && mix.NoteTurnEndCracks(480, M, 1, 0, true, out _) == 1
                      && mix.BeginTurn() && !mix.downWeakNow && mix.BeginTurn() && mix.downWeakNow;
            Check(two && mixed, "1 回の主攻撃で 2 つまたぐと 2 ターン続けて満額のダウン・同じターンの通常攻撃とひびは割れた順 (満額 → 弱い)");
            // 撃破した主攻撃・倒れたターンは割らない
            var k = new BossDownState(); k.Reset(NN);
            Check(k.NoteMainHit(0, M, 999, 1, out _, out _) == 0 && k.NoteTurnEndCracks(0, M, 1, 0, true, out _) == 0, "倒した主攻撃・倒れたターンでは割らない");
            // 旧い判定 (AnyDamage): ターンの終わりの HP で割る・満額
            var o = new BossDownState(); o.Reset(NN);
            Check(o.NoteTurnEnd(740, M) == 1 && o.BeginTurn() && !o.downWeakNow, "AnyDamage (旧い判定): 毒で下回っても、 ターンの終わりの HP で割れて満額のダウン");
            // ForecastTurn (BOT の見込み) は本体の状態の進め方と一致する: 乱数の並び 3000 ターン (猶予 −1 / 0 / 1 / 2・弱い / 満額)
            var rng = new Random(7);
            int mism = 0, steps = 0;
            foreach (int grace in new[] { -1, 0, 1, 2 })
                foreach (bool weak in new[] { true, false })
                    for (int fight = 0; fight < 40; fight++)
                    {
                        var s = new BossDownState(); s.Reset(new[] { 0.8f, 0.6f, 0.35f });
                        int hp = M;
                        for (int turn = 1; turn <= 20 && hp > 0; turn++)
                        {
                            s.BeginTurn();
                            int main = rng.Next(4) == 0 ? 0 : rng.Next(0, 120), chip = rng.Next(3) == 0 ? rng.Next(0, 90) : 0, heal = rng.Next(5) == 0 ? rng.Next(0, 60) : 0;
                            var f = BossDown.ForecastTurn(DownBreakRule.MainAttackOnly, grace, weak, s.notches, M, s.broken, s.pending, s.PendingHeadWeak,
                                                          (int[])s.crackTurn.Clone(), turn, hp, main, chip - heal, true);
                            // 本体の進め方 (主攻撃 → 通常攻撃以外 → ターンの終わり)
                            hp -= main;
                            s.NoteMainHit(hp, M, main, turn, out _, out _);
                            hp = Math.Min(M, hp - chip + heal);
                            if (hp <= 0) break;
                            s.NoteTurnEndCracks(hp, M, turn, grace, weak, out _);
                            steps++;
                            bool nextDown = s.pending > 0, nextWeak = nextDown && s.PendingHeadWeak;
                            bool eq = f.nextDown == nextDown && f.nextWeak == nextWeak && f.brokenAfter == s.broken;
                            for (int i = s.broken; i < s.notches.Length && eq; i++) eq = f.cracksAfter[i] == s.crackTurn[i];
                            if (!eq) mism++;
                        }
                    }
            Check(mism == 0 && steps > 1000, $"BOT の見込み BossDown.ForecastTurn = 本体の進め方 (不一致 {mism} / {steps} ターン・回復を含む)");
            // ForecastTurn の AnyDamage は旧い NextTurnIsDown と同じ
            bool anySame = true;
            for (int hp0 = 600; hp0 <= 900; hp0 += 7)
                for (int dmg = 0; dmg <= 300; dmg += 13)
                    anySame &= BossDown.ForecastTurn(DownBreakRule.AnyDamage, 1, true, NN, M, 0, 0, false, null, 1, hp0, dmg / 2, dmg - dmg / 2).nextDown
                               == BossDown.NextTurnIsDown(NN, M, 0, 0, hp0 - dmg);
            Check(anySame, "ForecastTurn (AnyDamage) = 旧い NextTurnIsDown (与ダメの後の HP で判定)");
        }

        // 15. 灰燼の王の〈烈炎〉はシールドで積もる (2026-11-14・作者の決定): そのターンに主攻撃をシールドで肩代わりした量 N (BlazePerShield・既定 10) ごとに +1
        {
            const int PS = 10, GT = 2;   // PS = BlazePerShield の既定・GT = 旧い条件の防御の端子の個数 (BlazeBrand.BlockDiceThreshold)
            Check(HeavyCycle.BlazeGain(BlazeStackRule.Shield, 25, PS, 0, GT) == 2 && HeavyCycle.BlazeGain(BlazeStackRule.Shield, 9, PS, 0, GT) == 0
                  && HeavyCycle.BlazeGain(BlazeStackRule.Shield, 10, PS, 0, GT) == 1 && HeavyCycle.BlazeGain(BlazeStackRule.Shield, 0, PS, 3, GT) == 0,
                  "Shield (N=10): シールドで 25 受けたターン → +2・9 → +0・10 → +1・防御の端子の個数は読まない (3 個でもシールド 0 なら +0)");
            Check(HeavyCycle.BlazeGain(BlazeStackRule.Shield, 9, PS, 0, GT) + HeavyCycle.BlazeGain(BlazeStackRule.Shield, 9, PS, 0, GT) == 0
                  && HeavyCycle.BlazeGain(BlazeStackRule.Shield, 25, 0, 0, GT) == 0 && HeavyCycle.BlazeGain(BlazeStackRule.Shield, 5, 5, 0, GT) == 1
                  && HeavyCycle.BlazeGain(BlazeStackRule.Shield, 25, 20, 0, GT) == 1,
                  "端数は持ち越さない (9 + 9 → +0)・N が 0 以下なら積もらない・N = 5 / 20 で読み替わる");
            Check(HeavyCycle.BlazeGain(BlazeStackRule.Guard2, 0, PS, 2, GT) == 1 && HeavyCycle.BlazeGain(BlazeStackRule.Guard2, 100, PS, 1, GT) == 0
                  && HeavyCycle.BlazeGain(BlazeStackRule.Guard2, 0, PS, 3, GT) == 1,
                  "Guard2 (旧い条件): 防御の端子に 2 個以上で +1・1 個ならシールドで 100 受けても +0");
            // 本体の進め方の写し: 主攻撃 (シールドが肩代わり) → 業火のターンなら烈炎の分を入れて 0 へ → ターン終了時に積もる
            //   T1 小技 シールド 25 → 2 / T2 チャージ (攻撃なし) → 2 / T3 業火: 2 × 5 = 10 を入れて 0・業火の主攻撃をシールドで 30 → 3 / T4 業火がダウンで取り消し → 3 を持ち越す
            int stacks = 0, burstSum = 0;
            int[] shieldBy = { 25, 0, 30, 0 }; bool[] heavy = { false, false, true, true }; bool[] fired = { false, false, true, false };
            var trace = new List<string>();
            for (int t = 0; t < 4; t++)
            {
                if (heavy[t])
                {
                    if (fired[t]) burstSum += HeavyCycle.BlazeBurst(stacks, 5);
                    stacks = HeavyCycle.BlazeStacksAfter(stacks, fired[t]);
                }
                stacks += HeavyCycle.BlazeGain(BlazeStackRule.Shield, shieldBy[t], PS, 0, GT);
                trace.Add(stacks.ToString());
            }
            string tr = string.Join("|", trace);
            Check(tr == "2|2|3|3" && burstSum == 10, $"業火で烈炎 × 5 が入り 0 に戻る (2 × 5 = {burstSum})・その業火の主攻撃をシールドで受けた分は次へ積もる・取り消された業火は持ち越す → {tr}");
        }

        // ---- 時限デバフ〈感傷〉〈罪悪感〉〈無力感〉(2026-11-16・EventSystem.TimedEffects.TimedDebuffRule) ----
        {
            var deb = new Dictionary<string, int> { { EventSystem.TimedEffects.TimedDebuffRule.GuiltName, 2 } };
            int cut = EventSystem.TimedEffects.TimedDebuffRule.BlockDieCut(deb);
            var env = new TerminalEnv { blockDieCut = cut };
            var b = new List<string> { TerminalIds.Attack, TerminalIds.Block, TerminalIds.Block };
            // 出目 5 → 攻撃・出目 3 → 防御・出目 1 → 防御: 攻撃 5 のまま・防御 (3−2) + max(0, 1−2) = 1
            var o = TerminalCards.Resolve(b, new[] { 0, 1, 2 }, new[] { 5, 3, 1 }, env, new TerminalBattleState());
            var o0 = TerminalCards.Resolve(b, new[] { 0, 1, 2 }, new[] { 5, 3, 1 }, new TerminalEnv(), new TerminalBattleState());
            Check(cut == 2 && o.attackAdd == 5 && o.blockAdd == 1 && o0.blockAdd == 4 && o.blockDice == 2,
                  $"罪悪感: 防御に挿した出目だけ −2・下限 0 (防御 3+1 → {o.blockAdd}・攻撃 5 → {o.attackAdd}・無しなら防御 {o0.blockAdd})");
            // 防御の種類の他の端子: 〈絶縁〉(偶数・シールド +出目 +4) は 4 → 2 で +6。 〈導火〉(3 以下・ブロック +8) は 5 を挿しても条件は挿した目で見る (5 → 3 にはならない = 不発)
            var bi = new List<string> { TerminalIds.Insulator, TerminalIds.Fuse };
            var oi = TerminalCards.Resolve(bi, new[] { 0, 1 }, new[] { 4, 5 }, env, new TerminalBattleState());
            Check(oi.shield == 2 + TerminalCards.InsulatorBonus && oi.blockAdd == 0,
                  $"罪悪感: 〈絶縁〉のシールドも引いた目で (+{oi.shield})・条件は挿した目で見る (〈導火〉に 5 は不発・防御 {oi.blockAdd})");
            Check(EventSystem.TimedEffects.TimedDebuffRule.BlockDieCut(new Dictionary<string, int>()) == 0
                  && EventSystem.TimedEffects.TimedDebuffRule.BlockDieCut(new Dictionary<string, int> { { EventSystem.TimedEffects.TimedDebuffRule.GuiltName, 0 } }) == 0
                  && EventSystem.TimedEffects.TimedDebuffRule.BlockDieCut(null) == 0,
                  "罪悪感: 持っていない (残り 0・表が null) なら引かない");
            // 時限バフ〈使命感〉: どの種類でも挿した出目 +2・〈罪悪感〉は足した後に引く・条件は挿した目で見る
            var mb = new Dictionary<string, int> { { EventSystem.TimedEffects.TimedDebuffRule.MissionName, 2 } };
            var envM = new TerminalEnv { cardDieBonus = EventSystem.TimedEffects.TimedDebuffRule.CardDieBonus(mb) };
            var om = TerminalCards.Resolve(b, new[] { 0, 1, 2 }, new[] { 5, 3, 1 }, envM, new TerminalBattleState());
            var envMG = new TerminalEnv { cardDieBonus = envM.cardDieBonus, blockDieCut = cut };
            var omg = TerminalCards.Resolve(b, new[] { 0, 1, 2 }, new[] { 5, 3, 1 }, envMG, new TerminalBattleState());
            var omf = TerminalCards.Resolve(bi, new[] { 0, 1 }, new[] { 4, 5 }, envM, new TerminalBattleState());
            Check(envM.cardDieBonus == 2 && om.attackAdd == 7 && om.blockAdd == 8 && omg.attackAdd == 7 && omg.blockAdd == 4
                  && omf.shield == 6 + TerminalCards.InsulatorBonus && omf.blockAdd == 0
                  && EventSystem.TimedEffects.TimedDebuffRule.CardDieBonus(null) == 0 && EventSystem.TimedEffects.TimedDebuffRule.MissionCharges == 2,
                  $"使命感: 挿した出目 +2 (攻撃 5 → {om.attackAdd}・防御 3+1 → {om.blockAdd}・罪悪感と重ねて防御 {omg.blockAdd}・〈絶縁〉+{omf.shield}・〈導火〉に 5 は不発のまま {omf.blockAdd})・2 戦闘");
            // 振り直しの費用: 3 個 × 何回目か (+1)
            int s = EventSystem.TimedEffects.TimedDebuffRule.RerollSurcharge(new Dictionary<string, int> { { EventSystem.TimedEffects.TimedDebuffRule.HelplessName, 1 } });
            var withH = new[] { 1, 2, 3 }.Select(n => EventSystem.TimedEffects.TimedDebuffRule.RerollCost(3, n, false, s)).ToArray();
            var noH = new[] { 1, 2, 3 }.Select(n => EventSystem.TimedEffects.TimedDebuffRule.RerollCost(3, n, false, 0)).ToArray();
            Check(withH.SequenceEqual(new[] { 4, 7, 10 }) && noH.SequenceEqual(new[] { 3, 6, 9 }) && EventSystem.TimedEffects.TimedDebuffRule.RerollCost(3, 2, true, s) == 0,
                  $"無力感: 振り直しの費用 +1 ({string.Join("/", withH)}・無しなら {string.Join("/", noH)})・無料の振り直しは 0 のまま");
            Check(EventSystem.TimedEffects.TimedDebuffRule.SentimentCharges == 3 && EventSystem.TimedEffects.TimedDebuffRule.GuiltCharges == 2
                  && EventSystem.TimedEffects.TimedDebuffRule.HelplessCharges == 2,
                  "続く戦闘の数: 感傷 3・罪悪感 2・無力感 2");
            Check(EventSystem.TimedEffects.TimedDebuffRule.SentimentDie(1) == 1 && EventSystem.TimedEffects.TimedDebuffRule.SentimentDie(4) == 3,
                  "感傷: 出目 −1・下限 1");
        }

        Console.WriteLine(fails == 0 ? "ALL OK" : fails + " FAILED");
        return fails == 0 ? 0 : 1;
    }
}
