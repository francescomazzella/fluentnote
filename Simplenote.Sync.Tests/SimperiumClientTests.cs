using Simplenote.Sync.Protocol;
using Simplenote.Sync.Storage;
using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Threading.Channels;

namespace Simplenote.Sync.Tests
{
    public sealed class SimperiumClientTests
    {
        private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(15);

        [Fact]
        public async Task SignsInEveryChannelOnConnecting()
        {
            ScriptedTransport transport = new();
            await using Running running = Start(() => transport, Channel(0, "note"), Channel(1, "tag"));

            string first = await transport.NextSentAsync();
            string second = await transport.NextSentAsync();
            Assert.StartsWith("0:init:", first, StringComparison.Ordinal);
            Assert.StartsWith("1:init:", second, StringComparison.Ordinal);
            Assert.Contains("\"name\":\"tag\"", second, StringComparison.Ordinal);
        }

        [Fact]
        public async Task ConnectedOnTheFirstMessageAndRoutedByChannel()
        {
            ScriptedTransport transport = new();
            BucketChannel notes = Channel(0, "note");
            int connected = 0;
            await using Running running = Start(() => transport, client => client.Connected += (_, _) => connected++, notes);
            _ = await transport.NextSentAsync();

            transport.Receive("0:auth:me@example.com");
            Assert.Equal("0:i:1:::10", await transport.NextSentAsync());
            Assert.Equal(1, connected);
        }

        [Fact]
        public async Task HeartbeatsWhenTheConnectionIsQuiet()
        {
            ScriptedTransport transport = new();
            await using Running running = Start(() => transport, Channel(0, "note"));
            _ = await transport.NextSentAsync();
            transport.Receive("h:5");

            Stopwatch watch = Stopwatch.StartNew();
            Assert.Equal("h:6", await transport.NextSentAsync());
            Assert.InRange(watch.Elapsed.TotalSeconds, 3, 8);
        }

        [Fact]
        public async Task ReconnectsAfterTheServerCloses()
        {
            Queue<ScriptedTransport> transports = new([new ScriptedTransport(), new ScriptedTransport()]);
            List<ScriptedTransport> made = [];
            int disconnected = 0;
            await using Running running = Start(() => { ScriptedTransport next = transports.Dequeue(); made.Add(next); return next; },
                client => client.Disconnected += (_, _) => disconnected++, Channel(0, "note"));
            _ = await made[0].NextSentAsync();
            made[0].Receive("h:1");
            made[0].Close();

            await WaitUntilAsync(() => made.Count == 2);
            Assert.StartsWith("0:init:", await made[1].NextSentAsync(), StringComparison.Ordinal);
            Assert.Equal(1, disconnected);
        }

        [Fact]
        public async Task RetryNowSkipsTheWait()
        {
            int attempts = 0;
            await using Running running = Start(() => { attempts++; return new ScriptedTransport(new IOException("down")); }, Channel(0, "note"));
            await WaitUntilAsync(() => attempts == 1);

            Stopwatch watch = Stopwatch.StartNew();
            running.Client.RetryNow();
            await WaitUntilAsync(() => attempts == 2);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"Retried after {watch.Elapsed}");
        }

        [Fact]
        public async Task EachFailedAttemptIsReportedWithItsKind()
        {
            List<SyncProblem> problems = [];
            Exception[] failures =
            [
                new WebSocketException("unreachable"),
                new HttpRequestException("busy", null, HttpStatusCode.ServiceUnavailable),
                new WebSocketException("tls", new AuthenticationException("bad certificate")),
            ];
            int attempt = 0;
            await using Running running = Start(() => new ScriptedTransport(failures[Math.Min(attempt++, failures.Length - 1)]),
                client => client.Failed += (_, problem) => { lock (problems) { problems.Add(problem); } }, Channel(0, "note"));

            for (int i = 1; i <= 3; i++)
            {
                await WaitUntilAsync(() => { lock (problems) { return problems.Count >= i; } });
                running.Client.RetryNow();
            }

            lock (problems)
            {
                Assert.Equal([SyncProblemKind.Offline, SyncProblemKind.ServerError, SyncProblemKind.InsecureConnection], problems.Take(3).Select(problem => problem.Kind));
                Assert.Equal(503, problems[1].StatusCode);
            }
        }

        [Fact]
        public async Task StopsWhenCancelled()
        {
            ScriptedTransport transport = new();
            Running running = Start(() => transport, Channel(0, "note"));
            _ = await transport.NextSentAsync();
            await running.DisposeAsync();
            Assert.True(running.Task.IsCompletedSuccessfully);
        }

        private static BucketChannel Channel(int number, string bucket)
        {
            return new BucketChannel(number, bucket, "app", "token", "client", new InMemoryGhostStore());
        }

        private static Running Start(Func<ISimperiumTransport> transports, params BucketChannel[] channels)
        {
            return Start(transports, _ => { }, channels);
        }

        private static Running Start(Func<ISimperiumTransport> transports, Action<SimperiumClient> setUp, params BucketChannel[] channels)
        {
            SimperiumClient client = new("app", transports);
            setUp(client);
            CancellationTokenSource cancellation = new();
            return new Running(client, client.RunAsync(channels, cancellation.Token), cancellation);
        }

        private static async Task WaitUntilAsync(Func<bool> condition)
        {
            Stopwatch watch = Stopwatch.StartNew();
            while (!condition())
            {
                Assert.True(watch.Elapsed < _timeout, "Timed out");
                await Task.Delay(10);
            }
        }

        private sealed class Running(SimperiumClient client, Task task, CancellationTokenSource cancellation) : IAsyncDisposable
        {
            public SimperiumClient Client { get; } = client;

            public Task Task { get; } = task;

