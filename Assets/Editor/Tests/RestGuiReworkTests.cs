#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using CombatSystem;
using GameLoop;
using ItemSystem;
using NUnit.Framework;
using UI.Game2D;
using UnityEngine;

namespace AutoTest.EditorTests
{
    /// <summary>
    /// 休憩画面 Plan A 刷新 & 4 儀式演出（HP ルビー/琥珀回復・武器鍛造 鞄ポップアウト→3打厳密2×2放射衝撃波→鞄帰還・
    /// 山札裁断焼却・カード融合翡翠刻印）およびピクセルパーフェクト焚き火の EditMode 検証テスト。
    /// </summary>
    [TestFixture]
    public sealed class RestGuiReworkTests
    {
        private static Game2DRestView MakeSampleRestView(int hp = 32, int maxHp = 50, int prov = 6, int mats = 4)
        {
            var v = new Game2DRestView
            {
                hp = hp,
                maxHp = maxHp,
                provision = prov,
                provisionCap = 10,
                coins = 120,
                materials = mats,
                animTimeOverride = 0.45f,
                lastStandOverride = false,
            };
            v.opts = new List<Game2DRestView.Opt>
            {
                new Game2DRestView.Opt { name = "休む", icon = "rest_heal", verb = "休む", isRecovery = true, hpGain = 15, desc = "ターンも物資も使わない", note = "HP +15", noteTone = Game2DRestFx.GreenHi },
                new Game2DRestView.Opt { name = "多めに休む", icon = "rest_more", verb = "多めに休む", isRecovery = true, hpGain = 25, provDelta = -1, desc = "物資 1・2T消費", note = "物資1・2T", noteTone = Game2DRestFx.Gold2 },
                new Game2DRestView.Opt { name = "鍛える", icon = "rest_forge", verb = "武器を鍛える", isRecovery = false, matDelta = -2, desc = "素材 2 で強化する", note = "素材 2", noteTone = Game2DRestFx.DimC },
                new Game2DRestView.Opt { name = "山札から抜く", icon = "rest_trim", verb = "抜く札を選ぶ", isRecovery = false, desc = "1 枚抜く", note = "山札 12枚", noteTone = Game2DRestFx.DimC },
                new Game2DRestView.Opt { name = "カードを強化する", shortName = "カード強化", icon = "rest_upgrade", verb = "強化札を選ぶ", isRecovery = false, matDelta = -4, desc = "素材 4 で強化する", note = "素材 4", noteTone = Game2DRestFx.DimC },
            };
            return v;
        }

