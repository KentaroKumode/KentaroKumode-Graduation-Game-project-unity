// 段取り 4b: シールドの軸 22 品 (ref_root の ShieldEffects.cs 18 クラス + ShieldCore の旗 4 個)。
// 行の対応 (ref_root/Assets/Scripts):
//   旗の 5e = CombatSystem/ShieldCore.cs ApplyToTerminals / 端子のシールドを足す = CombatManager.Terminals.cs:244 (ApplyTerminalOutcome) /
//   増えた = CombatContext.cs:715 (consShield の set・〈二拍目の心臓〉の ×1.5) / 減衰 = CombatContext.cs:1122-1131 (BeginNewTurn の Phase C) /
//   吸収と割れ = Keywords.cs:184 (Kw.AbsorbShield)・呼ぶのは CombatManager.Damage.cs:386 (敵の攻撃の ApplyLossDamageModifiers) /
//   消費 = Keywords.cs:196 (Kw.SpendShield・〈破城斧〉) / 【ジャスト防御】= CombatManager.Turn.cs:1399 (受ける時の防御)・:1675 (成立) /
//   致死パリィのシールドの戻し = Turn.cs:1497 / 敵の攻撃の ProcessDamage = PassiveSkillManager.cs:516 (OnPreReceiveDamage → OnPostReceiveDamage) /
//   BOT の見積もり = AutoTest/AutoRunner.Terminals.cs:153 (ws.shield)・:166-175 (〈破城斧〉)・:347-357 (【ジャスト防御】)・AutoRunner.Combat.cs:1169 (taken)
// 出来事の並べ替え (Items.cs の決まり): 効果の中の Raise は効果の最後へ。
//   〈相棒の魂〉の張り直し (OnShieldGain) の後の compT・〈二拍目の心臓〉の張り直しの後の shGainPct += 50・〈脈打たぬ鋼の心臓〉の後の shNoDecayAt・
//   〈破城斧〉の消費 (OnShieldSpend) の後の hitFinal / hitIgnoreDef は、 入れ子で働く品 (OnShieldGain =〈力みの小手〉・OnShieldSpend =〈敗残兵の部隊章〉)
//   が読み書きしない欄なので、 先に書いても結果は同じ。 吸収と割れ (2 つの出来事) は本体 (カーネル) から順に Fire する。
using ILGPU;
using CombatSystem;
using ItemSystem.PassiveSkills.Effects;

namespace GpuSim
{
    public partial struct St
    {
        public int shf;                                     // ShieldItems の旗 (持ち物から)
        public int shDepth;                                 // ctx.AxisDepth(シールド) (持っているシールドの秘宝の数・戦闘の間は変わらない)
        public int shGainPct, shKeepBonus, shOiledKeep, shNoDecayAt;     // shieldGainPct / shieldKeepBonusPct / oiledShieldKeepBonusPct / shieldNoDecayAt [persistent]
        public int shAbsAtk;                                // shieldAbsorbedAttackThisTurn [perTurn]
        public int shJgT, shJgN;                            // Shd.JustGuardTurnKey / JustGuardCountKey [persistent]
        public int shCatchT, shGrudgeT, shStrainTally, shStrainStk, shVetTally, shVetStk, shVetRollT, shCompOnce, shCompT, shStillT, shStillPct, shSiegeT, shBeatOnce, shBeatHeld;
        public int shLostN, shLostT, shCastleT, shCastleAtk;
        public int shHeroT, shHeroJgT, shKeepDown;          // 第 3 波: 〈英雄の意志〉shd.heroTurn / その .jg・〈重装兵の隠し刃〉shieldKeepOnBossDown [persistent]
    }

    /// <summary>GPU の側 (カーネルが呼ぶ)。 CPU の側 (登録・表・見張り) は AxShield.Tables.cs。</summary>
    public static partial class AxShield
    {
        // 品の番号 (帯 Band.Shield = 160..191)。 160〜163 = ShieldItems の旗の順 (ShieldCore.cs)・164〜 = 効果クラスの品
        public const int Pauldron = 160, Padded = 161, Rivet = 162, Worn = 163,
            Mirror = 164, Catch = 165, Layered = 166, Road = 167, Hero = 168, Oiled = 169, Grudge = 170, Strain = 171, Veteran = 172, Trump = 173,
            Companion = 174, Push = 175, Silent = 176, Siege = 177, Beat = 178, Pulseless = 179, Castle = 180, Standard = 181;

