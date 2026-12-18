using Simplenote.Sync.Protocol;
using System.Text.Json;

namespace Simplenote.Sync.Models
{
    public sealed record RemoteTag(string Key, string Name, int? Index)
    {
        public static RemoteTag FromObject(SimperiumObject source)
        {
            JsonElement data = source.Data;
            string name = data.TryGetProperty("name", out JsonElement nameValue) && nameValue.ValueKind == JsonValueKind.String
                ? nameValue.GetString() ?? string.Empty
                : Uri.UnescapeDataString(source.Id);

            int? index = data.TryGetProperty("index", out JsonElement indexValue) && indexValue.ValueKind == JsonValueKind.Number
                ? (int)indexValue.GetDouble()
                : null;

            return new RemoteTag(source.Id, name, index);
        }
    }
}
