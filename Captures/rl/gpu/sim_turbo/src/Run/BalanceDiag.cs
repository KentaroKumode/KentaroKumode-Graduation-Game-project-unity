using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using CombatSystem;
using GameLoop;
using ItemSystem;
using ItemSystem.PassiveSkills;
using ItemSystem.Shop;
using MapSystem;

namespace GpuSim
{
    public static partial class RunDriver
    {
        /// <summary>
        /// ゲームバランス・多軸多様性・死因・および「敗北シード再挑戦による理論最高勝率 (100% 到達可能性)」を一括診断する。
        /// 使い方:
        ///   GpuSim --diag-balance 5000 --seed0 150000000 --bot ultra --weights <w.bytes> [--retry-lost 32] [--retry-wave2 128] [--out <report.md>]
        /// </summary>
        public static int DiagBalance(string[] args)
        {
            ParseBot(args);
            int n = args.Length > 1 && int.TryParse(args[1], out int nn) ? nn : 5000;
            int s0i = Array.IndexOf(args, "--seed0");
            int seed0 = s0i >= 0 ? int.Parse(args[s0i + 1]) : 150_000_000;
            int rli = Array.IndexOf(args, "--retry-lost");
            int retryK1 = rli >= 0 ? int.Parse(args[rli + 1]) : 32;
            int rw2i = Array.IndexOf(args, "--retry-wave2");
            int retryK2 = rw2i >= 0 ? int.Parse(args[rw2i + 1]) : 128;
            int oi = Array.IndexOf(args, "--out");
            string outPath = oi >= 0 ? args[oi + 1] : Path.Combine(Program.Work, "balance_report.md");

            Serve = true;
            ServePrefetch = false;
            RowsOffDefault = true;

            var swAll = Stopwatch.StartNew();
            var tb = sTabs ?? Setup("diag_balance.log");
            sTabs = tb;
            ObsFor = new Dictionary<int, int>();

            Console.WriteLine($"[diag] 1/2 基準評価バッチ実行中: {n} ラン (seed0={seed0}, bot={BotName}, weights={UWeights}) ...");
            var idx = new int[n];
            for (int i = 0; i < n; i++) idx[i] = seed0 + i;
            var snapAt = Enumerable.Repeat(-1, n).ToArray();
            var log1 = new StringBuilder();
            var res = RunGpu(tb, idx, snapAt, 8, log1, out double gsec1, out double csec1);
            Console.WriteLine($"[diag] 基準バッチ完了: compile={csec1:F1}s, gpu={gsec1:F1}s ({n / Math.Max(0.01, gsec1):F1} rps)");

            var valid = res.Where(r => r.end.drv.stop == 0 && r.end.drv.done != 0).ToList();
            int nValid = valid.Count;
            int nStopped = n - nValid;
            var wins = valid.Where(Vesca).ToList();
            var losses = valid.Where(r => !Vesca(r)).ToList();
            double baseWr = nValid > 0 ? (double)wins.Count / nValid : 0.0;
            double baseSe = nValid > 0 ? Math.Sqrt(baseWr * (1.0 - baseWr) / nValid) : 0.0;
            int sawD6 = valid.Count(r => r.end.drv.sawD6 != 0);

            var db = ItemDatabase.Instance;
            string ItemJp(string id) => string.IsNullOrEmpty(id) ? "(なし)" : $"〈{id}〉";
            string TermJp(string id) => string.IsNullOrEmpty(id) ? "(なし)" : $"〈{id}〉";

            // ── 山札・秘宝分布 ──
            var deckAll = valid.Select(r => r.end.deckCount).OrderBy(x => x).ToArray();
            var deckWin = wins.Select(r => r.end.deckCount).OrderBy(x => x).ToArray();
            var deckLose = losses.Select(r => r.end.deckCount).OrderBy(x => x).ToArray();
            double Pct(int[] arr, double q) => arr.Length == 0 ? 0 : arr[Math.Clamp((int)((arr.Length - 1) * q), 0, arr.Length - 1)];

            // ── 端子カード集計 (基本4種以外) ──
            int nTerms = RunTables.NameByTermId.Length;
            var termOwnRuns = new int[nTerms];
            var termOwnWins = new int[nTerms];
            var termCopies = new long[nTerms];
            foreach (var g in valid)
            {
                var e = g.end;
                bool w = Vesca(g);
                var seenT = new HashSet<int>();
                for (int k = 0; k < e.deckCount; k++)
                {
                    int tid = RunStOps.GetDeck(ref e, k);
                    if (tid < 0 || tid >= nTerms) continue;
                    termCopies[tid]++;
                    seenT.Add(tid);
                }
                foreach (int tid in seenT)
                {
                    termOwnRuns[tid]++;
                    if (w) termOwnWins[tid]++;
                }
            }

            // ── 秘宝・武器・賽 集計 ──
            int nItems = RunTables.NameByItemId.Length;
            var itemOwnRuns = new int[nItems];
            var itemOwnWins = new int[nItems];
            var wepRuns = new Dictionary<int, (int n, int w)>();
            var dieRuns = new Dictionary<int, (int n, int w)>();

            // ── 主軸多様性 ──
            var rankedAxes = AxisRules.Ranked;
            var primaryAxisRuns = new int[rankedAxes.Length + 1]; // 末尾 = 軸なし/均等0
            var primaryAxisWins = new int[rankedAxes.Length + 1];

            foreach (var g in valid)
            {
                var e = g.end;
                bool w = Vesca(g);
                var axCounts = new int[rankedAxes.Length];

                for (int id = 1; id < nItems; id++)
                {
                    if (!RunStOps.Owns(ref e, id)) continue;
                    itemOwnRuns[id]++;
                    if (w) itemOwnWins[id]++;
                    string sid = RunTables.NameByItemId[id];
                    var d = db?.GetItem(sid);
                    if (d != null && (d.category == ItemCategory.Passive || d.category == ItemCategory.PassiveItem))
                    {
                        for (int ai = 0; ai < rankedAxes.Length; ai++)
                            if (d.axis == rankedAxes[ai]) axCounts[ai]++;
                    }
                }

                int wid = e.equippedWeaponId;
                wepRuns.TryGetValue(wid, out var wv);
                wepRuns[wid] = (wv.n + 1, wv.w + (w ? 1 : 0));

                int did = e.equippedDiceId;
                dieRuns.TryGetValue(did, out var dv);
                dieRuns[did] = (dv.n + 1, dv.w + (w ? 1 : 0));

                int bestAx = rankedAxes.Length;
                int bestAxCnt = 0;
                for (int ai = 0; ai < rankedAxes.Length; ai++)
                {
                    if (axCounts[ai] > bestAxCnt)
                    {
                        bestAxCnt = axCounts[ai];
                        bestAx = ai;
                    }
                }
                primaryAxisRuns[bestAx]++;
                if (w) primaryAxisWins[bestAx]++;
            }

            // シャノン多様性指数 (正規化 0..1)
            double entAx = 0.0;
            int totAx = primaryAxisRuns.Take(rankedAxes.Length).Sum();
            if (totAx > 0)
            {
                for (int ai = 0; ai < rankedAxes.Length; ai++)
                {
                    double p = (double)primaryAxisRuns[ai] / totAx;
                    if (p > 1e-9) entAx -= p * Math.Log(p);
                }
                entAx /= Math.Log(rankedAxes.Length);
            }

            // ── 敗北シード再挑戦プローブ (理論最高勝率 100% 到達可能性の検証) ──
            int lostCount = losses.Count;
            int solvedW1 = 0, solvedW2 = 0;
            var unsolvedAfterW1 = new List<int>();
            var unsolvedAfterW2 = new List<int>();
            var winCopiesHist = new Dictionary<int, int>(); // 敗北シードごとの勝利本数

            if (retryK1 > 0 && lostCount > 0 && UMode != 0)
            {
                int savedMode = UMode;
                UMode = 2; // ultra-sample (確率探索)
                UltraTables.LoadWeights(UWeights, 0);

                Console.WriteLine($"[diag] 2/2 敗北 {lostCount} シードの再挑戦テスト (第1波: 各 {retryK1} 通り = {lostCount * retryK1} ラン) ...");
                int chunkSeeds = Math.Max(1, 32000 / retryK1);
                for (int sOff = 0; sOff < lostCount; sOff += chunkSeeds)
                {
                    int cCnt = Math.Min(chunkSeeds, lostCount - sOff);
                    int batchN = cCnt * retryK1;
                    var rIdx = new int[batchN];
                    var rBr = new int[batchN * UltraGpu.BrW];
                    for (int j = 0; j < batchN; j++)
                    {
                        int sd = losses[sOff + j / retryK1].index;
                        rIdx[j] = sd;
                        rBr[j * UltraGpu.BrW + UltraGpu.BR_At] = -1;
                        rBr[j * UltraGpu.BrW + UltraGpu.BR_PSalt] = 1 + (j % retryK1);
                    }
                    var rLog = new StringBuilder();
                    var rRes = RunGpu(tb, rIdx, Enumerable.Repeat(-1, batchN).ToArray(), 8, rLog, out _, out _, br: rBr);
                    for (int si = 0; si < cCnt; si++)
                    {
                        int sd = losses[sOff + si].index;
                        int wCnt = 0;
                        for (int k = 0; k < retryK1; k++)
                        {
                            var gr = rRes[si * retryK1 + k];
                            if (gr.end.drv.stop == 0 && Vesca(gr)) wCnt++;
                        }
                        winCopiesHist[sd] = wCnt;
                        if (wCnt > 0) solvedW1++;
                        else unsolvedAfterW1.Add(sd);
                    }
                }

                if (retryK2 > 0 && unsolvedAfterW1.Count > 0)
                {
                    Console.WriteLine($"[diag] 第1波で 0/{retryK1} だった {unsolvedAfterW1.Count} シードを深掘り探索 (第2波: 各 {retryK2} 通り = {unsolvedAfterW1.Count * retryK2} ラン) ...");
                    int chunk2 = Math.Max(1, 32000 / retryK2);
                    for (int sOff = 0; sOff < unsolvedAfterW1.Count; sOff += chunk2)
                    {
                        int cCnt = Math.Min(chunk2, unsolvedAfterW1.Count - sOff);
                        int batchN = cCnt * retryK2;
                        var rIdx = new int[batchN];
                        var rBr = new int[batchN * UltraGpu.BrW];
                        for (int j = 0; j < batchN; j++)
                        {
                            int sd = unsolvedAfterW1[sOff + j / retryK2];
                            rIdx[j] = sd;
                            rBr[j * UltraGpu.BrW + UltraGpu.BR_At] = -1;
                            rBr[j * UltraGpu.BrW + UltraGpu.BR_PSalt] = 1 + retryK1 + (j % retryK2);
                        }
                        var rLog = new StringBuilder();
                        var rRes = RunGpu(tb, rIdx, Enumerable.Repeat(-1, batchN).ToArray(), 8, rLog, out _, out _, br: rBr);
                        for (int si = 0; si < cCnt; si++)
                        {
                            int sd = unsolvedAfterW1[sOff + si];
                            int wCnt = 0;
                            for (int k = 0; k < retryK2; k++)
                            {
                                var gr = rRes[si * retryK2 + k];
                                if (gr.end.drv.stop == 0 && Vesca(gr)) wCnt++;
                            }
                            winCopiesHist[sd] = wCnt;
                            if (wCnt > 0) solvedW2++;
                            else unsolvedAfterW2.Add(sd);
                        }
                    }
                }
                UMode = savedMode;
            }

            // ── Markdown レポート組み立て ──
            var md = new StringBuilder();
            md.AppendLine("# ゲームバランス・多軸多様性・理論上限 診断レポート");
            md.AppendLine();
            md.AppendLine($"- **評価対象**: `{BotName}` (`{Path.GetFileName(UWeights)}`)");
            md.AppendLine($"- **シード範囲**: `{seed0}` 〜 `{seed0 + n - 1}`（有効完走 `{nValid}` / 枠超過除外 `{nStopped}`）");
            md.AppendLine($"- **ヴェスカ撃破率（最良手）**: **{100.0 * baseWr:F2}%**（`{wins.Count} / {nValid}`、95% CI: `{100.0 * (baseWr - 1.96 * baseSe):F2}% 〜 {100.0 * (baseWr + 1.96 * baseSe):F2}%`）");
            md.AppendLine($"- **第6層到達率**: **{100.0 * sawD6 / Math.Max(1, nValid):F2}%**");
            md.AppendLine();

            if (retryK1 > 0 && lostCount > 0 && UMode != 0)
            {
                int totalSolved = wins.Count + solvedW1 + solvedW2;
                double ceilWr = (double)totalSolved / Math.Max(1, nValid);
                int totalTries = retryK1 + (retryK2 > 0 ? retryK2 : 0);
                md.AppendLine("## 1. 「勝率 100% はあり得るのか？」敗北シード再挑戦（理論上限）検証");
                md.AppendLine();
                md.AppendLine($"- 最良手で敗北したシード数: **{lostCount} シード**（全体の `{100.0 * lostCount / nValid:F2}%`）");
                md.AppendLine($"- 第1波（確率探索 `{retryK1}` 通り）で勝ち筋が見つかったシード: **{solvedW1} / {lostCount}**（敗北の `{100.0 * solvedW1 / lostCount:F1}%` を救出）");
                if (retryK2 > 0)
                    md.AppendLine($"- 第2波（残り `{unsolvedAfterW1.Count}` シードを追加 `{retryK2}` 通り探索）で勝ち筋が見つかったシード: **{solvedW2} / {unsolvedAfterW1.Count}**");
                md.AppendLine($"- **実証された勝ち筋存在率（最低保証の理論上限）**: **{100.0 * ceilWr:F2}%**（`{totalSolved} / {nValid}` シードでクリア確認！）");
                md.AppendLine($"- **`{totalTries}` 通り試しても未突破の極悪シード**: **{unsolvedAfterW2.Count} シード**（全体のわずか **`{100.0 * unsolvedAfterW2.Count / nValid:F2}%`**）");
                if (unsolvedAfterW2.Count > 0)
                    md.AppendLine($"  - 未突破シード例: `{string.Join(", ", unsolvedAfterW2.Take(15))}`");
                md.AppendLine();
            }

            md.AppendLine("## 2. 山札枚数・所持秘宝数の分布（ナーフ後のデッキ肥大チェック）");
            md.AppendLine();
            md.AppendLine("| 区分 | サンプル数 | 山札 平均 | P10 | 中央値 | P90 | 最大 | 秘宝 平均 | 最大HP 平均 |");
            md.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|");
            md.AppendLine($"| 全完走ラン | {nValid} | **{valid.Average(r => r.end.deckCount):F1} 枚** | {Pct(deckAll, 0.10):F0} | {Pct(deckAll, 0.50):F0} | {Pct(deckAll, 0.90):F0} | {(deckAll.Length > 0 ? deckAll[^1] : 0)} | {valid.Average(r => r.end.nfx):F1} 個 | {valid.Average(r => r.end.pmax):F0} |");
            if (wins.Count > 0)
                md.AppendLine($"| 勝利ラン | {wins.Count} | **{wins.Average(r => r.end.deckCount):F1} 枚** | {Pct(deckWin, 0.10):F0} | {Pct(deckWin, 0.50):F0} | {Pct(deckWin, 0.90):F0} | {deckWin[^1]} | {wins.Average(r => r.end.nfx):F1} 個 | {wins.Average(r => r.end.pmax):F0} |");
            if (losses.Count > 0)
                md.AppendLine($"| 敗北ラン | {losses.Count} | **{losses.Average(r => r.end.deckCount):F1} 枚** | {Pct(deckLose, 0.10):F0} | {Pct(deckLose, 0.50):F0} | {Pct(deckLose, 0.90):F0} | {deckLose[^1]} | {losses.Average(r => r.end.nfx):F1} 個 | {losses.Average(r => r.end.pmax):F0} |");
            md.AppendLine();

            md.AppendLine("## 3. 主軸ビルドの多様性（1パターン偏重 vs 多軸使い分け）");
            md.AppendLine();
            md.AppendLine($"- **8軸シャノン多様性スコア**: **{100.0 * entAx:F1}%**（100% = 全8軸完全均等、50%未満 = 特定軸への極端な一極集中）");
            md.AppendLine();
            md.AppendLine("| 主軸 | 主軸になったラン数 | シェア | その軸のヴェスカ勝率 | 全体平均との差 |");
            md.AppendLine("|---|---:|---:|---:|---:|");
            for (int ai = 0; ai <= rankedAxes.Length; ai++)
            {
                int rn = primaryAxisRuns[ai];
                if (rn == 0) continue;
                string anm = ai < rankedAxes.Length ? rankedAxes[ai] : "(軸秘宝なし)";
                double awr = (double)primaryAxisWins[ai] / rn;
                md.AppendLine($"| `{anm}` | {rn} | {100.0 * rn / nValid:F1}% | {100.0 * awr:F2}% | {100.0 * (awr - baseWr):+0.00;-0.00} pp |");
            }
            md.AppendLine();

            // ── ナーフ対象ピンポイント確認 ──
            md.AppendLine("## 4. ナーフ実施項目（〈歯車の軸〉・〈常設の作業台〉）の現在値");
            md.AppendLine();
            if (RunTables.TermIdByName.TryGetValue(TerminalIds.Gear, out int gearTid))
            {
                int grn = termOwnRuns[gearTid];
                double gwr = grn > 0 ? (double)termOwnWins[gearTid] / grn : 0;
                double gcp = grn > 0 ? (double)termCopies[gearTid] / grn : 0;
                md.AppendLine($"- **端子カード 〈歯車の軸〉（レア化済み）**: 所持ラン率 **{100.0 * grn / nValid:F1}%**（所持時平均 **{gcp:F2} 枚**）・所持時勝率 **{100.0 * gwr:F2}%**（全体比 `{100.0 * (gwr - baseWr):+0.00;-0.00} pp`）");
            }
            if (RunTables.ItemIdByName.TryGetValue(ItemIds.DeckWorkbench, out int wbId))
            {
                int wrn = itemOwnRuns[wbId];
                double wwr = wrn > 0 ? (double)itemOwnWins[wbId] / wrn : 0;
                md.AppendLine($"- **秘宝 〈常設の作業台〉（上限 {TerminalCards.WorkbenchMax} 枚化済み）**: 所持ラン率 **{100.0 * wrn / nValid:F1}%**・所持時勝率 **{100.0 * wwr:F2}%**（全体比 `{100.0 * (wwr - baseWr):+0.00;-0.00} pp`）");
            }
            md.AppendLine();

            // ── 端子カード Top 15 / Bottom 15 ──
            var nonBasicTerms = Enumerable.Range(0, nTerms)
                .Where(t => !string.IsNullOrEmpty(RunTables.NameByTermId[t]) && TerminalCards.Get(RunTables.NameByTermId[t])?.basic != true)
                .ToList();

            md.AppendLine("## 5. 端子カード診断（強すぎ警戒 Top 15 ＆ 不人気 Bottom 12）");
            md.AppendLine();
            md.AppendLine("### 高採用・高勝率寄与 端子カード Top 15（最低所持 30 ラン以上・勝率リフト順）");
            md.AppendLine("| 端子カード | レア度 | 常設/使い捨て | 所持ラン率 | 所持時平均枚数 | 所持時勝率 | 勝率リフト |");
            md.AppendLine("|---|---|---|---:|---:|---:|---:|");
            foreach (int t in nonBasicTerms.Where(t => termOwnRuns[t] >= Math.Min(30, Math.Max(5, nValid / 50)))
                .OrderByDescending(t => (double)termOwnWins[t] / termOwnRuns[t] - baseWr).Take(15))
            {
                string sid = RunTables.NameByTermId[t];
                var td = TerminalCards.Get(sid);
                string tag = td == null ? "-" : td.permanent ? "常設" : td.disposable ? "使い捨て" : "通常";
                string rar = td?.rare == true ? "Rare" : "Common";
                double wr = (double)termOwnWins[t] / termOwnRuns[t];
                md.AppendLine($"| {TermJp(sid)} | {rar} | {tag} | {100.0 * termOwnRuns[t] / nValid:F1}% | {(double)termCopies[t] / termOwnRuns[t]:F2} | {100.0 * wr:F2}% | **{100.0 * (wr - baseWr):+0.00;-0.00} pp** |");
            }
            md.AppendLine();

            md.AppendLine("### 採用率が極めて低い端子カード Bottom 12（バフ・救済検討候補）");
            md.AppendLine("| 端子カード | レア度 | 常設/使い捨て | 所持ラン数 | 所持ラン率 | 所持時勝率 |");
            md.AppendLine("|---|---|---|---:|---:|---:|");
            foreach (int t in nonBasicTerms.OrderBy(t => termOwnRuns[t]).Take(12))
            {
                string sid = RunTables.NameByTermId[t];
                var td = TerminalCards.Get(sid);
                string tag = td == null ? "-" : td.permanent ? "常設" : td.disposable ? "使い捨て" : "通常";
                string rar = td?.rare == true ? "Rare" : "Common";
                double wr = termOwnRuns[t] > 0 ? 100.0 * termOwnWins[t] / termOwnRuns[t] : 0.0;
                md.AppendLine($"| {TermJp(sid)} | {rar} | {tag} | {termOwnRuns[t]} | {100.0 * termOwnRuns[t] / nValid:F2}% | {wr:F1}% |");
            }
            md.AppendLine();

            // ── パッシブ秘宝 Top 15 / Bottom 12 ──
            var passiveIds = Enumerable.Range(1, nItems - 1)
                .Where(id => { var it = db?.GetItem(RunTables.NameByItemId[id]); return it != null && (it.category == ItemCategory.Passive || it.category == ItemCategory.PassiveItem); })
                .ToList();

            md.AppendLine("## 6. 秘宝（パッシブ）診断（強すぎ警戒 Top 15 ＆ 不人気 Bottom 12）");
            md.AppendLine();
            md.AppendLine("### 高勝率リフト 秘宝 Top 15（最低所持 30 ラン以上）");
            md.AppendLine("| 秘宝 | 軸 | レア度 | 所持ラン率 | 所持時勝率 | 勝率リフト |");
            md.AppendLine("|---|---|---|---:|---:|---:|");
            foreach (int id in passiveIds.Where(id => itemOwnRuns[id] >= Math.Min(30, Math.Max(5, nValid / 50)))
                .OrderByDescending(id => (double)itemOwnWins[id] / itemOwnRuns[id] - baseWr).Take(15))
            {
                string sid = RunTables.NameByItemId[id];
                var it = db.GetItem(sid);
                double wr = (double)itemOwnWins[id] / itemOwnRuns[id];
                md.AppendLine($"| {ItemJp(sid)} | `{it.axis}` | {it.rarity} | {100.0 * itemOwnRuns[id] / nValid:F1}% | {100.0 * wr:F2}% | **{100.0 * (wr - baseWr):+0.00;-0.00} pp** |");
            }
            md.AppendLine();

            md.AppendLine("### 採用率が極めて低い秘宝 Bottom 12（イベント限定品を除く通常パッシブ）");
            md.AppendLine("| 秘宝 | 軸 | レア度 | 所持ラン数 | 所持ラン率 |");
            md.AppendLine("|---|---|---|---:|---:|");
            foreach (int id in passiveIds
                .Where(id => { var it = db.GetItem(RunTables.NameByItemId[id]); return EventOnlyItemFilter.IsAllowed(it); })
                .OrderBy(id => itemOwnRuns[id]).Take(12))
            {
                string sid = RunTables.NameByItemId[id];
                var it = db.GetItem(sid);
                md.AppendLine($"| {ItemJp(sid)} | `{it.axis}` | {it.rarity} | {itemOwnRuns[id]} | {100.0 * itemOwnRuns[id] / nValid:F2}% |");
            }
            md.AppendLine();

            // ── 武器・賽 ──
            md.AppendLine("## 7. 最終装備（武器・賽）の採用率と勝率");
            md.AppendLine();
            md.AppendLine("| 武器 | 最終装備ラン数 | シェア | ヴェスカ勝率 | 全体比 |");
            md.AppendLine("|---|---:|---:|---:|---:|");
            foreach (var kv in wepRuns.OrderByDescending(x => x.Value.n))
            {
                string sid = kv.Key > 0 && kv.Key < nItems ? RunTables.NameByItemId[kv.Key] : "";
                double wr = (double)kv.Value.w / kv.Value.n;
                md.AppendLine($"| {ItemJp(sid)} | {kv.Value.n} | {100.0 * kv.Value.n / nValid:F1}% | {100.0 * wr:F2}% | {100.0 * (wr - baseWr):+0.00;-0.00} pp |");
            }
            md.AppendLine();

            md.AppendLine("| 賽 | 最終装備ラン数 | シェア | ヴェスカ勝率 | 全体比 |");
            md.AppendLine("|---|---:|---:|---:|---:|");
            foreach (var kv in dieRuns.OrderByDescending(x => x.Value.n))
            {
                string sid = kv.Key >= 0 && kv.Key < RunTables.NameByDieId.Length ? RunTables.NameByDieId[kv.Key] : "";
                double wr = (double)kv.Value.w / kv.Value.n;
                md.AppendLine($"| {ItemJp(sid)} | {kv.Value.n} | {100.0 * kv.Value.n / nValid:F1}% | {100.0 * wr:F2}% | {100.0 * (wr - baseWr):+0.00;-0.00} pp |");
            }
            md.AppendLine();

            // ── 敗北死因 ──
            md.AppendLine("## 8. 敗北ランの死因ランキング Top 15（どこで落ちているか）");
            md.AppendLine();
            md.AppendLine("| 深さ・種別・敵 | 敗北数 | 全敗北中の比率 | 平均最大HP | 平均秘宝数 | 平均山札 |");
            md.AppendLine("|---|---:|---:|---:|---:|---:|");
            string EnemyOf(ref RunSt e) { int k = e.drv.pcx.enemyId - 1; return k >= 0 && k < SimTables.EnemyIds.Length ? SimTables.EnemyIds[k] : "非戦闘/不明"; }
            string KindOf(ref RunSt e)
            {
                int c = e.drv.pcx.ctx;
                if (e.drv.coWon != 0) return "戦闘外イベント等";
                if ((c & PostCombat.CPursuer) != 0) return "追跡者";
                if ((c & PostCombat.CFamiliar) != 0) return "使い魔";
                if ((c & PostCombat.CEvent) != 0) return "イベント戦";
                return ((TileType)e.drv.pcx.nodeType).ToString();
            }
            foreach (var gr in losses.GroupBy(g => { var e = g.end; return $"深さ{e.depth} / {KindOf(ref e)} / `{EnemyOf(ref e)}`"; })
                .OrderByDescending(q => q.Count()).Take(15))
            {
                var l = gr.ToList();
                md.AppendLine($"| {gr.Key} | {l.Count} | {100.0 * l.Count / Math.Max(1, losses.Count):F1}% | {l.Average(x => x.end.pmax):F0} | {l.Average(x => x.end.nfx):F1} | {l.Average(x => x.end.deckCount):F1} |");
            }
            md.AppendLine();

            // 9. 敗北時の抱え落ち消耗品診断（未使用のまま死亡した回復薬・護符・戦術品）
            md.AppendLine("## 9. 敗北時の「抱え落ち消耗品」診断（未使用のまま死亡したラン数）");
            md.AppendLine();
            int diedWithAnyHeal = 0, diedWithT34Heal = 0, diedWithTal = 0, diedWithTac = 0;
            int nConsNames = RunTables.NameByConsId != null ? RunTables.NameByConsId.Length : 0;
            var consHeldOnDeath = new int[RunStOps.MaxCons];
            var consQtyOnDeath = new long[RunStOps.MaxCons];
            foreach (var g in losses)
            {
                var e = g.end;
                bool anyH = false, t34H = false, anyTal = false, anyTac = false;
                for (int cid = 0; cid < nConsNames && cid < RunStOps.MaxCons; cid++)
                {
                    int q = RunStOps.GetCons(ref e, cid);
                    if (q <= 0) continue;
                    consHeldOnDeath[cid]++;
                    consQtyOnDeath[cid] += q;
                    string nm = RunTables.NameByConsId[cid] ?? "";
                    var cd = db?.GetItem(nm);
                    string fam = cd?.consFamily ?? "";
                    if (fam == ItemIds.ConsHealFamily)
                    {
                        anyH = true;
                        if (nm == ItemIds.HealPotion3 || nm == ItemIds.HealPotion4) t34H = true;
                    }
                    else if (fam == ItemIds.ConsShieldFamily) anyTal = true;
                    else if (fam == ItemIds.ConsTacticFamily) anyTac = true;
                }
                if (anyH) diedWithAnyHeal++;
                if (t34H) diedWithT34Heal++;
                if (anyTal) diedWithTal++;
                if (anyTac) diedWithTac++;
            }
            int nLoss = Math.Max(1, losses.Count);
            md.AppendLine($"- 全敗北 **{losses.Count} ラン** のうち：");
            md.AppendLine($"  - **何らかの回復薬を持ったまま死亡**: **{diedWithAnyHeal} ラン**（敗北の **`{100.0 * diedWithAnyHeal / nLoss:F1}%`** / 全ランの `{100.0 * diedWithAnyHeal / nValid:F2}%`）");
            md.AppendLine($"  - **上回復薬・完全回復薬を持ったまま死亡**: **{diedWithT34Heal} ラン**（敗北の **`{100.0 * diedWithT34Heal / nLoss:F1}%`**）");
            md.AppendLine($"  - **護符を持ったまま死亡**: **{diedWithTal} ラン**（敗北の `{100.0 * diedWithTal / nLoss:F1}%`）");
            md.AppendLine($"  - **戦術消耗品を持ったまま死亡**: **{diedWithTac} ラン**（敗北の `{100.0 * diedWithTac / nLoss:F1}%`）");
            md.AppendLine();
            md.AppendLine("| 抱え落ちした消耗品 | 所持したまま死亡したラン数 | 全敗北中の比率 | 抱え落ち総個数 |");
            md.AppendLine("|---|---:|---:|---:|");
            for (int cid = 0; cid < nConsNames && cid < RunStOps.MaxCons; cid++)
            {
                if (consHeldOnDeath[cid] == 0) continue;
                string nm = RunTables.NameByConsId[cid] ?? $"#{cid}";
                if (nm == ItemIds.Lure) continue;
                md.AppendLine($"| 〈{nm}〉 | {consHeldOnDeath[cid]} | {100.0 * consHeldOnDeath[cid] / nLoss:F1}% | {consQtyOnDeath[cid]} |");
            }
            md.AppendLine();
            md.AppendLine($"*(診断所要時間: {swAll.Elapsed.TotalSeconds:F1} 秒)*");

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)));
            File.WriteAllText(outPath, md.ToString(), new UTF8Encoding(false));
            Console.WriteLine($"[diag] レポート出力完了: {outPath}");
            return 0;
        }
    }
}
