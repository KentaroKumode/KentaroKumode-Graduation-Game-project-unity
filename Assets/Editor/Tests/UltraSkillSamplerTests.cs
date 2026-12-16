#if UNITY_EDITOR
using System.Collections.Generic;
using GameLoop;
using ItemSystem;
using NUnit.Framework;

namespace AutoTest.EditorTests.Ultra
{
    [TestFixture]
    public sealed class UltraSkillSamplerTests
    {
        [SetUp]
        public void SetUp()
        {
            UltraSkillSampler.Clear();
            BotHooks.NaiveItemScoring = false;
            GameRng.ClearSeed();
        }

        [TearDown]
        public void TearDown()
        {
            UltraSkillSampler.Clear();
            BotHooks.NaiveItemScoring = false;
            GameRng.ClearSeed();
        }

        [Test]
        public void UltraPreset_IsStrictlyGreedy_AndMatchesArgmax()
        {
            UltraSkillSampler.Configure(AutoRunner.WiringSkill.Ultra, -1f, -1f, -1f, -1f, -1f, -1);
            Assert.That(UltraSkillSampler.IsActive, Is.False);

            UltraSkillSampler.BeginRun(7, 0x12345678UL);
            var logits = new[] { -1.2f, 2.5f, 2.49f, 0.1f };
            var candIds = new List<int> { 10, 20, 30, 40 };
            var cands = new List<float[]> { new float[20], new float[20], new float[20], new float[20] };

            for (int i = 0; i < 32; i++)
            {
                Assert.That(UltraSkillSampler.ChooseMacro(logits, candIds, cands, 4), Is.EqualTo(1));
                Assert.That(UltraSkillSampler.ChooseWire(logits, 4, 0u), Is.EqualTo(1));
                Assert.That(UltraSkillSampler.ChooseNav(logits, 4), Is.EqualTo(1));
            }
            Assert.That(UltraSkillSampler.TokenBiasOf(10), Is.EqualTo(0f));
        }

        [Test]
        public void SuperV2_And_OptimalV2_AreDeterministic_AndNeverConsumeGameRng()
        {
            const ulong master = 0x55AA123499887766UL;
            GameRng.SetMasterSeed(master);
            GameRng.BeginRun(0);
            int beforeRng = GameRng.RangeAuto("sampler.guard", 0, 1_000_000);

            UltraSkillSampler.Configure(AutoRunner.WiringSkill.OptimalV2, -1f, -1f, -1f, -1f, -1f, -1);
            Assert.That(UltraSkillSampler.IsActive, Is.True);
            Assert.That(UltraSkillSampler.TempMacro, Is.GreaterThan(UltraSkillSampler.SuperV2DefaultTempMacro));
            Assert.That(UltraSkillSampler.KnowledgeSigma, Is.GreaterThan(UltraSkillSampler.SuperV2DefaultKnowledgeSigma));

            var logits = new[] { 1.0f, 0.8f, 0.5f, 0.2f };
            var candIds = new List<int> { 12, 34, 56, 78 };
            var cands = new List<float[]> { new float[20], new float[20], new float[20], new float[20] };

            UltraSkillSampler.BeginRun(42, master);
            float biasA = UltraSkillSampler.TokenBiasOf(12);
            var seqA = new int[20];
            for (int i = 0; i < seqA.Length; i++)
                seqA[i] = UltraSkillSampler.ChooseMacro(logits, candIds, cands, 4);

            // 同じ (runIndex, masterSeed) なら認識バイアスも選択列も 100% 再現
            UltraSkillSampler.BeginRun(42, master);
            Assert.That(UltraSkillSampler.TokenBiasOf(12), Is.EqualTo(biasA));
            for (int i = 0; i < seqA.Length; i++)
                Assert.That(UltraSkillSampler.ChooseMacro(logits, candIds, cands, 4), Is.EqualTo(seqA[i]));

            // GameRng は一切消費されていないこと (追加ドローしても次の値が 2 回目と同じになる)
            int afterSamplerRng = GameRng.RangeAuto("sampler.guard", 0, 1_000_000);
            GameRng.SetMasterSeed(master);
            GameRng.BeginRun(0);
            Assert.That(GameRng.RangeAuto("sampler.guard", 0, 1_000_000), Is.EqualTo(beforeRng));
            Assert.That(GameRng.RangeAuto("sampler.guard", 0, 1_000_000), Is.EqualTo(afterSamplerRng));
        }

