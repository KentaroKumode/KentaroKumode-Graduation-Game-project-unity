#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""難易度 0 専用・保護領域非干渉 Google Colab 再学習バンドル梱包スクリプト。

保護対象 `Captures/rl/gpu/sim_turbo/bin/Release/net8.0/GpuSim.exe`（親ワークスペース側含む）および全保護領域へ一切触れず、
隔離中間出力先 (`obj_colab_d0` / `bin_colab_d0`) を使って現チェックアウトの `GpuSim.csproj` を
`linux-x64 --self-contained true` で publish し、以下一式を `gpusim_d0_colab.tar.gz` へ梱包する:
  - `gpusim/` (`GpuSim` Linux ELF + 最新 `Assets` 由来の `Data/items.json` / `Resources/*`)
  - `data/` (`items.json`, `enemies.json`, `meta_board_panels.json`, `Events/*.txt`, `AutoRunLogs/learning/...`)
  - `weights/` (`rl_macro_ultra_max.bytes`, `rl_macro_ultra_base.bytes`, `prev_4head.bytes` + 任意 `rl_macro_ultra_gen6.bytes`)
  - `train/` (`train_synapse_turbo.py`, `pbt_mps_turbo.py`, `gtrj_turbo.py`, `eval_pair_fast.py`, `analyze_synapse.py` + シム; 242 パッシブ語彙へステージ同期＆構文検証済)
  - `env_common.sh`, `run_synapse_pbt_mps.sh`, `manifest_d0.json`