        [Test]
        public void PlanAGeometry_NoGoldInRestHud_AndNoT2T3T4Strings()
        {
            // Plan A v2 確定座標
            Assert.That(Game2DRestView.ActionsFocusRect, Is.EqualTo(new RectInt(13, 194, 454, 65)));
            Assert.That(Game2DRestView.BtnX, Is.EqualTo(new[] { 13, 103, 203, 293, 383 }));
            Assert.That(Game2DRestView.BtnW, Is.EqualTo(84));
            Assert.That(Game2DRestView.BtnH, Is.EqualTo(65));
            Assert.That(Game2DRestView.RailX, Is.EqualTo(13));
            Assert.That(Game2DRestView.RailY, Is.EqualTo(148));
            Assert.That(Game2DRestView.RailW, Is.EqualTo(454));
            Assert.That(Game2DRestView.RailH, Is.EqualTo(36));

            // 休憩上部 HUD に金貨を描かない・中段に重複ミニ HP バーを描かない
            string restViewSrc = File.ReadAllText("Assets/Scripts/UI/Game2D/Screens/Game2DRestView.cs");
            string restFxSrc = File.ReadAllText("Assets/Scripts/UI/Game2D/Screens/Game2DRestFx.cs");
            Assert.That(restViewSrc, Does.Not.Contain("StatGold"));
            Assert.That(restViewSrc, Does.Not.Contain("CoinIcon"));
            Assert.That(restViewSrc, Does.Not.Contain("DrawRestLiquidBar1x"));
            Assert.That(restFxSrc, Does.Not.Contain("CoinIcon"));
            Assert.That(restFxSrc, Does.Not.Contain("UiIcon(\"coin\")"));

            // 公式レアリティ表記のみ (開発用 T2/T3/T4 厳禁)
            Assert.That(Game2DRestFx.OfficialRarityLabel(ItemRarity.SILVER, 0, false), Is.EqualTo("銀"));
            Assert.That(Game2DRestFx.OfficialRarityLabel(ItemRarity.SILVER, 1, false), Is.EqualTo("銀+"));
            Assert.That(Game2DRestFx.OfficialRarityLabel(ItemRarity.GOLD, 0, true), Is.EqualTo("金 進化"));
            Assert.That(Game2DRestFx.OfficialRarityLabel(ItemRarity.LEGENDARY, 0, true), Is.EqualTo("伝説 進化"));
            Assert.That(Game2DRestFx.OfficialRarityLabel(ItemRarity.LEGENDARY, 1, false), Is.EqualTo("伝説+"));
            foreach (var r in new[] { ItemRarity.BRONZE, ItemRarity.SILVER, ItemRarity.GOLD, ItemRarity.LEGENDARY })
            {
                string l0 = Game2DRestFx.OfficialRarityLabel(r, 0, false);
                string l1 = Game2DRestFx.OfficialRarityLabel(r, 1, true);
                Assert.That(l0, Does.Not.Contain("T2").And.Not.Contain("T3").And.Not.Contain("T4"));
                Assert.That(l1, Does.Not.Contain("T2").And.Not.Contain("T3").And.Not.Contain("T4"));
            }

            // 全 5 行動描画が無例外で通り、常にアニメーション true を返す
            var v = MakeSampleRestView();
            var pix = new KitPix(Game2DLayout.Width, Game2DLayout.Height);
            var area = new RectInt(0, 0, Game2DLayout.Width, Game2DLayout.Height);
            for (int s = 0; s < 5; s++)
            {
                v.sel = s;
                bool live = v.Draw(pix, area, 0);
                Assert.That(live, Is.True, $"Rest screen must stay live for campfire on sel={s}");
                Assert.DoesNotThrow(() => v.DrawOverlay(pix));
            }
        }

        [Test]
        public void CampfirePixelPerfect_LockedToEvenXOddYGrid_AndCycles8Frames()
        {
            Assert.That(Game2DRestFx.CampfireAnchorX % 2, Is.EqualTo(0), "Campfire X must be even");
            Assert.That(Game2DRestFx.CampfireAnchorY % 2, Is.EqualTo(1), "Campfire Y must be ODD matching rest_bg.png.bytes");
            Assert.That(Game2DRestFx.CampfireFrames8.Length, Is.EqualTo(8));

            var seenFrames = new HashSet<int>();
            for (int f = 0; f < 8; f++)
            {
                int idx = Game2DRestFx.CampfireFrameIndex(f * 0.125f + 0.01f);
                seenFrames.Add(idx);
                Assert.That(Game2DRestFx.CampfireFrames8[f].Length, Is.EqualTo(13));
                foreach (var row in Game2DRestFx.CampfireFrames8[f])
                    Assert.That(row.Length, Is.EqualTo(13));
            }
            Assert.That(seenFrames.Count, Is.EqualTo(8), "8 distinct frames must cycle within 1.0s");

            // 実描画した全 8 コマの炎セル ('.' 以外) が厳密 (x=even, y=ODD) 2×2 ブロック 4 画素一致であること、
            // さらに火の粉 (drawEmbers 差分) も全て厳密 (even, odd) 2×2 ブロックであること
            var p0 = new KitPix(480, 270);
            var p1 = new KitPix(480, 270);
            Color32 At(KitPix kp, int x, int y) => kp.px[(kp.h - 1 - y) * kp.w + x];

            for (int f = 0; f < 8; f++)
            {
                float t = f * 0.125f + 0.01f;
                Game2DRestFx.DrawPixelPerfectRestBg(p0, t, yLimit: 164, drawEmbers: false);
                var grid = Game2DRestFx.CampfireFrames8[f];
                for (int r = 0; r < grid.Length; r++)
                {
                    int gy = Game2DRestFx.CampfireAnchorY + r * 2;
                    for (int c = 0; c < grid[r].Length; c++)
                    {
                        if (grid[r][c] == '.') continue;
                        int gx = Game2DRestFx.CampfireAnchorX + c * 2;
                        var c00 = At(p0, gx, gy);
                        Assert.That(At(p0, gx + 1, gy), Is.EqualTo(c00), $"Flame 2x2 mismatch f={f} at ({gx},{gy})");
                        Assert.That(At(p0, gx, gy + 1), Is.EqualTo(c00), $"Flame 2x2 mismatch f={f} at ({gx},{gy})");
                        Assert.That(At(p0, gx + 1, gy + 1), Is.EqualTo(c00), $"Flame 2x2 mismatch f={f} at ({gx},{gy})");
                    }
                }
            }

            // フレーム間変化と火の粉 2×2 格子検証
            Game2DRestFx.DrawPixelPerfectRestBg(p0, 0.02f, yLimit: 164, drawEmbers: false);
            Game2DRestFx.DrawPixelPerfectRestBg(p1, 0.28f, yLimit: 164, drawEmbers: false);
            int diffCells = 0;
            for (int gy = 73; gy <= 97; gy += 2)
                for (int gx = 152; gx <= 176; gx += 2)
                {
                    var c00 = At(p0, gx, gy);
                    var d00 = At(p1, gx, gy);
                    if (c00.r != d00.r || c00.g != d00.g || c00.b != d00.b) diffCells++;
                }
            Assert.That(diffCells, Is.GreaterThan(4), "Campfire frames must visibly animate across frames");

            Game2DRestFx.DrawPixelPerfectRestBg(p1, 0.02f, yLimit: 164, drawEmbers: true);
            int emberBlocks = 0;
            for (int gy = 1; gy < 163; gy += 2)
            {
                for (int gx = 0; gx < 480; gx += 2)
                {
                    var b00 = At(p0, gx, gy);
                    var e00 = At(p1, gx, gy);
                    if (b00.r != e00.r || b00.g != e00.g || b00.b != e00.b)
                    {
                        emberBlocks++;
                        Assert.That(At(p1, gx + 1, gy), Is.EqualTo(e00), $"Ember 2x2 mismatch at ({gx},{gy})");
                        Assert.That(At(p1, gx, gy + 1), Is.EqualTo(e00), $"Ember 2x2 mismatch at ({gx},{gy})");
                        Assert.That(At(p1, gx + 1, gy + 1), Is.EqualTo(e00), $"Ember 2x2 mismatch at ({gx},{gy})");
                    }
                }
            }
            Assert.That(emberBlocks, Is.GreaterThanOrEqualTo(1), "Rising 2x2 embers should be visible");
        }

