using System;
using System.Collections.Generic;

namespace UI.Game2D
{
    /// <summary>
    /// 品 1 つぶんの、 画面に出す中身 (2026-11-13・持ち物の画面)。 升目・ホバーの吹き出し (<see cref="ItemTooltip"/>)・
    /// フォーカスの詳細の欄 (<see cref="ItemDetailPane"/>) が同じ物を読む ── 店や報酬の画面でも、 これを作れば同じ部品で出せる。
    /// <b>UnityEngine に依存しない</b> (検算 Tools/inventory_check が items.json の全件からこれを作って、 欄の送りで切り捨てなく読めるかを見る)。
    /// ゲームの状態からの作り方は <see cref="ItemCards"/> (Unity 側)。
    /// </summary>
    /// <summary>
    /// 説明文の【】の言葉の説明 (2026-11-25・作者: 定義はキーワードの説明に入れ、 品の説明文は縮める)。 詳細の欄が説明文の後に出す。
    /// 品 1 つの中だけで使う数 (力み・反骨) は【】を付けずに品の説明文で書く (2026-11-25)。 ほかの品やカードから呼ばれる言葉はここに定義を置く。
    /// 数値の正本は PoisonCore / CritCore / ShieldCore / HeatCore と docs/GAME.md §7。 数値を変えたらここも直す。
    /// </summary>
    public static class KeywordGlossary
    {
        public static readonly Dictionary<string, string> Text = new Dictionary<string, string>
        {
            { "【劇症】", "【劇症】敵の毒の 3 分の 1（切り上げ）を消費し、「消費量 × 4」と「消費量 × 敵の最大 HP の 0.25%」の大きい方の軽減不可ダメージ（最大HP割合は毒秘宝5個で最大）。" },
            { "【練気】", "【練気】会心の秘宝を持つ戦闘で、攻撃が会心するたび +1（基本の上限 15・戦闘の間は減らない）。会心した攻撃は【練気】1 につき会心倍率 +0.12。" },
            { "【集中】", "【集中】集中の秘宝を 2 つ以上持ち、攻撃のカードを 1 枚だけ発動したターンの攻撃。会心率が低下するが、会心すれば【練気】の半分を使って集中会心の効果が働く。" },
            { "【ジャスト防御】", "【ジャスト防御】敵の攻撃を HP を 1 も失わずに受け、ブロックとシールドの合計と攻撃の差が 2 以下のときに発生する。" },
            { "【過熱】", "【過熱】爆発が起きたターンに獲得。ターン終了時に失われる。" },
            { "【再起動】", "【再起動】このターンに発動したカード 1 枚を、ダイスなしでもう 1 回発動する。" },
            { "【オーバークロック】", "【オーバークロック】充電を使い、そのターンの最初の攻撃の最終与ダメージを増加させ、敵の防御をすべて無視する。" },
            { "【援護】", "【援護】武器の攻撃とは別枠で敵を射撃する独立ダメージ（会心や通常の与ダメージ +N% は乗らず、援護専用の威力・倍率とボスのダウン倍率が乗る）。矢や砲弾の基礎威力には武器の攻撃力が加算され、敵防御の計算には武器の貫通も効く。" },
            { "【装填】", "【装填】援護の弾薬（基本の上限 " + CombatSystem.SupportCore.DefaultCap + "）。援護を持つ戦闘では開始時に武器の防御値ぶん【装填】を得て、援護の秘宝を 1 つ以上持つ戦闘ではカードを通常発動するたび【装填】+1。上限を超えた余剰 1 ごとに援護矢 1 発（基礎 武器攻撃力+" + CombatSystem.SupportCore.OverflowOffset + "・敵防御 " + CombatSystem.SupportCore.OverflowArrowPenPct + "% 無視・1 ターン最大 " + CombatSystem.SupportCore.OverflowMaxPerTurn + " 発）を自動発射する。" },
        };

