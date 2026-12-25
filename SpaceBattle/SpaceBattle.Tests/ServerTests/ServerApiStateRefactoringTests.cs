using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using App;
using App.Scopes;
using NSubstitute;
using SpaceBattle.Lib;
using SpaceBattle.Server;
using SpaceBattle.Server.Api;
using SpaceBattle.Server.Api.Controllers;

namespace SpaceBattle.Test
{
    public class ServerApiStateRefactoringTests : IDisposable
    {
        public ServerApiStateRefactoringTests()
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
        public void AuthorizationPolicies_HandleAnonymousAndOwnerRequests()
        {
            var inner = Substitute.For<ICommand>();
            var item = new Dictionary<string, object> { ["OwnerId"] = "player-1" };

            var anonymousPolicy = new AnonymousAuthorizationPolicy();
            var anonymousResult = anonymousPolicy.Authorize(
                inner,
                new CommandDescription { PlayerId = string.Empty },
                item);
            Assert.Same(inner, anonymousResult);

            var rootScope = Ioc.Resolve<object>("IoC.Scope.Current");
            var gameScope = Ioc.Resolve<object>("IoC.Scope.Create", rootScope);
            var connections = new GameConnectionRegistry();
            var ownerExecuted = false;
            var authCalled = false;

            new InSeparateScopeCommand(
                gameScope,
                new DelegatingCommand(() =>
                {
                    new RegisterIoCDependencyEndpointGameBase(connections, (_, _) => { }).Execute();
                    Ioc.Resolve<ICommand>(
                        "IoC.Register",
                        "Commands.Authorize",
                        (Func<object[], object>)(args =>
                        {
                            authCalled = true;
                            var cmd = (ICommand)args[0];
                            var playerId = (string)args[1];
                            var ownerId = (string)args[2];
                            Assert.Equal("player-1", playerId);
                            Assert.Equal("player-1", ownerId);
                            return new DelegatingCommand(() =>
                            {
                                ownerExecuted = true;
                                cmd.Execute();
                            });
                        })).Execute();

                    var resolvedAnon = Ioc.Resolve<IMessageAuthorizationPolicy>("Game.Message.Authorize.Anonymous");
                    var resolvedOwner = Ioc.Resolve<IMessageAuthorizationPolicy>("Game.Message.Authorize.Owner");
                    Assert.IsType<AnonymousAuthorizationPolicy>(resolvedAnon);
                    Assert.IsType<OwnerAuthorizationPolicy>(resolvedOwner);

                    var nullPlayerAuth = Ioc.Resolve<ICommand>(
                        "Game.Message.Authorize",
                        inner,
                        new CommandDescription { PlayerId = null! },
                        item);
                    Assert.Same(inner, nullPlayerAuth);
                    Assert.False(authCalled);

                    var emptyPlayerAuth = Ioc.Resolve<ICommand>(
                        "Game.Message.Authorize",
                        inner,
                        new CommandDescription { PlayerId = string.Empty },
                        item);
                    Assert.Same(inner, emptyPlayerAuth);
                    Assert.False(authCalled);

                    var ownerAuth = Ioc.Resolve<ICommand>(
                        "Game.Message.Authorize",
                        inner,
                        new CommandDescription { PlayerId = "player-1" },
                        item);
                    Assert.True(authCalled);
                    ownerAuth.Execute();
                    Assert.True(ownerExecuted);
                    inner.Received(1).Execute();
                })).Execute();
        }

