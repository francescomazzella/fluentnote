using Simplenote.Sync.Auth;

namespace Simplenote.Sync.Tests
{
    public sealed class SimperiumServerTests
    {
        [Theory]
        [InlineData("", "https://auth.simperium.com/1/", "wss://api.simperium.com/sock/1/")]
        [InlineData("sync.example.com", "https://sync.example.com/1/", "wss://sync.example.com/sock/1/")]
        [InlineData("https://example.com/simperium/", "https://example.com/simperium/1/", "wss://example.com/simperium/sock/1/")]
        [InlineData("example.com:8443", "https://example.com:8443/1/", "wss://example.com:8443/sock/1/")]
        [InlineData("localhost:5000", "http://localhost:5000/1/", "ws://localhost:5000/sock/1/")]
        [InlineData("localhost", "http://localhost/1/", "ws://localhost/sock/1/")]
        [InlineData("127.0.0.1:5000", "http://127.0.0.1:5000/1/", "ws://127.0.0.1:5000/sock/1/")]
        [InlineData("https://localhost:5001", "https://localhost:5001/1/", "wss://localhost:5001/sock/1/")]
        [InlineData("http://localhost:5000", "http://localhost:5000/1/", "ws://localhost:5000/sock/1/")]
        public void ReadsServerAddresses(string address, string auth, string sync)
        {
            Assert.True(SimperiumServer.TryParse(address, out SimperiumServer server));
            Assert.Equal(auth, server.AuthUri.ToString());
            Assert.Equal(sync, server.SyncUri.ToString());
        }

        [Theory]
        [InlineData("http://example.com")]
        [InlineData("ftp://example.com")]
        [InlineData("https://example.com/?a=1")]
        [InlineData("not a url")]
        public void RefusesAddressesItCantUse(string address)
        {
            Assert.False(SimperiumServer.TryParse(address, out _));
        }

        [Fact]
        public void KeepsTheServersOwnAppIdAndKey()
        {
            Assert.True(SimperiumServer.TryParse("localhost:5000", " my-app ", "", out SimperiumServer server));
            Assert.Equal("my-app", server.AppIdOr("simplenote"));
            Assert.Equal("simplenote-key", server.ApiKeyOr("simplenote-key"));
        }
    }
}