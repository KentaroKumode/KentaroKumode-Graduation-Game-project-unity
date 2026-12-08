// 本物と GPU の両方で使う小さな決まり: ターンの終わりの状態の記録 (Snap) と、 配線の方策 (SimPolicy)。 GPU のカーネルからも呼ぶので整数だけで書く。
using System.Collections.Generic;

namespace GpuSim
{
    public struct CombatOut
    {
        public int win, turns, playerHp, enemyHp;
        public ulong hash;
    }

    public static class Snap
    {
        public const int N = 101 + AxDeck.SnapCount + 8 + 22 + PairFx.SnapCount + AxDie.SnapCount + RestB.SnapCount + Tac.SnapCount;   // [F-tac] 戦術の消耗品 158〜160   // [rest-a] 2 体戦 138〜139・[rest-c] 賽 140〜143・[rest-b] 5 層裏と消耗品 144〜157
        public static readonly string[] Names =
        {
            "ターン", "自HP", "敵HP", "充電", "シールド", "敵の攻撃+(累積)", "会心の乱数の番号", "山札を切る乱数の番号",
            "山 (枚数<<24|札)", "捨て札", "手札", "段階の遅れ", "敵パッシブ停止", "決死の回数", "パリィ成功数",
            "選んだ候補の番号 (Super・Enumerate の並び)", "撃の順 (plugRank を 4 bit ずつ・無ければ −1)",
            // 段取り 4a: 秘宝 (持ち物の並び = 数と全部の品の番号の署名 Loadout.SignOf・軸の欄は軸ごとに後ろへ足す)
            "持ち物の並び", "出血", "〈血吸いの護石〉の預け", "〈戻り血の頭骨〉の次に戻す分", "〈戻り血の頭骨〉のこのターンの分",
            // 取りまとめ 1 (第 1 波): 毒 → 充電 → シールド (帯の順・次の波はこの後ろへ足す)
            "毒", "【起爆】の回数", "〈主を看取る香炉〉の回数", "〈劇毒の火薬庫〉のこのターンの毒",
            "【再起動】の累計", "〈溜め撃ちの誘導コイル〉の支払いの回数", "〈溜め撃ちの誘導コイル〉の次の撃", "〈漏電する銅線〉の控え", "〈貸与された時間〉の累計", "〈十五年目の計測器〉の旗",
            "最終与ダメージ倍率 (%)", "【ジャスト防御】の回数", "〈力みの小手〉の【力み】", "〈敗残兵の部隊章〉の【反骨】",
            // 取りまとめ 2 (第 2 波): 会心 36〜40 → 臨界 41〜49 (帯の順) → 端子の流れ 50〜60 → 敵のパッシブ 61〜69 (帯の外)
            "【練気】", "この戦闘の会心の回数 (crit.total)", "〈瑠璃砥石〉の回数", "〈斬り重ねの鞘〉の層", "〈一閃の極意〉の会心倍率 (float のビット)",
            "臨界", "臨界の閾値", "爆発の回数 (この戦闘)", "最後に爆発したターン", "爆発の基礎の上乗せ (〈二度詰めの雷管〉)", "〈暴れ窯の火床〉で下げた閾値",
            "〈工廠の材料箱〉の防御", "〈荒砥〉の与ダメ %", "〈溢れ取りの鋳型〉の %",
            "常設の札", "溜めた攻撃", "次に攻撃するターンの攻撃 (後の先)", "次のターンに多く引く", "打ち直しの出目 +", "基本以外の発動の累計", "使い捨ての累計", "千刃の回数",
            "溜まり (名前ごと・ハッシュ)", "反復突き (ハッシュ)", "役の回数",
            "敵の防御", "自分の最大HP", "敵の出目の合計 (OnPostRoll の後)", "次のターンの〈暴走〉", "次のターンの〈反撃態勢〉", "次のターンの〈呪縛〉", "次のターンの〈罠師〉",
            "〈巌の意志〉", "〈13番目の宣告〉の乱数の番号",
            // 第 3 波: 役・援護 70〜78 (帯の順・波の中は 役/援護 → 汎用 → 武器 → ボス)
            "同じ目の役が続いたターン", "直前の役の目", "援護の装填 (ammo)", "援護の戦闘累計着弾 (landedBattle)", "援護のこのターンの与ダメ (turnDamage)",
            "次のターンのブロック (roleBlockNext)", "次のターンの行動不能 (roleEnemyStun)", "次のターンの敵の攻撃 −% (roleEnemyAtkCut)", "照準の歯車% | 無尽の矢筒達成<<16",
            // 第 3 波: 汎用 79
            "〈無銘の剣舞譜〉の剣先",
            // 第 3 波: 武器 80〜88
            "〈血令〉の【血】", "〈血令〉の永続の攻撃", "〈不滅の刃〉の連続", "〈堅守の構え〉の次に使えるターン", "〈鎧砕き〉のこのターンの回数", "〈連刃〉の追撃の率",
            "攻撃に挿した出目 +% (float のビット)", "武器 (AxWeapon の番号)", "敵の貫通の打ち消し (〈間合〉)",
            // 第 3 波: ボス 89〜100 (BossTables.Capture と同じ並び)
            "混乱ゲージ", "混乱ゲージの満タン", "待ちのダウン", "大技の周期の起点", "次のダウンの上乗せ %", "ダウンを延ばした回数",
            "〈毒の侵蝕〉の毒", "〈鏡映の応答〉の反射", "〈烈炎〉", "〈焦土契約〉", "〈灰の再生〉の止め", "ダウン中 (ActiveNow)",
            // 第 4 波: 山札 101〜107 (帯の順・AxDeck.SnapField と同じ並び)
            "この戦闘から外れた札", "次のターンの手札へ戻る使い捨て", "切り直しの回数", "〈解体屋の袋〉が戻した回数", "〈永久機関の主軸〉のこのターンの追加", "このターンの倍化 (doubleAll)", "このターンに切り直した枚数",
            // 第 4 波: 振り直し 108〜115 (帯の外の流れ・AxReroll.Capture と同じ並び)
            "このターンの振り直しの回数", "この戦闘の振り直しの回数 (払った分)", "このターンの無料の振り直し (roleFreeReroll)", "次のターンの無料の振り直し",
            "この戦闘で振り直した (role.rerolled)", "〈総攻撃の軍配〉の最終与ダメ % (supportMarshalAppliedPct)",
            "[--us] 大事なターンの今の手の最良の効用 (float のビット)", "[--us] 大事なターンの振り直した後の期待値 (float のビット)",
            // 第 4 波: ヴェスカ 116〜137 (帯の外の流れ・VescaTables.Capture と同じ並び)
            "今の敵 (敵の並びの番号)", "ヴェスカのシールド", "シールドが吸った量 (このターン)", "反射率 (float のビット)", "大出血", "回避率 (float のビット)", "回避の再使用待ち",
            "次のターンに遺物 2 枚", "〈天与の才〉の閾値の通過", "回復半減 (healHalved)", "〈腐敗の塗り薬〉の残り", "〈溜め打ちの拳套〉の予約", "〈溜め打ちの拳套〉の永続", "最後の段 (遺物学者)",
            "天与 (Pending)", "天与 (Last)", "天与の指輪で止めるターン", "〈停滞する時間〉の乱数の番号", "止まった札 (場のビット)", "〈回帰性真理〉", "引いた遺物 (ビット)",
            "〈処刑の刃〉の撃破の攻撃 + (ラン)",
            "2 体目の HP", "2 体目のこのターンの攻撃",   // [rest-a] 2 体戦 138〜139 (PairTables.Capture)
            "賽の種類 (AxDie.K_*)", "残り火の持ち越し (emberCarry)", "残り火の次 (emberNext)", "種火・役の無料の振り直しを使った回数", "逆巻きの賽の段階の戻し (StageOffset)", "逆巻きの賽のこのターンの最終与ダメ %",   // [rest-c] AxDieTables.Names と同じ
            // [rest-b] 144〜 (RestB.SnapField・RestBTables.Capture と同じ並び)
            "5 層裏の構え", "構え 2 の残り", "プレイヤーの一本", "シュヴァリエの一本", "ターンの頭の敵 HP (5 層裏)", "ダウンで一本を取ったターン", "一本で足した敵の貫通", "コントラタック", "レイピアを解いた次のターン",
            "消耗品の数 (下 32 bit)", "消耗品の数 (上 32 bit)", "油・膏薬の最終与ダメージ %", "研磨剤|聖紋|聖紋の破棄|仕込み刃|痛覚遮断剤|その発動", "〈二度点きの燐寸〉の状態", "消耗品の攻撃 + (consDiceRoll)",
            "戦術の消耗品の数 (下 32 bit)", "戦術の消耗品の数 (上 32 bit)", "針の印|酸瓶の数<<1|ignoreCond<<8|doubleAll<<9",   // [F-tac] Tac.SnapField・TacTables.Capture と同じ並び
        };
        public const ulong Seed = 14695981039346656037UL;

