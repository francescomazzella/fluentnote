namespace Simplenote.Sync.Storage
{
    public interface IGhostStore
    {
        string? ChangeVersion { get; set; }

        IReadOnlyCollection<string> Ids { get; }

        Ghost? Find(string id);

        void Put(Ghost ghost);

        void Remove(string id);

        void Clear();
    }
}
