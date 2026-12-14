// 段取り 5 (流れ A): ラン初期化・層突入・進行・報酬・休憩・門の GPU 実装。
// すべての関数はインライン (展開されない関数に ref RunSt を渡さない・ILGPU 1.5.3 制約)。
using ILGPU;

namespace GpuSim
{
    public static class RunPhase
    {
        public const int Title          = 0;
        public const int RunStart       = 1;
        public const int FloorIntro     = 2;
        public const int MapNavigation  = 3;
        public const int Combat         = 4;
        public const int BattleResult   = 5;
        public const int Reward         = 6;
        public const int RestStop       = 7;
        public const int ShopVisit      = 8;
        public const int EventEncounter = 9;
        public const int TreasureOpen   = 10;
        public const int ExchangeTile   = 11;
        public const int TrapTriggered  = 12;   // F: 本物の GameManager.GamePhase と同じ番号 (要約のハッシュが phase を畳む)
        public const int GateRitual     = 13;
        public const int FloorClear     = 14;
        public const int RunClear       = 15;
        public const int GameOver       = 16;
        public const int RiftChoice     = 17;
    }

    public static class RunFlow
    {
        // FloorPlan.DepthOf (0->0, 1->1, 2->3, 3->5, 4->6, 5->7)
        public static int DepthOf(int ordinal)
        {
            if (ordinal <= 0) return 0;
            if (ordinal == 1) return 1;
            if (ordinal == 2) return 3;
            if (ordinal == 3) return 5;
            if (ordinal == 4) return 6;
            return 7;
        }

        // ── 基本操作 ──
        public static int AddCoins(ref RunSt s, int amount)
        {
            if (amount <= 0) return 0;
            s.coins += amount;
            return amount;
        }

        public static bool SpendCoins(ref RunSt s, int amount)
        {
            if (amount < 0 || s.coins < amount) return false;
            s.coins -= amount;
            s.coinsSpent += amount;
            return true;
        }

        public static void SupplyProvision(ref RunSt s, int amount)
        {
            if (amount <= 0 || s.crownProvisionLocked != 0) return;
            s.provision += amount;
            if (s.provision > s.provisionCap) s.provision = s.provisionCap;
        }

        public static void ReduceProvision(ref RunSt s, int amount, ArrayView<int> RT)
        {
            if (amount <= 0) return;
            s.provision -= amount;
            if (s.provision < 0) s.provision = 0;
            if (s.provision <= 0 && RunStOps.Owns(ref s, RT[RTI.ID_YokyoCrown]))
                s.crownProvisionLocked = 1;
        }

        /// <summary>墓標の賽: 非戦闘 (マップ・嵐・イベント等) で HP が 0 以下になったとき一度だけ砕けて HP 1 で踏みとどまり、〈角の取れた賽〉へ戻す。</summary>
        public static bool TryGravestoneSurvive(ref RunSt s, ArrayView<int> RT)
        {
            if (s.php > 0 || s.equippedDiceId != RT[RTI.ID_GravestoneDie]) return false;
            s.equippedDiceId = RT[RTI.ID_StartingDie];
            s.php = 1;
            return true;
        }

