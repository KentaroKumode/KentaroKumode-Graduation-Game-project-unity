# DICE BOUND — SFX Phase 2A 制作・検収・Unity 組込 最終報告書

- **作成日**: 2026-12-18
- **対象範囲**: Phase 2A（戦闘完全版：全 52 WAV — Group D1 / D2 / D3 / E1 / E2）
- **最終状態**: **人間検収 52 / 52 合格（リテイク 0・未判定 0）→ `Assets/Resources/Game2D/Sfx/` 配置、旧 `sup_*` 5 音の `ClipGains` 削除、および新規 22 音の C# 配線完了**
- **正本仕様**: `sfx_phase2_goal_spec.md`（Phase 1 v11 確定 6 原則・Tier 1〜5 基準・12 組絶対階層チェック・Stage 3 シーケンス 4 本）

---

## 1. エグゼクティブサマリー

| 項目 | 結果 |
|---|---|
| **人間最終検収（v10）** | **52 / 52 合格**（リテイク希望 0 / 未判定 0、`combo_lock` は `optC` を採用昇格） |
| **Unity 組込 WAV 数** | **52 WAV**（既存 D3 `sup_*` 5 音を `.wav.meta` GUID 維持で上書き + 新規 47 音を追加、拡張子競合 0 件） |
| **組込 SHA-256 照合** | **52 / 52 完全一致**（`Assets/Resources/Game2D/Sfx/` ⇔ `p2a_final_human_locked_52_sha256.json`） |
| **Phase 1 37 音保全** | **37 / 37 完全一致**（`Assets/Resources/Game2D/Sfx/`・`phase1_master/masters/` 両方、`phase1_sha256_verify.json` START〜END 計 533 回全 PASS） |
| **旧 WAV ロスレス退避** | 上書き対象 5 音を `Tools/sfx_real/phase2a_master/pre_deploy_backup/20261218/` + `backup_manifest.json` へ保存済 |
| **C# 配線・補正整理** | `[AUTO]` 30 音（既存参照で自動切替）+ `[WIRE]` 22 音（4 ランタイム `.cs` へ配線）、`Game2DSfx.ClipGains` から置換済 `sup_*` 5 音を削除 |
| **テスト追加・ビルド検証** | `Game2DSfxWiringTests.cs` / `Game2DBgmTests.cs` 更新、`dotnet build`（`Assembly-CSharp` / `Assembly-CSharp-Editor`）**エラー 0**（編集ファイル新規警告 0） |
| **客観 DSP ゲート** | **52 / 52 PASS（警告 0 件）**（44,100 Hz / Mono / 16-bit PCM / DC=0 / クリッピング 0） |
| **絶対階層チェック（12 組）** | **12 / 12 グループ（19 / 19 条件）PASS** |
| **Stage 3 連続シーケンス** | **4 / 4 出力済**（`seq_2a_1` は `combo_lock optC` 反映で再ビルド済、`seq_2a_2..4` は各最終確定版とバイト同一） |
| **ElevenLabs 消費クレジット** | Phase 2A（v1–v10）: **27,169 文字クレジット**（2,046 コール） / P1+2A 累計: **45,395**（3,876 コール・200,000 枠の **22.70%**・残 **154,605**） |

- **仕様書表記に関する注記**: `sfx_phase2_goal_spec.md` §0 には Phase 2A の内訳が `AUTO 33 / WIRE 19` と記載されているが、§4 の個別一覧（D1: 11 AUTO / D2: 14 AUTO + 3 WIRE / D3: 5 AUTO / E1: 9 WIRE / E2: 10 WIRE）および `Assets/Scripts/` 実コード照合では **`AUTO 30 / WIRE 22`** が実数である（本報告書では実数を使用）。

---

## 2. 制作方針・検証プロセス・検収推移（v1→v10）

### 2-1. 適用ルールと検証方針（4A への移行）
- **バイアス遮断とアンカー参照**: 制作・審査の全工程で旧仮音・旧生成資産（`Assets/Resources/Game2D/Sfx/` の未置換音、`Tools/sfx_real/gen_20261204*/`、`Tools/sfx_real/gui_ref/`、旧 `Tools/sfx_*.py`）を参照禁止とした。音響統一基準には Phase 1 確定マスター 37 音（読み取り専用）と `Assets/Resources/Game2D/Bgm/` のみを用いた。
- **法令・ライセンス遵守**: 既存ゲームや動画からの音声サンプリング・コピーは行わず、実音はすべて ElevenLabs Sound Effects API（`pcm_44100` ネイティブ優先）と `numpy` / `ffmpeg` による DSP 整形・レイヤー合成で構成した。
- **v9–v10 における検証方針（4A）**: 環境上の `read_file` は音声をロスレス実聴せず 1 fps の視覚プロキシフレームとして返す制約があるため、v9–v10 では AI 盲検オーディオ監査ループの代替として、**ElevenLabs `pcm_44100` 生素材＋最小限の整音（多段 LPF・合成サイン/FM・合成ホワイトノイズ・`np.tanh` 不使用、単段 HPF 54–68 Hz で `<40 Hz` ランブル除去）＋客観 DSP / FFT / 低域 120ms 減衰 / スペクトログラム PNG 確認**を主軸とし、最終採否を人間実聴で確定した。
- **Gemini API 疎通確認（`qc_rounds/gemini_v10_crosscheck.json`）**: v10 で `gemini-4-hydrogen`（`v1/interactions`、`audit_mp3/poison_tick.mp3`）を 1 回のみ試行したが **HTTP 503**（高負荷、`18.2s`）のため中断した。v9 で短尺非音声 SFX の誤認が確認済みの `gemini-3.5-flash-lite` は実行していない。
- **SHA-256 段階ロック**: 人間検収で合格確定した音は毎バージョン SHA-256 マニフェストへ凍結し、後続ラウンドのリテイクによる意図しない変更を防止した。