        /// <summary>戦闘の始め (BeginTerminalDeck の旗・AxisDepth)。 OnBattleStart の効果は Fx.Fire が配る。</summary>
        public static void BeginBattle(ref St s, ArrayView<int> T)
        {
            int ib = T[TI.ItemBase], f = 0, n = 0;
            for (int c = Band.Shield; c < Band.Deck; c++) if (Fx.Owns(ref s, c)) { f |= T[ib + TI.I_Flag + c]; n++; }
            s.shf = f; s.shDepth = n;
        }

        /// <summary>consShield の set の増える側 (〈二拍目の心臓〉の上乗せ・カイロスの傲慢 −60%)。 戻り値 = 増えた量 (OnShieldGain の量)。</summary>
        public static int Gain(ref St s, int n)
        {
            if (n <= 0) return 0;
            int v = s.shield + n;
            if (s.shGainPct > 0) v += n * s.shGainPct / 100;
            if (Chal.Active(ref s.chal))
            {
                float cut = Chal.SinPrideShieldCutPct(s.chal.sinMeta);
                if (cut > 0f)
                {
                    int add = v - s.shield;
                    v = s.shield + FX.RoundEven(FX.Mul((float)add, FX.Sub(1f, FX.Div(cut, 100f))));
                }
            }
            int g = v - s.shield;
            s.shield = v;
            return g;
        }

        /// <summary>本体 (カーネル) がシールドを足す口 (端子の 5e・パリィの戻し): 増やして OnShieldGain を配る (gained > 0 のみ・CombatContext.cs:751)。</summary>
        public static void GainTop(ref St s, int n, ArrayView<int> T) { int g = Gain(ref s, n); if (g > 0) Fx.Fire(ref s, Fx.TShieldGain, g, true, T); }

        /// <summary>BeginNewTurn の Phase C のシールドの減衰と OnShieldDecay (ボスのダウンは移していない = keepForDown は立たない)。</summary>
        public static void Decay(ref St s, ArrayView<int> T)
        {
            bool keepHeart = s.shNoDecayAt > 0 && s.shield >= s.shNoDecayAt;
            bool keepDown = s.shKeepDown != 0 && s.bPend > 0;   // 第 3 波: 〈重装兵の隠し刃〉このターンがボスのダウン (待ちがある・CombatContext.cs:1122)
            if (keepDown && s.turn > 1 && s.shield > 0 && !keepHeart) Fx.Mark(ref s, Trump);   // [診断]
            if (keepDown) return;
            if (keepHeart && s.turn > 1) Fx.Mark(ref s, Pulseless);   // [診断]
            if (s.turn <= 1 || s.shield <= 0 || keepHeart) return;
            int baseKeep = 50 + s.shKeepBonus; if (baseKeep > 80) baseKeep = 80;
            int keep = 50 + s.shKeepBonus + s.shOiledKeep; if (keep > 80) keep = 80;   // 整備盤の上乗せは 0 (起動時に確かめた)
            if (s.shOiledKeep > 0 && s.shield * keep / 100 != s.shield * baseKeep / 100) Fx.Mark(ref s, Oiled);   // [診断]
            int lost = s.shield - s.shield * keep / 100;
            s.shield -= lost;
            Fx.Fire(ref s, Fx.TShieldDecay, lost, true, T);
        }

        /// <summary>ShieldCore.ApplyToTerminals (5e): 防御の端子に挿した出目の数 b・振った出目の数 nd・予告 enemyAtk → 端子のシールド。</summary>
        public static int Hits5e(int f, int b, int nd, int enemyAtk)
        {
            if (f == 0) return 0;
            int o = 0;
            if ((f & (int)ShieldItems.Pauldron) != 0 && b >= nd) o += ShieldCore.PauldronShield;
            if ((f & (int)ShieldItems.Padded) != 0 && b >= ShieldCore.PaddedNeed) o += ShieldCore.PaddedShield;
            if ((f & (int)ShieldItems.Worn) != 0 && b > 0) o += ShieldCore.WornPerDie * b;
            if ((f & (int)ShieldItems.Rivet) != 0) o += enemyAtk >= ShieldCore.RivetNeed ? ShieldCore.RivetHigh : ShieldCore.RivetLow;
            return o;
        }

