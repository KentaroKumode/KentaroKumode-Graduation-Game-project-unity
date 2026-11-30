// F の前倒し (Ultra GPU): UMAC 重み読み込み + Ultra 特徴構築用の静的テーブル (UT / UFT)。
using System;
using System.Collections.Generic;
using System.IO;
using AutoTest;
using CombatSystem;
using EventSystem;
using ItemSystem;
using ItemSystem.PassiveSkills;

namespace GpuSim
{
    public static class UWI
    {
        public const int Vocab = 512, Emb = 32, Msd = 28, Mcd = 20, H = 128;
        public const int EncIn = Msd + 2 * Emb;      // 92
        public const int ScIn  = H + Emb + Mcd;      // 180
        public const int O_ItemEmb = 0;
        public const int O_Enc0W   = O_ItemEmb + Vocab * Emb;   // 16384
        public const int O_Enc0B   = O_Enc0W   + H * EncIn;     // 28160
        public const int O_Enc2W   = O_Enc0B   + H;             // 28288
        public const int O_Enc2B   = O_Enc2W   + H * H;         // 44672
        public const int O_Sc0W    = O_Enc2B   + H;             // 44800
        public const int O_Sc0B    = O_Sc0W    + H * ScIn;      // 67840
        public const int O_Sc2W    = O_Sc0B    + H;             // 67968
        public const int O_Sc2B    = O_Sc2W    + H;             // 68096
        public const int TotalFloats = O_Sc2B + 1;              // 68097
    }

    public static class UTI
    {
        // UT ヘッダ (0..15)
        public const int O_ItemPassIdx = 0;    // (N_Items + 1) ints
        public const int O_ItemBanned  = 1;    // (N_Items + 1) ints (0/1)
        public const int O_ConsBanned  = 2;    // N_Cons ints (0/1)
        public const int O_TermIdx     = 3;    // N_Terms ints (300..511)
        public const int O_TermFlags   = 4;    // N_Terms ints (TF_* bits)
        public const int O_EvChoice    = 5;    // MaxEvents * 8 * EvChStride ints
        public const int C_RerollCap   = 6;    // ShopManager.RerollHardCap
        public const int O_LogTab      = 7;    // [まとめ 9] (float)Math.Log(1 + c) の bits (c = 0..C_LogN-1・局面の 4 番)
        public const int C_LogN        = 8;
        public const int O_AllTermIdx  = 9;    // TerminalCards.All[gc] -> UltraMacroPolicy.TerminalIndex (300..511)
        public const int HeaderSize    = 16;

        // UFT ヘッダ (float: 0..3)
        public const int OF_ItemBuyScore = 0;  // (N_Items + 1) floats
        public const int OF_ItemCursePen = 1;  // (N_Items + 1) floats

        // TermFlags bits
        public const int TF_Rare      = 1 << 0;
        public const int TF_Basic     = 1 << 1;
        public const int TF_Attack    = 1 << 2;
        public const int TF_Block     = 1 << 3;
        public const int TF_Disp      = 1 << 4;
        public const int TF_Perm      = 1 << 5;
        public const int TF_HasAxis   = 1 << 6;

        // Event choice static table (per event slot * 8 choices * stride 10)
        public const int MaxEvents = 80;
        public const int MaxChoices = 8;
        public const int EvChStride = 10;
        public const int EC_Flags     = 0;
        public const int EC_SpecPass  = 1;
        public const int EC_TurnCost  = 2;
        public const int EC_HpDelta   = 3;
        public const int EC_HpSetAmt  = 4;
        public const int EC_GoldDelta = 5;
        public const int EC_ProvDelta = 6;
        public const int EC_MaxHpD    = 7;
        public const int EC_Valid     = 8;

        public const int ECF_HasPass   = 1 << 0;
        public const int ECF_HasCons   = 1 << 1;
        public const int ECF_HasCombat = 1 << 2;
        public const int ECF_HasElite  = 1 << 3;
        public const int ECF_HasDebuff = 1 << 4;
        public const int ECF_HasProb   = 1 << 5;
        public const int ECF_HasBuff   = 1 << 6;
        public const int ECF_FlagP     = 1 << 7;
        public const int ECF_Rapier    = 1 << 8;
        public const int ECF_FullHeal  = 1 << 9;
        public const int ECF_Halve     = 1 << 10;
        public const int ECF_HpSet     = 1 << 11;
    }

