// 段取り 5 (流れ C): 店 (ShopManager / ShopInventory / GameManager.Shop / GameManager.Terminals) の GPU 実装。
// 戦闘外のお金の軸 6 品 (通行手形・紹介状・合札・見本箱・算盤・領収書・溶金の領主剣) を完全反映。
// ILGPU 1.5.3 互換 (fixed 配列・stackalloc・NoInlining 禁止)。
using System.Runtime.CompilerServices;
using ILGPU;

namespace GpuSim
{
    public partial struct ShopSt
    {
        // 12 枠 × 64 bit: [0..3]=kind, [4..13]=itemId+1 (0=null), [14..29]=price, [30..45]=origPrice, [46..53]=discPct, [54]=sold
        public ulong s0, s1, s2, s3, s4, s5, s6, s7, s8, s9, s10, s11;
        // 端子棚 3 枠 × 32 bit: [0..7]=tid, [8..23]=price, [24]=sold
        public int ts0, ts1, ts2;
        public int slotCount, termCount;
        public float priceMul;
        public float nonHealConsPriceMul;
        public int rerollCount, purchaseCount, matCount;
        public int freeRerollUsed, provLeft, spentAtOpen, isOpen;
    }

    public static class ShopGpu
    {
        public const int KindEmpty = 0, KindPassive = 1, KindCons = 2, KindWeapon = 3, KindDice = 4, KindMaterial = 5;

        public const float ProgressPriceK = 3f;
        public const float NonHealConsProgressPriceCap = 2.0f;
        public const float RaritySlope = 0.25f;
        public const float ItemPriceScale = 2f;
        public const float PassPriceMul = 0.75f;
        public const int PassUpgradeSlots = 2;
        public const float SampleBoxPriceMul = 0.5f;
        public const float SaberWaltzShopBias = 0.15f;
        public const float RobberySurcharge = 2.0f;
        public const int TallyDiscount = 10;
        public const int OldLetterShopChancePct = 50;
        public const int ProvisionPackStock = 60;
        public const int ShopLurePrice = 8;
        public const int AxisRerollSurcharge = 6;
        public const int AxisRerollGuaranteed = 3;
        public const int LetterAxisDiscount = 3;
        public const int MaterialBasePrice = 15;
        public const int TermPriceCommon = 16, TermPriceDisp = 12, TermPriceRare = 36;
        public const float TermRareWeight = 0.25f;
        public const int TermRemoveBasePrice = 15, TermRemoveStep = 10;

        public static int CeilI(float x)
        {
            int i = (int)x;
            return (float)i < x ? i + 1 : i;
        }

        // ── スロット読み書き ──
        public static ulong PackSlot(int kind, int idPlus1, int price, int origPrice, int discPct, int sold)
            => ((ulong)(uint)(kind & 0xF))
             | (((ulong)(uint)(idPlus1 & 0x3FF)) << 4)
             | (((ulong)(uint)(price & 0xFFFF)) << 14)
             | (((ulong)(uint)(origPrice & 0xFFFF)) << 30)
             | (((ulong)(uint)(discPct & 0xFF)) << 46)
             | (((ulong)(uint)(sold & 1)) << 54);

        public static ulong GetSlotRaw(ref ShopSt sh, int i) => i switch
        {
            0 => sh.s0, 1 => sh.s1, 2 => sh.s2, 3 => sh.s3,
            4 => sh.s4, 5 => sh.s5, 6 => sh.s6, 7 => sh.s7,
            8 => sh.s8, 9 => sh.s9, 10 => sh.s10, _ => sh.s11
        };

        public static void SetSlotRaw(ref ShopSt sh, int i, ulong v)
        {
            switch (i)
            {
                case 0: sh.s0 = v; break; case 1: sh.s1 = v; break; case 2: sh.s2 = v; break; case 3: sh.s3 = v; break;
                case 4: sh.s4 = v; break; case 5: sh.s5 = v; break; case 6: sh.s6 = v; break; case 7: sh.s7 = v; break;
                case 8: sh.s8 = v; break; case 9: sh.s9 = v; break; case 10: sh.s10 = v; break; default: sh.s11 = v; break;
            }
        }

        public static int SlotKind(ulong v)      => (int)(v & 0xFUL);
        public static int SlotId(ulong v)        => (int)((v >> 4) & 0x3FFUL) - 1;   // -1 = null
        public static int SlotPrice(ulong v)     => (int)((v >> 14) & 0xFFFFUL);
        public static int SlotOrigPrice(ulong v) => (int)((v >> 30) & 0xFFFFUL);
        public static int SlotDiscPct(ulong v)   => (int)((v >> 46) & 0xFFUL);
        public static bool SlotSold(ulong v)     => ((v >> 54) & 1UL) != 0UL;

        public static int PackTermSlot(int tid, int price, int sold)
            => (tid & 0xFF) | ((price & 0xFFFF) << 8) | ((sold & 1) << 24);
        public static int GetTermRaw(ref ShopSt sh, int i) => i == 0 ? sh.ts0 : i == 1 ? sh.ts1 : sh.ts2;
        public static void SetTermRaw(ref ShopSt sh, int i, int v)
        {
            if (i == 0) sh.ts0 = v; else if (i == 1) sh.ts1 = v; else sh.ts2 = v;
        }
        public static int TermTid(int v)   => v & 0xFF;
        public static int TermPrice(int v) => (v >> 8) & 0xFFFF;
        public static bool TermSold(int v) => ((v >> 24) & 1) != 0;

        // ── 価格計算 ──
        public static float RarityPriceMul(int rar) => FX.Add(1f, FX.Mul(RaritySlope, (float)rar));

