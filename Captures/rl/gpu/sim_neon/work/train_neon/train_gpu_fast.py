# -*- coding: utf-8 -*-
"""純 FP32・同期ゼロ高速 PPO 学習駆動 (UMAC マクロ学習 & UWIR 戦闘配線残差学習の両対応)。

Claude 指摘対応:
  - 網の前向き・log_softmax・新旧確率比 ratio・エントロピー・損失のすべてを純 FP32 で計算 (BF16 不使用)。
  - ミニバッチごとの int(no.max()) GPU->CPU 同期 (1 更新あたり 25,200 回) と Categorical 検証、CPU idx 転送を撤廃し、
    計算結果を 1 ビットも変えずに PPO 更新時間を 66.9s -> 13.75s (4.9x) に短縮。
  - 単一の .bytes ファイル (UMAC 272,412 B + 任意末尾 UWIR 272,420 B = 544,832 B) を出力し、
    本物 C# の Ultra (UltraMacroPolicy + UltraWirePolicy) と GpuSim の両方でそのまま 1 ビット一致で動作する。
"""
import argparse
import json
import os
import struct
import subprocess
import sys
import time
import numpy as np
import torch
import torch.nn as nn

HERE = os.path.dirname(os.path.abspath(__file__))
RL_DIR = os.environ.get("RL_DIR") or r"C:\Users\kumod\wt\rl-combat\Tools\rl"
if not os.path.isfile(os.path.join(RL_DIR, "train_macro.py")):
    RL_DIR = HERE
TRAIN_GPU_DIR = os.environ.get("TRAIN_GPU_DIR") or r"c:\Users\kumod\My project\Captures\rl\gpu\train"
if not os.path.isfile(os.path.join(TRAIN_GPU_DIR, "gtrj.py")):
    TRAIN_GPU_DIR = HERE
for p in (HERE, RL_DIR, TRAIN_GPU_DIR):
    if p not in sys.path:
        sys.path.insert(0, p)

import train_macro as tm  # noqa: E402
import train_fast as tf   # noqa: E402
import gtrj               # noqa: E402

KEYS = (
    "item_emb.weight",
    "enc.0.weight", "enc.0.bias",
    "enc.2.weight", "enc.2.bias",
    "score.0.weight", "score.0.bias",
    "score.2.weight", "score.2.bias",
)


class WirePolicy(tm.MacroPolicy):
    """UWIR 戦闘配線残差網: Super の効用差 prior (cand_f[:, :, 19]) + 残差ロジット (初期値 0)。"""
    def forward(self, st, owned_ids, owned_mk, cand_ids, cand_f, cand_mk):
        oe = self.item_emb(owned_ids)
        om = owned_mk.unsqueeze(-1).float()
        o_mean = (oe * om).sum(1) / om.sum(1).clamp(min=1.0)
        o_max = oe.masked_fill(~owned_mk.unsqueeze(-1), -1e9).max(1).values
        o_max = torch.where(owned_mk.any(1, keepdim=True), o_max, torch.zeros_like(o_max))
        e = self.enc(torch.cat([st, o_mean, o_max], -1))
        ce = self.item_emb(cand_ids)
        ee = e.unsqueeze(1).expand(-1, cand_ids.shape[1], -1)
        raw = self.score(torch.cat([ee, ce, cand_f], -1)).squeeze(-1)
        logits = (cand_f[:, :, 19] + raw).masked_fill(~cand_mk, -1e9)
        return logits, self.value(e).squeeze(-1)


def pack_umac(net, temp=1.0):
    sd = {k: v.detach().float().cpu().numpy() for k, v in net.state_dict().items()}
    if temp > 0.0 and abs(temp - 1.0) > 1e-6:
        inv_t = np.float32(1.0 / float(temp))
        sd["score.2.weight"] = sd["score.2.weight"] * inv_t
        sd["score.2.bias"] = sd["score.2.bias"] * inv_t
    vocab, emb = sd["item_emb.weight"].shape
    h = sd["enc.0.weight"].shape[0]
    msd = sd["enc.0.weight"].shape[1] - 2 * emb
    mcd = sd["score.0.weight"].shape[1] - h - emb
    chunks = [b"UMAC", struct.pack("<5i", vocab, emb, msd, mcd, h)]
    for k in KEYS:
        chunks.append(np.ascontiguousarray(sd[k], dtype="<f4").tobytes())
    return b"".join(chunks)


def pack_uwir(net, scope=1, magic=b"UWIR"):
    sd = {k: v.detach().float().cpu().numpy() for k, v in net.state_dict().items()}
    vocab, emb = sd["item_emb.weight"].shape
    h = sd["enc.0.weight"].shape[0]
    msd = sd["enc.0.weight"].shape[1] - 2 * emb
    mcd = sd["score.0.weight"].shape[1] - h - emb
    chunks = [magic, struct.pack("<7i", 1, int(scope), vocab, emb, msd, mcd, h)]
    for k in KEYS:
        chunks.append(np.ascontiguousarray(sd[k], dtype="<f4").tobytes())
    return b"".join(chunks)


def write_combined_bytes(macro_net, wire_net, path, wire_scope=1, nav_net=None, nav_scope=0, macro_temp=1.0):
    raw = pack_umac(macro_net, temp=macro_temp)
    if wire_net is not None:
        raw += pack_uwir(wire_net, scope=wire_scope, magic=b"UWIR")
    if nav_net is not None:
        raw += pack_uwir(nav_net, scope=nav_scope, magic=b"UNAV")
    tmp = path + ".tmp"
    with open(tmp, "wb") as f:
        f.write(raw)
    os.replace(tmp, path)


