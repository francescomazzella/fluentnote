using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Simplenote.Server.Auth;
using Simplenote.Server.Storage;
using Simplenote.Sync.Auth;

namespace Simplenote.Server.Tests
{
    /// <summary>A server on a free localhost port with its own database, deleted afterwards.</summary>
    public sealed class TestServer : IAsyncDisposable
    {
        public const string AppId = "test-app";
        public const string ApiKey = "test-key";
        public const string Password = "correct horse";

        private readonly WebApplication _app;
        private readonly string _databasePath;
        private readonly HttpClient _http = new();

        private TestServer(WebApplication app, string databasePath, ServerStore store, SimperiumServer address)
        {
            _app = app;
            _databasePath = databasePath;
            Store = store;
            Address = address;
        }

        public ServerStore Store { get; }

        public SimperiumServer Address { get; }

        public static async Task<TestServer> StartAsync(Action<ServerOptions>? configure = null)
        {
            string databasePath = Path.Combine(Path.GetTempPath(), $"simplenote-server-test-{Guid.NewGuid():N}.db");
            ServerOptions options = new() { DatabasePath = databasePath, ApiKey = ApiKey, SignInAttemptsPerMinute = 1000 };
            configure?.Invoke(options);
            ServerStore store = new(databasePath);

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            WebApplication app = ServerApp.Build(builder, options, store);
            await app.StartAsync();

            string url = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            _ = SimperiumServer.TryParse(url, AppId, ApiKey, out SimperiumServer address);
            return new TestServer(app, databasePath, store, address);
        }

        /// <summary>Creates the account and signs in to it, as the app does.</summary>
        public async Task<string> SignInAsync(string email)
        {
            _ = Store.AddUser(email, Passwords.Hash(Password));
            AuthSession session = await Auth().AuthorizeAsync(email, Password, Address);
            return session.AccessToken;
        }

        public SimperiumAuth Auth()
        {
            return new SimperiumAuth(_http, new SimperiumOptions("unused", "unused", "tests"));
        }

        public async ValueTask DisposeAsync()
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
            _http.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (string file in new[] { _databasePath, _databasePath + "-wal", _databasePath + "-shm" })
            {
                File.Delete(file);
            }
        }
    }
}
