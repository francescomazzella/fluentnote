using Simplenote.Core.Models;
using Simplenote.Core.Widgets;
using System.Text.Json.Nodes;

namespace Simplenote.Core.Tests
{
    public class WidgetCardsTests
    {
        [Fact]
        public void ListShowsTitlesAndPreviews()
        {
            JsonNode data = DataOf(WidgetCards.List([NoteWith("# Title\n\nSome **text**", markdown: true), NoteWith("")], true, "New note", "None", "Add"));
            Assert.Equal("Title", (string?)data["notes"]![0]!["title"]);
            Assert.Equal("Some text", (string?)data["notes"]![0]!["preview"]);
            Assert.Equal("New note", (string?)data["notes"]![1]!["title"]);
            Assert.Equal("note/id1", (string?)data["notes"]![0]!["link"]);
            Assert.Equal("", (string?)data["message"]);
        }

        [Fact]
        public void EmptyListSaysSo()
        {
            Assert.Equal("None", (string?)DataOf(WidgetCards.List([], true, "New note", "None", "Add"))["message"]);
        }

        [Fact]
        public void NotesNeverReachTheTemplate()
        {
            Note note = NoteWith("${secret}\n${more}");
            WidgetCard[] cards = [WidgetCards.List([note], true, "", "", ""), WidgetCards.ForNote(note, 5, ""), WidgetCards.Choose([note], "", "", "", "")];
            Assert.All(cards, card => Assert.DoesNotContain("secret", card.Template, StringComparison.Ordinal));
            Assert.All(cards, card => Assert.Contains("${secret}", card.Data, StringComparison.Ordinal));
        }

        [Fact]
        public void SingleNoteShowsItsTextWithoutTheTitle()
        {
            JsonNode data = DataOf(WidgetCards.ForNote(NoteWith("Shopping\r\n\r\n- [ ] Milk\r\n- [x] Eggs"), 5, "New note"));
            Assert.Equal("Shopping", (string?)data["title"]);
            Assert.Equal("☐ Milk\n☑ Eggs", (string?)data["text"]);
            Assert.Equal(5, (int?)data["lines"]);
        }

        [Fact]
        public void TemplatesAreValidCards()
        {
            WidgetCard[] cards = [WidgetCards.List([], true, "", "", ""), WidgetCards.ForNote(NoteWith("a"), 5, ""), WidgetCards.Choose([], "", "", "", ""), WidgetCards.OpenApp("", ""), WidgetCards.NothingChosen("", "")];
            Assert.All(cards, card => Assert.Equal("AdaptiveCard", (string?)JsonNode.Parse(card.Template)!["type"]));
        }

        [Theory]
        [InlineData("""{"note":"abc"}""", "abc")]
        [InlineData("""{"note":""}""", null)]
        [InlineData("""{"note":3}""", null)]
        [InlineData("{}", null)]
        [InlineData("", null)]
        [InlineData("not json", null)]
        public void ReadsTheNoteOfAnAction(string data, string? expected)
        {
            Assert.Equal(expected, WidgetCards.ReadField(data, "note"));
        }

        private static JsonNode DataOf(WidgetCard card)
        {
            return JsonNode.Parse(card.Data)!;
        }

        private static Note NoteWith(string content, bool markdown = false)
        {
            return new Note("id1", content, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, IsMarkdown: markdown);
        }
    }
}
