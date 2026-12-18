using Simplenote.Sync.Protocol;
using System.Text.Json;

namespace Simplenote.Sync.Models
{
    public sealed record RemoteNote(
        string Id,
        int Version,
        string Content,
        IReadOnlyList<string> Tags,
        IReadOnlyList<string> SystemTags,
        bool IsTrashed,
        DateTimeOffset CreatedAt,
        DateTimeOffset ModifiedAt,
        string PublishUrl = "")
    {
        public bool IsPinned => SystemTags.Contains("pinned");

        public bool IsMarkdown => SystemTags.Contains("markdown");

        public bool IsPublished => SystemTags.Contains("published");

        public static RemoteNote FromObject(SimperiumObject source)
        {
            JsonElement data = source.Data;
            return new RemoteNote(
                source.Id,
                source.Version,
                GetString(data, "content"),
                GetStrings(data, "tags"),
                GetStrings(data, "systemTags"),
                GetBool(data, "deleted"),
                GetDate(data, "creationDate"),
                GetDate(data, "modificationDate"),
                GetString(data, "publishURL"));
        }

        private static string GetString(JsonElement data, string name)
        {
            return data.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : string.Empty;
        }

        private static string[] GetStrings(JsonElement data, string name)
        {
            if (!data.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            return [.. value.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()!)];
        }

        private static bool GetBool(JsonElement data, string name)
        {
            if (!data.TryGetProperty(name, out JsonElement value))
            {
                return false;
            }

            return value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.Number => value.GetDouble() != 0,
                _ => false,
            };
        }

        private static DateTimeOffset GetDate(JsonElement data, string name)
        {
            return data.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number
                ? DateTimeOffset.FromUnixTimeMilliseconds((long)(value.GetDouble() * 1000))
                : DateTimeOffset.UnixEpoch;
        }
    }
}
