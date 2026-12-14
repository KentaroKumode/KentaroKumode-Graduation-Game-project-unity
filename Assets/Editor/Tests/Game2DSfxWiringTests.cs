#if UNITY_EDITOR
using System.IO;
using GameLoop;
using NUnit.Framework;
using UI.Game2D;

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
            Game2DSfx.ResolveConsumableSfx(ItemIds.ChevalierRapier, out string cRap, out float vRap, out float pRap);
            Assert.That(cRap, Is.EqualTo("hit_shield"));
            Assert.That(vRap, Is.GreaterThan(0f));
            Assert.That(pRap, Is.GreaterThan(1f));

            Game2DSfx.ResolveConsumableSfx(ItemIds.HealPotion1, out string cHeal, out float vHeal, out float pHeal);
            Assert.That(cHeal, Is.EqualTo("ui_confirm"));
            Assert.That(pHeal, Is.GreaterThan(1f));

            Game2DSfx.ResolveConsumableSfx(ItemIds.Talisman1, out string cSh, out float vSh, out float pSh);
            Assert.That(cSh, Is.EqualTo("block"));
            Assert.That(vSh, Is.GreaterThan(0f));

            Game2DSfx.ResolveConsumableSfx(ItemIds.PowerOil1, out string cBuf, out float vBuf, out float pBuf);
            Assert.That(cBuf, Is.EqualTo("ui_confirm"));
            Assert.That(pBuf, Is.LessThan(pHeal), "回復系とバフ系で音程が分かれていること");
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
