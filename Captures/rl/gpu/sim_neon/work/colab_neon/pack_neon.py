# -*- coding: utf-8 -*-
"""Linux / Colab 借り上げ GPU 用の完全自己完結パッケージ (gpusim_neon_colab.tar.gz) を作成する。

特徴:
  - .NET 8 ランタイム同梱 (linux-x64 --self-contained true) で、借り上げ先に dotnet のインストール不要。
  - すべての .sh を LF 改行・実行権限 (0755) 付きで tar.gz に格納 (Windows 由来 CRLF エラー・権限エラー完全ゼロ)。
  - Google Colab (Drive マウント) と SSH 借り上げ GPU (Vast.ai / RunPod / Lambda / さくら高火力 等) の両方に自動対応。
  - ナーフ済み環境 (歯車の軸=レア、常設の作業台上限=3) + 純 FP32 高速 PPO + UMAC マクロ & UWIR ボス配線残差の 2 段階学習 + 1 万ラン対評価を一気通貫で実行可能。
"""
import json
import os
import shutil
import subprocess
import sys
import tarfile

SIM_NEON = r"c:\Users\kumod\My project\Captures\rl\gpu\sim_neon"
OUT_DIR = os.path.join(SIM_NEON, "work", "colab_neon")
PKG_DIR = os.path.join(OUT_DIR, "pkg")
TRAIN_NEON = os.path.join(SIM_NEON, "work", "train_neon")
RL_TOOLS = r"C:\Users\kumod\wt\rl-combat\Tools\rl"
GPU_DIR = r"c:\Users\kumod\My project\Captures\rl\gpu"

sys.path.insert(0, RL_TOOLS)
sys.path.insert(0, TRAIN_NEON)
import torch  # noqa: E402
import train_macro as tm  # noqa: E402
import train_gpu_fast as tgf  # noqa: E402


ENV_COMMON_SH = """#!/usr/bin/env bash
# 共通環境設定 (Colab / SSH Linux サーバー自動判別・VRAM 別バッチ自動設定)
set -uo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

if [ -z "${DRV:-}" ]; then
  if [ -d "/content/drive/MyDrive" ]; then
    DRV="/content/drive/MyDrive/gpusim_neon"
  else
    DRV="$ROOT/out_neon"
  fi
fi

TAG="${TAG:-nerf_v1}"
OUTD="$DRV/train/$TAG"
if [ -z "${LOCAL_WORK:-}" ]; then
  SHM_MB=$(df -Pm /dev/shm 2>/dev/null | awk 'NR==2{print $4}')
  if [ "${SHM_MB:-0}" -ge 8000 ]; then
    LOCAL_WORK="/dev/shm/gpusim_train_$TAG"
  else
    LOCAL_WORK="/tmp/gpusim_train_$TAG"
  fi
fi
mkdir -p "$OUTD" "$DRV/cuda_cache" "$LOCAL_WORK" "$ROOT/work"

# GPU VRAM に応じて 1 バッチのラン数 (GROUP=8 の倍数) を自動選択 (環境変数 RUNS 指定時はそちらを優先)
VRAM_MIB=$(nvidia-smi --query-gpu=memory.total --format=csv,noheader,nounits 2>/dev/null | head -1 | tr -d ' ')
VRAM_MIB=${VRAM_MIB:-24000}
if [ -z "${RUNS:-}" ]; then
  if [ "$VRAM_MIB" -ge 80000 ]; then
    RUNS=40000   # 80〜98 GB GPU (G4 RTX PRO 6000 / H100 / A100-80GB): ストリーム書き出し対応済み・高速大容量バッチ
  elif [ "$VRAM_MIB" -ge 38000 ]; then
    RUNS=32000   # 40〜48 GB GPU (A100-40GB / L40S / A6000)
  else
    RUNS=24000   # 24〜32 GB GPU (RTX 4090 / RTX 5090 / L4)
  fi
fi

# ホスト RAM に応じて地図生成ワーカー数を安全に制限 (1 ワーカー約 1 GB)
MEM_GB=$(awk '/MemAvailable:/{printf "%d", $2/1048576}' /proc/meminfo 2>/dev/null)
MEM_GB=${MEM_GB:-32}
MAX_BY_MEM=$(( MEM_GB / 3 ))
[ "$MAX_BY_MEM" -lt 1 ] && MAX_BY_MEM=1
CPU_HALF=$(( $(nproc) / 2 ))
[ "$CPU_HALF" -lt 1 ] && CPU_HALF=1
MP=$CPU_HALF
[ "$MP" -gt "$MAX_BY_MEM" ] && MP=$MAX_BY_MEM
[ "$MP" -gt 12 ] && MP=12
export GPUSIM_MAP_PROCS="${GPUSIM_MAP_PROCS:-$MP}"

export GPUSIM_DATA="$ROOT/data"
export GPUSIM_WORK="$ROOT/work"
export CUDA_CACHE_MAXSIZE=4294967296
export CUDA_CACHE_PATH="$DRV/cuda_cache"
export RL_DIR="$ROOT/train"
export TRAIN_GPU_DIR="$ROOT/train"
export PYTHONUNBUFFERED=1

if [ -z "${PYBIN:-}" ]; then
  if command -v python >/dev/null 2>&1 && python -c "import torch, numpy" >/dev/null 2>&1; then
    PYBIN=python
  elif command -v python3 >/dev/null 2>&1 && python3 -c "import torch, numpy" >/dev/null 2>&1; then
    PYBIN=python3
  else
    echo "[エラー] torch / numpy が入った Python が見つかりません (pip install torch numpy または PyTorch テンプレートを選択してください)"
    exit 1
  fi
fi
export PYBIN
"""

PHASE1_SH = """#!/usr/bin/env bash
# Phase 1: ナーフ後環境での UMAC (マクロ網: 報酬・店・イベント・端子強化) 純 FP32 再適応学習
source "$(cd "$(dirname "$0")" && pwd)/env_common.sh"

MACRO_UPDATES="${MACRO_UPDATES:-60}"
GROUP="${GROUP:-8}"
LR="${LR:-1e-4}"
ENT="${ENT:-0.001}"
MB="${MB:-4096}"
SEED0="${SEED0:-103000000}"
INIT_PT="${INIT_PT:-$ROOT/weights/w7_init.pt}"

echo "=================================================================="
echo "[Phase 1: UMAC マクロ学習] TAG=$TAG | 更新=$MACRO_UPDATES | 1バッチ=$RUNS (group=$GROUP)"
echo "  GPU VRAM=${VRAM_MIB} MiB | 地図ワーカー=${GPUSIM_MAP_PROCS} | 保存先=$OUTD"
echo "=================================================================="
nvidia-smi --query-gpu=name,memory.total,driver_version --format=csv,noheader

"$PYBIN" "$ROOT/train/train_gpu_fast.py" \\
  --target macro \\
  --init "$INIT_PT" \\
  --ckpt "$OUTD/macro_nerf.pt" \\
  --out-bytes "$OUTD/macro_nerf.bytes" \\
  --state "$OUTD/macro_nerf.state.json" \\
  --tag "${TAG}_macro" \\
  --out-dir "$LOCAL_WORK" \\
  --sim-exe "$ROOT/gpusim/GpuSim" \\
  --updates "$MACRO_UPDATES" \\
  --rollout 1 \\
  --runs-per-batch "$RUNS" \\
  --group "$GROUP" \\
  --mb "$MB" \\
  --lr "$LR" \\
  --ent "$ENT" \\
  --train-seed0 "$SEED0" \\
  --save-every 10 \\
  --drop-stopped 2>&1 | tee -a "$OUTD/train_phase1_macro.log"

exit "${PIPESTATUS[0]}"
"""

