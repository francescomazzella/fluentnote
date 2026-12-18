using Simplenote.Core.Transfer;
using System.Text;

namespace Simplenote.Core.Tests
{
    public sealed class EvernoteImportTests
    {
        private static readonly string _attachment = Convert.ToBase64String(Encoding.UTF8.GetBytes("receipt bytes"));
        // The MD5 of the data, which is how Evernote refers to it in the text
        private const string Hash = "3808cc4ddc1ef1346b453c55883a7f0b";

        private static string Export => $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE en-export SYSTEM "http://xml.evernote.com/pub/evernote-export4.dtd">
            <en-export export-date="20231023T090000Z" application="Evernote" version="10">
              <note>
                <title>Trip to Rome</title>
                <created>20230105T081500Z</created>
                <updated>20230210T190000Z</updated>
                <tag>travel</tag>
                <tag>summer plans</tag>
                <content><![CDATA[<?xml version="1.0" encoding="UTF-8" standalone="no"?>
            <!DOCTYPE en-note SYSTEM "http://xml.evernote.com/pub/enml2.dtd">
            <en-note><div>Things to pack&nbsp;first:</div><div><br/></div>
            <div><en-todo checked="true"/>Passport</div><div><en-todo checked="false"/>Sun cream</div>
            <ul><li><div>Museums</div><ul><li>Vatican</li></ul></li><li>Food</li></ul>
            <ol><li>Day one</li><li>Day two</li></ol>
            <div>Book <b>early</b> on <a href="https://example.com">the site</a> or https://example.com</div>
            <div><en-media hash="{Hash}" type="application/pdf"/></div>
            <table><tr><td>Hotel</td><td>Price</td></tr><tr><td>Roma</td><td>90</td></tr></table>
            <div>Don't forget it’s hot</div></en-note>]]></content>
                <resource>
                  <data encoding="base64">{_attachment}</data>
                  <mime>application/pdf</mime>
                  <resource-attributes><file-name>receipt.pdf</file-name></resource-attributes>
                </resource>
              </note>
              <note>
                <title>Plain</title>
                <content><![CDATA[<en-note><div>Just text</div></en-note>]]></content>
              </note>
            </en-export>
            """;

        [Fact]
        public void ReadsEachNoteWithItsDatesAndTags()
        {
            IReadOnlyList<ImportedNote> notes = EvernoteImport.Read(new MemoryStream(Encoding.UTF8.GetBytes(Export)));

            Assert.Equal(2, notes.Count);
            Assert.Equal(new DateTimeOffset(2023, 1, 5, 8, 15, 0, TimeSpan.Zero), notes[0].CreatedAt);
            Assert.Equal(new DateTimeOffset(2023, 2, 10, 19, 0, 0, TimeSpan.Zero), notes[0].ModifiedAt);
            Assert.Equal(["travel", "summer-plans"], notes[0].Tags);
            Assert.Equal("Plain\nJust text", notes[1].Content);
            Assert.False(notes[1].IsMarkdown);
        }

        [Fact]
        public void TurnsTheTextIntoMarkdown()
        {
            ImportedNote note = EvernoteImport.Read(new MemoryStream(Encoding.UTF8.GetBytes(Export)))[0];

            Assert.Equal(
                """
                Trip to Rome
                Things to pack first:

                - [x] Passport
                - [ ] Sun cream
                - Museums
                  - Vatican
                - Food
                1. Day one
                2. Day two
                Book **early** on [the site](https://example.com) or https://example.com
                [Attachment: receipt.pdf]
                | Hotel | Price |
                | --- | --- |
                | Roma | 90 |
                Don't forget it’s hot
                """.ReplaceLineEndings("\n"),
                note.Content);
            Assert.True(note.IsMarkdown);
        }

        [Fact]
        public void ChecklistsAloneArentMarkdown()
        {
            (string text, bool markdown) = EvernoteImport.ToMarkdown("<en-note><div><en-todo/>Milk</div><ul><li>Eggs</li></ul></en-note>");

            Assert.Equal("- [ ] Milk\n- Eggs", text);
            Assert.False(markdown);
        }

        [Fact]
        public void SomethingElseIsntAnExport()
        {
            _ = Assert.Throws<FormatException>(() => EvernoteImport.Read(new MemoryStream(Encoding.UTF8.GetBytes("<html><body/></html>"))));
            _ = Assert.Throws<FormatException>(() => EvernoteImport.Read(new MemoryStream(Encoding.UTF8.GetBytes("not xml"))));
        }
    }
}
