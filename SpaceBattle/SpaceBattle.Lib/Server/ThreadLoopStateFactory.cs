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
            var inboxTurn = new InboxTurnLoopState(inbox, scheduler, state);
            var schedulerTurn = new SchedulerTurnLoopState(inbox, scheduler, state);
            inboxTurn.SetNext(schedulerTurn);
            schedulerTurn.SetNext(inboxTurn);
            return inboxTurn;
        }

        internal static IThreadLoopState? TakeBlocking(
            BlockingCollection<ICommand> inbox,
            ServerThreadState state,
            IThreadLoopState next)
        {
            ICommand command;
            try
            {
                command = inbox.Take(state.HardStopToken);
            }
            catch (OperationCanceledException)
            {
                return null;
            }

            ExecuteSafe(command);
            return next;
        }

        internal static void ExecuteSafe(ICommand command)
        {
            try
            {
                command.Execute();
            }
            catch (Exception exception)
            {
                Ioc.Resolve<ICommand>("Exception.Handle", command, exception).Execute();
            }
        }
    }
}
