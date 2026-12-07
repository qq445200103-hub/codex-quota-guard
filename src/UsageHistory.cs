using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace CodexRateMonitorNative
{
    internal sealed class UsageSample
    {
        public string Timestamp { get; set; }
        public double? FiveHourUsed { get; set; }
        public double? FiveHourRemaining { get; set; }
        public double? WeeklyUsed { get; set; }
        public double? WeeklyRemaining { get; set; }
        public long? FiveHourReset { get; set; }
        public long? WeeklyReset { get; set; }
        public long? FiveHourDuration { get; set; }
        public long? WeeklyDuration { get; set; }
        public int? ResetCredits { get; set; }
        public string WorkingState { get; set; }
        public string EventSource { get; set; }
        [ScriptIgnore] public DateTimeOffset Time { get { DateTimeOffset t; return DateTimeOffset.TryParse(Timestamp, out t) ? t : DateTimeOffset.MinValue; } }
        public static UsageSample From(HudData d, string source, DateTimeOffset now)
        {
            var a = d.Quota == null ? null : d.Quota.Primary; var b = d.Quota == null ? null : d.Quota.Secondary;
            return new UsageSample { Timestamp = now.ToString("o"), FiveHourUsed = a == null ? null : (double?)a.UsedPercent,
                WeeklyUsed = b == null ? null : (double?)b.UsedPercent, FiveHourRemaining = QuotaTools.Remaining(a), WeeklyRemaining = QuotaTools.Remaining(b),
                FiveHourReset = a == null ? null : a.ResetsAt, WeeklyReset = b == null ? null : b.ResetsAt,
                FiveHourDuration = a == null ? null : a.WindowDurationMins, WeeklyDuration = b == null ? null : b.WindowDurationMins,
                ResetCredits = d.ResetCount, WorkingState = d.Work.ToString(), EventSource = source };
        }
    }
    internal sealed class UsageHistory
    {
        private readonly List<UsageSample> samples = new List<UsageSample>();
        private readonly string directory;
        private readonly int days;
        private DateTime nextCleanup = DateTime.MinValue;
        public bool WriteFailed { get; private set; }
        public IList<UsageSample> Samples { get { return samples.AsReadOnly(); } }
        public UsageHistory(string directory, int retentionDays, DateTimeOffset now)
        {
            this.directory = directory; days = Math.Max(30, retentionDays);
            try {
                if (!Directory.Exists(directory)) return;
                foreach (string path in Directory.GetFiles(directory, "quota-*.jsonl").OrderBy(p => p)) {
                    if (File.GetLastWriteTimeUtc(path) < now.UtcDateTime.AddDays(-days)) continue;
                    foreach (string line in File.ReadLines(path)) { try { var s = LocalStore.Json.Deserialize<UsageSample>(line); if (s != null && s.Time >= now.AddDays(-days)) samples.Add(s); } catch { } }
                }
                samples.Sort((a,b) => a.Time.CompareTo(b.Time));
            } catch { DiagnosticLog.Write("history-read-failed", null); }
        }
        public void Append(UsageSample sample)
        {
            samples.Add(sample);
            if (sample.Time.UtcDateTime >= nextCleanup) {
                nextCleanup = sample.Time.UtcDateTime.AddHours(12); samples.RemoveAll(s => s.Time < sample.Time.AddDays(-days));
                try { if (Directory.Exists(directory)) foreach(string p in Directory.GetFiles(directory, "quota-*.jsonl")) if (File.GetLastWriteTimeUtc(p) < sample.Time.UtcDateTime.AddDays(-days)) File.Delete(p); } catch { }
            }
            try {
                Directory.CreateDirectory(directory);
                File.AppendAllText(Path.Combine(directory, "quota-" + sample.Time.UtcDateTime.ToString("yyyy-MM-dd") + ".jsonl"), LocalStore.Json.Serialize(sample) + "\n", new System.Text.UTF8Encoding(false));
                WriteFailed = false;
            } catch { WriteFailed = true; DiagnosticLog.Write("history-write-failed", null); }
        }
    }
    internal sealed class ConsumptionResult
    {
        public bool Rapid;
        public bool Adaptive;
        public bool Exhaustion;
        public bool SuggestPause;
        public double TaskWeeklyDrop;
        public double TaskDurationMinutes;
        public double? FiveHourPointsPerMinute;
        public double? WeeklyPointsPerMinute;
        public bool Alert { get { return Rapid || Adaptive || Exhaustion || SuggestPause; } }
    }
    internal static class ConsumptionDetector
    {
        public static ConsumptionResult Evaluate(IList<UsageSample> history, GuardSettings settings, DateTimeOffset now, DateTimeOffset? taskStart, DateTimeOffset lastProgress, int failures, WorkState state)
        {
            var result = new ConsumptionResult();
            var valid = history.Where(s => s.EventSource == "poll" || s.EventSource == "push").OrderBy(s => s.Time).ToList();
            if (valid.Count < 2) return result;
            var latest = valid.Last();
            if (now - latest.Time > TimeSpan.FromMinutes(3)) return result;
            for (int window = 0; window < 2; window++) {
                bool weekly = window == 1;
                int cycleStart = valid.Count - 1;
                while (cycleStart > 0 && SameCycle(valid[cycleStart - 1], valid[cycleStart], weekly)) cycleStart--;
                var anchor = valid.Skip(cycleStart).FirstOrDefault(s => s.Time >= latest.Time.AddMinutes(-settings.RapidWindowMinutes) && SameCycle(s, latest, weekly));
                var remaining = Value(latest, weekly);
                if (anchor == null || !remaining.HasValue || !Value(anchor, weekly).HasValue) continue;
                double elapsed = (latest.Time - anchor.Time).TotalMinutes, drop = Value(anchor, weekly).Value - remaining.Value;
                if (elapsed < .5) continue;
                if (weekly) result.WeeklyPointsPerMinute = Math.Max(0, drop) / elapsed;
                else result.FiveHourPointsPerMinute = Math.Max(0, drop) / elapsed;
                if (drop <= 0) continue;
                result.Rapid |= drop >= settings.RapidDropPoints;
                double speed = drop / elapsed;
                var baselineRates = new List<double>();
                for (int i = 1; i < valid.Count; i++) {
                    var a = valid[i-1]; var b = valid[i]; if (b.Time >= anchor.Time.AddMinutes(-10) || !SameCycle(a,b,weekly)) continue;
                    double mins = (b.Time-a.Time).TotalMinutes;
                    if (mins < .5 || mins > 10 || !Value(a,weekly).HasValue || !Value(b,weekly).HasValue) continue;
                    double diff = Value(a,weekly).Value - Value(b,weekly).Value;
                    if (diff > 0 && diff < settings.RapidDropPoints) baselineRates.Add(diff / mins);
                }
                if (baselineRates.Count >= 6) {
                    baselineRates.Sort(); double baseline = baselineRates[baselineRates.Count / 2];
                    result.Adaptive |= drop >= settings.AdaptiveMinDrop && speed >= baseline * settings.AdaptiveMultiplier;
                }
                long? reset = weekly ? latest.WeeklyReset : latest.FiveHourReset;
                if (reset.HasValue && reset > now.ToUnixTimeSeconds() && elapsed >= 3 && drop >= settings.AdaptiveMinDrop && remaining.Value > 0) {
                    double minutesLeft = remaining.Value / speed;
                    result.Exhaustion |= minutesLeft <= settings.ExhaustionMinutes && now.AddMinutes(minutesLeft).ToUnixTimeSeconds() < reset.Value;
                }
            }
            if (taskStart.HasValue && taskStart <= now && state != WorkState.Waiting && state != WorkState.Idle && state != WorkState.Offline) {
                var first = valid.LastOrDefault(s => s.Time <= taskStart && taskStart.Value - s.Time <= TimeSpan.FromMinutes(3));
                result.TaskDurationMinutes = (now - taskStart.Value).TotalMinutes;
                if (first != null && SameCycle(first, latest, true) && first.WeeklyRemaining.HasValue && latest.WeeklyRemaining.HasValue) {
                    result.TaskWeeklyDrop = Math.Max(0, first.WeeklyRemaining.Value - latest.WeeklyRemaining.Value);
                    result.SuggestPause = result.TaskWeeklyDrop >= settings.TaskDropPoints && result.TaskDurationMinutes >= settings.TaskMinutes &&
                        now - lastProgress >= TimeSpan.FromMinutes(settings.NoProgressMinutes) && (failures >= 2 || state == WorkState.SuspectedHung);
                }
            }
            return result;
        }
        private static double? Value(UsageSample s, bool weekly) { return weekly ? s.WeeklyRemaining : s.FiveHourRemaining; }
        private static bool SameCycle(UsageSample a, UsageSample b, bool weekly)
        {
            var ra = weekly ? a.WeeklyReset : a.FiveHourReset; var rb = weekly ? b.WeeklyReset : b.FiveHourReset;
            return ra.HasValue && rb.HasValue && ra == rb && Value(a,weekly).HasValue && Value(b,weekly).HasValue && Value(a,weekly) >= Value(b,weekly);
        }
        public static HudTone Tone(double? remaining, WorkState state, bool severe, GuardSettings settings)
        {
            if (severe) return HudTone.Red;
            if (!remaining.HasValue || remaining <= settings.LowQuotaPercent || state == WorkState.Offline) return HudTone.Gray;
            return state == WorkState.Working ? HudTone.Yellow : HudTone.Green;
        }
    }
    // Phase 2 seam only; no implementation and no interrupt RPC in this MVP.
    internal interface IActiveTurnController
    {
        bool CanIdentifyActiveTurn { get; }
        void RequestInterrupt(string threadId, string turnId);
    }
}
