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

        private static readonly Dictionary<int, (int StatusCode, string Body)> MigrationErrorResponses =
            new Dictionary<int, (int StatusCode, string Body)>
            {
                [409] = (409, "{\"error\":\"conflict\"}"),
            };

        private static readonly Dictionary<bool, Action<object, string>> RulesValidationActions =
            new Dictionary<bool, Action<object, string>>
            {
                [false] = static (_, _) => { },
                [true] = static (scope, rulesConfig) =>
                    new InSeparateScopeCommand(
                        scope,
                        new DelegatingCommand(() => Ioc.Resolve<GameRulesConfig>("Game.Rules.Parse", rulesConfig)))
                        .Execute(),
            };

        private static readonly Dictionary<bool, Func<MigrateStartRequest?, Action<string, string>, (int StatusCode, string Body)>> StartHandlers =
            new Dictionary<bool, Func<MigrateStartRequest?, Action<string, string>, (int StatusCode, string Body)>>
            {
                [false] = static (_, _) => (400, "{\"error\":\"invalid_request\"}"),
                [true] = static (request, startRemoteMigration) => RunMigrateStart(request!, startRemoteMigration),
            };

        private static readonly Dictionary<bool, Func<MigrateImportRequest?, object, (int StatusCode, string Body)>> ImportHandlers =
            new Dictionary<bool, Func<MigrateImportRequest?, object, (int StatusCode, string Body)>>
            {
                [false] = static (_, _) => (400, "{\"error\":\"invalid_request\"}"),
                [true] = static (request, serverScope) => RunMigrateImport(request!, serverScope),
            };

        private static readonly Dictionary<bool, Func<ServerRuntimeState, MigrateImportRequest, (int StatusCode, string Body)>> ConflictHandlers =
            new Dictionary<bool, Func<ServerRuntimeState, MigrateImportRequest, (int StatusCode, string Body)>>
            {
                [true] = static (_, _) => (409, "{\"error\":\"conflict\"}"),
                [false] = static (runtime, request) => RestoreImportedGame(runtime, request),
            };

        private static readonly Dictionary<bool, Func<CommandDescription?, IGameRouter, (int StatusCode, string Body)>> ForwardHandlers =
            new Dictionary<bool, Func<CommandDescription?, IGameRouter, (int StatusCode, string Body)>>
            {
                [false] = static (_, _) => (400, "{\"error\":\"invalid_message\"}"),
                [true] = static (description, router) => ForwardRoutingResponses[router.Route(description!)],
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

            var isValid = request != null
                && !string.IsNullOrWhiteSpace(request.GameId)
                && IsValidHttpUrl(request.TargetUrl);
            return StartHandlers[isValid](request, startRemoteMigration);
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

            var isValid = request != null
                && !string.IsNullOrWhiteSpace(request.GameId)
                && !string.IsNullOrWhiteSpace(request.SnapshotJson);
            return ImportHandlers[isValid](request, serverScope);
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

            var isValid = description != null
                && !string.IsNullOrWhiteSpace(description.GameId)
                && !string.IsNullOrWhiteSpace(description.Type);
            return ForwardHandlers[isValid](description, router);
        }

        public static async Task<string> ReadRequestBodyAsync(Stream body, CancellationToken ct)
        {
            using var reader = new StreamReader(body, Encoding.UTF8);
            return await reader.ReadToEndAsync(ct);
        }

        private static (int StatusCode, string Body) RunMigrateStart(
            MigrateStartRequest request,
            Action<string, string> startRemoteMigration)
        {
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
                return MigrationErrorResponses.GetValueOrDefault(
                    exception.StatusCode,
                    (502, "{\"error\":\"bad_gateway\"}"));
            }
        }

        private static (int StatusCode, string Body) RunMigrateImport(
            MigrateImportRequest request,
            object serverScope)
        {
            var result = (StatusCode: 200, Body: "{\"status\":\"imported\"}");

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
                        SnapshotValidationPolicy.Ensure(
                            string.Equals(snapshot.GameId, request.GameId, StringComparison.Ordinal),
                            "Snapshot game_id does not match request game_id.");

                        RulesValidationActions[snapshot.RulesConfig.Length > 0](holder.Current, snapshot.RulesConfig);
                    }
                    catch (Exception)
                    {
                        result = (400, "{\"error\":\"invalid_snapshot\"}");
                        return;
                    }

                    var isConflict = (runtime.SupportedRulesVersions.Count > 0
                            && !runtime.SupportedRulesVersions.Contains(snapshot.RulesVersion))
                        || runtime.Games.ContainsKey(request.GameId);
                    result = ConflictHandlers[isConflict](runtime, request);
                })).Execute();

            return result;
        }

        private static (int StatusCode, string Body) RestoreImportedGame(
            ServerRuntimeState runtime,
            MigrateImportRequest request)
        {
            var threads = runtime.GetThreadsSnapshot();
            var targetIndex = (StringComparer.Ordinal.GetHashCode(request.GameId) & int.MaxValue) % threads.Length;
            var targetThread = threads[targetIndex];
            try
            {
                Ioc.Resolve<TransferableGame>("Game.Restore", request.SnapshotJson, targetThread);
                return (200, "{\"status\":\"imported\"}");
            }
            catch (InvalidOperationException)
            {
                return (503, "{\"error\":\"queue_full\"}");
            }
        }

        private static bool IsValidHttpUrl(string? rawUrl)
        {
            return Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        }
    }
}
