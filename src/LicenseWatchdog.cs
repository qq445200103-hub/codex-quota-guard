using System;
using System.IO;
using System.Text;
using System.Globalization;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace CodexRateMonitorNative {
    internal sealed class LicenseStatusPayload {
        public string kind {get;set;} public string productId {get;set;} public string licenseId {get;set;}
        public string deviceHash {get;set;} public int generation {get;set;} public string nonce {get;set;}
        public string status {get;set;} public string reason {get;set;} public string issuedAt {get;set;}
    }
    internal sealed class LicenseCheckState {
        public string licenseId {get;set;} public int generation {get;set;}
        public DateTimeOffset? lastSuccess {get;set;} public DateTimeOffset? lastAttempt {get;set;}
        public SignedLicense revocation {get;set;}
    }
    internal static class LicenseCheckPolicy {
        internal static DateTimeOffset Next(DateTimeOffset anchor,DateTimeOffset? success) {
            if(!success.HasValue)return anchor;
            foreach(int hours in new[]{2,24,72})if(success.Value<anchor.AddHours(hours))return anchor.AddHours(hours);
            return anchor.AddHours((Math.Floor((success.Value-anchor).TotalHours/72)+1)*72);
        }
        internal static LicenseStatusPayload Verify(SignedLicense receipt,LicensePayload license,string publicKey,string nonce,DateTimeOffset now) {
            try{if(receipt==null||receipt.payload==null||receipt.payload.Length>8192||receipt.signature==null||receipt.signature.Length!=88)return null;
                byte[] bytes=Convert.FromBase64String(receipt.payload),sig=Convert.FromBase64String(receipt.signature),key=Convert.FromBase64String(publicKey);
                if(sig.Length!=64||key.Length!=32)return null;
                var signer=new Ed25519Signer();signer.Init(false,new Ed25519PublicKeyParameters(key,0));signer.BlockUpdate(bytes,0,bytes.Length);if(!signer.VerifySignature(sig))return null;
                var p=new JavaScriptSerializer().Deserialize<LicenseStatusPayload>(new UTF8Encoding(false,true).GetString(bytes));DateTimeOffset issued;
                if(p==null||p.kind!="quota-license-status"||p.productId!=LicenseVerifier.Product||p.licenseId!=license.licenseId||p.deviceHash!=license.deviceHash||p.generation!=license.generation||!DateTimeOffset.TryParse(p.issuedAt,out issued))return null;
                if(nonce!=null&&(p.nonce!=nonce||Math.Abs((now-issued).TotalMinutes)>10))return null;
                if(p.status!="active"&&!(p.status=="revoked"&&(p.reason=="refund"||p.reason=="manual")))return null;
                return p;
            }catch{return null;}
        }
        internal static LicensePayload Payload(SignedLicense license){return new JavaScriptSerializer().Deserialize<LicensePayload>(Encoding.UTF8.GetString(Convert.FromBase64String(license.payload)));}
        internal static bool CachedRevoked(SignedLicense license,string key,string path) {
            try{var p=Payload(license);var cache=PrivateState.Load<LicenseCheckState>(path);var result=cache==null?null:Verify(cache.revocation,p,key,null,DateTimeOffset.UtcNow);return result!=null&&result.status=="revoked";}catch{return false;}
        }
    }
    internal sealed class LicenseWatchdog : IDisposable {
        internal static string StatePath {get{return Path.Combine(LocalStore.Root,"license-check.bin");}}
        private readonly Timer timer=new Timer{Interval=1000};private readonly Action revoked;private bool busy,disposed;
        internal LicenseWatchdog(Action onRevoked){revoked=onRevoked;timer.Tick+=async delegate{timer.Interval=60000;if(busy||disposed)return;busy=true;try{if(await CheckOnce()&&!disposed){timer.Stop();revoked();}}finally{busy=false;}};timer.Start();}
        internal static async Task<bool> CheckOnce() {
            try {
                var license=new LicenseStore(Path.Combine(LocalStore.Root,"license.bin")).Load();string device=DeviceIdentity.Get();
                if(!LicenseVerifier.Verify(license,device,ActivationTrust.PublicKey))return false;
                var payload=LicenseCheckPolicy.Payload(license);
                if(LicenseCheckPolicy.CachedRevoked(license,ActivationTrust.PublicKey,StatePath))return true;
                var state=PrivateState.Load<LicenseCheckState>(StatePath);
                if(state==null||state.licenseId!=payload.licenseId||state.generation!=payload.generation)state=new LicenseCheckState{licenseId=payload.licenseId,generation=payload.generation};
                DateTimeOffset anchor;if(!DateTimeOffset.TryParse(payload.activatedAt??payload.issuedAt,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out anchor))return false;
                var now=DateTimeOffset.UtcNow;
                if(now<LicenseCheckPolicy.Next(anchor,state.lastSuccess)||(state.lastAttempt.HasValue&&now-state.lastAttempt.Value<TimeSpan.FromMinutes(15)))return false;
                state.lastAttempt=now;PrivateState.Save(StatePath,state);
                string nonce=PrivateState.Secret();var reply=await CommerceHttp.Post<SignedLicense>("license/status",new {license=license,nonce=nonce}).ConfigureAwait(false);
                var verified=LicenseCheckPolicy.Verify(reply,payload,ActivationTrust.PublicKey,nonce,DateTimeOffset.UtcNow);
                if(verified==null)return false;
                state.lastSuccess=DateTimeOffset.UtcNow;if(verified.status=="revoked")state.revocation=reply;
                try{PrivateState.Save(StatePath,state);}catch{}return verified.status=="revoked";
            }catch{return false;}
        }
        public void Dispose(){disposed=true;timer.Stop();timer.Dispose();}
    }
}
