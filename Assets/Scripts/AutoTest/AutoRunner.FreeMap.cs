using System.Collections.Generic;
using GameLoop;
using MapSystem;
using MapSystem.FreeMove;
using UnityEngine;

namespace AutoTest
{
    /// <summary>
    /// 航行マップ (ターン制・2026-10-18・docs/GAME.md §5) の BOT の航行。 <b>技量で方策が変わる</b> (§21):
    /// <list type="bullet">
    /// <item><b>Naive</b>: 行き先だけを決めて最短の道を歩く。 追跡者を避けない。</item>
    /// <item><b>Optimal / Super / Exact / Ultra</b>: 同じ行き先に加えて、 <b>見えている追跡者を避ける</b>
    ///       ── 次の 1 歩を、 追跡者に近づかない隣へ振る・捕捉されたら囮罠を使う。</item>
    /// </list>
    /// どの方策も乱数を使わない。 追跡者の性質 (<see cref="FoeProfile"/>) は読まない (プレイヤーには明かされない)。
    ///
    /// <para>方針:</para>
    /// <list type="number">
    /// <item>物資が「出口までの費用 ＋ 余裕」を割ったら出口 (ボス / 門) へ。 1 層の行動回数の上限に達しても出口へ。</item>
    /// <item>それ以外は、 まだ使っていない点のうち <b>既存のマス評価 (Rank) を歩数で割った価値</b>が最大の点へ。
    ///       種別の見えていない点は平均的な価値として扱う (見えていない種別を覗かない)。</item>
    /// <item>追跡者に捕まったら HP が少なければ逃げる (<see cref="ShouldFleePursuer"/>)。</item>
    /// <item>縄張りの宝 (2026-11-12): 補給が要らない時、 HP の割合から追跡者の戦闘の損の見積もりを引いて
    ///       <see cref="territoryTreasureHpMargin"/> 以上なら宝を行き先にする (<see cref="WantsTerritoryTreasure"/>・どの技量も同じ規則)。
    ///       既定のしきい値は 9 = 取りに行かない (測定で行かない方が良かった・2026-11-12)。
    ///       縄張りを出ない追跡者なら、 縄張りの外の点は避けない。</item>
    /// <item>縄張りを横切らない (2026-11-12・回避ありの方策だけ): 縄張りを出ない追跡者の層では、 払える遠回り
    ///       (<see cref="navTerritoryDetour"/> 歩まで・行った先から出口か店まで歩ける) なら縄張りの点を踏まない道を選ぶ (<see cref="TerritoryAwareStep"/>)。</item>
    /// </list>
    /// <para>測量・待つは使わない。 乱数は使わない (GameRng を消費しない)。</para>
    /// </summary>
    public partial class AutoRunner
    {
        /// <summary>1 層で航行の判断 (移動の指示) を出せる回数の上限。 これを超えたら出口へ向かい、
        /// その倍を超えたら詰みとして打ち切る (バッチを無限に回さない)。</summary>
        public const int MaxFreeMapActionsPerFloor = 120;
        /// <summary>出口までの費用に足す物資の余裕。</summary>
        public const int FreeMapExitMargin = 1;   // 2026-11-09: 上限 5 の 2 割
        /// <summary>種別の見えていない点の価値 (Rank の天井からの距離)。 通常の戦闘と同じくらい。</summary>
        private const float UnknownNodeDesire = 5f;
        /// <summary>Rank の天井。 これより悪い (大きい) 点は行く価値が無いとして候補から外す。</summary>
        private const float RankCeil = 10f;
        /// <summary>追跡者の戦闘で逃げる HP 割合。</summary>
        private const float PursuerFleeHpRatio = 0.45f;
        /// <summary>この歩数以内に追跡者が居ると分かっている点へは、 避けられる限り踏まない。</summary>
        private const int FoeAvoidHops = 2;
        /// <summary>囮罠を使う「最短で何手で捕まるか」の上限。</summary>
        private const int LureEtaThreshold = 3;

        private int _freeMapActions;
        private readonly Queue<int> _freeMapTrail = new Queue<int>();
        /// <summary>この層で踏んだ点。 新しい点へ着いたら「進んでいる」とみなす。</summary>
        private readonly HashSet<int> _freeMapVisited = new HashSet<int>();
        /// <summary>新しい点へ着かないまま過ぎた行動の数。 <see cref="FreeMapStallActions"/> で迂回へ切り替える。</summary>
        private int _freeMapSinceProgress;
        /// <summary>迂回している行き先 (-1 = 迂回していない)。 着くか行き先が変わるまで迂回を続ける。</summary>
        private int _freeMapDetourTarget = -1;
        private int _freeMapPrevNode = -1;
        private int _freeMapLastTarget = -1;
        private int _freeMapStallLockTarget = -1;
        private int _navSafeFirstStep = -1;
        /// <summary>見えている時に最後に見た追跡者の位置と、 その位置を続けて見た回数・一度でも動いたのを見たか。
        /// <b>性質 (FoeProfile) は読まない</b> ── 動かないことは、 人と同じく見え方から知る。</summary>
        private int _foeSeenAt = -1, _foeSeenStill, _foeSeenTurn = -1;
        private bool _foeSeenMove;

        /// <summary>測量で先を調べるか (2026-11-05 に偵察と照明で入れた口・2026-11-24 に測量 1 本へ)。 戦闘名は測量で書き込んだ点 (完全公開) にしか出ないので、
        /// 使わないと危険な戦闘を避ける情報が無い。 **既定は false (使わない)** ── 2026-11-05 に (旧い照明と偵察で) 同じ 5,000 シードで比べると
        /// 使う方がクリア 19.4% → 17.9% (z=−2.42) と悪化した (照明 5 回 = 物資 250 と、 偵察 6 回分のターンを払うのに、
        /// 戦闘名を活かす判断が TileDanger の足切りしか無い)。 使う場面を絞ってから戻す。 測量 (1 手番・物資 0・その層の間消えない) では未測定。</summary>
        [System.NonSerialized] public bool freeNavScout = false;
        /// <summary>この層で測量した点 (同じ点では 1 回まで ── 書き込みは消えないので、 同じ点で 2 度目は何も増えない)。</summary>
        private readonly HashSet<int> _freeMapSurveyAt = new HashSet<int>();
        /// <summary>測量: 測量の範囲に、 まだ調べていない未使用の点がこの数以上あれば使う (旧 照明の 4 をそのまま)。</summary>
        private const int SurveyMinUnscouted = 4;
        /// <summary>[計装] 測量を使った回数 (バッチ累計)。</summary>
        public static long FreeNavSurveys;

        /// <summary>新しい点へ着かないまま、 この行動数が過ぎたら迂回を考える。</summary>
        private const int FreeMapStallActions = 10;
        /// <summary>同じ位置に居るのを続けて何回見たら「動かない追跡者」とみなすか。</summary>
        private const int FoeStillToStatic = 2;
        /// <summary>[計装] 迂回に切り替えた回数 (バッチ累計)。 添字は 0 迂回路あり / 1 迂回路なし (真っ直ぐ歩いて戦う)。</summary>
        public static readonly long[] FreeNavDetours = new long[2];
        private FreeMapLayout _freeMapLayout;
        /// <summary>[計装] 踏破を記録する対象の層 (層を出た時・ランの終わりに記録して null に戻す)。</summary>
        private FloorMap _visitMap;
        private int _visitDepth;

        /// <summary>[計装 2026-11-09] 層の踏破 (マスの種別ごとの数と踏んだ数) を記録する。</summary>
        private void RecordMapVisit()
        {
            if (_visitMap == null || _cur == null) { _visitMap = null; return; }
            var tot = new int[32]; var vis = new int[32];
            foreach (var n in _visitMap.GetAllNodes())
            {
                int t = (int)n.type;
                if (t < 0 || t >= 32) continue;
                tot[t]++;
                if (n.visited || n.activated) vis[t]++;
            }
            for (int t = 0; t < 32; t++)
                if (tot[t] > 0) _cur.mapVisit.AddRange(new[] { _visitDepth, t, tot[t], vis[t] });
            _visitMap = null;
        }

        /// <summary>航行の方策を戦闘の技量から切り離す。 -1 = 技量に従う (既定) / 0 = Naive / 1 以上 = 追跡者を避ける。
        /// 「航行の読みの深さ」と「戦闘の読みの深さ」を別々に測るためのつまみ。</summary>
        [System.NonSerialized] public int freeNavModeOverride = -1;
        /// <summary>[アブレーション 2026-11-17] 航行マップの行き先を一様抽選へ潰す (既定 false・<see cref="AblationRng"/> を使い GameRng を引かない)。</summary>
        [System.NonSerialized] public bool ablateFreeNav;
        /// <summary>[計装] 方策ごとの航行判断の回数・逃げた回数・出口へ向かった回数・囮罠を使った回数 (バッチ累計)。添字は 0 Naive / 1 回避あり。</summary>
        public static readonly long[] FreeNavDecisions = new long[2], FreeNavFlees = new long[2], FreeNavExits = new long[2], FreeNavLures = new long[2];

