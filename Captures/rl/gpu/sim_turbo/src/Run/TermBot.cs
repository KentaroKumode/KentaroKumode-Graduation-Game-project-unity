// 段取り 5 (流れ F): 端子の BOT (AutoRunner.Terminals.cs:1686-1845 の写し)。 戦闘の報酬・店の棚の選び方 (ChooseTerminalReward)・素の点 (RewardBaseScore)・
// 抜く端子 (PruneTarget)・休憩の強化 (TryRestUpgradeTerminal の選び方)。 ペルソナは RawTier (itemPickMode = TierBased・型に合う端子は無い)・buyAxisFocus は空 (見張り)。
// すべてインライン (ref RunSt を展開されない関数に渡さない)。
using System;
using ILGPU;
using GameLoop;
using CombatSystem;

namespace GpuSim
{
    public static class BotK
    {
        public const int RejectBelow = 0, PerCard = 1, FreeSize = 2, MinAtkShare = 3, MinBlkShare = 4, AtkNeedBonus = 5, DilutePen = 6, DupPen = 7;
        public const int ShopReserve = 8, PruneBasicMin = 9, PruneNonBasicMin = 10, PruneAtkKeep = 11, PruneBlkKeep = 12;
        public const int AxisScoreLo = 13, AxisScoreBase = 14, AxisScoreStep = 15, AxisScoreMax = 16;
        public const int Count = 17;
    }

    public static class TermBotTables
    {
        /// <summary>RewardBaseScore の軸なしの値 (AutoRunner.Terminals.cs:1752-1764)。 軸の端子は TermBot.BaseScore が所持の数から出す。</summary>
        public static float BaseScoreNoAxis(TerminalDef d)
        {
            switch (d.baseId)
            {
                case TerminalIds.Retainer: return 2.0f;
                case TerminalIds.Heal: return 1.2f;
                case TerminalIds.DischargeTube: case TerminalIds.Breaker: return 1.3f;
                case TerminalIds.Switchboard: return 1.5f;
            }
            if (d.rare) return d.disposable ? 2.5f : 3f;
            return d.disposable ? 1.5f : 2f;
        }

        /// <summary>BOT の定数 (本物の private const をリフレクションで読む・写した式の前提も確かめる)。</summary>
        public static int[] BotConsts()
        {
            var t = typeof(AutoTest.AutoRunner);
            const System.Reflection.BindingFlags PS = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            float F(string n) => (float)t.GetField(n, PS).GetRawConstantValue();
            int I(string n) => (int)t.GetField(n, PS).GetRawConstantValue();
            var a = new int[BotK.Count];
            int B(float v) => BitConverter.SingleToInt32Bits(v);
            a[BotK.RejectBelow] = B(F("RewardRejectBelow")); a[BotK.PerCard] = B(F("RewardThresholdPerCard")); a[BotK.FreeSize] = I("RewardThresholdFreeSize");
            a[BotK.MinAtkShare] = B(F("RewardMinAttackShare")); a[BotK.MinBlkShare] = B(F("RewardMinBlockShare")); a[BotK.AtkNeedBonus] = B(F("RewardAttackNeedBonus"));
            a[BotK.DilutePen] = B(F("RewardDilutePenalty")); a[BotK.DupPen] = B(F("RewardDupPenalty"));
            a[BotK.ShopReserve] = I("TerminalShopReserve"); a[BotK.PruneBasicMin] = I("TerminalPruneBasicMin"); a[BotK.PruneNonBasicMin] = I("TerminalPruneNonBasicMin");
            a[BotK.PruneAtkKeep] = I("TerminalPruneAttackKeep"); a[BotK.PruneBlkKeep] = I("TerminalPruneBlockKeep");
            a[BotK.AxisScoreLo] = B(0.3f); a[BotK.AxisScoreBase] = B(1.5f); a[BotK.AxisScoreStep] = B(0.75f); a[BotK.AxisScoreMax] = B(5f);
            return a;
        }

        /// <summary>写した前提の見張り (ラン全体の突き合わせの頭で 1 回)。</summary>
        public static void Check(AutoTest.AutoRunner ar)
        {
            if (!string.IsNullOrEmpty(ar.buyAxisFocus)) throw new Exception("buyAxisFocus (軸に寄せる方策) は移していない");
            if (ar.terminalsLeaveDeck) throw new Exception("terminalsLeaveDeck は移していない");
            if (ar.useBuildPersonas) throw new Exception("ペルソナ (itemPickMode = BuildFocused) は移していない");
        }
    }

    public static class TermBot
    {
        static float Fb(ArrayView<int> RT, int k) => Interop.IntAsFloat((uint)RT[RT[RTI.O_Bot] + k]);
        static int Ib(ArrayView<int> RT, int k) => RT[RT[RTI.O_Bot] + k];
        static int TFlags(ArrayView<int> RT, int tid) => RT[RT[RTI.O_Terms] + tid * RTI.TermStride + RTI.TF_Flags];

