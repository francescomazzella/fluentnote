namespace Simplenote.Sync.Storage
{
    public sealed class InMemoryGhostStore : IGhostStore
    {
        private readonly Dictionary<string, Ghost> _ghosts = [];

        public string? ChangeVersion { get; set; }

        public IReadOnlyCollection<string> Ids => _ghosts.Keys;

        public Ghost? Find(string id)
        {
            return _ghosts.GetValueOrDefault(id);
        }

        public void Put(Ghost ghost)
        {
            _ghosts[ghost.Id] = ghost;
        }

        public void Remove(string id)
        {
            _ghosts.Remove(id);
        }

        public void Clear()
        {
            _ghosts.Clear();
            ChangeVersion = null;
        }
    }
}
