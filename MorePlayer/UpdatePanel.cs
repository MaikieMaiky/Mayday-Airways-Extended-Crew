using System;
using System.Diagnostics;
using System.IO;
using Mayday;
using Mayday.UI;
using UnityEngine;

namespace MorePlayer
{
    // All Unity interactions stay on the main thread. Only the companion uses HTTPS.
    public sealed class UpdatePanel : MonoBehaviour
    {
        private static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
        private static readonly string Status = Path.Combine(Root, "ExtendedCrew-Update", "status.txt");
        private static readonly string Config = Path.Combine(Root, "ExtendedCrew.update.cfg");
        private static readonly string Version = typeof(UpdatePanel).Assembly.GetName().Version.ToString(3);
        private static readonly System.Reflection.FieldInfo MenuField = NativeUi.Field(typeof(UIRoot), "menu");
        private static bool Zh => Loc.Lang == "schinese";
        private static string L(string zh, string en) => Zh ? zh : en;
        private string _state = "idle", _token, _version, _digest, _notes;
        private bool _auto = true, _preview, _lastZh;
        private float _next, _deadline;
        private UIButton _pauseOpen, _menuOpen;
        private CrewCenter _center;
        private UIScreen _origin;
        private RectTransform _settings;
        private UIScreen _badMenu, _badPause;
        private static readonly string Uninstaller = Path.Combine(Root,"ExtendedCrew.Uninstall.exe");
        private Process _removal;
        private string _beforeRemoval;
        private bool _migration;
        private bool Busy => _state == "checking" || _state == "downloading" || _state == "waiting";

        private static string[] ReadStatus()
        {
            // The worker replaces this file atomically, including during a rapid restart.
            using (var stream = new FileStream(Status, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, System.Text.Encoding.UTF8))
            {
                var lines = new string[5];
                for (int i = 0; i < lines.Length; i++)
                    if ((lines[i] = reader.ReadLine()) == null) return Array.Empty<string>();
                return reader.ReadLine() == null ? lines : Array.Empty<string>();
            }
        }

        private static bool WorkerRunning()
        {
            // The game's stripped Mono build lacks Process.GetProcessesByName.
            // An exclusive handle is released by Windows even if the worker crashes.
            var path = Path.Combine(Root, "ExtendedCrew-Update", "worker.lock");
            if (!File.Exists(path)) return false;
            try
            {
                using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) return false;
            }
            catch (IOException) { return true; }
        }

        private void Start()
        {
            try
            {
                if (!File.Exists(Uninstaller) && File.Exists(Path.Combine(Root,"ExtendedCrew.Updater.exe")))
                {
                    // Older helpers can only replace two files. Registration never uses the network.
                    try
                    {
                        using (var p = Process.Start(new ProcessStartInfo(Path.Combine(Root,"ExtendedCrew.Updater.exe"),"--register")
                            { UseShellExecute=false, CreateNoWindow=true })) _migration = p != null;
                    }
                    catch (Exception e) { MaxLog.Warn("Uninstaller registration: " + e.Message); }
                }
                if (File.Exists(Config))
                {
                    foreach (var line in File.ReadAllLines(Config))
                    {
                        if (line.Trim() == "autoCheck=false") _auto = false;
                        if (line.Trim() == "channel=preview") _preview = true;
                    }
                }
                if (File.Exists(Status))
                {
                    var lines = ReadStatus();
                    if (lines.Length == 5 && lines[1] == "waiting")
                    {
                        _token = lines[0];
                        _version = lines[2];
                        _deadline = Time.unscaledTime + 43210;
                        if (WorkerRunning()) SetState("waiting");
                        else
                        {
                            SetState("expired");
                            File.Delete(Status);
                        }
                        return;
                    }
                    if (lines.Length == 5 && (lines[1] == "recovery" || lines[1] == "failed" ||
                        lines[1] == "manual" || lines[1] == "invalid" || lines[1] == "changed" ||
                        lines[1] == "expired" || lines[1] == "installed"))
                    {
                        _state = lines[1];
                        _version = lines[2];
                        if (_state == "installed" && Version != _version) _state = "failed";
                        if (_state != "recovery") File.Delete(Status);
                        return;
                    }
                }
                if (_auto && !_migration) StartRequest(false, true);
            }
            catch (Exception e) { Error(e); }
        }

        private void Save()
        {
            try
            {
                File.WriteAllText(Config, "autoCheck=" + (_auto ? "true" : "false") +
                    "\nchannel=" + (_preview ? "preview" : "stable") + "\n");
                SetState("idle");
            }
            catch (Exception e) { Error(e); }
        }

        private void OpenRemoval()
        {
            if (Busy || _removal != null || _state == "recovery") return;
            try
            {
                if (!File.Exists(Uninstaller)) { SetState("noUninstaller"); return; }
                _beforeRemoval = _state;
                _removal = Process.Start(new ProcessStartInfo(Uninstaller,"") { UseShellExecute=false });
                if (_removal == null) throw new IOException("No removal process");
                SetState("removing");
            }
            catch (Exception e) { MaxLog.Warn("Uninstaller: " + e.Message); SetState("noUninstaller"); }
        }

