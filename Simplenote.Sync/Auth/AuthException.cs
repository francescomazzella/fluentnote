using System.Net;

namespace Simplenote.Sync.Auth
{
    public sealed class SimplenoteAccountException(HttpStatusCode statusCode, string message) : Exception($"Simplenote account request failed ({(int)statusCode}): {message}")
    {
        public HttpStatusCode StatusCode { get; } = statusCode;
        public string ResponseMessage { get; } = message;
        public bool IsRateLimited => StatusCode == HttpStatusCode.TooManyRequests;
    }

    public enum AuthFailure
    {
        Unknown,
        InvalidCredentials,
        CompromisedPassword,
        VerificationRequired,
        TooManyRequests,
        SignupNotAllowed,
        PasswordTooShort,
        AccountExists,
    }

    public sealed class SimperiumAuthException(HttpStatusCode statusCode, string message) : Exception($"Simperium authentication failed ({(int)statusCode}): {message}")
    {
        public HttpStatusCode StatusCode { get; } = statusCode;
        public string ResponseMessage { get; } = message;
        public AuthFailure Reason => ResponseMessage switch
        {
            "invalid login" => AuthFailure.InvalidCredentials,
            _ when ResponseMessage.StartsWith("unknown username:", StringComparison.OrdinalIgnoreCase) => AuthFailure.InvalidCredentials,
            "compromised password" => AuthFailure.CompromisedPassword,
            "verification required" => AuthFailure.VerificationRequired,
            "too many requests" => AuthFailure.TooManyRequests,
            "sign-up is turned off on this server" => AuthFailure.SignupNotAllowed,
            "password too short" => AuthFailure.PasswordTooShort,
            "user already exists" => AuthFailure.AccountExists,
            _ => AuthFailure.Unknown,
        };
    }

}
