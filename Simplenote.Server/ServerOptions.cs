namespace Simplenote.Server
{
    /// <summary>The "Server" section of appsettings.json (or Server__Name environment variables).</summary>
    public sealed class ServerOptions
    {
        /// <summary>The SQLite database with the accounts and everything synced.</summary>
        public string DatabasePath { get; set; } = "simplenote-server.db";

        /// <summary>The only app ID accepted; empty accepts any (each app's data is kept apart).</summary>
        public string AppId { get; set; } = string.Empty;

        /// <summary>The API key clients must send when signing in; empty accepts any.</summary>
        public string ApiKey { get; set; } = string.Empty;

        /// <summary>Lets anyone create an account at /1/{app}/create/; off by default (use the adduser command).</summary>
        public bool AllowSignup { get; set; }

        /// <summary>The largest object (a note with its fields, as JSON) the server stores; larger changes get error 413.</summary>
        public int MaxObjectBytes { get; set; } = 1024 * 1024;

        /// <summary>Set when the server runs under a path behind a reverse proxy, such as /simperium.</summary>
        public string PathBase { get; set; } = string.Empty;

        /// <summary>Trusts X-Forwarded-For and X-Forwarded-Proto from a reverse proxy, so sign-in limits apply per client.</summary>
        public bool BehindProxy { get; set; }

        /// <summary>Sign-in attempts allowed per client address each minute.</summary>
        public int SignInAttemptsPerMinute { get; set; } = 10;
    }
}
