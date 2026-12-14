// 段取り 4a: 秘宝の土台 (CPU と GPU の両方で使う)。
//   ・品の番号: 軸ごとに番号の帯を固定で割り当てる (下の Band)。 番号 = その軸のファイル (Axes/Ax*.cs) の const。 0 = 空き。
//   ・持ち物: St.fx0..7 (1 枠 16 bit × 32 枠・所持の順 = 本物の FireTrigger の順) と St.own0..7 (番号のビット 512)。 取りまとめ 2 で 8 枠 → 32 枠・番号 256 → 512。
//   ・出来事の配り方: Fx.Fire が明示の積み上げ (枠 4 段) で深さ優先に回す (D3・再帰しない)。 効果の中の Raise は「効果の最後に 1 回」へ並べ替えて
//     s.rqTrig に積む (並べ替えて結果が変わらないことは各軸のファイルに書く)。
//   ・見張り: 移した品は ItemReg.Ported に載せた物だけ。 載っていない品を持たせると ItemReg.Check が起動時に止める。
using System;
using System.Collections.Generic;
using ILGPU;
using PST = ItemSystem.PassiveSkills.PassiveSkillTrigger;

namespace GpuSim
{
    /// <summary>軸ごとの品の番号の帯 (並列で移す時にぶつからないよう先に決めておく・PORTING.md の登録の表)。</summary>
    public static class Band
    {
        // 取りまとめ 2: 品の総数 (items.json の Passive 229 + Weapon 13 = 242) と軸ごとの数 (山札 19・金 12・汎用 33) が旧い帯 (256 まで・山札 16・金 8・汎用 24) に
        //   入らないので、 移していない帯を後ろへずらして End = 512 にした。 移した 6 軸の帯 (1〜191) は動かさない
        public const int Bleed = 1, Crit = 32, Poison = 64, Heat = 96, Charge = 128, Shield = 160, Deck = 192, Role = 224, Gold = 256, General = 288, Weapon = 352, End = 512;
    }

    public partial struct St
    {
        public ulong fx0, fx1, fx2, fx3, fx4, fx5, fx6, fx7;   // 持ち物の効果の並び (16 bit × 32 枠 = Fx.MaxItems・所持の順・Fx.Slot で読む)
        public int nfx, fxOver, fxSig;         // 持ち物の数・入れ物を超えた (Write が勝ちの欄を −1 にして Gpu.Run が止める)・並びの署名 (Snap 17)
        public ulong own0, own1, own2, own3, own4, own5, own6, own7;   // 持っている品の番号のビット (512・旗の品も)
        public int lsLo, lsHi;                 // 持ち物のどれかが聞く出来事のビット (本物の Triggers の表の OR・戦闘の始めに 1 回 = Fx.Listen)
        // 出来事の積み上げ (Fx.FireCore): 待たせている親の枠 (出来事・量・まだ回していない聞く枠のビット)。 いま配っている枠は FireCore がレジスタに持つ (f3* は空き)
        public int f0t, f0a, f0n, f1t, f1a, f1n, f2t, f2a, f2n, f3t, f3a, f3n;
        public int warp;                       // 1 = 1 戦闘を 1 ワープ (32 本) で回すカーネル (KernelSuper・KernelSuperTerm)。 FireCore が聞く枠を 32 本で手分けして探す。 0 = 1 本 = 1 戦闘 (Kernel)
        public int kwAmount;                   // いま配っている出来事の量 (Kw.EventAmount)
        public int rqTrig, rqAmt;              // 効果が最後に起こす出来事 (−1 = なし)
        public int rq2Trig, rq2Amt, rq3Trig, rq3Amt;   // rq3 = まとめ 3 (効果自身の出来事の後に、 満ちた混乱の OnHeavyCanceled と OnBossDown が続く時・〈紅の搾り具〉)            // 第 3 波: 効果の 2 つ目の出来事 (ボスの混乱が効果の中で満ちた OnBossDown・rqTrig の後に配る・−1 = なし)
        // 品が読み書きする戦闘の欄 (CombatContext のうち秘宝が書く物・軸をまたいで共有する物)
        public int resolving;                  // kw.resolving: ターンの解決中 (敵へのダメージは預かる)
        public int pend;                       // kw.pendingEnemyDmg
        public int itemBlock;                  // itemBlockBonus [perTurn]
        public int firstHitBonus;              // firstHitAttackBonus [perTurn]
        public int pen;                        // playerArmorPen の品の分 [perTurn]
        public float atkCut;                   // enemyAtkCutPct [perTurn]
        public int healBlocked;                // healBlocked [perTurn・狂暴化]
        public int hitIdx, hitCount, isWon, finalDmg, hitFinal;   // 撃ごとの欄 (hitIndex・hitCount・playerWonRoll・finalDamage・hitFinalDamagePct)
        public int blockTurn;                  // blockSumThisTurn [perTurn]
        public int kEnemyAtk, kPreDef, kHpLoss; // MutualKeys.EnemyAtk / EnemyAtkPreDefense / HpLossFromEnemy (persistent・毎ターン書き直す)
        // 取りまとめ 1 (第 1 波の毒・シールド・充電): 2 軸以上が書く・読む CombatContext の欄は、 本物の 1 つの欄に GPU も 1 つの欄 (PORTING §5 の表)
        public int kAtkDice, kBlockDice, kChargeDice, kHits, kAtkCards;   // MutualKeys.AttackDiceCount / BlockDiceCount / ChargeDiceCount・attackHits.Count・attackCardCount (配線で書き直す)
        public int atkBonus;                   // mutualAttackBonus [perTurn] (AddPlayerAttackOrDiceBonus・撃ごとに乗る・BOT の FillReadOut の atkFlat)
        public int eAtkRed;                    // mutualEnemyAttackReduction [perTurn] (予告の直後に引く・Turn.cs:635)
        public float outPool;                  // outgoingDamageMultiplier [perTurn・Phase B で 1f] (AddOutgoingPct・役〈攻め〉+0.40)
        public int finalPct;                   // finalDamagePct [persistent] (Kw.ApplyFinalDamage・主攻撃以外の HP の口 = HpLossDiag.Lose も掛ける)
        public int hitIgnoreDef;               // hitIgnoreDefense [撃ごと] (〈破城斧〉)
        public int flatCut;                    // playerFlatDamageReduction [perTurn] (被ダメの固定減算・Damage.cs:296)
        public int steps;                      // run.stepsSinceBattle (戦闘の前の歩数・Loadout.Steps) [persistent]
        // 第 2 波 (会心): 2 軸以上が書く・読みうる CombatContext の欄
        public int defAdd;                     // playerDefense − playerDefenseBase [perTurn・Phase B で 0] (OnPostRoll で足す・予告の前にプレイヤーの防御として敵の攻撃に掛かる・〈斬り重ねの鞘〉)
        public int kAtkMax;                    // MutualKeys.AttackDiceMax (攻撃の端子に挿した目の最大・配線で書き直す・Turn.cs:849・〈鷹匠の革手袋〉)
        // 第 3 波 (役): 2 軸以上が書く CombatContext の欄
        public int nbBlock;                    // nextTurnBuffs の roleBlockNext (YachtRoleEffects.BlockNextKey・次のターンの品のブロック +N = BeginNewTurn の Phase B で itemBlock の初めの値)。 役〈曇りの合わせ鏡〉〈負け越しの賽〉〈小口の錠前〉・汎用〈構え崩しの鉄杭〉
        // 第 3 波 (汎用): 2 軸以上が読む CombatContext の欄
        public int hitForceCrit;               // forceCritThisHit [撃ごと] (〈無銘の剣舞譜〉の確定会心・AxCrit.Roll が乱数を引いた後に会心にする)
        public int ctxHp, ctxHpOn;             // ctx.playerCurrentHP が CombatManager の HP (St.php) と違う間の値 (〈無銘の剣舞譜〉の回復・Fx.CtxHp・敵の攻撃の後と HealPlayer で戻る)
        // 第 3 波 (武器): 本体の能力値 (武器で決まる・戦闘の始めに AxWeapon.Equip が書く・武器なしは表の既定) と、 2 軸以上が書きうる CombatContext の欄
        public int nd, atkPow, defW, penBase;  // 振る出目の数 / playerAttackPower / 武器の防御 (playerDefenseBase − 土台) / playerArmorPenBase [persistent]
        public float critBase;                 // playerCritBaseRate (武器の会心率) [persistent]
        public float dicePct;                  // attackDicePct [perTurn・Phase B で 0] (ctx.AddAttackDicePct・〈間合〉・items.json の stats atkDicePct)
        public int penNegate;                  // enemyArmorPenNegate [perTurn・Phase B で 0] (〈間合〉・敵の貫通を打ち消す・Mechanics.cs:122)
        public int ehpCtx;                     // ctx.enemyCurrentHP の見え方: 本物は敵の OnTurnStart の後 (SyncHPFromContext・Turn.cs:486) から撃の後 (:1313) まで写さない
                                               //   (解決中の爆発などは手元の enemyHP だけを減らす)。 撃の輪の中で ctx の HP を読む品 (〈処刑〉の上乗せ) はこれを読む
        public uint fired, fired1, fired2, fired3, fired4, fired5, fired6, fired7, fired8, fired9, fired10, fired11, fired12, fired13, fired14, fired15;   // [診断] この戦闘で状態を動かした品 (番号のビット 512・Fx.Mark・突き合わせの網羅を数えるだけ)
        public FxTrig tm;                      // [速さ] 出来事 trig (0..47) ごとの聞く枠 (0..63) のビットマスク (Fx.Listen で 1 回だけ作り、 FireCore の WarpOr・T 読み・Slot 探索を省く)
    }

