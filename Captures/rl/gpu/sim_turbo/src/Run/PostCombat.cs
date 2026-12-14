// 段取り 5 (流れ F・担当 post): 戦闘の後 (GameManager.HandleCombatEnd → ConfirmBattleResult → 報酬 (AutoRunner の Reward の Step) → ConfirmReward
// → ReturnToMapOrClearFloor (ボスなら HandleFloorClear)) の GPU 版。 入口は PostCombat.Step (局面ごとに 1 回・すべてインライン)。
//   phase == Combat (戦闘のカーネルが終わった所) で co (戦闘の結果)・cx (場の情報) を読み、 BattleResult → Reward → MapNavigation / FloorClear / RiftChoice / RunClear / GameOver と進む。
//   移していない枝は見張りで止める (戻り値 > 0 = 止まった理由・s.post.stop にも残す)。 本物の定数は PostTables.Build が起動時にリフレクションで読む (PC)。
//   不安定化 (嵐) の点は s.post.instPts に溜めるだけ (地図への反映は取りまとめ役)・地図の動き (逃げた・追跡者・使い魔) は s.post.mapAct・着いた点の起動は s.post.flushArrival の合図だけ。
using System;
using System.Collections.Generic;
using System.Reflection;
using ILGPU;
using GameLoop;

namespace GpuSim
{
    /// <summary>戦闘の後の局面をまたぐ状態 (RunSt.post)。</summary>
    public struct PostSt
    {
        public int ctx, nodeType, effType, enemyId, encMulBits;   // 場の情報 (PostCtx の写し)
        public int won, fled, turns, hpRem;                // LastCombatResult
        public int boon;                                   // LastBattleBoon (0 None・1 Toil・2 Insight)
        public int nOffers, offerIdx;                      // pendingRewardChoices / rewardChoiceIndex
        public ulong of0, of1, of2, of3;                   // 提示 (16 bit × 3 = 品の id・上 16 bit = 数)
        public int instPts;                                // 不安定化 (地図へは取りまとめ役が足す)
        public int mapAct;                                 // 地図への合図 (取りまとめ役が回す): PostCombat.M*
        public int flushArrival;                           // 1 = 地図へ戻った後に FlushPendingArrival (着いた点の起動) を回す
        public int stop;                                   // 見張りで止まった理由 (PostCombat.S*)
    }

    /// <summary>戦闘の結果 (担当 cmb の CombatOut と同じ形: CombatSystem.CombatResult の欄)。</summary>
    public struct PostCombatOut
    {
        public int won, fled, turns, php, ehp, emax, dealt, taken, heal, shield, hp0, elite, death;
    }

    /// <summary>戦闘の場の情報 (地図と戦闘の始まりが持つ物・取りまとめ役が埋める)。</summary>
    public struct PostCtx
    {
        public int ctx;          // PostCombat.C* のビット
        public int nodeType;     // MapNode.type (TileType・点が無ければ -1)
        public int effType;      // MapNode.EffectiveType
        public int encMulBits;   // GameManager.CurrentEncounterRewardMultiplier (float の bits)
        public int enemyId;      // 敵の番号 (lastBossId 用・比べない)
    }

    /// <summary>PC (戦闘の後の定数の表) の並び。</summary>
    public static class PCI
    {
        public const int PlunderPct = 0, ElitePassPct = 1, BossGold = 2, EliteGoldPct = 3, EliteDropRate = 4, NormalDropRate = 5, GoldScale = 6,
            EliteRewardMul = 7, FarmGold = 8, ToilMode = 9, FleeProv = 10, Rapier = 11, Torch = 12, Fleuret = 13, Conv = 14, Resolve = 15, Truth = 16,
            ToilIdx = 17, InsightIdx = 18, SkipCashPct = 19, FarmFloor = 20, TermBossLast = 21, Vane = 22, Tent = 23, FleetCharm = 24,
            InstTake = 25, InstKill = 26, InstWin = 27, NormalClear = 28, MaxFloor = 29, TentActions = 30, Vault = 31, VaneGold = 56, VaneCalm = 57, PursuerSupply = 58, PursuerSupplyHunter = 59,
            CoinMul = 32, PostDmg = 44, N = 64;   // CoinMul・PostDmg は深さ 0..8 (float bits / int)
    }

    public static class PostTables
    {
        public static int[] PC;
        const BindingFlags PS = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        static int FB(float f) => BitConverter.SingleToInt32Bits(f);
        static int Id(string n) => RunTables.ItemIdByName.TryGetValue(n, out int v) ? v : throw new Exception("PostTables: 品が表に無い: " + n);

