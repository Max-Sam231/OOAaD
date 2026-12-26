namespace SpaceBattle.Server.Api.Auth
{
    public sealed class UserAccount
    {
        public string UserId { get; init; } = "";

        public string Username { get; init; } = "";

        public string PasswordHash { get; set; } = "";

        public string Role { get; set; } = UserRole.Player;

        public DateTime CreatedAtUtc { get; init; }
    }
}
