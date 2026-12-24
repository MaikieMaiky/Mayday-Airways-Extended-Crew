using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;

namespace ExtendedCrew.Update
{
    internal static class Install
    {
        internal const string Helper = "ExtendedCrew.Updater.exe";
        internal const string Plugin = "MaydayMods/ExtendedCrew.dll";
        internal const string Cache = "ExtendedCrew-Update";
        internal static readonly string[] Shared = { "MaydayModLoader.dll", "doorstop_config.ini", ".doorstop_version", "winhttp.dll" };

        internal static void NoLinks(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("linked file");
        }

        internal static string GameHash(string game) =>
            Feed.Hash(File.ReadAllBytes(Path.Combine(game,"MaydayAirways_Data/Managed/Assembly-CSharp.dll")));

        internal static string CreateCache(string game)
        {
            string dir = Directory.CreateDirectory(Path.Combine(game, Cache)).FullName;
            NoLinks(dir);
            return dir;
        }

        internal static Dictionary<string, byte[]> Inspect(byte[] bytes, Manifest.Asset asset)
        {
            if (bytes.LongLength != asset.bytes || Feed.Hash(bytes) != asset.sha256)
                throw new InvalidDataException("package hash");
            var required = new HashSet<string>(Shared.Concat(new[] { Helper, Plugin }), StringComparer.Ordinal);
            var result = new Dictionary<string,byte[]>();
            using (var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
            {
                if (zip.Entries.Count > 64) throw new InvalidDataException("entry count");
                foreach (var entry in zip.Entries)
                {
                    // Only known payload files are read. ZIP names are never output paths.
                    if (!entry.FullName.StartsWith("payload/", StringComparison.OrdinalIgnoreCase)) continue;
                    string name = entry.FullName.Substring(8);
                    if (!required.Remove(name) || entry.Length < 1 || entry.Length > 4 * 1024 * 1024)
                        throw new InvalidDataException("unexpected payload");
                    byte[] data = new byte[(int)entry.Length];
                    using (var reader = new BinaryReader(entry.Open()))
                    {
                        int total = 0;
                        while (total < data.Length)
                        {
                            int n = reader.Read(data, total, data.Length - total);
                            if (n == 0) throw new InvalidDataException("short entry");
                            total += n;
                        }
                        if (reader.BaseStream.ReadByte() != -1) throw new InvalidDataException("long entry");
                    }
                    result.Add(name,data);
                }
            }
            if (required.Count != 0) throw new InvalidDataException("missing payload");
            return result;
        }

        internal static void CheckShared(string game, Dictionary<string,byte[]> payload)
        {
            NoLinks(Path.Combine(game,"MaydayMods"));
            if (File.Exists(Path.Combine(game,"MaydayMods/MorePlayer.dll")) ||
                File.Exists(Path.Combine(game,"MaydayMods/MaydayUnlock.dll")))
                throw new NotSupportedException("conflicting plugin");
            foreach (var file in Shared)
            {
                string path = Path.Combine(game, file);
                NoLinks(path);
                if (!File.ReadAllBytes(path).SequenceEqual(payload[file]))
                    throw new NotSupportedException("loader changed");
            }
        }

        internal static void Apply(string game, Manifest m, Dictionary<string,byte[]> payload, Func<bool> running)
        {
            CheckShared(game, payload);
            if (!Feed.Compatible(m, GameHash(game))) throw new NotSupportedException("game changed");
            var dir = Directory.CreateDirectory(Path.Combine(CreateCache(game), Guid.NewGuid().ToString("N"))).FullName;
            NoLinks(dir);
            var changes = new List<(string next,string target,string backup)>();
            foreach (var file in new[] {Helper, Plugin})
            {
                string target = Path.Combine(game,file);
                NoLinks(target);
                string next = Path.Combine(dir, Path.GetFileName(file));
                File.WriteAllBytes(next, payload[file]);
                var src = AssemblyName.GetAssemblyName(next);
                var old = AssemblyName.GetAssemblyName(target);
                if (src.Name != Path.GetFileNameWithoutExtension(file) || old.Name != src.Name ||
                    old.Version.ToString(3) != Feed.Current.ToString() || src.Version.ToString(3) != m.version)
                    throw new InvalidDataException("assembly identity");
                changes.Add((next,target,next + ".previous"));
            }
            string uninstaller = Path.Combine(game,Maintenance.Uninstaller);
            if (File.Exists(uninstaller))
            {
                if (!Maintenance.Matches(uninstaller,File.ReadAllBytes(Path.Combine(game,Helper))))
                    throw new NotSupportedException("uninstaller modified");
                var next = Path.Combine(dir, Maintenance.Uninstaller);
                File.WriteAllBytes(next,payload[Helper]);
                changes.Add((next,uninstaller,next + ".previous"));
            }
            Swap(changes,running, () => {
                if (File.Exists(uninstaller)) Maintenance.Register(game,m.version);
            });
        }

        internal static void Swap(List<(string next,string target,string backup)> files, Func<bool> running, Action finish = null)
        {
            int moved = 0;
            try
            {
                foreach (var f in files)
                {
                    if (running()) throw new IOException("game reopened");
                    var intended = Feed.Hash(File.ReadAllBytes(f.next));
                    File.Replace(f.next, f.target, f.backup);
                    moved++;
                    if (Feed.Hash(File.ReadAllBytes(f.target)) != intended) throw new IOException("readback");
                }
                finish?.Invoke();
            }
            catch (Exception original)
            {
                Exception rollback = null;
                for (int i = moved - 1; i >= 0; i--)
                {
                    var f = files[i];
                    try { File.Replace(f.backup, f.target, null); }
                    catch (Exception ex) { rollback = ex; }
                }
                if (rollback != null) throw new AggregateException("manual recovery required",original,rollback);
                throw;
            }
        }
    }
}
