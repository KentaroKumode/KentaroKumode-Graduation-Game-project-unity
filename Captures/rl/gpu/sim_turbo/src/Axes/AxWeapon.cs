// 第 3 波: 武器 13 品 (能力値・家系の段の技 30 = 効果クラス 18)。 行の対応 (ref_root/Assets/Scripts):
//   能力値 = CombatManager.cs:562-577 (攻撃力・防御・貫通)・GameManager.Combat.cs:403-452 (出目の数・会心率) /
//   技の並び = RunPassiveSync.RefreshFromRun (家系の武器 = WeaponProgression.Compute の技を持ち物の後ろへ・〈竜閃〉= 品の技を持ち物の前へ) /
//   技の効果 = ItemSystem/PassiveSkills/Effects/WeaponFamilyEffects.cs / 式 = CombatSystem/CombatRules.cs /
//   本体の口 = CombatManager.Turn.cs:897-920 (出目 +%・〈連刃〉の追撃)・:1003 (追撃は防御を無視)・:1029 (〈鎧砕き〉)・:1190 (〈処刑〉)・
//             CombatManager.Damage.cs:199 (〈急所〉の会心)・CombatManager.Mechanics.cs:122 (〈間合〉の打ち消し) /
//   BOT = AutoTest/WeaponRungModel.cs・AutoRunner.Combat.cs:653-774 (ReadOutMainDamage)・:1046-1267 (OptimalUtilityCore)・:1822-1860・
//         AutoRunner.Terminals.cs:121-135 (DeckSums の〈無我無心〉〈連刃〉のブロック)。
// 出来事の並べ替え (Items.cs の決まり): 〈城壁〉〈堅守の構え〉の Rw.Shield (OnShieldGain) と〈シールドバッシュ〉の Kw.SpendShield (OnShieldSpend) は
//   効果の最後へ。 後ろの処理 (攻撃 +N・次に使えるターン・バッシュのターン) は、 入れ子で働く品 (OnShieldGain =〈力みの小手〉・OnShieldSpend =〈敗残兵の部隊章〉) が
//   読み書きしない欄なので、 先に書いても結果は同じ。
// 混乱 (AddBossGauge: 〈猛り〉〈シールドバッシュ〉〈画竜点睛〉〈黎明〉) とボスのダウン (〈血令〉の OnBossDown) はまとめ 3 でボス (BossFx) へ移した
//   (効果の中の AddBossGauge = BossFx.AddGaugeIn・ゲージの無い敵では何もしない)。 手札 +N (〈疾手〉〈間合III〉) は初めの山札 = 手札で引く物が無い (SimTables の見張り)。
using ILGPU;
using CombatSystem;
using ItemSystem.PassiveSkills.Effects;

namespace GpuSim
{
    public partial struct St
    {
        public int wpn;                                     // 武器の番号 (0 = なし・AxWeapon の表)
        public int wMaxFace, wRolled, wOther;               // 装備ダイスの最大の目 / このターン振った目の最大 / 攻撃以外の端子に挿した目の和 (〈画竜点睛〉〈無我無心〉)
        public int wFlags, wBash, wBashAll, wBul, wBulJust, wDuel, wShat, wChainR;   // BOT の段 (WeaponRungModel・戦闘の始めに表から)
        public int wBrkAmt, wBrkT, wBrkN;                   // 〈鎧砕き〉AmountKey [persistent] / TurnKey・CountKey
        public int wBlood, wBloodPost, wSpent, wPerm, wHealT;           // 〈血令〉BloodKey・PostRollBloodKey・SpentKey・PermAtkKey・HealTurnKey
        public int wGaryoG, wGaryoB;                        // 〈画竜点睛〉GaugeKey (このターンの混乱 +N)・BrokeKey (1 ターン 1 回) [まとめ 3]
        public int wStreak, wChain, wVital, wExec, wBashT, wReady, wGaryoT;   // 〈不滅の刃〉・〈連刃〉RateKey・〈急所〉・〈処刑〉・〈シールドバッシュ〉TurnKey・〈堅守の構え〉ReadyKey・〈画竜点睛〉TurnKey
    }

