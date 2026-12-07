using System.Collections.Generic;
using GameLoop;
using MapSystem;
using MapSystem.FreeMove;
using UnityEngine;

namespace AutoTest
{
    /// <summary>
    /// <b>Super の航行 = 層の回り方の計画 (2026-11-06)</b>。 旧来は「価値 ÷ 歩数 が最大の 1 点」へ向かう貪欲で、 どの層でも約 17 戦していた。
    ///
    /// <para><b>物差し</b>: 「このランのクリアの対数オッズ」の増減。 重みは実測 (Tools/macro_value.py・Optimal 10,000 ラン) から作る:
    /// HP の価値は層で大きく違う (ボス前の HP 75% 以上 vs 50〜75% で 深さ 5 は約 3 倍・深さ 3 はわずか)。
    /// 品の価値は深さが進むほど下がる。 金の価値はその深さの物価で品へ換算した値 (物価が 4 倍の終盤の金は安い)。</para>
    ///
    /// <para><b>計画</b>: 近い未使用の点から <see cref="MacroDepth"/> 手先までの回り方を全部試し、 価値の合計が最大の列の最初の点へ向かう。
    /// 手ごとに HP と金を動かすので「休んでから戦う」「稼いでから店へ」が比べられる。 どの回り方も得にならなければ層を出る。
    /// 歩くたびに立て直す。 種別の見えていない点は平均として扱い、 開示されていない情報は読まない。</para>
    /// </summary>
    public partial class AutoRunner
    {
        /// <summary>2026-11-10: 3 → 5 (上限が小さい時に「店 → 周辺 → 次の店」の鎖を組めるように)。</summary>
        private const int MacroDepth = 5;
        private const int MacroCandidates = 10;

        // 序数 (0 ファーム / 1〜5 = 深さ 1,3,5,6,7) ごとの重み。 対数オッズ。
        //   実測の係数そのままでは HP を重く見すぎ、 品が足りずヴェスカで負けた (観測の係数は「今の方策の下での」値で、 最終層の必要量を映さない)。
        //   掃引 (同じシード): HP ×1・品 ×1 = 10.7% → HP ×0.25・品 ×3 = 17.9% (基準 12.2%)。 この比で焼いた。
        private static readonly float[] MacroHpPer10 = { 0.000f, 0.025f, 0.015f, 0.058f, 0.030f, 0.025f };
        private static readonly float[] MacroItem    = { 0.90f, 0.90f, 0.78f, 0.66f, 0.48f, 0.30f };
        private static readonly float[] MacroPrice   = { 12f, 14f, 20f, 30f, 42f, 60f };
        /// <summary>金の価値の割引 (すぐ品に換えられるとは限らない)。</summary>
        private const float MacroGoldDiscount = 0.6f;
        /// <summary>死ぬことの損失 (対数オッズ)。 HP が少ないほど同じ敗北率でも危険なので、 敗北率に HP の余裕の逆数を掛ける。</summary>
        private const float MacroDeathCost = 3f;
        private const float MacroStepCost = 0.004f;

        /// <summary>種別が見えていない点を通常の戦闘の何倍として見積もるか (<see cref="MacroGain"/>・嵐の航行の着いた点のポイントの見込みも同じ重み)。</summary>
        private const float MacroUnknownWeight = 0.7f;

        /// <summary>toil = 〈徒労〉で通常の戦闘の報酬が止まっている残り (<see cref="NavToilRewardless"/>・0 = 止まっていない)。 計画の中で通常の戦闘に勝つと形に従って減る。
        /// pts / stormMul = 嵐の航行 (口 navStormAware) だけが使う: 計画の中の不安定化の累計の見込みと、 その点の戦闘が嵐の中で始まる時の被ダメの倍率 (0 = 嵐の外・口が切れている)。
        /// 第 2 巡 (口 navStormFightModel / navStormFightDeath / navStormExitDeath・既定は全部 0 / false = 第 1 巡と同じ):
        /// stormAdd = 嵐の中の戦闘で増える損 (最大 HP の割合・倍率の代わり)・hpTail = 戦闘の死を HP に合わせて読む・trackVar = 計画の中の HP の散らばりを数える・var = その分散 (割合²)。</summary>
        private struct MacroSim
        {
            public float hp; public float coins; public float supply; public float cap; public int toil; public float pts; public float stormMul;
            public float stormAdd; public bool hpTail, trackVar; public float var;
        }