        /// <summary>この判断で追跡者を避ける方策か。</summary>
        private bool FreeNavAvoidsFoe()
        {
            if (freeNavModeOverride >= 0) return freeNavModeOverride > 0;
            return EffectiveWiringSkill != WiringSkill.Naive;
        }

        /// <summary>[計装] 航行マップの層で行動の上限に達した回数 (バッチ累計)。</summary>
        public static long FreeMapActionCapHits;
        /// <summary>[計装] 追跡者の戦闘から逃げた回数 (バッチ累計)。</summary>
        public static long FreeMapPursuerFlees;
        /// <summary>[計装] 〈補給線〉(〈兵站〉r10) で跳んだ回数 (バッチ累計)。</summary>
        public static long FreeMapRelays;

        /// <summary>[計装] 店を探すために測量を使った回数 (バッチ累計)。</summary>
        public static long FreeMapShopSurveys;

        /// <summary>補給できる店 (種別が見えていて・まだ入っていない・物資 1 を買える金がある) の添字。 <paramref name="hops"/> で最も近いもの。 無ければ -1。
        /// <para>2026-11-09: 物資の上限 5 に合わせて、 寄り道の計画を「今の物資で出口まで」から「出口か、 まだ入っていない店まで」へ。
        /// 店は一度入ると使い切りなので、 補給の当てになるのは未使用の店だけ。</para></summary>
        private static int NearestRefuel(MapManager mm, FreeMapSim sim, int[] hops, RunState run, int exclude = -1, int[] toGoal = null, int maxToGoal = int.MaxValue)
        {
            if (run == null || run.coins < FreeMapParams.ProvisionPrice) return -1;
            int best = -1, bestH = int.MaxValue;
            foreach (var n in mm.CurrentMap.GetAllNodes())
            {
                int i = n.index;
                if (i < 0 || i >= hops.Length || n.activated || !n.revealed || sim.IsSunk(i)) continue;
                if (n.EffectiveType != TileType.Shop || n.isFalseMerchant) continue;
                if (i == exclude) continue;
                if (toGoal != null && (toGoal[i] == int.MaxValue || toGoal[i] >= maxToGoal)) continue;   // 出口へ近づく店だけ
                if (hops[i] < bestH) { bestH = hops[i]; best = i; }
            }
            return best;
        }

        /// <summary>歩く計画に使う物資 = 手持ち + 近道の残り (ただで動ける回数 × 1 歩の物資)。
        /// h 歩歩いた後の残りは「手持ち − max(0, h − 残り) + max(0, 残り − h)」= この値 − h で、 ただの歩を先に使うことと同じになる。</summary>
        private static int NavSupply(RunState run, FreeMapSim sim)
            => run.provision + (sim != null ? sim.FreeMovesLeft * FreeMapParams.MoveSupply : 0);

        /// <summary>[2026-11-10] HP で払って歩ける歩数 (物資が尽きた後・1 歩 HP <see cref="FreeMapParams.HpPerSupply"/>)。
        /// HP は層を移るたびに全回復するので、 ボスのいない層では HP を燃料として使い切ってよい (最大 HP の 25% を残す)。
        /// ボスのいる層ではボス戦の分を残す (最大 HP の 75%)。</summary>
        private static int HpWalkSteps(RunState run, MapManager mm, float hpFrac = -1f)
        {
            if (run == null || run.playerMaxHP <= 0) return 0;
            float hp = hpFrac >= 0f ? hpFrac * run.playerMaxHP : run.playerHP;
            float reserve = run.playerMaxHP * (LayerHasBoss(mm) ? 0.75f : 0.25f);
            return Mathf.Max(0, Mathf.FloorToInt((hp - reserve) / FreeMapParams.HpPerSupply));
        }

        /// <summary>[嵐 2026-11-13・BOT の最小の対応 (b)] from から to への最短の道 (<see cref="FreeMapSim.StepToward"/> をたどる) で払う嵐の HP の合計。
        /// 輪は今の手番のまま数える (先の縮みは見込まない)。 嵐の層でなければ 0。</summary>
        private static int StormHpOnPath(FreeMapSim sim, int from, int to)
        {
            if (sim == null || !sim.StormMode || from < 0 || to < 0) return 0;
            int hp = 0, cur = from;
            for (int guard = 0; guard < 200 && cur != to; guard++)
            {
                int nx = sim.StepToward(cur, to);
                if (nx == cur) break;
                hp += sim.StormHpFor(nx);
                cur = nx;
            }
            return hp;
        }

        /// <summary>[嵐 2026-11-13・(b)] HP で払って歩ける歩数 (<see cref="HpWalkSteps"/>) から、 道の上で払う嵐の HP を先に引いたもの。
        /// 嵐の HP が 0 なら <see cref="HpWalkSteps"/> そのもの (嵐の無い層・測定の口 stormEnabled = False の動きを変えない)。</summary>
        private static int HpWalkStepsAfterStorm(RunState run, MapManager mm, int stormHp)
        {
            if (stormHp <= 0 || run == null || run.playerMaxHP <= 0) return HpWalkSteps(run, mm);
            return HpWalkSteps(run, mm, Mathf.Max(0, run.playerHP - stormHp) / (float)run.playerMaxHP);
        }

        /// <summary>[2026-11-14] 〈徒労〉で通常の戦闘の報酬が止まっている残り (<see cref="ToilNavRule.RewardlessLeft"/>)。 0 = 止まっていない・口 <see cref="navToilAware"/> が切れている。
        /// 航行の値付け (Rank・MacroGain) が読む。 乱数は引かない。</summary>
        private int NavToilRewardless(RunState run)
        {
            if (!navToilAware || run?.timedDebuffs == null) return 0;
            run.timedDebuffs.TryGetValue(EventSystem.TimedEffects.BattleBoonRule.ToilName, out int left);
            return ToilNavRule.RewardlessLeft(true, left, GameHooks.ToilMode);
        }

        /// <summary>今の層の終点がボスか。</summary>
        private static bool LayerHasBoss(MapManager mm)
        {
            var map = mm?.CurrentMap; if (map == null || map.layout == null) return true;
            var g = map.GetNode(map.NodeIdAt(map.layout.goal));
            return g == null || g.type == TileType.Boss || g.type == TileType.Gate;
        }

        /// <summary>点 <paramref name="node"/> へ 1 歩動く物資コスト（嵐の削る砂では +1 を加味）。</summary>
        private static int MoveSupplyCost(FreeMapSim sim, int node)
        {
            int c = FreeMapParams.MoveSupply;
            if (sim != null && sim.StormMode && !sim.Perks.ignoreSand && node >= 0 && sim.WeatherAt(node, WeatherKind.Sand))
                c += FreeMapParams.StormSandSupply;
            return c;
        }

        /// <summary>from から to への最短経路上の物資コスト合計（削る砂の嵐では砂嵐内ノードを 2 倍計上）。</summary>
        private static int SupplyOnPath(FreeMapSim sim, int from, int to, int hopsFallback)
        {
            if (hopsFallback == int.MaxValue) return int.MaxValue;
            if (sim == null || !sim.StormMode || sim.Weather != WeatherKind.Sand || sim.Perks.ignoreSand || from < 0 || to < 0)
                return hopsFallback * FreeMapParams.MoveSupply;
            int cost = 0, cur = from;
            for (int guard = 0; guard < 200 && cur != to; guard++)
            {
                int nx = sim.StepToward(cur, to);
                if (nx == cur) return int.MaxValue;
                cost += MoveSupplyCost(sim, nx);
                cur = nx;
            }
            return cur == to ? cost : int.MaxValue;
        }

        /// <summary>現在地で測量 (1 ターン消費) を行っても嵐ダメージで即死しないか。</summary>
        private static bool CanSurveySafely(FreeMapSim sim, RunState run)
            => sim == null || run == null || !sim.StormMode || sim.StormWaitHp <= 0 || run.playerHP > sim.StormWaitHp;

        /// <summary>直近の移動軌跡が 2 点往復 (A→B→A→B) に陥っているか。</summary>
        private static bool IsOscillating(Queue<int> trail)
        {
            if (trail == null || trail.Count < 4) return false;
            var arr = trail.ToArray();
            int n = arr.Length;
            return arr[n - 1] == arr[n - 3] && arr[n - 2] == arr[n - 4] && arr[n - 1] != arr[n - 2];
        }

