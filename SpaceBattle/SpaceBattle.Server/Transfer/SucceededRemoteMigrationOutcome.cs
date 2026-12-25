namespace SpaceBattle.Server
{
    public sealed class SucceededRemoteMigrationOutcome : IRemoteMigrationOutcome
    {
        public void Complete(RemoteMigrationContext context, TransferResponse response)
        {
            var channelReceiver = AsyncChannelCommandReceiverFactory.Create(1024, context.ServerScope);
            context.Runtime.RemoteChannels.Add(channelReceiver);
            context.SetDispatcher(desc =>
                GameProxyFactory.CreateForwardCommand(context.Transport, context.TargetBaseUrl, desc).Execute());
            var remoteRoute = GameProxyFactory.CreateRemoteRoute(
                channelReceiver.TryReceive,
                msg => GameProxyFactory.CreateForwardCommand(context.Transport, context.TargetBaseUrl, msg));

            GameProxyFactory.RunOnThreadAndWait(context.SourceThread, () =>
            {
                context.StopBuffering();
                context.BufferedDescriptions.Clear();
                while (context.ProxyHandle.Proxy.TryDequeueBuffered(out var bufferedCommand))
                {
                    channelReceiver.Receive(bufferedCommand);
                }

                context.ProxyHandle.Proxy.AttachTarget(channelReceiver);
                context.Router.Register(context.GameId, remoteRoute);
                context.SourceThread.Scheduler.MakeReady(context.ProxyHandle.Turn);
                context.Game.Journal.Clear();
                context.Runtime.Games.TryRemove(context.GameId, out _);
                GameProxyFactory.StartQuarantine(
                    context.SourceThread,
                    context.ProxyHandle.Proxy,
                    context.ProxyHandle.Turn,
                    context.ScheduleQuarantine);
            });
        }
    }
}
