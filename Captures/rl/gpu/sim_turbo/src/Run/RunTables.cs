// 段取り 5 (流れ A): 戦闘の外のデータ表 RunTables (起動時に本物の DB / MetaBoard / FloorModifier から自動生成)。
using System;
using System.Collections.Generic;
using GameLoop;
using ItemSystem;
using ItemSystem.PassiveSkills;
using ItemSystem.Shop;
using CombatSystem;
using MapSystem;
using MapSystem.FreeMove;
using MetaProgression;

namespace GpuSim
{
    public static class RTI
    {
        // ── ヘッダ (0..127) ──
        public const int MB_Hp                  = 0;
        public const int MB_Gold                = 1;
        public const int MB_SaleSlots           = 2;
        public const int MB_SkipCashPct         = 3;
        public const int MB_FarmOffer           = 4;
        public const int MB_RestHealPct         = 5;
        public const int MB_OutpostSupplyPct    = 6;
        public const int MB_Vision              = 7;
        public const int MB_MaterialCutPct      = 8;
        public const int MB_LockHp              = 9;
        public const int MB_EliteUpgradePct     = 10;
        public const int MB_EliteGoldPct        = 11;
        public const int MB_StartPickCount      = 12;
        public const int MB_HasTacticKnife      = 13;
        public const int MB_FirstShopRemFree    = 14;
        public const int MB_AxisRerollDiscount  = 15;
        public const int MB_VaultBank           = 16;
        public const int MB_Sale99              = 17;
        public const int MB_SparkAxisId         = 18;
        public const int MB_HasValor            = 19;
        public const int MB_ProvisionCapBonus   = 20;

        public const int C_BaseStartHp          = 24;
        public const int C_StartingCoins        = 25;
        public const int C_ProvisionBaseMax     = 26;
        public const int C_PulselessStart       = 27;
        public const int C_RewardOutpost        = 28;
        public const int C_RewardBattle         = 29;
        public const int C_RewardElite          = 30;
        public const int C_RewardBoss           = 31;
        public const int C_MinDeckSize          = 32;
        public const int C_RoadMoneyGold        = 33;
        public const int C_TacticPoolTotalWBits = 34;

        public const int ID_GoldWax             = 40;
        public const int ID_GoldScale           = 41;
        public const int ID_GoldCoinDish        = 42;
        public const int ID_TrialTossToken      = 43;
        public const int ID_MacroReceipt        = 44;
        public const int ID_MacroAbacus         = 45;
        public const int ID_MacroPass           = 46;
        public const int ID_MacroLetter         = 47;
        public const int ID_LinkSampleBox       = 48;
        public const int ID_GoldenKingSword     = 49;
        public const int ID_HeavenlyCraft       = 50;
        public const int ID_NavSupplyTally      = 51;
        public const int ID_NavNightRing        = 52;
        public const int ID_MacroAppraisal      = 53;
        public const int ID_MacroLedger         = 54;
        public const int ID_StartingDie         = 55;
        public const int ID_CursedDie           = 56;
        public const int ID_SwordDanceFinale    = 57;
        public const int ID_Dance0              = 58;
        public const int ID_Dance1              = 59;
        public const int ID_Dance2              = 60;
        public const int ID_Dance3              = 61;
        public const int ID_YokyoCrown          = 62;
        public const int ID_NavMapSketch        = 64;
        public const int ID_NavMirrorCharm      = 65;
        public const int ID_NavBirdCompass      = 66;
        public const int ID_NavOutpostFlag      = 67;
        public const int ID_NavOiledBoots       = 68;
        public const int ID_NavFleetCharm       = 69;
        public const int ID_NavHunterBlade      = 70;
        public const int ID_StormTent           = 71;
        public const int ID_StormVane           = 72;
        public const int ID_LureCons            = 73;
        public const int ID_OldLetterCons       = 74;
        public const int ID_YokyoBell           = 75;
        public const int ID_LuckyCoin           = 76;
        public const int ID_Appraiser           = 77;
        public const int ID_GravestoneDie       = 78;

        public const int N_Items                = 80;   // パッシブ + 武器の総数 (ID は 1..N_Items)
        public const int N_Cons                 = 81;   // 消耗品の総数 (ID は 0..N_Cons-1)
        public const int N_Dice                 = 82;   // 賽の総数 (ID は 0..N_Dice-1)
        public const int N_Terms                = 83;   // 端子の総数 (ID は 0..N_Terms-1)
        public const int N_StartDeck            = 84;
        public const int N_TacticPool           = 85;
        public const int N_SilverTacticPool     = 86;
        public const int N_SaleTiers            = 87;

