// [F-shop] 店の部屋の Super の BOT (AutoRunner.DoShop・AutoRunner.Shop.cs:511 の Super の道) の GPU 版。 入口 ShopBot.Visit (インライン)。
// 店に入った後 (GameManager.EnterShop で棚が作られた後) から ExitShop まで。 店の仕組みは ShopGpu (流れ C)、 秘宝の重なりの罰は PassBot と同じ式、
// 端子は TermBot。 本番の設定で通らない枝 (停止則・Phase3BeforeReroll・探索・強盗・Super 全賭け・武器を買う・ペルソナ・寄せる軸・戦力の予算・Ultra・ablate)
// は ShopBotTables.Check (起動時) で止める。 品ごとの静的な値 (学習の点・段・売れるか・賽の差) は起動時に本物の関数を呼んで表 (ST) に焼く。
using System;
using System.Collections.Generic;
using System.Reflection;
using ILGPU;
using AutoTest;
using GameLoop;
using ItemSystem;

namespace GpuSim
{
    public static class SBI
    {
        // 頭
        public const int H_OItems = 0, H_OCons = 1, H_ODice = 2, H_ODieDelta = 3, H_Cut0 = 4, H_Cut1 = 5, H_Cut2 = 6, H_Cut3 = 7, H_Step = 8;
        public const int H_SaleHi = 9, H_SaleLo = 10, H_StockMax = 11, H_RerollCostRatio = 12, H_OProvFloor = 13, H_Wanderer = 14, H_SurplusReserve = 15;
        public const int H_WeaponGate = 16, H_PassiveGate = 17, H_MaterialGate = 18, H_OBoot = 19, H_NonCritPen = 20, H_AxisPer = 21, H_AxisCap = 22, H_Trace = 23, H_RerollCap = 24, H_N = 26;
        // 品 (秘宝・武器: id 1..N)
        public const int IStride = 8, I_Raw = 0, I_Pow = 1, I_Fl = 2, I_SynAx = 3, I_Insight = 4, I_Crit = 5, I_Wtb = 6, I_WStats = 7;
        // 消耗品 (0..N-1)
        public const int CStride = 8, C_Raw = 0, C_Pow = 1, C_Fl = 2, C_SynAx = 3, C_Tier = 4, C_SellMin = 5, C_SellMax = 6;
        // 賽 (0..N-1)
        public const int DStride = 6, D_Raw = 0, D_Pow = 1, D_Fl = 2, D_SynAx = 3, D_RawRound = 4;
        // 旗
        public const int F_S = 1, F_A = 2, F_Learned = 4, F_NonCrit = 8, F_CanSell = 16, F_SellNothing = 32, F_Heal = 64, F_Shield = 128, F_Dance = 256, F_Weapon = 512,
                         F_SupA = 1024, F_SupB = 2048, F_SupHeavy = 4096, F_SupNeedIron = 8192, F_SupQuiver = 16384, F_SupEngine = 32768, F_SupFlexB = 65536;
    }

    public static class ShopBotTables
    {
        public static int[] ST;
        public const int NormalClearFloor = 5;
        const BindingFlags P = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        const BindingFlags PS = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

        static int B(float v) => BitConverter.SingleToInt32Bits(v);

        /// <summary>写した前提の見張り (本番の設定で通らない枝)。</summary>
        public static void Check(AutoRunner ar)
        {
            var t = typeof(AutoRunner);
            bool Inst(string n) => (bool)t.GetField(n, P).GetValue(ar);
            bool Prop(string n) => (bool)t.GetProperty(n, P).GetValue(ar);
            void No(bool v, string what) { if (v) throw new Exception("[F-shop] 店の BOT: " + what + " は移していない"); }
            No(AutoRunner.RerollStopRule, "リロールの停止則 (RerollStopRule)");
            No(AutoRunner.Phase3BeforeReroll, "Phase3BeforeReroll");
            No(Inst("ablateShop") || Inst("ablateShopScore"), "ablateShop");
            No(ar.exploreHoldoutRate > 0f, "探索のホールドアウト");
            No(Prop("IsUltraMacroActive"), "Ultra の店");
            No(Inst("usePowerBudget"), "戦力の予算 (usePowerBudget・PowerGap)");
            No(ar.botBuysWeapons, "武器を買う (botBuysWeapons)");
            No(MetaProgression.MetaBuffApplicator.IsShopRobberyUnlocked(), "値下げ交渉 (強盗)");
            No(!string.IsNullOrEmpty(ar.buyAxisFocus) || !string.IsNullOrEmpty(BotHooks.AxisFocus) || BotHooks.BanIds.Count > 0, "寄せる軸・禁止の品");
            No(ar.useBuildPersonas, "ペルソナ");
            No(!ar.axisFocusReroll, "軸指定リロールを切る腕");
            No(!ar.v3.phase3Ranked || !ar.v3.partDelta || ar.v3.partPenalty != 0f || ar.v3.tierNoPriceTie || ar.v3.orderByEffOnly || ar.v3.tieById || ar.v3.tierGateRaw || ar.v3.tierOrderRaw, "v3 の店の旗 (phase3Ranked・partDelta 以外)");
            No(LearnedPriorityProvider.BuyTierCount != 0 || LearnedPriorityProvider.GateRaw || LearnedPriorityProvider.SampleBonusEnabled, "丸めた序列・GateRaw・探索の加点");
            No(LearnedPriorityProvider.UsingFallback, "手書きの序列 (学習の読み込み失敗)");
            No(BuildSynergy.NonCritPenaltyPerCritRate <= 0f || BuildSynergy.AxisBonusPerOwned <= 0f, "BuildSynergy を切る腕");
            No(InventoryPower.PowerCalibration != 2f, "PowerCalibration の掃引");
            No(LearnedPriorityProvider.PowerCuts.Length != 4, "PowerCuts の段の数");
            if ((int)t.GetField("AbacusRerollReserve", PS).GetRawConstantValue() != 10 || AutoRunner.AxisFocusRerollMinDepth != 3 || AutoRunner.AxisSurplusRerollMinFloor != 2
                || AutoRunner.AxisSurplusRerollPerShop != 1 || AutoRunner.AxisSurplusReserve != 12 || AutoRunner.HighConsumableTier != 3
                || GameManager.TerminalShopSlots != 3 || ItemSystem.Shop.ShopManager.ProvisionPackStock != ShopGpu.ProvisionPackStock
                || ItemSystem.PassiveSkills.Effects.MacroAbacus.MaxStacks != 10 || (int)t.GetField("TerminalShopReserve", PS).GetRawConstantValue() != 40)
                throw new Exception("[F-shop] 店の BOT の定数が写しと違う");
            if (new RunState().normalClearFloor != NormalClearFloor) throw new Exception("[F-shop] normalClearFloor の既定が違う");
        }

        static int SynAx(string axis) => string.IsNullOrEmpty(axis) || axis == ItemSystem.PassiveSkills.AxisRules.Gold ? 0 : RunTables.AxisIdOf(axis);

        static int CommonFlags(string name)
        {
            int fl = 0;
            if (LearnedPriorityProvider.IsSRank(name)) fl |= SBI.F_S;   // ラン無し (剣の舞の文脈は GPU が足す)
            if (LearnedPriorityProvider.IsARank(name)) fl |= SBI.F_A;
            if (LearnedPriorityProvider.HasLearned(name)) fl |= SBI.F_Learned;
            if (BuildSynergy.IsNonCritOnly(name)) fl |= SBI.F_NonCrit;
            if (BuildSynergy.IsSupportBranchA(name)) fl |= SBI.F_SupA;
            if (BuildSynergy.IsSupportBranchB(name)) fl |= SBI.F_SupB;
            if (BuildSynergy.IsSupportHeavyLauncher(name)) fl |= SBI.F_SupHeavy;
            if (BuildSynergy.IsSupportNeedIron(name)) fl |= SBI.F_SupNeedIron;
            if (name == ItemIds.SupportBottomlessQuiver) fl |= SBI.F_SupQuiver;
            if (BuildSynergy.IsSupportEngine(name)) fl |= SBI.F_SupEngine;
            if (BuildSynergy.IsSupportFlexB(name)) fl |= SBI.F_SupFlexB;
            return fl;
        }

        public static void Build(AutoRunner ar)
        {
            if (GameManager.Instance?.Run != null && SwordDanceSet.OwnedCount(GameManager.Instance.Run) > 0) throw new Exception("[F-shop] 表はランの外で作る (剣の舞の文脈)");
            var RT = RunTables.RT; var db = ItemDatabase.Instance;
            int nItems = RT[RTI.N_Items], nCons = RT[RTI.N_Cons], nDice = RT[RTI.N_Dice];
            var buf = new List<int>(new int[SBI.H_N]);
            var cuts = LearnedPriorityProvider.PowerCuts;
            buf[SBI.H_Cut0] = B(cuts[0]); buf[SBI.H_Cut1] = B(cuts[1]); buf[SBI.H_Cut2] = B(cuts[2]); buf[SBI.H_Cut3] = B(cuts[3]);
            buf[SBI.H_Step] = B(LearnedPriorityProvider.StepPerTier);
            buf[SBI.H_SaleHi] = AutoRunner.SaleBonusHiPct; buf[SBI.H_SaleLo] = AutoRunner.SaleBonusLoPct;
            var pol = PolicyParameters.Current;
            buf[SBI.H_StockMax] = pol.consumableStockMax; buf[SBI.H_RerollCostRatio] = B(pol.rerollCostRatio);
            buf[SBI.H_SurplusReserve] = ar.SurplusBuyReserve;
            // 1 店のリロールの上限 (AutoRunner が ShopManager.RerollHardCap に BotRerollCapPerShop = 2 を差す・ShopGpu.TryReroll には無い)
            buf[SBI.H_RerollCap] = ItemSystem.Shop.ShopManager.RerollHardCap;
            if (ItemSystem.Shop.ShopManager.RerollKeepsSale || ItemSystem.Shop.ShopManager.ItemPriceAdd != 0 || ItemSystem.Shop.ShopInventory.RerollPriceScale != 1f || ItemSystem.Shop.ShopInventory.RerollCurveStep >= 0)
                throw new Exception("[F-shop] 店の仕組みの A/B の調整 (RerollKeepsSale・ItemPriceAdd・RerollPriceScale・RerollCurve) は ShopGpu に無い");
            float gate = RunPowerBudget.GateScale(1f);   // usePowerBudget = false → PowerGap = 1
            buf[SBI.H_WeaponGate] = UnityEngine.Mathf.RoundToInt(40 * gate); buf[SBI.H_PassiveGate] = UnityEngine.Mathf.RoundToInt(25 * gate); buf[SBI.H_MaterialGate] = UnityEngine.Mathf.RoundToInt(20 * gate);
            buf[SBI.H_NonCritPen] = B(BuildSynergy.NonCritPenaltyPerCritRate); buf[SBI.H_AxisPer] = B(BuildSynergy.AxisBonusPerOwned); buf[SBI.H_AxisCap] = B(BuildSynergy.AxisBonusCap);
            // 物資の補給の閾値 (ProvisionRefillFloorEffective) を深さ 0..8 で (GateProvisionReserve は Run.Depth を読む)
            var gm = GameManager.Instance; var floorEff = typeof(AutoRunner).GetMethod("ProvisionRefillFloorEffective", P);
            var keepRun = gm.Run;
            buf[SBI.H_OProvFloor] = buf.Count;
            int wand = 0;
            for (int d = 0; d <= 8; d++)
            {
                var tmp = new RunState(); tmp.currentFloor = 0; SetDepth(tmp, d);
                SetRun(gm, tmp);
                buf.Add(B((float)floorEff.Invoke(ar, null)));
                if (MapSystem.FreeMove.FloorPlan.HasWanderer(d)) wand |= 1 << d;
            }
            SetRun(gm, keepRun);
            buf[SBI.H_Wanderer] = wand;
            buf[SBI.H_OBoot] = buf.Count;
            for (int p = 0; p <= 4; p++) buf.Add(B(InventoryPower.BootstrapPowerScore(p)));

            var wtb = typeof(InventoryPower).GetMethod("WeaponTierBonus", PS);
            buf[SBI.H_OItems] = buf.Count;
            buf.AddRange(new int[(nItems + 1) * SBI.IStride]);
            for (int id = 1; id <= nItems; id++)
            {
                string name = RunTables.NameByItemId[id]; var d = db.GetItem(name);
                int o = buf[SBI.H_OItems] + id * SBI.IStride;
                buf[o + SBI.I_Raw] = LearnedPriorityProvider.RawScore(name);
                buf[o + SBI.I_Pow] = B(LearnedPriorityProvider.PowerScore(name));
                int fl = CommonFlags(name);
                if (ItemIds.CanSell(name)) fl |= SBI.F_CanSell;
                if (ItemSystem.Shop.ShopManager.SellsForNothing(name)) fl |= SBI.F_SellNothing;
                if (SwordDanceSet.IsDance(name)) fl |= SBI.F_Dance;
                if (d != null && d.category == ItemCategory.Weapon) fl |= SBI.F_Weapon;
                buf[o + SBI.I_Fl] = fl;
                buf[o + SBI.I_SynAx] = SynAx(d?.axis);
                // SumInsightRate: 技の順に +0.05 / +0.10 (2 bit ずつ・float の足す順を保つ)
                int ins = 0, k = 0;
                if (d?.passiveSkills != null)
                    foreach (var ps in d.passiveSkills)
                    {
                        if (ps == null) continue;
                        int v = ps.internalName == "十五年目の計測器" ? 1 : ps.internalName == "測量師の片眼鏡" ? 2 : 0;
                        if (v == 0) continue;
                        if (k >= 15) throw new Exception("[F-shop] 会心の技が多すぎる品: " + name);
                        ins |= v << (2 * k++);
                    }
                buf[o + SBI.I_Insight] = ins;
                buf[o + SBI.I_Crit] = d != null ? B(d.critRatePct / 100f) : 0;
                buf[o + SBI.I_Wtb] = (int)wtb.Invoke(null, new object[] { name });
                int wStats = 0;
                if (d != null && d.category == ItemCategory.Weapon)
                {
                    int wa = d.attackPower > 0 ? d.attackPower : 2;
                    int wd0 = d.DefenseAt(0), wd1 = d.DefenseAt(1);
                    int wp0 = d.ArmorPenAt(0), wp1 = d.ArmorPenAt(1);
                    if (wa > 63 || wd0 > 31 || wd1 > 31 || wp0 > 127 || wp1 > 127 || wd0 < 0 || wd1 < 0 || wp0 < 0 || wp1 < 0)
                        throw new Exception("[F-shop] 武器能力値のパック幅超過: " + name);
                    wStats = (wa & 0x3F) | ((wd0 & 0x1F) << 6) | ((wd1 & 0x1F) << 11) | ((wp0 & 0x7F) << 16) | ((wp1 & 0x7F) << 23);
                }
                buf[o + SBI.I_WStats] = wStats;
                // 売値の幅は RunTables の IF_SellMin/Max を使う (本物の SellRange と同じか確かめる)
                ItemSystem.Shop.ShopManager.SellRange(name, out int smin, out int smax);
                int io = RT[RTI.O_Items] + id * RTI.ItemStride;
                if (RT[io + RTI.IF_SellMin] != smin || RT[io + RTI.IF_SellMax] != smax) throw new Exception("[F-shop] 売値の幅が本物と違う: " + name);
            }
            buf[SBI.H_OCons] = buf.Count;
            buf.AddRange(new int[nCons * SBI.CStride]);
            for (int c = 0; c < nCons; c++)
            {
                string name = RunTables.NameByConsId[c]; var d = db.GetItem(name);
                if (d?.passiveSkills != null && d.passiveSkills.Count > 0) throw new Exception("[F-shop] 技を持つ消耗品 (重なりの罰を移していない): " + name);
                int o = buf[SBI.H_OCons] + c * SBI.CStride;
                buf[o + SBI.C_Raw] = LearnedPriorityProvider.RawScore(name);
                buf[o + SBI.C_Pow] = B(LearnedPriorityProvider.PowerScore(name));
                int fl = CommonFlags(name);
                string fam = ItemIds.ConsFamilyOf(name);
                if (fam == ItemIds.ConsHealFamily) fl |= SBI.F_Heal;
                if (fam == ItemIds.ConsShieldFamily) fl |= SBI.F_Shield;
                if (SwordDanceSet.IsDance(name)) throw new Exception("[F-shop] 剣の舞の消耗品");
                if (ItemIds.CanSell(name)) fl |= SBI.F_CanSell;
                if (ItemSystem.Shop.ShopManager.SellsForNothing(name)) fl |= SBI.F_SellNothing;
                buf[o + SBI.C_Fl] = fl;
                // 秘宝の並びに入った消耗品 (JunkSt) は AxisRules.Count に数えない前提 (軸を持つ消耗品は無い)
                if (!string.IsNullOrEmpty(d?.axis)) throw new Exception("[F-shop] 軸を持つ消耗品: " + name);
                buf[o + SBI.C_SynAx] = 0;
                buf[o + SBI.C_Tier] = ItemIds.ConsTierOf(name);
                ItemSystem.Shop.ShopManager.SellRange(name, out int smin, out int smax);
                if (d == null) throw new Exception("[F-shop] 品の表に無い消耗品: " + name);
                buf[o + SBI.C_SellMin] = smin; buf[o + SBI.C_SellMax] = smax;
            }
            if (RunTables.NameByDieId[0] != ItemIds.StartingDie) throw new Exception("[F-shop] 賽の 0 番が最初の賽でない");
            buf[SBI.H_ODice] = buf.Count;
            buf.AddRange(new int[nDice * SBI.DStride]);
            for (int dd = 0; dd < nDice; dd++)
            {
                string name = RunTables.NameByDieId[dd]; var d = db.GetItem(name);
                int o = buf[SBI.H_ODice] + dd * SBI.DStride;
                buf[o + SBI.D_Raw] = LearnedPriorityProvider.RawScore(name);
                buf[o + SBI.D_Pow] = B(LearnedPriorityProvider.PowerScore(name));
                if (SwordDanceSet.IsDance(name)) throw new Exception("[F-shop] 剣の舞の賽");
                buf[o + SBI.D_Fl] = CommonFlags(name);
                buf[o + SBI.D_SynAx] = SynAx(d?.axis);
                buf[o + SBI.D_RawRound] = UnityEngine.Mathf.RoundToInt(InventoryPower.DieRaw(name) / InventoryPower.PowerCalibration);
            }
            // DiePowerDelta (今の賽 × 棚の賽)
            buf[SBI.H_ODieDelta] = buf.Count;
            for (int cur = 0; cur < nDice; cur++)
            {
                var tmp = new RunState { equippedDiceId = RunTables.NameByDieId[cur] };
                for (int dd = 0; dd < nDice; dd++) buf.Add(InventoryPower.DiePowerDelta(tmp, RunTables.NameByDieId[dd]));
            }
            ST = buf.ToArray();
        }

