using System;
using System.IO;
using System.Text;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace CodexRateMonitorNative {
    internal static class PrivateState {
        private static readonly byte[] entropy=Encoding.UTF8.GetBytes("CodexQuotaGuard/commerce-v1");
        internal static T Load<T>(string path) where T:class {try {if(!File.Exists(path)||new FileInfo(path).Length>32768)return null;
            return new JavaScriptSerializer().Deserialize<T>(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path),entropy,DataProtectionScope.CurrentUser)));}catch{return null;}}
        internal static void Save<T>(string path,T value) {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            byte[] data=ProtectedData.Protect(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(value)),entropy,DataProtectionScope.CurrentUser);
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{File.WriteAllBytes(temp,data);if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);}finally{if(File.Exists(temp))File.Delete(temp);}
        }
        internal static string Secret(){byte[] bytes=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);return BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant();}
    }
    internal sealed class PurchaseState {public string recoveryKey {get;set;} public string orderId {get;set;} }
    internal sealed class PurchaseReply {public string orderId {get;set;} public string status {get;set;} public string payUrl {get;set;} public string code {get;set;} public string error {get;set;} public bool verificationDelayed {get;set;} }
    internal static class CommerceHttp {
        internal static async Task<T> Post<T>(string route,object body) where T:class {
            try {Uri root;if(!Uri.TryCreate(ActivationTrust.ServiceUrl,UriKind.Absolute,out root)||root.Scheme!="https")return null;
                ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
                using(var handler=new HttpClientHandler{AllowAutoRedirect=false})using(var http=new HttpClient(handler)){http.Timeout=TimeSpan.FromSeconds(12);http.MaxResponseContentBufferSize=32768;
                    using(var content=new StringContent(new JavaScriptSerializer().Serialize(body),Encoding.UTF8,"application/json"))
                    using(var response=await http.PostAsync(new Uri(root,route),content).ConfigureAwait(false)){
                        string text=await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        if(text.Length>32768)return null;
                        if(!response.IsSuccessStatusCode){if(typeof(T)==typeof(PurchaseReply))return new PurchaseReply{error=response.StatusCode==HttpStatusCode.ServiceUnavailable?"sales_closed":"request_failed"} as T;return null;}
                        return new JavaScriptSerializer().Deserialize<T>(text);
                    }
                }
            }catch{return null;}
        }
        internal static bool SafePayUrl(string value){Uri url;return Uri.TryCreate(value,UriKind.Absolute,out url)&&url.Scheme=="https"&&url.Host=="openapi.alipay.com"&&url.Port==443&&url.AbsolutePath=="/gateway.do"&&string.IsNullOrEmpty(url.UserInfo);}
    }
}
