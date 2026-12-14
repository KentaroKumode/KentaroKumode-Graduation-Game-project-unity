// [rest-b] 担当 B の CPU の側: 表 (T[RestB.TIdx])・突き合わせの持たせ方・本物の側の毎ターンの頭 (RunCombatWithItems の形)・Snap・場面の数え。
using System;
using System.Reflection;
using CombatSystem;
using GameLoop;
using ItemSystem.PassiveSkills;
using SGP = ItemSystem.PassiveSkills.Effects.SaintGeorgesPhases;

namespace GpuSim
{
    public static partial class RestBTables
    {
        public static string SgName => new SGP().SkillId;
        public static bool IsSg(string id) => id == BossIds.Layer5Hidden;

        /// <summary>T[RestB.TIdx] の値 (SimTables.Build の後ろで入れる)。</summary>
        public static int TableValue()
        {
            int sg = Array.IndexOf(SimTables.EnemyIds, BossIds.Layer5Hidden);
            if (sg > 254) throw new Exception("5 層裏の敵の番号が 8 bit に入らない");
            int rc = ItemReg.Code.TryGetValue(ItemIds.ChevalierRapier, out int c) ? c : 0;
            if (SGP.P1AtkCut < 0) throw new Exception("想定外の定数");
            return (sg + 1) | (rc << 8);
        }

        /// <summary>"rapier" = 〈シュヴァリエのレイピア〉+ 移した品 (山札は端子の流れの時だけ) から 1〜3 個。</summary>
        public static bool Pool(string mode, int[] it)
        {
            if (mode != "rapier" && mode != "pouch") return false;
            it[TI.I_Mode] = 1;
            var kit = mode == "rapier" ? new[] { ItemIds.ChevalierRapier } : new[] { ItemIds.LinkPouch, ItemIds.LinkBottomless };   // pouch = 〈帯革の薬嚢〉〈二度点きの燐寸〉(消耗品と組む)
            foreach (var id in kit) it[TI.I_Kit + it[TI.I_KitCount]++] = ItemReg.Code[id];
            for (int c = 1; c < Band.Weapon; c++)
                if (ItemReg.Id[c] != null && (AxTerm.Mode != 0 || c < Band.Deck || c >= Band.Role) && Array.IndexOf(kit, ItemReg.Id[c]) < 0) ItemReg.AddPool(it, c);
            return true;
        }

        // ── 本物の側 ──
        static MethodInfo _toggle;
        static string _vialKey;
        static string _kPhase, _kP2, _kPT, _kBT, _kHp, _kDownT;
        public static long SgFights, SgPhaseSwitch, SgPlayerTouche, SgBossTouche, SgDuelWin, RapierToggles, RapierFights;

        public static void RefCheck(RunState run)
        {
            if (run.defeatedSaintGeorges) throw new Exception("剣聖を倒したランのレイピアの会心倍率 +1.0 は移していない");
        }

        /// <summary>RunCombatWithItems の毎ターンの頭 (AutoRunner.Combat.cs:95-98): シュヴァリエ戦のレイピアの切り替え。</summary>
        public static void RefBeforeTurn(CombatManager cm, RunState run, CombatContext ctx)
        {
            if (!RefHarness.Super) return;
            if (_toggle == null) _toggle = typeof(AutoTest.AutoRunner).GetMethod("AutoToggleRapierVsSaintGeorges", BindingFlags.Instance | BindingFlags.NonPublic);
            bool before = Consumables.RapierContreOn(ctx);
            _toggle.Invoke(RefSuper.Runner, new object[] { cm, run });
            if (before != Consumables.RapierContreOn(ctx)) RapierToggles++;
            RefEmergency(cm, run, ctx);
        }

        static void Keys()
        {
            if (_kPhase != null) return;
            string K(string n) => (string)typeof(SGP).GetField(n, BindingFlags.Static | BindingFlags.NonPublic).GetRawConstantValue();
            _kPhase = K("KPhase"); _kP2 = K("KP2Left"); _kPT = K("KPlayerTouche"); _kBT = K("KBossTouche"); _kHp = K("KTurnStartHp"); _kDownT = K("KLastDownToucheT");
        }

