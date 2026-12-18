namespace Simplenote.Sync.Auth
{
    /// <summary>
    /// Where to sign in and sync: Simplenote's Simperium, or a self-hosted server that serves the same API
    /// (<c>/1/{app}/authorize/</c> and <c>/sock/1/{app}/websocket</c>) from one address
    /// </summary>
    public sealed record SimperiumServer(Uri AuthUri, Uri SyncUri, string? AppId = null, string? ApiKey = null)
    {
        public static SimperiumServer Simplenote { get; } = new(new Uri("https://auth.simperium.com/1/"), new Uri("wss://api.simperium.com/sock/1/"));

        public bool IsSimplenote => this == Simplenote;

        public string AppIdOr(string fallback)
        {
            return string.IsNullOrEmpty(AppId) ? fallback : AppId;
        }

        public string ApiKeyOr(string fallback)
        {
            return string.IsNullOrEmpty(ApiKey) ? fallback : ApiKey;
        }

        /// <summary>
        /// Reads an address such as <c>sync.example.com</c>, <c>localhost:5000</c> or <c>https://example.com/simperium</c>;
        /// empty means Simplenote. Without a scheme it's https, or http for this PC. Plain http is only accepted for this
        /// PC, since the password and token would travel unencrypted.
        /// </summary>
        public static bool TryParse(string? address, out SimperiumServer server)
        {
            return TryParse(address, null, null, out server);
        }

        public static bool TryParse(string? address, string? appId, string? apiKey, out SimperiumServer server)
        {
            server = Simplenote;
            address = address?.Trim();
            if (string.IsNullOrEmpty(address))
            {
                return true;
            }

            if (!address.Contains("://", StringComparison.Ordinal))
            {
                // A server on this PC rarely has a certificate, and plain http is only allowed there
                bool isLocal = Uri.TryCreate("http://" + address, UriKind.Absolute, out Uri? local) && local.IsLoopback;
                address = (isLocal ? "http://" : "https://") + address;
            }

            if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? uri)
                || uri.Host.Length == 0
                || uri.Query.Length > 0
                || uri.Fragment.Length > 0
                || !(uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
            {
                return false;
            }

            string path = uri.AbsolutePath.TrimEnd('/') + "/";
            int port = uri.IsDefaultPort ? -1 : uri.Port;
            Uri auth = new UriBuilder(uri.Scheme, uri.Host, port, path + "1/").Uri;
            Uri sync = new UriBuilder(uri.Scheme == Uri.UriSchemeHttps ? "wss" : "ws", uri.Host, port, path + "sock/1/").Uri;
            server = new SimperiumServer(auth, sync, NullIfEmpty(appId), NullIfEmpty(apiKey));
            return true;
        }

        private static string? NullIfEmpty(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
    }
}
