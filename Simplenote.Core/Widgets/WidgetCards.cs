using Simplenote.Core.Models;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Simplenote.Core.Widgets
{
    /// <summary>What a widget shows: an Adaptive Card template, and the data it's filled with.</summary>
    /// <remarks>Notes only go in the data: in a template, a note with <c>${…}</c> in it would be run as an expression.</remarks>
    public sealed record WidgetCard(string Template, string Data);

    public static class WidgetCards
    {
        /// <summary>Opens the app at the action's <see cref="LinkField"/>.</summary>
        /// <remarks>Not an Action.OpenUrl: Windows asks before each one whether to switch apps.</remarks>
        public const string OpenVerb = "open";
        public const string ChooseVerb = "choose";
        public const string SaveVerb = "save";
        public const string LinkField = "link";
        public const string NoteField = "note";

        private const int MaxTextLength = 2000;

        private const string ListTemplate = """
            {
              "type": "AdaptiveCard", "$schema": "http://adaptivecards.io/schemas/adaptive-card.json", "version": "1.5",
              "body": [
                {
                  "type": "Container", "$data": "${notes}", "spacing": "Small",
                  "selectAction": { "type": "Action.Execute", "verb": "open", "tooltip": "${title}", "data": { "link": "${link}" } },
                  "items": [
                    { "type": "TextBlock", "text": "${title}", "weight": "Bolder", "maxLines": 1, "spacing": "None" },
                    { "type": "TextBlock", "$when": "${preview != ''}", "text": "${preview}", "isSubtle": true, "size": "Small", "maxLines": 1, "spacing": "None" }
                  ]
                },
                { "type": "TextBlock", "$when": "${message != ''}", "text": "${message}", "wrap": true }
              ],
              "actions": [ { "type": "Action.Execute", "title": "${button}", "verb": "open", "data": { "link": "${link}" } } ]
            }
            """;

        private const string NoteTemplate = """
            {
              "type": "AdaptiveCard", "$schema": "http://adaptivecards.io/schemas/adaptive-card.json", "version": "1.5",
              "body": [
                {
                  "type": "Container",
                  "selectAction": { "type": "Action.Execute", "verb": "open", "tooltip": "${title}", "data": { "link": "${link}" } },
                  "items": [
                    { "type": "TextBlock", "text": "${title}", "weight": "Bolder", "maxLines": 1 },
                    { "type": "TextBlock", "$when": "${text != ''}", "text": "${text}", "wrap": true, "maxLines": "${lines}", "spacing": "Small" }
                  ]
                }
              ]
            }
            """;

        private const string ChooseTemplate = """
            {
              "type": "AdaptiveCard", "$schema": "http://adaptivecards.io/schemas/adaptive-card.json", "version": "1.5",
              "body": [
                {
                  "type": "Input.ChoiceSet", "id": "note", "style": "compact", "label": "${label}", "value": "${selected}",
                  "choices": [ { "$data": "${notes}", "title": "${title}", "value": "${id}" } ]
                }
              ],
              "actions": [ { "type": "Action.Execute", "title": "${button}", "verb": "save" } ]
            }
            """;

        private const string MessageTemplate = """
            {
              "type": "AdaptiveCard", "$schema": "http://adaptivecards.io/schemas/adaptive-card.json", "version": "1.5",
              "body": [ { "type": "TextBlock", "text": "${message}", "wrap": true } ],
              "actions": [
                { "type": "Action.Execute", "$when": "${link == ''}", "title": "${button}", "verb": "choose" },
                { "type": "Action.Execute", "$when": "${link != ''}", "title": "${button}", "verb": "open", "data": { "link": "${link}" } }
              ]
            }
            """;

        public static WidgetCard List(IEnumerable<Note> notes, bool withPreviews, string untitled, string noNotes, string newNote)
        {
            JsonArray items = [];
            foreach (Note note in notes)
            {
                string[] lines = [.. NoteSummary.Lines(note.Content, note.IsMarkdown).Take(2)];
                items.Add((JsonNode)new JsonObject
                {
                    ["link"] = LinkTo(note),
                    ["title"] = lines.FirstOrDefault() ?? untitled,
                    ["preview"] = withPreviews ? lines.ElementAtOrDefault(1) ?? string.Empty : string.Empty,
                });
            }

            string message = items.Count == 0 ? noNotes : string.Empty;
            return new WidgetCard(ListTemplate, new JsonObject { ["notes"] = items, ["message"] = message, ["button"] = newNote, ["link"] = "new" }.ToJsonString());
        }

        public static WidgetCard ForNote(Note note, int lines, string untitled)
        {
            string text = note.Content.ReplaceLineEndings("\n").Trim();
            int end = text.IndexOf('\n');
            text = end < 0 ? string.Empty : text[(end + 1)..].Trim();
            if (text.Length > MaxTextLength)
            {
                text = text[..MaxTextLength] + "…";
            }

            text = text.Replace("- [ ]", "☐", StringComparison.Ordinal).Replace("- [x]", "☑", StringComparison.OrdinalIgnoreCase);
            return new WidgetCard(NoteTemplate, new JsonObject { ["link"] = LinkTo(note), ["title"] = TitleOf(note, untitled), ["text"] = text, ["lines"] = lines }.ToJsonString());
        }

        public static WidgetCard Choose(IEnumerable<Note> notes, string selected, string untitled, string label, string done)
        {
            JsonArray items = [];
            foreach (Note note in notes)
            {
                items.Add((JsonNode)new JsonObject { ["id"] = note.Id, ["title"] = TitleOf(note, untitled) });
            }

            return new WidgetCard(ChooseTemplate, new JsonObject { ["notes"] = items, ["selected"] = selected, ["label"] = label, ["button"] = done }.ToJsonString());
        }

        /// <summary>A message with a button to open the app, for when nobody is logged in.</summary>
        public static WidgetCard OpenApp(string message, string button)
        {
            return new WidgetCard(MessageTemplate, new JsonObject { ["message"] = message, ["button"] = button, ["link"] = "open" }.ToJsonString());
        }

        /// <summary>A message with a button to choose a note.</summary>
        public static WidgetCard NothingChosen(string message, string button)
        {
            return new WidgetCard(MessageTemplate, new JsonObject { ["message"] = message, ["button"] = button, ["link"] = string.Empty }.ToJsonString());
        }

        /// <summary>A field of the data an action carries, or null if it's missing or empty.</summary>
        public static string? ReadField(string? data, string name)
        {
            try
            {
                return !string.IsNullOrEmpty(data) && JsonNode.Parse(data)?[name]?.GetValue<string>() is { Length: > 0 } value ? value : null;
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                return null;
            }
        }

        private static string LinkTo(Note note)
        {
            return $"note/{note.Id}";
        }

        private static string TitleOf(Note note, string untitled)
        {
            return NoteSummary.Lines(note.Content, note.IsMarkdown).FirstOrDefault() ?? untitled;
        }
    }
}