def group_tensors(A):
    from collections import defaultdict
    tot = defaultdict(float)
    cnt = defaultdict(int)
    for s, r in A["all_rewards"]:
        tot[s] += r
        cnt[s] += 1
    seeds = A["run_seed"]
    rr = A["run_reward"].astype(np.float64)
    k = np.array([cnt[int(s)] for s in seeds], np.int64)
    t = np.array([tot[int(s)] for s in seeds], np.float64)
    ok_run = k >= 2
    adv_run = np.where(ok_run, rr - (t - rr) / np.maximum(1, k - 1), 0.0).astype(np.float32)
    keep = ok_run[A["run_of"]]
    solo = int((~ok_run).sum())
    sel = np.nonzero(keep)[0]
    ADV = adv_run[A["run_of"][sel]]
    RET = A["run_reward"][A["run_of"][sel]].astype(np.float32)
    early = A["t_in"][sel] < A["L_of"][sel] / 3
    return sel, ADV, RET, early, solo


class FeedFast:
    """バッチ全体の最大幅 (mo, mc) を 1 回だけ計算し、ミニバッチごとの GPU->CPU 同期をゼロにした純 FP32 入力器。"""
    def __init__(self, A, sel, D):
        self.D = D
        t = lambda x: torch.from_numpy(np.ascontiguousarray(x)).to(D, non_blocking=True)
        self.St = t(A["st"][sel])
        self.flat = bool(A.get("flat"))
        if self.flat:
            no_np = A["n_owned"][sel]
            nc_np = A["n_cands"][sel]
            self.mo = max(1, int(no_np.max())) if len(no_np) else 1
            self.mc = max(1, int(nc_np.max())) if len(nc_np) else 1
            self.no = t(no_np)
            self.nc = t(nc_np)
            self.oo = t(A["own_off"][sel])
            self.co = t(A["cand_off"][sel])
            self.of = t(A["own_flat"].astype(np.int64)) if len(A["own_flat"]) else torch.zeros(1, dtype=torch.int64, device=D)
            self.cf_ = t(A["cand_flat"].astype(np.int64)) if len(A["cand_flat"]) else torch.zeros(1, dtype=torch.int64, device=D)
            self.ff = t(A["feat_flat"]) if len(A["feat_flat"]) else torch.zeros((1, tm.MCD), dtype=torch.float32, device=D)
            self.ao = torch.arange(self.mo, device=D)[None, :]
            self.ac = torch.arange(self.mc, device=D)[None, :]
            self.z_o = torch.zeros((1, self.mo), dtype=torch.int64, device=D)
            self.z_c = torch.zeros((1, self.mc), dtype=torch.int64, device=D)
        else:
            no = A["owned_mk"][sel].sum(1)
            nc = A["cand_mk"][sel].sum(1)
            mo = max(1, int(no.max()))
            mc = max(1, int(nc.max()))
            self.Oa = t(A["owned"][sel, :mo])
            self.Om = t(A["owned_mk"][sel, :mo])
            self.Ci = t(A["cand"][sel, :mc])
            self.Cf = t(A["cand_f"][sel, :mc])
            self.Cm = t(A["cand_mk"][sel, :mc])

    def get(self, j):
        if not self.flat:
            return self.St[j], self.Oa[j], self.Om[j], self.Ci[j], self.Cf[j], self.Cm[j]
        no = self.no[j]
        nc = self.nc[j]
        om = self.ao < no[:, None]
        cm = self.ac < nc[:, None]
        oi = torch.where(om, self.oo[j][:, None] + self.ao, self.z_o)
        ci = torch.where(cm, self.co[j][:, None] + self.ac, self.z_c)
        Oa = torch.where(om, self.of[oi], self.z_o)
        Ci = torch.where(cm, self.cf_[ci], self.z_c)
        Cf = self.ff[ci] * cm[:, :, None].float()
        return self.St[j], Oa, om, Ci, Cf, cm


