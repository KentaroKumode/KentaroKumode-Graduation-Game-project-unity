// 段取り 5 (流れ F・担当 tile): 戦闘・店・イベント以外の部屋・ランの始まり・層の入り・点に着いた時の起動の GPU 版。 すべてインライン (ref RunSt を展開されない関数に渡さない)。
//   入口: RunStart.Begin (ラン番号から層 0 の航行まで)・FloorEntry.Enter (層の入り・地図の表 ML の番号を受ける)・
//         TileRoom.Step (宝箱・罠・休憩・交換・門・層の終わり・裂け目の局面で BOT の 1 手)・TileRoom.Arrive (点に着いた: ActivateArrival)。
//   戻り値 0 = 進んだ・HCombat/HShop/HEvent = 他の担当の部屋へ渡した (局面は Combat / ShopVisit / EventEncounter・s.tile.enc に点)・S* = 見張りで止まった (s.tile.stop)。
//   地図の生成は CPU で前もって作る (ML・(ラン番号, 深さ) だけで決まる)。 地図の上の動き (視界・不安定化・手番) は FreeMapGpu。
using ILGPU;
using MapSystem;
using MapSystem.FreeMove;

namespace GpuSim
{
    public static class TileRoom
    {
        // 渡した (他の担当の部屋へ)
        public const int HCombat = 100, HShop = 101, HEvent = 102, HPursuer = 103, HAshBase = 104;   // HAshBase = 深さ 6 のボスの前の〈灰に埋もれた基地〉(イベントの部屋・終わればボス戦)
        // 見張り
        public const int SPhase = 1, SCursedDie = 2, SDance = 3, SExchange = 4, SBossless = 5, SCrown = 6, SDepth8 = 7, SJunk = 8, SOffer = 9, SStartSkip = 10, SNoMap = 11;
        public const int NStops = 12;
        public static readonly string[] StopNames = { "-", "局面", "呪物の賽", "剣の舞の差し替え", "交換マス", "ボスなし層の終わり", "佯狂者の冠", "深さ 8", "秘宝の並びの消耗品が 16 を超える", "提示が 8 を超える", "開幕の秘宝の見送り", "地図が無い" };

        const int TOutpost = (int)TileType.Outpost, TBattle = (int)TileType.Battle, TElite = (int)TileType.EliteBattle, TRest = (int)TileType.Rest,
            TTreasure = (int)TileType.Treasure, TShop = (int)TileType.Shop, TEvent = (int)TileType.Event, TExchange = (int)TileType.Exchange,
            TBoss = (int)TileType.Boss, TGate = (int)TileType.Gate, TDepot = (int)TileType.SupplyDepot;
        const int FoeChase = (int)FoeMode.Chase;

        public static int Stop(ref RunSt s, int why) { s.tile.stop = why; return why; }
        static float Tf(ArrayView<int> TT, int i) => Interop.IntAsFloat((uint)TT[i]);
        static int Rar(int id, ArrayView<int> RT) => RT[RT[RTI.O_Items] + id * RTI.ItemStride + RTI.IF_Rarity];
        static int Cat(int id, ArrayView<int> RT) => RT[RT[RTI.O_Items] + id * RTI.ItemStride + RTI.IF_Cat];
        static int Gain(ref RunSt s, int amount) { if (amount <= 0) return 0; s.coins += amount; return amount; }

        // ── 航行の係数 (NavItems.PerksFor → FreeMapGpu.PackPerks) ──
        public static int PerksOf(ref RunSt s, ArrayView<int> RT, ArrayView<int> TT)
        {
            bool sketch = RunStOps.Owns(ref s, RT[RTI.ID_NavMapSketch]);
            bool mirror = RunStOps.Owns(ref s, RT[RTI.ID_NavMirrorCharm]), night = RunStOps.Owns(ref s, RT[RTI.ID_NavNightRing]);
            bool bird = RunStOps.Owns(ref s, RT[RTI.ID_NavBirdCompass]);
            const bool flag = false;   // 〈前哨の旗〉→〈先陣の軍旗〉(2026-12-11 リワーク済み)
            bool boots = RunStOps.Owns(ref s, RT[RTI.ID_NavOiledBoots]);
            int vision = TT[TTI.Vision]; if (night) vision = TT[TTI.NightVision];
            vision += TT[TTI.MetaVision];
            int famSee = TT[TTI.FamSee]; if (mirror) famSee = TT[TTI.MirrorFamSee];
            return FreeMapGpu.PackPerks(vision, famSee, TT[TTI.BeaconRange], bird, boots, boots, flag, sketch);
        }

        /// <summary>FreeMapSim.SetPerks (航行の操作の前に毎回): 旗の回数は初めて持った時に 1 回だけ。</summary>
        public static void SetPerks(ref MapSt m, int pm)
        {
            if ((pm & 16) != 0 && m.beaconGranted == 0) { m.beaconLeft = 1; m.beaconGranted = 1; }
            m.perksMask = pm;
        }

        /// <summary>GameManager.AddInstability (宝・秘宝 = 取る側の分は〈防嵐の天幕〉で半分)。</summary>
        static void AddInstTake(ref RunSt s, int pts, ArrayView<int> TT, ArrayView<int> ML)
        {
            if (s.map.layoutIdx < 0 || pts <= 0) return;
            int b = s.map.layoutIdx * MLI.Stride;
            if (ML[b + MLI.Storm] == 0 || s.map.dead != 0) return;
            int cut = 0;
            if (RunStOps.Owns(ref s, TT[TTI.Tent]))
            {
                if (s.tentDepth != s.depth) { s.tentDepth = s.depth; s.tentUses = 0; }
                if (s.tentUses < TT[TTI.TentActions]) { s.tentUses++; cut = pts - pts / 2; }
            }
            FreeMapGpu.AddInstability(ML, b, ref s.map, pts - cut);
        }

        // ── 見送り換金 (AxisPool.TakeSkip) ──
        static int SkipGold(ref RunSt s, ulong o0, ulong o1, int n, ArrayView<int> RT, ArrayView<int> TT)
        {
            int best = 0;
            for (int i = 0; i < n; i++)
            {
                int id = PassBot.OfferAt(o0, o1, i);
                if (id <= 0 || Cat(id, RT) != 0) continue;
                int g = LootPool.SkipGold(Rar(id, RT));
                if (g > best) best = g;
            }
            int gold = RunFlow.CoinDishApply(ref s, best, RT);
            return Chal.ApplySkipGold(ref s, gold, TT[TTI.SkipCash]);
        }

        static ulong PutOffer(ulong o, int i, int id) => o | ((ulong)(uint)(id & 0xFFFF) << ((i & 3) * 16));

        /// <summary>GameManager.OfferPassiveChoice (BOT = ChooseOrSkip): 見送りなら換金・選んだら所持へ。</summary>
        static void OfferPassive(ref RunSt s, ulong o0, ulong o1, int n, ArrayView<int> RT, ArrayView<int> PT, ArrayView<int> TT, UltraCtx u)
        {
            if (n <= 0) return;
            int sg = SkipGold(ref s, o0, o1, n, RT, TT);   // [まとめ 9] 見送りの額 (Ultra の特徴と同じ値・乱数は引かない)
            int pick = PassBot.ChooseOrSkip(ref s, o0, o1, n, RT, PT, sg, u);
            if (pick < 0) { DiagGpu.RecordPassiveOffer(ref s, o0, o1, n, -1, false, RT, u.Diag); Gain(ref s, sg); return; }
            int at = pick; if (at > n - 1) at = n - 1;
            DiagGpu.RecordPassiveOffer(ref s, o0, o1, n, at, false, RT, u.Diag);
            RunFlow.AddPassive(ref s, PassBot.OfferAt(o0, o1, at), RT);
        }

        /// <summary>EventEffectExecutor.PickRandomItemId(Passive, run, alsoExclude, axis)。 0 = 無し・負 = 見張り。</summary>
        static int PickPassive(ref RunSt s, BitSet512 alsoExclude, int axisFilter, ArrayView<int> RT, ArrayView<ulong> RK)
        {
            int nItems = RT[RTI.N_Items], ib = RT[RTI.O_Items];
            BitSet512 pool = default;
            for (int id = 1; id <= nItems; id++)
            {
                int o = ib + id * RTI.ItemStride;
                if (RT[o + RTI.IF_Cat] != 0 || (RT[o + RTI.IF_Flags] & RTI.FlagAllowed) == 0) continue;
                if (axisFilter > 0 && RT[o + RTI.IF_Axis] != axisFilter) continue;
                BitSet512.Set(ref pool, id);
            }
            if (!BitSet512.Any(ref pool)) return 0;
            BitSet512 dd = default;
            for (int id = 1; id <= nItems; id++)
                if (BitSet512.Get(ref pool, id) && !RunStOps.Owns(ref s, id) && !RunStOps.HasSeen(ref s, id)) BitSet512.Set(ref dd, id);
            if (BitSet512.Any(ref dd)) pool = dd;
            if (BitSet512.Any(ref alsoExclude))
            {
                BitSet512 ex = default;
                for (int id = 1; id <= nItems; id++)
                    if (BitSet512.Get(ref pool, id) && !BitSet512.Get(ref alsoExclude, id)) BitSet512.Set(ref ex, id);
                if (BitSet512.Any(ref ex)) pool = ex;
            }
            BitSet512 nar = LootPool.AxisNarrow(ref s, pool, GpuSim.RK.EventAxisCat, GpuSim.RK.EventAxisAx, 0, false, RT, RK);
            if (!BitSet512.Any(ref nar)) return 0;
            int got = LootPool.RarityPick(ref s, nar, -1, 0f, RT, RK);
            if (got <= 0) return 0;
            return CurseGpu.Maybe(ref s, got, ref pool, CurseGpu.LegChance(ref pool, -1, 0f, RT), ref alsoExclude, CurseGpu.KEvent, RT, RK);   // [F-run] 〈呪物の賽〉(EventEffectExecutor.cs:652)
        }

