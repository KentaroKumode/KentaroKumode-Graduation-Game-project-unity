// 第 2 波・敵のパッシブ (CPU の側): パッシブの名前 → E_Flags のビット・突き合わせで回す敵の組 (--enemies)・見張り。
using System;
using System.Collections.Generic;
using System.Linq;
using CombatSystem;
using GameLoop;
using ItemSystem.PassiveSkills.Effects;

namespace GpuSim
{
    public static class EnemyTables
    {
        /// <summary>E_Flags のビットの順のパッシブの id (効果クラスの SkillId・直書きしない)。 EnemyFx の定数と同じ並び。</summary>
        public static readonly string[] Names =
        {
            new Undying().SkillId, new Sprint().SkillId, new Trapper().SkillId, new BruteForce().SkillId, new Flight().SkillId, new HardScales().SkillId,
            new CrackingArmor().SkillId, new StackingArmor().SkillId, new TailStrike().SkillId, new Rampage().SkillId, new Ethereal().SkillId, new Curse().SkillId,
            new Immovable().SkillId, new CounterStance().SkillId, new HoningDuel().SkillId, new EliteVigor().SkillId, new EliteDecree13().SkillId, new EliteLizard().SkillId,
            new EliteWraith().SkillId, new EliteGolem().SkillId, new EliteMinotaur().SkillId, new EliteDarkKnight().SkillId, new MultiHead().SkillId, new Regeneration().SkillId,
            new DemonAura().SkillId, new Hellfire().SkillId, new Lifesteal().SkillId, new NightLord().SkillId, new DeathSentence().SkillId, new IntimidatePlus().SkillId,
            new Decree13th().SkillId,
        };

        /// <summary>突き合わせの既定の敵 (段取り 2〜4 の 13 種・秘宝の流れの突き合わせはこの組のまま)。</summary>
        public static readonly string[] Base =
        {
            "slime", "goblin", "kobold", "skeleton", "wolf", "slime_elite", "goblin_elite", "kobold_elite", "skeleton_elite", "wolf_elite",
            "carapace_crawler", "greatshield_sentry", "farm_crate",
        };

        /// <summary>移した作りの敵か (攻撃ロール方式・大技なし)。 ボスは混乱ゲージ・大技 (深さ 3 の周期を含む)・署名ダイス・ヴェスカの段の無い物だけ (いまは〈boss_layer1〉)。
        /// 移していないパッシブは Flags が止める。</summary>
        /// <summary>[F-cmb2] つなぎだけ: 出目の無い旧ダイス方式の敵 (diceCount 0・〈boss_layer0〉= 攻撃は基礎攻撃だけ) も通す。 1 戦闘の組 (all ほか) の並びは変えない。</summary>
        public static bool AllowNoDice;   // [F-cmb2]
        public static bool Portable(EnemyData e) => e != null && (e.UsesAttackRoll || AllowNoDice && e.diceCount <= 0 && (e.diceFaces == null || e.diceFaces.Length == 0) && e.heavyPeriod <= 0 && (!BossIds.IsBoss(e.id) || SimpleBoss(e.id))) && (!BossIds.IsBoss(e.id) ? e.heavyPeriod <= 0 : SimpleBoss(e.id) || BossTables.IsPorted(e.id));   // 第 3 波: 仕掛けのあるボスは BossTables.Ported (層 2〜6)・第 4 波: ヴェスカの 4 段 (IsPorted)

        /// <summary>ボスの仕掛け (混乱ゲージ・ダウン・大技・署名ダイス・ヴェスカ) を 1 つも持たないボス。 ボスで変わるのは秘宝の処刑の線だけ (EnemyFx の eBoss)。</summary>
        public static bool SimpleBoss(string id)
            => BossIds.IsBoss(id) && BossParams.DownGauge(id).max <= 0 && !BossParams.Depth3Heavy(id) && !BossParams.IsSignatureDiceBoss(id) && BossIds.VescaStageOf(id) == 0;

