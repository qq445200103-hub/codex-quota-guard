// Portions copied from D1NOOO/codex-usage-monitor, MIT (see licenses/).
// Changes: official reset count, read/push compatibility, redaction, request
// bounds, guard identity, and graceful child shutdown without killing Codex.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace CodexRateMonitorNative
{
    internal sealed class AppServerClient : IDisposable
    {
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private readonly object writeLock = new object();
        private readonly object requestLock = new object();
        private readonly HashSet<int> rateLimitRequests = new HashSet<int>();
        private Process process;
        private Thread outputThread;
        private Thread errorThread;
        private int requestId = 10;
        private int generation;
        private bool disposed;

        public event Action<RateSnapshot, int> SnapshotReceived;
        public event Action<string, int> StatusChanged;
        public event Action<int, int> AuthRevoked;

        // Raised whenever the server pushes account/rateLimits/updated. On a
        // long-lived app-server this proves the channel delivers fresh data.
        public event Action<int> UpdateNotificationReceived;

        public bool IsInitialized { get; private set; }
        public int ProcessId { get { try { return process != null && !process.HasExited ? process.Id : -1; } catch { return -1; } } }
        public int Generation { get { return Interlocked.CompareExchange(ref generation, 0, 0); } }
        public int LatestRequestId { get { return Interlocked.CompareExchange(ref requestId, 0, 0); } }

        public bool IsRunning
        {
            get
            {
                try
                {
                    return process != null && !process.HasExited;
                }
                catch
                {
                    return false;
                }
            }
        }

        public void Start()
        {
            if (IsRunning)
                return;

            if (process != null)
            {
                process.Dispose();
                process = null;
            }

            Exception lastError = null;
            foreach (CodexExecutable candidate in NativeCodexResolver.FindCandidates())
            {
                try
                {
                    DiagnosticLog.Write(
                        "app-server-candidate",
                        "executable=" + SafeExecutableName(candidate.FileName));
                    StartCandidate(candidate);
                    return;
                }
                catch (Exception ex)
                {
                    DiagnosticLog.Write(
                        "app-server-candidate-failed",
                        "executable=" + SafeExecutableName(candidate.FileName) +
                        " type=" + ex.GetType().Name);
                    lastError = ex;
                    DisposeProcess();
                }
            }

            if (lastError == null)
                throw new FileNotFoundException(I18n.T("CliMissing"));

            throw new InvalidOperationException(
                I18n.T("CliMissing") + " " + lastError.Message, lastError);
        }

        private void StartCandidate(CodexExecutable candidate)
        {
            if (candidate == null || string.IsNullOrWhiteSpace(candidate.FileName))
                throw new FileNotFoundException(I18n.T("CliMissing"));

            var startInfo = new ProcessStartInfo();
            startInfo.FileName = candidate.FileName;
            startInfo.Arguments = candidate.Arguments;
            startInfo.UseShellExecute = false;
            startInfo.CreateNoWindow = true;
            startInfo.WindowStyle = ProcessWindowStyle.Hidden;
            startInfo.RedirectStandardInput = true;
            startInfo.RedirectStandardOutput = true;
            startInfo.RedirectStandardError = true;
            startInfo.StandardOutputEncoding = Encoding.UTF8;
            startInfo.StandardErrorEncoding = Encoding.UTF8;

            process = Process.Start(startInfo);
            int startedGeneration = Interlocked.Increment(ref generation);
            Process startedProcess = process;
            IsInitialized = false;
            DiagnosticLog.Write(
                "app-server-started",
                "pid=" + process.Id.ToString(CultureInfo.InvariantCulture) +
                " executable=" + SafeExecutableName(candidate.FileName));

            outputThread = new Thread(new ThreadStart(
                delegate { ReadOutput(startedProcess, startedGeneration); }));
            outputThread.IsBackground = true;
            outputThread.Name = "Codex app-server output";
            outputThread.Start();

            errorThread = new Thread(new ThreadStart(
                delegate { DrainErrors(startedProcess); }));
            errorThread.IsBackground = true;
            errorThread.Name = "Codex app-server errors";
            errorThread.Start();

            var initialize = new Dictionary<string, object>();
            initialize["method"] = "initialize";
            initialize["id"] = 1;
            var clientInfo = new Dictionary<string, object>();
            clientInfo["name"] = "codex-quota-guard";
            clientInfo["title"] = "Codex Quota Guard";
            clientInfo["version"] = BuildVersion.Value;
            var capabilities = new Dictionary<string, object>();
            capabilities["experimentalApi"] = true;
            capabilities["requestAttestation"] = false;
            capabilities["optOutNotificationMethods"] = new[]
            {
                "thread/started",
                "thread/status/changed",
                "thread/tokenUsage/updated"
            };
            var parameters = new Dictionary<string, object>();
            parameters["clientInfo"] = clientInfo;
            parameters["capabilities"] = capabilities;
            initialize["params"] = parameters;
            Send(initialize);
        }

        public void RequestRateLimits()
        {
            if (!IsInitialized)
                return;
            int id = Interlocked.Increment(ref requestId);
            lock (requestLock)
            {
                if (rateLimitRequests.Count > 0) return;
                rateLimitRequests.Add(id);
            }
            DiagnosticLog.Write(
                "rate-request",
                "id=" + id.ToString(CultureInfo.InvariantCulture));
            var message = new Dictionary<string, object>();
            message["method"] = "account/rateLimits/read";
            message["id"] = id;
            message["params"] = new Dictionary<string, object>();
            Send(message);
        }

        public void ExpirePendingRequests() { lock(requestLock) rateLimitRequests.Clear(); }

        // Full child restart. NOT part of the normal refresh loop any more --
        // periodic refresh uses lightweight account/rateLimits/read requests on
        // the long-lived server (see MonitorContext). Kept only as an occasional
        // resync when the read channel looks pinned.
        public void RefreshRateLimits(bool force = false)
        {
            if (!force && !IsInitialized)
                return;

            // account/rateLimits/read can remain pinned to the snapshot captured when
            // a long-lived app-server starts. Recreate the local child so each resync
            // reads current server-side limits.
            DiagnosticLog.Write("app-server-refresh", "action=restart");
            DisposeProcess();
            Start();
        }

        private void ReadOutput(Process current, int startedGeneration)
        {
            try
            {
                string line;
                while (!disposed &&
                       (line = current.StandardOutput.ReadLine()) != null)
                {
                    if (startedGeneration != Generation)
                        break;
                    ProcessMessage(line, startedGeneration);
                }
            }
            catch (Exception ex)
            {
                DiagnosticLog.Write("app-server-read-failed", "type=" + ex.GetType().Name);
                RaiseStatus(I18n.T("ServiceError"), startedGeneration);
            }
            finally
            {
                if (startedGeneration == Generation)
                    IsInitialized = false;
                DiagnosticLog.Write("app-server-output-ended", null);
            }
        }

        private void DrainErrors(Process current)
        {
            try
            {
                bool reported = false;
                while (!disposed && current.StandardError.ReadLine() != null)
                {
                    if (!reported)
                    {
                        DiagnosticLog.Write("app-server-stderr", "content=redacted");
                        reported = true;
                    }
                }
            }
            catch
            {
            }
        }

        private void ProcessMessage(string line, int startedGeneration)
        {
            if (startedGeneration != Generation)
                return;
            Dictionary<string, object> message;
            try
            {
                message = json.DeserializeObject(line) as Dictionary<string, object>;
            }
            catch
            {
                DiagnosticLog.Write("app-server-invalid-json", null);
                return;
            }
            if (message == null)
                return;

            int id;
            if (TryInt(message, "id", out id) && id == 1)
            {
                if (message.ContainsKey("error"))
                {
                    DiagnosticLog.Write("app-server-initialize-error", null);
                    RaiseStatus(I18n.T("InitializationFailed"), startedGeneration);
                    return;
                }
                var initialized = new Dictionary<string, object>();
                initialized["method"] = "initialized";
                Send(initialized);
                IsInitialized = true;
                DiagnosticLog.Write("app-server-initialized", null);
                RequestRateLimits();
                return;
            }

            bool isRateResponse = false;
            if (TryInt(message, "id", out id))
            {
                lock (requestLock)
                {
                    if (rateLimitRequests.Contains(id))
                    {
                        rateLimitRequests.Remove(id);
                        isRateResponse = true;
                    }
                }
            }

            if (isRateResponse)
            {
                if (message.ContainsKey("error"))
                {
                    var error = GetDictionary(message, "error");
                    string detail = GetString(error, "message");
                    if (string.IsNullOrEmpty(detail))
                        detail = DescribeRawMessage(message);
                    DiagnosticLog.Write(
                        "rate-response-error",
                        "id=" + id.ToString(CultureInfo.InvariantCulture) +
                        " error=redacted");
                    if (IsAuthRevokedError(error))
                        RaiseAuthRevoked(startedGeneration, LatestRequestId);
                    else
                        RaiseStatus(GetRateLimitErrorStatus(message), startedGeneration);
                    return;
                }
                var result = GetDictionary(message, "result");
                RateSnapshot snapshot = ParseReadResult(result);
                if (snapshot != null)
                    snapshot.ReadRequestId = id;
                DiagnosticLog.Write(
                    "rate-response",
                    "id=" + id.ToString(CultureInfo.InvariantCulture) +
                    " raw=" + DescribeRateLimitsContainer(result) +
                    " parsed=" + DescribeSnapshot(snapshot));
                if (snapshot != null)
                    RaiseSnapshot(snapshot, startedGeneration);
                else RaiseStatus(I18n.T("ServiceError"), startedGeneration);
                return;
            }

            string method = GetString(message, "method");
            if (method == "account/rateLimits/updated")
            {
                var parameters = GetDictionary(message, "params");
                RateSnapshot snapshot = ParseRateLimitsContainer(parameters);
                DiagnosticLog.Write(
                    "rate-notification",
                    "raw=" + DescribeRateLimitsContainer(parameters) +
                    " parsed=" + DescribeSnapshot(snapshot));
                Action<int> notificationHandler = UpdateNotificationReceived;
                if (notificationHandler != null)
                    notificationHandler(startedGeneration);
                if (snapshot != null)
                    RaiseSnapshot(snapshot, startedGeneration);
            }
        }

        private RateSnapshot ParseReadResult(Dictionary<string, object> result)
        {
            RateSnapshot snapshot = ParseRateLimitsContainer(result);
            if (snapshot != null)
                snapshot.ReplaceMissingWindows = true;
            return snapshot;
        }

        internal static RateSnapshot ParseRateLimitsContainer(Dictionary<string, object> source)
        {
            if (source == null)
                return null;
            var byId = GetDictionary(source, "rateLimitsByLimitId");
            RateSnapshot snapshot = byId != null ? ParseSnapshot(GetDictionary(byId, "codex")) : null;
            if (!HasUsageWindow(snapshot)) snapshot = ParseSnapshot(GetDictionary(source, "rateLimits"));
            if (!HasUsageWindow(snapshot)) snapshot = ParseSnapshot(source);
            if (!HasUsageWindow(snapshot)) return null;
            var credits = GetDictionary(source, "rateLimitResetCredits");
            int count;
            if (credits != null && TryInt(credits, "availableCount", out count) && count >= 0) {
                snapshot.AvailableResetCredits = count; snapshot.ResetCreditsUpdated = true;
            }
            object permission;
            if (source.TryGetValue("ordinaryUsageAllowed", out permission) && permission is bool) snapshot.OrdinaryUsageAllowed = (bool)permission;
            snapshot.Timestamp = DateTimeOffset.UtcNow;
            return snapshot;
        }

        private static RateSnapshot ParseByLimitId(Dictionary<string, object> byId)
        {
            if (byId == null)
                return null;

            RateSnapshot snapshot = ParseSnapshot(GetDictionary(byId, "codex"));
            if (HasUsageWindow(snapshot))
                return snapshot;

            foreach (object raw in byId.Values)
            {
                snapshot = ParseSnapshot(raw as Dictionary<string, object>);
                if (HasUsageWindow(snapshot))
                    return snapshot;
            }

            return null;
        }

        private static bool HasUsageWindow(RateSnapshot snapshot)
        {
            return snapshot != null && (snapshot.Primary != null || snapshot.Secondary != null);
        }

        private static string DescribeRateLimitsContainer(Dictionary<string, object> source)
        {
            if (source == null)
                return "null";

            var parts = new List<string>();
            AppendSnapshotDescription(parts, "rateLimits", GetDictionary(source, "rateLimits"));
            var byId = GetDictionary(source, "rateLimitsByLimitId");
            AppendSnapshotDescription(parts, "byId.codex", GetDictionary(byId, "codex"));
            AppendSnapshotDescription(parts, "direct", source);
            return parts.Count == 0 ? "no-windows" : string.Join(";", parts.ToArray());
        }

        private static void AppendSnapshotDescription(
            List<string> parts,
            string name,
            Dictionary<string, object> source)
        {
            if (source == null)
                return;
            var primary = GetDictionary(source, "primary");
            var secondary = GetDictionary(source, "secondary");
            if (primary == null && secondary == null)
                return;
            parts.Add(
                name + "{primary=" + DescribeRawWindow(primary) +
                ",secondary=" + DescribeRawWindow(secondary) + "}");
        }

        private static string DescribeRawWindow(Dictionary<string, object> source)
        {
            if (source == null)
                return "null";
            double used;
            long duration;
            long reset;
            return "used=" + (TryDouble(source, "usedPercent", out used)
                    ? used.ToString("0.###", CultureInfo.InvariantCulture)
                    : "missing") +
                ",duration=" + (TryLong(source, "windowDurationMins", out duration)
                    ? duration.ToString(CultureInfo.InvariantCulture)
                    : "missing") +
                ",reset=" + (TryLong(source, "resetsAt", out reset)
                    ? reset.ToString(CultureInfo.InvariantCulture)
                    : "missing");
        }

        internal static string DescribeSnapshot(RateSnapshot snapshot)
        {
            if (snapshot == null)
                return "null";
            return "primary=" + DescribeWindow(snapshot.Primary) +
                ",secondary=" + DescribeWindow(snapshot.Secondary);
        }

        private static string DescribeWindow(WindowUsage usage)
        {
            if (usage == null)
                return "null";
            return "used=" + usage.UsedPercent.ToString("0.###", CultureInfo.InvariantCulture) +
                ",duration=" + (usage.WindowDurationMins.HasValue
                    ? usage.WindowDurationMins.Value.ToString(CultureInfo.InvariantCulture)
                    : "missing") +
                ",reset=" + (usage.ResetsAt.HasValue
                    ? usage.ResetsAt.Value.ToString(CultureInfo.InvariantCulture)
                    : "missing");
        }

        private static string SafeExecutableName(string path)
        {
            try
            {
                return string.IsNullOrWhiteSpace(path) ? "unknown" : Path.GetFileName(path);
            }
            catch
            {
                return "unknown";
            }
        }

        private static string DescribeRawMessage(Dictionary<string, object> message)
        {
            try
            {
                string json = new JavaScriptSerializer().Serialize(message);
                return json.Length > 400 ? json.Substring(0, 400) : json;
            }
            catch
            {
                return "(unserializable)";
            }
        }

        private static string GetRateLimitErrorStatus(Dictionary<string, object> message)
        {
            var error = GetDictionary(message, "error");
            string text = GetString(error, "message") ?? string.Empty;
            if (text.IndexOf("chatgpt authentication required", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("api key auth is not supported", StringComparison.OrdinalIgnoreCase) >= 0)
                return I18n.T("ChatGptAuthRequired");

            return I18n.T("NotSignedIn");
        }

        private static bool IsAuthRevokedError(Dictionary<string, object> error)
        {
            if (error == null)
                return false;
            string code = GetString(error, "code");
            if (string.Equals(code, "token_revoked", StringComparison.OrdinalIgnoreCase))
                return true;
            var data = GetDictionary(error, "data");
            code = GetString(data, "code");
            if (string.Equals(code, "token_revoked", StringComparison.OrdinalIgnoreCase))
                return true;
            string detail = GetString(error, "message");
            return detail != null &&
                detail.IndexOf("token_revoked", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static RateSnapshot ParseSnapshot(Dictionary<string, object> source)
        {
            if (source == null)
                return null;
            var snapshot = new RateSnapshot();
            AddWindow(snapshot, ParseWindow(GetDictionary(source, "primary")), true);
            AddWindow(snapshot, ParseWindow(GetDictionary(source, "secondary")), false);
            snapshot.PlanType = GetString(source, "planType");
            return snapshot;
        }

        private static void AddWindow(
            RateSnapshot snapshot,
            WindowUsage usage,
            bool wasPrimary)
        {
            if (usage == null)
                return;

            // The service normally returns the 5-hour window as primary and the
            // 7-day window as secondary. When the 5-hour limit is disabled, the
            // remaining 7-day window can move to primary, so duration is the
            // stable identifier and position is only a legacy fallback.
            if (usage.WindowDurationMins.HasValue && Math.Abs(usage.WindowDurationMins.Value - 300) <= 15)
            {
                snapshot.Primary = usage;
                return;
            }
            if (usage.WindowDurationMins.HasValue && Math.Abs(usage.WindowDurationMins.Value - 10080) <= 504)
            {
                snapshot.Secondary = usage;
                return;
            }

            // Unknown durations stay unknown; never relabel another bucket as 5h/7d.
        }

        private static WindowUsage ParseWindow(Dictionary<string, object> source)
        {
            if (source == null)
                return null;
            var usage = new WindowUsage();
            double used;
            if (!TryDouble(source, "usedPercent", out used) || double.IsNaN(used) || double.IsInfinity(used)) return null;
            usage.UsedPercent = Math.Max(0, Math.Min(100, used));
            long value;
            if (TryLong(source, "windowDurationMins", out value))
                usage.WindowDurationMins = value;
            if (TryLong(source, "resetsAt", out value))
                usage.ResetsAt = value;
            return usage;
        }

        private void Send(Dictionary<string, object> message)
        {
            lock (writeLock)
            {
                if (!IsRunning)
                    return;
                process.StandardInput.WriteLine(json.Serialize(message));
                process.StandardInput.Flush();
            }
        }

        private void RaiseSnapshot(RateSnapshot snapshot, int startedGeneration)
        {
            Action<RateSnapshot, int> handler = SnapshotReceived;
            if (handler != null)
                handler(snapshot, startedGeneration);
        }

        private void RaiseStatus(string status, int startedGeneration)
        {
            Action<string, int> handler = StatusChanged;
            if (handler != null)
                handler(status, startedGeneration);
        }

        private void RaiseAuthRevoked(int startedGeneration, int latestRequestId)
        {
            Action<int, int> handler = AuthRevoked;
            if (handler != null)
                handler(startedGeneration, latestRequestId);
        }

        private static Dictionary<string, object> GetDictionary(
            Dictionary<string, object> source, string key)
        {
            if (source == null)
                return null;
            object value;
            if (!source.TryGetValue(key, out value) || value == null)
                return null;
            return value as Dictionary<string, object>;
        }

        private static string GetString(Dictionary<string, object> source, string key)
        {
            if (source == null)
                return null;
            object value;
            return source.TryGetValue(key, out value) && value != null
                ? Convert.ToString(value, CultureInfo.InvariantCulture)
                : null;
        }

        private static bool TryInt(Dictionary<string, object> source, string key, out int value)
        {
            value = 0;
            if (source == null)
                return false;
            object raw;
            if (!source.TryGetValue(key, out raw) || raw == null)
                return false;
            try
            {
                value = Convert.ToInt32(raw, CultureInfo.InvariantCulture);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryLong(Dictionary<string, object> source, string key, out long value)
        {
            value = 0;
            if (source == null)
                return false;
            object raw;
            if (!source.TryGetValue(key, out raw) || raw == null)
                return false;
            try
            {
                value = Convert.ToInt64(raw, CultureInfo.InvariantCulture);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static double GetDouble(Dictionary<string, object> source, string key)
        {
            double value;
            return TryDouble(source, key, out value) ? value : 0;
        }

        private static bool TryDouble(
            Dictionary<string, object> source,
            string key,
            out double value)
        {
            value = 0;
            if (source == null)
                return false;
            object raw;
            if (!source.TryGetValue(key, out raw) || raw == null)
                return false;
            try
            {
                value = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            IsInitialized = false;

            DisposeProcess();
        }

        private void DisposeProcess()
        {
            IsInitialized = false;
            lock (requestLock)
                rateLimitRequests.Clear();

            Process current = process;
            process = null;

            try
            {
                if (current != null && !current.HasExited)
                {
                    current.StandardInput.Close();
                    if (!current.WaitForExit(1000))
                        DiagnosticLog.Write("child-shutdown-pending", null);
                }
            }
            catch
            {
            }

            try
            {
                if (outputThread != null && outputThread != Thread.CurrentThread)
                    outputThread.Join(1000);
                if (errorThread != null && errorThread != Thread.CurrentThread)
                    errorThread.Join(1000);
            }
            catch
            {
            }
            outputThread = null;
            errorThread = null;

            if (current != null)
                current.Dispose();
        }
    }

    internal sealed class CodexExecutable
    {
        public string FileName { get; private set; }
        public string Arguments { get; private set; }

        public CodexExecutable(string fileName, string arguments)
        {
            FileName = fileName;
            Arguments = arguments;
        }
    }

    internal static class NativeCodexResolver
    {
        public static IEnumerable<CodexExecutable> FindCandidates()
        {
            string bundled = FindBundledInDesktopApp();
            if (!string.IsNullOrEmpty(bundled))
                yield return DirectExecutable(bundled);

            foreach (string directory in CandidatePathDirectories())
            {
                string native = FindNativeUnderNpmDirectory(directory);
                if (!string.IsNullOrEmpty(native))
                    yield return DirectExecutable(native);
            }

            foreach (string directory in CandidatePathDirectories())
            {
                string executable = Path.Combine(directory, "codex.exe");
                if (File.Exists(executable) &&
                    executable.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) < 0)
                    yield return DirectExecutable(executable);

                string command = Path.Combine(directory, "codex.cmd");
                if (File.Exists(command))
                    yield return CmdWrapper(command);

                string script = Path.Combine(directory, "codex.ps1");
                if (File.Exists(script))
                    yield return PowerShellWrapper(script);
            }
        }

        private static CodexExecutable DirectExecutable(string path)
        {
            return new CodexExecutable(path, "app-server");
        }

        private static CodexExecutable CmdWrapper(string path)
        {
            return new CodexExecutable(
                Environment.GetEnvironmentVariable("COMSPEC") ?? "cmd.exe",
                "/d /c " + Quote(path) + " app-server");
        }

        private static CodexExecutable PowerShellWrapper(string path)
        {
            string powerShell = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "WindowsPowerShell",
                "v1.0",
                "powershell.exe");
            if (!File.Exists(powerShell))
                powerShell = "powershell.exe";

            return new CodexExecutable(
                powerShell,
                "-NoProfile -ExecutionPolicy Bypass -File " + Quote(path) + " app-server");
        }

        private static string Quote(string value)
        {
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        private static string FindBundledInDesktopApp()
        {
            foreach (Process process in DesktopAppProcess.GetRunningProcesses())
            {
                try
                {
                    string path = process.MainModule == null ? null : process.MainModule.FileName;
                    string executable = FindBundledNearExecutable(path);
                    if (!string.IsNullOrEmpty(executable))
                        return executable;
                }
                catch
                {
                }
                finally
                {
                    process.Dispose();
                }
            }
            return null;
        }

        private static string FindBundledNearExecutable(string desktopExecutable)
        {
            if (string.IsNullOrWhiteSpace(desktopExecutable))
                return null;
            string directory;
            try
            {
                directory = Path.GetDirectoryName(desktopExecutable);
            }
            catch
            {
                return null;
            }
            if (string.IsNullOrEmpty(directory))
                return null;

            foreach (string candidate in new[]
            {
                Path.Combine(directory, "resources", "codex.exe"),
                Path.Combine(directory, "codex.exe")
            })
            {
                if (File.Exists(candidate))
                    return candidate;
            }

            return null;
        }

        private static IEnumerable<string> CandidatePathDirectories()
        {
            var values = new List<string>();
            string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            values.AddRange(path.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrEmpty(appData))
                values.Add(Path.Combine(appData, "npm"));

            return values
                .Select(delegate(string value) { return value.Trim().Trim('"'); })
                .Where(Directory.Exists)
                .Distinct(StringComparer.OrdinalIgnoreCase);
        }

        private static string FindNativeUnderNpmDirectory(string commandDirectory)
        {
            if (!File.Exists(Path.Combine(commandDirectory, "codex.cmd")) &&
                !Directory.Exists(Path.Combine(commandDirectory, "node_modules", "@openai", "codex")))
                return null;

            string packageRoot = Path.Combine(
                commandDirectory, "node_modules", "@openai", "codex", "node_modules");
            if (!Directory.Exists(packageRoot))
                return null;

            try
            {
                string[] files = Directory.GetFiles(packageRoot, "codex.exe", SearchOption.AllDirectories);
                return files.FirstOrDefault(delegate(string file)
                {
                    return file.IndexOf(@"\vendor\", StringComparison.OrdinalIgnoreCase) >= 0 &&
                           file.EndsWith(@"\bin\codex.exe", StringComparison.OrdinalIgnoreCase);
                });
            }
            catch
            {
                return null;
            }
        }
    }

    internal static class DesktopAppProcess
    {
        private static readonly string[] ProcessNames = { "ChatGPT", "Codex" };

        public static IEnumerable<Process> GetRunningProcesses()
        {
            foreach (string processName in ProcessNames)
            {
                Process[] processes;
                try
                {
                    processes = Process.GetProcessesByName(processName);
                }
                catch
                {
                    continue;
                }

                foreach (Process process in processes)
                    yield return process;
            }
        }

        public static bool IsDesktopAppProcess(Process process)
        {
            if (process == null)
                return false;

            string name;
            try
            {
                name = process.ProcessName;
            }
            catch
            {
                return false;
            }

            if (string.Equals(name, "Codex", StringComparison.OrdinalIgnoreCase))
                return true;

            return string.Equals(name, "ChatGPT", StringComparison.OrdinalIgnoreCase);
        }
    }

    internal static class DiagnosticLog
    {
        private static readonly object Sync = new object();
        private static bool enabled;
        private static int retentionDays = 7;
        private static DateTime nextCleanupUtc = DateTime.MinValue;

        public static string DirectoryPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "CodexQuotaGuard",
                    "logs");
            }
        }

        public static void Configure(bool isEnabled, int days)
        {
            lock (Sync)
            {
                enabled = isEnabled;
                retentionDays = Math.Max(1, Math.Min(30, days));
                nextCleanupUtc = DateTime.MinValue;
            }
            CleanupIfDue();
        }

        public static void Write(string eventName, string details)
        {
            GuardDiagnostics.RecordError(eventName);
            // Periodic samples remain in history for speed calculations. Routine
            // RPC traces are suppressed; changes-*.jsonl records actual changes.
            if(eventName=="rate-request" || eventName=="rate-response" || eventName=="rate-notification") return;
            lock (Sync)
            {
                if (!enabled)
                    return;
                try
                {
                    Directory.CreateDirectory(DirectoryPath);
                    string path = Path.Combine(
                        DirectoryPath,
                        "usage-" + DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) +
                        ".log");
                    string line = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) +
                        " " + Clean(eventName);
                    if (!string.IsNullOrWhiteSpace(details))
                        line += " " + Clean(details);
                    File.AppendAllText(path, line + Environment.NewLine, new UTF8Encoding(false));
                }
                catch
                {
                }
            }
        }

        public static void CleanupIfDue()
        {
            lock (Sync)
            {
                if (!enabled || DateTime.UtcNow < nextCleanupUtc)
                    return;
                nextCleanupUtc = DateTime.UtcNow.AddHours(1);
                try
                {
                    if (!Directory.Exists(DirectoryPath))
                        return;
                    DateTime cutoff = DateTime.UtcNow.Date.AddDays(1 - retentionDays);
                    foreach (string path in Directory.GetFiles(DirectoryPath, "usage-*.log"))
                    {
                        try
                        {
                            if (File.GetLastWriteTimeUtc(path) < cutoff)
                                File.Delete(path);
                        }
                        catch
                        {
                        }
                    }
                }
                catch
                {
                }
            }
        }

        private static string Clean(string value)
        {
            return (value ?? string.Empty)
                .Replace('\r', ' ')
                .Replace('\n', ' ')
                .Replace('\t', ' ');
        }
    }

    internal sealed class RateSnapshot
    {
        public DateTimeOffset Timestamp { get; set; }
        public int? AvailableResetCredits { get; set; }
        public bool ResetCreditsUpdated { get; set; }
        public bool? OrdinaryUsageAllowed { get; set; }
        public WindowUsage Primary { get; set; }
        public WindowUsage Secondary { get; set; }
        public string PlanType { get; set; }
        public bool ReplaceMissingWindows { get; set; }
        public int ReadRequestId { get; set; }
    }

    internal sealed class WindowUsage
    {
        public double UsedPercent { get; set; }
        public long? WindowDurationMins { get; set; }
        public long? ResetsAt { get; set; }
    }

    internal sealed class ResetCreditsInfo
    {
        public int AvailableCount { get; set; }

        // Local-time snapshots of the earliest expiring available credit.
        public DateTime? EarliestExpiry { get; set; }
        public DateTime? EarliestGranted { get; set; }

        public string FormatEarliestExpiry()
        {
            return EarliestExpiry.HasValue
                ? EarliestExpiry.Value.ToString("MM-dd", CultureInfo.CurrentCulture)
                : "--";
        }

        // Elapsed fraction of the earliest credit's lifetime, for the thin
        // lifetime bar. 0 when the grant timestamp is unknown.
        public double ElapsedFraction()
        {
            if (!EarliestExpiry.HasValue || !EarliestGranted.HasValue)
                return 0d;
            double total = (EarliestExpiry.Value - EarliestGranted.Value).TotalHours;
            if (total <= 0d)
                return 0d;
            double elapsed = (DateTime.Now - EarliestGranted.Value).TotalHours;
            return Math.Max(0d, Math.Min(1d, elapsed / total));
        }
    }

}