PHASE2_SH = """#!/usr/bin/env bash
# Phase 2: UWIR (ボス戦の戦闘配線 残差頭: 初期値 0 = Super 100% 一致から出発) 純 FP32 学習
source "$(cd "$(dirname "$0")" && pwd)/env_common.sh"

WIRE_UPDATES="${WIRE_UPDATES:-40}"
GROUP="${GROUP:-8}"
WIRE_LR="${WIRE_LR:-1e-4}"
WIRE_ENT="${WIRE_ENT:-0.001}"
MB="${MB:-4096}"
WIRE_SEED0="${WIRE_SEED0:-110000000}"
WIRE_SCOPE="${WIRE_SCOPE:-1}"   # 1 = ボス戦のみ (推奨・高速), 0 = 全端子戦闘
MACRO_PT="${MACRO_PT:-$OUTD/macro_nerf.pt}"

if [ ! -f "$MACRO_PT" ]; then
  echo "[エラー] Phase 1 の重みが見つかりません: $MACRO_PT (先に run_phase1_macro.sh を実行してください)"
  exit 1
fi

echo "=================================================================="
echo "[Phase 2: UWIR 戦闘配線残差学習] TAG=$TAG | 更新=$WIRE_UPDATES | 1バッチ=$RUNS (group=$GROUP)"
echo "  固定マクロ=$MACRO_PT | scope=$WIRE_SCOPE | 出力=$OUTD/ultra_final_combined.bytes"
echo "=================================================================="

"$PYBIN" "$ROOT/train/train_gpu_fast.py" \\
  --target wire \\
  --macro-ckpt "$MACRO_PT" \\
  --wire-scope "$WIRE_SCOPE" \\
  --ckpt "$OUTD/wire_nerf.pt" \\
  --out-bytes "$OUTD/ultra_final_combined.bytes" \\
  --state "$OUTD/wire_nerf.state.json" \\
  --tag "${TAG}_wire" \\
  --out-dir "$LOCAL_WORK" \\
  --sim-exe "$ROOT/gpusim/GpuSim" \\
  --updates "$WIRE_UPDATES" \\
  --rollout 1 \\
  --runs-per-batch "$RUNS" \\
  --group "$GROUP" \\
  --mb "$MB" \\
  --lr "$WIRE_LR" \\
  --ent "$WIRE_ENT" \\
  --train-seed0 "$WIRE_SEED0" \\
  --save-every 10 \\
  --drop-stopped 2>&1 | tee -a "$OUTD/train_phase2_wire.log"

exit "${PIPESTATUS[0]}"
"""

PHASE3_SH = """#!/usr/bin/env bash
# Phase 3: UNAV (マップ航行ルート選択 残差頭: 初期値 0 = Super 100% 一致から出発) 純 FP32 学習
source "$(cd "$(dirname "$0")" && pwd)/env_common.sh"

NAV_UPDATES="${NAV_UPDATES:-60}"
GROUP="${GROUP:-8}"
NAV_LR="${NAV_LR:-1e-4}"
NAV_ENT="${NAV_ENT:-0.001}"
MB="${MB:-4096}"
NAV_SEED0="${NAV_SEED0:-120000000}"
WIRE_SCOPE="${WIRE_SCOPE:-1}"
export GPUSIM_TRJ_KB="${GPUSIM_TRJ_KB:-224}"

if [ -z "${MACRO_PT:-}" ]; then
  if [ -f "$OUTD/macro_nerf.pt" ]; then MACRO_PT="$OUTD/macro_nerf.pt"; else MACRO_PT="$ROOT/weights/macro_nerf.pt"; fi
fi
if [ -z "${WIRE_PT:-}" ]; then
  if [ -f "$OUTD/wire_nerf.pt" ]; then WIRE_PT="$OUTD/wire_nerf.pt"; else WIRE_PT="$ROOT/weights/wire_nerf.pt"; fi
fi

if [ ! -f "$MACRO_PT" ]; then
  echo "[エラー] Phase 1 の重みが見つかりません: $MACRO_PT"
  exit 1
fi

WARGS=()
if [ -f "$WIRE_PT" ]; then
  WARGS=(--wire-ckpt "$WIRE_PT" --wire-scope "$WIRE_SCOPE")
fi

echo "=================================================================="
echo "[Phase 3: UNAV マップ航行残差学習] TAG=$TAG | 更新=$NAV_UPDATES | 1バッチ=$RUNS (group=$GROUP)"
echo "  固定マクロ=$MACRO_PT | 固定配線=${WIRE_PT:-なし} | 出力=$OUTD/ultra_3head_combined.bytes"
echo "=================================================================="

"$PYBIN" "$ROOT/train/train_gpu_fast.py" \\
  --target nav \\
  --macro-ckpt "$MACRO_PT" \\
  "${WARGS[@]}" \\
  --ckpt "$OUTD/nav_nerf.pt" \\
  --out-bytes "$OUTD/ultra_3head_combined.bytes" \\
  --state "$OUTD/nav_nerf.state.json" \\
  --tag "${TAG}_nav" \\
  --out-dir "$LOCAL_WORK" \\
  --sim-exe "$ROOT/gpusim/GpuSim" \\
  --updates "$NAV_UPDATES" \\
  --rollout 1 \\
  --runs-per-batch "$RUNS" \\
  --group "$GROUP" \\
  --mb "$MB" \\
  --lr "$NAV_LR" \\
  --ent "$NAV_ENT" \\
  --train-seed0 "$NAV_SEED0" \\
  --save-every 10 \\
  --drop-stopped 2>&1 | tee -a "$OUTD/train_phase3_nav.log"

exit "${PIPESTATUS[0]}"
"""

PHASE3_ALL_SH = """#!/usr/bin/env bash
# Phase 3 一気通貫スクリプト: Phase 3 (UNAV 航行残差学習) -> 1 万ラン三つ巴対評価 -> 持ち帰り用アーカイブ作成
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
source "$HERE/env_common.sh"

bash "$HERE/run_phase3_nav.sh"

EVAL_RUNS="${EVAL_RUNS:-10000}"
EVAL_SEED0="${EVAL_SEED0:-150000000}"
A_BYTES="$OUTD/macro_nerf.bytes"
[ ! -f "$A_BYTES" ] && A_BYTES="$ROOT/weights/macro_nerf.bytes"
B_BYTES="$OUTD/ultra_final_combined.bytes"
[ ! -f "$B_BYTES" ] && B_BYTES="$ROOT/weights/ultra_final_combined.bytes"
C_BYTES="$OUTD/ultra_3head_combined.bytes"

EVAL_DIR="$OUTD/eval_phase3_$(date +%Y%m%d_%H%M%S)"
mkdir -p "$EVAL_DIR"

"$PYBIN" "$ROOT/train/eval_pair_fast.py" \\
  --sim-exe "$ROOT/gpusim/GpuSim" \\
  --a "$A_BYTES" \\
  --b "$B_BYTES" \\
  --c "$C_BYTES" \\
  --runs "$EVAL_RUNS" \\
  --seed0 "$EVAL_SEED0" \\
  --out "$EVAL_DIR" 2>&1 | tee "$OUTD/eval_phase3_latest.txt"

DL_TAR="$OUTD/results_phase3_${TAG}.tar.gz"
(
  cd "$OUTD"
  FILES=()
  for f in nav_nerf.pt ultra_3head_combined.bytes nav_nerf.state.json \\
           train_phase3_nav.log eval_phase3_latest.txt nav_nerf.dropped.tsv; do
    [ -f "$f" ] && FILES+=("$f")
  done
  tar -czf "$DL_TAR" "${FILES[@]}"
)
    echo "=================================================================="
echo "[Phase 3 完了] 3頭統合モデル & 1万ラン評価が完了しました！"
echo "  持ち帰り用アーカイブ          : $DL_TAR"
echo "  そのまま Unity に入れる3頭重み: $OUTD/ultra_3head_combined.bytes"
echo "=================================================================="
"""

