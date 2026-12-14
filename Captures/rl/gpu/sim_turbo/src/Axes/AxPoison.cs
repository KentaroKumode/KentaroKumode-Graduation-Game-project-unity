// 段取り 4 第 1 波: 毒の軸 25 品 (ref_root の PoisonEffects.cs 22 クラス + PoisonCore の旗 10 個・重なり 7 品)。
// 行の対応 (ref_root/Assets/Scripts):
//   付与 = CombatContext.AddStatus (:819・〈蓋付きの毒指輪〉の +2・〈腐蝕の王冠〉の 1.5 倍と上限なし・OnPoisonGain) /
//   ターンの頭の毒 = CombatContext.TickStatuses (:934・PassiveSkillManager.BeginTurn の BeginNewTurn の後・OnTurnStart の前・固定ダメの枠へ) /
//   〈廃庭の霧吹き〉= TickPoisonOnce (:866) を CombatManager.Turn.cs:1382 (敵の攻撃の頭) / 5d = PoisonCore.ApplyToTerminals →
//   CombatManager.Terminals.cs:236・249・259 (回復 → 毒 → 防御無視) と Turn.cs:813 (被ダメ −35% を役〈守り〉の口へ) /
//   【起爆】= PoisonEffects.cs Psn.Detonate・PoisonCore.Damage / 〈遅効の毒刃〉の処刑 = Turn.cs:1703 /
//   BOT の見積もり = AutoTest/AutoRunner.Terminals.cs:178-202 (起爆)・296 (毒 × DeckPoisonDmg)・AutoRunner.Combat.cs:1061-1064・1182 (回復・防御無視・被ダメの倍率)
// 出来事の並べ替え (Items.cs の決まり): 効果の中の Rw.Poison (OnPoisonGain) と Psn.Detonate (OnPoisonDetonate) は、 どれも効果の最後の処理なので
//   「効果の最後に 1 回」に並べ替えても同じ (〈劇毒の火薬庫〉は付与の量を数えてから起爆し、 起爆の Raise は Detonate の最後)。
//   効果の外の出来事 (ターンの頭の毒の OnPoisonTick・〈廃庭の霧吹き〉・5d の付与) は Fx.Fire をその場で呼ぶ (効果の中から Fire を呼ばない)。
// 通らない枝 (見張りつき): ボスのダウン (〈骨溶かしの黒油〉の ×2・OnBossDown)・大技 (〈口縫いの毒糸〉の −20%)・整備盤の毒 +2・挑戦カード〈毒仕込み〉。
using ILGPU;
using CombatSystem;
using ItemSystem.PassiveSkills.Effects;

namespace GpuSim
{
    public partial struct St
    {
        public int poison;                                  // ctx.enemyStatusStacks["poison"]
        public int pf, pRel;                                // PoisonItems の旗 / 毒の品の数 (ctx.AxisDepth(毒))
        public int pCrown, pSpray, pDouble, pKeep, pRingEarly, pDownDouble;   // OnBattleStart で立つ [persistent] (poisonKeepPct の既定は BeginBattle で入れる)
        public int pDet, pSlowT, pCenser, pNeedleT, pLeafT, pRingT, pMagT, pMagN, pMagNT;   // 品の数・ターンの鍵 [persistent]
        public int pDecayTick;                              // PoisonCore.DecayTickKey (OnPoisonTick を配っている間だけ)
        public int pTickFixed;                              // ターンの頭の毒のダメージ (固定ダメの枠・ctx.fixedDamageToEnemy) [perTurn]
        public int pTickTurnDmg, pTickDoubled;              // ターン開始毒実ダメ累計・〈骨溶かしの黒油〉2倍化済みか [perTurn]
        // (MutualKeys.BlockDiceCount は共有の St.kBlockDice・取りまとめ 1)
    }