        /// <summary>本体の 5e → ApplyTerminalOutcome のシールド (Terminals.cs:244)。 [診断] 旗を外すと 5e が変わる品を数える。</summary>
        public static void Terminal(ref St s, int b, int nd, int enemyAtk, ArrayView<int> T, int extra = 0)   // [rest-c] extra = 6b の賽〈夜番〉のシールド (同じ o.shield を 1 回で足す)
        {
            if (s.shf == 0) { if (extra > 0) GainTop(ref s, extra, T); return; }   // [rest-c]
            int add = Hits5e(s.shf, b, nd, enemyAtk);
            if (T[T[TI.ItemBase] + TI.I_Diag] != 0)
                for (int c = Pauldron; c <= Worn; c++)
                {
                    int bit = 1 << (c - Pauldron);
                    if ((s.shf & bit) != 0 && Hits5e(s.shf & ~bit, b, nd, enemyAtk) != add) Fx.Mark(ref s, c);
                }
            add += extra;   // [rest-c]
            if (add > 0) GainTop(ref s, add, T);
        }

        /// <summary>P1-13: ProcessDamage (OnPreReceiveDamage → OnPostReceiveDamage) のみ実行する。</summary>
        public static void ProcessReceive(ref St s, ref int loss, ArrayView<int> T)
        {
            s.isWon = 0; s.finalDmg = loss;
            Fx.Fire(ref s, Fx.TPreRecv, 0, false, T);
            int total = s.finalDmg;
            s.finalDmg = total;
            Fx.Fire(ref s, Fx.TPostRecv, 0, false, T);
            loss = total;
        }

        /// <summary>P1-13: ApplyLossDamageModifiers の破壊的修飾・シールド吸収・割れのみ実行する。</summary>
        public static void ApplyLossMods(ref St s, ref int loss, ArrayView<int> T)
        {
            // ApplyLossDamageModifiers: 被ダメの固定減算 (Damage.cs:296・〈逆さ避雷針〉〈絶縁の外套〉= 充電の軸) → シールドの吸収 (:386)。 取りまとめ 1 でここへ寄せた
            if (s.flatCut > 0 && loss > 0) loss = loss - s.flatCut > 1 ? loss - s.flatCut : 1;
            RestB.Oath(ref s, ref loss);   // [rest-b] 〈不抜の聖紋〉(Damage.cs:310・固定減算の後)
            if (s.fmDefeat > 0 && loss > 0) loss -= loss < s.fmDefeat ? loss : s.fmDefeat;   // [F-cmb] 層の修飾〈地獄門〉の敗北時の被ダメ軽減 (Damage.cs:333・聖紋の後)
            CxFx.Taken(ref s, ref loss, T);   // 〈亡者の招待〉〈共助〉(Damage.cs:341・357)   // [F-cx]
            AxCrit.MaskCut(ref s, ref loss, T);   // 〈死相の面頬〉(Damage.cs:364・固定減算の後・吸収の前)
            if (s.shield > 0 && loss > 0)
            {
                int before = s.shield, a = before < loss ? before : loss;
                s.shield = before - a;
                Fx.Fire(ref s, Fx.TShieldAbsorb, a, true, T);
                if (s.shield <= 0) Fx.Fire(ref s, Fx.TShieldBreak, before, true, T);
                loss -= a; s.shAbsAtk += a;
            }
            // 〈痛覚遮断剤〉(Damage.cs:457・コントラタックの反射の後、役〈守り〉等の前): 致命ダメを HP=1 にクランプ
            if (s.cPain != 0 && loss >= s.php && s.php > 0) loss = s.php - 1;
        }

