using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace i16xaNe.Ninja;

public static class Utils
{
    // one client for every request: a client per request leaves a socket behind each time
    private static readonly HttpClient Client = new(new HttpClientHandler { UseCookies = false }) { Timeout = TimeSpan.FromSeconds(30) };

    public static async Task<string> DownloadFromUrl(string url, TimeSpan? timeout = null)
    {
        using var cancel = new CancellationTokenSource(timeout ?? TimeSpan.FromSeconds(30));
        return await Client.GetStringAsync(url, cancel.Token).ConfigureAwait(false);
    }
}
