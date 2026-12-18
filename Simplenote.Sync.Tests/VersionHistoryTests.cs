using Simplenote.Sync.History;
using Simplenote.Sync.Storage;
using System.Text.Json.Nodes;

namespace Simplenote.Sync.Tests
{
    public sealed class SqliteVersionStoreTests : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), $"versions-{Guid.NewGuid():N}.db");

        [Fact]
        public void KeepsVersionsPerBucketAcrossRestarts()
        {
            using (SqliteVersionStore notes = new(_path, "note"))
            using (SqliteVersionStore tags = new(_path, "tag"))
            {
                notes.Put("n", 3, new JsonObject { ["content"] = "three 😀" });
                tags.Put("n", 3, new JsonObject { ["name"] = "tag" });
            }

            using SqliteVersionStore reopened = new(_path, "note");
            Assert.Equal("three 😀", reopened.Find("n", 3)!["content"]!.GetValue<string>());
            Assert.Null(reopened.Find("n", 2));

            reopened.Clear();
            Assert.Null(reopened.Find("n", 3));
            using SqliteVersionStore tagsAgain = new(_path, "tag");
            Assert.NotNull(tagsAgain.Find("n", 3));
        }

        public void Dispose()
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (string file in new[] { _path, _path + "-wal", _path + "-shm" })
            {
                File.Delete(file);
            }
        }
    }

    public sealed class VersionHistoryTests
    {
        private readonly InMemoryVersionStore _cache = new();
        private readonly List<int> _fetched = [];

        [Fact]
        public async Task LoadsAPageOfOlderVersionsNewestFirst()
        {
            VersionHistory history = new(_cache, Server(keepsFrom: 1));
            HistoryPage page = await history.LoadAsync("n", before: 25, CancellationToken.None);

            Assert.Equal(Enumerable.Range(15, 10).Reverse(), page.Versions.Select(version => version.Version));
            Assert.Equal("v24", page.Versions[0].Data["content"]!.GetValue<string>());
            Assert.Equal(15, page.Oldest);
            Assert.True(page.HasOlder);
            Assert.False(page.IsIncomplete);
        }

        [Fact]
        public async Task LastPageStopsAtTheFirstVersion()
        {
            VersionHistory history = new(_cache, Server(keepsFrom: 1));
            HistoryPage page = await history.LoadAsync("n", before: 4, CancellationToken.None);
            Assert.Equal([3, 2, 1], page.Versions.Select(version => version.Version));
            Assert.False(page.HasOlder);
        }

        [Fact]
        public async Task StopsWhereTheServerNoLongerKeepsVersions()
        {
            VersionHistory history = new(_cache, Server(keepsFrom: 18));
            HistoryPage page = await history.LoadAsync("n", before: 25, CancellationToken.None);
            Assert.Equal([24, 23, 22, 21, 20, 19, 18], page.Versions.Select(version => version.Version));
            Assert.False(page.HasOlder);
        }

        [Fact]
        public async Task FetchedVersionsComeFromTheCacheNextTime()
        {
            VersionHistory history = new(_cache, Server(keepsFrom: 1));
            _ = await history.LoadAsync("n", before: 11, CancellationToken.None);
            _fetched.Clear();

            HistoryPage again = await history.LoadAsync("n", before: 11, CancellationToken.None);
            Assert.Empty(_fetched);
            Assert.Equal(10, again.Versions.Count);
        }

        [Fact]
        public async Task OfflineShowsOnlyCachedVersions()
        {
            _cache.Put("n", 9, new JsonObject { ["content"] = "cached" });
            VersionHistory history = new(_cache, NeverAnswersAsync, TimeSpan.FromMilliseconds(100));
            HistoryPage page = await history.LoadAsync("n", before: 11, CancellationToken.None);

            Assert.Equal([9], page.Versions.Select(version => version.Version));
            Assert.True(page.IsIncomplete);
        }

        [Fact]
        public async Task NoteWithOneVersionHasNoHistory()
        {
            VersionHistory history = new(_cache, Server(keepsFrom: 1));
            HistoryPage page = await history.LoadAsync("n", before: 1, CancellationToken.None);
            Assert.Empty(page.Versions);
            Assert.False(page.HasOlder);
        }

        private static async Task<JsonObject?> NeverAnswersAsync(string id, int version, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return null;
        }

        /// <summary>A server that has versions from <paramref name="keepsFrom"/> on, with content "v{number}".</summary>
        private Func<string, int, CancellationToken, Task<JsonObject?>> Server(int keepsFrom)
        {
            return (_, version, _) =>
            {
                lock (_fetched)
                {
                    _fetched.Add(version);
                }

                return Task.FromResult(version >= keepsFrom ? new JsonObject { ["content"] = $"v{version}" } : null);
            };
        }
    }
}
