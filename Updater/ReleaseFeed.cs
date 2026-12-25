using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Xml.Linq;

namespace ExtendedCrew.Update
{
    internal sealed class RateLimitedException : Exception
    {
        internal readonly long RetryAt;
        internal RateLimitedException(long retryAt) => RetryAt = retryAt;
    }

    internal sealed class Release
    {
        public string tag_name { get; set; }
        public bool draft { get; set; }
        public bool prerelease { get; set; }
        public Attachment[] assets { get; set; }

        internal sealed class Attachment
        {
            public string name { get; set; }
            public string state { get; set; }
            public long size { get; set; }
            public string digest { get; set; }
        }

        internal void CheckAsset(string name, long size, string sha256)
        {
            var matches = assets?.Where(a => a != null && a.name == name).ToArray();
            if (matches == null || matches.Length != 1 || matches[0].state != "uploaded" ||
                matches[0].size != size || matches[0].digest != "sha256:" + sha256)
                throw new InvalidDataException("release asset mismatch");
        }
    }

    internal sealed class Manifest
    {
        public int schemaVersion { get; set; }
        public string product { get; set; }
        public string platform { get; set; }
        public string tag { get; set; }
        public string version { get; set; }
        public string channel { get; set; }
        public string notes { get; set; }
        public Game game { get; set; }
        public Asset asset { get; set; }
        public sealed class Game
        {
            public int appId { get; set; }
            public string version { get; set; }
            public int steamBuild { get; set; }
            public string assemblySha256 { get; set; }
        }
        public sealed class Asset
        {
            public string name { get; set; }
            public long bytes { get; set; }
            public string sha256 { get; set; }
        }
    }

    internal static class Feed
    {
        internal const string Repo = "MaikieMaiky/Mayday-Airways-Extended-Crew";
        internal const int Limit = 16 * 1024 * 1024;
        // Each check/worker is a fresh process. Finish network I/O before the UI's 120 s deadline.
        private static readonly Stopwatch NetworkTime = Stopwatch.StartNew();
        internal static long RetryTime(long now, double? delaySeconds, long reset)
        {
            double seconds = delaySeconds ?? (reset > now ? reset - now : 600);
            return now + (long)Math.Ceiling(Math.Max(1, Math.Min(seconds, 86400)));
        }
        internal static readonly Version Current = Version.Parse(Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
        internal static readonly XElement Target = XDocument.Parse(Resource("Release.props")).Root.Element("PropertyGroup");
        internal static readonly string Site = "https://" + Target.Element("PagesHost").Value + "/updates/";
        internal static readonly Regex HashFormat = new Regex(@"\A[0-9a-f]{64}\z");
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 1024 * 1024, RecursionLimit = 24 };

        private static string Resource(string name)
        {
            using (var reader = new StreamReader(typeof(Feed).Assembly.GetManifestResourceStream(name)))
                return reader.ReadToEnd();
        }

        internal static string Hash(byte[] data)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
        }

        internal static Version ParseTag(string tag)
        {
            if (tag == null || !tag.StartsWith("v", StringComparison.Ordinal) ||
                !Version.TryParse(tag.Substring(1), out Version v) || v.Build < 0 || v.Revision >= 0 ||
                "v" + v != tag) return null;
            return v;
        }

        internal static Release[] Candidates(byte[] json, bool preview)
        {
            return (Decode<Release[]>(json) ?? throw new InvalidDataException("GitHub releases"))
                .Where(r => r != null && !r.draft && (preview || !r.prerelease) &&
                    r.tag_name != "v3.0.0" && ParseTag(r.tag_name) > Current)
                .OrderByDescending(r => ParseTag(r.tag_name)).ThenBy(r => r.prerelease).ToArray();
        }

        internal static Manifest Verify(byte[] bytes, Release release)
        {
            release.CheckAsset("update.json", bytes.LongLength, Hash(bytes));
            var m = Decode<Manifest>(bytes);
            Validate(m);
            if (m.tag != release.tag_name || m.channel != (release.prerelease ? "preview" : "stable") ||
                !(ParseTag(m.tag) > Current)) throw new InvalidDataException("release metadata");
            release.CheckAsset(m.asset.name, m.asset.bytes, m.asset.sha256);
            return m;
        }

