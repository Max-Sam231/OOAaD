namespace SpaceBattle.Server.Transfer
{
    public sealed class HttpGameTransferTransport : IGameTransferTransport
    {
        private readonly HttpClient _httpClient;

        public HttpGameTransferTransport(HttpClient httpClient)
        {
            ArgumentNullException.ThrowIfNull(httpClient);

            _httpClient = httpClient;
        }

        public TransferResponse ImportGame(string targetBaseUrl, string gameId, string snapshotJson)
        {
            return Send(() => TransferHttpRequestBuilder.BuildImportRequest(targetBaseUrl, gameId, snapshotJson));
        }

        public TransferResponse ForwardMessage(string targetBaseUrl, CommandDescription description)
        {
            return Send(() => TransferHttpRequestBuilder.BuildForwardRequest(targetBaseUrl, description));
        }

        private TransferResponse Send(Func<HttpRequestMessage> buildRequest)
        {
            try
            {
                using var request = buildRequest();
                using var response = _httpClient.SendAsync(request).GetAwaiter().GetResult();
                return TransferHttpRequestBuilder.BuildResponse(response);
            }
            catch (TaskCanceledException exception)
            {
                return TransferHttpRequestBuilder.BuildFailure(504, exception.Message);
            }
            catch (Exception exception)
            {
                return TransferHttpRequestBuilder.BuildFailure(503, exception.Message);
            }
        }
    }
}
