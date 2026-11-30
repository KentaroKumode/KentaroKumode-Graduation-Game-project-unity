// [F-cx] 追跡者の戦闘 (CPU の側): 作り変えた敵 (GameManager.FreeMap.cs:398-447 BuildPursuerEnemy と同じ式・倍率は本物の PursuerFightOf を読む)・〈群れ呼び〉の手下の 2 体戦・
//   逃げる (AutoRunner.Combat.cs:138: 戦闘の頭 (CurrentCombatTurn ≤ 1) で run の HP の割合 < PursuerFleeHpRatio なら RequestFlee → そのターンは攻撃しない・生きていれば離脱)。
//   --enemies pursuer = 単体 (〈影走り〉〈鉄塊の追手〉と、 〈追っ手殺しの刃〉で 2 体目が付かない〈群れ呼び〉〈猟犬使い〉)・pursuer2 = 〈群れ呼び〉+ その層の通常の敵。
//   〈猟犬使い〉の猟犬は 1 体目と同じ id (2 体目のキー "#2"・CombatManager.cs:414) なので 2 体戦は移していない (PairTables の見張りと同じ理由)。
//   使い魔の戦闘 (StartFamiliarFight) は enemies.json の通常の敵の写しで名前だけ違う・逃げない (ShouldFleePursuer は追跡者だけ) = 今の敵の表のまま通る。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CombatSystem;
using GameLoop;
using UnityEngine;

namespace GpuSim
{
    public static class CxPursuer
    {
        public static bool On;
        /// <summary>戦闘 c の敵の並びの番号 (RefBegin が入れる・PairTables.IndexOf が読む = 1 体目の id はキーと違う)。</summary>
        public static int Cur = -1;
        static readonly Dictionary<string, EnemyData> _built = new Dictionary<string, EnemyData>();
        public static EnemyData Get(string key) => _built.TryGetValue(key, out var e) ? e : null;

        public static float FleeRatio => (float)typeof(AutoTest.AutoRunner).GetField("PursuerFleeHpRatio", BindingFlags.Static | BindingFlags.NonPublic).GetRawConstantValue();

        static readonly string[] Profiles = { "summoner", "hound", "sprinter", "brute" };