        /// <summary>次に向かう点。 どの回り方も得にならなければ -1 (層を出る)。
        /// <paramref name="sv"/> = 嵐の見方 (口 navStormAware・嵐の層だけ・null = 今までと同じ計算)。 渡された時は、 隠れたボスの点を読まず (出口の歩数は <see cref="StormNavView.ExitHops"/>)、
        /// 計画の値を「出口へ今すぐ向かう」との差で比べる: 回り方の値 = Σ(点の値 − 嵐の HP の損) − (回った後の出口の嵐の代償 − 今の出口の嵐の代償) (<see cref="StormExitCost"/>)。</summary>
        private int MacroTarget(GameManager gm, MapManager mm, FreeMapSim sim, FreeMapLayout L, int at, int[] hopsFromMe, RunState run, StormNavView sv = null)
        {
            _navSafeFirstStep = -1;
            var map = mm.CurrentMap;
            int layer = Mathf.Clamp(FloorPlan.OrdinalOf(run.Depth), 0, MacroHpPer10.Length - 1);
            var cands = new List<int>(MacroCandidates);
            foreach (var n in map.GetAllNodes())
            {
                if (n.index < 0 || n.index == at || n.index == (sv == null ? L.goal : sv.Boss) || n.index == L.start) continue;
                if (n.activated || sim.IsSunk(n.index) || hopsFromMe[n.index] == int.MaxValue) continue;
                cands.Add(n.index);
            }
            if (cands.Count == 0) return -1;
            cands.Sort((a, b) => hopsFromMe[a] != hopsFromMe[b] ? hopsFromMe[a].CompareTo(hopsFromMe[b]) : a.CompareTo(b));
            if (cands.Count > MacroCandidates)
            {
                // 前回選んだ未起動目標が Top-10 境界で脱落して毎歩フリップするのを防ぐ
                int keepIdx = _freeMapLastTarget >= 0 ? cands.IndexOf(_freeMapLastTarget) : -1;
                if (keepIdx >= MacroCandidates)
                    cands[MacroCandidates - 1] = cands[keepIdx];
                cands.RemoveRange(MacroCandidates, cands.Count - MacroCandidates);
            }

            // 点どうしの歩数
            var dist = new Dictionary<int, int[]>(cands.Count + 1) { [at] = hopsFromMe };
            foreach (int c in cands) dist[c] = sim.HopsFrom(c);
            int[] toGoal = sv == null ? sim.HopsFrom(L.goal) : sv.ExitHops;

            var start = new MacroSim
            {
                hp = run.playerMaxHP > 0 ? (float)run.playerHP / run.playerMaxHP : 1f,
                coins = run.coins,
                supply = NavSupply(run, sim),      // 近道の残り (ただで動ける回数) を含める
                cap = run.provisionCap,
                toil = NavToilRewardless(run),     // 〈徒労〉(2026-11-14・口 navToilAware): 通常の戦闘の報酬を 0 と見る残り
                pts = sv != null ? sv.Points : 0,
            };
            // ── 嵐の航行 (2026-11-14・口 navStormAware): 判断ごとに 1 回だけ求める ──
            var storm = sv != null ? new StormCostCtx(this, sv, run, layer) : null;
            if (storm != null) storm.Prepare(ref start);   // 第 2 巡の口 (既定は何もしない)
            float exit0 = storm != null ? storm.ExitCost(at, start) : 0f;
            // 補給できる店 (まだ入っていない・種別が見えている)。 計画の中で寄った店は used で外れる
            var shops = new List<int>();
            foreach (var n in map.GetAllNodes())
                if (n.index >= 0 && !n.activated && n.revealed && !sim.IsSunk(n.index) && n.EffectiveType == TileType.Shop && !n.isFalseMerchant)
                    shops.Add(n.index);
            int fearR = navFearMacro > 0f ? FearRange() : 0;
            int[] fearHops = fearR > 0 ? FearFoeHops(sim, at) : null;   // [測定 2026-11-12・#35] 恐れ (計画の中の各点に掛ける)
            bool d6 = layer == D6Layer && (navD6HpFloorPct > 0 || navD6NoElite || navD6NoStormFight);
            float best = 0f; int bestFirst = -1;
            bool useUnav = IsUltraMacroActive && UltraNavPolicy.IsLoaded;
            var bestByI0 = useUnav ? new float[cands.Count] : null;
            if (bestByI0 != null) for (int i = 0; i < bestByI0.Length; i++) bestByI0[i] = float.NegativeInfinity;
            var used = new bool[cands.Count];

            // ── 速度 (2026-11-10・結果は変えない): 判断ごとに 1 回だけ求めて使い回す ──
            //   ・終点がボスか (残す HP) ── 以前は並びを評価するたびに文字列の ID で終点を引き直していた
            //   ・候補の点 (MapNode) と、 そこからの歩数の表 ── 以前は毎回 文字列の ID / 辞書で引いていた
            //   ・店が候補の何番目か ── 以前は毎回リストを先頭から探していた
            float reserve = run.playerMaxHP * (LayerHasBoss(mm) ? 0.75f : 0.25f);
            int WalkSteps(float hpFrac) => run == null || run.playerMaxHP <= 0 ? 0
                : Mathf.Max(0, Mathf.FloorToInt(((hpFrac >= 0f ? hpFrac * run.playerMaxHP : run.playerHP) - reserve) / FreeMapParams.HpPerSupply));   // HpWalkSteps と同じ式
            var candNode = new MapNode[cands.Count];
            var candDist = new int[cands.Count][];
            var candLook = new FightLook[cands.Count];   // 速度 (2026-11-21): 戦闘の学習値 (文字列の鍵で引く) を候補ごとに 1 回だけ
            for (int i = 0; i < cands.Count; i++) { candNode[i] = map.GetNode(map.NodeIdAt(cands[i])); candDist[i] = dist[cands[i]]; candLook[i] = FightLookOf(candNode[i], layer, run); }
            var shopCi = new int[shops.Count];
            for (int k = 0; k < shops.Count; k++) shopCi[k] = cands.IndexOf(shops[k]);
            // 持ち越す物資の値 (2026-11-21・段 3): 物資は層をまたいで残る (RunState.provision はランの頭でしか満たさない) ので、
            //   出口に着いた時に残る物資 1 につき、 次の層で HP を払わずに歩ける分 (1 歩 = HP HpPerSupply・HpWalkSteps と同じ換算) を次の層の HP の重みで足す。
            //   比べる相手 (今すぐ出口へ = 値 0) との差で足す。 最後の層 (次の層が無い) は 0。
            //   shortcut: 近道の残り (ただで動ける回数) は持ち越さないので、 層の頭の分を全部引く (使い切っていない分の持ち越しを少なめに見る)。
            int nextLayer = layer + 1;
            float carryW = nextLayer < MacroHpPer10.Length && run.playerMaxHP > 0
                ? MacroHpPer10[nextLayer] * 10f * FreeMapParams.HpPerSupply / (FreeMapParams.MoveSupply * (float)run.playerMaxHP) : 0f;
            int freeSupply = sim != null ? sim.FreeMovesLeft * FreeMapParams.MoveSupply : 0;
            float Carry(float supply, int exitSteps) => exitSteps == int.MaxValue ? 0f
                : carryW * Mathf.Clamp(supply - freeSupply - exitSteps * FreeMapParams.MoveSupply, 0f, run.provisionCap);
            float carry0 = Carry(start.supply, toGoal[at]);

            // 速度 (2026-11-22・結果は変えない): 枝刈り。 枝の下の残り r 手の値の和は「点ごとの値の上限」の大きい順 r 個の和を超えない。
            //   上限は状態に依らない: 戦闘 = 報酬 − 素の被ダメ (嵐は損を増やすだけ・死の項 ≧ 0)・休む = 0.3 回復・店 = 持ち得る金の全部を品へ・歩数 / 嵐の歩く損 / 恐れ ≧ 0。
            //   それに出口の代償 ≧ 0 (exit0 を足し戻す) と持ち越しの最大を足しても今の best を超えないなら、 その枝の下では best も最初の点も変わらない。
            //   上限の前提 (重み ≧ 0・学習の損と敗北率 ≧ 0 など) が崩れる設定では切らない。
            float snowB = EffectiveWiringSkill == WiringSkill.Super ? navSnowball : 0f;
            float wHpB = MacroHpPer10[layer] * 10f * (layer == D6Layer ? navD6HpWeightMul : 1f);
            if (snowB > 0f && layer <= 2) wHpB *= Mathf.Clamp(1f - 0.30f * snowB, 0.45f, 1f);
            float wItemB = MacroItem[layer] * (snowB > 0f ? 1f + 0.18f * Mathf.Max(0, 4 - layer) * snowB : 1f);
            float wGoldB = wItemB / MacroPrice[layer] * MacroGoldDiscount;
            float vaneB = run.OwnsPassive(ItemIds.MacroVane) ? Mathf.Max(0f, GameManager.VaneGold) * wGoldB : 0f;
            bool canPrune = wHpB >= 0f && wGoldB >= 0f && navStormPointPrice == 0f && navFearMacro >= 0f && (storm == null || storm.BoundsNonNeg);
            var ub = new float[cands.Count];
            var isShop = new bool[cands.Count];
            float shopCoef = Mathf.Max(0f, wItemB / Mathf.Max(1f, MacroPrice[layer]) - wGoldB);
            float deathMulB = Mathf.Clamp(0.8f / Mathf.Max(0.05f, Mathf.Max(1f, start.hp)), 0.5f, 4f);
            for (int i = 0; i < cands.Count && canPrune; i++)
            {
                var n = candNode[i];
                if (n == null) continue;
                bool fight = !n.revealed || n.EffectiveType == TileType.Battle || n.EffectiveType == TileType.EliteBattle;
                if (fight)
                {
                    if (!(candLook[i].mean >= 0.0 && candLook[i].lose >= 0.0)) { canPrune = false; break; }
                    bool elite = n.revealed && n.EffectiveType == TileType.EliteBattle;
                    float w = n.revealed ? 1f : MacroUnknownWeight;
                    // 死の項の下限 = 敗北率 × 死の損 × (HP の余裕の逆数の下限)。 計画の中の HP は max(今, 1) を超えない (休むは 1 までしか戻さない)。
                    //   嵐は敗北率を下げない (倍率 ≧ 1・足す量は損の平均 ≧ 1e-6 の時だけ比が 1 以上) ので、 その前提が立つ点だけ数える
                    double lose = candLook[i].lose;
                    float deathMin = lose <= 1.0 && (storm == null || candLook[i].mean >= 1e-6) ? (float)lose * MacroDeathCost * deathMulB : 0f;
                    float snowAddB = snowB > 0f ? (elite ? 0.25f : 0.18f) * wItemB * snowB : 0f;
                    ub[i] = ((elite ? 20f : 10f) * wGoldB + (elite ? CombatRewards.EliteDropRate * wItemB : 0f) + snowAddB - wHpB * (float)candLook[i].mean - deathMin) * w + vaneB * w - MacroStepCost;
                    continue;
                }
                switch (n.EffectiveType)
                {
                    case TileType.Rest: ub[i] = (MacroHpPer10[layer] * 10f * (layer == D6Layer ? navD6HpWeightMul : 1f)) * 0.3f + 0.02f + (snowB > 0f ? 0.25f * wItemB * snowB : 0f); break;
                    case TileType.Shop: isShop[i] = true; break;
                    case TileType.Treasure: ub[i] = wItemB * (CombatRewards.TreasurePassiveRate + 0.5f * (1f - CombatRewards.TreasurePassiveRate)); break;
                    case TileType.Exchange: ub[i] = 0.05f; break;
                    case TileType.Event: case TileType.SupplyDepot: ub[i] = 0.02f; break;
                }
            }
            float goldPerStepB = 20f + (vaneB > 0f ? Mathf.Max(0f, GameManager.VaneGold) : 0f);   // 1 手で増え得る金の最大 (精鋭の報酬 + 風見鶏)
            float tailB = (storm != null ? exit0 : 0f) + Mathf.Max(0f, carryW * Mathf.Max(0f, run.provisionCap)) - carry0 + 1e-3f;   // 1e-3 = 浮動小数の丸めの余裕
            var topB = new float[MacroDepth];
            // 残り r 手で足せる値の上限 (使っていない点の上限の大きい順 r 個・正の分だけ)
            float BoundOf(int r, float coins)
            {
                int k = 0;
                float shopV = shopCoef * (coins + r * goldPerStepB);
                for (int j = 0; j < cands.Count; j++)
                {
                    if (used[j]) continue;
                    float v = isShop[j] ? shopV : ub[j];
                    if (!(v > 0f)) continue;
                    int p = k < r ? k++ : r;
                    if (p == r) { if (v <= topB[r - 1]) continue; p = r - 1; }
                    while (p > 0 && topB[p - 1] < v) { topB[p] = topB[p - 1]; p--; }
                    topB[p] = v;
                }
                float sum = 0f;
                for (int j = 0; j < k; j++) sum += topB[j];
                return sum;
            }

            void Search(int from, int[] dFrom, MacroSim s, float acc, int first, int firstI0, int depth)
            {
                for (int i = 0; i < cands.Count; i++)
                {
                    if (used[i]) continue;
                    int fi0 = firstI0 < 0 ? i : firstI0;
                    float pruneRef = bestByI0 != null ? bestByI0[fi0] : best;
                    // 枝刈り (上の BoundOf と同じ上限): 最後の手は、 その点の上限を足しても best を超えないなら評価しない
                    if (canPrune && depth == MacroDepth - 1 && acc + (isShop[i] ? shopCoef * s.coins : ub[i]) + tailB <= pruneRef + 1e-6f) continue;
                    int c = cands[i];
                    int steps = dFrom[c];
                    if (steps == int.MaxValue) continue;
                    var ns = s;
                    int moveCost = SupplyOnPath(sim, from, c, steps);
                    if (moveCost == int.MaxValue) continue;
                    ns.supply -= moveCost;
                    if (toGoal[c] == int.MaxValue) continue;
                    // 2026-11-10: 物資が尽きた分は HP で払って歩く (1 歩 HP HpPerSupply)。 残す HP を割るなら行かない
                    if (ns.supply < 0)
                    {
                        ns.hp -= -ns.supply * FreeMapParams.HpPerSupply / Mathf.Max(1f, run.playerMaxHP);
                        ns.supply = 0;
                        if (WalkSteps(ns.hp) <= 0 && ns.hp * run.playerMaxHP < reserve) continue;
                    }
                    // 嵐の航行: 歩く間の嵐の HP (輪の縮みを歩数ごとに)・着いた点の戦闘が嵐の中か
                    float stormWalk = 0f;
                    if (storm != null && !storm.Walk(from, c, candNode[i], ref ns, out stormWalk)) continue;
                    // [測定 2026-11-18・第 4 層の踏み込み過ぎの検証] 控えの口 (既定は全部切 = 何もしない)
                    if (d6 && D6Skips(candNode[i], c, ns, storm)) continue;
                    float gain = MacroGain(candNode[i], layer, run, ref ns, in candLook[i]) - steps * MacroStepCost - stormWalk;
                    if (storm != null)
                    {
                        float pts0 = ns.pts;
                        storm.Arrive(candNode[i], ref ns);
                        gain -= navStormPointPrice * (ns.pts - pts0);   // [測定 2026-11-18] 1 点の値段 (既定 0 = 今までと同じ)
                    }
                    if (fearHops != null) gain -= navFearMacro * FearCloseness(fearHops, c, fearR);
                    // 2026-11-09: 踏んだ後に「出口」か「まだ寄っていない補給できる店」まで歩けるか (店で買い足す前提の計画)
                    //   嵐の航行: 出口までの道で払う嵐の HP (見込み) を、 HP で歩ける分から先に引く（嵐致死は不可）
                    var ex = storm != null ? storm.ExitOf(c, ns) : default;   // 速度 (2026-11-21): 出口の見込みを 1 回だけ引く (下の ExitCost と同じ値)
                    float exitHpLeft = storm != null ? ns.hp - storm.ExitHpFrac(ex) : ns.hp;
                    int exitSandExtra = sim.StormMode && sim.Weather == WeatherKind.Sand && !sim.Perks.ignoreSand && storm != null && storm.ExitHpFrac(ex) > 0f
                        ? Mathf.CeilToInt(storm.ExitHpFrac(ex) * run.playerMaxHP / Mathf.Max(1, FreeMapParams.StormHpAt(sim.Floor))) * FreeMapParams.StormSandSupply
                        : 0;
                    bool ok = exitHpLeft > 0f && ns.supply + WalkSteps(exitHpLeft) >= toGoal[c] * FreeMapParams.MoveSupply + exitSandExtra + FreeMapExitMargin;
                    if (!ok && ns.coins >= FreeMapParams.ProvisionPrice)
                    {
                        int[] dc = candDist[i];
                        for (int k = 0; k < shops.Count; k++)
                        {
                            int sh = shops[k];
                            if (sh == c) continue;
                            int ci = shopCi[k];
                            if (ci >= 0 && used[ci]) continue;
                            int shCost = dc[sh] != int.MaxValue ? SupplyOnPath(sim, c, sh, dc[sh]) : int.MaxValue;
                            if (shCost != int.MaxValue && ns.supply >= shCost) { ok = true; break; }
                        }
                    }
                    if (!ok) continue;
                    float total = acc + gain;
                    // 嵐の航行: 「ここで切り上げて出口へ」との差。 回った後の出口の代償が、 今すぐ出口へ向かう代償より増えた分を引く
                    float score = (storm != null ? total - (storm.ExitCost(ex, ns) - exit0) : total) + Carry(ns.supply, toGoal[c]) - carry0;
                    int f = first < 0 ? c : first;
                    if (bestByI0 != null && score > bestByI0[fi0] + 1e-6f) bestByI0[fi0] = score;
                    // 前回目標と同じ初手に軽いヒステリシスを与え、僅差での毎歩フリップ (4⇄7 往復) を防ぐ
                    float cmpScore = score + (f == _freeMapLastTarget && score > 0f ? 0.015f : 0f);
                    if (cmpScore > best + 1e-6f) { best = cmpScore; bestFirst = f; }
                    if (depth + 1 < MacroDepth && ns.hp > 0f)
                    {
                        used[i] = true;
                        float pRef2 = bestByI0 != null ? bestByI0[fi0] : best;
                        if (!canPrune || total + BoundOf(MacroDepth - depth - 1, ns.coins) + tailB > pRef2 + 1e-6f)
                            Search(c, candDist[i], ns, total, f, fi0, depth + 1);
                        used[i] = false;
                    }
                }
            }
            Search(at, hopsFromMe, start, 0f, -1, -1, 0);
            if (storm != null) StormLastBest = best;
            if (useUnav)
            {
                if ((UltraNavPolicy.Scope & 1) != 0)
                    bestFirst = UltraChooseNavV2(run, map, sim, L, layer, cands, candNode, candDist, candLook, hopsFromMe, toGoal, at, start.supply, sv, bestByI0, best, bestFirst, out _navSafeFirstStep);
                else
                    bestFirst = UltraChooseNav(run, sim, cands, candNode, candLook, hopsFromMe, toGoal, at, start.supply, sv, bestByI0, best, bestFirst);
            }
            return bestFirst;
        }

