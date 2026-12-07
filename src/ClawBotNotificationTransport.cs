using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CodexRateMonitorNative {
    // The Windows client holds only its existing device credential. Weixin bot credentials stay in the cloud.
    internal sealed class ClawBotNotificationTransport:INotificationTransport {
        internal const string Endpoint="https://example.com/quota-guard/watch/notice";
        private readonly string credentialPath;private readonly HttpClient http;
        public bool IsSimulation{get{return false;}}
        internal ClawBotNotificationTransport(string directory):this(directory,new HttpClientHandler{AllowAutoRedirect=false}){}
        internal ClawBotNotificationTransport(string directory,HttpMessageHandler handler){credentialPath=Path.Combine(directory,"watch-cloud.bin");ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;http=new HttpClient(handler);http.Timeout=TimeSpan.FromSeconds(12);http.MaxResponseContentBufferSize=4096;}
        internal NotificationSecret Credentials(){var c=PrivateState.Load<CloudWatchCredential>(credentialPath);return CloudWatchHttp.Valid(c)?new NotificationSecret{Token=c.Secret,RecipientId="clawbot/"+c.Id}:null;}
        public async Task<NoticeResult> SendAsync(NoticeMessage message,string token,CancellationToken cancel){
            var credential=PrivateState.Load<CloudWatchCredential>(credentialPath);
            if(!CloudWatchHttp.Valid(credential)||message==null||message.Channel!="clawbot"||credential.Secret!=token||string.IsNullOrEmpty(message.Id))return NoticeResult.Fail("clawbot",false);
            try{using(var request=new HttpRequestMessage(HttpMethod.Post,Endpoint)){
                request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",credential.Id+"."+credential.Secret);
                request.Headers.ExpectContinue=false;
                var body=new {schemaVersion=1,id=message.Id,sentAt=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),expiresAt=Math.Min(message.Deadline,DateTimeOffset.UtcNow.AddMinutes(20).ToUnixTimeMilliseconds()),title=message.Title,content=message.Content};
                request.Content=new StringContent(LocalStore.Json.Serialize(body),Encoding.UTF8,"application/json");
                using(var response=await http.SendAsync(request,cancel).ConfigureAwait(false)){
                    if(response.StatusCode==HttpStatusCode.Conflict){
                        string rawFailure=await response.Content.ReadAsStringAsync().ConfigureAwait(false);if(rawFailure.Length>4096)return NoticeResult.Fail("clawbot",false);
                        try{var failure=LocalStore.Json.Deserialize<CloudWatchReply>(rawFailure);string state=failure==null?"unavailable":NoticeText.ClawStateCode(false,failure.clawbotStatus);
                            if(failure!=null&&!failure.ok&&failure.error=="clawbot"&&state!="unavailable")return NoticeResult.Fail("claw_"+state,false);
                        }catch{}
                        return NoticeResult.Fail("clawbot",false);
                    }
                    if(response.StatusCode==HttpStatusCode.NotFound)return NoticeResult.Fail("clawbot",false);
                    if(response.StatusCode==HttpStatusCode.Unauthorized||response.StatusCode==HttpStatusCode.Forbidden)return NoticeResult.Fail("permission",false);
                    if((int)response.StatusCode==429)return NoticeResult.Fail("rate",true);
                    if(!response.IsSuccessStatusCode)return new NoticeResult{Status="unknown",Error="http"};
                    string raw=await response.Content.ReadAsStringAsync().ConfigureAwait(false);if(raw.Length>4096)return new NoticeResult{Status="unknown",Error="protocol"};
                    var result=LocalStore.Json.DeserializeObject(raw) as Dictionary<string,object>;
                    if(result==null||!result.ContainsKey("ok")||!(result["ok"] is bool)||!(bool)result["ok"])return new NoticeResult{Status="unknown",Error="protocol"};
                    return new NoticeResult{Status="accepted"};
                }
            }}catch{return new NoticeResult{Status="unknown",Error="network"};}
        }
        public void Dispose(){http.Dispose();}
    }
    internal sealed class NoticeChannelTransport:INotificationTransport {
        private readonly INotificationTransport push,claw;public bool IsSimulation{get{return false;}}
        internal NoticeChannelTransport(INotificationTransport pushplus,INotificationTransport clawbot){push=pushplus;claw=clawbot;}
        public Task<NoticeResult> SendAsync(NoticeMessage message,string token,CancellationToken cancel){return message.Channel=="clawbot"?claw.SendAsync(message,token,cancel):push.SendAsync(message,token,cancel);}
        public void Dispose(){push.Dispose();claw.Dispose();}
    }
}