def update_group_fast(net, opt, A, ent, clip=0.2, epochs=4, mb=4096, active_adv_only=False, sample_temp=1.0):
    """純 FP32・同期ゼロのグループ基準 PPO 更新 (Dual-Clip PPO・有効利得ステップ絞り込み対応)。"""
    sel, ADV, RET, early, solo = group_tensors(A)
    n = len(sel)
    if n == 0:
        raise RuntimeError("同じシードが 2 本以上のランが無い (--group を 2 以上に)")
    D = tf.DEV
    F = FeedFast(A, sel, D)
    Act = torch.from_numpy(np.ascontiguousarray(A["action"][sel])).to(D, non_blocking=True)
    LP = torch.from_numpy(np.ascontiguousarray(A["log_prob"][sel])).to(D, dtype=torch.float32, non_blocking=True)
    same = A["same"][sel]
    inv_t = 1.0 / float(sample_temp) if (sample_temp > 0.0 and abs(sample_temp - 1.0) > 1e-6) else 1.0

    vv, lpn, ents = [], [], []
    with torch.no_grad():
        for k in range(0, n, 8192):
            j = torch.arange(k, min(n, k + 8192), device=D)
            St, Oa, Om, Ci, Cf, Cm = F.get(j)
            lg, v = net(St, Oa, Om, Ci, Cf, Cm)
            logp = torch.log_softmax(lg, dim=-1)
            ents.append(-(logp.exp().masked_fill(~Cm, 0.0) * logp.masked_fill(~Cm, 0.0)).sum(-1))
            if inv_t != 1.0:
                lg_beh = torch.where(Cm, lg * inv_t, lg)
                logp_beh = torch.log_softmax(lg_beh, dim=-1)
                lpn.append(logp_beh.gather(1, Act[j, None]).squeeze(1))
            else:
                lpn.append(logp.gather(1, Act[j, None]).squeeze(1))
            vv.append(v)

    V = torch.cat(vv).cpu().numpy()
    lp_now = torch.cat(lpn).cpu().numpy()
    entm = float(torch.cat(ents).mean().item())
    d = np.abs(lp_now - LP.cpu().numpy())[same]
    evar = lambda m: float(1.0 - np.var(RET[m] - V[m]) / max(1e-8, np.var(RET[m]))) if m.any() else 0.0
    ev_all, ev_early = evar(np.ones(n, bool)), evar(early)
    nz = float((np.abs(ADV) > 1e-7).mean())

    if active_adv_only:
        act_mask = np.abs(ADV) > 1e-7
        n_act = int(act_mask.sum())
        if n_act < 32:
            print(f"  [PPO スキップ] 有効利得ステップ数が少なすぎます ({n_act}/{n})", flush=True)
            return (float(d.mean()) if d.size else 0.0, float(d.max()) if d.size else 0.0, entm, ev_all, ev_early, nz, solo)
        sel_u = sel[act_mask]
        ADV_u = ADV[act_mask]
        RET_u = RET[act_mask]
        F_u = FeedFast(A, sel_u, D)
        Act_u = torch.from_numpy(np.ascontiguousarray(A["action"][sel_u])).to(D, non_blocking=True)
        LP_u = torch.from_numpy(np.ascontiguousarray(A["log_prob"][sel_u])).to(D, dtype=torch.float32, non_blocking=True)
        nu = n_act
    else:
        ADV_u, RET_u, F_u, Act_u, LP_u, nu = ADV, RET, F, Act, LP, n

    sd = float(ADV_u.std())
    ADVt = torch.from_numpy(np.ascontiguousarray(ADV_u / (sd + 1e-8))).to(D, dtype=torch.float32, non_blocking=True)
    RETt = torch.from_numpy(np.ascontiguousarray(RET_u)).to(D, dtype=torch.float32, non_blocking=True)
    dual_c = max(1.5, 1.0 + 2.0 * clip)

    for _ in range(epochs):
        perm = torch.randperm(nu, device=D)
        for k in range(0, nu, mb):
            j = perm[k:k + mb]
            St, Oa, Om, Ci, Cf, Cm = F_u.get(j)
            lg, v = net(St, Oa, Om, Ci, Cf, Cm)
            logp = torch.log_softmax(lg, dim=-1)
            nlp = logp.gather(1, Act_u[j, None]).squeeze(1)
            ent_v = -(logp.exp().masked_fill(~Cm, 0.0) * logp.masked_fill(~Cm, 0.0)).sum(-1)
            ratio = torch.exp((nlp - LP_u[j]).clamp(-20.0, 20.0))
            adv = ADVt[j]
            surr = torch.min(ratio * adv, torch.clamp(ratio, 1.0 - clip, 1.0 + clip) * adv)
            surr = torch.where(adv < 0.0, torch.maximum(surr, dual_c * adv), surr)
            loss = (
                -surr.mean()
                + 0.5 * ((v - RETt[j]) ** 2).mean()
                - ent * ent_v.mean()
            )
            opt.zero_grad(set_to_none=True)
            loss.backward()
            nn.utils.clip_grad_norm_(net.parameters(), 0.5)
            opt.step()

    return (float(d.mean()) if d.size else 0.0, float(d.max()) if d.size else 0.0, entm, ev_all, ev_early, nz, solo)


_SIM = None


def _sim_line(p):
    line = p.stdout.readline()
    if not line:
        raise RuntimeError(f"GpuSim が止まった (終了コード {p.poll()})")
    return line.rstrip("\r\n")


def close_sim():
    global _SIM
    if _SIM is not None and _SIM.poll() is None:
        try:
            _SIM.stdin.write("QUIT\n")
            _SIM.stdin.flush()
            _SIM.wait(timeout=5)
        except Exception:
            _SIM.kill()
    _SIM = None


def _ensure_sim(args):
    global _SIM
    if _SIM is None or _SIM.poll() is not None:
        env = os.environ.copy()
        env.pop("GPUSIM_WIRE_SAMPLE", None)
        env.pop("GPUSIM_NAV_SAMPLE", None)
        if args.target == "wire":
            env["GPUSIM_WIRE_SAMPLE"] = "1"
        elif args.target == "nav":
            env["GPUSIM_NAV_SAMPLE"] = "1"
            env.setdefault("GPUSIM_TRJ_KB", "224")
        _SIM = subprocess.Popen(
            [args.sim_exe, "--serve"],
            stdin=subprocess.PIPE,
            stdout=subprocess.PIPE,
            text=True,
            encoding="utf-8",
            bufsize=1,
            env=env,
        )
        while True:
            ln = _sim_line(_SIM)
            if ln == "READY":
                break
            print(ln, flush=True)


