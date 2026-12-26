using App;
using App.Scopes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using SpaceBattle.Server;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Test
{
    public class ApiRouterTests : IDisposable
    {
        public void Dispose()
        {
            new InitCommand().Execute();
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Clear").Execute();
        }

        [Fact]
        public async Task ApiRouter_RegistersAllSpec03MvcControllerRoutes()
        {
            var args = new[] { "--urls", "http://127.0.0.1:0" };
            var context = ServerRegisterController.Initialize(args, null);
            var sessionFactory = ServerRegisterController.CreateWebSocketSessionFactory(context);

            var builder = WebApplication.CreateBuilder(args);
            ApiRouter.ConfigureServices(builder.Services, context, sessionFactory);

            var app = builder.Build();
            try
            {
                ApiRouter.MapRoutes(app);

                var routes = ((IEndpointRouteBuilder)app).DataSources
                    .SelectMany(dataSource => dataSource.Endpoints)
                    .OfType<RouteEndpoint>()
                    .SelectMany(endpoint =>
                    {
                        var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [];
                        var pattern = endpoint.RoutePattern.RawText ?? string.Empty;
                        return methods.Select(method => $"{method} {pattern}");
                    })
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                Assert.Contains("GET health", routes);
                Assert.Contains("GET ws", routes);
                Assert.Contains("POST admin/shutdown", routes);
                Assert.Contains("POST admin/hot-reload", routes);
                Assert.Contains("POST migrate/start", routes);
                Assert.Contains("POST migrate/import", routes);
                Assert.Contains("POST migrate/forward", routes);
                Assert.Contains("POST migrate/thread", routes);
                Assert.Contains("POST auth/register", routes);
                Assert.Contains("POST auth/login", routes);
                Assert.Contains("GET auth/users", routes);
                Assert.Contains("POST auth/admins", routes);
                Assert.Contains("GET games", routes);
                Assert.Contains("GET games/{gameId}", routes);
                Assert.Contains("POST games", routes);
                Assert.Contains("POST games/from-text", routes);
                Assert.Contains("GET cluster/state", routes);
                Assert.Contains("GET metrics", routes);
                Assert.Contains("GET replay/viewer", routes);
                Assert.Contains("GET replay/{gameId}", routes);
                Assert.Contains("POST replay/demo", routes);
                Assert.Contains("POST replay/frames", routes);
                Assert.Contains("POST replay/seek", routes);
                Assert.Contains("POST replay/branch", routes);
                Assert.Equal(24, routes.Count);
            }
            finally
            {
                context.ServerRuntime.StopAllThreads(hard: true);
                await context.ServerRuntime.DisposeRemoteChannelsAsync();
                await app.DisposeAsync();
            }
        }
    }
}
