# -*- coding: utf-8 -*-
"""GTRJ v1 軌跡バイナリの読み書き (GPU 版ゲーム F ↔ 学習駆動 train_gpu.py の共通口)。

仕様の正本: gpu/DESIGN.md §8-2。
  File Header (64 B):
    magic[4]="GTRJ", version=1, msd=28, mcd=20, max_owned=64, max_cands=24,
    max_decs_per_run=256, n_runs, n_decs, weights_ver(i32), seed_start(i64), reserved[16]
  Run Table (n_runs × 32 B):
    seed(i64), dec_offset(u32), dec_count(u32), depth(i32), weights_ver(i32),
    c3(u8), c5(u8), won(u8), flags(u8), reserved(u32)
  Decision Table (n_decs × 2,224 B):
    state(f32[28]), n_owned(u16), n_cands(u16), action(i32), bot_best(i32), log_prob(f32),
    owned_ids(u16[64]), cand_ids(u16[24]), cand_feats(f32[24, 20])
"""
import os
import struct
import numpy as np

MAGIC = b"GTRJ"
VERSION = 1
MSD = 28
MCD = 20
MAX_OWNED = 64
MAX_CANDS = 24
MAX_DECS_PER_RUN = 256

FLAG_DEC_OVER = 1 << 0
FLAG_OWNED_OVER = 1 << 1
FLAG_CANDS_OVER = 1 << 2
FLAG_RUN_OVER = 1 << 3

HDR_FMT = "<4sIIIIIIIIiq16s"
HDR_SIZE = struct.calcsize(HDR_FMT)
assert HDR_SIZE == 64

RUN_DTYPE = np.dtype([
    ("seed", "<i8"),
    ("dec_offset", "<u4"),
    ("dec_count", "<u4"),
    ("depth", "<i4"),
    ("weights_ver", "<i4"),
    ("c3", "<u1"),
    ("c5", "<u1"),
    ("won", "<u1"),
    ("flags", "<u1"),
    ("reserved", "<u4"),
], align=False)
assert RUN_DTYPE.itemsize == 32

DEC_DTYPE = np.dtype([
    ("state", "<f4", (MSD,)),
    ("n_owned", "<u2"),
    ("n_cands", "<u2"),
    ("action", "<i4"),
    ("bot_best", "<i4"),
    ("log_prob", "<f4"),
    ("owned_ids", "<u2", (MAX_OWNED,)),
    ("cand_ids", "<u2", (MAX_CANDS,)),
    ("cand_feats", "<f4", (MAX_CANDS, MCD)),
], align=False)
assert DEC_DTYPE.itemsize == 2224


def write_gtrj(path, runs, weights_ver=0, seed_start=0):
    """runs: list of dicts:
      {seed, depth, c3, c5, won, weights_ver, decs: [(s, owned, ci, cf, ai, lp, bb), ...]}
    書き終えてから os.replace で差し替える。"""
    n_runs = len(runs)
    total_decs = sum(min(len(r["decs"]), MAX_DECS_PER_RUN) for r in runs)
    run_arr = np.zeros(n_runs, dtype=RUN_DTYPE)
    dec_arr = np.zeros(total_decs, dtype=DEC_DTYPE)

    off = 0
    for ri, r in enumerate(runs):
        decs = r["decs"]
        flags = int(r.get("flags", 0))
        nd = len(decs)
        if nd > MAX_DECS_PER_RUN:
            flags |= FLAG_DEC_OVER
            nd = MAX_DECS_PER_RUN
        run_arr[ri]["seed"] = int(r["seed"])
        run_arr[ri]["dec_offset"] = off
        run_arr[ri]["dec_count"] = nd
        run_arr[ri]["depth"] = int(r["depth"])
        run_arr[ri]["weights_ver"] = int(r.get("weights_ver", weights_ver))
        run_arr[ri]["c3"] = 1 if r["c3"] else 0
        run_arr[ri]["c5"] = 1 if r["c5"] else 0
        run_arr[ri]["won"] = 1 if r["won"] else 0

        for k in range(nd):
            s, owned, ci, cf, ai, lp, bb = decs[k]
            d = dec_arr[off + k]
            d["state"][:] = np.asarray(s, dtype=np.float32)
            no = len(owned)
            if no > MAX_OWNED:
                flags |= FLAG_OWNED_OVER
                no = MAX_OWNED
            nc = len(ci)
            if nc > MAX_CANDS:
                flags |= FLAG_CANDS_OVER
                nc = MAX_CANDS
            d["n_owned"] = no
            d["n_cands"] = nc
            d["action"] = int(ai)
            d["bot_best"] = int(bb)
            d["log_prob"] = np.float32(lp)
            if no > 0:
                d["owned_ids"][:no] = np.asarray(owned[:no], dtype=np.uint16)
            if nc > 0:
                d["cand_ids"][:nc] = np.asarray(ci[:nc], dtype=np.uint16)
                d["cand_feats"][:nc, :] = np.asarray(cf[:nc], dtype=np.float32)
        run_arr[ri]["flags"] = flags
        off += nd

    hdr = struct.pack(
        HDR_FMT, MAGIC, VERSION, MSD, MCD, MAX_OWNED, MAX_CANDS, MAX_DECS_PER_RUN,
        n_runs, total_decs, int(weights_ver), int(seed_start), b"\x00" * 16,
    )
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    tmp = path + ".tmp"
    with open(tmp, "wb") as f:
        f.write(hdr)
        f.write(run_arr.tobytes())
        f.write(dec_arr.tobytes())
    os.replace(tmp, path)
    return n_runs, total_decs


