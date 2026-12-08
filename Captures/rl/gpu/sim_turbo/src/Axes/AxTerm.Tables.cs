// 端子の流れの CPU の側: 端子の表 (TerminalCards.All をそのまま読む)・突き合わせの山札 (--items term / term+)・見張り。
using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSystem;
using GameLoop;

namespace GpuSim
{
    public static partial class AxTerm
    {
        /// <summary>突き合わせの持たせ方 (0 = 初めの山札だけ・1 = term・2 = term+)。 Program の --items term / term+ (秘宝なし) か --deck term / term+ (秘宝の組と一緒・第 3 波) で決まる。</summary>
        public static int Mode;
        /// <summary>追加の札の候補の絞り (0 = 全部・1 = 使い捨て・補助・常設・条件つきの札だけ・--items deck+ = 山札の軸の品が働く札)。</summary>
        public static int PoolBias;
        /// <summary>候補に入れない札 (理由): 基本の札・〈時計〉= 時計の賽の札 (山札に入らない)。 〈火種〉(臨界を起こす) は第 3 波で通した。</summary>
        static bool Excluded(TerminalDef d) => d.basic;

        static readonly string[] EffIds =
        {
            TerminalIds.Attack, TerminalIds.Block, TerminalIds.Charge, TerminalIds.Clock, TerminalIds.Igniter, TerminalIds.Detector, TerminalIds.DischargeTube, TerminalIds.Deathwish,
            TerminalIds.Relay, TerminalIds.Grinder, TerminalIds.Oscillator, TerminalIds.Twin, TerminalIds.Fuse, TerminalIds.Ground, TerminalIds.Insulator, TerminalIds.Parry,
            TerminalIds.Breaker, TerminalIds.Rectifier, TerminalIds.Battery, TerminalIds.Heal, TerminalIds.Capacitor, TerminalIds.Arrester, TerminalIds.Transformer,
            TerminalIds.Switchboard, TerminalIds.Amplifier, TerminalIds.VacuumTube, TerminalIds.Resonator, TerminalIds.Foundry, TerminalIds.Coolant, TerminalIds.Counter,
            TerminalIds.Preheater, TerminalIds.Mains, TerminalIds.TwinShot, TerminalIds.Harvester, TerminalIds.Whet, TerminalIds.LootBox, TerminalIds.Stripper, TerminalIds.Doubler,
            TerminalIds.Retainer, TerminalIds.StopSignal, TerminalIds.Fork, TerminalIds.Sight, TerminalIds.VitalRead, TerminalIds.Barb, TerminalIds.BloodTap, TerminalIds.Mister,
            TerminalIds.PoisonScale, TerminalIds.Stoker, TerminalIds.AfterHeat, TerminalIds.Leak, TerminalIds.BigDischarge, TerminalIds.Patch, TerminalIds.ShieldPush,
            TerminalIds.Detonator, TerminalIds.Piercer, TerminalIds.ReliefValve, TerminalIds.FirstAid, TerminalIds.FullCharge, TerminalIds.CoolShot, TerminalIds.Copier,
            TerminalIds.BurnOut, TerminalIds.BurnSlash, TerminalIds.Reload, TerminalIds.OneCut, TerminalIds.Gear, TerminalIds.Bell, TerminalIds.Mikiri, TerminalIds.Crush,
            TerminalIds.ReloadStand, TerminalIds.CommandArrow,
        };
        /// <summary>溜まりの欄 (札の名前ごと): 〈力溜め〉〈力溜め＋〉〈防御陣〉〈防御陣＋〉〈打ち直し〉〈鎮静香〉〈鎮静香＋〉。</summary>
        public static readonly string[] GaugeNames =
        {
            TerminalIds.Capacitor, TerminalIds.Upgraded(TerminalIds.Capacitor), TerminalIds.Arrester, TerminalIds.Upgraded(TerminalIds.Arrester),
            TerminalIds.Foundry, TerminalIds.Coolant, TerminalIds.Upgraded(TerminalIds.Coolant),
        };
        public static readonly List<int> PoolCodes = new List<int>();
        /// <summary>軸の名前 (AxisRules・CF_Axis と品の軸の添字 + 1)。</summary>
        static readonly string[] Axes = { ItemSystem.PassiveSkills.AxisRules.Crit, ItemSystem.PassiveSkills.AxisRules.Bleed, ItemSystem.PassiveSkills.AxisRules.Poison,
            ItemSystem.PassiveSkills.AxisRules.Heat, ItemSystem.PassiveSkills.AxisRules.Charge, ItemSystem.PassiveSkills.AxisRules.Shield, ItemSystem.PassiveSkills.AxisRules.Gold,
            ItemSystem.PassiveSkills.AxisRules.Deck, ItemSystem.PassiveSkills.AxisRules.Support };
        /// <summary>[見張り] 軸 ax の品の id を 1 つ (items.json から・無ければ null)。</summary>
        static string AxisItem(string ax)
        {
            foreach (var e in ItemSystem.ItemDatabase.Instance.GetAllItems()) if (e.axis == ax) return e.id;
            return null;
        }

