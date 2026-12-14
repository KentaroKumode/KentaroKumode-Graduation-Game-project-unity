// 段取り 5 (流れ D): イベント 71 件の抽選・選択肢可否・BOT 評価 (EventChoiceScorer + CompatPrng)・実行器 (EventEffectExecutor) の GPU 実装。
// ILGPU 1.5.3 互換 (再帰・fixed・stackalloc・展開されない ref RunSt 呼び出しを禁止)。
using System.Runtime.CompilerServices;
using ILGPU;

namespace GpuSim
{
    public partial struct EvSt
    {
        public int currentEvId;       // -1 = なし
        public int pickedChoice;
        public int pickedBranch;
        public int triggerCombat;
        public int triggerElite;
        public int triggerRandomEv;
        public int pendingTurns;
        public int relicsGained;
        public int otherGains;
        public int choiceCount;
        public int availMask;
        public int bestChoice;
    }

    public static class EventGpu
    {
        // EventEffectType 定数 (EventEffectType.cs と 1 対 1)
        public const int ET_None = 0, ET_HpDelta = 1, ET_HpFullHeal = 2, ET_HpSetTo = 3, ET_HpHalve = 4;
        public const int ET_MaxHpDelta = 5, ET_GoldDelta = 6, ET_HungerDelta = 7, ET_ProvisionDelta = 8;
        public const int ET_MaterialDelta = 9, ET_ArmorDurabilityLoss = 10, ET_TimedBuff = 11, ET_TimedDebuff = 12;
        public const int ET_PermanentDebuff = 13, ET_GainPassive = 14, ET_GainCons = 15, ET_GainSpecific = 16;
        public const int ET_GainFlag = 17, ET_DiscardFlag = 18, ET_DiscardPassive = 19, ET_EnterCombat = 20;
        public const int ET_EnterElite = 21, ET_RandomEvent = 22, ET_Probability = 23, ET_CircusHandover = 24;
        public const int ET_ObsCopy = 25, ET_TurnsPass = 26, ET_RevealMap = 27, ET_RevealEnc = 28;
        public const int ET_RevealSup = 29, ET_ShakeOff = 30, ET_PushPursuer = 31, ET_PullPursuer = 32;
        public const int ET_Shortcut = 33, ET_ShiftFront = 34, ET_OfferPassives = 35, ET_TradePassive = 36;
        public const int ET_ForgeWeapon = 37, ET_NextShopDisc = 38, ET_NextRestBonus = 39, ET_VescaClock = 40;
        public const int ET_GainTruth = 41, ET_DieRoll = 42, ET_Requirement = 43, ET_OfferDieSwap = 44;
        public const int ET_OfferAxisPassives = 45, ET_OfferTerminals = 46, ET_RemoveTerminal = 47;

        public const float V_UNAVAILABLE = -10000f;
        public const float V_LETHAL_VETO = -400f;
        public const float PRICE_PASSIVE = 19.8f;
        public const float PRICE_CONSUMABLE = 13.3f;
        public const float PRICE_HP = 0.41f;
        public const float PRICE_MATERIAL = 2.0f;
        public const float PRICE_PROVISION_MIN = 2.0f;
        public const float HP_LOSS_PREMIUM = 1.2f;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsEventAvailable(ref RunSt s, int ei, bool excludeRandom, ArrayView<int> ET)
        {
            int o = ET[ETI.O_Events] + ei * ETI.EvStride;
            int fl = ET[o + ETI.EV_Flags];
            if ((fl & ETI.EvF_Summon) != 0) return false;
            if (excludeRandom && (fl & ETI.EvF_HasRandEv) != 0) return false;
            if (s.depth < ET[o + ETI.EV_FloorMin] || s.depth > ET[o + ETI.EV_FloorMax]) return false;
            if ((fl & ETI.EvF_Once) != 0 && RunStOps.HasSeenEv(ref s, ei)) return false;
            ulong reqFlags = ((ulong)(uint)ET[o + ETI.EV_ReqFlagLo]) | (((ulong)(uint)ET[o + ETI.EV_ReqFlagHi]) << 32);
            if ((s.ownedFlags & reqFlags) != reqFlags) return false;
            int rp0 = ET[o + ETI.EV_ReqPass0];
            if (rp0 > 0 && !RunStOps.Owns(ref s, rp0)) return false;
            int rp1 = ET[o + ETI.EV_ReqPass1];
            if (rp1 > 0 && !RunStOps.Owns(ref s, rp1)) return false;
            return true;
        }

