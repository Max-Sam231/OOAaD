using SpaceBattle.Server.Api;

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
            var sessionFactory = ServerRegisterController.CreateWebSocketSessionFactory(context);

            var builder = WebApplication.CreateBuilder(args);
            builder.Logging.ClearProviders();
            ApiRouter.ConfigureServices(builder.Services, context, sessionFactory);

            var app = builder.Build();
            try
            {
                ApiRouter.MapRoutes(app);

                await app.StartAsync(ct);
                var startedCallback = onStarted ?? NoOp;
                startedCallback(new Uri(app.Urls.First()));

                await app.WaitForShutdownAsync(ct);
                await app.StopAsync();
            }
            finally
            {
                context.ServerRuntime.StopAllThreads(hard: true);
                await context.ServerRuntime.DisposeRemoteChannelsAsync();
                await app.DisposeAsync();
            }
        }

        private static void NoOp(Uri _)
        {
        }
    }
}
