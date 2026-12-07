using System;
using System.Drawing;
using System.Windows.Forms;

namespace CodexRateMonitorNative
{
    internal sealed class HudAppearancePanel : UserControl
    {
        internal readonly ComboBox Theme = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "外观主题" };
        internal readonly ComboBox Fallback = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "自适应回退主题" };
        internal readonly ComboBox Corner = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "悬浮位置" };
        internal readonly ComboBox TiboLanguage = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "TIBO 情报语言", AccessibleDescription = "中文为本地摘要；完整原文可在托盘的查看TIBO来源中阅读。" };
        internal readonly TrackBar OpacitySlider;
        internal readonly TrackBar ScaleSlider;
        internal readonly NumericUpDown FontSizeBox;
        internal readonly CheckBox StarsBox;
        internal HudAppearancePanel(GuardSettings copy, Action preview)
        {
            AutoScaleMode = AutoScaleMode.Dpi; AutoScaleDimensions = new SizeF(96, 96);
            Dock = DockStyle.Top; Height = 338; Padding = new Padding(12, 8, 12, 8);
            var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 9 };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 114)); table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int height in new[] { 28, 28, 48, 52, 52, 28, 28, 28, 28 }) table.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            Theme.Items.AddRange(new object[] { "星际霓虹", "星雾轻透", "星空自适应", "清晰对比", "蓝晶面板", "月白面板" }); Theme.SelectedItem = copy.ColorScheme;
            Fallback.Items.AddRange(new object[] { "星际霓虹", "星雾轻透", "清晰对比", "蓝晶面板", "月白面板" }); Fallback.SelectedItem = copy.AdaptiveFallbackScheme;
            var hint = new Label { Dock = DockStyle.Fill, AutoSize = false, ForeColor = SystemColors.GrayText };
            Action describe = delegate {
                Fallback.Enabled = copy.ColorScheme == "星空自适应";
                hint.Text = copy.ColorScheme == "星空自适应" ? "明暗背景自动调节文字对比度；读取失败用回退主题。\n每5秒少量像素采样，不保存、不上传。" : copy.ColorScheme == "蓝晶面板" ? "深蓝半透明面板、冰蓝点缀，信息分组清楚。" : copy.ColorScheme == "月白面板" ? "月白半透明面板、深色文字与柔紫点缀。" : copy.ColorScheme == "清晰对比" ? "明亮文字与深色细边，适合明亮、花纹较多的壁纸。" : copy.ColorScheme == "星际霓虹" ? "青紫微光与细轮廓，复杂背景更清楚。" : "淡银蓝与柔紫灰，无粗描边，适合长期悬浮。";
            };
            Theme.SelectedIndexChanged += delegate {
                copy.ColorScheme = (string)Theme.SelectedItem;
                if (copy.ColorScheme != "星空自适应") { copy.AdaptiveFallbackScheme = copy.ColorScheme; Fallback.SelectedItem = copy.ColorScheme; }
                describe(); preview();
            };
            Fallback.SelectedIndexChanged += delegate { copy.AdaptiveFallbackScheme = (string)Fallback.SelectedItem; preview(); };
            table.Controls.Add(Label("外观主题"), 0, 0); table.Controls.Add(Theme, 1, 0);
            table.Controls.Add(Label("回退主题"), 0, 1); table.Controls.Add(Fallback, 1, 1);
            table.Controls.Add(hint, 0, 2); table.SetColumnSpan(hint, 2);
            OpacitySlider = Slider(15, 100, (int)Math.Round(copy.Opacity * 100));
            ScaleSlider = Slider(70, 200, (int)Math.Round(copy.Scale * 100));
            table.Controls.Add(Label("整体显示强度"), 0, 3);
            table.Controls.Add(SliderRow(OpacitySlider, delegate { copy.Opacity = OpacitySlider.Value / 100.0; preview(); }), 1, 3);
            table.Controls.Add(Label("UI缩放"), 0, 4);
            table.Controls.Add(SliderRow(ScaleSlider, delegate { copy.Scale = ScaleSlider.Value / 100.0; preview(); }), 1, 4);
            FontSizeBox = new NumericUpDown { Dock = DockStyle.Fill, Minimum = 9, Maximum = 18, DecimalPlaces = 1, Increment = .5m, Value = (decimal)copy.FontSize, AccessibleName = "字体大小" };
            FontSizeBox.ValueChanged += delegate { copy.FontSize = (double)FontSizeBox.Value; preview(); };
            table.Controls.Add(Label("字体大小"), 0, 5); table.Controls.Add(FontSizeBox, 1, 5);
            StarsBox = new CheckBox { Dock = DockStyle.Fill, Text = "星轨微光", Checked = copy.Stars, AccessibleName = "星轨微光" };
            StarsBox.CheckedChanged += delegate { copy.Stars = StarsBox.Checked; preview(); };
            table.Controls.Add(StarsBox, 1, 6);
            TiboLanguage.Items.AddRange(new object[] { "中文", "原文" });
            TiboLanguage.SelectedItem = copy.TiboLanguage == "原文" ? "原文" : "中文";
            TiboLanguage.SelectedIndexChanged += delegate { copy.TiboLanguage = (string)TiboLanguage.SelectedItem; preview(); };
            table.Controls.Add(Label("TIBO 情报语言"), 0, 7); table.Controls.Add(TiboLanguage, 1, 7);
            Corner.Items.AddRange(new object[] { "左上角", "右上角" }); Corner.SelectedItem = copy.AnchorCorner;
            Corner.SelectedIndexChanged += delegate { copy.AnchorCorner = (string)Corner.SelectedItem; preview(); };
            table.Controls.Add(Label("悬浮位置"), 0, 8); table.Controls.Add(Corner, 1, 8);
            Controls.Add(table); describe();
        }
        private static Label Label(string text) { return new Label { Dock = DockStyle.Fill, Text = text, TextAlign = ContentAlignment.MiddleLeft }; }
        private static TrackBar Slider(int min, int max, int value) { return new TrackBar { Dock = DockStyle.Fill, Minimum = min, Maximum = max, Value = Math.Max(min, Math.Min(max, value)), TickStyle = TickStyle.None, SmallChange = 1, LargeChange = 5 }; }
        private static Control SliderRow(TrackBar slider, Action changed)
        {
            var row = new Panel { Dock = DockStyle.Fill };
            var percent = new Label { Text = slider.Value + "%", Dock = DockStyle.Right, Width = 44, TextAlign = ContentAlignment.MiddleRight };
            slider.ValueChanged += delegate { percent.Text = slider.Value + "%"; changed(); };
            row.Controls.Add(slider); row.Controls.Add(percent); return row;
        }
    }
}