        /// <summary>第 4 層 (深さ 6) の序数 (<see cref="MacroHpPer10"/> の添字)。</summary>
        private const int D6Layer = 4;

        /// <summary>[測定 2026-11-18・第 4 層の踏み込み過ぎの検証] 控えの口 (<see cref="navD6HpFloorPct"/> / <see cref="navD6NoElite"/> / <see cref="navD6NoStormFight"/>) で、
        /// 計画の中で点 <paramref name="n"/> (添字 <paramref name="c"/>) へ着いた状態 <paramref name="s"/> (歩いた後・戦う前) のとき、 その点を回り方に入れないか。
        /// 戦闘の点 = 通常・精鋭・種別の見えていない点 (<see cref="MacroGain"/> が戦闘として見積もる点)。 乱数は引かない。</summary>
        private bool D6Skips(MapNode n, int c, MacroSim s, StormCostCtx storm)
        {
            if (n == null) return false;
            bool elite = n.revealed && n.EffectiveType == TileType.EliteBattle;
            bool fight = !n.revealed || elite || n.EffectiveType == TileType.Battle;
            if (!fight) return false;
            if (navD6NoElite && elite) return true;
            if (navD6HpFloorPct > 0 && s.hp * 100f < navD6HpFloorPct) return true;
            if (navD6NoStormFight && storm != null && storm.InStorm(c, s)) return true;
            return false;
        }

