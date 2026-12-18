using System.Text.Json;
using System.Text.Json.Nodes;

namespace Simplenote.Sync.Models
{
    public sealed record LocalNoteState(
        string Content,
        bool IsPinned,
        bool IsTrashed,
        DateTimeOffset CreatedAt,
        DateTimeOffset ModifiedAt,
        bool IsMarkdown = false,
        IReadOnlyList<string>? Tags = null,
        bool IsPublished = false);

    public static class NoteDocument
    {
        // modificationDate comes from the server with more precision
        private const double DateTolerance = 0.002;

        public static JsonObject Build(JsonObject? current, LocalNoteState state)
        {
            JsonObject data = current is null ? CreateEmpty() : (JsonObject)current.DeepClone();

            data["content"] = state.Content;
            SetBool(data, "deleted", state.IsTrashed);
            SetDate(data, "creationDate", state.CreatedAt);
            SetDate(data, "modificationDate", state.ModifiedAt);
            SetSystemTag(data, "pinned", state.IsPinned);
            SetSystemTag(data, "markdown", state.IsMarkdown);
            SetSystemTag(data, "published", state.IsPublished);
            SetTags(data, state.Tags ?? []);
            return data;
        }

        private static JsonObject CreateEmpty()
        {
            return new JsonObject
            {
                ["tags"] = new JsonArray(),
                ["systemTags"] = new JsonArray(),
                ["shareURL"] = string.Empty,
                ["publishURL"] = string.Empty,
            };
        }

        private static void SetBool(JsonObject data, string name, bool value)
        {
            bool current = data[name]?.GetValueKind() switch
            {
                JsonValueKind.True => true,
                JsonValueKind.Number => data[name]!.GetValue<double>() != 0,
                _ => false,
            };

            if (current != value || data[name] is null)
            {
                data[name] = value;
            }
        }

        private static void SetDate(JsonObject data, string name, DateTimeOffset value)
        {
            double seconds = value.ToUnixTimeMilliseconds() / 1000.0;
            if (data[name]?.GetValueKind() == JsonValueKind.Number && Math.Abs(data[name]!.GetValue<double>() - seconds) < DateTolerance)
            {
                return;
            }

            data[name] = seconds;
        }

        private static void SetSystemTag(JsonObject data, string tag, bool present)
        {
            List<string> tags = data["systemTags"] is JsonArray array
                ? [.. array.Where(item => item?.GetValueKind() == JsonValueKind.String).Select(item => item!.GetValue<string>())]
                : [];

            if (tags.Contains(tag) == present && data["systemTags"] is JsonArray)
            {
                return;
            }

            tags.Remove(tag);
            if (present)
            {
                tags.Add(tag);
            }

            data["systemTags"] = new JsonArray([.. tags.Select(item => (JsonNode)item)]);
        }

        private static void SetTags(JsonObject data, IReadOnlyList<string> tags)
        {
            List<string> current = data["tags"] is JsonArray array
                ? [.. array.Where(item => item?.GetValueKind() == JsonValueKind.String).Select(item => item!.GetValue<string>())]
                : [];

            if (current.SequenceEqual(tags) && data["tags"] is JsonArray)
            {
                return;
            }

            data["tags"] = new JsonArray([.. tags.Select(item => (JsonNode)item)]);
        }
    }
}
