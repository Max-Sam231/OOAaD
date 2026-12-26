using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SpaceBattle.Server.Api.Auth
{
    public sealed class HmacTokenFactory
    {
        private const int SaltSize = 16;
        private const int HashSize = 32;
        private const int Iterations = 100_000;

        private readonly byte[] _secretBytes;
        private readonly TimeSpan _tokenLifetime;
        private readonly Func<DateTimeOffset> _clock;

        public HmacTokenFactory(
            string secret,
            TimeSpan? tokenLifetime = null,
            Func<DateTimeOffset>? clock = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(secret);

            _secretBytes = Encoding.UTF8.GetBytes(secret);
            _tokenLifetime = tokenLifetime ?? TimeSpan.FromHours(12);
            _clock = clock ?? (static () => DateTimeOffset.UtcNow);
        }

        public string IssueToken(UserAccount account)
        {
            ArgumentNullException.ThrowIfNull(account);

            var payload = new AuthTokenPayload
            {
                UserId = account.UserId,
                Username = account.Username,
                Role = account.Role,
                ExpiresAtUnixSeconds = _clock().Add(_tokenLifetime).ToUnixTimeSeconds(),
            };
            var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payload, SnapshotSerializerOptionsBuilder.Default);
            var payloadSegment = Base64UrlEncode(payloadBytes);
            var signatureBytes = ComputeMac(Encoding.UTF8.GetBytes(payloadSegment));
            return payloadSegment + "." + Base64UrlEncode(signatureBytes);
        }

        public bool TryValidateToken(
            string? token,
            [MaybeNullWhen(false)] out AuthTokenPayload payload)
        {
            payload = null;
            if (string.IsNullOrWhiteSpace(token))
            {
                return false;
            }

            var parts = token.Split('.');
            if (parts.Length != 2)
            {
                return false;
            }

            if (!TryBase64UrlDecode(parts[1], out var actualSig))
            {
                return false;
            }

            var expectedSig = ComputeMac(Encoding.UTF8.GetBytes(parts[0]));
            if (actualSig.Length != expectedSig.Length
                || !CryptographicOperations.FixedTimeEquals(actualSig, expectedSig))
            {
                return false;
            }

            if (!TryBase64UrlDecode(parts[0], out var payloadBytes))
            {
                return false;
            }

            AuthTokenPayload? parsed;
            try
            {
                parsed = JsonSerializer.Deserialize<AuthTokenPayload>(
                    payloadBytes,
                    SnapshotSerializerOptionsBuilder.Default);
            }
            catch (JsonException)
            {
                return false;
            }

            if (parsed == null
                || string.IsNullOrWhiteSpace(parsed.UserId)
                || string.IsNullOrWhiteSpace(parsed.Username)
                || string.IsNullOrWhiteSpace(parsed.Role)
                || parsed.ExpiresAtUnixSeconds <= _clock().ToUnixTimeSeconds())
            {
                return false;
            }

            payload = parsed;
            return true;
        }

        public static string HashPassword(string password)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(password);

            var salt = RandomNumberGenerator.GetBytes(SaltSize);
            var hash = Rfc2898DeriveBytes.Pbkdf2(
                password,
                salt,
                Iterations,
                HashAlgorithmName.SHA256,
                HashSize);
            return Convert.ToBase64String(salt) + ":" + Convert.ToBase64String(hash);
        }

        public static bool VerifyPassword(string password, string storedHash)
        {
            if (string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(storedHash))
            {
                return false;
            }

            var parts = storedHash.Split(':');
            if (parts.Length != 2)
            {
                return false;
            }

            byte[] salt;
            byte[] expectedHash;
            try
            {
                salt = Convert.FromBase64String(parts[0]);
                expectedHash = Convert.FromBase64String(parts[1]);
            }
            catch (FormatException)
            {
                return false;
            }

            var actualHash = Rfc2898DeriveBytes.Pbkdf2(
                password,
                salt,
                Iterations,
                HashAlgorithmName.SHA256,
                expectedHash.Length);
            return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
        }

        public static AuthStore CreateStore(
            HmacTokenFactory tokenFactory,
            string? usersFilePath,
            string? seedAdminUser,
            string? seedAdminPassword)
        {
            return new AuthStore(tokenFactory, usersFilePath, seedAdminUser, seedAdminPassword);
        }

        public static AuthRequestValidator CreateValidator(IAuthService authService, bool requireAuth)
        {
            IAuthEnforcementPolicy policy = requireAuth
                ? new StrictAuthPolicy()
                : new OptionalAuthPolicy();
            return new AuthRequestValidator(authService, policy);
        }

        private byte[] ComputeMac(byte[] data)
        {
            using var hmac = new HMACSHA256(_secretBytes);
            return hmac.ComputeHash(data);
        }

        private static string Base64UrlEncode(byte[] bytes)
        {
            return Convert.ToBase64String(bytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
        }

        private static bool TryBase64UrlDecode(string segment, out byte[] bytes)
        {
            var normalized = segment.Replace('-', '+').Replace('_', '/');
            var padding = (4 - (normalized.Length % 4)) % 4;
            if (padding > 0)
            {
                normalized += new string('=', padding);
            }

            try
            {
                bytes = Convert.FromBase64String(normalized);
                return true;
            }
            catch (FormatException)
            {
                bytes = Array.Empty<byte>();
                return false;
            }
        }
    }
}