        /// <summary>点 (<paramref name="hopsFromThere"/> の起点) に物資 <paramref name="supply"/> で立った時、 出口か補給できる店まで歩けるか。
        /// 2026-11-10: 出口までは HP で払って歩く分も数える (<see cref="HpWalkSteps"/>)。</summary>
        private static bool Sustainable(MapManager mm, FreeMapSim sim, int[] hopsFromThere, int goal, int supply, RunState run)
        {
            // 嵐 (2026-11-13・(b)): そこから出口までの道で払う嵐の HP を、 HP で歩ける分から先に引く（嵐で即死するなら不可）
            int from = System.Array.IndexOf(hopsFromThere, 0);
            int stormHp = sim != null && sim.StormMode && from >= 0 ? StormHpOnPath(sim, from, goal) : 0;
            bool stormSurvivable = run == null || stormHp <= 0 || run.playerHP > stormHp;
            int exitNeed = hopsFromThere[goal] == int.MaxValue ? int.MaxValue : SupplyOnPath(sim, from, goal, hopsFromThere[goal]) + FreeMapExitMargin;
            if (stormSurvivable && exitNeed != int.MaxValue && supply + HpWalkStepsAfterStorm(run, mm, stormHp) >= exitNeed) return true;
            if (stormSurvivable && exitNeed != int.MaxValue && supply >= exitNeed) return true;
            int shop = NearestRefuel(mm, sim, hopsFromThere, run);
            int shopNeed = shop >= 0 && hopsFromThere[shop] != int.MaxValue ? SupplyOnPath(sim, from, shop, hopsFromThere[shop]) : int.MaxValue;
            return shop >= 0 && shopNeed != int.MaxValue && supply >= shopNeed;
        }

        // =====================================================================
        //  嵐の航行 (2026-11-14・#140 の 2・口 navStormAware)
        // =====================================================================

        /// <summary>[計装] 嵐の見方で探す行き先の候補が尽きて、 終点の位置へ向かった回数 (バッチ累計・0 のはず)。</summary>
        public static long FreeNavStormSearchFallback;
        /// <summary>[計装] この層の航行の判断の記録 (<see cref="RunRec.stormNav"/>・層が変わると戻す)。</summary>
        private FreeMapLayout _stormNavLayout;
        private int _stormNavCutPts = -1, _stormNavCutTurn = -1, _stormNavBossTurn = -1, _stormNavSearchSteps;
        /// <summary>[計装 第 2 巡] 切り上げた時の HP (%)・出口までの嵐の HP の BOT の見込み (嵐の見方の時だけ・-1)・その時までに嵐で払った HP。</summary>
        private int _stormNavCutHpPct = -1, _stormNavCutExitEst = -1, _stormNavCutStormHp;
        /// <summary>ランの始まりの不安定化の理由ごとの通算 (<see cref="GameManager.InstabilityTotals"/> の写し)。 このランの差から戦闘 1 回あたりの激化を見る。</summary>
        private readonly long[] _runInstabilityAtStart = new long[GameManager.InstabilityTotals.Length];

        /// <summary>この判断で嵐の見方を使うか (口 navStormAware・回避ありの方策・不安定化の時計の層)。 使わなければ null。</summary>
        private StormNavView StormNavFor(FloorMap map, FreeMapSim sim, bool avoid)
        {
            if (!navStormAware || !avoid || sim == null || !sim.InstabilityMode) return null;
            var revealed = new bool[sim.Layout.Count];
            int boss = -1;
            foreach (var n in map.GetAllNodes())
            {
                int i = n.index;
                if (i < 0 || i >= revealed.Length) continue;
                revealed[i] = n.revealed;
                if (n.revealed && n.EffectiveType == TileType.Boss) boss = i;
            }
            if (navStormOracleBoss) boss = sim.Layout.goal;   // [測定 2026-11-18] 上限の見当: ボスの位置を知っているとして動く (既定 false)
            var sv = new StormNavView(sim, revealed, boss);
            // [測定 2026-11-18・第 4 層の踏み込み過ぎの検証] 道すがらの戦闘の点を、 その戦闘で失う HP の見込み × 倍率だけ道の費用に入れる (既定 0 = 足さない)
            var run = GameManager.Instance?.Run;
            if (navD6PathFightCost > 0f && run != null && FloorPlan.OrdinalOf(run.Depth) == D6Layer)
            {
                var extra = new double[sim.Layout.Count];
                float maxHp = Mathf.Max(1f, run.playerMaxHP);
                foreach (var n in map.GetAllNodes())
                {
                    int i = n.index;
                    if (i < 0 || i >= extra.Length || n.activated || i == boss) continue;
                    char kind = !n.revealed ? 'U' : n.EffectiveType == TileType.Battle ? 'N' : n.EffectiveType == TileType.EliteBattle ? 'E' : ' ';
                    if (kind == ' ') continue;
                    // 1 戦の損 (最大 HP の割合): 戦闘名が見えていればその学習値 → 種類の学習値 → 仮置き (MacroFight と同じ順)
                    string key = n.revealed && n.encounterRevealed ? EncounterDangerStats.KeyOf(n, run.Depth) : null;
                    double mean;
                    if (key == null || !EncounterDangerStats.TryGet(key, out _, out mean, out _, out _))
                        if (!EncounterDangerStats.TryGetKind(D6Layer, kind == 'E' ? 'E' : 'N', out mean, out _))
                            mean = kind == 'E' ? EliteHpLossFallback : NormalHpLossFallback;
                    if (kind == 'U') mean *= MacroUnknownWeight;
                    extra[i] = navD6PathFightCost * mean * maxHp / FreeMapParams.HpPerSupply;
                }
                sv.NodeExtraCost = extra;
            }
            return sv;
        }

        /// <summary>[計装] 層が変わったら判断の記録を戻し、 ボスの点が見えた手番を記録する (種別が見えている点だけを見る・口によらない)。</summary>
        private void StormNavObserve(FloorMap map, FreeMapSim sim)
        {
            if (!ReferenceEquals(_stormNavLayout, sim.Layout))
            {
                _stormNavLayout = sim.Layout;
                _stormNavCutPts = _stormNavCutTurn = _stormNavBossTurn = -1; _stormNavSearchSteps = 0;
                _stormNavCutHpPct = _stormNavCutExitEst = -1; _stormNavCutStormHp = 0;
            }
            if (!sim.InstabilityMode || _stormNavBossTurn >= 0) return;
            foreach (var n in map.GetAllNodes())
                if (n.index >= 0 && n.revealed && n.EffectiveType == TileType.Boss) { _stormNavBossTurn = sim.Turn; return; }
        }

        /// <summary>今いる点から出口へ歩いた時に払う嵐の HP の見込み (切り上げ・ボスが見えていなければ候補の平均)。</summary>
        private static int StormExitHp(StormNavView sv, int at)
        {
            var e = sv.Exit(at, sv.Points);
            return e.reachable ? (int)System.Math.Ceiling(e.hp - 1e-9) : 0;
        }

        /// <summary><see cref="Sustainable"/> の点の版。 <paramref name="sv"/> が null なら今までと同じ呼び方 (終点の位置を読む)。
        /// 嵐の見方では、 出口までの歩数を <see cref="StormNavView.ExitHops"/>、 道の上の嵐の HP を <see cref="StormNavView.Exit"/> から読む (隠れたボスの点を読まない)。</summary>
        private static bool SustainableAt(MapManager mm, FreeMapSim sim, int node, int supply, RunState run, StormNavView sv)
        {
            if (sv == null) return Sustainable(mm, sim, sim.HopsFrom(node), sim.Layout.goal, supply, run);
            int eh = sv.ExitHops[node];
            int stormHp = StormExitHp(sv, node);
            bool stormSurvivable = run == null || stormHp <= 0 || run.playerHP > stormHp;
            int sandExtra = sim != null && sim.StormMode && sim.Weather == WeatherKind.Sand && !sim.Perks.ignoreSand && eh != int.MaxValue && stormHp > 0
                ? Mathf.CeilToInt((float)stormHp / Mathf.Max(1, FreeMapParams.StormHpAt(sim.Floor))) * FreeMapParams.StormSandSupply
                : 0;
            int exitNeed = eh == int.MaxValue ? int.MaxValue : eh * FreeMapParams.MoveSupply + sandExtra + FreeMapExitMargin;
            if (stormSurvivable && exitNeed != int.MaxValue && supply + HpWalkStepsAfterStorm(run, mm, stormHp) >= exitNeed) return true;
            if (stormSurvivable && exitNeed != int.MaxValue && supply >= exitNeed) return true;
            var h = sim.HopsFrom(node);
            int shop = NearestRefuel(mm, sim, h, run);
            int shopNeed = shop >= 0 && h[shop] != int.MaxValue ? SupplyOnPath(sim, node, shop, h[shop]) : int.MaxValue;
            return shop >= 0 && shopNeed != int.MaxValue && supply >= shopNeed;
        }

        /// <summary>このランで見た、 戦闘 1 回あたりのエスカレーションの段の数 (画面の「不安定 +N」と同じ情報・このランの通算の差から)。
        /// 戦闘の数 = 勝ちで溜まった分 ÷ 1 回の量 (通常・エリート・番人)。 まだ戦っていなければ 0 (下限)。 乱数を引かない・ランの中で決まる (シードの対を崩さない)。</summary>
        private double StormEscalationPerFight()
        {
            long D(InstabilitySource s) => GameManager.InstabilityTotals[(int)s] - _runInstabilityAtStart[(int)s];
            double Per(InstabilitySource s) { int p = Instability.PointsOf(s); return p > 0 ? (double)D(s) / p : 0.0; }
            double fights = Per(InstabilitySource.Battle) + Per(InstabilitySource.Elite) + Per(InstabilitySource.Pursuer);
            return fights > 0 ? Per(InstabilitySource.Escalation) / fights : 0.0;
        }