    public struct FxTrig
    {
        public ulong m0, m1, m2, m3, m4, m5, m6, m7, m8, m9, m10, m11, m12, m13, m14, m15;
        public ulong m16, m17, m18, m19, m20, m21, m22, m23, m24, m25, m26, m27, m28, m29, m30, m31;
        public ulong m32, m33, m34, m35, m36, m37, m38, m39, m40, m41, m42, m43, m44, m45, m46, m47;
    }

    /// <summary>移した品の表 (CPU)。 番号 → 品の id。 見張りと持ち物の組み立て。</summary>
    public static class ItemReg
    {
        public static readonly string[] Id = new string[Band.End];
        public static readonly Dictionary<string, int> Code = new Dictionary<string, int>();
        /// <summary>突き合わせで持たせる品の番号 (軸を選んだ時の候補)。</summary>
        public static readonly List<int> Pool = new List<int>();

        public static void Add(int code, string id)
        {
            if (code <= 0 || code >= Band.End) throw new Exception("品の番号が帯の外: " + code);
            if (Id[code] != null) throw new Exception("品の番号が重なった: " + code + " " + Id[code] + " / " + id);
            if (Code.ContainsKey(id)) throw new Exception("品が 2 度登録された: " + id);
            Id[code] = id; Code[id] = code;
        }

        public static void AddPool(int[] it, int code) { it[TI.I_Pool + it[TI.I_PoolCount]] = code; it[TI.I_PoolCount]++; Pool.Add(code); }

        /// <summary>見張り: 移していない品が 1 つでもあれば止める (黙って違う結果を出さない)。</summary>
        public static void Check(IEnumerable<string> owned)
        {
            foreach (var id in owned)
                if (!Code.ContainsKey(id)) throw new Exception("GPU に移していない秘宝を持っている: " + id + " (PORTING.md の手順で移してから使う)");
        }
    }

    /// <summary>突き合わせの持ち物の組 (戦闘の番号 → 品 1〜3 個・偏りなく・順番も)。 CPU と GPU が同じ式 (Make と Ids は同じ形で 2 つ書いた)。
    /// 混ぜた組 (I_Mode 2・取りまとめ 1): 軸ごと (I_Mix の 4 区間 = 出血・毒・充電・シールド) に 0〜2 個を偏りなく選び、 全部 (8 品まで) の並びを切り混ぜる。</summary>
    public static class Loadout
    {
        const ulong Salt = 0x4C4F41444F55545FUL;
        public const int MixAxes = 9, MixMaxPer = 3, WideMin = 2;   // 第 4 波: 9 = 軸の数の上限 (山札は端子の流れ (AxTerm.Mode ≠ 0) の時だけ入る・実際の数は T の MixAxN)。   // まとめ 3: 帯の順 8 軸 (出血・会心・毒・臨界・充電・シールド・役・汎用)。 mixw = 8 軸 × 2〜(2 + WidePer) 個 (入れ物 32 の後ろの枠まで通す)
        /// <summary>mixw の軸ごとの上乗せの幅 (軸の数 × (WideMin + WidePer) が入れ物に入る最大・8 軸 = 2)。</summary>
        public static int WidePerOf(int axes) => 32 / axes - WideMin;   // [F-cmb] 32 = 広げる前の入れ物 (mixw の組を変えない)
        /// <summary>I_Mix の中の位置: [0..軸) 軸の候補の先頭・[MixCnt..] 数・[MixKitN..] 溜める組の数・[MixKit..] 溜める組 (軸ごとに MixKitMax 枠)。 全部で MixSize。</summary>
        public const int MixCnt = MixAxes, MixKitN = 2 * MixAxes, MixKit = 3 * MixAxes, MixKitMax = 5, MixAxN = MixKit + MixAxes * MixKitMax, MixSize = MixAxN + 1;

