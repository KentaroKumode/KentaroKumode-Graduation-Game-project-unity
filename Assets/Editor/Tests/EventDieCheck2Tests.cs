using System.Collections.Generic;
using System.IO;
using EventSystem;
using GameLoop;
using NUnit.Framework;
using UI.Game2D;
using UnityEngine;

namespace Tests.EditMode
{
    public class EventDieCheck2Tests
    {
        [Test]
        public void ExactProbabilities_MatchDesignSpecMatrix_AndUiMathAgrees()
        {
            var cases = new (int[] faces, EventDieRollKind rk, EventDieCheckKind uk, int target, float expected)[]
            {
                // 残り火の賽 [3,4,5,6,6,7]
                (new[] { 3, 4, 5, 6, 6, 7 }, EventDieRollKind.SumAtLeast, EventDieCheckKind.SumAtLeast, 9,  30f / 36f),
                (new[] { 3, 4, 5, 6, 6, 7 }, EventDieRollKind.SumAtLeast, EventDieCheckKind.SumAtLeast, 11, 17f / 36f),
                (new[] { 3, 4, 5, 6, 6, 7 }, EventDieRollKind.FaceEquals, EventDieCheckKind.FaceEquals, 6,  20f / 36f),
                // 逆目の賽 [1,2,3,4,5]
                (new[] { 1, 2, 3, 4, 5 },    EventDieRollKind.SumAtMost,  EventDieCheckKind.SumAtMost,  7,  19f / 25f),
                (new[] { 1, 2, 3, 4, 5 },    EventDieRollKind.SumAtMost,  EventDieCheckKind.SumAtMost,  9,  24f / 25f),
                (new[] { 1, 2, 3, 4, 5 },    EventDieRollKind.SumAtLeast, EventDieCheckKind.SumAtLeast, 11, 0f),
                // 賭場の賽 [5,6,7,8,9,9]
                (new[] { 5, 6, 7, 8, 9, 9 }, EventDieRollKind.SumAtMost,  EventDieCheckKind.SumAtMost,  7,  0f),
                (new[] { 5, 6, 7, 8, 9, 9 }, EventDieRollKind.SumAtMost,  EventDieCheckKind.SumAtMost,  9,  0f),
                (new[] { 5, 6, 7, 8, 9, 9 }, EventDieRollKind.SumAtLeast, EventDieCheckKind.SumAtLeast, 11, 35f / 36f),
                // 拾い物の賽 [1,3,5,5]
                (new[] { 1, 3, 5, 5 },       EventDieRollKind.FaceEquals, EventDieCheckKind.FaceEquals, 5,  12f / 16f),
                (new[] { 1, 3, 5, 5 },       EventDieRollKind.Doubles,    EventDieCheckKind.Doubles,    0,  6f / 16f),
                (new[] { 1, 3, 5, 5 },       EventDieRollKind.AllOdd,     EventDieCheckKind.AllOdd,     0,  1f),
                (new[] { 1, 3, 5, 5 },       EventDieRollKind.AllEven,    EventDieCheckKind.AllEven,    0,  0f),
                // 秤の賽 [2,4,4,5,6,6]
                (new[] { 2, 4, 4, 5, 6, 6 }, EventDieRollKind.AllEven,    EventDieCheckKind.AllEven,    0,  25f / 36f),
                (new[] { 2, 4, 4, 5, 6, 6 }, EventDieRollKind.Doubles,    EventDieCheckKind.Doubles,    0,  10f / 36f),
                // 古銭の賽 (8面) [2,3,4,5,6,7,8,8]
                (new[] { 2, 3, 4, 5, 6, 7, 8, 8 }, EventDieRollKind.Doubles, EventDieCheckKind.Doubles, 0,  10f / 64f),
            };

            foreach (var c in cases)
            {
                float sysP = EventEffectRoles.DieRollChance(c.faces, c.rk, c.target);
                float uiP = EventDieCheckMath.Chance(c.faces, c.uk, c.target);
                Assert.AreEqual(c.expected, sysP, 1e-6f, $"EventEffectRoles mismatch for {c.rk} target={c.target}");
                Assert.AreEqual(sysP, uiP, 1e-6f, $"UI/EventSystem mismatch for {c.rk} target={c.target}");
            }
        }

