using Simplenote.Sync.Diff;
using Simplenote.Sync.Storage;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace Simplenote.Sync.Protocol
{
    public sealed class BucketChannel(int number, string bucketName, string appId, string token, string clientId, IGhostStore store)
    {
        private const int IndexPageSize = 10;

        private const int InvalidVersion = 405;
        private const int DuplicateChange = 409;
        private const int EmptyChange = 412;
        private const int InvalidDiff = 440;
        private const int NotFound = 404;

        private HashSet<string>? _indexedIds;

        // Builds an object's new data from its ghost; null means remove it
        private readonly ConcurrentDictionary<string, Func<JsonObject?, JsonObject?>> _pending = new();
        private readonly Channel<bool> _outgoingSignal = Channel.CreateUnbounded<bool>();
        private readonly ConcurrentDictionary<string, OutgoingChange> _inFlight = new();

        // Objects with local changes the server hasn't acknowledged yet, queued or sent: what's left to sync
        private readonly ConcurrentDictionary<string, bool> _unsent = new();

        // Versions asked for with RequestVersionAsync, by "id.version"; answered without touching the ghosts
        private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonObject?>> _versionRequests = new();
        private readonly ConcurrentQueue<string> _versionsToAsk = new();

        // Versions asked for to catch up with a change that didn't apply to the ghost; these replace the ghost
        private readonly HashSet<string> _recovering = [];

        private bool _ready;

        public event EventHandler<IReadOnlyList<SimperiumObject>>? ObjectsReceived;
        public event EventHandler<IReadOnlyList<string>>? ObjectsRemoved;
        public event EventHandler? IndexCompleted;
        public event EventHandler? Unauthorized;
        public event EventHandler<string>? LocalChangeDropped;

        /// <summary>Raised (on any thread) when <see cref="UnsentCount"/> or <see cref="IsDownloading"/> changes.</summary>
        public event EventHandler? StateChanged;

        /// <summary>The server refused a local change; it stays local until it's changed and sent again.</summary>
        public event EventHandler<RejectedChange>? ChangeRejected;

        public int Number { get; } = number;

        public int UnsentCount => _unsent.Count;

        /// <summary>Whether the whole bucket is being downloaded (the index), as on the first sync.</summary>
        public bool IsDownloading { get; private set; }

        public void QueueModify(string id, Func<JsonObject?, JsonObject> build)
        {
            _pending[id] = build;

            // Counted as unsent only if it differs from what the server has, so queueing every note at start
            // (most unchanged) doesn't count them all while offline
            JsonObject? ghost = store.Find(id)?.Data;
            MarkUnsent(id, JsonDiff.CreateObjectDiff(ghost ?? [], build(ghost)).Count > 0);
            _outgoingSignal.Writer.TryWrite(true);
        }

        /// <summary>Deletes the object on the server. Nothing is sent if the server never had it.</summary>
        public void QueueRemove(string id)
        {
            _pending[id] = _ => null;
            MarkUnsent(id, store.Find(id) is not null);
            _outgoingSignal.Writer.TryWrite(true);
        }

        /// <summary>
        /// An earlier version of an object from the server, for its history; null if the server doesn't have it
        /// (any more). Waits while offline, and is asked again after reconnecting, until cancelled.
        /// </summary>
        public async Task<JsonObject?> RequestVersionAsync(string id, int version, CancellationToken cancellationToken)
        {
            string key = string.Create(CultureInfo.InvariantCulture, $"{id}.{version}");
            TaskCompletionSource<JsonObject?> request = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<JsonObject?> pending = _versionRequests.GetOrAdd(key, request);
            if (pending == request)
            {
                _versionsToAsk.Enqueue(key);
                _outgoingSignal.Writer.TryWrite(true);
            }

            using CancellationTokenRegistration registration = cancellationToken.Register(() =>
            {
                if (_versionRequests.TryRemove(new KeyValuePair<string, TaskCompletionSource<JsonObject?>>(key, pending)))
                {
                    _ = pending.TrySetCanceled(cancellationToken);
                }
            });
            return await pending.Task.ConfigureAwait(false);
        }

        public async Task WaitForOutgoingAsync(CancellationToken cancellationToken)
        {
            await _outgoingSignal.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        }

        public IReadOnlyList<string> TakeOutgoing()
        {
            if (!_ready)
            {
                return [];
            }

            List<string> messages = [];
            while (_versionsToAsk.TryDequeue(out string? version))
            {
                if (_versionRequests.ContainsKey(version))
                {
                    messages.Add($"{Number}:e:{version}");
                }
            }

            List<string> forgotten = [];
            foreach (string id in _pending.Keys)
            {
                if (_inFlight.ContainsKey(id) || !_pending.TryRemove(id, out Func<JsonObject?, JsonObject?>? build))
                {
                    continue;
                }

                Ghost? ghost = store.Find(id);
                if (build(ghost?.Data) is not { } data)
                {
                    if (ghost is null)
                    {
                        // The server never had it: report it removed right away
                        forgotten.Add(id);
                        Settle(id);
                    }
                    else
                    {
                        OutgoingChange removal = new(new JsonObject { ["id"] = id, ["o"] = "-", ["ccid"] = Guid.NewGuid().ToString() }, [], SentFull: false);
                        _inFlight[id] = removal;
                        messages.Add(removal.ToMessage(Number));
                    }

                    continue;
                }

                JsonObject diff = JsonDiff.CreateObjectDiff(ghost?.Data ?? [], data);
                if (diff.Count == 0)
                {
                    Settle(id);
                    continue;
                }

                JsonObject change = new()
                {
                    ["id"] = id,
                    ["o"] = "M",
                    ["ccid"] = Guid.NewGuid().ToString(),
                    ["v"] = diff,
                };

                if (ghost is { Version: > 0 })
                {
                    change["sv"] = ghost.Version;
                }

                OutgoingChange outgoing = new(change, data, SentFull: false);
                _inFlight[id] = outgoing;
                messages.Add(outgoing.ToMessage(Number));
            }

            RaiseRemoved(forgotten);
            return messages;
        }

        public string CreateInitMessage()
        {
            InitMessage init = new(bucketName, clientId, "1.1", token, appId, "simplenote-windows", "1.0");
            return $"{Number}:init:{JsonSerializer.Serialize(init, ProtocolJsonContext.Default.InitMessage)}";
        }

        public IReadOnlyList<string> Handle(string message)
        {
            int separator = message.IndexOf(':', StringComparison.Ordinal);
            string command = separator < 0 ? message : message[..separator];
            string data = separator < 0 ? string.Empty : message[(separator + 1)..];

            return command switch
            {
                "auth" => HandleAuth(data),
                "i" => HandleIndexPage(data),
                "cv" => HandleChangeVersion(data),
                "c" => HandleChanges(data),
                "e" => HandleVersion(data),
                _ => [],
            };
        }

        private static SimperiumObject ToObject(string id, int version, JsonObject data, JsonObject? previous, bool isAcknowledgement)
        {
            return new SimperiumObject(id, version, ToElement(data), previous is null ? null : ToElement(previous), isAcknowledgement);
        }

        private static JsonElement ToElement(JsonObject data)
        {
            using JsonDocument document = JsonDocument.Parse(data.ToJsonString());
            return document.RootElement.Clone();
        }

        private IEnumerable<string> ResendInFlight()
        {
            return [.. _inFlight.Values.Select(change => change.ToMessage(Number))];
        }

        private string[] HandleAuth(string data)
        {
            if (data.StartsWith('{'))
            {
                Unauthorized?.Invoke(this, EventArgs.Empty);
                return [];
            }

            // A new connection: what the last one asked for won't be answered, so ask again
            _recovering.Clear();
            _versionsToAsk.Clear();
            foreach (string version in _versionRequests.Keys)
            {
                _versionsToAsk.Enqueue(version);
            }

            if (store.ChangeVersion is not { } changeVersion)
            {
                return StartIndex();
            }

            _ready = true;
            return [$"{Number}:cv:{changeVersion}", .. ResendInFlight(), .. TakeOutgoing()];
        }

        private string[] HandleChangeVersion(string data)
        {
            if (data == "?")
            {
                store.ChangeVersion = null;
                return StartIndex();
            }

            return [];
        }

        private string[] StartIndex()
        {
            SetDownloading(true);
            _ready = false;
            _indexedIds = [];
            return [CreateIndexRequest(mark: null)];
        }

        private string[] HandleIndexPage(string data)
        {
            IndexPage page = JsonSerializer.Deserialize(data, ProtocolJsonContext.Default.IndexPage)
                ?? throw new JsonException("Empty index page.");

            List<SimperiumObject> received = [];
            foreach (IndexEntry entry in page.Index ?? [])
            {
                JsonObject objectData = JsonNode.Parse(entry.D.GetRawText()) as JsonObject ?? [];
                Ghost? previous = store.Find(entry.Id);
                store.Put(new Ghost(entry.Id, entry.V, objectData));
                _indexedIds?.Add(entry.Id);
                received.Add(ToObject(entry.Id, entry.V, objectData, previous?.Data, false));
            }

            Raise(received);

            if (!string.IsNullOrEmpty(page.Mark))
            {
                return [CreateIndexRequest(page.Mark)];
            }

            if (_indexedIds is not null)
            {
                string[] stale = [.. store.Ids.Where(id => !_indexedIds.Contains(id))];
                foreach (string id in stale)
                {
                    store.Remove(id);
                }

                RaiseRemoved(stale);
                _indexedIds = null;
            }

            store.ChangeVersion = page.Current;
            SetDownloading(false);
            IndexCompleted?.Invoke(this, EventArgs.Empty);

            _ready = true;
            return [.. ResendInFlight(), .. TakeOutgoing()];
        }

        private string[] HandleChanges(string data)
        {
            JsonArray changes = JsonNode.Parse(data) as JsonArray ?? throw new JsonException("Changes must be an array.");
            List<SimperiumObject> received = [];
            List<string> removed = [];
            List<string> replies = [];

            foreach (JsonObject change in changes.OfType<JsonObject>())
            {
                string id = change["id"]?.GetValue<string>() ?? string.Empty;
                bool ack = IsAcknowledgement(change, id);

                if (change["error"] is { } error)
                {
                    if (ack)
                    {
                        HandleError(id, error.GetValue<int>(), replies, removed);
                    }

                    continue;
                }

                if (id.Length > 0)
                {
                    switch (change["o"]?.GetValue<string>())
                    {
                        case "-":
                            store.Remove(id);
                            removed.Add(id);
                            break;
                        case "M":
                            ApplyModify(change, id, ack, received, replies);
                            break;
                        default:
                            break;
                    }

                    if (ack)
                    {
                        Settle(id);
                    }
                }

                if (change["cv"]?.GetValue<string>() is { } changeVersion)
                {
                    store.ChangeVersion = changeVersion;
                }
            }

            Raise(received);
            RaiseRemoved(removed);
            replies.AddRange(TakeOutgoing());
            return [.. replies];
        }

        private bool IsAcknowledgement(JsonObject change, string id)
        {
            return _inFlight.TryGetValue(id, out OutgoingChange? sent)
                && change["ccids"] is JsonArray ccids
                && ccids.Any(ccid => ccid?.GetValue<string>() == sent.Ccid);
        }

        private void HandleError(string id, int code, List<string> replies, List<string> removed)
        {
            OutgoingChange sent = _inFlight[id];
            switch (code)
            {
                case NotFound when sent.IsRemoval:
                    // Already gone on the server: forget it here too
                    Settle(id);
                    store.Remove(id);
                    removed.Add(id);
                    break;
                case InvalidVersion or InvalidDiff when sent.Superseded:
                    Settle(id);
                    LocalChangeDropped?.Invoke(this, id);
                    break;
                case InvalidVersion or InvalidDiff when !sent.SentFull:
                    OutgoingChange full = sent with { SentFull = true };
                    _inFlight[id] = full;
                    replies.Add(full.ToMessage(Number));
                    break;
                case DuplicateChange or EmptyChange:
                    Settle(id);
                    break;
                default:
                    Settle(id);
                    ChangeRejected?.Invoke(this, new RejectedChange(id, code));
                    break;
            }
        }

        private void ApplyModify(JsonObject change, string id, bool acknowledges, List<SimperiumObject> received, List<string> replies)
        {
            int endVersion = change["ev"]?.GetValue<int>() ?? 0;
            int? sourceVersion = change["sv"]?.GetValue<int>();
            Ghost? ghost = store.Find(id);

            JsonObject? previous = ghost?.Data;
            if (_inFlight.TryGetValue(id, out OutgoingChange? sent))
            {
                if (acknowledges)
                {
                    previous = sent.Data;
                }
                else
                {
                    _inFlight[id] = sent with { Superseded = true };
                }
            }

            JsonObject? source = (ghost, sourceVersion) switch
            {
                (null, null) => [],
                ({ } known, { } version) when known.Version == version => known.Data,
                _ => null,
            };

            if (source is not null && change["v"] is JsonObject diff)
            {
                try
                {
                    JsonObject patched = JsonDiff.ApplyObjectDiff(source, diff);
                    store.Put(new Ghost(id, endVersion, patched));
                    received.Add(ToObject(id, endVersion, patched, previous, acknowledges));
                    return;
                }
                catch (Exception ex) when (ex is FormatException or InvalidOperationException)
                {
                }
            }

            string key = string.Create(CultureInfo.InvariantCulture, $"{id}.{endVersion}");
            _ = _recovering.Add(key);
            replies.Add($"{Number}:e:{key}");
        }

        private string[] HandleVersion(string data)
        {
            int newline = data.IndexOf('\n', StringComparison.Ordinal);
            if (newline < 0)
            {
                return [];
            }

            string header = data[..newline];
            bool recovering = _recovering.Remove(header);
            JsonObject? objectData = data[(newline + 1)..] == "?" ? null : JsonNode.Parse(data[(newline + 1)..])?["data"] as JsonObject;

            if (_versionRequests.TryRemove(header, out TaskCompletionSource<JsonObject?>? request))
            {
                _ = request.TrySetResult((JsonObject?)objectData?.DeepClone());
            }

            // Only a version asked for to catch up replaces the ghost, never one from the history
            if (recovering && objectData is not null)
            {
                int dot = header.LastIndexOf('.');
                string id = header[..dot];
                int version = int.Parse(header[(dot + 1)..], NumberStyles.None, CultureInfo.InvariantCulture);
                JsonObject copy = (JsonObject)objectData.DeepClone();
                Ghost? previous = store.Find(id);
                store.Put(new Ghost(id, version, copy));
                Raise([ToObject(id, version, copy, previous?.Data, false)]);
            }

            return [];
        }

        private void MarkUnsent(string id, bool hasChanges)
        {
            if (hasChanges ? _unsent.TryAdd(id, true) : (!_inFlight.ContainsKey(id) && _unsent.TryRemove(id, out _)))
            {
                StateChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        // The object's change is done with (acknowledged, refused or not needed): no longer unsent, unless it was
        // changed again since
        private void Settle(string id)
        {
            _ = _inFlight.TryRemove(id, out _);
            if (!_pending.ContainsKey(id) && _unsent.TryRemove(id, out _))
            {
                StateChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private void SetDownloading(bool downloading)
        {
            if (IsDownloading != downloading)
            {
                IsDownloading = downloading;
                StateChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private void Raise(List<SimperiumObject> objects)
        {
            if (objects.Count > 0)
            {
                ObjectsReceived?.Invoke(this, objects);
            }
        }

        private void RaiseRemoved(IReadOnlyList<string> ids)
        {
            if (ids.Count > 0)
            {
                ObjectsRemoved?.Invoke(this, ids);
            }
        }

        private string CreateIndexRequest(string? mark)
        {
            // i:<include data>:<mark>:<since>:<limit>
            return $"{Number}:i:1:{mark}::{IndexPageSize}";
        }

        private sealed record OutgoingChange(JsonObject Change, JsonObject Data, bool SentFull, bool Superseded = false)
        {
            public string Ccid => Change["ccid"]!.GetValue<string>();

            public bool IsRemoval => Change["o"]?.GetValue<string>() == "-";

            public string ToMessage(int channel)
            {
                JsonObject message = (JsonObject)Change.DeepClone();
                if (SentFull)
                {
                    message["d"] = Data.DeepClone();
                }

                return $"{channel}:c:{message.ToJsonString()}";
            }
        }
    }
}
