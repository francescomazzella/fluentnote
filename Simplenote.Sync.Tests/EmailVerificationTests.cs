using Simplenote.Sync.Models;
using System.Text.Json;

namespace Simplenote.Sync.Tests
{
    public sealed class EmailVerificationTests
    {
        private const string Email = "me@example.com";

        [Theory]
        [InlineData("""{"token": "{\"username\": \"me@example.com\", \"verified_at\": 1700000000}"}""", EmailVerificationState.Verified)]
        [InlineData("""{"token": "{\"username\": \"ME@example.com\"}", "sent_to": "me@example.com"}""", EmailVerificationState.Verified)]
        [InlineData("""{"token": "{\"username\": \"old@example.com\"}", "sent_to": "me@example.com"}""", EmailVerificationState.Pending)]
        [InlineData("""{"sent_to": "old@example.com"}""", EmailVerificationState.Unverified)]
        [InlineData("""{"token": "not json"}""", EmailVerificationState.Unverified)]
        [InlineData("""{}""", EmailVerificationState.Unverified)]
        public void ReadsTheStateForTheAccountsEmail(string json, EmailVerificationState expected)
        {
            using JsonDocument data = JsonDocument.Parse(json);
            Assert.Equal(expected, EmailVerification.Read(data.RootElement, Email));
        }

        [Fact]
        public void TheLinkCarriesTheEmail()
        {
            Assert.Equal("https://app.simplenote.com/account/verify-email/bWVAZXhhbXBsZS5jb20=", EmailVerification.VerifyUri(Email).AbsoluteUri);
        }
    }
}
