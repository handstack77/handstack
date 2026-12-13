using System;
using System.Globalization;
using System.Security.Cryptography;

namespace agent.Security
{
    public static class PasswordHash
    {
        private const string Scheme = "pbkdf2-sha256";
        private const int Iterations = 600000;
        private const int SaltSize = 16;
        private const int HashSize = 32;

        public static string Create(string password)
        {
            var salt = RandomNumberGenerator.GetBytes(SaltSize);
            var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, HashSize);
            return string.Join('$', Scheme, Iterations.ToString(CultureInfo.InvariantCulture), Convert.ToBase64String(salt), Convert.ToBase64String(hash));
        }

        public static bool Verify(string passwordHash, string password)
        {
            var parts = passwordHash.Trim().Split('$');
            if (parts.Length != 4
                || parts[0] != Scheme
                || int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var iterations) == false
                || iterations <= 0)
            {
                return false;
            }

            var salt = new byte[parts[2].Length];
            var expected = new byte[parts[3].Length];
            if (Convert.TryFromBase64String(parts[2], salt, out var saltLength) == false
                || Convert.TryFromBase64String(parts[3], expected, out var hashLength) == false
                || hashLength != HashSize)
            {
                return false;
            }

            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt.AsSpan(0, saltLength), iterations, HashAlgorithmName.SHA256, HashSize);
            return CryptographicOperations.FixedTimeEquals(actual, expected.AsSpan(0, hashLength));
        }
    }
}
