using System;
using System.Diagnostics;
using System.IO;
using Mayday;
using Mayday.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MorePlayer
{
    // All Unity interactions stay on the main thread. Only the companion uses HTTPS.
    public sealed class UpdatePanel : MonoBehaviour
    {
        private static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
        private static readonly string Status = Path.Combine(Root, "ExtendedCrew-Update", "status.txt");
        private static readonly string Config = Path.Combine(Root, "ExtendedCrew.update.cfg");
        private static readonly string Version = typeof(UpdatePanel).Assembly.GetName().Version.ToString(3);
        private static readonly Vector2 Center = new Vector2(.5f, .5f);
        private static bool Zh => Loc.Lang == "schinese";
        private static string L(string zh, string en) => Zh ? zh : en;
        private string _state = "idle", _token, _version, _digest, _notes;
        private bool _auto = true, _preview, _failed, _lastZh;
        private float _next, _deadline;
        private PauseScreen _pause;
        private MainMenuScreen _menu;
        private UIButton _pauseOpen, _menuOpen, _action, _close, _channel, _automatic, _remove;
        private static readonly string Uninstaller = Path.Combine(Root,"ExtendedCrew.Uninstall.exe");
        private Process _removal;
        private string _beforeRemoval;
        private bool _migration;
        private GameObject _panel;
        private UIText _headline, _body, _limitLabel;
        private UISelector _limit;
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
            if (_failed || Time.unscaledTime < _next) return;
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
                if ((_pauseOpen != null || _menuOpen != null) && Zh != _lastZh) Refresh();
            }
            catch (Exception e) { Error(e); }
        }

        private void LateUpdate()
        {
            if (_failed) return;
            try
            {
                var ui = UIRoot.Instance;
                if (ui == null) return;
                var pause = MaxPlayersBehaviour.GetPause(ui);
                var menu = ui.Menu;
                bool pauseOpen = pause != null && pause.IsOpen;
                bool menuOpen = menu != null && menu.IsOpen;
                if (!pauseOpen && !menuOpen)
                {
                    if (_panel != null && _panel.activeSelf) _panel.SetActive(false);
                    return;
                }
                if (_pause != pause)
                {
                    if (_pauseOpen != null) Destroy(_pauseOpen.gameObject);
                    _pauseOpen = null;
                    _pause = pause;
                }
                if (_menu != menu)
                {
                    if (_menuOpen != null) Destroy(_menuOpen.gameObject);
                    _menuOpen = null;
                    _menu = menu;
                }
                if (_panel == null || (pause != null && _pauseOpen == null) || (menu != null && _menuOpen == null))
                    Build(ui, pause, menu);
            }
            catch (Exception e)
            {
                _failed = true;
                if (_panel != null) _panel.SetActive(false);
                MaxLog.Warn("Update UI disabled: " + e);
            }
        }

        private void Error(Exception e)
        {
            MaxLog.Warn("Updater: " + e);
            SetState("failed");
        }

        private void SetState(string value)
        {
            _state = value;
            MaxLog.Info("Update status: " + value);
            if (_pauseOpen != null || _menuOpen != null) Refresh();
        }

        private static UIButton Button(Transform root, string name, Action click, ButtonStyle style,
            float x, float y, float width, float height)
        {
            var b = UIF.Button(root,name," ",click,style,width,height,null,21f,14f);
            UIF.At((RectTransform)b.transform,Center,new Vector2(x,y),new Vector2(width,height));
            b.Label.PlainOnly().AutoSize(14);
            return b;
        }

        private static float ButtonWidth(UIButton button, float fallback)
        {
            var rt = button == null ? null : button.GetComponent<RectTransform>();
            return rt != null && rt.rect.width > 120f ? rt.rect.width : fallback;
        }

        private void Build(UIRoot ui, PauseScreen pause, MainMenuScreen menu)
        {
            _pause = pause;
            _menu = menu;
            if (pause != null && _pauseOpen == null)
            {
                var invite = MaxPlayersBehaviour.GetInvite(pause);
                var col = invite == null ? null : invite.transform.parent;
                if (col != null)
                {
                    var row = UIF.Row(col, "ExtendedCrewPauseRow", 56f, 8f, UIF.Pad(0));
                    if (row != null)
                    {
                        _pauseOpen = UIF.Button(row, "ExtendedCrewOpen", L("▣  机组中心", "▣  Crew Center"),
                            () => { _panel.SetActive(true); Refresh(); }, ButtonStyle.Secondary,
                            ButtonWidth(invite, 300f), 52f, null, 21f, 14f);
                        _pauseOpen.Label.PlainOnly().AutoSize(14);
                        MaxLog.Info("Crew Center pause entry added");
                    }
                }
            }
            if (menu != null && _menuOpen == null)
            {
                var nav = NativeUi.Field(typeof(MainMenuScreen), "navCol").GetValue(menu) as RectTransform;
                var quit = NativeUi.Field(typeof(MainMenuScreen), "quitBtn").GetValue(menu) as UIButton;
                if (nav != null)
                {
                    var row = UIF.Row(nav, "ExtendedCrewMainMenuRow", 56f, 8f, UIF.Pad(0));
                    if (row != null)
                    {
                        _menuOpen = UIF.Button(row, "ExtendedCrewMainMenu", L("▣  机组中心", "▣  Crew Center"),
                            () => { _panel.SetActive(true); Refresh(); }, ButtonStyle.Secondary,
                            ButtonWidth(quit, 300f), 52f, null, 21f, 14f);
                        _menuOpen.Label.PlainOnly().AutoSize(14);
                        if (quit != null && quit.transform.parent == nav)
                            row.SetSiblingIndex(Mathf.Max(0, quit.transform.GetSiblingIndex()));
                        MaxLog.Info("Crew Center main menu entry added");
                    }
                }
            }
            if (_panel != null) return;
            var layer = ui.PopupLayer ?? ui.ScreenLayer;
            var dim = UIF.Dimmer(layer,.65f);
            _panel = dim.gameObject;
            _panel.SetActive(false);
            var card = UIF.Panel(dim.transform,"ExtendedCrewUpdateCard",UITheme.Paper,24f,true,true).Root;
            UIF.At(card,Center,Vector2.zero,new Vector2(720,500));
            var titleText = UIF.Text(card,"Name","CREW CENTER   /   v" + Version,21,UITheme.TealDk,
                TextAlignmentOptions.Left,true,false);
            UIF.At(titleText.Rect,Center,new Vector2(0,198),new Vector2(636,34));
            _headline = UIF.Text(card,"Status","",34,UITheme.Ink,TextAlignmentOptions.Left,true,false).PlainOnly();
            _headline.AutoSize(21);
            UIF.At(_headline.Rect,Center,new Vector2(0,144),new Vector2(636,54));
            _body = UIF.Text(card,"Description","",21,UITheme.InkSoft,TextAlignmentOptions.TopLeft,false,true).PlainOnly();
            _body.AutoSize(15);
            UIF.At(_body.Rect,Center,new Vector2(0,43),new Vector2(636,104));
            _limitLabel = UIF.Text(card,"LimitLabel",L("房间人数上限", "Player limit"),18,UITheme.Ink,
                TextAlignmentOptions.Left,true,false).PlainOnly();
            _limitLabel.AutoSize(14);
            UIF.At(_limitLabel.Rect,Center,new Vector2(-203,-45),new Vector2(190,38));
            _limit = UIF.Selector(card,"CrewCenterLimit",LimitOptions(),LimitIndex(),OnPanelLimitChanged,180f);
            if (_limit != null)
            {
                _limit.wrap = false;
                UIF.At((RectTransform)_limit.transform,Center,new Vector2(80,-45),new Vector2(180,44));
            }
            _automatic = Button(card,"Auto",() => { if (!Busy && _removal == null && _state != "recovery") { _auto = !_auto; Save(); } },
                ButtonStyle.Secondary,-153,-112,288,44);
            _channel = Button(card,"Channel",() => { if (!Busy && _removal == null && _state != "recovery") { _preview = !_preview; Save(); } },
                ButtonStyle.Secondary,153,-112,288,44);
            _close = Button(card,"Back",() => _panel.SetActive(false),ButtonStyle.Ghost,-246,-191,102,54);
            _remove = Button(card,"Uninstall",OpenRemoval,ButtonStyle.Secondary,-98,-191,174,54);
            _action = Button(card,"Check",() => StartRequest(_state == "available"),ButtonStyle.Primary,148,-191,298,54);
            Refresh();
            MaxLog.Info("Crew Center panel ready");
        }

        private static string[] LimitOptions()
        {
            var opts = new string[MaxPlayersCore.MaxLimit - MaxPlayersCore.MinLimit + 1];
            for (int i = 0; i < opts.Length; i++) opts[i] = (MaxPlayersCore.MinLimit + i).ToString();
            return opts;
        }

        private static int LimitIndex() => Mathf.Clamp(MaxPlayersCore.Limit - MaxPlayersCore.MinLimit, 0,
            MaxPlayersCore.MaxLimit - MaxPlayersCore.MinLimit);

        private void OnPanelLimitChanged(int index)
        {
            if (Mirror.NetworkServer.active) MaxPlayersCore.SetLimit(MaxPlayersCore.MinLimit + index);
        }

        private void Refresh()
        {
            _lastZh = Zh;
            bool offer = _state == "available";
            string headline = L("检查更新","Check for updates");
            string body = L("从 GitHub 检查适用于当前游戏的版本。下载前会征求你的确认。",
                "Check GitHub for a compatible release. You choose whether to download it.");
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
                    headline = L("GitHub 请求次数已达上限","GitHub rate limit reached");
                    body = L("可继续游玩。请在本地时间 ","You can keep playing. Retry after ") + _notes + L(" 后再检查。"," local time.");
                    break;
                case "offline": headline = L("暂时无法连接 GitHub","GitHub is unavailable"); break;
                case "busy": headline = L("更新助手正在运行","Updater already running"); break;
                case "expired": headline = L("更新已超时，请重试","Update timed out"); break;
                case "recovery": headline = L("请手动恢复备份","Restore the backup manually");
                    body = L("请检查游戏目录中的 ExtendedCrew-Update 备份。","Check the ExtendedCrew-Update folder for backups."); break;
                case "failed": headline = L("更新失败，请检查文件权限","Update failed. Check write access."); break;
            }
            if (_pauseOpen != null) _pauseOpen.Label.Text = L("机组中心","Crew Center");
            if (_menuOpen != null) _menuOpen.Label.Text = L("机组中心","Crew Center");
            _headline.Text = headline;
            _body.Text = body;
            if (_limitLabel != null) _limitLabel.Text = L("房间人数上限", "Player limit");
            if (_limit != null)
            {
                int want = LimitIndex();
                if (_limit.Index != want) _limit.SetIndex(want);
                var selectable = _limit.GetComponent<Selectable>();
                if (selectable != null)
                    selectable.interactable = Mirror.NetworkServer.active && !Busy && _removal == null && _state != "recovery";
            }
            _channel.Label.Text = _preview ? L("通道 · 含预览版","Include previews") : L("通道 · 稳定版","Stable only");
            _automatic.Label.Text = _auto ? L("启动检查 · 开","Check on launch · On") : L("启动检查 · 关","Check on launch · Off");
            _close.Label.Text = L("返回","Back");
            _action.Label.Text = offer ? L("下载并在退出后安装","Download and install on exit") :
                Busy ? headline : L("检查更新","Check for updates");
            _remove.Label.Text = L("退出后卸载","Uninstall on exit");
            bool enabled = !Busy && _removal == null && _state != "recovery";
            _remove.SetInteractable(enabled);
            _channel.SetInteractable(enabled);
            _automatic.SetInteractable(enabled);
            _action.SetInteractable(enabled);
        }
    }
}