        /// <summary>武器スキル定義 (items.json の skills 表から登録。鍵は "〈スキル名〉")。</summary>
        private static readonly Dictionary<string, (string detail, string simple)> WeaponSkills = new Dictionary<string, (string, string)>();

        public static void ClearWeaponSkills() => WeaponSkills.Clear();

        public static void RegisterWeaponSkill(string skillName, string detailDesc, string simpleDesc = null)
        {
            if (string.IsNullOrEmpty(skillName) || string.IsNullOrEmpty(detailDesc)) return;
            string key = skillName[0] == '〈' ? skillName : "〈" + skillName + "〉";
            WeaponSkills[key] = (detailDesc, string.IsNullOrEmpty(simpleDesc) ? null : simpleDesc);
        }

        public static bool HasSimpleSkillIn(string s)
        {
            if (string.IsNullOrEmpty(s) || WeaponSkills.Count == 0) return false;
            int i = 0;
            while ((i = s.IndexOf('〈', i)) >= 0)
            {
                int j = s.IndexOf('〉', i);
                if (j < 0) break;
                string k = s.Substring(i, j - i + 1);
                if (WeaponSkills.TryGetValue(k, out var ws) && !string.IsNullOrEmpty(ws.simple)) return true;
                i = j + 1;
            }
            return false;
        }

        /// <summary>説明文に出てくる順に、 載っている言葉の説明を返す (同じ言葉は 1 度)。【】用語に加え登録済み武器スキル〈〉も展開する。</summary>
        public static List<string> In(string description)
        {
            var r = new List<string>();
            if (string.IsNullOrEmpty(description)) return r;
            var seen = new HashSet<string>();
            int i = 0;
            while (i < description.Length)
            {
                char ch = description[i];
                if (ch == '【')
                {
                    int j = description.IndexOf('】', i);
                    if (j < 0) break;
                    string k = description.Substring(i, j - i + 1);
                    if (seen.Add(k) && Text.TryGetValue(k, out var t)) r.Add(t);
                    i = j + 1;
                }
                else if (ch == '〈' && WeaponSkills.Count > 0)
                {
                    int j = description.IndexOf('〉', i);
                    if (j < 0) break;
                    string k = description.Substring(i, j - i + 1);
                    if (seen.Add(k) && WeaponSkills.TryGetValue(k, out var ws))
                    {
                        string body = (ItemCardInfo.SimpleDescMode && !string.IsNullOrEmpty(ws.simple)) ? ws.simple : ws.detail;
                        r.Add(k + " " + body);
                    }
                    i = j + 1;
                }
                else i++;
            }
            return r;
        }

