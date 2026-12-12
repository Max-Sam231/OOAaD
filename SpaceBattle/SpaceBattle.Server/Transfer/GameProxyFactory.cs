using App;
using SpaceBattle.Lib;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Server.Transfer
{
    public sealed class GameProxyHandle
    {
        public GameProxyHandle(
            GameProxy proxy,
            ICommand turn,
            ICommandReceiver receiver,
            ProxyGameCommandSending sending)
        {
            Proxy = proxy;
            Turn = turn;
            Receiver = receiver;
            Sending = sending;
        }

        public GameProxy Proxy { get; }

        public ICommand Turn { get; }

        public ICommandReceiver Receiver { get; }

        public ProxyGameCommandSending Sending { get; }
    }

    public static class GameProxyFactory
    {
        public static GameProxyHandle Create(
            ServerThread sourceThread,
            object executionScope,
            int commandLimit,
            ITryCommandReceiver? initialTarget,
            Func<CommandDescription, ICommand> envelopeFactory,
            Action onRetiredExtra)
        {
            sourceThread.State.RegisterActiveProxy();
            var quantumState = new GameQuantumState(commandLimit);
            var proxy = new GameProxy(
                quantumState,
                initialTarget,
                () =>
                {
                    sourceThread.State.UnregisterActiveProxy();
                    onRetiredExtra();
                });
            var scopedProxy = new InSeparateScopeCommand(executionScope, proxy);
            var turn = new GameQuantumCommand(scopedProxy, quantumState, sourceThread.Scheduler);
            var receiver = new SchedulingCommandReceiver(proxy, sourceThread.Scheduler, turn);
            var sending = new ProxyGameCommandSending(receiver, envelopeFactory);

            return new GameProxyHandle(proxy, turn, receiver, sending);
        }

        public static void StartQuarantine(
            ServerThread sourceThread,
            GameProxy proxy,
            ICommand proxyTurn,
            Action<Action> scheduleQuarantine)
        {
            var wakeCommand = new DelegatingCommand(() =>
            {
                proxy.MarkQuarantineElapsed();
                sourceThread.Scheduler.MakeReady(proxyTurn);
            });

            Action? attemptWake = null;
            attemptWake = () =>
            {
                if (proxy.IsRetired || sourceThread.State.HardStopToken.IsCancellationRequested)
                {
                    proxy.Retire();
                    return;
                }

                if (!sourceThread.TryReceive(wakeCommand))
                {
                    scheduleQuarantine(attemptWake!);
                }
            };

            scheduleQuarantine(attemptWake);
        }

        public static TransferableGame ResolveActiveTransferOrigin(TransferableGame game)
        {
            var current = game;
            while (current.Successor != null && current.ForwardProxy!.IsRetired)
            {
                current = current.Successor;
            }

            return current;
        }

        public static void ExecuteLocalTransfer(TransferableGame game, ServerThread target)
        {
            if (game.Successor != null)
            {
                var current = ResolveActiveTransferOrigin(game);
                if (current.Successor != null)
                {
                    var nextStep = Ioc.Resolve<ICommand>("Game.Transfer.Step", current.Successor, target);
                    current.ForwardProxyReceiver!.Receive(nextStep);
                    return;
                }

                var stepCommand = Ioc.Resolve<ICommand>("Game.Transfer.Step", current, target);
                var relayScope = Ioc.Resolve<object>("IoC.Scope.Current");
                var relayHandle = Create(
                    game.Thread,
                    relayScope,
                    1,
                    current.Thread,
                    _ => stepCommand,
                    static () => { });
                relayHandle.Proxy.MarkQuarantineElapsed();
                relayHandle.Sending.Send(new CommandDescription());
                return;
            }

            game.Detach();

            var runtime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
            var sourceIndex = runtime.EnsureThreadTracked(game.Thread);
            var sourceRegistry = runtime.GetRegistry(sourceIndex);

            SnapshotValueCodecs codecs = null!;
            Action<Action> scheduleQuarantine = null!;

            new InSeparateScopeCommand(
                game.Scope,
                new DelegatingCommand(() =>
                {
                    codecs = Ioc.Resolve<SnapshotValueCodecs>("Snapshot.Codecs");
                    scheduleQuarantine = callback =>
                        new InSeparateScopeCommand(
                            game.Scope,
                            new DelegatingCommand(() => Ioc.Resolve<ICommand>("Game.Transfer.Quarantine", callback).Execute())).Execute();
                })).Execute();

            var snapshot = GameSnapshotBuilder.Build(game, codecs);
            var json = GameSnapshotSerializer.Serialize(snapshot);
            game.Journal.Clear();

            var successor = Ioc.Resolve<TransferableGame>("Game.Restore.Staged", json, target);
            var executionScope = Ioc.Resolve<object>("IoC.Scope.Current");
            GameProxyHandle? proxyHandle = null;
            proxyHandle = Create(
                game.Thread,
                executionScope,
                game.CommandLimit,
                target,
                desc => new DelegatingCommand(() => successor.Location.Send(desc)),
                () => sourceRegistry.RemoveIfSame(game.GameId, proxyHandle!.Sending));

            proxyHandle.Receiver.Receive(new DelegatingCommand(successor.ActivateOnTargetThread));

            game.Successor = successor;
            game.ForwardProxy = proxyHandle.Proxy;
            game.ForwardProxyReceiver = proxyHandle.Receiver;
            game.RedirectLocation(proxyHandle.Sending);
            sourceRegistry.Set(game.GameId, proxyHandle.Sending);

            StartQuarantine(game.Thread, proxyHandle.Proxy, proxyHandle.Turn, scheduleQuarantine);
        }

        public static void ExecuteRemoteMigration(
            string gameId,
            string targetBaseUrl,
            ServerRuntimeState runtime,
            IGameRouter router,
            IGameTransferTransport transport,
            object serverScope)
        {
            if (!runtime.Games.TryGetValue(gameId, out var entry))
            {
                throw new KeyNotFoundException($"Game '{gameId}' was not found.");
            }

            var game = entry.Game;
            var sourceThread = game.Thread;
            var sourceRegistry = runtime.GetRegistry(entry.ThreadIndex);

            var snapshotJson = "";
            IGameCommandSending originalLocation = null!;
            GameProxyHandle proxyHandle = null!;
            Action<Action> scheduleQuarantine = null!;
            var bufferedDescriptions = new List<CommandDescription>();
            var isBuffering = 1;
            Action<CommandDescription> dispatchBuffered = null!;

            RunOnThreadAndWait(sourceThread, () =>
            {
                if (game.QuantumState.IsDetached)
                {
                    throw new RemoteMigrationFailedException(409, "already_migrating");
                }

                game.Detach();
                originalLocation = game.Location;

                SnapshotValueCodecs codecs = null!;
                new InSeparateScopeCommand(
                    game.Scope,
                    new DelegatingCommand(() =>
                    {
                        codecs = Ioc.Resolve<SnapshotValueCodecs>("Snapshot.Codecs");
                        scheduleQuarantine = callback =>
                            new InSeparateScopeCommand(
                                game.Scope,
                                new DelegatingCommand(() => Ioc.Resolve<ICommand>("Game.Transfer.Quarantine", callback).Execute())).Execute();
                    })).Execute();

                try
                {
                    snapshotJson = GameSnapshotSerializer.Serialize(GameSnapshotBuilder.Build(game, codecs));
                }
                catch
                {
                    game.Reattach();
                    throw;
                }

                proxyHandle = Create(
                    sourceThread,
                    serverScope,
                    game.CommandLimit,
                    null,
                    desc =>
                    {
                        if (Volatile.Read(ref isBuffering) != 0)
                        {
                            bufferedDescriptions.Add(desc);
                        }

                        return new DelegatingCommand(() => dispatchBuffered(desc));
                    },
                    () => sourceRegistry.RemoveIfSame(gameId, proxyHandle!.Sending));

                game.RedirectLocation(proxyHandle.Sending);
                sourceRegistry.Set(gameId, proxyHandle.Sending);
            });

            TransferResponse response;
            try
            {
                response = transport.ImportGame(targetBaseUrl, gameId, snapshotJson);
            }
            catch (Exception exception)
            {
                response = TransferHttpRequestBuilder.BuildFailure(502, exception.Message);
            }

            if (response.IsSuccess)
            {
                var channelReceiver = AsyncChannelCommandReceiverFactory.Create(1024, serverScope);
                runtime.RemoteChannels.Add(channelReceiver);
                dispatchBuffered = desc => new ForwardRemoteMessageCommand(transport, targetBaseUrl, desc).Execute();
                var remoteRoute = new ThreadGameEndpointRoute(
                    channelReceiver.TryReceive,
                    msg => new ForwardRemoteMessageCommand(transport, targetBaseUrl, msg));

                RunOnThreadAndWait(sourceThread, () =>
                {
                    Volatile.Write(ref isBuffering, 0);
                    bufferedDescriptions.Clear();
                    while (proxyHandle.Proxy.TryDequeueBuffered(out var bufferedCommand))
                    {
                        channelReceiver.Receive(bufferedCommand);
                    }

                    proxyHandle.Proxy.AttachTarget(channelReceiver);
                    router.Register(gameId, remoteRoute);
                    sourceThread.Scheduler.MakeReady(proxyHandle.Turn);
                    game.Journal.Clear();
                    runtime.Games.TryRemove(gameId, out _);
                    StartQuarantine(sourceThread, proxyHandle.Proxy, proxyHandle.Turn, scheduleQuarantine);
                });

                return;
            }

            RunOnThreadAndWait(sourceThread, () =>
            {
                Volatile.Write(ref isBuffering, 0);
                while (proxyHandle.Proxy.TryDequeueBuffered(out _))
                {
                }

                proxyHandle.Proxy.Retire();
                game.RedirectLocation(originalLocation);
                runtime.BindRegistryOnThread(game, entry.ThreadIndex);

                for (var i = 0; i < bufferedDescriptions.Count; i++)
                {
                    originalLocation.Send(bufferedDescriptions[i]);
                }

                game.Reattach();
                sourceThread.Scheduler.MakeReady(game.Turn);
            });

            throw new RemoteMigrationFailedException(response.StatusCode, response.Error);
        }

        internal static void RunOnThreadAndWait(ServerThread thread, Action action)
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            thread.Receive(
                new DelegatingCommand(() =>
                {
                    try
                    {
                        action();
                        tcs.SetResult(true);
                    }
                    catch (Exception ex)
                    {
                        tcs.SetException(ex);
                    }
                }),
                thread.State.HardStopToken);

            tcs.Task.WaitAsync(thread.State.HardStopToken).GetAwaiter().GetResult();
        }
    }
}
