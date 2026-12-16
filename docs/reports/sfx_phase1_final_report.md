# DICE BOUND — SFX Phase 1 制作・検収・Unity 組込 最終報告書

- **作成日**: 2026-12-16
- **対象範囲**: Phase 1（戦闘コア＋UI コア 全 34 エントリ / 37 WAV）
- **最終状態**: **人間検収 37 / 37 合格（リテイク 0・未判定 0）→ `Assets/Resources/Game2D/Sfx/` 配置および新規 7 音 C# 配線完了**
- **正本仕様**: `sfx_phase1_goal_spec.md`（ゼロベース絶対水準・3 段階独立盲検 QC）

---

## 1. エグゼクティブサマリー

| 項目 | 結果 |
|---|---|
| **人間最終検収（v11）** | **37 / 37 合格**（リテイク希望 0 / 未判定 0） |
| **Unity 組込 WAV 数** | **37 WAV**（既存 30 音を `.meta` GUID 維持で上書き + 新規 7 音を追加、拡張子競合 0 件） |
| **組込 SHA-256 照合** | **37 / 37 完全一致**（`Assets/Resources/Game2D/Sfx/` ⇔ `phase1_final_37_sha256.json`） |
| **旧 WAV ロスレス退避** | 上書き対象 30 音を `Tools/sfx_real/phase1_master/pre_deploy_backup/20261216/` へ保存済 |
| **新規 7 音の C# 配線** | **7 / 7 配線完了**（計 5 スクリプト + `Game2DSfxWiringTests.cs` へ 37 音回帰テスト追加） |
| **客観 DSP ゲート** | **37 / 37 PASS（警告 0 件）**（44,100 Hz / Mono / 16-bit PCM / DC=0 / クリッピング 0） |
| **絶対階層チェック（8 組）** | **8 / 8 PASS**（全ペア RMS 差 ≥ +1.0 dB / Peak 差 ≥ +0.8 dB） |
| **全 37 音 独立盲検スコア** | 平均 **91.77 / 100**（最低 **89.0** / 最高 **96.0**・致命欠陥 0） |
| **Stage 3 連続シーケンス盲検** | **3 / 3 PASS**（Seq 1: **92** / Seq 2: **93** / Seq 3: **94**、要調整 0） |
| **ElevenLabs 累計消費** | **18,226 文字クレジット**（累計 1,830 API コール / 200,000 枠の **9.11%**） |

---

## 2. 制作方針・品質保証プロセスと v1→v11 検収推移

### 2-1. 適用ルールと制作手法
- **バイアス遮断ゼロベース制作**: 制作・審査の全工程で既存仮音・旧生成資産の参照および試聴を遮断し、商用 2D 格闘／ソシャゲ効果音の絶対水準のみで制作・判定した。
- **法令・ライセンス遵守**: 既存ゲームや動画からの音声サンプリング・コピーを一切行わず、実音はすべて ElevenLabs Sound Effects API（`pcm_44100` ネイティブ優先）および `numpy` / `ffmpeg` による DSP 合成・マスタリングで構成した。
- **完全盲検 Audio Critic（Stage 2 & Stage 3）**: 制作担当と分離した読取専用サブエージェントに対し、メトリクスや制作ログを一切渡さず実音 MP3 のみで 6 軸 100 点採点（合格基準 85 点以上・全軸 70% 以上・致命欠陥 0）および 3 本のユニティゲイン連続シーケンス実聴を実施した。
- **SHA-256 段階ロック**: 人間検収で合格した音は毎ラウンド SHA-256 で保護し、次バージョンのリテイクによる意図しない品質後退を防止した。

### 2-2. 人間検収の推移（v2→v11）