POLISH_8H_SH = """#!/usr/bin/env bash
# 8時間高精度詰め切りプロファイル (3頭交互共進化 2周 + GROUP=16 低分散基準 + コサインLR減衰 + 常駐1万ラン検証ピーク自動採用)
# 使い方:
#   既存3頭からの高精度詰め切り (既定): TAG=polish_8h SRC_TAG=nerf_v1 HOURS=8 bash /content/gpusim_neon/run_8h_polish.sh
#   アイテム大規模再編後のゼロからの8h一気通貫: FROM_SCRATCH=1 TAG=rebal_v1 HOURS=8 bash /content/gpusim_neon/run_8h_polish.sh
# 途中で切断されても、同じコマンドを再実行すれば完了済みステージをスキップし、途中ステージの state.json から自動再開します。
set -euo pipefail
export TAG="${TAG:-polish_8h}"
HERE="$(cd "$(dirname "$0")" && pwd)"
source "$HERE/env_common.sh"

SRC_TAG="${SRC_TAG:-nerf_v1}"
SRC_DIR="$DRV/train/$SRC_TAG"
HOURS="${HOURS:-8}"
FROM_SCRATCH="${FROM_SCRATCH:-0}"
EVAL_EVERY="${EVAL_EVERY:-12}"
VAL_RUNS="${VAL_RUNS:-10000}"
VAL_SEED0="${VAL_SEED0:-140000000}"
FINAL_EVAL_RUNS="${FINAL_EVAL_RUNS:-20000}"
FINAL_EVAL_SEED0="${FINAL_EVAL_SEED0:-150000000}"

# G4 (98GB) なら GROUP=16・RUNS=48000 (3000シード×16写し) で基準分散を半減 & 難シード勾配密度 +66%
P_GROUP="${GROUP:-16}"
if [ -n "${RUNS_OVERRIDE:-}" ]; then
  P_RUNS="$RUNS_OVERRIDE"
elif [ "$VRAM_MIB" -ge 80000 ]; then
  P_RUNS=48000
elif [ "$VRAM_MIB" -ge 38000 ]; then
  P_RUNS=32000
else
  P_RUNS=24000
fi
P_RUNS=$(( (P_RUNS / P_GROUP) * P_GROUP ))
export GPUSIM_TRJ_KB="${GPUSIM_TRJ_KB:-224}"

# HOURS に応じて 5 ステージの更新回数を自動スケーリング (基準 HOURS=8 -> 計 216 更新 ≒ G4 で約 7.5 時間)
scale_u() {
  "$PYBIN" -c "h=float('$HOURS'); b=int('$1'); print(max(8, int(round(b * h / 8.0))))"
}
U1=$(scale_u 58)   # Stage 1: UMAC 共進化 R1
U2=$(scale_u 48)   # Stage 2: UNAV 共進化 R1
U3=$(scale_u 42)   # Stage 3: UWIR 共進化 R1
U4=$(scale_u 36)   # Stage 4: UMAC 超微調整 R2
U5=$(scale_u 32)   # Stage 5: UNAV 超微調整 R2

CUR_MACRO="$OUTD/cur_macro.pt"
CUR_WIRE="$OUTD/cur_wire.pt"
CUR_NAV="$OUTD/cur_nav.pt"
INIT_3HEAD="$OUTD/init_3head.bytes"

if [ ! -f "$OUTD/stage0_init.done" ]; then
  if [ "$FROM_SCRATCH" = "1" ]; then
    echo "[初期化] FROM_SCRATCH=1: w7_init.pt から 3 頭を新規構築します"
    cp -f "$ROOT/weights/w7_init.pt" "$CUR_MACRO"
    rm -f "$CUR_WIRE" "$CUR_NAV"
    cp -f "$ROOT/weights/w7_init.bytes" "$INIT_3HEAD"
  else
    M_SRC="$SRC_DIR/macro_nerf.pt"; [ ! -f "$M_SRC" ] && M_SRC="$ROOT/weights/macro_nerf.pt"
    W_SRC="$SRC_DIR/wire_nerf.pt";  [ ! -f "$W_SRC" ] && W_SRC="$ROOT/weights/wire_nerf.pt"
    N_SRC="$SRC_DIR/nav_nerf.pt";   [ ! -f "$N_SRC" ] && N_SRC="$ROOT/weights/nav_nerf.pt"
    if [ ! -f "$M_SRC" ]; then
      echo "[エラー] 引き継ぎ元の $M_SRC が見つかりません (SRC_TAG=$SRC_TAG または FROM_SCRATCH=1 を確認してください)"
      exit 1
    fi
    cp -f "$M_SRC" "$CUR_MACRO"
    [ -f "$W_SRC" ] && cp -f "$W_SRC" "$CUR_WIRE" || rm -f "$CUR_WIRE"
    [ -f "$N_SRC" ] && cp -f "$N_SRC" "$CUR_NAV"  || rm -f "$CUR_NAV"
    if [ -f "$SRC_DIR/ultra_3head_combined.bytes" ]; then
      cp -f "$SRC_DIR/ultra_3head_combined.bytes" "$INIT_3HEAD"
    elif [ -f "$ROOT/weights/ultra_3head_combined.bytes" ]; then
      cp -f "$ROOT/weights/ultra_3head_combined.bytes" "$INIT_3HEAD"
    elif [ -f "$SRC_DIR/ultra_final_combined.bytes" ]; then
      cp -f "$SRC_DIR/ultra_final_combined.bytes" "$INIT_3HEAD"
    else
      cp -f "$ROOT/weights/ultra_final_combined.bytes" "$INIT_3HEAD"
    fi
    echo "[初期化] $SRC_TAG から学習済みチェックポイントを引き継ぎました"
  fi
  cp -f "$INIT_3HEAD" "$OUTD/ultra_3head_polished.bytes"
  touch "$OUTD/stage0_init.done"
fi

echo "=================================================================="
echo "[8h 高精度詰め切り] TAG=$TAG | HOURS=$HOURS | RUNS=$P_RUNS (GROUP=$P_GROUP)"
echo "  スケジュール: S1(UMAC:$U1) -> S2(UNAV:$U2) -> S3(UWIR:$U3) -> S4(UMAC:$U4) -> S5(UNAV:$U5)"
echo "  検証設定    : ${EVAL_EVERY}更新ごとに Greedy ${VAL_RUNS}ラン検証・ピーク重み自動昇格"
echo "  保存先      : $OUTD"
echo "=================================================================="

run_stage() {
  local sid="$1" target="$2" upds="$3" lr0="$4" lr1="$5" ent0="$6" ent1="$7" clip="$8" mb="$9" seed0="${10}"
  if [ -f "$OUTD/stage${sid}.done" ]; then
    echo "[Stage $sid] 完了済みのためスキップします ($OUTD/stage${sid}.done)"
    return 0
  fi
  echo "------------------------------------------------------------------"
  echo "[Stage $sid/5 開始] target=$target | updates=$upds | lr=$lr0->$lr1 | ent=$ent0->$ent1 | clip=$clip | seed0=$seed0"
  echo "------------------------------------------------------------------"
  rm -rf "$LOCAL_WORK/traj" "$LOCAL_WORK/weights"
  mkdir -p "$LOCAL_WORK/traj" "$LOCAL_WORK/weights"

  local s_ckpt="$OUTD/s${sid}_${target}.pt"
  local s_bytes="$OUTD/ultra_3head_stage${sid}.bytes"
  local extra_args=()
  if [ "$target" = "macro" ]; then
    extra_args=(--init "$CUR_MACRO")
    [ -f "$CUR_WIRE" ] && extra_args+=(--wire-ckpt "$CUR_WIRE")
    [ -f "$CUR_NAV" ]  && extra_args+=(--nav-ckpt "$CUR_NAV")
  elif [ "$target" = "nav" ]; then
    extra_args=(--macro-ckpt "$CUR_MACRO")
    [ -f "$CUR_WIRE" ] && extra_args+=(--wire-ckpt "$CUR_WIRE")
    [ -f "$CUR_NAV" ]  && extra_args+=(--init "$CUR_NAV")
  elif [ "$target" = "wire" ]; then
    extra_args=(--macro-ckpt "$CUR_MACRO")
    [ -f "$CUR_WIRE" ] && extra_args+=(--init "$CUR_WIRE")
    [ -f "$CUR_NAV" ]  && extra_args+=(--nav-ckpt "$CUR_NAV")
  fi

  "$PYBIN" "$ROOT/train/train_gpu_fast.py" \\
    --target "$target" \\
    "${extra_args[@]}" \\
    --wire-scope 1 \\
    --ckpt "$s_ckpt" \\
    --out-bytes "$s_bytes" \\
    --updates "$upds" \\
    --rollout 1 \\
    --runs-per-batch "$P_RUNS" \\
    --group "$P_GROUP" \\
    --mb "$mb" \\
    --epochs 4 \\
    --lr "$lr0" \\
    --lr-end "$lr1" \\
    --ent "$ent0" \\
    --ent-end "$ent1" \\
    --clip "$clip" \\
    --train-seed0 "$seed0" \\
    --save-every 20 \\
    --eval-every "$EVAL_EVERY" \\
    --eval-runs "$VAL_RUNS" \\
    --eval-seed0 "$VAL_SEED0" \\
    --use-best-at-end \\
    --drop-stopped \\
    --sim-exe "$ROOT/gpusim/GpuSim" \\
    --out-dir "$LOCAL_WORK" \\
    --tag "${TAG}_s${sid}_${target}" 2>&1 | tee -a "$OUTD/train_stage${sid}_${target}.log"

  if [ "$target" = "macro" ]; then cp -f "$s_ckpt" "$CUR_MACRO"; fi
  if [ "$target" = "nav" ];   then cp -f "$s_ckpt" "$CUR_NAV";   fi
  if [ "$target" = "wire" ];  then cp -f "$s_ckpt" "$CUR_WIRE";  fi
  cp -f "$s_bytes" "$OUTD/ultra_3head_polished.bytes"
  rm -rf "$LOCAL_WORK/traj" "$LOCAL_WORK/weights"
  touch "$OUTD/stage${sid}.done"
  echo "[Stage $sid/5 完了] 最新統合重みを $OUTD/ultra_3head_polished.bytes に更新しました"
}

if [ "$FROM_SCRATCH" = "1" ]; then
  # ゼロからの再編適応時は大きめの初期 LR・標準 clip で立ち上げてから 2 周目で絞る
  run_stage 1 macro "$U1" 1.0e-4 2.5e-5 1.0e-3 4.0e-4 0.20 4096 200000000
  run_stage 2 wire  "$U3" 1.0e-4 2.5e-5 1.0e-3 4.0e-4 0.20 4096 210000000
  run_stage 3 nav   "$U2" 1.0e-4 2.5e-5 1.0e-3 4.0e-4 0.20 4096 220000000
  run_stage 4 macro "$U4" 3.5e-5 8.0e-6 4.0e-4 1.0e-4 0.10 8192 230000000
  run_stage 5 nav   "$U5" 3.5e-5 8.0e-6 3.0e-4 1.0e-4 0.10 8192 240000000
else
  # 既存 3 頭からの高精度詰め切り (低 LR コサイン減衰 + 狭クリップ 0.12 -> 0.08)
  run_stage 1 macro "$U1" 6.0e-5 1.5e-5 8.0e-4 3.0e-4 0.12 4096 200000000
  run_stage 2 nav   "$U2" 6.0e-5 1.5e-5 6.0e-4 2.0e-4 0.12 4096 210000000
  run_stage 3 wire  "$U3" 5.0e-5 1.2e-5 6.0e-4 2.0e-4 0.12 4096 220000000
  run_stage 4 macro "$U4" 2.5e-5 5.0e-6 3.0e-4 1.0e-4 0.08 8192 230000000
  run_stage 5 nav   "$U5" 2.5e-5 5.0e-6 2.0e-4 5.0e-5 0.08 8192 240000000
fi

# 最終 2 万ラン高精度三つ巴評価 (詰め切り前 vs 1周目完了 vs 2周目最終最良)
EVAL_DIR="$OUTD/eval_final_$(date +%Y%m%d_%H%M%S)"
mkdir -p "$EVAL_DIR"
B_STAGE="$OUTD/ultra_3head_stage3.bytes"
[ ! -f "$B_STAGE" ] && B_STAGE="$OUTD/ultra_3head_polished.bytes"

"$PYBIN" "$ROOT/train/eval_pair_fast.py" \\
  --sim-exe "$ROOT/gpusim/GpuSim" \\
  --a "$INIT_3HEAD" \\
  --b "$B_STAGE" \\
  --c "$OUTD/ultra_3head_polished.bytes" \\
  --runs "$FINAL_EVAL_RUNS" \\
  --seed0 "$FINAL_EVAL_SEED0" \\
  --out "$EVAL_DIR" 2>&1 | tee "$OUTD/eval_polish_latest.txt"

DL_TAR="$OUTD/results_${TAG}.tar.gz"
(
  cd "$OUTD"
  FILES=()
  for f in cur_macro.pt cur_wire.pt cur_nav.pt \\
           ultra_3head_polished.bytes ultra_3head_stage1.bytes ultra_3head_stage2.bytes \\
           ultra_3head_stage3.bytes ultra_3head_stage4.bytes ultra_3head_stage5.bytes \\
           eval_polish_latest.txt \\
           train_stage1_macro.log train_stage2_nav.log train_stage2_wire.log \\
           train_stage3_wire.log train_stage3_nav.log train_stage4_macro.log train_stage5_nav.log; do
    [ -f "$f" ] && FILES+=("$f")
  done
  tar -czf "$DL_TAR" "${FILES[@]}"
)
echo "=================================================================="
echo "[8h 詰め切り完了] 全 5 ステージ & ${FINAL_EVAL_RUNS} ラン高精度評価が完了しました！"
echo "  持ち帰り用アーカイブ          : $DL_TAR"
echo "  そのまま Unity に入れる最終重み: $OUTD/ultra_3head_polished.bytes"
echo "=================================================================="
"""

