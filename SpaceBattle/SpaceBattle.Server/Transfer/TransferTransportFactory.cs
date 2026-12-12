namespace SpaceBattle.Server.Transfer
{
    public static class TransferTransportFactory
    {
        public static IGameTransferTransport CreateDefault(TimeSpan timeout)
        {
            return Create(new SocketsHttpHandler(), timeout);
        }

        public static IGameTransferTransport Create(HttpMessageHandler handler, TimeSpan timeout)
        {
            ArgumentNullException.ThrowIfNull(handler);
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);

            var client = new HttpClient(handler)
            {
                Timeout = timeout,
            };
            return new HttpGameTransferTransport(client);
        }
    }
}
