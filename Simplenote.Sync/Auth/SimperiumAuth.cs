using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Simplenote.Sync.Auth
{
    public sealed record SimperiumOptions(string AppId, string ApiKey, string UserAgent);

    public sealed class SimperiumAuth(HttpClient httpClient, SimperiumOptions options)
    {
        private readonly HttpClient _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        private readonly SimperiumOptions _options = options ?? throw new ArgumentNullException(nameof(options));

        public Task<AuthSession> AuthorizeAsync(string username, string password, SimperiumServer? server = null, CancellationToken cancellationToken = default)
        {
            return PostAsync(server ?? SimperiumServer.Simplenote, "authorize/", new Credentials(username, password), cancellationToken);
        }

        /// <summary>
        /// Creates an account on a self-hosted server and signs in with it. Simplenote's own server
        /// does not offer this: an account there is made from an emailed link.
        /// </summary>
        /// <param name="username">The email to sign up with.</param>
        /// <param name="password">The password to set.</param>
        /// <param name="server">The self-hosted server.</param>
        /// <param name="cancellationToken">A token to cancel the request.</param>
        /// <returns>The session the server answers with.</returns>
        public Task<AuthSession> CreateAsync(string username, string password, SimperiumServer server, CancellationToken cancellationToken = default)
        {
            return PostAsync(server, "create/", new Credentials(username, password), cancellationToken);
        }

        private async Task<AuthSession> PostAsync(SimperiumServer server, string endpoint, Credentials credentials, CancellationToken cancellationToken)
        {
            Uri uri = new(server.AuthUri, $"{Uri.EscapeDataString(server.AppIdOr(_options.AppId))}/{endpoint}");
            using HttpRequestMessage request = new(HttpMethod.Post, uri)
            {
                Content = new StringContent(JsonSerializer.Serialize(credentials, AuthJsonContext.Default.Credentials), Encoding.UTF8, "application/json")
            };
            request.Headers.Add("X-Simperium-API-Key", server.ApiKeyOr(_options.ApiKey));

            using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            string text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new SimperiumAuthException(response.StatusCode, text.Trim());
            }

            try
            {
                TokenResponse? tokenResponse = JsonSerializer.Deserialize(text, AuthJsonContext.Default.TokenResponse);
                return string.IsNullOrEmpty(tokenResponse?.AccessToken)
                    ? throw new SimperiumAuthException(response.StatusCode, "access_token not present")
                    : new AuthSession(credentials.Username, tokenResponse.AccessToken);
            }
            catch (JsonException)
            {
                throw new SimperiumAuthException(response.StatusCode, text.Trim());
            }
        }
    }

    internal sealed record Credentials(string Username, string Password);

    internal sealed record TokenResponse(string? AccessToken);

    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
    [JsonSerializable(typeof(Credentials))]
    [JsonSerializable(typeof(TokenResponse))]
    internal sealed partial class AuthJsonContext : JsonSerializerContext
    {
    }
}
