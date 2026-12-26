using App;

namespace SpaceBattle.Server.Api
{
    public interface IMessageAuthorizationPolicy
    {
        ICommand Authorize(ICommand command, CommandDescription message, object item);
    }
}
