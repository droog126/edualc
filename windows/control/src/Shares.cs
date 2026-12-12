using System;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace EdualcControl {
    public sealed class Share {
        public string Name {get; set;}
        public string Folder {get; set;}
        public string Mode {get; set;}
        [ScriptIgnore] public string Id {get{using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Name)),0,8).Replace("-","").ToLowerInvariant();}}
        [ScriptIgnore] public string Guest {get{return "/workspace/project/"+Name;}}
        [ScriptIgnore] public string Config {get{return Path.Combine(Shares.Base, Id+".json");}}
        [ScriptIgnore] public string Stamp {get{return Path.Combine(Shares.Base,Id+".state");}}
        [ScriptIgnore] public string Access {get{return Mode=="rw"?"读写":Mode=="ro"?"只读":"已断开";}}
        public bool Desk(RuntimeState s){return s!=null && s.DesktopShares.Contains(Id);}
        public bool Term(RuntimeState s){return s!=null && s.TerminalShares.Contains(Id);}
        public bool Active(RuntimeState s){return Desk(s) && Term(s);}
        public Share WithMode(string mode){return new Share{Name=Name,Folder=Folder,Mode=mode};}
        public override string ToString(){return Name;}
    }
    internal static class Shares {
        static readonly string Dir=AppDomain.CurrentDomain.BaseDirectory;
        public static readonly string Base=Path.Combine(Dir,"mounts");
        public static readonly string Bridge=Path.Combine(Dir,"ProjectShare.exe");
        public static List<Share> All(){
            var data=new List<Share>();
            if(!Directory.Exists(Base))return data;
            foreach(var path in Directory.EnumerateFiles(Base,"*.json")){
                try{
                    var cfg=new JavaScriptSerializer().Deserialize<Share>(File.ReadAllText(path,Encoding.UTF8));
                    if(cfg==null || !String.Equals(cfg.Config,path,StringComparison.OrdinalIgnoreCase))continue;
                    Check(cfg);
                    data.Add(cfg);
                }catch{}
            }
            return data.OrderBy(s=>s.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        public static void Check(Share x) {
            if(String.IsNullOrWhiteSpace(x.Name) || !Regex.IsMatch(x.Name,@"^[\p{L}\p{N}_（）()][\p{L}\p{N}_ .（）()\-]*$") || x.Name.EndsWith(".") || x.Name.EndsWith(" ") || Encoding.UTF8.GetByteCount(x.Name)>180) throw new IOException("请用中文、字母、数字、空格、括号、下划线或短横线命名，开头请用文字或数字。");
            if(String.IsNullOrEmpty(x.Folder) || !Regex.IsMatch(x.Folder,@"^[a-zA-Z]:\\.+") || !String.Equals(Path.GetFullPath(x.Folder).TrimEnd('\\'),x.Folder,StringComparison.OrdinalIgnoreCase)) throw new IOException("请选一个本机文件夹，不能直接共享整个磁盘。");
            if(!new[]{"ro","rw","off"}.Contains(x.Mode))throw new IOException("共享权限无效。");
        }
        static void Write(Share cfg){
            Directory.CreateDirectory(Base);
            var tmp=cfg.Config+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.WriteAllText(tmp,new JavaScriptSerializer().Serialize(cfg),new UTF8Encoding(false));
            if(File.Exists(cfg.Config))File.Replace(tmp,cfg.Config,null);else File.Move(tmp,cfg.Config);
        }
        public static string Explain(string cause) {
            switch(cause){
                case "ALREADY":return "此目录已挂载，请先刷新状态。";
                case "MOUNT":return "共享尚未挂载，请点「重连」。";
                case "VIEW":return "桌面或终端尚未接入目录，请刷新后重连。";
                case "SOURCE":return "Windows 文件夹不存在或指向了其他目录，请检查磁盘和路径。";
                case "WORKSPACE":return "未能核对本机虚拟机的工作目录，操作已暂停。";
                case "EXISTS":case "CONFLICT":return "edualc 中已有同名目录，已保留原内容。请换一个挂载名称。";
                case "BUSY":return "仍有程序在目录中工作。请保存文件，在终端运行 cd /workspace 并关闭占用的文件，再重试。";
                case "SSH":return "连接本机虚拟机失败，请检查虚拟机和本地连接。";
                default:return "共享操作未完成，请刷新后重试（"+cause+"）。";
            }
        }
        static string Remote(Share cfg,string command){return Engine.Run(Bridge,command+" "+cfg.Id,null,70000);}
        static bool IsLive(Share cfg){
            try{
                var parts=File.ReadAllText(cfg.Stamp).Split('|');int id;
                if(parts.Length!=2||!parts[1].StartsWith("READY:"+cfg.Mode+":")||!Int32.TryParse(parts[0],out id))return false;
                using(var p=Process.GetProcessById(id))return p.ProcessName.Equals("ProjectShare",StringComparison.OrdinalIgnoreCase) && p.MainModule.FileName.Equals(Bridge,StringComparison.OrdinalIgnoreCase);
            }catch{return false;}
        }
        static void Connect(Share cfg){
            var pi=new ProcessStartInfo{FileName=Bridge,Arguments="serve "+cfg.Id,WorkingDirectory=Dir,
                UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
            using(var p=Process.Start(pi)){
                var until=DateTime.UtcNow.AddSeconds(90);
                while(DateTime.UtcNow<until){
                    string code="";
                    try{code=File.ReadAllText(cfg.Stamp);}catch(IOException){}
                    if(code.StartsWith(p.Id+"|READY:"+cfg.Mode+":"))return;
                    if(code.StartsWith(p.Id+"|ERROR:"))throw new IOException(Explain(code.Split(':')[1]));
                    if(p.HasExited) {
                        try{code=File.ReadAllText(cfg.Stamp);}catch(IOException){}
                        if(code.StartsWith(p.Id+"|ERROR:"))throw new IOException(Explain(code.Split(':')[1]));
                        throw new IOException("共享组件未能启动。");
                    }
                    Thread.Sleep(180);
                }
                throw new IOException("等待共享就绪超时，请刷新实际状态。");
            }
        }
        static void ApplyInternal(Share next, bool remove,bool allowOffline, bool mustBeNew){
            Check(next);
            var items=All();
            var old=items.FirstOrDefault(o=>String.Equals(o.Name,next.Name,StringComparison.OrdinalIgnoreCase));
            if(old!=null && (mustBeNew || old.Name!=next.Name || !String.Equals(next.Folder,old.Folder,StringComparison.OrdinalIgnoreCase)))throw new IOException("已有同名共享，请换一个挂载名称。");
            if(old==null && File.Exists(next.Config))throw new IOException("已有同名共享配置，原文件已保留。");
            if(old==null && items.Any(o=>String.Equals(o.Folder,next.Folder,StringComparison.OrdinalIgnoreCase)))throw new IOException("所选目录已在共享列表中。");
            var local=Engine.Local();
            if(!local.Off && (!local.Vm || !local.SshPort))throw new IOException("虚拟机未就绪，请稍后重试。");
            if(local.Off && !allowOffline)throw new IOException("请先启动 edualc。");
            var online=local.Vm && local.SshPort;
            if(!remove && next.Mode!="off"){
                if(!File.Exists(Bridge))throw new IOException("未找到本机共享组件。");
                if(!Directory.Exists(next.Folder) || (File.GetAttributes(next.Folder)&FileAttributes.ReparsePoint)!=0)throw new IOException(Explain("SOURCE"));
            }
            if(online && old!=null){
                if(!remove && old.Mode==next.Mode && next.Mode!="off" && IsLive(old)){
                    Remote(old,"repair");return;
                }
                if(old.Mode!="off" || IsLive(old))Remote(old,"stop");
            }
            if(remove){
                if(old!=null){
                    File.Delete(old.Config);
                    try{File.Delete(old.Stamp);}catch(IOException){}
                }
                return;
            }
            try {
                Write(next);
                if(online && next.Mode!="off")Connect(next);
            }catch(Exception failure){
                try{
                    if(online && IsLive(next))Remote(next,"stop");
                    if(old==null){
                        File.Delete(next.Config);
                        try{File.Delete(next.Stamp);}catch(IOException){}
                    }
                    else {
                        Write(old);
                        if(online && old.Mode!="off" && !IsLive(old))Connect(old);
                    }
                }catch{throw new IOException(failure.Message+" 请刷新核对之前的挂载状态。");}
                throw;
            }
        }
        public static void Apply(Share cfg,bool remove=false,bool mustBeNew=false){
            WithLock(delegate{ApplyInternal(cfg,remove,true,mustBeNew);});
        }
        static void WithLock(Action work){
            using(var guard=new Mutex(false,@"Local\Edualc.Local.FolderChange")){
                bool entered=false;
                try{try{entered=guard.WaitOne(0);}catch(AbandonedMutexException){entered=true;}
                    if(!entered)throw new IOException("另一项共享操作正在进行。");
                    work();
                }finally{if(entered)guard.ReleaseMutex();}
            }
        }
        public static void Restore(Action<string> output,string[] only=null){
            var failed=new List<string>();
            WithLock(delegate{
                foreach(var cfg in All().Where(item=>item.Mode!="off" && (only==null || only.Contains(item.Id)))){
                    try{
                        if(!Directory.Exists(cfg.Folder))throw new IOException(Explain("SOURCE"));
                        if(IsLive(cfg))Remote(cfg,"repair");
                        else Connect(cfg);
                        output("已连接 "+cfg.Name+"  "+cfg.Access);
                    }catch(Exception e){failed.Add(cfg.Name+"  "+e.Message);}
                }
            });
            if(failed.Count!=0)throw new IOException(String.Join("\n",failed));
        }
    }
}