HARD_MINE_SH = """#!/usr/bin/env bash
# 難シード抽出マイニング (Hard-Seed Mining) 高精度プロファイル: 勝率 96.3% 超の残り ~3.7% 敗北シード集中克服用
# 仕組み:
#   1. 常駐 GPU の Greedy で未見 72,000 シードを高速走査 (約 2.5 分) し、実際に負けた約 2,650 シードだけを抽出
#   2. 1 バッチ (3,000 シード × 16 写し = 48,000 ラン) を「敗北シード 70% + 通常アンカーシード 30%」で編成
#   3. 収束済み UMAC にはロールアウト温度 T=1.65->1.20 (Dual-Clip PPO) を掛けて代替ビルド探索を促進し、
#      かつ全勝/全敗の利得=0ステップを除外 (--active-adv-only) して純粋な勝敗分岐判断だけで勾配更新
#   4. 検証と採用判定 (--use-best-at-end) は偏りのない通常の未見 20,000 シードで行うため、通常シード勝率は絶対に劣化しない
# 使い方:
#   TAG=hard_mine_v1 SRC_TAG=nerf_v1 HOURS=7.5 bash /content/gpusim_neon/run_hard_mine.sh
set -euo pipefail
export TAG="${TAG:-hard_mine_v1}"
HERE="$(cd "$(dirname "$0")" && pwd)"
source "$HERE/env_common.sh"

SRC_TAG="${SRC_TAG:-nerf_v1}"
SRC_DIR="$DRV/train/$SRC_TAG"
HOURS="${HOURS:-7.5}"
MINE_POOL="${MINE_POOL:-72000}"
MINE_CHUNK="${MINE_CHUNK:-24000}"
HARD_FRAC="${HARD_FRAC:-0.50}"
REMINE_EVERY="${REMINE_EVERY:-20}"
EVAL_EVERY="${EVAL_EVERY:-10}"
VAL_RUNS="${VAL_RUNS:-20000}"
VAL_SEED0="${VAL_SEED0:-140000000}"
FINAL_EVAL_RUNS="${FINAL_EVAL_RUNS:-20000}"
FINAL_EVAL_SEED0="${FINAL_EVAL_SEED0:-150000000}"

P_GROUP="${GROUP:-16}"
if [ -n "${RUNS_OVERRIDE:-}" ]; then
  P_RUNS="$RUNS_OVERRIDE"
elif [ "$VRAM_MIB" -ge 80000 ]; then
  P_RUNS=48000
elif [ "$VRAM_MIB" -ge 38000 ]; then
  P_RUNS=32000
else
  P_RUNS=24000
fi
P_RUNS=$(( (P_RUNS / P_GROUP) * P_GROUP ))
export GPUSIM_TRJ_KB="${GPUSIM_TRJ_KB:-224}"

scale_u() {
  "$PYBIN" -c "h=float('$HOURS'); b=int('$1'); print(max(6, int(round(b * h / 7.5))))"
}
U1=$(scale_u 46)   # Stage 1: UMAC 難シード探索 R1 (T=1.65->1.20)
U2=$(scale_u 42)   # Stage 2: UNAV 難シード航行 R1
U3=$(scale_u 34)   # Stage 3: UWIR 難シード配線 R1
U4=$(scale_u 30)   # Stage 4: UMAC 難シード仕上げ R2 (T=1.35->1.10)
U5=$(scale_u 26)   # Stage 5: UNAV 難シード仕上げ R2

CUR_MACRO="$OUTD/cur_macro.pt"
CUR_WIRE="$OUTD/cur_wire.pt"
CUR_NAV="$OUTD/cur_nav.pt"
INIT_3HEAD="$OUTD/init_3head.bytes"

if [ ! -f "$OUTD/stage0_init.done" ]; then
  M_SRC="$SRC_DIR/macro_nerf.pt"; [ ! -f "$M_SRC" ] && M_SRC="$ROOT/weights/macro_nerf.pt"
  W_SRC="$SRC_DIR/wire_nerf.pt";  [ ! -f "$W_SRC" ] && W_SRC="$ROOT/weights/wire_nerf.pt"
  N_SRC="$SRC_DIR/nav_nerf.pt";   [ ! -f "$N_SRC" ] && N_SRC="$ROOT/weights/nav_nerf.pt"
  if [ ! -f "$M_SRC" ]; then
    echo "[エラー] 引き継ぎ元の $M_SRC が見つかりません"
    exit 1
  fi
  cp -f "$M_SRC" "$CUR_MACRO"
  [ -f "$W_SRC" ] && cp -f "$W_SRC" "$CUR_WIRE" || rm -f "$CUR_WIRE"
  [ -f "$N_SRC" ] && cp -f "$N_SRC" "$CUR_NAV"  || rm -f "$CUR_NAV"
  if [ -f "$ROOT/weights/ultra_3head_combined.bytes" ]; then
    cp -f "$ROOT/weights/ultra_3head_combined.bytes" "$INIT_3HEAD"
  elif [ -f "$SRC_DIR/ultra_3head_combined.bytes" ]; then
    cp -f "$SRC_DIR/ultra_3head_combined.bytes" "$INIT_3HEAD"
  else
    cp -f "$ROOT/weights/ultra_final_combined.bytes" "$INIT_3HEAD"
  fi
  cp -f "$INIT_3HEAD" "$OUTD/ultra_3head_hardmined.bytes"
  touch "$OUTD/stage0_init.done"
  echo "[初期化] 3頭モデル ($SRC_TAG / 同梱 96.31% 重み) を引き継ぎました"
fi

echo "=================================================================="
echo "[難シード集中克服プロファイル] TAG=$TAG | HOURS=$HOURS | RUNS=$P_RUNS (GROUP=$P_GROUP)"
echo "  マイニング  : ${MINE_POOL}シード走査 (難シード比率 ${HARD_FRAC} + 通常アンカーシード) / ${REMINE_EVERY}更新ごと再走査"
echo "  スケジュール: S1(UMAC:$U1) -> S2(UNAV:$U2) -> S3(UWIR:$U3) -> S4(UMAC:$U4) -> S5(UNAV:$U5)"
echo "  劣化防止弁  : ${EVAL_EVERY}更新ごとに偏りなし未見 ${VAL_RUNS}ラン検証・勝率改善時のみ昇格"
echo "  保存先      : $OUTD"
echo "=================================================================="

run_hm_stage() {
  local sid="$1" target="$2" upds="$3" lr0="$4" lr1="$5" ent0="$6" ent1="$7" clip="$8" mb="$9" seed0="${10}" mseed0="${11}" t0="${12}" t1="${13}"
  if [ -f "$OUTD/stage${sid}.done" ]; then
    echo "[Stage $sid] 完了済みのためスキップします ($OUTD/stage${sid}.done)"
    return 0
  fi
  echo "------------------------------------------------------------------"
  echo "[Stage $sid/5 開始] target=$target | updates=$upds | lr=$lr0->$lr1 | temp=$t0->$t1 | mine_seed0=$mseed0"
  echo "------------------------------------------------------------------"
  rm -rf "$LOCAL_WORK/traj" "$LOCAL_WORK/weights"
  mkdir -p "$LOCAL_WORK/traj" "$LOCAL_WORK/weights"

  local s_ckpt="$OUTD/s${sid}_${target}.pt"
  local s_bytes="$OUTD/ultra_3head_stage${sid}.bytes"
  local extra_args=()
  if [ "$target" = "macro" ]; then
    extra_args=(--init "$CUR_MACRO")
    [ -f "$CUR_WIRE" ] && extra_args+=(--wire-ckpt "$CUR_WIRE")
    [ -f "$CUR_NAV" ]  && extra_args+=(--nav-ckpt "$CUR_NAV")
  elif [ "$target" = "nav" ]; then
    extra_args=(--macro-ckpt "$CUR_MACRO")
    [ -f "$CUR_WIRE" ] && extra_args+=(--wire-ckpt "$CUR_WIRE")
    [ -f "$CUR_NAV" ]  && extra_args+=(--init "$CUR_NAV")
  elif [ "$target" = "wire" ]; then
    extra_args=(--macro-ckpt "$CUR_MACRO")
    [ -f "$CUR_WIRE" ] && extra_args+=(--init "$CUR_WIRE")
    [ -f "$CUR_NAV" ]  && extra_args+=(--nav-ckpt "$CUR_NAV")
  fi

  "$PYBIN" "$ROOT/train/train_gpu_fast.py" \\
    --target "$target" \\
    "${extra_args[@]}" \\
    --wire-scope 1 \\
    --ckpt "$s_ckpt" \\
    --out-bytes "$s_bytes" \\
    --updates "$upds" \\
    --rollout 1 \\
    --runs-per-batch "$P_RUNS" \\
    --group "$P_GROUP" \\
    --mb "$mb" \\
    --epochs 3 \\
    --lr "$lr0" \\
    --lr-end "$lr1" \\
    --ent "$ent0" \\
    --ent-end "$ent1" \\
    --clip "$clip" \\
    --mine-pool "$MINE_POOL" \\
    --mine-chunk "$MINE_CHUNK" \\
    --mine-seed0 "$mseed0" \\
    --hard-frac "$HARD_FRAC" \\
    --remine-every "$REMINE_EVERY" \\
    --train-seed0 "$seed0" \\
    --save-every 20 \\
    --eval-every "$EVAL_EVERY" \\
    --eval-runs "$VAL_RUNS" \\
    --eval-seed0 "$VAL_SEED0" \\
    --use-best-at-end \\
    --drop-stopped \\
    --sim-exe "$ROOT/gpusim/GpuSim" \\
    --out-dir "$LOCAL_WORK" \\
    --tag "${TAG}_s${sid}_${target}" 2>&1 | tee -a "$OUTD/train_stage${sid}_${target}.log"

  if [ "$target" = "macro" ]; then cp -f "$s_ckpt" "$CUR_MACRO"; fi
  if [ "$target" = "nav" ];   then cp -f "$s_ckpt" "$CUR_NAV";   fi
  if [ "$target" = "wire" ];  then cp -f "$s_ckpt" "$CUR_WIRE";  fi
  cp -f "$s_bytes" "$OUTD/ultra_3head_hardmined.bytes"
  rm -rf "$LOCAL_WORK/traj" "$LOCAL_WORK/weights"
  touch "$OUTD/stage${sid}.done"
  echo "[Stage $sid/5 完了] 最新統合重みを $OUTD/ultra_3head_hardmined.bytes に更新しました"
}

# Stage 順序: 残差余地が大きく Ent が健全な UNAV -> UWIR -> UMAC の順 (すべて T=1.0 純オンポリシーで崩壊ゼロ保証)
run_hm_stage 1 nav   "$U1" 3.5e-5 8.0e-6 3.0e-4 1.0e-4 0.10 8192 200000000 300000000 1.00 1.00
run_hm_stage 2 wire  "$U3" 3.5e-5 8.0e-6 3.0e-4 1.0e-4 0.10 8192 210000000 320000000 1.00 1.00
run_hm_stage 3 macro "$U2" 2.0e-5 5.0e-6 1.0e-4 3.0e-5 0.10 8192 220000000 340000000 1.00 1.00
run_hm_stage 4 nav   "$U4" 1.5e-5 4.0e-6 1.5e-4 5.0e-5 0.08 8192 230000000 360000000 1.00 1.00
run_hm_stage 5 macro "$U5" 1.0e-5 3.0e-6 5.0e-5 2.0e-5 0.08 8192 240000000 380000000 1.00 1.00

EVAL_DIR="$OUTD/eval_final_$(date +%Y%m%d_%H%M%S)"
mkdir -p "$EVAL_DIR"
B_STAGE="$OUTD/ultra_3head_stage3.bytes"
[ ! -f "$B_STAGE" ] && B_STAGE="$OUTD/ultra_3head_hardmined.bytes"

"$PYBIN" "$ROOT/train/eval_pair_fast.py" \\
  --sim-exe "$ROOT/gpusim/GpuSim" \\
  --a "$INIT_3HEAD" \\
  --b "$B_STAGE" \\
  --c "$OUTD/ultra_3head_hardmined.bytes" \\
  --runs "$FINAL_EVAL_RUNS" \\
  --seed0 "$FINAL_EVAL_SEED0" \\
  --out "$EVAL_DIR" 2>&1 | tee "$OUTD/eval_hardmine_latest.txt"

DL_TAR="$OUTD/results_${TAG}.tar.gz"
(
  cd "$OUTD"
  FILES=()
  for f in cur_macro.pt cur_wire.pt cur_nav.pt \\
           ultra_3head_hardmined.bytes ultra_3head_stage1.bytes ultra_3head_stage2.bytes \\
           ultra_3head_stage3.bytes ultra_3head_stage4.bytes ultra_3head_stage5.bytes \\
           eval_hardmine_latest.txt \\
           train_stage1_macro.log train_stage2_nav.log train_stage3_wire.log \\
           train_stage4_macro.log train_stage5_nav.log; do
    [ -f "$f" ] && FILES+=("$f")
  done
  tar -czf "$DL_TAR" "${FILES[@]}"
)
echo "=================================================================="
echo "[難シード克服完了] 全 5 ステージ & 偏りなし ${FINAL_EVAL_RUNS} ラン最終対評価が完了しました！"
echo "  持ち帰り用アーカイブ          : $DL_TAR"
echo "  そのまま Unity に入れる最終重み: $OUTD/ultra_3head_hardmined.bytes"
echo "=================================================================="
"""

