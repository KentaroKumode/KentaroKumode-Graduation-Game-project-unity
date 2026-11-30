# -*- coding: utf-8 -*-
"""CPU ワーカー (build_fast) の RL>T| 軌跡を GTRJ v1 バイナリへ書き出すアダプタ。

GPU 版の F が完成するまでの仮ランナー。CLI 引数は将来の GPU 実行ファイルと同一契約:
  python cpu_rollout_to_gtrj.py --weights <w.bytes> --weights-ver <v> --seed-start <s0> --runs <R> --out <out.gtrj>
      [--build-dir <build_fast>] [--learn-dir <learn_base>] [--workers 4] [--tag <tag>] [--raw-out <raw.pkl>]
注意: CPU ワーカーは最大 4 本まで (他担当の邪魔をしない)。C# / train_fast.py は書き換えない。
"""
import argparse
import os
import pickle
import queue
import sys
import threading
import time

RL_DIR = r"C:\Users\kumod\wt\rl-combat\Tools\rl"
if RL_DIR not in sys.path:
    sys.path.insert(0, RL_DIR)
import train_macro as tm  # noqa: E402
import train_fast as tf  # noqa: E402

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import gtrj  # noqa: E402


def _reader(w, proc, q):
    for line in proc.stdout:
        if not line.startswith("RL>T|"):
            continue
        p = line.rstrip("\r\n").split("|", 6)
        try:
            proc.stdin.write("C\n")
            proc.stdin.flush()
        except Exception:
            pass
        try:
            decs = tf.decode(p[6])
        except Exception as e:
            print(f"[cpu_rollout] worker {w} decode failed: {e}", flush=True)
            decs = None
        q.put(("T", w, int(p[1]), p[2] == "1", p[3] == "1", p[4] == "1", int(p[5]), decs))
    q.put(("x", w))


def collect_cpu_runs(weights_path, weights_ver, seed_start, n_runs, build_dir, learn_dir, runs_dir, tag, workers=4):
    workers = max(1, min(22, int(workers)))
    tm.snap(build_dir, learn_dir)
    tm.CONS_IDS = "0"
    tm.EXTRA_CFG = [("rlLocalPolicy", "True"), ("rlLocalWeights", os.path.abspath(weights_path))]
    per_w = (n_runs + workers - 1) // workers
    procs = tm.start_workers(
        workers, per_w + 1, seed_start, tag, build_dir, runs_dir,
        shop=True, nav=False, event=True, terminal=True,
    )
    q = queue.Queue()
    for w, p in enumerate(procs):
        threading.Thread(target=_reader, args=(w, p, q), daemon=True).start()

    warm = {w: True for w in range(workers)}
    w_seq = {w: 0 for w in range(workers)}
    collected = []
    alive = workers
    t0 = time.time()
    while alive > 0 and len(collected) < n_runs:
        try:
            ev = q.get(timeout=120)
        except queue.Empty:
            print("[cpu_rollout] timeout 120s", flush=True)
            break
        if ev[0] == "x":
            alive -= 1
            continue
        _, w, depth, c3, c5, won, bver, decs = ev
        if warm[w]:
            warm[w] = False
            continue
        if decs is None:
            continue
        seed = seed_start + w * (per_w + 1) + w_seq[w]
        w_seq[w] += 1
        collected.append({
            "seed": seed,
            "depth": depth,
            "c3": c3,
            "c5": c5,
            "won": won,
            "weights_ver": weights_ver,   # ローカル起動時は常に指定版
            "decs": decs,
        })
    for p in procs:
        try:
            p.kill()
        except Exception:
            pass
    # シード昇順に並べて決定論化
    collected.sort(key=lambda r: r["seed"])
    return collected, time.time() - t0


def main():
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    ap = argparse.ArgumentParser()
    ap.add_argument("--weights", required=True)
    ap.add_argument("--weights-ver", type=int, default=0)
    ap.add_argument("--seed-start", type=int, required=True)
    ap.add_argument("--runs", type=int, required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--build-dir", default=os.path.join(tm.DEFAULT_PROJ, "Captures", "rl", "build_fast"))
    ap.add_argument("--learn-dir", default=os.path.join(tm.DEFAULT_PROJ, "Captures", "rl", "learn_base"))
    ap.add_argument("--runs-dir", default=os.path.join(HERE, "work_runs"))
    ap.add_argument("--workers", type=int, default=4)
    ap.add_argument("--tag", default="cpu_gtrj")
    ap.add_argument("--raw-out", default="", help="パリティ検証用: train_fast.decode の生リストを pickle 保存")
    args = ap.parse_args()

    runs, sec = collect_cpu_runs(
        args.weights, args.weights_ver, args.seed_start, args.runs,
        args.build_dir, args.learn_dir, args.runs_dir, args.tag, workers=args.workers,
    )
    nr, nd = gtrj.write_gtrj(args.out, runs, weights_ver=args.weights_ver, seed_start=args.seed_start)
    if args.raw_out:
        os.makedirs(os.path.dirname(os.path.abspath(args.raw_out)), exist_ok=True)
        with open(args.raw_out, "wb") as f:
            pickle.dump(runs, f)
    c5s = sum(int(r["c5"]) for r in runs)
    print(f"[cpu_rollout] {nr} ラン・{nd} 手・ヴェスカ {c5s}/{nr} ({c5s/max(1,nr)*100:.1f}%)・{sec:.1f}s -> {args.out}", flush=True)


if __name__ == "__main__":
    main()