### 2-2. 仕様改訂（人間検収に基づく合意済変更）
- `just_guard` / `guard_counter`（v1）: 当初案の `just_guard` を `guard_counter` へ転用し、`just_guard` は澄んだファンタジー寄りの音へ再設計。
- `boss_heavy_vesca_stop`（v1）: ヴェスカ大技の天与移管に合わせ、形態変化前モーション（狂った時計の針＋重低音金管エフェクト）へ役割変更し、`VescaTransition` 開始時に接続。
- `revive_relic_break`（v9）: 砂が流れる余韻主体へ変更したため、客観ゲートを `exempt_onset=True`・`rms_min=-19.5 dB` へ改訂。
- `bleed_tick`（v9）: 泡／スイング感を排した滴下（ポタポタ）方向へ変更したため、客観ゲートを `rms_min=-23.0 dB` へ改訂。
- `combo_lock`（v9–v10）: 方針 `1A` に基づき Tier 4・`G12`（`hit_crit [P1] > combo_lock` 要件 `+1.5 / +1.0 dB`）へ改訂し、純 G-D 音程強制を解除。v10 では 4 方向候補＋実機間隔ミニプレビュー（`2.30s`、`open→add→mult→crit→lock(1.24x, vol=0.56)→+0.12s hit_crit`）を提示し、`optC`（演出系「圧縮リリース・開放ブラスト」型）を採用昇格。
  - 補足: `qc_v4_objective.py` の `check_combo_harmony`（純音ベル向け）は広帯域アタック（`optC`: `ton = 0.056`）の隣接 FFT ピークを `ROUGH_MINOR2_OR_DETUNE` として表示するが、和音ではなく広帯域解放ブラスト由来の出力（終了コード 0）。

### 2-3. 人間検収の推移（v1→v10）

| 版 | 合格 | リテイク | 未判定 | 凍結累計 | 主な対応内容 |
|---|---:|---:|---:|---:|---|
| **v1** | 16 / 52 | 36 | 0 | 15 | 初回ゼロベース 52 音提示。援護重火器 4 音・敵通常スイング 3 音・一部ボス大技など 15 音を初回ロック（`vesca_stage_shatter` は後半ガラス音量調整のコメント付きで保留）。 |
| **v2** | 39 / 52 | 13 | 0 | 34 | `just_guard` / `guard_counter` 役割入替・`boss_heavy_vesca_stop` 方針変更・`sup_arrow_*` 刷新・`vesca_stage_shatter` 調整等で +19 音凍結（コメント付き 5 音は v3 で調整）。 |
| **v3** | 41 / 52 | 11 | 0 | 41 | 減衰過多だった `rinkai_*`・`boss_king_attack`・`boss_judge_flame` 等と `poison_tick`・`boss_chev_thrust` を修正し +7 音凍結。コンボ 3 音はリファレンス動画提示待ちとして一時保留。 |
| **v4** | 45 / 52 | 7 | 0 | 45 | `parry_success`・`revive_recover`・`shield_gain`・`stall_terminal` の 4 音を凍結。 |
| **v5** | 45 / 52 | 3 | 4 | 45 | 非コンボ残り（`parry_cue`・`revive_relic_break`・`bleed_tick`・`boss_heavy_judge`）を調整。コンボ 3 音は動画リファレンスに基づき v6 へ送出。 |
| **v6** | 46 / 52 | 3 | 3 | 46 | 動画リファレンス反映の `combo_step_crit` を凍結。`combo_lock` はリファレンスを離れ〆音として再探索。 |
| **v7** | 50 / 52 | 2 | 0 | 48 | 複数案提示から `combo_step_add`（`optA`）・`boss_heavy_judge`（`optB`）を凍結。`parry_cue` / `revive_relic_break` は音質・厚み改善のコメント付きで v8 へ。 |
| **v8** | 49 / 52 | 3 | 0 | 49 | `parry_cue`（`optC`：澄みガラス収束型）を凍結。`revive_relic_break` は砂流主体、`bleed_tick` は滴下方向、`combo_lock` は非シンセ路線へ転換。 |
| **v9** | 51 / 52 | 1 | 0 | 51 | 検証方針 4A へ移行。`revive_relic_break`（`optA`）・`bleed_tick`（`optA`）を凍結。残り 1 音 `combo_lock` のみ。 |
| **v10** | **52 / 52** | **0** | **0** | **52** | `combo_lock` の 4 候補＋実機間隔プレビュー（+310 cr / +34 コール）から **`optC`** を採用昇格し `seq_2a_1` を再ビルド。**全 52 音確定。** |

---

## 3. Unity 組み込み・C# 配線・回帰テスト