        public const int O_ClassStarter         = 90;   // 4 × 2 (weaponId, consId)
        public const int O_FloorMod             = 91;   // 9 × 4 (depth 0..8)
        public const int O_StartDeck            = 92;   // N_StartDeck 個の termId
        public const int O_Items                = 93;   // (N_Items + 1) × ItemStride
        public const int O_Cons                 = 94;   // N_Cons × ConsStride
        public const int O_Dice                 = 95;   // N_Dice × DieStride
        public const int O_Terms                = 96;   // N_Terms × TermStride
        public const int O_TacticPool           = 97;   // N_TacticPool 個の consId
        public const int O_SilverTacticPool     = 98;   // N_SilverTacticPool 個の consId
        public const int O_ConsByFamTier        = 99;   // 3 × 4 (fam: 0=heal,1=shield,2=power; tier: 1..4)
        public const int O_SaleTiers            = 100;  // N_SaleTiers × 2 (pct, weight)
        public const int O_TacticWeights        = 101;  // N_TacticPool 個の float bits
        public const int O_ProgPriceMul         = 102;  // 6 個の float bits (currentFloor 0..5)
        public const int O_Bot                  = 103;  // F: BOT の定数 (BotK の並び・float は bits)
        public const int ID_TermCharge          = 104;  // F: 端子の基本 3 種 (PruneTarget の順: 充電 → 攻撃 → 防御)
        public const int ID_TermAttack          = 105;
        public const int ID_TermBlock           = 106;

        public const int HeaderSize             = 128;

        // ── ストライドとオフセット ──
        public const int ItemStride = 12;
        public const int IF_Cat = 0, IF_Rarity = 1, IF_Axis = 2, IF_Price = 3, IF_Flags = 4, IF_WpnTier = 5, IF_NextWpn = 6, IF_WpnFam = 7;
        public const int IF_BuyMin = 8, IF_BuyMax = 9, IF_SellMin = 10, IF_SellMax = 11;
        public const int FlagAllowed = 1, FlagGate = 2, FlagTrade = 4, FlagLost = 8, FlagDance = 16, FlagProgWpn = 32, FlagYokyo = 64, FlagShopWpn = 128, FlagDeadVesca = 256;

        public const int ConsStride = 8;
        public const int CF_Rarity = 0, CF_Price = 1, CF_Flags = 2, CF_Fam = 3, CF_Tier = 4, CF_BuyMin = 5, CF_BuyMax = 6;
        public const int CFlagTactic = 1, CFlagAllowed = 2, CFlagHeal = 4;

        public const int DieStride = 6;
        public const int DF_Rarity = 0, DF_Price = 1, DF_Flags = 2, DF_BuyMin = 3, DF_BuyMax = 4;
        public const int DFlagAllowed = 1, DFlagStart = 2;

        public const int TermStride = 4;
        public const int TF_Flags = 0, TF_Axis = 1, TF_UpId = 2, TF_Score = 3;   // TF_Score = F: 端子の報酬の素の点 (RewardBaseScore の軸なしの値・float の bits)
        public const int TFlagBasic = 1, TFlagUpgraded = 2, TFlagRare = 4, TFlagDisp = 8, TFlagAtk = 16, TFlagCanUp = 32, TFlagBlk = 64, TFlagCharge = 128, TFlagRetired = 256;

        public const int FloorModStride = 4;
        public const int FM_MaxHpFlat = 0, FM_MaxHpBonus = 1, FM_RestHealBits = 2, FM_ShopPriceBits = 3;

        public const int AxisNone = 0, AxisGold = 9;
    }

    public static class RunTables
    {
        public static int[] RT;
        public static ulong[] RKTable;

        public static readonly Dictionary<string, int> ItemIdByName = new Dictionary<string, int>();
        public static string[] NameByItemId;
        public static readonly Dictionary<string, int> ConsIdByName = new Dictionary<string, int>();
        public static string[] NameByConsId;
        public static readonly Dictionary<string, int> DieIdByName = new Dictionary<string, int>();
        public static string[] NameByDieId;
        public static readonly Dictionary<string, int> TermIdByName = new Dictionary<string, int>();
        public static string[] NameByTermId;
        public static readonly Dictionary<string, int> FlagIdByName = new Dictionary<string, int>();
        public static readonly List<string> NameByFlagId = new List<string>();
        public static readonly Dictionary<string, int> BuffIdByName = new Dictionary<string, int>();
        public static readonly List<string> NameByBuffId = new List<string>();
        public static readonly Dictionary<string, int> DebuffIdByName = new Dictionary<string, int>();
        public static readonly List<string> NameByDebuffId = new List<string>();
        public static readonly Dictionary<string, int> AxisIdByName = new Dictionary<string, int>();
        public static readonly string[] NameByAxisId = new string[10];

