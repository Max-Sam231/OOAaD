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
            services.AddSingleton(context.AuthService);
            services.AddSingleton(context.AuthValidator);
            services.AddSingleton(context.Metrics);
            services.AddCors(options =>
            {
                options.AddDefaultPolicy(policy =>
                {
                    if (context.Options.CorsOrigins.Contains("*", StringComparer.Ordinal))
                    {
                        policy.AllowAnyOrigin();
                    }
                    else
                    {
                        policy.WithOrigins(context.Options.CorsOrigins);
                    }

                    policy.AllowAnyHeader().AllowAnyMethod();
                });
            });
            services.AddControllers().AddApplicationPart(typeof(ApiRouter).Assembly);
        }

        public static void MapRoutes(WebApplication app)
        {
            app.UseCors();
            app.UseWebSockets();
            app.MapControllers();
        }
    }
}
