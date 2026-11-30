# -*- coding: utf-8 -*-
"""GPU 版ゲーム (または CPU アダプタ) と PPO 学習 (train_fast.update) をつなぐ駆動。

引数名は train_fast.py と統一。シード既定は 1 億番台 (100,000,000〜)。
ランナー契約 (--sim-exe 指定時):
  <sim-exe> --run-speed <R> --seed0 <s0> --bot ultra-sample --weights <w.bytes> --weights-ver <v> --gtrj-out <batch.gtrj>
--sim-exe が空なら cpu_rollout_to_gtrj.py (CPU のワーカー) で同じ GTRJ を作る。
"""
import argparse
import os
import subprocess
import sys
import time
import numpy as np
import torch

HERE = os.path.dirname(os.path.abspath(__file__))
# 網と PPO の道具 (train_macro / train_fast) の置き場: RL_DIR → 手元の worktree → この隣 (Colab の包みは隣に写す)
RL_DIR = os.environ.get("RL_DIR") or r"C:\Users\kumod\wt\rl-combat\Tools\rl"
if not os.path.isfile(os.path.join(RL_DIR, "train_macro.py")):
    RL_DIR = HERE
if RL_DIR not in sys.path:
    sys.path.insert(0, RL_DIR)
import json  # noqa: E402
import torch.nn as nn  # noqa: E402
import train_macro as tm  # noqa: E402
import train_fast as tf  # noqa: E402
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import gtrj  # noqa: E402


_SIM = None  # 常駐の GpuSim (--serve)


def _sim_line(p):
    line = p.stdout.readline()
    if not line:
        raise RuntimeError(f"GpuSim が止まった (終了コード {p.poll()})")
    return line.rstrip("\r\n")


def update_group(net, opt, eps, seeds, run_rewards, ent, clip=0.2, epochs=4, mb=1024):
    """同じシードの K 本を基準にする PPO の更新。
    利得 = そのランの報酬 − 同じシードのほかの K−1 本の報酬の平均 (自分を除く = 偏りなし)。 1 ランの中の判断は同じ利得 (報酬はランの終わりだけ・γ=1)。
    シードの引きの良し悪しが基準に入るので、 価値の頭の見込みより雑音が小さい。 価値の頭はランの報酬へ学ばせ続ける (見込みの説明率を見るため・手の学びには使わない)。
    返す物は tf.update と同じ並び。"""
    from collections import defaultdict
    tot = defaultdict(float); cnt = defaultdict(int)
    for s, r in run_rewards:
        tot[s] += r; cnt[s] += 1
    xs, adv_run, ret_run, early = [], [], [], []
    solo = 0
    for (ep, fr), s in zip(eps, seeds):
        k = cnt[s]
        if k < 2:
            solo += 1; continue
        a = fr - (tot[s] - fr) / (k - 1)
        L = len(ep)
        for t, x in enumerate(ep):
            xs.append(x); adv_run.append(a); ret_run.append(fr); early.append(t < L / 3)
    n = len(xs)
    if n == 0:
        raise RuntimeError("同じシードが 2 本以上のランが無い (--group を 2 以上に)")
    St = torch.tensor(np.stack([x[0] for x in xs]), device=tf.DEV)
    oa, om = tm.pad_owned([x[1] for x in xs]); cia, cfa, cm = tm.pad_cands([x[2] for x in xs], [x[3] for x in xs])
    Oa, Om, Ci, Cf, Cm = (torch.tensor(t, device=tf.DEV) for t in (oa, om, cia, cfa, cm))
    A = torch.tensor([x[4] for x in xs], device=tf.DEV); LP = torch.tensor([x[5] for x in xs], dtype=torch.float32, device=tf.DEV)
    same = np.array([x[7] == "same" for x in xs], bool)
    vv, lpn, ents = [], [], []
    with torch.no_grad():
        for k in range(0, n, 4096):
            sl = slice(k, k + 4096)
            lg, v = net(St[sl], Oa[sl], Om[sl], Ci[sl], Cf[sl], Cm[sl])
            logp = torch.log_softmax(lg, -1)
            ents.append(-(logp.exp() * logp.masked_fill(~Cm[sl], 0)).sum(-1))
            lpn.append(logp.gather(1, A[sl, None]).squeeze(1)); vv.append(v)
    V = torch.cat(vv).cpu().numpy(); lp_now = torch.cat(lpn).cpu().numpy(); entm = float(torch.cat(ents).mean())
    d = np.abs(lp_now - LP.cpu().numpy())[same]
    ADV = np.asarray(adv_run, np.float32); RET = np.asarray(ret_run, np.float32); early = np.asarray(early, bool)
    evar = lambda m: float(1.0 - np.var(RET[m] - V[m]) / max(1e-8, np.var(RET[m]))) if m.any() else 0.0
    ev_all, ev_early = evar(np.ones(n, bool)), evar(early)
    sd = float(ADV.std())
    ADVt = torch.tensor(ADV / (sd + 1e-8), device=tf.DEV); RETt = torch.tensor(RET, device=tf.DEV)   # 平均は組ごとに 0 なので引かない
    idx = np.arange(n)
    for _ in range(epochs):
        np.random.shuffle(idx)
        for k in range(0, n, mb):
            j = torch.tensor(idx[k:k + mb], device=tf.DEV)
            lg, v = net(St[j], Oa[j], Om[j], Ci[j], Cf[j], Cm[j])
            dist = torch.distributions.Categorical(logits=lg)
            ratio = torch.exp(dist.log_prob(A[j]) - LP[j]); adv = ADVt[j]
            loss = -torch.min(ratio * adv, torch.clamp(ratio, 1 - clip, 1 + clip) * adv).mean() \
                + 0.5 * ((v - RETt[j]) ** 2).mean() - ent * dist.entropy().mean()
            opt.zero_grad(); loss.backward(); nn.utils.clip_grad_norm_(net.parameters(), 0.5); opt.step()
    nz = float((ADV != 0).mean())
    return (float(d.mean()) if d.size else 0.0, float(d.max()) if d.size else 0.0, entm, ev_all, ev_early, nz, solo)


