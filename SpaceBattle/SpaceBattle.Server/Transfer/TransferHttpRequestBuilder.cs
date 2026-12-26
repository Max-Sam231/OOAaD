using System.Text;
using System.Text.Json;
using App;
using SpaceBattle.Lib;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Server
{
    public static class TransferHttpRequestBuilder
    {
        private static readonly Dictionary<MessageRoutingStatus, (int StatusCode, string Body)> ForwardRoutingResponses =
            new Dictionary<MessageRoutingStatus, (int StatusCode, string Body)>
            {
                [MessageRoutingStatus.Accepted] = (200, "{\"status\":\"accepted\"}"),
                [MessageRoutingStatus.GameNotFound] = (404, "{\"error\":\"game_not_found\"}"),
                [MessageRoutingStatus.QueueFull] = (503, "{\"error\":\"queue_full\"}"),
            };

        public static HttpRequestMessage BuildImportRequest(
            string targetBaseUrl,
            string gameId,
            string snapshotJson)
        {
            var payload = new MigrateImportRequest
            {
                GameId = gameId,
                SnapshotJson = snapshotJson,
            };
            var json = JsonSerializer.Serialize(payload, SnapshotSerializerOptionsBuilder.Default);
            return new HttpRequestMessage(
                HttpMethod.Post,
                new Uri(targetBaseUrl.TrimEnd('/') + "/migrate/import"))
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        }

        public static HttpRequestMessage BuildForwardRequest(
            string targetBaseUrl,
            CommandDescription description)
        {
            var json = JsonSerializer.Serialize(description, SnapshotSerializerOptionsBuilder.Default);
            return new HttpRequestMessage(
                HttpMethod.Post,
                new Uri(targetBaseUrl.TrimEnd('/') + "/migrate/forward"))
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        }

        public static TransferResponse BuildResponse(HttpResponseMessage response)
        {
            var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            return new TransferResponse
            {
                IsSuccess = response.IsSuccessStatusCode,
                StatusCode = (int)response.StatusCode,
                Error = response.IsSuccessStatusCode ? "" : body,
            };
        }

        public static TransferResponse BuildFailure(int statusCode, string error)
        {
            return new TransferResponse
            {
                IsSuccess = false,
                StatusCode = statusCode,
                Error = error,
            };
        }

        public static (int StatusCode, string Body) ExecuteMigrateStart(
            string rawBody,
            Action<string, string> startRemoteMigration)
        {
            MigrateStartRequest? request;
            try
            {
                request = JsonSerializer.Deserialize<MigrateStartRequest>(
                    rawBody,
                    SnapshotSerializerOptionsBuilder.Default);
            }
            catch (JsonException)
            {
                return (400, "{\"error\":\"invalid_json\"}");
            }

            if (request == null
                || string.IsNullOrWhiteSpace(request.GameId)
                || !IsValidHttpUrl(request.TargetUrl))
            {
                return (400, "{\"error\":\"invalid_request\"}");
            }

            try
            {
                startRemoteMigration(request.GameId, request.TargetUrl);
                return (200, "{\"status\":\"migrated\"}");
            }
            catch (KeyNotFoundException)
            {
                return (404, "{\"error\":\"game_not_found\"}");
            }
            catch (RemoteMigrationFailedException exception)
            {
                return exception.StatusCode == 409
                    ? (409, "{\"error\":\"conflict\"}")
                    : (502, "{\"error\":\"bad_gateway\"}");
            }
        }

        public static (int StatusCode, string Body) ExecuteMigrateImport(
            string rawBody,
            object serverScope)
        {
            MigrateImportRequest? request;
            try
            {
                request = JsonSerializer.Deserialize<MigrateImportRequest>(
                    rawBody,
                    SnapshotSerializerOptionsBuilder.Default);
            }
            catch (JsonException)
            {
                return (400, "{\"error\":\"invalid_json\"}");
            }

            if (request == null
                || string.IsNullOrWhiteSpace(request.GameId)
                || string.IsNullOrWhiteSpace(request.SnapshotJson))
            {
                return (400, "{\"error\":\"invalid_request\"}");
            }

            var statusCode = 200;
            var responseBody = "{\"status\":\"imported\"}";

            new InSeparateScopeCommand(
                serverScope,
                new DelegatingCommand(() =>
                {
                    var runtime = Ioc.Resolve<ServerRuntimeState>("Server.Runtime.State");
                    var holder = Ioc.Resolve<ScopeParentHolder>("Server.Scope.Holder");

                    GameSnapshot snapshot;
                    try
                    {
                        snapshot = GameSnapshotSerializer.Deserialize(request.SnapshotJson);
                        if (!string.Equals(snapshot.GameId, request.GameId, StringComparison.Ordinal))
                        {
                            throw new InvalidOperationException("Snapshot game_id does not match request game_id.");
                        }

                        if (snapshot.RulesConfig.Length > 0)
                        {
                            new InSeparateScopeCommand(
                                holder.Current,
                                new DelegatingCommand(() => Ioc.Resolve<GameRulesConfig>("Game.Rules.Parse", snapshot.RulesConfig)))
                                .Execute();
                        }
                    }
                    catch (Exception)
                    {
                        statusCode = 400;
                        responseBody = "{\"error\":\"invalid_snapshot\"}";
                        return;
                    }

                    if ((runtime.SupportedRulesVersions.Count > 0
                         && !runtime.SupportedRulesVersions.Contains(snapshot.RulesVersion))
                        || runtime.Games.ContainsKey(request.GameId))
                    {
                        statusCode = 409;
                        responseBody = "{\"error\":\"conflict\"}";
                        return;
                    }

                    var threads = runtime.GetThreadsSnapshot();
                    var targetIndex = (StringComparer.Ordinal.GetHashCode(request.GameId) & int.MaxValue) % threads.Length;
                    var targetThread = threads[targetIndex];
                    try
                    {
                        Ioc.Resolve<TransferableGame>("Game.Restore", request.SnapshotJson, targetThread);
                    }
                    catch (InvalidOperationException)
                    {
                        statusCode = 503;
                        responseBody = "{\"error\":\"queue_full\"}";
                    }
                })).Execute();

            return (statusCode, responseBody);
        }

        public static (int StatusCode, string Body) ExecuteMigrateForward(
            string rawBody,
            IGameRouter router)
        {
            CommandDescription? description;
            try
            {
                description = JsonSerializer.Deserialize<CommandDescription>(
                    rawBody,
                    SnapshotSerializerOptionsBuilder.Default);
            }
            catch (JsonException)
            {
                return (400, "{\"error\":\"invalid_json\"}");
            }

            if (description == null
                || string.IsNullOrWhiteSpace(description.GameId)
                || string.IsNullOrWhiteSpace(description.Type))
            {
                return (400, "{\"error\":\"invalid_message\"}");
            }

            return ForwardRoutingResponses[router.Route(description)];
        }

        public static async Task<string> ReadRequestBodyAsync(Stream body, CancellationToken ct)
        {
            using var reader = new StreamReader(body, Encoding.UTF8);
            return await reader.ReadToEndAsync(ct);
        }

        private static bool IsValidHttpUrl(string? rawUrl)
        {
            return Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        }
    }
}
