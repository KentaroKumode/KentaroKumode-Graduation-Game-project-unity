# Ultra RL (GpuSim Neon) 進捗・引き継ぎまとめ（Claude 引き継ぎ用）

最終更新: 2026-12-01（Phase 1〜3 全3頭重み × BOT挙動改善v2 合体完了：未見1万ラン勝率 **`96.31%`**・第6層到達率 **`99.26%`** 到達 ＆ Unity 反映済み）

---

## 1. エグゼクティブ・サマリー

1. **全3頭統合モデル（`UMAC + UWIR + UNAV`）× BOT挙動改善v2 で未見1万ラン勝率 `96.31%`（第6層到達 `99.26%`）到達！**
   - 〈歯車の軸〉レア化・〈常設の作業台〉上限3枚ナーフ後の環境にて、Google Colab G4（RTX PRO 6000 Blackwell 98GB）で **Phase 1 `UMAC`（90更新）＋ Phase 2 `UWIR`（60更新）＋ Phase 3 `UNAV`（60更新）** を完走し、手元の **BOT挙動改善v2** と合体して Unity 本番リソース `Assets/Resources/rl_macro_ultra_max.bytes`（`817,252 B`）へ組み込み完了。
   - 同一未見シード `150000000〜150009999`（10,000ラン・枠超過除外 `0 / 10000`）での段階的到達スコア：
     - `w7_init.bytes`（ナーフ前初期重み・BOT v1）：**`89.36%`**（敗北 1,064 件）
     - `macro_nerf.bytes`（Phase 1 `UMAC` 単体・BOT v1）：**`93.71%`**（敗北 629 件）
     - `ultra_final_combined.bytes`（Phase 1+2 `UMAC + UWIR`・BOT v1）：**`93.80%〜93.82%`**（敗北 620 件、6層到達 `97.82%`）
     - `ultra_final_combined.bytes` ＋ **BOT挙動改善v2**：**`94.27%`**（敗北 573 件、6層到達 `98.40%`）
     - `ultra_3head_combined.bytes`（Phase 1+2+3 `UMAC + UWIR + UNAV`・BOT v1）：**`95.93%`**（敗北 407 件）
     - **`ultra_3head_combined.bytes` ＋ BOT挙動改善v2（現在 Unity に組込済みの合体版）**：**`96.31%`**（`9,631 / 10,000` 勝、95% CI `[95.94%, 96.68%]`、**第6層到達率 `99.26%`**、敗北わずか **369 件** ＝ 2頭初期比で **敗北 `-40.5%` 削減**、道中死は `218件 → 74件` と **`-66.1%` 削減**）！
   - ※さらに現在、Google Colab G4 にてこの 3頭重み＋BOT v2 環境の上で **8時間 2周交互共進化プロファイル（`run_8h_polish.sh`）** が稼働中。

2. **第3の頭 `UNAV`（マップ航行ルート選択残差網）の実装・実重み 1ビット完全一致検証・実戦効果実証**
   - 0〜6層の全マス移動選択を `Super` ヒューリスティックへの残差スコア（`±3.5 tanh`）として推論・PPO学習する **`UNAV`（マジック `0x554E4156`）** を C# 本体・参照ハーネス・GPU シミュレータ（`UltraNavGpu.cs`）の3箇所に実装。
   - **実学習済み `ultra_3head_combined.bytes`（`817,252 B`）＋ BOT v2** での C#（`AutoRunner`）↔ GPU（`GpuSim`）突き合わせ（`seed 150000000〜`, 30ラン）を実施し、**30/30ラン・全11,148行が 100.0% 完全一致（不一致 `0`、判断数 3,952 完全一致）**、および `DiceBoundHeadless.exe --selftest`（288品 / 2,678フィールド失敗 `0`）を確認済み。
   - G4 での 60 更新により、1ランあたりの平均所持秘宝数が `29.4個 → 32.2個` に増加し、単独で `+2.11 pp`、BOT v2 との相乗効果込みで **`+2.51 pp`** の大幅勝率向上を達成。

3. **基盤改善（上限バッファ拡張 `stopped=0`・店カーネル 25倍高速コンパイル・抱え落ち激減・8時間共進化プロファイル）**
   - 枠超過停止（`stopped`）を構造体サイズ据え置きで根絶（`Pk.Cap 80→94` / `MaxDeck 80→96` / `MaxFx 64→80` / 常時秘宝の `St.fx` 非消費化 / `Junk.Max 16→32`）。
   - `KernelShopWQ` から到達不能な旧 `Super` 店ループを切り離し、`ShopGpu` の肥大インライン関数に `[NoInlining]` を適用したことで、**店ワープカーネルの初回PTX変換時間を `355秒 → 14秒`（25倍高速化、温キャッシュ時 `2秒`）** に短縮。
   - 長時間放置＆今後のアイテム大規模再編後のフル再適応に向け、`GROUP=16`（`48,000`ラン/バッチ）・コサインLR減衰・常駐1万ラン検証ピーク自動昇格を備えた **`run_8h_polish.sh`** を `gpusim_neon_colab.tar.gz` に同梱。

