using Microsoft.AspNetCore.Mvc;
using SpaceBattle.Lib;

namespace SpaceBattle.Server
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
        public Task Start() =>
            HttpJsonRequestBuilder.HandleJsonPostAsync(
                HttpContext,
                body => TransferHttpRequestBuilder.ExecuteMigrateStart(body, _context.ExecuteMigrateStart));

        [HttpPost("import")]
        public Task Import() =>
            HttpJsonRequestBuilder.HandleJsonPostAsync(
                HttpContext,
                body => TransferHttpRequestBuilder.ExecuteMigrateImport(body, _context.ServerScope));

        [HttpPost("forward")]
        public Task Forward() =>
            HttpJsonRequestBuilder.HandleJsonPostAsync(
                HttpContext,
                body => TransferHttpRequestBuilder.ExecuteMigrateForward(body, _context.Router));
    }
}
