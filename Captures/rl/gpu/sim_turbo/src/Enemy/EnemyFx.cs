// 第 2 波・敵のパッシブ: 移していなかった通常の敵・エリート (層 1〜6 と怪しい商人) のパッシブ 28 クラスを、 本物の発火点 (CombatManager.Turn.cs の FireEnemyTrigger) に写す。
// 行の対応 (ref_root/Assets/Scripts):
//   効果 = ItemSystem/PassiveSkills/Effects/EnemyPassiveSkillEffects.cs (クラスごとの行はコメント)
//   OnBattleStart = CombatManager.cs:766 (秘宝の OnBattleStart の後)・〈魔王の威圧〉の最大 HP −3 = :779-786
//   OnTurnStart = Turn.cs:486 (ApplyGuardCycle の前)・extraDice = :524-533 (EnemyData.RollAttack の追加の引き)
//   OnPostRoll = Turn.cs:624・OnPrePursuitDamage = PassiveSkillManager.cs:548 (プレイヤーの撃ごと)・OnPreReceiveDamage = CombatManager.Damage.cs:183 (決死の後・敵の防御の前・〈血の楔〉の戻し :186)
//   OnPreDealDamage = PassiveSkillManager.cs:534 (1 体目の攻撃・ブロックの後に 1 以上)・OnPostDealDamage = Turn.cs:1563 (〈吸血〉)
//   〈多頭攻撃〉の 2 回目 = Turn.cs:1578-1666・〈死の宣告〉の固定ダメ = Turn.cs:1477・1524 と FinishTurnCommon (:68)
//   OnRollWin / OnRollLose = Turn.cs:1759-1765・OnTurnEnd = Turn.cs:89 (秘宝の OnTurnEnd の後)・軽減無視 = CombatContext.EnemyDealUnmitigable (:485)
// 同じ出来事を聞くパッシブどうしは、 足し算 (交換できる) か、 同じ敵が同時に持たない組だけ。 例外は〈虚体〉→〈精鋭レイス〉の順 (EnemyTables が enemies.json の並びを確かめる)。
// 配列を作らない・例外を投げない (ILGPU のカーネルの制約)。
using ILGPU;
using ItemSystem.PassiveSkills.Effects;

namespace GpuSim
{
    public partial struct St
    {
        public int nbCurse, cbCurse, nbRamp, cbRamp, nbCounter, cbCounter;   // nextTurnBuffs / currentBuffs の〈呪縛〉〈暴走〉〈反撃態勢〉の専用キー
        public int eExtra;               // accumulatedValues["extraDice"] (〈夜の王〉〈精鋭レイス〉・読んだら 0)
        public int fixedToPlayer;        // fixedDamageToPlayer [perTurn] (〈死の宣告〉)
        public int golemWill;            // 〈巌の意志〉 egolem_will [persistent]
        public int cDecree, decreeArmed; // GameRng "enemy.decree13" の連番なしのカウンタ / currentBuffs["decree13th_armed"]
        public int eDouble;              // MutualKeys.EnemyDoubleOnBlockHeavy (〈多頭攻撃〉が OnBattleStart で立てる)
        public int lastPD;               // lastPlayerDamage [persistent] (与ダメ + 固定ダメ・〈割れる装甲〉)
        public int eTotal, eDiceSum;     // ctx.enemyDiceTotal (OnPostRoll の後) / 敵の出目の和 (BOT の ExpectedEnemyAttackAt が読む)
        public int pTotal;               // ctx.playerDiceTotal (〈13番目の宣告〉)
        public int eBoss;                // BossIds.IsBoss (E_Flags2 の 1・〈百人切りの鉈〉〈遅効の毒刃〉の線が半分 / 毒の量そのまま)
    }

    public static class EnemyFx
    {
        // E_Flags のビット (EnemyTables.Names と同じ並び・0〜2 は段取り 2 の TI.F_* と同じ)
        public const int Undying = 1 << 0, Sprint = 1 << 1, Trapper = 1 << 2, BruteForce = 1 << 3, Flight = 1 << 4, HardScales = 1 << 5,
            CrackingArmor = 1 << 6, StackingArmor = 1 << 7, TailStrike = 1 << 8, Rampage = 1 << 9, Ethereal = 1 << 10, Curse = 1 << 11,
            Immovable = 1 << 12, CounterStance = 1 << 13, HoningDuel = 1 << 14, EliteVigor = 1 << 15, EliteDecree13 = 1 << 16, EliteLizard = 1 << 17,
            EliteWraith = 1 << 18, EliteGolem = 1 << 19, EliteMinotaur = 1 << 20, EliteDarkKnight = 1 << 21, MultiHead = 1 << 22, Regeneration = 1 << 23,
            DemonAura = 1 << 24, Hellfire = 1 << 25, Lifesteal = 1 << 26, NightLord = 1 << 27, DeathSentence = 1 << 28, IntimidatePlus = 1 << 29,
            Decree13th = 1 << 30, StackFirst = unchecked((int)(1u << 31));