---

## 2. 重みファイル仕様（3チャンク連結 `.bytes`）

`UltraMacroPolicy.LoadFromBytes`（C# 本体）および `UltraTables.LoadWeights`（`GpuSim`）は、1つの `.bytes` ファイルから最大3チャンクを順次読み込む後方互換フォーマット：

| チャンク順 | マジック (LE uint32) | 名称 | 役割・対象局面 | サイズ |
|---:|---|---|---|---|
| 1 | `0x554D4143` (`UMAC`) | `UltraMacroPolicy` | 報酬提示・ショップ売買・鍛冶・休憩・イベント選択 | `272,412 B` |
| 2 | `0x55574952` (`UWIR`) | `UltraWirePolicy` | 戦闘中の端子カード山札配線（`scope=1`: ボス戦のみ残差加算、`±12.0 tanh`） | `+272,420 B`（計 `544,832 B`） |
| 3 | `0x554E4156` (`UNAV`) | `UltraNavPolicy` | 0〜6層マップ航行の次マス選択（最大12候補、Superスコアへの残差加算 `±3.5 tanh`） | `+272,420 B`（計 `817,252 B`） |

- 出力生成関数: `Captures/rl/gpu/sim_neon/work/train_neon/train_gpu_fast.py` の `write_combined_bytes(macro_net, wire_net, out_bytes, wire_scope=1, nav_net=nav_net)`。

---

## 3. 主要変更ファイル一覧（C# 本体 ↔ GPU 完全同期）

### 3.1 BOT 挙動改善 v2（C# 本体 ＆ `ref_rl_v3` ＆ GPU カーネル）
- **〈13番目の宣告〉（`Decree13th`）・〈死の宣告〉（`DeathSentence`）完全対応**
  - C#: `Assets/Scripts/AutoTest/AutoRunner.Combat.cs`, GPU: `src/Axes/AxRestB.cs`, `src/SuperWire.cs`, `src/Axes/AxReroll.cs`
  - 宣告発動ターン（`decree13th_armed`）のターン終了時軽減無視ダメージ `2 × (enemyDiceTotal + playerDiceTotal)` を①護符・回復薬の事前使用判定（シールド肩代わり考慮）、②配線効用 `OptimalUtilityCore` / `EvalCore`（このターンに撃破できれば被ダメ0、生存させれば軽減無視被ダメ加算＋シールド以外のブロック無効）、③振り直し方策 `MutualRerollPolicyCore` / `AxReroll.Wants`（`keyTurn` EV判定＆役ロック解除）の3箇所すべてに反映。
  - **効果**: 1万ランで計 **59件**（死因4位・5位）あった `13th_death` / `13th_death_elite` 戦の事故死が **Top 15 圏外（ほぼ全滅）** まで激減。
- **ヴェスカ〈処刑人の烙印〉（HP 20%以下即死）・〈鏡映の応答〉（シールド反射）・〈貫きの錐〉・大量出血の消耗品連動**
  - C#: `AutoRunner.Combat.cs`, GPU: `src/Axes/AxRestB.cs`
  - 処刑発動ターンの実質デッドラインを `unblocked + Ceil(MaxHP × 0.2)` に引き上げ、反射シールド展開時は HP 75%以下なら反射上限分も見込んで事前回復（反射自傷で攻撃不能になる詰みを解消）。回復薬は開幕最大2本＋予告後最大2本（1T最大4本）、護符は最大2枚重ね張りに対応。
- **戦術消耗品の抱え落ち解消**
  - C#: `Assets/Scripts/AutoTest/AutoRunner.Tactics.cs`, GPU: `src/Run/TacGpu.cs`, `GpuSim.csproj`
  - **〈瞬光ランタン〉（`TacticChisel`）**: 「ランタン単体でゲージ満タン」だけでなく **「ランタン＋今ターンの最良配線でゲージ満タンに届く」** 場合、および大技ターン以外の危険被弾ターン（被弾 ≥ 現在HPの50% または処刑発動中）にも解禁。未到達加算時は `tele.downGauge` も同期更新して後続の配線評価が確実にブレイクを取り切るよう改善（抱え落ち `48件 → 12件`、`-75%`）。
  - **〈鎧割りの酸瓶〉（`TacticAcid`）**: 1ターン目限定（`head`）制限を撤廃し、構え・形態変化後を含む任意のターンで最大2本まで使用可能化。
  - **比較使用4種（潤滑油・共鳴玉・急所針・風替わり羽根）**: 宣告発動中・HP 50%以下・致死予告時は道中温存ペナルティ `keep` を `0` に解除（戦術消耗品全体の抱え落ち `81件 → 26件`、`-68%`）。

