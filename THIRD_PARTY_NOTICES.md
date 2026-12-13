# 第三者の素材 (Third-party notices)

このリポジトリの大部分は全権利留保 ([LICENSE](LICENSE)) ですが、次のものはそれぞれの作者の条件に従います。

| 素材 | 場所 | 条件 | 本文 |
|---|---|---|---|
| pixelfx (エフェクト集) | `Tools/pixelfx/`、 `Assets/Resources/Game2DFx/` | MIT License (Copyright (c) 2026 Patch, Hugo Duprez) | [Tools/pixelfx/LICENSE](Tools/pixelfx/LICENSE)、 [Assets/Resources/Game2DFx/LICENSE-pixelfx.txt](Assets/Resources/Game2DFx/LICENSE-pixelfx.txt) |
| x8y12pxDenkiChip の追加字 | `Tools/fontext/glyphs.txt` (と、 そこから作る拡張フォント・`Assets/Resources/Fonts/x8y12pxDenkiChip_dot.bytes`) | SIL Open Font License 1.1。 x8y12pxDenkiChip (Copyright 2026 The x8y12pxDenkiChip Project Authors, https://github.com/hicchicc/x8y12pxDenkiChip) の字の部品から作った改変版。 予約フォント名はなく、 拡張フォントは "x8y12pxDenkiChip Ext" と名前を変えている | https://scripts.sil.org/OFL |
| Pixel Art Lighter の生成の手順 (移植) | `Tools/pixel_normals.py` | MIT License (Copyright (c) 2026 Red Hat Sprite)。 Pixel Art Lighter v3.5.22 の法線マップ・ライトマスクの生成 (generateTexture) を Python に移したもの | [Tools/LICENSE-pixel-art-lighter.txt](Tools/LICENSE-pixel-art-lighter.txt) |
| BudouX の日本語モデル (文節の切れ目) | `Assets/Scripts/UI/Game2D/JpBreakModel.cs` (と、 点数の式を移した `JpTextLayout.PhraseBoundary`) | Apache License 2.0 (Copyright Google LLC・https://github.com/google/budoux v0.7.0)。 `budoux/models/ja.json` を `Tools/jp_linebreak/gen_model.py` で C# の表に変換したもの | [Tools/jp_linebreak/LICENSE-budoux.txt](Tools/jp_linebreak/LICENSE-budoux.txt) |
| Kenney の UI・1-bit 素材 (1-Bit Pack・Input Prompts Pixel 1-Bit・Fantasy UI Borders) | `Tools/kenney/` (元の絵と焼く道具)、 `Assets/Resources/Fonts/kenney_glyphs.bytes`、 `Assets/Resources/Game2D/Icons/mono/`、 `Assets/Resources/Game2D/Icons/guard.png.bytes`、 `Assets/Resources/Game2D/Gui/screens/k5b_border_*.png.bytes` | CC0 1.0 (Kenney・www.kenney.nl)。 キーの絵と小さい印をドット字に、 天候と盾の絵を 1 色の絵に、 Fantasy UI Borders (`panel-border-009`) を GUI 枠に採用 | [Tools/kenney/LICENSE-kenney.txt](Tools/kenney/LICENSE-kenney.txt) |
| TextMesh Pro | `Assets/TextMesh Pro/` | Unity Companion License (Unity のプロジェクトで使う範囲) | https://unity.com/legal/licenses/unity-companion-license |
| Liberation Sans (TextMesh Pro 同梱) | `Assets/TextMesh Pro/Fonts/` | SIL Open Font License 1.1 | [Assets/TextMesh Pro/Fonts/LiberationSans - OFL.txt](Assets/TextMesh%20Pro/Fonts/LiberationSans%20-%20OFL.txt) |

## BGM 素材 (`Assets/Resources/Game2D/Bgm/`・全 26 曲)

以下の BGM 音源（`.ogg` は `.gitignore` 対象のためリポジトリ外配置）は、いずれも Creative Commons Attribution 4.0 International ([CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)) ライセンスの下で使用しています。
PeriTune (Sei Mutsuki) の採用曲はすべて `2026-02-28` 以前公開の CC BY 4.0 対象曲です。ループ再生用途の楽曲はシームレスループ用トリミングおよび OGG Vorbis 変換、`The North` は 10.2 秒ジングル向け短縮編集を行っています。

| スロット | 曲名 | 作者 | ライセンス | 出典 | 公開日 (PeriTune) |
|---|---|---|---|---|---|
| `bgm_nav` | Teller of the Tales | Kevin MacLeod (incompetech.com) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://incompetech.com/music/royalty-free/music.html | — |
| `bgm_nav_storm_early` | Drums of the Deep | Kevin MacLeod (incompetech.com) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://incompetech.com/music/royalty-free/music.html | — |
| `bgm_nav_storm_late` | Trouble with Tribals | Kevin MacLeod (incompetech.com) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://incompetech.com/music/royalty-free/music.html | — |
| `bgm_battle` | Crossing the Chasm | Kevin MacLeod (incompetech.com) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://incompetech.com/music/royalty-free/music.html | — |
| `bgm_elite` | Darkling | Kevin MacLeod (incompetech.com) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://incompetech.com/music/royalty-free/music.html | — |
| `bgm_pursuer` | Volatile Reaction | Kevin MacLeod (incompetech.com) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://incompetech.com/music/royalty-free/music.html | — |
| `bgm_boss` | Dramatic4 | PeriTune (Sei Mutsuki) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://peritune.com/blog/2019/07/08/dramatic4/ | 2019-07-08 |
| `bgm_boss_judge` | Burnt Spirit | Kevin MacLeod (incompetech.com) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://incompetech.com/music/royalty-free/music.html | — |
| `bgm_boss_chevalier` | EpicBattle2 | PeriTune (Sei Mutsuki) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://peritune.com/blog/2021/05/31/epicbattle2/ | 2021-05-31 |
| `bgm_boss_ash` | Scene_Tragic | PeriTune (Sei Mutsuki) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://peritune.com/blog/2021/05/09/scene_tragic/ | 2021-05-09 |
| `bgm_boss_ash_p2` | Dia_Scriost | PeriTune (Sei Mutsuki) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://peritune.com/blog/2023/06/09/dia_scriost/ | 2023-06-09 |
| `bgm_boss_vesca` | Killers | Kevin MacLeod (incompetech.com) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://incompetech.com/music/royalty-free/music.html | — |
| `bgm_boss_vesca_final` | Crisis | PeriTune (Sei Mutsuki) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://peritune.com/blog/2015/09/04/crisis/ | 2015-09-04 |
| `bgm_shop` | Suonatore di Liuto | Kevin MacLeod (incompetech.com) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://incompetech.com/music/royalty-free/music.html | — |
| `bgm_rest` | Midnight Tale | Kevin MacLeod (incompetech.com) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://incompetech.com/music/royalty-free/music.html | — |
| `bgm_event_dark` | This House | Kevin MacLeod (incompetech.com) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://incompetech.com/music/royalty-free/music.html | — |
| `bgm_event_quiet` | Anguish | Kevin MacLeod (incompetech.com) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://incompetech.com/music/royalty-free/music.html | — |
| `bgm_event_warm` | Angevin | Kevin MacLeod (incompetech.com) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://incompetech.com/music/royalty-free/music.html | — |
| `bgm_gate` | Night Vigil | Kevin MacLeod (incompetech.com) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://incompetech.com/music/royalty-free/music.html | — |
| `bgm_end_1_2` | Minstrel2 | PeriTune (Sei Mutsuki) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://peritune.com/blog/2019/05/24/minstrel2/ | 2019-05-24 |
| `bgm_end_3` | Shadowlands 7 - Codex | Kevin MacLeod (incompetech.com) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://incompetech.com/music/royalty-free/music.html | — |
| `bgm_end_good` | Relent | Kevin MacLeod (incompetech.com) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://incompetech.com/music/royalty-free/music.html | — |
| `bgm_end_true` | Dark_Moon | PeriTune (Sei Mutsuki) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://peritune.com/blog/2022/01/30/dark_moon/ | 2022-01-30 |
| `bgm_floor_clear` | The North (10.2s edited) | Kevin MacLeod (incompetech.com) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://incompetech.com/music/royalty-free/music.html | — |
| `bgm_gameover` | Greta Sting | Kevin MacLeod (incompetech.com) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://incompetech.com/music/royalty-free/music.html | — |
| `bgm_run_clear` | Frozen_Fjord | PeriTune (Sei Mutsuki) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | https://peritune.com/blog/2023/12/31/frozen_fjord/ | 2023-12-31 |