    public static class UltraTables
    {
        public static int[] UT;
        public static float[] UFT;
        public static float[] Weights;
        public static int WeightsVer;
        public static float[] WireWeights;
        public static bool WireLoaded;
        public static int WireScope = 1;
        public static float[] NavWeights;
        public static bool NavLoaded;
        public static int NavScope = 0;
        public static int UFT_BuyScoreOff, UFT_CursePenOff;

        public static void LoadWeights(string path, int ver = 0)
        {
            byte[] raw = File.ReadAllBytes(path);
            if (raw.Length < 24 || raw[0] != (byte)'U' || raw[1] != (byte)'M' || raw[2] != (byte)'A' || raw[3] != (byte)'C')
                throw new Exception("UMAC ヘッダ不正: " + path);
            using var ms = new MemoryStream(raw);
            using var br = new BinaryReader(ms);
            br.ReadBytes(4);
            int vocab = br.ReadInt32(), emb = br.ReadInt32(), msd = br.ReadInt32(), mcd = br.ReadInt32(), h = br.ReadInt32();
            if (vocab != UWI.Vocab || emb != UWI.Emb || msd != UWI.Msd || mcd != UWI.Mcd || h != UWI.H)
                throw new Exception($"UMAC 次元不一致: ({vocab},{emb},{msd},{mcd},{h})");
            var w = new float[UWI.TotalFloats];
            for (int i = 0; i < w.Length; i++) w[i] = br.ReadSingle();
            Weights = w;
            WeightsVer = ver;

            WireWeights = null; WireScope = 1; WireLoaded = false;
            NavWeights = null; NavScope = 0; NavLoaded = false;
            int chunkBytes = 32 + UWI.TotalFloats * 4;
            int off = 24 + UWI.TotalFloats * 4;
            while (off + chunkBytes <= raw.Length)
            {
                bool isUwir = raw[off] == (byte)'U' && raw[off + 1] == (byte)'W' && raw[off + 2] == (byte)'I' && raw[off + 3] == (byte)'R';
                bool isUnav = raw[off] == (byte)'U' && raw[off + 1] == (byte)'N' && raw[off + 2] == (byte)'A' && raw[off + 3] == (byte)'V';
                if (!isUwir && !isUnav) break;
                ms.Position = off + 4;
                int fmtVer = br.ReadInt32();
                int scope = br.ReadInt32();
                int wv = br.ReadInt32(), we = br.ReadInt32(), wmsd = br.ReadInt32(), wmcd = br.ReadInt32(), wh = br.ReadInt32();
                if (fmtVer != 1 || wv != UWI.Vocab || we != UWI.Emb || wmsd != UWI.Msd || wmcd != UWI.Mcd || wh != UWI.H)
                    throw new Exception($"{(isUwir ? "UWIR" : "UNAV")} 次元不一致: ver={fmtVer} ({wv},{we},{wmsd},{wmcd},{wh})");
                var cw = new float[UWI.TotalFloats];
                for (int i = 0; i < cw.Length; i++) cw[i] = br.ReadSingle();
                if (isUwir) { WireWeights = cw; WireScope = scope; WireLoaded = true; }
                else { NavWeights = cw; NavScope = scope; NavLoaded = true; }
                off += chunkBytes;
            }
        }

