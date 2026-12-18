using System.Text.Json.Nodes;

namespace Simplenote.Sync.Storage
{
    public sealed record Ghost(string Id, int Version, JsonObject Data);
}
