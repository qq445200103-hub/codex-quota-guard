using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace CodexRateMonitorNative
{
    // Visual-only, bounded sampling. No image buffers, files, network, or business data.
    internal sealed class HudBackdrop
    {
        internal readonly bool[] Bright;
        internal HudBackdrop(bool[] bright) { Bright = bright; }
        internal bool IsBright(float y) { return Bright[Math.Max(0, Math.Min(Bright.Length - 1, (int)(y / StarHud.LogicalHeight * Bright.Length)))]; }
        internal static HudBackdrop Uniform(bool bright) { return new HudBackdrop(new[] { bright, bright, bright, bright, bright, bright, bright }); }
    }

    internal sealed class HudBackgroundSampler
    {
        private DateTime nextSample;
        private Rectangle lastBounds;
        private HudBackdrop last;
        internal HudBackdrop Read(Rectangle bounds)
        {
            DateTime now = DateTime.UtcNow;
            if (now < nextSample && bounds == lastBounds) return last;
            nextSample = now.AddSeconds(5);
            lastBounds = bounds;
            IntPtr dc = Native.GetDC(IntPtr.Zero);
            if (dc == IntPtr.Zero) return last = null;
            try {
                var bright = new bool[7];
                for (int row = 0; row < bright.Length; row++) {
                    double luminance = 0;
                    double first = 0;
                    // The six-pixel side margins are always transparent, even with stars enabled.
                    for (int side = 0; side < 2; side++) {
                        uint rgb = GetPixel(dc, bounds.Left + (side == 0 ? 3 : bounds.Width - 4), bounds.Top + (int)((row + .5) * bounds.Height / bright.Length));
                        if (rgb == uint.MaxValue) return last = null;
                        var color = Color.FromArgb((int)(rgb & 255), (int)((rgb >> 8) & 255), (int)((rgb >> 16) & 255));
                        double value = HudPalette.Luminance(color);
                        if (side == 0) first = value;
                        else if (Math.Abs(first - value) > .55) return last = null;
                        luminance += value / 2;
                    }
                    // Hysteresis prevents visual flicker around the switch threshold.
                    bright[row] = luminance > .48 || (last != null && last.Bright[row] && luminance > .34);
                }
                return last = new HudBackdrop(bright);
            } catch { return last = null; }
            finally { Native.ReleaseDC(IntPtr.Zero, dc); }
        }
        [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);
    }

    internal sealed class HudPalette
    {
        private readonly HudBackdrop backdrop;
        internal readonly bool Neon;
        internal readonly bool HighContrast;
        internal readonly bool Panel;
        internal readonly bool LightPanel;
        internal HudPalette(GuardSettings settings, HudBackdrop sampled)
        {
            backdrop = settings.ColorScheme == "星空自适应" ? sampled : null;
            string fixedTheme = settings.ColorScheme == "星空自适应" ? settings.AdaptiveFallbackScheme : settings.ColorScheme;
            Neon = fixedTheme == "星际霓虹";
            HighContrast = backdrop == null && fixedTheme == "清晰对比";
            Panel = backdrop == null && (fixedTheme == "蓝晶面板" || fixedTheme == "月白面板");
            LightPanel = Panel && fixedTheme == "月白面板";
        }
        internal Color PanelTop { get { return LightPanel ? Color.FromArgb(246, 248, 254) : Color.FromArgb(22, 37, 61); } }
        internal Color PanelBottom { get { return LightPanel ? Color.FromArgb(228, 234, 246) : Color.FromArgb(12, 24, 42); } }
        internal Color Accent { get { return LightPanel ? Color.FromArgb(92, 105, 165) : Color.FromArgb(132, 193, 247); } }
        internal bool Outline { get { return backdrop == null && (Neon || HighContrast); } }
        internal Color Text(float y, bool secondary)
        {
            if (Panel) return LightPanel ? (secondary ? Color.FromArgb(77, 91, 116) : Color.FromArgb(30, 42, 63)) : (secondary ? Color.FromArgb(172, 190, 215) : Color.FromArgb(236, 244, 255));
            if (HighContrast) return secondary ? Color.FromArgb(235, 242, 255) : Color.White;
            if (backdrop != null) return backdrop.IsBright(y) ? (secondary ? Color.FromArgb(64, 73, 94) : Color.FromArgb(33, 43, 63)) : (secondary ? Color.FromArgb(164, 177, 204) : Color.FromArgb(211, 222, 241));
            return secondary ? (Neon ? Color.FromArgb(162, 163, 203) : Color.FromArgb(139, 151, 179)) : (Neon ? Color.FromArgb(169, 201, 231) : Color.FromArgb(187, 198, 217));
        }
        internal Color State(HudTone tone, float y)
        {
            if (Panel) {
                switch (tone) {
                    case HudTone.Red: return LightPanel ? Color.FromArgb(183, 37, 61) : Color.FromArgb(255, 119, 139);
                    case HudTone.Yellow: return LightPanel ? Color.FromArgb(133, 84, 9) : Color.FromArgb(247, 205, 130);
                    case HudTone.Gray: return LightPanel ? Color.FromArgb(82, 93, 111) : Color.FromArgb(185, 197, 216);
                    default: return LightPanel ? Color.FromArgb(20, 104, 76) : Color.FromArgb(120, 221, 184);
                }
            }
            if (HighContrast) {
                switch (tone) {
                    case HudTone.Red: return Color.FromArgb(255, 100, 123);
                    case HudTone.Yellow: return Color.FromArgb(255, 224, 135);
                    case HudTone.Gray: return Color.FromArgb(220, 225, 234);
                    default: return Color.FromArgb(162, 255, 207);
                }
            }
            bool dark = backdrop != null && backdrop.IsBright(y);
            switch (tone) {
                case HudTone.Red: return dark ? Color.FromArgb(167, 38, 63) : Color.FromArgb(239, 127, 151);
                case HudTone.Yellow: return dark ? Color.FromArgb(126, 89, 12) : Color.FromArgb(226, 195, 127);
                case HudTone.Gray: return dark ? Color.FromArgb(74, 80, 92) : Color.FromArgb(166, 175, 194);
                default: return dark ? Color.FromArgb(29, 106, 74) : Color.FromArgb(144, 205, 177);
            }
        }
        internal static double Luminance(Color c)
        {
            return .2126 * Linear(c.R) + .7152 * Linear(c.G) + .0722 * Linear(c.B);
        }
        private static double Linear(byte channel) { double v = channel / 255.0; return v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4); }
    }
}