    /// <summary>GPU の側 (カーネルが呼ぶ)。 CPU の側 (登録・表・見張り) は AxPoison.Tables.cs。</summary>
    public static partial class AxPoison
    {
        // 品の番号 (帯 Band.Poison = 64..95)。 64〜73 = PoisonItems の旗の順 (PoisonCore.cs)・74〜 = 旗を持たない効果クラスの品
        public const int Knife = 64, Serpent = 65, Taster = 66, Thorn = 67, Mantle = 68, Blowpipe = 69, Ring = 70, Magazine = 71, SlowBlade = 72, Oil = 73,
            Bangle = 74, Wedge = 75, Acid = 76, Needle = 77, Leaf = 78, Censer = 79, Spray = 80, Herb = 81, Stitch = 82, Jar = 83,
            Paralysis = 84, Rot = 85, Moss = 86, Keeper = 87, Crown = 88;
        /// <summary>品の表の中の毒の欄 (T[T[ItemBase] + TI.I_Psn + これ])。 書くのは AxPoison.Tables。</summary>
        public const int P_KeepBase = 0, P_MaxStacks = 1, P_DotPer10k = 2, P_CutPct = 3, P_CutBits = 4, P_CutRolePct = 5, P_CutRoleBits = 6,
            P_MantleMulBits = 7, P_DeckPoisonDmgBits = 8, P_RoleAtkMulBits = 9, P_MagTakenBits = 10, P_RingTakenBits = 11, P_Count = 12;
        const int FKnife = 1, FSerpent = 2, FTaster = 4, FThorn = 8, FMantle = 16, FBlowpipe = 32, FRing = 64, FMagazine = 128, FSlowBlade = 256, FOil = 512;

        public const int TGain = (int)ItemSystem.PassiveSkills.PassiveSkillTrigger.OnPoisonGain, TTick = (int)ItemSystem.PassiveSkills.PassiveSkillTrigger.OnPoisonTick,
            TDet = (int)ItemSystem.PassiveSkills.PassiveSkillTrigger.OnPoisonDetonate;

        static float F(ArrayView<int> T, int k) => Interop.IntAsFloat((uint)T[T[TI.ItemBase] + TI.I_Psn + k]);
        static int I(ArrayView<int> T, int k) => T[T[TI.ItemBase] + TI.I_Psn + k];

        /// <summary>戦闘の始め (BeginTerminalDeck の旗・poisonKeepPct の既定)。 OnBattleStart の効果は Fx.Fire が配る。</summary>
        public static void BeginBattle(ref St s, ArrayView<int> T)
        {
            int ib = T[TI.ItemBase], f = 0, n = 0;
            for (int c = Band.Poison; c < Band.Heat; c++) if (Fx.Owns(ref s, c)) { f |= T[ib + TI.I_Flag + c]; n++; }
            s.pf = f; s.pRel = n;
            s.pKeep = I(T, P_KeepBase);
        }

        /// <summary>ctx.AddStatus(敵, "poison", n) (整備盤の +2 は 0・起動時に確かめた)。 戻り値 = 増えた量 (OnPoisonGain の量・配るのは呼び手)。</summary>
        public static int Add(ref St s, int n, ArrayView<int> T)
        {
            if (n <= 0) return 0;
            if ((s.pRingEarly != 0 || (s.turn <= 1 && Fx.Owns(ref s, Ring))) && s.turn <= PoisonCore.RingAssassinTurns) { n += PoisonCore.RingBonusPoison; Fx.Mark(ref s, Ring); }
            int max = I(T, P_MaxStacks);
            if (s.pCrown != 0) { n = (n * 3 + 1) / 2; max = 0x7FFFFFFF; Fx.Mark(ref s, Crown); }
            int cur = s.poison, sum = cur + n;
            int next = sum < max ? sum : max; if (next < 0) next = 0;
            s.poison = next;
            return next > cur ? next - cur : 0;
        }

