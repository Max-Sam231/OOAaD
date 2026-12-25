using System.Net.WebSockets;

namespace SpaceBattle.Server.Api
{
    public sealed class WebSocketMessageLoop
    {
        private static readonly HashSet<WebSocketState> WritableStates =
        [
            WebSocketState.Open,
            WebSocketState.CloseReceived,
        ];

        private readonly IGameRouter _router;
        private readonly Func<bool> _isIngressPaused;
        private readonly ICommandMessageDecoding _decoder;
        private readonly ChannelClientMessageSending _sender;
        private readonly int _maxMessageBytes;
        private readonly Dictionary<MessageRoutingStatus, Action<CommandDescription>> _routingStatusActions;
        private readonly Dictionary<bool, Action<CommandDescription>> _ingressActions;
        private readonly Dictionary<WebSocketMessageType, Func<WebSocket, Task, ValueWebSocketReceiveResult, byte[], CancellationToken, Task<bool>>> _frameHandlers;
        private readonly Dictionary<bool, Func<WebSocket, Task, ValueWebSocketReceiveResult, byte[], CancellationToken, Task<bool>>> _textFrameHandlers;
        private readonly Dictionary<bool, Func<WebSocket, Task, ValueWebSocketReceiveResult, byte[], CancellationToken, Task<bool>>> _singleFrameHandlers;
        private readonly Dictionary<bool, Action<CommandDescription?, string>> _decodeActions;
        private readonly Dictionary<bool, Func<WebSocket, Task, MemoryStream, byte[], ValueWebSocketReceiveResult, CancellationToken, Task<(bool? Outcome, ValueWebSocketReceiveResult Next)>>> _fragmentOverflowActions;
        private readonly Dictionary<bool, Func<WebSocket, Task, MemoryStream, byte[], ValueWebSocketReceiveResult, CancellationToken, Task<(bool? Outcome, ValueWebSocketReceiveResult Next)>>> _fragmentEndActions;
        private readonly Dictionary<bool, Func<WebSocket, Task, ValueWebSocketReceiveResult, CancellationToken, Task<(bool? Outcome, ValueWebSocketReceiveResult Next)>>> _fragmentNextActions;
        private readonly Dictionary<bool, Func<WebSocket, ReadOnlyMemory<byte>, CancellationToken, Task<bool>>> _outboundActions;

        public WebSocketMessageLoop(
            IGameRouter router,
            Func<bool> isIngressPaused,
            ICommandMessageDecoding decoder,
            ChannelClientMessageSending sender,
            int maxMessageBytes)
        {
            ArgumentNullException.ThrowIfNull(router);
            ArgumentNullException.ThrowIfNull(isIngressPaused);
            ArgumentNullException.ThrowIfNull(decoder);
            ArgumentNullException.ThrowIfNull(sender);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxMessageBytes);

