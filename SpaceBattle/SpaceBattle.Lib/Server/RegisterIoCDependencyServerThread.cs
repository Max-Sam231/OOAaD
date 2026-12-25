using System.Collections.Concurrent;
using App;

namespace SpaceBattle.Lib
{
    public class RegisterIoCDependencyServerThread : ICommand
    {
        private static readonly Func<object[], BlockingCollection<ICommand>>[] InboxFactories =
        [
            static _ => new BlockingCollection<ICommand>(),
            static args =>
            {
                var boundedCapacity = (int)args[0];
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(boundedCapacity);
                return new BlockingCollection<ICommand>(boundedCapacity);
            },
        ];

        public void Execute()
        {
            Register("Server.Thread.Create", args =>
            {
                var inbox = InboxFactories[Math.Min(args.Length, 1)](args);

                var scheduler = new RoundRobinGameScheduler();
                var state = new ServerThreadState(inbox, scheduler);
                var loop = new ServerThreadLoopCommand(inbox, scheduler, state);
                var body = new InSeparateScopeCommand(Ioc.Resolve<object>("IoC.Scope.Current"), loop);

                return new ServerThread(new Thread(body.Execute) { IsBackground = true }, inbox, scheduler, state);
            });

            var currentScope = (IDictionary<string, Func<object[], object>>)Ioc.Resolve<object>("IoC.Scope.Current");
            currentScope["Server.Thread.TryEnqueue"] = args =>
            {
                var receiver = (ITryCommandReceiver)args[0];
                return (Func<ICommand, bool>)receiver.TryReceive;
            };

            Register("Server.Thread.Stop.Hard", args =>
            {
                var thread = (ServerThread)args[0];

                return new HardStopServerThreadCommand(thread.State);
            });

            Register("Server.Thread.Stop.Soft", args =>
            {
                var thread = (ServerThread)args[0];

                return new SendCommand(new SoftStopServerThreadCommand(thread.State), thread);
            });

            Register("Server.Thread.Quiesce", args =>
            {
                var thread = (ServerThread)args[0];

                return new SendCommand(new QuiesceServerThreadCommand(thread.State), thread);
            });
        }

        private static void Register(string dependency, Func<object[], object> strategy)
        {
            Ioc.Resolve<ICommand>("IoC.Register", dependency, strategy).Execute();
        }
    }
}
