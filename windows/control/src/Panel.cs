using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path=System.IO.Path;

namespace EdualcControl {
    sealed partial class PanelWindow {
        public Window Frame { get; private set; }
        readonly DispatcherTimer timer=new DispatcherTimer { Interval=TimeSpan.FromSeconds(30) };
        RuntimeState state;
        bool working, checking, closed;
        int generation;
        readonly Button[] pages;
        T Get<T>(string name) where T:class {return (T)Frame.FindName(name);}
        Button Button(string name){return Get<Button>(name);}
        TextBlock Label(string name){return Get<TextBlock>(name);}
        static Brush Paint(string color) {var b=(SolidColorBrush)new BrushConverter().ConvertFromString(color); b.Freeze(); return b;}
        static Visibility Visible(bool value){return value?Visibility.Visible:Visibility.Collapsed;}
        public PanelWindow() {
            var assembly=Assembly.GetExecutingAssembly();
            using(var xaml=assembly.GetManifestResourceStream("Main.xaml")) Frame=(Window)XamlReader.Load(xaml);
            using(var stream=assembly.GetManifestResourceStream("edualc.ico")) {
                var frames=new IconBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames;
                Frame.Icon=frames.OrderByDescending(f=>f.PixelWidth).First();
                Get<Image>("Logo").Source=Frame.Icon;
            }
            Frame.Height=Math.Min(Frame.Height, SystemParameters.WorkArea.Height-12);
            Frame.Width=Math.Min(Frame.Width, SystemParameters.WorkArea.Width-12);
            Frame.SourceInitialized+=delegate{Frame.MaxHeight=SystemParameters.WorkArea.Height;};
            Frame.Loaded+=async delegate{timer.Start();await RefreshAsync();};
            Frame.KeyDown+=async (s,e)=>{ if(e.Key==Key.F5){e.Handled=true;await RefreshAsync();} };
            Frame.Closing+=delegate(object s,System.ComponentModel.CancelEventArgs e){
                if(!working)return;
                e.Cancel=true;
                Frame.WindowState=WindowState.Minimized;
            };
            Frame.Closed+=delegate{timer.Stop();closed=true;};
            timer.Tick+=async delegate{ if(Frame.WindowState!=WindowState.Minimized) await RefreshAsync();};
            Frame.Activated+=async delegate{if(state!=null && DateTime.Now.Subtract(state.Time).TotalSeconds>12) await RefreshAsync();};
            Button("Refresh").Click+=async delegate{await RefreshAsync();};
            Button("Details").Click+=delegate{if(state!=null)ShowDetails();};
            Button("Details").IsEnabled=false;
            Button("Power").Click+=async delegate{await ChangeAsync(state==null || !state.Vm);};
            Button("Repair").Click+=async delegate{await ChangeAsync(true);};
            pages=new []{Button("OpenConsole"),Button("OpenDesktop"),Button("OpenTerminal"),Button("OpenBrowser")};
            for(int i=0;i<pages.Length;i++) {
                int index=i;
                pages[i].ToolTip=Engine.Pages[i];
                pages[i].Click+=delegate{OpenPage(index);};
            }
            Label("GuestPath").Text="/workspace/project/";
            Button("OpenFolder").Click+=delegate{if(chosen!=null)Launch(chosen.Folder);};
            Button("ChooseShare").Click+=delegate{ChooseShare();};
            Button("CopyPath").Click+=async delegate{
                if(state==null || chosen==null || !(chosen.Desk(state)||chosen.Term(state)))return;
                try {
                    Clipboard.SetText(chosen.Guest);
                    Button("CopyPath").Content="已复制";
                    await Task.Delay(1400);
                    if(!closed)Button("CopyPath").Content="复制路径";
                } catch{Warn("剪贴板暂时不可用。项目路径为 "+chosen.Guest);}
            };
            Button("ProjectAction").Click+=async delegate{await ManageSharesAsync();};
        }