        /// <summary>[計装] 嵐の航行で、 直近の判断の一番良い回り方の値 (「出口へ今すぐ」との差・対数オッズ)。 0 以下なら出口へ切り上げた。</summary>
        private float StormLastBest;

        /// <summary>死の見込み (対数オッズ): 敗北率 × <see cref="MacroDeathCost"/> × HP の余裕の逆数 (<see cref="MacroFight"/> の死の項と同じ式)。</summary>
        private static float MacroDeathRisk(double lose, float hp)
        {
            float hp0 = Mathf.Max(0.05f, hp);
            return (float)lose * MacroDeathCost * Mathf.Clamp(0.8f / hp0, 0.5f, 4f);
        }

        /// <summary>
        /// 嵐の航行の代償 (2026-11-14・口 navStormAware)。 単位は Super の計画と同じ「クリアの対数オッズ」(<see cref="MacroFight"/> の「報酬 × 重み − 被ダメ − 死の見込み」)。
        /// <list type="bullet">
        /// <item><b>歩く間の嵐の HP</b>: 道の上で払う嵐の HP (<see cref="StormNavView.WalkCost"/>) × その層の HP の重み (<see cref="MacroHpPer10"/>)。 HP も減らす (後の戦闘の死の見込みに効く)。</item>
        /// <item><b>敵の〈嵐〉</b>: 着いた時に嵐の中の点の戦闘は、 被ダメと敗北率を 1 + 敵の攻撃の上乗せ (<see cref="FreeMapParams.StormEnemyAttack"/>) ÷ その層の 1 発の被ダメの見積もり
        ///       (<see cref="AutoRunner.EstimateFloorMaxHit"/>・ブロックを引いた最大の 1 発) 倍に見る (上乗せは 1 発ごとにほぼそのまま通るので、 被ダメ全体を 1 発の比で増やす見立て。
        ///       最大の 1 発で割るので小さめに出る)。</item>
        /// <item><b>着いた点で溜まるポイント</b>: <see cref="StormNavView.ExpectedArrivalPoints"/> (本体の表 + このランで見た戦闘 1 回あたりの激化 + 報酬の秘宝の率)。</item>
        /// <item><b>出口の代償</b> (<see cref="ExitCost"/>): その点・その累計から出口へ歩いた時の嵐の HP (見込み) × HP の重み + その HP の損でボス戦の死の見込みが増える分
        ///       (<see cref="MacroDeathRisk"/>・ボス戦の敗北率は学習 (EncounterDangerStats の 'B')・無ければ <see cref="MacroFight"/> と同じ 0.01)。
        ///       ポイントが溜まるほど輪が縮んで出口までの道が嵐に入るので、 取る代償はこの項の増え方に出る。</item>
        /// </list>
        /// 新しい手置きの重みは無い (重みは計画の既存の表と本体の定数だけ)。
        /// </summary>
        private sealed class StormCostCtx
        {
            private readonly StormNavView _sv;
            private readonly AutoRunner _r;
            private readonly RunState _run;
            private readonly float _maxHp, _wHp, _stormMul;
            private readonly double _bossLose, _esc;
            // 第 2 巡の口 (既定は全部切 = 第 1 巡と同じ)
            private readonly bool _exitDeath, _fightModel, _fightDeath;
            /// <summary>[navStormFightModel] 嵐の中の戦闘で増える損 (最大 HP の割合) = 攻撃の上乗せ × このランで見たその種類の戦闘のターン数 ÷ 最大 HP。 0 = まだ見ていない (第 1 巡の倍率に戻る)。</summary>
            private readonly float _addN, _addE;

