using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using App;
using App.Scopes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using SpaceBattle.Lib;
using SpaceBattle.Server;
using SpaceBattle.Server.Api;
using SpaceBattle.Server.Api.Controllers;

namespace SpaceBattle.Test
{
    public class ServerRemainingIfEliminationTests : IDisposable
    {
        public ServerRemainingIfEliminationTests()
        {
            new InitCommand().Execute();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
        }

        public void Dispose()
        {
            new InitCommand().Execute();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
        }

        private static ChannelClientMessageSending CreateSender(int capacity = 16)
        {
            var channel = Channel.CreateBounded<ReadOnlyMemory<byte>>(
                new BoundedChannelOptions(capacity)
                {
                    SingleReader = true,
                    SingleWriter = false,
                    FullMode = BoundedChannelFullMode.DropOldest,
                });
            return new ChannelClientMessageSending(channel);
        }

        [Fact]
        public void CommandMessageFactory_TryDecodeHandlesAllInvalidAndValidCases()
        {
            var factory = new CommandMessageFactory();

            Assert.False(factory.TryDecode(Encoding.UTF8.GetBytes("{invalid"), out var badJsonMsg, out var badJsonErr));
            Assert.Null(badJsonMsg);
            Assert.Equal("invalid_json", badJsonErr);

            Assert.False(factory.TryDecode(Encoding.UTF8.GetBytes("null"), out var nullMsg, out var nullErr));
            Assert.Null(nullMsg);
            Assert.Equal("invalid_message", nullErr);

            Assert.False(factory.TryDecode(Encoding.UTF8.GetBytes("""{"game_id":"   ","type":"Commands.Move"}"""), out var blankGameMsg, out var blankGameErr));
            Assert.Null(blankGameMsg);
            Assert.Equal("invalid_message", blankGameErr);

            Assert.False(factory.TryDecode(Encoding.UTF8.GetBytes("""{"game_id":"g1","type":"  "}"""), out var blankTypeMsg, out var blankTypeErr));
            Assert.Null(blankTypeMsg);
            Assert.Equal("invalid_message", blankTypeErr);

            Assert.True(factory.TryDecode(Encoding.UTF8.GetBytes("""{"game_id":"g1","type":"Commands.Move"}"""), out var validMsg, out var validErr));
            Assert.NotNull(validMsg);
            Assert.Equal("g1", validMsg.GameId);
            Assert.Equal("Commands.Move", validMsg.Type);
            Assert.Equal(string.Empty, validErr);
        }

        [Fact]
        public void CommandMessageFactory_DecodeArgumentsAndEncodeTickStateHandleAllBranches()
        {
            var codecs = new SnapshotValueCodecs();
            codecs.Add(
                typeof(int),
                value => JsonSerializer.SerializeToElement((int)value),
                element => element.GetInt32());

            Assert.Null(CommandMessageFactory.DecodeArguments(new CommandDescription { Args = null }, codecs));
            Assert.Null(CommandMessageFactory.DecodeArguments(new CommandDescription { Args = new Dictionary<string, Dictionary<string, JsonElement>>() }, codecs));

            var encodedInt = new Dictionary<string, JsonElement>
            {
                ["type"] = JsonSerializer.SerializeToElement(typeof(int).FullName!),
                ["value"] = JsonSerializer.SerializeToElement(42),
            };
            var args = CommandMessageFactory.DecodeArguments(
                new CommandDescription
                {
                    Args = new Dictionary<string, Dictionary<string, JsonElement>> { ["speed"] = encodedInt },
                },
                codecs);

            Assert.NotNull(args);
            Assert.Equal(1, args.Count);
            Assert.True(args.Contains("speed"));
            Assert.Equal(42, args.Get<int>("speed"));
            Assert.Single(args.Entries);
            var missingEx = Assert.Throws<KeyNotFoundException>(() => args.Get<int>("missing"));
            Assert.Equal("Command argument 'missing' was not found.", missingEx.Message);

            var repo = new EnumerableGameObjectRepository();
            repo.Set(1, new Dictionary<string, object>
            {
                ["known"] = 7,
                ["unknown"] = new object(),
            });

            var runningJson = CommandMessageFactory.EncodeTickState("g1", 3, "running", null, repo, repo, codecs);
            using var runningDoc = JsonDocument.Parse(runningJson);
            Assert.Equal(JsonValueKind.Null, runningDoc.RootElement.GetProperty("winner").ValueKind);
            var obj1Running = runningDoc.RootElement.GetProperty("objects").GetProperty("1");
            Assert.True(obj1Running.TryGetProperty("known", out var knownProp));
            Assert.Equal(7, knownProp.GetProperty("value").GetInt32());
            Assert.False(obj1Running.TryGetProperty("unknown", out _));

            var finishedJson = CommandMessageFactory.EncodeTickState("g1", 4, "finished", "p1", repo, repo, codecs);
            using var finishedDoc = JsonDocument.Parse(finishedJson);
            Assert.Equal("p1", finishedDoc.RootElement.GetProperty("winner").GetString());
        }