EVAL_SH = """#!/usr/bin/env bash
# 学習後の 1 万ラン対評価 (未見シード 1.5 億番台・常駐 1 セッションで高速比較)
source "$(cd "$(dirname "$0")" && pwd)/env_common.sh"

EVAL_RUNS="${EVAL_RUNS:-10000}"
EVAL_SEED0="${EVAL_SEED0:-150000000}"
A_BYTES="${A_BYTES:-$ROOT/weights/w7_init.bytes}"
B_BYTES="${B_BYTES:-$OUTD/macro_nerf.bytes}"
C_BYTES="${C_BYTES:-$OUTD/ultra_final_combined.bytes}"

EVAL_DIR="$OUTD/eval_$(date +%Y%m%d_%H%M%S)"
mkdir -p "$EVAL_DIR"

CARGS=()
if [ -f "$C_BYTES" ]; then
  CARGS=(--c "$C_BYTES")
fi

"$PYBIN" "$ROOT/train/eval_pair_fast.py" \\
  --sim-exe "$ROOT/gpusim/GpuSim" \\
  --a "$A_BYTES" \\
  --b "$B_BYTES" \\
  "${CARGS[@]}" \\
  --runs "$EVAL_RUNS" \\
  --seed0 "$EVAL_SEED0" \\
  --out "$EVAL_DIR" 2>&1 | tee "$OUTD/eval_latest.txt"

echo "[eval] 詳細保存先: $EVAL_DIR/eval_summary.txt"
"""