        /// <summary>EventDatabase.Pick の GPU 実装 (FreeMap == null 時も完全一致)。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int PickEvent(ref RunSt s, bool excludeRandom, ArrayView<int> ET, ArrayView<ulong> RKTable)
        {
            int nEv = ET[ETI.N_Events];
            int evBase = ET[ETI.O_Events];
            BitSet128 avail = default;
            BitSet128 prio = default;
            int availCnt = 0, prioCnt = 0;

            for (int ei = 0; ei < nEv; ei++)
            {
                if (!IsEventAvailable(ref s, ei, excludeRandom, ET)) continue;
                BitSet128.Set(ref avail, ei);
                availCnt++;
                if ((ET[evBase + ei * ETI.EvStride + ETI.EV_Flags] & ETI.EvF_Prio) != 0)
                { BitSet128.Set(ref prio, ei); prioCnt++; }
            }
            if (availCnt == 0) return -1;

            // 確信チェーン隔離
            if (prioCnt > 0)
            {
                int activeChain = RunStOps.HasFlag(ref s, ET[ETI.ID_FlagProphecy]) ? ET[ETI.ID_FlagProphecy]
                                : RunStOps.HasFlag(ref s, ET[ETI.ID_FlagConviction]) ? ET[ETI.ID_FlagConviction] : -1;
                if (activeChain >= 0)
                {
                    BitSet128 chOnly = default;
                    int chCnt = 0;
                    for (int ei = 0; ei < nEv; ei++)
                        if (BitSet128.Get(ref prio, ei) && ET[evBase + ei * ETI.EvStride + ETI.EV_ChainFlag] == activeChain)
                        { BitSet128.Set(ref chOnly, ei); chCnt++; }
                    if (chCnt > 0) { prio = chOnly; prioCnt = chCnt; }
                }
            }

            BitSet128 pool = avail;
            if (prioCnt > 0)
            {
                float maxC = 0f;
                for (int ei = 0; ei < nEv; ei++)
                {
                    if (!BitSet128.Get(ref prio, ei)) continue;
                    float c = Interop.IntAsFloat((uint)ET[evBase + ei * ETI.EvStride + ETI.EV_PrioChanceBits]);
                    if (c > maxC) maxC = c;
                }
                if (RunRng.Value(ref s.rng, RKTable, RK.EventDb1) < maxC) pool = prio;
            }

            float total = 0f;
            int lastEi = -1;
            for (int ei = 0; ei < nEv; ei++)
            {
                if (!BitSet128.Get(ref pool, ei)) continue;
                total += EventWeight(ref s, ei, ET);
                lastEi = ei;
            }
            float r = RunRng.Value(ref s.rng, RKTable, RK.EventDb2) * total;
            for (int ei = 0; ei < nEv; ei++)
            {
                if (!BitSet128.Get(ref pool, ei)) continue;
                r -= EventWeight(ref s, ei, ET);
                if (r <= 0f) return ei;
            }
            return lastEi;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float EventWeight(ref RunSt s, int ei, ArrayView<int> ET)
        {
            int fl = ET[ET[ETI.O_Events] + ei * ETI.EvStride + ETI.EV_Flags];
            float w = (fl & ETI.EvF_Rare) != 0 ? 0.33f : 1f;
            if ((fl & ETI.EvF_WtMat) != 0)
            {
                if (s.weaponMaterials >= 20) w *= 2f;
                else if (s.weaponMaterials >= 10) w *= 1.5f;
            }
            return w;
        }

        // ── 選択肢の可否 (EventChoice.IsAvailable / Selectable) ──
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool CanTradePassive(ref RunSt s, ArrayView<int> RT) => LowestTierPassiveIdx(ref s, RT) >= 0;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int LowestTierPassiveIdx(ref RunSt s, ArrayView<int> RT)
        {
            int itemBase = RT[RTI.O_Items];
            int bestIdx = -1, bestR = 99;
            for (int i = 0; i < s.nfx; i++)
            {
                int id = RunStOps.GetFx(ref s, i);
                if (id <= 0) continue;
                int o = itemBase + id * RTI.ItemStride;
                if (RT[o + RTI.IF_Cat] != 0) continue;
                if ((RT[o + RTI.IF_Flags] & RTI.FlagTrade) == 0) continue;
                int r = RT[o + RTI.IF_Rarity];
                if (bestIdx < 0 || r < bestR) { bestR = r; bestIdx = i; }
            }
            return bestIdx;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int WeaponUpgradeCost(ref RunSt s, ArrayView<int> RT)
        {
            if (s.equippedWeaponId <= 0) return int.MaxValue;
            int o = RT[RTI.O_Items] + s.equippedWeaponId * RTI.ItemStride;
            int wFam = RT[o + RTI.IF_WpnFam];
            int n = RT[o + RTI.IF_WpnTier];
            bool prog = (RT[o + RTI.IF_Flags] & RTI.FlagProgWpn) != 0;
            int stage;
            if (wFam <= 0 || n <= 0) stage = 0;
            else if (prog) { stage = (n - 2) * 2 + (s.weaponPlus > 0 ? 1 : 0); if (stage < 0) stage = 0; }
            else stage = n - 1;
            if (stage >= 5) return int.MaxValue;
            int cost = stage <= 1 ? 2 : stage == 2 ? 3 : stage == 3 ? 4 : 5;
            int nextW = RT[o + RTI.IF_NextWpn];
            if (prog)
            {
                if (s.weaponPlus > 0 && nextW <= 0) return int.MaxValue;
                return cost;
            }
            return nextW > 0 ? cost : int.MaxValue;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool RequirementMet(ref RunSt s, int chIdx, ArrayView<int> RT, ArrayView<int> ET)
        {
            int co = ET[ETI.O_Choices] + chIdx * ETI.ChStride;
            if ((ET[co + ETI.CH_Flags] & ETI.ChF_Req) == 0) return true;
            int eOff = ET[co + ETI.CH_EffOff], eCnt = ET[co + ETI.CH_EffCnt];
            int efBase = ET[ETI.O_Effects];
            int wFam = s.equippedWeaponId > 0 ? RT[RT[RTI.O_Items] + s.equippedWeaponId * RTI.ItemStride + RTI.IF_WpnFam] : 0;
            for (int k = 0; k < eCnt; k++)
            {
                int eo = efBase + (eOff + k) * ETI.EffStride;
                if (ET[eo + ETI.EF_Type] != ET_Requirement) continue;
                int kind = ET[eo + ETI.EF_ParamId];
                int arg = ET[eo + ETI.EF_ArgId];
                int amt = ET[eo + ETI.EF_Amount];
                if (kind == 1 && LootPool.CountAxisOwned(ref s, arg, RT) < amt) return false;
                if (kind == 2 && (wFam == 0 || wFam != arg)) return false;
                if (kind == 3 && s.provision < amt) return false;
            }
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool EffectHappens(ref RunSt s, int eo, bool hasMap, ArrayView<int> RT, ArrayView<int> ET)
        {
            int ty = ET[eo + ETI.EF_Type];
            if (ty == ET_TradePassive) return CanTradePassive(ref s, RT);
            if (ty == ET_ForgeWeapon) return WeaponUpgradeCost(ref s, RT) != int.MaxValue;
            if (ty == ET_RemoveTerminal) return s.deckCount > RT[RTI.C_MinDeckSize];
            if (ty == ET_RevealMap || ty == ET_RevealEnc || ty == ET_RevealSup || ty == ET_Shortcut) return hasMap;
            if (ty == ET_ShakeOff || ty == ET_PushPursuer || ty == ET_PullPursuer) return hasMap && s.map.foeAlive != 0;
            if (ty == ET_ShiftFront) return hasMap && (s.depth == 1 || s.depth == 3 || s.depth == 5 || s.depth == 6);
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool ChoiceIsAvailable(ref RunSt s, int chIdx, bool hasMap, ArrayView<int> RT, ArrayView<int> ET)
        {
            if (!RequirementMet(ref s, chIdx, RT, ET)) return false;
            int co = ET[ETI.O_Choices] + chIdx * ETI.ChStride;
            if (s.coins < ET[co + ETI.CH_GoldCost]) return false;
            if (s.provision < ET[co + ETI.CH_ProvCost]) return false;
            int mCost = ET[co + ETI.CH_MatCost];
            if ((ET[co + ETI.CH_Flags] & ETI.ChF_Forge) != 0)
            {
                int wc = WeaponUpgradeCost(ref s, RT);
                if (wc != int.MaxValue) mCost += wc;
            }
            if (s.weaponMaterials < mCost) return false;

            // NothingGainedReason: 得になる効果が 1 つ以上あり、その全部が起きないなら不可
            int eOff = ET[co + ETI.CH_EffOff], eCnt = ET[co + ETI.CH_EffCnt];
            int efBase = ET[ETI.O_Effects];
            int benCnt = 0, benHappens = 0;
            for (int k = 0; k < eCnt; k++)
            {
                int eo = efBase + (eOff + k) * ETI.EffStride;
                if ((ET[eo + ETI.EF_Flags] & ETI.EfF_Benefit) == 0) continue;
                benCnt++;
                if (EffectHappens(ref s, eo, hasMap, RT, ET)) benHappens++;
            }
            if (benCnt > 0 && benHappens == 0) return false;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int ComputeSelectableMask(ref RunSt s, int ei, bool hasMap, ArrayView<int> RT, ArrayView<int> ET)
        {
            int o = ET[ETI.O_Events] + ei * ETI.EvStride;
            int chOff = ET[o + ETI.EV_ChOff], chCnt = ET[o + ETI.EV_ChCnt];
            int avail = 0;
            for (int i = 0; i < chCnt; i++)
                if (ChoiceIsAvailable(ref s, chOff + i, hasMap, RT, ET)) avail |= 1 << i;
            if (avail != 0) return avail;
            // 安全弁: 全部選べない時は Requirement を満たす選択肢すべてを開ける
            int fb = 0;
            for (int i = 0; i < chCnt; i++)
                if (RequirementMet(ref s, chOff + i, RT, ET)) fb |= 1 << i;
            return fb;
        }

        // ── EventChoiceScorer の GPU 実装 ──
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool EvalDieRoll2(int d1, int d2, int kind, int target)
        {
            if (kind == 1) return d1 + d2 >= target;
            if (kind == 2) return d1 + d2 <= target;
            if (kind == 3) return d1 == target || d2 == target;
            if (kind == 4) return d1 == d2;
            if (kind == 5) return (d1 & 1) == 0 && (d2 & 1) == 0;
            if (kind == 6) return (d1 & 1) != 0 && (d2 & 1) != 0;
            return d1 >= target;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float DieRollChance(ref RunSt s, int kind, int target, ArrayView<int> ET)
        {
            int o = ET[ETI.O_DieFaces] + s.equippedDiceId * 10;
            int cnt = ET[o];
            if (cnt <= 0) return 0f;
            int ok = 0;
            if (kind <= 0)
            {
                for (int i = 0; i < cnt; i++) if (ET[o + 1 + i] >= target) ok++;
                return (float)ok / cnt;
            }
            for (int i = 0; i < cnt; i++)
            {
                int d1 = ET[o + 1 + i];
                for (int j = 0; j < cnt; j++)
                    if (EvalDieRoll2(d1, ET[o + 1 + j], kind, target)) ok++;
            }
            return (float)ok / (cnt * cnt);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ApplyWorstLeaf(int eo, ref int hp, ref int maxHp, ref int prov, ArrayView<int> ET)
        {
            int ty = ET[eo + ETI.EF_Type], amt = ET[eo + ETI.EF_Amount];
            if (ty == ET_ProvisionDelta || ty == ET_HungerDelta)
            {
                if (amt >= 0) prov += amt;
                else { int p = prov > 0 ? prov : 0; int pay = -amt < p ? -amt : p; prov -= pay; }
            }
            else if (ty == ET_HpDelta)
            {
                hp += amt;
                if (hp < 0) hp = 0; if (hp > maxHp) hp = maxHp;
            }
            else if (ty == ET_HpFullHeal) hp = maxHp;
            else if (ty == ET_HpSetTo)
            {
                hp = amt;
                if (hp < 0) hp = 0; if (hp > maxHp) hp = maxHp;
            }
            else if (ty == ET_HpHalve)
            {
                int n = (hp + 1) / 2;
                hp = n < 1 ? 1 : n;
            }
            else if (ty == ET_MaxHpDelta)
            {
                maxHp += amt;
                if (maxHp < 1) maxHp = 1;
                if (hp > maxHp) hp = maxHp;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float ScoreLeaf(ref RunSt s, int eo, int flIdx, float prog, ArrayView<int> RT, ArrayView<int> ET)
        {
            int ty = ET[eo + ETI.EF_Type], amt = ET[eo + ETI.EF_Amount];
            int paramId = ET[eo + ETI.EF_ParamId], extra = ET[eo + ETI.EF_Extra];

            int fpOff = ET[ETI.O_FloorPrices] + flIdx * 5;
            float hpPrice = Interop.IntAsFloat((uint)ET[fpOff + 0]);
            float provPrice = Interop.IntAsFloat((uint)ET[fpOff + 1]);
            float passPrice = Interop.IntAsFloat((uint)ET[fpOff + 2]);
            float consPrice = Interop.IntAsFloat((uint)ET[fpOff + 3]);
            float hpLossPrice = Interop.IntAsFloat((uint)ET[fpOff + 4]);
            int maxHP = s.pmax > 1 ? s.pmax : 1;
            float hpPct = (float)s.php / maxHP;

            switch (ty)
            {
                case ET_GoldDelta:
                {
                    float w = 1f;
                    if (s.coins < 8) w *= 1.6f;
                    else if (s.coins > 40) w *= 0.7f;
                    return amt * w;
                }
                case ET_HpDelta:
                {
                    if (amt >= 0)
                    {
                        float w = hpPrice;
                        if (hpPct < 0.35f) w *= 2.2f;
                        else if (hpPct > 0.85f) w *= 0.4f;
                        int room = maxHP - s.php; if (room < 0) room = 0;
                        int eff = amt < room ? amt : room;
                        return eff * w;
                    }
                    else
                    {
                        int dmg = -amt;
                        float w = hpLossPrice;
                        if (hpPct < 0.35f) w *= 2.5f;
                        if (s.php - dmg <= 0) w *= 6.0f;
                        else if (s.php - dmg <= maxHP * 0.15f) w *= 3.0f;
                        return -dmg * w;
                    }
                }
                case ET_HpFullHeal:
                {
                    int gain = maxHP - s.php; if (gain < 0) gain = 0;
                    float w = hpPrice;
                    if (hpPct < 0.35f) w *= 2.2f;
                    return gain * w;
                }
                case ET_HpSetTo:
                {
                    int delta = amt - s.php;
                    if (delta >= 0) return delta * hpPrice;
                    int dmg = -delta;
                    float w = hpLossPrice;
                    float thr = maxHP * 0.15f; if (thr < 1f) thr = 1f;
                    if (amt <= 0) w *= 8f;
                    else if (amt <= thr) w *= 6f;
                    return -dmg * w;
                }
                case ET_HpHalve:
                {
                    int rem = (s.php + 1) / 2; if (rem < 1) rem = 1;
                    int dmg = s.php - rem;
                    float w = hpLossPrice;
                    if (hpPct < 0.35f) w *= 2.5f;
                    return -dmg * w;
                }
                case ET_MaxHpDelta: return amt * 3f * hpPrice;
                case ET_ProvisionDelta:
                case ET_HungerDelta:
                {
                    bool low = s.provision <= 3;
                    if (amt >= 0)
                    {
                        int room = s.provisionCap - s.provision; if (room < 0) room = 0;
                        int eff = amt < room ? amt : room;
                        return eff * provPrice * (low ? 2f : 1f);
                    }
                    int need = -amt;
                    int p = s.provision > 0 ? s.provision : 0;
                    int paid = need < p ? need : p;
                    return -paid * provPrice * (s.provision - need <= 3 ? 2f : 1f);
                }
                case ET_MaterialDelta: return amt * PRICE_MATERIAL;
                case ET_ArmorDurabilityLoss: return -3.5f;
                case ET_TimedBuff: return 0.5f * consPrice;
                case ET_TimedDebuff:
                {
                    float dw = paramId >= 0 && paramId < 16 ? Interop.IntAsFloat((uint)ET[ET[ETI.O_TimedDebuffW] + paramId]) : 1f;
                    return -0.5f * consPrice * dw;
                }
                case ET_PermanentDebuff: return -passPrice;
                case ET_GainPassive:
                case ET_GainSpecific:
                {
                    if (paramId >= 0)
                    {
                        if (paramId == ET[ETI.ID_ChevalierRapier]) return V_UNAVAILABLE;
                        if (extra == 2) return 1.7f * passPrice;
                        if (extra == 1) return 1.3f * passPrice;
                        return 1.1f * passPrice;
                    }
                    return passPrice;
                }
                case ET_GainCons:
                {
                    if (paramId >= 0 && extra == 2) return 1.5f * consPrice;
                    return consPrice;
                }
                case ET_ObsCopy: return 7.0f;
                case ET_VescaClock: return RunStOps.Owns(ref s, ET[ETI.ID_VescaClock]) ? 0f : PRICE_MATERIAL;
                case ET_GainFlag: return (paramId >= 0 && RunStOps.HasFlag(ref s, paramId)) ? 30.0f * 0.3f : 30.0f;
                case ET_DiscardFlag: return -22.0f;
                case ET_DiscardPassive: return -passPrice;
                case ET_EnterCombat: return hpPct < 0.45f ? -16.0f : -8.0f;
                case ET_EnterElite: return hpPct < 0.65f ? -22.0f * 1.6f : -22.0f;
                case ET_OfferPassives:
                case ET_OfferAxisPassives:
                {
                    int ex = amt - 1; if (ex < 0) ex = 0;
                    return passPrice * (1f + 0.15f * ex);
                }
                case ET_OfferTerminals:
                {
                    float avg = Interop.IntAsFloat((uint)ET[ET[ETI.O_TermAvgPts] + (paramId != 0 ? 1 : 0)]);
                    int ex = amt - 1; if (ex < 0) ex = 0;
                    return avg * 8f * prog * (1f + 0.15f * ex);
                }
                case ET_TradePassive: return CanTradePassive(ref s, RT) ? 0.4f * passPrice : 0f;
                case ET_ForgeWeapon:
                {
                    int cost = WeaponUpgradeCost(ref s, RT);
                    return cost == int.MaxValue ? 0f : 0.7f * passPrice - cost * PRICE_MATERIAL;
                }
                case ET_NextShopDisc:
                {
                    int cl = amt < 0 ? 0 : amt > 100 ? 100 : amt;
                    return FX.Div(cl, 100f) * (s.coins + 15f);
                }
                case ET_NextRestBonus: return FX.Div(amt, 100f) * maxHP * hpPrice * 0.6f;
                default: return 0f;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float ScoreChoice(ref RunSt s, int chIdx, bool hasMap, ArrayView<int> RT, ArrayView<int> ET)
            => ScoreChoiceEx(ref s, chIdx, hasMap, RT, ET, out _);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float ScoreChoiceEx(ref RunSt s, int chIdx, bool hasMap, ArrayView<int> RT, ArrayView<int> ET, out bool endangersLife)
        {
            endangersLife = false;
            int co = ET[ETI.O_Choices] + chIdx * ETI.ChStride;
            int eOff = ET[co + ETI.CH_EffOff], eCnt = ET[co + ETI.CH_EffCnt];
            if (eCnt == 0)
            {
                int d0 = s.depth < 0 ? 0 : s.depth > 8 ? 8 : s.depth;
                int hit0 = ET[ET[ETI.O_FloorMaxHit] + d0];
                if (s.chal.diff != 0 && hit0 > 0) hit0 = FX.RoundEven(FX.Mul((float)hit0, Chal.OutOfCombatAtkMul(ref s)));
                int h0 = s.php < 0 ? 0 : (s.php > (s.pmax > 1 ? s.pmax : 1) ? (s.pmax > 1 ? s.pmax : 1) : s.php);
                endangersLife = hit0 > 0 && h0 <= hit0 * 2;
                return 0f;
            }
            bool avail = ChoiceIsAvailable(ref s, chIdx, hasMap, RT, ET);

            int flIdx = s.currentFloor < 0 ? 0 : s.currentFloor > 5 ? 5 : s.currentFloor;
            float prog = Interop.IntAsFloat((uint)RT[RT[RTI.O_ProgPriceMul] + flIdx]);
            int efBase = ET[ETI.O_Effects];
            int brBase = ET[ETI.O_Branches];

            float total = 0f;
            int wHp = s.php, wMax = s.pmax > 1 ? s.pmax : 1, wProv = s.provision;

            for (int k = 0; k < eCnt; k++)
            {
                int eo = efBase + (eOff + k) * ETI.EffStride;
                int ty = ET[eo + ETI.EF_Type];
                if (ty == ET_Probability)
                {
                    int bOff = ET[eo + ETI.EF_BrOff], bCnt = ET[eo + ETI.EF_BrCnt];
                    float exp = 0f, wsum = 0f;
                    int worstHp = int.MaxValue, worstMax = wMax, worstProv = wProv;
                    for (int bi = 0; bi < bCnt; bi++)
                    {
                        int bo = brBase + (bOff + bi) * ETI.BrStride;
                        float bw = Interop.IntAsFloat((uint)ET[bo + ETI.BR_WeightBits]);
                        int sOff = ET[bo + ETI.BR_EffOff], sCnt = ET[bo + ETI.BR_EffCnt];
                        wsum += bw;
                        float sub = 0f;
                        int h = wHp, m = wMax, p = wProv;
                        for (int si = 0; si < sCnt; si++)
                        {
                            int seo = efBase + (sOff + si) * ETI.EffStride;
                            sub += ScoreLeaf(ref s, seo, flIdx, prog, RT, ET);
                            ApplyWorstLeaf(seo, ref h, ref m, ref p, ET);
                        }
                        exp += sub * bw;
                        if (h < worstHp) { worstHp = h; worstMax = m; worstProv = p; }
                    }
                    if (wsum > 0f) total += FX.Div(exp, wsum);
                    if (worstHp != int.MaxValue) { wHp = worstHp; wMax = worstMax; wProv = worstProv; }
                }
                else if (ty == ET_DieRoll)
                {
                    int bOff = ET[eo + ETI.EF_BrOff], bCnt = ET[eo + ETI.EF_BrCnt];
                    float pSuc = DieRollChance(ref s, ET[eo + ETI.EF_ParamId], ET[eo + ETI.EF_Amount], ET);
                    float win = 0f, lose = 0f;
                    int worstHp = int.MaxValue, worstMax = wMax, worstProv = wProv;
                    for (int bi = 0; bi < bCnt; bi++)
                    {
                        int bo = brBase + (bOff + bi) * ETI.BrStride;
                        int sOff = ET[bo + ETI.BR_EffOff], sCnt = ET[bo + ETI.BR_EffCnt];
                        float sub = 0f;
                        int h = wHp, m = wMax, p = wProv;
                        for (int si = 0; si < sCnt; si++)
                        {
                            int seo = efBase + (sOff + si) * ETI.EffStride;
                            sub += ScoreLeaf(ref s, seo, flIdx, prog, RT, ET);
                            ApplyWorstLeaf(seo, ref h, ref m, ref p, ET);
                        }
                        if (bi == 0) win = sub; else if (bi == 1) lose = sub;
                        if (!(bi == 0 ? pSuc <= 0f : pSuc >= 1f) && h < worstHp) { worstHp = h; worstMax = m; worstProv = p; }
                    }
                    total += pSuc * win + (1f - pSuc) * lose;
                    if (worstHp != int.MaxValue) { wHp = worstHp; wMax = worstMax; wProv = worstProv; }
                }
                else
                {
                    total += ScoreLeaf(ref s, eo, flIdx, prog, RT, ET);
                    ApplyWorstLeaf(eo, ref wHp, ref wMax, ref wProv, ET);
                }
            }

            if (wHp < 0) wHp = 0; if (wHp > wMax) wHp = wMax;
            int d = s.depth < 0 ? 0 : s.depth > 8 ? 8 : s.depth;
            int hit = ET[ET[ETI.O_FloorMaxHit] + d];
            if (s.chal.diff != 0 && hit > 0) hit = FX.RoundEven(FX.Mul((float)hit, Chal.OutOfCombatAtkMul(ref s)));
            if (hit > 0)
            {
                endangersLife = wHp <= hit * 2;
                if (wHp <= hit) total += V_LETHAL_VETO;
                else if (wHp <= hit * 2) total += -2f * Interop.IntAsFloat((uint)ET[ET[ETI.O_FloorPrices] + flIdx * 5 + 2]);
            }
            return avail ? total : V_UNAVAILABLE;
        }

        /// <summary>EventChoiceScorer.PickBestIndex (CompatPrng でタイブレーク・探索率を完全一致)。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int PickBestChoice(ref RunSt s, int ei, bool hasMap, int prngSeed, float exploreRate, ArrayView<int> RT, ArrayView<int> ET)
        {
            int o = ET[ETI.O_Events] + ei * ETI.EvStride;
            int chOff = ET[o + ETI.EV_ChOff], chCnt = ET[o + ETI.EV_ChCnt];
            if (chCnt <= 0) return 0;

            int best = 0;
            float bestS = ScoreChoice(ref s, chOff, hasMap, RT, ET);
            int second = -1;
            float secondS = float.MinValue;

            for (int i = 1; i < chCnt; i++)
            {
                float sc = ScoreChoice(ref s, chOff + i, hasMap, RT, ET);
                if (sc > bestS) { second = best; secondS = bestS; best = i; bestS = sc; }
                else if (sc > secondS) { second = i; secondS = sc; }
            }

            if (second >= 0 && secondS > V_UNAVAILABLE * 0.5f)
            {
                float margin = bestS - secondS;
                bool closeCall = margin < 4.0f;
                CompatPrng rng = default;
                CompatPrng.Init(ref rng, prngSeed);
                double roll = CompatPrng.NextDouble(ref rng);
                if (closeCall && roll < 0.5) return second;
                if (!closeCall && roll < exploreRate) return second;
            }
            return best;
        }

        // ── EventEffectExecutor の GPU 実装 ──
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int PickRandomPassiveForEvent(ref RunSt s, BitSet512 alsoExclude, int axisFilter, ArrayView<int> RT, ArrayView<ulong> RKTable)
        {
            int nItems = RT[RTI.N_Items];
            int itemBase = RT[RTI.O_Items];
            BitSet512 pool = default;
            for (int id = 1; id <= nItems; id++)
            {
                int o = itemBase + id * RTI.ItemStride;
                if (RT[o + RTI.IF_Cat] != 0) continue;
                if ((RT[o + RTI.IF_Flags] & RTI.FlagAllowed) == 0) continue;
                if (axisFilter > 0 && RT[o + RTI.IF_Axis] != axisFilter) continue;
                BitSet512.Set(ref pool, id);
            }
            if (!BitSet512.Any(ref pool)) return 0;

            BitSet512 dd = default;
            for (int id = 1; id <= nItems; id++)
                if (BitSet512.Get(ref pool, id) && !RunStOps.Owns(ref s, id) && !RunStOps.HasSeen(ref s, id))
                    BitSet512.Set(ref dd, id);
            if (BitSet512.Any(ref dd)) pool = dd;

            if (BitSet512.Any(ref alsoExclude))
            {
                BitSet512 ex = default;
                for (int id = 1; id <= nItems; id++)
                    if (BitSet512.Get(ref pool, id) && !BitSet512.Get(ref alsoExclude, id))
                        BitSet512.Set(ref ex, id);
                if (BitSet512.Any(ref ex)) pool = ex;
            }

            BitSet512 narrow = LootPool.AxisNarrow(ref s, pool, RK.EventAxisCat, RK.EventAxisAx, 0, false, RT, RKTable);
            if (!BitSet512.Any(ref narrow)) return 0;
            int got = LootPool.RarityPick(ref s, narrow, -1, 0f, RT, RKTable);
            return CurseGpu.Maybe(ref s, got, ref pool, CurseGpu.LegChance(ref pool, -1, 0f, RT), ref alsoExclude, CurseGpu.KEvent, RT, RKTable);   // [F-run] 〈呪物の賽〉(EventEffectExecutor.cs:652)
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int PickRandomConsForEvent(ref RunSt s, ArrayView<int> RT, ArrayView<ulong> RKTable)
        {
            int nCons = RT[RTI.N_Cons];
            int cBase = RT[RTI.O_Cons];
            uint pool = 0;
            int cnt = 0, availMask = 0;
            for (int i = 0; i < nCons; i++)
            {
                int o = cBase + i * RTI.ConsStride;
                if ((RT[o + RTI.CF_Flags] & RTI.CFlagAllowed) == 0) continue;
                pool |= 1U << i; cnt++;
                int rar = RT[o + RTI.CF_Rarity];
                if (rar >= 0 && rar < 8) availMask |= 1 << rar;
            }
            if (cnt == 0) return -1;
            float w0 = 0.54f, w1 = 0.35f, w2 = 0.10f, w3 = 0.01f;
            float total = 0f;
            if ((availMask & 1) != 0) total += w0;
            if ((availMask & 2) != 0) total += w1;
            if ((availMask & 4) != 0) total += w2;
            if ((availMask & 8) != 0) total += w3;
            if (total <= 0f)
            {
                int k = RunRng.Range(ref s.rng, RKTable, RK.Rwp2, 0, cnt);
                int c = 0;
                for (int i = 0; i < nCons; i++) if ((pool & (1U << i)) != 0) { if (c == k) return i; c++; }
                return -1;
            }
            float r = RunRng.Value(ref s.rng, RKTable, RK.Rwp1) * total;
            int chosen = 0;
            if ((availMask & 1) != 0) { r -= w0; if (r <= 0f) chosen = 0; else chosen = -1; } else chosen = -1;
            if (chosen < 0 && (availMask & 2) != 0) { r -= w1; if (r <= 0f) chosen = 1; }
            if (chosen < 0 && (availMask & 4) != 0) { r -= w2; if (r <= 0f) chosen = 2; }
            if (chosen < 0 && (availMask & 8) != 0) { r -= w3; if (r <= 0f) chosen = 3; }
            if (chosen < 0) chosen = 0;
            int tCnt = 0;
            for (int i = 0; i < nCons; i++)
                if ((pool & (1U << i)) != 0 && RT[cBase + i * RTI.ConsStride + RTI.CF_Rarity] == chosen) tCnt++;
            if (tCnt == 0)
            {
                int k = RunRng.Range(ref s.rng, RKTable, RK.Rwp3, 0, cnt);
                int c = 0;
                for (int i = 0; i < nCons; i++) if ((pool & (1U << i)) != 0) { if (c == k) return i; c++; }
                return -1;
            }
            {
                int k = RunRng.Range(ref s.rng, RKTable, RK.Rwp4, 0, tCnt);
                int c = 0;
                for (int i = 0; i < nCons; i++)
                    if ((pool & (1U << i)) != 0 && RT[cBase + i * RTI.ConsStride + RTI.CF_Rarity] == chosen)
                    { if (c == k) return i; c++; }
                return -1;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ApplyPassiveBonus(ref RunSt s, int itemId, ArrayView<int> ET)
        {
            if (itemId == ET[ETI.ID_Resolve]) RunFlow.AddCoins(ref s, 1);
            else if (itemId == ET[ETI.ID_Conviction] && s.convictionStage == 0) s.convictionStage = 1;
        }

        public static void GrantObsCopyBonus(ref RunSt s, ArrayView<int> RT, ArrayView<int> ET, ArrayView<ulong> RKTable)
        {
            BitSet512 empty = default;
            int id = PickRandomPassiveForEvent(ref s, empty, 0, RT, RKTable);
            if (id > 0) { RunFlow.AddPassive(ref s, id, RT); ApplyPassiveBonus(ref s, id, ET); }
            s.weaponMaterials += 3;
            RunFlow.AddCoins(ref s, 60);
            s.php = s.pmax;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool ExecuteLeaf(ref RunSt s, int eo, ArrayView<int> RT, ArrayView<int> ET, ArrayView<ulong> RKTable)
        {
            int ty = ET[eo + ETI.EF_Type], amt = ET[eo + ETI.EF_Amount];
            int paramId = ET[eo + ETI.EF_ParamId], argId = ET[eo + ETI.EF_ArgId], extra = ET[eo + ETI.EF_Extra];

            switch (ty)
            {
                case ET_HpDelta:
                    s.php += amt;
                    if (s.php < 0) s.php = 0; if (s.php > s.pmax) s.php = s.pmax;
                    if (amt < 0 && s.php <= 0 && !RunFlow.TryGravestoneSurvive(ref s, RT)) return true;
                    break;
                case ET_HpFullHeal:
                    s.php = s.pmax;
                    break;
                case ET_HpSetTo:
                    s.php = amt;
                    if (s.php < 0) s.php = 0; if (s.php > s.pmax) s.php = s.pmax;
                    if (s.php <= 0 && !RunFlow.TryGravestoneSurvive(ref s, RT)) return true;
                    break;
                case ET_HpHalve:
                {
                    int n = (s.php + 1) / 2;
                    s.php = n < 1 ? 1 : n;
                    break;
                }
                case ET_MaxHpDelta:
                    s.pmax += amt;
                    if (s.pmax < 1) s.pmax = 1;
                    if (s.php > s.pmax) s.php = s.pmax;
                    break;
                case ET_GoldDelta:
                    s.coins += amt;
                    if (s.coins < 0) s.coins = 0;
                    if (amt > 0) s.ev.otherGains++;
                    break;
                case ET_HungerDelta:
                    if (amt > 0) { RunFlow.SupplyProvision(ref s, amt); s.ev.otherGains++; }
                    else if (amt < 0) RunFlow.ReduceProvision(ref s, -amt, RT);
                    break;
                case ET_ProvisionDelta:
                    if (amt > 0) { RunFlow.SupplyProvision(ref s, amt); s.ev.otherGains++; }
                    else if (amt < 0)
                    {
                        int pay = -amt < s.provision ? -amt : s.provision;
                        if (pay > 0) RunFlow.ReduceProvision(ref s, pay, RT);
                    }
                    break;
                case ET_TurnsPass:
                    if (amt > 0) s.ev.pendingTurns += amt;
                    break;
                case ET_MaterialDelta:
                    s.weaponMaterials += amt;
                    if (s.weaponMaterials < 0) s.weaponMaterials = 0;
                    if (amt > 0) s.ev.otherGains++;
                    break;
                case ET_TimedBuff:
                    if (paramId >= 0) TbOrder.AddBuff(ref s, paramId, extra);   // [F-run] 列挙の枠も (gazeFirst)
                    break;
                case ET_TimedDebuff:
                    if (paramId >= 0) RunStOps.SetTimedDebuff(ref s, paramId, RunStOps.GetTimedDebuff(ref s, paramId) + extra);
                    break;
                case ET_GainPassive:
                {
                    BitSet512 empty = default;
                    int id = paramId > 0 ? paramId : PickRandomPassiveForEvent(ref s, empty, 0, RT, RKTable);
                    if (id > 0)
                    {
                        RunFlow.AddPassive(ref s, id, RT);
                        if (id != ET[ETI.ID_Resolve] && id != ET[ETI.ID_Conviction] && id != ET[ETI.ID_Truth]) s.ev.relicsGained++;
                        ApplyPassiveBonus(ref s, id, ET);
                    }
                    break;
                }
                case ET_GainCons:
                {
                    int cid = paramId >= 0 ? paramId : PickRandomConsForEvent(ref s, RT, RKTable);
                    if (cid >= 0) { Chal.TryAddCons(ref s, cid, 1); s.ev.otherGains++; }
                    break;
                }
                case ET_GainSpecific:
                {
                    if (paramId >= 0)
                    {
                        if (argId == 2) { Chal.TryAddCons(ref s, paramId, 1); s.ev.otherGains++; }
                        else if (paramId > 0)
                        {
                            RunFlow.GainItem(ref s, paramId, RT);
                            if (argId == 0)
                            {
                                if (paramId != ET[ETI.ID_Resolve] && paramId != ET[ETI.ID_Conviction] && paramId != ET[ETI.ID_Truth]) s.ev.relicsGained++;
                            }
                            else s.ev.otherGains++;
                            ApplyPassiveBonus(ref s, paramId, ET);
                        }
                    }
                    break;
                }
                case ET_GainFlag:
                    if (paramId >= 0) { RunStOps.SetFlag(ref s, paramId, true); s.ev.otherGains++; }
                    break;
                case ET_DiscardFlag:
                    if (paramId >= 0) RunStOps.SetFlag(ref s, paramId, false);
                    break;
                case ET_DiscardPassive:
                    if (paramId > 0)
                    {
                        for (int k = 0; k < s.nfx; k++)
                            if (RunStOps.GetFx(ref s, k) == paramId) { RunFlow.RemovePassiveAt(ref s, k); break; }
                    }
                    break;
                case ET_EnterCombat: s.ev.triggerCombat = 1; break;
                case ET_EnterElite: s.ev.triggerElite = 1; break;
                case ET_RandomEvent: s.ev.triggerRandomEv = 1; break;
                case ET_VescaClock:
                    if (!RunStOps.Owns(ref s, ET[ETI.ID_VescaClock]))
                    { RunFlow.AddPassive(ref s, ET[ETI.ID_VescaClock], RT); s.ev.relicsGained++; }
                    break;
                case ET_GainTruth:
                    if (RunStOps.Owns(ref s, ET[ETI.ID_Resolve]))
                    {
                        for (int k = 0; k < s.nfx; k++)
                            if (RunStOps.GetFx(ref s, k) == ET[ETI.ID_Resolve]) { RunFlow.RemovePassiveAt(ref s, k); break; }
                        RunFlow.AddPassive(ref s, ET[ETI.ID_Truth], RT);
                        s.layer7Unlocked = 1;
                    }
                    break;
                case ET_OfferPassives:
                {
                    int n = amt > 1 ? amt : 1;
                    BitSet512 excl = default;
                    int firstId = 0;
                    for (int k = 0; k < n; k++)
                    {
                        int id = PickRandomPassiveForEvent(ref s, excl, 0, RT, RKTable);
                        if (id > 0 && !BitSet512.Get(ref excl, id))
                        {
                            BitSet512.Set(ref excl, id);
                            if (firstId == 0) firstId = id;
                        }
                    }
                    if (firstId > 0) { s.ev.relicsGained++; RunFlow.AddPassive(ref s, firstId, RT); }
                    break;
                }
                case ET_OfferAxisPassives:
                {
                    int bestAx = 1, bestN = -1;
                    for (int a = 1; a <= 8; a++)
                    {
                        int cnt = LootPool.CountAxisOwned(ref s, a, RT);
                        if (cnt > bestN) { bestN = cnt; bestAx = a; }
                    }
                    int n = amt > 1 ? amt : 1;
                    BitSet512 excl = default;
                    int firstId = 0;
                    for (int k = 0; k < n; k++)
                    {
                        int id = PickRandomPassiveForEvent(ref s, excl, bestAx, RT, RKTable);
                        if (id > 0 && !BitSet512.Get(ref excl, id))
                        {
                            BitSet512.Set(ref excl, id);
                            if (firstId == 0) firstId = id;
                        }
                    }
                    if (firstId > 0) { s.ev.relicsGained++; RunFlow.AddPassive(ref s, firstId, RT); }
                    break;
                }
                case ET_TradePassive:
                {
                    int idx = LowestTierPassiveIdx(ref s, RT);
                    if (idx >= 0)
                    {
                        int givenId = RunStOps.GetFx(ref s, idx);
                        int gRar = RT[RT[RTI.O_Items] + givenId * RTI.ItemStride + RTI.IF_Rarity];
                        int gotId = PickHigherTierPassive(ref s, gRar, RT, RKTable);
                        if (gotId > 0) { RunFlow.RemovePassiveAt(ref s, idx); RunFlow.GainItem(ref s, gotId, RT); }
                    }
                    break;
                }
                case ET_ForgeWeapon:
                {
                    int cost = WeaponUpgradeCost(ref s, RT);
                    if (cost != int.MaxValue && s.weaponMaterials >= cost)
                    {
                        s.weaponMaterials -= cost;
                        if (s.weaponPlus == 0) s.weaponPlus = 1;
                        else
                        {
                            int nextW = RT[RT[RTI.O_Items] + s.equippedWeaponId * RTI.ItemStride + RTI.IF_NextWpn];
                            if (nextW > 0) { s.equippedWeaponId = nextW; s.weaponPlus = 0; RunFlow.KeepOnlyEquippedWeapon(ref s, RT); }
                        }
                    }
                    break;
                }
                case ET_NextShopDisc:
                {
                    int cl = amt < 0 ? 0 : amt > 100 ? 100 : amt;
                    float f = 1f - cl / 100f;
                    s.nextShopPriceMul = FX.Mul(s.nextShopPriceMul, f);
                    break;
                }
                case ET_NextRestBonus:
                    if (amt > 0) s.nextRestHealBonusPct += amt;
                    break;
                case ET_OfferDieSwap:
                {
                    int nDice = RT[RTI.N_Dice];
                    int dBase = RT[RTI.O_Dice];
                    uint pool = 0;
                    int pCnt = 0;
                    for (int di = 0; di < nDice; di++)
                    {
                        int fl = RT[dBase + di * RTI.DieStride + RTI.DF_Flags];
                        if ((fl & RTI.DFlagAllowed) == 0 || (fl & RTI.DFlagStart) != 0 || di == s.equippedDiceId) continue;
                        pool |= 1U << di; pCnt++;
                    }
                    for (int k = 0; k < 2 && pCnt > 0; k++)
                    {
                        int at = RunRng.Range(ref s.rng, RKTable, RK.EventDieSwap, 0, pCnt);
                        int c = 0;
                        for (int di = 0; di < nDice; di++)
                            if ((pool & (1U << di)) != 0)
                            {
                                if (c == at) { pool &= ~(1U << di); pCnt--; break; }
                                c++;
                            }
                    }
                    break;
                }
                case ET_OfferTerminals:
                {
                    int n = amt > 1 ? amt : 1;
                    BitSet128 empty = default;
                    int cnt = LootPool.RollTerminals(ref s, n, paramId != 0 ? 2 : 1, empty, 1f, RK.EventTerminal, 0, RT, RKTable,
                        out int r0, out _, out _, out _);
                    if (cnt > 0 && r0 >= 0) { s.ev.otherGains++; RunStOps.PushDeck(ref s, r0); }
                    break;
                }
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int PickHigherTierPassive(ref RunSt s, int givenRar, ArrayView<int> RT, ArrayView<ulong> RKTable)
        {
            int nItems = RT[RTI.N_Items];
            int itemBase = RT[RTI.O_Items];
            bool atCap = givenRar >= 3;
            BitSet512 basePool = default;
            for (int id = 1; id <= nItems; id++)
            {
                int o = itemBase + id * RTI.ItemStride;
                if (RT[o + RTI.IF_Cat] != 0) continue;
                if ((RT[o + RTI.IF_Flags] & RTI.FlagAllowed) == 0) continue;
                int r = RT[o + RTI.IF_Rarity];
                if (atCap ? (r != 3) : (r <= givenRar || r > 3)) continue;
                if (RunStOps.Owns(ref s, id) || RunStOps.HasSeen(ref s, id)) continue;
                BitSet512.Set(ref basePool, id);
            }
            if (!BitSet512.Any(ref basePool))
            {
                for (int id = 1; id <= nItems; id++)
                {
                    int o = itemBase + id * RTI.ItemStride;
                    if (RT[o + RTI.IF_Cat] != 0) continue;
                    if ((RT[o + RTI.IF_Flags] & RTI.FlagAllowed) == 0) continue;
                    int r = RT[o + RTI.IF_Rarity];
                    if (atCap ? (r != 3) : (r <= givenRar || r > 3)) continue;
                    BitSet512.Set(ref basePool, id);
                }
            }
            if (!BitSet512.Any(ref basePool)) return 0;
            BitSet512 pool = LootPool.AxisNarrow(ref s, basePool, RK.ExchangeAxisCat, RK.ExchangeAxisAx, 0, false, RT, RKTable);
            if (!BitSet512.Any(ref pool)) return 0;
            int got = LootPool.RarityPick(ref s, pool, -1, 0f, RT, RKTable);
            BitSet512 none = default;
            return CurseGpu.Maybe(ref s, got, ref basePool, CurseGpu.LegChance(ref basePool, -1, 0f, RT), ref none, CurseGpu.KExchange, RT, RKTable);   // [F-run] 〈呪物の賽〉(GameManager.Tiles.cs:262)
        }

        /// <summary>選択肢を実行 (EventEncounter.ResolveChoice の GPU 実装)。</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool ResolveChoice(ref RunSt s, int ei, int choiceIdx, bool hasMap, ArrayView<int> RT, ArrayView<int> ET, ArrayView<ulong> RKTable)
        {
            int o = ET[ETI.O_Events] + ei * ETI.EvStride;
            int chOff = ET[o + ETI.EV_ChOff], chCnt = ET[o + ETI.EV_ChCnt];
            if (choiceIdx < 0 || choiceIdx >= chCnt) return false;
            int mask = ComputeSelectableMask(ref s, ei, hasMap, RT, ET);
            if ((mask & (1 << choiceIdx)) == 0) return false;

            s.ev.currentEvId = ei;
            s.ev.pickedChoice = choiceIdx;
            s.ev.pickedBranch = -1;
            s.ev.triggerCombat = 0;
            s.ev.triggerElite = 0;
            s.ev.triggerRandomEv = 0;
            s.ev.pendingTurns = 0;
            s.ev.relicsGained = 0;
            s.ev.otherGains = 0;
            s.ev.choiceCount = chCnt;
            s.ev.availMask = mask;

            int co = ET[ETI.O_Choices] + (chOff + choiceIdx) * ETI.ChStride;
            int eOff = ET[co + ETI.CH_EffOff], eCnt = ET[co + ETI.CH_EffCnt];
            int efBase = ET[ETI.O_Effects];
            int brBase = ET[ETI.O_Branches];

            bool playerDied = false;
            for (int k = 0; k < eCnt && !playerDied; k++)
            {
                int eo = efBase + (eOff + k) * ETI.EffStride;
                if ((ET[eo + ETI.EF_Flags] & ETI.EfF_PostCombat) != 0) continue;
                int ty = ET[eo + ETI.EF_Type];
                if (ty == ET_Probability)
                {
                    int bOff = ET[eo + ETI.EF_BrOff], bCnt = ET[eo + ETI.EF_BrCnt];
                    float total = 0f;
                    for (int bi = 0; bi < bCnt; bi++) total += Interop.IntAsFloat((uint)ET[brBase + (bOff + bi) * ETI.BrStride + ETI.BR_WeightBits]);
                    if (total <= 0f) continue;
                    float r = RunRng.Value(ref s.rng, RKTable, RK.EventExec1) * total;
                    int picked = bCnt - 1;
                    for (int bi = 0; bi < bCnt; bi++)
                    {
                        r -= Interop.IntAsFloat((uint)ET[brBase + (bOff + bi) * ETI.BrStride + ETI.BR_WeightBits]);
                        if (r <= 0f) { picked = bi; break; }
                    }
                    if (s.ev.pickedBranch < 0) s.ev.pickedBranch = picked;
                    int bo = brBase + (bOff + picked) * ETI.BrStride;
                    int sOff = ET[bo + ETI.BR_EffOff], sCnt = ET[bo + ETI.BR_EffCnt];
                    for (int si = 0; si < sCnt; si++)
                        if (ExecuteLeaf(ref s, efBase + (sOff + si) * ETI.EffStride, RT, ET, RKTable)) { playerDied = true; break; }
                }
                else if (ty == ET_DieRoll)
                {
                    int bOff = ET[eo + ETI.EF_BrOff], bCnt = ET[eo + ETI.EF_BrCnt];
                    int dOff = ET[ETI.O_DieFaces] + s.equippedDiceId * 10;
                    int fCnt = ET[dOff];
                    int kind = ET[eo + ETI.EF_ParamId], target = ET[eo + ETI.EF_Amount];
                    int picked;
                    if (kind <= 0)
                    {
                        int face = ET[dOff + 1 + RunRng.Range(ref s.rng, RKTable, RK.EventDieRoll, 0, fCnt)];
                        picked = face >= target ? 0 : 1;
                    }
                    else
                    {
                        int d1 = ET[dOff + 1 + RunRng.Range(ref s.rng, RKTable, RK.EventDieRoll, 0, fCnt)];
                        int d2 = ET[dOff + 1 + RunRng.Range(ref s.rng, RKTable, RK.EventDieRoll, 0, fCnt)];
                        picked = EvalDieRoll2(d1, d2, kind, target) ? 0 : 1;
                    }
                    if (s.ev.pickedBranch < 0) s.ev.pickedBranch = picked;
                    if (picked < bCnt)
                    {
                        int bo = brBase + (bOff + picked) * ETI.BrStride;
                        int sOff = ET[bo + ETI.BR_EffOff], sCnt = ET[bo + ETI.BR_EffCnt];
                        for (int si = 0; si < sCnt; si++)
                            if (ExecuteLeaf(ref s, efBase + (sOff + si) * ETI.EffStride, RT, ET, RKTable)) { playerDied = true; break; }
                    }
                }
                else
                {
                    if (ExecuteLeaf(ref s, eo, RT, ET, RKTable)) playerDied = true;
                }
            }

            if ((ET[o + ETI.EV_Flags] & ETI.EvF_Once) != 0)
                RunStOps.SetSeenEv(ref s, ei);
            return true;
        }
    }
}
