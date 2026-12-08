// [F-cx] ランの中の戦闘で効く物の CPU の側: 突き合わせの持たせ方 (--timed・--meta・--flaws)・表 (CxFx.X_*)・見張り・本物の RunState からの写し (CxBridge)。
// GPU の側は CxFx.cs。 持たせ方は本物のランで起きる形に寄せる: 時限の効果はイベントで付く 13 種をそれぞれ 1/4 (同時に平均 3 つ)・門の欠けはヴェスカ (--enemies vesca) と組む・
// 整備盤は本番のワーカーと同じ盤 (metaBuffMode Standard → MetaLoadout.FromLegacy(Ranks(Balanced)) = 標準の完成盤)。
using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSystem;
using EventSystem.TimedEffects;
using GameLoop;
using MetaProgression;

namespace GpuSim
{
    public static class CxTables
    {
        public static bool Timed, Meta, Flaws; public static int Floor = -1;
        /// <summary>ランの中のつなぎが St.cx を CxBridgeGpu.Fill で入れる (表の Mode に MBridge・SimTables.Build の前に立てる)。 突き合わせは false (Init の前の s.cx は捨てる)。</summary>
        public static bool Bridge;

        /// <summary>時限の効果の id (CxFx.B* の bit の並び)。 buff = 時限バフの表に入る (event_list.txt の「時限バフ[…]」)。</summary>
        public static readonly (string id, bool buff)[] Ids =
        {
            (TimedDebuffRule.MissionName, true), ("共助", true), ("啓示", true), ("星の加護", true), ("時の凝視", true), ("解放者", true), ("泉の祝福", true),
            ("中毒", false), ("亡者の招待", false), ("呪いの渇き", false), (BattleBoonRule.ToilName, false), (TimedDebuffRule.SentimentName, false), (TimedDebuffRule.GuiltName, false),
        };
        /// <summary>戦闘の中で何もしない時限の効果 (報酬・地図・物資だけ)。 RunState からの写しで素通しにする。</summary>
        static readonly HashSet<string> OutsideCombat = new HashSet<string> { "芽吹きの祈り", BattleBoonRule.InsightName, TimedDebuffRule.HelplessName /* 振り直しの上乗せは AxDie (D_Sur) */ };

        /// <summary>Program の引数 (AxDieTables.Args の後・SimTables.Build の前)。</summary>
        public static void Args(string[] args, RunState run)
        {
            Timed = Array.IndexOf(args, "--timed") >= 0;
            Meta = Array.IndexOf(args, "--meta") >= 0;
            Flaws = Array.IndexOf(args, "--flaws") >= 0;
            int fl = Array.IndexOf(args, "--floor");
            if (fl >= 0)
            {
                // 層のデバフ (深さ 5〈地獄門〉/ 6〈深淵の洗礼〉): 本物は GameManager.ActiveModifier (層に入った時)。 ダイスの最大と武器の会心は GatherPlayerCombatStats が読む
                Floor = int.Parse(args[fl + 1]);
                var m = MapSystem.FloorModifierDatabase.Get(Floor) ?? throw new Exception("その深さに層のデバフが無い: " + Floor);
                typeof(GameManager).GetProperty("ActiveModifier").SetValue(GameManager.Instance, m);
                if (GameManager.Instance.ActiveModifier != m) throw new Exception("層のデバフを当てられない");
                if (Array.IndexOf(args, "--weapons") >= 0 && m.critRatePctBonus != 0f) throw new Exception("層の会心の補正と武器の組は移していない (AxWeapon の会心率)");
            }
            if (Meta)
            {
                // 本番のワーカー (RunRef.MakeRunner) と同じ盤。 突き合わせのランは RunSpec.noMetaBuffs で始めたので、 ランの仕様の旗だけ戻す (秘宝・消耗品の付与は通さない)
                GameHooks.MetaPersistenceDisabled = true;
                var mgr = MetaProgressManager.Instance;
                mgr.ResetAll();
                AutoTest.MetaAllocationPresets.ApplyLoadout(AutoTest.MetaLoadout.FromLegacy(AutoTest.MetaAllocationPresets.Ranks(AutoTest.MetaAllocationPresets.Preset.Balanced)), "gpu_cx");
                RunSpec.Current.noMetaBuffs = false;
                int hp = mgr.State.BoardEffects.hp;
                run.playerMaxHP += hp; run.playerHP = run.playerMaxHP;   // ApplyToRunStart の HP (ゴールドは戦闘に効かない)
                MetaCheck();
                Console.WriteLine("[F-cx] 整備盤: " + MetaBuffApplicator.Describe());
            }
            AppDomain.CurrentDomain.ProcessExit += (o, e) => { if (Meta) Console.WriteLine($"[F-cx] ラストスタンドを使った戦闘 (最後の 1 戦闘を除く): {LsUsed} / {Combats}"); if (CxPursuer.On) Console.WriteLine($"[F-cx] 逃げる: 頼んだ {FleeTried} 回・逃げて終わった戦闘 {Fled} / {Combats}"); };
            if (Timed && Array.IndexOf(args, "--helpless") >= 0) throw new Exception("--timed と --helpless の組は表の順を決めていない");
        }

