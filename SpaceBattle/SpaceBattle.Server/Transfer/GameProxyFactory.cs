using App;
using SpaceBattle.Lib;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Server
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
        private static readonly Dictionary<bool, Action<ServerThread, ICommand, Action<Action>, Action>> QuarantineEnqueueActions =
            new Dictionary<bool, Action<ServerThread, ICommand, Action<Action>, Action>>
            {
                [true] = static (_, _, _, _) => { },
                [false] = static (_, _, scheduleQuarantine, attemptWake) => scheduleQuarantine(attemptWake),
            };

        private static readonly Dictionary<bool, Action<ServerThread, GameProxy, ICommand, Action<Action>, Action>> QuarantineWakeActions =
            new Dictionary<bool, Action<ServerThread, GameProxy, ICommand, Action<Action>, Action>>
            {
                [true] = static (_, proxy, _, _, _) => proxy.Retire(),
                [false] = static (sourceThread, _, wakeCommand, scheduleQuarantine, attemptWake) =>
                    QuarantineEnqueueActions[sourceThread.TryReceive(wakeCommand)](
                        sourceThread,
                        wakeCommand,
                        scheduleQuarantine,
                        attemptWake),
            };

        private static readonly Dictionary<bool, Action<TransferableGame, ServerThread>> LocalTransferActions =
            new Dictionary<bool, Action<TransferableGame, ServerThread>>
            {
                [true] = ForwardLocalTransfer,
                [false] = StartFreshLocalTransfer,
            };

        private static readonly Dictionary<bool, Action<TransferableGame, TransferableGame, ServerThread>> ForwardTargetActions =
            new Dictionary<bool, Action<TransferableGame, TransferableGame, ServerThread>>
            {
                [true] = static (_, current, target) =>
                {
                    var nextStep = Ioc.Resolve<ICommand>("Game.Transfer.Step", current.Successor!, target);
                    current.ForwardProxyReceiver!.Receive(nextStep);
                },
                [false] = static (game, current, target) =>
                {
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
                },
            };

        private static readonly Dictionary<bool, Action<string>> EnsureGameFoundActions =
            new Dictionary<bool, Action<string>>
            {
                [true] = static _ => { },
                [false] = static gameId => throw new KeyNotFoundException($"Game '{gameId}' was not found."),
            };

        private static readonly Dictionary<bool, Action> EnsureNotDetachedActions =
            new Dictionary<bool, Action>
            {
                [false] = static () => { },
                [true] = static () => throw new RemoteMigrationFailedException(409, "already_migrating"),
            };

        private static readonly Dictionary<bool, IRemoteMigrationOutcome> RemoteMigrationOutcomes =
            new Dictionary<bool, IRemoteMigrationOutcome>
            {
                [true] = new SucceededRemoteMigrationOutcome(),
                [false] = new FailedRemoteMigrationOutcome(),
            };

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
                QuarantineWakeActions[proxy.IsRetired || sourceThread.State.HardStopToken.IsCancellationRequested](
                    sourceThread,
                    proxy,
                    wakeCommand,
                    scheduleQuarantine,
                    attemptWake!);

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
            LocalTransferActions[game.Successor != null](game, target);
        }

        public static void ExecuteRemoteMigration(
            string gameId,
            string targetBaseUrl,
            ServerRuntimeState runtime,
            IGameRouter router,
            IGameTransferTransport transport,
            object serverScope)
        {
            EnsureGameFoundActions[runtime.Games.TryGetValue(gameId, out var entry)](gameId);

            var game = entry!.Game;
            var sourceThread = game.Thread;
            var sourceRegistry = runtime.GetRegistry(entry.ThreadIndex);
            var context = new RemoteMigrationContext(
                gameId,
                targetBaseUrl,
                runtime,
                router,
                transport,
                serverScope,
                game,
                sourceThread,
                entry.ThreadIndex);

            var snapshotJson = "";

            RunOnThreadAndWait(sourceThread, () =>
            {
                EnsureNotDetachedActions[game.QuantumState.IsDetached]();

                game.Detach();
                var originalLocation = game.Location;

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

                try
                {
                    snapshotJson = GameSnapshotSerializer.Serialize(GameSnapshotBuilder.Build(game, codecs));
                }
                catch
                {
                    game.Reattach();
                    throw;
                }

                GameProxyHandle proxyHandle = null!;
                proxyHandle = Create(
                    sourceThread,
                    serverScope,
                    game.CommandLimit,
                    null,
                    desc =>
                    {
                        context.RecordBuffered(desc);
                        return new DelegatingCommand(() => context.DispatchBuffered(desc));
                    },
                    () => sourceRegistry.RemoveIfSame(gameId, proxyHandle!.Sending));

                context.AttachCutover(originalLocation, proxyHandle, scheduleQuarantine);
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

            RemoteMigrationOutcomes[response.IsSuccess].Complete(context, response);
        }

        public static ICommand CreateForwardCommand(
            IGameTransferTransport transport,
            string targetBaseUrl,
            CommandDescription description)
        {
            return new ForwardRemoteMessageCommand(transport, targetBaseUrl, description);
        }

        public static IGameEndpointRoute CreateRemoteRoute(
            Func<ICommand, bool> tryEnqueue,
            Func<CommandDescription, ICommand> commandFactory)
        {
            return new ThreadGameEndpointRoute(tryEnqueue, commandFactory);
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

        private static void ForwardLocalTransfer(TransferableGame game, ServerThread target)
        {
            var current = ResolveActiveTransferOrigin(game);
            ForwardTargetActions[current.Successor != null](game, current, target);
        }

        private static void StartFreshLocalTransfer(TransferableGame game, ServerThread target)
        {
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
    }
}
