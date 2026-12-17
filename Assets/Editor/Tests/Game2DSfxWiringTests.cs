#if UNITY_EDITOR
using System.IO;
using CombatSystem;
using GameLoop;
using NUnit.Framework;
using UI.Game2D;
using UI.Game2D.Battle;

namespace AutoTest.EditorTests
{
    /// <summary>
    /// SFX 仕分け B2（既存 WAV 流用配線 14 件）のクリップ実在・消耗品音分岐・画面オープンピッチ回帰テスト。
    /// </summary>
    [TestFixture]
    public sealed class Game2DSfxWiringTests
    {
        private const string SfxDir = "Assets/Resources/Game2D/Sfx";

        [Test]
        public void AllB2ReferencedClips_ExistAndAreNonEmpty()
        {
            string[] clips =
            {
                "alert", "block", "hit_shield", "ui_confirm", "ui_open",
                "gui_out", "step", "wire", "recon", "coin_few_1",
                "dice_1", "dice_2", "dice_3",
            };
            foreach (var c in clips)
            {
                string path = Path.Combine(SfxDir, c + ".wav");
                Assert.That(File.Exists(path), Is.True, $"B2 参照 WAV が欠落: {path}");
                Assert.That(new FileInfo(path).Length, Is.GreaterThan(0), $"B2 参照 WAV が空: {path}");
            }
        }

        [Test]
        public void ResolveConsumableSfx_DistinguishesRapierHealShieldAndBuff()
        {
            Game2DSfx.ResolveConsumableSfx(ItemIds.ChevalierRapier, out string pRap, out string fbRap, out float vRap, out float pitRap, out float fbPitRap);
            Assert.That(pRap, Is.EqualTo("hit_shield"));
            Assert.That(fbRap, Is.Null);
            Assert.That(vRap, Is.GreaterThan(0f));
            Assert.That(pitRap, Is.GreaterThan(1f));
            Assert.That(fbPitRap, Is.GreaterThan(1f));

            Game2DSfx.ResolveConsumableSfx(ItemIds.HealPotion1, out string pHeal, out string fbHeal, out float vHeal, out float pitHeal, out float fbPitHeal);
            Assert.That(pHeal, Is.EqualTo("consumable_heal"));
            Assert.That(fbHeal, Is.EqualTo("ui_confirm"));
            Assert.That(vHeal, Is.GreaterThan(0f));
            Assert.That(pitHeal, Is.EqualTo(1f).Within(0.001f));
            Assert.That(fbPitHeal, Is.GreaterThan(1f));

            Game2DSfx.ResolveConsumableSfx(ItemIds.Talisman1, out string pSh, out string fbSh, out float vSh, out float pitSh, out float fbPitSh);
            Assert.That(pSh, Is.EqualTo("shield_gain"));
            Assert.That(fbSh, Is.EqualTo("block"));
            Assert.That(vSh, Is.GreaterThan(0f));
            Assert.That(fbPitSh, Is.GreaterThan(1f));

            Game2DSfx.ResolveConsumableSfx(ItemIds.PowerOil1, out string pBuf, out string fbBuf, out float vBuf, out float pitBuf, out float fbPitBuf);
            Assert.That(pBuf, Is.EqualTo("consumable_use"));
            Assert.That(fbBuf, Is.EqualTo("ui_confirm"));
            Assert.That(fbPitBuf, Is.LessThan(fbPitHeal), "フォールバック時も回復系とバフ系で音程が分かれていること");

            // 4 引数互換 API が専用 WAV 有無に応じて有効クリップを返す
            Game2DSfx.ResolveConsumableSfx(ItemIds.HealPotion1, out string effHeal, out float effVHeal, out _);
            Assert.That(effHeal, Is.EqualTo("consumable_heal").Or.EqualTo("ui_confirm"));
            Assert.That(effVHeal, Is.GreaterThan(0f));
        }

