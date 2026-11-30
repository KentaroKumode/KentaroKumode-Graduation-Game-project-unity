# -*- coding: utf-8 -*-
import os, sys, time, copy
import numpy as np
import torch
import torch.nn as nn

sys.path.insert(0, r"C:\Users\kumod\wt\rl-combat\Tools\rl")
sys.path.insert(0, r"C:\Users\kumod\My project\Captures\rl\gpu\train")
import train_macro as tm
import train_fast as tf
import train_gpu as tg

D = tf.DEV

class FeedFast:
    def __init__(self, A, sel, D):
        self.D = D
        t = lambda x: torch.from_numpy(np.ascontiguousarray(x)).to(D, non_blocking=True)
        self.St = t(A["st"][sel])
        self.no = t(A["n_owned"][sel])
        self.nc = t(A["n_cands"][sel])
        self.oo = t(A["own_off"][sel])
        self.co = t(A["cand_off"][sel])
        self.of = t(A["own_flat"].astype(np.int64)) if len(A["own_flat"]) else torch.zeros(1, dtype=torch.int64, device=D)
        self.cf_ = t(A["cand_flat"].astype(np.int64)) if len(A["cand_flat"]) else torch.zeros(1, dtype=torch.int64, device=D)
        self.ff = t(A["feat_flat"]) if len(A["feat_flat"]) else torch.zeros((1, tm.MCD), device=D)
        self.mo = max(1, int(A["n_owned"][sel].max()))
        self.mc = max(1, int(A["n_cands"][sel].max()))
        self.ao = torch.arange(self.mo, device=D)[None, :]
        self.ac = torch.arange(self.mc, device=D)[None, :]
        self.z_o = torch.zeros((1, self.mo), dtype=torch.int64, device=D)
        self.z_c = torch.zeros((1, self.mc), dtype=torch.int64, device=D)

    def get(self, j):
        no = self.no[j]; nc = self.nc[j]
        om = self.ao < no[:, None]; cm = self.ac < nc[:, None]
        oi = torch.where(om, self.oo[j][:, None] + self.ao, self.z_o)
        ci = torch.where(cm, self.co[j][:, None] + self.ac, self.z_c)
        Oa = torch.where(om, self.of[oi], self.z_o)
        Ci = torch.where(cm, self.cf_[ci], self.z_c)
        Cf = self.ff[ci] * cm[:, :, None].float()
        return self.St[j], Oa, om, Ci, Cf, cm

# Verify exact parity on 8192 steps with identical minibatch indices
rng = np.random.default_rng(42)
N = 8192
no = rng.integers(0, 35, size=N, dtype=np.int64)
nc = rng.integers(2, 12, size=N, dtype=np.int64)
oo = np.zeros(N, dtype=np.int64); co = np.zeros(N, dtype=np.int64)
if N > 1:
    oo[1:] = np.cumsum(no[:-1], dtype=np.int64)
    co[1:] = np.cumsum(nc[:-1], dtype=np.int64)