### 3-1. WAV 配置およびバックアップ
- **配置先**: `Assets/Resources/Game2D/Sfx/<clip_id>.wav`（全 52 ファイル、44.1 kHz / Mono / 16-bit PCM）
- **新規追加（47 音）**: D1 11 音 + D2 17 音 + E1 9 音 + E2 10 音（非 WAV 拡張子との競合 0 件）。
- **既存上書き（5 音・D3 `sup_*`）**: 既存 `.wav.meta`（Unity GUID）を変更せず `.wav` 本体のみ差し替え（全 5 件の `.meta` 一致を確認済）。旧ファイルは `Tools/sfx_real/phase2a_master/pre_deploy_backup/20261218/` へ退避済み。
- **`.gitignore` に関する注記**: リポジトリの `.gitignore` は `*.wav`（L17）・`*.meta`（L71）・`*.mp3`（L16）・`*.html`（L142）を除外対象としているため、Phase 1（`a583020f`）と同様に Git コミット対象は C# コード・テスト・本報告書のみとし、WAV 本体および `Tools/sfx_real/phase2a_master/` 配下はローカル保全・未追跡のまま維持している。
- **ロールバック**: 上書き 5 音は `pre_deploy_backup/20261218/*.wav` の書き戻し、新規 47 音はファイル削除および下記 C# 変更の revert で組込前状態へ戻せる。

| Clip ID | 旧サイズ (B) | 新サイズ (B) | 旧 SHA-256 (先頭12桁) | 新 SHA-256 (先頭12桁) | `.meta` 維持 | 旧 `ClipGains` |
|---|---:|---:|---|---|:---:|---:|
| `sup_reload_click` | 2,756 | 23,858 | `f75cf009544c` | `09f6988c5bf6` | OK | `1.55f` → 削除 (`1.0f`) |
| `sup_cannon_launch` | 17,278 | 38,852 | `9b37dfa43cfc` | `36d3ecf70723` | OK | `1.65f` → 削除 (`1.0f`) |
| `sup_cannon_boom` | 40,230 | 81,188 | `d230af643f6d` | `79b5258c5067` | OK | `1.75f` → 削除 (`1.0f`) |
| `sup_ap_hit` | 23,204 | 42,380 | `bd11118d9c01` | `b20e5c70abcc` | OK | `1.85f` → 削除 (`1.0f`) |
| `sup_fire_pillar` | 31,462 | 63,548 | `5c74fe02091c` | `62ef6fc2a7c7` | OK | `2.00f` → 削除 (`1.0f`) |

### 3-2. `Game2DSfx.ClipGains` 整理
- `Assets/Scripts/UI/Game2D/Game2DSfx.cs` の `ClipGains` から、Phase 2A マスターへ置換した D3 `sup_*` 5 音（上表）を削除し、既定 `1.0f` へ統一した。
- Phase 1 の二重減衰補正 `ui_hover`（`1.35f`）、Phase 2B 置換待ちの探索系（`enemy_appear`, `floor_up`, `recon`, `step`, `lost`, `caught`, `familiar`, `lure_hit`, `node_hover`）、およびその他の暫定トリム（`flare_launch`, `coin_*`, `pot_*`, `gui_*`, `count_tick`, `ui_cancel`, `wx_*`）は維持している。
- `Game2DSfx.ComposedPrefixes` は変更不要（Phase 2A 全 52 音が `Assets/Scripts/` 内に明示文字列リテラルとして存在）。

### 3-3. `[WIRE]` 22 音の Unity C# 配線一覧
`[AUTO]` 30 音（D1 11 + D2 14 + D3 5）は組込前から `Assets/Scripts/` 内で参照済みのため、WAV 配置のみで自動反映される。未配線だった `[WIRE]` 22 音（D2 3 + E1 9 + E2 10）は既存 4 ファイルのみを変更し（新規 `.cs` 追加なし）、BOT 駆動・バッチ実行を抑止（`!Application.isBatchMode && !GameHooks.BotDriving`）した上で接続した。