        /// <summary>[第 2 巡・口 navStormFightModel] このランで見た、 種類 <paramref name="kind"/> ('N' 通常 / 'E' 精鋭) の戦闘 1 回のターン数の平均。
        /// 同じ深さの戦闘を優先し、 無ければどの深さでも同じ種類、 それも無ければ 0 (= 呼ぶ側が第 1 巡の式に戻る)。 終わった戦闘 (isFightEnd) だけ・ボス戦は除く。
        /// 自分の記録 (画面で見た戦闘) だけを読む・乱数を引かない。</summary>
        private double StormFightTurns(int depth, char kind)
        {
            if (_cur?.combats == null) return 0;
            double sumD = 0, sumA = 0; int nD = 0, nA = 0;
            foreach (var c in _cur.combats)
            {
                if (c == null || !c.isFightEnd || c.isBoss || string.IsNullOrEmpty(c.encounterKey)) continue;
                var k = c.encounterKey; int p = k.IndexOf('|');
                if (p < 0 || p + 1 >= k.Length || k[p + 1] != kind) continue;
                sumA += c.turns; nA++;
                if (c.floor == depth) { sumD += c.turns; nD++; }
            }
            return nD > 0 ? sumD / nD : nA > 0 ? sumA / nA : 0;
        }

        /// <summary>
        /// Optimal (Rank の貪欲) の嵐の代償 (2026-11-14・口 navStormAware)。 Super の計画と同じ式 (<see cref="StormCostCtx"/>) で、 1 点先だけを見る:
        /// 代償 (対数オッズ) = (嵐の中の戦闘で増える損) + (歩く間の嵐の HP の損) + (その点に立った後の出口の代償 − 今の出口の代償)。
        /// Rank の点数へは、 <b>宝の点の値で釣り合わせて</b>直す: 1 対数オッズ = (宝の点の Rank の値) ÷ (宝の点の Super の値) (今の HP で)。 新しい重みは足さない。
        /// 代償を引いて値が 0 以下になった点は行き先にしない ── どの点も残らなければ出口へ (猶予が尽きた)。
        /// </summary>
        private sealed class StormRankCtx
        {
            private readonly AutoRunner _r;
            private readonly StormCostCtx _ctx;
            private readonly RunState _run;
            private readonly int _at, _layer;
            private readonly MacroSim _s0;
            private readonly float _exit0, _rate;

            public StormRankCtx(AutoRunner r, StormNavView sv, FreeMapSim sim, RunState run, int at, float hpRatio, float dangerTarget)
            {
                _r = r; _run = run; _at = at;
                _layer = Mathf.Clamp(FloorPlan.OrdinalOf(run.Depth), 0, MacroHpPer10.Length - 1);
                _ctx = new StormCostCtx(r, sv, run, _layer);
                var s0 = new MacroSim
                {
                    hp = hpRatio, coins = run.coins, supply = NavSupply(run, sim), cap = run.provisionCap,
                    toil = r.NavToilRewardless(run), pts = sv.Points,
                };
                _ctx.Prepare(ref s0);   // 第 2 巡の口 (戦闘の死を HP に合わせる・HP の散らばりを数える)
                _s0 = s0;
                _exit0 = _ctx.ExitCost(at, _s0);
                // 交換の比: 宝の点 (種別が見えている) の Rank の値 ÷ Super の値
                var t = new MapNode("", 0, -1, TileType.Treasure) { revealed = true };
                float desireT = RankCeil - r.Rank(t, hpRatio, r._curCombatAverse, false, run, dangerTarget);
                var tmp = _s0;
                float gainT = r.MacroGain(t, _layer, run, ref tmp);
                _rate = gainT > 1e-6f ? Mathf.Max(0f, desireT) / gainT : 0f;
            }

            /// <summary>点 n の嵐の代償 (Rank の点数)。 歩く途中で HP が尽きるなら大きな値 (行き先にしない)。</summary>
            public float Penalty(MapNode n)
            {
                var s = _s0;
                if (!_ctx.Walk(_at, n.index, n, ref s, out float walk)) return float.MaxValue;
                var sNo = s; sNo.stormMul = 0f; sNo.stormAdd = 0f;
                float gNo = _r.MacroGain(n, _layer, _run, ref sNo);
                var sSt = s;
                float gSt = _r.MacroGain(n, _layer, _run, ref sSt);
                _ctx.Arrive(n, ref sSt);
                float cost = (gNo - gSt) + walk + _ctx.ExitCost(n.index, sSt) - _exit0;
                return cost * _rate;
            }
        }

        // 助言 (人が遊ぶ時・AutoRunner.Advice.cs): _navDryOn の間は何も実行せず、 最初に取るはずだった手を _navDryAct に残して帰る。
        //   手の番号 = GameHooks.AdviceNav (0 以上 = 次に踏む点・-1 測量・-2 囮罠・-3 回復薬・1000+n 中継点 n へ跳ぶ)。
        private bool _navDryOn; private int _navDryAct;
        private bool NavDry(int act) { _navDryAct = act; return true; }

