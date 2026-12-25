using System.Threading.Channels;
using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Server
{
    public sealed class AsyncChannelCommandReceiver : ITryCommandReceiver, IAsyncDisposable
    {
        private static readonly Dictionary<bool, Action> ReceiveOutcomes =
            new Dictionary<bool, Action>
            {
                [true] = static () => { },
                [false] = static () => throw new InvalidOperationException("Remote command channel is full."),
            };

        private readonly Channel<ICommand> _channel;
        private readonly object _executionScope;
        private readonly Task _workerTask;

        internal AsyncChannelCommandReceiver(int boundedCapacity, object executionScope)
        {
            _executionScope = executionScope;
            _channel = Channel.CreateBounded<ICommand>(
                new BoundedChannelOptions(boundedCapacity)
                {
                    SingleReader = true,
                    SingleWriter = false,
                    FullMode = BoundedChannelFullMode.Wait,
                });
            _workerTask = Task.Run(DrainAsync);
        }

        public void Receive(ICommand command)
        {
            ReceiveOutcomes[TryReceive(command)]();
        }

        public bool TryReceive(ICommand command)
        {
            ArgumentNullException.ThrowIfNull(command);

            return _channel.Writer.TryWrite(command);
        }

        public ValueTask DisposeAsync()
        {
            _channel.Writer.TryComplete();
            return new ValueTask(_workerTask);
        }

        private async Task DrainAsync()
        {
            while (await _channel.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                while (_channel.Reader.TryRead(out var command))
                {
                    ExecuteInScope(command);
                }
            }
        }

        private void ExecuteInScope(ICommand command)
        {
            new InSeparateScopeCommand(
                _executionScope,
                new DelegatingCommand(() =>
                {
                    try
                    {
                        command.Execute();
                    }
                    catch (Exception exception)
                    {
                        Ioc.Resolve<ICommand>("Exception.Handle", command, exception).Execute();
                    }
                })).Execute();
        }
    }

    public static class AsyncChannelCommandReceiverFactory
    {
        public static AsyncChannelCommandReceiver Create(int boundedCapacity, object executionScope)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(boundedCapacity);
            ArgumentNullException.ThrowIfNull(executionScope);

            return new AsyncChannelCommandReceiver(boundedCapacity, executionScope);
        }
    }
}
