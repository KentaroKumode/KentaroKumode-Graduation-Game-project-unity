// 挑戦カード (難易度 0..10・表 16 種 + 七つの大罪 7 種 + 裏 14 種 = 37 種) の GPU 共有契約・インライン実装。
// - ChalSt (RunSt.chal): 24 B 固定長。 diff == 0 なら高速経路で完全無影響 (1-bit 互換)。
// - ChalCmb (St.chal): 戦闘カーネル側の軽量コピー + Sloth 出目パック (M2: 8 dice × [cut:2b, at:6b] = 64 bit)。
// - すべての GPU 呼び出し関数はインライン (ILGPU 1.5.3 制約: 非インラインに ref RunSt / ref St を渡さない)。
using System;
using ILGPU;

namespace GpuSim
{
    /// <summary>ラン単位の挑戦カード状態 (RunSt.chal・24 B)。 diff == 0 では全欄 0。</summary>
    public struct ChalSt
    {
        public int diff;      // 難易度 0..10
        public int cRng;      // GameRng "challenge_card" 専用カウンタ (RK.ChallengeCard)
        public uint debT;     // 表デバフ 16 種 × 2 bit (0=なし, 1=I, 2=II, 3=III)
        public uint bufT;     // 裏バフ 14 種 × 2 bit (0=なし, 1=I, 2=II, 3=III)
        public int sinBits;   // bits 0..6: 大罪マスク (S_Pride..S_Lust) | bits 7..11: 配り済み場所 (0..4) | bits 16..19: sinId (0=なし, 1..7)
        public int prog;      // 終局進捗 (GtrjRunDisk.reserved 用・diff==0 では常時 0): b0=reachedVesca, b1..7=vescaProgPct(0..100), b8=diedToBoss, b9..15=lastEnemyDmgPct(0..100)
    }

    /// <summary>戦闘単位の挑戦カード状態 (St.chal)。 diff == 0 では全欄 0。</summary>
    public struct ChalCmb
    {
        public uint debT;       // RunSt.chal.debT の写し
        public uint bufT;       // RunSt.chal.bufT の写し
        public int sinMeta;     // b0..6=大罪マスク | b7=steelUsed | b8..15=ownedPassives(nfx+junk.n) | b16..23=consUsedBattle | b24..27=diff
        public int twinAtk;     // 〈連撃〉2 回目の攻撃値 (ブロック減算前・_secondaryAtkThisTurn; >0 で _twinStrikeThisTurn)
        public int twinRaw;     // 〈連撃〉2 回目の生攻撃値 (secondaryAtkBeforeDefense)
        public ulong slothPack; // M2: 8 出目 × 8 bit: byte i = (cut & 3) | ((at & 63) << 2)
    }

    public partial struct St
    {
        public ChalCmb chal;
    }

    /// <summary>挑戦カード 37 種の定義・抽選・BOT 選択・効果計算 (GPU インライン + CPU キャプチャ)。</summary>
    public static class Chal
    {
        // ── 表 (純デバフ) 16 種 (_all 登録順 0..15) ──
        public const int D_EnemyAtk  = 0;   // eatk     (Attack)     III=40
        public const int D_Heavy     = 1;   // heavy    (Attack)     I=0.4, II=0.8, III=1.3
        public const int D_Twin      = 2;   // twin     (Attack)     II=60, III=100
        public const int D_Opener    = 3;   // opener   (Attack)     II=100, III=180
        public const int D_EnemyHp   = 4;   // ehp      (Durability) I=15, II=35, III=55
        public const int D_Steel     = 5;   // steel    (Durability) I=1/0, II=1/25
        public const int D_Regen     = 6;   // regen    (Durability) II=3, III=5
        public const int D_Ukemi     = 7;   // ukemi    (Durability) II=1.65/10, III=1.45/20
        public const int D_Deadline  = 8;   // deadline (Hand)       I=1/0, II=2/0, III=2/1
        public const int D_HeavyDice = 9;   // hdice    (Hand)       I=1, II=2, III=4
        public const int D_Clog      = 10;  // clog     (Hand)       I=1/1, II=1/2, III=2/2
        public const int D_Heal      = 11;  // heal     (Hand)       I=20, II=45, III=65
        public const int D_Price     = 12;  // price    (Economy)    I=15, II=30, III=50
        public const int D_Money     = 13;  // money    (Economy)    I=20, II=40
        public const int D_Lowball   = 14;  // lowball  (Economy)    I=30, II=50
        public const int D_Bag       = 15;  // bag      (Economy)    I=2/0, II=2/4, III=1/3
        public const int DebCount    = 16;

        // ── 七つの大罪 (Tier IV・_all 登録順 0..6) ──
        public const int S_Pride    = 0;   // sin_pride    (Hand)       v=80, v2=60
        public const int S_Envy     = 1;   // sin_envy     (Attack)     v=80
        public const int S_Greed    = 2;   // sin_greed    (Economy)    v=1
        public const int S_Wrath    = 3;   // sin_wrath    (Attack)     v=35, v2=90
        public const int S_Sloth    = 4;   // sin_sloth    (Hand)       v=2, v2=1
        public const int S_Gluttony = 5;   // sin_gluttony (Durability) v=100, v2=35
        public const int S_Lust     = 6;   // sin_lust     (Hand)       v=2
        public const int SinCount   = 7;

        // ── 裏 (純バフ) 14 種 (_all 登録順 0..13) ──
        public const int B_Charge   = 0;   // charge   (axis=5) I=4/0, II=7/0, III=10/1
        public const int B_Poison   = 1;   // poison   (axis=3) I=0.5, II=1.0, III=1.5
        public const int B_Shield   = 2;   // shield   (axis=6) I=6/0, II=12/0, III=18/1
        public const int B_Bleed    = 3;   // bleed    (axis=2) I=2, II=3, III=5
        public const int B_Heat     = 4;   // heat     (axis=4) I=15/0, II=30/0, III=50/10
        public const int B_Crit     = 5;   // crit     (axis=1) I=6/0, II=10/0, III=15/25
        public const int B_Deck     = 6;   // deck     (axis=7) I=1/0, II=1/3, III=2/5
        public const int B_Role     = 7;   // role     (axis=8) I=1/0, II=1/3, III=2/5
        public const int B_Blade    = 8;   // blade    (gen)    I=1, II=2, III=4
        public const int B_MaxHp    = 9;   // maxhp    (gen)    I=10, II=20, III=30
        public const int B_HealUp   = 10;  // healup   (gen)    I=20, II=40, III=60
        public const int B_Regular  = 11;  // regular  (gen)    I=2, II=4, III=999
        public const int B_Pursuit  = 12;  // pursuit  (gen)    I=1/0, II=1/4, III=2/8
        public const int B_Appraise = 13;  // appraise (gen)    I=25, II=50, III=75
        public const int BufCount   = 14;