        /// <summary>DotDamage (最大 HP の万分率・下限 1・〈門〉②毒起動の倍率込み)。</summary>
        static int Dot(ref St s, int stacks, int maxHp, ArrayView<int> T)
        {
            int d = (int)((long)stacks * maxHp * I(T, P_DotPer10k) / 10000);
            d = d > 1 ? d : 1;
            if (GameLoop.GateBoons.RelicKind(s.cx.boon) == GameLoop.GateBoons.KindPoison)
                d = (int)((long)d * (100 + GameLoop.GateBoons.PoisonDmgPct(GameLoop.GateBoons.RelicTier(s.cx.boon))) / 100);
            return d;
        }

        /// <summary>TickStatuses の毒 (BeginNewTurn の後・OnTurnStart の前)。 ダメージは固定ダメの枠 (1 撃目) へ。 〈毒溜まりの主〉で 2 回 (2 回目は DecayTickKey = 0)。</summary>
        public static void Tick(ref St s, ArrayView<int> T)
        {
            int stacks = s.poison;
            if (stacks <= 0) return;
            int dmg = Dot(ref s, stacks, s.emax, T);
            if (s.pDownDouble != 0 && BossFx.PendingLands(ref s)) { dmg *= PoisonCore.OilDownMul; s.pTickDoubled = 1; Fx.Mark(ref s, Oil); }   // 第 3 波: 〈骨溶かしの黒油〉このターンがダウン (待ちのダウンが来る) なら ×2 (CombatContext.cs:948)
            int ticks = s.pDouble != 0 && stacks >= PoisonCore.PoolNeed ? 2 : 1;
            if (ticks == 2) Fx.Mark(ref s, Keeper);
            for (int tk = 0; tk < ticks; tk++)
            {
                s.pTickFixed += dmg;
                s.pTickTurnDmg += dmg;
                s.pDecayTick = tk == 0 ? 1 : 0;
                Fx.Fire(ref s, TTick, dmg, true, T);
                s.pDecayTick = 0;
            }
            int keep = s.pKeep < ItemSystem.PassiveSkills.CombatContext.PoisonKeepCap ? s.pKeep : ItemSystem.PassiveSkills.CombatContext.PoisonKeepCap;
            int now = s.poison;
            if (keep != I(T, P_KeepBase) && now * keep / 100 != now * I(T, P_KeepBase) / 100) Fx.Mark(ref s, Moss);
            s.poison = now * keep / 100;
        }

        /// <summary>TickPoisonOnce (〈廃庭の霧吹き〉・威力 %・毒は減らない)。 戻り値 = 敵の HP から引く量 (呼び手が引く)。</summary>
        public static int TickOnce(ref St s, int powerPct, ArrayView<int> T)
        {
            int stacks = s.poison;
            if (stacks <= 0) return 0;
            int dmg = Dot(ref s, stacks, s.emax, T) * powerPct / 100; if (dmg < 1) dmg = 1;
            if (s.pDownDouble != 0 && (s.bActive != 0 || s.bStagger != 0)) { dmg *= PoisonCore.OilDownMul; Fx.Mark(ref s, Oil); }
            Fx.Fire(ref s, TTick, dmg, true, T);
            return dmg;
        }