| 版 | 合格 | リテイク | 未判定 | 主な技術的ブレイクスルー・対応内容 |
|---|---:|---:|---:|---|
| **v2** | 10 / 37 | 27 | 0 | 初回ゼロベース 37 音から戦闘系・一般 UI の不要なシンセ和音を撤廃し、無調ドライ設計へ転換。`ui_hover/click/open/close/tab`, `crit_axe`, `hit_enemy`, `hurt`, `flare_burst`, `role_fired` の 10 音を初回ロック。 |
| **v3** | 24 / 37 | 10 | 3 | 重量卓上ダイス（`dice_1..3`）、非スパーク物理ソケットロック（`wire`）、非金属・重量盾系（`charge_shield*`, `hit/crit_shield`）、重斧（`hit_axe`）、`victory` / `defeat` 継ぎ目解消で +14 音合格。 |
| **v4** | 27 / 37 | 9 | 1 | `hit_crit`（非金属・肉斬裂）、`block`（ゲーム的硬質ガード）、`enemy_death`（ノイズなし自然減衰）、`battle_start`（空間リバーブ強化）、`dice_3` 末尾フェード整形が合格。 |
| **v5** | 33 / 37 | 4 | 0 | `ui_confirm` を用途変更に合わせ乾いた画面タップ音へ再設計、`slash_swing`（純ドップラー）、`hit_slash`（非金属・肉切断感）が合格。 |
| **v6** | 32 / 37 | 4 | 1 | `hand_deal` を 85ms 高速紙フリック（0.185s）へ短縮し合格。4.8–5.5kHz ローパスと大幅ピッチシフトに起因する音質低下原因を特定し、ネイティブ `0.00st`・`15–16kHz` 広帯域設計へ統一。 |
| **v7** | 33 / 37 | 3 | 1 | `term_fire` を冒頭 49ms の極短フロントクリック（`Click 1`）へ特化し合格。 |
| **v8** | 34 / 37 | 3 | 0 | `chase_riser` / `chase_hit` を 100% 生録音オーケストラ（シンセ・金属臭ゼロ）へ刷新し両方合格。`decide` のホワイトノイズ原因（空気感レイヤー・高域リバーブ）を除去。 |
| **v9** | 36 / 37 | 1 | 0 | `decide` を落ち着いたクール確定音（`calmA`）へ調整、`role_formed` を長三度ゼロのダーク卓上ラチェットロック型（`coolB`）へ刷新し 2 音とも合格。 |
| **v10** | 36 / 37 | 1 | 0 | 最終残り `down_gauge_break` の長いガラス破片尾音（ガチャガチャ）と爆弾低音を撤廃し、クリティカル一閃型（`critC`）を新造。人間から「v9 をほんのちょっと混ぜる」調整指示。 |
| **v11** | **37 / 37** | **0** | **0** | `v10 critC` 主軸へ `v9` の初期ガラス破砕のみトランジェント同期＋尾音制御で融合した `mixB`（盲検 92.0 / Stage 3 94）で最終合格。**全 37 音コンプリート。** |

---

## 3. Unity 組み込み・C# 配線・回帰テスト

### 3-1. WAV 配置およびバックアップ
- **配置先**: `Assets/Resources/Game2D/Sfx/<clip_id>.wav`（全 37 ファイル、44.1 kHz / Mono / 16-bit PCM）
- **既存上書き（30 音）**: 既存の `.wav.meta`（Unity GUID）を一切変更せず `.wav` 本体のみ差し替え。旧ファイルは `Tools/sfx_real/phase1_master/pre_deploy_backup/20261216/` と `backup_manifest.json` へ退避済み。
- **新規追加（7 音）**: `hand_deal.wav`, `term_pickup.wav`, `term_fire.wav`, `enemy_death.wav`, `down_gauge_break.wav`, `role_formed.wav`, `role_fired.wav`（非 WAV 拡張子との競合 0 件）。
- **ロールバック**: 上書き 30 音は `pre_deploy_backup/20261216/*.wav` の書き戻し、新規 7 音はファイル削除および下記 C# 変更の revert で完全に組込前状態へ戻せる。

### 3-2. 新規 7 音の Unity C# 配線一覧
既存 30 音は組込前から C# 上で直接参照済みのため、WAV 差し替えのみで即時反映される。未配線だった新規 7 音は、BOT 駆動・バッチ実行を抑止（`!Application.isBatchMode && !GameHooks.BotDriving`）した上で以下の通り実ゲームイベントへ接続した。