        public const int FamNone = 0, FamAttack = 1, FamDurability = 2, FamHand = 3, FamEconomy = 4;
        public const int SinTier = 4, MaxDifficulty = 10, Slots = 5;
        public const float DefaultBossDownTakenMul = 2.0f;   // M3: BossDown.cs:40

        // ── 高速経路判定 ──
        public static bool Active(ref ChalSt c) => c.diff != 0;
        public static bool AnyHeld(ref ChalSt c) => (c.debT | c.bufT | (uint)(c.sinBits & 0x7F)) != 0U;
        public static bool Active(ref ChalCmb c) => (c.debT | c.bufT | (uint)(c.sinMeta & 0x7F)) != 0U;

        // ── ビット操作 ──
        public static int DebTier(uint debT, int k) => (int)((debT >> (k << 1)) & 3U);
        public static int BufTier(uint bufT, int k) => (int)((bufT >> (k << 1)) & 3U);
        public static bool HasSin(int sinBits, int s) => (sinBits & (1 << s)) != 0;
        public static int SinId(int sinBits) => (sinBits >> 16) & 0xF;   // 0=なし, 1..7 (S_Pride+1 .. S_Lust+1)

        public static void SetDebTier(ref ChalSt c, int k, int tier)
        {
            int sh = k << 1;
            c.debT = (c.debT & ~(3U << sh)) | (((uint)tier & 3U) << sh);
        }

        public static void SetBufTier(ref ChalSt c, int k, int tier)
        {
            int sh = k << 1;
            c.bufT = (c.bufT & ~(3U << sh)) | (((uint)tier & 3U) << sh);
        }

        public static void SetSin(ref ChalSt c, int s)
        {
            c.sinBits = (c.sinBits & ~(0xF << 16)) | (1 << s) | (((s + 1) & 0xF) << 16);
        }

        public static bool HasAnyTier3Debuff(uint debT)
        {
            uint m = debT & (debT >> 1) & 0x55555555U;   // 2-bit == 3 (0b11) の枠が 1 になる
            return m != 0U;
        }

        public static int SinTokenOf(int sinIdx)
        {
            if (sinIdx < 4) return AWI.TokSinPride + sinIdx;   // 276..279
            return AWI.TokSinSloth + (sinIdx - 4);             // 466..468
        }

        // ── ChalCmb 補助 (gpu-chal-combat 向け) ──
        public static ChalCmb FromRun(ref ChalSt src, int ownedPassives)
        {
            if (src.diff == 0 && (src.debT | src.bufT | (uint)(src.sinBits & 0x7F)) == 0U) return default;
            int op = ownedPassives < 0 ? 0 : ownedPassives > 255 ? 255 : ownedPassives;
            ChalCmb cc = default;
            cc.debT = src.debT;
            cc.bufT = src.bufT;
            cc.sinMeta = (src.sinBits & 0x7F) | (op << 8) | ((src.diff & 0xF) << 24);
            return cc;
        }

        public static int CmbDiff(ref ChalCmb c) => (c.sinMeta >> 24) & 0xF;
        public static bool SteelUsed(ref ChalCmb c) => (c.sinMeta & 0x80) != 0;
        public static void SetSteelUsed(ref ChalCmb c) => c.sinMeta |= 0x80;
        public static int OwnedPassives(ref ChalCmb c) => (c.sinMeta >> 8) & 0xFF;
        public static int ConsUsed(ref ChalCmb c) => (c.sinMeta >> 16) & 0xFF;
        public static void IncConsUsed(ref ChalCmb c)
        {
            int u = ((c.sinMeta >> 16) & 0xFF) + 1;
            if (u > 255) u = 255;
            c.sinMeta = (c.sinMeta & ~(0xFF << 16)) | (u << 16);
        }

        // ── M2: SinSloth 出目パック (8 dice × [cut:2b, at:6b] = 64 bit・max at = 63) ──
        public static int SlothCut(ulong pack, int i) => (i >= 0 && i < 8) ? (int)((pack >> (i << 3)) & 3UL) : 0;
        public static int SlothAt(ulong pack, int i) => (i >= 0 && i < 8) ? (int)((pack >> ((i << 3) + 2)) & 63UL) : 0;

        public static void SetSloth(ref ulong pack, int i, int cut, int at)
        {
            if (i < 0 || i >= 8) return;
            if (cut < 0) cut = 0; else if (cut > 3) cut = 3;
            if (at < 0) at = 0; else if (at > 63) at = 63;
            int sh = i << 3;
            ulong b = (ulong)((cut & 3) | ((at & 63) << 2));
            pack = (pack & ~(0xFFUL << sh)) | (b << sh);
        }

        public static void ClearSloth(ref ulong pack, int i)
        {
            if (i < 0 || i >= 8) return;
            pack &= ~(0xFFUL << (i << 3));
        }

        public static int ApplySlothCut(ref ulong pack, int i, int rolled, int cutAmt)
        {
            if (cutAmt <= 0) return rolled;
            int after = rolled - cutAmt;
            if (after < 1) after = 1;
            SetSloth(ref pack, i, rolled - after, after);
            return after;
        }

        public static void AddSlothFoundry(ref ulong pack, int i, int bonus)
        {
            if (bonus == 0) return;
            int cut = SlothCut(pack, i);
            if (cut > 0) SetSloth(ref pack, i, cut, SlothAt(pack, i) + bonus);
        }

        public static int RoleDie(ulong pack, int i, int face)
        {
            int cut = SlothCut(pack, i);
            return (cut > 0 && face == SlothAt(pack, i)) ? face + cut : face;
        }

        // ── スケジュール (ChallengeCards.cs:132-145) ──
        public static int SlotOfLayer(int layer) => (layer >= 1 && layer <= Slots) ? layer - 1 : -1;

        public static int ScheduleTier(int diff, int slot)
        {
            if (diff <= 0 || diff > MaxDifficulty || slot < 0 || slot >= Slots) return 0;
            switch (diff)
            {
                case 1:  return slot == 0 ? 1 : 0;                     // {1,0,0,0,0}
                case 2:  return slot <= 2 ? 1 : 0;                     // {1,1,1,0,0}
                case 3:  return 1;                                     // {1,1,1,1,1}
                case 4:  return slot <= 2 ? 1 : 2;                     // {1,1,1,2,2}
                case 5:  return slot <= 1 ? 1 : 2;                     // {1,1,2,2,2}
                case 6:  return slot <= 1 ? 1 : (slot <= 3 ? 2 : 3);   // {1,1,2,2,3}
                case 7:  return slot == 0 ? 1 : (slot <= 3 ? 2 : 3);   // {1,2,2,2,3}
                case 8:  return slot == 0 ? 1 : (slot <= 2 ? 2 : 3);   // {1,2,2,3,3}
                case 9:  return slot <= 1 ? 2 : 3;                     // {2,2,3,3,3}
                default: return slot <= 1 ? 2 : (slot <= 3 ? 3 : 4);   // {2,2,3,3,4}
            }
        }

