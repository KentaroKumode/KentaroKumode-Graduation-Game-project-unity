// 段取り 5 (流れ A): 戦闘の外の決定論的乱数 (GameRng 写し・連番なしキー別カウンタ) と .NET 8 互換 System.Random (CompatPrng)。
// 展開されない関数に ref RunSt / ref RunRngSt を渡さない (ILGPU 1.5.3 制約)。
using System;
using ILGPU;

namespace GpuSim
{
    /// <summary>戦闘の外の GameRng キー番号表。 0..CountUnindexed-1 は連番なし (RunRngSt にカウンタを持つ)、 それ以降は連番あり。</summary>
    public static class RK
    {
        // ── 連番なしキー (0..63: RunRngSt の 16×ulong = 64×ushort カウンタ) ──
        public const int AutoRunner1           = 0;   // "AutoRunner.1" (職業抽選)
        public const int MetaTacticKnife       = 1;   // "meta.tacticKnife"
        public const int GameManager1          = 2;   // "GameManager.1" (戦闘ドロップ判定)
        public const int GameManager4          = 3;   // "GameManager.4" (強盗金)
        public const int GameManager5          = 4;   // "GameManager.5" (ランダム秘宝喪失)
        public const int GameManager8          = 5;   // "GameManager.8" (報酬相方候補)
        public const int ToilChestEmpty        = 6;   // "toil.chestEmpty"
        public const int TreasureKind          = 7;   // "treasure.kind"
        public const int PlunderDrop           = 8;   // "plunder.drop"
        public const int ValorEliteDrop        = 9;   // "valor.eliteDrop"
        public const int TerminalReward        = 10;  // "terminal.reward"
        public const int TerminalShop          = 11;  // "terminal.shop"
        public const int EventTerminal         = 12;  // "event.terminal"
        public const int EventDb1              = 13;  // "EventDatabase.1"
        public const int EventDb2              = 14;  // "EventDatabase.2"
        public const int EventObservatory      = 15;  // "event.observatory"
        public const int EventDieSwap          = 16;  // "event.dieSwap"
        public const int EventExec1            = 17;  // "EventEffectExecutor.1"
        public const int EventDieRoll          = 18;  // "event.dieRoll"
        public const int EnemyPreferNew        = 19;  // "enemy.preferNew" (連番なし版)
        public const int EnemyPickNew          = 20;  // "enemy.pickNew" (連番なし版)
        public const int EnemyPick             = 21;  // "enemy.pick" (連番なし版)
        public const int Rwp1                  = 22;  // "RarityWeightedPicker.1"
        public const int Rwp2                  = 23;  // "RarityWeightedPicker.2"
        public const int Rwp3                  = 24;  // "RarityWeightedPicker.3"
        public const int Rwp4                  = 25;  // "RarityWeightedPicker.4"
        // 店 (ShopManager)
        public const int ShopConsTier          = 26;  // "shop.consTier"
        public const int ShopPrice             = 27;  // "shop.price"
        public const int ShopConsFamily        = 28;  // "shop.consFamily"
        public const int ShopOldLetter         = 29;  // "shop.oldLetter"
        public const int ShopConsTactic        = 30;  // "shop.consTactic"
        public const int ShopYokyo             = 31;  // "shop.yokyo"
        public const int ShopDance             = 32;  // "shop.dance"
        public const int ShopPickAny           = 33;  // "shop.pickAny"
        public const int ShopRarity            = 34;  // "shop.rarity"
        public const int ShopSellPrice         = 35;  // "shop.sellPrice"
        // AxisPool (経路別 .cat / .axis / .pick)
        public const int ShopAxisCat           = 36;  // "shop.axis.cat"
        public const int ShopAxisAx            = 37;  // "shop.axis.axis"
        public const int StartAxisCat          = 38;  // "start.axis.cat"
        public const int StartAxisAx           = 39;  // "start.axis.axis"
        public const int TreasureAxisCat       = 40;  // "treasure.axis.cat"
        public const int TreasureAxisAx        = 41;  // "treasure.axis.axis"
        public const int ExchangeAxisCat       = 42;  // "exchange.axis.cat"
        public const int ExchangeAxisAx        = 43;  // "exchange.axis.axis"
        public const int RewardAxisCat         = 44;  // "reward.axis.cat"
        public const int RewardAxisAx          = 45;  // "reward.axis.axis"
        public const int RewardAxisPick        = 46;  // "reward.axis.pick"
        public const int RewardEliteAxisCat    = 47;  // "reward.elite.axis.cat"
        public const int RewardEliteAxisAx     = 48;  // "reward.elite.axis.axis"
        public const int RewardEliteAxisPick   = 49;  // "reward.elite.axis.pick"
        public const int RewardBossAxisCat     = 50;  // "reward.boss.axis.cat"
        public const int RewardBossAxisAx      = 51;  // "reward.boss.axis.axis"
        public const int RewardBossAxisPick    = 52;  // "reward.boss.axis.pick"
        public const int EventAxisCat          = 53;  // "event.axis.cat"
        public const int EventAxisAx           = 54;  // "event.axis.axis"
        public const int BonusAxisCat          = 55;  // "bonus.axis.cat"
        public const int BonusAxisAx           = 56;  // "bonus.axis.axis"
        // SwordDanceSet / DiePassives / SampleBox
        public const int TreasureDance         = 57;  // "treasure.dance"
        public const int TreasureDancePick     = 58;  // "treasure.dance.pick"
        public const int ExchangeDance         = 59;  // "exchange.dance"
        public const int ExchangeDancePick     = 60;  // "exchange.dance.pick"
        public const int EventCurse            = 61;  // "event.curse"
        public const int EventCursePick        = 62;  // "event.curse.pick"
        public const int LinkSampleBox         = 63;  // "link.sampleBox"

