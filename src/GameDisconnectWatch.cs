using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace CodexRateMonitorNative {
    internal sealed class GameWatchSnapshot {
        public bool Known,Running,DisconnectDialog;
    }
    internal interface IGameWatchProbe { GameWatchSnapshot Read(); }
    internal static class GameDisconnectMatch {
        internal static bool Matches(string process,string title,string body){
            return (process=="mhtab"||process=="xyq")&&Clean(title)=="网络错误"&&Clean(body).Contains("网络错误请重新登录");
        }
        private static string Clean(string s){return Regex.Replace(s??"",@"[\s，,。.!！：:]","");}
    }
    // Reads only the game's standard error dialog. No screenshots, input, hooks or game memory.
    internal sealed class WindowsGameWatchProbe : IGameWatchProbe {
        private delegate bool WindowVisitor(IntPtr hwnd,IntPtr parameter);
        [DllImport("user32.dll")]private static extern bool EnumWindows(WindowVisitor callback,IntPtr data);
        [DllImport("user32.dll")]private static extern bool EnumChildWindows(IntPtr parent,WindowVisitor callback,IntPtr data);
        [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(IntPtr window,out uint process);
        [DllImport("user32.dll")]private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern int GetWindowTextW(IntPtr window,StringBuilder text,int length);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern int GetClassNameW(IntPtr window,StringBuilder text,int length);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern IntPtr SendMessageTimeoutW(IntPtr window,uint message,UIntPtr length,StringBuilder text,uint flags,uint timeout,out UIntPtr result);
        public GameWatchSnapshot Read(){
            var result=new GameWatchSnapshot();var ids=new Dictionary<uint,string>();
            try{
                foreach(string name in new[]{"mhtab","xyq"})foreach(var p in Process.GetProcessesByName(name))using(p){ids[(uint)p.Id]=name;}
                result.Running=ids.Count>0;if(!result.Running){result.Known=true;return result;}
                var elapsed=Stopwatch.StartNew();bool bounded=false,unreadable=false;
                bool complete=EnumWindows(delegate(IntPtr window,IntPtr ignored){
                    if(elapsed.ElapsedMilliseconds>250){bounded=true;return false;}
                    uint pid;GetWindowThreadProcessId(window,out pid);if(!ids.ContainsKey(pid)||!IsWindowVisible(window))return true;
                    var caption=new StringBuilder(80);GetWindowTextW(window,caption,caption.Capacity);if(caption.ToString()!="网络错误")return true;
                    var body=new StringBuilder();int controls=0;
                    EnumChildWindows(window,delegate(IntPtr child,IntPtr unused){
                        if(++controls>32||elapsed.ElapsedMilliseconds>250){bounded=true;return false;}
                        var kind=new StringBuilder(40);GetClassNameW(child,kind,kind.Capacity);
                        if(kind.ToString()!="Static"&&kind.ToString()!="SysLink")return true;
                        var text=new StringBuilder(512);UIntPtr length;
                        if(SendMessageTimeoutW(child,13,new UIntPtr(512),text,0x22,40,out length)==IntPtr.Zero)unreadable=true;
                        else body.Append(text.ToString()).Append(' ');
                        return true;
                    },IntPtr.Zero);
                    if(GameDisconnectMatch.Matches(ids[pid],caption.ToString(),body.ToString()))result.DisconnectDialog=true;
                    else unreadable=true;
                    return true;
                },IntPtr.Zero);
                result.Known=(complete&&!bounded&&!unreadable)||result.DisconnectDialog;return result;
            }catch{return result;}
        }
    }
    internal sealed class GameWatchState {
        public long Sequence {get;set;}
        public string EpisodeId {get;set;} public string CandidateSince {get;set;} public string ClearSince {get;set;}
        public string EpisodeDetectedAt {get;set;}
        public string GameScheduledEpisode {get;set;} public bool GameViaCloud {get;set;}
        public string PendingGameId {get;set;} public string PendingGameDetectedAt {get;set;}
        public bool RemoteArmed {get;set;} public bool PendingArm {get;set;} public bool PauseUnconfirmed {get;set;} public string LastCloudSuccess {get;set;}
    }
    internal static class GameWatchTracker {
        internal static string Observe(GameWatchState state,GameWatchSnapshot sample,DateTimeOffset now){
            if(sample==null||!sample.Known){state.CandidateSince=null;return null;}
            if(sample.DisconnectDialog){
                state.ClearSince=null;
                if(state.EpisodeId!=null)return null;
                if(NoticeTime.Parse(state.CandidateSince)==DateTimeOffset.MinValue){state.CandidateSince=NoticeTime.Iso(now);return null;}
                if(now-NoticeTime.Parse(state.CandidateSince)<TimeSpan.FromSeconds(2))return null;
                state.EpisodeId=Guid.NewGuid().ToString("N");state.EpisodeDetectedAt=NoticeTime.Iso(now);return state.EpisodeId;
            }
            state.CandidateSince=null;
            if(state.EpisodeId!=null){
                if(NoticeTime.Parse(state.ClearSince)==DateTimeOffset.MinValue)state.ClearSince=NoticeTime.Iso(now);
                else if(now-NoticeTime.Parse(state.ClearSince)>=TimeSpan.FromSeconds(30)){state.EpisodeId=null;state.ClearSince=null;}
            }
            return null;
        }
    }
}