def group_tensors(A):
    """update_group と同じ材料 (利得・報酬・序盤の印・網の入力) を、 arrays_from_gtrj の配列から作る (判断ごとの輪なし)。"""
    from collections import defaultdict
    tot = defaultdict(float); cnt = defaultdict(int)
    for s, r in A["all_rewards"]:
        tot[s] += r; cnt[s] += 1
    seeds = A["run_seed"]; rr = A["run_reward"].astype(np.float64)
    k = np.array([cnt[int(s)] for s in seeds], np.int64); t = np.array([tot[int(s)] for s in seeds], np.float64)
    ok_run = k >= 2
    adv_run = np.where(ok_run, rr - (t - rr) / np.maximum(1, k - 1), 0.0).astype(np.float32)
    keep = ok_run[A["run_of"]]
    solo = int((~ok_run).sum())
    sel = np.nonzero(keep)[0]
    ADV = adv_run[A["run_of"][sel]]; RET = A["run_reward"][A["run_of"][sel]].astype(np.float32)
    early = A["t_in"][sel] < A["L_of"][sel] / 3
    return sel, ADV, RET, early, solo


class _Feed:
    """網の入力を、 判断の添字 j (GPU の LongTensor) の分だけ作る。 詰めた形 (v2・flat) は j の中の最大の幅に GPU の上で詰め直す (空きは 0・v1 と同じ埋め方)。"""
    def __init__(self, A, sel, D):
        self.D = D
        t = lambda x: torch.from_numpy(np.ascontiguousarray(x)).to(D)
        self.St = t(A["st"][sel])
        self.flat = bool(A.get("flat"))
        if self.flat:
            self.no = t(A["n_owned"][sel]); self.nc = t(A["n_cands"][sel])
            self.oo = t(A["own_off"][sel]); self.co = t(A["cand_off"][sel])
            self.of = t(A["own_flat"].astype(np.int64)) if len(A["own_flat"]) else torch.zeros(1, dtype=torch.int64, device=D)
            self.cf_ = t(A["cand_flat"].astype(np.int64)) if len(A["cand_flat"]) else torch.zeros(1, dtype=torch.int64, device=D)
            self.ff = t(A["feat_flat"]) if len(A["feat_flat"]) else torch.zeros((1, tm.MCD), device=D)
        else:
            no = A["owned_mk"][sel].sum(1); nc = A["cand_mk"][sel].sum(1)
            mo = max(1, int(no.max())); mc = int(nc.max())
            self.Oa = t(A["owned"][sel, :mo]); self.Om = t(A["owned_mk"][sel, :mo])
            self.Ci = t(A["cand"][sel, :mc]); self.Cf = t(A["cand_f"][sel, :mc]); self.Cm = t(A["cand_mk"][sel, :mc])

    def get(self, j):
        if not self.flat:
            return self.St[j], self.Oa[j], self.Om[j], self.Ci[j], self.Cf[j], self.Cm[j]
        no = self.no[j]; nc = self.nc[j]
        mo = max(1, int(no.max())); mc = max(1, int(nc.max()))
        ao = torch.arange(mo, device=self.D)[None, :]; ac = torch.arange(mc, device=self.D)[None, :]
        om = ao < no[:, None]; cm = ac < nc[:, None]
        oi = torch.where(om, self.oo[j][:, None] + ao, torch.zeros_like(ao)); ci = torch.where(cm, self.co[j][:, None] + ac, torch.zeros_like(ac))
        Oa = torch.where(om, self.of[oi], torch.zeros_like(oi)); Ci = torch.where(cm, self.cf_[ci], torch.zeros_like(ci))
        Cf = self.ff[ci] * cm[:, :, None].to(self.ff.dtype)
        return self.St[j], Oa, om, Ci, Cf, cm


