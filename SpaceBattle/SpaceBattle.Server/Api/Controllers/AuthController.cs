using Microsoft.AspNetCore.Mvc;
using SpaceBattle.Server.Api.Auth;

namespace SpaceBattle.Server.Api.Controllers
{
    [ApiController]
    [Route("auth")]
    public sealed class AuthController : ControllerBase
    {
        private readonly ServerRuntimeContext _context;

        public AuthController(ServerRuntimeContext context)
        {
            _context = context;
        }

        [HttpPost("register")]
        public Task<IActionResult> Register() =>
            ExecuteJsonPostAsync(body => ControlApiRequestBuilder.ExecuteAuthRegister(body, _context.AuthService));

        [HttpPost("login")]
        public Task<IActionResult> Login() =>
            ExecuteJsonPostAsync(body => ControlApiRequestBuilder.ExecuteAuthLogin(body, _context.AuthService));

        [HttpGet("users")]
        public IActionResult ListUsers()
        {
            var validation = _context.AuthValidator.Validate(HttpContext.Request, UserRole.Admin);
            if (!validation.IsAllowed)
            {
                Response.StatusCode = validation.StatusCode;
                return Content(validation.ErrorBody, "application/json");
            }

            var json = ControlApiRequestBuilder.SerializeJson(_context.AuthService.ListUsers());
            return Content(json, "application/json");
        }

        [HttpPost("admins")]
        public async Task<IActionResult> CreateOrPromoteAdmin()
        {
            var validation = _context.AuthValidator.Validate(HttpContext.Request, UserRole.Admin);
            if (!validation.IsAllowed)
            {
                Response.StatusCode = validation.StatusCode;
                return Content(validation.ErrorBody, "application/json");
            }

            return await ExecuteJsonPostAsync(body =>
                ControlApiRequestBuilder.ExecuteAuthAdmins(body, _context.AuthService));
        }

        private async Task<IActionResult> ExecuteJsonPostAsync(Func<string, (int StatusCode, string Body)> handler)
        {
            var rawBody = await TransferHttpRequestBuilder.ReadRequestBodyAsync(Request.Body, HttpContext.RequestAborted);
            var result = handler(rawBody);
            Response.StatusCode = result.StatusCode;
            return Content(result.Body, "application/json");
        }
    }
}
