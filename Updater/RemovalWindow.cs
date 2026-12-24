using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace ExtendedCrew.Update
{
    internal sealed class RemovalWindow : Form
    {
        readonly string game;
        readonly CheckBox keep = new CheckBox { Text="保留房间人数和更新设置（推荐）", Checked=true, AutoSize=true };
        readonly Label message = new Label { Dock=DockStyle.Fill, AutoEllipsis=true };
        readonly Button confirm = new Button { Text="卸载模组", AutoSize=true, MinimumSize=new Size(136,38) };
        readonly Button cancel = new Button { Text="取消", DialogResult=DialogResult.Cancel, MinimumSize=new Size(94,38) };
        readonly Timer timer = new Timer { Interval=750 };
        readonly Stopwatch elapsed = new Stopwatch();
        bool waiting;
        internal RemovalWindow(string path)
        {
            game = path;
            Text = "卸载 Extended Crew  /  v" + Maintenance.Version;
            Font = new Font("Microsoft YaHei UI",10);
            AutoScaleMode = AutoScaleMode.Font;
            BackColor = Color.White;
            ForeColor = Color.FromArgb(15,64,110);
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(610,345);
            MinimumSize = Size;
            var layout = new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=5, Padding=new Padding(22) };
            foreach (var height in new[]{51,56,0,42,50}) layout.RowStyles.Add(new RowStyle(height==0 ? SizeType.Percent : SizeType.Absolute, height==0 ? 100 : height));
            Controls.Add(layout);
            layout.Controls.Add(new Label { Text="卸载 Extended Crew", Font=new Font(Font.FontFamily,17,FontStyle.Bold), Dock=DockStyle.Fill });
            layout.Controls.Add(new TextBox { Text=game, ReadOnly=true, BorderStyle=BorderStyle.None, Multiline=true, Dock=DockStyle.Fill, BackColor=Color.White });
            layout.Controls.Add(message);
            layout.Controls.Add(keep);
            var actions = new FlowLayoutPanel { Dock=DockStyle.Fill, FlowDirection=FlowDirection.RightToLeft };
            actions.Controls.AddRange(new Control[]{cancel,confirm});
            layout.Controls.Add(actions);
            CancelButton = cancel;
            AcceptButton = cancel;
            confirm.Click += (s,e) => BeginRemoval();
            timer.Tick += (s,e) => CheckExit();
            FormClosed += (s,e) => timer.Dispose();
            ResetPrompt();
        }
        void ResetPrompt()
        {
            waiting=false;
            timer.Stop();
            confirm.Enabled=keep.Enabled=true;
            bool running=Maintenance.Running("MaydayAirways");
            confirm.Text=running ? "退出游戏后卸载" : "卸载模组";
            message.Text=(running ? "确认后请正常退出游戏。等待期间可随时取消。\n" : "") +
                "模组文件将移入备份，保留游戏存档和其他插件。取消勾选会将两份模组设置一并移入备份。";
        }
        void BeginRemoval()
        {
            if (waiting) return;
            try
            {
                if (Maintenance.Running("ExtendedCrew.Updater") || Maintenance.Running("ExtendedCrew.UpdateWorker"))
                    throw new IOException("请先等待更新助手结束。");
                Maintenance.CheckRemoval(game, File.ReadAllBytes(Application.ExecutablePath), keep.Checked);
                waiting=true;
                confirm.Enabled=keep.Enabled=false;
                message.Text="正在等待游戏退出。请保留此窗口并正常退出游戏。关闭本窗口或点击取消可撤销卸载。";
                elapsed.Restart();
                timer.Start();
                CheckExit();
            }
            catch (Exception e) { Failed(e); }
        }
        void CheckExit()
        {
            if (!waiting) return;
            try
            {
                if (elapsed.Elapsed > TimeSpan.FromHours(12)) throw new IOException("等待超时，请重新确认卸载。");
                if (Maintenance.Running("MaydayAirways")) return;
                timer.Stop();
                var result=Maintenance.Exclusive(game, () => Maintenance.Remove(game, File.ReadAllBytes(Application.ExecutablePath), keep.Checked));
                waiting=false;
                MessageBox.Show(this,result,"Extended Crew",MessageBoxButtons.OK,MessageBoxIcon.Information);
                DialogResult=DialogResult.OK;
                Close();
            }
            catch (Exception e) { Failed(e); }
        }
        void Failed(Exception e)
        {
            ResetPrompt();
            MessageBox.Show(this,e.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
        // A 0.2.0 worker can only swap the helper and plug-in. Complete migration on first launch.
        internal static void Ensure(string dir)
        {
            Maintenance.ValidateRoot(dir);
            string helper=Path.Combine(dir, Maintenance.Helper);
            string exe=Path.Combine(dir, Maintenance.Uninstaller);
            if (Maintenance.Linked(helper) || !Maintenance.Matches(Path.Combine(dir,Maintenance.Plugin),Maintenance.Resource(Maintenance.Plugin)))
                throw new IOException("模组版本不一致，请重新检查安装。");
            var bytes=File.ReadAllBytes(helper);
            if (!File.Exists(exe))
            {
                var stage=Path.Combine(dir,Guid.NewGuid().ToString("N")+".tmp");
                try
                {
                    File.Copy(helper,stage);
                    if (!Maintenance.Matches(stage,bytes)) throw new IOException("卸载程序复制失败。");
                    File.Move(stage,exe);
                }
                finally { if (File.Exists(stage)) File.Delete(stage); }
            }
            if (!Maintenance.Matches(exe,bytes)) throw new IOException("卸载程序已修改，请检查安装目录。");
            Maintenance.Register(dir,Maintenance.Version);
        }
        internal static int? Dispatch(string[] args)
        {
            var dir=Maintenance.Normal(AppDomain.CurrentDomain.BaseDirectory);
            var name=Path.GetFileName(Application.ExecutablePath);
            if (args.Length==1 && args[0]=="--register" && name.Equals(Maintenance.Helper,StringComparison.OrdinalIgnoreCase))
            {
                try { return Maintenance.Exclusive(dir, () => { Ensure(dir); return 0; }); }
                catch { return 1; }
            }
            if (!name.Equals(Maintenance.Uninstaller,StringComparison.OrdinalIgnoreCase)) return null;
            if (args.Length!=0) return 2;
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Maintenance.ValidateRoot(dir);
                using (var form=new RemovalWindow(dir)) return form.ShowDialog()==DialogResult.OK ? 0 : 2;
            }
            catch (Exception e) { MessageBox.Show(e.Message,"Extended Crew"); return 1; }
        }
    }
}