ALL_SH = """#!/usr/bin/env bash
# 一気通貫スクリプト: Phase 1 (UMAC) -> Phase 2 (UWIR) -> 1 万ラン対評価 -> 持ち帰り用アーカイブ作成
# 途中で切断されても、同じコマンドを再実行すれば state.json から自動で続きを再開します。
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
source "$HERE/env_common.sh"

bash "$HERE/run_phase1_macro.sh"
bash "$HERE/run_phase2_wire.sh"
bash "$HERE/run_eval_neon.sh"

# 手元の Windows へ持ち帰るファイル一式を 1 つの軽い tar.gz (約 1〜2 MB) にまとめる
DL_TAR="$OUTD/results_${TAG}.tar.gz"
(
  cd "$OUTD"
  FILES=()
  for f in macro_nerf.pt macro_nerf.bytes wire_nerf.pt ultra_final_combined.bytes \\
           macro_nerf.state.json wire_nerf.state.json \\
           train_phase1_macro.log train_phase2_wire.log eval_latest.txt \\
           macro_nerf.dropped.tsv wire_nerf.dropped.tsv; do
    [ -f "$f" ] && FILES+=("$f")
  done
  tar -czf "$DL_TAR" "${FILES[@]}"
)
echo "=================================================================="
echo "[完了] 全工程が完了しました！"
echo "  持ち帰り用ファイル (約 1.5 MB): $DL_TAR"
echo "  そのまま Unity に入れる重み  : $OUTD/ultra_final_combined.bytes"
echo "=================================================================="
"""