        /// <summary>CombatContext.WedgeEnemyGain (〈血の楔〉: 敵の得る量を 30 ÷ (出血 + 30) 倍・切り捨て)。</summary>
        public static int Wedge(ref St s, int n)
            => s.bWedge != 0 && n > 0 && s.bleed > 0 ? (int)((long)n * ItemSystem.PassiveSkills.CombatContext.BleedWedgeK / (s.bleed + ItemSystem.PassiveSkills.CombatContext.BleedWedgeK)) : n;

        /// <summary>敵の回復 (ReduceEnemyHeal → 最大 HP まで)。 治癒阻害 (enemyHealReductionPct) の書き手は本体に無い (常に 0)。</summary>
        public static void HealEnemy(ref St s, int n)
        {
            if (n <= 0) return;
            n = Wedge(ref s, n);
            s.ehp = s.ehp + n < s.emax ? s.ehp + n : s.emax;
        }

        /// <summary>CombatContext.EnemyDealUnmitigable: 致死パリィの無敵なら 0・シールドが肩代わり (吸収と割れの出来事)・残りを HP へ。 戻り値 = HP の減り。</summary>
        public static int Unmitigable(ref St s, int dmg, bool invincible, ArrayView<int> T)
        {
            if (dmg <= 0 || invincible) return 0;
            if (s.shield > 0)
            {
                int before = s.shield, a = before < dmg ? before : dmg;
                s.shield = before - a;
                Fx.Fire(ref s, Fx.TShieldAbsorb, a, true, T);
                if (s.shield <= 0) Fx.Fire(ref s, Fx.TShieldBreak, before, true, T);
                dmg -= a;
                if (dmg <= 0) return 0;
            }
            int minHp = s.cPain != 0 && s.php > 0 ? 1 : 0;
            s.php = s.php - dmg > minHp ? s.php - dmg : minHp;
            return dmg;
        }

        /// <summary>OnBattleStart (秘宝の後・登録順は足し算か別の欄)。 〈魔王の威圧〉の最大 HP −3 は OnBattleStart の後 (CombatManager.cs:779)。</summary>
        public static void BattleStart(ref St s, int f, ArrayView<int> T)
        {
            if ((f & HardScales) != 0) { s.enemyDef += global::ItemSystem.PassiveSkills.Effects.HardScales.Defense; Mark(ref s, HardScales); }
            if ((f & EliteVigor) != 0) { s.enemyDef += 2; Mark(ref s, EliteVigor); }                                                 // EliteVigor: 防御 +2
            if ((f & EliteLizard) != 0) { s.enemyDef += global::ItemSystem.PassiveSkills.Effects.EliteLizard.Defense; Mark(ref s, EliteLizard); }
            if ((f & MultiHead) != 0) s.eDouble = 1;
            if ((f & IntimidatePlus) != 0) { s.eBonus += T[TI.IntimAdd]; Mark(ref s, IntimidatePlus); }                                    // BossParams.ParamInt("", IntimidateThreat)
            if ((f & DemonAura) != 0)                                                                     // enemyMaxHPReduction 3
            {
                s.php = s.php - 3 > 1 ? s.php - 3 : 1;
                s.pmax = s.pmax - 3 > 1 ? s.pmax - 3 : 1;
                RestB.CheckOath(ref s);
                AxShield.CheckBeat(ref s, T);
                Mark(ref s, DemonAura);
            }
        }