        /// <summary>RarityWeightedPicker.Pick の消耗品版 (pool = 消耗品の番号のビット)。 −1 = 無し。</summary>
        static int ConsRarityPick(ref RunSt s, uint pool, int minRarity, ArrayView<int> RT, ArrayView<ulong> RK)
        {
            int nCons = RT[RTI.N_Cons], cb = RT[RTI.O_Cons];
            uint filt = 0; int cnt = 0, avail = 0;
            for (int i = 0; i < nCons; i++)
            {
                if ((pool & (1U << i)) == 0) continue;
                int rar = RT[cb + i * RTI.ConsStride + RTI.CF_Rarity];
                if (minRarity >= 0 && rar < minRarity) continue;
                filt |= 1U << i; cnt++;
                if (rar >= 0 && rar < 8) avail |= 1 << rar;
            }
            if (cnt == 0) return -1;
            float total = 0f;
            if ((avail & 1) != 0) total += 0.54f;
            if ((avail & 2) != 0) total += 0.35f;
            if ((avail & 4) != 0) total += 0.10f;
            if ((avail & 8) != 0) total += 0.01f;
            if (total <= 0f) return NthBit(filt, RunRng.Range(ref s.rng, RK, GpuSim.RK.Rwp2, 0, cnt), nCons);
            float r = RunRng.Value(ref s.rng, RK, GpuSim.RK.Rwp1) * total;
            int chosen = 0;
            for (int rar = 0; rar < 4; rar++)
            {
                if ((avail & (1 << rar)) == 0) continue;
                float w = 0.01f;
                if (rar == 0) w = 0.54f; else if (rar == 1) w = 0.35f; else if (rar == 2) w = 0.10f;
                r -= w;
                if (r <= 0f) { chosen = rar; break; }
            }
            uint byTier = 0; int tc = 0;
            for (int i = 0; i < nCons; i++)
                if ((filt & (1U << i)) != 0 && RT[cb + i * RTI.ConsStride + RTI.CF_Rarity] == chosen) { byTier |= 1U << i; tc++; }
            if (tc == 0) return NthBit(filt, RunRng.Range(ref s.rng, RK, GpuSim.RK.Rwp3, 0, cnt), nCons);
            return NthBit(byTier, RunRng.Range(ref s.rng, RK, GpuSim.RK.Rwp4, 0, tc), nCons);
        }

        static int NthBit(uint m, int k, int n)
        {
            int seen = 0;
            for (int i = 0; i < n; i++) if ((m & (1U << i)) != 0) { if (seen == k) return i; seen++; }
            return -1;
        }

        /// <summary>剣の舞の差し替え (SwordDanceSet.MaybeSwapToDance) が起き得るか (LEGENDARY の秘宝・剣の舞を持つ・プールに LEGENDARY の剣の舞)。 起き得るなら見張り。</summary>
        static bool DanceMayFire(ref RunSt s, int picked, BitSet512 pool, ArrayView<int> RT)
        {
            if (picked <= 0 || Cat(picked, RT) != 0 || Rar(picked, RT) != (int)ItemSystem.ItemRarity.LEGENDARY) return false;
            if (LootPool.SwordDanceOwnedCount(ref s, RT) <= 0) return false;
            int nItems = RT[RTI.N_Items], ib = RT[RTI.O_Items];
            for (int id = 1; id <= nItems; id++)
                if (BitSet512.Get(ref pool, id) && Rar(id, RT) == (int)ItemSystem.ItemRarity.LEGENDARY && (RT[ib + id * RTI.ItemStride + RTI.IF_Flags] & RTI.FlagDance) != 0) return true;
            return false;
        }

        /// <summary>SwordDanceSet.MaybeSwapToDance (SwordDanceSet.cs:56): LEGENDARY の秘宝を選んだ枠を、 確率 SaberWaltzShopBias で候補の中の LEGENDARY の [剣の舞] に差し替える。
        /// 起きない条件 (DanceMayFire が偽) では乱数を引かない。 候補の順は pool の並び (品の番号の順 = 本物の FindAll の順)。</summary>
        static int DanceSwap(ref RunSt s, int picked, BitSet512 pool, int kChance, int kPick, ArrayView<int> RT, ArrayView<ulong> RK)
        {
            if (!DanceMayFire(ref s, picked, pool, RT)) return picked;
            if (!RunRng.Chance(ref s.rng, RK, kChance, ShopGpu.SaberWaltzShopBias)) return picked;
            int nItems = RT[RTI.N_Items], ib = RT[RTI.O_Items];
            BitSet512 dance = default; int cnt = 0;
            for (int id = 1; id <= nItems; id++)
                if (BitSet512.Get(ref pool, id) && Rar(id, RT) == (int)ItemSystem.ItemRarity.LEGENDARY && (RT[ib + id * RTI.ItemStride + RTI.IF_Flags] & RTI.FlagDance) != 0) { BitSet512.Set(ref dance, id); cnt++; }
            return BitSet512.Nth(ref dance, RunRng.Range(ref s.rng, RK, kPick, 0, cnt), nItems);
        }

        /// <summary>GameManager.GrantTreasureChestContents (宝箱の中身: ゴールド (整備盤)・品 1 つ・素材排出廃止 2026-12-05)。</summary>
        static int ChestContents(ref RunSt s, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> TT, UltraCtx u)
        {
            int gold = 0;
            if (TT[TTI.ChestGold] != 0) { gold = (1 + s.depth / 2) * 3; if (gold < 1) gold = 1; }
            Gain(ref s, gold);
            // PickRandomTreasureItem
            int nItems = RT[RTI.N_Items], ib = RT[RTI.O_Items], nCons = RT[RTI.N_Cons], cb = RT[RTI.O_Cons];
            BitSet512 pp = default; uint cp = 0; bool anyP = false;
            for (int id = 1; id <= nItems; id++)
            {
                int o = ib + id * RTI.ItemStride;
                if (RT[o + RTI.IF_Cat] != 0 || (RT[o + RTI.IF_Flags] & RTI.FlagAllowed) == 0) continue;
                if (RunStOps.Owns(ref s, id) || RunStOps.HasSeen(ref s, id)) continue;
                BitSet512.Set(ref pp, id); anyP = true;
            }
            for (int i = 0; i < nCons; i++)
            {
                if ((RT[cb + i * RTI.ConsStride + RTI.CF_Flags] & RTI.CFlagAllowed) == 0) continue;
                if ((s.tile.consSeen & (1U << i)) != 0) continue;
                cp |= 1U << i;
            }
            if (!anyP && cp == 0) return 0;
            bool wantPassive = RunRng.Value(ref s.rng, RK, GpuSim.RK.TreasureKind) < Tf(TT, TTI.TreasurePassBits);
            bool kindHas = wantPassive ? anyP : cp != 0;
            // 種類のプールが空なら残っている側のプールをそのまま使う (GameManager.Rewards.cs:613-615: kindPool が空なら pool のまま・AxisPool.Narrow は wantPassive && kindHas のみ)
            bool pickPassive = kindHas ? wantPassive : anyP;
            int minR = -1;
            if (s.nextLootMinRarity >= 0) { minR = s.nextLootMinRarity; s.nextLootMinRarity = -1; }
            if (pickPassive)
            {
                BitSet512 nar = (wantPassive && kindHas)
                    ? LootPool.AxisNarrow(ref s, pp, GpuSim.RK.TreasureAxisCat, GpuSim.RK.TreasureAxisAx, 0, false, RT, RK)
                    : pp;
                int got = 0;
                if (minR >= 0) got = LootPool.RarityPick(ref s, nar, minR, 0f, RT, RK);
                if (got <= 0) got = LootPool.RarityPick(ref s, nar, -1, 0f, RT, RK);
                if (got <= 0) return 0;
                got = DanceSwap(ref s, got, nar, GpuSim.RK.TreasureDance, GpuSim.RK.TreasureDancePick, RT, RK);   // 〈サーベル・ワルツ〉(GameManager.Rewards.cs:640)
                { BitSet512 none = default; got = CurseGpu.Maybe(ref s, got, ref pp, CurseGpu.LegChance(ref pp, minR, 0f, RT), ref none, CurseGpu.KTreasure, RT, RK); }   // [F-run] 〈呪物の賽〉(GameManager.Rewards.cs:641)
                OfferPassive(ref s, PutOffer(0UL, 0, got), 0UL, 1, RT, PT, TT, u);
                return 0;
            }
            int cid = -1;
            if (minR >= 0) cid = ConsRarityPick(ref s, cp, minR, RT, RK);
            if (cid < 0) cid = ConsRarityPick(ref s, cp, -1, RT, RK);
            if (cid < 0) return 0;
            // Loadout.Gain → AddPassiveItem: 消耗品が秘宝の並びに入る (使えない・店で売られる)
            if (!Junk.Push(ref s.junk, cid, s.nfx)) { s.runOver = ShopRef.JunkPassive; return Stop(ref s, SJunk); }
            s.tile.consSeen |= 1U << cid;
            return 0;
        }