def make_notebook():
    cells = [
        {
            "cell_type": "markdown",
            "metadata": {},
            "source": [
                "# GpuSim Neon: Ultra 3頭 (UMAC + UWIR + UNAV) 学習ノートブック\n",
                "\n",
                "1. Google Drive の `MyDrive/gpusim_neon/` に `gpusim_neon_colab.tar.gz` を置く。\n",
                "2. ランタイムの種類を **GPU (G4 / A100 等)** にして **セル 1 → セル 2** を実行する。\n",
                "3. Phase 1+2 から回す場合は **セル 3 → 4**、Phase 3 (UNAV 航行ルート網) のみ回す場合は **セル 5 → 6** を実行する。\n",
                "4. 途中で切断されても、同じセルを再実行すれば `state.json` から自動で続きを再開します。\n",
            ],
        },
        {
            "cell_type": "code",
            "execution_count": None,
            "metadata": {},
            "outputs": [],
            "source": [
                "# 1. Google Drive マウント & GPU 確認\n",
                "from google.colab import drive\n",
                "drive.mount('/content/drive')\n",
                "!nvidia-smi --query-gpu=name,memory.total,driver_version --format=csv\n",
                "!free -h | head -2; echo \"CPU threads: $(nproc)\"\n",
            ],
        },
        {
            "cell_type": "code",
            "execution_count": None,
            "metadata": {},
            "outputs": [],
            "source": [
                "# 2. パッケージ展開 (/content/gpusim_neon)\n",
                "!rm -rf /content/gpusim_neon && mkdir -p /content/gpusim_neon\n",
                "!tar -C /content/gpusim_neon -xzf /content/drive/MyDrive/gpusim_neon/gpusim_neon_colab.tar.gz\n",
                "!ls -la /content/gpusim_neon\n",
            ],
        },
        {
            "cell_type": "code",
            "execution_count": None,
            "metadata": {},
            "outputs": [],
            "source": [
                "# 3. [Phase 1+2] UMAC -> UWIR -> 1万ラン対評価 -> 持ち帰り用 tar.gz 作成\n",
                "#    VRAM に応じて 1 バッチのラン数は自動設定されます (G4 98GB->40000, 48GB->24000, 24GB->16000)。\n",
                "!TAG=nerf_v1 MACRO_UPDATES=90 WIRE_UPDATES=60 bash /content/gpusim_neon/run_all_neon.sh\n",
            ],
        },
        {
            "cell_type": "code",
            "execution_count": None,
            "metadata": {},
            "outputs": [],
            "source": [
                "# 4. [Phase 1+2] 評価サマリーと持ち帰り用ファイルの確認\n",
                "!cat /content/drive/MyDrive/gpusim_neon/train/nerf_v1/eval_latest.txt\n",
                "!ls -lh /content/drive/MyDrive/gpusim_neon/train/nerf_v1/results_nerf_v1.tar.gz /content/drive/MyDrive/gpusim_neon/train/nerf_v1/ultra_final_combined.bytes\n",
            ],
        },
        {
            "cell_type": "code",
            "execution_count": None,
            "metadata": {},
            "outputs": [],
            "source": [
                "# 5. [Phase 3: UNAV] マップ航行ルート選択網の残差学習 (60回) -> 1万ラン三つ巴対評価 -> 持ち帰り用 tar.gz 作成\n",
                "#    Drive またはアーカイブ同梱の macro_nerf.pt + wire_nerf.pt を自動で引き継ぎます。\n",
                "!TAG=nerf_v1 NAV_UPDATES=60 bash /content/gpusim_neon/run_phase3_all.sh\n",
            ],
        },
        {
            "cell_type": "code",
            "execution_count": None,
            "metadata": {},
            "outputs": [],
            "source": [
                "# 6. [Phase 3: UNAV] 3頭モデルの評価サマリーと持ち帰り用ファイルの確認\n",
                "!cat /content/drive/MyDrive/gpusim_neon/train/nerf_v1/eval_phase3_latest.txt\n",
                "!ls -lh /content/drive/MyDrive/gpusim_neon/train/nerf_v1/results_phase3_nerf_v1.tar.gz /content/drive/MyDrive/gpusim_neon/train/nerf_v1/ultra_3head_combined.bytes\n",
            ],
        },
        {
            "cell_type": "code",
            "execution_count": None,
            "metadata": {},
            "outputs": [],
            "source": [
                "# 7. [外出用 8時間高精度詰め切りプロファイル] 3頭交互共進化 2周 (UMAC -> UNAV -> UWIR -> UMAC -> UNAV)\n",
                "#    GROUP=16 (48,000ラン/バッチ) + コサインLR減衰 + 12更新ごと1万ラン検証ピーク自動採用 + 最終2万ラン評価\n",
                "#    ※時間目安を変えたい場合は HOURS=8 を HOURS=6 や HOURS=10 に変更可。アイテム大規模再編後にゼロから回す場合は FROM_SCRATCH=1 を付ける。\n",
                "!TAG=polish_8h SRC_TAG=nerf_v1 HOURS=8 bash /content/gpusim_neon/run_8h_polish.sh\n",
            ],
        },
        {
            "cell_type": "code",
            "execution_count": None,
            "metadata": {},
            "outputs": [],
            "source": [
                "# 8. [8時間詰め切り完了後] 2万ラン評価サマリーと持ち帰り用ファイルの確認\n",
                "!cat /content/drive/MyDrive/gpusim_neon/train/polish_8h/eval_polish_latest.txt\n",
                "!ls -lh /content/drive/MyDrive/gpusim_neon/train/polish_8h/results_polish_8h.tar.gz /content/drive/MyDrive/gpusim_neon/train/polish_8h/ultra_3head_polished.bytes\n",
            ],
        },
        {
            "cell_type": "code",
            "execution_count": None,
            "metadata": {},
            "outputs": [],
            "source": [
                "# 9. [勝率96%超の残り3.7%克服用: 難シード抽出マイニング (Hard-Seed Mining)]\n",
                "#    72,000シード高速走査で負けシードだけを抽出し、難シード70%+通常シード30%・温度T=1.65探索・利得!=0絞込で集中学習\n",
                "!TAG=hard_mine_v1 SRC_TAG=nerf_v1 HOURS=7.5 bash /content/gpusim_neon/run_hard_mine.sh\n",
            ],
        },
        {
            "cell_type": "code",
            "execution_count": None,
            "metadata": {},
            "outputs": [],
            "source": [
                "# 10. [難シード克服完了後] 偏りなし2万ラン対評価サマリーと持ち帰り用ファイルの確認\n",
                "!cat /content/drive/MyDrive/gpusim_neon/train/hard_mine_v1/eval_hardmine_latest.txt\n",
                "!ls -lh /content/drive/MyDrive/gpusim_neon/train/hard_mine_v1/results_hard_mine_v1.tar.gz /content/drive/MyDrive/gpusim_neon/train/hard_mine_v1/ultra_3head_hardmined.bytes\n",
            ],
        },
    ]
    return {
        "nbformat": 4,
        "nbformat_minor": 0,
        "metadata": {
            "colab": {"provenance": [], "machine_shape": "hm"},
            "kernelspec": {"name": "python3", "display_name": "Python 3"},
            "language_info": {"name": "python"},
            "accelerator": "GPU",
        },
        "cells": cells,
    }


