# -*- coding: utf-8 -*-
"""単一の GpuSim --serve 常駐プロセスで 2〜複数の重みを同じシードの対で比較する高速評価器。

カーネル変換 (ILGPU -> PTX) を最初の 1 回だけ支払い、2 本目以降は 0 秒でそのまま GPU 評価を回す。
使い方:
  python eval_pair_fast.py --sim-exe <GpuSim> --a <基準.bytes|super> --b <比較1.bytes> [--c <比較2.bytes>] --runs 10000 --seed0 150000000 --out <出力先>
"""
import argparse
import math
import os
import subprocess
import sys


def load_tsv(path):
    res = {}
    with open(path, encoding="utf-8") as f:
        next(f)
        for ln in f:
            s, _c, v, _d, st = ln.rstrip("\n").split("\t")[:5]
            res[int(s)] = (int(v), int(st))
    return res


def pair_report(label_a, ra, label_b, rb, total_runs, seed0):
    keys = sorted(k for k in ra if k in rb and ra[k][1] == 0 and rb[k][1] == 0)
    n = len(keys)
    va = [ra[k][0] for k in keys]
    vb = [rb[k][0] for k in keys]
    dif = [b - a for a, b in zip(va, vb)]
    m = sum(dif) / max(1, n)
    sd = math.sqrt(sum((x - m) ** 2 for x in dif) / max(1, n - 1))
    se = sd / math.sqrt(max(1, n))
    pa, pb = sum(va) / max(1, n), sum(vb) / max(1, n)
    only_a = sum(1 for a, b in zip(va, vb) if a and not b)
    only_b = sum(1 for a, b in zip(va, vb) if b and not a)
    verdict = (
        "B が統計的に有意に上 (95% CI > 0)"
        if m - 1.96 * se > 0
        else "B が統計的に有意に下 (95% CI < 0)"
        if m + 1.96 * se < 0
        else "差は誤差の範囲 (95% CI が 0 をまたぐ)"
    )
    return (
        f"=== 対比較: [{label_b}] vs [{label_a}] ({n} 組・除外 {total_runs - n}・seed {seed0}〜) ===\n"
        f"  A ({label_a}): ヴェスカ撃破 {100 * pa:.2f}%\n"
        f"  B ({label_b}): ヴェスカ撃破 {100 * pb:.2f}%\n"
        f"  差 B − A: {100 * m:+.2f} pp (SE {100 * se:.2f}・95% CI [{100 * (m - 1.96 * se):+.2f}, {100 * (m + 1.96 * se):+.2f}] pp)\n"
        f"  A のみ撃破 {only_a}・B のみ撃破 {only_b} | 判定: {verdict}\n"
    ), m, pa, pb


def main():
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    ap = argparse.ArgumentParser()
    ap.add_argument("--sim-exe", required=True)
    ap.add_argument("--a", required=True, help="基準の重み (.bytes または 'super')")
    ap.add_argument("--b", required=True, help="比較対象の重み 1 (.bytes)")
    ap.add_argument("--c", default="", help="比較対象の重み 2 (.bytes, 任意)")
    ap.add_argument("--runs", type=int, default=10000)
    ap.add_argument("--seed0", type=int, default=150_000_000)
    ap.add_argument("--out", default=".")
    args = ap.parse_args()

    if args.seed0 < 4_000_000:
        raise SystemExit("300 万番台 (最終試験用) と重なるシードは使用禁止です")
    os.makedirs(args.out, exist_ok=True)

    items = [("a", args.a), ("b", args.b)]
    if args.c:
        items.append(("c", args.c))

    p = subprocess.Popen(
        [args.sim_exe, "--serve"],
        stdin=subprocess.PIPE,
        stdout=subprocess.PIPE,
        text=True,
        encoding="utf-8",
        bufsize=1,
    )
    results = {}
    try:
        while True:
            ln = p.stdout.readline()
            if not ln:
                raise RuntimeError("GpuSim 起動失敗")
            if ln.strip() == "READY":
                break
            print(ln, end="", flush=True)

        for tag, w in items:
            bot = "super" if w.lower() == "super" else "ultra"
            warg = "" if bot == "super" else os.path.abspath(w)
            tsv = os.path.abspath(os.path.join(args.out, f"eval_{tag}.tsv"))
            logp = os.path.join(args.out, f"eval_{tag}.log")
            print(f"[eval] 実行中: {tag} ({w}) {args.runs} ラン (seed0={args.seed0}) ...", flush=True)
            p.stdin.write(f"EVAL\t{args.runs}\t{args.seed0}\t{bot}\t{warg}\t{tsv}\n")
            p.stdin.flush()
            with open(logp, "w", encoding="utf-8") as lf:
                while True:
                    ln = p.stdout.readline()
                    if not ln:
                        raise RuntimeError(f"GpuSim が異常終了 ({p.poll()})")
                    s = ln.rstrip("\r\n")
                    if s.startswith("DONE "):
                        break
                    if s.startswith("FAIL "):
                        raise RuntimeError("GpuSim: " + s[5:])
                    lf.write(s + "\n")
                    if s.startswith("[time]"):
                        print("  " + s, flush=True)
            results[tag] = load_tsv(tsv)
    finally:
        if p.poll() is None:
            try:
                p.stdin.write("QUIT\n")
                p.stdin.flush()
                p.wait(timeout=5)
            except Exception:
                p.kill()

    la = "Super" if args.a.lower() == "super" else os.path.basename(args.a)
    lb = os.path.basename(args.b)
    out_lines = []
    txt_ba, _, _, _ = pair_report(la, results["a"], lb, results["b"], args.runs, args.seed0)
    out_lines.append(txt_ba)
    if args.c:
        lc = os.path.basename(args.c)
        txt_ca, _, _, _ = pair_report(la, results["a"], lc, results["c"], args.runs, args.seed0)
        txt_cb, _, _, _ = pair_report(lb, results["b"], lc, results["c"], args.runs, args.seed0)
        out_lines.append(txt_ca)
        out_lines.append(txt_cb)

    full_txt = "\n".join(out_lines)
    print("\n" + full_txt, end="", flush=True)
    with open(os.path.join(args.out, "eval_summary.txt"), "w", encoding="utf-8") as f:
        f.write(full_txt)


if __name__ == "__main__":
    main()