        /// <summary>RunTables.Build・整備盤 (ApplyLoadout) の後に呼ぶ。 移していない設定は止める。</summary>
        public static void Build()
        {
            var c = new int[PCI.N];
            var mba = typeof(MetaProgression.MetaBuffApplicator);
            float plunder = MetaProgression.MetaBuffApplicator.GetPlunderPassiveDropPct();
            float elitePass = MetaProgression.MetaBuffApplicator.GetElitePassiveDropPct();
            c[PCI.PlunderPct] = FB(plunder); c[PCI.ElitePassPct] = FB(elitePass);
            if (plunder > 0f || elitePass > 0f) throw new Exception($"PostTables: 強奪 / 剛胆の戦利品 ({plunder}/{elitePass}%) は移していない (PickPassiveItemForBossExtra)");
            c[PCI.BossGold] = MetaProgression.MetaBuffApplicator.GetBossGoldBonus();
            c[PCI.EliteGoldPct] = FB(MetaProgression.MetaBuffApplicator.GetEliteGoldPct());
            c[PCI.EliteDropRate] = FB(CombatRewards.EliteDropRate); c[PCI.NormalDropRate] = FB(CombatRewards.NormalDropRate);
            c[PCI.GoldScale] = CombatRewards.GoldScale; c[PCI.EliteRewardMul] = FB(CombatRewards.EliteRewardMul);
            c[PCI.FarmGold] = FloorManager.FarmBattleGold;
            c[PCI.ToilMode] = (int)GameHooks.ToilMode;
            c[PCI.FleeProv] = MapSystem.FreeMove.FreeMapParams.FleeProvision;
            c[PCI.Rapier] = Id(ItemIds.ChevalierRapier); c[PCI.Torch] = Id(ItemSystem.PassiveItems.TorchRevival.TorchId); c[PCI.Fleuret] = Id(SwordDanceSet.FleuretBallet);
            c[PCI.Conv] = Id(ConvictionSystem.IdConviction); c[PCI.Resolve] = Id(ConvictionSystem.IdResolve); c[PCI.Truth] = Id(ConvictionSystem.IdTruth);
            c[PCI.ToilIdx] = RunTables.DebuffIdByName[EventSystem.TimedEffects.BattleBoonRule.ToilName];
            c[PCI.InsightIdx] = RunTables.BuffIdByName[EventSystem.TimedEffects.BattleBoonRule.InsightName];
            c[PCI.SkipCashPct] = MetaProgression.MetaBuffApplicator.GetSkipCashPct();
            c[PCI.FarmFloor] = MapSystem.FreeMove.FloorPlan.FarmFloor;
            c[PCI.TermBossLast] = GameManager.TerminalBossRewardLastFloor;
            c[PCI.Vane] = Id(ItemIds.MacroVane); c[PCI.Tent] = Id(ItemIds.MacroTent); c[PCI.FleetCharm] = Id(ItemIds.NavFleetCharm);
            c[PCI.InstTake] = MapSystem.FreeMove.FreeMapParams.InstabilityTake; c[PCI.InstKill] = MapSystem.FreeMove.FreeMapParams.InstabilityKill; c[PCI.InstWin] = MapSystem.FreeMove.FreeMapParams.InstabilityWin;
            var rs = new RunState(); c[PCI.NormalClear] = rs.normalClearFloor; c[PCI.MaxFloor] = rs.maxFloor;
            c[PCI.TentActions] = GameManager.TentActions; c[PCI.VaneGold] = GameManager.VaneGold; c[PCI.VaneCalm] = GameManager.VaneCalm;
            c[PCI.PursuerSupply] = MapSystem.FreeMove.FreeMapParams.RewardPursuer;
            c[PCI.PursuerSupplyHunter] = (int)Math.Ceiling(MapSystem.FreeMove.FreeMapParams.RewardPursuer * NavItems.HunterSupplyMul);
            if (GameHooks.PursuerNoReward || GameHooks.PursuerSupplyOverride >= 0) throw new Exception("PostTables: 追跡者の報酬の測定の口は移していない");
            c[PCI.Vault] = MetaProgression.MetaBuffApplicator.IsVaultBankUnlocked() ? 1 : 0;
            for (int d = 0; d <= 8; d++)
            {
                var m = MapSystem.FloorModifierDatabase.Get(d);
                c[PCI.CoinMul + d] = FB(m != null ? m.coinRewardMultiplier : 1f);
                c[PCI.PostDmg + d] = m != null ? m.postCombatDamage : 0;
            }
            PC = c;
            // 写した前提の見張り
            if (c[PCI.Vault] != 0) throw new Exception("PostTables: 金庫 r10 (VaultBank) は移していない");
            if ((bool)(typeof(GameManager).GetField("GrantBladeDanceOnFloor5Clear", PS)?.GetValue(null) ?? false)) throw new Exception("PostTables: GrantBladeDanceOnFloor5Clear は移していない");
            if (GameLoop.Loadout.HumanPlaying) throw new Exception("PostTables: HumanPlaying");
            if (ItemIds.QualificationItems.Count != 3) throw new Exception("PostTables: 資格の品が 3 つでない");
            // 時限効果: 通常の戦闘の勝ちで減るのは〈徒労〉〈開眼〉だけ
            var reg = typeof(EventSystem.TimedEffects.TimedEffectRegistry);
            reg.GetMethod("EnsureInitialized", PS)?.Invoke(null, null);
            foreach (var n in RunTables.BuffIdByName.Keys) CheckTimed(n);
            foreach (var n in RunTables.DebuffIdByName.Keys) CheckTimed(n);
            // 見送りの額はラン単位 (Chal.ApplySkipGold) で計算するため起動時ガード不要
            if (MetaProgression.MetaDebuffApplicator.ApplySkipGold(0) != 0) throw new Exception("PostTables: ApplySkipGold(0)");
        }

        static void CheckTimed(string id)
        {
            var e = EventSystem.TimedEffects.TimedEffectRegistry.Get(id);
            bool boonId = id == EventSystem.TimedEffects.BattleBoonRule.ToilName || id == EventSystem.TimedEffects.BattleBoonRule.InsightName;
            if (boonId && (e == null || e.Trigger != EventSystem.TimedEffects.TimedEffectTrigger.NormalBattleWon)) throw new Exception("PostTables: 〈徒労〉〈開眼〉が通常の戦闘の勝ちで減らない: " + id);
            if (e == null || e.Trigger != EventSystem.TimedEffects.TimedEffectTrigger.NormalBattleWon) return;
            if (id != EventSystem.TimedEffects.BattleBoonRule.ToilName && id != EventSystem.TimedEffects.BattleBoonRule.InsightName)
                throw new Exception("PostTables: 通常の戦闘の勝ちで働く時限効果が〈徒労〉〈開眼〉以外にある: " + id);
        }
    }