        [Test]
        public void PlayOrFallback_ResolveFallback_SelectsPrimaryOrFallbackCorrectly()
        {
            // primary が存在する場合は primary + 指定 vol/pitch
            bool okPrimary = Game2DSfx.ResolveFallback("parry_success", "decide", true, 1.0f, 1.05f, 0.8f, 1.25f, out string c1, out float v1, out float p1);
            Assert.That(okPrimary, Is.True);
            Assert.That(c1, Is.EqualTo("parry_success"));
            Assert.That(v1, Is.EqualTo(1.0f).Within(0.001f));
            Assert.That(p1, Is.EqualTo(1.05f).Within(0.001f));

            // primary が未配置の場合は fallback + fallbackVol/fallbackPitch 優先
            bool okFallbackOverride = Game2DSfx.ResolveFallback("parry_success", "decide", false, 1.0f, 1.0f, 0.8f, 1.25f, out string c2, out float v2, out float p2);
            Assert.That(okFallbackOverride, Is.True);
            Assert.That(c2, Is.EqualTo("decide"));
            Assert.That(v2, Is.EqualTo(0.8f).Within(0.001f));
            Assert.That(p2, Is.EqualTo(1.25f).Within(0.001f));

            // fallbackVol < 0 / fallbackPitch <= 0 のときは vol / pitch を引き継ぐ
            bool okFallbackInherit = Game2DSfx.ResolveFallback("combo_lock", "decide", false, 0.56f, 1.24f, -1f, -1f, out string c3, out float v3, out float p3);
            Assert.That(okFallbackInherit, Is.True);
            Assert.That(c3, Is.EqualTo("decide"));
            Assert.That(v3, Is.EqualTo(0.56f).Within(0.001f));
            Assert.That(p3, Is.EqualTo(1.24f).Within(0.001f));

            // primary 無し・fallback 空の場合は false (無音)
            bool okNone = Game2DSfx.ResolveFallback("missing_clip", null, false, 1f, 1f, -1f, -1f, out string c4, out _, out _);
            Assert.That(okNone, Is.False);
            Assert.That(c4, Is.Null);
        }

