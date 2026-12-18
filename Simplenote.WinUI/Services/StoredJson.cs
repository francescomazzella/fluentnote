using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Simplenote.WinUI.Services
{
    // The shapes this app reads and writes as JSON itself: a note's tags and the published state in
    // SQLite, and the list of models that would not run. Generating their readers and writers keeps
    // them out of reach of reflection, which a trimmed build (Release) cannot follow.
    [JsonSerializable(typeof(IReadOnlyList<string>))]
    [JsonSerializable(typeof(HashSet<string>))]
    [JsonSerializable(typeof(JsonObject))]
    internal sealed partial class StoredJson : JsonSerializerContext
    {
    }
}