        /// <summary>戦闘 c の持ち物を St に入れる。 持たせ方 (T の I_Mode): 0 = 持たない / 1 = 候補から 1〜3 個 (偏りなく・順も) /
        /// 2 = 決まった組 (I_Kit・出血を溜める組) を先に持ち、 残りの候補から 1〜3 個。 同じ品は 2 度持たない (本物も同じ品の効果は 1 回だけ)。</summary>
        public static void Make(int c, ArrayView<int> T, ref St s)
        {
            s.fx0 = s.fx1 = s.fx2 = s.fx3 = s.fx4 = s.fx5 = s.fx6 = s.fx7 = 0; s.nfx = 0; s.fxOver = 0; s.fxSig = 0;
            s.own0 = s.own1 = s.own2 = s.own3 = s.own4 = s.own5 = s.own6 = s.own7 = 0;
            s.steps = Steps(c);
            int ib = T[TI.ItemBase];
            int p = T[ib + TI.I_PoolCount];
            if (T[ib + TI.I_Mode] == 0 || p <= 0) return;
            int md = T[ib + TI.I_Mode];
            if (md >= 2)
            {
                // 並びは St の枠に直に積んでから切り混ぜる (own のビットは並べ替えで変わらない)
                ulong hm = SimKernel.Mix(Salt ^ 0x4D4958UL, (ulong)(long)c);
                int axN = T[ib + TI.I_Mix + MixAxN];
                int ka = md == 3 ? (int)(SimKernel.Mix(hm, 50UL) % (ulong)axN) : -1, per = md == 3 ? 1 : md == 4 ? WidePerOf(axN) : MixMaxPer, lo0 = md == 4 ? WideMin : 0;   // mixw (md 4): 軸ごとに 3〜(3 + WidePer) 個
                if (ka >= 0) for (int k = 0; k < T[ib + TI.I_Mix + MixKitN + ka]; k++) Push(ref s, T[ib + TI.I_Mix + MixKit + ka * MixKitMax + k]);
                for (int a2 = 0; a2 < axN; a2++)
                {
                    int a = ka >= 0 ? (ka + a2) % axN : a2;   // mix+: 溜める組の軸から 1〜2 個 → ほかの軸を順に 0〜1 個
                    int st = T[ib + TI.I_Mix + a], cnt = T[ib + TI.I_Mix + MixCnt + a];
                    int want = cnt <= 0 ? 0 : a == ka ? 1 + (int)(SimKernel.Mix(hm, 60UL) % 2UL) : lo0 + (int)(SimKernel.Mix(hm, (ulong)(100 + a)) % (ulong)(per + 1)), pk = 0, s0 = a == ka ? 0 : s.nfx;
                    for (int j = 0; j < 64 && pk < want; j++)
                    {
                        int x = T[ib + TI.I_Pool + st + (int)(SimKernel.Mix(hm, (ulong)(200 + a * 64 + j)) % (ulong)cnt)];
                        bool dup = false;
                        for (int q = s0; q < s.nfx; q++) if (Fx.Slot(ref s, q) == x) dup = true;
                        if (dup) continue;
                        Push(ref s, x); pk++;
                    }
                }
                for (int k = s.nfx - 1; k > 0; k--)
                {
                    int j = (int)(SimKernel.Mix(hm, (ulong)(1000 + k)) % (ulong)(k + 1));
                    int xa = Fx.Slot(ref s, k), xb = Fx.Slot(ref s, j);
                    SetSlot(ref s, k, xb); SetSlot(ref s, j, xa);
                }
                Sign(ref s);
                return;
            }
            for (int k = 0; k < T[ib + TI.I_KitCount]; k++) Push(ref s, T[ib + TI.I_Kit + k]);
            ulong h = SimKernel.Mix(Salt, (ulong)(long)c);
            int n = 1 + (int)(h % 3UL), got = 0;
            for (int j = 0; j < 64 && got < n; j++)
            {
                int x = T[ib + TI.I_Pool + (int)(SimKernel.Mix(h, (ulong)(long)j + 1UL) % (ulong)p)];
                if (Fx.Owns(ref s, x)) continue;
                Push(ref s, x); got++;
            }
            Sign(ref s);
        }

        /// <summary>戦闘 c の前の歩数 (run.stepsSinceBattle・0〜20)。 本物の側は RefHarness が同じ値を入れる (〈毒草摘みの杖〉〈聖路の白靴〉を通すため)。</summary>
        public static int Steps(int c) => (int)(SimKernel.Mix(Salt ^ 0x5354455053UL, (ulong)(long)c) % 21UL);

        /// <summary>持ち物を 1 つ足す。 入れ物 (Fx.MaxItems) を超えたら入れずに fxOver を立てる (GPU は止められないので、 書き出しの勝ちの欄 −1 で Gpu.Run が止める)。</summary>
        internal static void SetOwn(ref St s, int x)
        {
            if (x <= 0 || x >= Band.End) return;
            ulong b = 1UL << (x & 63);
            switch (x >> 6)
            {
                case 0: s.own0 |= b; break; case 1: s.own1 |= b; break; case 2: s.own2 |= b; break; case 3: s.own3 |= b; break;
                case 4: s.own4 |= b; break; case 5: s.own5 |= b; break; case 6: s.own6 |= b; break; default: s.own7 |= b; break;
            }
        }

        internal static void Push(ref St s, int x)
        {
            if (s.nfx >= Fx.MaxItems || x <= 0 || x >= Band.End) { s.fxOver = 1; return; }
            SetSlot(ref s, s.nfx, x); s.nfx++;
            SetOwn(ref s, x);
        }

        internal static void SetSlot(ref St s, int k, int x)
        {
            int sh = 16 * (k & 3); ulong m = ~(0xFFFFUL << sh), v = (ulong)(uint)x << sh;
            switch (k >> 2)
            {
                case 0: s.fx0 = (s.fx0 & m) | v; break; case 1: s.fx1 = (s.fx1 & m) | v; break; case 2: s.fx2 = (s.fx2 & m) | v; break; case 3: s.fx3 = (s.fx3 & m) | v; break;
                case 4: s.fx4 = (s.fx4 & m) | v; break; case 5: s.fx5 = (s.fx5 & m) | v; break; case 6: s.fx6 = (s.fx6 & m) | v; break; case 7: s.fx7 = (s.fx7 & m) | v; break;
                case 8: s.fx8 = (s.fx8 & m) | v; break; case 9: s.fx9 = (s.fx9 & m) | v; break; case 10: s.fx10 = (s.fx10 & m) | v; break; case 11: s.fx11 = (s.fx11 & m) | v; break;   // [F-cmb] 64 枠
                case 12: s.fx12 = (s.fx12 & m) | v; break; case 13: s.fx13 = (s.fx13 & m) | v; break; case 14: s.fx14 = (s.fx14 & m) | v; break; default: s.fx15 = (s.fx15 & m) | v; break;   // [F-cmb]
            }
        }

