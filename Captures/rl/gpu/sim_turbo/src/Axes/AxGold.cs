// お金の軸 (段取り 5・流れ C): 戦闘の中で働く 6 品 (溶金の領主剣・爆破祭の小切手・幸運の硬貨・行商人の見本箱・研ぎ代の領収書・相場師の算盤) と
// 戦闘の外の 6 品 (登録のみ・効果は Run/ 配下)。
// 帯: Band.Gold = 256..287。
using ILGPU;
using ItemSystem.PassiveSkills.Effects;

namespace GpuSim
{
    public partial struct St
    {
        // お金の軸の欄 (戦闘中の状態・RunSt からの持ち込み値)
        public int gCoins, gShopSpent, gReceipt, gAbacus;
        public int gLucky, gSampleId, gConsCnt, gPairDie;
    }

    public static partial class AxGold
    {
        // 戦闘内 6 品
        public const int Sword   = Band.Gold + 0;   // 溶金の領主剣 (StatModifierEffect: OnPostRoll + OnPreDealDamage)
        public const int Blast   = Band.Gold + 1;   // 爆破祭の小切手 (OnBattleEnd)
        public const int Lucky   = Band.Gold + 2;   // 幸運の硬貨 (OnWired)
        public const int Sample  = Band.Gold + 3;   // 行商人の見本箱 (OnBattleStart / OnBattleEnd)
        public const int Receipt = Band.Gold + 4;   // 研ぎ代の領収書 (OnPostRoll)
        public const int Abacus  = Band.Gold + 5;   // 相場師の算盤 (OnTurnStart)
        // 戦闘外 6 品 (登録・見張り用)
        public const int Scale   = Band.Gold + 6;   // 戦果の天秤
        public const int Wax     = Band.Gold + 7;   // 黄金色の封蝋
        public const int Token   = Band.Gold + 8;   // 合札
        public const int Dish    = Band.Gold + 9;   // 銭皿
        public const int Pass    = Band.Gold + 10;  // 黄金の通行手形
        public const int Letter  = Band.Gold + 11;  // 目利きの紹介状

        // FNV-1a64("link.sampleBox") — 起動時に Tables で本物と一致を検証
        public const ulong FnvSampleBox = 0x2B7A3C2C5C4BD538UL;
        public const int SampleBoxPoolCount = 4;   // v4c: 木の護符・鉄の護符・鬼火の油・燐の油 (Tables で実測値と一致を検証)

        // 突き合わせ (--items gold / gold+) 用の決定論的シード (他軸・mix では 0)
        const ulong GoldSalt = 0x474F4C4453454544UL;
        public static int SeedCoins(int c)   => 50 + (int)(SimKernel.Mix(GoldSalt, (ulong)(long)c) % 451UL);        // 50..500G
        public static int SeedSpent(int c)   => 100 + (int)(SimKernel.Mix(GoldSalt ^ 1UL, (ulong)(long)c) % 401UL);  // 100..500G
        public static int SeedReceipt(int c) => 1 + (int)(SimKernel.Mix(GoldSalt ^ 2UL, (ulong)(long)c) % 4UL);      // 1..4
        public static int SeedAbacus(int c)  => 1 + (int)(SimKernel.Mix(GoldSalt ^ 3UL, (ulong)(long)c) % 6UL);      // 1..6

        public static void BeginBattle(ref St s, int combatIndex, ArrayView<int> T)
        {
            // お金の品を持っている時だけ戦闘前のラン値を詰める (他軸・mix への影響ゼロ)
            bool any = Fx.Owns(ref s, Sword) || Fx.Owns(ref s, Blast) || Fx.Owns(ref s, Lucky)
                    || Fx.Owns(ref s, Sample) || Fx.Owns(ref s, Receipt) || Fx.Owns(ref s, Abacus);
            if (!any) return;
            s.gCoins     = SeedCoins(combatIndex);
            s.gShopSpent = SeedSpent(combatIndex);
            s.gReceipt   = SeedReceipt(combatIndex);
            s.gAbacus    = SeedAbacus(combatIndex);
        }

        public static void Exec(int code, int trig, ref St s, ArrayView<int> T)
        {
            switch (code)
            {
                case Sword:   // 溶金の領主剣 (StatModifierEffect: OnPostRoll atk +2/100 spent, OnPreDealDamage dmgPct +10%/50 coins max 8 when hit)
                    if (trig == Fx.TPostRoll)
                    {
                        int n = s.gShopSpent / 100;
                        if (n > 0) s.atkBonus += 2 * n;
                    }
                    else if (trig == Fx.TPreDeal)
                    {
                        if (s.finalDmg > 0)
                        {
                            int n = s.gCoins / 50;
                            if (n > 8) n = 8;
                            if (n > 0)
                            {
                                if (s.outPool <= 0f) s.outPool = 1f;
                                s.outPool = FX.Add(s.outPool, FX.Mul(0.1f, (float)n));
                            }
                        }
                    }
                    return;

                case Blast:   // 爆破祭の小切手 (OnBattleEnd): 3 ターン以内に勝利でゴールド +6
                    if (s.ehp <= 0 && s.php > 0 && s.turn <= BlastPrize.Turns)
                        s.gCoins += BlastPrize.Gold;
                    return;

                case Lucky:   // 幸運の硬貨 (OnWired): 同じ出目 2 個以上のターンにゴールド +3 (1 戦闘最大 12G)
                    if (s.gPairDie != 0 && s.gLucky < LuckyCoin.MaxPerBattle)
                    {
                        int n = LuckyCoin.MaxPerBattle - s.gLucky;
                        if (n > LuckyCoin.Gold) n = LuckyCoin.Gold;
                        s.gLucky += n;
                        s.gCoins += n;
                    }
                    return;

                case Sample:  // 行商人の見本箱 (OnBattleStart / OnBattleEnd): 開幕消耗品 0 なら B/S 護符・油 1 個貸与・終了時返却
                    if (trig == Fx.TBattleStart)
                    {
                        if (s.gConsCnt == 0)
                        {
                            ulong h = SimKernel.Draw(s.salt, FnvSampleBox, 0);
                            s.gSampleId = 1 + SimKernel.Range(0, SampleBoxPoolCount, h);
                            s.gConsCnt = 1;
                            Fx.Mark(ref s, Sample);   // OnBattleStart は FireCore で Sig 判定されないため明示
                        }
                    }
                    else if (trig == Fx.TBattleEnd)
                    {
                        if (s.gSampleId > 0) { s.gSampleId = 0; if (s.gConsCnt > 0) s.gConsCnt--; }
                    }
                    return;

                case Receipt: // 研ぎ代の領収書 (OnPostRoll): 端子除去回数 × +2 基礎攻撃
                    if (s.gReceipt > 0) s.atkBonus += MacroReceipt.PerRemoval * s.gReceipt;
                    return;

                case Abacus:  // 相場師の算盤 (OnTurnStart, T1): 1T ブロック +3・初撃攻 +2 × 回数
                    if (s.turn == 1 && s.gAbacus > 0)
                    {
                        s.itemBlock += MacroAbacus.BlockPer * s.gAbacus;
                        s.firstHitBonus += MacroAbacus.AtkPer * s.gAbacus;
                    }
                    return;

                default: return;
            }
        }

        public static int Sig(ref St s, int h)
        {
            h = h * 31 + s.gCoins;
            h = h * 31 + s.gLucky;
            h = h * 31 + s.gSampleId;
            return h;
        }
    }
}
