#if UNITY_EDITOR
using NUnit.Framework;
using UI.Game2D;

namespace AutoTest.EditorTests
{
    /// <summary>説明文の用語の切り出し (2026-11-27・<see cref="KeywordGlossary.Spans"/>): 長い言葉を先に当てる・品名〈〉の中は探さない・元の文に戻る。</summary>
    [TestFixture]
    public sealed class KeywordGlossaryTests
    {
        [Test]
        public void Spans_LongestMatch_SkipsItemNames_RoundTrips()
        {
            const string s = "毒を与え、大出血は【劇症】で消える。〈蓋付きの毒指輪〉と混乱。";
            var sp = KeywordGlossary.Spans(s);
            var joined = string.Concat(System.Linq.Enumerable.Select(sp, x => x.text));
            Assert.AreEqual(s, joined, "切った後に元の文へ戻る");
            var terms = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Select(System.Linq.Enumerable.Where(sp, x => x.term != null), x => x.term));
            CollectionAssert.AreEqual(new[] { "毒", "大出血", "【劇症】", "混乱" }, terms, "大出血は出血より先・〈〉の中の毒は拾わない");
            foreach (var t in terms) Assert.IsNotNull(KeywordGlossary.Explain(t), t);

            const string superHeat = "超臨界爆発の倍率を強化し、臨界が閾値で爆発する。";
            var spHeat = KeywordGlossary.Spans(superHeat);
            Assert.AreEqual(superHeat, string.Concat(System.Linq.Enumerable.Select(spHeat, x => x.text)), "超臨界爆発の切り出しが元の文へ戻る");
            var heatTerms = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Select(System.Linq.Enumerable.Where(spHeat, x => x.term != null), x => x.term));
            CollectionAssert.AreEqual(new[] { "超臨界爆発", "臨界", "爆発" }, heatTerms, "超臨界爆発は臨界・爆発より先にマッチする");
            Assert.IsNotNull(KeywordGlossary.Explain("超臨界爆発"));
        }

        [Test]
        public void WeaponSkill_HoverAndSimpleToggle_WorksWithoutFalsePositives()
        {
            bool prevMode = ItemCardInfo.SimpleDescMode;
            try
            {
                var db = ItemSystem.ItemDatabase.Instance;
                Assert.IsNotNull(db, "ItemDatabase should load");
                db.LoadFromJson();

                // 登録済み武器スキルはホバー対象になり、未登録の秘宝名は引き続きスキップ
                const string s = "〈猛りIII〉〈血令〉と〈蓋付きの毒指輪〉";
                var sp = KeywordGlossary.Spans(s);
                var terms = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Select(System.Linq.Enumerable.Where(sp, x => x.term != null), x => x.term));
                CollectionAssert.AreEqual(new[] { "〈猛りIII〉", "〈血令〉" }, terms);

                // 簡易 / 詳細モードで Explain の厳密度が切り替わる
                ItemCardInfo.SimpleDescMode = true;
                string simpleExp = KeywordGlossary.Explain("〈血令〉");
                ItemCardInfo.SimpleDescMode = false;
                string detailExp = KeywordGlossary.Explain("〈血令〉");
                Assert.IsNotEmpty(simpleExp);
                Assert.IsNotEmpty(detailExp);
                Assert.AreNotEqual(simpleExp, detailExp, "〈血令〉は簡易と詳細で説明が切り替わるべき");
                Assert.Less(simpleExp.Length, detailExp.Length);
                Assert.IsTrue(KeywordGlossary.HasSimpleSkillIn("〈猛りIII〉〈血令〉\n説明"));

                // 全13武器の原文が100字未満で、記載された全スキルタグが解決可能
                int weaponCount = 0;
                foreach (var entry in db.items)
                {
                    var cd = entry?.completeData;
                    if (cd == null) continue;
                    Assert.Less(cd.description.Length, 100, $"{cd.id} の原文が100字以上 ({cd.description.Length})");
                    if (cd.category != ItemSystem.ItemCategory.Weapon) continue;
                    weaponCount++;
                    Assert.IsTrue(string.IsNullOrEmpty(cd.simpleDescription), $"{cd.id} の武器本体は簡易/詳細共通のはず");
                    foreach (var ps in cd.passiveSkills)
                    {
                        if (ps == null || ps.IsStatSkill || string.IsNullOrEmpty(ps.skillName)) continue;
                        string tag = "〈" + ps.skillName + "〉";
                        Assert.IsTrue(cd.description.Contains(tag), $"{cd.id} の description に {tag} が無い");
                        Assert.IsNotNull(KeywordGlossary.Explain(tag), $"{tag} のホバー説明が未登録");
                    }
                }
                Assert.AreEqual(13, weaponCount);
            }
            finally
            {
                ItemCardInfo.SimpleDescMode = prevMode;
            }
        }
    }
}
#endif