def read_gtrj(path):
    """GTRJ v1 を一括読み込みし (header_dict, run_arr, dec_arr) を返す。"""
    with open(path, "rb") as f:
        buf = f.read()
    if len(buf) < HDR_SIZE:
        raise ValueError(f"GTRJ ファイルが短すぎる: {len(buf)} B")
    magic, ver, msd, mcd, max_o, max_c, max_d, n_runs, n_decs, wver, seed0, _ = struct.unpack_from(HDR_FMT, buf, 0)
    if magic != MAGIC or ver != VERSION:
        raise ValueError(f"GTRJ ヘッダ不一致: magic={magic!r} ver={ver}")
    if (msd, mcd) != (MSD, MCD) or max_o not in (64, 128) or max_c not in (24, 32):
        raise ValueError(f"GTRJ 次元不一致: {(msd, mcd, max_o, max_c)}")
    dec_dtype = np.dtype([
        ("state", "<f4", (msd,)),
        ("n_owned", "<u2"),
        ("n_cands", "<u2"),
        ("action", "<i4"),
        ("bot_best", "<i4"),
        ("log_prob", "<f4"),
        ("owned_ids", "<u2", (max_o,)),
        ("cand_ids", "<u2", (max_c,)),
        ("cand_feats", "<f4", (max_c, mcd)),
    ], align=False)
    exp_size = HDR_SIZE + n_runs * RUN_DTYPE.itemsize + n_decs * dec_dtype.itemsize
    if len(buf) != exp_size:
        raise ValueError(f"GTRJ サイズ不一致: 実 {len(buf)} B != 期待 {exp_size} B")
    run_off = HDR_SIZE
    dec_off = run_off + n_runs * RUN_DTYPE.itemsize
    run_arr = np.frombuffer(buf, dtype=RUN_DTYPE, count=n_runs, offset=run_off).copy()
    dec_arr = np.frombuffer(buf, dtype=dec_dtype, count=n_decs, offset=dec_off).copy()
    hdr = {
        "version": ver, "msd": msd, "mcd": mcd, "max_owned": max_o, "max_cands": max_c,
        "max_decs_per_run": max_d, "n_runs": n_runs, "n_decs": n_decs,
        "weights_ver": wver, "seed_start": seed0,
    }
    return hdr, run_arr, dec_arr


DEC2_DTYPE = np.dtype([
    ("state", "<f4", (MSD,)),
    ("n_owned", "<u2"),
    ("n_cands", "<u2"),
    ("action", "<i4"),
    ("bot_best", "<i4"),
    ("log_prob", "<f4"),
    ("own_off", "<u4"),
    ("cand_off", "<u4"),
], align=False)
assert DEC2_DTYPE.itemsize == 136


def gtrj_version(path):
    with open(path, "rb") as f:
        b = f.read(8)
    if len(b) < 8 or b[:4] != MAGIC:
        raise ValueError(f"GTRJ でない: {path}")
    return struct.unpack_from("<I", b, 4)[0]