### 3.2 シミュレータ高速化・上限拡張
- `src/Run/ShopGpu.cs` / `ShopBot.cs` / `RunDriverGpu.cs`: `VisitUltra` 分離＋`OpenShop` / `BuildItemSlot` / `TryRerollCore` の `[NoInlining]` 化により、`KernelShopWQ` の初回コンパイルを **`355s → 14s`** に短縮。
- `src/Axes/AxRestD.cs` / `src/Run/RunSt.cs` / `CmbBridge.cs` / `ShopRef.cs`: 山札・秘宝・ジャンク上限拡張（`stopped=0`）。
- `src/Run/UltraNavGpu.cs` / `NavWarp.cs` / `Assets/Scripts/AutoTest/Ultra/UltraNavPolicy.cs` / `AutoRunner.Ultra.cs`: 第3の頭 `UNAV` 実装。
- `Captures/rl/gpu/train/gtrj.py` / `src/Run/RunDriver.cs` / `colab_neon/pack_neon.py`: GTRJ 並列展開・ゼロコピー読込・`/dev/shm` 対応 Colab パッケージ。

---

## 4. 10,000 ラン段階比較診断サマリー（2頭→BOT改善v2→3頭合体）

（同一シード `150000000〜150009999`、有効完走 `10,000 / 10,000`、枠超過除外 `0`）
詳細レポート：
- 2頭＋BOT改善前：`Captures/rl/gpu/sim_neon/work/results_nerf_v1/balance_nerf_v1_10k.md`
- 2頭＋BOT改善v2：`Captures/rl/gpu/sim_neon/work/results_nerf_v1/balance_nerf_v1_bot_v2_10k.md`
- **3頭＋BOT改善v2（最新本番）**：`Captures/rl/gpu/sim_neon/work/results_nerf_v1/balance_nerf_v1_3head_bot_v2_10k.md`

| 指標 | 2頭 + BOT改善前 | 2頭 + BOT改善v2 | **3頭 (`+UNAV`) + BOT改善v2** | 2頭初期からの通算変化 |
|---|---:|---:|---:|---:|
| **ヴェスカ撃破率** | `93.80%` (9,380勝) | `94.27%` (9,427勝) | **`96.31%` (9,631勝)** | **`+2.51 pp`**（敗北 **-251件 / -40.5%**） |
| **第6層到達率** | `97.82%` (道中死 218) | `98.40%` (道中死 160) | **`99.26%` (道中死 74)** | **`+1.44 pp`**（道中死 **-144件 / -66.1%**） |
| **全敗北ラン数** | `620 件` | `573 件` | **`369 件`** | **`-40.5%`** |
| **平均所持秘宝数 / 山札** | `29.4 個` / `38.6 枚` | `29.4 個` / `38.6 枚` | **`32.2 個` / `38.4 枚`** | **秘宝 `+2.8個`（山札肥大なし）** |
| **`13th_death` 系敗北数** | `59 件`（死因4・5位） | Top 15 圏外 | **`4 件` のみ** | **`-93.2%`** |
| **完全回復薬 抱え落ち死亡** | `41 件` | `16 件` | **`8 件`**（全ランの `0.08%`） | **`-80.5%`** |
| **戦術消耗品 抱え落ち死亡** | `81 件`（ランタン48） | `26 件`（ランタン12） | **`28 件`**（ランタン16） | **`-65.4%`** |

### 主軸ビルド別ヴェスカ勝率（3頭＋BOT改善v2・シャノン多様性 `59.6%`）
- **出血軸**（シェア `57.6%`）：**`96.74%`**
- **会心軸**（シェア `16.6%`）：**`96.39%`**
- **毒軸**（シェア `16.1%`）：**`96.90%`**
- **役軸**（シェア `6.0%`）：**`92.18%`** / **シールド軸**（`1.5%`）：**`93.42%`** / **充電軸**（`1.3%`）：**`96.12%`** / **山札軸**（`0.8%`）：**`89.02%`**
- 最終装備4大レジェンダリ武器も完全均等分散（デュランダル `25.2%` [勝率 `97.31%`]・ドーンブリンガー `25.2%` [`96.59%`]・ノクタリア `24.3%` [`96.17%`]・血帝廻天 `24.0%` [`98.25%`]）。

---

## 5. 検証・再現コマンドリファレンス