        /// <summary>GameManager.OpenFarmSupply (0 層の秘宝の点: 秘宝を N つ引いて 1 つ選ぶ)。</summary>
        static int FarmSupply(ref RunSt s, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> TT, UltraCtx u)
        {
            int n = TT[TTI.FarmChoices];
            BitSet512 ex = default; ulong o0 = 0UL; int cnt = 0;
            for (int k = 0; k < n; k++)
            {
                int id = PickPassive(ref s, ex, 0, RT, RK);
                if (id < 0) return Stop(ref s, -id);
                if (id > 0 && !BitSet512.Get(ref ex, id)) { o0 = PutOffer(o0, cnt, id); cnt++; BitSet512.Set(ref ex, id); }
            }
            OfferPassive(ref s, o0, 0UL, cnt, RT, PT, TT, u);
            s.phase = RunPhase.TreasureOpen;
            return 0;
        }

        /// <summary>GameManager.OpenTreasure (宝の点: 中身 → 不安定化 +3)。</summary>
        static int OpenTreasure(ref RunSt s, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> TT, ArrayView<int> ML, UltraCtx u)
        {
            int r = ChestContents(ref s, RT, RK, PT, TT, u);
            if (r != 0) return r;
            AddInstTake(ref s, TT[TTI.InstTake], TT, ML);
            s.phase = RunPhase.TreasureOpen;
            return 0;
        }

        /// <summary>GameManager.TakeTerritoryTreasure (縄張りの宝・層に 1 回・点の起動の前): 軸の秘宝 3 択 (引けなければ宝箱の中身)。</summary>
        static int TerritoryTreasure(ref RunSt s, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> TT, ArrayView<int> ML, UltraCtx u)
        {
            int b = s.map.layoutIdx * MLI.Stride;
            int tn = ML[b + MLI.TreasureNode];
            if (tn < 0 || s.map.treasureTaken != 0 || s.map.me != tn || s.map.dead != 0 || s.map.contact != 0) return 0;
            s.map.treasureTaken = 1;
            AddInstTake(ref s, TT[TTI.InstTake], TT, ML);
            // OfferTerritoryRelics: 偏重が一番高い軸 (同数は先の軸・0 なら軸なし)
            int axis = 1, bestN = -1;
            for (int a = 1; a <= 8; a++) { int c = LootPool.CountAxisOwned(ref s, a, RT); if (c > bestN) { bestN = c; axis = a; } }
            if (LootPool.CountAxisOwned(ref s, axis, RT) <= 0) axis = 0;
            BitSet512 ex = default; ulong o0 = 0UL; int cnt = 0;
            for (int k = 0; k < TT[TTI.TerrChoices]; k++)
            {
                int id = PickPassive(ref s, ex, axis, RT, RK);
                if (id < 0) return Stop(ref s, -id);
                if (id > 0 && !BitSet512.Get(ref ex, id)) { o0 = PutOffer(o0, cnt, id); cnt++; BitSet512.Set(ref ex, id); }
            }
            if (cnt > 0) { OfferPassive(ref s, o0, 0UL, cnt, RT, PT, TT, u); return 0; }
            return ChestContents(ref s, RT, RK, PT, TT, u);
        }

        /// <summary>SetPhase(MapNavigation) の「ボスなし層の終わり」(門を起動し終えた点に立っている) の見張り。</summary>
        static int ToMap(ref RunSt s, ArrayView<int> ML)
        {
            s.phase = RunPhase.MapNavigation;
            if (s.map.layoutIdx >= 0)
            {
                int b = s.map.layoutIdx * MLI.Stride;
                int me = s.map.me;
                if (me >= 0 && me == ML[b + MLI.Goal] && FreeMapGpu.NodeType(ML, b, me) == TGate && FreeMapGpu.Bit(s.tile.actMask, me)) return Stop(ref s, SBossless);
            }
            return 0;
        }

        /// <summary>GameManager.ReturnToMapOrClearFloor: ボスを倒していれば層の終わり (HandleFloorClear は戦闘の後の担当と同じ規則)。</summary>
        static int ReturnToMapOrClear(ref RunSt s, ArrayView<int> TT, ArrayView<int> ML)
        {
            if (s.bossDefeated != 0) return Stop(ref s, SPhase);   // 休憩・宝の後のボス撃破済み (起きないはず)
            return ToMap(ref s, ML);
        }

        // =====================================================================
        //  点に着いた (GameManager.ActivateArrival)
        // =====================================================================

        /// <summary>着いた点 j を起動する (FreeMapGpu の移動が Arrived を返し、 捕まっていない時)。</summary>
        public static int Arrive(ref RunSt s, int j, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> TT, ArrayView<int> ML, UltraCtx u)
        {
            if (s.map.layoutIdx < 0) return Stop(ref s, SNoMap);
            int b = s.map.layoutIdx * MLI.Stride;
            if (j < 0 || j >= s.map.nodeCount) return 0;
            int ty = FreeMapGpu.NodeType(ML, b, j);
            // P1-20: 未訪問マスの初回踏破のみ stepsSinceBattle を加算（NoteFreeArrival で visited/doneMask を立てる前に判定）
            bool firstVisit = !FreeMapGpu.Bit(s.map.doneMask, j);
            // MapManager.NoteFreeArrival: 使った印・中継点・視界を地図へ
            s.map.doneMask = FreeMapGpu.SetBit(s.map.doneMask, j);
            if (ty == TOutpost || ty == TDepot || ty == TShop) s.map.relaysMask = FreeMapGpu.SetBit(s.map.relaysMask, j);
            s.map.rev0 |= s.map.knownMask;
            int r = TerritoryTreasure(ref s, RT, RK, PT, TT, ML, u);
            if (r != 0) return r;
            // BeforeNodeEntered: 時限効果・秘宝の移動の効果 (無いことを TileTables が見張る)・歩数 (初回踏破のみ)
            if (firstVisit) s.stepsSinceBattle++;
            // AfterNodeEntered: 開示 (RevealAdjacentEncounters → SyncFreeKnowledge: 縄張りの宝の不安定化で見えた点も)・〈焦燥〉の数え・佯狂者の冠
            s.map.rev0 |= s.map.knownMask;
            s.tilesThisFloor++;
            if (s.crownProvisionLocked != 0 && s.provision <= 0) return Stop(ref s, SCrown);
            // ActivateTile
            bool oneShot = ty != TBoss && ty != TOutpost;
            if (oneShot && FreeMapGpu.Bit(s.tile.actMask, j)) return ToMap(ref s, ML);
            if (oneShot) s.tile.actMask = FreeMapGpu.SetBit(s.tile.actMask, j);
            if (ty == TBoss && s.depth == TT[TTI.AshDepth])
            {
                // StartBossTileOrAshBase: 〈決意〉以上・〈真理〉なしで基地をまだ見ていなければ先に基地 (AshBase.Forces)
                bool seen = s.tile.ashSeen != 0 || (TT[TTI.AshFirstEv] >= 0 && RunStOps.HasSeenEv(ref s, TT[TTI.AshFirstEv])) || (TT[TTI.AshRevisitEv] >= 0 && RunStOps.HasSeenEv(ref s, TT[TTI.AshRevisitEv]));
                bool truth = s.layer7Unlocked != 0 || RunStOps.Owns(ref s, TT[TTI.Truth]);
                bool resolve = s.layer6Unlocked != 0 || RunStOps.Owns(ref s, TT[TTI.Resolve]) || truth;
                if (!seen && resolve && !truth) { s.tile.enc = j; s.phase = RunPhase.EventEncounter; return HAshBase; }
            }
            if (ty == TBattle || ty == TElite || ty == TBoss) { s.tile.enc = j; s.phase = RunPhase.Combat; return HCombat; }
            if (ty == TRest) { s.phase = RunPhase.RestStop; return 0; }
            if (ty == TShop)
            {
                if (s.chal.diff != 0 && Chal.ShopsClosedBySin(s.chal.sinBits)) return ToMap(ref s, ML);   // ムシュファの強欲 (SinGreed): 5 層の店は使えない
                s.tile.enc = j; s.phase = RunPhase.ShopVisit; return HShop;
            }
            if (ty == TEvent) { s.tile.enc = j; s.phase = RunPhase.EventEncounter; return HEvent; }
            if (ty == TTreasure)
            {
                if (s.depth == TT[TTI.FarmFloor]) return FarmSupply(ref s, RT, RK, PT, TT, u);
                return OpenTreasure(ref s, RT, RK, PT, TT, ML, u);
            }
            if (ty == TExchange) { s.phase = RunPhase.ExchangeTile; return 0; }
            if (ty == TGate) { s.phase = RunPhase.GateRitual; return 0; }
            return ToMap(ref s, ML);
        }

        // =====================================================================
        //  部屋の BOT の 1 手 (AutoRunner.Step)
        // =====================================================================

        /// <summary>局面ごとに 1 回呼ぶ。 nextLayout = 層の終わりで入る次の層の地図の番号 (ML・CPU で前もって作る)。</summary>
        public static int Step(ref RunSt s, int nextLayout, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> TT, ArrayView<int> ML)
            => Step(ref s, nextLayout, RT, RK, PT, TT, ML, default);

