using System.Text;

namespace SpaceBattle.Server
{
    public static class HttpJsonRequestBuilder
    {
        public static async Task HandleJsonPostAsync(
            HttpContext context,
            Func<string, (int StatusCode, string Body)> handler)
        {
            using var reader = new StreamReader(context.Request.Body, Encoding.UTF8);
            var rawBody = await reader.ReadToEndAsync(context.RequestAborted);
            var result = handler(rawBody);
            context.Response.StatusCode = result.StatusCode;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(result.Body, context.RequestAborted);
        }
    }
}