        public const int CountUnindexed        = 64;

        // ── 連番ありキー (カウンタ不要・64..) ──
        public const int AutoRunPersona        = 64;  // "autorun.persona"
        public const int AutoRunEventTiebreak  = 65;  // "autorun.eventTiebreak"
        public const int EncounterPreset       = 66;  // "encounter.preset"
        public const int BossPool              = 67;  // "boss.pool"
        public const int GateRelic             = 68;  // "gate.relic"
        public const int ShopShuffle           = 69;  // "shop.shuffle"
        public const int ShopDiscount          = 70;  // "shop.discount"
        public const int MapEliteUpgrade       = 71;  // "map.eliteUpgrade"
        public const int MapFree               = 72;  // "map.free"
        public const int MapFreeStorm          = 73;  // "map.free.storm"
        public const int MapFreeStormBoss      = 74;  // "map.free.storm.boss"
        public const int MapFreeFoe            = 75;  // "map.free.foe"
        public const int MapFreeWeather        = 76;  // "map.free.weather"
        public const int MapFreeSand           = 77;  // "map.free.sand"
        // 〈呪物の賽〉の連番なしキー (数えは RunSt.drv.cc*・CurseGpu)。 "<key>.curse" / "<key>.curse.pick" を start・bonus・treasure・reward・reward.elite・reward.boss・exchange の順に
        public const int CurseStart            = 78;
        public const int ChallengeCard         = 92;  // "challenge_card" (数えは RunSt.chal.cRng)
        public const int TotalKeys             = 93;