    public static class PostCombat
    {
        // 場の情報のビット
        public const int CNode = 1, CEvent = 2, CFalseMerchant = 4, CPursuer = 8, CFamiliar = 16, CRobbery = 32, CInstMode = 64,
            CAshKing = 128, CHidden5 = 256, CLayer7 = 512, CRunSpec = 1024, CPendTerm = 2048, CInStorm = 4096, CL7Lose = 8192, CVaneStorm = 16384;
        // 地図への合図 (s.post.mapAct)
        public const int MFleeToPrevious = 1, MBodyWon = 2, MBodyFled = 3, MFamiliarWon = 4, MFamiliarFled = 5;
        // 止まった理由
        public const int SRobbery = 1, SFalseMerchant = 2, SMapEnc = 3, SEventWin = 4, SRunSpec = 5, SCursedDie = 6, SVane = 7, SNormalDrop = 8,
            SOffers = 9, STermN = 10, SPendTerm = 11, SBossGold = 12, SNoNode = 13, SFleeMapEnc = 14, SRevivalMapEnc = 15, SPhase = 16;
        public const int NStops = 17;
        public static readonly string[] StopNames = { "-", "強盗", "偽の商人", "追跡者/使い魔", "イベントの戦闘の勝ち", "ラン指定", "呪物の賽", "風見鶏", "通常戦のドロップ",
            "提示が 4 を超える", "端子の提示が 4 枚を超える", "預かりの端子の提示", "ボスの勝利金 (整備盤)", "点が無い", "追跡者/使い魔から逃げた", "追跡者/使い魔で救済", "局面" };

        const int TileBattle = (int)MapSystem.TileType.Battle, TileElite = (int)MapSystem.TileType.EliteBattle, TileBoss = (int)MapSystem.TileType.Boss;
        const int RarGold = (int)ItemSystem.ItemRarity.GOLD;

        static float F(ArrayView<int> PC, int i) => Interop.IntAsFloat((uint)PC[i]);

        static int Stop(ref RunSt s, int why) { s.post.stop = why; return why; }

        static int OfferGet(ulong o, int i) => (int)((o >> (i * 16)) & 0xFFFFUL);
        static int OfferCount(ulong o) => (int)(o >> 48);

        static ulong OfferAtIdx(ref PostSt p, int k)
        {
            ulong v = p.of0;
            if (k == 1) v = p.of1;
            else if (k == 2) v = p.of2;
            else if (k == 3) v = p.of3;
            return v;
        }

        static void Clr512(ref BitSet512 b, int id)
        {
            ulong m = ~(1UL << (id & 63));
            switch (id >> 6)
            {
                case 0: b.w0 &= m; break; case 1: b.w1 &= m; break; case 2: b.w2 &= m; break; case 3: b.w3 &= m; break;
                case 4: b.w4 &= m; break; case 5: b.w5 &= m; break; case 6: b.w6 &= m; break; default: b.w7 &= m; break;
            }
        }

        static int Rar(int id, ArrayView<int> RT) => RT[RT[RTI.O_Items] + id * RTI.ItemStride + RTI.IF_Rarity];
        static bool IsPassiveItem(int id, ArrayView<int> RT) => id > 0 && RT[RT[RTI.O_Items] + id * RTI.ItemStride + RTI.IF_Cat] == 0;

        // ── GoldIncome.Gain (挑戦デバフの収入減は難易度 0 で無い) ──
        static int Gain(ref RunSt s, int amount) { if (amount <= 0) return 0; s.coins += amount; return amount; }

        static void Supply(ref RunSt s, int amount)
        {
            if (amount <= 0 || s.crownProvisionLocked != 0) return;
            int v = s.provision + amount;
            s.provision = v < s.provisionCap ? v : s.provisionCap;
        }

        // ── 不安定化 (GameManager.AddInstability + TentCut・地図は取りまとめ役) ──
        //   mb >= 0: 地図 (ML の mb 番目・s.map) へ直接足す / mb < 0: s.post.instPts に溜めるだけ (区切りの突き合わせ・地図は比べない)
        static void AddInst(ref RunSt s, int pts, bool take, ArrayView<int> RT, ArrayView<int> PC, ArrayView<int> ML, int mb)
        {
            if ((s.post.ctx & CInstMode) == 0) return;
            int cut = 0;
            if (take && pts > 0 && RunStOps.Owns(ref s, PC[PCI.Tent]))
            {
                if (s.tentDepth != s.depth) { s.tentDepth = s.depth; s.tentUses = 0; }
                if (s.tentUses < PC[PCI.TentActions]) { s.tentUses++; cut = pts - pts / 2; }
            }
            if (mb >= 0) FreeMapGpu.AddInstability(ML, mb, ref s.map, pts - cut);
            else s.post.instPts += pts - cut;
        }

        /// <summary>AddBattleWinInstability: 勝ちの分 → 〈嵐読みの風見鶏〉(嵐の中の点ならゴールド +8・不安定 −3)。</summary>
        static void WinInstability(ref RunSt s, int pts, ArrayView<int> RT, ArrayView<int> PC, ArrayView<int> ML, int mb)
        {
            int i0 = s.map.instability;   // [F-run]
            AddInst(ref s, pts, true, RT, PC, ML, mb);
            if (mb >= 0) Drv.NoteWinInst(ref s, pts, s.map.instability - i0, PC[PCI.InstWin]);   // [F-run] 理由ごとの通算 (StormEscalationPerFight)
            if ((s.post.ctx & CInstMode) != 0 && RunStOps.Owns(ref s, PC[PCI.Vane]))
            {
                bool inStorm = (s.post.ctx & CVaneStorm) != 0;
                if (mb >= 0) inStorm = FreeMapGpu.InStormNow(ML, mb, ref s.map, s.map.me);
                if (inStorm) { Gain(ref s, PC[PCI.VaneGold]); AddInst(ref s, -PC[PCI.VaneCalm], false, RT, PC, ML, mb); }
            }
        }