依存: Python 3.12 標準ライブラリ + numpy のみ。
"""
from __future__ import annotations

import argparse
import datetime
import hashlib
import json
import os
import re
import shutil
import struct
import subprocess
import sys
import tarfile
import tempfile
from typing import Any

import numpy as np

EXPECTED_4HEAD_BYTES = 1_592_456
UMAC_FLOATS = 68097
UATT_FLOATS = 193793
UMAC_BYTES = 24 + UMAC_FLOATS * 4
UWIR_BYTES = 32 + UMAC_FLOATS * 4
UNAV_BYTES = 32 + UMAC_FLOATS * 4
UATT_BYTES = 32 + UATT_FLOATS * 4

PASSIVE_OVERFLOW_START = 490
PASSIVE_OVERFLOW_END = 510
GATE_BOON_KIND_ROLE = 8
UMAC_SC2_MIN_NORM_FOR_TEMPER = 1.5

# Legacy meta-board (73f5081b) -> Support-Axis 512-Vocab delta constants (UltraMacroPolicy.cs と完全同期)
LEGACY_REMOVED_PASSIVES = (
    "万象の賽盆", "宿命の音叉", "小口の錠前", "揃いのメトロノーム", "擦り切れた賽袋",
    "曇りの合わせ鏡", "欠け目の見立て", "潮目の木札", "煙玉", "連勝の銀杯",
)
LEGACY_REUSED_SUPPORT_NAMES = frozenset(("轟きの鉄球", "追撃の弾帯", "進軍の角笛"))
LEGACY_REMOVED_TERMINALS = ("役落とし", "賽振り台")
LEGACY_ADDED_TERMINALS = frozenset(("号令の一矢", "装填台"))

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

RL_ONLY_AUTOTEST_FILES = (
    "AutoRunner.Rl.cs",
    "RlBridge.cs",
    "RlLocalPolicy.cs",
)

RL_HOOKED_AUTOTEST_FILES = (
    "AutoRunner.Combat.cs",
    "AutoRunner.Tactics.cs",
    "AutoRunner.Macro.cs",
    "AutoRunner.Events.cs",
    "AutoRunner.Shop.cs",
    "AutoRunner.Step.cs",
    "AutoRunner.Terminals.cs",
    "AutoRunner.Tracking.cs",
    "BotHooks.cs",
    os.path.join("Ultra", "AutoRunner.Ultra.cs"),
    os.path.join("Ultra", "UltraMacroPolicy.cs"),
    os.path.join("Ultra", "UltraWirePolicy.cs"),
    os.path.join("Ultra", "UltraNavPolicy.cs"),
)

RL_PATCH_BASE_COMMIT = "1906ccd23c4debf98b205b24a0a5247d839bf857"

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


def assert_not_protected(
    path: str,
    repo_root: str,
    common_root: str | None,
    sim_turbo_dir: str | None = None,
) -> None:
    protected: list[str] = []
    for root in (repo_root, common_root):
        if not root:
            continue
        for rel in PROTECTED_REL_DIRS:
            protected.append(os.path.join(root, rel))
    # ワークツリー実行時は親ワークスペース (common_root) 全体 (work/ を含む) への書き込みを全面禁止
    if common_root and norm_path(common_root) != norm_path(repo_root):
        protected.append(common_root)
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


def validate_4head_bytes(raw: bytes, label: str = "<bytes>") -> dict[str, Any]:
    if len(raw) != EXPECTED_4HEAD_BYTES:
        raise ValueError(
            f"4 頭モデルサイズ不一致: {label} ({len(raw):,} B != {EXPECTED_4HEAD_BYTES:,} B)"
        )
    if raw[:4] != b"UMAC":
        raise ValueError(f"先頭チャンクが UMAC ではありません: {label}")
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
                raise ValueError(f"UWIR ヘッダ不正: {label}")
            wire_scope = int(sc)
            uwir_w = np.frombuffer(raw, dtype="<f4", count=UMAC_FLOATS, offset=off + 32)
            off += UWIR_BYTES
        elif tag == b"UNAV" and off + UNAV_BYTES <= len(raw):
            mg, fv, sc, voc, emb, msd, mcd, h = struct.unpack_from("<4s7i", raw, off)
            if (mg, fv, voc, emb, msd, mcd, h) != (b"UNAV", 1, 512, 32, 28, 20, 128):
                raise ValueError(f"UNAV ヘッダ不正: {label}")
            nav_scope = int(sc)
            unav_w = np.frombuffer(raw, dtype="<f4", count=UMAC_FLOATS, offset=off + 32)
            off += UNAV_BYTES
        elif tag == b"UATT" and off + UATT_BYTES <= len(raw):
            mg, fv, fl, voc, dm, nh, he, hc = struct.unpack_from("<4s7i", raw, off)
            if (mg, fv, voc, dm, nh, he, hc) != (b"UATT", 1, 512, 64, 8, 192, 128):
                raise ValueError(f"UATT ヘッダ不正: {label}")
            uatt_flags = int(fl)
            uatt_w = np.frombuffer(raw, dtype="<f4", count=UATT_FLOATS, offset=off + 32)
            off += UATT_BYTES
        else:
            raise ValueError(f"未知チャンク {tag!r} at offset {off} in {label}")

    if off != len(raw) or uwir_w is None or unav_w is None or uatt_w is None:
        raise ValueError(f"4 頭チャンク欠損: {label}")

    for nm, arr in (("UMAC", umac_w), ("UWIR", uwir_w), ("UNAV", unav_w), ("UATT", uatt_w)):
        if not bool(np.all(np.isfinite(arr))):
            raise ValueError(f"{nm} に NaN/Inf が含まれています: {label}")

    # UMAC 末尾 129 floats = sc2_w (128) + sc2_b (1)
    umac_sc2_w_norm = float(np.linalg.norm(umac_w[-129:-1].astype(np.float64)))
    return {
        "path": label,
        "bytes": len(raw),
        "sha256": hashlib.sha256(raw).hexdigest(),
        "uatt_flags": uatt_flags,
        "wire_scope": wire_scope,
        "wire_scope_low": int(wire_scope) & 0xFF,
        "nav_scope": nav_scope,
        "umac_sc2_w_norm": umac_sc2_w_norm,
    }


def validate_4head_weights(path: str) -> dict[str, Any]:
    raw = open(path, "rb").read()
    info = validate_4head_bytes(raw, label=os.path.abspath(path))
    return info


def parse_terminal_base_ids(terminal_cards_cs_path: str) -> list[str]:
    """Assets/Scripts/CombatSystem/TerminalCards.cs の TerminalIds 定数から全 70 種の baseId を Ordinal 昇順で抽出する。"""
    txt = open(terminal_cards_cs_path, encoding="utf-8-sig").read()
    m_cls = re.search(r"public\s+static\s+class\s+TerminalIds\s*\{(.*?)\n\s*\}", txt, re.S)
    if not m_cls:
        raise ValueError(f"TerminalIds クラス定義が見つかりません: {terminal_cards_cs_path}")
    body = re.sub(r"/\*.*?\*/", "", m_cls.group(1), flags=re.S)
    body = re.sub(r"//.*", "", body)
    pairs = re.findall(r'(\w+)\s*=\s*"([^"]+)"', body)
    ids = sorted({v for k, v in pairs if k != "UpgradeMark"})
    if len(ids) != 70:
        raise ValueError(f"TerminalIds 抽出件数が期待 70 と不一致です ({len(ids)}): {terminal_cards_cs_path}")
    return ids


def build_legacy_vocab_remap_plan(items_json_path: str, terminal_cards_cs_path: str) -> dict[str, Any]:
    """旧 meta-board (73f5081b) 512 語彙 -> 現 援護軸 512 語彙の厳密パーミュテーション計画を構築する
    (C# UltraMacroPolicy.BuildLegacyVocabRemapPlan と 100% 同一の規則)。"""
    raw_items = json.load(open(items_json_path, encoding="utf-8-sig"))
    items = raw_items["items"] if isinstance(raw_items, dict) else raw_items
    new_passives = [
        it for it in items
        if isinstance(it, dict)
        and str(it.get("category", "")).lower() in ("passive", "passiveitem")
        and it.get("id")
    ]
    new_passives.sort(key=lambda it: str(it["id"]))
    n_pass = len(new_passives)
    if n_pass <= 229:
        raise ValueError(f"パッシブ件数が 229 以下です ({n_pass}): {items_json_path}")
    free_start = PASSIVE_OVERFLOW_START + (n_pass - 229)
    if free_start >= PASSIVE_OVERFLOW_END:
        raise ValueError(f"パッシブ拡張枠が満杯です (n_pass={n_pass}, free_start={free_start})")

    single_src = [-1] * 512
    avg_src_a = [-1] * 512
    avg_src_b = [-1] * 512

    # 1. 旧 73f5081b パッシブ 229 品の Ordinal ID (1..229) を再構成
    old_passive_set: set[str] = set()
    for it in new_passives:
        pid = str(it["id"])
        is_sup = (it.get("axis") == "援護")
        if (not is_sup) or (pid in LEGACY_REUSED_SUPPORT_NAMES):
            old_passive_set.add(pid)
    for rem in LEGACY_REMOVED_PASSIVES:
        old_passive_set.add(rem)
    old_pass_list = sorted(old_passive_set)
    old_pass_tok = {pid: i + 1 for i, pid in enumerate(old_pass_list[:229])}

    n_pass_transplanted = 0
    n_pass_zeroed_support = 0
    for i, it in enumerate(new_passives):
        dst_tok = (i + 1) if i < 229 else (PASSIVE_OVERFLOW_START + (i - 229))
        if dst_tok >= PASSIVE_OVERFLOW_END:
            break
        if it.get("axis") == "援護":
            n_pass_zeroed_support += 1
            continue
        src_tok = old_pass_tok.get(str(it["id"]), -1)
        if src_tok >= 0:
            single_src[dst_tok] = src_tok
            n_pass_transplanted += 1

    # 2. 武器 (230..255)・賽 (256..275)・固定トークン (276..299, 466..469, 510..511)・消耗品 (440..465)
    for t in range(230, 300):
        single_src[t] = t
    for t in range(440, 470):
        single_src[t] = t
    single_src[510] = 510
    single_src[511] = 511

    # 3. 端子カード base (300..369) および強化＋ (370..439)
    new_term_list = parse_terminal_base_ids(terminal_cards_cs_path)
    old_term_set = set(new_term_list) - set(LEGACY_ADDED_TERMINALS)
    old_term_set.update(LEGACY_REMOVED_TERMINALS)
    old_term_list = sorted(old_term_set)
    old_term_tok = {tid: 300 + i for i, tid in enumerate(old_term_list[:70])}

    n_term_transplanted = 0
    n_term_zeroed = 0
    for i, tid in enumerate(new_term_list[:70]):
        src_tok = old_term_tok.get(tid, -1)
        if src_tok >= 0:
            single_src[300 + i] = src_tok
            single_src[370 + i] = src_tok + 70
            n_term_transplanted += 2
        else:
            n_term_zeroed += 2

    # 4. 門恩恵 GateRelicBoon: 旧 4 段階 470..509 -> 新 2 帯 470..489 (rk=8 役->援護のみゼロ化)
    n_gate_averaged = 0
    for rk in range(1, 11):
        if rk == GATE_BOON_KIND_ROLE:
            continue
        old_base = 470 + (rk - 1) * 4
        new_base = 470 + (rk - 1) * 2
        avg_src_a[new_base] = old_base
        avg_src_b[new_base] = old_base + 1
        avg_src_a[new_base + 1] = old_base + 2
        avg_src_b[new_base + 1] = old_base + 3
        n_gate_averaged += 2

    return {
        "n_passives": n_pass,
        "free_start": free_start,
        "single_src": single_src,
        "avg_src_a": avg_src_a,
        "avg_src_b": avg_src_b,
        "n_pass_transplanted": n_pass_transplanted,
        "n_pass_zeroed_support": n_pass_zeroed_support,
        "n_term_transplanted": n_term_transplanted,
        "n_term_zeroed": n_term_zeroed,
        "n_gate_averaged": n_gate_averaged,
    }


def _iter_embedding_matrices(raw: bytes) -> list[tuple[str, int, int]]:
    if len(raw) < UMAC_BYTES or raw[:4] != b"UMAC":
        return []
    out: list[tuple[str, int, int]] = [("UMAC", 24, 32)]
    off = UMAC_BYTES
    while off + 32 <= len(raw):
        tag = raw[off : off + 4]
        if tag == b"UWIR" and off + UWIR_BYTES <= len(raw):
            out.append(("UWIR", off + 32, 32))
            off += UWIR_BYTES
        elif tag == b"UNAV" and off + UNAV_BYTES <= len(raw):
            out.append(("UNAV", off + 32, 32))
            off += UNAV_BYTES
        elif tag == b"UATT" and off + UATT_BYTES <= len(raw):
            out.append(("UATT_AK", off + 32, 64))
            out.append(("UATT_AV", off + 32 + 512 * 64 * 4, 64))
            off += UATT_BYTES
        else:
            break
    return out


def remap_legacy_vocab_bytes(raw: bytes, plan: dict[str, Any]) -> tuple[bytes, dict[str, Any]]:
    """旧 meta-board (73f5081b) 512 語彙 .bytes を検出した場合のみ 1 回だけ現 512 語彙へ再配置する (冪等)。
    空きスロット [free_start..509] (現行 503..509) が全 5 行列で 0 なら既に新語彙とみなし無変換。"""
    mats = _iter_embedding_matrices(raw)
    if not mats:
        return raw, {"remapped": False, "reason": "not_umac"}
    free_start = int(plan["free_start"])
    max_free = 0.0
    for _nm, moff, dim in mats:
        m = np.frombuffer(raw, dtype="<f4", count=512 * dim, offset=moff).reshape(512, dim)
        cur = float(np.abs(m[free_start:PASSIVE_OVERFLOW_END]).max())
        if cur > max_free:
            max_free = cur
    if max_free == 0.0:
        return raw, {
            "remapped": False,
            "reason": "already_new_vocab",
            "free_slot_range": [free_start, PASSIVE_OVERFLOW_END - 1],
            "free_slot_max_before": 0.0,
        }

    single_src = plan["single_src"]
    avg_src_a = plan["avg_src_a"]
    avg_src_b = plan["avg_src_b"]
    dst = bytearray(raw)
    half = np.float32(0.5)
    for _nm, moff, dim in mats:
        src_m = np.frombuffer(raw, dtype="<f4", count=512 * dim, offset=moff).reshape(512, dim)
        dst_m = np.zeros((512, dim), dtype="<f4")
        for tok in range(512):
            s = single_src[tok]
            if s >= 0:
                dst_m[tok] = src_m[s]
            elif avg_src_a[tok] >= 0 and avg_src_b[tok] >= 0:
                # IEEE-754 FP32: C# (a + b) * 0.5f と 1-bit 完全一致
                dst_m[tok] = (src_m[avg_src_a[tok]] + src_m[avg_src_b[tok]]) * half
        dst[moff : moff + 512 * dim * 4] = dst_m.tobytes()

    return bytes(dst), {
        "remapped": True,
        "reason": "legacy_meta_board_to_support_512",
        "free_slot_range": [free_start, PASSIVE_OVERFLOW_END - 1],
        "free_slot_max_before": max_free,
        "free_slot_max_after": 0.0,
        "passives_transplanted": int(plan["n_pass_transplanted"]),
        "passives_zeroed_support": int(plan["n_pass_zeroed_support"]),
        "terminals_transplanted": int(plan["n_term_transplanted"]),
        "terminals_zeroed": int(plan["n_term_zeroed"]),
        "gate_boons_averaged": int(plan["n_gate_averaged"]),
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
    sc2_norm = float(w_info.get("umac_sc2_w_norm", 0.0))
    if sc2_norm > UMAC_SC2_MIN_NORM_FOR_TEMPER:
        block = (
            f"# Bundled weights have unscaled UMAC sc2_w (L2={sc2_norm:.4f} > {UMAC_SC2_MIN_NORM_FOR_TEMPER}): "
            "enable FORCE_UMAC_SCALE=1 (norm guard in temper_umac_head prevents double-scaling on resume)\n"
            'export FORCE_UMAC_SCALE="${FORCE_UMAC_SCALE:-1}"'
        )
    else:
        block = (
            f"# Bundled weights already tempered (sc2_w L2={sc2_norm:.4f} <= {UMAC_SC2_MIN_NORM_FOR_TEMPER}): "
            "prevent UMAC double-scaling when launching run_synapse_pbt_mps.sh\n"
            'export FORCE_UMAC_SCALE="${FORCE_UMAC_SCALE:-0}"'
        )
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


def resolve_sim_turbo_dir(repo_root: str, override: str) -> str:
    """csproj_path は必ず現チェックアウト (repo_root) または明示 --sim-turbo-dir を使用する。"""
    cands = []
    if override:
        cands.append(override)
    cands.append(os.path.join(repo_root, "Captures", "rl", "gpu", "sim_turbo"))
    for c in cands:
        if c and os.path.isfile(os.path.join(c, "GpuSim.csproj")):
            return os.path.abspath(c)
    raise FileNotFoundError(
        "現チェックアウトに sim_turbo/GpuSim.csproj が見つかりません (--sim-turbo-dir で明示指定してください)。探索候補: "
        + ", ".join(cands)
    )


def resolve_train_turbo_dir(repo_root: str, common_root: str | None, sim_turbo_dir: str) -> str:
    """Git 未追跡の work/train_turbo を repo_root -> common_root の順で読み取り専用解決する。"""
    cands = [
        os.path.join(sim_turbo_dir, "work", "train_turbo"),
        os.path.join(repo_root, "Captures", "rl", "gpu", "sim_turbo", "work", "train_turbo"),
    ]
    if common_root:
        cands.append(os.path.join(common_root, "Captures", "rl", "gpu", "sim_turbo", "work", "train_turbo"))
    for c in cands:
        if c and os.path.isdir(c) and all(os.path.isfile(os.path.join(c, fn)) for fn in REQUIRED_TRAINERS):
            return os.path.abspath(c)
    for c in cands:
        if c and os.path.isdir(c):
            return os.path.abspath(c)
    return os.path.abspath(cands[0])


def resolve_pbt_sh(repo_root: str, common_root: str | None, sim_turbo_dir: str) -> str:
    """Git 未追跡の work/colab_turbo/run_synapse_pbt_mps.sh を repo_root -> common_root の順で読み取り専用解決する。"""
    cands = [
        os.path.join(sim_turbo_dir, "work", "colab_turbo", "run_synapse_pbt_mps.sh"),
        os.path.join(repo_root, "Captures", "rl", "gpu", "sim_turbo", "work", "colab_turbo", "run_synapse_pbt_mps.sh"),
    ]
    if common_root:
        cands.append(
            os.path.join(common_root, "Captures", "rl", "gpu", "sim_turbo", "work", "colab_turbo", "run_synapse_pbt_mps.sh")
        )
    for c in cands:
        if c and os.path.isfile(c):
            return os.path.abspath(c)
    return os.path.abspath(cands[0])


def resolve_rl_root(repo_root: str, common_root: str | None, sim_turbo_dir: str) -> str:
    """Git 未追跡の work/ref_rl_v3 (RL の口 AutoRunner.Rl / RlBridge / RlLocalPolicy) を読み取り専用解決する。"""
    cands = [
        os.path.join(sim_turbo_dir, "work", "ref_rl_v3"),
        os.path.join(repo_root, "Captures", "rl", "gpu", "sim_turbo", "work", "ref_rl_v3"),
    ]
    if common_root:
        cands.append(os.path.join(common_root, "Captures", "rl", "gpu", "sim_turbo", "work", "ref_rl_v3"))
    for c in cands:
        if c and os.path.isfile(os.path.join(c, "Assets", "Scripts", "AutoTest", "RlBridge.cs")):
            return os.path.abspath(c)
    return os.path.abspath(cands[0])


def resolve_gen6_weights(repo_root: str, common_root: str | None, train_turbo_dir: str) -> tuple[str | None, dict[str, Any] | None]:
    """任意の Gen6 拡張済み重み (synapse_pbt_v2_gen6/global_best.bytes) を探索し、4頭検証通過時のみ返す。"""
    cands = [
        os.path.join(train_turbo_dir, "weights", "synapse_pbt_v2_gen6", "global_best.bytes"),
        os.path.join(
            repo_root, "Captures", "rl", "gpu", "sim_turbo", "work", "train_turbo",
            "weights", "synapse_pbt_v2_gen6", "global_best.bytes",
        ),
    ]
    if common_root:
        cands.append(
            os.path.join(
                common_root, "Captures", "rl", "gpu", "sim_turbo", "work", "train_turbo",
                "weights", "synapse_pbt_v2_gen6", "global_best.bytes",
            )
        )
    seen: set[str] = set()
    for c in cands:
        if not c or not os.path.isfile(c):
            continue
        np_c = norm_path(c)
        if np_c in seen:
            continue
        seen.add(np_c)
        try:
            info = validate_4head_weights(c)
            return os.path.abspath(c), info
        except Exception as ex:
            print(f"  [WARN] Gen6 重み候補は validate_4head_weights 非通過のためスキップ ({c}): {ex}")
    return None, None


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


def stage_synced_rl_root(repo_root: str, raw_rl_root: str, staged_rl_root: str) -> str:
    """保護領域 (common_root/work/ref_rl_v3) に一切書き込まず、隔離 obj_dir 内に最新 repo_root の
    AutoTest 実装 (242 パッシブ語彙・援護軸等) と RL の口 (RlBridge/RlLocalPolicy) を 3-way 同期した RlRoot を構築する。"""
    src_repo_at = os.path.join(repo_root, "Assets", "Scripts", "AutoTest")
    src_rl_at = os.path.join(raw_rl_root, "Assets", "Scripts", "AutoTest")
    dst_at = os.path.join(staged_rl_root, "Assets", "Scripts", "AutoTest")
    if os.path.exists(staged_rl_root):
        shutil.rmtree(staged_rl_root)
    os.makedirs(os.path.join(dst_at, "Ultra"), exist_ok=True)

    for fn in RL_ONLY_AUTOTEST_FILES:
        sp = os.path.join(src_rl_at, fn)
        txt = open(sp, encoding="utf-8-sig").read()
        if fn == "RlBridge.cs":
            old_pidx = (
                "        public static int PassiveIndex(string id)\n"
                "        {\n"
                "            if (string.IsNullOrEmpty(id)) return 0;\n"
                "            if (_passiveIdx == null)\n"
                "            {\n"
                "                _passiveIdx = new Dictionary<string, int>(StringComparer.Ordinal);\n"
                "                var db = ItemSystem.ItemDatabase.Instance;\n"
                "                var list = new List<string>();\n"
                "                if (db != null)\n"
                "                {\n"
                "                    foreach (var it in db.GetAllItems())\n"
                "                        if (it != null && it.IsPassive && !string.IsNullOrEmpty(it.id)) list.Add(it.id);\n"
                "                }\n"
                "                list.Sort(StringComparer.Ordinal);\n"
                "                for (int i = 0; i < list.Count; i++) _passiveIdx[list[i]] = i + 1;\n"
                "            }\n"
                "            return _passiveIdx.TryGetValue(id, out int idx) ? idx : 0;\n"
                "        }"
            )
            norm_txt = txt.replace("\r\n", "\n").replace("\r", "\n")
            if old_pidx in norm_txt:
                norm_txt = norm_txt.replace(
                    old_pidx,
                    "        public static int PassiveIndex(string id) => UltraMacroPolicy.PassiveIndex(id);",
                    1,
                )
                txt = norm_txt
        write_lf(os.path.join(dst_at, fn), txt)

    with tempfile.TemporaryDirectory(dir=staged_rl_root) as td:
        for rel_os in RL_HOOKED_AUTOTEST_FILES:
            p_repo = os.path.join(src_repo_at, rel_os)
            p_rl = os.path.join(src_rl_at, rel_os)
            p_dst = os.path.join(dst_at, rel_os)
            cur_txt = open(p_repo, encoding="utf-8-sig").read().replace("\r\n", "\n").replace("\r", "\n")
            rl_txt = open(p_rl, encoding="utf-8-sig").read().replace("\r\n", "\n").replace("\r", "\n")

            if rel_os.replace("\\", "/") == "Ultra/UltraMacroPolicy.cs" or cur_txt == rl_txt:
                write_lf(p_dst, cur_txt)
                continue

            git_rel = "Assets/Scripts/AutoTest/" + rel_os.replace("\\", "/")
            r_base = subprocess.run(
                ["git", "show", f"{RL_PATCH_BASE_COMMIT}:{git_rel}"],
                cwd=repo_root,
                capture_output=True,
                check=True,
            )
            base_txt = r_base.stdout.decode("utf-8-sig").replace("\r\n", "\n").replace("\r", "\n")
            if cur_txt == base_txt:
                write_lf(p_dst, rl_txt)
                continue

            f_cur = os.path.join(td, "cur.cs")
            f_base = os.path.join(td, "base.cs")
            f_rl = os.path.join(td, "rl.cs")
            write_lf(f_cur, cur_txt)
            write_lf(f_base, base_txt)
            write_lf(f_rl, rl_txt)
            r_merge = subprocess.run(
                ["git", "merge-file", "-p", f_cur, f_base, f_rl],
                cwd=repo_root,
                capture_output=True,
            )
            if r_merge.returncode != 0:
                raise RuntimeError(f"RL 口 3-way マージ競合が発生しました: {rel_os}")
            write_lf(p_dst, r_merge.stdout.decode("utf-8"))

    return staged_rl_root


def _replace_exact_once(txt: str, old: str, new: str, label: str) -> str:
    if old in txt:
        cnt = txt.count(old)
        if cnt != 1:
            raise RuntimeError(f"{label}: 置換対象が {cnt} 箇所見つかりました (期待 1 箇所)")
        txt = txt.replace(old, new, 1)
    if new not in txt or old in txt:
        raise RuntimeError(f"{label}: 242 パッシブ同期パッチの適用検証に失敗しました")
    return txt


def _build_trainer_vocab_remap_code(plan: dict[str, Any]) -> str:
    free_start = int(plan["free_start"])
    s_src = tuple(int(x) for x in plan["single_src"])
    a_src = tuple(int(x) for x in plan["avg_src_a"])
    b_src = tuple(int(x) for x in plan["avg_src_b"])
    return (
        f"LEGACY_VOCAB_FREE_START = {free_start}\n"
        f"LEGACY_VOCAB_SINGLE_SRC = {s_src!r}\n"
        f"LEGACY_VOCAB_AVG_SRC_A = {a_src!r}\n"
        f"LEGACY_VOCAB_AVG_SRC_B = {b_src!r}\n"
        "\n"
        "\n"
        "def maybe_remap_legacy_vocab_raw(raw: bytes):\n"
        "    \"\"\"Idempotent legacy meta-board (73f5081b) -> Support-axis 512-vocab row remapper.\"\"\"\n"
        "    if len(raw) < UMAC_BYTES or raw[:4] != b'UMAC':\n"
        "        return raw, False\n"
        "    mats = [(24, 32)]\n"
        "    off = UMAC_BYTES\n"
        "    while off + 32 <= len(raw):\n"
        "        tg = raw[off:off + 4]\n"
        "        if tg == b'UWIR' and off + UWIR_BYTES <= len(raw):\n"
        "            mats.append((off + 32, 32))\n"
        "            off += UWIR_BYTES\n"
        "        elif tg == b'UNAV' and off + UWIR_BYTES <= len(raw):\n"
        "            mats.append((off + 32, 32))\n"
        "            off += UWIR_BYTES\n"
        "        elif tg == b'UATT' and off + UATT_BYTES <= len(raw):\n"
        "            mats.append((off + 32, ATT_D))\n"
        "            mats.append((off + 32 + 512 * ATT_D * 4, ATT_D))\n"
        "            off += UATT_BYTES\n"
        "        else:\n"
        "            break\n"
        "    is_legacy = False\n"
        "    for moff, dim in mats:\n"
        "        m = np.frombuffer(raw, dtype='<f4', count=512 * dim, offset=moff).reshape(512, dim)\n"
        "        if float(np.abs(m[LEGACY_VOCAB_FREE_START:510]).max()) > 0.0:\n"
        "            is_legacy = True\n"
        "            break\n"
        "    if not is_legacy:\n"
        "        return raw, False\n"
        "    dst = bytearray(raw)\n"
        "    half = np.float32(0.5)\n"
        "    for moff, dim in mats:\n"
        "        src_m = np.frombuffer(raw, dtype='<f4', count=512 * dim, offset=moff).reshape(512, dim)\n"
        "        dst_m = np.zeros((512, dim), dtype='<f4')\n"
        "        for tok in range(512):\n"
        "            s = LEGACY_VOCAB_SINGLE_SRC[tok]\n"
        "            if s >= 0:\n"
        "                dst_m[tok] = src_m[s]\n"
        "            elif LEGACY_VOCAB_AVG_SRC_A[tok] >= 0 and LEGACY_VOCAB_AVG_SRC_B[tok] >= 0:\n"
        "                dst_m[tok] = (src_m[LEGACY_VOCAB_AVG_SRC_A[tok]] + src_m[LEGACY_VOCAB_AVG_SRC_B[tok]]) * half\n"
        "        dst[moff:moff + 512 * dim * 4] = dst_m.tobytes()\n"
        "    return bytes(dst), True\n"
        "\n"
        "\n"
    )


def patch_and_verify_trainer(fn: str, raw_text: str, remap_plan: dict[str, Any] | None = None) -> str:
    """common_root 側の原本を書き換えずに、ステージ出力用のトレーナーへ 242 パッシブ語彙同期・
    [C2] 冪等語彙リマッパ・[H5] UMAC sc2_w ノルムガードを確定適用し構文検証する。"""
    txt = raw_text.replace("\r\n", "\n").replace("\r", "\n")

    if fn == "train_synapse_turbo.py":
        if remap_plan is None:
            raise ValueError("train_synapse_turbo.py のパッチ適用には remap_plan が必須です")
        txt = _replace_exact_once(
            txt,
            "for lo, hi in [(1, 230), (300, 370)]:\n",
            "for lo, hi in [(1, 230), (300, 370), (490, 510)]:\n",
            f"{fn}:_init_uatt_zero",
        )
        txt = _replace_exact_once(
            txt,
            (
                "            ak_cpu[0].zero_()\n"
                "            av_cpu[0].zero_()\n"
                "            for tok_chk in (\n"
            ),
            (
                "            ak_cpu[0].zero_()\n"
                "            av_cpu[0].zero_()\n"
                "            ak_cpu[LEGACY_VOCAB_FREE_START:510].zero_()\n"
                "            av_cpu[LEGACY_VOCAB_FREE_START:510].zero_()\n"
                "            for tok_chk in (\n"
            ),
            f"{fn}:_init_uatt_zero_free_slots",
        )
        txt = _replace_exact_once(
            txt,
            "umac_own_valid = (owned_pad > 0) & (owned_pad < 230)\n",
            "umac_own_valid = ((owned_pad > 0) & (owned_pad < 230)) | ((owned_pad >= 490) & (owned_pad < 510))\n",
            f"{fn}:umac_own_valid",
        )
        txt = _replace_exact_once(
            txt,
            "umac_valid_cid = ((cand_ids_pad > 0) & (cand_ids_pad < 230)) | ((cand_ids_pad >= 300) & (cand_ids_pad < 370))\n",
            "umac_valid_cid = ((cand_ids_pad > 0) & (cand_ids_pad < 230)) | ((cand_ids_pad >= 300) & (cand_ids_pad < 370)) | ((cand_ids_pad >= 490) & (cand_ids_pad < 510))\n",
            f"{fn}:umac_valid_cid",
        )
        # [C2] 冪等 512 語彙リマッパを SynapseNet の直前に注入
        txt = _replace_exact_once(
            txt,
            "        return logits.masked_fill(~cand_mask, -1e30)\n\n\nclass SynapseNet(nn.Module):\n",
            "        return logits.masked_fill(~cand_mask, -1e30)\n\n\n"
            + _build_trainer_vocab_remap_code(remap_plan)
            + "class SynapseNet(nn.Module):\n",
            f"{fn}:inject_vocab_remapper",
        )
        # [C2] load_bytes で旧語彙を安全に 1 回だけリマップ＋ゼロ化新規トークン行を N(0, 0.04) 初期化
        txt = _replace_exact_once(
            txt,
            (
                '        if len(raw) < UMAC_BYTES or raw[:4] != b"UMAC":\n'
                '            raise ValueError(f"Invalid UMAC header: {path}")\n'
                '        umac_arr = np.frombuffer(raw, dtype="<f4", count=UMAC_FLOATS, offset=24).copy()\n'
            ),
            (
                '        if len(raw) < UMAC_BYTES or raw[:4] != b"UMAC":\n'
                '            raise ValueError(f"Invalid UMAC header: {path}")\n'
                "        raw, _did_vocab_remap = maybe_remap_legacy_vocab_raw(raw)\n"
                "        if _did_vocab_remap:\n"
                "            print(\n"
                '                f"[vocab-remap] Legacy 512-vocab detected in {os.path.basename(str(path))}; "\n'
                '                "remapped rows to Support-axis 512-vocab (idempotent)",\n'
                "                flush=True,\n"
                "            )\n"
                '        umac_arr = np.frombuffer(raw, dtype="<f4", count=UMAC_FLOATS, offset=24).copy()\n'
            ),
            f"{fn}:load_bytes_vocab_remap",
        )
        txt = _replace_exact_once(
            txt,
            (
                "        self.maybe_init_chal_vocab(init_seed=init_seed)\n"
                "        return found_uatt\n"
            ),
            (
                "        self.maybe_init_chal_vocab(init_seed=init_seed)\n"
                "        self.maybe_init_zero_active_vocab(init_seed=init_seed)\n"
                "        return found_uatt\n"
                "\n"
                "    def maybe_init_zero_active_vocab(self, init_seed: int = 20261202, std: float = 0.04) -> bool:\n"
                '        """Initialize ONLY all-zero active token rows (e.g. new Support relics/terminals/boons) to N(0, std).\n'
                '        Preserves all continuing non-zero tokens and keeps row 0 + unused [LEGACY_VOCAB_FREE_START:510] strictly 0.0."""\n'
                "        active_tids = (\n"
                "            list(range(1, 230))\n"
                "            + list(range(490, LEGACY_VOCAB_FREE_START))\n"
                "            + list(range(300, 440))\n"
                "            + list(range(470, 490))\n"
                "        )\n"
                "        g = torch.Generator().manual_seed(int(init_seed) + 909)\n"
                "        changed = False\n"
                "        with torch.no_grad():\n"
                "            for mat, dim in (\n"
                "                (self.item_emb, 32),\n"
                "                (self.uwir.item_emb, 32),\n"
                "                (self.unav.item_emb, 32),\n"
                "                (self.a_ak, ATT_D),\n"
                "                (self.a_av, ATT_D),\n"
                "            ):\n"
                "                dev = mat.device\n"
                "                m_cpu = mat.detach().cpu().clone()\n"
                "                mod = False\n"
                "                for tid in active_tids:\n"
                "                    vec = torch.randn((dim,), dtype=torch.float32, generator=g) * float(std)\n"
                "                    if float(m_cpu[tid].abs().max().item()) == 0.0:\n"
                "                        m_cpu[tid].copy_(vec)\n"
                "                        mod = True\n"
                "                if mod:\n"
                "                    m_cpu[0].zero_()\n"
                "                    m_cpu[LEGACY_VOCAB_FREE_START:510].zero_()\n"
                "                    mat.data.copy_(m_cpu.to(dev))\n"
                "                    changed = True\n"
                "        return changed\n"
            ),
            f"{fn}:maybe_init_zero_active_vocab",
        )
        # [H5] temper_umac_head へ sc2_w ノルム閾値ガードを追加 (チェックポイント再開・Gen6 での二重縮小を防止)
        txt = _replace_exact_once(
            txt,
            (
                "    def temper_umac_head(self, scale: float):\n"
                "        if scale < 0.0 or abs(scale - 1.0) < 1e-7:\n"
                "            return\n"
                "        with torch.no_grad():\n"
                "            self.sc2_w.mul_(float(scale))\n"
                "            self.sc2_b.mul_(float(scale))\n"
            ),
            (
                f"    def temper_umac_head(self, scale: float, min_norm: float = {UMAC_SC2_MIN_NORM_FOR_TEMPER}) -> bool:\n"
                "        if scale < 0.0 or abs(scale - 1.0) < 1e-7:\n"
                "            return False\n"
                "        with torch.no_grad():\n"
                "            cur_norm = float(self.sc2_w.detach().float().norm().item())\n"
                "            if scale < 1.0 and min_norm > 0.0 and cur_norm <= float(min_norm):\n"
                "                print(\n"
                '                    f"[temper_umac_head] skipped (sc2_w L2={cur_norm:.4f} <= {min_norm:.2f}; already tempered)",\n'
                "                    flush=True,\n"
                "                )\n"
                "                return False\n"
                "            self.sc2_w.mul_(float(scale))\n"
                "            self.sc2_b.mul_(float(scale))\n"
                "            new_norm = float(self.sc2_w.detach().float().norm().item())\n"
                "            print(\n"
                '                f"[temper_umac_head] applied scale={scale:.3f} (sc2_w L2 {cur_norm:.4f} -> {new_norm:.4f})",\n'
                "                flush=True,\n"
                "            )\n"
                "            return True\n"
            ),
            f"{fn}:temper_umac_head_norm_guard",
        )
        # [C2] export_bytes で未使用拡張スロット [LEGACY_VOCAB_FREE_START:510] を常に 0 保持し冪等性を永続化
        txt = _replace_exact_once(
            txt,
            (
                '        """Export unified 4-chunk binary (UMAC + UWIR + UNAV + UATT) in exact IEEE-754 FP32."""\n'
                "        out_dir = os.path.dirname(os.path.abspath(out_path))\n"
            ),
            (
                '        """Export unified 4-chunk binary (UMAC + UWIR + UNAV + UATT) in exact IEEE-754 FP32."""\n'
                "        with torch.no_grad():\n"
                "            for _emb_m in (self.item_emb, self.uwir.item_emb, self.unav.item_emb, self.a_ak, self.a_av):\n"
                "                _emb_m.data[0].zero_()\n"
                "                _emb_m.data[LEGACY_VOCAB_FREE_START:510].zero_()\n"
                "        out_dir = os.path.dirname(os.path.abspath(out_path))\n"
            ),
            f"{fn}:export_bytes_preserve_free_zero",
        )
        # [C2] --remap-vocab CLI オプション対応
        txt = _replace_exact_once(
            txt,
            (
                '    ap.add_argument("--force-umac-scale", action="store_true", help="Apply --umac-scale even when --resume-weights already has a UATT chunk")\n'
                '    ap.add_argument("--resume-weights", default="", help="Optional warm-start .bytes")\n'
            ),
            (
                '    ap.add_argument("--force-umac-scale", action="store_true", help="Apply --umac-scale even when --resume-weights already has a UATT chunk")\n'
                '    ap.add_argument("--remap-vocab", action="store_true", help="Verify/log idempotent legacy->Support 512-vocab row remapping on weight load")\n'
                '    ap.add_argument("--resume-weights", default="", help="Optional warm-start .bytes")\n'
            ),
            f"{fn}:cli_remap_vocab",
        )
        # [H5] startup ログへ temper_umac_head の適用/スキップ結果を反映
        txt = _replace_exact_once(
            txt,
            (
                "                if (not has_uatt) or args.force_umac_scale:\n"
                "                    net_start.temper_umac_head(args.umac_scale)\n"
                '                    src_desc = f"resume({os.path.basename(args.resume_weights)}) + flags={eff_uatt_flags} + umac_scale={args.umac_scale:.2f}"\n'
            ),
            (
                "                if (not has_uatt) or args.force_umac_scale:\n"
                "                    _scaled = net_start.temper_umac_head(args.umac_scale)\n"
                '                    _s_tag = f"umac_scale={args.umac_scale:.2f}" if _scaled else "umac_scale=skipped(already tempered)"\n'
                '                    src_desc = f"resume({os.path.basename(args.resume_weights)}) + flags={eff_uatt_flags} + {_s_tag}"\n'
            ),
            f"{fn}:resume_temper_log",
        )
        txt = _replace_exact_once(
            txt,
            (
                "                if (not has_uatt) or args.force_umac_scale:\n"
                "                    net_start.temper_umac_head(args.umac_scale)\n"
                '                    src_desc = f"{os.path.basename(seed_base)} + flags={eff_uatt_flags} + umac_scale={args.umac_scale:.2f}"\n'
            ),
            (
                "                if (not has_uatt) or args.force_umac_scale:\n"
                "                    _scaled = net_start.temper_umac_head(args.umac_scale)\n"
                '                    _s_tag = f"umac_scale={args.umac_scale:.2f}" if _scaled else "umac_scale=skipped(already tempered)"\n'
                '                    src_desc = f"{os.path.basename(seed_base)} + flags={eff_uatt_flags} + {_s_tag}"\n'
            ),
            f"{fn}:init_temper_log",
        )
    elif fn == "analyze_synapse.py":
        txt = _replace_exact_once(
            txt,
            'with open(ij_path, "r", encoding="utf-8") as f:',
            'with open(ij_path, "r", encoding="utf-8-sig") as f:',
            f"{fn}:utf8_sig_items_json",
        )
        txt = _replace_exact_once(
            txt,
            (
                "    for rk in range(1, 11):\n"
                "        for rt in range(4):\n"
                "            tok = 470 + (rk - 1) * 4 + rt\n"
                '            vocab[tok] = f"GateRelic[ax={rk},t={rt}]({tok})"'
            ),
            (
                "    for rk in range(1, 11):\n"
                '        for band, bname in ((0, "BS"), (1, "GL")):\n'
                "            tok = 470 + (rk - 1) * 2 + band\n"
                '            vocab[tok] = f"GateRelic[ax={rk},b={bname}]({tok})"'
            ),
            f"{fn}:gate_relic_2band",
        )
        txt = _replace_exact_once(
            txt,
            (
                "            for idx, pid in enumerate(passives, start=1):\n"
                "                if idx < 230:\n"
                '                    vocab[idx] = f"Pass:{pid}({idx})"'
            ),
            (
                "            for ord_i, pid in enumerate(passives):\n"
                "                if ord_i < 229:\n"
                "                    tok = ord_i + 1\n"
                '                    vocab[tok] = f"Pass:{pid}({tok})"\n'
                "                elif 490 + (ord_i - 229) < 510:\n"
                "                    tok = 490 + (ord_i - 229)\n"
                '                    vocab[tok] = f"Pass:{pid}({tok})"'
            ),
            f"{fn}:passive_overflow_vocab",
        )
        txt = _replace_exact_once(
            txt,
            '    if 1 <= t < 230:\n        return f"Pass#{t}({t})"',
            '    if 1 <= t < 230 or 490 <= t < 510:\n        return f"Pass#{t}({t})"',
            f"{fn}:tok_label_passive_overflow",
        )

    compile(txt, fn, "exec")
    return txt


def collect_existing_paths(dirs: list[str], rel_subpath: str) -> list[str]:
    out: list[str] = []
    seen: set[str] = set()
    for d in dirs:
        if not d:
            continue
        p = os.path.join(d, rel_subpath)
        if os.path.isfile(p):
            np_p = norm_path(p)
            if np_p not in seen:
                seen.add(np_p)
                out.append(os.path.abspath(p))
    return out


def parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    ap = argparse.ArgumentParser(
        description="難易度 0 専用・保護領域非干渉 Colab 再学習バンドル梱包 (gpusim_d0_colab.tar.gz)"
    )
    ap.add_argument("--out-dir", default="", help="出力先ディレクトリ (既定: <sim_turbo>/work/colab_d0)")
    ap.add_argument("--weights", default="", help="初期/再開 4 頭重み (既定: Assets/Resources/rl_macro_ultra_max.bytes)")
    ap.add_argument("--base-weights", default="", help="比較基準重み (省略時は --weights と同一)")
    ap.add_argument("--sim-turbo-dir", default="", help="sim_turbo ディレクトリ (省略時は現チェックアウト固定)")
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
    sim_turbo_dir = resolve_sim_turbo_dir(repo_root, args.sim_turbo_dir)
    common_sim_turbo_dir = (
        os.path.join(common_root, "Captures", "rl", "gpu", "sim_turbo") if common_root else ""
    )
    learning_dir = resolve_learning_dir(repo_root, common_root, args.learning_dir)

    out_dir = os.path.abspath(args.out_dir) if args.out_dir else os.path.join(sim_turbo_dir, "work", "colab_d0")
    obj_dir = os.path.join(out_dir, "obj_colab_d0")
    bin_dir = os.path.join(out_dir, "bin_colab_d0")
    pkg_dir = os.path.join(out_dir, "pkg_d0")
    tar_path = os.path.join(out_dir, "gpusim_d0_colab.tar.gz")
    split_dir = os.path.join(out_dir, "split")
    staged_rl_root = os.path.join(obj_dir, "ref_rl_v3")

    # 保護領域ガード検証 (書き込み予定の全パス)
    for target in (out_dir, obj_dir, bin_dir, pkg_dir, tar_path, split_dir, staged_rl_root):
        assert_not_protected(target, repo_root, common_root, sim_turbo_dir=sim_turbo_dir)

    # 必須ソースファイル確認 (Assets 正本と GpuSim.csproj は必ず現チェックアウト repo_root から取得)
    items_src = os.path.join(repo_root, "Assets", "Data", "InventorySystem", "items.json")
    enemies_src = os.path.join(repo_root, "Assets", "Resources", "enemies.json")
    meta_src = os.path.join(repo_root, "Assets", "Resources", "meta_board_panels.json")
    events_dir = os.path.join(repo_root, "Assets", "Resources", "Events")
    terminal_cards_src = os.path.join(repo_root, "Assets", "Scripts", "CombatSystem", "TerminalCards.cs")
    weights_src = os.path.abspath(args.weights) if args.weights else os.path.join(
        repo_root, "Assets", "Resources", "rl_macro_ultra_max.bytes"
    )
    base_weights_src = os.path.abspath(args.base_weights) if args.base_weights else weights_src

    csproj_path = os.path.join(sim_turbo_dir, "GpuSim.csproj")
    train_turbo_dir = resolve_train_turbo_dir(repo_root, common_root, sim_turbo_dir)
    pbt_sh_src = resolve_pbt_sh(repo_root, common_root, sim_turbo_dir)
    raw_rl_root = resolve_rl_root(repo_root, common_root, sim_turbo_dir)
    gen6_weights_src, gen6_src_info = resolve_gen6_weights(repo_root, common_root, train_turbo_dir)

    required_files = [
        items_src, enemies_src, meta_src, terminal_cards_src, weights_src, base_weights_src, pbt_sh_src, csproj_path,
        os.path.join(raw_rl_root, "Assets", "Scripts", "AutoTest", "RlBridge.cs"),
    ]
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

    # [C2] 512 語彙パーミュテーション計画の構築および 4 頭重み検証・冪等リマップ (原本読み取り専用・メモリ上変換)
    remap_plan = build_legacy_vocab_remap_plan(items_src, terminal_cards_src)
    w_src_info = validate_4head_weights(weights_src)
    bw_src_info = validate_4head_weights(base_weights_src)
    w_raw_packed, w_remap_info = remap_legacy_vocab_bytes(open(weights_src, "rb").read(), remap_plan)
    bw_raw_packed, bw_remap_info = remap_legacy_vocab_bytes(open(base_weights_src, "rb").read(), remap_plan)
    w_info = validate_4head_bytes(w_raw_packed, label=weights_src)
    bw_info = validate_4head_bytes(bw_raw_packed, label=base_weights_src)
    w_info["source_sha256"] = w_src_info["sha256"]
    w_info["vocab_remap"] = w_remap_info
    bw_info["source_sha256"] = bw_src_info["sha256"]
    bw_info["vocab_remap"] = bw_remap_info

    gen6_raw_packed: bytes | None = None
    gen6_info: dict[str, Any] | None = None
    if gen6_weights_src is not None and gen6_src_info is not None:
        gen6_raw_packed, gen6_remap_info = remap_legacy_vocab_bytes(open(gen6_weights_src, "rb").read(), remap_plan)
        gen6_info = validate_4head_bytes(gen6_raw_packed, label=gen6_weights_src)
        gen6_info["source_sha256"] = gen6_src_info["sha256"]
        gen6_info["vocab_remap"] = gen6_remap_info

    if w_info["uatt_flags"] != 31 or w_info["wire_scope_low"] != 14 or w_info["nav_scope"] != 1:
        print(
            f"[WARN] 難易度 0 標準ヘッダ (flags=31, ws_low=14, ns=1) と異なる重みです: "
            f"flags={w_info['uatt_flags']}, ws={w_info['wire_scope']} (low={w_info['wire_scope_low']}), ns={w_info['nav_scope']}"
        )

    # トレーナー 242 パッシブ同期＋[C2]語彙リマッパ＋[H5]ノルムガード＆構文事前検証 (メモリ上のみ・原本読み取り専用)
    staged_trainers: dict[str, str] = {}
    for fn in REQUIRED_TRAINERS:
        raw_py = open(os.path.join(train_turbo_dir, fn), encoding="utf-8-sig").read()
        staged_trainers[fn] = patch_and_verify_trainer(fn, raw_py, remap_plan=remap_plan)
    compile(TRAIN_SYNAPSE_SHIM_PY, "train_synapse.py", "exec")
    compile(GTRJ_SHIM_PY, "gtrj.py", "exec")

    # items.json / enemies.json 鮮度チェックおよび保護対象 Windows GpuSim.exe 列挙 (common_root 側含む)
    items_sha = sha256_file(items_src)
    enemies_sha = sha256_file(enemies_src)
    meta_sha = sha256_file(meta_src)
    check_sim_dirs = [sim_turbo_dir, common_sim_turbo_dir]
    win_bin_items_list = collect_existing_paths(
        check_sim_dirs, os.path.join("bin", "Release", "net8.0", "Data", "items.json")
    )
    win_bin_exe_list = collect_existing_paths(
        check_sim_dirs, os.path.join("bin", "Release", "net8.0", "GpuSim.exe")
    )

    print("==================================================================")
    print("[pack_colab_d0] 事前検査・鮮度チェック")
    print(f"  Repo Root        : {repo_root}")
    if common_root and norm_path(common_root) != norm_path(repo_root):
        print(f"  Git Common Root  : {common_root} (読み取り専用)")
    print(f"  sim_turbo (csproj): {csproj_path}")
    print(f"  train_turbo Src  : {train_turbo_dir} (読み取り専用 + 242パッシブ同期検証OK)")
    print(f"  pbt Launcher Src : {pbt_sh_src} (読み取り専用)")
    print(f"  RlRoot Src       : {raw_rl_root} -> 隔離同期先 {staged_rl_root}")
    print(f"  Output Dir       : {out_dir}")
    print(f"  Isolated Obj/Bin : {obj_dir} / {bin_dir}")
    print(f"  items.json SHA   : {items_sha}")
    print(f"  enemies.json SHA : {enemies_sha}")
    _w_rm = "remapped(legacy->support512)" if w_remap_info.get("remapped") else "already_new_512"
    print(
        f"  Weights (Prod)   : {os.path.basename(weights_src)} ({w_info['bytes']:,} B, "
        f"SHA={w_info['sha256'][:16]}..., sc2_L2={w_info['umac_sc2_w_norm']:.4f}, vocab={_w_rm}, "
        f"flags={w_info['uatt_flags']}, ws={w_info['wire_scope']}, ns={w_info['nav_scope']})"
    )
    if gen6_info is not None and gen6_weights_src is not None:
        _g6_rm = "remapped(legacy->support512)" if gen6_info.get("vocab_remap", {}).get("remapped") else "already_new_512"
        print(
            f"  Weights (Gen6)   : rl_macro_ultra_gen6.bytes <- {gen6_weights_src} ({gen6_info['bytes']:,} B, "
            f"SHA={gen6_info['sha256'][:16]}..., sc2_L2={gen6_info['umac_sc2_w_norm']:.4f}, vocab={_g6_rm}, "
            f"flags={gen6_info['uatt_flags']}, ws={gen6_info['wire_scope']}, ns={gen6_info['nav_scope']})"
        )
    else:
        print("  Weights (Gen6)   : 未検出 (rl_macro_ultra_max.bytes のみ同梱)")
    if win_bin_items_list:
        for wbi in win_bin_items_list:
            win_items_sha = sha256_file(wbi)
            if win_items_sha == items_sha:
                print(f"  [FRESHNESS] OK: {wbi} と Assets 正本が一致 ({items_sha[:16]})")
            else:
                print(
                    f"  [FRESHNESS] NOTICE: 保護済み Windows bin の items.json ({wbi}, {win_items_sha[:16]}) は旧版です。"
                    f" 保護済み GpuSim.exe には触れず、Colab 用 linux-x64 梱包へ最新 Assets ({items_sha[:16]}) を直接同梱します。"
                )
    else:
        print("  [FRESHNESS] sim_turbo/bin/Release/net8.0/Data/items.json なし (最新 Assets 正本を直接同梱)")
    print(f"  Protected Exes   : {len(win_bin_exe_list)} 件 ({', '.join(win_bin_exe_list) if win_bin_exe_list else 'なし'})")
    print(f"  Learning Dir     : {learning_dir or '(未検出 — フォールバック注意)'}")
    print(f"  Events (*.txt)   : {len(event_txts)} ファイル")
    _need_temper = float(w_info["umac_sc2_w_norm"]) > UMAC_SC2_MIN_NORM_FOR_TEMPER
    _exp_lbl = (
        f"1 (sc2_w L2={w_info['umac_sc2_w_norm']:.4f} > {UMAC_SC2_MIN_NORM_FOR_TEMPER}, 未縮小・ノルムガード付)"
        if _need_temper
        else f"0 (sc2_w L2={w_info['umac_sc2_w_norm']:.4f} <= {UMAC_SC2_MIN_NORM_FOR_TEMPER}, 縮小済)"
    )
    print(f"  env_common.sh    : VAL_SEED0=146000000, FORCE_UMAC_SCALE={_exp_lbl}")
    print(
        f"  Vocab Remap Plan : passives={remap_plan['n_passives']} "
        f"(transplant={remap_plan['n_pass_transplanted']}, zero_support={remap_plan['n_pass_zeroed_support']}, "
        f"free={remap_plan['free_start']}..{PASSIVE_OVERFLOW_END - 1}), "
        f"terminals=(transplant={remap_plan['n_term_transplanted']}, zero={remap_plan['n_term_zeroed']}), "
        f"gate_boon_avg={remap_plan['n_gate_averaged']}"
    )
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
        f"-p:RlRoot={staged_rl_root}{os.sep}",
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
        w_members = "weights/rl_macro_ultra_max.bytes, weights/rl_macro_ultra_base.bytes, weights/prev_4head.bytes"
        if gen6_info is not None:
            w_members += ", weights/rl_macro_ultra_gen6.bytes"
        print("  " + w_members)
        for fn in REQUIRED_TRAINERS:
            print(f"  train/{fn} (compile 構文検証済)")
        print("  train/train_synapse.py, train/gtrj.py")
        print("  env_common.sh, run_synapse_pbt_mps.sh, manifest_d0.json")
        print(f"  アーカイブ出力先: {tar_path}" + (f" (+ {args.split_mb} MiB 分割)" if args.split else ""))
        print("[DRY-RUN] OK — 書き込み・変更は一切行っていません。")
        print("==================================================================")
        return 0

    # 保護済み Windows GpuSim.exe (現チェックアウト・親ワークスペース両方) の事前指紋を記録
    win_exes_before: dict[str, tuple[str, float]] = {
        exe_p: (sha256_file(exe_p), os.path.getmtime(exe_p))
        for exe_p in win_bin_exe_list
    }

    os.makedirs(out_dir, exist_ok=True)
    if os.path.exists(pkg_dir):
        shutil.rmtree(pkg_dir)
    os.makedirs(os.path.join(pkg_dir, "data", "Events"), exist_ok=True)
    os.makedirs(os.path.join(pkg_dir, "weights"), exist_ok=True)
    os.makedirs(os.path.join(pkg_dir, "train"), exist_ok=True)
    os.makedirs(obj_dir, exist_ok=True)
    os.makedirs(bin_dir, exist_ok=True)

    try:
        print("[1/5] 隔離 RlRoot を同期し Linux self-contained GpuSim (linux-x64) を publish 中...")
        stage_synced_rl_root(repo_root, raw_rl_root, staged_rl_root)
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

        with open(os.path.join(pkg_dir, "weights", "rl_macro_ultra_max.bytes"), "wb") as wf:
            wf.write(w_raw_packed)
        with open(os.path.join(pkg_dir, "weights", "rl_macro_ultra_base.bytes"), "wb") as wf:
            wf.write(bw_raw_packed)
        with open(os.path.join(pkg_dir, "weights", "prev_4head.bytes"), "wb") as wf:
            wf.write(w_raw_packed)
        gpusim_res_max = os.path.join(gpusim_out, "Resources", "rl_macro_ultra_max.bytes")
        if os.path.isfile(gpusim_res_max):
            with open(gpusim_res_max, "wb") as wf:
                wf.write(w_raw_packed)
        if gen6_raw_packed is not None and gen6_info is not None:
            with open(os.path.join(pkg_dir, "weights", "rl_macro_ultra_gen6.bytes"), "wb") as wf:
                wf.write(gen6_raw_packed)

        print("[3/5] 難易度 0 トレーナー (242 パッシブ同期済)・ランチャー・マニフェストを LF 統一で配置中...")
        for fn, txt in staged_trainers.items():
            compile(txt, fn, "exec")
            write_lf(os.path.join(pkg_dir, "train", fn), txt)
        compile(TRAIN_SYNAPSE_SHIM_PY, "train_synapse.py", "exec")
        compile(GTRJ_SHIM_PY, "gtrj.py", "exec")
        write_lf(os.path.join(pkg_dir, "train", "train_synapse.py"), TRAIN_SYNAPSE_SHIM_PY)
        write_lf(os.path.join(pkg_dir, "train", "gtrj.py"), GTRJ_SHIM_PY)
        write_lf(os.path.join(pkg_dir, "env_common.sh"), render_env_common_sh(w_info))
        write_lf(os.path.join(pkg_dir, "run_synapse_pbt_mps.sh"), open(pbt_sh_src, encoding="utf-8-sig").read())

        expanded_flag = is_d0_expanded_weights(w_info)
        bundled_weights_map: dict[str, Any] = {
            "rl_macro_ultra_max.bytes": {
                "sha256": w_info["sha256"],
                "source_sha256": w_info["source_sha256"],
                "bytes": w_info["bytes"],
                "uatt_flags": w_info["uatt_flags"],
                "wire_scope": w_info["wire_scope"],
                "wire_scope_low": w_info["wire_scope_low"],
                "nav_scope": w_info["nav_scope"],
                "umac_sc2_w_norm": round(float(w_info["umac_sc2_w_norm"]), 6),
                "already_expanded": expanded_flag,
                "vocab_remap": w_info["vocab_remap"],
            }
        }
        if gen6_info is not None:
            bundled_weights_map["rl_macro_ultra_gen6.bytes"] = {
                "sha256": gen6_info["sha256"],
                "source_sha256": gen6_info["source_sha256"],
                "bytes": gen6_info["bytes"],
                "uatt_flags": gen6_info["uatt_flags"],
                "wire_scope": gen6_info["wire_scope"],
                "wire_scope_low": gen6_info["wire_scope_low"],
                "nav_scope": gen6_info["nav_scope"],
                "umac_sc2_w_norm": round(float(gen6_info["umac_sc2_w_norm"]), 6),
                "already_expanded": is_d0_expanded_weights(gen6_info),
                "vocab_remap": gen6_info["vocab_remap"],
            }

        manifest: dict[str, Any] = {
            "kind": "dicebound_d0_colab_bundle",
            "difficulty": 0,
            "vocab_layout": "passives_1_229_and_490_509__gate_relic_2band_470_489",
            "packed_utc": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
            "git_commit": get_git_commit(repo_root),
            "items_json_sha256": items_sha,
            "enemies_json_sha256": enemies_sha,
            "meta_board_panels_sha256": meta_sha,
            "weights_sha256": w_info["sha256"],
            "weights_source_sha256": w_info["source_sha256"],
            "weights_bytes": w_info["bytes"],
            "weights_umac_sc2_w_norm": round(float(w_info["umac_sc2_w_norm"]), 6),
            "weights_vocab_remapped": bool(w_info["vocab_remap"].get("remapped")),
            "uatt_flags": w_info["uatt_flags"],
            "wire_scope": w_info["wire_scope"],
            "wire_scope_low": w_info["wire_scope_low"],
            "nav_scope": w_info["nav_scope"],
            "already_expanded": expanded_flag,
            "gen6_weights_bundled": gen6_info is not None,
            "bundled_weights": bundled_weights_map,
            "env_val_seed0_default": 146000000,
            "env_force_umac_scale_default": "1" if _need_temper else "0",
            "base_weights_sha256": bw_info["sha256"],
            "trainers": list(REQUIRED_TRAINERS),
            "events_count": len(event_txts),
        }
        if gen6_info is not None:
            manifest["gen6_weights_name"] = "rl_macro_ultra_gen6.bytes"
            manifest["gen6_weights_sha256"] = gen6_info["sha256"]
            manifest["gen6_weights_source_sha256"] = gen6_info["source_sha256"]
            manifest["gen6_weights_bytes"] = gen6_info["bytes"]
            manifest["gen6_umac_sc2_w_norm"] = round(float(gen6_info["umac_sc2_w_norm"]), 6)
            manifest["gen6_vocab_remapped"] = bool(gen6_info["vocab_remap"].get("remapped"))
            manifest["gen6_uatt_flags"] = gen6_info["uatt_flags"]
            manifest["gen6_wire_scope"] = gen6_info["wire_scope"]
            manifest["gen6_wire_scope_low"] = gen6_info["wire_scope_low"]
            manifest["gen6_nav_scope"] = gen6_info["nav_scope"]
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

        print("[5/5] アーカイブ整合性検証 (ELF / 実行権限 / LF / Python構文 / 512語彙冪等性 / 保護領域不変)...")
        seen_elf = False
        seen_gen6 = False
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
                    if m.name.endswith(".py"):
                        compile(data.decode("utf-8"), m.name, "exec")
                if m.name.startswith("weights/") and m.name.endswith(".bytes"):
                    w_buf = tf_chk.extractfile(m).read()
                    validate_4head_bytes(w_buf, label=m.name)
                    _, chk_rm = remap_legacy_vocab_bytes(w_buf, remap_plan)
                    if chk_rm.get("remapped"):
                        raise RuntimeError(f"アーカイブ内重みが旧語彙のまま未リマップです: {m.name}")
                if m.name == "gpusim/GpuSim":
                    if tf_chk.extractfile(m).read(4) != b"\x7fELF":
                        raise RuntimeError("アーカイブ内 gpusim/GpuSim が ELF ではありません")
                    seen_elf = True
                if m.name == "weights/rl_macro_ultra_gen6.bytes":
                    seen_gen6 = True
        if not seen_elf:
            raise RuntimeError("アーカイブに gpusim/GpuSim が含まれていません")
        if gen6_info is not None and not seen_gen6:
            raise RuntimeError("アーカイブに weights/rl_macro_ultra_gen6.bytes が含まれていません")

        for exe_p, before_fp in win_exes_before.items():
            after_fp = (sha256_file(exe_p), os.path.getmtime(exe_p))
            if after_fp != before_fp:
                raise RuntimeError(f"保護対象 GpuSim.exe に意図しない変化を検出しました: {exe_p}")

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