def read_gtrj_v2(path):
    """GTRJ v2 (詰めた軌跡・GpuSim の UltraGpu.WriteGtrjV2) を直接 readinto で 1 パス読み込み (中間 bytes 確保・二重コピーなし)。"""
    fsize = os.path.getsize(path)
    with open(path, "rb") as f:
        hdr_b = f.read(HDR_SIZE)
        magic, ver, msd, mcd, max_o, max_c, _md, n_runs, n_decs, wver, seed0, rest = struct.unpack_from(HDR_FMT, hdr_b, 0)
        if magic != MAGIC or ver != 2:
            raise ValueError(f"GTRJ v2 でない: magic={magic!r} ver={ver}")
        if (msd, mcd) != (MSD, MCD) or max_c not in (24, 32) or max_o not in (64, 128):
            raise ValueError(f"GTRJ 次元不一致: {(msd, mcd, max_o, max_c)}")
        tot_own, tot_cand = struct.unpack_from("<II", rest, 0)
        expect = HDR_SIZE + n_runs * RUN_DTYPE.itemsize + n_decs * DEC2_DTYPE.itemsize + tot_own * 2 + tot_cand * 2 + tot_cand * MCD * 4
        if expect != fsize:
            raise ValueError(f"GTRJ v2 サイズ不一致: 期待 {expect} B / 実 {fsize} B")
        run_arr = np.empty(n_runs, dtype=RUN_DTYPE)
        dec = np.empty(n_decs, dtype=DEC2_DTYPE)
        own = np.empty(tot_own, dtype="<u2")
        cid = np.empty(tot_cand, dtype="<u2")
        cf = np.empty((tot_cand, MCD), dtype="<f4")
        for arr in (run_arr, dec, own, cid, cf):
            if arr.nbytes > 0:
                mv = memoryview(arr).cast("B")
                pos = 0
                while pos < len(mv):
                    got = f.readinto(mv[pos:])
                    if not got:
                        raise EOFError(f"GTRJ v2 途中切れ: {path}")
                    pos += got
    hdr = {"version": 2, "n_runs": n_runs, "n_decs": n_decs, "weights_ver": wver, "seed_start": seed0, "tot_own": tot_own, "tot_cand": tot_cand}
    return hdr, run_arr, dec, own, cid, cf


DROP_STOPPED = False   # True: 止まったラン (flags ≠ 0) のシードの組ごと外す (train_gpu の --drop-stopped)。 外したシードは DROPPED に溜まる
DROPPED = []


def _runs_select(run_arr, cur_ver, max_stale, reward_fn, path):
    runs = c3s = c5s = stale = empty = 0
    keep = []; all_rewards = []
    bad = set()
    if DROP_STOPPED:
        for r in run_arr:
            if int(r["flags"]) != 0:
                bad.add(int(r["seed"])); DROPPED.append((int(r["seed"]), int(r["flags"]), path))
    for ri, r in enumerate(run_arr):
        if int(r["seed"]) in bad:
            continue
        bver = int(r["weights_ver"])
        if cur_ver - bver > max_stale:
            stale += 1
            continue
        runs += 1
        c3, c5, won = bool(r["c3"]), bool(r["c5"]), bool(r["won"])
        c3s += int(c3); c5s += int(c5)
        if int(r["flags"]) != 0:
            raise ValueError(f"GTRJ の上限で切れたラン: seed={int(r['seed'])} flags={int(r['flags'])} ({path})")
        rw = reward_fn(int(r["depth"]), c3, c5, won, "win")
        all_rewards.append((int(r["seed"]), rw))
        if int(r["dec_count"]) == 0:
            empty += 1
            continue
        keep.append((ri, rw, bver == cur_ver))
    return keep, all_rewards, (runs, c3s, c5s, stale, empty)


