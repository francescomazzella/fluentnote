using Simplenote.Sync.Models;
using Simplenote.Sync.Protocol;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Simplenote.Sync.Tests
{
    public sealed class NoteDocumentTests
    {
        private static readonly DateTimeOffset _date = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);

        [Fact]
        public void PublishingAddsAndRemovesTheSystemTagOnly()
        {
            JsonObject current = new()
            {
                ["content"] = "Recipe",
                ["systemTags"] = new JsonArray("pinned", "unknown"),
                ["publishURL"] = "abc123",
            };

            JsonObject published = NoteDocument.Build(current, new LocalNoteState("Recipe", true, false, _date, _date, IsPublished: true));
            Assert.Equal(["pinned", "unknown", "published"], published["systemTags"]!.AsArray().Select(tag => tag!.GetValue<string>()));
            Assert.Equal("abc123", published["publishURL"]!.GetValue<string>());

            JsonObject unpublished = NoteDocument.Build(published, new LocalNoteState("Recipe", true, false, _date, _date));
            Assert.Equal(["pinned", "unknown"], unpublished["systemTags"]!.AsArray().Select(tag => tag!.GetValue<string>()));
        }

        [Fact]
        public void ReadsThePublishedStateAndLink()
        {
            JsonObject data = new() { ["content"] = "Recipe", ["systemTags"] = new JsonArray("published"), ["publishURL"] = "abc123" };
            RemoteNote note = RemoteNote.FromObject(new SimperiumObject("n", 1, JsonSerializer.SerializeToElement(data)));

            Assert.True(note.IsPublished);
            Assert.Equal("abc123", note.PublishUrl);
        }
    }
}