def update_group_arrays(net, opt, A, ent, clip=0.2, epochs=4, mb=1024):
    """update_group の配列版 (中身の計算は同じ)。 A は arrays_from_gtrj の形 (v1 の詰め直し済み・v2 の詰めたまま のどちらでも)。"""
    sel, ADV, RET, early, solo = group_tensors(A)
    n = len(sel)
    if n == 0:
        raise RuntimeError("同じシードが 2 本以上のランが無い (--group を 2 以上に)")
    D = tf.DEV
    F = _Feed(A, sel, D)
    Act = torch.from_numpy(A["action"][sel]).to(D); LP = torch.from_numpy(A["log_prob"][sel]).to(D)
    same = A["same"][sel]
    vv, lpn, ents = [], [], []
    with torch.no_grad():
        for k in range(0, n, 4096):
            j = torch.arange(k, min(n, k + 4096), device=D)
            St, Oa, Om, Ci, Cf, Cm = F.get(j)
            lg, v = net(St, Oa, Om, Ci, Cf, Cm)
            logp = torch.log_softmax(lg, -1)
            ents.append(-(logp.exp() * logp.masked_fill(~Cm, 0)).sum(-1))
            lpn.append(logp.gather(1, Act[j, None]).squeeze(1)); vv.append(v)
    V = torch.cat(vv).cpu().numpy(); lp_now = torch.cat(lpn).cpu().numpy(); entm = float(torch.cat(ents).mean())
    d = np.abs(lp_now - LP.cpu().numpy())[same]
    evar = lambda m: float(1.0 - np.var(RET[m] - V[m]) / max(1e-8, np.var(RET[m]))) if m.any() else 0.0
    ev_all, ev_early = evar(np.ones(n, bool)), evar(early)
    sd = float(ADV.std())
    ADVt = torch.tensor(ADV / (sd + 1e-8), device=D); RETt = torch.tensor(RET, device=D)
    idx = np.arange(n)
    for _ in range(epochs):
        np.random.shuffle(idx)
        for k in range(0, n, mb):
            j = torch.tensor(idx[k:k + mb], device=D)
            St, Oa, Om, Ci, Cf, Cm = F.get(j)
            lg, v = net(St, Oa, Om, Ci, Cf, Cm)
            dist = torch.distributions.Categorical(logits=lg)
            ratio = torch.exp(dist.log_prob(Act[j]) - LP[j]); adv = ADVt[j]
            loss = -torch.min(ratio * adv, torch.clamp(ratio, 1 - clip, 1 + clip) * adv).mean()                 + 0.5 * ((v - RETt[j]) ** 2).mean() - ent * dist.entropy().mean()
            opt.zero_grad(); loss.backward(); nn.utils.clip_grad_norm_(net.parameters(), 0.5); opt.step()
    nz = float((ADV != 0).mean())
    return (float(d.mean()) if d.size else 0.0, float(d.max()) if d.size else 0.0, entm, ev_all, ev_early, nz, solo)