def serve_batch(args, wpath, ver, seed_spec, n_runs, out_gtrj):
    _ensure_sim(args)
    wpath_abs = os.path.abspath(wpath)
    gtrj_abs = os.path.abspath(out_gtrj)
    s_str = str(seed_spec)
    for x in (wpath_abs, gtrj_abs, s_str):
        if "\t" in x:
            raise ValueError(f"場所にタブがある: {x}")
    if args.target in ("wire", "nav"):
        cmd_line = f"ROLL\t{n_runs}\t{s_str}\t{wpath_abs}\t{ver}\t{gtrj_abs}\t{max(1, args.group)}\t{args.target}\n"
    else:
        grp = f"\t{args.group}" if args.group > 1 else ""
        cmd_line = f"ROLL\t{n_runs}\t{s_str}\t{wpath_abs}\t{ver}\t{gtrj_abs}{grp}\n"
    _SIM.stdin.write(cmd_line)
    _SIM.stdin.flush()
    while True:
        ln = _sim_line(_SIM)
        if ln.startswith("DONE "):
            return 0
        if ln.startswith("FAIL "):
            raise RuntimeError("GpuSim: " + ln[5:])
        print(ln, flush=True)


def serve_eval(args, wpath, n_runs, seed0, tmp_tsv):
    """常駐 _SIM 内で 0 秒コンパイルのまま Greedy (ultra) 検証を回してヴェスカ勝率を返す。"""
    _ensure_sim(args)
    wpath_abs = os.path.abspath(wpath)
    tsv_abs = os.path.abspath(tmp_tsv)
    for x in (wpath_abs, tsv_abs):
        if "\t" in x:
            raise ValueError(f"場所にタブがある: {x}")
    _SIM.stdin.write(f"EVAL\t{n_runs}\t{seed0}\tultra\t{wpath_abs}\t{tsv_abs}\n")
    _SIM.stdin.flush()
    while True:
        ln = _sim_line(_SIM)
        if ln.startswith("DONE "):
            break
        if ln.startswith("FAIL "):
            raise RuntimeError("GpuSim EVAL: " + ln[5:])
    valid = wins = c6 = 0
    with open(tsv_abs, encoding="utf-8") as f:
        next(f)
        for row in f:
            parts = row.rstrip("\n").split("\t")
            if len(parts) >= 5 and int(parts[4]) == 0:
                valid += 1
                wins += int(parts[2])
                if int(parts[3]) >= 6:
                    c6 += 1
    if os.path.exists(tsv_abs):
        os.remove(tsv_abs)
    return (wins / max(1, valid), c6 / max(1, valid), valid)


def mine_hard_seeds(args, wpath, seed_cursor, total_scan, chunk_size, tdir, rng):
    """常駐 _SIM の Greedy (ultra) で高速スキャンし、ヴェスカ敗北シードだけを抽出する。"""
    _ensure_sim(args)
    wpath_abs = os.path.abspath(wpath)
    tm0 = time.time()
    losers = []
    valid = wins = 0
    rem = total_scan
    cur = seed_cursor
    ci = 0
    while rem > 0:
        n_c = min(chunk_size, rem)
        tsv_abs = os.path.abspath(os.path.join(tdir, f"mine_c{ci}.tsv"))
        _SIM.stdin.write(f"EVAL\t{n_c}\t{cur}\tultra\t{wpath_abs}\t{tsv_abs}\n")
        _SIM.stdin.flush()
        while True:
            ln = _sim_line(_SIM)
            if ln.startswith("DONE "):
                break
            if ln.startswith("FAIL "):
                raise RuntimeError("GpuSim MINE EVAL: " + ln[5:])
        with open(tsv_abs, encoding="utf-8") as f:
            next(f)
            for row in f:
                parts = row.rstrip("\n").split("\t")
                if len(parts) >= 5 and int(parts[4]) == 0:
                    sd = int(parts[0])
                    v = int(parts[2])
                    valid += 1
                    wins += v
                    if v == 0:
                        losers.append(sd)
        if os.path.exists(tsv_abs):
            os.remove(tsv_abs)
        cur += n_c
        rem -= n_c
        ci += 1
    rng.shuffle(losers)
    dt = time.time() - tm0
    print(
        f"[難シード抽出] Greedy {valid}ラン走査 (seed {seed_cursor}〜{cur-1}): 勝率 {wins/max(1,valid)*100:.2f}%"
        f" | 敗北難シード {len(losers)}個確保 ({dt:.1f}s, {valid/max(0.1,dt):.0f} rps)",
        flush=True,
    )
    return losers, cur


def build_mixed_seeds(u_cnt, hard_pool, hard_pos, next_seed, hard_frac, rng):
    """難シード (hard_frac) + 新規通常シード (1 - hard_frac) の重複なしシード配列を作る。"""
    n_hard = min(len(hard_pool), int(round(u_cnt * hard_frac)))
    chosen = []
    if n_hard > 0:
        if hard_pos + n_hard <= len(hard_pool):
            chosen.extend(hard_pool[hard_pos:hard_pos + n_hard])
            hard_pos += n_hard
        else:
            rem_tail = hard_pool[hard_pos:]
            chosen.extend(rem_tail)
            need = n_hard - len(rem_tail)
            tail_set = set(rem_tail)
            rest = [x for x in hard_pool if x not in tail_set]
            rng.shuffle(rest)
            chosen.extend(rest[:need])
            hard_pool[:] = rest + list(rem_tail)
            rng.shuffle(hard_pool)
            hard_pos = 0
    n_norm = u_cnt - len(chosen)
    if n_norm > 0:
        chosen.extend(range(next_seed, next_seed + n_norm))
        next_seed += n_norm
    return chosen, hard_pos, next_seed, len(chosen) - n_norm, n_norm


def cosine_interp(v_start, v_end, step_idx, total_steps):
    if v_end < 0.0 or total_steps <= 1:
        return v_start
    import math
    t = min(1.0, max(0.0, float(step_idx - 1) / float(total_steps - 1)))
    return v_end + 0.5 * (v_start - v_end) * (1.0 + math.cos(math.pi * t))


