// 第 3 波: 汎用の 33 品 (items.json の Passive で axis の無い品)。 効果クラスを持つのは 13 品 (ref_root の GeneralEffects.cs)・残り 20 品は戦闘の外だけで効く (番号だけ登録・Exec なし)。
// 行の対応 (ref_root/Assets/Scripts):
//   効果 = ItemSystem/PassiveSkills/Effects/GeneralEffects.cs:98-422 / [剣の舞] の倍率 = GameLoop/SwordDanceSet.cs:46 (SoloScale・OwnedCount) /
//   〈無銘の剣舞譜〉の撃の輪 = CombatSystem/CombatManager.Turn.cs:998-1037 (全部の撃が会心確定・防御無視・同じ撃をもう 1 回) /
//   〈無銘の剣舞譜〉の反撃 = Turn.cs:1432 (敵の攻撃の ProcessDamage が返す fixedDamageToEnemy)・:1555 (反撃固定・致死パリィでない時だけ・HpLossDiag.Lose) /
//   段階 = CombatManager.Mechanics.cs:691 (EscalationStageNow = Escalation.EffectiveStage(ターン − 遅れ)) /
//   BOT = AutoTest/AutoRunner.Combat.cs:667 (guardEcho の ×2)・:691 (〈加重の拳套〉)・:762-770 (critOn)・:817-860 (FillReadOut)
// 出来事の並べ替え: 〈気圧計のペンダント〉のシールド (OnShieldGain) だけが Raise を使う (効果の最後の 1 回・後ろの処理は無い)。
// 〈無銘の剣舞譜〉の回復は Rw.Heal → CombatManager.HealPlayer を通る (GeneralEffects.cs:406・回復封じ等も効く)。
// 移していない口 (見張りつき・AxGeneric.Tables.cs): 消耗品 (〈帯革の薬嚢〉〈二度点きの燐寸〉)・嵐の段 (〈気圧計のペンダント〉は段 0 = 突き合わせの戦闘に地図が無い)。
//   どれも突き合わせの戦闘では本物も何もしない。 チャージとダウン (〈隙突きの短槍〉)・ボスのダウン (〈崩しの一手〉)・大技の取り消し (〈構え崩しの鉄杭〉) はまとめ 3 でボスへ移した。
using ILGPU;
using ItemSystem.PassiveSkills.Effects;

namespace GpuSim
{
    public partial struct St
    {
        public int gKen;                     // 〈無銘の剣舞譜〉の剣先 (効果の実体の kensaki・ラン中持続 → 突き合わせは戦闘ごとに Seed から)
        public int gBlade, gDance, gStorm;   // 〈無銘の剣舞譜〉を持つ / [剣の舞] の数 (SwordDanceSet.OwnedCount) / 戦闘開始時の嵐の段 (FreeMap.StormPhase・突き合わせは 0)
        public int gPhase;                   // 〈気圧計のペンダント〉の段 (macro.barometer.phase) [persistent]
        public int gBreakT;                  // 〈崩しの一手〉の tac.break.turn (ダウンさせたターン) [persistent]
        public int gHunterTarget, gVanPreT, gVanPostT;   // 〈狩人の誓約剣〉対象フラグ・〈先陣の軍旗〉の毎ターン初撃記録
    }

    /// <summary>GPU の側 (カーネルが呼ぶ)。 CPU の側 (登録・表・見張り) は AxGeneric.Tables.cs。</summary>
    public static partial class AxGeneric
    {
        // 品の番号 (帯 Band.General = 288..351)。 288〜303 = 効果クラスの品・304〜 = 戦闘の外だけの品 (items.json の順・Register)
        public const int Gauntlet = 288, Pouch = 289, Vial = 290, GapSpear = 291, Break = 292, Wedge = 293, Hourglass = 294, Barometer = 295,
            Saber = 296, Espada = 297, Fleuret = 298, Falcon = 299, Blade = 300, Losing = 301, Hunter = 302, Vanguard = 303, Outside = 304;

        /// <summary>戦闘の始め (持ち物を入れた後・OnBattleStart の前)。 剣先は戦闘 c の Seed (本物の側は RefHarness が同じ値を入れる)。</summary>
        public static void BeginBattle(ref St s, int c, ArrayView<int> T)
        {
            s.gKen = Seed(c);
            s.gBlade = Fx.Owns(ref s, Blade) ? 1 : 0;
            s.gDance = (Fx.Owns(ref s, Saber) ? 1 : 0) + (Fx.Owns(ref s, Falcon) ? 1 : 0) + (Fx.Owns(ref s, Espada) ? 1 : 0) + (Fx.Owns(ref s, Fleuret) ? 1 : 0);
            s.gStorm = 0;   // shortcut: 嵐の段は航行の状態 (突き合わせの戦闘は地図なし = 0)。 段取り 5 で戦闘の入力として渡す
        }

