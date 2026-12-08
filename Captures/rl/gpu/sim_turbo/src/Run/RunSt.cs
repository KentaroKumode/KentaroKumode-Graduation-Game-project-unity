// 段取り 5 (流れ A): 戦闘の外の固定長 GPU 構造体 RunSt。
// 持ち物 64 枠・山札 48 枚・消費 32 種・フラグ 64 bit・既出イベント 128 bit。
// 超過時は runOver フラグを立てて止める (黙って捨てない)。
// B/C/D の状態は MapSt / ShopSt / EvSt に分離。
using ILGPU;

namespace GpuSim
{
    public struct RunSt
    {
        // ── 基本進行 ──
        public int phase;               // GameManager.GamePhase 相当
        public int currentFloor;        // 画面に見せる層の番号 (0..5)
        public int depth;               // FloorPlan.DepthOf(currentFloor) = 0,1,3,5,6,7
        public int bossDefeated;        // bossDefeatedThisFloor (0/1)
        public int isRunActive;         // (0/1)
        public int playerClass;         // ClassType (0..3)
        public int lastBossId;          // 敵 ID (0 = なし)
        public int riftLeftOpen;        // (0/1)
        public int combatSeq;           // 戦闘通番
        public int totalBattles, totalWins, totalTurns;
        public int runOver;             // 見張り: 1=秘宝64超, 2=消耗品255超, 3=山札48超, 4=乱数カウンタ超, 5=マップ次数超

        // ── HP・資源 ──
        public int php, pmax, baseMaxHPAtRunStart;
        public int coins, coinsSpent;
        public int weaponMaterials;
        public int provision, provisionCap;
        public int gateFlaws;           // GateFlaw ビット (1=Repair, 2=Ignition, 4=Transfer)
        public int gateBoon;            // GateBoons 32-bit パック (0 = バフなし)
        public int lastStandActive;
        public int defeatedSaintGeorges;
        public int lostAtLayer7;
        public int convictionStage;
        public int layer6Unlocked, layer7Unlocked;
        public int lethalParrySuccessCount;
        public int crownProvisionLocked, madnessStack;

        // ── 装備・山札 ──
        public int equippedWeaponId;    // RunTables の Item ID (0 = なし)
        public int weaponPlus;
        public int equippedDiceId;      // RunTables の Die ID
        public ulong deck0, deck1, deck2, deck3, deck4, deck5;   // 96 枚 × 8 bit (端子 ID 0..255)
        public ulong deck6, deck7, deck8, deck9, deck10, deck11;
        public int deckCount;
        public int terminalWhetBonus;
        public int terminalExtraChoices;
        public int terminalShopRemovals;
        public int terminalUpgrades;

        // ── 持ち物 (80 枠 × 16 bit = 160 B・所持の順) ──
        public ulong fx0, fx1, fx2, fx3, fx4, fx5, fx6, fx7;
        public ulong fx8, fx9, fx10, fx11, fx12, fx13, fx14, fx15;
        public ulong fx16, fx17, fx18, fx19;
        public int nfx;

        // ── 所有 / 既取得 / 呪い提示 (各 512 bit = 64 B) ──
        public ulong own0, own1, own2, own3, own4, own5, own6, own7;
        public ulong seen0, seen1, seen2, seen3, seen4, seen5, seen6, seen7;
        public ulong cursed0, cursed1, cursed2, cursed3, cursed4, cursed5, cursed6, cursed7;

        // ── 消耗品 (32 種 × byte = 32 B) ──
        public ulong cons0, cons1, cons2, cons3;

        // ── 動的 4 枠ロック (4 × 8 bit) ──
        public uint lockedAxes;
        public int lockCount;

