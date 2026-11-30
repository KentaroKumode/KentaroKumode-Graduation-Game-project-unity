// [rest-a] 2 体戦の CPU の側: 本物のランで出る組 (--enemies pair)・本物の側の口 (2 体目を渡す・記録・見張り)・数え。
//   出る組 = GameLoop/FloorManager.cs:157-168 (通常マスの EncounterPresets.PickFor・エリートは常に単体 :147)・EncounterPresets.cs:48-67 (2 体とも強さの尺度に載っていれば尺度の窓・
//     深さは FloorPlan.DepthByOrdinal・ファーム層は抽選しない :134)・並べ方 = GameManager.Combat.cs:206-223 (HP の大きい方を 1 体目)。
//   移していない組: 追跡者の〈手下〉〈猟犬〉(GameManager.FreeMap.cs:428-443・1 体目が追跡者の倍率で作り変えた敵 = 敵の表に無い・猟犬は同じ id の "#2" = CombatManager.cs:414)。
//     段取り 5 (ランの流れ) で追跡者を移す時に、 作り変えた敵を表に足す (見張り: 同じ id の組と表に無い敵は Ids が止める)。
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CombatSystem;
using GameLoop;
using ItemSystem.PassiveSkills;

namespace GpuSim
{
    public static class PairTables
    {
        static string[] _prim, _sec;
        /// <summary>[診断] 2 体戦の戦闘・2 体目が 1 体目より先に落ちた戦闘・2 体目が攻撃したターン・〈一対一〉を持った 2 体戦の戦闘。</summary>
        public static int Combats, SecFirst, SecAttackTurns, DuelCombats;
        static FieldInfo _secAtk;

        public static bool On => _prim != null;

