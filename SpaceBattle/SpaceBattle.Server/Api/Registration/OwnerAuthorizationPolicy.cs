using App;

namespace SpaceBattle.Server.Api
{
    public sealed class OwnerAuthorizationPolicy : IMessageAuthorizationPolicy
    {
        public ICommand Authorize(ICommand command, CommandDescription message, object item)
        {
            var owner = Ioc.Resolve<string>("Game.Item.Owner", item);
            return Ioc.Resolve<ICommand>("Commands.Authorize", command, message.PlayerId, owner);
        }
    }
}
