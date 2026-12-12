using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EdualcControl {
    sealed partial class PanelWindow {
        public void Preview(string sample) {
            var status=sample=="live"?Engine.Probe():new RuntimeState();
            if(sample=="copy" || sample=="issue") {
                status.Vm=status.SshPort=status.Guest=status.HostTools=true;
                status.Services=3;
                status.Tunnel=sample=="copy";
                foreach(var folder in Shares.All().Where(x=>x.Mode!="off")){
                    status.DesktopShares.Add(folder.Id);
                    status.TerminalShares.Add(folder.Id);
                }
                for(var i=0;i<4;i++) status.Pages[i]=status.Tunnel;
            }
            if(sample!="initial") Display(status);
            if(sample=="busy") Busy("正在启动","正在启动虚拟机和容器…");
            FrameworkElement root=Get<Grid>("Page");
            var width=674;
            if(sample=="shares"||sample=="add"){
                if(sample=="shares"){status=Engine.Probe();Display(status);}
                PrepareShareWindow();
                root=shareRoot;width=666;
                if(sample=="add"){state.Vm=true;PrepareNewFolder();sourceBox.Text=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"项目资料");root=(FrameworkElement)newFolderDialog.Content;root= (FrameworkElement)((ScrollViewer)root).Content; width=534;}
            }
            root.Measure(new Size(width,Double.PositiveInfinity));
            var height=(int)Math.Ceiling(root.DesiredSize.Height);
            root.Arrange(new Rect(0,0,width,height)); root.UpdateLayout();
            var bmp=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            bmp.Render(root);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
            using(var f=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"src","preview-"+sample+".png")))enc.Save(f);
            Console.WriteLine("content="+width+"x"+height);
        }
    }
}