        /// <summary>【】の外の用語 (2026-11-27・作者「強調してホバーで説明」)。 説明文の中で強調し、 ポインタを乗せると吹き出しで出す。
        /// 〈〉の中 (品名) では探さない。 長い言葉から先に当てる (「大出血」は「出血」より先)。 数値の正本は各 *Core と CombatManager。</summary>
        public static readonly Dictionary<string, string> Plain = new Dictionary<string, string>
        {
            { "毒", "毒: ターンの初めに、毒 1 につき敵の最大 HP の 0.1% の軽減不可ダメージを与え、その後に残りが半分になる。上限 99。" },
            { "出血", "出血: ターンの終わりに出血量そのままのダメージ。毎ターン「1 ＋ 出血 ÷ 10（切り捨て）」だけ減る。上限なし。" },
            { "大出血", "大出血: 遺物学者の遺物が与える。解除できず、ターンで減らない。ターンの初めに 1 につき 1 の軽減不可ダメージ。" },
            { "充電", "充電: 上限 30。10 以上ある間は過充電。充電を払うカード・秘宝に使う。" },
            { "過充電", "過充電: 充電が 10 以上ある間の状態。" },
            { "超臨界爆発", "超臨界爆発: 臨界が閾値の " + (CombatSystem.HeatCore.SuperAtPct / 100f).ToString("0.##") + " 倍以上で発生する爆発。基礎ダメージ ×" + (CombatSystem.HeatCore.SuperMulPct / 100f).ToString("0.##") + "。" },
            { "臨界", "臨界: 臨界の秘宝を持つ時、毎ターン、ダイスを挿して決めたとき（攻撃の前）に、攻撃のカードに挿した出目の合計だけ溜まる。閾値 " + CombatSystem.HeatCore.Threshold + " に届いたその場で爆発し、基礎「" + CombatSystem.HeatCore.BurstBase + " ＋ 武器攻撃力 × " + CombatSystem.HeatCore.BurstWeaponAtkMul + "」のダメージを与える。" },
            { "爆発", "爆発: 臨界が閾値 " + CombatSystem.HeatCore.Threshold + " に届いたその場で起きる。基礎「" + CombatSystem.HeatCore.BurstBase + " ＋ 武器攻撃力 × " + CombatSystem.HeatCore.BurstWeaponAtkMul + "」のダメージ（与ダメ%・会心は乗らない）。" },
            { "シールド", "シールド: ブロックの後に残った攻撃を肩代わりする（軽減不可のダメージも肩代わりする）。2 ターン目から、ターンの初めに残りが半分になる。" },
            { "ブロック", "ブロック: そのターンだけ、敵の主攻撃から先に引く守り。" },
            { "超過会心率", "超過会心率: 100% を超えた会心率は、超過 1% ごとに会心倍率 +0.015 になる（会心した撃だけ）。" },
            { "軽減不可", "軽減不可: 防御とブロックで減らせないダメージ。シールドは肩代わりする。" },
            { "貫通", "貫通: 相手の防御値を固定値で引く。余った貫通は何にもならない。" },
            { "混乱", "混乱: ボスのゲージ。攻撃のカードに挿したダイスの面の数字の分だけ溜まる。満ちると、大技のターンなら大技を止めて次のターンは大ダウン、小技のターンならよろめき（チャージのターンは効かない）。満ちるたびに満タンの量が増える。" },
            { "大ダウン", "大ダウン: ボスは攻撃せず、受けるダメージ ×2.0。" },
            { "よろめき", "よろめき: そのターンのボスの行動を取り消す。受けるダメージは増えない。" },
            { "激化", "激化: 敵の攻撃値は 5・10・15・20 ターン目で段階的に上がる（HP と防御は変わらない）。" },
            { "重砲撃", "重砲撃: 〈轟きの鉄球〉（または〈二連の臼砲〉）が攻撃のカード命中時に【装填】を消費して放つ大口径の【援護】（敵防御完全無視）。" },
            { "援護", "援護: 武器の攻撃とは別枠で敵を射撃する独立ダメージ。矢や砲弾の基礎威力には武器の攻撃力が加算され、敵の防御を割合と武器の貫通で無視し、専用カードや秘宝で連続発射や重砲撃へ派生する。" },
            { "装填", "装填: 援護の弾薬（基本の上限 " + CombatSystem.SupportCore.DefaultCap + "）。援護を持つ戦闘では開始時に武器の防御値ぶん得て、援護の秘宝所持中はカード通常発動ごとに +1 され、上限を超えた分は 1 ターン最大 " + CombatSystem.SupportCore.OverflowMaxPerTurn + " 発まで自動で援護矢（基礎 武器攻撃力+" + CombatSystem.SupportCore.OverflowOffset + "）を発射する。" },
            { "[剣の舞]", "[剣の舞]: 4 枚の秘宝の組。持っている[剣の舞]の数で、それぞれの与ダメージの上乗せが 1 倍・1.5 倍・2 倍になる。4 枚揃うとすべて消え、〈無銘の剣舞譜〉になる。" },
            // 基本語 (14 語 + 実表記)
            { "強化素材", "強化素材: 休憩の「鍛える」（武器強化）と「カードを強化する」の両方に使う素材。ショップ・戦闘報酬・イベントで手に入る。" },
            { "強化", "強化: 休憩で強化素材を払い、武器を上位段へ鍛えるか、山札のカードを 1 枚ずっと強化すること。" },
            { "使い捨て", "使い捨て: 一度使うとその戦闘中だけ山札から外れるカード。次の戦闘では再び山札に戻る。" },
            { "使い切り", "使い切り: 一度使うとその戦闘中だけ山札から外れるカード（使い捨て）。次の戦闘では再び山札に戻る。" },
            { "常設", "常設: 一度引くと、その戦闘中ずっと場に残って毎ターン使えるカード。" },
            { "残す", "残す: 戦闘で出目を挿さなかったカードを押して印を付けると、次のターンも手札に残る（残した分だけ次に引く枚数が減る）。" },
            { "振り直し", "振り直し: 1 戦闘につき決まった回数だけ、全ダイスを振り直せる（基本 1 回）。ターンが変わっても回数は戻らない。" },
            { "出現の枠", "出現の枠: 画面上の 4 つの枠。タグ秘宝を取ると登録され、4 枠埋まると以後その 4 タグと汎用だけが出る。手放しても外れない。" },
            { "物資", "物資: 地図を 1 歩歩くたびに減る。0 でも HP で代払いして歩ける。層の入口やショップで補給できる。" },
            { "測量", "測量: 地図で 1 ターン使い、少し先までの点の種類と敵を書き込む。物資は減らず、印はその層にいる間消えない。" },
            { "不安定化", "不安定化: 宝・秘宝の取得や戦闘勝利などで溜まり、一定に達すると嵐が始まる。" },
            { "不安定", "不安定: 宝・秘宝の取得や戦闘勝利などで溜まり、一定に達すると嵐が始まる。" },
            { "嵐", "嵐: 不安定が一定に達すると発生。安全な輪の外を歩くたび HP を失い、輪はボスの点へ向かって縮む。" },
            { "致死パリィ", "致死パリィ: 敵の致死攻撃が着弾する瞬間に発生。閃光収束時に受け止めると完全無敵＋次ターン〈決死〉を得る。" },
            { "決死", "決死: 致死パリィ成功の次のターンに発動。主攻撃の最終与ダメージが +20%×ラン中成功回数 上がる。" },
            { "ラストスタンド", "ラストスタンド: 整備盤の核効果。戦闘で HP が 0 になったとき 1 度だけ蘇生する（代償に最大 HP が半分になる）。" },
        };

