using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CodexRateMonitorNative;

// Isolated simulated HUD; never starts app-server, consumes quota, or saves user settings.
internal static class HudVisualProbe
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int index);
    [STAThread] public static int Main(string[] args)
    {
        try {
            try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { Native.SetProcessDPIAware(); }
            Application.EnableVisualStyles();
            string directory = args.Length > 0 ? args[0] : "work/visual-new"; Directory.CreateDirectory(directory);
            var area = Screen.PrimaryScreen.WorkingArea;
            var q = new RateSnapshot {
                Primary = new WindowUsage { UsedPercent = 28, WindowDurationMins = 300, ResetsAt = DateTimeOffset.UtcNow.AddHours(2).ToUnixTimeSeconds() },
                Secondary = new WindowUsage { UsedPercent = 11, WindowDurationMins = 10080, ResetsAt = DateTimeOffset.UtcNow.AddDays(4).ToUnixTimeSeconds() }
            };
            var data = new HudData { Quota = q, Tone = HudTone.Green, ResetCount = 2, Work = WorkState.Idle, FetchedAt = DateTimeOffset.UtcNow, TiboTitle = "TIBO 情报 · 暂无信号", TiboDetail = "暂无确认重置时间", Advice = "正常使用，等待公开消息" };
            using (var wall = new Form { Text = "Quota Guard · HUD视觉验证（模拟数据）", FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = true, StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(area.Right - 620, area.Top, 620, Math.Min(700, area.Height)), BackColor = Color.FromArgb(14, 20, 34) }) {
                wall.Show(); Application.DoEvents();
                // A visible control window is used only as a temporary backdrop; the wallpaper stays untouched.
                foreach (bool bright in new[] { false, true }) foreach (string theme in new[] { "星际霓虹", "星雾轻透", "星空自适应" }) {
                    wall.BackColor = bright ? Color.FromArgb(245, 246, 249) : Color.FromArgb(14, 20, 34); wall.Refresh(); Application.DoEvents();
                    var config = new GuardSettings { ColorScheme = theme, Opacity = 1, Stars = true };
                    IntPtr before = GetForegroundWindow();
                    using (var hud = new StarHud(config)) {
                        var handle = hud.Handle;
                        hud.Show(); hud.UpdateData(data, config); Application.DoEvents();
                        System.Threading.Thread.Sleep(100);
                        int style = GetWindowLong(hud.Handle, -20);
                        bool flags = (style & (0x80000 | 0x20 | 0x80 | 0x08000000 | 8)) == (0x80000 | 0x20 | 0x80 | 0x08000000 | 8);
                        if (!flags) throw new Exception("Window style regression: style=0x"+style.ToString("X"));
                        string name = (bright ? "light-" : "dark-") + theme + ".png";
                        using (var screen = new Bitmap(hud.Width, hud.Height)) using (var g = Graphics.FromImage(screen)) {
                            // User-requested validation screenshot of this small controlled region only.
                            g.CopyFromScreen(hud.Left, hud.Top, 0, 0, screen.Size); screen.Save(Path.Combine(directory, name), ImageFormat.Png);
                        }
                        Console.WriteLine("SCREENSHOT " + name + " native-flags=" + flags + " HUD-not-foreground="+(GetForegroundWindow()!=hud.Handle) + " foreground-unchanged="+(before==GetForegroundWindow()));
                    }
                }
                using (var hud = new StarHud(new GuardSettings { ColorScheme = "星空自适应", Opacity = 1 })) {
                    hud.Show();
                    foreach (HudTone tone in Enum.GetValues(typeof(HudTone))) {
                        data.Tone = tone; data.Work = tone == HudTone.Yellow ? WorkState.Working : WorkState.Idle;
                        data.Quota.Secondary.UsedPercent = tone == HudTone.Gray ? 98 : 11;
                        var config = new GuardSettings { ColorScheme = "星空自适应", Opacity = 1 };
                        hud.UpdateData(data, config); Application.DoEvents();
                        using (var image = new Bitmap(hud.Width, hud.Height)) using (var g = Graphics.FromImage(image)) { g.CopyFromScreen(hud.Left,hud.Top,0,0,image.Size); image.Save(Path.Combine(directory,"state-"+tone+".png"),ImageFormat.Png); }
                    }
                }
            }
            return 0;
        } catch (Exception e) { Console.WriteLine("VISUAL FAIL " + e.Message); return 1; }
    }
}