        // PassiveAddHelper.AddPassiveItem の写し
        public static bool AddPassive(ref RunSt s, int itemId, ArrayView<int> RT)
        {
            if (itemId <= 0) return false;
            int io = RT[RTI.O_Items] + itemId * RTI.ItemStride;
            bool isPassive = RT[io + RTI.IF_Cat] == 0;
            if (isPassive && (RunStOps.Owns(ref s, itemId) || RunStOps.HasSeen(ref s, itemId)))
                return false;
            if (s.nfx >= RunStOps.MaxFx) { s.runOver = 1; return false; }
            RunStOps.SetFx(ref s, s.nfx++, itemId);
            RunStOps.SetOwn(ref s, itemId, true);
            RunStOps.SetSeen(ref s, itemId);
            if (isPassive)
            {
                // 呪物の賽: 呪い提示なら最大 HP -5
                if (RunStOps.IsCursed(ref s, itemId))
                {
                    RunStOps.SetCursed(ref s, itemId, false);
                    s.pmax -= 5;
                    if (s.pmax < 1) s.pmax = 1;
                    if (s.php > s.pmax) s.php = s.pmax;
                }
                // 出現の枠 (AxisPool.NoteAcquired)
                int ax = RT[io + RTI.IF_Axis];
                if (ax >= 1 && ax <= 8)
                {
                    if (RunStOps.AddLockedAxis(ref s, ax))
                    {
                        s.drv.diagLockDepths |= ((uint)(s.depth & 0xFF)) << ((s.lockCount - 1) << 3);
                        if (s.lockCount == 4)
                        {
                            int lhp = RT[RTI.MB_LockHp];
                            if (lhp > 0) { s.pmax += lhp; s.php = s.pmax; }
                        }
                    }
                }
            }
            // [剣の舞] 4 枚揃い → 〈無銘の剣舞譜〉
            if ((RT[io + RTI.IF_Flags] & RTI.FlagDance) != 0)
            {
                int d0 = RT[RTI.ID_Dance0], d1 = RT[RTI.ID_Dance1], d2 = RT[RTI.ID_Dance2], d3 = RT[RTI.ID_Dance3];
                if (RunStOps.Owns(ref s, d0) && RunStOps.Owns(ref s, d1) && RunStOps.Owns(ref s, d2) && RunStOps.Owns(ref s, d3))
                {
                    for (int k = s.nfx - 1; k >= 0; k--)
                    {
                        int id = RunStOps.GetFx(ref s, k);
                        if (id == d0 || id == d1 || id == d2 || id == d3) RemovePassiveAt(ref s, k);
                    }
                    AddPassive(ref s, RT[RTI.ID_SwordDanceFinale], RT);
                }
            }
            return true;
        }

        public static void RemovePassiveAt(ref RunSt s, int idx)
        {
            if (idx < 0 || idx >= s.nfx) return;
            int id = RunStOps.GetFx(ref s, idx);
            for (int i = idx; i + 1 < s.nfx; i++)
                RunStOps.SetFx(ref s, i, RunStOps.GetFx(ref s, i + 1));
            s.nfx--;
            RunStOps.SetFx(ref s, s.nfx, 0);
            // まだ同じ ID が残っていなければ own ビットを落とす
            bool still = false;
            for (int i = 0; i < s.nfx; i++) if (RunStOps.GetFx(ref s, i) == id) { still = true; break; }
            if (!still) RunStOps.SetOwn(ref s, id, false);
            Junk.OnRemoveFx(ref s.junk, idx);
        }

        public static void KeepOnlyEquippedWeapon(ref RunSt s, ArrayView<int> RT)
        {
            for (int k = s.nfx - 1; k >= 0; k--)
            {
                int id = RunStOps.GetFx(ref s, k);
                if (id == s.equippedWeaponId) continue;
                int io = RT[RTI.O_Items] + id * RTI.ItemStride;
                if (RT[io + RTI.IF_Cat] == 1) RemovePassiveAt(ref s, k);
            }
            if (s.equippedWeaponId > 0 && !RunStOps.Owns(ref s, s.equippedWeaponId))
            {
                if (s.nfx >= RunStOps.MaxFx) { s.runOver = 1; return; }
                RunStOps.SetFx(ref s, s.nfx++, s.equippedWeaponId);
                RunStOps.SetOwn(ref s, s.equippedWeaponId, true);
            }
        }

        public static bool GainItem(ref RunSt s, int itemId, ArrayView<int> RT)
        {
            if (itemId <= 0) return false;
            int io = RT[RTI.O_Items] + itemId * RTI.ItemStride;
            if (RT[io + RTI.IF_Cat] == 1)
            {
                s.equippedWeaponId = itemId;
                s.weaponPlus = 0;
                KeepOnlyEquippedWeapon(ref s, RT);
                return true;
            }
            return AddPassive(ref s, itemId, RT);
        }

