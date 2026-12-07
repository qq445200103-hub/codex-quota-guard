using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace CodexRateMonitorNative {
    internal static class LicenseGate {
        public static bool Ensure() {
            string device;
            try{device=DeviceIdentity.Get();}catch{MessageBox.Show("暂时无法识别本机设备，请稍后重试。已有授权文件会保留。","Codex 额度哨兵",MessageBoxButtons.OK,MessageBoxIcon.Information);return false;}
            var store=new LicenseStore(Path.Combine(LocalStore.Root,"license.bin"));
            var existing=store.Load();
            if(LicenseVerifier.Verify(existing,device,ActivationTrust.PublicKey)&&!LicenseCheckPolicy.CachedRevoked(existing,ActivationTrust.PublicKey,LicenseWatchdog.StatePath))return true;
            using(var window=new FirstRunWindow(device,store))return window.ShowDialog()==DialogResult.OK;
        }
    }
    internal sealed class EnvironmentStatus { public bool Installed, LoggedIn, QuotaRead; }
    internal static class CodexEnvironmentCheck {
        public static EnvironmentStatus FromSignals(bool installed,bool loggedIn,bool read){return new EnvironmentStatus {Installed=installed,LoggedIn=installed&&loggedIn,QuotaRead=installed&&read};}
        public static EnvironmentStatus Run() {
            var candidates=NativeCodexResolver.FindCandidates().ToArray();
            if(candidates.Length==0)return FromSignals(false,false,false);
            bool logged=false;
            foreach(var candidate in candidates) {
                try {
                    string arguments=candidate.Arguments;int at=arguments.LastIndexOf("app-server",StringComparison.Ordinal);
                    if(at<0)continue;
                    using(var p=new Process()) {
                        p.StartInfo=new ProcessStartInfo(candidate.FileName,arguments.Substring(0,at)+"login status") {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
                        p.Start();var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
                        if(!p.WaitForExit(7000)){try{p.Kill();}catch{}continue;}
                        // Only the exit status is retained; no account details or credentials are logged.
                        logged=p.ExitCode==0;if(logged)break;
                    }
                }catch{}
            }
            bool read=false;
            using(var ready=new ManualResetEvent(false))using(var client=new AppServerClient()) {
                client.SnapshotReceived+=delegate(RateSnapshot q,int generation){read=q!=null;try{ready.Set();}catch(ObjectDisposedException){}};
                try{client.Start();ready.WaitOne(15000);}catch{}
            }
            return FromSignals(true,logged,read);
        }
    }
    internal sealed class FirstRunWindow : Form {
        private readonly string device;private readonly LicenseStore store;
        private readonly TextBox input=new TextBox();private readonly Button activate=new Button(),retry=new Button(),enter=new Button();
        private readonly Label status=new Label(),installed=new Label(),logged=new Label(),quota=new Label();
        private bool licensed,checking;
        private bool shuttingDown;
        private readonly EventWaitHandle exitSignal=new EventWaitHandle(false,EventResetMode.AutoReset,"Local\\CodexQuotaGuardExit");
        private readonly System.Windows.Forms.Timer exitTick=new System.Windows.Forms.Timer{Interval=300};
        public FirstRunWindow(string fingerprint,LicenseStore licenseStore) {
            device=fingerprint;store=licenseStore;
            Text="Codex 额度哨兵 · 激活";ClientSize=new Size(460,365);AutoScaleMode=AutoScaleMode.Dpi;Font=new Font("Segoe UI",10);BackColor=Color.FromArgb(13,20,37);ForeColor=Color.FromArgb(206,215,239);
            StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;
            var title=new Label{Text="Codex 额度哨兵",Font=new Font("Segoe UI",21,FontStyle.Regular),Location=new Point(32,26),Size=new Size(390,45)};
            var hint=new Label{Text="我已有激活码",Location=new Point(34,85),Size=new Size(390,25)};
            input.SetBounds(34,118,392,30);input.MaxLength=100;input.BackColor=Color.FromArgb(23,33,53);input.ForeColor=ForeColor;input.BorderStyle=BorderStyle.FixedSingle;
            activate.Text="激活并绑定本机";activate.SetBounds(34,163,392,38);StyleButton(activate);
            var buy=new Button{Text="¥5 购买永久激活码"};buy.SetBounds(34,212,392,38);StyleButton(buy);
            buy.Click+=delegate{using(var purchase=new PurchaseWindow())if(purchase.ShowDialog(this)==DialogResult.OK){input.Text=purchase.Code;activate.PerformClick();}};
            status.SetBounds(34,263,392,62);status.ForeColor=Color.FromArgb(165,182,216);
            installed.SetBounds(34,105,392,28);logged.SetBounds(34,145,392,28);quota.SetBounds(34,185,392,28);
            retry.Text="重新检测";retry.SetBounds(34,284,183,38);StyleButton(retry);
            enter.Text="打开 HUD";enter.SetBounds(243,284,183,38);StyleButton(enter);
            Controls.AddRange(new Control[]{title,hint,input,activate,buy,status,installed,logged,quota,retry,enter});
            installed.Visible=logged.Visible=quota.Visible=retry.Visible=enter.Visible=false;
            activate.Click+=async delegate {
                if(string.IsNullOrWhiteSpace(input.Text)){status.Text="请输入激活码";return;}
                activate.Enabled=false;status.Text="正在安全激活…";
                var result=await ActivationClient.Activate(input.Text.Trim(),device);
                if(IsDisposed)return;
                if(result.Status!="success"){status.Text=Message(result.Status);activate.Enabled=true;return;}
                try{store.Save(result.License);}catch{status.Text="授权保存失败，请检查当前用户的文件权限后重试。";activate.Enabled=true;return;}
                if(await LicenseWatchdog.CheckOnce()){status.Text="该授权已被服务器确认撤销，请联系作者。";activate.Enabled=true;return;}
                licensed=true;input.Clear();input.Visible=activate.Visible=hint.Visible=buy.Visible=false;Text="Codex 额度哨兵 · 环境检测";
                installed.Visible=logged.Visible=quota.Visible=retry.Visible=enter.Visible=true;status.SetBounds(34,227,392,45);status.Text="激活成功 · 本机永久授权已保存";
                await Detect();
            };
            retry.Click+=async delegate{await Detect();};enter.Click+=delegate{DialogResult=DialogResult.OK;Close();};
            FormClosing+=delegate(object s,FormClosingEventArgs e){if(licensed&&!shuttingDown)DialogResult=DialogResult.OK;};
            exitTick.Tick+=delegate{if(exitSignal.WaitOne(0)){shuttingDown=true;DialogResult=DialogResult.Cancel;Close();}};exitTick.Start();
            AcceptButton=activate;
        }
        internal static string Message(string value){switch(value){case "other_device":return "激活码已被其他设备使用";case "invalid_code":return "激活码无效";case "network_error":return "网络连接失败，请稍后重试";case "rate_limited":return "尝试过于频繁，请一分钟后再试";case "unconfigured":return "激活服务尚未配置，请联系作者";default:return "激活服务暂时不可用，请稍后重试";}}
        private async Task Detect(){if(checking)return;checking=true;retry.Enabled=enter.Enabled=false;installed.Text=logged.Text=quota.Text="正在检测…";
            EnvironmentStatus value;try{value=await Task.Run(()=>CodexEnvironmentCheck.Run());}catch{value=new EnvironmentStatus();}
            if(IsDisposed)return;ShowSignal(installed,value.Installed,"Codex 已安装");ShowSignal(logged,value.LoggedIn,"Codex 已登录");ShowSignal(quota,value.QuotaRead,"额度读取成功");
            status.Text="本机永久授权有效";retry.Enabled=enter.Enabled=true;checking=false;AcceptButton=enter;
        }
        internal static void ShowSignal(Label label,bool success,string name){label.Text=(success?"✓ ":"✕ ")+name;label.ForeColor=success?Color.FromArgb(137,204,171):Color.FromArgb(231,132,151);}
        private static void StyleButton(Button b){b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderColor=Color.FromArgb(75,90,132);b.BackColor=Color.FromArgb(30,43,69);b.ForeColor=Color.FromArgb(213,222,243);}
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;using(var pen=new Pen(Color.FromArgb(37,61,97),1)){e.Graphics.DrawArc(pen,335,-42,140,135,15,140);e.Graphics.DrawArc(pen,-85,247,155,155,-90,110);}using(var brush=new SolidBrush(Color.FromArgb(76,91,126))){e.Graphics.FillEllipse(brush,427,70,2,2);e.Graphics.FillEllipse(brush,21,274,2,2);}}
        protected override void Dispose(bool disposing){if(disposing){exitTick.Dispose();exitSignal.Dispose();}base.Dispose(disposing);}
    }
}