        /// <summary>PickPassiveItemForBossExtra(wantRare: false) (追跡者の報酬)。 呪物の賽は呼ぶ側で止める。</summary>
        static int PickBonusPassive(ref RunSt s, ArrayView<int> RT, ArrayView<ulong> RK)
        {
            int nItems = RT[RTI.N_Items], ib = RT[RTI.O_Items];
            BitSet512 pool = default;
            for (int id = 1; id <= nItems; id++)
            {
                int o = ib + id * RTI.ItemStride;
                if (RT[o + RTI.IF_Cat] != 0 || (RT[o + RTI.IF_Flags] & RTI.FlagAllowed) == 0) continue;
                if (RunStOps.Owns(ref s, id) || RunStOps.HasSeen(ref s, id)) continue;
                BitSet512.Set(ref pool, id);
            }
            if (!BitSet512.Any(ref pool)) return 0;
            BitSet512 nar = LootPool.AxisNarrow(ref s, pool, GpuSim.RK.BonusAxisCat, GpuSim.RK.BonusAxisAx, 0, false, RT, RK);
            int id2 = LootPool.RarityPick(ref s, nar, -1, 0f, RT, RK);
            BitSet512 none = default;
            return CurseGpu.Maybe(ref s, id2, ref pool, CurseGpu.LegChance(ref pool, -1, 0f, RT), ref none, CurseGpu.KBonus, RT, RK);   // [F-run] 〈呪物の賽〉(GameManager.Rewards.cs:497)
        }

        static void AddRelicInst(ref RunSt s, int id, ArrayView<int> RT, ArrayView<int> PC, ArrayView<int> ML, int mb)
        {
            if (id == PC[PCI.Conv] || id == PC[PCI.Resolve] || id == PC[PCI.Truth]) return;
            if (IsPassiveItem(id, RT)) AddInst(ref s, PC[PCI.InstTake], true, RT, PC, ML, mb);
        }

        // ── 確信 (ConvictionSystem) ──
        static int FindConviction(ref RunSt s, ArrayView<int> PC)
        {
            for (int i = 0; i < s.nfx; i++)
            {
                int id = RunStOps.GetFx(ref s, i);
                if (id == PC[PCI.Conv] || id == PC[PCI.Resolve] || id == PC[PCI.Truth]) return i;
            }
            return -1;
        }

        static void ReplaceFxAt(ref RunSt s, int idx, int newId)
        {
            int old = RunStOps.GetFx(ref s, idx);
            if (old == newId) return;
            RunStOps.SetFx(ref s, idx, newId);
            bool still = false;
            for (int i = 0; i < s.nfx; i++) if (RunStOps.GetFx(ref s, i) == old) still = true;
            if (!still) RunStOps.SetOwn(ref s, old, false);
            RunStOps.SetOwn(ref s, newId, true);
        }

        static void OnEliteDefeated(ref RunSt s, ArrayView<int> PC)
        {
            if (s.convictionStage < 1) return;
            s.convictionStage++;
            int idx = FindConviction(ref s, PC);
            if (idx < 0) return;
            int nid = PC[PCI.Conv];
            if (s.layer6Unlocked != 0) nid = PC[PCI.Resolve];
            if (s.layer7Unlocked != 0) nid = PC[PCI.Truth];
            ReplaceFxAt(ref s, idx, nid);
        }

        static void PromoteForLayer6(ref RunSt s, ArrayView<int> RT, ArrayView<int> PC)
        {
            int idx = FindConviction(ref s, PC);
            if (s.convictionStage <= 0 && idx < 0) return;
            s.layer6Unlocked = 1;
            if (s.convictionStage < 2) s.convictionStage = 2;
            if (idx >= 0) ReplaceFxAt(ref s, idx, PC[PCI.Resolve]);
            else RunFlow.AddPassive(ref s, PC[PCI.Resolve], RT);
        }

        static bool HasResolveOrBetter(ref RunSt s, ArrayView<int> PC)
            => s.layer6Unlocked != 0 || RunStOps.Owns(ref s, PC[PCI.Resolve]) || RunStOps.Owns(ref s, PC[PCI.Truth]);
        static bool HasTruth(ref RunSt s, ArrayView<int> PC) => s.layer7Unlocked != 0 || RunStOps.Owns(ref s, PC[PCI.Truth]);

        static void EndRun(ref RunSt s) { s.isRunActive = 0; }

        // ── FloorManager.CalculateRewardCoins (勝った時だけ呼ぶ) ──
        static int RewardCoins(int depth, float encMul, ArrayView<int> PC)
        {
            int b = FX.Ceil(FX.Div((float)(7 + depth / 2), 5f));
            if (b < 1) b = 1;
            b *= PC[PCI.GoldScale];
            if (depth == PC[PCI.FarmFloor]) b = PC[PCI.FarmGold];
            if (depth >= 0 && depth <= 8)
            {
                float m = F(PC, PCI.CoinMul + depth);
                float dm = FX.Sub(m, 1f); if (dm < 0f) dm = -dm;
                if (dm > 0.001f) { b = FX.Ceil(FX.Mul((float)b, m)); if (b < 1) b = 1; }
            }
            float de = FX.Sub(encMul, 1f); if (de < 0f) de = -de;
            if (de > 0.001f) { b = FX.Ceil(FX.Mul((float)b, encMul)); if (b < 1) b = 1; }
            return b;
        }

        static int ApplyRoleGold(ref RunSt s, int coins)
        {
            if (s.roleGoldBonusPct <= 0) return coins;
            int r = FX.RoundEven(FX.Mul((float)coins, FX.Add(1f, FX.Div((float)s.roleGoldBonusPct, 100f))));
            s.roleGoldBonusPct = 0;
            return r;
        }

        // 〈徒労〉/〈開眼〉(BattleBoonRule) ── mode: 0 Stacks・1 LayerLong・2 UntilKing
        static int BoonScale(int boon, int amount, int mode)
        {
            if (boon == 1) { if (mode == 1) return amount; return 0; }
            if (boon == 2) return amount * 2;
            return amount;
        }

        // ── 見送り換金 (AxisPool.SkipGoldFor: 一番高いレア度の額・〈銭皿〉・整備盤の切り上げ) ──
        static int SkipGoldFor(ref RunSt s, ulong o, ArrayView<int> RT, ArrayView<int> PC)
        {
            int best = 0, n = OfferCount(o);
            for (int i = 0; i < n; i++)
            {
                int id = OfferGet(o, i);
                if (!IsPassiveItem(id, RT)) continue;
                int g = LootPool.SkipGold(Rar(id, RT));
                if (g > best) best = g;
            }
            int gold = RunFlow.CoinDishApply(ref s, best, RT);
            return Chal.ApplySkipGold(ref s, gold, PC[PCI.SkipCashPct]);
        }