        /// <summary>標準の完成盤で戦闘に効く物だけが効いている (防御 = SimTables・与ダメ % / 攻撃端子調律 / ラストスタンド = CxFx)。 ほかの盤を当てたら止まる。</summary>
        internal static void MetaCheck()   // [F-cmb2] つなぎの表の作りも呼ぶ
        {
            var b = MetaProgressManager.Instance.State.BoardEffects;
            var ok = new HashSet<MetaModule> { MetaModule.LastStand, MetaModule.AttackTune, MetaModule.SparkRole };
            foreach (MetaModule m in Enum.GetValues(typeof(MetaModule)))
                if (MetaProgressManager.Instance.State.BoardHas(m) && !ok.Contains(m)) throw new Exception("移していない整備盤のモジュール: " + m);
            if (b.chargeOpening != 0 || b.blockTurn1 != 0 || b.critPct != 0 || b.handTurn1 != 0 || b.freeRerolls != 0 || b.openerFights != 0 || b.lockHp != 0)
                throw new Exception("移していない整備盤のパネルの数値 (戦闘に効く): " + MetaBuffApplicator.Describe());
            if (MetaBuffApplicator.GetBlockTerminalPerDice() != 0 || MetaBuffApplicator.GetEliteSlayerPct() != 0 || MetaBuffApplicator.GetCritDamageBonus() != 0f
                || MetaBuffApplicator.GetShieldKeepBonusPct() != 0 || MetaBuffApplicator.GetChargeCapBonus() != 0 || MetaBuffApplicator.GetPoisonApplyBonus() != 0
                || MetaBuffApplicator.GetRinkaiCarryoverRatio() != 0f || MetaBuffApplicator.GetArmorFlatReduction() != 0 || MetaBuffApplicator.GetArmorHitCap(100) != 0
                || MetaBuffApplicator.IsBattleSpiritUnlocked() || MetaBuffApplicator.GetBleedWeakenAttack(999) != 0 || MetaBuffApplicator.GetCriticalMultiplier() != 2.0f)
                throw new Exception("移していない整備盤の getter が 0 でない: " + MetaBuffApplicator.Describe());
        }