| Clip ID | Issue | 変更ファイル | 発火タイミング・実装概要 |
|---|---|---|---|
| `down_gauge_break` | `#188` | `Assets/Scripts/UI/Game2D/Game2DSfxHost.cs` | `OnCombatCue` の `CombatManager.CombatCue.BossDownStart`（ボスがダウン状態へ突入した瞬間）で `Game2DSfx.Play("down_gauge_break")` を再生。 |
| `enemy_death` | `#193` | `Assets/Scripts/UI/Game2D/Battle/Game2DBattleFx.cs`<br>`Assets/Scripts/UI/Game2D/Battle/Game2DBattleFx.Support.cs` | 撃破霧散フェーズ遷移を単一ヘルパ `EnterDying()` へ集約（通常攻撃・コンボスキップ・毒出血 DoT・援護射撃の全 4 経路）し、遷移時に 1 回だけ `Game2DSfx.Play("enemy_death")` を再生。 |
| `hand_deal` | `#206` | `Assets/Scripts/UI/Game2D/Game2DBattleLcd.cs` | `handOn`（手札表示状態）の `false → true` 立ち上がりエッジを `_prevHandOn` で検知し、各ターン開始の手札展開時に 1 回だけ `Game2DSfx.Play("hand_deal", 0.9f)` を再生（リロール中の誤再発火なし）。 |
| `term_pickup` | `#207` | `Assets/Scripts/UI/Game2D/Game2DBattleLcd.cs` | `Pointer(Vector2)` 内でダイスまたは対象選択可能カードのドラッグ開始（`_dragDie >= 0 || _dragCard >= 0`）を検知した瞬間に 1 回だけ `Game2DSfx.Play("term_pickup", 0.9f)` を再生。 |
| `role_formed` | `#194` | `Assets/Scripts/UI/Game2D/Game2DBattleLcd.cs` | `StepBandState` でロール着地後の `P.Wire` 突入時に `_sim.roles.Count > 0` であれば `rollGeneration` ごとに 1 回だけ `Game2DSfx.Play("role_formed", 0.95f)` を再生。 |
| `role_fired` | `#194` | `Assets/Scripts/UI/Game2D/Battle/Game2DBattleSim.cs` | `OnCombatCue` でターン解決中の `CombatManager.CombatCue.Role` を `_roleFiredCaptured` に捕捉し、`Resolve(cm)` 内で `decide` 直後（`+0.08s`）に `Game2DSfx.PlayDelayed("role_fired", 0.08f, 0.95f)` を再生。 |
| `term_fire` | `#214` | `Assets/Scripts/UI/Game2D/Battle/Game2DBattleSim.cs` | `Resolve(cm)` 内で実発火端子数 `lastOutcome.fired.Count`（最大 4 連）に応じ、`+0.12s`（役発動時は `+0.16s`）から `0.08s` 間隔・微上昇ピッチ（`1.00 + 0.04*i`）で `Game2DSfx.PlayDelayed("term_fire", ...)` を再生。 |

### 3-3. 回帰テスト追加
- `Assets/Editor/Tests/Game2DSfxWiringTests.cs` に `Phase1MasterClips_All37ExistNonEmptyAndReferencedInCode()` を追加し、Phase 1 全 37 WAV の実在・非空サイズ（`> 1000 B`）および `Assets/Scripts/` 内でのコード参照（`dice_*` は `ComposedPrefixes` 経路）を自動検証できるようにした。

---

## 4. 全 37 マスター WAV 最終カタログ