        public static int Step(ref RunSt s, int nextLayout, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> TT, ArrayView<int> ML, UltraCtx u)
        {
            s.tile.stop = 0;
            int ph = s.phase;
            if (ph == RunPhase.TreasureOpen || ph == RunPhase.TrapTriggered) return ToMap(ref s, ML);   // ConfirmTileEvent
            if (ph == RunPhase.RestStop) return Rest(ref s, RT, PT, TT, ML, u);
            if (ph == RunPhase.ExchangeTile)
            {
                if (EventGpu.CanTradePassive(ref s, RT)) return Stop(ref s, SExchange);   // DoExchangeTile は移していない (地図に交換マスが出ない)
                return ToMap(ref s, ML);   // SkipExchangeTile
            }
            if (ph == RunPhase.GateRitual)
            {
                s.drv.diagFlags |= 1;
                if (TT[TTI.SkipsAll] == 0)
                {
                    if (u.mode != 0 && u.attLoaded != 0 && (u.attFlags & AWI.FlagGate) != 0)
                        GateUltra(ref s, RT, PT, TT, u);
                    else
                    {
                        int demand = GameLoop.GateBoons.CalcBloodDemand(s.pmax);
                        bool elig = TT[TTI.GateBlood] != 0 && s.lastStandActive == 0 && s.pmax - demand >= 1;
                        bool bloodOk = RunFlow.BotDecideGateBlood(ref s, RT);
                        if (!elig) s.drv.diagFlags |= 8;
                        else s.drv.diagFlags |= bloodOk ? 2 : 4;
                        RunFlow.OfferGateBlood(ref s, TT[TTI.GateBlood] != 0 && bloodOk);
                        int rIdx = TT[TTI.GateRelic] != 0 ? RunFlow.BotDecideGateRelicIndex(ref s, RT) : -1;
                        if (rIdx >= 0 && rIdx < s.nfx && s.lastStandActive == 0) { s.drv.diagFlags |= 16; DiagGpu.RecordItemRemoved(u.Diag, RunStOps.GetFx(ref s, rIdx)); }
                        RunFlow.OfferGateRelicAt(ref s, rIdx, RT);
                        bool trOk = TT[TTI.GateTransfer] != 0 && RunFlow.BotDecideGateTransfer(ref s, RT);
                        if (trOk && s.lastStandActive == 0 && s.coins >= GameLoop.GateBoons.TransferMinGold) s.drv.diagFlags |= 32;
                        RunFlow.OfferGateTransfer(ref s, trOk);
                    }
                }
                return ToMap(ref s, ML);   // CompleteGateRitual
            }
            if (ph == RunPhase.FloorClear) return ConfirmFloorClear(ref s, nextLayout, RT, RK, TT, ML, u);
            if (ph == RunPhase.RiftChoice) { RunFlow.ChooseRiftFate(ref s, false); return 0; }
            return Stop(ref s, SPhase);
        }

        /// <summary>GameManager.ConfirmFloorClear (通行料〈Money〉・〈徒労〉・次層入り + 挑戦カード)。</summary>
        static int ConfirmFloorClear(ref RunSt s, int nextLayout, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> TT, ArrayView<int> ML, UltraCtx u)
        {
            Chal.ApplyFloorToll(ref s);   // GameManager.Floor.cs:31-37 (AdvanceFloor より前・切り上げ)
            if (s.depth >= TT[TTI.MaxFloor]) { s.isRunActive = 0; s.phase = RunPhase.Title; return 0; }   // ReturnToTitle
            s.currentFloor++;
            s.depth = RunFlow.DepthOf(s.currentFloor);
            s.bossDefeated = 0;
            if (s.depth >= 7 && TT[TTI.ToilIdx] >= 0) RunStOps.SetTimedDebuff(ref s, TT[TTI.ToilIdx], 0);
            return FloorEntry.Enter(ref s, nextLayout, RT, RK, TT, ML, u);
        }

        // ── 休憩 (AutoRunner.Step の RestStop の枝・UATT 自由化口対応) ──
        static void PutTileCand(UltraCtx u, int i, int c, int act, int cid, float f0, float f1, float f2, float f3, float f4, float f5, float f6, float f7, float f8, float f9, bool isBot)
        {
            u.I[i * UltraGpu.MaxCands + c] = act;
            u.U16[i * UltraGpu.UStride + UltraGpu.US_Cid + c] = (ushort)cid;
            int f = i * UltraGpu.FStride + UltraGpu.FS_Cf + c * UWI.Mcd;
            u.F[f + 0] = f0; u.F[f + 1] = f1; u.F[f + 2] = f2; u.F[f + 3] = f3; u.F[f + 4] = f4;
            u.F[f + 5] = f5; u.F[f + 6] = f6; u.F[f + 7] = f7; u.F[f + 8] = f8; u.F[f + 9] = f9;
            u.F[f + 10] = isBot ? 1f : 0f;
            for (int j = 11; j < 19; j++) u.F[f + j] = 0f;
            u.F[f + 19] = isBot ? 1.5f : 0f;
        }

        static int Rest(ref RunSt s, ArrayView<int> RT, ArrayView<int> PT, ArrayView<int> TT, ArrayView<int> ML, UltraCtx u)
        {
            float hpR = 1f;
            if (s.pmax > 0) hpR = FX.Div((float)s.php, (float)s.pmax);
            int cost = RunFlow.WeaponUpgradeCost(ref s, RT);
            bool greedy = s.tile.combatAverse == 0 && s.tile.bossNear != 0;
            bool canUp = cost != int.MaxValue && s.weaponMaterials >= cost;
            bool hasMap = s.map.layoutIdx >= 0;
            bool hunted = hasMap && s.map.foeAlive != 0 && s.map.foeMode == FoeChase;
            bool hasProv = s.provision >= TT[TTI.RestMoreProvision];
            int bMap = hasMap ? s.map.layoutIdx * MLI.Stride : 0;
            bool inStorm = hasMap && ML[bMap + MLI.Storm] != 0 && FreeMapGpu.InStormNow(ML, bMap, ref s.map, s.map.me);
            int stormDmg = inStorm ? (ML[bMap + MLI.Floor] == 1 ? FreeMapParams.StormHpDepth1 : FreeMapParams.StormHp) * TT[TTI.RestMoreTurns] : 0;
            float bonus = s.nextRestHealBonusPct > 0 ? FX.Div((float)s.nextRestHealBonusPct, 100f) : 0f;
            int fmOff = RT[RTI.O_FloorMod] + s.depth * RTI.FloorModStride;
            float baseRatio = Interop.IntAsFloat((uint)RT[fmOff + RTI.FM_RestHealBits]);
            float metaMul = FX.Add(1f, FX.Div((float)RT[RTI.MB_RestHealPct], 100f));
            float healMul = s.chal.diff != 0 ? Chal.HealMul(s.chal.debT, s.chal.bufT, s.chal.sinBits) : Tf(TT, TTI.HealMulBits);
            int healNormalAmt = FX.Ceil(FX.Mul(FX.Mul(FX.Mul((float)s.pmax, FX.Add(baseRatio, bonus)), healMul), metaMul));
            int healMoreAmt = FX.Ceil(FX.Mul(FX.Mul((float)s.pmax, FX.Add(Tf(TT, TTI.RestMoreRatioBits), bonus)), healMul));
            int hNorm = healNormalAmt > 0 ? healNormalAmt : 0;
            int hMore = healMoreAmt > 0 ? healMoreAmt : 0;
            int hpAfterNormal = s.php + hNorm < s.pmax ? s.php + hNorm : s.pmax;
            int hpAfterMore = s.php + hMore < s.pmax ? s.php + hMore : s.pmax;
            bool stormBlocksMore = inStorm && (hpAfterMore <= stormDmg || hpAfterMore - stormDmg <= hpAfterNormal);
            bool stormLethalMore = inStorm && hpAfterMore <= stormDmg;

            if (u.mode == 0)
            {
                // Super 休憩方策 (AutoRunner.Step.cs Batch B の写し):
                //   武器鍛造 (>60%・ボス近接 >=80%) → 多めに休む (<60%・非追跡・物資あり・嵐安全/純増) → 端子強化 (!canUp && hpEnough) → 端子除去 (>=85%) → 通常回復
                bool hpEnoughSuper = hpR > 0.60f && !(greedy && hpR < 0.80f);
                if (canUp && hpEnoughSuper)
                {
                    int wcost = RunFlow.WeaponUpgradeCost(ref s, RT);
                    if (wcost == int.MaxValue || s.weaponMaterials < wcost) return RestHeal(ref s, RT, ML, TT);
                    UpgradeWeapon(ref s, RT);
                    return ToMap(ref s, ML);
                }
                if (hpR < 0.60f && hasMap && !hunted && hasProv && !stormBlocksMore) return RestHealMore(ref s, RT, TT, ML);
                if (!canUp && hpEnoughSuper)
                {
                    int at = TermBot.RestUpgradeTarget(ref s, RT);
                    if (at >= 0)
                    {
                        int tid = RunStOps.GetDeck(ref s, at);
                        int to = RT[RTI.O_Terms] + tid * RTI.TermStride;
                        RunStOps.SetDeck(ref s, at, RT[to + RTI.TF_UpId]);
                        s.weaponMaterials -= RunFlow.TerminalUpgradeCost(ref s);
                        s.terminalUpgrades++;
                        return ReturnToMapOrClear(ref s, TT, ML);
                    }
                }
                if (hpR >= 0.85f)
                {
                    int at = TermBot.PruneTarget(ref s, RT);
                    if (at >= 0 && RunFlow.CanRemoveTerminalAt(ref s, at, RT))
                    {
                        RunStOps.RemoveDeckAt(ref s, at);
                        if (RunStOps.Owns(ref s, RT[RTI.ID_MacroReceipt])) s.receiptRemovals++;
                        return ReturnToMapOrClear(ref s, TT, ML);
                    }
                }
                return RestHeal(ref s, RT, ML, TT);
            }

            // Ultra (自由化 RestUltra / 非自由化) の旧休憩方策・特徴互換（P1-23: int.MaxValue*2 オーバーフロー修正）
            bool rich = canUp && s.weaponMaterials >= (long)cost * 2L;
            bool t4 = canUp && s.equippedWeaponId > 0 && RT[RT[RTI.O_Items] + s.equippedWeaponId * RTI.ItemStride + RTI.IF_WpnTier] == 3 && s.weaponPlus > 0;
            bool up;
            if (t4 && hpR > 0.25f) up = true;
            else if (rich && hpR > 0.30f) up = true;
            else if (greedy && hpR < 0.8f) up = false;
            else if (hpR <= 0.40f) up = false;
            else if (canUp) up = true;
            else up = false;
            bool hpEnough = hpR > 0.40f && !(greedy && hpR < 0.8f);

            if (u.attLoaded != 0 && (u.attFlags & AWI.FlagRest) != 0)
                return RestUltra(ref s, RT, PT, TT, ML, u, hpR, cost, greedy, canUp, up, hpEnough, hasProv, stormDmg, hNorm, hMore, stormBlocksMore, stormLethalMore);

            if (!canUp && hpEnough)
            {
                int at = TermBot.RestUpgradeTarget(ref s, RT);
                if (at >= 0)
                {
                    int tid = RunStOps.GetDeck(ref s, at);
                    int to = RT[RTI.O_Terms] + tid * RTI.TermStride;
                    RunStOps.SetDeck(ref s, at, RT[to + RTI.TF_UpId]);
                    s.weaponMaterials -= RunFlow.TerminalUpgradeCost(ref s);
                    s.terminalUpgrades++;
                    return ReturnToMapOrClear(ref s, TT, ML);
                }
            }
            if (up)
            {
                int wcost = RunFlow.WeaponUpgradeCost(ref s, RT);
                if (wcost == int.MaxValue || s.weaponMaterials < wcost) return RestHeal(ref s, RT, ML, TT);
                UpgradeWeapon(ref s, RT);
                return ToMap(ref s, ML);
            }
            if (hpR >= 0.95f)
            {
                int at = TermBot.PruneTarget(ref s, RT);
                if (at >= 0 && RunFlow.CanRemoveTerminalAt(ref s, at, RT))
                {
                    RunStOps.RemoveDeckAt(ref s, at);
                    if (RunStOps.Owns(ref s, RT[RTI.ID_MacroReceipt])) s.receiptRemovals++;
                    return ReturnToMapOrClear(ref s, TT, ML);
                }
            }
            if (hpR < 0.6f && hasMap && !hunted && hasProv && !stormBlocksMore) return RestHealMore(ref s, RT, TT, ML);
            return RestHeal(ref s, RT, ML, TT);
        }

