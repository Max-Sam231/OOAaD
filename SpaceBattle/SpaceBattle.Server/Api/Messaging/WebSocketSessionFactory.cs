using System.Threading.Channels;

namespace SpaceBattle.Server.Api
{
    public sealed class WebSocketSessionFactory
    {
        private readonly ServerRuntimeContext _context;

        public WebSocketSessionFactory(ServerRuntimeContext context)
        {
            _context = context;
        }

        public (ChannelClientMessageSending Sender, WebSocketMessageLoop Loop) Create()
        {
            var channel = Channel.CreateBounded<ReadOnlyMemory<byte>>(
                new BoundedChannelOptions(_context.Options.OutboundChannelCapacity)
                {
                    SingleReader = true,
                    SingleWriter = false,
                    FullMode = BoundedChannelFullMode.DropOldest,
                });
            var sender = new ChannelClientMessageSending(channel);
            var loop = new WebSocketMessageLoop(
                _context.Router,
                _context.IsIngressPaused,
                _context.Decoder,
                sender,
                _context.Options.MaxWebSocketMessageBytes);
            return (sender, loop);
        }
    }
}
