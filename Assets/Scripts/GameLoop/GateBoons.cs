using UnityEngine;
using ItemSystem;
using ItemSystem.PassiveSkills;

namespace GameLoop
{
    /// <summary>5層 (深さ 7) ボス直前の〈門〉で代償を捧げたときに得られる決戦調律バフの<b>数値と符号化の正本</b> (2026-12-02)。
    ///
    /// <para>欠陥側の正本は <see cref="GateFlaws"/>。 こちらは「代償を払った側」が得るヴェスカ 4 連戦用の追い風を扱う。
    /// ②起動の軸別バフはすべて<b>その軸固有のメカニズム依存</b>で設計されており、 使わない他軸の LEGENDARY を
    /// 薪として 1 個だけ抱えて焼いても出力は 0 (または極小) になり、 本業のビルドが 1 個差し出した時だけ爆発する。</para>
    ///
    /// <para>すべての数値参照は<b>ヒープ配列を読まない純スカラ関数</b>としても公開してあり、
    /// C# 本体と GPU カーネル (ILGPU PTX) が<b>文字通り同じメソッド</b>を直接呼ぶため定数乖離が起きない。</para></summary>
    public static class GateBoons
    {
        // ── ② 秘宝の軸区分 (4 bit: 0 = 焚いていない, 1..10 = 8軸 + 金 + 軸なし) ──
        public const int KindNone    = 0;
        public const int KindCrit    = 1;   // 会心 [心眼]
        public const int KindBleed   = 2;   // 出血 [血晶]
        public const int KindPoison  = 3;   // 毒   [瘴気]
        public const int KindHeat    = 4;   // 臨界 [炉温]
        public const int KindCharge  = 5;   // 充電 [電流]
        public const int KindShield  = 6;   // シールド [堅牢]
        public const int KindDeck    = 7;   // 山札 [采配]
        public const int KindRole    = 8;   // 役   [賽目]
        public const int KindGold    = 9;   // 金   (枠外)
        public const int KindNeutral = 10;  // 軸なし・余り武器 (枠外)
        public const int KindCount   = 11;

        // ── ① 外縁の再構成 (最大HP −35% → 基礎攻撃 +Max(3, Floor(削った最大HP × 15%))・2026-12-06 v4c 門血ジレンマ較正) ──
        public const int BloodMinAtkBonus = 3;
        public static int CalcBloodDemand(int maxHp) => maxHp <= 0 ? 1 : (maxHp * 7 + 19) / 20;   // Ceil(maxHp * 0.35)
        public static int CalcBloodAtkBonus(int demand)
        {
            if (demand <= 0) return 0;
            int v = demand * 3 / 20;   // Floor(demand * 0.15)
            return v < BloodMinAtkBonus ? BloodMinAtkBonus : (v > 63 ? 63 : v);
        }

        // ── ③ 転移 (残り所持ゴールド全額投入・最低 60G・効果換算上限 300G・Batch B 50% 較正) ──
        public const int TransferMinGold   = 60;
        public const int TransferCapGold   = 300;
        public const int TransferMaxShield = 20;
        public const int TransferMaxCharge = 5;

        public static int CalcTransferShield(int coins)
        {
            if (coins < TransferMinGold) return 0;
            int g = coins > TransferCapGold ? TransferCapGold : coins;
            return (g * TransferMaxShield + TransferCapGold / 2) / TransferCapGold;   // 60G→4, 150G→10, 300G→20
        }

        public static int CalcTransferCharge(int coins)
        {
            if (coins < TransferMinGold) return 0;
            int g = coins > TransferCapGold ? TransferCapGold : coins;
            return (g * TransferMaxCharge + TransferCapGold / 2) / TransferCapGold;   // 60G→1, 150G→3, 300G→5
        }

        // ── ② 起動: 純スカラ数値関数 (ILGPU カーネルから直接呼べる・0=BRONZE, 1=SILVER, 2=GOLD, 3=LEGENDARY) ──
        public const int ChargeStepSize = 5;
        public const int ChargeMaxSteps = 8;
        public const int ShieldStepSize = 6;
        public const int RoleMaxStacks  = 10;
        public const int GoldMaxRelics  = 4;

