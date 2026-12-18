using Simplenote.Server.Storage;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Simplenote.Server.Auth
{
    /// <summary>
    /// Simperium's sign-in API: POST /1/{app}/authorize/ (and /create/ when sign-up is allowed) with
    /// {"username", "password"} and the X-Simperium-API-Key header, answering {"access_token", "username", "userid"}.
    /// Errors are plain text the clients recognize ("invalid login", "too many requests").
    /// </summary>
    public static class AuthEndpoints
    {
        public const string RateLimitPolicy = "sign-in";

        public static void MapAuthEndpoints(this WebApplication app)
        {
            _ = app.MapPost("/1/{appId}/authorize/", AuthorizeAsync).RequireRateLimiting(RateLimitPolicy);
            _ = app.MapPost("/1/{appId}/create/", CreateAsync).RequireRateLimiting(RateLimitPolicy);
        }

        private static async Task<IResult> AuthorizeAsync(string appId, HttpRequest request, ServerStore store, ServerOptions options)
        {
            if (Reject(appId, request, options) is { } rejection)
            {
                return rejection;
            }

            if (await ReadCredentialsAsync(request) is not ({ } email, { } password))
            {
                return Results.Text("invalid request", statusCode: StatusCodes.Status400BadRequest);
            }

            return Passwords.Verify(password, store.FindPasswordHash(email))
                ? SignedIn(store, email)
                : Results.Text("invalid login", statusCode: StatusCodes.Status401Unauthorized);
        }

        private static async Task<IResult> CreateAsync(string appId, HttpRequest request, ServerStore store, ServerOptions options)
        {
            if (!options.AllowSignup)
            {
                return Results.Text("sign-up is turned off on this server", statusCode: StatusCodes.Status403Forbidden);
            }

            if (Reject(appId, request, options) is { } rejection)
            {
                return rejection;
            }

            if (await ReadCredentialsAsync(request) is not ({ } email, { } password) || !email.Contains('@', StringComparison.Ordinal))
            {
                return Results.Text("invalid request", statusCode: StatusCodes.Status400BadRequest);
            }

            if (password.Length < Passwords.MinimumLength)
            {
                return Results.Text("password too short", statusCode: StatusCodes.Status400BadRequest);
            }

            return store.AddUser(email, Passwords.Hash(password))
                ? SignedIn(store, email)
                : Results.Text("user already exists", statusCode: StatusCodes.Status409Conflict);
        }

        private static IResult? Reject(string appId, HttpRequest request, ServerOptions options)
        {
            if (options.AppId.Length > 0 && appId != options.AppId)
            {
                return Results.Text("unknown app", statusCode: StatusCodes.Status404NotFound);
            }

            return options.ApiKey.Length > 0 && request.Headers["X-Simperium-API-Key"] != options.ApiKey
                ? Results.Text("invalid api key", statusCode: StatusCodes.Status401Unauthorized)
                : null;
        }

        private static IResult SignedIn(ServerStore store, string email)
        {
            JsonObject body = new()
            {
                ["access_token"] = store.CreateToken(email),
                ["username"] = email,
                ["userid"] = email,
            };
            return Results.Text(body.ToJsonString(), "application/json");
        }

        private static async Task<(string? Email, string? Password)> ReadCredentialsAsync(HttpRequest request)
        {
            try
            {
                using JsonDocument document = await JsonDocument.ParseAsync(request.Body, cancellationToken: request.HttpContext.RequestAborted);
                JsonElement root = document.RootElement;
                string? email = root.TryGetProperty("username", out JsonElement username) && username.ValueKind == JsonValueKind.String ? username.GetString() : null;
                string? password = root.TryGetProperty("password", out JsonElement secret) && secret.ValueKind == JsonValueKind.String ? secret.GetString() : null;
                return (email is null ? null : Passwords.NormalizeEmail(email), password);
            }
            catch (JsonException)
            {
                return (null, null);
            }
        }
    }
}