        public void Activate(){
            if(Frame.WindowState==WindowState.Minimized) Frame.WindowState=WindowState.Normal;
            Frame.Show();
            Frame.Activate();
        }
        void Warn(string message) { MessageBox.Show(Frame,message,"edualc 控制中心",MessageBoxButton.OK,MessageBoxImage.Warning); }
        void Launch(string address) {
            try { Process.Start(new ProcessStartInfo(address){ UseShellExecute=true }); }
            catch(Exception e){ Warn("无法打开 "+address+"\n\n"+e.Message); }
        }
        void OpenPage(int index) {
            if(working || state==null || !state.Pages[index])return;
            try {
                var now=Engine.Local();
                if(now.Tunnel && now.Vm && now.TunnelId==state.TunnelId) Launch(Engine.Pages[index]);
                else {Warn("入口状态已经变化，请刷新后再打开。");}
            } catch(Exception e) {Warn(e.Message);}
        }
        void ShowDetails(){
            var lines=state.Details().Where(x=>x!="").Concat(new []{"", "本机入口"}).Concat(
                Engine.Pages.Select((url,i)=>Engine.PageNames[i]+"    "+url));
            MessageBox.Show(Frame,String.Join("\n",lines),"edualc · 运行详情",MessageBoxButton.OK,MessageBoxImage.Information);
        }
        void DisplayPower(bool start,string label) {
            var power=Button("Power");
            power.Background=Paint(start?"#F29A77":"#F9ECE4");power.BorderBrush=power.Background;
            power.Foreground=Paint(start?"#381F14":"#762F17");
            Label("PowerLabel").Text=label;
        }
        void Display(RuntimeState s,System.Collections.Generic.List<Share> folders=null) {
            state=s;
            var start=!s.Vm;
            var issue=!s.Ready && !s.Off;
            var locked=!s.Vm && s.SshPort;
            var indicator=s.Ready?"#76D9AB":issue?"#F2BD71":"#BCB9B2";
            Get<Ellipse>("Led").Fill=Paint(indicator);
            Get<Ellipse>("Halo").Fill=Paint("#32"+indicator.Substring(1));
            Label("StateTitle").Text=s.Summary;
            Label("StateHint").Text=s.Message!=""?s.Message:s.Ready?"本机服务已就绪，可以打开下方入口。":
                s.Off?"启动后即可使用桌面、控制台和终端。":
                !s.Guest?"正在等待虚拟机响应，请稍后刷新。":"部分服务未就绪，可以尝试修复连接。";
            DisplayPower(start,start?"启动 edualc":"关闭 edualc");
            Button("Power").ToolTip=start?"启动本机虚拟机、服务和访问入口":"停止三个应用服务，正常关闭本机虚拟机";
            Button("Power").IsEnabled=!working && !locked && (start ? s.Message=="" : s.Guest);
            Button("Repair").Visibility=Visible(issue && s.Vm && s.Guest && s.Message=="");
            Button("Repair").IsEnabled=!working;
            Button("Details").IsEnabled=!working;
            Button("Refresh").IsEnabled=!working;
            Get<ProgressBar>("Progress").Visibility=Visibility.Collapsed;
            Action<string,bool,string> stat=(id,good,label)=>{
                Get<Ellipse>(id+"Led").Fill=Paint(good?"#80D9AC":s.Off?"#898881":"#E3AF69");
                Label(id+"Label").Text=label;
            };
            stat("Vm",s.Vm && s.Guest,s.Vm?(s.Guest?"虚拟机正常":"虚拟机待检查"):"虚拟机关闭");
            stat("Services",s.Services==3 && s.HostTools,"服务 "+s.Services+" / 3");
            stat("Tunnel",s.Tunnel,s.Tunnel?"本地已连接":"本地未连接");
            int up=s.Pages.Count(x=>x);
            stat("Pages",up==4,"入口 "+up+" / 4");
            for(int i=0;i<pages.Length;i++) pages[i].IsEnabled=!working && s.Pages[i] && s.Tunnel;
            Label("AccessHint").Text=s.Off?"启动后可用":up==4?"在默认浏览器中打开":"仅开放已就绪的入口";
            Label("LastUpdate").Text="检查于 "+s.Time.ToString("HH:mm:ss");
            Label("Footnote").Text=s.Off?"下次双击桌面图标即可再次启动。":"点 × 只关窗口。要停止服务，请点「关闭 edualc」。";
            ShowShareCard(s,folders);
        }
        void Busy(string title,string hint) {
            working=true;generation++;checking=false;
            foreach(var b in pages) b.IsEnabled=false;
            foreach(string name in new[]{"Power","Repair","Refresh","ProjectAction","CopyPath","Details"}) Button(name).IsEnabled=false;
            Button("Repair").Visibility=Visibility.Collapsed;
            Get<Ellipse>("Led").Fill=Paint("#EFB174");
            Get<Ellipse>("Halo").Fill=Paint("#30EFB174");
            Label("StateTitle").Text=title;
            Label("StateHint").Text=hint;
            Label("PowerLabel").Text="处理中…";
            Label("LastUpdate").Text="操作进行中";
            Label("Footnote").Text="点 × 将最小化窗口，操作会继续完成。";
            Get<ProgressBar>("Progress").Visibility=Visibility.Visible;
        }
        void Report(string value) {
            Frame.Dispatcher.BeginInvoke(new Action(()=>{if(!closed && working) Label("StateHint").Text=value+"…";}));
        }
        async Task RefreshAsync(){
            if(working || checking || closed || managing)return;
            checking=true;
            int request=++generation;
            Button("Refresh").IsEnabled=false;
            Label("LastUpdate").Text="正在检查…";
            try {
                var result=await Task.Run(()=>Engine.Probe());
                if(!closed && request==generation) Display(result);
            } catch(Exception e) {
                if(!closed && request==generation) {
                    Label("LastUpdate").Text="检查失败";
                    Label("StateTitle").Text="检查失败";
                    Label("StateHint").Text=e.Message;
                    foreach(var b in pages)b.IsEnabled=false;
                    Button("Power").IsEnabled=false;
                    Button("ProjectAction").IsEnabled=false;
                    Button("Repair").Visibility=Visibility.Collapsed;
                    Get<ProgressBar>("Progress").Visibility=Visibility.Collapsed;
                }
            } finally {
                if(!closed && request==generation){
                    checking=false;
                    Button("Refresh").IsEnabled=true;
                }
            }
        }
        async Task ChangeAsync(bool start){
            if(working || state==null)return;
            if(!start && MessageBox.Show(Frame,"请先保存桌面和终端里的工作。关机会断开所有 edualc 会话，已保存的文件会保留。\n\n确定关闭 edualc 和它的虚拟机吗？","关闭 edualc",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            Busy(start?(state.Off?"正在启动":"正在修复"):"正在关闭",start?"首次启动可能需要一两分钟…":"正在确认本机服务…");
            string failure=null;
            try {
                var result=await Task.Run(()=>Engine.Change(start,Report));
                working=false;
                if(!closed) Display(result);
            } catch(Exception e) {
                working=false;
                failure=e.Message;
            }
            if(failure!=null) {
                await RefreshAsync();
                if(!closed) Warn(failure);
            }
        }
    }
}
