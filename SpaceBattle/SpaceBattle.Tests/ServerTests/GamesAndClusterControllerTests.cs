using System.Net;
using System.Text;
using System.Text.Json;
using App;
using App.Scopes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using SpaceBattle.Lib;
using SpaceBattle.Server;

namespace SpaceBattle.Test
{
    [Collection("Benchmarks")]
    public class GamesAndClusterControllerTests : IDisposable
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
            var dir = Path.Combine(Path.GetTempPath(), "SpaceBattle.ControlApiTests." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            _tempDirs.Add(dir);
            return dir;
        }

        private static void EmitEmptyPlugin(string outputPath)
        {
            const string source = """
                using App;
                namespace EmptyControlPlugin
                {
                    public sealed class RegisterEmptyCommand : ICommand
                    {
                        public void Execute()
                        {
                            Ioc.Resolve<ICommand>(
                                "IoC.Register",
                                "Plugin.Control.Marker",
                                (System.Func<object[], object>)(_ => "ok")).Execute();
                        }
                    }
                }
                """;
            var references = ScopedAssemblyCatalogFactory.CreateDefault().MetadataReferences;
            var compilation = CSharpCompilation.Create(
                "EmptyControlPlugin",
                [CSharpSyntaxTree.ParseText(source)],
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var result = compilation.Emit(outputPath);
            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        }

        [Fact]
        public async Task GamesMigrateThreadClusterStateMetricsAndCors_WorkEndToEnd()
        {
            var pluginDir = CreateTempDir();
            EmitEmptyPlugin(Path.Combine(pluginDir, "EmptyControlPlugin.dll"));

            var startedTcs = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));

            ServerRuntimeState runtime = null!;
            var serverTask = ServerBootstrap.RunAsync(
                [
                    "--urls", "http://127.0.0.1:0",
                    "--node-name", "node-alpha",
                    "--cors-origins", "http://localhost:5173",
                ],
                cts.Token,
                _ => runtime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State"),
                uri => startedTcs.TrySetResult(uri));

            var baseUri = await startedTcs.Task.WaitAsync(cts.Token);
            using var http = new HttpClient();

