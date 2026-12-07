using System;
using System.Drawing;
using System.Windows.Forms;
using CodexRateMonitorNative;

internal static class HudSettingsProbe
{
    [STAThread] public static void Main()
    {
        try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { Native.SetProcessDPIAware(); }
        Application.EnableVisualStyles();
        var settings = new GuardSettings();
        var data = new HudData { Quota = new RateSnapshot { Primary = new WindowUsage { UsedPercent = 28 }, Secondary = new WindowUsage { UsedPercent = 11 } }, ResetCount = 2, Tone = HudTone.Green };
        using (var hud = new StarHud(settings))
        using (var form = new Form { Text = "Quota Guard · 外观设置验证（模拟数据）", Font = new Font("Segoe UI",9), AutoScaleDimensions = new SizeF(96,96), AutoScaleMode = AutoScaleMode.Dpi, Size = new Size(500,710), StartPosition = FormStartPosition.CenterScreen }) {
            var handle = hud.Handle; hud.Show(); hud.UpdateData(data,settings);
            var grid = new PropertyGrid { Dock = DockStyle.Fill, SelectedObject = settings, ToolbarVisible = false };
            var appearance = new HudAppearancePanel(settings, delegate { hud.UpdateData(data,settings); });
            var close = new Button { Text = "关闭验证（不保存设置）", Dock = DockStyle.Bottom, Height = 38 };
            close.Click += delegate { form.Close(); };
            form.Controls.Add(grid); form.Controls.Add(appearance); form.Controls.Add(close);
            Application.Run(form);
        }
    }
}
