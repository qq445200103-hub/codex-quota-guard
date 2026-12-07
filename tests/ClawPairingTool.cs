using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using CodexRateMonitorNative;

// Author-only setup helper. Excluded from both public packages.
internal static class ClawPairingTool {
    public static int Main(string[] args){
        try{
            bool start=Array.IndexOf(args,"--begin")>=0;
            if(start&&Array.IndexOf(args,"--acknowledge-migration")<0)throw new InvalidOperationException("扫码可能替换旧本地ClawBot连接，云端当前仅做通知转发；需要明确确认迁移。");
            var credential=PrivateState.Load<CloudWatchCredential>(Path.Combine(LocalStore.Root,"notifications","watch-cloud.bin"));
            if(!CloudWatchHttp.Valid(credential))throw new InvalidOperationException("本机尚未配对云端监控服务。");
            ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
            using(var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}))using(var request=new HttpRequestMessage(HttpMethod.Post,"https://example.com/quota-guard/watch/clawbot/"+(start?"login":"status"))){
                http.Timeout=TimeSpan.FromSeconds(12);http.MaxResponseContentBufferSize=16384;
                request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",credential.Id+"."+credential.Secret);
                request.Content=new StringContent(LocalStore.Json.Serialize(new{acknowledgeMigration=start,replaceExisting=Array.IndexOf(args,"--replace-existing")>=0}),Encoding.UTF8,"application/json");
                using(var response=http.SendAsync(request).GetAwaiter().GetResult()){
                    string raw=response.Content.ReadAsStringAsync().GetAwaiter().GetResult();if(raw.Length>16384)throw new InvalidOperationException("连接响应异常。");
                    var value=LocalStore.Json.DeserializeObject(raw) as Dictionary<string,object>;if(value==null)throw new InvalidOperationException("云端连接接口不可用。");
                    var safe=new Dictionary<string,object>();foreach(string field in new[]{"ok","status","configured","qrContent","expiresAt"})if(value.ContainsKey(field))safe[field]=value[field];
                    string path=Path.GetFullPath("work/clawbot-pairing-status.json");Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllText(path,LocalStore.Json.Serialize(safe),new UTF8Encoding(false));
                    var known=new HashSet<string>{"ready","wait","scaned","expired","needs_message","session_expired","storage","network","protocol","already_bound","not_connected","not_configured","need_verifycode","verify_code_blocked","scaned_but_redirect","binded_redirect"};string status=safe.ContainsKey("status")?Convert.ToString(safe["status"]):"unknown";
                    Console.WriteLine("CLAW_STATUS "+(known.Contains(status)?status:"unknown"));Console.WriteLine("QR与连接状态已保存至作者私有work目录；没有输出微信Token或设备凭据。");
                    return response.IsSuccessStatusCode?0:2;
                }
            }
        }catch{Console.WriteLine("云端连接未完成，请核对本机配对与迁移确认；没有输出凭据或服务端原始错误。");return 1;}
    }
}