        /// <summary>
        /// 「強化」が一般動詞（「大幅強化」「倍率を強化し」等）ではなく休憩の武器・カード強化を指しているかを判定する。
        /// 既存説明文の誤爆を防ぎつつ、単独表記・強化対象（武器/カード/装備/休憩/山札/素材）近傍の「強化」のみを拾う。
        /// </summary>
        private static bool IsValidUpgradeTermAt(string s, int i)
        {
            if (i + 2 < s.Length && s[i + 2] == '値') return false;
            if (i <= 0) return true;
            char prev = s[i - 1];
            // 複合語・修飾語の直後（「大幅強化」「防御強化」「倍率強化」「累積強化」「獲得強化」「最大強化」等）
            if (prev == '幅' || prev == '御' || prev == '得' || prev == '積' || prev == '率' || prev == '力'
                || prev == '撃' || prev == '効' || prev == '能' || prev == '耐' || prev == '毒' || prev == '血') return false;
            if (prev == 'を' || prev == 'は' || prev == 'へ' || prev == 'で' || prev == 'て' || prev == 'く')
            {
                int lookStart = Math.Max(0, i - 10);
                int lookLen = i - lookStart;
                return s.IndexOf("武器", lookStart, lookLen, StringComparison.Ordinal) >= 0
                    || s.IndexOf("カード", lookStart, lookLen, StringComparison.Ordinal) >= 0
                    || s.IndexOf("装備", lookStart, lookLen, StringComparison.Ordinal) >= 0
                    || s.IndexOf("休憩", lookStart, lookLen, StringComparison.Ordinal) >= 0
                    || s.IndexOf("山札", lookStart, lookLen, StringComparison.Ordinal) >= 0
                    || s.IndexOf("素材", lookStart, lookLen, StringComparison.Ordinal) >= 0;
            }
            return true;
        }