        /// <summary>PoisonCore.Damage の写し (挑戦カード〈毒仕込み〉対応)。 CPU でも呼べる (起動時に本物と照合する)。</summary>
        public static int Damage(int spent, int f, int before, bool down, int enemyMaxHp, int powerPct, int turn, int relics, int boon = 0, int detTenths = 0)
        {
            if (spent <= 0) return 0;
            bool mag = (f & FMagazine) != 0;
            long flat = (long)spent * (mag ? PoisonCore.MagazineMul : PoisonCore.DetonateMul);
            int rel = relics < 0 ? 0 : relics; if (rel > PoisonCore.DetonateMaxHpFullRelics) rel = PoisonCore.DetonateMaxHpFullRelics;
            long mh = (long)spent * (enemyMaxHp > 0 ? enemyMaxHp : 0) * (mag ? PoisonCore.MagazineMaxHpBp : PoisonCore.DetonateMaxHpBp) * rel / (10000L * PoisonCore.DetonateMaxHpFullRelics);
            long d = flat > mh ? flat : mh;
            if (detTenths > 0) d += (long)spent * detTenths / 10;
            if ((f & FRing) != 0 && turn >= 1 && turn <= PoisonCore.RingAssassinTurns) d = d * (100 + PoisonCore.RingEarlyPct) / 100;
            if ((f & FSlowBlade) != 0 && before > 0)
            {
                int pct = PoisonCore.SlowBladePctPerDetonate * before; if (pct > PoisonCore.SlowBladeMaxPct) pct = PoisonCore.SlowBladeMaxPct;
                d = d * (100 + pct) / 100;
            }
            if ((f & FOil) != 0 && down) d *= PoisonCore.OilDownMul;   // 第 3 波: 〈骨溶かしの黒油〉ダウン中 ×2
            if (GameLoop.GateBoons.RelicKind(boon) == GameLoop.GateBoons.KindPoison)
                d = d * (100 + GameLoop.GateBoons.PoisonDmgPct(GameLoop.GateBoons.RelicTier(boon))) / 100;
            d = d * powerPct / 100;
            return d > 0x7FFFFFFF ? 0x7FFFFFFF : (int)d;
        }

        /// <summary>Psn.Detonate (効果の中から呼ぶ・OnPoisonDetonate は最後に Raise)。</summary>
        static void Detonate(ref St s, ArrayView<int> T)
        {
            int p = s.poison;
            if (p <= 0) return;
            int spent = PoisonCore.Spend(p);
            s.poison = p - spent;
            int before = s.pDet;
            int dmg = Damage(spent, s.pf, before, s.bActive != 0 || s.bStagger != 0, s.emax, 100, s.turn, s.pRel, s.cx.boon, Chal.Active(ref s.chal) ? Chal.DetonateMulTenths(s.chal.bufT) : 0);
            if ((s.pf & FRing) != 0 && s.turn >= 1 && s.turn <= PoisonCore.RingAssassinTurns) Fx.Mark(ref s, Ring);
            if ((s.pf & FSlowBlade) != 0 && before > 0) Fx.Mark(ref s, SlowBlade);
            s.pDet = before + 1;
            Fx.DamageEnemyTag(ref s, dmg, T, 3);
            if ((s.pf & FSlowBlade) != 0)
            {
                if (s.resolving != 0) s.pSlowT = s.turn;
                else if (s.ehp > 0 && VescaFx.CanExec(ref s)) { int line = PoisonCore.SlowBladeKillLine(s.poison, s.eBoss != 0); if (line >= 0 && s.ehp <= line) { if (DiagGpu.Lane0(ref s)) s.dgPoisonDet += s.ehp; s.ehp = 0; Fx.Mark(ref s, SlowBlade); } }
            }
            Fx.Raise(ref s, TDet, dmg);
        }

        /// <summary>〈遅効の毒刃〉の劇症後の処刑 (Turn.cs:1703・攻撃の後に預けた分を通した直後)。</summary>
        public static void SlowBladeExec(ref St s)
        {
            if (s.ehp <= 0 || s.pSlowT != s.turn || !VescaFx.CanExec(ref s)) return;   // 第 4 波: CanExecuteEnemy (〈回帰性真理〉)
            int line = PoisonCore.SlowBladeKillLine(s.poison, s.eBoss != 0);
            if (line >= 0 && s.ehp <= line) { if (DiagGpu.Lane0(ref s)) s.dgPoisonDet += s.ehp; s.ehp = 0; Fx.Mark(ref s, SlowBlade); }
        }