        [Test]
        public void Phase2DecoupledClips_All35LiteralsPresent_AndDirectFixesApplied()
        {
            string scriptsRoot = "Assets/Scripts";
            var allCode = new System.Text.StringBuilder();
            foreach (var f in Directory.GetFiles(scriptsRoot, "*.cs", SearchOption.AllDirectories))
                allCode.AppendLine(File.ReadAllText(f));
            string merged = allCode.ToString();

            string[] phase2Clips =
            {
                // Lethal Parry / Revive / Last Stand (6)
                "parry_cue", "parry_success", "last_stand_shatter", "revive_relic_break", "revive_recover", "last_stand_recover",
                // Combo Dock (6)
                "combo_open", "combo_close", "combo_step_add", "combo_step_mult", "combo_step_crit", "combo_lock",
                // Guard / Counter (3)
                "just_guard", "guard_counter", "enemy_guard_warn",
                // Support Arrows (3)
                "sup_arrow_launch", "sup_arrow_hit", "sup_arrow_miss",
                // Battle Warnings & System State (4)
                "boss_heavy_warn", "escalation_up", "battle_relic_trig", "battle_state_shift",
                // Chest / Card Open (3)
                "chest_land", "chest_open", "chest_legendary",
                // Consumables (2 + #198 shield_gain)
                "consumable_heal", "consumable_use", "shield_gain",
                // Rinkai Burst & Super Burst (2)
                "rinkai_burst", "rinkai_super_burst",
                // Stamp / Ticket / Challenge / Event Die (6)
                "stamp_seal", "ticket_tear", "challenge_lv10", "challenge_confirm", "event_die_success", "event_die_fail",
            };
            Assert.That(phase2Clips.Length, Is.EqualTo(36), "新規 35 種 + 既存 #198 shield_gain = 36 件");
            foreach (var clip in phase2Clips)
                Assert.That(merged, Does.Contain("\"" + clip + "\""), $"Phase 2 クリップ文字列リテラル \"{clip}\" が C# に見当たらない (sfx_real_apply.py 保護対象)");

            // Direct Fix 1: EventDieCheckOverlay は欠損 WAV "dice_roll" を参照しない
            string dieOverlay = File.ReadAllText("Assets/Scripts/UI/Game2D/Screens/EventDieCheckOverlay.cs");
            Assert.That(dieOverlay, Does.Not.Contain("\"dice_roll\""), "EventDieCheckOverlay に欠損クリップ \"dice_roll\" が残存");
            Assert.That(dieOverlay, Does.Contain("Game2DSfx.DiceRoll("));

            // Direct Fix 2: ショップ強盗発覚は battle_start を使う
            string phaseScreens = File.ReadAllText("Assets/Scripts/UI/Game2D/Screens/Game2DPhaseScreens.cs");
            Assert.That(phaseScreens, Does.Contain("Game2DSfx.Play(\"battle_start\");"));

            // Direct Fix 3: ショップ売買 (buy / buy_card / sell) では ui_confirm を重ね鳴らししない
            string shopView = File.ReadAllText("Assets/Scripts/UI/Game2D/Screens/Game2DShopView.cs");
            Assert.That(shopView, Does.Contain("if (!IsTradeAction(b.action)) Game2DSfx.Play(b.primary ? \"ui_confirm\" : \"ui_click\");"));
            Assert.That(shopView, Does.Contain("if (!IsTradeAction(primaryAct)) Game2DSfx.Play(\"ui_confirm\");"));
            Assert.That(Game2DShopView.IsTradeAction("buy"), Is.True);
            Assert.That(Game2DShopView.IsTradeAction("buy_card"), Is.True);
            Assert.That(Game2DShopView.IsTradeAction("sell"), Is.True);
            Assert.That(Game2DShopView.IsTradeAction("leave"), Is.False);
            Assert.That(Game2DShopView.IsTradeAction("reroll"), Is.False);
        }

        [Test]
        public void Phase1MasterClips_All37ExistNonEmptyAndReferencedInCode()
        {
            string[] phase1Clips =
            {
                "ui_hover", "ui_click", "ui_confirm", "ui_open", "ui_close", "ui_tab", "ui_error", "decide",
                "dice_1", "dice_2", "dice_3", "wire", "hand_deal", "term_pickup", "term_fire",
                "slash_swing", "hit_slash", "hit_crit", "hit_axe", "crit_axe",
                "charge_shield", "charge_shield_crit", "hit_shield", "crit_shield",
                "block", "hit_enemy", "hurt", "chase_riser", "chase_hit", "flare_burst", "enemy_death", "down_gauge_break",
                "role_fired", "role_formed", "battle_start", "victory", "defeat",
            };
            Assert.That(phase1Clips.Length, Is.EqualTo(37));

            var allCode = new System.Text.StringBuilder();
            foreach (var f in Directory.GetFiles("Assets/Scripts", "*.cs", SearchOption.AllDirectories))
                allCode.AppendLine(File.ReadAllText(f));
            string merged = allCode.ToString();

            foreach (var clip in phase1Clips)
            {
                string path = Path.Combine(SfxDir, clip + ".wav");
                Assert.That(File.Exists(path), Is.True, $"Phase 1 マスター WAV が欠落: {path}");
                Assert.That(new FileInfo(path).Length, Is.GreaterThan(1000), $"Phase 1 マスター WAV が異常サイズ: {path}");
                if (!clip.StartsWith("dice_"))
                    Assert.That(merged, Does.Contain("\"" + clip + "\""), $"Phase 1 クリップ \"{clip}\" が C# コードから参照されていない");
            }
        }

