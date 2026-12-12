using System;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
namespace EdualcControl {
    internal static partial class FolderPicker {
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int SHParseDisplayName(string text,IntPtr ctx,out IntPtr pidl,uint requested,out uint attrs);
        [DllImport("shell32.dll",ExactSpelling=true)]
        static extern int SHCreateShellItemArrayFromIDLists(uint count,[In] IntPtr[] values,out ItemArray result);
        internal static void TestPicker(string[] folders){
            Dialog dlg=(Dialog)new FileOpen();
            ItemArray items=null;
            var ids=new IntPtr[folders.Length];
            try{
                Configure(dlg,true);
                uint flags;dlg.GetOptions(out flags);
                ControlTests.Check((flags & 0x220)==0x220,"native Windows folder multi-selection");
                for(int i=0;i<folders.Length;i++){
                    uint attrs;
                    Marshal.ThrowExceptionForHR(SHParseDisplayName(folders[i],IntPtr.Zero,out ids[i],0,out attrs));
                }
                Marshal.ThrowExceptionForHR(SHCreateShellItemArrayFromIDLists((uint)ids.Length,ids,out items));
                ControlTests.Check(ReadResults(items).SequenceEqual(folders,StringComparer.OrdinalIgnoreCase),"read multiple Windows shell folder paths");
            } finally {
                if(items!=null)Marshal.FinalReleaseComObject(items);
                foreach(var id in ids)if(id!=IntPtr.Zero)Marshal.FreeCoTaskMem(id);
                Marshal.FinalReleaseComObject(dlg);
            }
        }
    }
    sealed partial class PanelWindow {
        public void UiTests() {
            var off=new RuntimeState();
            Display(off);
            ControlTests.Check(Button("Power").IsEnabled && Label("PowerLabel").Text=="启动 edualc" && pages.All(p=>!p.IsEnabled),"off view");
            var on=ControlTests.Live();
            Display(on);
            ControlTests.Check(Button("Power").IsEnabled && Label("PowerLabel").Text=="关闭 edualc" && pages.All(p=>p.IsEnabled),"running view");
            Busy("正在关闭","测试");
            ControlTests.Check(!Button("Power").IsEnabled && pages.All(p=>!p.IsEnabled),"transitions lock actions");
            working=false;
            on.Pages[2]=false;
            Display(on);
            ControlTests.Check(!Button("OpenTerminal").IsEnabled && Button("OpenConsole").IsEnabled && Button("Repair").Visibility==Visibility.Visible,"partial view");
            on.Pages[2]=true;
            var group=new System.Collections.Generic.List<Share>();
            string baseDir=AppDomain.CurrentDomain.BaseDirectory;
            var none=new Share[0];
            var dirs=new[]{Path.Combine(baseDir,"src"),Path.Combine(baseDir,"tests"),Path.Combine(baseDir,"src")};
            FolderPicker.TestPicker(dirs.Take(2).ToArray());
            AppendFolders(group,none,dirs);
            CheckBatch(group,none);
            ControlTests.Check(group.Count==2 && group.All(f=>f.Mode=="ro") && group[0].Guest=="/workspace/project/src" && group[1].Guest=="/workspace/project/tests","multi-directory mapping and duplicate source filtering");
            group[1].Mode="rw";
            foreach(var f in group){on.DesktopShares.Add(f.Id);on.TerminalShares.Add(f.Id);}
            chosen=group[0];
            Display(on);
            chosen=group[0];ShowShareCard(on,group);
            ControlTests.Check(Button("CopyPath").IsEnabled && Label("GuestPath").Text==group[0].Guest,"live folder view");
            on.DesktopShares.Remove(group[0].Id);ShowShareCard(on,group);
            ControlTests.Check(Label("ProjectStatus").Text=="部分可见","partial project visibility");
            chosen=group[1];ShowShareCard(on,group);
            ControlTests.Check(Label("ProjectStatus").Text=="实时读写" && group[1].Active(on),"independent read-write selection");
            AppendFolders(group,none,new[]{Path.Combine(baseDir,"fixtures","src")});
            ControlTests.Check(group[2].Name=="src-2","same leaf gets a distinct alias");
            group.RemoveAt(2);
            group[1].Name="SRC";
            bool duplicate=false;
            try{CheckBatch(group,none);}catch(IOException){duplicate=true;}
            ControlTests.Check(duplicate,"reject duplicate aliases in one batch");
            PrepareShareWindow();PrepareNewFolder();
            sourceBox.Text=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"tests");
            ControlTests.Check(allowRead.IsChecked==true && nameBox.Text=="tests" && targetNote.Text=="/workspace/project/tests","add form defaults");
            allowWrite.IsChecked=true;
            var selection=ReadNewFolder();
            ControlTests.Check(selection.Mode=="rw"&&selection.Guest=="/workspace/project/tests","folder selection and permissions");
            nameBox.Text="../outside";bool refused=false;
            try{ReadNewFolder();}catch(IOException){refused=true;}
            ControlTests.Check(refused,"invalid mount name rejected");
        }
    }
    static class ControlTests {
        public static RuntimeState Live(){
            return new RuntimeState {Vm=true,SshPort=true,Guest=true,Tunnel=true,HostTools=true,
                Services=3,Pages=new[]{true,true,true,true},VmId=23,TunnelId=42};
        }
        public static void Check(bool result,string message){
            if(!result)throw new Exception("failed: "+message);
            Console.WriteLine("PASS "+message);
        }
        [STAThread] static int Main(string[] args) {
            try{return Run(args);} catch(Exception ex){Console.WriteLine(ex.ToString());return 1;}
        }
        static int Run(string[] args) {
            var current=new RuntimeState();
            int launches=0,stops=0,idChecks=0,pauses=0;
            bool allow=true,pending=false;
            Func<bool,RuntimeState> run=start=>Engine.Transition(start,delegate{},()=>current,()=>current,()=>{idChecks++;return allow;},
                op=>{ if(op){launches++;current=Live();}else{stops++;current=new RuntimeState();if(pending)current.TunnelId=42;} },
                ms=>{pauses++;if(pending)current.TunnelId=0;});
            Check(run(false).Off && stops==0,"no-op stop");
            Check(run(true).Ready && launches==1,"cold start");
            Check(run(true).Ready && launches==1,"idempotent start");
            current.Pages[2]=false;
            Check(!current.Ready && run(true).Ready && launches==2,"repair partial startup");
            allow=false;
            bool rejected=false;
            try{run(false);}catch(IOException){rejected=true;}
            Check(rejected && current.Ready && stops==0,"wrong VM refused");
            allow=true;pending=true;
            Check(run(false).Off && stops==1 && idChecks==2 && pauses==1,"graceful stop waits for tunnel");
            pending=false;
            Check(run(true).Ready && launches==3,"restart");
            current=new RuntimeState{SshPort=true,Message="conflict"};
            int conflicts=0;
            try{run(true);}catch(IOException){conflicts++;}
            try{run(false);}catch(IOException){conflicts++;}
            Check(conflicts==2 && launches==3 && stops==1,"port conflict blocks both actions");
            current=new RuntimeState{Vm=true};rejected=false;
            try{run(true);}catch(IOException){rejected=true;}
            Check(rejected && launches==3,"no duplicate boot");
            var app=new Application();
            var panel=new PanelWindow(); panel.UiTests();
            if(args.Contains("docs"))new PanelWindow().CaptureDocumentation();
            if(args.Contains("live"))LiveCheck.Exercise();
            app.Shutdown();
            return 0;
        }
    }
}
