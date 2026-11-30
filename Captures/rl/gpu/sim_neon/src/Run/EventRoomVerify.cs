// 段取り 5 (流れ F・担当 ev): イベントの部屋の表 (EV)・本物の側の記録の足し (付け札・Capture の続き)・区切りの突き合わせ (--verify-ev)。
//   --verify-ev <記録> [ラン数の上限]   記録は --run-ref <seed> <n> <file> --full (この写しの RunRef で取った物)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using ILGPU;
using ILGPU.Runtime;
using GameLoop;
using EventSystem;
using AutoTest;

namespace GpuSim
{
    public static class EventRoomTables
    {
        public static int[] EV;
        public static readonly List<string> EnemyNames = new List<string>();
        /// <summary>全体の効果の番号 → 本物の EventEffect (EventTables.EncodeEffect と同じ並び)。</summary>
        public static readonly List<EventEffect> EffObjs = new List<EventEffect>();
        public static readonly Dictionary<EventEffect, int> ChOfTopEffect = new Dictionary<EventEffect, int>(ReferenceEqualityComparer.Instance);
        const BindingFlags PS = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        const BindingFlags PI = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        static int FB(float f) => BitConverter.SingleToInt32Bits(f);
        static float C(Type t, string n)
        {
            var f = t.GetField(n, PS) ?? throw new Exception("EventRoomTables: 定数が無い: " + t.Name + "." + n);
            return Convert.ToSingle(f.IsLiteral ? f.GetRawConstantValue() : f.GetValue(null));
        }

