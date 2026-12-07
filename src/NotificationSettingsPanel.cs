using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CodexRateMonitorNative {
    internal sealed class NotificationSettingsPanel : UserControl {
        private readonly NotificationRuntime runtime;private readonly Func<string,bool> confirm;private readonly Action<string> info;
        internal readonly CheckBox Wechat=new CheckBox{Text="开启微信提醒",AutoSize=true};
        internal readonly CheckBox Voice=new CheckBox{Text="开启紧急电话预警（可能产生费用）",AutoSize=true};
        internal readonly CheckBox VoiceGlobal=new CheckBox{Text="TIBO 可信预告全局额度重置（不含重置卡）",AutoSize=true};
        internal readonly CheckBox VoiceGame=new CheckBox{Text="梦幻西游已确认的标准掉线弹窗",AutoSize=true};
        internal readonly CheckBox TiboDouble=new CheckBox{Text="仅TIBO预告双响：计划两通，至少间隔90秒",AutoSize=true};
        internal readonly CheckBox VoiceReport=new CheckBox{Text="微信告知电话请求结果（实际扣费/退款待平台确认）",AutoSize=true};
        internal readonly CheckBox ClawBot=new CheckBox{Text="同时发送微信ClawBot文字提醒（需云端扫码连接）",AutoSize=true};
        internal readonly CheckBox CloudQuota=new CheckBox{Text="云端提醒附带额度快照（仅上传剩余百分比和卡数）",AutoSize=true};
        internal readonly CheckBox FiveHour=new CheckBox{Text="5小时自然刷新时提醒",AutoSize=true};
        internal readonly CheckBox Weekly=new CheckBox{Text="本机周额度恢复时提醒",AutoSize=true};
        internal readonly CheckBox Recovery=new CheckBox{Text="监控故障恢复时提醒",AutoSize=true};
        internal readonly CheckBox GameWatch=new CheckBox{Text="开启梦幻西游掉线检测（微信；电话需另开启）",AutoSize=true};
        internal readonly CheckBox CloudWatch=new CheckBox{Text="开启云端失联保护（电脑断网/关机后仍可提醒）",AutoSize=true};
        internal readonly CheckBox CloudTibo=new CheckBox{Text="云端持续检查TIBO（电脑断网后仍可发消息）",AutoSize=true};
        internal readonly CheckBox CloudVoice=new CheckBox{Text="紧急电话交由云端发送（仅可信预告和确认掉线）",AutoSize=true};
        internal readonly TextBox Token=new TextBox{UseSystemPasswordChar=true,Dock=DockStyle.Fill,AccessibleName="PushPlus 消息 Token"};
        internal readonly NumericUpDown Daily=new NumericUpDown{Minimum=1,Maximum=20,Width=80};
        internal readonly NumericUpDown Cooldown=new NumericUpDown{Minimum=60,Maximum=1440,Increment=30,Width=80};
        internal readonly NumericUpDown Threshold=new NumericUpDown{Minimum=1,Maximum=50,DecimalPlaces=1,Width=80};
        internal readonly Button TestWechat,TestVoice,TestClawBot,Simulation;
        private readonly Label tokenStatus,lastResult,costStatus,watchStatus,voiceSourceStatus,cloudSourceStatus;private readonly Timer refresh=new Timer{Interval=2000};private bool busy,initializing;
        private static readonly Color Night=Color.FromArgb(15,22,38),Card=Color.FromArgb(23,33,51),Ink=Color.FromArgb(216,228,242),Muted=Color.FromArgb(156,176,199),Cyan=Color.FromArgb(120,209,223);
        internal NotificationSettingsPanel(NotificationRuntime rt):this(rt,delegate(string text){return MessageBox.Show(text,"电话费用确认",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.OK;},delegate(string text){MessageBox.Show(text,"消息提醒");}){}
        internal NotificationSettingsPanel(NotificationRuntime rt,Func<string,bool> confirmation,Action<string> show){
            runtime=rt;confirm=confirmation;info=show;Dock=DockStyle.Fill;BackColor=Night;ForeColor=Ink;Font=new Font("Segoe UI",9);AutoScroll=true;Padding=new Padding(14);AutoScaleMode=AutoScaleMode.Dpi;
            var stack=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,BackColor=Night,Padding=new Padding(0,0,10,12)};stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));Controls.Add(stack);
            Add(stack,Label("消息提醒中心",17,Cyan));Add(stack,Label("额度与公开情报，按你选择的方式提醒。所有时间为北京时间。",9,Muted));
            Add(stack,Label("微信提醒",12,Cyan));Add(stack,Wechat);
            Add(stack,Label("PushPlus 消息 Token · 本机加密保存",9,Ink));Add(stack,Token);
            var tokenButtons=Row();tokenButtons.Controls.Add(Button("安全保存 Token",delegate{try{runtime.SaveToken(Token.Text.Trim());Token.Clear();UpdateStatus();info("Token 已用 Windows 当前用户加密保存。");}catch{info("Token 未保存，请复制完整消息 Token，并检查本地目录权限。");}}));
            tokenButtons.Controls.Add(Button("删除 Token",delegate{try{runtime.ClearToken();Token.Clear();UpdateStatus();}catch{info("无法删除，请检查本地目录权限。");}}));Add(stack,tokenButtons);
            tokenStatus=Label("",9,Muted);Add(stack,tokenStatus);
            TestWechat=Button("测试微信消息",async delegate{await SendTest("wechat");});Add(stack,TestWechat);
            Add(stack,ClawBot);Add(stack,CloudQuota);TestClawBot=Button("测试ClawBot文字消息",async delegate{await SendTest("clawbot");});Add(stack,TestClawBot);
            Add(stack,Label("ClawBot由云端独立连接，不经过PushPlus，不运行大模型。\n首次需本人扫码并向机器人发一条消息；本机与云端共用一个消息出口，避免重复登录。\n账号或会话失效时仍保留原PushPlus微信路径。",9,Muted));
            Add(stack,Label("游戏与电脑失联提醒",12,Cyan));Add(stack,GameWatch);Add(stack,CloudWatch);
            Add(stack,Label("只识别游戏标准“网络错误，请重新登录”提示框，不操作游戏。\n云端每15秒接收心跳，60秒失联后通知，微信可能延迟。\n启用云端会将 PushPlus 发送 Token 经 HTTPS 保存至作者自有服务器；\n不上传截图、角色名或游戏账号。需本机专用配对凭据。\n正常关机前取消云端开关、保存，并等待“云端已确认暂停”。\n直接关机或退出软件会被视为失联；手机需有可用的移动网络。",9,Muted));
            watchStatus=Label("",9,Muted);Add(stack,watchStatus);
            Add(stack,Label("电话预警",12,Cyan));Add(stack,Voice);Add(stack,VoiceGlobal);Add(stack,VoiceGame);
            Add(stack,CloudTibo);Add(stack,CloudVoice);
            Add(stack,Label("仅以上两类紧急事件可拨号。重置卡、自然刷新、电脑失联不拨号。\n两类共享次数；默认每事件一通，可单独开启TIBO双响。\n云端电话无需电脑持续联网，但游戏仍须先由本机确认掉线并上传。\nTIBO原帖核验失败时仅发文字；超过5分钟的游戏电话不再拨打。",9,Muted));
            Add(stack,TiboDouble);Add(stack,VoiceReport);
            Add(stack,Label("双响是事先计划两通，并不识别是否接听或拒接；第一通接听后也可能有第二通。\n每通可能扣30积分，两通最多60积分；不保证挂断免费。\n游戏仍为一通；次数上限、账号错误、事件过期或关闭开关会停止未发的第二通。",9,Muted));
            Add(stack,Label("按当前平台说明：每次呼叫 30 积分（约 ¥0.30），由你的 PushPlus 账户承担。\n平台绑定手机号；软件不收集号码。绑定与余额需到平台确认。",9,Muted));
            var limits=Row();limits.Controls.Add(Label("每日最多",9,Ink));limits.Controls.Add(Daily);limits.Controls.Add(Label("次；冷却",9,Ink));limits.Controls.Add(Cooldown);limits.Controls.Add(Label("分钟",9,Ink));Add(stack,limits);
            TestVoice=Button("测试电话 · 可能收费",async delegate{await SendTest("voice");});Add(stack,TestVoice);
            costStatus=Label("",9,Muted);Add(stack,costStatus);voiceSourceStatus=Label(runtime.VoiceSourceStatus,9,Muted);Add(stack,voiceSourceStatus);
            Add(stack,Label("提醒规则",12,Cyan));var thresholdRow=Row();thresholdRow.Controls.Add(Label("周额度低于",9,Ink));thresholdRow.Controls.Add(Threshold);thresholdRow.Controls.Add(Label("% 时微信提醒（独立于 HUD 低额度状态）",9,Ink));Add(stack,thresholdRow);
            Add(stack,FiveHour);Add(stack,Weekly);Add(stack,Recovery);
            Add(stack,Label("最近发送结果",12,Cyan));lastResult=Label("尚未发送",9,Ink);Add(stack,lastResult);
            Add(stack,Label("“已受理”不等于手机送达或接听；单次请求结果未知不重发；已明确开启的双响仍可能发第二通。",9,Muted));
            Add(stack,Label("云端与模拟",12,Cyan));cloudSourceStatus=Label(runtime.CloudStatus,9,Muted);Add(stack,cloudSourceStatus);
            Simulation=Button("运行模拟全流程 · 不发真实消息",async delegate{if(busy)return;busy=true;try{info(await NotificationRuntime.SimulateAsync());}catch{info("模拟未完成，请检查测试目录权限。");}finally{busy=false;}});Add(stack,Simulation);
            Add(stack,Label("本机额度采集需要电脑运行；云端TIBO与失联提醒可独立运行。\nPushPlus电话可能无法拨通；已受理不等于响铃，重要事件请同时查看微信。",9,Muted));
            initializing=true;var o=runtime.Options;Wechat.Checked=o.WechatEnabled;Voice.Checked=o.VoiceEnabled;VoiceGlobal.Checked=o.VoiceGlobalResetEnabled;VoiceGame.Checked=o.VoiceGameEnabled;GameWatch.Checked=o.GameWatchEnabled;CloudWatch.Checked=o.CloudWatchEnabled;Daily.Value=o.VoiceDailyMax;Cooldown.Value=o.VoiceCooldownMinutes;Threshold.Value=(decimal)o.WeeklyThreshold;FiveHour.Checked=o.FiveHourEnabled;Weekly.Checked=o.WeeklyRecoveryEnabled;Recovery.Checked=o.RecoveryEnabled;initializing=false;
            initializing=true;TiboDouble.Checked=o.TiboDoubleCallEnabled;VoiceReport.Checked=o.VoiceStatusWechatEnabled;ClawBot.Checked=o.ClawBotEnabled;CloudQuota.Checked=o.CloudQuotaSnapshotEnabled;CloudTibo.Checked=o.CloudTiboEnabled;CloudVoice.Checked=o.CloudEmergencyVoiceEnabled;initializing=false;
            CloudVoice.CheckedChanged+=delegate{if(CloudVoice.Checked&&!initializing&&!confirm("云端将保存加密的PushPlus发送凭据，按现有紧急范围拨打电话。\n每通可能扣30积分；TIBO双响最多60积分。电脑失联不拨号。\n只有可信原文核验通过的未来重置预告、已确认掉线事件可拨号。\n确认启用云端电话？"))CloudVoice.Checked=false;};
            TiboDouble.CheckedChanged+=delegate{if(TiboDouble.Checked&&!initializing){if(!confirm("仅可信TIBO全局重置预告计划拨两通，至少间隔90秒。\n第一通是否接听、拒接或失败目前不能可靠识别，第二通仍可能拨出。\n每通可能扣30积分，两通最多60积分（约¥0.60）；不保证挂断退款。\n游戏仍为一通；每日上限至少设为2，两通均占次数。\n确认使用TIBO双响？")){TiboDouble.Checked=false;return;}if(Daily.Value<2)Daily.Value=2;}};
            Voice.CheckedChanged+=delegate{if(Voice.Checked&&!initializing&&!confirm("开启后，按勾选范围：可信的TIBO全局重置预告，或本机确认的梦幻西游掉线弹窗，可自动呼叫。\n每次约 ¥0.30，由你的 PushPlus 账户扣费，需先绑定手机号并准备积分。\n两类共享次数和冷却；单次请求不重发，TIBO双响另行设置；测试也计入。\nTIBO可信云源尚未启用；第三方推测、重置卡及电脑失联不拨打。\n\n确认允许启用电话规则？"))Voice.Checked=false;};
            refresh.Tick+=delegate{UpdateStatus();};refresh.Start();UpdateStatus();
        }
        private Label Label(string text,float size,Color color){return new Label{Text=text,AutoSize=true,MaximumSize=new Size(470,0),Font=new Font("Segoe UI",size),ForeColor=color,BackColor=Color.Transparent,Margin=new Padding(0,6,0,5)};}
        private static FlowLayoutPanel Row(){return new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Fill,WrapContents=true,Margin=new Padding(0,3,0,3)};}
        private static void Add(TableLayoutPanel p,Control c){c.Margin=new Padding(c.Margin.Left,c.Margin.Top,c.Margin.Right,c.Margin.Bottom);p.Controls.Add(c,0,p.RowCount++);}
        private Button Button(string text,Action action){var b=new Button{Text=text,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,MinimumSize=new Size(130,31),BackColor=Card,ForeColor=Ink,FlatStyle=FlatStyle.Flat,Margin=new Padding(0,3,8,3),Padding=new Padding(8,3,8,3)};b.FlatAppearance.BorderColor=Color.FromArgb(64,89,111);b.Click+=delegate{action();};return b;}
        internal bool Apply(){try{runtime.SaveOptions(new NotificationOptions{WechatEnabled=Wechat.Checked,VoiceEnabled=Voice.Checked,VoiceGlobalResetEnabled=VoiceGlobal.Checked,VoiceGameEnabled=VoiceGame.Checked,TiboDoubleCallEnabled=TiboDouble.Checked,VoiceStatusWechatEnabled=VoiceReport.Checked,ClawBotEnabled=ClawBot.Checked,CloudQuotaSnapshotEnabled=CloudQuota.Checked,CloudTiboEnabled=CloudTibo.Checked,CloudEmergencyVoiceEnabled=CloudVoice.Checked,GameWatchEnabled=GameWatch.Checked,CloudWatchEnabled=CloudWatch.Checked,FiveHourEnabled=FiveHour.Checked,WeeklyRecoveryEnabled=Weekly.Checked,RecoveryEnabled=Recovery.Checked,VoiceDailyMax=(int)Daily.Value,VoiceCooldownMinutes=(int)Cooldown.Value,WeeklyThreshold=(double)Threshold.Value});return true;}catch{info("消息设置未保存，请检查本地目录权限。");return false;}}
        internal async Task<NoticeResult> SendTest(string channel){
            if(busy)return NoticeResult.Fail("rate",false);
            if(channel=="clawbot"&&!runtime.HasClawPairing){info("请先由作者完成本机云端配对和ClawBot扫码连接。");return NoticeResult.Fail("clawbot",false);}if(channel!="clawbot"&&!runtime.HasToken){info("请先安全保存 PushPlus 消息 Token。");return NoticeResult.Fail("config",false);}
            if(channel=="voice"&&!confirm("将向你在 PushPlus 绑定的手机发起一次测试电话。\n可能扣减 30 积分（约 ¥0.30）；即使软件超时也不会自动重拨。\n测试占用每日次数及冷却。确认拨打？"))return NoticeResult.Fail("confirm",false);
            if(!Apply())return NoticeResult.Fail("storage",false);
            busy=true;TestWechat.Enabled=TestVoice.Enabled=TestClawBot.Enabled=false;
            try{var result=await runtime.TestAsync(channel,channel=="voice");info(NoticeText.Status(result.Status)+(result.Error==null?"":"\n"+NoticeText.Error(result.Error)));UpdateStatus();return result;}
            catch{info("请求结果未知，请到 PushPlus 核对，勿重复拨打。");return new NoticeResult{Status="unknown",Error="network"};}
            finally{busy=false;if(!IsDisposed)TestWechat.Enabled=TestVoice.Enabled=TestClawBot.Enabled=true;}
        }
        internal void UpdateStatus(){if(IsDisposed)return;tokenStatus.Text=runtime.HasToken?"消息 Token 已加密保存；这里只显示配置状态。":"尚未配置消息 Token。";watchStatus.Text=runtime.Watch.GameStatus+"\n"+runtime.Watch.CloudStatus;voiceSourceStatus.Text=runtime.VoiceSourceStatus;cloudSourceStatus.Text=runtime.CloudStatus;costStatus.Text="今日电话尝试："+runtime.Engine.CallsToday()+" 次 · 本机预估 ¥"+(runtime.Engine.CallsToday()*.3).ToString("0.00")+"；不等于平台实际扣费。";var rows=runtime.Engine.Records();lastResult.Text=!runtime.Engine.StorageSafe?NoticeText.Error("storage"):rows.Length==0?"尚未发送":NoticeTime.Show(rows[0].UpdatedAt)+" · "+(rows[0].Channel=="voice"?"电话":rows[0].Channel=="clawbot"?"ClawBot":"微信")+"\n"+NoticeText.Status(rows[0].Status)+(rows[0].Error==null?"":"\n"+NoticeText.Error(rows[0].Error));}
        protected override void Dispose(bool disposing){if(disposing){refresh.Stop();refresh.Dispose();}base.Dispose(disposing);}
    }
}


