using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using CodexRateMonitorNative;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

internal static class NotificationTests {
    private static int passed;
    private const string FakeToken="FAKE_PUSHPLUS_TOKEN_FOR_TEST_0123456789";
    private static void Check(bool value,string name){if(!value)throw new Exception(name);passed++;Console.WriteLine("PASS "+name);}
    private sealed class Store : INoticePersistence {
        public string Json;public bool FailSave,FailLoad;
        public NoticeState Load(){if(FailLoad)throw new IOException();return Json==null?new NoticeState():LocalStore.Json.Deserialize<NoticeState>(Json);}
        public void Save(NoticeState s){if(FailSave)throw new IOException();Json=LocalStore.Json.Serialize(s);}
    }
    private sealed class Transport : INotificationTransport {
        public int Calls;public bool Simulation;public Queue<NoticeResult> Results=new Queue<NoticeResult>();public readonly List<NoticeMessage> Messages=new List<NoticeMessage>();
        public bool IsSimulation {get{return Simulation;}}
        public Task<NoticeResult> SendAsync(NoticeMessage m,string token,CancellationToken cancel){Calls++;Messages.Add(m);return Task.FromResult(Results.Count==0?new NoticeResult{Status="accepted"}:Results.Dequeue());}
        public void Dispose(){}
    }
    private sealed class HeldTransport : INotificationTransport {
        public int Calls;public readonly TaskCompletionSource<NoticeResult> Result=new TaskCompletionSource<NoticeResult>();
        public bool IsSimulation {get{return false;}}
        public Task<NoticeResult> SendAsync(NoticeMessage m,string token,CancellationToken cancel){Interlocked.Increment(ref Calls);return Result.Task;}
        public void Dispose(){}
    }
    private sealed class Fixture : IDisposable {
        public DateTimeOffset Now=DateTimeOffset.Parse("2026-10-15T15:30:00Z");public readonly Store Store;public readonly Transport Transport;
        public NotificationOptions Options=new NotificationOptions{WechatEnabled=true,VoiceEnabled=true};public NotificationSecret Secret=new NotificationSecret{Token=FakeToken,RecipientId="recipient-a"};public NotificationEngine Engine;
        public Fixture():this(new Store(),new Transport()){}
        public Fixture(Store s,Transport t){Store=s;Transport=t;Engine=new NotificationEngine(s,t,delegate{return Options;},delegate{return Secret;},delegate{return Now;},new ExistingLicenseNoticeEntitlements());}
        public GuardNotice Event(string id,NoticeKind kind,NoticeEvidence evidence){return new GuardNotice{Id=id,Kind=kind,Evidence=evidence,DetectedAt=NoticeTime.Iso(Now),PublishedAt=NoticeTime.Iso(Now),ScheduledAt=NoticeTime.Iso(Now.AddMinutes(30)),ExpiresAt=NoticeTime.Iso(Now.AddMinutes(10)),OfficialUrl="https://x.com/thsottiaux/status/123456789",ProviderPlan="all",Sources=new List<string>{"可信云公告"}};}
        public UsageSample Sample(double? week,long cycle){return new UsageSample{Timestamp=NoticeTime.Iso(Now),WeeklyRemaining=week,WeeklyReset=cycle,FiveHourRemaining=50,EventSource="poll"};}
        public void Restart(){Engine.Dispose();Engine=new NotificationEngine(Store,Transport,delegate{return Options;},delegate{return Secret;},delegate{return Now;},new ExistingLicenseNoticeEntitlements());}
        public void Dispose(){Engine.Dispose();}
    }
    private sealed class Handler : HttpMessageHandler {
        public string Body;public Uri Uri;public HttpMethod Method;public int Code=200;public string Response="{\"code\":200,\"data\":\"0123456789abcdef0123456789abcdef\"}";public bool Throw;public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken c){Calls++;Uri=r.RequestUri;Method=r.Method;Body=await r.Content.ReadAsStringAsync();if(Throw)throw new HttpRequestException(FakeToken);return new HttpResponseMessage((HttpStatusCode)Code){Content=new StringContent(Response)};}
    }
    [STAThread]public static int Main(){try{RunAsync().GetAwaiter().GetResult();UiTests();Console.WriteLine("Notification tests passed: "+passed);return 0;}catch(Exception e){Console.WriteLine("FAIL "+e.Message);return 1;}}
    private static async Task RunAsync(){
        var defaults=new NotificationOptions();Check(!defaults.WechatEnabled&&!defaults.VoiceEnabled,"all-external-channels-off-by-default");Check(defaults.WeeklyThreshold==20&&new GuardSettings().LowQuotaPercent==10,"wechat-20-does-not-change-hud-10");
        defaults.VoiceDailyMax=100;defaults.VoiceCooldownMinutes=0;defaults.Normalize();Check(defaults.VoiceDailyMax==20&&defaults.VoiceCooldownMinutes>=60,"voice-options-enforce-bounds");
        Check(NoticeTime.Beijing(DateTimeOffset.Parse("2026-10-15T16:01:00Z")).Day==16,"beijing-day-independent-of-host-zone");Check(NoticeTime.Parse("2026-10-15 12:00:00")==DateTimeOffset.MinValue,"timezone-free-remote-time-rejected");
        foreach(string invalid in new[]{"http://x.com/thsottiaux/status/1","https://evil.example/thsottiaux/status/1","https://x.com/other/status/1","https://contact@example.com/thsottiaux/status/1"})Check(NoticeTime.Official(invalid)=="","official-post-identity-allowlist");
        Check(NoticeTime.Official("https://twitter.com/thsottiaux/status/1?x=2")=="https://x.com/thsottiaux/status/1","cross-source-post-canonicalization");
        var handler=new Handler();using(var sender=new PushPlusNotificationTransport(handler)){
            var msg=new NoticeMessage{Channel="wechat",Title="安全标题",Content="测试正文",Deadline=DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeMilliseconds()};
            var r=await sender.SendAsync(msg,FakeToken,CancellationToken.None);var body=LocalStore.Json.Deserialize<Dictionary<string,object>>(handler.Body);
            Check(handler.Uri.AbsoluteUri=="https://www.pushplus.plus/send"&&handler.Method==HttpMethod.Post,"https-fixed-host-post-only");Check(!handler.Uri.AbsoluteUri.Contains(FakeToken)&&body["token"].ToString()==FakeToken,"token-only-in-json-body");
            Check(body["channel"].ToString()=="wechat"&&!body.ContainsKey("topic")&&!body.ContainsKey("to")&&!body.ContainsKey("callbackUrl"),"one-to-one-no-group-or-callback");Check(r.Status=="accepted"&&NoticeText.Status(r.Status).Contains("未确认"),"accepted-never-claims-delivered");
            msg.Channel="voice";await sender.SendAsync(msg,FakeToken,CancellationToken.None);Check(handler.Body.Contains("\"voice\""),"voice-channel-request");
            foreach(var pair in new[]{new[]{903,1},new[]{905,2},new[]{900,3},new[]{888,4}}){handler.Response="{\"code\":"+pair[0]+",\"msg\":\""+FakeToken+"\"}";r=await sender.SendAsync(msg,FakeToken,CancellationToken.None);Check(r.Status=="failed"&&!r.Retryable&&!LocalStore.Json.Serialize(r).Contains(FakeToken),"business-error-redacted-"+pair[0]);}
            handler.Response="{\"code\":200,\"data\":\""+FakeToken+"\"}";r=await sender.SendAsync(msg,FakeToken,CancellationToken.None);Check(r.Receipt==null,"echoed-secret-not-kept-as-receipt");
            handler.Response="not json "+FakeToken;r=await sender.SendAsync(msg,FakeToken,CancellationToken.None);Check(r.Status=="unknown"&&!LocalStore.Json.Serialize(r).Contains(FakeToken),"malformed-response-not-leaked");
            handler.Code=302;r=await sender.SendAsync(msg,FakeToken,CancellationToken.None);Check(r.Status=="failed","redirect-response-rejected");handler.Code=503;r=await sender.SendAsync(msg,FakeToken,CancellationToken.None);Check(r.Status=="unknown"&&!r.Retryable,"http-503-not-blindly-retried");
            handler.Throw=true;r=await sender.SendAsync(msg,FakeToken,CancellationToken.None);Check(r.Status=="unknown"&&!LocalStore.Json.Serialize(r).Contains(FakeToken),"network-error-no-secret-in-error");
        }
        using(var f=new Fixture()){
            var e=f.Event("a",NoticeKind.GlobalAnnounced,NoticeEvidence.ThirdParty);f.Engine.Publish(e,false);f.Engine.Publish(e,false);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==1&&f.Transport.Messages[0].Channel=="wechat","third-party-one-wechat-no-phone");Check(f.Transport.Messages[0].Title.Contains("未独立核实"),"third-party-title-honest");
            f.Restart();f.Engine.Publish(e,false);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==1,"restart-keeps-event-deduplication");
            f.Engine.Publish(f.Event("b",NoticeKind.GlobalCompleted,NoticeEvidence.VerifiedOfficial),false);await f.Engine.PumpAsync(true);Check(f.Transport.Messages.Last().Channel=="wechat","completion-does-not-call");
            f.Engine.Publish(f.Event("a",NoticeKind.GlobalCompleted,NoticeEvidence.ThirdParty),false);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==3,"preannouncement-and-completion-distinct");
            Check(!f.Store.Json.Contains(FakeToken),"persistent-queue-has-no-token");
        }
        using(var f=new Fixture()){
            var e=f.Event("verified",NoticeKind.GlobalAnnounced,NoticeEvidence.VerifiedOfficial);Check(NotificationEngine.VoiceEligible(e,f.Now),"trusted-complete-upcoming-announcement-eligible");
            e.ProviderPlan="unknown";Check(!NotificationEngine.VoiceEligible(e,f.Now),"unknown-applicability-no-phone");e.ProviderPlan="all";e.OfficialUrl="";Check(!NotificationEngine.VoiceEligible(e,f.Now),"missing-original-no-phone");e.OfficialUrl="https://x.com/thsottiaux/status/1";e.ScheduledAt=null;Check(!NotificationEngine.VoiceEligible(e,f.Now),"missing-time-no-phone");e.ScheduledAt=NoticeTime.Iso(f.Now.AddMinutes(-1));Check(!NotificationEngine.VoiceEligible(e,f.Now),"past-schedule-no-phone");
        }
        using(var f=new Fixture()){
            f.Options.WechatEnabled=false;f.Engine.Publish(f.Event("p1",NoticeKind.GlobalAnnounced,NoticeEvidence.VerifiedOfficial),false);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==1&&f.Engine.CallsToday()==1,"phone-budget-reserved-before-sending");
            f.Restart();f.Now=f.Now.AddMinutes(61);f.Engine.Publish(f.Event("p2",NoticeKind.GlobalAnnounced,NoticeEvidence.VerifiedOfficial),false);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==1&&f.Engine.Records()[0].Error=="budget","daily-budget-survives-restart");
            f.Now=DateTimeOffset.Parse("2026-10-15T16:40:00Z");Check(f.Engine.CallsToday()==0,"local-day-resets-at-beijing-midnight");f.Engine.Publish(f.Event("p3",NoticeKind.GlobalAnnounced,NoticeEvidence.VerifiedOfficial),false);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==1,"rolling-day-blocks-midnight-burst");
            f.Now=f.Now.AddHours(25);f.Engine.Publish(f.Event("p4",NoticeKind.GlobalAnnounced,NoticeEvidence.VerifiedOfficial),false);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==2,"later-day-can-call-again");
        }
        using(var f=new Fixture()){
            f.Options.WechatEnabled=false;f.Options.VoiceDailyMax=3;var cancel=await f.Engine.TestAsync("voice",false);Check(cancel.Error=="confirm"&&f.Transport.Calls==0,"cancelled-phone-test-zero-calls");
            await f.Engine.TestAsync("voice",true);await f.Engine.TestAsync("voice",true);Check(f.Transport.Calls==1,"manual-test-shares-cooldown-and-budget");Check(f.Transport.Messages[0].Title=="Codex 额度哨兵测试电话，请忽略","phone-test-never-pretends-real-tibo");
        }
        using(var f=new Fixture()){
            f.Options.WechatEnabled=false;f.Transport.Results.Enqueue(new NoticeResult{Status="unknown",Error="network"});f.Engine.Publish(f.Event("timeout",NoticeKind.GlobalAnnounced,NoticeEvidence.VerifiedOfficial),false);await f.Engine.PumpAsync(true);f.Restart();await f.Engine.PumpAsync(true);Check(f.Transport.Calls==1&&f.Engine.Records()[0].Status=="unknown","uncertain-call-never-retried-after-restart");
        }
        using(var f=new Fixture()){
            f.Engine.Publish(f.Event("store",NoticeKind.GlobalAnnounced,NoticeEvidence.VerifiedOfficial),false);f.Store.FailSave=true;await f.Engine.PumpAsync(true);Check(f.Transport.Calls==0&&!f.Engine.StorageSafe,"failed-write-prevents-paid-call-and-all-external-sends");
        }
        using(var f=new Fixture(new Store{FailLoad=true},new Transport())){await f.Engine.TestAsync("voice",true);Check(!f.Engine.StorageSafe&&f.Transport.Calls==0,"corrupt-notification-history-fails-closed");}
        using(var f=new Fixture()){
            f.Engine.Publish(f.Event("off",NoticeKind.GlobalCompleted,NoticeEvidence.ThirdParty),false);f.Options.WechatEnabled=false;await f.Engine.PumpAsync(true);Check(f.Transport.Calls==0&&f.Engine.Records()[0].Status=="cancelled","disable-cancels-pending-notice");
        }
        using(var f=new Fixture()){
            f.Engine.Publish(f.Event("replace",NoticeKind.GlobalCompleted,NoticeEvidence.ThirdParty),false);f.Secret.RecipientId="recipient-b";await f.Engine.PumpAsync(true);Check(f.Transport.Calls==0,"token-replacement-does-not-send-old-recipient-queue");
        }
        using(var f=new Fixture()){
            f.Engine.Publish(f.Event("offline",NoticeKind.GlobalCompleted,NoticeEvidence.ThirdParty),false);await f.Engine.PumpAsync(false);Check(f.Transport.Calls==0,"offline-no-network-attempts");f.Now=f.Now.AddMinutes(11);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==0&&f.Engine.Records()[0].Status=="expired","expired-offline-announcement-dropped");
        }
        using(var f=new Fixture()){
            f.Transport.Results.Enqueue(NoticeResult.Fail("rate",true));f.Transport.Results.Enqueue(NoticeResult.Fail("rate",true));f.Transport.Results.Enqueue(NoticeResult.Fail("rate",true));f.Engine.Publish(f.Event("retry",NoticeKind.GlobalCompleted,NoticeEvidence.ThirdParty),false);await f.Engine.PumpAsync(true);f.Now=f.Now.AddMinutes(1);await f.Engine.PumpAsync(true);f.Now=f.Now.AddMinutes(2);await f.Engine.PumpAsync(true);f.Now=f.Now.AddMinutes(3);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==3&&f.Engine.Records()[0].Status=="failed","wechat-two-retries-maximum");
        }
        using(var f=new Fixture()){
            f.Transport.Results.Enqueue(NoticeResult.Fail("quota",false));for(int i=0;i<3;i++)f.Engine.Publish(f.Event("limit"+i,NoticeKind.GlobalCompleted,NoticeEvidence.ThirdParty),false);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==1,"platform-account-limit-stops-further-requests");
        }
        using(var f=new Fixture()){
            f.Engine.ObserveQuota(f.Sample(20,100),null,true);Check(f.Engine.Records().Length==0,"exact-twenty-does-not-alert");f.Engine.ObserveQuota(f.Sample(19.9,100),null,true);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==1,"below-twenty-alerts-once");f.Restart();f.Engine.ObserveQuota(f.Sample(19,100),null,true);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==1,"low-quota-latch-survives-restart");
            f.Engine.ObserveQuota(f.Sample(25,100),null,true);f.Engine.ObserveQuota(f.Sample(18,100),null,true);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==2,"recovered-quota-rearms-next-crossing");
            f.Engine.ObserveQuota(f.Sample(5,200),null,false);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==2,"cached-weekly-value-on-sparse-push-does-not-alert");
        }
        using(var f=new Fixture()){
            f.Options.FiveHourEnabled=true;f.Options.WeeklyRecoveryEnabled=true;
            var changes=new[]{new QuotaChangeEvent{Window="5小时",Timestamp=NoticeTime.Iso(f.Now),Delta=90,Classification="自然周期刷新"},new QuotaChangeEvent{Window="周额度",Timestamp=NoticeTime.Iso(f.Now),Delta=98,Classification="未知重置"},new QuotaChangeEvent{Window="重置卡",Timestamp=NoticeTime.Iso(f.Now),Delta=1}};
            f.Engine.ObserveQuota(f.Sample(100,100),changes,true);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==3&&f.Transport.Messages.All(m=>m.Channel=="wechat"),"local-reset-and-credit-arrival-never-official-phone");
        }
        using(var f=new Fixture()){
            f.Engine.Health(true,f.Now,false);f.Now=f.Now.AddMinutes(4);f.Engine.Health(true,f.Now,false);Check(f.Engine.Records().Length==0,"four-minute-outage-no-alert");f.Now=f.Now.AddMinutes(1);f.Engine.Health(true,f.Now,false);f.Engine.Health(true,f.Now,false);Check(f.Engine.Records().Length==1,"five-minute-outage-event-once");
            f.Engine.ObserveQuota(f.Sample(70,100),null,true);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==1&&f.Transport.Messages[0].Content.Contains("恢复"),"recovery-merges-unsent-offline-failure");f.Engine.ObserveQuota(f.Sample(70,100),null,true);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==1,"recovery-once-per-outage");
            f.Engine.Health(true,f.Now,false);f.Now=f.Now.AddHours(8);f.Engine.Health(true,f.Now,true);Check(f.Engine.State.FailureSince==null,"sleep-resume-not-counted-as-outage");
        }
        using(var f=new Fixture()){
            f.Engine.PrimeTibo(new[]{f.Event("old",NoticeKind.GlobalAnnounced,NoticeEvidence.ThirdParty)});await f.Engine.PumpAsync(true);Check(f.Transport.Calls==0,"first-source-snapshot-does-not-replay-history");f.Engine.PrimeTibo(new[]{f.Event("new",NoticeKind.GlobalAnnounced,NoticeEvidence.ThirdParty)});await f.Engine.PumpAsync(true);Check(f.Transport.Calls==1,"new-post-after-baseline-notifies");
        }
        var tibo=new TiboSnapshot{Stale=false,CollectedAt=NoticeTime.Iso(DateTimeOffset.UtcNow),Events=new List<TiboEvent>{new TiboEvent{Type=TiboEventType.Scheduled,Kind="global",AnnouncedAt=NoticeTime.Iso(DateTimeOffset.UtcNow),ScheduledAt=NoticeTime.Iso(DateTimeOffset.UtcNow.AddHours(1)),ExplicitTime=true,OriginalUrl="https://x.com/thsottiaux/status/9",Source="Codex Resets"}}};
        var mapped=ExistingTiboNoticeAdapter.Convert(tibo,DateTimeOffset.UtcNow);Check(mapped.Count==1&&mapped[0].Evidence==NoticeEvidence.ThirdParty,"existing-parser-never-upgrades-to-official");tibo.Conflict=true;Check(ExistingTiboNoticeAdapter.Convert(tibo,DateTimeOffset.UtcNow).Count==0,"conflicting-sources-not-forwarded");tibo.Conflict=false;tibo.Stale=true;Check(ExistingTiboNoticeAdapter.Convert(tibo,DateTimeOffset.UtcNow).Count==0,"stale-intel-not-forwarded");
        using(var f=new Fixture()){
            Check(!f.Engine.Publish(LocalMockAnnouncementSource.Preview(f.Now),false),"simulation-cannot-enter-real-transport");Check(f.Transport.Calls==0,"simulation-no-production-calls");
        }
        using(var f=new Fixture(new Store(),new Transport{Simulation=true})){
            f.Engine.Publish(LocalMockAnnouncementSource.Preview(f.Now),false);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==2&&f.Transport.Messages.All(m=>m.Title.Contains("模拟")),"mock-preannouncement-routes-both-channels-with-label");
        }
        string demo=await NotificationRuntime.SimulateAsync();Check(demo.Contains("模拟调用：2")&&demo.Contains("非真实公告"),"user-facing-simulation-full-flow");
        await ExtraSafetyTests();
        await UrgentVoiceTests();CloudTests();
        string dir=Path.GetFullPath("work/notification-secret-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);string secretPath=Path.Combine(dir,"pushplus.bin");var secrets=new NoticeSecrets(secretPath);secrets.Save(FakeToken);Check(secrets.Load().Token==FakeToken,"dpapi-roundtrip");Check(!Encoding.UTF8.GetString(File.ReadAllBytes(secretPath)).Contains(FakeToken),"no-plaintext-token-on-disk");secrets.Clear();Check(secrets.Load()==null,"remove-token");
        string stateFile=Path.Combine(dir,"state.json");File.WriteAllText(stateFile,"broken");using(var e=new NotificationEngine(new NoticeFileStore(stateFile),new MockNotificationTransport(),delegate{return new NotificationOptions();},delegate{return (NotificationSecret)null;},delegate{return DateTimeOffset.UtcNow;},new ExistingLicenseNoticeEntitlements()))Check(!e.StorageSafe,"malformed-file-no-budget-reset");
    }
    private static async Task ExtraSafetyTests(){
        using(var f=new Fixture()){
            var t=new HeldTransport();f.Engine.Dispose();f.Engine=new NotificationEngine(f.Store,t,()=>f.Options,()=>f.Secret,()=>f.Now,new ExistingLicenseNoticeEntitlements());f.Options.WechatEnabled=false;
            f.Engine.Publish(f.Event("concurrent",NoticeKind.GlobalAnnounced,NoticeEvidence.VerifiedOfficial),false);var pending=f.Engine.PumpAsync(true);await f.Engine.PumpAsync(true);
            Check(t.Calls==1&&f.Store.Json.Contains("sending")&&f.Engine.CallsToday()==1,"concurrent-pumps-reserve-one-phone-before-request");
            var persisted=new Store{Json=f.Store.Json};using(var restarted=new NotificationEngine(persisted,new Transport(),()=>f.Options,()=>f.Secret,()=>f.Now,new ExistingLicenseNoticeEntitlements())){
                await restarted.PumpAsync(true);Check(restarted.Records()[0].Status=="unknown"&&restarted.CallsToday()==1,"crash-in-sending-state-keeps-budget-and-never-retries");
            }
            t.Result.SetResult(new NoticeResult{Status="accepted"});await pending;
        }
        using(var f=new Fixture()){
            var a=f.Event("same-post",NoticeKind.GlobalCompleted,NoticeEvidence.ThirdParty);a.Sources=new List<string>{"Codex Resets"};f.Engine.Publish(a,false);
            var b=f.Event("same-post",NoticeKind.GlobalCompleted,NoticeEvidence.ThirdParty);b.Sources=new List<string>{"Codex Reset Radar"};f.Engine.Publish(b,false);f.Restart();
            Check(f.Engine.Records().Length==1&&f.Engine.Records()[0].Event.Sources.Count==2,"cross-source-merge-is-durable");
        }
        using(var f=new Fixture()){
            f.Options.WechatEnabled=false;f.Transport.Results.Enqueue(NoticeResult.Fail("rate",true));f.Engine.Publish(f.Event("phone-rate",NoticeKind.GlobalAnnounced,NoticeEvidence.VerifiedOfficial),false);await f.Engine.PumpAsync(true);f.Now=f.Now.AddMinutes(3);await f.Engine.PumpAsync(true);
            Check(f.Transport.Calls==1&&f.Engine.Records()[0].Status=="failed","phone-never-retries-even-explicit-temporary-rejection");
        }
        using(var f=new Fixture()){
            for(int i=0;i<6;i++)f.Engine.Publish(f.Event("burst"+i,NoticeKind.GlobalCompleted,NoticeEvidence.ThirdParty),false);await f.Engine.PumpAsync(true);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==4,"shared-minute-cap-includes-all-events");
            f.Now=f.Now.AddSeconds(66);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==6,"limited-queue-resumes-without-burst");
        }
        using(var f=new Fixture()){
            for(int i=0;i<180;i++)f.Engine.State.SendAttempts.Add(NoticeTime.Iso(f.Now.AddHours(-1)));f.Engine.Publish(f.Event("quota",NoticeKind.GlobalCompleted,NoticeEvidence.ThirdParty),false);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==0,"rolling-day-180-request-cap");
        }
        using(var f=new Fixture()){
            f.Options.WechatEnabled=false;f.Engine.State.VoiceAttempts.Add(NoticeTime.Iso(f.Now.AddHours(1)));f.Engine.Publish(f.Event("clock",NoticeKind.GlobalAnnounced,NoticeEvidence.VerifiedOfficial),false);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==0,"clock-rollback-cannot-bypass-paid-call-budget");
        }
        var source=new LocalMockAnnouncementSource();string raw=await source.FetchAsync(CancellationToken.None);Check(LocalMockAnnouncementSource.ReadSimulation(raw,DateTimeOffset.UtcNow)!=null,"mock-source-receiver-validates-before-routing");
        Check(LocalMockAnnouncementSource.ReadSimulation(raw.Replace("\"Evidence\":3","\"Evidence\":2"),DateTimeOffset.UtcNow)==null,"mock-receiver-refuses-official-identity");
        string root=Path.GetFullPath("work/notification-closed-test-"+Guid.NewGuid().ToString("N"));string directory=Path.Combine(root,"notifications");Directory.CreateDirectory(directory);var old=new NoticeState{FailureSince=NoticeTime.Iso(DateTimeOffset.UtcNow.AddHours(-5)),OutageId="old-outage"};LocalStore.Save(Path.Combine(directory,"state.json"),old);
        using(var runtime=new NotificationRuntime(root))Check(runtime.Engine.State.FailureSince==null&&runtime.Engine.State.OutageId==null,"time-while-program-closed-not-counted-as-failure");
    }
    private static GuardNotice GameEvent(Fixture f,string id){var e=NotificationEngine.Local(id,NoticeKind.GameDisconnected,f.Now);e.Provider="mhxy";e.Sources=new List<string>{"梦幻西游提示框"};return e;}
    private static async Task UrgentVoiceTests(){
        var legacy=LocalStore.Json.Deserialize<NotificationOptions>("{\"VoiceEnabled\":true}");Check(legacy.VoiceGlobalResetEnabled&&!legacy.VoiceGameEnabled,"old-voice-settings-never-opt-in-to-paid-game-calls");
        using(var f=new Fixture()){
            f.Options.WechatEnabled=false;f.Options.GameWatchEnabled=true;
            var game=GameEvent(f,"game-default");Check(NotificationEngine.GameVoiceEligible(game,f.Now),"confirmed-local-game-popup-eligible");f.Engine.PublishGameVoice(game);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==0,"game-phone-requires-separate-explicit-opt-in");
            game.Sources.Clear();Check(!NotificationEngine.GameVoiceEligible(game,f.Now),"game-phone-requires-popup-source");game.Sources.Add("梦幻西游提示框");game.Provider="other";Check(!NotificationEngine.GameVoiceEligible(game,f.Now),"game-phone-requires-mhxy-provider");game.Provider="mhxy";game.Evidence=NoticeEvidence.ThirdParty;Check(!NotificationEngine.GameVoiceEligible(game,f.Now),"third-party-game-claim-cannot-trigger-phone");
        }
        using(var f=new Fixture()){
            f.Options.WechatEnabled=false;f.Options.GameWatchEnabled=true;f.Options.VoiceGameEnabled=true;
            var e=GameEvent(f,"game-once");f.Engine.PublishGameVoice(e);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==1&&f.Transport.Messages[0].Channel=="voice","confirmed-game-can-use-original-voice-queue");
            Check(f.Transport.Messages[0].Title.Contains("梦幻西游")&&!f.Transport.Messages[0].Title.Contains("TIBO"),"game-phone-speaks-game-specific-title");f.Restart();f.Engine.PublishGameVoice(e);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==1,"game-phone-deduplicates-across-restarts");
            Check(f.Transport.Messages[0].Deadline==f.Now.AddMinutes(5).ToUnixTimeMilliseconds(),"game-phone-provider-deadline-is-limited-to-five-minutes");
        }
        using(var f=new Fixture()){
            f.Options.WechatEnabled=false;f.Options.GameWatchEnabled=true;f.Options.VoiceGameEnabled=true;f.Options.VoiceGlobalResetEnabled=false;
            f.Engine.Publish(f.Event("global-off",NoticeKind.GlobalAnnounced,NoticeEvidence.VerifiedOfficial),false);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==0,"global-phone-has-independent-scope-switch");
            f.Engine.PublishGameVoice(GameEvent(f,"game-only"));await f.Engine.PumpAsync(true);Check(f.Transport.Calls==1,"game-phone-can-be-enabled-with-global-phone-disabled");
        }
        using(var f=new Fixture()){
            f.Options.WechatEnabled=false;f.Options.GameWatchEnabled=true;f.Options.VoiceGameEnabled=true;
            foreach(var kind in new[]{NoticeKind.BankedAnnounced,NoticeKind.CreditsArrived,NoticeKind.GlobalCompleted,NoticeKind.WeeklyRecovered,NoticeKind.FiveHourRefreshed,NoticeKind.WeeklyLow,NoticeKind.CollectionFailed,NoticeKind.CollectionRecovered})f.Engine.Publish(f.Event("not-urgent-"+kind,kind,NoticeEvidence.VerifiedOfficial),false);
            var mixed=f.Event("ambiguous-card",NoticeKind.GlobalAnnounced,NoticeEvidence.VerifiedOfficial);mixed.AddedCredits=1;f.Engine.Publish(mixed,false);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==0,"credits-refreshes-completion-and-monitor-outages-never-call");
        }
        using(var f=new Fixture()){
            f.Options.WechatEnabled=false;f.Options.GameWatchEnabled=true;f.Options.VoiceGameEnabled=true;
            f.Engine.PublishGameVoice(GameEvent(f,"stale-game"));await f.Engine.PumpAsync(false);Check(f.Transport.Calls==0&&f.Engine.CallsToday()==0,"offline-game-phone-does-not-attempt-or-charge-budget");f.Now=f.Now.AddMinutes(6);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==0&&f.Engine.Records()[0].Status=="cancelled","game-phone-older-than-five-minutes-is-cancelled");
        }
        using(var f=new Fixture()){
            f.Options.WechatEnabled=false;f.Options.GameWatchEnabled=true;f.Options.VoiceGameEnabled=true;f.Engine.PublishGameVoice(GameEvent(f,"cleared-popup"));f.Engine.CancelPendingGameVoice();await f.Engine.PumpAsync(true);Check(f.Transport.Calls==0&&f.Engine.Records()[0].Status=="cancelled","cleared-popup-cancels-unsent-game-phone");
        }
        using(var f=new Fixture()){
            f.Options.WechatEnabled=false;f.Options.GameWatchEnabled=true;f.Options.VoiceGameEnabled=true;f.Options.VoiceDailyMax=1;
            f.Engine.Publish(f.Event("global-budget",NoticeKind.GlobalAnnounced,NoticeEvidence.VerifiedOfficial),false);await f.Engine.PumpAsync(true);f.Now=f.Now.AddMinutes(61);f.Restart();f.Engine.PublishGameVoice(GameEvent(f,"game-budget"));await f.Engine.PumpAsync(true);Check(f.Transport.Calls==1&&f.Engine.Records()[0].Error=="budget","global-and-game-share-persisted-daily-phone-budget");
        }
        using(var f=new Fixture()){
            f.Options.WechatEnabled=false;f.Options.GameWatchEnabled=true;f.Options.VoiceGameEnabled=true;f.Options.VoiceDailyMax=3;
            f.Engine.Publish(f.Event("global-cooldown",NoticeKind.GlobalAnnounced,NoticeEvidence.VerifiedOfficial),false);await f.Engine.PumpAsync(true);f.Now=f.Now.AddMinutes(1);f.Engine.PublishGameVoice(GameEvent(f,"game-cooldown"));await f.Engine.PumpAsync(true);Check(f.Transport.Calls==1&&f.Engine.Records()[0].Error=="budget","different-emergency-types-still-share-phone-cooldown");
        }
        using(var f=new Fixture()){
            f.Options.WechatEnabled=false;f.Options.GameWatchEnabled=true;f.Options.VoiceGameEnabled=true;f.Transport.Results.Enqueue(NoticeResult.Fail("permission",false));f.Engine.PublishGameVoice(GameEvent(f,"voice-permission"));await f.Engine.PumpAsync(true);f.Options.WechatEnabled=true;f.Engine.Publish(f.Event("wechat-after-voice-error",NoticeKind.GlobalCompleted,NoticeEvidence.ThirdParty),false);await f.Engine.PumpAsync(true);Check(f.Transport.Calls==2&&f.Transport.Messages[1].Channel=="wechat","voice-specific-permission-error-does-not-block-wechat");
        }
        using(var f=new Fixture()){
            f.Options.WechatEnabled=false;f.Options.GameWatchEnabled=true;f.Options.VoiceGameEnabled=true;f.Transport.Results.Enqueue(new NoticeResult{Status="unknown",Error="network"});f.Engine.PublishGameVoice(GameEvent(f,"game-unknown"));await f.Engine.PumpAsync(true);f.Restart();await f.Engine.PumpAsync(true);Check(f.Transport.Calls==1&&f.Engine.Records()[0].Status=="unknown","uncertain-game-phone-never-automatically-retries");
        }
    }
    private static void CloudTests(){
        using(var f=new Fixture()){
            var privateKey=new Ed25519PrivateKeyParameters(new SecureRandom());var trust=new AnnouncementTrust{Enabled=true,Endpoint="https://announcements.example.invalid/feed",Publisher="test-publisher"};trust.AllowedHosts.Add("announcements.example.invalid");trust.PublicKeys.Add("test-only",Convert.ToBase64String(privateKey.GeneratePublicKey().GetEncoded()));var receiver=new AnnouncementReceiver(trust,f.Engine);
            Func<AnnouncementBatch,string> signed=batchValue=>{byte[] bytes=Encoding.UTF8.GetBytes(LocalStore.Json.Serialize(batchValue));var s=new Ed25519Signer();s.Init(true,privateKey);s.BlockUpdate(bytes,0,bytes.Length);return LocalStore.Json.Serialize(new AnnouncementEnvelope{KeyId="test-only",Payload=Convert.ToBase64String(bytes),Signature=Convert.ToBase64String(s.GenerateSignature())});};
            Func<AnnouncementBatch> batch=()=>new AnnouncementBatch{SchemaVersion=1,Purpose="codex-quota-guard/announcement-v1",Publisher="test-publisher",KeyId="test-only",Sequence=1,IssuedAt=NoticeTime.Iso(f.Now),ExpiresAt=NoticeTime.Iso(f.Now.AddMinutes(10)),Events=new List<GuardNotice>{f.Event("cloud",NoticeKind.GlobalAnnounced,NoticeEvidence.VerifiedOfficial)}};
            var b=batch();Check(receiver.Receive(signed(b),f.Now),"signed-trusted-cloud-batch-accepted");Check(!receiver.Receive(signed(b),f.Now),"cloud-sequence-replay-refused");f.Restart();receiver=new AnnouncementReceiver(trust,f.Engine);Check(!receiver.Receive(signed(b),f.Now),"cloud-replay-watermark-survives-restart");
            b=batch();b.Sequence=2;b.Purpose="license";Check(!receiver.Receive(signed(b),f.Now),"signature-purpose-separation");b=batch();b.Sequence=2;b.IssuedAt=NoticeTime.Iso(f.Now.AddMinutes(6));Check(!receiver.Receive(signed(b),f.Now),"future-cloud-clock-refused");b=batch();b.Sequence=2;b.ExpiresAt=NoticeTime.Iso(f.Now.AddSeconds(-1));Check(!receiver.Receive(signed(b),f.Now),"expired-cloud-batch-refused");
            b=batch();b.Sequence=2;b.Events[0].Evidence=NoticeEvidence.ThirdParty;Check(!receiver.Receive(signed(b),f.Now),"signature-alone-does-not-upgrade-unverified-facts");b=batch();b.Sequence=2;b.Events[0].OfficialUrl="https://x.com/other/status/1";Check(!receiver.Receive(signed(b),f.Now),"cloud-original-author-must-match");
            b=batch();b.Sequence=2;b.Events[0].AddedCredits=1;Check(!receiver.Receive(signed(b),f.Now),"signed-global-event-with-credit-card-details-is-rejected");
            b=batch();b.Sequence=2;string good=signed(b);var envelope=LocalStore.Json.Deserialize<AnnouncementEnvelope>(good);envelope.Payload=Convert.ToBase64String(Encoding.UTF8.GetBytes("{}"));Check(!receiver.Receive(LocalStore.Json.Serialize(envelope),f.Now),"tampered-cloud-payload-refused");envelope=LocalStore.Json.Deserialize<AnnouncementEnvelope>(good);envelope.KeyId="untrusted";Check(!receiver.Receive(LocalStore.Json.Serialize(envelope),f.Now),"unknown-cloud-key-refused");
            trust.Enabled=false;Check(!receiver.Receive(good,f.Now),"unconfigured-cloud-disabled");trust.Enabled=true;trust.Endpoint="http://announcements.example.invalid/feed";Check(!trust.Configured(),"cloud-https-required");trust.Endpoint="https://evil.example/feed";Check(!trust.Configured(),"cloud-host-allowlist-required");
        }
    }
    private static void UiTests(){
        string root=Path.GetFullPath("work/notification-ui-"+Guid.NewGuid().ToString("N"));
        var messages=new List<string>();
        using(var runtime=new NotificationRuntime(root))using(var panel=new NotificationSettingsPanel(runtime,delegate{return false;},text=>messages.Add(text))){
            Check(!panel.Wechat.Checked&&!panel.Voice.Checked,"settings-initial-channels-disabled");panel.Voice.Checked=true;Check(!panel.Voice.Checked,"voice-enable-confirmation-cancelled");Check(panel.Token.UseSystemPasswordChar,"token-input-masked");
            Check(panel.SendTest("voice").GetAwaiter().GetResult().Error=="config","missing-token-test-does-not-call");runtime.SaveToken(FakeToken);Check(panel.SendTest("voice").GetAwaiter().GetResult().Error=="confirm"&&runtime.Engine.CallsToday()==0,"ui-test-phone-cancel-does-not-reserve-budget");
            string original=LocalStore.Json.Serialize(runtime.Engine.State);panel.Simulation.PerformClick();Application.DoEvents();Check(messages.Any(m=>m.Contains("模拟调用：2"))&&original==LocalStore.Json.Serialize(runtime.Engine.State)&&runtime.HasToken,"simulation-button-isolated-from-real-token-and-state");
            foreach(float scale in new[]{1f,1.25f,1.5f})using(var form=new Form{ClientSize=new Size((int)(550*scale),(int)(680*scale)),AutoScaleMode=AutoScaleMode.None}){
                using(var p=new NotificationSettingsPanel(runtime,delegate{return false;},delegate{})){
                    form.Controls.Add(p);form.Show();var fonts=AllControls(p).ToDictionary(c=>c,c=>c.Font);p.AutoScaleMode=AutoScaleMode.None;p.Scale(new SizeF(scale,scale));foreach(var pair in fonts)pair.Key.Font=new Font(pair.Value.FontFamily,pair.Value.Size*scale,pair.Value.Style);Application.DoEvents();
                    Check(p.VerticalScroll.Visible&&p.ClientSize.Width>0,"notification-page-scrolls-at-scale-"+scale);Capture(form,"work/notification-ui-"+scale.ToString("0.00",System.Globalization.CultureInfo.InvariantCulture)+".png");
                    p.AutoScrollPosition=new Point(0,10000);Application.DoEvents();var point=p.PointToClient(p.Simulation.PointToScreen(Point.Empty));Check(point.Y>=0&&point.Y+p.Simulation.Height<=p.ClientSize.Height,"bottom-simulation-button-accessible-at-scale-"+scale);Capture(form,"work/notification-ui-bottom-"+scale.ToString("0.00",System.Globalization.CultureInfo.InvariantCulture)+".png");form.Close();
                }
            }
            Check(runtime.CloudStatus.Contains("尚未启用")&&runtime.VoiceSourceStatus.Contains("尚未启用"),"ui-does-not-advertise-live-cloud");
            Check(panel.VoiceGlobal.Checked&&!panel.VoiceGame.Checked,"ui-preserves-old-global-scope-with-game-paid-default-off");panel.VoiceGlobal.Checked=false;panel.VoiceGame.Checked=true;Check(panel.Apply()&&!runtime.Options.VoiceGlobalResetEnabled&&runtime.Options.VoiceGameEnabled&&!runtime.Options.VoiceEnabled,"ui-persists-two-phone-scopes-without-enabling-master");
        }
    }
    private static IEnumerable<Control> AllControls(Control c){yield return c;foreach(Control child in c.Controls)foreach(var item in AllControls(child))yield return item;}
    private static void Capture(Form form,string path){using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save(path);}}
}
