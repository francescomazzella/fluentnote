using Simplenote.Core.Editing;

namespace Simplenote.Core.Tests
{
    public sealed class ListEditingTests
    {
        // Null expected: Enter isn't handled, so it types a plain new line
        [Theory]
        [InlineData("- item|", "- item\n- |")]
        [InlineData("- [ ] task|", "- [ ] task\n- [ ] |")]
        [InlineData("- [x] done|", "- [x] done\n- [ ] |")]
        [InlineData("- [X] done|", "- [X] done\n- [ ] |")]
        [InlineData("- [ ]|", "|")]
        [InlineData("- [ ] |", "|")]
        [InlineData("- |", "|")]
        [InlineData("\t* nested|", "\t* nested\n\t* |")]
        [InlineData("+ plus|", "+ plus\n+ |")]
        [InlineData("• dot|", "• dot\n• |")]
        [InlineData("1. one|", "1. one\n2. |")]
        [InlineData("9) nine|", "9) nine\n10) |")]
        [InlineData("plain text|", null)]
        [InlineData("-not a bullet|", null)]
        [InlineData("- spl|it", "- spl\n- |it")]
        [InlineData("-| item", null)]
        [InlineData("a\n- b|\nc", "a\n- b\n- |\nc")]
        [InlineData("- [ ] a\n- [ ] |\nnext", "- [ ] a\n|\nnext")]
        public void EnterContinuesOrEndsLists(string input, string? expected)
        {
            (string text, int start, _) = TextNotation.Parse(input);
            Assert.Equal(expected, TextNotation.Apply(text, ListEditing.ContinueList(text, start, "\n")));
        }

        [Theory]
        [InlineData("x\r- [ ] t|", "x\r- [ ] t\r- [ ] |")]
        [InlineData("x\r\n- t|\r\ny", "x\r\n- t\r- |\r\ny")]
        public void EnterUsesTheEditorsNewLine(string input, string expected)
        {
            (string text, int start, _) = TextNotation.Parse(input);
            Assert.Equal(expected, TextNotation.Apply(text, ListEditing.ContinueList(text, start, "\r")));
        }

        [Theory]
        [InlineData("- a|", false, "\t- a|")]
        [InlineData("\t- a|", true, "- a|")]
        [InlineData("  - a|", true, "- a|")]
        [InlineData("text|", false, null)]
        [InlineData("- a|", true, null)]
        [InlineData("x\n- [ ] b|", false, "x\n\t- [ ] b|")]
        public void TabIndentsListItems(string input, bool outdent, string? expected)
        {
            (string text, int start, _) = TextNotation.Parse(input);
            Assert.Equal(expected, TextNotation.Apply(text, ListEditing.Indent(text, start, outdent)));
        }

        [Theory]
        [InlineData("buy milk|", "- [ ] buy milk|")]
        [InlineData("|", "- [ ] |")]
        [InlineData("|abc", "- [ ] |abc")]
        [InlineData("- [ ] buy|", "buy|")]
        [InlineData("- [x] buy|", "buy|")]
        [InlineData("- buy|", "- [ ] buy|")]
        [InlineData("* buy|", "- [ ] buy|")]
        [InlineData("  indented|", "  - [ ] indented|")]
        [InlineData("{a\n\nb}", "{- [ ] a\n\n- [ ] b}")]
        [InlineData("{- [x] a\nb}", "{a\nb}")]
        [InlineData("x\n{a\rb}\ny", "x\n{- [ ] a\r- [ ] b}\ny")]
        [InlineData("before\nmid|dle\nafter", "before\n- [ ] mid|dle\nafter")]
        public void ToggleChecklistAddsOrRemovesBoxes(string input, string expected)
        {
            (string text, int start, int length) = TextNotation.Parse(input);
            Assert.Equal(expected, TextNotation.Apply(text, ListEditing.ToggleChecklist(text, start, length)));
        }
    }
}