        // ── 37 種のメタ情報 (系統 / 軸 / 存在 / 値) ──
        public static int DebFam(int k)
        {
            if (k < 4) return FamAttack;
            if (k < 8) return FamDurability;
            if (k < 12) return FamHand;
            return FamEconomy;
        }

        public static int SinFam(int s)
        {
            switch (s)
            {
                case S_Envy: case S_Wrath: return FamAttack;
                case S_Gluttony: return FamDurability;
                case S_Greed: return FamEconomy;
                default: return FamHand;   // Pride, Sloth, Lust
            }
        }

        /// <summary>裏バフの軸 ID (RunTables の 1..8: Crit=1, Bleed=2, Poison=3, Heat=4, Charge=5, Shield=6, Deck=7, Role=8; 汎用=0)。</summary>
        public static int BufAxis(int b)
        {
            switch (b)
            {
                case B_Charge: return 5;
                case B_Poison: return 3;
                case B_Shield: return 6;
                case B_Bleed:  return 2;
                case B_Heat:   return 4;
                case B_Crit:   return 1;
                case B_Deck:   return 7;
                case B_Role:   return 8;
                default:       return 0;
            }
        }

        public static bool DebHasTier(int k, int tier)
        {
            if (tier < 1 || tier > 3) return false;
            switch (k)
            {
                case D_Twin: case D_Opener: case D_Regen: case D_Ukemi: return tier >= 2;
                case D_Lowball: return tier <= 2;
                default: return true;   // eatk, heavy, ehp, steel, deadline, hdice, clog, heal, price, money, bag
            }
        }

        public static float DebV(int k, int t)
        {
            if (t <= 0 || t > 3) return 0f;
            switch (k)
            {
                case D_EnemyAtk:  return t == 1 ? 15f : (t == 2 ? 45f : 80f);
                case D_Heavy:     return t == 1 ? 1.5f : (t == 2 ? 3.5f : 5.5f);
                case D_Twin:      return t == 2 ? 90f : (t == 3 ? 130f : 0f);
                case D_Opener:    return t == 2 ? 160f : (t == 3 ? 250f : 0f);
                case D_EnemyHp:   return t == 1 ? 55f : (t == 2 ? 140f : 230f);
                case D_Steel:     return 1f;
                case D_Regen:     return t == 2 ? 8f : (t == 3 ? 14f : 0f);
                case D_Ukemi:     return t >= 2 ? 1.00f : 0f;
                case D_Deadline:  return t == 1 ? 2f : (t == 2 ? 5f : 7f);
                case D_HeavyDice: return t == 1 ? 12f : (t == 2 ? 30f : 55f);
                case D_Clog:      return t == 1 ? 2f : 4f;
                case D_Heal:      return t == 1 ? 45f : (t == 2 ? 80f : 95f);
                case D_Price:     return t == 1 ? 100f : (t == 2 ? 260f : 450f);
                case D_Money:     return t == 1 ? 80f : (t == 2 ? 95f : 100f);
                case D_Lowball:   return t == 1 ? 90f : (t == 2 ? 100f : 0f);
                case D_Bag:       return 1f;
                default: return 0f;
            }
        }

        public static float DebV2(int k, int t)
        {
            if (t <= 0 || t > 3) return 0f;
            switch (k)
            {
                case D_Steel:    return t == 1 ? 40f : (t == 2 ? 130f : 220f);
                case D_Ukemi:    return t == 2 ? 140f : (t == 3 ? 250f : 0f);
                case D_Deadline: return t >= 2 ? 1f : 0f;
                case D_Clog:     return t == 1 ? 3f : (t == 2 ? 6f : 99f);
                case D_Bag:      return 1f;
                default: return 0f;
            }
        }

        public static float SinV(int s)
        {
            switch (s)
            {
                case S_Pride:    return 100f;
                case S_Envy:     return 320f;
                case S_Greed:    return 1f;
                case S_Wrath:    return 60f;
                case S_Sloth:    return 3f;
                case S_Gluttony: return 100f;
                case S_Lust:     return 2f;
                default: return 0f;
            }
        }

        public static float SinV2(int s)
        {
            switch (s)
            {
                case S_Pride:    return 95f;
                case S_Wrath:    return 210f;
                case S_Sloth:    return 4f;
                case S_Gluttony: return 72f;
                default: return 0f;
            }
        }

        public static float BufV(int b, int t)
        {
            if (t <= 0 || t > 3) return 0f;
            switch (b)
            {
                case B_Charge:   return t == 1 ? 4f : (t == 2 ? 7f : 10f);
                case B_Poison:   return t == 1 ? 0.5f : (t == 2 ? 1.0f : 1.5f);
                case B_Shield:   return t == 1 ? 6f : (t == 2 ? 12f : 18f);
                case B_Bleed:    return t == 1 ? 2f : (t == 2 ? 3f : 5f);
                case B_Heat:     return t == 1 ? 15f : (t == 2 ? 30f : 50f);
                case B_Crit:     return t == 1 ? 6f : (t == 2 ? 10f : 15f);
                case B_Deck:     return t <= 2 ? 1f : 2f;
                case B_Role:     return t == 1 ? 2f : (t == 2 ? 3f : 4f);
                case B_Blade:    return t == 1 ? 1f : (t == 2 ? 2f : 4f);
                case B_MaxHp:    return t == 1 ? 10f : (t == 2 ? 20f : 30f);
                case B_HealUp:   return t == 1 ? 20f : (t == 2 ? 40f : 60f);
                case B_Regular:  return t == 1 ? 2f : (t == 2 ? 4f : 999f);
                case B_Pursuit:  return t <= 2 ? 1f : 2f;
                case B_Appraise: return t == 1 ? 25f : (t == 2 ? 50f : 75f);
                default: return 0f;
            }
        }

        public static float BufV2(int b, int t)
        {
            if (t <= 0 || t > 3) return 0f;
            switch (b)
            {
                case B_Charge:  return t == 3 ? 1f : 0f;
                case B_Shield:  return t == 3 ? 1f : 0f;
                case B_Heat:    return t == 3 ? 10f : 0f;
                case B_Crit:    return t == 3 ? 25f : 0f;
                case B_Deck:    return t == 2 ? 3f : (t == 3 ? 5f : 0f);
                case B_Role:    return t == 2 ? 3f : (t == 3 ? 5f : 0f);
                case B_Pursuit: return t == 2 ? 4f : (t == 3 ? 8f : 0f);
                default: return 0f;
            }
        }

