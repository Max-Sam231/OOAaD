using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using App;
using App.Scopes;
using NSubstitute;
using SpaceBattle.Server;
using SpaceBattle.Server.Api;
using SpaceBattle.Server.Api.Auth;

namespace SpaceBattle.Test
{
    [Collection("Benchmarks")]
    public class SpectatorSessionTests : IDisposable
    {
        public void Dispose()
        {
            new InitCommand().Execute();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
        }

        private static ChannelClientMessageSending CreateSender()
        {
            var channel = Channel.CreateBounded<ReadOnlyMemory<byte>>(
                new BoundedChannelOptions(16)
                {
                    SingleReader = true,
                    SingleWriter = false,
                    FullMode = BoundedChannelFullMode.DropOldest,
                });
            return new ChannelClientMessageSending(channel);
        }

        private static async Task<string> ReceiveTextAsync(ClientWebSocket ws, CancellationToken ct)
        {
            var buffer = new byte[16384];
            var result = await ws.ReceiveAsync(buffer.AsMemory(), ct);
            return Encoding.UTF8.GetString(buffer, 0, result.Count);
        }

        [Fact]
        public void PlayerAndSpectatorSessionStates_RouteAndEnforcePermissionsWithoutIfIsSpectator()
        {
            var router = Substitute.For<IGameRouter>();
            var decoder = new CommandMessageFactory();
            var sender = CreateSender();

            Assert.Throws<ArgumentNullException>(() => new PlayerSessionState(null!, () => false, decoder, sender));
            Assert.Throws<ArgumentNullException>(() => new PlayerSessionState(router, null!, decoder, sender));
            Assert.Throws<ArgumentNullException>(() => new PlayerSessionState(router, () => false, null!, sender));
            Assert.Throws<ArgumentNullException>(() => new PlayerSessionState(router, () => false, decoder, null!));
            Assert.Throws<ArgumentNullException>(() => new SpectatorSessionState(null!, decoder, sender));
            Assert.Throws<ArgumentNullException>(() => new SpectatorSessionState("g1", null!, sender));
            Assert.Throws<ArgumentNullException>(() => new SpectatorSessionState("g1", decoder, null!));
            Assert.Throws<ArgumentNullException>(() => CommandMessageFactory.WithPlayerId(null!, "p1"));

            CommandDescription? captured = null;
            router.Route(Arg.Do<CommandDescription>(c => captured = c)).Returns(MessageRoutingStatus.Accepted);
            var messageCount = 0;
            var playerState = new PlayerSessionState(
                router,
                () => false,
                decoder,
                sender,
                authenticatedPlayerId: "auth-player-1",
                onMessageReceived: () => messageCount++);

            playerState.HandleMessage(Encoding.UTF8.GetBytes("""{"game_id":"g1","type":"Commands.Move","player_id":"spoofed","game_item_id":1}"""));
            Assert.Equal(1, messageCount);
            Assert.NotNull(captured);
            Assert.Equal("auth-player-1", captured.PlayerId);

            playerState.HandleMessage(Encoding.UTF8.GetBytes("{bad-json"));
            Assert.True(sender.Reader.TryRead(out var errInvalid));
            Assert.Equal("invalid_json", JsonDocument.Parse(errInvalid).RootElement.GetProperty("code").GetString());

            var pausedState = new PlayerSessionState(router, () => true, decoder, sender);
            pausedState.HandleMessage(Encoding.UTF8.GetBytes("""{"game_id":"g1","type":"Commands.Move","game_item_id":1}"""));
            Assert.True(sender.Reader.TryRead(out var errPaused));
            Assert.Equal("ingress_paused", JsonDocument.Parse(errPaused).RootElement.GetProperty("message").GetString());

            router.Route(Arg.Any<CommandDescription>()).Returns(MessageRoutingStatus.GameNotFound);
            playerState.HandleMessage(Encoding.UTF8.GetBytes("""{"game_id":"missing","type":"Commands.Move","game_item_id":1}"""));
            Assert.True(sender.Reader.TryRead(out var errNotFound));
            Assert.Equal("game_not_found", JsonDocument.Parse(errNotFound).RootElement.GetProperty("code").GetString());

            router.Route(Arg.Any<CommandDescription>()).Returns(MessageRoutingStatus.QueueFull);
            playerState.HandleMessage(Encoding.UTF8.GetBytes("""{"game_id":"g1","type":"Commands.Move","game_item_id":1}"""));
            Assert.True(sender.Reader.TryRead(out var errBusy));
            Assert.Equal("busy", JsonDocument.Parse(errBusy).RootElement.GetProperty("code").GetString());

            var spectatorRouter = Substitute.For<IGameRouter>();
            var spectatorSender = CreateSender();
            var spectatorState = new SpectatorSessionState("g-spec", decoder, spectatorSender);
            spectatorState.HandleMessage(Encoding.UTF8.GetBytes("""{"game_id":"g-spec","type":"Commands.Move","game_item_id":1}"""));
            spectatorRouter.DidNotReceive().Route(Arg.Any<CommandDescription>());
            Assert.True(spectatorSender.Reader.TryRead(out var specErr));
            var specDoc = JsonDocument.Parse(specErr);
            Assert.Equal("spectator_read_only", specDoc.RootElement.GetProperty("code").GetString());
            Assert.Equal("g-spec", specDoc.RootElement.GetProperty("game_id").GetString());
        }

