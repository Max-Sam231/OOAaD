using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Server.Api
{
    public sealed class DeliverMessageCommand : ICommand
    {
        private static readonly Dictionary<bool, Action<IGameCommandSending, CommandDescription>> DeliveryActions =
            new Dictionary<bool, Action<IGameCommandSending, CommandDescription>>
            {
                [false] = static (_, _) => { },
                [true] = static (target, message) => target.Send(message),
            };

        private readonly IGameReceiverRegistry _receiverRegistry;
        private readonly CommandDescription _message;

        public DeliverMessageCommand(IGameReceiverRegistry receiverRegistry, CommandDescription message)
        {
            ArgumentNullException.ThrowIfNull(receiverRegistry);
            ArgumentNullException.ThrowIfNull(message);

            _receiverRegistry = receiverRegistry;
            _message = message;
        }

        public void Execute()
        {
            var found = _receiverRegistry.TryGet(_message.GameId, out var target);
            DeliveryActions[found](target!, _message);
        }
    }
}