        // ── ラン開始 (GameManager.StartNewRun) ──
        public static void StartNewRun(ref RunSt s, ulong master, int runIndex, int classType, ArrayView<int> RT, ArrayView<ulong> RK)
        {
            s = default;
            RunRng.Init(ref s.rng, master, runIndex);
            s.currentFloor = 0;   // FarmFloor
            s.depth = DepthOf(0);
            s.isRunActive = 1;
            s.pmax = RT[RTI.C_BaseStartHp];
            if (s.pmax < 1) s.pmax = 1;
            s.php = s.pmax;
            s.baseMaxHPAtRunStart = s.pmax;
            s.coins = RT[RTI.C_StartingCoins];
            s.pulselessHeartShield = RT[RTI.C_PulselessStart];
            s.tentDepth = -1;
            s.nextLootMinRarity = -1;
            s.nextShopPriceMul = 1f;

            // 種火の軸
            int spark = RT[RTI.MB_SparkAxisId];
            if (spark >= 1 && spark <= 8) RunStOps.AddLockedAxis(ref s, spark);

            // 初期山札
            int sdOff = RT[RTI.O_StartDeck], sdN = RT[RTI.N_StartDeck];
            for (int i = 0; i < sdN; i++) RunStOps.PushDeck(ref s, RT[sdOff + i]);

            // 物資上限
            int cap = RT[RTI.C_ProvisionBaseMax] + RT[RTI.MB_ProvisionCapBonus];
            if (cap < 1) cap = 1;
            s.provisionCap = cap;
            s.provision = cap;

            // 職業 + スターター消耗品
            s.playerClass = classType;
            int csOff = RT[RTI.O_ClassStarter] + classType * 2;
            int starterWpn = RT[csOff + 0];
            int starterCons = RT[csOff + 1];
            RunStOps.AddCons(ref s, starterCons, 1);

            // 初期賽・初期武器
            s.equippedDiceId = RT[RTI.ID_StartingDie];
            if (starterWpn > 0)
            {
                AddPassive(ref s, starterWpn, RT);
                s.equippedWeaponId = starterWpn;
            }

            // MetaBuffApplicator.ApplyToRunStart
            int hp = RT[RTI.C_BaseStartHp] + RT[RTI.MB_Hp];
            s.pmax = hp;
            s.php = hp;
            AddCoins(ref s, RT[RTI.MB_Gold]);

            // 〈戦術の懐刀〉
            if (RT[RTI.MB_HasTacticKnife] != 0)
            {
                int tn = RT[RTI.N_TacticPool];
                if (tn > 0)
                {
                    int pick = RunRng.Range(ref s.rng, RK, GpuSim.RK.MetaTacticKnife, 0, tn);
                    RunStOps.AddCons(ref s, RT[RT[RTI.O_TacticPool] + pick], 1);
                }
            }

            // 開始時囮罠配布 (GrantStartingMapTools: StartLures = 0)

            s.phase = RunPhase.RunStart;
            EnterFloor(ref s, RT);
        }

        // ── 層突入 (GameManager.Floor.EnterFloor・マップ生成以外) ──
        public static void EnterFloor(ref RunSt s, ArrayView<int> RT)
        {
            s.depth = DepthOf(s.currentFloor);
            s.tilesThisFloor = 0;

            // 層移動全回復 (Depth > FirstFloor=0)
            if (s.depth > 0 && s.php < s.pmax)
                Chal.ApplyEntryHeal(ref s);

            // PassiveItemManager.OnFloorEnter: 〈黄金色の封蝋〉+18G
            if (RunStOps.Owns(ref s, RT[RTI.ID_GoldWax]))
                AddCoins(ref s, RT[RTI.C_RoadMoneyGold]);
            s.layerNormalFights = 0;

            int fmOff = RT[RTI.O_FloorMod] + s.depth * RTI.FloorModStride;
            int maxHpFlat = RT[fmOff + RTI.FM_MaxHpFlat];
            int maxHpBonus = RT[fmOff + RTI.FM_MaxHpBonus];

            // 前哨基地回復 (挑戦カードの回復倍率を動的適用)
            float hm = s.chal.diff != 0 ? Chal.HealMul(s.chal.debT, s.chal.bufT, s.chal.sinBits) : 1f;
            if (maxHpFlat != 0)
            {
                s.pmax += maxHpFlat;
                if (s.chal.diff == 0) s.php = s.pmax;
                else
                {
                    int miss = s.pmax - s.php;
                    int g = miss > 0 ? FX.Ceil(FX.Mul((float)miss, hm)) : 0;
                    s.php = s.php + g < s.pmax ? s.php + g : s.pmax;
                }
            }
            else if (s.depth == 7)
            {
                if (s.chal.diff == 0) s.php = s.pmax;
                else
                {
                    int miss = s.pmax - s.php;
                    int g = miss > 0 ? FX.Ceil(FX.Mul((float)miss, hm)) : 0;
                    s.php = s.php + g < s.pmax ? s.php + g : s.pmax;
                }
            }
            else if (s.depth != 8)
            {
                int heal = s.chal.diff == 0 ? FX.Ceil(FX.Mul((float)s.pmax, 0.30f)) : FX.Ceil(FX.Mul(FX.Mul((float)s.pmax, 0.30f), hm));
                s.php += heal;
                if (s.php > s.pmax) s.php = s.pmax;
            }

            if (maxHpBonus != 0)
            {
                s.pmax += maxHpBonus;
                if (s.pmax < 1) s.pmax = 1;
                if (s.php > s.pmax) s.php = s.pmax;
            }

            // 前哨基地物資補給 (Depth != 8 && Depth != FirstFloor=0)
            if (s.depth != 8 && s.depth != 0)
            {
                int n = RT[RTI.C_RewardOutpost];
                if (RunStOps.Owns(ref s, RT[RTI.ID_NavSupplyTally]))
                    n = FX.Ceil(FX.Mul((float)n, 1.5f));
                int pct = RT[RTI.MB_OutpostSupplyPct];
                if (pct > 0)
                    n = (int)System.Math.Ceiling(n * (1.0 + pct / 100.0));
                SupplyProvision(ref s, n);
            }

            s.phase = RunPhase.MapNavigation;
        }

