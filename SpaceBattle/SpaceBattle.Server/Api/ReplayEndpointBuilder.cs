using System.Text;
using System.Text.Json;
using App;
using SpaceBattle.Lib;

namespace SpaceBattle.Server.Api
{
    public static class ReplayEndpointBuilder
    {
        public static string ReadViewerHtml()
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "replay-viewer.html");
            return File.ReadAllText(path, Encoding.UTF8);
        }

        public static (int StatusCode, string Body) ExecuteDemo(object serverScope)
        {
            var body = "";
            new InSeparateScopeCommand(
                serverScope,
                new DelegatingCommand(() =>
                {
                    var replay = Ioc.Resolve<MatchReplay>("Replay.Demo");
                    body = MatchReplaySerializer.Serialize(replay);
                })).Execute();

            return (200, body);
        }

        public static (int StatusCode, string Body) ExecuteFrames(
            string rawBody,
            object serverScope)
        {
            ReplaySeekRequest? request;
            try
            {
                request = JsonSerializer.Deserialize<ReplaySeekRequest>(
                    rawBody,
                    SnapshotSerializerOptionsBuilder.Default);
            }
            catch (JsonException)
            {
                return (400, "{\"error\":\"invalid_json\"}");
            }

            if (request == null || string.IsNullOrWhiteSpace(request.ReplayJson))
            {
                return (400, "{\"error\":\"invalid_request\"}");
            }

            var statusCode = 200;
            var responseBody = "";

            new InSeparateScopeCommand(
                serverScope,
                new DelegatingCommand(() =>
                {
                    try
                    {
                        var replay = MatchReplaySerializer.Deserialize(request.ReplayJson);
                        var frames = Ioc.Resolve<ReplayFramesResponse>(
                            "Replay.Frames",
                            replay,
                            request.ToStep!,
                            request.RulesConfigOverride!);
                        responseBody = MatchReplaySerializer.SerializeFrames(frames);
                    }
                    catch (Exception)
                    {
                        statusCode = 400;
                        responseBody = "{\"error\":\"invalid_replay\"}";
                    }
                })).Execute();

            return (statusCode, responseBody);
        }

        public static (int StatusCode, string Body) ExecuteGetReplay(
            string gameId,
            object serverScope)
        {
            if (string.IsNullOrWhiteSpace(gameId))
            {
                return (400, "{\"error\":\"invalid_request\"}");
            }

            var statusCode = 404;
            var responseBody = "{\"error\":\"replay_not_found\"}";

            new InSeparateScopeCommand(
                serverScope,
                new DelegatingCommand(() =>
                {
                    var registry = Ioc.Resolve<IMatchReplayRegistry>("Server.Replays");
                    if (registry.TryGet(gameId, out var recorder))
                    {
                        statusCode = 200;
                        responseBody = MatchReplaySerializer.Serialize(recorder.BuildReplay());
                    }
                })).Execute();

            return (statusCode, responseBody);
        }

        public static (int StatusCode, string Body) ExecuteSeek(
            string rawBody,
            object serverScope)
        {
            ReplaySeekRequest? request;
            try
            {
                request = JsonSerializer.Deserialize<ReplaySeekRequest>(
                    rawBody,
                    SnapshotSerializerOptionsBuilder.Default);
            }
            catch (JsonException)
            {
                return (400, "{\"error\":\"invalid_json\"}");
            }

            if (request == null || string.IsNullOrWhiteSpace(request.ReplayJson))
            {
                return (400, "{\"error\":\"invalid_request\"}");
            }

            var statusCode = 200;
            var responseBody = "";

            new InSeparateScopeCommand(
                serverScope,
                new DelegatingCommand(() =>
                {
                    try
                    {
                        var replay = MatchReplaySerializer.Deserialize(request.ReplayJson);
                        var snapshot = Ioc.Resolve<GameSnapshot>(
                            "Replay.Seek",
                            replay,
                            request.ToStep!,
                            request.RulesConfigOverride!);
                        responseBody = GameSnapshotSerializer.Serialize(snapshot);
                    }
                    catch (Exception)
                    {
                        statusCode = 400;
                        responseBody = "{\"error\":\"invalid_replay\"}";
                    }
                })).Execute();

            return (statusCode, responseBody);
        }

        public static (int StatusCode, string Body) ExecuteBranch(
            string rawBody,
            object serverScope)
        {
            ReplayBranchRequest? request;
            try
            {
                request = JsonSerializer.Deserialize<ReplayBranchRequest>(
                    rawBody,
                    SnapshotSerializerOptionsBuilder.Default);
            }
            catch (JsonException)
            {
                return (400, "{\"error\":\"invalid_json\"}");
            }

            if (request == null
                || string.IsNullOrWhiteSpace(request.ReplayJson)
                || string.IsNullOrWhiteSpace(request.NewGameId))
            {
                return (400, "{\"error\":\"invalid_request\"}");
            }

            var statusCode = 200;
            var responseBody = "{\"status\":\"branched\"}";

            new InSeparateScopeCommand(
                serverScope,
                new DelegatingCommand(() =>
                {
                    var runtime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
                    if (runtime.Games.ContainsKey(request.NewGameId))
                    {
                        statusCode = 409;
                        responseBody = "{\"error\":\"conflict\"}";
                        return;
                    }

                    GameSnapshot rewound;
                    try
                    {
                        var replay = MatchReplaySerializer.Deserialize(request.ReplayJson);
                        rewound = Ioc.Resolve<GameSnapshot>(
                            "Replay.Seek",
                            replay,
                            request.ToStep!,
                            request.RulesConfigOverride!);
                    }
                    catch (Exception)
                    {
                        statusCode = 400;
                        responseBody = "{\"error\":\"invalid_replay\"}";
                        return;
                    }

                    try
                    {
                        MatchReplayBuilder.RestoreBranchedSnapshot(rewound, request.NewGameId, runtime);
                    }
                    catch (InvalidOperationException)
                    {
                        statusCode = 503;
                        responseBody = "{\"error\":\"queue_full\"}";
                    }
                })).Execute();

            return (statusCode, responseBody);
        }
    }
}