```powershell
# 1. C# ヘッドレスビルド & 自己診断 (288品 / 2678フィールド照合)
dotnet build "c:\Users\kumod\My project\Tools\headless\DiceBoundHeadless.csproj" -c Release
& "c:\Users\kumod\My project\Tools\headless\bin\Release\net8.0\DiceBoundHeadless.exe" --selftest

# 2. GpuSim ビルド & 実3頭重み (UMAC+UWIR+UNAV) C#↔GPU 1ビット完全一致検証
dotnet build "c:\Users\kumod\My project\Captures\rl\gpu\sim_neon\GpuSim.csproj" -c Release
& "c:\Users\kumod\My project\Captures\rl\gpu\sim_neon\bin\Release\net8.0\GpuSim.exe" --run-ref 150000000 30 "c:\Users\kumod\My project\Captures\rl\gpu\sim_neon\work\dbg\ref_real_3head_30.bin" --bot ultra --weights "c:\Users\kumod\My project\Assets\Resources\rl_macro_ultra_max.bytes"
& "c:\Users\kumod\My project\Captures\rl\gpu\sim_neon\bin\Release\net8.0\GpuSim.exe" --run-gpu "c:\Users\kumod\My project\Captures\rl\gpu\sim_neon\work\dbg\ref_real_3head_30.bin" --bot ultra --weights "c:\Users\kumod\My project\Assets\Resources\rl_macro_ultra_max.bytes"

# 3. 10,000ラン バランス・抱え落ち診断レポート出力
& "c:\Users\kumod\My project\Captures\rl\gpu\sim_neon\bin\Release\net8.0\GpuSim.exe" --diag-balance 10000 --seed0 150000000 --bot ultra --weights "c:\Users\kumod\My project\Assets\Resources\rl_macro_ultra_max.bytes" --retry-lost 0 --retry-wave2 0 --out "c:\Users\kumod\My project\Captures\rl\gpu\sim_neon\work\results_nerf_v1\balance_nerf_v1_3head_bot_v2_10k.md"
```

---

## 6. Phase 3（`UNAV` マップ航行残差学習）結果 ＆ 8時間共進化プロファイル

### 6.1 全評価結果まとめ（`seed 150000000〜150009999`・10,000ラン・除外 `0`）

| モデル / エンジン構成 | チャンク構成 | ヴェスカ撃破率 | 第6層到達率 | 敗北ラン数 | 備考 |
|---|---|---:|---:|---:|---|
| `macro_nerf.bytes` (BOT v1) | 1頭 (`UMAC`) | `93.71%` | — | 629 件 | Phase 1 完了時点 |
| `ultra_final_combined.bytes` (BOT v1) | 2頭 (`UMAC+UWIR`) | `93.82%` | `97.82%` | 618 件 | Phase 2 完了時点 |
| `ultra_final_combined.bytes` (**BOT v2**) | 2頭 (`UMAC+UWIR`) | `94.27%` | `98.40%` | 573 件 | BOT改善v2 単体効果 (`+0.47 pp`) |
| `ultra_3head_combined.bytes` (BOT v1) | 3頭 (`UMAC+UWIR+UNAV`) | `95.93%` | — | 407 件 | Phase 3 `UNAV` 単体効果 (`+2.11 pp`, `>7σ`) |
| **`ultra_3head_combined.bytes` (BOT v2)** | **3頭 (`UMAC+UWIR+UNAV`)** | **`96.31%`** | **`99.26%`** | **369 件** | **合体完了・現在 `Assets/Resources/rl_macro_ultra_max.bytes` に反映済み** |

### 6.2 Colab G4 8時間高精度共進化プロファイル（`run_8h_polish.sh`：現在稼働中）
`Captures/rl/gpu/sim_neon/work/colab_neon/gpusim_neon_colab.tar.gz` に最新 BOT v2 バイナリ・3頭初期重み一式・`run_8h_polish.sh` をパッケージ済み：
- **既存3頭からの2周交互共進化（`UMAC:58 → UNAV:48 → UWIR:42 → UMAC:36 → UNAV:32`、計216更新 ≒ 1,036万ラン）**:
  ```bash
  TAG=polish_8h SRC_TAG=nerf_v1 HOURS=8 bash /content/gpusim_neon/run_8h_polish.sh
  ```
- **アイテム・カードの数値大規模再編後のゼロからのフル再学習（12/10 凍結までの G4 100h 枠活用用）**:
  ```bash
  FROM_SCRATCH=1 TAG=rebal_v1 HOURS=8 bash /content/gpusim_neon/run_8h_polish.sh
  ```
- 8時間プロファイル完了後は、Google Drive の `MyDrive/gpusim_neon/train/polish_8h/ultra_3head_polished.bytes`（または `results_polish_8h.tar.gz`）で `Assets/Resources/rl_macro_ultra_max.bytes` を上書きすれば、共進化後の最新重みがそのまま反映される。
