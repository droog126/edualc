using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EdualcControl {
    static class Entry {
        static void Write(string value) {
            var data=Encoding.UTF8.GetBytes(value+"\r\n");
            var target=Console.OpenStandardOutput();
            target.Write(data,0,data.Length);target.Flush();
        }
        [STAThread] public static int Main(string[] args) {
            try {
                if(args.Length!=0) {
                    try{Console.OutputEncoding=new UTF8Encoding(false);}catch{}
                    if(args.Length==1 && args[0]=="--restore-shares"){
                        try{Shares.Restore(Write);return 0;}
                        catch(Exception fault){Write(fault.Message);return 2;}
                    }
                    if (args.Length==1 && (args[0]=="--status" || args[0]=="--start" || args[0]=="--stop")) {
                        var state=args[0]=="--status"?Engine.Probe():Engine.Change(args[0]=="--start",Write);
                        foreach(var l in state.Details()) if(l!="") Write(l);
                        foreach(var f in Shares.All())Write(f.Name+"  "+f.Access+"  "+f.Guest+"  桌面 "+(f.Desk(state)?"已连接":"未连接")+"  终端 "+(f.Term(state)?"已连接":"未连接"));
                        return state.Ready || state.Off ? 0 : 2;
                    }
                    if(args.Length==2 && args[0]=="--preview" && new []{"live","off","issue","copy","busy","initial","shares","add"}.Contains(args[1])) {
                        var app=new Application();
                        var ui=new PanelWindow();
                        ui.Preview(args[1]);
                        app.Shutdown();
                        return 0;
                    }
                    Write("edualc 控制中心  --status  --start  --stop");
                    return 1;
                }

                bool created;
                using(var one = new Mutex(true,@"Local\Edualc.ControlCenter.Instance",out created)) {
                    using(var signal = new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Edualc.ControlCenter.Activate")) {
                        if(!created){ signal.Set(); return 0; }
                        var app=new Application {ShutdownMode=ShutdownMode.OnMainWindowClose};
                        var panel=new PanelWindow();
                        var activation=ThreadPool.RegisterWaitForSingleObject(signal,delegate(object obj,bool timeout){
                            if(!app.Dispatcher.HasShutdownStarted) app.Dispatcher.BeginInvoke(new Action(panel.Activate));
                        },null,Timeout.Infinite,false);
                        try {return app.Run(panel.Frame);}
                        finally {activation.Unregister(null);one.ReleaseMutex();}
                    }
                }
            } catch(Exception e) {
                if(args.Length!=0) Write(e.ToString());
                else MessageBox.Show("无法打开 edualc 控制中心。\n\n"+e.GetBaseException().Message,"edualc",MessageBoxButton.OK,MessageBoxImage.Warning);
                return 1;
            }
        }
    }
}
