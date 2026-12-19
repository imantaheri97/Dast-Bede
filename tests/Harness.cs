using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Net;
partial class Desktop {
    void Snap(string name) {
        Refresh();
        w.Measure(new Size(504,636));w.Arrange(new Rect(0,0,504,636));w.UpdateLayout();
        var root=Get<FrameworkElement>("Root");
        var bmp=new RenderTargetBitmap(504,636,96,96,PixelFormats.Pbgra32);
        var v=new DrawingVisual();
        using(var d=v.RenderOpen()) {
            d.DrawRectangle(w.Background,null,new Rect(0,0,504,636));
            if(w.FlowDirection==FlowDirection.RightToLeft)d.PushTransform(new ScaleTransform(-1,1,252,0)); d.DrawRectangle(new VisualBrush(root),null,new Rect(23,18,root.ActualWidth,root.ActualHeight));
        }
        bmp.Render(v);
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
        using(var stream=File.Create(name+".png"))enc.Save(stream);
    }
    void Test(){
        try{
            folder=Path.GetFullPath("received");
            Directory.CreateDirectory(folder);
            w.WindowStartupLocation=WindowStartupLocation.Manual; w.Left=-15000;w.ShowInTaskbar=false;w.ShowActivated=false;w.Show(); Begin(IPAddress.Loopback,IPAddress.Parse("255.0.0.0"));
            Snap("scan");
            File.WriteAllText("url",session.Url);
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
            timer.Tick+=(o,e)=>{
                if(session==null || File.Exists("stop")) {End();Application.Current.Shutdown();return;}
                if(session.Code!=null && !session.Approved) {
                    File.WriteAllText("code",session.Code);
                    if(File.Exists("yes")) {
                        session.Confirm();
                        foreach(var f in Directory.GetFiles("samples"))session.Add(Path.GetFullPath(f));
                        Snap("desktop");
                    }
                }
            };
            timer.Start();Application.Current.Run();
        }catch(Exception e){File.WriteAllText("failure",e.ToString());}
    }
}