        /// <summary>GameManager.PickRewardOffer (passiveOnly = true の形だけ)。 minRarity −1 = 縛りなし。 戻り値 = 提示 (OfferCount で数)。</summary>
        static ulong PickRewardOffer(ref RunSt s, int minRarity, int catKey, int axKey, int pickKey, ArrayView<int> RT, ArrayView<ulong> RK)
        {
            int nItems = RT[RTI.N_Items], ib = RT[RTI.O_Items];
            BitSet512 pool = default;
            for (int id = 1; id <= nItems; id++)
            {
                int o = ib + id * RTI.ItemStride;
                if (RT[o + RTI.IF_Cat] != 0 || (RT[o + RTI.IF_Flags] & RTI.FlagAllowed) == 0) continue;
                if (RunStOps.Owns(ref s, id) || RunStOps.HasSeen(ref s, id)) continue;
                BitSet512.Set(ref pool, id);
            }
            if (!BitSet512.Any(ref pool)) return 0UL;
            int minR = minRarity;
            if (s.nextLootMinRarity >= 0)
            {
                int loot = s.nextLootMinRarity; s.nextLootMinRarity = -1;
                if (minR < 0 || loot > minR) minR = loot;
            }
            int first = 0;
            if (minR >= 0) first = LootPool.RarityPick(ref s, pool, minR, 0f, RT, RK);
            if (first == 0) first = LootPool.RarityPick(ref s, pool, minRarity, 0f, RT, RK);
            if (first == 0) return 0UL;
            // AxisPool.Repick: 同じレア度の秘宝から軸を均して引き直す
            int rar = Rar(first, RT);
            BitSet512 same = default;
            for (int id = 1; id <= nItems; id++) if (BitSet512.Get(ref pool, id) && Rar(id, RT) == rar) BitSet512.Set(ref same, id);
            BitSet512 nar = LootPool.AxisNarrow(ref s, same, catKey, axKey, 0, false, RT, RK);
            int cnt = BitSet512.Count(ref nar, nItems);
            if (cnt == 0) return 0UL;
            first = BitSet512.Nth(ref nar, RunRng.Range(ref s.rng, RK, pickKey, 0, cnt), nItems);
            ulong offer = (ulong)(uint)first;
            int n = 1;
            // 相方: 同じレア度 (足りなければ minRarity 以上)
            int rar1 = Rar(first, RT);
            BitSet512 mates = default; int mc = 0;
            for (int id = 1; id <= nItems; id++) if (id != first && BitSet512.Get(ref pool, id) && Rar(id, RT) == rar1) { BitSet512.Set(ref mates, id); mc++; }
            if (mc < 2 && minRarity >= 0)
            {
                mates = default;
                for (int id = 1; id <= nItems; id++) if (id != first && BitSet512.Get(ref pool, id) && Rar(id, RT) >= minRarity) BitSet512.Set(ref mates, id);
            }
            while (n < 3 && BitSet512.Any(ref mates))
            {
                BitSet512 cand = LootPool.AxisNarrow(ref s, mates, catKey, axKey, 0, false, RT, RK);
                int c = BitSet512.Count(ref cand, nItems);
                if (c == 0) break;
                int p = BitSet512.Nth(ref cand, RunRng.Range(ref s.rng, RK, GpuSim.RK.GameManager8, 0, c), nItems);
                offer |= (ulong)(uint)p << (n * 16);
                n++;
                Clr512(ref mates, p);
            }
            // [F-run] 〈呪物の賽〉(GameManager.Rewards.cs:679・700-701): 出やすさは主候補を引いた時の縛り (minR)・同じ提示の品 (置き換えた後の並び) とは重ねない
            float legChance = CurseGpu.LegChance(ref pool, minR, 0f, RT);
            int ck = catKey == GpuSim.RK.RewardBossAxisCat ? CurseGpu.KRewardBoss : catKey == GpuSim.RK.RewardEliteAxisCat ? CurseGpu.KRewardElite : CurseGpu.KReward;
            for (int i = 0; i < n; i++)
            {
                BitSet512 ex = default;
                for (int j = 0; j < n; j++) BitSet512.Set(ref ex, OfferGet(offer, j));
                int nid = CurseGpu.Maybe(ref s, OfferGet(offer, i), ref pool, legChance, ref ex, ck, RT, RK);
                offer = (offer & ~(0xFFFFUL << (i * 16))) | ((ulong)(uint)(nid & 0xFFFF) << (i * 16));
            }
            return offer | ((ulong)(uint)n << 48);
        }

        /// <summary>GameManager.RollTerminalReward (= RollTerminals(rare == boss, 重み 1, "terminal.reward"))。 8 枚まで (8 bit × n)。</summary>
        static ulong RollTerminalReward(ref RunSt s, int n, bool boss, ArrayView<int> RT, ArrayView<ulong> RK, out int cnt)
        {
            int nTerms = RT[RTI.N_Terms], tb = RT[RTI.O_Terms];
            BitSet128 avail = default; int availCnt = 0;
            for (int tid = 0; tid < nTerms; tid++)
            {
                int fl = RT[tb + tid * RTI.TermStride + RTI.TF_Flags];
                if ((fl & (RTI.TFlagBasic | RTI.TFlagUpgraded | RTI.TFlagRetired)) != 0) continue;
                bool rare = (fl & RTI.TFlagRare) != 0;
                if (rare != boss) continue;
                if (!LootPool.AxisOpen(ref s, RT[tb + tid * RTI.TermStride + RTI.TF_Axis])) continue;
                BitSet128.Set(ref avail, tid); availCnt++;
            }
            ulong res = 0UL; cnt = 0;
            while (cnt < n && availCnt > 0)
            {
                float total = 0f;
                for (int tid = 0; tid < nTerms; tid++) if (BitSet128.Get(ref avail, tid)) total = FX.Add(total, TermW(ref s, tid, RT));
                float r = FX.Mul(RunRng.Value(ref s.rng, RK, GpuSim.RK.TerminalReward), total);
                int pick = -1, seen = 0;
                for (int tid = 0; tid < nTerms; tid++)
                {
                    if (!BitSet128.Get(ref avail, tid)) continue;
                    seen++;
                    if (seen >= availCnt) { pick = tid; break; }   // 最後の候補 (本物の k < w.Count - 1 で抜けない場合)
                    r = FX.Sub(r, TermW(ref s, tid, RT));
                    if (r < 0f) { pick = tid; break; }
                }
                res |= (ulong)(uint)(pick & 0xFF) << (cnt * 8);
                cnt++;
                BitSet128.Clear(ref avail, pick); availCnt--;
            }
            return res;
        }

