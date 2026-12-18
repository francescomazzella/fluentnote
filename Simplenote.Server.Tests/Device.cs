using Simplenote.Sync.Protocol;
using Simplenote.Sync.Storage;
using System.Diagnostics;
using System.Text.Json.Nodes;

namespace Simplenote.Server.Tests
{
    /// <summary>
    /// A device syncing the note bucket with the app's own client code (SimperiumClient and BucketChannel). Its
    /// ghosts outlive a connection, so it can go offline and come back like the app after a restart.
    /// </summary>
    public sealed class Device(TestServer server, string token) : IAsyncDisposable
    {
        private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

        private readonly object _lock = new();
        private readonly List<RejectedChange> _rejected = [];
        private readonly List<string> _dropped = [];
        private CancellationTokenSource? _cancellation;
        private Task _run = Task.CompletedTask;
        private BucketChannel? _notes;

        // Edits made while disconnected, sent on the next connection like the app's offline edits
        private readonly List<string> _offline = [];
        private readonly Dictionary<string, string?> _offlineEdits = [];

        public LockedGhostStore Ghosts { get; } = new();

        public bool HasIndexed { get; private set; }

        public int UnsentCount => Channel.UnsentCount;

        /// <summary>Starts a connection; changes queued before it are sent once signed in.</summary>
        public void Connect()
        {
            BucketChannel notes = new(0, "note", TestServer.AppId, token, $"test-{Guid.NewGuid():N}", Ghosts);
            notes.IndexCompleted += (_, _) => HasIndexed = true;
            notes.ChangeRejected += (_, change) => { lock (_lock) { _rejected.Add(change); } };
            notes.LocalChangeDropped += (_, id) => { lock (_lock) { _dropped.Add(id); } };
            _notes = notes;
            foreach (string id in _offline)
            {
                Queue(notes, id, _offlineEdits[id]);
            }

            _offline.Clear();
            _offlineEdits.Clear();

            SimperiumClient client = new(TestServer.AppId, () => new SimperiumConnection("tests"), server.Address);
            _cancellation = new CancellationTokenSource();
            _run = client.RunAsync([notes], _cancellation.Token);
        }

        public async Task DisconnectAsync()
        {
            if (_cancellation is not null)
            {
                await _cancellation.CancelAsync();
                await _run;
                _cancellation.Dispose();
                _cancellation = null;
                _notes = null;
            }
        }

        public void SetContent(string id, string content)
        {
            Edit(id, content);
        }

        public void Remove(string id)
        {
            Edit(id, null);
        }

        public string? Content(string id)
        {
            return Ghosts.Find(id)?.Data["content"]?.GetValue<string>();
        }

        public Task<JsonObject?> RequestVersionAsync(string id, int version, CancellationToken cancellationToken)
        {
            return Channel.RequestVersionAsync(id, version, cancellationToken);
        }

        public IReadOnlyList<RejectedChange> Rejected()
        {
            lock (_lock)
            {
                return [.. _rejected];
            }
        }

        public IReadOnlyList<string> Dropped()
        {
            lock (_lock)
            {
                return [.. _dropped];
            }
        }

        public static async Task WaitUntilAsync(Func<bool> condition, string what)
        {
            Stopwatch watch = Stopwatch.StartNew();
            while (!condition())
            {
                if (watch.Elapsed > _timeout)
                {
                    throw new TimeoutException($"Timed out waiting until {what}");
                }

                await Task.Delay(20);
            }
        }

        public async ValueTask DisposeAsync()
        {
            await DisconnectAsync();
        }

        private BucketChannel Channel => _notes ?? throw new InvalidOperationException("Connect first.");

        private static void Queue(BucketChannel notes, string id, string? content)
        {
            if (content is null)
            {
                notes.QueueRemove(id);
                return;
            }

            notes.QueueModify(id, current =>
            {
                JsonObject data = (JsonObject?)current?.DeepClone() ?? [];
                data["content"] = content;
                return data;
            });
        }

        private void Edit(string id, string? content)
        {
            if (_notes is { } notes)
            {
                Queue(notes, id, content);
            }
            else
            {
                if (!_offlineEdits.ContainsKey(id))
                {
                    _offline.Add(id);
                }

                _offlineEdits[id] = content;
            }
        }
    }

    /// <summary>Ghosts the test can read while the client writes them from its own thread.</summary>
    public sealed class LockedGhostStore : IGhostStore
    {
        private readonly InMemoryGhostStore _ghosts = new();
        private readonly object _lock = new();

        public string? ChangeVersion
        {
            get { lock (_lock) { return _ghosts.ChangeVersion; } }
            set { lock (_lock) { _ghosts.ChangeVersion = value; } }
        }

        public IReadOnlyCollection<string> Ids
        {
            get { lock (_lock) { return [.. _ghosts.Ids]; } }
        }

        public Ghost? Find(string id)
        {
            lock (_lock)
            {
                return _ghosts.Find(id);
            }
        }

        public void Put(Ghost ghost)
        {
            lock (_lock)
            {
                _ghosts.Put(ghost);
            }
        }

        public void Remove(string id)
        {
            lock (_lock)
            {
                _ghosts.Remove(id);
            }
        }

        public void Clear()
        {
            lock (_lock)
            {
                _ghosts.Clear();
            }
        }
    }
}