        public static ulong Fold(ulong h, int v)
        {
            unchecked
            {
                uint u = (uint)v;
                for (int k = 0; k < 4; k++) { h ^= (u >> (8 * k)) & 0xFF; h *= 1099511628211UL; }
                return h;
            }
        }

        public static ulong Fold(ulong h, int[] s) { for (int i = 0; i < s.Length; i++) h = Fold(h, s[i]); return h; }

        public static int[] Make(params int[] v) => v;

        /// <summary>札の束を整数 1 つに: 枚数 << 24 | 局所の番号 (戦闘の札の表・基本の札は TerminalCards.All の添字のまま) を 4 bit ずつ。
        /// 7 枚以上はハッシュの 24 bit (PileOf と同じ・GPU の状態は AxTerm の 15 枚の束)。</summary>
        public static int Pile(List<string> l)
        {
            if (l.Count > Pk.Cap) throw new System.Exception("束が " + Pk.Cap + " 枚を超えた (GPU の束は " + Pk.Cap + " 枚まで)");   // [rest-d]
            Pk p = default;   // [rest-d]
            for (int i = 0; i < l.Count; i++) p = AxTerm.PPush(p, SimTables.LocalCode(l[i]));
            return PileOf(p);
        }

        /// <summary>GPU の束 (AxTerm の形) → Snap の値。 6 枚までは旧い形 (枚数 << 24 | 4 bit × 6) のまま。</summary>
        public static int PileOf(Pk p)   // [rest-d]
        {
            int n = AxTerm.PN(p);
            bool small = n <= 6; for (int i = 0; i < n && small; i++) if (AxTerm.PG(p, i) > 15) small = false;   // [rest-d] 局所の番号 15 までの 6 枚までは旧い形のまま
            if (small) { uint r = 0; for (int i = 0; i < n; i++) r |= (uint)AxTerm.PG(p, i) << (4 * i); return (int)(r | ((uint)n << 24)); }   // [rest-d]
            uint h = 0;
            for (int i = 0; i < n; i++) h = h * 31u + (uint)AxTerm.PG(p, i) + 1u;
            return (int)((h & 0xFFFFFFu) | ((uint)n << 24));
        }
    }

    public static class SimPolicy
    {
        /// <summary>出目 1 つの挿し先: 攻撃 (種類 0) → 防御 (1) → 何でも、 の順で場の左から容量の残る端子。 無ければ −1。
        /// kinds / caps は場の添字ごとに 4 bit。 used は挿した数 (4 bit ずつ) を書き換える。</summary>
        public static int Pick(uint kinds, uint caps, int m, ref uint used)
        {
            for (int pass = 0; pass < 3; pass++)
                for (int s = 0; s < m; s++)
                {
                    uint k = (kinds >> (4 * s)) & 15, c = (caps >> (4 * s)) & 15, u = (used >> (4 * s)) & 15;
                    if (u >= c) continue;
                    if (pass < 2 && k != (uint)pass) continue;
                    used += 1u << (4 * s);
                    return s;
                }
            return -1;
        }
    }
}