        /// <summary>RewardBaseScore (AutoRunner.Terminals.cs:1745)。</summary>
        public static float BaseScore(ref RunSt s, int tid, ArrayView<int> RT)
        {
            int to = RT[RTI.O_Terms] + tid * RTI.TermStride;
            int ax = RT[to + RTI.TF_Axis];
            if (ax != 0)
            {
                int depth = LootPool.CountAxisOwned(ref s, ax, RT);
                if (depth <= 0) return Fb(RT, BotK.AxisScoreLo);
                float v = FX.Add(Fb(RT, BotK.AxisScoreBase), FX.Mul(Fb(RT, BotK.AxisScoreStep), (float)depth));
                float mx = Fb(RT, BotK.AxisScoreMax);
                return v < mx ? v : mx;   // Math.Min(5f, ...)
            }
            return Interop.IntAsFloat((uint)RT[to + RTI.TF_Score]);
        }

        /// <summary>ChooseTerminalReward (AutoRunner.Terminals.cs:1698)。 offers = 端子の番号を 8 bit ずつ (n 個・8 個まで)。 戻り値 = 添字・−1 = 受け取らない。</summary>
        public static int ChooseReward(ref RunSt s, ulong offers, int n, ArrayView<int> RT, int shop, UltraCtx u)
        {
            if (n <= 0) return -1;
            int total = s.deckCount, atk = 0, blk = 0;
            for (int i = 0; i < total; i++)
            {
                int f = TFlags(RT, RunStOps.GetDeck(ref s, i));
                if ((f & RTI.TFlagAtk) != 0) atk++; else if ((f & RTI.TFlagBlk) != 0) blk++;
            }
            float shareNow = total > 0 ? FX.Div((float)atk, (float)total) : 0f, blkShareNow = total > 0 ? FX.Div((float)blk, (float)total) : 0f;
            float threshold;
            if (u.mode != 0)
            {
                // Ultra (学習済み UMAC+UATT) の入力特徴・事前知識互換のため旧足切り (1.2 + 0.1 * max(0, total - 10)) を維持
                int extraU = total - 10; if (extraU < 0) extraU = 0;
                threshold = FX.Add(1.2f, FX.Mul(0.1f, (float)extraU));
            }
            else
            {
                int extra = total - Ib(RT, BotK.FreeSize); if (extra < 0) extra = 0;
                threshold = FX.Add(Fb(RT, BotK.RejectBelow), FX.Mul(Fb(RT, BotK.PerCard), (float)extra));
            }
            float minAtk = Fb(RT, BotK.MinAtkShare), minBlk = Fb(RT, BotK.MinBlkShare), need = Fb(RT, BotK.AtkNeedBonus), dil = Fb(RT, BotK.DilutePen), dup = Fb(RT, BotK.DupPen);
            float atkAfter = FX.Div((float)atk, (float)(total + 1)), blkAfter = FX.Div((float)blk, (float)(total + 1));
            int best = -1; float bestScore = float.NegativeInfinity;
            for (int i = 0; i < n; i++)
            {
                int tid = (int)((offers >> (i * 8)) & 0xFFUL);
                float sc = BaseScore(ref s, tid, RT);
                int f = TFlags(RT, tid);
                bool isAtk = (f & RTI.TFlagAtk) != 0;
                if (shareNow < minAtk && isAtk) sc = FX.Add(sc, need);
                if (!isAtk && atkAfter < minAtk) sc = FX.Sub(sc, dil);
                bool isBlk = (f & RTI.TFlagBlk) != 0;
                if (blkShareNow < minBlk && isBlk) sc = FX.Add(sc, need);
                if (!isBlk && blkAfter < minBlk) sc = FX.Sub(sc, dil);
                int copies = 0;
                for (int k = 0; k < total; k++) if (RunStOps.GetDeck(ref s, k) == tid) copies++;
                sc = FX.Sub(sc, FX.Mul(dup, (float)copies));
                if (u.mode != 0) u.F[u.i * UltraGpu.FStride + UltraGpu.FS_Diag + i] = sc;   // [まとめ 9] diagSc (Terminals.cs:1734)
                if (sc > bestScore) { bestScore = sc; best = i; }
            }
            int pick = bestScore >= threshold ? best : -1;
            if (u.mode != 0) pick = UltraGpu.Terminal(ref s, offers, n, pick, shop, total, shareNow, blkShareNow, RT, u);   // [まとめ 9] Terminals.cs:1738 (RlChooseTerminal)
            return pick;
        }

