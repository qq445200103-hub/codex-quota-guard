using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using CodexRateMonitorNative;

internal static class HudTests
{
    internal static void Run()
    {
        var old = LocalStore.Json.Deserialize<GuardSettings>("{\"ColorScheme\":\"星雾轻透\",\"Opacity\":0.87,\"Scale\":1.25,\"FontSize\":12.5,\"Stars\":false,\"RapidDropPoints\":4,\"TiboEnabled\":false}");
        old.Normalize();
        GuardTests.Check(old.ColorScheme == "星雾轻透" && old.AdaptiveFallbackScheme == "星雾轻透" && old.AnchorCorner == "右上角" && old.Opacity == .87 && old.Scale == 1.25 && old.FontSize == 12.5 && !old.Stars && old.RapidDropPoints == 4 && !old.TiboEnabled, "hud-old-config-compatible");
        var unknown = new GuardSettings { ColorScheme = "unknown", AdaptiveFallbackScheme = "unknown" }; unknown.Normalize();
        GuardTests.Check(unknown.ColorScheme == "星际霓虹" && unknown.AdaptiveFallbackScheme == "星际霓虹", "hud-invalid-theme-safe-default");
        var q = new RateSnapshot { Primary = new WindowUsage { UsedPercent = 28, ResetsAt = 1791694800 }, Secondary = new WindowUsage { UsedPercent = 88, ResetsAt = 1792070400 } };
        var d = new HudData { Quota = q, ResetCount = 3, TiboTitle = "TIBO 情报 · 来源冲突", TiboDetail = "公开消息不一致，等待确认。本账户尚未确认重置。", Advice = "正常使用，先核对原始来源", FetchedAt = DateTimeOffset.UtcNow };
        foreach (string theme in new[] { "星际霓虹", "星雾轻透", "星空自适应", "清晰对比", "蓝晶面板", "月白面板" }) foreach (HudTone tone in Enum.GetValues(typeof(HudTone))) foreach (float scale in new[] { 1f, 1.25f, 1.5f }) {
            var config = new GuardSettings { ColorScheme = theme };
            d.Tone = tone;
            string before = LocalStore.Json.Serialize(d);
            using (var bitmap = StarHud.Render(d, config, scale, HudBackdrop.Uniform(false))) {
                bool margins = bitmap.Width == (int)(StarHud.LogicalWidth * scale) && bitmap.Height == (int)(StarHud.LogicalHeight * scale);
                for (int y = 0; y < bitmap.Height; y++) margins &= bitmap.GetPixel(0, y).A == 0 && bitmap.GetPixel(bitmap.Width - 1, y).A == 0;
                for (int x = 0; x < bitmap.Width; x++) margins &= bitmap.GetPixel(x, 0).A == 0 && bitmap.GetPixel(x, bitmap.Height - 1).A == 0;
                GuardTests.Check(margins && before == LocalStore.Json.Serialize(d), "hud-transparent-no-crop-data-immutable-" + theme + "-" + tone + "-" + scale);
            }
        }
        var adaptive = new GuardSettings { ColorScheme = "星空自适应", AdaptiveFallbackScheme = "星雾轻透" };
        var dark = new HudPalette(adaptive, HudBackdrop.Uniform(false)); var light = new HudPalette(adaptive, HudBackdrop.Uniform(true));
        foreach (HudTone tone in Enum.GetValues(typeof(HudTone))) {
            Color a = dark.State(tone, 44), b = light.State(tone, 44);
            bool hue = tone == HudTone.Green ? a.G > a.R && b.G > b.R : tone == HudTone.Red ? a.R > a.G && b.R > b.G : tone == HudTone.Yellow ? a.R > a.B && b.R > b.B : Math.Abs(a.R - a.G) < 15 && Math.Abs(b.R - b.G) < 15;
            GuardTests.Check(hue && HudPalette.Luminance(a) > HudPalette.Luminance(b) && Contrast(a, Color.FromArgb(14, 20, 34)) >= 4.5 && Contrast(b, Color.White) >= 4.5, "hud-adaptive-state-hue-and-contrast-" + tone);
        }
        d.Tone = HudTone.Green;
        using (var a = StarHud.Render(d, adaptive, 1)) using (var b = StarHud.Render(d, new GuardSettings { ColorScheme = "星雾轻透" }, 1))
            GuardTests.Check(Equal(a, b), "hud-sampling-failure-user-theme-fallback");
        using (var a = StarHud.Render(d, new GuardSettings { Stars = false }, 1)) using (var b = StarHud.Render(d, new GuardSettings { Stars = true }, 1))
            GuardTests.Check(!Equal(a, b) && a.GetPixel(15, 31).A == 0, "hud-star-orbit-toggle");
        var previewConfig = new GuardSettings(); int previews = 0;
        using (var panel = new HudAppearancePanel(previewConfig, delegate { previews++; })) {
            panel.Theme.SelectedItem = "星雾轻透"; panel.Theme.SelectedItem = "星空自适应";
            panel.OpacitySlider.Value = 75; panel.ScaleSlider.Value = 125; panel.FontSizeBox.Value = 12; panel.StarsBox.Checked = false;
            GuardTests.Check(previews >= 6 && panel.Fallback.Enabled && previewConfig.ColorScheme == "星空自适应" && previewConfig.AdaptiveFallbackScheme == "星雾轻透" && previewConfig.Opacity == .75 && previewConfig.Scale == 1.25 && previewConfig.FontSize == 12 && !previewConfig.Stars, "hud-appearance-immediate-preview-controls");
            panel.Theme.SelectedItem = "清晰对比"; panel.Corner.SelectedItem = "左上角";
            var roundTrip=LocalStore.Json.Deserialize<GuardSettings>(LocalStore.Json.Serialize(previewConfig));roundTrip.Normalize();
            GuardTests.Check(roundTrip.ColorScheme=="清晰对比" && roundTrip.AdaptiveFallbackScheme=="清晰对比" && roundTrip.AnchorCorner=="左上角" && panel.Fallback.SelectedItem.ToString()=="清晰对比", "hud-contrast-and-position-preview-persist");
        }
        var area = new Rectangle(-1920, 100, 1920, 1040); var size = new Size(324, 268);
        var position = new GuardSettings { AnchorCorner="左上角", RightOffset=24, TopOffset=24 };
        foreach(float dpi in new[]{1f,1.25f,1.5f}) {
            var p=StarHud.Position(area,size,position,dpi);
            GuardTests.Check(p.X==area.Left+(int)(24*dpi) && p.Y==area.Top+(int)(24*dpi),"hud-left-position-dpi-"+dpi);
        }
        position.AnchorCorner="右上角";var right=StarHud.Position(area,size,position,1);
        GuardTests.Check(right.X==area.Right-size.Width-24 && right.Y==area.Top+24,"hud-right-position-compatible");
        position.AnchorCorner="左上角";position.RightOffset=4000;position.TopOffset=4000;var bounded=StarHud.Position(area,size,position,1.5f);
        GuardTests.Check(bounded.X==area.Right-size.Width && bounded.Y==area.Bottom-size.Height,"hud-position-clamped-to-working-area");
        var contrast=new GuardSettings{ColorScheme="清晰对比",Stars=false};contrast.Normalize();
        var palette=new HudPalette(contrast,null);
        GuardTests.Check(palette.HighContrast&&palette.Outline&&palette.Text(100,false).R==255&&palette.State(HudTone.Red,44).R>palette.State(HudTone.Red,44).G,"hud-contrast-readable-colors-preserve-red-state");
        using(var bitmap=StarHud.Render(d,contrast,1)){
            int darkEdge=0;for(int y=10;y<72;y++)for(int x=75;x<270;x++){Color pixel=bitmap.GetPixel(x,y);if(pixel.A>90&&pixel.R<70&&pixel.G<70&&pixel.B<70)darkEdge++;}
            GuardTests.Check(darkEdge>50&&bitmap.GetPixel(5,5).A==0,"hud-contrast-has-text-edge-and-transparent-background");
        }
        foreach(string theme in new[]{"蓝晶面板","月白面板"}) {
            var config=new GuardSettings{ColorScheme=theme,Stars=false};config.Normalize();
            var panelPalette=new HudPalette(config,null);
            foreach(HudTone tone in Enum.GetValues(typeof(HudTone))) {
                var color=panelPalette.State(tone,44);
                bool hue=tone==HudTone.Green?color.G>color.R:tone==HudTone.Red?color.R>color.G:tone==HudTone.Yellow?color.R>color.B:Math.Abs(color.R-color.G)<20;
                GuardTests.Check(hue&&Contrast(color,panelPalette.PanelTop)>=4.5,"hud-panel-state-semantics-and-contrast-"+theme+"-"+tone);
            }
            using(var bitmap=StarHud.Render(d,config,1))GuardTests.Check(bitmap.GetPixel(10,140).A>200&&bitmap.GetPixel(0,140).A==0,"hud-panel-surface-with-transparent-edges-"+theme);
            var saved=LocalStore.Json.Deserialize<GuardSettings>(LocalStore.Json.Serialize(config));saved.Normalize();
            GuardTests.Check(saved.ColorScheme==theme&&saved.AdaptiveFallbackScheme==theme&&saved.AnchorCorner=="右上角","hud-panel-settings-compatible-"+theme);
            using(var panel=new HudAppearancePanel(config,delegate{})){
                panel.Theme.SelectedItem="星空自适应";panel.Fallback.SelectedItem=theme;config.Normalize();
                GuardTests.Check(config.AdaptiveFallbackScheme==theme&&panel.Fallback.SelectedItem!=null,"hud-panel-adaptive-fallback-selectable-"+theme);
            }
        }
        using (var bitmap = StarHud.Render(new HudData(), adaptive, 1)) GuardTests.Check(bitmap.GetPixel(90, 96).A < 80, "hud-unknown-quota-has-no-filled-progress");
        using (var bitmap = StarHud.Render(d, new GuardSettings { Stars = false }, 1))
            GuardTests.Check(bitmap.GetPixel(100,96).A > bitmap.GetPixel(138,96).A && bitmap.GetPixel(86,122).A > bitmap.GetPixel(100,122).A, "hud-two-bars-follow-real-remaining-ratios");
        SummaryChecks();
        LatestPostChecks();
        LanguageChecks();
        ResetContextChecks();
        BeijingDeadlineChecks();
    }
    private static void SummaryChecks()
    {
        var now=DateTimeOffset.Parse("2026-10-22T10:00:00Z");
        var item=TiboParser.Classify("Day 15/ Nevermind, we're still cooking... and reset. Enjoy.","regular",now,"Codex Resets","","https://x.com/thsottiaux/status/2112432076767289678","");
        var snapshot=new TiboSnapshot{Stale=false,CollectedAt=now.ToString("o"),Events=new List<TiboEvent>{item}};
        var data=new HudData{Tone=HudTone.Green,Advice="按真实额度安排任务"};
        string before=LocalStore.Json.Serialize(snapshot);
        TiboPresentation.Apply(data,snapshot,new ResetVerifier(),true,now);
        GuardTests.Check(TiboHudSummary.MentionsQuota(data.TiboSummary)&&data.TiboSummary.Contains("本机")&&data.Tone==HudTone.Green&&before==LocalStore.Json.Serialize(snapshot),"hud-summary-keeps-source-evidence-account-boundary-and-state");
        snapshot.CollectedAt=now.AddHours(-2).ToString("o");TiboPresentation.Apply(data,snapshot,new ResetVerifier(),true,now);
        GuardTests.Check(data.TiboSummary.Contains("更新延迟")&&!TiboHudSummary.MentionsQuota(data.TiboSummary),"hud-summary-stale-data-not-shown-as-new-announcement");
        TiboPresentation.Apply(data,snapshot,new ResetVerifier(),false,now);
        GuardTests.Check(!TiboHudSummary.MentionsQuota(data.TiboSummary)&&data.Advice.Contains("额度"),"hud-summary-red-rule-does-not-match-advice-or-other-quota-rows");
        item.Type=TiboEventType.Scheduled;item.Kind="global";item.ExplicitTime=true;item.ScheduledAt="2026-10-22T12:00:00Z";
        GuardTests.Check(TiboHudSummary.Summarize(item,now).Contains("北京时间10月22日 20:00"),"hud-summary-announced-time-displays-beijing");
        foreach(string theme in new[]{"星际霓虹","星雾轻透","星空自适应","清晰对比","蓝晶面板","月白面板"})foreach(float scale in new[]{1f,1.25f,1.5f}){
            var settings=new GuardSettings{ColorScheme=theme,Stars=false};var plain=new HudData{Tone=HudTone.Green,TiboSummary="Pro套餐已包含此功能，不消耗每周额度。",TiboResetUrgent=false};
            using(var normal=StarHud.Render(plain,settings,scale,HudBackdrop.Uniform(false))){
                plain.TiboSummary="消息称额度已重置，到账以本机为准。";
                plain.TiboResetUrgent=true;
                using(var quota=StarHud.Render(plain,settings,scale,HudBackdrop.Uniform(false))){
                    int normalRed=0,quotaRed=0;bool outsideUnchanged=true;
                    for(int y=0;y<quota.Height;y++)for(int x=0;x<quota.Width;x++){
                        if(y>=174*scale&&y<223*scale){var a=normal.GetPixel(x,y);var b=quota.GetPixel(x,y);if(a.A>80&&a.R>a.G*1.3&&a.R>a.B*1.2)normalRed++;if(b.A>80&&b.R>b.G*1.3&&b.R>b.B*1.2)quotaRed++;}
                        else outsideUnchanged&=normal.GetPixel(x,y)==quota.GetPixel(x,y);
                    }
                    GuardTests.Check(normalRed==0&&quotaRed>20&&outsideUnchanged&&plain.Tone==HudTone.Green,"hud-verified-reset-only-red-no-quota-keyword-false-alarm-"+theme+"-"+scale);
                }
            }
        }
    }
    private static void LatestPostChecks()
    {
        var now=DateTimeOffset.Parse("2026-10-22T03:00:00Z");
        var post=new TiboPublicPost{Id="2113029854417600834",Author="thsottiaux",OriginalUrl="https://x.com/thsottiaux/status/2113029854417600834",PublishedAt="2026-10-21T22:09:10Z",Text="Fully included in the Pro plan, doesn't draw on your weekly usage."};
        var feed=new TiboPublicFeed{Ok=true,SchemaVersion=1,Scope="public_profile_and_latest_thread",SourceStatus="ok",LastSuccessAt=now.ToString("o"),Post=post};
        var parsed=TiboPublicFeed.Parse(LocalStore.Json.Serialize(feed),now);
        var wire=TiboPublicFeed.Parse("{\"ok\":true,\"schemaVersion\":1,\"scope\":\"public_profile_and_latest_thread\",\"sourceStatus\":\"ok\",\"lastSuccessAt\":\"2026-10-22T03:00:00Z\",\"post\":{\"id\":\"2113029854417600834\",\"author\":\"thsottiaux\",\"originalUrl\":\"https://x.com/thsottiaux/status/2113029854417600834\",\"publishedAt\":\"2026-10-21T22:09:10.146Z\",\"text\":\"Fully included in the Pro plan, doesn't draw on your weekly usage.\"}}",now);
        GuardTests.Check(wire.Post.Id==post.Id&&wire.Summary(true,now).Contains("不消耗"),"latest-post-real-camelcase-server-contract-parses");
        string summary=parsed.Summary(true,now);
        GuardTests.Check(summary.Contains("10/22 06:09")&&summary.Contains("不消耗每周额度")&&!summary.Contains("重置")&&TiboHudSummary.MentionsQuota(summary),"latest-post-summary-keeps-negative-meaning-and-real-beijing-post-time");
        GuardTests.Check(TiboParser.Classify(post.Text,"unknown",now,"","",post.OriginalUrl,"").Type==TiboEventType.None,"ordinary-usage-post-is-not-reset-alert");
        GuardTests.Check(parsed.Summary(true,now.AddMinutes(6)).Contains("更新延迟")&&!parsed.Summary(true,now.AddMinutes(6)).Contains("已重置"),"latest-post-stale-cache-cannot-be-shown-as-current-reset");
        GuardTests.Check(new TiboPublicFeed().Summary(true,now).Contains("尚未取得")&&parsed.Summary(false,now).Contains("已关闭"),"latest-post-no-reset-tracker-fallback-and-disable-respected");
        post.OriginalUrl="https://other.example/";bool rejected=false;
        try{TiboPublicFeed.Parse(LocalStore.Json.Serialize(feed),now);}catch(FormatException){rejected=true;}
        GuardTests.Check(rejected,"latest-post-foreign-original-link-rejected");
        GuardTests.Check(TiboHudSummary.SummarizePost("Something unrecognized").Contains("暂无中文摘要")&&!TiboHudSummary.SummarizePost("Something unrecognized").Contains("重置"),"latest-unknown-english-is-not-guessed-as-announcement");
    }
    private static void LanguageChecks()
    {
        var old=LocalStore.Json.Deserialize<GuardSettings>("{\"ColorScheme\":\"星雾轻透\",\"Opacity\":0.87,\"TiboEnabled\":true,\"RapidDropPoints\":4}");old.Normalize();
        GuardTests.Check(old.TiboLanguage=="中文"&&old.ColorScheme=="星雾轻透"&&old.Opacity==.87&&old.RapidDropPoints==4,"tibo-language-old-settings-default-chinese-without-changing-other-preferences");
        var copy=LocalStore.Json.Deserialize<GuardSettings>(LocalStore.Json.Serialize(old));int changes=0;
        using(var panel=new HudAppearancePanel(copy,delegate{changes++;})){
            GuardTests.Check(panel.TiboLanguage.Items.Count==2&&(string)panel.TiboLanguage.SelectedItem=="中文","tibo-language-dropdown-discoverable-and-default-chinese");
            panel.TiboLanguage.SelectedItem="原文";
            var restored=LocalStore.Json.Deserialize<GuardSettings>(LocalStore.Json.Serialize(copy));restored.Normalize();
            GuardTests.Check(changes==1&&copy.TiboLanguage=="原文"&&restored.TiboLanguage=="原文","tibo-language-selection-previews-and-survives-settings-roundtrip");
            var mirror=typeof(GuardContext).GetMethod("CopyAppearance",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
            var live=new GuardSettings();mirror.Invoke(null,new object[]{copy,live});
            bool preview=live.TiboLanguage=="原文";mirror.Invoke(null,new object[]{old,live});
            GuardTests.Check(preview&&live.TiboLanguage=="中文","tibo-language-unsaved-dialog-close-restores-previous-choice");
        }
        var now=DateTimeOffset.Parse("2026-10-22T07:00:00Z");
        var feed=new TiboPublicFeed{Ok=true,SchemaVersion=1,Scope="public_profile_and_latest_thread",SourceStatus="ok",LastSuccessAt=now.ToString("o"),Post=new TiboPublicPost{Id="2113162413008884099",Text="Lands tomorrow before 10am PST.",Author="thsottiaux",OriginalUrl="https://x.com/thsottiaux/status/2113162413008884099",PublishedAt="2026-10-22T06:55:54.577Z"}};
        string before=LocalStore.Json.Serialize(feed),chinese=feed.Summary(true,now,"中文"),english=feed.Summary(true,now,"原文");
        GuardTests.Check(chinese.Contains("原帖预告明天上午10点前推出（PST）")&&!chinese.Contains("重置")&&!chinese.Contains("额度")&&!chinese.Contains("Lands"),"tibo-language-launch-translation-preserves-zone-and-does-not-invent-reset");
        GuardTests.Check(english.Contains("Lands tomorrow before 10am PST.")&&english.Contains("14:55")&&before==LocalStore.Json.Serialize(feed),"tibo-language-original-mode-keeps-source-and-published-time-immutable");
        GuardTests.Check(feed.Summary(true,now.AddMinutes(6),"原文").Contains("更新延迟")&&feed.Summary(false,now,"原文").Contains("已关闭"),"tibo-language-choice-cannot-hide-stale-or-disabled-status");
        GuardTests.Check(TiboHudSummary.SummarizePost("Lands tomorrow before 12am PST.").Contains("凌晨0点")&&TiboHudSummary.SummarizePost("Lands today before 12pm UTC.").Contains("中午12点")&&!TiboHudSummary.SummarizePost("Lands tomorrow before 25am PST.").Contains("25点"),"tibo-language-clock-boundaries-and-invalid-times-are-not-mistranslated");
        GuardTests.Check(TiboHudSummary.SummarizePost("Not a reset.").Contains("不是额度重置")&&TiboHudSummary.OriginalPost("Not a reset.").Contains("Not a reset."),"tibo-language-reset-negation-preserved-in-both-modes");
    }
    private static void ResetContextChecks()
    {
        var now=DateTimeOffset.Parse("2026-10-22T08:00:00Z");
        var feed=new TiboPublicFeed{Ok=true,SchemaVersion=1,Scope="public_profile_and_latest_thread",SourceStatus="ok",LastSuccessAt=now.ToString("o"),Post=new TiboPublicPost{Id="2113162413008884099",Text="Lands tomorrow before 10am PST.",Author="thsottiaux",OriginalUrl="https://x.com/thsottiaux/status/2113162413008884099",PublishedAt="2026-10-22T06:55:54.577Z"}};
        var data=new HudData{Tone=HudTone.Green,Advice="正常使用"};feed.ApplyDisplay(data,true,now,"中文");
        GuardTests.Check(!data.TiboResetUrgent&&!data.TiboSummary.Contains("额度重置"),"hud-isolated-lands-reply-does-not-turn-red");
        feed.ResetEvidence=new TiboResetEvidence{Verified=true,Kind="announced",Upcoming=true,ContextUrl="https://x.com/thsottiaux/status/2113162277688070445",ContextText="Day 17/ it is reset day today.",DeadlineEarliest="2026-10-22T17:00:00Z",DeadlineLatest="2026-10-22T18:00:00Z"};
        var wire=TiboPublicFeed.Parse(LocalStore.Json.Serialize(feed),now);wire.ApplyDisplay(data,true,now,"中文");
        GuardTests.Check(data.TiboResetUrgent&&data.TiboSummary.Contains("额度重置预告")&&data.Advice.Contains("已核验重置预告")&&data.Tone==HudTone.Green,"hud-confirmed-parent-context-drives-urgent-advice-without-changing-quota-state");
        wire.ApplyDisplay(data,true,now,"原文");GuardTests.Check(data.TiboResetUrgent&&data.TiboSummary.Contains("已核验重置预告"),"hud-verified-reset-highlight-independent-of-display-language");
        wire.ResetEvidence.Kind="banked";GuardTests.Check(!wire.IsResetUrgent(true,now),"hud-reset-cards-never-global-reset-urgent");
        wire.ResetEvidence.Kind="completed";GuardTests.Check(!wire.IsResetUrgent(true,now),"hud-completed-reset-never-upcoming-urgent");
        wire.ApplyDisplay(data,true,now,"中文");GuardTests.Check(data.TiboSummary.Contains("宣布额度重置完成")&&data.Advice.Contains("已宣布重置完成")&&!data.TiboResetUrgent,"hud-verified-completion-shows-chinese-arrival-boundary-without-urgent-red");
        wire.ResetEvidence.Kind="announced";GuardTests.Check(!wire.IsResetUrgent(true,now.AddHours(12)),"hud-expired-reset-deadline-is-not-urgent");
        wire.Post.Text="Fully included in the Pro plan, doesn't draw on your weekly usage.";wire.ResetEvidence=null;wire.ApplyDisplay(data,true,now,"中文");
        GuardTests.Check(data.TiboSummary.Contains("额度")&&!data.TiboResetUrgent,"hud-ordinary-quota-mention-does-not-highlight");
        wire.Post.Text="Day 20/ Rest and reset";wire.ResetHint=new TiboHintEvidence{SourceVerified=true,Reason="review_required"};
        var hinted=TiboPublicFeed.Parse(LocalStore.Json.Serialize(wire),now);hinted.ApplyDisplay(data,true,now,"中文");
        GuardTests.Check(data.TiboSummary.Contains("可能有额度重置线索")&&data.Advice.Contains("待确认")&&!data.TiboResetUrgent&&data.Tone==HudTone.Green,"hud-hint-review-does-not-become-confirmed-red-or-change-quota-state");
        hinted.ApplyDisplay(data,true,now,"原文");GuardTests.Check(data.TiboSummary.Contains("Day 20/")&&data.TiboSummary.Contains("待确认"),"hud-hint-original-retains-review-label");
        GuardTests.Check(!hinted.IsResetHint(false,now)&&!hinted.IsResetHint(true,now.AddMinutes(6))&&hinted.Summary(true,now.AddMinutes(6)).Contains("更新延迟"),"hud-hint-respects-disabled-and-data-age");
        GuardTests.Check(hinted.SourceDescription().Contains("含义待确认，不拨电话"),"hud-hint-source-view-distinguishes-source-check-from-meaning");
        hinted.ResetHint.SourceVerified=false;bool rejected=false;try{TiboPublicFeed.Parse(LocalStore.Json.Serialize(hinted),now);}catch(FormatException){rejected=true;}
        GuardTests.Check(rejected,"hud-unverified-hint-is-rejected");
    }
    private static void BeijingDeadlineChecks()
    {
        var evidence=new TiboResetEvidence{Verified=true,Kind="announced",Upcoming=true,DeadlineEarliest="2026-10-22T17:00:00Z",DeadlineLatest="2026-10-22T18:00:00Z"};
        string before=LocalStore.Json.Serialize(evidence),summary=TiboHudSummary.SummarizeReset("Lands tomorrow before 10am PST.",evidence);
        GuardTests.Check(summary.Contains("北京时间10/23 01:00–02:00前")&&summary.Contains("最晚上限")&&summary.Contains("非到账点")&&!summary.Contains("上午10")&&!summary.Contains("明天"),"hud-reset-deadline-beijing-date-clearly-distinct-from-american-10am");
        GuardTests.Check(before==LocalStore.Json.Serialize(evidence),"hud-time-formatting-never-mutates-alert-evidence-or-deadlines");
        evidence.DeadlineEarliest="2026-10-23T01:00:00+08:00";evidence.DeadlineLatest="2026-10-23T02:00:00+08:00";
        GuardTests.Check(TiboHudSummary.BeijingDeadline(evidence)=="10/23 01:00–02:00","hud-beijing-time-format-independent-of-input-timezone");
        evidence.DeadlineLatest=evidence.DeadlineEarliest;
        GuardTests.Check(TiboHudSummary.BeijingDeadline(evidence)=="10/23 01:00","hud-exact-deadline-does-not-invent-one-hour-range");
        evidence.DeadlineEarliest="2026-12-31T15:30:00Z";evidence.DeadlineLatest="2026-12-31T16:30:00Z";
        GuardTests.Check(TiboHudSummary.BeijingDeadline(evidence)=="12/31 23:30–1/1 00:30","hud-deadline-crossing-midnight-keeps-both-dates");
        evidence.DeadlineEarliest="invalid";
        GuardTests.Check(TiboHudSummary.BeijingDeadline(evidence)==null,"hud-invalid-deadline-is-not-presented-as-beijing-time");
    }
    private static double Contrast(Color a, Color b) { double x = HudPalette.Luminance(a), y = HudPalette.Luminance(b); return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05); }
    private static bool Equal(Bitmap a, Bitmap b) { for (int y = 0; y < a.Height; y++) for (int x = 0; x < a.Width; x++) if (a.GetPixel(x,y) != b.GetPixel(x,y)) return false; return true; }
}
