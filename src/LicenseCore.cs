using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Management;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Globalization;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace CodexRateMonitorNative {
    internal sealed class SignedLicense { public string payload {get;set;} public string signature {get;set;} }
    internal sealed class LicensePayload {
        public string productId {get;set;} public string licenseId {get;set;} public string deviceHash {get;set;}
        public string issuedAt {get;set;} public string activatedAt {get;set;} public string type {get;set;} public int generation {get;set;}
    }
    internal static class LicenseVerifier {
        public const string Product = "codex-quota-guard";
        public static bool Verify(SignedLicense license,string deviceHash,string publicKey) {
            try {
                if(license==null || license.payload==null || license.payload.Length>8192 || license.signature==null || license.signature.Length!=88 || deviceHash==null || deviceHash.Length!=64) return false;
                byte[] bytes=Convert.FromBase64String(license.payload),sig=Convert.FromBase64String(license.signature),key=Convert.FromBase64String(publicKey);
                if(key.Length!=32 || sig.Length!=64) return false;
                var verifier=new Ed25519Signer();verifier.Init(false,new Ed25519PublicKeyParameters(key,0));verifier.BlockUpdate(bytes,0,bytes.Length);
                if(!verifier.VerifySignature(sig)) return false;
                var data=new JavaScriptSerializer().Deserialize<LicensePayload>(new UTF8Encoding(false,true).GetString(bytes));
                Guid id;DateTimeOffset time;
                return data!=null && data.productId==Product && (data.type=="perpetual"||data.type=="perpetual-refund-aware-v1") && data.deviceHash==deviceHash && Guid.TryParse(data.licenseId,out id) && data.generation>=1 &&
                    DateTimeOffset.TryParse(data.issuedAt,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out time);
                // Cryptographic verification stays offline. LicenseWatchdog separately validates explicit signed revocations.
            } catch { return false; }
        }
    }
    internal static class DeviceIdentity {
        public static string Derive(string machineGuid,string systemUuid) {
            Guid machine,hardware;
            if(!Guid.TryParse(machineGuid,out machine) || machine==Guid.Empty || !Guid.TryParse(systemUuid,out hardware) || hardware==Guid.Empty || hardware.ToString("N")==new string('f',32)) throw new InvalidOperationException("device-unavailable");
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(LicenseVerifier.Product+"|device-v1|"+machine.ToString("N")+"|"+hardware.ToString("N")))).Replace("-","").ToLowerInvariant();
        }
        public static string Get() {
            string machine;
            using(var baseKey=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64))
            using(var key=baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))machine=key==null?null:Convert.ToString(key.GetValue("MachineGuid"));
            var options=new EnumerationOptions {Timeout=TimeSpan.FromSeconds(5)};
            using(var search=new ManagementObjectSearcher("root\\CIMV2","SELECT UUID FROM Win32_ComputerSystemProduct",options))
            using(var values=search.Get())foreach(ManagementObject item in values)using(item)return Derive(machine,Convert.ToString(item["UUID"]));
            throw new InvalidOperationException("device-unavailable");
        }
    }
    internal sealed class LicenseStore {
        private readonly string path;
        private static readonly byte[] entropy=Encoding.UTF8.GetBytes("CodexQuotaGuard/license-v1");
        public LicenseStore(string file){path=file;}
        public SignedLicense Load(){try{if(!File.Exists(path)||new FileInfo(path).Length>16384)return null;return new JavaScriptSerializer().Deserialize<SignedLicense>(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path),entropy,DataProtectionScope.CurrentUser)));}catch{return null;}}
        public void Save(SignedLicense license) {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            byte[] bytes=ProtectedData.Protect(Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(license)),entropy,DataProtectionScope.CurrentUser);
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{File.WriteAllBytes(temp,bytes);if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);}finally{if(File.Exists(temp))File.Delete(temp);}
        }
    }
    internal sealed class ActivationResult { public string Status; public SignedLicense License; }
    internal static class ActivationClient {
        public static ActivationResult Interpret(HttpStatusCode status,string body,string device,string key) {
            if(status!=HttpStatusCode.OK) {
                string error=null;try{var d=new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string,object>>(body);if(d.ContainsKey("error"))error=Convert.ToString(d["error"]);}catch{}
                return new ActivationResult {Status=status==HttpStatusCode.Conflict && error=="other_device" ? "other_device" : status==(HttpStatusCode)429?"rate_limited": (status==HttpStatusCode.BadRequest || status==HttpStatusCode.Forbidden)?"invalid_code":"server_error"};
            }
            try{if(body.Length>16384)return new ActivationResult{Status="server_error"};var license=new JavaScriptSerializer().Deserialize<SignedLicense>(body);return LicenseVerifier.Verify(license,device,key)?new ActivationResult{Status="success",License=license}:new ActivationResult{Status="server_error"};}catch{return new ActivationResult{Status="server_error"};}
        }
        public static async Task<ActivationResult> Activate(string code,string device) {
            Uri address;
            if(string.IsNullOrEmpty(ActivationTrust.PublicKey)||!Uri.TryCreate(ActivationTrust.ServiceUrl,UriKind.Absolute,out address)||address.Scheme!="https")return new ActivationResult{Status="unconfigured"};
            try {
                ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
                using(var handler=new HttpClientHandler{AllowAutoRedirect=false})using(var http=new HttpClient(handler)){http.Timeout=TimeSpan.FromSeconds(20);http.MaxResponseContentBufferSize=32768;
                    using(var content=new StringContent(new JavaScriptSerializer().Serialize(new {code=code,deviceHash=device}),Encoding.UTF8,"application/json"))
                    return await Exchange(device,ActivationTrust.PublicKey,()=>http.PostAsync(new Uri(address,"activate"),content));
                }
            }catch{return new ActivationResult{Status="network_error"};}
        }
        internal static async Task<ActivationResult> Exchange(string device,string key,Func<Task<HttpResponseMessage>> send) {
            try{using(var response=await send())return Interpret(response.StatusCode,await response.Content.ReadAsStringAsync(),device,key);}catch{return new ActivationResult{Status="network_error"};}
        }
    }
}