        public static void Build()
        {
            if (RunTables.RT == null) RunTables.Build();
            if (EventTables.EvTbl == null) EventTables.Build();
            int nItems = RunTables.RT[RTI.N_Items];
            int nCons  = RunTables.RT[RTI.N_Cons];
            int nTerms = RunTables.RT[RTI.N_Terms];

            var ut = new List<int>(new int[UTI.HeaderSize]);
            ut[UTI.C_RerollCap] = ItemSystem.Shop.ShopManager.RerollHardCap;
            var uft = new List<float>();

            // 1. Item PassiveIndex & Banned & BuyScore & CursePenalty
            ut[UTI.O_ItemPassIdx] = ut.Count;
            for (int id = 0; id <= nItems; id++)
            {
                string name = (id > 0 && id < RunTables.NameByItemId.Length) ? RunTables.NameByItemId[id] : null;
                ut.Add(string.IsNullOrEmpty(name) ? 0 : UltraMacroPolicy.PassiveIndex(name));
            }
            ut[UTI.O_ItemBanned] = ut.Count;
            for (int id = 0; id <= nItems; id++)
            {
                string name = (id > 0 && id < RunTables.NameByItemId.Length) ? RunTables.NameByItemId[id] : null;
                ut.Add(!string.IsNullOrEmpty(name) && BotHooks.IsBanned(name) ? 1 : 0);
            }

            UFT_BuyScoreOff = uft.Count;
            for (int id = 0; id <= nItems; id++)
            {
                string name = (id > 0 && id < RunTables.NameByItemId.Length) ? RunTables.NameByItemId[id] : null;
                uft.Add(string.IsNullOrEmpty(name) ? 0f : LearnedPriorityProvider.BuyScore(name));
            }
            UFT_CursePenOff = uft.Count;
            for (int id = 0; id <= nItems; id++)
            {
                string name = (id > 0 && id < RunTables.NameByItemId.Length) ? RunTables.NameByItemId[id] : null;
                uft.Add(string.IsNullOrEmpty(name) ? 0f : BotHooks.CursePenalty(name));
            }

            // 2. Cons Banned
            ut[UTI.O_ConsBanned] = ut.Count;
            for (int cid = 0; cid < nCons; cid++)
            {
                string name = RunTables.NameByConsId[cid];
                ut.Add(!string.IsNullOrEmpty(name) && BotHooks.IsBanned(name) ? 1 : 0);
            }

            // 3. Terminal Index & Flags
            ut[UTI.O_TermIdx] = ut.Count;
            for (int tid = 0; tid < nTerms; tid++)
            {
                string name = RunTables.NameByTermId[tid];
                ut.Add(string.IsNullOrEmpty(name) ? 0 : UltraMacroPolicy.TerminalIndex(name));
            }
            ut[UTI.O_TermFlags] = ut.Count;
            for (int tid = 0; tid < nTerms; tid++)
            {
                var d = TerminalCards.Get(RunTables.NameByTermId[tid]);
                int f = 0;
                if (d != null)
                {
                    if (d.rare) f |= UTI.TF_Rare;
                    if (d.basic) f |= UTI.TF_Basic;
                    if (d.kind == TerminalKind.Attack) f |= UTI.TF_Attack;
                    if (d.kind == TerminalKind.Block) f |= UTI.TF_Block;
                    if (d.disposable) f |= UTI.TF_Disp;
                    if (d.permanent) f |= UTI.TF_Perm;
                    if (d.axis != null) f |= UTI.TF_HasAxis;
                }
                ut.Add(f);
            }

            // 4. Event choice static features (EventTables.AllDefs の順)
            ut[UTI.O_EvChoice] = ut.Count;
            int evSlots = UTI.MaxEvents * UTI.MaxChoices * UTI.EvChStride;
            int evBase = ut.Count;
            for (int i = 0; i < evSlots; i++) ut.Add(0);
            EventDatabase.EnsureInitialized();
            var allEv = EventDatabase.All;
            int nEv = Math.Min(UTI.MaxEvents, allEv.Count);
            for (int ei = 0; ei < nEv; ei++)
            {
                var def = allEv[ei];
                if (def?.choices == null) continue;
                int nc = Math.Min(UTI.MaxChoices, def.choices.Count);
                for (int ci = 0; ci < nc; ci++)
                {
                    var ch = def.choices[ci];
                    if (ch == null) continue;
                    int o = evBase + (ei * UTI.MaxChoices + ci) * UTI.EvChStride;
                    int flags = 0, specPass = 0, hpD = 0, hpSet = 0, goldD = 0, provD = 0, maxHpD = 0;
                    bool hasGain = false;
                    if (EventChoiceScorer.GrantsRapier(ch)) flags |= UTI.ECF_Rapier;
                    if (ch.effects != null)
                    {
                        foreach (var e in ch.effects)
                        {
                            if (e == null) continue;
                            switch (e.type)
                            {
                                case EventEffectType.HpDelta: hpD += e.amount; break;
                                case EventEffectType.HpFullHeal: flags |= UTI.ECF_FullHeal; break;
                                case EventEffectType.HpHalve: flags |= UTI.ECF_Halve; break;
                                case EventEffectType.HpSetTo: flags |= UTI.ECF_HpSet; hpSet = e.amount; break;
                                case EventEffectType.MaxHpDelta: maxHpD += e.amount; break;
                                case EventEffectType.GoldDelta: goldD += e.amount; break;
                                case EventEffectType.HungerDelta:
                                case EventEffectType.ProvisionDelta: provD += e.amount; break;
                                case EventEffectType.MaterialDelta:
                                case EventEffectType.GainConsumableItem: flags |= UTI.ECF_HasCons; break;
                                case EventEffectType.GainPassiveItem:
                                case EventEffectType.GainSpecificItem:
                                case EventEffectType.OfferPassives:
                                case EventEffectType.TradePassive:
                                    flags |= UTI.ECF_HasPass;
                                    if (specPass == 0 && !string.IsNullOrEmpty(e.param))
                                        specPass = UltraMacroPolicy.PassiveIndex(e.param);
                                    if ((e.type == EventEffectType.GainPassiveItem || e.type == EventEffectType.GainSpecificItem) && !string.IsNullOrEmpty(e.param))
                                        hasGain = true;
                                    break;
                                case EventEffectType.GainFlag: hasGain = true; break;
                                case EventEffectType.EnterCombat: flags |= UTI.ECF_HasCombat; break;
                                case EventEffectType.EnterEliteCombat: flags |= UTI.ECF_HasCombat | UTI.ECF_HasElite; break;
                                case EventEffectType.TimedDebuff:
                                case EventEffectType.PermanentDebuff:
                                case EventEffectType.DiscardPassiveItem:
                                case EventEffectType.DiscardFlag:
                                case EventEffectType.ArmorDurabilityLoss: flags |= UTI.ECF_HasDebuff; break;
                                case EventEffectType.Probability:
                                case EventEffectType.DieRoll: flags |= UTI.ECF_HasProb; break;
                                case EventEffectType.TimedBuff:
                                case EventEffectType.NextShopDiscount:
                                case EventEffectType.NextRestBonus:
                                case EventEffectType.ForgeWeapon:
                                case EventEffectType.Shortcut:
                                case EventEffectType.RevealMap:
                                case EventEffectType.RevealEncounters:
                                case EventEffectType.RevealSupplies:
                                case EventEffectType.OfferDieSwap: flags |= UTI.ECF_HasBuff; break;
                            }
                        }
                    }
                    if (hasGain) flags |= UTI.ECF_FlagP;
                    ut[o + UTI.EC_Flags]     = flags;
                    ut[o + UTI.EC_SpecPass]  = specPass;
                    ut[o + UTI.EC_TurnCost]  = ch.TurnCost;
                    ut[o + UTI.EC_HpDelta]   = hpD;
                    ut[o + UTI.EC_HpSetAmt]  = hpSet;
                    ut[o + UTI.EC_GoldDelta] = goldD;
                    ut[o + UTI.EC_ProvDelta] = provD;
                    ut[o + UTI.EC_MaxHpD]    = maxHpD;
                    ut[o + UTI.EC_Valid]     = 1;
                }
            }

            if (allEv.Count > UTI.MaxEvents) throw new Exception("UltraTables: イベントが " + UTI.MaxEvents + " を超える: " + allEv.Count);
            foreach (var def in allEv) if (def?.choices != null && def.choices.Count > UTI.MaxChoices) throw new Exception("UltraTables: 選択肢が " + UTI.MaxChoices + " を超える: " + def.id);
            ut[UTI.C_LogN] = 1 << 16;
            ut[UTI.O_LogTab] = ut.Count;
            for (int c = 0; c < (1 << 16); c++) ut.Add(BitConverter.SingleToInt32Bits((float)Math.Log(1 + c)));

            ut[UTI.O_AllTermIdx] = ut.Count;
            var allTerms = TerminalCards.All;
            for (int gc = 0; gc < allTerms.Count; gc++)
            {
                var td = allTerms[gc];
                ut.Add(td != null && !string.IsNullOrEmpty(td.id) ? UltraMacroPolicy.TerminalIndex(td.id) : 0);
            }

            UT = ut.ToArray();
            UFT = uft.ToArray();
        }
    }
}
