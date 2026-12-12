namespace SpaceBattle.Server
{
    public static class ServerBootstrap
    {
        public static Task RunAsync(string[] args, CancellationToken ct) =>
            RunAsync(args, ct, null, null);

        public static async Task RunAsync(
            string[] args,
            CancellationToken ct,
            Action<object>? configureServerScope,
            Action<Uri>? onStarted)
        {
            var context = ServerRegisterController.Initialize(args, configureServerScope);
            try
            {
                var builder = WebApplication.CreateBuilder(args);
                builder.Logging.ClearProviders();
                ApiRouter.ConfigureServices(
                    builder.Services,
                    context,
                    ServerRegisterController.CreateWebSocketSessionFactory(context));

                var app = builder.Build();
                try
                {
                    ApiRouter.MapRoutes(app);

                    await app.StartAsync(ct);
                    if (onStarted != null)
                    {
                        onStarted(new Uri(app.Urls.First()));
                    }

                    await app.WaitForShutdownAsync(ct);
                    await app.StopAsync();
                }
                finally
                {
                    await app.DisposeAsync();
                }
            }
            finally
            {
                context.Runtime.StopAllThreads(hard: true);
                await context.Runtime.DisposeRemoteChannelsAsync();
            }
        }
    }
}
