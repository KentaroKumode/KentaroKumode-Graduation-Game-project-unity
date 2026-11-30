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
        }
    }
}
#endif
