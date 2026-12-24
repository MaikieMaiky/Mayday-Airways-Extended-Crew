using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace ExtendedCrew
{
    // Shared by Setup and the companion. Older update clients only accept six payload files.
    internal static class Maintenance
    {
        internal const string Plugin = @"MaydayMods\ExtendedCrew.dll";
        internal const string Helper = "ExtendedCrew.Updater.exe";
        internal const string Uninstaller = "ExtendedCrew.Uninstall.exe";
        internal static readonly string[] Shared = { ".doorstop_version", "doorstop_config.ini", "MaydayModLoader.dll", "winhttp.dll" };
        internal static readonly string[] Settings = { "ExtendedCrew.cfg", "ExtendedCrew.update.cfg" };
        internal static string Version => typeof(Maintenance).Assembly.GetName().Version.ToString(3);
        internal static string Normal(string game) => Path.GetFullPath(game).TrimEnd('\\','/');
        internal static string Id(string game)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Normal(game).ToUpperInvariant()))).Replace("-", "").ToLowerInvariant();
        }
        internal static string Key(string game) => @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ExtendedCrew-" + Id(game);
        internal static T Exclusive<T>(string game, Func<T> action)
        {
            using (var mutex = new Mutex(false, @"Local\ExtendedCrew-" + Id(game)))
            {
                try { if (!mutex.WaitOne(0)) throw new IOException("更新或卸载正在进行，请稍后重试。"); }
                catch (AbandonedMutexException) { }
                try { return action(); }
                finally { mutex.ReleaseMutex(); }
            }
        }
        internal static void Register(string game, string version)
        {
            game = Normal(game);
            string exe = Path.Combine(game, Uninstaller);
            string path = Key(game);
            bool created;
            using (var previous = Registry.CurrentUser.OpenSubKey(path))
            {
                created=previous==null;
                if (previous != null)
                {
                    EnsureOwner(previous, game);
                    if ((string)previous.GetValue("DisplayVersion") == version &&
                        (string)previous.GetValue("UninstallString") == "\"" + exe + "\"") return;
                }
            }
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(path))
                {
                    key.SetValue("InstallLocation", game);
                    key.SetValue("DisplayName", "Extended Crew (Mayday Airways)");
                    key.SetValue("Publisher", "MaikieMaiky");
                    key.SetValue("DisplayIcon", "\"" + exe + "\",0");
                    key.SetValue("UninstallString", "\"" + exe + "\"");
                    key.SetValue("NoRepair", 1);
                    key.SetValue("NoModify", 1);
                    key.SetValue("DisplayVersion", version);
                }
            }
            catch
            {
                if (created) Registry.CurrentUser.DeleteSubKey(path,false);
                throw;
            }
        }
        static void EnsureOwner(RegistryKey key, string game)
        {
            if (!string.Equals(key.GetValue("InstallLocation") as string, Normal(game), StringComparison.OrdinalIgnoreCase))
                throw new IOException("Windows 应用记录指向其他目录，已停止操作。");
        }
        internal static void Unregister(string game)
        {
            string path = Key(game);
            using (var key = Registry.CurrentUser.OpenSubKey(path))
            {
                if (key == null) return;
                EnsureOwner(key, game);
            }
            Registry.CurrentUser.DeleteSubKey(path, false);
        }
        internal static bool Running(string name)
        {
            var list = Process.GetProcessesByName(name);
            foreach (var p in list) p.Dispose();
            return list.Length != 0;
        }
        internal static void ValidateRoot(string game)
        {
            if (!Path.IsPathRooted(game) || !File.Exists(Path.Combine(game, "MaydayAirways.exe")))
                throw new IOException("请选择包含 MaydayAirways.exe 的游戏文件夹。");
            string mods = Path.Combine(game, "MaydayMods");
            if (File.Exists(mods) || (Directory.Exists(mods) && Linked(mods))) throw new IOException("MaydayMods 路径异常，已停止操作。");
        }
        internal static bool Linked(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        internal static bool Matches(string path, byte[] expected) => File.Exists(path) && !Linked(path) &&
            new FileInfo(path).Length == expected.Length && File.ReadAllBytes(path).SequenceEqual(expected);
        // Keep the exact shared-file baseline used by 0.2.0 and 3.0.0.
        static readonly string[] Hashes = {
            "75A2F501000D4FE28F74BC7EE66DAE5581959D28B6C44F0C1B0C05CD5BA261E6",
            "3F9EB345CED3076DA5AEB45E651A192E97EADE2C677B3E3A36C8902085169FCC",
            "449AFB5CB37DC9FDEE5CECAE1FB28B86425D2F52ECAD8786F680D548460134D8",
            "8C6CDBC38836DEE87E3368F5DE1994D7C0CCEBF29E4CE7ABA3C0981F9375412C" };
        static bool SharedMatches(string path, int index)
        {
            if (!File.Exists(path) || Linked(path)) return false;
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "") == Hashes[index];
        }
        internal static byte[] Resource(string name)
        {
            using (var s = typeof(Maintenance).Assembly.GetManifestResourceStream(Path.GetFileName(name)))
            using (var ms = new MemoryStream()) { s.CopyTo(ms); return ms.ToArray(); }
        }
        internal static void Stopped()
        {
            if (Running("MaydayAirways") || Running("ExtendedCrew.Updater") || Running("ExtendedCrew.UpdateWorker"))
                throw new IOException("请先退出游戏，等待更新助手结束。");
        }
        internal static string[] CheckRemoval(string game, byte[] helper, bool keep)
        {
            ValidateRoot(game);
            var files = new List<string> { Plugin, Helper };
            if (File.Exists(Path.Combine(game, Uninstaller))) files.Add(Uninstaller);
            bool other = Directory.Exists(Path.Combine(game,"MaydayMods")) && Directory.GetFiles(Path.Combine(game,"MaydayMods"),"*.dll")
                .Any(f => !string.Equals(Path.GetFileName(f),"ExtendedCrew.dll",StringComparison.OrdinalIgnoreCase));
            if (!other) files.AddRange(Shared);
            foreach (var file in files)
            {
                string path = Path.Combine(game,file);
                int shared = Array.IndexOf(Shared,file);
                if (shared >= 0 ? !SharedMatches(path, shared) : !Matches(path, file == Plugin ? Resource(file) : helper))
                    throw new IOException("文件缺失、已修改或版本不同，请检查后重试。\n" + file);
            }
            if (!keep)
                foreach (var file in Settings)
                {
                    string path = Path.Combine(game,file);
                    if (!File.Exists(path)) continue;
                    if (Linked(path)) throw new IOException("设置路径异常。" + file);
                    files.Add(file);
                }
            return files.ToArray();
        }
        internal static string Remove(string game, byte[] helper, bool keep)
        {
            Stopped();
            var files = CheckRemoval(game, helper, keep);
            string backup = Directory.CreateDirectory(Path.Combine(game, "ExtendedCrew-disabled-" + Guid.NewGuid().ToString("N"))).FullName;
            var moved = new Stack<string>();
            try
            {
                if (!files.SequenceEqual(CheckRemoval(game, helper, keep))) throw new IOException("游戏目录已变化。");
                foreach (var file in files)
                {
                    Stopped();
                    File.Move(Path.Combine(game,file), Path.Combine(backup,Path.GetFileName(file)));
                    moved.Push(file);
                }
                Stopped();
                Unregister(game);
            }
            catch (Exception error)
            {
                bool restored = true;
                foreach (var file in moved)
                    try { File.Move(Path.Combine(backup,Path.GetFileName(file)), Path.Combine(game,file)); }
                    catch { restored = false; }
                if (!restored) throw new IOException("回退不完整，请检查备份。\n" + backup, error);
                try { Directory.Delete(backup,false); } catch (IOException) { }
                throw;
            }
            return "卸载完成。" + (keep ? "已保留个人设置。" : "个人设置已移入备份，重装后使用默认值。") +
                (files.Contains("winhttp.dll") ? "" : "已为其他插件保留共享加载器。") + "\n备份目录：\n" + backup;
        }
    }
}
