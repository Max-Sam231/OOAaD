namespace SpaceBattle.Server.Api
{
    public static class ApiRouter
    {
        public static void ConfigureServices(
            IServiceCollection services,
            ServerRuntimeContext context,
            WebSocketSessionFactory sessionFactory)
        {
            services.AddSingleton(context);
            services.AddSingleton(sessionFactory);
            services.AddControllers().AddApplicationPart(typeof(ApiRouter).Assembly);
        }

        public static void MapRoutes(WebApplication app)
        {
            app.UseWebSockets();
            app.MapControllers();
        }
    }
}