        static void SetDepth(RunState r, int depth)
        {
            // RunState.Depth は currentFloor から引く (FloorPlan.DepthOf)。 深さ 0..8 を出す画面の層を探す (無ければ深さ 8 = 6 層目の先)
            for (int f = 0; f <= 7; f++) { r.currentFloor = f; if (r.Depth == depth) return; }
            r.currentFloor = -1;
        }

        static void SetRun(GameManager gm, RunState r)
        {
            var pr = typeof(GameManager).GetProperty("Run", P);
            if (pr.CanWrite) pr.SetValue(gm, r);
            else typeof(GameManager).GetField("<Run>k__BackingField", P).SetValue(gm, r);
        }
    }

    public static class ShopBot
    {
        static float Sf(ArrayView<int> ST, int i) => Interop.IntAsFloat((uint)ST[i]);
        static float Pf(ArrayView<int> PT, int i) => Interop.IntAsFloat((uint)PT[i]);

        // ── 品の静的な表 (種類 × 番号) ──
        static int Row(int kind, int id, ArrayView<int> ST)
        {
            if (kind == ShopGpu.KindCons) return ST[SBI.H_OCons] + id * SBI.CStride;
            if (kind == ShopGpu.KindDice) return ST[SBI.H_ODice] + id * SBI.DStride;
            return ST[SBI.H_OItems] + id * SBI.IStride;
        }
        // 3 つの表で 0..3 の並びは同じ (Raw・Pow・Fl・SynAx)
        static int Fl(int kind, int id, ArrayView<int> ST) => ST[Row(kind, id, ST) + 2];

        static int DanceOwned(ref RunSt s, ArrayView<int> RT)
        {
            int c = 0;
            if (RunStOps.Owns(ref s, RT[RTI.ID_Dance0])) c++;
            if (RunStOps.Owns(ref s, RT[RTI.ID_Dance1])) c++;
            if (RunStOps.Owns(ref s, RT[RTI.ID_Dance2])) c++;
            if (RunStOps.Owns(ref s, RT[RTI.ID_Dance3])) c++;
            return c;
        }

        static bool DanceTop(ref RunSt s, int kind, int id, ArrayView<int> RT, ArrayView<int> ST)
            => kind != ShopGpu.KindCons && kind != ShopGpu.KindDice && (Fl(kind, id, ST) & SBI.F_Dance) != 0 && DanceOwned(ref s, RT) >= 3;

        /// <summary>技 skill を、 持ち物 (武器 → 賽 → 所持の秘宝・最初に出会った除外の品を 1 つだけ除く) のどれかが持つか (InventoryPower.CollectFiringSkillIdsExcluding)。
        /// 除外は exclKind (秘宝・武器 / 賽) と番号で。</summary>
        static bool Fires(ref RunSt s, int skill, int exclDie, int exclItem, ArrayView<int> PT)
        {
            int oi = PT[PBI.H_OItems];
            int w = s.equippedWeaponId;
            bool skipW = w > 0 && w == exclItem;
            bool skipD = exclDie >= 0 && s.equippedDiceId == exclDie;
            int skipFx = -1;
            if (!skipW && exclItem > 0) for (int i = 0; i < s.nfx; i++) if (RunStOps.GetFx(ref s, i) == exclItem) { skipFx = i; break; }
            bool hit = false;
            if (w > 0 && !skipW) { int o = oi + w * PBI.ItemStride; for (int k = 0; k < PT[o + 1]; k++) if (PT[o + 2 + k] == skill) hit = true; }
            if (s.equippedDiceId >= 0 && !skipD)
            {
                int od = PT[PBI.H_ODice] + s.equippedDiceId * PBI.ItemStride;
                for (int k = 0; k < PT[od + 1]; k++) if (PT[od + 2 + k] == skill) hit = true;
            }
            for (int i = 0; i < s.nfx; i++)
            {
                if (i == skipFx) continue;
                int o = oi + RunStOps.GetFx(ref s, i) * PBI.ItemStride;
                for (int k = 0; k < PT[o + 1]; k++) if (PT[o + 2 + k] == skill) hit = true;
            }
            return hit;
        }

        /// <summary>LearnedPriorityProvider.ComputeRedundancyPenalty (0 / 1 / 2)。 消耗品は技を持たない (表を作る時に確かめた)。</summary>
        static int Pen(ref RunSt s, int kind, int id, ArrayView<int> PT)
        {
            if (kind == ShopGpu.KindCons || id < 0) return 0;
            int o = kind == ShopGpu.KindDice ? PT[PBI.H_ODice] + id * PBI.ItemStride : PT[PBI.H_OItems] + id * PBI.ItemStride;
            int total = PT[o + 1], red = 0;
            int exclDie = kind == ShopGpu.KindDice ? id : -1, exclItem = kind == ShopGpu.KindDice ? 0 : id;
            for (int k = 0; k < total; k++) if (Fires(ref s, PT[o + 2 + k], exclDie, exclItem, PT)) red++;
            int pen = 0;
            if (total > 0 && red >= total) pen = 2;
            else if (total > 0 && red > 0) pen = 1;
            return pen;
        }

        static int RawScore(ref RunSt s, int kind, int id, ArrayView<int> RT, ArrayView<int> ST)
        {
            if (id < 0) return 0;
            if (DanceTop(ref s, kind, id, RT, ST)) return 100;
            return ST[Row(kind, id, ST)];
        }

        static float PowerScore(int kind, int id, ArrayView<int> ST) => Sf(ST, Row(kind, id, ST) + 1);

        /// <summary>LearnedPriorityProvider.Score (整数・重なりの罰つき)。</summary>
        static int Score(ref RunSt s, int kind, int id, ArrayView<int> RT, ArrayView<int> PT, ArrayView<int> ST)
        {
            if (id < 0) return 0;
            if (DanceTop(ref s, kind, id, RT, ST)) return 100;
            return ST[Row(kind, id, ST)] - Pen(ref s, kind, id, PT);
        }

        /// <summary>LearnedPriorityProvider.BuyScore。</summary>
        static float BuyScore(ref RunSt s, int kind, int id, ArrayView<int> RT, ArrayView<int> PT, ArrayView<int> ST)
        {
            if (id < 0) return 0f;
            if (DanceTop(ref s, kind, id, RT, ST)) return 100f;
            return FX.Sub(PowerScore(kind, id, ST), FX.Mul((float)Pen(ref s, kind, id, PT), Sf(ST, SBI.H_Step)));
        }

        static bool IsS(ref RunSt s, int kind, int id, ArrayView<int> RT, ArrayView<int> ST)
        {
            if (id < 0) return false;
            int fl = Fl(kind, id, ST);
            if ((fl & SBI.F_Dance) != 0 && DanceOwned(ref s, RT) >= 2) return true;
            return (fl & SBI.F_S) != 0;
        }

        static bool IsA(int kind, int id, ArrayView<int> ST) => id >= 0 && (Fl(kind, id, ST) & SBI.F_A) != 0;

