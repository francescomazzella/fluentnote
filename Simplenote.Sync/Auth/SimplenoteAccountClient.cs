using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;

namespace Simplenote.Sync.Auth
{
    public sealed partial class SimplenoteAccountClient(HttpClient httpClient)
    {
        private static readonly Uri _accountBaseUri = new("https://app.simplenote.com/account/");

        // app.simplenote.com answers 400 to the account requests of any client it doesn't recognize by its user agent
        // (password sign-in at auth.simperium.com still accepts ours), so these go out as Simplenote's Electron app.
        public const string UserAgent = "Mozilla/5.0 Simplenote/2.21.0 Electron";

        private readonly HttpClient _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));

        public static Uri GetResetPasswordUri(string email)
        {
            return new($"https://app.simplenote.com/reset/?email={Uri.EscapeDataString(NormalizeEmail(email))}");
        }

        public static bool TryParseLoginLink(Uri link, out AuthSession? session)
        {
            session = null;
            if (link is not { Scheme: "simplenote", Host: "login" })
            {
                return false;
            }

            Dictionary<string, string> queryParams = ParseQuery(link.Query);
            if (!queryParams.TryGetValue("token", out string? token) || string.IsNullOrEmpty(token) || !queryParams.TryGetValue("email", out string? encodedEmail))
            {
                return false;
            }

            try
            {
                string email = Encoding.UTF8.GetString(Convert.FromBase64String(encodedEmail));
                session = new AuthSession(NormalizeEmail(email), token);
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        public static Uri GetVerifyEmailUri(string email)
        {
            return new(_accountBaseUri, $"verify-email/{Convert.ToBase64String(Encoding.UTF8.GetBytes(NormalizeEmail(email)))}");
        }

        public Task RequestLoginAsync(string email, CancellationToken cancellationToken = default)
        {
            LoginRequest body = new(NormalizeEmail(email), "electron");
            return SendAsync("request-login", CreateJsonContent(body, AccountJsonContext.Default.LoginRequest), cancellationToken);
        }

        public async Task<AuthSession> CompleteLoginAsync(string email, string code, CancellationToken cancellationToken = default)
        {
            string normalizedEmail = NormalizeEmail(email);
            string normalizedCode = code.Trim().ToUpperInvariant();
            if (!LoginCodeRegex().IsMatch(normalizedCode))
            {
                throw new ArgumentException("Code must be 6 letters or digits.", nameof(code));
            }

            CompleteLoginRequest body = new(normalizedEmail, normalizedCode);
            string text = await SendAsync("complete-login", CreateJsonContent(body, AccountJsonContext.Default.CompleteLoginRequest), cancellationToken).ConfigureAwait(false);

            try
            {
                CompleteLoginResponse? response = JsonSerializer.Deserialize(text, AccountJsonContext.Default.CompleteLoginResponse);
                return string.IsNullOrEmpty(response?.SyncToken)
                    ? throw new SimplenoteAccountException(HttpStatusCode.InternalServerError, "sync_token not present")
                    : new AuthSession(normalizedEmail, response.SyncToken);
            }
            catch (JsonException)
            {
                throw new SimplenoteAccountException(HttpStatusCode.InternalServerError, "unexpected response");
            }
        }

        public Task RequestSignupAsync(string email, CancellationToken cancellationToken = default)
        {
            SignupRequest body = new(NormalizeEmail(email));
            return SendAsync("request-signup", CreateJsonContent(body, AccountJsonContext.Default.SignupRequest), cancellationToken);
        }

        public Task RequestAccountDeletionAsync(AuthSession session, CancellationToken cancellationToken = default)
        {
            DeleteAccountRequest body = new(NormalizeEmail(session.Email), session.AccessToken);
            return SendAsync("request-delete", CreateJsonContent(body, AccountJsonContext.Default.DeleteAccountRequest), cancellationToken);
        }

        private static string NormalizeEmail(string email)
        {
            string normalized = email?.Trim().ToLowerInvariant() ?? string.Empty;
            return !string.IsNullOrEmpty(normalized) ? normalized : throw new ArgumentException("Email cannot be empty.", nameof(email));
        }

        private static Dictionary<string, string> ParseQuery(string query)
        {
            Dictionary<string, string> queryParams = new(StringComparer.OrdinalIgnoreCase);
            foreach (string pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = pair.Split('=', 2);
                queryParams[Uri.UnescapeDataString(parts[0])] = parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : string.Empty;
            }
            return queryParams;
        }

        [GeneratedRegex("^[A-Z0-9]{6}$")]
        private static partial Regex LoginCodeRegex();

        private static StringContent CreateJsonContent<T>(T value, JsonTypeInfo<T> typeInfo)
        {
            return new StringContent(JsonSerializer.Serialize(value, typeInfo), Encoding.UTF8, "application/json");
        }

        private async Task<string> SendAsync(string endpoint, HttpContent content, CancellationToken cancellationToken)
        {
            using HttpRequestMessage request = new(HttpMethod.Post, new Uri(_accountBaseUri, endpoint)) { Content = content };
            request.Headers.UserAgent.ParseAdd(UserAgent);
            using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            string text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            return response.IsSuccessStatusCode
                ? text
                : throw new SimplenoteAccountException(response.StatusCode, $"{endpoint}: {text.Trim()}");
        }
    }

    internal sealed record LoginRequest(string Username, string RequestSource);
    internal sealed record CompleteLoginRequest(string Username, string AuthCode);
    internal sealed record CompleteLoginResponse(string? SyncToken);
    internal sealed record SignupRequest(string Username);
    internal sealed record DeleteAccountRequest(string Username, string Token);

    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
    [JsonSerializable(typeof(LoginRequest))]
    [JsonSerializable(typeof(CompleteLoginRequest))]
    [JsonSerializable(typeof(CompleteLoginResponse))]
    [JsonSerializable(typeof(SignupRequest))]
    [JsonSerializable(typeof(DeleteAccountRequest))]
    internal sealed partial class AccountJsonContext : JsonSerializerContext
    {
    }
}