        // ── フロアクリア確定 (GameManager.Floor.ConfirmFloorClear) ──
        public static bool AdvanceFloor(ref RunSt s)
        {
            if (s.depth >= 7) return false;
            s.currentFloor++;
            s.depth = DepthOf(s.currentFloor);
            s.bossDefeated = 0;
            return true;
        }

        public static void ConfirmFloorClear(ref RunSt s, ArrayView<int> RT)
        {
            if (s.phase != RunPhase.FloorClear) return;
            Chal.ApplyFloorToll(ref s);
            if (!AdvanceFloor(ref s))
            {
                s.isRunActive = 0;
                s.phase = RunPhase.Title;
                return;
            }
            // 深さ 7 突入時に〈徒労〉消去 (UntilKing)
            if (s.depth >= 7) RunStOps.SetTimedDebuff(ref s, 0, 0);
            EnterFloor(ref s, RT);
        }

        // ── 休憩 (GameManager.Rest) ──
        public static void RestHeal(ref RunSt s, ArrayView<int> RT)
        {
            if (s.phase != RunPhase.RestStop) return;
            int fmOff = RT[RTI.O_FloorMod] + s.depth * RTI.FloorModStride;
            float baseRatio = Interop.IntAsFloat((uint)RT[fmOff + RTI.FM_RestHealBits]);
            float bonus = 0f;
            if (s.nextRestHealBonusPct > 0)
            {
                bonus = FX.Div((float)s.nextRestHealBonusPct, 100f);
                s.nextRestHealBonusPct = 0;
            }
            float ratio = FX.Add(baseRatio, bonus);
            float metaMul = FX.Add(1f, FX.Div((float)RT[RTI.MB_RestHealPct], 100f));
            float hm = s.chal.diff != 0 ? Chal.HealMul(s.chal.debT, s.chal.bufT, s.chal.sinBits) : 1f;
            int heal = FX.Ceil(FX.Mul(FX.Mul(FX.Mul((float)s.pmax, ratio), hm), metaMul));
            s.php += heal;
            if (s.php > s.pmax) s.php = s.pmax;
            s.phase = RunPhase.MapNavigation;
        }

        public static int WeaponUpgradeCost(ref RunSt s, ArrayView<int> RT)
        {
            if (s.equippedWeaponId <= 0) return int.MaxValue;
            int io = RT[RTI.O_Items] + s.equippedWeaponId * RTI.ItemStride;
            int tier = RT[io + RTI.IF_WpnTier];
            int nextW = RT[io + RTI.IF_NextWpn];
            bool prog = (RT[io + RTI.IF_Flags] & RTI.FlagProgWpn) != 0;
            int stage = tier <= 0 ? 0 : prog ? ((tier - 2) * 2 + (s.weaponPlus > 0 ? 1 : 0)) : (tier - 1);
            if (stage < 0) stage = 0;
            if (stage >= 5) return int.MaxValue;
            int cost = stage == 0 ? 2 : stage == 1 ? 2 : stage == 2 ? 3 : stage == 3 ? 4 : 5;
            if (prog)
            {
                if (s.weaponPlus > 0 && nextW <= 0) return int.MaxValue;
                return cost;
            }
            return nextW > 0 ? cost : int.MaxValue;
        }

