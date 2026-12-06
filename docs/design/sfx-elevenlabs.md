# ElevenLabs で効果音を作る流れ

ElevenLabs の効果音生成（Sound Effects API）で、実物の音の候補を作り、加工してゲームに入れるまでの手順。
2026-10-25 に、コイン・GUI の出し入れ・天候の音をこの流れで作った。

8bit の合成音（`sfx_gba.py` / `sfx_chip.py`）と、合成した実物風の音（`sfx_analog.py`）は別の流れ。
液晶の中は 8bit、外は実物の音という分け方は [GAME.md](../GAME.md) の効果音の項にある。

## 用意

- **キー**: 環境変数 `ELEVENLABS_API_KEY`。チャット・ファイル・コミットには書かない。
- **Python**: earshot の仮想環境の python（numpy・soundfile・scipy が入っている）。
  例: `C:/Users/kumod/tools/earshot/.venv/Scripts/python.exe`
- **ffmpeg**: PATH に通す（mp3 → wav の変換に使う）。
- **費用**: 長さを指定すると 1 秒あたり 20 クレジット。候補 4 本 × 0.5 秒 = 40 クレジット。

## 流れ

```
1. 生成      sfx_eleven.py        → Tools/sfx_real/<名前>/<名前>_A.wav, _B.wav …
2. 試聴      sfx_player_build.py  → Tools/sfx_player.html で聞き比べる
3. 加工      sfx_mix_real.py / sfx_resize_real.py / sfx_pitch_real.py
4. 採用      Tools/sfx_real/approved/ に置き、sfx_real_apply.py の APPROVED に 1 行足す
5. 反映      sfx_gba.py → sfx_chip.py → sfx_analog.py → sfx_real_apply.py の順に実行
```

### 1. 生成

```
python Tools/sfx_eleven.py <名前> <長さ(秒)> "<説明文 A>" "<説明文 B>" ...
```

- 説明文 1 つにつき候補 1 本（A, B, C … の順）。**1 回 4 本**が目安。
- `prompt_influence` は 0.6（説明文にどれだけ従わせるか）。
- 書き出す時に自動でやる加工:
  - モノラル・44.1kHz・16bit の wav にする。
  - 前の無音を切る（ピークから −38dB を超えた所の 4ms 前から）。
  - 後ろの無音を切る（−48dB を下回った所の 40ms 後まで）。
  - ピークを −6dB に揃える。
  - 最後の 20ms をフェードアウトする。
- 同じ名前でもう一度回すと、同じ記号の候補は上書きされる。残したい時は名前を変える（`gui_in2`、`gui_in4` …）。

### 2. 試聴

`python Tools/sfx_player_build.py` で `Tools/sfx_player.html` を作り直す。音は HTML に埋め込まれるので、ファイル 1 つで開ける。
earshot（`compare` / `rank`）で、今のゲームの音と並べて浮いていないかを見る。

### 3. 加工

| スクリプト | すること | 例 |
|---|---|---|
| `sfx_mix_real.py <名前> <出力名> A=1.0 B=0.8@200` | 候補を重ねて 1 つの音にする。立ち上がりを揃え、`@ms` だけ遅らせて重ね、最後に −6dB に揃える。別のフォルダの候補は `フォルダ/記号=音量` | GUI の出し入れ = カセットの音 A・B・C を 7 層重ねた |
| `sfx_resize_real.py <入力> <出力> <秒> [<伸ばす所の始まり>]` | 長さを変える。短くする時は頭から切って終わりを丸める。長くする時は安定した所を等パワーでつないで 1 回足す | コインの音を 1 秒・2 秒・3 秒の 3 本にした |
| `sfx_pitch_real.py <入力> <出力> <終わりの速度比>` | だんだん速く再生して、しり上がりにする | |
| `sfx_tail.py`（関数 `add_tail`） | 音の後ろにだけ余韻を足す（ブツ切りを防ぐ） | |

### 4. 採用

- 採用した音を `Tools/sfx_real/approved/<ゲームの音の名前>.wav` に置く。
- `Tools/sfx_real_apply.py` の `APPROVED` に `'<ゲームの音の名前>': 'approved/<ファイル名>.wav'` を足す。
- **行のコメントに、どの候補を、どう加工したかを書く**（作り直す時の手がかりはここにしか残らない）。

### 5. 反映

