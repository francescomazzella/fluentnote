using Simplenote.Server.Storage;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace Simplenote.Server.Sync
{
    /// <summary>
    /// One client's WebSocket. Messages are &lt;channel&gt;:&lt;command&gt;:&lt;data&gt;, one bucket per channel
    /// (init, i, cv, c and e), plus h:&lt;n&gt; heartbeats.
    /// </summary>
    public sealed class SyncConnection(WebSocket socket, string appId, SyncHub hub, ServerStore store, ServerOptions options, ILogger logger)
    {
        private const int MaxIndexPage = 100;

        private readonly Channel<string> _outgoing = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
        private readonly Dictionary<int, Subscription> _channels = [];

        public void Send(string message)
        {
            _ = _outgoing.Writer.TryWrite(message);
        }

        public async Task RunAsync(CancellationToken cancellationToken)
        {
            Task writer = WriteAsync(cancellationToken);
            try
            {
                while (await ReceiveAsync(cancellationToken) is { } message)
                {
                    await HandleAsync(message);
                }
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
            {
                // The client went away
            }
            finally
            {
                foreach (Subscription subscription in _channels.Values)
                {
                    hub.Remove(subscription);
                }

                _ = _outgoing.Writer.TryComplete();
                await writer.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }

        private static JsonObject? ParseObject(string json)
        {
            try
            {
                return JsonNode.Parse(json) as JsonObject;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static string? Text(JsonNode? node)
        {
            return node is JsonValue value && value.TryGetValue(out string? text) ? text : null;
        }

        private async Task HandleAsync(string message)
        {
            int separator = message.IndexOf(':', StringComparison.Ordinal);
            if (separator < 0)
            {
                return;
            }

            string prefix = message[..separator];
            string rest = message[(separator + 1)..];
            if (prefix == "h")
            {
                Send("h:" + rest);
                return;
            }

            if (!int.TryParse(prefix, NumberStyles.None, CultureInfo.InvariantCulture, out int channel))
            {
                return;
            }

            separator = rest.IndexOf(':', StringComparison.Ordinal);
            string command = separator < 0 ? rest : rest[..separator];
            string data = separator < 0 ? string.Empty : rest[(separator + 1)..];

            if (command == "init")
            {
                Initialize(channel, data);
                return;
            }

            if (!_channels.TryGetValue(channel, out Subscription? subscription))
            {
                return;
            }

            switch (command)
            {
                case "i":
                    // <include data>:<mark>:<since>:<limit>
                    string[] parts = data.Split(':');
                    string? mark = parts.Length > 1 && parts[1].Length > 0 ? parts[1] : null;
                    int limit = parts.Length > 3 && int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out int requested) ? requested : MaxIndexPage;
                    await hub.SendIndexPageAsync(subscription, mark, Math.Clamp(limit, 1, MaxIndexPage));
                    break;
                case "cv":
                    await hub.CatchUpAsync(subscription, data);
                    break;
                case "c":
                    foreach (JsonObject change in ParseChanges(data))
                    {
                        await hub.ApplyAsync(subscription, change);
                    }

                    break;
                case "e":
                    hub.SendVersion(subscription, data);
                    break;
                default:
                    break;
            }
        }

        private void Initialize(int channel, string data)
        {
            JsonObject? init = ParseObject(data);
            string? bucket = Text(init?["name"]);
            string? token = Text(init?["token"]);
            string clientId = Text(init?["clientid"]) ?? string.Empty;
            string? initAppId = Text(init?["app_id"]);

            string? user = token is null ? null : store.FindTokenUser(token);
            if (user is null || string.IsNullOrEmpty(bucket) || (initAppId is not null && initAppId != appId))
            {
                Send(string.Create(CultureInfo.InvariantCulture, $"{channel}:auth:") + """{"msg":"Token invalid","code":401}""");
                return;
            }

            if (_channels.Remove(channel, out Subscription? previous))
            {
                hub.Remove(previous);
            }

            Subscription subscription = new(this, channel, new BucketKey(appId, user, bucket), clientId);
            _channels[channel] = subscription;
            hub.Add(subscription);
            subscription.Send("auth", user);
        }

        private IEnumerable<JsonObject> ParseChanges(string data)
        {
            JsonNode? node;
            try
            {
                node = JsonNode.Parse(data);
            }
            catch (JsonException ex)
            {
                Log.UnreadableChange(logger, ex);
                yield break;
            }

            if (node is JsonObject single)
            {
                yield return single;
            }
            else if (node is JsonArray changes)
            {
                foreach (JsonObject change in changes.OfType<JsonObject>())
                {
                    yield return change;
                }
            }
        }

        private async Task<string?> ReceiveAsync(CancellationToken cancellationToken)
        {
            // Room for a full object sent again after an error, plus its diff
            int limit = (options.MaxObjectBytes * 3) + (64 * 1024);
            byte[] buffer = new byte[16 * 1024];
            using MemoryStream message = new();

            ValueWebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer.AsMemory(), cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, cancellationToken);
                    return null;
                }

                message.Write(buffer, 0, result.Count);
                if (message.Length > limit)
                {
                    await socket.CloseOutputAsync(WebSocketCloseStatus.MessageTooBig, null, cancellationToken);
                    return null;
                }
            }
            while (!result.EndOfMessage);

            return Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
        }

        private async Task WriteAsync(CancellationToken cancellationToken)
        {
            await foreach (string message in _outgoing.Reader.ReadAllAsync(cancellationToken))
            {
                if (socket.State != WebSocketState.Open)
                {
                    return;
                }

                await socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
            }
        }
    }
}