tot_o = int(no.sum()); tot_c = int(nc.sum())
A = {
    "flat": True,
    "st": rng.standard_normal((N, tm.MSD)).astype(np.float32),
    "n_owned": no, "n_cands": nc, "own_off": oo, "cand_off": co,
    "own_flat": rng.integers(1, 200, size=max(1, tot_o), dtype=np.uint16),
    "cand_flat": rng.integers(0, 400, size=max(1, tot_c), dtype=np.uint16),
    "feat_flat": rng.standard_normal((max(1, tot_c), tm.MCD)).astype(np.float32),
    "action": np.array([rng.integers(0, int(c)) for c in nc], dtype=np.int64),
    "log_prob": rng.uniform(-3.0, -0.1, size=N).astype(np.float32),
    "same": np.ones(N, dtype=bool),
    "run_of": np.arange(N) // 16,
    "t_in": np.arange(N) % 16,
    "L_of": np.full(N, 16, dtype=np.int32),
    "run_seed": np.repeat(np.arange(N // 128), 8),
    "run_reward": rng.uniform(0.0, 5.0, size=N // 16).astype(np.float32),
}
A["all_rewards"] = list(zip(A["run_seed"], A["run_reward"]))

net1 = tm.MacroPolicy().to(D)
tm.load_ckpt_if_match(net1, r"c:\Users\kumod\My project\Captures\rl\gpu\sim_neon\work\train_neon\ckpt.pt", "")
net2 = copy.deepcopy(net1)

sel = np.arange(N)
f_old = tg._Feed(A, sel, D)
f_new = FeedFast(A, sel, D)
j = torch.arange(1024, device=D)
Act = torch.from_numpy(A["action"]).to(D)
LP = torch.from_numpy(A["log_prob"]).to(D)
ADVt = torch.randn(N, device=D)
RETt = torch.randn(N, device=D)

St1, Oa1, Om1, Ci1, Cf1, Cm1 = f_old.get(j)
lg1, v1 = net1(St1, Oa1, Om1, Ci1, Cf1, Cm1)
dist1 = torch.distributions.Categorical(logits=lg1)
r1 = torch.exp(dist1.log_prob(Act[j]) - LP[j])
loss1 = -torch.min(r1 * ADVt[j], torch.clamp(r1, 0.8, 1.2) * ADVt[j]).mean() + 0.5 * ((v1 - RETt[j]) ** 2).mean() - 0.001 * dist1.entropy().mean()
loss1.backward()

St2, Oa2, Om2, Ci2, Cf2, Cm2 = f_new.get(j)
lg2, v2 = net2(St2, Oa2, Om2, Ci2, Cf2, Cm2)
logp2 = torch.log_softmax(lg2, dim=-1)
nlp2 = logp2.gather(1, Act[j, None]).squeeze(1)
ent2 = -(logp2.exp().masked_fill(~Cm2, 0.0) * logp2.masked_fill(~Cm2, 0.0)).sum(-1)
r2 = torch.exp(nlp2 - LP[j])
loss2 = -torch.min(r2 * ADVt[j], torch.clamp(r2, 0.8, 1.2) * ADVt[j]).mean() + 0.5 * ((v2 - RETt[j]) ** 2).mean() - 0.001 * ent2.mean()
loss2.backward()

max_gdiff = max((p1.grad - p2.grad).abs().max().item() for p1, p2 in zip(net1.parameters(), net2.parameters()))
print(f"PARITY loss_diff={abs(loss1.item() - loss2.item()):.3e} max_grad_diff={max_gdiff:.3e}")

# Benchmark full 3.2M-step 4-epoch pure-FP32 update wall time
N_big = 3_200_000
sel_b = np.arange(N_big) % N
A_big = {
    "flat": True,
    "st": A["st"][sel_b],
    "n_owned": A["n_owned"][sel_b], "n_cands": A["n_cands"][sel_b],
    "own_off": A["own_off"][sel_b], "cand_off": A["cand_off"][sel_b],
    "own_flat": A["own_flat"], "cand_flat": A["cand_flat"], "feat_flat": A["feat_flat"],
    "action": A["action"][sel_b], "log_prob": A["log_prob"][sel_b],
}
torch.cuda.synchronize()
t0 = time.time()
fb = FeedFast(A_big, np.arange(N_big), D)
ActB = torch.from_numpy(A_big["action"]).to(D)
LPB = torch.from_numpy(A_big["log_prob"]).to(D)
ADVB = torch.randn(N_big, device=D)
RETB = torch.randn(N_big, device=D)
opt = torch.optim.Adam(net2.parameters(), lr=1e-4)
for mb_test in (1024, 4096):
    torch.cuda.synchronize()
    ts = time.time()
    for _ in range(4):
        perm = torch.randperm(N_big, device=D)
        for k in range(0, N_big, mb_test):
            jj = perm[k:k + mb_test]
            St, Oa, Om, Ci, Cf, Cm = fb.get(jj)
            lg, v = net2(St, Oa, Om, Ci, Cf, Cm)
            logp = torch.log_softmax(lg, dim=-1)
            nlp = logp.gather(1, ActB[jj, None]).squeeze(1)
            ent = -(logp.exp().masked_fill(~Cm, 0.0) * logp.masked_fill(~Cm, 0.0)).sum(-1)
            r = torch.exp(nlp - LPB[jj])
            adv = ADVB[jj]
            loss = -torch.min(r * adv, torch.clamp(r, 0.8, 1.2) * adv).mean() + 0.5 * ((v - RETB[jj]) ** 2).mean() - 0.001 * ent.mean()
            opt.zero_grad(set_to_none=True); loss.backward(); nn.utils.clip_grad_norm_(net2.parameters(), 0.5); opt.step()
    torch.cuda.synchronize()
    print(f"BENCH_3.2M_4EP mb={mb_test}: {time.time() - ts:.2f}s")
