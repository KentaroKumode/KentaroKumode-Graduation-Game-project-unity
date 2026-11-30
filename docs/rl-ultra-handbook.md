# RL & Ultra[MAX] 運用ハンドブック（Claude 向け引き継ぎ）

作成日: 2026-11-27  
対象: `DiceBound` の強化学習済みマクロ推論器 `WiringSkill.Ultra`（純 C# 推論・Python/GPU 不要）および `wt/rl-combat` の学習パイプライン。

---

## 1. 概要：`Ultra` 技量とは何か

`AutoRunner.WiringSkill.Ultra`（enum 値 `4`）は、**戦闘配線と航行は Super と同一**のまま、**ビルド構築の 4 領域（秘宝提示・ショップ・イベント・端子報酬）を強化学習済みニューラルネット（DeepSets Embedding + 2 層 Tanh MLP）で決定論的に推論する**最上位 BOT 技量。

- **Python / GPU / 外部プロセス不要**：Unity Editor と `DiceBoundHeadless` の両方で純 C# 推論（1 判断 `< 0.05 ms`、16 並列で 512 ラン ≒ 36 秒）。
- **既存技量への影響ゼロ**：`Naive` / `Optimal` / `Super` は 1 ビットも変化しない。
- **用途別プロファイル（`AutoRunner.ultraProfile`）**：
  - `UltraProfile.Max`（既定・導入済み）：`Assets/Resources/rl_macro_ultra_max.bytes` — 標準難易度・対ヴェスカ最強勝率（**68.82%** / n=2,008）。
  - `UltraProfile.HighMax`（将来用）：`Assets/Resources/rl_macro_ultra_high_max.bytes` — 最高難易度（難易度 10・七つの大罪）対ヴェスカ用。未配置時は `Max` へフォールバック。
  - `UltraProfile.Low`（将来用）：`Assets/Resources/rl_macro_ultra_low.bytes` — 3 層ボス用。未配置時は `Max` へフォールバック。

### 関連ファイル（本体リポジトリ）
| ファイル | 役割 |
|---|---|
| `Assets/Scripts/AutoTest/Ultra/UltraMacroPolicy.cs` | 純 C# 推論器・`UltraProfile` enum・バイナリ読み込み・パッシブ/端子 ID マップ |
| `Assets/Scripts/AutoTest/Ultra/AutoRunner.Ultra.cs` | 秘宝提示 / ショップ / イベント / 端子報酬の特徴量生成と `UltraMacroPolicy.Choose` 呼び出し |
| `Assets/Resources/rl_macro_ultra_max.bytes` | 学習済み重みバイナリ（272,412 bytes、`UMAC` ヘッダ + float32 生配列） |
| `Tools/headless/DiceBoundHeadless.csproj` | `rl_macro_ultra_*.bytes` を `Resources/` へ自動コピー |
| `Tools/export_ultra_weights.py` | PyTorch `.pt` → `.bytes` 変換スクリプト |
| 接続フック（最小差分） | `AutoRunner.cs` / `AutoRunner.Step.cs` / `BotHooks.cs` / `AutoRunner.Shop.cs` / `AutoRunner.Events.cs` / `AutoRunner.Terminals.cs` |

---

## 2. 実測ベンチマーク（同一 2,008 シード・標準難易度）

| 段階 | RL の担当領域 | 3 層クリア | ヴェスカ完全クリア | 増分 / 結論 |
|---|---|---:|---:|---|
| 現行 Super | なし（基準） | 70.47% | **24.10%** | 基準 |
| Combat RL v2 | 戦闘配線のみ | 69.90% | 24.90% | +0.3 pt（Super 配線はほぼ最適） |
| Macro Step 1 | 秘宝提示・見送り | 79.73% | **40.99%** | +16.89 pt |
| Macro Step 2 | ＋ショップ（購入・リロール・退店） | 88.50% | **62.20%** | +21.21 pt（最大ボトルネック） |
| **Macro Step 3a (`Ultra[MAX]`)** | **＋イベント選択＋端子報酬** | **90.09%** | **68.82%** | **+6.62 pt（累計 2.86 倍・完成形）** |
| Step 3a 追加仕上げ（+150 更新） | 同上 | 90.84% | 67.98% | 誤差範囲（収束確認） |

### 検証済みで「やらなくてよい」領域（再試行不要）
同じ 68.82% 脳（`macro_v3a_68pct_bak.pt`）上で検証し、いずれも伸びない／悪化することを確認済み：
1. **戦闘配線 RL**：+0.3 pt のみ（Super の 1 ターン効用関数はすでにほぼ最適）。
2. **航行判断 RL（Step 3b）**：60 更新（約 3,500 ラン）で伸びゼロ（Super の `MacroTarget`＋嵐評価はすでにほぼ最適）。
3. **残す印 `handKeepPolicy=Planned`**：68.82% → **67.16%**（−1.66 pt 悪化。次ターンのドロー減少が痛い）。
4. **ボスダウン狙い `downAimPolicy=Aim`**：68.82% → **68.95%**（+0.13 pt、誤差内。`downTimingAware` / `downRerollPlan` / `downGaugeNoAttackHold` でカバー済み）。
5. **ショップの戦術消耗品 ID 化**：68.82% → **66.91%**（−1.91 pt 悪化。現行価格では秘宝購入優先が最適）。

