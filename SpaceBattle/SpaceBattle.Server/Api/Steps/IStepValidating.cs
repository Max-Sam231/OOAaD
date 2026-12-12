using SpaceBattle.Lib;

namespace SpaceBattle.Server.Api
{
    public interface IStepValidating
    {
        bool Validate(CommandDescription message);
    }
}