        [Fact]
        public void InterpretMessageCommand_DispatchesValidatedAndRejectedStepsViaLookup()
        {
            Assert.Throws<ArgumentNullException>(() => new InterpretMessageCommand(null!));

            var rootScope = Ioc.Resolve<object>("IoC.Scope.Current");
            var scope = Ioc.Resolve<object>("IoC.Scope.Create", rootScope);
            var executionOrder = new List<string>();
            var isValid = false;

            new InSeparateScopeCommand(
                scope,
                new DelegatingCommand(() =>
                {
                    Ioc.Resolve<ICommand>(
                        "IoC.Register",
                        "Game.Step.Validate",
                        (Func<object[], object>)(_ => isValid)).Execute();
                    Ioc.Resolve<ICommand>(
                        "IoC.Register",
                        "Game.Message.Command",
                        (Func<object[], object>)(_ => new DelegatingCommand(() => executionOrder.Add("command")))).Execute();
                    Ioc.Resolve<ICommand>(
                        "IoC.Register",
                        "Game.Step.Advance",
                        (Func<object[], object>)(_ => new DelegatingCommand(() => executionOrder.Add("advance")))).Execute();
                    Ioc.Resolve<ICommand>(
                        "IoC.Register",
                        "Game.State.Broadcast",
                        (Func<object[], object>)(args => new DelegatingCommand(() => executionOrder.Add($"broadcast:{args[0]}")))).Execute();

                    var description = new CommandDescription { GameId = "g-42" };

                    new InterpretMessageCommand(description).Execute();
                    Assert.Empty(executionOrder);

                    isValid = true;
                    new InterpretMessageCommand(description).Execute();
                    Assert.Equal(["command", "advance", "broadcast:g-42"], executionOrder);
                })).Execute();
        }

        [Fact]
        public void WebSocketSubscriptionPolicies_HandleGameIdAndNoOpCases()
        {
            var connections = new GameConnectionRegistry();
            var sender = Substitute.For<IClientMessageSending>();

            var noOpEmpty = WebSocketSubscriptionPolicyFactory.ForGameId(string.Empty);
            var noOpWhitespace = WebSocketSubscriptionPolicyFactory.ForGameId("   ");
            Assert.IsType<NoOpWebSocketSubscriptionPolicy>(noOpEmpty);
            Assert.IsType<NoOpWebSocketSubscriptionPolicy>(noOpWhitespace);

            var noOpDetach = noOpEmpty.Attach(connections, string.Empty, "c1", sender);
            Assert.Equal(0, connections.GetConnectionCount("g1"));
            noOpDetach();
            Assert.Equal(0, connections.GetConnectionCount("g1"));

            var gamePolicy = WebSocketSubscriptionPolicyFactory.ForGameId("g1");
            Assert.IsType<GameWebSocketSubscriptionPolicy>(gamePolicy);

            var gameDetach = gamePolicy.Attach(connections, "g1", "c1", sender);
            Assert.Equal(1, connections.GetConnectionCount("g1"));
            gameDetach();
            Assert.Equal(0, connections.GetConnectionCount("g1"));
        }

        [Fact]
        public void ServerRegisterController_DispatchesImmediateAndSnapshotShutdownStrategies()
        {
            string? capturedSnapshot = null;
            string? reloadedDir = null;

            var contextWithHooks = ServerRegisterController.Initialize(
                ["--plugins-dir", "plugins-test"],
                _ =>
                {
                    Ioc.Resolve<ICommand>(
                        "IoC.Register",
                        "Server.Snapshot.Capture",
                        (Func<object[], object>)(args => new DelegatingCommand(() => capturedSnapshot = (string)args[0]))).Execute();
                    Ioc.Resolve<ICommand>(
                        "IoC.Register",
                        "Server.Admin.HotReload",
                        (Func<object[], object>)(args => new DelegatingCommand(() => reloadedDir = (string)args[0]))).Execute();
                });

            try
            {
                Assert.Equal("plugins-test", reloadedDir);

                contextWithHooks.ExecuteShutdown("state.snap");
                Assert.Equal("state.snap", capturedSnapshot);

                contextWithHooks.ExecuteShutdown(null);
                Assert.Equal("state.snap", capturedSnapshot);

                new InSeparateScopeCommand(
                    contextWithHooks.ServerScope,
                    new DelegatingCommand(() =>
                    {
                        Ioc.Resolve<ICommand>("Server.Admin.Shutdown.Snapshot", "direct.snap").Execute();
                        Assert.Equal("direct.snap", capturedSnapshot);
                        Ioc.Resolve<ICommand>("Server.Admin.Shutdown.Immediate").Execute();
                    })).Execute();
            }
            finally
            {
                contextWithHooks.ServerRuntime.StopAllThreads(hard: true);
            }

            var contextNullConfig = ServerRegisterController.Initialize(["--plugins-dir"], null);
            try
            {
                Assert.NotNull(contextNullConfig);
            }
            finally
            {
                contextNullConfig.ServerRuntime.StopAllThreads(hard: true);
            }

            var contextWhitespacePlugin = ServerRegisterController.Initialize(["--plugins-dir", "   "], null);
            try
            {
                Assert.NotNull(contextWhitespacePlugin);
            }
            finally
            {
                contextWhitespacePlugin.ServerRuntime.StopAllThreads(hard: true);
            }

            var contextEmptyArgs = ServerRegisterController.Initialize([], null);
            try
            {
                Assert.NotNull(contextEmptyArgs);
            }
            finally
            {
                contextEmptyArgs.ServerRuntime.StopAllThreads(hard: true);
            }
        }