        static int RestUltra(ref RunSt s, ArrayView<int> RT, ArrayView<int> PT, ArrayView<int> TT, ArrayView<int> ML,
            UltraCtx u, float hpR, int cost, bool greedy, bool canUp, bool up, bool hpEnough,
            bool hasProv, int stormDmg, int hNorm, int hMore, bool stormBlocksMore, bool stormLethalMore)
        {
            int i = u.i, over = 0;
            float mhp = s.pmax > 1 ? (float)s.pmax : 1f;
            int termUpCost = RunFlow.TerminalUpgradeCost(ref s);
            int upTermAt = TermBot.RestUpgradeTarget(ref s, RT);
            int pruneAt = TermBot.PruneTarget(ref s, RT);
            bool hasMap = s.map.layoutIdx >= 0;
            bool hunted = hasMap && s.map.foeAlive != 0 && s.map.foeMode == FoeChase;

            int botAct;
            if (!canUp && hpEnough && upTermAt >= 0) botAct = 100 + upTermAt;
            else if (up) botAct = canUp ? 2 : 0;
            else if (hpR >= 0.95f && pruneAt >= 0 && RunFlow.CanRemoveTerminalAt(ref s, pruneAt, RT)) botAct = 200 + pruneAt;
            else if (hpR < 0.6f && hasMap && !hunted && hasProv && !stormBlocksMore) botAct = 1;
            else botAct = 0;

            int miss = s.pmax - s.php;
            int gain0 = hNorm < miss ? hNorm : miss;

            int nc = 0, botIdx = -1;
            if (botAct == 0) botIdx = nc;
            PutTileCand(u, i, nc++, 0, AWI.TokRestHeal, -1.25f, 0.1f, gain0 / mhp, (s.php + gain0) / mhp,
                greedy ? 1f : 0f, hunted ? 1f : 0f, 0f, 0f, gain0 / 50f, hpR, botAct == 0);

            if (hasMap && !hunted && hasProv && !stormLethalMore)
            {
                int rawGain1 = hMore < miss ? hMore : miss;
                int netGain1 = rawGain1 - stormDmg;
                if (botAct == 1) botIdx = nc;
                PutTileCand(u, i, nc++, 1, AWI.TokRestHealMore, -1.25f, 0.2f, netGain1 / mhp, (s.php + netGain1) / mhp,
                    greedy ? 1f : 0f, 1f, 0f, 0f, netGain1 / 50f, hpR, botAct == 1);
            }

            if (canUp)
            {
                int oItems = RT[RTI.O_Items];
                int curW = s.equippedWeaponId, curPlus = s.weaponPlus, curMat = s.weaponMaterials, steps = 0, spent = 0;
                for (int k = 0; k < 2; k++)
                {
                    if (curW <= 0) break;
                    int io = oItems + curW * RTI.ItemStride;
                    int tier = RT[io + RTI.IF_WpnTier], nextW = RT[io + RTI.IF_NextWpn];
                    bool prog = (RT[io + RTI.IF_Flags] & RTI.FlagProgWpn) != 0;
                    int stage = tier <= 0 ? 0 : prog ? ((tier - 2) * 2 + (curPlus > 0 ? 1 : 0)) : (tier - 1);
                    if (stage < 0) stage = 0;
                    if (stage >= 5) break;
                    int wc = stage == 0 ? 2 : stage == 1 ? 2 : stage == 2 ? 3 : stage == 3 ? 4 : 5;
                    if (prog ? (curPlus > 0 && nextW <= 0) : (nextW <= 0)) break;
                    if (curMat < wc) break;
                    if (prog)
                    {
                        if (curPlus == 0) curPlus = 1;
                        else { curW = nextW; curPlus = 0; }
                    }
                    else curW = nextW;
                    curMat -= wc; spent += wc; steps++;
                }
                int afterTier = curW > 0 ? RT[oItems + curW * RTI.ItemStride + RTI.IF_WpnTier] : 0;
                int wTok = curW > 0 ? u.UT[u.UT[UTI.O_WpnTokIdx] + curW * 2 + (curPlus > 0 ? 1 : 0)] : 0;
                if (botAct == 2) botIdx = nc;
                PutTileCand(u, i, nc++, 2, wTok, -1.25f, 0.4f, -spent / 10f, steps / 2f, afterTier / 4f,
                    afterTier >= 4 ? 1f : 0f, greedy ? 1f : 0f, hpR, steps * 0.5f, 0f, botAct == 2);
            }

            int oTerms = RT[RTI.O_Terms], oTermFull = u.UT[UTI.O_TermFullIdx];
            if (s.weaponMaterials >= termUpCost)
            {
                BitSet512 seenUp = default;
                int addedUp = 0;
                for (int k = 0; k < s.deckCount && addedUp < 10 && nc < UltraGpu.MaxCands; k++)
                {
                    int tid = RunStOps.GetDeck(ref s, k);
                    int to = oTerms + tid * RTI.TermStride;
                    int fl = RT[to + RTI.TF_Flags];
                    if ((fl & RTI.TFlagCanUp) == 0 || BitSet512.Get(ref seenUp, tid + 1)) continue;
                    BitSet512.Set(ref seenUp, tid + 1);
                    float rar = (fl & RTI.TFlagRare) != 0 ? 1f : (fl & RTI.TFlagBasic) != 0 ? 0.25f : 0.5f;
                    int ax = RT[to + RTI.TF_Axis];
                    bool hasAxis = ax > 0;
                    float axCnt = hasAxis ? LootPool.CountAxisOwned(ref s, ax, RT) / 10f : 0f;
                    float bsc = TermBot.BaseScore(ref s, tid, RT) / 5f;
                    if (bsc < -2f) bsc = -2f; else if (bsc > 2f) bsc = 2f;
                    int upTid = RT[to + RTI.TF_UpId];
                    int act = 100 + k;
                    if (botAct == act) botIdx = nc;
                    PutTileCand(u, i, nc++, act, u.UT[oTermFull + upTid], -1.25f, 0.6f, -termUpCost / 10f, rar,
                        hasAxis ? 1f : 0f, axCnt, (fl & RTI.TFlagAtk) != 0 ? 1f : 0f, (fl & RTI.TFlagBlk) != 0 ? 1f : 0f,
                        bsc, hpR, botAct == act);
                    addedUp++;
                }
            }

            if (s.deckCount > RT[RTI.C_MinDeckSize])
            {
                BitSet512 seenRem = default;
                int addedRem = 0;
                int deckN = s.deckCount;
                float deckF = deckN / 15f; if (deckF > 2f) deckF = 2f;
                for (int k = 0; k < deckN && addedRem < 10 && nc < UltraGpu.MaxCands; k++)
                {
                    int tid = RunStOps.GetDeck(ref s, k);
                    if (BitSet512.Get(ref seenRem, tid + 1) || !RunFlow.CanRemoveTerminalAt(ref s, k, RT)) continue;
                    BitSet512.Set(ref seenRem, tid + 1);
                    int fl = RT[oTerms + tid * RTI.TermStride + RTI.TF_Flags];
                    int copies = 0;
                    for (int q = 0; q < deckN; q++) if (RunStOps.GetDeck(ref s, q) == tid) copies++;
                    float copF = copies / 4f; if (copF > 2f) copF = 2f;
                    int act = 200 + k;
                    if (botAct == act) botIdx = nc;
                    PutTileCand(u, i, nc++, act, u.UT[oTermFull + tid], -1.25f, 0.8f, 0f,
                        (fl & RTI.TFlagBasic) != 0 ? 1f : 0f, copF, deckF,
                        (fl & RTI.TFlagAtk) != 0 ? 1f : 0f, (fl & RTI.TFlagBlk) != 0 ? 1f : 0f,
                        (fl & RTI.TFlagCharge) != 0 ? 1f : 0f, hpR, botAct == act);
                    addedRem++;
                }
            }

            if (botIdx < 0) botIdx = 0;
            int chosenAct = botAct;
            if (nc >= 2)
            {
                int nOwn = UltraGpu.PutState(ref s, RT, u, i, ref over);
                int pick = UltraGpu.Decide(u, i, nOwn, nc, botIdx, UltraGpu.PortRest, over);
                if (pick >= 0 && pick < nc) chosenAct = u.I[i * UltraGpu.MaxCands + pick];
            }

            if (chosenAct == 1) return RestHealMore(ref s, RT, TT, ML);
            if (chosenAct == 2)
            {
                int wcost = RunFlow.WeaponUpgradeCost(ref s, RT);
                if (wcost == int.MaxValue || s.weaponMaterials < wcost) return RestHeal(ref s, RT, ML, TT);
                UpgradeWeapon(ref s, RT);
                return ToMap(ref s, ML);
            }
            if (chosenAct >= 100 && chosenAct < 200)
            {
                int at = chosenAct - 100;
                int preTid = (at >= 0 && at < s.deckCount) ? RunStOps.GetDeck(ref s, at) : -1;
                if (!RunFlow.RestUpgradeTerminal(ref s, at, RT)) return RestHeal(ref s, RT, ML, TT);
                DiagGpu.RecordTermEvent(u.Diag, preTid, DiagIdx.TM_RestUpgraded);
                return ReturnToMapOrClear(ref s, TT, ML);
            }
            if (chosenAct >= 200 && chosenAct < 300)
            {
                int at = chosenAct - 200;
                int remTid = (at >= 0 && at < s.deckCount) ? RunStOps.GetDeck(ref s, at) : -1;
                if (!RunFlow.RestRemoveTerminal(ref s, at, RT)) return RestHeal(ref s, RT, ML, TT);
                DiagGpu.RecordTermEvent(u.Diag, remTid, DiagIdx.TM_RestRemoved);
                return ReturnToMapOrClear(ref s, TT, ML);
            }
            return RestHeal(ref s, RT, ML, TT);
        }