        // =====================================================================
        //  意味別ゲッタ (Combat / Axes / Run 共通・1-bit 互換)
        // =====================================================================
        public static float EnemyAtkPct(uint debT) => DebV(D_EnemyAtk, DebTier(debT, D_EnemyAtk));
        public static float HeavyAdd(uint debT) => DebV(D_Heavy, DebTier(debT, D_Heavy));
        public static float TwinPct(uint debT) => DebV(D_Twin, DebTier(debT, D_Twin));
        public static float OpenerPct(uint debT) => DebV(D_Opener, DebTier(debT, D_Opener));
        public static float EnemyHpPct(uint debT) => DebV(D_EnemyHp, DebTier(debT, D_EnemyHp));
        public static float ThickSkinMul(uint debT)
        {
            float p = EnemyHpPct(debT);
            return p > 0f ? FX.Add(1f, FX.Div(p, 100f)) : 1f;
        }
        public static bool HasSteel(uint debT) => DebTier(debT, D_Steel) > 0;
        public static float SteelBossHpPct(uint debT) => DebV2(D_Steel, DebTier(debT, D_Steel));
        public static float BossHpMul(uint debT)
        {
            float add = SteelBossHpPct(debT);
            if (add <= 0f) return 1f;
            float baseP = FX.Add(100f, EnemyHpPct(debT));
            return FX.Div(FX.Add(baseP, add), baseP);
        }
        public static float RegenPct(uint debT) => DebV(D_Regen, DebTier(debT, D_Regen));
        public static float BossDownTakenMul(uint debT)
        {
            int t = DebTier(debT, D_Ukemi);
            float v = DebV(D_Ukemi, t);
            return v > 0f ? v : DefaultBossDownTakenMul;
        }
        public static int UkemiGaugePct(uint debT) => (int)DebV2(D_Ukemi, DebTier(debT, D_Ukemi));
        public static int RoundEvenD(double d)
        {
            int t = (int)d;
            double fr = d - (double)t;
            if (fr > 0.5 || (fr == 0.5 && (t & 1) != 0)) t++;
            else if (fr < -0.5 || (fr == -0.5 && (t & 1) != 0)) t--;
            return t;
        }
        /// <summary>CombatManager.Down.cs:25-26: (int)Math.Round(gMax * (100 + spacing) / 100.0) (銀行家丸め)。</summary>
        public static int ScaleGaugeMax(int gMax, uint debT)
        {
            int sp = UkemiGaugePct(debT);
            if (sp <= 0 || gMax <= 0) return gMax;
            int v = RoundEvenD((double)gMax * (100 + sp) / 100.0);
            return v < 1 ? 1 : v;
        }
        public static int DeadlineShift(uint debT) => (int)DebV(D_Deadline, DebTier(debT, D_Deadline));
        public static bool DeadlineBossEveryTurn(uint debT) => DebV2(D_Deadline, DebTier(debT, D_Deadline)) > 0f;
        public static int HeavyDiceSurcharge(uint debT) => (int)DebV(D_HeavyDice, DebTier(debT, D_HeavyDice));
        public static int ClogStops(uint debT, int sinBits, int battleTurn)
        {
            int t = DebTier(debT, D_Clog);
            int c = (t > 0 && battleTurn <= (int)DebV2(D_Clog, t)) ? (int)DebV(D_Clog, t) : 0;
            int sl = HasSin(sinBits, S_Sloth) ? (int)SinV2(S_Sloth) : 0;
            return c > sl ? c : sl;
        }
        /// <summary>MetaDebuffApplicator.GetHealMultiplier: (1 - heal/100) * (1 + healUp/100) * (1 - gluttony/100)。</summary>
        public static float HealMul(uint debT, uint bufT, int sinBits)
        {
            if (HasSin(sinBits, S_Gluttony)) return 0f;
            float h = DebV(D_Heal, DebTier(debT, D_Heal));
            float u = BufV(B_HealUp, BufTier(bufT, B_HealUp));
            if (h == 0f && u == 0f) return 1f;
            float m = 1f;
            if (h > 0f) m = FX.Mul(m, FX.Sub(1f, FX.Div(h, 100f)));
            if (u > 0f) m = FX.Mul(m, FX.Add(1f, FX.Div(u, 100f)));
            return m < 0f ? 0f : m;
        }
        public static float PriceMul(uint debT)
        {
            float p = DebV(D_Price, DebTier(debT, D_Price));
            return p > 0f ? FX.Add(1f, FX.Div(p, 100f)) : 1f;
        }
        public static float MoneyTollPct(uint debT) => DebV(D_Money, DebTier(debT, D_Money));
        public static float LowballPct(uint debT) => DebV(D_Lowball, DebTier(debT, D_Lowball));
        public static int BagBattleCap(uint debT) => (int)DebV(D_Bag, DebTier(debT, D_Bag));
        public static int BagCarryCap(uint debT) => (int)DebV2(D_Bag, DebTier(debT, D_Bag));

        // 大罪ゲッタ
        public static float SinPrideBlockCutPct(int sin) => HasSin(sin, S_Pride) ? SinV(S_Pride) : 0f;
        public static float SinPrideShieldCutPct(int sin) => HasSin(sin, S_Pride) ? SinV2(S_Pride) : 0f;
        public static float SinEnvyAtkPct(int sin) => HasSin(sin, S_Envy) ? SinV(S_Envy) : 0f;
        public static float SinGreedAtkPct(int sin, int ownedPassives) => HasSin(sin, S_Greed) ? FX.Mul((float)ownedPassives, SinV(S_Greed)) : 0f;
        public static float SinWrathHpCutPct(int sin) => HasSin(sin, S_Wrath) ? SinV(S_Wrath) : 0f;
        public static float SinWrathOpenerPct(int sin) => HasSin(sin, S_Wrath) ? SinV2(S_Wrath) : 0f;
        public static int SinSlothDieCut(int sin) => HasSin(sin, S_Sloth) ? (int)SinV(S_Sloth) : 0;
        public static int MaxWiredDice(int sin) => HasSin(sin, S_Lust) ? (int)SinV(S_Lust) : 0;
        public static bool SkipCashBlocked(int sin) => HasSin(sin, S_Lust);
        public static bool ShopsClosedBySin(int sin) => HasSin(sin, S_Greed);

