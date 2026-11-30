# -*- coding: utf-8 -*-
"""GTRJ v2 (詰めた軌跡) が v1 と同じ学習の材料になるかを確かめる。 使い方: python test_v2.py <v1.gtrj> <v2.gtrj> (同じランを GPUSIM_GTRJ_V1=1 と既定で書いた物)"""
import sys
import numpy as np
import torch
import train_gpu as tg
import gtrj

tm = tg.tm


def main():
    p1, p2 = sys.argv[1], sys.argv[2]
    a, _ = gtrj.arrays_from_gtrj(p1, 0, 1, tm.run_reward)
    b, st2 = gtrj.arrays_from_gtrj(p2, 0, 1, tm.run_reward)
    assert not a.get("flat") and b.get("flat"), "1 本目は v1・2 本目は v2 を渡す"
    bad = []
    def eq(name, x, y):
        x, y = np.asarray(x), np.asarray(y)
        if x.shape != y.shape or not np.array_equal(x, y):
            bad.append(f"{name}: v1 {x.shape} / v2 {y.shape}")
    for k in ("st", "action", "log_prob", "bot_best", "same", "run_of", "t_in", "L_of", "run_seed", "run_reward"):
        eq(k, a[k], b[k])
    eq("all_rewards", np.array(a["all_rewards"]), np.array(b["all_rewards"]))
    # 1. 全部の判断を v1 と同じ幅に詰め直す
    N = len(a["action"]); sel = np.arange(N)
    own, omk, cid, cf, cmk = gtrj.pad_flat(b, sel, a["owned"].shape[1], a["cand"].shape[1])
    eq("owned", a["owned"], own); eq("owned_mk", a["owned_mk"], omk); eq("cand", a["cand"], cid); eq("cand_f", a["cand_f"], cf); eq("cand_mk", a["cand_mk"], cmk)
    # 2. 学習で使う GPU の上の小分けの詰め直し (無作為な 1,024 判断 × 20)
    D = tg.tf.DEV
    sa, *_ = tg.group_tensors(a); sb, ADVb, RETb, eb, _ = tg.group_tensors(b)
    sa2, ADVa, RETa, ea, _ = tg.group_tensors(a)
    eq("sel", sa2, sb); eq("ADV", ADVa, ADVb); eq("RET", RETa, RETb); eq("early", ea, eb)
    Fa = tg._Feed(a, sa, D); Fb = tg._Feed(b, sb, D)
    rng = np.random.default_rng(1)
    for r in range(20):
        j = torch.tensor(rng.choice(len(sa), size=min(1024, len(sa)), replace=False), device=D)
        xa = Fa.get(j); xb = Fb.get(j)
        # 幅は小分けの中の最大 (v2) と全体の最大 (v1) で違うので、 v2 の幅に切ってから比べる (切った外は v1 でも 0 のはず)
        for nm, ta, tb in zip(("St", "Oa", "Om", "Ci", "Cf", "Cm"), xa, xb):
            if ta.dim() >= 2 and nm != "St":
                w = tb.shape[1]
                if ta[:, w:].abs().sum().item() if ta.dtype != torch.bool else ta[:, w:].any().item():
                    bad.append(f"小分け {r} {nm}: v1 の幅の外に 0 でない値"); continue
                ta = ta[:, :w]
            if not torch.equal(ta.cpu(), tb.cpu()):
                bad.append(f"小分け {r} {nm}")
    print(f"判断 {N}・学びに使う判断 {len(sb)}・v2 の所持 {st2['hdr']['tot_own']}・候補 {st2['hdr']['tot_cand']}")
    print("全部同じ" if not bad else "違う: " + " | ".join(bad[:10]))
    return 0 if not bad else 1


if __name__ == "__main__":
    sys.exit(main())
