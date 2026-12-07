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

internal static class GameWatchTests {
    private static int passed;private const string Fake="FAKE_PUSHPLUS_TOKEN_ONLY_FOR_LOCAL_TEST";
    private static void Check(bool value,string name){if(!value)throw new Exception(name);passed++;Console.WriteLine("PASS "+name);}
    private sealed class Probe:IGameWatchProbe {public GameWatchSnapshot Value=new GameWatchSnapshot{Known=true,Running=true};public int Reads;public GameWatchSnapshot Read(){Reads++;return Value;}}
    private sealed class StuckProbe:IGameWatchProbe {public readonly ManualResetEvent Release=new ManualResetEvent(false);public int Reads;public bool Throw;public GameWatchSnapshot Read(){Interlocked.Increment(ref Reads);Release.WaitOne();if(Throw)throw new IOException(Fake);return new GameWatchSnapshot{Known=true,Running=true};}}
    private sealed class Handler:HttpMessageHandler {
        public int Calls;public string Body,Auth,Response;public Uri Uri;public bool Throw,Armed=true;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel){Calls++;Body=await request.Content.ReadAsStringAsync();Auth=request.Headers.Authorization.ToString();Uri=request.RequestUri;if(Throw)throw new IOException(Fake);var body=LocalStore.Json.DeserializeObject(Body) as Dictionary<string,object>;string ack=null;if(body!=null&&body.ContainsKey("gameEvent")){var game=body["gameEvent"] as Dictionary<string,object>;if(game!=null)ack=game["id"] as string;}return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Response??LocalStore.Json.Serialize(new{ok=true,armed=Armed,tokenConfigured=Armed,gameEventAck=ack}))};}
    }
    private sealed class Store:INoticePersistence {public string Json;public NoticeState Load(){return Json==null?new NoticeState():LocalStore.Json.Deserialize<NoticeState>(Json);}public void Save(NoticeState value){Json=LocalStore.Json.Serialize(value);}}
    private sealed class Transport:INotificationTransport {public int Calls;public bool IsSimulation{get{return false;}}public Task<NoticeResult> SendAsync(NoticeMessage message,string token,CancellationToken cancel){Calls++;return Task.FromResult(new NoticeResult{Status="accepted"});}public void Dispose(){}}
    private sealed class HeldVoiceTransport:INotificationTransport {public int Calls;public readonly TaskCompletionSource<NoticeResult> Result=new TaskCompletionSource<NoticeResult>();public bool IsSimulation{get{return false;}}public Task<NoticeResult> SendAsync(NoticeMessage message,string token,CancellationToken cancel){Interlocked.Increment(ref Calls);return Result.Task;}public void Dispose(){}}
    [STAThread]public static int Main(){try{Run().GetAwaiter().GetResult();Console.WriteLine("Game/watch tests passed: "+passed);return 0;}catch(Exception e){Console.WriteLine("FAIL "+e.Message);return 1;}}
    private static async Task Run(){
        var now=DateTimeOffset.Parse("2026-10-16T00:00:00+08:00");
        Check(GameDisconnectMatch.Matches("mhtab","网络错误","网络错误，请重新登录"),"provided-popup-phrase-matches-game");
        Check(GameDisconnectMatch.Matches("xyq","网络错误","网络错误, 请重新登录。"),"punctuation-and-whitespace-variant");
        Check(!GameDisconnectMatch.Matches("chrome","网络错误","网络错误，请重新登录"),"other-app-network-dialog-excluded");
        Check(!GameDisconnectMatch.Matches("mhtab","提示","网络错误，请重新登录"),"unrelated-title-excluded");
        Check(!GameDisconnectMatch.Matches("mhtab","网络错误","确定"),"title-alone-is-not-enough");
        var state=new GameWatchState();var error=new GameWatchSnapshot{Known=true,Running=true,DisconnectDialog=true};
        Check(GameWatchTracker.Observe(state,error,now)==null,"first-sample-debounced");
        Check(GameWatchTracker.Observe(state,error,now.AddSeconds(1))==null,"short-transient-not-confirmed");
        string id=GameWatchTracker.Observe(state,error,now.AddSeconds(2));Check(id!=null,"stable-popup-generates-one-episode");
        Check(GameWatchTracker.Observe(state,error,now.AddHours(1))==null,"persistent-popup-never-repeats");
        var restored=LocalStore.Json.Deserialize<GameWatchState>(LocalStore.Json.Serialize(state));Check(GameWatchTracker.Observe(restored,error,now.AddHours(2))==null,"episode-persists-across-restart");
        GameWatchTracker.Observe(state,new GameWatchSnapshot(),now.AddSeconds(5));Check(state.EpisodeId==id,"unreadable-sample-does-not-rearm");
        var noError=new GameWatchSnapshot{Known=true,Running=true};GameWatchTracker.Observe(state,noError,now.AddSeconds(10));GameWatchTracker.Observe(state,noError,now.AddSeconds(39));Check(state.EpisodeId==id,"brief-popup-disappearance-does-not-rearm");
        GameWatchTracker.Observe(state,noError,now.AddSeconds(40));Check(state.EpisodeId==null,"30-seconds-without-popup-rearms");
        GameWatchTracker.Observe(state,error,now.AddSeconds(41));Check(GameWatchTracker.Observe(state,error,now.AddSeconds(43))!=id,"new-episode-has-new-id");
        var candidate=new GameWatchState();GameWatchTracker.Observe(candidate,error,now);GameWatchTracker.Observe(candidate,new GameWatchSnapshot(),now.AddHours(1));Check(GameWatchTracker.Observe(candidate,error,now.AddHours(2))==null,"unknown-gap-breaks-debounce");
        Check(!new NotificationOptions().GameWatchEnabled&&!new NotificationOptions().CloudWatchEnabled,"upgraded-users-default-to-off");
        var old=LocalStore.Json.Deserialize<NotificationOptions>("{\"WechatEnabled\":true,\"VoiceDailyMax\":1,\"WeeklyThreshold\":20}");Check(old.WechatEnabled&&!old.CloudWatchEnabled,"old-settings-compatible");
        var settings=new NotificationOptions{WechatEnabled=true,VoiceEnabled=true,GameWatchEnabled=true,CloudWatchEnabled=true};var store=new Store();var transport=new Transport();
        string root=Path.GetFullPath("work/watch-client-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        var credential=new CloudWatchCredential{Id=new string('a',32),Secret=new string('b',64)};PrivateState.Save(Path.Combine(root,"watch-cloud.bin"),credential);
        Check(!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(root,"watch-cloud.bin"))).Contains(credential.Secret),"pairing-secret-is-dpapi-encrypted");
        using(var engine=new NotificationEngine(store,transport,delegate{return settings;},delegate{return new NotificationSecret{Token=Fake,RecipientId="test"};},delegate{return now;},new ExistingLicenseNoticeEntitlements())){
            var handler=new Handler();var probe=new Probe();
            using(var runtime=new GameWatchRuntime(root,engine,delegate{return settings;},delegate{return new NotificationSecret{Token=Fake,RecipientId="test"};},probe,new CloudWatchHttp(handler))){
                await runtime.SampleAsync(now);Check(handler.Calls==1&&handler.Uri.AbsoluteUri==CloudWatchHttp.Endpoint&&handler.Uri.Scheme=="https","fixed-https-heartbeat-endpoint");
                Check(!handler.Uri.AbsoluteUri.Contains(credential.Secret)&&handler.Auth.EndsWith(credential.Secret),"cloud-credential-only-in-auth-header");
                Check(handler.Body.Contains("pushToken")&&!handler.Body.Contains("account")&&!handler.Body.Contains("screenshot"),"minimal-telemetry-and-initial-token-sync");
                int size=Encoding.UTF8.GetByteCount(handler.Body);Check(size<700,"heartbeat-json-is-small");
                await runtime.SampleAsync(now.AddSeconds(10));Check(handler.Calls==1,"heartbeat-not-faster-than-15-seconds");
                await runtime.SampleAsync(now.AddSeconds(15));Check(handler.Calls==2&&!handler.Body.Contains("pushToken"),"token-not-resent-on-every-heartbeat");
                Check(runtime.CloudStatus.Contains("已开启"),"arm-only-after-server-ack");
                settings.CloudWatchEnabled=false;handler.Throw=true;await runtime.SampleAsync(now.AddSeconds(30));Check(runtime.CloudStatus.Contains("暂停尚未确认"),"network-failure-cannot-falsely-confirm-pause");
                handler.Throw=false;handler.Armed=false;await runtime.SampleAsync(now.AddSeconds(45));Check(runtime.CloudStatus=="云端已确认暂停","pause-requires-server-confirmation");
                Check(!runtime.CloudStatus.Contains(Fake),"transport-errors-do-not-expose-token");
                settings.CloudWatchEnabled=true;handler.Response="{\"ok\":true}";await runtime.SampleAsync(now.AddSeconds(46));runtime.SettingsChanged();await runtime.SampleAsync(now.AddSeconds(46));Check(runtime.CloudStatus.Contains("未确认"),"incomplete-server-response-never-confirms-protection");handler.Response=null;settings.CloudWatchEnabled=false;
                probe.Value=error;await runtime.SampleAsync(now.AddSeconds(47));await runtime.SampleAsync(now.AddSeconds(50));var rows=engine.Records();Check(rows.Count(d=>d.Event.Kind==NoticeKind.GameDisconnected&&d.Channel=="wechat")==1,"game-uses-existing-wechat-event-queue");
                Check(!rows.Any(d=>d.Channel=="voice"),"game-never-triggers-paid-voice");await runtime.SampleAsync(now.AddSeconds(55));Check(engine.Records().Length==1,"same-popup-queue-deduplicated");
                var message=NoticeText.Message(rows[0].Event,"wechat",false);Check(message.Title=="梦幻西游掉线提醒"&&!message.Content.Contains("全局公告"),"game-copy-distinct-from-tibo");
                Check(!File.ReadAllText(Path.Combine(root,"watch-state.json")).Contains(Fake)&&!store.Json.Contains(Fake),"token-excluded-from-game-and-notice-history");
                settings.GameWatchEnabled=false;probe.Value=noError;int reads=probe.Reads;await runtime.SampleAsync(now.AddMinutes(1));Check(probe.Reads==reads,"disabled-game-watch-does-not-probe-windows");
            }
        }
        Check(!CloudWatchHttp.Valid(new CloudWatchCredential{Id="../bad",Secret="wrong"}),"invalid-pairing-rejected");
        var clearedSettings=new NotificationOptions{WechatEnabled=true,CloudWatchEnabled=true};NotificationSecret actualSecret=new NotificationSecret{Token=Fake,RecipientId="test"};
        string clearRoot=Path.GetFullPath("work/watch-clear-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(clearRoot);PrivateState.Save(Path.Combine(clearRoot,"watch-cloud.bin"),credential);
        var clearHandler=new Handler();using(var clearEngine=new NotificationEngine(new Store(),new Transport(),delegate{return clearedSettings;},delegate{return actualSecret;},delegate{return now;},new ExistingLicenseNoticeEntitlements()))using(var watch=new GameWatchRuntime(clearRoot,clearEngine,delegate{return clearedSettings;},delegate{return actualSecret;},new Probe(),new CloudWatchHttp(clearHandler))){await watch.SampleAsync(now);actualSecret=null;clearHandler.Armed=false;watch.CredentialsChanged();await watch.SampleAsync(now.AddSeconds(1));Check(clearHandler.Body.Contains("\"enabled\":false")&&!clearHandler.Body.Contains("pushToken")&&watch.CloudStatus.Contains("确认暂停"),"deleting-token-disarms-cloud-without-resending-secret");}
        string unknownRoot=Path.GetFullPath("work/watch-unknown-arm-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(unknownRoot);PrivateState.Save(Path.Combine(unknownRoot,"watch-cloud.bin"),credential);clearedSettings.CloudWatchEnabled=true;actualSecret=new NotificationSecret{Token=Fake,RecipientId="test"};var unknownHandler=new Handler{Throw=true};
        using(var engine=new NotificationEngine(new Store(),new Transport(),delegate{return clearedSettings;},delegate{return actualSecret;},delegate{return now;},new ExistingLicenseNoticeEntitlements()))using(var watch=new GameWatchRuntime(unknownRoot,engine,delegate{return clearedSettings;},delegate{return actualSecret;},new Probe(),new CloudWatchHttp(unknownHandler))){await watch.SampleAsync(now);Check(LocalStore.Load<GameWatchState>(Path.Combine(unknownRoot,"watch-state.json")).PendingArm,"unknown-arm-persists-before-network");clearedSettings.CloudWatchEnabled=false;actualSecret=null;unknownHandler.Throw=false;unknownHandler.Armed=false;watch.SettingsChanged();await watch.SampleAsync(now.AddSeconds(1));Check(unknownHandler.Calls==2&&watch.CloudStatus.Contains("确认暂停"),"unknown-arm-still-disarmed-after-off-switch");}
        string pendingRoot=Path.GetFullPath("work/watch-pending-game-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(pendingRoot);PrivateState.Save(Path.Combine(pendingRoot,"watch-cloud.bin"),credential);var pendingOptions=new NotificationOptions{WechatEnabled=true,GameWatchEnabled=true,CloudWatchEnabled=true};var pendingProbe=new Probe{Value=error};var pendingHandler=new Handler{Throw=true};var pendingStore=new Store();var pendingTransport=new Transport();Func<NotificationSecret> fakeSecret=delegate{return new NotificationSecret{Token=Fake,RecipientId="test"};};
        using(var engine=new NotificationEngine(pendingStore,pendingTransport,delegate{return pendingOptions;},fakeSecret,delegate{return now;},new ExistingLicenseNoticeEntitlements())){
            using(var watch=new GameWatchRuntime(pendingRoot,engine,delegate{return pendingOptions;},fakeSecret,pendingProbe,new CloudWatchHttp(pendingHandler))){await watch.SampleAsync(now);await watch.SampleAsync(now.AddSeconds(3));var pending=LocalStore.Load<GameWatchState>(Path.Combine(pendingRoot,"watch-state.json"));Check(pending.PendingGameId!=null&&pending.GameViaCloud,"short-network-loss-persists-game-event");Check(engine.Records().Length==0&&pendingTransport.Calls==0,"cloud-game-route-does-not-also-send-locally");}
            var recoveredHandler=new Handler();using(var watch=new GameWatchRuntime(pendingRoot,engine,delegate{return pendingOptions;},fakeSecret,pendingProbe,new CloudWatchHttp(recoveredHandler))){await watch.SampleAsync(now.AddSeconds(20));Check(recoveredHandler.Body.Contains("gameEvent"),"pending-game-survives-restart-and-network-recovery");Check(LocalStore.Load<GameWatchState>(Path.Combine(pendingRoot,"watch-state.json")).PendingGameId==null,"server-ack-clears-pending-game-event");await watch.SampleAsync(now.AddSeconds(35));Check(!recoveredHandler.Body.Contains("gameEvent"),"acknowledged-popup-is-not-reported-again");}
        }
        string stuckRoot=Path.GetFullPath("work/watch-stuck-probe-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(stuckRoot);PrivateState.Save(Path.Combine(stuckRoot,"watch-cloud.bin"),credential);
        var stuckProbe=new StuckProbe();var stuckHandler=new Handler();
        using(var watch=new GameWatchRuntime(stuckRoot,null,delegate{return pendingOptions;},fakeSecret,stuckProbe,new CloudWatchHttp(stuckHandler))){
            var first=watch.SampleAsync(now);Check(await Task.WhenAny(first,Task.Delay(2000))==first,"stuck-game-probe-does-not-block-heartbeat");await first;
            Check(stuckHandler.Calls==1&&watch.CloudStatus.Contains("已开启")&&watch.GameStatus.Contains("无法读取"),"unknown-game-status-can-still-confirm-heartbeat");
            await watch.SampleAsync(now.AddSeconds(16));Check(stuckProbe.Reads==1&&stuckHandler.Calls==2,"stuck-probe-never-accumulates-background-workers");
            stuckProbe.Release.Set();await Task.Delay(50);await watch.SampleAsync(now.AddSeconds(32));Check(watch.GameStatus.Contains("游戏进程运行"),"game-detection-resumes-after-probe-recovers");
        }
        var throwProbe=new StuckProbe{Throw=true};throwProbe.Release.Set();var throwHandler=new Handler();
        using(var watch=new GameWatchRuntime(stuckRoot,null,delegate{return pendingOptions;},fakeSecret,throwProbe,new CloudWatchHttp(throwHandler))){await watch.SampleAsync(now.AddMinutes(1));Check(throwHandler.Calls==1&&watch.GameStatus.Contains("无法读取")&&!watch.CloudStatus.Contains(Fake),"probe-exception-does-not-stop-heartbeat-or-leak-error-content");}
        string voiceRoot=Path.GetFullPath("work/watch-cloud-game-voice-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(voiceRoot);PrivateState.Save(Path.Combine(voiceRoot,"watch-cloud.bin"),credential);
        var voiceOptions=new NotificationOptions{WechatEnabled=true,CloudWatchEnabled=true,GameWatchEnabled=true,VoiceEnabled=true,VoiceGameEnabled=true};var voiceProbe=new Probe{Value=new GameWatchSnapshot()};var voiceHandler=new Handler();var voiceStore=new Store();var voiceTransport=new Transport();var liveNow=now;
        using(var engine=new NotificationEngine(voiceStore,voiceTransport,delegate{return voiceOptions;},fakeSecret,delegate{return liveNow;},new ExistingLicenseNoticeEntitlements())){
            using(var watch=new GameWatchRuntime(voiceRoot,engine,delegate{return voiceOptions;},fakeSecret,voiceProbe,new CloudWatchHttp(voiceHandler))){
                await watch.SampleAsync(liveNow);Check(engine.Records().Length==0,"unobservable-game-never-queues-emergency-phone");voiceProbe.Value=error;liveNow=now.AddSeconds(2);await watch.SampleAsync(liveNow);Check(engine.Records().Length==0,"single-popup-sample-never-triggers-phone");liveNow=now.AddSeconds(4);await watch.SampleAsync(liveNow);await engine.PumpAsync(true);
                Check(engine.Records().Length==1&&engine.Records()[0].Channel=="voice"&&voiceTransport.Calls==1,"cloud-wechat-and-local-game-phone-use-one-path-each");Check(voiceHandler.Body.Contains("gameEvent"),"paid-game-phone-does-not-remove-cloud-wechat-event");
            }
            using(var watch=new GameWatchRuntime(voiceRoot,engine,delegate{return voiceOptions;},fakeSecret,voiceProbe,new CloudWatchHttp(new Handler()))){liveNow=now.AddSeconds(20);await watch.SampleAsync(liveNow);await engine.PumpAsync(true);Check(voiceTransport.Calls==1,"game-runtime-restart-does-not-repeat-paid-call");}
        }
        string heldRoot=Path.GetFullPath("work/watch-held-game-voice-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(heldRoot);PrivateState.Save(Path.Combine(heldRoot,"watch-cloud.bin"),credential);var heldTransport=new HeldVoiceTransport();var heldHandler=new Handler();liveNow=now;
        using(var engine=new NotificationEngine(new Store(),heldTransport,delegate{return voiceOptions;},fakeSecret,delegate{return liveNow;},new ExistingLicenseNoticeEntitlements()))using(var watch=new GameWatchRuntime(heldRoot,engine,delegate{return voiceOptions;},fakeSecret,new Probe{Value=error},new CloudWatchHttp(heldHandler))){
            await watch.SampleAsync(liveNow);liveNow=now.AddSeconds(2);var pending=watch.SampleAsync(liveNow);Check(await Task.WhenAny(pending,Task.Delay(2000))==pending,"slow-phone-request-does-not-block-heartbeat");await pending;Check(heldTransport.Calls==1&&heldHandler.Calls==2,"heartbeat-confirms-while-phone-result-is-pending");heldTransport.Result.SetResult(new NoticeResult{Status="accepted"});await Task.Delay(50);
        }
    }
}