    public static partial class AxWeapon
    {
        // 技の番号 (帯 Band.Weapon = 352..511)。 I〜III の段は続き番号 (番号 − 先頭 = 段)
        public const int Fervor = 352, Break = 355, Reckless = 357, Blood = 358, Reach = 359, Duel = 362, GuardCut = 364, Undying = 365,
            Swift = 366, Chain = 369, Vital = 371, Execute = 372, Bulwark = 373, Bash = 376, Steadfast = 378, Daybreak = 379, Garyo = 380, Muga = 381, Last = 381;
        /// <summary>品の表の I_Wpn の中: [0] 回す武器の数・[1..14) 武器の番号・[15] BOT の wDef (float)・[16..) 武器ごと (WS 欄)・[WP..) 技ごとの定数 2 欄。</summary>
        public const int WMax = 13, WList = 1, WDefBits = 15, WDefOmenBits = 16, WBase = 17, WS = 20, WPlus = 2 /* [F-cmb] 段 0〜1 (段 p の武器 w = w + p × (WMax + 1)) */, WP = WBase + (WMax + 1) * WS * WPlus, Size = WP + (Last - Band.Weapon + 1) * 2;
        public const int W_Atk = 0, W_Def = 1, W_Pen = 2, W_Crit = 3, W_Dice = 4, W_First = 5, W_NSk = 6, W_Sk = 7 /* 4 */, W_Flags = 11,
            W_Bash = 12, W_BashAll = 13, W_Bul = 14, W_BulJust = 15, W_Duel = 16, W_Shat = 17, W_Chain = 18;
        /// <summary>BOT の段の旗 (WeaponRungModel の bool)。</summary>
        public const int RGuardCut = 1, RUndying = 2, RSteadfast = 4, RDaybreak = 8, RReckless = 16, RExecute = 32, RVital2nd = 64, RMuga = 128, RGaryo = 256;
        const ulong WSalt = 0x574541504F4E5FUL;

        static int WB(ArrayView<int> T) => T[TI.ItemBase] + TI.I_Wpn;
        static int P(ArrayView<int> T, int code, int k) => T[WB(T) + WP + (code - Band.Weapon) * 2 + k];
        /// <summary>技の定数 (表・BOT の見積もりが読む)。</summary>
        public static int Param(ArrayView<int> T, int code, int k) => P(T, code, k);

        /// <summary>戦闘 c の武器の番号 (0 = なし)。 CPU も同じ式 (Tables の Of)。</summary>
        public static int Pick(int c, ArrayView<int> T)
        {
            int wb = WB(T), n = T[wb];
            return n <= 0 ? 0 : T[wb + WList + (int)(SimKernel.Mix(WSalt, (ulong)(long)c) % (ulong)n)];
        }