            public StormCostCtx(AutoRunner r, StormNavView sv, RunState run, int layer)
            {
                _r = r; _sv = sv; _run = run;
                _maxHp = Mathf.Max(1f, run.playerMaxHP);
                _wHp = MacroHpPer10[layer] * 10f * r.navStormHpWeightMul * (layer == D6Layer ? r.navD6HpWeightMul : 1f);
                float hit = Mathf.Max(FreeMapParams.StormEnemyAttack, EstimateFloorMaxHit(run));
                _stormMul = 1f + FreeMapParams.StormEnemyAttack / hit;
                if (!EncounterDangerStats.TryGetKind(layer, 'B', out _, out _bossLose)) _bossLose = 0.01;
                _esc = r.StormEscalationPerFight();
                _exitDeath = r.navStormExitDeath; _fightModel = r.navStormFightModel; _fightDeath = r.navStormFightDeath;
                if (_fightModel)
                {
                    _addN = (float)(FreeMapParams.StormEnemyAttack * r.StormFightTurns(run.Depth, 'N') / _maxHp);
                    _addE = (float)(FreeMapParams.StormEnemyAttack * r.StormFightTurns(run.Depth, 'E') / _maxHp);
                }
            }

            private static int P(float pts) => Mathf.RoundToInt(pts);

            /// <summary>計画の枝刈りの前提: 歩く損・出口の代償 ≧ 0、 嵐は戦闘の損を増やすだけ (倍率 ≧ 1・足す量 ≧ 0)。</summary>
            public bool BoundsNonNeg => _wHp >= 0f && _bossLose >= 0.0 && _stormMul >= 1f && _addN >= 0f && _addE >= 0f;

            /// <summary>状態 <paramref name="s"/> (累計の見込み) で点 c が嵐の中か (<see cref="MarkFight"/> と同じ読み方)。</summary>
            public bool InStorm(int c, MacroSim s) => _sv.InStormAt(c, P(s.pts));

            /// <summary>計画の始まりの状態に第 2 巡の口を立てる (戦闘の死を HP に合わせる・HP の散らばりを数える)。 口が全部切なら何もしない。</summary>
            public void Prepare(ref MacroSim s)
            {
                s.hpTail = _fightDeath;
                s.trackVar = _fightDeath || _exitDeath;
            }

            /// <summary>from から c (点 <paramref name="n"/>) へ歩く。 嵐の HP を HP から引き、 累計を進め、 その損 (対数オッズ) を返す。 HP の見込みが尽きるなら false。
            /// 口 navStormExitDeath: 歩いて HP が尽きる確率 × 死の損も足す。</summary>
            public bool Walk(int from, int c, MapNode n, ref MacroSim s, out float loss)
            {
                int hp = _sv.WalkCost(from, c, P(s.pts), c == _sv.Boss, out int pEnd, out _);
                int walkPts = pEnd - P(s.pts);
                s.pts += walkPts;
                MarkFight(c, n, ref s);
                loss = _r.navStormPointPrice * walkPts;   // [測定 2026-11-18] 歩いて溜まる分の値段 (既定 0)
                if (hp <= 0) return true;
                float frac = hp / _maxHp;
                if (_exitDeath) loss += (float)StormNavView.DeathProb(s.hp, frac, s.var) * MacroDeathCost;
                s.hp -= frac;
                loss += _wHp * frac;
                return s.hp > 0f;
            }

            /// <summary>着いた点の戦闘が嵐の中で始まるなら、 敵の〈嵐〉の見積もりを立てる (<see cref="MacroGain"/> の前)。
            /// 既定 = 被ダメの倍率 (第 1 巡)。 口 navStormFightModel = 損に足す量 (上乗せ × その種類のターン数・まだ見ていなければ倍率)。</summary>
            public void MarkFight(int c, MapNode n, ref MacroSim s)
            {
                bool inStorm = _sv.InStormAt(c, P(s.pts));
                s.stormMul = 0f; s.stormAdd = 0f;
                if (!inStorm) return;
                if (_fightModel && n != null)
                {
                    float add = !n.revealed || n.EffectiveType == TileType.Battle ? _addN : n.EffectiveType == TileType.EliteBattle ? _addE : 0f;
                    if (add > 0f) { s.stormAdd = add; return; }
                }
                s.stormMul = _stormMul;
            }

            /// <summary>着いた点で溜まるポイントを足す (<see cref="MacroGain"/> の後)。</summary>
            public void Arrive(MapNode n, ref MacroSim s)
            {
                s.stormMul = 0f; s.stormAdd = 0f;
                if (n == null) return;
                s.pts += (float)StormNavView.ExpectedArrivalPoints(n.EffectiveType, n.revealed, _esc,
                    CombatRewards.EliteDropRate, CombatRewards.NormalDropRate, MacroUnknownWeight);
            }

            /// <summary>点 c・状態 s から出口へ歩いた時の嵐の HP (最大 HP の割合・見込み)。</summary>
            public float ExitHpFrac(StormNavView.Est e) => e.reachable ? (float)e.hp / _maxHp : 0f;

            /// <summary>点 c・状態 s から出口への見込み (<see cref="StormNavView.Exit"/>)。</summary>
            public StormNavView.Est ExitOf(int c, MacroSim s) => _sv.Exit(c, P(s.pts));

            /// <summary>出口の代償 (対数オッズ): 出口までの嵐の HP × HP の重み + その分ボス戦の死の見込みが増える分。
            /// 口 navStormExitDeath: + 出口までの道で HP が尽きる確率 × 死の損 (散らばり = 計画の中の戦闘の分 + ボスが隠れている時の候補の間の分)。</summary>
            public float ExitCost(int c, MacroSim s) => ExitCost(ExitOf(c, s), s);

            public float ExitCost(StormNavView.Est e, MacroSim s)
            {
                float frac = e.reachable ? (float)e.hp / _maxHp : 0f;
                if (frac <= 0f) return 0f;
                float cost = _wHp * frac + MacroDeathRisk(_bossLose, s.hp - frac) - MacroDeathRisk(_bossLose, s.hp);
                if (_exitDeath)
                    cost += (float)StormNavView.DeathProb(s.hp, frac, s.var + e.hpVar / ((double)_maxHp * _maxHp)) * MacroDeathCost;
                return cost;
            }
        }

        /// <summary>点を 1 つ踏んだ時の対数オッズの増減。 <paramref name="s"/> を踏んだ後の状態へ動かす。</summary>
        /// <summary>点の戦闘の学習値 (<see cref="MacroFight"/> が読む・損の平均・敗北率・損の標準偏差)。 状態 (HP など) に依らないので、 判断の中で作り置きできる。</summary>
        private struct FightLook { public double mean, lose, sd; }

        /// <summary>点 n の戦闘の学習値: 見えていない点は通常の戦闘 (鍵なし)・見えている通常 / 精鋭の戦闘は戦闘名が見えていればその鍵 → 種類の学習値 → 仮置き。 戦闘でない点は使わない (既定値)。</summary>
        private static FightLook FightLookOf(MapNode n, int layer, RunState run)
        {
            if (n == null) return default;
            if (!n.revealed) return LookFight(layer, 'N', null);
            var t = n.EffectiveType;
            if (t != TileType.Battle && t != TileType.EliteBattle) return default;
            return LookFight(layer, t == TileType.Battle ? 'N' : 'E', n.encounterRevealed ? EncounterDangerStats.KeyOf(n, run.Depth) : null);
        }

