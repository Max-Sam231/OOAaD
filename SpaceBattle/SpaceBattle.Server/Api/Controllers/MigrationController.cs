using Microsoft.AspNetCore.Mvc;
using SpaceBattle.Server.Api.Auth;

namespace SpaceBattle.Server.Api.Controllers
{
    [ApiController]
    [Route("migrate")]
    public sealed class MigrationController : ControllerBase
    {
        private readonly ServerRuntimeContext _context;

        public MigrationController(ServerRuntimeContext context)
        {
            _context = context;
        }

        [HttpPost("start")]
        public Task<IActionResult> Start() =>
            ExecuteAdminJsonPostAsync(body => TransferHttpRequestBuilder.ExecuteMigrateStart(body, _context.ExecuteMigrateStart));

        [HttpPost("import")]
        public Task<IActionResult> Import() =>
            ExecuteAdminJsonPostAsync(body => TransferHttpRequestBuilder.ExecuteMigrateImport(body, _context.ServerScope));

        [HttpPost("forward")]
        public Task<IActionResult> Forward() =>
            ExecuteAdminJsonPostAsync(body => TransferHttpRequestBuilder.ExecuteMigrateForward(body, _context.Router));

        [HttpPost("thread")]
        public Task<IActionResult> MigrateThread() =>
            ExecuteAdminJsonPostAsync(body => ControlApiRequestBuilder.ExecuteMigrateThread(body, _context.ExecuteMigrateThread));

        private async Task<IActionResult> ExecuteAdminJsonPostAsync(Func<string, (int StatusCode, string Body)> handler)
        {
            var validation = _context.AuthValidator.Validate(HttpContext.Request, UserRole.Admin);
            if (!validation.IsAllowed)
            {
                Response.StatusCode = validation.StatusCode;
                return Content(validation.ErrorBody, "application/json");
            }

            var rawBody = await TransferHttpRequestBuilder.ReadRequestBodyAsync(Request.Body, HttpContext.RequestAborted);
            var result = handler(rawBody);
            Response.StatusCode = result.StatusCode;
            return Content(result.Body, "application/json");
        }
    }
}
