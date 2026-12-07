using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CodexRateMonitorNative {
    internal enum NoticeKind { GlobalAnnounced, GlobalCompleted, BankedAnnounced, CreditsArrived, WeeklyRecovered, FiveHourRefreshed, WeeklyLow, CollectionFailed, CollectionRecovered, GameDisconnected, VoiceRequestUpdated }
    internal enum NoticeEvidence { ThirdParty, LocalObservation, VerifiedOfficial, Simulation }
    internal sealed class GuardNotice {
        public int SchemaVersion {get;set;} public string Id {get;set;} public NoticeKind Kind {get;set;}
        public string Provider {get;set;} public string Product {get;set;} public string PublishedAt {get;set;}
        public string DetectedAt {get;set;} public string ScheduledAt {get;set;} public string ExpiresAt {get;set;}
        public List<string> Sources {get;set;} public string OfficialUrl {get;set;} public NoticeEvidence Evidence {get;set;}
        public string ProviderPlan {get;set;} public bool RequiresAction {get;set;} public int Priority {get;set;}
        public string RelatedId {get;set;} public double? Remaining {get;set;} public int? AddedCredits {get;set;}
        public string Summary {get;set;} public NoticeQuotaSnapshot QuotaSnapshot {get;set;}
        public GuardNotice(){SchemaVersion=1;Provider="codex";Product="codex-quota-guard";ProviderPlan="unknown";Sources=new List<string>();}
    }
    internal sealed class NotificationOptions {
        public bool WechatEnabled {get;set;} public bool VoiceEnabled {get;set;} public bool FiveHourEnabled {get;set;}
        public bool VoiceGlobalResetEnabled {get;set;} public bool VoiceGameEnabled {get;set;}
        public bool TiboDoubleCallEnabled {get;set;} public bool ClawBotEnabled {get;set;} public bool VoiceStatusWechatEnabled {get;set;}
        public bool WeeklyRecoveryEnabled {get;set;} public bool RecoveryEnabled {get;set;}
        public bool GameWatchEnabled {get;set;} public bool CloudWatchEnabled {get;set;}
        public bool CloudQuotaSnapshotEnabled {get;set;}
        public bool CloudTiboEnabled {get;set;} public bool CloudEmergencyVoiceEnabled {get;set;}
        public int VoiceDailyMax {get;set;} public int VoiceCooldownMinutes {get;set;} public double WeeklyThreshold {get;set;}
        public NotificationOptions(){VoiceDailyMax=1;VoiceCooldownMinutes=60;WeeklyThreshold=20;RecoveryEnabled=true;VoiceGlobalResetEnabled=true;}
        public void Normalize(){VoiceDailyMax=Math.Max(1,Math.Min(20,VoiceDailyMax));VoiceCooldownMinutes=Math.Max(60,Math.Min(1440,VoiceCooldownMinutes));WeeklyThreshold=double.IsNaN(WeeklyThreshold)||double.IsInfinity(WeeklyThreshold)?20:Math.Max(1,Math.Min(50,WeeklyThreshold));}
    }
    internal sealed class NotificationSecret { public string Token {get;set;} public string RecipientId {get;set;} }
    internal sealed class NoticeDelivery {
        public string Key {get;set;} public string EventId {get;set;} public string Channel {get;set;}
        public string RecipientId {get;set;} public GuardNotice Event {get;set;} public string Status {get;set;}
        public string Error {get;set;} public string Receipt {get;set;} public int Attempts {get;set;}
        public string UpdatedAt {get;set;} public string NextAt {get;set;} public bool Test {get;set;}
        public int VoiceOrdinal {get;set;} public int VoicePlanned {get;set;} public string VoiceParentKey {get;set;} public string VoiceReservedAt {get;set;}
    }
    internal sealed class NoticeState {
        public int SchemaVersion {get;set;} public List<string> Seen {get;set;} public List<NoticeDelivery> Deliveries {get;set;}
        public List<string> VoiceAttempts {get;set;} public List<string> SendAttempts {get;set;}
        public bool TiboPrimed {get;set;} public bool LowLatched {get;set;} public int LowEpoch {get;set;}
        public string LowCycle {get;set;} public string FailureSince {get;set;} public string OutageId {get;set;}
        public string BlockedRecipient {get;set;} public string BlockedReason {get;set;} public string BlockedDay {get;set;}
        public Dictionary<string,long> AnnouncementSequences {get;set;}
        public NoticeQuotaSnapshot LastQuotaSnapshot {get;set;}
        public NoticeState(){SchemaVersion=1;Seen=new List<string>();Deliveries=new List<NoticeDelivery>();VoiceAttempts=new List<string>();SendAttempts=new List<string>();AnnouncementSequences=new Dictionary<string,long>();}
    }
    internal static class NoticeTime {
        public static DateTimeOffset Parse(string value){DateTimeOffset t;return value!=null&&Regex.IsMatch(value,@"(?:Z|[+-]\d{2}:\d{2})$",RegexOptions.IgnoreCase)&&DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out t)?t:DateTimeOffset.MinValue;}
        public static string Iso(DateTimeOffset t){return t.ToUniversalTime().ToString("o",CultureInfo.InvariantCulture);}
        public static DateTimeOffset Beijing(DateTimeOffset t){return TimeZoneInfo.ConvertTime(t,TimeZoneInfo.FindSystemTimeZoneById("China Standard Time"));}
        public static string Show(string value){var t=Parse(value);return t==DateTimeOffset.MinValue?"未知":Beijing(t).ToString("MM-dd HH:mm:ss",CultureInfo.InvariantCulture)+" 北京时间";}
        public static string Hash(string text){using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(text??""))).Replace("-","").ToLowerInvariant();}
        public static string Official(string value){Uri u;if(!Uri.TryCreate(value,UriKind.Absolute,out u)||u.Scheme!="https"||!u.IsDefaultPort||!string.IsNullOrEmpty(u.UserInfo)||!(u.Host=="x.com"||u.Host=="twitter.com")||!Regex.IsMatch(u.AbsolutePath,@"^/thsottiaux/status/\d+/?$",RegexOptions.IgnoreCase))return "";return "https://x.com"+u.AbsolutePath.TrimEnd('/');}
    }
    internal interface INoticePersistence { NoticeState Load(); void Save(NoticeState state); }
    internal sealed class NoticeFileStore : INoticePersistence {
        private readonly string path;public NoticeFileStore(string p){path=p;}
        public NoticeState Load(){if(!File.Exists(path))return new NoticeState();if(new FileInfo(path).Length>2097152)throw new IOException();var s=LocalStore.Json.Deserialize<NoticeState>(File.ReadAllText(path));if(s==null||s.SchemaVersion!=1||s.Seen==null||s.Deliveries==null||s.VoiceAttempts==null||s.SendAttempts==null||s.AnnouncementSequences==null||s.Seen.Count>10000||s.Deliveries.Count>3000)throw new IOException();return s;}
        public void Save(NoticeState s){LocalStore.Save(path,s);}
    }
    internal sealed class NoticeSecrets {
        private readonly string path;public NoticeSecrets(string p){path=p;}
        public NotificationSecret Load(){return PrivateState.Load<NotificationSecret>(path);}
        public static bool ValidToken(string token){return token!=null&&Regex.IsMatch(token,@"^[A-Za-z0-9_-]{16,128}$");}
        public void Save(string token){if(!ValidToken(token))throw new ArgumentException("消息 Token 格式不正确，请复制平台提供的完整值。");PrivateState.Save(path,new NotificationSecret{Token=token,RecipientId=Guid.NewGuid().ToString("N")});}
        public void Clear(){if(File.Exists(path))File.Delete(path);}
    }
    internal sealed class NoticeMessage {public string Title {get;set;}public string Content {get;set;}public string Channel {get;set;}public long Deadline {get;set;}public string Id {get;set;} }
    internal sealed class NoticeResult {
        public string Status {get;set;}public string Error {get;set;}public string Receipt {get;set;}public bool Retryable {get;set;}
        public static NoticeResult Fail(string error,bool retry){return new NoticeResult{Status="failed",Error=error,Retryable=retry};}
    }
    internal interface INotificationTransport : IDisposable { bool IsSimulation {get;} Task<NoticeResult> SendAsync(NoticeMessage message,string token,CancellationToken cancel); }
    internal interface INotificationEntitlements { bool Allows(string provider,string channel); }
    // The existing startup LicenseGate remains authoritative. No new membership paywall.
    internal sealed class ExistingLicenseNoticeEntitlements : INotificationEntitlements {public bool Allows(string provider,string channel){return true;}}
    internal static class NoticeText {
        internal static string ClawStateCode(bool configured,string state){if(configured)return "ready";switch(state){case "needs_message":case "session_expired":case "storage":case "not_connected":return state;default:return "unavailable";}}
        internal static string ClawState(string state){switch(state){case "ready":return "ClawBot会话可用（不代表消息已送达）";case "needs_message":return "ClawBot需要更新会话，请在已绑定的ClawBot聊天中主动发一条消息，无需先重新扫码";case "session_expired":return "ClawBot登录会话已失效，请联系作者重新扫码连接";case "storage":return "ClawBot云端连接记录不可用，请联系作者检查存储";case "not_connected":return "ClawBot尚未绑定，请先完成云端配对";default:return "ClawBot状态尚未确认，双重提醒未就绪";}}
        internal static string ClawErrorCode(string error){switch(error){case "clawbot":case "claw_needs_message":case "claw_session_expired":case "claw_storage":case "claw_not_connected":case "network":case "http":case "protocol":return error;default:return null;}}
        public static string Kind(NoticeKind k){switch(k){case NoticeKind.VoiceRequestUpdated:return "电话请求记录（接听与账单未确认）";case NoticeKind.GameDisconnected:return "梦幻西游网络错误，需要重新登录";case NoticeKind.GlobalAnnounced:return "全局重置预告";case NoticeKind.GlobalCompleted:return "全局重置完成公告";case NoticeKind.BankedAnnounced:return "赠送重置卡公告";case NoticeKind.CreditsArrived:return "本账户新增重置卡";case NoticeKind.WeeklyRecovered:return "本机周额度恢复";case NoticeKind.FiveHourRefreshed:return "本机5小时刷新";case NoticeKind.WeeklyLow:return "周额度低于提醒门槛";case NoticeKind.CollectionFailed:return "额度采集连续失败5分钟";default:return "额度监控恢复正常";}}
        public static string Status(string s){switch(s){case "queued":return "等待发送";case "sending":return "请求中";case "accepted":return "服务已受理，最终投递未确认";case "unknown":return "结果未知，不自动重发";case "simulated":return "模拟发送完成，非真实通知";case "expired":return "已过期，未发送";case "cancelled":return "已取消";case "suppressed":return "已由恢复消息合并";default:return "未发送或发送失败";}}
        public static string Error(string e){switch(e){case "claw_needs_message":return ClawState("needs_message");case "claw_session_expired":return ClawState("session_expired");case "claw_storage":return ClawState("storage");case "claw_not_connected":return ClawState("not_connected");case "clawbot":return "云端ClawBot尚未就绪，请查看连接状态后处理";case "token":return "Token 无效，请替换完整消息 Token";case "identity":return "需在 PushPlus 完成实名或检查账户状态";case "points":return "PushPlus 积分不足，请到平台核对余额";case "permission":return "PushPlus 权限或 IP 设置不允许，请到平台核对";case "quota":return "平台次数限制，请到 PushPlus 核对并等待恢复";case "rate":return "平台限流，稍后再试";case "network":return "网络或请求结果未知，请在平台核对，勿重复拨打";case "http":return "服务暂不可用，请稍后再试";case "protocol":return "服务返回异常，请稍后核对平台记录";case "budget":return "电话已达次数上限或处于冷却，请等待";case "confirm":return "已取消，真实电话需要单次费用确认";case "source":return "可信官方预告源尚未启用";case "storage":return "通知记录不可用，已停止外发以保护费用，请联系作者";case "config":return "请先保存有效的消息 Token";default:return "渠道暂不可用，请到 PushPlus 检查配置";}}
        public static NoticeMessage Message(GuardNotice e,string channel,bool test){
            string prefix=e.Evidence==NoticeEvidence.Simulation?"【模拟测试，非真实公告】":e.Evidence==NoticeEvidence.ThirdParty?"【第三方情报，未独立核实】":e.Evidence==NoticeEvidence.LocalObservation?"【本机观测】":"【已核实公告】";
            string title=test?(channel=="voice"?"Codex 额度哨兵测试电话，请忽略":"Codex 额度哨兵微信测试，请忽略"):e.Kind==NoticeKind.GameDisconnected?"梦幻西游掉线提醒":prefix+"Codex "+Kind(e.Kind);
            if(channel=="voice"&&!test)title=e.Evidence==NoticeEvidence.Simulation?"模拟测试，Codex 重置预告，非真实公告。":e.Kind==NoticeKind.GameDisconnected?"梦幻西游紧急提醒，已检测到网络错误，请重新登录。":"Codex 紧急提醒，TIBO 宣布即将全局重置额度，请立即查看。";
            string content=prefix+Kind(e.Kind)+"\n检测时间："+NoticeTime.Show(e.DetectedAt);
            if(!string.IsNullOrEmpty(e.Summary))content+="\n事件说明："+NoticeDetails.SafeSummary(e.Summary);
            if(e.Remaining.HasValue)content+="\n剩余："+e.Remaining.Value.ToString("0.##",CultureInfo.InvariantCulture)+"%";
            if(e.AddedCredits.HasValue)content+="\n新增重置卡："+e.AddedCredits.Value;
            if(NoticeTime.Parse(e.PublishedAt)!=DateTimeOffset.MinValue)content+="\n发布时间："+NoticeTime.Show(e.PublishedAt);
            if(NoticeTime.Parse(e.ScheduledAt)!=DateTimeOffset.MinValue)content+="\n预告时间："+NoticeTime.Show(e.ScheduledAt);
            if(NoticeTime.Official(e.OfficialUrl)!="")content+="\n原帖："+NoticeTime.Official(e.OfficialUrl);
            if(e.Kind==NoticeKind.GameDisconnected)content+="\n检测到游戏提示：网络错误，请重新登录。\n检测到提示的时间不等于准确断线时间。\n建议在检测后10分钟内手动检查并重新登录（建议时间："+NoticeDetails.GameDeadline(e.DetectedAt)+"）；这是你的提醒目标，不是游戏规则或保号保证。\n软件不会操作角色或自动重登。";
            else if(e.Evidence==NoticeEvidence.LocalObservation&&e.Kind!=NoticeKind.VoiceRequestUpdated)content+="\n本机变化不代表官方全局公告。";
            if(channel!="voice")content+=NoticeDetails.QuotaText(e.QuotaSnapshot,NoticeTime.Parse(e.DetectedAt));
            long deadline=NoticeTime.Parse(e.ExpiresAt).ToUnixTimeMilliseconds();
            if(channel=="voice"&&!test&&e.Kind==NoticeKind.GameDisconnected)deadline=Math.Min(deadline,NoticeTime.Parse(e.DetectedAt).AddMinutes(5).ToUnixTimeMilliseconds());
            return new NoticeMessage{Title=title,Content=content,Channel=channel,Deadline=deadline};
        }
    }
}
