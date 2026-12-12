using Microsoft.AspNetCore.Mvc;

namespace SpaceBattle.Server
{
    [ApiController]
    [Route("health")]
    public sealed class HealthController : ControllerBase
    {
        [HttpGet]
        public IActionResult Get() => Content("{\"status\":\"ok\"}", "application/json");
    }
}
