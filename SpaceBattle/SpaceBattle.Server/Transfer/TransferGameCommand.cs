using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Server.Transfer
{
    public class TransferGameCommand : ICommand
    {
        private readonly TransferableGame _game;
        private readonly ServerThread _target;

        public TransferGameCommand(TransferableGame game, ServerThread target)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            _target = target ?? throw new ArgumentNullException(nameof(target));
        }

        public void Execute()
        {
            GameProxyFactory.ExecuteLocalTransfer(_game, _target);
        }
    }
}