        private static T Decode<T>(byte[] bytes)
        {
            try { return Json.Deserialize<T>(new UTF8Encoding(false,true).GetString(bytes)); }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException || e is FormatException || e is OverflowException)
            { throw new InvalidDataException("invalid JSON", e); }
        }

        private static void Validate(Manifest m)
        {
            if (m == null || m.schemaVersion != 1 || m.product != "ExtendedCrew" || m.platform != "win-x64" ||
                m.tag != "v" + m.version || ParseTag(m.tag) == null || m.tag == "v3.0.0" ||
                (m.channel != "preview" && m.channel != "stable") ||
                m.game == null || m.game.appId != 5460910 || !HashFormat.IsMatch(m.game.assemblySha256 ?? "") ||
                m.asset == null || m.asset.name != "ExtendedCrew-" + m.version + "-win-x64.zip" ||
                !HashFormat.IsMatch(m.asset.sha256 ?? "") || m.asset.bytes <= 0 || m.asset.bytes > Limit)
                throw new InvalidDataException("manifest");
        }

        internal sealed class Index
        {
            public int schemaVersion { get; set; }
            public string product { get; set; }
            public string channel { get; set; }
            public Manifest[] releases { get; set; }
        }

        internal static Manifest SelectSite(byte[] bytes, bool preview, string actual, string expected, out bool incompatible)
        {
            incompatible = false;
            var index = Decode<Index>(bytes);
            if (index == null || index.schemaVersion != 1 || index.product != "ExtendedCrew" ||
                index.channel != (preview ? "preview" : "stable") || index.releases == null || index.releases.Length > 30)
                throw new InvalidDataException("site channel");
            foreach (var item in index.releases)
            {
                Validate(item);
                if (!preview && item.channel != "stable") throw new InvalidDataException("preview in stable feed");
            }
            if (index.releases.Select(m => m.tag).Distinct().Count() != index.releases.Length)
                throw new InvalidDataException("duplicate release");
            foreach (var item in index.releases.OrderByDescending(m => ParseTag(m.tag)))
            {
                if (ParseTag(item.tag) <= Current) continue;
                if (!Compatible(item, actual)) { incompatible = true; continue; }
                if (expected != null && expected != item.asset.sha256) throw new InvalidDataException("changed release");
                return item;
            }
            return null;
        }

        internal static bool Compatible(Manifest m, string actual) =>
            m.game.version == Target.Element("SupportedGameVersion").Value &&
            m.game.steamBuild.ToString() == Target.Element("SteamBuild").Value &&
            m.game.assemblySha256 == actual && actual == Target.Element("GameAssemblySha256").Value.ToLowerInvariant();

        // Reject redirects to arbitrary origins, including HTTPS -> HTTP. No tokens or cookies.
        private static readonly HttpClient Client = new HttpClient(new HttpClientHandler {
            AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false
        }) { Timeout = TimeSpan.FromSeconds(25), MaxResponseContentBufferSize = Limit };

        internal static byte[] Read(string url, int max)
        {
            var uri = new Uri(url);
            bool site = url.StartsWith(Site, StringComparison.Ordinal);
            for (int i = 0; i < 4; i++)
            {
                if (uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
                    (site ? i != 0 : (uri.Host != "api.github.com" && uri.Host != "github.com" &&
                     uri.Host != "release-assets.githubusercontent.com" && uri.Host != "objects.githubusercontent.com")))
                    throw new InvalidDataException("redirect");
                int remainingMs = 95000 - (int)NetworkTime.ElapsedMilliseconds;
                if (remainingMs <= 0) throw new OperationCanceledException("update timeout");
                int budget = site ? (max == Limit ? 20000 : 9000) : 25000;
                using (var timeout = new CancellationTokenSource(Math.Min(remainingMs,budget)))
                using (var request = new HttpRequestMessage(HttpMethod.Get, uri))
                {
                    request.Headers.UserAgent.ParseAdd("ExtendedCrew/" + Current);
                    using (var response = Client.SendAsync(request,timeout.Token).GetAwaiter().GetResult())
                    {
                        if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400 && response.Headers.Location != null)
                        {
                            uri = new Uri(uri, response.Headers.Location);
                            continue;
                        }
                        if ((int)response.StatusCode == 429 || (int)response.StatusCode == 403 &&
                            (response.Headers.RetryAfter != null ||
                             response.Headers.TryGetValues("X-RateLimit-Remaining",out var remaining) && remaining.Contains("0")))
                        {
                            var now = DateTimeOffset.UtcNow;
                            var retry = response.Headers.RetryAfter;
                            long reset = 0;
                            if (response.Headers.TryGetValues("X-RateLimit-Reset",out var values))
                                long.TryParse(values.FirstOrDefault(),out reset);
                            throw new RateLimitedException(RetryTime(now.ToUnixTimeSeconds(),
                                (retry?.Delta ?? (retry?.Date - now))?.TotalSeconds, reset));
                        }
                        response.EnsureSuccessStatusCode();
                        if (site && response.Content.Headers.ContentType?.MediaType == "text/html")
                            throw new HttpRequestException("site unavailable");
                        var content = response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                        if (content.Length > max) throw new InvalidDataException("oversize");
                        return content;
                    }
                }
            }
            throw new InvalidDataException("redirect limit");
        }

        internal static string AssetUrl(string tag, string file) =>
            "https://github.com/" + Repo + "/releases/download/" + tag + "/" + file;

        internal static Manifest Find(bool preview, string actual, string expected, out bool incompatible)
        {
            incompatible = false;
            var releases = Read("https://api.github.com/repos/" + Repo + "/releases?per_page=30", 1024 * 1024);
            foreach (var release in Candidates(releases, preview).Take(5))
            {
                var tag = release.tag_name;
                var m = Verify(Read(AssetUrl(tag,"update.json"), 64 * 1024), release);
                if (!Compatible(m, actual)) { incompatible = true; continue; }
                if (expected != null && m.asset.sha256 != expected) throw new InvalidDataException("changed release");
                return m;
            }
            return null;
        }
    }
}