        static void GateCountAxesLocal(ref RunSt s, ArrayView<int> RT,
            out int c1, out int c2, out int c3, out int c4, out int c5, out int c6, out int c7, out int c8, out int c9, out bool ownsSword)
        {
            c1 = c2 = c3 = c4 = c5 = c6 = c7 = c8 = c9 = 0;
            ownsSword = false;
            int ib = RT[RTI.O_Items], swId = RT[RTI.ID_GoldenKingSword];
            for (int k = 0; k < s.nfx; k++)
            {
                int id = RunStOps.GetFx(ref s, k);
                if (id <= 0) continue;
                if (id == swId) ownsSword = true;
                int ax = RT[ib + id * RTI.ItemStride + RTI.IF_Axis];
                if (ax == 1) c1++; else if (ax == 2) c2++; else if (ax == 3) c3++; else if (ax == 4) c4++;
                else if (ax == 5) c5++; else if (ax == 6) c6++; else if (ax == 7) c7++; else if (ax == 8) c8++;
                else if (ax == 9) c9++;
            }
        }

        static void GateUltra(ref RunSt s, ArrayView<int> RT, ArrayView<int> PT, ArrayView<int> TT, UltraCtx u)
        {
            int i = u.i;
            int iOff = i * UltraGpu.MaxCands;

            // 工程 ①: 血の代償
            int demand = GameLoop.GateBoons.CalcBloodDemand(s.pmax);
            if (TT[TTI.GateBlood] != 0 && s.lastStandActive == 0 && s.pmax - demand >= 1)
            {
                int over = 0;
                bool botBlood = RunFlow.BotDecideGateBlood(ref s, RT);
                int atkAdd = GameLoop.GateBoons.CalcBloodAtkBonus(demand);
                int afterMax = s.pmax - demand;
                int afterHp = s.php < afterMax ? s.php : afterMax;
                PutTileCand(u, i, 0, 1, AWI.TokGatePayBlood, -1.50f, 0.25f, -demand / 100f, atkAdd / 10f, afterHp / 100f, afterMax / 100f, 0f, 0f, 0f, 0f, botBlood);
                PutTileCand(u, i, 1, 0, AWI.TokGateRefuseBlood, -1.50f, 0.25f, 0f, 0f, s.php / 100f, s.pmax / 100f, 1f, 0f, 0f, 0f, !botBlood);
                int nOwn = UltraGpu.PutState(ref s, RT, u, i, ref over);
                int pick = UltraGpu.Decide(u, i, nOwn, 2, botBlood ? 0 : 1, UltraGpu.PortGate, over);
                s.drv.diagFlags |= pick == 0 ? 2 : 4;
                RunFlow.OfferGateBlood(ref s, pick == 0);
            }
            else { s.drv.diagFlags |= 8; RunFlow.OfferGateBlood(ref s, false); }

            // 工程 ②: 秘宝の炉心
            if (TT[TTI.GateRelic] != 0 && s.lastStandActive == 0 && s.nfx > 0)
            {
                int over = 0;
                int botRelic = RunFlow.BotDecideGateRelicIndex(ref s, RT);
                GateCountAxesLocal(ref s, RT, out int c1, out int c2, out int c3, out int c4, out int c5, out int c6, out int c7, out int c8, out int c9, out bool ownsSword);
                int flawPen = GameLoop.GateBoons.BotIgnitionFlawPenalty(c1, c2, c3, c6, c8);
                int ib = RT[RTI.O_Items], luckyId = RT[RTI.ID_LuckyCoin];
                int oPassIdx = u.UT[UTI.O_ItemPassIdx], oWpnTok = u.UT[UTI.O_WpnTokIdx];

                int maxR = UltraGpu.MaxCands - 1;
                int eligN = 0;
                bool botEligible = false;
                for (int k = 0; k < s.nfx; k++)
                {
                    int id = RunStOps.GetFx(ref s, k);
                    if (id <= 0 || id == s.equippedWeaponId) continue;
                    if ((RT[ib + id * RTI.ItemStride + RTI.IF_Flags] & RTI.FlagGate) == 0) continue;
                    if (k == botRelic) botEligible = true;
                    if (eligN < maxR) u.I[iOff + eligN++] = k;
                }

                if (eligN > 0)
                {
                    if (botRelic >= 0 && botEligible)
                    {
                        bool hasBot = false;
                        for (int q = 0; q < eligN; q++) if (u.I[iOff + q] == botRelic) { hasBot = true; break; }
                        if (!hasBot) u.I[iOff + eligN - 1] = botRelic;
                    }
                    int botCi = -1;
                    for (int ci = 0; ci < eligN; ci++)
                    {
                        int rIdx = u.I[iOff + ci];
                        int id = RunStOps.GetFx(ref s, rIdx);
                        int o = ib + id * RTI.ItemStride;
                        int fl = RT[o + RTI.IF_Flags];
                        int ax = RT[o + RTI.IF_Axis];
                        int rk = ax <= 0 ? GameLoop.GateBoons.KindNeutral : ax;
                        int rt = RT[o + RTI.IF_Rarity];
                        bool dead = (fl & RTI.FlagDeadVesca) != 0;
                        bool luckyNoSword = (id == luckyId && !ownsSword);
                        int before = rk == 1 ? c1 : rk == 2 ? c2 : rk == 3 ? c3 : rk == 4 ? c4
                                   : rk == 5 ? c5 : rk == 6 ? c6 : rk == 7 ? c7 : rk == 8 ? c8 : rk == 9 ? c9 : 0;
                        int sc = GameLoop.GateBoons.BotScoreRelicCandidate(rk, rt, dead, luckyNoSword, before);
                        float scF = sc / 40f; if (scF < -2f) scF = -2f; else if (scF > 2f) scF = 2f;
                        float bs = FX.Div(PassBot.BuyScore(ref s, id, RT, PT), 10f);
                        int pTok = u.UT[oPassIdx + id];
                        if (pTok <= 0) pTok = u.UT[oWpnTok + id * 2];
                        bool isBot = rIdx == botRelic;
                        if (isBot) botCi = ci;
                        PutTileCand(u, i, ci, rIdx, pTok, -1.50f, 0.50f, (rt + 1) / 4f, rk / 10f, before / 10f,
                            dead ? 1f : 0f, luckyNoSword ? 1f : 0f, bs, scF, 0f, isBot);
                    }
                    bool botRefuse = botRelic < 0;
                    if (botRefuse || botCi < 0) botCi = eligN;
                    float penF = -flawPen / 40f; if (penF < -2f) penF = -2f; else if (penF > 2f) penF = 2f;
                    PutTileCand(u, i, eligN, -1, AWI.TokGateRefuseRelic, -1.50f, 0.50f, 0f, 0f, 0f,
                        0f, 1f, 0f, penF, 0f, botRefuse);

                    int nOwn = UltraGpu.PutState(ref s, RT, u, i, ref over);
                    int pick = UltraGpu.Decide(u, i, nOwn, eligN + 1, botCi, UltraGpu.PortGate, over);
                    int chosenFx = (pick >= 0 && pick < eligN) ? u.I[iOff + pick] : -1;
                    if (chosenFx >= 0 && chosenFx < s.nfx) { s.drv.diagFlags |= 16; DiagGpu.RecordItemRemoved(u.Diag, RunStOps.GetFx(ref s, chosenFx)); }
                    // C# の OfferGateRelicAt(ownedIndex) ではなく GPU は fx の添字を直接渡す (junk は fx に入っていないため 1:1 対応)
                    RunFlow.OfferGateRelicAt(ref s, chosenFx, RT);
                }
                else RunFlow.OfferGateRelicAt(ref s, -1, RT);
            }
            else RunFlow.OfferGateRelicAt(ref s, -1, RT);

            // 工程 ③: 黄金の転送
            if (TT[TTI.GateTransfer] != 0 && s.lastStandActive == 0 && s.coins >= GameLoop.GateBoons.TransferMinGold)
            {
                int over = 0;
                GateCountAxesLocal(ref s, RT, out _, out _, out _, out _, out _, out _, out _, out _, out _, out bool ownsSword);
                bool botTrans = GameLoop.GateBoons.BotShouldPayTransfer(s.coins, 0, ownsSword);
                int sh = GameLoop.GateBoons.CalcTransferShield(s.coins);
                int ch = GameLoop.GateBoons.CalcTransferCharge(s.coins);
                PutTileCand(u, i, 0, 1, AWI.TokGatePayTransfer, -1.50f, 0.75f, -s.coins / 100f, sh / 30f, ch / 15f, ownsSword ? 1f : 0f, 0f, 0f, 0f, 0f, botTrans);
                PutTileCand(u, i, 1, 0, AWI.TokGateRefuseTransfer, -1.50f, 0.75f, s.coins / 100f, 0f, 0f, ownsSword ? 1f : 0f, 1f, 0f, 0f, 0f, !botTrans);
                int nOwn = UltraGpu.PutState(ref s, RT, u, i, ref over);
                int pick = UltraGpu.Decide(u, i, nOwn, 2, botTrans ? 0 : 1, UltraGpu.PortGate, over);
                if (pick == 0) s.drv.diagFlags |= 32;
                RunFlow.OfferGateTransfer(ref s, pick == 0);
            }
            else RunFlow.OfferGateTransfer(ref s, false);
        }