        public static float CritRatePerRenki(int t) => t == 0 ? 0.015f : t == 1 ? 0.025f : t == 2 ? 0.04f : 0.06f;
        public static float CritMultPerRenkiOf(int t) => t == 0 ? 0.03f : t == 1 ? 0.05f : t == 2 ? 0.08f : 0.12f;
        public static int BleedDotPct(int t)        => t == 0 ? 35 : t == 1 ? 65 : t == 2 ? 100 : 150;
        public static int BleedAdd(int t)           => t == 0 ? 1 : t == 1 ? 2 : t == 2 ? 3 : 5;
        public static int PoisonKeepPct(int t)      => t == 0 ? 30 : t == 1 ? 50 : t == 2 ? 75 : 100;
        public static int PoisonDmgPct(int t)       => t == 0 ? 20 : t == 1 ? 35 : t == 2 ? 55 : 85;
        public static int HeatBurstPct(int t)       => t == 0 ? 30 : t == 1 ? 55 : t == 2 ? 90 : 140;
        public static int HeatRefund(int t)         => t == 0 ? 4 : t == 1 ? 7 : t == 2 ? 10 : 15;
        public static int ChargeOutPct(int t)       => t == 0 ? 3 : t == 1 ? 5 : t == 2 ? 8 : 12;
        public static int ChargeShieldPct(int t)    => t == 0 ? 20 : t == 1 ? 30 : t == 2 ? 40 : 50;
        public static int ShieldGainPct(int t)      => t == 0 ? 20 : t == 1 ? 35 : t == 2 ? 55 : 80;
        public static int ShieldKeepPct(int t)      => t == 0 ? 8 : t == 1 ? 14 : t == 2 ? 22 : 30;
        public static int ShieldAtkStep(int t)      => t == 0 ? 1 : t == 1 ? 2 : t == 2 ? 3 : 5;
        public static int DeckPermAdd(int t)        => t == 0 ? 1 : t == 1 ? 2 : t == 2 ? 3 : 5;
        public static int DeckCycleDmg(int t)       => t == 0 ? 6 : t == 1 ? 11 : t == 2 ? 18 : 28;
        public static int RoleOutPct(int t)         => t == 0 ? 3 : t == 1 ? 5 : t == 2 ? 8 : 12;
        public static int RoleFreeReroll(int t)     => t <= 1 ? 1 : 2;
        public static int GoldOutPct(int t)         => t == 0 ? 4 : t == 1 ? 7 : t == 2 ? 11 : 16;
        public static int GoldDef(int t)            => t <= 1 ? 1 : t == 2 ? 2 : 3;
        public static int NeutralAtkOf(int t)       => t == 0 ? 2 : t == 1 ? 4 : t == 2 ? 6 : 9;
        public static int NeutralDefOf(int t)       => t == 0 ? 1 : t == 1 ? 2 : t == 2 ? 3 : 5;

        // C# 配列互換 (UI 等が添字で読む場合)
        public static readonly float[] CritRatePerRenki01   = { 0.015f, 0.025f, 0.04f, 0.06f };
        public static readonly float[] CritMultPerRenki     = { 0.03f, 0.05f, 0.08f, 0.12f };
        public static readonly int[]   BleedDotBonusPct     = { 35, 65, 100, 150 };
        public static readonly int[]   BleedAddWhenBleeding = { 1, 2, 3, 5 };
        public static readonly int[]   PoisonStageKeepPct   = { 30, 50, 75, 100 };
        public static readonly int[]   PoisonDmgBonusPct    = { 20, 35, 55, 85 };
        public static readonly int[]   HeatBurstBonusPct    = { 30, 55, 90, 140 };
        public static readonly int[]   HeatBurstRefund      = { 4, 7, 10, 15 };
        public static readonly int[]   ChargeOutPerStepPct  = { 3, 5, 8, 12 };
        public static readonly int[]   ChargeTurnShieldPct  = { 20, 30, 40, 50 };
        public static readonly int[]   ShieldGainBonusPct   = { 20, 35, 55, 80 };
        public static readonly int[]   ShieldKeepBonusPct   = { 8, 14, 22, 30 };
        public static readonly int[]   ShieldAtkPerStep     = { 1, 2, 3, 5 };
        public static readonly int[]   DeckPermAtkBlk       = { 1, 2, 3, 5 };
        public static readonly int[]   DeckCycleTrueDmg     = { 6, 11, 18, 28 };
        public static readonly int[]   RoleOutPerCountPct   = { 3, 5, 8, 12 };
        public static readonly int[]   RoleStreakFreeReroll = { 1, 1, 2, 2 };
        public static readonly int[]   GoldOutPerRelicPct   = { 4, 7, 11, 16 };
        public static readonly int[]   GoldDefPerRelic      = { 1, 1, 2, 3 };
        public static readonly int[]   NeutralAtk           = { 2, 4, 6, 9 };
        public static readonly int[]   NeutralDef           = { 1, 2, 3, 5 };

