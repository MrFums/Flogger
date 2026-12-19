using System;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SPTushonka.Common.Http;

namespace Flogger
{
    internal static class Wire
    {
        public static Task<string> Post(string path, string json, int timeoutMs = 0)
        {
            return Send(HttpMethod.Post, path, json, timeoutMs);
        }

        public static Task<string> Get(string path)
        {
            return Send(HttpMethod.Get, path, null, 0);
        }

        private static async Task<string> Send(HttpMethod method, string path, string json, int timeoutMs)
        {
            Client client = RequestHandler.HttpClient;
            using (var timeout = timeoutMs > 0 ? new CancellationTokenSource(timeoutMs) : new CancellationTokenSource())
            using (HttpRequestMessage request = client.CreateNewHttpRequest(method, path))
            {
                if (json != null)
                {
                    byte[] body = Zlib.Compress(Encoding.UTF8.GetBytes(json));
                    if (Shuffle.RequestNeedsPacking(path))
                        body = Shuffle.Pack(body);
                    request.Content = new ByteArrayContent(body);
                }

                using (HttpResponseMessage response = await client.HttpClient.SendAsync(request, timeout.Token).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                        throw new Exception("the server answered " + (int)response.StatusCode);

                    byte[] data = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    if (data != null && data.Length > 0 && Shuffle.ResponseNeedsUnpacking(path))
                        data = Shuffle.Unpack(data);
                    if (data != null && Zlib.IsCompressed(data))
                        data = Zlib.Decompress(data);
                    return data == null ? string.Empty : Encoding.UTF8.GetString(data);
                }
            }
        }
    }
}
