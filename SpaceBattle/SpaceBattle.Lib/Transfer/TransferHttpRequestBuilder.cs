using System.Text;
using System.Text.Json;

namespace SpaceBattle.Lib
{
    public static class TransferHttpRequestBuilder
    {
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
    }
}