| Group | Clip ID | Issue | 変更ファイル | 発火タイミング・実装概要 |
|---|---|---|---|---|
| D2 | `poison_tick` | #196 | Game2DBattleFx.cs | `DotTick(bleed: false)` の旧 `ui_tab` を `PlayOrFallback("poison_tick", "ui_tab", ...)` へ置換。 |
| D2 | `bleed_tick` | #196 | Game2DBattleFx.cs | `DotTick(bleed: true)` の旧 `hit_enemy` を `PlayOrFallback("bleed_tick", "hit_enemy", ...)` へ置換。 |
| D2 | `stall_terminal` | #197 | Game2DBattleSim.cs | `SyncDecision` のターン開始時に `cm.TerminalDeck != null && cm.TerminalDeck.state.StoppedCount > 0` なら `PlayDelayed("stall_terminal", 0.28f, 0.9f)` を再生（`heavyIn == 0` / `guardIn == 0` は `if (!down)` 内に維持）。 |
| E1 | `enemy_swing_blade` | #183 | Game2DSfx.cs<br>Game2DBattleFx.cs | `SetEnemyArt` で `_currentEnemyId` を保持し、`EnemyAttack` で純関数 `ResolveEnemySwingSfx` を経由して `PlayDelayedOrFallback(..., "slash_swing", EWind * 0.7f, 0.95f, 1.0f, 0.8f, 0.7f)` を再生（剣・汎用既定、`_elite` 接尾辞正規化対応）。 |
| E1 | `enemy_swing_beast` | #183 | Game2DSfx.cs<br>Game2DBattleFx.cs | `ResolveEnemySwingSfx` 経由（獣・大型系統: `wolf`, `tut_wolf_snow`, `minotaur`, `orc`, `golem`, `slime`, `chimera`, `carapace_crawler`, `stone_eater`, `greatshield_sentry`）。 |
| E1 | `enemy_swing_arcane` | #183 | Game2DSfx.cs<br>Game2DBattleFx.cs | `ResolveEnemySwingSfx` 経由（霊・術・飛翔系統: `wraith`, `demon`, `elder_vampire`, `13th_death`, `harpy`）。 |
| E1 | `boss_mid_attack` | #183 | Game2DSfx.cs<br>Game2DBattleFx.cs | `ResolveEnemySwingSfx` 経由（中ボス群: `BossIds.Layer1Goblin`, `Layer3Goblin`, `Layer3Marsh`, `Layer3Mirror`, `Layer5Judgment`, `TutorialBoss`, `FarmBoss`）。 |
| E1 | `boss_king_attack` | #183 | Game2DSfx.cs<br>Game2DBattleFx.cs | `ResolveEnemySwingSfx` 経由（`move-king-attack` または `BossIds.Layer6Ash`、`move-king-attack` 時は遅延 `EWind`）。 |
| E1 | `boss_chev_thrust` | #183 | Game2DSfx.cs<br>Game2DBattleFx.cs | `ResolveEnemySwingSfx` 経由（`move-chev-thrust` または `BossIds.Layer5Hidden`）。 |
| E1 | `boss_judge_flame` | #183 | Game2DSfx.cs<br>Game2DBattleFx.cs | `PlayMove` で `ResolveBossMoveSfx("move-judge-flame")` により再生。`JudgeFlame` で重なる `hit_enemy` 遅延音量は `0.7f` へ低減。 |
| E1 | `boss_vesca_strike` | #183 | Game2DSfx.cs<br>Game2DBattleFx.cs | `ResolveEnemySwingSfx`（`BossIds.IsVesca`）および `PlayMove` の `ResolveBossMoveSfx("move-relic-strike")` 経由で再生。 |
| E1 | `boss_vesca_hex` | #183 | Game2DSfx.cs<br>Game2DBattleFx.cs | `PlayMove` の `ResolveBossMoveSfx("move-relic-hex")` 経由で再生。 |
| E2 | `enemy_heavy_generic` | #184 | BossFx.cs<br>Game2DBattleFx.cs<br>Game2DBattleSim.cs | `StartEnemyAttack` から後方互換引数 `isHeavy: heavyIn == 0 && !down` を渡し、`UpdateEnemyAttack` の被弾時に `_enemyHeavyTurn` なら再生（`BossFx.ResolveHeavySfx(Kind.None, 0)` も同一クリップを返し、大技シート欠落フォールバックも `isHeavy: true` で委譲）。 |
| E2 | `boss_heavy_king` | #184 | BossFx.cs<br>Game2DBattleFx.cs | `BossHeavy` の `_boss.OnHit` で `BossFx.ResolveHeavySfx(Kind.King, tenyo)` を再生（被弾時 `1.0f` / フォールバック `hit_enemy`、完全防御時 `0.7f` / フォールバック `null`）。 |
| E2 | `boss_heavy_judge` | #184 | BossFx.cs<br>Game2DBattleFx.cs | `BossHeavy` の `_boss.OnHit` で `BossFx.ResolveHeavySfx(Kind.Judge, tenyo)` を再生（同上）。 |
| E2 | `boss_heavy_chev` | #184 | BossFx.cs<br>Game2DBattleFx.cs | `BossHeavy` の `_boss.OnHit` で `BossFx.ResolveHeavySfx(Kind.Chevalier, tenyo)` を再生（同上）。 |
| E2 | `boss_heavy_vesca_stop` | #184 | BossFx.cs<br>Game2DBattleFx.cs | `VescaTransition` で `_boss.Active` 時に `0.9f` で形態移行前モーションとして再生（`ResolveHeavySfx(Vesca/VescaFinal, 0)` にも対応）。 |
| E2 | `boss_heavy_tenyo_sword` | #184 | BossFx.cs<br>Game2DBattleFx.cs | `BossHeavy` の `_boss.OnHit` で `TenyoHeavy.Gift.Sword` に対して再生（被弾時 `1.0f`、完全防御時 `0.7f`）。 |
| E2 | `boss_heavy_tenyo_shield` | #184 | BossFx.cs<br>Game2DBattleFx.cs | `BossHeavy` の `_boss.OnHit` で `TenyoHeavy.Gift.Shield` に対して再生（非ダメージ天与のため `_bossTaken <= 0` でも `1.0f`）。 |
| E2 | `boss_heavy_tenyo_ring` | #184 | BossFx.cs<br>Game2DBattleFx.cs | `BossHeavy` の `_boss.OnHit` で `TenyoHeavy.Gift.Ring` に対して再生（非ダメージ天与のため `_bossTaken <= 0` でも `1.0f`）。 |
| E2 | `vesca_stage_shatter` | #192 | BossFx.cs<br>Game2DBattleFx.cs | `BossFx` に `OnTransitionClimax` コールバックを追加し、`VescaTransition(final: false)` のクライマックスで `ResolveTransitionSfx(false)` により 1 回再生。 |
| E2 | `vesca_stage_signal_off` | #192 | BossFx.cs<br>Game2DBattleFx.cs | `VescaTransition(final: true)` のクライマックスで `ResolveTransitionSfx(true)` により 1 回再生。`ReleaseSheets` / `BossHeavy` / `VescaTransition` / `ResetEnemy` でコールバックを必ずクリア。 |