        private static FightLook LookFight(int layer, char kind, string key)
        {
            double mean, lose, sdKey = 0; bool keyHit = false;
            if (!(key != null && (keyHit = EncounterDangerStats.TryGet(key, out _, out mean, out sdKey, out lose)))
                && !EncounterDangerStats.TryGetKind(layer, kind, out mean, out lose))
            { mean = 0.05; lose = 0.01; }
            double sd = keyHit ? sdKey : EncounterDangerStats.TryGetKindSd(layer, kind, out double sk) ? sk : 0.0;
            return new FightLook { mean = mean, lose = lose, sd = sd };
        }

        private float MacroGain(MapNode n, int layer, RunState run, ref MacroSim s)
        {
            var fl = FightLookOf(n, layer, run);
            return MacroGain(n, layer, run, ref s, in fl);
        }

        /// <summary><paramref name="fl"/> = <see cref="FightLookOf"/> の値 (呼ぶ側が作り置きする)。</summary>
        private float MacroGain(MapNode n, int layer, RunState run, ref MacroSim s, in FightLook fl)
        {
            if (n == null) return 0f;
            float wHp = MacroHpPer10[layer] * 10f * (layer == D6Layer ? navD6HpWeightMul : 1f);   // [測定 2026-11-18] 第 4 層の HP の重みの口 (既定 1)
            float wItem = MacroItem[layer];
            float snow = EffectiveWiringSkill == WiringSkill.Super ? navSnowball : 0f;
            float snowMul = 1f;
            if (snow > 0f)
            {
                int remFloors = Mathf.Max(0, 4 - layer);
                snowMul = 1f + 0.18f * remFloors * snow;
                wItem *= snowMul;
                if (layer <= 2 && s.hp >= 0.55f) wHp *= Mathf.Clamp(1f - 0.30f * snow, 0.45f, 1f);
            }
            float wGold = wItem / MacroPrice[layer] * MacroGoldDiscount;

            if (!n.revealed)
            {
                // 種別が見えていない点: 通常の戦闘相当として見積もる
                return MacroFight(in fl, wHp, wGold, snow > 0f ? 0.12f * wItem * snow : 0f, ref s) * MacroUnknownWeight + VaneWin(run, wGold, MacroUnknownWeight, ref s);
            }
            switch (n.EffectiveType)
            {
                case TileType.Battle:
                {
                    // 〈徒労〉(2026-11-14): 報酬が止まっていれば報酬のゴールドの見込みを 0 にする (被ダメ・死の見込みは残す = 正味で損)
                    bool noReward = s.toil > 0;
                    if (noReward) s.toil = ToilNavRule.AfterNormalWin(s.toil, GameHooks.ToilMode);
                    float bSnow = (!noReward && snow > 0f) ? 0.18f * wItem * snow : 0f;
                    return MacroFight(in fl, wHp, wGold, bSnow, ref s, noReward, 'N') + VaneWin(run, wGold, 1f, ref s);
                }
                case TileType.EliteBattle:
                {
                    float eSnow = snow > 0f ? 0.25f * wItem * snow : 0f;
                    return MacroFight(in fl, wHp, wGold, CombatRewards.EliteDropRate * wItem + eSnow, ref s, false, 'E') + VaneWin(run, wGold, 1f, ref s);
                }
                case TileType.Rest:
                {
                    float healed = Mathf.Min(0.3f, 1f - s.hp);
                    s.hp += healed;
                    float upgSnow = (snow > 0f && s.hp >= 0.80f && run != null && run.weaponMaterials >= 1) ? 0.25f * wItem * snow : 0f;
                    return wHp * healed + 0.02f + upgSnow;   // 満タンなら強化に使う
                }
                case TileType.Shop:
                {
                    // 物資を満タンまで買い足す (2026-11-09)。 残りの金で品を買う
                    float need = Mathf.Max(0f, s.cap - s.supply);
                    float afford = Mathf.Min(need, Mathf.Floor(s.coins / FreeMapParams.ProvisionPrice));
                    s.supply += afford; s.coins -= afford * FreeMapParams.ProvisionPrice;
                    float price = Mathf.Max(1f, MacroPrice[layer]);
                    float items = s.coins / price;
                    float g = items * wItem - s.coins * wGold;
                    s.coins = 0f;
                    return g;
                }
                case TileType.Treasure:
                    return wItem * (CombatRewards.TreasurePassiveRate + 0.5f * (1f - CombatRewards.TreasurePassiveRate));
                case TileType.Trap: return -0.05f;
                case TileType.Exchange: return 0.05f;
                case TileType.Event: return 0.02f;
                case TileType.SupplyDepot: return 0.02f;
                default: return 0f;
            }
        }

        /// <summary>〈嵐読みの風見鶏〉(2026-11-21・段 3): 嵐の中の点の戦闘に勝つと ゴールド +8・不安定 −3 (本体 GameManager.AddBattleWinInstability と同じ量)。
        /// 嵐の中かは計画の印 (<see cref="StormCostCtx.MarkFight"/> が立てた stormMul / stormAdd) で読む = 嵐の航行 (口 navStormAware) の時だけ。
        /// ゴールドは戦闘の報酬と同じく 所持金に足して値も返す (店で品に換える時に差し引かれる)・不安定は累計の見込みから引く (出口の代償が読む)。 <paramref name="w"/> = 見えていない点の重み。</summary>
        private static float VaneWin(RunState run, float wGold, float w, ref MacroSim s)
        {
            if ((s.stormMul <= 0f && s.stormAdd <= 0f) || run == null || !run.OwnsPassive(ItemIds.MacroVane)) return 0f;
            float g = GameManager.VaneGold * w;
            s.coins += g;
            s.pts = Mathf.Max(0f, s.pts - GameManager.VaneCalm * w);
            return g * wGold;
        }

        /// <summary><paramref name="noReward"/> = 報酬が出ない戦闘 (〈徒労〉の通常の戦闘): 報酬のゴールドを 0 と見る (被ダメ・死の項はそのまま)。</summary>
        private static float MacroFight(in FightLook fl, float wHp, float wGold, float bonus, ref MacroSim s, bool noReward = false, char kind = 'N')
        {
            double mean = fl.mean, lose = fl.lose;
            // 嵐の航行 (2026-11-14・口 navStormAware): 嵐の中で始まる戦闘は敵に〈嵐〉(攻撃の上乗せ) ── 被ダメと敗北率を倍率で見る (口が切れていれば 0 = 何もしない)
            if (s.stormMul > 0f) { mean *= s.stormMul; lose = System.Math.Min(1.0, lose * s.stormMul); }
            // 第 2 巡 (口 navStormFightModel): 倍率の代わりに損へ足す (上乗せ × ターン数)。 敗北率は損の増えた比で増やす
            if (s.stormAdd > 0f) { double m0 = mean; mean += s.stormAdd; lose = System.Math.Min(1.0, lose * mean / System.Math.Max(m0, 1e-6)); }
            float gold = noReward ? 0f : kind == 'E' ? 20f : 10f;
            float hp0 = Mathf.Max(0.05f, s.hp);
            float death = (float)lose * MacroDeathCost * Mathf.Clamp(0.8f / hp0, 0.5f, 4f);
            // 第 2 巡 (口 navStormFightDeath / navStormExitDeath): 1 戦の損の散らばり (学習の標準偏差) を読む
            if (s.hpTail || s.trackVar)
            {
                double sd = fl.sd;
                // 死の確率 = max(学習の敗北率, 損が今の HP を超える確率 Φ((損の平均 − HP) ÷ √(損の分散 + HP の見込みの分散)))
                if (s.hpTail) death = Mathf.Max(death, (float)System.Math.Max(lose, StormNavView.DeathProb(s.hp, mean, sd * sd + s.var)) * MacroDeathCost);
                if (s.trackVar) s.var += (float)(sd * sd);
            }
            s.hp = Mathf.Max(0f, s.hp - (float)mean);
            s.coins += gold;
            return gold * wGold + bonus - wHp * (float)mean - death;
        }

