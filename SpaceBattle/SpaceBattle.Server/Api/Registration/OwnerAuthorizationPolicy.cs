using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Server.Api
{
    public sealed class OwnerAuthorizationPolicy : IMessageAuthorizationPolicy
    {
        public ICommand Authorize(ICommand command, CommandDescription message, object gameItem)
        {
            var owner = Ioc.Resolve<string>("Game.Item.Owner", gameItem);
            return Ioc.Resolve<ICommand>("Commands.Authorize", command, message.PlayerId, owner);
        }
    }
}
