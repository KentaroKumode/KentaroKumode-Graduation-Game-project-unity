// [F-cmb] ランの中の戦闘のつなぎが要る、 RunSt の元の欄に無い物 (RunSt の末尾の塊 cmb)。
using System;
using System.Collections.Generic;
using CombatSystem;
using GameLoop;

namespace GpuSim
{
    /// <summary>戦闘のつなぎの状態。 乱数の連番なしのキーの数え (戦闘の中で引く物)・嵐・戦闘の頭の前の値 (StartCombatInternal が RunState から消す物)。</summary>
    public struct CmbSt
    {
        /// <summary>GameRng の連番なしのキー (ランを通して続く): terminal.shuffle / PassiveSkillManager.2 (会心) / enemy.decree13 / vesca.stagnant。</summary>
        public int cShuffle, cCrit, cDecree, cStop;
        /// <summary>CombatManager._combatSeq (この RunSt の時の値)。</summary>
        public int combatSeq;
        /// <summary>嵐の段 (FreeMapSim.StormPhase)・居る点が嵐の中 (1/0)。 地図の担当が MapSt から入れる口 (突き合わせでは本物の値)。</summary>
        public int stormPhase, inStorm;
        /// <summary>戦闘の頭の行だけ: StartCombatInternal が RunState から消す・変える前の値。</summary>
        public int preCarriedShield, prePendingShield, prePendingShieldTurns, prePendingDmgPct, prePendingDmgTurns, prePendingStarter,
                   preRinkai, preLayerNormalFights, preCombatSeq, preValid;
        public int preShuffle, preCrit, preDecree, preStop;
        public int prePhp, prePmax;   // 戦闘の頭の前の HP (同じ Step の中で戦闘の頭の後にランの HP が動く戦闘がある)   // 戦闘の頭の前の乱数の数え (BeginTerminalDeck の切りより前)
        /// <summary>2 体戦の 2 体目 (BridgeTables の敵の番号 + 1・0 = 単体)・1 体目 (同じ・付け札の enemy= から)。 敵の決まり方は取りまとめ役が持つ。</summary>
        public int enemy1, enemy2;
        /// <summary>逃げられる戦闘 (FleeAllowed)・点の種類 (TileType)。</summary>
        public int fleeAllowed, nodeType;
        /// <summary>追跡者の戦闘 (GameManager.InPursuerCombat・BOT は頭で HP が少なければ逃げる = 担当 cx)。</summary>
        public int pursuer;
        /// <summary>層の修飾 (GameManager.ActiveModifier・GatherPlayerCombatStats の出目・会心と戦闘の後の削り) がの戦闘に効く欄のビット。</summary>
        public int floorMod;
        /// <summary>層の修飾の戦闘の値 (FloorModifier: 敗北時の被ダメ軽減・毎ターン自傷・敵の毎ターン回復・会心率の加算 % の float のビット)。 取りまとめ役は FloorModifier.All[深さ] から入れる。</summary>
        public int fmDefeat, fmSelf, fmEnemyHeal, fmCritBits;
        // ── [F-cmb2] つなぎが St へ入れる、 RunSt の元の欄に無い物 (取りまとめ役は地図・時限の表から入れる) ──
        /// <summary>層の修飾の出目の最大の加算 (FloorModifier.diceMaxBonus・ctx.playerDiceMax = Max(1, 賽の最大の面 + これ))。</summary>
        public int fmDiceMax;
        /// <summary>TacticKeepValue の入力: 今の地図に起動していない・見えている・偽でない店がある (1/0)・LayerHasBoss (出口の点がボスか門・地図が無ければ 1)。</summary>
        public int tacShopAhead, tacLayerBoss;
        /// <summary>時限バフの表 (run.timedBuffs の並び) で〈時の凝視〉が〈星の加護〉より前 (1/0・両方ある時だけ効く)。 Dictionary の並び = 足した順 (消した枠は次に足した物が埋める)。</summary>
        public int gazeFirst;
        /// <summary>追跡者の性質 (FreeMapSim.Profile.id の番号 + 1: summoner/hound/sprinter/brute・0 = 無い)・その層で捕まった回数 (GameManager._pursuerFightCount)。 BuildPursuerEnemy の入力。</summary>
        public int pursuerProfile, pursuerFight;
        /// <summary>ラン番号 (AutoRunner._deckLaRunSeed = index・〈風替わりの羽根〉の見込みの種)。 記録には入れない (突き合わせが r.index を入れる・取りまとめ役はランの番号)。</summary>
        public int runIndex;
        /// <summary>[F-cmb2] 戦闘の頭の行だけ: StartCombatInternal の前の時限の効果 (TimedEffectManager.OnCombatStart が CombatStart の効果を 1 減らす前)。</summary>
        public ulong preTBuff0, preTBuff1, preTDebuff0, preTDebuff1;
        /// <summary>[F-cmb2] 戦闘の頭の行だけ: OnBattleStart の前の消耗品 (〈行商人の見本箱〉が借りた品は戦闘の頭の行の run に入っている)。</summary>
        public ulong preCons0, preCons1, preCons2, preCons3;
    }