        public static readonly string[] KeyNames = new string[TotalKeys]
        {
            "AutoRunner.1", "meta.tacticKnife", "GameManager.1", "GameManager.4", "GameManager.5", "GameManager.8",
            "toil.chestEmpty", "treasure.kind", "plunder.drop", "valor.eliteDrop",
            "terminal.reward", "terminal.shop", "event.terminal",
            "EventDatabase.1", "EventDatabase.2", "event.observatory", "event.dieSwap", "EventEffectExecutor.1", "event.dieRoll",
            "enemy.preferNew", "enemy.pickNew", "enemy.pick",
            "RarityWeightedPicker.1", "RarityWeightedPicker.2", "RarityWeightedPicker.3", "RarityWeightedPicker.4",
            "shop.consTier", "shop.price", "shop.consFamily", "shop.oldLetter", "shop.consTactic",
            "shop.yokyo", "shop.dance", "shop.pickAny", "shop.rarity", "shop.sellPrice",
            "shop.axis.cat", "shop.axis.axis", "start.axis.cat", "start.axis.axis",
            "treasure.axis.cat", "treasure.axis.axis", "exchange.axis.cat", "exchange.axis.axis",
            "reward.axis.cat", "reward.axis.axis", "reward.axis.pick",
            "reward.elite.axis.cat", "reward.elite.axis.axis", "reward.elite.axis.pick",
            "reward.boss.axis.cat", "reward.boss.axis.axis", "reward.boss.axis.pick",
            "event.axis.cat", "event.axis.axis", "bonus.axis.cat", "bonus.axis.axis",
            "treasure.dance", "treasure.dance.pick", "exchange.dance", "exchange.dance.pick",
            "event.curse", "event.curse.pick", "link.sampleBox",
            // 連番あり
            "autorun.persona", "autorun.eventTiebreak", "encounter.preset", "boss.pool", "gate.relic",
            "shop.shuffle", "shop.discount", "map.eliteUpgrade",
            "map.free", "map.free.storm", "map.free.storm.boss", "map.free.foe", "map.free.weather", "map.free.sand",
            "start.curse", "start.curse.pick", "bonus.curse", "bonus.curse.pick", "treasure.curse", "treasure.curse.pick",
            "reward.curse", "reward.curse.pick", "reward.elite.curse", "reward.elite.curse.pick", "reward.boss.curse", "reward.boss.curse.pick",
            "exchange.curse", "exchange.curse.pick",
            "challenge_card",
        };

        public static ulong[] BuildFnvTable()
        {
            var arr = new ulong[TotalKeys];
            for (int i = 0; i < TotalKeys; i++) arr[i] = SimTables.Fnv(KeyNames[i]);
            return arr;
        }
    }

    /// <summary>ラン単位の乱数状態 (塩 + 連番なし 64 キーの ushort カウンタ = 136 B)。</summary>
    public struct RunRngSt
    {
        public ulong salt;
        public ulong c0, c1, c2, c3, c4, c5, c6, c7;
        public ulong c8, c9, c10, c11, c12, c13, c14, c15;
        public int over;   // カウンタ 65535 超過の見張り
    }

    public static class RunRng
    {
        public static void Init(ref RunRngSt r, ulong master, int runIndex)
        {
            r = default;
            r.salt = SimKernel.Salt(master, runIndex);
        }

        public static int GetCnt(ref RunRngSt r, int k)
        {
            int w = k >> 2, sh = (k & 3) << 4;
            ulong v = w switch
            {
                0 => r.c0, 1 => r.c1, 2 => r.c2, 3 => r.c3,
                4 => r.c4, 5 => r.c5, 6 => r.c6, 7 => r.c7,
                8 => r.c8, 9 => r.c9, 10 => r.c10, 11 => r.c11,
                12 => r.c12, 13 => r.c13, 14 => r.c14, _ => r.c15
            };
            return (int)((v >> sh) & 0xFFFFUL);
        }

        public static void SetCnt(ref RunRngSt r, int k, int val)
        {
            if (val > 0xFFFF) { r.over = 1; val = 0xFFFF; }
            int w = k >> 2, sh = (k & 3) << 4;
            ulong mask = ~(0xFFFFUL << sh);
            ulong bits = ((ulong)(uint)val & 0xFFFFUL) << sh;
            switch (w)
            {
                case 0: r.c0 = (r.c0 & mask) | bits; break;
                case 1: r.c1 = (r.c1 & mask) | bits; break;
                case 2: r.c2 = (r.c2 & mask) | bits; break;
                case 3: r.c3 = (r.c3 & mask) | bits; break;
                case 4: r.c4 = (r.c4 & mask) | bits; break;
                case 5: r.c5 = (r.c5 & mask) | bits; break;
                case 6: r.c6 = (r.c6 & mask) | bits; break;
                case 7: r.c7 = (r.c7 & mask) | bits; break;
                case 8: r.c8 = (r.c8 & mask) | bits; break;
                case 9: r.c9 = (r.c9 & mask) | bits; break;
                case 10: r.c10 = (r.c10 & mask) | bits; break;
                case 11: r.c11 = (r.c11 & mask) | bits; break;
                case 12: r.c12 = (r.c12 & mask) | bits; break;
                case 13: r.c13 = (r.c13 & mask) | bits; break;
                case 14: r.c14 = (r.c14 & mask) | bits; break;
                default: r.c15 = (r.c15 & mask) | bits; break;
            }
        }

