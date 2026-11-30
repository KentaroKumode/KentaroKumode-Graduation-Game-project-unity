// 本物のゲーム (ref_root の写し) の戦闘を回す口。 ゲームのコードは変えない ── 方策は CombatManager の WiringPolicy / RerollPolicy の委譲で差し、
// 戦闘の終わりの通知 (GameManager.HandleCombatEnd: 報酬・ランの終わり) だけ外す (1 戦闘 = 1 ランの塩で独立に回すため)。
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using CombatSystem;
using GameLoop;
using ItemSystem.PassiveSkills;
using UnityEngine;

namespace GpuSim
{
    public static class RefHarness
    {
        static CombatManager _cm;
        static GameManager _gm;
        static Func<(int, int, float, int[], DiceFaceParts.Tier[], bool)> _gather;
        static FieldInfo _deckField;
        static CombatResult _last;
        /// <summary>true = 段取り 3 (本物の Super の配線)。 false = 段取り 2 (SimPolicy)。</summary>
        public static bool Super;
        /// <summary>第 3 波 (役): 突き合わせだけの出目の数 (--dice・0 = 本物の GatherPlayerCombatStats のまま)。 武器が決める数 (2〜3) の役の判定を武器なしで通すため。 GPU の表も同じ値 (SimTables.Build)。</summary>
        public static int DiceCount;
        /// <summary>[診断] 〈打ち直し〉(foundryBonus > 0) の状態で振り直した戦闘の数。</summary>
        public static int FoundryRerollCombats;
        // FinishCombat は終わりに playerHP を run.playerHP で上書きする (CombatManager.Finish.cs:157) ので、 終わった後は結果の残り HP を読む
        static int PlayerHpNow => _cm.IsCombatActive ? _cm.PlayerHP : _last.playerHPRemaining;
        static readonly Dictionary<string, EnemyData> _enemyCache = new Dictionary<string, EnemyData>();

        /// <summary>ヘッドレス版 (Tools/headless/Program.cs) と同じ手順で起動し、 秘宝なしのランを 1 本始める。</summary>
        public static void Init(string logPath)
        {
            Headless.Engine.OpenLog(logPath);
            Resources.RegisterFactory("ItemDatabase", () =>
            {
                var db = ScriptableObject.CreateInstance<ItemSystem.ItemDatabase>();
                db.name = "ItemDatabase";
                db.itemsJsonFile = new TextAsset(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "items.json"))) { name = "items" };
                db.items.Add(new ItemSystem.ItemDatabase.ItemEntry());
                return db;
            });
            var asm = typeof(GameManager).Assembly;
            foreach (var stage in new[] { RuntimeInitializeLoadType.SubsystemRegistration, RuntimeInitializeLoadType.AfterAssembliesLoaded,
                                          RuntimeInitializeLoadType.BeforeSplashScreen, RuntimeInitializeLoadType.BeforeSceneLoad })
                Headless.Engine.RunInitializers(asm, stage);
            new GameObject("GameManager").AddComponent<GameManager>();
            new GameObject("MapManager").AddComponent<MapSystem.MapManager>();
            Headless.Engine.RunInitializers(asm, RuntimeInitializeLoadType.AfterSceneLoad);
            for (int i = 0; i < 3; i++) Headless.Engine.Tick();
            Debug.unityLogger.logEnabled = Environment.GetEnvironmentVariable("GPUSIM_LOG") == "1";   // [診断] 本物の戦闘の記録を ref.log へ (食い違いの調べ・既定は出さない)