        /// <summary>敵の OnTurnStart (〈狂暴化〉を除く・止まっていない時だけ呼ぶ)。 atkPenalty = playerAttackPowerPenalty。</summary>
        public static void TurnStart(ref St s, int f, ref int atkPenalty, ArrayView<int> T, ArrayView<ulong> K)
        {
            if ((f & Undying) != 0) { if (s.ehp < s.emax) Mark(ref s, Undying); HealEnemy(ref s, 1); }
            if ((f & Regeneration) != 0) { if (s.ehp < s.emax) Mark(ref s, Regeneration); HealEnemy(ref s, 1); }
            if ((f & Trapper) != 0 && s.cbTrap > 0) { atkPenalty += s.cbTrap; Mark(ref s, Trapper); }
            if ((f & Curse) != 0 && s.cbCurse > 0) { atkPenalty += s.cbCurse; Mark(ref s, Curse); }
            if ((f & EliteWraith) != 0) { s.eExtra = s.turn > 0 && s.turn % 2 == 0 ? 0 : 1; if (s.eExtra != 0) Mark(ref s, EliteWraith); }               // 霊体でないターンはダイス数 +1
            if ((f & NightLord) != 0 && s.turn >= 5) { s.eExtra = 1; Mark(ref s, NightLord); }
            if ((f & DeathSentence) != 0 && s.turn > 10) { s.fixedToPlayer += 999; Mark(ref s, DeathSentence); }
            if ((f & Decree13th) != 0 && (int)(SimKernel.Draw(s.salt, K[TI.K_Decree], s.cDecree++) >> 40) < T[TI.DecreeThr]) { s.decreeArmed = 1; Mark(ref s, Decree13th); }   // GameRng.Value("enemy.decree13") < 1/13
        }

        /// <summary>敵の OnPreRoll (敵の出目の合計へのこのターンだけの上乗せ enemyDiceTotalTurnBonus・止まっていない時だけ)。</summary>
        public static int PreRoll(ref St s, int f)
        {
            int d = 0;
            if ((f & Sprint) != 0 && s.turn == 1) { d += 2; Mark(ref s, Sprint); }                                           // isFirstRoll
            if ((f & Rampage) != 0 && s.cbRamp > 0) { d += s.cbRamp; Mark(ref s, Rampage); }
            if ((f & EliteVigor) != 0 && s.turn >= 3) d += s.turn / 3;
            if ((f & EliteMinotaur) != 0) { d += 1; Mark(ref s, EliteMinotaur); }
            if ((f & EliteDecree13) != 0 && s.decreeArmed != 0) { d += 13; Mark(ref s, EliteDecree13); }
            return d;
        }

        /// <summary>1 体目の敵の攻撃が通る時 (ブロックの後に 1 以上) の上乗せ: 〈剛力〉〈闇技〉+2・〈研ぎ澄まし〉+ターン÷3・前のターンに積んだ〈反撃態勢〉。</summary>
        public static int HitBonus(ref St s, int f)
        {
            int b = 0;
            if ((f & BruteForce) != 0) b += 2;
            if ((f & CounterStance) != 0 && s.cbCounter > 0) b += s.cbCounter;
            if ((f & HoningDuel) != 0) b += (s.turn > 0 ? s.turn : 0) / 3;
            if ((f & EliteDarkKnight) != 0) b += 2;
            return b;
        }

        /// <summary>敵の OnPreReceiveDamage (プレイヤーの撃ごと・決死の後・敵の防御の前・〈虚体〉→〈精鋭レイス〉の順) と〈血の楔〉の戻し。</summary>
        public static int PreReceive(ref St s, int f, int t)
        {
            if ((f & (Ethereal | EliteWraith)) == 0) return t;
            int before = t, fd = t;
            if ((f & Ethereal) != 0 && fd > 0) { fd /= 2; Mark(ref s, Ethereal); }
            if ((f & EliteWraith) != 0 && s.turn > 0 && s.turn % 2 == 0 && fd > 1) { fd = 1; Mark(ref s, EliteWraith); }
            t = fd > 0 ? fd : 0;
            if (s.bWedge != 0 && before > t) { int cut = before - t; int back = cut - Wedge(ref s, cut); if (back > 0) t += back; }
            return t;
        }

        /// <summary>援護射撃の OnPreReceiveDamage (CombatManager.Turn.cs:339: 〈血の楔〉の戻しを通さない生の FireEnemyTrigger)。</summary>
        public static int PreReceiveRaw(ref St s, int f, int t)
        {
            if ((f & (Ethereal | EliteWraith)) == 0) return t;
            int fd = t;
            if ((f & Ethereal) != 0 && fd > 0) { fd /= 2; Mark(ref s, Ethereal); }
            if ((f & EliteWraith) != 0 && s.turn > 0 && s.turn % 2 == 0 && fd > 1) { fd = 1; Mark(ref s, EliteWraith); }
            return fd > 0 ? fd : 0;
        }