        [Fact]
        public void GameConnectionRegistry_HandlesMissingSingleMultipleAndPublish()
        {
            var registry = new GameConnectionRegistry();
            var sender1 = Substitute.For<IClientMessageSending>();
            var sender2 = Substitute.For<IClientMessageSending>();
            var payload = new byte[] { 1, 2, 3 };

            Assert.Equal(0, registry.GetConnectionCount("missing"));
            registry.Publish("missing", payload);
            registry.Unsubscribe("missing", "c1");

            registry.Subscribe("g1", "c1", sender1);
            registry.Subscribe("g1", "c2", sender2);
            Assert.Equal(2, registry.GetConnectionCount("g1"));

            registry.Publish("g1", payload);
            sender1.Received(1).TrySend(Arg.Any<ReadOnlyMemory<byte>>());
            sender2.Received(1).TrySend(Arg.Any<ReadOnlyMemory<byte>>());

            registry.Unsubscribe("g1", "c1");
            Assert.Equal(1, registry.GetConnectionCount("g1"));

            registry.Unsubscribe("g1", "c2");
            Assert.Equal(0, registry.GetConnectionCount("g1"));
        }

        [Fact]
        public void BroadcastGameStateCommand_DispatchesOnlyWhenSubscribersExist()
        {
            var rootScope = Ioc.Resolve<object>("IoC.Scope.Current");
            var scope = Ioc.Resolve<object>("IoC.Scope.Create", rootScope);
            var registry = new GameConnectionRegistry();
            var serializeCalls = 0;
            var expectedPayload = Encoding.UTF8.GetBytes("""{"kind":"state"}""");

            new InSeparateScopeCommand(
                scope,
                new DelegatingCommand(() =>
                {
                    Ioc.Resolve<ICommand>(
                        "IoC.Register",
                        "Server.Connections",
                        (Func<object[], object>)(_ => registry)).Execute();
                    Ioc.Resolve<ICommand>(
                        "IoC.Register",
                        "Game.Step.Current",
                        (Func<object[], object>)(_ => 5L)).Execute();
                    Ioc.Resolve<ICommand>(
                        "IoC.Register",
                        "Game.State.Serialize",
                        (Func<object[], object>)(_ =>
                        {
                            serializeCalls++;
                            return (ReadOnlyMemory<byte>)expectedPayload;
                        })).Execute();

                    new BroadcastGameStateCommand("g1").Execute();
                    Assert.Equal(0, serializeCalls);

                    var sender = Substitute.For<IClientMessageSending>();
                    ReadOnlyMemory<byte> capturedPayload = default;
                    sender.TrySend(Arg.Do<ReadOnlyMemory<byte>>(m => capturedPayload = m));
                    registry.Subscribe("g1", "c1", sender);
                    new BroadcastGameStateCommand("g1").Execute();

                    Assert.Equal(1, serializeCalls);
                    sender.Received(1).TrySend(Arg.Any<ReadOnlyMemory<byte>>());
                    Assert.True(capturedPayload.Span.SequenceEqual(expectedPayload));
                })).Execute();
        }

