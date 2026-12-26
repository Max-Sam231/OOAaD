namespace SpaceBattle.Server
{
    public sealed class ServerOptions
    {
        public int WorkerThreadCount { get; set; } = 2;
        public int OutboundChannelCapacity { get; set; } = 64;
        public int MaxWebSocketMessageBytes { get; set; } = 65536;
        public TimeSpan GracefulStopTimeout { get; set; } = TimeSpan.FromSeconds(5);
        public bool RequireAuth { get; set; }
        public string AuthSecret { get; set; } = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        public string? UsersFilePath { get; set; }
        public string? AdminUser { get; set; }
        public string? AdminPassword { get; set; }
        public string NodeName { get; set; } = "node-1";
        public string[] CorsOrigins { get; set; } = new[] { "*" };
        public TimeSpan TokenLifetime { get; set; } = TimeSpan.FromHours(12);
    }
}
