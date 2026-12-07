using System;
using System.IO;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using CodexRateMonitorNative;
internal static class CommerceTests {
 private static int passed;private static void Check(bool ok,string name){if(!ok)throw new Exception(name);passed++;Console.WriteLine("PASS "+name);}
 [STAThread]public static int Main(){try{
  var json=new JavaScriptSerializer();var fixtures=json.Deserialize<Dictionary<string,object>>(File.ReadAllText("work/license-fixtures.json"));string key=(string)fixtures["publicKey"];
  Func<string,SignedLicense> get=name=>json.Deserialize<SignedLicense>(json.Serialize(fixtures[name]));var license=get("valid");var refund=get("statusRefund");var payload=LicenseCheckPolicy.Payload(license);var now=DateTimeOffset.Parse(payload.issuedAt);
  Check(LicenseCheckPolicy.Verify(get("statusActive"),payload,key,new string('c',64),now).status=="active","signed-active-status");
  Check(LicenseCheckPolicy.Verify(refund,payload,key,new string('c',64),now).reason=="refund","signed-refund-only-stop");
  Check(LicenseCheckPolicy.Verify(refund,payload,key,new string('d',64),now)==null,"nonce-replay-refused");
  Check(LicenseCheckPolicy.Verify(refund,payload,key,new string('c',64),now.AddMinutes(11))==null,"stale-network-reply-refused");
  Check(LicenseCheckPolicy.Verify(get("statusUnknown"),payload,key,new string('c',64),now)==null,"network-error-never-revokes");
  Check(LicenseCheckPolicy.Verify(null,payload,key,new string('c',64),now)==null,"offline-never-revokes");
  Check(LicenseCheckPolicy.Verify(license,payload,key,null,now)==null,"license-is-not-status-receipt");
  payload.deviceHash=new string('b',64);Check(LicenseCheckPolicy.Verify(refund,payload,key,null,now)==null,"other-device-revocation-refused");payload=LicenseCheckPolicy.Payload(license);
  payload.generation=2;Check(LicenseCheckPolicy.Verify(refund,payload,key,null,now)==null,"other-generation-refused");payload=LicenseCheckPolicy.Payload(license);
  Check(LicenseCheckPolicy.Next(now,null)==now,"first-check-immediate");
  Check(LicenseCheckPolicy.Next(now,now)==now.AddHours(2),"next-check-two-hours");
  Check(LicenseCheckPolicy.Next(now,now.AddHours(2))==now.AddHours(24),"next-check-twenty-four-hours");
  Check(LicenseCheckPolicy.Next(now,now.AddHours(24))==now.AddHours(72),"next-check-seventy-two-hours");
  Check(LicenseCheckPolicy.Next(now,now.AddHours(72))==now.AddHours(144),"repeat-seventy-two-hours");
  Check(LicenseCheckPolicy.Next(now,now.AddHours(250))==now.AddHours(288),"missed-deadlines-stay-anchored");
  var path=Path.GetFullPath("work/check-state-"+Guid.NewGuid().ToString("N")+".bin");
  try{var state=new LicenseCheckState{licenseId=payload.licenseId,generation=1,lastSuccess=now.AddHours(2),lastAttempt=now.AddHours(2),revocation=refund};PrivateState.Save(path,state);
   var restored=PrivateState.Load<LicenseCheckState>(path);Check(restored!=null&&restored.lastSuccess==state.lastSuccess,"persistent-schedule-roundtrip");
   Check(LicenseCheckPolicy.Next(now,restored.lastSuccess)==now.AddHours(24),"restart-cannot-postpone-deadline");
   Check(LicenseCheckPolicy.CachedRevoked(license,key,path),"verified-revocation-persists-offline");
   File.WriteAllText(path,json.Serialize(state));Check(!LicenseCheckPolicy.CachedRevoked(license,key,path),"forged-unprotected-cache-cannot-stop-monitor");
  }finally{if(File.Exists(path))File.Delete(path);}
  Check(PrivateState.Secret().Length==64,"purchase-recovery-256-bit");
  Check(CommerceHttp.SafePayUrl("https://openapi.alipay.com/gateway.do?x=1"),"official-payment-url");
  foreach(string bad in new[]{"http://openapi.alipay.com/gateway.do","https://evil.example/gateway.do","https://openapi.alipay.com.evil.example/gateway.do","https://contact@example.com/gateway.do"})Check(!CommerceHttp.SafePayUrl(bad),"payment-redirect-allowlist");
  using(var window=new PurchaseWindow()){Check(window.Text.Contains("¥5"),"purchase-window-built");}
  Console.WriteLine("Commerce tests passed: "+passed);return 0;
 }catch(Exception e){Console.WriteLine("FAIL "+e.Message);return 1;}}
}
