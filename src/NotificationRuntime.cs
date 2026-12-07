using System;
using System.Collections.Generic;
using System.IO;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;

namespace CodexRateMonitorNative {
    internal sealed class NotificationRuntime : IDisposable {
        private readonly string directory;private readonly NoticeSecrets secrets;private readonly HttpsAnnouncementSource cloud;
        internal readonly NotificationEngine Engine;internal NotificationOptions Options {get;private set;}
        internal readonly GameWatchRuntime Watch;
        private DateTimeOffset lastTick=DateTimeOffset.MinValue,lastPump=DateTimeOffset.MinValue;private bool disposed;
        internal string CloudStatus {get{return Options.CloudTiboEnabled?(Watch.CloudTiboManaged?Watch.TiboSourceStatus:"云端TIBO监测正在确认；不能视为已经就绪"):"云端公告监控尚未启用 · 当前使用第三方整理源";}}
        internal string VoiceSourceStatus {get{return (Options.CloudEmergencyVoiceEnabled?(Watch.CloudVoiceManaged?"紧急电话由云端统一发送，不依赖电脑持续在线。":"云端电话尚未确认就绪。"):"当前使用本机电话；TIBO可信官方预告源尚未启用。")+"\nTIBO电话需核验官方原文且为未来重置预告；完成消息和重置卡不拨号。\n游戏电话只由本机确认的标准掉线弹窗触发；电脑失联不拨电话。\n电话是否响铃及实际扣费仍以手机和PushPlus为准。";}}
        internal NotificationRuntime(string root){
            directory=Path.Combine(root,"notifications");secrets=new NoticeSecrets(Path.Combine(directory,"pushplus.bin"));
            Options=LocalStore.Load<NotificationOptions>(Path.Combine(directory,"settings.json"));Options.Normalize();
            var claw=new ClawBotNotificationTransport(directory);
            Engine=new NotificationEngine(new NoticeFileStore(Path.Combine(directory,"state.json")),new NoticeChannelTransport(new PushPlusNotificationTransport(),claw),delegate{return Options;},secrets.Load,delegate{return DateTimeOffset.UtcNow;},new ExistingLicenseNoticeEntitlements(),delegate(string channel){return channel=="clawbot"?claw.Credentials():secrets.Load();});
            // Time while this process was closed is not continuous collection failure.
            Engine.Health(false,DateTimeOffset.UtcNow,true);
            Watch=new GameWatchRuntime(directory,Engine,delegate{return Options;},secrets.Load);
            DiagnosticLog.Write("notice-runtime-ready","storage="+(Engine.StorageSafe?"ok":"unavailable"));
            // No production endpoint or announcement trust keys are configured in this release.
            cloud=new HttpsAnnouncementSource(new AnnouncementTrust());
        }
        internal bool HasToken {get{var s=secrets.Load();return s!=null&&NoticeSecrets.ValidToken(s.Token);}}
        internal bool HasClawPairing {get{return CloudWatchHttp.Valid(PrivateState.Load<CloudWatchCredential>(Path.Combine(directory,"watch-cloud.bin")));}}
        internal void SaveToken(string token){secrets.Save(token);Watch.CredentialsChanged();}
        internal void ClearToken(){secrets.Clear();Watch.CredentialsChanged();}
        internal void SaveOptions(NotificationOptions o){o.Normalize();LocalStore.Save(Path.Combine(directory,"settings.json"),o);Options=o;Watch.SettingsChanged();}
        internal void Observe(UsageSample sample,IEnumerable<QuotaChangeEvent> changes,bool weeklyFresh){try{Engine.ObserveQuota(sample,changes,weeklyFresh);}catch(Exception ex){DiagnosticLog.Write("notice-quota-observe-failed","type="+ex.GetType().Name);}}
        internal void ObserveTibo(TiboSnapshot s){if(Options.CloudTiboEnabled&&HasClawPairing)return;if(s!=null&&!s.Stale&&!s.Conflict&&!DataFreshness.TiboDelayed(s,DateTimeOffset.UtcNow))try{Engine.PrimeTibo(ExistingTiboNoticeAdapter.Convert(s,DateTimeOffset.UtcNow));}catch(Exception ex){DiagnosticLog.Write("notice-tibo-observe-failed","type="+ex.GetType().Name);}}
        internal void Tick(bool failed){
            if(disposed)return;Engine.RecoverStorage();Watch.Tick();var now=DateTimeOffset.UtcNow;bool resumed=lastTick!=DateTimeOffset.MinValue&&now-lastTick>TimeSpan.FromSeconds(90);lastTick=now;
            try{Engine.Health(failed,now,resumed);}catch{}
            if(now-lastPump<TimeSpan.FromSeconds(15))return;lastPump=now;
            Task ignored=PumpSafe();
        }
        private async Task PumpSafe(){try{await Engine.PumpAsync(NetworkInterface.GetIsNetworkAvailable()).ConfigureAwait(false);}catch{}}
        internal Task<NoticeResult> TestAsync(string channel,bool confirmed){return channel=="voice"&&Options.CloudEmergencyVoiceEnabled?Watch.TestVoiceAsync(confirmed):Engine.TestAsync(channel,confirmed);}
        internal static async Task<string> SimulateAsync(){
            string path=Path.Combine(Path.GetTempPath(),"CodexQuotaGuard-notice-demo-"+Guid.NewGuid().ToString("N"));
            var settings=new NotificationOptions{WechatEnabled=true,VoiceEnabled=true};var mock=new MockNotificationTransport();
            using(var engine=new NotificationEngine(new NoticeFileStore(Path.Combine(path,"state.json")),mock,delegate{return settings;},delegate{return new NotificationSecret{Token="MOCK_ONLY_TOKEN_NOT_A_REAL_SECRET",RecipientId="mock-user"};},delegate{return DateTimeOffset.UtcNow;},new ExistingLicenseNoticeEntitlements())){
                var source=new LocalMockAnnouncementSource();var raw=await source.FetchAsync(CancellationToken.None);var e=LocalMockAnnouncementSource.ReadSimulation(raw,DateTimeOffset.UtcNow);if(e==null||!engine.Publish(e,false))throw new InvalidDataException();await engine.PumpAsync(true);
                var phone=System.Linq.Enumerable.FirstOrDefault(engine.Records(),d=>d.Channel=="voice");
                return "模拟测试，非真实公告\r\n\r\n本地模拟源 → 接收校验 → 事件规则 → 模拟微信/电话已完成。\r\n模拟调用："+mock.Messages.Count+" 次\r\n电话模拟："+NoticeText.Status(phone==null?"failed":phone.Status)+"\r\n\r\n未读取真实 Token，未向 PushPlus 发请求，未计入真实电话预算。";
            }
        }
        public void Dispose(){disposed=true;Watch.Dispose();Engine.Dispose();cloud.Dispose();}
    }
}
