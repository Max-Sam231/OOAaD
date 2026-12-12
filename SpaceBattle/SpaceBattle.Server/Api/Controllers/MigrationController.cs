using System.Text;
using Microsoft.AspNetCore.Mvc;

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
            HandleJsonPostAsync(
                body => MigrationEndpointBuilder.ExecuteMigrateStart(body, _context.ExecuteMigrateStart));

        [HttpPost("import")]
        public Task<IActionResult> Import() =>
            HandleJsonPostAsync(
                body => MigrationEndpointBuilder.ExecuteMigrateImport(body, _context.ServerScope));

        [HttpPost("forward")]
        public Task<IActionResult> Forward() =>
            HandleJsonPostAsync(
                body => MigrationEndpointBuilder.ExecuteMigrateForward(body, _context.Router));

        private async Task<IActionResult> HandleJsonPostAsync(
            Func<string, (int StatusCode, string Body)> handler)
        {
            using var buffer = new MemoryStream();
            await Request.Body.CopyToAsync(buffer, HttpContext.RequestAborted);
            var rawBody = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
            var result = handler(rawBody);
            Response.StatusCode = result.StatusCode;
            return Content(result.Body, "application/json");
        }
    }
}
