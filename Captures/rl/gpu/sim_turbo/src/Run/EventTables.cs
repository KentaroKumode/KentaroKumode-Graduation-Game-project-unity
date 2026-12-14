// 段取り 5 (流れ D): イベント 71 件 (event_list 68 + observatory 3) のテーブル焼き込み。
// 起動時に EventDatabase.All を読み込み、条件・選択肢・効果バイトコード・確率/賽ロール分岐をフラット int[] EvTbl へ変換する。
using System;
using System.Collections.Generic;
using AutoTest;
using CombatSystem;
using EventSystem;
using EventSystem.TimedEffects;
using GameLoop;
using ItemSystem;
using ItemSystem.PassiveSkills;

namespace GpuSim
{
    public static class ETI
    {
        // ── ヘッダ (0..63) ──
        public const int N_Events           = 0;
        public const int O_Events           = 1;
        public const int O_Choices          = 2;
        public const int O_Effects          = 3;
        public const int O_Branches         = 4;
        public const int O_DieFaces         = 5;   // N_Dice × 8 (count, f0..f6)
        public const int O_FloorMaxHit      = 6;   // 9 ints (depth 0..8)
        public const int O_TimedDebuffW     = 7;   // 16 floats (bits)
        public const int O_TermAvgPts       = 8;   // 2 floats (nonRare, rare)
        public const int O_FloorPrices      = 9;   // 6 × 5 floats (hpPrice, provPrice, passPrice, consPrice, hpLossPrice) — ILGPU O1 の定数結合回避

        public const int ID_FlagObs         = 16;
        public const int ID_FlagProphecy    = 17;
        public const int ID_FlagConviction  = 18;
        public const int ID_EvObs0          = 19;
        public const int ID_EvObs1          = 20;
        public const int ID_EvObs2          = 21;
        public const int ID_Resolve         = 22;
        public const int ID_Conviction      = 23;
        public const int ID_Truth           = 24;
        public const int ID_VescaClock      = 25;
        public const int ID_ChevalierRapier = 26;
        public const int HeaderSize         = 64;

        // ── Event (Stride = 12) ──
        public const int EvStride = 12;
        public const int EV_FloorMin = 0, EV_FloorMax = 1, EV_Flags = 2, EV_PrioChanceBits = 3;
        public const int EV_ReqFlagLo = 4, EV_ReqFlagHi = 5, EV_ReqPass0 = 6, EV_ReqPass1 = 7;
        public const int EV_ChOff = 8, EV_ChCnt = 9, EV_ChainFlag = 10, EV_Reserved = 11;
        public const int EvF_Once = 1, EvF_Prio = 2, EvF_Rare = 4, EvF_Summon = 8, EvF_HasRandEv = 16, EvF_ConvChain = 32;
        public const int EvF_WtPursuit = 64, EvF_WtMap = 128, EvF_WtMat = 256;

        // ── Choice (Stride = 8) ──
        public const int ChStride = 8;
        public const int CH_EffOff = 0, CH_EffCnt = 1, CH_GoldCost = 2, CH_ProvCost = 3;
        public const int CH_MatCost = 4, CH_Flags = 5, CH_PushTot = 6, CH_Reserved = 7;
        public const int ChF_Trade = 1, ChF_Forge = 2, ChF_Shake = 4, ChF_Req = 8, ChF_Rapier = 16;

        // ── Effect (Stride = 8) ──
        public const int EffStride = 8;
        public const int EF_Type = 0, EF_Amount = 1, EF_ParamId = 2, EF_ArgId = 3;
        public const int EF_Flags = 4, EF_BrOff = 5, EF_BrCnt = 6, EF_Extra = 7;
        public const int EfF_PostCombat = 1, EfF_Benefit = 2, EfF_Cost = 4, EfF_BlocksShort = 8;

        // ── Branch (Stride = 4) ──
        public const int BrStride = 4;
        public const int BR_WeightBits = 0, BR_EffOff = 1, BR_EffCnt = 2, BR_Reserved = 3;
    }