        // ── 戦闘外フラグ・時限・持続カウンタ ──
        public ulong ownedFlags;
        public ulong seenEv0, seenEv1;
        public ulong tBuff0, tBuff1;     // 時限バフ 16 種 × byte
        public ulong tDebuff0, tDebuff1; // 時限デバフ 16 種 × byte
        public int stepsSinceBattle;
        public int heavenlyCraftUpgrades;
        public int pulselessHeartShield;
        public int receiptRemovals;
        public int abacusStacks;
        public int tentDepth, tentUses;
        public int swordShopSpent;
        public int carriedShield;
        public int battleSpiritWins;
        public int layerNormalFights;
        public int pendingRinkaiCarryover;
        public int nextLootMinRarity;    // -1 = なし
        public int nextShopHalfPrice;
        public float nextShopPriceMul;
        public int nextRestHealBonusPct;
        public int philStoneUsed;
        public int oldLetterUsesSpent;
        public int roleGoldBonusPct;
        public int tilesThisFloor;
        public int shopRobberyDone;

        // ── 戦闘外消耗品の次戦持ち越し ──
        public int pendingConsShield, pendingConsShieldTurns;
        public int pendingConsDmgMultPct, pendingConsDmgMultTurns;
        public int pendingStarterFlags;  // 1=Polish, 2=Oath, 4=Dagger

        // ── 航行危険度履歴 ──
        public int blockSeenSum, blockSeenCount;
        public int fightDamageSum, fightCount;
        public int navTurns, navDealt, navTaken;

        // ── サブ状態 (A/B/C/D 分離) ──
        public RunRngSt rng;
        public MapSt map;
        public ShopSt shop;
        public EvSt ev;
        public JunkSt junk;   // [F-shop] 秘宝の並びに入った秘宝でない品 (宝箱の消耗品・ShopRef.cs)
        public PostSt post;   // [F-post] 戦闘の後 (HandleCombatEnd → 報酬) の局面をまたぐ状態 (PostCombat.cs)
        public TileSt tile;   // [F-tile] 小部屋・ランの始まり・層の入り・点の起動の局面をまたぐ状態 (TileSt.cs)
        public CmbSt cmb;   // [F-cmb] 戦闘のつなぎ (乱数の数え・嵐・戦闘の頭の前の値)
        public DrvSt drv;   // [F-run] 1 ラン通しの局面の切り替え (航行の BOT の状態・行・戦闘の受け渡し・RunDriverGpu.cs)
        public ChalSt chal; // 挑戦カード (難易度 0..10・diff==0 では全欄 0)
    }

    /// <summary>RunSt の固定長配列・ビット集合操作ヘルパ (すべてインライン・GPU 互換)。</summary>
    public static class RunStOps
    {
        public const int MaxFx = 80;
        public const int MaxDeck = 96;
        public const int MaxCons = 32;

        // ── 持ち物スロット (80 × 16 bit) ──
        public static int GetFx(ref RunSt s, int k)
        {
            int w = k >> 2, sh = (k & 3) << 4;
            ulong v = w switch
            {
                0 => s.fx0, 1 => s.fx1, 2 => s.fx2, 3 => s.fx3,
                4 => s.fx4, 5 => s.fx5, 6 => s.fx6, 7 => s.fx7,
                8 => s.fx8, 9 => s.fx9, 10 => s.fx10, 11 => s.fx11,
                12 => s.fx12, 13 => s.fx13, 14 => s.fx14, 15 => s.fx15,
                16 => s.fx16, 17 => s.fx17, 18 => s.fx18, _ => s.fx19
            };
            return (int)((v >> sh) & 0xFFFFUL);
        }