        private bool DoNavigateFree(GameManager gm, MapManager mm)
        {
            var run = gm.Run;
            var sim = mm.Sim;
            var map = mm.CurrentMap;
            if (run == null || sim == null || map == null) { Finish(Outcome.Deadlock, "航行マップの層の状態が無い"); return true; }

            if (!ReferenceEquals(map.layout, _freeMapLayout))
            {
                RecordMapVisit();
                _visitMap = map; _visitDepth = run.Depth;
                _freeMapLayout = map.layout; _freeMapActions = 0; _freeMapTrail.Clear();
                _freeMapVisited.Clear(); _freeMapSinceProgress = 0; _freeMapDetourTarget = -1;
                _freeMapPrevNode = -1; _freeMapLastTarget = -1; _freeMapStallLockTarget = -1;
                _foeSeenAt = -1; _foeSeenStill = 0; _foeSeenMove = false; _foeSeenTurn = -1;
                _freeMapSurveyAt.Clear();
                SnapState(0, run.playerHP);
            }
            if (!_navDryOn)
            {
                if (_freeMapVisited.Add(sim.Me)) _freeMapSinceProgress = 0; else _freeMapSinceProgress++;
            }
            else if (sim.PrevNode >= 0 && sim.PrevNode != sim.Me)
            {
                _freeMapPrevNode = sim.PrevNode;
            }
            ObserveFoe(sim);
            var L0 = map.layout;
            if (!_navDryOn)
            {
                _freeMapTrail.Enqueue(sim.Me); while (_freeMapTrail.Count > 12) _freeMapTrail.Dequeue();
            }
            if (_navDryOn && _freeMapActions >= 2 * MaxFreeMapActionsPerFloor) _freeMapActions--;      // 助言はランを打ち切らない
            if (++_freeMapActions > 2 * MaxFreeMapActionsPerFloor)
            {
                // [計装 2026-11-04] どこで何に詰まったか。 直近の位置は往復しているかを見るため。
                var hops = sim.HopsFrom(sim.Me);
                Finish(Outcome.Deadlock, $"航行マップの層で行動の上限 ({2 * MaxFreeMapActionsPerFloor}) を超えた"
                    + $" / 深さ{run.Depth} Me={sim.Me} goal={L0.goal} 出口まで{(hops[L0.goal] == int.MaxValue ? -1 : hops[L0.goal])}歩"
                    + $" / 物資{run.provision} / 追跡者{(sim.FoeAlive ? $"{sim.FoeMode}@{sim.FoeNode}({(hops[sim.FoeNode] == int.MaxValue ? -1 : hops[sim.FoeNode])}歩)" : "なし")}"
                    + $" / 囮{CountConsumable(run, ItemIds.Lure)} / 直近 {string.Join(",", _freeMapTrail)}");
                return true;
            }
            if (_freeMapActions == MaxFreeMapActionsPerFloor + 1) FreeMapActionCapHits++;

            // ── 回復 (旧航行と同じ規則)。 物資の補充は店の「物資の包」だけ (DoShop) ──
            float hpRatio = run.playerMaxHP > 0 ? (float)run.playerHP / run.playerMaxHP : 1f;
            int floorHit = EstimateFloorMaxHit(run);
            float dangerTarget = FightBudgetDanger(run, floorHit);
            while (!_navDryOn && Consumables.TryUseBestHeal(run, dangerTarget)) { }
            if (_navDryOn && hpRatio <= dangerTarget && hpRatio < 1f && run.ownedConsumables != null      // TryUseBestHeal が使う条件と同じ
                && run.ownedConsumables.Exists(c => Consumables.HealRatio(c) > 0f)) { _navDryAct = -3; return false; }
            hpRatio = run.playerMaxHP > 0 ? (float)run.playerHP / run.playerMaxHP : 1f;
            _curBossNear = false;
            _navSafeFirstStep = -1;

            var L = map.layout;
            int at = sim.Me;
            bool avoid = FreeNavAvoidsFoe();
            int mode = avoid ? 1 : 0;
            FreeNavDecisions[mode]++;
            var hopsFromMe = sim.HopsFrom(at);
            // ── 嵐の見方 (2026-11-14・口 navStormAware・回避ありの方策の嵐の層だけ。 null = 今までと同じ動き) ──
            StormNavView sv; using (BotTiming.Enter(BotTiming.Cat.NavStorm)) sv = StormNavFor(map, sim, avoid);
            StormNavObserve(map, sim);   // [計装] ボスの点が見えた手番 (読むだけ)
            //   出口までの歩数: 嵐の見方ではボスの点を読まない (見えていなければ候補の平均)
            int exitHopsAt = sv != null ? sv.ExitHops[at] : hopsFromMe[L.goal];

            // [計装 2026-11-04] 戦えない HP か (Rank の低 HP ゲートと同じ閾値)。 下の踏み込みの計数だけが読む。
            //   (同日に試した「重み付きの道」「出口までの HP 取り置き」は、 同一シード 5,000 ラン でクリア率を
            //    13.5% → 10.8% → 6.8% と下げたので撤回した。 早い層の死は判断ではなく HP の収支の問題だった)
            bool cantFightBlind = hpRatio < dangerTarget;
            int nCount = L.Count;

            // ── 捕捉されている: 囮罠を使う (回避あり) ──
            if (avoid)
            {
                var eta = sim.Eta();
                if (eta.Valid && eta.turns <= LureEtaThreshold && !sim.HasLureAt(at)
                    && HasConsumable(run, ItemIds.Lure) && (_navDryOn ? NavDry(-2) : Consumables.Use(run, ItemIds.Lure)))
                {
                    FreeNavLures[mode]++;
                    return false;   // ターンは使わないので、 同じ判断をもう一度する (囮罠は仕掛けた点に残る)
                }
            }

            // ── 〈補給線〉(〈兵站〉r10・2026-11-09): 追われていたら、 追跡者から今より 3 歩以上遠い中継点へ跳ぶ ──
            //   捕捉は解けない (追跡者は跳んだ先へ向かう) ので、 稼げるのは距離だけ。 ターンを使わないので同じ判断をもう一度する。
            //   「今より遠い」でしか跳ばないので、 跳び返して往復することはない。
            if (sim.FoeAlive && sim.FoeMode == MapSystem.FreeMove.FoeMode.Chase && GameManager.SupplyLineUnlocked
                && run.provision >= FreeMapParams.RelaySupply)
            {
                var fromFoe = sim.HopsFrom(sim.FoeNode);
                int here = fromFoe[at], best = -1, bestD = here == int.MaxValue ? int.MaxValue : here + 2;
                if (here != int.MaxValue)
                    foreach (int r in sim.RelayPoints)
                    {
                        if (!sim.CanRelayTo(r) || fromFoe[r] == int.MaxValue) continue;
                        if (sim.StormMode && sim.StormHpFor(r) >= run.playerHP) continue; // 嵐で即死する中継点へ跳ばない
                        if (fromFoe[r] > bestD || (fromFoe[r] == bestD && best >= 0 && r < best)) { bestD = fromFoe[r]; best = r; }
                    }
                if (best >= 0 && (_navDryOn ? NavDry(1000 + best) : gm.RelayStep(map.NodeIdAt(best)))) { FreeMapRelays++; return false; }
            }

            // ── 調べる (2026-11-05・2026-11-24 に測量 1 本へ): 行き先を決める前に使い、 開示された戦闘名は Rank (TileDanger) が読む ──
            //   測量: 1 ターン (物資は使わない・2026-11-25〜)・3 歩先までを書き込み、 その層の間消えない。 同じ点では 1 回まで。
            bool surveyAffordable = !_freeMapSurveyAt.Contains(at) && CanSurveySafely(sim, run);
            if (freeNavScout && _freeMapActions <= MaxFreeMapActionsPerFloor)
            {
                int Unscouted(int range)
                {
                    int c = 0;
                    foreach (var n in map.GetAllNodes())
                    {
                        int i = n.index;
                        if (i < 0 || i >= L.Count || i == at || n.activated || sim.IsSunk(i) || sim.Scouted[i]) continue;
                        if (hopsFromMe[i] != int.MaxValue && hopsFromMe[i] <= range) c++;
                    }
                    return c;
                }
                bool chased = sim.FoeAlive && sim.FoeMode == FoeMode.Chase;
                if (!chased && surveyAffordable && Unscouted(FreeMapParams.SurveyRange) >= SurveyMinUnscouted && (_navDryOn ? NavDry(-1) : gm.Survey()))
                {
                    _freeMapSurveyAt.Add(at);
                    FreeNavSurveys++;
                    return false;   // ターンは使わない。 見えた上で同じ判断をもう一度する
                }
            }

            // ── 行き先 ──
            //   2026-11-09: 物資が出口まで足りなくても、 まだ入っていない店まで届くなら先に店へ寄って買い足す。
            //   店が見つかっていなければ、 測量で周りを書き込んで探す (1 ターン・同じ点では 1 回まで)。
            int target = -1;
            //   店は何度でも入れる (2026-11-09) ので、 往復で詰まらないように:
            //   ・補給に行くのは満タンでない時だけ・今いる点は除く
            //   ・満タンでも出口に届かない時は、 今より出口に近い店へ (店を伝って出口へ進む)。 無ければ出口へ (足りない分は HP)
            bool full = run.provision >= run.provisionCap;
            // 嵐 (2026-11-13・(b)): 出口までの道で払う嵐の HP を、 HP で歩ける分から先に引く (嵐の無い層では 0 = 今までどおり)
            //   嵐の見方 (口 navStormAware): 道の上の嵐の HP は、 歩く間に溜まる分で輪が縮むのを数えた見込み (ボスが見えていなければ候補の平均)
            int exitStormHp = sv != null ? StormExitHp(sv, at) : StormHpOnPath(sim, at, L.goal);
            int exitSandExtra = sim.StormMode && sim.Weather == WeatherKind.Sand && !sim.Perks.ignoreSand && exitHopsAt != int.MaxValue && exitStormHp > 0
                ? Mathf.CeilToInt((float)exitStormHp / Mathf.Max(1, FreeMapParams.StormHpAt(sim.Floor))) * FreeMapParams.StormSandSupply
                : 0;
            bool exitOk = exitHopsAt != int.MaxValue
                && (exitStormHp <= 0 || run.playerHP > exitStormHp)
                && NavSupply(run, sim) + HpWalkStepsAfterStorm(run, mm, exitStormHp) >= exitHopsAt * FreeMapParams.MoveSupply + exitSandExtra + FreeMapExitMargin;
            int[] toGoalArr = full ? (sv != null ? sv.ExitHops : sim.HopsFrom(L.goal)) : null;
            int refuel = full ? NearestRefuel(mm, sim, hopsFromMe, run, at, toGoalArr, toGoalArr[at])
                              : NearestRefuel(mm, sim, hopsFromMe, run, at);
            bool refuelOk = refuel >= 0 && NavSupply(run, sim) >= SupplyOnPath(sim, at, refuel, hopsFromMe[refuel]);
            if (refuel < 0 && surveyAffordable && !(sim.FoeAlive && sim.FoeMode == FoeMode.Chase)
                && run.coins >= FreeMapParams.ProvisionPrice
                && _freeMapActions <= MaxFreeMapActionsPerFloor)
            {
                int unknown = 0;
                foreach (var n in map.GetAllNodes())
                {
                    int i = n.index;
                    if (i >= 0 && i < L.Count && !n.revealed && !sim.IsSunk(i) && hopsFromMe[i] != int.MaxValue && hopsFromMe[i] <= FreeMapParams.SurveyRange) unknown++;
                }
                if (unknown >= 2 && (_navDryOn ? NavDry(-1) : gm.Survey())) { _freeMapSurveyAt.Add(at); FreeMapShopSurveys++; FreeNavSurveys++; return false; }
            }
            bool toExit = _freeMapActions > MaxFreeMapActionsPerFloor
                          || exitHopsAt == int.MaxValue
                          || (!exitOk && !refuelOk)
                          || (sv == null && sim.StormMode && sim.StormPhase >= 3)
                          || (sv != null && navStormExitAtPts > 0 && sim.Instability >= navStormExitAtPts);   // [測定 2026-11-18] 累計で出る規則 (既定 0 = 使わない)   // 嵐 (2026-11-13・(a)): フェーズ 3 に入ったら出口へ (輪がボスの点へ縮み、 フェーズ 4 はボスの点のほか全部が嵐の中)。
                                                                                     //   嵐の見方 (口 navStormAware) では外す ── 切り上げは下の値の比較 (取る価値 − 嵐の代償 ≦ 0) で出る
            bool forcedExit = toExit, choosing = false;   // [アブレーション 2026-11-17] 行き先を選ぶ枝 (計画 / Rank) に入ったか
            if (!toExit && !exitOk && refuelOk) target = refuel;   // 先に補給
            else if (!toExit && WantsTerritoryTreasure(mm, sim, hopsFromMe, run, hpRatio, sv))
            {
                target = sim.TreasureNode;                          // 縄張りの宝を取りに入る (取ったら下の行き先選びへ戻る = 出る)
                if (_freeMapTreasureLayout != L) { _freeMapTreasureLayout = L; FreeNavTreasureTrips++; }
            }
            else if (!toExit && v3.macroPlan)
            {
                choosing = true;
                using (BotTiming.Enter(BotTiming.Cat.NavPlan)) target = MacroTarget(gm, mm, sim, L, at, hopsFromMe, run, sv);
                if (target < 0) toExit = true;
            }
            else if (!toExit)
            using (BotTiming.Enter(BotTiming.Cat.NavPlan))
            {
                choosing = true;
                int fearR = navFear > 0f ? FearRange() : 0;
                int[] fearHops = fearR > 0 ? FearFoeHops(sim, at) : null;   // [測定 2026-11-12・#35] 恐れ
                var rankStorm = sv != null ? new StormRankCtx(this, sv, sim, run, at, hpRatio, dangerTarget) : null;   // 嵐の見方: 点の値から嵐の代償を引く
                float best = 0f;
                foreach (var n in map.GetAllNodes())
                {
                    if (n.index < 0 || n.index == at || n.index == (sv == null ? L.goal : sv.Boss) || n.index == L.start) continue;
                    if (n.activated || sim.IsSunk(n.index)) continue;             // 使い切った点・沈んだ点
                    if (hopsFromMe[n.index] == int.MaxValue) continue;
                    // 行った先から出口か補給できる店まで歩けない点は寄らない
                    if (!SustainableAt(mm, sim, n.index, NavSupply(run, sim) - hopsFromMe[n.index] * FreeMapParams.MoveSupply, run, sv)) continue;
                    float desire = !n.revealed ? UnknownNodeDesire
                                 : RankCeil - Rank(n, hpRatio, _curCombatAverse, false, run, dangerTarget);
                    if (rankStorm != null) desire -= rankStorm.Penalty(n);
                    if (desire <= 0f) continue;
                    float cost = hopsFromMe[n.index] * FreeMapParams.MoveSupply;
                    float value = desire / (1f + cost / 100f);
                    if (fearHops != null) value -= navFear * FearCloseness(fearHops, n.index, fearR);
                    // 同点は添字の小さい方 (決定的)
                    if (value > best + 1e-6f) { best = value; target = n.index; }
                }
                if (target < 0) toExit = true;   // 近くの未使用の点が 1 つも無ければ出口へ
            }
            // [アブレーション 2026-11-17・体験の物差し] 航行の行き先の選び方を潰す: 計画 / Rank の代わりに、 未使用で・届いて・行った先から出口か店まで歩ける点から一様に選ぶ。
            //   補給・縄張りの宝・物資や行動の上限で出口へ向かう規則 (作法) は残す。 「層を出る」判断も潰す (候補が尽きるまで回る)。
            //   専用乱数 (AblationRng) だけを使い、 GameRng は引かない。 既定 false。
            if (ablateFreeNav && choosing && !forcedExit)
            {
                _navSafeFirstStep = -1;
                var cand = new List<int>();
                foreach (var n in map.GetAllNodes())
                {
                    if (n.index < 0 || n.index == at || n.index == (sv == null ? L.goal : sv.Boss) || n.index == L.start) continue;
                    if (n.activated || sim.IsSunk(n.index)) continue;
                    if (hopsFromMe[n.index] == int.MaxValue) continue;
                    if (!SustainableAt(mm, sim, n.index, NavSupply(run, sim) - hopsFromMe[n.index] * FreeMapParams.MoveSupply, run, sv)) continue;
                    cand.Add(n.index);
                }
                if (cand.Count > 0) { target = cand[AblationRng.Next(0, cand.Count)]; toExit = false; }
                else { target = -1; toExit = true; }
            }
            if (toExit)
            {
                if (sv == null) { target = L.goal; _curBossNear = true; }
                else
                {
                    // 嵐の見方: ボスの点が見えていればそこへ。 見えていなければ、 候補が一番よく見える点へ探しに行く (隠れた位置は読まない)
                    target = sv.Boss >= 0 ? sv.Boss : sv.SearchTarget(at);
                    if (target < 0) { target = L.goal; FreeNavStormSearchFallback++; }   // 候補が尽きた (起きないはず・検算)
                    _curBossNear = sv.Boss >= 0;
                    if (sv.Boss < 0) _stormNavSearchSteps++;
                }
                FreeNavExits[mode]++;
                if (sim.InstabilityMode && _stormNavCutPts < 0)   // [計装] 切り上げた時
                {
                    _stormNavCutPts = sim.Instability; _stormNavCutTurn = sim.Turn;
                    _stormNavCutHpPct = run.playerMaxHP > 0 ? run.playerHP * 100 / run.playerMaxHP : -1;
                    _stormNavCutExitEst = sv != null ? exitStormHp : -1;
                    _stormNavCutStormHp = sim.StormHpPaid;
                }
            }

            // S4: 次に向かう点の戦闘名が分からず、 近ければ測量してから決める (同じ点では 1 回まで・追われている時はしない)
            //   2026-11-24 に測量を物資 1・ターン 0 にした版では、 物資を吸われて Super 19.4% → 11.7% (同じ 2000 シード)。 2026-11-25 に 1 ターン・物資 0 へ戻した
            if (v3.superNav && !toExit && target >= 0 && _freeMapActions <= MaxFreeMapActionsPerFloor
                && hopsFromMe[target] <= FreeMapParams.SurveyRange && surveyAffordable
                && !(sim.FoeAlive && sim.FoeMode == FoeMode.Chase))
            {
                var tn = map.GetNode(map.NodeIdAt(target));
                bool unknownFight = tn != null && !tn.encounterRevealed && (!tn.revealed
                    || tn.EffectiveType == TileType.Battle || tn.EffectiveType == TileType.EliteBattle);
                if (unknownFight && (_navDryOn ? NavDry(-1) : gm.Survey()))
                {
                    _freeMapSurveyAt.Add(at);
                    FreeNavSurveys++;
                    return false;
                }
            }

            // ── 次の 1 歩 ──
            //   嵐の見方: 嵐の中の 1 歩の HP を道の費用に入れる (外を回る道と中を突っ切る道を比べる)
            var stepScope = BotTiming.Enter(BotTiming.Cat.NavStep);
            bool stalled = _freeMapSinceProgress >= FreeMapStallActions || IsOscillating(_freeMapTrail);
            // 既存の固定目標・迂回目標が到着・起動・沈没・到達不能になった時だけ解除する（target 反転で毎歩リセットしない）
            bool IsStillValidTarget(int t)
            {
                if (t < 0 || t == at || t >= nCount || sim.IsSunk(t) || hopsFromMe[t] == int.MaxValue) return false;
                if (t == L.goal || (sv != null && t == sv.Boss)) return true;
                var nd = map.GetNodeByIndex(t);
                return nd != null && !nd.activated;
            }
            if (_freeMapDetourTarget >= 0 && !IsStillValidTarget(_freeMapDetourTarget)) _freeMapDetourTarget = -1;
            if (_freeMapStallLockTarget >= 0 && !IsStillValidTarget(_freeMapStallLockTarget)) _freeMapStallLockTarget = -1;
            if (stalled && !sim.FoeAlive && _freeMapStallLockTarget < 0)
            {
                _freeMapStallLockTarget = target >= 0 && target != at ? target : L.goal;
                _freeMapSinceProgress = 0;
            }
            if (!sim.FoeAlive && _freeMapStallLockTarget >= 0)
                target = _freeMapStallLockTarget;

            int hop;
            if (_navSafeFirstStep >= 0 && _navSafeFirstStep != at && !sim.IsSunk(_navSafeFirstStep) && sim.HasRoad(at, _navSafeFirstStep)
                && _freeMapStallLockTarget < 0 && _freeMapDetourTarget < 0)
            {
                hop = _navSafeFirstStep;
                if (avoid && _freeMapActions <= MaxFreeMapActionsPerFloor)
                    hop = AvoidFoeStep(sim, run, at, target, hop);
            }
            else
            {
                hop = sv != null ? sv.StormStep(at, target) : sim.StepToward(at, target);
                // 行動の上限 (の手前) を過ぎたら避けるのをやめて出口へ真っ直ぐ歩く ── 避け道の往復で層に閉じ込められない
                if (avoid && _freeMapActions <= MaxFreeMapActionsPerFloor && _freeMapStallLockTarget < 0)
                {
                    // 縄張りを出ない追跡者 (2026-11-12): 払える遠回りなら、 縄張りを横切らない道を選ぶ (行き先が縄張りの中なら、 踏む縄張りの点が一番少ない道)
                    hop = TerritoryAwareStep(mm, sim, run, at, target, hopsFromMe, hop, sv);
                    // 新しい点へ着けないまま時間が過ぎたら (または 2 点往復を検知したら)、 行き先を固定して迂回路を引く
                    if (_freeMapDetourTarget < 0 && stalled && sim.FoeAlive)
                    {
                        _freeMapDetourTarget = target >= 0 && target != at ? target : L.goal;
                        _freeMapSinceProgress = 0;
                    }
                    if (_freeMapDetourTarget >= 0)
                    {
                        int d = DetourStep(sim, at, _freeMapDetourTarget);
                        FreeNavDetours[d >= 0 ? 0 : 1]++;
                        if (d >= 0) hop = d;      // 迂回路が無ければ固定目標へ真っ直ぐ歩く (捕まれば戦う)
                        else hop = sv != null ? sv.StormStep(at, _freeMapDetourTarget) : sim.StepToward(at, _freeMapDetourTarget);
                    }
                    else hop = AvoidFoeStep(sim, run, at, target, hop);
                }
            }
            // [計装 2026-11-04] 戦えない HP で、 戦闘マス/見えていない点へ踏み込む 1 歩を理由別に数える
            if (cantFightBlind && hop >= 0 && hop < nCount && _cur?.lowHpRiskSteps != null)
            {
                var hn = map.GetNode(map.NodeIdAt(hop));
                bool battleish = hn != null && !hn.activated
                    && (!hn.revealed || hn.EffectiveType == TileType.Battle || hn.EffectiveType == TileType.EliteBattle || hop == L.goal);
                if (battleish)
                    _cur.lowHpRiskSteps[hop == L.goal ? 3 : toExit ? 2 : hop == target ? 0 : 1]++;
            }
            stepScope.Dispose();
            if (_navDryOn) { if (hop >= 0 && hop != at && sim.CanMoveTo(hop)) _navDryAct = hop; return false; }
            if (hop < 0 || hop == at || !sim.CanMoveTo(hop))
            {
                Finish(Outcome.Deadlock, $"航行マップの層で行き先 {target} へ動けない (Me={at})");
                return true;
            }
            _freeMapPrevNode = at;
            _freeMapLastTarget = toExit ? -1 : target;
            bool moved; using (BotTiming.Enter(BotTiming.Cat.NavBody)) moved = gm.MoveStep(map.NodeIdAt(hop));
            if (!moved)
            {
                Finish(Outcome.Deadlock, $"航行マップの層で {hop} へ動けない");
                return true;
            }
            return false;
        }

