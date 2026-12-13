using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace EventSystem
{
    /// <summary>
    /// イベントテキストフォーマットをパースする。
    /// フォーマット: イベント名:出現条件:フレーバー:選択肢-結果-選択後フレ/選択肢-結果-選択後フレ
    /// 確率分岐のある選択肢は、 選択後フレと記録の文 (@@ の後ろ) を <c>||</c> で分岐ごとに分けられる (<see cref="EventBranchText"/>)。
    /// コメント行は # で始まる行、または 「###」「━━」を含む見出し行は無視。
    /// </summary>
    public static class EventParser
    {
        /// <summary>テキスト全体をパースして EventDefinition のリストを返す。</summary>
        public static List<EventDefinition> ParseAll(string text)
        {
            var result = new List<EventDefinition>();
            if (string.IsNullOrEmpty(text)) return result;

            var lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            int autoId = 1;

            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (string.IsNullOrEmpty(line)) continue;
                if (IsCommentLine(line)) continue;
                // 区切り記号(:)が3個未満の行は本文とみなさない
                if (CountChar(line, ':') < 3) continue;

                try
                {
                    var ev = ParseLine(line);
                    if (ev != null)
                    {
                        if (string.IsNullOrEmpty(ev.id))
                            ev.id = $"event_{autoId:D4}";
                        autoId++;
                        result.Add(ev);
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[EventParser] 解析失敗: {line.Substring(0, Math.Min(30, line.Length))}... ({e.Message})");
                }
            }

            return result;
        }

        private static bool IsCommentLine(string line)
        {
            if (line.StartsWith("#")) return true;
            if (line.StartsWith("//")) return true;
            // 見出しっぽい行（イベントフォーマットでない）
            if (line.Contains("━━") || line.Contains("===")) return true;
            return false;
        }

        private static int CountChar(string s, char c)
        {
            int n = 0;
            foreach (var ch in s) if (ch == c) n++;
            return n;
        }

        // 条件部が "フラグ:[...]" / "パッシブ:[...]" で始まるか（内部コロンを持つ）
        private static readonly Regex condColonPrefix = new Regex(@"^(フラグ|パッシブ):\[");

        /// <summary>1行をパース</summary>
        private static EventDefinition ParseLine(string line)
        {
            // name:condition:flavor:choices を ':' で分割する。
            // ただし condition が "フラグ:[X]" / "パッシブ:[X]" で始まる場合、その内部コロンを
            // フィールド区切りと誤認しないよう1つ読み飛ばす（誤読すると優先/要求フラグ/一度のみ等が全消失する）。
            int p1 = line.IndexOf(':');
            int condStart = p1 + 1;
            int searchFrom = condStart;
            if (condStart < line.Length && condColonPrefix.IsMatch(line.Substring(condStart)))
                searchFrom = line.IndexOf(':', condStart) + 1;
            int p2 = line.IndexOf(':', searchFrom);
            int p3 = line.IndexOf(':', p2 + 1);

            string name = line.Substring(0, p1).Trim();
            string condStr = line.Substring(p1 + 1, p2 - p1 - 1).Trim();
            string flavor = line.Substring(p2 + 1, p3 - p2 - 1).Trim();
            string choicesStr = line.Substring(p3 + 1).Trim();

            var ev = new EventDefinition
            {
                id = MakeId(name),
                name = name,
                flavor = flavor,
                condition = ParseCondition(condStr),
                choices = ParseChoices(choicesStr),
            };
            return ev;
        }

        private static string MakeId(string name)
        {
            // 日本語名を小文字英数字IDに変換できないので、プロセス/環境非依存の FNV-1a (32bit) で決定論的にハッシュ化
            if (string.IsNullOrEmpty(name)) return "";
            unchecked
            {
                uint h = 2166136261u;
                for (int i = 0; i < name.Length; i++)
                {
                    char c = name[i];
                    h ^= (byte)(c & 0xFF);
                    h *= 16777619u;
                    h ^= (byte)(c >> 8);
                    h *= 16777619u;
                }
                return $"ev_{h:X8}";
            }
        }

        // ============================================================
        //  出現条件パース
        // ============================================================

        private static readonly Regex floorRangeRegex = new Regex(@"^(\d+)\-(\d+)層$");
        private static readonly Regex floorSingleRegex = new Regex(@"^(\d+)層$");
        private static readonly Regex flagRegex = new Regex(@"^フラグ:\[(.+?)\]$");
        private static readonly Regex passiveCondRegex = new Regex(@"^パッシブ:\[(.+?)\]$");
        private static readonly Regex weightTagRegex = new Regex(@"^重み\[(.+?)\]$");

        private static EventCondition ParseCondition(string s)
        {
            var c = new EventCondition();
            if (string.IsNullOrEmpty(s) || s == "全") return c;

            var tokens = s.Split(',');
            foreach (var rawToken in tokens)
            {
                var t = rawToken.Trim();
                if (string.IsNullOrEmpty(t)) continue;

                if (t == "全") continue;
                if (t == "一度のみ") { c.onceOnly = true; continue; }
                if (t == "優先") { c.priority = true; continue; }
                if (t == "稀") { c.rare = true; continue; }
                if (t == "召喚専用") { c.summonOnly = true; continue; }

                var m = floorRangeRegex.Match(t);
                if (m.Success)
                {
                    c.floorMin = int.Parse(m.Groups[1].Value);
                    c.floorMax = int.Parse(m.Groups[2].Value);
                    continue;
                }

                m = floorSingleRegex.Match(t);
                if (m.Success)
                {
                    int f = int.Parse(m.Groups[1].Value);
                    c.floorMin = f;
                    c.floorMax = f;
                    continue;
                }

                m = flagRegex.Match(t);
                if (m.Success)
                {
                    c.requiredFlags.Add(m.Groups[1].Value);
                    continue;
                }

                m = passiveCondRegex.Match(t);
                if (m.Success)
                {
                    c.requiredPassiveItems.Add(m.Groups[1].Value);
                    continue;
                }

                // 出やすさの重み (2026-11-12): 「重み[追跡]」「重み[地図]」「重み[素材]」。 倍率は EventWeights の 1 か所。
                m = weightTagRegex.Match(t);
                if (m.Success)
                {
                    string tag = m.Groups[1].Value;
                    if (EventWeights.IsKnownTag(tag)) c.weightTags.Add(tag);
                    else Debug.LogWarning($"[EventParser] 未知の重み: '{tag}'");
                    continue;
                }
            }
            return c;
        }

        // ============================================================
        //  選択肢パース
        // ============================================================

        private static List<EventChoice> ParseChoices(string block)
        {
            var list = new List<EventChoice>();
            if (string.IsNullOrEmpty(block)) return list;

            // '/' で選択肢を分割
            var parts = block.Split('/');
            foreach (var raw in parts)
            {
                var t = raw.Trim();
                if (string.IsNullOrEmpty(t)) continue;

                var choice = ParseSingleChoice(t);
                if (choice != null) list.Add(choice);
            }
            return list;
        }

        /// <summary>
        /// 「選択肢-結果-選択後フレ」を分解する。
        /// '-' は結果セクション内の数値（HP-5 等）にも現れるので、
        /// 「最初の -」と「最後の -」で挟むヒューリスティックを使う。
        /// </summary>
        private static EventChoice ParseSingleChoice(string s)
        {
            // ダイジェスト文を先に切り離す。 **区切りは '-' ではなく "@@"**
            //   ── '-' は結果セクションの HP-5 と衝突し、 「最初と最後の '-' で挟む」
            //   ヒューリスティック自体が成立しなくなる。 "@@" は散文に出ないので、
            //   既存行は 1 文字も変えずにそのまま通る。
            string digest = null;
            int at = s.IndexOf("@@", System.StringComparison.Ordinal);
            if (at >= 0)
            {
                digest = s.Substring(at + 2).Trim();
                s = s.Substring(0, at);
                if (digest.Length == 0) digest = null;
            }

            int firstDash = s.IndexOf('-');
            int lastDash = s.LastIndexOf('-');
            if (firstDash < 0 || lastDash <= firstDash)
            {
                Debug.LogWarning($"[EventParser] 選択肢形式不正: {s}");
                return null;
            }

            string choiceText = s.Substring(0, firstDash).Trim();
            string resultStr  = s.Substring(firstDash + 1, lastDash - firstDash - 1).Trim();
            string postFlavor = s.Substring(lastDash + 1).Trim();

            ChoicesParsed++;
            if (digest != null) ChoicesWithDigest++;

            var effects = ParseEffects(resultStr);

            // 確率分岐ごとの文 (2026-11-12): 「文A||文B@@記録A||記録B」。 数が合わなければ警告して先頭の文を全分岐に使う
            int nBranch = CountBranches(effects);
            var afterBy = EventBranchText.Split(postFlavor, nBranch, out string afterFirst, out string afterProblem);
            if (afterProblem != null) Debug.LogWarning($"[EventParser] 選んだ後の文: {afterProblem} ({choiceText})");
            List<string> digestBy = null;
            if (digest != null)
            {
                digestBy = EventBranchText.Split(digest, nBranch, out string digestFirst, out string digestProblem);
                if (digestProblem != null) Debug.LogWarning($"[EventParser] 記録の文: {digestProblem} ({choiceText})");
                digest = string.IsNullOrEmpty(digestFirst) ? null : digestFirst;
            }

            var choice = new EventChoice
            {
                text = choiceText,
                postFlavor = afterFirst,
                postFlavorByBranch = afterBy,
                digest = digest,
                digestByBranch = digestBy,
                effects = effects,
            };
            return choice;
        }

        /// <summary>選択肢の確率分岐の数 (確率分岐が無ければ 0)。 解析は 1 選択肢に確率分岐を 1 つしか作らない。</summary>
        private static int CountBranches(List<EventEffect> effects)
        {
            if (effects == null) return 0;
            foreach (var e in effects)
                if (e != null && (e.type == EventEffectType.Probability || e.type == EventEffectType.DieRoll) && e.branches != null) return e.branches.Count;
            return 0;
        }

        /// <summary>パースした選択肢の総数と、 ダイジェスト文が記入済みの数。
        /// **執筆の進捗をコードから見るための計装** ── 130 個を一度に書くのは無理なので、
        /// どこまで埋まったかを実行時に数えられるようにしておく。
        /// ロード毎に積むので、 比率で見るか <see cref="ResetDigestAudit"/> を挟むこと。</summary>
        public static int ChoicesParsed;
        public static int ChoicesWithDigest;

        // ============================================================
        //  効果パース
        // ============================================================

        // 「N%でA、N%でB、...」確率分岐検出
        private static readonly Regex probSplitRegex = new Regex(@"(\d+)%で");

        private static List<EventEffect> ParseEffects(string s)
        {
            var list = new List<EventEffect>();
            if (string.IsNullOrEmpty(s) || s == "なし") return list;

            // 条件[種別]:効果 (2026-11-20): 結果の欄の頭だけ。 種別の中の ',' (偏重[毒,3]) で切らないよう、 角括弧の対で読む
            if (s.StartsWith(ReqLead, StringComparison.Ordinal))
            {
                int close = MatchingBracket(s, ReqLead.Length - 1);
                if (close > 0 && close + 1 < s.Length && s[close + 1] == ':')
                {
                    var req = ParseRequirement(s.Substring(ReqLead.Length, close - ReqLead.Length));
                    if (req != null)
                    {
                        list.Add(req);
                        list.AddRange(ParseEffects(s.Substring(close + 2).Trim()));
                        return list;
                    }
                }
                Debug.LogWarning($"[EventParser] 条件の書式不正: '{s}'");
                return list;
            }

            // 賽ロール[条件]:成功|失敗 (2026-11-20 拡張 2026-12-12: 計>=N / 計<=N / 目=N / 対 / 全偶 / 全奇 / 旧 N)
            int roll = s.IndexOf(RollLead, StringComparison.Ordinal);
            if (roll >= 0)
            {
                var m = dieRoll.Match(s.Substring(roll));
                if (!m.Success || !TryParseDieRollCond(m.Groups[1].Value.Trim(), out var rKind, out int rTarget))
                {
                    Debug.LogWarning($"[EventParser] 賽ロールの書式不正: '{s}'");
                    return list;
                }
                string common = s.Substring(0, roll).TrimEnd('、', ',', ' ', '　');
                if (common.Length > 0) list.AddRange(ParseEffects(common));
                list.Add(new EventEffect
                {
                    type = EventEffectType.DieRoll,
                    dieRollKind = rKind,
                    amount = rTarget,
                    branches = new List<List<EventEffect>> { ParseEffects(m.Groups[2].Value.Trim()), ParseEffects(m.Groups[3].Value.Trim()) },
                });
                return list;
            }

            // 確率分岐かどうかチェック（「N%で」を2回以上含む）
            var probMatches = probSplitRegex.Matches(s);
            if (probMatches.Count >= 2)
            {
                var prob = ParseProbabilityBranches(s, probMatches);
                if (prob != null)
                {
                    // 最初の「N%で」より前は全分岐に共通の効果 (例: 「ターン+1,50%でA、50%でB」)。
                    //   2026-11-11 まではここを黙って捨てていた。
                    string common = s.Substring(0, probMatches[0].Index).TrimEnd('、', ',', ' ', '　');
                    if (common.Length > 0) list.AddRange(ParseEffects(common));
                    list.Add(prob);
                    return list;
                }
            }

            // 通常: ',' で分割
            var parts = s.Split(',');
            foreach (var raw in parts)
            {
                var t = raw.Trim();
                if (string.IsNullOrEmpty(t)) continue;
                var eff = ParseSingleEffect(t);
                if (eff != null) list.Add(eff);
            }
            return list;
        }

        private const string ReqLead = "条件[";
        private const string RollLead = "賽ロール[";
        private static readonly Regex dieRoll      = new Regex(@"^賽ロール\[([^\]]+)\]:([^|]*)\|([^|]*)$");
        private static readonly Regex dieSumGe     = new Regex(@"^計>=(\d+)$");
        private static readonly Regex dieSumLe     = new Regex(@"^計<=(\d+)$");
        private static readonly Regex dieFaceEq    = new Regex(@"^目=(\d+)$");
        private static readonly Regex dieLegacyNum = new Regex(@"^(\d+)$");
        private static readonly Regex reqAxis      = new Regex(@"^偏重\[(.+?),(\d+)\]$");
        private static readonly Regex reqWeapon    = new Regex(@"^武器\[(.+?)\]$");
        private static readonly Regex reqProv      = new Regex(@"^物資>=(\d+)$");

        private static bool TryParseDieRollCond(string cond, out EventDieRollKind kind, out int target)
        {
            kind = EventDieRollKind.SingleAtLeast; target = 0;
            if (cond == "対")   { kind = EventDieRollKind.Doubles; return true; }
            if (cond == "全偶") { kind = EventDieRollKind.AllEven; return true; }
            if (cond == "全奇") { kind = EventDieRollKind.AllOdd;  return true; }
            var m = dieSumGe.Match(cond);     if (m.Success) { kind = EventDieRollKind.SumAtLeast; target = int.Parse(m.Groups[1].Value); return true; }
            m = dieSumLe.Match(cond);         if (m.Success) { kind = EventDieRollKind.SumAtMost;  target = int.Parse(m.Groups[1].Value); return true; }
            m = dieFaceEq.Match(cond);        if (m.Success) { kind = EventDieRollKind.FaceEquals; target = int.Parse(m.Groups[1].Value); return true; }
            m = dieLegacyNum.Match(cond);     if (m.Success) { kind = EventDieRollKind.SingleAtLeast; target = int.Parse(m.Groups[1].Value); return true; }
            return false;
        }

        /// <summary>s[open] の '[' に対になる ']' の位置。 無ければ -1。</summary>
        private static int MatchingBracket(string s, int open)
        {
            int depth = 0;
            for (int i = open; i < s.Length; i++)
            {
                if (s[i] == '[') depth++;
                else if (s[i] == ']' && --depth == 0) return i;
            }
            return -1;
        }

        /// <summary>条件の種別 (「条件[」と「]:」の間) を読む。 知らない書き方は null。</summary>
        private static EventEffect ParseRequirement(string t)
        {
            var m = reqAxis.Match(t);
            if (m.Success) return new EventEffect { type = EventEffectType.Requirement, param = EventEffectRoles.ReqAxis, arg = m.Groups[1].Value.Trim(), amount = int.Parse(m.Groups[2].Value) };
            m = reqWeapon.Match(t);
            if (m.Success && EventEffectRoles.FamilyOfWord(m.Groups[1].Value.Trim()) != null)
                return new EventEffect { type = EventEffectType.Requirement, param = EventEffectRoles.ReqWeapon, arg = m.Groups[1].Value.Trim() };
            m = reqProv.Match(t);
            if (m.Success) return new EventEffect { type = EventEffectType.Requirement, param = EventEffectRoles.ReqProvision, amount = int.Parse(m.Groups[1].Value) };
            return null;
        }

        private static EventEffect ParseProbabilityBranches(string s, MatchCollection matches)
        {
            var branches = new List<List<EventEffect>>();
            var weights = new List<float>();

            for (int i = 0; i < matches.Count; i++)
            {
                int pct = int.Parse(matches[i].Groups[1].Value);
                int contentStart = matches[i].Index + matches[i].Length;
                int contentEnd = (i + 1 < matches.Count) ? matches[i + 1].Index : s.Length;

                string segment = s.Substring(contentStart, contentEnd - contentStart);
                // 直前の区切り「、」「,」を除去
                segment = segment.TrimEnd('、', ',', ' ', '　');

                weights.Add(pct / 100f);
                branches.Add(ParseEffects(segment));
            }

            return new EventEffect
            {
                type = EventEffectType.Probability,
                branchWeights = weights,
                branches = branches,
            };
        }

        // 単一効果パース用の正規表現群
        private static readonly Regex hpDelta      = new Regex(@"^HP([+\-])(\d+)$");
        private static readonly Regex hpSet        = new Regex(@"^HPが(\d+)になる$");
        private static readonly Regex hpHalve      = new Regex(@"^現在HPの半分を支払う$");
        private static readonly Regex maxHp        = new Regex(@"^最大HP([+\-])(\d+)$");
        private static readonly Regex gold         = new Regex(@"^ゴールド([+\-])(\d+)$");
        private static readonly Regex hunger       = new Regex(@"^空腹度([+\-])(\d+)$");
        private static readonly Regex provision         = new Regex(@"^物資([+\-])(\d+)$");
        private static readonly Regex material     = new Regex(@"^武器強化素材([+\-])(\d+)$");
        private static readonly Regex turns        = new Regex(@"^ターン\+(\d+)$");
        private static readonly Regex tBuff        = new Regex(@"^時限バフ\[(.+?)\](?:を獲得)?$");
        private static readonly Regex tDebuff      = new Regex(@"^時限デバフ\[(.+?)\](?:を獲得)?$");
        private static readonly Regex pDebuff      = new Regex(@"^永続デバフ\[(.+?)\](?:を獲得)?$");
        private static readonly Regex passiveNamed = new Regex(@"^パッシブアイテム\[(.+?)\](?:を獲得)?$");
        private static readonly Regex consumNamed  = new Regex(@"^消費アイテム\[(.+?)\](?:を獲得)?$");
        private static readonly Regex itemNamed    = new Regex(@"^アイテム\[(.+?)\](?:を獲得)?$");
        private static readonly Regex obsCopy      = new Regex(@"^観測所の写しを持ち帰る$");
        private static readonly Regex vescaClock   = new Regex(@"^止まらない時計を預かる$");
        private static readonly Regex gainTruth    = new Regex(@"^真理を得る$");
        private static readonly Regex flagGain     = new Regex(@"^フラグアイテム\[(.+?)\]を獲得$");
        private static readonly Regex flagDiscard  = new Regex(@"^フラグアイテム\[(.+?)\]を廃棄$");
        private static readonly Regex passiveDiscard = new Regex(@"^パッシブアイテム\[(.+?)\]を廃棄$");
        private static readonly Regex rareLead     = new Regex(@"^レアな");
        // 2026-11-12: 報酬を多様にする汎用の動詞 (EventEffectType の末尾・docs/GAME.md §17)
        private static readonly Regex revealMap    = new Regex(@"^地図を明かす\+(\d+)$");
        private static readonly Regex revealEnc    = new Regex(@"^戦闘を見抜く\+(\d+)$");
        private static readonly Regex pushFoe      = new Regex(@"^追跡者を遠ざける\+(\d+)$");
        private static readonly Regex pullFoe      = new Regex(@"^追跡者を呼ぶ\+(\d+)$");
        private static readonly Regex shortcut     = new Regex(@"^近道\+(\d+)$");
        private static readonly Regex frontAway    = new Regex(@"^前線を遠ざける\+(\d+)$");
        private static readonly Regex frontNear    = new Regex(@"^前線を近づける\+(\d+)$");
        private static readonly Regex offerPassive = new Regex(@"^パッシブアイテムを(\d+)つから選ぶ$");
        private static readonly Regex nextShop     = new Regex(@"^次の店の値段-(\d+)%$");
        private static readonly Regex nextRest     = new Regex(@"^次の休憩の回復\+(\d+)%$");
        private static readonly Regex offerAxis    = new Regex(@"^軸の秘宝を(\d+)つから選ぶ$");
        private static readonly Regex offerTerm    = new Regex(@"^(レアの)?端子を(\d+)つから選ぶ$");

        /// <summary>1 つの効果を読む。 頭の印 〔見せる〕/〔伏せる〕(2026-11-16・代償を見せるかの例外・EventEffectRoles.ShowMark) を外して
        /// <see cref="EventEffect.costMark"/> に写す。 印は「勝利後」より前に書く。</summary>
        private static EventEffect ParseSingleEffect(string t)
        {
            int mark = 0;
            if (t.StartsWith(EventEffectRoles.ShowMark, StringComparison.Ordinal)) { mark = 1; t = t.Substring(EventEffectRoles.ShowMark.Length).Trim(); }
            else if (t.StartsWith(EventEffectRoles.HideMark, StringComparison.Ordinal)) { mark = -1; t = t.Substring(EventEffectRoles.HideMark.Length).Trim(); }
            var e = ParseSingleEffectBody(t);
            if (e != null) e.costMark = mark;
            return e;
        }

        private static EventEffect ParseSingleEffectBody(string t)
        {
            bool postCombat = false;
            if (t.StartsWith("勝利後"))
            {
                postCombat = true;
                t = t.Substring(3).Trim();
            }

            // レア表記は無視（パッシブアイテム獲得として扱う）
            t = rareLead.Replace(t, "");

            Match m;

            if (t == "なし") return null;
            if (t == "HP全回復") return Eff(EventEffectType.HpFullHeal, postCombat: postCombat);
            if (t == "防具の耐久値減少") return Eff(EventEffectType.ArmorDurabilityLoss, postCombat: postCombat);
            if (t == "戦闘に突入") return Eff(EventEffectType.EnterCombat, postCombat: postCombat);
            if (t == "エリートとの戦闘に突入") return Eff(EventEffectType.EnterEliteCombat, postCombat: postCombat);
            if (t == "ランダムなイベント発生") return Eff(EventEffectType.RandomEvent, postCombat: postCombat);
            if (t == "サーカス引渡し") return Eff(EventEffectType.CircusHandover, postCombat: postCombat);
            if (t == "パッシブアイテム獲得" || t == "パッシブアイテムを獲得")
                return Eff(EventEffectType.GainPassiveItem, postCombat: postCombat);
            if (t == "消費アイテム獲得" || t == "消費アイテムを獲得")
                return Eff(EventEffectType.GainConsumableItem, postCombat: postCombat);
            if (t == "アイテム獲得" || t == "アイテムを獲得")
                return Eff(EventEffectType.GainPassiveItem, postCombat: postCombat);

            m = hpDelta.Match(t);    if (m.Success) return Eff(EventEffectType.HpDelta, amount: SignedInt(m, 1, 2), postCombat: postCombat);
            m = hpSet.Match(t);      if (m.Success) return Eff(EventEffectType.HpSetTo, amount: int.Parse(m.Groups[1].Value), postCombat: postCombat);
            if (hpHalve.IsMatch(t))  return Eff(EventEffectType.HpHalve, postCombat: postCombat);
            m = maxHp.Match(t);      if (m.Success) return Eff(EventEffectType.MaxHpDelta, amount: SignedInt(m, 1, 2), postCombat: postCombat);
            m = gold.Match(t);       if (m.Success) return Eff(EventEffectType.GoldDelta, amount: SignedInt(m, 1, 2), postCombat: postCombat);
            m = hunger.Match(t);     if (m.Success) return Eff(EventEffectType.HungerDelta, amount: SignedInt(m, 1, 2), postCombat: postCombat);
            m = provision.Match(t);       if (m.Success) return Eff(EventEffectType.ProvisionDelta, amount: SignedInt(m, 1, 2), postCombat: postCombat);
            m = material.Match(t);   if (m.Success) return Eff(EventEffectType.MaterialDelta, amount: SignedInt(m, 1, 2), postCombat: postCombat);
            m = turns.Match(t);      if (m.Success) return Eff(EventEffectType.TurnsPass, amount: int.Parse(m.Groups[1].Value), postCombat: postCombat);
            m = tBuff.Match(t);      if (m.Success) return Eff(EventEffectType.TimedBuff, param: m.Groups[1].Value, postCombat: postCombat);
            m = tDebuff.Match(t);    if (m.Success) return Eff(EventEffectType.TimedDebuff, param: m.Groups[1].Value, postCombat: postCombat);
            m = pDebuff.Match(t);    if (m.Success) return Eff(EventEffectType.PermanentDebuff, param: m.Groups[1].Value, postCombat: postCombat);
            m = passiveNamed.Match(t); if (m.Success) return Eff(EventEffectType.GainPassiveItem, param: m.Groups[1].Value, postCombat: postCombat);
            m = consumNamed.Match(t);  if (m.Success) return Eff(EventEffectType.GainConsumableItem, param: m.Groups[1].Value, postCombat: postCombat);
            m = itemNamed.Match(t);    if (m.Success) return Eff(EventEffectType.GainSpecificItem, param: m.Groups[1].Value, postCombat: postCombat);
            m = obsCopy.Match(t);      if (m.Success) return Eff(EventEffectType.ObservatoryTakeCopy, postCombat: postCombat);
            m = vescaClock.Match(t);   if (m.Success) return Eff(EventEffectType.VescaClockTake, postCombat: postCombat);
            m = gainTruth.Match(t);    if (m.Success) return Eff(EventEffectType.GainTruth, postCombat: postCombat);
            m = flagGain.Match(t);     if (m.Success) return Eff(EventEffectType.GainFlag, param: m.Groups[1].Value, postCombat: postCombat);
            m = flagDiscard.Match(t);  if (m.Success) return Eff(EventEffectType.DiscardFlag, param: m.Groups[1].Value, postCombat: postCombat);
            m = passiveDiscard.Match(t); if (m.Success) return Eff(EventEffectType.DiscardPassiveItem, param: m.Groups[1].Value, postCombat: postCombat);

            // 2026-11-12: 報酬を多様にする汎用の動詞
            if (t == "補給の場所が分かる") return Eff(EventEffectType.RevealSupplies, postCombat: postCombat);
            if (t == "追跡者を撒く")       return Eff(EventEffectType.ShakeOffPursuer, postCombat: postCombat);
            if (t == "パッシブを差し出して替える") return Eff(EventEffectType.TradePassive, postCombat: postCombat);
            if (t == "武器を鍛える")       return Eff(EventEffectType.ForgeWeapon, postCombat: postCombat);
            if (t == "賽を提示して交換")   return Eff(EventEffectType.OfferDieSwap, postCombat: postCombat);
            m = offerAxis.Match(t);    if (m.Success) return Eff(EventEffectType.OfferAxisPassives, amount: int.Parse(m.Groups[1].Value), postCombat: postCombat);
            if (t == "山札から端子を抜く") return Eff(EventEffectType.RemoveTerminal, postCombat: postCombat);
            m = offerTerm.Match(t);    if (m.Success) return Eff(EventEffectType.OfferTerminals, param: m.Groups[1].Success ? EventEffectRoles.RareTerminal : null, amount: int.Parse(m.Groups[2].Value), postCombat: postCombat);
            m = revealMap.Match(t);    if (m.Success) return Eff(EventEffectType.RevealMap, amount: int.Parse(m.Groups[1].Value), postCombat: postCombat);
            m = revealEnc.Match(t);    if (m.Success) return Eff(EventEffectType.RevealEncounters, amount: int.Parse(m.Groups[1].Value), postCombat: postCombat);
            m = pushFoe.Match(t);      if (m.Success) return Eff(EventEffectType.PushPursuer, amount: int.Parse(m.Groups[1].Value), postCombat: postCombat);
            m = pullFoe.Match(t);      if (m.Success) return Eff(EventEffectType.PullPursuer, amount: int.Parse(m.Groups[1].Value), postCombat: postCombat);
            m = shortcut.Match(t);     if (m.Success) return Eff(EventEffectType.Shortcut, amount: int.Parse(m.Groups[1].Value), postCombat: postCombat);
            m = frontAway.Match(t);    if (m.Success) return Eff(EventEffectType.ShiftFront, amount: -int.Parse(m.Groups[1].Value), postCombat: postCombat);
            m = frontNear.Match(t);    if (m.Success) return Eff(EventEffectType.ShiftFront, amount: int.Parse(m.Groups[1].Value), postCombat: postCombat);
            m = offerPassive.Match(t); if (m.Success) return Eff(EventEffectType.OfferPassives, amount: int.Parse(m.Groups[1].Value), postCombat: postCombat);
            m = nextShop.Match(t);     if (m.Success) return Eff(EventEffectType.NextShopDiscount, amount: int.Parse(m.Groups[1].Value), postCombat: postCombat);
            m = nextRest.Match(t);     if (m.Success) return Eff(EventEffectType.NextRestBonus, amount: int.Parse(m.Groups[1].Value), postCombat: postCombat);

            // 未知の表現はログのみ。フレーバー的な記述はスキップ。
            Debug.LogWarning($"[EventParser] 未認識の効果: '{t}'");
            return null;
        }

        private static int SignedInt(Match m, int signGroup, int numGroup)
        {
            int n = int.Parse(m.Groups[numGroup].Value);
            return m.Groups[signGroup].Value == "-" ? -n : n;
        }

        private static EventEffect Eff(EventEffectType type, string param = null, int amount = 0, bool postCombat = false)
        {
            return new EventEffect { type = type, param = param, amount = amount, postCombat = postCombat };
        }
    }
}
