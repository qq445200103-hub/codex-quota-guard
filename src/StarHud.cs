using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CodexRateMonitorNative
{
    // Window flags follow D1NOOO/codex-usage-monitor. Per-pixel drawing is new:
    // the desktop is visible between glyphs; no rectangular background/card.
    internal sealed class StarHud : Form
    {
        private GuardSettings settings;
        private HudData data;
        private float dpi = 1;
        internal const int LogicalWidth = 324;
        internal const int LogicalHeight = 268;
        private readonly HudBackgroundSampler background = new HudBackgroundSampler();
        public StarHud(GuardSettings s)
        {
            settings = s; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false;
            TopMost = true; StartPosition = FormStartPosition.Manual; Text = "Codex 额度哨兵 HUD";
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x08000000 | 0x8; return p; }
        }
        protected override void OnPaint(PaintEventArgs e) { }
        protected override void OnPaintBackground(PaintEventArgs e) { }
        public void ReassertTopmost()
        {
            if(Visible && !IsDisposed) Native.SetWindowPos(Handle,new IntPtr(-1),0,0,0,0,0x1|0x2|0x10);
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84) { m.Result = new IntPtr(-1); return; } // HTTRANSPARENT
            if (m.Msg == 0x21) { m.Result = new IntPtr(3); return; } // MA_NOACTIVATE
            base.WndProc(ref m);
            if ((m.Msg == 0x2E0 || m.Msg == 0x7E) && data != null) UpdateData(data, settings);
        }
        public void UpdateData(HudData value, GuardSettings s)
        {
            data = value; settings = s;
            Screen screen = s.MonitorIndex > 0 && s.MonitorIndex <= Screen.AllScreens.Length
                ? Screen.AllScreens[s.MonitorIndex - 1] : Screen.PrimaryScreen;
            if (Screen.FromHandle(Handle).DeviceName != screen.DeviceName)
                Native.SetWindowPos(Handle, new IntPtr(-1), s.AnchorCorner == "左上角" ? screen.WorkingArea.Left + 24 : screen.WorkingArea.Right - 310, screen.WorkingArea.Top + 24, 0, 0, 0x1 | 0x10);
            try { dpi = Native.GetDpiForWindow(Handle) / 96f; } catch { using (Graphics g = CreateGraphics()) dpi = g.DpiX / 96f; }
            float scale = dpi * (float)s.Scale * (float)(s.FontSize / 11);
            scale = Math.Min(scale, Math.Min(screen.WorkingArea.Width / (float)LogicalWidth, screen.WorkingArea.Height / (float)LogicalHeight));
            Size = new Size((int)(LogicalWidth * scale), (int)(LogicalHeight * scale));
            Location = Position(screen.WorkingArea, Size, s, dpi);
            HudBackdrop sampled = s.ColorScheme == "星空自适应" ? background.Read(Bounds) : null;
            using (Bitmap bitmap = Render(data, s, scale, sampled))
            {
                ApplyBitmap(bitmap, data.Tone == HudTone.Red ? (byte)Math.Max(210, s.Opacity * 255) : (byte)(s.Opacity * 255));
            }
            Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10);
        }
        internal static Point Position(Rectangle area, Size size, GuardSettings s, float dpi)
        {
            int horizontal = (int)(s.RightOffset * dpi), vertical = (int)(s.TopOffset * dpi);
            int x = s.AnchorCorner == "左上角" ? area.Left + horizontal : area.Right - size.Width - horizontal;
            int y = area.Top + vertical;
            return new Point(Math.Max(area.Left, Math.Min(area.Right - size.Width, x)), Math.Max(area.Top, Math.Min(area.Bottom - size.Height, y)));
        }
        internal static Bitmap Render(HudData d, GuardSettings s, float scale, HudBackdrop sampled = null)
        {
            Bitmap b = new Bitmap((int)(LogicalWidth * scale), (int)(LogicalHeight * scale), PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(b))
            using (Font small = new Font("Segoe UI", 11, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font regular = new Font("Segoe UI", 12, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font number = new Font("Segoe UI Light", 35, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                g.Clear(Color.Transparent); g.ScaleTransform(scale, scale);
                g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                // Grayscale antialiasing works on alpha surfaces; ClearType would add color fringes.
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                var palette = new HudPalette(s, sampled);
                if (palette.Panel) DrawPanel(g, palette);
                if (s.Stars) DrawStars(g, palette);
                var minimum = QuotaTools.Minimum(d.Quota);
                using (var track = new Pen(Color.FromArgb(55, palette.Text(42, true)), 1.3f)) g.DrawEllipse(track, 23, 20, 44, 44);
                if (minimum.HasValue && minimum > 0) {
                    using (var arc = new Pen(palette.State(d.Tone, 42), d.Tone == HudTone.Red ? 2.1f : 1.5f)) {
                        arc.StartCap = arc.EndCap = LineCap.Round;
                        g.DrawArc(arc, 23, 20, 44, 44, -90, (float)(minimum.Value * 3.6));
                    }
                }
                Draw(g, palette, "剩余用量", small, palette.Panel ? palette.Accent : palette.Text(18, false), new RectangleF(88, 10, 220, 19));
                Draw(g, palette, QuotaTools.Percent(minimum), number, palette.State(d.Tone, 44), new RectangleF(84, 27, 220, 45));
                using (var line = new Pen(Color.FromArgb(42, palette.Text(77, true)), .6f)) g.DrawLine(line, 18, 77, 306, 77);
                var q = d.Quota;
                DrawQuotaRow(g, palette, d.Tone, "5小时", q == null ? null : q.Primary, false, 85, regular, small);
                DrawQuotaRow(g, palette, d.Tone, "周额度", q == null ? null : q.Secondary, true, 111, regular, small);
                string credits = "✦ 可用重置 ×" + (d.ResetCount.HasValue ? d.ResetCount.Value.ToString() : "--");
                Draw(g, palette, credits, small, palette.Text(147, true), new RectangleF(18, 139, 288, 19));
                using (var line = new Pen(Color.FromArgb(45, palette.Text(164, true)), .6f)) g.DrawLine(line, 18, 164, 306, 164);
                string summary = TiboHudSummary.Display(d);
                Color summaryColor = d.TiboResetUrgent ? palette.State(HudTone.Red, 199) : palette.Text(199, true);
                // One sentence may wrap within the existing intelligence area; other HUD states stay independent.
                Draw(g, palette, "✦ TIBO 情报 · " + summary, small, summaryColor, new RectangleF(18, 174, 288, 49), StringAlignment.Near, true);
                Draw(g, palette, string.IsNullOrEmpty(d.QuotaAgeNotice) ? d.Advice : d.QuotaAgeNotice, small, palette.Text(237, true), new RectangleF(18, 230, 288, 17));
                string footer = QuotaTools.StateText(d.Work) + " · " + (string.IsNullOrEmpty(d.Alert) ? "刷新 " + (d.FetchedAt.HasValue ? d.FetchedAt.Value.ToLocalTime().ToString("HH:mm:ss") : "--") : d.Alert);
                Draw(g, palette, footer, small, string.IsNullOrEmpty(d.Alert) ? palette.Text(257, true) : palette.State(d.Tone, 257), new RectangleF(18, 248, 288, 18));
            }
            return b;
        }
        private static GraphicsPath Rounded(RectangleF r, float radius)
        {
            float d=radius*2;var path=new GraphicsPath();
            path.AddArc(r.Left,r.Top,d,d,180,90);path.AddArc(r.Right-d,r.Top,d,d,270,90);
            path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.Left,r.Bottom-d,d,d,90,90);path.CloseFigure();return path;
        }
        private static void DrawPanel(Graphics g, HudPalette palette)
        {
            var bounds=new RectangleF(7,3,310,261);
            using(var path=Rounded(bounds,14))
            using(var fill=new LinearGradientBrush(bounds,Color.FromArgb(238,palette.PanelTop),Color.FromArgb(238,palette.PanelBottom),90))
            using(var border=new Pen(Color.FromArgb(110,palette.Accent),.7f)) { g.FillPath(fill,path);g.DrawPath(border,path); }
            foreach(float y in new[]{83f,109f})using(var path=Rounded(new RectangleF(13,y,298,24),6))
            using(var fill=new SolidBrush(Color.FromArgb(palette.LightPanel?31:17,palette.LightPanel?Color.White:palette.Accent)))g.FillPath(fill,path);
        }
        private static void DrawQuotaRow(Graphics g, HudPalette palette, HudTone tone, string label, WindowUsage window, bool weekly, float y, Font regular, Font small)
        {
            Draw(g, palette, label, regular, palette.Text(y + 8, false), new RectangleF(18, y, 59, 20));
            double? remaining = QuotaTools.Remaining(window);
            using (var track = new Pen(Color.FromArgb(48, palette.Text(y + 10, true)), 2.2f)) { track.StartCap = track.EndCap = LineCap.Round; g.DrawLine(track, 84, y + 11, 142, y + 11); }
            if (remaining.HasValue && remaining > 0) using (var bar = new Pen(Color.FromArgb(185, palette.State(tone, y + 10)), 2.2f)) { bar.StartCap = bar.EndCap = LineCap.Round; g.DrawLine(bar, 84, y + 11, 84 + (float)(58 * remaining.Value / 100), y + 11); }
            Draw(g, palette, QuotaTools.Percent(remaining), regular, palette.State(tone, y + 8), new RectangleF(154, y, 46, 20), StringAlignment.Far);
            Draw(g, palette, QuotaTools.ResetTime(window, weekly), small, palette.Text(y + 8, true), new RectangleF(209, y + 1, 97, 20), StringAlignment.Far);
        }
        private static void DrawStars(Graphics g, HudPalette palette)
        {
            using (var orbit = new Pen(Color.FromArgb(palette.Neon ? 42 : 24, palette.Text(40, true)), .5f)) {
                g.DrawArc(orbit, 12, 9, 70, 70, 186, 103);
                g.DrawArc(orbit, 256, 145, 52, 68, -72, 98);
            }
            using (var star = new SolidBrush(Color.FromArgb(palette.Neon ? 105 : 55, palette.Text(40, false)))) {
                g.FillEllipse(star, 15, 31, 1.4f, 1.4f); g.FillEllipse(star, 58, 10, 1.3f, 1.3f);
                g.FillEllipse(star, 304, 189, 1.3f, 1.3f);
            }
        }
        private static void Draw(Graphics g, HudPalette palette, string text, Font font, Color color, RectangleF rect, StringAlignment align = StringAlignment.Near, bool wrap = false)
        {
            text = text ?? "";
            // Explicit Windows CJK fallback avoids GDI+ selecting a thin bitmap-style fallback.
            bool chinese = false; foreach (char c in text) if (c >= '\u2e80' && c <= '\uffef') { chinese = true; break; }
            using (var fallback = chinese ? new Font("Microsoft YaHei UI", font.Size, font.Style, GraphicsUnit.Pixel) : null)
            using (var brush = new SolidBrush(color))
            using (var outline = new SolidBrush(palette.HighContrast ? Color.FromArgb(235, 8, 14, 24) : Color.FromArgb(70, 22, 30, 47)))
            using (var f = new StringFormat { Alignment = align, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = wrap ? 0 : StringFormatFlags.NoWrap })
            {
                // Subpixel contour, rather than a broad black stroke.
                if (palette.Outline) for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++) {
                    if (x == 0 && y == 0 || !palette.HighContrast && (x == 0 || y == 0)) continue;
                    var haloRect = rect; haloRect.Offset(x * (palette.HighContrast ? .9f : .35f), y * (palette.HighContrast ? .9f : .35f));
                    g.DrawString(text, fallback ?? font, outline, haloRect, f);
                }
                g.DrawString(text, fallback ?? font, brush, rect, f);
            }
        }
        private void ApplyBitmap(Bitmap b, byte opacity)
        {
            IntPtr screen = Native.GetDC(IntPtr.Zero), memory = Native.CreateCompatibleDC(screen);
            IntPtr hBitmap = b.GetHbitmap(Color.FromArgb(0)), previous = Native.SelectObject(memory, hBitmap);
            try {
                var size = new Native.SIZE { cx = b.Width, cy = b.Height }; var source = new Native.POINT();
                var destination = new Native.POINT { x = Left, y = Top }; var blend = new Native.BLEND { Alpha = opacity, Format = 1 };
                if (!Native.UpdateLayeredWindow(Handle, screen, ref destination, ref size, memory, ref source, 0, ref blend, 2))
                    DiagnosticLog.Write("hud-draw-failed", null);
            } finally { Native.SelectObject(memory, previous); Native.DeleteObject(hBitmap); Native.DeleteDC(memory); Native.ReleaseDC(IntPtr.Zero, screen); }
        }
    }
    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLEND { public byte Op, Flags, Alpha, Format; }
        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr h);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dc, ref POINT dest, ref SIZE size, IntPtr src, ref POINT point, uint key, ref BLEND blend, uint flags);
    }
}