### 3-4. 回帰テスト更新およびビルド検証
- `Assets/Editor/Tests/Game2DBgmTests.cs`: `AudioBalanceArchitecture` の検証を更新し、置換済 `sup_*` 5 音の `ClipGainOf == 1f` をアサート。未置換レガシー高補正（`> 1.5f`）の代表アサート先を `enemy_appear` へ変更。
- `Assets/Editor/Tests/Game2DSfxWiringTests.cs`: 以下 2 テストを追加。
  1. `Phase2AMasterClips_All52ExistNonEmptyAndReferencedInCode()`: 全 52 WAV の実在・非空サイズ（`> 1000 B`）・`Assets/Scripts/` 内リテラル参照・`ClipGainOf == 1f` を検証。
  2. `Phase2AResolvers_MapAllEnemyBossAndTransitionClipsDeterministically()`: `ResolveEnemySwingSfx` / `ResolveBossMoveSfx` / `BossFx.ResolveHeavySfx` / `BossFx.ResolveTransitionSfx` のマッピングを検証。
- **ビルド・静的検証結果**:
  - `dotnet build Assembly-CSharp.csproj`: **終了コード 0**（エラー 0、編集ファイル新規警告 0）。
  - `dotnet build Assembly-CSharp-Editor.csproj`: **終了コード 0**（エラー 0、編集ファイル新規警告 0）。
  - Python 静的照合: Phase 2A 52 音の欠落リテラル 0 / 欠落 WAV 0 / `ClipGains` 残存重複 0、Phase 1 37 音の欠落リテラル 0 / 欠落 WAV 0。

---

## 4. 全 52 マスター WAV 最終カタログ

