using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace ExtendedCrew.Setup
{
    internal sealed class Window : Form
    {
        readonly TextBox path = new TextBox { Dock=DockStyle.Fill, Margin=new Padding(0,5,10,0) };
        readonly Label result = new Label { Dock=DockStyle.Fill, AutoEllipsis=true, Padding=new Padding(0,12,0,0) };

        readonly Color blue = Color.FromArgb(15,64,110);
        private Button ButtonFor(string text, EventHandler click, bool primary = false)
        {
            var button = new Button { Text=text, AutoSize=true, MinimumSize=new Size(98,38), FlatStyle=FlatStyle.Flat,
                BackColor=primary ? blue : Color.White, ForeColor=primary ? Color.White : blue, Margin=new Padding(0,0,10,0) };
            button.Click += click;
            return button;
        }
        internal Window()
        {
            Text = "Extended Crew   /   v" + Package.Version;
            AutoScaleMode=AutoScaleMode.Font;
            Font = new Font("Microsoft YaHei UI", 10);
            ClientSize=new Size(630,340);
            MinimumSize=Size;
            StartPosition=FormStartPosition.CenterScreen;
            BackColor=Color.White;
            ForeColor=blue;
            var layout = new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=2, RowCount=5, Padding=new Padding(24) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            foreach (var height in new[]{54,36,46,0,48}) layout.RowStyles.Add(new RowStyle(height == 0 ? SizeType.Percent : SizeType.Absolute, height == 0 ? 100 : height));
            Controls.Add(layout);
            void Row(Control c,int i) { layout.Controls.Add(c,0,i); layout.SetColumnSpan(c,2); }
            Row(new Label { Text="Extended Crew  /  机组中心", Font=new Font(Font.FontFamily,18,FontStyle.Bold), Dock=DockStyle.Fill },0);
            Row(new Label { Text="自动查找 Mayday Airways 游戏目录     ·     Steam Build " + Package.Build, Dock=DockStyle.Fill },1);
            layout.Controls.Add(path,0,2);
            layout.Controls.Add(ButtonFor("浏览…",(s,e) => {
                using (var picker=new FolderBrowserDialog { Description="选择包含 MaydayAirways.exe 的目录", ShowNewFolderButton=false })
                    if (picker.ShowDialog(this)==DialogResult.OK) path.Text=picker.SelectedPath;
            }),1,2);
            Row(result,3);
            var actions=new FlowLayoutPanel { Dock=DockStyle.Fill, WrapContents=false };
            Row(actions,4);
            var install=ButtonFor("安装模组",(s,e)=>Run(false),true);
            var remove=ButtonFor("卸载模组",(s,e)=>Run(true));
            actions.Controls.AddRange(new Control[]{install,remove,ButtonFor("重新检测",(s,e)=>Check()),
                ButtonFor("许可与源码",(s,e)=>ExportLicenses())});
            path.TextChanged += (s,e)=>{ result.Text="安装器会在开始安装前自动检查游戏版本和文件状态。"; };
            try { path.Text=Package.FindSteam(); Check(); } catch (Exception e) { result.Text=e.Message; }
        }
        string Game => path.Text.Trim().Trim('"');
        void ExportLicenses()
        {
            using (var picker = new FolderBrowserDialog { Description="保存模组许可和 Unity Doorstop 源码" })
            {
                if (picker.ShowDialog(this)!=DialogResult.OK) return;
                try
                {
                    var folder = Directory.CreateDirectory(Path.Combine(picker.SelectedPath,"ExtendedCrew-Licenses"));
                    foreach (string file in new[]{"LICENSE","NOTICE.md","LICENSE-UnityDoorstop.txt","UnityDoorstop-4.5.0-source.zip"})
                    {
                        var data = Package.Bytes(file);
                        using (var output = new FileStream(Path.Combine(folder.FullName,file),FileMode.CreateNew))
                            output.Write(data,0,data.Length);
                    }
                    result.Text="已保存到 " + folder.FullName;
                }
                catch (Exception e) { result.Text=e.Message; }
            }
        }
        void Check()
        {
            try
            {
                if (Game.Length == 0) { result.Text="未自动找到游戏。请点「浏览」，选择包含 MaydayAirways.exe 的文件夹。"; return; }
                bool present=File.Exists(Path.Combine(Game,Package.Plugin));
                if (present && System.Reflection.AssemblyName.GetAssemblyName(Path.Combine(Game,Package.Plugin)).Version.ToString(3) != Package.Version)
                {
                    result.Text="已安装其他版本。请在游戏内选择「含预览版」并检查更新，或从 Windows 设置卸载旧版后再安装。";
                    return;
                }
                Package.Check(Game,present);
                result.Text=present ? "本版已安装。可删除安装包，后续可从 Windows 设置卸载。" : "游戏版本匹配，可以安装。请在退出游戏后操作。";
            }
            catch (Exception e) { result.Text=e.Message; }
        }
        void Run(bool uninstall)
        {
            try
            {
                Package.Check(Game,uninstall);
                var action=uninstall ? "卸载" : "安装";
                bool keep=true;
                if (uninstall)
                {
                    var choice=MessageBox.Show(this,"卸载此目录的 Extended Crew 并保留设置吗？\n"+Game+"\n\n是：保留设置\n否：将设置移入备份\n取消：不卸载",action,
                        MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button3);
                    if (choice==DialogResult.Cancel) return;
                    keep=choice==DialogResult.Yes;
                }
                else if (MessageBox.Show(this,"确认安装 Extended Crew v"+Package.Version+"？\n"+Game+"\n将为当前用户添加 Windows 卸载入口。",action,
                    MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK) return;
                result.Text=Package.Change(Game,uninstall,keep);
                MessageBox.Show(this,result.Text,action,MessageBoxButtons.OK,MessageBoxIcon.Information);
            }
            catch (Exception e) { result.Text=e.Message; MessageBox.Show(this,e.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning); }
        }
    }
    internal static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            // Non-interactive operations are read-only. Every write requires a GUI confirmation.
            if (args.Length==1 && args[0]=="--check-steam")
            {
                try { var game=Package.FindSteam(); Package.Check(game,File.Exists(Path.Combine(game,Package.Plugin))); return 0; }
                catch { return 1; }
            }
            if (args.Length!=0) return 2;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Window());
            return 0;
        }
    }
}