        /// <summary>EnemyTables.Select の pursuer / pursuer2。 キー = "追跡者:深さ:性質:回"。 2 体戦は PairTables の並び (1 体目 + 2 体目) へ入れる。</summary>
        public static string[] Ids(bool pair)
        {
            On = true;
            var depths = (int[])typeof(MapSystem.FreeMove.FloorPlan).GetField("DepthByOrdinal", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            var prim = new List<string>(); var sec = new List<string>(); var log = new List<string>();
            foreach (int d in depths)
            {
                if (d == MapSystem.FreeMove.FloorPlan.FarmFloor) continue;
                foreach (var pid in Profiles)
                    for (int n = 1; n <= 2; n++)
                    {
                        var e = Build(d, pid, n, out var s2);
                        if (e == null || !EnemyTables.Portable(e)) { log.Add($"(移せない {d}:{pid}:{n}={e?.id})"); continue; }
                        // 〈鉄塊の追手〉は〈積み上がる装甲〉を先頭へ入れる = 〈割れる装甲〉より先にターンの終わりが鳴る (EnemyFx.TurnEnd は割れる → 積み上がるの順で固定)
                        if (e.passiveSkills != null && e.passiveSkills.Count > 0 && e.passiveSkills[0].internalName == "StackingArmor" && e.passiveSkills.Exists(p => p.internalName == "CrackingArmor")) { log.Add($"(移せない順 {d}:{pid}:{n}={e.id})"); continue; }
                        if (pair)
                        {
                            if (s2 == null || pid != "summoner") continue;
                            if (s2.id == e.id || !EnemyTables.Portable(s2)) { log.Add($"(移せない手下 {d}:{n}={s2.id})"); continue; }
                            if (Has(e, "StackingArmor") && Has(s2, "CrackingArmor")) { log.Add($"(移せない順 {d}:{n}={e.id}+{s2.id})"); continue; }   // 登録の順 = 1 体目の積み上がる → 2 体目の割れる (EnemyFx.TurnEnd と逆)
                            if (s2.maxHP > e.maxHP) throw new Exception("手下の HP が本体より大きい (並べ方は本体が 1 体目)");
                            string k1 = $"追跡者:{d}:{pid}:{n}", k2 = k1 + ":手下";
                            _built[k1] = e; _built[k2] = s2; prim.Add(k1); sec.Add(k2);
                        }
                        else
                        {
                            if (pid == "summoner" || pid == "hound") { if (s2 == null) throw new Exception("2 体目の無い〈群れ呼び〉〈猟犬使い〉"); }   // 〈追っ手殺しの刃〉の単体 (secondary = null)
                            string k = $"追跡者:{d}:{pid}:{n}";
                            _built[k] = e; prim.Add(k);
                        }
                        log.Add($"{d}:{pid}:{n}={e.id}(HP{e.maxHP}・攻{e.EffectiveBaseAttack}+{e.attackRollMin}〜{e.attackRollMax}・防{e.defense}){(pair ? "+" + s2.id : "")}");
                    }
            }
            Console.WriteLine($"[F-cx] 追跡者の敵 {prim.Count}: {string.Join(" ", log)}");
            if (prim.Count == 0) throw new Exception("追跡者の敵が無い");
            if (!pair) return prim.ToArray();
            var pt = typeof(PairTables);
            pt.GetField("_prim", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, prim.ToArray());
            pt.GetField("_sec", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, sec.ToArray());
            return prim.Concat(sec).ToArray();
        }

        static bool Has(EnemyData e, string id) => e.passiveSkills != null && e.passiveSkills.Exists(p => p != null && p.internalName == id);

        /// <summary>BuildPursuerEnemy (GameManager.FreeMap.cs:399-447) と同じ式。 fightCount = その層で捕まった回数 (1 から)。</summary>
        static EnemyData Build(int depth, string profile, int fightCount, out EnemyData secondary)
        {
            secondary = null;
            int idx = depth * 4096 + 2048 + fightCount * 8;
            var template = FloorManager.PickEnemyForNode(depth, idx, elite: true);
            if (template == null) return null;
            var e = template.Clone();
            object f = typeof(GameManager).GetMethod("PursuerFightOf", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { profile });
            T F<T>(string n) => (T)f.GetType().GetField(n).GetValue(f);
            float hpMul = F<float>("hpMul"), atkMul = F<float>("atkMul");
            if (GameHooks.PursuerAtkMulOverride > 0f) atkMul = GameHooks.PursuerAtkMulOverride;
            hpMul += GameHooks.PursuerHpAdd;
            e.maxHP = Mathf.Max(1, Mathf.RoundToInt(e.maxHP * hpMul));
            if (atkMul != 1f)
            {
                e.baseAttack = Mathf.Max(1, Mathf.RoundToInt(e.EffectiveBaseAttack * atkMul));
                if (e.attackRollMax > 0) e.attackRollMax = Mathf.Max(e.attackRollMin, Mathf.RoundToInt(e.attackRollMax * atkMul));
            }
            if (F<int>("openingTurns") > 0) { e.openingTurns = F<int>("openingTurns"); e.openingAttackMul = F<float>("openingMul"); }
            if (F<int>("minDefense") > 0) e.defense = Mathf.Max(e.defense, F<int>("minDefense"));
            if (F<bool>("stackingArmor") && !(e.passiveSkills?.Exists(p => p != null && p.internalName == "StackingArmor") ?? false))
            {
                if (e.passiveSkills == null) e.passiveSkills = new List<EnemyPassiveEntry>();
                e.passiveSkills.Insert(0, new EnemyPassiveEntry { internalName = "StackingArmor", skillName = "積み上がる装甲", description = "毎ターンの終わりに、防御+3（24まで）" });
            }
            if (F<bool>("floorCompanion"))
            {
                var c = FloorManager.PickEnemyForNode(depth, idx + 1, elite: false);
                if (c != null) secondary = c.Clone();
            }
            else if (F<bool>("hound"))
            {
                var h = template.Clone();
                h.maxHP = Mathf.Max(1, Mathf.RoundToInt(e.maxHP * F<float>("houndHp")));
                h.baseAttack = Mathf.Max(1, Mathf.RoundToInt(h.EffectiveBaseAttack * F<float>("houndAtk")));
                if (h.attackRollMax > 0) h.attackRollMax = Mathf.Max(h.attackRollMin, Mathf.RoundToInt(h.attackRollMax * F<float>("houndAtk")));
                h.defense = 0; h.guardPeriod = 0; h.heavyPeriod = 0;
                h.passiveSkills = new List<EnemyPassiveEntry>();
                secondary = h;
            }
            return e;
        }

        /// <summary>戦闘の頭の run の HP (GPU の CxFx.StartHp と同じ式: 1〜最大 HP を一様に)。 逃げるかはこの値で決まる (戦闘の中で run の HP は動かない・ヴェスカだけ書く)。</summary>
        public static int HpOf(int c, int max) => 1 + (int)(SimKernel.Mix(0x43585048UL, (ulong)(long)c) % (ulong)max);
    }
}