        /// <summary>PoisonCore.ApplyToTerminals (5d): 撃の数 nh・攻撃 / 防御に挿した個数・撃ごとの挿した目の最大 (順は問わない)・配線の時点の毒 p。
        /// 本体の配線と BOT の候補の両方が呼ぶ。 nAll = 撃の数 (o.attackHits.Count・【再起動】の撃を含む = 〈緑染みの小刀〉)・nh = 発動した攻撃の端子 (〈蛇血瓶〉)。</summary>
        public static void Hits5d(int f, int p, int nh, int nAll, int aDice, int bDice, int mx0, int mx1, int mx2,
                                  out int poison, out int heal, out int block, out bool mantle, out bool ignore)
        {
            poison = heal = block = 0; mantle = ignore = false;
            if (f == 0) return;
            if ((f & FKnife) != 0 && nAll > 0) poison += PoisonCore.KnifePoison * (nAll < PoisonCore.KnifeMax ? nAll : PoisonCore.KnifeMax);
            if ((f & FSerpent) != 0 && nh > 0)
            {
                int n = 0;
                for (int h = 0; h < nh; h++) { int mx = h == 0 ? mx0 : h == 1 ? mx1 : mx2; if (n < PoisonCore.SerpentMax && mx >= PoisonCore.SerpentFace) n++; }
                poison += PoisonCore.SerpentPoison * n;
            }
            if ((f & FTaster) != 0 && aDice > 0 && bDice > 0) { poison += PoisonCore.TasterPoison; heal += PoisonCore.TasterHeal; }
            if ((f & FThorn) != 0 && bDice > 0) block += PoisonCore.ThornBlock;
        }

        /// <summary>敵攻撃解決時のライブ毒で〈瘴気の外套〉(毒 8 以上で −25%) を役〈守り〉＋端子軽減へ合成する (CombatManager.EffectiveGuardCutPct)。</summary>
        public static int LiveGuardPct(ref St s, int guardPct, ArrayView<int> T, out bool mantleActive)
        {
            mantleActive = (s.pf & FMantle) != 0 && s.poison >= PoisonCore.MantleNeed;
            if (!mantleActive) return guardPct;
            return FX.RoundEven(FX.Sub(100f, FX.Mul(FX.Sub(100f, (float)guardPct), MantleMul(T))));
        }

        /// <summary>5d の結果を戦闘へ (CombatManager.Terminals.cs:236・249・259 の順: 回復 → 毒 (OnPoisonGain) → 防御無視)。 効果の外から呼ぶ。</summary>
        public static void Wired(ref St s, ArrayView<int> T, int poison, int heal, bool ignore)
        {
            if (heal > 0) Fx.Heal(ref s, heal);
            if (poison > 0) Fx.Fire(ref s, TGain, Add(ref s, poison, T), true, T);
            if (ignore) s.pen += DefenseFormula.IgnoreAll;
        }

        /// <summary>被ダメの役〈守り〉の口 (Turn.cs:813): 〈瘴気の外套〉の 5d が立った時の damageTakenCutPct と、 その (1 − % / 100) のビット。</summary>
        public static int MantleCutPct(ArrayView<int> T, bool roleGuard) => I(T, roleGuard ? P_CutRolePct : P_CutPct);
        public static uint MantleCutBits(ArrayView<int> T, bool roleGuard) => (uint)I(T, roleGuard ? P_CutRoleBits : P_CutBits);
        public static float MantleMul(ArrayView<int> T) => F(T, P_MantleMulBits);
        public static float PoisonDmg(ArrayView<int> T) => F(T, P_DeckPoisonDmgBits);
        // (役〈攻め〉の +0.40 は共有の TI.RoleOutMulBits へまとめた・取りまとめ 1。 P_RoleAtkMulBits は空き)

