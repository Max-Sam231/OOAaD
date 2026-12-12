using System.Text;
using Microsoft.AspNetCore.Mvc;

namespace SpaceBattle.Server.Api.Controllers
{
    [ApiController]
    [Route("replay")]
    public sealed class ReplayController : ControllerBase
    {
        private readonly ServerRuntimeContext _context;

        public ReplayController(ServerRuntimeContext context)
        {
            _context = context;
        }

        [HttpGet("viewer")]
        public IActionResult Viewer() =>
            Content(ReplayEndpointBuilder.ReadViewerHtml(), "text/html; charset=utf-8");

        [HttpGet("{gameId}")]
        public IActionResult Get(string gameId)
        {
            var result = ReplayEndpointBuilder.ExecuteGetReplay(gameId, _context.ServerScope);
            Response.StatusCode = result.StatusCode;
            return Content(result.Body, "application/json");
        }

        [HttpPost("demo")]
        public IActionResult Demo()
        {
            var result = ReplayEndpointBuilder.ExecuteDemo(_context.ServerScope);
            Response.StatusCode = result.StatusCode;
            return Content(result.Body, "application/json");
        }

        [HttpPost("frames")]
        public Task<IActionResult> Frames() =>
            HandleJsonPostAsync(
                body => ReplayEndpointBuilder.ExecuteFrames(body, _context.ServerScope));

        [HttpPost("seek")]
        public Task<IActionResult> Seek() =>
            HandleJsonPostAsync(
                body => ReplayEndpointBuilder.ExecuteSeek(body, _context.ServerScope));

        [HttpPost("branch")]
        public Task<IActionResult> Branch() =>
            HandleJsonPostAsync(
                body => ReplayEndpointBuilder.ExecuteBranch(body, _context.ServerScope));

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