| # | Clip ID | Issue | Group | Tier | 組込 | 最終版 | 盲検点 | 尺 (s) | Peak (dB) | Act RMS (dB) | SHA-256 (先頭12桁) |
|---:|---|---|---|---:|---|---|---:|---:|---:|---:|---|
| 1 | `ui_hover` | #288 | A | T1 | 上書き | v2-R1 | **90.0** | 0.055 | -12.32 | -24.00 | `f3b4f484d40f` |
| 2 | `ui_click` | #285 | A | T2 | 上書き | v2-R1 | **89.0** | 0.100 | -8.42 | -19.00 | `93ea46f1e3bc` |
| 3 | `ui_confirm` | #287 | A | T2 | 上書き | v5-R1 | **91.5** | 0.090 | -8.58 | -19.20 | `f23ca79b3a1a` |
| 4 | `ui_open` | #289 | A | T2 | 上書き | v2-R3 | **90.0** | 0.185 | -8.51 | -19.00 | `e5923557fce4` |
| 5 | `ui_close` | #286 | A | T2 | 上書き | v2-R3 | **89.5** | 0.160 | -8.58 | -19.00 | `a9da7852c850` |
| 6 | `ui_tab` | #290 | A | T2 | 上書き | v2-R3 | **89.5** | 0.120 | -8.57 | -19.00 | `30408e33954e` |
| 7 | `ui_error` | #324 | A | T2 | 上書き | v3-R2 | **91.5** | 0.220 | -8.32 | -19.00 | `b1d78f667a34` |
| 8 | `decide` | #263 | A | T3 | 上書き | v9-R1 (calmA採用) | **92.5** | 0.360 | -6.01 | -16.10 | `95dae5c9d82d` |
| 9 | `dice_1` | #264 | B | T3 | 上書き | v3-R1 | **94.0** | 0.360 | -5.42 | -16.21 | `8906ed272eaf` |
| 9 | `dice_2` | #264 | B | T3 | 上書き | v3-R1 | **94.0** | 0.400 | -5.21 | -15.95 | `4ec5abba49d8` |
| 9 | `dice_3` | #264 | B | T3 | 上書き | v4-R1 | **93.5** | 0.560 | -5.51 | -16.03 | `b6db36914bbc` |
| 10 | `wire` | #292 | B | T3 | 上書き | v3-R1 | **96.0** | 0.210 | -5.43 | -16.00 | `d88869bd01d6` |
| 11 | `hand_deal` | #206 | B | T2 | 新規+配線 | v6-R1 | **93.5** | 0.185 | -8.72 | -19.00 | `c79339115357` |
| 12 | `term_pickup` | #207 | B | T2 | 新規+配線 | v3-R1 | **91.0** | 0.110 | -8.58 | -19.00 | `a0bc77e50343` |
| 13 | `term_fire` | #214 | B | T3 | 新規+配線 | v7-R1 | **92.5** | 0.130 | -6.15 | -15.80 | `d07306c52e4e` |
| 14 | `slash_swing` | #283 | C1 | T3 | 上書き | v5-R1 | **92.5** | 0.279 | -5.48 | -16.00 | `64aa4ee34de7` |
| 15 | `hit_slash` | #275 | C1 | T4 | 上書き | v5-R1 | **93.5** | 0.380 | -3.46 | -13.20 | `a3750bffe01a` |
| 16 | `hit_crit` | #272 | C1 | T5 | 上書き | v4-R1 | **92.5** | 0.860 | -1.80 | -10.15 | `2d66db9344be` |
| 17 | `hit_axe` | #271 | C1 | T4 | 上書き | v3-R1 | **91.5** | 0.500 | -3.46 | -12.75 | `b2615607a8cd` |
| 18 | `crit_axe` | #260 | C1 | T5 | 上書き | v2-R2 | **93.0** | 0.980 | -1.80 | -10.20 | `ee97b57017ca` |
| 19 | `charge_shield` | #256 | C1 | T3 | 上書き | v3-R2 | **91.0** | 0.500 | -5.55 | -16.10 | `5ba7afff196e` |
| 20 | `charge_shield_crit` | #257 | C1 | T5 | 上書き | v3-R1 | **92.0** | 0.880 | -3.16 | -12.35 | `99b89ae81881` |
| 21 | `hit_shield` | #274 | C1 | T4 | 上書き | v3-R1 | **91.0** | 0.470 | -3.28 | -12.93 | `97c8cecd9788` |
| 22 | `crit_shield` | #261 | C1 | T5 | 上書き | v3-R1 | **93.5** | 0.980 | -1.79 | -10.10 | `74a084cd1273` |
| 26 | `block` | #254 | C2 | T4 | 上書き | v4-R1 | **93.5** | 0.340 | -3.39 | -13.40 | `fc4d118fa27b` |
| 27 | `hit_enemy` | #273 | C2 | T4 | 上書き | v2-R2 | **90.0** | 0.400 | -3.41 | -12.20 | `8ef1870c99f2` |
| 28 | `hurt` | #276 | C2 | T4 | 上書き | v2-R4 | **89.0** | 0.240 | -3.38 | -13.00 | `5eab887b234c` |
| 23 | `chase_riser` | #259 | C2 | T3 | 上書き | v8-R1 | **91.0** | 0.920 | -5.47 | -15.92 | `346d39b4a868` |
| 24 | `chase_hit` | #258 | C2 | T4 | 上書き | v8-R1 | **93.0** | 0.460 | -3.50 | -12.85 | `bf7b9cbfae5f` |
| 25 | `flare_burst` | #268 | C2 | T5 | 上書き | v2-R4 | **90.5** | 1.250 | -1.78 | -10.20 | `1a041960c04c` |
| 29 | `enemy_death` | #193 | C2 | T4 | 新規+配線 | v4-R2 | **92.0** | 1.220 | -5.45 | -14.24 | `f72d7c451c21` |
| 30 | `down_gauge_break` | #188 | C2 | T5 | 新規+配線 | v11-R2 (mixB昇格) | **92.0** | 1.040 | -2.42 | -11.62 | `c2b5cc932627` |
| 31 | `role_fired` | #194 | C3 | T4 | 新規+配線 | v2-R3 | **89.0** | 0.380 | -3.36 | -12.00 | `6a0990639069` |
| 31 | `role_formed` | #194 | C3 | T4 | 新規+配線 | v9-R1 (coolB採用) | **89.5** | 0.920 | -3.39 | -12.40 | `b6b8ac5e6927` |
| 32 | `battle_start` | #253 | C3 | T5 | 上書き | v4-R1 | **94.5** | 2.220 | -1.86 | -10.90 | `4dc939074844` |
| 33 | `victory` | #291 | C3 | T5 | 上書き | v3-R1 | **92.0** | 1.900 | -2.01 | -10.80 | `36a586ca23bc` |
| 34 | `defeat` | #265 | C3 | T5 | 上書き | v3-R1 | **91.0** | 2.020 | -2.09 | -10.70 | `a6dabbff42fd` |

