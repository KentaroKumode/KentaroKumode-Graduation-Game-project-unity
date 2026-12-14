// 援護軸 26 品 + ダイス役定数の CPU 側: 登録 (番号 → 品の id)・GPU の Exec が受け持つ出来事・表と見張り・突き合わせの持たせ方。
using System;
using System.Collections.Generic;
using System.Reflection;
using CombatSystem;
using ItemSystem.PassiveSkills.Effects;
using PST = ItemSystem.PassiveSkills.PassiveSkillTrigger;

namespace GpuSim
{
    public static partial class AxRole
    {
        public static void Register()
        {
            ItemReg.Add(Beacon,           GameLoop.ItemIds.SupportBeacon);
            ItemReg.Add(HipQuiver,        GameLoop.ItemIds.SupportHipQuiver);
            ItemReg.Add(WatchBow,         GameLoop.ItemIds.SupportWatchBow);
            ItemReg.Add(SignalTag,        GameLoop.ItemIds.SupportSignalTag);
            ItemReg.Add(Bandolier,        GameLoop.ItemIds.SupportBandolier);
            ItemReg.Add(HammerBuckle,     GameLoop.ItemIds.SupportHammerBuckle);
            ItemReg.Add(PowderPouch,      GameLoop.ItemIds.SupportPowderPouch);
            ItemReg.Add(RivetPauldron,    GameLoop.ItemIds.SupportRivetPauldron);
            ItemReg.Add(Pedometer,        GameLoop.ItemIds.SupportPedometer);
            ItemReg.Add(Bugle,            GameLoop.ItemIds.SupportBugle);
            ItemReg.Add(Monocle,          GameLoop.ItemIds.SupportMonocle);
            ItemReg.Add(ArrowSlit,        GameLoop.ItemIds.SupportArrowSlit);
            ItemReg.Add(SpareSheaf,       GameLoop.ItemIds.SupportSpareSheaf);
            ItemReg.Add(SmokeBomb,        GameLoop.ItemIds.SupportSmokeBomb);
            ItemReg.Add(Metronome,        GameLoop.ItemIds.SupportMetronome);
            ItemReg.Add(TwinMirror,       GameLoop.ItemIds.SupportTwinMirror);
            ItemReg.Add(Fletching,        GameLoop.ItemIds.SupportFletching);
            ItemReg.Add(IronBall,         GameLoop.ItemIds.SupportIronBall);
            ItemReg.Add(AimGear,          GameLoop.ItemIds.SupportAimGear);
            ItemReg.Add(FlashPan,         GameLoop.ItemIds.SupportFlashPan);
            ItemReg.Add(Chalice,          GameLoop.ItemIds.SupportChalice);
            ItemReg.Add(BottomlessQuiver, GameLoop.ItemIds.SupportBottomlessQuiver);
            ItemReg.Add(SiegeCannon,      GameLoop.ItemIds.SupportSiegeCannon);
            ItemReg.Add(TwinMortar,       GameLoop.ItemIds.SupportTwinMortar);
            ItemReg.Add(TuningFork,       GameLoop.ItemIds.SupportTuningFork);
            ItemReg.Add(WarFan,           GameLoop.ItemIds.SupportWarFan);
        }

        public static PST[] Triggers(int code)
        {
            switch (code)
            {
                case RivetPauldron:
                case WatchBow:
                case AimGear:
                    return new[] { PST.OnTurnEnd };
                default:
                    return new PST[0];
            }
        }

        static object K(Type t, string n) => t.GetField(n, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).GetRawConstantValue();
        static int Bits(float f) => BitConverter.SingleToInt32Bits(f);

        public static void CheckDie(string die)
        {
            foreach (var f in typeof(GameLoop.DieIds).GetFields(BindingFlags.Static | BindingFlags.Public))
            {
                string v = (string)f.GetRawConstantValue();
                if (v == die) break;
            }
        }

