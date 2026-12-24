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

        private static int Main(string[] args)
        {
            if (args.Length < 3 || !Guid.TryParseExact(args[1],"N",out _) ||
                (args[2] != "preview" && args[2] != "stable")) return 2;
            bool install = args[0] == "install" || args[0] == "worker";
            if (install ? args.Length != 4 || !Feed.HashFormat.IsMatch(args[3]) :
                          args[0] != "check" || args.Length != 3) return 2;
            token = args[1];
            try
            {
                var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
                bool worker = args[0] == "worker";
                if (worker && dir.Name != Install.Cache) return 2;
                game = (worker ? dir.Parent : dir).FullName;
                if (!File.Exists(Path.Combine(game,"MaydayAirways.exe"))) return 2;
                cache = Install.CreateCache(game);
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
                using (var mutex = new Mutex(false, @"Local\ExtendedCrew-" + Feed.Hash(Encoding.UTF8.GetBytes(game.ToUpperInvariant()))))
                {
                    try { if (!mutex.WaitOne(0)) { State("busy"); return 1; } }
                    catch (AbandonedMutexException) { }
                    try { return Run(args[2] == "preview",worker ? args[3] : null); }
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

        private static int Run(bool preview, string expected)
        {
            var m = Feed.Find(preview, Install.GameHash(game), expected, out bool incompatible);
            if (m == null) { State(incompatible ? "manual" : expected == null ? "current" : "changed"); return 0; }
            if (expected == null) { State("available",m); return 0; }
            var zip = Feed.Read(Feed.AssetUrl(m.tag, m.asset.name), Feed.Limit);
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

        private static void State(string status, Manifest m = null)
        {
            var note = Regex.Replace(m?.notes ?? "", @"[\p{C}<>]+", " ").Trim();
            if (note.Length > 150) note = note.Substring(0,147) + "...";
            var temp = Path.Combine(cache, Guid.NewGuid().ToString("N") + ".tmp");
            var final = Path.Combine(cache,"status.txt");
            File.WriteAllLines(temp, new[] { token, status, m?.version ?? "", m?.asset.sha256 ?? "", note }, new UTF8Encoding(false));
            if (File.Exists(final)) { Install.NoLinks(final); File.Replace(temp,final,null); }
            else File.Move(temp,final);
        }
    }
}
