using System.Net.WebSockets;
using System.Text;

namespace Simplenote.Sync.Protocol
{
    public sealed class SimperiumConnection : ISimperiumTransport
    {
        private readonly ClientWebSocket _socket = new();
        private readonly SemaphoreSlim _sendLock = new(1, 1);

        public SimperiumConnection(string userAgent)
        {
            _socket.Options.SetRequestHeader("User-Agent", userAgent);
            _socket.Options.CollectHttpResponseDetails = true;
        }

        public async Task ConnectAsync(Uri uri, CancellationToken cancellationToken)
        {
            try
            {
                await _socket.ConnectAsync(uri, cancellationToken).ConfigureAwait(false);
            }
            catch (WebSocketException ex) when (_socket.HttpStatusCode != 0)
            {
                // The server answered, but with an error page instead of opening the socket
                throw new HttpRequestException(ex.Message, ex, _socket.HttpStatusCode);
            }
        }

        public async Task SendAsync(string message, CancellationToken cancellationToken)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(message);

            await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await _socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _sendLock.Release();
            }
        }

        public async Task<string?> ReceiveAsync(CancellationToken cancellationToken)
        {
            byte[] buffer = new byte[16 * 1024];
            using MemoryStream message = new();

            ValueWebSocketReceiveResult result;
            do
            {
                result = await _socket.ReceiveAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return null;
                }

                message.Write(buffer, 0, result.Count);
            }
            while (!result.EndOfMessage);

            return Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
        }

        public void Abort()
        {
            _socket.Abort();
        }

        public ValueTask DisposeAsync()
        {
            _socket.Dispose();
            _sendLock.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
