using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace EdualcControl {
    public sealed class RuntimeState {
        public readonly HashSet<string> DesktopShares = new HashSet<string>();
        public readonly HashSet<string> TerminalShares = new HashSet<string>();
        public bool Vm, SshPort, Tunnel, Guest, HostTools;
        public int VmId, TunnelId;
        public int Services;
        public bool[] Pages = new bool[4];
        public string Message = "";
        public DateTime Time = DateTime.Now;
        public bool Ready { get { return Vm && Guest && HostTools && Services == 3 && Tunnel && Pages.All(x=>x); } }
        public bool Off { get { return !Vm && !SshPort && !Tunnel; } }
        public string Summary { get {
            if (Off) return "已关闭";
            if (Ready) return "正在运行";
            if (!Vm && SshPort) return "端口被占用";
            return "需要检查";
        } }
        public string[] Details() {
            return new []{
                "edualc   " + Summary + "     " + Time.ToString("yyyy-MM-dd HH:mm:ss"),
                "虚拟机   " + (Vm ? "运行中（PID " + VmId + "）" : "未运行"),
                "管理连接   " + (Guest ? "已连接" : SshPort ? "暂未就绪" : "未连接"),
                "应用服务   " + Services + " / 3     宿主工具   " + (HostTools ? "就绪" : "未就绪"),
                "本地隧道   " + (Tunnel ? "已连接（PID " + TunnelId + "）" : "未连接"),
                String.Join("   ",Engine.PageNames.Select((n,i) => n + " " + (Pages[i] ? "正常" : "—"))),
                "共享根目录   /workspace/project/",
                "实时共享   " + DesktopShares.Intersect(TerminalShares).Count() + " 个目录已在两端挂载",
                Message
            };
        }
    }

    internal static class Engine {
        public static readonly string Dir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\vm"));
        public static readonly string[] PageNames = {"控制台","桌面","终端","浏览器"};
        public static readonly string[] Pages = { "http://127.0.0.1:8317/ui", "http://127.0.0.1:8318/edualc-desktop.html", "http://127.0.0.1:8319/", "http://127.0.0.1:8320/edualc-desktop.html" };
        public static readonly string Ssh = Path.Combine(Environment.SystemDirectory, @"OpenSSH\ssh.exe");
        public static readonly string Config = Path.Combine(Dir, "ssh_config");
        public static readonly string Script = Path.Combine(Dir, "Manage.ps1");
        static string Pwsh { get {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            return new[]{
                Path.Combine(programs, @"PowerShell\7\pwsh.exe"),
                Path.Combine(local, @"Programs\PowerShell\7\pwsh.exe")
            }.FirstOrDefault(File.Exists) ?? Path.Combine(programs, @"PowerShell\7\pwsh.exe");
        } }
        public static string Quote(string value) {
            if (value.IndexOfAny(new char[]{'"','\r','\n'})>=0) throw new ArgumentException("路径中含有无效字符。");
            return "\"" + value + "\"";
        }

        static int OwnedPid(string file, string name) {
            try {
                int pid;
                if (!Int32.TryParse(File.ReadAllText(Path.Combine(Dir,file)).Trim().TrimStart('\ufeff'),out pid) || pid<=0) return 0;
                using (var p=Process.GetProcessById(pid)) {
                    if (!String.Equals(p.ProcessName,name,StringComparison.OrdinalIgnoreCase)) return 0;
                    return pid;
                }
            } catch { return 0; }
        }

        [DllImport("iphlpapi.dll")]
        static extern uint GetExtendedTcpTable(IntPtr buffer, ref int size, bool order, int family, int kind, uint reserved);
        static Dictionary<int,int> Listeners() {
            var res=new Dictionary<int,int>();
            int size=0;
            GetExtendedTcpTable(IntPtr.Zero,ref size,false,2,3,0);
            for(int attempt=0;attempt<3 && size>=4;attempt++) {
                IntPtr table=Marshal.AllocHGlobal(size);
                try {
                    if(GetExtendedTcpTable(table,ref size,false,2,3,0)!=0) continue;
                    int count=Marshal.ReadInt32(table);
                    for(int i=0;i<count;i++) {
                        int off=4+i*24;
                        int ip=Marshal.ReadInt32(table,off+4);
                        if (ip!=0 && ip!=0x0100007f) continue;
                        int port=(ushort)IPAddress.NetworkToHostOrder(Marshal.ReadInt16(table,off+8));
                        if(port==22837 || (port>=8317 && port<=8320)) res[port]=Marshal.ReadInt32(table,off+20);
                    }
                    return res;
                } finally {Marshal.FreeHGlobal(table);}
            }
            throw new IOException("无法读取本机服务端口。请稍后刷新。");
        }
        public static RuntimeState Local() {
            var s=new RuntimeState();
            s.VmId=OwnedPid("vm.pid","qemu-system-x86_64");
            s.TunnelId=OwnedPid("tunnel.pid","ssh");
            s.Vm=s.VmId>0;
            var ports=Listeners();
            s.SshPort=ports.ContainsKey(22837);
            if(s.SshPort && ports[22837]!=s.VmId) {
                s.Vm=false;
                s.Message="管理端口 22837 的进程与本机 edualc 不一致，已暂停启停操作。";
            }
            s.Tunnel=s.TunnelId>0 && Enumerable.Range(8317,4).All(p=>ports.ContainsKey(p)&&ports[p]==s.TunnelId);
            if (Enumerable.Range(8317,4).Any(p=>ports.ContainsKey(p)&&ports[p]!=s.TunnelId)) {
                s.Message="本地入口 8317–8320 正由其他进程使用。没有关闭其他应用。";
            }
            return s;
        }
        static bool CheckPage(string address) {
            try {
                var req=(HttpWebRequest)WebRequest.Create(address);
                req.Proxy=null; req.Method="HEAD"; req.AllowAutoRedirect=false;
                req.Timeout=5500; req.ReadWriteTimeout=5500; req.KeepAlive=false;
                using(var res=(HttpWebResponse)req.GetResponse()) return res.StatusCode==HttpStatusCode.OK;
            } catch {return false;}
        }
        public static string Run(string program, string args, string script, int timeoutMs) {
            if(!File.Exists(program)) throw new IOException("缺少本机组件 " + Path.GetFileName(program));
            var pi = new ProcessStartInfo {
                FileName=program, Arguments=args, WorkingDirectory=Dir,
                UseShellExecute=false, CreateNoWindow=true, WindowStyle=ProcessWindowStyle.Hidden,
                RedirectStandardOutput=true, RedirectStandardError=true, RedirectStandardInput=true,
                StandardOutputEncoding=new UTF8Encoding(false), StandardErrorEncoding=new UTF8Encoding(false)
            };
            using(var process=new Process {StartInfo=pi}) {
                process.Start();
                var output=process.StandardOutput.ReadToEndAsync();
                var error=process.StandardError.ReadToEndAsync();
                if(script!=null) {
                    var input=new UTF8Encoding(false).GetBytes(script.Replace("\r\n","\n")+"\n");
                    process.StandardInput.BaseStream.Write(input,0,input.Length);
                }
                process.StandardInput.Close();
                if(!process.WaitForExit(timeoutMs)) {
                    // End only this status/management client. Never terminate QEMU or Docker.
                    try {process.Kill();} catch{}
                    throw new TimeoutException("等候本机服务超时。请刷新状态，虚拟机不会被强制结束。");
                }
                // A separately launched VM or tunnel may still hold a copy of a pipe.
                if(!Task.WaitAll(new Task[] {output,error},3000)) {
                    if (process.ExitCode==0 && program==Pwsh) return "";
                    throw new IOException("无法读取本机服务的响应，请刷新状态。");
                }
                string stdout=output.GetAwaiter().GetResult();
                string stderr=error.GetAwaiter().GetResult();
                if(process.ExitCode!=0) {
                    string text=stdout+"\n"+stderr;
                    if(program==Shares.Bridge && stdout.Trim().StartsWith("ERROR:")) throw new IOException(Shares.Explain(stdout.Trim().Substring(6)));
                    if(text.Contains("HOST IDENTIFICATION") || text.Contains("Host key verification")) throw new IOException("虚拟机身份验证失败。请检查本机 SSH 配置，未继续执行。");
                    if(text.Contains("ports in 8317") || text.Contains("already in use")) throw new IOException("本地端口被占用。请检查端口，其他应用未被停止。");
                    if(text.Contains("Permission denied")) throw new IOException("本机虚拟机拒绝了管理连接。请检查 SSH 配置。");
                    if(text.Contains("Docker did not")) throw new IOException("虚拟机已开机，容器引擎还未就绪，请稍后重试。");
                    if(text.Contains("UI is not ready")) throw new IOException("服务已启动，控制台尚未就绪，请稍后刷新。");
                    if(text.Contains("Connection refused") || text.Contains("Connection timed out")) throw new IOException("虚拟机暂时没有响应，请稍后刷新。");
                    throw new IOException("本地管理命令未完成（" + Path.GetFileName(program) + "，退出码 " + process.ExitCode + "）。请刷新后重试。");
                }
                return stdout.Trim();
            }
        }
        public static string Guest(string cmd,int timeout) {
            return Run(Ssh,"-T -F "+Quote(Config)+" -o BatchMode=yes -o StrictHostKeyChecking=yes -o ConnectTimeout=8 -o ConnectionAttempts=1 edualc-local sh -s",cmd,timeout);
        }
        const string Query = @"set -eu
cd ""$HOME/edualc""
printf 'guest\n'
docker ps --filter status=running --format '{{.Names}}'
if systemctl is-active --quiet edualc-hostexec; then echo hosttools; fi
docker exec -u airlock mini-cage-desktop grep -F ' - fuse.sshfs edualc-' /proc/self/mountinfo 2>/dev/null | sed 's/^/desk:/'
docker exec -u node mini-cage-relay grep -F ' - fuse.sshfs edualc-' /proc/self/mountinfo 2>/dev/null | sed 's/^/term:/'";
        public static RuntimeState Probe() {
            var state=Local();
            if(!state.Vm || !state.SshPort) return state;
            var pages=Task.Run(delegate {
                if(state.Tunnel) Parallel.For(0,4,i=>state.Pages[i]=CheckPage(Pages[i]));
            });
            try {
                var names = new HashSet<string>(Guest(Query,35000).Split(new[]{'\n','\r'},StringSplitOptions.RemoveEmptyEntries));
                state.Guest=names.Contains("guest");
                state.Services=new[]{"desktop","gateway","relay"}.Count(n=>names.Contains("mini-cage-"+n));
                state.HostTools=names.Contains("hosttools");
                foreach(string n in names){
                    var m=Regex.Match(n,@"^(desk|term):.* /workspace/project/\S+ .* - fuse\.sshfs edualc-([a-f0-9]{16}) ");
                    if(!m.Success)continue;
                    (m.Groups[1].Value=="desk"?state.DesktopShares:state.TerminalShares).Add(m.Groups[2].Value);
                }
            } catch(Exception e){state.Message=e.Message;}
            pages.GetAwaiter().GetResult();
            state.Time=DateTime.Now;
            return state;
        }
        public static RuntimeState Change(bool start, Action<string> progress) {
            return Transition(start,progress,Local,Probe,
                ()=>Guest("test -d \"$HOME/edualc/workspace\" && echo confirmed",20000)=="confirmed",
                action=>{
                    if(!File.Exists(Script)||!File.Exists(Config))throw new IOException("未找到本机 edualc 运行文件。");
                    Run(Pwsh,"-NoLogo -NoProfile -NonInteractive -File "+Quote(Script)+" -Action "+(action?"start":"stop"),null,action?300000:130000);
                },Thread.Sleep);
        }
        internal static RuntimeState Transition(bool start, Action<string> progress, Func<RuntimeState> local,
                Func<RuntimeState> probe, Func<bool> verifyGuest, Action<bool> execute, Action<int> pause) {
            using(var gate = new Mutex(false,@"Local\Edualc.Local.ServiceChange")) {
                bool owned=false;
                try {
                    try {owned=gate.WaitOne(0);} catch(AbandonedMutexException) {owned=true;}
                    if(!owned) throw new InvalidOperationException("另一项启停操作正在进行。");
                    var current=local();
                    if(!current.Vm && current.SshPort) throw new IOException(current.Message);
                    if(start && current.Message!="") throw new IOException(current.Message);
                    if(!start && current.Off) return current;
                    if(!start) {
                        if(!current.Vm || !current.SshPort) throw new IOException("无法确认正在运行的虚拟机，请稍后刷新。");
                        progress("确认本机虚拟机身份");
                        if(!verifyGuest()) throw new IOException("目标验证未通过，没有关机。");
                    }
                    if(start && current.Vm && !current.SshPort) {
                        progress("等待已启动的虚拟机就绪");
                        for(int i=0; i<30 && !local().SshPort; ++i) pause(1000);
                        if(!local().SshPort) throw new IOException("虚拟机已存在，但管理端口尚未就绪。不会重复开机。");
                    }
                    if(start && current.Vm) {
                        progress("正在确认服务是否已启动");
                        var live=probe();
                        if(live.Ready) return live;
                        if(!live.Vm || !live.Guest) throw new IOException("无法确认现有虚拟机的状态，请稍后刷新。");
                    }
                    progress(start ? (current.Vm ? "检查容器和本地连接" : "正在启动虚拟机和容器") : "正在停止服务并关闭虚拟机");
                    execute(start);
                    progress(start ? "等待本地页面就绪" : "等待虚拟机和隧道退出");
                    var until=DateTime.UtcNow.AddSeconds(start?75:45);
                    do {
                        if(!start) {
                            var st=local();
                            if(st.Off && st.TunnelId==0) return st;
                        } else {
                            var st=probe();
                            if(st.Ready) return st;
                        }
                        pause(start?2300:900);
                    } while(DateTime.UtcNow<until);
                    throw new IOException(start?"部分服务尚未就绪，请刷新状态。":"关机尚未完成。请稍后刷新，未强行结束虚拟机。");
                } finally {if(owned)gate.ReleaseMutex();}
            }
        }
    }
}