            _gm = GameManager.Instance;
            _cm = CombatManager.Instance;
            // 難易度 0・武器なし・消耗品なし・整備盤なし・報酬なし
            _gm.StartNewRun(new RunSpec { id = "gpu_ref", weapon = null, noStarterItems = true, noMetaBuffs = true, noRewards = true });
            for (int i = 0; i < 2; i++) Headless.Engine.Tick();
            // 戦闘の終わりの通知を外す (報酬・敗北でのランの終わりを通さない)。 代わりに空の購読を 1 つ置く (購読者なしの警告を出さない)
            var ev = typeof(CombatManager).GetField("OnCombatEnd", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            ev.SetValue(_cm, null);
            _cm.OnCombatEnd += r => _last = r;
            var gm = typeof(GameManager).GetMethod("GatherPlayerCombatStats", BindingFlags.Instance | BindingFlags.NonPublic);
            _gather = () => ((int, int, float, int[], DiceFaceParts.Tier[], bool))gm.Invoke(_gm, null);
            _deckField = typeof(CombatManager).GetField("_deck", BindingFlags.Instance | BindingFlags.NonPublic);
            if (_gm.Run.ownedPassiveItems.Count != 0 || _gm.Run.ownedConsumables.Count != 0)
                throw new Exception("秘宝か消耗品を持っている: " + string.Join(",", _gm.Run.ownedPassiveItems) + " / " + string.Join(",", _gm.Run.ownedConsumables));
        }

        public static EnemyData Enemy(string id)
        {
            if (CxPursuer.Get(id) is EnemyData pe) return pe;   // 追跡者の作り変えた敵 (キーは id と違う)   // [F-cx]
            if (!_enemyCache.TryGetValue(id, out var e)) _enemyCache[id] = e = EnemyDatabase.Get(id) ?? throw new Exception("敵が無い: " + id);
            return e;
        }

        public static TerminalDeckState Deck => (TerminalDeckState)_deckField.GetValue(_cm);

