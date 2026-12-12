using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Server.Transfer
{
    public sealed class ProxyGameCommandSending : IGameCommandSending
    {
        private readonly ICommandReceiver _proxyReceiver;
        private readonly Func<CommandDescription, ICommand> _envelopeFactory;

        public ProxyGameCommandSending(
            ICommandReceiver proxyReceiver,
            Func<CommandDescription, ICommand> envelopeFactory)
        {
            ArgumentNullException.ThrowIfNull(proxyReceiver);
            ArgumentNullException.ThrowIfNull(envelopeFactory);

            _proxyReceiver = proxyReceiver;
            _envelopeFactory = envelopeFactory;
        }

        public void Send(CommandDescription description)
        {
            ArgumentNullException.ThrowIfNull(description);

            _proxyReceiver.Receive(_envelopeFactory(description));
        }
    }
}
