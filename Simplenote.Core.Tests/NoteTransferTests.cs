using Simplenote.Core.Models;
using Simplenote.Core.Transfer;
using System.IO.Compression;
using System.Text.Json.Nodes;

namespace Simplenote.Core.Tests
{
    public sealed class NoteTransferTests
    {
        private static readonly DateTimeOffset _created = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        private static readonly DateTimeOffset _modified = new(2026, 10, 21, 12, 0, 0, TimeSpan.Zero);

        [Theory]
        [InlineData("Shopping\nmilk", "Shopping")]
        [InlineData("\n   \n  Plans  \nmore", "Plans")]
        [InlineData("a/b: c?", "ab c")]
        [InlineData("...\nreal", "real")]
        [InlineData("CON\nnext", "next")]
        [InlineData("ends with dots...", "ends with dots")]
        [InlineData("", "untitled")]
        [InlineData("This first line is much longer than forty characters", "This first line is much longer than fort")]
        [InlineData("This first line is much longer than  .  forty", "This first line is much longer than")]
        public void NamesFilesAfterTheFirstLine(string content, string expected)
        {
            Assert.Equal(expected, NoteExport.FileName(content));
        }

        [Fact]
        public void ListsTagsAtTheEndOfTheTextFile()
        {
            Note note = Note("Title\nbody") with { Tags = ["work", "a@b.com", "Home"] };

            Assert.Equal("Title\r\nbody\r\n\r\nTags:\r\n  Home, work", NoteExport.TextWithTags(note));
        }

        [Fact]
        public void WrapsLongTagLists()
        {
            List<string> tags = [.. Enumerable.Range(0, 10).Select(i => $"tag{i}-{new string('x', 10)}")];
            string text = NoteExport.TextWithTags(Note("T") with { Tags = tags });

            string[] lines = text.Split("\r\n")[3..];
            Assert.True(lines.Length > 1);
            Assert.All(lines, line => Assert.True(line.Length <= 2 + 75 + 2 + 15, line));
            Assert.Equal(tags, lines.SelectMany(line => line.Trim().Split(", ")));
        }

        [Fact]
        public void WritesTheJsonTheOtherAppsImport()
        {
            Note active = Note("Title\nbody") with { IsPinned = true, IsMarkdown = true, Tags = ["work", "a@b.com"] };
            Note trashed = Note("Old") with { Id = "t", IsTrashed = true };

            JsonObject json = (JsonObject)JsonNode.Parse(NoteExport.ToJson([active, trashed]))!;

            JsonObject first = (JsonObject)json["activeNotes"]![0]!;
            Assert.Equal("n", (string?)first["id"]);
            Assert.Equal("Title\r\nbody", (string?)first["content"]);
            Assert.Equal("2026-01-02T03:04:05.000Z", (string?)first["creationDate"]);
            Assert.Equal("2026-10-21T12:00:00.000Z", (string?)first["lastModified"]);
            Assert.True((bool?)first["pinned"]);
            Assert.True((bool?)first["markdown"]);
            Assert.Equal(["work"], first["tags"]!.AsArray().Select(tag => (string?)tag));
            Assert.Equal(["a@b.com"], first["collaboratorEmails"]!.AsArray().Select(tag => (string?)tag));

            JsonObject second = (JsonObject)json["trashedNotes"]![0]!;
            Assert.Null(second["pinned"]);
            Assert.Null(second["tags"]);
        }

        [Fact]
        public void ZipsTheJsonAndATextFilePerNote()
        {
            Note[] notes =
            [
                Note("Todo\none") with { Id = "1", ModifiedAt = _modified },
                Note("todo\ntwo") with { Id = "2", ModifiedAt = _modified.AddDays(-1) },
                Note("Gone") with { Id = "3", IsTrashed = true },
            ];

            using MemoryStream stream = new();
            NoteExport.WriteZip(notes, stream);
            stream.Position = 0;
            using ZipArchive zip = new(stream, ZipArchiveMode.Read);

            Assert.Equal(["source/notes.json", "Todo.txt", "todo (1).txt", "trash/Gone.txt"], zip.Entries.Select(entry => entry.FullName));
            using StreamReader reader = new(zip.GetEntry("todo (1).txt")!.Open());
            Assert.Equal("todo\r\ntwo", reader.ReadToEnd());
        }

