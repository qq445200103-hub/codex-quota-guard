using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CodexRateMonitorNative {
    internal sealed class PushPlusNotificationTransport : INotificationTransport {
        private readonly HttpClient http; public bool IsSimulation {get{return false;}}
        public PushPlusNotificationTransport():this(new HttpClientHandler{AllowAutoRedirect=false}){}
        internal PushPlusNotificationTransport(HttpMessageHandler handler){ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;http=new HttpClient(handler);http.Timeout=TimeSpan.FromSeconds(15);http.MaxResponseContentBufferSize=32768;}
        public async Task<NoticeResult> SendAsync(NoticeMessage message,string token,CancellationToken cancel){
            if(!NoticeSecrets.ValidToken(token)||message==null||(message.Channel!="wechat"&&message.Channel!="voice"))return NoticeResult.Fail("config",false);
            try{
                var body=new Dictionary<string,object>{{"token",token},{"title",message.Title},{"content",message.Content},{"template","txt"},{"channel",message.Channel},{"timestamp",message.Deadline}};
                using(var json=new StringContent(LocalStore.Json.Serialize(body),Encoding.UTF8,"application/json"))
                using(var response=await http.PostAsync("https://www.pushplus.plus/send",json,cancel).ConfigureAwait(false)){
                    if((int)response.StatusCode==429)return NoticeResult.Fail("rate",true);
                    // A 5xx could follow upstream acceptance. Treat it as unknown, never blindly retry.
                    if((int)response.StatusCode>=500)return new NoticeResult{Status="unknown",Error="http"};
                    if(!response.IsSuccessStatusCode)return NoticeResult.Fail("http",false);
                    string raw=await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if(raw.Length>32768)return new NoticeResult{Status="unknown",Error="protocol"};
                    var obj=LocalStore.Json.DeserializeObject(raw) as Dictionary<string,object>;int code;
                    if(obj==null||!obj.ContainsKey("code")||!int.TryParse(Convert.ToString(obj["code"]),out code))return new NoticeResult{Status="unknown",Error="protocol"};
                    if(code==200){string receipt=obj.ContainsKey("data")?obj["data"] as string:null;return new NoticeResult{Status="accepted",Receipt=receipt!=null&&!receipt.Contains(token)&&Regex.IsMatch(receipt,@"^[A-Za-z0-9_-]{8,80}$")?receipt:null};}
                    if(code==500)return NoticeResult.Fail("http",true);
                    if(code==900)return NoticeResult.Fail("quota",false);
                    if(code==888)return NoticeResult.Fail("points",false);
                    if(code==905)return NoticeResult.Fail("identity",false);
                    if(code==903)return NoticeResult.Fail("token",false);
                    if(code==401||code==403)return NoticeResult.Fail("permission",false);
                    return NoticeResult.Fail("service",false);
                }
            }catch{return new NoticeResult{Status="unknown",Error="network"};}
        }
        public void Dispose(){http.Dispose();}
    }
    internal sealed class MockNotificationTransport : INotificationTransport {
        public bool IsSimulation {get{return true;}} public readonly List<NoticeMessage> Messages=new List<NoticeMessage>();
        public Task<NoticeResult> SendAsync(NoticeMessage m,string token,CancellationToken cancel){Messages.Add(m);return Task.FromResult(new NoticeResult{Status="simulated"});}
        public void Dispose(){}
    }
}