        [Fact]
        public void RoutingAndReceiverRegistry_HandleFoundMissingFullAndRemoveIfSame()
        {
            var receiverRegistry = new GameReceiverRegistry();
            var target1 = Substitute.For<IGameCommandSending>();
            var target2 = Substitute.For<IGameCommandSending>();
            var message = new CommandDescription { GameId = "g1", Type = "Commands.Move" };

            Assert.False(receiverRegistry.RemoveIfSame("missing", target1));
            new DeliverMessageCommand(receiverRegistry, message).Execute();
            target1.DidNotReceiveWithAnyArgs().Send(default!);

            receiverRegistry.Set("g1", target1);
            Assert.Contains("g1", receiverRegistry.GameIds);
            Assert.False(receiverRegistry.RemoveIfSame("g1", target2));
            Assert.True(receiverRegistry.TryGet("g1", out var resolved));
            Assert.Same(target1, resolved);

            new DeliverMessageCommand(receiverRegistry, message).Execute();
            target1.Received(1).Send(message);

            Assert.True(receiverRegistry.RemoveIfSame("g1", target1));
            Assert.False(receiverRegistry.TryGet("g1", out _));

            var router = new GameRouter();
            Assert.Equal(MessageRoutingStatus.GameNotFound, router.Route(message));

            var fullRoute = Substitute.For<IGameEndpointRoute>();
            fullRoute.TryRoute(message).Returns(false);
            router.Register("g1", fullRoute);
            Assert.Equal(MessageRoutingStatus.QueueFull, router.Route(message));

            var okRoute = Substitute.For<IGameEndpointRoute>();
            okRoute.TryRoute(message).Returns(true);
            router.Register("g1", okRoute);
            Assert.Equal(MessageRoutingStatus.Accepted, router.Route(message));
            Assert.True(router.TryGetRoute("g1", out var foundRoute));
            Assert.Same(okRoute, foundRoute);
            Assert.True(router.Unregister("g1"));
        }

        [Fact]
        public async Task AdminAndWebSocketControllers_HandleInvalidAndValidRequests()
        {
            string? reloaded = null;
            string? snapshot = null;
            var context = ServerRegisterController.Initialize(
                [],
                _ =>
                {
                    Ioc.Resolve<ICommand>(
                        "IoC.Register",
                        "Server.Admin.HotReload",
                        (Func<object[], object>)(args => new DelegatingCommand(() => reloaded = (string)args[0]))).Execute();
                    Ioc.Resolve<ICommand>(
                        "IoC.Register",
                        "Server.Admin.Shutdown",
                        (Func<object[], object>)(args => new DelegatingCommand(() => snapshot = (string?)args[0]))).Execute();
                });

            try
            {
                var lifetime = Substitute.For<IHostApplicationLifetime>();
                var admin = new AdminController(context, lifetime);

                Assert.IsType<BadRequestResult>(admin.HotReload(null));
                Assert.IsType<BadRequestResult>(admin.HotReload("   "));
                Assert.Null(reloaded);

                var reloadResult = Assert.IsType<ContentResult>(admin.HotReload("plugins-dir"));
                Assert.Equal("{\"status\":\"reloaded\"}", reloadResult.Content);
                Assert.Equal("plugins-dir", reloaded);

                var shutdownResult = Assert.IsType<ContentResult>(admin.Shutdown("s1"));
                Assert.Equal("{\"status\":\"shutting_down\"}", shutdownResult.Content);
                Assert.Equal("s1", snapshot);
                lifetime.Received(1).StopApplication();

                var sessionFactory = ServerRegisterController.CreateWebSocketSessionFactory(context);
                var wsController = new WebSocketController(context, sessionFactory)
                {
                    ControllerContext = new ControllerContext
                    {
                        HttpContext = new DefaultHttpContext(),
                    },
                };

                await wsController.Connect("g1");
                Assert.Equal(StatusCodes.Status400BadRequest, wsController.HttpContext.Response.StatusCode);
            }
            finally
            {
                context.ServerRuntime.StopAllThreads(hard: true);
                await context.ServerRuntime.DisposeRemoteChannelsAsync();
            }
        }

