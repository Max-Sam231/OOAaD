using System.Text.Json;
using App;
using App.Scopes;
using SpaceBattle.Lib;
using SpaceBattle.Server;

namespace SpaceBattle.Test
{
    [Collection("Benchmarks")]
    public class WebSocketMatchE2ETests : IDisposable
    {
        public void Dispose()
        {
            new InitCommand().Execute();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
        }

        [Fact]
        public async Task LoopbackWebSocketMatch_Player1Silent_Player2WinsAndReceivesGameOver()
        {
            var startedTcs = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));

            var serverTask = ServerBootstrap.RunAsync(
                ["--urls", "http://127.0.0.1:0"],
                cts.Token,
                _ =>
                {
                    var runtime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
                    Ioc.Resolve<TransferableGame>(
                        "Game.Create.Transferable",
                        runtime.Threads[0],
                        32,
                        "Custom",
                        "ws-match-1",
                        InProcessMatchE2ETests.StandardMatchRulesJson);
                },
                uri => startedTcs.TrySetResult(uri));

            var baseUri = await startedTcs.Task.WaitAsync(cts.Token);
            var wsUri = new Uri($"ws://127.0.0.1:{baseUri.Port}/ws?gameId=ws-match-1");

            var player1 = ScriptedProxyAgent.Silent("player-1");
            var player2 = ScriptedProxyAgent.Scripted(
                "player-2",
                InProcessMatchE2ETests.BuildPlayer2VictoryScript("ws-match-1"));

            static bool HasGameOver(IReadOnlyList<string> frames)
            {
                for (var i = 0; i < frames.Count; i++)
                {
                    using var doc = JsonDocument.Parse(frames[i]);
                    if (doc.RootElement.TryGetProperty("kind", out var kind)
                        && string.Equals(kind.GetString(), "game_over", StringComparison.Ordinal))
                    {
                        return true;
                    }
                }

                return false;
            }

            var p1Task = player1.PlayWebSocketAsync(wsUri, HasGameOver, cts.Token);
            var p2Task = player2.PlayWebSocketAsync(wsUri, HasGameOver, cts.Token);

            var results = await Task.WhenAll(p1Task, p2Task).WaitAsync(cts.Token);

            foreach (var frames in results)
            {
                Assert.Contains(frames, f =>
                {
                    using var doc = JsonDocument.Parse(f);
                    return string.Equals(doc.RootElement.GetProperty("kind").GetString(), "state", StringComparison.Ordinal);
                });

                var gameOverFrame = frames.First(f =>
                {
                    using var doc = JsonDocument.Parse(f);
                    return string.Equals(doc.RootElement.GetProperty("kind").GetString(), "game_over", StringComparison.Ordinal);
                });

                using var goDoc = JsonDocument.Parse(gameOverFrame);
                Assert.Equal("ws-match-1", goDoc.RootElement.GetProperty("game_id").GetString());
                Assert.Equal("finished", goDoc.RootElement.GetProperty("status").GetString());
                Assert.Equal("player-2", goDoc.RootElement.GetProperty("winner").GetString());
                Assert.Equal(0, goDoc.RootElement.GetProperty("alive_ships").GetProperty("player-1").GetInt32());
                Assert.Equal(1, goDoc.RootElement.GetProperty("alive_ships").GetProperty("player-2").GetInt32());
            }

            using var http = new HttpClient();
            using var shutdownResponse = await http.PostAsync(new Uri(baseUri, "/admin/shutdown"), null, cts.Token);
            Assert.Equal(System.Net.HttpStatusCode.OK, shutdownResponse.StatusCode);
            await serverTask.WaitAsync(cts.Token);
        }
    }
}
