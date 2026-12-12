using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace EdualcControl {
    sealed partial class PanelWindow {
        Window newFolderDialog;
        TextBox sourceBox,nameBox;
        TextBlock targetNote,modeNote;
        RadioButton allowRead,allowWrite;
        Share selectedFolder;
        static TextBox Input(string hint){
            return new TextBox{ToolTip=hint,Padding=new Thickness(9,7,9,7),BorderBrush=Paint("#DCD7CE"),Background=System.Windows.Media.Brushes.White,
                VerticalContentAlignment=VerticalAlignment.Center,MinHeight=36};
        }
        void AddLabel(StackPanel p,string text){
            var label=Caption(text,13,"#44403A",true);label.Margin=new Thickness(0,15,0,7);p.Children.Add(label);
        }
        static string SuggestName(string s){
            var leaf=Path.GetFileName(s.Trim().Trim('"').TrimEnd('\\','/'));
            var v=Regex.Replace(leaf,@"[^\p{L}\p{N}_ \.（）()\-]","_").Trim(' ','.','-');
            return v.Length>50?v.Substring(0,50):v;
        }
        Share ReadNewFolder(){
            var path=sourceBox.Text.Trim().Trim('"');
            if(!Regex.IsMatch(path,@"^[a-zA-Z]:[\\/].+"))throw new IOException("请先选择本机文件夹。");
            string clean=Path.GetFullPath(path).TrimEnd('\\');
            var x=new Share{Folder=clean,Name=nameBox.Text.Trim(),Mode=allowWrite.IsChecked==true?"rw":"ro"};
            Shares.Check(x);
            if(!Directory.Exists(x.Folder))throw new IOException("文件夹不存在，请检查路径。");
            if(Shares.All().Any(y=>y.Name.Equals(x.Name,StringComparison.OrdinalIgnoreCase))) throw new IOException("已有同名共享，请更换挂载名称。");
            if(Shares.All().Any(y=>y.Folder.Equals(x.Folder,StringComparison.OrdinalIgnoreCase))) throw new IOException("此文件夹已经在共享列表里。");
            return x;
        }
        void PrepareNewFolder(){
            selectedFolder=null;
            newFolderDialog=NewDialog(shareDialog,"edualc · 添加文件夹",550);
            newFolderDialog.SizeToContent=SizeToContent.Height;newFolderDialog.ResizeMode=ResizeMode.NoResize;
            newFolderDialog.MaxHeight=SystemParameters.WorkArea.Height-14;
            var form=new StackPanel{Margin=new Thickness(24,20,24,22),Background=Frame.Background};
            var paper=new Grid{Background=Frame.Background};paper.Children.Add(form);
            newFolderDialog.Content=new ScrollViewer{Content=paper,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
            form.Children.Add(Caption("添加共享文件夹",21,"#292622",true));
            AddLabel(form,"Windows 文件夹");
            var browse=ActionButton("浏览…");
            sourceBox=Input("选择文件夹或粘贴路径");sourceBox.Margin=new Thickness(0,0,9,0);
            form.Children.Add(Pair(sourceBox,browse));
            AddLabel(form,"挂载名称");
            nameBox=Input("可以自定义在 edualc 中使用的文件夹名称");
            form.Children.Add(nameBox);
            targetNote=Caption("/workspace/project/",13,"#6D685F");targetNote.Margin=new Thickness(0,6,0,0);form.Children.Add(targetNote);
            AddLabel(form,"访问权限");
            allowRead=new RadioButton{Content="只读",IsChecked=true,Margin=new Thickness(0,0,27,0),VerticalContentAlignment=VerticalAlignment.Center};
            allowWrite=new RadioButton{Content="读写",VerticalContentAlignment=VerticalAlignment.Center};
            form.Children.Add(Line(allowRead,allowWrite));
            modeNote=Caption("",13,"#666159");modeNote.Margin=new Thickness(0,12,0,19);modeNote.LineHeight=21;
            form.Children.Add(modeNote);
            Action explain=delegate{
                bool rw=allowWrite.IsChecked==true;
                modeNote.Foreground=Paint(rw?"#914427":"#68645F");
                modeNote.Text=rw?"桌面和终端可直接编辑和删除这个文件夹及子目录中的 Windows 原文件。":"桌面和终端可以查看所选目录和子目录的文件，不能修改 Windows 原文件。";
            };
            allowRead.Checked+=delegate{explain();};allowWrite.Checked+=delegate{explain();};explain();
            var cancel=ActionButton("取消");cancel.IsCancel=true;cancel.Margin=new Thickness(0,0,9,0);
            var save=ActionButton(state!=null && state.Off?"保存设置":"确认挂载",true);
            save.Click+=delegate{
                try{selectedFolder=ReadNewFolder();newFolderDialog.DialogResult=true;}
                catch(Exception ex){MessageBox.Show(newFolderDialog,ex.Message,"检查共享设置",MessageBoxButton.OK,MessageBoxImage.Warning);}
            };
            var actions=Line(cancel,save);actions.HorizontalAlignment=HorizontalAlignment.Right;form.Children.Add(actions);
            string last="";
            sourceBox.TextChanged+=delegate{
                try{
                    string hint=SuggestName(sourceBox.Text);
                    if(nameBox.Text==""||nameBox.Text==last)nameBox.Text=hint;
                    last=hint;
                }catch{}
            };
            nameBox.TextChanged+=delegate{targetNote.Text="/workspace/project/"+nameBox.Text.Trim();};
            browse.Click+=delegate{
                try{var paths=FolderPicker.Choose(newFolderDialog);if(paths.Length!=0)sourceBox.Text=paths[0];}
                catch(Exception ex){MessageBox.Show(newFolderDialog,ex.Message,"也可以直接粘贴路径");}
            };
        }
        Share ChooseNewFolder(){
            PrepareNewFolder();
            return newFolderDialog.ShowDialog()==true?selectedFolder:null;
        }
    }
}
