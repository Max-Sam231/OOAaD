namespace SpaceBattle.Server.Api.Auth
{
    public interface IAuthEnforcementPolicy
    {
        bool RequireAuth { get; }

        AuthValidationResult OnMissingToken();
    }
}
