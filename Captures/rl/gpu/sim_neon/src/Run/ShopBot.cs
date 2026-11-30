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
        public const int IStride = 8, I_Raw = 0, I_Pow = 1, I_Fl = 2, I_SynAx = 3, I_Insight = 4, I_Crit = 5, I_Wtb = 6;
        // 消耗品 (0..N-1)
        public const int CStride = 8, C_Raw = 0, C_Pow = 1, C_Fl = 2, C_SynAx = 3, C_Tier = 4, C_SellMin = 5, C_SellMax = 6;
        // 賽 (0..N-1)
        public const int DStride = 6, D_Raw = 0, D_Pow = 1, D_Fl = 2, D_SynAx = 3, D_RawRound = 4;
        // 旗
        public const int F_S = 1, F_A = 2, F_Learned = 4, F_NonCrit = 8, F_CanSell = 16, F_SellNothing = 32, F_Heal = 64, F_Shield = 128, F_Dance = 256, F_Weapon = 512;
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
            No(Prop("IsSuperTailMode"), "Super 全賭け (IsSuperTailMode)");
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
            No(MetaProgression.MetaBuffApplicator.GetCritRatePctBonus() != 0f, "整備盤の会心率");
            No(MetaProgression.MetaDebuffApplicator.GetConsumableCarryCap() > 0, "消耗品の持てる数の上限");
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
                float crit = 0f;
                if (add > 0f) crit = add < 1f ? add : 1f;
                adj = FX.Sub(adj, FX.Mul(crit, Sf(ST, SBI.H_NonCritPen)));
            }
            // AxisAffinity
            float aff = 0f;
            int ax = ST[Row(kind, id, ST) + 3];
            if (ax > 0)
            {
                int owned = LootPool.CountAxisOwned(ref s, ax, RT);
                if (kind != ShopGpu.KindCons && kind != ShopGpu.KindDice && RunStOps.Owns(ref s, id)) owned--;
                if (owned > 0)
                {
                    float v = FX.Mul((float)owned, Sf(ST, SBI.H_AxisPer));
                    float cap = Sf(ST, SBI.H_AxisCap);
                    aff = cap < v ? cap : v;
                }
            }
            return FX.Add(adj, aff);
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
        static bool TrySlotPower(ref RunSt s, int i, out float pw, ArrayView<int> RT, ArrayView<int> PT, ArrayView<int> ST)
        {
            pw = 0f;
            ulong v = ShopGpu.GetSlotRaw(ref s.shop, i);
            if (ShopGpu.SlotSold(v)) return false;
            if (ShopGpu.SlotPrice(v) > s.coins) return false;
            int kind = ShopGpu.SlotKind(v), id = ShopGpu.SlotId(v);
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
        static bool Buy(ref RunSt s, int i, ArrayView<int> RT, ArrayView<int> ST)
        {
            ulong v = ShopGpu.GetSlotRaw(ref s.shop, i);
            if (ShopGpu.SlotSold(v) || ShopGpu.SlotPrice(v) > s.coins) return false;
            int before = s.coins;
            ShopGpu.TryBuy(ref s, i, RT);
            if (ST[SBI.H_Trace] != 0) Interop.WriteLine("  buy slot={0} kind={1} id={2} coins {3} -> {4}", i, ShopGpu.SlotKind(v), ShopGpu.SlotId(v), before, s.coins);
            if (ShopGpu.SlotKind(v) == ShopGpu.KindMaterial) return s.coins < before;
            return ShopGpu.SlotSold(ShopGpu.GetSlotRaw(ref s.shop, i));
        }

        static bool BuyPriorityPass(ref RunSt s, float minPower, ArrayView<int> RT, ArrayView<int> PT, ArrayView<int> ST)
        {
            float dyn = DynMinPower(Band(ref s, RT, ST), ST);
            float eff = minPower > dyn ? minPower : dyn;
            int bestIdx = -1; float bestPower = float.MinValue, bestEff = float.MinValue;
            for (int i = 0; i < s.shop.slotCount; i++)
            {
                if (!TrySlotPower(ref s, i, out float pw, RT, PT, ST)) continue;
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
            return Buy(ref s, bestIdx, RT, ST);
        }

        static bool BuyRanked(ref RunSt s, int k, int coinGate, ArrayView<int> RT, ArrayView<int> PT, ArrayView<int> ST)
        {
            if (s.coins <= coinGate) return false;
            int best = -1; float bestPw = float.MinValue;
            float cut3 = Sf(ST, SBI.H_Cut3);
            for (int i = 0; i < s.shop.slotCount; i++)
            {
                ulong v = ShopGpu.GetSlotRaw(ref s.shop, i);
                if (ShopGpu.SlotSold(v) || ShopGpu.SlotKind(v) != k) continue;
                if (!TrySlotPower(ref s, i, out float pw, RT, PT, ST)) continue;
                if (pw < cut3) continue;
                if (pw > bestPw) { bestPw = pw; best = i; }
            }
            return best >= 0 && Buy(ref s, best, RT, ST);
        }

        /// <summary>BuyKind (武器は WouldBuyWeapon = false で買わない)。</summary>
        static bool BuyKind(ref RunSt s, int k, ArrayView<int> RT, ArrayView<int> ST)
        {
            if (k == ShopGpu.KindWeapon) return false;
            for (int i = 0; i < s.shop.slotCount; i++)
            {
                ulong v = ShopGpu.GetSlotRaw(ref s.shop, i);
                if (!ShopGpu.SlotSold(v) && ShopGpu.SlotKind(v) == k && Buy(ref s, i, RT, ST)) return true;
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
        static bool BuyBestCons(ref RunSt s, int flagMask, ArrayView<int> RT, ArrayView<int> ST)
        {
            int bestIdx = -1, bestTier = 0;
            for (int i = 0; i < s.shop.slotCount; i++)
            {
                ulong v = ShopGpu.GetSlotRaw(ref s.shop, i);
                if (ShopGpu.SlotSold(v) || ShopGpu.SlotKind(v) != ShopGpu.KindCons) continue;
                int id = ShopGpu.SlotId(v); if (id < 0) continue;
                int o = ST[SBI.H_OCons] + id * SBI.CStride;
                if ((ST[o + SBI.C_Fl] & flagMask) == 0) continue;
                if (ShopGpu.SlotPrice(v) > s.coins) continue;
                int t = ST[o + SBI.C_Tier];
                if (t > bestTier) { bestTier = t; bestIdx = i; }
            }
            return bestIdx >= 0 && Buy(ref s, bestIdx, RT, ST);
        }

        static bool EnsureHealStock(ref RunSt s, ArrayView<int> RT, ArrayView<int> ST)
        {
            if (ConsCount(ref s, SBI.F_Heal, RT, ST) > 0) return false;
            if (BuyBestCons(ref s, SBI.F_Heal, RT, ST)) return true;
            return BuyKind(ref s, ShopGpu.KindCons, RT, ST);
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

        /// <summary>AuditedReroll。 need &lt; 0 = 軸を考えない。</summary>
        static bool Reroll(ref RunSt s, int need, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> ST)
        {
            int focus = need >= 0 ? AxisFocus(ref s, need, RT) : 0;
            int cap = ST[SBI.H_RerollCap];
            bool ok = (cap < 0 || s.shop.rerollCount < cap) && ShopGpu.TryReroll(ref s, focus, RT, RK);   // ShopManager.RerollHardCap
            if (ST[SBI.H_Trace] != 0) Interop.WriteLine("  reroll need={0} focus={1} ok={2} coins={3}", need, focus, ok ? 1 : 0, s.coins);
            return ok;
        }

        static void StockDefensive(ref RunSt s, int cap, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> ST)
        {
            int guard = 24;
            while (ConsCount(ref s, SBI.F_Heal | SBI.F_Shield, RT, ST) < cap && guard-- > 0)
            {
                if (BuyBestCons(ref s, SBI.F_Heal | SBI.F_Shield, RT, ST)) continue;
                int rp = ShopGpu.CurrentRerollPrice(ref s.shop);
                if (rp <= 0 || s.coins < rp + 8) break;
                int before = s.coins;
                Reroll(ref s, rp + 8, RT, RK, ST);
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

        static bool ShelfHas(ref RunSt s, bool wantS, ArrayView<int> RT, ArrayView<int> ST)
        {
            for (int i = 0; i < s.shop.slotCount; i++)
            {
                ulong v = ShopGpu.GetSlotRaw(ref s.shop, i);
                if (ShopGpu.SlotSold(v)) continue;
                int k = ShopGpu.SlotKind(v), id = ShopGpu.SlotId(v);
                if (wantS ? IsS(ref s, k, id, RT, ST) : IsA(k, id, ST)) return true;
            }
            return false;
        }

        static bool HasUnaffordablePriority(ref RunSt s, ArrayView<int> RT, ArrayView<int> PT, ArrayView<int> ST)
        {
            int dyn = DynMinScore(Band(ref s, RT, ST));
            for (int i = 0; i < s.shop.slotCount; i++)
            {
                ulong v = ShopGpu.GetSlotRaw(ref s.shop, i);
                if (ShopGpu.SlotSold(v)) continue;
                if (ShopGpu.SlotPrice(v) <= s.coins) continue;
                int id = ShopGpu.SlotId(v); if (id < 0) continue;
                int sc = Score(ref s, ShopGpu.SlotKind(v), id, RT, PT, ST);
                if (sc + SaleBonus(ShopGpu.SlotDiscPct(v), ST) >= dyn) return true;
            }
            return false;
        }

        /// <summary>SellOneScore0: 秘宝の並び (fx と、 その間に入った消耗品 junk) を本物の順に見て、 点 0 以下の売れる品を 1 つ売る。</summary>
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

        /// <summary>AutoRunner.DoShopTerminals。</summary>
        static void Terminals(ref RunSt s, ArrayView<int> RT, UltraCtx u)
        {
            int reserve = RT[RT[RTI.O_Bot] + BotK.ShopReserve];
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
                if (!ShopGpu.ShopBuyTerminal(ref s, at)) break;
            }
            int pt = TermBot.PruneTarget(ref s, RT);
            if (pt >= 0 && s.deckCount > RT[RTI.C_MinDeckSize] && s.coins - ShopGpu.TerminalRemovePrice(ref s, RT) >= reserve) ShopGpu.ShopRemoveTerminal(ref s, pt, RT);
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
            UltraEssentials(ref s, RT, ST);
            int i = u.i, fo = i * UltraGpu.FStride;
            int oItems = RT[RTI.O_Items], oCons = RT[RTI.O_Cons], oPassIdx = u.UT[UTI.O_ItemPassIdx];
            int rrCap = u.UT[UTI.C_RerollCap];
            for (int step = 0; step < 25; step++)
            {
                int over = 0;
                int nOwn = UltraGpu.PutState(ref s, RT, u, i, ref over);
                int affordable = s.coins;
                float rrNorm = s.shop.rerollCount / 5f;
                int nc = 0, bestIdx = -1; float bestH = float.NegativeInfinity;
                for (int k = 0; k < s.shop.slotCount; k++)
                {
                    ulong v = ShopGpu.GetSlotRaw(ref s.shop, k);
                    if (ShopGpu.SlotSold(v) || ShopGpu.SlotPrice(v) > affordable) continue;
                    int kind = ShopGpu.SlotKind(v);
                    if (kind != ShopGpu.KindPassive && kind != ShopGpu.KindCons) continue;
                    int id = ShopGpu.SlotId(v);
                    if (id < 0) continue;
                    if (nc >= UltraGpu.MaxCands - 2) { over |= UltraGpu.FlagCandsOver; break; }
                    int price = ShopGpu.SlotPrice(v);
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
                    u.I[i * UltraGpu.MaxCands + nc] = k;
                    u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = (ushort)(isPass ? u.UT[oPassIdx + id] : 0);
                    int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                    u.F[f + 0] = 0.25f; u.F[f + 1] = rarity; u.F[f + 2] = -price / 50f; u.F[f + 3] = ranked ? 1f : 0f; u.F[f + 4] = axisCnt;
                    u.F[f + 5] = inLock ? 1f : 0f; u.F[f + 6] = newSlot ? 1f : 0f; u.F[f + 7] = (isPass && !ranked) ? 1f : 0f; u.F[f + 8] = scoreFeat; u.F[f + 9] = 0f; u.F[f + 10] = wants;
                    u.F[f + 11] = isPass ? 0f : 0.25f; u.F[f + 12] = isHeal ? 1f : 0f; u.F[f + 13] = rrNorm;
                    for (int j = 14; j < UWI.Mcd; j++) u.F[f + j] = 0f;
                    float h = -100f;
                    if (isPass && wants > 0.5f) h = FX.Add(FX.Sub(bs, FX.Mul((float)price, 0.02f)), 10f);
                    else if (!isPass && !isHeal && !isTactic && s.coins >= price + 12) h = 1f + tier;
                    if (h > bestH) { bestH = h; bestIdx = nc; }
                    nc++;
                }
                // リロール (5 回まで): 軸指定は AxisRerollFocus(run, AxisRerollPrice)・通常の値段は ShopManager.RerollPrice (〈目利きの紹介状〉の無料は 0)
                int cur = ShopGpu.CurrentRerollPrice(ref s.shop);
                bool letterFree = s.shop.freeRerollUsed == 0 && RunStOps.Owns(ref s, RT[RTI.ID_MacroLetter]);
                int rrPrice = cur; if (letterFree) rrPrice = 0;
                int axisPrice = cur + ShopGpu.AxisRerollSurchargeFor(ref s, RT);
                int focus = AxisFocus(ref s, axisPrice, RT);
                int effRr = rrPrice; if (focus != 0) effRr = axisPrice;
                if (s.shop.rerollCount < 5 && effRr <= s.coins && (rrCap < 0 || s.shop.rerollCount < rrCap))
                {
                    u.I[i * UltraGpu.MaxCands + nc] = -1;
                    u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = 0;
                    int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                    u.F[f + 0] = 0.5f; u.F[f + 1] = 0f; u.F[f + 2] = -effRr / 50f;
                    for (int j = 3; j < 13; j++) u.F[f + j] = 0f;
                    u.F[f + 13] = rrNorm;
                    for (int j = 14; j < UWI.Mcd; j++) u.F[f + j] = 0f;
                    if (bestIdx < 0 && s.shop.rerollCount < 3 && s.coins >= effRr + 15) { bestH = 0.5f; bestIdx = nc; }
                    nc++;
                }
                {
                    int exitIdx = nc;
                    u.I[i * UltraGpu.MaxCands + nc] = -2;
                    u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + nc] = 0;
                    int f = fo + UltraGpu.FS_Cf + nc * UWI.Mcd;
                    u.F[f + 0] = 1.0f;
                    for (int j = 1; j < 13; j++) u.F[f + j] = 0f;
                    u.F[f + 13] = rrNorm;
                    for (int j = 14; j < UWI.Mcd; j++) u.F[f + j] = 0f;
                    if (bestIdx < 0 || bestH < 0f) bestIdx = exitIdx;
                    nc++;
                }
                int pick = UltraGpu.Decide(u, i, nOwn, nc, bestIdx, UltraGpu.PortShop, over);
                if (pick < 0 || pick >= nc) break;
                int act = u.I[i * UltraGpu.MaxCands + pick];
                if (act == -2) break;
                if (act == -1)
                {
                    if (!ShopGpu.TryRerollCore(ref s, focus, RT, RK, false)) break;   // sm.TryReroll (gm.ShopReroll ではない = 軸指定でも端子の棚は振り直さない)
                    UltraEssentials(ref s, RT, ST);
                }
                else if (!Buy(ref s, act, RT, ST)) break;
            }
        }

        /// <summary>店の部屋の BOT の入口 (店に入った後 → ExitShop)。 s.phase は ShopVisit で入り MapNavigation で出る。</summary>
        static void Mark(int phase, ref RunSt s, ArrayView<int> ST) { if (ST[SBI.H_Trace] != 0) Interop.WriteLine("[phase {0}] coins={1} rerolls={2}", phase, s.coins, s.shop.rerollCount); }

        public static void VisitUltra(ref RunSt s, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> ST, UltraCtx u)
        {
            float floorEff;
            {
                int d = s.depth < 0 ? 0 : s.depth > 8 ? 8 : s.depth;
                floorEff = Sf(ST, ST[SBI.H_OProvFloor] + d);
                int guardPack = 0;
                while (((float)s.provision <= floorEff || s.provision < s.provisionCap) && guardPack++ < ShopGpu.ProvisionPackStock && ShopGpu.TryBuyProvisionPack(ref s, RT)) { }
                if ((ST[SBI.H_Wanderer] & (1 << d)) != 0 && s.depth >= 0 && s.depth <= 8)
                {
                    int have = RunStOps.GetCons(ref s, RT[RTI.ID_LureCons]);
                    int guardLure = 0;
                    while (have < 2 && s.coins >= 20 && guardLure++ < 2 && ShopGpu.TryBuyLure(ref s, RT)) have++;
                }
            }
            Terminals(ref s, RT, u);
            Mark(1, ref s, ST);
            if (s.shop.rerollCount == 0)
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
            float cut2 = Sf(ST, SBI.H_Cut2), cut3 = Sf(ST, SBI.H_Cut3);
            // 物資の補給・囮罠
            {
                int d = s.depth < 0 ? 0 : s.depth > 8 ? 8 : s.depth;
                float floorEff = Sf(ST, ST[SBI.H_OProvFloor] + d);
                int guardPack = 0;
                while (((float)s.provision <= floorEff || s.provision < s.provisionCap) && guardPack++ < ShopGpu.ProvisionPackStock && ShopGpu.TryBuyProvisionPack(ref s, RT)) { }
                if ((ST[SBI.H_Wanderer] & (1 << d)) != 0 && s.depth >= 0 && s.depth <= 8)
                {
                    int have = RunStOps.GetCons(ref s, RT[RTI.ID_LureCons]);
                    int guardLure = 0;
                    while (have < 2 && s.coins >= 20 && guardLure++ < 2 && ShopGpu.TryBuyLure(ref s, RT)) have++;
                }
            }
            Terminals(ref s, RT, u);
            Mark(1, ref s, ST);

            // 店の頭のリロール (〈目利きの紹介状〉の無料の 1 回 / 〈相場師の算盤〉)
            if (s.shop.rerollCount == 0)
            {
                bool letterFree = s.shop.freeRerollUsed == 0 && RunStOps.Owns(ref s, RT[RTI.ID_MacroLetter]);
                int rp0 = ShopGpu.CurrentRerollPrice(ref s.shop);
                if (letterFree) Reroll(ref s, -1, RT, RK, ST);
                else if (RunStOps.Owns(ref s, RT[RTI.ID_MacroAbacus]) && s.abacusStacks < 10 && rp0 > 0 && s.coins >= rp0 + 10) Reroll(ref s, rp0 + 10, RT, RK, ST);
            }

            // [まとめ 9] AutoRunner.Shop.cs:627 (DoShopRl → ExitShop): Super の段 1〜7 を通らない
            if (u.mode != 0)
            {
                UltraShop(ref s, RT, RK, PT, ST, u);
                ShopGpu.Close(ref s, RT);
                s.shop = default;
                return;
            }

            // フェーズ 1: 売って工面 → 余裕時帯以上を買う
            Mark(2, ref s, ST);
            int sellGuard = 0;
            while (HasUnaffordablePriority(ref s, RT, PT, ST) && SellOneScore0(ref s, RT, RK, PT, ST) && sellGuard++ < 16) { }
            int safety = 0;
            while (BuyPriorityPass(ref s, cut2, RT, PT, ST) && safety++ < 30) { }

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
                if (!lastShop && s.coins - price < residualG) break;
                bool needS = !OwnsAnyS(ref s, RT, ST) && !ShelfHas(ref s, true, RT, ST);
                bool needA = lastShop && !OwnsAnyA(ref s, ST) && !ShelfHas(ref s, false, RT, ST);
                if (band <= 1) { needS = false; needA = false; }
                if (!needS && !needA) break;
                if (!Reroll(ref s, price + (lastShop ? 0 : residualG), RT, RK, ST)) break;
                int s2 = 0;
                while (BuyPriorityPass(ref s, cut2, RT, PT, ST) && s2++ < 30) { }
            }
            // フェーズ 2b: 余剰の再投資
            Mark(4, ref s, ST);
            {
                int surplusGuard = 0, reserve = ST[SBI.H_SurplusReserve];
                while (surplusGuard++ < 8)
                {
                    int price = ShopGpu.CurrentRerollPrice(ref s.shop);
                    if (price <= 0) break;
                    if (s.coins < price + reserve) break;
                    if (BuyPriorityPass(ref s, cut3, RT, PT, ST)) continue;
                    if (!Reroll(ref s, price + reserve, RT, RK, ST)) break;
                    int s3 = 0;
                    while (BuyPriorityPass(ref s, cut3, RT, PT, ST) && s3++ < 30) { }
                }
            }
            // フェーズ 2c: 軸指定リロール (中盤から・1 店 1 回)
            Mark(5, ref s, ST);
            if (s.currentFloor >= 2)
            {
                int sb5 = 0;
                while (BuyPriorityPass(ref s, cut3, RT, PT, ST) && sb5++ < 30) { }
                int price = ShopGpu.CurrentRerollPrice(ref s.shop);
                if (price > 0 && AxisFocus(ref s, price + 12, RT) != 0) Reroll(ref s, price + 12, RT, RK, ST);
                int sb6 = 0;
                while (BuyPriorityPass(ref s, cut3, RT, PT, ST) && sb6++ < 30) { }
            }

            // フェーズ 3: 通常購入
            Mark(6, ref s, ST);
            int stockMax = ST[SBI.H_StockMax];
            if (lastShop)
            {
                StockDefensive(ref s, stockMax, RT, RK, ST);
                int guard = 0; bool bought = true;
                while (bought && guard++ < 40)
                {
                    bought = false;
                    if (EnsureHealStock(ref s, RT, ST)) { bought = true; continue; }
                    if (BuyRanked(ref s, ShopGpu.KindWeapon, 0, RT, PT, ST)) { bought = true; continue; }
                    if (BuyRanked(ref s, ShopGpu.KindDice, 0, RT, PT, ST)) { bought = true; continue; }
                    if (BuyRanked(ref s, ShopGpu.KindPassive, 0, RT, PT, ST)) { bought = true; continue; }
                    if (CanSpendMaterials(ref s, RT) && BuyKind(ref s, ShopGpu.KindMaterial, RT, ST)) { bought = true; continue; }
                    if (BuyKind(ref s, ShopGpu.KindCons, RT, ST)) { bought = true; continue; }
                }
            }
            else
            {
                StockDefensive(ref s, stockMax, RT, RK, ST);
                int g3 = 0;
                while (BuyRanked(ref s, ShopGpu.KindWeapon, ST[SBI.H_WeaponGate], RT, PT, ST) && g3++ < 30) { }
                while (BuyRanked(ref s, ShopGpu.KindDice, 0, RT, PT, ST) && g3++ < 60) { }
                while (BuyRanked(ref s, ShopGpu.KindPassive, ST[SBI.H_PassiveGate], RT, PT, ST) && g3++ < 90) { }
                int needMat = RunFlow.WeaponUpgradeCost(ref s, RT);
                int matBuys = 0, matBuyCap = s.depth >= 4 ? 4 : 2;
                if (CanSpendMaterials(ref s, RT))
                    while (s.weaponMaterials < needMat * 2 && s.coins > ST[SBI.H_MaterialGate] && matBuys++ < matBuyCap && BuyKind(ref s, ShopGpu.KindMaterial, RT, ST)) { }
                int stock = ConsCount(ref s, 0, RT, ST);
                for (int i = 0; i < s.shop.slotCount && stock < stockMax; i++)
                {
                    ulong v = ShopGpu.GetSlotRaw(ref s.shop, i);
                    if (!ShopGpu.SlotSold(v) && s.coins > 20 && ShopGpu.SlotKind(v) == ShopGpu.KindCons && Buy(ref s, i, RT, ST)) stock++;
                }
            }

            // 7 層の店: 所持金を残さない
            Mark(7, ref s, ST);
            if (s.depth >= 7)
            {
                int cheapest = int.MaxValue;
                for (int i = 0; i < s.shop.slotCount; i++)
                {
                    ulong v = ShopGpu.GetSlotRaw(ref s.shop, i);
                    int p = ShopGpu.SlotPrice(v);
                    if (!ShopGpu.SlotSold(v) && p > 0 && p < cheapest) cheapest = p;
                }
                if (cheapest == int.MaxValue) cheapest = 20;
                StockDefensive(ref s, stockMax, RT, RK, ST);
                int spendGuard = 0;
                while (spendGuard++ < 64)
                {
                    int price = ShopGpu.CurrentRerollPrice(ref s.shop);
                    bool canReroll = price > 0 && s.coins >= price + cheapest;
                    int minTier = canReroll ? 3 : 0;   // HighConsumableTier
                    bool bought;
                    int buyGuard = 0;
                    do
                    {
                        bought = false;
                        if (EnsureHealStock(ref s, RT, ST)) { bought = true; continue; }
                        if (BuyRanked(ref s, ShopGpu.KindWeapon, 0, RT, PT, ST)) { bought = true; continue; }
                        if (BuyRanked(ref s, ShopGpu.KindDice, 0, RT, PT, ST)) { bought = true; continue; }
                        if (BuyRanked(ref s, ShopGpu.KindPassive, 0, RT, PT, ST)) { bought = true; continue; }
                        // BuyConsumableAtLeast(minTier)
                        bool bc = false;
                        for (int i = 0; i < s.shop.slotCount && !bc; i++)
                        {
                            ulong v = ShopGpu.GetSlotRaw(ref s.shop, i);
                            if (ShopGpu.SlotSold(v) || ShopGpu.SlotKind(v) != ShopGpu.KindCons) continue;
                            int id = ShopGpu.SlotId(v);
                            int tier = id >= 0 ? ST[ST[SBI.H_OCons] + id * SBI.CStride + SBI.C_Tier] : 0;
                            if (tier < minTier) continue;
                            if (Buy(ref s, i, RT, ST)) bc = true;
                        }
                        if (bc) { bought = true; continue; }
                        if (CanSpendMaterials(ref s, RT) && BuyKind(ref s, ShopGpu.KindMaterial, RT, ST)) { bought = true; continue; }
                    }
                    while (bought && buyGuard++ < 64);
                    if (!canReroll) break;
                    int before = s.coins;
                    Reroll(ref s, price + cheapest, RT, RK, ST);
                    if (s.coins >= before) break;
                }
            }

            ShopGpu.Close(ref s, RT);
            s.shop = default;   // 本物の記録は店の外で棚を持たない (RunRefHarness.Capture)
        }
    }
}
