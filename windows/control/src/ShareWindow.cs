using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace EdualcControl {
    sealed partial class PanelWindow {
        Share chosen;
        bool managing;
        void ChooseShare(){
            var list=Shares.All();
            if(list.Count<2 || working)return;
            var menu=new ContextMenu{PlacementTarget=Button("ChooseShare"),Placement=PlacementMode.Bottom,MinWidth=200};
            foreach(var f in list){
                var entry=f;
                var row=new MenuItem{Header=f.Name+"   ·   "+f.Access,IsChecked=chosen!=null && chosen.Id==f.Id,ToolTip=f.Folder};
                row.Click+=delegate{chosen=entry;ShowShareCard(state);};
                menu.Items.Add(row);
            }
            menu.IsOpen=true;
        }
        void ShowShareCard(RuntimeState s,List<Share> folders=null){
            var list=folders??Shares.All();
            chosen=list.FirstOrDefault(c=>chosen!=null && c.Id==chosen.Id)??list.FirstOrDefault(c=>c.Active(s))??list.FirstOrDefault();
            var x=chosen;
            bool connected=x!=null && x.Active(s);
            bool any=x!=null && (x.Term(s)||x.Desk(s));
            bool enabled=x!=null && x.Mode!="off";
            bool missing=x!=null && !Directory.Exists(x.Folder);
            Label("ShareName").Text=x==null?"共享文件夹":x.Name;
            Get<System.Windows.Shapes.Path>("ShareChevron").Visibility=Visible(list.Count>1);
            Button("ChooseShare").Cursor=list.Count>1?Cursors.Hand:Cursors.Arrow;
            Button("ChooseShare").ToolTip=list.Count>1?"切换共享目录":null;
            Get<Border>("Badge").Background=Paint(connected?(x.Mode=="ro"?"#E6F0FA":"#E0F4E7"):enabled&&!s.Off?"#FCF0E4":"#F1F0ED");
            Label("ProjectStatus").Foreground=Paint(connected?(x.Mode=="ro"?"#345F85":"#216545"):enabled&&!s.Off?"#945025":"#6B6860");
            Label("ProjectStatus").Text=x==null?"未添加":connected?"实时"+x.Access:any?"部分可见":!enabled?"已断开":missing?"目录离线":s.Off?"启动时连接":"待重连";
            Label("ProjectHint").Text=x==null?"添加 Windows 文件夹后，桌面和终端都可以直接访问。":
                connected?(x.Mode=="rw"?"桌面和终端已连接。保存、修改和删除会直接影响 Windows 原文件。":"桌面和终端已连接。Windows 的更改实时可见，edualc 只读。"):
                any?(x.Desk(s)?"终端未连接。请在「管理共享」中重连。":"桌面未连接。请在「管理共享」中重连。"):
                !enabled?"当前已断开。可在「管理共享」中重新连接。":
                missing?"请检查本机磁盘或目录是否存在，再重新连接。":
                s.Off?"启动 edualc 后会自动连接，权限为"+x.Access+"。":"请在「管理共享」中重连，或检查同名目录是否已存在。";
            Label("WindowsPath").Text=x==null?"选择本机文件夹":x.Folder;
            Label("WindowsPath").ToolTip=x==null?null:x.Folder;
            Label("GuestPath").Text=x==null?"/workspace/project/":x.Guest;
            Label("GuestPath").ToolTip=x==null?null:x.Guest;
            Label("GuestPath").Foreground=Paint(any?"#3F3C37":"#837F78");
            Button("OpenFolder").IsEnabled=x!=null && !missing;
            Button("CopyPath").IsEnabled=any && !working;
            Button("ProjectAction").Content=list.Count>1?"管理共享 ("+list.Count+")":"管理共享";
            Button("ProjectAction").IsEnabled=!working;
        }

        Window shareDialog;
        StackPanel shareRows;
        TextBlock shareNotice,shareHeading;
        Button shareAdd,shareRefresh,shareBatch;
        Grid shareRoot;
        bool changingShare;
        static TextBlock Caption(string text,double size,string color,bool bold=false){
            return new TextBlock{Text=text,FontSize=size,Foreground=Paint(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
                VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
        }
        static Button ActionButton(string text,bool accent=false){
            var button=new Button{Content=text,Padding=new Thickness(12,6,12,6),MinHeight=32,VerticalAlignment=VerticalAlignment.Center};
            if(accent){button.Background=Paint("#A44828");button.Foreground=Brushes.White;button.BorderBrush=button.Background;}
            return button;
        }
        static Border ShareCard(UIElement body){
            return new Border{BorderThickness=new Thickness(1),BorderBrush=Paint("#E4E1DB"),Background=Brushes.White,Padding=new Thickness(17,14,17,13),
                CornerRadius=new CornerRadius(12),Margin=new Thickness(0,0,0,12),Child=body};
        }
        static Grid Pair(UIElement left, UIElement right){
            var row=new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            row.Children.Add(left);Grid.SetColumn(right,1);row.Children.Add(right);return row;
        }
        static TextBlock FilePath(string value) {
            var t=Caption(value,13,"#37352F");t.FontFamily=new FontFamily("Cascadia Mono, Consolas, Microsoft YaHei UI");t.TextWrapping=TextWrapping.NoWrap;
            t.TextTrimming=TextTrimming.CharacterEllipsis;t.ToolTip=value;return t;
        }
        static StackPanel Line(params UIElement[] elements){
            var line=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            foreach(var el in elements) line.Children.Add(el);return line;
        }
        static Grid PathRow(string what, string value){
            TextBlock unused;
            return PathRow(what,value,out unused);
        }
        static Grid PathRow(string what, string value,out TextBlock pathLabel){
            var name=Caption(what,12,"#736D65");name.Width=82;
            pathLabel=FilePath(value);
            var box=new DockPanel{LastChildFill=true}; box.Children.Add(name);box.Children.Add(pathLabel);
            var area=new Grid{Margin=new Thickness(0,4,0,0),MinHeight=21};area.Children.Add(box);return area;
        }
        void Tell(string text,bool bad=false){
            shareNotice.Foreground=Paint(bad?"#9B3A23":"#57544E");shareNotice.Text=text;
        }
        void ShareBusy(bool value){
            changingShare=value;shareRows.IsEnabled=!value;shareAdd.IsEnabled=!value;shareRefresh.IsEnabled=!value;shareBatch.IsEnabled=!value;
        }
        async Task ShareOperation(Share cfg,bool remove,bool add){
            if(changingShare)return;
            if(!remove && !add && cfg.Mode=="rw" && MessageBox.Show(shareDialog,"允许 edualc 直接修改或删除这个 Windows 文件夹中的文件吗？\n\n"+cfg.Folder,"开启实时读写",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            if((remove || cfg.Mode=="off") && MessageBox.Show(shareDialog,"请先保存已打开的文件，并让终端离开该目录。\n\n"+
                (remove?"从共享列表移除「"+cfg.Name+"」吗？原文件会保留。":"断开「"+cfg.Name+"」吗？原文件和共享设置会保留。"),
                remove?"移除共享":"断开共享",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            ShareBusy(true);
            Tell((remove?"正在移除 ":cfg.Mode=="off"?"正在断开 ":"正在连接 ")+cfg.Name+" …");
            string issue=null;
            try{
                await Task.Run(()=>Shares.Apply(cfg,remove,add));
                if(!remove)chosen=cfg;
            }catch(Exception e){issue=e.Message;}
            await RefreshShareList(issue??(remove?"已移除共享，原文件未删除。":cfg.Mode=="off"?"已断开共享，原文件保留。":"已保存「"+cfg.Name+"」的共享设置。"),issue!=null);
        }
        async Task RefreshShareList(string text,bool error){
            ShareBusy(true);
            try {
                state=await Task.Run(()=>Engine.Probe());
                if(!error && chosen!=null && chosen.Mode!="off" && !state.Off && !chosen.Active(state) && Shares.All().Any(x=>x.Id==chosen.Id)){
                    text="部分共享连接尚未就绪，请检查桌面和终端的状态。";error=true;
                }
                ShowShares();Display(state);
                Tell(text,error);
            }catch(Exception e){Tell(e.Message,true);}
            finally{ShareBusy(false);}
        }
        void ShowShares(List<Share> configured=null){
            var list=configured??Shares.All();
            shareRows.Children.Clear();
            int count=list.Count(x=>x.Active(state));
            shareHeading.Text=list.Count==0?"将本机文件夹直接挂载到 edualc。":count+" / "+list.Count+" 个文件夹已连接到桌面和终端";
            if(list.Count==0){
                var help=Caption("点击「添加文件夹」选择 Windows 目录。\n你可以分别设置只读或读写，随时断开。",14,"#68635C");
                help.Margin=new Thickness(12,22,12,22);help.LineHeight=25;shareRows.Children.Add(ShareCard(help));return;
            }
            foreach(var value in list){
                var x=value;
                bool online=x.Active(state);
                string status=online?"桌面和终端已连接":x.Mode=="off"?"已断开":state.Off?"启动时连接":x.Desk(state)?"仅桌面可见":x.Term(state)?"仅终端可见":"等待重连";
                var body=new StackPanel();
                var name=Caption(x.Name,17,"#292624",true);name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;
                name.MaxWidth=238;name.ToolTip=x.Name;
                bool ro=x.Mode=="ro";
                var pill=new Border{Background=Paint(online?(ro?"#E6F0FA":"#E3F5E9"):"#F1EFEC"),CornerRadius=new CornerRadius(6),Margin=new Thickness(10,0,0,0),
                    Padding=new Thickness(8,3,8,3),Child=Caption(online?"实时"+x.Access:x.Access,12,online?(ro?"#345F85":"#226846"):"#6B6861"),VerticalAlignment=VerticalAlignment.Center};
                var heading=Pair(Line(name,pill),Caption(status,12,online?"#276B50":"#7A6758"));heading.Margin=new Thickness(0,0,0,6);
                body.Children.Add(heading);
                body.Children.Add(PathRow("Windows",x.Folder));body.Children.Add(PathRow("edualc",x.Guest));
                var buttons=Line();
                Action<string,Action> add=(title,click)=>{
                    var button=ActionButton(title);button.Margin=new Thickness(0,0,8,0);
                    button.Click+=delegate{click();};buttons.Children.Add(button);
                };
                if(x.Mode=="off"){
                    add("只读连接",async ()=>await ShareOperation(x.WithMode("ro"),false,false));
                    add("读写连接",async ()=>await ShareOperation(x.WithMode("rw"),false,false));
                }else{
                    if(!online && !state.Off)add("重连",async ()=>await ShareOperation(x,false,false));
                    add(x.Mode=="rw"?"改为只读":"改为读写",async ()=>await ShareOperation(x.WithMode(x.Mode=="rw"?"ro":"rw"),false,false));
                    add("断开",async ()=>await ShareOperation(x.WithMode("off"),false,false));
                }
                add("复制路径",()=>{try{Clipboard.SetText(x.Guest);Tell("已复制  "+x.Guest);}catch{Tell("剪贴板暂不可用。",true);}});
                var forget=ActionButton("移除");forget.Foreground=Paint("#995133");forget.BorderBrush=Brushes.Transparent;
                forget.Click+=async delegate{await ShareOperation(x,true,false);};
                var tools=Pair(buttons,forget);tools.Margin=new Thickness(0,13,0,0);body.Children.Add(tools);
                shareRows.Children.Add(ShareCard(body));
            }
        }
        Window NewDialog(Window owner,string title,int width){
            var w=new Window{Title=title,Icon=Frame.Icon,Width=width,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Background=Frame.Background,Foreground=Frame.Foreground,FontFamily=Frame.FontFamily,FontSize=13,ShowInTaskbar=false,UseLayoutRounding=true};
            if(owner.IsVisible)w.Owner=owner;
            w.Resources.MergedDictionaries.Add(Frame.Resources);return w;
        }
        void PrepareShareWindow(List<Share> configured=null){
            var entries=configured??Shares.All();
            shareDialog=NewDialog(Frame,"edualc · 管理共享",682);
            shareDialog.MinWidth=602; shareDialog.MinHeight=353;
            shareDialog.Height=Math.Min(SystemParameters.WorkArea.Height-18,Math.Max(357,Math.Min(716,192+entries.Count*165)));
            shareRoot=new Grid{Background=Frame.Background};
            var basePanel=new DockPanel{Margin=new Thickness(23,19,23,18)};
            shareRoot.Children.Add(basePanel);shareDialog.Content=shareRoot;
            var title=Caption("共享文件夹",22,"#282622",true);
            shareHeading=Caption("",13,"#706B63");shareHeading.Margin=new Thickness(0,5,0,0);
            var summary=new StackPanel();summary.Children.Add(title);summary.Children.Add(shareHeading);
            shareRefresh=ActionButton("刷新");shareRefresh.Margin=new Thickness(0,0,9,0);
            shareAdd=ActionButton("＋  添加文件夹",true);
            shareBatch=ActionButton("批量添加");shareBatch.Margin=new Thickness(0,0,9,0);
            shareBatch.Click+=async delegate{
                if(changingShare)return;
                try{var group=PickBatch();if(group!=null && group.Count>0)await ConnectBatch(group);}
                catch(Exception e){Tell(e.Message,true);}
            };
            shareAdd.Click+=async delegate{
                if(changingShare)return;
                try{var added=ChooseNewFolder();if(added!=null)await ShareOperation(added,false,true);}
                catch(Exception ex){Tell(ex.Message,true);}
            };
            shareRefresh.Click+=async delegate{await RefreshShareList("已更新共享状态。",false);};
            var header=Pair(summary,Line(shareRefresh,shareBatch,shareAdd));header.Margin=new Thickness(1,0,1,19);
            DockPanel.SetDock(header,Dock.Top);basePanel.Children.Add(header);
            shareNotice=Caption("读写目录中的修改会直接保存到 Windows。断开或移除共享会保留原文件。",12,"#6D685F");
            shareNotice.Margin=new Thickness(1,8,1,0);shareNotice.MinHeight=23;
            DockPanel.SetDock(shareNotice,Dock.Bottom);basePanel.Children.Add(shareNotice);
            shareRows=new StackPanel();
            basePanel.Children.Add(new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=shareRows});
            shareDialog.Closing+=delegate(object o,System.ComponentModel.CancelEventArgs e){if(changingShare){e.Cancel=true;Tell("正在更新共享，完成后即可关闭窗口。");}};
            shareDialog.KeyDown+=delegate(object o,KeyEventArgs e){if(e.Key==Key.Escape && !changingShare)shareDialog.Close();};
            ShowShares(entries);
        }
        async Task ManageSharesAsync(){
            if(working||managing||state==null)return;
            managing=true;generation++;checking=false;
            try{
                PrepareShareWindow();
                shareDialog.ShowDialog();
            }catch(Exception ex){Warn(ex.GetBaseException().Message);}
            finally{managing=false;shareDialog=null;}
            if(!closed)await RefreshAsync();
        }
    }
}
