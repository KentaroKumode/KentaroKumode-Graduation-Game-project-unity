# -*- coding: utf-8 -*-
"""同じ軌跡 (CPU 実ラン) を train_fast.update 直接経路と GTRJ 経由経路の両方に通し、
同じ乱数種・同じデバイスで重み (全 state_dict + UMAC .bytes) が 1 ビットも違わないことを確かめる。
"""
import argparse
import hashlib
import os
import pickle
import sys
import numpy as np
import torch

os.environ.setdefault("CUBLAS_WORKSPACE_CONFIG", ":4096:8")

RL_DIR = r"C:\Users\kumod\wt\rl-combat\Tools\rl"
if RL_DIR not in sys.path:
    sys.path.insert(0, RL_DIR)
import train_macro as tm  # noqa: E402
import train_fast as tf  # noqa: E402

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import gtrj  # noqa: E402
import cpu_rollout_to_gtrj as crt  # noqa: E402


def seed_all(seed):
    torch.manual_seed(seed)
    if torch.cuda.is_available():
        torch.cuda.manual_seed_all(seed)
    np.random.seed(seed)


def run_updates(init_pt, ep_batches, torch_seed, lr=1e-4, gamma=1.0, lam=0.95, ent=0.001, out_bytes=""):
    seed_all(torch_seed)
    net = tm.MacroPolicy().to(tf.DEV)
    tm.load_ckpt_if_match(net, "", init_pt)
    opt = torch.optim.Adam(net.parameters(), lr=lr)
    metrics = []
    for eps in ep_batches:
        m = tf.update(net, opt, eps, gamma, lam, ent)
        metrics.append(m)
    if out_bytes:
        tf.write_bytes(net, out_bytes)
    return {k: v.detach().cpu().clone() for k, v in net.state_dict().items()}, metrics


def sha256_file(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        h.update(f.read())
    return h.hexdigest()


def main():
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    ap = argparse.ArgumentParser()
    ap.add_argument("--init", default=os.path.join(tm.DEFAULT_PROJ, "Captures", "rl", "work", "macro_G6.pt"))
    ap.add_argument("--runs", type=int, default=40)
    ap.add_argument("--seed-start", type=int, default=100_000_000)
    ap.add_argument("--torch-seed", type=int, default=42)
    ap.add_argument("--workers", type=int, default=4)
    ap.add_argument("--out", default=os.path.join(HERE, "verify_parity_out.txt"))
    args = ap.parse_args()

    torch.use_deterministic_algorithms(True)

    wdir = os.path.join(HERE, "work_parity")
    os.makedirs(wdir, exist_ok=True)
    w0 = os.path.join(wdir, "w0.bytes")
    net0 = tm.MacroPolicy().to(tf.DEV)
    tm.load_ckpt_if_match(net0, "", args.init)
    tf.write_bytes(net0, w0)

    raw_runs, sec = crt.collect_cpu_runs(
        w0, 0, args.seed_start, args.runs,
        os.path.join(tm.DEFAULT_PROJ, "Captures", "rl", "build_fast"),
        os.path.join(tm.DEFAULT_PROJ, "Captures", "rl", "learn_base"),
        os.path.join(wdir, "runs"), "parity", workers=min(22, args.workers),
    )
    mid = len(raw_runs) // 2
    batches_raw = [raw_runs[:mid], raw_runs[mid:]]

    # 経路 A: train_fast.py と同じ直接デコード形式
    eps_direct = []
    for b in batches_raw:
        ep_list = []
        for r in b:
            if not r["decs"]:
                continue
            ep = [(s, o, ci, cf, ai, lp, 0.0, "same") for (s, o, ci, cf, ai, lp, bb) in r["decs"]]
            ep_list.append((ep, tm.run_reward(r["depth"], r["c3"], r["c5"], r["won"], "win")))
        eps_direct.append(ep_list)

    # 経路 B: GTRJ v1 書き出し → 読み込み
    eps_gtrj = []
    gtrj_sizes = []
    for bi, b in enumerate(batches_raw):
        gp = os.path.join(wdir, f"batch_{bi}.gtrj")
        gtrj.write_gtrj(gp, b, weights_ver=0, seed_start=args.seed_start)
        gtrj_sizes.append(os.path.getsize(gp))
        ep_list, st = gtrj.episodes_from_gtrj(gp, cur_ver=0, max_stale=1, reward_fn=tm.run_reward)
        assert st["over"] == 0, f"GTRJ 上限超過: {st}"
        eps_gtrj.append(ep_list)

    b_a = os.path.join(wdir, "out_direct.bytes")
    b_b = os.path.join(wdir, "out_gtrj.bytes")
    sd_a, m_a = run_updates(args.init, eps_direct, args.torch_seed, out_bytes=b_a)
    sd_b, m_b = run_updates(args.init, eps_gtrj, args.torch_seed, out_bytes=b_b)

    max_diff = 0.0
    bit_mismatch = 0
    for k in sd_a:
        ta = sd_a[k].numpy()
        tb = sd_b[k].numpy()
        diff = float(np.max(np.abs(ta - tb)))
        max_diff = max(max_diff, diff)
        bm = int(np.count_nonzero(ta.view(np.uint32) != tb.view(np.uint32)))
        bit_mismatch += bm

    sha_a = sha256_file(b_a)
    sha_b = sha256_file(b_b)
    tot_decs = sum(len(ep) for b in eps_direct for ep, _ in b)
    lines = [
        f"device: {tf.DEV} (deterministic=True)",
        f"runs: {len(raw_runs)} (2 batches: {len(eps_direct[0])}+{len(eps_direct[1])})・decisions: {tot_decs}・collect: {sec:.1f}s",
        f"gtrj sizes: {gtrj_sizes} B",
        f"direct metrics: {m_a}",
        f"gtrj   metrics: {m_b}",
        f"state_dict max_abs_diff: {max_diff:.1e}・bit_mismatch: {bit_mismatch}",
        f"UMAC .bytes sha256 direct: {sha_a}",
        f"UMAC .bytes sha256 gtrj  : {sha_b}",
        f"UMAC .bytes exact match  : {sha_a == sha_b}",
    ]
    txt = "\n".join(lines) + "\n"
    with open(args.out, "w", encoding="utf-8") as f:
        f.write(txt)
    print(txt, end="", flush=True)
    if bit_mismatch != 0 or sha_a != sha_b:
        raise SystemExit(1)


if __name__ == "__main__":
    main()