        public static void Tables(int[] it, GameLoop.RunState run, System.Text.Json.JsonDocument json)
        {
            var axisIds = new HashSet<string>();
            foreach (var e in json.RootElement.GetProperty("items").EnumerateArray())
                if (e.TryGetProperty("axis", out var ax) && ax.GetString() == ItemSystem.PassiveSkills.AxisRules.Support)
                    axisIds.Add(e.GetProperty("id").GetString());
            for (int c = Band.Role; c < Band.Gold; c++)
                if (ItemReg.Id[c] != null && !axisIds.Remove(ItemReg.Id[c]))
                    throw new Exception("援護軸に無い品を Band.Role に登録した: " + ItemReg.Id[c]);
            if (axisIds.Count > 0)
                throw new Exception("援護軸の品で移していない物: " + string.Join(",", axisIds));

            // 旗 (SupportCore.ItemsOf をその品だけ持たせて呼び、1 << (c - Beacon) と完全一致することを確認)
            var saved = new List<string>(run.ownedPassiveItems);
            for (int c = Band.Role; c < Band.Gold; c++)
            {
                if (ItemReg.Id[c] == null) continue;
                run.ownedPassiveItems.Clear();
                run.ownedPassiveItems.Add(ItemReg.Id[c]);
                int f = (int)(uint)SupportCore.ItemsOf(run);
                int wantF = 1 << (c - Beacon);
                if (f != wantF)
                    throw new Exception($"援護の旗が想定と違う: {ItemReg.Id[c]} {f} / {wantF}");
                it[TI.I_Flag + c] = f;
            }
            run.ownedPassiveItems.Clear();
            run.ownedPassiveItems.AddRange(saved);

            // OnRoleFired を聞く品が残っていないことの見張り
            int tr = (int)PST.OnRoleFired;
            if (tr >= 64) throw new Exception("OnRoleFired の番号が 64 以上");
            for (int c = 1; c < Band.End; c++)
            {
                if (ItemReg.Id[c] == null) continue;
                ulong m = (uint)it[TI.I_TrigLo + c] | ((ulong)(uint)it[TI.I_TrigHi + c] << 32);
                if (((m >> tr) & 1) != 0)
                    throw new Exception("OnRoleFired を聞く品で GPU が受け持たない物: " + ItemReg.Id[c]);
            }

            if (run.sealedRoleMask != 0) throw new Exception("〈凶運〉(封じた役) は移していない");
            if (MetaProgression.MetaBuffApplicator.GetChargeCapBonus() != 0) throw new Exception("整備盤の充電の上限の上乗せ (役〈充電・揃〉) は移していない");

            string die = GameLoop.EquippedDie.IdOf(run);
            CheckDie(die);
            var y = typeof(YachtRoleEffects);
            int rb = TI.I_Role;
            it[rb + R_Straight] = die == GameLoop.DieIds.Straight ? 1 : 0;
            if (YachtRoles.StraightsEnabled() != (it[rb + R_Straight] != 0))
                throw new Exception("連なりの賽の判定が本物と違う");
            it[rb + R_HealBonus] = DiePassives.RoleHealBonus(run);
            it[rb + R_Cut] = (int)K(y, "CutPairPct");
            it[rb + R_AtkPair] = Bits((float)K(y, "AttackMulPair")); it[rb + R_AtkTri] = Bits((float)K(y, "AttackMulTriple"));
            it[rb + R_PurPair] = Bits((float)K(y, "PursuitPair")); it[rb + R_PurTri] = Bits((float)K(y, "PursuitTriple"));
            it[rb + R_GuardPair] = (int)K(y, "GuardPairPct"); it[rb + R_GuardTri] = (int)K(y, "GuardTriplePct");
            it[rb + R_ChargePair] = (int)K(y, "ShieldPair");
            it[rb + R_HealPair] = (int)K(y, "HealPair"); it[rb + R_HealTri] = (int)K(y, "HealTriple");
            it[rb + R_Delay] = (int)K(y, "EscalationDelayPair"); it[rb + R_Seal] = (int)K(y, "SealPassiveTurns");
            it[rb + R_FreePair] = (int)K(y, "FreeRerollPair");
        }