        /// <summary>BOT の【起爆】・ライブ〈麻痺の吹き矢〉・ライブ〈瘴気の外套〉の見積もり (DeckSums・Terminals.cs:219-245)。 pGain = 5d の毒 (o.poison)。 float は FX (GPU)。</summary>
        public static void Sight(ref St s, ArrayView<int> T, int pGain, int aHits, ref int extraDmg, ref float takenMul, ref int pIgn)
        {
            int f = s.pf;
            bool ring = (f & FRing) != 0 && s.turn <= PoisonCore.RingAssassinTurns && s.pRingT != s.turn;
            bool mag = (f & FMagazine) != 0 && s.pMagT != s.turn;
            bool liveMantle = (f & FMantle) != 0;
            bool liveBlowpipe = (f & FBlowpipe) != 0;
            if (!ring && !mag && !liveMantle && !liveBlowpipe) return;
            int ringAdd = pGain > 0 && (f & FRing) != 0 && s.turn <= PoisonCore.RingAssassinTurns ? PoisonCore.RingBonusPoison : 0;
            int added = pGain + ringAdd;
            int pz = s.poison + added, detN = s.pDet;
            bool downOrStagger = s.bDown != 0 || s.bStagger != 0;
            int dt = Chal.Active(ref s.chal) ? Chal.DetonateMulTenths(s.chal.bufT) : 0;
            if (mag && Fx.TurnN(s.turn, s.pMagN, s.pMagNT) + added >= PoisonCore.MagazineGiven && pz >= PoisonCore.MagazineMinPoison)
            {
                int sp = PoisonCore.Spend(pz);
                extraDmg += Damage(sp, f, detN, downOrStagger, s.emax, 100, s.turn, s.pRel, s.cx.boon, dt);
                takenMul = FX.Mul(takenMul, F(T, P_MagTakenBits));
                pz -= sp; detN++;
            }
            if (liveBlowpipe && pz >= PoisonCore.BlowpipeIgnoreAt) pIgn = 1;
            if (ring && aHits > 0 && pz >= PoisonCore.RingNeed)
            {
                int sp = PoisonCore.Spend(pz);
                extraDmg += Damage(sp, f, detN, downOrStagger, s.emax, 100, s.turn, s.pRel, s.cx.boon, dt);
                takenMul = FX.Mul(takenMul, F(T, P_RingTakenBits));
                pz -= sp;
            }
            if (liveMantle && pz >= PoisonCore.MantleNeed) takenMul = FX.Mul(takenMul, MantleMul(T));
        }