    public static class EventTables
    {
        public static int[] EvTbl;
        public static readonly Dictionary<string, int> EvIdxById = new Dictionary<string, int>();
        public static string[] EvIdByIdx;
        public static string[] EvNameByIdx;

        public static void Build()
        {
            EventDatabase.EnsureInitialized();
            var all = EventDatabase.All;
            if (all.Count == 0) throw new Exception("EventTables: EventDatabase.All が空");
            if (all.Count > 128) throw new Exception("EventTables: イベント 128 件超: " + all.Count);

            EvIdxById.Clear();
            EvIdByIdx = new string[all.Count];
            EvNameByIdx = new string[all.Count];

            // 1. 先に全フラグ / 時限バフ / 時限デバフを RunTables に登録
            RunTables.EnsureFlag(GameManager.ObservatorySeenFlag);
            RunTables.EnsureFlag(ItemIds.HardshipProphecy);
            RunTables.EnsureFlag(ItemIds.HardshipConviction);
            foreach (var ev in all)
            {
                if (ev.condition?.requiredFlags != null)
                    foreach (var fl in ev.condition.requiredFlags) RunTables.EnsureFlag(fl);
                if (ev.choices != null)
                    foreach (var ch in ev.choices)
                        if (ch?.effects != null) RegisterEffectStrings(ch.effects);
            }

            // 2. イベント・選択肢・効果・分岐をコンパイル
            var evArr = new List<int>();
            var chArr = new List<int>();
            var effArr = new List<int>();
            var brArr = new List<int>();

            for (int ei = 0; ei < all.Count; ei++)
            {
                var ev = all[ei];
                EvIdxById[ev.id] = ei;
                EvIdByIdx[ei] = ev.id;
                EvNameByIdx[ei] = ev.name;

                var cond = ev.condition ?? new EventCondition();
                int fl = 0;
                if (cond.onceOnly) fl |= ETI.EvF_Once;
                if (cond.priority) fl |= ETI.EvF_Prio;
                if (cond.rare) fl |= ETI.EvF_Rare;
                if (cond.summonOnly) fl |= ETI.EvF_Summon;
                if (EventDatabase.ContainsRandomEvent(ev)) fl |= ETI.EvF_HasRandEv;
                if (ev.name == "預言者の石板" || ev.name == "啓示" || ev.name == "災厄の予兆") fl |= ETI.EvF_ConvChain;
                if (cond.weightTags != null)
                {
                    foreach (var t in cond.weightTags)
                    {
                        if (t == EventWeights.TagPursuit) fl |= ETI.EvF_WtPursuit;
                        else if (t == EventWeights.TagMap) fl |= ETI.EvF_WtMap;
                        else if (t == EventWeights.TagMaterial) fl |= ETI.EvF_WtMat;
                    }
                }
                float prioChance = (fl & ETI.EvF_ConvChain) != 0 ? 1.0f : 0.6f;

                ulong reqFlagMask = 0UL;
                int chainFlag = -1;
                if (cond.requiredFlags != null)
                {
                    foreach (var f in cond.requiredFlags)
                    {
                        int fid = RunTables.EnsureFlag(f);
                        if (fid >= 0) reqFlagMask |= 1UL << fid;
                        if (f == ItemIds.HardshipProphecy || f == ItemIds.HardshipConviction) chainFlag = fid;
                    }
                }

                int rp0 = 0, rp1 = 0;
                if (cond.requiredPassiveItems != null)
                {
                    if (cond.requiredPassiveItems.Count > 2)
                        throw new Exception("EventTables: requiredPassiveItems > 2: " + ev.name);
                    if (cond.requiredPassiveItems.Count >= 1 && RunTables.ItemIdByName.TryGetValue(cond.requiredPassiveItems[0], out int p0)) rp0 = p0;
                    if (cond.requiredPassiveItems.Count >= 2 && RunTables.ItemIdByName.TryGetValue(cond.requiredPassiveItems[1], out int p1)) rp1 = p1;
                }

                int chOff = chArr.Count / ETI.ChStride;
                int chCnt = ev.choices?.Count ?? 0;
                if (chCnt > 8) throw new Exception("EventTables: choices > 8: " + ev.name);

                for (int ci = 0; ci < chCnt; ci++)
                {
                    var ch = ev.choices[ci];
                    int eOff = effArr.Count / ETI.EffStride;
                    int eCnt = ch?.effects?.Count ?? 0;

                    int gCost = 0, pCost = 0, mCost = 0, cfl = 0, pushTot = 0;
                    if (ch != null && ch.effects != null)
                    {
                        if (ch.Has(EventEffectType.TradePassive)) cfl |= ETI.ChF_Trade;
                        if (ch.Has(EventEffectType.ForgeWeapon)) cfl |= ETI.ChF_Forge;
                        if (ch.Has(EventEffectType.ShakeOffPursuer)) cfl |= ETI.ChF_Shake;
                        if (ch.Has(EventEffectType.Requirement)) cfl |= ETI.ChF_Req;
                        if (EventChoiceScorer.GrantsRapier(ch)) cfl |= ETI.ChF_Rapier;
                        foreach (var e in ch.effects)
                        {
                            if (e == null) continue;
                            if (!e.postCombat && e.amount < 0 && EventEffectRoles.BlocksWhenShort(e))
                            {
                                if (e.type == EventEffectType.GoldDelta) gCost -= e.amount;
                                else if (e.type == EventEffectType.ProvisionDelta || e.type == EventEffectType.HungerDelta) pCost -= e.amount;
                                else if (e.type == EventEffectType.MaterialDelta) mCost -= e.amount;
                            }
                            if (e.type == EventEffectType.PushPursuer) pushTot += e.amount;
                        }
                    }

                    // 親の effects を先に連続配置し、分岐内の sub-effects は後ろへ積む
                    int baseSlot = effArr.Count;
                    for (int k = 0; k < eCnt * ETI.EffStride; k++) effArr.Add(0);
                    for (int k = 0; k < eCnt; k++)
                        EncodeEffect(ch.effects[k], effArr, baseSlot + k * ETI.EffStride, brArr, 0);

                    chArr.Add(eOff);
                    chArr.Add(eCnt);
                    chArr.Add(gCost);
                    chArr.Add(pCost);
                    chArr.Add(mCost);
                    chArr.Add(cfl);
                    chArr.Add(pushTot);
                    chArr.Add(0);
                }

                evArr.Add(cond.floorMin);
                evArr.Add(cond.floorMax);
                evArr.Add(fl);
                evArr.Add(BitConverter.SingleToInt32Bits(prioChance));
                evArr.Add((int)(reqFlagMask & 0xFFFFFFFFUL));
                evArr.Add((int)(reqFlagMask >> 32));
                evArr.Add(rp0);
                evArr.Add(rp1);
                evArr.Add(chOff);
                evArr.Add(chCnt);
                evArr.Add(chainFlag);
                evArr.Add(0);
            }

            // 3. フラット int[] EvTbl 組み立て
            var buf = new List<int>(new int[ETI.HeaderSize]);
            int AddSec(IList<int> data) { int off = buf.Count; buf.AddRange(data); return off; }

            buf[ETI.N_Events] = all.Count;
            buf[ETI.O_Events] = AddSec(evArr);
            buf[ETI.O_Choices] = AddSec(chArr);
            buf[ETI.O_Effects] = AddSec(effArr);
            buf[ETI.O_Branches] = AddSec(brArr);

            // DieFaces (N_Dice × 10: count, f0..f8 — 8面賽〈古銭の賽〉を切らずに格納)
            int nDice = RunTables.RT[RTI.N_Dice];
            var df = new int[nDice * 10];
            for (int di = 0; di < nDice; di++)
            {
                var faces = EquippedDie.FacesOf(RunTables.NameByDieId[di]);
                int o = di * 10;
                df[o] = faces != null ? Math.Min(9, faces.Length) : 0;
                for (int k = 0; k < df[o]; k++) df[o + 1 + k] = faces[k];
            }
            buf[ETI.O_DieFaces] = AddSec(df);

            // FloorMaxHit (depth 0..8)
            var fmh = new int[9];
            var tmpRun = new RunState();
            for (int d = 0; d <= 8; d++)
            {
                // EstimateFloorMaxHit は run.Depth (= FloorPlan.DepthOf(currentFloor)) を見る
                // currentFloor から depth への逆引きは 0->0, 1->1, 2->3, 3->5, 4->6, 5->7
                int ord = d == 0 ? 0 : d == 1 ? 1 : d <= 3 ? 2 : d <= 5 ? 3 : d == 6 ? 4 : 5;
                tmpRun.currentFloor = ord;
                fmh[d] = AutoRunner.EstimateFloorMaxHit(tmpRun);
            }
            buf[ETI.O_FloorMaxHit] = AddSec(fmh);

            // TimedDebuffW (16 floats)
            var tdw = new int[16];
            for (int i = 0; i < 16; i++)
            {
                float w = 1f;
                if (i < RunTables.NameByDebuffId.Count)
                {
                    string nm = RunTables.NameByDebuffId[i];
                    float per = nm == TimedDebuffRule.SentimentName ? 1.0f
                              : nm == TimedDebuffRule.GuiltName ? 0.7f
                              : nm == TimedDebuffRule.HelplessName ? 0.3f : -1f;
                    w = per < 0f ? 1f : per * TimedEffectRegistry.GetDefaultCharges(nm);
                }
                tdw[i] = BitConverter.SingleToInt32Bits(w);
            }
            buf[ETI.O_TimedDebuffW] = AddSec(tdw);

            // TermAvgPts (non-rare, rare)
            var tap = new int[2];
            tap[0] = BitConverter.SingleToInt32Bits(2f);
            tap[1] = BitConverter.SingleToInt32Bits(3f);
            buf[ETI.O_TermAvgPts] = AddSec(tap);

            // FloorPrices (fl=0..5 × 5: hpPrice, provPrice, passPrice, consPrice, hpLossPrice)
            var fp = new int[6 * 5];
            for (int fl = 0; fl < 6; fl++)
            {
                tmpRun.currentFloor = fl;
                float prog = ItemSystem.Shop.ShopManager.ProgressPriceMultiplier(tmpRun);
                float hpP = EventGpu.PRICE_HP * prog;
                float provP = Math.Max(EventGpu.PRICE_PROVISION_MIN, 5f * hpP);
                float passP = EventGpu.PRICE_PASSIVE * prog;
                float consP = EventGpu.PRICE_CONSUMABLE * prog;
                float hpLossP = hpP * EventGpu.HP_LOSS_PREMIUM;
                fp[fl * 5 + 0] = BitConverter.SingleToInt32Bits(hpP);
                fp[fl * 5 + 1] = BitConverter.SingleToInt32Bits(provP);
                fp[fl * 5 + 2] = BitConverter.SingleToInt32Bits(passP);
                fp[fl * 5 + 3] = BitConverter.SingleToInt32Bits(consP);
                fp[fl * 5 + 4] = BitConverter.SingleToInt32Bits(hpLossP);
            }
            buf[ETI.O_FloorPrices] = AddSec(fp);

            // 既知 ID
            buf[ETI.ID_FlagObs]         = RunTables.EnsureFlag(GameManager.ObservatorySeenFlag);
            buf[ETI.ID_FlagProphecy]    = RunTables.EnsureFlag(ItemIds.HardshipProphecy);
            buf[ETI.ID_FlagConviction]  = RunTables.EnsureFlag(ItemIds.HardshipConviction);
            buf[ETI.ID_EvObs0]          = FindEvByName(GameManager.ObservatoryEventName);
            buf[ETI.ID_EvObs1]          = FindEvByName(GameManager.ObservatoryRevisitEventName);
            buf[ETI.ID_EvObs2]          = FindEvByName(GameManager.ObservatoryRevisitCopyEventName);
            buf[ETI.ID_Resolve]         = ItemIdOf(ConvictionSystem.IdResolve);
            buf[ETI.ID_Conviction]      = ItemIdOf(ConvictionSystem.IdConviction);
            buf[ETI.ID_Truth]           = ItemIdOf(ConvictionSystem.IdTruth);
            buf[ETI.ID_VescaClock]      = ItemIdOf(ItemIds.VescaClock);
            buf[ETI.ID_ChevalierRapier] = ItemIdOf(ItemIds.ChevalierRapier);

            EvTbl = buf.ToArray();
        }