        /// <summary>収支トリガー (OnRollWin = プレイヤーの収支マイナス / OnRollLose = プラス・止まっていない時だけ)。</summary>
        public static void Balance(ref St s, int f, int balance, bool invincible, ArrayView<int> T)
        {
            if (balance < 0)
            {
                if ((f & Trapper) != 0) s.nbTrap += global::ItemSystem.PassiveSkills.Effects.Trapper.AttackDown;
                if ((f & Curse) != 0) s.nbCurse += global::ItemSystem.PassiveSkills.Effects.Curse.AttackDown;
                if ((f & Hellfire) != 0 && 0 < Unmitigable(ref s, global::ItemSystem.PassiveSkills.Effects.Hellfire.Damage, invincible, T)) Mark(ref s, Hellfire);
            }
            else if (balance > 0)
            {
                if ((f & TailStrike) != 0 && 0 < Unmitigable(ref s, global::ItemSystem.PassiveSkills.Effects.TailStrike.Damage, invincible, T)) Mark(ref s, TailStrike);
                if ((f & Rampage) != 0) s.nbRamp += global::ItemSystem.PassiveSkills.Effects.Rampage.Bonus;
                if ((f & CounterStance) != 0) s.nbCounter += global::ItemSystem.PassiveSkills.Effects.CounterStance.Bonus;
                if ((f & EliteLizard) != 0 && 0 < Unmitigable(ref s, global::ItemSystem.PassiveSkills.Effects.EliteLizard.Reflect, invincible, T)) Mark(ref s, EliteLizard);
            }
        }

        /// <summary>敵の OnTurnEnd (秘宝の OnTurnEnd の後・止まっていない時だけ)。</summary>
        public static void TurnEnd(ref St s, int f, bool invincible, ArrayView<int> T)
        {
            if ((f & StackFirst) != 0 && (f & StackingArmor) != 0 && s.enemyDef < global::ItemSystem.PassiveSkills.Effects.StackingArmor.Cap)
            {
                s.enemyDef += global::ItemSystem.PassiveSkills.Effects.StackingArmor.Grow; Mark(ref s, StackingArmor);
                if (s.enemyDef > global::ItemSystem.PassiveSkills.Effects.StackingArmor.Cap) s.enemyDef = global::ItemSystem.PassiveSkills.Effects.StackingArmor.Cap;
            }
            if ((f & CrackingArmor) != 0 && s.lastPD > 0) { if (s.enemyDef > 0) Mark(ref s, CrackingArmor); s.enemyDef -= global::ItemSystem.PassiveSkills.Effects.CrackingArmor.Crack; if (s.enemyDef < 0) s.enemyDef = 0; }
            if ((f & StackFirst) == 0 && (f & StackingArmor) != 0 && s.enemyDef < global::ItemSystem.PassiveSkills.Effects.StackingArmor.Cap)
            {
                s.enemyDef += global::ItemSystem.PassiveSkills.Effects.StackingArmor.Grow; Mark(ref s, StackingArmor);
                if (s.enemyDef > global::ItemSystem.PassiveSkills.Effects.StackingArmor.Cap) s.enemyDef = global::ItemSystem.PassiveSkills.Effects.StackingArmor.Cap;
            }
            if ((f & EliteGolem) != 0) { s.golemWill++; if (s.ehp <= 0 && Unmitigable(ref s, s.golemWill, invincible, T) > 0) Mark(ref s, EliteGolem); }
            if ((f & Decree13th) != 0 && s.decreeArmed != 0)
            {
                if (s.ehp > 0) Unmitigable(ref s, 2 * (s.eTotal + s.pTotal), invincible, T);   // CeilToInt(total × 2.0f)
                s.decreeArmed = 0;
            }
        }

