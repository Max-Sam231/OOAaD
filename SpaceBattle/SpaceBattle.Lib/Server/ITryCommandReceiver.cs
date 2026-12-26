using App;

namespace SpaceBattle.Lib
{
    public interface ITryCommandReceiver : ICommandReceiver
    {
        bool TryReceive(ICommand command);
    }
}
