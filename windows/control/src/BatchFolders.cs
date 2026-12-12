using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EdualcControl {
    sealed partial class PanelWindow {
        // Reserve names across both saved mappings and the current draft. Each
        // mapping has its own access mode, connection and /workspace/project child.
        internal static int AppendFolders(List<Share> draft,IEnumerable<Share> saved,IEnumerable<string> paths){
            var known=saved.Concat(draft).ToList();
            var dirs=new HashSet<string>(known.Select(x=>x.Folder),StringComparer.OrdinalIgnoreCase);
            var names=new HashSet<string>(known.Select(x=>x.Name),StringComparer.OrdinalIgnoreCase);
            int before=draft.Count;
            foreach(string input in paths){
                string folder=Path.GetFullPath(input).TrimEnd('\\');
                if(!dirs.Add(folder))continue;
                string baseName=SuggestName(folder);
                if(String.IsNullOrWhiteSpace(baseName))baseName="folder";
                string name=baseName;
                for(int i=2;!names.Add(name);i++)name=baseName+"-"+i;
                var cfg=new Share{Folder=folder,Name=name,Mode="ro"};
                Shares.Check(cfg);
                draft.Add(cfg);
            }
            return draft.Count-before;
        }

        internal static void CheckBatch(IEnumerable<Share> draft,IEnumerable<Share> saved) {
            var names=new HashSet<string>(saved.Select(s=>s.Name),StringComparer.OrdinalIgnoreCase);
            var dirs=new HashSet<string>(saved.Select(s=>s.Folder),StringComparer.OrdinalIgnoreCase);
            foreach(var item in draft){
                Shares.Check(item);
                if(!names.Add(item.Name))throw new IOException("挂载名称重复，请修改「"+item.Name+"」。");
                if(!dirs.Add(item.Folder))throw new IOException("已有相同的 Windows 文件夹。");
                if(!Directory.Exists(item.Folder))throw new IOException("找不到文件夹 "+item.Folder);
            }
        }

        List<Share> PickBatch(){
            var selected=FolderPicker.Choose(shareDialog,true);
            if(selected.Length==0)return null;
            var draft=new List<Share>();
            AppendFolders(draft,Shares.All(),selected);
            if(draft.Count==0){Tell("所选文件夹均已在共享列表中。");return null;}
            var dialog=PrepareBatch(draft,Shares.All());
            return dialog.ShowDialog()==true?draft:null;
        }
        Window PrepareBatch(List<Share> draft,List<Share> existing){
            var dialog=NewDialog(shareDialog,"edualc · 批量添加",704);
            dialog.MinWidth=584;dialog.MinHeight=366;
            dialog.Height=Math.Min(SystemParameters.WorkArea.Height-16,Math.Min(730,Math.Max(376,232+draft.Count*137)));
            var panel=new DockPanel{Margin=new Thickness(22,18,22,18)};
            var paper=new Grid{Background=Frame.Background};paper.Children.Add(panel);dialog.Content=paper;
            var more=ActionButton("＋  继续选择");
            var title=Caption("批量添加共享文件夹",20,"#282622",true);
            var subtitle=Caption("每个文件夹在 /workspace/project/ 下对应一个目录。",12,"#6D685F");
            subtitle.Margin=new Thickness(0,5,0,0);
            var titles=new StackPanel();titles.Children.Add(title);titles.Children.Add(subtitle);
            var head=Pair(titles,more);head.Margin=new Thickness(0,0,0,16);
            DockPanel.SetDock(head,Dock.Top);panel.Children.Add(head);
            var footer=new StackPanel();
            var hint=Caption("",12,"#6D685F");hint.Margin=new Thickness(0,8,0,13);hint.LineHeight=20;
            footer.Children.Add(hint);
            var cancel=ActionButton("取消");cancel.IsCancel=true;cancel.Margin=new Thickness(0,0,10,0);
            var save=ActionButton("确认挂载",true);
            var actions=Line(cancel,save);actions.HorizontalAlignment=HorizontalAlignment.Right;
            footer.Children.Add(actions);DockPanel.SetDock(footer,Dock.Bottom);panel.Children.Add(footer);
            var rows=new StackPanel();
            var scroll=new ScrollViewer{Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
            panel.Children.Add(scroll);
            Action summary=delegate{
                int writable=draft.Count(x=>x.Mode=="rw");
                save.IsEnabled=draft.Count>0;
                save.Content=(state.Off?"保存 ":"确认挂载 ")+draft.Count+" 个目录";
                var names=new HashSet<string>(existing.Select(x=>x.Name),StringComparer.OrdinalIgnoreCase);
                foreach(var cfg in draft){
                    try{
                        Shares.Check(cfg);
                        if(!names.Add(cfg.Name))throw new IOException("挂载名称「"+cfg.Name+"」已使用，请改成不同的名称。");
                    }catch(IOException ex){
                        save.IsEnabled=false;hint.Foreground=Paint("#993721");hint.Text=ex.Message;return;
                    }
                }
                hint.Foreground=Paint(writable>0?"#984424":"#6D685F");
                hint.Text=draft.Count==0?"请点「继续选择」添加共享文件夹。":writable>0?
                    writable+" 个目录允许读写。编辑和删除会直接影响 Windows 原文件。":"当前均为只读。勾选「允许读写」后，edualc 可以直接修改对应目录中的原文件。";
            };
            Action render=null;
            render=delegate{
                rows.Children.Clear();
                foreach(var item in draft){
                    var x=item;
                    var card=new StackPanel();
                    var drop=ActionButton("移除");drop.Padding=new Thickness(8,2,8,2);drop.MinHeight=24;
                    drop.Foreground=Paint("#995133");drop.BorderBrush=System.Windows.Media.Brushes.Transparent;
                    drop.Click+=delegate{draft.Remove(x);render();};
                    var folder=PathRow("Windows",x.Folder);folder.Margin=new Thickness(0,0,9,0);
                    card.Children.Add(Pair(folder,drop));
                    var name=Input("挂载名称");name.Text=x.Name;name.Margin=new Thickness(0,7,16,2);
                    var write=new CheckBox{Content="允许读写",IsChecked=x.Mode=="rw",VerticalAlignment=VerticalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,Margin=new Thickness(0,3,9,0)};
                    write.Click+=delegate{x.Mode=write.IsChecked==true?"rw":"ro";summary();};
                    var inputRow=new DockPanel();
                    var field=Caption("挂载名称",12,"#736D65");field.Width=82;
                    inputRow.Children.Add(field);inputRow.Children.Add(name);
                    card.Children.Add(Pair(inputRow,write));
                    TextBlock addressLabel;
                    var address=PathRow("edualc",x.Guest,out addressLabel);
                    name.TextChanged+=delegate{
                        x.Name=name.Text.Trim();
                        addressLabel.Text=x.Guest;addressLabel.ToolTip=x.Guest;
                        summary();
                    };
                    card.Children.Add(address);rows.Children.Add(ShareCard(card));
                }
                summary();
            };
            more.Click+=delegate{
                try{
                    var paths=FolderPicker.Choose(dialog,true);
                    if(paths.Length==0)return;
                    int n=AppendFolders(draft,Shares.All(),paths);render();
                    if(n==0)hint.Text="这些文件夹已经添加过了。";else scroll.ScrollToBottom();
                }catch(Exception ex){render();hint.Text=ex.Message;}
            };
            save.Click+=delegate{
                try{CheckBatch(draft,Shares.All());dialog.DialogResult=true;}
                catch(Exception e){hint.Foreground=Paint("#9B3A23");hint.Text=e.Message;}
            };
            render();
            return dialog;
        }
        async Task ConnectBatch(List<Share> items){
            if(changingShare || items.Count==0)return;
            ShareBusy(true);
            var errors=new List<string>();
            int saved=0;
            for(int i=0;i<items.Count;i++){
                var cfg=items[i];
                Tell("正在设置 "+(i+1)+" / "+items.Count+"    "+cfg.Name);
                try{
                    await Task.Run(()=>Shares.Apply(cfg,false,true));
                    if(saved==0)chosen=cfg;
                    saved++;
                }catch(Exception error){errors.Add(cfg.Name+"  "+error.Message);}
            }
            string result="已保存 "+saved+" / "+items.Count+" 个共享目录。";
            await RefreshShareList(result,errors.Count!=0);
            if(errors.Count>0)MessageBox.Show(shareDialog,result+"\n\n"+String.Join("\n",errors),"部分目录未能添加",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }
}