        /// <summary>RunTables・EventTables・PassBotTables・ShopBotTables の後 (学習を読んだ後) に呼ぶ。</summary>
        public static void Build(AutoRunner ar)
        {
            var ET = EventTables.EvTbl;
            var all = EventDatabase.All;
            var buf = new List<int>(new int[EVI.H_N]);
            int Add(IList<int> d) { int o = buf.Count; buf.AddRange(d); return o; }

            // ── 見張り (移していない設定) ──
            if (GameManager.SuppressConvictionChain) throw new Exception("[F-ev] SuppressConvictionChain");
            if ((bool)(typeof(AutoRunner).GetField("ablateEvent", PI)?.GetValue(ar) ?? false)) throw new Exception("[F-ev] ablateEvent");
            if ((bool)(typeof(AutoRunner).GetProperty("IsUltraMacroActive", PI | PS)?.GetValue(ar) ?? false)) throw new Exception("[F-ev] Ultra");
            if ((bool)(typeof(AutoRunner).GetField("terminalsLeaveDeck", PI)?.GetValue(ar) ?? false)) throw new Exception("[F-ev] terminalsLeaveDeck");
            if (ConvictionSystem.StageTruth != 4) throw new Exception("[F-ev] StageTruth != 4");
            if (EventEffectExecutor.DieSwapChoices != 2) throw new Exception("[F-ev] DieSwapChoices != 2");
            if (MetaProgression.MetaDebuffApplicator.GetConsumableCarryCap() > 0) throw new Exception("[F-ev] 消耗品の持てる数の上限 (〈浅い鞄〉) は移していない");
            int skipPct = MetaProgression.MetaBuffApplicator.GetSkipCashPct();
            foreach (int g in new[] { 15, 22, 35, 50, 30, 44, 70, 100 })
            {
                int want = g; if (skipPct > 0) want = FX.Ceil(g * (1f + skipPct / 100f));
                if (MetaProgression.MetaDebuffApplicator.ApplySkipGold(g) != want) throw new Exception("[F-ev] 見送りの額に挑戦カードが掛かっている");
            }
            var tc = CombatSystem.TerminalCards.All;
            if (tc.Count != RunTables.RT[RTI.N_Terms]) throw new Exception("[F-ev] 端子の数が表と違う");
            for (int i = 0; i < tc.Count; i++) if (RunTables.TermIdByName[tc[i].id] != i) throw new Exception("[F-ev] 端子の並びが表と違う: " + tc[i].id);

            // ── 優先の確率 (EventDatabase.GetPriorityChance・流れ D の表は 3 件を 1.0 にしていた) ──
            var gpc = typeof(EventDatabase).GetMethod("GetPriorityChance", PS);
            for (int ei = 0; ei < all.Count; ei++)
                ET[ET[ETI.O_Events] + ei * ETI.EvStride + ETI.EV_PrioChanceBits] = FB((float)gpc.Invoke(null, new object[] { all[ei].name }));

            // ── 頭 ──
            var sc = typeof(EventChoiceScorer); var fmp = typeof(MapSystem.FreeMove.FreeMapParams); var ew = typeof(EventWeights);
            buf[EVI.K_Explore] = FB(PolicyParameters.Current.eventExplorationRate);
            buf[EVI.K_AimEnd2] = (bool)typeof(AutoRunner).GetField("aimEnd2", PI).GetValue(ar) ? 1 : 0;
            buf[EVI.K_BlockCredit] = FB(AutoRunner.BlockCreditRatio);
            buf[EVI.K_HpPerSupply] = FB((float)MapSystem.FreeMove.FreeMapParams.HpPerSupply);
            buf[EVI.K_FoeNear] = MapSystem.FreeMove.FreeMapParams.FoeNearHops;
            buf[EVI.K_Detect] = MapSystem.FreeMove.FreeMapParams.DetectRange;
            buf[EVI.K_MoveSupply] = MapSystem.FreeMove.FreeMapParams.MoveSupply;
            buf[EVI.K_FrontEvery] = FB((float)MapSystem.FreeMove.FreeMapParams.FrontEvery);
            buf[EVI.K_LiftW] = FB(EventChoiceScorer.LearnedLiftWeight);
            buf[EVI.K_TermPtPrice] = FB(GameManager.TerminalShopPriceCommon / 2f);
            buf[EVI.K_RemovePrice] = GameManager.TerminalRemoveBasePrice;
            buf[EVI.K_MinDeck] = CombatSystem.TerminalCards.MinDeckSize;
            buf[EVI.K_ObsCopyHeld] = ObservatoryState.CopyHeld ? 1 : 0;
            buf[EVI.K_DieSwapN] = EventEffectExecutor.DieSwapChoices;
            buf[EVI.K_StormRules] = GameHooks.StormEnabled ? 1 : 0;
            buf[EVI.K_PursChased] = FB(EventWeights.PursuitChasedMul); buf[EVI.K_PursNear] = FB(EventWeights.PursuitNearMul);
            buf[EVI.K_MapLowMul] = FB(EventWeights.MapLowMul);
            buf[EVI.K_MatSomeAt] = EventWeights.MaterialSomeAt; buf[EVI.K_MatSomeMul] = FB(EventWeights.MaterialSomeMul);
            buf[EVI.K_MatManyAt] = EventWeights.MaterialManyAt; buf[EVI.K_MatManyMul] = FB(EventWeights.MaterialManyMul);
            buf[EVI.K_SkipPct] = skipPct;
            buf[EVI.N_Terms] = tc.Count;
            if (GameManager.SuppressEvents) throw new Exception("[F-ev] SuppressEvents");
            int AshIdx(string nm) { for (int i = 0; i < all.Count; i++) if (all[i].name == nm) return i; return -1; }
            buf[EVI.K_AshFirst] = AshIdx(AshBaseEvent.FirstName); buf[EVI.K_AshRevisit] = AshIdx(AshBaseEvent.RevisitName);
            buf[EVI.K_AshDepth] = MapSystem.FreeMove.AshBase.Depth; buf[EVI.K_ObsChance] = FB(GameManager.ObservatoryChance);
            buf[EVI.K_Tent] = RunTables.ItemIdByName[ItemIds.MacroTent]; buf[EVI.K_TentActions] = GameManager.TentActions;
            buf[EVI.K_InstTake] = MapSystem.FreeMove.FreeMapParams.InstabilityTake; buf[EVI.K_InstWin] = MapSystem.FreeMove.FreeMapParams.InstabilityWin;
            buf[EVI.K_Vane] = RunTables.ItemIdByName[ItemIds.MacroVane]; buf[EVI.K_VaneGold] = GameManager.VaneGold; buf[EVI.K_VaneCalm] = GameManager.VaneCalm;
            if (MapSystem.FreeMove.Instability.PartOf(MapSystem.FreeMove.InstabilitySource.Relic) != MapSystem.FreeMove.Instability.PartTake
                || MapSystem.FreeMove.Instability.PartOf(MapSystem.FreeMove.InstabilitySource.EventGain) != MapSystem.FreeMove.Instability.PartTake
                || MapSystem.FreeMove.Instability.PartOf(MapSystem.FreeMove.InstabilitySource.Battle) != MapSystem.FreeMove.Instability.PartTake
                || MapSystem.FreeMove.Instability.PointsOf(MapSystem.FreeMove.InstabilitySource.Relic, 2) != 2 * MapSystem.FreeMove.FreeMapParams.InstabilityTake)
                throw new Exception("[F-ev] 不安定化の点の作りが変わった");

            // ── 値段の定数 (EventChoiceScorer の private const を読む・定数どうしの掛け算は本物と同じく C# で畳んだ値) ──
            var v = new int[EVI.V_N];
            void V(int k, string n) => v[k] = FB(C(sc, n));
            V(EVI.V_PricePass, "PRICE_PASSIVE"); V(EVI.V_PriceCons, "PRICE_CONSUMABLE"); V(EVI.V_PriceHp, "PRICE_HP"); V(EVI.V_PriceMat, "PRICE_MATERIAL");
            V(EVI.V_PriceProvMin, "PRICE_PROVISION_MIN"); V(EVI.V_HpLoss, "HP_LOSS_PREMIUM"); v[EVI.V_ProvLow] = (int)C(sc, "PROVISION_LOW");
            V(EVI.V_TurnPatrol, "V_TURN_FOE_PATROL"); V(EVI.V_TurnNoFoe, "V_TURN_NO_FOE"); V(EVI.V_TurnChased, "V_TURN_CHASED");
            V(EVI.V_CaughtBody, "V_CAUGHT_BODY"); V(EVI.V_CaughtFam, "V_CAUGHT_FAMILIAR"); V(EVI.V_Timed, "TIMED_VS_CONSUMABLE");
            V(EVI.V_GainFlag, "V_GAIN_FLAG"); V(EVI.V_DiscFlag, "V_DISC_FLAG"); V(EVI.V_Armor, "V_ARMOR_DUR"); V(EVI.V_Combat, "V_COMBAT"); V(EVI.V_Elite, "V_ELITE");
            V(EVI.V_Lethal, "V_LETHAL_VETO"); V(EVI.V_Unavail, "V_UNAVAILABLE"); V(EVI.V_ObsCopy, "V_OBSERVATORY_COPY");
            V(EVI.V_Reveal, "V_REVEAL_POINT"); V(EVI.V_Scout, "V_SCOUT_POINT"); V(EVI.V_Supply, "V_SUPPLY_POINT"); V(EVI.V_ShakeChased, "V_SHAKE_CHASED");
            V(EVI.V_ShakeNear, "V_SHAKE_NEAR"); V(EVI.V_PushPatrol, "V_PUSH_PATROL"); V(EVI.V_FrontStep, "V_FRONT_STEP"); V(EVI.V_OfferExtra, "V_OFFER_PER_EXTRA");
            V(EVI.V_Trade, "V_TRADE"); V(EVI.V_Forge, "V_FORGE"); V(EVI.V_ShopAhead, "V_SHOP_INCOME_AHEAD"); V(EVI.V_RestUse, "V_REST_BONUS_USE");
            // 本物の式の中の定数どうしの掛け算 (C# が畳む): V_GAIN_FLAG * 0.3f・V_COMBAT * 2.0f・V_ELITE * 1.6f・-V_CAUGHT_BODY * V_SHAKE_CHASED・-V_TURN_CHASED・0.5f * V_CAUGHT_BODY
            //   const を名前で読んだ値で同じ式を CPU で計算する (畳み方は IEEE の float 1 回の掛け算で同じ)。 下の自己検査で本物の const と突き合わせる
            float gf = C(sc, "V_GAIN_FLAG"), cb = C(sc, "V_CAUGHT_BODY");
            v[EVI.V_FlagOwned] = FB(gf * 0.3f); v[EVI.V_Combat2] = FB(C(sc, "V_COMBAT") * 2.0f); v[EVI.V_Elite16] = FB(C(sc, "V_ELITE") * 1.6f);
            v[EVI.V_ShakeBody] = FB(-cb * C(sc, "V_SHAKE_CHASED")); v[EVI.V_PushChased] = FB(-C(sc, "V_TURN_CHASED")); v[EVI.V_PullBody] = FB(0.5f * cb);
            if (gf * 0.3f != 30.0f * 0.3f || -cb * C(sc, "V_SHAKE_CHASED") != -(-18.0f) * 0.6f || C(sc, "V_ELITE") * 1.6f != -22.0f * 1.6f)
                throw new Exception("[F-ev] 値段の定数が変わった (畳んだ値の見直し)");
            buf[EVI.O_V] = Add(v);

            // ── 選択肢・イベント・効果 ──
            var leaveKw = (string[])typeof(AutoRunner).GetField("LeaveKeywords", PS).GetValue(null);
            int nCh = 0; foreach (var ev in all) nCh += ev.choices?.Count ?? 0;
            var chA = new int[nCh * EVI.ChStride]; var evA = new int[all.Count * EVI.EvStride];
            EffObjs.Clear(); ChOfTopEffect.Clear();
            int gc = 0;
            for (int ei = 0; ei < all.Count; ei++)
            {
                var ev = all[ei];
                int efl = 0;
                if (AshBaseEvent.IsBase(ev)) efl |= EVI.EF_Ash;
                if (ev.name == GameManager.ObservatoryEventName || ev.name == GameManager.ObservatoryRevisitEventName || ev.name == GameManager.ObservatoryRevisitCopyEventName) efl |= EVI.EF_Obs;
                for (int ci = 0; ci < (ev.choices?.Count ?? 0); ci++, gc++)
                {
                    var ch = ev.choices[ci];
                    if (ET[ET[ETI.O_Events] + ei * ETI.EvStride + ETI.EV_ChOff] + ci != gc) throw new Exception("[F-ev] 選択肢の番号が EventTables と違う");
                    int cf = 0;
                    string txt = ch?.text ?? "";
                    foreach (var kw in leaveKw) if (txt.Contains(kw)) { cf |= EVI.CF_Leave; break; }
                    if (ch != null && ch.Has(EventEffectType.GainTruth)) cf |= EVI.CF_Truth;
                    if (ch?.effects != null)
                    {
                        // EventTables.EncodeEffect と同じ並び: 選択肢の頭の効果を続けて置き、 分岐の中は頭の効果ごとに後ろへ
                        int top = EffObjs.Count;
                        foreach (var e in ch.effects) { EffObjs.Add(e); if (e != null) ChOfTopEffect[e] = gc; }
                        foreach (var e in ch.effects)
                        {
                            if (e == null) continue;
                            if (e.postCombat) cf |= EVI.CF_Post;
                            if (!e.postCombat && IsNav(e.type)) cf |= EVI.CF_Nav;
                            if (e.type == EventEffectType.ObservatoryTakeCopy) efl |= EVI.EF_Obs;
                            if ((e.type == EventEffectType.Probability || e.type == EventEffectType.DieRoll) && e.branches != null)
                                foreach (var br in e.branches) if (br != null) foreach (var sub in br) EffObjs.Add(sub);
                        }
                        if (ET[ET[ETI.O_Choices] + gc * ETI.ChStride + ETI.CH_EffOff] != top) throw new Exception("[F-ev] 効果の番号が EventTables と違う: " + ev.name);
                    }
                    chA[gc * EVI.ChStride + EVI.CS_Flags] = cf;
                    chA[gc * EVI.ChStride + EVI.CS_Turn] = ch?.TurnCost ?? 0;
                    chA[gc * EVI.ChStride + EVI.CS_Lift] = FB(EventChoiceLearningStats.GetLearnedLift(ev.id, ci));
                }
                evA[ei * EVI.EvStride + EVI.ES_Flags] = efl;
            }
            int nEff = (ET.Length - ET[ETI.O_Effects]) / ETI.EffStride;
            if (EffObjs.Count != (ET[ETI.O_Branches] - ET[ETI.O_Effects]) / ETI.EffStride) throw new Exception($"[F-ev] 効果の数が EventTables と違う ({EffObjs.Count})");
            var efA = new int[EffObjs.Count];
            for (int i = 0; i < EffObjs.Count; i++)
            {
                var e = EffObjs[i];
                if (e == null) continue;
                if (ET[ET[ETI.O_Effects] + i * ETI.EffStride + ETI.EF_Type] != (int)e.type) throw new Exception("[F-ev] 効果の種類が EventTables と違う: " + i);
                if (!string.IsNullOrEmpty(e.param)) efA[i] |= EVI.FF_HasParam;
            }
            buf[EVI.O_Ch] = Add(chA); buf[EVI.O_Ev] = Add(evA); buf[EVI.O_Eff] = Add(efA);

            // ── FloorManager.PickEnemy の候補 (深さ 0..8) ──
            EnemyNames.Clear();
            int EId(string id) { int k = EnemyNames.IndexOf(id); if (k < 0) { EnemyNames.Add(id); k = EnemyNames.Count - 1; } return k; }
            var isBossOnly = typeof(FloorManager).GetMethod("IsBossOnly", PS);
            bool BossOnly(CombatSystem.EnemyData e) => (bool)isBossOnly.Invoke(null, new object[] { e });
            var enHead = new int[9 * 4]; var enList = new List<int>();
            var lists = new List<(List<int>, List<int>)>();
            for (int d = 0; d <= 8; d++)
            {
                var cand = CombatSystem.EnemyDatabase.GetByFloorRange(Math.Max(1, d - 2), d);
                cand?.RemoveAll(e => BossOnly(e) || e.elite);
                if (cand == null || cand.Count == 0) { cand = CombatSystem.EnemyDatabase.GetByFloor(d); cand?.RemoveAll(e => BossOnly(e) || e.elite); }
                var nw = CombatSystem.EnemyDatabase.GetNewOnFloor(d); nw?.RemoveAll(e => BossOnly(e) || e.elite);
                lists.Add(((cand ?? new List<CombatSystem.EnemyData>()).Select(e => EId(e.id)).ToList(), (nw ?? new List<CombatSystem.EnemyData>()).Select(e => EId(e.id)).ToList()));
            }
            int enBase = buf.Count + enHead.Length;
            for (int d = 0; d <= 8; d++)
            {
                enHead[d * 4] = enBase + enList.Count; enHead[d * 4 + 1] = lists[d].Item1.Count; enList.AddRange(lists[d].Item1);
                enHead[d * 4 + 2] = enBase + enList.Count; enHead[d * 4 + 3] = lists[d].Item2.Count; enList.AddRange(lists[d].Item2);
            }
            buf[EVI.O_Enemy] = Add(enHead); Add(enList);

            // ── AutoRunner.EstimateFloorMaxHit の素の値 (ブロックの差し引きは GPU) ──
            var hit = new int[9]; var tmp = new RunState();
            for (int d = 0; d <= 8; d++)
            {
                int ord = d == 0 ? 0 : d == 1 ? 1 : d <= 3 ? 2 : d <= 5 ? 3 : d == 6 ? 4 : 5;
                tmp.currentFloor = ord;
                hit[d] = tmp.Depth == d ? AutoRunner.EstimateFloorMaxHit(tmp) : 0;
            }
            buf[EVI.O_Hit] = Add(hit);

            // ── EquippedDie.AllIds() の並び (最初の賽は -1 = 提示に出さない) ──
            var dies = EquippedDie.AllIds();
            buf[EVI.N_DieAll] = dies.Count;
            buf[EVI.O_DieAll] = Add(dies.Select(id => id == ItemIds.StartingDie ? -1 : RunTables.DieIdByName[id]).ToList());
            // ── 賽の面 (EventTables の面の表は 7 面で切れているので持ち直す: 賽ごとに [位置, 数]・面の並び) ──
            int nD = RunTables.RT[RTI.N_Dice];
            var dHead = new int[nD * 2]; var dFaces = new List<int>();
            int dBase = buf.Count + dHead.Length;
            for (int d = 0; d < nD; d++)
            {
                var f = EquippedDie.FacesOf(RunTables.NameByDieId[d]) ?? new int[0];
                dHead[d * 2] = dBase + dFaces.Count; dHead[d * 2 + 1] = f.Length; dFaces.AddRange(f);
            }
            buf[EVI.O_Faces] = Add(dHead); Add(dFaces);
            EV = buf.ToArray();
        }

