using Microsoft.AspNetCore.Mvc;

namespace SpaceBattle.Server
{
    [ApiController]
    [Route("ws")]
    public sealed class WebSocketController : ControllerBase
    {
        private readonly ServerRuntimeContext _context;
        private readonly WebSocketSessionFactory _sessionFactory;

        public WebSocketController(
            ServerRuntimeContext context,
            WebSocketSessionFactory sessionFactory)
        {
            _context = context;
            _sessionFactory = sessionFactory;
        }

        [HttpGet]
        public async Task Connect([FromQuery] string? gameId)
        {
            if (!HttpContext.WebSockets.IsWebSocketRequest)
            {
                HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            var socket = await HttpContext.WebSockets.AcceptWebSocketAsync();
            try
            {
                var (sender, loop) = _sessionFactory.Create();
                var normalizedGameId = gameId ?? string.Empty;
                var connectionId = Guid.NewGuid().ToString("N");
                var hasGameId = !string.IsNullOrWhiteSpace(normalizedGameId);

                if (hasGameId)
                {
                    _context.Connections.Subscribe(normalizedGameId, connectionId, sender);
                }

                await loop.RunAsync(
                    socket,
                    () =>
                    {
                        if (hasGameId)
                        {
                            _context.Connections.Unsubscribe(normalizedGameId, connectionId);
                        }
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
