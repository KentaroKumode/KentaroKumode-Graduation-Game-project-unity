// [F-shop] 店の BOT の本物の側: 記録に店の状態 (棚・値段・割引・売り切れ・リロール・端子の棚) と BOT の隠れた状態 (ShopBotSt) を足す。
// RunRef.Record から Runner を受け、 RunRefHarness.Capture から Fill を呼ぶ。 最初の店で BOT の設定を work/shop_cfg.txt に書く。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using AutoTest;
using GameLoop;
using ItemSystem.Shop;

namespace GpuSim
{
    /// <summary>秘宝の並び (ownedPassiveItems) に入った消耗品 (本物: 宝箱の消耗品が Loadout.Gain → AddPassiveItem で秘宝の並びに入り、 使えず、 店で売られる)。
    /// 16 個まで・1 個 16 bit (下 8 bit = 消耗品の番号・上 8 bit = その前にある fx の数) を e0..e3 に並びの順で。 fx の末尾に足すと位置は変わらない。
    /// fx の i 番を抜いた時は位置 &gt; i の物を 1 減らす (Junk.OnRemoveFx)。</summary>
    public struct JunkSt
    {
        public ulong e0, e1, e2, e3, e4, e5, e6, e7;
        public int n;
    }

    public static class Junk
    {
        public const int Max = 32;
        static int Raw(ref JunkSt j, int k)
        {
            ulong w = (k >> 2) switch { 0 => j.e0, 1 => j.e1, 2 => j.e2, 3 => j.e3, 4 => j.e4, 5 => j.e5, 6 => j.e6, _ => j.e7 };
            return (int)((w >> ((k & 3) * 16)) & 0xFFFFUL);
        }
        static void SetRaw(ref JunkSt j, int k, int v)
        {
            int sh = (k & 3) * 16;
            ulong mask = ~(0xFFFFUL << sh), bits = ((ulong)(uint)v & 0xFFFFUL) << sh;
            switch (k >> 2)
            {
                case 0: j.e0 = (j.e0 & mask) | bits; break;
                case 1: j.e1 = (j.e1 & mask) | bits; break;
                case 2: j.e2 = (j.e2 & mask) | bits; break;
                case 3: j.e3 = (j.e3 & mask) | bits; break;
                case 4: j.e4 = (j.e4 & mask) | bits; break;
                case 5: j.e5 = (j.e5 & mask) | bits; break;
                case 6: j.e6 = (j.e6 & mask) | bits; break;
                default: j.e7 = (j.e7 & mask) | bits; break;
            }
        }
        public static int Id(ref JunkSt j, int k) => Raw(ref j, k) & 0xFF;
        public static int Pos(ref JunkSt j, int k) => Raw(ref j, k) >> 8;

        /// <summary>末尾に足す (位置は今の fx の数以上であること)。 17 個目は false。</summary>
        public static bool Push(ref JunkSt j, int cid, int pos)
        {
            if (j.n >= Max) return false;
            SetRaw(ref j, j.n++, (cid & 0xFF) | ((pos & 0xFF) << 8));
            return true;
        }

        public static void RemoveAt(ref JunkSt j, int k)
        {
            for (int i = k; i + 1 < j.n; i++) SetRaw(ref j, i, Raw(ref j, i + 1));
            j.n--;
            SetRaw(ref j, j.n, 0);
        }

        public static void OnRemoveFx(ref JunkSt j, int i)
        {
            for (int k = 0; k < j.n; k++)
            {
                int v = Raw(ref j, k);
                if ((v >> 8) > i) SetRaw(ref j, k, v - 256);
            }
        }

        public static bool Has(ref JunkSt j, int cid)
        {
            for (int k = 0; k < j.n; k++) if (Id(ref j, k) == cid) return true;
            return false;
        }
    }