        static int _pPhase, _pPT, _pBT, _pAtk;
        public static long PainProcN;
        public static void RefBegin(string enemyId, RunState run)
        {
            if (IsSg(enemyId)) { SgFights++; if (run.ownedPassiveItems.Contains(ItemIds.ChevalierRapier)) RapierFights++; }
            _pPhase = 1; _pPT = 0; _pBT = 0; _pAtk = 0;
        }

        /// <summary>[Snap] 138 番から (RestB.SnapField と同じ並び)。 場面の数えもここ (ターンの終わりごと)。</summary>
        public static int[] Capture(CombatContext ctx, string enemyId)
        {
            Keys();
            var e = RefHarness.Enemy(enemyId);
            if (_vialKey == null) _vialKey = (string)typeof(ItemSystem.PassiveSkills.Effects.BottomlessVial).GetField("StateKey", BindingFlags.Static | BindingFlags.NonPublic).GetRawConstantValue();
            ulong cons = 0;
            foreach (var id in GameManager.Instance.Run.ownedConsumables) { int k = Array.IndexOf(ConsIds, id); if (k < 0 && TacTables.Kind(id) >= 0) continue; /* [F-tac] 戦術の消耗品・古い手紙・囮罠は TacTables.Capture */ if (k < 0) throw new Exception("移していない消耗品を持っている: " + id); cons += 1UL << (4 * k); }
            if (ctx.consDmgMultTurnsLeft > 0 || ctx.GetAccumulated(Consumables.OldLetterGuardKey) > 0f) throw new Exception("移していない消耗品の効果が立った");
            if (ctx.consDiceRoll > _pAtk) { PainProcN++; _pAtk = ctx.consDiceRoll; }   // 〈痛覚遮断剤〉が発動した
            int phase = (int)ctx.GetAccumulated(_kPhase), pT = (int)ctx.GetAccumulated(_kPT), bT = (int)ctx.GetAccumulated(_kBT);
            if (IsSg(enemyId))
            {
                if (phase != _pPhase) SgPhaseSwitch++;
                if (pT > _pPT) { SgPlayerTouche++; if (pT >= SGP.ToucheWinNeed) SgDuelWin++; }
                if (bT > _pBT) SgBossTouche++;
                _pPhase = phase; _pPT = pT; _pBT = bT;
            }
            return new[]
            {
                phase, (int)ctx.GetAccumulated(_kP2), pT, bT, (int)ctx.GetAccumulated(_kHp), (int)ctx.GetAccumulated(_kDownT),
                ctx.enemyArmorPen - GameHooks.EnemyArmorPen(e.id, e.armorPen), Consumables.RapierContreOn(ctx) ? 1 : 0, (int)ctx.GetAccumulated(Consumables.RapierReleaseTurnKey),
                (int)(uint)cons, (int)(uint)(cons >> 32), ctx.consDmgMultPct,
                (ctx.polishArmed ? 1 : 0) | (ctx.oathArmed ? 2 : 0) | (ctx.oathBroken ? 4 : 0) | (ctx.daggerArmed ? 8 : 0) | (ctx.painkillerArmedThisTurn ? 16 : 0) | (ctx.painkillerProcced ? 32 : 0),
                (int)ctx.GetAccumulated(_vialKey), ctx.consDiceRoll,
            };
        }

        // ── 消耗品 ──
        /// <summary>--cons の持たせ方 (0 = なし・1 = mix (0〜4 個)・2 = mix+ (2〜8 個))。</summary>
        public static int ConsMode;
        /// <summary>--hp1: 戦闘の 1/4 を HP 1 で始める (〈痛覚遮断剤〉の発動・RestB.Hp1 と同じ式)。</summary>
        public static bool Hp1;
        /// <summary>RestB の種類の番号 → 品の id (RestB.K* と同じ並び)。 戦闘の中で BOT が使う物だけ (下の注)。</summary>
        public static readonly string[] ConsIds =
        {
            ItemIds.HealPotion1, ItemIds.HealPotion2, ItemIds.HealPotion3, ItemIds.HealPotion4,
            ItemIds.Talisman1, ItemIds.Talisman2, ItemIds.Talisman3, ItemIds.Talisman4,
            ItemIds.PowerOil1, ItemIds.PowerOil2, ItemIds.PowerOil3, ItemIds.PowerOil4,
            ClassStarter.PolishId, ClassStarter.OathId, ClassStarter.DaggerId, ClassStarter.PainkillerId,
        };
        // 持たせない物 (見張り = 持っていたら止める): 〈痛覚遮断剤〉(BeginNewTurn の Phase A の発動・攻撃 +10・ターンの終わりの死・BOT の finalPct は移していない)・
        //   戦術の消耗品 (AutoRunner.Tactics.cs の UseTacticsThisTurn = 候補ごとに配線を解き直す別の見積もり)・古い手紙・賢者の石・囮 (BOT は戦闘の中で使わない)。