        /// <summary>行を、 強調する用語とそれ以外に切る (表示の順のまま)。 term = 用語の鍵 (<see cref="Explain"/> で説明) か null。</summary>
        public static List<(string text, string term)> Spans(string s)
        {
            var r = new List<(string, string)>();
            if (string.IsNullOrEmpty(s)) return r;
            int i = 0, plainFrom = 0;
            void Flush(int to) { if (to > plainFrom) r.Add((s.Substring(plainFrom, to - plainFrom), null)); }
            while (i < s.Length)
            {
                if (s[i] == '〈')
                {
                    int j = s.IndexOf('〉', i);
                    if (j < 0) { i = s.Length; continue; }
                    if (WeaponSkills.Count > 0)
                    {
                        string tok = s.Substring(i, j - i + 1);
                        if (WeaponSkills.ContainsKey(tok))
                        {
                            Flush(i); r.Add((tok, tok)); i = j + 1; plainFrom = i; continue;
                        }
                    }
                    i = j + 1; continue;   // 武器スキル以外の品名〈〉の中は探さない
                }
                string hit = null;
                foreach (var k in Text.Keys) if (string.CompareOrdinal(s, i, k, 0, k.Length) == 0 && (hit == null || k.Length > hit.Length)) hit = k;
                foreach (var k in Plain.Keys)
                {
                    if (string.CompareOrdinal(s, i, k, 0, k.Length) != 0) continue;
                    if (k == "強化" && !IsValidUpgradeTermAt(s, i)) continue;
                    if (hit == null || k.Length > hit.Length) hit = k;
                }
                if (hit == null) { i++; continue; }
                Flush(i); r.Add((hit, hit)); i += hit.Length; plainFrom = i;
            }
            Flush(s.Length);
            return r;
        }

        /// <summary>用語から対応する手引き節の見出し (<c>docs/handbook.md</c> / <c>TutorialTopics</c>) を返す (該当なしは null)。UnityEngine 非依存。</summary>
        public static string TopicOf(string term)
        {
            if (string.IsNullOrEmpty(term)) return null;
            switch (term)
            {
                // 【】キーワード
                case "【劇症】": return "毒";
                case "【練気】":
                case "【集中】": return "会心";
                case "【ジャスト防御】": return "ジャスト防御";
                case "【過熱】": return "臨界";
                case "【再起動】":
                case "【オーバークロック】": return "充電";
                case "【援護】":
                case "【装填】": return "援護と装填";
                // 既存 Plain
                case "毒": return "毒";
                case "出血":
                case "大出血": return "出血";
                case "充電":
                case "過充電": return "充電";
                case "臨界":
                case "爆発":
                case "超臨界爆発": return "臨界";
                case "シールド":
                case "ブロック":
                case "軽減不可": return "ブロックとシールド";
                case "超過会心率": return "会心";
                case "貫通": return "装備と強化";
                case "混乱":
                case "大ダウン":
                case "よろめき": return "ボスのダウン";
                case "激化": return "戦闘の長期化";
                case "重砲撃":
                case "援護":
                case "装填": return "援護と装填";
                // 新規基本語 (14 語 + 実表記)
                case "強化":
                case "強化素材": return "装備と強化";
                case "使い切り":
                case "使い捨て":
                case "常設": return "カードの種類";
                case "残す": return "カードの山札";
                case "振り直し": return "ダイスを振る";
                case "出現の枠": return "出現の枠";
                case "物資": return "物資";
                case "測量": return "層の歩き方";
                case "不安定":
                case "不安定化":
                case "嵐": return "嵐と不安定";
                case "致死パリィ":
                case "決死":
                case "ラストスタンド": return "致死パリィ";
                default: return null;
            }
        }

