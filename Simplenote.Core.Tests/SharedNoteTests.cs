using Simplenote.Core.Sharing;

namespace Simplenote.Core.Tests
{
    public class SharedNoteTests
    {
        [Theory]
        [InlineData("Page", null, "https://example.com/a", "Page\n\nhttps://example.com/a")]
        [InlineData("Page", "Some\r\ntext", null, "Page\n\nSome\ntext")]
        [InlineData("Some", "Some text", null, "Some text")]
        [InlineData(null, "See https://example.com/a", "https://example.com/a", "See https://example.com/a")]
        [InlineData("Page", "https://example.com", "https://example.com", "Page\n\nhttps://example.com")]
        [InlineData("Only a title", " ", null, "Only a title")]
        public void JoinsWhatWasShared(string? title, string? text, string? link, string expected)
        {
            Assert.Equal(new SharedNote(expected, false), SharedNote.From(title, text, null, link is null ? null : new Uri(link)));
        }

        [Fact]
        public void FormattedTextBecomesMarkdown()
        {
            Assert.Equal(new SharedNote("Page\n\nSome **bold** text", true), SharedNote.From("Page", "Some bold text", "<p>Some <b>bold</b> text</p>", null));
        }

        [Fact]
        public void UnformattedHtmlKeepsThePlainText()
        {
            Assert.Equal(new SharedNote("Some text", false), SharedNote.From(null, "Some text", "<p>Some text</p>", null));
        }

        [Fact]
        public void NothingSharedMakesNoNote()
        {
            Assert.Null(SharedNote.From(" ", null, "", null));
        }
    }
}