---

## 5. 絶対階層チェック（8 / 8 PASS） & Stage 3 連続シーケンス盲検（3 / 3 PASS）

### 5-1. 階層ペア検証
| 比較ペア | Active RMS 差 | Peak 差 | 判定 |
|---|---:|---:|:---:|
| `ui_click > ui_hover` | **+5.00 dB** | **+3.90 dB** | PASS |
| `decide > ui_click` | **+2.90 dB** | **+2.41 dB** | PASS |
| `hit_crit > hit_slash` | **+3.05 dB** | **+1.66 dB** | PASS |
| `crit_axe > hit_axe` | **+2.55 dB** | **+1.66 dB** | PASS |
| `hit_shield > charge_shield` | **+3.17 dB** | **+2.27 dB** | PASS |
| `crit_shield > hit_shield` | **+2.83 dB** | **+1.49 dB** | PASS |
| `charge_shield_crit > charge_shield` | **+3.75 dB** | **+2.39 dB** | PASS |
| `down_gauge_break > block` | **+1.78 dB** | **+0.97 dB** | PASS |

### 5-2. Stage 3 擬似プレイ連続シーケンス盲検 QC（v11 最終）
| シーケンス | 尺 | Peak | 盲検点 | 判定 | 審査官総評 |
|---|---:|---:|---:|:---:|---|
| `Tools/sfx_real/phase1_master/sequences/seq_1_ui_explore_gacha.wav` | 6.75s | -0.35 dBFS | **92 / 100** | **PASS** | UI操作から被弾、追撃アラート、演出バーストまでのTier階層と音量バランスが一貫している。ui_errorの否定的キャラクターとui_confirmの協和的かつ自然な余韻が明瞭に分離され、chase_riserからchase_hitにかけて金属臭のないオーケストラ緊張感が自然に接続している。 |
| `Tools/sfx_real/phase1_master/sequences/seq_2_battle_turn.wav` | 10.05s | -1.61 dBFS | **93 / 100** | **PASS** | 戦闘開始の広がりある余韻から卓上の紙・ダイス・ソケット接続、役成立の報酬感、斬撃・クリティカルまでの流れに統一感がある。各素材の聴感的な実在感が高く、通常斬撃とクリティカルの格差も明確。 |
| `Tools/sfx_real/phase1_master/sequences/seq_3_shield_climax_win.wav` | 10.80s | -1.79 dBFS | **94 / 100** | **PASS** | 防御からチャージ・重盾打撃、v11のdown_gauge_break、crit_axe、enemy_death、victoryまでのクライマックス構成が極めて明快。焦点のdown_gauge_breakは、クリティカル破壊の華やかさと控えめで硬質なガラス破砕質感が単一のイベントとして自然に融合しており、前後の重低音打撃との帯域対比も機能している。 |

