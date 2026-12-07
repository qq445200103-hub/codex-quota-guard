using System;
using System.IO;
using System.Threading.Tasks;
using CodexRateMonitorNative;
internal static class NotificationStorageTests {
    static int passed;static DateTimeOffset now=DateTimeOffset.Parse("2026-10-20T12:00:00Z");
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);passed++;}
    sealed class Store:INoticePersistence {public NoticeState State=new NoticeState();public bool Fail,FailRead;public int Saves;public NoticeState Load(){if(FailRead)throw new IOException();return State;}public void Save(NoticeState s){Saves++;if(Fail)throw new IOException();State=s;}}
    public static int Main(){try{Run().GetAwaiter().GetResult();Console.WriteLine("Storage tests passed: "+passed);return 0;}catch(Exception e){Console.WriteLine("FAIL "+e.Message);return 1;}}
    static NotificationEngine Engine(Store store,MockNotificationTransport sender){return new NotificationEngine(store,sender,()=>new NotificationOptions{WechatEnabled=true,VoiceEnabled=true},()=>new NotificationSecret{Token="FAKE_ONLY_STORAGE_TEST_TOKEN_0000",RecipientId="mock-owner"},()=>now,new ExistingLicenseNoticeEntitlements());}
    static async Task Run(){
        var store=new Store();var sender=new MockNotificationTransport();
        store.State.VoiceAttempts.Add(NoticeTime.Iso(now.AddMinutes(-2)));store.State.Seen.Add("existing-event");
        using(var engine=Engine(store,sender)){
            store.Fail=true;engine.PrimeTibo(new GuardNotice[0]);Check(!engine.StorageSafe,"failed-write-pauses-notifications");
            int saved=store.Saves;Check(!engine.RecoverStorage()&&store.Saves==saved,"recovery-is-bounded-not-a-tight-loop");
            now=now.AddSeconds(31);Check(!engine.RecoverStorage(),"continued-io-failure-stays-safe");
            store.Fail=false;now=now.AddSeconds(31);Check(engine.RecoverStorage()&&engine.StorageSafe,"transient-io-failure-recovers-without-restart");
            Check(engine.State.VoiceAttempts.Count==1&&engine.State.Seen.Contains("existing-event"),"recovery-preserves-phone-budget-and-deduplication");
            string cloudCall=NoticeTime.Iso(now.AddSeconds(-5));engine.MergeRemoteVoiceAttempts(new[]{cloudCall,cloudCall,NoticeTime.Iso(now.AddDays(1)),"invalid"});
            Check(engine.State.VoiceAttempts.Count==2,"remote-phone-budget-is-merged-once-with-valid-times-only");
            engine.MergeRemoteVoiceAttempts(new[]{cloudCall});Check(engine.State.VoiceAttempts.Count==2,"repeated-heartbeats-do-not-inflate-phone-counts");
            await engine.PumpAsync(true);Check(sender.Messages.Count==0,"recovery-itself-never-makes-a-call");
        }
        var damaged=new Store{FailRead=true};using(var engine=Engine(damaged,new MockNotificationTransport())){now=now.AddMinutes(2);Check(!engine.RecoverStorage()&&damaged.Saves==0,"damaged-load-is-not-overwritten-with-an-empty-budget");}
        var nullRow=new Store();nullRow.State.Deliveries.Add(null);using(var engine=Engine(nullRow,new MockNotificationTransport())){now=now.AddMinutes(2);Check(!engine.RecoverStorage()&&nullRow.Saves==0,"malformed-delivery-is-never-reset-to-an-empty-paid-budget");}
        var reservation=new Store();using(var engine=Engine(reservation,new MockNotificationTransport())){reservation.State.Deliveries.Add(new NoticeDelivery{Status="sending",UpdatedAt=NoticeTime.Iso(now)});reservation.Fail=true;engine.PrimeTibo(new GuardNotice[0]);reservation.Fail=false;now=now.AddMinutes(1);Check(engine.RecoverStorage()&&reservation.State.Deliveries[0].Status=="unknown","uncertain-reservation-is-not-requeued-on-recovery");}
        string root=Path.Combine(Path.GetTempPath(),"cqg-storage-tests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try{string path=Path.Combine(root,"state.json");LocalStore.Save(path,new {Sequence=1});LocalStore.Save(path,new {Sequence=2});Check(File.ReadAllText(path).Contains("2"),"atomic-write-replaces-real-file");Check(Directory.GetFiles(root,"*.tmp").Length==0,"successful-save-leaves-no-temporary-state");
            await Task.WhenAll(Task.Run(()=>{for(int i=0;i<15;i++)LocalStore.Save(path,new{Sequence=i});}),Task.Run(()=>{for(int i=0;i<15;i++)LocalStore.Save(path,new{Sequence=i});}));Check(LocalStore.Json.DeserializeObject(File.ReadAllText(path))!=null&&Directory.GetFiles(root,"*.tmp").Length==0,"concurrent-saves-remain-complete-json");
        }finally{foreach(string file in Directory.GetFiles(root))File.Delete(file);Directory.Delete(root);}
    }
}