        public static void RefCheck(CombatManager cm, ItemSystem.PassiveSkills.CombatContext ctx, string enemyId)
        {
            if (ctx.sealedRoleMask != 0) throw new Exception("〈凶運〉(封じた役) は移していない");
            if (!string.IsNullOrEmpty(ctx.bossId) != GameLoop.BossIds.IsBoss(enemyId))
                throw new Exception("〈極〉のボスの判定 (ctx.bossId) が BossIds.IsBoss と違う: " + enemyId);
            if (ctx.equippedDiceFaces == null || ctx.equippedDiceFaces.Length != SimTables.T[TI.FaceCount])
                throw new Exception("〈極〉の面数が表と違う");
        }

        /// <summary>突き合わせの持たせ方:
        /// "role" / "support" = 援護 26 品から 1〜3 個、
        /// "role+" / "support+" / "supbarrage" = 分岐 A (純矢多段リレー・無限ループ構成) 5 品 + 1〜3 個、
        /// "suparrow" = 分岐 A 純矢フルリレー + 音叉 7 品 + 1〜3 個 (砲弾軸抜き)、
        /// "supheavy" = 分岐 B (重砲・鉄球軸) 5 品 + 1〜3 個、
        /// "supmortar" = 分岐 B (鉄球抜き・二連の臼砲 自力重砲 + 火皿連鎖) 4 品 + 1〜3 個 (鉄球除外)、
        /// "suppan" = 分岐 B (鉄球/臼砲抜き・導火の火皿 自力散弾) 2 品 + 1〜3 個 (鉄球・臼砲除外)。</summary>
        public static bool Pool(string mode, int[] it)
        {
            if (mode != "role" && mode != "role+" && mode != "support" && mode != "support+" && mode != "supbarrage"
                && mode != "suparrow" && mode != "supheavy" && mode != "supmortar" && mode != "suppan")
                return false;
            it[TI.I_Mode] = 1;
            if (mode == "role+" || mode == "support+" || mode == "supbarrage")
            {
                foreach (int kc in new[] { Metronome, TwinMirror, Chalice, BottomlessQuiver, Bugle })
                    it[TI.I_Kit + it[TI.I_KitCount]++] = kc;
            }
            else if (mode == "suparrow")
            {
                foreach (int kc in new[] { Metronome, TwinMirror, Fletching, SpareSheaf, Chalice, BottomlessQuiver, TuningFork })
                    it[TI.I_Kit + it[TI.I_KitCount]++] = kc;
            }
            else if (mode == "supheavy")
            {
                foreach (int kc in new[] { IronBall, AimGear, SiegeCannon, TwinMortar, FlashPan })
                    it[TI.I_Kit + it[TI.I_KitCount]++] = kc;
            }
            else if (mode == "supmortar")
            {
                foreach (int kc in new[] { TwinMortar, FlashPan, SiegeCannon, AimGear })
                    it[TI.I_Kit + it[TI.I_KitCount]++] = kc;
            }
            else if (mode == "suppan")
            {
                foreach (int kc in new[] { FlashPan, SiegeCannon })
                    it[TI.I_Kit + it[TI.I_KitCount]++] = kc;
            }
            for (int c = Band.Role; c < Band.Gold; c++)
            {
                if (ItemReg.Id[c] == null) continue;
                if (mode == "suparrow" && (c == IronBall || c == AimGear || c == FlashPan || c == SiegeCannon || c == TwinMortar)) continue;
                if (mode == "supmortar" && c == IronBall) continue;
                if (mode == "suppan" && (c == IronBall || c == TwinMortar)) continue;
                ItemReg.AddPool(it, c);
            }
            return true;
        }
    }
}
