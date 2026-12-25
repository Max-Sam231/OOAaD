using App;

namespace SpaceBattle.Lib
{
    public interface IThreadLoopState
    {
        ICommand Next();

        IThreadLoopState Advance();
    }
}