        public static float ProgressPriceMul(int currentFloor)
        {
            float p = FX.Div((float)currentFloor, 5f);   // FloorPlan.LastOrdinal = 5
            if (p < 0f) p = 0f; if (p > 1f) p = 1f;
            return FX.Add(1f, FX.Mul(FX.Mul(ProgressPriceK, p), p));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int PassPrice(ref RunSt s, int price, ArrayView<int> RT)
        {
            if (price <= 0) return price;
            if (RunStOps.Owns(ref s, RT[RTI.ID_MacroPass]))
            {
                int p = CeilI(price * PassPriceMul);
                price = p < 1 ? 1 : p;
            }
            if (s.equippedDiceId == RT[RTI.ID_Appraiser])
            {
                int p = CeilI(price * CombatSystem.DiePassives.AppraiserShopMul);
                price = p < 1 ? 1 : p;
            }
            return price;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int ExpectedDiePrice(ref RunSt s, int dieId, ArrayView<int> RT)
        {
            if (dieId < 0 || dieId >= RT[RTI.N_Dice]) return 0;
            int o = RT[RTI.O_Dice] + dieId * RTI.DieStride;
            int bmin = RT[o + RTI.DF_BuyMin], bmax = RT[o + RTI.DF_BuyMax];
            float bp = bmin >= 0 ? FX.Div((float)(bmin + bmax), 2f) : 10f;
            int rar = RT[o + RTI.DF_Rarity];
            int flIdx = s.currentFloor < 0 ? 0 : s.currentFloor > 5 ? 5 : s.currentFloor;
            float prog = Interop.IntAsFloat((uint)RT[RT[RTI.O_ProgPriceMul] + flIdx]);
            return CeilI(FX.Mul(FX.Mul(FX.Mul(bp, ItemPriceScale), RarityPriceMul(rar)), prog));
        }

        public static int DiceTradeIn(ref RunSt s, int slotKind, int slotId, ArrayView<int> RT)
        {
            if (slotKind != KindDice) return 0;
            int cur = s.equippedDiceId;
            if (cur < 0 || cur == slotId) return 0;
            return ExpectedDiePrice(ref s, cur, RT) / 2;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int EffectiveSlotPrice(ref RunSt s, int slotIndex, ArrayView<int> RT)
        {
            if (s.shop.isOpen == 0 || slotIndex < 0 || slotIndex >= s.shop.slotCount) return 0;
            ulong sl = GetSlotRaw(ref s.shop, slotIndex);
            int kind = SlotKind(sl);
            if (kind == KindMaterial) return CurrentMaterialPrice(ref s, RT);
            int pay = SlotPrice(sl);
            if (s.shop.purchaseCount >= 1 && RunStOps.Owns(ref s, RT[RTI.ID_TrialTossToken]))
            {
                int floorP = pay < 1 ? pay : 1;
                int discP = pay - TallyDiscount;
                pay = discP > floorP ? discP : floorP;
            }
            int tradeIn = DiceTradeIn(ref s, kind, SlotId(sl), RT);
            if (tradeIn > 0) { pay -= tradeIn; if (pay < 0) pay = 0; }
            return pay;
        }

        public static int CurrentMaterialPrice(ref RunSt s, ArrayView<int> RT)
            => CeilI(MaterialBasePrice * (1 << s.shop.matCount) * s.shop.priceMul * (1f - RT[RTI.MB_MaterialCutPct] / 100f));

        public static int CurrentRerollPrice(ref ShopSt sh)
        {
            int n = sh.rerollCount + 1;
            return n <= 1 ? 5 : 10 * (n - 1);
        }

        public static int AxisRerollSurchargeFor(ref RunSt s, ArrayView<int> RT)
        {
            int v = AxisRerollSurcharge
                  - (RunStOps.Owns(ref s, RT[RTI.ID_MacroLetter]) ? LetterAxisDiscount : 0)
                  - RT[RTI.MB_AxisRerollDiscount]
                  - (s.chal.diff != 0 ? Chal.AxisRerollDiscount(s.chal.bufT) : 0);
            return v < 0 ? 0 : v;
        }

        public static int TerminalRemovePrice(ref RunSt s, ArrayView<int> RT)
            => (s.terminalShopRemovals == 0 && RT[RTI.MB_FirstShopRemFree] != 0) ? 0
             : TermRemoveBasePrice + TermRemoveStep * s.terminalShopRemovals;

        // ── 入店 (ShopManager.Generate + GameManager.RollTerminalShop) ──
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void OpenShop(ref RunSt s, ArrayView<int> RT, ArrayView<ulong> RKTable)
        {
            s.shop = default;
            s.shop.provLeft = ProvisionPackStock;
            s.shop.isOpen = 1;

            int d = s.depth;
            if (d < 0) d = 0; if (d > 8) d = 8;
            int flIdx = s.currentFloor < 0 ? 0 : s.currentFloor > 5 ? 5 : s.currentFloor;
            float baseMul = Interop.IntAsFloat((uint)RT[RT[RTI.O_FloorMod] + d * RTI.FloorModStride + RTI.FM_ShopPriceBits]);
            float preProgMul = s.chal.diff != 0 ? FX.Mul(baseMul, Chal.PriceMul(s.chal.debT)) : baseMul;   // ShopManager.cs:298 (ProgressPriceMultiplier より前)
            float progMul = Interop.IntAsFloat((uint)RT[RT[RTI.O_ProgPriceMul] + flIdx]);
            float nhProgMul = progMul < NonHealConsProgressPriceCap ? progMul : NonHealConsProgressPriceCap;
            float mul = FX.Mul(preProgMul, progMul);
            float nhMul = FX.Mul(preProgMul, nhProgMul);
            if (s.shopRobberyDone != 0 && RobberySurcharge != 1f) { mul = FX.Mul(mul, RobberySurcharge); nhMul = FX.Mul(nhMul, RobberySurcharge); }
            if (s.nextShopHalfPrice != 0) { mul = FX.Mul(mul, 0.5f); nhMul = FX.Mul(nhMul, 0.5f); s.nextShopHalfPrice = 0; }
            if (s.nextShopPriceMul != 1f) { mul = FX.Mul(mul, s.nextShopPriceMul); nhMul = FX.Mul(nhMul, s.nextShopPriceMul); s.nextShopPriceMul = 1f; }
            s.shop.priceMul = mul;
            s.shop.nonHealConsPriceMul = nhMul;
            s.shop.spentAtOpen = s.coinsSpent;

            int passUpLeft = RunStOps.Owns(ref s, RT[RTI.ID_MacroPass]) ? PassUpgradeSlots : 0;
            int apprMin = s.nextLootMinRarity;
            if (apprMin >= 0) s.nextLootMinRarity = -1;

            BitSet512 shelfItems = default;
            uint shelfDice = 0;
            int focusAxis = 0;
            int focusForceLeft = 0;
            int cnt = 0;

            // パッシブ ×6
            for (int i = 0; i < 6; i++)
            {
                ulong sl = BuildItemSlot(ref s, KindPassive, mul, apprMin, ref passUpLeft, focusAxis, ref focusForceLeft,
                    ref shelfItems, ref shelfDice, RT, RKTable);
                SetSlotRaw(ref s.shop, cnt++, sl);
            }
            passUpLeft = 0;

            // 消費 ×3 (v4c: 回復 / 護符(or 古い手紙) / 油)
            {
                int cid0 = RollFixedConsId(ref s, RT, RKTable);
                SetSlotRaw(ref s.shop, cnt++, BuildConsSlot(ref s, cid0, mul, nhMul, RT, RKTable));

                int cid1 = RollShieldConsId(ref s, RT, RKTable);
                SetSlotRaw(ref s.shop, cnt++, BuildConsSlot(ref s, cid1, mul, nhMul, RT, RKTable));

                int cid2 = RollPowerConsId(ref s, RT, RKTable);
                SetSlotRaw(ref s.shop, cnt++, BuildConsSlot(ref s, cid2, mul, nhMul, RT, RKTable));
            }

            // v4c: 武器枠は撤去、賽は 1 枠 (パッシブ5 + 消費3 + 賽1 + 素材1 = 10 枠)
            int diceSilverLeft = d >= 5 ? 1 : 0;
            for (int i = 0; i < 1; i++)
            {
                int minD = apprMin;
                if (diceSilverLeft > 0) { diceSilverLeft--; if (minD < 1) minD = 1; }
                ulong sl = BuildItemSlot(ref s, KindDice, mul, minD, ref passUpLeft, 0, ref focusForceLeft,
                    ref shelfItems, ref shelfDice, RT, RKTable);
                if (SlotId(sl) >= 0) SetSlotRaw(ref s.shop, cnt++, sl);
            }

            // 武器強化素材 ×1
            SetSlotRaw(ref s.shop, cnt++, PackSlot(KindMaterial, 0, CurrentMaterialPrice(ref s, RT), 0, 0, 0));
            s.shop.slotCount = cnt;

            // 特売品 (MetaBuff)
            ApplySaleDiscounts(ref s, 0, RT, RKTable);

            // 端子の棚 (GameManager.RollTerminalShop)
            RollTerminalShop(ref s, RT, RKTable);
            s.phase = RunPhase.ShopVisit;
        }

        private static void ApplySaleDiscounts(ref RunSt s, int saltBase, ArrayView<int> RT, ArrayView<ulong> RKTable)
        {
            int n = RT[RTI.MB_SaleSlots];
            if (n <= 0) return;
            // 候補スロット (最大 12) を 2×ulong に詰める (1 byte/elem)
            ulong c0 = 0, c1 = 0;
            int candCnt = 0;
            for (int i = 0; i < s.shop.slotCount; i++)
            {
                ulong sl = GetSlotRaw(ref s.shop, i);
                if (SlotSold(sl)) continue;
                if (SlotId(sl) < 0) continue;
                if (SlotKind(sl) == KindMaterial) continue;
                if (SlotDiscPct(sl) > 0) continue;
                SetByte12(ref c0, ref c1, candCnt++, i);
            }
            int pick = n < candCnt ? n : candCnt;
            int nTiers = RT[RTI.N_SaleTiers];
            int tierBase = RT[RTI.O_SaleTiers];
            int totalW = 0;
            for (int t = 0; t < nTiers; t++) totalW += RT[tierBase + t * 2 + 1];

            for (int i = 0; i < pick; i++)
            {
                int j = RunRng.RangeIdx(s.rng.salt, RKTable, RK.ShopShuffle, saltBase + i, i, candCnt);
                int ci = GetByte12(c0, c1, i);
                int cj = GetByte12(c0, c1, j);
                SetByte12(ref c0, ref c1, i, cj);
                SetByte12(ref c0, ref c1, j, ci);

                int slotIdx = cj;
                int disc = RT[tierBase + (nTiers - 1) * 2];
                if (totalW > 0)
                {
                    int r = RunRng.RangeIdx(s.rng.salt, RKTable, RK.ShopDiscount, saltBase + i, 0, totalW);
                    for (int t = 0; t < nTiers; t++)
                    {
                        r -= RT[tierBase + t * 2 + 1];
                        if (r < 0) { disc = RT[tierBase + t * 2]; break; }
                    }
                }
                ulong sl = GetSlotRaw(ref s.shop, slotIdx);
                int orig = SlotPrice(sl);
                int np = CeilI(orig * (1f - disc / 100f));
                if (np < 1) np = 1;
                SetSlotRaw(ref s.shop, slotIdx, PackSlot(SlotKind(sl), SlotId(sl) + 1, np, orig, disc, 0));
            }
        }

        private static int GetByte12(ulong c0, ulong c1, int i)
            => (int)(((i < 8 ? c0 : c1) >> ((i & 7) << 3)) & 0xFFUL);

        private static void SetByte12(ref ulong c0, ref ulong c1, int i, int v)
        {
            int sh = (i & 7) << 3;
            ulong mask = ~(0xFFUL << sh);
            ulong bits = ((ulong)(uint)v & 0xFFUL) << sh;
            if (i < 8) c0 = (c0 & mask) | bits; else c1 = (c1 & mask) | bits;
        }

        private static int RollFixedConsId(ref RunSt s, ArrayView<int> RT, ArrayView<ulong> RKTable)
        {
            int tier = RunRng.Range(ref s.rng, RKTable, RK.ShopConsTier, 1, 5);
            return RT[RT[RTI.O_ConsByFamTier] + 0 * 4 + (tier - 1)];
        }

        private static int RollShieldConsId(ref RunSt s, ArrayView<int> RT, ArrayView<ulong> RKTable)
        {
            int tier = RunRng.Range(ref s.rng, RKTable, RK.ShopConsTier, 1, 5);
            int cid = RT[RT[RTI.O_ConsByFamTier] + 1 * 4 + (tier - 1)];
            if (tier == 4 && RunRng.Range(ref s.rng, RKTable, RK.ShopOldLetter, 0, 100) < OldLetterShopChancePct)
                cid = RT[RTI.ID_OldLetterCons];
            return cid;
        }

        private static int RollPowerConsId(ref RunSt s, ArrayView<int> RT, ArrayView<ulong> RKTable)
        {
            int tier = RunRng.Range(ref s.rng, RKTable, RK.ShopConsTier, 1, 5);
            return RT[RT[RTI.O_ConsByFamTier] + 2 * 4 + (tier - 1)];
        }

        private static ulong BuildConsSlot(ref RunSt s, int cid, float mul, float nhMul, ArrayView<int> RT, ArrayView<ulong> RKTable)
        {
            if (cid < 0) return PackSlot(KindCons, 0, 0, 0, 0, 0);
            int o = RT[RTI.O_Cons] + cid * RTI.ConsStride;
            int bmin = RT[o + RTI.CF_BuyMin], bmax = RT[o + RTI.CF_BuyMax];
            int basePrice = bmin >= 0 ? RunRng.Range(ref s.rng, RKTable, RK.ShopPrice, bmin, bmax + 1) : 10;
            int rar = RT[o + RTI.CF_Rarity];
            int fam = RT[o + RTI.CF_Fam];
            bool isGuardOrPower = fam == 2 || fam == 3;
            bool isNonHealScaled = isGuardOrPower || cid == RT[RTI.ID_OldLetterCons];
            float effMul = isNonHealScaled ? nhMul : mul;
            int price = CeilI(basePrice * ItemPriceScale * RarityPriceMul(rar) * effMul);
            if (isGuardOrPower && RunStOps.Owns(ref s, RT[RTI.ID_LinkSampleBox]))
            {
                price = CeilI(price * SampleBoxPriceMul);
                if (price < 1) price = 1;
            }
            price = PassPrice(ref s, price, RT);
            return PackSlot(KindCons, cid + 1, price, 0, 0, 0);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong BuildItemSlot(ref RunSt s, int kind, float mul, int apprMin, ref int passUpLeft,
            int focusAxis, ref int focusForceLeft, ref BitSet512 shelfItems, ref uint shelfDice,
            ArrayView<int> RT, ArrayView<ulong> RKTable)
        {
            int picked = -1;
            int price = 0;
            if (kind == KindDice)
            {
                picked = PickDie(ref s, apprMin, shelfDice, RT, RKTable);
                if (picked >= 0)
                {
                    int o = RT[RTI.O_Dice] + picked * RTI.DieStride;
                    int bmin = RT[o + RTI.DF_BuyMin], bmax = RT[o + RTI.DF_BuyMax];
                    int bp = bmin >= 0 ? RunRng.Range(ref s.rng, RKTable, RK.ShopPrice, bmin, bmax + 1) : 10;
                    int rar = RT[o + RTI.DF_Rarity];
                    price = PassPrice(ref s, CeilI(bp * ItemPriceScale * RarityPriceMul(rar) * mul), RT);
                    shelfDice |= 1U << picked;
                }
            }
            else if (kind == KindWeapon)
            {
                picked = PickWeapon(ref s, apprMin, ref shelfItems, RT, RKTable);
                if (picked > 0)
                {
                    int o = RT[RTI.O_Items] + picked * RTI.ItemStride;
                    int bmin = RT[o + RTI.IF_BuyMin], bmax = RT[o + RTI.IF_BuyMax];
                    int bp = bmin >= 0 ? RunRng.Range(ref s.rng, RKTable, RK.ShopPrice, bmin, bmax + 1) : 10;
                    int rar = RT[o + RTI.IF_Rarity];
                    price = PassPrice(ref s, CeilI(bp * ItemPriceScale * RarityPriceMul(rar) * mul), RT);
                    BitSet512.Set(ref shelfItems, picked);
                }
                else picked = -1;
            }
            else
            {
                picked = PickPassiveOrWeapon(ref s, kind, apprMin, ref passUpLeft, focusAxis, ref focusForceLeft,
                    shelfItems, RT, RKTable);
                if (picked > 0)
                {
                    int o = RT[RTI.O_Items] + picked * RTI.ItemStride;
                    int bmin = RT[o + RTI.IF_BuyMin], bmax = RT[o + RTI.IF_BuyMax];
                    int bp = bmin >= 0 ? RunRng.Range(ref s.rng, RKTable, RK.ShopPrice, bmin, bmax + 1) : 10;
                    int rar = RT[o + RTI.IF_Rarity];
                    price = PassPrice(ref s, CeilI(bp * ItemPriceScale * RarityPriceMul(rar) * mul), RT);
                    BitSet512.Set(ref shelfItems, picked);
                }
                else picked = -1;
            }
            return PackSlot(kind, picked + 1, price, 0, 0, 0);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int PickDie(ref RunSt s, int apprMin, uint shelfDice, ArrayView<int> RT, ArrayView<ulong> RKTable)
        {
            int nDice = RT[RTI.N_Dice];
            int dBase = RT[RTI.O_Dice];
            uint pool = 0;
            for (int i = 0; i < nDice; i++)
            {
                int fl = RT[dBase + i * RTI.DieStride + RTI.DF_Flags];
                if ((fl & RTI.DFlagAllowed) == 0) continue;
                if ((fl & RTI.DFlagStart) != 0) continue;
                if (i == s.equippedDiceId) continue;
                pool |= 1U << i;
            }
            if (pool == 0) return -1;
            if (shelfDice != 0)
            {
                uint ns = pool & ~shelfDice;
                if (ns != 0) pool = ns;
            }
            if (apprMin >= 0)
            {
                uint hi = 0;
                for (int i = 0; i < nDice; i++)
                    if ((pool & (1U << i)) != 0 && RT[dBase + i * RTI.DieStride + RTI.DF_Rarity] >= apprMin)
                        hi |= 1U << i;
                if (hi != 0) pool = hi;
            }
            int availMask = 0;
            int firstRar = 0;
            bool hasFirst = false;
            for (int i = 0; i < nDice; i++)
            {
                if ((pool & (1U << i)) == 0) continue;
                int rar = RT[dBase + i * RTI.DieStride + RTI.DF_Rarity];
                if (!hasFirst) { firstRar = rar; hasFirst = true; }
                if (rar >= 0 && rar < 8) availMask |= 1 << rar;
            }
            int targetRar = RollTier(RunRng.Value(ref s.rng, RKTable, RK.ShopRarity), availMask, firstRar, 0, 0);
            int tierCnt = 0;
            for (int i = 0; i < nDice; i++)
                if ((pool & (1U << i)) != 0 && RT[dBase + i * RTI.DieStride + RTI.DF_Rarity] == targetRar) tierCnt++;
            if (tierCnt == 0)
            {
                int tot = 0;
                for (int i = 0; i < nDice; i++) if ((pool & (1U << i)) != 0) tot++;
                int k = RunRng.Range(ref s.rng, RKTable, RK.ShopPickAny, 0, tot);
                int c = 0;
                for (int i = 0; i < nDice; i++) if ((pool & (1U << i)) != 0) { if (c == k) return i; c++; }
                return -1;
            }
            else
            {
                int k = RunRng.Range(ref s.rng, RKTable, RK.ShopPickAny, 0, tierCnt);
                int c = 0;
                for (int i = 0; i < nDice; i++)
                    if ((pool & (1U << i)) != 0 && RT[dBase + i * RTI.DieStride + RTI.DF_Rarity] == targetRar)
                    { if (c == k) return i; c++; }
                return -1;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int PickWeapon(ref RunSt s, int apprMin, ref BitSet512 shelfItems, ArrayView<int> RT, ArrayView<ulong> RKTable)
        {
            int nItems = RT[RTI.N_Items];
            int itemBase = RT[RTI.O_Items];
            BitSet512 pool = default;
            int cnt = 0;
            for (int id = 1; id <= nItems; id++)
            {
                int o = itemBase + id * RTI.ItemStride;
                if (RT[o + RTI.IF_Cat] != 1) continue;
                int fl = RT[o + RTI.IF_Flags];
                if ((fl & RTI.FlagAllowed) == 0 || (fl & RTI.FlagShopWpn) == 0) continue;
                BitSet512.Set(ref pool, id);
                cnt++;
            }
            if (cnt == 0) return 0;

            if (BitSet512.Any(ref shelfItems))
            {
                BitSet512 ns = default;
                int nsc = 0;
                for (int id = 1; id <= nItems; id++)
                    if (BitSet512.Get(ref pool, id) && !BitSet512.Get(ref shelfItems, id)) { BitSet512.Set(ref ns, id); nsc++; }
                if (nsc > 0) { pool = ns; cnt = nsc; }
            }
            if (apprMin >= 0)
            {
                BitSet512 hi = default;
                int hic = 0;
                for (int id = 1; id <= nItems; id++)
                    if (BitSet512.Get(ref pool, id) && RT[itemBase + id * RTI.ItemStride + RTI.IF_Rarity] >= apprMin) { BitSet512.Set(ref hi, id); hic++; }
                if (hic > 0) { pool = hi; cnt = hic; }
            }

            int availMask = 0, firstRar = 0;
            bool hasFirst = false;
            for (int id = 1; id <= nItems; id++)
            {
                if (!BitSet512.Get(ref pool, id)) continue;
                int rar = RT[itemBase + id * RTI.ItemStride + RTI.IF_Rarity];
                if (!hasFirst) { firstRar = rar; hasFirst = true; }
                if (rar >= 0 && rar < 8) availMask |= 1 << rar;
            }
            int targetRar = RollTier(RunRng.Value(ref s.rng, RKTable, RK.ShopRarity), availMask, firstRar, 2, s.depth);

            int tierCnt = 0;
            for (int id = 1; id <= nItems; id++)
                if (BitSet512.Get(ref pool, id) && RT[itemBase + id * RTI.ItemStride + RTI.IF_Rarity] == targetRar) tierCnt++;
            if (tierCnt == 0)
                return BitSet512.Nth(ref pool, RunRng.Range(ref s.rng, RKTable, RK.ShopPickAny, 0, cnt), nItems);
            int k = RunRng.Range(ref s.rng, RKTable, RK.ShopPickAny, 0, tierCnt);
            int c = 0;
            for (int id = 1; id <= nItems; id++)
                if (BitSet512.Get(ref pool, id) && RT[itemBase + id * RTI.ItemStride + RTI.IF_Rarity] == targetRar)
                { if (c == k) return id; c++; }
            return 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int PickPassiveOrWeapon(ref RunSt s, int kind, int apprMin, ref int passUpLeft,
            int focusAxis, ref int focusForceLeft, BitSet512 shelfItems, ArrayView<int> RT, ArrayView<ulong> RKTable)
        {
            int nItems = RT[RTI.N_Items];
            int itemBase = RT[RTI.O_Items];
            int wantCat = kind == KindWeapon ? 1 : 0;

            BitSet512 pool = default;
            for (int id = 1; id <= nItems; id++)
            {
                int o = itemBase + id * RTI.ItemStride;
                if (RT[o + RTI.IF_Cat] != wantCat) continue;
                if ((RT[o + RTI.IF_Flags] & RTI.FlagAllowed) == 0) continue;
                BitSet512.Set(ref pool, id);
            }
            if (!BitSet512.Any(ref pool)) return 0;

            if (BitSet512.Any(ref shelfItems))
            {
                BitSet512 ns = default;
                for (int id = 1; id <= nItems; id++)
                    if (BitSet512.Get(ref pool, id) && !BitSet512.Get(ref shelfItems, id)) BitSet512.Set(ref ns, id);
                if (BitSet512.Any(ref ns)) pool = ns;
            }

            if (kind == KindPassive)
            {
                // 所持 + seen を除外 (枯渇時は元プール)
                BitSet512 dd = default;
                for (int id = 1; id <= nItems; id++)
                    if (BitSet512.Get(ref pool, id) && !RunStOps.Owns(ref s, id) && !RunStOps.HasSeen(ref s, id)) BitSet512.Set(ref dd, id);
                if (BitSet512.Any(ref dd)) pool = dd;

                // 佯狂者の鈴 + 物資払底
                int bellId = RT[RTI.ID_YokyoBell];
                if ((RunStOps.Owns(ref s, bellId) || RunStOps.HasSeen(ref s, bellId)) && s.provision <= 0)
                {
                    BitSet512 yok = default;
                    for (int id = 1; id <= nItems; id++)
                        if (BitSet512.Get(ref pool, id) && (RT[itemBase + id * RTI.ItemStride + RTI.IF_Flags] & RTI.FlagYokyo) != 0)
                            BitSet512.Set(ref yok, id);
                    if (BitSet512.Any(ref yok) && RunRng.Value(ref s.rng, RKTable, RK.ShopYokyo) < 0.6f) pool = yok;
                }
            }

            if (apprMin >= 0)
            {
                BitSet512 hi = default;
                for (int id = 1; id <= nItems; id++)
                    if (BitSet512.Get(ref pool, id) && RT[itemBase + id * RTI.ItemStride + RTI.IF_Rarity] >= apprMin) BitSet512.Set(ref hi, id);
                if (BitSet512.Any(ref hi)) pool = hi;
            }

            if (kind == KindPassive)
            {
                pool = LootPool.AxisNarrow(ref s, pool, RK.ShopAxisCat, RK.ShopAxisAx, focusAxis, focusForceLeft > 0, RT, RKTable);
                if (focusForceLeft > 0) focusForceLeft--;
                if (!BitSet512.Any(ref pool)) return 0;
            }
            else if (kind == KindWeapon)
            {
                BitSet512 w = default;
                for (int id = 1; id <= nItems; id++)
                    if (BitSet512.Get(ref pool, id) && (RT[itemBase + id * RTI.ItemStride + RTI.IF_Flags] & RTI.FlagShopWpn) != 0) BitSet512.Set(ref w, id);
                pool = w;
                if (!BitSet512.Any(ref pool)) return 0;
            }

            int availMask = 0;
            int firstRar = 0;
            bool hasFirst = false;
            for (int id = 1; id <= nItems; id++)
            {
                if (!BitSet512.Get(ref pool, id)) continue;
                int rar = RT[itemBase + id * RTI.ItemStride + RTI.IF_Rarity];
                if (!hasFirst) { firstRar = rar; hasFirst = true; }
                if (rar >= 0 && rar < 8) availMask |= 1 << rar;
            }

            int weightMode = kind == KindWeapon ? 2 : kind == KindPassive ? 1 : 0;
            int targetRar = RollTier(RunRng.Value(ref s.rng, RKTable, RK.ShopRarity), availMask, firstRar, weightMode, s.depth);

            // 〈黄金の通行手形〉: 最初の 2 枠はレア度 +1
            if (kind == KindPassive && passUpLeft > 0)
            {
                passUpLeft--;
                int up = targetRar + 1;
                if (targetRar < 3 && (availMask & (1 << up)) != 0) targetRar = up;
            }

            BitSet512 byTier = default;
            int tierCnt = 0;
            for (int id = 1; id <= nItems; id++)
            {
                if (!BitSet512.Get(ref pool, id)) continue;
                if (RT[itemBase + id * RTI.ItemStride + RTI.IF_Rarity] == targetRar)
                { BitSet512.Set(ref byTier, id); tierCnt++; }
            }

            // 剣の舞 差し替え (LEGENDARY 帯のみ)
            if (kind == KindPassive && targetRar == 3 && LootPool.SwordDanceOwnedCount(ref s, RT) > 0)
            {
                BitSet512 dance = default;
                int dCnt = 0;
                for (int id = 1; id <= nItems; id++)
                    if (BitSet512.Get(ref byTier, id) && (RT[itemBase + id * RTI.ItemStride + RTI.IF_Flags] & RTI.FlagDance) != 0)
                    { BitSet512.Set(ref dance, id); dCnt++; }
                if (dCnt > 0 && RunRng.Value(ref s.rng, RKTable, RK.ShopDance) < SaberWaltzShopBias)
                { byTier = dance; tierCnt = dCnt; }
            }

            if (tierCnt == 0)
            {
                int tot = BitSet512.Count(ref pool, nItems);
                return BitSet512.Nth(ref pool, RunRng.Range(ref s.rng, RKTable, RK.ShopPickAny, 0, tot), nItems);
            }
            return BitSet512.Nth(ref byTier, RunRng.Range(ref s.rng, RKTable, RK.ShopPickAny, 0, tierCnt), nItems);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int RollTier(float u, int availMask, int firstRar, int weightMode, int depth)
        {
            float w0, w1, w2, w3;
            if (weightMode == 2) // weapon
            { w0 = 0.90f; w1 = 0.10f; w2 = 0f; w3 = 0f; }
            else if (weightMode == 1 && depth > 0) // passive by depth
            {
                if (depth <= 2)      { w0 = 0.55f; w1 = 0.32f; w2 = 0.11f; w3 = 0.02f; }
                else if (depth <= 4) { w0 = 0.35f; w1 = 0.35f; w2 = 0.22f; w3 = 0.08f; }
                else                 { w0 = 0.20f; w1 = 0.30f; w2 = 0.32f; w3 = 0.18f; }
            }
            else // default tierWeights
            { w0 = 0.45f; w1 = 0.32f; w2 = 0.18f; w3 = 0.05f; }

            float total = 0f;
            if ((availMask & 1) != 0) total += w0;
            if ((availMask & 2) != 0) total += w1;
            if ((availMask & 4) != 0) total += w2;
            if ((availMask & 8) != 0) total += w3;
            if (total <= 0f) return firstRar;

            float r = u * total;
            if ((availMask & 1) != 0) { r -= w0; if (r <= 0f) return 0; }
            if ((availMask & 2) != 0) { r -= w1; if (r <= 0f) return 1; }
            if ((availMask & 4) != 0) { r -= w2; if (r <= 0f) return 2; }
            if ((availMask & 8) != 0) { r -= w3; if (r <= 0f) return 3; }
            return 0;
        }

        private static void RollTerminalShop(ref RunSt s, ArrayView<int> RT, ArrayView<ulong> RKTable)
        {
            s.shop.ts0 = s.shop.ts1 = s.shop.ts2 = 0;
            BitSet128 empty = default;
            int cnt = LootPool.RollTerminals(ref s, 3, 0, empty, TermRareWeight, RK.TerminalShop, 0, RT, RKTable,
                out int t0, out int t1, out int t2, out _);
            s.shop.termCount = cnt;
            float mul = s.shop.priceMul;
            int termBase = RT[RTI.O_Terms];
            for (int i = 0; i < cnt; i++)
            {
                int tid = i == 0 ? t0 : i == 1 ? t1 : t2;
                int fl = RT[termBase + tid * RTI.TermStride + RTI.TF_Flags];
                int bp = (fl & RTI.TFlagRare) != 0 ? TermPriceRare : (fl & RTI.TFlagDisp) != 0 ? TermPriceDisp : TermPriceCommon;
                int p = CeilI(bp * mul); if (p < 1) p = 1;
                SetTermRaw(ref s.shop, i, PackTermSlot(tid, p, 0));
            }
        }

        private static void RerollTerminalShop(ref RunSt s, int focusAxis, ArrayView<int> RT, ArrayView<ulong> RKTable)
        {
            if (s.shop.termCount <= 0) return;
            BitSet128 soldMask = default;
            int open = 0;
            for (int i = 0; i < s.shop.termCount; i++)
            {
                int ts = GetTermRaw(ref s.shop, i);
                if (TermSold(ts)) BitSet128.Set(ref soldMask, TermTid(ts)); else open++;
            }
            if (open == 0) return;
            int cnt = LootPool.RollTerminals(ref s, open, 0, soldMask, TermRareWeight, RK.TerminalShop, focusAxis, RT, RKTable,
                out int t0, out int t1, out int t2, out _);
            float mul = s.shop.priceMul;
            int termBase = RT[RTI.O_Terms];
            int k = 0;
            for (int i = 0; i < s.shop.termCount; i++)
            {
                int ts = GetTermRaw(ref s.shop, i);
                if (TermSold(ts) || k >= cnt) continue;
                int tid = k == 0 ? t0 : k == 1 ? t1 : t2;
                k++;
                int fl = RT[termBase + tid * RTI.TermStride + RTI.TF_Flags];
                int bp = (fl & RTI.TFlagRare) != 0 ? TermPriceRare : (fl & RTI.TFlagDisp) != 0 ? TermPriceDisp : TermPriceCommon;
                int p = CeilI(bp * mul); if (p < 1) p = 1;
                SetTermRaw(ref s.shop, i, PackTermSlot(tid, p, 0));
            }
        }

        // ── 購入 (ShopManager.TryBuy) ──
        public static bool TryBuy(ref RunSt s, int slotIndex, ArrayView<int> RT)
        {
            if (s.shop.isOpen == 0 || slotIndex < 0 || slotIndex >= s.shop.slotCount) return false;
            ulong sl = GetSlotRaw(ref s.shop, slotIndex);
            int kind = SlotKind(sl);

            if (kind == KindMaterial)
            {
                int price = CurrentMaterialPrice(ref s, RT);
                if (s.coins < price) return false;
                s.coins -= price;
                s.coinsSpent += price;
                s.weaponMaterials++;
                s.shop.matCount++;
                SetSlotRaw(ref s.shop, slotIndex, PackSlot(KindMaterial, 0, CurrentMaterialPrice(ref s, RT), 0, 0, 0));
                return true;
            }

            if (SlotSold(sl)) return false;
            int id = SlotId(sl);
            if (id < 0) return false;
            if (kind == KindCons && !Chal.CanCarryMoreCons(ref s)) return false;   // P1-14: 課金・売切前に上限検証 (ShopManager.cs:778)
            if (kind == KindPassive && (RunStOps.Owns(ref s, id) || RunStOps.HasSeen(ref s, id))) return false;   // P1-14: 既所持・既出パッシブ検証 (ShopManager.cs:783)

            int pay = EffectiveSlotPrice(ref s, slotIndex, RT);
            if (s.coins < pay) return false;
            s.coins -= pay;
            s.coinsSpent += pay;
            s.shop.purchaseCount++;

            if (kind == KindPassive || kind == KindWeapon)
            {
                RunStOps.SetCursed(ref s, id, false);
                RunFlow.GainItem(ref s, id, RT);
            }
            else if (kind == KindDice)
            {
                s.equippedDiceId = id;
            }
            else if (kind == KindCons)
            {
                Chal.TryAddCons(ref s, id, 1);   // ShopManager.cs:806 (〈浅い鞄〉上限は支払い後に効く)
            }

            SetSlotRaw(ref s.shop, slotIndex, PackSlot(kind, id + 1, SlotPrice(sl), SlotOrigPrice(sl), SlotDiscPct(sl), 1));
            return true;
        }

        // ── リロール (GameManager.ShopReroll = ShopManager.TryReroll + RerollTerminalShop) ──
        public static bool TryReroll(ref RunSt s, int focusAxis, ArrayView<int> RT, ArrayView<ulong> RKTable) => TryRerollCore(ref s, focusAxis, RT, RKTable, true);

        /// <summary>withTerm = false: ShopManager.TryReroll だけ (端子の棚を振り直さない・Ultra の店 DoShopRl は sm.TryReroll を直に呼ぶ・AutoRunner.Rl.cs:267)。</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool TryRerollCore(ref RunSt s, int focusAxis, ArrayView<int> RT, ArrayView<ulong> RKTable, bool withTerm)
        {
            if (s.shop.isOpen == 0) return false;
            if (focusAxis != 0 && !LootPool.AxisRerollAllowed(ref s, focusAxis)) focusAxis = 0;

            bool letterFree = focusAxis == 0 && s.shop.freeRerollUsed == 0 && RunStOps.Owns(ref s, RT[RTI.ID_MacroLetter]);
            int price = focusAxis != 0 ? (CurrentRerollPrice(ref s.shop) + AxisRerollSurchargeFor(ref s, RT))
                      : letterFree ? 0 : CurrentRerollPrice(ref s.shop);
            if (s.coins < price) return false;

            s.coins -= price;
            s.coinsSpent += price;
            if (letterFree) s.shop.freeRerollUsed = 1;
            if (s.abacusStacks < 10 && RunStOps.Owns(ref s, RT[RTI.ID_MacroAbacus])) s.abacusStacks++;
            s.shop.rerollCount++;

            BitSet512 shelfItems = default;
            uint shelfDice = 0;
            for (int i = 0; i < s.shop.slotCount; i++)
            {
                ulong sl = GetSlotRaw(ref s.shop, i);
                if (!SlotSold(sl)) continue;
                int id = SlotId(sl);
                if (id < 0) continue;
                int k = SlotKind(sl);
                if (k == KindDice) shelfDice |= 1U << id;
                else if (k == KindPassive || k == KindWeapon) BitSet512.Set(ref shelfItems, id);
            }

            int focusForceLeft = focusAxis != 0 ? AxisRerollGuaranteed : 0;
            int passUpLeft = RunStOps.Owns(ref s, RT[RTI.ID_MacroPass]) ? PassUpgradeSlots : 0;
            int diceSilverLeft = s.depth >= 5 ? 1 : 0;
            float mul = s.shop.priceMul;
            float nhMul = s.shop.nonHealConsPriceMul;

            for (int i = 0; i < s.shop.slotCount; i++)
            {
                ulong sl = GetSlotRaw(ref s.shop, i);
                int k = SlotKind(sl);
                if (k == KindMaterial || SlotSold(sl)) continue;
                ulong fresh;
                if (k == KindCons)
                {
                    int oldId = SlotId(sl);
                    int fam = oldId >= 0 ? RT[RT[RTI.O_Cons] + oldId * RTI.ConsStride + RTI.CF_Fam] : 2;
                    if (fam == 0) fam = 2;   // 惜別の護符 (古い手紙) はシールド枠の差し替え
                    int cid = fam == 1 ? RollFixedConsId(ref s, RT, RKTable)
                            : fam == 2 ? RollShieldConsId(ref s, RT, RKTable)
                            : RollPowerConsId(ref s, RT, RKTable);
                    fresh = cid >= 0 ? BuildConsSlot(ref s, cid, mul, nhMul, RT, RKTable) : sl;
                }
                else
                {
                    int minR = -1;
                    if (k == KindDice && diceSilverLeft > 0) { diceSilverLeft--; minR = 1; }
                    fresh = BuildItemSlot(ref s, k, mul, minR, ref passUpLeft, focusAxis, ref focusForceLeft,
                        ref shelfItems, ref shelfDice, RT, RKTable);
                }
                SetSlotRaw(ref s.shop, i, fresh);
            }

            if (focusAxis != 0 && withTerm) RerollTerminalShop(ref s, focusAxis, RT, RKTable);
            return true;
        }

        // ── 端子購入 / 端子除去 / 物資 / 囮罠 / 退店 ──
        public static bool ShopBuyTerminal(ref RunSt s, int idx)
        {
            if (s.shop.isOpen == 0 || idx < 0 || idx >= s.shop.termCount) return false;
            int ts = GetTermRaw(ref s.shop, idx);
            if (TermSold(ts)) return false;
            int price = TermPrice(ts);
            if (s.coins < price) return false;
            s.coins -= price;
            s.coinsSpent += price;
            SetTermRaw(ref s.shop, idx, PackTermSlot(TermTid(ts), price, 1));
            RunStOps.PushDeck(ref s, TermTid(ts));
            return true;
        }

        public static bool ShopRemoveTerminal(ref RunSt s, int deckIdx, ArrayView<int> RT)
        {
            if (s.shop.isOpen == 0 || !RunFlow.CanRemoveTerminalAt(ref s, deckIdx, RT)) return false;
            int price = TerminalRemovePrice(ref s, RT);
            if (s.coins < price) return false;
            s.coins -= price;
            s.coinsSpent += price;
            RunStOps.RemoveDeckAt(ref s, deckIdx);
            s.terminalShopRemovals++;
            if (RunStOps.Owns(ref s, RT[RTI.ID_MacroReceipt])) s.receiptRemovals++;
            return true;
        }

        public static int ProvisionPackPrice(ref RunSt s, ArrayView<int> RT)
            => (RunStOps.Owns(ref s, RT[RTI.ID_NavNightRing]) || RunStOps.Owns(ref s, RT[RTI.ID_NavSupplyTally])) ? 1 : 2;

        public static bool TryBuyProvisionPack(ref RunSt s, ArrayView<int> RT)
        {
            if (s.shop.isOpen == 0 || s.shop.provLeft <= 0 || s.provision >= s.provisionCap) return false;
            int price = ProvisionPackPrice(ref s, RT);
            if (s.coins < price) return false;
            s.coins -= price;
            s.coinsSpent += price;
            s.shop.provLeft--;
            RunFlow.SupplyProvision(ref s, 1);
            return true;
        }

        public static bool TryBuyLure(ref RunSt s, ArrayView<int> RT) => false;

        public static bool TrySellPassive(ref RunSt s, int fxIdx, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> ST)
        {
            if (s.shop.isOpen == 0 || fxIdx < 0 || fxIdx >= s.nfx) return false;
            int id = RunStOps.GetFx(ref s, fxIdx);
            if (id <= 0 || id == s.equippedWeaponId) return false;
            int fl = ST[ST[SBI.H_OItems] + id * SBI.IStride + SBI.I_Fl];
            if ((fl & SBI.F_CanSell) == 0) return false;
            int io = RT[RTI.O_Items] + id * RTI.ItemStride;
            int price = RunRng.Range(ref s.rng, RK, GpuSim.RK.ShopSellPrice, RT[io + RTI.IF_SellMin], RT[io + RTI.IF_SellMax] + 1);
            RunFlow.RemovePassiveAt(ref s, fxIdx);
            if (price > 0) s.coins += price;
            return true;
        }

        public static void Close(ref RunSt s, ArrayView<int> RT)
        {
            if (s.shop.isOpen != 0 && RunStOps.Owns(ref s, RT[RTI.ID_GoldenKingSword]))
            {
                int spent = s.coinsSpent - s.shop.spentAtOpen;
                if (spent > 0) s.swordShopSpent += spent;
            }
            s.shop.isOpen = 0;
            s.phase = RunPhase.MapNavigation;
        }
    }
}