        /// <summary>本物の側 (記録) 用: 選択肢の頭の効果 → 全体の選択肢の番号 だけを作る。</summary>
        public static void BuildChMap()
        {
            ChOfTopEffect.Clear();
            int gc = 0;
            foreach (var ev in EventDatabase.All)
                for (int ci = 0; ci < (ev.choices?.Count ?? 0); ci++, gc++)
                    if (ev.choices[ci]?.effects != null) foreach (var e in ev.choices[ci].effects) if (e != null) ChOfTopEffect[e] = gc;
        }

        public static bool IsNav(EventEffectType t) => t == EventEffectType.RevealMap || t == EventEffectType.RevealEncounters || t == EventEffectType.RevealSupplies
            || t == EventEffectType.ShakeOffPursuer || t == EventEffectType.PushPursuer || t == EventEffectType.PullPursuer || t == EventEffectType.Shortcut || t == EventEffectType.ShiftFront;
    }

    /// <summary>本物の側: イベントの部屋の状態を RunSt.ev へ写す (Capture の続き) と、 EventEncounter の行の付け札 (地図の事実)。</summary>
    public static class EventRoomRef
    {
        const BindingFlags P = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        static FieldInfo _resF, _bossF, _evcF, _gainF, _lastF, _stuckF, _rngF;
        static bool _ok;
        static void Init()
        {
            if (_ok) return;
            var g = typeof(GameManager); var a = typeof(AutoRunner);
            _resF = g.GetField("eventChoiceResolved", P); _bossF = g.GetField("_bossAfterAshBase", P); _evcF = g.GetField("returnToMapAfterEventCombat", P); _gainF = g.GetField("_eventGainCounted", P);
            _lastF = a.GetField("_lastResolvedEvent", P); _stuckF = a.GetField("_eventStuckCount", P); _rngF = a.GetField("_rng", P);
            if (_resF == null || _bossF == null || _evcF == null || _gainF == null || _lastF == null || _stuckF == null || _rngF == null) throw new Exception("[F-ev] 本物の欄が見つからない");
            _ok = true;
        }

