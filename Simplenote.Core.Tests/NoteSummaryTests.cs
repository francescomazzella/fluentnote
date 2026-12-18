using Simplenote.Core.Models;

namespace Simplenote.Core.Tests
{
    public sealed class NoteSummaryTests
    {
        [Theory]
        [InlineData("# Heading", "Heading")]
        [InlineData("## **Bold** title", "Bold title")]
        [InlineData("- [ ] buy *milk*", "buy milk")]
        [InlineData("- [x] done", "done")]
        [InlineData("1. first", "first")]
        [InlineData("> quoted _text_", "quoted text")]
        [InlineData("see [the docs](https://x.y) and ![pic](a.png)", "see the docs and pic")]
        [InlineData("code `x = 1` here", "code x = 1 here")]
        [InlineData("~~old~~ ==new== ++under++", "old new under")]
        [InlineData("snake_case_name stays", "snake_case_name stays")]
        [InlineData("---", "")]
        [InlineData("```csharp", "")]
        [InlineData("| a | b |", "a b")]
        [InlineData("|---|:---:|", "")]
        [InlineData("note[^1] text", "note text")]
        [InlineData("<https://x.y>", "https://x.y")]
        [InlineData("#hashtag stays", "#hashtag stays")]
        public void StripsMarkdownSyntax(string line, string expected)
        {
            Assert.Equal(expected, NoteSummary.StripMarkdown(line).Trim());
        }

        [Fact]
        public void MarkdownNoteSkipsEmptyAndSyntaxOnlyLines()
        {
            Assert.Equal(["Title", "one", "two"], NoteSummary.Lines("# Title\n\n---\n- [ ] one\r\ntwo", markdown: true));
        }

        [Fact]
        public void PlainNoteKeepsItsText()
        {
            Assert.Equal(["# Title", "- [ ] one"], NoteSummary.Lines("# Title\n- [ ] one", markdown: false));
        }
    }
}