            var corsReq = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, "/games"));
            corsReq.Headers.Add("Origin", "http://localhost:5173");
            var corsResp = await http.SendAsync(corsReq, cts.Token);
            Assert.Equal(HttpStatusCode.OK, corsResp.StatusCode);
            Assert.True(corsResp.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowedOrigins));
            Assert.Contains("http://localhost:5173", allowedOrigins);
            Assert.Equal("[]", await corsResp.Content.ReadAsStringAsync(cts.Token));

            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(new Uri(baseUri, "/games/nope"), cts.Token)).StatusCode);

            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await http.PostAsync(new Uri(baseUri, "/games"), new StringContent("{bad", Encoding.UTF8, "application/json"), cts.Token)).StatusCode);
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await http.PostAsync(new Uri(baseUri, "/games"), new StringContent("""{"rules_json":"","thread_index":0,"command_limit":10}""", Encoding.UTF8, "application/json"), cts.Token)).StatusCode);
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await http.PostAsync(new Uri(baseUri, "/games"), new StringContent("""{"rules_json":"{}","thread_index":0,"command_limit":0}""", Encoding.UTF8, "application/json"), cts.Token)).StatusCode);
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await http.PostAsync(new Uri(baseUri, "/games"), new StringContent("""{"rules_json":"{}","thread_index":-1,"command_limit":10}""", Encoding.UTF8, "application/json"), cts.Token)).StatusCode);
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await http.PostAsync(new Uri(baseUri, "/games"), new StringContent("""{"rules_json":"{}","thread_index":99,"command_limit":10}""", Encoding.UTF8, "application/json"), cts.Token)).StatusCode);
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await http.PostAsync(new Uri(baseUri, "/games"), new StringContent("""{"rules_json":"{not-json","thread_index":0,"command_limit":10}""", Encoding.UTF8, "application/json"), cts.Token)).StatusCode);

            var createJsonResp = await http.PostAsync(
                new Uri(baseUri, "/games"),
                new StringContent(
                    JsonSerializer.Serialize(new
                    {
                        game_id = "ctrl-game-1",
                        rules_json = InProcessMatchE2ETests.StandardMatchRulesJson,
                        thread_index = 0,
                        command_limit = 32,
                    }),
                    Encoding.UTF8,
                    "application/json"),
                cts.Token);
            Assert.Equal(HttpStatusCode.Created, createJsonResp.StatusCode);

            var dupResp = await http.PostAsync(
                new Uri(baseUri, "/games"),
                new StringContent(
                    JsonSerializer.Serialize(new
                    {
                        game_id = "ctrl-game-1",
                        rules_json = InProcessMatchE2ETests.StandardMatchRulesJson,
                        thread_index = 0,
                        command_limit = 32,
                    }),
                    Encoding.UTF8,
                    "application/json"),
                cts.Token);
            Assert.Equal(HttpStatusCode.Conflict, dupResp.StatusCode);

            var autoGameResp = await http.PostAsync(
                new Uri(baseUri, "/games"),
                new StringContent(
                    JsonSerializer.Serialize(new
                    {
                        rules_json = InProcessMatchE2ETests.StandardMatchRulesJson,
                        thread_index = 0,
                        command_limit = 32,
                    }),
                    Encoding.UTF8,
                    "application/json"),
                cts.Token);
            Assert.Equal(HttpStatusCode.Created, autoGameResp.StatusCode);

            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await http.PostAsync(new Uri(baseUri, "/games/from-text"), new StringContent("   ", Encoding.UTF8, "text/plain"), cts.Token)).StatusCode);
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await http.PostAsync(new Uri(baseUri, "/games/from-text"), new StringContent("Непонятная строка", Encoding.UTF8, "text/plain"), cts.Token)).StatusCode);

            const string dsl = "В игре есть Корабль\nКорабль может Лететь\nЛететь включает CheckFuel, Move\nCheckFuel до Move";
            var fromTextResp = await http.PostAsync(
                new Uri(baseUri, "/games/from-text?gameId=dsl-game-1"),
                new StringContent(dsl, Encoding.UTF8, "text/plain"),
                cts.Token);
            Assert.Equal(HttpStatusCode.Created, fromTextResp.StatusCode);
            var fromTextDoc = JsonDocument.Parse(await fromTextResp.Content.ReadAsStringAsync(cts.Token));
            Assert.Equal("dsl-game-1", fromTextDoc.RootElement.GetProperty("game_id").GetString());
            Assert.Contains("CheckFuel", fromTextDoc.RootElement.GetProperty("rules_json").GetString(), StringComparison.Ordinal);

            var dupTextResp = await http.PostAsync(
                new Uri(baseUri, "/games/from-text?gameId=dsl-game-1"),
                new StringContent(dsl, Encoding.UTF8, "text/plain"),
                cts.Token);
            Assert.Equal(HttpStatusCode.Conflict, dupTextResp.StatusCode);

            var autoTextResp = await http.PostAsync(
                new Uri(baseUri, "/games/from-text"),
                new StringContent(dsl, Encoding.UTF8, "text/plain"),
                cts.Token);
            Assert.Equal(HttpStatusCode.Created, autoTextResp.StatusCode);

            var gameDetailResp = await http.GetAsync(new Uri(baseUri, "/games/ctrl-game-1"), cts.Token);
            Assert.Equal(HttpStatusCode.OK, gameDetailResp.StatusCode);
            Assert.Equal("running", JsonDocument.Parse(await gameDetailResp.Content.ReadAsStringAsync(cts.Token)).RootElement.GetProperty("status").GetString());

            runtime.Games["ctrl-game-1"].Game.IsGameOver = true;
            var finishedDetail = await http.GetStringAsync(new Uri(baseUri, "/games/ctrl-game-1"), cts.Token);
            Assert.Equal("finished", JsonDocument.Parse(finishedDetail).RootElement.GetProperty("status").GetString());

            var gamesList = JsonDocument.Parse(await http.GetStringAsync(new Uri(baseUri, "/games"), cts.Token));
            Assert.Equal(4, gamesList.RootElement.GetArrayLength());

            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await http.PostAsync(new Uri(baseUri, "/migrate/thread"), new StringContent("{bad", Encoding.UTF8, "application/json"), cts.Token)).StatusCode);
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await http.PostAsync(new Uri(baseUri, "/migrate/thread"), new StringContent("""{"game_id":"","target_thread_index":1}""", Encoding.UTF8, "application/json"), cts.Token)).StatusCode);
            Assert.Equal(
                HttpStatusCode.NotFound,
                (await http.PostAsync(new Uri(baseUri, "/migrate/thread"), new StringContent("""{"game_id":"missing","target_thread_index":1}""", Encoding.UTF8, "application/json"), cts.Token)).StatusCode);
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await http.PostAsync(new Uri(baseUri, "/migrate/thread"), new StringContent("""{"game_id":"ctrl-game-1","target_thread_index":-1}""", Encoding.UTF8, "application/json"), cts.Token)).StatusCode);
            Assert.Equal(
                HttpStatusCode.BadRequest,
                (await http.PostAsync(new Uri(baseUri, "/migrate/thread"), new StringContent("""{"game_id":"ctrl-game-1","target_thread_index":99}""", Encoding.UTF8, "application/json"), cts.Token)).StatusCode);

            var migrateResp = await http.PostAsync(
                new Uri(baseUri, "/migrate/thread"),
                new StringContent("""{"game_id":"ctrl-game-1","target_thread_index":1}""", Encoding.UTF8, "application/json"),
                cts.Token);
            Assert.Equal(HttpStatusCode.OK, migrateResp.StatusCode);
            var migBody = JsonDocument.Parse(await migrateResp.Content.ReadAsStringAsync(cts.Token));
            Assert.Equal("transferred", migBody.RootElement.GetProperty("status").GetString());
            Assert.Equal(1, migBody.RootElement.GetProperty("target_thread_index").GetInt32());

            var reloadResp = await http.PostAsync(
                new Uri(baseUri, $"/admin/hot-reload?pluginsDir={Uri.EscapeDataString(pluginDir)}"),
                null,
                cts.Token);
            Assert.Equal(HttpStatusCode.OK, reloadResp.StatusCode);

            new InSeparateScopeCommand(
                runtime.Games["ctrl-game-1"].Game.Scope,
                new DelegatingCommand(() =>
                    Ioc.Resolve<ICommand>(
                        "Exception.Handle",
                        new DelegatingCommand(() => { }),
                        new InvalidOperationException("cluster-probe-error")).Execute())).Execute();

            var clusterJson = await http.GetStringAsync(new Uri(baseUri, "/cluster/state"), cts.Token);
            using (var doc = JsonDocument.Parse(clusterJson))
            {
                Assert.Equal("node-alpha", doc.RootElement.GetProperty("node_name").GetString());
                Assert.Equal(2, doc.RootElement.GetProperty("scope_version").GetInt32());
                Assert.False(doc.RootElement.GetProperty("ingress_paused").GetBoolean());
                Assert.Equal(2, doc.RootElement.GetProperty("threads").GetArrayLength());
                Assert.Contains("cluster-probe-error", doc.RootElement.GetProperty("recent_exceptions").EnumerateArray().Select(e => e.GetString()));
            }

            var metricsResp = await http.GetAsync(new Uri(baseUri, "/metrics"), cts.Token);
            Assert.Equal(HttpStatusCode.OK, metricsResp.StatusCode);
            Assert.Equal("text/plain; version=0.0.4", metricsResp.Content.Headers.ContentType!.ToString());
            var metrics = await metricsResp.Content.ReadAsStringAsync(cts.Token);
            Assert.Contains("spacebattle_messages_total ", metrics, StringComparison.Ordinal);
            Assert.Contains("spacebattle_active_games 4\n", metrics, StringComparison.Ordinal);
            Assert.Contains("spacebattle_queue_depth ", metrics, StringComparison.Ordinal);
            Assert.Contains("spacebattle_errors_total ", metrics, StringComparison.Ordinal);
            Assert.Contains("spacebattle_migrations_total 1\n", metrics, StringComparison.Ordinal);
            Assert.Contains("spacebattle_hot_reloads_total 1\n", metrics, StringComparison.Ordinal);
            Assert.Contains("spacebattle_spectators_total 0\n", metrics, StringComparison.Ordinal);

            Assert.Equal(HttpStatusCode.OK, (await http.PostAsync(new Uri(baseUri, "/admin/shutdown"), null, cts.Token)).StatusCode);
            await serverTask.WaitAsync(cts.Token);
        }

        [Fact]
        public void ServerMetrics_AndDefaultCors_WorkAsExpected()
        {
            var context = ServerRegisterController.Initialize([], null);
            try
            {
                Assert.Contains("*", context.Options.CorsOrigins);
                Assert.Equal("node-1", context.Options.NodeName);
                Assert.False(context.Options.RequireAuth);

                context.Metrics.IncrementMessages();
                context.Metrics.IncrementErrors();
                context.Metrics.IncrementMigrations();
                context.Metrics.IncrementHotReloads();
                context.Metrics.IncrementSpectators();

                Assert.Equal(1, context.Metrics.MessagesTotal);
                Assert.Equal(1, context.Metrics.ErrorsTotal);
                Assert.Equal(1, context.Metrics.MigrationsTotal);
                Assert.Equal(1, context.Metrics.HotReloadsTotal);
                Assert.Equal(1, context.Metrics.SpectatorsTotal);

                context.Metrics.DecrementSpectators();
                Assert.Equal(0, context.Metrics.SpectatorsTotal);

                var sessionFactory = ServerRegisterController.CreateWebSocketSessionFactory(context);
                var (sender, loop) = sessionFactory.Create();
                Assert.NotNull(sender);
                Assert.NotNull(loop);
            }
            finally
            {
                context.ServerRuntime.StopAllThreads(hard: true);
            }
        }
    }
}
