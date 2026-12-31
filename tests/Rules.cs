using System;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using ScrcpyToolbar;
static class Rules {
    static void Expect(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);}
    static int Main(){
        try{
            Expect(ToolbarForm.ClipUnchanged(7,7)&&!ToolbarForm.ClipUnchanged(7,8)&&!ToolbarForm.ClipUnchanged(0,0),"clipboard change guard");
            var history=new List<string>();
            for(int j=0;j<26;j++)ToolbarForm.RememberText(history,"text "+j);
            ToolbarForm.RememberText(history,"text 7");ToolbarForm.RememberText(history,new string('x',4097));
            Expect(history.Count==20&&history[0]=="text 7"&&!history.Contains("text 1"),"history cap and dedup");
            File.WriteAllText(Host.Here("prefs.v22.json"),"{\"q\":2,\"record\":true}");
            File.WriteAllText(Host.Here("ScrcpyToolbar22.pin"),"1");
            var p=Prefs.Read();
            Expect(!p.history&&!p.adaptive&&p.q==2&&p.pin&&!p.record,"legacy import");
            Prefs.Edit(x=>x.theme="dark");Prefs.Edit(x=>x.pin=false);
            p=Prefs.Read();
            Expect(!p.pin&&p.theme=="dark"&&p.q==2&&Bridge.Read("ScrcpyToolbar22.pin")=="1","merge and preserve v22");
            string res;
            Expect(Host.Run("hang",300,out res)==-1,"timeout");
            Expect(Host.Run("flood",4000,out res)==0&&res.Length==400000,"pipes");
            Environment.SetEnvironmentVariable("V21_FAKE","two");
            var found=new Bridge(CancellationToken.None).Find("","",false);
            Expect(found.Phones.Count==2&&found.Selected==null,"two devices");
            var id=found.Phones[0].Identity;
            Environment.SetEnvironmentVariable("V21_FAKE","wrong");
            Expect(new Bridge(CancellationToken.None).Find(found.Phones[0].Key,id,true).Selected==null,"identity mismatch refused");
            Environment.SetEnvironmentVariable("V21_FAKE","change");
            Expect(new Bridge(CancellationToken.None).Find(found.Phones[0].Key,id,true).Selected.Identity==id,"rediscover changed address");
            return 0;
        }catch(Exception ex){Console.WriteLine("FAIL "+ex.Message);return 1;}
    }
}