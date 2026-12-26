using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using App;
using App.Scopes;
using Microsoft.AspNetCore.Http;
using SpaceBattle.Server;
using SpaceBattle.Server.Api.Auth;

namespace SpaceBattle.Test
{
    [Collection("Benchmarks")]
    public class AuthServiceAndControllerTests : IDisposable
    {
        private readonly List<string> _tempDirs = new List<string>();

        public void Dispose()
        {
            new InitCommand().Execute();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();

            foreach (var dir in _tempDirs)
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, recursive: true);
                }
            }
        }

        private string CreateTempPath(string fileName)
        {
            var dir = Path.Combine(Path.GetTempPath(), "SpaceBattle.AuthTests." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            _tempDirs.Add(dir);
            return Path.Combine(dir, fileName);
        }

        private static string Base64UrlEncode(byte[] bytes)
        {
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        [Fact]
        public void UserRole_ValidatesSelfRegistrableRoles()
        {
            Assert.True(UserRole.IsSelfRegistrable(UserRole.Player));
            Assert.True(UserRole.IsSelfRegistrable(UserRole.Spectator));
            Assert.False(UserRole.IsSelfRegistrable(UserRole.Admin));
            Assert.False(UserRole.IsSelfRegistrable("Unknown"));
            Assert.False(UserRole.IsSelfRegistrable(null));
        }

        [Fact]
        public void HmacTokenFactory_IssuesValidatesAndRejectsTamperedOrExpiredTokens()
        {
            Assert.Throws<ArgumentException>(() => new HmacTokenFactory(""));
            Assert.Throws<ArgumentNullException>(() => new HmacTokenFactory("secret-1").IssueToken(null!));

            var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var factory = new HmacTokenFactory("super-secret-key-123", TimeSpan.FromMinutes(10), () => now);
            var account = new UserAccount
            {
                UserId = "u-1",
                Username = "alice",
                PasswordHash = HmacTokenFactory.HashPassword("pass-123"),
                Role = UserRole.Player,
                CreatedAtUtc = now.UtcDateTime,
            };

            var token = factory.IssueToken(account);
            Assert.True(factory.TryValidateToken(token, out var payload));
            Assert.Equal("u-1", payload.UserId);
            Assert.Equal("alice", payload.Username);
            Assert.Equal(UserRole.Player, payload.Role);

            Assert.False(factory.TryValidateToken(null, out _));
            Assert.False(factory.TryValidateToken("   ", out _));
            Assert.False(factory.TryValidateToken("only-one-part", out _));
            Assert.False(factory.TryValidateToken("a.b.c", out _));

            var parts = token.Split('.');
            Assert.False(factory.TryValidateToken(parts[0] + ".***invalid***", out _));

            var shortSig = Base64UrlEncode(new byte[] { 1, 2, 3 });
            Assert.False(factory.TryValidateToken(parts[0] + "." + shortSig, out _));

            var sameLenBadSig = Base64UrlEncode(Convert.FromBase64String(
                parts[1].Replace('-', '+').Replace('_', '/') + new string('=', (4 - (parts[1].Length % 4)) % 4))
                .Select((b, idx) => idx == 0 ? (byte)(b ^ 0xFF) : b)
                .ToArray());
            Assert.False(factory.TryValidateToken(parts[0] + "." + sameLenBadSig, out _));

            var badPayloadSegment = "!!!";
            using (var hmac = new System.Security.Cryptography.HMACSHA256(Encoding.UTF8.GetBytes("super-secret-key-123")))
            {
                var sig = Base64UrlEncode(hmac.ComputeHash(Encoding.UTF8.GetBytes(badPayloadSegment)));
                Assert.False(factory.TryValidateToken(badPayloadSegment + "." + sig, out _));
            }

            var badJsonSegment = Base64UrlEncode(Encoding.UTF8.GetBytes("{not-json"));
            using (var hmac = new System.Security.Cryptography.HMACSHA256(Encoding.UTF8.GetBytes("super-secret-key-123")))
            {
                var sig = Base64UrlEncode(hmac.ComputeHash(Encoding.UTF8.GetBytes(badJsonSegment)));
                Assert.False(factory.TryValidateToken(badJsonSegment + "." + sig, out _));
            }

            var nullJsonSegment = Base64UrlEncode(Encoding.UTF8.GetBytes("null"));
            using (var hmac = new System.Security.Cryptography.HMACSHA256(Encoding.UTF8.GetBytes("super-secret-key-123")))
            {
                var sig = Base64UrlEncode(hmac.ComputeHash(Encoding.UTF8.GetBytes(nullJsonSegment)));
                Assert.False(factory.TryValidateToken(nullJsonSegment + "." + sig, out _));
            }

            var futureExp = now.AddMinutes(5).ToUnixTimeSeconds();
            var missingFields = new[]
            {
                $$"""{"user_id":"","username":"a","role":"Player","exp":{{futureExp}}}""",
                $$"""{"user_id":"1","username":"","role":"Player","exp":{{futureExp}}}""",
                $$"""{"user_id":"1","username":"a","role":"","exp":{{futureExp}}}""",
                $$"""{"user_id":"1","username":"a","role":"Player","exp":{{now.ToUnixTimeSeconds()}}}""",
            };
            using (var hmac = new System.Security.Cryptography.HMACSHA256(Encoding.UTF8.GetBytes("super-secret-key-123")))
            {
                foreach (var rawJson in missingFields)
                {
                    var seg = Base64UrlEncode(Encoding.UTF8.GetBytes(rawJson));
                    var sig = Base64UrlEncode(hmac.ComputeHash(Encoding.UTF8.GetBytes(seg)));
                    Assert.False(factory.TryValidateToken(seg + "." + sig, out _));
                }
            }

            now = now.AddMinutes(11);
            Assert.False(factory.TryValidateToken(token, out _));

            Assert.Throws<ArgumentException>(() => HmacTokenFactory.HashPassword(""));
            var hash = HmacTokenFactory.HashPassword("secret!");
            Assert.True(HmacTokenFactory.VerifyPassword("secret!", hash));
            Assert.False(HmacTokenFactory.VerifyPassword("wrong!", hash));
            Assert.False(HmacTokenFactory.VerifyPassword("", hash));
            Assert.False(HmacTokenFactory.VerifyPassword("secret!", ""));
            Assert.False(HmacTokenFactory.VerifyPassword("secret!", "no-colon"));
            Assert.False(HmacTokenFactory.VerifyPassword("secret!", "***:***"));
        }

        [Fact]
        public void AuthStore_PersistsUsersPromotesAdminsAndHandlesInvalidInputs()
        {
            Assert.Throws<ArgumentNullException>(() => new AuthStore(null!));

            var usersFile = CreateTempPath("users.json");
            var factory = new HmacTokenFactory("store-secret-123");
            var store = HmacTokenFactory.CreateStore(factory, usersFile, "root", "root-pass");

            Assert.Equal(AuthOperationStatus.InvalidInput, store.Register("", "pw", UserRole.Player).Status);
            Assert.Equal(AuthOperationStatus.InvalidInput, store.Register("u", "", UserRole.Player).Status);
            Assert.Equal(AuthOperationStatus.InvalidInput, store.Register("u", "pw", UserRole.Admin).Status);

            var reg = store.Register(" Alice ", "alice-pw", UserRole.Player);
            Assert.Equal(AuthOperationStatus.Succeeded, reg.Status);
            Assert.True(reg.Created);
            Assert.Equal("Alice", reg.Username);
            Assert.Equal(UserRole.Player, reg.Role);
            Assert.Equal(AuthOperationStatus.Conflict, store.Register("alice", "pw2", UserRole.Spectator).Status);

            Assert.Equal(AuthOperationStatus.Unauthorized, store.Login("", "pw").Status);
            Assert.Equal(AuthOperationStatus.Unauthorized, store.Login("alice", "").Status);
            Assert.Equal(AuthOperationStatus.Unauthorized, store.Login("missing", "pw").Status);
            Assert.Equal(AuthOperationStatus.Unauthorized, store.Login("alice", "wrong").Status);

            var login = store.Login("alice", "alice-pw");
            Assert.Equal(AuthOperationStatus.Succeeded, login.Status);
            Assert.False(login.Created);
            Assert.True(store.TryValidateToken(login.Token, out var tokenPayload));
            Assert.Equal(UserRole.Player, tokenPayload.Role);

            Assert.Equal(AuthOperationStatus.InvalidInput, store.CreateOrPromoteAdmin("", "pw").Status);
            Assert.Equal(AuthOperationStatus.InvalidInput, store.CreateOrPromoteAdmin("newadmin", "").Status);

            var promotedWithoutPw = store.CreateOrPromoteAdmin("alice", "");
            Assert.Equal(AuthOperationStatus.Succeeded, promotedWithoutPw.Status);
            Assert.False(promotedWithoutPw.Created);
            Assert.Equal(UserRole.Admin, promotedWithoutPw.Role);
            Assert.Equal(AuthOperationStatus.Succeeded, store.Login("alice", "alice-pw").Status);

            var promotedWithPw = store.CreateOrPromoteAdmin("alice", "alice-new");
            Assert.Equal(AuthOperationStatus.Succeeded, promotedWithPw.Status);
            Assert.Equal(AuthOperationStatus.Succeeded, store.Login("alice", "alice-new").Status);

            var newAdmin = store.CreateOrPromoteAdmin("boss", "boss-pw");
            Assert.Equal(AuthOperationStatus.Succeeded, newAdmin.Status);
            Assert.True(newAdmin.Created);

            Assert.Equal(3, store.ListUsers().Count);

            var reloaded = new AuthStore(factory, usersFile);
            Assert.Equal(3, reloaded.ListUsers().Count);
            Assert.Equal(AuthOperationStatus.Succeeded, reloaded.Login("root", "root-pass").Status);
            Assert.Equal(AuthOperationStatus.Succeeded, reloaded.Login("boss", "boss-pw").Status);

            var emptyUsersFile = CreateTempPath("empty-users.json");
            File.WriteAllText(emptyUsersFile, "null");
            var emptyReloaded = new AuthStore(factory, emptyUsersFile);
            Assert.Empty(emptyReloaded.ListUsers());

            var bareFile = "users-bare-" + Guid.NewGuid().ToString("N") + ".json";
            try
            {
                var bareStore = new AuthStore(factory, bareFile, "bare-admin", "bare-pw");
                Assert.Single(bareStore.ListUsers());
            }
            finally
            {
                if (File.Exists(bareFile))
                {
                    File.Delete(bareFile);
                }
            }

            var inMemory = new AuthStore(factory, null, "only-user", null);
            Assert.Empty(inMemory.ListUsers());
        }

        [Fact]
        public void AuthRequestValidator_ExtractsBearerAndQueryTokensAndEnforcesRoles()
        {
            Assert.Throws<ArgumentNullException>(() => new AuthRequestValidator(null!, new StrictAuthPolicy()));
            Assert.Throws<ArgumentNullException>(() => new AuthRequestValidator(new AuthStore(new HmacTokenFactory("s")), null!));

            var factory = new HmacTokenFactory("validator-secret");
            var store = new AuthStore(factory);
            var playerToken = store.Register("p1", "pw", UserRole.Player).Token;
            var adminToken = store.CreateOrPromoteAdmin("a1", "pw").Token;

            var optionalValidator = HmacTokenFactory.CreateValidator(store, requireAuth: false);
            Assert.False(optionalValidator.RequireAuth);
            Assert.True(optionalValidator.Validate(null).IsAllowed);
            Assert.Null(AuthRequestValidator.ExtractToken(null));

            var strictValidator = HmacTokenFactory.CreateValidator(store, requireAuth: true);
            Assert.True(strictValidator.RequireAuth);

            var emptyCtx = new DefaultHttpContext();
            var missingRes = strictValidator.Validate(emptyCtx.Request);
            Assert.False(missingRes.IsAllowed);
            Assert.Equal(401, missingRes.StatusCode);

            var nonBearerCtx = new DefaultHttpContext();
            nonBearerCtx.Request.Headers.Authorization = "Basic abc";
            nonBearerCtx.Request.QueryString = new QueryString("?token=   ");
            Assert.Null(AuthRequestValidator.ExtractToken(nonBearerCtx.Request));

            var invalidCtx = new DefaultHttpContext();
            invalidCtx.Request.Headers.Authorization = "Bearer not-a-valid-token";
            var invalidRes = strictValidator.Validate(invalidCtx.Request);
            Assert.False(invalidRes.IsAllowed);
            Assert.Equal(401, invalidRes.StatusCode);

            var playerQueryCtx = new DefaultHttpContext();
            playerQueryCtx.Request.QueryString = new QueryString($"?token={playerToken}");
            var playerOk = strictValidator.Validate(playerQueryCtx.Request);
            Assert.True(playerOk.IsAllowed);
            Assert.Equal(UserRole.Player, playerOk.Payload!.Role);

            var forbiddenRes = strictValidator.Validate(playerQueryCtx.Request, UserRole.Admin);
            Assert.False(forbiddenRes.IsAllowed);
            Assert.Equal(403, forbiddenRes.StatusCode);

            var adminBearerCtx = new DefaultHttpContext();
            adminBearerCtx.Request.Headers.Authorization = $"Bearer {adminToken}";
            var adminOk = strictValidator.Validate(adminBearerCtx.Request, UserRole.Admin);
            Assert.True(adminOk.IsAllowed);
            Assert.Equal(UserRole.Admin, adminOk.Payload!.Role);
        }

        [Fact]
        public async Task AuthAndProtectedEndpoints_EnforceRolesWhenRequireAuthIsEnabled()
        {
            var usersFile = CreateTempPath("live-users.json");
            var startedTcs = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));

            var serverTask = ServerBootstrap.RunAsync(
                [
                    "--urls", "http://127.0.0.1:0",
                    "--require-auth",
                    "--auth-secret", "integration-secret-key",
                    "--admin-user", "admin",
                    "--admin-password", "admin-pw",
                    "--users-file", usersFile,
                ],
                cts.Token,
                null,
                uri => startedTcs.TrySetResult(uri));

            var baseUri = await startedTcs.Task.WaitAsync(cts.Token);
            using var http = new HttpClient();

            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await http.PostAsync(new Uri(baseUri, "/auth/register"), new StringContent("{bad", Encoding.UTF8, "application/json"), cts.Token)).StatusCode);
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await http.PostAsync(new Uri(baseUri, "/auth/register"), new StringContent("null", Encoding.UTF8, "application/json"), cts.Token)).StatusCode);
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await http.PostAsync(new Uri(baseUri, "/auth/login"), new StringContent("{bad", Encoding.UTF8, "application/json"), cts.Token)).StatusCode);

            var regResp = await http.PostAsync(
                new Uri(baseUri, "/auth/register"),
                new StringContent("""{"username":"ivan","password":"pw1","role":"Player"}""", Encoding.UTF8, "application/json"),
                cts.Token);
            Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);
            var playerToken = JsonDocument.Parse(await regResp.Content.ReadAsStringAsync(cts.Token))
                .RootElement.GetProperty("token").GetString()!;

            var dupResp = await http.PostAsync(
                new Uri(baseUri, "/auth/register"),
                new StringContent("""{"username":"ivan","password":"pw1","role":"Player"}""", Encoding.UTF8, "application/json"),
                cts.Token);
            Assert.Equal(HttpStatusCode.Conflict, dupResp.StatusCode);

            var badRoleResp = await http.PostAsync(
                new Uri(baseUri, "/auth/register"),
                new StringContent("""{"username":"hacker","password":"pw1","role":"Admin"}""", Encoding.UTF8, "application/json"),
                cts.Token);
            Assert.Equal(HttpStatusCode.BadRequest, badRoleResp.StatusCode);

            var badLoginResp = await http.PostAsync(
                new Uri(baseUri, "/auth/login"),
                new StringContent("""{"username":"ivan","password":"wrong"}""", Encoding.UTF8, "application/json"),
                cts.Token);
            Assert.Equal(HttpStatusCode.Unauthorized, badLoginResp.StatusCode);

            var loginResp = await http.PostAsync(
                new Uri(baseUri, "/auth/login"),
                new StringContent("""{"username":"admin","password":"admin-pw"}""", Encoding.UTF8, "application/json"),
                cts.Token);
            Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);
            var adminToken = JsonDocument.Parse(await loginResp.Content.ReadAsStringAsync(cts.Token))
                .RootElement.GetProperty("token").GetString()!;

            Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync(new Uri(baseUri, "/auth/users"), cts.Token)).StatusCode);
            Assert.Equal(
                HttpStatusCode.Unauthorized,
                (await http.PostAsync(new Uri(baseUri, "/auth/admins"), new StringContent("{}", Encoding.UTF8, "application/json"), cts.Token)).StatusCode);
            Assert.Equal(
                HttpStatusCode.Unauthorized,
                (await http.PostAsync(new Uri(baseUri, "/admin/hot-reload?pluginsDir=x"), null, cts.Token)).StatusCode);
            Assert.Equal(
                HttpStatusCode.Unauthorized,
                (await http.PostAsync(new Uri(baseUri, "/admin/shutdown"), null, cts.Token)).StatusCode);
            Assert.Equal(
                HttpStatusCode.Unauthorized,
                (await http.PostAsync(new Uri(baseUri, "/migrate/thread"), new StringContent("{}", Encoding.UTF8, "application/json"), cts.Token)).StatusCode);
            Assert.Equal(
                HttpStatusCode.Unauthorized,
                (await http.PostAsync(new Uri(baseUri, "/games"), new StringContent("{}", Encoding.UTF8, "application/json"), cts.Token)).StatusCode);
            Assert.Equal(
                HttpStatusCode.Unauthorized,
                (await http.PostAsync(new Uri(baseUri, "/games/from-text"), new StringContent("text", Encoding.UTF8, "text/plain"), cts.Token)).StatusCode);

            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", playerToken);
            Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync(new Uri(baseUri, "/auth/users"), cts.Token)).StatusCode);
            Assert.Equal(
                HttpStatusCode.Forbidden,
                (await http.PostAsync(new Uri(baseUri, "/admin/shutdown"), null, cts.Token)).StatusCode);

            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            var usersResp = await http.GetAsync(new Uri(baseUri, "/auth/users"), cts.Token);
            Assert.Equal(HttpStatusCode.OK, usersResp.StatusCode);
            var usersBody = await usersResp.Content.ReadAsStringAsync(cts.Token);
            Assert.DoesNotContain("PasswordHash", usersBody, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("ivan", usersBody, StringComparison.Ordinal);

            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await http.PostAsync(new Uri(baseUri, "/auth/admins"), new StringContent("{bad", Encoding.UTF8, "application/json"), cts.Token)).StatusCode);

            var createAdminResp = await http.PostAsync(
                new Uri(baseUri, "/auth/admins"),
                new StringContent("""{"username":"dima","password":"dima-pw"}""", Encoding.UTF8, "application/json"),
                cts.Token);
            Assert.Equal(HttpStatusCode.Created, createAdminResp.StatusCode);

            var promoteResp = await http.PostAsync(
                new Uri(baseUri, "/auth/admins"),
                new StringContent("""{"username":"ivan","password":""}""", Encoding.UTF8, "application/json"),
                cts.Token);
            Assert.Equal(HttpStatusCode.OK, promoteResp.StatusCode);

            var shutdownResp = await http.PostAsync(new Uri(baseUri, "/admin/shutdown"), null, cts.Token);
            Assert.Equal(HttpStatusCode.OK, shutdownResp.StatusCode);
            await serverTask.WaitAsync(cts.Token);
        }
    }
}