        public static void Items(int[] it)
        {
            int b = TI.I_RestB;
            it[b + RestB.R_Mode] = ConsMode;
            it[b + RestB.R_Hp1] = Hp1 ? 1 : 0;
            for (int k = 0; k < 4; k++)
            {
                it[b + RestB.R_Heal + k] = BitConverter.SingleToInt32Bits(Consumables.HealRatio(ConsIds[k]));
                it[b + RestB.R_Tal + k] = Consumables.ShieldAmount(ConsIds[RestB.KTal + k]);
            }
            for (int k = 0; k < 4; k++) it[b + RestB.R_Oil + k] = Consumables.PowerOilPct(ConsIds[RestB.KOil + k]);
            for (int k = 0; k < RestB.NK; k++) it[b + RestB.R_Tier + k] = ItemIds.ConsTierOf(ConsIds[k]);
            var pol = AutoTest.PolicyParameters.Current;
            it[b + RestB.R_Em] = BitConverter.SingleToInt32Bits(pol.emergencyHealRatio);
            for (int ko = 0; ko < AxDie.RwGroups; ko++)
            {
                Escalation.StageOffset = ko;
                for (int t = 0; t <= 300; t++) it[b + RestB.R_Mul + ko * 301 + t] = BitConverter.SingleToInt32Bits(Escalation.GetMultiplier(null, Math.Max(1, t)));
            }
            Escalation.StageOffset = 0;
            if (SimTables.EnemyIds.Length > RestB.R_EnemyMax) throw new Exception("消耗品の表の敵の欄が足りない");
            for (int ei = 0; ei < SimTables.EnemyIds.Length; ei++)
            {
                var e = BossParams.Apply(RefHarness.Enemy(SimTables.EnemyIds[ei]));
                it[b + RestB.R_Enemy + 2 * ei] = e.EffectiveBaseAttack + e.EffectiveRollCount * e.EffectiveRollMax;
                int maxHit = (e.EffectiveBaseAttack + e.EffectiveRollCount * e.EffectiveRollMax) * (e.criticalNumerator > 0 ? 2 : 1);
                it[b + RestB.R_Enemy + 2 * ei + 1] = (BossIds.IsBoss(e.id) || e.threat >= pol.importantThreatThreshold ? 1 : 0) | (maxHit << 1);
            }
            if (ConsMode == 0) return;
            // 見張り: 種類の表と本物が同じ (Apply の量・系統)・油の % は本物の ctx に使って比べる
            for (int k = 0; k < 4; k++)
            {
                int oilPct = Consumables.PowerOilPct(ConsIds[RestB.KOil + k]);
                if (oilPct <= 0) throw new Exception("油の % の表が想定外");
                var ctx = new CombatContext(100);
                var m = typeof(Consumables).GetMethod("AddTimedDmgMult", BindingFlags.Static | BindingFlags.NonPublic);
                m.Invoke(null, new object[] { null, ctx, oilPct, -1 });
                if (ctx.consDmgMultPct != oilPct) throw new Exception("油の % の読み方が違う");
            }
            if (!RefSuper.Runner.v3.superConsumables || !RefSuper.Runner.v3.superDefense) throw new Exception("superConsumables の前提が違う");
            if (Consumables.ShieldAmount(ItemIds.Talisman1) <= 0 || Consumables.HealRatio(ItemIds.HealPotion1) <= 0f) throw new Exception("消耗品の表が想定外");
            // 挑戦カードの消耗品上限 (Bag v1) / 回復倍率 (Heal / HealUp / SinGluttony) は GPU 側 s.chal で動的反映
        }