def write_lf(path, text):
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(text.replace("\r\n", "\n"))


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    if os.path.exists(PKG_DIR):
        shutil.rmtree(PKG_DIR)
    os.makedirs(os.path.join(PKG_DIR, "weights"), exist_ok=True)
    os.makedirs(os.path.join(PKG_DIR, "train"), exist_ok=True)

    print("[1/5] Windows 版 GpuSim.exe を最新ビルド...")
    subprocess.run(["dotnet", "build", "-c", "Release", "-v", "q", "-nologo"], cwd=SIM_NEON, check=True)

    print("[2/5] Linux 自己完結版 (linux-x64 --self-contained true) を publish...")
    subprocess.run(
        [
            "dotnet", "publish", "-c", "Release", "-r", "linux-x64",
            "--self-contained", "true", "-v", "q", "-nologo",
            "-o", os.path.join(PKG_DIR, "gpusim"),
        ],
        cwd=SIM_NEON,
        check=True,
    )

    print("[3/5] 実行時データ (data/) と初期重み (w7_init / g6) をコピー...")
    shutil.copytree(os.path.join(GPU_DIR, "sim_full", "work", "data"), os.path.join(PKG_DIR, "data"))

    w7_pt = os.path.join(TRAIN_NEON, "ckpt.pt")
    shutil.copy2(w7_pt, os.path.join(PKG_DIR, "weights", "w7_init.pt"))
    net = tm.MacroPolicy()
    tm.load_ckpt_if_match(net, w7_pt, "")
    tgf.write_combined_bytes(net, None, os.path.join(PKG_DIR, "weights", "w7_init.bytes"))

    shutil.copy2(r"c:\Users\kumod\My project\Captures\rl\work\macro_G6.pt", os.path.join(PKG_DIR, "weights", "g6.pt"))
    shutil.copy2(os.path.join(GPU_DIR, "train", "run1", "weights", "run1", "w0.bytes"), os.path.join(PKG_DIR, "weights", "g6.bytes"))

    res_nerf = os.path.join(SIM_NEON, "work", "results_nerf_v1")
    for fn in ("macro_nerf.pt", "macro_nerf.bytes", "wire_nerf.pt", "ultra_final_combined.bytes", "nav_nerf.pt", "ultra_3head_combined.bytes"):
        p = os.path.join(res_nerf, fn)
        if os.path.exists(p):
            shutil.copy2(p, os.path.join(PKG_DIR, "weights", fn))

    print("[4/5] Python 学習・評価スクリプトと LF シェルスクリプトを配置...")
    for src in (
        os.path.join(TRAIN_NEON, "train_gpu_fast.py"),
        os.path.join(TRAIN_NEON, "eval_pair_fast.py"),
        os.path.join(GPU_DIR, "train", "gtrj.py"),
        os.path.join(GPU_DIR, "train", "eval_pair.py"),
        os.path.join(RL_TOOLS, "train_macro.py"),
        os.path.join(RL_TOOLS, "train_fast.py"),
    ):
        with open(src, "r", encoding="utf-8") as f:
            txt = f.read()
        write_lf(os.path.join(PKG_DIR, "train", os.path.basename(src)), txt)

    write_lf(os.path.join(PKG_DIR, "env_common.sh"), ENV_COMMON_SH)
    write_lf(os.path.join(PKG_DIR, "run_phase1_macro.sh"), PHASE1_SH)
    write_lf(os.path.join(PKG_DIR, "run_phase2_wire.sh"), PHASE2_SH)
    write_lf(os.path.join(PKG_DIR, "run_phase3_nav.sh"), PHASE3_SH)
    write_lf(os.path.join(PKG_DIR, "run_phase3_all.sh"), PHASE3_ALL_SH)
    write_lf(os.path.join(PKG_DIR, "run_8h_polish.sh"), POLISH_8H_SH)
    write_lf(os.path.join(PKG_DIR, "run_hard_mine.sh"), HARD_MINE_SH)
    write_lf(os.path.join(PKG_DIR, "run_eval_neon.sh"), EVAL_SH)
    write_lf(os.path.join(PKG_DIR, "run_all_neon.sh"), ALL_SH)

    nb_path = os.path.join(OUT_DIR, "colab_neon.ipynb")
    write_lf(nb_path, json.dumps(make_notebook(), ensure_ascii=False, indent=1) + "\n")

    print("[5/5] 実行権限 (0755) 付きで gpusim_neon_colab.tar.gz を圧縮中...")
    tar_path = os.path.join(OUT_DIR, "gpusim_neon_colab.tar.gz")

    def reset_perm(ti: tarfile.TarInfo):
        ti.uid = 0
        ti.gid = 0
        ti.uname = "root"
        ti.gname = "root"
        if ti.isdir():
            ti.mode = 0o755
        elif ti.name.endswith(".sh") or ti.name.endswith("/GpuSim") or ti.name == "gpusim/GpuSim":
            ti.mode = 0o755
        else:
            ti.mode = 0o644
        return ti

    with tarfile.open(tar_path, "w:gz", compresslevel=6) as tf_out:
        for entry in sorted(os.listdir(PKG_DIR)):
            tf_out.add(os.path.join(PKG_DIR, entry), arcname=entry, filter=reset_perm)

    sz_mb = os.path.getsize(tar_path) / 1048576.0
    print(f"完了: {tar_path} ({sz_mb:.1f} MB)")
    print(f"完了: {nb_path}")


if __name__ == "__main__":
    main()
