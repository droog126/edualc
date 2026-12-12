using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EdualcControl {
    sealed partial class PanelWindow {
        // Render the actual WPF panels. Only deterministic example paths go into
        // public documentation. Do not use a live session or real folder names.
        public void CaptureDocumentation(){
            var folders=new List<Share>{
                new Share{Name="client", Folder=@"D:\work\client",Mode="rw"},
                new Share{Name="assets", Folder=@"E:\design\assets",Mode="ro"},
                new Share{Name="client-2", Folder=@"E:\archive\client",Mode="ro"}
            };
            var active=ControlTests.Live();
            active.Time=new DateTime(2026,1,1,10,24,18);
            foreach(var folder in folders) {
                active.TerminalShares.Add(folder.Id);
                active.DesktopShares.Add(folder.Id);
            }
            Display(active,folders);
            Button("OpenFolder").IsEnabled=true;
            CapturePanel(Get<Grid>("Page"),674,"control-center");
            PrepareShareWindow(folders);
            CapturePanel(shareRoot,666,"shared-folders");
            var batch=PrepareBatch(folders,new List<Share>());
            CapturePanel((FrameworkElement)batch.Content,688,"batch-add");
        }
        static void CapturePanel(FrameworkElement panel,int width,string filename){
            const int scale=2;
            TextOptions.SetTextFormattingMode(panel,TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(panel,TextRenderingMode.Grayscale);
            panel.Measure(new Size(width,Double.PositiveInfinity));
            int height=(int)Math.Ceiling(panel.DesiredSize.Height);
            panel.Arrange(new Rect(0,0,width,height));panel.UpdateLayout();
            var render=new RenderTargetBitmap(width*scale,height*scale,96*scale,96*scale,PixelFormats.Pbgra32);
            render.Render(panel);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(render));
            string folder=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"..\images"));
            Directory.CreateDirectory(folder);
            using(var output=File.Create(Path.Combine(folder,filename+".png")))encoder.Save(output);
            Console.WriteLine("Captured "+filename+" "+render.PixelWidth+"x"+render.PixelHeight);
        }
    }
}
