using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace SpaceBattle.Server.Api.Auth
{
    public sealed class AuthStore : IAuthService
    {
        private readonly HmacTokenFactory _tokenFactory;
        private readonly string? _usersFilePath;
        private readonly object _sync = new object();
        private readonly ConcurrentDictionary<string, UserAccount> _users =
            new ConcurrentDictionary<string, UserAccount>(StringComparer.OrdinalIgnoreCase);

        public AuthStore(
            HmacTokenFactory tokenFactory,
            string? usersFilePath = null,
            string? seedAdminUser = null,
            string? seedAdminPassword = null)
        {
            ArgumentNullException.ThrowIfNull(tokenFactory);

            _tokenFactory = tokenFactory;
            _usersFilePath = usersFilePath;

            LoadFromFile();

            if (!string.IsNullOrWhiteSpace(seedAdminUser) && !string.IsNullOrWhiteSpace(seedAdminPassword))
            {
                CreateOrPromoteAdmin(seedAdminUser, seedAdminPassword);
            }
        }

        public AuthResult Register(string? username, string? password, string? role)
        {
            if (string.IsNullOrWhiteSpace(username)
                || string.IsNullOrWhiteSpace(password)
                || !UserRole.IsSelfRegistrable(role))
            {
                return new AuthResult
                {
                    Status = AuthOperationStatus.InvalidInput,
                    Error = "invalid_registration",
                };
            }

            var trimmed = username.Trim();
            lock (_sync)
            {
                if (_users.ContainsKey(trimmed))
                {
                    return new AuthResult
                    {
                        Status = AuthOperationStatus.Conflict,
                        Error = "user_exists",
                    };
                }

                var account = new UserAccount
                {
                    UserId = Guid.NewGuid().ToString("N"),
                    Username = trimmed,
                    PasswordHash = HmacTokenFactory.HashPassword(password),
                    Role = role!,
                    CreatedAtUtc = DateTime.UtcNow,
                };
                _users[trimmed] = account;
                SaveLocked();

                return BuildSuccess(account, created: true);
            }
        }

        public AuthResult Login(string? username, string? password)
        {
            if (string.IsNullOrWhiteSpace(username)
                || string.IsNullOrWhiteSpace(password)
                || !_users.TryGetValue(username.Trim(), out var account)
                || !HmacTokenFactory.VerifyPassword(password, account.PasswordHash))
            {
                return new AuthResult
                {
                    Status = AuthOperationStatus.Unauthorized,
                    Error = "invalid_credentials",
                };
            }

            return BuildSuccess(account, created: false);
        }

        public bool TryValidateToken(string? token, [MaybeNullWhen(false)] out AuthTokenPayload payload)
        {
            return _tokenFactory.TryValidateToken(token, out payload);
        }

        public IReadOnlyList<UserSummary> ListUsers()
        {
            return _users.Values
                .OrderBy(u => u.Username, StringComparer.OrdinalIgnoreCase)
                .Select(u => new UserSummary
                {
                    UserId = u.UserId,
                    Username = u.Username,
                    Role = u.Role,
                    CreatedAtUtc = u.CreatedAtUtc,
                })
                .ToList();
        }

        public AuthResult CreateOrPromoteAdmin(string? username, string? password)
        {
            if (string.IsNullOrWhiteSpace(username))
            {
                return new AuthResult
                {
                    Status = AuthOperationStatus.InvalidInput,
                    Error = "invalid_username",
                };
            }

            var trimmed = username.Trim();
            lock (_sync)
            {
                if (_users.TryGetValue(trimmed, out var existing))
                {
                    existing.Role = UserRole.Admin;
                    if (!string.IsNullOrWhiteSpace(password))
                    {
                        existing.PasswordHash = HmacTokenFactory.HashPassword(password);
                    }

                    SaveLocked();
                    return BuildSuccess(existing, created: false);
                }

                if (string.IsNullOrWhiteSpace(password))
                {
                    return new AuthResult
                    {
                        Status = AuthOperationStatus.InvalidInput,
                        Error = "password_required",
                    };
                }

                var created = new UserAccount
                {
                    UserId = Guid.NewGuid().ToString("N"),
                    Username = trimmed,
                    PasswordHash = HmacTokenFactory.HashPassword(password),
                    Role = UserRole.Admin,
                    CreatedAtUtc = DateTime.UtcNow,
                };
                _users[trimmed] = created;
                SaveLocked();
                return BuildSuccess(created, created: true);
            }
        }

        private AuthResult BuildSuccess(UserAccount account, bool created)
        {
            return new AuthResult
            {
                Status = AuthOperationStatus.Succeeded,
                Created = created,
                UserId = account.UserId,
                Username = account.Username,
                Role = account.Role,
                Token = _tokenFactory.IssueToken(account),
            };
        }

        private void LoadFromFile()
        {
            if (string.IsNullOrWhiteSpace(_usersFilePath) || !File.Exists(_usersFilePath))
            {
                return;
            }

            var json = File.ReadAllText(_usersFilePath);
            var loaded = JsonSerializer.Deserialize<List<UserAccount>>(
                json,
                SnapshotSerializerOptionsBuilder.Default);
            foreach (var account in loaded ?? new List<UserAccount>())
            {
                _users[account.Username] = account;
            }
        }

        private void SaveLocked()
        {
            if (string.IsNullOrWhiteSpace(_usersFilePath))
            {
                return;
            }

            var dir = Path.GetDirectoryName(_usersFilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var ordered = _users.Values
                .OrderBy(u => u.Username, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var json = JsonSerializer.Serialize(ordered, SnapshotSerializerOptionsBuilder.Default);
            var tempPath = _usersFilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _usersFilePath, overwrite: true);
        }
    }
}
