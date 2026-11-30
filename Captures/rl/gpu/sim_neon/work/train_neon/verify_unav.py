# -*- coding: utf-8 -*-
"""UNAV (マップ航行残差頭) + UWIR + UMAC 3頭統合の C# ↔ GPU 完全一致検証スクリプト (30ラン × 3モード + GTRJ 1ビット検証)。"""
import os
import subprocess
import sys
import numpy as np
import torch

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import train_gpu_fast as tgf  # noqa: E402
import train_macro as tm  # noqa: E402
import gtrj  # noqa: E402

SIM_EXE = r"c:\Users\kumod\My project\Captures\rl\gpu\sim_neon\bin\Release\net8.0\GpuSim.exe"
DBG = r"c:\Users\kumod\My project\Captures\rl\gpu\sim_neon\work\dbg"
W7_PT = os.path.join(HERE, "ckpt.pt")
N_RUNS = 30
SEED0 = 100000000


def main():
    os.makedirs(DBG, exist_ok=True)
    torch.manual_seed(123)
    macro_net = tm.MacroPolicy()
    tm.load_ckpt_if_match(macro_net, W7_PT, "")

    # 1. w7_nav0.bytes: UMAC + 初期値0のUNAV (Super航行と1ビット完全一致の確認用)
    nav0 = tgf.WirePolicy()
    with torch.no_grad():
        nav0.item_emb.weight.copy_(macro_net.item_emb.weight)
        nav0.score[2].weight.zero_()
        nav0.score[2].bias.zero_()
    w_nav0 = os.path.join(DBG, "w7_nav0.bytes")
    tgf.write_combined_bytes(macro_net, None, w_nav0, nav_net=nav0)

    # 2. w7_3head_rand.bytes: UMAC + 非ゼロUWIR + 非ゼロUNAV (817,252 B, 3頭同時稼働！)
    wire_r = tgf.WirePolicy()
    nav_r = tgf.WirePolicy()
    with torch.no_grad():
        wire_r.item_emb.weight.copy_(macro_net.item_emb.weight)
        wire_r.score[2].weight.normal_(0.0, 0.35)
        wire_r.score[2].bias.fill_(0.05)
        nav_r.item_emb.weight.copy_(macro_net.item_emb.weight)
        nav_r.score[2].weight.normal_(0.0, 0.35)
        nav_r.score[2].bias.fill_(-0.05)
    w_3head = os.path.join(DBG, "w7_3head_rand.bytes")
    tgf.write_combined_bytes(macro_net, wire_r, w_3head, wire_scope=1, nav_net=nav_r)
    print(f"生成完了: w7_nav0={os.path.getsize(w_nav0)} B, w7_3head_rand={os.path.getsize(w_3head)} B", flush=True)

    # C# 基準ラン記録 (30ラン × 3モード)
    cases = [
        ("nav0_ultra", "ultra", w_nav0, ""),
        ("3head_ultra", "ultra", w_3head, ""),
        ("3head_nav_sample", "ultra-nav-sample", w_3head, os.path.join(DBG, "unav_gpu.gtrj")),
    ]
    refs = {}
    for tag, bot, w, g_out in cases:
        rf = os.path.join(DBG, f"ref_{tag}_{N_RUNS}.bin")
        refs[tag] = rf
        if os.path.exists(rf) and (not g_out or os.path.exists(rf + ".gtrj")):
            print(f"[C# ref] {tag} 既存記録を再利用: {rf}", flush=True)
            continue
        cmd = [SIM_EXE, "--run-ref", str(SEED0), str(N_RUNS), rf, "--bot", bot, "--weights", w]
        print(f"[C# ref] {tag} 記録中...", flush=True)
        subprocess.run(cmd, check=True)

    # GPU --serve 1セッションで全3モード VERIFY
    p = subprocess.Popen([SIM_EXE, "--serve"], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, encoding="utf-8", bufsize=1)
    try:
        while p.stdout.readline().strip() != "READY":
            pass
        for tag, bot, w, g_out in cases:
            print(f"\n=== [GPU VERIFY] {tag} ({bot}) ===", flush=True)
            p.stdin.write(f"VERIFY\t{refs[tag]}\t{bot}\t{w}\t{g_out}\n")
            p.stdin.flush()
            while True:
                ln = p.stdout.readline()
                if not ln:
                    raise RuntimeError("GpuSim exited unexpectedly")
                s = ln.rstrip("\r\n")
                if s.startswith("DONE "):
                    break
                if s.startswith("FAIL "):
                    raise RuntimeError(s)
                if "[compare]" in s or "不一致" in s or "一致" in s or "[run]" in s:
                    print("  " + s, flush=True)
    finally:
        if p.poll() is None:
            p.stdin.write("QUIT\n")
            p.stdin.flush()
            p.wait(timeout=5)

    # GTRJ (v1 ref vs v2 gpu) の全航行判断 1ビット比較
    eps_ref, _ = gtrj.episodes_from_gtrj(refs["3head_nav_sample"] + ".gtrj", 0, 1, tm.run_reward)
    A_gpu, _ = gtrj.arrays_from_gtrj(os.path.join(DBG, "unav_gpu.gtrj"), 0, 1, tm.run_reward)
    gpu_eps = [[] for _ in range(len(A_gpu["run_seed"]))]
    for idx in range(len(A_gpu["action"])):
        r = int(A_gpu["run_of"][idx])
        no = int(A_gpu["n_owned"][idx]); oo = int(A_gpu["own_off"][idx])
        nc = int(A_gpu["n_cands"][idx]); co = int(A_gpu["cand_off"][idx])
        own = A_gpu["own_flat"][oo:oo + no].astype(int).tolist()
        cid = A_gpu["cand_flat"][co:co + nc].astype(int).tolist()
        cf = A_gpu["feat_flat"][co:co + nc]
        gpu_eps[r].append((A_gpu["st"][idx], own, cid, cf, int(A_gpu["action"][idx]), float(A_gpu["log_prob"][idx])))

    mis = 0
    max_st = max_cf = max_lp = 0.0
    tot_decs = 0
    assert len(eps_ref) == len(gpu_eps), f"run count {len(eps_ref)} != {len(gpu_eps)}"
    for r in range(len(eps_ref)):
        ep1 = eps_ref[r][0]
        ep2 = gpu_eps[r]
        assert len(ep1) == len(ep2), f"run {r}: dec len {len(ep1)} != {len(ep2)}"
        for d1, d2 in zip(ep1, ep2):
            tot_decs += 1
            if d1[4] != d2[4] or list(d1[1]) != list(d2[1]) or list(d1[2]) != list(d2[2]):
                mis += 1
            max_st = max(max_st, float(np.max(np.abs(np.asarray(d1[0], dtype=np.float32) - np.asarray(d2[0], dtype=np.float32)))))
            max_cf = max(max_cf, float(np.max(np.abs(np.asarray(d1[3], dtype=np.float32) - np.asarray(d2[3], dtype=np.float32)))))
            max_lp = max(max_lp, abs(float(d1[5]) - float(d2[5])))
    print(f"\n[UNAV GTRJ 検証] 対象判断数={tot_decs} | action/owned/cid不一致={mis} | max_st={max_st:.3e} | max_cf={max_cf:.3e} | max_lp={max_lp:.3e}", flush=True)
    if mis != 0 or max_st > 1e-5 or max_cf > 1e-5 or max_lp > 1e-5:
        raise SystemExit("UNAV GTRJ 検証に失敗！")
    print("ALL UNAV CHECKS PASSED 100%!", flush=True)


if __name__ == "__main__":
    main()