        /// <summary>用語の説明 (無ければ null)。武器スキルは SimpleDescMode に応じて簡易/詳細を出し分ける。</summary>
        public static string Explain(string term)
        {
            if (term == null) return null;
            if (WeaponSkills.TryGetValue(term, out var ws))
            {
                string body = (ItemCardInfo.SimpleDescMode && !string.IsNullOrEmpty(ws.simple)) ? ws.simple : ws.detail;
                return term + " " + body;
            }
            return Text.TryGetValue(term, out var t) ? t : Plain.TryGetValue(term, out var u) ? u : null;
        }
    }

    public sealed class ItemCardInfo
    {
        /// <summary>全画面共通の説明文モード (既定 true = 簡易 / false = 詳細)。Tab または [簡易|詳細] トグルで切替。</summary>
        public static bool SimpleDescMode = true;
        public static void ToggleSimpleDescMode() => SimpleDescMode = !SimpleDescMode;

        /// <summary>種類 (持ち物の画面の区切りの順)。</summary>
        public enum Kind { Consumable = 0, Relic = 1, Weapon = 2, Dice = 3, Keepsake = 4 }
        /// <summary>区切りの見出し (<see cref="Kind"/> の順)。 ランの中の持ち物は「秘宝」(CLAUDE.md の用語)。
        /// 「大事な物」は ownedFlags のフラグの品 (イベントの〈苦難の予言〉〈迷い犬の首輪〉など)。</summary>
        public static readonly string[] KindNames = { "消耗品", "秘宝", "武器", "賽", "大事な物" };
        public const int KindCount = 5;

        public Kind kind;
        /// <summary>アイコンの名前 (Resources/Game2D/Icons/Items/&lt;iconId&gt;.png)。 null は絵を探さない (賽・強化素材・大事な物)。</summary>
        public string iconId;
        /// <summary>同じ品を見分ける鍵 (使った後にフォーカスを同じ品へ戻す)。</summary>
        public string key;
        public string name, description, simpleDescription, flavor;

        /// <summary>現在モード (SimpleDescMode) で使う説明本文。</summary>
        public string ActiveDescription => (SimpleDescMode && !string.IsNullOrEmpty(simpleDescription)) ? simpleDescription : description;
        /// <summary>簡易/詳細トグルを出すべき品か (本体簡易文があるか、ホバー対象の武器スキルに簡易/詳細差がある)。</summary>
        public bool HasSimpleToggle => !string.IsNullOrEmpty(simpleDescription) || KeywordGlossary.HasSimpleSkillIn(description);
        /// <summary>種類の字 (「秘宝」「武器」「強化素材」など)。 区切りの見出しと違う時がある (強化素材は武器の区切りに入る)。</summary>
        public string kindLabel;
        /// <summary>レア度 (ItemSystem.ItemRarity の値)。 -1 は無し。 升目の枠の色はこれで決まる。</summary>
        public int rarity = -1;
        public string axis, family;
        /// <summary>段 (武器 2〜4・消耗品 1〜4)。 0 は無し。</summary>
        public int tier;
        /// <summary>同じ品の数 (消耗品・強化素材)。 2 以上で升目の右下に数を出す。</summary>
        public int count = 1;
        /// <summary>売値の字 (「4〜6G」)。 null は出さない (売れない品・武器)。</summary>
        public string sell;
        /// <summary>手放せない品・預かり物の印 (「手放せない」「預かり物」)。 null は無し。</summary>
        public string mark;
        /// <summary>今は使えない理由 (消耗品)。 null は無し。</summary>
        public string block;
        /// <summary>アイコンの無い時の仮の字 (<see cref="Glyph"/>)。 賽は「賽」。</summary>
        public string glyph;
        /// <summary>升目の下の辺に打つ点の数。 0 は点を打たない (2026-11-18 から使う所は無い・出目パーツの段だった)。</summary>
        public int pips;
        /// <summary>消耗品か (「使う」のボタンを出す)。</summary>
        public bool usable;

