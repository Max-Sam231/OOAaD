namespace SpaceBattle.Server.Api.Auth
{
    public sealed class StrictAuthPolicy : IAuthEnforcementPolicy
    {
        public bool RequireAuth => true;

        public AuthValidationResult OnMissingToken() =>
            new AuthValidationResult
            {
                IsAllowed = false,
                StatusCode = StatusCodes.Status401Unauthorized,
                ErrorBody = "{\"error\":\"unauthorized\"}",
            };
    }
}
