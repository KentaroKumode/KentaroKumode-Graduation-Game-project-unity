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
            bool smoke = RunStOps.Owns(ref s, RT[RTI.ID_NavSmokeBall]), sketch = RunStOps.Owns(ref s, RT[RTI.ID_NavMapSketch]);
            bool mirror = RunStOps.Owns(ref s, RT[RTI.ID_NavMirrorCharm]), night = RunStOps.Owns(ref s, RT[RTI.ID_NavNightRing]);
            bool bird = RunStOps.Owns(ref s, RT[RTI.ID_NavBirdCompass]), flag = RunStOps.Owns(ref s, RT[RTI.ID_NavOutpostFlag]);
            bool boots = RunStOps.Owns(ref s, RT[RTI.ID_NavOiledBoots]);
            int vision = TT[TTI.Vision]; if (night) vision = TT[TTI.NightVision];
            vision += TT[TTI.MetaVision];
            int famSee = TT[TTI.FamSee]; if (mirror) famSee = TT[TTI.MirrorFamSee];
            return FreeMapGpu.PackPerks(vision, famSee, TT[TTI.BeaconRange], bird, boots, boots, smoke, flag, sketch);
        }

        /// <summary>FreeMapSim.SetPerks (航行の操作の前に毎回): 煙玉・旗の回数は初めて持った時に 1 回だけ。</summary>
        public static void SetPerks(ref MapSt m, int pm)
        {
            if ((pm & 8) != 0 && m.smokeGranted == 0) { m.smokeLeft = 1; m.smokeGranted = 1; }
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
            if (gold <= 0) return gold;
            int meta = TT[TTI.SkipCash];
            if (meta > 0) gold = FX.Ceil(FX.Mul((float)gold, FX.Add(1f, FX.Div((float)meta, 100f))));
            return gold;
        }

        static ulong PutOffer(ulong o, int i, int id) => o | ((ulong)(uint)(id & 0xFFFF) << ((i & 3) * 16));

        /// <summary>GameManager.OfferPassiveChoice (BOT = ChooseOrSkip): 見送りなら換金・選んだら所持へ。</summary>
        static void OfferPassive(ref RunSt s, ulong o0, ulong o1, int n, ArrayView<int> RT, ArrayView<int> PT, ArrayView<int> TT, UltraCtx u)
        {
            if (n <= 0) return;
            int sg = SkipGold(ref s, o0, o1, n, RT, TT);   // [まとめ 9] 見送りの額 (Ultra の特徴と同じ値・乱数は引かない)
            int pick = PassBot.ChooseOrSkip(ref s, o0, o1, n, RT, PT, sg, u);
            if (pick < 0) { Gain(ref s, sg); return; }
            int at = pick; if (at > n - 1) at = n - 1;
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

        /// <summary>GameManager.GrantTreasureChestContents (宝箱の中身: ゴールド (整備盤)・素材 +1・品 1 つ)。</summary>
        static int ChestContents(ref RunSt s, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> TT, UltraCtx u)
        {
            int gold = 0;
            if (TT[TTI.ChestGold] != 0) { gold = (1 + s.depth / 2) * 3; if (gold < 1) gold = 1; }
            Gain(ref s, gold);
            s.weaponMaterials += 1;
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
            // 種類のプールが空なら混ぜたまま (本物: kindPool が空なら pool のまま)
            if (!kindHas) return Stop(ref s, SOffer);
            int minR = -1;
            if (s.nextLootMinRarity >= 0) { minR = s.nextLootMinRarity; s.nextLootMinRarity = -1; }
            if (wantPassive)
            {
                BitSet512 nar = LootPool.AxisNarrow(ref s, pp, GpuSim.RK.TreasureAxisCat, GpuSim.RK.TreasureAxisAx, 0, false, RT, RK);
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
                if (me >= 0 && FreeMapGpu.NodeType(ML, b, me) == TGate && FreeMapGpu.Bit(s.tile.actMask, me)) return Stop(ref s, SBossless);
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
            // MapManager.NoteFreeArrival: 使った印・中継点・視界を地図へ
            s.map.doneMask = FreeMapGpu.SetBit(s.map.doneMask, j);
            if (ty == TOutpost || ty == TDepot || ty == TShop) s.map.relaysMask = FreeMapGpu.SetBit(s.map.relaysMask, j);
            s.map.rev0 |= s.map.knownMask;
            int r = TerritoryTreasure(ref s, RT, RK, PT, TT, ML, u);
            if (r != 0) return r;
            // BeforeNodeEntered: 時限効果・秘宝の移動の効果 (無いことを TileTables が見張る)・歩数
            s.stepsSinceBattle++;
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
            if (ty == TShop) { s.tile.enc = j; s.phase = RunPhase.ShopVisit; return HShop; }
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
        {
            s.tile.stop = 0;
            int ph = s.phase;
            if (ph == RunPhase.TreasureOpen || ph == RunPhase.TrapTriggered) return ToMap(ref s, ML);   // ConfirmTileEvent
            if (ph == RunPhase.RestStop) return Rest(ref s, RT, PT, TT, ML);
            if (ph == RunPhase.ExchangeTile)
            {
                if (EventGpu.CanTradePassive(ref s, RT)) return Stop(ref s, SExchange);   // DoExchangeTile は移していない (地図に交換マスが出ない)
                return ToMap(ref s, ML);   // SkipExchangeTile
            }
            if (ph == RunPhase.GateRitual)
            {
                if (TT[TTI.SkipsAll] == 0)
                {
                    RunFlow.OfferGateBlood(ref s, TT[TTI.GateBlood] != 0);
                    RunFlow.OfferGateRelics(ref s, TT[TTI.GateRelic] != 0, RT, RK);
                    RunFlow.OfferGateTransfer(ref s, TT[TTI.GateTransfer] != 0, RT);
                }
                return ToMap(ref s, ML);   // CompleteGateRitual
            }
            if (ph == RunPhase.FloorClear) return ConfirmFloorClear(ref s, nextLayout, RT, TT, ML);
            if (ph == RunPhase.RiftChoice) { RunFlow.ChooseRiftFate(ref s, false); return 0; }
            return Stop(ref s, SPhase);
        }

        /// <summary>GameManager.ConfirmFloorClear (通行料・〈徒労〉の層を出たら消える形は TileTables が見張る)。</summary>
        static int ConfirmFloorClear(ref RunSt s, int nextLayout, ArrayView<int> RT, ArrayView<int> TT, ArrayView<int> ML)
        {
            if (s.depth >= TT[TTI.MaxFloor]) { s.isRunActive = 0; s.phase = RunPhase.Title; return 0; }   // ReturnToTitle
            s.currentFloor++;
            s.depth = RunFlow.DepthOf(s.currentFloor);
            s.bossDefeated = 0;
            if (s.depth >= 7 && TT[TTI.ToilIdx] >= 0) RunStOps.SetTimedDebuff(ref s, TT[TTI.ToilIdx], 0);
            return FloorEntry.Enter(ref s, nextLayout, RT, TT, ML);
        }

        // ── 休憩 (AutoRunner.Step の RestStop の枝) ──
        static int Rest(ref RunSt s, ArrayView<int> RT, ArrayView<int> PT, ArrayView<int> TT, ArrayView<int> ML)
        {
            float hpR = 1f;
            if (s.pmax > 0) hpR = FX.Div((float)s.php, (float)s.pmax);
            int cost = RunFlow.WeaponUpgradeCost(ref s, RT);
            bool greedy = s.tile.combatAverse == 0 && s.tile.bossNear != 0;
            bool rich = s.weaponMaterials >= unchecked(cost * 2);   // 本物と同じ桁あふれ (int.MaxValue * 2 = −2 → いつも true)
            bool canUp = cost != int.MaxValue && s.weaponMaterials >= cost;
            bool t4 = canUp && s.equippedWeaponId > 0 && RT[RT[RTI.O_Items] + s.equippedWeaponId * RTI.ItemStride + RTI.IF_WpnTier] == 3 && s.weaponPlus > 0;
            bool up;
            if (t4 && hpR > 0.25f) up = true;
            else if (rich && hpR > 0.30f) up = true;
            else if (greedy && hpR < 0.8f) up = false;
            else if (hpR <= 0.40f) up = false;
            else if (canUp) up = true;
            else up = false;
            bool hpEnough = hpR > 0.40f && !(greedy && hpR < 0.8f);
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
                // RestUpgrade: 強化できなければ回復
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
            bool hasMap = s.map.layoutIdx >= 0;
            bool hunted = hasMap && s.map.foeAlive != 0 && s.map.foeMode == FoeChase;
            if (hpR < 0.6f && hasMap && !hunted) return RestHealMore(ref s, RT, TT, ML);
            return RestHeal(ref s, RT, ML, TT);
        }

        /// <summary>RunFlow.TryUpgradeWeapon + 秘宝の並びの消耗品の位置 (KeepOnlyEquippedWeapon が前の段の武器を後ろから抜く・Junk.OnRemoveFx)。</summary>
        static void UpgradeWeapon(ref RunSt s, ArrayView<int> RT)
        {
            RunFlow.TryUpgradeWeapon(ref s, false, RT);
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
            int heal = FX.Ceil(FX.Mul(FX.Mul(FX.Mul((float)s.pmax, ratio), Tf(TT, TTI.HealMulBits)), metaMul));
            s.php += heal;
            if (s.php > s.pmax) s.php = s.pmax;
            return ReturnToMapOrClear(ref s, TT, ML);
        }

        /// <summary>GameManager.RestHealMore: 最大 HP の 60% (+上乗せ)・地図へ戻ってから 1 ターン (捕まれば戦闘へ)。</summary>
        static int RestHealMore(ref RunSt s, ArrayView<int> RT, ArrayView<int> TT, ArrayView<int> ML)
        {
            float ratio = FX.Add(Tf(TT, TTI.RestMoreRatioBits), TakeRestBonus(ref s));
            int heal = FX.Ceil(FX.Mul(FX.Mul((float)s.pmax, ratio), Tf(TT, TTI.HealMulBits)));
            s.php += heal;
            if (s.php > s.pmax) s.php = s.pmax;
            int r = ReturnToMapOrClear(ref s, TT, ML);
            if (r != 0 || s.phase != RunPhase.MapNavigation) return r;
            int b = s.map.layoutIdx * MLI.Stride;
            SetPerks(ref s.map, PerksOf(ref s, RT, TT));
            int ev = FreeMapGpu.PassTurnsExternal(ML, b, ref s, TT[TTI.RestMoreTurns]);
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
        /// <summary>層に入る (s.currentFloor / s.depth は入る層)。 layoutIdx = その層の地図の番号 (ML・CPU で前もって作る)。</summary>
        public static int Enter(ref RunSt s, int layoutIdx, ArrayView<int> RT, ArrayView<int> TT, ArrayView<int> ML)
        {
            s.tilesThisFloor = 0;
            // 層を移ったら全回復 (挑戦カードの倍率は 1・TileTables が見張る)
            if (s.depth > TT[TTI.FarmFloor] && s.php < s.pmax) s.php = s.pmax;
            // PassiveItemManager.OnFloorEnter:〈黄金色の封蝋〉
            if (RunStOps.Owns(ref s, RT[RTI.ID_GoldWax])) RunFlow.AddCoins(ref s, RT[RTI.C_RoadMoneyGold]);
            s.layerNormalFights = 0;
            if (s.depth == 8) return TileRoom.Stop(ref s, TileRoom.SDepth8);
            // MapManager.GenerateFloor (形は ML)・FreeMapSim の作り (係数は今の持ち物)
            s.map = default;
            s.tile.actMask = 0UL;
            FreeMapGpu.Init(ML, layoutIdx, ref s.map, TileRoom.PerksOf(ref s, RT, TT));
            s.map.rev0 |= s.map.knownMask;   // SyncFreeKnowledge
            // 前哨基地の回復
            int fmOff = RT[RTI.O_FloorMod] + s.depth * RTI.FloorModStride;
            int maxHpFlat = RT[fmOff + RTI.FM_MaxHpFlat], maxHpBonus = RT[fmOff + RTI.FM_MaxHpBonus];
            if (maxHpFlat != 0) { s.pmax += maxHpFlat; s.php = s.pmax; }
            else if (s.depth == 7) s.php = s.pmax;
            else
            {
                int heal = FX.Ceil(FX.Mul((float)s.pmax, 0.30f));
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
        /// <summary>ラン番号から層 0 の航行まで。 layout0 = 層 0 の地図の番号 (ML)。</summary>
        public static int Begin(ref RunSt s, ulong master, int runIndex, int layout0, ArrayView<int> RT, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> TT, ArrayView<int> ML)
        {
            s = default;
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
            // 囮罠 (GrantStartingMapTools: 2 個・TileTables が見張る)
            int lureCid = RT[RTI.ID_LureCons];
            if (lureCid >= 0) RunStOps.AddCons(ref s, lureCid, 2);
            s.phase = RunPhase.RunStart;
            return FloorEntry.Enter(ref s, layout0, RT, TT, ML);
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
