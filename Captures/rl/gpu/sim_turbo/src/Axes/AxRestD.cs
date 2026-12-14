// [rest-d] 1 戦闘の残り D: 端子の流れと効果の残り (撃 6 つ・武器 × 端子)。 決めたことと本物の行は sim_rest_d/work/NOTES.md。
// 撃の数の上限 (本物): attackHits に足すのは TerminalCards.cs:1065 (発動した攻撃の端子 1 枚に 1 つ = 挿した出目の数まで) と :1081 (【再起動】:
//   〈二股の導線〉1・〈灼線鞭〉2 = 攻撃の再起動は 3 つまで・〈逆さ避雷針〉は防御だけ) の 2 か所だけ。 出目は 3 つまで (SimTables の見張り) なので撃は 6 つまで。
namespace GpuSim
{
    public partial struct TO { public int hv4, hv5, hv6, hv7, hv8, hn4, hn5, hn6, hn7, hn8, hs4, hs5, hs6, hs7, hs8, hl4, hl5, hl6, hl7, hl8, hm4, hm5, hm6, hm7, hm8, hb4, hb5, hb6, hb7, hb8; }   // 5〜9 撃目 (AxTerm.PushHit: 二刀流/二連射 2 撃 × 最大 3 再起動 + 他攻撃 1 = 最大 9 撃)
    public partial struct TW { public int hv4, hv5, hv6, hv7, hv8, hm4, hm5, hm6, hm7, hm8, hb4, hb5, hb6, hb7, hb8; }

    public static partial class AxTerm
    {
        /// <summary>竜閃〈無我無心〉の「他の端子の目」(WeaponFamilyEffects.cs:547-549・BOT は AutoRunner.Terminals.cs:123): 挿した端子 (解決の後の slotOfDie) が攻撃の種類でない出目の和 (振った目)。 武器 × 端子の流れ。</summary>
        public static int OtherDice(ILGPU.ArrayView<int> T, ref St s, ref TO o, ref Pk board, int nd, int d0, int d1, int d2)
        {
            int g = 0;
            for (int i = 0; i < nd; i++) { int sl = SD(ref o, i); if (sl >= 0 && CFL(T, ref s, PG(ref board, sl), CF_Kind) != KAttack) g += V(i, d0, d1, d2); }
            return g;
        }
    }
}


