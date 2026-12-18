using Simplenote.Core.Editing;

namespace Simplenote.Core.Tests
{
    public sealed class EditHistoryTests
    {
        // Types text one character at a time at the end, as the editor reports it.
        private static string Type(EditHistory history, string text, string typed)
        {
            foreach (char character in typed)
            {
                string after = text + character;
                history.Record(text, after, after.Length);
                text = after;
            }

            return text;
        }

        [Fact]
        public void TypingAWordIsOneStep()
        {
            EditHistory history = new();
            string text = Type(history, "", "Note hello");

            Assert.Equal("Note ", history.Undo(text)?.Text);
            Assert.Equal("", history.Undo("Note ")?.Text);
            Assert.False(history.CanUndo);
        }

        [Fact]
        public void DeletingCharacterByCharacterIsOneStep()
        {
            EditHistory history = new();
            history.Record("abcd", "abc", 3);
            history.Record("abc", "ab", 2);
            history.Record("ab", "a", 1);
            history.Record("a", "", 0);

            Assert.Equal(new EditHistory.EditState("abcd", 0, 4), history.Undo(""));
            Assert.False(history.CanUndo);
        }

        [Fact]
        public void TypingAfterMovingTheCaretIsANewStep()
        {
            EditHistory history = new();
            history.Record("ac", "abc", 2);
            history.Record("abc", "xabc", 1);

            Assert.Equal("abc", history.Undo("xabc")?.Text);
            Assert.Equal("ac", history.Undo("abc")?.Text);
        }

        [Fact]
        public void TheCaretPlacesARepeatedCharacter()
        {
            EditHistory history = new();
            history.Record("b", "ab", 1);
            history.Record("ab", "abb", 2);

            Assert.Equal("b", history.Undo("abb")?.Text);
        }

        [Fact]
        public void LineBreaksAndPastesAreStepsOfTheirOwn()
        {
            EditHistory history = new();
            string text = Type(history, "", "ab");
            history.Record(text, "ab\n", 3);
            history.Record("ab\n", "ab\npasted", 9);

            Assert.Equal("ab\n", history.Undo("ab\npasted")?.Text);
            Assert.Equal("ab", history.Undo("ab\n")?.Text);
        }

        [Fact]
        public void RedoGoesForwardUntilTheNextEdit()
        {
            EditHistory history = new();
            history.Record("one", "one two", 7);

            Assert.Equal(new EditHistory.EditState("one", 3, 0), history.Undo("one two"));
            Assert.Equal(new EditHistory.EditState("one two", 7, 0), history.Redo("one"));
            Assert.Null(history.Redo("one two"));

            _ = history.Undo("one two");
            history.Record("one", "one!", 4);
            Assert.False(history.CanRedo);
        }

        [Fact]
        public void AChangeFromElsewhereStaysWhenUndoing()
        {
            EditHistory history = new();
            history.Record("first\nsecond", "first edited\nsecond", 12);
            history.Rebase("first edited\nsecond", "first edited\nsecond, from the phone");

            Assert.Equal("first\nsecond, from the phone", history.Undo("first edited\nsecond, from the phone")?.Text);
            Assert.Equal("first edited\nsecond, from the phone", history.Redo("first\nsecond, from the phone")?.Text);
        }
    }
}