        [Test]
        public void ForgePreview_AccuratelySimulates1Step_2StepGold_AndLegendaryEvolution_WithoutMutatingRun()
        {
            // 1) 1 段 (+昇格): 鍛鉄の剣 [銀] (素材 2) -> 鍛鉄の剣+ [銀+]
            var run1 = new RunState { equippedWeaponId = "鍛鉄の剣", weaponPlus = 0, weaponMaterials = 2 };
            var fp1 = Game2DPhaseScreens.BuildForgePreview(run1);
            Assert.That(fp1.hasWeapon, Is.True);
            Assert.That(fp1.canUpgrade, Is.True);
            Assert.That(fp1.steps, Is.EqualTo(1));
            Assert.That(fp1.totalCost, Is.EqualTo(2));
            Assert.That(fp1.beforeName, Is.EqualTo("鍛鉄の剣"));
            Assert.That(fp1.afterName, Is.EqualTo("鍛鉄の剣+"));
            Assert.That(fp1.beforeRarity, Is.EqualTo(ItemRarity.SILVER));
            Assert.That(fp1.afterRarity, Is.EqualTo(ItemRarity.SILVER));
            Assert.That(fp1.afterPlus, Is.EqualTo(1));
            Assert.That(fp1.defDelta, Is.GreaterThanOrEqualTo(1));
            Assert.That(run1.weaponPlus, Is.EqualTo(0), "Preview must not mutate RunState");
            Assert.That(run1.weaponMaterials, Is.EqualTo(2));

            // 2) 2 段連続進化: 鍛鉄の剣 [銀] (素材 4) -> [銀+] -> 銀の長剣 [金]
            var run2 = new RunState { equippedWeaponId = "鍛鉄の剣", weaponPlus = 0, weaponMaterials = 4 };
            var fp2 = Game2DPhaseScreens.BuildForgePreview(run2);
            Assert.That(fp2.canUpgrade, Is.True);
            Assert.That(fp2.steps, Is.EqualTo(2));
            Assert.That(fp2.totalCost, Is.EqualTo(4));
            Assert.That(fp2.hasIntermediatePlus, Is.True);
            Assert.That(fp2.afterItemId, Is.EqualTo("銀の長剣"));
            Assert.That(fp2.beforeRarity, Is.EqualTo(ItemRarity.SILVER));
            Assert.That(fp2.afterRarity, Is.EqualTo(ItemRarity.GOLD));
            Assert.That(fp2.afterPlus, Is.EqualTo(0));
            Assert.That(run2.equippedWeaponId, Is.EqualTo("鍛鉄の剣"), "Preview must not mutate equippedWeaponId");

            // 3) 伝説進化: 銀の長剣+ [金+] (素材 4) -> デュランダル [伝説]
            var run3 = new RunState { equippedWeaponId = "銀の長剣", weaponPlus = 1, weaponMaterials = 4 };
            var fp3 = Game2DPhaseScreens.BuildForgePreview(run3);
            Assert.That(fp3.canUpgrade, Is.True);
            Assert.That(fp3.steps, Is.EqualTo(1));
            Assert.That(fp3.totalCost, Is.EqualTo(4));
            Assert.That(fp3.beforeRarity, Is.EqualTo(ItemRarity.GOLD));
            Assert.That(fp3.afterRarity, Is.EqualTo(ItemRarity.LEGENDARY));
            Assert.That(fp3.afterItemId, Is.EqualTo("デュランダル"));

            // 4) 素材不足 & 最大強化 (デュランダル+)
            var runLow = new RunState { equippedWeaponId = "鍛鉄の剣", weaponPlus = 0, weaponMaterials = 1 };
            var fpLow = Game2DPhaseScreens.BuildForgePreview(runLow);
            Assert.That(fpLow.canUpgrade, Is.False);
            Assert.That(fpLow.isMaxed, Is.False);
            Assert.That(fpLow.nextStepCost, Is.EqualTo(2));
            Assert.That(fpLow.afterName, Is.EqualTo("鍛鉄の剣+"));

            var runMax = new RunState { equippedWeaponId = "デュランダル", weaponPlus = 1, weaponMaterials = 9 };
            var fpMax = Game2DPhaseScreens.BuildForgePreview(runMax);
            Assert.That(fpMax.canUpgrade, Is.False);
            Assert.That(fpMax.isMaxed, Is.True);
        }

