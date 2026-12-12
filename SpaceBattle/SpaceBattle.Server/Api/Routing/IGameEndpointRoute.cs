using SpaceBattle.Lib;
using SpaceBattle.Server.Transfer;

namespace SpaceBattle.Server.Api
{
    public interface IGameEndpointRoute
    {
        bool TryRoute(CommandDescription message);
    }
}