        public static ulong Draw(ref RunRngSt r, ArrayView<ulong> K, int kid)
        {
            int idx = GetCnt(ref r, kid);
            SetCnt(ref r, kid, idx + 1);
            return SimKernel.Draw(r.salt, K[kid], idx);
        }

        public static ulong DrawIdx(ulong salt, ArrayView<ulong> K, int kid, int idx)
            => SimKernel.Draw(salt, K[kid], idx);

        public static int Range(ref RunRngSt r, ArrayView<ulong> K, int kid, int lo, int hi)
            => hi <= lo ? lo : SimKernel.Range(lo, hi, Draw(ref r, K, kid));

        public static int RangeIdx(ulong salt, ArrayView<ulong> K, int kid, int idx, int lo, int hi)
            => hi <= lo ? lo : SimKernel.Range(lo, hi, DrawIdx(salt, K, kid, idx));

        public static float Value(ref RunRngSt r, ArrayView<ulong> K, int kid)
            => (Draw(ref r, K, kid) >> 40) / 16777216f;

        public static float ValueIdx(ulong salt, ArrayView<ulong> K, int kid, int idx)
            => (DrawIdx(salt, K, kid, idx) >> 40) / 16777216f;

        public static bool Chance(ref RunRngSt r, ArrayView<ulong> K, int kid, float p)
            => Value(ref r, K, kid) < p;
    }

    /// <summary>.NET 8 のシード付き System.Random (Net5CompatSeedImpl / Knuth 減算法) の GPU 互換写し (fixed 不使用)。
    /// 起動時に CompatPrng.SelfTest() で 10,000 回ビット一致を確かめる。</summary>
    public struct CompatPrng
    {
        public int inext, inextp;
        public ulong s0, s1, s2, s3, s4, s5, s6, s7, s8, s9, s10, s11, s12, s13;
        public ulong s14, s15, s16, s17, s18, s19, s20, s21, s22, s23, s24, s25, s26, s27;

        const int MBIG = int.MaxValue;
        const int MSEED = 161803398;

        public static int GetS(ref CompatPrng p, int i)
        {
            ulong w = (i >> 1) switch
            {
                0 => p.s0, 1 => p.s1, 2 => p.s2, 3 => p.s3, 4 => p.s4, 5 => p.s5, 6 => p.s6,
                7 => p.s7, 8 => p.s8, 9 => p.s9, 10 => p.s10, 11 => p.s11, 12 => p.s12, 13 => p.s13,
                14 => p.s14, 15 => p.s15, 16 => p.s16, 17 => p.s17, 18 => p.s18, 19 => p.s19, 20 => p.s20,
                21 => p.s21, 22 => p.s22, 23 => p.s23, 24 => p.s24, 25 => p.s25, 26 => p.s26, _ => p.s27
            };
            return (int)((i & 1) == 0 ? (w & 0xFFFFFFFFUL) : (w >> 32));
        }

        public static void SetS(ref CompatPrng p, int i, int v)
        {
            int sh = (i & 1) << 5;
            ulong mask = ~(0xFFFFFFFFUL << sh);
            ulong bits = ((ulong)(uint)v) << sh;
            switch (i >> 1)
            {
                case 0: p.s0 = (p.s0 & mask) | bits; break; case 1: p.s1 = (p.s1 & mask) | bits; break;
                case 2: p.s2 = (p.s2 & mask) | bits; break; case 3: p.s3 = (p.s3 & mask) | bits; break;
                case 4: p.s4 = (p.s4 & mask) | bits; break; case 5: p.s5 = (p.s5 & mask) | bits; break;
                case 6: p.s6 = (p.s6 & mask) | bits; break; case 7: p.s7 = (p.s7 & mask) | bits; break;
                case 8: p.s8 = (p.s8 & mask) | bits; break; case 9: p.s9 = (p.s9 & mask) | bits; break;
                case 10: p.s10 = (p.s10 & mask) | bits; break; case 11: p.s11 = (p.s11 & mask) | bits; break;
                case 12: p.s12 = (p.s12 & mask) | bits; break; case 13: p.s13 = (p.s13 & mask) | bits; break;
                case 14: p.s14 = (p.s14 & mask) | bits; break; case 15: p.s15 = (p.s15 & mask) | bits; break;
                case 16: p.s16 = (p.s16 & mask) | bits; break; case 17: p.s17 = (p.s17 & mask) | bits; break;
                case 18: p.s18 = (p.s18 & mask) | bits; break; case 19: p.s19 = (p.s19 & mask) | bits; break;
                case 20: p.s20 = (p.s20 & mask) | bits; break; case 21: p.s21 = (p.s21 & mask) | bits; break;
                case 22: p.s22 = (p.s22 & mask) | bits; break; case 23: p.s23 = (p.s23 & mask) | bits; break;
                case 24: p.s24 = (p.s24 & mask) | bits; break; case 25: p.s25 = (p.s25 & mask) | bits; break;
                case 26: p.s26 = (p.s26 & mask) | bits; break; default: p.s27 = (p.s27 & mask) | bits; break;
            }
        }

