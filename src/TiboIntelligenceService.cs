using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CodexRateMonitorNative
{
    internal enum TiboEventType { None, WeakSignal, Forecast, Scheduled, GlobalResetAnnounced, GlobalResetCompleted, BankedResetAnnounced, BankedResetAvailable }
    internal sealed class TiboEvent
    {
        public TiboEventType Type { get; set; }
        public string Kind { get; set; }
        public string AnnouncedAt { get; set; }
        public string ScheduledAt { get; set; }
        public string Source { get; set; }
        public string SourceUrl { get; set; }
        public string OriginalUrl { get; set; }
        public string Text { get; set; }
        public bool ExplicitTime { get; set; }
        // Tracker estimate used only to expire third-party notices. Never an official time.
        public string TrackerDeadlineAt { get; set; }
        [System.Web.Script.Serialization.ScriptIgnore] public DateTimeOffset Time { get { DateTimeOffset t; return DateTimeOffset.TryParse(AnnouncedAt, out t) ? t : DateTimeOffset.MinValue; } }
    }
    internal sealed class TiboSnapshot
    {
        public List<TiboEvent> Events { get; set; }
        public string CollectedAt { get; set; }
        public bool Stale { get; set; }
        public bool PartialFailure { get; set; }
        public bool Conflict { get; set; }
        public int SourcesSucceeded { get; set; }
        public TiboSnapshot() { Events = new List<TiboEvent>(); Stale = true; }
    }
    internal static class TiboParser
    {
        private static readonly Regex Original = new Regex(@"^https://(?:x\.com|twitter\.com)/thsottiaux/status/\d+$", RegexOptions.IgnoreCase);
        public static TiboEvent Classify(string text, string kind, DateTimeOffset at, string source, string sourceUrl, string originalUrl, string scheduled)
        {
            text = text ?? ""; string lower = text.ToLowerInvariant(); kind = kind ?? "";
            var e = new TiboEvent { Text = text.Length > 1600 ? text.Substring(0,1600) : text, Kind = kind, AnnouncedAt = at.ToString("o"), Source = source, SourceUrl = sourceUrl, OriginalUrl = Original.IsMatch(originalUrl ?? "") ? originalUrl : "", Type = TiboEventType.None };
            bool banked = kind == "banked" || Regex.IsMatch(lower, @"\bbanked\b|reset credit|into (?:your|the) bank|重置卡");
            bool reset = banked || kind == "regular" || Regex.IsMatch(lower, @"\breset|重置");
            if (Regex.IsMatch(lower, @"no reset|not (?:a |an )?reset|won't reset|will not reset|不是重置|暂无重置")) return e;
            if (!reset && !Regex.IsMatch(lower, @"tomorrow.*(?:news|announcement)|stay tuned|明天.*消息")) return e;
            e.Kind = banked ? "banked" : reset && kind != "unknown" ? "global" : "unknown";
            bool complete = Regex.IsMatch(lower, @"all propagated|confirmed landed|have reset|has been reset|reset is live|reset.*completed|reset.*done|\bdone and dusted\b|\band reset\.\s*enjoy\b|^\s*done[.!]?\s*$|已完成|已到账");
            bool landingCommitment=!lower.Contains("?")&&Regex.IsMatch(lower,@"\blanding\b[^\r\n]*\b(?:today|tomorrow|by|within)\b");
            bool announced = landingCommitment||Regex.IsMatch(lower, @"will|giving|grant|loading|scheduled|announc|reset has been|预告|宣布|将.*重置");
            if (banked) e.Type = complete ? TiboEventType.BankedResetAvailable : announced ? TiboEventType.BankedResetAnnounced : TiboEventType.WeakSignal;
            else if (reset && kind != "unknown") e.Type = complete ? TiboEventType.GlobalResetCompleted : announced ? TiboEventType.GlobalResetAnnounced : TiboEventType.WeakSignal;
            else e.Type = TiboEventType.WeakSignal;
            DateTimeOffset exact;
            if (TryExplicitTime(text, at, out exact)) {
                DateTimeOffset supplied;
                if (string.IsNullOrEmpty(scheduled) || (DateTimeOffset.TryParse(scheduled, out supplied) && Math.Abs((supplied - exact).TotalMinutes) <= 1)) {
                    e.ScheduledAt = exact.ToString("o"); e.ExplicitTime = !string.IsNullOrEmpty(e.OriginalUrl);
                    if (e.ExplicitTime && !complete) e.Type = TiboEventType.Scheduled;
                }
            }
            if (string.IsNullOrEmpty(e.OriginalUrl) && e.Type != TiboEventType.None) { e.Type = TiboEventType.WeakSignal; e.ExplicitTime = false; }
            return e;
        }
        private static bool TryExplicitTime(string text, DateTimeOffset announced, out DateTimeOffset exact)
        {
            exact = DateTimeOffset.MinValue;
            Match m = Regex.Match(text, @"20\d{2}-\d{2}-\d{2}T\d{2}:\d{2}(?::\d{2})?(?:Z|\+00:00)", RegexOptions.IgnoreCase);
            if (m.Success) return DateTimeOffset.TryParse(m.Value, out exact);
            m = Regex.Match(text, @"tomorrow\s+(?:at\s+)?(\d{1,2})(?::(\d{2}))?\s*(am|pm)?\s*UTC", RegexOptions.IgnoreCase);
            if (!m.Success) return false;
            int hour = int.Parse(m.Groups[1].Value), minute = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
            if (m.Groups[3].Success) { if(hour < 1 || hour > 12) return false; hour %= 12; if(m.Groups[3].Value.ToLowerInvariant() == "pm") hour += 12; }
            if (hour > 23 || minute > 59) return false;
            exact = new DateTimeOffset(announced.UtcDateTime.Date.AddDays(1).AddHours(hour).AddMinutes(minute), TimeSpan.Zero); return true;
        }
        public static List<TiboEvent> ParseResets(string json)
        {
            var root = LocalStore.Json.DeserializeObject(json) as Dictionary<string, object>;
            if (root == null || !root.ContainsKey("events") || !(root["events"] is object[])) throw new FormatException("Tracker schema changed");
            var output = new List<TiboEvent>();
            foreach (object item in (IEnumerable)root["events"]) {
                var row = item as Dictionary<string, object>; AddRow(row, output, false);
            }
            var scheduled = JsonFields.Dict(root,"scheduled"); if (scheduled != null) AddRow(scheduled, output, true);
            return output;
        }
        private static void AddRow(Dictionary<string,object> row, List<TiboEvent> output, bool scheduled)
        {
            if (row == null) return;
            DateTimeOffset at; if (!DateTimeOffset.TryParse(JsonFields.Text(row,"announced_at"), out at)) return;
            var e = Classify(JsonFields.Text(row,"text"), JsonFields.Text(row,"reset_type"), at, "Codex Resets", "https://codex-resets.com/", JsonFields.Text(row,"tweet_url"), scheduled ? JsonFields.Text(row,"scheduled_for") : "");
            DateTimeOffset estimate;
            if(scheduled&&!e.ExplicitTime&&(e.Type==TiboEventType.GlobalResetAnnounced||e.Type==TiboEventType.BankedResetAnnounced)&&DateTimeOffset.TryParse(JsonFields.Text(row,"scheduled_for"),out estimate)&&estimate>at&&estimate-at<=TimeSpan.FromHours(48))e.TrackerDeadlineAt=estimate.ToUniversalTime().ToString("o");
            if (e.Type != TiboEventType.None) output.Add(e);
        }
        public static List<TiboEvent> ParseRadar(string html)
        {
            var output = new List<TiboEvent>();
            var posts = Regex.Matches(html, @"<article class=""post"">.*?</article>", RegexOptions.Singleline);
            if (posts.Count == 0) throw new FormatException("Tracker markup changed");
            string firstOriginal = Regex.Match(html, @"https://x\.com/thsottiaux/status/\d+").Value;
            foreach (Match post in posts) {
                string date = Regex.Match(post.Value, @"dateTime=""([^""]+)""").Groups[1].Value;
                DateTimeOffset at; if (!DateTimeOffset.TryParse(date, out at)) continue;
                string text = WebUtility.HtmlDecode(Regex.Replace(Regex.Match(post.Value, @"<h3>.*?</h3><p>(.*?)</p>", RegexOptions.Singleline).Groups[1].Value, "<[^>]+>", ""));
                if (string.IsNullOrWhiteSpace(text)) continue;
                string kind = "unknown";
                foreach (Match eventRow in Regex.Matches(html, @"<article class=""event[^""]*"">.*?</article>", RegexOptions.Singleline)) {
                    string quote = WebUtility.HtmlDecode(Regex.Replace(Regex.Match(eventRow.Value, @"<blockquote[^>]*>(.*?)</blockquote>", RegexOptions.Singleline).Groups[1].Value, "<[^>]+>", ""));
                    if (quote == text) { kind = eventRow.Value.Contains("Banked reset") ? "banked" : eventRow.Value.Contains("Global reset") ? "regular" : "unknown"; break; }
                }
                string original = Regex.Match(post.Value, @"https://x\.com/thsottiaux/status/\d+").Value;
                if (post.Index == posts[0].Index && original == "") original = firstOriginal;
                var e = Classify(text, kind, at, "Codex Reset Radar", "https://codex-reset.aiplanwatch.com/", original, "");
                if (e.Type != TiboEventType.None) output.Add(e);
            }
            return output;
        }
        public static TiboSnapshot Combine(IEnumerable<TiboEvent> events, int successes, bool partial, DateTimeOffset now)
        {
            var result = new TiboSnapshot { Events = events.Where(e => e.Time <= now.AddMinutes(1)).OrderByDescending(e => e.Time).Take(100).ToList(), CollectedAt = now.ToString("o"), SourcesSucceeded = successes, PartialFailure = partial, Stale = successes == 0 };
            foreach(var group in result.Events.Where(e => !string.IsNullOrEmpty(e.OriginalUrl)).GroupBy(e => e.OriginalUrl)) {
                var kinds = group.Select(e => e.Kind).Where(k => k != "unknown").Distinct().Count();
                var dates = group.Where(e => e.ExplicitTime).Select(e => e.ScheduledAt).Distinct().Count();
                bool completionConflict = group.Any(e => e.Type == TiboEventType.GlobalResetCompleted || e.Type == TiboEventType.BankedResetAvailable) && group.Any(e => e.Type == TiboEventType.Scheduled);
                if (kinds > 1 || dates > 1 || completionConflict) result.Conflict = true;
            }
            return result;
        }
        public static TiboEvent Latest(TiboSnapshot s, DateTimeOffset now)
        {
            return s.Events.Where(e => e.Time >= now.AddDays(-3) && e.Type != TiboEventType.None).OrderByDescending(e => e.Time).ThenByDescending(e => e.Type == TiboEventType.WeakSignal ? 0 : 1).FirstOrDefault();
        }
    }
    internal sealed class TiboIntelligenceService : IDisposable
    {
        private readonly HttpClient http;
        private readonly string cachePath;
        private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        private bool busy;
        public TiboSnapshot Last { get; private set; }
        public event Action<TiboSnapshot> Updated;
        public TiboIntelligenceService(string cachePath)
        {
            this.cachePath = cachePath;
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            http = new HttpClient { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 2097152 };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("CodexQuotaGuard/"+BuildVersion.Value);
            Last = LocalStore.Load<TiboSnapshot>(cachePath); Last.Stale = true;
        }
        public async void Refresh()
        {
            if (busy || cancellation.IsCancellationRequested) return; busy = true;
            try {
                var a = Fetch("https://codex-resets.com/api/resets", TiboParser.ParseResets);
                var b = Fetch("https://codex-reset.aiplanwatch.com/", TiboParser.ParseRadar);
                var parts = await Task.WhenAll(a, b).ConfigureAwait(false);
                Last = MergeSuccessful(Last, parts, DateTimeOffset.UtcNow);
                if (!Last.Stale) { try { LocalStore.Save(cachePath, Last);DiagnosticLog.Write("tibo-refresh-completed","sources="+Last.SourcesSucceeded); } catch(Exception ex) { DiagnosticLog.Write("tibo-cache-write-failed", "type="+ex.GetType().Name); } }
                var handler = Updated; if (handler != null && !cancellation.IsCancellationRequested) handler(Last);
            } catch { DiagnosticLog.Write("tibo-refresh-failed", null); }
            finally { busy = false; }
        }
        private async Task<List<TiboEvent>> Fetch(string url, Func<string,List<TiboEvent>> parser)
        {
            try { using(var response = await http.GetAsync(url, cancellation.Token).ConfigureAwait(false)) {
                if (!response.IsSuccessStatusCode) { DiagnosticLog.Write("tibo-source-http-error", "source=" + new Uri(url).Host + " status=" + (int)response.StatusCode); return null; }
                return parser(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            } }
            catch (Exception ex) { DiagnosticLog.Write("tibo-source-failed", "source=" + new Uri(url).Host + " type=" + ex.GetType().Name + " inner=" + (ex.InnerException == null ? "none" : ex.InnerException.GetType().Name)); return null; }
        }
        internal static TiboSnapshot MergeSuccessful(TiboSnapshot previous, List<TiboEvent>[] parts, DateTimeOffset now)
        {
            int successes = parts.Count(p => p != null);
            if (successes == 0) { previous.Stale = true; previous.PartialFailure = true; return previous; }
            return TiboParser.Combine(parts.Where(p => p != null).SelectMany(p => p), successes, successes != parts.Length, now);
        }
        public void Dispose() { cancellation.Cancel(); http.Dispose(); }
    }
    internal sealed class ResetVerifier
    {
        public string Confirmation { get; private set; }
        public string ConfirmedEvent { get; private set; }
        public void Verify(TiboSnapshot intel, IList<UsageSample> samples, DateTimeOffset now)
        {
            if (intel.Conflict || intel.Stale || DataFreshness.TiboDelayed(intel,now) || samples.Count < 2) return;
            foreach (var e in intel.Events.Where(e => e.Time >= now.AddDays(-2)).OrderByDescending(e => e.Time)) {
                if (e.Type != TiboEventType.GlobalResetCompleted && e.Type != TiboEventType.BankedResetAvailable && e.Type != TiboEventType.BankedResetAnnounced) continue;
                // Verify adjacent real observations, not an arbitrary low/high
                // pair across 24 hours. Use the same attribution as change logs.
                var observed=samples.Where(s=>(s.EventSource=="poll" || s.EventSource=="push") && s.Time>=e.Time.AddHours(-2) && s.Time<=e.Time.AddHours(2) && s.Time<=now).OrderBy(s=>s.Time).ToList();
                for(int i=1;i<observed.Count;i++) {
                    var before=observed[i-1]; var after=observed[i];
                    if(e.Kind=="global" && ResetClassifier.Quota(before,after,true,intel,now)=="TIBO Global Reset") {
                        Confirmation="✓ 全局重置已在本账户确认"; ConfirmedEvent=e.OriginalUrl; return;
                    }
                    if(e.Kind=="banked" && before.ResetCredits.HasValue && after.ResetCredits>before.ResetCredits && ResetClassifier.FindPublic(intel,before.Time,after.Time,"banked",now)!=null) {
                        Confirmation="✓ 新重置卡已在本账户确认"; ConfirmedEvent=e.OriginalUrl; return;
                    }
                }
            }
        }
    }
    internal static class TiboPresentation
    {
        public static void Apply(HudData d, TiboSnapshot snapshot, ResetVerifier verifier, bool enabled, DateTimeOffset now)
        {
            d.TiboResetUrgent = false;
            d.TiboSummary = TiboHudSummary.Build(snapshot, enabled, now);
            if (!enabled) { d.TiboTitle = "TIBO 情报 · 已关闭"; d.TiboDetail = "可在托盘设置开启"; d.Advice = "按真实额度安排任务"; return; }
            if(DataFreshness.TiboDelayed(snapshot,now)) { d.TiboTitle="TIBO 情报 · 更新延迟"; d.TiboDetail="TIBO 情报更新延迟"; d.Advice="缓存仅供参考 · 等待成功更新"; return; }
            if (snapshot.Conflict) { d.TiboTitle = "TIBO 情报 · 来源冲突"; d.TiboDetail = "公开消息不一致，等待确认"; d.Advice = "正常使用，先核对原始来源"; return; }
            var e = TiboParser.Latest(snapshot, now);
            d.TiboTitle = "TIBO 情报 · " + (snapshot.Stale ? "缓存已过期" : e == null ? "暂无信号" : Label(e.Type));
            d.TiboDetail = "暂无确认重置时间"; d.Advice = "正常使用，不建议为预测烧额度";
            if(e == null) { ApplyHistoryForecast(d, snapshot, now); return; }
            if (snapshot.Stale) { d.TiboDetail = "来源暂不可用 · 等待下次采集"; return; }
            if (verifier.ConfirmedEvent == e.OriginalUrl && !string.IsNullOrEmpty(verifier.Confirmation)) d.TiboDetail = verifier.Confirmation;
            else if (e.Type == TiboEventType.Scheduled && e.ExplicitTime) {
                DateTimeOffset at;
                if (DateTimeOffset.TryParse(e.ScheduledAt, out at)) {
                    var left = at - now; d.TiboDetail = left > TimeSpan.Zero ? (e.Kind == "banked" ? "重置卡" : "全局重置") + " " + at.ToLocalTime().ToString("M月d日 HH:mm") + " · 约" + (int)left.TotalHours + "时" + left.Minutes.ToString("00") + "分" : "公布时间已过 · 本账户尚未确认";
                    if (e.Kind == "global" && left > TimeSpan.Zero && QuotaTools.Remaining(d.Quota == null ? null : d.Quota.Secondary) >= 30)
                        d.Advice = left.TotalHours <= 6 ? "重置临近，可提前高价值任务" : "可优先运行原计划高价值任务";
                }
            }
            else if(e.Type == TiboEventType.GlobalResetAnnounced) { d.TiboTitle="TIBO 情报 · 重置预告"; d.TiboDetail="第三方转述 · 时刻待核验"; }
            else if(e.Type == TiboEventType.GlobalResetCompleted || e.Type == TiboEventType.BankedResetAvailable || e.Type == TiboEventType.BankedResetAnnounced) d.TiboDetail = "公开已宣布 · 本账户尚未确认";
            else if(e.Type == TiboEventType.WeakSignal) d.TiboDetail = "近期公开信号 · 尚未确认重置";
            else if(e.Type == TiboEventType.Forecast) d.TiboDetail = "仅历史统计 · 不代表承诺";
        }
        private static void ApplyHistoryForecast(HudData d, TiboSnapshot s, DateTimeOffset now)
        {
            if (s.Stale) return;
            var dates = s.Events.Where(e => e.Kind == "global" && (e.Type == TiboEventType.GlobalResetCompleted || e.Type == TiboEventType.GlobalResetAnnounced) && !string.IsNullOrEmpty(e.OriginalUrl))
                .GroupBy(e => e.OriginalUrl).Select(g => g.First().Time).OrderBy(t => t).ToArray();
            if (dates.Length < 5) return;
            var gaps = new List<double>(); for(int i=1;i<dates.Length;i++) { double gap=(dates[i]-dates[i-1]).TotalDays; if(gap>=.25 && gap<=30) gaps.Add(gap); }
            if(gaps.Count<4) return; gaps.Sort();
            var start = dates.Last().AddDays(gaps[gaps.Count / 4]); var end = dates.Last().AddDays(gaps[Math.Min(gaps.Count-1, gaps.Count * 3 / 4)]);
            d.TiboTitle = "TIBO 情报 · 统计预测";
            d.TiboDetail = end < now ? "已超出历史关注窗口 · 尚未确认" : "关注：" + start.ToLocalTime().ToString("M月d日") + "～" + end.ToLocalTime().ToString("M月d日") + " · 未确认";
            d.Advice = "仅历史间隔，不建议为预测烧额度";
        }
        public static string Label(TiboEventType t)
        {
            switch(t) { case TiboEventType.WeakSignal: return "弱信号"; case TiboEventType.Forecast: return "统计预测"; case TiboEventType.Scheduled: return "已公布时间";
                case TiboEventType.GlobalResetAnnounced: return "全局重置已宣布"; case TiboEventType.GlobalResetCompleted: return "全局重置已完成";
                case TiboEventType.BankedResetAnnounced: return "重置卡已宣布"; case TiboEventType.BankedResetAvailable: return "重置卡已到账"; default: return "暂无信号"; }
        }
    }
}