        private void StartRequest(bool download, bool automatic = false)
        {
            if (Busy || _removal != null || _state == "recovery") return;
            try
            {
                string exe = Path.Combine(Root,"ExtendedCrew.Updater.exe");
                if (!File.Exists(exe)) { SetState("missing"); return; }
                if (download && (_state != "available" || !ValidHash(_digest))) return;
                _token = Guid.NewGuid().ToString("N");
                string args = (download ? "install " : automatic ? "auto " : "check ") + _token + (_preview ? " preview" : " stable");
                if (download) args += " " + _digest;
                var process = Process.Start(new ProcessStartInfo(exe,args)
                {
                    UseShellExecute = false, CreateNoWindow = true
                });
                if (process == null) { SetState("failed"); return; }
                process.Dispose();
                _deadline = Time.unscaledTime + 120;
                SetState(download ? "downloading" : "checking");
            }
            catch (Exception e) { Error(e); }
        }

        private static bool ValidHash(string value)
        {
            if (value == null || value.Length != 64) return false;
            foreach (char c in value) if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
            return true;
        }

        private void Update()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + (_state == "waiting" ? 3f : .4f);
            try
            {
                if (_removal != null && _removal.HasExited)
                {
                    _removal.Dispose();
                    _removal = null;
                    SetState(_beforeRemoval ?? "idle");
                }
                if (Busy)
                {
                    if (File.Exists(Status))
                    {
                        string[] lines = ReadStatus();
                        if (lines.Length == 5 && lines[0] == _token && lines[1] != _state)
                        {
                            _version = lines[2];
                            _digest = lines[3];
                            _notes = lines[4];
                            if (lines[1] == "waiting") _deadline = Time.unscaledTime + 43210;
                            SetState(lines[1]);
                        }
                    }
                    if (_state == "waiting" && !WorkerRunning()) SetState("expired");
                    else if (Busy && Time.unscaledTime > _deadline) SetState(_state == "waiting" ? "expired" : "offline");
                }
                if (Zh != _lastZh) Refresh();
            }
            catch (Exception e) { Error(e); }
        }

        private void LateUpdate()
        {
            var ui = UIRoot.Instance;
            if (ui == null) return;
            var pause = MaxPlayersBehaviour.GetPause(ui);
            var menu = MenuField.GetValue(ui) as MainMenuScreen;
            if (_center != null && _center.IsOpen)
            {
                if (_origin == null || !_origin.IsOpen) _center.CloseInstant();
                else _center.SyncRoom();
            }
            if (menu != null && menu.IsOpen && menu != _badMenu)
            {
                try
                {
                    if (_menuOpen == null || !_menuOpen.transform.IsChildOf(menu.transform))
                    {
                        var nav = (RectTransform)NativeUi.Field(typeof(MainMenuScreen), "navCol").GetValue(menu);
                        _settings = (RectTransform)nav.Find("Settings");
                        if (_settings == null) throw new MissingMemberException("Settings tile");
                        _menuOpen = Entry(nav.parent, menu, "ExtendedCrewMainMenu", 240);
                    }
                    // Follow the actual Settings tile during menu entrance and UI scaling.
                    var rt = (RectTransform)_menuOpen.transform;
                    var box = _settings.rect;
                    rt.pivot = new Vector2(0, .5f);
                    rt.sizeDelta = new Vector2(240, Mathf.Max(48, box.height));
                    rt.position = _settings.TransformPoint(new Vector3(box.xMax + 18, box.center.y));
                }
                catch (Exception e) { _badMenu = menu; MaxLog.Warn("Main entry: " + e); }
            }
            if (pause != null && pause.IsOpen && pause != _badPause &&
                (_pauseOpen == null || !_pauseOpen.transform.IsChildOf(pause.transform)))
            {
                try
                {
                    var card = (RectTransform)NativeUi.Field(typeof(UIScreen), "Card").GetValue(pause);
                    // Keep both native columns intact. Reserve symmetric space on narrow displays.
                    var fit = card.parent.GetComponent<UIFitScaler>();
                    if (fit != null && fit.designSize.x < card.rect.width + 456)
                    {
                        fit.designSize = new Vector2(card.rect.width + 456, fit.designSize.y);
                        fit.enabled = false;
                        fit.enabled = true;
                    }
                    _pauseOpen = Entry(card, pause, "ExtendedCrewOpen", 208);
                    UIF.At((RectTransform)_pauseOpen.transform, new Vector2(0,.5f), new Vector2(1,.5f),
                        new Vector2(-16, 48), new Vector2(208,60));
                    _pauseOpen.transform.SetAsFirstSibling();
                }
                catch (Exception e) { _badPause = pause; MaxLog.Warn("Pause entry: " + e); }
            }
        }

        private string EntryText => L("机组中心", "Crew Center") + (_state == "available" ? "  •" : "");

        private UIButton Entry(Transform parent, UIScreen owner, string name, float width)
        {
            var button = UIF.Button(parent, name, EntryText, () => Open(owner),
                ButtonStyle.Secondary, width, 60, GlyphId.Users, 24, 16);
            button.Label.PlainOnly().AutoSize(16);
            return button;
        }

        private void Open(UIScreen owner)
        {
            if (owner == null || !owner.IsOpen) return;
            var ui = UIRoot.Instance;
            if (ui == null || (_center != null && _center.IsOpen)) return;
            _origin = owner;
            if (_center == null)
            {
                _center = UIScreen.Create<CrewCenter>(ui.PopupLayer, "ExtendedCrewCenter");
                _center.RefreshContent = Refresh;
                _center.ToggleAutomatic = () => { if (CanMaintain) { _auto = !_auto; Save(); } };
                _center.ToggleChannel = () => { if (CanMaintain) { _preview = !_preview; Save(); } };
                _center.Uninstall = OpenRemoval;
                _center.Check = () => StartRequest(_state == "available");
            }
            _center.ShowRoomFirst = owner is PauseScreen && Mirror.NetworkServer.active &&
                (_state == "idle" || _state == "current" || _state == "recent");
            _center.Open();
        }

        private bool CanMaintain => !Busy && _removal == null && _state != "recovery";

        private void Error(Exception e)
        {
            MaxLog.Warn("Updater: " + e);
            SetState("failed");
        }

        private void SetState(string value)
        {
            _state = value;
            MaxLog.Info("Update status: " + value);
            Refresh();
        }

        private void Refresh()
        {
            // A destroyed menu must not turn an update result into another state change.
            try { RefreshView(); }
            catch (Exception e) { MaxLog.Warn("Crew Center refresh: " + e.Message); }
        }

        private void RefreshView()
        {
            _lastZh = Zh;
            if (_pauseOpen != null) _pauseOpen.Label.Text = EntryText;
            if (_menuOpen != null) _menuOpen.Label.Text = EntryText;
            if (_center == null || !_center.IsOpen) return;
            bool offer = _state == "available";
            string headline = L("检查更新","Check for updates");
            string body = L("优先连接官网，连接失败时自动尝试 GitHub。下载前会征求你的确认。",
                "Check the website first, then GitHub if unavailable. You choose whether to download.");
            switch (_state)
            {
                case "removing":
                    headline = L("请在卸载窗口确认","Confirm in the uninstall window");
                    body = L("如未看到窗口，请按 Alt + Tab 切换。确认后正常退出游戏即可卸载，等待时可以取消。", "Use Alt + Tab to switch windows. Confirm, then exit normally. You can cancel while waiting."); break;
                case "noUninstaller":
                    headline = L("无法打开卸载程序","Uninstaller unavailable");
                    body = L("请退出游戏，使用同版本安装器卸载。", "Exit the game and use the matching installer to uninstall."); break;
                case "checking": headline = L("正在检查更新…","Checking for updates…"); break;
                case "current": headline = L("当前通道暂无新版","No newer release in this channel"); break;
                case "recent":
                    headline = L("最近已检查过更新","Recently checked");
                    body = L("过去 6 小时内未发现新版。可手动重新检查。","No new version found in the past 6 hours. Check manually to refresh.");
                    break;
                case "available":
                    headline = L("新版本 ","New version ") + _version;
                    body = L("确认后下载，正常退出游戏后安装。\n","Download now and install after exiting the game.\n") + _notes;
                    break;
                case "downloading": headline = L("正在下载并验证…","Downloading and verifying…"); break;
                case "waiting":
                    headline = L("已就绪，退出游戏后安装","Ready to install on exit");
                    body = L("可以继续游玩。请在 12 小时内正常退出，等待更新助手关闭后再启动。","Keep playing. Exit within 12 hours and let the updater finish before restarting.");
                    break;
                case "installed": headline = L("已更新至 ","Updated to ") + _version; break;
                case "manual": headline = L("需要手动适配","Manual update required");
                    body = L("游戏或加载器不匹配，请检查项目发布页。","Check the release page for game or loader compatibility."); break;
                case "missing": headline = L("缺少更新助手","Updater is missing"); break;
                case "invalid": case "changed": headline = L("更新校验未通过","Update verification failed"); break;
                case "limited":
                    headline = L("更新服务暂时限流","Update service rate limited");
                    body = L("可继续游玩。请在本地时间 ","You can keep playing. Retry after ") + _notes + L(" 后再检查。"," local time.");
                    break;
                case "offline": headline = L("暂时无法连接更新服务","Update service unavailable"); break;
                case "busy": headline = L("更新助手正在运行","Updater already running"); break;
                case "expired": headline = L("更新已超时，请重试","Update timed out"); break;
                case "recovery": headline = L("请手动恢复备份","Restore the backup manually");
                    body = L("请检查游戏目录中的 ExtendedCrew-Update 备份。","Check the ExtendedCrew-Update folder for backups."); break;
                case "failed": headline = L("更新失败，请检查文件权限","Update failed. Check write access."); break;
            }
            _center.UpdateContent(Version, headline, body, _auto, _preview, CanMaintain,
                offer ? L("下载并在退出后安装", "Download and install on exit") :
                Busy ? headline : L("检查更新", "Check for updates"));
        }
    }
}