        // バフゲッタ
        public static int ChargeOpening(uint bufT)
        {
            int t = BufTier(bufT, B_Charge);
            return t == 1 ? 4 : (t == 2 ? 7 : (t == 3 ? 10 : 0));
        }
        public static int RebootCostCut(uint bufT) => BufTier(bufT, B_Charge) == 3 ? 1 : 0;
        public static int RebootCost(int cost, uint bufT)
            => (BufTier(bufT, B_Charge) == 3 && cost > 1) ? cost - 1 : cost;
        public static int DetonateMulTenths(uint bufT)
        {
            int t = BufTier(bufT, B_Poison);
            return t == 1 ? 5 : (t == 2 ? 10 : (t == 3 ? 15 : 0));
        }
        public static int JustCounter(uint bufT)
        {
            int t = BufTier(bufT, B_Shield);
            return t == 1 ? 6 : (t == 2 ? 12 : (t == 3 ? 18 : 0));
        }
        public static int JustWidthAdd(uint bufT) => BufTier(bufT, B_Shield) == 3 ? 1 : 0;
        public static int FirstStrikeBleed(uint bufT)
        {
            int t = BufTier(bufT, B_Bleed);
            return t == 1 ? 2 : (t == 2 ? 3 : (t == 3 ? 5 : 0));
        }
        public static int BurstPenAddPct(uint bufT)
        {
            int t = BufTier(bufT, B_Heat);
            return t == 1 ? 15 : (t == 2 ? 30 : (t == 3 ? 50 : 0));
        }
        public static int BurstBaseAdd(uint bufT) => BufTier(bufT, B_Heat) == 3 ? 10 : 0;
        public static float CritRatePctBonus(uint bufT) => BufV(B_Crit, BufTier(bufT, B_Crit));
        public static int CritExcessPct(uint bufT) => BufTier(bufT, B_Crit) == 3 ? 25 : 0;
        public static int OpeningDraw(uint bufT)
        {
            int t = BufTier(bufT, B_Deck);
            return t == 1 || t == 2 ? 1 : (t == 3 ? 2 : 0);
        }
        public static int DisposeBlock(uint bufT)
        {
            int t = BufTier(bufT, B_Deck);
            return t == 2 ? 3 : (t == 3 ? 5 : 0);
        }
        public static int SupportStartAmmo(uint bufT)
        {
            int t = BufTier(bufT, B_Role);
            return t == 1 ? 2 : (t == 2 ? 3 : (t == 3 ? 4 : 0));
        }
        public static int SupportFireBlock(uint bufT)
        {
            int t = BufTier(bufT, B_Role);
            return t == 2 ? 3 : (t == 3 ? 5 : 0);
        }
        public static int BladeAtk(uint bufT)
        {
            int t = BufTier(bufT, B_Blade);
            return t == 1 ? 1 : (t == 2 ? 2 : (t == 3 ? 4 : 0));
        }
        public static float HealUpPct(uint bufT) => BufV(B_HealUp, BufTier(bufT, B_HealUp));
        public static int AxisRerollDiscount(uint bufT)
        {
            int t = BufTier(bufT, B_Regular);
            return t == 1 ? 2 : (t == 2 ? 4 : (t == 3 ? 999 : 0));
        }
        public static int PursuitHand(uint bufT)
        {
            int t = BufTier(bufT, B_Pursuit);
            return t == 1 || t == 2 ? 1 : (t == 3 ? 2 : 0);
        }
        public static int PursuitAtk(uint bufT)
        {
            int t = BufTier(bufT, B_Pursuit);
            return t == 2 ? 4 : (t == 3 ? 8 : 0);
        }
        public static float AppraisePct(uint bufT) => BufV(B_Appraise, BufTier(bufT, B_Appraise));

        // ── Escalation 乗数 (Escalation.cs:104-109 と 1-bit 一致する左結合順) ──
        /// <summary>戦闘外 (M1: EstimateFloorMaxHit 用・Escalation.GetMultiplier(null, 1) で BossFight=false の状態)。</summary>
        public static float OutOfCombatAtkMul(ref RunSt s)
        {
            if (s.chal.diff == 0) return 1f;
            float m = 1f;
            float eatk = EnemyAtkPct(s.chal.debT);
            if (eatk > 0f) m = FX.Mul(m, FX.Add(1f, FX.Div(eatk, 100f)));
            float gr = SinGreedAtkPct(s.chal.sinBits, s.nfx + s.junk.n);
            if (gr > 0f) m = FX.Mul(m, FX.Add(1f, FX.Div(gr, 100f)));
            return m;
        }

        /// <summary>戦闘中 Escalation.GetMultiplier の挑戦カード部 (curve の右へ左結合で掛ける)。</summary>
        public static float CombatEscMul(ref ChalCmb c, float curve, bool bossFight, int phaseTurn, int php, int pmax, int ehp, int emax)
        {
            if (!Active(ref c)) return curve;
            float m = curve;
            float eatk = EnemyAtkPct(c.debT);
            if (eatk > 0f) m = FX.Mul(m, FX.Add(1f, FX.Div(eatk, 100f)));
            if (bossFight && phaseTurn == 1)
            {
                float op = OpenerPct(c.debT);
                if (op > 0f) m = FX.Mul(m, FX.Add(1f, FX.Div(op, 100f)));
                float wr = SinWrathOpenerPct(c.sinMeta);
                if (wr > 0f) m = FX.Mul(m, FX.Add(1f, FX.Div(wr, 100f)));
            }
            if (HasSin(c.sinMeta, S_Envy) && pmax > 0 && emax > 0 && (long)php * (long)emax > (long)ehp * (long)pmax)
                m = FX.Mul(m, FX.Add(1f, FX.Div(SinV(S_Envy), 100f)));
            if (HasSin(c.sinMeta, S_Greed))
            {
                int op = OwnedPassives(ref c);
                if (op > 0) m = FX.Mul(m, FX.Add(1f, FX.Div(FX.Mul((float)op, SinV(S_Greed)), 100f)));
            }
            return m;
        }

        /// <summary>MetaDebuffApplicator.ApplySkipGold (Lowball -> Appraise -> MetaSkipGoldPct)。</summary>
        public static int ApplySkipGold(ref RunSt s, int gold, int metaSkipPct)
        {
            if (gold <= 0) return 0;
            if (s.chal.diff != 0)
            {
                if (SkipCashBlocked(s.chal.sinBits)) return 0;
                float low = LowballPct(s.chal.debT);
                if (low > 0f) gold = FX.RoundEven(FX.Mul((float)gold, FX.Sub(1f, FX.Div(low, 100f))));
                float up = AppraisePct(s.chal.bufT);
                if (up > 0f) gold = FX.Ceil(FX.Mul((float)gold, FX.Add(1f, FX.Div(up, 100f))));
            }
            if (metaSkipPct > 0 && gold > 0) gold = FX.Ceil(FX.Mul((float)gold, FX.Add(1f, FX.Div((float)metaSkipPct, 100f))));
            return gold < 0 ? 0 : gold;
        }