        public static string RarityName(int r)
            => r == 0 ? "銅" : r == 1 ? "銀" : r == 2 ? "金" : r == 3 ? "伝説" : null;

        /// <summary>武器の家系の字 (items.json の family を読む・id の綴りは読まない)。</summary>
        public static string FamilyName(string f)
            => f == "sword" ? "剣" : f == "axe" ? "斧" : f == "dagger" ? "短剣" : f == "shield" ? "盾" : string.IsNullOrEmpty(f) ? null : f;

        /// <summary>
        /// アイコンの無い品の仮の字: 品名の頭から、 幅 <paramref name="maxW"/> に入るだけの字 (漢字なら 1 字・半角なら 2 字)。 最低 1 字。
        /// 升目の内側 (16 dot) に収まる幅を渡す。
        /// </summary>
        public static string Glyph(string name, int maxW, Func<char, int> advance)
        {
            string s = (name ?? "").TrimStart('〈', '［', '[', ' ', '　');
            if (s.Length == 0) return "?";
            int w = advance(s[0]), n = 1;
            while (n < 2 && n < s.Length && s[n] != ' ' && s[n] != '　' && w + advance(s[n]) <= maxW) { w += advance(s[n]); n++; }
            return s.Substring(0, n);
        }

        /// <summary>升目の右下に出す数 (2 以上の時だけ)。 幅が升目の内側に収まらない数 (今のドット字で 3 桁以上) は null ── 詳細の欄に「個数」で出る。</summary>
        public static string CountLabel(int count, int cellW, Func<char, int> advance)
        {
            if (count < 2) return null;
            string s = count.ToString();
            int w = 0; foreach (var ch in s) w += advance(ch);
            return w <= cellW ? s : null;
        }

        /// <summary>items.json の品から作る (画面は <see cref="ItemCards.Of"/>・検算は items.json を読んで同じ関数を呼ぶ)。
        /// category = items.json の category (Passive / Weapon / Consumable)。</summary>
        public static ItemCardInfo ForItem(string id, string name, string category, int rarity, string description, string flavor,
                                           string axis, string family, int tier, string sell, string mark, int count, Func<char, int> advance,
                                           string simpleDescription = null)
        {
            var c = new ItemCardInfo
            {
                key = id, iconId = id, name = string.IsNullOrEmpty(name) ? id : name, rarity = rarity,
                description = description,
                simpleDescription = string.IsNullOrEmpty(simpleDescription) ? null : simpleDescription,
                flavor = flavor, axis = string.IsNullOrEmpty(axis) ? null : axis,
                family = FamilyName(family), tier = tier, sell = sell, mark = mark, count = Math.Max(1, count),
            };
            switch (category)
            {
                case "Weapon": c.kind = Kind.Weapon; c.kindLabel = "武器"; break;
                case "Consumable": c.kind = Kind.Consumable; c.kindLabel = "消耗品"; c.usable = true; break;
                default: c.kind = Kind.Relic; c.kindLabel = "秘宝"; break;
            }
            c.glyph = Glyph(c.name, InventoryLayout.CellInner - 2, advance);
            return c;
        }

        // ── 詳細の欄の文 ──

        /// <summary>詳細の欄の 1 行 (折り返し済み)。 role = 0 品名 / 1 種類・レア度などの付記 / 2 効果の説明文 / 3 フレーバー文 / 4 印 (手放せない・使えない理由)。 空の行は区切り。</summary>
        public struct DetailLine { public string text; public int role; }