        public static bool TryUpgradeWeapon(ref RunSt s, bool free, ArrayView<int> RT)
        {
            int cost = WeaponUpgradeCost(ref s, RT);
            if (cost == int.MaxValue) return false;
            if (!free && s.weaponMaterials < cost) return false;
            int prev = s.equippedWeaponId;
            int io = RT[RTI.O_Items] + prev * RTI.ItemStride;
            bool prog = (RT[io + RTI.IF_Flags] & RTI.FlagProgWpn) != 0;
            int nextW = RT[io + RTI.IF_NextWpn];
            if (prog)
            {
                if (s.weaponPlus == 0) s.weaponPlus = 1;
                else
                {
                    if (nextW <= 0) return false;
                    s.equippedWeaponId = nextW;
                    s.weaponPlus = 0;
                }
            }
            else
            {
                if (nextW <= 0) return false;
                s.equippedWeaponId = nextW;
            }
            if (!free) s.weaponMaterials -= cost;
            if (prev != s.equippedWeaponId) KeepOnlyEquippedWeapon(ref s, RT);
            if (RunStOps.Owns(ref s, RT[RTI.ID_HeavenlyCraft])) s.heavenlyCraftUpgrades++;
            return true;
        }

        public static void RestUpgrade(ref RunSt s, ArrayView<int> RT)
        {
            if (s.phase != RunPhase.RestStop) return;
            int wcost = WeaponUpgradeCost(ref s, RT);
            if (wcost == int.MaxValue || s.weaponMaterials < wcost) { RestHeal(ref s, RT); return; }
            for (int k = 0; k < 2; k++)
            {
                int wc = WeaponUpgradeCost(ref s, RT);
                if (wc == int.MaxValue || s.weaponMaterials < wc || !TryUpgradeWeapon(ref s, false, RT)) break;
            }
            s.phase = RunPhase.MapNavigation;
        }

        public static int TerminalUpgradeCost(ref RunSt s) => 4 + 2 * s.terminalUpgrades;

        public static bool RestUpgradeTerminal(ref RunSt s, int deckIndex, ArrayView<int> RT)
        {
            if (s.phase != RunPhase.RestStop || deckIndex < 0 || deckIndex >= s.deckCount) return false;
            int tid = RunStOps.GetDeck(ref s, deckIndex);
            int to = RT[RTI.O_Terms] + tid * RTI.TermStride;
            int cost = TerminalUpgradeCost(ref s);
            if ((RT[to + RTI.TF_Flags] & RTI.TFlagCanUp) == 0 || s.weaponMaterials < cost) return false;
            RunStOps.SetDeck(ref s, deckIndex, RT[to + RTI.TF_UpId]);
            s.weaponMaterials -= cost;
            s.terminalUpgrades++;
            s.phase = RunPhase.MapNavigation;
            return true;
        }

        public static bool CanRemoveTerminalAt(ref RunSt s, int deckIndex, ArrayView<int> RT)
        {
            if (s.deckCount <= RT[RTI.C_MinDeckSize] || deckIndex < 0 || deckIndex >= s.deckCount) return false;
            int tid = RunStOps.GetDeck(ref s, deckIndex);
            int to = RT[RTI.O_Terms] + tid * RTI.TermStride;
            if ((RT[to + RTI.TF_Flags] & RTI.TFlagAtk) == 0) return true;
            // 最後の攻撃端子は抜けない (KeepsLastAttack)
            for (int i = 0; i < s.deckCount; i++)
            {
                if (i == deckIndex) continue;
                int ot = RunStOps.GetDeck(ref s, i);
                if ((RT[RT[RTI.O_Terms] + ot * RTI.TermStride + RTI.TF_Flags] & RTI.TFlagAtk) != 0) return true;
            }
            return false;
        }

