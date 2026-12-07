using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using CodexRateMonitorNative;
internal static class GuardTests
{
    private static int passed;
    internal static void Check(bool condition, string name) { if (!condition) throw new Exception(name); passed++; Console.WriteLine("PASS " + name); }
    [STAThread] public static int Main(string[] args)
    {
        try {
            Check(SessionWatcher.Classify(true, "activity", 20) == WorkState.Working, "working");
            Check(SessionWatcher.Classify(true, "task_complete", 2) == WorkState.Idle, "idle");
            Check(SessionWatcher.Classify(true, "waitingOnUserInput", 10) == WorkState.Waiting, "waiting");
            Check(SessionWatcher.Classify(true, "activity", 100) == WorkState.SuspectedHung, "suspected-hung");
            Check(SessionWatcher.Classify(true, "activity", 1000) == WorkState.Idle, "old-session-idle");
            Check(SessionWatcher.Classify(false, "activity", 1) == WorkState.Offline, "offline");
            var q = new RateSnapshot { Primary = new WindowUsage { UsedPercent = 11 }, Secondary = new WindowUsage { UsedPercent = 98 } };
            Check(QuotaTools.Minimum(q) == 2, "dangerous-window-primary-number");
            var config = new GuardSettings();
            Check(ConsumptionDetector.Tone(8, WorkState.Working, true, config) == HudTone.Red, "rapid-overrides-low-quota");
            Check(ConsumptionDetector.Tone(8, WorkState.Working, false, config) == HudTone.Gray, "low-quota-gray");
            Check(ConsumptionDetector.Tone(80, WorkState.Working, false, config) == HudTone.Yellow, "working-yellow");
            Check(ConsumptionDetector.Tone(80, WorkState.Idle, false, config) == HudTone.Green, "idle-green");
            var t = DateTimeOffset.UtcNow;
            var official = LocalStore.Json.DeserializeObject("{\"rateLimits\":{\"primary\":{\"usedPercent\":22,\"windowDurationMins\":300}},\"rateLimitsByLimitId\":{\"codex\":{\"primary\":{\"usedPercent\":80,\"windowDurationMins\":10080},\"secondary\":{\"usedPercent\":10,\"windowDurationMins\":300}}},\"rateLimitResetCredits\":{\"availableCount\":2,\"credits\":[]},\"ordinaryUsageAllowed\":false}") as System.Collections.Generic.Dictionary<string,object>;
            var normalized = AppServerClient.ParseRateLimitsContainer(official);
            Check(normalized.Primary.UsedPercent == 10 && normalized.Secondary.UsedPercent == 80, "multi-bucket-and-swapped-window");
            Check(normalized.AvailableResetCredits == 2 && normalized.ResetCreditsUpdated, "official-reset-count");
            Check(normalized.OrdinaryUsageAllowed == false, "ordinary-permission-false");
            Check(AppServerClient.ParseRateLimitsContainer(LocalStore.Json.DeserializeObject("{\"rateLimits\":{\"primary\":{\"windowDurationMins\":300}}}") as System.Collections.Generic.Dictionary<string,object>) == null, "missing-usage-not-zero");
            var samples = new System.Collections.Generic.List<UsageSample>();
            for (int i = 0; i <= 5; i++) samples.Add(new UsageSample { Timestamp=t.AddMinutes(i-5).ToString("o"), FiveHourRemaining=80-i, FiveHourReset=t.AddHours(3).ToUnixTimeSeconds(), WeeklyRemaining=90-i, WeeklyReset=t.AddDays(4).ToUnixTimeSeconds(), EventSource="poll" });
            Check(ConsumptionDetector.Evaluate(samples, config, t, null, t, 0, WorkState.Working).Rapid, "five-minute-rapid-drop");
            samples[5].FiveHourRemaining=100; samples[5].WeeklyRemaining=100;
            Check(!ConsumptionDetector.Evaluate(samples, config, t, null, t, 0, WorkState.Working).Alert, "reset-increase-not-consumption");
            samples[0].FiveHourRemaining=80; samples[1].FiveHourRemaining=75; samples[2].FiveHourRemaining=100; samples[3].FiveHourRemaining=99.5; samples[4].FiveHourRemaining=99; samples[5].FiveHourRemaining=98.5;
            for(int i=0;i<samples.Count;i++) samples[i].WeeklyRemaining=100;
            Check(!ConsumptionDetector.Evaluate(samples, config, t, null, t, 0, WorkState.Working).Rapid,"mid-window-reset-breaks-consumption-segment");
            var adaptive=new System.Collections.Generic.List<UsageSample>();
            for(int i=0;i<8;i++) adaptive.Add(new UsageSample {Timestamp=t.AddMinutes(-30+i).ToString("o"),FiveHourRemaining=90-.1*i,FiveHourReset=t.AddHours(2).ToUnixTimeSeconds(),EventSource="poll"});
            for(int i=0;i<6;i++) adaptive.Add(new UsageSample {Timestamp=t.AddMinutes(-5+i).ToString("o"),FiveHourRemaining=88-.4*i,FiveHourReset=t.AddHours(2).ToUnixTimeSeconds(),EventSource="poll"});
            var anomaly=ConsumptionDetector.Evaluate(adaptive,config,t,null,t,0,WorkState.Working);
            Check(anomaly.Adaptive && !anomaly.Rapid,"personal-baseline-anomaly");
            for(int i=8;i<adaptive.Count;i++) adaptive[i].FiveHourRemaining=5-.4*(i-8);
            Check(ConsumptionDetector.Evaluate(adaptive,config,t,null,t,0,WorkState.Working).Exhaustion,"exhaust-before-reset");
            var task=new System.Collections.Generic.List<UsageSample> {new UsageSample {Timestamp=t.AddMinutes(-21).ToString("o"),WeeklyRemaining=80,WeeklyReset=t.AddDays(2).ToUnixTimeSeconds(),EventSource="poll"},new UsageSample {Timestamp=t.ToString("o"),WeeklyRemaining=74,WeeklyReset=t.AddDays(2).ToUnixTimeSeconds(),EventSource="poll"}};
            Check(ConsumptionDetector.Evaluate(task,config,t,t.AddMinutes(-20),t.AddMinutes(-9),2,WorkState.SuspectedHung).SuggestPause,"suggest-pause-with-cost-duration-low-progress");
            Check(!ConsumptionDetector.Evaluate(task,config,t,t.AddMinutes(-20),t.AddMinutes(-9),2,WorkState.Waiting).SuggestPause,"waiting-is-not-low-progress-failure");
            string temp=Path.Combine("work","history-test-"+Guid.NewGuid().ToString("N"));
            var local=new UsageHistory(temp,30,t); local.Append(task[0]); local.Append(task[1]);
            Check(new UsageHistory(temp,30,t).Samples.Count==2,"history-round-trip");
            config.AutoInterrupt=true; config.Normalize(); Check(!config.AutoInterrupt,"auto-interrupt-disabled");
            TestTibo();
            ValidationTests.Run();
            HudTests.Run();
            using (var bitmap = StarHud.Render(new HudData { Quota = q }, config, 1)) {
                Check(bitmap.GetPixel(0, 0).A == 0 && bitmap.GetPixel(150, 121).A == 0, "transparent-background");
                Directory.CreateDirectory("work"); bitmap.Save("work/hud-preview.png", ImageFormat.Png);
            }
            Console.WriteLine("Passed: " + passed); return 0;
        } catch(Exception e) { Console.WriteLine("FAIL " + e.Message); return 1; }
    }
    private static void TestTibo()
    {
        var fixtures = LocalStore.Json.DeserializeObject(File.ReadAllText("tests/fixtures/tibo-events.json")) as System.Collections.Generic.Dictionary<string,object>;
        foreach(var raw in (System.Collections.IEnumerable)fixtures["cases"]) {
            var row=raw as System.Collections.Generic.Dictionary<string,object>;
            var e=TiboParser.Classify(JsonFields.Text(row,"text"),JsonFields.Text(row,"kind"),DateTimeOffset.Parse(JsonFields.Text(row,"at")),"fixture","https://example.invalid/",JsonFields.Text(row,"url"),JsonFields.Text(row,"scheduled"));
            Check(e.Type.ToString()==JsonFields.Text(row,"expected"),"fixture-"+e.Type+"-"+JsonFields.Text(row,"at"));
        }
        var now=DateTimeOffset.Parse("2026-10-08T06:00:00Z");
        var a=TiboParser.ParseResets(File.ReadAllText("tests/fixtures/tracker-resets.json"));
        var b=TiboParser.ParseRadar(File.ReadAllText("tests/fixtures/tracker-radar.html"));
        Check(a.Count==2 && b.Count==1 && b[0].Type==TiboEventType.GlobalResetCompleted,"tracker-adapters-offline");
        var s=TiboParser.Combine(a,1,false,now);
        var failed=TiboIntelligenceService.MergeSuccessful(s,new System.Collections.Generic.List<TiboEvent>[] {null,null},now.AddMinutes(15));
        Check(failed.Stale && failed.Events.Count==2 && failed.CollectedAt==s.CollectedAt,"network-failure-cache-retained");
        var other=TiboParser.Classify("Banked reset confirmed landed.","banked",a[0].Time,"conflicting","https://example.invalid/",a[0].OriginalUrl,"");
        var conflict=TiboParser.Combine(new[] { a[0],other },2,false,now);
        Check(conflict.Conflict,"conflicting-types");
        var schedule1=TiboParser.Classify("Global reset at 2026-10-08T14:00:00Z.","regular",now.AddMinutes(-10),"one","",a[0].OriginalUrl,"");
        var schedule2=TiboParser.Classify("Global reset at 2026-10-08T15:00:00Z.","regular",now.AddMinutes(-10),"two","",a[0].OriginalUrl,"");
        Check(TiboParser.Combine(new[] {schedule1,schedule2},2,false,now).Conflict,"conflicting-scheduled-times");
        var verifier=new ResetVerifier();
        var d=new HudData { Quota=new RateSnapshot {Secondary=new WindowUsage {UsedPercent=40}} };
        TiboPresentation.Apply(d,conflict,verifier,true,now);
        Check(d.TiboTitle.Contains("冲突") && !d.TiboDetail.Contains("分"),"conflict-no-countdown");
        var staleSchedule=TiboParser.Combine(new[] {schedule1},1,false,now); staleSchedule.Stale=true;
        TiboPresentation.Apply(d,staleSchedule,verifier,true,now); Check(!d.TiboDetail.Contains("约"),"stale-schedule-no-countdown");
        var healthySchedule=TiboParser.Combine(new[] {schedule1},1,false,now);
        TiboPresentation.Apply(d,healthySchedule,verifier,true,now); Check(d.TiboDetail.Contains("约") && d.Advice.Contains("高价值"),"confirmed-global-schedule-advice");
        s=TiboParser.Combine(a,1,false,now); TiboPresentation.Apply(d,s,verifier,true,now);
        Check(d.Advice.Contains("正常使用"),"banked-schedule-not-global-burn-advice");
        var oldEvents=new System.Collections.Generic.List<TiboEvent>();
        for(int i=0;i<5;i++) oldEvents.Add(TiboParser.Classify("Reset all propagated.","regular",now.AddDays(-25+i*5),"fixture","","https://x.com/thsottiaux/status/10000000000000000"+i,""));
        TiboPresentation.Apply(d,TiboParser.Combine(oldEvents,1,false,now),verifier,true,now);
        Check(d.TiboTitle.Contains("统计预测") && d.TiboDetail.Contains("未确认"),"history-statistics-only-attention-window");
        Check(!d.TiboDetail.Contains("约") && d.Advice.Contains("不建议"),"history-forecast-no-precise-countdown-or-burn");
        var ev=TiboParser.Classify("Reset all propagated.","regular",now.AddMinutes(-10),"Codex Resets","",a[0].OriginalUrl,"");
        s=TiboParser.Combine(new[] {ev},1,false,now);
        var history=new System.Collections.Generic.List<UsageSample> {
            new UsageSample {Timestamp=now.AddMinutes(-11).ToString("o"),WeeklyRemaining=8,WeeklyReset=now.AddDays(2).ToUnixTimeSeconds(),ResetCredits=2,EventSource="poll"},
            new UsageSample {Timestamp=now.AddMinutes(-9).ToString("o"),WeeklyRemaining=99,WeeklyReset=now.AddDays(7).ToUnixTimeSeconds(),ResetCredits=2,EventSource="poll"}
        };
        verifier.Verify(s,history,now); Check(verifier.Confirmation!=null && verifier.Confirmation.Contains("全局"),"global-account-verification");
        var notVerified=new ResetVerifier(); history[0].WeeklyReset=now.AddMinutes(-10).ToUnixTimeSeconds(); notVerified.Verify(s,history,now);
        Check(notVerified.Confirmation==null,"natural-weekly-reset-not-global");
        var bank=TiboParser.Classify("Banked reset confirmed landed.","banked",now.AddMinutes(-10),"Codex Resets","",other.OriginalUrl,"");
        s=TiboParser.Combine(new[] {bank},1,false,now); history[1].ResetCredits=3;
        notVerified.Verify(s,history,now); Check(notVerified.Confirmation!=null && notVerified.Confirmation.Contains("重置卡"),"banked-account-verification");
    }
}
