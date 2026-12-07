using System;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using CodexRateMonitorNative;

// Tests the application's own tray wiring, opening its actual settings dialog.
internal static class TraySettingsProbe
{
    [STAThread] public static int Main()
    {
        try {
            Application.EnableVisualStyles();
            using (var context = new GuardContext()) {
                var tray = (NotifyIcon)typeof(GuardContext).GetField("tray", BindingFlags.Instance|BindingFlags.NonPublic).GetValue(context);
                var labels = tray.ContextMenuStrip.Items.Cast<ToolStripItem>().Select(item => item.Text).ToArray();
                if (!tray.Visible || !new[] { "设置", "立即刷新", "显示/隐藏 HUD", "开机启动", "复制诊断信息", "退出" }.All(labels.Contains)) return 1;
                Console.WriteLine("PASS actual-tray-visible-and-menu-wiring");
                // Time-limited UI check, without saving or changing any preference.
                using (var timer = new Timer { Interval = 500 }) {
                    timer.Tick += delegate {
                        var form = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Text == "Codex 额度哨兵 · 设置");
                        if (form == null) return;
                        var tabs = form.Controls.OfType<TabControl>().Single();
                        var panel = tabs.TabPages[0].Controls.OfType<HudAppearancePanel>().Single();
                        if (panel.Theme.Items.Count != 3 || !panel.Visible) throw new Exception("Missing appearance controls");
                        Console.WriteLine("PASS actual-tray-settings-three-themes");
                        tabs.SelectedIndex=1;Application.DoEvents();
                        var notice=tabs.TabPages[1].Controls.OfType<NotificationSettingsPanel>().Single();
                        if(!notice.Visible||notice.Wechat.Checked||notice.Voice.Checked||!notice.Token.UseSystemPasswordChar)throw new Exception("Notification tab missing or channels unexpectedly enabled");
                        using(var bitmap=new System.Drawing.Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new System.Drawing.Rectangle(0,0,form.Width,form.Height));bitmap.Save("work/notification-settings-integrated.png");}
                        Console.WriteLine("PASS actual-tray-notification-tab-defaults-and-token-mask"); timer.Stop(); form.Close();
                    };
                    timer.Start(); tray.ContextMenuStrip.Items.Cast<ToolStripItem>().Single(item => item.Text == "设置").PerformClick();
                }
            }
            return 0;
        } catch (Exception e) { Console.WriteLine("UI FAIL " + e.Message); return 2; }
    }
}