            _router = router;
            _isIngressPaused = isIngressPaused;
            _decoder = decoder;
            _sender = sender;
            _maxMessageBytes = maxMessageBytes;
            _routingStatusActions = new Dictionary<MessageRoutingStatus, Action<CommandDescription>>
            {
                [MessageRoutingStatus.Accepted] = static _ => { },
                [MessageRoutingStatus.GameNotFound] = message =>
                    _sender.TrySend(_decoder.EncodeError("game_not_found", message.GameId, "game_not_found")),
                [MessageRoutingStatus.QueueFull] = message =>
                    _sender.TrySend(_decoder.EncodeError("busy", message.GameId, "busy")),
            };
            _ingressActions = new Dictionary<bool, Action<CommandDescription>>
            {
                [true] = message =>
                    _sender.TrySend(_decoder.EncodeError("busy", message.GameId, "ingress_paused")),
                [false] = message => _routingStatusActions[_router.Route(message)](message),
            };
            _decodeActions = new Dictionary<bool, Action<CommandDescription?, string>>
            {
                [false] = (_, errorCode) =>
                    _sender.TrySend(_decoder.EncodeError(errorCode, string.Empty, errorCode)),
                [true] = (message, _) => _ingressActions[_isIngressPaused()](message!),
            };
            _fragmentNextActions = new Dictionary<bool, Func<WebSocket, Task, ValueWebSocketReceiveResult, CancellationToken, Task<(bool? Outcome, ValueWebSocketReceiveResult Next)>>>
            {
                [true] = async (socket, drainTask, next, ct) =>
                {
                    await CloseNormalAsync(socket, drainTask, ct);
                    return (false, next);
                },
                [false] = static (_, _, next, _) =>
                    Task.FromResult<(bool? Outcome, ValueWebSocketReceiveResult Next)>((null, next)),
            };
            _fragmentEndActions = new Dictionary<bool, Func<WebSocket, Task, MemoryStream, byte[], ValueWebSocketReceiveResult, CancellationToken, Task<(bool? Outcome, ValueWebSocketReceiveResult Next)>>>
            {
                [true] = (_, _, stream, _, current, _) =>
                {
                    HandlePayload(stream.GetBuffer().AsSpan(0, (int)stream.Length));
                    return Task.FromResult<(bool? Outcome, ValueWebSocketReceiveResult Next)>((true, current));
                },
                [false] = async (socket, drainTask, _, buffer, _, ct) =>
                {
                    var next = await socket.ReceiveAsync(buffer.AsMemory(), ct);
                    return await _fragmentNextActions[next.MessageType == WebSocketMessageType.Close](
                        socket,
                        drainTask,
                        next,
                        ct);
                },
            };
            _fragmentOverflowActions = new Dictionary<bool, Func<WebSocket, Task, MemoryStream, byte[], ValueWebSocketReceiveResult, CancellationToken, Task<(bool? Outcome, ValueWebSocketReceiveResult Next)>>>
            {
                [true] = async (socket, drainTask, _, _, current, ct) =>
                {
                    await CloseWithErrorAsync(
                        socket,
                        drainTask,
                        "message_too_large",
                        WebSocketCloseStatus.MessageTooBig,
                        ct);
                    return (false, current);
                },
                [false] = (socket, drainTask, stream, buffer, current, ct) =>
                {
                    stream.Write(buffer, 0, current.Count);
                    return _fragmentEndActions[current.EndOfMessage](
                        socket,
                        drainTask,
                        stream,
                        buffer,
                        current,
                        ct);
                },
            };
            _singleFrameHandlers = new Dictionary<bool, Func<WebSocket, Task, ValueWebSocketReceiveResult, byte[], CancellationToken, Task<bool>>>
            {
                [true] = async (socket, drainTask, _, _, ct) =>
                {
                    await CloseWithErrorAsync(
                        socket,
                        drainTask,
                        "message_too_large",
                        WebSocketCloseStatus.MessageTooBig,
                        ct);
                    return false;
                },
                [false] = (_, _, result, buffer, _) =>
                {
                    HandlePayload(buffer.AsSpan(0, result.Count));
                    return Task.FromResult(true);
                },
            };
            _textFrameHandlers = new Dictionary<bool, Func<WebSocket, Task, ValueWebSocketReceiveResult, byte[], CancellationToken, Task<bool>>>
            {
                [true] = (socket, drainTask, result, buffer, ct) =>
                    _singleFrameHandlers[result.Count > _maxMessageBytes](socket, drainTask, result, buffer, ct),
                [false] = ReceiveFragmentedAsync,
            };
            _frameHandlers = new Dictionary<WebSocketMessageType, Func<WebSocket, Task, ValueWebSocketReceiveResult, byte[], CancellationToken, Task<bool>>>
            {
                [WebSocketMessageType.Close] = async (socket, drainTask, _, _, ct) =>
                {
                    await CloseNormalAsync(socket, drainTask, ct);
                    return false;
                },
                [WebSocketMessageType.Binary] = async (socket, drainTask, _, _, ct) =>
                {
                    await CloseWithErrorAsync(
                        socket,
                        drainTask,
                        "unsupported_frame",
                        WebSocketCloseStatus.InvalidMessageType,
                        ct);
                    return false;
                },
                [WebSocketMessageType.Text] = (socket, drainTask, result, buffer, ct) =>
                    _textFrameHandlers[result.EndOfMessage](socket, drainTask, result, buffer, ct),
            };
            _outboundActions = new Dictionary<bool, Func<WebSocket, ReadOnlyMemory<byte>, CancellationToken, Task<bool>>>
            {
                [false] = static (_, _, _) => Task.FromResult(false),
                [true] = static async (socket, payload, ct) =>
                {
                    await socket.SendAsync(payload, WebSocketMessageType.Text, true, ct);
                    return true;
                },
            };
        }

