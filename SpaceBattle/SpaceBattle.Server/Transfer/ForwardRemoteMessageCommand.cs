using App;

namespace SpaceBattle.Server
{
    public sealed class ForwardRemoteMessageCommand : ICommand
    {
        private static readonly Dictionary<bool, Action<ICommand, TransferResponse>> ResponseHandlers =
            new Dictionary<bool, Action<ICommand, TransferResponse>>
            {
                [true] = static (_, _) => { },
                [false] = static (command, response) =>
                {
                    var exception = new InvalidOperationException(
                        $"Remote message forward failed with status {response.StatusCode}: {response.Error}");
                    Ioc.Resolve<ICommand>("Exception.Handle", command, exception).Execute();
                },
            };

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
            ResponseHandlers[response.IsSuccess](this, response);
        }
    }
}