        /// <summary>Escalation.EnemyAttackValue (float の丸め: mode 0 / patches の整数の式: mode 1)。 escTurn = 段階を引くターン・combatTurn = 構え・先手のターン。</summary>
        public static int AttackValue(ref St s, ArrayView<int> T, int eb, int escTurn, int total, int combatTurn, int mode, uint heavyBits, int stageOff)   // [rest-c] stageOff = 逆巻きの賽の Escalation.StageOffset
        {
            int stage = SimKernel.StageOf(ref s, escTurn, T);
            stage = AxDie.CurveStage(stage, stageOff);   // [rest-c] clamp(EffectiveStage, 0, 4) (Escalation.cs:119)
            int prof = T[eb + TI.E_Profile];
            uint curve = (uint)T[TI.Curves + prof * 5 + stage];
            if (prof == 3 && escTurn == CombatSystem.Escalation.SpikeTurn)
            {
                // Mathf.Max(CurveStd[stage], SpikeMultiplier): 正の float のビットの大小 = 値の大小
                uint sp = (uint)T[TI.SpikeBits]; if (sp > curve) curve = sp;
            }
            if (Chal.Active(ref s.chal))
            {
                int ps = s.phaseStart > 0 ? s.phaseStart : 1;
                float cm = Chal.CombatEscMul(ref s.chal, Interop.IntAsFloat(curve), s.eBoss != 0, escTurn - ps + 1, Fx.CtxHp(ref s), s.pmax, s.ehp, s.emax);
                curve = Interop.FloatAsInt(cm);
            }
            int gp = T[eb + TI.E_GuardPeriod], ot = T[eb + TI.E_OpenTurns];
            bool guardT = gp > 0 && combatTurn > 0 && combatTurn % gp == 0, openT = ot > 0 && combatTurn <= ot;
            int raw = T[eb + TI.E_Base] + total;
            int atk;
            if (mode == 0)
            {
                uint rawF = SoftF.MulToBits(heavyBits, raw);   // (float)raw × HeavyFactor (第 3 波: 大技 / チャージ 0 / 小技・大技なしは 1f = BossFx.HeavyBits)
                if (guardT) rawF = SoftF.MulBits(rawF, (uint)T[eb + TI.E_GuardMulBits]);
                if (openT) rawF = SoftF.MulBits(rawF, (uint)T[eb + TI.E_OpenMulBits]);
                atk = SoftF.ToInt(SoftF.MulBits(curve, rawF), 2);
            }
            else atk = heavyBits == (uint)T[TI.OneBits] ? SimKernel.IntAttack(curve, raw, guardT ? T[eb + TI.E_GuardPct] : 100, openT ? T[eb + TI.E_OpenPct] : 100) : -1;   // 整数の式の案は大技を持たない (ボスでは使わない・-1 で目立たせる)
            return atk > 0 ? atk : 0;
        }

        /// <summary>CombatManager.ApplyPlayerDefense (防御 = 土台・削りの打ち消し 0)。</summary>
        public static int PlayerDefense(ArrayView<int> T, int eb, int atk, int defAdd, int negate)
        {
            if (atk <= 0) return atk;
            int pen = T[eb + TI.E_Pen] - negate;   // 〈間合〉の打ち消し (enemyArmorPenNegate・第 3 波)
            int eff = T[TI.PlayerDefBase] + defAdd - (pen > 0 ? pen : 0); if (eff < 0) eff = 0;   // ctx.playerDefense (品の防御 +N 込み・取りまとめ 2)
            return SimKernel.DefApply(atk, eff);
        }

        /// <summary>BOT の ExpectedEnemyAttackAt (AutoRunner.Combat.cs:1515): 敵の出目は面の平均・今ターンの補正 (前のターンの〈暴走〉を除く) を足す。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]   // 第 3 波: BOT が先のターンを何か所も見積もる (インラインにしない・O1)
        public static int ExpectedAttackAt(ref St s, ArrayView<int> T, int eb, int turn, int extraDice)
        {
            int bonus = s.eTotal - s.eDiceSum - s.cbRamp;
            int expTotal = (int)SimKernel.RoundDivEven(1 + T[eb + TI.E_RollHi] + 2L * bonus, 2) + extraDice;   // Math.Round(1 × (1 + max) / 2.0 + bonus) (偶数へ)
            int esc = turn - s.escDelay; if (esc < 1) esc = 1;
            return PlayerDefense(T, eb, AttackValue(ref s, T, eb, esc, expTotal, turn, 0, BossFx.HeavyBits(ref s, T, eb, turn), s.rwOff /* [rest-c] */), s.defW + s.defAdd, s.penNegate - s.sgPen);   /* [rest-b] 一本の貫通 */   // 武器の防御 (playerDefenseBase) 込み・第 3 波
        }

        /// <summary>[診断] 敵のパッシブが状態を動かした (網羅): 帯 Band.General の外 (番号 0) は使わず、 St.eFired のビットに立てる。</summary>
        public static void Mark(ref St s, int bit) { s.eFired |= bit; }
    }

    public partial struct St { public int eFired; }   // [診断] 状態を動かした敵のパッシブ (E_Flags のビット)
}
