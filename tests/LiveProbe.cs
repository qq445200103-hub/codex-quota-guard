using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using CodexRateMonitorNative;
internal static class LiveProbe {
    public static int Main() {
        I18n.SetLanguage("zh-CN"); DiagnosticLog.Configure(true,7);
        using(var ready=new AutoResetEvent(false))
        using(var client=new AppServerClient())
        using(var intel=new TiboIntelligenceService(Path.Combine(LocalStore.Root,"tibo-cache.json"))) {
            int reads=0, firstPid=0; bool ok=false;
            client.SnapshotReceived += delegate(RateSnapshot q,int gen) {
                reads++; if(firstPid==0) firstPid=client.ProcessId;
                ok=q.Primary!=null && q.Secondary!=null && q.AvailableResetCredits.HasValue;
                Console.WriteLine("REAL quota: 5h="+QuotaTools.Percent(QuotaTools.Remaining(q.Primary))+", weekly="+QuotaTools.Percent(QuotaTools.Remaining(q.Secondary))+", credits="+q.AvailableResetCredits+", pid="+client.ProcessId);
                ready.Set();
            };
            client.Start(); if(!ready.WaitOne(30000)) return 2;
            client.RequestRateLimits(); if(!ready.WaitOne(30000)) return 3;
            Console.WriteLine("Long-lived child: "+(firstPid==client.ProcessId && reads>=2));
            var sourceReady=new ManualResetEvent(false);
            intel.Updated += delegate(TiboSnapshot s) { Console.WriteLine("PUBLIC sources="+s.SourcesSucceeded+", events="+s.Events.Count+", stale="+s.Stale+", partial="+s.PartialFailure+", conflict="+s.Conflict); sourceReady.Set(); };
            intel.Refresh(); sourceReady.WaitOne(20000);
            return ok && firstPid==client.ProcessId ? 0 : 4;
        }
    }
}

