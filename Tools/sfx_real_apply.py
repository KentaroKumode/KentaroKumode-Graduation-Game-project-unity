"""採用した「実在の録音・生成 + GBA マスタリング」の音を、 ゲームの音 (Assets/Resources/Game2DSfx/) に反映する。 合成のスクリプト (sfx_gba / sfx_chip / sfx_analog) を再実行しても上書きされないよう、 いつも最後に実行する。
使い方 (順番): sfx_gba.py → sfx_chip.py → sfx_analog.py → sfx_real_apply.py
採用の追加: APPROVED に  ゲームの音の名前: Tools/sfx_real/ からの相対パス  を足す。
"""
import os, shutil
ROOT = os.path.dirname(os.path.abspath(__file__))
DST = os.path.join(ROOT, '..', 'Assets', 'Resources', 'Game2DSfx')
# 以下の 63 クリップは 1本ずつ個別試聴精査済み v2 (Captures/sfx_curated_clean_v2: Kenney All-in-1 3.8.0 + CC0 + ElevenLabs v2) により構築済み:
#   電子ビープ・用途違い魔法音・人工的重低音付加・GBAダウンサンプリング無し / 44.1kHz mono PCM_16 クリーン仕上げ
APPROVED = {
    # ── combat パック (18 clips: Pure Organic Lumina Plan B pass, take_3) ──
    'slash_swing': 'approved/slash_swing.wav',              # 振りかぶり (Pure Organic Lumina Plan B)
    'hit_slash': 'approved/hit_slash.wav',                  # 斬撃 (通常)
    'hit_crit': 'approved/hit_crit.wav',                    # 斬撃 (会心)
    'hit_enemy': 'approved/hit_enemy.wav',                  # 被弾
    'block': 'approved/block.wav',                          # 防御
    'hit_axe': 'approved/hit_axe.wav',                      # 斧 (通常)
    'crit_axe': 'approved/crit_axe.wav',                    # 斧 (会心)
    'charge_shield': 'approved/charge_shield.wav',          # 盾チャージ (通常)
    'charge_shield_crit': 'approved/charge_shield_crit.wav', # 盾チャージ (会心)
    'hit_shield': 'approved/hit_shield.wav',                # 盾解放 (通常)
    'crit_shield': 'approved/crit_shield.wav',              # 盾解放 (会心)
    'battle_start': 'approved/battle_start.wav',            # 戦闘開始
    'enemy_appear': 'approved/enemy_appear.wav',            # 敵登場
    'victory': 'approved/victory.wav',                      # 勝利
    'defeat': 'approved/defeat.wav',                        # 敗北

    # ── world パック (21 clips: Pure Organic Lumina Plan B pass, take_3 / 一部 combat 含む) ──
    'step': 'approved/step.wav',                            # 足音
    'node_hover': 'approved/node_hover.wav',                # ノードホバー
    'recon': 'approved/recon.wav',                          # 測量
    'flare_launch': 'approved/flare_launch.wav',            # 煙玉・発射 (combat パック)
    'flare_burst': 'approved/flare_burst.wav',              # 閃光破裂 (予備・combat パック)
    'lure_set': 'approved/lure_set.wav',                    # 囮罠 設置
    'lure_hit': 'approved/lure_hit.wav',                    # 囮罠 作動
    'chase_riser': 'approved/chase_riser.wav',              # 追跡者捕捉 上昇
    'chase_hit': 'approved/chase_hit.wav',                  # 追跡者捕捉 衝撃
    'alert': 'approved/alert.wav',                          # 警戒
    'lost': 'approved/lost.wav',                            # 見失い
    'caught': 'approved/caught.wav',                        # 捕獲
    'familiar': 'approved/familiar.wav',                    # 使い魔
    'hurt': 'approved/hurt.wav',                            # 航行ダメージ (combat パック)
    'floor_up': 'approved/floor_up.wav',                    # 階層移動

    # ── 天候ループ (world パック: 3.000s シームレスループ / edge=0.0000 / -16.0〜-15.8 dB peak) ──
    'wx_fog': 'approved/wx_fog.wav',                        # 霧
    'wx_sand': 'approved/wx_sand.wav',                      # 削る砂
    'wx_snow': 'approved/wx_snow.wav',                      # 朱の雪
    'wx_hail': 'approved/wx_hail.wav',                      # 雹

    # ── 旧現象 (KEEP_UNUSED / world パック) ──
    'crumble': 'approved/crumble.wav',                      # 崩れる地平 (予備)
    'sink': 'approved/sink.wav',                            # 沈み続ける湖面 (予備)

    # ── ui パック (24 clips: Pure Organic Lumina Plan B pass, take_2) ──
    'ui_hover': 'approved/ui_hover.wav',                    # ホバー
    'ui_click': 'approved/ui_click.wav',                    # クリック
    'ui_confirm': 'approved/ui_confirm.wav',                # 確定
    'ui_open': 'approved/ui_open.wav',                      # 開く
    'ui_close': 'approved/ui_close.wav',                    # 閉じる
    'ui_tab': 'approved/ui_tab.wav',                        # タブ
    'ui_error': 'approved/ui_error.wav',                    # エラー
    'ui_cancel': 'approved/ui_cancel.wav',                  # キャンセル/パリィ失敗
    'decide': 'approved/decide.wav',                        # 決定 (GO!/ROLL)
    'wire': 'approved/wire.wav',                            # 配線
    'gui_in': 'approved/gui_in.wav',                        # GUI 入る
    'gui_out': 'approved/gui_out.wav',                      # GUI 引っ込む
    'dice_1': 'approved/dice_1.wav',                        # ダイス 1
    'dice_2': 'approved/dice_2.wav',                        # ダイス 2
    'dice_3': 'approved/dice_3.wav',                        # ダイス 3
    'coin_few_1': 'approved/coin_few_1.wav',                # コイン数枚 1
    'coin_few_2': 'approved/coin_few_2.wav',                # コイン数枚 2
    'coin_pour_1': 'approved/coin_pour_1.wav',              # コインの雨 1 秒
    'coin_pour_2': 'approved/coin_pour_2.wav',              # コインの雨 2 秒
    'coin_pour_3': 'approved/coin_pour_3.wav',              # コインの雨 3 秒

    # ── 予備 / 旧部品 (KEEP_UNUSED / ui・world パック) ──
    'count_tick': 'approved/count_tick.wav',                # 数取り器 (予備・ui パック)
    'nav_press': 'approved/nav_press.wav',                  # 航行ボタン (予備・ui パック)
    'pot_open': 'approved/pot_open.wav',                    # ポット開 (予備・ui パック)
    'pot_close': 'approved/pot_close.wav',                  # ポット閉 (予備・ui パック)
    'radar_1': 'approved/radar_1.wav',                      # レーダー 1 (予備・world パック)
    'radar_2': 'approved/radar_2.wav',                      # レーダー 2 (予備・world パック)
    'radar_3': 'approved/radar_3.wav',                      # レーダー 3 (予備・world パック)
}
for name, rel in APPROVED.items():
    shutil.copyfile(os.path.join(ROOT, 'sfx_real', rel), os.path.join(DST, name + '.wav'))
    print('反映:', name, '<-', rel)

