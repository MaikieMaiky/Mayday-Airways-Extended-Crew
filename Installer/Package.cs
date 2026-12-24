using System;
using System.Collections.Generic;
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
        internal static byte[] Bytes(string file) => Maintenance.Resource(file);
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
        internal static string[] Check(string game, bool remove)
        {
            Maintenance.ValidateRoot(game);
            Maintenance.Stopped();
            if (Maintenance.Running("ExtendedCrew.Uninstall")) throw new IOException("请先关闭已打开的卸载窗口。");
            if (remove) return Maintenance.CheckRemoval(game, Bytes(Maintenance.Helper), true);
            string mods = Path.Combine(game,"MaydayMods");
            bool other = Directory.Exists(mods) && Directory.EnumerateFiles(mods,"*.dll").Any();
            var managed = Path.Combine(game, @"MaydayAirways_Data\Managed\Assembly-CSharp.dll");
            if (!File.Exists(managed) || Hash(managed) != (string)Info.Element("GameAssemblySha256"))
                throw new IOException("游戏版本不兼容，需要 Steam 正式版 Build " + Build + "。");
            foreach (string file in Files.Concat(new[]{Maintenance.Uninstaller, "BepInEx", "MelonLoader", "version.dll", "winmm.dll", "dinput8.dll", "dxgi.dll"}))
            {
                var target = Path.Combine(game, file);
                if (File.Exists(target) || Directory.Exists(target)) throw new IOException("发现已有文件，请先检查旧版或其他模组。\n" + file);
            }
            if (other) throw new IOException("MaydayMods 已有其他插件，请先检查冲突。");
            return Files.Concat(new[] {Maintenance.Uninstaller}).ToArray();
        }
        internal static string Apply(string game, bool remove) => Change(game,remove,true);
        internal static string Change(string game, bool remove, bool keep) => Maintenance.Exclusive(game, () =>
            remove ? Maintenance.Remove(game,Bytes(Maintenance.Helper),keep) : Install(game));

        static string Install(string game)
        {
            var files = Check(game,false);
            var folder = Directory.CreateDirectory(Path.Combine(game,"ExtendedCrew-install-" + Guid.NewGuid().ToString("N"))).FullName;
            var moved = new Stack<string>();
            try
            {
                foreach (var file in files)
                {
                    var path = Path.Combine(folder, Path.GetFileName(file));
                    var bytes = Bytes(file == Maintenance.Uninstaller ? Maintenance.Helper : file);
                    File.WriteAllBytes(path, bytes);
                    if (!Maintenance.Matches(path,bytes)) throw new IOException("文件校验失败。" + file);
                }
                Directory.CreateDirectory(Path.Combine(game,"MaydayMods"));
                Check(game,false);
                foreach (var file in files)
                {
                    Maintenance.Stopped();
                    File.Move(Path.Combine(folder,Path.GetFileName(file)),Path.Combine(game,file));
                    moved.Push(file);
                }
                Maintenance.Register(game,Version);
            }
            catch (Exception error)
            {
                bool restored = true;
                foreach (var file in moved)
                    try { File.Move(Path.Combine(game,file),Path.Combine(folder,Path.GetFileName(file))); }
                    catch { restored = false; }
                if (!restored) throw new IOException("回退不完整，请检查备份。\n" + folder,error);
                throw;
            }
            try { Directory.Delete(folder,false); } catch (IOException) { }
            return "安装完成。关闭安装器后可删除 ZIP 和解压文件夹。\n从 Steam 启动游戏，在好友房按 Esc 调整人数。\n卸载可在 Windows 设置 → 应用 → 已安装的应用中搜索 Extended Crew。";
        }
    }
}