        [Test]
        public void HealCeremony_Timeline_LastStandAmber_SkipAndCallbackTiming()
        {
            var v = MakeSampleRestView(hp: 32, maxHp: 50, prov: 6, mats: 2);
            int picked = -1;
            v.onPick = idx => picked = idx;
            v.sel = 1; // 多めに休む (+25, prov -1)
            v.Pick();

            Assert.That(v.CeremonyActive, Is.True);
            Assert.That(v.HealCeremony.Active, Is.True);
            Assert.That(picked, Is.EqualTo(-1), "onPick must NOT fire before heal ceremony completes");
            Assert.That(v.HealCeremony.CanSkip, Is.False, "Skip blocked during initial grace window");
            Assert.That(v.HealCeremony.DisplayHp, Is.EqualTo(32));

            // 途中経過 (0.48s): HP カウンタ伸び途中・物資は消費済み・スキップ解禁
            v.DebugSetCeremonyTime(0.48f);
            Assert.That(v.HealCeremony.CanSkip, Is.True);
            Assert.That(v.HealCeremony.DisplayHp, Is.GreaterThan(32).And.LessThan(50));
            Assert.That(v.HealCeremony.DisplayProvision, Is.EqualTo(5));

            // Ruby & Last Stand Amber の両描画が無例外かつ色調が異なること
            var pixRuby = new KitPix(480, 270);
            var pixAmber = new KitPix(480, 270);
            var area = new RectInt(0, 0, 480, 270);
            v.Draw(pixRuby, area, 0); v.DrawOverlay(pixRuby);

            v.HealCeremony.LastStand = true;
            v.lastStandOverride = true;
            v.Draw(pixAmber, area, 0); v.DrawOverlay(pixAmber);

            // ゲージ内部 (x=150, y=108) が Ruby (R>>G) vs Amber (G 高い) で明確に異なる
            Color32 cRuby = pixRuby.px[(269 - 108) * 480 + 150];
            Color32 cAmber = pixAmber.px[(269 - 108) * 480 + 150];
            Assert.That(cAmber.g, Is.GreaterThan(cRuby.g + 40), "Last Stand must render Amber liquid instead of Ruby");

            // クリックでスキップ → onPick 発火・HP 反映
            bool skipped = v.Pointer(new Vector2(240f, 120f), inside: true, click: true);
            Assert.That(skipped, Is.True);
            Assert.That(v.CeremonyActive, Is.False);
            Assert.That(picked, Is.EqualTo(1));
            Assert.That(v.hp, Is.EqualTo(50));
            Assert.That(v.provision, Is.EqualTo(5));
        }

