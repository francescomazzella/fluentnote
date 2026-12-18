using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Authentication;

namespace Simplenote.Sync.Protocol
{
    public enum SyncProblemKind
    {
        /// <summary>The server couldn't be reached, or the connection dropped.</summary>
        Offline,

        /// <summary>The secure connection failed, usually because something in between (a proxy or antivirus) intercepts it, or the clock is wrong.</summary>
        InsecureConnection,

        /// <summary>The server answered with an HTTP error instead of opening the connection.</summary>
        ServerError,

        /// <summary>Anything else, such as a message this client couldn't handle.</summary>
        Unexpected,
    }

    /// <summary>Why a connection to Simperium failed.</summary>
    public sealed record SyncProblem(SyncProblemKind Kind, int? StatusCode, Exception? Exception)
    {
        public static SyncProblem Offline { get; } = new(SyncProblemKind.Offline, null, null);

        public static SyncProblem FromException(Exception exception)
        {
            for (Exception? current = exception; current is not null; current = current.InnerException)
            {
                if (current is HttpRequestException { StatusCode: { } status })
                {
                    return new SyncProblem(SyncProblemKind.ServerError, (int)status, exception);
                }

                if (current is AuthenticationException)
                {
                    return new SyncProblem(SyncProblemKind.InsecureConnection, null, exception);
                }
            }

            bool isNetwork = exception is WebSocketException or IOException or HttpRequestException or SocketException or OperationCanceledException;
            return new SyncProblem(isNetwork ? SyncProblemKind.Offline : SyncProblemKind.Unexpected, null, exception);
        }
    }

    /// <summary>A local change the server refused, with the Simperium error code.</summary>
    public sealed record RejectedChange(string Id, int Code);
}
