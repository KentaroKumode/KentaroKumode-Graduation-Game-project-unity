// [rest-c] 賽のパッシブと振り直しの残りの CPU の側: 賽の種類の表・突き合わせの持たせ方 (--die・--helpless・--hdice・--spark・--sparkdeck)・見張り・本物の側の毎ターンの記録 (Snap 138〜)。
using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSystem;
using GameLoop;

namespace GpuSim
{
    public static partial class AxDieTables
    {
        /// <summary>突き合わせの持たせ方 (Program の引数・本物と GPU の両方に同じ値)。 Die = 起動時の賽 (戦闘ごとに装備し直す = 墓標が砕けた後の賽を次の戦闘へ持ち越さない)。</summary>
        public static string Die;
        public static bool Helpless, SparkSup; public static int HeavyDiceTier, Spark, SparkDeck, SupplyTier, BoonRoleTier = -1;

        /// <summary>DieIds ごとの GPU の種類。 戦闘の中で何もしない賽は K_None (理由を右に)。 DieIds に無い賽 (軽石) は面だけ。</summary>
        static readonly Dictionary<string, int> Kinds = new Dictionary<string, int>
        {
            { DieIds.Starting, AxDie.K_None },     // 効果なし
            { DieIds.Pumice, AxDie.K_None },       // 効果なし (面だけ)
            { DieIds.OldCoin, AxDie.K_OldCoin },   // 〈癒し〉+1 (AxRole)・ターン終了時⑧×+2G (AxDie.TurnEnd)
            { DieIds.Straight, AxDie.K_Straight }, // 役〈連なり〉と倍化 (AxRole / AxReroll / AxTerm.Resolve)
            { DieIds.Scavenger, AxDie.K_Scavenger }, // ターン終了時①があれば +2G (AxDie.TurnEnd)
            { DieIds.Cursed, AxDie.K_None },       // 提示の置き換えと最大 HP は戦闘の外 (MaybeCurse・OnPassiveAcquired)
            { DieIds.RustyNail, AxDie.K_Rusty }, { DieIds.Dull, AxDie.K_Dull }, { DieIds.Reverse, AxDie.K_Reverse }, { DieIds.Scale, AxDie.K_Scale },
            { DieIds.Ferry, AxDie.K_Ferry }, { DieIds.NightWatch, AxDie.K_Night }, { DieIds.HeavyRead, AxDie.K_Heavy }, { DieIds.Ember, AxDie.K_Ember },
            { DieIds.Gamble, AxDie.K_Gamble }, { DieIds.Appraiser, AxDie.K_Appraiser }, { DieIds.Rewind, AxDie.K_Rewind }, { DieIds.Gravestone, AxDie.K_Grave },
            { DieIds.Clock, AxDie.K_Clock }, { DieIds.Link, AxDie.K_Link },
        };

        public static int KindOf(string die) => die != null && Kinds.TryGetValue(die, out int k) ? k : AxDie.K_None;