        /// <summary>BuildSynergy.ScoreAdjust。</summary>
        static float ScoreAdjust(ref RunSt s, int kind, int id, ArrayView<int> RT, ArrayView<int> ST)
        {
            if (id < 0) return 0f;
            float adj = 0f;
            if ((Fl(kind, id, ST) & SBI.F_NonCrit) != 0)
            {
                // EstimateCritRate
                float add = 0f;
                if (s.equippedWeaponId > 0) add = FX.Add(add, Sf(ST, ST[SBI.H_OItems] + s.equippedWeaponId * SBI.IStride + SBI.I_Crit));
                float n = 0f;
                for (int i = 0; i < s.nfx; i++)
                {
                    int ins = ST[ST[SBI.H_OItems] + RunStOps.GetFx(ref s, i) * SBI.IStride + SBI.I_Insight];
                    while (ins != 0)
                    {
                        int v = ins & 3;
                        if (v == 1) n = FX.Add(n, 0.05f);
                        else if (v == 2) n = FX.Add(n, 0.10f);
                        ins >>= 2;
                    }
                }
                add = FX.Add(add, n);
                if (s.chal.diff != 0) add = FX.Add(add, FX.Div(Chal.CritRatePctBonus(s.chal.bufT), 100f));   // BuildSynergy.cs:163 (〈急所読み〉)
                float crit = 0f;
                if (add > 0f) crit = add < 1f ? add : 1f;
                adj = FX.Sub(adj, FX.Mul(crit, Sf(ST, SBI.H_NonCritPen)));
            }
            // AxisAffinity
            float aff = 0f;
            int cfl = Fl(kind, id, ST);
            int ax = ST[Row(kind, id, ST) + 3];
            int supOwned = 0;
            if (ax > 0)
            {
                int owned = LootPool.CountAxisOwned(ref s, ax, RT);
                if (kind != ShopGpu.KindCons && kind != ShopGpu.KindDice && RunStOps.Owns(ref s, id)) owned--;
                if (ax == 8) supOwned = owned;
                if (owned > 0)
                {
                    float v = FX.Mul((float)owned, Sf(ST, SBI.H_AxisPer));
                    float cap = Sf(ST, SBI.H_AxisCap);
                    aff = cap < v ? cap : v;
                }
            }
            adj = FX.Add(adj, aff);
            // SupportAffinity (BuildSynergy.cs と 1-bit 一致)
            if (ax == 8 && (cfl & (SBI.F_SupA | SBI.F_SupB | SBI.F_SupEngine)) != 0)
            {
                int oi = ST[SBI.H_OItems];
                int wAtk = 2, wDef = 0, wPen = 0;
                if (s.equippedWeaponId > 0)
                {
                    int ws = ST[oi + s.equippedWeaponId * SBI.IStride + SBI.I_WStats];
                    if (ws != 0)
                    {
                        wAtk = ws & 0x3F;
                        bool p1 = s.weaponPlus > 0;
                        wDef = p1 ? ((ws >> 11) & 0x1F) : ((ws >> 6) & 0x1F);
                        wPen = p1 ? ((ws >> 23) & 0x7F) : ((ws >> 16) & 0x7F);
                    }
                }
                int cntA = 0, cntB = 0;
                bool hasHeavy = false, skippedSelf = false;
                for (int i = 0; i < s.nfx; i++)
                {
                    int fid = RunStOps.GetFx(ref s, i);
                    if (!skippedSelf && kind != ShopGpu.KindCons && kind != ShopGpu.KindDice && fid == id) { skippedSelf = true; continue; }
                    int ffl = ST[oi + fid * SBI.IStride + SBI.I_Fl];
                    if ((ffl & SBI.F_SupA) != 0) cntA++;
                    else if ((ffl & SBI.F_SupB) != 0) cntB++;
                    if ((ffl & SBI.F_SupHeavy) != 0) hasHeavy = true;
                }
                float sup = 0f;
                if ((cfl & SBI.F_SupA) != 0)
                {
                    float bA = FX.Mul((float)cntA, 0.04f);
                    if (bA > 0.16f) bA = 0.16f;
                    sup = FX.Add(sup, bA);
                    if (wAtk >= 7 || wPen >= 6) sup = FX.Add(sup, 0.03f);
                    if ((cfl & SBI.F_SupQuiver) != 0 && cntA == 0 && supOwned < 2) sup = FX.Sub(sup, 0.06f);
                    if (cntB >= 2 && cntA == 0) sup = FX.Sub(sup, 0.05f);
                }
                else if ((cfl & SBI.F_SupB) != 0)
                {
                    if ((cfl & SBI.F_SupHeavy) != 0)
                    {
                        if (cntB > 0) sup = FX.Add(sup, 0.10f);
                        else if (supOwned >= 1 || wDef >= 3) sup = FX.Add(sup, 0.04f);
                    }
                    else if ((cfl & SBI.F_SupNeedIron) != 0)
                    {
                        if (hasHeavy)
                        {
                            float bB = FX.Mul((float)cntB, 0.05f);
                            if (bB > 0.15f) bB = 0.15f;
                            sup = FX.Add(sup, bB);
                        }
                        else if (cntB == 0 && supOwned < 2)
                        {
                            sup = FX.Sub(sup, 0.04f);
                        }
                    }
                    else
                    {
                        if (hasHeavy)
                        {
                            float bB = FX.Mul((float)cntB, 0.05f);
                            if (bB > 0.15f) bB = 0.15f;
                            sup = FX.Add(sup, bB);
                        }
                        else if (cntB > 0)
                        {
                            float bB = FX.Mul((float)cntB, 0.04f);
                            if (bB > 0.12f) bB = 0.12f;
                            sup = FX.Add(sup, bB);
                        }
                        else if (supOwned >= 2)
                        {
                            sup = FX.Add(sup, 0.03f);
                        }
                    }
                    if (wDef >= 5) sup = FX.Add(sup, 0.05f);
                    else if (wDef >= 3) sup = FX.Add(sup, 0.03f);
                    if (cntA >= 2 && cntB == 0 && (cfl & SBI.F_SupFlexB) == 0) sup = FX.Sub(sup, 0.05f);
                }
                else if ((cfl & SBI.F_SupEngine) != 0)
                {
                    if (supOwned >= 2) sup = FX.Add(sup, 0.04f);
                }
                adj = FX.Add(adj, sup);
            }
            return adj;
        }

        static int DieDelta(ref RunSt s, int die, ArrayView<int> RT, ArrayView<int> ST) => ST[ST[SBI.H_ODieDelta] + s.equippedDiceId * RT[RTI.N_Dice] + die];

        /// <summary>InventoryPower.Compute → GetPowerBandRank。</summary>
        static int Band(ref RunSt s, ArrayView<int> RT, ArrayView<int> ST)
        {
            int sum = 0;
            int w = s.equippedWeaponId;
            if (w > 0)
            {
                sum += ST[ST[SBI.H_OItems] + w * SBI.IStride + SBI.I_Wtb];
                int sc = RawScore(ref s, ShopGpu.KindPassive, w, RT, ST); if (sc > 6) sc = 6; sum += sc;
            }
            {
                int sc = RawScore(ref s, ShopGpu.KindDice, s.equippedDiceId, RT, ST); if (sc > 6) sc = 6; sum += sc;
                sum += ST[ST[SBI.H_ODice] + s.equippedDiceId * SBI.DStride + SBI.D_RawRound];
            }
            for (int i = 0; i < s.nfx; i++)
            {
                int id = RunStOps.GetFx(ref s, i);
                if (id <= 0 || id == w) continue;
                bool dup = false;
                for (int j = 0; j < i; j++) if (RunStOps.GetFx(ref s, j) == id) dup = true;
                if (dup) continue;
                int sc = RawScore(ref s, ShopGpu.KindPassive, id, RT, ST); if (sc > 6) sc = 6; sum += sc;
            }
            for (int k = 0; k < s.junk.n; k++)
            {
                int c = Junk.Id(ref s.junk, k);
                bool dup = false;
                for (int j = 0; j < k; j++) if (Junk.Id(ref s.junk, j) == c) dup = true;
                if (dup) continue;
                int sc = ST[ST[SBI.H_OCons] + c * SBI.CStride + SBI.C_Raw]; if (sc > 6) sc = 6; sum += sc;
            }
            if (sum < 10) return 0;
            if (sum < 25) return 1;
            if (sum < 50) return 2;
            if (sum < 80) return 3;
            return 4;
        }

        static int DynMinScore(int b)
        {
            if (b <= 1) return 1;
            if (b <= 2) return 2;
            return 3;
        }

        static float DynMinPower(int b, ArrayView<int> ST)
        {
            if (b <= 1) return Sf(ST, SBI.H_Cut3);
            if (b <= 2) return Sf(ST, SBI.H_Cut2);
            return Sf(ST, SBI.H_Cut1);
        }

        static int SaleBonus(int disc, ArrayView<int> ST)
        {
            if (disc >= ST[SBI.H_SaleHi]) return 2;
            if (disc >= ST[SBI.H_SaleLo]) return 1;
            return 0;
        }

        /// <summary>TrySlotPower (Super の道)。 false = 対象外。</summary>
        static bool TrySlotPower(ref RunSt s, int i, int reserve, bool skipDeadVesca, out float pw, ArrayView<int> RT, ArrayView<int> PT, ArrayView<int> ST)
        {
            pw = 0f;
            ulong v = ShopGpu.GetSlotRaw(ref s.shop, i);
            if (ShopGpu.SlotSold(v)) return false;
            if (ShopGpu.EffectiveSlotPrice(ref s, i, RT) > s.coins - reserve) return false;
            int kind = ShopGpu.SlotKind(v), id = ShopGpu.SlotId(v);
            if (skipDeadVesca && kind == ShopGpu.KindPassive && id > 0 && (RT[RT[RTI.O_Items] + id * RTI.ItemStride + RTI.IF_Flags] & RTI.FlagDeadVesca) != 0) return false;
            if (kind == ShopGpu.KindWeapon) return false;   // botBuysWeapons = false (Check)
            float step = Sf(ST, SBI.H_Step);
            if (kind == ShopGpu.KindDice && DieDelta(ref s, id, RT, ST) <= 0) return false;
            if (kind == ShopGpu.KindDice && (Fl(kind, id, ST) & SBI.F_Learned) == 0)
            {
                int raw = DieDelta(ref s, id, RT, ST);
                if (raw <= 0) return false;
                int p = raw > 4 ? 4 : raw;
                pw = Sf(ST, ST[SBI.H_OBoot] + p);
            }
            else
            {
                pw = FX.Add(FX.Add(BuyScore(ref s, kind, id, RT, PT, ST), 0f), ScoreAdjust(ref s, kind, id, RT, ST));
                if (kind == ShopGpu.KindDice) pw = FX.Sub(pw, PowerScore(ShopGpu.KindDice, s.equippedDiceId, ST));   // v3.partDelta
            }
            pw = FX.Add(pw, FX.Mul((float)SaleBonus(ShopGpu.SlotDiscPct(v), ST), step));
            return true;
        }

        /// <summary>InventoryPower.SimulateAddItemDelta。</summary>
        static int AddDelta(ref RunSt s, int kind, int id, ArrayView<int> RT, ArrayView<int> ST)
        {
            if (id < 0) return 0;
            if (kind == ShopGpu.KindDice) { int d = DieDelta(ref s, id, RT, ST); return d > 0 ? d : 0; }
            if (kind != ShopGpu.KindCons)
            {
                if (id == s.equippedWeaponId) return 0;
                if (RunStOps.Owns(ref s, id)) return 0;
            }
            if (kind == ShopGpu.KindCons && Junk.Has(ref s.junk, id)) return 0;   // ownedPassiveItems.Contains
            int delta = RawScore(ref s, kind, id, RT, ST);
            if (delta > 6) delta = 6;
            if (kind != ShopGpu.KindCons && (Fl(kind, id, ST) & SBI.F_Weapon) != 0)
            {
                int cw = s.equippedWeaponId > 0 ? ST[ST[SBI.H_OItems] + s.equippedWeaponId * SBI.IStride + SBI.I_Wtb] : 0;
                delta += ST[ST[SBI.H_OItems] + id * SBI.IStride + SBI.I_Wtb] - cw;
            }
            return delta;
        }