        /// <summary>戦闘 c の剣先の始め (取得時の層 0〜7 × BladeDance.SeedPerFloor)。 CPU と GPU が同じ式。</summary>
        public static int Seed(int c) => (int)(SimKernel.Mix(0x4B454E53414B49UL, (ulong)(long)c) % 8UL) * BladeDance.SeedPerFloor;

        /// <summary>SwordDanceSet.SoloScale (2 枚 1.5 倍・3 枚以上 2 倍)。</summary>
        static float Scale(ref St s) => s.gDance >= 3 ? 2f : s.gDance == 2 ? 1.5f : 1f;
        static void AddOutgoing(ref St s, float pct) { if (pct <= 0f) return; if (s.outPool <= 0f) s.outPool = 1f; s.outPool = FX.Add(s.outPool, pct); }   // ctx.AddOutgoingPct

        /// <summary>効果クラスの Execute (GeneralEffects.cs)。 trig は Fx が本物の Triggers で絞ってから渡す。 [剣の舞] の % は本物の式の中の数 (Tables が本物の Execute と比べる)。</summary>
        public static void Exec(int code, int trig, ref St s, ArrayView<int> T)
        {
            switch (code)
            {
                case Gauntlet:                                                                     // 加重の拳套 (OnPreDealDamage)
                    if (Fx.RealHit(ref s) && s.hitIdx >= 1) s.hitFinal += WeightingGauntlet.Pct;
                    return;
                case Hourglass:                                                                    // 背水の錨 (OnTurnStart / OnWired)
                {
                    int et = s.turn - s.escDelay; if (et < 1) et = 1;                              // EscalationTurn (逆巻きの賽の StageOffset 0 は見張り)
                    if (SimKernel.StageOf(ref s, et, T) - s.rwOff < AdversityHourglass.NeedStage) return;   // [rest-c] EscalationStageNow = EffectiveStage (逆巻きの賽の戻しを引く)
                    if (trig == Fx.TTurnStart) s.itemBlock += AdversityHourglass.Block; else AddOutgoing(ref s, AdversityHourglass.Pct);
                    return;
                }
                case Barometer:                                                                    // 気圧計のペンダント (OnBattleStart / OnPostRoll)
                    if (trig == Fx.TBattleStart)
                    {
                        s.gPhase = s.gStorm;
                        if (s.gStorm > 0) { int g = AxShield.Gain(ref s, MacroBarometer.ShieldPerPhase * s.gStorm); if (g > 0) Fx.Raise(ref s, Fx.TShieldGain, g); }   // Rw.Shield
                        return;
                    }
                    if (s.gPhase > 0) s.atkBonus += MacroBarometer.AttackPerPhase * s.gPhase;      // AddPlayerAttackOrDiceBonus (FlatAttackMul 1 は見張り)
                    return;
                case Saber: if (trig == Fx.TPostRoll) AddOutgoing(ref s, FX.Mul(0.6f, Scale(ref s))); return;   // サーベル・ワルツ (OnBattleStart は何もしない)
                case Espada:                                                                       // エスパーダ・パソドブレ
                    if (trig == Fx.TPostRoll) { AddOutgoing(ref s, FX.Mul(1.0f, Scale(ref s))); return; }
                    if (s.finalDmg > 0) s.finalDmg = FX.Ceil(FX.Mul((float)s.finalDmg, 1.2f));   // OnPreReceiveDamage: Mathf.CeilToInt(finalDamage × 1.2f)
                    return;
                case Fleuret: AddOutgoing(ref s, FX.Mul(0.7f, Scale(ref s))); return;            // フルーレ・バレエ (OnPostRoll)
                case Falcon: AddOutgoing(ref s, FX.Mul(FalconTango.OutgoingPct, Scale(ref s))); return;   // ファコン・タンゴ (OnPostRoll)
                case Blade:                                                                        // 無銘の剣舞譜
                    if (trig == Fx.TBattleStart) { s.gKen++; return; }
                    if (trig == Fx.TPostRoll) { if (s.gKen > 0) s.atkBonus += s.gKen; return; }
                    if (trig == Fx.TPostDeal)
                    {
                        if (s.finalDmg <= 0) return;
                        if (s.gKen > 0) Fx.Heal(ref s, s.gKen);   // Rw.Heal (GeneralEffects.cs:406)
                        if (Fx.RealHit(ref s)) s.gKen++;
                        return;
                    }
                    if (s.gKen > 0 && s.finalDmg > 0) s.pTickFixed += s.gKen;                      // OnPostReceiveDamage: ctx.fixedDamageToEnemy (反撃固定)
                    return;
                case GapSpear:                                                                     // 隙突きの短槍 (OnWired): 敵がチャージ中かダウン中 (EnemyChargingOrDownNow) → 池 +40%
                    if (s.ehp > 0 && (s.bDown != 0 || BossFx.IsCharge(ref s, T, s.bEb, s.turn) || VescaFx.TenyoNoAttack(ref s, T, s.bEb, s.turn))) AddOutgoing(ref s, ItemSystem.PassiveSkills.Effects.GapSpear.Pct);
                    return;
                case Break:                                                                        // 崩しの一手 (OnBossDown → 次のターンの手札 +2 / OnPostRoll: ダウンさせた次のターン 攻撃 +12)
                    if (trig == Fx.TPostRoll) { if (s.gBreakT > 0 && s.gBreakT == s.turn - 1) s.atkBonus += BreakingMove.Atk; return; }   // Shd.LastTurn・AddPlayerAttackOrDiceBonus
                    if (Fx.OncePerTurn(s.turn, ref s.gBreakT)) s.ts.extraNext += BreakingMove.Draw;   // Rw.OncePerTurn・Rw.DrawNext
                    return;
                case Wedge:                                                                        // 構え崩しの鉄杭 (OnHeavyCanceled): 最大 HP の 10% の軽減不可・次のターンのブロック +15
                    Fx.DamageEnemy(ref s, (int)((long)s.emax * HeavyBreakerWedge.MaxHpPct / 100), T);
                    s.nbBlock += HeavyBreakerWedge.Block;                                          // YachtRoleEffects.AddNextTurn(BlockNextKey)
                    return;
                case Pouch: RestB.Pouch(ref s, T); return;   // [F-cmb2] T (端子の流れの切り直しの BeforeShuffle)   // [rest-b] 〈帯革の薬嚢〉(OnConsumableUse・消耗品は RestB)
                case Losing:                                                                       // 負け越しの賽 (OnTurnEnd: 役不成立ターンで次T無料リロール+1・ブロック+6、振り直し済みならドロー+1)
                    if (s.rlFiredN == 0) { if (s.rrTurn > 0) s.ts.extraNext += 1; if (s.rrLosing == 0) { s.rrLosing = 1; s.rrLeft += 1; } s.nbBlock += 6; }
                    return;
                case Hunter:                                                                       // 狩人の誓約剣 (精鋭・ボス・追跡者: 貫通 +15・最終与ダメ +30%)
                    if (s.gHunterTarget == 0) return;
                    if (trig == Fx.TPostRoll) { s.pen += HunterOathBlade.ArmorPen; return; }
                    if (Fx.RealHit(ref s)) s.hitFinal += HunterOathBlade.FinalPct;
                    return;
                case Vanguard:                                                                     // 先陣の軍旗 (1T手札+2・毎T初撃 最終与ダメ+40%・ボス混乱+1)
                    if (trig == Fx.TBattleStart) { s.ts.extraNext += VanguardBanner.StartDraw; Fx.Mark(ref s, Vanguard); return; }
                    if (trig == Fx.TPreDeal) { if (Fx.RealHit(ref s) && Fx.OncePerTurn(s.turn, ref s.gVanPreT)) s.hitFinal += VanguardBanner.FirstHitFinalPct; return; }
                    if (Fx.Hit(ref s) && Fx.OncePerTurn(s.turn, ref s.gVanPostT)) BossFx.AddGaugeIn(ref s, T, VanguardBanner.FirstHitGauge);
                    return;
                // 〈帯革の薬嚢〉(OnConsumableUse)・〈二度点きの燐寸〉(OnBattleEnd・残した消耗品が無ければ何もしない): 突き合わせの戦闘では本物も何もしない (見張り)
                default: return;
            }
        }