        public static bool RestRemoveTerminal(ref RunSt s, int deckIndex, ArrayView<int> RT)
        {
            if (s.phase != RunPhase.RestStop || !CanRemoveTerminalAt(ref s, deckIndex, RT)) return false;
            RunStOps.RemoveDeckAt(ref s, deckIndex);
            if (RunStOps.Owns(ref s, RT[RTI.ID_MacroReceipt])) s.receiptRemovals++;
            s.phase = RunPhase.MapNavigation;
            return true;
        }

        // ── 門の 3 工程・裂け目 (GameManager.Gate / GateBoons) ──
        static int GateKindOfAxisId(int axId) => axId <= 0 ? GameLoop.GateBoons.KindNeutral : axId;

        static void GateCountAxes(ref RunSt s, ArrayView<int> RT,
                                  out int c1, out int c2, out int c3, out int c4, out int c5, out int c6, out int c7, out int c8, out int c9,
                                  out bool ownsSword)
        {
            c1 = c2 = c3 = c4 = c5 = c6 = c7 = c8 = c9 = 0;
            ownsSword = false;
            int ib = RT[RTI.O_Items], swId = RT[RTI.ID_GoldenKingSword];
            for (int i = 0; i < s.nfx; i++)
            {
                int id = RunStOps.GetFx(ref s, i);
                if (id <= 0) continue;
                if (id == swId) ownsSword = true;
                int ax = RT[ib + id * RTI.ItemStride + RTI.IF_Axis];
                if (ax == 1) c1++; else if (ax == 2) c2++; else if (ax == 3) c3++; else if (ax == 4) c4++;
                else if (ax == 5) c5++; else if (ax == 6) c6++; else if (ax == 7) c7++; else if (ax == 8) c8++;
                else if (ax == 9) c9++;
            }
        }

        public static void OfferGateBlood(ref RunSt s, bool accept)
        {
            if (s.phase != RunPhase.GateRitual) return;
            int demand = GameLoop.GateBoons.CalcBloodDemand(s.pmax);
            bool canPay = accept && s.lastStandActive == 0 && s.pmax - demand >= 1;
            if (canPay)
            {
                int atkAdd = GameLoop.GateBoons.CalcBloodAtkBonus(demand);
                s.pmax -= demand;
                if (s.php > s.pmax) s.php = s.pmax;
                s.gateBoon = GameLoop.GateBoons.WithBlood(s.gateBoon, atkAdd);
            }
        }

        public static void OfferGateRelicAt(ref RunSt s, int ownedIndex, ArrayView<int> RT)
        {
            if (s.phase != RunPhase.GateRitual) return;
            if (ownedIndex < 0 || s.lastStandActive != 0 || ownedIndex >= s.nfx) return;
            int id = RunStOps.GetFx(ref s, ownedIndex);
            int ib = RT[RTI.O_Items];
            int fl = id > 0 ? RT[ib + id * RTI.ItemStride + RTI.IF_Flags] : 0;
            if (id <= 0 || id == s.equippedWeaponId || (fl & RTI.FlagGate) == 0) return;
            int rk = GateKindOfAxisId(RT[ib + id * RTI.ItemStride + RTI.IF_Axis]);
            int rt = RT[ib + id * RTI.ItemStride + RTI.IF_Rarity];
            RemovePassiveAt(ref s, ownedIndex);
            s.gateBoon = GameLoop.GateBoons.WithRelic(s.gateBoon, rk, rt);
        }

        public static void OfferGateTransfer(ref RunSt s, bool accept)
        {
            if (s.phase != RunPhase.GateRitual) return;
            if (accept && s.lastStandActive == 0 && s.coins >= GameLoop.GateBoons.TransferMinGold)
            {
                int paid = s.coins;
                int sh = GameLoop.GateBoons.CalcTransferShield(paid);
                int ch = GameLoop.GateBoons.CalcTransferCharge(paid);
                s.coins = 0;
                s.coinsSpent += paid;
                s.gateBoon = GameLoop.GateBoons.WithTransfer(s.gateBoon, sh, ch);
            }
        }

        public static bool BotDecideGateBlood(ref RunSt s, ArrayView<int> RT)
        {
            GateCountAxes(ref s, RT, out int c1, out int c2, out int c3, out int c4, out int c5, out int c6, out int c7, out int c8, out _, out _);
            return GameLoop.GateBoons.BotShouldPayBlood(s.php, s.pmax, s.lastStandActive, c1, c2, c3, c4, c5, c6, c7, c8);
        }

