#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""難易度 0 同シード A/B 比較ツール (McNemar 検定・層別・軸別・品目リフト・敵危険度変動)。

2 つの `collect_balance.py` 出力ディレクトリ (`--a <before_dir> --b <after_dir>`) を読み込み、
共通シードで突き合わせて `ab_report.md` と `ab_diff.json` を生成する。

依存: Python 3.12 標準ライブラリ + numpy のみ (pandas / matplotlib 不要)。
"""
from __future__ import annotations

import argparse
import collections
import csv
import json
import math
import os
import sys
from typing import Any

import numpy as np

Z_95 = 1.959963984540054
RANKED_AXES = ["会心", "出血", "毒", "臨界", "充電", "シールド", "山札", "援護"]
LEGACY_ROLE_AXIS = "役"
ACTIVE_DEPTHS = [(1, "1層"), (3, "3層(画面2層)"), (5, "5層(画面3層)"), (6, "6層(画面4層)"), (7, "7層(決戦)")]


def configure_stdio() -> None:
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", line_buffering=True)
        except Exception:
            pass


def load_json(path: str) -> dict[str, Any]:
    if not os.path.isfile(path):
        return {}
    with open(path, encoding="utf-8-sig") as f:
        return json.load(f)


def load_csv(path: str) -> list[dict[str, str]]:
    if not os.path.isfile(path):
        return []
    with open(path, encoding="utf-8-sig", newline="") as f:
        return list(csv.DictReader(f))


def to_int(val: Any, default: int = 0) -> int:
    try:
        if val is None or val == "":
            return default
        return int(float(val))
    except (TypeError, ValueError):
        return default


def to_float(val: Any, default: float | None = 0.0) -> float | None:
    try:
        if val is None or val == "":
            return default
        v = float(val)
        return default if (math.isnan(v) or math.isinf(v)) else v
    except (TypeError, ValueError):
        return default


def mcnemar_exact_p(only_a: int, only_b: int) -> float:
    """正確両側二項検定による McNemar p 値 (d <= 1000 は厳密組合せ和、d > 1000 は対数ガンマ和)。"""
    d = only_a + only_b
    if d <= 0:
        return 1.0
    k = min(only_a, only_b)
    if d <= 1000:
        tail_sum = sum(math.comb(d, i) for i in range(k + 1))
        p = 2.0 * math.ldexp(float(tail_sum), -d)
        return min(1.0, max(0.0, p))
    log_half = math.log(0.5)
    lg_d1 = math.lgamma(d + 1)
    log_terms = [
        lg_d1 - math.lgamma(i + 1) - math.lgamma(d - i + 1) + d * log_half
        for i in range(k + 1)
    ]
    m_log = max(log_terms)
    tail = math.exp(m_log) * sum(math.exp(lt - m_log) for lt in log_terms)
    return min(1.0, max(0.0, 2.0 * tail))


def compute_paired_mcnemar(wins_a: list[int], wins_b: list[int]) -> dict[str, Any]:
    """同シード対比較の McNemar 統計量・正確 p 値・連続補正 χ²・95% CI を厳密計算する。"""
    n = len(wins_a)
    if n == 0 or len(wins_b) != n:
        return {
            "n": 0,
            "wins_a": 0,
            "wins_b": 0,
            "rate_a": 0.0,
            "rate_b": 0.0,
            "rate_a_pct": 0.0,
            "rate_b_pct": 0.0,
            "both_win": 0,
            "both_lose": 0,
            "only_a": 0,
            "only_b": 0,
            "discordant": 0,
            "net_wins": 0,
            "diff_pp": 0.0,
            "se_paired_pp": 0.0,
            "ci95_low_pp": 0.0,
            "ci95_high_pp": 0.0,
            "z_score": 0.0,
            "chi2": 0.0,
            "p_chi2": 1.0,
            "chi2_cc": 0.0,
            "p_chi2_cc": 1.0,
            "p_exact": 1.0,
            "verdict": "共通シードなし",
        }

    both_win = sum(1 for a, b in zip(wins_a, wins_b) if a == 1 and b == 1)
    both_lose = sum(1 for a, b in zip(wins_a, wins_b) if a == 0 and b == 0)
    only_a = sum(1 for a, b in zip(wins_a, wins_b) if a == 1 and b == 0)
    only_b = sum(1 for a, b in zip(wins_a, wins_b) if a == 0 and b == 1)
    wa = both_win + only_a
    wb = both_win + only_b
    d = only_a + only_b
    net = only_b - only_a

    ra = wa / float(n)
    rb = wb / float(n)
    diff = net / float(n)
    if n > 1:
        var_d = max(0.0, (float(d) - (float(net) ** 2) / float(n)) / float(n - 1))
        se = math.sqrt(var_d / float(n))
    else:
        se = 0.0

    ci_lo = diff - Z_95 * se
    ci_hi = diff + Z_95 * se

    if d > 0:
        z = float(net) / math.sqrt(float(d))
        chi2 = z * z
        p_chi2 = math.erfc(abs(z) / math.sqrt(2.0))
        chi2_cc = (max(0.0, abs(net) - 1.0) ** 2) / float(d)
        p_chi2_cc = math.erfc(math.sqrt(chi2_cc / 2.0))
        p_exact = mcnemar_exact_p(only_a, only_b)
    else:
        z = 0.0
        chi2 = 0.0
        p_chi2 = 1.0
        chi2_cc = 0.0
        p_chi2_cc = 1.0
        p_exact = 1.0

    if p_exact < 0.05 and net > 0:
        verdict = "B が統計的に有意に上昇 (p_exact < 0.05)"
    elif p_exact < 0.05 and net < 0:
        verdict = "B が統計的に有意に低下 (p_exact < 0.05)"
    elif net == 0:
        verdict = "同率 (差なし)"
    else:
        verdict = "有意差なし (p_exact >= 0.05)"

    return {
        "n": n,
        "wins_a": wa,
        "wins_b": wb,
        "rate_a": round(ra, 6),
        "rate_b": round(rb, 6),
        "rate_a_pct": round(100.0 * ra, 3),
        "rate_b_pct": round(100.0 * rb, 3),
        "both_win": both_win,
        "both_lose": both_lose,
        "only_a": only_a,
        "only_b": only_b,
        "discordant": d,
        "net_wins": net,
        "diff_pp": round(100.0 * diff, 4),
        "se_paired_pp": round(100.0 * se, 4),
        "ci95_low_pp": round(100.0 * ci_lo, 4),
        "ci95_high_pp": round(100.0 * ci_hi, 4),
        "z_score": round(z, 4),
        "chi2": round(chi2, 4),
        "p_chi2": round(p_chi2, 6),
        "chi2_cc": round(chi2_cc, 4),
        "p_chi2_cc": round(p_chi2_cc, 6),
        "p_exact": round(p_exact, 6),
        "verdict": verdict,
    }


def stage_depth_of(row: dict[str, str]) -> int:
    st = row.get("death_stage", "")
    if st == "clear":
        return 8
    for prefix, dep in (("1F", 1), ("2F", 2), ("3F", 3), ("4F", 4), ("5F", 5), ("6F", 6), ("7F", 7)):
        if st.startswith(prefix):
            return dep
    df = to_int(row.get("death_floor", 0))
    return df if df > 0 else 1


def compute_floor_diffs(rows_a: list[dict[str, str]], rows_b: list[dict[str, str]]) -> list[dict[str, Any]]:
    na = len(rows_a)
    nb = len(rows_b)
    cnt_a = collections.Counter(stage_depth_of(r) for r in rows_a)
    cnt_b = collections.Counter(stage_depth_of(r) for r in rows_b)

    out = []
    alive_a, alive_b = na, nb
    for dep, label in ACTIVE_DEPTHS:
        if dep == 3:
            alive_a -= cnt_a.get(2, 0)
            alive_b -= cnt_b.get(2, 0)
        elif dep == 5:
            alive_a -= cnt_a.get(4, 0)
            alive_b -= cnt_b.get(4, 0)
        da = cnt_a.get(dep, 0)
        db = cnt_b.get(dep, 0)
        reach_a = alive_a / float(na) if na > 0 else 0.0
        reach_b = alive_b / float(nb) if nb > 0 else 0.0
        dr_a = da / float(alive_a) if alive_a > 0 else 0.0
        dr_b = db / float(alive_b) if alive_b > 0 else 0.0
        out.append({
            "depth": dep,
            "label": label,
            "reach_a": alive_a,
            "reach_b": alive_b,
            "reach_rate_a_pct": round(100.0 * reach_a, 2),
            "reach_rate_b_pct": round(100.0 * reach_b, 2),
            "reach_diff_pp": round(100.0 * (reach_b - reach_a), 2),
            "deaths_a": da,
            "deaths_b": db,
            "death_rate_a_pct": round(100.0 * dr_a, 2),
            "death_rate_b_pct": round(100.0 * dr_b, 2),
            "death_rate_diff_pp": round(100.0 * (dr_b - dr_a), 2),
        })
        alive_a -= da
        alive_b -= db
    return out


def compute_axis_diffs(rows_a: list[dict[str, str]], rows_b: list[dict[str, str]]) -> dict[str, Any]:
    na, nb = len(rows_a), len(rows_b)
    ar_a = collections.Counter(r.get("primary_axis") or "(軸なし)" for r in rows_a)
    aw_a = collections.Counter(r.get("primary_axis") or "(軸なし)" for r in rows_a if to_int(r.get("win")) == 1)
    ar_b = collections.Counter(r.get("primary_axis") or "(軸なし)" for r in rows_b)
    aw_b = collections.Counter(r.get("primary_axis") or "(軸なし)" for r in rows_b if to_int(r.get("win")) == 1)

    legacy_a = ar_a.get(LEGACY_ROLE_AXIS, 0) > 0
    legacy_b = ar_b.get(LEGACY_ROLE_AXIS, 0) > 0

    def shannon_axes_of(cnt: collections.Counter) -> list[str]:
        # 旧 before CSV 等で第8軸が「役」のみの場合は、その側のシャノン多様性を旧8軸で互換算出する
        if cnt.get("援護", 0) == 0 and cnt.get(LEGACY_ROLE_AXIS, 0) > 0:
            return [LEGACY_ROLE_AXIS if ax == "援護" else ax for ax in RANKED_AXES]
        return list(RANKED_AXES)

    def shannon(cnt: collections.Counter, axes: list[str]) -> float:
        tot = sum(cnt.get(ax, 0) for ax in axes)
        if tot <= 0:
            return 0.0
        ent = 0.0
        for ax in axes:
            p = cnt.get(ax, 0) / float(tot)
            if p > 1e-12:
                ent -= p * math.log(p)
        return ent / math.log(len(axes))

    sh_a = shannon(ar_a, shannon_axes_of(ar_a))
    sh_b = shannon(ar_b, shannon_axes_of(ar_b))

    display_axes = list(RANKED_AXES)
    if legacy_a or legacy_b:
        display_axes.append(LEGACY_ROLE_AXIS)
    display_axes.append("(軸なし)")

    rows = []
    for ax in display_axes:
        ca, wa = ar_a.get(ax, 0), aw_a.get(ax, 0)
        cb, wb = ar_b.get(ax, 0), aw_b.get(ax, 0)
        sha = ca / float(na) if na > 0 else 0.0
        shb = cb / float(nb) if nb > 0 else 0.0
        wra = wa / float(ca) if ca > 0 else 0.0
        wrb = wb / float(cb) if cb > 0 else 0.0
        rows.append({
            "axis": ax,
            "runs_a": ca,
            "runs_b": cb,
            "share_a_pct": round(100.0 * sha, 2),
            "share_b_pct": round(100.0 * shb, 2),
            "share_diff_pp": round(100.0 * (shb - sha), 2),
            "win_rate_a_pct": round(100.0 * wra, 2),
            "win_rate_b_pct": round(100.0 * wrb, 2),
            "win_rate_diff_pp": round(100.0 * (wrb - wra), 2) if (ca > 0 and cb > 0) else 0.0,
        })
    return {
        "shannon_a_pct": round(100.0 * sh_a, 2),
        "shannon_b_pct": round(100.0 * sh_b, 2),
        "shannon_diff_pp": round(100.0 * (sh_b - sh_a), 2),
        "legacy_role_in_a": legacy_a,
        "legacy_role_in_b": legacy_b,
        "rows": rows,
    }


def compare_item_tiers(
    rows_a: list[dict[str, str]],
    rows_b: list[dict[str, str]],
    min_samples: int,
    id_col: str = "id",
) -> dict[str, Any]:
    ma = {r[id_col]: r for r in rows_a if r.get(id_col)}
    mb = {r[id_col]: r for r in rows_b if r.get(id_col)}
    all_ids = sorted(set(ma.keys()) | set(mb.keys()))
    merged = []
    for iid in all_ids:
        ra = ma.get(iid, {})
        rb = mb.get(iid, {})
        acq_a = to_int(ra.get("acquired"))
        acq_b = to_int(rb.get("acquired"))
        off_a = to_int(ra.get("offered"))
        off_b = to_int(rb.get("offered"))
        pr_a = to_float(ra.get("pick_rate"), 0.0) or 0.0
        pr_b = to_float(rb.get("pick_rate"), 0.0) or 0.0
        wr_a = to_float(ra.get("win_rate"), None)
        wr_b = to_float(rb.get("win_rate"), None)
        lift_a = to_float(ra.get("lift_pp"), None)
        lift_b = to_float(rb.get("lift_pp"), None)
        has_lift = (lift_a is not None) and (lift_b is not None) and (acq_a >= min_samples) and (acq_b >= min_samples)
        lift_diff = round((lift_b - lift_a), 3) if (lift_a is not None and lift_b is not None) else None
        entry = {
            "id": iid,
            "axis": rb.get("axis") or ra.get("axis") or "",
            "rarity": rb.get("rarity") or ra.get("rarity") or "",
            "offered_a": off_a,
            "offered_b": off_b,
            "acquired_a": acq_a,
            "acquired_b": acq_b,
            "pick_rate_a_pct": round(100.0 * pr_a, 2),
            "pick_rate_b_pct": round(100.0 * pr_b, 2),
            "pick_rate_diff_pp": round(100.0 * (pr_b - pr_a), 2),
            "win_rate_a_pct": round(100.0 * wr_a, 2) if wr_a is not None else None,
            "win_rate_b_pct": round(100.0 * wr_b, 2) if wr_b is not None else None,
            "lift_a_pp": round(lift_a, 2) if lift_a is not None else None,
            "lift_b_pp": round(lift_b, 2) if lift_b is not None else None,
            "lift_diff_pp": lift_diff,
            "qualified": has_lift,
        }
        if "fire_rate" in ra or "fire_rate" in rb:
            fr_a = to_float(ra.get("fire_rate"), 0.0) or 0.0
            fr_b = to_float(rb.get("fire_rate"), 0.0) or 0.0
            dr_a = to_float(ra.get("deck_rate"), 0.0) or 0.0
            dr_b = to_float(rb.get("deck_rate"), 0.0) or 0.0
            entry["fire_rate_a_pct"] = round(100.0 * fr_a, 2)
            entry["fire_rate_b_pct"] = round(100.0 * fr_b, 2)
            entry["fire_rate_diff_pp"] = round(100.0 * (fr_b - fr_a), 2)
            entry["deck_rate_a_pct"] = round(100.0 * dr_a, 2)
            entry["deck_rate_b_pct"] = round(100.0 * dr_b, 2)
            entry["deck_rate_diff_pp"] = round(100.0 * (dr_b - dr_a), 2)
        if "final_share" in ra or "final_share" in rb:
            fs_a = to_float(ra.get("final_share"), 0.0) or 0.0
            fs_b = to_float(rb.get("final_share"), 0.0) or 0.0
            entry["final_share_a_pct"] = round(100.0 * fs_a, 2)
            entry["final_share_b_pct"] = round(100.0 * fs_b, 2)
            entry["final_share_diff_pp"] = round(100.0 * (fs_b - fs_a), 2)
        merged.append(entry)

    qual = [x for x in merged if x["qualified"] and x["lift_diff_pp"] is not None]
    if qual:
        top15 = sorted(qual, key=lambda x: (-x["lift_diff_pp"], -x["acquired_b"], x["id"]))[:15]
        bot15 = sorted(qual, key=lambda x: (x["lift_diff_pp"], -x["acquired_b"], x["id"]))[:15]
        metric_used = "lift_diff_pp"
    else:
        # カード等 CPU 単体で win_rate が未取得または標本未満の場合は pick_rate 変動で並べる
        qual_pr = [x for x in merged if (x["offered_a"] >= min_samples or x["offered_b"] >= min_samples)]
        if not qual_pr:
            qual_pr = [x for x in merged if (x["offered_a"] > 0 or x["offered_b"] > 0)]
        top15 = sorted(qual_pr, key=lambda x: (-x["pick_rate_diff_pp"], -x["acquired_b"], x["id"]))[:15]
        bot15 = sorted(qual_pr, key=lambda x: (x["pick_rate_diff_pp"], -x["acquired_b"], x["id"]))[:15]
        metric_used = "pick_rate_diff_pp"

    return {
        "metric": metric_used,
        "qualified_count": len(qual),
        "top15": top15,
        "bottom15": bot15,
        "all": merged,
    }


def compare_enemies(rows_a: list[dict[str, str]], rows_b: list[dict[str, str]]) -> dict[str, Any]:
    ma = {r["enemy_id"]: r for r in rows_a if r.get("enemy_id")}
    mb = {r["enemy_id"]: r for r in rows_b if r.get("enemy_id")}
    all_ids = sorted(set(ma.keys()) | set(mb.keys()))
    merged = []
    for eid in all_ids:
        ra = ma.get(eid, {})
        rb = mb.get(eid, {})
        enc_a = to_int(ra.get("encounters"))
        enc_b = to_int(rb.get("encounters"))
        ka = to_int(ra.get("kills_player"))
        kb = to_int(rb.get("kills_player"))
        fa = (to_float(ra.get("fatality_rate"), 0.0) or 0.0) * 100.0
        fb = (to_float(rb.get("fatality_rate"), 0.0) or 0.0) * 100.0
        sa = (to_float(ra.get("share_of_all_deaths"), 0.0) or 0.0) * 100.0
        sb = (to_float(rb.get("share_of_all_deaths"), 0.0) or 0.0) * 100.0
        merged.append({
            "enemy_id": eid,
            "display_name": rb.get("display_name") or ra.get("display_name") or eid,
            "floor": to_int(rb.get("floor") or ra.get("floor"), -1),
            "is_boss": to_int(rb.get("is_boss") or ra.get("is_boss")),
            "encounters_a": enc_a,
            "encounters_b": enc_b,
            "kills_a": ka,
            "kills_b": kb,
            "kills_diff": kb - ka,
            "fatality_a_pct": round(fa, 2),
            "fatality_b_pct": round(fb, 2),
            "fatality_diff_pp": round(fb - fa, 2),
            "death_share_a_pct": round(sa, 2),
            "death_share_b_pct": round(sb, 2),
            "death_share_diff_pp": round(sb - sa, 2),
        })
    active = [x for x in merged if (x["kills_a"] > 0 or x["kills_b"] > 0)]
    if not active:
        active = merged
    more_dangerous = sorted(active, key=lambda x: (-x["fatality_diff_pp"], -x["kills_diff"], x["enemy_id"]))[:15]
    less_dangerous = sorted(active, key=lambda x: (x["fatality_diff_pp"], x["kills_diff"], x["enemy_id"]))[:15]
    return {
        "more_dangerous_top15": more_dangerous,
        "less_dangerous_top15": less_dangerous,
        "all": merged,
    }


def compute_economy_diff(rows_a: list[dict[str, str]], rows_b: list[dict[str, str]]) -> dict[str, Any]:
    def mean_col(rows: list[dict[str, str]], col: str) -> float:
        if not rows:
            return 0.0
        vals = [to_float(r.get(col), 0.0) or 0.0 for r in rows]
        return float(np.mean(vals))

    cols = [
        ("gold_gained", "総獲得ゴールド"),
        ("coins_spent", "総支出"),
        ("final_coins", "終了時残金"),
        ("shop_visits", "商店訪問回数"),
        ("shop_purchases", "商店購入数"),
        ("shop_buy_passive", "商店パッシブ購入数"),
        ("shop_rerolls", "商店リロール回数"),
        ("rest_visits", "休憩マス訪問回数"),
        ("relic_count", "取得秘宝数"),
        ("total_turns", "総戦闘ターン"),
        ("total_combats", "総戦闘回数"),
    ]
    out = {}
    for col, label in cols:
        ma = mean_col(rows_a, col)
        mb = mean_col(rows_b, col)
        out[col] = {
            "label": label,
            "a": round(ma, 2),
            "b": round(mb, 2),
            "diff": round(mb - ma, 2),
        }
    return out


def render_ab_report(diff: dict[str, Any]) -> str:
    ma = diff["meta"]["a"]
    mb = diff["meta"]["b"]
    mc = diff["mcnemar"]
    la = diff["meta"]["label_a"]
    lb = diff["meta"]["label_b"]

    lines: list[str] = []
    lines.append(f"# 難易度 0 同シード A/B 比較レポート: `{lb}` vs `{la}`")
    lines.append("")
    lines.append("## 1. 比較メタ情報＆データ整合")
    lines.append("")
    lines.append(f"- **A (基準)**: `{la}` (`{diff['meta']['dir_a']}` / 有効 `{diff['meta']['valid_a']:,}` ラン)")
    lines.append(f"- **B (比較)**: `{lb}` (`{diff['meta']['dir_b']}` / 有効 `{diff['meta']['valid_b']:,}` ラン)")
    lines.append(
        f"- **共通有効シード**: **`{mc['n']:,}` 組**（A のみ `{diff['meta']['only_in_a']:,}` / B のみ `{diff['meta']['only_in_b']:,}` / "
        f"完全同一挙動率 `{diff['meta']['identical_run_pct']:.1f}%`）"
    )
    lines.append(f"- **items.json SHA256**: A=`{ma.get('items_json_sha256', '')[:16]}` / B=`{mb.get('items_json_sha256', '')[:16]}` "
                 f"({'一致' if ma.get('items_json_sha256') == mb.get('items_json_sha256') else '変更あり'})")
    lines.append(f"- **enemies.json SHA256**: A=`{ma.get('enemies_json_sha256', '')[:16]}` / B=`{mb.get('enemies_json_sha256', '')[:16]}` "
                 f"({'一致' if ma.get('enemies_json_sha256') == mb.get('enemies_json_sha256') else '変更あり'})")
    wa_sha = ((ma.get("weights") or {}).get("sha256") or "")[:16]
    wb_sha = ((mb.get("weights") or {}).get("sha256") or "")[:16]
    lines.append(f"- **重み SHA256**: A=`{wa_sha}` / B=`{wb_sha}` ({'一致' if wa_sha == wb_sha else '変更あり'})")
    lines.append("")

    # McNemar
    lines.append("## 2. 全体勝率・同シード対比較（McNemar 検定）")
    lines.append("")
    lines.append("| 指標 | 値 |")
    lines.append("|---|---:|")
    lines.append(f"| A (`{la}`) 勝率 | `{mc['rate_a_pct']:.2f}%` (`{mc['wins_a']:,} / {mc['n']:,}`) |")
    lines.append(f"| B (`{lb}`) 勝率 | `{mc['rate_b_pct']:.2f}%` (`{mc['wins_b']:,} / {mc['n']:,}`) |")
    lines.append(f"| 勝率差 B − A | **`{mc['diff_pp']:+.2f} pp`** (95% CI: `[{mc['ci95_low_pp']:+.2f}, {mc['ci95_high_pp']:+.2f}] pp`, SE=`{mc['se_paired_pp']:.3f} pp`) |")
    lines.append(f"| 2×2 分割表 | 両勝 `{mc['both_win']:,}` / **B のみ勝 (`only_b`) `{mc['only_b']:,}`** / **A のみ勝 (`only_a`) `{mc['only_a']:,}`** / 両敗 `{mc['both_lose']:,}` |")
    lines.append(f"| McNemar 正確両側 p 値 (`p_exact`) | `{mc['p_exact']:.6f}` |")
    lines.append(f"| McNemar 連続補正 χ² (`chi2_cc` / `p_chi2_cc`) | `{mc['chi2_cc']:.4f}` (`p={mc['p_chi2_cc']:.6f}`) |")
    lines.append(f"| McNemar z 値 (無補正) | `{mc['z_score']:+.3f}` (`p={mc['p_chi2']:.6f}`) |")
    lines.append(f"| **判定** | **{mc['verdict']}** |")
    lines.append("")

    # 層別到達率差
    lines.append("## 3. 層別到達率・到達者死亡率の変動（共通シード）")
    lines.append("")
    lines.append("| 層 | 到達率 A | 到達率 B | 到達率差 | 死亡率 A | 死亡率 B | 死亡率差 |")
    lines.append("|---|---:|---:|---:|---:|---:|---:|")
    for fl in diff["floors"]:
        lines.append(
            f"| {fl['label']} | {fl['reach_rate_a_pct']:.1f}% | {fl['reach_rate_b_pct']:.1f}% | "
            f"{fl['reach_diff_pp']:+.2f} pp | {fl['death_rate_a_pct']:.1f}% | {fl['death_rate_b_pct']:.1f}% | "
            f"{fl['death_rate_diff_pp']:+.2f} pp |"
        )
    lines.append("")

    # 軸シェア＆軸別勝率差
    ax = diff["axes"]
    lines.append("## 4. 8 軸シェア・シャノン多様性・軸別勝率の変動")
    lines.append("")
    lines.append(
        f"- **8 軸シャノン多様性**: A `{ax['shannon_a_pct']:.2f}%` → B `{ax['shannon_b_pct']:.2f}%` "
        f"(差 `{ax['shannon_diff_pp']:+.2f} pp`)"
    )
    if ax.get("legacy_role_in_a") or ax.get("legacy_role_in_b"):
        sides = "/".join(s for s, f in (("A", ax.get("legacy_role_in_a")), ("B", ax.get("legacy_role_in_b"))) if f)
        lines.append(
            f"- *互換注記*: {sides} 側の旧 CSV に第 8 軸 `役` が含まれるため、表へ `役` 行を併記し、該当側の 8 軸シャノン多様性は `役` を含めて互換算出しています。"
        )
    lines.append("")
    lines.append("| 主軸 | シェア A | シェア B | シェア差 | 勝率 A | 勝率 B | 勝率差 |")
    lines.append("|---|---:|---:|---:|---:|---:|---:|")
    for r in ax["rows"]:
        lines.append(
            f"| `{r['axis']}` | {r['share_a_pct']:.1f}% ({r['runs_a']}) | {r['share_b_pct']:.1f}% ({r['runs_b']}) | "
            f"{r['share_diff_pp']:+.2f} pp | {r['win_rate_a_pct']:.1f}% | {r['win_rate_b_pct']:.1f}% | "
            f"{r['win_rate_diff_pp']:+.2f} pp |"
        )
    lines.append("")

    def render_item_section(title: str, data: dict[str, Any], include_fire: bool = False) -> None:
        metric = data["metric"]
        lines.append(f"## {title}")
        lines.append("")
        lines.append(f"- 順位基準: `{metric}`（両条件標本閾値通過 `{data['qualified_count']}` 品）")
        lines.append("")
        for sub_title, items in (("上昇 Top 15", data["top15"]), ("低下 Bottom 15", data["bottom15"])):
            lines.append(f"### {sub_title}")
            lines.append("")
            if include_fire:
                lines.append("| 品名 | レア | 取得 A→B | ピック率 A→B (差) | 発動率 A→B (差) | 勝率リフト A→B (差) |")
                lines.append("|---|---|---:|---:|---:|---:|")
                for x in items:
                    ls = (
                        f"{x['lift_a_pp']:+.1f}→{x['lift_b_pp']:+.1f} ({x['lift_diff_pp']:+.2f}pp)"
                        if x["lift_diff_pp"] is not None else "—"
                    )
                    lines.append(
                        f"| 〈{x['id']}〉 | {x['rarity']} | {x['acquired_a']}→{x['acquired_b']} | "
                        f"{x['pick_rate_a_pct']:.1f}%→{x['pick_rate_b_pct']:.1f}% ({x['pick_rate_diff_pp']:+.1f}pp) | "
                        f"{x.get('fire_rate_a_pct', 0.0):.1f}%→{x.get('fire_rate_b_pct', 0.0):.1f}% ({x.get('fire_rate_diff_pp', 0.0):+.1f}pp) | "
                        f"{ls} |"
                    )
            else:
                lines.append("| 品名 | 軸 | レア | 取得 A→B | ピック率 A→B (差) | 勝率 A→B | 勝率リフト A→B (差) |")
                lines.append("|---|---|---|---:|---:|---:|---:|")
                for x in items:
                    wrs = (
                        f"{x['win_rate_a_pct']:.1f}%→{x['win_rate_b_pct']:.1f}%"
                        if (x["win_rate_a_pct"] is not None and x["win_rate_b_pct"] is not None) else "—"
                    )
                    ls = (
                        f"{x['lift_a_pp']:+.2f}→{x['lift_b_pp']:+.2f} (**{x['lift_diff_pp']:+.2f} pp**)"
                        if x["lift_diff_pp"] is not None else "—"
                    )
                    lines.append(
                        f"| 〈{x['id']}〉 | {x['axis'] or '—'} | {x['rarity']} | {x['acquired_a']}→{x['acquired_b']} | "
                        f"{x['pick_rate_a_pct']:.1f}%→{x['pick_rate_b_pct']:.1f}% ({x['pick_rate_diff_pp']:+.1f}pp) | "
                        f"{wrs} | {ls} |"
                    )
            lines.append("")

    render_item_section("5. 秘宝（パッシブ）勝率リフト変動 Top 15 / Bottom 15", diff["relics"])
    render_item_section("6. 端子カード変動 Top 15 / Bottom 15", diff["cards"], include_fire=True)
    render_item_section("7. 武器 勝率リフト・シェア変動", diff["weapons"])

    # 敵危険度変動
    en = diff["enemies"]
    lines.append("## 8. 敵危険度変動（致死率・敗北占有率の増減）")
    lines.append("")
    for sub_title, rows in (("危険度上昇 Top 15", en["more_dangerous_top15"]), ("危険度低下 Top 15", en["less_dangerous_top15"])):
        lines.append(f"### {sub_title}")
        lines.append("")
        lines.append("| 敵 ID | 表示名 | 層 | 遭遇 A→B | 撃破 A→B (差) | 致死率 A→B (差) | 全敗北比 A→B (差) |")
        lines.append("|---|---|---:|---:|---:|---:|---:|")
        for x in rows:
            lines.append(
                f"| `{x['enemy_id']}` | {x['display_name']} | {x['floor']} | {x['encounters_a']}→{x['encounters_b']} | "
                f"{x['kills_a']}→{x['kills_b']} ({x['kills_diff']:+d}) | "
                f"{x['fatality_a_pct']:.1f}%→{x['fatality_b_pct']:.1f}% (**{x['fatality_diff_pp']:+.2f} pp**) | "
                f"{x['death_share_a_pct']:.1f}%→{x['death_share_b_pct']:.1f}% ({x['death_share_diff_pp']:+.1f} pp) |"
            )
        lines.append("")

    # 経済比較
    lines.append("## 9. 経済・戦闘ボリューム比較（共通シード平均）")
    lines.append("")
    lines.append("| 指標 | A | B | 差 B − A |")
    lines.append("|---|---:|---:|---:|")
    for _, v in diff["economy"].items():
        lines.append(f"| {v['label']} | {v['a']:.2f} | {v['b']:.2f} | {v['diff']:+.2f} |")
    lines.append("")

    return "\n".join(lines) + "\n"


def resolve_out_paths(out_arg: str) -> tuple[str, str]:
    p = os.path.abspath(out_arg)
    if p.lower().endswith(".md"):
        os.makedirs(os.path.dirname(p), exist_ok=True)
        return p, os.path.join(os.path.dirname(p), "ab_diff.json")
    os.makedirs(p, exist_ok=True)
    return os.path.join(p, "ab_report.md"), os.path.join(p, "ab_diff.json")


def parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    ap = argparse.ArgumentParser(description="難易度 0 同シード A/B 比較ツール (McNemar 検定＆差分レポート)")
    ap.add_argument("--a", required=True, help="比較元 (Before) の collect_balance.py 出力ディレクトリ")
    ap.add_argument("--b", required=True, help="比較先 (After) の collect_balance.py 出力ディレクトリ")
    ap.add_argument("--out", required=True, help="出力先ディレクトリまたは .md ファイルパス")
    ap.add_argument("--label-a", default="", help="A の表示ラベル上書き")
    ap.add_argument("--label-b", default="", help="B の表示ラベル上書き")
    ap.add_argument("--min-samples", type=int, default=0, help="品目リフト差ランキングの最低取得数 (0=自動)")
    return ap.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    configure_stdio()
    args = parse_args(argv)

    dir_a = os.path.abspath(args.a)
    dir_b = os.path.abspath(args.b)
    for tag, d in (("A", dir_a), ("B", dir_b)):
        if not os.path.isdir(d):
            print(f"[ERROR] --{tag.lower()} ディレクトリが見つかりません: {d}", file=sys.stderr)
            return 2
        if not os.path.isfile(os.path.join(d, "runs.csv")):
            print(f"[ERROR] {d} に runs.csv が見つかりません", file=sys.stderr)
            return 2

    sum_a = load_json(os.path.join(dir_a, "summary.json"))
    sum_b = load_json(os.path.join(dir_b, "summary.json"))
    label_a = args.label_a or (sum_a.get("meta") or {}).get("label") or os.path.basename(dir_a)
    label_b = args.label_b or (sum_b.get("meta") or {}).get("label") or os.path.basename(dir_b)

    runs_a_raw = load_csv(os.path.join(dir_a, "runs.csv"))
    runs_b_raw = load_csv(os.path.join(dir_b, "runs.csv"))
    map_a = {to_int(r["seed"]): r for r in runs_a_raw if to_int(r.get("valid", 1)) == 1}
    map_b = {to_int(r["seed"]): r for r in runs_b_raw if to_int(r.get("valid", 1)) == 1}

    common_seeds = sorted(set(map_a.keys()) & set(map_b.keys()))
    rows_a = [map_a[s] for s in common_seeds]
    rows_b = [map_b[s] for s in common_seeds]

    wins_a = [to_int(r.get("win")) for r in rows_a]
    wins_b = [to_int(r.get("win")) for r in rows_b]
    mcnemar = compute_paired_mcnemar(wins_a, wins_b)

    ident_cols = ("win", "death_stage", "total_turns", "total_damage_dealt", "total_damage_taken")
    identical_cnt = sum(
        1 for ra, rb in zip(rows_a, rows_b) if all(ra.get(c) == rb.get(c) for c in ident_cols)
    )
    identical_pct = 100.0 * identical_cnt / max(1, len(common_seeds)) if common_seeds else 0.0

    # 共通シードが無い場合も全体行で層・軸・経済の参考比較を実施
    use_a = rows_a if common_seeds else list(map_a.values())
    use_b = rows_b if common_seeds else list(map_b.values())
    base_n = max(1, len(use_a), len(use_b))
    min_samples = args.min_samples if args.min_samples > 0 else (
        max(10, int(0.01 * base_n)) if base_n >= 500 else max(3, min(10, base_n // 12))
    )

    diff = {
        "meta": {
            "label_a": label_a,
            "label_b": label_b,
            "dir_a": dir_a,
            "dir_b": dir_b,
            "valid_a": len(map_a),
            "valid_b": len(map_b),
            "common_seeds": len(common_seeds),
            "only_in_a": len(set(map_a.keys()) - set(map_b.keys())),
            "only_in_b": len(set(map_b.keys()) - set(map_a.keys())),
            "identical_runs": identical_cnt,
            "identical_run_pct": round(identical_pct, 2),
            "min_samples": min_samples,
            "a": sum_a.get("meta") or {},
            "b": sum_b.get("meta") or {},
        },
        "mcnemar": mcnemar,
        "floors": compute_floor_diffs(use_a, use_b),
        "axes": compute_axis_diffs(use_a, use_b),
        "relics": compare_item_tiers(
            load_csv(os.path.join(dir_a, "tiers_relics.csv")),
            load_csv(os.path.join(dir_b, "tiers_relics.csv")),
            min_samples=min_samples,
        ),
        "cards": compare_item_tiers(
            load_csv(os.path.join(dir_a, "tiers_cards.csv")),
            load_csv(os.path.join(dir_b, "tiers_cards.csv")),
            min_samples=min_samples,
        ),
        "weapons": compare_item_tiers(
            load_csv(os.path.join(dir_a, "tiers_weapons.csv")),
            load_csv(os.path.join(dir_b, "tiers_weapons.csv")),
            min_samples=min_samples,
        ),
        "dice": compare_item_tiers(
            load_csv(os.path.join(dir_a, "tiers_dice.csv")),
            load_csv(os.path.join(dir_b, "tiers_dice.csv")),
            min_samples=min_samples,
        ),
        "enemies": compare_enemies(
            load_csv(os.path.join(dir_a, "tiers_enemies.csv")),
            load_csv(os.path.join(dir_b, "tiers_enemies.csv")),
        ),
        "economy": compute_economy_diff(use_a, use_b),
    }

    md_path, json_path = resolve_out_paths(args.out)
    with open(json_path, "w", encoding="utf-8", newline="\n") as jf:
        json.dump(diff, jf, ensure_ascii=False, indent=2)
    with open(md_path, "w", encoding="utf-8", newline="\n") as mf:
        mf.write(render_ab_report(diff))

    print(
        f"[ab] {label_b} vs {label_a}: n={mc_n} | A={mcnemar['rate_a_pct']:.2f}% -> B={mcnemar['rate_b_pct']:.2f}% | "
        f"diff={mcnemar['diff_pp']:+.2f} pp (only_b={mcnemar['only_b']}, only_a={mcnemar['only_a']}, "
        f"p_exact={mcnemar['p_exact']:.4f}) | {mcnemar['verdict']}"
        if (mc_n := mcnemar["n"]) >= 0 else ""
    )
    print(f"[ab] 出力: {md_path} / {json_path}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