def arrays_from_gtrj_v2(path, cur_ver, max_stale, reward_fn):
    """GTRJ v2 を配列のまま (所持・候補は詰めたまま) 読む。 網に渡す時の詰め直しは pad_flat (小分けごと) でする。
    返す物は arrays_from_gtrj と同じ鍵に加えて flat=True・n_owned・n_cands・own_off・cand_off・own_flat・cand_flat・feat_flat。 owned / cand / cand_f / *_mk は持たない。"""
    hdr, run_arr, dec, own, cid, cf = read_gtrj_v2(path)
    keep, all_rewards, (runs, c3s, c5s, stale, empty) = _runs_select(run_arr, cur_ver, max_stale, reward_fn, path)
    ri_a = np.array([k[0] for k in keep], np.int64)
    off = run_arr["dec_offset"][ri_a].astype(np.int64); cnt = run_arr["dec_count"][ri_a].astype(np.int64)
    R = len(keep); N = int(cnt.sum())
    run_of = np.repeat(np.arange(R, dtype=np.int64), cnt)
    start = np.repeat(np.cumsum(cnt) - cnt, cnt)
    t_in = np.arange(N, dtype=np.int64) - start
    d = dec[np.repeat(off, cnt) + t_in]
    out = {
        "flat": True,
        "st": np.ascontiguousarray(d["state"], np.float32),
        "n_owned": d["n_owned"].astype(np.int64), "n_cands": d["n_cands"].astype(np.int64),
        "own_off": d["own_off"].astype(np.int64), "cand_off": d["cand_off"].astype(np.int64),
        "own_flat": own, "cand_flat": cid, "feat_flat": cf,
        "action": d["action"].astype(np.int64), "log_prob": d["log_prob"].astype(np.float32), "bot_best": d["bot_best"].astype(np.int64),
        "same": np.repeat(np.array([k[2] for k in keep], bool), cnt),
        "run_of": run_of, "t_in": t_in, "L_of": np.repeat(cnt, cnt),
        "run_seed": run_arr["seed"][ri_a].astype(np.int64), "run_reward": np.array([k[1] for k in keep], np.float32),
        "all_rewards": all_rewards,
    }
    agree = int((out["action"] == out["bot_best"]).sum())
    stats = {"runs": runs, "c3s": c3s, "c5s": c5s, "agree": agree, "tot": N, "stale": stale, "empty": empty, "over": 0, "hdr": hdr}
    return out, stats


def pad_flat(A, sel, mo=None, mc=None):
    """詰めた所持・候補を、 判断 sel の分だけ幅 (mo・mc) に詰め直す (numpy・空きは 0)。 幅を省けば sel の中の最大 (pad_owned / pad_cands と同じ)。"""
    no = A["n_owned"][sel]; nc = A["n_cands"][sel]
    mo = mo or max(1, int(no.max()) if len(sel) else 1); mc = mc or (int(nc.max()) if len(sel) else 1)
    ao = np.arange(mo)[None, :]; ac = np.arange(mc)[None, :]
    omk = ao < no[:, None]; cmk = ac < nc[:, None]
    oi = np.where(omk, A["own_off"][sel][:, None] + ao, 0); ci = np.where(cmk, A["cand_off"][sel][:, None] + ac, 0)
    own = np.where(omk, A["own_flat"][oi] if len(A["own_flat"]) else 0, 0).astype(np.int64)
    cid = np.where(cmk, A["cand_flat"][ci] if len(A["cand_flat"]) else 0, 0).astype(np.int64)
    cf = np.where(cmk[:, :, None], A["feat_flat"][ci] if len(A["feat_flat"]) else 0, 0).astype(np.float32)
    return own, omk, cid, cf, cmk


def arrays_from_gtrj(path, cur_ver, max_stale, reward_fn):
    """版を見て v1 / v2 の読み込みに振り分ける (v2 は flat=True の形で返る)。"""
    if gtrj_version(path) == 2:
        return arrays_from_gtrj_v2(path, cur_ver, max_stale, reward_fn)
    return arrays_from_gtrj_v1(path, cur_ver, max_stale, reward_fn)