        internal static void Sign(ref St s) { int h = s.nfx; for (int k = 0; k < s.nfx; k++) h = h * 31 + Fx.Slot(ref s, k); s.fxSig = h; }
        /// <summary>CPU: 持ち物の並びの署名 (Snap 17・GPU の Sign と同じ式)。</summary>
        public static int SignOf(List<int> codes) { int h = codes.Count; foreach (int x in codes) h = h * 31 + x; return h; }

        /// <summary>CPU 側の写し (同じ式・ArrayView を CPU で作らないため)。 戦闘 c の持ち物を品の id の並びで返す (本物の run.ownedPassiveItems に入れる)。
        /// GPU 側の持ち物は St.fx を毎ターンの記録に載せるので、 食い違えば突き合わせが「持ち物の並び」で止まる。</summary>
        public static List<string> Ids(int c, int[] T)
        {
            var got = new List<int>();
            int ib = T[TI.ItemBase], p = T[ib + TI.I_PoolCount];
            int md = T[ib + TI.I_Mode];
            if (md >= 2 && p > 0)
            {
                ulong hm = SimKernel.Mix(Salt ^ 0x4D4958UL, (ulong)(long)c);
                int axN = T[ib + TI.I_Mix + MixAxN];
                int ka = md == 3 ? (int)(SimKernel.Mix(hm, 50UL) % (ulong)axN) : -1, per = md == 3 ? 1 : md == 4 ? WidePerOf(axN) : MixMaxPer, lo0 = md == 4 ? WideMin : 0;   // mixw (md 4): 軸ごとに 3〜(3 + WidePer) 個
                if (ka >= 0) for (int k = 0; k < T[ib + TI.I_Mix + MixKitN + ka]; k++) got.Add(T[ib + TI.I_Mix + MixKit + ka * MixKitMax + k]);
                for (int a2 = 0; a2 < axN; a2++)
                {
                    int a = ka >= 0 ? (ka + a2) % axN : a2;   // GPU の Make と同じ形
                    int st = T[ib + TI.I_Mix + a], cnt = T[ib + TI.I_Mix + MixCnt + a];
                    int want = cnt <= 0 ? 0 : a == ka ? 1 + (int)(SimKernel.Mix(hm, 60UL) % 2UL) : lo0 + (int)(SimKernel.Mix(hm, (ulong)(100 + a)) % (ulong)(per + 1)), have = 0, s0 = a == ka ? 0 : got.Count;
                    for (int j = 0; j < 64 && have < want; j++)
                    {
                        int x = T[ib + TI.I_Pool + st + (int)(SimKernel.Mix(hm, (ulong)(200 + a * 64 + j)) % (ulong)cnt)];
                        if (got.IndexOf(x, s0) >= 0) continue;
                        got.Add(x); have++;
                    }
                }
                for (int k = got.Count - 1; k > 0; k--)
                {
                    int j = (int)(SimKernel.Mix(hm, (ulong)(1000 + k)) % (ulong)(k + 1));
                    int xa = got[k]; got[k] = got[j]; got[j] = xa;
                }
            }
            else if (T[ib + TI.I_Mode] != 0 && p > 0)
            {
                for (int k = 0; k < T[ib + TI.I_KitCount]; k++) got.Add(T[ib + TI.I_Kit + k]);
                ulong h = SimKernel.Mix(Salt, (ulong)(long)c);
                int n = 1 + (int)(h % 3UL), added = 0;
                for (int j = 0; j < 64 && added < n; j++)
                {
                    int x = T[ib + TI.I_Pool + (int)(SimKernel.Mix(h, (ulong)(long)j + 1UL) % (ulong)p)];
                    if (got.Contains(x)) continue;
                    got.Add(x); added++;
                }
            }
            if (got.Count > Fx.MaxItems) throw new Exception("持ち物が St.fx の " + Fx.MaxItems + " 枠を超えた: " + got.Count + " 品 (Fx.MaxItems と St.fx0..7 を広げてから使う)");
            var l = new List<string>();
            foreach (int x in got) l.Add(ItemReg.Id[x]);
            return l;
        }
    }

    /// <summary>出来事を配る (FireTrigger / RaiseKeyword の写し・GPU)。 枠の順 = 所持の順。 効果が起こす出来事は積み上げて深さ優先。</summary>
    public static class Fx
    {
        /// <summary>持ち物の入れ物の大きさ (St.fx0..7 = 16 bit × 32)・網羅の印の語の数 (番号 512 ÷ 32)。 ゲームに所持の上限は無い (作りの都合の数・超えたら止まる)。</summary>
        public const int MaxItems = 64 /* [F-cmb] 32 → 64 */, MaxTrigs = 48, FiredWords = Band.End / 32;

        public static bool Owns(ref St s, int code)
        {
            ulong w = OwnWord(ref s, code >> 6);
            return ((w >> (code & 63)) & 1) != 0;
        }
        static ulong OwnWord(ref St s, int i)
        {
            switch (i)
            {
                case 0: return s.own0; case 1: return s.own1; case 2: return s.own2; case 3: return s.own3;
                case 4: return s.own4; case 5: return s.own5; case 6: return s.own6; default: return s.own7;
            }
        }

        /// <summary>所持の順で k 番目の品の番号。</summary>
        public static int Slot(ref St s, int k)
        {
            ulong w;
            switch (k >> 2)
            {
                case 0: w = s.fx0; break; case 1: w = s.fx1; break; case 2: w = s.fx2; break; case 3: w = s.fx3; break;
                case 4: w = s.fx4; break; case 5: w = s.fx5; break; case 6: w = s.fx6; break; case 7: w = s.fx7; break;
                case 8: w = s.fx8; break; case 9: w = s.fx9; break; case 10: w = s.fx10; break; case 11: w = s.fx11; break;
                case 12: w = s.fx12; break; case 13: w = s.fx13; break; case 14: w = s.fx14; break; default: w = s.fx15; break;
            }
            return (int)((w >> (16 * (k & 3))) & 0xFFFF);
        }