        public static bool Pool(string mode, int[] it)
        {
            if (mode != "term" && mode != "term+") return false;
            Mode = mode == "term+" ? 2 : 1;
            it[TI.I_Mode] = 0;   // 秘宝は持たない (秘宝と一緒に回すのは --items <組> --deck term / term+)
            return true;
        }

        /// <summary>端子の表 (T[TI.TermBase] から)。 見張り: 効果の番号の表と TerminalCards の札が 1 対 1・測定の口が既定・手札の規則が Pick。</summary>
        public static int[] Table()
        {
            var all = TerminalCards.All;
            if (all.Count > 256) throw new Exception("札が 256 種を超えた");
            if (EffIds.Length != E_Count) throw new Exception("効果の番号の表の長さが違う");
            if (TerminalCards.CarryMode != HandCarryMode.Pick) throw new Exception("手札の規則が Pick でない (SplitHand の他の規則は移していない)");
            if (TerminalCards.ArresterNeedNow != TerminalCards.ArresterNeed || TerminalCards.HealMulNow != TerminalCards.HealMul) throw new Exception("端子の測定の口が既定でない");
            if (GameHooks.TerminalKillBonusNeedsAttack || GameHooks.TerminalFirstAidLeavesRunDeck) throw new Exception("撃破のボーナス・ランの山札から抜ける測定の口が立っている");
            // [rest-c] 連なりの賽 (Resolve の倍化・TerminalCards.cs:999) と賽のパッシブ (6b) は AxTerm.Resolve → AxDie.Term6b
            // 見張り: 端子の出来事 (RaiseTerminalEvents・Terminals.cs:286-310) を聞く品は移していない (GPU は配らない)。 移した品の本物の Triggers に無いこと
            {
                var unsent = new[] { ItemSystem.PassiveSkills.PassiveSkillTrigger.OnTerminalDispose, ItemSystem.PassiveSkills.PassiveSkillTrigger.OnSupportTerminalUse,
                                     ItemSystem.PassiveSkills.PassiveSkillTrigger.OnKeptTerminalUse, ItemSystem.PassiveSkills.PassiveSkillTrigger.OnDeckShuffle };
                var db = ItemSystem.ItemDatabase.Instance;
                for (int c = 1; c < Band.End; c++)
                {
                    string iid = ItemReg.Id[c]; if (iid == null) continue;
                    var data = db.GetItem(iid); if (data?.passiveSkills == null) continue;
                    foreach (var ps in data.passiveSkills)
                    {
                        var fx = ItemSystem.PassiveSkills.PassiveSkillRegistry.Get(ps.internalName);
                        if (fx == null) continue;
                        foreach (var tr in fx.Triggers) if (Array.IndexOf(unsent, tr) >= 0 && !(tr == ItemSystem.PassiveSkills.PassiveSkillTrigger.OnTerminalDispose && c == AxDeck.Tongs)) throw new Exception("端子の出来事を聞く品 (GPU は配っていない): " + iid + " " + tr);
                    }
                }
            }
            for (int i = 0; i < 4; i++) if (all[i].id != EffIds[i]) throw new Exception("TerminalCards.All の 0..3 が基本の札と時計でない");
            var t = new int[TM_Card + CS * all.Count + Band.End];   // 札の表の後ろに 品の番号 → 軸 (AfterLoadout が数える・TargetWorth の軸の札)
            var rbs = typeof(AutoTest.AutoRunner).GetMethod("RewardBaseScore", BindingFlags.Static | BindingFlags.NonPublic);
            var run = GameManager.Instance.Run;
            for (int g = 0; g < all.Count; g++)
            {
                var d = all[g];
                int eff = Array.IndexOf(EffIds, d.baseId);
                if (eff < 0) throw new Exception("効果を移していない札: " + d.id);
                int b = TM_Card + g * CS;
                t[b + CF_Kind] = (int)d.kind; t[b + CF_Cap] = d.capacity; t[b + CF_Cond] = (int)d.cond; t[b + CF_Cost] = d.chargeCost; t[b + CF_Eff] = eff;
                if (d.capacity > 3) throw new Exception("挿せる数が 3 を超える札: " + d.id);
                t[b + CF_Flags] = (d.basic ? FL_Basic : 0) | (d.disposable ? FL_Disp : 0) | (d.permanent ? FL_Perm : 0) | (d.upgraded ? FL_Up : 0) | (d.rare ? FL_Rare : 0);
                int gk = Array.IndexOf(GaugeNames, d.id);
                t[b + CF_Gauge] = gk; t[b + CF_Need] = TerminalCards.GaugeNeed(d.id);
                if ((gk >= 0) != (TerminalCards.GaugeNeed(d.id) > 0)) throw new Exception("溜まりの欄と GaugeNeed が合わない: " + d.id);
                if (gk >= 0) { t[TM_GaugeEff + gk] = eff; t[TM_GaugeNeed + gk] = TerminalCards.GaugeNeed(d.id); }
                float w = d.basic ? 1f : (float)rbs.Invoke(null, new object[] { d, run });   // TargetWorth (軸の品の数 0)
                t[b + CF_Worth] = BitConverter.SingleToInt32Bits(w);
                if (d.axis != null)
                {
                    int ax = Array.IndexOf(Axes, d.axis);
                    if (ax < 0) throw new Exception("知らない軸の札: " + d.id + " " + d.axis);
                    t[b + CF_Axis] = ax + 1;
                    // 見張り: TargetWorth の軸の札の式 (AfterLoadout・Worth と同じ) を 0〜30 品で確かめる
                    for (int dep = 0; dep <= 30; dep++)
                    {
                        float want = dep <= 0 ? 0.3f : Math.Min(5f, 1.5f + 0.75f * dep);
                        var r0 = new RunState(); for (int q = 0; q < dep; q++) r0.ownedPassiveItems.Add(AxisItem(d.axis));
                        if (AxisItem(d.axis) != null && BitConverter.SingleToInt32Bits((float)rbs.Invoke(null, new object[] { d, r0 })) != BitConverter.SingleToInt32Bits(want)) throw new Exception("TargetWorth の軸の札の式が違う: " + d.id);
                    }
                }
                if (d.chargeCost != ChargeCore.CostNow(d.chargeCost, 0)) throw new Exception("CostNow が素通しでない");
                if (!Excluded(d) && d.id != TerminalIds.Clock && (PoolBias == 0 || (PoolBias == 2 ? d.chargeCost > 0 || d.kind == TerminalKind.Attack : d.disposable || d.permanent || d.kind == TerminalKind.Support || d.cond != TerminalCond.None))) PoolCodes.Add(g);   // [rest-d] 2 = 充電を払う札と攻撃の札 (--items hit5・撃 5 つ)

            }
            t[TM_Mode] = Mode; t[TM_PoolN] = PoolCodes.Count; t[TM_NCard] = all.Count;
            {
                var db = ItemSystem.ItemDatabase.Instance; int ab = TM_Card + CS * all.Count;
                for (int c = 1; c < Band.End; c++)
                {
                    string iid = ItemReg.Id[c]; if (iid == null) continue;
                    string ax = db.GetItem(iid)?.axis;
                    if (string.IsNullOrEmpty(ax)) continue;
                    int a = Array.IndexOf(Axes, ax);
                    if (a < 0) throw new Exception("知らない軸の品: " + iid + " " + ax);
                    t[ab + c] = a + 1;
                }
            }
            if (PoolCodes.Count > 256) throw new Exception("候補が 256 を超えた");
            for (int i = 0; i < PoolCodes.Count; i++) t[TM_Pool + i] = PoolCodes[i];
            float baseMul = MetaProgression.MetaBuffApplicator.GetCriticalMultiplier() + MetaProgression.MetaBuffApplicator.GetCritDamageBonus();
            t[TM_CritBase] = BitConverter.SingleToInt32Bits(baseMul);
            t[TM_Excess] = BitConverter.SingleToInt32Bits(CritCore.EffectiveMul(0f, 0f, SimTables.CritRate, false, false));
            if (BitConverter.SingleToInt32Bits(baseMul + BitConverter.Int32BitsToSingle(t[TM_Excess])) != BitConverter.SingleToInt32Bits(CritCore.EffectiveMul(baseMul, 0f, SimTables.CritRate, false, false)))
                throw new Exception("会心倍率の式 (基 + 上乗せ + 超過) が EffectiveMul と違う");
            var y = typeof(YachtRoleEffects);
            int K(string n) => (int)y.GetField(n, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).GetRawConstantValue();
            t[TM_DelayPair] = K("EscalationDelayPair"); t[TM_ChargePair] = K("ChargePair"); t[TM_HealPair] = K("HealPair");
            return t;
        }

