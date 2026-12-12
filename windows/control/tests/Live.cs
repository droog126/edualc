using System;
using System.IO;
using System.Linq;
using System.Text;
namespace EdualcControl {
    static class LiveCheck {
        static void Test(bool ok,string text){ControlTests.Check(ok,text);}
        // Only generated names and data below are used. Existing projects are not written.
        public static void Exercise(){
            string uid=Guid.NewGuid().ToString("N").Substring(0,10);
            string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"tests","local-"+uid+" 临时目录");
            string second=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"tests","local-"+uid+"-other");
            Directory.CreateDirectory(dir);
            Directory.CreateDirectory(second);
            string source=Path.Combine(dir,"样本 "+uid+".txt");
            string dest=Path.Combine(dir,"result.txt");
            var cfg=new Share{Name="验证 "+uid,Folder=dir,Mode="ro"};
            File.WriteAllText(source,uid,new UTF8Encoding(false));
            var kept=new Share{Name="second-"+uid,Folder=second,Mode="ro"};
            File.WriteAllText(Path.Combine(second,"marker"),uid);
            string common="cd '"+cfg.Guest+"' && test -r '样本 "+uid+".txt' && test -r '"+kept.Guest+"/marker'";
            try{
                Shares.Apply(kept,false,true);
                string marker="edualc-collision-"+uid;
                string d="$HOME/edualc/workspace/"+marker;
                var conflict=new Share{Name=marker,Folder=dir,Mode="ro"};
                Engine.Guest("set -eu\nmkdir \""+d+"\"\nprintf '%s' "+uid+" > \""+d+"/marker\"",30000);
                try {
                    bool blocked=false;
                    try{Shares.Apply(conflict,false,true);}catch(IOException ex){blocked=ex.Message.Contains("同名目录");}
                    Test(blocked && !File.Exists(conflict.Config) && Engine.Guest("cat \""+d+"/marker\"",30000)==uid,"existing guest folder and contents preserved");
                }finally{
                    if(File.Exists(conflict.Config))Shares.Apply(conflict,true);
                    Engine.Guest("set -eu\ntest \"$(cat \""+d+"/marker\")\" = "+uid+"\nunlink \""+d+"/marker\"\nrmdir \""+d+"\"",30000);
                }
                Shares.Apply(cfg,false,true);
                Test(File.Exists(cfg.Config),"stored Chinese folder name with spaces");
                string guest="docker exec -i mini-cage-relay sh -se <<'END'\n"+common+"\ncat '样本 "+uid+".txt'\nif (echo bad >result.txt) 2>/dev/null; then echo bad;fi\nEND";
                Test(Engine.Guest(guest,30000)==uid && !File.Exists(dest),"read-only enforced for terminal root");
                var st=Engine.Probe();
                Test(cfg.Active(st)&&kept.Active(st),"both mounts visible simultaneously");
                bool exists=false;
                try{Shares.Apply(cfg,false,true);}catch(IOException){exists=true;}
                Test(exists,"duplicate name refused");
                cfg=cfg.WithMode("rw");Shares.Apply(cfg);
                guest="docker exec -i -u airlock mini-cage-desktop sh -se <<'END'\n"+common+"\nprintf '"+uid+"' > result.txt\nEND";
                Engine.Guest(guest,30000);
                Test(File.Exists(dest)&&File.ReadAllText(dest)==uid,"switch to read-write and create from desktop");
                Shares.Apply(cfg.WithMode("off"));
                st=Engine.Probe();
                Test(File.Exists(source)&&File.Exists(dest)&&!cfg.Active(st)&&kept.Active(st),"disconnect keeps files and the other mount");
                Shares.Apply(cfg);
                Test(cfg.Active(Engine.Probe()),"reconnect folder");
                var output=Engine.Run(Shares.Bridge,"stop "+cfg.Id,null,60000);
                Test(!cfg.Active(Engine.Probe()),"simulate disconnected session with preference retained");
                Shares.Restore(Console.WriteLine,new[]{cfg.Id,kept.Id});
                st=Engine.Probe();
                Test(cfg.Active(st)&&kept.Active(st),"restore saved shares without interrupting the existing one");
                Shares.Apply(cfg,true);
                Test(!File.Exists(cfg.Config)&&File.Exists(source)&&File.Exists(dest),"remove only the share");
            } finally {
                if(File.Exists(cfg.Config))Shares.Apply(cfg,true);
                if(File.Exists(kept.Config))Shares.Apply(kept,true);
                if(File.Exists(Path.Combine(second,"marker")))File.Delete(Path.Combine(second,"marker"));
                if(!Directory.EnumerateFileSystemEntries(second).Any())Directory.Delete(second);
                if(File.Exists(source))File.Delete(source);
                if(File.Exists(dest))File.Delete(dest);
                if(!Directory.EnumerateFileSystemEntries(dir).Any())Directory.Delete(dir);
            }
        }
    }
}