        public async Task RunAsync(WebSocket socket, Action onDisconnected, CancellationToken ct)
        {
            ArgumentNullException.ThrowIfNull(socket);
            ArgumentNullException.ThrowIfNull(onDisconnected);

            var loopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var loopToken = loopCts.Token;
            var drainTask = DrainOutboundAsync(socket, loopToken);
            var buffer = new byte[_maxMessageBytes + 1];

            try
            {
                var shouldContinue = true;
                while (shouldContinue && !loopToken.IsCancellationRequested && socket.State == WebSocketState.Open)
                {
                    var result = await socket.ReceiveAsync(buffer.AsMemory(), loopToken);
                    shouldContinue = await _frameHandlers[result.MessageType](
                        socket,
                        drainTask,
                        result,
                        buffer,
                        loopToken);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (WebSocketException)
            {
            }
            finally
            {
                _sender.Complete();
                await drainTask;
                loopCts.Cancel();
                loopCts.Dispose();
                onDisconnected();
            }
        }

        private async Task<bool> ReceiveFragmentedAsync(
            WebSocket socket,
            Task drainTask,
            ValueWebSocketReceiveResult initialResult,
            byte[] buffer,
            CancellationToken ct)
        {
            using var stream = new MemoryStream();
            var totalBytes = 0;
            var current = initialResult;
            bool? outcome = null;

            while (outcome is null)
            {
                totalBytes += current.Count;
                (outcome, current) = await _fragmentOverflowActions[totalBytes > _maxMessageBytes](
                    socket,
                    drainTask,
                    stream,
                    buffer,
                    current,
                    ct);
            }

            return outcome.Value;
        }

        private async Task CloseNormalAsync(WebSocket socket, Task drainTask, CancellationToken ct)
        {
            _sender.Complete();
            await drainTask;
            await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, string.Empty, ct);
        }

        private async Task CloseWithErrorAsync(
            WebSocket socket,
            Task drainTask,
            string errorCode,
            WebSocketCloseStatus closeStatus,
            CancellationToken ct)
        {
            _sender.TrySend(_decoder.EncodeError(errorCode, string.Empty, errorCode));
            _sender.Complete();
            await drainTask;
            await socket.CloseOutputAsync(closeStatus, errorCode, ct);
        }

        private void HandlePayload(ReadOnlySpan<byte> payload)
        {
            var decoded = _decoder.TryDecode(payload, out var message, out var errorCode);
            _decodeActions[decoded](message, errorCode);
        }

        private async Task DrainOutboundAsync(WebSocket socket, CancellationToken ct)
        {
            try
            {
                await using var enumerator = _sender.Reader.ReadAllAsync(ct).GetAsyncEnumerator(ct);
                var shouldContinue = true;
                while (shouldContinue && await enumerator.MoveNextAsync())
                {
                    shouldContinue = await _outboundActions[WritableStates.Contains(socket.State)](
                        socket,
                        enumerator.Current,
                        ct);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (WebSocketException)
            {
            }
        }
    }
}