        /// <summary>RunFlow.TryUpgradeWeapon + 秘宝の並びの消耗品の位置 (KeepOnlyEquippedWeapon が前の段の武器を後ろから抜く・Junk.OnRemoveFx)。</summary>
        static void UpgradeWeapon(ref RunSt s, ArrayView<int> RT)
        {
            for (int k = 0; k < 2; k++)
            {
                int wc = RunFlow.WeaponUpgradeCost(ref s, RT);
                if (wc == int.MaxValue || s.weaponMaterials < wc || !RunFlow.TryUpgradeWeapon(ref s, false, RT)) break;
            }
        }

        static float TakeRestBonus(ref RunSt s)
        {
            if (s.nextRestHealBonusPct <= 0) return 0f;
            float b = FX.Div((float)s.nextRestHealBonusPct, 100f);
            s.nextRestHealBonusPct = 0;
            return b;
        }

        static int RestHeal(ref RunSt s, ArrayView<int> RT, ArrayView<int> ML, ArrayView<int> TT)
        {
            int fmOff = RT[RTI.O_FloorMod] + s.depth * RTI.FloorModStride;
            float ratio = FX.Add(Interop.IntAsFloat((uint)RT[fmOff + RTI.FM_RestHealBits]), TakeRestBonus(ref s));
            float metaMul = FX.Add(1f, FX.Div((float)RT[RTI.MB_RestHealPct], 100f));
            float hm = s.chal.diff != 0 ? Chal.HealMul(s.chal.debT, s.chal.bufT, s.chal.sinBits) : Tf(TT, TTI.HealMulBits);
            int heal = FX.Ceil(FX.Mul(FX.Mul(FX.Mul((float)s.pmax, ratio), hm), metaMul));
            s.php += heal;
            if (s.php > s.pmax) s.php = s.pmax;
            return ReturnToMapOrClear(ref s, TT, ML);
        }

        /// <summary>GameManager.RestHealMore: 物資 1 消費 (不足時は通常回復へフォールバック) → 最大 HP の 60% (+上乗せ) → 地図へ戻って 2 ターン (嵐待機HP・歩行不安定化+2・捕まれば戦闘へ)。</summary>
        static int RestHealMore(ref RunSt s, ArrayView<int> RT, ArrayView<int> TT, ArrayView<int> ML)
        {
            int provCost = TT[TTI.RestMoreProvision];
            if (provCost > 0 && s.provision < provCost) return RestHeal(ref s, RT, ML, TT);
            if (provCost > 0) RunFlow.ReduceProvision(ref s, provCost, RT);
            float ratio = FX.Add(Tf(TT, TTI.RestMoreRatioBits), TakeRestBonus(ref s));
            float hm = s.chal.diff != 0 ? Chal.HealMul(s.chal.debT, s.chal.bufT, s.chal.sinBits) : Tf(TT, TTI.HealMulBits);
            int heal = FX.Ceil(FX.Mul(FX.Mul((float)s.pmax, ratio), hm));
            s.php += heal;
            if (s.php > s.pmax) s.php = s.pmax;
            int r = ReturnToMapOrClear(ref s, TT, ML);
            if (r != 0 || s.phase != RunPhase.MapNavigation) return r;
            int b = s.map.layoutIdx * MLI.Stride;
            SetPerks(ref s.map, PerksOf(ref s, RT, TT));
            int ev = FreeMapGpu.PassTurnsExternal(ML, b, ref s, TT[TTI.RestMoreTurns], RT);
            s.map.rev0 |= s.map.knownMask;
            if ((ev & (int)FreeMapEvent.Died) != 0) { s.isRunActive = 0; s.phase = RunPhase.GameOver; return 0; }
            if ((ev & ((int)FreeMapEvent.FamiliarContact | (int)FreeMapEvent.Caught)) != 0) { s.phase = RunPhase.Combat; return HPursuer; }
            return 0;
        }
    }

    // =====================================================================
    //  層の入り (GameManager.EnterFloor)
    // =====================================================================
    public static class FloorEntry
    {
        public static int Enter(ref RunSt s, int layoutIdx, ArrayView<int> RT, ArrayView<int> TT, ArrayView<int> ML)
            => Enter(ref s, layoutIdx, RT, default, TT, ML, default);