        public static void Init(ref CompatPrng p, int seed)
        {
            p = default;
            int subtraction = (seed == int.MinValue) ? int.MaxValue : (seed < 0 ? -seed : seed);
            int mj = MSEED - subtraction;
            SetS(ref p, 55, mj);
            int mk = 1;
            int ii = 0;
            for (int i = 1; i < 55; i++)
            {
                if ((ii += 21) >= 55) ii -= 55;
                SetS(ref p, ii, mk);
                mk = mj - mk;
                if (mk < 0) mk += MBIG;
                mj = GetS(ref p, ii);
            }
            for (int k = 1; k < 5; k++)
            {
                for (int i = 1; i < 56; i++)
                {
                    int n = i + 30;
                    if (n >= 55) n -= 55;
                    int v = GetS(ref p, i) - GetS(ref p, 1 + n);
                    if (v < 0) v += MBIG;
                    SetS(ref p, i, v);
                }
            }
            p.inext = 0;
            p.inextp = 21;
        }

        public static int InternalSample(ref CompatPrng p)
        {
            int locINext = p.inext;
            int locINextp = p.inextp;
            if (++locINext >= 56) locINext = 1;
            if (++locINextp >= 56) locINextp = 1;
            int retVal = GetS(ref p, locINext) - GetS(ref p, locINextp);
            if (retVal == MBIG) retVal--;
            if (retVal < 0) retVal += MBIG;
            SetS(ref p, locINext, retVal);
            p.inext = locINext;
            p.inextp = locINextp;
            return retVal;
        }

        public static double Sample(ref CompatPrng p)
            => InternalSample(ref p) * (1.0 / MBIG);

        public static double NextDouble(ref CompatPrng p) => Sample(ref p);

        public static int Next(ref CompatPrng p) => InternalSample(ref p);

        public static int Next(ref CompatPrng p, int maxValue)
            => maxValue <= 0 ? 0 : (int)(Sample(ref p) * maxValue);

        public static int Next(ref CompatPrng p, int minValue, int maxValue)
        {
            long range = (long)maxValue - minValue;
            if (range <= int.MaxValue)
                return (int)(Sample(ref p) * range) + minValue;
            // 大レンジ (必要時)
            int r = InternalSample(ref p);
            bool neg = (InternalSample(ref p) % 2) == 0;
            if (neg) r = -r;
            double d = r;
            d += (int.MaxValue - 1);
            d /= 2 * (uint)int.MaxValue - 1;
            return (int)((long)(d * range) + minValue);
        }

        /// <summary>CPU 起動時の自己検査: System.Random(seed) と 10,000 回ビット一致を検証。</summary>
        public static int SelfTest()
        {
            int bad = 0;
            int[] seeds = { 0, 1, 42, -1234567, int.MinValue, int.MaxValue, 20261128 };
            for (int si = 0; si < seeds.Length; si++)
            {
                var sys = new System.Random(seeds[si]);
                CompatPrng gpu = default;
                Init(ref gpu, seeds[si]);
                for (int i = 0; i < 1500; i++)
                {
                    if (sys.Next() != Next(ref gpu)) bad++;
                    if (sys.Next(17) != Next(ref gpu, 17)) bad++;
                    if (sys.Next(-5, 25) != Next(ref gpu, -5, 25)) bad++;
                }
            }
            return bad;
        }
    }
}