        [Test]
        public void ForgeCeremony_ThreePhases_Strict2x2RadialShockwave_AndBagPopOutReturn()
        {
            var run = new RunState { equippedWeaponId = "鍛鉄の剣", weaponPlus = 0, weaponMaterials = 4 };
            var fp = Game2DPhaseScreens.BuildForgePreview(run);
            var v = MakeSampleRestView(hp: 50, maxHp: 50, prov: 6, mats: 4);
            v.forgePreview = fp;
            int picked = -1;
            v.onPick = idx => picked = idx;
            v.sel = 2; // 鍛える
            v.Pick();

            Assert.That(v.CeremonyActive, Is.True);
            Assert.That(v.ForgeCeremony.Active, Is.True);
            Assert.That(v.ForgeCeremony.CurrentPhase, Is.EqualTo(1), "Phase 1 = Bag Pop-Out");
            Assert.That(picked, Is.EqualTo(-1), "onPick must NOT fire prematurely");

            var pix = new KitPix(480, 270);
            var area = new RectInt(0, 0, 480, 270);

            // Phase 1 (Bag Pop-Out), Phase 2 (Strike 3), Phase 3 (Return-to-Bag tuck) 全段階無例外描画
            v.DebugSetCeremonyTime(0.08f);
            Assert.That(v.ForgeCeremony.CurrentPhase, Is.EqualTo(1));
            Assert.DoesNotThrow(() => { v.Draw(pix, area, 0); v.DrawOverlay(pix); });

            v.DebugSetCeremonyTime(Game2DRestFx.ForgeCeremonyState.Strike3Time + 0.04f);
            Assert.That(v.ForgeCeremony.CurrentPhase, Is.EqualTo(2));
            Assert.That(v.ForgeCeremony.DisplayMaterials, Is.EqualTo(0));
            Assert.DoesNotThrow(() => { v.Draw(pix, area, 0); v.DrawOverlay(pix); });

            v.DebugSetCeremonyTime(Game2DRestFx.ForgeCeremonyState.TuckArrive + 0.04f);
            Assert.That(v.ForgeCeremony.CurrentPhase, Is.EqualTo(3));
            Assert.DoesNotThrow(() => { v.Draw(pix, area, 0); v.DrawOverlay(pix); });

            // 厳密 2×2 ピクセル密度検査: DrawRadialShockwave2x は 2×2 格子のみ書き、1×1 ミクセルが一切出ないこと!
            var fxPix = new KitPix(480, 270);
            Game2DRestFx.DrawRadialShockwave2x(fxPix, 240, 88, dt: 1, tier: 3, Game2DRestFx.NameGold, 2.55f);
            int litBlocks = 0;
            for (int by = 0; by < 135; by++)
            {
                for (int bx = 0; bx < 240; bx++)
                {
                    int x0 = bx * 2, y0 = by * 2;
                    Color32 c00 = fxPix.px[(269 - y0) * 480 + x0];
                    Color32 c10 = fxPix.px[(269 - y0) * 480 + (x0 + 1)];
                    Color32 c01 = fxPix.px[(269 - (y0 + 1)) * 480 + x0];
                    Color32 c11 = fxPix.px[(269 - (y0 + 1)) * 480 + (x0 + 1)];
                    Assert.That(c10, Is.EqualTo(c00), $"1x1 mixel detected in radial shockwave at ({x0},{y0})");
                    Assert.That(c01, Is.EqualTo(c00), $"1x1 mixel detected in radial shockwave at ({x0},{y0})");
                    Assert.That(c11, Is.EqualTo(c00), $"1x1 mixel detected in radial shockwave at ({x0},{y0})");
                    if (c00.a > 0) litBlocks++;
                }
            }
            Assert.That(litBlocks, Is.GreaterThan(150), "Strike 3 radial shockwave must draw rich 2x2 burst");

            // クリックでスキップ → onPick(2) 発火
            Assert.That(v.ForgeCeremony.CanSkip, Is.True);
            bool skipped = v.Pointer(new Vector2(240f, 120f), inside: true, click: true);
            Assert.That(skipped, Is.True);
            Assert.That(v.CeremonyActive, Is.False);
            Assert.That(picked, Is.EqualTo(2));
        }

