using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace CodexRateMonitorNative
{
    // Adapted from abhuri/windowscodexmonitor: bounded 64KB tail and 90/600s
    // activity aging. Incremental reads + filesystem events are local extensions.
    internal sealed class SessionWatcher : IDisposable
    {
        private sealed class Signal
        {
            public WorkState State;
            public DateTimeOffset Activity;
            public DateTimeOffset Progress;
            public DateTimeOffset? Started;
            public int Failures;
            public long Position;
        }
        private readonly Dictionary<string, Signal> signals = new Dictionary<string, Signal>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> changed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly object gate = new object();
        private FileSystemWatcher watcher;
        public DateTimeOffset? Started { get; private set; }
        public DateTimeOffset LastProgress { get; private set; }
        public int FailureCount { get; private set; }
        public int ActiveSessions { get; private set; }
        public SessionWatcher()
        {
            string root = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (string.IsNullOrWhiteSpace(root)) root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
            root = Path.Combine(root, "sessions");
            if (!Directory.Exists(root)) return;
            try {
                watcher = new FileSystemWatcher(root, "*.jsonl") { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName };
                watcher.Changed += delegate(object s, FileSystemEventArgs e) { Queue(e.FullPath); };
                watcher.Created += delegate(object s, FileSystemEventArgs e) { Queue(e.FullPath); };
                watcher.Renamed += delegate(object s, RenamedEventArgs e) { Queue(e.FullPath); };
                watcher.Error += delegate { DiagnosticLog.Write("session-watcher-overflow", null); Seed(root); };
                watcher.EnableRaisingEvents = true;
                Seed(root);
            } catch { DiagnosticLog.Write("session-watcher-unavailable", null); }
        }
        private void Seed(string root)
        {
            for (int i = 0; i < 2; i++) {
                string day = Path.Combine(root, DateTime.Now.AddDays(-i).ToString("yyyy"), DateTime.Now.AddDays(-i).ToString("MM"), DateTime.Now.AddDays(-i).ToString("dd"));
                try { if (Directory.Exists(day)) foreach (string p in Directory.GetFiles(day, "*.jsonl", SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).Take(16)) Queue(p); } catch { }
            }
        }
        private void Queue(string path) { lock (gate) { if (changed.Count < 256) changed.Add(path); } }
        public WorkState Poll(bool processPresent, DateTimeOffset now)
        {
            string[] pending; lock(gate) { pending = changed.ToArray(); changed.Clear(); }
            foreach (string path in pending) ReadTail(path);
            foreach (string path in signals.Where(p => now - p.Value.Activity > TimeSpan.FromHours(1)).Select(p => p.Key).ToArray()) signals.Remove(path);
            var active = signals.Values.Where(s => s.State != WorkState.Idle && now - s.Activity <= TimeSpan.FromMinutes(10)).OrderByDescending(s => s.Activity).ToList();
            ActiveSessions = active.Count; Started = active.Select(s => s.Started).Where(s => s.HasValue).OrderBy(s => s).FirstOrDefault();
            LastProgress = active.Count == 0 ? now : active.Max(s => s.Progress);
            FailureCount = active.Sum(s => s.Failures);
            if (!processPresent) return WorkState.Offline;
            if (active.Count == 0) return WorkState.Idle;
            if (active.Any(s => s.State != WorkState.Waiting && (now - s.Activity).TotalSeconds <= 90)) return WorkState.Working;
            if (active.All(s => s.State == WorkState.Waiting)) return WorkState.Waiting;
            return WorkState.SuspectedHung;
        }
        private void ReadTail(string path)
        {
            try {
                Signal s; if (!signals.TryGetValue(path, out s)) { s = new Signal { State = WorkState.Idle }; signals[path] = s; }
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
                    long start = s.Position > 0 && s.Position <= f.Length ? s.Position : Math.Max(0, f.Length - 65536);
                    if (f.Length - start > 262144) start = Math.Max(0, f.Length - 65536);
                    f.Position = start;
                    byte[] bytes = new byte[(int)(f.Length - start)]; int read = f.Read(bytes, 0, bytes.Length);
                    int complete = Array.LastIndexOf(bytes, (byte)10, read - 1, read);
                    if (complete < 0) return;
                    s.Position = start + complete + 1;
                    string tail = Encoding.UTF8.GetString(bytes, 0, complete + 1);
                    foreach (string line in tail.Split('\n')) ApplyEvent(line, s);
                }
            } catch { /* Locked/partial logs do not take down the HUD. */ }
        }
        private static void ApplyEvent(string line, Signal s)
        {
            try {
                var e = LocalStore.Json.DeserializeObject(line) as Dictionary<string, object>;
                var p = JsonFields.Dict(e, "payload"); string type = JsonFields.Text(p, "type"), wrapper = JsonFields.Text(e, "type");
                DateTimeOffset at; if (!DateTimeOffset.TryParse(JsonFields.Text(e, "timestamp"), out at) || at > DateTimeOffset.UtcNow.AddMinutes(1)) return;
                if (wrapper != "event_msg" && wrapper != "response_item") return;
                if (type == "task_complete" || type == "turn_aborted" || type == "turn_completed") { s.State = WorkState.Idle; s.Started = null; s.Failures = 0; s.Activity = at; return; }
                if (type == "waitingOnApproval" || type == "waitingOnUserInput" || type == "request_user_input" || type == "approval_request") { s.State = WorkState.Waiting; s.Activity = at; return; }
                if (type == "task_started" || type == "turn_started" || type == "user_message") { s.Started = at; s.Failures = 0; s.Progress = at; }
                // User input / tool completion / agent messages count as observable
                // progress; no semantic evaluation or persistence of body text.
                if (type == "function_call_output" || type == "agent_message" || type == "task_started") s.Progress = at;
                if (type == "error" || type == "turn_failed" || type == "tool_error") s.Failures++;
                if (type == "token_count") return; // quota bookkeeping alone is not work
                if (!string.IsNullOrEmpty(type)) { s.State = WorkState.Working; s.Activity = at; }
            } catch { }
        }
        internal static WorkState Classify(bool present, string type, int age)
        {
            if (!present) return WorkState.Offline;
            if (type == "task_complete" || type == "turn_aborted" || age > 600) return WorkState.Idle;
            if (type == "waitingOnApproval" || type == "waitingOnUserInput") return WorkState.Waiting;
            return age <= 90 ? WorkState.Working : WorkState.SuspectedHung;
        }
        public void Dispose() { if (watcher != null) watcher.Dispose(); }
    }
    internal static class JsonFields
    {
        public static Dictionary<string, object> Dict(Dictionary<string, object> source, string key) { object value; return source != null && source.TryGetValue(key, out value) ? value as Dictionary<string, object> : null; }
        public static string Text(Dictionary<string, object> source, string key) { object value; return source != null && source.TryGetValue(key, out value) && value != null ? Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) : ""; }
    }
}