        public static void SetFx(ref RunSt s, int k, int id)
        {
            int w = k >> 2, sh = (k & 3) << 4;
            ulong mask = ~(0xFFFFUL << sh);
            ulong bits = ((ulong)(uint)id & 0xFFFFUL) << sh;
            switch (w)
            {
                case 0: s.fx0 = (s.fx0 & mask) | bits; break;
                case 1: s.fx1 = (s.fx1 & mask) | bits; break;
                case 2: s.fx2 = (s.fx2 & mask) | bits; break;
                case 3: s.fx3 = (s.fx3 & mask) | bits; break;
                case 4: s.fx4 = (s.fx4 & mask) | bits; break;
                case 5: s.fx5 = (s.fx5 & mask) | bits; break;
                case 6: s.fx6 = (s.fx6 & mask) | bits; break;
                case 7: s.fx7 = (s.fx7 & mask) | bits; break;
                case 8: s.fx8 = (s.fx8 & mask) | bits; break;
                case 9: s.fx9 = (s.fx9 & mask) | bits; break;
                case 10: s.fx10 = (s.fx10 & mask) | bits; break;
                case 11: s.fx11 = (s.fx11 & mask) | bits; break;
                case 12: s.fx12 = (s.fx12 & mask) | bits; break;
                case 13: s.fx13 = (s.fx13 & mask) | bits; break;
                case 14: s.fx14 = (s.fx14 & mask) | bits; break;
                case 15: s.fx15 = (s.fx15 & mask) | bits; break;
                case 16: s.fx16 = (s.fx16 & mask) | bits; break;
                case 17: s.fx17 = (s.fx17 & mask) | bits; break;
                case 18: s.fx18 = (s.fx18 & mask) | bits; break;
                default: s.fx19 = (s.fx19 & mask) | bits; break;
            }
        }

        // ── 512 bit ビット集合 (own / seen / cursed) ──
        public static bool GetBit512(ulong w0, ulong w1, ulong w2, ulong w3, ulong w4, ulong w5, ulong w6, ulong w7, int id)
        {
            if (id <= 0 || id >= 512) return false;
            ulong bit = 1UL << (id & 63);
            return (id >> 6) switch
            {
                0 => (w0 & bit) != 0, 1 => (w1 & bit) != 0, 2 => (w2 & bit) != 0, 3 => (w3 & bit) != 0,
                4 => (w4 & bit) != 0, 5 => (w5 & bit) != 0, 6 => (w6 & bit) != 0, _ => (w7 & bit) != 0
            };
        }

        public static bool Owns(ref RunSt s, int id)
            => GetBit512(s.own0, s.own1, s.own2, s.own3, s.own4, s.own5, s.own6, s.own7, id);

        public static void SetOwn(ref RunSt s, int id, bool on)
        {
            if (id <= 0 || id >= 512) return;
            ulong bit = 1UL << (id & 63);
            switch (id >> 6)
            {
                case 0: s.own0 = on ? (s.own0 | bit) : (s.own0 & ~bit); break;
                case 1: s.own1 = on ? (s.own1 | bit) : (s.own1 & ~bit); break;
                case 2: s.own2 = on ? (s.own2 | bit) : (s.own2 & ~bit); break;
                case 3: s.own3 = on ? (s.own3 | bit) : (s.own3 & ~bit); break;
                case 4: s.own4 = on ? (s.own4 | bit) : (s.own4 & ~bit); break;
                case 5: s.own5 = on ? (s.own5 | bit) : (s.own5 & ~bit); break;
                case 6: s.own6 = on ? (s.own6 | bit) : (s.own6 & ~bit); break;
                default: s.own7 = on ? (s.own7 | bit) : (s.own7 & ~bit); break;
            }
        }

        public static bool HasSeen(ref RunSt s, int id)
            => GetBit512(s.seen0, s.seen1, s.seen2, s.seen3, s.seen4, s.seen5, s.seen6, s.seen7, id);

        public static void SetSeen(ref RunSt s, int id)
        {
            if (id <= 0 || id >= 512) return;
            ulong bit = 1UL << (id & 63);
            switch (id >> 6)
            {
                case 0: s.seen0 |= bit; break; case 1: s.seen1 |= bit; break;
                case 2: s.seen2 |= bit; break; case 3: s.seen3 |= bit; break;
                case 4: s.seen4 |= bit; break; case 5: s.seen5 |= bit; break;
                case 6: s.seen6 |= bit; break; default: s.seen7 |= bit; break;
            }
        }

        public static bool IsCursed(ref RunSt s, int id)
            => GetBit512(s.cursed0, s.cursed1, s.cursed2, s.cursed3, s.cursed4, s.cursed5, s.cursed6, s.cursed7, id);