        // ── CPU の写し (GPU の ExtraCount / Extra と同じ式) ──
        static int ExtraCountC(int c)
        {
            if (Mode == 0 || PoolCodes.Count == 0) return 0;
            ulong h = SimKernel.Mix(0x5445524D4445434BUL, (ulong)(long)c);
            return Mode == 4 ? 12 + (int)(h % 9UL) : Mode == 3 ? 0 : Mode == 2 ? 3 + (int)(h % 4UL) : 1 + (int)(h % 3UL);   // [rest-c] 3 = 基本の札だけ (時計の賽) [rest-d] 4 = term++ (追加 12〜20 枚)
        }

        /// <summary>戦闘 c のランの山札 (初めの山札 + 追加の札・GPU と同じ式)。 局所の番号の表も作る (Snap の束の記録)。</summary>
        public static List<string> DeckIds(int c, out Dictionary<string, int> local)
        {
            var deck = TerminalCards.StartingDeck();
            local = new Dictionary<string, int>();
            for (int i = 0; i < 4; i++) local[TerminalCards.All[i].id] = i;
            ulong h = SimKernel.Mix(0x5445524D4445434BUL, (ulong)(long)c);
            int n = ExtraCountC(c), next = 4;
            for (int j = 0; j < n; j++)
            {
                string id = TerminalCards.All[PoolCodes[(int)(SimKernel.Mix(h, (ulong)(long)j + 7UL) % (ulong)PoolCodes.Count)]].id;
                if (!local.ContainsKey(id)) local[id] = next++;
                deck.Add(id);
            }
            if (next > Pk.Kinds) throw new Exception("戦闘の札の表が " + Pk.Kinds + " 種を超えた");   // [rest-d]

            return deck;
        }