def arrays_from_gtrj_v1(path, cur_ver, max_stale, reward_fn):
    """episodes_from_gtrj のまとめ処理版 (判断ごとの Python の輪をやめる)。 学習の材料を配列で返す。
    並びは episodes_from_gtrj と同じ (ラン順・その中の判断順・判断 0 のランは入らない)。
    返す物 (判断の数 N・ランの数 R):
      st (N,MSD) f32・owned (N,Mo) i64・owned_mk (N,Mo) bool・cand (N,Mc) i64・cand_f (N,Mc,MCD) f32・cand_mk (N,Mc) bool
      action (N,) i64・log_prob (N,) f32・same (N,) bool・run_of (N,) i64 (下のランの添字)・t_in (N,) i64・L_of (N,) i64
      run_seed (R,) i64・run_reward (R,) f32 (判断のあるランだけ)・all_rewards [(シード, 報酬)] (判断 0 のランも)
    Mo = max(1, n_owned の最大)・Mc = n_cands の最大 (train_macro.pad_owned / pad_cands と同じ幅と 0 の埋め方)。"""
    hdr, run_arr, dec_arr = read_gtrj(path)
    keep, all_rewards, (runs, c3s, c5s, stale, empty) = _runs_select(run_arr, cur_ver, max_stale, reward_fn, path)
    ri_a = np.array([k[0] for k in keep], np.int64)
    off = run_arr["dec_offset"][ri_a].astype(np.int64); cnt = run_arr["dec_count"][ri_a].astype(np.int64)
    R = len(keep); N = int(cnt.sum())
    run_of = np.repeat(np.arange(R, dtype=np.int64), cnt)
    start = np.repeat(np.cumsum(cnt) - cnt, cnt)
    t_in = np.arange(N, dtype=np.int64) - start
    idx = np.repeat(off, cnt) + t_in
    d = dec_arr[idx]
    no = d["n_owned"].astype(np.int64); nc = d["n_cands"].astype(np.int64)
    mo = max(1, int(no.max()) if N else 1); mc = int(nc.max()) if N else 1
    out = {
        "st": np.ascontiguousarray(d["state"], np.float32),
        "owned": d["owned_ids"][:, :mo].astype(np.int64), "owned_mk": np.arange(mo)[None, :] < no[:, None],
        "cand": d["cand_ids"][:, :mc].astype(np.int64), "cand_f": np.ascontiguousarray(d["cand_feats"][:, :mc, :], np.float32),
        "cand_mk": np.arange(mc)[None, :] < nc[:, None],
        "action": d["action"].astype(np.int64), "log_prob": d["log_prob"].astype(np.float32),
        "bot_best": d["bot_best"].astype(np.int64),
        "same": np.repeat(np.array([k[2] for k in keep], bool), cnt),
        "run_of": run_of, "t_in": t_in, "L_of": np.repeat(cnt, cnt),
        "run_seed": run_arr["seed"][ri_a].astype(np.int64), "run_reward": np.array([k[1] for k in keep], np.float32),
        "all_rewards": all_rewards,
    }
    agree = int((out["action"] == out["bot_best"]).sum())
    stats = {"runs": runs, "c3s": c3s, "c5s": c5s, "agree": agree, "tot": N, "stale": stale, "empty": empty, "over": 0, "hdr": hdr}
    return out, stats


def subset_arrays(A, seed_ok):
    """シードで選んだランだけの材料にする (同じシードの組は崩さない)。 seed_ok: シード → bool の関数。 詰めた所持・候補の置き場はそのまま (場所はそのまま使える)。"""
    rk = np.array([bool(seed_ok(int(s))) for s in A["run_seed"]], bool)
    newid = np.cumsum(rk) - 1
    dk = rk[A["run_of"]]
    out = dict(A)
    for k, v in A.items():
        if isinstance(v, np.ndarray) and k not in ("own_flat", "cand_flat", "feat_flat", "run_seed", "run_reward") and len(v) == len(A["run_of"]):
            out[k] = v[dk]
    out["run_of"] = newid[A["run_of"][dk]]
    out["run_seed"] = A["run_seed"][rk]; out["run_reward"] = A["run_reward"][rk]
    out["all_rewards"] = [x for x in A["all_rewards"] if seed_ok(x[0])]
    return out