        [Fact]
        public async Task WebSocket_SpectatorReceivesInitialSnapshotReadOnlyErrorAndMetricsUpdate()
        {
            var startedTcs = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));

            var serverTask = ServerBootstrap.RunAsync(
                ["--urls", "http://127.0.0.1:0"],
                cts.Token,
                null,
                uri => startedTcs.TrySetResult(uri));

            var baseUri = await startedTcs.Task.WaitAsync(cts.Token);
            using var http = new HttpClient();

            var createResp = await http.PostAsync(
                new Uri(baseUri, "/games"),
                new StringContent(
                    JsonSerializer.Serialize(new
                    {
                        game_id = "spec-game-1",
                        rules_json = InProcessMatchE2ETests.StandardMatchRulesJson,
                        thread_index = 0,
                        command_limit = 32,
                    }),
                    Encoding.UTF8,
                    "application/json"),
                cts.Token);
            Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);

            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{baseUri.Port}/ws?gameId=spec-game-1&mode=spectator"), cts.Token);

            var initialFrame = await ReceiveTextAsync(ws, cts.Token);
            using (var doc = JsonDocument.Parse(initialFrame))
            {
                Assert.Equal("state", doc.RootElement.GetProperty("kind").GetString());
                Assert.Equal("spec-game-1", doc.RootElement.GetProperty("game_id").GetString());
            }

            var metricsWhileConnected = await http.GetStringAsync(new Uri(baseUri, "/metrics"), cts.Token);
            Assert.Contains("spacebattle_spectators_total 1\n", metricsWhileConnected, StringComparison.Ordinal);

            var cmdJson = """{"game_id":"spec-game-1","type":"Commands.StartAction","game_item_id":1}""";
            await ws.SendAsync(Encoding.UTF8.GetBytes(cmdJson), WebSocketMessageType.Text, true, cts.Token);
            var errorFrame = await ReceiveTextAsync(ws, cts.Token);
            using (var doc = JsonDocument.Parse(errorFrame))
            {
                Assert.Equal("spectator_read_only", doc.RootElement.GetProperty("code").GetString());
            }

            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", cts.Token);

            var deadline = DateTime.UtcNow.AddSeconds(5);
            var metricsAfter = string.Empty;
            while (DateTime.UtcNow < deadline)
            {
                metricsAfter = await http.GetStringAsync(new Uri(baseUri, "/metrics"), cts.Token);
                if (metricsAfter.Contains("spacebattle_spectators_total 0\n", StringComparison.Ordinal))
                {
                    break;
                }

                await Task.Delay(25, cts.Token);
            }

            Assert.Contains("spacebattle_spectators_total 0\n", metricsAfter, StringComparison.Ordinal);

            using var missingWs = new ClientWebSocket();
            await missingWs.ConnectAsync(new Uri($"ws://127.0.0.1:{baseUri.Port}/ws?gameId=missing-game&mode=spectator"), cts.Token);
            await missingWs.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", cts.Token);

            Assert.Equal(HttpStatusCode.OK, (await http.PostAsync(new Uri(baseUri, "/admin/shutdown"), null, cts.Token)).StatusCode);
            await serverTask.WaitAsync(cts.Token);
        }

        [Fact]
        public async Task WebSocket_AuthAndModeValidation_RejectsUnauthorizedAndSpectatorAsPlayer()
        {
            var startedTcs = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));

            var serverTask = ServerBootstrap.RunAsync(
                [
                    "--urls", "http://127.0.0.1:0",
                    "--require-auth",
                    "--auth-secret", "ws-auth-secret-123",
                    "--admin-user", "admin",
                    "--admin-password", "admin-pw",
                ],
                cts.Token,
                null,
                uri => startedTcs.TrySetResult(uri));

            var baseUri = await startedTcs.Task.WaitAsync(cts.Token);
            using var http = new HttpClient();

            var spectatorReg = await http.PostAsync(
                new Uri(baseUri, "/auth/register"),
                new StringContent("""{"username":"viewer","password":"pw","role":"Spectator"}""", Encoding.UTF8, "application/json"),
                cts.Token);
            var spectatorToken = JsonDocument.Parse(await spectatorReg.Content.ReadAsStringAsync(cts.Token))
                .RootElement.GetProperty("token").GetString()!;

            var adminLogin = await http.PostAsync(
                new Uri(baseUri, "/auth/login"),
                new StringContent("""{"username":"admin","password":"admin-pw"}""", Encoding.UTF8, "application/json"),
                cts.Token);
            var adminToken = JsonDocument.Parse(await adminLogin.Content.ReadAsStringAsync(cts.Token))
                .RootElement.GetProperty("token").GetString()!;

            using (var unauthWs = new ClientWebSocket())
            {
                await Assert.ThrowsAsync<WebSocketException>(async () =>
                    await unauthWs.ConnectAsync(new Uri($"ws://127.0.0.1:{baseUri.Port}/ws?gameId=g1"), cts.Token));
            }

            using (var forbiddenWs = new ClientWebSocket())
            {
                await Assert.ThrowsAsync<WebSocketException>(async () =>
                    await forbiddenWs.ConnectAsync(
                        new Uri($"ws://127.0.0.1:{baseUri.Port}/ws?gameId=g1&mode=player&token={spectatorToken}"),
                        cts.Token));
            }

            using (var badModeWs = new ClientWebSocket())
            {
                await Assert.ThrowsAsync<WebSocketException>(async () =>
                    await badModeWs.ConnectAsync(
                        new Uri($"ws://127.0.0.1:{baseUri.Port}/ws?gameId=g1&mode=unknown&token={spectatorToken}"),
                        cts.Token));
            }

            using (var defaultSpectatorWs = new ClientWebSocket())
            {
                await defaultSpectatorWs.ConnectAsync(
                    new Uri($"ws://127.0.0.1:{baseUri.Port}/ws?gameId=g1&token={spectatorToken}"),
                    cts.Token);
                await defaultSpectatorWs.SendAsync(
                    Encoding.UTF8.GetBytes("""{"game_id":"g1","type":"Commands.Move","game_item_id":1}"""),
                    WebSocketMessageType.Text,
                    true,
                    cts.Token);
                var frame = await ReceiveTextAsync(defaultSpectatorWs, cts.Token);
                Assert.Equal("spectator_read_only", JsonDocument.Parse(frame).RootElement.GetProperty("code").GetString());
                await defaultSpectatorWs.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", cts.Token);
            }

            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
            Assert.Equal(HttpStatusCode.OK, (await http.PostAsync(new Uri(baseUri, "/admin/shutdown"), null, cts.Token)).StatusCode);
            await serverTask.WaitAsync(cts.Token);
        }

        [Fact]
        public async Task TwoServerHttpMigration_PublishesGameMigratedEventToSpectator()
        {
            var started1 = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
            var started2 = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));

            var server1 = ServerBootstrap.RunAsync(
                ["--urls", "http://127.0.0.1:0"],
                cts.Token,
                null,
                uri => started1.TrySetResult(uri));
            var server2 = ServerBootstrap.RunAsync(
                ["--urls", "http://127.0.0.1:0"],
                cts.Token,
                null,
                uri => started2.TrySetResult(uri));

            var uri1 = await started1.Task.WaitAsync(cts.Token);
            var uri2 = await started2.Task.WaitAsync(cts.Token);
            var targetUrl = uri2.ToString().TrimEnd('/');
            using var http = new HttpClient();

            var createResp = await http.PostAsync(
                new Uri(uri1, "/games"),
                new StringContent(
                    JsonSerializer.Serialize(new
                    {
                        game_id = "mig-event-1",
                        rules_json = InProcessMatchE2ETests.StandardMatchRulesJson,
                        thread_index = 0,
                        command_limit = 32,
                    }),
                    Encoding.UTF8,
                    "application/json"),
                cts.Token);
            Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);

            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{uri1.Port}/ws?gameId=mig-event-1&mode=spectator"), cts.Token);
            var initial = await ReceiveTextAsync(ws, cts.Token);
            Assert.Equal("state", JsonDocument.Parse(initial).RootElement.GetProperty("kind").GetString());

            var migResp = await http.PostAsync(
                new Uri(uri1, "/migrate/start"),
                new StringContent(
                    JsonSerializer.Serialize(new { game_id = "mig-event-1", target_url = targetUrl }),
                    Encoding.UTF8,
                    "application/json"),
                cts.Token);
            Assert.Equal(HttpStatusCode.OK, migResp.StatusCode);

            var migratedFrame = await ReceiveTextAsync(ws, cts.Token);
            using (var doc = JsonDocument.Parse(migratedFrame))
            {
                Assert.Equal("game_migrated", doc.RootElement.GetProperty("type").GetString());
                Assert.Equal("mig-event-1", doc.RootElement.GetProperty("game_id").GetString());
                Assert.Equal(targetUrl, doc.RootElement.GetProperty("target_url").GetString());
            }

            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", cts.Token);
            Assert.Equal(HttpStatusCode.OK, (await http.PostAsync(new Uri(uri1, "/admin/shutdown"), null, cts.Token)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await http.PostAsync(new Uri(uri2, "/admin/shutdown"), null, cts.Token)).StatusCode);
            await Task.WhenAll(server1, server2).WaitAsync(cts.Token);
        }
    }
}
