using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CodexRateMonitorNative
{
    internal static class GuardProgram
    {
        [STAThread] public static void Main(string[] args)
        {
            if (Array.IndexOf(args, "--exit") >= 0) { try { using (var e = EventWaitHandle.OpenExisting("Local\\CodexQuotaGuardExit")) e.Set(); } catch { } return; }
            bool created;
            using (var mutex = new Mutex(true, "Local\\CodexQuotaGuard", out created))
            {
                if (!created) return;
                try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { Native.SetProcessDPIAware(); }
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); I18n.SetLanguage("zh-CN");
                DiagnosticLog.Configure(true, 7);
                if (!LicenseGate.Ensure()) return;
                using (var app = new GuardContext())
                using (var authorization = new LicenseWatchdog(delegate { app.ExitThread(); MessageBox.Show("服务器已确认撤销此授权（退款或作者撤销）。请联系作者。", "Codex 额度哨兵"); })) Application.Run(app);
            }
        }
    }
    internal sealed class GuardContext : ApplicationContext
    {
        private GuardSettings settings = GuardSettings.Load();
        private readonly StarHud hud;
        private readonly NotifyIcon tray;
        private readonly AppServerClient client = new AppServerClient();
        private readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer { Interval = 1000 };
        private readonly EventWaitHandle exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\CodexQuotaGuardExit");
        private readonly HudData data = new HudData { Work = WorkState.Offline, Tone = HudTone.Gray };
        private bool hidden;
        private bool disposed;
        private DateTimeOffset lastPoll = DateTimeOffset.MinValue;
        private DateTimeOffset lastAttempt = DateTimeOffset.MinValue;
        private DateTimeOffset lastWatch = DateTimeOffset.MinValue;
        private DateTimeOffset lastNotification = DateTimeOffset.MinValue;
        private int consecutiveFailures;
        private bool awaitingQuota;
        private readonly SessionWatcher sessions = new SessionWatcher();
        private readonly UsageHistory history = new UsageHistory(Path.Combine(LocalStore.Root, "history"), 30, DateTimeOffset.UtcNow);
        private readonly TiboIntelligenceService tibo = new TiboIntelligenceService(Path.Combine(LocalStore.Root, "tibo-cache.json"));
        private readonly TiboPostFeed tiboPosts = new TiboPostFeed(Path.Combine(LocalStore.Root, "tibo-post-cache.json"));
        private DateTimeOffset lastTiboPost = DateTimeOffset.MinValue;
        private readonly ResetVerifier resetVerifier = new ResetVerifier();
        private DateTimeOffset lastTibo = DateTimeOffset.MinValue;
        private DateTimeOffset lastAnalysis = DateTimeOffset.MinValue;
        private ConsumptionResult consumption = new ConsumptionResult();
        private readonly UsageChangeLog changes;
        private readonly NotificationRuntime notifications = new NotificationRuntime(LocalStore.Root);
        public GuardContext()
        {
            changes = new UsageChangeLog(Path.Combine(LocalStore.Root,"history"), System.Linq.Enumerable.LastOrDefault(history.Samples, s=>s.EventSource=="poll" || s.EventSource=="push"));
            hud = new StarHud(settings); var handle = hud.Handle;
            tray = new NotifyIcon { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Information, Text = "Codex 额度哨兵", Visible = true };
            var menu = new ContextMenuStrip();
            menu.Items.Add("立即刷新", null, delegate { Refresh(); });
            menu.Items.Add("显示/隐藏 HUD", null, delegate { hidden = !hidden; if (hidden) hud.Hide(); else { hud.Show(); Render(); } });
            menu.Items.Add("设置", null, delegate { ShowSettings(); });
            var startup = new ToolStripMenuItem("开机启动") { Checked = StartupEnabled(), CheckOnClick = true };
            startup.Click += delegate { SetStartup(startup.Checked); }; menu.Items.Add(startup);
            menu.Items.Add("查看历史", null, delegate { ShowHistory(); });
            menu.Items.Add("查看TIBO来源", null, delegate { ShowSources(); });
            menu.Items.Add("复制诊断信息", null, delegate { CopyDiagnostics(); });
            menu.Items.Add("退出", null, delegate { ExitThread(); }); tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { ShowSettings(); };
            tray.BalloonTipClicked += delegate { ShowTaskNotice(); };
            tibo.Updated += delegate(TiboSnapshot intel) { Ui(delegate { changes.Reconcile(intel,DateTimeOffset.UtcNow); resetVerifier.Verify(intel, history.Samples, DateTimeOffset.UtcNow); notifications.ObserveTibo(intel); Render(); }); };
            tiboPosts.Updated += delegate { Ui(Render); };
            client.SnapshotReceived += delegate(RateSnapshot q, int generation) { Ui(delegate { if (generation == client.Generation) Receive(q); }); };
            client.StatusChanged += delegate(string s, int generation) { Ui(delegate { if (generation == client.Generation) { awaitingQuota = false; consecutiveFailures++; data.Work = WorkState.Offline; data.Tone = HudTone.Gray; data.Alert = "连接暂不可用"; Render(); } }); };
            client.AuthRevoked += delegate(int generation, int floor) { Ui(delegate { if(generation!=client.Generation) return; DiagnosticLog.Write("auth-revoked",null); data.Work = WorkState.Offline; data.Alert = "请在Codex重新登录"; Render(); }); };
            tick.Tick += delegate { if (exitSignal.WaitOne(0)) { ExitThread(); return; } OnTick(); }; tick.Start();
            hud.Show(); Render(); Refresh();
        }
        private void Ui(Action action)
        {
            if (disposed || hud.IsDisposed) return;
            try { hud.BeginInvoke((MethodInvoker)delegate { if (!disposed) action(); }); } catch (InvalidOperationException) { }
        }
        private void OnTick()
        {
            notifications.Tick(consecutiveFailures > 0);
            if(!hidden) hud.ReassertTopmost();
            if (awaitingQuota && DateTimeOffset.UtcNow - lastPoll > TimeSpan.FromSeconds(20)) {
                awaitingQuota = false; consecutiveFailures++; client.ExpirePendingRequests();
                DiagnosticLog.Write("quota-timeout", "count=" + consecutiveFailures);
                if (consecutiveFailures >= 3) { data.Work = WorkState.Offline; data.Alert = "离线 · 正在重连"; Render(); }
            }
            if ((!client.IsRunning || !client.IsInitialized || consecutiveFailures >= 3) && (DateTimeOffset.UtcNow - lastAttempt).TotalSeconds >= Math.Min(300, 30 * Math.Pow(2, Math.Min(4, consecutiveFailures)))) Refresh();
            else if (client.IsInitialized && (DateTimeOffset.UtcNow - lastPoll).TotalSeconds >= settings.RefreshSeconds) Refresh();
            if ((DateTimeOffset.UtcNow - lastWatch).TotalSeconds >= 5) {
                lastWatch = DateTimeOffset.UtcNow; UpdateState(); Render();
            }
            if (settings.TiboEnabled && DateTimeOffset.UtcNow - lastTibo >= TimeSpan.FromMinutes(settings.TiboRefreshMinutes)) { lastTibo = DateTimeOffset.UtcNow; tibo.Refresh(); }
            if (settings.TiboEnabled && DateTimeOffset.UtcNow - lastTiboPost >= TimeSpan.FromMinutes(1)) { lastTiboPost = DateTimeOffset.UtcNow; tiboPosts.Refresh(); }
        }
        private void Refresh()
        {
            if (awaitingQuota) return;
            lastPoll = DateTimeOffset.UtcNow;
            awaitingQuota = true;
            try { if (!client.IsRunning || !client.IsInitialized || consecutiveFailures >= 3) { lastAttempt = lastPoll; if(client.IsRunning) client.RefreshRateLimits(true); else client.Start(); } else client.RequestRateLimits(); }
            catch (Exception ex) { awaitingQuota = false; consecutiveFailures++; DiagnosticLog.Write("refresh-failed", "type=" + ex.GetType().Name); data.Work = WorkState.Offline; data.Alert = "离线 · 自动重连中"; Render(); }
        }
        private void Receive(RateSnapshot q)
        {
            bool notificationWeeklyFresh = q.Secondary != null;
            if (q.ReadRequestId > 0) { awaitingQuota = false; consecutiveFailures = 0; }
            if (!q.ReplaceMissingWindows && data.Quota != null) {
                if (q.Primary == null) q.Primary = data.Quota.Primary;
                else if (!q.Primary.ResetsAt.HasValue && data.Quota.Primary != null) q.Primary.ResetsAt = data.Quota.Primary.ResetsAt;
                if (q.Secondary == null) q.Secondary = data.Quota.Secondary;
                else if (!q.Secondary.ResetsAt.HasValue && data.Quota.Secondary != null) q.Secondary.ResetsAt = data.Quota.Secondary.ResetsAt;
                if (!q.OrdinaryUsageAllowed.HasValue) q.OrdinaryUsageAllowed = data.Quota.OrdinaryUsageAllowed;
            }
            if (q.ResetCreditsUpdated || q.ReadRequestId > 0) data.ResetCount = q.AvailableResetCredits;
            data.Quota = q; data.FetchedAt = DateTimeOffset.UtcNow; data.Alert = "";
            var sample=UsageSample.From(data, q.ReadRequestId > 0 ? "poll" : "push", data.FetchedAt.Value);
            var observedChanges = changes.Record(sample,tibo.Last); history.Append(sample);
            notifications.Observe(sample, observedChanges, notificationWeeklyFresh);
            lastAnalysis = DateTimeOffset.MinValue;
            resetVerifier.Verify(tibo.Last, history.Samples, DateTimeOffset.UtcNow);
            UpdateState(); Render();
        }
        private void UpdateState()
        {
            var now = DateTimeOffset.UtcNow;
            bool present = false;
            foreach (var p in Process.GetProcessesByName("Codex")) { using (p) { if (p.Id != client.ProcessId) present = true; } }
            WorkState state = sessions.Poll(present, now);
            if (data.FetchedAt == null || consecutiveFailures >= 3 || now - data.FetchedAt > TimeSpan.FromSeconds(settings.RefreshSeconds * 3)) state = WorkState.Offline;
            if (data.Work != state) { data.Work = state; history.Append(UsageSample.From(data, "status", now)); }
            if (now - lastAnalysis >= TimeSpan.FromSeconds(30)) { consumption = ConsumptionDetector.Evaluate(history.Samples, settings, now, sessions.Started, sessions.LastProgress, sessions.FailureCount, state); lastAnalysis = now; }
            var result = consumption;
            bool resetWarning = false; DateTimeOffset scheduled;
            var publicEvent = TiboParser.Latest(tibo.Last, now);
            if (settings.TiboEnabled && !tibo.Last.Stale && !tibo.Last.Conflict && !DataFreshness.TiboDelayed(tibo.Last,now) && publicEvent != null && publicEvent.Type == TiboEventType.Scheduled && publicEvent.Kind == "global" && publicEvent.ExplicitTime && DateTimeOffset.TryParse(publicEvent.ScheduledAt, out scheduled))
                resetWarning = scheduled > now && scheduled - now <= TimeSpan.FromMinutes(settings.ResetWarningMinutes);
            data.Tone = ConsumptionDetector.Tone(QuotaTools.Minimum(data.Quota), state, result.Alert || resetWarning, settings);
            data.Alert = result.SuggestPause ? "建议检查当前任务" : result.Alert ? "额度消耗较快" : resetWarning ? "全局重置临近" : state == WorkState.Offline ? "额度可能已过期" : "";
            if (data.Quota != null && data.Quota.OrdinaryUsageAllowed == false) { if(data.Tone!=HudTone.Red) { data.Alert = "普通用量暂不可用"; data.Tone = HudTone.Gray; } }
            if ((result.Alert || resetWarning) && settings.Notifications && now - lastNotification >= TimeSpan.FromMinutes(settings.NotificationCooldownMinutes)) {
                lastNotification = now;
                tray.ShowBalloonTip(10000, result.SuggestPause ? "建议检查当前任务" : result.Alert ? "Codex 额度正在快速下降" : "公开全局重置预告临近",
                    result.SuggestPause ? "本次观察期消耗明显偏高，且较久未记录进展。建议暂停、缩小范围或降低推理强度。点击通知继续观察。" : result.Alert ? "本任务建议检查。可暂停当前任务，缩小范围；哨兵将继续观察。" : "可提前原计划中的高价值任务。公共预告与本账户到账分开验证。", ToolTipIcon.Warning);
            }
        }
        private void Render()
        {
            TiboPresentation.Apply(data, tibo.Last, resetVerifier, settings.TiboEnabled, DateTimeOffset.UtcNow);
            DataFreshness.Apply(data,tibo.Last,settings.TiboEnabled,DateTimeOffset.UtcNow);
            tiboPosts.Last.ApplyDisplay(data, settings.TiboEnabled, DateTimeOffset.UtcNow, settings.TiboLanguage);
            if (!hidden) hud.UpdateData(data, settings);
            string text = "Codex 额度哨兵 · " + QuotaTools.StateText(data.Work) + "\n5小时 " + QuotaTools.Percent(data.Quota == null ? null : QuotaTools.Remaining(data.Quota.Primary)) + " · 周额度 " + QuotaTools.Percent(data.Quota == null ? null : QuotaTools.Remaining(data.Quota.Secondary));
            tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;
        }
        private void ShowSettings()
        {
            using (var f = new Form { Text = "Codex 额度哨兵 · 设置", Font = new Font("Segoe UI", 9), AutoScaleDimensions = new SizeF(96,96), AutoScaleMode = AutoScaleMode.Dpi, Size = new Size(580, 760), MinimumSize = new Size(560, 680), StartPosition = FormStartPosition.CenterScreen })
            {
                var copy = LocalStore.Json.Deserialize<GuardSettings>(LocalStore.Json.Serialize(settings));
                var original = LocalStore.Json.Deserialize<GuardSettings>(LocalStore.Json.Serialize(settings));
                bool saved = false;
                Action preview = delegate { CopyAppearance(copy, settings); Render(); };
                var appearance = new HudAppearancePanel(copy, preview);
                var grid = new PropertyGrid { Dock = DockStyle.Fill, SelectedObject = copy, ToolbarVisible = false };
                var tabs = new TabControl { Dock = DockStyle.Fill };
                var originalPage = new TabPage("外观与原设置"); originalPage.Controls.Add(grid); originalPage.Controls.Add(appearance);
                var noticePage = new TabPage("消息提醒"); var noticePanel = new NotificationSettingsPanel(notifications); noticePage.Controls.Add(noticePanel);
                tabs.TabPages.Add(originalPage); tabs.TabPages.Add(noticePage);
                var save = new Button { Text = "保存", Dock = DockStyle.Bottom, Height = 38 };
                f.Shown += delegate {
                    var area=Screen.FromControl(f).WorkingArea;
                    int width=Math.Min(f.Width,area.Width-24),height=Math.Min(f.Height,area.Height-24);
                    if(width<f.Width||height<f.Height){f.MinimumSize=new Size(Math.Min(f.MinimumSize.Width,width),Math.Min(f.MinimumSize.Height,height));f.Size=new Size(width,height);f.Location=new Point(area.Left+(area.Width-width)/2,area.Top+(area.Height-height)/2);}
                };
                save.Click += delegate { try { if(!noticePanel.Apply())return; copy.Save(); settings = copy; saved = true; Render(); f.Close(); } catch { MessageBox.Show("无法保存设置，请检查本地目录权限。", "额度哨兵"); } };
                f.FormClosed += delegate { if (!saved) { CopyAppearance(original, settings); Render(); } };
                f.Controls.Add(tabs); f.Controls.Add(save); f.ShowDialog();
            }
        }
        private static void CopyAppearance(GuardSettings source, GuardSettings target)
        {
            target.ColorScheme = source.ColorScheme; target.AdaptiveFallbackScheme = source.AdaptiveFallbackScheme;
            target.Opacity = source.Opacity; target.Scale = source.Scale; target.FontSize = source.FontSize; target.Stars = source.Stars;
            target.TiboLanguage = source.TiboLanguage; target.AnchorCorner = source.AnchorCorner;
        }
        private void CopyDiagnostics()
        {
            UpdateState(); Render();
            try { Clipboard.SetText(GuardDiagnostics.Build(data,client.IsRunning && client.IsInitialized,consumption,tibo.Last,settings.TiboEnabled,DateTimeOffset.UtcNow)); }
            catch(System.Runtime.InteropServices.ExternalException) { DiagnosticLog.Write("clipboard-busy",null); MessageBox.Show("剪贴板暂不可用，请稍后重试。","额度哨兵"); }
        }
        private void ShowHistory()
        {
            var f = new Form { Text = "Codex 额度哨兵 · 本地历史（保留30天，显示最近2000条）", Size = new Size(820, 500), StartPosition = FormStartPosition.CenterScreen };
            var grid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill };
            foreach(string column in new[] { "采集时间", "5小时剩余", "周额度剩余", "状态", "重置卡", "来源" }) grid.Columns.Add(column, column);
            foreach(var s in System.Linq.Enumerable.Take(System.Linq.Enumerable.Reverse(history.Samples), 2000)) { WorkState state; if(!Enum.TryParse(s.WorkingState,out state)) state=WorkState.Offline; grid.Rows.Add(s.Time.ToLocalTime().ToString("MM-dd HH:mm:ss"), QuotaTools.Percent(s.FiveHourRemaining), QuotaTools.Percent(s.WeeklyRemaining), QuotaTools.StateText(state), s.ResetCredits.HasValue ? s.ResetCredits.Value.ToString() : "--", s.EventSource == "poll" ? "主动读取" : s.EventSource == "push" ? "推送" : "状态变化"); }
            f.Controls.Add(grid); f.Show();
        }
        private void ShowTaskNotice()
        {
            using (var f = new Form { Text = "建议检查当前任务", Size = new Size(440, 220), StartPosition = FormStartPosition.CenterScreen }) {
                var text = new Label { Dock = DockStyle.Fill, Padding = new Padding(20), Text = "观察到额度消耗较快，或运行较久且较少记录进展。\n\n建议检查当前任务，必要时暂停、缩小任务范围或降低推理强度。", AutoSize = false };
                var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, FlowDirection = FlowDirection.RightToLeft };
                foreach(string title in new[] { "知道了", "继续观察" }) { var b = new Button { Text = title, Width = 110 }; b.Click += delegate { lastNotification = DateTimeOffset.UtcNow; f.Close(); }; buttons.Controls.Add(b); }
                f.Controls.Add(text); f.Controls.Add(buttons); f.ShowDialog();
            }
        }
        private void ShowSources()
        {
            var f = new Form { Text = "TIBO · 公共情报来源", Size = new Size(740, 440), StartPosition = FormStartPosition.CenterScreen };
            var box = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
            var s = tibo.Last;
            box.Text = "采集时间（UTC）：" + (s.CollectedAt ?? "尚未采集") + "\r\n" + (s.Stale ? "来源暂不可用，缓存不能视为实时消息。" : s.PartialFailure ? "部分来源不可用。" : "来源读取正常。") + "\r\n公开消息与真实额度分开；相同原帖的多次转载不增加官方确定性。\r\n\r\n";
            box.Text = tiboPosts.Last.SourceDescription() + box.Text;
            foreach(var e in System.Linq.Enumerable.Take(s.Events, 12)) box.AppendText(e.Source + " · " + TiboPresentation.Label(e.Type) + "\r\n原帖：" + e.OriginalUrl + "\r\nTracker：" + e.SourceUrl + "\r\n原帖时间（UTC）：" + e.AnnouncedAt + "\r\n" + e.Text + "\r\n\r\n");
            f.Controls.Add(box); f.Show();
        }
        private const string StartupPath = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";
        private bool StartupEnabled() { using (var k = Registry.CurrentUser.OpenSubKey(StartupPath)) return k != null && k.GetValue("CodexQuotaGuard") != null; }
        private void SetStartup(bool enabled)
        {
            try { using (var k = Registry.CurrentUser.CreateSubKey(StartupPath)) { if (enabled) k.SetValue("CodexQuotaGuard", "\"" + Application.ExecutablePath + "\""); else k.DeleteValue("CodexQuotaGuard", false); } }
            catch { MessageBox.Show("开机启动设置未保存。", "Codex 额度哨兵"); }
        }
        protected override void Dispose(bool disposing)
        {
            if (!disposed) { disposed = true; tick.Stop(); tick.Dispose(); tray.Visible = false; tray.Dispose(); client.Dispose(); sessions.Dispose(); tibo.Dispose(); tiboPosts.Dispose(); notifications.Dispose(); hud.Dispose(); exitSignal.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