        // ── 縄張りの宝 (2026-11-12) ──
        /// <summary>[計装] 縄張りの宝を取りに向かうと決めた層の数 (バッチ累計)。</summary>
        public static long FreeNavTreasureTrips;
        private FreeMapLayout _freeMapTreasureLayout;
        /// <summary>追跡者の戦闘で失う HP の見積もり = その層のエリート戦の平均の損 × この倍率 (追跡者はその層のエリートを土台に強くした専用の敵・§5-9)。 仮置き。</summary>
        private const float PursuerVsEliteHpLoss = 1.6f;
        /// <summary>エリート戦の平均の損が学習から読めない時の値 (最大 HP の割合)。 仮置き。</summary>
        private const double EliteHpLossFallback = 0.25;
        /// <summary>通常の戦闘の平均の損が学習から読めない時の値 (最大 HP の割合)。 仮置き。</summary>
        private const double NormalHpLossFallback = 0.10;

        /// <summary>縄張りの宝を取りに行くか (最小の規則): 宝が残っていて・行った先から出口か店まで歩けて、
        /// 「いまの HP の割合 − 追跡者の戦闘で失う HP の見積もり」が <see cref="territoryTreasureHpMargin"/> 以上の時だけ。
        /// 追跡者を倒した後は見積もり 0。 追跡者の性質は読まない (見積もりは層のエリートから)。</summary>
        private bool WantsTerritoryTreasure(MapManager mm, FreeMapSim sim, int[] hopsFromMe, RunState run, float hpRatio, StormNavView sv = null)
        {
            if (!sim.TreasureAvailable || territoryTreasureHpMargin >= 1f || _freeMapActions > MaxFreeMapActionsPerFloor) return false;
            int t = sim.TreasureNode;
            if (t == sim.Me || sim.IsSunk(t) || hopsFromMe[t] == int.MaxValue) return false;
            if (!SustainableAt(mm, sim, t, run.provision - hopsFromMe[t] * FreeMapParams.MoveSupply, run, sv)) return false;
            int layer = Mathf.Clamp(FloorPlan.OrdinalOf(run.Depth), 0, FloorPlan.LastOrdinal);
            float loss = 0f;
            if (sim.FoeAlive)
            {
                if (!EncounterDangerStats.TryGetKind(layer, 'E', out double mean, out _)) mean = EliteHpLossFallback;
                loss = (float)mean * PursuerVsEliteHpLoss;
            }
            // 宝の点そのものの戦闘 (2026-11-12): 宝は点の起動の前に渡るが、 点が戦闘ならその戦闘も払う。 以前は数えていなかった
            loss += TreasureNodeFightLoss(mm, t, layer, run);
            return hpRatio - loss >= territoryTreasureHpMargin;
        }