```
python Tools/sfx_gba.py
python Tools/sfx_chip.py
python Tools/sfx_analog.py
python Tools/sfx_real_apply.py
```

- 後のスクリプトが同じ名前の音を上書きするので、`sfx_real_apply.py` は**いつも最後**に実行する。
- `sfx_real_apply.py` は、コードから呼ばれていない音を `Assets/Resources/Game2D/Sfx/` から消す。
  - 名前を組み立てて鳴らす音（`dice_1` など）は、`Game2DSfx.ComposedPrefixes` に頭を足しておかないと消される。
  - 鳴らさないが残す音は `KEEP_UNUSED` に足す。

## 説明文の書き方（やってみて分かったこと）

- **英語で、物と動きと場所を具体的に書く。**
  例: `a small handful of coins tossed onto a counter, a short bright jingle of several coins, dry, close-mic`
- **毎回付けた語:** `dry`、`close-mic`、`no music`。
  - 響きと音楽が混ざるのを防ぐ。
  - 響きは後から `sfx_tail.py` で足せるが、生成した響きは取り除けない。
- **「ゲーム」「8-bit」「chiptune」「NES」の語を入れない。**
  - 天候の音は最初 `an 8-bit chiptune sound effect of thick fog …` で作ったが使えなかった。
  - 普通の環境音として作り直した（`thick fog rolling in, a soft low breathy wind rumble, quiet and damp, field recording`）。
  - そのうえで、8bit らしさは後の加工で付けた（下の天候の例）。
- **途切れずに続く音が欲しい時は、そう書く。**
  - 例: `continuously`、`without a pause`、`nonstop`、`not individual throws`。
  - 書かないと、1 回ずつ途切れた音になりやすい。
- **長さは、欲しい長さより少し長めに作る。**
  - 前後の無音が切られるので、出来上がりは指定より短くなる。
  - 長い音（3 秒）を 1 本作って `sfx_resize_real.py` で短くする方が、長さごとに作るよりつながりが自然だった（コインの 1〜3 秒）。
- **1 本で狙いの音にならない時は、近い候補を重ねる。**
  - GUI の出し入れは、どの候補も 1 本では薄かった。
  - カセットデッキの音 3 本を、音程と開始をずらして 7 層重ねて決めた。
  - 倍音が縞になった候補（トランペットのように聞こえる）と、260Hz が鳴り続ける候補は外した。

## 作った音（2026-10-25）

| ゲームの音 | 長さ | 作り方 |
|---|---|---|
| `coin_few_1` / `coin_few_2` | 0.8 秒 | 候補 B（数枚をカウンターに投げる）と D（5 枚が小さな山でぶつかる）。GOLD +1〜5 で 2 本からランダム |
| `coin_pour_1` 〜 `_3` | 1 / 2 / 3 秒 | 3 秒の候補 B を `sfx_resize_real.py` で 3 つの長さにした。GOLD +6〜20 / 21〜30 / 31〜 |
| `gui_in` / `gui_out` | 1.0 / 0.45 秒 | `cassette2` の A・B・C を 7 層に重ねた。`gui_out` は `gui_in` を 3 つに割り、20ms ずつずらして同時に鳴らした（一斉にしまう音） |
| `wx_fog` / `wx_sand` / `wx_snow` / `wx_hail` | 約 3 秒 | 普通の環境音として作った（霧 D・砂嵐 D・雪 D・ひょう C）。加工は 8kHz・8bit（256 段階）に落として階段状のまま、3.6kHz から上をなだらかに削り、前後 0.5 秒のフェード |

各音の細かい経緯は `Tools/sfx_real_apply.py` の `APPROVED` のコメントにある。

## 注意

- **wav は git の管理外**（素材のライセンスのため）。
  - `Tools/sfx_real/approved/` と `Assets/Resources/Game2D/Sfx/` が消えると、生成した音は戻せない。
  - 同じ説明文でも、生成し直すと同じ音にはならない。
  - バックアップは別に取る（例: `Captures/sfx_backup_20261115/`）。
- **採用しなかった候補は、掃除で消えることがある。** 天候の音は元の生成音が残っていない。
  作り直しに備えたいなら、採用した候補の元の wav も `approved/` の横に残す。
- **ElevenLabs の利用規約**: 生成した音の商用利用の条件は、契約しているプランで変わる。
  発売前に、使っているプランの規約で確かめる（この文書では確かめていない）。
