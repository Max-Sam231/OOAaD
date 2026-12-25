using Microsoft.AspNetCore.Mvc;

namespace SpaceBattle.Server.Api.Controllers
{
    [ApiController]
    [Route("ws")]
    public sealed class WebSocketController : ControllerBase
    {
        private static readonly Dictionary<bool, Func<WebSocketController, string?, Task>> ConnectActions =
            new Dictionary<bool, Func<WebSocketController, string?, Task>>
            {
                [false] = static (controller, _) =>
                {
                    controller.HttpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
                    return Task.CompletedTask;
                },
                [true] = static (controller, gameId) => controller.AcceptAndRunAsync(gameId),
            };

        private readonly ServerRuntimeContext _context;
        private readonly WebSocketSessionFactory _sessionFactory;

        public WebSocketController(ServerRuntimeContext context, WebSocketSessionFactory sessionFactory)
        {
            _context = context;
            _sessionFactory = sessionFactory;
        }

        [HttpGet]
        public Task Connect([FromQuery] string? gameId)
        {
            return ConnectActions[HttpContext.WebSockets.IsWebSocketRequest](this, gameId);
        }

        private async Task AcceptAndRunAsync(string? gameId)
        {
            var socket = await HttpContext.WebSockets.AcceptWebSocketAsync();
            try
            {
                var (sender, loop) = _sessionFactory.Create();
                var normalizedGameId = gameId ?? string.Empty;
                var connectionId = Guid.NewGuid().ToString("N");
                var subscription = WebSocketSubscriptionPolicyFactory.ForGameId(normalizedGameId);
                var detach = subscription.Attach(_context.Connections, normalizedGameId, connectionId, sender);

                await loop.RunAsync(socket, detach, HttpContext.RequestAborted);
            }
            finally
            {
                socket.Dispose();
            }
        }
    }
}