        private static float NavAdd(float a, float b) => a + b;
        private static float NavSub(float a, float b) => a - b;
        private static float NavMul(float a, float b) => a * b;
        private static float NavClamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
        private static int NavClampInt(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);

        private static int StepTowardDist(FreeMapSim sim, int[] dToDest, int u, int dest)
        {
            if (u == dest) return u;
            int best = u, bd = dToDest[u];
            var nbrs = sim.Neighbors(u);
            for (int k = 0; k < nbrs.Count; k++)
            {
                int v = nbrs[k];
                int dv = dToDest[v];
                if (dv < bd) { bd = dv; best = v; }
            }
            return best;
        }

        private static void WalkDirectRoute(FreeMapSim sim, int[] dToDest, float[] nodeMean, float[] nodeLose,
            int at, int dest, out int hDirect0, out int hops0, out float pathMean0, out float pathLose0)
        {
            hDirect0 = at;
            hops0 = 0;
            pathMean0 = 0f;
            pathLose0 = 0f;
            if (at == dest) return;
            int cur = at;
            for (int guard = 0; guard < 60 && cur != dest; guard++)
            {
                int nx = StepTowardDist(sim, dToDest, cur, dest);
                if (nx == cur) { hops0 = int.MaxValue; return; }
                if (cur == at) hDirect0 = nx;
                cur = nx;
                hops0++;
                if (cur != dest)
                {
                    pathMean0 = NavAdd(pathMean0, nodeMean[cur]);
                    pathLose0 = NavSub(1f, NavMul(NavSub(1f, pathLose0), NavSub(1f, nodeLose[cur])));
                }
            }
            if (cur != dest) hops0 = int.MaxValue;
        }

        private static void StepAvoidingFights(FreeMapSim sim, int nCount, int[] nodePen, float[] nodeMean, float[] nodeLose,
            int[] tc, int[] td, int at, int dest, out int hSafe, out int hopsSafe, out float pathMeanSafe, out float pathLoseSafe)
        {
            hSafe = at;
            hopsSafe = int.MaxValue;
            pathMeanSafe = 0f;
            pathLoseSafe = 0f;
            if (dest < 0 || dest >= nCount || sim.IsSunk(dest)) return;
            if (at == dest) { hopsSafe = 0; return; }
            for (int i = 0; i < nCount; i++) { tc[i] = int.MaxValue; td[i] = 0; }
            tc[dest] = 0;
            while (true)
            {
                int u = -1, cu = int.MaxValue;
                for (int i = 0; i < nCount; i++)
                    if (td[i] == 0 && tc[i] < cu) { cu = tc[i]; u = i; }
                if (u < 0) break;
                td[u] = 1;
                if (u == at) continue;
                var nbrs = sim.Neighbors(u);
                for (int k = 0; k < nbrs.Count; k++)
                {
                    int v = nbrs[k];
                    if (td[v] != 0 || sim.IsSunk(v)) continue;
                    int stepCost = 1 + (v != at && v != dest ? nodePen[v] : 0);
                    int c = cu + stepCost;
                    if (c < tc[v]) tc[v] = c;
                }
            }
            int cur = at, steps = 0;
            for (int guard = 0; guard < 60 && cur != dest; guard++)
            {
                int best = cur, bc = int.MaxValue;
                var nbrs = sim.Neighbors(cur);
                for (int k = 0; k < nbrs.Count; k++)
                {
                    int v = nbrs[k];
                    if (sim.IsSunk(v)) continue;
                    int cv = tc[v];
                    if (cv < bc) { bc = cv; best = v; }
                }
                if (best == cur) { hopsSafe = int.MaxValue; return; }
                if (cur == at) hSafe = best;
                cur = best;
                steps++;
                if (cur != dest)
                {
                    pathMeanSafe = NavAdd(pathMeanSafe, nodeMean[cur]);
                    pathLoseSafe = NavSub(1f, NavMul(NavSub(1f, pathLoseSafe), NavSub(1f, nodeLose[cur])));
                }
            }
            hopsSafe = cur == dest ? steps : int.MaxValue;
        }