    public static class ShopRef
    {
        const BindingFlags P = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        const BindingFlags PS = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        public static AutoRunner Runner;
        /// <summary>RunSt.runOver の見張りの値: 秘宝の並びに秘宝でない品がある (RunSt で表せない)。</summary>
        public const int JunkPassive = 6;
        /// <summary>RunSt.runOver の見張りの値: 消耗品の並びに消耗品の表に無い品がある。</summary>
        public const int JunkCons = 7;
        public static readonly HashSet<string> UnknownCons = new HashSet<string>();
        static bool _cfgDone;
        static FieldInfo _spentAtOpen;

        /// <summary>RunRefHarness.Capture の最後に呼ぶ: 店の中なら棚を写す。 店の BOT の写しが前提にした所 (RunSt に無い状態) を見張る。</summary>
        public static void Fill(ref RunSt s, GameManager gm)
        {
            var ar = Runner; if (ar == null) return;
            var r = gm.Run;
            if (r.ascendedPassiveIds != null && r.ascendedPassiveIds.Count > 0) throw new Exception("[F-shop] 昇華済みの秘宝 (ascendedPassiveIds) は RunSt に無い");
            if (r.normalClearFloor != ShopBotTables.NormalClearFloor) throw new Exception("[F-shop] normalClearFloor が既定と違う: " + r.normalClearFloor);
            // 秘宝の並びに入った消耗品 (宝箱の消耗品が Loadout.Gain → AddPassiveItem で入る) は fx に入らない (Capture が捨てる) ので junk に写す。
            //   位置 = その前にある秘宝・武器の数。 表せない品・17 個以上は見張り (runOver = 6)
            if (r.ownedPassiveItems != null)
            {
                int real = 0;
                foreach (var id in r.ownedPassiveItems)
                {
                    if (RunTables.ItemIdByName.ContainsKey(id)) { real++; continue; }
                    if (!RunTables.ConsIdByName.TryGetValue(id, out int cid) || !Junk.Push(ref s.junk, cid, real)) s.runOver = JunkPassive;
                }
            }
            if (r.ownedConsumables != null)
                foreach (var id in r.ownedConsumables)
                    if (!RunTables.ConsIdByName.ContainsKey(id)) { s.runOver = JunkCons; UnknownCons.Add(id); }
            var sm = ShopManager.Instance;
            if (gm.CurrentPhase == GameManager.GamePhase.ShopVisit && sm?.Current != null)
            {
                if (string.IsNullOrEmpty(r.equippedDiceId)) throw new Exception("[F-shop] equippedDiceId が空 (RunSt では最初の賽と区別できない)");
                s.shop = CaptureShop(sm, gm);
                if (!_cfgDone) { _cfgDone = true; DumpCfg(ar); }
            }
        }

        public static ShopSt CaptureShop(ShopManager sm, GameManager gm)
        {
            var inv = sm.Current;
            ShopSt sh = default;
            if (inv.slots.Count > 12) throw new Exception("[F-shop] 棚が 12 枠を超える");
            if (gm.TerminalShop.Count > 3) throw new Exception("[F-shop] 端子の棚が 3 枠を超える");
            sh.slotCount = inv.slots.Count;
            sh.termCount = gm.TerminalShop.Count;
            sh.priceMul = inv.priceMultiplier;
            sh.nonHealConsPriceMul = inv.nonHealConsPriceMultiplier;
            sh.rerollCount = inv.rerollCount;
            sh.purchaseCount = inv.purchaseCount;
            sh.matCount = inv.materialPurchaseCount;
            sh.freeRerollUsed = inv.freeRerollUsed ? 1 : 0;
            sh.provLeft = sm.ProvisionPacksLeft;
            _spentAtOpen ??= typeof(ShopManager).GetField("_spentAtOpen", P);
            sh.spentAtOpen = (int)_spentAtOpen.GetValue(sm);
            sh.isOpen = 1;
            for (int i = 0; i < inv.slots.Count; i++)
            {
                var sl = inv.slots[i];
                int kind = sl.kind switch
                {
                    ShopSlotKind.Passive => ShopGpu.KindPassive,
                    ShopSlotKind.Consumable => ShopGpu.KindCons,
                    ShopSlotKind.Weapon => ShopGpu.KindWeapon,
                    ShopSlotKind.Dice => ShopGpu.KindDice,
                    ShopSlotKind.WeaponMaterial => ShopGpu.KindMaterial,
                    _ => ShopGpu.KindEmpty
                };
                int id = -1;
                if (!string.IsNullOrEmpty(sl.itemId))
                {
                    bool ok = kind == ShopGpu.KindCons ? RunTables.ConsIdByName.TryGetValue(sl.itemId, out id)
                            : kind == ShopGpu.KindDice ? RunTables.DieIdByName.TryGetValue(sl.itemId, out id)
                            : RunTables.ItemIdByName.TryGetValue(sl.itemId, out id);
                    if (!ok) throw new Exception("[F-shop] 棚の品が表に無い: " + sl.itemId);
                }
                ShopGpu.SetSlotRaw(ref sh, i, ShopGpu.PackSlot(kind, id + 1, sl.price, sl.originalPrice, sl.discountPct, sl.sold ? 1 : 0));
            }
            for (int i = 0; i < gm.TerminalShop.Count; i++)
            {
                var ts = gm.TerminalShop[i];
                ShopGpu.SetTermRaw(ref sh, i, ShopGpu.PackTermSlot(RunTables.TermIdByName[ts.id], ts.price, ts.sold ? 1 : 0));
            }
            return sh;
        }