        [Test]
        public void Phase2AMasterClips_All52ExistNonEmptyAndReferencedInCode()
        {
            string[] phase2AClips =
            {
                // D1 (11 AUTO)
                "parry_cue", "parry_success", "last_stand_shatter", "revive_relic_break", "revive_recover", "last_stand_recover",
                "just_guard", "guard_counter", "enemy_guard_warn", "rinkai_burst", "rinkai_super_burst",
                // D2 (14 AUTO + 3 WIRE)
                "combo_open", "combo_close", "combo_step_add", "combo_step_mult", "combo_step_crit", "combo_lock",
                "sup_arrow_launch", "sup_arrow_hit", "sup_arrow_miss",
                "boss_heavy_warn", "escalation_up", "battle_relic_trig", "battle_state_shift", "shield_gain",
                "poison_tick", "bleed_tick", "stall_terminal",
                // D3 (5 AUTO)
                "sup_reload_click", "sup_cannon_launch", "sup_cannon_boom", "sup_ap_hit", "sup_fire_pillar",
                // E1 (9 WIRE)
                "enemy_swing_blade", "enemy_swing_beast", "enemy_swing_arcane", "boss_mid_attack",
                "boss_king_attack", "boss_judge_flame", "boss_chev_thrust", "boss_vesca_strike", "boss_vesca_hex",
                // E2 (10 WIRE)
                "enemy_heavy_generic", "boss_heavy_king", "boss_heavy_judge", "boss_heavy_chev", "boss_heavy_vesca_stop",
                "boss_heavy_tenyo_sword", "boss_heavy_tenyo_shield", "boss_heavy_tenyo_ring",
                "vesca_stage_shatter", "vesca_stage_signal_off",
            };
            Assert.That(phase2AClips.Length, Is.EqualTo(52));

            var allCode = new System.Text.StringBuilder();
            foreach (var f in Directory.GetFiles("Assets/Scripts", "*.cs", SearchOption.AllDirectories))
                allCode.AppendLine(File.ReadAllText(f));
            string merged = allCode.ToString();

            foreach (var clip in phase2AClips)
            {
                string path = Path.Combine(SfxDir, clip + ".wav");
                Assert.That(File.Exists(path), Is.True, $"Phase 2A マスター WAV が欠落: {path}");
                Assert.That(new FileInfo(path).Length, Is.GreaterThan(1000), $"Phase 2A マスター WAV が異常サイズ: {path}");
                Assert.That(merged, Does.Contain("\"" + clip + "\""), $"Phase 2A クリップ \"{clip}\" が C# コードから参照されていない");
                Assert.That(Game2DSfx.ClipGainOf(clip), Is.EqualTo(1f).Within(1e-4f), $"Phase 2A クリップ \"{clip}\" に旧レガシー ClipGains 補正が残存");
            }
        }