def concat_arrays(parts):
    """arrays_from_gtrj の結果を何本か (1 回の更新の何バッチか) つなぐ。 幅 (Mo・Mc) は大きい方に 0 で広げる。"""
    if len(parts) == 1:
        return parts[0]
    if parts[0].get("flat"):
        out = {"flat": True}
        roff = oo = co = 0
        cat = {k: [] for k in ("run_of", "own_off", "cand_off")}
        for p in parts:
            cat["run_of"].append(p["run_of"] + roff); roff += len(p["run_seed"])
            cat["own_off"].append(p["own_off"] + oo); oo += len(p["own_flat"])
            cat["cand_off"].append(p["cand_off"] + co); co += len(p["cand_flat"])
        for k, v in cat.items():
            out[k] = np.concatenate(v)
        for k in ("own_flat", "cand_flat", "feat_flat", "st", "n_owned", "n_cands", "action", "log_prob", "bot_best", "same", "t_in", "L_of", "run_seed", "run_reward"):
            out[k] = np.concatenate([p[k] for p in parts])
        out["all_rewards"] = [x for p in parts for x in p["all_rewards"]]
        return out
    mo = max(p["owned"].shape[1] for p in parts); mc = max(p["cand"].shape[1] for p in parts)
    def wide(a, m, axis=1):
        if a.shape[axis] == m:
            return a
        pad = [(0, 0)] * a.ndim; pad[axis] = (0, m - a.shape[axis])
        return np.pad(a, pad)
    out = {}
    roff = 0; run_of = []
    for p in parts:
        run_of.append(p["run_of"] + roff); roff += len(p["run_seed"])
    out["run_of"] = np.concatenate(run_of)
    for k in ("owned", "owned_mk"):
        out[k] = np.concatenate([wide(p[k], mo) for p in parts])
    for k in ("cand", "cand_f", "cand_mk"):
        out[k] = np.concatenate([wide(p[k], mc) for p in parts])
    for k in ("st", "action", "log_prob", "bot_best", "same", "t_in", "L_of", "run_seed", "run_reward"):
        out[k] = np.concatenate([p[k] for p in parts])
    out["all_rewards"] = [x for p in parts for x in p["all_rewards"]]
    return out


def episodes_from_gtrj(path, cur_ver, max_stale, reward_fn):
    """GTRJ v1 から train_fast.update と 1 対 1 互換の (done_eps, stats) を復元する。"""
    hdr, run_arr, dec_arr = read_gtrj(path)
    done_eps = []
    seeds = []      # done_eps と同じ並びのシード (同じシードの K 本の基準に使う)
    run_c5 = []     # 全部のラン (空の判断のランも) の (シード, ヴェスカ)
    runs = c3s = c5s = agree = tot = stale = empty = over = 0
    for r in run_arr:
        bver = int(r["weights_ver"])
        if cur_ver - bver > max_stale:
            stale += 1
            continue
        runs += 1
        c3 = bool(r["c3"])
        c5 = bool(r["c5"])
        won = bool(r["won"])
        c3s += int(c3)
        c5s += int(c5)
        if int(r["flags"]) != 0:
            # 切れたランを捨てると長いラン (= ヴェスカに届くラン) だけが抜けて偏る。入れたままでも中身が CPU と違う。だから止めて入れ物を広げる
            raise ValueError(f"GTRJ の上限で切れたラン: seed={int(r['seed'])} flags={int(r['flags'])} ({path})")
        off = int(r["dec_offset"])
        nd = int(r["dec_count"])
        run_c5.append((int(r["seed"]), reward_fn(int(r["depth"]), c3, c5, won, "win")))
        if nd == 0:
            empty += 1
            continue
        tag = "same" if bver == cur_ver else "old"
        ep = []
        for k in range(nd):
            d = dec_arr[off + k]
            no = int(d["n_owned"])
            nc = int(d["n_cands"])
            s = d["state"].copy()
            owned = d["owned_ids"][:no].astype(np.int64).tolist() if no > 0 else []
            ci = d["cand_ids"][:nc].astype(np.int64).copy()
            cf = d["cand_feats"][:nc, :].astype(np.float32).copy()
            ai = int(d["action"])
            lp = float(d["log_prob"])
            bb = int(d["bot_best"])
            ep.append((s, owned, ci, cf, ai, lp, 0.0, tag))
            agree += int(ai == bb)
            tot += 1
        done_eps.append((ep, reward_fn(int(r["depth"]), c3, c5, won, "win")))
        seeds.append(int(r["seed"]))
    stats = {
        "runs": runs, "c3s": c3s, "c5s": c5s, "agree": agree, "tot": tot,
        "stale": stale, "empty": empty, "over": over, "hdr": hdr,
        "seeds": seeds, "run_rewards": run_c5,
    }
    return done_eps, stats