        /// <summary>効果クラスの Execute (PoisonEffects.cs)。 trig は Fx が本物の Triggers で絞ってから渡す。</summary>
        public static void Exec(int code, int trig, ref St s, ArrayView<int> T)
        {
            switch (code)
            {
                case Bangle:                                                                               // 毒固めの腕環 (OnTurnStart)
                {
                    int n = VenomBangle.Per * (s.poison / VenomBangle.Every); if (n > VenomBangle.Max) n = VenomBangle.Max;
                    if (n > 0) s.itemBlock += n;
                    return;
                }
                case Wedge:                                                                                // 毒塗りの楔 (OnTurnEnd)
                    if (s.kBlockDice >= 2 && s.kPreDef > 0) Fx.Raise(ref s, TGain, Add(ref s, PoisonWedge.Poison, T));
                    return;
                case Acid:                                                                                 // 酸の小瓶
                    if (trig == Fx.TWired) { if (s.poison >= AcidVial.Need) s.pen += AcidVial.DefCut; return; }
                    if (s.kPreDef > 0) Fx.Raise(ref s, TGain, Add(ref s, AcidVial.Poison, T));
                    return;
                case Needle:                                                                               // 毒針の指輪 (OnPostDealDamage)
                    if (!Fx.Hit(ref s) || !Fx.OncePerTurn(s.turn, ref s.pNeedleT)) return;
                    Fx.Raise(ref s, TGain, Add(ref s, s.poison > 0 ? NeedleRing.PoisonIfPoisoned : NeedleRing.Poison, T));
                    return;
                case Leaf:                                                                                 // 腐葉土の袋
                    if (trig == Fx.TTurnStart)
                    {
                        if (s.poison < LeafMoldBag.Line) Fx.Raise(ref s, TGain, Add(ref s, LeafMoldBag.Poison, T));
                        else s.pLeafT = s.turn;
                        return;
                    }
                    if (s.turn > 0 && s.pLeafT == s.turn) s.atkBonus += LeafMoldBag.Atk;                    // OnPostRoll: AddPlayerAttackOrDiceBonus (FlatAttackMul 1 は起動時に確かめた)
                    return;
                case Censer:                                                                               // 主を看取る香炉
                    if (trig == Fx.TBattleStart) { s.pCenser = 0; return; }
                    if (trig == Fx.TPostRoll)
                    {
                        float pct = FX.Mul((float)s.pCenser, LongCenser.PctPer);
                        if (pct > LongCenser.MaxPct) pct = LongCenser.MaxPct;
                        if (pct > 0f) s.outPool = FX.Add(s.outPool, pct);
                        return;
                    }
                    if (FX.Mul((float)s.pCenser, LongCenser.PctPer) < LongCenser.MaxPct) s.pCenser++;     // OnPoisonTick / OnPoisonDetonate
                    return;
                case Spray: s.pSpray = 1; return;                                                          // 廃庭の霧吹き【規則】
                case Herb:                                                                                 // 毒草摘みの杖 (OnBattleStart・歩数は Loadout.Steps)
                {
                    int n = s.steps < HerbStaff.Max ? s.steps : HerbStaff.Max;
                    if (n > 0) { Fx.Mark(ref s, Herb); Fx.Raise(ref s, TGain, Add(ref s, n, T)); }
                    return;
                }
                case Stitch:                                                                               // 口縫いの毒糸 (OnPostRoll・第 3 波: 大技のターンの −20%・ダウン中は除く)
                    if (s.poison >= StitchThread.FlatNeed) s.eAtkRed += StitchThread.FlatCut;
                    if (s.poison >= StitchThread.HeavyNeed && s.bActive == 0 && BossFx.IsHeavy(ref s, T, s.bEb, s.turn)) { s.atkCut = FX.Add(s.atkCut, StitchThread.HeavyCut); Fx.Mark(ref s, Stitch); }
                    return;
                case Jar:                                                                                  // 瘴気溜まりの壺 (OnPoisonTick)
                    if (s.pDecayTick > 0 && s.poison >= 1) Fx.Raise(ref s, TGain, Add(ref s, MiasmaJar.Poison, T));
                    return;
                case Thorn:                                                                                // 毒棘の小盾 (OnTurnEnd・ブロック +6 は 5d)
                {
                    if (s.kPreDef <= 0) return;
                    int blocked = s.blockTurn < s.kEnemyAtk ? s.blockTurn : s.kEnemyAtk;
                    int n = blocked / ThornBuckler.Every; if (n > ThornBuckler.Max) n = ThornBuckler.Max;
                    if (n > 0) Fx.Raise(ref s, TGain, Add(ref s, n, T));
                    return;
                }
                case Ring:                                                                                 // 蓋付きの毒指輪
                    if (trig == Fx.TBattleStart) { s.pRingEarly = 1; return; }
                    if (trig == Fx.TPreRecv) { if (s.isWon == 0 && s.finalDmg > 0 && s.pRingT == s.turn) s.finalDmg = (int)((long)s.finalDmg * (100 + HollowPoisonRing.TakenBonusPct) / 100); return; }
                    if (s.turn > PoisonCore.RingAssassinTurns || !Fx.Hit(ref s) || s.poison < PoisonCore.RingNeed || !Fx.OncePerTurn(s.turn, ref s.pRingT)) return;
                    Detonate(ref s, T);
                    return;
                case Paralysis:                                                                            // 水揚げの麻痺瓶 (OnPreRoll / OnTurnEnd)
                    if (trig == Fx.TPreRoll) { int c = s.poison / ItemSystem.PassiveSkills.Effects.Paralysis.Every; s.eAtkRed += c < ItemSystem.PassiveSkills.Effects.Paralysis.MaxCut ? c : ItemSystem.PassiveSkills.Effects.Paralysis.MaxCut; return; }
                    if (s.kPreDef > 0 && s.kHpLoss <= 0) Fx.Raise(ref s, TGain, Add(ref s, ItemSystem.PassiveSkills.Effects.Paralysis.Poison, T));
                    return;
                case Rot:                                                                                  // 腐し刃
                    if (trig == Fx.TWired)
                    {
                        float p = FX.Mul((float)s.poison, RotBlade.PctPer);
                        if (p > RotBlade.MaxPct) p = RotBlade.MaxPct;
                        if (p > 0f) s.outPool = FX.Add(s.outPool, p);
                        return;
                    }
                    if (Fx.Hit(ref s)) Fx.Raise(ref s, TGain, Add(ref s, RotBlade.Poison, T));
                    return;
                case Moss: s.pKeep = RotMossBall.KeepPct; return;                                         // 腐れ沼の苔玉【規則】
                case Blowpipe:                                                                             // 麻痺の吹き矢 (OnWired・配線後の毒で判定)
                    s.pen += s.poison / ItemSystem.PassiveSkills.Effects.Blowpipe.Every;
                    if (s.poison >= PoisonCore.BlowpipeIgnoreAt) { s.pen += DefenseFormula.IgnoreAll; if (s.enemyDef > 0 && s.kHits > 0) Fx.Mark(ref s, Blowpipe); }
                    return;
                case Magazine:                                                                             // 劇毒の火薬庫
                    if (trig == Fx.TPreRecv) { if (s.isWon == 0 && s.finalDmg > 0 && s.pMagT == s.turn) s.finalDmg = (int)((long)s.finalDmg * (100 + PoisonMagazine.TakenBonusPct) / 100); return; }
                    Fx.AddTurnN(s.turn, ref s.pMagN, ref s.pMagNT, s.kwAmount);
                    if (s.turn >= 1 && Fx.TurnN(s.turn, s.pMagN, s.pMagNT) >= PoisonCore.MagazineGiven && s.poison >= PoisonCore.MagazineMinPoison && Fx.OncePerTurn(s.turn, ref s.pMagT))
                        Detonate(ref s, T);
                    return;
                case SlowBlade:                                                                            // 遅効の毒刃 (OnPostDealDamage・起爆の +30% と処刑は旗)
                    if (Fx.Hit(ref s)) Fx.Raise(ref s, TGain, Add(ref s, SlowPoisonBlade.Poison, T));
                    return;
                case Mantle:                                                                               // 瘴気の外套 (OnBattleStart / OnTurnEnd・解決の外なので HP を直に減らす)
                {
                    if (trig == Fx.TBattleStart) return;
                    int p = s.poison;
                    if (p < PoisonCore.MantleEchoNeed) return;
                    Fx.DamageEnemyTag(ref s, Damage(PoisonCore.Spend(p), s.pf, s.pDet, s.bActive != 0 || s.bStagger != 0, s.emax, PoisonCore.MantleEchoPct, s.turn, s.pRel, s.cx.boon, Chal.Active(ref s.chal) ? Chal.DetonateMulTenths(s.chal.bufT) : 0), T, 3);   // [parity 2026-12-12] 門の毒の遺物 (+20〜85%) も掛ける (PoisonCore.Damage は run.gateBoon を読む)
                    return;
                }
                case Keeper: s.pDouble = 1; return;                                                          // 毒溜まりの主
                case Crown: s.pCrown = 1; return;                                                          // 腐蝕の王冠【規則】
                case Oil:                                                                                  // 骨溶かしの黒油 (OnBattleStart の旗・第 3 波: OnBossDown で毒 +8・混乱ゲージにひびは無い = 印はいつも 0)
                    if (trig == Fx.TBattleStart) { s.pDownDouble = 1; return; }
                    Fx.Raise(ref s, TGain, Add(ref s, PoisonCore.OilDownPoison, T));
                    return;
            }
        }
    }
}
