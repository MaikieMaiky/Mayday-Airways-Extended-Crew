using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ExtendedCrew.Update
{
    internal static class Program
    {
        private static string game, token, cache;

        [STAThread]
        private static int Main(string[] args)
        {
            var special = RemovalWindow.Dispatch(args);
            if (special.HasValue) return special.Value;
            if (args.Length < 3 || !Guid.TryParseExact(args[1],"N",out _) ||
                (args[2] != "preview" && args[2] != "stable")) return 2;
            bool install = args[0] == "install" || args[0] == "worker";
            if (install ? args.Length != 4 || !Feed.HashFormat.IsMatch(args[3]) :
                          (args[0] != "check" && args[0] != "auto") || args.Length != 3) return 2;
            token = args[1];
            try
            {
                var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
                bool worker = args[0] == "worker";
                if (worker && dir.Name != Install.Cache) return 2;
                game = (worker ? dir.Parent : dir).FullName;
                if (!File.Exists(Path.Combine(game,"MaydayAirways.exe"))) return 2;
                cache = Install.CreateCache(game);
                if (Maintenance.Running("ExtendedCrew.Uninstall")) { State("busy"); return 1; }
                // Registration, setup and removal share the normalized game directory lock.
                if (args[0] == "install")
                {
                    // Run outside the two files that will be replaced after game exit.
                    var runner = Path.Combine(cache,"ExtendedCrew.UpdateWorker.exe");
                    if (File.Exists(runner)) { Install.NoLinks(runner); File.Delete(runner); }
                    File.Copy(Path.Combine(game,Install.Helper),runner,false);
                    using (Process.Start(new ProcessStartInfo(runner,"worker " + string.Join(" ",args.Skip(1)))
                        { UseShellExecute = false, CreateNoWindow = true })) { }
                    return 0;
                }
                using (var mutex = new Mutex(false, @"Local\ExtendedCrew-" + Maintenance.Id(game)))
                {
                    try { if (!mutex.WaitOne(0)) { State("busy"); return 1; } }
                    catch (AbandonedMutexException) { }
                    try { return Run(args[2] == "preview",worker ? args[3] : null,args[0] == "auto"); }
                    catch (RateLimitedException limited)
                    {
                        SaveTime("retry", limited.RetryAt);
                        return Limited(limited.RetryAt);
                    }
                    finally { mutex.ReleaseMutex(); }
                }
            }
            catch (Exception e)
            {
                string status = e is RateLimitedException ? "limited" : e is NotSupportedException ? "manual" :
                    e is InvalidDataException ? "invalid" :
                    e is HttpRequestException || e is OperationCanceledException ? "offline" :
                    e is AggregateException ? "recovery" : "failed";
                try { State(status); } catch { }
                return 1;
            }
        }

        private static int Limited(long timestamp)
        {
            State("limited", retry: DateTimeOffset.FromUnixTimeSeconds(timestamp).LocalDateTime.ToString("MM-dd HH:mm:ss"));
            return 1;
        }

        private static long LoadTime(string key, long now, int maximum)
        {
            var path = Path.Combine(cache, key + ".txt");
            if (!File.Exists(path)) return 0;
            Install.NoLinks(path);
            return new FileInfo(path).Length <= 24 && long.TryParse(File.ReadAllText(path),out var stamp)
                && stamp > now && stamp <= now + maximum ? stamp : 0;
        }

        private static void SaveTime(string key, long stamp)
        {
            var path = Path.Combine(cache, key + ".txt");
            var temp = Path.Combine(cache, Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(temp, stamp.ToString());
            if (File.Exists(path)) { Install.NoLinks(path); File.Replace(temp, path, null); }
            else File.Move(temp, path);
        }

        // Retry timestamps are per origin. In particular, a 0.3.3 GitHub cooldown
        // must not suppress the first request to Pages after migration.
        private static Manifest Resolve(bool preview, string actual, string expected, out bool incompatible, out byte[] zip)
        {
            zip = null;
            incompatible = false;
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long siteRetry = LoadTime("site-retry",now,86400);
            if (siteRetry == 0)
            {
                try
                {
                    var index = Feed.Read(Feed.Site + (preview ? "preview.json" : "stable.json"), 65536);
                    var item = Feed.SelectSite(index,preview,actual,expected,out incompatible);
                    if (item != null && expected != null)
                        zip = Feed.Read(Feed.Site + item.version + "/" + item.asset.name, Feed.Limit);
                    if (item != null || expected == null) return item;
                    // A check over GitHub may have seen a release before the site deployment.
                }
                catch (RateLimitedException limited)
                {
                    SaveTime("site-retry",limited.RetryAt);
                }
                catch (Exception e) when (e is HttpRequestException || e is OperationCanceledException)
                {
                    // Only transport failures permit another origin. Validation failures stop here.
                }
            }
            long githubRetry = LoadTime("retry",DateTimeOffset.UtcNow.ToUnixTimeSeconds(),86400);
            if (githubRetry > 0) throw new RateLimitedException(githubRetry);
            var backup = Feed.Find(preview,actual,expected,out incompatible);
            if (backup != null && expected != null)
                zip = Feed.Read(Feed.AssetUrl(backup.tag,backup.asset.name), Feed.Limit);
            return backup;
        }

        private static int Run(bool preview, string expected, bool automatic)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            string key = (preview ? "preview-" : "stable-") + Feed.Current;
            if (automatic && LoadTime(key, now, 21600) > 0) { State("recent"); return 0; }
            var m = Resolve(preview, Install.GameHash(game), expected, out bool incompatible, out var zip);
            // Only suppress redundant startup checks. A manual request still fetches the feed.
            if (m == null && !incompatible && expected == null) SaveTime(key, now + 21600);
            else if (File.Exists(Path.Combine(cache, key + ".txt"))) SaveTime(key, 0);
            if (m == null) { State(incompatible ? "manual" : expected == null ? "current" : "changed"); return 0; }
            if (expected == null) { State("available",m); return 0; }
            var payload = Install.Inspect(zip,m.asset);
            Install.CheckShared(game,payload);
            string lease = Path.Combine(cache, "worker.lock");
            if (File.Exists(lease)) Install.NoLinks(lease);
            using (File.Open(lease, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                State("waiting",m);
                var timer = Stopwatch.StartNew();
                while (Running())
                {
                    if (timer.Elapsed.TotalHours > 12) { State("expired"); return 1; }
                    Thread.Sleep(1500);
                }
                Install.Apply(game,m,payload,Running);
                State("installed",m);
            }
            return 0;
        }

        private static bool Running()
        {
            var processes = Process.GetProcessesByName("MaydayAirways");
            foreach (var p in processes) p.Dispose();
            return processes.Length != 0;
        }

        private static void State(string status, Manifest m = null, string retry = null)
        {
            var note = Regex.Replace(m?.notes ?? "", @"[\p{C}<>]+", " ").Trim();
            if (note.Length > 150) note = note.Substring(0,147) + "...";
            var temp = Path.Combine(cache, Guid.NewGuid().ToString("N") + ".tmp");
            var final = Path.Combine(cache,"status.txt");
            File.WriteAllLines(temp, new[] { token, status, m?.version ?? "", m?.asset.sha256 ?? "", retry ?? note }, new UTF8Encoding(false));
            if (File.Exists(final)) { Install.NoLinks(final); File.Replace(temp,final,null); }
            else File.Move(temp,final);
        }
    }
}