        static void DumpCfg(AutoRunner ar)
        {
            var sb = new StringBuilder();
            void Dump(string title, Type t, object o, BindingFlags f)
            {
                sb.AppendLine("## " + title);
                foreach (var fi in t.GetFields(f).OrderBy(x => x.Name))
                {
                    if (fi.IsLiteral && !fi.IsInitOnly && fi.FieldType != typeof(int) && fi.FieldType != typeof(float) && fi.FieldType != typeof(bool)) continue;
                    var ft = fi.FieldType;
                    if (!(ft.IsPrimitive || ft.IsEnum || ft == typeof(string) || ft == typeof(float[]) || ft == typeof(int[]))) continue;
                    object v; try { v = fi.IsLiteral ? fi.GetRawConstantValue() : fi.GetValue(o); } catch { continue; }
                    string vs = v is float[] fa ? string.Join(",", fa) : v is int[] ia ? string.Join(",", ia) : v?.ToString();
                    sb.AppendLine($"{fi.Name} = {vs}");
                }
            }
            Dump("AutoRunner (インスタンス)", typeof(AutoRunner), ar, P);
            Dump("AutoRunner (静的)", typeof(AutoRunner), null, PS);
            Dump("V3Flags", typeof(V3Flags), ar.v3, P);
            Dump("PolicyParameters.Current", typeof(PolicyParameters), PolicyParameters.Current, P);
            Dump("LearnedPriorityProvider", typeof(LearnedPriorityProvider), null, PS);
            Dump("InventoryPower", typeof(InventoryPower), null, PS);
            Dump("BuildSynergy", typeof(BuildSynergy), null, PS);
            sb.AppendLine("## その他");
            sb.AppendLine("IsShopRobberyUnlocked = " + MetaProgression.MetaBuffApplicator.IsShopRobberyUnlocked());
            sb.AppendLine("CritRatePctBonus = " + MetaProgression.MetaBuffApplicator.GetCritRatePctBonus());
            foreach (var pn in new[] { "IsSuperTailMode", "IsUltraMacroActive", "EffectiveWiringSkill" })
                sb.AppendLine(pn + " = " + typeof(AutoRunner).GetProperty(pn, P)?.GetValue(ar));
            sb.AppendLine("BotHooks.AxisFocus = " + BotHooks.AxisFocus + "・BanIds = " + BotHooks.BanIds.Count);
            try { File.WriteAllText(Path.Combine(Program.Work, "shop_cfg.txt"), sb.ToString(), new UTF8Encoding(false)); } catch (IOException) { }   // [まとめ 9] 並べた本物の取り直しが同じ所に書く (診断だけ)
        }
    }
}
