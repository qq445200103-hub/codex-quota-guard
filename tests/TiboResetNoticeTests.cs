using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CodexRateMonitorNative;

internal static class TiboResetNoticeTests {
    private static int passed;
    private static readonly DateTimeOffset Published=DateTimeOffset.Parse("2026-10-17T16:21:13Z");
    private const string Link="https://x.com/thsottiaux/status/2111492738025959922";
    private const string Quote="Landing sometime today by EOD PST";
    private static void Check(bool ok,string name){if(!ok)throw new Exception(name);passed++;Console.WriteLine("PASS "+name);}
    private static TiboEvent Parse(string kind="regular",string deadline="2026-10-18T07:00:00Z",string url=Link){
        return TiboParser.ParseResets(LocalStore.Json.Serialize(new {events=new object[0],scheduled=new {text=Quote,reset_type=kind,announced_at=Published.ToString("o"),scheduled_for=deadline,tweet_url=url}})).Single();
    }
    private static TiboSnapshot Snapshot(TiboEvent e,DateTimeOffset now){return TiboParser.Combine(new[]{e},1,false,now);}
    private sealed class Store:INoticePersistence {public NoticeState Value=new NoticeState();public NoticeState Load(){return Value;}public void Save(NoticeState value){Value=value;}}
    private sealed class Sender:INotificationTransport {
        public readonly List<NoticeMessage> Sent=new List<NoticeMessage>();public bool IsSimulation{get{return false;}}
        public Task<NoticeResult> SendAsync(NoticeMessage message,string token,CancellationToken cancel){Sent.Add(message);return Task.FromResult(new NoticeResult{Status="accepted"});}public void Dispose(){}
    }
    public static int Main(){try{Run().GetAwaiter().GetResult();Console.WriteLine("TIBO reset notice tests passed: "+passed);return 0;}catch(Exception ex){Console.WriteLine("FAIL "+ex.Message);return 1;}}
    private static async Task Run(){
        var e=Parse();var now=Published.AddHours(1);
        Check(e.Type==TiboEventType.GlobalResetAnnounced&&e.Kind=="global","recorded-landing-promise-is-a-third-party-announcement");
        Check(!e.ExplicitTime&&string.IsNullOrEmpty(e.ScheduledAt),"end-of-day-is-never-an-exact-official-reset-time");
        Check(NoticeTime.Parse(e.TrackerDeadlineAt)==DateTimeOffset.Parse("2026-10-18T07:00:00Z"),"tracker-expiry-is-kept-separate-from-official-time");
        var mapped=ExistingTiboNoticeAdapter.Convert(Snapshot(e,now),now);
        Check(mapped.Count==1&&mapped[0].Evidence==NoticeEvidence.ThirdParty,"tracker-announcement-never-gains-official-verification");
        Check(mapped[0].ScheduledAt==null&&mapped[0].ProviderPlan=="unknown","no-invented-time-or-plan-eligibility");
        Check(mapped[0].Summary.Contains("非官方")||mapped[0].Summary.Contains("不作官方"),"notice-states-estimate-boundary");
        Check(!NotificationEngine.VoiceEligible(mapped[0],now),"recorded-tracker-announcement-cannot-trigger-paid-phone");
        var late=Published.AddHours(10);Check(ExistingTiboNoticeAdapter.Convert(Snapshot(e,late),late).Count==1,"upcoming-end-of-day-notice-is-not-lost-after-six-hours");
        var expired=DateTimeOffset.Parse("2026-10-18T09:01:00Z");Check(ExistingTiboNoticeAdapter.Convert(Snapshot(e,expired),expired).Count==0,"old-deadline-notice-eventually-expires");
        Check(Parse("banked").Type==TiboEventType.BankedResetAnnounced,"landing-banked-credit-stays-a-card-announcement");
        Check(TiboParser.Classify(Quote,"unknown",Published,"Codex Resets","",Link,"").Type==TiboEventType.None,"reply-without-reset-context-does-not-claim-global-reset");
        Check(TiboParser.Classify("Landing today?","regular",Published,"Codex Resets","",Link,"").Type==TiboEventType.WeakSignal,"question-is-not-a-firm-landing-commitment");
        Check(TiboParser.Classify("No reset today, landing tomorrow","regular",Published,"Codex Resets","",Link,"").Type==TiboEventType.None,"negative-reset-text-remains-excluded");
        Check(Parse("regular","2026-10-18T07:00:00Z","https://example.invalid/post").Type==TiboEventType.WeakSignal,"missing-original-link-does-not-produce-an-announcement");
        foreach(string bad in new[]{"invalid","2026-10-16T07:00:00Z","2026-10-21T07:00:00Z"})Check(string.IsNullOrEmpty(Parse("regular",bad).TrackerDeadlineAt),"invalid-past-or-distant-estimate-rejected-"+bad);
        Check(TiboParser.Classify("Done and dusted","regular",Published,"Codex Resets","",Link,"").Type==TiboEventType.GlobalResetCompleted,"typed-reset-completion-idom-is-recognized");
        Check(TiboParser.Classify("Done and dusted","unknown",Published,"Codex Resets","",Link,"").Type==TiboEventType.None,"ordinary-done-message-is-not-a-reset");
        var complete=TiboParser.Classify("Day 15/ Nevermind, we're still cooking... and reset. Enjoy.","regular",Published,"Codex Resets","",Link,"");
        Check(complete.Type==TiboEventType.GlobalResetCompleted,"recorded-day15-completion-is-not-a-weak-signal");
        Check(TiboParser.Classify("Done","regular",Published,"Codex Resets","",Link,"").Type==TiboEventType.GlobalResetCompleted,"typed-short-completion-is-recognized");
        Check(TiboParser.Classify("Done","unknown",Published,"Codex Resets","",Link,"").Type==TiboEventType.None,"unrelated-done-is-not-a-reset");
        var completionNotice=ExistingTiboNoticeAdapter.Convert(Snapshot(complete,now),now);
        Check(completionNotice.Count==1&&completionNotice[0].Kind==NoticeKind.GlobalCompleted&&completionNotice[0].Evidence==NoticeEvidence.ThirdParty&&!NotificationEngine.VoiceEligible(completionNotice[0],now),"completion-only-sends-honest-text-never-upcoming-phone");
        var data=new HudData();TiboPresentation.Apply(data,Snapshot(e,now),new ResetVerifier(),true,now);
        Check(data.TiboTitle.Contains("重置预告")&&data.TiboDetail.Contains("待核验")&&!data.TiboDetail.Contains("约"),"hud-shows-unverified-forecast-without-countdown");
        var options=new NotificationOptions{WechatEnabled=true,ClawBotEnabled=true,VoiceEnabled=true,VoiceGlobalResetEnabled=true,TiboDoubleCallEnabled=true,VoiceDailyMax=20};var sender=new Sender();var store=new Store();
        using(var engine=new NotificationEngine(store,sender,()=>options,()=>new NotificationSecret{Token="FAKE_TEST_TOKEN_NOT_REAL_01234567",RecipientId="test-owner"},()=>now,new ExistingLicenseNoticeEntitlements())){
            engine.PrimeTibo(new GuardNotice[0]);engine.PrimeTibo(mapped);engine.PrimeTibo(mapped);await engine.PumpAsync(true);
            Check(sender.Sent.Count==2&&sender.Sent.All(m=>m.Channel!="voice"),"fresh-announcement-notifies-both-text-channels-once-no-phone");
            Check(engine.CallsToday()==0&&sender.Sent.All(m=>m.Content.Contains("第三方情报")),"no-paid-budget-and-honest-third-party-copy");
        }
    }
}
