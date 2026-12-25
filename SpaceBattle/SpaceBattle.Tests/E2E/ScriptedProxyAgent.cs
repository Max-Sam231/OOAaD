using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using SpaceBattle.Server;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Test
{
    public sealed class ScriptedProxyAgent
    {
        private static readonly Dictionary<WebSocketState, Func<ClientWebSocket, CancellationToken, Task>> GracefulCloseActions =
            new Dictionary<WebSocketState, Func<ClientWebSocket, CancellationToken, Task>>
            {
                [WebSocketState.Open] = static (ws, ct) => ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", ct),
            };

        private static readonly Dictionary<WebSocketState, Func<ClientWebSocket, Task>> FallbackCloseActions =
            new Dictionary<WebSocketState, Func<ClientWebSocket, Task>>
            {
                [WebSocketState.Open] = static ws => ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None),
                [WebSocketState.CloseReceived] = static ws => ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None),
            };

        private static readonly Dictionary<WebSocketMessageType, Func<MemoryStream, byte[], int, string?>> FinalizeReceivedFrame =
            new Dictionary<WebSocketMessageType, Func<MemoryStream, byte[], int, string?>>
            {
                [WebSocketMessageType.Close] = static (_, _, _) => null,
                [WebSocketMessageType.Text] = static (ms, buffer, count) =>
                {
                    ms.Write(buffer, 0, count);
                    return Encoding.UTF8.GetString(ms.ToArray());
                },
                [WebSocketMessageType.Binary] = static (ms, buffer, count) =>
                {
                    ms.Write(buffer, 0, count);
                    return Encoding.UTF8.GetString(ms.ToArray());
                },
            };

        private readonly IReadOnlyList<CommandDescription> _script;

        public ScriptedProxyAgent(string playerId, IReadOnlyList<CommandDescription> script)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(playerId);
            ArgumentNullException.ThrowIfNull(script);

            PlayerId = playerId;
            _script = script;
        }

        public string PlayerId { get; }

        public static ScriptedProxyAgent Silent(string playerId)
        {
            return new ScriptedProxyAgent(playerId, Array.Empty<CommandDescription>());
        }

        public static ScriptedProxyAgent Scripted(string playerId, IReadOnlyList<CommandDescription> script)
        {
            return new ScriptedProxyAgent(playerId, script);
        }

        public IReadOnlyList<MessageRoutingStatus> PlayInProcess(IGameRouter router)
        {
            ArgumentNullException.ThrowIfNull(router);

            var statuses = new List<MessageRoutingStatus>(_script.Count);
            for (var i = 0; i < _script.Count; i++)
            {
                statuses.Add(router.Route(_script[i]));
            }

            return statuses;
        }

        public async Task<IReadOnlyList<string>> PlayWebSocketAsync(
            Uri wsUri,
            Func<IReadOnlyList<string>, bool> stopCondition,
            CancellationToken ct)
        {
            ArgumentNullException.ThrowIfNull(wsUri);
            ArgumentNullException.ThrowIfNull(stopCondition);

            using var ws = new ClientWebSocket();
            await ws.ConnectAsync(wsUri, ct);
            var received = new List<string>();
            try
            {
                for (var i = 0; i < _script.Count; i++)
                {
                    var json = JsonSerializer.Serialize(_script[i]);
                    var bytes = Encoding.UTF8.GetBytes(json);
                    await ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
                }

                var buffer = new byte[16384];
                while (!stopCondition(received) && await ReceiveFullTextAsync(ws, buffer, ct) is { } msg)
                {
                    received.Add(msg);
                }

                await GracefulCloseActions.GetValueOrDefault(ws.State, static (_, _) => Task.CompletedTask)(ws, ct);
            }
            finally
            {
                await FallbackCloseActions.GetValueOrDefault(ws.State, static _ => Task.CompletedTask)(ws);
            }

            return received;
        }

        private static async Task<string?> ReceiveFullTextAsync(ClientWebSocket ws, byte[] buffer, CancellationToken ct)
        {
            using var ms = new MemoryStream();
            var result = await ws.ReceiveAsync(buffer.AsMemory(), ct);
            while (result.MessageType != WebSocketMessageType.Close && !result.EndOfMessage)
            {
                ms.Write(buffer, 0, result.Count);
                result = await ws.ReceiveAsync(buffer.AsMemory(), ct);
            }

            return FinalizeReceivedFrame[result.MessageType](ms, buffer, result.Count);
        }
    }
}
