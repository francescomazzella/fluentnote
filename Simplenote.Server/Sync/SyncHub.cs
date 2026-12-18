using Simplenote.Server.Storage;
using Simplenote.Sync.Diff;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Simplenote.Server.Sync
{
    /// <summary>One channel of a connection, signed in to one bucket.</summary>
    public sealed class Subscription(SyncConnection connection, int channel, BucketKey key, string clientId)
    {
        public BucketKey Key { get; } = key;

        public string ClientId { get; } = clientId;

        /// <summary>Whether the client has caught up, so new changes are sent to it as they happen (set under the bucket's lock).</summary>
        public bool IsLive { get; set; }

        /// <summary>The bucket's change version when the client started reading the index.</summary>
        public long IndexStart { get; set; }

        public void Send(string command, string data)
        {
            connection.Send(string.Create(CultureInfo.InvariantCulture, $"{channel}:{command}:{data}"));
        }
    }

    /// <summary>
    /// Applies changes to buckets one at a time and sends each to every device signed in to the bucket. A device
    /// gets live changes only once it has caught up (by reading the index, or the changes since its change version),
    /// so it always sees a bucket's changes in order.
    /// </summary>
    public sealed class SyncHub(ServerStore store, ServerOptions options)
    {
        private const int CatchUpBatch = 50;

        private const int BadRequest = 400;
        private const int NotFound = 404;
        private const int InvalidVersion = 405;
        private const int DuplicateChange = 409;
        private const int EmptyChange = 412;
        private const int TooLarge = 413;
        private const int InvalidDiff = 440;

        private readonly ConcurrentDictionary<BucketKey, SemaphoreSlim> _locks = new();
        private readonly ConcurrentDictionary<BucketKey, ConcurrentDictionary<Subscription, bool>> _subscribers = new();

        public void Add(Subscription subscription)
        {
            _subscribers.GetOrAdd(subscription.Key, _ => new()).TryAdd(subscription, true);
        }

        public void Remove(Subscription subscription)
        {
            if (_subscribers.TryGetValue(subscription.Key, out ConcurrentDictionary<Subscription, bool>? subscribers))
            {
                _ = subscribers.TryRemove(subscription, out _);
            }
        }

        /// <summary>Answers i:&lt;data&gt;:&lt;mark&gt;:&lt;since&gt;:&lt;limit&gt; with a page of objects; after the last page, the client is live.</summary>
        public async Task SendIndexPageAsync(Subscription subscription, string? mark, int limit)
        {
            await LockAsync(subscription.Key, () =>
            {
                if (string.IsNullOrEmpty(mark))
                {
                    subscription.IndexStart = store.CurrentChangeVersion(subscription.Key);
                }

                IReadOnlyList<StoredObject> objects = store.ListObjects(subscription.Key, mark, limit + 1);
                bool hasMore = objects.Count > limit;
                JsonArray index = [.. objects.Take(limit).Select(item => new JsonObject { ["id"] = item.Id, ["v"] = item.Version, ["d"] = item.Data })];
                JsonObject page = new()
                {
                    ["index"] = index,
                    ["current"] = Cv(hasMore ? subscription.IndexStart : store.CurrentChangeVersion(subscription.Key)),
                };

                if (hasMore)
                {
                    page["mark"] = objects[limit - 1].Id;
                }

                subscription.Send("i", page.ToJsonString());

                if (!hasMore)
                {
                    // Changes made while the pages were read, to objects already sent
                    SendChanges(subscription, store.ChangesSince(subscription.Key, subscription.IndexStart));
                    subscription.IsLive = true;
                }
            });
        }

        /// <summary>Answers cv:&lt;version&gt; with the changes since then, or cv:? if the server doesn't know that version.</summary>
        public async Task CatchUpAsync(Subscription subscription, string changeVersion)
        {
            await LockAsync(subscription.Key, () =>
            {
                long current = store.CurrentChangeVersion(subscription.Key);
                if (!long.TryParse(changeVersion, NumberStyles.None, CultureInfo.InvariantCulture, out long since) || since > current)
                {
                    subscription.Send("cv", "?");
                    return;
                }

                SendChanges(subscription, store.ChangesSince(subscription.Key, since));
                subscription.IsLive = true;
            });
        }

        /// <summary>Answers e:&lt;id&gt;.&lt;version&gt; with that version's data, or ? if there's no such version.</summary>
        public void SendVersion(Subscription subscription, string request)
        {
            int dot = request.LastIndexOf('.');
            if (dot <= 0 || !int.TryParse(request[(dot + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int version))
            {
                return;
            }

            JsonObject? data = store.FindVersion(subscription.Key, request[..dot], version);
            subscription.Send("e", request + "\n" + (data is null ? "?" : new JsonObject { ["data"] = data }.ToJsonString()));
        }

        /// <summary>Applies a c:{change} and sends the result to every live device, the sender included (that's its acknowledgement).</summary>
        public async Task ApplyAsync(Subscription subscription, JsonObject change)
        {
            await LockAsync(subscription.Key, () =>
            {
                string id = change["id"] is JsonValue idValue && idValue.TryGetValue(out string? text) ? text : string.Empty;
                string ccid = change["ccid"] is JsonValue ccidValue && ccidValue.TryGetValue(out string? ccidText) ? ccidText : string.Empty;

                (JsonObject? result, int error) = Apply(subscription, change, id, ccid);
                if (result is null)
                {
                    JsonObject rejection = new() { ["id"] = id, ["ccids"] = new JsonArray(ccid), ["error"] = error };
                    subscription.Send("c", new JsonArray(rejection).ToJsonString());
                    return;
                }

                string message = new JsonArray(result).ToJsonString();
                foreach (Subscription other in _subscribers.GetValueOrDefault(subscription.Key)?.Keys ?? [])
                {
                    if (other.IsLive || other == subscription)
                    {
                        other.Send("c", message);
                    }
                }
            });
        }

        private static string Cv(long sequence)
        {
            return sequence.ToString(CultureInfo.InvariantCulture);
        }

        private static void SendChanges(Subscription subscription, IReadOnlyList<StoredChange> changes)
        {
            foreach (StoredChange[] batch in changes.Chunk(CatchUpBatch))
            {
                JsonArray array = [.. batch.Select(stored =>
                {
                    JsonObject change = (JsonObject)stored.Change.DeepClone();
                    change["cv"] = Cv(stored.Sequence);
                    return change;
                })];
                subscription.Send("c", array.ToJsonString());
            }
        }

        private (JsonObject? Result, int Error) Apply(Subscription subscription, JsonObject change, string id, string ccid)
        {
            BucketKey key = subscription.Key;
            string? operation = change["o"] is JsonValue value && value.TryGetValue(out string? text) ? text : null;
            if (id.Length is 0 or > 256 || ccid.Length is 0 or > 256 || operation is not ("M" or "-"))
            {
                return (null, BadRequest);
            }

            if (store.HasChange(key, ccid))
            {
                return (null, DuplicateChange);
            }

            StoredObject? existing = store.FindObject(key, id);
            int endVersion = (existing?.Version ?? 0) + 1;
            JsonObject result = new()
            {
                ["clientid"] = subscription.ClientId,
                ["id"] = id,
                ["o"] = operation,
                ["ev"] = endVersion,
                ["ccids"] = new JsonArray(ccid),
            };

            JsonObject? data = null;
            if (operation == "-")
            {
                if (existing is null)
                {
                    return (null, NotFound);
                }
            }
            else
            {
                (data, int error) = NewData(change, existing);
                if (data is null)
                {
                    return (null, error);
                }

                if (Encoding.UTF8.GetByteCount(data.ToJsonString()) > options.MaxObjectBytes)
                {
                    return (null, TooLarge);
                }

                JsonObject diff = JsonDiff.CreateObjectDiff(existing?.Data ?? [], data);
                if (diff.Count == 0)
                {
                    return (null, EmptyChange);
                }

                if (existing is not null)
                {
                    result["sv"] = existing.Version;
                }

                result["v"] = diff;
            }

            long sequence = store.SaveChange(key, id, endVersion, data, ccid, result);
            result["cv"] = Cv(sequence);
            return (result, 0);
        }

        /// <summary>The object after the change: its full data ("d", sent again after an error), or the diff applied to the version it was made from.</summary>
        private static (JsonObject? Data, int Error) NewData(JsonObject change, StoredObject? existing)
        {
            if (change["d"] is JsonObject full)
            {
                return ((JsonObject)full.DeepClone(), 0);
            }

            if (change["v"] is not JsonObject diff)
            {
                return (null, BadRequest);
            }

            int? sourceVersion = change["sv"] is JsonValue value && value.TryGetValue(out int version) ? version : null;
            if (sourceVersion != existing?.Version)
            {
                return (null, InvalidVersion);
            }

            try
            {
                return (JsonDiff.ApplyObjectDiff((JsonObject?)existing?.Data.DeepClone() ?? [], diff), 0);
            }
            catch (Exception ex) when (ex is FormatException or InvalidOperationException or InvalidCastException or ArgumentException)
            {
                return (null, InvalidDiff);
            }
        }

        private async Task LockAsync(BucketKey key, Action action)
        {
            SemaphoreSlim gate = _locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                action();
            }
            finally
            {
                _ = gate.Release();
            }
        }
    }
}