        static ulong GetTrigMask(ref FxTrig tm, int trig)
        {
            switch (trig)
            {
                case 0: return tm.m0; case 1: return tm.m1; case 2: return tm.m2; case 3: return tm.m3;
                case 4: return tm.m4; case 5: return tm.m5; case 6: return tm.m6; case 7: return tm.m7;
                case 8: return tm.m8; case 9: return tm.m9; case 10: return tm.m10; case 11: return tm.m11;
                case 12: return tm.m12; case 13: return tm.m13; case 14: return tm.m14; case 15: return tm.m15;
                case 16: return tm.m16; case 17: return tm.m17; case 18: return tm.m18; case 19: return tm.m19;
                case 20: return tm.m20; case 21: return tm.m21; case 22: return tm.m22; case 23: return tm.m23;
                case 24: return tm.m24; case 25: return tm.m25; case 26: return tm.m26; case 27: return tm.m27;
                case 28: return tm.m28; case 29: return tm.m29; case 30: return tm.m30; case 31: return tm.m31;
                case 32: return tm.m32; case 33: return tm.m33; case 34: return tm.m34; case 35: return tm.m35;
                case 36: return tm.m36; case 37: return tm.m37; case 38: return tm.m38; case 39: return tm.m39;
                case 40: return tm.m40; case 41: return tm.m41; case 42: return tm.m42; case 43: return tm.m43;
                case 44: return tm.m44; case 45: return tm.m45; case 46: return tm.m46; case 47: return tm.m47;
                default: return 0;
            }
        }

        static void OrTrigMask(ref FxTrig tm, int trig, ulong bit)
        {
            switch (trig)
            {
                case 0: tm.m0 |= bit; break; case 1: tm.m1 |= bit; break; case 2: tm.m2 |= bit; break; case 3: tm.m3 |= bit; break;
                case 4: tm.m4 |= bit; break; case 5: tm.m5 |= bit; break; case 6: tm.m6 |= bit; break; case 7: tm.m7 |= bit; break;
                case 8: tm.m8 |= bit; break; case 9: tm.m9 |= bit; break; case 10: tm.m10 |= bit; break; case 11: tm.m11 |= bit; break;
                case 12: tm.m12 |= bit; break; case 13: tm.m13 |= bit; break; case 14: tm.m14 |= bit; break; case 15: tm.m15 |= bit; break;
                case 16: tm.m16 |= bit; break; case 17: tm.m17 |= bit; break; case 18: tm.m18 |= bit; break; case 19: tm.m19 |= bit; break;
                case 20: tm.m20 |= bit; break; case 21: tm.m21 |= bit; break; case 22: tm.m22 |= bit; break; case 23: tm.m23 |= bit; break;
                case 24: tm.m24 |= bit; break; case 25: tm.m25 |= bit; break; case 26: tm.m26 |= bit; break; case 27: tm.m27 |= bit; break;
                case 28: tm.m28 |= bit; break; case 29: tm.m29 |= bit; break; case 30: tm.m30 |= bit; break; case 31: tm.m31 |= bit; break;
                case 32: tm.m32 |= bit; break; case 33: tm.m33 |= bit; break; case 34: tm.m34 |= bit; break; case 35: tm.m35 |= bit; break;
                case 36: tm.m36 |= bit; break; case 37: tm.m37 |= bit; break; case 38: tm.m38 |= bit; break; case 39: tm.m39 |= bit; break;
                case 40: tm.m40 |= bit; break; case 41: tm.m41 |= bit; break; case 42: tm.m42 |= bit; break; case 43: tm.m43 |= bit; break;
                case 44: tm.m44 |= bit; break; case 45: tm.m45 |= bit; break; case 46: tm.m46 |= bit; break; case 47: tm.m47 |= bit; break;
            }
        }

        static void ClearTrigMasks(ref FxTrig tm)
        {
            tm.m0 = 0; tm.m1 = 0; tm.m2 = 0; tm.m3 = 0; tm.m4 = 0; tm.m5 = 0; tm.m6 = 0; tm.m7 = 0;
            tm.m8 = 0; tm.m9 = 0; tm.m10 = 0; tm.m11 = 0; tm.m12 = 0; tm.m13 = 0; tm.m14 = 0; tm.m15 = 0;
            tm.m16 = 0; tm.m17 = 0; tm.m18 = 0; tm.m19 = 0; tm.m20 = 0; tm.m21 = 0; tm.m22 = 0; tm.m23 = 0;
            tm.m24 = 0; tm.m25 = 0; tm.m26 = 0; tm.m27 = 0; tm.m28 = 0; tm.m29 = 0; tm.m30 = 0; tm.m31 = 0;
            tm.m32 = 0; tm.m33 = 0; tm.m34 = 0; tm.m35 = 0; tm.m36 = 0; tm.m37 = 0; tm.m38 = 0; tm.m39 = 0;
            tm.m40 = 0; tm.m41 = 0; tm.m42 = 0; tm.m43 = 0; tm.m44 = 0; tm.m45 = 0; tm.m46 = 0; tm.m47 = 0;
        }

        /// <summary>戦闘の始めに 1 回 (持ち物を入れた直後): 持ち物のどれかが聞く出来事のビットと、 出来事ごとの聞く枠マスクを作る。</summary>
        public static void Listen(ref St s, ArrayView<int> T)
        {
            ClearTrigMasks(ref s.tm);
            if (s.nfx <= 0) { s.lsLo = 0; s.lsHi = 0; return; }
            int ib = T[TI.ItemBase], lo = 0, hi = 0;
            for (int k = 0; k < s.nfx; k++)
            {
                int code = Slot(ref s, k);
                int wl = T[ib + TI.I_TrigLo + code], wh = T[ib + TI.I_TrigHi + code];
                lo |= wl; hi |= wh;
                ulong m = (uint)wl | ((ulong)(uint)wh << 32);
                ulong bit = 1UL << k;
                while (m != 0)
                {
                    int t = IntrinsicMath.BitOperations.TrailingZeroCount(m);
                    m &= m - 1;
                    OrTrigMask(ref s.tm, t, bit);
                }
            }
            s.lsLo = lo; s.lsHi = hi;
        }

        static bool AnyListener(ref St s, int trig) => (((trig < 32 ? s.lsLo : s.lsHi) >> (trig & 31)) & 1) != 0;

        /// <summary>出来事 trig (量 amount) を配る。 FireTrigger (量なし) も同じ口 (amount = 0・Kw.EventAmount を読む効果は来ない)。
        /// RaiseKeyword は量 0 以下・聞く効果なしなら何もしない (本物と同じ)。 聞く品が無い出来事はここで帰る (呼び出しをしない)。</summary>
        public static void Fire(ref St s, int trig, int amount, bool keyword, ArrayView<int> T)
        {
            if ((keyword && amount <= 0) || !AnyListener(ref s, trig)) return;
            FireCore(ref s, trig, amount, T);
        }