        /// <summary>戦闘の始め (Loadout.Make の後・Fx.Listen の前): 能力値・BOT の段と、 技を所持の順に入れる (家系 = 持ち物の後ろ・〈竜閃〉= 前)。</summary>
        public static void Equip(int c, ref St s, ArrayView<int> T) => EquipW(Pick(c, T), ref s, T);   // [F-cmb] 武器の番号で装備する口 (EquipW) を分けた
        public static void EquipW(int w, ref St s, ArrayView<int> T)   // [F-cmb]
        {
            int ib = T[TI.ItemBase];
            s.nd = T[TI.DiceCount]; s.atkPow = T[TI.AttackPower]; s.defW = 0; s.penBase = 0;
            s.critBase = Interop.IntAsFloat((uint)T[ib + TI.I_Crit + AxCrit.C_Base]);
            int mf = 0; for (int i = 0; i < CombatBridge.FaceN(ref s, T); i++) if (CombatBridge.Face(ref s, T, i) > mf) mf = CombatBridge.Face(ref s, T, i);   // [F-cmb2] 賽の面
            s.wMaxFace = mf;
            s.wpn = w;   // [F-cmb] w は引数
            if (w <= 0) return;
            int e = WB(T) + WBase + w * WS;
            s.atkPow = T[e + W_Atk]; s.defW = T[e + W_Def]; s.penBase = T[e + W_Pen]; s.critBase = Interop.IntAsFloat((uint)T[e + W_Crit]); s.nd = T[e + W_Dice];
            s.wFlags = T[e + W_Flags]; s.wBash = T[e + W_Bash]; s.wBashAll = T[e + W_BashAll]; s.wBul = T[e + W_Bul]; s.wBulJust = T[e + W_BulJust];
            s.wDuel = T[e + W_Duel]; s.wShat = T[e + W_Shat]; s.wChainR = T[e + W_Chain];
            int n0 = s.nfx, nk = T[e + W_NSk];
            for (int k = 0; k < nk; k++) Loadout.Push(ref s, T[e + W_Sk + k]);
            if (T[e + W_First] != 0 && s.fxOver == 0)
                for (int r = 0; r < nk; r++)   // 後ろに積んだ技を前へ回す (1 つずつ右へずらす)
                {
                    int last = Fx.Slot(ref s, s.nfx - 1);
                    for (int k = s.nfx - 1; k > 0; k--) Loadout.SetSlot(ref s, k, Fx.Slot(ref s, k - 1));
                    Loadout.SetSlot(ref s, 0, last);
                }
            if (n0 + nk > 0) Loadout.Sign(ref s);
        }

        static bool RealHit(ref St s) => Fx.RealHit(ref s);
        static void Final(ref St s, int pct) { if (Fx.RealHit(ref s) && pct > 0) s.hitFinal += pct; }   // Fam.Final
        static bool Split(ref St s) => s.kAtkDice > 0 && s.kBlockDice > 0;                              // Fam.Split
        static bool NoBlock(ref St s) => s.kAtkDice > 0 && s.kBlockDice == 0;                           // Fam.NoBlock
        static bool JgNow(ref St s) => s.turn > 0 && s.shJgT == s.turn;                                 // Shd.JustGuardNow
        static void ShieldFx(ref St s, int n) { if (n <= 0) return; int g = AxShield.Gain(ref s, n); if (g > 0) Fx.Raise(ref s, Fx.TShieldGain, g); }   // Rw.Shield (OnShieldGain は効果の最後)

        /// <summary>CombatRules.AttackDiceScaled (Mathf.CeilToInt(和 × 率))。</summary>
        public static int DiceScaled(int sum, float pct) => FX.Ceil(FX.Mul((float)sum, pct));

