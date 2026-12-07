using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using CodexRateMonitorNative;
internal static class DesktopProbe {
    private delegate bool EnumCallback(IntPtr h,IntPtr param);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumCallback cb,IntPtr p);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h,int index);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Native.POINT p);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h,out RECT r);
    [DllImport("user32.dll")] private static extern int GetWindowText(IntPtr h,StringBuilder b,int n);
    [StructLayout(LayoutKind.Sequential)] private struct RECT {public int L,T,R,B;}
    [STAThread] public static int Main() {
        var processes=Process.GetProcessesByName("CodexQuotaGuard"); if(processes.Length!=1) return 1;
        IntPtr window=IntPtr.Zero;
        EnumWindows(delegate(IntPtr h,IntPtr p) { uint pid; GetWindowThreadProcessId(h,out pid); var title=new StringBuilder(100); GetWindowText(h,title,100); if(pid==processes[0].Id && title.ToString().Contains("HUD")) window=h; return true; },IntPtr.Zero);
        if(window==IntPtr.Zero) return 2;
        int style=GetWindowLong(window,-20); bool flags=(style & (0x80000|0x20|0x80|0x08000000|8))==(0x80000|0x20|0x80|0x08000000|8);
        RECT rect; GetWindowRect(window,out rect); var point=new Native.POINT {x=(rect.L+rect.R)/2,y=rect.T+40}; bool through=WindowFromPoint(point)!=window;
        var bounds=System.Windows.Forms.Screen.FromHandle(window).WorkingArea;
        bool placed=rect.L>=bounds.Left && rect.R<=bounds.Right && rect.T>=bounds.Top && rect.B<=bounds.Bottom && rect.R>=bounds.Right-100;
        var before=GetForegroundWindow();
        using(var hud=new StarHud(new GuardSettings())) { hud.Show(); hud.UpdateData(new HudData {Quota=new RateSnapshot {Primary=new WindowUsage {UsedPercent=10,WindowDurationMins=300},Secondary=new WindowUsage {UsedPercent=20,WindowDurationMins=10080}}},new GuardSettings()); System.Windows.Forms.Application.DoEvents(); }
        bool noFocus=before==GetForegroundWindow();
        Console.WriteLine("REAL HUD: styles="+flags+" (0x"+style.ToString("X")+"), native-click-through="+through+", top-right="+placed+", no-focus="+noFocus+", bounds="+rect.L+","+rect.T+","+(rect.R-rect.L)+","+(rect.B-rect.T));
        Console.WriteLine("Memory MB="+processes[0].WorkingSet64/1048576.0);
        return flags && through && placed && noFocus ? 0 : 3;
    }
}