---

## 6. 運用メモ・残確認事項・Phase 2 引き継ぎ

### 6-1. Unity エディタ側での最終確認事項（未実行項目）
本作業では別作業中の Unity エディタとの競合を避けるため `unityMCP` 実行および `git commit` は行っていない。Unity エディタでの確認時に以下を実施すること。
1. **AssetDatabase Refresh**: 新規追加した 7 WAV（`hand_deal`, `term_pickup`, `term_fire`, `enemy_death`, `down_gauge_break`, `role_formed`, `role_fired`）の `.wav.meta` 自動生成と、変更した 6 つの C# ファイルの再コンパイルを確認する。
2. **EditMode テスト実行**: `Game2DSfxWiringTests`（新設の `Phase1MasterClips_All37ExistNonEmptyAndReferencedInCode` 含む全テスト）が PASS することを確認する。
3. **実機プレイ確認**: 戦闘 1 ターン通し（手札配布 `hand_deal` → ドラッグ `term_pickup` → 役成立 `role_formed` → 決定 `decide` → 役適用 `role_fired` → 端子発火 `term_fire` → 斬撃／盾／ブレイク `down_gauge_break` → 撃破 `enemy_death` → `victory`）で、音量倍率や `PlayDelayed` 間隔の微調整要否を確認する。

### 6-2. Phase 2 への引き継ぎ
- `Game2DSfxWiringTests.Phase2DecoupledClips_All35LiteralsPresent_AndDirectFixesApplied` に定義済みの **Phase 2 専用クリップ 36 音**（`parry_*`, `combo_*`, `just_guard`, `guard_counter`, `sup_arrow_*`, `boss_heavy_warn`, `escalation_up`, `chest_*`, `consumable_*`, `shield_gain`, `rinkai_*`, `stamp_seal`, `ticket_tear`, `challenge_*`, `event_die_*` 等）は既に `PlayOrFallback` 配線済みのため、Phase 2 制作完了後に同名 WAV を `Assets/Resources/Game2D/Sfx/` へ配置するだけで自動切替される。
- Phase 1 の制作パイプライン・比較バリエーション・試聴ボード・全盲検ログは `Tools/sfx_real/phase1_master/` 配下に保全されている。
  - 試聴ボード: `Tools/sfx_real/phase1_master/audition_board.html`
  - 品質保証詳細レポート: `Tools/sfx_real/phase1_master/qc_report.md`
  - 最終 37 音 SHA-256 マニフェスト: `Tools/sfx_real/phase1_master/qc_rounds/phase1_final_37_sha256.json`
  - 組込前バックアップ（30 音）: `Tools/sfx_real/phase1_master/pre_deploy_backup/20261216/`