        [Fact]
        public async Task WebSocketMessageLoop_HandlesFragmentedMultiChunkAndFirstChunkOverflow()
        {
            var router = Substitute.For<IGameRouter>();
            router.Route(Arg.Any<CommandDescription>()).Returns(MessageRoutingStatus.Accepted);

            var sender = CreateSender();
            var loop = new WebSocketMessageLoop(router, () => false, new CommandMessageFactory(), sender, 64);

            using var socket = new FakeWebSocket();
            socket.EnqueueText("{\"game_id\":", endOfMessage: false);
            socket.EnqueueText("\"g3\",\"type\":", endOfMessage: false);
            socket.EnqueueText("\"Commands.Move\"}", endOfMessage: true);
            socket.EnqueueClose();

            await loop.RunAsync(socket, () => { }, CancellationToken.None);
            router.Received(1).Route(Arg.Is<CommandDescription>(m => m.GameId == "g3" && m.Type == "Commands.Move"));
            Assert.Equal(WebSocketCloseStatus.NormalClosure, socket.CloseOutputStatus);

            var overflowSender = CreateSender();
            var overflowLoop = new WebSocketMessageLoop(router, () => false, new CommandMessageFactory(), overflowSender, 8);
            using var overflowSocket = new FakeWebSocket();
            overflowSocket.EnqueueText("123456789", endOfMessage: false);

            await overflowLoop.RunAsync(overflowSocket, () => { }, CancellationToken.None);
            Assert.Equal(WebSocketCloseStatus.MessageTooBig, overflowSocket.CloseOutputStatus);
            Assert.Single(overflowSocket.SentFrames);
        }

        [Fact]
        public void CollisionMatrixFactory_ValidatesHeaderColumnsIntegersBlankLinesAndFile()
        {
            var emptyEx = Assert.Throws<FormatException>(() => CollisionMatrixFactory.Load(new StringReader(string.Empty)));
            Assert.Equal("Collision matrix CSV must start with header 'dx,dy,ddx,ddy'.", emptyEx.Message);

            var badHeaderEx = Assert.Throws<FormatException>(() => CollisionMatrixFactory.Load(new StringReader("a,b,c,d\n")));
            Assert.Equal("Collision matrix CSV must start with header 'dx,dy,ddx,ddy'.", badHeaderEx.Message);

            var badColsEx = Assert.Throws<FormatException>(() => CollisionMatrixFactory.Load(new StringReader("dx,dy,ddx,ddy\n1,2,3\n")));
            Assert.Equal("Invalid column count at line 2.", badColsEx.Message);

            var invalidRows = new[]
            {
                "x,2,3,4",
                "1,x,3,4",
                "1,2,x,4",
                "1,2,3,x",
            };
            foreach (var row in invalidRows)
            {
                var badIntEx = Assert.Throws<FormatException>(() => CollisionMatrixFactory.Load(new StringReader($"dx,dy,ddx,ddy\n\n{row}\n")));
                Assert.Equal("Invalid integer value at line 3.", badIntEx.Message);
            }

            var matrix = CollisionMatrixFactory.Load(new StringReader(" dx,dy,ddx,ddy \n\n 1, 2, -3, 4 \n"));
            Assert.True(matrix.IsCollision(1, 2, -3, 4));
            Assert.False(matrix.IsCollision(0, 0, 0, 0));

            var tempPath = Path.Combine(Path.GetTempPath(), $"collision-matrix-{Guid.NewGuid():N}.csv");
            try
            {
                File.WriteAllText(tempPath, "dx,dy,ddx,ddy\n2,3,4,5\n");
                var fileMatrix = CollisionMatrixFactory.LoadFromFile(tempPath);
                Assert.True(fileMatrix.IsCollision(2, 3, 4, 5));
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
        }

        [Fact]
        public void SectorGrid_HandlesRemoveNeighborsBucketReuseAndRollback()
        {
            var grid = new SectorGrid(10);

            grid.RemoveObject(99);
            Assert.Empty(grid.GetNeighborIds(99));

            grid.UpdateObject(1, new Vector(1, 1));
            grid.UpdateObject(2, new Vector(2, 2));
            grid.UpdateObject(3, new Vector(50, 50));

            var neighbors1 = grid.GetNeighborIds(1);
            Assert.Equal([2], neighbors1);
            Assert.Empty(grid.GetNeighborIds(3));

            grid.RemoveObject(1);
            Assert.False(grid.Contains(1));
            Assert.True(grid.Contains(2));
            Assert.Empty(grid.GetNeighborIds(2));

            grid.Begin();
            grid.UpdateObject(4, new Vector(2, 2));
            grid.UpdateObject(2, new Vector(55, 55));
            grid.RemoveObject(3);
            grid.Rollback();

            Assert.False(grid.Contains(4));
            Assert.True(grid.Contains(2));
            Assert.True(grid.Contains(3));
            Assert.Empty(grid.GetNeighborIds(2));
        }
    }
}