        /// <summary>Super 専用 ChooseReward (UltraGpu を参照せず PTX 肥大化を防ぐ・u.mode == 0 と 1-bit 同一)。</summary>
        public static int ChooseRewardSuper(ref RunSt s, ulong offers, int n, ArrayView<int> RT)
        {
            if (n <= 0) return -1;
            int total = s.deckCount, atk = 0, blk = 0;
            for (int i = 0; i < total; i++)
            {
                int f = TFlags(RT, RunStOps.GetDeck(ref s, i));
                if ((f & RTI.TFlagAtk) != 0) atk++; else if ((f & RTI.TFlagBlk) != 0) blk++;
            }
            float shareNow = total > 0 ? FX.Div((float)atk, (float)total) : 0f, blkShareNow = total > 0 ? FX.Div((float)blk, (float)total) : 0f;
            int extra = total - Ib(RT, BotK.FreeSize); if (extra < 0) extra = 0;
            float threshold = FX.Add(Fb(RT, BotK.RejectBelow), FX.Mul(Fb(RT, BotK.PerCard), (float)extra));
            float minAtk = Fb(RT, BotK.MinAtkShare), minBlk = Fb(RT, BotK.MinBlkShare), need = Fb(RT, BotK.AtkNeedBonus), dil = Fb(RT, BotK.DilutePen), dup = Fb(RT, BotK.DupPen);
            float atkAfter = FX.Div((float)atk, (float)(total + 1)), blkAfter = FX.Div((float)blk, (float)(total + 1));
            int best = -1; float bestScore = float.NegativeInfinity;
            for (int i = 0; i < n; i++)
            {
                int tid = (int)((offers >> (i * 8)) & 0xFFUL);
                float sc = BaseScore(ref s, tid, RT);
                int f = TFlags(RT, tid);
                bool isAtk = (f & RTI.TFlagAtk) != 0;
                if (shareNow < minAtk && isAtk) sc = FX.Add(sc, need);
                if (!isAtk && atkAfter < minAtk) sc = FX.Sub(sc, dil);
                bool isBlk = (f & RTI.TFlagBlk) != 0;
                if (blkShareNow < minBlk && isBlk) sc = FX.Add(sc, need);
                if (!isBlk && blkAfter < minBlk) sc = FX.Sub(sc, dil);
                int copies = 0;
                for (int k = 0; k < total; k++) if (RunStOps.GetDeck(ref s, k) == tid) copies++;
                sc = FX.Sub(sc, FX.Mul(dup, (float)copies));
                if (sc > bestScore) { bestScore = sc; best = i; }
            }
            return bestScore >= threshold ? best : -1;
        }

        /// <summary>PruneTarget (AutoRunner.Terminals.cs:1824)。 山札の添字・−1 = 抜かない。</summary>
        public static int PruneTarget(ref RunSt s, ArrayView<int> RT)
        {
            int total = s.deckCount;
            if (total <= RT[RTI.C_MinDeckSize]) return -1;
            int basic = 0, nonBasic = 0, atkKind = 0, blkKind = 0;
            int tc = RT[RTI.ID_TermCharge], ta = RT[RTI.ID_TermAttack], tb = RT[RTI.ID_TermBlock];
            int nc = 0, na = 0, nb = 0;
            for (int i = 0; i < total; i++)
            {
                int tid = RunStOps.GetDeck(ref s, i);
                int f = TFlags(RT, tid);
                if ((f & RTI.TFlagAtk) != 0) atkKind++; else if ((f & RTI.TFlagBlk) != 0) blkKind++;
                if ((f & RTI.TFlagBasic) != 0) { basic++; if (tid == tc) nc++; else if (tid == ta) na++; else if (tid == tb) nb++; }
                else nonBasic++;
            }
            if (basic < Ib(RT, BotK.PruneBasicMin) || nonBasic < Ib(RT, BotK.PruneNonBasicMin)) return -1;
            int pick = -1, most = 0;
            if (nc > most) { most = nc; pick = tc; }
            if (atkKind > Ib(RT, BotK.PruneAtkKeep) && na > most) { most = na; pick = ta; }
            if (blkKind > Ib(RT, BotK.PruneBlkKeep) && nb > most) { most = nb; pick = tb; }
            if (pick < 0) return -1;
            for (int i = 0; i < total; i++) if (RunStOps.GetDeck(ref s, i) == pick) return i;
            return -1;
        }

        /// <summary>TryRestUpgradeTerminal の選び方 (AutoRunner.Terminals.cs:1809)。 強化する山札の添字・−1 = しない (素材の確かめ込み)。</summary>
        public static int RestUpgradeTarget(ref RunSt s, ArrayView<int> RT)
        {
            if (s.weaponMaterials < RunFlow.TerminalUpgradeCost(ref s)) return -1;
            int at = -1; float best = float.NegativeInfinity;
            for (int i = 0; i < s.deckCount; i++)
            {
                int tid = RunStOps.GetDeck(ref s, i);
                if ((TFlags(RT, tid) & RTI.TFlagCanUp) == 0) continue;
                float sc = BaseScore(ref s, tid, RT);
                if (sc > best) { best = sc; at = i; }
            }
            return at;
        }
    }
}