        /// <summary>1 戦闘。 trace != null なら毎ターンの終わりの状態 (Snap) を積む。 戻り値 = 戦闘の結果。</summary>
        public static CombatOut RunCombat(ulong masterSeed, int combatIndex, string enemyId, List<int[]> trace)
        {
            var run = _gm.Run;
            GameRng.SetMasterSeed(masterSeed);
            GameRng.BeginRun(combatIndex);
            _cm.ResetRunCombatSequence();
            if (_baseMaxHp == 0) _baseMaxHp = run.playerMaxHP;
            // 〈燐晶〉の OnBattleEnd (勝つと最大 HP +2)・端子の撃破のボーナス (〈魂狩り〉ほか・ラン単位) を前の戦闘から持ち越さない (1 戦闘 = 1 ラン)。
            //   最大 HP の基準は最初の戦闘の時の値 (Program の --hp の後)
            run.playerMaxHP = _baseMaxHp; run.terminalWhetBonus = 0; run.terminalExtraChoices = 0;
            run.playerHP = run.playerMaxHP;
            if (RestBTables.Hp1 && SimKernel.Mix(0x48503155UL, (ulong)(long)combatIndex) % 4UL == 0) run.playerHP = 1;   // [rest-b] --hp1 (RestB.Hp1 と同じ式)
            // 端子の流れ: 初めの山札 + 基本でない札 (GPU と同じ式・AxTerm.DeckIds)。 局所の番号の表は Snap の束の記録が読む
            run.terminalDeck = AxTerm.DeckIds(combatIndex, out var local);
            SimTables.Local = local;
            if (AxTerm.Mode != 0 && !Super) throw new Exception("端子の流れは Super の配線だけ移した (--super を付ける)");
            run.lethalParrySuccessCount = 0;
            run.pulselessHeartShield = ItemSystem.PassiveSkills.Effects.PulselessHeart.StartShield;   // 1 戦闘 = 1 ラン (勝つたび +1 を前の戦闘から持ち越さない)
            // 段取り 4a: この戦闘の持ち物 (GPU と同じ Loadout の式)。 移していない品は見張りが止める
            var owned = Loadout.Ids(combatIndex, SimTables.T);
            ItemReg.Check(owned);
            run.ownedPassiveItems.Clear(); run.ownedPassiveItems.AddRange(owned);
            AxDieTables.RefBegin(run, owned);   // [rest-c] 賽を戦闘ごとに装備し直す (墓標が砕けた後を持ち越さない)・繋ぎの賽 × 残した札を読む品の見張り
            run.stepsSinceBattle = Loadout.Steps(combatIndex);   // 戦闘の前の歩数 (GPU と同じ式・〈毒草摘みの杖〉〈聖路の白靴〉)
            // 第 3 波: この戦闘の武器 (GPU と同じ式・AxWeapon.Of)。 技は所持の順に入れた並びで署名する (GPU の Equip と同じ)
            int wpn = AxWeapon.Of(combatIndex, SimTables.T);
            AxWeapon.Cur = wpn;
            run.equippedWeaponId = AxWeapon.Ids[wpn]; run.weaponPlus = 0;
            var codes = AxWeapon.WithSkills(combatIndex, SimTables.T, owned.ConvertAll(id => ItemReg.Code[id]));
            if (codes.Count > Fx.MaxItems) throw new Exception("持ち物と武器の技が St.fx の " + Fx.MaxItems + " 枠を超えた: " + codes.Count);
            _fx = Loadout.SignOf(codes);   // 持ち物の並びの署名 (GPU の Loadout.Sign と同じ式)
            PassiveSkillManager.ChainMaxDepth = 0;
            AxGeneric.RefBegin(combatIndex);   // 第 3 波 (汎用): 〈無銘の剣舞譜〉の剣先を戦闘ごとに (GPU と同じ Seed)
            AxGold.RefBegin(combatIndex, run);   // 段取り 5 (金): coins / swordShopSpent / receiptRemovals / abacusStacks
            var (dc, dm, cr, df, ft, str) = _gather();
            if (DiceCount > 0) dc = DiceCount;
            CxTables.RefBegin(combatIndex, run, dm);   // 時限の効果・門の欠け・ラストスタンド   // [F-cx]
            // 第 3 波: ボス戦は今いる点の種類をボスにする (本物のランと同じ・Rw.StrongFoe〈英雄の意志〉が読む)。 ボスでない戦闘は点なし (今まで通り)
            SetNode(BossIds.IsBoss(enemyId) ? new MapSystem.MapNode("gpu_boss", 0, 0, MapSystem.TileType.Boss) : null);
            RestATables.RefBegin(combatIndex, run, enemyId);   // [rest-a] 罪・嵐 (StartCombat の前)
            BossTables.RefCheck(_cm, run);
            RestBTables.RefCheck(run); RestBTables.RefBegin(enemyId, run); RestBTables.RefSetCons(combatIndex, run);   // [rest-b] 5 層裏・消耗品 (GPU と同じ式)
            _cm.StartCombat(Enemy(enemyId).Clone(), run.playerHP, dc, dm, cr, df, str, ft, PairTables.Secondary(combatIndex));   // [rest-a] 2 体目 (--enemies pair)
            if (Super) { RefSuper.Init(); RefSuper.BeginCombat(_cm); }   // 段取り 3: 本物の Super の配線・第 4 波: 振り直しも本物の Super の方策 (--noreroll で振らない)
            else { _cm.WiringPolicy = WiringPolicy; _cm.RerollPolicy = (d, t, n) => null; }   // 段取り 2: 単純な方策・振り直さない
            RefSuper.Log.Clear();
            RestBTables.RefCombatStart(_cm, run);   // [rest-b] RunCombatWithItems の戦闘の頭
            var ctx = PassiveSkillManager.Instance.Context;
            CxTables.RefCheck(ctx);   // [F-cx]
            if (ctx.activeModifiers.Count != 0) throw new Exception("戦闘の修飾 (〈血潮〉ほか・BattleModifierManager) は移していない");
            AxCrit.RefCheck(_cm, ctx);   // 第 2 波 (会心): 移した会心の式の前提
            AxRole.RefCheck(_cm, ctx, enemyId);   // 第 3 波 (役): 〈凶運〉・〈極〉のボスと面数
            AxGeneric.RefCheck(_cm, ctx, run, Enemy(enemyId));   // 第 3 波 (汎用): 消耗品・嵐・チャージと大技・ヴェスカが無いこと
            PairTables.RefCheck(_cm, ctx, codes);   // [rest-a] 2 体戦の見張り
            AxWeapon.RefCheck(_cm, ctx, wpn, codes);   // 第 3 波 (武器): 技の並び・能力値・単体戦
            AxDeck.RefCheck(Deck, run);   // 第 4 波 (山札): 旗・手札 +N・BOT の残す方策
            ulong h = Snap.Seed;
            int turns = 0;
            bool foundryRerolled = false;
            while (_cm.IsCombatActive)
            {
                bool secAlive = _cm.SecondaryEnemyHP > 0;   // [rest-a]
                RestBTables.RefBeforeTurn(_cm, run, ctx);   // [rest-b] RunCombatWithItems の毎ターンの頭
                CxTables.RefBeforeTurn(_cm);   // 追跡者の戦闘の〈逃げる〉   // [F-cx]
                _cm.ExecuteTurn();
                PairTables.RefTurn(_cm, ctx, secAlive);   // [rest-a] [診断] 2 体戦の数え
                turns++;
                if (ctx.rerollsThisTurn > 0 && Deck != null && Deck.state.foundryBonus > 0) foundryRerolled = true;
                AxGeneric.RefTurn(ctx, run);   // [診断] 〈無銘の剣舞譜〉の広げた撃の輪を通ったターンを数える
                if (AxTerm.Mode != 0) AxTerm.CheckTurn(_cm, ctx, Deck);
                RestD.RefTurn(_cm);   // [rest-d] 撃 5 つ以上のターンを数える
                VescaTables.RefTurn(ctx);   // 第 4 波: 本体に書き手の無いヴェスカの欄が立っていない
                if (trace != null) { var s = Capture(ctx); var sb = BossTables.Capture(_cm, ctx); var sd = AxDeck.Capture(Deck, _gm.Run); var sr = AxReroll.Capture(ctx); var sv = VescaTables.Capture(_cm, ctx, Deck); var sp = PairTables.Capture(_cm); /* [rest-a] */ var sx = AxDieTables.Capture(ctx, Deck, _gm.Run); /* [rest-c] 賽 140〜 */ var sy = RestBTables.Capture(ctx, enemyId); /* [rest-b] 144〜 */ var sz = TacTables.Capture(ctx); /* [F-tac] 158〜 */ var all = new int[s.Length + sb.Length + sd.Length + sr.Length + sv.Length + sp.Length + sx.Length + sy.Length + sz.Length]; int o = 0; s.CopyTo(all, o); o += s.Length; sb.CopyTo(all, o); o += sb.Length; sd.CopyTo(all, o); o += sd.Length; sr.CopyTo(all, o); o += sr.Length; sv.CopyTo(all, o); o += sv.Length; sp.CopyTo(all, o); o += sp.Length; sx.CopyTo(all, o); o += sx.Length; sy.CopyTo(all, o); o += sy.Length; sz.CopyTo(all, o); s = all; h = Snap.Fold(h, s); trace.Add(s); }   // 第 3 波: ボス (89〜100)・第 4 波: 山札 (101〜107)・振り直し (108〜115)・ヴェスカ (116〜137)
                if (turns > 400) throw new Exception("戦闘が終わらない");
            }
            CxTables.RefEnd(_last.playerFled);   // [F-cx]
            if (foundryRerolled) FoundryRerollCombats++;
            RestD.RefEnd(run.equippedWeaponId);   // [rest-d]

            // 見張り: GPU の出来事の積み上げは 4 段まで (Fx.Fire)。 外側の FireTrigger の上に RaiseKeyword が 3 段まで
            AxGeneric.RefEnd(ctx);
            if (PassiveSkillManager.ChainMaxDepth > 3) throw new Exception("出来事の連鎖が 3 段を超えた (GPU の積み上げは 4 段まで): " + PassiveSkillManager.ChainDeepestPath);
            if (Debug.unityLogger.logEnabled) Headless.Engine.FlushLog();   // [診断] GPUSIM_LOG=1 の時
            return new CombatOut { win = _last.playerWon ? 1 : 0, turns = turns, playerHp = PlayerHpNow, enemyHp = _cm.EnemyHP, hash = h };
        }

