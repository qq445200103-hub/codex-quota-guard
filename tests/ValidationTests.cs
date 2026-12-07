using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CodexRateMonitorNative;
internal static class ValidationTests
{
    public static void Run()
    {
        var now=DateTimeOffset.UtcNow;
        var intel=TiboParser.Combine(new TiboEvent[0],1,false,now);
        var d=new HudData {FetchedAt=now.AddMinutes(-5),Quota=new RateSnapshot {Primary=new WindowUsage {UsedPercent=23,ResetsAt=now.AddHours(1).ToUnixTimeSeconds()},Secondary=new WindowUsage {UsedPercent=7,ResetsAt=now.AddDays(3).ToUnixTimeSeconds()},PlanType="ACCOUNT_ID_SECRET"},ResetCount=2,Work=WorkState.Working,Tone=HudTone.Yellow};
        DataFreshness.Apply(d,intel,true,now);
        GuardTests.Check(d.QuotaAgeNotice=="" && d.QuotaDataAge==TimeSpan.FromMinutes(5),"quota-age-exact-five-minutes");
        DataFreshness.Apply(d,intel,true,now.AddSeconds(1));
        GuardTests.Check(d.QuotaAgeNotice=="额度数据可能过期","quota-age-over-five-minutes");
        intel.CollectedAt=now.AddMinutes(-60).ToString("o");
        GuardTests.Check(!DataFreshness.TiboDelayed(intel,now),"tibo-age-exact-sixty-minutes");
        DataFreshness.Apply(d,intel,true,now.AddSeconds(1));
        GuardTests.Check(d.TiboDetail=="TIBO 情报更新延迟" && d.TiboDataAge>TimeSpan.FromMinutes(60),"tibo-age-over-sixty-minutes");
        intel.CollectedAt=now.ToString("o"); d.FetchedAt=now;
        DataFreshness.Apply(d,intel,true,now);
        GuardTests.Check(d.QuotaAgeNotice=="","quota-age-recovers-after-success");
        var scheduled=TiboParser.Classify("Global reset at "+now.AddMinutes(10).ToString("yyyy-MM-ddTHH:mm:ssZ")+".","regular",now.AddMinutes(-1),"Codex Resets","","https://x.com/thsottiaux/status/1000000000000000001","");
        var staleIntel=TiboParser.Combine(new[]{scheduled},1,false,now.AddMinutes(-61)); staleIntel.Events.Add(scheduled);
        TiboPresentation.Apply(d,staleIntel,new ResetVerifier(),true,now);
        GuardTests.Check(d.TiboDetail=="TIBO 情报更新延迟" && !d.TiboDetail.Contains("约"),"aged-success-cache-has-no-live-countdown");
        var malicious=new TiboEvent {Type=TiboEventType.WeakSignal,AnnouncedAt=now.ToString("o"),Source="/home/demo\\prompt=PRIVATE_CODE",Text="Bearer SECRET_TOKEN; account=SECRET_ACCOUNT; prompt=SECRET_PROMPT"};
        intel.Events.Add(malicious);
        GuardDiagnostics.RecordError("/home/demo\\SECRET_TOKEN");
        DiagnosticLog.Write("tibo-source-failed","Bearer SECRET_TOKEN /home/demo");
        var text=GuardDiagnostics.Build(d,true,new ConsumptionResult {FiveHourPointsPerMinute=.2,WeeklyPointsPerMinute=.01},intel,true,now);
        GuardTests.Check(!text.Contains("SECRET") && !text.Contains("Bearer") && !text.Contains("C:\\") && !text.Contains("ACCOUNT_ID") && !text.Contains("PRIVATE_CODE"),"diagnostics-allowlist-no-private-strings");
        GuardTests.Check(text.Split(new[]{Environment.NewLine},StringSplitOptions.RemoveEmptyEntries).Length==15,"diagnostics-exactly-fifteen-fields");
        GuardTests.Check(text.Contains("0.2百分点/分钟") && text.Contains("程序版本："+BuildVersion.Value) && text.Contains("TIBO来源采集失败"),"diagnostics-version-speed-safe-error");
        var before=Sample(now.AddMinutes(-1),77,94,2); var after=Sample(now,74,93,2);
        string dir=Path.Combine("work","changes-test-"+Guid.NewGuid().ToString("N")); var log=new UsageChangeLog(dir,before);
        var events=log.Record(after,intel);
        GuardTests.Check(events.Count==2 && events.Any(e=>e.Window=="周额度" && e.Delta==-1) && events.Any(e=>e.Window=="5小时" && e.Delta==-3),"actual-change-events-include-signed-delta");
        GuardTests.Check(log.Record(after,intel).Count==0 && Directory.GetFiles(dir,"changes-*.jsonl").Sum(p=>File.ReadLines(p).Count())==2,"unchanged-polls-do-not-repeat-change-log");
        var unknown=Sample(now.AddMinutes(1),74,93,2); unknown.FiveHourRemaining=null; unknown.WeeklyRemaining=null; unknown.ResetCredits=null;
        GuardTests.Check(log.Record(unknown,intel).Count==0,"unavailable-data-not-logged-as-zero");
        var low=Sample(now.AddMinutes(-1),70,2,2); var reset=Sample(now,100,100,2);
        intel.Events.Clear();
        var resetLog=new UsageChangeLog(Path.Combine("work","reset-test-"+Guid.NewGuid().ToString("N")),low);
        var resetEvents=resetLog.Record(reset,intel);
        GuardTests.Check(resetEvents.First(e=>e.Window=="周额度").Classification=="未知重置" && resetEvents.First(e=>e.Window=="周额度").Evidence.Contains("疑似全局/自然重置"),"weekly-two-to-hundred-is-not-automatically-tibo");
        low.WeeklyReset=now.AddSeconds(-15).ToUnixTimeSeconds(); reset.WeeklyReset=now.AddDays(7).ToUnixTimeSeconds();
        GuardTests.Check(ResetClassifier.Quota(low,reset,true,intel,now)=="自然周期刷新","reset-cycle-advance-classifies-natural");
        var publicReset=TiboParser.Classify("Reset all propagated.","regular",now.AddSeconds(-30),"Codex Resets","","https://x.com/thsottiaux/status/1000000000000000002","");
        intel=TiboParser.Combine(new[]{publicReset},1,false,now); low.WeeklyReset=now.AddDays(2).ToUnixTimeSeconds();
        GuardTests.Check(ResetClassifier.Quota(low,reset,true,intel,now)=="TIBO Global Reset","future-cycle-plus-nearby-public-global-event");
        reset.ResetCredits=1;
        GuardTests.Check(ResetClassifier.Quota(low,reset,true,intel,now)=="未知重置","credit-consumption-prevents-global-attribution"); reset.ResetCredits=2;
        intel.Conflict=true;
        GuardTests.Check(ResetClassifier.Quota(low,reset,true,intel,now)=="未知重置","conflict-prevents-global-attribution"); intel.Conflict=false;
        low.Timestamp=now.AddMinutes(-20).ToString("o");
        GuardTests.Check(ResetClassifier.Quota(low,reset,true,intel,now)=="未知重置","long-observation-gap-prevents-global-attribution"); low.Timestamp=now.AddMinutes(-1).ToString("o");
        var update=resetLog.Reconcile(intel,now);
        GuardTests.Check(update.Any(e=>e.Window=="周额度" && e.Classification=="TIBO Global Reset"),"late-public-feed-reconciles-observed-reset");
        GuardTests.Check(resetLog.Reconcile(intel,now).Count==0,"crosscheck-update-is-not-repeated");
        var cardBefore=Sample(now.AddMinutes(-1),70,70,2); var cardAfter=Sample(now,70,70,3);
        var cards=new UsageChangeLog(Path.Combine("work","cards-test-"+Guid.NewGuid().ToString("N")),cardBefore);
        var creditEvent=cards.Record(cardAfter,TiboParser.Combine(new TiboEvent[0],1,false,now));
        GuardTests.Check(creditEvent.Count==1 && creditEvent[0].Summary=="检测到新增重置卡 +1" && creditEvent[0].Classification=="公共消息尚未交叉确认","card-increase-event-before-public-corroboration");
        var bank=TiboParser.Classify("Banked reset confirmed landed.","banked",now.AddSeconds(-30),"Codex Reset Radar","","https://x.com/thsottiaux/status/1000000000000000003","");
        var bankIntel=TiboParser.Combine(new[]{bank},1,false,now);
        GuardTests.Check(cards.Reconcile(bankIntel,now).Single().Classification=="已与TIBO公开消息对应","banked-credit-public-crosscheck");
        var states=new[]{WorkState.Idle,WorkState.Working,WorkState.Working,WorkState.Working,WorkState.Working};
        var remaining=new[]{80.0,80.0,80.0,10.0,8.0}; var severe=new[]{false,false,true,false,true};
        var colors=new[]{HudTone.Green,HudTone.Yellow,HudTone.Red,HudTone.Gray,HudTone.Red};
        for(int i=0;i<states.Length;i++) GuardTests.Check(ConsumptionDetector.Tone(remaining[i],states[i],severe[i],new GuardSettings())==colors[i],"state-transition-"+i+"-"+colors[i]);
        var samples=new List<UsageSample> {Sample(now.AddMinutes(-5),80,90,2),Sample(now,77,89,2)};
        samples[1].FiveHourReset=samples[0].FiveHourReset; samples[1].WeeklyReset=samples[0].WeeklyReset;
        var rate=ConsumptionDetector.Evaluate(samples,new GuardSettings(),now,null,now,0,WorkState.Working);
        GuardTests.Check(rate.FiveHourPointsPerMinute==.6 && rate.WeeklyPointsPerMinute==.2,"observed-consumption-speed");
        var verifier=new ResetVerifier();
        var distantBefore=Sample(now.AddHours(-1),10,2,2); var distantAfter=Sample(now,90,100,2);
        var publicIntel=TiboParser.Combine(new[]{publicReset},1,false,now);
        verifier.Verify(publicIntel,new[]{distantBefore,distantAfter},now);
        GuardTests.Check(verifier.Confirmation==null,"hud-verifier-rejects-wide-low-high-pair");
        samples[1].FiveHourRemaining=80; samples[1].WeeklyRemaining=90;
        GuardTests.Check(ConsumptionDetector.Evaluate(samples,new GuardSettings(),now,null,now,0,WorkState.Idle).FiveHourPointsPerMinute==0,"observed-zero-speed-with-stable-samples");
    }
    private static UsageSample Sample(DateTimeOffset at,double a,double b,int cards)
    {
        return new UsageSample {Timestamp=at.ToString("o"),FiveHourRemaining=a,WeeklyRemaining=b,FiveHourReset=at.AddHours(2).ToUnixTimeSeconds(),WeeklyReset=at.AddDays(2).ToUnixTimeSeconds(),ResetCredits=cards,WorkingState="Working",EventSource="poll"};
    }
}
