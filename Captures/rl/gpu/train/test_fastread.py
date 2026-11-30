# -*- coding: utf-8 -*-
"""軌跡の読み込みのまとめ処理 (gtrj.arrays_from_gtrj + train_gpu.group_tensors) が、 前の作り (episodes_from_gtrj + update_group の組み立て) と
同じ網の入力・利得・報酬を作るかを確かめる。 使い方: python test_fastread.py <同じシードを K 本回した .gtrj> [<もう 1 本>...]"""
import sys
import time
import numpy as np
import train_gpu as tg   # RL_DIR の解決も train_gpu に任せる
import gtrj

tm = tg.tm


def old_way(paths):
    from collections import defaultdict
    eps, seeds, rr = [], [], []
    for p in paths:
        e, st = gtrj.episodes_from_gtrj(p, 0, 1, tm.run_reward)
        eps += e; seeds += st["seeds"]; rr += st["run_rewards"]
    tot = defaultdict(float); cnt = defaultdict(int)
    for s, r in rr:
        tot[s] += r; cnt[s] += 1
    xs, adv, ret, early = [], [], [], []
    for (ep, fr), s in zip(eps, seeds):
        k = cnt[s]
        if k < 2:
            continue
        a = fr - (tot[s] - fr) / (k - 1); L = len(ep)
        for t, x in enumerate(ep):
            xs.append(x); adv.append(a); ret.append(fr); early.append(t < L / 3)
    St = np.stack([x[0] for x in xs])
    oa, om = tm.pad_owned([x[1] for x in xs]); cia, cfa, cm = tm.pad_cands([x[2] for x in xs], [x[3] for x in xs])
    A = np.array([x[4] for x in xs]); LP = np.array([x[5] for x in xs], np.float32); same = np.array([x[7] == "same" for x in xs], bool)
    return dict(St=St, Oa=oa, Om=om, Ci=cia, Cf=cfa, Cm=cm, A=A, LP=LP, same=same,
                ADV=np.asarray(adv, np.float32), RET=np.asarray(ret, np.float32), early=np.asarray(early, bool))


def new_way(paths):
    parts = [gtrj.arrays_from_gtrj(p, 0, 1, tm.run_reward)[0] for p in paths]
    Ar = gtrj.concat_arrays(parts)
    sel, ADV, RET, early, _ = tg.group_tensors(Ar)
    no = Ar["owned_mk"][sel].sum(1); nc = Ar["cand_mk"][sel].sum(1)
    mo = max(1, int(no.max())); mc = int(nc.max())
    return dict(St=Ar["st"][sel], Oa=Ar["owned"][sel, :mo], Om=Ar["owned_mk"][sel, :mo], Ci=Ar["cand"][sel, :mc], Cf=Ar["cand_f"][sel, :mc],
                Cm=Ar["cand_mk"][sel, :mc], A=Ar["action"][sel], LP=Ar["log_prob"][sel], same=Ar["same"][sel], ADV=ADV, RET=RET, early=early)


def main():
    paths = sys.argv[1:]
    t0 = time.time(); a = old_way(paths); t1 = time.time(); b = new_way(paths); t2 = time.time()
    bad = []
    for k in a:
        x, y = np.asarray(a[k]), np.asarray(b[k])
        if x.shape != y.shape or x.dtype.kind != y.dtype.kind or not np.array_equal(x, y):
            bad.append(f"{k}: 前 {x.shape} {x.dtype} / 新 {y.shape} {y.dtype}")
    print(f"判断 {len(a['A'])}・前の作り {t1 - t0:.2f} 秒・まとめ処理 {t2 - t1:.2f} 秒 ({(t1 - t0) / max(1e-9, t2 - t1):.1f} 倍)")
    print("全部同じ" if not bad else "違う: " + " | ".join(bad))
    return 0 if not bad else 1


if __name__ == "__main__":
    sys.exit(main())
