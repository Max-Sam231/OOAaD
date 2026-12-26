namespace SpaceBattle.Server.Api.Auth
{
    public sealed class OptionalAuthPolicy : IAuthEnforcementPolicy
    {
        public bool RequireAuth => false;

        public AuthValidationResult OnMissingToken() =>
            new AuthValidationResult { IsAllowed = true };
    }
}
