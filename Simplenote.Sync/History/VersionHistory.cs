using Simplenote.Sync.Storage;
using System.Text.Json.Nodes;

namespace Simplenote.Sync.History
{
    public sealed record ObjectVersion(int Version, JsonObject Data);

    /// <summary>
    /// A page of versions, newest first. <see cref="HasOlder"/> is false once the server has no older ones (it may
    /// keep only some); <see cref="IsIncomplete"/> means some couldn't be fetched, usually because this PC is offline.
    /// </summary>
    public sealed record HistoryPage(IReadOnlyList<ObjectVersion> Versions, int Oldest, bool HasOlder, bool IsIncomplete);

    /// <summary>
    /// Loads an object's earlier versions a page at a time: from the cache when fetched before, otherwise from the
    /// server (Simperium has no list of versions, so each is asked for by number, as the other apps do).
    /// </summary>
    public sealed class VersionHistory(IVersionStore cache, Func<string, int, CancellationToken, Task<JsonObject?>> fetch, TimeSpan? timeout = null)
    {
        public const int PageSize = 10;

        private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromSeconds(10);

        /// <summary>The versions before <paramref name="before"/> (the current version, then a page's <see cref="HistoryPage.Oldest"/>).</summary>
        public async Task<HistoryPage> LoadAsync(string id, int before, CancellationToken cancellationToken)
        {
            int oldest = Math.Max(1, before - PageSize);
            int[] numbers = [.. Enumerable.Range(oldest, Math.Max(0, before - oldest)).Reverse()];

            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_timeout);
            (int Version, JsonObject? Data, bool Fetched)[] results = await Task.WhenAll(numbers.Select(version => GetAsync(id, version, timeout.Token)));
            cancellationToken.ThrowIfCancellationRequested();

            List<ObjectVersion> versions = [];
            bool incomplete = false;
            foreach ((int version, JsonObject? data, bool fetched) in results)
            {
                if (!fetched)
                {
                    incomplete = true;
                }
                else if (data is null)
                {
                    // The server doesn't keep versions this old
                    return new HistoryPage(versions, version + 1, HasOlder: false, incomplete);
                }
                else
                {
                    versions.Add(new ObjectVersion(version, data));
                }
            }

            return new HistoryPage(versions, oldest, HasOlder: oldest > 1, incomplete);
        }

        private async Task<(int Version, JsonObject? Data, bool Fetched)> GetAsync(string id, int version, CancellationToken cancellationToken)
        {
            if (cache.Find(id, version) is { } cached)
            {
                return (version, cached, true);
            }

            try
            {
                JsonObject? data = await fetch(id, version, cancellationToken).ConfigureAwait(false);
                if (data is not null)
                {
                    cache.Put(id, version, data);
                }

                return (version, data, true);
            }
            catch (OperationCanceledException)
            {
                return (version, null, false);
            }
        }
    }
}