        public static void SetCursed(ref RunSt s, int id, bool on)
        {
            if (id <= 0 || id >= 512) return;
            ulong bit = 1UL << (id & 63);
            switch (id >> 6)
            {
                case 0: s.cursed0 = on ? (s.cursed0 | bit) : (s.cursed0 & ~bit); break;
                case 1: s.cursed1 = on ? (s.cursed1 | bit) : (s.cursed1 & ~bit); break;
                case 2: s.cursed2 = on ? (s.cursed2 | bit) : (s.cursed2 & ~bit); break;
                case 3: s.cursed3 = on ? (s.cursed3 | bit) : (s.cursed3 & ~bit); break;
                case 4: s.cursed4 = on ? (s.cursed4 | bit) : (s.cursed4 & ~bit); break;
                case 5: s.cursed5 = on ? (s.cursed5 | bit) : (s.cursed5 & ~bit); break;
                case 6: s.cursed6 = on ? (s.cursed6 | bit) : (s.cursed6 & ~bit); break;
                default: s.cursed7 = on ? (s.cursed7 | bit) : (s.cursed7 & ~bit); break;
            }
        }

        // ── 消耗品個数 (32 × byte) ──
        public static int GetCons(ref RunSt s, int cid)
        {
            if (cid < 0 || cid >= MaxCons) return 0;
            int sh = (cid & 7) << 3;
            ulong w = (cid >> 3) switch { 0 => s.cons0, 1 => s.cons1, 2 => s.cons2, _ => s.cons3 };
            return (int)((w >> sh) & 0xFFUL);
        }

        public static void SetCons(ref RunSt s, int cid, int cnt)
        {
            if (cid < 0 || cid >= MaxCons) return;
            if (cnt > 255) { s.runOver = 2; cnt = 255; }
            if (cnt < 0) cnt = 0;
            int sh = (cid & 7) << 3;
            ulong mask = ~(0xFFUL << sh);
            ulong bits = ((ulong)(uint)cnt & 0xFFUL) << sh;
            switch (cid >> 3)
            {
                case 0: s.cons0 = (s.cons0 & mask) | bits; break;
                case 1: s.cons1 = (s.cons1 & mask) | bits; break;
                case 2: s.cons2 = (s.cons2 & mask) | bits; break;
                default: s.cons3 = (s.cons3 & mask) | bits; break;
            }
        }

        public static void AddCons(ref RunSt s, int cid, int add = 1) => SetCons(ref s, cid, GetCons(ref s, cid) + add);

        static int SumBytes8(ulong w)
            => (int)((w & 0xFFUL) + ((w >> 8) & 0xFFUL) + ((w >> 16) & 0xFFUL) + ((w >> 24) & 0xFFUL)
                   + ((w >> 32) & 0xFFUL) + ((w >> 40) & 0xFFUL) + ((w >> 48) & 0xFFUL) + ((w >> 56) & 0xFFUL));

        public static int TotalCons(ref RunSt s)
            => SumBytes8(s.cons0) + SumBytes8(s.cons1) + SumBytes8(s.cons2) + SumBytes8(s.cons3);

        // ── 山札 (96 × byte) ──
        public static int GetDeck(ref RunSt s, int i)
        {
            int sh = (i & 7) << 3;
            ulong w = (i >> 3) switch { 0 => s.deck0, 1 => s.deck1, 2 => s.deck2, 3 => s.deck3, 4 => s.deck4, 5 => s.deck5, 6 => s.deck6, 7 => s.deck7, 8 => s.deck8, 9 => s.deck9, 10 => s.deck10, _ => s.deck11 };
            return (int)((w >> sh) & 0xFFUL);
        }

        public static void SetDeck(ref RunSt s, int i, int tid)
        {
            int sh = (i & 7) << 3;
            ulong mask = ~(0xFFUL << sh);
            ulong bits = ((ulong)(uint)tid & 0xFFUL) << sh;
            switch (i >> 3)
            {
                case 0: s.deck0 = (s.deck0 & mask) | bits; break;
                case 1: s.deck1 = (s.deck1 & mask) | bits; break;
                case 2: s.deck2 = (s.deck2 & mask) | bits; break;
                case 3: s.deck3 = (s.deck3 & mask) | bits; break;
                case 4: s.deck4 = (s.deck4 & mask) | bits; break;
                case 5: s.deck5 = (s.deck5 & mask) | bits; break;
                case 6: s.deck6 = (s.deck6 & mask) | bits; break;
                case 7: s.deck7 = (s.deck7 & mask) | bits; break;
                case 8: s.deck8 = (s.deck8 & mask) | bits; break;
                case 9: s.deck9 = (s.deck9 & mask) | bits; break;
                case 10: s.deck10 = (s.deck10 & mask) | bits; break;
                default: s.deck11 = (s.deck11 & mask) | bits; break;
            }
        }

