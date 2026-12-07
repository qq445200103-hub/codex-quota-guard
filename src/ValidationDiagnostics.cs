using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace CodexRateMonitorNative
{
    internal static class DataFreshness
    {
        public static TimeSpan? Age(DateTimeOffset? updated, DateTimeOffset now)
        {
            if (!updated.HasValue || updated > now.AddMinutes(1)) return null;
            return now > updated ? now - updated.Value : TimeSpan.Zero;
        }
        public static TimeSpan? TiboAge(TiboSnapshot s, DateTimeOffset now)
        {
            DateTimeOffset at;
            return DateTimeOffset.TryParse(s.CollectedAt, out at) ? Age(at, now) : null;
        }
        public static bool TiboDelayed(TiboSnapshot s, DateTimeOffset now)
        {
            var age = TiboAge(s, now); return !age.HasValue || age > TimeSpan.FromMinutes(60);
        }
        public static void Apply(HudData d, TiboSnapshot s, bool enabled, DateTimeOffset now)
        {
            d.QuotaDataAge = Age(d.FetchedAt, now); d.TiboDataAge = TiboAge(s, now);
            d.QuotaAgeNotice = d.QuotaDataAge > TimeSpan.FromMinutes(5) ? "额度数据可能过期" : "";
            if (enabled && TiboDelayed(s, now)) {
                d.TiboTitle = "TIBO 情报 · 更新延迟"; d.TiboDetail = "TIBO 情报更新延迟";
                d.TiboSummary = "情报更新延迟，缓存仅供参考。";
                d.Advice = "缓存仅供参考 · 等待成功更新";
            }
        }
    }
    internal static class GuardDiagnostics
    {
        private static readonly object gate = new object();
        private static string recentError = "无（本次运行）";
        public static void RecordError(string code)
        {
            string label;
            switch(code) {
                case "quota-timeout": label="额度查询超时"; break;
                case "rate-response-error": label="额度接口返回错误"; break;
                case "refresh-failed": case "app-server-start-failed": case "app-server-candidate-failed": label="额度服务启动或刷新失败"; break;
                case "app-server-read-failed": case "app-server-initialize-error": label="额度服务通信失败"; break;
                case "auth-revoked": label="Codex登录失效"; break;
                case "tibo-source-http-error": case "tibo-source-failed": case "tibo-refresh-failed": label="TIBO来源采集失败"; break;
                case "tibo-cache-write-failed": label="TIBO缓存保存失败"; break;
                case "notice-state-read-failed": case "notice-state-write-failed": label="通知记录读写失败，已暂停不安全发送"; break;
                case "watch-state-read-failed": case "watch-state-write-failed": label="云端心跳记录读写失败"; break;
                case "notice-quota-observe-failed": case "notice-tibo-observe-failed": label="通知事件处理失败"; break;
                case "watch-heartbeat-unconfirmed": label="云端心跳未确认"; break;
                case "history-write-failed": case "change-log-write-failed": label="本地历史或变化日志写入失败"; break;
                case "hud-draw-failed": label="HUD绘制失败"; break;
                case "clipboard-busy": label="剪贴板暂不可用"; break;
                default: return;
            }
            lock(gate) recentError = DateTimeOffset.UtcNow.ToString("o") + " · " + label;
        }
        public static string SourceName(string name)
        {
            return name == "Codex Resets" || name == "Codex Reset Radar" ? name : "未知来源";
        }
        public static string Build(HudData d, bool online, ConsumptionResult rate, TiboSnapshot s, bool tiboEnabled, DateTimeOffset now)
        {
            var q=d.Quota; var a=q==null ? null : q.Primary; var b=q==null ? null : q.Secondary;
            bool oldQuota=DataFreshness.Age(d.FetchedAt,now)>TimeSpan.FromMinutes(5);
            string cached=oldQuota ? "（缓存）" : "";
            var latest=s.Events.Where(e=>e.Time!=DateTimeOffset.MinValue && e.Time<=now).OrderByDescending(e=>e.Time).FirstOrDefault();
            string level=!tiboEnabled ? "已关闭" : DataFreshness.TiboDelayed(s,now) ? "更新延迟" : s.Stale ? "缓存已过期" : s.Conflict ? "来源冲突" : latest==null ? "暂无信号" : TiboPresentation.Label(latest.Type);
            if(tiboEnabled && d.TiboTitle=="TIBO 情报 · 统计预测" && !s.Stale && !DataFreshness.TiboDelayed(s,now)) level="统计预测";
            string sources=string.Join("、",s.Events.Select(e=>SourceName(e.Source)).Distinct().OrderBy(v=>v).ToArray());
            var output=new StringBuilder();
            output.AppendLine("程序版本："+BuildVersion.Value);
            output.AppendLine("Codex app-server："+(online ? "在线" : "离线"));
            output.AppendLine("5小时剩余百分比："+QuotaTools.Percent(QuotaTools.Remaining(a))+cached);
            output.AppendLine("5小时 resetsAt："+(a!=null && a.ResetsAt.HasValue ? a.ResetsAt.Value.ToString(CultureInfo.InvariantCulture) : "未知"));
            output.AppendLine("周额度剩余百分比："+QuotaTools.Percent(QuotaTools.Remaining(b))+cached);
            output.AppendLine("周额度 resetsAt："+(b!=null && b.ResetsAt.HasValue ? b.ResetsAt.Value.ToString(CultureInfo.InvariantCulture) : "未知"));
            output.AppendLine("Reset Credits 数量："+(d.ResetCount.HasValue ? d.ResetCount.Value.ToString(CultureInfo.InvariantCulture) : "未知")+cached);
            output.AppendLine("当前 Codex 状态："+QuotaTools.StateText(d.Work));
            output.AppendLine("HUD 当前状态："+(d.Tone==HudTone.Red ? "红" : d.Tone==HudTone.Gray ? "灰" : d.Tone==HudTone.Yellow ? "黄" : "绿"));
            bool staleRate=!DataFreshness.Age(d.FetchedAt,now).HasValue || DataFreshness.Age(d.FetchedAt,now)>TimeSpan.FromMinutes(3);
            output.AppendLine("当前消耗速度：5小时 "+Speed(staleRate ? null : rate.FiveHourPointsPerMinute)+"；周额度 "+Speed(staleRate ? null : rate.WeeklyPointsPerMinute));
            output.AppendLine("TIBO 情报等级："+level);
            output.AppendLine("TIBO 最新事件时间："+(latest==null ? "未知" : latest.Time.ToUniversalTime().ToString("o")));
            output.AppendLine("TIBO 数据来源："+(sources=="" ? "暂无" : sources));
            DateTimeOffset collected;
            output.AppendLine("TIBO 最后成功更新时间："+(DateTimeOffset.TryParse(s.CollectedAt,out collected) ? collected.ToUniversalTime().ToString("o") : "尚未成功更新"));
            lock(gate) output.AppendLine("最近错误："+recentError);
            return output.ToString();
        }
        private static string Speed(double? value) { return value.HasValue ? value.Value.ToString("0.###",CultureInfo.InvariantCulture)+"百分点/分钟" : "数据不足或过期"; }
    }
    internal sealed class QuotaChangeEvent
    {
        public string Timestamp { get; set; }
        public string Summary { get; set; }
        public string Classification { get; set; }
        public string Evidence { get; set; }
        public string Window { get; set; }
        public double? Before { get; set; }
        public double? After { get; set; }
        public double? Delta { get; set; }
        public long? BeforeReset { get; set; }
        public long? AfterReset { get; set; }
        public string PreviousTimestamp { get; set; }
    }
    internal static class ResetClassifier
    {
        public static string Quota(UsageSample before, UsageSample after, bool weekly, TiboSnapshot intel, DateTimeOffset now)
        {
            long? a=weekly ? before.WeeklyReset : before.FiveHourReset, b=weekly ? after.WeeklyReset : after.FiveHourReset;
            if(a.HasValue && b>a && a<=after.Time.ToUnixTimeSeconds()+60 && a>=before.Time.AddMinutes(-5).ToUnixTimeSeconds()) return "自然周期刷新";
            if(weekly && before.WeeklyRemaining<=20 && after.WeeklyRemaining>=95 && a>after.Time.AddMinutes(5).ToUnixTimeSeconds() && b>after.Time.ToUnixTimeSeconds() &&
                before.ResetCredits.HasValue && after.ResetCredits>=before.ResetCredits && after.Time-before.Time<=TimeSpan.FromMinutes(10) &&
                FindPublic(intel,before.Time,after.Time,"global",now)!=null) return "TIBO Global Reset";
            return "未知重置";
        }
        public static TiboEvent FindPublic(TiboSnapshot intel, DateTimeOffset before, DateTimeOffset after, string kind, DateTimeOffset now)
        {
            if(intel.Stale || intel.Conflict || DataFreshness.TiboDelayed(intel,now)) return null;
            if(after<before || after-before>TimeSpan.FromMinutes(kind=="global" ? 10 : 120)) return null;
            return intel.Events.Where(e=>e.Kind==kind && GuardDiagnostics.SourceName(e.Source)!="未知来源" &&
                System.Text.RegularExpressions.Regex.IsMatch(e.OriginalUrl??"",@"^https://(?:x\.com|twitter\.com)/thsottiaux/status/\d+$") &&
                (kind=="global" ? e.Type==TiboEventType.GlobalResetCompleted : e.Type==TiboEventType.BankedResetAvailable || e.Type==TiboEventType.BankedResetAnnounced) &&
                e.Time>=before.AddMinutes(kind=="global" ? -10 : -120) && e.Time<=after.AddMinutes(2)).OrderByDescending(e=>e.Time).FirstOrDefault();
        }
    }
    internal sealed class UsageChangeLog
    {
        private sealed class Pending { public UsageSample Before,After; public bool Weekly,Credits; public string Classification; }
        private UsageSample previous;
        private readonly List<Pending> pending=new List<Pending>();
        private readonly string directory;
        private DateTime nextCleanup=DateTime.MinValue;
        public bool WriteFailed { get; private set; }
        public UsageChangeLog(string directory, UsageSample baseline) { this.directory=directory; previous=baseline; }
        public List<QuotaChangeEvent> Record(UsageSample current,TiboSnapshot intel)
        {
            var output=new List<QuotaChangeEvent>();
            if(previous!=null && current.Time>=previous.Time) {
                AddWindow(previous,current,false,intel,output); AddWindow(previous,current,true,intel,output);
                if(previous.ResetCredits.HasValue && current.ResetCredits.HasValue && previous.ResetCredits!=current.ResetCredits) {
                    int delta=current.ResetCredits.Value-previous.ResetCredits.Value;
                    var ev=NewEvent(previous,current,"重置卡",previous.ResetCredits,current.ResetCredits);
                    ev.Summary=delta>0 ? "检测到新增重置卡 +"+delta : "重置卡数量 "+previous.ResetCredits+" → "+current.ResetCredits+"（变化 "+delta+"）";
                    if(delta>0) {
                        ev.Classification=ResetClassifier.FindPublic(intel,previous.Time,current.Time,"banked",DateTimeOffset.UtcNow)!=null ? "已与TIBO公开消息对应" : "公共消息尚未交叉确认";
                        pending.Add(new Pending {Before=previous,After=current,Credits=true,Classification=ev.Classification});
                    }
                    output.Add(ev);
                }
            }
            previous=current; Write(output); return output;
        }
        private void AddWindow(UsageSample a,UsageSample b,bool weekly,TiboSnapshot intel,List<QuotaChangeEvent> output)
        {
            double? before=weekly ? a.WeeklyRemaining : a.FiveHourRemaining, after=weekly ? b.WeeklyRemaining : b.FiveHourRemaining;
            if(!before.HasValue || !after.HasValue || Math.Abs(after.Value-before.Value)<.0005) return;
            var ev=NewEvent(a,b,weekly ? "周额度" : "5小时",before,after);
            ev.BeforeReset=weekly ? a.WeeklyReset : a.FiveHourReset; ev.AfterReset=weekly ? b.WeeklyReset : b.FiveHourReset;
            ev.Summary=ev.Window+" "+Number(before.Value)+"% → "+Number(after.Value)+"%（变化 "+Signed(ev.Delta.Value)+"个百分点）";
            bool cycleAdvance=ev.BeforeReset.HasValue && ev.AfterReset>ev.BeforeReset && ev.BeforeReset<=b.Time.ToUnixTimeSeconds()+60;
            if(after>before && ((after>=95 && after-before>=20) || cycleAdvance)) {
                ev.Classification=ResetClassifier.Quota(a,b,weekly,intel,DateTimeOffset.UtcNow);
                ev.Evidence="疑似"+(weekly ? "全局/自然重置" : "5小时重置")+"；结合resetsAt、采样间隔及公共事件分类";
                pending.Add(new Pending {Before=a,After=b,Weekly=weekly,Classification=ev.Classification});
            }
            output.Add(ev);
        }
        public List<QuotaChangeEvent> Reconcile(TiboSnapshot intel,DateTimeOffset now)
        {
            pending.RemoveAll(p=>now-p.After.Time>TimeSpan.FromHours(2)); var output=new List<QuotaChangeEvent>();
            foreach(var p in pending) {
                string classification=p.Credits ? (ResetClassifier.FindPublic(intel,p.Before.Time,p.After.Time,"banked",now)!=null ? "已与TIBO公开消息对应" : p.Classification) : ResetClassifier.Quota(p.Before,p.After,p.Weekly,intel,now);
                if(classification==p.Classification || classification=="未知重置") continue;
                var ev=NewEvent(p.Before,p.After,p.Credits ? "重置卡" : p.Weekly ? "周额度" : "5小时",null,null);
                ev.Timestamp=now.ToString("o"); ev.Summary="重置交叉验证更新"; ev.Classification=classification; ev.Evidence="变化发生于 "+p.After.Timestamp;
                p.Classification=classification; output.Add(ev);
            }
            Write(output); return output;
        }
        private static QuotaChangeEvent NewEvent(UsageSample a,UsageSample b,string window,double? before,double? after)
        {
            return new QuotaChangeEvent {Timestamp=b.Timestamp,PreviousTimestamp=a.Timestamp,Window=window,Before=before,After=after,Delta=after-before};
        }
        private static string Number(double value) { return value.ToString("0.###",CultureInfo.InvariantCulture); }
        private static string Signed(double value) { return (value>0 ? "+" : "")+Number(value); }
        private void Write(List<QuotaChangeEvent> events)
        {
            if(events.Count==0) return;
            try {
                Directory.CreateDirectory(directory);
                foreach(var e in events) { var at=DateTimeOffset.Parse(e.Timestamp); File.AppendAllText(Path.Combine(directory,"changes-"+at.UtcDateTime.ToString("yyyy-MM-dd")+".jsonl"),LocalStore.Json.Serialize(e)+"\n",new UTF8Encoding(false)); }
                if(DateTime.UtcNow>=nextCleanup) { nextCleanup=DateTime.UtcNow.AddHours(12); foreach(string p in Directory.GetFiles(directory,"changes-*.jsonl")) if(File.GetLastWriteTimeUtc(p)<DateTime.UtcNow.AddDays(-30)) File.Delete(p); }
                WriteFailed=false;
            } catch { WriteFailed=true; DiagnosticLog.Write("change-log-write-failed",null); }
        }
    }
}