        /// <summary>P1-13 (CombatManager.EstimateLossDamage): 致死パリィ判定用の副作用なしドライラン試算。</summary>
        public static int EstimateLoss(ref St s, int rawTaken, int guardPct, int mode, bool term, bool ignoresGuard, int atk,
                                       bool includePrimaryNegates, ArrayView<int> T, out int simShieldAfter)
        {
            simShieldAfter = s.shield;
            int d = rawTaken;
            if (s.flatCut > 0 && d > 0) d = d - s.flatCut > 1 ? d - s.flatCut : 1;
            if (s.cOath != 0 && s.cOathBroken == 0 && s.pmax > 0 && s.php * 5 >= s.pmax * 4 && d > 0)
            {
                int red = FX.Ceil(FX.Mul((float)d, 0.4f));
                d = d - red > 0 ? d - red : 0;
            }
            if (s.fmDefeat > 0 && d > 0) d -= d < s.fmDefeat ? d : s.fmDefeat;
            CxFx.EstimateTaken(ref s, ref d, T);
            if (s.crMask != 0 && d > 0)
            {
                float cut = AxCrit.MaskCutVal(ref s, T);
                if (cut > 0f) d -= (int)FX.Mul((float)d, cut);
            }
            if (simShieldAfter > 0 && d > 0)
            {
                int a = simShieldAfter < d ? simShieldAfter : d;
                d -= a;
                simShieldAfter -= a;
            }
            int effGuard = AxPoison.LiveGuardPct(ref s, guardPct, T, out _);
            if (effGuard > 0 && d > 0)
            {
                d = (term || mode == 0)
                    ? SoftF.MulRound(Interop.FloatAsInt(FX.Sub(1f, FX.Div((float)effGuard, 100f))), d)
                    : SimKernel.PctRound(d, 100 - effGuard);
                if (d < 0) d = 0;
            }
            if (includePrimaryNegates)
            {
                if (s.cDagger != 0 && d > 0) d = 0;
            }
            if (d > 0 && AxHeat.SightLamp(ref s)) d = 0;
            if (ignoresGuard) d = atk;
            return d;
        }

        /// <summary>敵の攻撃 (1 体目) の被ダメの鎖のうちシールドの軸が通る所: ProcessDamage → ApplyLossMods。</summary>
        public static void Receive(ref St s, ref int loss, ArrayView<int> T)
        {
            ProcessReceive(ref s, ref loss, T);
            ApplyLossMods(ref s, ref loss, T);
        }

        /// <summary>【ジャスト防御】の判定 (ShieldCore.IsJustGuard・許容幅 = 既定 + 〈擦り減った小盾〉+ 挑戦カード〈見切り〉III)。 成立なら NoteJustGuard → OnJustGuard → 反撃。</summary>
        public static void JustGuard(ref St s, int e, int guard, ArrayView<int> T)
        {
            int width = ShieldCore.JustWidth + ((s.shf & (int)ShieldItems.Worn) != 0 ? ShieldCore.WornWidth : 0) + (Chal.Active(ref s.chal) ? Chal.JustWidthAdd(s.chal.bufT) : 0);
            if (!ShieldCore.IsJustGuard(e, guard, width)) return;
            if ((s.shf & (int)ShieldItems.Worn) != 0 && guard > e + ShieldCore.JustWidth) Fx.Mark(ref s, Worn);   // [診断] 許容幅の上乗せで成立した
            s.shJgT = s.turn; s.shJgN++;
            Fx.Fire(ref s, Fx.TJustGuard, e, true, T);
            if (Chal.Active(ref s.chal) && s.ehp > 0)
            {
                int jc = Chal.JustCounter(s.chal.bufT);
                if (jc > 0) { int bef = s.ehp; int d = Fx.Final(ref s, jc, T); s.ehp = s.ehp - d > 0 ? s.ehp - d : 0; if (DiagGpu.Lane0(ref s)) s.dgOther += bef - s.ehp; }
            }
        }

        static bool JgNow(ref St s) => s.turn > 0 && s.shJgT == s.turn;
        static bool LastTurn(int t, int turn) => t > 0 && t == turn - 1;
        static bool Attacked(ref St s) => s.kAtkDice > 0;                              // Shd.AttackedWithTerminal
        static bool Shutout(ref St s) => s.kPreDef > 0 && s.kHpLoss <= 0;             // Psn.Shutout
        static void AddOutgoing(ref St s, float pct) { if (pct <= 0f) return; if (s.outPool <= 0f) s.outPool = 1f; s.outPool = FX.Add(s.outPool, pct); }
        static int Tally(ref int key, int add, int step) { if (add <= 0) return 0; int b = key; key = b + add; return key / step - b / step; }   // Kw.Tally
        /// <summary>Rw.Shield (効果の中・OnShieldGain は効果の最後に配る・gained > 0 のみ)。</summary>
        static void ShieldFx(ref St s, int n) { int g = Gain(ref s, n); if (g > 0) Fx.Raise(ref s, Fx.TShieldGain, g); }