        /// <summary>本物の側: 戦闘 c の消耗品 (GPU の RestB.ConsOf と同じ式)。</summary>
        public static void RefSetCons(int c, RunState run)
        {
            run.ownedConsumables.Clear();
            ulong v = RestB.ConsOf(c, ConsMode);
            if (run.terminalDeck.Exists(id => !TerminalCards.Get(id).basic) && run.ownedPassiveItems.Contains(ItemIds.LinkPouch)) { v = 0; PouchTermSkipped++; }   // GPU の RestB.BattleStart と同じ
            for (int k = 0; k < RestB.NK; k++) for (int q = 0; q < (int)((v >> (4 * k)) & 15); q++) run.ownedConsumables.Add(ConsIds[k]);
            run.oldLetterUsesSpent = 0;
            TacTables.RefSet(c, run);   // [F-tac] 戦術の消耗品 (GPU の Tac.BattleStart と同じ式)
            if (AxTerm.Mode != 0 && run.ownedConsumables.Count > 0 && run.ownedPassiveItems.Contains(ItemIds.LinkPouch))
                throw new Exception("〈帯革の薬嚢〉× 端子の流れ × 消耗品は移していない (DrawIntoHand の RebuildBoard)");
            HeldN += run.ownedConsumables.Count;
            if (run.ownedConsumables.Count > 0) { ConsFights++; if (run.ownedPassiveItems.Contains(ItemIds.LinkPouch)) PouchFights++; if (run.ownedPassiveItems.Contains(ItemIds.LinkBottomless)) VialFights++; }
        }

        static MethodInfo _useFirst, _bestHeal, _estMax, _flee;
        static object UF(RunState run, params string[] ids) => _useFirst.Invoke(RefSuper.Runner, new object[] { run, ids });

        /// <summary>RunCombatWithItems の戦闘の頭 (AutoRunner.Combat.cs:31-75 の写し・使う関数は本物の BOT の私的な関数)。</summary>
        public static void RefCombatStart(CombatManager cm, RunState run)
        {
            if (ConsMode == 0 || !RefHarness.Super || !cm.IsCombatActive) return;
            var t = typeof(AutoTest.AutoRunner);
            const BindingFlags P = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;
            if (_useFirst == null)
            {
                _useFirst = t.GetMethod("UseFirst", P); _bestHeal = t.GetMethod("UseBestHeal", P); _flee = t.GetMethod("ShouldFleePursuer", P);
                foreach (var m in t.GetMethods(P)) if (m.Name == "EstimateMaxHit" && m.GetParameters().Length == 3) _estMax = m;
            }
            var e0 = cm.CurrentEnemy;
            var polC = AutoTest.PolicyParameters.Current;
            bool important = false;
            if (e0 != null)
            {
                bool boss = BossIds.IsBoss(e0.id);
                int maxHit = (e0.EffectiveBaseAttack + e0.EffectiveRollCount * e0.EffectiveRollMax) * (e0.criticalNumerator > 0 ? 2 : 1);
                important = boss || e0.threat >= polC.importantThreatThreshold || maxHit * 2 >= Math.Max(1, cm.PlayerHP);
            }
            if (!important) return;
            bool desperate = BossIds.IsBoss(e0?.id) || (run.playerMaxHP > 0 && cm.PlayerHP * 3 <= run.playerMaxHP);
            if (desperate) UF(run, ItemIds.PowerOil4, ItemIds.PowerOil3, ItemIds.PowerOil2, ItemIds.PowerOil1);
            else UF(run, ItemIds.PowerOil2, ItemIds.PowerOil1);
            if (run.playerMaxHP > 0 && cm.PlayerHP * 10 >= run.playerMaxHP * 9) UF(run, ClassStarter.OathId);
            UF(run, ClassStarter.DaggerId);
            UF(run, ClassStarter.PolishId);
            if (desperate) UF(run, ClassStarter.PainkillerId);
        }

