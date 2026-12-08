# 難易度 0 専用・ローカル総合バランス計測 ＋ Colab 再学習ハイブリッド一式 (`Tools/balance_retrain/`)

難易度 0（デバフ無し・メタ配分 Standard/Balanced・Ultra 4 頭モデル）を対象に、**ローカル CPU 正本での高速バランス診断・同シード A/B 比較**と、**Google Colab GPU での本格再学習**を安全に往復するためのツール群です。

## 構成ファイル

| ファイル | 役割 | 実行環境・依存 |
|---|---|---|
| `collect_balance.py` | `DiceBoundHeadless.exe` 並列駆動による難易度 0 総合バランスデータ収集・集計・レポート生成（任意で `--gpu-sim` 併録可） | ローカル Windows (Python 3.12 + 標準ライブラリ + `numpy`, .NET 8 SDK) |
| `compare_ab.py` | 2 つの `collect_balance.py` 出力を共通シードで突き合わせ、McNemar 検定・層別・軸別・品目リフト・敵危険度変動を算出 | ローカル (Python 3.12 + 標準ライブラリ + `numpy`) |
| `pack_colab_d0.py` | 保護領域に一切触れず隔離中間出力先 (`obj_colab_d0` / `bin_colab_d0`) で `linux-x64` GpuSim＋最新データ＋トレーナーを `gpusim_d0_colab.tar.gz` へ梱包 | ローカル Windows (Python 3.12 + 標準ライブラリ + `numpy`, .NET 8 SDK) |
| `colab_retrain_d0.ipynb` | 展開・1-bit パリティ確認・ベースライン診断・再学習 (`pbt_mps_turbo.py` / `train_synapse_turbo.py`)・同シード対比較・matplotlib 可視化・重み出力 | Google Colab GPU + Google Drive |
| `README.md` | 本ドキュメント（標準フロー・コマンド・規約） | — |

---

## 標準ワークフロー（一気通貫）

```text
[1] バランス編集 (Assets/Data/InventorySystem/items.json, enemies.json, 戦闘・経済コード等)
        │
        ▼
[2] ローカル即時計測 (collect_balance.py --runs 2000, 約 70 秒 / 本番確認は --runs 10000)
    └─ balance_report.md / summary.json / runs.csv / tiers_*.csv を確認
        │  ※ 変更前後の即時比較は compare_ab.py で即判定
        ▼
[3] Colab 向け梱包 (pack_colab_d0.py)
    └─ gpusim_d0_colab.tar.gz (任意で 24 MiB 分割) を Google Drive の MyDrive/gpusim_d0/ へ配置
        │
        ▼
[4] Google Colab 再学習 (colab_retrain_d0.ipynb: Cell 1 → 7)
    └─ 1-bit パリティ確認 → 学習前診断 → 再学習 → 同シード 10k 対比較 → 可視化 → rl_macro_ultra_max.bytes (1,592,456 B) 出力
        │
        ▼
[5] 重み反映＆ローカル最終検証
    └─ 出力された rl_macro_ultra_max.bytes を Assets/Resources/rl_macro_ultra_max.bytes へ配置
    └─ collect_balance.py (--rebuild-headless) ＋ compare_ab.py で同シード前後検証
```

---

## 標準コマンド例

### 1. ローカル総合バランス計測 (`collect_balance.py`)

```powershell
# 変更前のベースライン計測（2,000 ラン即時計測・約 70 秒目安）
python -X utf8 Tools/balance_retrain/collect_balance.py `
  --runs 2000 `
  --seed0 150000000 `
  --workers 16 `
  --rebuild-headless `
  --label before_edit `
  --out AutoRunLogs/balance_d0/before

# 本番判断・最終検証向け（10,000 ラン推奨・95% CI 幅 ±1 pp 未満）
python -X utf8 Tools/balance_retrain/collect_balance.py `
  --runs 10000 `
  --seed0 150000000 `
  --workers 16 `
  --rebuild-headless `
  --label after_retrain `
  --out AutoRunLogs/balance_d0/after

# 任意の別重み (.bytes) を Assets を書き換えずに試走する場合
python -X utf8 Tools/balance_retrain/collect_balance.py `
  --runs 2000 `
  --seed0 150000000 `
  --weights path\to\candidate.bytes `
  --label cand_test `
  --out AutoRunLogs/balance_d0/cand

# 任意で別の GpuSim.exe を併録する場合（保護対象 GpuSim.exe 以外を指定）
python -X utf8 Tools/balance_retrain/collect_balance.py `
  --runs 2000 `
  --seed0 150000000 `
  --gpu-sim path\to\alt\GpuSim.exe `
  --label with_gpu_diag `
  --out AutoRunLogs/balance_d0/with_gpu
```

**生成ファイル（`<out>/` 配下）**:
- `summary.json`: 全体勝率・95% Wilson CI・層別到達/死亡率・8 軸シャノン多様性・経済・消耗品・メタ情報（`items.json` / `enemies.json` / 重み SHA256・git commit・シード範囲）
- `runs.csv`: シード単位の勝敗・到達層・死因・ターン・所持金・主軸・武器・賽・取得秘宝数（`compare_ab.py` および外部グラフ入力用）
- `tiers_relics.csv` / `tiers_cards.csv` / `tiers_weapons.csv` / `tiers_dice.csv` / `tiers_enemies.csv`: 全品の提示数・取得数・ピック率・所持時勝率・全体勝率比リフト・95% Wilson CI・平均到達層・異常フラグ（`壊れ` / `弱すぎ` / `死に枠` / `低発動` / `高死因`）
- `balance_report.md`: 人間がそのまま読んでバランス調整判断できる 6 章構成レポート

