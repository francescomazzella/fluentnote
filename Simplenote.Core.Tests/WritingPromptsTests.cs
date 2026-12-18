using Simplenote.Core.Models;

namespace Simplenote.Core.Tests
{
    public sealed class WritingPromptsTests
    {
        public static TheoryData<WritingTool> Tools => [.. Enum.GetValues<WritingTool>()];

        [Theory]
        [MemberData(nameof(Tools))]
        public void EveryToolHasAMessageEndingWithTheLanguage(WritingTool tool)
        {
            string message = WritingPrompts.UserMessage(tool, "Buy milk.");
            Assert.Contains("Buy milk.", message, StringComparison.Ordinal);
            Assert.Contains("language", message.Split('\n')[^1], StringComparison.Ordinal);
        }

        [Fact]
        public void TheTextComesMarkedOffAfterTheInstruction()
        {
            string message = WritingPrompts.UserMessage(WritingTool.Rewrite, "Select Markdown from the menu.");
            Assert.StartsWith("Rewrite", message, StringComparison.Ordinal);
            Assert.Contains("<text>\nSelect Markdown from the menu.\n</text>", message, StringComparison.Ordinal);
        }

        [Fact]
        public void TheInstructionsAreSentences()
        {
            Assert.DoesNotMatch(@"\.[A-Z]", WritingPrompts.System);
            Assert.DoesNotMatch(@"\.[A-Z]", WritingPrompts.UserMessage(WritingTool.Rewrite, string.Empty));
        }

        [Theory]
        [InlineData("<think>\n\n</think>\n\nRevised text:\nHello there.", "Hello there.")]
        [InlineData("<THINK>Let me see.\nIt's short.</THINK>Hello there.", "Hello there.")]
        [InlineData("The user wants it shorter.\n</think>\n\nHello there.", "Hello there.")]
        [InlineData("Hello there.\n\n<think>\nWait, maybe", "Hello there.")]
        [InlineData("<think>\nThe user wants", "")]
        [InlineData("Here is the rewritten text:\n\nHello there.", "Hello there.")]
        [InlineData("**Revised text:**\nHello there.", "Hello there.")]
        [InlineData("Summary: they agreed.", "they agreed.")]
        [InlineData("<text>\nHello there.\n</text>", "Hello there.")]
        public void TheAnswerIsCleanedOfReasoningAndLabels(string answer, string expected)
        {
            Assert.Equal(expected, WritingPrompts.CleanResult(answer));
        }

        [Theory]
        [InlineData("Packing list:\n- Boots\n- Map")]
        [InlineData("Dear Sam,\n\nThanks for coming. Here is what we said: nothing.")]
        [InlineData("Revised plans are attached.")]
        public void AnAnswerWithoutThemIsKept(string answer)
        {
            Assert.Equal(answer, WritingPrompts.CleanResult(answer));
        }

        [Fact]
        public void TheTextGivenBackIsUnchangedButForSpacing()
        {
            Assert.True(WritingPrompts.IsUnchanged("Use markdown.\nFind out more.", "  Use markdown. Find out  more.\n"));
            Assert.False(WritingPrompts.IsUnchanged("Use markdown.", "Use Markdown."));
        }

        [Fact]
        public void LongerTextMayHaveALongerAnswer()
        {
            Assert.True(WritingPrompts.MaxOutputTokens(WritingTool.Rewrite, 4000) > WritingPrompts.MaxOutputTokens(WritingTool.Rewrite, 400));
            Assert.True(WritingPrompts.MaxOutputTokens(WritingTool.MakeLonger, 400) > WritingPrompts.MaxOutputTokens(WritingTool.Rewrite, 400));
            Assert.True(WritingPrompts.MaxOutputTokens(WritingTool.MakeShorter, 400) < WritingPrompts.MaxOutputTokens(WritingTool.Rewrite, 400));
            Assert.Equal(8192, WritingPrompts.MaxOutputTokens(WritingTool.MakeLonger, 1_000_000));
        }
    }
}