        static int EvIdx(EventDefinition d) => d != null && EventTables.EvIdxById.TryGetValue(d.id, out int i) ? i : -1;

        // AutoRunner._rng (System.Random(seed)) が何回引かれたか: CompatPrng(seed) を進めて中の状態と合う回数を探す
        static int _tSeed = int.MinValue, _tK; static CompatPrng _tP;
        static int[] RandomState(Random r, out int inext, out int inextp)
        {
            var impl = typeof(Random).GetField("_impl", P).GetValue(r);
            var prngF = impl.GetType().GetField("_prng", P);
            object prng = prngF != null ? prngF.GetValue(impl) : impl;
            var t = prng.GetType();
            inext = (int)t.GetField("_inext", P).GetValue(prng); inextp = (int)t.GetField("_inextp", P).GetValue(prng);
            return (int[])t.GetField("_seedArray", P).GetValue(prng);
        }
        static bool Same(ref CompatPrng p, int[] sa, int inext, int inextp)
        {
            if (p.inext != inext || p.inextp != inextp) return false;
            for (int i = 0; i < 56; i++) if (CompatPrng.GetS(ref p, i) != sa[i]) return false;
            return true;
        }
        static int TieDraws(Random r, int seed)
        {
            var sa = RandomState(r, out int inext, out int inextp);
            if (seed != _tSeed) { _tSeed = seed; _tK = 0; CompatPrng.Init(ref _tP, seed); }
            for (int tries = 0; tries < 2; tries++)
            {
                var p = _tP; int k = _tK;
                for (int step = 0; step < 400; step++)
                {
                    if (Same(ref p, sa, inext, inextp)) { _tP = p; _tK = k; return k; }
                    CompatPrng.InternalSample(ref p); k++;
                }
                _tK = 0; CompatPrng.Init(ref _tP, seed);
            }
            return -1;
        }

        /// <summary>RunRefHarness.Capture の続き ([F-ev] の 1 行から呼ぶ)。</summary>
        public static void Fill(ref RunSt s, GameManager gm)
        {
            Init();
            if (EventRoomTables.ChOfTopEffect.Count == 0) EventRoomTables.BuildChMap();
            var r = gm.Run; var ee = EventEncounter.Instance; var ar = ShopRef.Runner;
            if (r?.seenOnceEvents != null)
                foreach (var sid in r.seenOnceEvents) if (EventTables.EvIdxById.TryGetValue(sid, out int sei)) RunStOps.SetSeenEv(ref s, sei);
            s.ev.currentEvId = EvIdx(ee?.Current);
            s.ev.resolved = (bool)_resF.GetValue(gm) ? 1 : 0;
            s.ev.bossAsh = (bool)_bossF.GetValue(gm) ? 1 : 0;
            s.ev.evCombat = (bool)_evcF.GetValue(gm) ? 1 : 0;
            s.ev.gainCounted = (bool)_gainF.GetValue(gm) ? 1 : 0;
            s.ev.pendTurns = ee != null ? ee.PendingTurns : 0;
            s.ev.nav0 = s.ev.nav1 = -1; s.ev.postCh = -1;
            if (ee != null)
            {
                foreach (var e in ee.PendingNav)
                {
                    int ch = EventRoomTables.ChOfTopEffect.TryGetValue(e, out int c) ? c : -3;
                    if (ch == s.ev.nav0 || ch == s.ev.nav1) continue;
                    if (s.ev.nav0 == -1) s.ev.nav0 = ch; else if (s.ev.nav1 == -1) s.ev.nav1 = ch; else s.ev.nav1 = -2;
                }
                if (ee.PendingPostCombatEffects != null && ee.PendingPostCombatEffects.Count > 0)
                    s.ev.postCh = EventRoomTables.ChOfTopEffect.TryGetValue(ee.PendingPostCombatEffects[0], out int c) ? c : -3;
            }
            s.ev.ashRevisit = AshBaseEvent.AshKingBeatenEver() ? 1 : 0;
            s.ev.lastRes = -1; s.ev.tieSeed = 0; s.ev.tieDraws = 0;
            if (ar != null)
            {
                s.ev.lastRes = EvIdx(_lastF.GetValue(ar) as EventDefinition);
                s.ev.stuck = (int)_stuckF.GetValue(ar);
                s.ev.tieSeed = SimKernel.Range(0, int.MaxValue, SimKernel.Draw(s.rng.salt, RunTables.RKTable[RK.AutoRunEventTiebreak], GameRng.RunIndex));
                s.ev.tieDraws = TieDraws((Random)_rngF.GetValue(ar), s.ev.tieSeed);
            }
        }

