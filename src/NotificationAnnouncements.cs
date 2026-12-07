using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace CodexRateMonitorNative {
    internal static class ExistingTiboNoticeAdapter {
        internal static List<GuardNotice> Convert(TiboSnapshot snapshot,DateTimeOffset now){
            var output=new List<GuardNotice>();if(snapshot==null||snapshot.Stale||snapshot.Conflict||DataFreshness.TiboDelayed(snapshot,now))return output;
            foreach(var source in snapshot.Events){
                string original=NoticeTime.Official(source.OriginalUrl);if(original==""||source.Time>now.AddMinutes(1))continue;
                NoticeKind kind;
                if(source.Kind=="banked"&&(source.Type==TiboEventType.BankedResetAnnounced||source.Type==TiboEventType.BankedResetAvailable||source.Type==TiboEventType.Scheduled))kind=NoticeKind.BankedAnnounced;
                else if(source.Kind=="global"&&source.Type==TiboEventType.GlobalResetCompleted)kind=NoticeKind.GlobalCompleted;
                else if(source.Kind=="global"&&(source.Type==TiboEventType.GlobalResetAnnounced||source.Type==TiboEventType.Scheduled))kind=NoticeKind.GlobalAnnounced;
                else continue;
                DateTimeOffset expiry=source.Time.AddHours(6);var scheduled=NoticeTime.Parse(source.ScheduledAt);if(scheduled>now)expiry=scheduled.AddMinutes(5);
                var estimate=NoticeTime.Parse(source.TrackerDeadlineAt);
                if(!source.ExplicitTime&&estimate>source.Time&&estimate-source.Time<=TimeSpan.FromHours(48))expiry=estimate.AddHours(2);
                if(expiry<=now)continue;
                string summary=NoticeDetails.SafeSummary(source.Text);
                if(!source.ExplicitTime&&estimate>source.Time)summary=NoticeDetails.SafeSummary(summary+"\n整理站收录为重置预告；原文未给出精确执行时刻，来源推算不作官方时间。套餐范围及本账户是否适用尚未核实。");
                output.Add(new GuardNotice{Id="tibo/"+NoticeTime.Hash(original+"/"+kind),Kind=kind,Summary=summary,PublishedAt=NoticeTime.Iso(source.Time),DetectedAt=NoticeTime.Iso(now),ScheduledAt=source.ExplicitTime?source.ScheduledAt:null,ExpiresAt=NoticeTime.Iso(expiry),OfficialUrl=original,Evidence=NoticeEvidence.ThirdParty,Sources=new List<string>{GuardDiagnostics.SourceName(source.Source)}});
            }
            return output;
        }
    }
    internal sealed class AnnouncementEnvelope {public string KeyId {get;set;}public string Payload {get;set;}public string Signature {get;set;}}
    internal sealed class AnnouncementBatch {
        public int SchemaVersion {get;set;}public string Purpose {get;set;}public string Publisher {get;set;}public string KeyId {get;set;}
        public long Sequence {get;set;}public string IssuedAt {get;set;}public string ExpiresAt {get;set;}public List<GuardNotice> Events {get;set;}
    }
    internal sealed class AnnouncementTrust {
        public bool Enabled {get;set;}public string Endpoint {get;set;}public string Publisher {get;set;}
        public readonly Dictionary<string,string> PublicKeys=new Dictionary<string,string>();
        public readonly HashSet<string> AllowedHosts=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal bool Configured(){Uri u;return Enabled&&!string.IsNullOrEmpty(Publisher)&&PublicKeys.Count>0&&Uri.TryCreate(Endpoint,UriKind.Absolute,out u)&&u.Scheme=="https"&&u.IsDefaultPort&&string.IsNullOrEmpty(u.UserInfo)&&string.IsNullOrEmpty(u.Fragment)&&AllowedHosts.Contains(u.Host);}
    }
    internal interface IAnnouncementSource { bool Enabled {get;} Task<string> FetchAsync(CancellationToken cancel); }
    internal sealed class HttpsAnnouncementSource : IAnnouncementSource,IDisposable {
        private readonly AnnouncementTrust trust;private readonly HttpClient http;
        public bool Enabled {get{return trust.Configured();}}
        public HttpsAnnouncementSource(AnnouncementTrust t){trust=t;http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false});http.Timeout=TimeSpan.FromSeconds(12);http.MaxResponseContentBufferSize=131072;}
        public async Task<string> FetchAsync(CancellationToken cancel){if(!Enabled)return null;try{using(var r=await http.GetAsync(trust.Endpoint,cancel).ConfigureAwait(false)){if(!r.IsSuccessStatusCode)return null;string body=await r.Content.ReadAsStringAsync().ConfigureAwait(false);return body.Length<=131072?body:null;}}catch{return null;}}
        public void Dispose(){http.Dispose();}
    }
    internal sealed class AnnouncementReceiver {
        private readonly AnnouncementTrust trust;private readonly NotificationEngine engine;
        public AnnouncementReceiver(AnnouncementTrust t,NotificationEngine e){trust=t;engine=e;}
        internal bool Receive(string json,DateTimeOffset now){
            if(!trust.Configured()||string.IsNullOrEmpty(json)||json.Length>131072)return false;
            try{
                var envelope=LocalStore.Json.Deserialize<AnnouncementEnvelope>(json);string publicKey;
                if(envelope==null||envelope.KeyId==null||!trust.PublicKeys.TryGetValue(envelope.KeyId,out publicKey)||envelope.Payload==null||envelope.Payload.Length>110000||envelope.Signature==null||envelope.Signature.Length!=88)return false;
                byte[] bytes=System.Convert.FromBase64String(envelope.Payload),key=System.Convert.FromBase64String(publicKey),signature=System.Convert.FromBase64String(envelope.Signature);
                if(key.Length!=32||signature.Length!=64)return false;var signer=new Ed25519Signer();signer.Init(false,new Ed25519PublicKeyParameters(key,0));signer.BlockUpdate(bytes,0,bytes.Length);if(!signer.VerifySignature(signature))return false;
                var batch=LocalStore.Json.Deserialize<AnnouncementBatch>(new UTF8Encoding(false,true).GetString(bytes));
                if(batch==null||batch.SchemaVersion!=1||batch.Purpose!="codex-quota-guard/announcement-v1"||batch.Publisher!=trust.Publisher||batch.KeyId!=envelope.KeyId||batch.Sequence<=0||batch.Events==null||batch.Events.Count>40)return false;
                var issued=NoticeTime.Parse(batch.IssuedAt);var expiry=NoticeTime.Parse(batch.ExpiresAt);
                if(issued<now.AddMinutes(-15)||issued>now.AddMinutes(5)||expiry<=now||expiry<=issued||expiry-issued>TimeSpan.FromHours(1))return false;
                foreach(var e in batch.Events){
                    // A pinned publisher must explicitly attest facts; a valid signature alone is insufficient.
                    if(e!=null&&e.Kind==NoticeKind.GlobalAnnounced&&e.AddedCredits.HasValue)return false;
                    if(e==null||e.SchemaVersion!=1||e.Provider!="codex"||e.Product!="codex-quota-guard"||e.Evidence!=NoticeEvidence.VerifiedOfficial||NoticeTime.Official(e.OfficialUrl)==""||!(e.Kind==NoticeKind.GlobalAnnounced||e.Kind==NoticeKind.GlobalCompleted||e.Kind==NoticeKind.BankedAnnounced)||NoticeTime.Parse(e.PublishedAt)==DateTimeOffset.MinValue||NoticeTime.Parse(e.PublishedAt)>now.AddMinutes(1)||NoticeTime.Parse(e.ExpiresAt)<=now||NoticeTime.Parse(e.ExpiresAt)>expiry||string.IsNullOrEmpty(e.Id)||e.Id.Length>160)return false;
                    e.Id="tibo/"+NoticeTime.Hash(NoticeTime.Official(e.OfficialUrl)+"/"+e.Kind);e.OfficialUrl=NoticeTime.Official(e.OfficialUrl);e.DetectedAt=NoticeTime.Iso(now);e.Sources=new List<string>{"可信云公告"};e.ProviderPlan=e.ProviderPlan=="all"?"all":"unknown";e.Remaining=null;e.AddedCredits=null;
                }
                return engine.CommitAnnouncements(batch.Publisher,batch.Sequence,batch.Events);
            }catch{return false;}
        }
    }
    internal sealed class LocalMockAnnouncementSource : IAnnouncementSource {
        public bool Enabled {get{return true;}}
        public Task<string> FetchAsync(CancellationToken cancel){cancel.ThrowIfCancellationRequested();return Task.FromResult(LocalStore.Json.Serialize(Preview(DateTimeOffset.UtcNow)));}
        internal static GuardNotice ReadSimulation(string json,DateTimeOffset now){
            try{if(string.IsNullOrEmpty(json)||json.Length>8192)return null;var e=LocalStore.Json.Deserialize<GuardNotice>(json);
                if(e==null||e.SchemaVersion!=1||e.Product!="codex-quota-guard"||e.Provider!="codex"||e.Evidence!=NoticeEvidence.Simulation||e.Kind!=NoticeKind.GlobalAnnounced||e.Id==null||!e.Id.StartsWith("mock/",StringComparison.Ordinal)||e.Id.Length>100||!string.IsNullOrEmpty(e.OfficialUrl)||NoticeTime.Parse(e.DetectedAt)<now.AddMinutes(-1)||NoticeTime.Parse(e.DetectedAt)>now.AddMinutes(1)||NoticeTime.Parse(e.ExpiresAt)<=now||NoticeTime.Parse(e.ExpiresAt)>now.AddMinutes(15)||NoticeTime.Parse(e.ScheduledAt)<=now)return null;
                e.Sources=new List<string>{"模拟源"};return e;
            }catch{return null;}
        }
        internal static GuardNotice Preview(DateTimeOffset now){return new GuardNotice{Id="mock/"+Guid.NewGuid().ToString("N"),Kind=NoticeKind.GlobalAnnounced,PublishedAt=NoticeTime.Iso(now),DetectedAt=NoticeTime.Iso(now),ScheduledAt=NoticeTime.Iso(now.AddMinutes(30)),ExpiresAt=NoticeTime.Iso(now.AddMinutes(10)),ProviderPlan="all",Evidence=NoticeEvidence.Simulation,Sources=new List<string>{"模拟源"}};}
    }
}
