#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""難易度 0 専用・保護領域非干渉 Google Colab 再学習バンドル梱包スクリプト。

保護対象 `Captures/rl/gpu/sim_turbo/bin/Release/net8.0/GpuSim.exe` および全保護領域へ一切触れず、
隔離中間出力先 (`obj_colab_d0` / `bin_colab_d0`) を使って `GpuSim.csproj` を
`linux-x64 --self-contained true` で publish し、以下一式を `gpusim_d0_colab.tar.gz` へ梱包する:
  - `gpusim/` (`GpuSim` Linux ELF + 最新 `Assets` 由来の `Data/items.json` / `Resources/*`)
  - `data/` (`items.json`, `enemies.json`, `meta_board_panels.json`, `Events/*.txt`, `AutoRunLogs/learning/...`)
  - `weights/` (`rl_macro_ultra_max.bytes`, `rl_macro_ultra_base.bytes`, `prev_4head.bytes`)
  - `train/` (`train_synapse_turbo.py`, `pbt_mps_turbo.py`, `gtrj_turbo.py`, `eval_pair_fast.py`, `analyze_synapse.py` + シム)
  - `env_common.sh`, `run_synapse_pbt_mps.sh`, `manifest_d0.json`

依存: Python 3.12 標準ライブラリ + numpy のみ。
"""
from __future__ import annotations

import argparse
import datetime
import hashlib
import json
import os
import shutil
import struct
import subprocess
import sys
import tarfile
from typing import Any

import numpy as np

EXPECTED_4HEAD_BYTES = 1_592_456
UMAC_FLOATS = 68097
UATT_FLOATS = 193793
UMAC_BYTES = 24 + UMAC_FLOATS * 4
UWIR_BYTES = 32 + UMAC_FLOATS * 4
UNAV_BYTES = 32 + UMAC_FLOATS * 4
UATT_BYTES = 32 + UATT_FLOATS * 4

PROTECTED_REL_DIRS = (
    os.path.join("Captures", "rl", "gpu", "sim_neon"),
    os.path.join("Captures", "rl", "gpu", "sim"),
    os.path.join("Captures", "rl", "gpu", "sim_turbo", "bin", "Release", "net8.0"),
    os.path.join("Captures", "rl", "gpu", "sim_turbo", "src"),
    os.path.join("docs", "thesis"),
    os.path.join("Captures", "gui_slop"),
    "Assets",
)

REQUIRED_TRAINERS = (
    "train_synapse_turbo.py",
    "pbt_mps_turbo.py",
    "gtrj_turbo.py",
    "eval_pair_fast.py",
    "analyze_synapse.py",
)

ESSENTIAL_LEARNING_FILES = (
    "encounter_danger.json",
    "item_stats.json",
    "itt_clear.json",
    "itt_clear.super.json",
    "itt_effects.json",
    "itt_timing.json",
    "itt_timing.super.json",
    "regression_fit.txt",
    "score_assignment.json",
    "synergy_pairs.json",
)

ENV_COMMON_SH = """#!/usr/bin/env bash
# Difficulty 0 Synapse Turbo Common Environment (Google Colab + /dev/shm RAM Disk)
set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

if [ -z "${DRV:-}" ]; then
  if [ -d "/content/drive/MyDrive" ]; then
    DRV="/content/drive/MyDrive/gpusim_d0"
  else
    DRV="$ROOT/out_d0"
  fi
fi

TAG="${TAG:-retrain_d0_v1}"
OUTD="$DRV/train/$TAG"
if [ -z "${LOCAL_WORK:-}" ]; then
  SHM_MB=$(df -Pm /dev/shm 2>/dev/null | awk 'NR==2{print $4}')
  if [ "${SHM_MB:-0}" -ge 6000 ]; then
    LOCAL_WORK="/dev/shm/gpusim_d0_$TAG"
  else
    LOCAL_WORK="/tmp/gpusim_d0_$TAG"
  fi
fi
mkdir -p "$OUTD" "$DRV/cuda_cache" "$DRV/ptx_cache" "$LOCAL_WORK" "$LOCAL_WORK/work" "$LOCAL_WORK/map_cache" "$ROOT/work"

MEM_GB=$(awk '/MemAvailable:/{printf "%d", $2/1048576}' /proc/meminfo 2>/dev/null)
MEM_GB=${MEM_GB:-32}
MAX_BY_MEM=$(( MEM_GB / 2 ))
[ "$MAX_BY_MEM" -lt 1 ] && MAX_BY_MEM=1
NPROC_ALL=$(nproc)
if [ "$NPROC_ALL" -ge 16 ]; then
  CPU_WORK=16