        static PropertyInfo _nodeProp;
        static void SetNode(MapSystem.MapNode n)
        {
            var mm = MapSystem.MapManager.Instance;
            if (mm == null) { if (n != null) throw new Exception("MapManager が無い (ボス戦の点を置けない)"); return; }
            if (_nodeProp == null) _nodeProp = typeof(MapSystem.MapManager).GetProperty("CurrentNode", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (_baseNode == null && !_baseNodeSet) { _baseNode = mm.CurrentNode; _baseNodeSet = true; }
            _nodeProp.SetValue(mm, n ?? _baseNode);
        }
        static MapSystem.MapNode _baseNode; static bool _baseNodeSet;

        /// <summary>配線の方策 (GPU と同じ決まり): 出目の順に、 攻撃 → 防御 → 何でも の順で、 場の左から容量の残る端子へ挿す。</summary>
        static WiringPlan WiringPolicy(int[] dice, MutualTurnTelegraph tele)
        {
            var board = Deck.board;
            if (board.Count > 8) throw new Exception("場が 8 枚を超えた");
            uint kinds = 0, caps = 0, used = 0;
            for (int s = 0; s < board.Count; s++)
            {
                var d = TerminalCards.Get(board[s]);
                kinds |= (uint)d.kind << (4 * s);
                caps |= (uint)(Deck.state.IsStopped(s) ? 0 : d.capacity) << (4 * s);
            }
            var slots = new int[dice.Length];
            for (int i = 0; i < dice.Length; i++) slots[i] = SimPolicy.Pick(kinds, caps, board.Count, ref used);
            return new WiringPlan { slots = slots };
        }

        static int[] Capture(CombatContext ctx)
        {
            bool term = _gm.Run.terminalDeck.Exists(id => !TerminalCards.Get(id).basic);
            int T(int v) => term ? v : 0;
            var deck = Deck;
            var counters = GameRng.CaptureState();
            int crit = 0, shuffle = 0, decree = 0, omni = 0;
            for (int i = 0; i < counters.counterKeys.Count; i++)
            {
                if (counters.counterKeys[i] == "PassiveSkillManager.2") crit = counters.counterValues[i];
                if (counters.counterKeys[i] == "terminal.shuffle") shuffle = counters.counterValues[i];
                if (counters.counterKeys[i] == "enemy.decree13") decree = counters.counterValues[i];
                if (counters.counterKeys[i] == CombatManager.OmniRngKey) omni = counters.counterValues[i];
            }
            int cand = -1, rank = -1;
            if (RefSuper.Log.Count > 0 && RefSuper.Log[RefSuper.Log.Count - 1].turn == ctx.currentTurn) { cand = RefSuper.Log[RefSuper.Log.Count - 1].cand; rank = RefSuper.Log[RefSuper.Log.Count - 1].rank; }
            if (_soulKey == null)
            {
                string K(Type t, string n) => (string)t.GetField(n, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).GetRawConstantValue();
                _soulKey = K(typeof(ItemSystem.PassiveSkills.Effects.SoulBloodstone), "PendingKey");
                _sickReadyKey = K(typeof(ItemSystem.PassiveSkills.Effects.ReturningBloodSickle), "ReadyKey");
                _sickCurKey = K(typeof(ItemSystem.PassiveSkills.Effects.ReturningBloodSickle), "CurKey");
                _censerKey = K(typeof(ItemSystem.PassiveSkills.Effects.LongCenser), "Key");
                _fourNextKey = K(typeof(ItemSystem.PassiveSkills.Effects.FourthStrikeCore), "PendingKey");
                _leakKey = K(typeof(ItemSystem.PassiveSkills.Effects.LeakyCopperWire), "Key");
                _lentKey = K(typeof(ItemSystem.PassiveSkills.Effects.LentTime), "Key");
                _gaugeKey = K(typeof(ItemSystem.PassiveSkills.Effects.OldGauge), "Key");
                _strainKey = K(typeof(ItemSystem.PassiveSkills.Effects.StrainGauntlet), "Stk");
                _vetKey = K(typeof(ItemSystem.PassiveSkills.Effects.VeteranPatch), "Stk");
                _lapisKey = K(typeof(ItemSystem.PassiveSkills.Effects.LapisWhetstone), "CountKey");
                _scabKey = K(typeof(ItemSystem.PassiveSkills.Effects.LayeredScabbard), "Key");
                _oneFlashKey = K(typeof(ItemSystem.PassiveSkills.Effects.OneFlashMastery), "Key");
                _arsKey = K(typeof(ItemSystem.PassiveSkills.Effects.ArsenalCrate), "Key");
                _whetKey = K(typeof(ItemSystem.PassiveSkills.Effects.RoughWhetstone), "Key");
                _moldKey = K(typeof(ItemSystem.PassiveSkills.Effects.OverflowMold), "Key");
                _curseKey = K(typeof(ItemSystem.PassiveSkills.Effects.Curse), "NextTurnKey");
                _trapKey = K(typeof(ItemSystem.PassiveSkills.Effects.Trapper), "NextTurnKey");
                _golemKey = K(typeof(ItemSystem.PassiveSkills.Effects.EliteGolem), "WillKey");
                _fateKey = K(typeof(CombatManager), "FateRoleKey"); _fateLastKey = K(typeof(CombatManager), "FateLastTurnKey"); _omniTurnKey = K(typeof(CombatManager), "OmniTurnKey");
            }
            int Nb(string key) => ctx.nextTurnBuffs.TryGetValue(key, out float v) ? (int)v : 0;
            return Snap.Make(ctx.currentTurn, PlayerHpNow, _cm.EnemyHP, ctx.GetCharge(), ctx.consShield, ctx.enemyDiceTotalBonus,
                             crit, shuffle, Snap.Pile(deck.draw), Snap.Pile(deck.discard), Snap.Pile(deck.hand),
                             (int)ctx.GetAccumulated(CombatManager.CoolantDelayKey), ctx.enemyPassivesDisabledTurns,
                             CombatSystem.LethalParry.DesperateCountNow, _gm.Run.lethalParrySuccessCount, cand, rank,
                             _fx, ctx.enemyBleedStacks, (int)ctx.GetAccumulated(_soulKey), (int)ctx.GetAccumulated(_sickReadyKey), (int)ctx.GetAccumulated(_sickCurKey),
                             // 取りまとめ 1: 毒 → 充電 → シールド (SimKernel.SnapField と同じ並び)
                             ctx.EnemyPoison, (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.Psn.DetonateCountKey), (int)ctx.GetAccumulated(_censerKey),
                             ItemSystem.PassiveSkills.Effects.Psn.TurnN(ctx, ItemSystem.PassiveSkills.Effects.PoisonMagazine.GivenKey),
                             (int)ctx.GetAccumulated(ChargeCore.RebootsBattleKey), (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.FourthStrikeCore.CountKey),
                             (int)ctx.GetAccumulated(_fourNextKey), (int)ctx.GetAccumulated(_leakKey), (int)ctx.GetAccumulated(_lentKey), (int)ctx.GetAccumulated(_gaugeKey),
                             ctx.finalDamagePct, (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.Shd.JustGuardCountKey),
                             (int)ctx.GetAccumulated(_strainKey), (int)ctx.GetAccumulated(_vetKey),
                             // 第 2 波: 会心 (SimKernel.SnapField と同じ並び)
                             (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.Crit.RenkiKey), (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.Crit.TotalKey),
                             (int)ctx.GetAccumulated(_lapisKey), (int)ctx.GetAccumulated(_scabKey), BitConverter.SingleToInt32Bits(ctx.GetAccumulated(_oneFlashKey)),
                             // 第 2 波: 臨界
                             ctx.rinkaiMeter, ctx.rinkaiThreshold, (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Keywords.Kw.BurstTotalKey),
                             (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Keywords.Kw.BurstTurnKey), ctx.burstStackBonus, (int)ctx.GetAccumulated(HeatCore.KilnCutKey),
                             (int)ctx.GetAccumulated(_arsKey), (int)ctx.GetAccumulated(_whetKey), (int)ctx.GetAccumulated(_moldKey),
                             // 第 2 波: 端子の流れ (50〜59 は基本でない札を持つ戦闘だけ・会心の回数 crit.total は 37)
                             T(Snap.Pile(deck.permanent)), T(deck.state.storedAttack), T(deck.state.storedAttackNext), T(deck.state.extraDrawNext), T(deck.state.foundryBonus),
                             T(deck.state.firedTotal), T(deck.state.disposedTotal), T(deck.state.mainsUses), T(AxTerm.GaugeHashOf(deck.state.gauge)),
                             T(AxTerm.OscHash(deck.state.oscLast, deck.state.oscStreak, deck.state.oscLastUp, deck.state.oscStreakUp)), deck.state.roleCount,
                             // 第 2 波: 敵のパッシブ
                             ctx.enemyDefense, ctx.playerMaxHP, ctx.enemyDiceTotal, Nb(ItemSystem.PassiveSkills.Effects.Rampage.NextTurnKey),
                             Nb(ItemSystem.PassiveSkills.Effects.CounterStance.NextTurnKey), Nb(_curseKey), Nb(_trapKey), (int)ctx.GetAccumulated(_golemKey), decree,
                             // 第 3 波: 役 (SimKernel.SnapField と同じ並び)
                             deck.state.roleStreak, deck.state.roleLastFace, (int)ctx.GetAccumulated(_fateKey), (int)ctx.GetAccumulated(_fateLastKey), (int)ctx.GetAccumulated(_omniTurnKey),
                             Nb(YachtRoleEffects.BlockNextKey), Nb(YachtRoleEffects.EnemyStunKey), Nb(YachtRoleEffects.EnemyAtkCutKey), omni,
                             // 第 3 波: 汎用
                             AxGeneric.RefKensaki(_gm.Run),
                             // 第 3 波: 武器 (SimKernel.SnapField と同じ並び・70 番から)
                             (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.BloodEdict.BloodKey), (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.BloodEdict.PermAtkKey),
                             (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.UndyingBlade.StreakKey), (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.SteadfastStance.ReadyKey),
                             (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.ArmorBreak.TurnKey) == ctx.currentTurn ? (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.ArmorBreak.CountKey) : 0,
                             (int)ctx.GetAccumulated(ItemSystem.PassiveSkills.Effects.ChainBlade.RateKey), BitConverter.SingleToInt32Bits(ctx.attackDicePct), AxWeapon.Cur, ctx.enemyArmorPenNegate);
        }
        static int _fx, _baseMaxHp;
        static string _soulKey, _sickReadyKey, _sickCurKey, _censerKey, _fourNextKey, _leakKey, _lentKey, _gaugeKey, _strainKey, _vetKey, _lapisKey, _scabKey, _oneFlashKey,
            _arsKey, _whetKey, _moldKey, _curseKey, _trapKey, _golemKey, _fateKey, _fateLastKey, _omniTurnKey;
    }
}