        /// <summary>層に入る (s.currentFloor / s.depth は入る層)。 layoutIdx = その層の地図の番号 (ML・CPU で前もって作る)。</summary>
        public static int Enter(ref RunSt s, int layoutIdx, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> TT, ArrayView<int> ML, UltraCtx u)
        {
            s.tilesThisFloor = 0;
            // 挑戦カード: この層 (currentFloor=1..5) の入口で引く (GameManager.Floor.cs:88・ApplyEntryHeal より前)
            if (s.chal.diff != 0)
            {
                int slot = Chal.SlotOfLayer(s.currentFloor);
                int tier = Chal.ScheduleTier(s.chal.diff, slot);
                if (tier > 0)
                {
                    int nc = Chal.Deal(ref s, tier, RT, RK, out int d0, out int b0, out int d1, out int b1);
                    if (nc > 0)
                    {
                        int botPick = Chal.BotChoice(ref s, tier, d0, b0, d1, b1, nc, RT);
                        int pick = botPick;
                        if (nc >= 2 && u.mode != 0 && u.attLoaded != 0 && (u.attFlags & AWI.FlagChallenge) != 0)
                            pick = UltraGpu.Challenge(ref s, tier, slot, d0, b0, d1, b1, botPick, RT, u);
                        int chosenD = pick == 1 ? d1 : d0;
                        int chosenB = pick == 1 ? b1 : b0;
                        Chal.TakeCard(ref s, tier, chosenD, chosenB);
                    }
                    s.chal.sinBits |= 1 << (7 + slot);
                }
            }
            // 層を移ったら全回復 (GameManager.Floor.cs:95-99・挑戦カードの回復倍率が乗る)
            if (s.depth > TT[TTI.FarmFloor] && s.php < s.pmax) Chal.ApplyEntryHeal(ref s);
            // PassiveItemManager.OnFloorEnter:〈黄金色の封蝋〉
            if (RunStOps.Owns(ref s, RT[RTI.ID_GoldWax])) RunFlow.AddCoins(ref s, RT[RTI.C_RoadMoneyGold]);
            s.layerNormalFights = 0;
            if (s.depth == 8) return TileRoom.Stop(ref s, TileRoom.SDepth8);
            // MapManager.GenerateFloor (形は ML)・FreeMapSim の作り (係数は今の持ち物)
            s.map = default;
            s.tile.actMask = 0UL;
            FreeMapGpu.Init(ML, layoutIdx, ref s.map, TileRoom.PerksOf(ref s, RT, TT));
            s.map.rev0 |= s.map.knownMask;   // SyncFreeKnowledge
            // 前哨基地の回復 (GameManager.Floor.cs:141-177)
            int fmOff = RT[RTI.O_FloorMod] + s.depth * RTI.FloorModStride;
            int maxHpFlat = RT[fmOff + RTI.FM_MaxHpFlat], maxHpBonus = RT[fmOff + RTI.FM_MaxHpBonus];
            float hm = s.chal.diff != 0 ? Chal.HealMul(s.chal.debT, s.chal.bufT, s.chal.sinBits) : 1f;
            if (maxHpFlat != 0)
            {
                s.pmax += maxHpFlat;
                if (s.chal.diff == 0) s.php = s.pmax;
                else
                {
                    int miss = s.pmax - s.php;
                    int gained = miss > 0 ? FX.Ceil(FX.Mul((float)miss, hm)) : 0;
                    s.php = s.php + gained < s.pmax ? s.php + gained : s.pmax;
                }
            }
            else if (s.depth == 7)
            {
                if (s.chal.diff == 0) s.php = s.pmax;
                else
                {
                    int miss = s.pmax - s.php;
                    int gained = miss > 0 ? FX.Ceil(FX.Mul((float)miss, hm)) : 0;
                    s.php = s.php + gained < s.pmax ? s.php + gained : s.pmax;
                }
            }
            else
            {
                int heal = s.chal.diff == 0
                    ? FX.Ceil(FX.Mul((float)s.pmax, 0.30f))
                    : FX.Ceil(FX.Mul(FX.Mul((float)s.pmax, 0.30f), hm));
                s.php += heal;
                if (s.php > s.pmax) s.php = s.pmax;
            }
            if (maxHpBonus != 0)
            {
                s.pmax += maxHpBonus;
                if (s.pmax < 1) s.pmax = 1;
                if (s.php > s.pmax) s.php = s.pmax;
            }
            // 物資の補給 (1 層は満タンで始まるので足さない)
            if (s.depth != TT[TTI.FarmFloor])
            {
                int n = RT[RTI.C_RewardOutpost];
                if (RunStOps.Owns(ref s, RT[RTI.ID_NavSupplyTally])) n = FX.Ceil(FX.Mul((float)n, 1.5f));
                int pct = RT[RTI.MB_OutpostSupplyPct];
                if (pct > 0) n = (int)System.Math.Ceiling(n * (1.0 + pct / 100.0));
                RunFlow.SupplyProvision(ref s, n);
            }
            s.phase = RunPhase.MapNavigation;
            return 0;
        }
    }

    // =====================================================================
    //  ランの始まり (AutoRunner.RunOne → GameManager.StartNewRun)
    // =====================================================================
    public static class RunStart
    {
        /// <summary>ラン番号から層 0 の航行まで (難易度 0 互換ラッパー)。</summary>
        public static int Begin(ref RunSt s, ulong master, int runIndex, int layout0, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> TT, ArrayView<int> ML)
            => Begin(ref s, master, runIndex, layout0, 0, RT, RK, PT, TT, ML, default);

        /// <summary>ラン番号から層 0 の航行まで。 diff = 挑戦難易度 (0..10)。 layout0 = 層 0 の地図の番号 (ML)。</summary>
        public static int Begin(ref RunSt s, ulong master, int runIndex, int layout0, int diff, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> TT, ArrayView<int> ML, UltraCtx u)
        {
            s = default;
            s.chal.diff = diff < 0 ? 0 : (diff > Chal.MaxDifficulty ? Chal.MaxDifficulty : diff);
            RunRng.Init(ref s.rng, master, runIndex);
            int classType = RunRng.Range(ref s.rng, RK, GpuSim.RK.AutoRunner1, 0, 4);   // "AutoRunner.1" (職業の抽選)
            s.currentFloor = 0;
            s.depth = RunFlow.DepthOf(0);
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
            s.tile.enc = -1;
            int spark = RT[RTI.MB_SparkAxisId];
            if (spark >= 1 && spark <= 8) RunStOps.AddLockedAxis(ref s, spark);
            int sdOff = RT[RTI.O_StartDeck], sdN = RT[RTI.N_StartDeck];
            for (int i = 0; i < sdN; i++) RunStOps.PushDeck(ref s, RT[sdOff + i]);
            int cap = RT[RTI.C_ProvisionBaseMax] + RT[RTI.MB_ProvisionCapBonus];
            if (cap < 1) cap = 1;
            s.provisionCap = cap;
            s.provision = cap;
            s.playerClass = classType;
            int csOff = RT[RTI.O_ClassStarter] + classType * 2;
            int starterWpn = RT[csOff + 0], starterCons = RT[csOff + 1];
            RunStOps.AddCons(ref s, starterCons, 1);
            s.equippedDiceId = RT[RTI.ID_StartingDie];
            if (starterWpn > 0) { RunFlow.AddPassive(ref s, starterWpn, RT); s.equippedWeaponId = starterWpn; }
            // MetaBuffApplicator.ApplyToRunStart
            int hp = RT[RTI.C_BaseStartHp] + RT[RTI.MB_Hp];
            s.pmax = hp; s.php = hp;
            RunFlow.AddCoins(ref s, RT[RTI.MB_Gold]);
            // 〈開幕厳選〉: 開幕の秘宝 (提示は必ず offers 回引く・BOT = ChooseByBuyScore)
            for (int sp = 0; sp < TT[TTI.StartCount]; sp++)
            {
                int offers = TT[TTI.StartOffers + sp];
                BitSet512 ex = default; ulong o0 = 0UL; int cnt = 0;
                for (int o = 0; o < offers; o++)
                {
                    int id = PickStarting(ref s, ex, RT, RK, TT);
                    if (id < 0) return TileRoom.Stop(ref s, -id);
                    if (id > 0) { o0 = o0 | ((ulong)(uint)id << (cnt * 16)); cnt++; BitSet512.Set(ref ex, id); }
                }
                if (cnt == 0) break;   // プール枯渇
                int pick = PassBot.ChooseByBuyScore(ref s, o0, 0UL, cnt, RT, PT);
                if (pick < 0) return TileRoom.Stop(ref s, TileRoom.SStartSkip);
                if (pick > cnt - 1) pick = cnt - 1;
                DiagGpu.RecordPassiveOffer(ref s, o0, 0UL, cnt, pick, false, RT, u.Diag);
                RunFlow.AddPassive(ref s, PassBot.OfferAt(o0, 0UL, pick), RT);
            }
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
            // 囮罠 (GrantStartingMapTools: 0 個・TileTables が見張る)
            s.phase = RunPhase.RunStart;
            return FloorEntry.Enter(ref s, layout0, RT, RK, TT, ML, u);
        }

        /// <summary>GameManager.PickStartingPassive。 0 = 無し・負 = 見張り。</summary>
        static int PickStarting(ref RunSt s, BitSet512 alsoExclude, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> TT)
        {
            int nItems = RT[RTI.N_Items], ib = RT[RTI.O_Items];
            BitSet512 pool = default; bool any = false;
            for (int id = 1; id <= nItems; id++)
            {
                int o = ib + id * RTI.ItemStride;
                if (RT[o + RTI.IF_Cat] != 0 || (RT[o + RTI.IF_Flags] & RTI.FlagAllowed) == 0) continue;
                if (RunStOps.Owns(ref s, id) || RunStOps.HasSeen(ref s, id) || BitSet512.Get(ref alsoExclude, id)) continue;
                BitSet512.Set(ref pool, id); any = true;
            }
            if (!any) return 0;
            BitSet512 nar = LootPool.AxisNarrow(ref s, pool, GpuSim.RK.StartAxisCat, GpuSim.RK.StartAxisAx, 0, false, RT, RK);
            int got = LootPool.RarityPick(ref s, nar, -1, 0f, RT, RK);   // レア度の寄せは 0 (TileTables が見張る・0 でない値を渡すと Pow が GPU に入る)
            if (got <= 0) return 0;
            return CurseGpu.Maybe(ref s, got, ref pool, CurseGpu.LegChance(ref pool, -1, 0f, RT), ref alsoExclude, CurseGpu.KStart, RT, RK);   // [F-run] 〈呪物の賽〉(GameManager.Rewards.cs:464)
        }

        static int Rar(int id, ArrayView<int> RT) => RT[RT[RTI.O_Items] + id * RTI.ItemStride + RTI.IF_Rarity];
    }
}
