using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;

namespace CodexRateMonitorNative
{
    // Public post display feed. Never passed to notification/reset classification.
    internal sealed class TiboPublicPost
    {
        public string Id { get; set; }
        public string Text { get; set; }
        public string Author { get; set; }
        public string OriginalUrl { get; set; }
        public string PublishedAt { get; set; }
    }
    internal sealed class TiboPublicFeed
    {
        public bool Ok { get; set; }
        public int SchemaVersion { get; set; }
        public string Scope { get; set; }
        public string SourceStatus { get; set; }
        public string LastSuccessAt { get; set; }
        public string LastCheckedAt { get; set; }
        public bool Stale { get; set; }
        public TiboPublicPost Post { get; set; }
        public TiboResetEvidence ResetEvidence { get; set; }
        public TiboHintEvidence ResetHint { get; set; }
        internal static TiboPublicFeed Parse(string json, DateTimeOffset now)
        {
            var feed = LocalStore.Json.Deserialize<TiboPublicFeed>(json);
            if (feed == null || !feed.Ok || feed.SchemaVersion != 1 || feed.Scope != "public_profile_and_latest_thread" ||
                (feed.SourceStatus != "ok" && feed.SourceStatus != "partial" && feed.SourceStatus != "unavailable" && feed.SourceStatus != "waiting")) throw new FormatException("Invalid public feed");
            DateTimeOffset success;
            if (feed.LastSuccessAt != null && (!DateTimeOffset.TryParse(feed.LastSuccessAt, out success) || success > now.AddMinutes(2))) throw new FormatException("Invalid collection time");
            var post = feed.Post;
            if (post != null) {
                DateTimeOffset at; ulong id;
                if (post.Author != "thsottiaux" || !Regex.IsMatch(post.Id ?? "", @"^\d{15,20}$") || !ulong.TryParse(post.Id, out id) ||
                    post.OriginalUrl != "https://x.com/thsottiaux/status/" + post.Id || string.IsNullOrWhiteSpace(post.Text) || post.Text.Length > 1600 ||
                    !DateTimeOffset.TryParse(post.PublishedAt, out at) || at > now.AddMinutes(1) ||
                    Math.Abs(at.ToUnixTimeMilliseconds() - (long)(id >> 22) - 1288834974657L) > 1000) throw new FormatException("Invalid original post");
            }
            if (feed.ResetEvidence != null) {
                var evidence = feed.ResetEvidence; DateTimeOffset start, end;
                if (post == null || !evidence.Verified || (evidence.Kind != "announced" && evidence.Kind != "completed" && evidence.Kind != "banked")) throw new FormatException("Invalid reset evidence");
                if (evidence.ContextUrl != null && (!Regex.IsMatch(evidence.ContextUrl, @"^https://x\.com/thsottiaux/status/\d{15,20}$") || string.IsNullOrWhiteSpace(evidence.ContextText) || evidence.ContextText.Length > 1600)) throw new FormatException("Invalid reset context");
                if (evidence.DeadlineEarliest != null && (!DateTimeOffset.TryParse(evidence.DeadlineEarliest, out start) || !DateTimeOffset.TryParse(evidence.DeadlineLatest, out end) || start > end || end - start > TimeSpan.FromHours(24))) throw new FormatException("Invalid reset deadline");
            }
            if (feed.ResetHint != null) {
                var hint = feed.ResetHint;
                if (post == null || feed.ResetEvidence != null || !hint.SourceVerified || hint.Reason != "review_required") throw new FormatException("Invalid hint source");
                if (hint.ContextUrl != null && (!Regex.IsMatch(hint.ContextUrl, @"^https://x\.com/thsottiaux/status/\d{15,20}$") || string.IsNullOrWhiteSpace(hint.ContextText) || hint.ContextText.Length > 1600)) throw new FormatException("Invalid hint context");
            }
            return feed;
        }
        internal string Summary(bool enabled, DateTimeOffset now)
        {
            return Summary(enabled, now, "中文");
        }
        internal string Summary(bool enabled, DateTimeOffset now, string language)
        {
            if (!enabled) return "情报已关闭，可在设置中开启。";
            if (Post == null) return "尚未取得最新推文，等待公开来源更新。";
            DateTimeOffset success, at;
            if (Stale || !DateTimeOffset.TryParse(LastSuccessAt, out success) || now - success > TimeSpan.FromMinutes(5) || success > now.AddMinutes(2))
                return "最新动态更新延迟，缓存原文见托盘来源。";
            DateTimeOffset.TryParse(Post.PublishedAt, out at);
            string prefix = at.ToOffset(TimeSpan.FromHours(8)).ToString("M/d HH:mm", CultureInfo.InvariantCulture) + " · ";
            if (SourceStatus == "partial") prefix += "公开可见：";
            if (ResetEvidence != null && ResetEvidence.Verified && ResetEvidence.Kind == "completed") return prefix + (language == "原文" ? "已核验重置完成 · " + TiboHudSummary.OriginalPost(Post.Text) : "TIBO宣布额度重置完成，到账以本机为准。");
            if (IsResetUrgent(enabled, now)) return prefix + (language == "原文" ? "已核验重置预告 · " + TiboHudSummary.OriginalPost(Post.Text) : TiboHudSummary.SummarizeReset(Post.Text, ResetEvidence));
            if (IsResetHint(enabled, now)) return prefix + (language == "原文" ? "可能有重置线索，待确认 · " + TiboHudSummary.OriginalPost(Post.Text) : "可能有额度重置线索，尚未确认，请查看原帖。");
            return prefix + (language == "原文" ? TiboHudSummary.OriginalPost(Post.Text) : TiboHudSummary.SummarizePost(Post.Text));
        }
        internal bool IsResetHint(bool enabled, DateTimeOffset now)
        {
            DateTimeOffset success, published;
            return enabled && Post != null && !Stale && ResetEvidence == null && ResetHint != null && ResetHint.SourceVerified && ResetHint.Reason == "review_required" &&
                DateTimeOffset.TryParse(LastSuccessAt, out success) && success <= now.AddMinutes(2) && now - success <= TimeSpan.FromMinutes(5) &&
                DateTimeOffset.TryParse(Post.PublishedAt, out published) && published > now.AddHours(-6) && published <= now.AddMinutes(1);
        }
        internal bool IsResetUrgent(bool enabled, DateTimeOffset now)
        {
            DateTimeOffset success, deadline, published;
            if (!enabled || Post == null || Stale || SourceStatus == "unavailable" || !DateTimeOffset.TryParse(LastSuccessAt, out success) || success > now.AddMinutes(2) || now - success > TimeSpan.FromMinutes(5) || ResetEvidence == null || !ResetEvidence.Verified || ResetEvidence.Kind != "announced" || !ResetEvidence.Upcoming) return false;
            return ResetEvidence.DeadlineEarliest != null ? DateTimeOffset.TryParse(ResetEvidence.DeadlineEarliest, out deadline) && deadline > now : DateTimeOffset.TryParse(Post.PublishedAt, out published) && published > now.AddHours(-6);
        }
        internal void ApplyDisplay(HudData data, bool enabled, DateTimeOffset now, string language)
        {
            data.TiboSummary = Summary(enabled, now, language);
            data.TiboResetUrgent = IsResetUrgent(enabled, now);
            if (data.TiboResetUrgent) data.Advice = "已核验重置预告，请查看并安排现有任务";
            else if (IsResetHint(enabled, now)) data.Advice = "有待确认的重置线索，请查看来源；不拨电话";
            else if (enabled && !Stale && ResetEvidence != null && ResetEvidence.Verified && ResetEvidence.Kind == "completed" && !data.TiboSummary.Contains("更新延迟")) data.Advice = "已宣布重置完成，请核对本机到账";
        }
        internal string SourceDescription()
        {
            DateTimeOffset at;
            return "最新公开动态（重置状态须核验上下文）\r\n范围：公开主页及最新主题跟帖，不保证覆盖所有回复。\r\n" +
                (ResetEvidence == null ? (ResetHint == null ? "重置核验：尚无可信重置结论\r\n" : "重置线索：仅核对原帖来源，含义待确认，不拨电话。\r\n上文：" + ResetHint.ContextUrl + "\r\n" + ResetHint.ContextText + "\r\n") : "重置核验：" + (ResetEvidence.Kind == "banked" ? "重置卡消息，不触发全局重置电话" : ResetEvidence.Kind == "completed" ? "重置完成消息" : "已核验重置预告，非本账户到账证明") + "\r\n上文：" + ResetEvidence.ContextUrl + "\r\n" + ResetEvidence.ContextText +
                (TiboHudSummary.BeijingDeadline(ResetEvidence) == null ? "" : "\r\n预告最晚上限（北京时间）：" + TiboHudSummary.BeijingDeadline(ResetEvidence) + "前；时区用词存在歧义，可能提前，非准确到账时刻。") +
                "\r\n预告期限（UTC）：" + ResetEvidence.DeadlineEarliest + " ～ " + ResetEvidence.DeadlineLatest + "\r\n") + "来源状态：" +
                (SourceStatus == "ok" ? "已取得原帖" : SourceStatus == "partial" ? "跟帖读取不完整" : "读取延迟或尚未取得") +
                "\r\n最后成功采集（北京时间）：" + (DateTimeOffset.TryParse(LastSuccessAt, out at) ? at.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd HH:mm:ss") : "尚未取得") +
                (Post == null ? "\r\n\r\n" : "\r\n原帖：" + Post.OriginalUrl + "\r\n发布时间（北京时间）：" +
                (DateTimeOffset.TryParse(Post.PublishedAt, out at) ? at.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd HH:mm:ss") : "未知") + "\r\n" + Post.Text + "\r\n\r\n");
        }
    }
    internal sealed class TiboHintEvidence
    {
        public bool SourceVerified { get; set; }
        public string Reason { get; set; }
        public string ContextUrl { get; set; }
        public string ContextText { get; set; }
    }
    internal sealed class TiboResetEvidence
    {
        public bool Verified { get; set; }
        public string Kind { get; set; }
        public bool Upcoming { get; set; }
        public string ContextUrl { get; set; }
        public string ContextText { get; set; }
        public string DeadlineEarliest { get; set; }
        public string DeadlineLatest { get; set; }
    }
    internal sealed class TiboPostFeed : IDisposable
    {
        private readonly HttpClient http;
        private readonly CancellationTokenSource cancellation = new CancellationTokenSource();
        private readonly string cachePath;
        private int busy;
        public TiboPublicFeed Last { get; private set; }
        public event Action Updated;
        public TiboPostFeed(string path)
        {
            cachePath = path;
            http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 16384 };
            Last = new TiboPublicFeed();
            try { if (File.Exists(path)) Last = TiboPublicFeed.Parse(File.ReadAllText(path), DateTimeOffset.UtcNow); } catch { }
            Last.Stale = true;
        }
        public async void Refresh()
        {
            if (cancellation.IsCancellationRequested || Interlocked.Exchange(ref busy, 1) != 0) return;
            try {
                using (var response = await http.GetAsync("https://example.com/quota-guard/watch/tibo-latest", cancellation.Token).ConfigureAwait(false)) {
                    response.EnsureSuccessStatusCode();
                    var current = TiboPublicFeed.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false), DateTimeOffset.UtcNow);
                    Last = current;
                    try { LocalStore.Save(cachePath, current); } catch { DiagnosticLog.Write("tibo-post-cache-failed", null); }
                }
            } catch { Last.Stale = true; DiagnosticLog.Write("tibo-post-refresh-failed", null); }
            finally {
                Interlocked.Exchange(ref busy, 0);
                var handler = Updated; if (handler != null && !cancellation.IsCancellationRequested) handler();
            }
        }
        public void Dispose() { cancellation.Cancel(); http.Dispose(); }
    }
}
