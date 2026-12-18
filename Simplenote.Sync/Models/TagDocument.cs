using System.Text.Json.Nodes;

namespace Simplenote.Sync.Models
{
    public static class TagDocument
    {
        public static JsonObject Build(JsonObject? current, string name, int? index)
        {
            JsonObject data = current is null ? [] : (JsonObject)current.DeepClone();
            data["name"] = name;

            if (index is { } value)
            {
                // Leave an equal number as it is (e.g. 1.0 written by another client), so nothing is sent
                if (data["index"] is not JsonValue existing || !existing.TryGetValue(out double stored) || stored != value)
                {
                    data["index"] = value;
                }
            }
            else
            {
                data.Remove("index");
            }

            return data;
        }
    }
}
