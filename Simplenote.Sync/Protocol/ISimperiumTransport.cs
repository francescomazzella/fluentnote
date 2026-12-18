namespace Simplenote.Sync.Protocol
{
    public interface ISimperiumTransport : IAsyncDisposable
    {
        Task ConnectAsync(Uri uri, CancellationToken cancellationToken);

        Task SendAsync(string message, CancellationToken cancellationToken);

        Task<string?> ReceiveAsync(CancellationToken cancellationToken);

        void Abort();
    }
}
