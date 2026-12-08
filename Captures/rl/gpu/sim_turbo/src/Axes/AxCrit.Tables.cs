// 会心の軸の CPU の側: 登録 (番号 → 品の id)・GPU の効果が受け持つ出来事・表 (賭け金・基礎の会心) と見張り・突き合わせの持たせ方・本物の側の見張り。
// 品の効き方は本物の関数・定数から読む (集中の品 = CritCore.FocusOf・賭け金 = CritCore の private の表・float の定数は公開の const をカーネルがそのまま使う)。
using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSystem;
using ItemSystem.PassiveSkills;
using ItemSystem.PassiveSkills.Effects;
using PST = ItemSystem.PassiveSkills.PassiveSkillTrigger;

namespace GpuSim
{
    public static partial class AxCrit
    {
        /// <summary>CPU: 番号 → 品の id (ItemIds の定数かクラスの Id / SkillId)。 Tables が items.json の会心の軸と 1 対 1 か確かめる。</summary>
        public static void Register()
        {
            ItemReg.Add(Falconer, FalconerGlove.Id); ItemReg.Add(Aim, GameLoop.ItemIds.CritAim); ItemReg.Add(Parry, ParryFan.Id);
            ItemReg.Add(Surveyor, GameLoop.ItemIds.CritSurveyor); ItemReg.Add(IronClub, GameLoop.ItemIds.CritIronClub); ItemReg.Add(Pulse, GameLoop.ItemIds.CritPulse);
            ItemReg.Add(Lapis, GameLoop.ItemIds.CritLapis); ItemReg.Add(Pinpoint, GameLoop.ItemIds.CritPinpoint); ItemReg.Add(Mask, GameLoop.ItemIds.CritMask);
            ItemReg.Add(Bell, LingeringBell.Id); ItemReg.Add(ReadMark, GameLoop.ItemIds.CritReadMark); ItemReg.Add(Whet, new WhetAppraisal().SkillId);
            ItemReg.Add(Scabbard, LayeredScabbard.Id); ItemReg.Add(LayeredCut, new LayeredCutForm().SkillId); ItemReg.Add(Chained, new ChainedFlash().SkillId);
            ItemReg.Add(WhiteBlade, GameLoop.ItemIds.CritWhiteBlade); ItemReg.Add(Suntetsu, GameLoop.ItemIds.CritSuntetsu); ItemReg.Add(Clairvoyant, GameLoop.ItemIds.CritClairvoyant);
            ItemReg.Add(FirstArrow, GameLoop.ItemIds.CritFirstArrow); ItemReg.Add(FirstStroke, GameLoop.ItemIds.CritFirstStroke); ItemReg.Add(Narrow, GameLoop.ItemIds.CritNarrow);
            ItemReg.Add(Nick, GameLoop.ItemIds.CritNick); ItemReg.Add(Pommel, GameLoop.ItemIds.CritPommel); ItemReg.Add(QuickDraw, GameLoop.ItemIds.CritQuickDraw);
            ItemReg.Add(OneFlash, GameLoop.ItemIds.CritOneFlash); ItemReg.Add(Heaven, GameLoop.ItemIds.CritHeaven); ItemReg.Add(Sniper, GameLoop.ItemIds.CritSniper);
        }

        /// <summary>CPU: GPU の Exec が受け持つ出来事 (本物の Triggers と同じでなければ SimTables が止める)。</summary>
        public static PST[] Triggers(int code)
        {
            const PST BS = PST.OnBattleStart, TS = PST.OnTurnStart, TE = PST.OnTurnEnd, PR = PST.OnPostRoll, W = PST.OnWired, PRE = PST.OnPreDealDamage, POST = PST.OnPostDealDamage,
                CC = PST.OnCriticalCheck, CD = PST.OnCriticalDamage;
            switch (code)
            {
                case Falconer: case Pinpoint: case Bell: return new[] { W };
                case Aim: case ReadMark: return new[] { CC };
                case Parry: return new[] { TE, W, CD };
                case Surveyor: return new[] { BS, CC };
                case IronClub: case Mask: return new[] { BS };
                case Pulse: case LayeredCut: return new[] { CC, POST };
                case Lapis: case OneFlash: return new[] { CC, CD };
                case Whet: case WhiteBlade: case FirstArrow: case Narrow: return new[] { CD };
                case Scabbard: return new[] { TS, PR, TE, CC };
                case Chained: return new[] { PRE, CD };
                case Clairvoyant: return new[] { CD, W };
                case FirstStroke: return new[] { PR, CC, CD, POST };
                case Nick: case Pommel: return new[] { CD, POST };
                case QuickDraw: return new[] { BS, CD };
                case Heaven: return new[] { BS, POST };
                case Suntetsu: return new[] { BS };
                default: return new PST[0];   // 〈必殺の照準器〉(撃の輪の旗)
            }
        }

