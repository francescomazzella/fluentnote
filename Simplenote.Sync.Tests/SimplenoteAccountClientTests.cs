using System.Net;
using Simplenote.Sync.Auth;

namespace Simplenote.Sync.Tests
{
    public sealed class SimplenoteAccountClientTests
    {
        [Fact]
        public async Task SendsAccountRequestsWithTheUserAgentSimplenoteAccepts()
        {
            RecordingHandler handler = new();
            using HttpClient httpClient = new(handler);
            httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("FluentNote/1.0");

            await new SimplenoteAccountClient(httpClient).RequestLoginAsync("someone@example.com");

            Assert.Equal(SimplenoteAccountClient.UserAgent, handler.UserAgent);
        }

        private sealed class RecordingHandler : HttpMessageHandler
        {
            public string? UserAgent { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                UserAgent = request.Headers.UserAgent.ToString();
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") });
            }
        }
    }
}
