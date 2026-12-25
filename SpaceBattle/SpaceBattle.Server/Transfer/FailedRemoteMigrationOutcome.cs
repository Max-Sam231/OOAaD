namespace SpaceBattle.Server
{
    public sealed class FailedRemoteMigrationOutcome : IRemoteMigrationOutcome
    {
        public void Complete(RemoteMigrationContext context, TransferResponse response)
        {
            GameProxyFactory.RunOnThreadAndWait(context.SourceThread, () =>
            {
                context.StopBuffering();
                while (context.ProxyHandle.Proxy.TryDequeueBuffered(out _))
                {
                }

                context.ProxyHandle.Proxy.Retire();
                context.Game.RedirectLocation(context.OriginalLocation);
                context.Runtime.BindRegistryOnThread(context.Game, context.ThreadIndex);

                for (var i = 0; i < context.BufferedDescriptions.Count; i++)
                {
                    context.OriginalLocation.Send(context.BufferedDescriptions[i]);
                }

                context.Game.Reattach();
                context.SourceThread.Scheduler.MakeReady(context.Game.Turn);
            });

            throw new RemoteMigrationFailedException(response.StatusCode, response.Error);
        }
    }
}
