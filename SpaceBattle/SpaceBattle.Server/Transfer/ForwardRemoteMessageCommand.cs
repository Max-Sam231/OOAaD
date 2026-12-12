using App;

namespace SpaceBattle.Server.Transfer
{
    public sealed class ForwardRemoteMessageCommand : ICommand
    {
        private readonly IGameTransferTransport _transport;
        private readonly string _targetBaseUrl;
        private readonly CommandDescription _description;

        public ForwardRemoteMessageCommand(
            IGameTransferTransport transport,
            string targetBaseUrl,
            CommandDescription description)
        {
            ArgumentNullException.ThrowIfNull(transport);
            ArgumentException.ThrowIfNullOrWhiteSpace(targetBaseUrl);
            ArgumentNullException.ThrowIfNull(description);

            _transport = transport;
            _targetBaseUrl = targetBaseUrl;
            _description = description;
        }

        public void Execute()
        {
            var response = _transport.ForwardMessage(_targetBaseUrl, _description);
            if (!response.IsSuccess)
            {
                var exception = new InvalidOperationException(
                    $"Remote message forward failed with status {response.StatusCode}: {response.Error}");
                Ioc.Resolve<ICommand>("Exception.Handle", this, exception).Execute();
            }
        }
    }
}
