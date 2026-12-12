using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using NSubstitute;
using SpaceBattle.Lib;
using SpaceBattle.Server;

namespace SpaceBattle.Test
{
    public class ApiRouterTests
    {
        [Fact]
        public void ConfigureServicesAndMapRoutes_MapsAllMvcControllerRoutes()
        {
            var context = new ServerRuntimeContext(
                Substitute.For<IGameRouter>(),
                () => false,
                Substitute.For<IGameConnectionRegistry>(),
                Substitute.For<ICommandMessageDecoding>(),
                new ServerOptions(),
                new ServerRuntimeState(),
                new object(),
                _ => { },
                _ => { },
                (_, _) => { });

            var builder = WebApplication.CreateBuilder([]);
            ApiRouter.ConfigureServices(
                builder.Services,
                context,
                ServerRegisterController.CreateWebSocketSessionFactory(context));

            using var app = builder.Build();
            ApiRouter.MapRoutes(app);

            var routePatterns = ((IEndpointRouteBuilder)app)
                .DataSources
                .SelectMany(source => source.Endpoints)
                .OfType<RouteEndpoint>()
                .Select(endpoint => (endpoint.RoutePattern.RawText ?? string.Empty).TrimStart('/'))
                .ToHashSet(StringComparer.Ordinal);

            Assert.Contains("health", routePatterns);
            Assert.Contains("ws", routePatterns);
            Assert.Contains("admin/shutdown", routePatterns);
            Assert.Contains("admin/hot-reload", routePatterns);
            Assert.Contains("migrate/start", routePatterns);
            Assert.Contains("migrate/import", routePatterns);
            Assert.Contains("migrate/forward", routePatterns);
        }
    }
}