else
  CPU_WORK=$(( NPROC_ALL > 2 ? NPROC_ALL - 1 : 1 ))
fi
MP=$CPU_WORK
[ "$MP" -gt "$MAX_BY_MEM" ] && MP=$MAX_BY_MEM
[ "$MP" -gt 16 ] && MP=16
export GPUSIM_MAP_PROCS="${GPUSIM_MAP_PROCS:-$MP}"

export GPUSIM_DATA="$ROOT/data"
export GPUSIM_WORK="$LOCAL_WORK/work"
export GPUSIM_MAP_CACHE_DIR="${GPUSIM_MAP_CACHE_DIR:-$LOCAL_WORK/map_cache}"
export GPUSIM_PTX_CACHE="${GPUSIM_PTX_CACHE:-$DRV/ptx_cache}"
export GPUSIM_TRJ_KB="${GPUSIM_TRJ_KB:-512}"
export GPUSIM_SPLIT_UWIR="${GPUSIM_SPLIT_UWIR:-0}"
export GPUSIM_SPLIT_WORLD="${GPUSIM_SPLIT_WORLD:-0}"
export GPUSIM_STREAM_SLOTS="${GPUSIM_STREAM_SLOTS:-0}"
export ASYNC_ROLLOUT="${ASYNC_ROLLOUT:-0}"
export CUDA_CACHE_MAXSIZE=4294967296
export CUDA_CACHE_PATH="$DRV/cuda_cache"
export PYTHONUNBUFFERED=1
export VAL_SEED0="${VAL_SEED0:-146000000}"
__FORCE_UMAC_SCALE_BLOCK__

if [ -z "${PYBIN:-}" ]; then
  if command -v python >/dev/null 2>&1 && python -c "import torch, numpy" >/dev/null 2>&1; then
    PYBIN=python
  elif command -v python3 >/dev/null 2>&1 && python3 -c "import torch, numpy" >/dev/null 2>&1; then
    PYBIN=python3
  else
    echo "[ERROR] Python with torch and numpy not found"
    exit 1
  fi
fi
export PYBIN

if [ -z "${GPUSIM_CUBLAS_PATH:-}" ]; then
  CUBLAS_FOUND=$("$PYBIN" -c '
import os, importlib.util
cands = []
try:
    import torch
    cands.append(os.path.join(os.path.dirname(os.path.abspath(torch.__file__)), "lib"))
except Exception:
    pass
try:
    sp = importlib.util.find_spec("nvidia.cublas")
    if sp and sp.submodule_search_locations:
        for loc in sp.submodule_search_locations:
            cands.append(os.path.join(loc, "lib"))
except Exception:
    pass
cands.extend(["/usr/local/cuda/lib64", "/usr/lib/x86_64-linux-gnu"])
for d in cands:
    for nm in ("libcublas.so.12", "libcublas.so.11", "libcublas.so"):
        p = os.path.join(d, nm)
        if os.path.isfile(p):
            print(p)
            raise SystemExit(0)
' 2>/dev/null || true)
  if [ -n "$CUBLAS_FOUND" ]; then
    export GPUSIM_CUBLAS_PATH="$CUBLAS_FOUND"
    CUBLAS_DIR="$(dirname "$CUBLAS_FOUND")"
    case ":${LD_LIBRARY_PATH:-}:" in
      *":$CUBLAS_DIR:"*) ;;
      *) export LD_LIBRARY_PATH="$CUBLAS_DIR${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}" ;;
    esac
  fi
fi
"""

TRAIN_SYNAPSE_SHIM_PY = """# -*- coding: utf-8 -*-
from train_synapse_turbo import *  # noqa: F401,F403

if __name__ == "__main__":
    main()