        /// <summary>宝の点に着いた時の、 点そのものの戦闘で失う HP の見積もり (最大 HP の割合)。 見えている種別が戦闘・エリートならその見積もり
        /// (戦闘名が開示されていればその名前の学習値)、 種別が見えていなければ通常の戦闘 × 0.7 (Super の計画の見えていない点と同じ扱い)、 それ以外は 0。
        /// 使い切った点は起動しないので 0。</summary>
        private static float TreasureNodeFightLoss(MapManager mm, int t, int layer, RunState run)
        {
            var map = mm?.CurrentMap;
            var n = map?.GetNode(map.NodeIdAt(t));
            if (n == null || n.activated) return 0f;
            char kind; float w = 1f;
            if (!n.revealed) { kind = 'N'; w = 0.7f; }
            else if (n.EffectiveType == TileType.Battle) kind = 'N';
            else if (n.EffectiveType == TileType.EliteBattle) kind = 'E';
            else return 0f;
            string key = n.revealed && n.encounterRevealed ? EncounterDangerStats.KeyOf(n, run.Depth) : null;
            if (!(key != null && EncounterDangerStats.TryGet(key, out _, out double mean, out _, out _))
                && !EncounterDangerStats.TryGetKind(layer, kind, out mean, out _))
                mean = kind == 'E' ? EliteHpLossFallback : NormalHpLossFallback;
            return (float)mean * w;
        }

        /// <summary>[計装] 縄張りを横切らない遠回りで、 最短の道の 1 歩と違う 1 歩を選んだ回数 / 遠回りが長すぎるか払えずに最短の道のまま縄張りを踏んだ回数 (バッチ累計)。</summary>
        public static long FreeNavTerritoryDetours, FreeNavTerritoryDetourRefused;

        /// <summary>縄張りを横切らない次の 1 歩 (2026-11-12)。 縄張りを出ない追跡者が生きている層で、
        /// 踏む縄張りの点が一番少なく・その中で一番短い道 (<see cref="FreeMapSim.StepAvoidingTerritory"/>) を、
        /// 最短の道より <see cref="navTerritoryDetour"/> 歩長いところまで・行った先から出口か店まで歩ける時 (<see cref="Sustainable"/>) だけ選ぶ。
        /// 選べなければ <paramref name="direct"/> (最短の道の 1 歩) のまま。 旧い作り (<c>Leashed = false</c>) と −1 では何もしない。</summary>
        private int TerritoryAwareStep(MapManager mm, FreeMapSim sim, RunState run, int at, int target, int[] hopsFromMe, int direct, StormNavView sv = null)
        {
            if (navTerritoryDetour < 0 || !sim.Leashed || !sim.FoeAlive || target < 0 || target == at) return direct;
            if (hopsFromMe[target] == int.MaxValue) return direct;
            int step = sim.StepAvoidingTerritory(at, target, out int hops, out int terr);
            if (step == at || hops == int.MaxValue) return direct;
            // 同じ 1 歩か、 最短の道より踏む縄張りの点が減らないなら最短のまま
            if (step == direct || terr >= TerritoryStepsOnShortest(sim, at, target)) return direct;
            int extra = hops - hopsFromMe[target];
            bool afford = extra <= navTerritoryDetour
                && SustainableAt(mm, sim, target, run.provision - hops * FreeMapParams.MoveSupply, run, sv);
            if (!afford) { FreeNavTerritoryDetourRefused++; return direct; }
            FreeNavTerritoryDetours++;
            return step;
        }

        /// <summary>最短の道 (<see cref="FreeMapSim.StepToward"/> をたどった道) で踏む縄張りの点の数 (at を含めず target を含む)。</summary>
        private static int TerritoryStepsOnShortest(FreeMapSim sim, int at, int target)
        {
            int c = 0, cur = at;
            for (int guard = 0; guard < 200 && cur != target; guard++)
            {
                int nx = sim.StepToward(cur, target);
                if (nx == cur) break;
                cur = nx;
                if (sim.InTerritory(cur)) c++;
            }
            return c;
        }

        /// <summary>[測定 2026-11-12・#35] 恐れの範囲 (歩)。 動かない追跡者はその点だけを怖がる。</summary>
        private int FearRange() => FoeLooksStatic() ? 1 : System.Math.Max(1, navFearRange);