        /// <summary>配る本体。 **インラインにしない** (PORTING §8): 効果の振り分け (全部の品の case) がカーネルの中に 1 つだけになり、 St が local memory に置かれる。
        /// インラインにすると Fire の呼び出しの数だけ振り分けが写され、 St の全部の欄がレジスタに載って、 コードが 8 倍・レジスタが上限の 255 になる。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void FireCore(ref St s, int trig, int amount, ArrayView<int> T)
        {
            bool diag = T[T[TI.ItemBase] + TI.I_Diag] != 0;   // 網羅を数えるのは突き合わせの時だけ (Sig は欄を 70 個読む)
            int saved = s.kwAmount;
            // いまの枠 (出来事 ft・量 fa・まだ回していない聞く枠のビット fm) はレジスタに持ち、 効果が出来事を起こした時だけ親の枠を St に積む (速さの直し 2)
            int d = 1, ft = trig, fa = amount; ulong fm = GetTrigMask(ref s.tm, trig);   // [速さ] 事前構築マスクを直読み (WarpOr・T 読み不要)
            for (int guard = 0; guard < 256 && d > 0; guard++)
            {
                if (fm == 0) { d--; if (d > 0) Pop(ref s, d, out ft, out fa, out fm); continue; }
                int code = Slot(ref s, IntrinsicMath.BitOperations.TrailingZeroCount(fm));   // [F-cmb] ulong   // 聞く枠を所持の順 (下のビットから) に
                fm &= fm - 1;
                s.kwAmount = fa;
                s.rqTrig = -1; s.rqAmt = 0; s.rq2Trig = -1; s.rq2Amt = 0; s.rq3Trig = -1; s.rq3Amt = 0;
                int sig = diag ? Sig(ref s) : 0;
                Exec(code, ft, ref s, T);
                if (diag && ft != TBattleStart && Sig(ref s) != sig) Mark(ref s, code);   // 旗を立てるだけの OnBattleStart は数えない (効いた所で各軸が数える)
                // 2 つ目 (第 3 波・ボスの混乱が効果の中で満ちた OnHeavyCanceled / OnBossDown) は先に積む = 1 つ目の連鎖が終わった後に配る
                //   (本物は効果の中で 1 つ目 → 2 つ目の順に入れ子で配る)。 親の枠を積み、 2 つ目の枠を積み、 1 つ目をいまの枠にする (まとめ 3: 速さの直し 2 の積み上げに合わせた)
                if (s.rq3Trig >= 0 && s.rq3Amt > 0 && d < 4)
                {
                    ulong rm = GetTrigMask(ref s.tm, s.rq3Trig);
                    if (rm != 0) { Push(ref s, d, ft, fa, fm); ft = s.rq3Trig; fa = s.rq3Amt; fm = rm; d++; }
                }
                if (s.rq2Trig >= 0 && s.rq2Amt > 0 && d < 4)
                {
                    ulong rm = GetTrigMask(ref s.tm, s.rq2Trig);
                    if (rm != 0) { Push(ref s, d, ft, fa, fm); ft = s.rq2Trig; fa = s.rq2Amt; fm = rm; d++; }
                }
                if (s.rqTrig >= 0 && s.rqAmt > 0 && d < 4)   // 4 段を超える連鎖は移していない (見張り: 本物の側の RefItems が深さを数える)
                {
                    ulong rm = GetTrigMask(ref s.tm, s.rqTrig);
                    if (rm != 0) { Push(ref s, d, ft, fa, fm); ft = s.rqTrig; fa = s.rqAmt; fm = rm; d++; }
                }
            }
            s.kwAmount = saved;
        }

        /// <summary>[診断] 効果が書きうる欄のまとめ (前後で変われば「働いた」)。 判断には使わない。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int Sig(ref St s)
        {
            int h = s.bleed;
            h = h * 31 + s.pend; h = h * 31 + s.itemBlock; h = h * 31 + s.firstHitBonus; h = h * 31 + s.pen; h = h * 31 + s.hitFinal;
            h = h * 31 + s.php; h = h * 31 + s.ehp; h = h * 31 + (int)Interop.FloatAsInt(s.atkCut); h = h * 31 + s.rqTrig;
            h = h * 31 + s.bDivBonus; h = h * 31 + s.bNoDecay; h = h * 31 + s.bDouble; h = h * 31 + s.bWedge; h = h * 31 + s.bThornT;
            h = h * 31 + s.bSoulPend; h = h * 31 + s.bSickReady; h = h * 31 + s.bSickCur;
            // 取りまとめ 1: 共有の欄と毒・シールド・充電の欄
            h = h * 31 + s.atkBonus; h = h * 31 + s.eAtkRed; h = h * 31 + (int)Interop.FloatAsInt(s.outPool); h = h * 31 + s.finalPct; h = h * 31 + s.hitIgnoreDef; h = h * 31 + s.flatCut;
            h = h * 31 + s.poison; h = h * 31 + s.pDet; h = h * 31 + s.pCenser; h = h * 31 + s.pMagN; h = h * 31 + s.pLeafT; h = h * 31 + s.pSlowT;
            h = AxShield.Sig(ref s, h);
            h = h * 31 + AxCharge.Sig(ref s);
            h = AxCrit.Sig(ref s, h);   // 第 2 波 (会心)
            h = AxHeat.Sig(ref s, h);   // 第 2 波 (臨界)
            h = h * 31 + s.bGauge; h = h * 31 + s.bPend; h = h * 31 + s.bBonusPct; h = h * 31 + s.bShieldOn + 7 * s.bChargeOn; h = h * 31 + s.bExtNext;   // 第 3 波 (ボスの混乱・次のダウン)
            h = AxRole.Sig(ref s, h);   // 第 3 波 (役)
            h = AxGold.Sig(ref s, h);   // 段取り 5 (金)
            h = AxGeneric.Sig(ref s, h);   // 第 3 波 (汎用)
            h = AxWeapon.Sig(ref s, h); // 第 3 波 (武器)
            return h;
        }

