#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""難易度 0 専用・ローカル総合バランスデータ収集＆レポート生成スクリプト。

CPU 正本ワーカー (`DiceBoundHeadless.exe`) を子プロセス並列で駆動し、難易度 0 の
バランス調整に必要な全データ (`summary.json` / `runs.csv` / `tiers_*.csv` / `balance_report.md`)
を一括収集・集計・出力する。任意で `--gpu-sim <alt_GpuSim.exe>` を渡すと
`GpuSim --diag-balance` の結果も併録する。

依存: Python 3.12 標準ライブラリ + numpy のみ (pandas / matplotlib 不要)。
"""
from __future__ import annotations

import argparse
import collections
import csv
import datetime
import hashlib
import json
import math
import os
import re
import shutil
import struct
import subprocess
import sys
import time
from typing import Any

import numpy as np

MIN_ALLOWED_SEED = 4_000_000
DEFAULT_SEED0 = 150_000_000
Z_95 = 1.959963984540054

EXPECTED_4HEAD_BYTES = 1_592_456
UMAC_FLOATS = 68097
UATT_FLOATS = 193793
UMAC_BYTES = 24 + UMAC_FLOATS * 4
UWIR_BYTES = 32 + UMAC_FLOATS * 4
UNAV_BYTES = 32 + UMAC_FLOATS * 4
UATT_BYTES = 32 + UATT_FLOATS * 4

# AxisRules.Ranked の正本順序 (金は含まない)
RANKED_AXES = ["会心", "出血", "毒", "臨界", "充電", "シールド", "山札", "援護"]
STARTING_DIE_ID = "角の取れた賽"

# ItemSystem.PassiveSkills.DeathCause の番号対応
DEATH_CAUSE_NAMES = {
    0: "Normal",
    1: "Judgment",
    2: "Reflect",
    3: "Burst",
    4: "Chip",
    5: "SuddenDeath",
    6: "Other",
    7: "MassiveBleed",
    8: "Rift",
    9: "Erosion",
}

BOT_WIRING_SKILL = {
    "naive": 0,
    "optimal": 1,
    "super": 2,
    "ultra": 4,
    "super_v2": 5,
    "optimal_v2": 6,
}

# TerminalDiag.Width = 26 の列添字 (CombatSystem.TerminalDiag と同一)
TD_WIDTH = 26
TD_DECK_FIGHTS = 0
TD_ON_BOARD = 1
TD_FIRED = 2
TD_KILL_BONUS = 3
TD_DRAWN = 8
TD_STOPPED = 9
TD_NOT_PLUGGED = 10
TD_PLUG_NOFIRE = 11
TD_OFFERED = 12
TD_TAKEN = 16
TD_ALL_PASSED = 20
TD_RUNS_IN_DECK = 21
TD_END_COPIES = 22
TD_REM_SHOP = 23
TD_REM_REST = 24
TD_LEFT_RUN = 25
TD_SCENES = ["通常", "エリート", "ボス", "店"]

# MapSystem.TileType
TILE_REST = 3
TILE_SHOP = 5

# 層別到達者あたり死亡率目標 (GAME.md §13-5)
FLOOR_TARGETS = {
    1: (0.00, 0.01),
    3: (0.12, 0.15),
    5: (0.20, 0.25),
    6: (0.25, 0.30),
    7: (0.45, 0.50),
}

# SkillDiag.ByFloorKind 添字対応 (7F_vesca は深さ 7/8 両方を合算)
HP0_STAGE_MAP: dict[str, tuple[tuple[int, tuple[int, ...]], ...]] = {
    "1F_road": ((1, (0, 1)),),
    "1F_boss": ((1, (2,)),),
    "2F": ((2, (0, 1)),),
    "3F_road": ((3, (0, 1)),),
    "3F_boss": ((3, (2,)),),
    "4F": ((4, (0, 1)),),
    "5F_road": ((5, (0, 1)),),
    "5F_boss": ((5, (2,)),),
    "6F_road": ((6, (0, 1)),),
    "6F_boss": ((6, (2,)),),
    "7F_vesca": ((7, (0, 1, 2)), (8, (0, 1, 2))),
}

PROTECTED_REL_DIRS = (
    os.path.join("Captures", "rl", "gpu", "sim_neon"),
    os.path.join("Captures", "rl", "gpu", "sim"),
    os.path.join("Captures", "rl", "gpu", "sim_turbo", "bin", "Release", "net8.0"),
    os.path.join("Captures", "rl", "gpu", "sim_turbo", "src"),
    os.path.join("docs", "thesis"),
    os.path.join("Captures", "gui_slop"),
    "Assets",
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


def assert_not_protected(path: str, roots: list[str]) -> None:
    for root in roots:
        if not root:
            continue
        for rel in PROTECTED_REL_DIRS:
            prot = os.path.join(root, rel)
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


def get_git_info(repo_root: str) -> tuple[str, bool]:
    commit = "unknown"
    dirty = False
    try:
        r = subprocess.run(
            ["git", "rev-parse", "--short=12", "HEAD"],
            cwd=repo_root,
            capture_output=True,
            text=True,
            timeout=10,
        )
        if r.returncode == 0:
            commit = r.stdout.strip()
        s = subprocess.run(
            ["git", "status", "--porcelain"],
            cwd=repo_root,
            capture_output=True,
            text=True,
            timeout=10,
        )
        if s.returncode == 0 and s.stdout.strip():
            dirty = True
    except Exception:
        pass
    return commit, dirty


def inspect_weights_header(path: str) -> dict[str, Any]:
    raw = open(path, "rb").read()
    info: dict[str, Any] = {
        "path": os.path.abspath(path),
        "bytes": len(raw),
        "sha256": hashlib.sha256(raw).hexdigest(),
        "is_4head": False,
        "uatt_flags": None,
        "wire_scope": None,
        "nav_scope": None,
    }
    if len(raw) < UMAC_BYTES or raw[:4] != b"UMAC":
        raise ValueError(f"不正な重みヘッダ (UMAC で始まっていません): {path} ({len(raw)} B)")
    off = UMAC_BYTES
    seen = {"UMAC"}
    while off + 32 <= len(raw):
        tag = raw[off : off + 4]
        if tag == b"UWIR" and off + UWIR_BYTES <= len(raw):
            _, _, sc, _, _, _, _, _ = struct.unpack_from("<4s7i", raw, off)
            info["wire_scope"] = int(sc)
            seen.add("UWIR")
            off += UWIR_BYTES
        elif tag == b"UNAV" and off + UNAV_BYTES <= len(raw):
            _, _, sc, _, _, _, _, _ = struct.unpack_from("<4s7i", raw, off)
            info["nav_scope"] = int(sc)
            seen.add("UNAV")
            off += UNAV_BYTES
        elif tag == b"UATT" and off + UATT_BYTES <= len(raw):
            _, _, fl, _, _, _, _, _ = struct.unpack_from("<4s7i", raw, off)
            info["uatt_flags"] = int(fl)
            seen.add("UATT")
            off += UATT_BYTES
        else:
            break
    info["is_4head"] = seen == {"UMAC", "UWIR", "UNAV", "UATT"} and len(raw) == EXPECTED_4HEAD_BYTES
    return info


def wilson_ci(wins: int, n: int, z: float = Z_95) -> tuple[float, float]:
    if n <= 0:
        return 0.0, 0.0
    p = wins / float(n)
    z2 = z * z
    denom = 1.0 + z2 / n
    center = (p + z2 / (2.0 * n)) / denom
    half = (z / denom) * math.sqrt(max(0.0, (p * (1.0 - p) + z2 / (4.0 * n)) / n))
    return max(0.0, center - half), min(1.0, center + half)


def classify_loss_fight(f: dict[str, Any]) -> str:
    m = max(1, int(f.get("maxHp", 1) or 1))
    start = float(f.get("hpBefore", 0)) / m
    emax = max(1, int(f.get("enemyMaxHp", 1) or 1))
    left = 1.0 - min(1.0, float(f.get("dealt", 0)) / emax)
    if start < 0.4:
        return "持ち込み"
    if start >= 0.6 and int(f.get("turns", 0)) <= 4:
        return "瞬殺"
    if left < 0.25:
        return "接戦"
    if left >= 0.5:
        return "火力不足"
    return "消耗"


def classify_death_stage(r: dict[str, Any]) -> tuple[str, int]:
    bs = int(r.get("bandScore", -1))
    if bs < 0:
        return "invalid", -1
    if bs >= 11:
        return "clear", 8
    df = int(r.get("deathFloor", 0))
    boss = bool(r.get("deathInBossFight", False))
    if bs <= 1:
        if df == 2:
            return "2F", 2
        if df == 1 and boss:
            return "1F_boss", 1
        return "1F_road", 1
    if bs == 2:
        return "3F_road", 3
    if bs == 3:
        return "3F_boss", 3
    if bs in (4, 5):
        return "4F", 4
    if bs == 6:
        return "5F_road", 5
    if bs == 7:
        return "5F_boss", 5
    if bs == 8:
        return "5F_no_key", 5
    if bs == 9:
        return ("6F_boss" if boss else "6F_road"), 6
    if bs == 10:
        if df == 0:
            return "6F_no_truth", 6
        return "7F_vesca", 7
    return "invalid", -1


def parse_terminal_catalog(repo_root: str) -> dict[str, dict[str, Any]]:
    path = os.path.join(repo_root, "Assets", "Scripts", "CombatSystem", "TerminalCards.cs")
    if not os.path.isfile(path):
        return {}
    src = open(path, encoding="utf-8-sig").read()

    id_map: dict[str, str] = {}
    m_ids = re.search(r"public static class TerminalIds\s*\{(.*?)\n\s*\}", src, re.S)
    if m_ids:
        for const_name, jp_name in re.findall(r"(\w+)\s*=\s*\"([^\"]+)\"", m_ids.group(1)):
            if const_name != "UpgradeMark":
                id_map[const_name] = jp_name

    kind_map = {"A": "Attack", "B": "Block", "C": "Charge", "S": "Support"}
    axis_alias = {
        "ax": "会心",
        "ab": "出血",
        "ap": "毒",
        "ah": "臨界",
        "ac": "充電",
        "asx": "シールド",
        "ItemSystem.PassiveSkills.AxisRules.Deck": "山札",
        "ItemSystem.PassiveSkills.AxisRules.Support": "援護",
        "ItemSystem.PassiveSkills.AxisRules.Role": "援護",
    }

    catalog: dict[str, dict[str, Any]] = {}
    m_base = re.search(r"private static List<TerminalDef> BuildBase\(\)\s*\{(.*?)\n\s*\}", src, re.S)
    if m_base:
        body = m_base.group(1)
        # perm 変数 (千刃) を先読み
        perm_line = ""
        for ln in body.splitlines():
            s = ln.strip()
            if s.startswith("var perm ="):
                perm_line = s
                continue
            if "TerminalIds." not in s and "Rare(perm)" not in s:
                continue
            if s.startswith("//"):
                continue
            work = s.replace("Rare(perm)", f"Rare({perm_line})") if "Rare(perm)" in s else s
            m_d = re.search(r"D\(TerminalIds\.(\w+)\s*,\s*([ABCS])\s*,", work)
            if not m_d:
                continue
            cname, kcode = m_d.group(1), m_d.group(2)
            tid = id_map.get(cname)
            if not tid:
                continue
            is_basic = ("Basic(" in work) or ("ClockDef(" in work)
            is_rare = "Rare(" in work
            is_perm = ("Perm(" in work) or ("ClockDef(" in work)
            is_disp = ("Once(" in work) or ("RunOnce(" in work)
            axis_val = ""
            for akey, aval in axis_alias.items():
                if re.search(rf",\s*{re.escape(akey)}\s*\)", work):
                    axis_val = aval
                    break
            tag = "常設" if is_perm else ("使い捨て" if is_disp else "通常")
            rarity = "Basic" if is_basic else ("Rare" if is_rare else "Common")
            catalog[tid] = {
                "id": tid,
                "rarity": rarity,
                "kind": kind_map.get(kcode, kcode),
                "tag": tag,
                "axis": axis_val,
                "basic": is_basic,
            }
    return catalog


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


def newest_source_mtime(roots: list[str], exts: tuple[str, ...] = (".cs", ".csproj")) -> tuple[float, str]:
    """指定ディレクトリ配下 (bin/obj/work を除く) の最新ソース更新時刻とパスを返す。"""
    skip_dirs = {"bin", "obj", "work", ".git", "Library", "Temp"}
    best_m = 0.0
    best_p = ""
    for root in roots:
        if not root:
            continue
        if os.path.isfile(root):
            m = os.path.getmtime(root)
            if m > best_m:
                best_m, best_p = m, root
            continue
        if not os.path.isdir(root):
            continue
        for dp, dns, fns in os.walk(root):
            dns[:] = [d for d in dns if d not in skip_dirs and not d.startswith("obj_") and not d.startswith("bin_")]
            for fn in fns:
                if fn.lower().endswith(exts):
                    fp = os.path.join(dp, fn)
                    try:
                        m = os.path.getmtime(fp)
                        if m > best_m:
                            best_m, best_p = m, fp
                    except OSError:
                        pass
    return best_m, best_p


def build_headless_isolated(
    dotnet_bin: str,
    csproj: str,
    repo_root: str,
    stage_dir: str,
    protected_roots: list[str],
    reason: str,
) -> tuple[str, str]:
    """Tools/headless/bin を上書きせず隔離一時出力先へ DiceBoundHeadless をビルドする ([M3])。"""
    if not os.path.isfile(csproj):
        raise FileNotFoundError(f"DiceBoundHeadless.csproj が見つかりません: {csproj}")
    build_out = os.path.join(stage_dir, "_build_out")
    build_obj = os.path.join(stage_dir, "_build_obj")
    assert_not_protected(build_out, protected_roots)
    assert_not_protected(build_obj, protected_roots)
    print(f"[headless] {reason} -> 隔離出力先へビルド中 ({build_out})...")
    subprocess.run(
        [
            dotnet_bin, "build", csproj, "-c", "Release", "-v", "q", "--nologo",
            f"-p:GameRoot={repo_root}{os.sep}",
            f"-p:BaseIntermediateOutputPath={build_obj}{os.sep}",
            f"-p:BaseOutputPath={build_out}{os.sep}",
            "-o", build_out,
        ],
        cwd=repo_root,
        check=True,
    )
    exe_name = "DiceBoundHeadless.exe" if os.name == "nt" else "DiceBoundHeadless"
    return build_out, os.path.join(build_out, exe_name)


def stage_headless_runtime(
    repo_root: str,
    common_root: str | None,
    stage_dir: str,
    headless_exe_arg: str,
    rebuild_headless: bool,
    weights_arg: str,
    learning_dir: str | None,
    protected_roots: list[str],
    enemies_json_arg: str = "",
) -> tuple[str, dict[str, Any] | None]:
    """隔離ディレクトリへ DiceBoundHeadless 実行環境を組み立てる (保護領域・既存 bin 非改変・mtime 鮮度検査付き)。"""
    assert_not_protected(stage_dir, protected_roots)
    if os.path.exists(stage_dir):
        shutil.rmtree(stage_dir)
    os.makedirs(stage_dir, exist_ok=True)

    csproj = os.path.join(repo_root, "Tools", "headless", "DiceBoundHeadless.csproj")
    default_bin_dir = os.path.join(repo_root, "Tools", "headless", "bin", "Release", "net8.0")
    default_exe = os.path.join(default_bin_dir, "DiceBoundHeadless.exe")
    dotnet_bin = (
        r"C:\Program Files\dotnet\dotnet.exe"
        if os.path.isfile(r"C:\Program Files\dotnet\dotnet.exe")
        else "dotnet"
    )
    src_mtime, src_newest = newest_source_mtime(
        [os.path.join(repo_root, "Assets", "Scripts"), os.path.join(repo_root, "Tools", "headless")]
    )

    if headless_exe_arg:
        src_exe = os.path.abspath(headless_exe_arg)
        if not os.path.isfile(src_exe):
            raise FileNotFoundError(f"--headless-exe が見つかりません: {src_exe}")
        exe_mtime = os.path.getmtime(src_exe)
        if src_mtime > exe_mtime + 1e-3:
            print(
                f"[WARN] 指定 --headless-exe ({src_exe}) は最新 C# ソース "
                f"({os.path.relpath(src_newest, repo_root)}) より古いため鮮度不整合の恐れがあります。"
            )
        src_bin_dir = os.path.dirname(src_exe)
    elif rebuild_headless:
        src_bin_dir, src_exe = build_headless_isolated(
            dotnet_bin, csproj, repo_root, stage_dir, protected_roots,
            "--rebuild-headless 指定",
        )
    elif os.path.isfile(default_exe):
        exe_mtime = os.path.getmtime(default_exe)
        if src_mtime > exe_mtime + 1e-3:
            src_bin_dir, src_exe = build_headless_isolated(
                dotnet_bin, csproj, repo_root, stage_dir, protected_roots,
                f"既存 DiceBoundHeadless.exe が最新 C# ソース ({os.path.relpath(src_newest, repo_root)}) より古いため自動再ビルド",
            )
        else:
            src_bin_dir = default_bin_dir
            src_exe = default_exe
    else:
        src_bin_dir, src_exe = build_headless_isolated(
            dotnet_bin, csproj, repo_root, stage_dir, protected_roots,
            "DiceBoundHeadless.exe 未ビルドのため自動ビルド",
        )

    runtime_dir = os.path.join(stage_dir, "runtime")
    os.makedirs(os.path.join(runtime_dir, "Data"), exist_ok=True)
    os.makedirs(os.path.join(runtime_dir, "Resources", "Events"), exist_ok=True)

    # 実行バイナリ本体のみコピー
    for fn in os.listdir(src_bin_dir):
        fp = os.path.join(src_bin_dir, fn)
        if os.path.isfile(fp):
            shutil.copy2(fp, os.path.join(runtime_dir, fn))

    # 最新 Assets から正本データを常に上書き同期 (任意で --enemies-json を非破壊差し替え)
    items_src = os.path.join(repo_root, "Assets", "Data", "InventorySystem", "items.json")
    enemies_src = os.path.abspath(enemies_json_arg) if enemies_json_arg else os.path.join(repo_root, "Assets", "Resources", "enemies.json")
    if not os.path.isfile(enemies_src):
        raise FileNotFoundError(f"enemies.json が見つかりません: {enemies_src}")
    meta_src = os.path.join(repo_root, "Assets", "Resources", "meta_board_panels.json")
    events_src = os.path.join(repo_root, "Assets", "Resources", "Events")
    shutil.copy2(items_src, os.path.join(runtime_dir, "Data", "items.json"))
    shutil.copy2(enemies_src, os.path.join(runtime_dir, "Resources", "enemies.json"))
    shutil.copy2(meta_src, os.path.join(runtime_dir, "Resources", "meta_board_panels.json"))
    for fn in os.listdir(events_src):
        if fn.endswith(".txt"):
            shutil.copy2(os.path.join(events_src, fn), os.path.join(runtime_dir, "Resources", "Events", fn))

    # Ultra 重みの配置とヘッダ検査
    weights_info: dict[str, Any] | None = None
    if weights_arg:
        wpath = os.path.abspath(weights_arg)
        if not os.path.isfile(wpath):
            raise FileNotFoundError(f"--weights が見つかりません: {wpath}")
        weights_info = inspect_weights_header(wpath)
        shutil.copy2(wpath, os.path.join(runtime_dir, "Resources", "rl_macro_ultra_max.bytes"))
        shutil.copy2(wpath, os.path.join(runtime_dir, "Resources", "rl_macro_ultra_d0.bytes"))
    else:
        res_dir = os.path.join(repo_root, "Assets", "Resources")
        copied_w = []
        for fn in sorted(os.listdir(res_dir)):
            if fn.startswith("rl_macro_ultra_") and fn.endswith(".bytes"):
                shutil.copy2(os.path.join(res_dir, fn), os.path.join(runtime_dir, "Resources", fn))
                copied_w.append(fn)
        active_w = os.path.join(res_dir, "rl_macro_ultra_d0.bytes")
        if not os.path.isfile(active_w):
            active_w = os.path.join(res_dir, "rl_macro_ultra_max.bytes")
        if os.path.isfile(active_w):
            weights_info = inspect_weights_header(active_w)

    # 学習データ (band_0 ITT: 大容量 regression_runs.csv / *.preITT を除外して最小限コピー)
    if learning_dir:
        dst_learn = os.path.join(runtime_dir, "AutoRunLogs", "learning", "buffOn_debuffOff")
        os.makedirs(dst_learn, exist_ok=True)
        for fn in ESSENTIAL_LEARNING_FILES:
            sp = os.path.join(learning_dir, fn)
            if os.path.isfile(sp):
                shutil.copy2(sp, os.path.join(dst_learn, fn))
        boss_tuning = os.path.join(os.path.dirname(learning_dir), "boss_tuning.json")
        if os.path.isfile(boss_tuning):
            shutil.copy2(boss_tuning, os.path.join(runtime_dir, "AutoRunLogs", "learning", "boss_tuning.json"))

    staged_exe = os.path.join(runtime_dir, os.path.basename(src_exe))
    if not os.path.isfile(staged_exe):
        raise FileNotFoundError(f"ステージ済み DiceBoundHeadless.exe が見つかりません: {staged_exe}")
    return staged_exe, weights_info


def build_base_config(
    bot: str,
    use_custom_weights: bool,
    extra_cfg: list[tuple[str, str]] | None = None,
) -> tuple[list[str], list[str]]:
    cfg = [
        ("masterSeed", "0000000000000000"),
        ("challengeCardDifficulty", "0"),
        ("challengeScoreTarget", "0"),
        ("enableAllDebuffs", "False"),
        ("metaBuffMode", "1"),          # Standard (Balanced)
        ("metaBuildAxis", "0"),
        ("sweepAllMetaAxes", "False"),
        ("metaRankSpec", ""),
        ("itemPickMode", "1"),          # TierBased
        ("wiringSkill", str(BOT_WIRING_SKILL[bot])),
        ("ultraProfile", "8" if use_custom_weights else "0"),  # ForceMax or Max (d0 -> max)
        ("shieldAbsorbsUnmitigable", "True"),
        ("lockWeaponFamily", "True"),
        ("useIttBeta", "True"),
        ("robberyBlocksShops", "False"),
        ("robberySurcharge", "0"),
        ("robberyFinalShopOnly", "False"),
        ("robberyProvisionCost", "-1"),
        ("bossTraceFloor", "0"),
        ("gateBotPaysBlood", "True"),
        ("gateBotPaysRelics", "True"),
        ("gateBotPaysTransfer", "True"),
        ("rawTierRatio", "0.5"),
        ("suppressFacePartOffers", "False"),
        ("fightTraceRuns", "0"),
        ("suppressEvents", "False"),
        ("measureNoExplore", "True"),
        ("freeNavScout", "False"),
        ("navLearnedDanger", "False"),
        ("botLearningBandOverride", "0"),
        ("ashKingBeatenEver", "True"),
        ("runWatchdogSeconds", "0"),
    ]
    if extra_cfg:
        cfg.extend(extra_cfg)
    return [k for k, _ in cfg], [v for _, v in cfg]


def read_chunk_progress(progress_path: str, response_path: str, size: int) -> int:
    if os.path.isfile(response_path):
        return size
    if not os.path.isfile(progress_path):
        return 0
    try:
        with open(progress_path, encoding="utf-8", errors="replace") as f:
            for ln in f:
                if ln.startswith("completed="):
                    return min(size, max(0, int(ln.split("=", 1)[1].strip())))
    except Exception:
        pass
    return 0


def run_parallel_headless(
    exe_path: str,
    chunks_dir: str,
    runs: int,
    seed0: int,
    workers: int,
    label: str,
    bot: str,
    use_custom_weights: bool,
    extra_cfg: list[tuple[str, str]] | None = None,
) -> tuple[list[dict[str, Any]], list[dict[str, Any]], float]:
    n_chunks = max(1, min(workers, runs))
    base_sz = runs // n_chunks
    extra = runs % n_chunks
    ck, cv = build_base_config(bot, use_custom_weights, extra_cfg=extra_cfg)
    fp = sha256_file(exe_path)[:16]

    slots = []
    offset = 0
    for c in range(n_chunks):
        sz = base_sz + (1 if c < extra else 0)
        if sz <= 0:
            continue
        cdir = os.path.join(chunks_dir, f"c{c:02d}")
        os.makedirs(cdir, exist_ok=True)
        job_path = os.path.join(cdir, "job.json")
        resp_path = os.path.join(cdir, "response.json")
        prog_path = os.path.join(cdir, "progress.txt")
        learn_path = os.path.join(cdir, "learn_runs.json")
        log_path = os.path.join(cdir, "worker.log")
        console_path = os.path.join(cdir, "console.log")
        job = {
            "label": label,
            "focusTrack": "",
            "rankSpec": "",
            "focusRank": 0,
            "runs": sz,
            "seedStart": seed0 + offset,
            "configKeys": ck,
            "configValues": cv,
            "responsePath": resp_path,
            "progressPath": prog_path,
            "outputRoot": os.path.join(cdir, "AutoRunLogs"),
            "buildFingerprint": fp,
            "learnRunsPath": learn_path,
        }
        with open(job_path, "w", encoding="utf-8", newline="\n") as jf:
            json.dump(job, jf, ensure_ascii=False, indent=2)
        slots.append({
            "idx": c,
            "size": sz,
            "seed_start": seed0 + offset,
            "job": job_path,
            "resp": resp_path,
            "prog": prog_path,
            "learn": learn_path,
            "log": log_path,
            "console": console_path,
        })
        offset += sz

    env = os.environ.copy()
    env["DOTNET_GCgen0size"] = "0x4000000"

    t0 = time.time()
    pending = list(slots)
    running: list[tuple[subprocess.Popen, dict[str, Any], Any]] = []
    last_log = t0
    print(f"[collect] 起動: {runs:,} ラン (seed {seed0}..{seed0 + runs - 1}) / bot={bot} / {len(slots)} チャンク (並列 {workers})")

    try:
        while pending or running:
            while pending and len(running) < workers:
                sl = pending.pop(0)
                lf = open(sl["console"], "w", encoding="utf-8", errors="replace")
                p = subprocess.Popen(
                    [exe_path, "-batchmode", "-nographics", "-logFile", sl["log"], "--rank-margin-job", sl["job"]],
                    stdout=lf,
                    stderr=subprocess.STDOUT,
                    cwd=os.path.dirname(exe_path),
                    env=env,
                )
                running.append((p, sl, lf))
            time.sleep(0.4)
            still = []
            for p, sl, lf in running:
                if p.poll() is None:
                    still.append((p, sl, lf))
                else:
                    lf.close()
                    if p.returncode != 0:
                        tails = []
                        for lp in (sl["console"], sl["log"]):
                            if os.path.isfile(lp):
                                txt = open(lp, encoding="utf-8", errors="replace").read().splitlines()[-20:]
                                if txt:
                                    tails.append(f"--- {os.path.basename(lp)} ---\n" + "\n".join(txt))
                        raise RuntimeError(
                            f"ワーカー c{sl['idx']:02d} (seed {sl['seed_start']}+) 異常終了 rc={p.returncode}\n"
                            + "\n".join(tails)
                        )
            running = still
            now = time.time()
            if now - last_log >= 10.0 or not (pending or running):
                last_log = now
                done_n = sum(read_chunk_progress(s["prog"], s["resp"], s["size"]) for s in slots)
                el = max(1e-6, now - t0)
                print(f"  [{el:6.1f}s] {done_n:,}/{runs:,} ラン ({100.0 * done_n / runs:5.1f}%) | {done_n / el:6.1f} ラン/秒")
    finally:
        for p, _, lf in running:
            try:
                if p.poll() is None:
                    p.kill()
                    p.wait(timeout=5)
            except Exception:
                pass
            try:
                lf.close()
            except Exception:
                pass

    elapsed = time.time() - t0
    responses: list[dict[str, Any]] = []
    all_runs: list[dict[str, Any]] = []
    for sl in slots:
        if not os.path.isfile(sl["resp"]):
            raise RuntimeError(f"response.json が生成されていません: {sl['resp']}")
        if not os.path.isfile(sl["learn"]):
            raise RuntimeError(f"learn_runs.json が生成されていません: {sl['learn']}")
        resp = json.load(open(sl["resp"], encoding="utf-8-sig"))
        if not resp.get("completedNormally", False):
            raise RuntimeError(f"ワーカー失敗 c{sl['idx']:02d}: {resp.get('failureCode')}")
        responses.append(resp)
        lr = json.load(open(sl["learn"], encoding="utf-8-sig"))
        rows = lr["runs"] if isinstance(lr, dict) and "runs" in lr else lr
        all_runs.extend(rows)

    all_runs.sort(key=lambda x: int(x.get("index", 0)))
    return responses, all_runs, elapsed


def run_optional_gpu_diag(
    gpu_sim_exe: str,
    repo_root: str,
    out_dir: str,
    runs: int,
    seed0: int,
    bot: str,
    weights_path: str | None,
    learning_dir: str | None,
    protected_roots: list[str],
) -> dict[str, Any] | None:
    # [M3] --bot naive / optimal は GpuSim に該当 BOT が存在しないため super 混入を防ぎ CPU フォールバックする
    if bot not in ("super", "ultra"):
        print(
            f"[gpu-sim] --bot {bot} は GpuSim 非対応 (super/ultra のみ) のため GPU カード診断をスキップし、"
            "CPU 正本集計にフォールバックします (異種 BOT 混入防止)。"
        )
        return None

    out_md = os.path.join(out_dir, "gpu_diag_balance.md")
    work_dir = os.path.join(out_dir, "_gpu_diag_work")
    gpu_data_dir = os.path.join(work_dir, "data")
    gpu_rt_dir = os.path.join(work_dir, "runtime")
    for p in (out_md, work_dir, gpu_data_dir, gpu_rt_dir):
        assert_not_protected(p, protected_roots)
    if os.path.exists(work_dir):
        shutil.rmtree(work_dir)
    os.makedirs(gpu_data_dir, exist_ok=True)
    os.makedirs(gpu_rt_dir, exist_ok=True)

    # [M3] GPUSIM_DATA 未設定による親ワークスペース保護パスへのフォールバック読み書きを完全に防止
    if learning_dir and os.path.isdir(learning_dir):
        dst_learn = os.path.join(gpu_data_dir, "AutoRunLogs", "learning", "buffOn_debuffOff")
        os.makedirs(dst_learn, exist_ok=True)
        for fn in ESSENTIAL_LEARNING_FILES:
            sp = os.path.join(learning_dir, fn)
            if os.path.isfile(sp):
                shutil.copy2(sp, os.path.join(dst_learn, fn))
        boss_tuning = os.path.join(os.path.dirname(learning_dir), "boss_tuning.json")
        if os.path.isfile(boss_tuning):
            shutil.copy2(boss_tuning, os.path.join(gpu_data_dir, "AutoRunLogs", "learning", "boss_tuning.json"))

    # [M3] GpuSim バイナリ鮮度検査 + 古い場合は隔離出力先へ自動再ビルド (保護パス非改変)
    sim_turbo_dir = os.path.join(repo_root, "Captures", "rl", "gpu", "sim_turbo")
    sim_csproj = os.path.join(sim_turbo_dir, "GpuSim.csproj")
    src_mtime, src_newest = newest_source_mtime(
        [
            os.path.join(repo_root, "Assets", "Scripts"),
            os.path.join(sim_turbo_dir, "src"),
            sim_csproj,
        ]
    )
    dotnet_bin = (
        r"C:\Program Files\dotnet\dotnet.exe"
        if os.path.isfile(r"C:\Program Files\dotnet\dotnet.exe")
        else "dotnet"
    )

    need_build = gpu_sim_exe.strip().lower() == "auto"
    src_exe = "" if need_build else os.path.abspath(gpu_sim_exe)
    if not need_build:
        if not os.path.isfile(src_exe):
            raise FileNotFoundError(f"--gpu-sim が見つかりません: {src_exe}")
        if src_mtime > os.path.getmtime(src_exe) + 1e-3:
            if os.path.isfile(sim_csproj):
                print(
                    f"[gpu-sim] 指定バイナリ ({src_exe}) が最新ソース "
                    f"({os.path.relpath(src_newest, repo_root)}) より古いため、隔離先へ再ビルドします..."
                )
                need_build = True
            else:
                print(
                    f"[WARN] 指定 --gpu-sim ({src_exe}) は最新ソース "
                    f"({os.path.relpath(src_newest, repo_root)}) より古いため鮮度不整合の恐れがあります。"
                )

    if need_build:
        if not os.path.isfile(sim_csproj):
            raise FileNotFoundError(f"GpuSim.csproj が見つかりません: {sim_csproj}")
        gpu_obj = os.path.join(work_dir, "_gpu_obj")
        gpu_bin = os.path.join(work_dir, "_gpu_bin")
        assert_not_protected(gpu_obj, protected_roots)
        assert_not_protected(gpu_bin, protected_roots)
        subprocess.run(
            [
                dotnet_bin, "build", sim_csproj, "-c", "Release", "-v", "q", "--nologo",
                "-p:NoRl=true",
                f"-p:GameRoot={repo_root}{os.sep}",
                f"-p:BaseIntermediateOutputPath={gpu_obj}{os.sep}",
                f"-p:BaseOutputPath={gpu_bin}{os.sep}",
                "-o", gpu_rt_dir,
            ],
            cwd=sim_turbo_dir,
            check=True,
        )
        exe = os.path.join(gpu_rt_dir, "GpuSim.exe" if os.name == "nt" else "GpuSim")
    else:
        src_dir = os.path.dirname(src_exe)
        for fn in os.listdir(src_dir):
            fp = os.path.join(src_dir, fn)
            if os.path.isfile(fp):
                shutil.copy2(fp, os.path.join(gpu_rt_dir, fn))
        exe = os.path.join(gpu_rt_dir, os.path.basename(src_exe))

    # 最新 Assets データを隔離ランタイムへ常に同期
    os.makedirs(os.path.join(gpu_rt_dir, "Data"), exist_ok=True)
    os.makedirs(os.path.join(gpu_rt_dir, "Resources", "Events"), exist_ok=True)
    shutil.copy2(
        os.path.join(repo_root, "Assets", "Data", "InventorySystem", "items.json"),
        os.path.join(gpu_rt_dir, "Data", "items.json"),
    )
    shutil.copy2(
        os.path.join(repo_root, "Assets", "Resources", "enemies.json"),
        os.path.join(gpu_rt_dir, "Resources", "enemies.json"),
    )
    shutil.copy2(
        os.path.join(repo_root, "Assets", "Resources", "meta_board_panels.json"),
        os.path.join(gpu_rt_dir, "Resources", "meta_board_panels.json"),
    )
    ev_src = os.path.join(repo_root, "Assets", "Resources", "Events")
    for fn in os.listdir(ev_src):
        if fn.endswith(".txt"):
            shutil.copy2(os.path.join(ev_src, fn), os.path.join(gpu_rt_dir, "Resources", "Events", fn))

    gpu_bot = bot
    cmd = [
        exe, "--diag-balance", str(runs),
        "--seed0", str(seed0),
        "--bot", gpu_bot,
        "--retry-lost", "0",
        "--retry-wave2", "0",
        "--out", out_md,
    ]
    if weights_path and gpu_bot == "ultra":
        cmd.extend(["--weights", os.path.abspath(weights_path)])

    env = os.environ.copy()
    env["GPUSIM_DATA"] = gpu_data_dir
    env["GPUSIM_WORK"] = work_dir

    print(f"[gpu-sim] 追加診断実行中: {' '.join(cmd)}")
    subprocess.run(cmd, env=env, check=True)
    parsed = parse_gpu_diag_md(out_md)
    parsed["report_path"] = out_md
    return parsed


def parse_gpu_diag_md(md_path: str) -> dict[str, Any]:
    out: dict[str, Any] = {"card_stats": {}, "deck_summary": "", "held_on_death_lines": []}
    if not os.path.isfile(md_path):
        return out
    lines = open(md_path, encoding="utf-8", errors="replace").read().splitlines()
    sec = ""
    for ln in lines:
        if ln.startswith("## "):
            sec = ln
            continue
        if "端子カード診断" in sec and ln.startswith("| 〈"):
            parts = [p.strip() for p in ln.strip("|").split("|")]
            # Top 15: | 〈name〉 | rar | tag | own% | copies | wr% | **lift pp** |
            # Bottom 12: | 〈name〉 | rar | tag | n | own% | wr% |
            name = parts[0].strip("〈〉")
            if len(parts) >= 7:
                try:
                    own_pct = float(parts[3].rstrip("%"))
                    wr_pct = float(parts[5].rstrip("%"))
                    lift_pp = float(parts[6].replace("*", "").replace("pp", "").strip())
                    out["card_stats"][name] = {
                        "own_rate": own_pct / 100.0,
                        "win_rate": wr_pct / 100.0,
                        "lift_pp": lift_pp,
                    }
                except ValueError:
                    pass
            elif len(parts) == 6 and name not in out["card_stats"]:
                try:
                    own_n = int(parts[3])
                    own_pct = float(parts[4].rstrip("%"))
                    wr_pct = float(parts[5].rstrip("%"))
                    out["card_stats"][name] = {
                        "own_runs": own_n,
                        "own_rate": own_pct / 100.0,
                        "win_rate": wr_pct / 100.0,
                    }
                except ValueError:
                    pass
        if "抱え落ち消耗品" in sec and (ln.startswith("  - ") or ln.startswith("| 〈")):
            out["held_on_death_lines"].append(ln)
    return out


def pick_final_weapon(r: dict[str, Any], items_by_id: dict[str, dict[str, Any]]) -> str:
    # 最後のボス戦 held の "装備:<weapon>" をタイブレーク参照しつつ、acquired 中の最高 tier 武器を最終装備とする
    # (AutoRunner.Tracking.cs がラン終了時の equippedWeaponId を必ず acquiredItemsEver へ union するため)
    boss_held_wep = ""
    for f in reversed(r.get("fights") or []):
        for h in f.get("held") or []:
            if isinstance(h, str) and h.startswith("装備:"):
                boss_held_wep = h[3:]
                break
        if boss_held_wep:
            break
    weps = [a for a in (r.get("acquired") or []) if items_by_id.get(a, {}).get("category") == "Weapon"]
    if not weps:
        return boss_held_wep
    # 竜閃は tier=None の LEGENDARY 特別武器として最高位扱い
    def wep_rank(w: str) -> tuple[int, int, str]:
        it = items_by_id.get(w, {})
        t = int(it.get("tier") or (5 if it.get("rarity") == "LEGENDARY" else 0))
        return (t, 1 if w == boss_held_wep else 0, w)

    weps.sort(key=wep_rank)
    return weps[-1]


def pick_final_dice(r: dict[str, Any], items_by_id: dict[str, dict[str, Any]]) -> str:
    rar_rank = {"BRONZE": 1, "SILVER": 2, "GOLD": 3, "LEGENDARY": 4}
    dice = [
        a for a in (r.get("acquired") or [])
        if items_by_id.get(a, {}).get("category") == "Dice" and a != STARTING_DIE_ID
    ]
    if not dice:
        return STARTING_DIE_ID
    dice.sort(key=lambda d: (rar_rank.get(items_by_id[d].get("rarity", ""), 0), d))
    return dice[-1]


def compute_primary_axis(acquired: set[str], items_by_id: dict[str, dict[str, Any]]) -> tuple[str, int]:
    counts = {ax: 0 for ax in RANKED_AXES}
    for iid in acquired:
        it = items_by_id.get(iid)
        if it and it.get("category") == "Passive":
            ax = it.get("axis")
            if ax in counts:
                counts[ax] += 1
    best_ax = "(軸なし)"
    best_cnt = 0
    for ax in RANKED_AXES:
        if counts[ax] > best_cnt:
            best_cnt = counts[ax]
            best_ax = ax
    return best_ax, best_cnt


def count_tile_visits(map_visit: list[int], target_tile: int) -> int:
    # 4 列ずつ: (深さ, TileType, 層にあった数, 踏んだ数)
    total = 0
    for i in range(0, len(map_visit) - 3, 4):
        if int(map_visit[i + 1]) == target_tile:
            total += int(map_visit[i + 3])
    return total


def last_snap_consumables(state_snaps: list[int]) -> tuple[int, int]:
    # 10 列ずつ: (kind, depth, hp, maxHp, passives, coins, heal, def, diceFaces, provision)
    if len(state_snaps) < 10:
        return 0, 0
    off = (len(state_snaps) // 10 - 1) * 10
    return int(state_snaps[off + 6]), int(state_snaps[off + 7])


def safe_mean(vals: list[float] | np.ndarray) -> float:
    if len(vals) == 0:
        return 0.0
    v = float(np.mean(vals))
    return 0.0 if (math.isnan(v) or math.isinf(v)) else v


def safe_pct(vals: list[float] | np.ndarray, q: float) -> float:
    if len(vals) == 0:
        return 0.0
    v = float(np.percentile(vals, q))
    return 0.0 if (math.isnan(v) or math.isinf(v)) else v


def aggregate_and_export(
    out_dir: str,
    repo_root: str,
    responses: list[dict[str, Any]],
    raw_runs: list[dict[str, Any]],
    elapsed: float,
    args: argparse.Namespace,
    weights_info: dict[str, Any] | None,
    learning_dir: str | None,
    gpu_diag: dict[str, Any] | None,
) -> dict[str, Any]:
    items_path = os.path.join(repo_root, "Assets", "Data", "InventorySystem", "items.json")
    enemies_path = os.path.join(repo_root, "Assets", "Resources", "enemies.json")
    items_list = json.load(open(items_path, encoding="utf-8-sig"))["items"]
    items_by_id = {it["id"]: it for it in items_list}
    enemies_list = json.load(open(enemies_path, encoding="utf-8-sig"))["enemies"]
    enemies_by_id = {en["id"]: en for en in enemies_list}
    term_catalog = parse_terminal_catalog(repo_root)

    # ── response.json 集計 ──
    resp_valid_sum = sum(int(r.get("valid", 0)) for r in responses)
    resp_clears_sum = sum(int(r.get("clears", 0)) for r in responses)
    torch_rev = sum(int(r.get("torchRevivals", 0)) for r in responses)
    last_stand_rev = sum(int(r.get("lastStandRevivals", 0)) for r in responses)
    fleuret_rev = sum(int(r.get("fleuretRevivals", 0)) for r in responses)
    rev_hp = sum(int(r.get("revivalHpRestored", 0)) for r in responses)
    reentry = sum(int(r.get("finishCombatReentry", 0)) for r in responses)
    robbery_att = sum(int(r.get("robberyAttempts", 0)) for r in responses)
    robbery_win = sum(int(r.get("robberyWins", 0)) for r in responses)
    robbery_loss = sum(int(r.get("robberyLosses", 0)) for r in responses)
    gate_reached = sum(int(r.get("gateReached", 0)) for r in responses)
    gate_blood = sum(int(r.get("gateBloodPaid", 0)) for r in responses)
    gate_relics = sum(int(r.get("gateRelicsPaid", 0)) for r in responses)
    gate_transfer = sum(int(r.get("gateTransferPaid", 0)) for r in responses)
    fallback_chunks = sum(1 for r in responses if r.get("learningFallback"))

    fk_sum = [0] * 270
    for r in responses:
        for i, v in enumerate(r.get("floorKind") or []):
            if i < len(fk_sum):
                fk_sum[i] += int(v)

    term_diag_sum: dict[str, list[float]] = {}
    term_scenes_sum = [0] * (len(TD_SCENES) * 2 + 1)
    for r in responses:
        tnames = r.get("termDiagNames") or []
        tvals = r.get("termDiag") or []
        if tnames:
            w = len(tvals) // len(tnames)
            for i, nm in enumerate(tnames):
                row = term_diag_sum.setdefault(nm, [0.0] * TD_WIDTH)
                for c in range(min(w, TD_WIDTH)):
                    row[c] += float(tvals[i * w + c])
        sc = r.get("termScenes") or []
        for i in range(min(len(sc), len(term_scenes_sum))):
            term_scenes_sum[i] += int(sc[i])

    # ── ラン単位データ展開 ──
    run_rows: list[dict[str, Any]] = []
    valid_runs: list[dict[str, Any]] = []

    item_offered: collections.Counter = collections.Counter()
    item_acq: collections.Counter = collections.Counter()
    item_wins: collections.Counter = collections.Counter()
    item_floor_sum: collections.defaultdict[str, float] = collections.defaultdict(float)

    wep_final_cnt: collections.Counter = collections.Counter()
    wep_final_wins: collections.Counter = collections.Counter()
    dice_final_cnt: collections.Counter = collections.Counter()
    dice_final_wins: collections.Counter = collections.Counter()

    axis_runs: collections.Counter = collections.Counter()
    axis_wins: collections.Counter = collections.Counter()
    stage_counts: collections.Counter = collections.Counter()
    loss_pattern_counts: collections.Counter = collections.Counter()
    death_cause_counts: collections.Counter = collections.Counter()

    enemy_encounters: collections.Counter = collections.Counter()
    enemy_kills: collections.Counter = collections.Counter()
    enemy_turns_sum: collections.defaultdict[str, float] = collections.defaultdict(float)
    enemy_win_cnt: collections.Counter = collections.Counter()
    enemy_win_hplost_sum: collections.defaultdict[str, float] = collections.defaultdict(float)
    enemy_lose_starthp_sum: collections.defaultdict[str, float] = collections.defaultdict(float)
    enemy_loss_patterns: collections.defaultdict[str, collections.Counter] = collections.defaultdict(collections.Counter)
    enemy_is_boss: dict[str, bool] = {}

    for r in raw_runs:
        seed = int(r.get("index", 0))
        bs = int(r.get("bandScore", -1))
        is_valid = bs >= 0
        is_win = bs >= 11
        stage, _ = classify_death_stage(r)
        reached = int(r.get("reachedFloor", 0))
        dfloor = int(r.get("deathFloor", 0))
        din_boss = bool(r.get("deathInBossFight", False))
        fights = r.get("fights") or []
        total_turns = sum(int(f.get("turns", 0)) for f in fights)
        acq_set = set(a for a in (r.get("acquired") or []) if a)
        off_set = set(o for o in (r.get("offered") or []) if o) | acq_set
        primary_axis, primary_axis_cnt = compute_primary_axis(acq_set, items_by_id)
        final_wep = pick_final_weapon(r, items_by_id)
        final_die = pick_final_dice(r, items_by_id)
        relic_cnt = sum(1 for a in acq_set if items_by_id.get(a, {}).get("category") == "Passive")
        cons_cnt = sum(1 for a in acq_set if items_by_id.get(a, {}).get("category") == "Consumable")
        map_v = r.get("mapVisit") or []
        rest_v = count_tile_visits(map_v, TILE_REST)
        shop_v = count_tile_visits(map_v, TILE_SHOP)
        snap_heal, snap_def = last_snap_consumables(r.get("stateSnaps") or [])

        fatal_enemy = str(r.get("fatalEnemy") or "")
        death_cause = "Clear" if is_win else "NonCombat"
        loss_pat = "クリア" if is_win else "非戦闘"
        fatal_fight_idx = -1
        if not is_win and is_valid:
            # 逃走 (hpAfter > 0 で won=False) と致死敗北 (hpAfter <= 0) を厳密に分離
            for fi in range(len(fights) - 1, -1, -1):
                ff = fights[fi]
                if not ff.get("won", True) and int(ff.get("hpAfter", 0)) <= 0:
                    fatal_fight_idx = fi
                    break
            if fatal_fight_idx >= 0:
                last_lost = fights[fatal_fight_idx]
                if not fatal_enemy:
                    fatal_enemy = str(last_lost.get("enemyId") or "")
                lc = int(last_lost.get("lastCause", -1))
                death_cause = DEATH_CAUSE_NAMES.get(lc, f"Code{lc}") if lc >= 0 else "Normal"
                loss_pat = classify_loss_fight(last_lost)

        row_dict = {
            "seed": seed,
            "valid": 1 if is_valid else 0,
            "win": 1 if is_win else 0,
            "band_score": bs,
            "reached_floor": reached,
            "death_floor": dfloor,
            "death_stage": stage,
            "death_in_boss": 1 if din_boss else 0,
            "fatal_enemy": fatal_enemy,
            "death_cause": death_cause,
            "loss_pattern": loss_pat,
            "total_turns": total_turns,
            "total_combats": int(r.get("totalCombats", 0)),
            "gold_gained": int(r.get("goldGained", 0)),
            "coins_spent": int(r.get("coinsSpent", 0)),
            "final_coins": int(r.get("finalCoins", 0)),
            "peak_coins": int(r.get("peakCoins", 0)),
            "shop_purchases": int(r.get("shopPurchases", 0)),
            "shop_buy_passive": int(r.get("shopBuyPassive", 0)),
            "shop_rerolls": int(r.get("shopRerolls", 0)),
            "shop_reroll_coins": int(r.get("shopRerollCoins", 0)),
            "rest_visits": rest_v,
            "shop_visits": shop_v,
            "primary_axis": primary_axis,
            "primary_axis_count": primary_axis_cnt,
            "start_class": str(r.get("startClass") or ""),
            "weapon": final_wep,
            "dice": final_die,
            "relic_count": relic_cnt,
            "consumable_count": cons_cnt,
            "total_damage_dealt": int(r.get("totalDamageDealt", 0)),
            "total_damage_taken": int(r.get("totalDamageTaken", 0)),
            "total_healed": int(r.get("totalHealed", 0)),
            "total_shield_gained": int(r.get("totalShieldGained", 0)),
            "last_snap_heal": snap_heal,
            "last_snap_def": snap_def,
        }
        run_rows.append(row_dict)

        if not is_valid:
            continue
        valid_runs.append(row_dict)
        stage_counts[stage] += 1
        axis_runs[primary_axis] += 1
        if is_win:
            axis_wins[primary_axis] += 1
        else:
            loss_pattern_counts[loss_pat] += 1
            death_cause_counts[death_cause] += 1

        if final_wep:
            wep_final_cnt[final_wep] += 1
            if is_win:
                wep_final_wins[final_wep] += 1
        dice_final_cnt[final_die] += 1
        if is_win:
            dice_final_wins[final_die] += 1

        # アイテム集計 (Passive / Weapon / Dice / Consumable)
        for oid in off_set:
            item_offered[oid] += 1
        for aid in acq_set:
            item_acq[aid] += 1
            item_floor_sum[aid] += float(reached)
            if is_win:
                item_wins[aid] += 1
        # 初期賽を最後まで保持した場合
        if final_die == STARTING_DIE_ID:
            item_acq[STARTING_DIE_ID] += 1
            item_floor_sum[STARTING_DIE_ID] += float(reached)
            if is_win:
                item_wins[STARTING_DIE_ID] += 1
        item_offered[STARTING_DIE_ID] += 1

        # 敵別集計 (逃走は kills_player に数えず、実際の致死戦闘のみ計上)
        for fi, f in enumerate(fights):
            eid = str(f.get("enemyId") or "")
            if not eid:
                continue
            enemy_encounters[eid] += 1
            enemy_turns_sum[eid] += float(f.get("turns", 0))
            if f.get("isBoss"):
                enemy_is_boss[eid] = True
            mhp = max(1, int(f.get("maxHp", 1) or 1))
            if f.get("won"):
                enemy_win_cnt[eid] += 1
                lost_pct = 100.0 * max(0, int(f.get("hpBefore", 0)) - int(f.get("hpAfter", 0))) / mhp
                enemy_win_hplost_sum[eid] += lost_pct
            elif fi == fatal_fight_idx:
                enemy_kills[eid] += 1
                enemy_lose_starthp_sum[eid] += 100.0 * float(f.get("hpBefore", 0)) / mhp
                enemy_loss_patterns[eid][classify_loss_fight(f)] += 1

    n_valid = len(valid_runs)
    n_invalid = len(run_rows) - n_valid
    wins = sum(r["win"] for r in valid_runs)
    losses = n_valid - wins
    base_wr = wins / float(n_valid) if n_valid > 0 else 0.0
    ci_lo, ci_hi = wilson_ci(wins, n_valid)
    min_n = max(10, int(0.01 * n_valid)) if n_valid >= 500 else max(3, min(10, n_valid // 10))

    # ── 層別到達＆死亡分布 (合計 == losses を厳密保証) ──
    stage_order = [
        ("1F_road", "1層 道中", 1),
        ("1F_boss", "1層 ボス", 1),
        ("2F", "2層 (旧)", 2),
        ("3F_road", "3層 道中 (画面第2層)", 3),
        ("3F_boss", "3層 ボス (画面第2層)", 3),
        ("4F", "4層 (旧)", 4),
        ("5F_road", "5層 道中 (画面第3層)", 5),
        ("5F_boss", "5層 ボス (画面第3層)", 5),
        ("5F_no_key", "5層 クリア打切(門不通過)", 5),
        ("6F_road", "6層 道中 (画面第4層)", 6),
        ("6F_boss", "6層 ボス・灰燼の王 (画面第4層)", 6),
        ("6F_no_truth", "6層 クリア打切(真理未所持)", 6),
        ("7F_vesca", "7層 決戦・ヴェスカ (画面第5層)", 7),
    ]
    floor_rows = []
    alive = n_valid
    deaths_check = 0
    for st_key, st_label, depth in stage_order:
        d_cnt = int(stage_counts.get(st_key, 0))
        if d_cnt == 0 and st_key in ("2F", "4F", "5F_no_key", "6F_no_truth"):
            continue
        hp0_cnt = 0
        if st_key in HP0_STAGE_MAP:
            for fl_i, kinds in HP0_STAGE_MAP[st_key]:
                hp0_cnt += sum(fk_sum[(fl_i * 3 + k) * 10 + 1] for k in kinds if (fl_i * 3 + k) * 10 + 1 < len(fk_sum))
        reach_n = alive
        floor_rows.append({
            "stage": st_key,
            "label": st_label,
            "depth": depth,
            "reached": reach_n,
            "deaths": d_cnt,
            "reach_rate": reach_n / float(n_valid) if n_valid > 0 else 0.0,
            "death_rate_of_reached": d_cnt / float(reach_n) if reach_n > 0 else 0.0,
            "share_of_all": d_cnt / float(n_valid) if n_valid > 0 else 0.0,
            "hp0_count": hp0_cnt,
        })
        alive -= d_cnt
        deaths_check += d_cnt

    # 厳密整合検証: 層別死亡合計 == 敗北数
    if deaths_check != losses:
        raise AssertionError(f"層別死亡合計 ({deaths_check}) != 敗北数 ({losses})")

    # 深さ単位サマリ (1, 3, 5, 6, 7)
    depth_summary = []
    alive_d = n_valid
    for dep, dep_label in [(1, "1層"), (3, "3層(画面2層)"), (5, "5層(画面3層)"), (6, "6層(画面4層)"), (7, "7層(決戦)")]:
        # 旧層 2F/4F があれば手前で減算
        if dep == 3:
            alive_d -= int(stage_counts.get("2F", 0))
        elif dep == 5:
            alive_d -= int(stage_counts.get("4F", 0))
        dep_deaths = sum(r["deaths"] for r in floor_rows if r["depth"] == dep)
        tg = FLOOR_TARGETS.get(dep)
        dr = dep_deaths / float(alive_d) if alive_d > 0 else 0.0
        depth_summary.append({
            "depth": dep,
            "label": dep_label,
            "reached": alive_d,
            "deaths": dep_deaths,
            "reach_rate": alive_d / float(n_valid) if n_valid > 0 else 0.0,
            "death_rate": dr,
            "target_min": tg[0] if tg else None,
            "target_max": tg[1] if tg else None,
            "in_target": (tg[0] <= dr <= tg[1]) if tg else None,
        })
        alive_d -= dep_deaths

    # ── 8 軸シャノン多様性 ──
    tot_ranked_ax = sum(axis_runs[ax] for ax in RANKED_AXES)
    shannon = 0.0
    if tot_ranked_ax > 0:
        for ax in RANKED_AXES:
            p = axis_runs[ax] / float(tot_ranked_ax)
            if p > 1e-12:
                shannon -= p * math.log(p)
        shannon /= math.log(len(RANKED_AXES))
    axis_stats = []
    for ax in RANKED_AXES + ["(軸なし)"]:
        rn = int(axis_runs.get(ax, 0))
        wn = int(axis_wins.get(ax, 0))
        wr = wn / float(rn) if rn > 0 else 0.0
        lo, hi = wilson_ci(wn, rn)
        axis_stats.append({
            "axis": ax,
            "runs": rn,
            "share": rn / float(n_valid) if n_valid > 0 else 0.0,
            "wins": wn,
            "win_rate": wr,
            "lift_pp": 100.0 * (wr - base_wr) if rn > 0 else 0.0,
            "ci95_low": lo,
            "ci95_high": hi,
        })

    # ── tiers_relics.csv ──
    relic_rows = []
    for it in sorted((x for x in items_list if x.get("category") == "Passive"), key=lambda x: x["id"]):
        iid = it["id"]
        off = int(item_offered.get(iid, 0))
        acq = int(item_acq.get(iid, 0))
        wn = int(item_wins.get(iid, 0))
        pr = acq / float(off) if off > 0 else 0.0
        own_r = acq / float(n_valid) if n_valid > 0 else 0.0
        wr = wn / float(acq) if acq > 0 else 0.0
        lift = 100.0 * (wr - base_wr) if acq > 0 else 0.0
        lo, hi = wilson_ci(wn, acq)
        avg_fl = item_floor_sum[iid] / float(acq) if acq > 0 else 0.0
        flags = []
        if acq >= min_n and lift >= 8.0 and lo > base_wr:
            flags.append("壊れ")
        if acq >= min_n and lift <= -8.0 and hi < base_wr:
            flags.append("弱すぎ")
        if (off >= min_n and pr < 0.05) or (off == 0 and acq == 0):
            flags.append("死に枠")
        relic_rows.append({
            "id": iid,
            "axis": it.get("axis") or "",
            "rarity": it.get("rarity") or "",
            "base_price": int(it.get("basePrice") or 0),
            "offered": off,
            "acquired": acq,
            "pick_rate": round(pr, 6),
            "own_rate": round(own_r, 6),
            "wins": wn,
            "win_rate": round(wr, 6),
            "lift_pp": round(lift, 3),
            "ci95_low": round(lo, 6),
            "ci95_high": round(hi, 6),
            "avg_reached_floor": round(avg_fl, 3),
            "flag": "|".join(flags),
        })
    relic_rows.sort(key=lambda x: (-x["lift_pp"] if x["acquired"] >= min_n else -9999.0, -x["acquired"], x["id"]))

    # ── tiers_cards.csv ──
    gpu_cards = (gpu_diag or {}).get("card_stats") or {}
    all_card_ids = list(dict.fromkeys(list(term_catalog.keys()) + sorted(term_diag_sum.keys())))
    card_rows = []
    for cid in all_card_ids:
        is_upgraded = cid.endswith("＋")
        base_cid = cid[:-1] if is_upgraded else cid
        meta = (
            term_catalog.get(cid)
            or term_catalog.get(base_cid)
            or {"rarity": "Unknown", "kind": "", "tag": "", "axis": "", "basic": False}
        )
        if meta.get("basic") and cid not in term_diag_sum:
            continue
        td = term_diag_sum.get(cid, [0.0] * TD_WIDTH)
        off = int(round(sum(td[TD_OFFERED : TD_OFFERED + 4])))
        tk = int(round(sum(td[TD_TAKEN : TD_TAKEN + 4])))
        pr = tk / float(off) if off > 0 else 0.0
        in_deck = int(round(td[TD_RUNS_IN_DECK]))
        deck_r = in_deck / float(n_valid) if n_valid > 0 else 0.0
        avg_cp = td[TD_END_COPIES] / float(in_deck) if in_deck > 0 else 0.0
        on_b = int(round(td[TD_ON_BOARD]))
        fired = int(round(td[TD_FIRED]))
        fire_r = fired / float(on_b) if on_b > 0 else 0.0
        rem_shop = int(round(td[TD_REM_SHOP]))
        rem_rest = int(round(td[TD_REM_REST]))

        wr_s: Any = ""
        lift_s: Any = ""
        lo_s: Any = ""
        hi_s: Any = ""
        flags = []
        if cid in gpu_cards:
            gc = gpu_cards[cid]
            g_wr = float(gc.get("win_rate", 0.0))
            g_n = int(gc.get("own_runs", round(gc.get("own_rate", 0.0) * n_valid)))
            g_w = int(round(g_wr * g_n))
            g_lo, g_hi = wilson_ci(g_w, g_n)
            g_lift = float(gc.get("lift_pp", 100.0 * (g_wr - base_wr)))
            wr_s = round(g_wr, 6)
            lift_s = round(g_lift, 3)
            lo_s = round(g_lo, 6)
            hi_s = round(g_hi, 6)
            if g_n >= min_n and g_lift >= 8.0 and g_lo > base_wr:
                flags.append("壊れ")
            if g_n >= min_n and g_lift <= -8.0 and g_hi < base_wr:
                flags.append("弱すぎ")
        if not meta.get("basic"):
            if (not is_upgraded) and ((off >= min_n and pr < 0.05) or (off == 0 and in_deck == 0)):
                flags.append("死に枠")
            if meta.get("tag") != "常設" and on_b >= 20 and fire_r < 0.10:
                flags.append("低発動")

        card_rows.append({
            "id": cid,
            "rarity": meta.get("rarity", ""),
            "kind": meta.get("kind", ""),
            "tag": meta.get("tag", ""),
            "axis": meta.get("axis", ""),
            "offered": off,
            "acquired": tk,
            "pick_rate": round(pr, 6),
            "runs_in_deck": in_deck,
            "deck_rate": round(deck_r, 6),
            "avg_end_copies": round(avg_cp, 3),
            "on_board": on_b,
            "fired": fired,
            "fire_rate": round(fire_r, 6),
            "removed_shop": rem_shop,
            "removed_rest": rem_rest,
            "win_rate": wr_s,
            "lift_pp": lift_s,
            "ci95_low": lo_s,
            "ci95_high": hi_s,
            "avg_reached_floor": "",
            "flag": "|".join(flags),
        })
    card_rows.sort(key=lambda x: (1 if x["rarity"] == "Basic" else 0, -x["pick_rate"], -x["acquired"], x["id"]))

    # ── tiers_weapons.csv ──
    weapon_rows = []
    for it in sorted((x for x in items_list if x.get("category") == "Weapon"), key=lambda x: (x.get("family") or "z", int(x.get("tier") or 9), x["id"])):
        iid = it["id"]
        off = int(item_offered.get(iid, 0))
        acq = int(item_acq.get(iid, 0))
        wn = int(item_wins.get(iid, 0))
        pr = acq / float(off) if off > 0 else 0.0
        wr = wn / float(acq) if acq > 0 else 0.0
        lift = 100.0 * (wr - base_wr) if acq > 0 else 0.0
        lo, hi = wilson_ci(wn, acq)
        avg_fl = item_floor_sum[iid] / float(acq) if acq > 0 else 0.0
        fe = int(wep_final_cnt.get(iid, 0))
        fw = int(wep_final_wins.get(iid, 0))
        f_share = fe / float(n_valid) if n_valid > 0 else 0.0
        f_wr = fw / float(fe) if fe > 0 else 0.0
        flags = []
        if acq >= min_n and lift >= 8.0 and lo > base_wr:
            flags.append("壊れ")
        if acq >= min_n and lift <= -8.0 and hi < base_wr:
            flags.append("弱すぎ")
        if off == 0 and acq == 0:
            flags.append("死に枠")
        weapon_rows.append({
            "id": iid,
            "family": it.get("family") or "",
            "tier": int(it.get("tier") or 0),
            "rarity": it.get("rarity") or "",
            "offered": off,
            "acquired": acq,
            "pick_rate": round(pr, 6),
            "wins": wn,
            "win_rate": round(wr, 6),
            "lift_pp": round(lift, 3),
            "ci95_low": round(lo, 6),
            "ci95_high": round(hi, 6),
            "avg_reached_floor": round(avg_fl, 3),
            "final_equipped": fe,
            "final_share": round(f_share, 6),
            "final_win_rate": round(f_wr, 6),
            "flag": "|".join(flags),
        })

    # ── tiers_dice.csv ──
    dice_rows = []
    for it in sorted((x for x in items_list if x.get("category") == "Dice"), key=lambda x: x["id"]):
        iid = it["id"]
        off = int(item_offered.get(iid, 0))
        acq = int(item_acq.get(iid, 0))
        wn = int(item_wins.get(iid, 0))
        pr = acq / float(off) if off > 0 else 0.0
        wr = wn / float(acq) if acq > 0 else 0.0
        lift = 100.0 * (wr - base_wr) if acq > 0 else 0.0
        lo, hi = wilson_ci(wn, acq)
        avg_fl = item_floor_sum[iid] / float(acq) if acq > 0 else 0.0
        fe = int(dice_final_cnt.get(iid, 0))
        fw = int(dice_final_wins.get(iid, 0))
        f_share = fe / float(n_valid) if n_valid > 0 else 0.0
        f_wr = fw / float(fe) if fe > 0 else 0.0
        flags = []
        if acq >= min_n and lift >= 8.0 and lo > base_wr:
            flags.append("壊れ")
        if acq >= min_n and lift <= -8.0 and hi < base_wr:
            flags.append("弱すぎ")
        if iid != STARTING_DIE_ID and ((off >= min_n and pr < 0.05) or (off == 0 and acq == 0)):
            flags.append("死に枠")
        dice_rows.append({
            "id": iid,
            "rarity": it.get("rarity") or "",
            "offered": off,
            "acquired": acq,
            "pick_rate": round(pr, 6),
            "wins": wn,
            "win_rate": round(wr, 6),
            "lift_pp": round(lift, 3),
            "ci95_low": round(lo, 6),
            "ci95_high": round(hi, 6),
            "avg_reached_floor": round(avg_fl, 3),
            "final_equipped": fe,
            "final_share": round(f_share, 6),
            "final_win_rate": round(f_wr, 6),
            "flag": "|".join(flags),
        })
    dice_rows.sort(key=lambda x: (-x["final_equipped"], -x["acquired"], x["id"]))

    # ── tiers_enemies.csv ──
    enemy_rows = []
    for eid in sorted(enemy_encounters.keys()):
        enc = int(enemy_encounters[eid])
        kills = int(enemy_kills.get(eid, 0))
        fat = kills / float(enc) if enc > 0 else 0.0
        lo, hi = wilson_ci(kills, enc)
        sh_death = kills / float(losses) if losses > 0 else 0.0
        avg_t = enemy_turns_sum[eid] / float(enc) if enc > 0 else 0.0
        wc = int(enemy_win_cnt.get(eid, 0))
        avg_hp_lost = enemy_win_hplost_sum[eid] / float(wc) if wc > 0 else 0.0
        avg_start_hp = enemy_lose_starthp_sum[eid] / float(kills) if kills > 0 else 0.0
        top_pat = enemy_loss_patterns[eid].most_common(1)[0][0] if enemy_loss_patterns[eid] else ""
        emeta = enemies_by_id.get(eid, {})
        is_boss = bool(enemy_is_boss.get(eid, False) or eid.startswith("boss_layer"))
        is_elite = bool(emeta.get("elite", False))
        flags = []
        if (kills >= 3 and sh_death >= 0.08) or (enc >= 10 and not is_boss and fat >= 0.15) or (enc >= 10 and is_boss and fat >= 0.35):
            flags.append("高死因")
        enemy_rows.append({
            "enemy_id": eid,
            "display_name": emeta.get("displayName") or eid,
            "floor": int(emeta.get("floor", -1)),
            "is_boss": 1 if is_boss else 0,
            "is_elite": 1 if is_elite else 0,
            "encounters": enc,
            "kills_player": kills,
            "fatality_rate": round(fat, 6),
            "ci95_low": round(lo, 6),
            "ci95_high": round(hi, 6),
            "share_of_all_deaths": round(sh_death, 6),
            "avg_turns": round(avg_t, 2),
            "avg_hp_lost_pct": round(avg_hp_lost, 2),
            "avg_start_hp_pct": round(avg_start_hp, 2),
            "top_loss_pattern": top_pat,
            "flag": "|".join(flags),
        })
    enemy_rows.sort(key=lambda x: (-x["kills_player"], -x["fatality_rate"], x["enemy_id"]))

    # ── 消耗品集計 (summary.json & レポート用) ──
    cons_rows = []
    for it in sorted((x for x in items_list if x.get("category") == "Consumable"), key=lambda x: x["id"]):
        iid = it["id"]
        off = int(item_offered.get(iid, 0))
        acq = int(item_acq.get(iid, 0))
        wn = int(item_wins.get(iid, 0))
        pr = acq / float(off) if off > 0 else 0.0
        own_r = acq / float(n_valid) if n_valid > 0 else 0.0
        wr = wn / float(acq) if acq > 0 else 0.0
        lift = 100.0 * (wr - base_wr) if acq > 0 else 0.0
        cons_rows.append({
            "id": iid,
            "family": it.get("consFamily") or "",
            "rarity": it.get("rarity") or "",
            "offered": off,
            "acquired": acq,
            "pick_rate": round(pr, 6),
            "own_rate": round(own_r, 6),
            "wins": wn,
            "win_rate": round(wr, 6),
            "lift_pp": round(lift, 3),
        })
    cons_rows.sort(key=lambda x: (-x["acquired"], x["id"]))

    # ── 経済・商店・休憩・リロール・抱え落ち ──
    win_rows = [r for r in valid_runs if r["win"] == 1]
    loss_rows = [r for r in valid_runs if r["win"] == 0]
    loss_held_heal = sum(1 for r in loss_rows if r["last_snap_heal"] > 0)
    loss_held_def = sum(1 for r in loss_rows if r["last_snap_def"] > 0)

    economy = {
        "gold_gained_mean": round(safe_mean([r["gold_gained"] for r in valid_runs]), 2),
        "coins_spent_mean": round(safe_mean([r["coins_spent"] for r in valid_runs]), 2),
        "final_coins_mean_all": round(safe_mean([r["final_coins"] for r in valid_runs]), 2),
        "final_coins_mean_win": round(safe_mean([r["final_coins"] for r in win_rows]), 2),
        "final_coins_mean_loss": round(safe_mean([r["final_coins"] for r in loss_rows]), 2),
        "peak_coins_mean": round(safe_mean([r["peak_coins"] for r in valid_runs]), 2),
        "shop_visits_mean": round(safe_mean([r["shop_visits"] for r in valid_runs]), 2),
        "shop_purchases_mean": round(safe_mean([r["shop_purchases"] for r in valid_runs]), 2),
        "shop_buy_passive_mean": round(safe_mean([r["shop_buy_passive"] for r in valid_runs]), 2),
        "shop_rerolls_mean": round(safe_mean([r["shop_rerolls"] for r in valid_runs]), 2),
        "shop_reroll_coins_mean": round(safe_mean([r["shop_reroll_coins"] for r in valid_runs]), 2),
        "rest_visits_mean": round(safe_mean([r["rest_visits"] for r in valid_runs]), 2),
        "relics_mean_all": round(safe_mean([r["relic_count"] for r in valid_runs]), 2),
        "relics_mean_win": round(safe_mean([r["relic_count"] for r in win_rows]), 2),
        "relics_p90_win": round(safe_pct([r["relic_count"] for r in win_rows], 90.0), 1),
        "relics_mean_loss": round(safe_mean([r["relic_count"] for r in loss_rows]), 2),
        "robbery_attempts": robbery_att,
        "robbery_wins": robbery_win,
        "robbery_losses": robbery_loss,
        "gate_reached": gate_reached,
        "gate_blood_paid": gate_blood,
        "gate_relics_paid": gate_relics,
        "gate_transfer_paid": gate_transfer,
        "loss_last_snap_held_heal_runs": loss_held_heal,
        "loss_last_snap_held_heal_rate": round(loss_held_heal / float(losses), 6) if losses > 0 else 0.0,
        "loss_last_snap_held_def_runs": loss_held_def,
        "loss_last_snap_held_def_rate": round(loss_held_def / float(losses), 6) if losses > 0 else 0.0,
    }

    git_commit, git_dirty = get_git_info(repo_root)
    summary = {
        "meta": {
            "label": args.label,
            "bot": args.bot,
            "difficulty": 0,
            "runs_requested": args.runs,
            "runs_valid": n_valid,
            "runs_invalid": n_invalid,
            "response_valid_sum": resp_valid_sum,
            "response_clears_sum": resp_clears_sum,
            "seed0": args.seed0,
            "seed_end": args.seed0 + args.runs - 1,
            "workers": args.workers,
            "timestamp_utc": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
            "elapsed_sec": round(elapsed, 2),
            "runs_per_sec": round(args.runs / max(1e-6, elapsed), 2),
            "git_commit": git_commit,
            "git_dirty": git_dirty,
            "items_json_sha256": sha256_file(items_path),
            "enemies_json_sha256": sha256_file(enemies_path),
            "weights": weights_info,
            "learning_dir": learning_dir or "",
            "learning_fallback_chunks": fallback_chunks,
            "gpu_sim_used": bool(gpu_diag),
            "gpu_sim_report": (gpu_diag or {}).get("report_path", ""),
        },
        "overall": {
            "wins": wins,
            "losses": losses,
            "win_rate": round(base_wr, 6),
            "win_rate_pct": round(100.0 * base_wr, 3),
            "ci95_low": round(ci_lo, 6),
            "ci95_high": round(ci_hi, 6),
            "ci95_low_pct": round(100.0 * ci_lo, 3),
            "ci95_high_pct": round(100.0 * ci_hi, 3),
            "avg_reached_floor": round(safe_mean([r["reached_floor"] for r in valid_runs]), 3),
            "avg_band_score": round(safe_mean([r["band_score"] for r in valid_runs]), 3),
            "avg_turns": round(safe_mean([r["total_turns"] for r in valid_runs]), 2),
            "avg_combats": round(safe_mean([r["total_combats"] for r in valid_runs]), 2),
            "revivals": {
                "torch": torch_rev,
                "last_stand": last_stand_rev,
                "fleuret": fleuret_rev,
                "total": torch_rev + last_stand_rev + fleuret_rev,
                "hp_restored": rev_hp,
            },
            "finish_combat_reentry": reentry,
            "floor_deaths_sum": deaths_check,
        },
        "floors": floor_rows,
        "depth_summary": depth_summary,
        "loss_patterns": {
            k: {
                "count": int(loss_pattern_counts.get(k, 0)),
                "share_of_losses": round(loss_pattern_counts.get(k, 0) / float(losses), 6) if losses > 0 else 0.0,
            }
            for k in ("持ち込み", "瞬殺", "接戦", "火力不足", "消耗", "非戦闘")
        },
        "death_causes": {k: int(v) for k, v in death_cause_counts.most_common()},
        "axes": {
            "shannon_diversity": round(shannon, 6),
            "shannon_diversity_pct": round(100.0 * shannon, 2),
            "stats": axis_stats,
        },
        "economy": economy,
        "terminal_scenes": {
            TD_SCENES[i]: {
                "offered": int(term_scenes_sum[i * 2]),
                "all_passed": int(term_scenes_sum[i * 2 + 1]),
                "pass_rate": round(term_scenes_sum[i * 2 + 1] / float(term_scenes_sum[i * 2]), 6)
                if term_scenes_sum[i * 2] > 0 else 0.0,
            }
            for i in range(len(TD_SCENES))
        },
        "consumables": cons_rows,
        "flags_count": {
            "relics_overpowered": sum(1 for x in relic_rows if "壊れ" in x["flag"]),
            "relics_weak": sum(1 for x in relic_rows if "弱すぎ" in x["flag"]),
            "relics_dead": sum(1 for x in relic_rows if "死に枠" in x["flag"]),
            "cards_dead": sum(1 for x in card_rows if "死に枠" in x["flag"]),
            "cards_low_fire": sum(1 for x in card_rows if "低発動" in x["flag"]),
            "enemies_high_fatality": sum(1 for x in enemy_rows if "高死因" in x["flag"]),
        },
    }

    # ── ファイル書き出し ──
    os.makedirs(out_dir, exist_ok=True)
    with open(os.path.join(out_dir, "summary.json"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(summary, f, ensure_ascii=False, indent=2)

    write_csv(os.path.join(out_dir, "runs.csv"), run_rows)
    write_csv(os.path.join(out_dir, "tiers_relics.csv"), relic_rows)
    write_csv(os.path.join(out_dir, "tiers_cards.csv"), card_rows)
    write_csv(os.path.join(out_dir, "tiers_weapons.csv"), weapon_rows)
    write_csv(os.path.join(out_dir, "tiers_dice.csv"), dice_rows)
    write_csv(os.path.join(out_dir, "tiers_enemies.csv"), enemy_rows)

    md_text = render_balance_report(
        summary=summary,
        relic_rows=relic_rows,
        card_rows=card_rows,
        weapon_rows=weapon_rows,
        dice_rows=dice_rows,
        enemy_rows=enemy_rows,
        cons_rows=cons_rows,
        min_n=min_n,
        gpu_diag=gpu_diag,
    )
    with open(os.path.join(out_dir, "balance_report.md"), "w", encoding="utf-8", newline="\n") as f:
        f.write(md_text)

    return summary


def write_csv(path: str, rows: list[dict[str, Any]]) -> None:
    if not rows:
        with open(path, "w", encoding="utf-8", newline="") as f:
            f.write("")
        return
    fieldnames = list(rows[0].keys())
    with open(path, "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=fieldnames)
        w.writeheader()
        for r in rows:
            w.writerow(r)


def render_balance_report(
    summary: dict[str, Any],
    relic_rows: list[dict[str, Any]],
    card_rows: list[dict[str, Any]],
    weapon_rows: list[dict[str, Any]],
    dice_rows: list[dict[str, Any]],
    enemy_rows: list[dict[str, Any]],
    cons_rows: list[dict[str, Any]],
    min_n: int,
    gpu_diag: dict[str, Any] | None,
) -> str:
    m = summary["meta"]
    ov = summary["overall"]
    ec = summary["economy"]
    ax = summary["axes"]
    wi = m.get("weights") or {}
    lines: list[str] = []

    lines.append(f"# 難易度 0 総合バランスレポート — `{m['label']}`")
    lines.append("")
    lines.append("## 計測メタ情報")
    lines.append("")
    lines.append(f"- **実行日時 (UTC)**: `{m['timestamp_utc']}` / 所要時間 `{m['elapsed_sec']:.1f}s` (`{m['runs_per_sec']:.1f}` ラン/秒, workers=`{m['workers']}`)")
    lines.append(f"- **条件**: `difficulty=0` / `bot={m['bot']}` / シード `{m['seed0']}..{m['seed_end']}`（有効 `{m['runs_valid']:,}` / 要求 `{m['runs_requested']:,}` / 無効 `{m['runs_invalid']:,}`）")
    lines.append(f"- **git commit**: `{m['git_commit']}`" + (" (`dirty`)" if m["git_dirty"] else ""))
    lines.append(f"- **items.json SHA256**: `{m['items_json_sha256']}`")
    lines.append(f"- **enemies.json SHA256**: `{m['enemies_json_sha256']}`")
    if wi:
        lines.append(
            f"- **重み**: `{os.path.basename(wi.get('path', ''))}` (`{wi.get('bytes', 0):,} B`, SHA256=`{wi.get('sha256', '')[:16]}...`, "
            f"4頭=`{wi.get('is_4head')}`, flags=`{wi.get('uatt_flags')}`, ws=`{wi.get('wire_scope')}`, ns=`{wi.get('nav_scope')}`)"
        )
    if m["learning_fallback_chunks"] > 0:
        lines.append(f"- **注意**: `learningFallback=True` チャンクが `{m['learning_fallback_chunks']}` 件ありました（`learning_dir={m['learning_dir']}`）")
    if ov["finish_combat_reentry"] > 0:
        lines.append(f"- **警告**: `FinishCombatReentry={ov['finish_combat_reentry']}`（戦闘計装の再入あり）")
    lines.append("")

    # ① 全体勝率＆95% CI＆層別到達/死亡率
    lines.append("## 1. 全体勝率・95% Wilson CI・層別到達/死亡率")
    lines.append("")
    lines.append(
        f"- **完全クリア率（ヴェスカ撃破）**: **{ov['win_rate_pct']:.2f}%** "
        f"(`{ov['wins']:,} / {m['runs_valid']:,}`, 95% Wilson CI: `[{ov['ci95_low_pct']:.2f}%, {ov['ci95_high_pct']:.2f}%]`)"
    )
    lines.append(
        f"- **敗北計**: `{ov['losses']:,}` ラン（層別死亡合計 `{ov['floor_deaths_sum']:,}` と完全一致） / "
        f"平均到達深さ `{ov['avg_reached_floor']:.2f}` / 平均帯点 `{ov['avg_band_score']:.2f}` / "
        f"平均戦闘数 `{ov['avg_combats']:.1f}` / 平均総ターン `{ov['avg_turns']:.1f}`"
    )
    rev = ov["revivals"]
    lines.append(
        f"- **救済発動**: 計 `{rev['total']:,}` 件（灯火 `{rev['torch']:,}` / ラストスタンド `{rev['last_stand']:,}` / フルーレ `{rev['fleuret']:,}`・回復HP計 `{rev['hp_restored']:,}`）"
    )
    lines.append("")
    lines.append("### 層単位サマリ（到達者あたり死亡率 vs GAME.md §13-5 目標）")
    lines.append("")
    lines.append("| 層 | 到達ラン | 到達率 | 死亡ラン | 到達者死亡率 | 目標範囲 | 判定 |")
    lines.append("|---|---:|---:|---:|---:|---|---|")
    for d in summary["depth_summary"]:
        tg = f"{100*d['target_min']:.0f}%〜{100*d['target_max']:.0f}%" if d["target_min"] is not None else "—"
        st = "OK" if d["in_target"] else ("圏外*" if d["in_target"] is False else "—")
        lines.append(
            f"| {d['label']} | {d['reached']:,} | {100*d['reach_rate']:.1f}% | {d['deaths']:,} | "
            f"{100*d['death_rate']:.1f}% | {tg} | {st} |"
        )
    lines.append("")
    lines.append("### 細分化ステージ別死亡分布（道中 / ボス / 結末）")
    lines.append("")
    lines.append("| ステージ | 到達 | 終了ラン | 全体比 | 到達者死亡率 | HP0 回数 |")
    lines.append("|---|---:|---:|---:|---:|---:|")
    for fr in summary["floors"]:
        lines.append(
            f"| {fr['label']} | {fr['reached']:,} | {fr['deaths']:,} | {100*fr['share_of_all']:.2f}% | "
            f"{100*fr['death_rate_of_reached']:.2f}% | {fr['hp0_count']:,} |"
        )
    lines.append(f"| **完全クリア (R11)** | {ov['wins']:,} | {ov['wins']:,} | **{ov['win_rate_pct']:.2f}%** | — | — |")
    lines.append("")

    # ② 死因＆危険敵ランキング Top 15
    lines.append("## 2. 死因分析＆危険敵ランキング Top 15")
    lines.append("")
    lp_str = " / ".join(
        f"{k} `{v['count']}` (`{100*v['share_of_losses']:.1f}%`)"
        for k, v in summary["loss_patterns"].items() if v["count"] > 0
    )
    dc_str = " / ".join(f"{k} `{v}`" for k, v in summary["death_causes"].items())
    lines.append(f"- **負け方分類（全敗北 `{ov['losses']:,}` 件）**: {lp_str or '敗北なし'}")
    lines.append(f"- **致死メカニズム (`DeathCause`)**: {dc_str or '敗北なし'}")
    lines.append("")
    lines.append("| # | 敵 ID | 表示名 | 層 | 種別 | 遭遇 | プレイヤー撃破 | 致死率 (95% CI) | 全敗北比 | 平均T | 勝時HP減 | 主負け方 | フラグ |")
    lines.append("|---:|---|---|---:|---|---:|---:|---:|---:|---:|---:|---|---|")
    for idx, e in enumerate(enemy_rows[:15], 1):
        kind = "ボス" if e["is_boss"] else ("精鋭" if e["is_elite"] else "通常")
        ci = f"[{100*e['ci95_low']:.1f}%, {100*e['ci95_high']:.1f}%]"
        lines.append(
            f"| {idx} | `{e['enemy_id']}` | {e['display_name']} | {e['floor']} | {kind} | "
            f"{e['encounters']:,} | {e['kills_player']:,} | {100*e['fatality_rate']:.1f}% {ci} | "
            f"{100*e['share_of_all_deaths']:.1f}% | {e['avg_turns']:.1f} | {e['avg_hp_lost_pct']:.1f}% | "
            f"{e['top_loss_pattern'] or '—'} | {e['flag'] or '—'} |"
        )
    lines.append("")

    # ③ 8 軸シェア・シャノン多様性・軸別勝率
    lines.append("## 3. 8 軸シェア・シャノン多様性・軸別勝率")
    lines.append("")
    lines.append(f"- **8 軸正規化シャノン多様性指数**: **{ax['shannon_diversity_pct']:.2f}%**（100% = 全 8 軸完全均等、50% 未満 = 極端な一極集中）")
    lines.append("")
    lines.append("| 主軸 | ラン数 | シェア | 勝利 | 勝率 | 全体比リフト | 95% Wilson CI |")
    lines.append("|---|---:|---:|---:|---:|---:|---|")
    for a in ax["stats"]:
        lines.append(
            f"| `{a['axis']}` | {a['runs']:,} | {100*a['share']:.1f}% | {a['wins']:,} | "
            f"{100*a['win_rate']:.2f}% | {a['lift_pp']:+.2f} pp | [{100*a['ci95_low']:.1f}%, {100*a['ci95_high']:.1f}%] |"
        )
    lines.append("")

    # ④ 秘宝 Top 20 / Bottom 20 / 死に枠
    lines.append(f"## 4. 秘宝（パッシブ）診断（閾値 `n >= {min_n}`）")
    lines.append("")
    qual_relics = [r for r in relic_rows if r["acquired"] >= min_n]
    top_relics = sorted(qual_relics, key=lambda x: (-x["lift_pp"], -x["acquired"]))[:20]
    bot_relics = sorted(qual_relics, key=lambda x: (x["lift_pp"], -x["acquired"]))[:20]
    dead_relics = sorted(
        [r for r in relic_rows if "死に枠" in r["flag"] or (r["offered"] >= min_n and r["pick_rate"] < 0.10)],
        key=lambda x: (x["pick_rate"], -x["offered"], x["id"]),
    )[:20]

    lines.append("### 勝率リフト Top 20（強すぎ警戒）")
    lines.append("")
    lines.append("| 秘宝 | 軸 | レア | 提示 | 取得 | ピック率 | 所持勝率 | リフト | 95% CI | 平均層 | フラグ |")
    lines.append("|---|---|---|---:|---:|---:|---:|---:|---|---:|---|")
    for r in top_relics:
        lines.append(
            f"| 〈{r['id']}〉 | {r['axis'] or '無'} | {r['rarity']} | {r['offered']} | {r['acquired']} | "
            f"{100*r['pick_rate']:.1f}% | {100*r['win_rate']:.1f}% | {r['lift_pp']:+.2f} pp | "
            f"[{100*r['ci95_low']:.1f}%, {100*r['ci95_high']:.1f}%] | {r['avg_reached_floor']:.2f} | {r['flag'] or '—'} |"
        )
    lines.append("")

    lines.append("### 勝率リフト Bottom 20（弱すぎ・要再検討）")
    lines.append("")
    lines.append("| 秘宝 | 軸 | レア | 提示 | 取得 | ピック率 | 所持勝率 | リフト | 95% CI | 平均層 | フラグ |")
    lines.append("|---|---|---|---:|---:|---:|---:|---:|---|---:|---|")
    for r in bot_relics:
        lines.append(
            f"| 〈{r['id']}〉 | {r['axis'] or '無'} | {r['rarity']} | {r['offered']} | {r['acquired']} | "
            f"{100*r['pick_rate']:.1f}% | {100*r['win_rate']:.1f}% | {r['lift_pp']:+.2f} pp | "
            f"[{100*r['ci95_low']:.1f}%, {100*r['ci95_high']:.1f}%] | {r['avg_reached_floor']:.2f} | {r['flag'] or '—'} |"
        )
    lines.append("")

    lines.append("### 死に枠候補（ピック率極低 / 未取得）Top 20")
    lines.append("")
    lines.append("| 秘宝 | 軸 | レア | 提示 | 取得 | ピック率 | フラグ |")
    lines.append("|---|---|---|---:|---:|---:|---|")
    for r in dead_relics:
        lines.append(
            f"| 〈{r['id']}〉 | {r['axis'] or '無'} | {r['rarity']} | {r['offered']} | {r['acquired']} | "
            f"{100*r['pick_rate']:.1f}% | {r['flag'] or '—'} |"
        )
    lines.append("")

    # ⑤ 端子カード・武器・賽・消耗品
    lines.append("## 5. 端子カード・武器・賽・消耗品のシェア＆勝率")
    lines.append("")
    sc_txt = " / ".join(
        f"{k}: 提示 `{v['offered']:,}`・全見送り `{v['all_passed']:,}` (`{100*v['pass_rate']:.1f}%`)"
        for k, v in summary["terminal_scenes"].items()
    )
    lines.append(f"- **端子報酬・店の場面別見送り率**: {sc_txt}")
    lines.append("")

    non_basic_cards = [c for c in card_rows if c["rarity"] != "Basic" and not str(c["id"]).endswith("＋")]
    top_cards = sorted(non_basic_cards, key=lambda x: (-x["pick_rate"], -x["acquired"]))[:15]
    bot_cards = sorted(non_basic_cards, key=lambda x: (x["pick_rate"], -x["offered"], x["id"]))[:15]
    lines.append("### 端子カード 高ピック率 Top 15（基本端子除く）")
    lines.append("")
    lines.append("| 端子カード | レア | 区分 | 提示 | 取得 | ピック率 | 山札率 | 発動率 | 勝率(GPU) | フラグ |")
    lines.append("|---|---|---|---:|---:|---:|---:|---:|---:|---|")
    for c in top_cards:
        wrs = f"{100*c['win_rate']:.1f}% ({c['lift_pp']:+.1f}pp)" if c["win_rate"] != "" else "—"
        lines.append(
            f"| 〈{c['id']}〉 | {c['rarity']} | {c['tag']} | {c['offered']} | {c['acquired']} | "
            f"{100*c['pick_rate']:.1f}% | {100*c['deck_rate']:.1f}% | {100*c['fire_rate']:.1f}% | {wrs} | {c['flag'] or '—'} |"
        )
    lines.append("")

    lines.append("### 端子カード 低ピック率 / 死に枠 Bottom 15（基本端子除く）")
    lines.append("")
    lines.append("| 端子カード | レア | 区分 | 提示 | 取得 | ピック率 | 山札率 | 発動率 | フラグ |")
    lines.append("|---|---|---|---:|---:|---:|---:|---:|---|")
    for c in bot_cards:
        lines.append(
            f"| 〈{c['id']}〉 | {c['rarity']} | {c['tag']} | {c['offered']} | {c['acquired']} | "
            f"{100*c['pick_rate']:.1f}% | {100*c['deck_rate']:.1f}% | {100*c['fire_rate']:.1f}% | {c['flag'] or '—'} |"
        )
    lines.append("")

    lines.append("### 武器のシェア＆勝率")
    lines.append("")
    lines.append("| 武器 | 家系 | Tier | 取得数 | 取得勝率 | リフト | 最終装備数 | 最終シェア | 最終装備勝率 | フラグ |")
    lines.append("|---|---|---:|---:|---:|---:|---:|---:|---:|---|")
    for w in weapon_rows:
        lines.append(
            f"| 〈{w['id']}〉 | {w['family'] or '—'} | {w['tier']} | {w['acquired']} | "
            f"{100*w['win_rate']:.1f}% | {w['lift_pp']:+.2f} pp | {w['final_equipped']} | "
            f"{100*w['final_share']:.1f}% | {100*w['final_win_rate']:.1f}% | {w['flag'] or '—'} |"
        )
    lines.append("")

    lines.append("### 賽のシェア＆勝率")
    lines.append("")
    lines.append("| 賽 | レア | 提示 | 取得 | ピック率 | 最終装備数 | 最終シェア | 最終勝率 | リフト | フラグ |")
    lines.append("|---|---|---:|---:|---:|---:|---:|---:|---:|---|")
    for d in dice_rows:
        lines.append(
            f"| 〈{d['id']}〉 | {d['rarity']} | {d['offered']} | {d['acquired']} | "
            f"{100*d['pick_rate']:.1f}% | {d['final_equipped']} | {100*d['final_share']:.1f}% | "
            f"{100*d['final_win_rate']:.1f}% | {d['lift_pp']:+.2f} pp | {d['flag'] or '—'} |"
        )
    lines.append("")

    lines.append("### 消耗品の採用率＆勝率（上位 15）")
    lines.append("")
    lines.append("| 消耗品 | 分類 | レア | 提示 | 取得 | ピック率 | 所持ラン率 | 勝率 | リフト |")
    lines.append("|---|---|---|---:|---:|---:|---:|---:|---:|")
    for c in cons_rows[:15]:
        lines.append(
            f"| 〈{c['id']}〉 | {c['family'] or '—'} | {c['rarity']} | {c['offered']} | {c['acquired']} | "
            f"{100*c['pick_rate']:.1f}% | {100*c['own_rate']:.1f}% | {100*c['win_rate']:.1f}% | {c['lift_pp']:+.2f} pp |"
        )
    lines.append("")

    # ⑥ 経済・商店・休憩・リロール・抱え落ち診断
    lines.append("## 6. 経済・商店・休憩・リロール・抱え落ち診断")
    lines.append("")
    lines.append("| 指標 | 値 |")
    lines.append("|---|---:|")
    lines.append(f"| 総獲得ゴールド平均 / 総支出平均 | `{ec['gold_gained_mean']:.1f} G` / `{ec['coins_spent_mean']:.1f} G` |")
    lines.append(f"| 終了時残金平均（全体 / 勝利 / 敗北） | `{ec['final_coins_mean_all']:.1f} G` / `{ec['final_coins_mean_win']:.1f} G` / `{ec['final_coins_mean_loss']:.1f} G` |")
    lines.append(f"| 最大所持金平均 | `{ec['peak_coins_mean']:.1f} G` |")
    lines.append(f"| 商店訪問平均 / 購入数平均（うちパッシブ） | `{ec['shop_visits_mean']:.2f}` 回 / `{ec['shop_purchases_mean']:.2f}` 品（`{ec['shop_buy_passive_mean']:.2f}`） |")
    lines.append(f"| 商店リロール平均回数 / リロール支出平均 | `{ec['shop_rerolls_mean']:.2f}` 回 / `{ec['shop_reroll_coins_mean']:.1f} G` |")
    lines.append(f"| 休憩マス訪問平均 | `{ec['rest_visits_mean']:.2f}` 回 |")
    lines.append(f"| 秘宝取得数（全体平均 / 勝利平均 / 勝利 P90 / 敗北平均） | `{ec['relics_mean_all']:.1f}` / `{ec['relics_mean_win']:.1f}` / `{ec['relics_p90_win']:.0f}` / `{ec['relics_mean_loss']:.1f}` |")
    lines.append(f"| 強盗（試行 / 勝利 / 敗北） | `{ec['robbery_attempts']}` / `{ec['robbery_wins']}` / `{ec['robbery_losses']}` |")
    lines.append(f"| 〈門〉到達 / 血の代償 / 秘宝奉納 / 転送 | `{ec['gate_reached']}` / `{ec['gate_blood_paid']}` / `{ec['gate_relics_paid']}` / `{ec['gate_transfer_paid']}` |")
    lines.append(
        f"| 敗北ラン最終スナップショット（ボス・層突入時）回復薬所持 | `{ec['loss_last_snap_held_heal_runs']}` / `{ov['losses']}` (`{100*ec['loss_last_snap_held_heal_rate']:.1f}%`) |"
    )
    lines.append(
        f"| 敗北ラン最終スナップショット（ボス・層突入時）護符所持 | `{ec['loss_last_snap_held_def_runs']}` / `{ov['losses']}` (`{100*ec['loss_last_snap_held_def_rate']:.1f}%`) |"
    )
    lines.append("")

    if gpu_diag and gpu_diag.get("held_on_death_lines"):
        lines.append("### GpuSim `--diag-balance` 併録（死亡瞬間・抱え落ち消耗品）")
        lines.append("")
        lines.extend(gpu_diag["held_on_death_lines"])
        lines.append("")

    return "\n".join(lines) + "\n"


def parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    default_workers = min(16, max(1, os.cpu_count() or 4))
    ap = argparse.ArgumentParser(
        description="難易度 0 ローカル総合バランス計測・レポート生成ツール (DiceBoundHeadless 並列駆動)"
    )
    ap.add_argument("--runs", type=int, default=2000, help="総ラン数 (既定 2000、本番推奨 10000)")
    ap.add_argument("--seed0", type=int, default=DEFAULT_SEED0, help="開始シード (既定 150000000、4000000 未満は拒否)")
    ap.add_argument("--workers", type=int, default=default_workers, help=f"並列ワーカー数 (既定 {default_workers})")
    ap.add_argument("--weights", default="", help="任意の Ultra 重みファイル (.bytes) パス")
    ap.add_argument("--enemies-json", default="", help="任意の enemies.json パス (Assets を書き換えずに非破壊試算)")
    ap.add_argument("--meta-mode", choices=["standard", "off"], default="standard", help="整備盤モード (standard=9/9, off=0/9)")
    ap.add_argument("--out", required=True, help="出力ディレクトリ")
    ap.add_argument("--label", default="d0_balance", help="この計測条件のラベル名")
    ap.add_argument("--bot", choices=["ultra", "super", "optimal", "naive", "super_v2", "optimal_v2"], default="ultra", help="使用 BOT (既定 ultra)")
    ap.add_argument("--ultra-temp-macro", type=float, default=None, help="Ultra 弱体化ノブ: マクロ温度 (未指定=プリセット既定)")
    ap.add_argument("--ultra-temp-wire", type=float, default=None, help="Ultra 弱体化ノブ: 戦闘温度 (未指定=プリセット既定)")
    ap.add_argument("--ultra-temp-nav", type=float, default=None, help="Ultra 弱体化ノブ: 航行温度 (未指定=プリセット既定)")
    ap.add_argument("--ultra-logit-cap", type=float, default=None, help="Ultra 弱体化ノブ: 悪手上限カット Δlogit (未指定=プリセット既定)")
    ap.add_argument("--ultra-knowledge-sigma", type=float, default=None, help="Ultra 弱体化ノブ: ラン固定アイテム認識バイアス σ (未指定=プリセット既定)")
    ap.add_argument("--ultra-shop-reroll-cap", type=int, default=None, help="Ultra 弱体化ノブ: 1店舗あたり非 argmax リロール上限 (未指定=プリセット既定)")
    ap.add_argument("--rebuild-headless", action="store_true", help="最新 Assets から DiceBoundHeadless.exe を事前再ビルド")
    ap.add_argument("--headless-exe", default="", help="明示的な DiceBoundHeadless.exe パス (任意)")
    ap.add_argument("--learning-dir", default="", help="band_0 学習データディレクトリ (省略時自動検出)")
    ap.add_argument("--gpu-sim", default="", help="任意の別 GpuSim.exe パス (指定時は --diag-balance も追加実行)")
    ap.add_argument("--keep-chunks", action="store_true", help="ワーカー生出力 (_chunks/) を保持する")
    return ap.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    configure_stdio()
    args = parse_args(argv)

    if args.seed0 < MIN_ALLOWED_SEED:
        print(
            f"[ERROR] --seed0={args.seed0} は拒否されました。"
            f"0..{MIN_ALLOWED_SEED - 1:,} は最終試験帯域のため禁止です (seed0 >= {MIN_ALLOWED_SEED:,} を指定してください)。",
            file=sys.stderr,
        )
        return 2
    if args.runs <= 0:
        print(f"[ERROR] --runs は 1 以上を指定してください (指定値: {args.runs})", file=sys.stderr)
        return 2
    if args.workers <= 0:
        print(f"[ERROR] --workers は 1 以上を指定してください (指定値: {args.workers})", file=sys.stderr)
        return 2

    repo_root = find_repo_root()
    common_root = find_git_common_root(repo_root)
    protected_roots = [r for r in (repo_root, common_root) if r]

    out_dir = os.path.abspath(args.out)
    assert_not_protected(out_dir, protected_roots)
    os.makedirs(out_dir, exist_ok=True)

    learning_dir = resolve_learning_dir(repo_root, common_root, args.learning_dir)
    stage_dir = os.path.join(out_dir, "_stage_headless")
    chunks_dir = os.path.join(out_dir, "_chunks")
    assert_not_protected(stage_dir, protected_roots)
    assert_not_protected(chunks_dir, protected_roots)

    try:
        staged_exe, weights_info = stage_headless_runtime(
            repo_root=repo_root,
            common_root=common_root,
            stage_dir=stage_dir,
            headless_exe_arg=args.headless_exe,
            rebuild_headless=args.rebuild_headless,
            weights_arg=args.weights,
            learning_dir=learning_dir,
            protected_roots=protected_roots,
            enemies_json_arg=args.enemies_json,
        )
        if os.path.exists(chunks_dir):
            shutil.rmtree(chunks_dir)
        os.makedirs(chunks_dir, exist_ok=True)

        extra_cfg: list[tuple[str, str]] = []
        if args.meta_mode == "off":
            extra_cfg.append(("metaBuffMode", "0"))
        if args.ultra_temp_macro is not None:
            extra_cfg.append(("ultraTempMacro", f"{args.ultra_temp_macro:g}"))
        if args.ultra_temp_wire is not None:
            extra_cfg.append(("ultraTempWire", f"{args.ultra_temp_wire:g}"))
        if args.ultra_temp_nav is not None:
            extra_cfg.append(("ultraTempNav", f"{args.ultra_temp_nav:g}"))
        if args.ultra_logit_cap is not None:
            extra_cfg.append(("ultraLogitCap", f"{args.ultra_logit_cap:g}"))
        if args.ultra_knowledge_sigma is not None:
            extra_cfg.append(("ultraKnowledgeSigma", f"{args.ultra_knowledge_sigma:g}"))
        if args.ultra_shop_reroll_cap is not None:
            extra_cfg.append(("ultraShopRerollCap", str(args.ultra_shop_reroll_cap)))

        responses, raw_runs, elapsed = run_parallel_headless(
            exe_path=staged_exe,
            chunks_dir=chunks_dir,
            runs=args.runs,
            seed0=args.seed0,
            workers=args.workers,
            label=args.label,
            bot=args.bot,
            use_custom_weights=bool(args.weights),
            extra_cfg=extra_cfg or None,
        )

        gpu_diag = None
        if args.gpu_sim:
            gpu_diag = run_optional_gpu_diag(
                gpu_sim_exe=args.gpu_sim,
                repo_root=repo_root,
                out_dir=out_dir,
                runs=args.runs,
                seed0=args.seed0,
                bot=args.bot,
                weights_path=args.weights or (weights_info["path"] if weights_info else None),
                learning_dir=learning_dir,
                protected_roots=protected_roots,
            )

        summary = aggregate_and_export(
            out_dir=out_dir,
            repo_root=repo_root,
            responses=responses,
            raw_runs=raw_runs,
            elapsed=elapsed,
            args=args,
            weights_info=weights_info,
            learning_dir=learning_dir,
            gpu_diag=gpu_diag,
        )

        ov = summary["overall"]
        print(
            f"[done] {args.label}: 勝率 {ov['win_rate_pct']:.2f}% ({ov['wins']}/{summary['meta']['runs_valid']}, "
            f"95% CI [{ov['ci95_low_pct']:.2f}%, {ov['ci95_high_pct']:.2f}%]) | "
            f"8軸多様性 {summary['axes']['shannon_diversity_pct']:.1f}% | 出力先: {out_dir}"
        )
        return 0
    finally:
        if os.path.exists(stage_dir):
            shutil.rmtree(stage_dir, ignore_errors=True)
        if not args.keep_chunks and os.path.exists(chunks_dir):
            shutil.rmtree(chunks_dir, ignore_errors=True)
        gpu_work = os.path.join(out_dir, "_gpu_diag_work")
        if os.path.exists(gpu_work):
            shutil.rmtree(gpu_work, ignore_errors=True)


if __name__ == "__main__":
    raise SystemExit(main())