        /// <summary>RunState.TryAddConsumable (〈浅い鞄〉v2 制限付き)。 diff == 0 なら無条件追加。</summary>
        public static bool TryAddCons(ref RunSt s, int cid, int add = 1)
        {
            if (cid < 0 || add <= 0) return false;
            if (s.chal.diff != 0)
            {
                int cap = BagCarryCap(s.chal.debT);
                if (cap > 0 && RunStOps.TotalCons(ref s) >= cap) return false;
            }
            RunStOps.AddCons(ref s, cid, add);
            return true;
        }

        /// <summary>消耗品を持てる余地があるか (店・イベント購入前チェック用)。</summary>
        public static bool CanCarryMoreCons(ref RunSt s)
        {
            if (s.chal.diff == 0) return true;
            int cap = BagCarryCap(s.chal.debT);
            return cap <= 0 || RunStOps.TotalCons(ref s) < cap;
        }

        // =====================================================================
        //  抽選・BOT 選択・適用 (ChallengeCards.cs / GameManager.Challenge.cs / BotHooks.cs)
        // =====================================================================
        static int RangeChal(ref RunSt s, ArrayView<ulong> RKTable, int hi)
        {
            if (hi <= 0) return 0;
            int idx = s.chal.cRng++;
            return SimKernel.Range(0, hi, SimKernel.Draw(s.rng.salt, RKTable[RK.ChallengeCard], idx));
        }

        static int DrawDeb(ref RunSt s, ArrayView<ulong> RKTable, int tier, int excludeKind, int avoidFam)
        {
            int cnt = 0;
            for (int k = 0; k < DebCount; k++)
            {
                if (!DebHasTier(k, tier)) continue;
                if (DebTier(s.chal.debT, k) != 0 || k == excludeKind) continue;
                if (avoidFam != FamNone && DebFam(k) == avoidFam) continue;
                cnt++;
            }
            if (cnt == 0) return -1;
            int pick = RangeChal(ref s, RKTable, cnt);
            int cur = 0;
            for (int k = 0; k < DebCount; k++)
            {
                if (!DebHasTier(k, tier)) continue;
                if (DebTier(s.chal.debT, k) != 0 || k == excludeKind) continue;
                if (avoidFam != FamNone && DebFam(k) == avoidFam) continue;
                if (cur == pick) return k;
                cur++;
            }
            return -1;
        }

        static int DrawSin(ref RunSt s, ArrayView<ulong> RKTable, int excludeSin)
        {
            int cnt = 0;
            for (int k = 0; k < SinCount; k++)
            {
                if (HasSin(s.chal.sinBits, k) || k == excludeSin) continue;
                cnt++;
            }
            if (cnt == 0) return -1;
            int pick = RangeChal(ref s, RKTable, cnt);
            int cur = 0;
            for (int k = 0; k < SinCount; k++)
            {
                if (HasSin(s.chal.sinBits, k) || k == excludeSin) continue;
                if (cur == pick) return k;
                cur++;
            }
            return -1;
        }

        /// <summary>ChallengeCards.MainLockedAxis (枠の軸で所持数が単独 1 位の軸 ID・同率/0 なら 0)。</summary>
        static int MainLockedAxis(ref RunSt s, ArrayView<int> RT)
        {
            int best = 0, bestN = 0;
            bool tie = false;
            for (int i = 0; i < s.lockCount; i++)
            {
                int a = RunStOps.GetLockedAxis(ref s, i);
                int n = LootPool.CountAxisOwned(ref s, a, RT);
                if (n > bestN) { bestN = n; best = a; tie = false; }
                else if (n == bestN && n > 0) tie = true;
            }
            return tie ? 0 : best;
        }

        static int DrawBuffPass(ref RunSt s, int excludeKind, int mainAx, bool hasLock, bool axisOnly, bool genericOnly, out int totalW)
        {
            int mask = 0;
            totalW = 0;
            for (int b = 0; b < BufCount; b++)
            {
                if (BufTier(s.chal.bufT, b) != 0 || b == excludeKind) continue;
                int ax = BufAxis(b);
                if (ax != 0 && hasLock && !RunStOps.HasLockedAxis(ref s, ax)) continue;
                if (axisOnly && ax == 0) continue;
                if (genericOnly && ax != 0) continue;
                mask |= 1 << b;
                totalW += (ax != 0 && ax == mainAx) ? 2 : 1;
            }
            return mask;
        }

        static int DrawBuff(ref RunSt s, ArrayView<int> RT, ArrayView<ulong> RKTable, int excludeKind, bool first)
        {
            bool hasLock = s.lockCount > 0;
            int mainAx = (hasLock && first) ? MainLockedAxis(ref s, RT) : 0;
            int mask = DrawBuffPass(ref s, excludeKind, mainAx, hasLock, hasLock && first, !hasLock && first, out int totalW);
            if (mask == 0 && first) mask = DrawBuffPass(ref s, excludeKind, mainAx, hasLock, false, false, out totalW);
            if (mask == 0 || totalW <= 0) return -1;
            int r = RangeChal(ref s, RKTable, totalW);
            int last = -1;
            for (int b = 0; b < BufCount; b++)
            {
                if ((mask & (1 << b)) == 0) continue;
                last = b;
                int ax = BufAxis(b);
                r -= (ax != 0 && ax == mainAx) ? 2 : 1;
                if (r < 0) return b;
            }
            return last;
        }

        /// <summary>ChallengeCards.Deal (最大 2 枚)。 返り値 = 配った枚数 (0..2)。</summary>
        public static int Deal(ref RunSt s, int tier, ArrayView<int> RT, ArrayView<ulong> RKTable,
            out int d0, out int b0, out int d1, out int b1)
        {
            d0 = b0 = d1 = b1 = -1;
            if (tier >= SinTier)
            {
                int s1 = DrawSin(ref s, RKTable, -1);
                int s2 = s1 >= 0 ? DrawSin(ref s, RKTable, s1) : -1;
                int n = 0;
                if (s1 >= 0) { d0 = s1; n++; }
                if (s2 >= 0) { d1 = s2; n++; }
                return n;
            }
            int x1 = DrawDeb(ref s, RKTable, tier, -1, FamNone);
            int x2 = -1;
            if (x1 >= 0)
            {
                x2 = DrawDeb(ref s, RKTable, tier, x1, DebFam(x1));
                if (x2 < 0) x2 = DrawDeb(ref s, RKTable, tier, x1, FamNone);
            }
            int y1 = DrawBuff(ref s, RT, RKTable, -1, true);
            int y2 = y1 >= 0 ? DrawBuff(ref s, RT, RKTable, y1, false) : -1;
            int nc = 0;
            if (x1 >= 0 && y1 >= 0) { d0 = x1; b0 = y1; nc++; }
            if (x2 >= 0 && y2 >= 0)
            {
                if (nc == 0) { d0 = x2; b0 = y2; } else { d1 = x2; b1 = y2; }
                nc++;
            }
            return nc;
        }