        // ── パック・展開 (CPU / GPU 共通のビット演算) ──
        public static int Pack(int bloodAtk, int relicKind, int relicTier, int stageShield, int stageCharge)
        {
            int ba = bloodAtk < 0 ? 0 : (bloodAtk > 63 ? 63 : bloodAtk);
            int rk = relicKind < 0 || relicKind >= KindCount ? 0 : relicKind;
            int rt = rk == 0 ? 0 : (relicTier < 0 ? 0 : (relicTier > 3 ? 3 : relicTier));
            int ss = stageShield < 0 ? 0 : (stageShield > 63 ? 63 : stageShield);
            int sc = stageCharge < 0 ? 0 : (stageCharge > 15 ? 15 : stageCharge);
            return ba | (rk << 6) | (rt << 10) | (ss << 12) | (sc << 18);
        }

        public static int BloodAtk(int boon)    => boon & 63;
        public static int RelicKind(int boon)   => (boon >> 6) & 15;
        public static int RelicTier(int boon)   => (boon >> 10) & 3;
        public static int StageShield(int boon) => (boon >> 12) & 63;
        public static int StageCharge(int boon) => (boon >> 18) & 15;

        public static int WithBlood(int boon, int bloodAtk)
            => Pack(bloodAtk, RelicKind(boon), RelicTier(boon), StageShield(boon), StageCharge(boon));

        public static int WithRelic(int boon, int relicKind, int relicTier)
            => Pack(BloodAtk(boon), relicKind, relicTier, StageShield(boon), StageCharge(boon));

        public static int WithTransfer(int boon, int stageShield, int stageCharge)
            => Pack(BloodAtk(boon), RelicKind(boon), RelicTier(boon), stageShield, stageCharge);

        // ── アイテム定義 → (RelicKind, RelicTier) 変換 ──
        public static int AxisToKind(string axis)
        {
            if (string.IsNullOrEmpty(axis)) return KindNeutral;
            switch (axis)
            {
                case AxisRules.Crit:   return KindCrit;
                case AxisRules.Bleed:  return KindBleed;
                case AxisRules.Poison: return KindPoison;
                case AxisRules.Heat:   return KindHeat;
                case AxisRules.Charge: return KindCharge;
                case AxisRules.Shield: return KindShield;
                case AxisRules.Deck:   return KindDeck;
                case AxisRules.Role:   return KindRole;
                case AxisRules.Gold:   return KindGold;
                default:               return KindNeutral;
            }
        }

        public static int RarityToTier(ItemRarity r)
        {
            int t = (int)r;
            return t < 0 ? 0 : (t > 3 ? 3 : t);
        }

        public static void ResolveItem(string itemId, out int kind, out int tier)
        {
            kind = KindNeutral; tier = 0;
            if (string.IsNullOrEmpty(itemId)) return;
            var it = ItemDatabase.Instance?.GetItem(itemId);
            if (it == null) return;
            kind = AxisToKind(it.axis);
            tier = RarityToTier(it.rarity);
        }

        // ── UI・ログ表示文字列 ──
        public static string KindLabel(int kind) => kind switch
        {
            KindCrit    => "会心",
            KindBleed   => "出血",
            KindPoison  => "毒",
            KindHeat    => "臨界",
            KindCharge  => "充電",
            KindShield  => "堅牢",
            KindDeck    => "采配",
            KindRole    => "賽目",
            KindGold    => "黄金",
            KindNeutral => "汎用",
            _           => "なし",
        };

        public static string TierLabel(int tier) => tier switch
        {
            0 => "銅", 1 => "銀", 2 => "金", _ => "虹",
        };

