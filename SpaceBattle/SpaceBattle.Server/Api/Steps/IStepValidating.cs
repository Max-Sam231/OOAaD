using SpaceBattle.Lib;
using SpaceBattle.Server.Transfer;

namespace SpaceBattle.Server.Api
{
    public interface IStepValidating
    {
        bool Validate(CommandDescription message);
    }
}
