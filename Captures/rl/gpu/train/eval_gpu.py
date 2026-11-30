# -*- coding: utf-8 -*-
"""評価の口: 重み (.pt または .bytes) を渡して決まったシード範囲を最良の手 (greedy) で回し、
paircmp.py 互換 CSV (seed,c3,c5,depth,axis,rerolls,buys,acquired,finalCoins,combats) を書く。

GPU 版 F 完成後の契約 (--sim-exe 指定時):
  <sim-exe> --eval-csv --weights <w.bytes> --seed-start <s0> --runs <N> --greedy --csv <out.csv>
F 完成までは既定で CPU 本番推論 (phase_lib.sh の evc と同じ方式、ワーカー上限 22) を呼ぶ。
シード規則: 選ぶ = 1,000,000〜 / 確かめ = 2,000,000〜 / 最後の試験 = 3,000,000〜 (未使用・勝手に使わない)。
"""
import argparse
import os
import shutil
import subprocess
import sys

RL_DIR = r"C:\Users\kumod\wt\rl-combat\Tools\rl"
TOOLS_DIR = r"C:\Users\kumod\My project\Tools"
PROJ_RL = r"C:\Users\kumod\My project\Captures\rl"
if RL_DIR not in sys.path:
    sys.path.insert(0, RL_DIR)
import train_macro as tm  # noqa: E402
import train_fast as tf  # noqa: E402

HERE = os.path.dirname(os.path.abspath(__file__))


def ensure_bytes(weights_path, tmp_bytes_path):
    if weights_path.lower().endswith(".bytes"):
        return weights_path
    net = tm.MacroPolicy().to("cpu")
    tm.load_ckpt_if_match(net, "", weights_path)
    tf.write_bytes(net, tmp_bytes_path)
    return tmp_bytes_path


def run_gpu_eval(sim_exe, weights_path, seed_start, runs, out_csv):
    bpath = ensure_bytes(weights_path, out_csv + ".weights.bytes")
    os.makedirs(os.path.dirname(os.path.abspath(out_csv)), exist_ok=True)
    cmd = [
        sim_exe, "--eval-csv",
        "--weights", bpath,
        "--seed-start", str(seed_start),
        "--runs", str(runs),
        "--greedy",
        "--csv", out_csv,
    ]
    subprocess.run(cmd, check=True)


def run_cpu_evc(weights_path, seed_start, runs, out_csv, tag, workers=4, slot="gpu_eval"):
    workers = max(1, min(22, int(workers)))
    bd = os.path.join(PROJ_RL, f"build_main_{slot}")
    if not os.path.isdir(bd):
        shutil.copytree(os.path.join(PROJ_RL, "build_main"), bd)
    if TOOLS_DIR not in sys.path:
        sys.path.insert(0, TOOLS_DIR)
    import export_ultra_weights as euw  # noqa: E402
    res_dir = os.path.join(bd, "Resources")
    os.makedirs(res_dir, exist_ok=True)
    if weights_path.lower().endswith(".bytes"):
        shutil.copy2(weights_path, os.path.join(res_dir, "ultra_macro_max.bytes"))
    else:
        euw.export(weights_path, "max", res_dir)

    rdir = os.path.join(PROJ_RL, "runs", tag)
    if os.path.isdir(rdir):
        shutil.rmtree(rdir)
    env = os.environ.copy()
    env["SEED0"] = str(seed_start)
    subprocess.run(
        [sys.executable, os.path.join(PROJ_RL, "work", "run_plain.py"),
         bd, os.path.join(PROJ_RL, "learn_base"), tag, str(runs), str(workers), "wiringSkill=4"],
        env=env, check=True,
    )
    os.makedirs(os.path.dirname(os.path.abspath(out_csv)), exist_ok=True)
    subprocess.run(
        [sys.executable, os.path.join(PROJ_RL, "work", "arm_csv.py"), rdir, out_csv],
        check=True,
    )


def main():
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    ap = argparse.ArgumentParser()
    ap.add_argument("--weights", required=True, help=".pt または .bytes")
    ap.add_argument("--seed-start", type=int, default=1_000_000, help="既定 1,000,000 (選ぶ)。3,000,000 番台は最後の試験用")
    ap.add_argument("--runs", type=int, default=10000)
    ap.add_argument("--csv", required=True, help="paircmp.py 互換 CSV 出力先")
    ap.add_argument("--sim-exe", default="", help="GPU 版実行ファイル (空なら CPU evc を呼ぶ)")
    ap.add_argument("--tag", default="gpu_eval_tmp")
    ap.add_argument("--workers", type=int, default=4, help="CPU evc 時のワーカー数 (上限 22)")
    ap.add_argument("--compare-csv", default="", help="指定時は paircmp.py で対比較も表示")
    args = ap.parse_args()

    if 3_000_000 <= args.seed_start < 4_000_000:
        raise SystemExit("エラー: 300 万番台は最後の試験用 (未使用) のため、明示許可なく使えません。")

    if args.sim_exe:
        run_gpu_eval(args.sim_exe, args.weights, args.seed_start, args.runs, args.csv)
    else:
        run_cpu_evc(args.weights, args.seed_start, args.runs, args.csv, args.tag, workers=args.workers)

    if args.compare_csv:
        subprocess.run([sys.executable, os.path.join(PROJ_RL, "work", "paircmp.py"), args.compare_csv, args.csv], check=True)


if __name__ == "__main__":
    main()