        public static string DescribeRelicBoon(int kind, int tier)
        {
            int t = tier < 0 ? 0 : (tier > 3 ? 3 : tier);
            switch (kind)
            {
                case KindCrit:
                    return $"【練気】1につき会心率+{CritRatePerRenki(t) * 100f:0.#}%・倍率+{CritMultPerRenkiOf(t):0.00}";
                case KindBleed:
                    return $"出血ダメージ+{BleedDotPct(t)}%・出血中の敵へ出血付与+{BleedAdd(t)}";
                case KindPoison:
                    return $"形態移行で毒{PoisonKeepPct(t)}%維持・毒と【劇症】ダメージ+{PoisonDmgPct(t)}%";
                case KindHeat:
                    return $"【爆発】ダメージ+{HeatBurstPct(t)}%・【爆発】ごと臨界+{HeatRefund(t)}";
                case KindCharge:
                    return $"充電5ごと与ダメ+{ChargeOutPct(t)}%(最大8段)・毎T充電の{ChargeShieldPct(t)}%シールド";
                case KindShield:
                    return $"シールド獲得+{ShieldGainPct(t)}%・維持率+{ShieldKeepPct(t)}%・シールド6ごと基礎攻撃+{ShieldAtkStep(t)}";
                case KindDeck:
                    return $"常設1枚ごと攻防+{DeckPermAdd(t)}＆停止1枚無効・使い捨て/切り直しで{DeckCycleDmg(t)}ダメ";
                case KindRole:
                    return $"役成立時 累計役数×+{RoleOutPct(t)}%与ダメ・大役/連成立で無料振り直し+{RoleFreeReroll(t)}";
                case KindGold:
                    return $"残りの[金]秘宝1つにつき与ダメ+{GoldOutPct(t)}%・防御+{GoldDef(t)}(最大4個)";
                case KindNeutral:
                    return $"基礎攻撃+{NeutralAtkOf(t)}・防御+{NeutralDefOf(t)}";
                default:
                    return "なし";
            }
        }

        public static string DescribeAll(int boon)
        {
            if (boon == 0) return "なし";
            var sb = new System.Text.StringBuilder();
            int ba = BloodAtk(boon);
            if (ba > 0) sb.Append($"基礎攻撃+{ba}");
            int rk = RelicKind(boon), rt = RelicTier(boon);
            if (rk != KindNone)
            {
                if (sb.Length > 0) sb.Append(" / ");
                sb.Append(DescribeRelicBoon(rk, rt));
            }
            int ss = StageShield(boon), sc = StageCharge(boon);
            if (ss > 0 || sc > 0)
            {
                if (sb.Length > 0) sb.Append(" / ");
                sb.Append($"各段シールド+{ss}・充電+{sc}");
            }
            return sb.ToString();
        }

        // ── BOT のビルド別最適判断 (C# AutoRunner と GPU RunFlow が 100% 同じ整数式・ヒープ参照ゼロで共有) ──
        public const string GoldSwordId = "溶金の領主剣";
        public const string LuckyCoinId = "幸運の硬貨";

        /// <summary>ヴェスカ戦 (嵐なし・追跡者なし・以降の店なし) で戦闘効果を持たない道中専用の秘宝か。</summary>
        public static readonly System.Collections.Generic.HashSet<string> DeadInVescaIds =
            new System.Collections.Generic.HashSet<string>
        {
            "黄金色の封蝋", "目利きの紹介状", "合札", "銭皿", "爆破祭の小切手", "戦果の天秤", "黄金の通行手形",
            "嵐読みの風見鶏", "油布の靴", "気圧計のペンダント", "防嵐の天幕", "夜目の指輪", "補給商の割符", "渡り鳥の羅盤", "追っ手殺しの刃",
        };

        public static bool IsDeadInVesca(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            if (DeadInVescaIds.Contains(id)) return true;
            var it = ItemDatabase.Instance?.GetItem(id);
            return it != null && it.category == ItemCategory.Weapon;
        }

        public static int BotRankedBase(int t)  => t == 0 ? 12 : t == 1 ? 20 : t == 2 ? 31 : 45;
        public static int BotGoldPer(int t)     => t == 0 ? 7 : t == 1 ? 11 : t == 2 ? 18 : 26;
        public static int BotNeutralBase(int t) => t == 0 ? 8 : t == 1 ? 14 : t == 2 ? 21 : 30;
        public static int BotCombatLossOf(int t)=> t == 0 ? 14 : t == 1 ? 26 : t == 2 ? 46 : 82;
        public static int BotDepthLossOf(int t) => t == 0 ? 5 : t == 1 ? 8 : t == 2 ? 13 : 20;

        public static bool BotShouldPayBlood(int php, int pmax, int lastStand,
                                             int cCrit, int cBleed, int cPoison, int cHeat, int cCharge, int cShield, int cDeck, int cRole)
        {
            if (lastStand != 0) return false;
            int demand = CalcBloodDemand(pmax);
            int afterMax = pmax - demand;
            if (afterMax < 1) return false;
            int afterHp = php < afterMax ? php : afterMax;
            if (afterHp < 48) return false;
            int direct = cCrit + cRole + cDeck + cCharge;
            int dotTank = cBleed + cPoison + cHeat + cShield;
            if (dotTank >= direct + 3 && direct < 4) return false;
            return true;
        }