        /// <summary>Buy (AutoRunner.DoShop の局所関数)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static bool Buy(ref RunSt s, int i, int reserve, ArrayView<int> RT, ArrayView<int> ST)
        {
            ulong v = ShopGpu.GetSlotRaw(ref s.shop, i);
            if (ShopGpu.SlotSold(v) || ShopGpu.EffectiveSlotPrice(ref s, i, RT) > s.coins - reserve) return false;
            int before = s.coins;
            ShopGpu.TryBuy(ref s, i, RT);
            if (ST[SBI.H_Trace] != 0) Interop.WriteLine("  buy slot={0} kind={1} id={2} coins {3} -> {4}", i, ShopGpu.SlotKind(v), ShopGpu.SlotId(v), before, s.coins);
            if (ShopGpu.SlotKind(v) == ShopGpu.KindMaterial) return s.coins < before;
            return ShopGpu.SlotSold(ShopGpu.GetSlotRaw(ref s.shop, i));
        }
        static bool Buy(ref RunSt s, int i, ArrayView<int> RT, ArrayView<int> ST) => Buy(ref s, i, 0, RT, ST);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static bool BuyPriorityPass(ref RunSt s, float minPower, int reserve, bool skipDeadVesca, ArrayView<int> RT, ArrayView<int> PT, ArrayView<int> ST)
        {
            float dyn = DynMinPower(Band(ref s, RT, ST), ST);
            float eff = minPower > dyn ? minPower : dyn;
            int bestIdx = -1; float bestPower = float.MinValue, bestEff = float.MinValue;
            for (int i = 0; i < s.shop.slotCount; i++)
            {
                if (!TrySlotPower(ref s, i, reserve, skipDeadVesca, out float pw, RT, PT, ST)) continue;
                if (pw < eff) continue;
                ulong v = ShopGpu.GetSlotRaw(ref s.shop, i);
                int delta = AddDelta(ref s, ShopGpu.SlotKind(v), ShopGpu.SlotId(v), RT, ST);
                int price = ShopGpu.SlotPrice(v);
                float ce = price <= 0 ? FX.Mul((float)delta, 100f) : FX.Div((float)delta, (float)price);
                bool better = pw > bestPower || (pw == bestPower && ce > bestEff);
                if (bestIdx < 0) better = true;
                if (better) { bestPower = pw; bestEff = ce; bestIdx = i; }
            }
            if (bestIdx < 0) return false;
            return Buy(ref s, bestIdx, reserve, RT, ST);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static bool BuyRanked(ref RunSt s, int k, int coinGate, int reserve, bool skipDeadVesca, ArrayView<int> RT, ArrayView<int> PT, ArrayView<int> ST)
        {
            if (s.coins <= coinGate) return false;
            int best = -1; float bestPw = float.MinValue;
            float cut3 = Sf(ST, SBI.H_Cut3);
            for (int i = 0; i < s.shop.slotCount; i++)
            {
                ulong v = ShopGpu.GetSlotRaw(ref s.shop, i);
                if (ShopGpu.SlotSold(v) || ShopGpu.SlotKind(v) != k) continue;
                if (!TrySlotPower(ref s, i, reserve, skipDeadVesca, out float pw, RT, PT, ST)) continue;
                if (pw < cut3) continue;
                if (pw > bestPw) { bestPw = pw; best = i; }
            }
            return best >= 0 && Buy(ref s, best, reserve, RT, ST);
        }

        /// <summary>BuyKind (武器は WouldBuyWeapon = false で買わない)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static bool BuyKind(ref RunSt s, int k, int reserve, ArrayView<int> RT, ArrayView<int> ST)
        {
            if (k == ShopGpu.KindWeapon) return false;
            for (int i = 0; i < s.shop.slotCount; i++)
            {
                ulong v = ShopGpu.GetSlotRaw(ref s.shop, i);
                if (!ShopGpu.SlotSold(v) && ShopGpu.SlotKind(v) == k && Buy(ref s, i, reserve, RT, ST)) return true;
            }
            return false;
        }

        static int ConsCount(ref RunSt s, int flagMask, ArrayView<int> RT, ArrayView<int> ST)
        {
            int n = 0, nc = RT[RTI.N_Cons];
            for (int c = 0; c < nc; c++)
            {
                int cnt = RunStOps.GetCons(ref s, c);
                if (cnt == 0) continue;
                if (flagMask == 0 || (ST[ST[SBI.H_OCons] + c * SBI.CStride + SBI.C_Fl] & flagMask) != 0) n += cnt;
            }
            return n;
        }

        /// <summary>BuyHeal (flagMask = 回復) / BuyBestDefensive (回復 + シールド): 買える中で段の最も高い 1 本。</summary>
        static bool BuyBestCons(ref RunSt s, int flagMask, int reserve, ArrayView<int> RT, ArrayView<int> ST)
        {
            int bestIdx = -1, bestTier = 0;
            for (int i = 0; i < s.shop.slotCount; i++)
            {
                ulong v = ShopGpu.GetSlotRaw(ref s.shop, i);
                if (ShopGpu.SlotSold(v) || ShopGpu.SlotKind(v) != ShopGpu.KindCons) continue;
                int id = ShopGpu.SlotId(v); if (id < 0) continue;
                int o = ST[SBI.H_OCons] + id * SBI.CStride;
                if ((ST[o + SBI.C_Fl] & flagMask) == 0) continue;
                if (ShopGpu.SlotPrice(v) > s.coins - reserve) continue;
                int t = ST[o + SBI.C_Tier];
                if (t > bestTier) { bestTier = t; bestIdx = i; }
            }
            return bestIdx >= 0 && Buy(ref s, bestIdx, reserve, RT, ST);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static bool EnsureHealStock(ref RunSt s, int reserve, ArrayView<int> RT, ArrayView<int> ST)
        {
            if (ConsCount(ref s, SBI.F_Heal, RT, ST) > 0) return false;
            if (BuyBestCons(ref s, SBI.F_Heal, reserve, RT, ST)) return true;
            return BuyKind(ref s, ShopGpu.KindCons, reserve, RT, ST);
        }

        /// <summary>AxisRerollFocus (寄せる軸なし)。 0 = 通常のリロール。</summary>
        static int AxisFocus(ref RunSt s, int need, ArrayView<int> RT)
        {
            if (s.coins < need + ShopGpu.AxisRerollSurchargeFor(ref s, RT)) return 0;
            if (s.shop.freeRerollUsed == 0 && RunStOps.Owns(ref s, RT[RTI.ID_MacroLetter])) return 0;
            int best = 0, bestD = 0;
            for (int i = 0; i < s.lockCount; i++)
            {
                int ax = RunStOps.GetLockedAxis(ref s, i);
                int d = LootPool.CountAxisOwned(ref s, ax, RT);
                if (d > bestD) { bestD = d; best = ax; }
            }
            return bestD >= 3 ? best : 0;   // AxisFocusRerollMinDepth
        }

        /// <summary>AuditedReroll。 need &lt; 0 = 軸を考えない。 reserve &gt; 0 のときは温存額を割る有料リロールを弾く。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static bool Reroll(ref RunSt s, int need, int reserve, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> ST)
        {
            int rp = ShopGpu.CurrentRerollPrice(ref s.shop);
            bool letterFree = s.shop.freeRerollUsed == 0 && RunStOps.Owns(ref s, RT[RTI.ID_MacroLetter]);
            if (reserve > 0 && !letterFree && (rp <= 0 || s.coins - rp < reserve)) return false;
            int effNeed = need;
            if (reserve > 0 && effNeed >= 0 && effNeed < rp + reserve) effNeed = rp + reserve;
            int focus = effNeed >= 0 ? AxisFocus(ref s, effNeed, RT) : 0;
            int cap = ST[SBI.H_RerollCap];
            bool ok = (cap < 0 || s.shop.rerollCount < cap) && ShopGpu.TryReroll(ref s, focus, RT, RK);   // ShopManager.RerollHardCap
            if (ST[SBI.H_Trace] != 0) Interop.WriteLine("  reroll need={0} focus={1} ok={2} coins={3}", effNeed, focus, ok ? 1 : 0, s.coins);
            return ok;
        }
        static bool Reroll(ref RunSt s, int need, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> ST) => Reroll(ref s, need, 0, RT, RK, ST);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void StockDefensive(ref RunSt s, int cap, int reserve, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> ST)
        {
            int guard = 24;
            int defRes = 8 > reserve ? 8 : reserve;
            while (ConsCount(ref s, SBI.F_Heal | SBI.F_Shield, RT, ST) < cap && guard-- > 0)
            {
                if (BuyBestCons(ref s, SBI.F_Heal | SBI.F_Shield, reserve, RT, ST)) continue;
                int rp = ShopGpu.CurrentRerollPrice(ref s.shop);
                if (rp <= 0 || s.coins < rp + defRes) break;
                int before = s.coins;
                Reroll(ref s, rp + defRes, reserve, RT, RK, ST);
                if (s.coins >= before) break;
            }
        }

        static bool OwnsAnyS(ref RunSt s, ArrayView<int> RT, ArrayView<int> ST)
        {
            for (int i = 0; i < s.nfx; i++) if (IsS(ref s, ShopGpu.KindPassive, RunStOps.GetFx(ref s, i), RT, ST)) return true;
            for (int k = 0; k < s.junk.n; k++) if (IsS(ref s, ShopGpu.KindCons, Junk.Id(ref s.junk, k), RT, ST)) return true;
            int nc = RT[RTI.N_Cons];
            for (int c = 0; c < nc; c++) if (RunStOps.GetCons(ref s, c) > 0 && IsS(ref s, ShopGpu.KindCons, c, RT, ST)) return true;
            return false;
        }

        static bool OwnsAnyA(ref RunSt s, ArrayView<int> ST)
        {
            for (int i = 0; i < s.nfx; i++) if (IsA(ShopGpu.KindPassive, RunStOps.GetFx(ref s, i), ST)) return true;
            for (int k = 0; k < s.junk.n; k++) if (IsA(ShopGpu.KindCons, Junk.Id(ref s.junk, k), ST)) return true;
            return false;
        }

        static bool ShelfHas(ref RunSt s, bool wantS, bool skipDeadVesca, ArrayView<int> RT, ArrayView<int> ST)
        {
            for (int i = 0; i < s.shop.slotCount; i++)
            {
                ulong v = ShopGpu.GetSlotRaw(ref s.shop, i);
                if (ShopGpu.SlotSold(v)) continue;
                int k = ShopGpu.SlotKind(v), id = ShopGpu.SlotId(v);
                if (skipDeadVesca && k == ShopGpu.KindPassive && id > 0 && (RT[RT[RTI.O_Items] + id * RTI.ItemStride + RTI.IF_Flags] & RTI.FlagDeadVesca) != 0) continue;
                if (wantS ? IsS(ref s, k, id, RT, ST) : IsA(k, id, ST)) return true;
            }
            return false;
        }

        static bool HasUnaffordablePriority(ref RunSt s, bool skipDeadVesca, ArrayView<int> RT, ArrayView<int> PT, ArrayView<int> ST)
        {
            int dyn = DynMinScore(Band(ref s, RT, ST));
            for (int i = 0; i < s.shop.slotCount; i++)
            {
                ulong v = ShopGpu.GetSlotRaw(ref s.shop, i);
                if (ShopGpu.SlotSold(v)) continue;
                int kind = ShopGpu.SlotKind(v), id = ShopGpu.SlotId(v);
                if (skipDeadVesca && kind == ShopGpu.KindPassive && id > 0 && (RT[RT[RTI.O_Items] + id * RTI.ItemStride + RTI.IF_Flags] & RTI.FlagDeadVesca) != 0) continue;
                if (ShopGpu.SlotPrice(v) <= s.coins) continue;
                if (id < 0) continue;
                int sc = Score(ref s, kind, id, RT, PT, ST);
                if (sc + SaleBonus(ShopGpu.SlotDiscPct(v), ST) >= dyn) return true;
            }
            return false;
        }

        /// <summary>SellOneScore0: 秘宝の並び (fx と、 その間に入った消耗品 junk) を本物の順に見て、 点 0 以下の売れる品を 1 つ売る。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static bool SellOneScore0(ref RunSt s, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> ST)
        {
            int j = 0;
            for (int i = 0; i <= s.nfx; i++)
            {
                // fx[i] の前にある消耗品
                while (j < s.junk.n && Junk.Pos(ref s.junk, j) == i)
                {
                    int c = Junk.Id(ref s.junk, j);
                    int co = ST[SBI.H_OCons] + c * SBI.CStride;
                    int cfl = ST[co + SBI.C_Fl];
                    if ((cfl & SBI.F_CanSell) != 0 && (cfl & SBI.F_SellNothing) == 0 && ST[co + SBI.C_Raw] <= 0)
                    {
                        int cp = RunRng.Range(ref s.rng, RK, GpuSim.RK.ShopSellPrice, ST[co + SBI.C_SellMin], ST[co + SBI.C_SellMax] + 1);
                        Junk.RemoveAt(ref s.junk, j);
                        if (cp > 0) s.coins += cp;
                        return true;
                    }
                    j++;
                }
                if (i == s.nfx) break;
                int id = RunStOps.GetFx(ref s, i);
                if (id <= 0 || id == s.equippedWeaponId) continue;
                int fl = ST[ST[SBI.H_OItems] + id * SBI.IStride + SBI.I_Fl];
                if ((fl & SBI.F_CanSell) == 0 || (fl & SBI.F_SellNothing) != 0) continue;
                if (Score(ref s, ShopGpu.KindPassive, id, RT, PT, ST) > 0) continue;
                // BotSelling.TrySellFromBot → ShopManager.TrySell (Passive)
                int io = RT[RTI.O_Items] + id * RTI.ItemStride;
                int price = RunRng.Range(ref s.rng, RK, GpuSim.RK.ShopSellPrice, RT[io + RTI.IF_SellMin], RT[io + RTI.IF_SellMax] + 1);
                RunFlow.RemovePassiveAt(ref s, i);
                if (price > 0) s.coins += price;
                return true;
            }
            return false;
        }

        /// <summary>AutoRunner.DoShopTerminals。 minReserve &gt; 0 のときは温存額を引き上げる (深さ 7 の門の転移 300G)。</summary>
        static void Terminals(ref RunSt s, int minReserve, ArrayView<int> RT, UltraCtx u)
        {
            int reserve = RT[RT[RTI.O_Bot] + BotK.ShopReserve];
            if (minReserve > reserve) reserve = minReserve;
            for (int guard = 0; guard < 3; guard++)
            {
                ulong offers = 0; int n = 0, i0 = 0, i1 = 0, i2 = 0;
                for (int i = 0; i < s.shop.termCount; i++)
                {
                    int ts = ShopGpu.GetTermRaw(ref s.shop, i);
                    if (ShopGpu.TermSold(ts) || s.coins - ShopGpu.TermPrice(ts) < reserve) continue;
                    offers |= (ulong)(uint)ShopGpu.TermTid(ts) << (n * 8);
                    if (n == 0) i0 = i; else if (n == 1) i1 = i; else i2 = i;
                    n++;
                }
                if (n == 0) break;
                int pick = TermBot.ChooseReward(ref s, offers, n, RT, 1, u);
                if (pick < 0) break;
                int at = i0; if (pick == 1) at = i1; else if (pick == 2) at = i2;
                int buyTid = ShopGpu.TermTid(ShopGpu.GetTermRaw(ref s.shop, at));
                if (!ShopGpu.ShopBuyTerminal(ref s, at)) break;
                DiagGpu.RecordTermEvent(u.Diag, buyTid, DiagIdx.TM_ShopBought);
            }
            int pt = TermBot.PruneTarget(ref s, RT);
            if (pt >= 0 && s.deckCount > RT[RTI.C_MinDeckSize] && s.coins - ShopGpu.TerminalRemovePrice(ref s, RT) >= reserve)
            {
                int remTid = RunStOps.GetDeck(ref s, pt);
                if (ShopGpu.ShopRemoveTerminal(ref s, pt, RT)) DiagGpu.RecordTermEvent(u.Diag, remTid, DiagIdx.TM_ShopRemoved);
            }
        }
        static void Terminals(ref RunSt s, ArrayView<int> RT, UltraCtx u) => Terminals(ref s, 0, RT, u);

        /// <summary>Super 専用 Terminals (UltraGpu 参照なし・u.mode == 0 と 1-bit 同一)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void TerminalsSuper(ref RunSt s, int minReserve, ArrayView<int> RT, ArrayView<ulong> diag)
        {
            int reserve = RT[RT[RTI.O_Bot] + BotK.ShopReserve];
            if (minReserve > reserve) reserve = minReserve;
            for (int guard = 0; guard < 3; guard++)
            {
                ulong offers = 0; int n = 0, i0 = 0, i1 = 0, i2 = 0;
                for (int i = 0; i < s.shop.termCount; i++)
                {
                    int ts = ShopGpu.GetTermRaw(ref s.shop, i);
                    if (ShopGpu.TermSold(ts) || s.coins - ShopGpu.TermPrice(ts) < reserve) continue;
                    offers |= (ulong)(uint)ShopGpu.TermTid(ts) << (n * 8);
                    if (n == 0) i0 = i; else if (n == 1) i1 = i; else i2 = i;
                    n++;
                }
                if (n == 0) break;
                int pick = TermBot.ChooseRewardSuper(ref s, offers, n, RT);
                if (pick < 0) break;
                int at = i0; if (pick == 1) at = i1; else if (pick == 2) at = i2;
                int buyTid = ShopGpu.TermTid(ShopGpu.GetTermRaw(ref s.shop, at));
                if (!ShopGpu.ShopBuyTerminal(ref s, at)) break;
                DiagGpu.RecordTermEvent(diag, buyTid, DiagIdx.TM_ShopBought);
            }
            int pt = TermBot.PruneTarget(ref s, RT);
            if (pt >= 0 && s.deckCount > RT[RTI.C_MinDeckSize] && s.coins - ShopGpu.TerminalRemovePrice(ref s, RT) >= reserve)
            {
                int remTid = RunStOps.GetDeck(ref s, pt);
                if (ShopGpu.ShopRemoveTerminal(ref s, pt, RT)) DiagGpu.RecordTermEvent(diag, remTid, DiagIdx.TM_ShopRemoved);
            }
        }

        static bool CanSpendMaterials(ref RunSt s, ArrayView<int> RT)
        {
            if (RunFlow.WeaponUpgradeCost(ref s, RT) != int.MaxValue) return true;
            for (int i = 0; i < s.deckCount; i++)
                if ((RT[RT[RTI.O_Terms] + RunStOps.GetDeck(ref s, i) * RTI.TermStride + RTI.TF_Flags] & RTI.TFlagCanUp) != 0) return true;
            return false;
        }

        /// <summary>[まとめ 9] DoShopRl の BuyEssentials (AutoRunner.Rl.cs:145): 回復を 2〜3 本・強化の素材を値まで (1 枠 6 回まで)・強い賽。</summary>
        static void UltraEssentials(ref RunSt s, ArrayView<int> RT, ArrayView<int> ST)
        {
            int nCons = RT[RTI.N_Cons], oCons = RT[RTI.O_Cons];
            int healCount = 0;
            for (int c = 0; c < nCons; c++) if (RT[oCons + c * RTI.ConsStride + RTI.CF_Fam] == 1) healCount += RunStOps.GetCons(ref s, c);
            int wantHeals = s.depth >= 5 ? 3 : 2;
            for (int i = 0; i < s.shop.slotCount && healCount < wantHeals; i++)
            {
                ulong v = ShopGpu.GetSlotRaw(ref s.shop, i);
                if (ShopGpu.SlotSold(v) || ShopGpu.SlotKind(v) != ShopGpu.KindCons) continue;
                int id = ShopGpu.SlotId(v);
                if (id < 0 || RT[oCons + id * RTI.ConsStride + RTI.CF_Fam] != 1) continue;
                if (Buy(ref s, i, RT, ST)) healCount++;
            }
            int upg = RunFlow.WeaponUpgradeCost(ref s, RT);
            if (upg > 0 && upg != int.MaxValue)
                for (int i = 0; i < s.shop.slotCount; i++)
                {
                    if (ShopGpu.SlotKind(ShopGpu.GetSlotRaw(ref s.shop, i)) != ShopGpu.KindMaterial) continue;
                    int guard = 0;
                    while (s.weaponMaterials < upg && guard++ < 6 && Buy(ref s, i, RT, ST)) { }
                }
            for (int i = 0; i < s.shop.slotCount; i++)
            {
                ulong v = ShopGpu.GetSlotRaw(ref s.shop, i);
                if (!ShopGpu.SlotSold(v) && ShopGpu.SlotKind(v) == ShopGpu.KindDice && DieDelta(ref s, ShopGpu.SlotId(v), RT, ST) > 0) Buy(ref s, i, RT, ST);
            }
        }

        /// <summary>[まとめ 9] 口 1: DoShopRl (AutoRunner.Rl.cs:138) の最大 25 手。 寄せる軸・禁止の品は無い (見張り)・_shopReserve は 0 (Super の道でしか書かれない)。</summary>
        static void UltraShop(ref RunSt s, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> ST, UltraCtx u)
        {
            bool attOn = u.attLoaded != 0;
            bool unshackled = attOn && (u.attFlags & AWI.FlagShop) != 0;
            bool unshackledFull = attOn && (u.attFlags & AWI.FlagShopFull) != 0;
            bool unshackledTermExch = attOn && (u.attFlags & AWI.FlagShopTermExch) != 0;
            if (!unshackled) UltraEssentials(ref s, RT, ST);
            int i = u.i, fo = i * UltraGpu.FStride;
            int oItems = RT[RTI.O_Items], oCons = RT[RTI.O_Cons], oDice = RT[RTI.O_Dice];
            int nCons = RT[RTI.N_Cons];
            int oPassIdx = u.UT[UTI.O_ItemPassIdx], oConsTok = u.UT[UTI.O_ConsTokIdx], oDieTok = u.UT[UTI.O_DieTokIdx];
            int rrCap = u.UT[UTI.C_RerollCap];
            int maxSteps = unshackled ? 32 : 25;
            int matBuys = 0;
            bool termRemoved = false;

            for (int step = 0; step < maxSteps; step++)
            {
                int over = 0;
                int nOwn = UltraGpu.PutState(ref s, RT, u, i, ref over);
                int affordable = s.coins;
                float affDen = affordable > 1 ? (float)affordable : 1f;
                float rrNorm = s.shop.rerollCount / 5f;

                int healCount = 0;
                if (unshackled)
                {
                    for (int c = 0; c < nCons; c++)
                        if (RT[oCons + c * RTI.ConsStride + RTI.CF_Fam] == 1) healCount += RunStOps.GetCons(ref s, c);
                }
                int wantHeals = s.depth >= 5 ? 3 : 2;
                int upgCost = unshackled ? RunFlow.WeaponUpgradeCost(ref s, RT) : int.MaxValue;
                bool canSpendMat = unshackled && CanSpendMaterials(ref s, RT);

                int nc = 0, bestIdx = -1; float bestH = float.NegativeInfinity;
                for (int k = 0; k < s.shop.slotCount; k++)
                {
                    ulong v = ShopGpu.GetSlotRaw(ref s.shop, k);
                    if (ShopGpu.SlotSold(v)) continue;
                    int price = ShopGpu.EffectiveSlotPrice(ref s, k, RT);
                    if (price > affordable) continue;
                    int kind = ShopGpu.SlotKind(v);
                    int id = ShopGpu.SlotId(v);

                    if (kind == ShopGpu.KindPassive || kind == ShopGpu.KindCons)
                    {
                        if (id < 0) continue;
                        if (nc >= UltraGpu.MaxCands - 2) { over |= UltraGpu.FlagCandsOver; break; }
                        bool isPass = kind == ShopGpu.KindPassive;
                        bool isHeal = false, isTactic = false, ranked = false, inLock = false, newSlot = false;
                        float rarity = 0f, axisCnt = 0f, scoreFeat = 0f, wants = 0f, bs = 0f;
                        int tier = 0;
                        if (isPass)
                        {
                            int io = oItems + id * RTI.ItemStride;
                            int ax = RT[io + RTI.IF_Axis];
                            ranked = ax >= 1 && ax <= 8;
                            inLock = ranked && UltraGpu.IsAxisLocked(ref s, ax);
                            newSlot = ranked && !inLock && s.lockCount < ItemSystem.AxisPool.LockSlots;
                            rarity = (RT[io + RTI.IF_Rarity] + 1) / 4f;
                            if (ranked) axisCnt = LootPool.CountAxisOwned(ref s, ax, RT) / 10f;
                            bs = PassBot.BuyScore(ref s, id, RT, PT);
                            scoreFeat = FX.Div(bs, 10f);
                            wants = PassBot.WantsPassive(ref s, id, RT) ? 1f : 0f;
                        }
                        else
                        {
                            int cbo = oCons + id * RTI.ConsStride;
                            int fam = RT[cbo + RTI.CF_Fam];
                            isHeal = fam == 1; isTactic = fam == 4;
                            rarity = (RT[cbo + RTI.CF_Rarity] + 1) / 4f;
                            tier = RT[cbo + RTI.CF_Tier];
                            scoreFeat = tier / 4f;
                        }
                        bool essHeal = unshackled && isHeal && healCount < wantHeals;
                        u.I[i * UltraGpu.MaxCands + nc] = k;
                        u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = (ushort)(isPass ? u.UT[oPassIdx + id] : (attOn ? u.UT[oConsTok + id] : 0));
                        int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                        u.F[f + 0] = 0.25f; u.F[f + 1] = rarity; u.F[f + 2] = -price / 50f; u.F[f + 3] = ranked ? 1f : 0f; u.F[f + 4] = axisCnt;
                        u.F[f + 5] = inLock ? 1f : 0f; u.F[f + 6] = newSlot ? 1f : 0f; u.F[f + 7] = (isPass && !ranked) ? 1f : 0f; u.F[f + 8] = scoreFeat; u.F[f + 9] = 0f; u.F[f + 10] = wants;
                        u.F[f + 11] = isPass ? 0f : 0.25f; u.F[f + 12] = isHeal ? 1f : 0f; u.F[f + 13] = rrNorm;
                        u.F[f + 14] = unshackled ? (price / affDen) : 0f;
                        u.F[f + 15] = unshackled ? (s.coins - price >= 60 ? 1f : 0f) : 0f;
                        u.F[f + 16] = (unshackled && !isPass && isTactic) ? 1f : 0f;
                        u.F[f + 17] = (unshackled && !isPass) ? (healCount / 4f) : 0f;
                        u.F[f + 18] = essHeal ? 1f : 0f;
                        u.F[f + 19] = essHeal ? 4.0f : 0f;
                        float h = -100f;
                        if (essHeal) h = 50f;
                        else if (isPass && wants > 0.5f) h = FX.Add(FX.Sub(bs, FX.Mul((float)price, 0.02f)), 10f);
                        else if (!isPass && !isHeal && !isTactic && s.coins >= price + 12) h = 1f + tier;
                        if (h > bestH) { bestH = h; bestIdx = nc; }
                        nc++;
                    }
                    else if (unshackled && kind == ShopGpu.KindDice)
                    {
                        if (id < 0 || id == s.equippedDiceId) continue;
                        if (nc >= UltraGpu.MaxCands - 2) { over |= UltraGpu.FlagCandsOver; break; }
                        int synAx = ST[ST[SBI.H_ODice] + id * SBI.DStride + SBI.D_SynAx];
                        bool ranked = synAx >= 1 && synAx <= 8;
                        bool inLock = ranked && UltraGpu.IsAxisLocked(ref s, synAx);
                        float rarity = (RT[oDice + id * RTI.DieStride + RTI.DF_Rarity] + 1) / 4f;
                        float axisCnt = ranked ? LootPool.CountAxisOwned(ref s, synAx, RT) / 10f : 0f;
                        int dDelta = DieDelta(ref s, id, RT, ST);
                        float dClamped = dDelta / 3f;
                        if (dClamped < -2f) dClamped = -2f; else if (dClamped > 2f) dClamped = 2f;

                        u.I[i * UltraGpu.MaxCands + nc] = k;
                        u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = (ushort)u.UT[oDieTok + id];
                        int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                        u.F[f + 0] = 0.125f; u.F[f + 1] = rarity; u.F[f + 2] = -price / 50f; u.F[f + 3] = ranked ? 1f : 0f; u.F[f + 4] = axisCnt;
                        u.F[f + 5] = inLock ? 1f : 0f; u.F[f + 6] = 0f; u.F[f + 7] = 0f; u.F[f + 8] = dClamped; u.F[f + 9] = 0f; u.F[f + 10] = dDelta > 0 ? 1f : 0f;
                        u.F[f + 11] = 0.50f; u.F[f + 12] = 0f; u.F[f + 13] = rrNorm;
                        u.F[f + 14] = price / affDen; u.F[f + 15] = s.coins - price >= 60 ? 1f : 0f;
                        u.F[f + 16] = 0f; u.F[f + 17] = 0f; u.F[f + 18] = 0f;
                        u.F[f + 19] = dDelta > 0 ? 3.8f : -1.2f;
                        float h = dDelta > 0 ? (40f + dDelta) : -100f;
                        if (h > bestH) { bestH = h; bestIdx = nc; }
                        nc++;
                    }
                    else if (unshackled && kind == ShopGpu.KindMaterial)
                    {
                        if (!canSpendMat) continue;
                        if (nc >= UltraGpu.MaxCands - 2) { over |= UltraGpu.FlagCandsOver; break; }
                        int need1 = (upgCost > 0 && upgCost != int.MaxValue) ? (upgCost > s.weaponMaterials ? upgCost - s.weaponMaterials : 0) : 0;
                        bool essMat = need1 > 0 && matBuys < 6;
                        float needF = need1 / 5f; if (needF > 2f) needF = 2f;
                        float matF = s.weaponMaterials / 10f; if (matF > 2f) matF = 2f;

                        u.I[i * UltraGpu.MaxCands + nc] = k;
                        u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = AWI.TokShopMaterial;
                        int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                        u.F[f + 0] = 0.125f; u.F[f + 1] = 0.25f; u.F[f + 2] = -price / 50f;
                        u.F[f + 3] = 0f; u.F[f + 4] = 0f; u.F[f + 5] = 0f; u.F[f + 6] = 0f; u.F[f + 7] = 0f;
                        u.F[f + 8] = needF; u.F[f + 9] = matBuys / 6f; u.F[f + 10] = essMat ? 1f : 0f;
                        u.F[f + 11] = 0.75f; u.F[f + 12] = 0f; u.F[f + 13] = rrNorm;
                        u.F[f + 14] = price / affDen; u.F[f + 15] = s.coins - price >= 60 ? 1f : 0f;
                        u.F[f + 16] = upgCost != int.MaxValue ? 1f : 0f; u.F[f + 17] = matF; u.F[f + 18] = 0f;
                        u.F[f + 19] = essMat ? 3.9f : -1.5f;
                        float h = essMat ? 45f : -100f;
                        if (h > bestH) { bestH = h; bestIdx = nc; }
                        nc++;
                    }
                }
                if (unshackledFull)
                {
                    int dDepth = s.depth < 0 ? 0 : s.depth > 8 ? 8 : s.depth;
                    int packPrice = ShopGpu.ProvisionPackPrice(ref s, RT);
                    if (s.shop.provLeft > 0 && s.provision < s.provisionCap && packPrice <= affordable)
                    {
                        if (nc >= UltraGpu.MaxCands - 2) over |= UltraGpu.FlagCandsOver;
                        else
                        {
                            float floorEff = Sf(ST, ST[SBI.H_OProvFloor] + dDepth);
                            bool lowProv = (float)s.provision <= floorEff;
                            float provRatio = s.provisionCap > 0 ? FX.Div((float)s.provision, (float)s.provisionCap) : 1f;
                            u.I[i * UltraGpu.MaxCands + nc] = -3;
                            u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = AWI.TokShopProvPack;
                            int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                            u.F[f + 0] = 0.125f; u.F[f + 1] = 0.50f; u.F[f + 2] = -packPrice / 50f;
                            u.F[f + 3] = 0f; u.F[f + 4] = 0f; u.F[f + 5] = 0f; u.F[f + 6] = 0f; u.F[f + 7] = 0f;
                            u.F[f + 8] = provRatio; u.F[f + 9] = FX.Div(floorEff, 15f); u.F[f + 10] = lowProv ? 1f : 0f;
                            u.F[f + 11] = 0.875f; u.F[f + 12] = 0f; u.F[f + 13] = rrNorm;
                            u.F[f + 14] = packPrice / affDen; u.F[f + 15] = s.coins - packPrice >= 60 ? 1f : 0f;
                            u.F[f + 16] = 0f; u.F[f + 17] = 0f; u.F[f + 18] = 0f;
                            u.F[f + 19] = lowProv ? 4.2f : -0.8f;
                            float h = lowProv ? 55f : -100f;
                            if (h > bestH) { bestH = h; bestIdx = nc; }
                            nc++;
                        }
                    }

                    int lureCid = RT[RTI.ID_LureCons];
                    if (lureCid >= 0 && s.depth >= 0 && s.depth <= 8 && (ST[SBI.H_Wanderer] & (1 << dDepth)) != 0)
                    {
                        int lurePrice = ShopGpu.ShopLurePrice;
                        int ownedLures = RunStOps.GetCons(ref s, lureCid);
                        if (ownedLures < 2 && s.coins >= lurePrice && Chal.CanCarryMoreCons(ref s) && u.UT[u.UT[UTI.O_ConsBanned] + lureCid] == 0)
                        {
                            if (nc >= UltraGpu.MaxCands - 2) over |= UltraGpu.FlagCandsOver;
                            else
                            {
                                u.I[i * UltraGpu.MaxCands + nc] = -4;
                                u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = AWI.TokShopLure;
                                int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                                u.F[f + 0] = 0.125f; u.F[f + 1] = 0.25f; u.F[f + 2] = -lurePrice / 50f;
                                u.F[f + 3] = 0f; u.F[f + 4] = 0f; u.F[f + 5] = 0f; u.F[f + 6] = 0f; u.F[f + 7] = 0f;
                                u.F[f + 8] = ownedLures / 2f; u.F[f + 9] = 0f; u.F[f + 10] = 1f;
                                u.F[f + 11] = 1.0f; u.F[f + 12] = 0f; u.F[f + 13] = rrNorm;
                                u.F[f + 14] = lurePrice / affDen; u.F[f + 15] = s.coins - lurePrice >= 60 ? 1f : 0f;
                                u.F[f + 16] = 0f; u.F[f + 17] = 0f; u.F[f + 18] = 0f;
                                u.F[f + 19] = 1.4f;
                                float h = 5f;
                                if (h > bestH) { bestH = h; bestIdx = nc; }
                                nc++;
                            }
                        }
                    }

                    if (s.nfx > 0)
                    {
                        int minGap = 0;
                        for (int k = 0; k < s.shop.slotCount; k++)
                        {
                            ulong sl = ShopGpu.GetSlotRaw(ref s.shop, k);
                            if (ShopGpu.SlotSold(sl)) continue;
                            int gap = ShopGpu.EffectiveSlotPrice(ref s, k, RT) - affordable;
                            if (gap > 0 && (minGap == 0 || gap < minGap)) minGap = gap;
                        }

                        BitSet512 seenSell = default;
                        int sCnt = 0, sIdx0 = -1, sIdx1 = -1, sIdx2 = -1;
                        float sBs0 = float.PositiveInfinity, sBs1 = float.PositiveInfinity, sBs2 = float.PositiveInfinity;
                        for (int fxIdx = 0; fxIdx < s.nfx; fxIdx++)
                        {
                            int pid = RunStOps.GetFx(ref s, fxIdx);
                            if (pid <= 0 || pid == s.equippedWeaponId) continue;
                            int io = oItems + pid * RTI.ItemStride;
                            if (RT[io + RTI.IF_Cat] == 1) continue;
                            if (BitSet512.Get(ref seenSell, pid)) continue;
                            BitSet512.Set(ref seenSell, pid);
                            int pfl = ST[ST[SBI.H_OItems] + pid * SBI.IStride + SBI.I_Fl];
                            if ((pfl & SBI.F_CanSell) == 0 || (pfl & SBI.F_SellNothing) != 0) continue;
                            float bs = PassBot.BuyScore(ref s, pid, RT, PT);
                            if (bs < sBs0)
                            {
                                sIdx2 = sIdx1; sBs2 = sBs1;
                                sIdx1 = sIdx0; sBs1 = sBs0;
                                sIdx0 = fxIdx; sBs0 = bs;
                                if (sCnt < 3) sCnt++;
                            }
                            else if (bs < sBs1)
                            {
                                sIdx2 = sIdx1; sBs2 = sBs1;
                                sIdx1 = fxIdx; sBs1 = bs;
                                if (sCnt < 3) sCnt++;
                            }
                            else if (bs < sBs2)
                            {
                                sIdx2 = fxIdx; sBs2 = bs;
                                if (sCnt < 3) sCnt++;
                            }
                        }

                        for (int q = 0; q < sCnt; q++)
                        {
                            if (nc >= UltraGpu.MaxCands - 2) { over |= UltraGpu.FlagCandsOver; break; }
                            int fxIdx = sIdx0; float bs = sBs0;
                            if (q == 1) { fxIdx = sIdx1; bs = sBs1; }
                            else if (q == 2) { fxIdx = sIdx2; bs = sBs2; }
                            int pid = RunStOps.GetFx(ref s, fxIdx);
                            int io = oItems + pid * RTI.ItemStride;
                            int sellPrice = (RT[io + RTI.IF_SellMin] + RT[io + RTI.IF_SellMax]) / 2;
                            int ax = RT[io + RTI.IF_Axis];
                            bool inLock = ax >= 1 && ax <= 8 && UltraGpu.IsAxisLocked(ref s, ax);
                            float gapF = 0f;
                            if (minGap > 0)
                            {
                                gapF = FX.Div((float)sellPrice, (float)minGap);
                                if (gapF < 0f) gapF = 0f;
                                else if (gapF > 2f) gapF = 2f;
                            }

                            u.I[i * UltraGpu.MaxCands + nc] = 100 + fxIdx;
                            u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = (ushort)u.UT[oPassIdx + pid];
                            int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                            u.F[f + 0] = -1.25f; u.F[f + 1] = -0.5f; u.F[f + 2] = sellPrice / 50f;
                            u.F[f + 3] = gapF; u.F[f + 4] = inLock ? 1f : 0f;
                            for (int j = 5; j < 8; j++) u.F[f + j] = 0f;
                            u.F[f + 8] = FX.Div(bs, 10f);
                            for (int j = 9; j < 13; j++) u.F[f + j] = 0f;
                            u.F[f + 13] = rrNorm;
                            for (int j = 14; j < 19; j++) u.F[f + j] = 0f;
                            u.F[f + 19] = -2.2f;
                            float h = -100f;
                            if (h > bestH) { bestH = h; bestIdx = nc; }
                            nc++;
                        }
                    }
                }
                if (unshackledTermExch)
                {
                    int oTerms = RT[RTI.O_Terms], oTermFull = u.UT[UTI.O_TermFullIdx];
                    int deckTotal = s.deckCount, deckAtk = 0, deckBlk = 0;
                    for (int k = 0; k < deckTotal; k++)
                    {
                        int tfl = RT[oTerms + RunStOps.GetDeck(ref s, k) * RTI.TermStride + RTI.TF_Flags];
                        if ((tfl & RTI.TFlagAtk) != 0) deckAtk++;
                        else if ((tfl & RTI.TFlagBlk) != 0) deckBlk++;
                    }
                    float shareNow = deckTotal > 0 ? FX.Div((float)deckAtk, (float)deckTotal) : 0f;
                    float blkShareNow = deckTotal > 0 ? FX.Div((float)deckBlk, (float)deckTotal) : 0f;
                    float atkAfter = FX.Div((float)deckAtk, (float)(deckTotal + 1));
                    float blkAfter = FX.Div((float)deckBlk, (float)(deckTotal + 1));
                    int extraCards = deckTotal > 10 ? deckTotal - 10 : 0;
                    float termThresh = FX.Add(1.2f, FX.Mul(0.1f, (float)extraCards));

                    int tCnt = s.shop.termCount;
                    float bestTermSc = float.NegativeInfinity;
                    float tSc0 = 0f, tSc1 = 0f, tSc2 = 0f;
                    for (int tsIdx = 0; tsIdx < tCnt && tsIdx < 3; tsIdx++)
                    {
                        int tsRaw = ShopGpu.GetTermRaw(ref s.shop, tsIdx);
                        if (ShopGpu.TermSold(tsRaw)) continue;
                        int tid = ShopGpu.TermTid(tsRaw);
                        int tPrice = ShopGpu.TermPrice(tsRaw);
                        int tfl = RT[oTerms + tid * RTI.TermStride + RTI.TF_Flags];
                        float sc = TermBot.BaseScore(ref s, tid, RT);
                        bool isAtk = (tfl & RTI.TFlagAtk) != 0;
                        if (shareNow < 0.3f && isAtk) sc = FX.Add(sc, 1.25f);
                        if (!isAtk && atkAfter < 0.3f) sc = FX.Sub(sc, 0.75f);
                        bool isBlk = (tfl & RTI.TFlagBlk) != 0;
                        if (blkShareNow < 0.2f && isBlk) sc = FX.Add(sc, 1.25f);
                        if (!isBlk && blkAfter < 0.2f) sc = FX.Sub(sc, 0.75f);
                        int copies = 0;
                        for (int k = 0; k < deckTotal; k++) if (RunStOps.GetDeck(ref s, k) == tid) copies++;
                        sc = FX.Sub(sc, FX.Mul(1f, (float)copies));
                        if (tsIdx == 0) tSc0 = sc; else if (tsIdx == 1) tSc1 = sc; else tSc2 = sc;
                        if (s.coins - tPrice >= 40 && sc >= termThresh && sc > bestTermSc)
                            bestTermSc = sc;
                    }

                    for (int tsIdx = 0; tsIdx < tCnt && tsIdx < 3; tsIdx++)
                    {
                        int tsRaw = ShopGpu.GetTermRaw(ref s.shop, tsIdx);
                        if (ShopGpu.TermSold(tsRaw)) continue;
                        int tPrice = ShopGpu.TermPrice(tsRaw);
                        if (tPrice > affordable) continue;
                        if (nc >= UltraGpu.MaxCands - 2) { over |= UltraGpu.FlagCandsOver; break; }
                        int tid = ShopGpu.TermTid(tsRaw);
                        int to = oTerms + tid * RTI.TermStride;
                        int tfl = RT[to + RTI.TF_Flags];
                        int tax = RT[to + RTI.TF_Axis];
                        float sc = tsIdx == 0 ? tSc0 : (tsIdx == 1 ? tSc1 : tSc2);
                        float rar = (tfl & RTI.TFlagRare) != 0 ? 1f : (tfl & RTI.TFlagBasic) != 0 ? 0.25f : 0.5f;
                        bool hasAxis = tax > 0;
                        bool rankedAx = tax >= 1 && tax <= 8;
                        bool inLock = rankedAx && UltraGpu.IsAxisLocked(ref s, tax);
                        float axCnt = hasAxis ? LootPool.CountAxisOwned(ref s, tax, RT) / 10f : 0f;
                        bool supBuy = (s.coins - tPrice >= 40) && (sc >= termThresh);
                        float h = supBuy ? FX.Add(25f, sc) : -100f;
                        float prior;
                        if (supBuy) prior = FX.Mul(0.125f, FX.Sub(sc, bestTermSc));
                        else
                        {
                            prior = FX.Add(-1.5f, FX.Mul(0.25f, FX.Sub(sc, termThresh)));
                            if (prior < -3.0f) prior = -3.0f;
                            else if (prior > -0.5f) prior = -0.5f;
                        }
                        float scF = sc / 5f;
                        if (scF < -2f) scF = -2f;
                        else if (scF > 2f) scF = 2f;

                        u.I[i * UltraGpu.MaxCands + nc] = 200 + tsIdx;
                        u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = (ushort)u.UT[oTermFull + tid];
                        int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                        u.F[f + 0] = 0.25f; u.F[f + 1] = rar; u.F[f + 2] = -tPrice / 50f;
                        u.F[f + 3] = hasAxis ? 1f : 0f; u.F[f + 4] = axCnt; u.F[f + 5] = inLock ? 1f : 0f;
                        u.F[f + 6] = (tfl & RTI.TFlagAtk) != 0 ? 1f : 0f; u.F[f + 7] = (tfl & RTI.TFlagBlk) != 0 ? 1f : 0f;
                        u.F[f + 8] = 1f / 15f; u.F[f + 9] = scF; u.F[f + 10] = supBuy ? 1f : 0f;
                        u.F[f + 11] = 0.125f; u.F[f + 12] = (tfl & RTI.TFlagDisp) != 0 ? 1f : 0f; u.F[f + 13] = rrNorm;
                        u.F[f + 14] = tPrice / affDen; u.F[f + 15] = s.coins - tPrice >= 60 ? 1f : 0f;
                        u.F[f + 16] = s.coins - tPrice >= 40 ? 1f : 0f; u.F[f + 17] = shareNow; u.F[f + 18] = blkShareNow;
                        u.F[f + 19] = prior;
                        if (h > bestH) { bestH = h; bestIdx = nc; }
                        nc++;
                    }

                    int remPrice = ShopGpu.TerminalRemovePrice(ref s, RT);
                    if (!termRemoved && deckTotal > RT[RTI.C_MinDeckSize] && remPrice <= affordable)
                    {
                        int pruneTargetIdx = TermBot.PruneTarget(ref s, RT);
                        bool ownsReceipt = RunStOps.Owns(ref s, RT[RTI.ID_MacroReceipt]);
                        BitSet512 seenRem = default;
                        int rCnt = 0;
                        int rIdx0 = -1, rIdx1 = -1, rIdx2 = -1, rIdx3 = -1, rIdx4 = -1, rIdx5 = -1;
                        float rKey0 = float.PositiveInfinity, rKey1 = float.PositiveInfinity, rKey2 = float.PositiveInfinity,
                              rKey3 = float.PositiveInfinity, rKey4 = float.PositiveInfinity, rKey5 = float.PositiveInfinity;
                        float rBs0 = 0f, rBs1 = 0f, rBs2 = 0f, rBs3 = 0f, rBs4 = 0f, rBs5 = 0f;

                        for (int k = 0; k < deckTotal; k++)
                        {
                            int tid = RunStOps.GetDeck(ref s, k);
                            if (!RunFlow.CanRemoveTerminalAt(ref s, k, RT) || BitSet512.Get(ref seenRem, tid + 1)) continue;
                            BitSet512.Set(ref seenRem, tid + 1);
                            int tfl = RT[oTerms + tid * RTI.TermStride + RTI.TF_Flags];
                            float baseSc = TermBot.BaseScore(ref s, tid, RT);
                            float rKey = baseSc;
                            if (k == pruneTargetIdx) rKey = -1000f;
                            else if ((tfl & RTI.TFlagBasic) != 0) rKey = FX.Sub(baseSc, 10f);

                            if (rKey < rKey0)
                            {
                                rIdx5 = rIdx4; rKey5 = rKey4; rBs5 = rBs4;
                                rIdx4 = rIdx3; rKey4 = rKey3; rBs4 = rBs3;
                                rIdx3 = rIdx2; rKey3 = rKey2; rBs3 = rBs2;
                                rIdx2 = rIdx1; rKey2 = rKey1; rBs2 = rBs1;
                                rIdx1 = rIdx0; rKey1 = rKey0; rBs1 = rBs0;
                                rIdx0 = k;     rKey0 = rKey;  rBs0 = baseSc;
                                if (rCnt < 6) rCnt++;
                            }
                            else if (rKey < rKey1)
                            {
                                rIdx5 = rIdx4; rKey5 = rKey4; rBs5 = rBs4;
                                rIdx4 = rIdx3; rKey4 = rKey3; rBs4 = rBs3;
                                rIdx3 = rIdx2; rKey3 = rKey2; rBs3 = rBs2;
                                rIdx2 = rIdx1; rKey2 = rKey1; rBs2 = rBs1;
                                rIdx1 = k;     rKey1 = rKey;  rBs1 = baseSc;
                                if (rCnt < 6) rCnt++;
                            }
                            else if (rKey < rKey2)
                            {
                                rIdx5 = rIdx4; rKey5 = rKey4; rBs5 = rBs4;
                                rIdx4 = rIdx3; rKey4 = rKey3; rBs4 = rBs3;
                                rIdx3 = rIdx2; rKey3 = rKey2; rBs3 = rBs2;
                                rIdx2 = k;     rKey2 = rKey;  rBs2 = baseSc;
                                if (rCnt < 6) rCnt++;
                            }
                            else if (rKey < rKey3)
                            {
                                rIdx5 = rIdx4; rKey5 = rKey4; rBs5 = rBs4;
                                rIdx4 = rIdx3; rKey4 = rKey3; rBs4 = rBs3;
                                rIdx3 = k;     rKey3 = rKey;  rBs3 = baseSc;
                                if (rCnt < 6) rCnt++;
                            }
                            else if (rKey < rKey4)
                            {
                                rIdx5 = rIdx4; rKey5 = rKey4; rBs5 = rBs4;
                                rIdx4 = k;     rKey4 = rKey;  rBs4 = baseSc;
                                if (rCnt < 6) rCnt++;
                            }
                            else if (rKey < rKey5)
                            {
                                rIdx5 = k;     rKey5 = rKey;  rBs5 = baseSc;
                                if (rCnt < 6) rCnt++;
                            }
                        }

                        float deckF = deckTotal / 15f;
                        if (deckF > 2f) deckF = 2f;
                        for (int q = 0; q < rCnt; q++)
                        {
                            if (nc >= UltraGpu.MaxCands - 2) { over |= UltraGpu.FlagCandsOver; break; }
                            int dIdx = rIdx0; float baseSc = rBs0;
                            if (q == 1) { dIdx = rIdx1; baseSc = rBs1; }
                            else if (q == 2) { dIdx = rIdx2; baseSc = rBs2; }
                            else if (q == 3) { dIdx = rIdx3; baseSc = rBs3; }
                            else if (q == 4) { dIdx = rIdx4; baseSc = rBs4; }
                            else if (q == 5) { dIdx = rIdx5; baseSc = rBs5; }

                            int tid = RunStOps.GetDeck(ref s, dIdx);
                            int tfl = RT[oTerms + tid * RTI.TermStride + RTI.TF_Flags];
                            float rar = (tfl & RTI.TFlagRare) != 0 ? 1f : (tfl & RTI.TFlagBasic) != 0 ? 0.25f : 0.5f;
                            int copies = 0;
                            for (int m = 0; m < deckTotal; m++) if (RunStOps.GetDeck(ref s, m) == tid) copies++;
                            float copF = copies / 4f;
                            if (copF > 2f) copF = 2f;
                            bool isPrune = dIdx == pruneTargetIdx;
                            bool supPrune = isPrune && (s.coins - remPrice >= 40);
                            float h = supPrune ? 22f : -100f;
                            float prior = 1.0f;
                            if (!supPrune)
                            {
                                prior = FX.Sub(-0.5f, FX.Mul(0.15f, baseSc));
                                if (prior < -4f) prior = -4f;
                                else if (prior > -0.15f) prior = -0.15f;
                            }
                            float bsF = baseSc / 5f;
                            if (bsF < -2f) bsF = -2f;
                            else if (bsF > 2f) bsF = 2f;

                            u.I[i * UltraGpu.MaxCands + nc] = 300 + dIdx;
                            u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = (ushort)u.UT[oTermFull + tid];
                            int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                            u.F[f + 0] = -0.75f; u.F[f + 1] = rar; u.F[f + 2] = -remPrice / 50f;
                            u.F[f + 3] = (tfl & RTI.TFlagBasic) != 0 ? 1f : 0f; u.F[f + 4] = copF; u.F[f + 5] = deckF;
                            u.F[f + 6] = (tfl & RTI.TFlagAtk) != 0 ? 1f : 0f; u.F[f + 7] = (tfl & RTI.TFlagBlk) != 0 ? 1f : 0f;
                            u.F[f + 8] = -1f / 15f; u.F[f + 9] = bsF; u.F[f + 10] = isPrune ? 1f : 0f;
                            u.F[f + 11] = ownsReceipt ? 1f : 0f; u.F[f + 12] = shareNow; u.F[f + 13] = rrNorm;
                            u.F[f + 14] = remPrice / affDen; u.F[f + 15] = s.coins - remPrice >= 60 ? 1f : 0f;
                            u.F[f + 16] = s.coins - remPrice >= 40 ? 1f : 0f; u.F[f + 17] = blkShareNow;
                            u.F[f + 18] = (tfl & RTI.TFlagCharge) != 0 ? 1f : 0f; u.F[f + 19] = prior;
                            if (h > bestH) { bestH = h; bestIdx = nc; }
                            nc++;
                        }
                    }
                }
                // リロール (5 回まで): 軸指定は AxisRerollFocus(run, AxisRerollPrice)・通常の値段は ShopManager.RerollPrice (〈目利きの紹介状〉の無料は 0)
                int cur = ShopGpu.CurrentRerollPrice(ref s.shop);
                bool letterFree = s.shop.freeRerollUsed == 0 && RunStOps.Owns(ref s, RT[RTI.ID_MacroLetter]);
                bool abacusGain = RunStOps.Owns(ref s, RT[RTI.ID_MacroAbacus]) && s.abacusStacks < 10;
                int rrPrice = cur; if (letterFree) rrPrice = 0;
                int axisPrice = cur + ShopGpu.AxisRerollSurchargeFor(ref s, RT);
                int focus = AxisFocus(ref s, axisPrice, RT);
                int effRr = rrPrice; if (focus != 0) effRr = axisPrice;
                if (s.shop.rerollCount < 5 && effRr <= s.coins && (rrCap < 0 || s.shop.rerollCount < rrCap))
                {
                    u.I[i * UltraGpu.MaxCands + nc] = -1;
                    u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = (ushort)(attOn ? (focus != 0 ? AWI.TokShopAxisReroll : AWI.TokShopReroll) : 0);
                    int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                    float coinDen = s.coins > 1 ? (float)s.coins : 1f;
                    u.F[f + 0] = 0.5f; u.F[f + 1] = 0f; u.F[f + 2] = -effRr / 50f;
                    for (int j = 3; j < 13; j++) u.F[f + j] = 0f;
                    u.F[f + 13] = rrNorm;
                    u.F[f + 14] = unshackled ? (effRr / coinDen) : 0f;
                    u.F[f + 15] = unshackled ? (s.coins - effRr >= 60 ? 1f : 0f) : 0f;
                    u.F[f + 16] = (unshackled && focus != 0) ? 1f : 0f;
                    u.F[f + 17] = (unshackledFull && letterFree) ? 1f : 0f;
                    u.F[f + 18] = (unshackledFull && abacusGain) ? 1f : 0f;
                    u.F[f + 19] = 0f;
                    if (bestIdx < 0 && s.shop.rerollCount < 3 && s.coins >= effRr + 15) { bestH = 0.5f; bestIdx = nc; }
                    nc++;
                }
                {
                    int exitIdx = nc;
                    u.I[i * UltraGpu.MaxCands + nc] = -2;
                    u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = (ushort)(attOn ? AWI.TokShopExit : 0);
                    int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                    u.F[f + 0] = 1.0f;
                    for (int j = 1; j < 13; j++) u.F[f + j] = 0f;
                    u.F[f + 13] = rrNorm;
                    u.F[f + 14] = 0f;
                    u.F[f + 15] = unshackled ? (s.coins >= 60 ? 1f : 0f) : 0f;
                    u.F[f + 16] = 0f; u.F[f + 17] = 0f; u.F[f + 18] = 0f; u.F[f + 19] = 0f;
                    if (bestIdx < 0 || bestH < 0f) bestIdx = exitIdx;
                    nc++;
                }
                int pick = UltraGpu.Decide(u, i, nOwn, nc, bestIdx, UltraGpu.PortShop, over);
                if (pick < 0 || pick >= nc) break;
                int act = u.I[i * UltraGpu.MaxCands + pick];
                if (act == -2) break;
                if (act == -1)
                {
                    int prevSold = 0, prevTermSold = 0;
                    if (u.Diag.Length > 1)
                    {
                        for (int sk = 0; sk < s.shop.slotCount; sk++) if (ShopGpu.SlotSold(ShopGpu.GetSlotRaw(ref s.shop, sk))) prevSold |= 1 << sk;
                        for (int tk = 0; tk < s.shop.termCount; tk++) if (ShopGpu.TermSold(ShopGpu.GetTermRaw(ref s.shop, tk))) prevTermSold |= 1 << tk;
                    }
                    if (!ShopGpu.TryRerollCore(ref s, focus, RT, RK, unshackledTermExch)) break;
                    DiagGpu.RecordShopShelf(ref s, RT, u.Diag, prevSold, prevTermSold, focus != 0 && unshackledTermExch);
                    matBuys = 0;
                    if (!unshackled) UltraEssentials(ref s, RT, ST);
                }
                else if (act == -3)
                {
                    if (!ShopGpu.TryBuyProvisionPack(ref s, RT)) break;
                }
                else if (act == -4)
                {
                    if (!ShopGpu.TryBuyLure(ref s, RT)) break;
                }
                else if (act >= 300)
                {
                    int remTid = RunStOps.GetDeck(ref s, act - 300);
                    if (!ShopGpu.ShopRemoveTerminal(ref s, act - 300, RT)) break;
                    DiagGpu.RecordTermEvent(u.Diag, remTid, DiagIdx.TM_ShopRemoved);
                    termRemoved = true;
                }
                else if (act >= 200)
                {
                    int buyTid = ShopGpu.TermTid(ShopGpu.GetTermRaw(ref s.shop, act - 200));
                    if (!ShopGpu.ShopBuyTerminal(ref s, act - 200)) break;
                    DiagGpu.RecordTermEvent(u.Diag, buyTid, DiagIdx.TM_ShopBought);
                }
                else if (act >= 100)
                {
                    int sellId = RunStOps.GetFx(ref s, act - 100);
                    if (!ShopGpu.TrySellPassive(ref s, act - 100, RT, RK, ST)) break;
                    DiagGpu.RecordItemRemoved(u.Diag, sellId);
                }
                else
                {
                    ulong slBuy = ShopGpu.GetSlotRaw(ref s.shop, act);
                    int bKind = ShopGpu.SlotKind(slBuy);
                    int bId = ShopGpu.SlotId(slBuy);
                    bool wasMat = bKind == ShopGpu.KindMaterial;
                    bool wasStartDie = s.equippedDiceId == RT[RTI.ID_StartingDie];
                    int coinsBef = s.coins;
                    int bAx = (bKind == ShopGpu.KindPassive && bId > 0) ? RT[oItems + bId * RTI.ItemStride + RTI.IF_Axis] : 0;
                    int bLst = bKind == ShopGpu.KindPassive ? DiagGpu.LockState(ref s, bAx) : 0;
                    if (!Buy(ref s, act, RT, ST)) break;
                    if (bKind == ShopGpu.KindDice || bKind == ShopGpu.KindPassive)
                        DiagGpu.RecordShopBuy(u.Diag, s.depth, bKind, bId, bAx, bLst, coinsBef - s.coins, wasStartDie);
                    if (wasMat) matBuys++;
                }
            }
        }

        /// <summary>店の部屋の BOT の入口 (店に入った後 → ExitShop)。 s.phase は ShopVisit で入り MapNavigation で出る。</summary>
        static void Mark(int phase, ref RunSt s, ArrayView<int> ST) { if (ST[SBI.H_Trace] != 0) Interop.WriteLine("[phase {0}] coins={1} rerolls={2}", phase, s.coins, s.shop.rerollCount); }

        public static void VisitUltra(ref RunSt s, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> ST, UltraCtx u)
        {
            bool unshackledFull = u.attLoaded != 0 && (u.attFlags & AWI.FlagShopFull) != 0;
            bool unshackledTermExch = u.attLoaded != 0 && (u.attFlags & AWI.FlagShopTermExch) != 0;
            if (!unshackledFull)
            {
                int d = s.depth < 0 ? 0 : s.depth > 8 ? 8 : s.depth;
                float floorEff = Sf(ST, ST[SBI.H_OProvFloor] + d);
                int guardPack = 0;
                while (((float)s.provision <= floorEff || s.provision < s.provisionCap) && guardPack++ < ShopGpu.ProvisionPackStock && ShopGpu.TryBuyProvisionPack(ref s, RT)) { }
            }
            if (!unshackledTermExch) Terminals(ref s, RT, u);
            Mark(1, ref s, ST);
            if (!unshackledFull && s.shop.rerollCount == 0)
            {
                bool letterFree = s.shop.freeRerollUsed == 0 && RunStOps.Owns(ref s, RT[RTI.ID_MacroLetter]);
                int rp0 = ShopGpu.CurrentRerollPrice(ref s.shop);
                if (letterFree) Reroll(ref s, -1, RT, RK, ST);
                else if (RunStOps.Owns(ref s, RT[RTI.ID_MacroAbacus]) && s.abacusStacks < 10 && rp0 > 0 && s.coins >= rp0 + 10) Reroll(ref s, rp0 + 10, RT, RK, ST);
            }
            UltraShop(ref s, RT, RK, PT, ST, u);
            ShopGpu.Close(ref s, RT);
            s.shop = default;
        }

        public static void Visit(ref RunSt s, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> ST, UltraCtx u)
        {
            if (u.mode != 0) { VisitUltra(ref s, RT, RK, PT, ST, u); return; }
            VisitSuper(ref s, RT, RK, PT, ST, u.Diag);
        }

        /// <summary>Super 専用店の入口 (UltraGpu / VisitUltra をインライン展開させず PTX サイズを激減させる)。</summary>
        public static void VisitSuper(ref RunSt s, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> ST, ArrayView<ulong> diag)
        {
            float cut2 = Sf(ST, SBI.H_Cut2), cut3 = Sf(ST, SBI.H_Cut3);
            // 5c (2026-12-05): 深さ 7 の店では門の〈転移〉上限 (300G) を温存し、 ヴェスカ無効果パッシブを除外する
            int d7Res = s.depth >= 7 ? GameLoop.GateBoons.TransferCapGold : 0;
            bool skipDead = d7Res > 0;
            // 5a・5b (2026-12-05): 囮罠の事前購入なし。 物資の補給は深さ 7 未満のみ。
            if (s.depth < 7)
            {
                int d = s.depth < 0 ? 0 : s.depth > 8 ? 8 : s.depth;
                float floorEff = Sf(ST, ST[SBI.H_OProvFloor] + d);
                int guardPack = 0;
                while (((float)s.provision <= floorEff || s.provision < s.provisionCap) && guardPack++ < ShopGpu.ProvisionPackStock && ShopGpu.TryBuyProvisionPack(ref s, RT)) { }
            }
            // 5b PreHeals: 頭リロール・フェーズ 1 より前に棚の回復薬を目標本数 (深さ 5+ で 3 本・未満で 2 本) まで事前確保 (リロールなし)
            {
                int wantHeals = s.depth >= 5 ? 3 : 2;
                int preHealGuard = 0;
                while (ConsCount(ref s, SBI.F_Heal, RT, ST) < wantHeals && preHealGuard++ < 6 && BuyBestCons(ref s, SBI.F_Heal, d7Res, RT, ST)) { }
            }
            Mark(1, ref s, ST);

            // 店の頭のリロール (〈目利きの紹介状〉の無料の 1 回 / 〈相場師の算盤〉)
            if (s.shop.rerollCount == 0)
            {
                bool letterFree = s.shop.freeRerollUsed == 0 && RunStOps.Owns(ref s, RT[RTI.ID_MacroLetter]);
                int rp0 = ShopGpu.CurrentRerollPrice(ref s.shop);
                int abRes = 10 > d7Res ? 10 : d7Res;
                if (letterFree) Reroll(ref s, -1, 0, RT, RK, ST);
                else if (RunStOps.Owns(ref s, RT[RTI.ID_MacroAbacus]) && s.abacusStacks < 10 && rp0 > 0 && s.coins >= rp0 + abRes) Reroll(ref s, rp0 + abRes, d7Res, RT, RK, ST);
            }

            // フェーズ 1: 売って工面 → 余裕時帯以上を買う
            Mark(2, ref s, ST);
            int sellGuard = 0;
            while (HasUnaffordablePriority(ref s, skipDead, RT, PT, ST) && SellOneScore0(ref s, RT, RK, PT, ST) && sellGuard++ < 16) { }
            int safety = 0;
            while (BuyPriorityPass(ref s, cut2, d7Res, skipDead, RT, PT, ST) && safety++ < 30) { }

            bool lastShop = s.depth >= ShopBotTables.NormalClearFloor;
            Mark(3, ref s, ST);
            // フェーズ 2 (旧規則: 停止則 off)
            int rerollGuard = 0;
            while (rerollGuard++ < 12)
            {
                int band = Band(ref s, RT, ST);
                int maxLoops = 8, residualG = 6;
                if (band >= 3) { maxLoops = 10; residualG = 4; }
                else if (band <= 1) { maxLoops = 3; residualG = 10; }
                if (rerollGuard > maxLoops) break;
                int price = ShopGpu.CurrentRerollPrice(ref s.shop);
                if ((float)price > FX.Mul((float)s.coins, Sf(ST, SBI.H_RerollCostRatio))) break;
                int p2Res = lastShop ? d7Res : residualG;
                if ((!lastShop || d7Res > 0) && s.coins - price < p2Res) break;
                bool needS = !OwnsAnyS(ref s, RT, ST) && !ShelfHas(ref s, true, skipDead, RT, ST);
                bool needA = lastShop && !OwnsAnyA(ref s, ST) && !ShelfHas(ref s, false, skipDead, RT, ST);
                if (band <= 1) { needS = false; needA = false; }
                if (!needS && !needA) break;
                if (!Reroll(ref s, price + p2Res, d7Res, RT, RK, ST)) break;
                int s2 = 0;
                while (BuyPriorityPass(ref s, cut2, d7Res, skipDead, RT, PT, ST) && s2++ < 30) { }
            }
            // フェーズ 2b: 余剰の再投資
            Mark(4, ref s, ST);
            {
                int surplusGuard = 0, reserve = ST[SBI.H_SurplusReserve];
                if (d7Res > reserve) reserve = d7Res;
                while (surplusGuard++ < 8)
                {
                    int price = ShopGpu.CurrentRerollPrice(ref s.shop);
                    if (price <= 0) break;
                    if (s.coins < price + reserve) break;
                    if (BuyPriorityPass(ref s, cut3, d7Res, skipDead, RT, PT, ST)) continue;
                    if (!Reroll(ref s, price + reserve, d7Res, RT, RK, ST)) break;
                    int s3 = 0;
                    while (BuyPriorityPass(ref s, cut3, d7Res, skipDead, RT, PT, ST) && s3++ < 30) { }
                }
            }
            // フェーズ 2c: 軸指定リロール (中盤から・1 店 1 回)
            Mark(5, ref s, ST);
            if (s.currentFloor >= 2)
            {
                int p2cRes = 12 > d7Res ? 12 : d7Res;
                int sb5 = 0;
                while (BuyPriorityPass(ref s, cut3, d7Res, skipDead, RT, PT, ST) && sb5++ < 30) { }
                int price = ShopGpu.CurrentRerollPrice(ref s.shop);
                if (price > 0 && AxisFocus(ref s, price + p2cRes, RT) != 0) Reroll(ref s, price + p2cRes, d7Res, RT, RK, ST);
                int sb6 = 0;
                while (BuyPriorityPass(ref s, cut3, d7Res, skipDead, RT, PT, ST) && sb6++ < 30) { }
            }

            // フェーズ 3: 通常購入
            Mark(6, ref s, ST);
            int stockMax = ST[SBI.H_StockMax];
            if (lastShop)
            {
                StockDefensive(ref s, stockMax, d7Res, RT, RK, ST);
                int guard = 0; bool bought = true;
                while (bought && guard++ < 40)
                {
                    bought = false;
                    if (EnsureHealStock(ref s, d7Res, RT, ST)) { bought = true; continue; }
                    if (BuyRanked(ref s, ShopGpu.KindWeapon, 0, d7Res, skipDead, RT, PT, ST)) { bought = true; continue; }
                    if (BuyRanked(ref s, ShopGpu.KindDice, 0, d7Res, skipDead, RT, PT, ST)) { bought = true; continue; }
                    if (BuyRanked(ref s, ShopGpu.KindPassive, 0, d7Res, skipDead, RT, PT, ST)) { bought = true; continue; }
                    if (CanSpendMaterials(ref s, RT) && BuyKind(ref s, ShopGpu.KindMaterial, d7Res, RT, ST)) { bought = true; continue; }
                    if (BuyKind(ref s, ShopGpu.KindCons, d7Res, RT, ST)) { bought = true; continue; }
                }
            }
            else
            {
                StockDefensive(ref s, stockMax, d7Res, RT, RK, ST);
                int g3 = 0;
                while (BuyRanked(ref s, ShopGpu.KindWeapon, ST[SBI.H_WeaponGate], d7Res, skipDead, RT, PT, ST) && g3++ < 30) { }
                while (BuyRanked(ref s, ShopGpu.KindDice, 0, d7Res, skipDead, RT, PT, ST) && g3++ < 60) { }
                while (BuyRanked(ref s, ShopGpu.KindPassive, ST[SBI.H_PassiveGate], d7Res, skipDead, RT, PT, ST) && g3++ < 90) { }
                int needMat = RunFlow.WeaponUpgradeCost(ref s, RT);
                int matBuys = 0, matBuyCap = s.depth >= 4 ? 4 : 2;
                if (CanSpendMaterials(ref s, RT))
                    while (s.weaponMaterials < needMat * 2 && s.coins > ST[SBI.H_MaterialGate] && matBuys++ < matBuyCap && BuyKind(ref s, ShopGpu.KindMaterial, d7Res, RT, ST)) { }
                int stock = ConsCount(ref s, 0, RT, ST);
                for (int i = 0; i < s.shop.slotCount && stock < stockMax; i++)
                {
                    ulong v = ShopGpu.GetSlotRaw(ref s.shop, i);
                    if (!ShopGpu.SlotSold(v) && s.coins > 20 && ShopGpu.SlotKind(v) == ShopGpu.KindCons && Buy(ref s, i, d7Res, RT, ST)) stock++;
                }
            }

            // 5d (2026-12-05): 端子の山札 (購入・除去) はフェーズ 3 の後に回す (旧 7 層全消費ブロックは撤去)
            Mark(7, ref s, ST);
            TerminalsSuper(ref s, d7Res, RT, diag);

            // 最大難度 Super (diff>=10)・6層以降: IsSuperTailMode (AutoRunner.Shop.cs:1523-1556)
            if (s.chal.diff >= 10 && s.depth >= 6)
            {
                int allInGuard = 0;
                while (true)
                {
                    bool bought;
                    int buyGuard = 0;
                    do
                    {
                        bought = false;
                        if (BuyRanked(ref s, ShopGpu.KindWeapon, 0, d7Res, skipDead, RT, PT, ST)) { bought = true; continue; }
                        if (BuyRanked(ref s, ShopGpu.KindPassive, 0, d7Res, skipDead, RT, PT, ST)) { bought = true; continue; }
                        if (BuyKind(ref s, ShopGpu.KindCons, d7Res, RT, ST)) { bought = true; continue; }
                        if (BuyRanked(ref s, ShopGpu.KindDice, 0, d7Res, skipDead, RT, PT, ST)) { bought = true; continue; }
                    }
                    while (bought && buyGuard++ < 32);

                    if (allInGuard++ >= 6) break;
                    int price = ShopGpu.CurrentRerollPrice(ref s.shop);
                    if (price <= 0 || s.coins < price + 4) break;
                    int before = s.coins;
                    Reroll(ref s, price + 4, 0, RT, RK, ST);   // AutoRunner.Shop.cs:1548 AuditedReroll (d7Res を引かない)
                    if (s.coins >= before) break;
                }
            }

            ShopGpu.Close(ref s, RT);
            s.shop = default;   // 本物の記録は店の外で棚を持たない (RunRefHarness.Capture)
        }
    }
}