        public static int AxisIdOf(string axis)
        {
            if (string.IsNullOrEmpty(axis)) return RTI.AxisNone;
            return AxisIdByName.TryGetValue(axis, out int id) ? id : RTI.AxisNone;
        }

        public static int EnsureFlag(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            if (FlagIdByName.TryGetValue(name, out int id)) return id;
            id = NameByFlagId.Count;
            if (id >= 64) throw new Exception("RunTables: ownedFlags 64 超: " + name);
            FlagIdByName[name] = id;
            NameByFlagId.Add(name);
            return id;
        }

        public static int EnsureBuff(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            if (BuffIdByName.TryGetValue(name, out int id)) return id;
            id = NameByBuffId.Count;
            if (id >= 16) throw new Exception("RunTables: timedBuffs 16 超: " + name);
            BuffIdByName[name] = id;
            NameByBuffId.Add(name);
            return id;
        }

        public static int EnsureDebuff(string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            if (DebuffIdByName.TryGetValue(name, out int id)) return id;
            id = NameByDebuffId.Count;
            if (id >= 16) throw new Exception("RunTables: timedDebuffs 16 超: " + name);
            DebuffIdByName[name] = id;
            NameByDebuffId.Add(name);
            return id;
        }

        public static void Build()
        {
            // 自己検査: CompatPrng
            int prngBad = CompatPrng.SelfTest();
            if (prngBad != 0) throw new Exception("CompatPrng 自己検査失敗: " + prngBad);

            RKTable = RK.BuildFnvTable();

            // 軸 ID (1..8 = AxisRules.Ranked, 9 = 金)
            AxisIdByName.Clear();
            NameByAxisId[0] = "";
            for (int i = 0; i < AxisRules.Ranked.Length; i++)
            {
                AxisIdByName[AxisRules.Ranked[i]] = i + 1;
                NameByAxisId[i + 1] = AxisRules.Ranked[i];
            }
            AxisIdByName["金"] = RTI.AxisGold;
            NameByAxisId[RTI.AxisGold] = "金";

            var db = ItemDatabase.Instance ?? throw new Exception("ItemDatabase.Instance が null");
            var allItems = db.GetAllItems();

            // 1. Passives + Weapons (ID = 1..N_Items, 最大 511)
            ItemIdByName.Clear(); ConsIdByName.Clear(); DieIdByName.Clear();   // [F-run] 2 回目の Build で消耗品と賽の並びが空になっていた (ContainsKey が前の分を見る)
            var itemsList = new List<CompleteItemData>();
            var consList = new List<CompleteItemData>();
            var diceList = new List<CompleteItemData>();
            foreach (var it in allItems)
            {
                if (it == null || string.IsNullOrEmpty(it.internalName)) continue;
                if (it.category == ItemCategory.Passive || it.category == ItemCategory.PassiveItem || it.category == ItemCategory.Weapon)
                {
                    if (!ItemIdByName.ContainsKey(it.internalName))
                    {
                        ItemIdByName[it.internalName] = itemsList.Count + 1;
                        itemsList.Add(it);
                    }
                }
                else if (it.category == ItemCategory.Consumable)
                {
                    if (!ConsIdByName.ContainsKey(it.internalName))
                    {
                        ConsIdByName[it.internalName] = consList.Count;
                        consList.Add(it);
                    }
                }
                else if (it.category == ItemCategory.Dice)
                {
                    if (!DieIdByName.ContainsKey(it.internalName))
                    {
                        DieIdByName[it.internalName] = diceList.Count;
                        diceList.Add(it);
                    }
                }
            }
            if (itemsList.Count >= 512) throw new Exception("RunTables: Passive+Weapon 512 超: " + itemsList.Count);
            if (consList.Count > RunStOps.MaxCons) throw new Exception("RunTables: Consumable 32 超: " + consList.Count);
            if (diceList.Count > 32) throw new Exception("RunTables: Dice 32 超: " + diceList.Count);

            NameByItemId = new string[itemsList.Count + 1];
            for (int i = 0; i < itemsList.Count; i++) NameByItemId[i + 1] = itemsList[i].internalName;
            NameByConsId = new string[consList.Count];
            for (int i = 0; i < consList.Count; i++) NameByConsId[i] = consList[i].internalName;
            NameByDieId = new string[diceList.Count];
            for (int i = 0; i < diceList.Count; i++) NameByDieId[i] = diceList[i].internalName;

            // 2. Terminals (0..N_Terms-1)
            TermIdByName.Clear();
            var termList = new List<TerminalDef>();
            foreach (var td in TerminalCards.All)
            {
                if (td == null || string.IsNullOrEmpty(td.id)) continue;
                if (!TermIdByName.ContainsKey(td.id))
                {
                    TermIdByName[td.id] = termList.Count;
                    termList.Add(td);
                }
            }
            if (termList.Count > 255) throw new Exception("RunTables: Terminals 255 超: " + termList.Count);
            NameByTermId = new string[termList.Count];
            for (int i = 0; i < termList.Count; i++) NameByTermId[i] = termList[i].id;

            // 既知の時限バフ/デバフを登録
            EnsureBuff(EventSystem.TimedEffects.BattleBoonRule.InsightName);
            EnsureDebuff(EventSystem.TimedEffects.BattleBoonRule.ToilName);

            // 3. Tactic / Knife / SampleBox pools
            var tacticAll = Consumables.TacticPool();
            var knifePool = Consumables.TacticKnifePool;
            var samplePool = Consumables.SampleBoxLendPool;
            var startDeck = TerminalCards.StartingDeck();

            // 4. フラット int[] RT 組み立て
            var buf = new List<int>(new int[RTI.HeaderSize]);
            int AddSec(int[] data) { int off = buf.Count; buf.AddRange(data); return off; }

            // Header: MetaBoard
            var ms = MetaProgressManager.Instance?.State;
            var mb = ms?.BoardEffects ?? new BoardStats();
            buf[RTI.MB_Hp]                 = mb.hp;
            buf[RTI.MB_Gold]               = mb.gold;
            buf[RTI.MB_SaleSlots]          = MetaBuffApplicator.GetSaleItemCount();
            buf[RTI.MB_SkipCashPct]        = mb.skipCashPct;
            buf[RTI.MB_FarmOffer]          = mb.farmOffer;
            buf[RTI.MB_RestHealPct]        = mb.restHealPct;
            buf[RTI.MB_OutpostSupplyPct]   = mb.outpostSupplyPct;
            buf[RTI.MB_Vision]             = mb.vision;
            buf[RTI.MB_MaterialCutPct]     = mb.materialCutPct;
            buf[RTI.MB_LockHp]             = mb.lockHp;
            buf[RTI.MB_EliteUpgradePct]    = (int)MetaBuffApplicator.GetEliteUpgradePct();
            buf[RTI.MB_EliteGoldPct]       = (int)MetaBuffApplicator.GetEliteGoldPct();
            buf[RTI.MB_StartPickCount]     = MetaBuffApplicator.GetStartingPassiveCount();
            buf[RTI.MB_HasTacticKnife]     = MetaBuffApplicator.HasTacticKnife() ? 1 : 0;
            buf[RTI.MB_FirstShopRemFree]   = MetaBuffApplicator.IsFirstShopRemovalFree() ? 1 : 0;
            buf[RTI.MB_AxisRerollDiscount] = MetaBuffApplicator.GetAxisRerollDiscount();
            buf[RTI.MB_VaultBank]          = MetaBuffApplicator.IsVaultBankUnlocked() ? 1 : 0;
            buf[RTI.MB_Sale99]             = (ms != null && ms.BoardHas(MetaModule.Sale99)) ? 1 : 0;
            buf[RTI.MB_SparkAxisId]        = AxisIdOf(MetaBuffApplicator.GetSparkAxis());
            buf[RTI.MB_HasValor]           = (ms != null && ms.BoardHas(MetaModule.Valor)) ? 1 : 0;
            buf[RTI.MB_ProvisionCapBonus]  = MetaBuffApplicator.GetProvisionCapBonus();

            // Header: Constants
            buf[RTI.C_BaseStartHp]         = GameManager.BaseStartingHP;
            buf[RTI.C_StartingCoins]       = RunState.StartingCoins;
            buf[RTI.C_ProvisionBaseMax]    = GameHooks.ProvisionBaseMax;
            buf[RTI.C_PulselessStart]      = ItemSystem.PassiveSkills.Effects.PulselessHeart.StartShield;
            buf[RTI.C_RewardOutpost]       = FreeMapParams.RewardOutpost;
            buf[RTI.C_RewardBattle]        = FreeMapParams.RewardBattle;
            buf[RTI.C_RewardElite]         = FreeMapParams.RewardElite;
            buf[RTI.C_RewardBoss]          = FreeMapParams.RewardBoss;
            buf[RTI.C_MinDeckSize]         = TerminalCards.MinDeckSize;
            buf[RTI.C_RoadMoneyGold]       = 18;   // 黄金色の封蝋 (RoadMoneyBandEffect)

            int IdOf(string s) => !string.IsNullOrEmpty(s) && ItemIdByName.TryGetValue(s, out int v) ? v : 0;
            int DieOf(string s) => !string.IsNullOrEmpty(s) && DieIdByName.TryGetValue(s, out int v) ? v : 0;
            buf[RTI.ID_GoldWax]            = IdOf("黄金色の封蝋");
            buf[RTI.ID_GoldScale]          = IdOf(ItemIds.GoldScale);
            buf[RTI.ID_GoldCoinDish]       = IdOf(ItemIds.GoldCoinDish);
            buf[RTI.ID_TrialTossToken]     = IdOf(ItemIds.TrialTossToken);
            buf[RTI.ID_MacroReceipt]       = IdOf(ItemIds.MacroReceipt);
            buf[RTI.ID_MacroAbacus]        = IdOf(ItemIds.MacroAbacus);
            buf[RTI.ID_MacroPass]          = IdOf(ItemIds.MacroPass);
            buf[RTI.ID_MacroLetter]        = IdOf(ItemIds.MacroLetter);
            buf[RTI.ID_LinkSampleBox]      = IdOf(ItemIds.LinkSampleBox);
            buf[RTI.ID_GoldenKingSword]    = IdOf(ItemIds.GoldenKingSword);
            buf[RTI.ID_HeavenlyCraft]      = IdOf(ItemIds.HeavenlyCraft);
            buf[RTI.ID_NavSupplyTally]     = IdOf(ItemIds.NavSupplyTally);
            buf[RTI.ID_NavNightRing]       = IdOf(ItemIds.NavNightRing);
            buf[RTI.ID_MacroAppraisal]     = IdOf(ItemIds.MacroAppraisal);
            buf[RTI.ID_MacroLedger]        = IdOf(ItemIds.MacroLedger);
            buf[RTI.ID_StartingDie]        = DieOf(ItemIds.StartingDie);
            buf[RTI.ID_Appraiser]          = DieOf(DieIds.Appraiser);
            buf[RTI.ID_CursedDie]          = DieOf(DieIds.Cursed);
            buf[RTI.ID_GravestoneDie]      = DieOf(DieIds.Gravestone);
            buf[RTI.ID_SwordDanceFinale]   = IdOf(SwordDanceSet.Finale);
            buf[RTI.ID_Dance0]             = IdOf(SwordDanceSet.SaberWaltz);
            buf[RTI.ID_Dance1]             = IdOf(SwordDanceSet.FalconTango);
            buf[RTI.ID_Dance2]             = IdOf(SwordDanceSet.EspadaPasodoble);
            buf[RTI.ID_Dance3]             = IdOf(SwordDanceSet.FleuretBallet);
            buf[RTI.ID_YokyoCrown]         = IdOf(YokyoSet.Crown);
            buf[RTI.ID_NavMapSketch]       = IdOf(ItemIds.NavMapSketch);
            buf[RTI.ID_NavMirrorCharm]     = IdOf(ItemIds.NavMirrorCharm);
            buf[RTI.ID_NavBirdCompass]     = IdOf(ItemIds.NavBirdCompass);
            buf[RTI.ID_NavOutpostFlag]     = IdOf(ItemIds.NavOutpostFlag);
            buf[RTI.ID_NavOiledBoots]      = IdOf(ItemIds.NavOiledBoots);
            buf[RTI.ID_NavFleetCharm]      = IdOf(ItemIds.NavFleetCharm);
            buf[RTI.ID_NavHunterBlade]     = IdOf(ItemIds.NavHunterBlade);
            buf[RTI.ID_StormTent]          = IdOf("防嵐の天幕");
            buf[RTI.ID_StormVane]          = IdOf("嵐読みの風見鶏");
            buf[RTI.ID_LureCons]           = ConsIdByName.TryGetValue(ItemIds.Lure, out int lureCid) ? lureCid : -1;
            buf[RTI.ID_OldLetterCons]      = ConsIdByName.TryGetValue(ItemIds.OldLetter, out int oldCid) ? oldCid : -1;
            buf[RTI.ID_YokyoBell]          = IdOf(YokyoSet.Bell);
            buf[RTI.ID_LuckyCoin]          = IdOf(GameLoop.GateBoons.LuckyCoinId);

            bool sale99 = ms != null && ms.BoardHas(MetaModule.Sale99);
            var saleTiers = MetaPanel.SaleTiers(sale99);
            var saleWeights = MetaPanel.SaleWeights(sale99);

            buf[RTI.N_Items]               = itemsList.Count;
            buf[RTI.N_Cons]                = consList.Count;
            buf[RTI.N_Dice]                = diceList.Count;
            buf[RTI.N_Terms]               = termList.Count;
            buf[RTI.N_StartDeck]           = startDeck.Count;
            buf[RTI.N_TacticPool]          = knifePool.Length;
            buf[RTI.N_SilverTacticPool]    = samplePool.Length;
            buf[RTI.N_SaleTiers]           = saleTiers.Length;

            // ClassStarter (4 × 2)
            var cs = new int[8];
            for (int c = 0; c < 4; c++)
            {
                cs[c * 2 + 0] = IdOf(ClassStarter.GetWeaponId((ClassType)c));
                cs[c * 2 + 1] = ConsIdByName[ClassStarter.GetConsumableId((ClassType)c)];
            }
            buf[RTI.O_ClassStarter] = AddSec(cs);

            // FloorMod (9 × 4)
            var fm = new int[9 * RTI.FloorModStride];
            for (int d = 0; d <= 8; d++)
            {
                var m = FloorModifierDatabase.Get(d);
                int o = d * RTI.FloorModStride;
                fm[o + RTI.FM_MaxHpFlat]    = m?.maxHPBonusFlat ?? 0;
                fm[o + RTI.FM_MaxHpBonus]   = m?.maxHPBonus ?? 0;
                fm[o + RTI.FM_RestHealBits] = BitConverter.SingleToInt32Bits(m?.restHealMultiplier ?? 0.3f);
                fm[o + RTI.FM_ShopPriceBits]= BitConverter.SingleToInt32Bits(m?.shopPriceMultiplier ?? 1f);
            }
            buf[RTI.O_FloorMod] = AddSec(fm);

            // StartDeck
            var sd = new int[startDeck.Count];
            for (int i = 0; i < startDeck.Count; i++) sd[i] = TermIdByName[startDeck[i]];
            buf[RTI.O_StartDeck] = AddSec(sd);

            // Items (index 0 = dummy, 1..N_Items)
            var itArr = new int[(itemsList.Count + 1) * RTI.ItemStride];
            for (int i = 0; i < itemsList.Count; i++)
            {
                var it = itemsList[i];
                int o = (i + 1) * RTI.ItemStride;
                itArr[o + RTI.IF_Cat]     = it.category == ItemCategory.Weapon ? 1 : (it.category == ItemCategory.Passive ? 0 : 2);
                itArr[o + RTI.IF_Rarity]  = (int)it.rarity;
                itArr[o + RTI.IF_Axis]    = AxisIdOf(it.axis);
                itArr[o + RTI.IF_Price]   = it.basePrice;
                int fl = 0;
                if (EventOnlyItemFilter.IsAllowed(it)) fl |= RTI.FlagAllowed;
                if (ItemIds.CanOfferAtGate(it.internalName)) fl |= RTI.FlagGate;
                if (ItemIds.CanTradeAway(it.internalName)) fl |= RTI.FlagTrade;
                if (ItemIds.CanBeLost(it.internalName)) fl |= RTI.FlagLost;
                if (SwordDanceSet.IsDance(it.internalName)) fl |= RTI.FlagDance;
                if (WeaponProgression.IsProgressionWeapon(it.internalName)) fl |= RTI.FlagProgWpn;
                if (Array.IndexOf(YokyoSet.All, it.internalName) >= 0) fl |= RTI.FlagYokyo;
                if (it.category == ItemCategory.Weapon && WeaponShopFilter.IsShopAllowed(it)) fl |= RTI.FlagShopWpn;
                if (GameLoop.GateBoons.IsDeadInVesca(it.internalName)) fl |= RTI.FlagDeadVesca;
                itArr[o + RTI.IF_Flags]   = fl;
                itArr[o + RTI.IF_WpnTier] = it.tier;
                string nextW = GameManager.NextTierWeaponId(it.internalName);
                itArr[o + RTI.IF_NextWpn] = IdOf(nextW);
                itArr[o + RTI.IF_WpnFam]  = it.family == "sword" ? 1 : it.family == "axe" ? 2 : it.family == "dagger" ? 3 : it.family == "shield" ? 4 : 0;
                bool hasBuy = it.buyPrice != null && it.buyPrice.max >= it.buyPrice.min;
                itArr[o + RTI.IF_BuyMin]  = hasBuy ? it.buyPrice.min : -1;
                itArr[o + RTI.IF_BuyMax]  = hasBuy ? it.buyPrice.max : -1;
                ShopManager.SellRange(it.internalName, out int smin, out int smax);
                itArr[o + RTI.IF_SellMin] = smin;
                itArr[o + RTI.IF_SellMax] = smax;
            }
            buf[RTI.O_Items] = AddSec(itArr);

            // Consumables
            var cArr = new int[consList.Count * RTI.ConsStride];
            var tacticSet = new HashSet<string>();
            foreach (var t in tacticAll) tacticSet.Add(t.id);
            for (int i = 0; i < consList.Count; i++)
            {
                var c = consList[i];
                int o = i * RTI.ConsStride;
                cArr[o + RTI.CF_Rarity] = (int)c.rarity;
                cArr[o + RTI.CF_Price]  = c.basePrice;
                int fl = 0;
                if (tacticSet.Contains(c.internalName)) fl |= RTI.CFlagTactic;
                if (EventOnlyItemFilter.IsAllowed(c)) fl |= RTI.CFlagAllowed;
                string famStr = ItemIds.ConsFamilyOf(c.internalName);
                int fam = famStr == ItemIds.ConsumableFixedFamily ? 1
                        : famStr == ItemIds.ConsShieldFamily ? 2
                        : famStr == ItemIds.ConsPowerFamily ? 3
                        : famStr == ItemIds.ConsTacticFamily ? 4
                        : famStr == ItemIds.ConsLureFamily ? 5
                        : 0;
                if (fam == 1) fl |= RTI.CFlagHeal;
                cArr[o + RTI.CF_Flags]  = fl;
                cArr[o + RTI.CF_Fam]    = fam;
                cArr[o + RTI.CF_Tier]   = c.tier;
                bool hasBuy = c.buyPrice != null && c.buyPrice.max >= c.buyPrice.min;
                cArr[o + RTI.CF_BuyMin] = hasBuy ? c.buyPrice.min : -1;
                cArr[o + RTI.CF_BuyMax] = hasBuy ? c.buyPrice.max : -1;
            }
            buf[RTI.O_Cons] = AddSec(cArr);

            // Dice
            var dArr = new int[diceList.Count * RTI.DieStride];
            for (int i = 0; i < diceList.Count; i++)
            {
                var d = diceList[i];
                int o = i * RTI.DieStride;
                dArr[o + RTI.DF_Rarity] = (int)d.rarity;
                dArr[o + RTI.DF_Price]  = d.basePrice;
                int fl = EventOnlyItemFilter.IsAllowed(d) ? RTI.DFlagAllowed : 0;
                if (d.internalName == ItemIds.StartingDie) fl |= RTI.DFlagStart;
                dArr[o + RTI.DF_Flags]  = fl;
                bool hasBuy = d.buyPrice != null && d.buyPrice.max >= d.buyPrice.min;
                dArr[o + RTI.DF_BuyMin] = hasBuy ? d.buyPrice.min : -1;
                dArr[o + RTI.DF_BuyMax] = hasBuy ? d.buyPrice.max : -1;
            }
            buf[RTI.O_Dice] = AddSec(dArr);

            // Terminals
            var tArr = new int[termList.Count * RTI.TermStride];
            for (int i = 0; i < termList.Count; i++)
            {
                var td = termList[i];
                int o = i * RTI.TermStride;
                int fl = 0;
                if (td.basic) fl |= RTI.TFlagBasic;
                if (td.upgraded) fl |= RTI.TFlagUpgraded;
                if (td.rare) fl |= RTI.TFlagRare;
                if (td.disposable) fl |= RTI.TFlagDisp;
                if (td.kind == TerminalKind.Attack) fl |= RTI.TFlagAtk;
                if (TerminalCards.CanUpgrade(td.id)) fl |= RTI.TFlagCanUp;
                if (td.kind == TerminalKind.Block) fl |= RTI.TFlagBlk;
                if (td.axis == AxisRules.Charge) fl |= RTI.TFlagCharge;
                if (td.retired) fl |= RTI.TFlagRetired;
                tArr[o + RTI.TF_Flags] = fl;
                tArr[o + RTI.TF_Score] = BitConverter.SingleToInt32Bits(TermBotTables.BaseScoreNoAxis(td));
                tArr[o + RTI.TF_Axis]  = AxisIdOf(td.axis);
                string up = TerminalCards.CanUpgrade(td.id) ? TerminalIds.Upgraded(td.id) : null;
                tArr[o + RTI.TF_UpId]  = (!string.IsNullOrEmpty(up) && TermIdByName.TryGetValue(up, out int uid)) ? uid : 0;
            }
            buf[RTI.O_Terms] = AddSec(tArr);

            // TacticKnife / SampleBox pools (v4c: 護符・油)
            var tp = new int[knifePool.Length];
            for (int i = 0; i < knifePool.Length; i++) tp[i] = ConsIdByName[knifePool[i]];
            buf[RTI.O_TacticPool] = AddSec(tp);

            var tsp = new int[samplePool.Length];
            for (int i = 0; i < samplePool.Length; i++) tsp[i] = ConsIdByName[samplePool[i]];
            buf[RTI.O_SilverTacticPool] = AddSec(tsp);

            // ConsByFamTier (0=heal, 1=shield, 2=power; tier 1..4)
            var cft = new int[12];
            string[] famNames = { ItemIds.ConsumableFixedFamily, ItemIds.ConsumableRandomFamilies[0], ItemIds.ConsumableRandomFamilies[1] };
            for (int f = 0; f < 3; f++)
                for (int t = 1; t <= 4; t++)
                {
                    string cidStr = ItemIds.ConsId(famNames[f], t);
                    cft[f * 4 + (t - 1)] = ConsIdByName.TryGetValue(cidStr, out int cid) ? cid : -1;
                }
            buf[RTI.O_ConsByFamTier] = AddSec(cft);

            // SaleTiers (pct, weight)
            var stArr = new int[saleTiers.Length * 2];
            for (int i = 0; i < saleTiers.Length; i++) { stArr[i * 2] = saleTiers[i]; stArr[i * 2 + 1] = saleWeights[i]; }
            buf[RTI.O_SaleTiers] = AddSec(stArr);

            // TacticPool weights (ShopManager.RollTacticId と完全一致)
            var rarCnt = new Dictionary<ItemRarity, int>();
            foreach (var it in tacticAll) { rarCnt.TryGetValue(it.rarity, out int c); rarCnt[it.rarity] = c + 1; }
            float tacTotal = 0f;
            var tacW = new int[tacticAll.Count];
            for (int i = 0; i < tacticAll.Count; i++)
            {
                float wi = ShopManager.TierOfferWeight(tacticAll[i].rarity) / rarCnt[tacticAll[i].rarity];
                tacTotal += wi;
                tacW[i] = BitConverter.SingleToInt32Bits(wi);
            }
            buf[RTI.C_TacticPoolTotalWBits] = BitConverter.SingleToInt32Bits(tacTotal);
            buf[RTI.O_TacticWeights] = AddSec(tacW);

            // ProgressPriceMultiplier (currentFloor 0..5 の正確な float bits)
            var ppm = new int[6];
            var tmpRun = new RunState();
            for (int fl = 0; fl < 6; fl++) { tmpRun.currentFloor = fl; ppm[fl] = BitConverter.SingleToInt32Bits(ShopManager.ProgressPriceMultiplier(tmpRun)); }
            buf[RTI.O_ProgPriceMul] = AddSec(ppm);

            buf[RTI.O_Bot] = AddSec(TermBotTables.BotConsts());   // F
            buf[RTI.ID_TermCharge] = TermIdByName[TerminalIds.Charge]; buf[RTI.ID_TermAttack] = TermIdByName[TerminalIds.Attack]; buf[RTI.ID_TermBlock] = TermIdByName[TerminalIds.Block];
            RT = buf.ToArray();
        }
    }
}
