using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using SpaceBattle.Server;
using SpaceBattle.Server.Api;

namespace SpaceBattle.Test
{
    public sealed class ScriptedProxyAgent
    {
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
                while (!stopCondition(received))
                {
                    var msg = await ReceiveFullTextAsync(ws, buffer, ct);
                    if (msg is null)
                    {
                        break;
                    }

                    received.Add(msg);
                }

                if (ws.State == WebSocketState.Open)
                {
                    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", ct);
                }
            }
            finally
            {
                if (ws.State == WebSocketState.Open || ws.State == WebSocketState.CloseReceived)
                {
                    await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
                }
            }

            return received;
        }

        private static async Task<string?> ReceiveFullTextAsync(ClientWebSocket ws, byte[] buffer, CancellationToken ct)
        {
            using var ms = new MemoryStream();
            while (true)
            {
                var result = await ws.ReceiveAsync(buffer.AsMemory(), ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return null;
                }

                ms.Write(buffer, 0, result.Count);
                if (result.EndOfMessage)
                {
                    return Encoding.UTF8.GetString(ms.ToArray());
                }
            }
        }
    }
}