        private static int FindEvByName(string name)
        {
            for (int i = 0; i < EvNameByIdx.Length; i++) if (EvNameByIdx[i] == name) return i;
            return -1;
        }

        private static int ItemIdOf(string name)
            => !string.IsNullOrEmpty(name) && RunTables.ItemIdByName.TryGetValue(name, out int id) ? id : 0;

        private static void RegisterEffectStrings(List<EventEffect> effs)
        {
            foreach (var e in effs)
            {
                if (e == null) continue;
                if ((e.type == EventEffectType.GainFlag || e.type == EventEffectType.DiscardFlag) && !string.IsNullOrEmpty(e.param))
                    RunTables.EnsureFlag(e.param);
                else if (e.type == EventEffectType.TimedBuff && !string.IsNullOrEmpty(e.param))
                    RunTables.EnsureBuff(e.param);
                else if (e.type == EventEffectType.TimedDebuff && !string.IsNullOrEmpty(e.param))
                    RunTables.EnsureDebuff(e.param);
                if (e.branches != null)
                    foreach (var br in e.branches)
                        if (br != null) RegisterEffectStrings(br);
            }
        }

        private static void EncodeEffect(EventEffect e, List<int> effArr, int dstOff, List<int> brArr, int depth)
        {
            if (e == null) return;
            int paramId = -1, argId = 0, extra = 0;
            int fl = 0;
            if (e.postCombat) fl |= ETI.EfF_PostCombat;
            var role = EventEffectRoles.RoleOf(e);
            if (role == EventEffectRole.Benefit) fl |= ETI.EfF_Benefit;
            else if (role == EventEffectRole.Cost) fl |= ETI.EfF_Cost;
            if (EventEffectRoles.BlocksWhenShort(e)) fl |= ETI.EfF_BlocksShort;

            switch (e.type)
            {
                case EventEffectType.GainPassiveItem:
                case EventEffectType.DiscardPassiveItem:
                    if (!string.IsNullOrEmpty(e.param))
                    {
                        paramId = ItemIdOf(e.param);
                        extra = LearnedPriorityProvider.IsSRank(e.param) ? 2 : LearnedPriorityProvider.IsARank(e.param) ? 1 : 0;
                    }
                    break;
                case EventEffectType.GainSpecificItem:
                    if (!string.IsNullOrEmpty(e.param))
                    {
                        var it = ItemDatabase.Instance?.GetItem(e.param);
                        if (it != null && it.category == ItemCategory.Consumable)
                        {
                            argId = 2;
                            paramId = RunTables.ConsIdByName.TryGetValue(e.param, out int cid) ? cid : -1;
                        }
                        else
                        {
                            argId = (it != null && it.category == ItemCategory.Weapon) ? 1 : 0;
                            paramId = ItemIdOf(e.param);
                        }
                        extra = LearnedPriorityProvider.IsSRank(e.param) ? 2 : LearnedPriorityProvider.IsARank(e.param) ? 1 : 0;
                    }
                    break;
                case EventEffectType.GainConsumableItem:
                    if (!string.IsNullOrEmpty(e.param))
                    {
                        paramId = RunTables.ConsIdByName.TryGetValue(e.param, out int cid) ? cid : -1;
                        extra = LearnedPriorityProvider.IsSRank(e.param) ? 2 : 0;
                    }
                    break;
                case EventEffectType.GainFlag:
                case EventEffectType.DiscardFlag:
                    paramId = RunTables.EnsureFlag(e.param);
                    break;
                case EventEffectType.TimedBuff:
                    paramId = RunTables.EnsureBuff(e.param);
                    extra = TimedEffectRegistry.GetDefaultCharges(e.param);
                    break;
                case EventEffectType.TimedDebuff:
                    paramId = RunTables.EnsureDebuff(e.param);
                    extra = TimedEffectRegistry.GetDefaultCharges(e.param);
                    break;
                case EventEffectType.OfferTerminals:
                    paramId = (e.param == EventEffectRoles.RareTerminal) ? 1 : 0;
                    break;
                case EventEffectType.DieRoll:
                    paramId = (int)e.dieRollKind;
                    break;
                case EventEffectType.Requirement:
                    if (e.param == EventEffectRoles.ReqAxis) { paramId = 1; argId = RunTables.AxisIdOf(e.arg); }
                    else if (e.param == EventEffectRoles.ReqWeapon)
                    {
                        paramId = 2;
                        string wf = EventEffectRoles.FamilyOfWord(e.arg);
                        argId = wf == "sword" ? 1 : wf == "axe" ? 2 : wf == "dagger" ? 3 : wf == "shield" ? 4 : 0;
                    }
                    else if (e.param == EventEffectRoles.ReqProvision) { paramId = 3; }
                    break;
            }

            int brOff = 0, brCnt = 0;
            if ((e.type == EventEffectType.Probability || e.type == EventEffectType.DieRoll) && e.branches != null && e.branches.Count > 0)
            {
                if (depth > 0) throw new Exception("EventTables: nested Probability/DieRoll depth > 1");
                brCnt = e.branches.Count;
                brOff = brArr.Count / ETI.BrStride;
                int brBase = brArr.Count;
                for (int k = 0; k < brCnt * ETI.BrStride; k++) brArr.Add(0);
                for (int bi = 0; bi < brCnt; bi++)
                {
                    var sub = e.branches[bi];
                    float w = (e.branchWeights != null && bi < e.branchWeights.Count) ? e.branchWeights[bi] : 1f;
                    int sOff = effArr.Count / ETI.EffStride;
                    int sCnt = sub?.Count ?? 0;
                    int sBase = effArr.Count;
                    for (int k = 0; k < sCnt * ETI.EffStride; k++) effArr.Add(0);
                    for (int si = 0; si < sCnt; si++)
                        EncodeEffect(sub[si], effArr, sBase + si * ETI.EffStride, brArr, depth + 1);
                    brArr[brBase + bi * ETI.BrStride + ETI.BR_WeightBits] = BitConverter.SingleToInt32Bits(w);
                    brArr[brBase + bi * ETI.BrStride + ETI.BR_EffOff] = sOff;
                    brArr[brBase + bi * ETI.BrStride + ETI.BR_EffCnt] = sCnt;
                }
            }

            effArr[dstOff + ETI.EF_Type] = (int)e.type;
            effArr[dstOff + ETI.EF_Amount] = e.amount;
            effArr[dstOff + ETI.EF_ParamId] = paramId;
            effArr[dstOff + ETI.EF_ArgId] = argId;
            effArr[dstOff + ETI.EF_Flags] = fl;
            effArr[dstOff + ETI.EF_BrOff] = brOff;
            effArr[dstOff + ETI.EF_BrCnt] = brCnt;
            effArr[dstOff + ETI.EF_Extra] = extra;
        }
    }
}
