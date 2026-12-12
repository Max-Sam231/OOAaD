using Microsoft.AspNetCore.Mvc;

namespace SpaceBattle.Server.Api.Controllers
{
    [ApiController]
    [Route("admin")]
    public sealed class AdminController : ControllerBase
    {
        private readonly ServerRuntimeContext _context;
        private readonly IHostApplicationLifetime _lifetime;

        public AdminController(ServerRuntimeContext context, IHostApplicationLifetime lifetime)
        {
            _context = context;
            _lifetime = lifetime;
        }

        [HttpPost("shutdown")]
        public IActionResult Shutdown([FromQuery] string? snapshotPath)
        {
            var normalizedSnapshotPath = string.IsNullOrWhiteSpace(snapshotPath) ? null : snapshotPath;
            _context.ExecuteShutdown(normalizedSnapshotPath);
            _lifetime.StopApplication();
            return Content("{\"status\":\"shutting_down\"}", "application/json");
        }

        [HttpPost("hot-reload")]
        public IActionResult HotReload([FromQuery] string? pluginsDir)
        {
            if (string.IsNullOrWhiteSpace(pluginsDir))
            {
                return BadRequest();
            }

            _context.ExecuteHotReload(pluginsDir);
            return Content("{\"status\":\"reloaded\"}", "application/json");
        }
    }
}