        [Fact]
        public async Task WebSocketMessageLoop_DispatchesAllRoutingStatusesAndFrameTypesViaTables()
        {
            var router = Substitute.For<IGameRouter>();
            router.Route(Arg.Is<CommandDescription>(m => m.GameId == "ok")).Returns(MessageRoutingStatus.Accepted);
            router.Route(Arg.Is<CommandDescription>(m => m.GameId == "missing")).Returns(MessageRoutingStatus.GameNotFound);
            router.Route(Arg.Is<CommandDescription>(m => m.GameId == "full")).Returns(MessageRoutingStatus.QueueFull);

            var sender = CreateSender();
            var loop = new WebSocketMessageLoop(router, () => false, new CommandMessageFactory(), sender, 1024);

            using var socket = new FakeWebSocket();
            socket.EnqueueText("""{"game_id":"ok","type":"Commands.Move"}""");
            socket.EnqueueText("""{"game_id":"missing","type":"Commands.Move"}""");
            socket.EnqueueText("""{"game_id":"full","type":"Commands.Move"}""");
            socket.EnqueueClose();

            var disconnected = false;
            await loop.RunAsync(socket, () => disconnected = true, CancellationToken.None);

            Assert.True(disconnected);
            Assert.Equal(WebSocketCloseStatus.NormalClosure, socket.CloseOutputStatus);
            Assert.Equal(2, socket.SentFrames.Count);
            using var missingDoc = JsonDocument.Parse(socket.SentFrames[0]);
            using var fullDoc = JsonDocument.Parse(socket.SentFrames[1]);
            Assert.Equal("game_not_found", missingDoc.RootElement.GetProperty("code").GetString());
            Assert.Equal("busy", fullDoc.RootElement.GetProperty("code").GetString());

            var pausedSender = CreateSender();
            var pausedLoop = new WebSocketMessageLoop(router, () => true, new CommandMessageFactory(), pausedSender, 1024);
            using var pausedSocket = new FakeWebSocket();
            pausedSocket.EnqueueText("""{"game_id":"ok","type":"Commands.Move"}""");
            pausedSocket.EnqueueClose();

            await pausedLoop.RunAsync(pausedSocket, () => { }, CancellationToken.None);
            Assert.Single(pausedSocket.SentFrames);
            using var pausedDoc = JsonDocument.Parse(pausedSocket.SentFrames[0]);
            Assert.Equal("ingress_paused", pausedDoc.RootElement.GetProperty("message").GetString());
            Assert.Equal(WebSocketCloseStatus.NormalClosure, pausedSocket.CloseOutputStatus);

            var binarySender = CreateSender();
            var binaryLoop = new WebSocketMessageLoop(router, () => false, new CommandMessageFactory(), binarySender, 1024);
            using var binarySocket = new FakeWebSocket();
            binarySocket.EnqueueFrame(Encoding.UTF8.GetBytes("bin"), WebSocketMessageType.Binary, true);

            await binaryLoop.RunAsync(binarySocket, () => { }, CancellationToken.None);
            Assert.Equal(WebSocketCloseStatus.InvalidMessageType, binarySocket.CloseOutputStatus);
            Assert.Single(binarySocket.SentFrames);
        }
    }
}
