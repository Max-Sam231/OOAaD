namespace SpaceBattle.Server.Api.Auth
{
    public static class UserRole
    {
        public const string Player = "Player";
        public const string Spectator = "Spectator";
        public const string Admin = "Admin";

        private static readonly HashSet<string> SelfRegistrableRoles =
            new HashSet<string>(StringComparer.Ordinal)
            {
                Player,
                Spectator,
            };

        public static bool IsSelfRegistrable(string? role) =>
            role is not null && SelfRegistrableRoles.Contains(role);
    }
}
