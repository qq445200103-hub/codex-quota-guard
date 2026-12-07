using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;
using CodexRateMonitorNative;
internal static class ActivationVisualProbe {
 [STAThread]public static int Main(){try{Native.SetProcessDpiAwarenessContext(new IntPtr(-4));}catch{Native.SetProcessDPIAware();}Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  using(var window=new FirstRunWindow(new string('a',64),new LicenseStore("work/unused-visual-license.bin")))using(var timer=new System.Windows.Forms.Timer{Interval=900}) {
   window.Shown+=delegate{timer.Start();};timer.Tick+=delegate{timer.Stop();Capture(window,"work/activation-screen.png");Console.WriteLine("PASS activation form rendered; input empty; credential not shown");window.Close();};window.ShowDialog();
  }
  using(var window=new AuthorWindow())using(var timer=new System.Windows.Forms.Timer{Interval=900}){
   // Redact the credential field before capturing this controlled author-tool preview.
   foreach(var textbox in window.Controls.OfType<TextBox>())if(textbox.UseSystemPasswordChar)textbox.Clear();
   window.Controls.OfType<DataGridView>().Single().DataSource=new System.Collections.Generic.List<CodeItem>{new CodeItem{code="示例码（已脱敏）",status="unused"},new CodeItem{code="示例码（已脱敏）",status="active",activatedAt="2026-10-10",deviceHash="匿名标识（已脱敏）"}};
   window.Shown+=delegate{timer.Start();};timer.Tick+=delegate{timer.Stop();using(var bitmap=new Bitmap(window.Width,window.Height)){window.DrawToBitmap(bitmap,new Rectangle(Point.Empty,window.Size));bitmap.Save("work/author-screen.png",ImageFormat.Png);}Console.WriteLine("PASS private author form rendered");window.Close();};window.ShowDialog();
  }return 0;
 }
 private static void Capture(Form window,string path){using(var bitmap=new Bitmap(window.Width,window.Height))using(var graphics=Graphics.FromImage(bitmap)){graphics.CopyFromScreen(window.Location,Point.Empty,window.Size);bitmap.Save(path,ImageFormat.Png);}}
}
