// [rest-a] 第 2 段の CPU の側: --battles N (〈審判の炎〉の罪)・--storm N (嵐の段と嵐の中の点)。
//   嵐: 本物の FreeMapSim を小さな嵐の層 (3 点: 中心の始点・ボスの点・端の点・深さ 6・不安定化の時計) で作り、 MapManager.Sim と CurrentMap に置く。
//   戦闘ごとに不安定化ポイント (段の代表の値) と居る点を書き、 本物の FreeMap.StormPhase・InStorm(Me) をそのまま読ませる (GameManager.FreeMap・CombatManager.cs:503)。
using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSystem;
using GameLoop;
using MapSystem;
using MapSystem.FreeMove;

namespace GpuSim
{
    public static class RestATables
    {
        public static int BattlesMax, StormMax;
        /// <summary>[診断] 罪が 1 以上の〈審判の炎〉の戦闘・段 ≥ 1 の戦闘・〈気圧計のペンダント〉を持って段 ≥ 1 の戦闘・敵が〈嵐〉を持つ戦闘。</summary>
        public static int SinCombats, StormCombats, BaroCombats, StormEnemyCombats;
        static FreeMapSim _sim; static int[] _instOfPhase; static int _inMask;
        static PropertyInfo _inst, _me;
        const int Depth = 6, Center = 0, Goal = 1, Far = 2;

        public static void Items(int[] it)
        {
            int b = TI.I_RestA;
            it[b + RestA.A_Battles] = BattlesMax; it[b + RestA.A_Storm] = StormMax; it[b + RestA.A_InStorm] = StormMax > 0 ? BuildStorm() : 0;
        }

        /// <summary>嵐の層を作って MapManager に置き、 段ごとの代表の不安定化ポイントと「嵐の中」の表を作る。</summary>
        static int BuildStorm()
        {
            if (StormMax > 4) throw new Exception("--storm は 0〜4");
            var L = new FreeMapLayout
            {
                floor = Depth, storm = true, start = Center, goal = Goal, home = Center,
                pos = new[] { Storm.MapCenter, new Vec2(Storm.MapCenter.x + 1.0, Storm.MapCenter.y), new Vec2(1.0, 1.0) },
                types = new[] { TileType.Battle, TileType.Boss, TileType.Battle },
                adj = new[] { new List<int> { 1, 2 }, new List<int> { 0 }, new List<int> { 0 } },
            };
            _sim = new FreeMapSim(L, new Wallet(), false);
            var mm = MapManager.Instance ?? throw new Exception("MapManager が無い");
            typeof(MapManager).GetProperty("Sim").SetValue(mm, _sim);
            var fm = new FloorMap { floor = Depth, layout = L };
            typeof(MapManager).GetProperty("CurrentMap").SetValue(mm, fm);
            if (GameManager.Instance.FreeMap != _sim || !_sim.InstabilityMode) throw new Exception("嵐の層を置けない");
            _inst = typeof(FreeMapSim).GetProperty("Instability"); _me = typeof(FreeMapSim).GetProperty("Me");
            _instOfPhase = new int[5]; for (int p = 0; p < 5; p++) _instOfPhase[p] = -1;
            for (int v = 0; v < 400; v++) { _inst.SetValue(_sim, v); int p = _sim.StormPhase; if (_instOfPhase[p] < 0) _instOfPhase[p] = v; }
            int mask = 0;
            for (int p = 0; p <= StormMax; p++)
            {
                if (_instOfPhase[p] < 0) throw new Exception("嵐の段 " + p + " に届く不安定化ポイントが無い");
                _inst.SetValue(_sim, _instOfPhase[p]);
                if (_sim.InStorm(Center)) mask |= 1 << (p * 2);
                if (_sim.InStorm(Far)) mask |= 1 << (p * 2 + 1);
            }
            _inMask = mask;
            Console.WriteLine($"嵐の段 0〜{StormMax}: 不安定化ポイント {string.Join(",", _instOfPhase)}・嵐の中 (段×2+端) 0x{mask:X}");
            return mask;
        }

        sealed class Wallet : IFreeMapWallet { public int Provision => 99; public void SpendProvision(int a) { } public bool PayHp(int a) => false; }

        /// <summary>本物の側: StartCombat の前 (RefHarness)。 罪の数と嵐の段・居る点を GPU と同じ式で置く。</summary>
        public static void RefBegin(int c, RunState run, string enemyId)
        {
            RestA.Of(SimKernel.Salt(Program.MasterSeed, c), BattlesMax, StormMax, out int b, out int ph, out int far);
            run.totalBattles = b;
            if (b >= 8 && BossIds.IsBoss(enemyId) && (RefHarness.Enemy(enemyId).passiveSkills?.Exists(p => p.internalName == "JudgmentFlames") ?? false)) SinCombats++;
            if (_sim == null) return;
            _inst.SetValue(_sim, _instOfPhase[ph]);
            _me.SetValue(_sim, far != 0 ? Far : Center);
            if (_sim.StormPhase != ph) throw new Exception("嵐の段を置けない");
            if (ph > 0) { StormCombats++; if (run.ownedPassiveItems.Contains(ItemIds.MacroBarometer)) BaroCombats++; }
            if (!BossIds.IsBoss(enemyId) && _sim.InStorm(_sim.Me)) StormEnemyCombats++;
        }

        public static string Report() => BattlesMax == 0 && StormMax == 0 ? null
            : $"罪 ≥ 1 の〈審判の炎〉の戦闘: {SinCombats}・嵐の段 ≥ 1 の戦闘: {StormCombats}・うち〈気圧計のペンダント〉を持つ: {BaroCombats}・敵が〈嵐〉を持つ戦闘: {StormEnemyCombats}";
    }
}