---

## 3. `Ultra[MAX]` から見えたゲームバランス所見

- **4 職バランス**：Berserker 70.9% / Swordsman 68.8% / Knight 68.3% / Assassin 66.9%（最大差 4.0 pt で極めて健全）。
- **敗因フロア（2,000 ラン）**：1F・2F・4F 死 **0.0%** / 3F 3.6% / 5F 6.3% / 6F 8.9% / 7F（ヴェスカ）12.4%。
- **8 軸バランス（Step 3a 解剖・n=2,000）**：
  - 出血 74.3%（採用 38.4%）/ 毒 71.5%（20.3%）/ 会心 70.6%（9.3%）/ シールド 63.8%（6.3%）/ 充電 60.0%（8.2%）/ 役 57.8%（16.0%）/ 山札 57.7%（1.3%）
  - 端子 RL により **シールド（+29.3 pt）・山札（+32.7 pt）** が劇的に復活し、7 軸すべてが 57.7〜74.3% で成立。
- **ショップのリロール**：Super 4.82 回/ラン → Ultra **0.20 回/ラン**（現行コストではほぼ罠）。
- **臨界（採用 0.0% の原因と調整方針）**：
  - Super 軸寄せベンチで検証した結果、臨界自体は弱くなかった（22.9〜24.0% vs 毒 20.7% / 出血 27.0%）が、**序盤 3F 死が多い（56 vs 出血 38）のに終盤 7F 勝率が出血を超えない（51.8% vs 53.9%）**ため、勝率最大化の Ultra が序盤で見送り続けていた。
  - **方針 ①（ハイリスク・ハイリターン軸）**を採用：序盤の危うさ（`BurstBase=25`）は残し、終盤スケール（雷管・眼鏡・超臨界・暴れ窯・帳簿外・爆炎斬り）を引き上げて「3F を抜ければ最強のロマン軸」へ調整。

---

## 4. 再学習・新プロファイル作成手順（`HIGH-MAX` / `LOW` / バランス改定後）

学習パイプラインは別 worktree `C:\Users\kumod\wt\rl-combat\Tools\rl\train_macro.py` にある。
**注意**：Macro RL は CPU 律速のため、**ローカル 16 並列の方が Colab（8 vCPU）より約 2.2 倍速い**（12,000 手/更新 ≒ 6.3 秒）。

### A. 既存 `MAX` 脳のファインチューニング（バランス変更後など）
1. バランス変更を `wt/rl-combat` へ反映して `DiceBoundHeadless.csproj` をビルド。
2. ローカル 16 並列で PPO 実行（100〜150 更新 ≒ 12〜18 分）：
   ```powershell
   python C:\Users\kumod\wt\rl-combat\Tools\rl\train_macro.py train `
     --no-nav --updates 150 --rollout 12000 --workers 16 --lr 3e-5 --ent 0.001 `
     --init-from "c:\Users\kumod\My project\Captures\rl\macro_v3a_68pct_bak.pt" `
     --ckpt "c:\Users\kumod\My project\Captures\rl\macro_v3a_new.pt"
   ```
3. 重みを本体へ書き出し（C# 変更不要）：
   ```powershell
   python "c:\Users\kumod\My project\Tools\export_ultra_weights.py" "c:\Users\kumod\My project\Captures\rl\macro_v3a_new.pt" max
   ```

### B. `Ultra[HIGH-MAX]`（最高難易度・対ヴェスカ）を作る場合
- `train_macro.py` の `BASE` で `enableAllDebuffs="True"`（または `challengeCardDifficulty="10"`）にして、`macro_v3a_68pct_bak.pt` からファインチューニング → `export_ultra_weights.py <ckpt.pt> high_max` で `Assets/Resources/rl_macro_ultra_high_max.bytes` を出力。

### C. `Ultra[LOW]`（3 層ボス用）を作る場合
- `train_macro.py` の `run_reward()` を **3 層クリア（`c3`）特化**（例：`c3` で `+3.0`、3 層以降は小さく）に変更して学習 → `export_ultra_weights.py <ckpt.pt> low` で `Assets/Resources/rl_macro_ultra_low.bytes` を出力。

### 重要な設計上の注意点（Claude 向け）
- **語彙 ID の決定論性**：`UltraMacroPolicy.PassiveIndex`（`1..~220`）と `TerminalIndex`（`300..511`）は `StringComparer.Ordinal` 昇順で動的に採番される。**秘宝や端子を新規追加・削除・リネームすると ID 番号がずれるため、必ず再学習＋再エクスポートすること**。
- **重みバイナリ形式（`UMAC`）**：先頭 4 バイト `"UMAC"` + `<5i` (`vocab, emb, msd, mcd, h`) + float32 行優先の 9 テンソル（`item_emb`, `enc.0.w/b`, `enc.2.w/b`, `score.0.w/b`, `score.2.w/b`）。`value.*` は推論に不要なので含めない。
- **ハイブリッド BC のコツ**：新しい判断領域を足すときは、既存領域を既存 `.pt` 教師・新規領域を Super 教師にして `--epochs 5` だけ BC してから PPO に入ると、価値関数 $V(s)$ のショックによる崩壊を防げる。
