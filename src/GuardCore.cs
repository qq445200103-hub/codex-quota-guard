using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace CodexRateMonitorNative
{
    internal static class LocalStore
    {
        private static readonly object Writes = new object();
        public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexQuotaGuard");
        public static JavaScriptSerializer Json { get { return new JavaScriptSerializer { MaxJsonLength = 4194304 }; } }
        public static void Save(string path, object value)
        {
            string serialized = Json.Serialize(value);
            lock(Writes) {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try {
                    byte[] bytes = new System.Text.UTF8Encoding(false).GetBytes(serialized);
                    using(var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { stream.Write(bytes,0,bytes.Length); stream.Flush(true); }
                    for(int attempt=0;;attempt++) {
                        try { if(File.Exists(path)) File.Replace(temp,path,null); else File.Move(temp,path); break; }
                        catch(IOException) { if(attempt>=2)throw; System.Threading.Thread.Sleep(25*(attempt+1)); }
                    }
                } finally { if(File.Exists(temp))try{File.Delete(temp);}catch{} }
            }
        }
        public static T Load<T>(string path) where T : class, new()
        {
            try { return Json.Deserialize<T>(File.ReadAllText(path)) ?? new T(); }
            catch { return new T(); }
        }
    }

    internal sealed class GuardSettings
    {
        [Category("悬浮显示"), DisplayName("显示器编号（0为主屏）")] public int MonitorIndex { get; set; }
        [Category("悬浮显示"), DisplayName("距停靠边缘（像素）")] public int RightOffset { get; set; }
        [Category("悬浮显示"), DisplayName("距顶部（像素）")] public int TopOffset { get; set; }
        [Browsable(false)] public string AnchorCorner { get; set; }
        [Browsable(false)] public double Opacity { get; set; }
        [Browsable(false)] public string ColorScheme { get; set; }
        [Browsable(false)] public string AdaptiveFallbackScheme { get; set; }
        [Browsable(false)] public double Scale { get; set; }
        [Browsable(false)] public double FontSize { get; set; }
        [Browsable(false)] public bool Stars { get; set; }
        [Browsable(false)] public string TiboLanguage { get; set; }
        [Category("刷新"), DisplayName("额度刷新间隔（秒）")] public int RefreshSeconds { get; set; }
        [Category("刷新"), DisplayName("启用TIBO情报")] public bool TiboEnabled { get; set; }
        [Category("刷新"), DisplayName("情报刷新间隔（分钟）")] public int TiboRefreshMinutes { get; set; }
        [Category("警报"), DisplayName("快速下降窗口（分钟）")] public int RapidWindowMinutes { get; set; }
        [Category("警报"), DisplayName("快速下降门槛（百分点）")] public double RapidDropPoints { get; set; }
        [Category("警报"), DisplayName("个人基线异常倍数")] public double AdaptiveMultiplier { get; set; }
        [Category("警报"), DisplayName("自适应最小下降（百分点）")] public double AdaptiveMinDrop { get; set; }
        [Category("警报"), DisplayName("预计耗尽预警（分钟）")] public int ExhaustionMinutes { get; set; }
        [Category("警报"), DisplayName("低额度门槛（百分比）")] public double LowQuotaPercent { get; set; }
        [Category("警报"), DisplayName("Windows通知")] public bool Notifications { get; set; }
        [Category("警报"), DisplayName("通知冷却（分钟）")] public int NotificationCooldownMinutes { get; set; }
        [Category("警报"), DisplayName("已确认全局重置预警（分钟）")] public int ResetWarningMinutes { get; set; }
        [Category("任务建议"), DisplayName("任务周额度消耗门槛")] public double TaskDropPoints { get; set; }
        [Category("任务建议"), DisplayName("任务最短运行（分钟）")] public int TaskMinutes { get; set; }
        [Category("任务建议"), DisplayName("无进展观察（分钟）")] public int NoProgressMinutes { get; set; }
        [Browsable(false)] public bool AutoInterrupt { get; set; }
        [Browsable(false)] public int HistoryDays { get; set; }
        public GuardSettings()
        {
            RightOffset = 24; TopOffset = 24; AnchorCorner = "右上角"; Opacity = .35; ColorScheme = "星际霓虹"; Scale = 1; FontSize = 11; Stars = true;
            AdaptiveFallbackScheme = "星际霓虹";
            RefreshSeconds = 60; TiboEnabled = true; TiboRefreshMinutes = 15;
            TiboLanguage = "中文";
            RapidWindowMinutes = 5; RapidDropPoints = 3; AdaptiveMultiplier = 3; AdaptiveMinDrop = 1;
            ExhaustionMinutes = 30; LowQuotaPercent = 10; Notifications = true; NotificationCooldownMinutes = 20; ResetWarningMinutes = 30;
            TaskDropPoints = 5; TaskMinutes = 18; NoProgressMinutes = 8; HistoryDays = 30;
        }
        public void Normalize()
        {
            MonitorIndex = Math.Max(0, MonitorIndex); RightOffset = Math.Max(0, Math.Min(4000, RightOffset)); TopOffset = Math.Max(0, Math.Min(4000, TopOffset));
            Opacity = Clamp(Opacity, .15, 1); Scale = Clamp(Scale, .7, 2); FontSize = Clamp(FontSize, 9, 18);
            if (AnchorCorner != "左上角" && AnchorCorner != "右上角") AnchorCorner = "右上角";
            if (ColorScheme != "星际霓虹" && ColorScheme != "星雾轻透" && ColorScheme != "星空自适应" && ColorScheme != "清晰对比" && ColorScheme != "蓝晶面板" && ColorScheme != "月白面板") ColorScheme = "星际霓虹";
            if (ColorScheme != "星空自适应") AdaptiveFallbackScheme = ColorScheme;
            if (AdaptiveFallbackScheme != "星际霓虹" && AdaptiveFallbackScheme != "星雾轻透" && AdaptiveFallbackScheme != "清晰对比" && AdaptiveFallbackScheme != "蓝晶面板" && AdaptiveFallbackScheme != "月白面板") AdaptiveFallbackScheme = "星际霓虹";
            if (TiboLanguage != "中文" && TiboLanguage != "原文") TiboLanguage = "中文";
            RefreshSeconds = Math.Max(30, Math.Min(3600, RefreshSeconds)); TiboRefreshMinutes = Math.Max(10, Math.Min(120, TiboRefreshMinutes));
            RapidWindowMinutes = Math.Max(1, Math.Min(30, RapidWindowMinutes)); RapidDropPoints = Clamp(RapidDropPoints, .1, 100);
            AdaptiveMultiplier = Clamp(AdaptiveMultiplier, 1.5, 20); AdaptiveMinDrop = Clamp(AdaptiveMinDrop, .1, 100);
            ExhaustionMinutes = Math.Max(1, Math.Min(240, ExhaustionMinutes)); LowQuotaPercent = Clamp(LowQuotaPercent, 0, 50);
            NotificationCooldownMinutes = Math.Max(1, Math.Min(1440, NotificationCooldownMinutes));
            ResetWarningMinutes = Math.Max(1, Math.Min(120, ResetWarningMinutes));
            TaskDropPoints = Clamp(TaskDropPoints, 1, 100); TaskMinutes = Math.Max(1, TaskMinutes); NoProgressMinutes = Math.Max(1, NoProgressMinutes);
            HistoryDays = Math.Max(30, Math.Min(365, HistoryDays)); AutoInterrupt = false;
        }
        private static double Clamp(double v, double a, double b) { return double.IsNaN(v) || double.IsInfinity(v) ? a : Math.Max(a, Math.Min(b, v)); }
        public static string PathName { get { return Path.Combine(LocalStore.Root, "settings.json"); } }
        public static GuardSettings Load() { var s = LocalStore.Load<GuardSettings>(PathName); s.Normalize(); return s; }
        public void Save() { Normalize(); LocalStore.Save(PathName, this); }
    }

    internal enum WorkState { Idle, Working, Waiting, SuspectedHung, Offline }
    internal enum HudTone { Green, Yellow, Red, Gray }
    internal sealed class HudData
    {
        public RateSnapshot Quota;
        public WorkState Work;
        public HudTone Tone;
        public DateTimeOffset? FetchedAt;
        public TimeSpan? QuotaDataAge;
        public TimeSpan? TiboDataAge;
        public string QuotaAgeNotice = "";
        public int? ResetCount;
        public string Alert = "";
        public string TiboTitle = "TIBO 情报 · 暂无信号";
        public string TiboDetail = "暂无确认重置时间";
        public bool TiboResetUrgent;
        public string TiboSummary = "";
        public string Advice = "正常使用，等待公开消息";
    }
    internal static class QuotaTools
    {
        public static double? Remaining(WindowUsage w) { return w == null ? (double?)null : Math.Max(0, Math.Min(100, 100 - w.UsedPercent)); }
        public static double? Minimum(RateSnapshot q)
        {
            if (q == null) return null;
            var a = Remaining(q.Primary); var b = Remaining(q.Secondary);
            return a.HasValue && b.HasValue ? Math.Min(a.Value, b.Value) : a ?? b;
        }
        public static string Percent(double? p) { return p.HasValue ? p.Value.ToString("0", CultureInfo.InvariantCulture) + "%" : "--"; }
        public static string StateText(WorkState s)
        {
            switch(s) { case WorkState.Working: return "工作中"; case WorkState.Waiting: return "等待"; case WorkState.SuspectedHung: return "疑似卡住"; case WorkState.Offline: return "离线"; default: return "空闲"; }
        }
        public static string ResetTime(WindowUsage w, bool weekly)
        {
            if (w == null || !w.ResetsAt.HasValue) return "重置时间未知";
            try {
                var when = DateTimeOffset.FromUnixTimeSeconds(w.ResetsAt.Value).ToLocalTime();
                return when.ToString(weekly ? "M月d日 HH:mm" : "HH:mm", CultureInfo.GetCultureInfo("zh-CN"));
            } catch { return "重置时间未知"; }
        }
    }
}
