using SpaceBattle.Lib;

namespace SpaceBattle.Server.Api
{
    public interface IGameEndpointRoute
    {
        bool TryRoute(CommandDescription message);
    }
}
