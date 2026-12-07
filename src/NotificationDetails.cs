using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CodexRateMonitorNative {
    // Only aggregate quota values are copied into a notice; no Codex credentials or session data.
    internal sealed class NoticeQuotaSnapshot {
        public double? FiveHour {get;set;} public double? Weekly {get;set;} public int? Credits {get;set;}
        public string FiveHourAt {get;set;} public string WeeklyAt {get;set;} public string CreditsAt {get;set;}
    }
    internal static class NoticeDetails {
        internal static string SafeSummary(string value){
            if(string.IsNullOrWhiteSpace(value))return "";
            value=Regex.Replace(value,@"<[^>]*>","");
            value=Regex.Replace(value,@"(?i)(?:token|secret|api[_-]?key|authorization|cookie)\s*[:=]\s*[^\s,;]+","[敏感字段已隐藏]");
            value=Regex.Replace(value,@"(?i)[a-z]:\\[^\r\n]+","[本地路径已隐藏]");
            value=Regex.Replace(value,@"[\x00-\x08\x0b\x0c\x0e-\x1f]","");
            return value.Length<=360?value:value.Substring(0,360)+"…";
        }
        internal static NoticeQuotaSnapshot Copy(NoticeQuotaSnapshot value){return value==null?null:new NoticeQuotaSnapshot{FiveHour=value.FiveHour,Weekly=value.Weekly,Credits=value.Credits,FiveHourAt=value.FiveHourAt,WeeklyAt=value.WeeklyAt,CreditsAt=value.CreditsAt};}
        internal static bool Percent(double? value){return value.HasValue&&!double.IsNaN(value.Value)&&!double.IsInfinity(value.Value)&&value>=0&&value<=100;}
        private static string Age(string at,DateTimeOffset detected){var t=NoticeTime.Parse(at);return t==DateTimeOffset.MinValue?"（采集时间未知）":detected!=DateTimeOffset.MinValue&&detected-t>TimeSpan.FromMinutes(5)?"（可能过期）":"";}
        internal static string QuotaText(NoticeQuotaSnapshot value,DateTimeOffset detected){
            if(value==null)return "\n本机额度快照：尚无成功采集数据，不代表额度为0。";
            string text="\n本机额度快照（采集值，非手机实时查询）：";
            text+="\n5小时剩余："+(Percent(value.FiveHour)?value.FiveHour.Value.ToString("0.##",CultureInfo.InvariantCulture)+"%":"未知")+Age(value.FiveHourAt,detected);
            text+="\n周额度剩余："+(Percent(value.Weekly)?value.Weekly.Value.ToString("0.##",CultureInfo.InvariantCulture)+"%":"未知")+Age(value.WeeklyAt,detected);
            text+="\n重置卡："+(value.Credits.HasValue?value.Credits.Value.ToString(CultureInfo.InvariantCulture):"未知")+Age(value.CreditsAt,detected);
            text+="\n5小时采集："+NoticeTime.Show(value.FiveHourAt)+"\n周额度采集："+NoticeTime.Show(value.WeeklyAt);
            return text;
        }
        internal static string GameDeadline(string detected){var at=NoticeTime.Parse(detected);return at==DateTimeOffset.MinValue?"未知":NoticeTime.Show(NoticeTime.Iso(at.AddMinutes(10)));}
        internal static string VoiceSummary(NoticeDelivery delivery){
            int ordinal=Math.Max(1,delivery.VoiceOrdinal),planned=Math.Max(1,delivery.VoicePlanned);
            return "事件："+NoticeText.Kind(delivery.Event.Kind)+"；第"+ordinal+"/"+planned+"通。\n请求结果："+NoticeText.Status(delivery.Status)+(string.IsNullOrEmpty(delivery.Error)?"":"；"+NoticeText.Error(delivery.Error))+(delivery.Attempts==0?"\n本条未向电话平台发送请求，不新增电话尝试。":"")+"\n是否响铃、接听或主动拒接：未知，现有接入没有可靠通话回执。\n实际扣费或退款：未知，请以PushPlus账单为准。\n本机仅按每次请求30积分（约¥0.30）预留费用；两通最多60积分，不保证挂断免费。";
        }
    }
}