        /// <summary>EventEncounter の行の付け札: 地図の事実 (EvMap)。</summary>
        public static string Tag(GameManager gm)
        {
            var sim = gm.FreeMap; var m = new EvMap();
            if (sim != null)
            {
                int f = EventRoom.MMap;
                if (sim.FoeAlive) f |= EventRoom.MFoe;
                var eta = sim.Eta(); if (eta.Valid) { f |= EventRoom.MEta; m.etaTurns = eta.turns; m.etaWho = eta.who; }
                if (sim.OutsideFoeReach) f |= EventRoom.MOutside;
                if (sim.StormMode) f |= EventRoom.MStorm;
                if (sim.InStorm(sim.Me)) f |= EventRoom.MInStorm;
                if (sim.Weather != MapSystem.FreeMove.WeatherKind.None) f |= EventRoom.MWeather;
                if (sim.FrontArrived) f |= EventRoom.MFrontArrived;
                if (double.IsNegativeInfinity(sim.Front)) f |= EventRoom.MFrontNegInf;
                if (sim.Me >= 0 && sim.InFront(sim.Me)) f |= EventRoom.MInFront;
                if (sim.InstabilityMode) f |= EventRoom.MInstMode;
                if (sim.KnownFraction < EventWeights.MapLowFraction) f |= EventRoom.MMapLow;
                m.flags = f;
                var d = sim.HopsFrom(sim.Me);
                m.hopsFoe = sim.FoeNode >= 0 && sim.FoeNode < d.Length ? d[sim.FoeNode] : int.MaxValue;
                m.toGoal = sim.HopsFrom(sim.Layout.goal)[sim.Me];
                for (int rg = 1; rg <= 8; rg++)
                {
                    int fk = 0, fs = 0;
                    for (int i = 0; i < d.Length; i++) { if (d[i] <= rg && !sim.Known[i]) fk++; if (d[i] <= rg && !sim.Scouted[i]) fs++; }
                    m.reveal |= (ulong)Math.Min(255, fk) << ((rg - 1) * 8); m.scout |= (ulong)Math.Min(255, fs) << ((rg - 1) * 8);
                }
                var map = MapSystem.MapManager.Instance?.CurrentMap;
                if (map != null)
                    foreach (var node in map.GetAllNodes())
                        if (node != null && node.index >= 0 && node.index < sim.Known.Length && !node.visited && !sim.Known[node.index]
                            && (node.type == MapSystem.TileType.Shop || node.type == MapSystem.TileType.Rest)) m.supplies++;
            }
            return $";evm={m.flags},{m.etaTurns},{m.etaWho},{m.hopsFoe},{m.toGoal},{m.supplies},{m.reveal},{m.scout}";
        }

        static string _resolved = "";
        static bool _hooked;
        /// <summary>選んだ選択肢を覚える (EventEncounter.OnEventResolved)。 次の行の付け札に ;evr= で出す。</summary>
        public static void Hook()
        {
            if (_hooked || EventEncounter.Instance == null) return;
            _hooked = true;
            EventEncounter.Instance.OnEventResolved += (choice, res) =>
            {
                var cur = EventEncounter.Instance.Current;
                int ci = cur?.choices != null ? cur.choices.IndexOf(choice) : -1;
                _resolved += $"{EvIdx(cur)}:{ci}:{res?.pickedBranch ?? -9},";
            };
        }
        /// <summary>どの行にも足す付け札: 前の行からこの行までに選んだ選択肢。</summary>
        public static string TagAny()
        {
            Hook();
            if (_resolved.Length == 0) return "";
            string t = ";evr=" + _resolved; _resolved = ""; return t;
        }
        /// <summary>EventEncounter の行: 本物の点 (EventChoiceScorer.Score + 学習のリフト × 重み)。</summary>
        public static string TagScores(GameManager gm)
        {
            var cur = EventEncounter.Instance?.Current;
            if (cur?.choices == null) return "";
            var l = new List<string>();
            for (int i = 0; i < cur.choices.Count; i++)
            {
                float b = EventChoiceScorer.Score(cur.choices[i], gm.Run);
                float lift = EventChoiceLearningStats.GetLearnedLift(cur.id, i);
                l.Add(b.ToString("G9", CultureInfo.InvariantCulture) + "+" + lift.ToString("G9", CultureInfo.InvariantCulture));
            }
            return ";evs=" + string.Join("|", l);
        }
        public static string ChoiceInfo(string t0, string t1)
        {
            string Get(string t, string k) { int i = t.IndexOf(";" + k + "="); return i < 0 ? "-" : t.Substring(i + k.Length + 2).Split(';')[0]; }
            return $"点 [{Get(t0, "evs")}] 選んだ {Get(t1, "evr")}";
        }

        public static EvMap ParseMap(string tag)
        {
            var m = new EvMap();
            int i = tag.IndexOf(";evm=");
            if (i < 0) return m;
            var p = tag.Substring(i + 5).Split(';')[0].Split(',');
            m.flags = int.Parse(p[0]); m.etaTurns = int.Parse(p[1]); m.etaWho = int.Parse(p[2]); m.hopsFoe = int.Parse(p[3]); m.toGoal = int.Parse(p[4]);
            m.supplies = int.Parse(p[5]); m.reveal = ulong.Parse(p[6]); m.scout = ulong.Parse(p[7]);
            return m;
        }
    }

    public static class EventRoomVerify
    {
        const int MaxSteps = 60;

        /// <summary>mode 0 = イベントの部屋 (EventEncounter の頭から部屋を出るまで)・1 = イベントの戦闘の勝ち (CombatEnd → PostCombat → SEventWin → EventRoom)。
        /// EventRoom.Step と PostCombat.Step の呼ぶ所は 1 か所ずつ (読み込みを軽くする)。</summary>
        public struct EvIn { public EvMap m; public PostCombatOut co; public PostCtx cx; public int mode; }