        /// <summary>付記の行 (種類・レア度・軸・家系・段・個数・売値)。 字の並びはここだけで決める。</summary>
        public List<string> MetaParts()
        {
            var l = new List<string>();
            string head = kindLabel ?? KindNames[(int)kind];
            string rn = RarityName(rarity);
            l.Add(rn != null ? head + "・" + rn : head);
            if (axis != null) l.Add("タグ " + axis);
            if (family != null) l.Add("家系 " + family);
            if (tier > 0) l.Add("段 " + tier);
            if (count >= 2) l.Add("個数 " + count);
            if (sell != null) l.Add("売値 " + sell);
            return l;
        }

        /// <summary>
        /// 詳細の欄の行: 品名 → 付記 → (印) → 空行 → 効果の説明文 → 空行 → フレーバー文。 幅 <paramref name="width"/> で折り返す
        /// (<see cref="JpTextLayout.Lines"/>・イベントの窓と同じ折り返し)。 <b>どの字も捨てない</b>。
        /// 「／」は区切りの頁送り (<see cref="JpTextLayout.PageBreak"/>) ではなく字として出す ── 説明文が「会心率+10%／防御+1」のように使っている。
        /// </summary>
        public List<DetailLine> DetailLines(int width, Func<char, int> advance)
        {
            var l = new List<DetailLine>();
            void Add(string s, int role) { foreach (var x in JpTextLayout.Lines(s, width, advance)) l.Add(new DetailLine { text = x, role = role }); }
            void Blank() { if (l.Count > 0 && l[l.Count - 1].text.Length > 0) l.Add(new DetailLine { text = "", role = 1 }); }
            Add(name, 0);
            // 付記は項目 (「売値 2〜3G」など) の区切りで折り返す ── 字の途中で切ると単位だけが次の行へこぼれる (2026-11-13)。 1 項目で幅を超える時だけ字で折る
            string cur = "";
            foreach (var part in MetaParts())
            {
                string cand = cur.Length == 0 ? part : cur + "  " + part;
                if (Width(cand, advance) <= width) { cur = cand; continue; }
                if (cur.Length > 0) l.Add(new DetailLine { text = cur, role = 1 });
                if (Width(part, advance) <= width) cur = part; else { Add(part, 1); cur = ""; }
            }
            if (cur.Length > 0) l.Add(new DetailLine { text = cur, role = 1 });
            if (mark != null) Add(mark, 4);
            if (block != null) Add("今は使えない: " + block, 4);
            string activeDesc = ActiveDescription;
            if (!string.IsNullOrEmpty(activeDesc)) { Blank(); Add(activeDesc, 2); }
            var kw = KeywordGlossary.In(activeDesc);
            foreach (var k in kw) { Blank(); Add(k, 1); }   // 言葉ごとに空行で区切る (頁は空行で割る・1 塊が頁を超えないように)
            if (!string.IsNullOrEmpty(flavor)) { Blank(); Add(flavor, 3); }
            return l;
        }

        private static int Width(string s, Func<char, int> advance) { int w = 0; foreach (var ch in s) w += advance(ch); return w; }

        /// <summary>ホバーの吹き出しの行: 品名 → 効果の説明文 (フレーバー文は出さない)。 幅 <paramref name="width"/> で折り返す。</summary>
        public List<DetailLine> TooltipLines(int width, Func<char, int> advance)
        {
            var l = new List<DetailLine>();
            foreach (var x in JpTextLayout.Lines(count >= 2 ? name + " ×" + count : name, width, advance)) l.Add(new DetailLine { text = x, role = 0 });
            string activeDesc = ActiveDescription;
            if (!string.IsNullOrEmpty(activeDesc))
                foreach (var x in JpTextLayout.Lines(activeDesc, width, advance)) l.Add(new DetailLine { text = x, role = 2 });
            return l;
        }
    }
}