        public static int BotIgnitionFlawPenalty(int cCrit, int cBleed, int cPoison, int cShield, int cRole)
        {
            // Batch B: 〈不完全な起動〉欠陥廃止により、秘宝を焚かない罰は 0。
            return 0;
        }

        public static int BotScoreRelicCandidate(int rk, int rt, bool deadInVesca, bool luckyWithoutSword, int axisCountBefore)
        {
            int t = rt < 0 ? 0 : (rt > 3 ? 3 : rt);
            int rem = axisCountBefore - 1;
            if (rem < 0) rem = 0;

            int gain = 0;
            if (rk >= KindCrit && rk <= KindRole)
            {
                if (rem > 0)
                {
                    int scale = rem < 6 ? rem : 6;
                    gain = BotRankedBase(t) * (2 + scale) / 2;
                }
            }
            else if (rk == KindGold)
            {
                int rg = rem < GoldMaxRelics ? rem : GoldMaxRelics;
                gain = rg * BotGoldPer(t);
            }
            else if (rk == KindNeutral)
            {
                gain = BotNeutralBase(t);
            }

            bool dead = deadInVesca || luckyWithoutSword;
            int loss;
            if (dead)
            {
                loss = (rk >= KindCrit && rk <= KindRole && rem >= 2) ? 6 : 0;
            }
            else
            {
                loss = BotCombatLossOf(t) + ((rk >= KindCrit && rk <= KindRole && rem >= 2) ? BotDepthLossOf(t) : 0);
            }
            return gain - loss;
        }

        public static bool BotShouldPayTransfer(int coins, int lastStand, bool ownsGoldSword)
        {
            if (lastStand != 0 || coins < TransferMinGold) return false;
            if (ownsGoldSword && coins >= 150) return false;
            return true;
        }

        // ── RunState ラッパー (C# AutoRunner が呼ぶ) ──
        public static void CountAxesForBot(RunState run, int[] counts, out bool ownsGoldSword)
        {
            System.Array.Clear(counts, 0, KindCount);
            ownsGoldSword = false;
            var owned = run?.ownedPassiveItems;
            if (owned == null) return;
            var db = ItemDatabase.Instance;
            for (int i = 0; i < owned.Count; i++)
            {
                string id = owned[i];
                if (string.IsNullOrEmpty(id)) continue;
                if (id == GoldSwordId) ownsGoldSword = true;
                var it = db?.GetItem(id);
                if (it == null) continue;
                int k = AxisToKind(it.axis);
                if (k >= KindCrit && k <= KindGold) counts[k]++;
            }
        }

        public static bool BotDecideBlood(RunState run)
        {
            if (run == null) return false;
            var c = new int[KindCount];
            CountAxesForBot(run, c, out _);
            return BotShouldPayBlood(run.playerHP, run.playerMaxHP, run.lastStandActive ? 1 : 0,
                c[KindCrit], c[KindBleed], c[KindPoison], c[KindHeat], c[KindCharge], c[KindShield], c[KindDeck], c[KindRole]);
        }

        public static int BotDecideRelicIndex(RunState run)
        {
            if (run == null || run.lastStandActive || run.ownedPassiveItems == null) return -1;
            var c = new int[KindCount];
            CountAxesForBot(run, c, out bool ownsSword);
            int flawPen = BotIgnitionFlawPenalty(c[KindCrit], c[KindBleed], c[KindPoison], c[KindShield], c[KindRole]);
            int bestIdx = -1;
            int bestScore = -flawPen;
            var owned = run.ownedPassiveItems;
            for (int i = 0; i < owned.Count; i++)
            {
                string id = owned[i];
                if (string.IsNullOrEmpty(id) || id == run.equippedWeaponId || !ItemIds.CanOfferAtGate(id)) continue;
                ResolveItem(id, out int rk, out int rt);
                bool dead = IsDeadInVesca(id);
                bool luckyNoSword = (id == LuckyCoinId && !ownsSword);
                int before = (rk >= KindCrit && rk <= KindGold) ? c[rk] : 0;
                int sc = BotScoreRelicCandidate(rk, rt, dead, luckyNoSword, before);
                if (sc > bestScore)
                {
                    bestScore = sc;
                    bestIdx = i;
                }
            }
            return bestIdx;
        }

        public static bool BotDecideTransfer(RunState run)
        {
            if (run == null) return false;
            var c = new int[KindCount];
            CountAxesForBot(run, c, out bool ownsSword);
            return BotShouldPayTransfer(run.coins, run.lastStandActive ? 1 : 0, ownsSword);
        }
    }
}