        /// <summary>効果クラスの Execute (ShieldEffects.cs)。 trig は Fx が本物の Triggers で絞ってから渡す。</summary>
        public static void Exec(int code, int trig, ref St s, ArrayView<int> T)
        {
            switch (code)
            {
                case Mirror:                                                                               // 鏡返しの小盾 (OnTurnEnd・解決の外 = HP を直に)
                {
                    if (s.kPreDef <= 0) return;
                    int defended = (s.kEnemyAtk < s.blockTurn ? s.kEnemyAtk : s.blockTurn) + s.shAbsAtk;
                    int basePct = JgNow(ref s) ? MirrorBuckler.JustPct : MirrorBuckler.Pct;
                    float scale = FX.Add(1f, FX.Div((float)(s.shield > 0 ? s.shield : 0), (float)MirrorBuckler.ShieldScaleDiv));
                    int dmg = (int)FX.Mul(FX.Div((float)(defended * basePct), 100f), scale);
                    if (dmg <= 0) return;
                    Fx.DamageEnemy(ref s, dmg, T);
                    return;
                }
                case Catch:                                                                                // 受け太刀の籠手
                    if (trig == Fx.TJustGuard) { s.shCatchT = s.turn; return; }
                    if (LastTurn(s.shCatchT, s.turn)) s.firstHitBonus += CatchBracer.Atk;
                    return;
                case Layered:                                                                              // 重ね札の盾 (OnPreReceiveDamage)
                    if (s.isWon != 0 || s.finalDmg <= 0 || s.shield < LayeredTagShield.Need) return;
                    s.finalDmg = s.finalDmg - LayeredTagShield.Cut > 0 ? s.finalDmg - LayeredTagShield.Cut : 0;
                    Fx.Mark(ref s, Layered);   // [診断] finalDmg は Fx.Sig に入っていない
                    return;
                case Road:                                                                                 // 聖路の白靴 (OnBattleStart・歩数は Loadout.Steps = St.steps・取りまとめ 1)
                {
                    int n = s.steps / HolyRoadShoes.StepsPer; if (n > HolyRoadShoes.Max) n = HolyRoadShoes.Max;   // HolyRoadShoes.Stored
                    if (n > 0) { ShieldFx(ref s, n); Fx.Mark(ref s, Road); }
                    return;
                }
                case Hero:                                                                                 // 英雄の意志 (第 3 波: ボス戦 = 強敵・大技の予告かチャージのターン)
                    if (trig == Fx.TJustGuard)
                    {
                        if (s.shHeroT == s.turn && s.turn > 0 && Fx.OncePerTurn(s.turn, ref s.shHeroJgT)) BossFx.BuffNext(ref s, HeroWill.DownBonusPct, HeroWill.DownShield, 0);
                        return;
                    }
                    if (s.bStrong == 0 || !BossFx.HeavyOrChargeNow(ref s, T, s.bEb, s.turn)) return;     // OnTurnStart (起点と HP の割合は前のターンの頭の値)
                    s.shHeroT = s.turn;
                    ShieldFx(ref s, HeroWill.Shield);
                    return;
                case Oiled:                                                                                // 油染みの盾革 (OnTurnEnd)
                    s.shOiledKeep = JgNow(ref s) || Shutout(ref s) ? OiledShieldLeather.KeepBonus : 0;
                    return;
                case Grudge:                                                                               // 割れ盾の仕返し
                    if (trig == Fx.TShieldAbsorb)
                    {
                        int abs = s.kwAmount;
                        if (abs <= 0) return;
                        int sh = s.shield + abs;
                        float scale = FX.Add(1f, FX.Div((float)(sh > 0 ? sh : 0), 20f));
                        Fx.DamageEnemy(ref s, (int)FX.Mul((float)abs, scale), T);
                        return;
                    }
                    if (trig == Fx.TShieldBreak) { Fx.DamageEnemy(ref s, s.kwAmount, T); s.shGrudgeT = s.turn; return; }
                    if (LastTurn(s.shGrudgeT, s.turn)) AddOutgoing(ref s, BrokenShieldGrudge.Pct);   // OnPostRoll
                    return;
                case Strain:                                                                               // 力みの小手
                    if (trig == Fx.TShieldGain) { int n = Tally(ref s.shStrainTally, s.kwAmount, StrainGauntlet.Every); if (n > 0) s.shStrainStk += n; return; }
                    if (s.shStrainStk <= 0 || !Attacked(ref s)) return;                                    // OnWired
                    s.atkBonus += StrainGauntlet.AtkPer * s.shStrainStk;
                    s.shStrainStk = 0;
                    return;
                case Veteran:                                                                              // 敗残兵の部隊章
                    if (trig == Fx.TPostRoll) { s.shVetRollT = s.turn; if (s.shVetStk > 0) AddOutgoing(ref s, FX.Mul((float)s.shVetStk, VeteranPatch.PctPer)); return; }
                    {
                        int oldS = s.shVetStk;
                        int n = Tally(ref s.shVetTally, s.kwAmount, VeteranPatch.Every);
                        if (n > 0)
                        {
                            int v = oldS + n;
                            int newS = v < VeteranPatch.Max ? v : VeteranPatch.Max;
                            s.shVetStk = newS;
                            int d = newS - oldS;
                            if (d > 0 && s.turn > 0 && s.shVetRollT == s.turn)
                                AddOutgoing(ref s, FX.Mul((float)d, VeteranPatch.PctPer));
                        }
                    }
                    return;
                case Trump:                                                                                // 重装兵の隠し刃 (OnBattleStart: ダウン中はシールドが減衰しない・第 3 波)
                    if (trig == Fx.TBattleStart) { s.shKeepDown = 1; return; }
                    Fx.DamageEnemy(ref s, s.kwAmount * KnightsTrump.ReturnPct / 100, T);
                    return;
                case Companion:                                                                            // 相棒の魂
                    if (trig == Fx.TWired) { if (LastTurn(s.shCompT, s.turn) && Attacked(ref s)) s.atkBonus += CompanionSoul.Atk; return; }
                    {
                        int n = s.kwAmount * CompanionSoul.Pct / 100;
                        if (n <= 0 || s.shCompOnce != 0) return;
                        s.shCompOnce = 1;
                        ShieldFx(ref s, n);
                        s.shCompT = s.turn;
                    }
                    return;
                case Push:                                                                                 // 盾押しの心得 (OnWired)
                {
                    if (!Attacked(ref s) || s.shield <= 0) return;
                    int add = s.shield * ShieldPushArt.Pct / 100;
                    if (add > 0) s.atkBonus += add;
                    return;
                }
                case Silent:                                                                               // 静止の振り子
                    if (trig == Fx.TTurnEnd)
                    {
                        if (Attacked(ref s) || !Shutout(ref s)) return;
                        s.shStillT = s.turn + 1;
                        s.shStillPct = JgNow(ref s) ? SilentStance.JustPct : SilentStance.Pct;
                        return;
                    }
                    if (Fx.RealHit(ref s) && s.shStillT == s.turn) s.hitFinal += s.shStillPct;             // OnPreDealDamage
                    return;
                case Siege:                                                                                // 破城斧 (OnPreDealDamage)
                {
                    if (!Fx.RealHit(ref s)) return;
                    if (s.hitIdx == 0 && s.shield >= SiegeAxe.MinShield) s.shSiegeT = s.turn;
                    if (s.shSiegeT != s.turn || s.shield < SiegeAxe.PerHitShield) return;
                    int used = SiegeAxe.PerHitShield < s.shield ? SiegeAxe.PerHitShield : s.shield;    // Kw.SpendShield
                    s.shield -= used;
                    Fx.Raise(ref s, Fx.TShieldSpend, used);
                    s.hitFinal += SiegeAxe.FinalPct;
                    s.hitIgnoreDef = 1;
                    return;
                }
                case Beat:                                                                                 // 二拍目の心臓
                    if (trig == Fx.TBattleStart) { s.shBeatHeld = 1; return; }
                    if (trig == Fx.TShieldAbsorb)
                    {
                        if (s.shBeatOnce <= 0) return;
                        int abs = s.kwAmount;
                        if (abs <= 0) return;
                        int sh = s.shield + abs;
                        float scale = FX.Add(1f, FX.Div((float)(sh > 0 ? sh : 0), 30f));
                        Fx.DamageEnemy(ref s, (int)FX.Mul((float)abs, scale), T);
                        return;
                    }
                    return;
                case Pulseless:                                                                            // 脈打たぬ鋼の心臓 (OnBattleStart・X は本物の側がランの始めの値に戻す)
                    ShieldFx(ref s, s.heartSh);   // [F-cmb] run.pulselessHeartShield (1 戦闘の突き合わせは StartShield)
                    s.shNoDecayAt = PulselessHeart.NoDecayAt;
                    Fx.Mark(ref s, Pulseless);   // [診断] 開幕のシールド (OnBattleStart は Fire が数えない)
                    return;
                case Castle:                                                                               // 落城の礎石
                    if (trig == Fx.TTurnEnd)
                    {
                        int lost = Fx.TurnN(s.turn, s.shLostN, s.shLostT);
                        if (lost < FallenCastleCornerstone.Need) return;
                        s.shCastleT = s.turn + 1; s.shCastleAtk = lost / 2;
                        return;
                    }
                    if (trig == Fx.TWired) { if (s.turn > 0 && s.shCastleT == s.turn && Attacked(ref s)) s.atkBonus += s.shCastleAtk; return; }
                    if (trig == Fx.TPreDeal) { if (Fx.RealHit(ref s) && s.turn > 0 && s.shCastleT == s.turn) s.hitFinal += FallenCastleCornerstone.FinalPct; return; }
                {
                    int lost = s.kwAmount;                                                                 // 吸収・減衰
                    if (lost <= 0) return;
                    int had = Fx.TurnN(s.turn, s.shLostN, s.shLostT);
                    Fx.AddTurnN(s.turn, ref s.shLostN, ref s.shLostT, lost);
                    const int GM = FallenCastleCornerstone.GaugeMaxPerTurn, GP = FallenCastleCornerstone.GaugePerShield;
                    int a = (had + lost) / GP, b = had / GP;
                    int gn = (a < GM ? a : GM) - (b < GM ? b : GM);
                    if (gn > 0) BossFx.AddGaugeIn(ref s, T, gn);                                           // 第 3 波: ボスの混乱 (ShieldEffects.cs:425)
                    return;
                }
                case Standard:                                                                             // 防人の軍標 (OnJustGuard)
                    s.finalPct += BorderGuardStandard.PctPerShieldItem * s.shDepth;
                    s.ts.extraNext += BorderGuardStandard.Draw;   // Rw.DrawNext (第 3 波)
                    return;
            }
        }