        /// <summary>表 (T の品の欄 I_Crit) と見張り。 SimTables.BuildItems が呼ぶ。</summary>
        public static void Tables(int[] it, GameLoop.RunState run, System.Text.Json.JsonDocument json)
        {
            // items.json の軸と登録が 1 対 1 か・会心の品に stats が無いこと
            var axisIds = new HashSet<string>();
            foreach (var e in json.RootElement.GetProperty("items").EnumerateArray())
                if (e.TryGetProperty("axis", out var ax) && ax.GetString() == AxisRules.Crit)
                {
                    axisIds.Add(e.GetProperty("id").GetString());
                    if (e.TryGetProperty("stats", out _)) throw new Exception("会心の品の stats は移していない: " + e.GetProperty("id").GetString());
                }
            for (int c = Band.Crit; c < Band.Poison; c++)
                if (ItemReg.Id[c] != null && !axisIds.Remove(ItemReg.Id[c])) throw new Exception("会心の軸に無い品を登録した: " + ItemReg.Id[c]);
            if (axisIds.Count > 0) throw new Exception("会心の軸の品で移していない物: " + string.Join(",", axisIds));
            // 集中の品のビット (CritCore.FocusOf をその品だけ持たせて呼ぶ = 番号 − FirstArrow)・会心の秘宝の数 (AxisRules.Count) が 1
            var saved = new List<string>(run.ownedPassiveItems);
            for (int c = Band.Crit; c < Band.Poison; c++)
            {
                if (ItemReg.Id[c] == null) continue;
                run.ownedPassiveItems.Clear(); run.ownedPassiveItems.Add(ItemReg.Id[c]);
                int f = (int)CritCore.FocusOf(run), want = c >= FirstArrow && c <= Sniper ? 1 << (c - FirstArrow) : 0;
                if (f != want) throw new Exception($"集中の品のビットが想定と違う: {ItemReg.Id[c]} {f} / {want}");
                if (CritCore.CritRelicCount(run) != 1) throw new Exception("CritCore.CritRelicCount が会心の品を数えない: " + ItemReg.Id[c]);
            }
            run.ownedPassiveItems.Clear(); run.ownedPassiveItems.AddRange(saved);
            // 定数 (賭け金と相殺は CritCore の private の表・会心の基礎は本物の戦闘の頭と同じ値)
            int b = TI.I_Crit;
            var cost = (float[])typeof(CritCore).GetField("FocusIdCost", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            var off = (float[])typeof(CritCore).GetField("FocusIdOffset", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            if (cost.Length != 9 || off.Length != 9 || CritCore.FocusIds.Length != 9) throw new Exception("集中の品が 9 品でない");
            for (int i = 0; i < 9; i++) { it[b + C_Cost + i] = Bits(cost[i]); it[b + C_Off + i] = Bits(off[i]); }
            var gather = typeof(GameLoop.GameManager).GetMethod("GatherPlayerCombatStats", BindingFlags.Instance | BindingFlags.NonPublic);
            var (_, _, cr, _, _, _) = ((int, int, float, int[], GameLoop.DiceFaceParts.Tier[], bool))gather.Invoke(GameLoop.GameManager.Instance, null);
            it[b + C_Base] = Bits(cr);
            float metaCrit = MetaProgression.MetaBuffApplicator.GetCritRatePctBonus();
            float chalCrit = MetaProgression.ChallengeCards.Value(MetaProgression.ChallengeCards.Crit);
            float boardCritPct = (float)Math.Round(metaCrit * 100f - chalCrit);
            it[b + C_Meta] = Bits(boardCritPct / 100f);
            it[b + C_MetaPct] = Bits(boardCritPct);
            it[b + C_Mul] = Bits(MetaProgression.MetaBuffApplicator.GetCriticalMultiplier() + MetaProgression.MetaBuffApplicator.GetCritDamageBonus());
            it[b + C_Future] = Bits((float)typeof(AutoTest.AutoRunner).GetField("RenkiFutureDmg", BindingFlags.Static | BindingFlags.NonPublic).GetRawConstantValue());
            // 移していない本体の分岐が素通しであること (挑戦カード〈急所読み〉は GPU 側 s.chal で動的反映)
            if (CritCore.FocusMissTakenBonus != 0f) throw new Exception("集中が外れた時の被ダメの上乗せは移していない");
            if (CritCore.SuntetsuExcessMul != 1f) throw new Exception("〈寸鉄〉の超過会心率の倍は移していない (本体は critExcessDouble を立てない・BOT は立てる)");
            if (CritCore.ExcessMul(2f, false) != CritCore.ExcessMul(2f, true)) throw new Exception("〈寸鉄〉で超過会心率の変換が変わる");
        }

        /// <summary>本物の側の見張り (戦闘の頭・RefHarness が呼ぶ): 移した会心の式の前提 (敵の会心耐性 0・混乱のゲージなし・会心の旗なし・基礎の会心率が表と同じ)。</summary>
        public static void RefCheck(CombatManager cm, CombatContext ctx)
        {
            if ((ctx.enemyCritMultReduction != 0f && !(ctx.enemyRecurrentTruth && ctx.enemyCritMultReduction == ItemSystem.PassiveSkills.Effects.RecurrentTruth.CritMultReduction)) || ctx.critArmorPen != 0 || ctx.forceCritical || ctx.critSuppressed || ctx.nonCritOutgoingMultiplier != 0f)   // 第 4 波: 〈回帰性真理〉の会心耐性は VescaFx.CritRed・P1-12: critExcessDouble は GPU 側へ移設済み
                throw new Exception("移していない会心の旗が立っている (敵の会心耐性・critArmorPen・確定会心・会心封印・鈍器)");
            // 第 3 波: 混乱ゲージのある敵は BossFx が受け持つ (層 2〜6 のボス)。 それ以外でゲージがあれば止める
            if (cm.Down.gaugeMax != 0 && !BossTables.IsPorted(cm.CurrentEnemy?.id)) throw new Exception("移していないボスの混乱ゲージ: " + cm.CurrentEnemy?.id);
            if (Bits(cm.PlayerCritBaseRate) != AxWeapon.CritBits(AxWeapon.Cur)) throw new Exception("基礎の会心率が表と違う: " + cm.PlayerCritBaseRate);   // 第 3 波: 武器の会心率
        }

        /// <summary>突き合わせの持たせ方。 "crit" = 27 品から 1〜3 個・"crit+" = 【集中】が入る組 (〈一点読みの片眼〉+22%・〈鷹匠の革手袋〉+12% と賭け金 0 の集中の品 3 つ) を先に持たせて、
        /// 集中会心で働く品 (照準器・義眼・極意・作法・鉄兜・見立て) を通す。 この軸の名前でなければ false。</summary>
        public static bool Pool(string mode, int[] it)
        {
            if (mode != "crit" && mode != "crit+") return false;
            it[TI.I_Mode] = 1;
            if (mode == "crit+") foreach (int kc in new[] { Pinpoint, Falconer, FirstArrow, Narrow, FirstStroke }) it[TI.I_Kit + it[TI.I_KitCount]++] = kc;
            for (int c = Band.Crit; c < Band.Poison; c++) if (ItemReg.Id[c] != null) ItemReg.AddPool(it, c);
            return true;
        }

        static int Bits(float f) => BitConverter.SingleToInt32Bits(f);
    }
}