        /// <summary>--enemies pair: 1 体目の並び + 2 体目の並び (組 p は p 番目と p + 組の数 番目)。</summary>
        public static string[] Ids()
        {
            var depths = (int[])typeof(MapSystem.FreeMove.FloorPlan).GetField("DepthByOrdinal", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            var prim = new List<string>(); var sec = new List<string>(); var log = new List<string>();
            foreach (var p in EncounterPresets.All)
            {
                if (!p.IsPair || p.weight <= 0 || p.eliteOnly) continue;
                var fl = depths.Where(d => d != MapSystem.FreeMove.FloorPlan.FarmFloor && p.AppliesTo(d, false)).ToList();
                if (fl.Count == 0) continue;   // どの層の通常マスにも出ない組
                var a = EnemyDatabase.Get(p.enemyA); var b = EnemyDatabase.Get(p.enemyB);
                if (a == null || b == null) continue;   // FloorManager.cs:163 (単体戦へ縮退)
                if (b.maxHP > a.maxHP) { var t = a; a = b; b = t; }   // GameManager.Combat.cs:217
                if (a.id == b.id) throw new Exception("同じ id の 2 体戦 (\"#2\" のキー) は移していない: " + a.id);
                foreach (var e in new[] { a, b })
                    if (BossIds.IsBoss(e.id) || e.heavyPeriod > 0 || BossParams.DownGauge(e.id).max > 0 || VescaTables.IsVesca(e.id)) throw new Exception("2 体戦にボスの仕掛けのある敵: " + e.id);
                int fu = EnemyTables.Flags(a) | EnemyTables.Flags(b);
                if ((fu & EnemyFx.Ethereal) != 0 && (fu & EnemyFx.EliteWraith) != 0) throw new Exception("〈虚体〉と〈精鋭レイス〉の組 (登録の順が EnemyFx と違いうる): " + p.id);
                prim.Add(a.id); sec.Add(b.id); log.Add($"{p.id}={a.id}+{b.id}@{string.Join("/", fl)}");
            }
            if (prim.Count == 0) throw new Exception("出る 2 体戦の組が無い");
            _prim = prim.ToArray(); _sec = sec.ToArray();
            Console.WriteLine($"2 体戦の組 {prim.Count}: {string.Join(" ", log)}");
            return prim.Concat(sec).ToArray();
        }

        /// <summary>SimTables.Build: 始めの敵の数 (= 組の数) と T の 126。</summary>
        public static int Starts(int starts) => On ? _prim.Length : starts;
        public static void Fill(int[] t)
        {
            t[PairFx.TPairs] = On ? _prim.Length : 0;
            if (On && (t[TI.EnemyStarts] != _prim.Length || t[TI.EnemyCount] != 2 * _prim.Length)) throw new Exception("2 体戦の敵の並びが想定と違う");
        }

        /// <summary>戦闘 c の 2 体目 (単体戦は null・RefHarness が StartCombat へ渡す・GameManager.Combat.cs:208 と同じ Clone)。</summary>
        public static EnemyData Secondary(int c) { _cur = On ? c % _prim.Length : -1; return On ? RefHarness.Enemy(_sec[_cur]).Clone() : null; }
        static int _cur = -1;
        /// <summary>[Snap 116] 今の敵の並びの番号 (2 体戦は同じ 1 体目が 2 つの組に出るので、 この戦闘の組の番号 = GPU の s.eIdx)。</summary>
        public static int IndexOf(string id) => CxPursuer.On ? CxPursuer.Cur : _cur >= 0 && SimTables.EnemyIds[_cur] == id ? _cur : Array.IndexOf(SimTables.EnemyIds, id);   // [F-cx]
        /// <summary>[診断] 網羅: 2 体目のパッシブも持っていた数に入れる。</summary>
        public static int Flags2(int c) => On ? SimTables.T[TI.EnemyBase + (_prim.Length + c % _prim.Length) * TI.EnemyStride + TI.E_Flags] : 0;

        /// <summary>本物の側の見張り (戦闘の頭): 2 体目の HP (1 体目以下)・isPairEncounter・挑戦の〈分厚い皮膚〉〈連撃〉が 0。</summary>
        public static void RefCheck(CombatManager cm, CombatContext ctx, List<int> codes)
        {
            if (MetaProgression.MetaDebuffApplicator.GetEnemyHpMultiplier() > 1.001f || MetaProgression.MetaDebuffApplicator.GetTwinStrikePct() > 0f)
                throw new Exception("挑戦の〈分厚い皮膚〉〈連撃〉は移していない");
            if (ctx.isPairEncounter != cm.IsPairEncounter || cm.IsPairEncounter != On) throw new Exception("2 体戦の旗が想定と違う");
            if (!On) return;
            int want = Math.Max(1, Math.Min(cm.SecondaryEnemy.maxHP, Math.Max(1, cm.CurrentEnemy.maxHP)));
            if (cm.SecondaryEnemyHP != want) throw new Exception("2 体目の HP が想定と違う: " + cm.SecondaryEnemyHP + " / " + want);
            Combats++;
            if (codes.Exists(x => x == AxWeapon.Duel || x == AxWeapon.Duel + 1)) DuelCombats++;
            _secFirst = false;
        }
        static bool _secFirst;

        /// <summary>本物の側の 1 ターンの後 (数え)。 aliveBefore = ターンの頭に 2 体目が生きていた。</summary>
        public static void RefTurn(CombatManager cm, CombatContext ctx, bool aliveBefore)
        {
            if (!On) return;
            if (aliveBefore && SecAtk(cm) > 0) SecAttackTurns++;
            if (!_secFirst && cm.SecondaryEnemyHP <= 0 && cm.EnemyHP > 0) { _secFirst = true; SecFirst++; }
        }

        static int SecAtk(CombatManager cm)
        {
            if (_secAtk == null) _secAtk = typeof(CombatManager).GetField("_secondaryAtkThisTurn", BindingFlags.Instance | BindingFlags.NonPublic);
            return (int)_secAtk.GetValue(cm);
        }

        /// <summary>[Snap 138〜] 2 体目の HP・このターンの 2 体目の攻撃 (PairFx.SnapField と同じ並び)。</summary>
        public static int[] Capture(CombatManager cm) => new[] { cm.SecondaryEnemyHP, SecAtk(cm) };

        public static string Report()
            => $"2 体戦の戦闘: {Combats}・2 体目が先に落ちた戦闘: {SecFirst}・2 体目が攻撃したターン (予告 > 0): {SecAttackTurns}・〈一対一〉を持った 2 体戦の戦闘: {DuelCombats}";
    }
}
