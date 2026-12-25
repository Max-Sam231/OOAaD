using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Server.Api
{
    public interface IMessageAuthorizationPolicy
    {
        ICommand Authorize(ICommand command, CommandDescription message, object gameItem);
    }
}
