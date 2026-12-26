using System.Net.WebSockets;

namespace SpaceBattle.Server.Api
{
    public sealed class WebSocketMessageLoop
    {
        private readonly IWebSocketSessionState _sessionState;
        private readonly ICommandMessageDecoding _decoder;
        private readonly ChannelClientMessageSending _sender;
        private readonly int _maxMessageBytes;

        public WebSocketMessageLoop(
            IWebSocketSessionState sessionState,
            ICommandMessageDecoding decoder,
            ChannelClientMessageSending sender,
            int maxMessageBytes)
        {
            ArgumentNullException.ThrowIfNull(sessionState);
            ArgumentNullException.ThrowIfNull(decoder);
            ArgumentNullException.ThrowIfNull(sender);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxMessageBytes);

            _sessionState = sessionState;
            _decoder = decoder;
            _sender = sender;
            _maxMessageBytes = maxMessageBytes;
        }

        public WebSocketMessageLoop(
            IGameRouter router,
            Func<bool> isIngressPaused,
            ICommandMessageDecoding decoder,
            ChannelClientMessageSending sender,
            int maxMessageBytes)
            : this(
                WebSocketSessionFactory.CreatePlayerState(router, isIngressPaused, decoder, sender, null, null),
                decoder,
                sender,
                maxMessageBytes)
        {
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
                while (!loopToken.IsCancellationRequested && socket.State == WebSocketState.Open)
                {
                    var result = await socket.ReceiveAsync(buffer.AsMemory(), loopToken);

                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        _sender.Complete();
                        await drainTask;
                        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, string.Empty, loopToken);
                        break;
                    }

                    if (result.MessageType != WebSocketMessageType.Text)
                    {
                        await CloseWithErrorAsync(
                            socket,
                            drainTask,
                            "unsupported_frame",
                            WebSocketCloseStatus.InvalidMessageType,
                            loopToken);
                        break;
                    }

                    if (result.EndOfMessage)
                    {
                        if (result.Count > _maxMessageBytes)
                        {
                            await CloseWithErrorAsync(
                                socket,
                                drainTask,
                                "message_too_large",
                                WebSocketCloseStatus.MessageTooBig,
                                loopToken);
                            break;
                        }

                        HandlePayload(buffer.AsSpan(0, result.Count));
                        continue;
                    }

                    var stream = new MemoryStream();
                    try
                    {
                        var totalBytes = 0;
                        var aborted = false;
                        var current = result;

                        while (true)
                        {
                            totalBytes += current.Count;
                            if (totalBytes > _maxMessageBytes)
                            {
                                await CloseWithErrorAsync(
                                    socket,
                                    drainTask,
                                    "message_too_large",
                                    WebSocketCloseStatus.MessageTooBig,
                                    loopToken);
                                aborted = true;
                                break;
                            }

                            stream.Write(buffer, 0, current.Count);

                            if (current.EndOfMessage)
                            {
                                break;
                            }

                            current = await socket.ReceiveAsync(buffer.AsMemory(), loopToken);
                            if (current.MessageType == WebSocketMessageType.Close)
                            {
                                _sender.Complete();
                                await drainTask;
                                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, string.Empty, loopToken);
                                aborted = true;
                                break;
                            }
                        }

                        if (aborted)
                        {
                            break;
                        }

                        HandlePayload(stream.GetBuffer().AsSpan(0, (int)stream.Length));
                    }
                    finally
                    {
                        stream.Dispose();
                    }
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
            _sessionState.HandleMessage(payload);
        }

        private async Task DrainOutboundAsync(WebSocket socket, CancellationToken ct)
        {
            try
            {
                await foreach (var payload in _sender.Reader.ReadAllAsync(ct))
                {
                    if (socket.State != WebSocketState.Open && socket.State != WebSocketState.CloseReceived)
                    {
                        break;
                    }

                    await socket.SendAsync(payload, WebSocketMessageType.Text, true, ct);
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
