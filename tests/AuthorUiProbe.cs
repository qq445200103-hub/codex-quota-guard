using System;
using System.Linq;
using System.Windows.Forms;
using System.Net;
internal static class AuthorUiProbe {
 [STAThread]public static int Main(){Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;bool success=false;using(var window=new AuthorWindow())using(var timer=new Timer{Interval=300}){
  DateTime start=DateTime.UtcNow;window.Shown+=delegate{window.Controls.OfType<Button>().Single(b=>b.Text=="刷新数量").PerformClick();timer.Start();};
  timer.Tick+=delegate{var summary=window.Controls.OfType<Label>().FirstOrDefault(l=>l.Text.StartsWith("未使用 "));if(summary!=null){var grid=window.Controls.OfType<DataGridView>().Single();success=grid.Rows.Count>=2 && grid.Rows.Cast<DataGridViewRow>().Any(r=>r.Cells["activatedAt"].Value!=null&&r.Cells["deviceHash"].Value!=null);Console.WriteLine("PASS authenticated author UI refresh: "+summary.Text+"; anonymous binding displayed="+success);timer.Stop();window.Close();}else if((DateTime.UtcNow-start).TotalSeconds>40){timer.Stop();window.Close();}};window.ShowDialog();}return success?0:1;}
}
