using System;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SPT.Common.Http;
using SPT.Common.Utils;

namespace Flogger
{
    // Requests over SPT's own connection: the game's one stops working after about 1,600 in a session.
    internal static class Wire
    {
        public static async Task<string> Post(string path, string json, int timeoutMs = 0)
        {
            Client client = RequestHandler.HttpClient;
            using (var timeout = timeoutMs > 0 ? new CancellationTokenSource(timeoutMs) : new CancellationTokenSource())
            using (HttpRequestMessage request = client.CreateNewHttpRequest(HttpMethod.Post, path))
            {
                // the game's own routes take it compressed, Better Flea's takes plain JSON
                if (path.StartsWith("/client/", StringComparison.Ordinal))
                    request.Content = new ByteArrayContent(Zlib.Compress(Encoding.UTF8.GetBytes(json), ZlibCompression.Maximum));
                else
                    request.Content = new StringContent(json, Encoding.UTF8, "application/json");

                using (HttpResponseMessage response = await client.HttpClient.SendAsync(request, timeout.Token))
                {
                    if (!response.IsSuccessStatusCode)
                        throw new Exception("the server answered " + (int)response.StatusCode);

                    byte[] data = await response.Content.ReadAsByteArrayAsync();
                    if (Zlib.IsCompressed(data))
                        data = Zlib.Decompress(data);
                    return Encoding.UTF8.GetString(data);
                }
            }
        }
    }
}
