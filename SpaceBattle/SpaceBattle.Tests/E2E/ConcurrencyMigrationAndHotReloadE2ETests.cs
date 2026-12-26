using System.Net;
using System.Text;
using System.Text.Json;
using App;
using App.Scopes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using SpaceBattle.Lib;
using SpaceBattle.Server;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Test
{
    [Collection("Benchmarks")]
    public class ConcurrencyMigrationAndHotReloadE2ETests : IDisposable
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

        private string CreateTempDir()
        {
            var dir = Path.Combine(Path.GetTempPath(), "SpaceBattle.E2EPlugin." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            _tempDirs.Add(dir);
            return dir;
        }

        private static void EmitPluginDll(string assemblyName, string source, string outputPath)
        {
            var references = ScopedAssemblyCatalogFactory.CreateDefault().MetadataReferences;
            var compilation = CSharpCompilation.Create(
                assemblyName,
                [CSharpSyntaxTree.ParseText(source)],
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            var result = compilation.Emit(outputPath);
            if (!result.Success)
            {
                throw new InvalidOperationException(string.Join(Environment.NewLine, result.Diagnostics));
            }
        }

        private static MatchState ReadMatchState(TransferableGame game)
        {
            MatchState state = null!;
            new InSeparateScopeCommand(
                game.Scope,
                new DelegatingCommand(() => state = Ioc.Resolve<MatchState>("Game.Match.State"))).Execute();
            return state;
        }

        [Fact]
        public async Task InterThreadMigration_WithGameProxy_FinishesMatchToVictoryOnTargetThread()
        {
            var context = ServerRegisterController.Initialize(["--urls", "http://127.0.0.1:0"], null);
            try
            {
                TransferableGame game = null!;
                ServerThread thread1 = null!;
                ServerThread thread2 = null!;

                new InSeparateScopeCommand(
                    context.ServerScope,
                    new DelegatingCommand(() =>
                    {
                        var runtime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
                        thread1 = runtime.Threads[0];
                        thread2 = Ioc.Resolve<ServerThread>("Server.Thread.Create");
                        runtime.EnsureThreadTracked(thread2);
                        thread2.Start();

                        game = Ioc.Resolve<TransferableGame>(
                            "Game.Create.Transferable",
                            thread1,
                            32,
                            "Custom",
                            "mig-thread-1",
                            InProcessMatchE2ETests.StandardMatchRulesJson);
                    })).Execute();

                var fullScript = InProcessMatchE2ETests.BuildPlayer2VictoryScript("mig-thread-1");
                var part1 = ScriptedProxyAgent.Scripted("player-2", fullScript.Take(3).ToList());
                var part2 = ScriptedProxyAgent.Scripted("player-2", fullScript.Skip(3).ToList());

                part1.PlayInProcess(context.Router);

                new InSeparateScopeCommand(
                    context.ServerScope,
                    new DelegatingCommand(() =>
                        Ioc.Resolve<ICommand>("Game.Transfer", game, thread2).Execute())).Execute();

                part2.PlayInProcess(context.Router);

                TransferableGame activeGame = game;
                var deadline = DateTime.UtcNow.AddSeconds(10);
                while (DateTime.UtcNow < deadline)
                {
                    while (activeGame.Successor != null)
                    {
                        activeGame = activeGame.Successor;
                    }

                    if (ReadMatchState(activeGame).IsGameOver)
                    {
                        break;
                    }

                    await Task.Delay(20);
                }

                Assert.Same(thread2, activeGame.Thread);
                var finalState = ReadMatchState(activeGame);
                Assert.True(finalState.IsGameOver);
                Assert.Equal("player-2", finalState.WinnerPlayerId);
            }
            finally
            {
                context.ServerRuntime.StopAllThreads(hard: false);
                await context.ServerRuntime.DisposeRemoteChannelsAsync();
            }
        }

        [Fact]
        public async Task TwoServerHttpMigration_FinishesMatchToVictoryOnServer2()
        {
            var started1 = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
            var started2 = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));

            ServerRuntimeState runtime1 = null!;
            ServerRuntimeState runtime2 = null!;
            IGameRouter router1 = null!;

            var server1 = ServerBootstrap.RunAsync(
                ["--urls", "http://127.0.0.1:0"],
                cts.Token,
                _ =>
                {
                    runtime1 = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
                    router1 = Ioc.Resolve<IGameRouter>("Server.Router");
                    Ioc.Resolve<TransferableGame>(
                        "Game.Create.Transferable",
                        runtime1.Threads[0],
                        32,
                        "Custom",
                        "http-match-1",
                        InProcessMatchE2ETests.StandardMatchRulesJson);
                },
                uri => started1.TrySetResult(uri));

            var server2 = ServerBootstrap.RunAsync(
                ["--urls", "http://127.0.0.1:0"],
                cts.Token,
                _ =>
                {
                    runtime2 = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
                },
                uri => started2.TrySetResult(uri));

            var uri1 = await started1.Task.WaitAsync(cts.Token);
            var uri2 = await started2.Task.WaitAsync(cts.Token);

            var fullScript = InProcessMatchE2ETests.BuildPlayer2VictoryScript("http-match-1");
            ScriptedProxyAgent.Scripted("player-2", fullScript.Take(2).ToList()).PlayInProcess(router1);

            using var http = new HttpClient();
            var migratePayload = JsonSerializer.Serialize(new
            {
                game_id = "http-match-1",
                target_url = uri2.ToString().TrimEnd('/'),
            });
            using var migrateResponse = await http.PostAsync(
                new Uri(uri1, "/migrate/start"),
                new StringContent(migratePayload, Encoding.UTF8, "application/json"),
                cts.Token);
            Assert.Equal(HttpStatusCode.OK, migrateResponse.StatusCode);

            ScriptedProxyAgent.Scripted("player-2", fullScript.Skip(2).ToList()).PlayInProcess(router1);

            var deadline = DateTime.UtcNow.AddSeconds(15);
            MatchState? finalState = null;
            while (DateTime.UtcNow < deadline)
            {
                if (runtime2.Games.TryGetValue("http-match-1", out var entry))
                {
                    finalState = ReadMatchState(entry.Game);
                    if (finalState.IsGameOver)
                    {
                        break;
                    }
                }

                await Task.Delay(25, cts.Token);
            }

            Assert.NotNull(finalState);
            Assert.True(finalState.IsGameOver);
            Assert.Equal("player-2", finalState.WinnerPlayerId);

            Assert.Equal(HttpStatusCode.OK, (await http.PostAsync(new Uri(uri1, "/admin/shutdown"), null, cts.Token)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await http.PostAsync(new Uri(uri2, "/admin/shutdown"), null, cts.Token)).StatusCode);
            await Task.WhenAll(server1, server2).WaitAsync(cts.Token);
        }

        [Fact]
        public async Task HotReloadPlugin_AtomicallyUpdatesLiveMatchBehavior()
        {
            var pluginDir = CreateTempDir();
            const string pluginSource = """
                using System;
                using System.Collections.Generic;
                using App;
                using SpaceBattle.Lib;

                namespace LiveHotReloadPlugin
                {
                    public sealed class RegisterDoubleBurnFuelCommand : ICommand
                    {
                        public void Execute()
                        {
                            Ioc.Resolve<ICommand>(
                                "IoC.Register",
                                "Commands.BurnFuel",
                                (Func<object[], object>)(args =>
                                {
                                    var item = (IDictionary<string, object>)args[0];
                                    return new DelegatingCommand(() =>
                                    {
                                        item["Fuel"] = (int)item["Fuel"] - ((int)item["FuelConsumption"] * 2);
                                    });
                                })).Execute();
                        }
                    }
                }
                """;
            EmitPluginDll("LiveHotReloadPlugin", pluginSource, Path.Combine(pluginDir, "LiveHotReloadPlugin.dll"));

            var started = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            IGameRouter router = null!;
            TransferableGame game = null!;

            var serverTask = ServerBootstrap.RunAsync(
                ["--urls", "http://127.0.0.1:0"],
                cts.Token,
                _ =>
                {
                    router = Ioc.Resolve<IGameRouter>("Server.Router");
                    var runtime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
                    game = Ioc.Resolve<TransferableGame>(
                        "Game.Create.Transferable",
                        runtime.Threads[0],
                        32,
                        "Custom",
                        "hot-match-1",
                        InProcessMatchE2ETests.StandardMatchRulesJson);
                },
                uri => started.TrySetResult(uri));

            var baseUri = await started.Task.WaitAsync(cts.Token);

            router.Route(new CommandDescription
            {
                Id = "move-before",
                GameId = "hot-match-1",
                PlayerId = "player-2",
                Type = "Macro.Move",
                GameItemId = 3,
                Step = 0,
            });

            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (game.CurrentStep < 1 && DateTime.UtcNow < deadline)
            {
                await Task.Delay(15, cts.Token);
            }

            Assert.Equal(99, (int)game.Repository.Get(3)["Fuel"]);

            using var http = new HttpClient();
            using var reloadResponse = await http.PostAsync(
                new Uri(baseUri, $"/admin/hot-reload?pluginsDir={Uri.EscapeDataString(pluginDir)}"),
                null,
                cts.Token);
            Assert.Equal(HttpStatusCode.OK, reloadResponse.StatusCode);

            router.Route(new CommandDescription
            {
                Id = "move-after",
                GameId = "hot-match-1",
                PlayerId = "player-2",
                Type = "Macro.Move",
                GameItemId = 3,
                Step = 1,
            });

            deadline = DateTime.UtcNow.AddSeconds(5);
            while (game.CurrentStep < 2 && DateTime.UtcNow < deadline)
            {
                await Task.Delay(15, cts.Token);
            }

            Assert.Equal(97, (int)game.Repository.Get(3)["Fuel"]);

            Assert.Equal(HttpStatusCode.OK, (await http.PostAsync(new Uri(baseUri, "/admin/shutdown"), null, cts.Token)).StatusCode);
            await serverTask.WaitAsync(cts.Token);
        }
    }
}