| # | Clip ID | Issue | Group | Tier | 接続 / 組込 | 確定版 | 尺 (s) | Peak (dB) | Act RMS (dB) | SHA-256 (先頭12桁) |
|---:|---|---|---|---:|---|---|---:|---:|---:|---|
| 1 | `parry_cue` | #356 | D1 | T3 | AUTO / 新規 | v8 (optC採用) | 0.880 | -5.75 | -15.64 | `d91cdcc55a09` |
| 2 | `parry_success` | #356 | D1 | T5 | AUTO / 新規 | v4 | 1.600 | -2.03 | -10.18 | `14d0f96e5fed` |
| 3 | `last_stand_shatter` | #357 | D1 | T5 | AUTO / 新規 | v2 | 1.120 | -2.41 | -10.81 | `31f60ca1d514` |
| 4 | `revive_relic_break` | #357 | D1 | T4 | AUTO / 新規 | v9 (optA採用) | 1.450 | -3.60 | -17.60 | `43ac0c7064b3` |
| 5 | `revive_recover` | #357 | D1 | T4 | AUTO / 新規 | v4 | 2.100 | -4.28 | -12.90 | `aa8a2978e2bb` |
| 6 | `last_stand_recover` | #357 | D1 | T5 | AUTO / 新規 | v2 | 2.120 | -1.98 | -10.55 | `4937a3c9cff9` |
| 7 | `just_guard` | #359 | D1 | T5 | AUTO / 新規 | v3 | 1.360 | -2.01 | -10.65 | `d116a842d5b7` |
| 8 | `guard_counter` | #359 | D1 | T4 | AUTO / 新規 | v2 | 0.600 | -4.17 | -12.80 | `2e8f9d096311` |
| 9 | `enemy_guard_warn` | #359 | D1 | T3 | AUTO / 新規 | v2 | 0.490 | -5.92 | -15.80 | `f8122dc30b3d` |
| 10 | `rinkai_burst` | #361 | D1 | T4 | AUTO / 新規 | v3 | 1.480 | -3.67 | -12.60 | `4e94ba12a5ae` |
| 11 | `rinkai_super_burst` | #361 | D1 | T5 | AUTO / 新規 | v3 | 2.380 | -2.01 | -10.10 | `71a72c0520d9` |
| 12 | `combo_open` | #358 | D2 | T2 | AUTO / 新規 | v1 | 0.200 | -8.51 | -19.00 | `3e40e822530e` |
| 13 | `combo_close` | #358 | D2 | T2 | AUTO / 新規 | v1 | 0.160 | -8.69 | -19.20 | `498982db0bcb` |
| 14 | `combo_step_add` | #358 | D2 | T2 | AUTO / 新規 | v7 (optA採用) | 0.168 | -8.47 | -18.88 | `991a64fc094a` |
| 15 | `combo_step_mult` | #358 | D2 | T2 | AUTO / 新規 | v2 | 0.155 | -8.43 | -18.80 | `f27d4d55e8bf` |
| 16 | `combo_step_crit` | #358 | D2 | T3 | AUTO / 新規 | v6 | 0.268 | -7.22 | -17.34 | `91078e4eb3aa` |
| 17 | `combo_lock` | #358 | D2 | T4 | AUTO / 新規 | v10 (optC昇格) | 0.580 | -3.30 | -13.72 | `6f84ad7518c6` |
| 18 | `sup_arrow_launch` | #360 | D2 | T2 | AUTO / 新規 | v2 | 0.198 | -8.81 | -18.80 | `d1e6f7805e0d` |
| 19 | `sup_arrow_hit` | #360 | D2 | T3 | AUTO / 新規 | v2 | 0.242 | -5.99 | -15.80 | `889a0c42c633` |
| 20 | `sup_arrow_miss` | #360 | D2 | T2 | AUTO / 新規 | v2 | 0.200 | -8.97 | -19.40 | `240618112520` |
| 21 | `boss_heavy_warn` | #362 | D2 | T3 | AUTO / 新規 | v2 | 1.220 | -6.85 | -15.40 | `446cad4ab3f4` |
| 22 | `escalation_up` | #362 | D2 | T3 | AUTO / 新規 | v2 | 1.080 | -6.38 | -15.60 | `fad17f5c3961` |
| 23 | `battle_relic_trig` | #362 | D2 | T2 | AUTO / 新規 | v2 | 0.260 | -8.35 | -18.80 | `a6c9292b235b` |
| 24 | `battle_state_shift` | #362 | D2 | T2 | AUTO / 新規 | v1 | 0.150 | -8.74 | -19.27 | `fd627c0563db` |
| 25 | `shield_gain` | #198 | D2 | T3 | AUTO / 新規 | v4 | 0.420 | -6.49 | -15.35 | `565c4c134ec8` |
| 26 | `poison_tick` | #196 | D2 | T3 | WIRE / 新規 | v3 | 0.930 | -5.95 | -15.80 | `05a702d12435` |
| 27 | `bleed_tick` | #196 | D2 | T3 | WIRE / 新規 | v9 (optA採用) | 0.880 | -5.20 | -22.63 | `e033e0e53a7c` |
| 28 | `stall_terminal` | #197 | D2 | T3 | WIRE / 新規 | v4 | 1.340 | -5.83 | -16.00 | `36da908c10d5` |
| 29 | `sup_reload_click` | 刷新 | D3 | T2 | AUTO / 上書き | v2 | 0.270 | -8.67 | -18.80 | `09f6988c5bf6` |
| 30 | `sup_cannon_launch` | 刷新 | D3 | T4 | AUTO / 上書き | v1 | 0.440 | -3.38 | -12.78 | `36d3ecf70723` |
| 31 | `sup_cannon_boom` | 刷新 | D3 | T5 | AUTO / 上書き | v1 | 0.920 | -1.97 | -10.30 | `79b5258c5067` |
| 32 | `sup_ap_hit` | 刷新 | D3 | T4 | AUTO / 上書き | v1 | 0.480 | -3.36 | -12.60 | `b20e5c70abcc` |
| 33 | `sup_fire_pillar` | 刷新 | D3 | T4 | AUTO / 上書き | v1 | 0.720 | -3.38 | -12.50 | `62ef6fc2a7c7` |
| 34 | `enemy_swing_blade` | #183 | E1 | T3 | WIRE / 新規 | v1 | 0.280 | -5.90 | -16.00 | `18b108478609` |
| 35 | `enemy_swing_beast` | #183 | E1 | T3 | WIRE / 新規 | v1 | 0.360 | -7.39 | -15.80 | `a3af9783b7ee` |
| 36 | `enemy_swing_arcane` | #183 | E1 | T3 | WIRE / 新規 | v1 | 0.420 | -6.07 | -16.00 | `e9007b2b02d5` |
| 37 | `boss_mid_attack` | #183 | E1 | T4 | WIRE / 新規 | v1 | 0.400 | -3.51 | -13.00 | `74e3e8c9fcfd` |
| 38 | `boss_king_attack` | #183 | E1 | T4 | WIRE / 新規 | v3 | 1.520 | -3.83 | -12.80 | `d91f0e6deee9` |
| 39 | `boss_judge_flame` | #183 | E1 | T4 | WIRE / 新規 | v3 | 1.940 | -3.93 | -12.80 | `6a277e5d46e9` |
| 40 | `boss_chev_thrust` | #183 | E1 | T4 | WIRE / 新規 | v3 | 0.560 | -3.58 | -13.00 | `caf3b7800f8c` |
| 41 | `boss_vesca_strike` | #183 | E1 | T4 | WIRE / 新規 | v1 | 0.620 | -3.30 | -12.80 | `6569e9ad39ed` |
| 42 | `boss_vesca_hex` | #183 | E1 | T3 | WIRE / 新規 | v2 | 1.220 | -5.62 | -15.55 | `34a9713250a3` |
| 43 | `enemy_heavy_generic` | #184 | E2 | T5 | WIRE / 新規 | v1 | 0.920 | -2.13 | -10.60 | `5f87b85ea81a` |
| 44 | `boss_heavy_king` | #184 | E2 | T5 | WIRE / 新規 | v2 | 2.540 | -2.25 | -10.20 | `3d8609290769` |
| 45 | `boss_heavy_judge` | #184 | E2 | T5 | WIRE / 新規 | v7 (optB採用) | 3.380 | -1.52 | -12.95 | `a6701c428ec8` |
| 46 | `boss_heavy_chev` | #184 | E2 | T5 | WIRE / 新規 | v1 | 1.320 | -1.93 | -10.22 | `4c6d65dabfc7` |
| 47 | `boss_heavy_vesca_stop` | #184 | E2 | T5 | WIRE / 新規 | v2 | 2.540 | -2.31 | -10.50 | `172ed08cb02d` |
| 48 | `boss_heavy_tenyo_sword` | #184 | E2 | T5 | WIRE / 新規 | v2 | 2.560 | -2.07 | -10.22 | `866222d468d5` |
| 49 | `boss_heavy_tenyo_shield` | #184 | E2 | T5 | WIRE / 新規 | v2 | 2.500 | -2.00 | -10.40 | `220fa5cb4d2e` |
| 50 | `boss_heavy_tenyo_ring` | #184 | E2 | T5 | WIRE / 新規 | v2 | 2.540 | -2.31 | -10.50 | `9576920e796c` |
| 51 | `vesca_stage_shatter` | #192 | E2 | T5 | WIRE / 新規 | v2 | 2.080 | -2.14 | -12.24 | `88391712a144` |
| 52 | `vesca_stage_signal_off` | #192 | E2 | T5 | WIRE / 新規 | v1 | 2.020 | -2.23 | -10.50 | `177441551bd2` |