        static float TermW(ref RunSt s, int tid, ArrayView<int> RT)
        {
            int ax = RT[RT[RTI.O_Terms] + tid * RTI.TermStride + RTI.TF_Axis];
            if (ax <= 0) return 1f;
            int d = LootPool.CountAxisOwned(ref s, ax, RT);
            if (d <= 0) return 0.3f;
            return FX.Add(1f, FX.Mul(0.5f, (float)d));
        }

        static int PushOffer(ref RunSt s, ulong o)
        {
            int k = s.post.nOffers;
            if (k >= 4) return Stop(ref s, SOffers);
            if (k == 0) s.post.of0 = o; else if (k == 1) s.post.of1 = o; else if (k == 2) s.post.of2 = o; else s.post.of3 = o;
            s.post.nOffers = k + 1;
            return 0;
        }

        /// <summary>局面ごとに 1 回呼ぶ。 phase == Combat の時だけ co・cx を読む。 戻り値 0 = 進んだ・> 0 = 見張りで止まった (S*)。
        /// ML / mb = 地図の表と番号 (mb &lt; 0 なら地図に触らず、 不安定化は s.post.instPts に溜め、 〈嵐読みの風見鶏〉の「嵐の中か」は cx.ctx の CVaneStorm を読む)。</summary>
        public static int Step(ref RunSt s, PostCombatOut co, PostCtx cx, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> PC, ArrayView<int> ML, int mb, UltraCtx u)
        {
            if (s.phase == RunPhase.Combat) return CombatEnd(ref s, co, cx, RT, RK, PC, u);
            if (s.phase == RunPhase.BattleResult) return ConfirmBattleResult(ref s, RT, RK, PC, ML, mb, u);
            if (s.phase == RunPhase.Reward) return RewardStep(ref s, RT, PT, PC, ML, mb, u);
            return Stop(ref s, SPhase);
        }

        // ── GameManager.HandleCombatEnd ──
        static int CombatEnd(ref RunSt s, PostCombatOut co, PostCtx cx, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PC, UltraCtx u)
        {
            s.post = default;
            s.post.ctx = cx.ctx; s.post.nodeType = cx.nodeType; s.post.effType = cx.effType; s.post.enemyId = cx.enemyId; s.post.encMulBits = cx.encMulBits;
            s.post.won = co.won; s.post.fled = co.fled; s.post.turns = co.turns; s.post.hpRem = co.php;
            int c = cx.ctx;
            if ((c & CRobbery) != 0) return Stop(ref s, SRobbery);
            if ((c & CFalseMerchant) != 0) return Stop(ref s, SFalseMerchant);
            if ((c & CRunSpec) != 0) return Stop(ref s, SRunSpec);
            if ((c & CNode) == 0) return Stop(ref s, SNoNode);
            bool mapEnc = (c & (CPursuer | CFamiliar)) != 0;
            bool nonTile = mapEnc || (c & (CEvent | CRobbery | CFalseMerchant)) != 0;   // P1-19: GameManager.IsNonTileCombat
            bool isBossNode = !nonTile && cx.nodeType == TileBoss;
            bool elite = !nonTile && cx.effType == TileElite;
            int mode = PC[PCI.ToilMode];

            // TakeNormalBattleBoon
            bool normal = !nonTile && !isBossNode && cx.effType == TileBattle;
            int toil = RunStOps.GetTimedDebuff(ref s, PC[PCI.ToilIdx]), ins = RunStOps.GetTimedBuff(ref s, PC[PCI.InsightIdx]);
            int boon = 0;
            if (co.won != 0 && co.fled == 0 && normal) { if (toil > 0) boon = 1; else if (ins > 0) boon = 2; }
            if (boon != 0)
            {
                int keepToil = mode == 0 ? 0 : toil;
                if (toil > 0) RunStOps.SetTimedDebuff(ref s, PC[PCI.ToilIdx], toil - 1);
                if (ins > 0) { RunStOps.SetTimedBuff(ref s, PC[PCI.InsightIdx], ins - 1); if (ins == 1) TbOrder.Free(ref s, PC[PCI.InsightIdx]); }   // [F-run] 列挙の枠 (gazeFirst)
                if (keepToil > 0) RunStOps.SetTimedDebuff(ref s, PC[PCI.ToilIdx], keepToil);
            }
            s.post.boon = boon;

            if (co.won != 0 && !nonTile)
            {
                s.battleSpiritWins++;
                int matBase = 0;
                if (isBossNode) matBase = 2;
                else if (elite) matBase = 1;
                if (matBase > 0) s.weaponMaterials += BoonScale(boon, matBase, mode);
                // 強奪・剛胆の戦利品: 整備盤の % が 0 の時だけ (PostTables.Build が見張る) ── 乱数も引かない
            }

            if (!nonTile && s.depth != PC[PCI.FarmFloor]) s.fightCount++;
            // RunState.ApplyBattleResult
            s.totalBattles++; s.totalTurns += co.turns; s.php = co.php;
            if (co.won != 0) s.totalWins++;

            // 端子の報酬 (OfferTerminalReward + BOT の ResolveTerminalReward・P1-19: 追跡者・使い魔・偽商人は非提示)
            if (co.won != 0 && s.php > 0 && !mapEnc && (c & CFalseMerchant) == 0)
            {
                bool boss = isBossNode;
                if (!(boss && s.currentFloor > PC[PCI.TermBossLast]))
                {
                    bool farm = s.depth == PC[PCI.FarmFloor];
                    int n = 2; if (boss || elite || farm) n = 3;
                    n += s.terminalExtraChoices;
                    if (RunStOps.Owns(ref s, RT[RTI.ID_MacroAppraisal])) n++;
                    s.terminalExtraChoices = 0;
                    if (n > 8) return Stop(ref s, STermN);
                    if ((c & CPendTerm) != 0) return Stop(ref s, SPendTerm);
                    ulong offers = RollTerminalReward(ref s, n, boss, RT, RK, out int cnt);
                    if (cnt > 0)
                    {
                        int pick = TermBot.ChooseReward(ref s, offers, cnt, RT, 0, u);
                        DiagGpu.RecordTermOffer(offers, cnt, (pick >= 0 && pick < cnt) ? pick : -1, false, u.Diag);
                        if (pick >= 0 && pick < cnt) RunStOps.PushDeck(ref s, (int)((offers >> (pick * 8)) & 0xFFUL));
                    }
                }
            }

            s.phase = RunPhase.BattleResult;
            // 層デバフ: 戦闘後の固定ダメージ
            int pd = 0; if (s.depth >= 0 && s.depth <= 8) pd = PC[PCI.PostDmg + s.depth];
            if (pd > 0 && s.php > 0) { int h = s.php - pd; s.php = h > 1 ? h : 1; }
            return 0;
        }

