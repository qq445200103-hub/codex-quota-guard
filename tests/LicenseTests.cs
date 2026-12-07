using System;
using System.IO;
using System.Text;
using System.Net;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using CodexRateMonitorNative;
internal static class LicenseTests {
 private static int passed;
 private static void Check(bool ok,string name){if(!ok)throw new Exception(name);passed++;Console.WriteLine("PASS "+name);}
 [STAThread] public static int Main(){try{
  var json=new JavaScriptSerializer();var fixtures=json.Deserialize<Dictionary<string,object>>(File.ReadAllText("work/license-fixtures.json"));
  string key=(string)fixtures["publicKey"],device=new string('a',64),other=new string('b',64);
  Func<string,SignedLicense> get=name=>json.Deserialize<SignedLicense>(json.Serialize(fixtures[name]));
  var valid=get("valid");
  Check(LicenseVerifier.Verify(valid,device,key),"node-ed25519-to-windows-verifier");
  Check(!LicenseVerifier.Verify(valid,other,key),"device-copy-refused");
  Check(!LicenseVerifier.Verify(get("tamper"),device,key),"signature-tamper-refused");
  Check(!LicenseVerifier.Verify(get("forged"),other,key),"payload-forgery-refused");
  Check(!LicenseVerifier.Verify(get("wrongProduct"),device,key),"signed-wrong-product-refused");
  Check(!LicenseVerifier.Verify(get("wrongType"),device,key),"signed-nonpermanent-type-refused");
  Check(!LicenseVerifier.Verify(valid,device,Convert.ToBase64String(new byte[32])),"unknown-signing-key-refused");
  Check(ActivationClient.Interpret(HttpStatusCode.OK,json.Serialize(valid),device,key).Status=="success","valid-response-accepted");
  Check(ActivationClient.Interpret(HttpStatusCode.ServiceUnavailable,json.Serialize(valid),device,key).License==null,"server-error-with-ticket-not-success");
  Check(ActivationClient.Interpret(HttpStatusCode.OK,json.Serialize(get("tamper")),device,key).Status=="server_error","http200-bad-signature-not-success");
  Check(ActivationClient.Interpret(HttpStatusCode.BadRequest,"{\"error\":\"invalid_code\"}",device,key).Status=="invalid_code","invalid-code-message");
  Check(ActivationClient.Interpret(HttpStatusCode.Conflict,"{\"error\":\"other_device\"}",device,key).Status=="other_device","other-device-message");
  Check(ActivationClient.Interpret((HttpStatusCode)429,"{}",device,key).Status=="rate_limited","client-rate-limit-message");
  var network=ActivationClient.Exchange(device,key,()=>{throw new System.Net.Http.HttpRequestException("simulated offline");}).GetAwaiter().GetResult();
  Check(network.Status=="network_error"&&network.License==null,"first-activation-network-failure-never-success");
  string dir=Path.GetFullPath("work/license-store-"+Guid.NewGuid().ToString("N"));var store=new LicenseStore(Path.Combine(dir,"license.bin"));
  try{store.Save(valid);Check(LicenseVerifier.Verify(new LicenseStore(Path.Combine(dir,"license.bin")).Load(),device,key),"reinstall-preserved-credential");
   Check(LicenseVerifier.Verify(store.Load(),device,key),"offline-permanent-validation-no-network");
   string disk=Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(dir,"license.bin")));Check(!disk.Contains(valid.payload),"credential-dpapi-encrypted");
   File.WriteAllText(Path.Combine(dir,"license.bin"),json.Serialize(valid));Check(store.Load()==null,"unprotected-local-forgery-refused");
  }finally{Directory.Delete(dir,true);}
  string id=DeviceIdentity.Derive("1297c49f-331e-4566-8301-edc627298d10","403c04b0-9611-4b9e-877b-bc9b3616cbe0");
  Check(id.Length==64&&id==DeviceIdentity.Derive("1297C49F-331E-4566-8301-EDC627298D10","403C04B0-9611-4B9E-877B-BC9B3616CBE0"),"anonymous-device-restart-stability");
  Check(id!=DeviceIdentity.Derive("1297c49f-331e-4566-8301-edc627298d10","503c04b0-9611-4b9e-877b-bc9b3616cbe0"),"hardware-change-needs-author");
  var absent=CodexEnvironmentCheck.FromSignals(false,false,false);var logged=CodexEnvironmentCheck.FromSignals(true,true,false);
  using(var label=new Label()){FirstRunWindow.ShowSignal(label,absent.Installed,"Codex 已安装");Check(label.Text.StartsWith("✕")&&label.ForeColor.R>label.ForeColor.G,"no-codex-red-cross");FirstRunWindow.ShowSignal(label,logged.LoggedIn,"Codex 已登录");Check(label.Text.StartsWith("✓")&&label.ForeColor.G>label.ForeColor.R,"logged-in-green-check-independent-of-quota");}
  Check(!logged.QuotaRead&&LicenseVerifier.Verify(valid,device,key),"environment-failure-does-not-invalidate-license");
  using(var window=new FirstRunWindow(device,new LicenseStore("work/unused-fixture-license.bin"))){Check(window.Controls.Count>=9&&window.Text.Contains("激活"),"first-run-chinese-activation-screen");}
  string actual=DeviceIdentity.Get();Check(actual==DeviceIdentity.Get(),"current-windows-no-admin-device-stable");
  Console.WriteLine("License tests passed: "+passed);return 0;
 }catch(Exception e){Console.WriteLine("FAIL "+e.Message);return 1;}}
}