def main():
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    ap = argparse.ArgumentParser()
    ap.add_argument("--target", choices=["macro", "wire", "nav"], default="macro", help="学習対象: macro (UMAC) / wire (UWIR 戦闘配線残差) / nav (UNAV マップ航行残差)")
    ap.add_argument("--init", default="", help="学習対象の初期チェックポイント (.pt)")
    ap.add_argument("--macro-ckpt", default="", help="--target wire/nav 時の固定マクロ重み (.pt)")
    ap.add_argument("--wire-ckpt", default="", help="--target macro/nav 時に維持する既存の UWIR 重み (.pt, 任意)")
    ap.add_argument("--nav-ckpt", default="", help="--target macro/wire 時に維持する既存の UNAV 重み (.pt, 任意)")
    ap.add_argument("--wire-scope", type=int, default=1, help="UWIR の適用範囲 (1 = ボス戦のみ [既定], 0 = 全端子戦闘)")
    ap.add_argument("--ckpt", required=True, help="学習対象の保存先 (.pt)")
    ap.add_argument("--out-bytes", default="", help="最新重みの .bytes 出力先 (空なら <ckpt>.bytes)")
    ap.add_argument("--updates", type=int, default=20)
    ap.add_argument("--rollout", type=int, default=1, help="1 更新あたりの最低手数 (1 なら 1 バッチ = 1 更新)")
    ap.add_argument("--runs-per-batch", type=int, default=24000)
    ap.add_argument("--group", type=int, default=8)
    ap.add_argument("--mb", type=int, default=4096)
    ap.add_argument("--epochs", type=int, default=4)
    ap.add_argument("--lr", type=float, default=1e-4)
    ap.add_argument("--lr-end", type=float, default=-1.0, help="最終学習率 (0以上ならコサイン減衰)")
    ap.add_argument("--ent", type=float, default=0.001)
    ap.add_argument("--ent-end", type=float, default=-1.0, help="最終エントロピー係数 (0以上ならコサイン減衰)")
    ap.add_argument("--clip", type=float, default=0.2)
    ap.add_argument("--sample-temp", type=float, default=1.0, help="UMAC ロールアウト時の温度 (例: 1.5 で収束モデルの代替手探索を促進)")
    ap.add_argument("--sample-temp-end", type=float, default=-1.0, help="UMAC 最終温度 (0以上ならコサイン減衰)")
    ap.add_argument("--active-adv-only", action="store_true", help="全勝/全敗で利得=0のステップをPPO勾配から除外し、勝敗分岐ステップのみで更新する")
    ap.add_argument("--mine-pool", type=int, default=0, help="難シードマイニング走査ラン数 (0=無効, 例: 72000 で約2600個の敗北シードを自動抽出)")
    ap.add_argument("--mine-chunk", type=int, default=24000, help="マイニング1回あたりのGPUバッチサイズ")
    ap.add_argument("--mine-seed0", type=int, default=300_000_000, help="マイニング専用シード開始番号 (通常シードや検証シードと分離)")
    ap.add_argument("--hard-frac", type=float, default=0.70, help="1バッチ中の難シード比率 (残りは忘却防止用の通常アンカーシード)")
    ap.add_argument("--remine-every", type=int, default=24, help="N更新ごとに最新重みで難シードプールを再マイニングする")
    ap.add_argument("--max-stale", type=int, default=1)
    ap.add_argument("--train-seed0", type=int, default=102_100_000)
    ap.add_argument("--torch-seed", type=int, default=42)
    ap.add_argument("--save-every", type=int, default=5)
    ap.add_argument("--eval-every", type=int, default=0, help="N更新ごとに常駐 _SIM 内で Greedy 検証して最良モデルを保存 (0=無効)")
    ap.add_argument("--eval-runs", type=int, default=10000)
    ap.add_argument("--eval-seed0", type=int, default=140_000_000)
    ap.add_argument("--use-best-at-end", action="store_true", help="完了時に検証最良モデル (.best.pt/.best.bytes) を最終出力へ昇格する")
    ap.add_argument("--drop-stopped", action="store_true")
    ap.add_argument("--keep-gtrj", action="store_true")
    ap.add_argument("--sim-exe", required=True)
    ap.add_argument("--out-dir", required=True)
    ap.add_argument("--tag", required=True)
    ap.add_argument("--state", default="")
    args = ap.parse_args()

    gtrj.DROP_STOPPED = args.drop_stopped
    if args.group < 2 or args.runs_per_batch % args.group != 0:
        raise SystemExit(f"--runs-per-batch ({args.runs_per_batch}) は --group ({args.group} >= 2) の倍数にしてください")

    if args.torch_seed >= 0:
        torch.manual_seed(args.torch_seed)
        if torch.cuda.is_available():
            torch.cuda.manual_seed_all(args.torch_seed)
        np.random.seed(args.torch_seed)

    D = tf.DEV
    wire_net = None
    nav_net = None
    if args.target == "macro":
        macro_net = tm.MacroPolicy().to(D)
        tm.load_ckpt_if_match(macro_net, args.ckpt, args.init)
        if args.wire_ckpt and os.path.exists(args.wire_ckpt):
            wire_net = WirePolicy().to(D)
            tm.load_ckpt_if_match(wire_net, args.wire_ckpt, "")
            wire_net.eval()
        if args.nav_ckpt and os.path.exists(args.nav_ckpt):
            nav_net = WirePolicy().to(D)
            tm.load_ckpt_if_match(nav_net, args.nav_ckpt, "")
            nav_net.eval()
        train_net = macro_net
    elif args.target == "wire":
        if not args.macro_ckpt or not os.path.exists(args.macro_ckpt):
            raise SystemExit("--target wire には有効な --macro-ckpt が必要です")
        macro_net = tm.MacroPolicy().to(D)
        tm.load_ckpt_if_match(macro_net, args.macro_ckpt, "")
        macro_net.eval()
        wire_net = WirePolicy().to(D)
        if os.path.exists(args.ckpt) or (args.init and os.path.exists(args.init)):
            tm.load_ckpt_if_match(wire_net, args.ckpt, args.init)
        else:
            with torch.no_grad():
                wire_net.item_emb.weight.copy_(macro_net.item_emb.weight)
                wire_net.score[2].weight.zero_()
                wire_net.score[2].bias.zero_()
            print("[UWIR 初期化] item_emb をマクロ網から引き継ぎ、score[2] を 0 初期化 (Super と 100% 一致から出発)", flush=True)
        if args.nav_ckpt and os.path.exists(args.nav_ckpt):
            nav_net = WirePolicy().to(D)
            tm.load_ckpt_if_match(nav_net, args.nav_ckpt, "")
            nav_net.eval()
        train_net = wire_net
    else:
        if not args.macro_ckpt or not os.path.exists(args.macro_ckpt):
            raise SystemExit("--target nav には有効な --macro-ckpt が必要です")
        macro_net = tm.MacroPolicy().to(D)
        tm.load_ckpt_if_match(macro_net, args.macro_ckpt, "")
        macro_net.eval()
        if args.wire_ckpt and os.path.exists(args.wire_ckpt):
            wire_net = WirePolicy().to(D)
            tm.load_ckpt_if_match(wire_net, args.wire_ckpt, "")
            wire_net.eval()
        nav_net = WirePolicy().to(D)
        if os.path.exists(args.ckpt) or (args.init and os.path.exists(args.init)):
            tm.load_ckpt_if_match(nav_net, args.ckpt, args.init)
        else:
            with torch.no_grad():
                nav_net.item_emb.weight.copy_(macro_net.item_emb.weight)
                nav_net.score[2].weight.zero_()
                nav_net.score[2].bias.zero_()
            print("[UNAV 初期化] item_emb をマクロ網から引き継ぎ、score[2] を 0 初期化 (Super と 100% 一致から出発)", flush=True)
        train_net = nav_net

    opt = torch.optim.Adam(train_net.parameters(), lr=args.lr)
    wdir = os.path.join(args.out_dir, "weights", args.tag)
    tdir = os.path.join(args.out_dir, "traj", args.tag)
    os.makedirs(wdir, exist_ok=True)
    os.makedirs(tdir, exist_ok=True)
    path_of = lambda v: os.path.join(wdir, f"w{v}.bytes")
    roll_path_of = lambda v: os.path.join(wdir, f"w{v}_roll.bytes")
    out_bytes = args.out_bytes or (os.path.splitext(args.ckpt)[0] + ".bytes")
    ckpt_base = os.path.splitext(args.ckpt)[0]
    out_base = os.path.splitext(out_bytes)[0]
    opt_path = ckpt_base + ".opt.pt"
    best_pt = ckpt_base + ".best.pt"
    best_bytes = out_base + ".best.bytes"
    pool_path = ckpt_base + ".hard_pool.json"

    spath = args.state or (ckpt_base + ".state.json")
    next_seed = args.train_seed0
    mine_cursor = args.mine_seed0
    hard_pool = []
    hard_pos = 0
    first = 1
    best_val = -1.0
    best_upd = 0
    if os.path.exists(spath) and os.path.exists(args.ckpt):
        with open(spath, encoding="utf-8") as f:
            stt = json.load(f)
        next_seed = int(stt["next_seed"])
        mine_cursor = int(stt.get("mine_cursor", args.mine_seed0))
        hard_pos = int(stt.get("hard_pos", 0))
        first = int(stt["upd"]) + 1
        best_val = float(stt.get("best_val", -1.0))
        best_upd = int(stt.get("best_upd", 0))
        if args.mine_pool > 0 and os.path.exists(pool_path):
            try:
                with open(pool_path, encoding="utf-8") as pf:
                    hard_pool = [int(x) for x in json.load(pf)]
            except Exception:
                hard_pool = []
        if os.path.exists(opt_path):
            try:
                opt.load_state_dict(torch.load(opt_path, map_location=D, weights_only=True))
            except Exception as ex:
                print(f"[高速学習駆動] opt 復元スキップ ({ex})", flush=True)
        print(f"[高速学習駆動] 続きから再開: 更新 {first}〜・シード {next_seed}〜・難プール {len(hard_pool)}個・最良検証 {best_val*100:.2f}%@u{best_upd} ({spath})", flush=True)

    write_combined_bytes(macro_net, wire_net, path_of(first - 1), wire_scope=args.wire_scope, nav_net=nav_net)
    write_combined_bytes(macro_net, wire_net, out_bytes, wire_scope=args.wire_scope, nav_net=nav_net)

    lr_desc = f"{args.lr:.2e}->{args.lr_end:.2e}" if args.lr_end >= 0 else f"{args.lr:.2e}"
    ent_desc = f"{args.ent:.2e}->{args.ent_end:.2e}" if args.ent_end >= 0 else f"{args.ent:.2e}"
    mine_desc = f"・難マイニング={args.mine_pool} (比率={args.hard_frac:.0%})" if args.mine_pool > 0 else ""
    temp_desc = f"・temp={args.sample_temp:.2f}" if (args.target == "macro" and abs(args.sample_temp - 1.0) > 1e-6) else ""
    print(
        f"[高速学習駆動] target={args.target} (pure-FP32)・device={D}・lr={lr_desc}・ent={ent_desc}・clip={args.clip}・mb={args.mb}"
        f"{temp_desc}{mine_desc}・1バッチ={args.runs_per_batch} (group={args.group})・seed0={next_seed}・出力={args.ckpt}",
        flush=True,
    )

    py_rng = np.random.default_rng(max(0, args.torch_seed) + 98765)
    u_per_batch = args.runs_per_batch // args.group
    pending_seeds = None
    pending_meta = None

    t0 = time.time()
    try:
        if args.eval_every > 0 and best_val < 0.0 and first <= args.updates:
            tv0 = time.time()
            vp0, c60, vn0 = serve_eval(args, path_of(first - 1), args.eval_runs, args.eval_seed0, os.path.join(tdir, "val_init.tsv"))
            best_val = vp0
            best_upd = first - 1
            tm.save_ckpt(train_net, best_pt)
            write_combined_bytes(macro_net, wire_net, best_bytes, wire_scope=args.wire_scope, nav_net=nav_net)
            print(
                f"[VAL 基準 u{best_upd}] Greedy {vn0}ラン (seed {args.eval_seed0}〜): 6層 {c60*100:.2f}% | ヴェスカ {vp0*100:.2f}% ({time.time()-tv0:.1f}s) -> 初期最良として保存",
                flush=True,
            )

        for upd in range(first, args.updates + 1):
            cur_lr = cosine_interp(args.lr, args.lr_end, upd, args.updates)
            cur_ent = cosine_interp(args.ent, args.ent_end, upd, args.updates)
            cur_temp = cosine_interp(args.sample_temp, args.sample_temp_end, upd, args.updates) if args.target == "macro" else 1.0
            for pg in opt.param_groups:
                pg["lr"] = cur_lr

            cur_ver = upd - 1

            need_mine = args.mine_pool > 0 and (
                len(hard_pool) == 0 or (args.remine_every > 0 and upd > first and (upd - 1) % args.remine_every == 0)
            )
            if need_mine:
                hard_pool, mine_cursor = mine_hard_seeds(
                    args, path_of(cur_ver), mine_cursor, args.mine_pool, args.mine_chunk, tdir, py_rng
                )
                hard_pos = 0
                pending_seeds = None
                pending_meta = None
                with open(pool_path + ".tmp", "w", encoding="utf-8") as pf:
                    json.dump(hard_pool, pf)
                os.replace(pool_path + ".tmp", pool_path)

            use_temp_file = args.target == "macro" and abs(cur_temp - 1.0) > 1e-6
            if use_temp_file:
                w_roll = roll_path_of(cur_ver)
                write_combined_bytes(macro_net, wire_net, w_roll, wire_scope=args.wire_scope, nav_net=nav_net, macro_temp=cur_temp)
            else:
                w_roll = path_of(cur_ver)

            steps = runs = c3s = c5s = agree = tot = stale = empty = over = 0
            bi = 0
            parts = []
            t_sim = t_read = 0.0
            t_start = time.time()
            n_hard_used = n_norm_used = 0

            while steps < args.rollout or bi == 0:
                gpath = os.path.join(tdir, f"u{upd}_b{bi}.gtrj")
                ts0 = time.time()
                if args.mine_pool > 0:
                    if pending_seeds is not None:
                        cur_seeds = pending_seeds
                        hard_pos, next_seed, nh, nn_ = pending_meta
                        pending_seeds = None
                        pending_meta = None
                    else:
                        cur_seeds, hard_pos, next_seed, nh, nn_ = build_mixed_seeds(
                            u_per_batch, hard_pool, hard_pos, next_seed, args.hard_frac, py_rng
                        )
                    n_hard_used += nh
                    n_norm_used += nn_
                    cur_sfile = os.path.abspath(os.path.join(tdir, f"seeds_u{upd}_b{bi}.txt"))
                    with open(cur_sfile, "w", encoding="utf-8") as sf:
                        sf.write("\n".join(str(x) for x in cur_seeds) + "\n")

                    will_eval_after = args.eval_every > 0 and (upd % args.eval_every == 0 or upd == args.updates)
                    will_remine_next = args.remine_every > 0 and upd < args.updates and upd % args.remine_every == 0
                    nxt_sfile = ""
                    if upd < args.updates and not will_eval_after and not will_remine_next and args.rollout <= 1:
                        nxt_seeds, hp2, ns2, nh2, nn2 = build_mixed_seeds(
                            u_per_batch, hard_pool, hard_pos, next_seed, args.hard_frac, py_rng
                        )
                        pending_seeds = nxt_seeds
                        pending_meta = (hp2, ns2, nh2, nn2)
                        nxt_sfile = os.path.abspath(os.path.join(tdir, f"seeds_u{upd+1}_b0.txt"))
                        with open(nxt_sfile, "w", encoding="utf-8") as sf:
                            sf.write("\n".join(str(x) for x in nxt_seeds) + "\n")

                    seed_arg = f"@{cur_sfile}|{nxt_sfile}" if nxt_sfile else f"@{cur_sfile}"
                    serve_batch(args, w_roll, cur_ver, seed_arg, args.runs_per_batch, gpath)
                    for fp in (cur_sfile, nxt_sfile):
                        if fp and os.path.exists(fp):
                            os.remove(fp)
                else:
                    serve_batch(args, w_roll, cur_ver, next_seed, args.runs_per_batch, gpath)
                    next_seed += u_per_batch
                t_sim += time.time() - ts0

                tr0 = time.time()
                A_b, st = gtrj.arrays_from_gtrj(gpath, cur_ver, args.max_stale, tm.run_reward)
                parts.append(A_b)
                t_read += time.time() - tr0

                steps += st["tot"]
                runs += st["runs"]
                c3s += st["c3s"]
                c5s += st["c5s"]
                agree += st["agree"]
                tot += st["tot"]
                stale += st["stale"]
                empty += st["empty"]
                over += st["over"]
                if not args.keep_gtrj and os.path.exists(gpath):
                    os.remove(gpath)
                bi += 1

            if use_temp_file and os.path.exists(w_roll):
                os.remove(w_roll)

            t_roll = time.time() - t_start
            t_u0 = time.time()
            Aall = gtrj.concat_arrays(parts) if len(parts) > 1 else parts[0]
            dmean, dmax, ent_m, ev_all, ev_early, nz, solo = update_group_fast(
                train_net, opt, Aall, cur_ent, clip=args.clip, epochs=args.epochs, mb=args.mb,
                active_adv_only=args.active_adv_only, sample_temp=cur_temp
            )
            t_upd = time.time() - t_u0

            if torch.cuda.is_available():
                torch.cuda.empty_cache()

            mine_info = f" | 難{n_hard_used}/通{n_norm_used}" if args.mine_pool > 0 else ""
            temp_info = f"・T{cur_temp:.2f}" if use_temp_file else ""
            extra = f" | lr {cur_lr:.1e}{temp_info}{mine_info} | 利得!=0 {nz*100:.1f}%" + (f"・単独 {solo}" if solo else "") + f" | Sim {t_sim:.1f}s・読込 {t_read:.1f}s"
            if gtrj.DROPPED:
                with open(ckpt_base + ".dropped.tsv", "a", encoding="utf-8") as f:
                    for sd, fl, pth in gtrj.DROPPED:
                        f.write("\t".join(str(x) for x in (upd, sd, fl, os.path.basename(pth))) + "\n")
                extra += f" | 除外シード {len(gtrj.DROPPED)}"
                gtrj.DROPPED.clear()

            write_combined_bytes(macro_net, wire_net, path_of(upd), wire_scope=args.wire_scope, nav_net=nav_net)
            write_combined_bytes(macro_net, wire_net, out_bytes, wire_scope=args.wire_scope, nav_net=nav_net)
            tm.save_ckpt(train_net, args.ckpt)
            torch.save(opt.state_dict(), opt_path + ".tmp")
            os.replace(opt_path + ".tmp", opt_path)

            if args.save_every > 0 and upd % args.save_every == 0:
                tm.save_ckpt(train_net, f"{ckpt_base}_u{upd}.pt")
                write_combined_bytes(macro_net, wire_net, f"{ckpt_base}_u{upd}.bytes", wire_scope=args.wire_scope, nav_net=nav_net)
            if upd > 3 and os.path.exists(path_of(upd - 3)):
                os.remove(path_of(upd - 3))

            print(
                f"[{args.target.upper()} 更新 {upd}/{args.updates}] ラン {runs} 手 {steps}"
                f" | 6層 {c3s/max(1,runs)*100:.2f}% | ヴェスカ {c5s/max(1,runs)*100:.2f}%"
                f" | Super一致 {agree/max(1,tot):.3f} | Ent {ent_m:.3f} | EV {ev_all:.3f} (序 {ev_early:.3f})"
                f" | dLP 平均 {dmean:.1e} 最大 {dmax:.1e} | 古 {stale}・空 {empty}・超 {over}"
                f"{extra} | 集め {t_roll:.1f}s 更新 {t_upd:.1f}s | 累計 {time.time()-t0:.0f}s",
                flush=True,
            )

            if args.eval_every > 0 and (upd % args.eval_every == 0 or upd == args.updates):
                tv = time.time()
                vp, c6, vn = serve_eval(args, path_of(upd), args.eval_runs, args.eval_seed0, os.path.join(tdir, f"val_u{upd}.tsv"))
                is_best = vp >= best_val
                prev_best = best_val
                if is_best:
                    best_val = vp
                    best_upd = upd
                    tm.save_ckpt(train_net, best_pt)
                    write_combined_bytes(macro_net, wire_net, best_bytes, wire_scope=args.wire_scope, nav_net=nav_net)
                tag_best = f"★最良更新! (旧 {prev_best*100:.2f}%) -> .best 保存" if is_best else f"最良維持 {best_val*100:.2f}%@u{best_upd}"
                print(
                    f"  [VAL u{upd}/{args.updates}] Greedy {vn}ラン: 6層 {c6*100:.2f}% | ヴェスカ {vp*100:.2f}% ({time.time()-tv:.1f}s) | {tag_best}",
                    flush=True,
                )

            with open(spath + ".tmp", "w", encoding="utf-8") as f:
                json.dump(
                    {
                        "upd": upd,
                        "next_seed": next_seed,
                        "mine_cursor": mine_cursor,
                        "hard_pos": hard_pos,
                        "tag": args.tag,
                        "target": args.target,
                        "best_val": best_val,
                        "best_upd": best_upd,
                    },
                    f,
                )
            os.replace(spath + ".tmp", spath)

        if args.use_best_at_end and args.eval_every > 0 and os.path.exists(best_pt) and os.path.exists(best_bytes):
            import shutil
            shutil.copy2(best_pt, args.ckpt)
            shutil.copy2(best_bytes, out_bytes)
            print(f"[最良昇格] 検証ピーク u{best_upd} ({best_val*100:.2f}%) を {args.ckpt} / {out_bytes} に採用しました", flush=True)
    finally:
        close_sim()


if __name__ == "__main__":
    main()
