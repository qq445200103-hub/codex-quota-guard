using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CodexRateMonitorNative {
    internal sealed class NotificationEngine : IDisposable {
        private readonly object sync=new object();private readonly SemaphoreSlim sender=new SemaphoreSlim(1,1);
        private readonly INoticePersistence persistence;private readonly INotificationTransport transport;
        private readonly Func<NotificationOptions> options;private readonly Func<NotificationSecret> credentials;
        private readonly Func<string,NotificationSecret> channelCredentials;
        private readonly Func<DateTimeOffset> clock;private readonly INotificationEntitlements entitlements;
        private readonly CancellationTokenSource cancellation=new CancellationTokenSource();
        internal NoticeState State {get;private set;} internal bool StorageSafe {get;private set;} private bool disposed,loaded;
        private DateTimeOffset lastStorageRetry=DateTimeOffset.MinValue;
        internal NotificationEngine(INoticePersistence store,INotificationTransport channel,Func<NotificationOptions> settings,Func<NotificationSecret> secrets,Func<DateTimeOffset> utc,INotificationEntitlements rights,Func<string,NotificationSecret> perChannel=null){
            persistence=store;transport=channel;options=settings;credentials=secrets;channelCredentials=perChannel;clock=utc;entitlements=rights;StorageSafe=true;
            try{State=store.Load();loaded=true;foreach(var d in State.Deliveries.Where(d=>d.Status=="sending")){d.Status="unknown";d.Error="network";}Persist();}catch(Exception ex){State=new NoticeState();loaded=false;StorageSafe=false;DiagnosticLog.Write("notice-state-read-failed","type="+ex.GetType().Name);}
        }
        private NotificationSecret SecretFor(string channel){return channelCredentials==null?credentials():channelCredentials(channel);}
        private bool Persist(){if(!StorageSafe)return false;try{State.Deliveries.RemoveAll(d=>NoticeTime.Parse(d.UpdatedAt)<clock().AddDays(-30)&&d.Status!="queued");if(State.Deliveries.Count>1800||State.Seen.Count>9800)throw new InvalidOperationException();persistence.Save(State);return true;}catch(Exception ex){StorageSafe=false;lastStorageRetry=clock();DiagnosticLog.Write("notice-state-write-failed","type="+ex.GetType().Name);return false;}}
        internal bool RecoverStorage(){lock(sync){
            if(StorageSafe)return true;if(!loaded||disposed||clock()-lastStorageRetry<TimeSpan.FromSeconds(30))return false;
            lastStorageRetry=clock();
            try{foreach(var d in State.Deliveries.Where(x=>x.Status=="sending")){d.Status="unknown";d.Error="storage";}
                if(State.Deliveries.Count>1800||State.Seen.Count>9800)return false;
                persistence.Save(State);StorageSafe=true;DiagnosticLog.Write("notice-storage-recovered",null);return true;
            }catch{return false;}
        }}
        internal static bool VoiceEligible(GuardNotice e,DateTimeOffset now){return e!=null&&e.Provider=="codex"&&e.Kind==NoticeKind.GlobalAnnounced&&!e.AddedCredits.HasValue&&e.Evidence==NoticeEvidence.VerifiedOfficial&&NoticeTime.Official(e.OfficialUrl)!=""&&e.ProviderPlan=="all"&&NoticeTime.Parse(e.PublishedAt)!=DateTimeOffset.MinValue&&NoticeTime.Parse(e.PublishedAt)<=now&&NoticeTime.Parse(e.ScheduledAt)>now&&NoticeTime.Parse(e.ExpiresAt)>now;}
        internal static bool GameVoiceEligible(GuardNotice e,DateTimeOffset now){return e!=null&&e.Kind==NoticeKind.GameDisconnected&&e.Provider=="mhxy"&&e.Evidence==NoticeEvidence.LocalObservation&&e.Sources!=null&&e.Sources.Contains("梦幻西游提示框")&&NoticeTime.Parse(e.DetectedAt)>=now.AddMinutes(-5)&&NoticeTime.Parse(e.DetectedAt)<=now&&NoticeTime.Parse(e.ExpiresAt)>now;}
        private bool Enabled(GuardNotice e,string channel,NotificationOptions s){
            if(!entitlements.Allows(e.Provider,channel))return false;
            if(channel=="voice")return s.VoiceEnabled&&((s.VoiceGlobalResetEnabled&&(VoiceEligible(e,clock())||(transport.IsSimulation&&e.Evidence==NoticeEvidence.Simulation&&e.Kind==NoticeKind.GlobalAnnounced&&NoticeTime.Parse(e.ScheduledAt)>clock())))||(s.VoiceGameEnabled&&s.GameWatchEnabled&&GameVoiceEligible(e,clock())));
            return (channel=="clawbot"?s.ClawBotEnabled:s.WechatEnabled)&&(e.Kind!=NoticeKind.GameDisconnected||s.GameWatchEnabled)&&(e.Kind!=NoticeKind.FiveHourRefreshed||s.FiveHourEnabled)&&(e.Kind!=NoticeKind.WeeklyRecovered||s.WeeklyRecoveryEnabled)&&(e.Kind!=NoticeKind.CollectionRecovered||s.RecoveryEnabled);
        }
        internal bool Publish(GuardNotice e,bool baseline){lock(sync){return PublishLocked(e,baseline);}}
        internal bool PublishGameVoice(GuardNotice e){if(e==null||e.Kind!=NoticeKind.GameDisconnected)return false;lock(sync){return PublishLocked(e,false,true);}}
        internal void CancelPendingGameVoice(){lock(sync){bool changed=false;foreach(var d in State.Deliveries.Where(d=>d.Channel=="voice"&&d.Event.Kind==NoticeKind.GameDisconnected&&d.Status=="queued")){d.Status="cancelled";d.UpdatedAt=NoticeTime.Iso(clock());changed=true;}if(changed)Persist();}}
        private bool PublishLocked(GuardNotice e,bool baseline,bool voiceOnly=false){
            if(!StorageSafe||disposed||e==null||e.SchemaVersion!=1||string.IsNullOrEmpty(e.Id)||e.Id.Length>160||e.Product!="codex-quota-guard"||string.IsNullOrEmpty(e.Provider)||!Enum.IsDefined(typeof(NoticeKind),e.Kind)||!Enum.IsDefined(typeof(NoticeEvidence),e.Evidence))return false;
            if(e.Evidence==NoticeEvidence.Simulation&&!transport.IsSimulation)return false;
            var now=clock();if(NoticeTime.Parse(e.DetectedAt)==DateTimeOffset.MinValue||NoticeTime.Parse(e.DetectedAt)>now.AddMinutes(5)||NoticeTime.Parse(e.ExpiresAt)<=now)return false;
            e.OfficialUrl=NoticeTime.Official(e.OfficialUrl);e.Summary=NoticeDetails.SafeSummary(e.Summary);e.Sources=(e.Sources??new List<string>()).Where(s=>s=="Codex Resets"||s=="Codex Reset Radar"||s=="本机额度"||s=="本机通知记录"||s=="模拟源"||s=="可信云公告"||s=="梦幻西游提示框").Distinct().ToList();
            string seen=NoticeTime.Hash(e.Provider+"/"+e.Id+"/"+e.Kind+(e.Evidence==NoticeEvidence.VerifiedOfficial?"/verified":"/observed"));
            if(State.Seen.Contains(seen)){
                bool merged=false;foreach(var d in State.Deliveries.Where(d=>d.EventId==e.Id&&d.Event!=null))foreach(var source in e.Sources)if(!d.Event.Sources.Contains(source)){d.Event.Sources.Add(source);merged=true;}
                if(merged)Persist();
                return false;
            }
            State.Seen.Add(seen);var settings=options();
            if(!baseline){
                foreach(string c in new[]{"wechat","clawbot","voice"}){var secret=SecretFor(c);if(secret!=null&&NoticeSecrets.ValidToken(secret.Token)&&!string.IsNullOrEmpty(secret.RecipientId)&&(!voiceOnly||c=="voice")&&Enabled(e,c,settings))Enqueue(e,c,secret.RecipientId,false);}
            }
            return Persist();
        }
        private NoticeDelivery Enqueue(GuardNotice e,string channel,string recipient,bool test){
            e.QuotaSnapshot=NoticeDetails.Copy(State.LastQuotaSnapshot);
            var d=new NoticeDelivery{Key=NoticeTime.Hash(e.Id+"/"+e.Evidence+"/"+channel+"/"+recipient),EventId=e.Id,Channel=channel,RecipientId=recipient,Event=e,Status="queued",NextAt=NoticeTime.Iso(clock()),UpdatedAt=NoticeTime.Iso(clock()),Test=test,VoiceOrdinal=channel=="voice"?1:0,VoicePlanned=channel=="voice"&&!test&&options().TiboDoubleCallEnabled&&VoiceEligible(e,clock())?2:1};
            State.Deliveries.Add(d);return d;
        }
        internal NoticeDelivery[] Records(){lock(sync){return State.Deliveries.AsEnumerable().Reverse().Take(80).Select(d=>new NoticeDelivery{EventId=d.EventId,Channel=d.Channel,Status=d.Status,Error=d.Error,Receipt=d.Receipt,Attempts=d.Attempts,UpdatedAt=d.UpdatedAt,Event=d.Event,Test=d.Test,VoiceOrdinal=d.VoiceOrdinal,VoicePlanned=d.VoicePlanned}).ToArray();}}
        internal int CallsToday(){lock(sync){string day=NoticeTime.Beijing(clock()).ToString("yyyy-MM-dd");return State.VoiceAttempts.Count(v=>NoticeTime.Beijing(NoticeTime.Parse(v)).ToString("yyyy-MM-dd")==day);}}
        internal string[] RecentVoiceAttempts(){lock(sync){return State.VoiceAttempts.Where(x=>NoticeTime.Parse(x)>clock().AddHours(-24)).Take(100).ToArray();}}
        internal void MergeRemoteVoiceAttempts(IEnumerable<string> values){if(values==null)return;lock(sync){if(!StorageSafe)return;bool changed=false;foreach(string value in values.Take(40)){var at=NoticeTime.Parse(value);if(at>clock().AddHours(-24)&&at<=clock().AddMinutes(2)&&!State.VoiceAttempts.Any(x=>NoticeTime.Parse(x)==at)){State.VoiceAttempts.Add(value);changed=true;}}if(changed)Persist();}}
        internal NoticeQuotaSnapshot QuotaSnapshot(){lock(sync){return NoticeDetails.Copy(State.LastQuotaSnapshot);}}
        private void ReportVoiceLocked(NoticeDelivery d){
            if(d.Channel!="voice"||d.Test||!options().VoiceStatusWechatEnabled)return;
            var report=Local("voice-report/"+d.Key,NoticeKind.VoiceRequestUpdated,clock());report.Sources=new List<string>{"本机通知记录"};report.Summary=NoticeDetails.VoiceSummary(d);report.RelatedId=d.EventId;PublishLocked(report,false);
        }
        private bool Reserve(NoticeDelivery d,DateTimeOffset now,NotificationOptions s){
            State.SendAttempts.RemoveAll(v=>NoticeTime.Parse(v)<now.AddHours(-24));
            // A shared queue accounts for manual tests and both channels, below the free account limit.
            if(State.SendAttempts.Any(v=>NoticeTime.Parse(v)>now.AddMinutes(1))||State.SendAttempts.Count>=180){d.Status="failed";d.Error="quota";d.UpdatedAt=NoticeTime.Iso(now);Persist();return false;}
            if(State.SendAttempts.Count(v=>NoticeTime.Parse(v)>now.AddMinutes(-1))>=4){d.NextAt=NoticeTime.Iso(now.AddSeconds(65));Persist();return false;}
            if(d.Channel=="voice"){
                State.VoiceAttempts.RemoveAll(v=>NoticeTime.Parse(v)<now.AddDays(-30));
                var dates=State.VoiceAttempts.Select(NoticeTime.Parse).ToArray();
                bool clockRollback=dates.Any(t=>t>now.AddMinutes(1));
                string day=NoticeTime.Beijing(now).ToString("yyyy-MM-dd");
                var parent=d.VoiceOrdinal==2?State.Deliveries.FirstOrDefault(x=>x.Key==d.VoiceParentKey&&x.Channel=="voice"&&x.VoicePlanned==2&&x.Attempts==1&&x.RecipientId==d.RecipientId):null;
                bool second=parent!=null&&s.TiboDoubleCallEnabled&&parent.EventId==d.EventId;
                var firstAt=parent==null?DateTimeOffset.MinValue:NoticeTime.Parse(parent.VoiceReservedAt);
                if(d.VoiceOrdinal==2&&(!second||firstAt==DateTimeOffset.MinValue||now-firstAt<TimeSpan.FromSeconds(90))){d.Status="cancelled";d.UpdatedAt=NoticeTime.Iso(now);Persist();return false;}
                if(clockRollback||dates.Count(t=>NoticeTime.Beijing(t).ToString("yyyy-MM-dd")==day)>=s.VoiceDailyMax||dates.Count(t=>t>now.AddHours(-24))>=s.VoiceDailyMax||dates.Count(t=>t>now.AddHours(-1))>=5||dates.Any(t=>now-t<TimeSpan.FromSeconds(90))||(!second&&dates.Any(t=>now-t<TimeSpan.FromMinutes(s.VoiceCooldownMinutes)))){d.Status="failed";d.Error="budget";d.UpdatedAt=NoticeTime.Iso(now);Persist();return false;}
                State.VoiceAttempts.Add(NoticeTime.Iso(now));
                d.VoiceReservedAt=NoticeTime.Iso(now);
                if(!d.Test&&d.VoiceOrdinal==1&&d.VoicePlanned==2&&s.TiboDoubleCallEnabled){
                    string key=NoticeTime.Hash(d.Key+"/second");
                    if(!State.Deliveries.Any(x=>x.Key==key))State.Deliveries.Add(new NoticeDelivery{Key=key,EventId=d.EventId,Channel="voice",RecipientId=d.RecipientId,Event=d.Event,Status="queued",NextAt=NoticeTime.Iso(now.AddSeconds(90)),UpdatedAt=NoticeTime.Iso(now),VoiceOrdinal=2,VoicePlanned=2,VoiceParentKey=d.Key});
                }
            }
            State.SendAttempts.Add(NoticeTime.Iso(now));d.Status="sending";d.Attempts++;d.UpdatedAt=NoticeTime.Iso(now);
            // The persisted sending state is an at-most-once reservation, not a delivery claim.
            return Persist();
        }
        internal async Task PumpAsync(bool network){
            if(disposed||!await sender.WaitAsync(0).ConfigureAwait(false))return;
            try{for(int processed=0;processed<4;processed++){
                NoticeDelivery d=null;NotificationSecret secret=null;
                lock(sync){
                    if(!StorageSafe||disposed)return;var now=clock();
                    foreach(var stale in State.Deliveries.Where(x=>x.Status=="queued"&&NoticeTime.Parse(x.Event.ExpiresAt)<=now)){stale.Status="expired";stale.UpdatedAt=NoticeTime.Iso(now);}
                    if(!network){Persist();return;}
                    d=State.Deliveries.FirstOrDefault(x=>x.Status=="queued"&&NoticeTime.Parse(x.NextAt)<=now);if(d==null)return;
                    var settings=options();secret=SecretFor(d.Channel);
                    bool allowed=d.Test||(Enabled(d.Event,d.Channel,settings));
                    if(!allowed||secret==null||d.RecipientId!=secret.RecipientId||!NoticeSecrets.ValidToken(secret.Token)){d.Status="cancelled";d.UpdatedAt=NoticeTime.Iso(now);Persist();continue;}
                    if(State.BlockedRecipient==secret.RecipientId&&(State.BlockedDay=="permanent"||State.BlockedDay==NoticeTime.Beijing(now).ToString("yyyy-MM-dd"))){d.Status="failed";d.Error=State.BlockedReason;d.UpdatedAt=NoticeTime.Iso(now);Persist();continue;}
                    if(d.Event.Evidence==NoticeEvidence.Simulation&&!transport.IsSimulation){d.Status="cancelled";Persist();continue;}
                    if(!Reserve(d,now,settings)){if(d.Status=="failed")ReportVoiceLocked(d);continue;}
                }
                NoticeResult result;
                try{var message=NoticeText.Message(d.Event,d.Channel,d.Test);message.Id=d.Key;result=await transport.SendAsync(message,secret.Token,cancellation.Token).ConfigureAwait(false);if(result==null)result=new NoticeResult{Status="unknown",Error="protocol"};}
                catch{result=new NoticeResult{Status="unknown",Error="network"};}
                lock(sync){
                    d.Status=result.Status=="accepted"||result.Status=="simulated"||result.Status=="failed"?result.Status:"unknown";
                    d.Error=result.Error;d.Receipt=result.Receipt;d.UpdatedAt=NoticeTime.Iso(clock());
                    if(d.Channel=="voice"&&!d.Test&&result.Status=="failed"&&(result.Error=="token"||result.Error=="identity"||result.Error=="points"||result.Error=="permission"||result.Error=="quota"))foreach(var second in State.Deliveries.Where(x=>x.VoiceParentKey==d.Key&&x.Status=="queued")){second.Status="cancelled";second.Error=d.Error;second.UpdatedAt=d.UpdatedAt;}
                    if(d.Status=="failed"&&(d.Error=="quota"||d.Error=="token"||d.Error=="identity"||(d.Error=="permission"&&d.Channel=="wechat"))){State.BlockedRecipient=d.RecipientId;State.BlockedReason=d.Error;State.BlockedDay=d.Error=="quota"?NoticeTime.Beijing(clock()).ToString("yyyy-MM-dd"):"permanent";}
                    if(d.Channel=="wechat"&&d.Status=="failed"&&result.Retryable&&d.Attempts<3&&NoticeTime.Parse(d.Event.ExpiresAt)>clock().AddMinutes(2)){d.Status="queued";d.NextAt=NoticeTime.Iso(clock().AddMinutes(d.Attempts));}
                    ReportVoiceLocked(d);
                    Persist();
                }
            }}finally{sender.Release();}
        }
        internal async Task<NoticeResult> TestAsync(string channel,bool confirmed){
            if(channel!="wechat"&&channel!="voice"&&channel!="clawbot")return NoticeResult.Fail("config",false);
            if(channel=="voice"&&!confirmed)return NoticeResult.Fail("confirm",false);
            NoticeDelivery row;lock(sync){if(!StorageSafe)return NoticeResult.Fail("storage",false);var s=SecretFor(channel);if(s==null||!NoticeSecrets.ValidToken(s.Token))return NoticeResult.Fail("config",false);var now=clock();var e=new GuardNotice{Id="test-"+Guid.NewGuid().ToString("N"),Kind=NoticeKind.GlobalAnnounced,Evidence=transport.IsSimulation?NoticeEvidence.Simulation:NoticeEvidence.LocalObservation,DetectedAt=NoticeTime.Iso(now),ExpiresAt=NoticeTime.Iso(now.AddMinutes(5)),Sources=new List<string>{transport.IsSimulation?"模拟源":"本机额度"}};row=Enqueue(e,channel,s.RecipientId,true);if(!Persist())return NoticeResult.Fail("storage",false);}
            await PumpAsync(true).ConfigureAwait(false);lock(sync){return new NoticeResult{Status=row.Status,Error=row.Error,Receipt=row.Receipt};}
        }
        internal bool PrimeTibo(IEnumerable<GuardNotice> events){lock(sync){bool baseline=!State.TiboPrimed;foreach(var e in events)PublishLocked(e,baseline);State.TiboPrimed=true;return Persist();}}
        internal void ObserveQuota(UsageSample sample,IEnumerable<QuotaChangeEvent> changes,bool weeklyFresh){lock(sync){
            if(!StorageSafe||sample==null||(sample.EventSource!="poll"&&sample.EventSource!="push"))return;
            var now=clock();if(sample.Time<now.AddMinutes(-5)||sample.Time>now.AddMinutes(1))return;
            var snapshot=State.LastQuotaSnapshot??new NoticeQuotaSnapshot();
            if(sample.EventSource=="poll"&&NoticeDetails.Percent(sample.FiveHourRemaining)){snapshot.FiveHour=sample.FiveHourRemaining;snapshot.FiveHourAt=sample.Timestamp;}
            if(weeklyFresh&&NoticeDetails.Percent(sample.WeeklyRemaining)){snapshot.Weekly=sample.WeeklyRemaining;snapshot.WeeklyAt=sample.Timestamp;}
            if(sample.EventSource=="poll"&&sample.ResetCredits.HasValue&&sample.ResetCredits>=0){snapshot.Credits=sample.ResetCredits;snapshot.CreditsAt=sample.Timestamp;}
            State.LastQuotaSnapshot=snapshot;
            string cycle=sample.WeeklyReset.HasValue?sample.WeeklyReset.Value.ToString():"unknown";
            if(weeklyFresh&&State.LowCycle!=cycle){State.LowCycle=cycle;State.LowLatched=false;State.LowEpoch++;}
            if(weeklyFresh&&sample.WeeklyRemaining.HasValue&&sample.WeeklyRemaining>=0&&sample.WeeklyRemaining<=100){
                if(sample.WeeklyRemaining<options().WeeklyThreshold&&!State.LowLatched){State.LowLatched=true;var e=Local("low/"+cycle+"/"+State.LowEpoch,NoticeKind.WeeklyLow,now);e.Remaining=sample.WeeklyRemaining;PublishLocked(e,false);}
                else if(sample.WeeklyRemaining>=options().WeeklyThreshold&&State.LowLatched){State.LowLatched=false;State.LowEpoch++;}
            }
            foreach(var c in changes??new QuotaChangeEvent[0]){
                NoticeKind? kind=null;if(c.Window=="重置卡"&&c.Delta>0)kind=NoticeKind.CreditsArrived;
                else if(!string.IsNullOrEmpty(c.Classification)&&c.Delta>0)kind=c.Window=="周额度"?NoticeKind.WeeklyRecovered:c.Window=="5小时"?NoticeKind.FiveHourRefreshed:(NoticeKind?)null;
                if(kind.HasValue){var e=Local(NoticeTime.Hash(c.Window+"/"+c.Timestamp+"/"+c.PreviousTimestamp),kind.Value,now);if(kind==NoticeKind.CreditsArrived)e.AddedCredits=(int)c.Delta.Value;PublishLocked(e,false);}
            }
            if(sample.FiveHourRemaining.HasValue||sample.WeeklyRemaining.HasValue||sample.ResetCredits.HasValue)RecoverLocked(now);Persist();
        }}
        internal static GuardNotice Local(string id,NoticeKind kind,DateTimeOffset now){return new GuardNotice{Id="local/"+id,Kind=kind,Evidence=NoticeEvidence.LocalObservation,DetectedAt=NoticeTime.Iso(now),ExpiresAt=NoticeTime.Iso(now.AddMinutes(20)),Sources=new List<string>{"本机额度"}};}
        internal void Health(bool failed,DateTimeOffset now,bool resumed){lock(sync){
            if(!StorageSafe)return;
            if(resumed){State.FailureSince=null;SuppressFailure();State.OutageId=null;Persist();return;}
            if(!failed)return; // Only an actual successful observation may claim recovery.
            if(State.FailureSince==null){State.FailureSince=NoticeTime.Iso(now);Persist();}
            if(now-NoticeTime.Parse(State.FailureSince)>=TimeSpan.FromMinutes(5)&&State.OutageId==null){State.OutageId="outage/"+NoticeTime.Hash(State.FailureSince);var e=Local(State.OutageId,NoticeKind.CollectionFailed,now);PublishLocked(e,false);}
        }}
        private void SuppressFailure(){foreach(var d in State.Deliveries.Where(d=>d.Status=="queued"&&d.Event.Kind==NoticeKind.CollectionFailed)){d.Status="suppressed";d.UpdatedAt=NoticeTime.Iso(clock());}}
        private void RecoverLocked(DateTimeOffset now){if(State.FailureSince==null)return;string outage=State.OutageId;State.FailureSince=null;State.OutageId=null;if(outage==null)return;SuppressFailure();var e=Local(outage+"/recovered",NoticeKind.CollectionRecovered,now);e.RelatedId="local/"+outage;PublishLocked(e,false);}
        internal bool CommitAnnouncements(string publisher,long sequence,IEnumerable<GuardNotice> events){lock(sync){long previous;State.AnnouncementSequences.TryGetValue(publisher,out previous);if(!StorageSafe||sequence<=previous)return false;State.AnnouncementSequences[publisher]=sequence;foreach(var e in events)PublishLocked(e,false);return Persist();}}
        public void Dispose(){lock(sync){disposed=true;cancellation.Cancel();}transport.Dispose();}
    }
}