"""

GTRJ_SHIM_PY = """# -*- coding: utf-8 -*-
from gtrj_turbo import *  # noqa: F401,F403
"""


def configure_stdio() -> None:
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", line_buffering=True)
        except Exception:
            pass


def sha256_file(path: str) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        while True:
            buf = f.read(1 << 20)
            if not buf:
                break
            h.update(buf)
    return h.hexdigest()


def norm_path(p: str) -> str:
    return os.path.normcase(os.path.realpath(os.path.abspath(p)))


def is_subpath(path: str, base: str) -> bool:
    p = norm_path(path)
    b = norm_path(base)
    try:
        return os.path.commonpath([p, b]) == b
    except ValueError:
        return False


def assert_not_protected(path: str, roots: list[str], sim_turbo_dir: str | None = None) -> None:
    protected: list[str] = []
    for root in roots:
        if not root:
            continue
        for rel in PROTECTED_REL_DIRS:
            protected.append(os.path.join(root, rel))
    if sim_turbo_dir:
        protected.append(os.path.join(sim_turbo_dir, "bin", "Release", "net8.0"))
        protected.append(os.path.join(sim_turbo_dir, "src"))
    for prot in protected:
        if is_subpath(path, prot):
            raise RuntimeError(f"保護領域への書き込みを拒否しました: {path} (保護対象: {prot})")


def find_repo_root() -> str:
    return os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))


def find_git_common_root(repo_root: str) -> str | None:
    try:
        r = subprocess.run(
            ["git", "rev-parse", "--git-common-dir"],
            cwd=repo_root,
            capture_output=True,
            text=True,
            timeout=10,
        )
        if r.returncode != 0:
            return None
        gd = r.stdout.strip()
        if not gd:
            return None
        if not os.path.isabs(gd):
            gd = os.path.abspath(os.path.join(repo_root, gd))
        gd = os.path.normpath(gd)
        if os.path.basename(gd).lower() == ".git":
            return os.path.dirname(gd)
    except Exception:
        pass
    return None


def get_git_commit(repo_root: str) -> str:
    try:
        r = subprocess.run(
            ["git", "rev-parse", "--short=12", "HEAD"],
            cwd=repo_root,
            capture_output=True,
            text=True,
            timeout=10,
        )
        if r.returncode == 0:
            return r.stdout.strip()
    except Exception:
        pass
    return "unknown"


def validate_4head_weights(path: str) -> dict[str, Any]:
    raw = open(path, "rb").read()
    if len(raw) != EXPECTED_4HEAD_BYTES:
        raise ValueError(
            f"4 頭モデルサイズ不一致: {path} ({len(raw):,} B != {EXPECTED_4HEAD_BYTES:,} B)"
        )
    if raw[:4] != b"UMAC":
        raise ValueError(f"先頭チャンクが UMAC ではありません: {path}")
    umac_hdr = struct.unpack_from("<4s5i", raw, 0)
    if umac_hdr != (b"UMAC", 512, 32, 28, 20, 128):
        raise ValueError(f"UMAC 次元不正: {umac_hdr}")
    umac_w = np.frombuffer(raw, dtype="<f4", count=UMAC_FLOATS, offset=24)

    off = UMAC_BYTES
    uwir_w = unav_w = uatt_w = None
    wire_scope = nav_scope = uatt_flags = None
    while off + 32 <= len(raw):
        tag = raw[off : off + 4]
        if tag == b"UWIR" and off + UWIR_BYTES <= len(raw):
            mg, fv, sc, voc, emb, msd, mcd, h = struct.unpack_from("<4s7i", raw, off)
            if (mg, fv, voc, emb, msd, mcd, h) != (b"UWIR", 1, 512, 32, 28, 20, 128):
                raise ValueError(f"UWIR ヘッダ不正: {path}")
            wire_scope = int(sc)
            uwir_w = np.frombuffer(raw, dtype="<f4", count=UMAC_FLOATS, offset=off + 32)
            off += UWIR_BYTES
        elif tag == b"UNAV" and off + UNAV_BYTES <= len(raw):
            mg, fv, sc, voc, emb, msd, mcd, h = struct.unpack_from("<4s7i", raw, off)
            if (mg, fv, voc, emb, msd, mcd, h) != (b"UNAV", 1, 512, 32, 28, 20, 128):
                raise ValueError(f"UNAV ヘッダ不正: {path}")
            nav_scope = int(sc)
            unav_w = np.frombuffer(raw, dtype="<f4", count=UMAC_FLOATS, offset=off + 32)
            off += UNAV_BYTES
        elif tag == b"UATT" and off + UATT_BYTES <= len(raw):
            mg, fv, fl, voc, dm, nh, he, hc = struct.unpack_from("<4s7i", raw, off)
            if (mg, fv, voc, dm, nh, he, hc) != (b"UATT", 1, 512, 64, 8, 192, 128):
                raise ValueError(f"UATT ヘッダ不正: {path}")
            uatt_flags = int(fl)
            uatt_w = np.frombuffer(raw, dtype="<f4", count=UATT_FLOATS, offset=off + 32)
            off += UATT_BYTES
        else:
            raise ValueError(f"未知チャンク {tag!r} at offset {off} in {path}")

    if off != len(raw) or uwir_w is None or unav_w is None or uatt_w is None:
        raise ValueError(f"4 頭チャンク欠損: {path}")

    for nm, arr in (("UMAC", umac_w), ("UWIR", uwir_w), ("UNAV", unav_w), ("UATT", uatt_w)):
        if not bool(np.all(np.isfinite(arr))):
            raise ValueError(f"{nm} に NaN/Inf が含まれています: {path}")

    return {
        "path": os.path.abspath(path),
        "bytes": len(raw),
        "sha256": hashlib.sha256(raw).hexdigest(),
        "uatt_flags": uatt_flags,
        "wire_scope": wire_scope,
        "wire_scope_low": int(wire_scope) & 0xFF,
        "nav_scope": nav_scope,
    }


def write_lf(path: str, text: str) -> None:
    os.makedirs(os.path.dirname(os.path.abspath(path)), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(text.replace("\r\n", "\n").replace("\r", "\n"))


def is_d0_expanded_weights(w_info: dict[str, Any]) -> bool:
    return (
        int(w_info.get("uatt_flags", -1)) == 31
        and int(w_info.get("wire_scope_low", -1)) == 14
        and int(w_info.get("nav_scope", -1)) == 1
    )


def render_env_common_sh(w_info: dict[str, Any]) -> str:
    if is_d0_expanded_weights(w_info):
        block = (
            "# Bundled weights already expanded (flags=31, wire_scope_low=14, nav_scope=1): "
            "prevent UMAC double-scaling when launching run_synapse_pbt_mps.sh\n"
            'export FORCE_UMAC_SCALE="${FORCE_UMAC_SCALE:-0}"'
        )
    else:
        block = "# Bundled weights pre-expansion: keep run_synapse_pbt_mps.sh FORCE_UMAC_SCALE default (auto)"
    return ENV_COMMON_SH.replace("__FORCE_UMAC_SCALE_BLOCK__", block)


def split_file(src_path: str, dst_dir: str, part_mb: int = 24) -> list[tuple[str, int]]:
    if os.path.exists(dst_dir):
        shutil.rmtree(dst_dir)
    os.makedirs(dst_dir, exist_ok=True)
    chunk_sz = part_mb * 1024 * 1024
    base = os.path.basename(src_path)
    parts: list[tuple[str, int]] = []
    with open(src_path, "rb") as f:
        idx = 0
        while True:
            buf = f.read(chunk_sz)
            if not buf:
                break
            p = os.path.join(dst_dir, f"{base}.part{idx}")
            with open(p, "wb") as pf:
                pf.write(buf)
            parts.append((p, len(buf)))
            idx += 1
    return parts


def resolve_sim_turbo_dir(repo_root: str, common_root: str | None, override: str) -> str:
    cands = []
    if override:
        cands.append(override)
    cands.append(os.path.join(repo_root, "Captures", "rl", "gpu", "sim_turbo"))
    if common_root:
        cands.append(os.path.join(common_root, "Captures", "rl", "gpu", "sim_turbo"))
    for c in cands:
        if c and os.path.isfile(os.path.join(c, "GpuSim.csproj")):
            return os.path.abspath(c)
    raise FileNotFoundError(
        "sim_turbo/GpuSim.csproj が見つかりません (--sim-turbo-dir で明示指定してください)。探索候補: "
        + ", ".join(cands)
    )


def resolve_learning_dir(repo_root: str, common_root: str | None, override: str) -> str | None:
    cands = []
    if override:
        cands.append(override)
    cands.append(os.path.join(repo_root, "AutoRunLogs", "learning", "buffOn_debuffOff"))
    if common_root:
        cands.append(os.path.join(common_root, "AutoRunLogs", "learning", "buffOn_debuffOff"))
        cands.append(
            os.path.join(
                common_root, "Captures", "rl", "gpu", "sim_full", "work", "data",
                "AutoRunLogs", "learning", "buffOn_debuffOff",
            )
        )
    for c in cands:
        if c and os.path.isdir(c) and os.path.isfile(os.path.join(c, "itt_clear.json")):
            return os.path.abspath(c)
    return None


def parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    ap = argparse.ArgumentParser(
        description="難易度 0 専用・保護領域非干渉 Colab 再学習バンドル梱包 (gpusim_d0_colab.tar.gz)"
    )
    ap.add_argument("--out-dir", default="", help="出力先ディレクトリ (既定: <sim_turbo>/work/colab_d0)")
    ap.add_argument("--weights", default="", help="初期/再開 4 頭重み (既定: Assets/Resources/rl_macro_ultra_max.bytes)")
    ap.add_argument("--base-weights", default="", help="比較基準重み (省略時は --weights と同一)")
    ap.add_argument("--sim-turbo-dir", default="", help="sim_turbo ディレクトリ (省略時自動検出)")
    ap.add_argument("--learning-dir", default="", help="band_0 学習データディレクトリ (省略時自動検出)")
    ap.add_argument("--split", action="store_true", help="アーカイブを指定 MiB ごとに分割する")
    ap.add_argument("--split-mb", type=int, default=24, help="分割サイズ MiB (既定 24)")
    ap.add_argument("--keep-obj", action="store_true", help="隔離中間ビルド先 obj_colab_d0 / bin_colab_d0 を残す")
    ap.add_argument("--dry-run", action="store_true", help="書き出し・ビルドを行わず鮮度検査・保護領域ガード・梱包計画のみ検証")
    return ap.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    configure_stdio()
    args = parse_args(argv)

    repo_root = find_repo_root()
    common_root = find_git_common_root(repo_root)
    protected_roots = [r for r in (repo_root, common_root) if r]
    sim_turbo_dir = resolve_sim_turbo_dir(repo_root, common_root, args.sim_turbo_dir)
    learning_dir = resolve_learning_dir(repo_root, common_root, args.learning_dir)

    out_dir = os.path.abspath(args.out_dir) if args.out_dir else os.path.join(sim_turbo_dir, "work", "colab_d0")
    obj_dir = os.path.join(out_dir, "obj_colab_d0")
    bin_dir = os.path.join(out_dir, "bin_colab_d0")
    pkg_dir = os.path.join(out_dir, "pkg_d0")
    tar_path = os.path.join(out_dir, "gpusim_d0_colab.tar.gz")
    split_dir = os.path.join(out_dir, "split")

    # 保護領域ガード検証 (書き込み予定の全パス)
    for target in (out_dir, obj_dir, bin_dir, pkg_dir, tar_path, split_dir):
        assert_not_protected(target, protected_roots, sim_turbo_dir=sim_turbo_dir)

    # 必須ソースファイル確認 (Assets 正本は必ず現チェックアウト repo_root から取得)
    items_src = os.path.join(repo_root, "Assets", "Data", "InventorySystem", "items.json")
    enemies_src = os.path.join(repo_root, "Assets", "Resources", "enemies.json")
    meta_src = os.path.join(repo_root, "Assets", "Resources", "meta_board_panels.json")
    events_dir = os.path.join(repo_root, "Assets", "Resources", "Events")
    weights_src = os.path.abspath(args.weights) if args.weights else os.path.join(
        repo_root, "Assets", "Resources", "rl_macro_ultra_max.bytes"
    )
    base_weights_src = os.path.abspath(args.base_weights) if args.base_weights else weights_src

    train_turbo_dir = os.path.join(sim_turbo_dir, "work", "train_turbo")
    pbt_sh_src = os.path.join(sim_turbo_dir, "work", "colab_turbo", "run_synapse_pbt_mps.sh")
    csproj_path = os.path.join(sim_turbo_dir, "GpuSim.csproj")

    required_files = [items_src, enemies_src, meta_src, weights_src, base_weights_src, pbt_sh_src, csproj_path]
    for fn in REQUIRED_TRAINERS:
        required_files.append(os.path.join(train_turbo_dir, fn))
    missing = [p for p in required_files if not os.path.isfile(p)]
    if missing:
        raise FileNotFoundError("必須ファイルが見つかりません:\n  " + "\n  ".join(missing))

    event_txts = sorted(
        os.path.join(events_dir, fn)
        for fn in os.listdir(events_dir)
        if fn.endswith(".txt") and os.path.isfile(os.path.join(events_dir, fn))
    )
    if not event_txts:
        raise FileNotFoundError(f"Events/*.txt が見つかりません: {events_dir}")

    # 4 頭重み検証
    w_info = validate_4head_weights(weights_src)
    bw_info = validate_4head_weights(base_weights_src)
    if w_info["uatt_flags"] != 31 or w_info["wire_scope_low"] != 14 or w_info["nav_scope"] != 1:
        print(
            f"[WARN] 難易度 0 標準ヘッダ (flags=31, ws_low=14, ns=1) と異なる重みです: "
            f"flags={w_info['uatt_flags']}, ws={w_info['wire_scope']} (low={w_info['wire_scope_low']}), ns={w_info['nav_scope']}"
        )

    # items.json / enemies.json 鮮度チェック (sim_turbo 既存 Windows bin との比較・読み取り専用)
    items_sha = sha256_file(items_src)
    enemies_sha = sha256_file(enemies_src)
    meta_sha = sha256_file(meta_src)
    win_bin_items = os.path.join(sim_turbo_dir, "bin", "Release", "net8.0", "Data", "items.json")
    win_bin_exe = os.path.join(sim_turbo_dir, "bin", "Release", "net8.0", "GpuSim.exe")

    print("==================================================================")
    print("[pack_colab_d0] 事前検査・鮮度チェック")
    print(f"  Repo Root        : {repo_root}")
    print(f"  sim_turbo Root   : {sim_turbo_dir}")
    print(f"  Output Dir       : {out_dir}")
    print(f"  Isolated Obj/Bin : {obj_dir} / {bin_dir}")
    print(f"  items.json SHA   : {items_sha}")
    print(f"  enemies.json SHA : {enemies_sha}")
    print(
        f"  Weights (4-head) : {os.path.basename(weights_src)} ({w_info['bytes']:,} B, "
        f"SHA={w_info['sha256'][:16]}..., flags={w_info['uatt_flags']}, ws={w_info['wire_scope']}, ns={w_info['nav_scope']})"
    )
    if os.path.isfile(win_bin_items):
        win_items_sha = sha256_file(win_bin_items)
        if win_items_sha == items_sha:
            print(f"  [FRESHNESS] OK: sim_turbo/bin/Release/net8.0/Data/items.json と Assets 正本が一致 ({items_sha[:16]})")
        else:
            print(
                f"  [FRESHNESS] NOTICE: 保護済み Windows bin の items.json ({win_items_sha[:16]}) は旧版です。"
                f" 保護済み GpuSim.exe には触れず、Colab 用 linux-x64 梱包へ最新 Assets ({items_sha[:16]}) を直接同梱します。"
            )
    else:
        print("  [FRESHNESS] sim_turbo/bin/Release/net8.0/Data/items.json なし (最新 Assets 正本を直接同梱)")
    print(f"  Learning Dir     : {learning_dir or '(未検出 — フォールバック注意)'}")
    print(f"  Events (*.txt)   : {len(event_txts)} ファイル")
    _exp_lbl = "0 (拡張済み二重縮小防止)" if is_d0_expanded_weights(w_info) else "auto (未拡張重み)"
    print(f"  env_common.sh    : VAL_SEED0=146000000, FORCE_UMAC_SCALE={_exp_lbl}")
    print("  [GUARD] 全出力・中間パスは保護領域外であることを確認済み。")

    dotnet_bin = (
        r"C:\Program Files\dotnet\dotnet.exe"
        if os.path.isfile(r"C:\Program Files\dotnet\dotnet.exe")
        else "dotnet"
    )
    gpusim_out = os.path.join(pkg_dir, "gpusim")
    publish_cmd = [
        dotnet_bin, "publish", csproj_path,
        "-c", "Release",
        "-r", "linux-x64",
        "--self-contained", "true",
        "-v", "q",
        "--nologo",
        f"-p:GameRoot={repo_root}{os.sep}",
        f"-p:BaseIntermediateOutputPath={obj_dir}{os.sep}",
        f"-p:BaseOutputPath={bin_dir}{os.sep}",
        "-o", gpusim_out,
    ]

    if args.dry_run:
        print("------------------------------------------------------------------")
        print("[DRY-RUN] 実行予定 publish コマンド:")
        print("  " + " ".join(publish_cmd))
        print("[DRY-RUN] 梱包予定メンバー:")
        print("  gpusim/GpuSim (linux-x64 ELF) + gpusim/Data/items.json + gpusim/Resources/*")
        print("  data/items.json, data/enemies.json, data/meta_board_panels.json, data/Events/*.txt, data/AutoRunLogs/learning/...")
        print("  weights/rl_macro_ultra_max.bytes, weights/rl_macro_ultra_base.bytes, weights/prev_4head.bytes")
        for fn in REQUIRED_TRAINERS:
            print(f"  train/{fn}")
        print("  train/train_synapse.py, train/gtrj.py")
        print("  env_common.sh, run_synapse_pbt_mps.sh, manifest_d0.json")
        print(f"  アーカイブ出力先: {tar_path}" + (f" (+ {args.split_mb} MiB 分割)" if args.split else ""))
        print("[DRY-RUN] OK — 書き込み・変更は一切行っていません。")
        print("==================================================================")
        return 0

    # 保護済み Windows GpuSim.exe の事前指紋を記録 (完了後に不変を検証)
    win_exe_before = (sha256_file(win_bin_exe), os.path.getmtime(win_bin_exe)) if os.path.isfile(win_bin_exe) else None

    os.makedirs(out_dir, exist_ok=True)
    if os.path.exists(pkg_dir):
        shutil.rmtree(pkg_dir)
    os.makedirs(os.path.join(pkg_dir, "data", "Events"), exist_ok=True)
    os.makedirs(os.path.join(pkg_dir, "weights"), exist_ok=True)
    os.makedirs(os.path.join(pkg_dir, "train"), exist_ok=True)
    os.makedirs(obj_dir, exist_ok=True)
    os.makedirs(bin_dir, exist_ok=True)

    try:
        print("[1/5] Linux self-contained GpuSim (linux-x64) を隔離中間先へ publish 中...")
        subprocess.run(publish_cmd, cwd=sim_turbo_dir, check=True)

        elf_path = os.path.join(gpusim_out, "GpuSim")
        if not os.path.isfile(elf_path):
            raise FileNotFoundError(f"publish 後に Linux ELF が見つかりません: {elf_path}")
        with open(elf_path, "rb") as ef:
            magic = ef.read(4)
        if magic != b"\x7fELF":
            raise RuntimeError(f"Linux ELF ヘッダ不正 ({magic!r}): {elf_path}")

        print("[2/5] 最新 Assets 正本データ・学習データ・4 頭重みをステージ中...")
        os.makedirs(os.path.join(gpusim_out, "Data"), exist_ok=True)
        os.makedirs(os.path.join(gpusim_out, "Resources", "Events"), exist_ok=True)
        shutil.copy2(items_src, os.path.join(gpusim_out, "Data", "items.json"))
        shutil.copy2(enemies_src, os.path.join(gpusim_out, "Resources", "enemies.json"))
        shutil.copy2(meta_src, os.path.join(gpusim_out, "Resources", "meta_board_panels.json"))
        shutil.copy2(items_src, os.path.join(pkg_dir, "data", "items.json"))
        shutil.copy2(enemies_src, os.path.join(pkg_dir, "data", "enemies.json"))
        shutil.copy2(meta_src, os.path.join(pkg_dir, "data", "meta_board_panels.json"))
        for ev_p in event_txts:
            fn = os.path.basename(ev_p)
            shutil.copy2(ev_p, os.path.join(gpusim_out, "Resources", "Events", fn))
            shutil.copy2(ev_p, os.path.join(pkg_dir, "data", "Events", fn))

        if learning_dir:
            dst_learn = os.path.join(pkg_dir, "data", "AutoRunLogs", "learning", "buffOn_debuffOff")
            os.makedirs(dst_learn, exist_ok=True)
            for fn in ESSENTIAL_LEARNING_FILES:
                sp = os.path.join(learning_dir, fn)
                if os.path.isfile(sp):
                    shutil.copy2(sp, os.path.join(dst_learn, fn))
            bt = os.path.join(os.path.dirname(learning_dir), "boss_tuning.json")
            if os.path.isfile(bt):
                shutil.copy2(bt, os.path.join(pkg_dir, "data", "AutoRunLogs", "learning", "boss_tuning.json"))

        shutil.copy2(weights_src, os.path.join(pkg_dir, "weights", "rl_macro_ultra_max.bytes"))
        shutil.copy2(base_weights_src, os.path.join(pkg_dir, "weights", "rl_macro_ultra_base.bytes"))
        shutil.copy2(weights_src, os.path.join(pkg_dir, "weights", "prev_4head.bytes"))

        print("[3/5] 難易度 0 トレーナー・ランチャー・マニフェストを LF 統一で配置中...")
        for fn in REQUIRED_TRAINERS:
            txt = open(os.path.join(train_turbo_dir, fn), encoding="utf-8").read()
            write_lf(os.path.join(pkg_dir, "train", fn), txt)
        write_lf(os.path.join(pkg_dir, "train", "train_synapse.py"), TRAIN_SYNAPSE_SHIM_PY)
        write_lf(os.path.join(pkg_dir, "train", "gtrj.py"), GTRJ_SHIM_PY)
        write_lf(os.path.join(pkg_dir, "env_common.sh"), render_env_common_sh(w_info))
        write_lf(os.path.join(pkg_dir, "run_synapse_pbt_mps.sh"), open(pbt_sh_src, encoding="utf-8").read())

        expanded_flag = is_d0_expanded_weights(w_info)
        manifest = {
            "kind": "dicebound_d0_colab_bundle",
            "difficulty": 0,
            "packed_utc": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
            "git_commit": get_git_commit(repo_root),
            "items_json_sha256": items_sha,
            "enemies_json_sha256": enemies_sha,
            "meta_board_panels_sha256": meta_sha,
            "weights_sha256": w_info["sha256"],
            "weights_bytes": w_info["bytes"],
            "uatt_flags": w_info["uatt_flags"],
            "wire_scope": w_info["wire_scope"],
            "wire_scope_low": w_info["wire_scope_low"],
            "nav_scope": w_info["nav_scope"],
            "already_expanded": expanded_flag,
            "env_val_seed0_default": 146000000,
            "env_force_umac_scale_default": "0" if expanded_flag else "auto",
            "base_weights_sha256": bw_info["sha256"],
            "trainers": list(REQUIRED_TRAINERS),
            "events_count": len(event_txts),
        }
        write_lf(os.path.join(pkg_dir, "manifest_d0.json"), json.dumps(manifest, ensure_ascii=False, indent=2) + "\n")

        print(f"[4/5] アーカイブ生成中: {tar_path} ...")

        def reset_perm(ti: tarfile.TarInfo) -> tarfile.TarInfo:
            ti.uid = 0
            ti.gid = 0
            ti.uname = "root"
            ti.gname = "root"
            if ti.isdir():
                ti.mode = 0o755
            elif ti.name.endswith(".sh") or ti.name == "gpusim/GpuSim":
                ti.mode = 0o755
            else:
                ti.mode = 0o644
            return ti

        with tarfile.open(tar_path, "w:gz", compresslevel=6) as tf_out:
            for entry in sorted(os.listdir(pkg_dir)):
                tf_out.add(os.path.join(pkg_dir, entry), arcname=entry, filter=reset_perm)

        print("[5/5] アーカイブ整合性検証 (ELF / 実行権限 / LF / 保護領域不変)...")
        seen_elf = False
        with tarfile.open(tar_path, "r:gz") as tf_chk:
            for m in tf_chk.getmembers():
                if not m.isfile():
                    continue
                if m.name.endswith(".sh") or m.name == "gpusim/GpuSim":
                    if (m.mode & 0o777) != 0o755:
                        raise RuntimeError(f"実行権限 0755 でありません: {m.name} ({oct(m.mode)})")
                if m.name.endswith(".sh") or m.name.endswith(".py"):
                    data = tf_chk.extractfile(m).read()
                    if b"\r" in data:
                        raise RuntimeError(f"CR バイトが混入しています: {m.name}")
                if m.name == "gpusim/GpuSim":
                    if tf_chk.extractfile(m).read(4) != b"\x7fELF":
                        raise RuntimeError("アーカイブ内 gpusim/GpuSim が ELF ではありません")
                    seen_elf = True
        if not seen_elf:
            raise RuntimeError("アーカイブに gpusim/GpuSim が含まれていません")

        if win_exe_before is not None:
            win_exe_after = (sha256_file(win_bin_exe), os.path.getmtime(win_bin_exe))
            if win_exe_after != win_exe_before:
                raise RuntimeError("保護対象 GpuSim.exe に意図しない変化を検出しました!")

        tar_sz = os.path.getsize(tar_path)
        print(f"  [OK] {tar_path} ({tar_sz / (1024 * 1024):.2f} MiB, SHA256={sha256_file(tar_path)[:16]}...)")

        if args.split:
            parts = split_file(tar_path, split_dir, part_mb=max(1, args.split_mb))
            print(f"  [OK] {len(parts)} 分割出力完了 ({args.split_mb} MiB 単位): {split_dir}")
    finally:
        shutil.rmtree(pkg_dir, ignore_errors=True)
        if not args.keep_obj:
            shutil.rmtree(obj_dir, ignore_errors=True)
            shutil.rmtree(bin_dir, ignore_errors=True)

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
