using Microsoft.AspNetCore.Mvc;
using SpaceBattle.Server.Transfer;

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
            ExecuteJsonPostAsync(body => TransferHttpRequestBuilder.ExecuteMigrateStart(body, _context.ExecuteMigrateStart));

        [HttpPost("import")]
        public Task<IActionResult> Import() =>
            ExecuteJsonPostAsync(body => TransferHttpRequestBuilder.ExecuteMigrateImport(body, _context.ServerScope));

        [HttpPost("forward")]
        public Task<IActionResult> Forward() =>
            ExecuteJsonPostAsync(body => TransferHttpRequestBuilder.ExecuteMigrateForward(body, _context.Router));

        private async Task<IActionResult> ExecuteJsonPostAsync(Func<string, (int StatusCode, string Body)> handler)
        {
            var rawBody = await TransferHttpRequestBuilder.ReadRequestBodyAsync(Request.Body, HttpContext.RequestAborted);
            var result = handler(rawBody);
            Response.StatusCode = result.StatusCode;
            return Content(result.Body, "application/json");
        }
    }
}
