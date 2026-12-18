using System.Text;
using System.Text.Json;

namespace Simplenote.Sync.Models
{
    public enum EmailVerificationState
    {
        Unknown,
        Unverified,

        /// <summary>A link to verify it has been sent and not followed yet.</summary>
        Pending,
        Verified,
    }

    /// <summary>
    /// Whether the account's email is verified, from the "email-verification" object in the "account" bucket, as the
    /// other Simplenote apps read it: verified when its token (JSON) names the account's email, pending when a link was
    /// sent to it, otherwise unverified.
    /// </summary>
    public static class EmailVerification
    {
        public const string Bucket = "account";
        public const string ObjectId = "email-verification";

        public static EmailVerificationState Read(JsonElement data, string email)
        {
            if (data.ValueKind != JsonValueKind.Object)
            {
                return EmailVerificationState.Unverified;
            }

            if (data.TryGetProperty("token", out JsonElement token) && token.ValueKind == JsonValueKind.String && TokenUser(token.GetString()!) is { } user
                && string.Equals(user, email, StringComparison.OrdinalIgnoreCase))
            {
                return EmailVerificationState.Verified;
            }

            return data.TryGetProperty("sent_to", out JsonElement sentTo) && sentTo.ValueKind == JsonValueKind.String
                && string.Equals(sentTo.GetString(), email, StringComparison.OrdinalIgnoreCase)
                ? EmailVerificationState.Pending
                : EmailVerificationState.Unverified;
        }

        /// <summary>Simplenote's page that sends the link to verify the email (and verifies it once followed).</summary>
        public static Uri VerifyUri(string email)
        {
            return new Uri($"https://app.simplenote.com/account/verify-email/{Convert.ToBase64String(Encoding.UTF8.GetBytes(email))}");
        }

        private static string? TokenUser(string token)
        {
            try
            {
                using JsonDocument parsed = JsonDocument.Parse(token);
                return parsed.RootElement.ValueKind == JsonValueKind.Object && parsed.RootElement.TryGetProperty("username", out JsonElement user)
                    && user.ValueKind == JsonValueKind.String ? user.GetString() : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }
}