        /// <summary>Super BOT の〈門〉血の代償判断 (AutoRunner.SuperDecideGateBlood の写し): 支払い後 HP 48 以上なら払う (dotTank 拒否なし)。
        /// GateUltra は学習済み事前知識互換のため旧 BotDecideGateBlood を維持する。</summary>
        public static bool SuperDecideGateBlood(ref RunSt s)
        {
            if (s.lastStandActive != 0) return false;
            int demand = GameLoop.GateBoons.CalcBloodDemand(s.pmax);
            int afterMax = s.pmax - demand;
            if (afterMax < 1) return false;
            int afterHp = s.php < afterMax ? s.php : afterMax;
            return afterHp >= 48;
        }

        public static int BotDecideGateRelicIndex(ref RunSt s, ArrayView<int> RT)
        {
            if (s.lastStandActive != 0 || s.nfx <= 0) return -1;
            GateCountAxes(ref s, RT, out int c1, out int c2, out int c3, out int c4, out int c5, out int c6, out int c7, out int c8, out int c9, out bool ownsSword);
            int flawPen = GameLoop.GateBoons.BotIgnitionFlawPenalty(c1, c2, c3, c6, c8);
            int bestIdx = -1, bestScore = -flawPen;
            int ib = RT[RTI.O_Items], luckyId = RT[RTI.ID_LuckyCoin];
            for (int i = 0; i < s.nfx; i++)
            {
                int id = RunStOps.GetFx(ref s, i);
                if (id <= 0 || id == s.equippedWeaponId) continue;
                int o = ib + id * RTI.ItemStride;
                int fl = RT[o + RTI.IF_Flags];
                if ((fl & RTI.FlagGate) == 0) continue;
                int rk = GateKindOfAxisId(RT[o + RTI.IF_Axis]);
                int rt = RT[o + RTI.IF_Rarity];
                bool dead = (fl & RTI.FlagDeadVesca) != 0;
                bool luckyNoSword = (id == luckyId && !ownsSword);
                int before = rk == 1 ? c1 : rk == 2 ? c2 : rk == 3 ? c3 : rk == 4 ? c4
                           : rk == 5 ? c5 : rk == 6 ? c6 : rk == 7 ? c7 : rk == 8 ? c8 : rk == 9 ? c9 : 0;
                int sc = GameLoop.GateBoons.BotScoreRelicCandidate(rk, rt, dead, luckyNoSword, before);
                if (sc > bestScore) { bestScore = sc; bestIdx = i; }
            }
            return bestIdx;
        }

        public static bool BotDecideGateTransfer(ref RunSt s, ArrayView<int> RT)
        {
            GateCountAxes(ref s, RT, out _, out _, out _, out _, out _, out _, out _, out _, out _, out bool ownsSword);
            return GameLoop.GateBoons.BotShouldPayTransfer(s.coins, s.lastStandActive, ownsSword);
        }

        public static void CompleteGateRitual(ref RunSt s)
        {
            if (s.phase != RunPhase.GateRitual) return;
            s.phase = RunPhase.MapNavigation;
        }

        public static void ChooseRiftFate(ref RunSt s, bool leaveOpen)
        {
            if (s.phase != RunPhase.RiftChoice) return;
            s.riftLeftOpen = leaveOpen ? 1 : 0;
            s.isRunActive = 0;
            s.phase = RunPhase.RunClear;
        }

        // ── 戦闘勝利金計算 (戦果の天秤 SpoilsScale 込み) ──
        public static int SpoilsScaleApply(ref RunSt s, int coins, bool strong, ArrayView<int> RT)
        {
            if (!RunStOps.Owns(ref s, RT[RTI.ID_GoldScale])) return coins;
            int c = coins > 0 ? coins : 0;
            return (c * (100 + ItemSystem.PassiveSkills.Effects.SpoilsScale.Pct) + 99) / 100 + (strong ? ItemSystem.PassiveSkills.Effects.SpoilsScale.StrongBonus : 0);
        }

        public static int CoinDishApply(ref RunSt s, int gold, ArrayView<int> RT)
        {
            if (gold <= 0 || !RunStOps.Owns(ref s, RT[RTI.ID_GoldCoinDish])) return gold;
            return (gold * 200 + 99) / 100;
        }
    }
}