        /// <summary>戦闘終了時の強敵撃破回復 (HunterOathBlade.TryWinHeal・CombatManager.FinishCombat の GetLastCombatResult より前)。</summary>
        public static void EndBattle(ref St s)
        {
            if (s.php > 0 && s.ehp <= 0 && Fx.Owns(ref s, Hunter) && s.gHunterTarget != 0 && s.pmax > 0)
            {
                int heal = s.pmax * HunterOathBlade.WinHealPct / 100;
                if (heal < 1) heal = 1;
                Fx.Heal(ref s, heal);
                Fx.Mark(ref s, Hunter);
            }
        }

        /// <summary>[診断] Fx.Sig へ足すこの軸の欄。</summary>
        public static int Sig(ref St s, int h)
        {
            h = h * 31 + s.gKen; h = h * 31 + s.ctxHp + 7 * s.ctxHpOn; h = h * 31 + s.finalDmg; h = h * 31 + s.pTickFixed; h = h * 31 + s.gPhase; h = h * 31 + s.gBreakT;
            h = h * 31 + s.gVanPreT; h = h * 31 + s.gVanPostT;
            return h;
        }

        /// <summary>BOT の見積もり (FillReadOut の critOn・vitalIgnore・guardEcho = 〈無銘の剣舞譜〉・lateHitFinalPct = 〈加重の拳套〉)。 AxCrit.Bot の後に呼ぶ。</summary>
        public static void Bot(ref St s, ref CritBot cb)
        {
            if (s.gBlade != 0) { cb.flags |= AxCrit.BBlade; cb.p = 1f; }   // critP = critOn ? 1 (FillReadOut :842)
            cb.late = Fx.Owns(ref s, Gauntlet) ? WeightingGauntlet.Pct : 0;
        }
    }
}
