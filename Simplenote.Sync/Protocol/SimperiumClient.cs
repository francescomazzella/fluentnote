using Simplenote.Sync.Auth;
using System.Globalization;

namespace Simplenote.Sync.Protocol
{
    /// <summary>
    /// Keeps a connection to Simperium open: connects, initializes the channels, routes messages,
    /// sends heartbeats and reconnects after failures until cancelled
    /// </summary>
    public sealed class SimperiumClient(string appId, Func<ISimperiumTransport> transportFactory, SimperiumServer? server = null)
    {
        private static readonly TimeSpan _heartbeatInterval = TimeSpan.FromSeconds(4);
        private static readonly TimeSpan _connectionTimeout = TimeSpan.FromSeconds(12);
        private static readonly TimeSpan _minReconnectDelay = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan _maxReconnectDelay = TimeSpan.FromMinutes(1);

        private bool _hasConnected;
        private TaskCompletionSource _retry = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public event EventHandler? Connected;
        public event EventHandler? Disconnected;

        /// <summary>Raised each time connecting fails or an open connection ends with an error.</summary>
        public event EventHandler<SyncProblem>? Failed;

        public Uri SocketUri => new((server ?? SimperiumServer.Simplenote).SyncUri, $"{Uri.EscapeDataString(appId)}/websocket");

        /// <summary>Reconnects now instead of waiting out the delay after a failure.</summary>
        public void RetryNow()
        {
            _ = _retry.TrySetResult();
        }

        public async Task RunAsync(IReadOnlyList<BucketChannel> channels, CancellationToken cancellationToken)
        {
            TimeSpan reconnectDelay = _minReconnectDelay;
            while (!cancellationToken.IsCancellationRequested)
            {
                _hasConnected = false;
                try
                {
                    await RunConnectionAsync(channels, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }

                    Failed?.Invoke(this, SyncProblem.FromException(ex));
                }

                try
                {
                    if (_hasConnected)
                    {
                        reconnectDelay = _minReconnectDelay;
                    }

                    _retry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    try
                    {
                        Task delay = Task.Delay(reconnectDelay, cancellationToken);
                        _ = await Task.WhenAny(delay, _retry.Task).ConfigureAwait(false);
                        cancellationToken.ThrowIfCancellationRequested();
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }

                    reconnectDelay = TimeSpan.FromTicks(Math.Min(reconnectDelay.Ticks * 2, _maxReconnectDelay.Ticks));
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        private static IReadOnlyList<string> Route(string message, IReadOnlyList<BucketChannel> channels, ConnectionState state)
        {
            int separator = message.IndexOf(':', StringComparison.Ordinal);
            if (separator < 0)
            {
                return [];
            }

            string prefix = message[..separator];
            string body = message[(separator + 1)..];

            if (prefix == "h")
            {
                if (int.TryParse(body, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count))
                {
                    state.HeartbeatCount = count;
                }

                return [];
            }

            if (int.TryParse(prefix, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number))
            {
                foreach (BucketChannel channel in channels)
                {
                    if (channel.Number == number)
                    {
                        return channel.Handle(body);
                    }
                }
            }

            return [];
        }

        private static async Task RunHeartbeatAsync(ISimperiumTransport transport, ConnectionState state, CancellationToken cancellationToken)
        {
            using PeriodicTimer timer = new(TimeSpan.FromSeconds(1));
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                TimeSpan idle = state.TimeSinceLastMessage;
                if (idle >= _connectionTimeout)
                {
                    transport.Abort();
                    return;
                }

                if (idle >= _heartbeatInterval && state.TimeSinceLastHeartbeat >= _heartbeatInterval)
                {
                    state.MarkHeartbeatSent();
                    await transport.SendAsync($"h:{++state.HeartbeatCount}", cancellationToken).ConfigureAwait(false);
                }
            }
        }

        private static async Task RunSenderAsync(ISimperiumTransport transport, BucketChannel channel, SemaphoreSlim gate, CancellationToken cancellationToken)
        {
            while (true)
            {
                await channel.WaitForOutgoingAsync(cancellationToken).ConfigureAwait(false);

                IReadOnlyList<string> messages;
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    messages = channel.TakeOutgoing();
                }
                finally
                {
                    gate.Release();
                }

                foreach (string message in messages)
                {
                    await transport.SendAsync(message, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        private async Task RunConnectionAsync(IReadOnlyList<BucketChannel> channels, CancellationToken cancellationToken)
        {
            await using ISimperiumTransport transport = transportFactory();
            await transport.ConnectAsync(SocketUri, cancellationToken).ConfigureAwait(false);

            foreach (BucketChannel channel in channels)
            {
                await transport.SendAsync(channel.CreateInitMessage(), cancellationToken).ConfigureAwait(false);
            }

            ConnectionState state = new();
            using CancellationTokenSource heartbeatCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Task heartbeat = RunHeartbeatAsync(transport, state, heartbeatCancellation.Token);

            using SemaphoreSlim gate = new(1, 1);
            Task senders = Task.WhenAll(channels.Select(channel => RunSenderAsync(transport, channel, gate, heartbeatCancellation.Token)));

            bool isConnected = false;
            try
            {
                while (await transport.ReceiveAsync(cancellationToken).ConfigureAwait(false) is { } message)
                {
                    state.MarkReceived();
                    if (!isConnected)
                    {
                        isConnected = true;
                        _hasConnected = true;
                        Connected?.Invoke(this, EventArgs.Empty);
                    }

                    IReadOnlyList<string> replies;
                    await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        replies = Route(message, channels, state);
                    }
                    finally
                    {
                        gate.Release();
                    }

                    foreach (string reply in replies)
                    {
                        await transport.SendAsync(reply, cancellationToken).ConfigureAwait(false);
                    }
                }
            }
            finally
            {
                if (isConnected)
                {
                    Disconnected?.Invoke(this, EventArgs.Empty);
                }
                await heartbeatCancellation.CancelAsync().ConfigureAwait(false);
                await heartbeat.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                await senders.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }

        private sealed class ConnectionState
        {
            private long _lastMessageTicks = Environment.TickCount64;
            private long _lastHeartbeatTicks = Environment.TickCount64;

            public int HeartbeatCount { get; set; }

            public TimeSpan TimeSinceLastMessage => TimeSpan.FromMilliseconds(Environment.TickCount64 - Interlocked.Read(ref _lastMessageTicks));

            public TimeSpan TimeSinceLastHeartbeat => TimeSpan.FromMilliseconds(Environment.TickCount64 - Interlocked.Read(ref _lastHeartbeatTicks));

            public void MarkReceived()
            {
                Interlocked.Exchange(ref _lastMessageTicks, Environment.TickCount64);
            }

            public void MarkHeartbeatSent()
            {
                Interlocked.Exchange(ref _lastHeartbeatTicks, Environment.TickCount64);
            }
        }
    }
}