        [Test]
        public void Phase2AResolvers_MapAllEnemyBossAndTransitionClipsDeterministically()
        {
            // E1: 敵・ボス通常攻撃
            Assert.That(Game2DSfx.ResolveEnemySwingSfx("goblin", null), Is.EqualTo("enemy_swing_blade"));
            Assert.That(Game2DSfx.ResolveEnemySwingSfx("dark_knight_elite", null), Is.EqualTo("enemy_swing_blade"));
            Assert.That(Game2DSfx.ResolveEnemySwingSfx(null, null), Is.EqualTo("enemy_swing_blade"));
            Assert.That(Game2DSfx.ResolveEnemySwingSfx("wolf_elite", null), Is.EqualTo("enemy_swing_beast"));
            Assert.That(Game2DSfx.ResolveEnemySwingSfx("golem", null), Is.EqualTo("enemy_swing_beast"));
            Assert.That(Game2DSfx.ResolveEnemySwingSfx("greatshield_sentry", null), Is.EqualTo("enemy_swing_beast"));
            Assert.That(Game2DSfx.ResolveEnemySwingSfx("wraith", null), Is.EqualTo("enemy_swing_arcane"));
            Assert.That(Game2DSfx.ResolveEnemySwingSfx("elder_vampire", null), Is.EqualTo("enemy_swing_arcane"));
            Assert.That(Game2DSfx.ResolveEnemySwingSfx("13th_death_elite", null), Is.EqualTo("enemy_swing_arcane"));
            Assert.That(Game2DSfx.ResolveEnemySwingSfx(BossIds.Layer1Goblin, null), Is.EqualTo("boss_mid_attack"));
            Assert.That(Game2DSfx.ResolveEnemySwingSfx(BossIds.Layer3Mirror, null), Is.EqualTo("boss_mid_attack"));
            Assert.That(Game2DSfx.ResolveEnemySwingSfx(BossIds.Layer5Judgment, null), Is.EqualTo("boss_mid_attack"));
            Assert.That(Game2DSfx.ResolveEnemySwingSfx(BossIds.Layer6Ash, "move-king-attack"), Is.EqualTo("boss_king_attack"));
            Assert.That(Game2DSfx.ResolveEnemySwingSfx(null, "move-chev-thrust"), Is.EqualTo("boss_chev_thrust"));
            Assert.That(Game2DSfx.ResolveEnemySwingSfx(BossIds.VescaP2, null), Is.EqualTo("boss_vesca_strike"));

            // E1: PlayMove 経路のボス固有技
            Assert.That(Game2DSfx.ResolveBossMoveSfx("move-judge-flame"), Is.EqualTo("boss_judge_flame"));
            Assert.That(Game2DSfx.ResolveBossMoveSfx("move-relic-strike"), Is.EqualTo("boss_vesca_strike"));
            Assert.That(Game2DSfx.ResolveBossMoveSfx("move-relic-hex"), Is.EqualTo("boss_vesca_hex"));
            Assert.That(Game2DSfx.ResolveBossMoveSfx("move-king-regen"), Is.Null);

            // E2: ボス大技・天与・ヴェスカ形態移行
            Assert.That(BossFx.ResolveHeavySfx(BossFx.Kind.King, 0), Is.EqualTo("boss_heavy_king"));
            Assert.That(BossFx.ResolveHeavySfx(BossFx.Kind.Judge, 0), Is.EqualTo("boss_heavy_judge"));
            Assert.That(BossFx.ResolveHeavySfx(BossFx.Kind.Chevalier, 0), Is.EqualTo("boss_heavy_chev"));
            Assert.That(BossFx.ResolveHeavySfx(BossFx.Kind.Vesca, 0), Is.EqualTo("boss_heavy_vesca_stop"));
            Assert.That(BossFx.ResolveHeavySfx(BossFx.Kind.VescaFinal, (int)TenyoHeavy.Gift.Sword), Is.EqualTo("boss_heavy_tenyo_sword"));
            Assert.That(BossFx.ResolveHeavySfx(BossFx.Kind.VescaFinal, (int)TenyoHeavy.Gift.Shield), Is.EqualTo("boss_heavy_tenyo_shield"));
            Assert.That(BossFx.ResolveHeavySfx(BossFx.Kind.Vesca, (int)TenyoHeavy.Gift.Ring), Is.EqualTo("boss_heavy_tenyo_ring"));
            Assert.That(BossFx.ResolveHeavySfx(BossFx.Kind.None, 0), Is.EqualTo("enemy_heavy_generic"));
            Assert.That(BossFx.ResolveTransitionSfx(false), Is.EqualTo("vesca_stage_shatter"));
            Assert.That(BossFx.ResolveTransitionSfx(true), Is.EqualTo("vesca_stage_signal_off"));
        }

        [Test]
        public void ExitConfirmDefs_UseDistinctOpenPitchForVesca()
        {
            var normal = Game2DNavExtras.BuildNormalExitDef(50, 60, 10, 20, null, null);
            var vesca = Game2DNavExtras.BuildVescaExitDef(50, 60, null, null);

            Assert.That(normal.openPitch, Is.EqualTo(1f).Within(0.001f));
            Assert.That(vesca.openPitch, Is.LessThan(0.8f).And.GreaterThan(0.5f));
        }
    }
}
#endif