---

## 5. 絶対階層チェック（12 / 12 組 PASS） & Stage 3 連続シーケンス

### 5-1. 階層ペア検証（19 / 19 条件 PASS）

| Group | 比較条件 | Active RMS 差 (要件) | Peak 差 (要件) | 判定 |
|---:|---|---:|---:|:---:|
| G01 | `just_guard > block [P1]` | +2.75 dB (`>=+1.0`) | +1.38 dB (`>=+0.8`) | PASS |
| G02 | `parry_success > parry_cue` | +5.46 dB (`>=+1.0`) | +3.72 dB (`>=+0.8`) | PASS |
| G03 | `parry_success >= hit_crit [P1] - 1.0dB` | -0.03 dB (`>=-1.0`) | -0.23 dB (`>=-0.8`) | PASS |
| G04 | `last_stand_shatter > revive_relic_break` | +6.79 dB (`>=+1.0`) | +1.19 dB (`>=+0.8`) | PASS |
| G05 | `last_stand_recover > revive_recover` | +2.35 dB (`>=+1.0`) | +2.30 dB (`>=+0.8`) | PASS |
| G06 | `rinkai_super_burst > rinkai_burst` | +2.50 dB (`>=+1.0`) | +1.66 dB (`>=+0.8`) | PASS |
| G07 | `combo_lock > combo_step_crit` | +3.62 dB (`>=+0.6`) | +3.92 dB (`>=+0.4`) | PASS |
| G07 | `combo_step_crit > combo_step_mult` | +1.46 dB (`>=+1.0`) | +1.21 dB (`>=+0.8`) | PASS |
| G07 | `combo_step_mult >= combo_step_add` | +0.08 dB (`>=+0.0`) | +0.04 dB (`>=-0.3`) | PASS |
| G08 | `sup_cannon_boom > sup_cannon_launch` | +2.48 dB (`>=+1.0`) | +1.41 dB (`>=+0.8`) | PASS |
| G08 | `sup_cannon_launch > sup_arrow_hit` | +3.02 dB (`>=+1.0`) | +2.61 dB (`>=+0.8`) | PASS |
| G08 | `sup_arrow_hit > sup_arrow_launch` | +3.00 dB (`>=+1.0`) | +2.82 dB (`>=+0.8`) | PASS |
| G09 | `boss_mid_attack > enemy_swing_blade` | +3.00 dB (`>=+1.0`) | +2.39 dB (`>=+0.8`) | PASS |
| G09 | `boss_mid_attack > enemy_swing_beast` | +2.80 dB (`>=+1.0`) | +3.88 dB (`>=+0.8`) | PASS |
| G10 | `boss_heavy_king > boss_king_attack` | +2.60 dB (`>=+1.0`) | +1.58 dB (`>=+0.8`) | PASS |
| G10 | `boss_heavy_chev > boss_chev_thrust` | +2.78 dB (`>=+1.0`) | +1.65 dB (`>=+0.8`) | PASS |
| G11 | `enemy_heavy_generic > hit_enemy [P1]` | +1.60 dB (`>=+1.0`) | +1.28 dB (`>=+0.8`) | PASS |
| G12 | `hit_slash [P1] > sup_arrow_hit` | +2.60 dB (`>=+1.0`) | +2.53 dB (`>=+0.8`) | PASS |
| G12 | `hit_crit [P1] > combo_lock` | +3.57 dB (`>=+1.5`) | +1.50 dB (`>=+1.0`) | PASS |

### 5-2. Stage 3 擬似プレイ連続シーケンス（4 本）

| ファイル | 内容 | イベント数 | 尺 (s) | Peak (dBFS) | Act RMS (dB) | SHA-256 (先頭12桁) | 備考 |
|---|---|---:|---:|---:|---:|---|---|
| `sequences/seq_2a_1_combo_support_rinkai.wav` | コンボ加算・援護・臨界 | 25 | 12.81 | -1.09 | -12.01 | `bbeb993ea2e2` | v10 `optC` 反映で再ビルド済 |
| `sequences/seq_2a_2_guard_parry_revive.wav` | 防御・ジャスト防御・致死パリィ・蘇生・ラストスタンド | 16 | 19.32 | -0.35 | -12.92 | `88aa67010777` | v9 最終確定版とバイト同一 |
| `sequences/seq_2a_3_enemy_boss_swings.wav` | 雑魚 3 系統〜各ボス固有攻撃・警告比較 | 11 | 12.12 | -3.30 | -13.97 | `24167d698c27` | v4 確定版とバイト同一 |
| `sequences/seq_2a_4_boss_heavies_vesca.wav` | 全ボス大技着弾・ヴェスカ形態移行 | 11 | 26.07 | -1.52 | -10.85 | `58892cb78b69` | v8 確定版とバイト同一 |

