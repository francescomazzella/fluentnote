using Simplenote.Core.Editing;

namespace Simplenote.Core.Tests
{
    public sealed class NoteFindTests
    {
        private const string Text = "Milk, milk and more MILK. Café, cafe.";

        [Fact]
        public void FindsEveryMatchIgnoringCaseAndAccents()
        {
            Assert.Equal([(0, 4), (6, 4), (20, 4)], NoteFind.Matches(Text, "milk"));
            Assert.Equal([(26, 4), (32, 4)], NoteFind.Matches(Text, "cafe"));
        }

        [Fact]
        public void FindsTheTextTypedAsAWhole()
        {
            Assert.Equal([(6, 8)], NoteFind.Matches(Text, "milk and"));
            Assert.Empty(NoteFind.Matches(Text, "and milk"));
            Assert.Empty(NoteFind.Matches(Text, ""));
        }

        [Theory]
        [InlineData(0, 0, true, false, 0)]   // caret at the first match: that one
        [InlineData(0, 4, true, false, 1)]   // first selected: the next
        [InlineData(0, 4, true, true, 0)]    // typing more of it: stays
        [InlineData(21, 0, true, false, 0)]  // past the last: round to the first
        [InlineData(6, 4, false, false, 0)]  // back from the second: the first
        [InlineData(0, 4, false, false, 2)]  // back from the first: round to the last
        public void GoesToTheNextOrPreviousMatch(int start, int length, bool forward, bool includeCurrent, int expected)
        {
            Assert.Equal(expected, NoteFind.Next(NoteFind.Matches(Text, "milk"), start, length, forward, includeCurrent));
        }

        [Fact]
        public void NoMatchesMeansNowhereToGo()
        {
            Assert.Equal(-1, NoteFind.Next([], 0, 0, forward: true));
        }

        [Fact]
        public void KnowsWhichMatchIsSelected()
        {
            IReadOnlyList<(int Start, int Length)> matches = NoteFind.Matches(Text, "milk");
            Assert.Equal(1, NoteFind.IndexOf(matches, 6, 4));
            Assert.Equal(-1, NoteFind.IndexOf(matches, 6, 3));
        }

        [Fact]
        public void ReplacesEveryMatch()
        {
            Assert.Equal("Eggs, Eggs and more Eggs. Café, cafe.", NoteFind.ReplaceAll(Text, NoteFind.Matches(Text, "milk"), "Eggs"));
            Assert.Equal(", ,", NoteFind.ReplaceAll("a, A,", NoteFind.Matches("a, A,", "a"), ""));
            Assert.Equal(Text, NoteFind.ReplaceAll(Text, [], "x"));
        }

        [Fact]
        public void ReplacingWithTheSearchedTextLeavesItAsItIs()
        {
            Assert.Equal("aaaaaa", NoteFind.ReplaceAll("aaa", NoteFind.Matches("aaa", "a"), "aa"));
        }

        [Theory]
        [InlineData("", 0, -1, FindProgress.Idle, 0, 0)]
        [InlineData("x", 0, -1, FindProgress.NoMatches, 0, 0)]
        [InlineData("x", 1, -1, FindProgress.Matches, 1, 0)]
        [InlineData("x", 12, -1, FindProgress.Matches, 12, 0)]
        [InlineData("x", 12, 2, FindProgress.Position, 12, 3)]
        public void SaysWhereItIs(
            string query,
            int count,
            int current,
            FindProgress progress,
            int expectedCount,
            int expectedPosition)
        {
            Assert.Equal((progress, expectedCount, expectedPosition), NoteFind.ProgressOf(query, count, current));
        }
    }
}