        /// <summary>[診断] 品 code が状態を動かした (網羅を数えるだけ・判断には使わない)。 全番号 (512 ビット・32 ごとの語)。</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void Mark(ref St s, int code)
        {
            uint b = 1u << (code & 31);
            switch (code >> 5)
            {
                case 0: s.fired |= b; break; case 1: s.fired1 |= b; break; case 2: s.fired2 |= b; break; case 3: s.fired3 |= b; break;
                case 4: s.fired4 |= b; break; case 5: s.fired5 |= b; break; case 6: s.fired6 |= b; break; case 7: s.fired7 |= b; break;
                case 8: s.fired8 |= b; break; case 9: s.fired9 |= b; break; case 10: s.fired10 |= b; break; case 11: s.fired11 |= b; break;
                case 12: s.fired12 |= b; break; case 13: s.fired13 |= b; break; case 14: s.fired14 |= b; break; default: s.fired15 |= b; break;
            }
        }
        public static uint FiredWord(ref St s, int w)
            => w == 0 ? s.fired : w == 1 ? s.fired1 : w == 2 ? s.fired2 : w == 3 ? s.fired3 : w == 4 ? s.fired4 : w == 5 ? s.fired5 : w == 6 ? s.fired6 : w == 7 ? s.fired7
             : w == 8 ? s.fired8 : w == 9 ? s.fired9 : w == 10 ? s.fired10 : w == 11 ? s.fired11 : w == 12 ? s.fired12 : w == 13 ? s.fired13 : w == 14 ? s.fired14 : s.fired15;

        /// <summary>Kw.ApplyFinalDamage (最終与ダメージ倍率・切り捨て)。 主攻撃以外の HP を減らす口 (HpLossDiag.Lose・Kw.DamageEnemy の直の口) が掛ける。</summary>
        public static int Final(ref St s, int dmg, ArrayView<int> T) => BossFx.Taken(ref s, CxFx.Toil(ref s, dmg > 0 && s.finalPct != 0 ? (int)((long)dmg * (100 + s.finalPct) / 100) : dmg), T);   // 第 3 波: ダウンの ×倍率も (HpLossDiag.Lose の 3 つ目・Kw.DamageEnemy)   // [F-cx]

        /// <summary>親の枠を積む (深さ d = いまの枠の段・1〜3) / 戻す (d = 戻った後の段)。</summary>
        static void Push(ref St s, int d, int t, int a, ulong m)   // [F-cmb] ulong (上 32 bit は St.f*h)
        {
            if (d == 1) { s.f0t = t; s.f0a = a; s.f0n = (int)(uint)m; s.f0h = (uint)(m >> 32); }
            else if (d == 2) { s.f1t = t; s.f1a = a; s.f1n = (int)(uint)m; s.f1h = (uint)(m >> 32); }
            else { s.f2t = t; s.f2a = a; s.f2n = (int)(uint)m; s.f2h = (uint)(m >> 32); }
        }
        static void Pop(ref St s, int d, out int t, out int a, out ulong m)   // [F-cmb]
        {
            if (d == 1) { t = s.f0t; a = s.f0a; m = (uint)s.f0n | ((ulong)s.f0h << 32); }
            else if (d == 2) { t = s.f1t; a = s.f1a; m = (uint)s.f1n | ((ulong)s.f1h << 32); }
            else { t = s.f2t; a = s.f2a; m = (uint)s.f2n | ((ulong)s.f2h << 32); }
        }

        /// <summary>CPU: GPU の効果が受け持つ出来事 (帯で軸へ分ける・SimTables が本物の Triggers と比べる)。</summary>
        public static PST[] ExpectTriggers(int code)
        {
            if (code < Band.Crit) return AxBleed.Triggers(code);
            else if (code < Band.Poison) return AxCrit.Triggers(code);
            else if (code >= Band.Poison && code < Band.Heat) return AxPoison.Triggers(code);
            else if (code >= Band.Heat && code < Band.Charge) return AxHeat.Triggers(code);
            else if (code >= Band.Charge && code < Band.Shield) return AxCharge.Triggers(code);
            else if (code >= Band.Shield && code < Band.Deck) return AxShield.Triggers(code);
            else if (code >= Band.Deck && code < Band.Role) return AxDeck.Triggers(code);   // 第 4 波 (山札)
            else if (code >= Band.Role && code < Band.Gold) return AxRole.Triggers(code);
            else if (code >= Band.Gold && code < Band.General) return AxGold.Triggers(code);
            else if (code >= Band.General && code < Band.Weapon) return AxGeneric.Triggers(code);
            else if (code >= Band.Weapon && code < Band.End) return AxWeapon.Triggers(code);
            return new PST[0];
        }

        /// <summary>品の番号の帯で軸のファイルへ分ける (ここに 1 行足すのが軸の登録・PORTING.md)。</summary>
        static void Exec(int code, int trig, ref St s, ArrayView<int> T)
        {
            if (trig == TBattleEnd && !(code >= Band.Gold && code < Band.General)) return;   // 戦闘の外の出来事は金の軸だけが聞く (〈希望〉の最大 HP +2 など他の軸は配らない)
            switch (code >> 5)
            {
                case 0: AxBleed.Exec(code, trig, ref s, T); break;
                case 1: AxCrit.Exec(code, trig, ref s, T); break;
                case 2: AxPoison.Exec(code, trig, ref s, T); break;
                case 3: AxHeat.Exec(code, trig, ref s, T); break;
                case 4: AxCharge.Exec(code, trig, ref s, T); break;
                case 5: AxShield.Exec(code, trig, ref s, T); break;
                case 6: AxDeck.Exec(code, trig, ref s, T); break;   // 第 4 波 (山札)
                case 7: AxRole.Exec(code, trig, ref s, T); break;
                case 8: AxGold.Exec(code, trig, ref s, T); break;
                case 9:
                case 10: AxGeneric.Exec(code, trig, ref s, T); break;
                default:
                    if (code >= Band.Weapon && code < Band.End) AxWeapon.Exec(code, trig, ref s, T);
                    break;
            }
        }

        // ── 効果が使う共有の口 (Kw.* / Rw.* の写し) ──

        /// <summary>Kw.DamageEnemy: 解決中は預ける・それ以外は敵の HP を直に減らす (最終与ダメージ倍率を掛ける・徒労なし・ダウンなし・天与の才なしは起動時に確かめた)。</summary>
        public static void DamageEnemy(ref St s, int dmg, ArrayView<int> T) => DamageEnemyTag(ref s, dmg, T, 0);