        /// <summary>SecondBeatHeart.TryTrigger (実 HP 減算・同期後の 50% 以下即時発動チェック)。</summary>
        public static void CheckBeat(ref St s, ArrayView<int> T)
        {
            if (s.shBeatHeld <= 0 || s.shBeatOnce != 0) return;
            int hp = Fx.CtxHp(ref s);
            if (s.pmax <= 0 || hp <= 0) return;
            if (hp * 100 > s.pmax * 50) return;
            s.shBeatOnce = 1;
            GainTop(ref s, (s.pmax * SecondBeatHeart.ShieldPct + 99) / 100, T);
            s.shGainPct += SecondBeatHeart.GainPct;
            Fx.Mark(ref s, Beat);
        }

        /// <summary>[診断] Fx.Sig へ足すこの軸の欄。</summary>
        public static int Sig(ref St s, int h)
        {
            h = h * 31 + s.shield; h = h * 31 + s.shGainPct; h = h * 31 + s.shKeepBonus; h = h * 31 + s.shOiledKeep; h = h * 31 + s.shNoDecayAt; h = h * 31 + s.shCatchT;
            h = h * 31 + s.shGrudgeT; h = h * 31 + s.shStrainTally; h = h * 31 + s.shStrainStk; h = h * 31 + s.shVetTally; h = h * 31 + s.shVetStk;
            h = h * 31 + s.shCompT; h = h * 31 + s.shStillT; h = h * 31 + s.shStillPct; h = h * 31 + s.shSiegeT; h = h * 31 + s.shLostN; h = h * 31 + s.shCastleT;
            return h;
        }