### 2. 同シード A/B 比較 (`compare_ab.py`)

```powershell
python -X utf8 Tools/balance_retrain/compare_ab.py `
  --a AutoRunLogs/balance_d0/before `
  --b AutoRunLogs/balance_d0/after `
  --out AutoRunLogs/balance_d0/ab_before_vs_after
```

**生成ファイル**:
- `ab_report.md`: 共通シード McNemar 検定（正確両側 `p_exact`・連続補正 `chi2_cc`・95% CI）・層別到達/死亡率差・8 軸シェア＆勝率差・秘宝/端子カード/武器リフト変動 Top 15 / Bottom 15・敵危険度変動・経済差
- `ab_diff.json`: 上記全差分の構造化 JSON

### 3. Google Colab 用バンドル梱包 (`pack_colab_d0.py`)

```powershell
# 事前ドライラン（書き込みゼロで鮮度検査・4 頭重み検証・保護領域ガード確認）
python -X utf8 Tools/balance_retrain/pack_colab_d0.py --dry-run

# 本梱包（linux-x64 self-contained publish + gpusim_d0_colab.tar.gz 生成）
python -X utf8 Tools/balance_retrain/pack_colab_d0.py

# Google Drive 転送向けに 24 MiB 分割も作る場合
python -X utf8 Tools/balance_retrain/pack_colab_d0.py --split --split-mb 24
```

生成された `gpusim_d0_colab.tar.gz`（または `split/gpusim_d0_colab.tar.gz.part*`）を Google Drive の `MyDrive/gpusim_d0/` へアップロードし、`Tools/balance_retrain/colab_retrain_d0.ipynb` を Google Colab（GPU ランタイム）で開いて Cell 1 から順に実行します。

---

## 所要時間目安

| 作業ステップ | 条件目安 | 所要時間目安 |
|---|---|---|
| ローカル小規模スモーク (`collect_balance.py`) | 60 ラン・4 並列 | 約 3〜8 秒（初回ビルド込み 約 15 秒） |
| ローカル即時計測 (`collect_balance.py`) | 2,000 ラン・16 並列 | 約 60〜90 秒（約 70 秒目安） |
| ローカル本番確認 (`collect_balance.py`) | 10,000 ラン・16 並列 | 約 5〜6 分 |
| 同シード A/B 比較 (`compare_ab.py`) | 10,000 ラン対比較 | 1 秒未満 |
| Colab バンドル梱包 (`pack_colab_d0.py`) | `linux-x64` publish + tar.gz | 約 25〜45 秒 |
| Colab 再学習 (`colab_retrain_d0.ipynb`) | T4/L4 単機 (`train_synapse_turbo.py`) | 2〜6 時間（予算指定可・中断再開可） |
| Colab 再学習 (`colab_retrain_d0.ipynb`) | A100/RTX PRO 6000 (`pbt_mps_turbo.py --workers 0`) | 2〜12 時間（自動 2〜4 ワーカー MPS 並列） |

---

## モデル仕様・シード帯域規約・保護領域ルール

### 4 頭モデル形式（難易度 0）
- **ファイル名**: `Assets/Resources/rl_macro_ultra_max.bytes`（帯 0 専用を別配置する場合は `rl_macro_ultra_d0.bytes`）
- **厳密バイト数**: **`1,592,456 B`**（`UMAC` 272,412 B + `UWIR` 272,420 B + `UNAV` 272,420 B + `UATT` 775,204 B、全 IEEE-754 `<f4`・NaN/Inf 厳禁）
- **難易度 0 ヘッダ仕様**: `difficulty=0`, `uatt_flags=31`, `wire_scope=14`（下位バイト）, `nav_scope=1`

### シード帯域規約（厳守）
| シード範囲 | 用途 | 規約 |
|---|---|---|
| `0 .. 3,999,999` | 最終試験帯域（論文・リリース評価専用） | **計測・学習・探索での使用厳禁**（`collect_balance.py` / `eval_pair_fast.py` / `colab_retrain_d0.ipynb` が CLI/アサートで明示拒否） |
| `100,000,000 .. 139,999,999` | RL 訓練・オンライン再採掘帯域 | `train_synapse_turbo.py` / `pbt_mps_turbo.py` 専用 |
| `145,000,000 .. 146,999,999` | RL 検証（Validation）帯域 | 既定 `VAL_SEED0=146000000`（訓練・テストと完全独立） |
| `150,000,000+` | 未見テスト・ローカルバランス計測・A/B 比較 | **`collect_balance.py` / `eval_pair_fast.py` / `--diag-balance` 既定 (`150000000`)** |

### 絶対保護領域（ツールから一切編集・上書きしない対象）
- `Captures/rl/gpu/sim_neon/`
- `Captures/rl/gpu/sim/`
- `Captures/rl/gpu/sim_turbo/bin/Release/net8.0/GpuSim.exe`（および同ディレクトリ）
- `Captures/rl/gpu/sim_turbo/src/**`
- `docs/thesis/`
- `Captures/gui_slop/`
- `Assets/**`（ツールによる自動改変禁止。人間が意図してバランス調整・学習済み `.bytes` 反映を行う場合のみ手動操作）

`collect_balance.py` および `pack_colab_d0.py` には上記パスへの書き込みを事前拒否するパスガードを組み込んでいます。
