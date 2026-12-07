using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CodexRateMonitorNative {
    internal sealed class PurchaseWindow : Form {
        private readonly Label status=new Label();private readonly TextBox recovery=new TextBox();
        private readonly Button pay=new Button(),save=new Button(),restore=new Button();
        private readonly LinkLabel again=new LinkLabel{Text="创建新的购买订单",Visible=false,LinkColor=Color.FromArgb(190,205,235)};
        private readonly Timer poll=new Timer{Interval=15000};private bool busy;private PurchaseState state;
        private readonly string path=Path.Combine(LocalStore.Root,"purchase.bin");private string payUrl;
        internal string Code {get;private set;}
        internal PurchaseWindow(){
            Text="购买永久激活码 · ¥5";ClientSize=new Size(500,395);AutoScaleMode=AutoScaleMode.Dpi;StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;
            Font=new Font("Segoe UI",10);BackColor=Color.FromArgb(13,20,37);ForeColor=Color.FromArgb(206,215,239);
            var title=new Label{Text="一台电脑 · 永久使用  ¥5",Font=new Font("Segoe UI",19),Location=new Point(26,22),Size=new Size(450,44)};
            var hint=new Label{Text="付款结果由服务器确认。请保存购买凭证，用于找回激活码。",Location=new Point(26,80),Size=new Size(450,45)};
            recovery.SetBounds(26,128,448,28);recovery.MaxLength=64;recovery.BackColor=Color.FromArgb(23,33,53);recovery.ForeColor=ForeColor;
            save.Text="保存购买凭证";save.SetBounds(26,171,213,34);restore.Text="用此凭证恢复";restore.SetBounds(251,171,223,34);
            pay.Text="打开支付宝付款";pay.SetBounds(26,221,448,38);pay.Enabled=false;
            status.SetBounds(26,277,448,62);status.Text="正在连接订单服务…";
            foreach(var b in new[]{save,restore,pay}){b.FlatStyle=FlatStyle.Flat;b.BackColor=Color.FromArgb(30,43,69);b.ForeColor=ForeColor;}
            again.SetBounds(26,345,448,28);again.LinkClicked+=async delegate{if(busy)return;again.Visible=false;state=new PurchaseState{recoveryKey=PrivateState.Secret()};try{PrivateState.Save(path,state);await Start();}catch{status.Text="新购买凭证无法保存。";}};
            Controls.AddRange(new Control[]{title,hint,recovery,save,restore,pay,status,again});
            Shown+=async delegate{await Start();};poll.Tick+=async delegate{await Check();};
            pay.Click+=delegate{if(CommerceHttp.SafePayUrl(payUrl))try{Process.Start(new ProcessStartInfo(payUrl){UseShellExecute=true});}catch{status.Text="无法打开浏览器，请稍后重试。";}};
            save.Click+=delegate{using(var dialog=new SaveFileDialog{Filter="文本文件|*.txt",FileName="Codex额度哨兵-购买凭证.txt"})if(dialog.ShowDialog(this)==DialogResult.OK)try{File.WriteAllText(dialog.FileName,"请私下保存，不要转发。\r\n找回地址：https://example.com/quota-guard/buy/\r\n购买凭证："+state.recoveryKey+"\r\n订单："+state.orderId);status.Text="购买凭证已保存。";}catch{status.Text="保存失败，请选择可写入的位置。";}};
            restore.Click+=async delegate{string token=recovery.Text.Trim().ToLowerInvariant();if(!System.Text.RegularExpressions.Regex.IsMatch(token,"^[a-f0-9]{64}$")){status.Text="请输入完整的 64 位购买凭证。";return;}if(busy)return;state=new PurchaseState{recoveryKey=token};payUrl=null;pay.Enabled=false;try{PrivateState.Save(path,state);poll.Start();await Check();}catch{status.Text="购买凭证无法保存。";}};
        }
        private async Task Start(){try{state=PrivateState.Load<PurchaseState>(path)??new PurchaseState{recoveryKey=PrivateState.Secret()};PrivateState.Save(path,state);recovery.Text=state.recoveryKey;
            var r=await CommerceHttp.Post<PurchaseReply>("payments/create",new{recoveryKey=state.recoveryKey});if(IsDisposed)return;
            if(r==null||r.error!=null){status.Text=r!=null&&r.error=="sales_closed"?"支付宝购买暂未开放或服务暂不可用，请使用已有激活码。":"订单服务暂不可用，可稍后重试或恢复购买凭证。";if(state.orderId!=null)poll.Start();return;}
            state.orderId=r.orderId;PrivateState.Save(path,state);payUrl=r.payUrl;pay.Enabled=CommerceHttp.SafePayUrl(payUrl);status.Text="订单已创建，金额 ¥5。付款后此窗口会自动获取激活码。";poll.Start();if(pay.Enabled)try{Process.Start(new ProcessStartInfo(payUrl){UseShellExecute=true});}catch{status.Text="浏览器未打开，可点击付款按钮重试。";}await Check();
        }catch{if(!IsDisposed)status.Text="本机无法保存购买凭证，暂未继续购买。";}}
        private async Task Check(){if(busy||state==null||IsDisposed)return;busy=true;try{var r=await CommerceHttp.Post<PurchaseReply>("payments/status",new{recoveryKey=state.recoveryKey});if(IsDisposed)return;
            if(r==null||r.error!=null){status.Text="暂未查到付款结果，请保留凭证后重试。";return;}
            if(r.status=="paid"&&!string.IsNullOrEmpty(r.code)){Code=r.code;DialogResult=DialogResult.OK;Close();return;}
            if(r.status=="refunded"||r.status=="closed"){pay.Enabled=false;poll.Stop();again.Visible=true;status.Text=r.status=="refunded"?"该订单已全额退款，授权已撤销。":"该订单已关闭。";return;}
            if(r.status=="pending"&&payUrl==null){var order=await CommerceHttp.Post<PurchaseReply>("payments/create",new{recoveryKey=state.recoveryKey});if(IsDisposed)return;if(order!=null&&order.error==null){payUrl=order.payUrl;pay.Enabled=CommerceHttp.SafePayUrl(payUrl);}}
            status.Text=r.verificationDelayed?"支付核验暂时延迟，请勿重复付款。":"等待支付宝付款；确认成功后自动激活本机。";
        }finally{busy=false;}}
        protected override void Dispose(bool disposing){if(disposing){poll.Stop();poll.Dispose();}base.Dispose(disposing);}
    }
}
