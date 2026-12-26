using Microsoft.AspNetCore.Mvc;

namespace SpaceBattle.Server.Api.Controllers
{
    [ApiController]
    [Route("ws")]
    public sealed class WebSocketController : ControllerBase
    {
        private readonly ServerRuntimeContext _context;
        private readonly WebSocketSessionFactory _sessionFactory;

        public WebSocketController(ServerRuntimeContext context, WebSocketSessionFactory sessionFactory)
        {
            _context = context;
            _sessionFactory = sessionFactory;
        }

        [HttpGet]
        public async Task Connect([FromQuery] string? gameId, [FromQuery] string? mode = null)
        {
            if (!HttpContext.WebSockets.IsWebSocketRequest)
            {
                HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            var auth = _context.AuthValidator.Validate(HttpContext.Request);
            if (!auth.IsAllowed)
            {
                HttpContext.Response.StatusCode = auth.StatusCode;
                return;
            }

            var normalizedGameId = gameId ?? string.Empty;
            if (!_sessionFactory.TryCreate(
                mode,
                normalizedGameId,
                auth.Payload,
                out var sender,
                out var loop,
                out var onConnected,
                out var onDisconnected,
                out var errorStatusCode))
            {
                HttpContext.Response.StatusCode = errorStatusCode;
                return;
            }

            var socket = await HttpContext.WebSockets.AcceptWebSocketAsync();
            onConnected();
            try
            {
                var connectionId = Guid.NewGuid().ToString("N");
                var subscription = WebSocketSubscriptionPolicyFactory.ForGameId(normalizedGameId);
                var detach = subscription.Attach(_context, normalizedGameId, connectionId, sender);

                await loop.RunAsync(
                    socket,
                    () =>
                    {
                        detach();
                        onDisconnected();
                    },
                    HttpContext.RequestAborted);
            }
            finally
            {
                socket.Dispose();
            }
        }
    }
}