        public static void PushDeck(ref RunSt s, int tid)
        {
            if (s.deckCount >= MaxDeck) { s.runOver = 3; return; }
            SetDeck(ref s, s.deckCount++, tid);
        }

        public static void RemoveDeckAt(ref RunSt s, int idx)
        {
            if (idx < 0 || idx >= s.deckCount) return;
            for (int i = idx; i + 1 < s.deckCount; i++) SetDeck(ref s, i, GetDeck(ref s, i + 1));
            s.deckCount--;
            SetDeck(ref s, s.deckCount, 0);
        }

        // ── 動的 4 枠ロック ──
        public static int GetLockedAxis(ref RunSt s, int i) => (int)((s.lockedAxes >> (i << 3)) & 0xFFU);

        public static bool HasLockedAxis(ref RunSt s, int axId)
        {
            for (int i = 0; i < s.lockCount; i++) if (GetLockedAxis(ref s, i) == axId) return true;
            return false;
        }

        public static bool AddLockedAxis(ref RunSt s, int axId)
        {
            if (axId <= 0 || s.lockCount >= 4 || HasLockedAxis(ref s, axId)) return false;
            s.lockedAxes |= ((uint)(axId & 0xFF)) << (s.lockCount << 3);
            s.lockCount++;
            return true;
        }

        // ── フラグ / 既出イベント / 時限効果 ──
        public static bool HasFlag(ref RunSt s, int fid) => fid >= 0 && fid < 64 && (s.ownedFlags & (1UL << fid)) != 0;
        public static void SetFlag(ref RunSt s, int fid, bool on = true)
        {
            if (fid < 0 || fid >= 64) return;
            if (on) s.ownedFlags |= (1UL << fid); else s.ownedFlags &= ~(1UL << fid);
        }

        public static bool HasSeenEv(ref RunSt s, int eid)
            => eid >= 0 && eid < 128 && ((eid < 64 ? s.seenEv0 : s.seenEv1) & (1UL << (eid & 63))) != 0;
        public static void SetSeenEv(ref RunSt s, int eid)
        {
            if (eid < 0 || eid >= 128) return;
            if (eid < 64) s.seenEv0 |= (1UL << eid); else s.seenEv1 |= (1UL << (eid - 64));
        }

        public static int GetByte16(ulong w0, ulong w1, int i)
        {
            if (i < 0 || i >= 16) return 0;
            return (int)(((i < 8 ? w0 : w1) >> ((i & 7) << 3)) & 0xFFUL);
        }

        public static void SetByte16(ref ulong w0, ref ulong w1, int i, int v)
        {
            if (i < 0 || i >= 16) return;
            if (v < 0) v = 0; if (v > 255) v = 255;
            int sh = (i & 7) << 3;
            ulong mask = ~(0xFFUL << sh), bits = ((ulong)(uint)v) << sh;
            if (i < 8) w0 = (w0 & mask) | bits; else w1 = (w1 & mask) | bits;
        }

        public static int GetTimedBuff(ref RunSt s, int i) => GetByte16(s.tBuff0, s.tBuff1, i);
        public static void SetTimedBuff(ref RunSt s, int i, int v) => SetByte16(ref s.tBuff0, ref s.tBuff1, i, v);
        public static int GetTimedDebuff(ref RunSt s, int i) => GetByte16(s.tDebuff0, s.tDebuff1, i);
        public static void SetTimedDebuff(ref RunSt s, int i, int v) => SetByte16(ref s.tDebuff0, ref s.tDebuff1, i, v);
    }
}