# コードから呼ばれていない音を消す (合成のスクリプトが作った使わない音の掃除)。
# 名前を組み立てて鳴らす音 (dice_1〜3 など) の頭の表は Game2DSfx.ComposedPrefixes (Assets/Scripts/UI/Game2D/Game2DSfx.cs) の 1 か所に置き、 ここはそれを読む (#326・2026-11-15)。
# 新しい音を名前の組み立てで鳴らす時は、 その表に頭を足す (足さないと、 ここで消される)。
import glob, re
code = ''
for f in glob.glob(os.path.join(ROOT, '..', 'Assets', 'Scripts', '**', '*.cs'), recursive=True): code += open(f, encoding='utf-8', errors='ignore').read()
_sfx_cs = open(os.path.join(ROOT, '..', 'Assets', 'Scripts', 'UI', 'Game2D', 'Game2DSfx.cs'), encoding='utf-8').read()
_m = re.search(r'ComposedPrefixes\s*=\s*\{([^}]*)\}', _sfx_cs)
if not _m: raise SystemExit('Game2DSfx.cs に ComposedPrefixes が見つからない (消す前に止める)')
PREFIXES = tuple(re.findall(r'"([^"]+)"', _m.group(1)))
print('名前を組み立てる音の頭 (残す):', PREFIXES)
# 今は鳴らさないが消さない音 (wav は git の管理外で、 消すと戻せない)。 消すかどうかはユーザーが決める (#333・#335)。
#   crumble / sink = 〈崩れる地平〉〈沈み続ける湖面〉の音 (現象の廃止で呼び出しを消した・#330)
#   count_tick / flare_burst / nav_press / pot_close / pot_open / radar_1..3 = 旧筐体・予備の網羅保持
KEEP_UNUSED = (
    'crumble', 'sink',
    'count_tick', 'flare_burst', 'nav_press', 'pot_close', 'pot_open', 'radar_1', 'radar_2', 'radar_3',
)
for f in glob.glob(os.path.join(DST, '*.wav')):
    n = os.path.splitext(os.path.basename(f))[0]
    if ('"%s"' % n) not in code and not n.startswith(PREFIXES) and n not in KEEP_UNUSED:
        os.remove(f); m = f + '.meta'
        if os.path.exists(m): os.remove(m)
        print('未使用のため削除:', n)
