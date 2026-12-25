using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Server.Api
{
    public sealed class AnonymousAuthorizationPolicy : IMessageAuthorizationPolicy
    {
        public ICommand Authorize(ICommand command, CommandDescription message, object gameItem) => command;
    }
}