        [Test]
        public void TerminalDeckView_RemoveBurnAndUpgradeFusionCeremonies_ResetSkipAndCallbacks()
        {
            var run = new RunState
            {
                coins = 100,
                weaponMaterials = 6,
                terminalDeck = new List<string>
                {
                    TerminalIds.Attack, TerminalIds.Attack, TerminalIds.Block,
                    TerminalIds.Insulator, TerminalIds.Igniter, TerminalIds.Gear,
                },
            };
            var view = new TerminalDeckView { animTimeOverride = 0.4f };
            var pix = new KitPix(TerminalDeckView.W, TerminalDeckView.H);
            var area = new RectInt(0, 0, TerminalDeckView.W, TerminalDeckView.H);

            // 1) RestRemove: rest_bg で焚き火ライブ駆動 (Draw == true) + RemoveCeremony 完走 → onRemove 発火
            int remIdx = -1; string remId = null;
            view.Configure(run, TerminalDeckView.Mode.RestRemove, cost: 0, backdropName: "rest_bg");
            view.onRemove = (i, id) => { remIdx = i; remId = id; };
            Assert.That(view.Draw(pix, area, 0), Is.True, "rest_bg deck view must animate campfire");

            view.DebugStartRemoveCeremony(0);
            Assert.That(view.CeremonyActive, Is.True);
            Assert.That(view.RemoveCeremonyActive, Is.True);
            Assert.That(remIdx, Is.EqualTo(-1));

            // 裁断瞬間 & 焼却途中 & 完了キャプションを無例外描画
            foreach (float t in new[] { 0.12f, 0.28f, 0.68f, 1.12f })
            {
                view.DebugSetCeremonyTime(t);
                Assert.DoesNotThrow(() => { view.Draw(pix, area, 0); view.DrawOverlay(pix); }, $"Remove ceremony draw t={t}");
            }

            // ResetView() で儀式をクリーン解除
            view.ResetView();
            Assert.That(view.CeremonyActive, Is.False);
            Assert.That(remIdx, Is.EqualTo(-1));

            // 再度開始してクリックでスキップ → onRemove 発火
            view.DebugStartRemoveCeremony(0);
            view.DebugSetCeremonyTime(0.30f);
            bool skipRem = view.Pointer(new Vector2(240f, 120f), inside: true, click: true);
            Assert.That(skipRem, Is.True);
            Assert.That(view.CeremonyActive, Is.False);
            Assert.That(remIdx, Is.GreaterThanOrEqualTo(0));
            Assert.That(remId, Is.Not.Null.And.Not.Empty);

            // 2) RestUpgrade: UpgradeCeremony 収束 → 融合 → 翡翠フォイル光沢 → 完走で onUpgrade 発火
            int upIdx = -1; string upId = null;
            view.ResetView();
            view.Configure(run, TerminalDeckView.Mode.RestUpgrade, cost: 4, backdropName: "rest_bg");
            view.onUpgrade = (i, id) => { upIdx = i; upId = id; };
            view.DebugStartUpgradeCeremony(0);
            Assert.That(view.UpgradeCeremonyActive, Is.True);
            Assert.That(upIdx, Is.EqualTo(-1));

            foreach (float t in new[] { 0.18f, 0.40f, 0.72f, 1.10f })
            {
                view.DebugSetCeremonyTime(t);
                Assert.DoesNotThrow(() => { view.Draw(pix, area, 0); view.DrawOverlay(pix); }, $"Upgrade ceremony draw t={t}");
            }

            // 時間経過で自然完了 → onUpgrade 発火
            view.DebugSetCeremonyTime(1.26f);
            bool finished = view.StepActiveCeremony(0.04f, playSfx: false);
            Assert.That(finished, Is.True);
            Assert.That(view.CeremonyActive, Is.False);
            Assert.That(upIdx, Is.GreaterThanOrEqualTo(0));
            Assert.That(upId, Is.Not.Null.And.Not.Empty);
        }
    }
}
#endif
