using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Win32;

namespace ExtendedCrew.Setup
{
    internal static class Package
    {
        internal const string Plugin = @"MaydayMods\ExtendedCrew.dll";
        internal static readonly string[] Files = { Plugin, "ExtendedCrew.Updater.exe", ".doorstop_version",
            "doorstop_config.ini", "MaydayModLoader.dll", "winhttp.dll" };
        private static readonly XElement Info = XElement.Parse(System.Text.Encoding.UTF8.GetString(Bytes("Release.props")).TrimStart('\uFEFF')).Element("PropertyGroup");
        internal static string Version => (string)Info.Element("Version");
        internal static string Build => (string)Info.Element("SteamBuild");
        internal static byte[] Bytes(string file)
        {
            using (var s = typeof(Package).Assembly.GetManifestResourceStream(Path.GetFileName(file)))
            using (var ms = new MemoryStream()) { s.CopyTo(ms); return ms.ToArray(); }
        }
        private static string Hash(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        }
        internal static string Detect(string steam)
        {
            if (string.IsNullOrEmpty(steam)) return "";
            var roots = new List<string> { steam };
            var libraries = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
            if (File.Exists(libraries))
                foreach (string line in File.ReadLines(libraries))
                {
                    var match = Regex.Match(line, @"^\s*""path""\s+""([^""]+)""");
                    if (match.Success) roots.Add(match.Groups[1].Value.Replace(@"\\", @"\"));
                }
            foreach (string root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Regex.IsMatch(root, @"^[A-Za-z]:[\\/]")) continue;
                string dir = Path.Combine(root, @"steamapps\common\Mayday Airways");
                if (File.Exists(Path.Combine(dir, "MaydayAirways.exe"))) return Path.GetFullPath(dir);
            }
            return "";
        }
        internal static string FindSteam() => Detect(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", "") as string);
        private static bool Running(string name)
        {
            var list = Process.GetProcessesByName(name);
            foreach (var p in list) p.Dispose();
            return list.Length > 0;
        }
        internal static string[] Check(string game, bool remove)
        {
            if (!Path.IsPathRooted(game) || !File.Exists(Path.Combine(game, "MaydayAirways.exe")))
                throw new IOException("请选择包含 MaydayAirways.exe 的游戏文件夹。");
            if (Running("MaydayAirways") || Running("ExtendedCrew.Updater") || Running("ExtendedCrew.UpdateWorker"))
                throw new IOException("请先退出游戏，等待更新助手结束。");
            string mods = Path.Combine(game, "MaydayMods");
            if (File.Exists(mods) || (Directory.Exists(mods) && (File.GetAttributes(mods) & FileAttributes.ReparsePoint) != 0))
                throw new IOException("MaydayMods 路径异常，已停止操作。");
            bool other = Directory.Exists(mods) && Directory.EnumerateFiles(mods, "*.dll").Any(f => !string.Equals(Path.GetFileName(f), "ExtendedCrew.dll", StringComparison.OrdinalIgnoreCase));
            if (remove)
            {
                var owned = other ? Files.Take(2).ToArray() : Files;
                foreach (string name in owned)
                {
                    var path = Path.Combine(game, name);
                    if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 || !File.ReadAllBytes(path).SequenceEqual(Bytes(name)))
                        throw new IOException("文件缺失、已修改或版本不同。请使用与当前安装版本匹配的安装包。\n" + name);
                }
                return owned;
            }
            var managed = Path.Combine(game, @"MaydayAirways_Data\Managed\Assembly-CSharp.dll");
            if (!File.Exists(managed) || Hash(managed) != (string)Info.Element("GameAssemblySha256"))
                throw new IOException("游戏版本不兼容，需要 Steam 正式版 Build " + Build + "。");
            foreach (string file in Files.Concat(new[]{"BepInEx", "MelonLoader", "version.dll", "winmm.dll", "dinput8.dll", "dxgi.dll"}))
            {
                var target = Path.Combine(game, file);
                if (File.Exists(target) || Directory.Exists(target)) throw new IOException("发现已有文件，请先检查旧版或其他模组。\n" + file);
            }
            if (other) throw new IOException("MaydayMods 已有其他插件，请先检查冲突。");
            return Files;
        }
        internal static string Apply(string game, bool remove)
        {
            var files = Check(game, remove);
            var folder = Path.Combine(game, (remove ? "ExtendedCrew-disabled-" : "ExtendedCrew-install-") + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var moved = new Stack<(string from, string to)>();
            try
            {
                if (!remove)
                {
                    foreach (var file in files)
                    {
                        var path = Path.Combine(folder, Path.GetFileName(file));
                        var bytes = Bytes(file);
                        File.WriteAllBytes(path, bytes);
                        if (!File.ReadAllBytes(path).SequenceEqual(bytes)) throw new IOException("文件校验失败。" + file);
                    }
                    Directory.CreateDirectory(Path.Combine(game,"MaydayMods"));
                }
                if (!files.SequenceEqual(Check(game, remove))) throw new IOException("游戏目录有变化，请重试。");
                foreach (var file in files)
                {
                    var live = Path.Combine(game, file);
                    var staged = Path.Combine(folder, Path.GetFileName(file));
                    var from = remove ? live : staged;
                    var to = remove ? staged : live;
                    File.Move(from, to);
                    moved.Push((from, to));
                }
            }
            catch (Exception error)
            {
                bool restored = true;
                foreach (var f in moved)
                    try { File.Move(f.to, f.from); } catch { restored = false; }
                if (!restored) throw new IOException("回退不完整，请检查游戏目录及备份。\n" + folder, error);
                throw;
            }
            if (remove) return "卸载完成。已保留配置和备份。\n" + folder;
            try { Directory.Delete(folder, false); } catch (IOException) { }
            return "安装完成。从 Steam 启动游戏，创建好友房后按 Esc 调整人数。";
        }
    }
}
