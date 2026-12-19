using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Text;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Text.RegularExpressions;

class Item {
    public string id, name, status;
    public long size;
    internal string path, ticket;
    internal DateTime until;
    internal bool busy,used,complete;
    internal long offset,sent;
    internal double speed;
    internal DateTime began;
    internal string Average(long bytes) {
        double seconds=(DateTime.UtcNow-began).TotalSeconds;
        return seconds<0.5?"":"   ·   میانگین ‎"+Units(bytes/seconds)+"/s‎";
    }
    internal DateTime modified;
    internal string temp;
    public static string Units(double n){
        string[] u={"B","KB","MB","GB","TB","PB","EB"};
        int i=0;while(n>=1024 && i<u.Length-1){i++;n/=1024;}
        return n.ToString("0.##")+" "+u[i];
    }
    public string Display { get {
        if(status!="در حال انتقال")return status;
        return status+"   "+(size==0?"":Math.Floor(100.0*sent/size)+"٪")+(speed>0?"   ‎"+Units(speed)+"/s‎":"");
    } }
}
class Session : IDisposable {

    public readonly object Gate=new object();
    public readonly List<Item> Out=new List<Item>(), In=new List<Item>();
    public string Url, Code, Peer, Folder;
    public bool Approved;
    public volatile bool Closed;
    public DateTime Deadline;
    string host, secret, key;
    byte[] local, mask;
    TcpListener server;
    HashSet<TcpClient> clients=new HashSet<TcpClient>();
    int attempts;
    static string Token() {
        byte[] bytes=new byte[24];
        using(var rng=RandomNumberGenerator.Create()) rng.GetBytes(bytes);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+','-').Replace('/','_');
    }
    public Session(IPAddress ip, IPAddress subnet, string folder) {
        local=ip.GetAddressBytes(); mask=subnet.GetAddressBytes(); Folder=folder;
        server=new TcpListener(ip,0);
        server.ExclusiveAddressUse=true;
        server.Start(16);
        host=server.LocalEndpoint.ToString();
        secret=Token(); Url="http://"+host+"/#"+secret;
        Deadline=DateTime.UtcNow.AddMinutes(3);
        ThreadPool.QueueUserWorkItem(_=>Accept());
    }
    void Accept() {
        try {
            while(true) {
                var c=server.AcceptTcpClient();
                var ip=((IPEndPoint)c.Client.RemoteEndPoint).Address;
                var p=ip.GetAddressBytes();
                lock(Gate) {
                    if(Closed || clients.Count>=32 || Enumerable.Range(0,4).Any(i=>(p[i]&mask[i])!=(local[i]&mask[i]))) { c.Close(); continue; }
                    clients.Add(c);
                }
                ThreadPool.QueueUserWorkItem(_=>{
                    try { Handle(c,ip.ToString()); }
                    catch(Exception) { /* disconnect or malformed HTTP, fail closed */ }
                    finally { lock(Gate){ clients.Remove(c); Monitor.PulseAll(Gate); } c.Close(); }
                });
            }
        } catch(Exception) { Dispose(); }
    }
    public void Dispose() {
        lock(Gate) {
            if(Closed)return;
            Closed=true; server.Stop();
            foreach(var c in clients) c.Close();
            foreach(var f in In.Where(x=>!x.busy))Cleanup(f);
            foreach(var f in In.Concat(Out).Where(x=>x.busy)) f.status="قطع شد";
            var end=DateTime.UtcNow.AddSeconds(2);
            while(clients.Count>0 && DateTime.UtcNow<end)Monitor.Wait(Gate,100);
        }
    }
    public void Confirm() {
        lock(Gate) if(!Closed && key!=null && !Approved && DateTime.UtcNow<Deadline) {
            Approved=true; Touch();
        }
    }
    public void Add(string path) {
        var info=new FileInfo(path);
        long n=info.Length;
        lock(Gate) Out.Add(new Item{id=Token(),path=path,name=info.Name,size=n,modified=info.LastWriteTimeUtc,status="آمادهٔ دانلود"});
    }
    static byte[] Asset(string name) {
        using(var s=typeof(Session).Assembly.GetManifestResourceStream(name))
        using(var m=new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
    }
    static void Header(Stream s,int code,long len,string type,string extra="",bool keep=false) {
        byte[] b=Encoding.ASCII.GetBytes("HTTP/1.1 "+code+(code==200?" OK":code==206?" Partial Content":" Error")+"\r\nConnection: "+(keep?"keep-alive":"close")+"\r\nContent-Length: "+len+"\r\nContent-Type: "+type+"\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: default-src 'self'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'\r\n"+extra+"\r\n");
        s.Write(b,0,b.Length);
    }
    static void Reply(Stream s,object value,int code=200) {
        var b=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(value));
        Header(s,code,b.Length,"application/json; charset=utf-8"); s.Write(b,0,b.Length);
    }
    static string Line(Stream s,ref int left) {
        var b=new StringBuilder();
        while(--left>0) {
            int c=s.ReadByte();
            if(c==13 && s.ReadByte()==10)return b.ToString();
            if(c<32 || c>126)break;
            b.Append((char)c);
        }
        throw new IOException();
    }
    void Handle(TcpClient client,string ip) {
        var s=client.GetStream();
        var input=new BufferedStream(s,32768);
        client.NoDelay=true;
        client.SendTimeout=90000;
        byte[] buffer=null;
        while(!Closed){
            client.ReceiveTimeout=20000;
            if(!Request(client,input,s,ip,ref buffer))break;
        }
    }
    bool Request(TcpClient client,Stream input,Stream s,string ip,ref byte[] buffer) {
        int left=16384;
        var req=Line(input,ref left).Split(' ');
        if(req.Length!=3 || req[2]!="HTTP/1.1")return false;
        var h=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        string line;
        while((line=Line(input,ref left))!="") {
            int i=line.IndexOf(':'); if(i<1)return false;
            h.Add(line.Substring(0,i),line.Substring(i+1).Trim());
        }
        Func<string,string> get=k=>h.ContainsKey(k)?h[k]:null;
        bool post=req[0]=="POST";
        string r=req[1];
        long length;
        if(get("Host")!=host || get("Transfer-Encoding")!=null ||
           !Number(get("Content-Length")??"0",out length) || (length!=0 && (!post || r!="/upload")) ||
           (post?get("Origin")!="http://"+host:req[0]!="GET")) {
            Reply(s,"درخواست نامعتبر",403);return false;
        }
        if(!post && (r=="/" || r=="/app.js" || r=="/font.ttf" || r=="/logo.png")) {
            var b=Asset(r=="/"?"index.html":r.Substring(1));
            Header(s,200,b.Length,r=="/"?"text/html; charset=utf-8":r=="/app.js"?"application/javascript; charset=utf-8":r=="/logo.png"?"image/png":"font/ttf");
            s.Write(b,0,b.Length); return false;
        }
        Item file=null;
        object response=null; int code=200;
        long offset=0;
        lock(Gate) {
            if(Closed || DateTime.UtcNow>=Deadline)code=410;
            else if(post && r=="/pair" && key==null && attempts++<6) {
                if(get("X-Pair")!=secret) code=403;
                else {
                    Peer=ip; key=Token(); secret=null;
                    var bytes=new byte[4];
                    using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);
                    Code=(BitConverter.ToUInt32(bytes,0)%1000000).ToString("D6");
                    response=new {key, pin=Code};
                }
            } else if(key==null || ip!=Peer)code=403;
            else if(!post && Approved && r.StartsWith("/d/")) {
                file=Out.FirstOrDefault(x=>x.ticket!=null && x.ticket==r.Substring(3) && x.until>DateTime.UtcNow);
                if(file==null || (file.used && get("Range")==null)) {file=null;code=403;}
                else if(Out.Any(x=>x.busy)) {file=null;code=409;response="دانلود قبلی هنوز در جریان است";}
                else {file.used=true;file.busy=true;Touch();}
            } else if(get("X-Key")!=key)code=403;
            else if(!post && r=="/state") {
                LastSeen=DateTime.UtcNow;
                response=Approved?(object)new {ready=true,files=Out.Select(x=>new {x.id,x.name,x.size,status=x.Display,x.busy,done=x.sent}).ToArray()}:new {ready=false,pin=Code};
            } else if(!Approved || !post)code=403;
            else if(r=="/ticket") {
                var x=Out.FirstOrDefault(a=>a.id==get("X-Id"));
                if(x==null)code=404;
                else if(Out.Any(a=>a.busy)){code=409;response="دانلود قبلی هنوز در جریان است";}
                else { Touch();x.used=false;x.ticket=Token(); x.until=Deadline; response=new {url="/d/"+x.ticket}; }
            } else if(r=="/begin") {
                long size;
                string id=get("X-Id"), name=Uri.UnescapeDataString(get("X-Name")??"");
                var x=In.FirstOrDefault(a=>a.id==id);
                if(!Number(get("X-Size"),out size)||!Regex.IsMatch(id??"","^[a-f0-9]{32}$")) {code=400;response="مشخصات فایل معتبر نیست";}
                else if(!Safe(name)) {code=400;response="نام فایل در ویندوز مجاز نیست";}
                else if(x!=null && (x.name!=name || x.size!=size)) {code=400;response="فایل تغییر کرده است";}
                else if(x!=null && x.busy){code=423;response="در انتظار اتصال قبلی";}
                else if(x!=null && x.complete)response=new {done=true,offset=x.size};
                else if(x==null && In.Count>=500) {code=429;response="برای ادامه نشست تازه شروع کنید";}
                else {
                    if(x==null) {
                        x=new Item{id=id,name=name,size=size,path=Folder,status="در صف"};
                        In.Add(x);
                    }
                    if(x.temp==null){x.path=Folder;x.began=DateTime.UtcNow;}
                    string error=Check(x);
                    if(error!=null){code=409;response=x.status=error;}
                    else {Touch();response=new {done=false,offset=x.offset};}
                }
            } else if(r=="/upload") {
                var x=In.FirstOrDefault(a=>a.id==get("X-Id"));
                if(x==null || x.complete || !Number(get("X-Offset"),out offset) || offset!=x.offset ||
                   length>x.size-offset || (length==0 && x.size!=0)) {code=409;response="موقعیت انتقال تغییر کرده است";}
                else if(In.Any(a=>a.busy)){code=423;response="در انتظار بسته شدن ارتباط قبلی";}
                else {Touch();file=x;file.busy=true;}
            } else code=404;
        }
        if(file==null) {Reply(s,response??"دسترسی پایان یافته است. در ویندوز «اتصال تازه» یا «شروع اتصال» را بزنید و QR جدید را اسکن کنید.",code);return false;}
        try {
            if(buffer==null)buffer=new byte[262144];
            if(!post){Download(s,file,get("Range"),get("If-Range"),buffer);return false;}
            client.ReceiveTimeout=90000;
            if(string.Equals(get("Expect"),"100-continue",StringComparison.OrdinalIgnoreCase)){
                var go=Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");s.Write(go,0,go.Length);
            }
            return Upload(input,s,file,length,buffer, get("Connection")!="close");
        } finally {
            lock(Gate){file.busy=false;if(Closed)Cleanup(file);}
        }
    }
    static bool Number(string text,out long n) {
        return long.TryParse(text,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out n);
    }
    public DateTime LastSeen;
    void Touch() {
        LastSeen=DateTime.UtcNow;
        Deadline=LastSeen.AddMinutes(30);
    }
    static string Check(Item f) {
        try {
            string target=Path.Combine(f.path,f.name);
            if(File.Exists(target)||Directory.Exists(target))return "فایل هم‌نام وجود دارد؛ پوشه را تغییر دهید";
            Directory.CreateDirectory(f.path);
            var drive=new DriveInfo(Path.GetPathRoot(target));
            if(drive.DriveFormat=="FAT32" && f.size>uint.MaxValue)return "برای این حجم پوشه‌ای روی NTFS یا exFAT انتخاب کنید";
            if(drive.AvailableFreeSpace<f.size-f.offset)return "فضای خالی مقصد کافی نیست";
            return null;
        } catch(Exception){return "دسترسی به پوشهٔ مقصد ممکن نیست؛ پوشه را تغییر دهید";}
    }
    static void Cleanup(Item f) {
        if(f.temp!=null)try { File.Delete(f.temp);f.temp=null; } catch(Exception){}
    }
    static bool Safe(string n) {
        return n.Length>0 && n.Length<=255 && n.IndexOfAny(Path.GetInvalidFileNameChars())<0 &&
            n==n.TrimEnd(' ','.') && !Regex.IsMatch(n,@"[\u202a-\u202e\u2066-\u2069]|^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³]) *(\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    }
    void Pump(Stream a,Stream b,long n,Item f,long position,byte[] buffer) {
        var clock=System.Diagnostics.Stopwatch.StartNew();
        long moved=0;
        lock(Gate){ f.sent=position; f.status="در حال انتقال"; }
        while(n>0) {
            if(Closed)throw new IOException();
            int got=a.Read(buffer,0,(int)Math.Min(n,buffer.Length));
            if(got==0)throw new EndOfStreamException();
            b.Write(buffer,0,got); n-=got; moved+=got;
            if(clock.ElapsedMilliseconds>=400 || n==0) {
                lock(Gate){
                    Touch();f.sent=position+moved;
                    if(clock.ElapsedMilliseconds>=200)f.speed=moved/clock.Elapsed.TotalSeconds;
                    else if(f.speed==0 && (DateTime.UtcNow-f.began).TotalSeconds>.5 && f.temp!=null)f.speed=f.sent/(DateTime.UtcNow-f.began).TotalSeconds;
                }
                position+=moved;moved=0;clock.Restart();
            }
        }
    }
    bool Upload(Stream input,Stream s,Item f,long length,byte[] buffer,bool keep) {
        bool final=f.offset+length==f.size;
        try {
            string temp=f.temp??Path.Combine(f.path,"."+Token()+".part");
            using(var w=new FileStream(temp,f.temp==null?FileMode.CreateNew:FileMode.Open,FileAccess.Write,FileShare.None,65536,FileOptions.SequentialScan)){
                f.temp=temp;
                if(w.Length<f.offset)throw new IOException();
                if(w.Length!=f.offset)w.SetLength(f.offset);
                w.Position=f.offset;
                Pump(input,w,length,f,f.offset,buffer);
                if(final)w.Flush(true);
            }
            lock(Gate){
                if(Closed)throw new IOException();
                if(final){
                    File.Move(temp,Path.Combine(f.path,f.name));
                    f.temp=null;f.complete=true;f.status="ذخیره شد"+f.Average(f.size);
                }
                f.offset+=length;
                Touch();
            }
        } catch(Exception ex){
            string error;
            bool network=ex is EndOfStreamException || ex.InnerException is SocketException;
            lock(Gate){
                f.sent=f.offset;
                error=f.status=network?"ارتباط قطع شد؛ منتظر ادامه":Check(f)??"نوشتن فایل ممکن نیست؛ دسترسی و مسیر مقصد را بررسی کنید";
            }
            Reply(s,error,network?503:409);return false;
        }
        var body=Encoding.ASCII.GetBytes("{\"offset\":"+f.offset+",\"done\":"+(final?"true":"false")+"}");
        Header(s,200,body.Length,"application/json","",keep);
        s.Write(body,0,body.Length);return keep;
    }
    void Download(Stream s,Item f,string range,string ifRange,byte[] buffer) {
        bool started=false;
        string result="ارسال ناقص؛ دوباره دانلود کنید";
        try {
            using(var a=new FileStream(f.path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan)) {
                if(a.Length!=f.size || File.GetLastWriteTimeUtc(f.path)!=f.modified) {
                    result="فایل تغییر کرده است؛ دوباره انتخاب کنید";Reply(s,result,409);return;
                }
                long first=0,last=f.size-1;
                string etag="\""+f.id+"\"";
                bool partial=range!=null && (ifRange==null || ifRange==etag);
                string extra="Accept-Ranges: bytes\r\nETag: "+etag+"\r\nContent-Disposition: attachment; filename*=UTF-8''"+Uri.EscapeDataString(f.name)+"\r\n";
                if(partial){
                    var match=Regex.Match(range,@"^bytes=(\d*)-(\d*)$");
                    string from=match.Groups[1].Value,to=match.Groups[2].Value;
                    long suffix;
                    if(from==""){
                        if(!Number(to,out suffix))suffix=0;
                        first=Math.Max(0,f.size-suffix);
                    } else {
                        if(!Number(from,out first))first=-1;
                        if(to!="" && !Number(to,out last))last=-1;
                        last=Math.Min(last,f.size-1);
                    }
                    if(first<0 || first>last){
                        Header(s,416,0,"application/octet-stream","Content-Range: bytes */"+f.size+"\r\n");return;
                    }
                    extra+="Content-Range: bytes "+first+"-"+last+"/"+f.size+"\r\n";
                }
                a.Position=first;started=true;f.began=DateTime.UtcNow;f.speed=0;
                Header(s,partial?206:200,last-first+1,"application/octet-stream",extra);
                Pump(a,s,last-first+1,f,first,buffer);
                result=last==f.size-1?"پایان ارسال؛ در Files بررسی کنید"+f.Average(last-first+1):"بخشی از فایل ارسال شد";
            }
        }catch(Exception){
            if(!started){result="دسترسی به فایل ممکن نیست؛ دوباره انتخاب کنید";Reply(s,result,409);}
        }finally{
            lock(Gate){f.status=Closed?"قطع شد":result;f.until=Deadline;}
        }
    }
}

