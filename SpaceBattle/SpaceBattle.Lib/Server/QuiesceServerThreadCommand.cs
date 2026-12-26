using App;

namespace SpaceBattle.Lib
{
    public class QuiesceServerThreadCommand : ICommand
    {
        private readonly ServerThreadState _state;

        public QuiesceServerThreadCommand(ServerThreadState state)
        {
            ArgumentNullException.ThrowIfNull(state);

            _state = state;
        }

        public void Execute()
        {
            _state.RequestQuiesce();
        }
    }
}
