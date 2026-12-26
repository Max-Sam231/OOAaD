using Microsoft.AspNetCore.Mvc;

namespace SpaceBattle.Server.Api.Controllers
{
    [ApiController]
    [Route("games")]
    public sealed class GamesController : ControllerBase
    {
        private readonly ServerRuntimeContext _context;

        public GamesController(ServerRuntimeContext context)
        {
            _context = context;
        }

        [HttpGet]
        public IActionResult List()
        {
            var json = ControlApiRequestBuilder.SerializeJson(_context.ListGames());
            return Content(json, "application/json");
        }

        [HttpGet("{gameId}")]
        public IActionResult GetById(string gameId)
        {
            var game = _context.TryGetGame(gameId);
            if (game == null)
            {
                Response.StatusCode = StatusCodes.Status404NotFound;
                return Content("{\"error\":\"game_not_found\"}", "application/json");
            }

            return Content(ControlApiRequestBuilder.SerializeJson(game), "application/json");
        }

        [HttpPost]
        public async Task<IActionResult> Create()
        {
            var validation = _context.AuthValidator.Validate(HttpContext.Request);
            if (!validation.IsAllowed)
            {
                Response.StatusCode = validation.StatusCode;
                return Content(validation.ErrorBody, "application/json");
            }

            var rawBody = await TransferHttpRequestBuilder.ReadRequestBodyAsync(Request.Body, HttpContext.RequestAborted);
            var result = ControlApiRequestBuilder.ExecuteCreateGame(rawBody, _context.CreateGame);
            Response.StatusCode = result.StatusCode;
            return Content(result.Body, "application/json");
        }

        [HttpPost("from-text")]
        public async Task<IActionResult> CreateFromText([FromQuery] string? gameId = null)
        {
            var validation = _context.AuthValidator.Validate(HttpContext.Request);
            if (!validation.IsAllowed)
            {
                Response.StatusCode = validation.StatusCode;
                return Content(validation.ErrorBody, "application/json");
            }

            var rawBody = await TransferHttpRequestBuilder.ReadRequestBodyAsync(Request.Body, HttpContext.RequestAborted);
            var result = _context.CreateGameFromText(gameId, rawBody);
            Response.StatusCode = result.StatusCode;
            return Content(result.Body, "application/json");
        }
    }
}