        // ── GameManager.ConfirmBattleResult ──
        static int ConfirmBattleResult(ref RunSt s, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PC, ArrayView<int> ML, int mb, UltraCtx u)
        {
            int c = s.post.ctx;
            bool mapEnc = (c & (CPursuer | CFamiliar)) != 0;
            bool isBossNode = s.post.nodeType == TileBoss;
            bool familiar = (c & CFamiliar) != 0, pursuer = (c & CPursuer) != 0;
            if (s.post.fled != 0 && s.php > 0)
            {
                // HandleFledBattle: PayFleeCost (使い魔・追跡者・通常の戦闘のどれも) → 地図の合図
                int p = s.provision - PC[PCI.FleeProv]; if (p < 0) p = 0;
                int g = s.coins / 2;
                if (RunStOps.Owns(ref s, PC[PCI.FleetCharm])) g = s.coins - s.coins / 4;
                s.provision = p; s.coins = g;
                if (familiar) { s.post.mapAct = MFamiliarFled; s.post.flushArrival = 1; }
                else if (pursuer) s.post.mapAct = MBodyFled;
                else s.post.mapAct = MFleeToPrevious;
                s.phase = RunPhase.MapNavigation;
                return 0;
            }
            if (s.post.won == 0 || s.php <= 0)
            {
                bool wasEventCombat = (c & CEvent) != 0;
                if (wasEventCombat) { s.ev.evCombat = 0; s.ev.currentEvId = -1; s.ev.postCh = -1; }
                bool isBossFight = !mapEnc && !wasEventCombat && isBossNode;
                // LastStand.TryConsumeRevival
                bool revived = false;
                if (!isBossFight && RunStOps.Owns(ref s, PC[PCI.Torch]))
                {
                    int ti = -1; for (int i = 0; i < s.nfx; i++) if (ti < 0 && RunStOps.GetFx(ref s, i) == PC[PCI.Torch]) ti = i;
                    RunFlow.RemovePassiveAt(ref s, ti);
                    s.php = s.pmax; revived = true;
                }
                else if (!isBossFight && RunStOps.Owns(ref s, PC[PCI.Fleuret]))
                {
                    int ti = -1; for (int i = 0; i < s.nfx; i++) if (ti < 0 && RunStOps.GetFx(ref s, i) == PC[PCI.Fleuret]) ti = i;
                    RunFlow.RemovePassiveAt(ref s, ti);
                    s.pmax = 1; s.php = 1; revived = true;
                }
                if (revived)
                {
                    // 使い魔: EndFamiliarFight(fled: false) / 追跡者: 逃げた扱い (代償なし)
                    if (familiar) { s.post.mapAct = MFamiliarWon; s.post.flushArrival = 1; }
                    else if (pursuer) s.post.mapAct = MBodyFled;
                    s.phase = RunPhase.MapNavigation;
                    return 0;
                }
                if (isBossFight && (c & CL7Lose) != 0) s.lostAtLayer7 = 1;
                EndRun(ref s);
                s.phase = RunPhase.GameOver;
                return 0;
            }
            if ((c & CEvent) != 0) return Stop(ref s, SEventWin);
            if (pursuer)
            {
                // HandlePursuerWon
                s.post.mapAct = MBodyWon;
                WinInstability(ref s, PC[PCI.InstKill], RT, PC, ML, mb);
                int sup = PC[PCI.PursuerSupply];   // 〈追っ手殺しの刃〉→〈狩人の誓約剣〉(2026-12-11 リワークで物資 ×1.5 撤去)
                Supply(ref s, sup);
                int pid = PickBonusPassive(ref s, RT, RK);
                if (pid > 0) { RunFlow.GainItem(ref s, pid, RT); DiagGpu.RecordItemDirect(u.Diag, pid); AddRelicInst(ref s, pid, RT, PC, ML, mb); }
                s.phase = RunPhase.MapNavigation; s.post.flushArrival = 1;
                return 0;
            }
            if (familiar)
            {
                // HandleFamiliarFightWon
                Supply(ref s, RT[RTI.C_RewardBattle]);
                WinInstability(ref s, PC[PCI.InstWin], RT, PC, ML, mb);
                s.post.mapAct = MFamiliarWon; s.phase = RunPhase.MapNavigation; s.post.flushArrival = 1;
                return 0;
            }

            if (isBossNode)
            {
                s.bossDefeated = 1;
                s.lastBossId = s.post.enemyId;
                if ((c & CAshKing) != 0 && PC[PCI.ToilMode] == 2) RunStOps.SetTimedDebuff(ref s, PC[PCI.ToilIdx], 0);
                if ((c & CHidden5) != 0)
                {
                    s.defeatedSaintGeorges = 1;
                    if (!RunStOps.Owns(ref s, PC[PCI.Rapier])) RunFlow.AddPassive(ref s, PC[PCI.Rapier], RT);
                }
                if (s.currentFloor != PC[PCI.FarmFloor] && (c & CLayer7) == 0)
                {
                    ulong o = PickRewardOffer(ref s, RarGold, GpuSim.RK.RewardBossAxisCat, GpuSim.RK.RewardBossAxisAx, GpuSim.RK.RewardBossAxisPick, RT, RK);
                    if (OfferCount(o) > 0) { int st = PushOffer(ref s, o); if (st != 0) return st; }
                }
                int rb = RewardCoins(s.depth, 1f, PC) * 2;
                rb = ApplyRoleGold(ref s, rb);
                rb = RunFlow.SpoilsScaleApply(ref s, rb, true, RT);
                Gain(ref s, rb + PC[PCI.BossGold]);
                Supply(ref s, RT[RTI.C_RewardBoss]);
                s.phase = RunPhase.Reward;
                return 0;
            }

            int mode = PC[PCI.ToilMode], boon = s.post.boon;
            bool eliteW = s.post.effType == TileElite;
            int coins = RewardCoins(s.depth, Interop.IntAsFloat((uint)s.post.encMulBits), PC);
            if (eliteW) coins = FX.RoundEven(FX.Mul((float)coins, F(PC, PCI.EliteRewardMul)));
            if (eliteW)
            {
                float vp = F(PC, PCI.EliteGoldPct);
                if (vp > 0f) coins = FX.RoundEven(FX.Mul((float)coins, FX.Add(1f, FX.Div(vp, 100f))));
            }
            coins = ApplyRoleGold(ref s, coins);
            coins = RunFlow.SpoilsScaleApply(ref s, coins, eliteW, RT);
            coins = BoonScale(boon, coins, mode);
            Gain(ref s, coins);
            // AddBattleWinInstability
            int ip = PC[PCI.InstWin]; if (eliteW) ip = PC[PCI.InstKill];
            WinInstability(ref s, ip, RT, PC, ML, mb);
            bool grantsProv = boon != 1 || mode == 1;
            if (grantsProv) { int sp = RT[RTI.C_RewardBattle]; if (eliteW) sp = RT[RTI.C_RewardElite]; Supply(ref s, sp); }
            if (eliteW) OnEliteDefeated(ref s, PC);
            float rate = F(PC, PCI.NormalDropRate); if (eliteW) rate = F(PC, PCI.EliteDropRate);
            int rolls = 1; if (boon == 2) rolls = 2;
            int drops = 0;
            for (int k = 0; k < rolls; k++) if (RunRng.Value(ref s.rng, RK, GpuSim.RK.GameManager1) < rate) drops++;
            if (boon == 1) drops = 0;
            if (drops > 0 && !eliteW) return Stop(ref s, SNormalDrop);
            for (int d = 0; d < drops; d++)
            {
                ulong o = PickRewardOffer(ref s, -1, GpuSim.RK.RewardEliteAxisCat, GpuSim.RK.RewardEliteAxisAx, GpuSim.RK.RewardEliteAxisPick, RT, RK);
                if (OfferCount(o) == 0) continue;
                int st = PushOffer(ref s, o); if (st != 0) return st;
            }
            s.phase = RunPhase.Reward;
            return 0;
        }