namespace GpuSim
{
    /// <summary>[rest-d] 本物の側の場面の数え (RefHarness がターンごとに呼ぶ)。 撃 5 つ以上のターン・武器 × 端子の戦闘。</summary>
    public static class RestD
    {
        public static long Hit5Turns, Hit6Turns, Hit5Combats, WpnTermCombats;
        static bool _hit5;
        static readonly System.Reflection.FieldInfo _to = typeof(CombatSystem.CombatManager).GetField("_termOutcome", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        public static void RefTurn(CombatSystem.CombatManager cm)
        {
            var to = (CombatSystem.TerminalOutcome)_to.GetValue(cm);
            int n = to?.attackHits.Count ?? 0;
            if (n > 9) throw new System.Exception("端子の撃が 10 つ以上 (GPU は 9 つまで・本物でも起きないはず)");
            if (n >= 5) { Hit5Turns++; _hit5 = true; }
            if (n >= 6) Hit6Turns++;
            var d = cm.TerminalDeck;   // 第 2 段: 束 16 枚以上・札 17 種以上 (GPU は Pk.Cap 枚・Pk.Kinds 種まで)
            if (d != null)
            {
                int mx = System.Math.Max(System.Math.Max(d.draw.Count, d.discard.Count), System.Math.Max(System.Math.Max(d.hand.Count, d.permanent.Count), d.exiled.Count));
                if (mx > Pk.Cap) throw new System.Exception("束が " + Pk.Cap + " 枚を超えた");
                if (mx > 15) _big = true;
                var kinds = new System.Collections.Generic.HashSet<string>(d.draw); kinds.UnionWith(d.discard); kinds.UnionWith(d.hand); kinds.UnionWith(d.permanent); kinds.UnionWith(d.exiled);
                if (kinds.Count > 16) _many = true;
            }
        }
        public static long BigPileCombats, ManyKindCombats;
        static bool _big, _many;
        public static void RefEnd(string weaponId)
        {
            if (_hit5) Hit5Combats++;
            if (_big) BigPileCombats++;
            if (_many) ManyKindCombats++;
            _hit5 = _big = _many = false;
            if (!string.IsNullOrEmpty(weaponId) && AxTerm.Mode != 0) WpnTermCombats++;
        }
        /// <summary>突き合わせの持たせ方 --items hit5: 撃 5 つ (〈二股の導線〉の再起動 + 〈灼線鞭〉の 2 回) が起きる溜める組 + 充電の品から 1〜3 個。
        /// 〈灼線鞭〉の 2 回目は充電を 4 回使ったターン (〈二股の導線〉〈逆さ避雷針〉〈雷鳴の太鼓〉の 3 回 + 振り直しか端子の支払い)。</summary>
        public static bool Pool(string mode, int[] it)
        {
            if (mode != "hit5") return false;
            it[TI.I_Mode] = 1;
            if (AxTerm.Mode != 0) AxTerm.PoolBias = 2;   // 端子の流れ: 充電を払う札と攻撃の札を足す (支払いの回数と攻撃の端子)
            foreach
 (int kc in new[] { AxCharge.Fork, AxCharge.Whip, AxCharge.Rod, AxCharge.Drum, AxCharge.Battery, AxCharge.Blanket, AxCharge.TopJar }) it[TI.I_Kit + it[TI.I_KitCount]++] = kc;
            for (int c = Band.Charge; c < Band.Shield; c++) if (ItemReg.Id[c] != null) ItemReg.AddPool(it, c);
            return true;
        }
        /// <summary>起動時の見張り: GPU に直に書いた本物の数 (static readonly の配列は GPU で読めない)。</summary>
        public static void Check()
        {
            var od = ItemSystem.PassiveSkills.Effects.SwiftHand.OpeningDraw;
            if (od.Length != 3 || od[0] != 1 || od[1] != 1 || od[2] != 2) throw new System.Exception("疾手の 1 ターン目の手札 +N が 1/1/2 でない (AxWeapon の Swift)");
            // 混乱の満タンの表 (TI.GaugeTabLen): 満ちるたびに満タンが GrownMax で伸びる (BossDown.cs:109・伸び率は BossParams._downGauge の 0.25〜0.60)。
            //   表を超える = GaugeTabLen 回満ちる には、 満タンの和だけ混乱が要る。 1 ターンに入る混乱を多く見て GaugePerTurnBound とし、 TurnCap ターンで届かないことを確かめる
            foreach (var f in typeof(GameLoop.BossIds).GetFields())
            {
                if (!f.IsLiteral || f.FieldType != typeof(string)) continue;
                var (gMax, gGrow) = CombatSystem.BossParams.DownGauge((string)f.GetRawConstantValue());
                if (gMax <= 0) continue;
                long sum = 0; int m = gMax;
                for (int i = 0; i < TI.GaugeTabLen; i++) { sum += m; m = CombatSystem.BossDown.GrownMax(m, System.Math.Max(0f, gGrow)); if (m <= 0) break; }
                if (sum < (long)TI.TurnCap * GaugePerTurnBound) throw new System.Exception("混乱の満タンの表 (" + TI.GaugeTabLen + ") を " + TI.TurnCap + " ターンで超えうる: " + f.Name + " (満タンの和 " + sum + ")");
            }
        }
        /// <summary>1 ターンに入る混乱の多めの上限 (配線の止まった面の和 = 出目 3 × 面 9 = 27・品の混乱 +N = 撃 14 回 × 5 ほど。 それより十分大きい値)。</summary>
        const int GaugePerTurnBound = 10000;
        public static void Print()
        {
            if (Hit5Turns > 0) System.Console.WriteLine($"撃 5 つ以上のターン: {Hit5Turns} (6 つ {Hit6Turns})・その戦闘: {Hit5Combats}");
            if (WpnTermCombats > 0) System.Console.WriteLine($"武器 × 端子の流れの戦闘: {WpnTermCombats}");
            if (BigPileCombats + ManyKindCombats > 0) System.Console.WriteLine($"束 16 枚以上の戦闘: {BigPileCombats}・札 17 種以上の戦闘: {ManyKindCombats}");
        }
    }
}

namespace GpuSim
{
    /// <summary>[rest-d] 札の束 (第 2 段): 局所の番号 6 bit × 40 枚 (1 語に 10 枚) と枚数。 本物のランの山札には上限が無い (NOTES2.md)。
    /// 40 枚を超えたら書かずに枚数だけ進める (AxTerm.Wire が見張りで fxOver)。 局所の札の表 cardG も 8 bit × 64 (語 8 つ)。</summary>
    public struct Pk
    {
        // w0..w7: 下位 60 bit に 10 枚 × 6 bit (0..79 枚目)・上位 4 bit に 89..93 枚目の分割ビット。
        // w8: 下位 8 bit = 枚数 n (0..255)・bit 8..61 = 80..88 枚目 (9 枚 × 6 bit)。 sizeof(Pk) = 72 B 据え置き！
        public ulong w0, w1, w2, w3, w4, w5, w6, w7, w8;
        public const int Cap = 94, Kinds = 64;
        public static int N(Pk p) => (int)(p.w8 & 0xFFUL);
        public static Pk SetN(Pk p, int n) { p.w8 = (p.w8 & ~0xFFUL) | ((ulong)(uint)n & 0xFFUL); return p; }
        public static ulong W(Pk p, int k) => k == 0 ? p.w0 : k == 1 ? p.w1 : k == 2 ? p.w2 : k == 3 ? p.w3 : k == 4 ? p.w4 : k == 5 ? p.w5 : k == 6 ? p.w6 : p.w7;
        public static int Get(Pk p, int i)
        {
            if (i < 40)
            {
                if (i < 10) return (int)((p.w0 >> (6 * i)) & 63);
                if (i < 20) return (int)((p.w1 >> (6 * (i - 10))) & 63);
                if (i < 30) return (int)((p.w2 >> (6 * (i - 20))) & 63);
                return (int)((p.w3 >> (6 * (i - 30))) & 63);
            }
            if (i < 80)
            {
                if (i < 50) return (int)((p.w4 >> (6 * (i - 40))) & 63);
                if (i < 60) return (int)((p.w5 >> (6 * (i - 50))) & 63);
                if (i < 70) return (int)((p.w6 >> (6 * (i - 60))) & 63);
                return (int)((p.w7 >> (6 * (i - 70))) & 63);
            }
            if (i < 89) return (int)((p.w8 >> (8 + 6 * (i - 80))) & 63);
            int k = i - 89;
            ulong lo4 = ((k == 0 ? p.w0 : k == 1 ? p.w1 : k == 2 ? p.w2 : k == 3 ? p.w3 : p.w4) >> 60) & 15UL;
            ulong hiW = k < 2 ? p.w5 : k < 4 ? p.w6 : p.w7;
            ulong hi2 = (hiW >> (60 + 2 * (k & 1))) & 3UL;
            return (int)(lo4 | (hi2 << 4));
        }
        public static Pk Set(Pk p, int i, int c)
        {
            if (i >= Cap) return p;
            ulong u = (ulong)(uint)(c & 63);
            if (i < 10) { int sh = 6 * i; p.w0 = (p.w0 & ~(63UL << sh)) | (u << sh); }
            else if (i < 20) { int sh = 6 * (i - 10); p.w1 = (p.w1 & ~(63UL << sh)) | (u << sh); }
            else if (i < 30) { int sh = 6 * (i - 20); p.w2 = (p.w2 & ~(63UL << sh)) | (u << sh); }
            else if (i < 40) { int sh = 6 * (i - 30); p.w3 = (p.w3 & ~(63UL << sh)) | (u << sh); }
            else if (i < 50) { int sh = 6 * (i - 40); p.w4 = (p.w4 & ~(63UL << sh)) | (u << sh); }
            else if (i < 60) { int sh = 6 * (i - 50); p.w5 = (p.w5 & ~(63UL << sh)) | (u << sh); }
            else if (i < 70) { int sh = 6 * (i - 60); p.w6 = (p.w6 & ~(63UL << sh)) | (u << sh); }
            else if (i < 80) { int sh = 6 * (i - 70); p.w7 = (p.w7 & ~(63UL << sh)) | (u << sh); }
            else if (i < 89) { int sh = 8 + 6 * (i - 80); p.w8 = (p.w8 & ~(63UL << sh)) | (u << sh); }
            else
            {
                int k = i - 89;
                ulong lo4 = (u & 15UL) << 60, m4 = ~(15UL << 60);
                if (k == 0) p.w0 = (p.w0 & m4) | lo4;
                else if (k == 1) p.w1 = (p.w1 & m4) | lo4;
                else if (k == 2) p.w2 = (p.w2 & m4) | lo4;
                else if (k == 3) p.w3 = (p.w3 & m4) | lo4;
                else p.w4 = (p.w4 & m4) | lo4;
                int hsh = 60 + 2 * (k & 1);
                ulong hi2 = ((u >> 4) & 3UL) << hsh, m2 = ~(3UL << hsh);
                if (k < 2) p.w5 = (p.w5 & m2) | hi2;
                else if (k < 4) p.w6 = (p.w6 & m2) | hi2;
                else p.w7 = (p.w7 & m2) | hi2;
            }
            return p;
        }
        public static Pk Push(Pk p, int c) { int n = N(p); p = Set(p, n, c); return SetN(p, n + 1); }
        /// <summary>cardG (語 8 つ) の k 語目。</summary>
        public static ulong Word(ref G8 g, int k) => k == 0 ? g.a : k == 1 ? g.b : k == 2 ? g.c : k == 3 ? g.d : k == 4 ? g.e : k == 5 ? g.f : k == 6 ? g.g : g.h;
        public static void SetByte(ref G8 g, int local, int v)
        {
            int k = local >> 3, sh = 8 * (local & 7);
            ulong w = (Word(ref g, k) & ~(0xFFUL << sh)) | ((ulong)(uint)(v & 0xFF) << sh);
            if (k == 0) g.a = w; else if (k == 1) g.b = w; else if (k == 2) g.c = w; else if (k == 3) g.d = w; else if (k == 4) g.e = w; else if (k == 5) g.f = w; else if (k == 6) g.g = w; else g.h = w;
        }
    }
    public struct G8 { public ulong a, b, c, d, e, f, g, h; }
}