def serve_batch(args, wpath, ver, seed_start, n_runs, out_gtrj):
    """常駐の GpuSim に 1 バッチを頼む。 1 回目だけ起動してカーネルを読み込み、 以後は重みだけ差し替える。"""
    global _SIM
    if _SIM is None or _SIM.poll() is not None:
        _SIM = subprocess.Popen([args.sim_exe, "--serve"], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                text=True, encoding="utf-8", bufsize=1)
        while True:
            ln = _sim_line(_SIM)
            if ln == "READY":
                break
            print(ln, flush=True)
    for x in (wpath, out_gtrj):
        if "\t" in x:
            raise ValueError(f"場所にタブがある: {x}")
    grp = f"\t{args.group}" if args.group > 1 else ""
    _SIM.stdin.write(f"ROLL\t{n_runs}\t{seed_start}\t{wpath}\t{ver}\t{out_gtrj}{grp}\n")
    _SIM.stdin.flush()
    while True:
        ln = _sim_line(_SIM)
        if ln.startswith("DONE "):
            return 0
        if ln.startswith("FAIL "):
            raise RuntimeError("GpuSim: " + ln[5:])
        print(ln, flush=True)


def run_batch(args, wpath, ver, seed_start, n_runs, out_gtrj):
    if args.sim_exe and not args.no_serve:
        return serve_batch(args, wpath, ver, seed_start, n_runs, out_gtrj)
    if args.sim_exe:
        # GpuSim の今ある口 (照合なしで N ランを回し、 Ultra が確率で引いた手の軌跡を GTRJ に書く・Program.cs の --run-speed)
        cmd = [
            args.sim_exe, "--run-speed", str(n_runs),
            "--seed0", str(seed_start),
            "--bot", "ultra-sample",
            "--weights", wpath,
            "--weights-ver", str(ver),
            "--gtrj-out", out_gtrj,
        ] + (["--copies", str(args.group)] if args.group > 1 else [])
    else:
        cmd = [
            sys.executable, os.path.join(HERE, "cpu_rollout_to_gtrj.py"),
            "--weights", wpath,
            "--weights-ver", str(ver),
            "--seed-start", str(seed_start),
            "--runs", str(n_runs),
            "--out", out_gtrj,
            "--build-dir", args.build_dir,
            "--learn-dir", args.learn_dir,
            "--runs-dir", os.path.join(args.out_dir, "runs"),
            "--workers", str(min(22, args.workers)),
            "--tag", f"{args.tag}_v{ver}",
        ]
    res = subprocess.run(cmd, check=True)
    return res.returncode