        static void Kernel(Index1D i, ArrayView<RunSt> st, ArrayView<EvIn> inp,
            ArrayView<int> RT, ArrayView<int> ET, ArrayView<int> EV, ArrayView<ulong> RK, ArrayView<int> PT, ArrayView<int> ST, ArrayView<int> PC, ArrayView<int> ML,
            ArrayView<RunSt> outS, ArrayView<int> outR)
        {
            RunSt s = st[i]; EvIn x = inp[i]; EvMap m = x.m; int mode = x.mode;
            int j = 0, r = 0;
            if (mode == 2)
            {
                // BeginEventEncounter の確かめ: 部屋の頭の行 (抽選の後) から抽選で引いた乱数を戻し、 もう一度引く
                int ei0 = s.ev.currentEvId;
                int af = EV[EVI.K_AshFirst], ar = EV[EVI.K_AshRevisit], rId = ET[ETI.ID_Resolve], tId = ET[ETI.ID_Truth];
                bool seen = (af >= 0 && RunStOps.HasSeenEv(ref s, af)) || (ar >= 0 && RunStOps.HasSeenEv(ref s, ar));
                bool forced = s.depth == EV[EVI.K_AshDepth] && !seen && (s.layer6Unlocked != 0 || RunStOps.Owns(ref s, rId) || RunStOps.Owns(ref s, tId)) && !(s.layer7Unlocked != 0 || RunStOps.Owns(ref s, tId));
                if (!forced)
                {
                    if (!RunStOps.HasFlag(ref s, ET[ETI.ID_FlagObs])) RunRng.SetCnt(ref s.rng, GpuSim.RK.EventObservatory, RunRng.GetCnt(ref s.rng, GpuSim.RK.EventObservatory) - 1);
                    int nEv = ET[ETI.N_Events], av = 0, pr = 0;
                    for (int e = 0; e < nEv; e++)
                        if (EventGpu.IsEventAvailable(ref s, e, false, ET)) { av++; if ((ET[ET[ETI.O_Events] + e * ETI.EvStride + ETI.EV_Flags] & ETI.EvF_Prio) != 0) pr++; }
                    if (pr > 0) RunRng.SetCnt(ref s.rng, GpuSim.RK.EventDb1, RunRng.GetCnt(ref s.rng, GpuSim.RK.EventDb1) - 1);
                    if (av > 0) RunRng.SetCnt(ref s.rng, GpuSim.RK.EventDb2, RunRng.GetCnt(ref s.rng, GpuSim.RK.EventDb2) - 1);
                }
                s.phase = RunPhase.MapNavigation; s.ev.currentEvId = -1;
                r = EventRoom.Begin(ref s, m, s.ev.bossAsh != 0, RT, ET, EV, RK);
                outS[i] = s; outR[i * 2] = ei0; outR[i * 2 + 1] = r;
                return;
            }
            for (; j < MaxSteps; j++)
            {
                int kind = 0;
                if (mode == 0) { if (s.phase == RunPhase.EventEncounter) kind = 1; }
                else if (s.phase == RunPhase.BattleResult && s.post.stop == PostCombat.SEventWin) kind = 1;
                else if ((s.phase == RunPhase.Combat && j == 0) || (s.phase == RunPhase.BattleResult && j > 0 && s.post.stop == 0)) kind = 2;
                if (kind == 0) break;
                if (kind == 1)
                {
                    r = EventRoom.Step(ref s, m, RT, ET, EV, RK, PT, ST, default(UltraCtx));
                    if (r != 0 || mode == 1) { j++; break; }
                }
                else
                {
                    int pr = PostCombat.Step(ref s, x.co, x.cx, RT, RK, PT, PC, ML, -1, default(UltraCtx));
                    if (pr != 0 && pr != PostCombat.SEventWin) { r = 1000 + pr; break; }
                }
            }
            outS[i] = s; outR[i * 2] = j; outR[i * 2 + 1] = r;
        }

        static Dictionary<string, string> ParseTag(string t)
        {
            var d = new Dictionary<string, string>();
            foreach (var kv in t.Split(';')) { int e = kv.IndexOf('='); if (e > 0) d[kv.Substring(0, e)] = kv.Substring(e + 1); }
            return d;
        }

        static string PN(int p) => p == RunRef.CombatEndPhase ? "CombatEnd" : ((GameManager.GamePhase)p).ToString();
        static ulong RowHash(RunRef.Run r, int row) { int b = row * RunRef.Run.RowW; return (uint)r.rows[b + 4] | ((ulong)(uint)r.rows[b + 5] << 32); }

        static string EvDiff(in RunSt a, in RunSt g, bool combat)
        {
            var l = new List<string>();
            void C(string n, long x, long y) { if (x != y) l.Add($"{n} {x}/{y}"); }
            C("lastRes", a.ev.lastRes, g.ev.lastRes); C("tieDraws", a.ev.tieDraws, g.ev.tieDraws);
            C("seenEv0", (long)a.seenEv0, (long)g.seenEv0); C("seenEv1", (long)a.seenEv1, (long)g.seenEv1);
            if (combat) { C("postCh", a.ev.postCh, g.ev.postCh); C("pendTurns", a.ev.pendTurns, g.ev.pendTurns); C("cur", a.ev.currentEvId, g.ev.currentEvId); C("evCombat", a.ev.evCombat, g.ev.evCombat); }
            return l.Count == 0 ? null : string.Join(", ", l);
        }

        static string FieldDiff(RunSt a, RunSt b)
        {
            var l = new List<string>();
            void C(string n, long x, long y) { if (x != y) l.Add($"{n} {x}/{y}"); }
            C("phase", a.phase, b.phase); C("php", a.php, b.php); C("pmax", a.pmax, b.pmax); C("coins", a.coins, b.coins); C("mat", a.weaponMaterials, b.weaponMaterials); C("prov", a.provision, b.provision);
            C("nfx", a.nfx, b.nfx); C("deck", a.deckCount, b.deckCount); C("die", a.equippedDiceId, b.equippedDiceId); C("wpn", a.equippedWeaponId, b.equippedWeaponId);
            C("tBuff0", (long)a.tBuff0, (long)b.tBuff0); C("tDebuff0", (long)a.tDebuff0, (long)b.tDebuff0); C("conv", a.convictionStage, b.convictionStage);
            C("l7", a.layer7Unlocked, b.layer7Unlocked); C("flags", (long)a.ownedFlags, (long)b.ownedFlags); C("cons0", (long)a.cons0, (long)b.cons0); C("lock", a.lockCount, b.lockCount);
            for (int k = 0; k < RK.CountUnindexed; k++) { int x = RunRng.GetCnt(ref a.rng, k), y = RunRng.GetCnt(ref b.rng, k); if (x != y) l.Add($"rng[{RK.KeyNames[k]}] {x}/{y}"); }
            return l.Count == 0 ? "" : "  (本物/GPU: " + string.Join(", ", l) + ")";
        }

        static void Inc(Dictionary<string, int> d, string k) => d[k] = d.TryGetValue(k, out int v) ? v + 1 : 1;