        /// <summary>RunCombatWithItems の毎ターンの頭の緊急回復と逃げる (Combat.cs:100-139)。</summary>
        static void RefEmergency(CombatManager cm, RunState run, CombatContext ctx)
        {
            if (ConsMode == 0) return;
            if (ctx.bossDiceBonus != 0) throw new Exception("bossDiceBonus は移していない (EstimateMaxHit)");
            var e = cm.CurrentEnemy;
            if (e != null)
            {
                int maxHit = (int)_estMax.Invoke(null, new object[] { e, cm.CurrentCombatTurn, ctx });
                bool isVesca = e.id != null && e.id.StartsWith(BossIds.Layer7Prefix, StringComparison.Ordinal);
                bool isBoss = BossIds.IsBoss(e.id);
                int chip = ctx.massiveBleedStacks * ItemSystem.PassiveSkills.Effects.VescaRelicPool.MassiveBleedDamagePerStack
                         + (isVesca ? UnityEngine.Mathf.CeilToInt(cm.PlayerMaxHP * ItemSystem.PassiveSkills.Effects.RiftHeldOpen.PlayerLossRate) : 0)
                         + GateFlaws.RepairDrainAmount(run, cm.PlayerMaxHP);
                int lethal = maxHit + chip;
                int healTrigger = UnityEngine.Mathf.RoundToInt(maxHit * AutoTest.PolicyParameters.Current.emergencyHealRatio);
                if (cm.PlayerHP <= lethal)
                {
                    for (int hg = 0; hg < 6 && cm.PlayerHP <= lethal && cm.PlayerHP < cm.PlayerMaxHP; hg++)
                    {
                        int prev = cm.PlayerHP;
                        if (!(bool)_bestHeal.Invoke(RefSuper.Runner, new object[] { run, cm.PlayerHP, lethal }) || cm.PlayerHP <= prev) break;
                    }
                }
                else if (cm.PlayerHP <= healTrigger || (isVesca && cm.PlayerHP * 2 <= cm.PlayerMaxHP))
                {
                    if (isBoss)
                        UF(run, ItemIds.HealPotion2, ItemIds.HealPotion1, ItemIds.HealPotion3, ItemIds.HealPotion4);
                    else
                        UF(run, ItemIds.HealPotion2, ItemIds.HealPotion1);
                }
            }
            if (cm.CurrentCombatTurn <= 1 && (bool)_flee.Invoke(null, new object[] { run, GameManager.Instance })) throw new Exception("逃げる (追跡者の戦闘) は移していない");
        }

        public static long PouchTermSkipped;
        public static long ConsFights, HeldN, PouchFights, VialFights, PouchN, VialKeep, VialReuse;
        public static readonly long[] UsedN = new long[RestB.NK];
        /// <summary>GPU の書き出し (RestB.Write) から使った数を足す (突き合わせで一致した戦闘は本物と同じ)。</summary>
        public static void Note(int[] go, int o)
        {
            ulong u = (uint)go[o] | ((ulong)(uint)go[o + 1] << 32);
            for (int k = 0; k < RestB.NK; k++) UsedN[k] += (long)((u >> (4 * k)) & 15);
            PouchN += go[o + 2] & 0xFFFF; int vs = go[o + 2] >> 16; if (vs >= 1) VialKeep++; if (vs == 2) VialReuse++;
        }

        public static readonly string[] SnapNames = { "5 層裏の構え", "構え 2 の残り", "プレイヤーの一本", "シュヴァリエの一本", "ターンの頭の敵 HP (5 層裏)", "ダウンで一本を取ったターン", "一本で足した敵の貫通", "コントラタック", "レイピアを解いた次のターン" };

        public static void Report()
        {
            if (ConsFights > 0)
            {
                var sb = new System.Text.StringBuilder($"消耗品: 持たせた戦闘 {ConsFights}・持たせた数 {HeldN}・〈帯革の薬嚢〉を持つ戦闘 {PouchFights} (働いた {PouchN} 回)・〈二度点きの燐寸〉を持つ戦闘 {VialFights} (残した {VialKeep}・残した品をもう 1 回使った {VialReuse})・端子の流れで〈帯革の薬嚢〉を持つので消耗品を持たせなかった戦闘 {PouchTermSkipped}" + "\n消耗品を使った回数:");
                long all = 0; for (int k = 0; k < RestB.NK; k++) { sb.Append($" {ConsIds[k]} {UsedN[k]}"); all += UsedN[k]; }
                sb.Append($" (計 {all})・〈痛覚遮断剤〉が発動した {PainProcN}");
                Console.WriteLine(sb);
            }
            if (SgFights > 0)
                Console.WriteLine($"5 層裏の戦闘: {SgFights} (レイピアを持つ {RapierFights})・構えの切り替え {SgPhaseSwitch}・プレイヤーの一本 {SgPlayerTouche} (三本先取 {SgDuelWin})・シュヴァリエの一本 {SgBossTouche}・レイピアの切り替え {RapierToggles}");
        }
    }
}