        // ── AutoRunner の Reward の Step (ResolveRewardChoice の繰り返し) → ConfirmReward → ReturnToMapOrClearFloor ──
        static int RewardStep(ref RunSt s, ArrayView<int> RT, ArrayView<int> PT, ArrayView<int> PC, ArrayView<int> ML, int mb, UltraCtx u)
        {
            while (s.post.offerIdx < s.post.nOffers)
            {
                ulong o = OfferAtIdx(ref s.post, s.post.offerIdx);
                int n = OfferCount(o);
                ulong o0 = o & 0xFFFFFFFFFFFFUL;
                int sg = SkipGoldFor(ref s, o, RT, PC);
                int pick = 0;
                if (sg > 0) pick = PassBot.ChooseOrSkip(ref s, o0, 0UL, n, RT, PT, sg, u);
                if (pick < 0 && sg > 0)
                {
                    DiagGpu.RecordPassiveOffer(ref s, o0, 0UL, n, -1, true, RT, u.Diag);
                    Gain(ref s, sg);
                }
                else
                {
                    int at = pick; if (at < 0) at = 0; if (at > n - 1) at = n - 1;
                    DiagGpu.RecordPassiveOffer(ref s, o0, 0UL, n, at, true, RT, u.Diag);
                    int id = OfferGet(o, at);
                    RunFlow.GainItem(ref s, id, RT);
                    AddRelicInst(ref s, id, RT, PC, ML, mb);
                }
                s.post.offerIdx++;
            }
            if (s.bossDefeated != 0) return FloorClear(ref s, RT, PC);
            s.phase = RunPhase.MapNavigation;
            return 0;
        }

        // ── GameManager.HandleFloorClear (金庫 r10 は PostTables が見張る) ──
        static int FloorClear(ref RunSt s, ArrayView<int> RT, ArrayView<int> PC)
        {
            bool alive = s.bossDefeated != 0 && s.php > 0;
            if (alive && s.depth >= PC[PCI.NormalClear] && s.depth == PC[PCI.NormalClear])
            {
                PromoteForLayer6(ref s, RT, PC);
                if (!HasResolveOrBetter(ref s, PC)) { EndRun(ref s); s.phase = RunPhase.RunClear; return 0; }
                s.phase = RunPhase.FloorClear;
                return 0;
            }
            if (alive && s.depth >= PC[PCI.MaxFloor]) { s.phase = RunPhase.RiftChoice; return 0; }
            if (s.depth == 6 && !HasTruth(ref s, PC)) { EndRun(ref s); s.phase = RunPhase.RunClear; return 0; }
            s.phase = RunPhase.FloorClear;
            return 0;
        }
    }
}