        /// <summary>[Snap] 本物の溜まりの辞書 → GaugeHash と同じ式。</summary>
        public static int GaugeHashOf(Dictionary<string, int> gauge)
        {
            int h = 0;
            foreach (var kv in gauge)
            {
                int k = Array.IndexOf(GaugeNames, kv.Key);
                if (k < 0) throw new Exception("知らない溜まり: " + kv.Key);
                h = h * 131 + k + 1; h = h * 131 + kv.Value;
            }
            return h;
        }

        static readonly FieldInfo _termOutcome = typeof(CombatManager).GetField("_termOutcome", BindingFlags.Instance | BindingFlags.NonPublic);
        /// <summary>見張り (本物の側・ターンごと): 移していない道へ入っていないか。</summary>
        public static void CheckTurn(CombatManager cm, ItemSystem.PassiveSkills.CombatContext ctx, TerminalDeckState deck)
        {
            var to = (TerminalOutcome)_termOutcome.GetValue(cm);
            if (to != null && to.attackHits.Count > 6) throw new Exception("端子の撃が 7 つ以上 (GPU の端子の結果は 6 つまで)");   // [rest-d]

            // (段階の遅れの上限の見張りは第 3 波で外した: atkGrowth の表は 起点のターン − 遅れ を詰めて引くので、 遅れに上限が無い・SimTables の TI.AGLo)
            if (deck.board.Count > 15) throw new Exception("場が 15 枚を超えた");
            // (止まった札はヴェスカの〈停滞する時間〉・天与の指輪で第 4 波に移した: AxTerm.Draw / Resolve / Bot.CapOk・山札の品 6c の常設の数えは未)
            if (deck.state.kept != null && AxDieTables.KindOf(AxDieTables.Die) != AxDie.K_Link) throw new Exception("残す印で残った札がある (BOT は残さない前提)");   // [rest-c] 繋ぎの賽 (AxDie.LinkMark・読む品は AxDieTables.RefBegin の見張り)
            // (doubleAll は〈永久機関の主軸〉だけが立てる = AxDeck・消耗品の〈倍化の共鳴玉〉は消耗品の見張りが止める)
        }
    }
}