        /// <summary>表の区間 (SimTables.Build の最後・T の一番後ろ。 最後の要素 = 区間の先頭)。</summary>
        public static int[] Append(int[] t, int diceMax)
        {
            var x = new int[CxFx.X_Size];
            x[CxFx.X_Magic] = CxFx.Magic;
            x[CxFx.X_Mode] = (Timed ? CxFx.MTimed : 0) | (Meta ? CxFx.MMeta : 0) | (Flaws ? CxFx.MFlaws : 0) | (Floor >= 0 ? CxFx.MFloor : 0);
            { var fm = GameManager.Instance.ActiveModifier; if (Floor >= 0) { x[CxFx.X_FRed] = fm.defeatDamageReduction; x[CxFx.X_FSelf] = fm.perTurnSelfDamage; x[CxFx.X_FHeal] = fm.enemyPerTurnHeal; } }
            x[CxFx.X_Toil] = BattleBoonRule.ToilDamageDownPct(true, GameHooks.ToilDamageDownPct);
            x[CxFx.X_Dm] = diceMax;
            int metaPct = MetaBuffApplicator.GetOutgoingDamagePct();
            x[CxFx.X_MetaBits] = metaPct > 0 ? Bits(metaPct * 0.01f) : 0;   // Damage.cs:99 の metaPct * 0.01f (0 なら足さない)
            x[CxFx.X_PerDie] = MetaBuffApplicator.GetAttackTerminalPerDice();
            x[CxFx.X_LsOn] = MetaBuffApplicator.IsLastStandUnlocked() ? 1 : 0;
            x[CxFx.X_DrainBits] = Bits(GateFlaws.RepairHpDrainPerTurnPct);
            x[CxFx.X_IgBits] = GateFlaws.IgnitionAttackCutPct > 0f ? Bits(GateFlaws.IgnitionAttackCutPct) : 0;
            x[CxFx.X_PierceBits] = Bits(GateFlaws.TransferPierceRate);
            x[CxFx.X_RevBits] = Bits(LastStand.RevivalHpPct);
            x[CxFx.X_LibBits] = Bits(0.1f);   // LiberatorEffect: Mathf.CeilToInt(combat.PlayerMaxHP * 0.1f) (本体の式の中の定数・読めない)
            x[CxFx.X_FleeBits] = Bits(CxPursuer.FleeRatio);
            if (CxPursuer.On) x[CxFx.X_Mode] |= CxFx.MPursuer;
            if (Bridge) { if (x[CxFx.X_Mode] != 0) throw new Exception("つなぎ (Bridge) と突き合わせの持たせ方は組まない"); x[CxFx.X_Mode] = CxFx.MBridge; }
            x[CxFx.X_TorchCode] = ItemReg.Code.TryGetValue(ItemSystem.PassiveItems.TorchRevival.TorchId, out int torch) ? torch : 0;
            x[CxFx.X_Poison] = 2;             // PoisonEffect: DamagePlayerDirect(2) (同上)
            {   // 〈亡者の招待〉の率は本物の Apply を呼んで読む
                var ctx = new ItemSystem.PassiveSkills.CombatContext(100);
                new EventSystem.TimedEffects.Effects.DeadInvitationEffect().Apply(ctx, null, null);
                x[CxFx.X_RecvBits] = Bits(ctx.receivedDamageBonus);
                var c2 = new ItemSystem.PassiveSkills.CombatContext(100);
                new EventSystem.TimedEffects.Effects.MutualAidEffect().Apply(c2, null, null);
                new EventSystem.TimedEffects.Effects.CursedThirstEffect().Apply(c2, null, null);
                if (!c2.halveFirstEnemyAttack || !c2.healHalved) throw new Exception("〈共助〉〈呪いの渇き〉の旗が想定と違う");
            }
            if (GateFlaws.RepairHealMult != 0.5f) throw new Exception("〈不完全な修復〉の回復の倍率 (Items.cs の Fx.Heal の定数) が 0.5 でない");
            // 時限の効果の登録が想定どおり (足したら止まる)
            TimedEffectRegistry.EnsureInitialized();
            var reg = (System.Collections.IDictionary)typeof(TimedEffectRegistry).GetField("registry", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            foreach (string id in reg.Keys)
                if (Array.FindIndex(Ids, e => e.id == id) < 0 && !OutsideCombat.Contains(id) && id != "獣の絆")
                    throw new Exception("移していない時限の効果: " + id);
            var tt = new int[t.Length + CxFx.X_Size + 1];
            Array.Copy(t, tt, t.Length); x.CopyTo(tt, t.Length); tt[tt.Length - 1] = t.Length;
            return tt;
        }

        static int Bits(float f) => BitConverter.SingleToInt32Bits(f);

        /// <summary>本物の側の戦闘の頭 (RefHarness.RunCombat・GatherPlayerCombatStats の後・StartCombat の前): GPU と同じ式で時限の効果・門の欠けを持たせる。</summary>
        public static void RefBegin(int combatIndex, RunState run, int diceMax)
        {
            if (Timed)
            {
                if (diceMax != SimTables.T[SimTables.T[SimTables.T.Length - 1] + CxFx.X_Dm]) throw new Exception("出目の最大が表と違う (武器で変わる?)");
                int b = CxFx.TimedOf(combatIndex);
                // 表を作り直す (Dictionary.Clear の後は足した順に並ぶ = OnRoll が掛ける順)。 〈無力感〉(--helpless) は組まない (Args の見張り)
                run.timedBuffs.Clear(); run.timedDebuffs.Clear();
                for (int q = 0; q < Ids.Length; q++)
                {
                    int k = (b & CxFx.BGazeFirst) != 0 && (q == 3 || q == 4) ? 7 - q : q;   // 〈時の凝視〉を〈星の加護〉より先に入れる組
                    if ((b & (1 << k)) == 0) continue;
                    (Ids[k].buff ? run.timedBuffs : run.timedDebuffs)[Ids[k].id] = 99;   // 戦闘の終わりに 1 つ減る・戦闘の頭で減る物もあるので多めに
                }
                if (Environment.GetEnvironmentVariable("CX_DBG") == "1") Console.WriteLine($"[cx-dbg] 戦闘 {combatIndex} 時限 {b} = {string.Join(",", run.timedBuffs.Keys)} / {string.Join(",", run.timedDebuffs.Keys)}");
                if (BitsOf(run) != b) throw new Exception("時限の効果の写し (CxBridge.TimedBits) が持たせた旗と違う");
            }
            if (Flaws) run.gateFlaws = (GateFlaw)CxFx.FlawsOf(combatIndex);
            if (CxPursuer.On) { CxPursuer.Cur = combatIndex % SimTables.EnemyStarts; run.playerHP = CxPursuer.HpOf(combatIndex, run.playerMaxHP); _flee = (float)run.playerHP / run.playerMaxHP < CxPursuer.FleeRatio; }   // ShouldFleePursuer
            if (Meta) { if (run.lastStandActive) LsUsed++; run.lastStandActive = false; }   // 1 戦闘 = 1 ラン (前の戦闘で使ったかを [診断] で数える)
            Combats++;
        }

        public static long LsUsed, Combats;
        static int BitsOf(RunState run) { int b = CxBridge.TimedBits(run, out _); return b; }

        static bool _flee; public static long Fled, FleeTried;
        /// <summary>本物の側の毎ターンの頭 (ExecuteTurn の前・RunCombatWithItems の消耗品の後): 追跡者の戦闘で頭の 2 ターン (CurrentCombatTurn ≤ 1) に逃げる (AutoRunner.Combat.cs:138)。</summary>
        public static void RefBeforeTurn(CombatManager cm)
        {
            if (!CxPursuer.On) return;
            cm.FleeAllowed = true;   // BeginPursuerFight (GameManager.FreeMap.cs:479)
            if (cm.CurrentCombatTurn <= 1 && _flee && cm.RequestFlee()) FleeTried++;
        }
        public static void RefEnd(bool fled) { if (fled) Fled++; if (Environment.GetEnvironmentVariable("CX_DBG") == "1") { var r = GameManager.Instance.Run; Console.WriteLine($"[cx-dbg] ls={r.lastStandActive} unlocked={MetaBuffApplicator.IsLastStandUnlocked()} rev={LastStand.RevivalCount[1]} torch={r.ownedPassiveItems.Contains(ItemSystem.PassiveItems.TorchRevival.TorchId)} items={string.Join(",", r.ownedPassiveItems)}"); } }

        /// <summary>本物の側の戦闘の始めの見張り (StartCombat の後)。</summary>
        public static void RefCheck(ItemSystem.PassiveSkills.CombatContext ctx)
        {
            if (ctx.playerDamageNegateCharges != 0) throw new Exception("〈獣の絆〉(被弾の無効) は移していない");
            var fm = GameManager.Instance.ActiveModifier;
            if (Floor >= 0 && fm != MapSystem.FloorModifierDatabase.Get(Floor)) throw new Exception("層のデバフが持たせた物と違う");
            if (Floor < 0 && fm != null && (fm.defeatDamageReduction != 0 || fm.perTurnSelfDamage != 0 || fm.enemyPerTurnHeal != 0 || fm.diceMaxBonus != 0 || fm.critRatePctBonus != 0f || fm.maxHPBonus != 0))
                throw new Exception("層のデバフ (FloorModifier・深さ 5/6) の戦闘の中の効果は移していない: " + fm.id);
        }
    }

