# -*- coding: utf-8 -*-
import os, sys
import numpy as np

sys.path.insert(0, r"C:\Users\kumod\wt\rl-combat\Tools\rl")
sys.path.insert(0, r"c:\Users\kumod\My project\Captures\rl\gpu\train")
import train_macro as tm
import gtrj

dbg = r"c:\Users\kumod\My project\Captures\rl\gpu\sim_neon\work\dbg"
eps_ref, st_ref = gtrj.episodes_from_gtrj(os.path.join(dbg, "ref30_wsmp.bin.gtrj"), 0, 1, tm.run_reward)
A_gpu, st_gpu = gtrj.arrays_from_gtrj(os.path.join(dbg, "gpu30_wsmp.gtrj"), 0, 1, tm.run_reward)

print("ref stat:", {k: v for k, v in st_ref.items() if k not in ("seeds", "run_rewards")})
print("gpu stat:", {k: v for k, v in st_gpu.items() if k not in ("seeds", "run_rewards")})

# Reconstruct per-run episodes from A_gpu
n_runs = len(A_gpu["run_seed"])
gpu_eps = [[] for _ in range(n_runs)]
for idx in range(len(A_gpu["action"])):
    r = int(A_gpu["run_of"][idx])
    no = int(A_gpu["n_owned"][idx]); oo = int(A_gpu["own_off"][idx])
    nc = int(A_gpu["n_cands"][idx]); co = int(A_gpu["cand_off"][idx])
    own = A_gpu["own_flat"][oo:oo+no].astype(int).tolist()
    cid = A_gpu["cand_flat"][co:co+nc].astype(int).tolist()
    cf = A_gpu["feat_flat"][co:co+nc]
    gpu_eps[r].append((A_gpu["st"][idx], own, cid, cf, int(A_gpu["action"][idx]), float(A_gpu["log_prob"][idx])))

for r in range(len(eps_ref)):
    ep1 = eps_ref[r][0]
    ep2 = gpu_eps[r]
    for t in range(min(len(ep1), len(ep2))):
        x1 = ep1[t]; x2 = ep2[t]
        st_d = float(np.max(np.abs(x1[0] - x2[0])))
        cf1 = np.asarray(x1[3], dtype=np.float32); cf2 = np.asarray(x2[3], dtype=np.float32)
        cf_d = float(np.max(np.abs(cf1 - cf2))) if cf1.shape == cf2.shape else 999.0
        lp_d = abs(float(x1[5]) - float(x2[5]))
        o_eq = list(x1[1]) == list(x2[1])
        c_eq = list(x1[2]) == list(x2[2])
        if st_d > 0 or cf_d > 0 or not o_eq or not c_eq or x1[4] != x2[4] or lp_d > 0:
            print(f"Run {r} (seed {100000000+r}) t={t}: st_d={st_d} cf_d={cf_d} own_eq={o_eq} cid_eq={c_eq} act=({x1[4]},{x2[4]}) lp=({x1[5]:.7f},{x2[5]:.7f})")
            if st_d > 0:
                for k in range(28):
                    if x1[0][k] != x2[0][k]:
                        print(f"  st[{k}]: ref={x1[0][k]} gpu={x2[0][k]}")
            if cf_d > 0 and cf1.shape == cf2.shape:
                for ci in range(cf1.shape[0]):
                    for k in range(20):
                        if cf1[ci, k] != cf2[ci, k]:
                            print(f"  cf[{ci},{k}]: ref={cf1[ci,k]} gpu={cf2[ci,k]}")
            break
    else:
        if len(ep1) != len(ep2):
            print(f"Run {r} len mismatch {len(ep1)} vs {len(ep2)}")
print("Comparison complete.")
