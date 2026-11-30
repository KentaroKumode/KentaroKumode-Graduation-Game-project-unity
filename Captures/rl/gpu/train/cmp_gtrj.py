"""GPU の GTRJ と本物 (CPU) の GTRJ を、共通のシードのランで判断ごとにビットで比べる (まとめ 9)。

使い方: python cmp_gtrj.py <gpu.gtrj> <cpu1.gtrj> [<cpu2.gtrj> ...] [--skip seed,seed,...]
  --skip: GPU 側で止まったランなど、比べないシード。
出力: ランの数・判断の数・最初に違った (シード・何番目・口・欄)・欄ごとの違う判断の数。
"""
import sys
import numpy as np
sys.path.insert(0, __file__.rsplit("\\", 1)[0].rsplit("/", 1)[0])
import gtrj

PORT = {0: "提示", 1: "店", 2: "イベント", 3: "端子"}


def port_of(d):
    f0 = float(d["cand_feats"][0, 0])
    if f0 in (0.0, 0.75):
        return 0
    if f0 > 0:
        return 1
    return 2 if f0 == -0.5 else 3


def load(paths):
    runs = {}
    for p in paths:
        h, r, d = gtrj.read_gtrj(p)
        for x in r:
            o, c = int(x["dec_offset"]), int(x["dec_count"])
            runs[int(x["seed"])] = (x, d[o:o + c])
    return runs


def main(a):
    skip = set()
    if "--skip" in a:
        i = a.index("--skip"); skip = {int(v) for v in a[i + 1].split(",") if v}; a = a[:i] + a[i + 2:]
    g = load([a[0]]); c = load(a[1:])
    common = sorted(set(g) & set(c) - skip)
    fields = ["state", "n_owned", "n_cands", "owned_ids", "cand_ids", "cand_feats", "action", "bot_best", "log_prob"]
    bad = {f: 0 for f in fields}
    run_bad = 0; decs = 0; first = []; cnt_bad = 0; endbad = {"depth": 0, "c3": 0, "c5": 0, "won": 0}
    lp_maxdiff = 0.0
    for s in common:
        (rg, dg), (rc, dc) = g[s], c[s]
        for k in endbad:
            if rg[k] != rc[k]:
                endbad[k] += 1
        n = min(len(dg), len(dc)); decs += n
        rb = len(dg) != len(dc)
        if rb:
            cnt_bad += 1
        for j in range(n):
            a1, b1 = dg[j], dc[j]
            for f in fields:
                x, y = a1[f], b1[f]
                same = np.atleast_1d(np.asarray(x)).tobytes() == np.atleast_1d(np.asarray(y)).tobytes()
                if not same:
                    bad[f] += 1; rb = True
                    if f == "log_prob":
                        lp_maxdiff = max(lp_maxdiff, abs(float(x) - float(y)))
                    if len(first) < 12:
                        extra = ""
                        if f in ("cand_feats", "state"):
                            dif = np.argwhere(np.asarray(x) != np.asarray(y))
                            extra = " 位置 " + ",".join(str(tuple(int(t) for t in q)) for q in dif[:4]) + " GPU " + ",".join(f"{float(np.asarray(x)[tuple(q)]):.9g}" for q in dif[:4]) + " CPU " + ",".join(f"{float(np.asarray(y)[tuple(q)]):.9g}" for q in dif[:4])
                        elif f in ("action", "bot_best", "n_cands", "n_owned", "log_prob"):
                            extra = f" GPU {x} CPU {y}"
                        first.append(f"  シード {s} 判断 {j} 口 {PORT[port_of(b1)]} 欄 {f}{extra}")
        if rb:
            run_bad += 1
    gfl = sum(1 for s in common if g[s][0]["flags"] != 0); cfl = sum(1 for s in common if c[s][0]["flags"] != 0)
    print(f"[cmp-gtrj] 共通のラン {len(common)} (GPU {len(g)}・CPU {len(c)}・除いた {len(skip)})・比べた判断 {decs}・違うラン {run_bad}・判断の数が違うラン {cnt_bad}")
    print("  欄ごとの違う判断: " + " ".join(f"{f}={bad[f]}" for f in fields) + f"・log_prob の差の最大 {lp_maxdiff:.3g}")
    print("  ランの終わりの違い: " + " ".join(f"{k}={v}" for k, v in endbad.items()) + f"・flags≠0: GPU {gfl} CPU {cfl}")
    if first:
        print("  最初の違い:"); print("\n".join(first))
    return 0 if run_bad == 0 else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
