namespace SpaceBattle.Server.Api.Auth
{
    public sealed class AuthRequestValidator
    {
        private const string BearerPrefix = "Bearer ";

        private readonly IAuthService _authService;
        private readonly IAuthEnforcementPolicy _policy;

        public AuthRequestValidator(IAuthService authService, IAuthEnforcementPolicy policy)
        {
            ArgumentNullException.ThrowIfNull(authService);
            ArgumentNullException.ThrowIfNull(policy);

            _authService = authService;
            _policy = policy;
        }

        public bool RequireAuth => _policy.RequireAuth;

        public static string? ExtractToken(HttpRequest? request)
        {
            if (request is null)
            {
                return null;
            }

            var authHeader = request.Headers.Authorization.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(authHeader)
                && authHeader.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return authHeader.Substring(BearerPrefix.Length).Trim();
            }

            var queryToken = request.Query["token"].FirstOrDefault();
            return string.IsNullOrWhiteSpace(queryToken) ? null : queryToken.Trim();
        }

        public AuthValidationResult Validate(HttpRequest? request, string? requiredRole = null)
        {
            var token = ExtractToken(request);
            if (string.IsNullOrWhiteSpace(token))
            {
                return _policy.OnMissingToken();
            }

            if (!_authService.TryValidateToken(token, out var payload))
            {
                return new AuthValidationResult
                {
                    IsAllowed = false,
                    StatusCode = StatusCodes.Status401Unauthorized,
                    ErrorBody = "{\"error\":\"invalid_token\"}",
                };
            }

            if (requiredRole != null && !string.Equals(payload.Role, requiredRole, StringComparison.Ordinal))
            {
                return new AuthValidationResult
                {
                    IsAllowed = false,
                    StatusCode = StatusCodes.Status403Forbidden,
                    ErrorBody = "{\"error\":\"forbidden\"}",
                };
            }

            return new AuthValidationResult
            {
                IsAllowed = true,
                Payload = payload,
            };
        }
    }
}
