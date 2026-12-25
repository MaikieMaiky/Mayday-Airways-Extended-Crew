using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace ExtendedCrew.Update
{
    // This type exists only in this test project. The shipped updater has no local feed option.
    internal sealed class HttpClient : System.Net.Http.HttpClient
    {
        public HttpClient(HttpMessageHandler unused) : base(new OfflineHandler()) => unused.Dispose();

        private sealed class OfflineHandler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var root = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
                if (root.Name == Install.Cache) root = root.Parent;
                if (!File.Exists(Path.Combine(root.FullName, "ExtendedCrew.test-only")))
                    throw new InvalidOperationException("Test copy only");
                var uri = request.RequestUri;
                var feed = Path.Combine(root.FullName, "OfflineFeed");
                string name = Path.GetFileName(uri.AbsolutePath);
                var response = new HttpResponseMessage(HttpStatusCode.OK);
                if (uri.AbsoluteUri.StartsWith(Feed.Site, StringComparison.Ordinal))
                {
                    File.AppendAllText(Path.Combine(feed,"site-requests.txt"),uri.AbsolutePath + Environment.NewLine);
                    if (File.Exists(Path.Combine(feed,"site-limited")))
                    {
                        response.StatusCode = (HttpStatusCode)429;
                        response.Headers.Add("Retry-After","120");
                        response.Content = new ByteArrayContent(new byte[0]);
                        return Task.FromResult(response);
                    }
                    if (name.EndsWith(".zip"))
                    {
                        if (File.Exists(Path.Combine(feed,"zip-offline"))) throw new HttpRequestException("download unavailable");
                        if (uri.AbsolutePath != "/updates/" + name.Split('-')[1] + "/" + name) throw new InvalidOperationException("ZIP URL");
                    }
                    else if (uri.AbsolutePath != "/updates/stable.json" && uri.AbsolutePath != "/updates/preview.json")
                        throw new InvalidOperationException("channel URL");
                    if (!File.Exists(Path.Combine(feed,name))) throw new HttpRequestException("site unavailable");
                }
                else if (uri.AbsoluteUri == "https://api.github.com/repos/" + Feed.Repo + "/releases?per_page=30")
                {
                    name = "releases.json";
                    File.AppendAllText(Path.Combine(feed,"requests.txt"),"+");
                    if (File.Exists(Path.Combine(feed,"limited")))
                    {
                        response.StatusCode = (HttpStatusCode)429;
                        response.Headers.Add("Retry-After","120");
                    }
                    if (File.Exists(Path.Combine(feed,"exhausted")))
                    {
                        response.StatusCode = HttpStatusCode.Forbidden;
                        response.Headers.Add("X-RateLimit-Remaining","0");
                        response.Headers.Add("X-RateLimit-Reset", (DateTimeOffset.UtcNow.ToUnixTimeSeconds()+300).ToString());
                    }
                }
                else if (uri.Host == "github.com" && uri.AbsolutePath.StartsWith("/" + Feed.Repo + "/releases/download/v"))
                {
                    response.StatusCode = HttpStatusCode.Found;
                    string host = File.Exists(Path.Combine(feed,"bad-redirect")) ? "example.invalid" : "release-assets.githubusercontent.com";
                    response.Headers.Location = new Uri("https://" + host + "/" + name);
                    return Task.FromResult(response);
                }
                else if (uri.Host != "release-assets.githubusercontent.com") throw new InvalidOperationException("Unexpected URL");
                response.Content = new ByteArrayContent(File.ReadAllBytes(Path.Combine(feed, name)));
                return Task.FromResult(response);
            }
        }
    }
}