    public static class CmbCapture
    {
        static readonly string[] Keys = { "terminal.shuffle", "PassiveSkillManager.2", "enemy.decree13", TerminalDeckState.StopRngKey };

        /// <summary>RunRefHarness.Capture の後ろ (本物の今の値)。</summary>
        public static void Fill(GameManager gm, ref CmbSt c)
        {
            var rs = GameRng.CaptureState();
            for (int i = 0; i < rs.counterKeys.Count; i++)
            {
                int k = Array.IndexOf(Keys, rs.counterKeys[i]); if (k < 0) continue;
                int v = rs.counterValues[i];
                if (k == 0) c.cShuffle = v; else if (k == 1) c.cCrit = v; else if (k == 2) c.cDecree = v; else c.cStop = v;
            }
            var cm = CombatManager.Instance;
            c.combatSeq = cm != null ? cm.RunCombatSequence : 0;
            var fm = gm.FreeMap;
            c.stormPhase = fm != null ? fm.StormPhase : 0; c.inStorm = fm != null && fm.InStorm(fm.Me) ? 1 : 0;
            var node = MapSystem.MapManager.Instance?.CurrentNode;
            bool nonTile = gm.InMapEncounterCombat || (gm.Run != null && gm.Run.shopRobberyInProgress);
            c.nodeType = nonTile ? (int)MapSystem.TileType.Battle : (node != null ? (int)node.EffectiveType : -1);
            c.fleeAllowed = cm != null && cm.FleeAllowed ? 1 : 0;
            c.pursuer = gm.InPursuerCombat ? 1 : 0;
            var fmod = gm.ActiveModifier;   // 戦闘に効く欄だけのビット (1 会心率・2 出目の最大・4 毎ターン自傷・8 敵の毎ターン回復・16 敗北時の軽減)
            if (fmod != null) { c.fmDefeat = fmod.defeatDamageReduction; c.fmSelf = fmod.perTurnSelfDamage; c.fmEnemyHeal = fmod.enemyPerTurnHeal; c.fmCritBits = BitConverter.SingleToInt32Bits(fmod.critRatePctBonus); }
            c.floorMod = fmod == null ? 0 : (fmod.critRatePctBonus != 0f ? 1 : 0) | (fmod.diceMaxBonus != 0 ? 2 : 0) | (fmod.perTurnSelfDamage != 0 ? 4 : 0) | (fmod.enemyPerTurnHeal != 0 ? 8 : 0) | (fmod.defeatDamageReduction != 0 ? 16 : 0);
            c.fmDiceMax = fmod != null ? fmod.diceMaxBonus : 0;   // [F-cmb2]
            {   // [F-cmb2] TacticKeepValue (AutoRunner.Tactics.cs:60-72) の入力
                var mm = MapSystem.MapManager.Instance; var map = mm?.CurrentMap; c.tacShopAhead = 0;
                if (map != null) foreach (var n in map.GetAllNodes()) if (!n.activated && n.revealed && n.EffectiveType == MapSystem.TileType.Shop && !n.isFalseMerchant) { c.tacShopAhead = 1; break; }
                _lhb ??= typeof(AutoTest.AutoRunner).GetMethod("LayerHasBoss", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                c.tacLayerBoss = (bool)_lhb.Invoke(null, new object[] { mm }) ? 1 : 0;
            }
            {   // [F-cmb2] 追跡者
                var pid = fm?.Profile?.id; c.pursuerProfile = pid == null ? 0 : 1 + Array.IndexOf(new[] { "summoner", "hound", "sprinter", "brute" }, pid);
                _pfc ??= typeof(GameManager).GetField("_pursuerFightCount", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                c.pursuerFight = (int)_pfc.GetValue(gm);
            }
            if (gm.Run != null) { try { GpuSim.CxBridge.TimedBits(gm.Run, out bool gf); c.gazeFirst = gf ? 1 : 0; } catch (Exception) { c.gazeFirst = 0; } }   // [F-cmb2] 移していない時限の効果は GPU の表 B が止める
        }
        static System.Reflection.MethodInfo _lhb;   // [F-cmb2]
        /// <summary>[F-cmb2] RunRefHarness.Capture の時限の効果の写し (RunVerify.cs:101-106 と同じ)。</summary>
        static void RunRefHarnessTimed(RunState r, ref RunSt s)
        {
            if (r.timedBuffs != null) foreach (var kv in r.timedBuffs) if (RunTables.BuffIdByName.TryGetValue(kv.Key, out int bid)) RunStOps.SetTimedBuff(ref s, bid, kv.Value);
            if (r.timedDebuffs != null) foreach (var kv in r.timedDebuffs) if (RunTables.DebuffIdByName.TryGetValue(kv.Key, out int did)) RunStOps.SetTimedDebuff(ref s, did, kv.Value);
        }
        static System.Reflection.FieldInfo _pfc, _sbId, _sbCtx;   // [F-cmb2]

        // 1 つ前の Tick の後の値 (戦闘の頭の行に「StartCombatInternal の前」として入れる)
        static CmbSt _pre;
        static System.Reflection.FieldInfo _hpStart;
        public static void NotePre(GameManager gm)
        {
            var r = gm.Run; if (r == null) return;
            _pre.preCarriedShield = r.carriedShield; _pre.prePendingShield = r.pendingConsShield; _pre.prePendingShieldTurns = r.pendingConsShieldTurns;
            _pre.prePendingDmgPct = r.pendingConsDmgMultPct; _pre.prePendingDmgTurns = r.pendingConsDmgMultTurns;
            _pre.prePendingStarter = (r.pendingPolishArmed ? 1 : 0) | (r.pendingOathArmed ? 2 : 0) | (r.pendingDaggerArmed ? 4 : 0);
            _pre.preRinkai = r.pendingRinkaiCarryover; _pre.preLayerNormalFights = r.layerNormalFights;
            _pre.preCombatSeq = CombatManager.Instance != null ? CombatManager.Instance.RunCombatSequence : 0;
            { var t2 = default(RunSt); RunRefHarnessTimed(r, ref t2); _pre.preTBuff0 = t2.tBuff0; _pre.preTBuff1 = t2.tBuff1; _pre.preTDebuff0 = t2.tDebuff0; _pre.preTDebuff1 = t2.tDebuff1; }   // [F-cmb2]
            CmbSt t = default; Fill(gm, ref t);
            _pre.preShuffle = t.cShuffle; _pre.preCrit = t.cCrit; _pre.preDecree = t.cDecree; _pre.preStop = t.cStop;
        }
        public static void ApplyPre(ref CmbSt c)
        {
            c.preCarriedShield = _pre.preCarriedShield; c.prePendingShield = _pre.prePendingShield; c.prePendingShieldTurns = _pre.prePendingShieldTurns;
            c.prePendingDmgPct = _pre.prePendingDmgPct; c.prePendingDmgTurns = _pre.prePendingDmgTurns; c.prePendingStarter = _pre.prePendingStarter;
            c.preRinkai = _pre.preRinkai; c.preLayerNormalFights = _pre.preLayerNormalFights; c.preCombatSeq = _pre.preCombatSeq; c.preValid = 1;
            var gm = GameManager.Instance; var cm = CombatManager.Instance;   // HP = StartCombatInternal の _hpAtCombatStart (= Min(その時のランの HP, 最大 HP)・敵の開幕の削りの前)
            _hpStart ??= typeof(CombatManager).GetField("_hpAtCombatStart", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            c.prePhp = cm != null ? (int)_hpStart.GetValue(cm) : gm.Run.playerHP; c.prePmax = gm.Run.playerMaxHP;
            c.preTBuff0 = _pre.preTBuff0; c.preTBuff1 = _pre.preTBuff1; c.preTDebuff0 = _pre.preTDebuff0; c.preTDebuff1 = _pre.preTDebuff1;   // [F-cmb2]
            {   // [F-cmb2] 消耗品は今 (戦闘の頭の行) の run から〈行商人の見本箱〉が借りた 1 つを除く (SampleBox._grantedId・同じ ctx の時だけ)
                var t3 = default(RunSt); var r3 = gm.Run;
                _sbId ??= typeof(ItemSystem.PassiveSkills.Effects.SampleBox).GetField("_grantedId", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                _sbCtx ??= typeof(ItemSystem.PassiveSkills.Effects.SampleBox).GetField("_ctx", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
                var lent = _sbId.GetValue(null) as string; bool cur = ReferenceEquals(_sbCtx.GetValue(null), ItemSystem.PassiveSkills.PassiveSkillManager.Instance?.Context);
                if (r3.ownedConsumables != null) foreach (var id in r3.ownedConsumables) if (RunTables.ConsIdByName.TryGetValue(id, out int cid)) RunStOps.AddCons(ref t3, cid, 1);
                if (lent != null && cur && RunTables.ConsIdByName.TryGetValue(lent, out int lc) && RunStOps.GetCons(ref t3, lc) > 0) RunStOps.SetCons(ref t3, lc, RunStOps.GetCons(ref t3, lc) - 1);
                c.preCons0 = t3.cons0; c.preCons1 = t3.cons1; c.preCons2 = t3.cons2; c.preCons3 = t3.cons3;
            }
            c.preShuffle = _pre.preShuffle; c.preCrit = _pre.preCrit; c.preDecree = _pre.preDecree; c.preStop = _pre.preStop;
        }
    }
}