            public async ValueTask DisposeAsync()
            {
                await cancellation.CancelAsync();
                await Task.WaitAsync(_timeout);
                cancellation.Dispose();
            }
        }

        private sealed class ScriptedTransport(Exception? connectFailure = null) : ISimperiumTransport
        {
            private readonly Channel<string?> _incoming = System.Threading.Channels.Channel.CreateUnbounded<string?>();
            private readonly Channel<string> _sent = System.Threading.Channels.Channel.CreateUnbounded<string>();

            public void Receive(string message)
            {
                _ = _incoming.Writer.TryWrite(message);
            }

            public void Close()
            {
                _ = _incoming.Writer.TryWrite(null);
            }

            public async Task<string> NextSentAsync()
            {
                using CancellationTokenSource timeout = new(_timeout);
                return await _sent.Reader.ReadAsync(timeout.Token);
            }

            public Task ConnectAsync(Uri uri, CancellationToken cancellationToken)
            {
                return connectFailure is null ? Task.CompletedTask : Task.FromException(connectFailure);
            }

            public Task SendAsync(string message, CancellationToken cancellationToken)
            {
                _ = _sent.Writer.TryWrite(message);
                return Task.CompletedTask;
            }

            public async Task<string?> ReceiveAsync(CancellationToken cancellationToken)
            {
                return await _incoming.Reader.ReadAsync(cancellationToken);
            }

            public void Abort()
            {
                Close();
            }

            public ValueTask DisposeAsync()
            {
                return ValueTask.CompletedTask;
            }
        }
    }

    public sealed class SyncProblemTests
    {
        public static TheoryData<Exception, SyncProblemKind, int?> Failures()
        {
            return new()
            {
                { new WebSocketException("Unable to connect"), SyncProblemKind.Offline, null },
                { new IOException("reset"), SyncProblemKind.Offline, null },
                { new OperationCanceledException(), SyncProblemKind.Offline, null },
                { new HttpRequestException("no route"), SyncProblemKind.Offline, null },
                { new HttpRequestException("busy", null, HttpStatusCode.BadGateway), SyncProblemKind.ServerError, 502 },
                { new WebSocketException("wrapped", new HttpRequestException("x", null, HttpStatusCode.Forbidden)), SyncProblemKind.ServerError, 403 },
                { new WebSocketException("tls", new HttpRequestException("ssl", new AuthenticationException("cert"))), SyncProblemKind.InsecureConnection, null },
                { new System.Text.Json.JsonException("bad message"), SyncProblemKind.Unexpected, null },
                { new KeyNotFoundException("bug"), SyncProblemKind.Unexpected, null },
            };
        }

        [Theory]
        [MemberData(nameof(Failures))]
        public void FailuresAreSortedByWhatTheUserCanDo(Exception failure, SyncProblemKind kind, int? status)
        {
            SyncProblem problem = SyncProblem.FromException(failure);
            Assert.Equal(kind, problem.Kind);
            Assert.Equal(status, problem.StatusCode);
            Assert.Same(failure, problem.Exception);
        }
    }

    public sealed class SqliteGhostStoreTests : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), $"ghosts-{Guid.NewGuid():N}.db");

        [Fact]
        public void KeepsGhostsAndTheChangeVersionPerBucket()
        {
            using (SqliteGhostStore notes = new(_path, "note"))
            using (SqliteGhostStore tags = new(_path, "tag"))
            {
                notes.Put(new Ghost("a", 2, new System.Text.Json.Nodes.JsonObject { ["content"] = "é 😀" }));
                notes.ChangeVersion = "cv1";
                tags.Put(new Ghost("t", 1, []));

                Assert.Equal(["a"], notes.Ids);
                Assert.Equal(["t"], tags.Ids);
                Assert.Null(tags.ChangeVersion);
            }

            using SqliteGhostStore reopened = new(_path, "note");
            Ghost ghost = reopened.Find("a")!;
            Assert.Equal(2, ghost.Version);
            Assert.Equal("é 😀", ghost.Data["content"]!.GetValue<string>());
            Assert.Equal("cv1", reopened.ChangeVersion);

            reopened.Put(ghost with { Version = 3 });
            Assert.Equal(3, reopened.Find("a")!.Version);
            reopened.Remove("a");
            Assert.Null(reopened.Find("a"));
        }

        [Fact]
        public async Task CanBeReadWhileSyncWritesFromAnotherThread()
        {
            // The app reads a note's version (for its history) while sync writes ghosts on its own thread
            using SqliteGhostStore store = new(_path, "note");
            using CancellationTokenSource stop = new(TimeSpan.FromSeconds(3));
            Task writer = Task.Run(() =>
            {
                for (int i = 0; !stop.IsCancellationRequested; i++)
                {
                    store.Put(new Ghost($"n{i % 50}", i, new System.Text.Json.Nodes.JsonObject { ["content"] = new string('x', i % 500) }));
                    store.ChangeVersion = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }
            });
            Task reader = Task.Run(() =>
            {
                while (!stop.IsCancellationRequested)
                {
                    _ = store.Find("n7");
                    _ = store.Ids;
                }
            });

            await Task.WhenAll(writer, reader);
            Assert.NotNull(store.Find("n7"));
        }

        [Fact]
        public void ClearForgetsOnlyItsBucket()
        {
            using SqliteGhostStore notes = new(_path, "note");
            using SqliteGhostStore tags = new(_path, "tag");
            notes.Put(new Ghost("a", 1, []));
            notes.ChangeVersion = "cv";
            tags.Put(new Ghost("t", 1, []));

            notes.Clear();
            Assert.Empty(notes.Ids);
            Assert.Null(notes.ChangeVersion);
            Assert.Equal(["t"], tags.Ids);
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
}
