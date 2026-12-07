using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CodexRateMonitorNative;

internal static class RichNotificationTests {
    private static int passed;
    private static void Check(bool value,string name){if(!value)throw new Exception(name);passed++;Console.WriteLine("PASS "+name);}
    private sealed class Store:INoticePersistence {public string Json;public NoticeState Load(){return Json==null?new NoticeState():LocalStore.Json.Deserialize<NoticeState>(Json);}public void Save(NoticeState value){Json=LocalStore.Json.Serialize(value);}}
    private sealed class Transport:INotificationTransport {
        public readonly List<NoticeMessage> Messages=new List<NoticeMessage>();public readonly Queue<NoticeResult> Results=new Queue<NoticeResult>();public bool IsSimulation{get{return false;}}
        public Task<NoticeResult> SendAsync(NoticeMessage message,string token,CancellationToken cancel){Messages.Add(message);return Task.FromResult(Results.Count>0?Results.Dequeue():new NoticeResult{Status="accepted"});}public void Dispose(){}
    }
    private sealed class Fixture:IDisposable {
        public DateTimeOffset Now=DateTimeOffset.Parse("2026-10-16T12:00:00+08:00");public readonly Store Store=new Store();public readonly Transport Sender=new Transport();
        public readonly NotificationOptions Options=new NotificationOptions{VoiceEnabled=true,VoiceGlobalResetEnabled=true,TiboDoubleCallEnabled=true,VoiceDailyMax=20};public NotificationEngine Engine;
        public Fixture(){Restart();}public void Restart(){if(Engine!=null)Engine.Dispose();Engine=new NotificationEngine(Store,Sender,()=>Options,()=>new NotificationSecret{Token="FAKE_NOTIFICATION_TOKEN_ONLY_012345",RecipientId="test-owner"},()=>Now,new ExistingLicenseNoticeEntitlements());}
        public GuardNotice Event(string id="event"){return new GuardNotice{Id=id,Kind=NoticeKind.GlobalAnnounced,ProviderPlan="all",Evidence=NoticeEvidence.VerifiedOfficial,PublishedAt=NoticeTime.Iso(Now),DetectedAt=NoticeTime.Iso(Now),ScheduledAt=NoticeTime.Iso(Now.AddMinutes(20)),ExpiresAt=NoticeTime.Iso(Now.AddMinutes(30)),OfficialUrl="https://x.com/thsottiaux/status/123",Sources=new List<string>{"可信云公告"}};}
        public void Dispose(){Engine.Dispose();}
    }
    private sealed class Handler:HttpMessageHandler {
        public Uri Uri;public string Body,Authorization;public string Response="{\"ok\":true,\"status\":\"queued\"}";public int Code=200;public bool Throw;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel){Uri=request.RequestUri;Authorization=request.Headers.Authorization.ToString();Body=await request.Content.ReadAsStringAsync();if(Throw)throw new HttpRequestException("FAKE_PRIVATE_KEY");return new HttpResponseMessage((HttpStatusCode)Code){Content=new StringContent(Response)};}
    }
    public static int Main(){try{Run().GetAwaiter().GetResult();Console.WriteLine("Rich notification tests passed: "+passed);return 0;}catch(Exception e){Console.WriteLine("FAIL "+e.Message);return 1;}}
    private static async Task Run(){
        Check(!new NotificationOptions().TiboDoubleCallEnabled&&!new NotificationOptions().ClawBotEnabled,"old-users-do-not-gain-paid-double-calls-or-new-channel");
        using(var f=new Fixture()){
            f.Engine.Publish(f.Event(),false);await f.Engine.PumpAsync(true);Check(f.Sender.Messages.Count==1,"first-call-sent-alone");
            f.Now=f.Now.AddSeconds(89);await f.Engine.PumpAsync(true);Check(f.Sender.Messages.Count==1,"second-call-never-before-90-seconds");
            f.Restart();f.Now=f.Now.AddSeconds(1);await f.Engine.PumpAsync(true);Check(f.Sender.Messages.Count==2,"planned-second-call-survives-restart-and-normal-cooldown");
            f.Restart();f.Now=f.Now.AddMinutes(3);await f.Engine.PumpAsync(true);f.Engine.Publish(f.Event(),false);await f.Engine.PumpAsync(true);Check(f.Sender.Messages.Count==2&&f.Engine.CallsToday()==2,"two-total-not-two-retries-and-no-restart-replay");
            f.Engine.Publish(f.Event("other"),false);await f.Engine.PumpAsync(true);Check(f.Sender.Messages.Count==2,"other-event-still-obeys-one-hour-cooldown");
        }
        using(var f=new Fixture()){
            f.Sender.Results.Enqueue(new NoticeResult{Status="unknown",Error="network"});f.Engine.Publish(f.Event(),false);await f.Engine.PumpAsync(true);f.Now=f.Now.AddSeconds(90);await f.Engine.PumpAsync(true);Check(f.Sender.Messages.Count==2,"explicit-double-pattern-allows-second-after-unknown-without-retrying-first");
        }
        using(var f=new Fixture()){
            f.Sender.Results.Enqueue(NoticeResult.Fail("rate",true));f.Engine.Publish(f.Event(),false);await f.Engine.PumpAsync(true);f.Now=f.Now.AddSeconds(90);await f.Engine.PumpAsync(true);Check(f.Sender.Messages.Count==2,"transient-first-failure-still-has-at-most-one-planned-second");
        }
        foreach(var error in new[]{"token","identity","points","permission","quota"})using(var f=new Fixture()){
            f.Sender.Results.Enqueue(NoticeResult.Fail(error,false));f.Engine.Publish(f.Event(),false);await f.Engine.PumpAsync(true);f.Now=f.Now.AddSeconds(90);await f.Engine.PumpAsync(true);Check(f.Sender.Messages.Count==1,"known-account-problem-stops-second-"+error);
        }
        using(var f=new Fixture()){
            f.Options.TiboDoubleCallEnabled=false;f.Engine.Publish(f.Event(),false);await f.Engine.PumpAsync(true);f.Now=f.Now.AddSeconds(90);await f.Engine.PumpAsync(true);Check(f.Sender.Messages.Count==1,"single-call-setting-preserves-original-behavior");
        }
        using(var f=new Fixture()){
            f.Engine.Publish(f.Event(),false);await f.Engine.PumpAsync(true);f.Options.TiboDoubleCallEnabled=false;f.Now=f.Now.AddSeconds(90);await f.Engine.PumpAsync(true);Check(f.Sender.Messages.Count==1,"turning-double-off-cancels-queued-second");
        }
        using(var f=new Fixture()){
            f.Options.VoiceDailyMax=1;f.Engine.Publish(f.Event(),false);await f.Engine.PumpAsync(true);f.Now=f.Now.AddSeconds(90);await f.Engine.PumpAsync(true);Check(f.Sender.Messages.Count==1&&f.Engine.Records().First().Error=="budget","double-calls-cannot-bypass-financial-daily-cap");
        }
        using(var f=new Fixture()){
            var e=f.Event();e.ScheduledAt=NoticeTime.Iso(f.Now.AddSeconds(60));f.Engine.Publish(e,false);await f.Engine.PumpAsync(true);f.Now=f.Now.AddSeconds(90);await f.Engine.PumpAsync(true);Check(f.Sender.Messages.Count==1,"past-reset-preannouncement-does-not-place-second-call");
        }
        using(var f=new Fixture()){
            f.Options.VoiceGameEnabled=true;f.Options.GameWatchEnabled=true;var e=f.Event();e.Provider="mhxy";e.Kind=NoticeKind.GameDisconnected;e.Evidence=NoticeEvidence.LocalObservation;e.Sources=new List<string>{"梦幻西游提示框"};f.Engine.Publish(e,false);await f.Engine.PumpAsync(true);f.Now=f.Now.AddSeconds(90);await f.Engine.PumpAsync(true);Check(f.Sender.Messages.Count==1,"game-keeps-single-call-even-with-tibo-double-setting");
            var text=NoticeText.Message(e,"wechat",false).Content;Check(text.Contains("10分钟")&&text.Contains("不等于准确断线时间")&&text.Contains("不是游戏规则"),"game-deadline-is-user-goal-not-invented-game-guarantee");
        }
        using(var f=new Fixture()){
            await f.Engine.TestAsync("voice",true);f.Now=f.Now.AddSeconds(90);await f.Engine.PumpAsync(true);Check(f.Sender.Messages.Count==1,"paid-manual-test-always-one-call");
        }
        using(var f=new Fixture()){
            f.Options.WechatEnabled=true;f.Options.VoiceStatusWechatEnabled=true;
            var sample=new UsageSample{EventSource="poll",Timestamp=NoticeTime.Iso(f.Now),FiveHourRemaining=77,WeeklyRemaining=66,ResetCredits=2};f.Engine.ObserveQuota(sample,null,true);
            f.Engine.Publish(f.Event(),false);await f.Engine.PumpAsync(true);
            var message=f.Sender.Messages.First(m=>m.Channel=="wechat");Check(message.Content.Contains("77%")&&message.Content.Contains("66%")&&message.Content.Contains("重置卡：2"),"event-includes-real-aggregate-quota-snapshot");
            var report=f.Sender.Messages.Last(m=>m.Channel=="wechat");Check(report.Content.Contains("实际扣费或退款：未知")&&report.Content.Contains("接听或主动拒接：未知"),"voice-report-never-invents-answer-or-invoice");
            f.Now=f.Now.AddMinutes(6);var e=f.Event("later");f.Engine.Publish(e,false);await f.Engine.PumpAsync(true);Check(f.Sender.Messages.Last(m=>m.Channel=="wechat").Content.Contains("可能过期"),"old-quota-in-notices-is-marked-stale");
            Check(!f.Store.Json.Contains("FAKE_NOTIFICATION_TOKEN_ONLY"),"new-snapshot-and-phone-report-persistence-excludes-secrets");
        }
        using(var f=new Fixture()){
            f.Options.WechatEnabled=true;f.Engine.ObserveQuota(new UsageSample{EventSource="poll",Timestamp=NoticeTime.Iso(f.Now),FiveHourRemaining=80,WeeklyRemaining=60},null,true);f.Now=f.Now.AddMinutes(2);
            f.Engine.ObserveQuota(new UsageSample{EventSource="push",Timestamp=NoticeTime.Iso(f.Now),FiveHourRemaining=80,WeeklyRemaining=60},null,false);
            Check(NoticeTime.Parse(f.Engine.State.LastQuotaSnapshot.WeeklyAt)==f.Now.AddMinutes(-2),"sparse-push-does-not-refresh-cached-weekly-age");
        }
        var clean=NoticeDetails.SafeSummary("公告 token=SHOULD_NOT_LEAK\n/home/demo\\auth.json");Check(!clean.Contains("SHOULD_NOT_LEAK")&&!clean.Contains("C:\\Users"),"public-summary-redacts-obvious-credentials-and-local-paths");
        Check(NoticeDetails.QuotaText(null,DateTimeOffset.UtcNow).Contains("不代表额度为0"),"missing-quota-is-unknown-not-zero");
        using(var f=new Fixture()){
            f.Engine.Dispose();f.Options.VoiceEnabled=false;f.Options.ClawBotEnabled=true;
            f.Engine=new NotificationEngine(f.Store,f.Sender,()=>f.Options,()=>null,()=>f.Now,new ExistingLicenseNoticeEntitlements(),channel=>channel=="clawbot"?new NotificationSecret{Token="FAKE_CLAW_DEVICE_KEY_0123456789",RecipientId="claw-owner"}:null);
            f.Engine.Publish(f.Event(),false);await f.Engine.PumpAsync(true);Check(f.Sender.Messages.Count==1&&f.Sender.Messages[0].Channel=="clawbot","claw-notifications-do-not-require-pushplus-token-or-model");
        }
        string root=Path.GetFullPath("work/rich-claw-client-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try{
            var credential=new CloudWatchCredential{Id=new string('a',32),Secret=new string('b',64)};PrivateState.Save(Path.Combine(root,"watch-cloud.bin"),credential);var handler=new Handler();
            using(var claw=new ClawBotNotificationTransport(root,handler)){
                var message=new NoticeMessage{Id=new string('c',64),Channel="clawbot",Title="模拟消息",Content="纯模拟，无真实发送",Deadline=DateTimeOffset.UtcNow.AddHours(2).ToUnixTimeMilliseconds()};
                var result=await claw.SendAsync(message,credential.Secret,CancellationToken.None);Check(result.Status=="accepted"&&handler.Uri.AbsoluteUri==ClawBotNotificationTransport.Endpoint,"claw-uses-fixed-existing-cloud-https-endpoint");
                Check(handler.Authorization=="Bearer "+credential.Id+"."+credential.Secret&&!handler.Body.Contains(credential.Secret),"claw-device-credential-only-in-auth-header");
                var body=LocalStore.Json.Deserialize<Dictionary<string,object>>(handler.Body);Check(Convert.ToInt64(body["expiresAt"])<=DateTimeOffset.UtcNow.AddMinutes(21).ToUnixTimeMilliseconds(),"claw-cloud-queue-expiry-is-bounded");
                handler.Code=409;result=await claw.SendAsync(message,credential.Secret,CancellationToken.None);Check(result.Status=="failed"&&result.Error=="clawbot","unpaired-claw-reports-real-configuration-problem");
                handler.Code=200;handler.Response="{}";result=await claw.SendAsync(message,credential.Secret,CancellationToken.None);Check(result.Status=="unknown","incomplete-cloud-response-is-not-success");
                handler.Throw=true;result=await claw.SendAsync(message,credential.Secret,CancellationToken.None);Check(result.Status=="unknown"&&!LocalStore.Json.Serialize(result).Contains("FAKE_PRIVATE_KEY"),"claw-network-errors-do-not-leak-credentials-or-retry");
            }
        }finally{if(!root.StartsWith(Path.GetFullPath("work")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException();Directory.Delete(root,true);}
    }
}