def main():
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    ap = argparse.ArgumentParser()
    # train_fast.py と同一の引数名
    ap.add_argument("--init", required=True)
    ap.add_argument("--ckpt", required=True)
    ap.add_argument("--updates", type=int, default=2)
    ap.add_argument("--rollout", type=int, default=12000)
    ap.add_argument("--workers", type=int, default=4, help="CPU アダプタ使用時のワーカー数 (上限 22)")
    ap.add_argument("--lr", type=float, default=1e-4)
    ap.add_argument("--ent", type=float, default=0.001)
    ap.add_argument("--gamma", type=float, default=1.0)
    ap.add_argument("--lam", type=float, default=0.95)
    ap.add_argument("--tag", required=True)
    ap.add_argument("--build-dir", default=os.path.join(tm.DEFAULT_PROJ, "Captures", "rl", "build_fast"))
    ap.add_argument("--learn-dir", default=os.path.join(tm.DEFAULT_PROJ, "Captures", "rl", "learn_base"))
    ap.add_argument("--out-dir", default=HERE)
    ap.add_argument("--train-seed0", type=int, default=100_000_000, help="新しい学習は 1 億番台から")
    ap.add_argument("--torch-seed", type=int, default=-1)
    ap.add_argument("--save-every", type=int, default=0)
    ap.add_argument("--max-stale", type=int, default=1)
    # GPU 駆動の追加引数
    ap.add_argument("--sim-exe", default="", help="GPU 版実行ファイル (空なら cpu_rollout_to_gtrj.py を使用)")
    ap.add_argument("--runs-per-batch", type=int, default=0, help="1 回の起動で回すラン数 (0 = rollout/110 を目安に自動)")
    ap.add_argument("--keep-gtrj", action="store_true", help="バッチの .gtrj ファイルを削除せず残す")
    ap.add_argument("--no-serve", action="store_true", help="GpuSim をバッチごとに起動し直す (常駐させない・切り分け用)")
    ap.add_argument("--group", type=int, default=1, help="同じシードを何本回すか (2 以上で、 同じシードのほかの本の平均を基準にする学習)")
    ap.add_argument("--mb", type=int, default=1024, help="--group の更新の小分けの大きさ")
    ap.add_argument("--updates-per-batch", type=int, default=1, help="--group の時: 1 回に集めたバッチを、 シードで分けて何回の更新に使うか (G4 で大きなバッチを回す時)")
    ap.add_argument("--drop-stopped", action="store_true", help="止まったラン (GpuSim の入れ物の上限など) のシードの組ごと材料から外す。 外したシードは <ckpt>.dropped.tsv に残す")
    ap.add_argument("--slow-read", action="store_true", help="軌跡を判断ごとの輪で読む前の作り (配列で読む作りとの比べ・切り分け用)")
    ap.add_argument("--state", default="", help="続きから再開するための記録 (JSON・更新の番号と次のシード)。 空なら <ckpt>.state.json")
    args = ap.parse_args()
    gtrj.DROP_STOPPED = args.drop_stopped
    if args.group > 1 and (args.runs_per_batch <= 0 or args.runs_per_batch % args.group != 0):
        raise SystemExit(f"--runs-per-batch ({args.runs_per_batch}) は --group ({args.group}) の倍数にする")

    if args.train_seed0 < 100_000_000:
        print(f"[警告] train-seed0={args.train_seed0} は 1 億未満です (2,000万〜9,000万番台は使用済み)", flush=True)
    if args.torch_seed >= 0:
        torch.manual_seed(args.torch_seed)
        if torch.cuda.is_available():
            torch.cuda.manual_seed_all(args.torch_seed)
        np.random.seed(args.torch_seed)

    net = tm.MacroPolicy().to(tf.DEV)
    tm.load_ckpt_if_match(net, args.ckpt, args.init)
    opt = torch.optim.Adam(net.parameters(), lr=args.lr)

    wdir = os.path.join(args.out_dir, "weights", args.tag)
    tdir = os.path.join(args.out_dir, "traj", args.tag)
    os.makedirs(wdir, exist_ok=True)
    os.makedirs(tdir, exist_ok=True)
    path_of = lambda v: os.path.join(wdir, f"w{v}.bytes")
    tf.write_bytes(net, path_of(0))

    rpb = args.runs_per_batch if args.runs_per_batch > 0 else max(16, (args.rollout + 109) // 110)
    runner_name = os.path.basename(args.sim_exe) if args.sim_exe else f"cpu_adapter(w={min(22, args.workers)})"
    print(f"[GPU学習駆動] ランナー {runner_name}・device {tf.DEV}・lr {args.lr}・λ {args.lam}・γ {args.gamma}・ent {args.ent}"
          f"・rollout {args.rollout}・1バッチ {rpb} ラン・シード {args.train_seed0}〜・出力 {args.ckpt}", flush=True)

    # 続きから: ckpt は tm.load_ckpt_if_match が読む。 ここでは更新の番号と次のシードを戻す (同じシードを 2 度学ばない)
    spath = args.state or (os.path.splitext(args.ckpt)[0] + ".state.json")
    next_seed = args.train_seed0; first = 1
    if os.path.exists(spath) and os.path.exists(args.ckpt):
        with open(spath, encoding="utf-8") as f:
            stt = json.load(f)
        next_seed = int(stt["next_seed"]); first = int(stt["upd"]) + 1
        tf.write_bytes(net, path_of(first - 1))
        print(f"[GPU学習駆動] 続きから: 更新 {first} から・シード {next_seed}〜 ({spath})", flush=True)
    t0 = time.time()
    for upd in range(first, args.updates + 1):
        cur_ver = upd - 1
        done_eps = []; seeds = []; run_rewards = []
        steps = runs = c3s = c5s = agree = tot = stale = empty = over = 0
        t_start = time.time()
        bi = 0; parts = []; t_sim = t_read = 0.0
        fast = args.group > 1 and not args.slow_read   # 同じシードの基準の時は、 軌跡を配列のまま読む (判断ごとの Python の輪なし)
        while steps < args.rollout:
            gpath = os.path.join(tdir, f"u{upd}_b{bi}.gtrj")
            ts0 = time.time()
            run_batch(args, path_of(cur_ver), cur_ver, next_seed, rpb, gpath)
            t_sim += time.time() - ts0
            next_seed += rpb // max(1, args.group)
            tr0 = time.time()
            if fast:
                A_b, st = gtrj.arrays_from_gtrj(gpath, cur_ver, args.max_stale, tm.run_reward)
                parts.append(A_b); steps += st["tot"]
            else:
                eps_b, st = gtrj.episodes_from_gtrj(gpath, cur_ver, args.max_stale, tm.run_reward)
                done_eps.extend(eps_b); seeds.extend(st["seeds"]); run_rewards.extend(st["run_rewards"])
                steps += sum(len(ep) for ep, _ in eps_b)
            t_read += time.time() - tr0
            runs += st["runs"]; c3s += st["c3s"]; c5s += st["c5s"]
            agree += st["agree"]; tot += st["tot"]
            stale += st["stale"]; empty += st["empty"]; over += st["over"]
            if not args.keep_gtrj and os.path.exists(gpath):
                os.remove(gpath)
            bi += 1
        t_roll = time.time() - t_start
        t_u0 = time.time()
        extra = ""
        if args.group > 1:
            if fast:
                Aall = gtrj.concat_arrays(parts); S = max(1, args.updates_per_batch)
                if S == 1:
                    dmean, dmax, ent_m, ev_all, ev_early, nz, solo = update_group_arrays(net, opt, Aall, args.ent, mb=args.mb)
                else:
                    # 大きなバッチを、 シードで S 個に分けて続けて S 回更新する (同じシードの組は崩さない)。 2 回目からは少し古い網の材料 (PPO の比の切りが受ける)
                    for si in range(S):
                        As = gtrj.subset_arrays(Aall, lambda sd, si=si: sd % S == si)
                        r = update_group_arrays(net, opt, As, args.ent, mb=args.mb)
                        if si == 0:
                            dmean, dmax, ent_m, ev_all, ev_early, nz, solo = r
            else:
                dmean, dmax, ent_m, ev_all, ev_early, nz, solo = update_group(net, opt, done_eps, seeds, run_rewards, args.ent, mb=args.mb)
            extra = f" | 利得が 0 でない手 {nz*100:.1f}%" + (f"・1 本だけのシード {solo}" if solo else "") + f" | GpuSim {t_sim:.1f}s・軌跡の読み {t_read:.1f}s" + (f" | 1 バッチを {args.updates_per_batch} 回の更新に分けた" if args.updates_per_batch > 1 else "")
        else:
            dmean, dmax, ent_m, ev_all, ev_early = tf.update(net, opt, done_eps, args.gamma, args.lam, args.ent)
        t_upd = time.time() - t_u0
        if torch.cuda.is_available():
            torch.cuda.empty_cache()   # 次の集めで GpuSim が GPU の置き場を取れるよう、 PyTorch が持ったままのメモリーを返す

        if gtrj.DROPPED:
            with open(os.path.splitext(args.ckpt)[0] + ".dropped.tsv", "a", encoding="utf-8") as f:
                for sd, fl, pth in gtrj.DROPPED:
                    f.write("\t".join(str(x) for x in (upd, sd, fl, os.path.basename(pth))) + "\n")
            extra += f" | 止まって外したシード {len(gtrj.DROPPED)}"
            gtrj.DROPPED.clear()
        tf.write_bytes(net, path_of(upd))
        tm.save_ckpt(net, args.ckpt)
        with open(spath + ".tmp", "w", encoding="utf-8") as f:
            json.dump({"upd": upd, "next_seed": next_seed, "tag": args.tag}, f)
        os.replace(spath + ".tmp", spath)
        if args.save_every > 0 and upd % args.save_every == 0:
            tm.save_ckpt(net, f"{os.path.splitext(args.ckpt)[0]}_u{upd}.pt")
        if upd > 3 and os.path.exists(path_of(upd - 3)):
            os.remove(path_of(upd - 3))

        print(f"[GPU学習駆動 更新 {upd}/{args.updates}] ラン {runs} 手 {steps} | 3層 {c3s/max(1,runs)*100:.2f}% | ヴェスカ {c5s/max(1,runs)*100:.2f}%"
              f" | Super一致 {agree/max(1,tot):.3f} | エントロピー {ent_m:.3f} | 価値の説明率 {ev_all:.3f} (序盤 {ev_early:.3f})"
              f" | 対数確率の差 平均 {dmean:.1e} 最大 {dmax:.1e} | 古い {stale}・空 {empty}・超過 {over}"
              f"{extra} | 集め {t_roll:.1f}s 更新 {t_upd:.1f}s | {time.time()-t0:.0f}s", flush=True)


if __name__ == "__main__":
    main()