        public static void Exec(int code, int trig, ref St s, ArrayView<int> T)
        {
            switch (code)
            {
                case Fervor: case Fervor + 1: case Fervor + 2:   // 猛り (OnPostRoll・OnPostDealDamage = Fam.Notch: 当たった撃ごとに混乱 +N)
                    if (trig == Fx.TPostRoll) { int n = s.turn > 1 ? s.turn : 1, cap = P(T, code, 0); s.atkBonus += n < cap ? n : cap; }
                    else if (Fx.Hit(ref s)) BossFx.AddGaugeIn(ref s, T, P(T, code, 1));
                    return;
                case Break: case Break + 1:                       // 鎧砕き (OnBattleStart・OnPreDealDamage)
                    if (trig == Fx.TBattleStart) { s.wBrkAmt = P(T, code, 0); return; }
                    if (s.wBrkAmt > 0 && s.enemyDef <= 0) Final(ref s, P(T, code, 1));
                    return;
                case Reckless:                                    // 捨て身 (OnPreDealDamage)
                    if (NoBlock(ref s)) Final(ref s, Recklessness.Pct);
                    return;
                case Blood:                                       // 血令
                    if (trig == Fx.TPostRoll) { s.wSpent = 0; s.wBloodPost = s.wBlood; if (s.wBlood + s.wPerm > 0) s.atkBonus += s.wBlood + s.wPerm; return; }
                    if (trig == Fx.TWired)
                    {
                        if (s.kAtkDice <= 0) return;
                        int spent = s.wBlood;
                        int delta = spent - s.wBloodPost;
                        if (delta > 0) s.atkBonus += delta;
                        s.wSpent = spent; s.wBlood = 0; s.wBloodPost = 0;
                        if (spent >= BloodEdict.PermDiv) { int pm = s.wPerm + spent / BloodEdict.PermDiv; s.wPerm = pm < BloodEdict.PermMax ? pm : BloodEdict.PermMax; }
                        return;
                    }
                    if (trig == Fx.TPreDeal) { int pct = BloodEdict.BurstPctFor(s.wSpent); if (pct > 0) Final(ref s, pct); return; }
                    if (trig == Fx.TPostDeal)
                    {
                        if (s.wSpent >= BloodEdict.HealDiv && Fx.Hit(ref s) && s.php > 0 && Fx.OncePerTurn(s.turn, ref s.wHealT)) Fx.Heal(ref s, s.wSpent / BloodEdict.HealDiv);
                        return;
                    }
                    if (trig == Fx.TTurnEnd) { s.wSpent = 0; if (s.kHpLoss > 0) s.wBlood += s.kHpLoss * BloodEdict.StorePct / 100; }
                    if (trig == Fx.TBossDown) s.wBlood += BloodEdict.DownBlood;   // OnBossDown: 血 +12 (まとめ 3)
                    return;                                       // OnBattleStart は 0 (戦闘ごとに St は 0)
                case Reach: case Reach + 1: case Reach + 2:       // 間合 (OnPostRoll・III の OnWired は手札 +1 = 引く物が無い)
                    if (trig == Fx.TWired) { if (Split(ref s)) s.ts.extraNext += ItemSystem.PassiveSkills.Effects.SwordReach.SplitDraw; return; }   // [rest-d] Rw.DrawNext (端子の流れで効く・WeaponFamilyEffects.cs:242)
                    if (trig == Fx.TPostRoll)
                    {
                        float pct = Interop.IntAsFloat((uint)P(T, code, 0));
                        if (pct > 0f) s.dicePct = FX.Add(s.dicePct, pct);   // ctx.AddAttackDicePct
                        s.penNegate += P(T, code, 1);
                    }
                    return;
                case Duel: case Duel + 1:                         // 一対一 (2 体戦では何もしない・WeaponFamilyEffects.cs:259)
                    if (s.sIdx != 0) return;   // [rest-a] ctx.isPairEncounter
                    if (trig == Fx.TPostRoll) s.defAdd += P(T, code, 1); else Final(ref s, P(T, code, 0));
                    return;
                case GuardCut:                                    // 切り返し (OnWired・OnPreDealDamage)
                    if (!Split(ref s)) return;
                    if (trig == Fx.TPreDeal) { if (RealHit(ref s) && s.hitIdx == 0) s.crHitPen += ItemSystem.PassiveSkills.Effects.GuardCut.FirstHitPen; return; }
                    if (s.blockTurn > 0) s.atkBonus += CombatRules.GuardCutBonus(s.blockTurn);
                    return;
                case Undying:                                     // 不滅の刃 (OnWired・OnPreDealDamage)
                    if (trig == Fx.TWired) { s.wStreak = Split(ref s) ? s.wStreak + 1 : 0; return; }
                    Final(ref s, CombatRules.UndyingPct(s.wStreak));
                    return;
                case Swift: case Swift + 1: case Swift + 2:       // 疾手 (OnBattleStart の手札 +N は引く物が無い・OnPostRoll)
                    if (trig == Fx.TBattleStart) { s.ts.extraNext += code == Swift + 2 ? 2 : 1; return; }   // (OpeningDraw = 1/1/2・AxRestD.Check が起動時に確かめる)
   // [rest-d] Rw.DrawNext (1 ターン目に引く・WeaponFamilyEffects.cs:318)
                    if (trig == Fx.TPostRoll && s.turn <= SwiftHand.Window) s.atkBonus += P(T, code, 0);

                    return;
                case Chain: case Chain + 1:                       // 連刃 (OnWired)
                {
                    bool on = s.kHits >= ChainBlade.NeedTerminals;
                    s.wChain = on ? P(T, code, 0) : 0;
                    if (on) s.itemBlock += ChainBlade.Block;
                    return;
                }
                case Vital:                                       // 急所 (OnBattleStart・OnPreDealDamage)
                    if (trig == Fx.TBattleStart) s.wVital = 1;
                    else if (RealHit(ref s) && s.hitIdx >= 1) s.hitIgnoreDef = 1;
                    return;
                case Execute:                                     // 処刑 (OnBattleStart・OnPreDealDamage)
                    if (trig == Fx.TBattleStart) { s.wExec = 1; return; }
                    if (CombatRules.ExecutionBoostOn(s.ehpCtx, s.emax)) Final(ref s, CombatRules.ExecutionFinalPct);   // ctx.enemyCurrentHP (解決中の減りは写らない・St.ehpCtx)
                    return;
                case Bulwark: case Bulwark + 1: case Bulwark + 2: // 城壁 (OnTurnEnd)
                    ShieldFx(ref s, CombatRules.BulwarkGain(s.blockTurn, s.kEnemyAtk, P(T, code, 0), JgNow(ref s), P(T, code, 1)));
                    return;
                case Bash: case Bash + 1:                         // シールドバッシュ (OnWired・OnPostDealDamage = 使ったターンは当たった撃ごとに混乱 +1)
                {
                    if (trig == Fx.TPostDeal) { if (s.wBashT == s.turn && Fx.Hit(ref s)) BossFx.AddGaugeIn(ref s, T, ShieldBash.NotchPct); return; }
                    if (!NoBlock(ref s) || s.shield <= 0) return;
                    int want = CombatRules.BashSpend(s.shield, P(T, code, 1) != 0);
                    int used = want < s.shield ? want : s.shield;   // Kw.SpendShield
                    s.shield -= used;
                    s.atkBonus += CombatRules.BashBonus(used, P(T, code, 0));
                    s.wBashT = s.turn;
                    if (used > 0) Fx.Raise(ref s, Fx.TShieldSpend, used);
                    return;
                }
                case Steadfast:                                   // 堅守の構え (OnWired)
                    if (s.kBlockDice < SteadfastStance.NeedBlockDice || s.turn < s.wReady) return;
                    s.wReady = s.turn + SteadfastStance.Cooldown;
                    ShieldFx(ref s, SteadfastStance.Shield);
                    return;
                case Daybreak:                                    // 黎明 (OnTurnEnd・〈天与の才〉は無い = RefCheck)
                {
                    int units = s.kPreDef / ItemSystem.PassiveSkills.Effects.Daybreak.PerUnit;
                    if (units <= 0 || s.kHpLoss > 0 || s.ehp <= 0 || s.emax <= 0) return;
                    bool just = JgNow(ref s);
                    int dmg = CombatRules.DaybreakCut(s.emax, units, just), before = s.ehp;
                    s.ehp = VescaFx.ClampHp(ref s, T, s.ehp - dmg > 0 ? s.ehp - dmg : 0);   // [rest-a] 下の行: Daybreak.DealtKey (2 体目へ写す・WeaponFamilyEffects.cs:472)
                    if (before > s.ehp) { s.sDb = before - s.ehp; if (DiagGpu.Lane0(ref s)) s.dgOther += before - s.ehp; }   // [rest-a]
                    // 第 4 波: 〈天与の才〉の踏みとどまり (WeaponFamilyEffects.cs:470)
                    if (just && before > s.ehp) BossFx.AddGaugeIn(ref s, T, ItemSystem.PassiveSkills.Effects.Daybreak.JustGauge);   // 【ジャスト防御】なら混乱 +3 (まとめ 3)
                    return;
                }
                case Garyo:                                       // 画竜点睛 (OnPreDealDamage・OnPostDealDamage = 発動したターン 1 回だけ混乱 +2 / +5)
                {
                    if (trig == Fx.TPostDeal)
                    {
                        if (s.wGaryoT != s.turn || !Fx.Hit(ref s) || !Fx.OncePerTurn(s.turn, ref s.wGaryoB)) return;
                        if (s.wGaryoG > 0) BossFx.AddGaugeIn(ref s, T, s.wGaryoG);
                        return;
                    }
                    if (!RealHit(ref s) || s.kAtkCards != 1 || s.hitIdx != 0 || s.crRefire != 0 || s.wGaryoT == s.turn) return;
                    int pct = CombatRules.GaryoPct(s.crFace, s.wRolled, s.wMaxFace);
                    if (pct <= 0) return;
                    s.hitFinal += pct; s.wGaryoT = s.turn; s.wGaryoG = pct >= GaryoTensei.FinalPct ? GaryoTensei.NotchPct : GaryoTensei.RollMaxNotchPct;
                    return;
                }
                case Muga:                                        // 無我無心 (OnWired)
                {
                    int n = s.kAtkCards;
                    if (n <= 0) return;
                    if (n >= 2) { s.atkBonus -= s.atkPow; s.mugaZero = 1; return; }
                    s.itemBlock += CombatRules.MugaBlock(s.kBlockDice);
                    s.atkBonus += CombatRules.MugaBonus(s.wOther);
                    return;
                }
            }
        }

