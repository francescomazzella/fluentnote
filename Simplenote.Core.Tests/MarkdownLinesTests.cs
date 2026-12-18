using Simplenote.Core.Editing;

namespace Simplenote.Core.Tests
{
    public sealed class MarkdownLinesTests
    {
        [Theory]
        [InlineData("# Title", 1)]
        [InlineData("### Third", 3)]
        [InlineData("   ## indented", 2)]
        [InlineData("    ## code", 0)]
        [InlineData("#", 1)]
        [InlineData("#hashtag", 0)]
        [InlineData("####### seven", 0)]
        [InlineData("text # not", 0)]
        [InlineData("", 0)]
        public void FindsHeadingLevels(string line, int level)
        {
            Assert.Equal(level, MarkdownLines.HeadingLevel(line));
        }
    }
}