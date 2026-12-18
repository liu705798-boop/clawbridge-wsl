using System;
using System.Linq;
namespace ClawBridge {
    // Offline tests. No database, gateway, or network access.
    class TestPlan {
        static void Expect(bool result, string test) {
            if(!result) throw new Exception(test);
            Console.WriteLine("PASS " + test);
        }
        static Provider Example(string id, string tag, params string[] ids) {
            return new Provider {id=id, baseUrl="https://example.org/v1", api="openai-completions",
                hasKey=true, tag=tag, ua="example-agent", models=ids.Select(x=>new Model{id=x}).ToArray()};
        }
        static void Main() {
            var names=Scan.Names(System.Text.Encoding.Unicode.GetBytes("Ubuntu\r\nDebian\r\ndocker-desktop\r\nUbuntu\r\n"));
            Expect(names.SequenceEqual(new[]{"Ubuntu","Debian"}),"UTF-16 distro list and managed instances");
            Expect(Scan.Names(System.Text.Encoding.UTF8.GetBytes("Fedora\n")).Single()=="Fedora","UTF-8 distro list");
            var scan=new Scan();
            Expect(scan.Pick(null)==null,"no instance");
            var sample=new Instance{distro="Ubuntu-24.04",user="alice",config="/home/alice/Test space/openclaw.json",cli="/usr/bin/openclaw"};
            sample.Check(false);
            scan.distros.Add(sample.distro);
            scan.instances.Add(sample);
            Expect(scan.Pick(null)==sample,"single instance");
            scan.instances.Add(new Instance{distro="Debian",user="root",config="/root/.openclaw/openclaw.json"});
            Expect(scan.Pick(null)==null,"multiple instances need choice");
            Expect(scan.Pick(sample)==sample,"use selected instance");
            Expect(scan.Pick(new Instance{distro="Gone"})==null,"do not switch if last distro missing");
            var invalid=new Instance{distro="Ubuntu",user="root -d Other",config="/root/.openclaw/openclaw.json"};
            bool rejected=false;
            try{invalid.Check(false);}catch(Problem){rejected=true;}
            Expect(rejected,"reject invalid user argument");
            Expect(!Databases.Local(@"\\remote\cc-switch.db") && Databases.Local(@"E:\App Data\cc-switch.db"),"local database path");
            string tmp=System.IO.Path.GetTempFileName();
            try{
                var settings=new Preferences{selected=sample,database=@"D:\apps\cc-switch.db"};
                settings.Write(tmp);
                var copy=Preferences.Read(tmp);
                Expect(sample.Same(copy.selected) && copy.selected.cli==sample.cli && copy.database==settings.database,"remember local selection");
                settings.selected=null; settings.Write(tmp);
                Expect(Preferences.Read(tmp).selected==null,"save database without instance");
            }finally{System.IO.File.Delete(tmp);}
            var src=Example("sample","tag2","one","two");
            var old=Example("ccswitch-sample","tag1","old");
            var state=new Reply {rows=new[]{old}};
            var plan=Plan.Make(src,state);
            Expect(plan.Create && plan.Target=="ccswitch-sample-win" && plan.Extra.Length==2,"separate provider when keys differ");
            var target=Example(plan.Target,"tag2","one");
            target.baseUrl+="/";
            state.rows=new[]{old,target};
            plan=Plan.Make(src,state);
            Expect(!plan.Create && plan.To==target && plan.Extra.Single().id=="two","partial import reuses -win");
            target.models=src.models;
            plan=Plan.Make(src,state);
            Expect(!plan.Create && plan.To==target && !plan.Ready && plan.Extra.Length==0,"repeat import offers zero models");
            target.ua="different";
            Expect(Plan.Make(src,state).Target=="ccswitch-sample-win2","different User-Agent");
            state.reserved=new[]{"ccswitch-sample-win2"};
            Expect(Plan.Make(src,state).Target=="ccswitch-sample-win3","respect reserved profile names");
            target.ua=src.ua;
            target.extraHeaders=true;
            Expect(Plan.Make(src,state).Create,"extra headers prohibit merging");
            target.extraHeaders=false;
            target.api="anthropic-messages";
            Expect(Plan.Make(src,state).Create,"different protocol");
            target.api=src.api;
            target.baseUrl="https://different.example.org/v1";
            Expect(Plan.Make(src,state).Create,"different endpoint");
            src.warning="invalid";
            Expect(!Plan.Make(src,state).Ready,"invalid source cannot be applied");
        }
    }
}