        public static int Run(string file, int maxRuns)
        {
            var sw0 = Stopwatch.StartNew();
            RunRef.InitReal(Path.Combine(Program.Work, "evverify.log"));
            var ar = RunRef.MakeRunner(0, 1, Path.Combine(RunRef.DataRoot, "out_evverify"));
            ar.Begin(); ar.StopAllCoroutines();
            UnityEngine.Debug.unityLogger.logEnabled = false;
            TermBotTables.Check(ar); PassBotTables.Check();
            MetaProgression.MetaProgressManager.Instance?.ResetAll();
            MetaAllocationPresets.ApplyLoadout(ar.rankMarginWorkerSpec, "gpu_ref");
            RunTables.Build(); EventTables.Build(); PassBotTables.Build(); PostTables.Build(); ShopBotTables.Build(ar); EventRoomTables.Build(ar);
            var RT = RunTables.RT;

            var runs = RunRef.Load(file, out _);
            RunRef.LoadFull(file + ".full", runs);
            if (maxRuns > 0 && runs.Count > maxRuns) runs = runs.Take(maxRuns).ToList();

            // 部屋 (EventEncounter に入った行) と、 イベントの戦闘の終わり (CombatEnd の行で付け札の ctx に CEvent・勝ち)
            var sts = new List<RunSt>(); var mps = new List<EvMap>(); var cos = new List<PostCombatOut>(); var cxs = new List<PostCtx>(); var mds = new List<int>();
            var where = new List<(int run, int row)>();
            var evN = new Dictionary<string, int>();
            foreach (var r in runs)
            {
                int nr = r.rows.Count / RunRef.Run.RowW;
                for (int k = 0; k < nr; k++)
                {
                    int b = k * RunRef.Run.RowW;
                    if (r.rows[b + 1] == (int)GameManager.GamePhase.EventEncounter && r.rows[b] != (int)GameManager.GamePhase.EventEncounter)
                    {
                        var s0 = r.snaps[k];
                        sts.Add(s0); mps.Add(EventRoomRef.ParseMap(r.tags[k])); cos.Add(default); cxs.Add(default); mds.Add(0); where.Add((r.index, k));
                        if (r.rows[b] == (int)GameManager.GamePhase.MapNavigation) { sts.Add(s0); mps.Add(EventRoomRef.ParseMap(r.tags[k])); cos.Add(default); cxs.Add(default); mds.Add(2); where.Add((r.index, k)); }
                        Inc(evN, s0.ev.currentEvId >= 0 ? EventTables.EvNameByIdx[s0.ev.currentEvId] : "(なし)");
                    }
                    if (r.rows[b + 1] == RunRef.CombatEndPhase)
                    {
                        var d = ParseTag(r.tags[k]);
                        var pp = d["post"].Split(',').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                        if ((pp[0] & PostCombat.CEvent) == 0) continue;
                        int I(string nm) => int.Parse(d[nm], CultureInfo.InvariantCulture);
                        if (I("won") == 0 || I("fled") != 0) continue;
                        sts.Add(r.snaps[k]); mps.Add(default); mds.Add(1); where.Add((r.index, k));
                        cos.Add(new PostCombatOut { won = I("won"), fled = I("fled"), turns = I("turns"), php = I("php"), ehp = I("ehp"), emax = I("emax"), dealt = I("dealt"),
                            taken = I("taken"), heal = I("heal"), shield = I("shield"), hp0 = I("hp0"), elite = I("elite"), death = I("death") });
                        cxs.Add(new PostCtx { ctx = pp[0], nodeType = pp[1], effType = pp[2], encMulBits = pp[3], enemyId = 0 });
                    }
                }
            }
            int n = sts.Count, nw = mds.Count(x => x == 1), nb = mds.Count(x => x == 2);
            Console.WriteLine($"[ev] {runs.Count} ラン・イベントの部屋 {n - nw - nb}・イベントの戦闘の勝ち {nw}・準備 {sw0.Elapsed.TotalSeconds:F1} 秒");

            using var ctx = Gpu.NewContext();
            using var dev = ctx.GetPreferredDevice(false).CreateAccelerator(ctx);
            using var dRT = dev.Allocate1D(RT); using var dRK = dev.Allocate1D(RunTables.RKTable); using var dPT = dev.Allocate1D(PassBotTables.PT);
            using var dET = dev.Allocate1D(EventTables.EvTbl); using var dEV = dev.Allocate1D(EventRoomTables.EV); using var dST = dev.Allocate1D(ShopBotTables.ST);
            using var dPC = dev.Allocate1D(PostTables.PC); using var dML = dev.Allocate1D(new int[1]);
            var ins = new EvIn[n]; for (int i = 0; i < n; i++) ins[i] = new EvIn { m = mps[i], co = cos[i], cx = cxs[i], mode = mds[i] };
            using var dS = dev.Allocate1D(sts.ToArray()); using var dIn = dev.Allocate1D(ins);
            using var dOS = dev.Allocate1D<RunSt>(n); using var dOR = dev.Allocate1D<int>(n * 2);
            var swc = Stopwatch.StartNew();
            var k1 = dev.LoadAutoGroupedStreamKernel<Index1D, ArrayView<RunSt>, ArrayView<EvIn>,
                ArrayView<int>, ArrayView<int>, ArrayView<int>, ArrayView<ulong>, ArrayView<int>, ArrayView<int>, ArrayView<int>, ArrayView<int>, ArrayView<RunSt>, ArrayView<int>>(Kernel);
            k1(1, dS.View, dIn.View, dRT.View, dET.View, dEV.View, dRK.View, dPT.View, dST.View, dPC.View, dML.View, dOS.View, dOR.View); dev.Synchronize();
            double csec = swc.Elapsed.TotalSeconds;
            var sw = Stopwatch.StartNew();
            k1(n, dS.View, dIn.View, dRT.View, dET.View, dEV.View, dRK.View, dPT.View, dST.View, dPC.View, dML.View, dOS.View, dOR.View); dev.Synchronize();
            double gsec = sw.Elapsed.TotalSeconds;
            var outS = dOS.GetAsArray1D(); var outR = dOR.GetAsArray1D();
            Console.WriteLine($"[ev] カーネルの読み込み {csec:F1} 秒・実行 {gsec * 1000:F1} ms");

            var byRun = runs.ToDictionary(r => r.index);
            int ok = 0, bad = 0, stopped = 0, handed = 0;
            var stopN = new Dictionary<string, int>(); var endN = new Dictionary<string, int>(); var handN = new Dictionary<string, int>(); var diffN = new Dictionary<string, int>();
            var sb = new System.Text.StringBuilder(); int shown = 0;
            int showMax = int.TryParse(Environment.GetEnvironmentVariable("GPUSIM_EV_SHOW"), out int sm) ? sm : 10;
            int bok = 0, bbad = 0, bstop = 0, bshown = 0; var bStopN = new Dictionary<string, int>(); var bsb = new System.Text.StringBuilder();
            int wok = 0, wbad = 0, wstop = 0; var wStopN = new Dictionary<string, int>(); var wsb = new System.Text.StringBuilder(); int wshown = 0;
            for (int i = 0; i < n; i++)
            {
                var (ri, k) = where[i]; var r = byRun[ri];
                int steps = outR[i * 2], why = outR[i * 2 + 1];
                var g = outS[i];
                if (mds[i] == 2)
                {
                    // 抽選: GPU が引き直したイベントと RunSt が部屋の頭の行と同じか
                    if (why != 0) { bstop++; Inc(bStopN, why < EventRoom.NStops ? EventRoom.StopNames[why] : why.ToString()); continue; }
                    string bd = null;
                    if (steps >= 0 && (EventRoomTables.EV[EventRoomTables.EV[EVI.O_Ev] + steps * EVI.EvStride + EVI.ES_Flags] & EVI.EF_Obs) != 0) { bstop++; Inc(bStopN, "観測所 (本物で当たった・抽選の前の乱数を戻せない)"); continue; }
                    if (g.ev.currentEvId != steps) bd = $"イベント 本物 {(steps >= 0 ? EventTables.EvNameByIdx[steps] : "-")} / GPU {(g.ev.currentEvId >= 0 ? EventTables.EvNameByIdx[g.ev.currentEvId] : "-")}";
                    else if (RowHash(r, k) != RunSum.Hash(ref g)) { var rs0 = r.snaps[k]; bd = (RunRefHarness.Compare(in rs0, in g) ?? "Compare は一致") + FieldDiff(rs0, g); }
                    if (bd == null) bok++; else { bbad++; if (bshown++ < showMax) bsb.AppendLine($"  ラン {ri} 行 {k}: {bd}"); }
                    continue;
                }
                if (mds[i] == 1)
                {
                    // イベントの戦闘の勝ち: CombatEnd (k) → Combat>BattleResult (k+1・担当 post) → BattleResult>MapNavigation (k+2)
                    if (why != 0) { wstop++; Inc(wStopN, why >= 1000 ? "post " + PostCombat.StopNames[Math.Min(why - 1000, PostCombat.NStops - 1)] : (why < EventRoom.NStops ? EventRoom.StopNames[why] : why.ToString()) + $"({g.ev.stopTy})"); continue; }
                    int row2 = k + 2;
                    string wd = null;
                    if (row2 * RunRef.Run.RowW >= r.rows.Count) wd = "本物の行が尽きた";
                    else if (g.phase != RunPhase.MapNavigation) wd = "イベントの戦闘の勝ちへ来ない: 局面 " + PN(g.phase);
                    else if (RowHash(r, row2) != RunSum.Hash(ref g))
                    {
                        int b2 = row2 * RunRef.Run.RowW; var rs = r.snaps[row2];
                        wd = $"{PN(r.rows[b2])}>{PN(r.rows[b2 + 1])}: " + (RunRefHarness.Compare(in rs, in g) ?? "Compare は一致") + FieldDiff(rs, g);
                    }
                    if (wd == null) wok++;
                    else { wbad++; if (wshown++ < showMax) wsb.AppendLine($"  ラン {ri} 行 {k} (選択肢 {sts[i].ev.postCh}): {wd}"); }
                    continue;
                }
                int row = k + 1;
                string evName = sts[i].ev.currentEvId >= 0 ? EventTables.EvNameByIdx[sts[i].ev.currentEvId] : "(なし)";
                if (why != 0) { stopped++; Inc(stopN, (why < EventRoom.NStops ? EventRoom.StopNames[why] : why.ToString()) + (g.ev.stopTy != 0 ? $"({g.ev.stopTy})" : "") + " @ " + evName); continue; }
                if (row * RunRef.Run.RowW >= r.rows.Count) { bad++; Inc(diffN, "本物の行が尽きた"); continue; }
                int b = row * RunRef.Run.RowW;
                var rs1 = r.snaps[row];
                string trans = $"{PN(r.rows[b])}>{PN(r.rows[b + 1])}";
                bool mapWork = g.ev.pendTurns > 0 || g.ev.nav0 != -1;
                string diff = null;
                if (g.phase == RunPhase.EventEncounter) diff = $"GPU が {MaxSteps} Step で部屋を出ない";
                else if (RowHash(r, row) != RunSum.Hash(ref g))
                {
                    if (mapWork && g.phase == RunPhase.MapNavigation && r.rows[b + 1] != (int)GameManager.GamePhase.MapNavigation)
                    { handed++; Inc(handN, $"地図の効果 (ターン {g.ev.pendTurns}・航行 {(g.ev.nav0 != -1 ? 1 : 0)}) @ {trans}"); continue; }
                    diff = $"{trans}: " + (RunRefHarness.Compare(in rs1, in g) ?? "Compare は一致") + FieldDiff(rs1, g);
                }
                else
                {
                    bool combat = g.phase == RunPhase.Combat;
                    string ed = EvDiff(in rs1, in g, combat);
                    if (combat)
                    {
                        var d = ParseTag(r.tags[row]);
                        string want = d.TryGetValue("enemy", out var en) ? en : "?";
                        string got = g.ev.enemy > 0 ? EventRoomTables.EnemyNames[g.ev.enemy - 1] : "-";
                        if (want != got) ed = (ed != null ? ed + ", " : "") + $"敵 {want}/{got}";
                    }
                    if (ed != null) diff = $"{trans}: ev の欄 (本物/GPU) {ed}";
                }
                if (diff == null) { ok++; Inc(endN, trans + (mapWork ? " (地図の合図あり)" : "")); continue; }
                bad++;
                Inc(diffN, diff.Split(':')[0] + ":" + (diff.Split(':').Length > 1 ? diff.Split(':')[1].Split(' ', '=')[1] : ""));
                if (shown++ < showMax)
                {
                    var s0 = sts[i];
                    string scs = string.Join(" ", new[] { g.ev.sc0, g.ev.sc1, g.ev.sc2, g.ev.sc3, g.ev.sc4, g.ev.sc5, g.ev.sc6, g.ev.sc7 }.Take(EventTables.EvTbl[EventTables.EvTbl[ETI.O_Events] + Math.Max(0, s0.ev.currentEvId) * ETI.EvStride + ETI.EV_ChCnt]).Select(x => x.ToString("G9")));
                    sb.AppendLine($"  ラン {ri} 行 {k} ({evName}・Step {steps}): {diff}");
                    sb.AppendLine($"     GPU の点 [{scs}]  本物 {EventRoomRef.ChoiceInfo(r.tags[k], r.tags[row])}  地図 {r.tags[k].Substring(Math.Max(0, r.tags[k].IndexOf(";evm=")))}");
                }
            }

            var res = new System.Text.StringBuilder();
            res.AppendLine($"[ev] 抽選 (BeginEventEncounter・航行から入った部屋) {nb}: 一致 {bok}・食い違い {bbad}・止めた {bstop}" + (bstop > 0 ? "  (" + string.Join(" / ", bStopN.Select(x => $"{x.Key}={x.Value}")) + ")" : ""));
            if (bbad > 0) res.Append(bsb);
            res.AppendLine($"[ev] 部屋 {n - nw - nb}: 一致 {ok}・食い違い {bad}・見張りで止めた {stopped}・地図へ渡した {handed}・GPU {gsec * 1000:F1} ms (読み込み {csec:F1} 秒)");
            res.AppendLine("  終わり: " + string.Join(" / ", endN.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}")));
            if (handed > 0) res.AppendLine("  渡した: " + string.Join(" / ", handN.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}")));
            if (stopped > 0) res.AppendLine("  止めた: " + string.Join(" / ", stopN.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}")));
            if (bad > 0) { res.AppendLine("  食い違いの種類: " + string.Join(" / ", diffN.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}"))); res.Append(sb); }
            res.AppendLine($"[ev] イベントの戦闘の勝ち {nw}: 一致 {wok}・食い違い {wbad}・止めた {wstop}" + (wstop > 0 ? "  (" + string.Join(" / ", wStopN.Select(x => $"{x.Key}={x.Value}")) + ")" : ""));
            if (wbad > 0) res.Append(wsb);
            res.AppendLine("  イベント: " + string.Join(" ", evN.OrderByDescending(x => x.Value).Select(x => $"{x.Key}={x.Value}")));
            Console.Write(res.ToString());
            File.WriteAllText(Path.Combine(Program.Work, "out_ev_" + Path.GetFileNameWithoutExtension(file) + ".txt"), res.ToString(), new System.Text.UTF8Encoding(false));
            return bad + wbad + bbad == 0 ? 0 : 1;
        }
    }
}