        /// <summary>[測定 2026-11-12・#35] 恐れの重み: 推定した追跡者の位置から <paramref name="r"/> 歩より近いほど大きい (r − 歩数・0 以上)。</summary>
        private static float FearCloseness(int[] foeHops, int node, int r)
        {
            int h = node >= 0 && node < foeHops.Length ? foeHops[node] : int.MaxValue;
            return h == int.MaxValue ? 0f : System.Math.Max(0, r - h);
        }

        /// <summary>[測定 2026-11-12・#35] 追跡者の位置から各点への歩数。 見えている (素の視界・測量で書き込んだ範囲) 時だけ。 見えていなければ null。
        /// 見えていない位置そのものは読まない (人と同じ情報だけ・2026-11-24 に魔石の段と方角からの推定は魔石ごと廃止)。</summary>
        private int[] FearFoeHops(FreeMapSim sim, int at)
            => sim.FoeAlive && sim.FoeVisible ? sim.HopsFrom(sim.FoeNode) : null;

        /// <summary>見えている追跡者および使い魔を避けて、 次の 1 歩を選び直す。
        /// 既定の一歩 <paramref name="preferred"/> が安全ならそのまま早期リターンし、 縄張り境界での不要な 2 点往復を防ぐ。</summary>
        private int AvoidFoeStep(FreeMapSim sim, RunState run, int at, int target, int preferred)
        {
            if (!sim.FoeAlive) return preferred;

            // 見えている使い魔（プレイヤーと同じ視界規則のみ参照）
            List<int[]> famHops = null;
            foreach (var f in sim.VisibleFamiliars())
            {
                if (sim.Leashed && !sim.InTerritory(f.pos)) continue;
                if (famHops == null) famHops = new List<int[]>(2);
                famHops.Add(sim.HopsFrom(f.pos));
            }

            bool foeVis = sim.FoeVisible;
            if (!foeVis && famHops == null) return preferred;

            // 縄張りを出ない追跡者: 縄張りの外の点は追跡者も使い魔も来ないのでそのまま踏む
            if (sim.Leashed && !sim.InTerritory(preferred)) return preferred;

            bool staticFoe = foeVis && FoeLooksStatic();
            int[] dFoe = foeVis && !staticFoe ? sim.HopsFrom(sim.FoeNode) : null;

            double DangerAt(int node)
            {
                if (sim.Leashed && !sim.InTerritory(node)) return 0.0;
                double d = 0.0;
                if (foeVis)
                {
                    if (staticFoe)
                    {
                        if (node == sim.FoeNode) d += (FoeAvoidHops + 1) * 4.0;
                    }
                    else
                    {
                        int step = dFoe[node] == int.MaxValue ? 99 : dFoe[node];
                        if (step <= FoeAvoidHops) d += (FoeAvoidHops + 1 - step) * 4.0;
                    }
                }
                if (famHops != null)
                {
                    for (int k = 0; k < famHops.Count; k++)
                    {
                        int fs = famHops[k][node] == int.MaxValue ? 99 : famHops[k][node];
                        if (fs == 0) d += 12.0;
                        else if (fs == 1) d += 5.0;
                    }
                }
                if (sim.StormMode && run != null && run.playerHP <= sim.StormHpFor(node))
                    d += 100.0;
                return d;
            }

            // 既定の一歩が安全ならそのまま返す（非追跡時の縄張り境界 2 点往復を根本防止）
            if (preferred >= 0 && sim.CanMoveTo(preferred) && DangerAt(preferred) <= 0.0)
                return preferred;

            // 動かない追跡者かつ使い魔無し: その点だけ避ける
            if (staticFoe && famHops == null)
                return preferred != sim.FoeNode ? preferred : FirstSafeNeighbor(sim, at, target, sim.FoeNode, preferred);

            var toTarget = sim.HopsFrom(target);
            var nbrs = sim.Neighbors(at);
            int best = preferred; double bestScore = double.NegativeInfinity;
            double baseline = toTarget[at];
            bool chased = sim.FoeMode == FoeMode.Chase;
            foreach (int c in nbrs)
            {
                if (!sim.CanMoveTo(c)) continue;
                if (chased && c != preferred && !(toTarget[c] < baseline)) continue;
                double danger = DangerAt(c);
                double progress = toTarget[c] == int.MaxValue ? -50 : baseline - toTarget[c];   // 近づけば +1
                double backPen = (c == _freeMapPrevNode && c != preferred) ? 1.5 : 0.0;       // 直前点への単純往復を抑止
                double score = progress * 2.0 - danger - backPen + (c == preferred ? 0.01 : 0.0);
                if (score > bestScore + 1e-9) { bestScore = score; best = c; }
            }
            return best;
        }

        /// <summary>見えている時だけ追跡者の位置を記録する (見えていない位置は読まない)。 足止め中 (囮罠) や縄張り外待機の静止は数えない。</summary>
        private void ObserveFoe(FreeMapSim sim)
        {
            if (!sim.FoeAlive || !sim.FoeVisible || sim.FoeFreezeTurns > 0) return;
            if (sim.Turn == _foeSeenTurn) return;   // ターンが進んでいない (囮罠を置いただけ) なら数えない
            _foeSeenTurn = sim.Turn;
            if (_foeSeenAt == sim.FoeNode)
            {
                // 縄張り制で自分が縄張り外にいて追跡者が待機中 (Patrol 等) のときは「動かない性質」と誤認しない
                if (!sim.Leashed || sim.FoeMode == FoeMode.Chase || sim.InTerritory(sim.Me))
                    _foeSeenStill++;
            }
            else { if (_foeSeenAt >= 0) _foeSeenMove = true; _foeSeenAt = sim.FoeNode; _foeSeenStill = 0; }
        }

        /// <summary>この層の追跡者は動かないと見てよいか (一度も動くのを見ておらず、 同じ位置を続けて見た)。</summary>
        private bool FoeLooksStatic() => !_foeSeenMove && _foeSeenStill >= FoeStillToStatic;

        /// <summary>行き先までの迂回路の最初の 1 歩。 追跡者の近く (動かないならその点だけ) を通らない最短の道。
        /// 追跡者の位置は、 見えていればその位置・見えていなければ最後に見た位置。 迂回路が無ければ -1。</summary>
        private int DetourStep(FreeMapSim sim, int at, int target)
        {
            int foe = sim.FoeVisible ? sim.FoeNode : _foeSeenAt;
            if (foe < 0) return -1;
            int keep = FoeLooksStatic() ? 0 : FoeAvoidHops;
            var dFoe = sim.HopsFrom(foe);
            int n = dFoe.Length;
            bool Blocked(int v) => v != target && dFoe[v] != int.MaxValue && dFoe[v] <= keep
                                   && (!sim.Leashed || sim.InTerritory(v));   // 縄張りを出ない追跡者: 縄張りの外は塞がない
            // 行き先から逆に広げて、 自分の隣のうち一番近いものを選ぶ (決定的: 同点は添字の小さい方)
            var dist = new int[n];
            for (int i = 0; i < n; i++) dist[i] = int.MaxValue;
            var q = new Queue<int>();
            dist[target] = 0; q.Enqueue(target);
            while (q.Count > 0)
            {
                int u = q.Dequeue();
                foreach (int v in sim.Neighbors(u))
                {
                    if (dist[v] != int.MaxValue || sim.IsSunk(v)) continue;
                    if (v != at && Blocked(v)) continue;
                    dist[v] = dist[u] + 1; q.Enqueue(v);
                }
            }
            int best = -1, bd = int.MaxValue;
            foreach (int c in sim.Neighbors(at))
            {
                if (!sim.CanMoveTo(c) || Blocked(c) || dist[c] == int.MaxValue) continue;
                if (dist[c] < bd || (dist[c] == bd && c < best)) { bd = dist[c]; best = c; }
            }
            return best;
        }

        /// <summary>avoid を踏まずに行き先へ近づく隣 (無ければ <paramref name="fallback"/>)。</summary>
        private static int FirstSafeNeighbor(FreeMapSim sim, int at, int target, int avoid, int fallback)
        {
            var toTarget = sim.HopsFrom(target);
            int best = -1, bd = int.MaxValue;
            foreach (int c in sim.Neighbors(at))
            {
                if (c == avoid || !sim.CanMoveTo(c) || toTarget[c] == int.MaxValue) continue;
                if (toTarget[c] < bd || (toTarget[c] == bd && c < best)) { bd = toTarget[c]; best = c; }
            }
            return best >= 0 ? best : fallback;
        }

        private static int CountConsumable(RunState run, string id)
        {
            int n = 0;
            if (run?.ownedConsumables != null) foreach (var c in run.ownedConsumables) if (c == id) n++;
            return n;
        }

        private static bool HasConsumable(RunState run, string id)
        {
            if (run?.ownedConsumables == null) return false;
            foreach (var c in run.ownedConsumables) if (c == id) return true;
            return false;
        }

        /// <summary>追跡者の戦闘の頭で逃げるか: HP が少なければ逃げる。</summary>
        private static bool ShouldFleePursuer(RunState run, GameManager gm)
        {
            if (run == null || gm == null || !gm.InPursuerCombat || run.playerMaxHP <= 0) return false;
            return (float)run.playerHP / run.playerMaxHP < PursuerFleeHpRatio;
        }
    }
}
