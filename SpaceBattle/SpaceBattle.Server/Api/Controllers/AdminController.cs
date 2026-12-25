using Microsoft.AspNetCore.Mvc;

namespace SpaceBattle.Server.Api.Controllers
{
    [ApiController]
    [Route("admin")]
    public sealed class AdminController : ControllerBase
    {
        private static readonly Dictionary<bool, Func<AdminController, string?, IActionResult>> HotReloadActions =
            new Dictionary<bool, Func<AdminController, string?, IActionResult>>
            {
                [false] = static (controller, _) => controller.BadRequest(),
                [true] = static (controller, pluginsDir) =>
                {
                    controller._context.ExecuteHotReload(pluginsDir!);
                    return controller.Content("{\"status\":\"reloaded\"}", "application/json");
                },
            };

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
            return HotReloadActions[!string.IsNullOrWhiteSpace(pluginsDir)](this, pluginsDir);
        }
    }
}
