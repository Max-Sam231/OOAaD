using System.Collections.Concurrent;
using App;

namespace SpaceBattle.Lib
{
    public static class ThreadLoopStateFactory
    {
        public static IThreadLoopState Create(
            BlockingCollection<ICommand> inbox,
            IGameScheduler scheduler,
            ServerThreadState state)
        {
            ArgumentNullException.ThrowIfNull(inbox);
            ArgumentNullException.ThrowIfNull(scheduler);
            ArgumentNullException.ThrowIfNull(state);

            var inboxTurn = new InboxTurnLoopState(inbox, scheduler, state);
            var schedulerTurn = new SchedulerTurnLoopState(inbox, scheduler, state);
            inboxTurn.SetNext(schedulerTurn);
            schedulerTurn.SetNext(inboxTurn);

            return inboxTurn;
        }
    }
}