    /// <summary>[F-cx] 本物の RunState から CxBridgeGpu.Fill の値を作る (つなぎの担当 cmb の CPU の側・本物の記録の写し)。 移していない物は止める。</summary>
    public static class CxBridge
    {
        /// <summary>run.timedBuffs / timedDebuffs → CxFx.B* の旗。 戦闘の中で効かない物は素通し・登録の無い物と〈獣の絆〉は止める。 gazeFirst = 〈時の凝視〉が〈星の加護〉より表の前。</summary>
        public static int TimedBits(RunState run, out bool gazeFirst)
        {
            int b = 0; gazeFirst = false; int star = -1, gaze = -1, i = 0;
            foreach (var d in new[] { run.timedBuffs, run.timedDebuffs })
            {
                if (d == null) continue;
                foreach (var kv in d)
                {
                    i++;
                    if (kv.Value <= 0) continue;
                    int k = Array.FindIndex(CxTables.Ids, e => e.id == kv.Key);
                    if (k < 0)
                    {
                        if (kv.Key == TimedDebuffRule.HelplessName || kv.Key == "芽吹きの祈り" || kv.Key == BattleBoonRule.InsightName) continue;
                        if (TimedEffectRegistry.Get(kv.Key) == null) continue;   // 登録の無い名前は本物も何もしない
                        throw new Exception("移していない時限の効果: " + kv.Key);
                    }
                    if (CxTables.Ids[k].buff != (d == run.timedBuffs)) throw new Exception("時限の効果がバフとデバフの逆の表にある: " + kv.Key);
                    b |= 1 << k;
                    if (k == 3) star = i; if (k == 4) gaze = i;
                }
            }
            if (star >= 0 && gaze >= 0 && gaze < star) { gazeFirst = true; b |= CxFx.BGazeFirst; }
            if (b != 0 && GameHooks.ToilDamageDownPct != BattleBoonRule.DefaultToilDamageDownPct && (b & CxFx.BToil) != 0)
                throw new Exception("〈徒労〉の削りが既定でない (表 X_Toil は起動時の値)");
            return b;
        }

