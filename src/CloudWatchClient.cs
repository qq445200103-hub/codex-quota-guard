using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CodexRateMonitorNative {
    internal sealed class CloudWatchCredential { public string Id {get;set;} public string Secret {get;set;} }
    internal sealed class CloudWatchReply {public bool ok {get;set;}public bool armed {get;set;}public bool tokenConfigured {get;set;}public string lastNoticeStatus {get;set;}public string gameEventAck {get;set;}public bool clawbotConfigured {get;set;}public string clawbotStatus {get;set;}public string clawbotLastError {get;set;}public string error {get;set;}public bool cloudTiboEnabled {get;set;}public bool cloudVoiceManaged {get;set;}public long cloudTiboLastSuccess {get;set;}public string cloudTiboSourceStatus {get;set;}public int cloudVoiceAttempts {get;set;}public List<string> cloudVoiceAttemptTimes {get;set;}public string cloudVoiceLastStatus {get;set;} }
    internal sealed class CloudWatchHttp : IDisposable {
        internal const string Endpoint="https://example.com/quota-guard/watch/heartbeat";
        private readonly HttpClient http;
        internal CloudWatchHttp():this(new HttpClientHandler{AllowAutoRedirect=false}){}
        internal CloudWatchHttp(HttpMessageHandler handler){ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;http=new HttpClient(handler);http.Timeout=TimeSpan.FromSeconds(8);http.MaxResponseContentBufferSize=4096;}
        internal static bool Valid(CloudWatchCredential c){return c!=null&&c.Id!=null&&Regex.IsMatch(c.Id,@"^[a-f0-9]{32}$")&&c.Secret!=null&&Regex.IsMatch(c.Secret,@"^[a-f0-9]{64}$");}
        internal async Task<NoticeResult> TestVoiceAsync(CloudWatchCredential credential,bool confirmed,CancellationToken cancel){
            if(!confirmed)return NoticeResult.Fail("confirm",false);if(!Valid(credential))return NoticeResult.Fail("config",false);
            try{using(var request=new HttpRequestMessage(HttpMethod.Post,"https://example.com/quota-guard/watch/voice-test")){
                request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",credential.Id+"."+credential.Secret);request.Headers.ExpectContinue=false;
                request.Content=new StringContent(LocalStore.Json.Serialize(new{schemaVersion=1,id=Guid.NewGuid().ToString("N"),sentAt=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),confirmCosts=true}),Encoding.UTF8,"application/json");
                using(var response=await http.SendAsync(request,cancel).ConfigureAwait(false)){
                    if((int)response.StatusCode>=500)return new NoticeResult{Status="unknown",Error="http"};if(!response.IsSuccessStatusCode)return NoticeResult.Fail((int)response.StatusCode==429?"rate":"http",false);string raw=await response.Content.ReadAsStringAsync().ConfigureAwait(false);if(raw.Length>4096)return new NoticeResult{Status="unknown",Error="protocol"};
                    var value=LocalStore.Json.DeserializeObject(raw) as Dictionary<string,object>;object ok,status;
                    if(value==null||!value.TryGetValue("ok",out ok)||!(ok is bool)||!(bool)ok||!value.TryGetValue("status",out status)||!(status is string))return new NoticeResult{Status="unknown",Error="protocol"};
                    return new NoticeResult{Status=(string)status};
                }
            }}catch{return new NoticeResult{Status="unknown",Error="network"};}
        }
        internal async Task<CloudWatchReply> SendAsync(CloudWatchCredential credential,object payload,CancellationToken cancel){
            if(!Valid(credential))return null;
            try{using(var request=new HttpRequestMessage(HttpMethod.Post,Endpoint)){
                request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",credential.Id+"."+credential.Secret);
                request.Headers.ExpectContinue=false;request.Content=new StringContent(LocalStore.Json.Serialize(payload),Encoding.UTF8,"application/json");
                using(var response=await http.SendAsync(request,cancel).ConfigureAwait(false)){
                    if(!response.IsSuccessStatusCode){
                        if(response.StatusCode!=HttpStatusCode.Conflict)return null;
                        string rejected=await response.Content.ReadAsStringAsync().ConfigureAwait(false);if(rejected.Length>4096)return null;
                        var failure=LocalStore.Json.Deserialize<CloudWatchReply>(rejected);
                        return failure!=null&&!failure.ok&&failure.error=="clawbot"&&NoticeText.ClawStateCode(false,failure.clawbotStatus)!="unavailable"?failure:null;
                    }
                    string raw=await response.Content.ReadAsStringAsync().ConfigureAwait(false);if(raw.Length>4096)return null;
                    var values=LocalStore.Json.DeserializeObject(raw) as Dictionary<string,object>;
                    if(values==null||!values.ContainsKey("ok")||!(values["ok"] is bool)||!(bool)values["ok"]||!values.ContainsKey("armed")||!(values["armed"] is bool)||!values.ContainsKey("tokenConfigured")||!(values["tokenConfigured"] is bool))return null;
                    var reply=LocalStore.Json.Deserialize<CloudWatchReply>(raw);return reply!=null&&reply.ok?reply:null;
                }
            }}catch{return null;}
        }
        public void Dispose(){http.Dispose();}
    }
    internal sealed class GameWatchRuntime : IDisposable {
        private readonly string path,credentialPath;private readonly NotificationEngine engine;
        private readonly Func<NotificationOptions> options;private readonly Func<NotificationSecret> secrets;
        private readonly IGameWatchProbe probe;private readonly CloudWatchHttp cloud;private readonly CancellationTokenSource cancellation=new CancellationTokenSource();
        private GameWatchState state;private DateTimeOffset lastTick=DateTimeOffset.MinValue,lastHeartbeat=DateTimeOffset.MinValue;
        private int busy;private bool disposed,storageSafe=true,stateLoaded,preferencesPending=true;private volatile bool urgent;private string syncedTokenHash;
        private DateTimeOffset lastStorageRetry=DateTimeOffset.MinValue;private bool heartbeatConfirmed;
        private Task<GameWatchSnapshot> pendingProbe;private bool probeIssueReported;private DateTimeOffset lastFailureLog=DateTimeOffset.MinValue;
        private string lastClawDiagnostic;
        internal string GameStatus {get;private set;} internal string CloudStatus {get;private set;}
        internal bool CloudTiboManaged {get;private set;} internal bool CloudVoiceManaged {get;private set;}
        internal string TiboSourceStatus {get;private set;}
        internal Task<NoticeResult> TestVoiceAsync(bool confirmed){return cloud.TestVoiceAsync(PrivateState.Load<CloudWatchCredential>(credentialPath),confirmed,cancellation.Token);}
        internal bool Paired {get{return CloudWatchHttp.Valid(PrivateState.Load<CloudWatchCredential>(credentialPath));}}
        internal GameWatchRuntime(string root,NotificationEngine notifications,Func<NotificationOptions> settings,Func<NotificationSecret> credentials):this(root,notifications,settings,credentials,new WindowsGameWatchProbe(),new CloudWatchHttp()){}
        internal GameWatchRuntime(string root,NotificationEngine notifications,Func<NotificationOptions> settings,Func<NotificationSecret> credentials,IGameWatchProbe reader,CloudWatchHttp http){
            path=Path.Combine(root,"watch-state.json");credentialPath=Path.Combine(root,"watch-cloud.bin");engine=notifications;options=settings;secrets=credentials;probe=reader;cloud=http;
            try{if(File.Exists(path)&&new FileInfo(path).Length>16384)throw new IOException();state=File.Exists(path)?LocalStore.Json.Deserialize<GameWatchState>(File.ReadAllText(path)):new GameWatchState();if(state==null)throw new IOException();stateLoaded=true;}catch(Exception ex){state=new GameWatchState();storageSafe=false;DiagnosticLog.Write("watch-state-read-failed","type="+ex.GetType().Name);}
            GameStatus="游戏检测尚未启用";CloudStatus=Paired?"已配对，云端保护尚未确认开启":"云端失联保护尚未配对";
            if(!storageSafe){GameStatus="监控记录不可用，游戏通知已停止";CloudStatus="监控记录不可用，云端状态无法确认";}
        }
        private bool Persist(){try{LocalStore.Save(path,state);return true;}catch(Exception ex){storageSafe=false;lastStorageRetry=DateTimeOffset.UtcNow;DiagnosticLog.Write("watch-state-write-failed","type="+ex.GetType().Name);GameStatus="监控记录无法保存，已停止游戏外发";CloudStatus="监控记录无法保存，请检查本地权限";return false;}}
        internal void SettingsChanged(){urgent=true;preferencesPending=true;CloudStatus="设置已变更，正在确认云端状态";}
        internal void CredentialsChanged(){syncedTokenHash=null;SettingsChanged();}
        internal void Tick(){
            var o=options();if(!preferencesPending&&!o.GameWatchEnabled&&!o.CloudWatchEnabled&&!o.CloudTiboEnabled&&!state.RemoteArmed&&!state.PendingArm&&!state.PauseUnconfirmed&&state.PendingGameId==null){GameStatus="游戏检测已暂停";CloudStatus="云端失联保护已暂停";return;}
            if(disposed||DateTimeOffset.UtcNow-lastTick<TimeSpan.FromSeconds(2)||Interlocked.CompareExchange(ref busy,1,0)!=0)return;
            lastTick=DateTimeOffset.UtcNow;Task ignored=RunSafe();
        }
        private async Task RunSafe(){try{await Task.Run(async delegate{await SampleAsync(DateTimeOffset.UtcNow).ConfigureAwait(false);}).ConfigureAwait(false);}catch(Exception ex){CloudStatus="检测暂不可用，请查看监控设置";if(DateTimeOffset.UtcNow-lastFailureLog>=TimeSpan.FromMinutes(1)){lastFailureLog=DateTimeOffset.UtcNow;DiagnosticLog.Write("watch-update-failed","type="+ex.GetType().Name);}}finally{Interlocked.Exchange(ref busy,0);}}
        private async Task<GameWatchSnapshot> ReadGameAsync(){
            // Keep at most one native probe in flight. A stuck game window must not stop heartbeats.
            if(pendingProbe==null)pendingProbe=Task.Run(delegate{return probe.Read();});
            var current=pendingProbe;
            if(await Task.WhenAny(current,Task.Delay(400,cancellation.Token)).ConfigureAwait(false)!=current){
                if(!disposed&&!probeIssueReported){probeIssueReported=true;DiagnosticLog.Write("game-watch-probe-timeout",null);}
                return new GameWatchSnapshot();
            }
            pendingProbe=null;
            try{var result=await current.ConfigureAwait(false);probeIssueReported=false;return result??new GameWatchSnapshot();}
            catch(Exception ex){if(!probeIssueReported){probeIssueReported=true;DiagnosticLog.Write("game-watch-probe-failed","type="+ex.GetType().Name);}return new GameWatchSnapshot();}
        }
        private async Task PumpGameVoiceSafe(){try{await engine.PumpAsync(System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable()).ConfigureAwait(false);}catch{}}
        private string DescribeClaw(CloudWatchReply reply){
            string code=NoticeText.ClawStateCode(reply.clawbotConfigured,reply.clawbotStatus),error=NoticeText.ClawErrorCode(reply.clawbotLastError);
            string diagnostic=code+"/"+(error??"none");
            if(lastClawDiagnostic!=diagnostic){lastClawDiagnostic=diagnostic;DiagnosticLog.Write("watch-clawbot-status","state="+code+" error="+(error??"none"));}
            return NoticeText.ClawState(code)+(error==null?"":"；最近发送："+NoticeText.Error(error));
        }
        internal async Task SampleAsync(DateTimeOffset now){
            if(disposed)return;
            if(!storageSafe){if(!stateLoaded||now-lastStorageRetry<TimeSpan.FromSeconds(30))return;lastStorageRetry=now;if(!Persist())return;storageSafe=true;DiagnosticLog.Write("watch-storage-recovered",null);}
            var o=options();GameWatchSnapshot sample=null;
            if(o.GameWatchEnabled){
                sample=await ReadGameAsync().ConfigureAwait(false);if(disposed)return;GameStatus=!sample.Known?"无法读取标准游戏提示框，不能确认在线状态":sample.DisconnectDialog?"检测到网络错误提示；不自动登录":sample.Running?"游戏进程运行；未发现标准掉线提示（不等于确认在线）":"未发现梦幻西游进程；正常退出不视为掉线";
                if(sample.Known&&!sample.DisconnectDialog&&engine!=null)engine.CancelPendingGameVoice();
                string before=state.EpisodeId+"/"+state.CandidateSince+"/"+state.ClearSince;
                string episode=GameWatchTracker.Observe(state,sample,now);
                if(state.EpisodeId!=null&&state.GameScheduledEpisode!=state.EpisodeId){
                    state.GameScheduledEpisode=state.EpisodeId;state.GameViaCloud=(o.WechatEnabled||o.ClawBotEnabled)&&o.CloudWatchEnabled&&Paired;
                    if(state.GameViaCloud&&state.PendingGameId==null){state.PendingGameId=state.EpisodeId;state.PendingGameDetectedAt=NoticeTime.Parse(state.EpisodeDetectedAt)==DateTimeOffset.MinValue?NoticeTime.Iso(now):state.EpisodeDetectedAt;urgent=true;}
                    if(!Persist())return;
                }
                if(before!=state.EpisodeId+"/"+state.CandidateSince+"/"+state.ClearSince&&!Persist())return;
                // Reconcile a persisted episode after a crash before enqueue; the notification queue deduplicates its stable ID.
                episode=sample.Known&&sample.DisconnectDialog?state.EpisodeId:null;
                if(episode!=null&&(!state.GameViaCloud||(o.VoiceEnabled&&o.VoiceGameEnabled))){
                    var e=NotificationEngine.Local("game/"+episode,NoticeKind.GameDisconnected,now);e.Provider="mhxy";if(NoticeTime.Parse(state.EpisodeDetectedAt)!=DateTimeOffset.MinValue)e.DetectedAt=state.EpisodeDetectedAt;e.Sources=new List<string>{"梦幻西游提示框"};
                    if(state.GameViaCloud){if(o.CloudEmergencyVoiceEnabled)engine.Publish(e,true);else if(engine.PublishGameVoice(e)){Task ignored=PumpGameVoiceSafe();}}
                    else if(engine.Publish(e,false))await engine.PumpAsync(System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable()).ConfigureAwait(false);
                }
            }else GameStatus="游戏检测已暂停";
            if((!o.GameWatchEnabled||!(o.WechatEnabled||o.ClawBotEnabled)||!o.CloudWatchEnabled)&&state.PendingGameId!=null){state.PendingGameId=null;state.PendingGameDetectedAt=null;if(!Persist())return;}
            bool enabled=o.CloudWatchEnabled&&(o.WechatEnabled||o.ClawBotEnabled);
            if(!preferencesPending&&!enabled&&!o.CloudTiboEnabled&&!state.RemoteArmed&&!state.PendingArm&&!state.PauseUnconfirmed){CloudStatus="云端失联保护已暂停";return;}
            if(!urgent&&now-lastHeartbeat<TimeSpan.FromSeconds(15))return;urgent=false;lastHeartbeat=now;
            var credential=PrivateState.Load<CloudWatchCredential>(credentialPath);
            if(!CloudWatchHttp.Valid(credential)){CloudStatus="云端尚未配对；需作者配置本机专用凭据";return;}
            var secret=secrets();bool wechatReady=o.WechatEnabled&&secret!=null&&NoticeSecrets.ValidToken(secret.Token);if(enabled&&o.WechatEnabled&&!wechatReady&&!o.ClawBotEnabled){enabled=false;if(!state.RemoteArmed&&!state.PendingArm&&!state.PauseUnconfirmed){CloudStatus="请先保存 PushPlus Token；云端保护未确认开启";return;}}
            state.Sequence=Math.Max(state.Sequence+1,now.ToUnixTimeMilliseconds());if(!enabled)state.PauseUnconfirmed=true;else state.PendingArm=true;if(!Persist())return;
            var body=new Dictionary<string,object>{{"schemaVersion",1},{"sequence",state.Sequence},{"sentAt",now.ToUnixTimeMilliseconds()},{"enabled",enabled},{"game",sample==null?"not_monitored":!sample.Known?"unobservable":sample.DisconnectDialog?"disconnected":sample.Running?"running":"closed"}};
            if(enabled&&o.GameWatchEnabled&&state.PendingGameId!=null&&NoticeTime.Parse(state.PendingGameDetectedAt)>=now.AddMinutes(-20))body.Add("gameEvent",new Dictionary<string,object>{{"id",state.PendingGameId},{"detectedAt",NoticeTime.Parse(state.PendingGameDetectedAt).ToUnixTimeMilliseconds()}});
            string tokenHash=secret==null?null:NoticeTime.Hash(secret.Token);if((enabled||o.CloudTiboEnabled)&&wechatReady&&syncedTokenHash!=tokenHash)body.Add("pushToken",secret.Token);
            body.Add("wechatEnabled",wechatReady);body.Add("clawbotEnabled",o.ClawBotEnabled);
            if(enabled&&o.CloudQuotaSnapshotEnabled&&engine!=null){var quota=engine.QuotaSnapshot();if(quota!=null)body.Add("quotaSnapshot",quota);}
            body.Add("alerts",new{schemaVersion=1,tiboEnabled=o.CloudTiboEnabled,voiceEnabled=o.VoiceEnabled&&o.CloudEmergencyVoiceEnabled&&engine!=null&&engine.StorageSafe,globalVoice=o.VoiceGlobalResetEnabled,gameVoice=o.VoiceGameEnabled&&o.GameWatchEnabled,doubleCall=o.TiboDoubleCallEnabled,dailyMax=o.VoiceDailyMax,cooldownMinutes=o.VoiceCooldownMinutes,localVoiceAttempts=engine==null?new string[0]:engine.RecentVoiceAttempts()});
            var reply=await cloud.SendAsync(credential,body,cancellation.Token).ConfigureAwait(false);
            string clawInfo=o.ClawBotEnabled&&reply!=null?DescribeClaw(reply):null;
            if(reply==null||!reply.ok||reply.armed!=enabled||(enabled&&wechatReady&&!reply.tokenConfigured)){if(heartbeatConfirmed){DiagnosticLog.Write("watch-heartbeat-unconfirmed",null);heartbeatConfirmed=false;}CloudStatus=enabled?"心跳未确认；云端可能发出电脑失联提醒":"暂停尚未确认，云端可能仍发失联提醒";if(clawInfo!=null)CloudStatus+=" · "+clawInfo;return;}
            state.RemoteArmed=reply.armed;state.PendingArm=false;state.PauseUnconfirmed=false;state.LastCloudSuccess=NoticeTime.Iso(now);if(reply.tokenConfigured)syncedTokenHash=tokenHash;else syncedTokenHash=null;Persist();
            if(!heartbeatConfirmed){DiagnosticLog.Write("watch-heartbeat-confirmed",null);heartbeatConfirmed=true;}
            preferencesPending=false;CloudTiboManaged=reply.cloudTiboEnabled;CloudVoiceManaged=reply.cloudVoiceManaged;if(engine!=null)engine.MergeRemoteVoiceAttempts(reply.cloudVoiceAttemptTimes);
            TiboSourceStatus=reply.cloudTiboSourceStatus=="official_verified"?"云端TIBO已核验最新原文":reply.cloudTiboSourceStatus=="official_unreachable"?"云端TIBO原帖尚未通过核验；仅文字提醒，不触发TIBO电话":reply.cloudTiboSourceStatus=="feed_unavailable"?"云端TIBO来源获取失败，电话暂停":"云端TIBO等待首次检查";
            if(reply.cloudTiboLastSuccess>0&&now.ToUnixTimeMilliseconds()-reply.cloudTiboLastSuccess>300000)TiboSourceStatus="云端TIBO检查已延迟，不能视为实时监测";
            if(!enabled||!o.GameWatchEnabled||state.PendingGameId!=null&&reply.gameEventAck==state.PendingGameId||state.PendingGameId!=null&&NoticeTime.Parse(state.PendingGameDetectedAt)<now.AddMinutes(-20)){state.PendingGameId=null;state.PendingGameDetectedAt=null;Persist();}
            CloudStatus=reply.armed?"云端保护已开启 · 15秒心跳 / 60秒失联；微信可能延迟":"云端已确认暂停";
            if(o.ClawBotEnabled)CloudStatus+=" · "+clawInfo;
            if(reply.lastNoticeStatus=="budget")CloudStatus+=" · 已达云端通知保护上限";
            else if(reply.lastNoticeStatus=="queued")CloudStatus+=" · 云端通知排队中";
            else if(reply.lastNoticeStatus=="accepted")CloudStatus+=" · 最近云通知已受理，送达待确认";
            else if(reply.lastNoticeStatus=="failed"||reply.lastNoticeStatus=="unknown")CloudStatus+=" · 最近云通知失败或结果未知";
            if(o.CloudTiboEnabled)CloudStatus+="\n"+(CloudTiboManaged?TiboSourceStatus:"云端TIBO尚未确认启用");
            if(o.CloudEmergencyVoiceEnabled)CloudStatus+="\n"+(CloudVoiceManaged?"紧急电话由云端发送；失联不拨号":"云端电话尚未确认就绪");
            if(o.CloudEmergencyVoiceEnabled&&reply.cloudVoiceLastStatus!=null&&reply.cloudVoiceLastStatus!="none")CloudStatus+="\n最近云端电话："+NoticeText.Status(reply.cloudVoiceLastStatus)+"（不代表手机已响铃）";
        }
        public void Dispose(){disposed=true;cancellation.Cancel();cloud.Dispose();}
    }
}


