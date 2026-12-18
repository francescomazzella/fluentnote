using System.Text.Json;
using System.Text.Json.Serialization;

namespace Simplenote.Sync.Protocol
{
    public sealed record SimperiumObject(string Id, int Version, JsonElement Data, JsonElement? Previous = null, bool IsAcknowledgement = false);

    internal sealed record InitMessage(
        string Name,
        [property: JsonPropertyName("clientid")] string ClientId,
        string Api,
        string Token,
        [property: JsonPropertyName("app_id")] string AppId,
        string Library,
        string Version);

    internal sealed record IndexPage(IReadOnlyList<IndexEntry>? Index, string? Current, string? Mark);

    internal sealed record IndexEntry(string Id, int V, JsonElement D);

    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
    [JsonSerializable(typeof(InitMessage))]
    [JsonSerializable(typeof(IndexPage))]
    internal sealed partial class ProtocolJsonContext : JsonSerializerContext
    {
    }
}
