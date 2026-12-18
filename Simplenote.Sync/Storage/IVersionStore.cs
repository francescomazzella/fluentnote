using System.Text.Json.Nodes;

namespace Simplenote.Sync.Storage
{
    /// <summary>Earlier versions of objects already fetched for their history. A version never changes, so they're kept.</summary>
    public interface IVersionStore
    {
        JsonObject? Find(string id, int version);

        void Put(string id, int version, JsonObject data);

        void Clear();
    }

    public sealed class InMemoryVersionStore : IVersionStore
    {
        private readonly Dictionary<(string Id, int Version), JsonObject> _versions = [];
        private readonly object _lock = new();

        public JsonObject? Find(string id, int version)
        {
            lock (_lock)
            {
                return _versions.GetValueOrDefault((id, version));
            }
        }

        public void Put(string id, int version, JsonObject data)
        {
            lock (_lock)
            {
                _versions[(id, version)] = data;
            }
        }

        public void Clear()
        {
            lock (_lock)
            {
                _versions.Clear();
            }
        }
    }
}
