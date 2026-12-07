using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CodexRateMonitorNative;
internal static class CloudNoticeClientTests {
    static int passed;static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);passed++;}
    sealed class Probe:IGameWatchProbe {public GameWatchSnapshot Read(){return new GameWatchSnapshot{Known=true,Running=true,DisconnectDialog=true};}}
    sealed class Handler:HttpMessageHandler {public string Body;public int Calls;public bool Managed=true,ClawReady;public string ClawStatus,ClawError,HeartbeatBody;public HttpStatusCode Status=HttpStatusCode.OK;public string TestBody="{\"ok\":true,\"status\":\"queued\"}";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken cancel){Calls++;Body=await r.Content.ReadAsStringAsync();string heartbeat=HeartbeatBody??LocalStore.Json.Serialize(new{ok=true,armed=true,tokenConfigured=true,cloudTiboEnabled=Managed,cloudVoiceManaged=Managed,cloudTiboSourceStatus="official_unreachable",clawbotConfigured=ClawReady,clawbotStatus=ClawStatus,clawbotLastError=ClawError});return new HttpResponseMessage(Status){Content=new StringContent(r.RequestUri.AbsolutePath.EndsWith("/voice-test")?TestBody:heartbeat)};}}
    static NotificationSecret Secret(){return new NotificationSecret{Token="FAKE_ONLY_CLOUD_CLIENT_TOKEN_1234",RecipientId="mock-owner"};}
    public static int Main(){try{Run().GetAwaiter().GetResult();Console.WriteLine("Cloud client tests passed: "+passed);return 0;}catch(Exception ex){Console.WriteLine("FAIL "+ex.Message);return 1;}}
    static async Task Run(){
        string root=Path.Combine(Path.GetTempPath(),"cqg-cloud-client-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try{
            PrivateState.Save(Path.Combine(root,"watch-cloud.bin"),new CloudWatchCredential{Id=new string('a',32),Secret=new string('b',64)});
            var options=new NotificationOptions{WechatEnabled=true,GameWatchEnabled=true,CloudWatchEnabled=true,VoiceEnabled=true,VoiceGameEnabled=true,VoiceGlobalResetEnabled=true,CloudTiboEnabled=true,CloudEmergencyVoiceEnabled=true,VoiceDailyMax=20};
            var now=DateTimeOffset.UtcNow;var sender=new MockNotificationTransport();var handler=new Handler();
            using(var engine=new NotificationEngine(new NoticeFileStore(Path.Combine(root,"state.json")),sender,()=>options,Secret,()=>now,new ExistingLicenseNoticeEntitlements()))
            using(var watch=new GameWatchRuntime(root,engine,()=>options,Secret,new Probe(),new CloudWatchHttp(handler))){
                await watch.SampleAsync(now);now=now.AddSeconds(3);await watch.SampleAsync(now);await engine.PumpAsync(true);
                Check(handler.Body.Contains("gameEvent")&&handler.Body.Contains("\"tiboEnabled\":true")&&handler.Body.Contains("\"voiceEnabled\":true"),"confirmed-event-and-cloud-phone-preferences-uploaded-together");
                Check(sender.Messages.Count==0&&engine.CallsToday()==0,"cloud-route-never-also-dials-locally");
                Check(watch.CloudVoiceManaged&&watch.CloudTiboManaged,"readiness-requires-explicit-server-confirmation");
                Check(watch.CloudStatus.Contains("不触发TIBO电话")&&!watch.CloudStatus.Contains(Secret().Token),"unverified-primary-source-is-visible-without-secret-leak");
                options.CloudTiboEnabled=false;options.CloudEmergencyVoiceEnabled=false;watch.SettingsChanged();now=now.AddSeconds(3);await watch.SampleAsync(now);
                Check(handler.Body.Contains("\"tiboEnabled\":false")&&handler.Body.Contains("\"voiceEnabled\":false"),"turning-off-cloud-rules-is-explicitly-sent-to-server");
                await engine.PumpAsync(true);Check(sender.Messages.Count==0,"switching-back-to-local-mode-does-not-repeat-delegated-game-call");
            }
            var defaults=new NotificationOptions();Check(!defaults.CloudTiboEnabled&&!defaults.CloudEmergencyVoiceEnabled&&!defaults.VoiceEnabled,"new-install-does-not-enable-paid-cloud-features");
            var remote=new Handler{Managed=false};using(var engine=new NotificationEngine(new NoticeFileStore(Path.Combine(root,"state.json")),new MockNotificationTransport(),()=>options,Secret,()=>now,new ExistingLicenseNoticeEntitlements()))
            using(var watch=new GameWatchRuntime(root,engine,()=>options,Secret,new Probe(),new CloudWatchHttp(remote))){await watch.SampleAsync(now);Check(!watch.CloudVoiceManaged&&!watch.CloudTiboManaged,"old-server-does-not-look-like-a-ready-cloud-sender");}
            var testHandler=new Handler();using(var http=new CloudWatchHttp(testHandler)){
                var credential=new CloudWatchCredential{Id=new string('a',32),Secret=new string('b',64)};
                var refused=await http.TestVoiceAsync(credential,false,CancellationToken.None);Check(refused.Error=="confirm"&&testHandler.Calls==0,"cloud-phone-test-cannot-send-without-cost-confirmation");
                var queued=await http.TestVoiceAsync(credential,true,CancellationToken.None);Check(queued.Status=="queued"&&testHandler.Body.Contains("\"confirmCosts\":true")&&!testHandler.Body.Contains(Secret().Token),"confirmed-cloud-test-uses-authenticated-queue-without-exposing-push-token");
                testHandler.Status=HttpStatusCode.InternalServerError;var unknown=await http.TestVoiceAsync(credential,true,CancellationToken.None);Check(unknown.Status=="unknown","server-error-is-not-a-definite-failure-that-invites-redial");
                testHandler.Status=HttpStatusCode.OK;testHandler.TestBody="{\"ok\":false,\"status\":\"accepted\"}";var invalid=await http.TestVoiceAsync(credential,true,CancellationToken.None);Check(invalid.Status=="unknown","invalid-cloud-test-response-cannot-claim-success");
            }
            var clawOptions=new NotificationOptions{WechatEnabled=true,ClawBotEnabled=true,CloudWatchEnabled=true};
            var codes=new[]{"needs_message","session_expired","storage","not_connected"};var labels=new[]{"主动发一条消息","重新扫码","检查存储","云端配对"};
            for(int i=0;i<codes.Length;i++){
                var h=new Handler{ClawStatus=codes[i],ClawError="claw_"+codes[i]};
                using(var watch=new GameWatchRuntime(root,null,()=>clawOptions,Secret,new Probe(),new CloudWatchHttp(h))){await watch.SampleAsync(DateTimeOffset.UtcNow);Check(watch.CloudStatus.Contains(labels[i])&&!watch.CloudStatus.Contains(Secret().Token),"claw-status-chinese-guidance-"+codes[i]);}
            }
            var legacy=new Handler();using(var watch=new GameWatchRuntime(root,null,()=>clawOptions,Secret,new Probe(),new CloudWatchHttp(legacy))){await watch.SampleAsync(DateTimeOffset.UtcNow);Check(watch.CloudStatus.Contains("状态尚未确认"),"old-server-claw-boolean-keeps-compatible-unknown-state");}
            var legacyReady=new Handler{ClawReady=true};using(var watch=new GameWatchRuntime(root,null,()=>clawOptions,Secret,new Probe(),new CloudWatchHttp(legacyReady))){await watch.SampleAsync(DateTimeOffset.UtcNow);Check(watch.CloudStatus.Contains("会话可用")&&watch.CloudStatus.Contains("不代表消息已送达"),"old-server-ready-boolean-is-not-final-delivery-claim");}
            var unsafeHandler=new Handler{ClawStatus=Secret().Token,ClawError=Secret().Token};using(var watch=new GameWatchRuntime(root,null,()=>clawOptions,Secret,new Probe(),new CloudWatchHttp(unsafeHandler))){await watch.SampleAsync(DateTimeOffset.UtcNow);Check(!watch.CloudStatus.Contains(Secret().Token),"claw-unknown-server-diagnostic-is-never-echoed");}
            var rejected=new Handler{Status=HttpStatusCode.Conflict,HeartbeatBody="{\"ok\":false,\"error\":\"clawbot\",\"clawbotStatus\":\"needs_message\"}"};
            using(var watch=new GameWatchRuntime(root,null,()=>clawOptions,Secret,new Probe(),new CloudWatchHttp(rejected))){await watch.SampleAsync(DateTimeOffset.UtcNow);Check(watch.CloudStatus.Contains("心跳未确认")&&watch.CloudStatus.Contains("主动发一条消息")&&!watch.CloudVoiceManaged,"claw-only-refusal-has-guidance-without-false-readiness");}
            var transportHandler=new Handler{Status=HttpStatusCode.Conflict,HeartbeatBody="{\"ok\":false,\"error\":\"clawbot\",\"clawbotStatus\":\"session_expired\"}"};
            using(var claw=new ClawBotNotificationTransport(root,transportHandler)){
                var result=await claw.SendAsync(new NoticeMessage{Id=new string('c',64),Channel="clawbot",Title="模拟",Content="测试",Deadline=DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeMilliseconds()},new string('b',64),CancellationToken.None);
                Check(result.Error=="claw_session_expired"&&!result.Retryable&&transportHandler.Calls==1,"claw-notice-test-preserves-specific-failure-without-retry");
                transportHandler.HeartbeatBody=LocalStore.Json.Serialize(new{ok=false,error="clawbot",clawbotStatus=Secret().Token});
                var unknown=await claw.SendAsync(new NoticeMessage{Id=new string('d',64),Channel="clawbot",Title="模拟",Content="测试",Deadline=DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeMilliseconds()},new string('b',64),CancellationToken.None);
                Check(unknown.Error=="clawbot"&&!unknown.Retryable&&!NoticeText.Error(unknown.Error).Contains(Secret().Token),"unknown-claw-409-state-falls-back-without-echoing-or-resending");
            }
        }finally{foreach(string file in Directory.GetFiles(root))File.Delete(file);Directory.Delete(root);}
    }
}
