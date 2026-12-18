using Simplenote.Core.Models;

namespace Simplenote.Core.Tests
{
    public sealed class NoteLinksTests
    {
        private static readonly DateTimeOffset _start = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);

        private static Note Make(string id, string content, int minutes = 0, bool trashed = false)
        {
            return new Note(id, content, _start, _start.AddMinutes(minutes), IsTrashed: trashed);
        }

        [Fact]
        public void FindsTheNotesLinkingHereNewestFirst()
        {
            Note[] notes =
            [
                Make("target", "Target, linking to itself: simplenote://note/target"),
                Make("older", "See [it](simplenote://note/target)", minutes: 1),
                Make("newer", "simplenote://note/target", minutes: 5),
                Make("other", "simplenote://note/target2 is another note"),
                Make("trashed", "simplenote://note/target", trashed: true),
            ];

            Assert.Equal(["newer", "older"], NoteLinks.Referencing("target", notes).Select(note => note.Id));
        }

        [Fact]
        public void EscapesBracketsInTheTitle()
        {
            Assert.Equal(@"[Trip \[draft\]](simplenote://note/abc)", NoteLinks.ToMarkdown("abc", "Trip [draft]"));
        }

        // "|" is the caret
        [Theory]
        [InlineData("See [gro|", 4, "gro")]
        [InlineData("See [my list| and more", 4, "my list")]
        [InlineData("one\n[b|]", 4, "b")]
        [InlineData("- [gro|", 2, "gro")]
        [InlineData("- [ ] see [x|", 10, "x")]
        public void FindsTheLinkBeingTyped(string text, int start, string query)
        {
            int caret = text.IndexOf('|', StringComparison.Ordinal);
            Assert.Equal((start, query), NoteLinks.QueryAt(text.Remove(caret, 1), caret));
        }

        [Theory]
        [InlineData("|")]
        [InlineData("See [|")]
        [InlineData("- [x|")]
        [InlineData("- [ |")]
        [InlineData("[done] then|")]
        [InlineData("[open\nnext line|")]
        [InlineData("note[^1|")]
        [InlineData("![alt|")]
        [InlineData(@"\[not|")]
        public void IgnoresOtherBrackets(string text)
        {
            int caret = text.IndexOf('|', StringComparison.Ordinal);
            Assert.Null(NoteLinks.QueryAt(text.Remove(caret, 1), caret));
        }
    }
}