        /// <summary>ラストスタンドが使えるか (LastStand.TryConsumeLastStandInCombat の前提: 盤にある・まだ使っていない・灯火に譲らない)。</summary>
        public static int LastStandAvail(RunState run, bool isBoss)
            => MetaBuffApplicator.IsLastStandUnlocked() && !run.lastStandActive
               && !( !isBoss && run.ownedPassiveItems != null && run.ownedPassiveItems.Contains(ItemSystem.PassiveItems.TorchRevival.TorchId)) ? 1 : 0;

        /// <summary>CxBridgeGpu.Fill の引数を RunState から (diceMax = GatherPlayerCombatStats の playerDiceMax)。</summary>
        public static void FromRun(RunState run, bool isBoss, int diceMax, out int timedBits, out int gateFlaws, out int metaOn, out int lastStandAvail, out int runMaxHp,
                                   out int floorRed, out int floorSelf, out int floorHeal)
        {
            var fm = GameManager.Instance?.ActiveModifier;   // 層に入った時に決まる (FloorModifierDatabase.Get(Depth))
            floorRed = fm?.defeatDamageReduction ?? 0; floorSelf = fm?.perTurnSelfDamage ?? 0; floorHeal = fm?.enemyPerTurnHeal ?? 0;
            timedBits = TimedBits(run, out _);
            gateFlaws = (int)run.gateFlaws;
            metaOn = RunSpec.NoMeta ? 0 : 1;
            lastStandAvail = LastStandAvail(run, isBoss);
            runMaxHp = run.playerMaxHP;
        }
    }
}