---

## 6. 運用メモ・残確認事項・Phase 2B 引き継ぎ

### 6-1. Unity エディタ側での最終確認事項（未実行項目）
並行セッションの Unity 作業との競合を避けるため、本作業では `unityMCP` を使用せず、Unity EditMode Test Runner の実行および `.wav.meta` 生成は行っていない。Unity エディタでの確認時に以下を実施すること。
1. **AssetDatabase Refresh**: 新規追加した 47 WAV の `.wav.meta` 自動生成と、変更した 6 つの C# ファイルの再コンパイル（エラー 0）を確認する。
2. **EditMode テスト実行**: Unity Test Runner で `Game2DSfxWiringTests`（新設の Phase 2A 2 テスト含む）および `Game2DBgmTests` が PASS することを確認する。
3. **実機プレイ確認**:
   - コンボドック（`combo_open` → `add/mult/crit` 連打 → `combo_lock` → `hit_crit`）・援護射撃（矢・重火器 5 音）・臨界バースト。
   - ガード・ジャスト防御・カウンター・致死パリィ（`parry_cue` / `parry_success`）・蘇生・ラストスタンド・毒／出血 DoT・端子停止（`stall_terminal`）。
   - 雑魚 3 系統および各ボス通常攻撃・固有技・大技（天与 3 種含む）・ヴェスカ形態移行（`boss_heavy_vesca_stop` → `vesca_stage_shatter` / `vesca_stage_signal_off`）。
4. **任意・非ブロッカー調整候補**: `BattleComboDock.cs` の `combo_lock` 呼び出しは `_lockHold = 0.08–0.15s`（L490–507）、`vol = 0.56f` / `pitch = _isCrit ? 1.24f : 1.12f`（L772）のまま未編集で維持している。実機で `combo_lock` をより目立たせたい場合のみ別作業で調整する。

### 6-2. ローカル保全ファイル（Git 追跡外）
Phase 2A の制作パイプライン・比較候補・検証ログ・試聴ボードは `Tools/sfx_real/phase2a_master/` 配下に保全されている。
- 試聴ボード: `Tools/sfx_real/phase2a_master/audition_board.html`
- 品質保証詳細レポート: `Tools/sfx_real/phase2a_master/qc_report.md`
- 最終 52 音人間ロック SHA-256: `Tools/sfx_real/phase2a_master/qc_rounds/p2a_final_human_locked_52_sha256.json`
- 最終成果物 SHA-256（マスター 52 + シーケンス 4 + v10 候補 4 + プレビュー 4）: `Tools/sfx_real/phase2a_master/qc_rounds/phase2a_final_sha256.json`
- Phase 1 37 音無変更照合ログ: `Tools/sfx_real/phase2a_master/qc_rounds/phase1_sha256_verify.json`
- 組込前バックアップ（`sup_*` 5 音）: `Tools/sfx_real/phase2a_master/pre_deploy_backup/20261218/`

### 6-3. Phase 2B への引き継ぎ
- **対象**: Phase 2B（世界・報酬・休憩／店儀式・探索・嵐：全 40 WAV — `AUTO 22 / WIRE 18`、シームレスループ環境音 `storm_amb_*` 5 本含む）。仕様正本は `sfx_phase2_goal_spec.md` §4〜§8-2。
- **読み取り専用アンカー**: Phase 1（`Tools/sfx_real/phase1_master/qc_rounds/phase1_final_37_sha256.json`・37 音）に加え、Phase 2A（`Tools/sfx_real/phase2a_master/qc_rounds/p2a_final_human_locked_52_sha256.json`・52 音）も開始時・完了時に SHA-256 照合してバイト無変更を保証すること。
- **残クレジット目安**: ElevenLabs 200,000 枠のうち Phase 1+2A 累計 45,395 文字クレジット消費済、残り **154,605 文字クレジット**。
- **検証ワークフロー**: `read_file` の音声制約（1 fps 視覚プロキシ）を前提に、Phase 2A v9–v10 と同じく 4A 方針（`pcm_44100` 生素材＋最小限 DSP＋客観 DSP / FFT / スペクトログラム PNG＋Tier 0 の 2 周連結ループ境界波形・RMS 検証＋必要に応じ `gemini-4-hydrogen` 1 回疎通確認）を適用し、最終採否は人間実聴で行う。
- **Phase 2B 組込時の `ClipGains` 整理対象**: G1 置換対象 11 音のうち `Game2DSfx.ClipGains` に登録されている 9 音（`enemy_appear`, `floor_up`, `recon`, `step`, `lost`, `caught`, `familiar`, `lure_hit`, `node_hover`）を置換後に削除する（`flare_launch` 等は `Assets/Scripts/` 上の用途残存を確認の上で別途整理）。
