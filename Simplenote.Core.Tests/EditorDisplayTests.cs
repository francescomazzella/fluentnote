using Simplenote.Core.Editing;

namespace Simplenote.Core.Tests
{
    public sealed class EditorDisplayTests
    {
        // "T\n- [ ] ab\n- [x] cd" is shown as "T\r☐ ab\r☑ cd"
        private const string Checklist = "T\n- [ ] ab\n- [x] cd";

        // U and C stand for the unchecked and checked glyphs in the expected text
        [Theory]
        [InlineData("Title\n- [ ] milk\n- [x] eggs", "Title\rU milk\rC eggs")]
        [InlineData("- [ ] first line", "U first line")]
        [InlineData("\t- [ ] nested\n  - [x] spaced", "\tU nested\r  C spaced")]
        [InlineData("- [ ]", "U")]
        [InlineData("- [ ]\nnext", "U\rnext")]
        [InlineData("- [ ]x no space", "- [ ]x no space")]
        [InlineData("- [X] upper", "- [X] upper")]
        [InlineData("-  [ ] two spaces", "-  [ ] two spaces")]
        [InlineData("text - [ ] mid", "text - [ ] mid")]
        [InlineData("a\n\n- [ ] after blank", "a\r\rU after blank")]
        [InlineData("", "")]
        public void ChecklistItemsShowAsCheckboxes(string note, string expected)
        {
            string display = EditorDisplay.ToDisplay(note, EditorDisplay.CanShowCheckboxes(note));
            Assert.Equal(expected, display.Replace(EditorDisplay.Unchecked, 'U').Replace(EditorDisplay.Checked, 'C'));
        }

        [Fact]
        public void NoteAlreadyUsingTheGlyphKeepsItsBoxesAsText()
        {
            string note = $"has {EditorDisplay.Unchecked} glyph\n- [ ] item";
            Assert.False(EditorDisplay.CanShowCheckboxes(note));
            Assert.Equal($"has {EditorDisplay.Unchecked} glyph\r- [ ] item", EditorDisplay.ToDisplay(note, checkboxes: false));
        }

        [Theory]
        [InlineData("Title\n- [ ] milk\n- [x] eggs\n\tplain")]
        [InlineData("- [X] upper\n- [ ]x")]
        [InlineData("\n\n- [ ] after blank lines\n")]
        public void DisplayTurnsBackIntoTheSameNote(string note)
        {
            // The editor is given "\n" line endings; the note's own are put back when it's saved
            bool boxes = EditorDisplay.CanShowCheckboxes(note);
            Assert.Equal(note, EditorDisplay.ToNote(EditorDisplay.ToDisplay(note, boxes), boxes));
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(1, 1)]
        [InlineData(2, 2)]
        [InlineData(3, 3)]
        [InlineData(5, 3)]
        [InlineData(7, 3)]
        [InlineData(8, 4)]
        [InlineData(10, 6)]
        [InlineData(11, 7)]
        [InlineData(12, 8)]
        [InlineData(16, 8)]
        [InlineData(17, 9)]
        [InlineData(19, 11)]
        public void NotePositionsMapToTheDisplay(int note, int display)
        {
            Assert.Equal(display, EditorDisplay.ToDisplayIndex(Checklist, note, checkboxes: true));
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(2, 2)]
        [InlineData(3, 7)]
        [InlineData(4, 8)]
        [InlineData(6, 10)]
        [InlineData(7, 11)]
        [InlineData(8, 16)]
        [InlineData(10, 18)]
        [InlineData(11, 19)]
        public void DisplayPositionsMapToTheNote(int display, int note)
        {
            Assert.Equal(note, EditorDisplay.ToNoteIndex(EditorDisplay.ToDisplay(Checklist, true), display, checkboxes: true));
        }

        [Fact]
        public void SoftLineBreaksBecomeNewLines()
        {
            Assert.Equal("a\nb\nc", EditorDisplay.ToNote("a\vb\rc", checkboxes: true));
        }

        [Theory]
        [InlineData("abcXdef", "abcYYdef", 3, 3)]
        [InlineData("same", "same", 4, 0)]
        [InlineData("", "new", 0, 0)]
        [InlineData("aaa", "aa", 2, 0)]
        public void CommonEndsFindsTheUnchangedStartAndEnd(string before, string after, int prefix, int suffix)
        {
            Assert.Equal((prefix, suffix), CaretPosition.CommonEnds(before, after));
        }

        [Theory]
        [InlineData("hello world", "hello brave world", 8, 14)]
        [InlineData("hello world", "hello brave world", 3, 3)]
        [InlineData("abcdef", "abef", 5, 3)]
        public void CaretStaysOnTheSameTextAfterAnEdit(string before, string after, int caret, int expected)
        {
            Assert.Equal(expected, CaretPosition.Map(before, after, caret));
        }
    }
}