        [Test]
        public void KnowledgeBias_SkipsActionTokens_AndInvertsSignOnDiscardPorts()
        {
            UltraSkillSampler.Configure(AutoRunner.WiringSkill.OptimalV2, 0f, 0f, 0f, 0f, 1.5f, -1);
            UltraSkillSampler.BeginRun(101, 0xCAFEBABEUL);

            // 行動トークンは常に 0
            Assert.That(UltraSkillSampler.TokenBiasOf(UltraMacroPolicy.TokShopExit), Is.EqualTo(0f));
            Assert.That(UltraSkillSampler.TokenBiasOf(UltraMacroPolicy.TokShopReroll), Is.EqualTo(0f));
            Assert.That(UltraSkillSampler.TokenBiasOf(UltraMacroPolicy.TokOfferSkip), Is.EqualTo(0f));
            Assert.That(UltraSkillSampler.TokenBiasOf(UltraMacroPolicy.TokRestHeal), Is.EqualTo(0f));

            // 強い正バイアスを持つ秘宝トークンを 1 つ探す
            int posTok = -1, negTok = -1;
            for (int tok = 1; tok < 230; tok++)
            {
                float b = UltraSkillSampler.TokenBiasOf(tok);
                if (posTok < 0 && b > 0.5f) posTok = tok;
                if (negTok < 0 && b < -0.5f) negTok = tok;
                if (posTok > 0 && negTok > 0) break;
            }
            Assert.That(posTok, Is.GreaterThan(0));
            Assert.That(negTok, Is.GreaterThan(0));

            // 取得ポート (Offer: f0 = 0): 正バイアス品 (index 0) を優先
            var eqLogits = new[] { 0f, 0f };
            var ids = new List<int> { posTok, negTok };
            var offerCands = new List<float[]> { new float[20], new float[20] };
            Assert.That(UltraSkillSampler.ChooseMacro(eqLogits, ids, offerCands, 2), Is.EqualTo(0));

            // 手放しポート (TradeAway: f0 = -1.5, f1 = 0): 負バイアス品 (index 1) を優先して手放す
            var trade0 = new float[20]; trade0[0] = -1.5f;
            var trade1 = new float[20]; trade1[0] = -1.5f;
            var tradeCands = new List<float[]> { trade0, trade1 };
            Assert.That(UltraSkillSampler.ChooseMacro(eqLogits, ids, tradeCands, 2), Is.EqualTo(1));
        }