        /// <summary>撃が当たった直後 (Turn.cs:1029・ArmorBreak.OnHit): 敵の防御 −N (1 ターン 3 回・下限 0)。</summary>
        public static void BreakHit(ref St s)
        {
            int amt = s.wBrkAmt;
            if (amt <= 0 || s.enemyDef <= 0) return;
            if (s.wBrkT != s.turn) { s.wBrkT = s.turn; s.wBrkN = 0; }
            if (s.wBrkN >= ArmorBreak.PerTurn) return;
            s.wBrkN++;
            s.enemyDef = s.enemyDef - amt > 0 ? s.enemyDef - amt : 0;
            Fx.Mark(ref s, Fx.Owns(ref s, Break) ? Break : Break + 1);
        }

        /// <summary>〈処刑〉の首落とし (Turn.cs:1190・CanExecuteEnemy は移した敵で真)。</summary>
        public static bool Kills(ref St s) => s.wExec != 0 && s.ehp > 0 && CombatRules.ExecutionKills(s.ehp, s.emax, s.eBoss != 0) && VescaFx.CanExec(ref s);   // 第 4 波: CanExecuteEnemy (〈回帰性真理〉)

        /// <summary>BOT: WeaponRungModel.FinalPct (単体戦・aCount = 1 で呼ぶ ReadOutOneHit の形)。</summary>
        public static int BotFinal(ref St s, int aCount, int bCount, bool execBoost, bool shattered)
        {
            int p = s.sIdx != 0 ? 0 : s.wDuel, f = s.wFlags;   // [rest-a] solo = !isPairEncounter (AutoRunner.Combat.cs:1848)
            if ((f & RReckless) != 0 && aCount > 0 && bCount == 0) p += Recklessness.Pct;
            if ((f & RExecute) != 0 && execBoost) p += CombatRules.ExecutionFinalPct;
            if (shattered) p += s.wShat;
            if ((f & RUndying) != 0 && aCount > 0 && bCount > 0) p += CombatRules.UndyingPct(s.wStreak + 1);
            return p;
        }

        /// <summary>[診断] 網羅の署名に足す欄。</summary>
        public static int Sig(ref St s, int h)
        {
            h = h * 31 + (int)Interop.FloatAsInt(s.dicePct); h = h * 31 + s.penNegate; h = h * 31 + s.shield; h = h * 31 + s.wBrkAmt; h = h * 31 + s.wBlood;
            h = h * 31 + s.wSpent; h = h * 31 + s.wPerm; h = h * 31 + s.wStreak; h = h * 31 + s.wChain; h = h * 31 + s.wReady; h = h * 31 + s.wBashT;
            return h;
        }
    }
}