        [Test]
        public void DecidedAfterFirst_OnlyTriggersTameWhenUndecided()
        {
            var ember = new[] { 3, 4, 5, 6, 6, 7 };
            // 合計 >= 9: d1=6 -> 6+3=9 確定勝ち! (min=3 -> 6+3=9 >= 9)
            Assert.IsTrue(EventDieCheckMath.DecidedAfterFirst(6, ember, EventDieCheckKind.SumAtLeast, 9));
            // 合計 >= 9: d1=4 -> 4+3=7(負) vs 4+7=11(勝) -> 未確定(タメあり!)
            Assert.IsFalse(EventDieCheckMath.DecidedAfterFirst(4, ember, EventDieCheckKind.SumAtLeast, 9));
            // 目=5: d1=5 -> 確定勝ち! / d1=3 -> 未確定!
            Assert.IsTrue(EventDieCheckMath.DecidedAfterFirst(5, ember, EventDieCheckKind.FaceEquals, 5));
            Assert.IsFalse(EventDieCheckMath.DecidedAfterFirst(3, ember, EventDieCheckKind.FaceEquals, 5));
            // 全偶: d1=3 -> 確定負け! / d1=4 -> 未確定!
            Assert.IsTrue(EventDieCheckMath.DecidedAfterFirst(3, ember, EventDieCheckKind.AllEven, 0));
            Assert.IsFalse(EventDieCheckMath.DecidedAfterFirst(4, ember, EventDieCheckKind.AllEven, 0));
            // 賭場の賽 [5,6,7,8,9,9] で 計<=7 (0%): どの d1 でも確定負け -> タメなし!
            var casino = new[] { 5, 6, 7, 8, 9, 9 };
            foreach (int f in casino)
                Assert.IsTrue(EventDieCheckMath.DecidedAfterFirst(f, casino, EventDieCheckKind.SumAtMost, 7));
        }

        [Test]
        public void LiveEventList_Has52TwoDieEvents_AllValidInvariants()
        {
            string path = Path.Combine(Application.dataPath, "Resources/Events/event_list.txt");
            var events = EventParser.ParseAll(File.ReadAllText(path));
            Assert.AreEqual(68, events.Count, "event_list.txt must keep all 68 events");

            var counts = new Dictionary<EventDieRollKind, int>();
            int eventsWith2Die = 0;

            foreach (var ev in events)
            {
                Assert.LessOrEqual(ev.choices.Count, 4, $"Event '{ev.name}' has {ev.choices.Count} choices (> 4)");
                bool counted = false;
                foreach (var ch in ev.choices)
                {
                    EventEffect dr = null;
                    foreach (var e in ch.effects)
                    {
                        if (e != null && e.type == EventEffectType.DieRoll) { dr = e; break; }
                    }
                    if (dr == null) continue;
                    Assert.AreNotEqual(EventDieRollKind.SingleAtLeast, dr.dieRollKind, $"Legacy 1-die roll left in '{ev.name}'");
                    Assert.IsNotNull(dr.branches);
                    Assert.AreEqual(2, dr.branches.Count);
                    Assert.IsNotNull(ch.postFlavorByBranch, $"Missing || postFlavor split in '{ev.name}' / '{ch.text}'");
                    Assert.AreEqual(2, ch.postFlavorByBranch.Count);

                    bool hasCombatBranch = false;
                    foreach (var br in dr.branches)
                        foreach (var sub in br)
                        {
                            Assert.AreNotEqual(EventEffectType.TurnsPass, sub.type, $"TurnsPass inside DieRoll branch in '{ev.name}'");
                            Assert.IsFalse(
                                sub.type == EventEffectType.RevealMap || sub.type == EventEffectType.RevealEncounters
                                || sub.type == EventEffectType.RevealSupplies || sub.type == EventEffectType.ShakeOffPursuer
                                || sub.type == EventEffectType.PushPursuer || sub.type == EventEffectType.PullPursuer
                                || sub.type == EventEffectType.Shortcut || sub.type == EventEffectType.ShiftFront,
                                $"Nav effect {sub.type} inside DieRoll branch in '{ev.name}'");
                            if (sub.type == EventEffectType.EnterCombat || sub.type == EventEffectType.EnterEliteCombat)
                                hasCombatBranch = true;
                        }
                    if (hasCombatBranch)
                        Assert.AreEqual(0, ch.TurnCost, $"TurnsPass combined with combat DieRoll in '{ev.name}'");

                    if (!counted)
                    {
                        counted = true;
                        eventsWith2Die++;
                        counts.TryGetValue(dr.dieRollKind, out int cur);
                        counts[dr.dieRollKind] = cur + 1;
                    }
                }
            }

            Assert.AreEqual(52, eventsWith2Die);
            Assert.AreEqual(17, counts[EventDieRollKind.SumAtLeast]);
            Assert.AreEqual(14, counts[EventDieRollKind.SumAtMost]);
            Assert.AreEqual(12, counts[EventDieRollKind.FaceEquals]);
            Assert.AreEqual(6,  counts[EventDieRollKind.Doubles]);
            Assert.AreEqual(3,  counts[EventDieRollKind.AllEven] + counts[EventDieRollKind.AllOdd]);
        }

        [Test]
        public void ExecuteDieRoll_PopulatesDetailedOutcomeForUi()
        {
            var ev = EventParser.ParseAll("試し:全:文:挑む-賽ロール[対]:ゴールド+10|HP-5-勝||負@@勝||負")[0];
            var run = new RunState { playerHP = 50, playerMaxHP = 50, coins = 0, equippedDiceId = ItemIds.DiceWood };
            var res = EventEffectExecutor.Execute(ev.choices[0].effects, run);
            Assert.IsTrue(res.hasDieRoll);
            Assert.AreEqual(EventDieRollKind.Doubles, res.dieRollKind);
            Assert.AreEqual(res.dieRollD1 == res.dieRollD2, res.dieRollSuccess);
            Assert.AreEqual(res.dieRollSuccess ? 0 : 1, res.pickedBranch);
        }
    }
}