        // ── BOT の見積もり (DeckSums の端子の解決の外の品・Terminals.cs) ──

        /// <summary>〈破城斧〉(Terminals.cs:166-175): 撃の前のシールド (持ち越し + このターンの端子の分) が 20 以上なら、 払える撃の数 × +130% を sightFlat に・使うシールドの半分を sightHp から。</summary>
        public static void SightSiege(ref St s, int aHits, int wsShield, float per, float fw, ref float sightFlat, ref float sightHp)
        {
            if (aHits <= 0 || !Fx.Owns(ref s, Siege)) return;
            int sh = s.shield + wsShield;
            if (sh < SiegeAxe.MinShield) return;
            int h = sh / SiegeAxe.PerHitShield; if (h > aHits) h = aHits;
            sightFlat = FX.Add(sightFlat, FX.Div(FX.Mul(FX.Div((float)(h * SiegeAxe.FinalPct), 100f), per), (float)aHits));
            sightHp = FX.Sub(sightHp, FX.Mul(FX.Mul(FX.Mul(0.5f, (float)h), (float)SiegeAxe.PerHitShield), fw));
        }

        /// <summary>【ジャスト防御】を狙う配線 (Terminals.cs:347-357・CombatManager.JustGuardForecast)。 〈英雄の意志〉はボス戦 (強敵) の大技のターンだけ (第 3 波)。
        /// guardShield = ShieldCore.ShieldAfterWiring (max(0, 今のシールド + 〈応急箱＋〉の溢れ − 端子が払う分) + 端子のシールド・第 3 波で呼び手が出す)。 enemyAtk = EnemyAttackAfter (〈大結界〉の後)。</summary>
        public static void SightJg(ref St s, ArrayView<int> T, int aCount, int blockRaw, int guardShield, int enemyAtk, bool ignoresGuard, int enemyHp, float per,
                                   ref float sightFlat, ref int extraDmg)
        {
            bool mirror = Fx.Owns(ref s, Mirror), blade = Fx.Owns(ref s, Trump), std = Fx.Owns(ref s, Standard), cat = Fx.Owns(ref s, Catch), sil = Fx.Owns(ref s, Silent);
            bool hero = Fx.Owns(ref s, Hero) && s.bStrong != 0;   // 第 3 波: jgHero = 〈英雄の意志〉&& Rw.StrongFoe (ボス戦)
            if (!(mirror || blade || std || cat || sil || hero) || ignoresGuard || enemyAtk <= 0) return;
            int rawB = blockRaw;
            if (Chal.Active(ref s.chal) && rawB > 0)
            {
                float pcut = Chal.SinPrideBlockCutPct(s.chal.sinMeta);
                if (pcut > 0f) rawB = FX.RoundEven(FX.Mul((float)rawB, FX.Sub(1f, FX.Div(pcut, 100f))));
            }
            int fb = rawB + s.itemBlock;
            if (s.vAwl != 0 && fb > 0) { fb -= enemyAtk * CombatSystem.CombatManager.PierceAwlPerAttack; if (fb < 0) fb = 0; }   // 第 4 波: FinalBlockSum の〈貫きの錐〉(ヴェスカ・敵の攻撃 1 につき −2)
            fb = CxFx.Pierce(ref s, fb, T);   // FinalBlockSum の〈不完全な転移〉   // [F-cx]
            int guard = fb + guardShield;   // FinalBlockSum + ShieldCore.ShieldAfterWiring
            int width = ShieldCore.JustWidth + ((s.shf & (int)ShieldItems.Worn) != 0 ? ShieldCore.WornWidth : 0) + (Chal.Active(ref s.chal) ? Chal.JustWidthAdd(s.chal.bufT) : 0);
            if (!ShieldCore.IsJustGuard(enemyAtk, guard, width)) return;
            int ib = T[TI.ItemBase] + TI.I_Sh;
            float share = Interop.IntAsFloat((uint)T[ib + 1]);
            if (mirror) extraDmg += enemyAtk * (MirrorBuckler.JustPct - MirrorBuckler.Pct) / 100;
            if (blade) extraDmg += enemyAtk * KnightsTrump.ReturnPct / 100;
            if (std)
            {
                int turns = FX.Ceil(FX.Div((float)enemyHp, per));   // DeckEstTurns
                if (turns < 1) turns = 1; if (turns > T[ib + 2]) turns = T[ib + 2];
                int pct = BorderGuardStandard.PctPerShieldItem * s.shDepth;
                float x = FX.Mul(FX.Mul(FX.Mul(FX.Div((float)pct, 100f), per), (float)(turns - 1 > 0 ? turns - 1 : 0)), 0.5f);
                sightFlat = FX.Add(sightFlat, FX.Add(x, Interop.IntAsFloat((uint)T[ib + 0])));
            }
            if (cat) sightFlat = FX.Add(sightFlat, FX.Mul((float)CatchBracer.Atk, share));
            if (sil && aCount == 0) sightFlat = FX.Add(sightFlat, FX.Mul(FX.Mul(Interop.IntAsFloat((uint)T[ib + 4]), per), share));
            if (hero && BossFx.IsHeavy(ref s, T, s.bEb, s.turn)) sightFlat = FX.Add(sightFlat, FX.Mul(0.5f, per));   // env.heavyTurn (Terminals.cs:357)
        }
    }
}