        public static void DamageEnemyTag(ref St s, int dmg, ArrayView<int> T, int tag)
        {
            if (dmg <= 0) return;
            if (s.resolving != 0)
            {
                s.pend += dmg;
                if (DiagGpu.Lane0(ref s))
                {
                    if (tag == 1) s.dgPendBleedPress += dmg;
                    else if (tag == 2) s.dgPendBleedOther += dmg;
                    else if (tag == 3) s.dgPendPoisonDet += dmg;
                    else s.dgPendOther += dmg;
                }
            }
            else
            {
                int d = Final(ref s, dmg, T), before = s.ehp, after = s.ehp - d > 0 ? s.ehp - d : 0;
                int cl = VescaFx.ClampHp(ref s, T, after);   // 第 4 波: 〈天与の才〉の踏みとどまり (Keywords.cs:259・回復はさせない)
                s.ehp = cl < before ? cl : before;
                if (DiagGpu.Lane0(ref s) && before > s.ehp)
                {
                    int act = before - s.ehp;
                    if (tag == 1) s.dgBleedPress += act;
                    else if (tag == 2) s.dgBleedOther += act;
                    else if (tag == 3) s.dgPoisonDet += act;
                    else s.dgOther += act;
                }
            }
        }

        /// <summary>CombatManager.HealPlayer (狂暴化の回復封じ・半減なし・門の罰なし)。</summary>
        public static void Heal(ref St s, int n)
        {
            if (n <= 0 || s.healBlocked != 0) return;
            if (s.vHealHalved != 0) { n = n / 2 > 1 ? n / 2 : 1; s.vFired2 |= VescaFx.F2Heal; }   // 第 4 波: healHalved (ヴェスカ〈腐敗の塗り薬〉・CombatManager.cs:272 = Math.Max(1, amount / 2))
            if (Chal.Active(ref s.chal))
            {
                float hm = Chal.HealMul(s.chal.debT, s.chal.bufT, s.chal.sinMeta);
                if (hm < 1f) { n = FX.RoundEven(FX.Mul((float)n, hm)); if (n < 1) n = 1; }   // CombatManager.cs:275-276
            }
            if ((s.cx.flaws & CxFx.FRepair) != 0) { n = (int)FX.Mul((float)n, GameLoop.GateFlaws.RepairHealMult); if (n <= 0) return; }   // 〈不完全な修復〉(CombatManager.cs:280)   // [F-cx]
            int cm = s.vCmOn != 0 ? s.vCmPhp : s.php;   // 第 4 波: CombatManager の playerHP に足す (ターンの終わり・〈裂け目〉の後の ctx だけの削りは消える)
            int nw = cm + n < s.pmax ? cm + n : s.pmax;
            s.healTot += nw - cm;   // ctx.healAppliedTotal (端子〈応急箱〉の「HP を失った後」)
            s.php = nw; s.ctxHpOn = 0;   // ctx.playerCurrentHP = playerHP (〈無銘の剣舞譜〉の ctx だけの回復は消える・CombatManager.cs:296)
            if (s.vCmOn != 0) s.vCmPhp = nw;
        }

        /// <summary>ctx.playerCurrentHP (効果が読むプレイヤーの HP)。 ふだんは CombatManager の HP (St.php) と同じ。</summary>
        public static int CtxHp(ref St s) => s.ctxHpOn != 0 ? s.ctxHp : s.php;

        /// <summary>Kw.Raise を効果の最後に 1 回 (積み上げは Fire が行う)。</summary>
        public static void Raise(ref St s, int trig, int amount) { s.rqTrig = trig; s.rqAmt = amount; }
        /// <summary>第 3 波: 効果の中で 2 つ目に起こす出来事 (ボスの混乱が満ちた OnBossDown)。 1 つ目 (Raise) が無ければ 1 つ目に入れる。</summary>
        public static void Raise2(ref St s, int trig, int amount) { if (s.rqTrig < 0) { s.rqTrig = trig; s.rqAmt = amount; } else if (s.rq2Trig < 0) { s.rq2Trig = trig; s.rq2Amt = amount; } else if (s.rq3Trig < 0) { s.rq3Trig = trig; s.rq3Amt = amount; } else s.fxOver = 3; }   // 4 つ目は移していない (Gpu.Run が止める)   // 3 つ目は移していない (Gpu.Run が止める)

        /// <summary>Psn.TurnN / AddTurnN (このターンの数・値と「ターン」の 2 つの欄)。</summary>
        public static int TurnN(int turn, int n, int t) => t == turn ? n : 0;
        public static void AddTurnN(int turn, ref int n, ref int t, int add) { int cur = t == turn ? n : 0; t = turn; n = cur + add; }
        /// <summary>Rw.OncePerTurn。</summary>
        public static bool OncePerTurn(int turn, ref int t) { if (t == turn) return false; t = turn; return true; }
        /// <summary>ctx.IsRealHit / Psn.Hit。</summary>
        public static bool RealHit(ref St s) => s.isWon != 0 && s.hitIdx < s.hitCount;
        public static bool Hit(ref St s) => RealHit(ref s) && s.finalDmg > 0;

        public const int TBattleStart = (int)PST.OnBattleStart, TTurnStart = (int)PST.OnTurnStart, TTurnEnd = (int)PST.OnTurnEnd,
            TPreDeal = (int)PST.OnPreDealDamage, TPostDeal = (int)PST.OnPostDealDamage, TWired = (int)PST.OnWired,
            TBleedDecay = (int)PST.OnBleedDecay, TBleedConsume = (int)PST.OnBleedConsume, TBleedZero = (int)PST.OnBleedZero,
            TPreRoll = (int)PST.OnPreRoll, TPostRoll = (int)PST.OnPostRoll, TPreRecv = (int)PST.OnPreReceiveDamage, TPostRecv = (int)PST.OnPostReceiveDamage,
            TShieldGain = (int)PST.OnShieldGain, TShieldAbsorb = (int)PST.OnShieldAbsorb, TShieldDecay = (int)PST.OnShieldDecay, TShieldBreak = (int)PST.OnShieldBreak,
            TShieldSpend = (int)PST.OnShieldSpend, TJustGuard = (int)PST.OnJustGuard,
            TChargeGain = (int)PST.OnChargeGain, TOvercharge = (int)PST.OnOvercharge, TChargeSpend = (int)PST.OnChargeSpend,
            TCritCheck = (int)PST.OnCriticalCheck, TCritDamage = (int)PST.OnCriticalDamage,
            TRoleFired = (int)PST.OnRoleFired,   // 第 3 波 (役)
            TTerminalDispose = (int)PST.OnTerminalDispose,   // 第 4 波 (山札・〈焼き入れの挟み〉)
            THeavyCanceled = (int)PST.OnHeavyCanceled,   // まとめ 3 (汎用〈構え崩しの鉄杭〉・BossFx.AddGauge と〈封じ・揃〉)
            TBossDown = (int)PST.OnBossDown,     // 第 3 波 (ボス)
            TBattleEnd = (int)PST.OnBattleEnd;   // 段取り 5 (金)
    }
}
