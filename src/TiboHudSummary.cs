using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CodexRateMonitorNative
{
    // Display-only summary of the existing collected event. Never changes evidence or alerts.
    internal static class TiboHudSummary
    {
        public static string Build(TiboSnapshot snapshot, bool enabled, DateTimeOffset now)
        {
            if (!enabled) return "情报已关闭，可在设置中开启。";
            if (snapshot == null || DataFreshness.TiboDelayed(snapshot, now)) return "情报更新延迟，缓存仅供参考。";
            if (snapshot.Stale) return "来源暂不可用，等待情报更新。";
            if (snapshot.Conflict) return "公开消息存在分歧，重置情况待核实。";
            var item = TiboParser.Latest(snapshot, now);
            return item == null ? "暂无可概括的新推文。" : Summarize(item, now);
        }
        internal static string Summarize(TiboEvent item, DateTimeOffset now)
        {
            switch (item.Type) {
                case TiboEventType.GlobalResetCompleted:
                    return "消息称额度已重置，到账以本机为准。";
                case TiboEventType.GlobalResetAnnounced:
                    return "预告将重置额度，具体时间仍待核实。";
                case TiboEventType.BankedResetAnnounced:
                    return "宣布将发放重置卡，到账以本机为准。";
                case TiboEventType.BankedResetAvailable:
                    return "消息称重置卡已发放，到账以本机为准。";
                case TiboEventType.Scheduled:
                    DateTimeOffset at;
                    if (item.ExplicitTime && DateTimeOffset.TryParse(item.ScheduledAt, out at)) {
                        string topic = item.Kind == "banked" ? "重置卡发放" : "额度重置";
                        return at > now ? "预告北京时间" + at.ToOffset(TimeSpan.FromHours(8)).ToString("M月d日 HH:mm") + topic + "。"
                            : "预告的" + topic + "时间已过，结果待确认。";
                    }
                    return item.Kind == "banked" ? "提及重置卡发放，具体时间仍待核实。" : "提及额度重置，具体时间仍待核实。";
                case TiboEventType.Forecast:
                    return "只有历史统计预测，尚无确认的新公告。";
            }
            string text = item.Text ?? "";
            if (item.Kind == "banked") return "提及重置卡，是否发放仍待核实。";
            if (item.Kind == "global" || Regex.IsMatch(text, @"额度|\bquota\b|\blimits?\b", RegexOptions.IgnoreCase)) return "提及额度相关变化，具体安排待核实。";
            if (Regex.IsMatch(text, @"multi.agent|multiple agents|多智能体|多个.*智能体", RegexOptions.IgnoreCase)) return "介绍多智能体协作的新进展。";
            if (Regex.IsMatch(text, @"stay tuned|tomorrow.*(?:news|announcement)|稍后.*消息|明天.*消息", RegexOptions.IgnoreCase)) return "预告将发布新消息，内容尚未明确。";
            if (Regex.IsMatch(text, @"[\u4e00-\u9fff]")) {
                text = Regex.Replace(text, @"https?://\S+", "");
                text = Regex.Replace(text, @"\s+", " ").Trim();
                var sentence = Regex.Match(text, @"^[^。！？!?]+[。！？!?]?").Value.Trim();
                if (sentence.Length > 32) sentence = sentence.Substring(0, 31).TrimEnd() + "…";
                if (sentence.Length > 0) return sentence;
            }
            return "发布了新动态，可在托盘来源中查看原文。";
        }
        internal static string Display(HudData data)
        {
            return string.IsNullOrWhiteSpace(data.TiboSummary) ? (data.TiboDetail ?? "暂无可概括的新推文。") : data.TiboSummary;
        }
        internal static bool MentionsQuota(string summary)
        {
            return !string.IsNullOrEmpty(summary) && summary.IndexOf("额度", StringComparison.Ordinal) >= 0;
        }
        internal static string SummarizePost(string text)
        {
            text = text ?? "";
            if (Regex.IsMatch(text, @"fully included in the Pro plan", RegexOptions.IgnoreCase) &&
                Regex.IsMatch(text, @"doesn['’]t draw on your weekly usage", RegexOptions.IgnoreCase))
                return "Pro套餐已包含此功能，不消耗每周额度。";
            if (Regex.IsMatch(text, @"^\s*Dot,\s*Dotter,\s*Dottest[.!]?\s*$", RegexOptions.IgnoreCase))
                return "发布“Dot、Dotter、Dottest”新动态。";
            // Translate only the stated launch time. A vague launch is not a reset.
            var launch = Regex.Match(text, @"^\s*(?:Lands|Landing|Launching|Launches)\s+(today|tomorrow)\s+before\s+(\d{1,2})(?::(\d{2}))?\s*(am|pm)\s+(PST|PDT|UTC)[.!]?\s*$", RegexOptions.IgnoreCase);
            if (launch.Success) {
                int hour = int.Parse(launch.Groups[2].Value, CultureInfo.InvariantCulture);
                int minute = launch.Groups[3].Success ? int.Parse(launch.Groups[3].Value, CultureInfo.InvariantCulture) : 0;
                if (hour >= 1 && hour <= 12 && minute < 60) {
                    string day = launch.Groups[1].Value.Equals("tomorrow", StringComparison.OrdinalIgnoreCase) ? "明天" : "今天";
                    bool am = launch.Groups[4].Value.Equals("am", StringComparison.OrdinalIgnoreCase);
                    string period = am ? (hour == 12 ? "凌晨" : "上午") : (hour == 12 ? "中午" : "下午");
                    if (am && hour == 12) hour = 0;
                    return "原帖预告" + day + period + hour + "点" + (minute > 0 ? minute.ToString("00", CultureInfo.InvariantCulture) + "分" : "") + "前推出（" + launch.Groups[5].Value.ToUpperInvariant() + "）。";
                }
            }
            if (Regex.IsMatch(text, @"^\s*not (?:a |an )?reset[.!]?\s*$", RegexOptions.IgnoreCase)) return "原帖说明这不是额度重置。";
            if (Regex.IsMatch(text, @"^\s*(?:no reset|won['’]t reset|will not reset)[.!]?\s*$", RegexOptions.IgnoreCase)) return "原帖称不会重置额度。";
            // Unknown English is not guessed to be a reset or a product announcement.
            if (!Regex.IsMatch(text, @"[\u4e00-\u9fff]")) {
                return "新动态暂无中文摘要，可在来源查看原文。";
            }
            return Summarize(new TiboEvent { Text = text, Type = TiboEventType.None }, DateTimeOffset.UtcNow);
        }
        internal static string OriginalPost(string text)
        {
            text = Regex.Replace(Regex.Replace(text ?? "", @"https?://\S+", ""), @"\s+", " ").Trim();
            return "原文：" + (text.Length > 48 ? text.Substring(0, 47) + "…" : text);
        }
        internal static string SummarizeReset(string text)
        {
            string translated = SummarizePost(text);
            if (translated.StartsWith("原帖预告", StringComparison.Ordinal)) return "额度重置预告 · " + translated.Replace("原帖预告", "原帖称").Replace("前推出", "前重置");
            return "已核验额度重置预告，请查看原帖时间范围。";
        }
        internal static string SummarizeReset(string text, TiboResetEvidence evidence)
        {
            string deadline = BeijingDeadline(evidence);
            return deadline == null ? SummarizeReset(text) : "额度重置预告 · 北京时间" + deadline + "前（最晚上限，非到账点）。";
        }
        internal static string BeijingDeadline(TiboResetEvidence evidence)
        {
            DateTimeOffset start, end;
            if (evidence == null || !DateTimeOffset.TryParse(evidence.DeadlineEarliest, out start) || !DateTimeOffset.TryParse(evidence.DeadlineLatest, out end) || start > end || end - start > TimeSpan.FromHours(24)) return null;
            start = start.ToOffset(TimeSpan.FromHours(8)); end = end.ToOffset(TimeSpan.FromHours(8));
            string result = start.ToString("M/d HH:mm", CultureInfo.InvariantCulture);
            if (end != start) result += "–" + end.ToString(start.Date == end.Date ? "HH:mm" : "M/d HH:mm", CultureInfo.InvariantCulture);
            return result;
        }
    }
}
