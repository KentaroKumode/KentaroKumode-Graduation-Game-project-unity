# -*- coding: utf-8 -*-
"""2 つの重みを、 同じシードの対で比べる (GpuSim の最良の手・ヴェスカの撃破率)。

  python eval_pair.py --sim-exe <GpuSim> --a <基準の重み.bytes> --b <比べる重み.bytes> --runs 10000 --seed0 150000000 --out <結果の置き場>
  同じシードの 2 本の差 (b − a) の平均と、 その標準誤差・95% の幅を出す。 1 万ランで差の誤差は約 0.3〜0.5 pp。
  シードは学習 (1 億番台から上へ) と重ならない 1.5 億番台を既定にする。 300 万番台は最後の試験のために使わない。
"""
import argparse
import math
import os
import subprocess
import sys


def run(exe, weights, runs, seed0, out_tsv, log):
    env = dict(os.environ, GPUSIM_RUNS_OUT=out_tsv)
    cmd = [exe, "--run-speed", str(runs), "--seed0", str(seed0), "--bot", "ultra", "--weights", weights]
    with open(log, "w", encoding="utf-8") as f:
        subprocess.run(cmd, check=True, env=env, stdout=f, stderr=subprocess.STDOUT)
    res = {}
    with open(out_tsv, encoding="utf-8") as f:
        next(f)
        for ln in f:
            s, _c, v, _d, st = ln.rstrip("\n").split("\t")[:5]
            res[int(s)] = (int(v), int(st))
    return res


def main():
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    ap = argparse.ArgumentParser()
    ap.add_argument("--sim-exe", required=True)
    ap.add_argument("--a", required=True, help="基準の重み (例: G6)")
    ap.add_argument("--b", required=True, help="比べる重み (学習した物)")
    ap.add_argument("--runs", type=int, default=10000)
    ap.add_argument("--seed0", type=int, default=150_000_000)
    ap.add_argument("--out", default=".")
    args = ap.parse_args()
    if args.seed0 < 4_000_000:
        raise SystemExit("300 万番台 (最後の試験) と重なるシードは使わない")
    os.makedirs(args.out, exist_ok=True)
    ra = run(args.sim_exe, args.a, args.runs, args.seed0, os.path.join(args.out, "eval_a.tsv"), os.path.join(args.out, "eval_a.log"))
    rb = run(args.sim_exe, args.b, args.runs, args.seed0, os.path.join(args.out, "eval_b.tsv"), os.path.join(args.out, "eval_b.log"))
    keys = sorted(k for k in ra if k in rb and ra[k][1] == 0 and rb[k][1] == 0)
    n = len(keys)
    va = [ra[k][0] for k in keys]; vb = [rb[k][0] for k in keys]
    dif = [b - a for a, b in zip(va, vb)]
    m = sum(dif) / n
    sd = math.sqrt(sum((x - m) ** 2 for x in dif) / max(1, n - 1))
    se = sd / math.sqrt(n)
    pa, pb = sum(va) / n, sum(vb) / n
    only_a = sum(1 for a, b in zip(va, vb) if a and not b); only_b = sum(1 for a, b in zip(va, vb) if b and not a)
    txt = (f"同じシードの対 {n} 組 (止まったランを除く {args.runs - n})・シード {args.seed0}〜\n"
           f"  A {args.a}: ヴェスカ {100 * pa:.2f}%\n"
           f"  B {args.b}: ヴェスカ {100 * pb:.2f}%\n"
           f"  差 B − A: {100 * m:+.2f} pp (標準誤差 {100 * se:.2f}・95% の幅 {100 * (m - 1.96 * se):+.2f} 〜 {100 * (m + 1.96 * se):+.2f})\n"
           f"  A だけ倒した {only_a}・B だけ倒した {only_b}\n"
           f"  判定: " + ("B が良い (95% の幅が 0 より上)" if m - 1.96 * se > 0 else "B が悪い (95% の幅が 0 より下)" if m + 1.96 * se < 0 else "差は誤差の範囲") + "\n")
    print(txt, end="")
    with open(os.path.join(args.out, "eval_summary.txt"), "w", encoding="utf-8") as f:
        f.write(txt)


if __name__ == "__main__":
    main()
