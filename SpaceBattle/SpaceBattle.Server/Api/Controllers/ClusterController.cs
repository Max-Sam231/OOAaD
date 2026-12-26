using Microsoft.AspNetCore.Mvc;

namespace SpaceBattle.Server.Api.Controllers
{
    [ApiController]
    public sealed class ClusterController : ControllerBase
    {
        private readonly ServerRuntimeContext _context;

        public ClusterController(ServerRuntimeContext context)
        {
            _context = context;
        }

        [HttpGet("/cluster/state")]
        public IActionResult GetClusterState()
        {
            var json = ControlApiRequestBuilder.SerializeJson(_context.GetClusterState());
            return Content(json, "application/json");
        }

        [HttpGet("/metrics")]
        public IActionResult GetMetrics()
        {
            var threads = _context.ServerRuntime.GetThreadsSnapshot();
            var totalQueueDepth = 0;
            for (var i = 0; i < threads.Length; i++)
            {
                totalQueueDepth += threads[i].QueueDepth;
            }

            var body = _context.Metrics.FormatPrometheus(_context.ServerRuntime.Games.Count, totalQueueDepth);
            return Content(body, "text/plain; version=0.0.4");
        }
    }
}