        /// <summary>BotHooks.ChooseChallengeByAxis (BotHooks.cs:73-96)。</summary>
        public static int BotChoice(ref RunSt s, int tier, int d0, int b0, int d1, int b1, int nc, ArrayView<int> RT)
        {
            if (nc <= 1) return 0;
            int shCnt = LootPool.CountAxisOwned(ref s, 6, RT);
            int poCnt = LootPool.CountAxisOwned(ref s, 3, RT);
            int roCnt = LootPool.CountAxisOwned(ref s, 8, RT);
            int totCons = tier >= SinTier ? RunStOps.TotalCons(ref s) : 0;
            int passives = s.nfx + s.junk.n;
            int ax0 = tier < SinTier ? BufAxis(b0) : 0;
            int ax1 = tier < SinTier ? BufAxis(b1) : 0;
            float bs0 = ax0 != 0 ? (float)LootPool.CountAxisOwned(ref s, ax0, RT) : 1f;
            float bs1 = ax1 != 0 ? (float)LootPool.CountAxisOwned(ref s, ax1, RT) : 1f;
            float sc0 = ScoreBotScalar(tier, d0, bs0, s.coins, s.php, s.pmax, passives, shCnt, poCnt, roCnt, totCons);
            float sc1 = ScoreBotScalar(tier, d1, bs1, s.coins, s.php, s.pmax, passives, shCnt, poCnt, roCnt, totCons);
            return sc1 > sc0 ? 1 : 0;   // 同点は先頭 (厳密 >)
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static float ScoreBotScalar(int tier, int d, float bufScore, int coins, int php, int pmax, int passives, int shCnt, int poCnt, int roCnt, int totCons)
        {
            if (tier >= SinTier)
            {
                float sp = 0f;
                switch (d)
                {
                    case S_Wrath:
                        sp = -6.5f;
                        if (pmax > 0 && php * 10 < pmax * 8) sp = FX.Sub(sp, 2.0f);
                        break;
                    case S_Pride:
                        sp = -5.5f;
                        if (shCnt >= 2) sp = FX.Sub(sp, 4.0f);
                        break;
                    case S_Gluttony:
                        sp = -6.5f;
                        if (pmax < 150) sp = FX.Sub(sp, 2.0f);
                        break;
                    case S_Envy:
                        sp = -5.5f;
                        if (shCnt + poCnt >= 4) sp = FX.Sub(sp, 1.5f);
                        break;
                    case S_Sloth:
                        sp = -5.5f;
                        break;
                    case S_Greed:
                        sp = FX.Sub(-1.0f, FX.Div((float)coins, 60f));
                        sp = FX.Sub(sp, FX.Mul((float)totCons, 0.8f));
                        sp = FX.Sub(sp, FX.Mul((float)passives, 0.10f));
                        break;
                    case S_Lust:
                        sp = -3.5f;
                        if (roCnt >= 3) sp = FX.Sub(sp, 3.0f);
                        break;
                }
                return sp;
            }
            float pen = 0f;
            switch (d)
            {
                case D_EnemyAtk:  pen = tier == 3 ? -9.0f : (tier == 2 ? -6.5f : -3.5f); break;
                case D_Twin:      pen = tier == 3 ? -8.5f : -6.0f; break;
                case D_Opener:    pen = tier == 3 ? -7.0f : -4.5f; break;
                case D_Heal:      pen = tier == 3 ? -7.5f : (tier == 2 ? -4.5f : -2.5f); break;
                case D_Regen:
                    pen = tier == 3 ? -5.5f : -3.5f;
                    if (shCnt + poCnt >= 3) pen = FX.Sub(pen, 1.5f);
                    break;
                case D_Deadline:  pen = tier == 3 ? -6.5f : (tier == 2 ? -5.0f : -2.5f); break;
                case D_Steel:     pen = tier == 3 ? -6.5f : (tier == 2 ? -4.5f : -2.5f); break;
                case D_EnemyHp:   pen = tier == 3 ? -4.5f : (tier == 2 ? -3.0f : -1.5f); break;
                case D_Heavy:     pen = tier == 3 ? -4.5f : (tier == 2 ? -2.5f : -1.5f); break;
                case D_Clog:      pen = tier == 3 ? -6.5f : (tier == 2 ? -3.5f : -2.0f); break;
                case D_Bag:       pen = tier == 3 ? -3.5f : (tier == 2 ? -3.0f : -1.5f); break;
                case D_Price:     pen = tier == 3 ? -5.0f : (tier == 2 ? -3.5f : -2.0f); break;
                case D_Ukemi:     pen = tier == 3 ? -3.5f : -2.5f; break;
                case D_Money:
                    pen = tier == 3 ? -4.0f : (tier == 2 ? -2.5f : -1.5f);
                    if (coins >= 120) pen = FX.Sub(pen, 1.5f);
                    break;
                case D_Lowball:   pen = tier == 2 ? -2.5f : -1.5f; break;
                case D_HeavyDice:
                    pen = tier == 3 ? -3.0f : (tier == 2 ? -2.0f : -1.0f);
                    if (roCnt >= 4) pen = FX.Sub(pen, 1.0f);
                    break;
            }
            return FX.Add(FX.Mul(bufScore, 0.6f), pen);
        }

        /// <summary>GameManager.TakeChallengeCard (即時効果: SinGreed 全没収 / SinGluttony 最大HP-35% / MaxHp 最大HP+N%)。</summary>
        public static void TakeCard(ref RunSt s, int tier, int debOrSin, int buf)
        {
            if (tier >= SinTier)
            {
                if (debOrSin >= 0 && debOrSin < SinCount)
                {
                    SetSin(ref s.chal, debOrSin);
                    if (debOrSin == S_Greed)
                    {
                        s.coins = 0;
                        s.cons0 = 0UL; s.cons1 = 0UL; s.cons2 = 0UL; s.cons3 = 0UL;
                    }
                    else if (debOrSin == S_Gluttony)
                    {
                        int cut = FX.RoundEven(FX.Div(FX.Mul((float)s.pmax, SinV2(S_Gluttony)), 100f));
                        if (cut < 1) cut = 1;
                        s.pmax -= cut;
                        if (s.pmax < 1) s.pmax = 1;
                        if (s.php > s.pmax) s.php = s.pmax;
                    }
                }
                return;
            }
            if (debOrSin >= 0 && debOrSin < DebCount) SetDebTier(ref s.chal, debOrSin, tier);
            if (buf >= 0 && buf < BufCount)
            {
                SetBufTier(ref s.chal, buf, tier);
                if (buf == B_MaxHp)
                {
                    int add = FX.Ceil(FX.Div(FX.Mul((float)s.pmax, BufV(B_MaxHp, tier)), 100f));
                    if (add < 1) add = 1;
                    s.pmax += add;
                    s.php += add;
                }
            }
        }

        /// <summary>GameManager.ApplyEntryHeal (GameManager.Challenge.cs:21-29)。 diff==0 なら通常通り全快。</summary>
        public static void ApplyEntryHeal(ref RunSt s)
        {
            if (s.php >= s.pmax) return;
            if (s.chal.diff == 0) { s.php = s.pmax; return; }
            float mul = HealMul(s.chal.debT, s.chal.bufT, s.chal.sinBits);
            int before = s.php;
            int after = before + FX.RoundEven(FX.Mul((float)(s.pmax - before), mul));
            if (after > s.pmax) after = s.pmax;
            if (after < 0) after = 0;
            s.php = after;
        }

        /// <summary>GameManager.Floor.cs:31-37 通行料 (Money: ConfirmFloorClear の AdvanceFloor より前・切り上げ)。</summary>
        public static void ApplyFloorToll(ref RunSt s)
        {
            if (s.chal.diff == 0 || s.coins <= 0) return;
            float toll = MoneyTollPct(s.chal.debT);
            if (toll <= 0f) return;
            int paid = FX.Ceil(FX.Mul((float)s.coins, FX.Div(toll, 100f)));
            s.coins -= paid;
            if (s.coins < 0) s.coins = 0;
        }

        /// <summary>終局進捗を s.chal.prog へ記録 (GtrjRunDisk.reserved 用・diff==0 では何もしない)。</summary>
        public static void RecordCombatProg(ref RunSt s, int isVesca, int vStage, int ehp, int emax, int isBoss, int won)
        {
            if (s.chal.diff == 0) return;
            int p = s.chal.prog;
            int dmgPct = emax > 0 ? FX.RoundEven(FX.Mul(100f, FX.Div((float)(emax - (ehp > 0 ? ehp : 0)), (float)emax))) : 0;
            if (dmgPct < 0) dmgPct = 0; else if (dmgPct > 100) dmgPct = 100;
            if (isVesca != 0)
            {
                p |= 1;   // reachedVesca
                int vp = won != 0 ? 100 : ((vStage > 0 ? (vStage - 1) : 0) * 25 + (dmgPct + 2) / 4);
                if (vp < 0) vp = 0; else if (vp > 100) vp = 100;
                int prevVp = (p >> 1) & 0x7F;
                if (vp > prevVp) p = (p & ~(0x7F << 1)) | (vp << 1);
            }
            if (won == 0)
            {
                if (isBoss != 0) p |= (1 << 8); else p &= ~(1 << 8);
                p = (p & ~(0x7F << 9)) | ((dmgPct & 0x7F) << 9);
            }
            s.chal.prog = p;
        }

        /// <summary>GtrjRunDisk.reserved 32-bit パック (diff==0 では厳密に 0)。</summary>
        public static uint PackGtrjReserved(ref RunSt s, int wonRun)
        {
            if (s.chal.diff == 0) return 0U;
            int p = s.chal.prog;
            int reachedV = (p & 1) | (s.riftLeftOpen != 0 ? 1 : 0);
            int vProg = wonRun != 0 ? 100 : ((p >> 1) & 0x7F);
            int diedBoss = wonRun != 0 ? 0 : ((p >> 8) & 1);
            int lastDmg = wonRun != 0 ? 100 : ((p >> 9) & 0x7F);
            int sinId = SinId(s.chal.sinBits);
            return (uint)(s.chal.diff & 0xFF)
                 | ((uint)(reachedV & 1) << 8)
                 | ((uint)(vProg & 0x7F) << 9)
                 | ((uint)(diedBoss & 1) << 16)
                 | ((uint)(lastDmg & 0x7F) << 17)
                 | ((uint)(sinId & 0xFF) << 24);
        }

        // =====================================================================
        //  CPU 専用キャプチャ (RunRefHarness / CmbSt 突き合わせ用)
        // =====================================================================
        static int DebIndexOf(string kind)
        {
            switch (kind)
            {
                case "eatk": return D_EnemyAtk; case "heavy": return D_Heavy; case "twin": return D_Twin; case "opener": return D_Opener;
                case "ehp": return D_EnemyHp; case "steel": return D_Steel; case "regen": return D_Regen; case "ukemi": return D_Ukemi;
                case "deadline": return D_Deadline; case "hdice": return D_HeavyDice; case "clog": return D_Clog; case "heal": return D_Heal;
                case "price": return D_Price; case "money": return D_Money; case "lowball": return D_Lowball; case "bag": return D_Bag;
                default: return -1;
            }
        }

        static int SinIndexOf(string kind)
        {
            switch (kind)
            {
                case "sin_pride": return S_Pride; case "sin_envy": return S_Envy; case "sin_greed": return S_Greed;
                case "sin_wrath": return S_Wrath; case "sin_sloth": return S_Sloth; case "sin_gluttony": return S_Gluttony;
                case "sin_lust": return S_Lust; default: return -1;
            }
        }

        static int BufIndexOf(string kind)
        {
            switch (kind)
            {
                case "charge": return B_Charge; case "poison": return B_Poison; case "shield": return B_Shield; case "bleed": return B_Bleed;
                case "heat": return B_Heat; case "crit": return B_Crit; case "deck": return B_Deck; case "role": return B_Role;
                case "blade": return B_Blade; case "maxhp": return B_MaxHp; case "healup": return B_HealUp; case "regular": return B_Regular;
                case "pursuit": return B_Pursuit; case "appraise": return B_Appraise; default: return -1;
            }
        }

        public static ChalSt CaptureFromRun(GameLoop.RunState run, int chalRngCnt = 0)
        {
            if (run == null) return default;
            int d = run.challengeDifficulty;
            if (d <= 0 && (run.challengePicks == null || run.challengePicks.Count == 0)) return default;
            ChalSt c = default;
            c.diff = d;
            c.cRng = chalRngCnt;
            if (run.challengePicks != null)
            {
                foreach (var p in run.challengePicks)
                {
                    MetaProgression.ChallengeCards.Split(p, out var dc, out var bc);
                    if (dc != null)
                    {
                        int si = SinIndexOf(dc.kind);
                        if (si >= 0) SetSin(ref c, si);
                        else { int di = DebIndexOf(dc.kind); if (di >= 0) SetDebTier(ref c, di, dc.tier); }
                    }
                    if (bc != null) { int bi = BufIndexOf(bc.kind); if (bi >= 0) SetBufTier(ref c, bi, bc.tier); }
                }
            }
            return c;
        }
    }
}