        [Fact]
        public void ImportsWhatItExports()
        {
            Note active = Note("Title\nbody") with { IsPinned = true, IsMarkdown = true, Tags = ["work", "a@b.com"] };
            Note trashed = Note("Old") with { IsTrashed = true };
            using MemoryStream stream = new();
            NoteExport.WriteZip([active, trashed], stream);
            stream.Position = 0;

            IReadOnlyList<ImportedNote> notes = NoteImport.FromSimplenoteZip(stream);

            Assert.Equal(2, notes.Count);
            ImportedNote first = notes[0];
            Assert.Equal("Title\nbody", first.Content);
            Assert.Equal(_created, first.CreatedAt);
            Assert.Equal(_modified, first.ModifiedAt);
            Assert.True(first.IsPinned);
            Assert.True(first.IsMarkdown);
            Assert.False(first.IsTrashed);
            Assert.Equal(["work"], first.Tags);
            Assert.True(notes[1].IsTrashed);
        }

        [Fact]
        public void ReadsDatesAsSecondsAndFillsInMissingOnes()
        {
            IReadOnlyList<ImportedNote> notes = NoteImport.FromSimplenoteJson("""
                {"activeNotes": [
                    {"content": "a", "creationDate": 1767323045, "modificationDate": 1792584000},
                    {"content": "b", "lastModified": "2026-10-21T12:00:00.000Z"},
                    {"tags": ["two words", "a,b", " "]}
                ]}
                """);

            Assert.Equal(_created, notes[0].CreatedAt);
            Assert.Equal(_modified, notes[0].ModifiedAt);
            Assert.Equal(_modified, notes[1].CreatedAt);
            Assert.Equal(string.Empty, notes[2].Content);
            Assert.Equal(["twowords", "ab"], notes[2].Tags);
        }

        [Theory]
        [InlineData("not json")]
        [InlineData("[1, 2]")]
        [InlineData("""{"notes": []}""")]
        public void RejectsWhatIsntAnExport(string json)
        {
            Assert.Throws<FormatException>(() => NoteImport.FromSimplenoteJson(json));
        }

        [Fact]
        public void RejectsAZipWithoutTheJson()
        {
            using MemoryStream stream = new();
            using (ZipArchive zip = new(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                zip.CreateEntry("note.txt");
            }

            stream.Position = 0;
            Assert.Throws<FormatException>(() => NoteImport.FromSimplenoteZip(stream));
        }

        [Theory]
        [InlineData("Ideas.md", "Ideas\r\n- one", "Ideas\n- one")]
        [InlineData("Ideas.txt", "- one\r\n- two", "Ideas\n\n- one\n- two")]
        public void MakesATextFileANoteTitledByItsName(string fileName, string text, string expected)
        {
            ImportedNote note = NoteImport.FromTextFile(fileName, text, _modified);

            Assert.Equal(expected, note.Content);
            Assert.Equal(_modified, note.CreatedAt);
            Assert.Equal(_modified, note.ModifiedAt);
        }

        [Fact]
        public void ReadsEachFileAndSaysWhichCouldntBe()
        {
            string folder = Directory.CreateTempSubdirectory().FullName;
            try
            {
                File.WriteAllText(Path.Combine(folder, "a.txt"), "hello");
                File.WriteAllText(Path.Combine(folder, "b.json"), "{}");
                File.WriteAllText(Path.Combine(folder, "c.pdf"), "x");

                ImportBatch batch = NoteImport.ReadFiles([Path.Combine(folder, "a.txt"), Path.Combine(folder, "b.json"), Path.Combine(folder, "c.pdf")]);

                Assert.Equal("a\n\nhello", Assert.Single(batch.Notes).Content);
                Assert.Equal(2, batch.Problems.Count);
                Assert.StartsWith("b.json: ", batch.Problems[0], StringComparison.Ordinal);
                Assert.StartsWith("c.pdf: ", batch.Problems[1], StringComparison.Ordinal);
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        private static Note Note(string content)
        {
            return new Note("n", content, _created, _modified);
        }
    }
}