        private int UltraChooseNavV2(RunState run, FloorMap map, FreeMapSim sim, FreeMapLayout L, int layer,
            List<int> cands, MapNode[] candNode, int[][] candDist, FightLook[] candLook,
            int[] hopsFromMe, int[] toGoal, int at, float supply, StormNavView sv,
            float[] bestByI0, float bestScore, int bestFirst, out int safeFirstStep)
        {
            safeFirstStep = -1;
            int maxCands = UltraNavPolicy.ActiveMaxCands(UltraNavPolicy.Scope);
            // 探索で持続不能/嵐致死により棄却された候補 (bestByI0 == -Infinity) は UNAV へ漏出させない
            var validIdx = new List<int>(cands.Count);
            for (int i = 0; i < cands.Count; i++)
                if (bestByI0[i] > -1e9f) validIdx.Add(i);
            int nc = validIdx.Count;
            if (nc + 1 > maxCands) return bestFirst;

            int superBestIdx = nc;
            float superBestVal = 0f;
            if (bestFirst >= 0 && bestScore > 1e-6f)
            {
                for (int vi = 0; vi < nc; vi++)
                {
                    int orig = validIdx[vi];
                    if (cands[orig] == bestFirst) { superBestIdx = vi; superBestVal = bestByI0[orig]; break; }
                }
            }

            var state = BuildUltraState(run);
            var owned = UltraNavPolicy.BuildNavOwnedIds(run);
            bool stormOn = sv != null;
            int phase1At = sim != null && sim.Floor == 1
                ? FreeMapParams.InstabilityDepth1Phase1At
                : FreeMapParams.InstabilityPhase1At;
            float stormProg = stormOn ? (sv.Points - phase1At) / 35f : 0f;

            int nCount = L.Count;
            int bossOrGoal = stormOn ? sv.Boss : L.goal;
            var nodePen = new int[nCount];
            var nodeMean = new float[nCount];
            var nodeLose = new float[nCount];
            for (int v = 0; v < nCount; v++)
            {
                var nd = map.GetNodeByIndex(v);
                if (v != at && v != bossOrGoal && nd != null && !nd.activated && !sim.IsSunk(v))
                {
                    if (!nd.revealed)
                    {
                        var lk = FightLookOf(nd, layer, run);
                        nodePen[v] = 1000;
                        nodeMean[v] = (float)(lk.mean * 0.7);
                        nodeLose[v] = (float)(lk.lose * 0.7);
                    }
                    else
                    {
                        var vTy = nd.EffectiveType;
                        if (vTy == TileType.Battle)
                        {
                            var lk = FightLookOf(nd, layer, run);
                            nodePen[v] = 1000;
                            nodeMean[v] = (float)lk.mean;
                            nodeLose[v] = (float)lk.lose;
                        }
                        else if (vTy == TileType.EliteBattle)
                        {
                            var lk = FightLookOf(nd, layer, run);
                            nodePen[v] = 4000;
                            nodeMean[v] = (float)lk.mean;
                            nodeLose[v] = (float)lk.lose;
                        }
                    }
                }
            }

            int exitDest = stormOn ? (sv.Boss >= 0 ? sv.Boss : sv.SearchTarget(at)) : L.goal;
            if (exitDest < 0) exitDest = L.goal;
            var dToExitDest = sim.HopsFrom(exitDest);

            var dirFirst = new int[nc + 1];
            var dirHops = new int[nc + 1];
            var dirMean = new float[nc + 1];
            var destMeans = new float[nc + 1];
            var destLoses = new float[nc + 1];
            var subs = new float[nc + 1];
            var candTarget = new int[maxCands];
            var candSafeStep = new int[maxCands];
            var cfList = new List<float[]>(maxCands);

            for (int vi = 0; vi < nc; vi++)
            {
                int i = validIdx[vi];
                int c = cands[i];
                var nd = candNode[i];
                bool rev = nd != null && nd.revealed;
                var effTy = nd != null ? nd.EffectiveType : TileType.Battle;
                bool isFight = !rev || effTy == TileType.Battle || effTy == TileType.EliteBattle;
                float dMean = isFight ? (float)candLook[i].mean : 0f;
                float dLose = isFight ? (float)candLook[i].lose : 0f;
                destMeans[vi] = dMean;
                destLoses[vi] = dLose;

                WalkDirectRoute(sim, candDist[i], nodeMean, nodeLose, at, c,
                    out int hDir0, out int hops0, out float pathMean0, out float pathLose0);
                dirFirst[vi] = hDir0;
                dirHops[vi] = hops0;
                dirMean[vi] = pathMean0;

                int hMe = hopsFromMe[c];
                bool supOk = hMe != int.MaxValue && supply >= SupplyOnPath(sim, at, c, hMe);
                bool inTerr = sim != null && sim.InTerritory(c);
                float sub = bestByI0[i];
                subs[vi] = sub;

                float totMean0 = NavAdd(dMean, pathMean0);
                float totLose0 = NavSub(1f, NavMul(NavSub(1f, dLose), NavSub(1f, pathLose0)));
                var cf = UltraNavPolicy.CandBuffer(vi);
                UltraNavPolicy.BuildNodeCand(rev, effTy, hMe, toGoal[c], totMean0, totLose0, supOk, inTerr,
                    stormOn, stormProg, sub, superBestVal, vi == superBestIdx, cf);
                candTarget[vi] = c;
                candSafeStep[vi] = -1;
                cfList.Add(cf);
            }
            {
                WalkDirectRoute(sim, dToExitDest, nodeMean, nodeLose, at, exitDest,
                    out int hDirEx, out int hopsEx0, out float pathMeanEx0, out float pathLoseEx0);
                dirFirst[nc] = hDirEx;
                dirHops[nc] = hopsEx0;
                dirMean[nc] = pathMeanEx0;
                destMeans[nc] = 0f;
                destLoses[nc] = 0f;
                subs[nc] = 0f;

                int hExit = toGoal[at];
                bool supExit = hExit != int.MaxValue && supply >= hExit * FreeMapParams.MoveSupply;
                var cfEx = UltraNavPolicy.CandBuffer(nc);
                UltraNavPolicy.BuildExitCand(hExit, supExit, stormOn, stormProg, superBestVal, superBestIdx == nc, cfEx);
                cfEx[11] = NavClamp(NavAdd(0f, pathMeanEx0), 0f, 2f);
                cfEx[12] = NavClamp(NavSub(1f, NavMul(NavSub(1f, 0f), NavSub(1f, pathLoseEx0))), 0f, 1f);
                candTarget[nc] = -1;
                candSafeStep[nc] = -1;
                cfList.Add(cfEx);
            }

            int totalCands = nc + 1;
            var tcBuf = new int[nCount];
            var tdBuf = new int[nCount];
            for (int ci = 0; ci <= nc && totalCands < maxCands; ci++)
            {
                int hops0 = dirHops[ci];
                if (hops0 == int.MaxValue || !(dirMean[ci] > 1e-4f)) continue;
                int dest = ci < nc ? cands[validIdx[ci]] : exitDest;
                StepAvoidingFights(sim, nCount, nodePen, nodeMean, nodeLose, tcBuf, tdBuf, at, dest,
                    out int hSafe, out int hopsSafe, out float pathMeanSafe, out float pathLoseSafe);
                if (hopsSafe != int.MaxValue
                    && hSafe != at
                    && hSafe != dirFirst[ci]
                    && NavAdd(pathMeanSafe, 1e-4f) < dirMean[ci]
                    && hopsSafe <= hops0 + 4
                    && supply >= hopsSafe * FreeMapParams.MoveSupply)
                {
                    var cfDir = UltraNavPolicy.CandBuffer(ci);
                    var cfSafe = UltraNavPolicy.CandBuffer(totalCands);
                    System.Array.Clear(cfSafe, 0, 20);
                    cfSafe[0] = ci == nc ? 1.25f : 0.25f;
                    for (int j = 1; j <= 8; j++) cfSafe[j] = cfDir[j];
                    cfSafe[9] = (ci == nc ? NavClampInt(hopsSafe, 0, 25) : NavClampInt(hopsSafe, 0, 20)) / 10f;
                    cfSafe[10] = cfDir[10];
                    float dMean = destMeans[ci], dLose = destLoses[ci];
                    cfSafe[11] = NavClamp(NavAdd(dMean, pathMeanSafe), 0f, 2f);
                    cfSafe[12] = NavClamp(NavSub(1f, NavMul(NavSub(1f, dLose), NavSub(1f, pathLoseSafe))), 0f, 1f);
                    cfSafe[13] = 1f;
                    cfSafe[14] = cfDir[14];
                    cfSafe[15] = cfDir[15];
                    cfSafe[16] = cfDir[16];
                    float extraStepPen = NavMul((float)(hopsSafe - hops0), MacroStepCost);
                    if (ci < nc)
                    {
                        float subSafe = NavSub(subs[ci], extraStepPen);
                        cfSafe[17] = NavClamp(subSafe, -5f, 5f);
                        cfSafe[18] = 0f;
                        cfSafe[19] = NavClamp(NavMul(NavSub(subSafe, superBestVal), 2f), -10f, -1e-4f);
                    }
                    else
                    {
                        float exSafe = -extraStepPen;
                        cfSafe[17] = 0f;
                        cfSafe[18] = 0f;
                        cfSafe[19] = NavClamp(NavMul(NavSub(exSafe, superBestVal), 2f), -10f, -1e-4f);
                    }
                    candTarget[totalCands] = ci < nc ? cands[validIdx[ci]] : -1;
                    candSafeStep[totalCands] = hSafe;
                    cfList.Add(cfSafe);
                    totalCands++;
                }
            }

            int pick = UltraNavPolicy.Choose(state, owned, cfList, totalCands);
            if (pick >= 0 && pick < totalCands)
            {
                safeFirstStep = candSafeStep[pick];
                return candTarget[pick];
            }
            return -1;
        }
    }
}