        /// <summary>--enemies の組: base (既定) / L1・L3・L5・L6 (その層の雑魚とエリート) / normal (ボスでない移せる敵の全部) / boss (移せるボス) / all / w2 (取りまとめ 2 の 45 種) / 敵の id のカンマ区切り。</summary>
        public static string[] Select(string set)
        {
            if (string.IsNullOrEmpty(set) || set == "base") return Base;
            if (set == "vesca" || set == "vesca1") return VescaTables.Ids;
            if (set == "pair") return PairTables.Ids();   // [rest-a] 本物のランで出る 2 体戦の組 (1 体目の並び + 2 体目の並び)   // 第 4 波: ヴェスカの 4 段 (vesca = 戦闘 c は段 c % 4 + 1 から・vesca1 = いつも段 1 から最後まで)
            if (set == "pursuer" || set == "pursuer2") return CxPursuer.Ids(set == "pursuer2");   // 追跡者 (単体 / 〈群れ呼び〉の手下の 2 体戦)   // [F-cx]
            if (set == "sg") return new[] { BossIds.Layer5Hidden };   // [rest-b] 5 層裏 (all / boss には入れない)   // 第 4 波: ヴェスカの 4 段 (vesca = 戦闘 c は段 c % 4 + 1 から・vesca1 = いつも段 1 から最後まで)
            // 第 4 波: ヴェスカは all / boss / normal に入れない (まとめ 3 の組の中身を変えない・--enemies vesca で回す)
            var all = EnemyDatabase.AllIds().Select(EnemyDatabase.Get).Where(Portable).Where(e => !VescaTables.IsVesca(e.id) && !RestBTables.IsSg(e.id) /* [rest-b] */).OrderBy(e => e.floor).ThenBy(e => e.id, StringComparer.Ordinal).ToList();
            if (set == "normal") return all.Where(e => !BossIds.IsBoss(e.id)).Select(e => e.id).ToArray();
            if (set == "boss") return all.Where(e => BossIds.IsBoss(e.id)).Select(e => e.id).ToArray();
            if (set == "all") return all.Select(e => e.id).ToArray();
            // 第 3 波: w2 = 取りまとめ 2 の 45 種 (ボスの仕掛け・大技の無い敵だけ = all から層 2〜6 のボスと〈boss_layer_tut〉を除く)
            if (set == "w2") return all.Where(e => e.heavyPeriod <= 0 && !BossTables.IsPorted(e.id)).Select(e => e.id).ToArray();
            if (set.Length == 2 && set[0] == 'L' && char.IsDigit(set[1]))
            {
                int fl = set[1] - '0';
                var l = all.Where(e => e.floor == fl && !BossIds.IsBoss(e.id)).Select(e => e.id).ToArray();
                if (l.Length == 0) throw new Exception("その層に移せる敵が無い: " + set);
                return l;
            }
            var ids = set.Split(',');
            foreach (var id in ids) if (EnemyDatabase.Get(id) == null && CxPursuer.Get(id) == null /* [F-cmb2] 追跡者の作り変えた敵 */) throw new Exception("敵が無い: " + id);
            return ids;
        }

        /// <summary>敵のパッシブ → E_Flags。 移していないパッシブなら止める。 同じ出来事で順が結果を変える組 (〈虚体〉→〈精鋭レイス〉) は enemies.json の並びを確かめる。</summary>
        public static int Flags(EnemyData e)
        {
            int f = 0, ethereal = -1, wraith = -1, crack = -1, stack = -1, i = 0;
            foreach (var p in e.passiveSkills ?? new List<EnemyPassiveEntry>())
            {
                int b = Array.IndexOf(Names, p.internalName);
                if (b < 0 && (BossTables.IsBossPassive(p.internalName) || VescaTables.IsVescaPassive(p.internalName) || p.internalName == RestBTables.SgName)) { i++; continue; }   // [rest-b] 5 層裏は RestB   // 第 3 波: ボスのパッシブは BossTables.Flags (E_BossFlags)・第 4 波: ヴェスカは VescaTables (E_VFlags)
                if (b < 0) throw new Exception("移していないパッシブ: " + e.id + " / " + p.internalName);
                if ((f & (1 << b)) != 0) throw new Exception("同じパッシブを 2 度持つ (本物は 1 回だけ登録): " + e.id + " / " + p.internalName);
                f |= 1 << b;
                if (p.internalName == Names[6]) crack = i;
                if (p.internalName == Names[7]) stack = i;
                if (p.internalName == Names[10]) ethereal = i;
                if (p.internalName == Names[18]) wraith = i;
                i++;
            }
            if (ethereal >= 0 && wraith >= 0 && wraith < ethereal) throw new Exception("〈精鋭レイス〉が〈虚体〉より前 (EnemyFx.PreReceive の順と違う): " + e.id);
            if (stack >= 0 && crack >= 0 && stack < crack) f |= EnemyFx.StackFirst;
            return f;
        }

        /// <summary>網羅の一覧 (パッシブごとに: 持たせた戦闘 / GPU で状態を動かした戦闘)。 0 の物は「通っていない」。</summary>
        public static string Coverage(int[] held, int[] fired, out int zero)
        {
            var sb = new System.Text.StringBuilder("敵のパッシブの網羅 (持っていた戦闘 / GPU で状態を動かした戦闘):");
            var zl = new List<string>(); zero = 0;
            for (int b = 0; b < Names.Length; b++)
            {
                if (held[b] == 0) continue;
                sb.Append($"\n  {Names[b]}: {held[b]} / {fired[b]}");
                if (fired[b] == 0) { zero++; zl.Add(Names[b]); }
            }
            sb.Append($"\n網羅で 0 のパッシブ: {zero}" + (zero > 0 ? " (" + string.Join("・", zl) + ")" : ""));
            return sb.ToString();
        }
    }
}
