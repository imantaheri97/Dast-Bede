using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Net.NetworkInformation;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using QRCoder;

partial class Desktop {
    Window w;
    Session session;
    T Get<T>(string n) where T:class {return w.FindName(n) as T;}
    void Show(string n,bool yes){Get<UIElement>(n).Visibility=yes?Visibility.Visible:Visibility.Collapsed;}
    void Set(string n,string value){Get<TextBlock>(n).Text=value;}
    void Click(string n,Action a){Get<Button>(n).Click+=(o,e)=>{try {Set("Error","");a();Refresh();}catch(Exception){Set("Error","عملیات انجام نشد. شبکه و دسترسی به فایل را بررسی کنید.");}};}
    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id,uint flags,IntPtr token,out IntPtr p);
    string folder;
    [STAThread] static void Main() {
        AppDomain.CurrentDomain.AssemblyResolve+=(o,e)=>{
            if(new AssemblyName(e.Name).Name!="QRCoder")return null;
            using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("qr"))
            using(var m=new MemoryStream()){s.CopyTo(m);return Assembly.Load(m.ToArray());}
        };
        var app=new Application();
        new Desktop().Run(app);
    }
    void Run(Application app) {
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("ui"))
            w=(Window)XamlReader.Load(s);
        using(var image=Assembly.GetExecutingAssembly().GetManifestResourceStream("logo.png")) {
            w.Icon=BitmapFrame.Create(image,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
            Get<Image>("Brand").Source=w.Icon;
        }
        w.FontFamily=new FontFamily(new Uri("pack://application:,,,/"),"./#Vazirmatn");
        IntPtr p;
        folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
        if(SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"),0,IntPtr.Zero,out p)==0) {
            folder=Marshal.PtrToStringUni(p); Marshal.FreeCoTaskMem(p);
        }
        folder=Path.Combine(folder,"دست بده");
        var nets=Get<ComboBox>("Nets");
        foreach(var net in NetworkInterface.GetAllNetworkInterfaces().Where(x=>x.OperationalStatus==OperationalStatus.Up).OrderByDescending(x=>x.GetIPProperties().GatewayAddresses.Count)) {
            foreach(var addr in net.GetIPProperties().UnicastAddresses) {
                byte[] b=addr.Address.GetAddressBytes();
                if(b.Length==4 && (b[0]==10 || b[0]==192&&b[1]==168 || b[0]==172&&b[1]>=16&&b[1]<=31))
                    nets.Items.Add(new ComboBoxItem {Content=net.Name+"    "+addr.Address,Tag=addr});
            }
        }
        nets.SelectedIndex=0;
        Click("Start",()=>{
            if(nets.SelectedItem==null){Set("Error","به شبکهٔ خانگی وصل شوید و برنامه را دوباره باز کنید.");return;}
            var addr=(UnicastIPAddressInformation)((ComboBoxItem)nets.SelectedItem).Tag;
            Begin(addr.Address,addr.IPv4Mask);
        });
        Click("Browse",()=>{
            using(var dlg=new System.Windows.Forms.FolderBrowserDialog()){
                dlg.SelectedPath=folder;
                if(dlg.ShowDialog()==System.Windows.Forms.DialogResult.OK) {
                    if(new DriveInfo(Path.GetPathRoot(dlg.SelectedPath)).DriveType==DriveType.Network)throw new IOException();
                    folder=dlg.SelectedPath;
                    if(session!=null)lock(session.Gate)session.Folder=folder;
                }
            }
        });
        Click("Choose",()=>{
            var dlg=new Microsoft.Win32.OpenFileDialog{Multiselect=true,Title="انتخاب فایل برای آیفون"};
            var current=session;
            if(dlg.ShowDialog(w)==true && current==session) foreach(var f in dlg.FileNames)current.Add(f);
        });
        Click("Confirm",()=>session.Confirm());
        Click("Stop",End);
        Click("Renew",()=>{
            if(MessageBox.Show(w,"اتصال قبلی بسته و فایل‌های ناتمام حذف می‌شوند. کد تازه بسازم؟","اتصال تازه",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            var addr=(UnicastIPAddressInformation)((ComboBoxItem)nets.SelectedItem).Tag;
            End(); Begin(addr.Address,addr.IPv4Mask);
        });
        Click("Copy",()=>{Clipboard.SetText(session.Url);Get<Button>("Copy").Content="کپی شد";});
        w.Closed+=(o,e)=>End();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(350)};
        timer.Tick+=(o,e)=>Refresh(); timer.Start();
        Refresh();
#if TEST
        Test();
#else
        app.Run(w);
#endif
    }
    void Begin(IPAddress ip,IPAddress mask) {
        session=new Session(ip,mask,folder);
        try {
            using(var gen=new QRCodeGenerator())
            using(var data=gen.CreateQrCode(session.Url,QRCodeGenerator.ECCLevel.M))
            using(var qr=new PngByteQRCode(data))
            using(var stream=new MemoryStream(qr.GetGraphic(8))) {
                var img=new BitmapImage();
                img.BeginInit();img.CacheOption=BitmapCacheOption.OnLoad;img.StreamSource=stream;img.EndInit();
                Get<Image>("Qr").Source=img;
            }
            Get<TextBox>("Link").Text=session.Url;
            Get<Button>("Copy").Content="کپی لینک";
        } catch {End();throw;}
    }
    void End(){
        if(session!=null)session.Dispose();session=null;
        Get<Image>("Qr").Source=null;Get<TextBox>("Link").Clear();
        Get<StackPanel>("Sent").Children.Clear();Get<StackPanel>("Received").Children.Clear();
    }
    void Rows(string n,System.Collections.Generic.List<Item> items) {
        var panel=Get<StackPanel>(n);
        for(int i=0;i<items.Count;i++) {
            if(i==panel.Children.Count) {
                var group=new StackPanel{Margin=new Thickness(0,10,0,4)};
                group.Children.Add(new TextBlock{FontSize=15,FontWeight=FontWeights.SemiBold});
                group.Children.Add(new TextBlock{FontSize=13,Foreground=Brushes.SlateGray});
                group.Children.Add(new ProgressBar{Minimum=0,Maximum=1,Height=5,Margin=new Thickness(0,5,0,0),Foreground=Brushes.RoyalBlue,Background=Brushes.AliceBlue,BorderThickness=new Thickness(0)});
                panel.Children.Add(group);
            }
            var f=items[i];
            var row=(StackPanel)panel.Children[i];
            ((TextBlock)row.Children[0]).Text=f.name;
            ((TextBlock)row.Children[1]).Text="‎"+Item.Units(f.size)+"‎    ·    "+f.Display;
            var bar=(ProgressBar)row.Children[2];
            bar.Visibility=f.busy||f.status=="در حال انتقال"?Visibility.Visible:Visibility.Collapsed;
            bar.Value=f.size>0?(double)f.sent/f.size:0;
        }
    }
    void Refresh() {
        if(session!=null && (session.Closed||DateTime.UtcNow>=session.Deadline)) {End();Set("Error","نشست پایان یافت. برای ادامه دوباره متصل شوید.");}
        Set("Folder",folder);
        bool on=session!=null;
        Show("Renew",on && session.Code!=null);Show("Setup",!on);Show("Stop",on);Show("Clock",on);
        if(!on) {
            Set("TitleLine","اتصال به آیفون");Show("Scan",false);Show("Pair",false);
            Show("SendCard",false);Show("ReceiveCard",true);return;
        }
        lock(session.Gate) {
            bool ready=session.Approved, scan=session.Code==null;
            Show("Scan",scan);Show("Pair",!scan&&!ready);
            Show("SendCard",ready);Show("ReceiveCard",ready);
            bool lost=ready && (DateTime.UtcNow-session.LastSeen).TotalSeconds>12;
            Set("TitleLine",lost?"در انتظار آیفون":scan?"اسکن با آیفون":ready?"آیفون متصل است":"بررسی کد یک‌بارمصرف");
            Set("Pin",session.Code);
            Set("Clock",lost?"همان برگهٔ Safari را باز کنید. اگر برگه بسته شده، «اتصال تازه» را بزنید.":(ready?"تا قطع خودکار در صورت بی‌کاری":"اعتبار اتصال")+"   "+(session.Deadline-DateTime.UtcNow).ToString(@"mm\:ss")+(ready?"   ·   Safari را باز نگه دارید.":""));
            Rows("Sent",session.Out);Rows("Received",session.In);
        }
    }
}