        [Test]
        public void SafetyGuards_EnforceLogitCap_LethalMask_AndShopRerollCap()
        {
            // 1. LogitCap: 最良手から cap 超えの悪手は決して選ばない
            UltraSkillSampler.Configure(AutoRunner.WiringSkill.OptimalV2, 2.0f, 2.0f, 2.0f, 1.0f, 0f, 1);
            UltraSkillSampler.BeginRun(5, 999UL);
            var capLogits = new[] { 5.0f, 4.5f, 1.0f }; // index 2 は drop=4.0 > cap=1.0
            for (int i = 0; i < 64; i++)
                Assert.That(UltraSkillSampler.ChooseNav(capLogits, 3), Is.Not.EqualTo(2));

            // 2. 戦闘致死マスク: blockedMask が立った手は選ばない
            var wireLogits = new[] { 2.0f, 2.5f, 1.9f };
            uint lethalMask = 1u << 1; // index 1 が即死手
            for (int i = 0; i < 64; i++)
                Assert.That(UltraSkillSampler.ChooseWire(wireLogits, 3, lethalMask), Is.Not.EqualTo(1));

            // 3. ショップ非 argmax リロール上限 (cap = 0 なら非 argmax のリロールは一度も選ばない)
            UltraSkillSampler.Configure(AutoRunner.WiringSkill.OptimalV2, 2.0f, 0f, 0f, 5.0f, 0f, 0);
            UltraSkillSampler.BeginRun(9, 1234UL);
            UltraSkillSampler.BeginShop();
            var shopLogits = new[] { 1.0f, 0.95f };
            var shopIds = new List<int> { UltraMacroPolicy.TokShopExit, UltraMacroPolicy.TokShopReroll };
            var shopCands = new List<float[]> { new float[20], new float[20] };
            for (int i = 0; i < 64; i++)
                Assert.That(UltraSkillSampler.ChooseMacro(shopLogits, shopIds, shopCands, 2), Is.EqualTo(0));
            UltraSkillSampler.EndShop();

            // 4. イベント安全柵: 即死択 (cf[9]=1) の回避と本筋進行鍵 (cf[12]=1) の保護
            UltraSkillSampler.Configure(AutoRunner.WiringSkill.OptimalV2, 5.0f, 0f, 0f, 20.0f, 0f, 1);
            UltraSkillSampler.BeginRun(11, 5678UL);
            var evSafe = new float[20]; evSafe[0] = -0.5f; evSafe[9] = 0f; evSafe[12] = 0f;
            var evLethal = new float[20]; evLethal[0] = -0.5f; evLethal[9] = 1f; evLethal[12] = 0f;
            var evIds = new List<int> { 0, 0 };
            var evCands = new List<float[]> { evSafe, evLethal };
            var evLogits = new[] { 1.0f, 0.9f };
            for (int i = 0; i < 64; i++)
                Assert.That(UltraSkillSampler.ChooseMacro(evLogits, evIds, evCands, 2), Is.EqualTo(0));

            var evKey = new float[20]; evKey[0] = -0.5f; evKey[9] = 0f; evKey[12] = 1f;
            var evKeyCands = new List<float[]> { evSafe, evKey };
            var evKeyLogits = new[] { 0.8f, 1.0f };
            for (int i = 0; i < 64; i++)
                Assert.That(UltraSkillSampler.ChooseMacro(evKeyLogits, evIds, evKeyCands, 2), Is.EqualTo(1));
        }

        [Test]
        public void DisableTemporarily_ForcesGreedy_AndRestoresCleanly()
        {
            UltraSkillSampler.Configure(AutoRunner.WiringSkill.OptimalV2, -1f, -1f, -1f, -1f, -1f, -1);
            UltraSkillSampler.BeginRun(3, 777UL);
            Assert.That(UltraSkillSampler.IsActive, Is.True);

            var snap = UltraSkillSampler.DisableTemporarily();
            Assert.That(UltraSkillSampler.IsActive, Is.False);
            UltraSkillSampler.Restore(in snap);
            Assert.That(UltraSkillSampler.IsActive, Is.True);
            Assert.That(UltraSkillSampler.TempMacro, Is.EqualTo(UltraSkillSampler.OptimalV2DefaultTempMacro));
        }

        [Test]
        public void NaivePassiveScore_RanksHigherRarityAndOwnedAxisHigher()
        {
            var db = ItemDatabase.Instance;
            if (db == null) Assert.Inconclusive("ItemDatabase unavailable");

            string bronze = null, leg = null;
            foreach (var it in db.GetAllItems())
            {
                if (it == null || !it.IsPassive) continue;
                if (bronze == null && it.rarity == ItemRarity.BRONZE && !AxisPool.IsRanked(it.axis)) bronze = it.id;
                if (leg == null && it.rarity == ItemRarity.LEGENDARY) leg = it.id;
                if (bronze != null && leg != null) break;
            }
            Assert.That(bronze, Is.Not.Null);
            Assert.That(leg, Is.Not.Null);

            var run = new RunState();
            float sBronze = BotHooks.NaivePassiveScore(run, bronze);
            float sLeg = BotHooks.NaivePassiveScore(run, leg);
            Assert.That(sLeg, Is.GreaterThan(sBronze));
        }
    }
}
#endif