        /// <summary>Program の引数 (SimTables.Build の前)。 賽を装備し、 上乗せと種火を本物の側に持たせる。</summary>
        public static void Args(string[] args, RunState run)
        {
            int die = Array.IndexOf(args, "--die");
            if (die >= 0)
            {
                var f = typeof(DieIds).GetField(args[die + 1]);
                string id = f != null ? (string)f.GetRawConstantValue() : args[die + 1];
                if (!EquippedDie.IsDie(id)) throw new Exception("賽でない: " + id);
                EquippedDie.Equip(run, id);
            }
            Die = EquippedDie.IdOf(run);
            if (KindOf(Die) == AxDie.K_Clock && AxTerm.Mode == 0) AxTerm.Mode = 3;   // 時計の賽は常設の〈時計〉が場に載る = 端子の流れのカーネル (基本の札だけの山札・AxTerm.ExtraCount 0)
            Helpless = Array.IndexOf(args, "--helpless") >= 0;
            if (Helpless) run.timedDebuffs[EventSystem.TimedEffects.TimedDebuffRule.HelplessName] = 99;   // 時限デバフ〈無力感〉(戦闘の中では減らない)
            int hd = Array.IndexOf(args, "--hdice");
            if (hd >= 0) { HeavyDiceTier = int.Parse(args[hd + 1]); run.challengePicks.Add("D:" + MetaProgression.ChallengeCards.HeavyDice + ":" + HeavyDiceTier); run.InvalidateCardChallenge(); }   // 挑戦カード〈重い賽〉
            int sp = Array.IndexOf(args, "--spark"); if (sp >= 0) Spark = int.Parse(args[sp + 1]);
            int sd = Array.IndexOf(args, "--sparkdeck"); if (sd >= 0) SparkDeck = int.Parse(args[sd + 1]);
            if (Spark > 0 || SparkDeck > 0)
            {
                // 整備盤のパネルの数値 (BoardStats)。 突き合わせのランは整備盤なし (RunSpec.noMetaBuffs) なので、 getter が読む空の BoardStats (MetaBuffApplicator.Empty) に持たせる
                var empty = (MetaProgression.BoardStats)typeof(MetaProgression.MetaBuffApplicator).GetField("Empty", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                empty.freeRerolls += Spark; empty.handTurn1 += SparkDeck;
                if (MetaProgression.MetaBuffApplicator.GetSparkRoleFreeRerolls() != Spark || MetaProgression.MetaBuffApplicator.GetSparkDeckOpeningDraw() != SparkDeck)
                    throw new Exception("種火の値が持たせた値と違う");
            }
            SparkSup = Array.IndexOf(args, "--sparksup") >= 0;
            if (SparkSup)
            {
                GameHooks.MetaPersistenceDisabled = true;
                var mgr = MetaProgression.MetaProgressManager.Instance;
                mgr.ResetAll();
                string spId = AutoTest.MetaLoadout.PanelOf(MetaProgression.MetaModule.SparkRole, null);
                mgr.State.ForceBoard(AutoTest.MetaLoadout.AllOpen, new List<MetaProgression.BoardPlacement> { new MetaProgression.BoardPlacement(spId, 0, 0, 0) });
                RunSpec.Current.noMetaBuffs = false;
                run.metaBoardSnapshot = null;
                if (MetaProgression.MetaBuffApplicator.GetSparkSupportOpeningAmmo() <= 0 || MetaProgression.MetaBuffApplicator.GetSparkSupportFlatBonus() <= 0)
                    throw new Exception("種火・援護 (SparkRole) が有効になっていない");
            }
            int supC = Array.IndexOf(args, "--supply");
            if (supC >= 0) { SupplyTier = int.Parse(args[supC + 1]); run.challengePicks.Add("B:" + MetaProgression.ChallengeCards.Role + ":" + SupplyTier); run.InvalidateCardChallenge(); CardRules.Load(); if (CardRules.SupportStartAmmo <= 0) throw new Exception("補給線が有効になっていない"); }
            int br = Array.IndexOf(args, "--boonrole");
            if (br >= 0) { BoonRoleTier = int.Parse(args[br + 1]); run.gateBoon = GateBoons.WithRelic(run.gateBoon, GateBoons.KindRole, BoonRoleTier); }
        }

        /// <summary>品の表 (SimTables.BuildItems の [表]) と見張り。</summary>
        public static void Tables(int[] it, RunState run)
        {
            // DieIds の賽が全部、 種類の表にある (新しい賽を足したら止まる)
            foreach (var f in typeof(DieIds).GetFields(BindingFlags.Static | BindingFlags.Public))
                if (!Kinds.ContainsKey((string)f.GetRawConstantValue())) throw new Exception("賽の種類の表に無い賽: " + f.GetRawConstantValue());
            int k = KindOf(Die);
            if (EquippedDie.IdOf(run) != Die) throw new Exception("賽が持たせた物と違う");
            // 逆巻きの賽 (第 2 段): 段階の戻しは AxDie.Rewind・敵の攻撃の段階 (EnemyFx.AttackValue)・atkGrowth の表の組 (AxDie.RwGroups)・〈背水の錨〉
            for (int q = 1; q <= 4; q++) it[TI.I_Die + AxDie.D_RwPct + q - 1] = (int)(float)Math.Round(Escalation.NegativeStageBuff(q) * 100f);   // DiePassives.cs:212 の式のまま ((int)GetAccumulated)
            if (Escalation.MinStage != -4) throw new Exception("Escalation.MinStage が −4 でない");
            var stFaces = EquippedDie.FacesOf(DieIds.Starting);
            if (stFaces == null || stFaces.Length <= 0 || stFaces.Length > 8) throw new Exception("最初の賽の面が想定外");
            ulong stPack = 0; float stSum = 0f; int stMin = 255;
            for (int i = 0; i < stFaces.Length; i++) { int f = stFaces[i]; stPack |= (ulong)(byte)f << (8 * i); stSum += f; if (f < stMin) stMin = f; }
            it[TI.I_Die + AxDie.D_StartN] = stFaces.Length;
            it[TI.I_Die + AxDie.D_StartPackLo] = (int)(uint)stPack;
            it[TI.I_Die + AxDie.D_StartPackHi] = (int)(uint)(stPack >> 32);
            it[TI.I_Die + AxDie.D_StartAvgBits] = BitConverter.SingleToInt32Bits(stSum / stFaces.Length);
            it[TI.I_Die + AxDie.D_StartMin] = stMin;
            if (k == AxDie.K_Clock && TerminalCards.All[AxDie.ClockLocal].id != TerminalIds.Clock) throw new Exception("TerminalCards.All[3] が〈時計〉でない");
            if (AxTerm.Mode == 0 && TerminalCards.HandSize + MetaProgression.MetaBuffApplicator.GetSparkDeckOpeningDraw() > 8)
                throw new Exception("基本の道の場は 8 枚まで (山札の種火)");
            int b = TI.I_Die;
            it[b + AxDie.D_Kind] = k;
            int hdSur = HeavyDiceTier > 0 ? MetaProgression.MetaDebuffApplicator.GetRerollSurcharge() : 0;
            it[b + AxDie.D_Sur] = EventSystem.TimedEffects.TimedDebuffRule.RerollSurcharge(run.timedDebuffs) + hdSur;
            it[b + AxDie.D_Spark] = MetaProgression.MetaBuffApplicator.GetSparkRoleFreeRerolls();
            it[b + AxDie.D_SparkDeck] = MetaProgression.MetaBuffApplicator.GetSparkDeckOpeningDraw();
            it[b + AxDie.D_SparkSupAmmo] = MetaProgression.MetaBuffApplicator.GetSparkSupportOpeningAmmo();
            it[b + AxDie.D_SparkSupFlat] = MetaProgression.MetaBuffApplicator.GetSparkSupportFlatBonus();
            it[b + AxDie.D_CardSupAmmo] = CardRules.SupportStartAmmo;
            it[b + AxDie.D_CardSupBlk] = CardRules.SupportFireBlock;
            it[b + AxDie.D_GateBoon] = run.gateBoon;
            if (it[b + AxDie.D_Sur] != (Helpless ? EventSystem.TimedEffects.TimedDebuffRule.HelplessRerollSurcharge : 0) + hdSur)
                throw new Exception("〈無力感〉の上乗せが想定と違う");
        }

        /// <summary>戦闘の始め (RefHarness.RunCombat・StartCombat の前): 賽を装備し直す (墓標が砕けると run の賽が最初の賽になるので、 1 戦闘 = 1 ランの決まりで戻す)。</summary>
        public static void RefBegin(RunState run, List<string> owned)
        {
            if (Helpless) run.timedDebuffs[EventSystem.TimedEffects.TimedDebuffRule.HelplessName] = 99;   // 時限デバフは戦闘の終わりに減る (1 戦闘 = 1 ランの決まりで戻す)
            if (EquippedDie.IdOf(run) != Die) EquippedDie.Equip(run, Die);

        }

        /// <summary>本物の側の毎ターンの記録 (AxDie.SnapField と同じ並び)。</summary>
        public static int[] Capture(ItemSystem.PassiveSkills.CombatContext ctx, TerminalDeckState deck, RunState run)
            => new[] { KindOf(EquippedDie.IdOf(run)), deck != null ? deck.state.emberCarry : 0, deck != null ? deck.state.emberNext : 0,
                       ctx.accumulatedValues.TryGetValue(CombatManager.SparkRoleFreeUsedKey, out float u) ? (int)u : 0,
                       Escalation.StageOffset, (int)ctx.GetAccumulated(DiePassives.RewindFinalPctKey) };

        public static readonly string[] Names = { "賽の種類 (AxDie.K_*)", "残り火の持ち越し (emberCarry)", "残り火の次 (emberNext)", "種火・役の無料の振り直しを使った回数", "逆巻きの賽の段階の戻し (StageOffset)", "逆巻きの賽のこのターンの最終与ダメ %" };

        // [診断] 起きた回数 (GPU の書き出し OutDie・Verify が足す)
        static long _dieTurns, _dieFights, _surN, _sparkN, _rwN;
        public static void Count(int[] go, int i)
        {
            int o = i * SimKernel.OutStride + SimKernel.OutDie;
            _dieTurns += go[o]; if (go[o] > 0) _dieFights++; _surN += go[o + 1]; _sparkN += go[o + 2]; _rwN += go[o + 3];
        }
        public static void Report()
        {
            Console.WriteLine($"[rest-c] 賽 {Die}: 賽のパッシブが効いたターン {_dieTurns}・効いた戦闘 {_dieFights}・上乗せを払った振り直し {_surN}・種火で無料にした振り直し {_sparkN}・逆巻きで段階を戻したターン {_rwN}"
                              + $" (上乗せ {SimTables.T[SimTables.T[TI.ItemBase] + TI.I_Die + AxDie.D_Sur]}・種火 {Spark}・山札の種火 {SparkDeck})");
        }
    }
}
