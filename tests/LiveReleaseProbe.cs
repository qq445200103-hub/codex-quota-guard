using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Drawing;
using System.Drawing.Imaging;
using CodexRateMonitorNative;
internal static class LiveReleaseProbe {
 private static HttpClient http;private static AuthorConfig config;
 private static async Task<string> Admin(string path,object data){using(var request=new HttpRequestMessage(HttpMethod.Post,new Uri(new Uri(config.Url),path))){request.Headers.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",config.Token);request.Content=new StringContent(AuthorVault.Json.Serialize(data),Encoding.UTF8,"application/json");using(var response=await http.SendAsync(request)){if(!response.IsSuccessStatusCode)throw new Exception("admin status "+(int)response.StatusCode);return await response.Content.ReadAsStringAsync();}}}
 private sealed class Batch{public System.Collections.Generic.List<CodeItem> items {get;set;}}
 private static async Task<HttpStatusCode> Redeem(string code,string device){using(var content=new StringContent(AuthorVault.Json.Serialize(new{code=code,deviceHash=device}),Encoding.UTF8,"application/json"))using(var response=await http.PostAsync(new Uri(new Uri(config.Url),"activate"),content))return response.StatusCode;}
 [STAThread]public static int Main(){try{
  ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;config=AuthorVault.Load<AuthorConfig>("author-credentials.bin");if(config==null)throw new Exception("No protected author credentials");http=new HttpClient{Timeout=TimeSpan.FromSeconds(25)};
  var items=AuthorVault.Json.Deserialize<Batch>(Admin("admin/create",new{count=2}).GetAwaiter().GetResult()).items;
  Console.WriteLine("PASS live authenticated code generation (codes hidden)");
  var inventory=AuthorVault.Load<System.Collections.Generic.List<CodeItem>>("activation-codes.bin")??new System.Collections.Generic.List<CodeItem>();inventory.AddRange(items);AuthorVault.Save("activation-codes.bin",inventory);
  var results=Task.WhenAll(Redeem(items[1].code,new string('a',64)),Redeem(items[1].code,new string('b',64))).GetAwaiter().GetResult();
  if(results.Count(s=>s==HttpStatusCode.OK)!=1||results.Count(s=>s==HttpStatusCode.Conflict)!=1)throw new Exception("live atomic binding");
  Console.WriteLine("PASS live simultaneous HTTPS redemption: one device accepted");
  Admin("admin/revoke",new{id=items[1].id,reason="0.1.3 并发测试完成；非销售码"}).GetAwaiter().GetResult();items[1].status="revoked";
  string device=DeviceIdentity.Get();var store=new LicenseStore(Path.Combine(LocalStore.Root,"license.bin"));
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  using(var window=new FirstRunWindow(device,store))using(var timer=new System.Windows.Forms.Timer{Interval=350}){
   DateTime started=DateTime.UtcNow;bool submitted=false;
   window.Shown+=delegate{timer.Start();};
   timer.Tick+=delegate{
    if(!submitted){Capture(window,"work/activation-live-empty.png");window.Controls.OfType<TextBox>().Single().Text=items[0].code;window.Controls.OfType<Button>().Single(b=>b.Text=="激活并绑定本机").PerformClick();submitted=true;return;}
    var enter=window.Controls.OfType<Button>().Single(b=>b.Text=="打开 HUD");
    if(enter.Visible&&enter.Enabled){Capture(window,"work/environment-live.png");foreach(var label in window.Controls.OfType<Label>().Where(l=>l.Text.StartsWith("✓")||l.Text.StartsWith("✕")))Console.WriteLine(label.Text);timer.Stop();enter.PerformClick();}
    else if((DateTime.UtcNow-started).TotalSeconds>70){timer.Stop();window.Close();}
   };
   if(window.ShowDialog()!=DialogResult.OK||!LicenseVerifier.Verify(store.Load(),device,ActivationTrust.PublicKey))throw new Exception("real activation window did not save valid license");
  }
  var restored=ActivationClient.Activate(items[0].code,device).GetAwaiter().GetResult();if(restored.Status!="success")throw new Exception("live restore failed");
  Console.WriteLine("PASS live Windows activation, signed offline credential and same-device restore");
  items[0].status="active";AuthorVault.Save("activation-codes.bin",inventory);http.Dispose();return 0;
 }catch(Exception e){Console.WriteLine("FAIL "+e.Message);return 1;}}
 private static void Capture(Form window,string path){using(var bitmap=new Bitmap(window.Width,window.Height))using(var graphics=Graphics.FromImage(bitmap)){graphics.CopyFromScreen(window.Location,Point.Empty,window.Size);bitmap.Save(path,ImageFormat.Png);}}
}
