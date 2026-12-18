using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Simplenote.Server.Auth
{
    /// <summary>Salted PBKDF2 (SHA-512) password hashes, stored as pbkdf2-sha512$iterations$salt$hash.</summary>
    public static class Passwords
    {
        public const int MinimumLength = 8;

        private const int Iterations = 210_000;
        private const int SaltBytes = 16;
        private const int HashBytes = 32;
        private const string Scheme = "pbkdf2-sha512";

        // Checked when the account doesn't exist, so a wrong email takes as long as a wrong password
        private static readonly string _unknownUserHash = Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)));

        public static string Hash(string password)
        {
            byte[] salt = RandomNumberGenerator.GetBytes(SaltBytes);
            byte[] hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA512, HashBytes);
            return string.Join('$', Scheme, Iterations.ToString(CultureInfo.InvariantCulture), Convert.ToBase64String(salt), Convert.ToBase64String(hash));
        }

        public static bool Verify(string password, string? stored)
        {
            string[] parts = (stored ?? _unknownUserHash).Split('$');
            if (parts.Length != 4 || parts[0] != Scheme || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int iterations))
            {
                return false;
            }

            byte[] expected = Convert.FromBase64String(parts[3]);
            byte[] actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), Convert.FromBase64String(parts[2]), iterations, HashAlgorithmName.SHA512, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected) && stored is not null;
        }

        /// <summary>Emails are compared as typed apart from case and surrounding spaces, as Simplenote does.</summary>
        public static string NormalizeEmail(string email)
        {
            return email.Trim().ToLowerInvariant();
        }
    }
}
