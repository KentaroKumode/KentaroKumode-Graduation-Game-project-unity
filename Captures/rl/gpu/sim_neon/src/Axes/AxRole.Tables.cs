// 役の軸の CPU の側: 登録 (番号 → 品の id)・GPU の効果が受け持つ出来事・表 (旗・役の定数・賽) と見張り・突き合わせの持たせ方。
// 効き方は本物の関数・データから読む (旗 = TerminalCards.RoleItemsOf・役の数値 = YachtRoleEffects の private const)。 写しを持たない (DESIGN §2-1)。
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
        /// <summary>CPU: 番号 → 品の id (ItemIds の定数)。 SimTables が items.json の役の軸と 1 対 1 か確かめる。</summary>
        public static void Register()
        {
            ItemReg.Add(WoodTag, GameLoop.ItemIds.RoleWoodTag); ItemReg.Add(NotchBoard, GameLoop.ItemIds.RoleNotchBoard); ItemReg.Add(Chipped, GameLoop.ItemIds.RoleChipped);
            ItemReg.Add(Gear, GameLoop.ItemIds.RoleGear); ItemReg.Add(Clapper, GameLoop.ItemIds.RoleClapper); ItemReg.Add(Thunder, GameLoop.ItemIds.RoleThunder);
            ItemReg.Add(Bloodmark, GameLoop.ItemIds.RoleBloodmark); ItemReg.Add(Bag, GameLoop.ItemIds.RoleBag);
            ItemReg.Add(Mirror, GameLoop.ItemIds.RoleMirror); ItemReg.Add(Fate, GameLoop.ItemIds.RoleFate); ItemReg.Add(Omni, GameLoop.ItemIds.RoleOmni);
            ItemReg.Add(Losing, GameLoop.ItemIds.RoleLosing); ItemReg.Add(Conduit, GameLoop.ItemIds.RoleConduit);
            if (new ChippedEyeReading().SkillId != GameLoop.ItemIds.RoleChipped || new MatchedClappers().SkillId != GameLoop.ItemIds.RoleClapper
                || new LosingStreakDie().SkillId != GameLoop.ItemIds.RoleLosing || new LowFaceConduit().SkillId != GameLoop.ItemIds.RoleConduit)
                throw new Exception("役の効果クラスの id が想定と違う");
        }

        /// <summary>CPU: GPU の Exec が受け持つ出来事 (本物の Triggers と同じでなければ SimTables が止める)。</summary>
        public static PST[] Triggers(int code)
        {
            switch (code)
            {
                case Chipped: return new[] { PST.OnPostDealDamage };
                case Clapper: case Conduit: return new[] { PST.OnRoleFired };
                case Losing: return new[] { PST.OnTurnEnd };
                default: return new PST[0];   // 旗だけの品 (6d)・ResolveRoles が読む品
            }
        }

        static object K(Type t, string n) => t.GetField(n, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).GetRawConstantValue();
        static int Bits(float f) => BitConverter.SingleToInt32Bits(f);

        /// <summary>この起動で通してよい賽か: 本体のコードが名前で読む賽 (DieIds) のうち、 役だけに効く物 (最初の賽・古銭の〈癒し〉+1・連なり)。
        /// DieIds に無い賽 (軽石) は本体のどこからも読まれない (= 面だけの賽)。 古銭のターンの終わりのゴールドは戦闘の外。</summary>
        public static void CheckDie(string die)
        {
            foreach (var f in typeof(GameLoop.DieIds).GetFields(BindingFlags.Static | BindingFlags.Public))
            {
                string v = (string)f.GetRawConstantValue();
                if (v != die) continue;
                // [rest-c] 役でない賽の効果は AxDie (AxDieTables の種類の表が DieIds を全部見張る)
            }
        }

        /// <summary>表 (T の品の欄) と見張り。 SimTables.BuildItems が呼ぶ (Register の後・聞く出来事の表 I_Trig* を書いた後)。</summary>
        public static void Tables(int[] it, GameLoop.RunState run, System.Text.Json.JsonDocument json)
        {
            var axisIds = new HashSet<string>();
            foreach (var e in json.RootElement.GetProperty("items").EnumerateArray())
                if (e.TryGetProperty("axis", out var ax) && ax.GetString() == ItemSystem.PassiveSkills.AxisRules.Role) axisIds.Add(e.GetProperty("id").GetString());
            for (int c = Band.Role; c < Band.Gold; c++)
                if (ItemReg.Id[c] != null && !axisIds.Remove(ItemReg.Id[c])) throw new Exception("役の軸に無い品を登録した: " + ItemReg.Id[c]);
            if (axisIds.Count > 0) throw new Exception("役の軸の品で移していない物: " + string.Join(",", axisIds));
            // 旗 (TerminalCards.RoleItemsOf をその品だけ持たせて呼ぶ)
            var saved = new List<string>(run.ownedPassiveItems);
            for (int c = Band.Role; c < Band.Gold; c++)
            {
                if (ItemReg.Id[c] == null) continue;
                run.ownedPassiveItems.Clear(); run.ownedPassiveItems.Add(ItemReg.Id[c]);
                int f = (int)TerminalCards.RoleItemsOf(run);
                int wantF = c >= WoodTag && c <= Bag ? 1 << (c - WoodTag) : 0;
                if (f != wantF) throw new Exception($"役の旗が想定と違う: {ItemReg.Id[c]} {f} / {wantF}");
                it[TI.I_Flag + c] = f;
            }
            run.ownedPassiveItems.Clear(); run.ownedPassiveItems.AddRange(saved);
            // OnRoleFired を聞くのは GPU が受け持つ品だけ
            int tr = (int)PST.OnRoleFired;
            if (tr >= 64) throw new Exception("OnRoleFired の番号が 64 以上");
            for (int c = 1; c < Band.End; c++)
            {
                if (ItemReg.Id[c] == null) continue;
                ulong m = (uint)it[TI.I_TrigLo + c] | ((ulong)(uint)it[TI.I_TrigHi + c] << 32);
                if (((m >> tr) & 1) != 0 && c != Clapper && c != Conduit) throw new Exception("OnRoleFired を聞く品で GPU が受け持たない物: " + ItemReg.Id[c]);
            }
            // 役の通る道で、 移していない本体の分岐が素通しであること
            CardRules.Load();
            if (CardRules.RoleBlock != 0) throw new Exception("挑戦カード〈手馴染み〉(役のターンのブロック) は移していない");
            if (MetaProgression.MetaDebuffApplicator.GetSlothDicePenalty() != 0) throw new Exception("クェシナの怠惰 (出目 −N・役は引く前の目) は移していない");
            if (run.sealedRoleMask != 0) throw new Exception("〈凶運〉(封じた役) は移していない");
            if (MetaProgression.MetaBuffApplicator.GetChargeCapBonus() != 0) throw new Exception("整備盤の充電の上限の上乗せ (役〈充電・揃〉) は移していない");
            // [rest-c] 種火・役 (無料の振り直し) は AxDie.SparkLeft (AxReroll.FreeLeft)
            string die = GameLoop.EquippedDie.IdOf(run);
            CheckDie(die);
            // 役の数値 (YachtRoleEffects の private const・float は本物がコンパイルで畳む値のビット)
            var y = typeof(YachtRoleEffects); int rb = TI.I_Role;
            it[rb + R_Straight] = die == GameLoop.DieIds.Straight ? 1 : 0;
            if (YachtRoles.StraightsEnabled() != (it[rb + R_Straight] != 0)) throw new Exception("連なりの賽の判定が本物と違う");
            it[rb + R_HealBonus] = DiePassives.RoleHealBonus(run);
            ulong fnv = SimTables.Fnv(CombatManager.OmniRngKey);
            it[rb + R_OmniLo] = (int)(uint)fnv; it[rb + R_OmniHi] = (int)(uint)(fnv >> 32);
            it[rb + R_OmniThr] = (int)Math.Ceiling(CombatManager.OmniPctMid * 16777216.0);   // GameRng.Value = 上位 24 bit / 2^24 < p
            if (CombatManager.OmniPairChance(CombatManager.OmniNeedFull) != 1f || CombatManager.OmniPairChance(CombatManager.OmniNeedMid) != CombatManager.OmniPctMid
                || CombatManager.OmniPairChance(CombatManager.OmniNeedMid - 1) != 0f) throw new Exception("〈万象の賽盆〉の確率の段が想定と違う");
            it[rb + R_Cut] = (int)K(y, "CutPairPct");
            it[rb + R_AtkPair] = Bits((float)K(y, "AttackMulPair")); it[rb + R_AtkTri] = Bits((float)K(y, "AttackMulTriple"));
            it[rb + R_PurPair] = Bits((float)K(y, "PursuitPair")); it[rb + R_PurTri] = Bits((float)K(y, "PursuitTriple"));
            it[rb + R_GuardPair] = (int)K(y, "GuardPairPct"); it[rb + R_GuardTri] = (int)K(y, "GuardTriplePct");
            it[rb + R_ChargePair] = (int)K(y, "ChargePair");
            it[rb + R_HealPair] = (int)K(y, "HealPair"); it[rb + R_HealTri] = (int)K(y, "HealTriple");
            it[rb + R_Delay] = (int)K(y, "EscalationDelayPair"); it[rb + R_Seal] = (int)K(y, "SealPassiveTurns");
            it[rb + R_FreePair] = (int)K(y, "FreeRerollPair");   // 第 4 波: 〈特別・対〉の次のターンの無料の振り直し
        }

        /// <summary>本物の側の戦闘ごとの見張り (StartCombat の後)。</summary>
        public static void RefCheck(CombatManager cm, ItemSystem.PassiveSkills.CombatContext ctx, string enemyId)
        {
            if (ctx.sealedRoleMask != 0) throw new Exception("〈凶運〉(封じた役) は移していない");
            if (!string.IsNullOrEmpty(ctx.bossId) != GameLoop.BossIds.IsBoss(enemyId)) throw new Exception("〈極〉のボスの判定 (ctx.bossId) が BossIds.IsBoss と違う: " + enemyId);
            if (ctx.equippedDiceFaces == null || ctx.equippedDiceFaces.Length != SimTables.T[TI.FaceCount]) throw new Exception("〈極〉の面数が表と違う");
        }

        /// <summary>突き合わせの持たせ方。 "role" = 13 品から 1〜3 個・"role+" = 役が多く立つ・重なる組 (〈万象の賽盆〉ゾロ目への格上げ・〈宿命の音叉〉〈曇りの合わせ鏡〉効果の重ね・
        /// 〈連勝の銀杯〉〈進軍の角笛〉役の回数) を先に持たせて、 ゾロ目と役の回数で働く品 (〈轟きの鉄球〉ほか) を通す。 組 5 品 + 1〜3 個。 この軸の名前でなければ false。</summary>
        public static bool Pool(string mode, int[] it)
        {
            if (mode != "role" && mode != "role+") return false;
            it[TI.I_Mode] = 1;
            if (mode == "role+") foreach (int kc in new[] { Omni, Fate, Mirror, Bloodmark, NotchBoard }) it[TI.I_Kit + it[TI.I_KitCount]++] = kc;
            for (int c = Band.Role; c < Band.Gold; c++) if (ItemReg.Id[c] != null) ItemReg.AddPool(it, c);
            return true;
        }
    }
}
