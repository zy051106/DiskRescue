using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

sealed class TransferRequest {
    public string Id=Guid.NewGuid().ToString("N"), Target;
    public string[] Inputs;
    public string PriorId;
    public bool Verify,Chinese;
    public int WorkerLimit=0; // Optional upper bound, never overrides device safety limits.
    public int[] Protected=new int[0];
    public Dictionary<string,string> Volumes=new Dictionary<string,string>();
    public string State="Ready";
}
sealed class TransferProgress {
    public long ScanMs,CopyMs,PublishMs;
    public long OpenTicks,NativeTicks,FinishTicks;
    public long HandleTicks,SlowOpens,MaxOpenTicks;
    public long Bytes,Total,Traffic,Free,InFlight,Activity;
    public int Good,Failed,Skipped,Count,Workers;
    public string Phase="Scanning",Current="",Note="";
}
sealed class Mark {
    public string Source,Dest,Part,Status,Message,Hash;
    public long Size,Modified,Offset;
}
static class Jobs {
    public static string Home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DiskRescue","Jobs");
    [ThreadStatic] static JavaScriptSerializer codec;
    static JavaScriptSerializer Codec=>codec??(codec=new JavaScriptSerializer{MaxJsonLength=16777216});
    public static string Json(object x)=>Codec.Serialize(x);
    public static T Parse<T>(string s)=>Codec.Deserialize<T>(s);
    public static string PathFor(string id){
        if(!Guid.TryParseExact(id,"N",out var guid))throw new InvalidDataException();
        return Path.Combine(Home,guid.ToString("N")+".job");
    }
    public static void Save(TransferRequest job){
        Guard.CheckLinks(Home);Directory.CreateDirectory(Home);
        var path=PathFor(job.Id);var tmp=path+Guid.NewGuid().ToString("N");
        using(var f=new StreamWriter(new FileStream(tmp,FileMode.CreateNew,FileAccess.Write)))f.Write(Json(job));
        if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
    }
    public static int Worker(){
        if(Environment.GetEnvironmentVariable("DISKRESCUE_EPHEMERAL")=="1")
            Home=Path.Combine(Path.GetTempPath(),"RescueTest-"+Guid.NewGuid().ToString("N"));
        Console.SetIn(new StreamReader(Console.OpenStandardInput(),new UTF8Encoding(false)));
        Console.SetOut(new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true});
        try{
            var req=Parse<TransferRequest>(Console.ReadLine());
            var engine=new TransferEngine(req);
            Task.Run(()=>{string line;while((line=Console.ReadLine())!=null)engine.Command(line);engine.Command("pause");});
            using(var tick=new System.Threading.Timer(_=>Console.WriteLine(Json(engine.Status)),null,0,250)){
                engine.Run();
            }
            Console.WriteLine(Json(engine.Status));return 0;
        }catch(Exception e){Console.WriteLine(Json(new TransferProgress{Phase="Error",Note=e.Message}));return 1;}
    }
}
sealed class TransferEngine {
    const int MiB=1048576,Block=16*MiB;
    readonly TransferRequest job;
    public readonly TransferProgress Status=new TransferProgress();
    readonly object gate=new object();
    readonly Dictionary<string,Mark> ledger=new Dictionary<string,Mark>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> reserved=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> inputs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly List<Mark> queue=new List<Mark>();
    string stage,finalFolder;
    bool pinned,systemBatch;
    bool parentPinned;
    readonly List<KeyValuePair<Mark,string>> ready=new List<KeyValuePair<Mark,string>>();
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateDirectoryW(string path,IntPtr security);
    readonly ConcurrentDictionary<string,byte> active=new ConcurrentDictionary<string,byte>();
    readonly ConcurrentDictionary<string,byte> skip=new ConcurrentDictionary<string,byte>();
    readonly ConcurrentDictionary<int,ConcurrentBag<byte[]>> pool=new ConcurrentDictionary<int,ConcurrentBag<byte[]>>();
    volatile string stop;
    string dest;
    bool fat,directLock;
    int max=8;
    readonly string system=Root(Environment.SystemDirectory);
    StreamWriter log;
    readonly Stopwatch clock=Stopwatch.StartNew();
    long lastTune,lastTraffic,latency,count;
    double lastRate,lastLatency;
    public TransferEngine(TransferRequest request){job=request;}
    string T(string en,string cn)=>job.Chinese?cn:en;
    public void Command(string c){
        if(c=="pause"||c=="cancel")stop=c;
        if(c.StartsWith("skip:")&&active.ContainsKey(c.Substring(5)))skip[c.Substring(5)]=1;
    }
    void Check(string file=""){
        if(stop!=null||skip.ContainsKey(file))throw new OperationCanceledException();
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool GetVolumeNameForVolumeMountPoint(string name,StringBuilder vol,int length);
    static string Identity(string root){
        var b=new StringBuilder(128);
        if(!GetVolumeNameForVolumeMountPoint(root,b,b.Capacity))throw new IOException("Cannot verify volume / 无法确认卷");
        return b.ToString();
    }
    static string Root(string s)=>Path.GetPathRoot(s).ToUpperInvariant();
    static string Normalize(string raw){
        if(string.IsNullOrEmpty(raw)||raw.Length<3||raw[1]!=':'||raw[2]!='\\'||raw.Substring(2).Contains(":"))
            throw new IOException("Local absolute path required / 仅支持本地绝对路径");
        var full=Path.GetFullPath(raw);
        return full.Length>3?full.TrimEnd('\\'):full;
    }
    static bool Under(string child,string dir)=>child.Equals(dir,StringComparison.OrdinalIgnoreCase)||
        child.StartsWith(dir.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase);
    static void Physical(string root,int[] blocked){
        foreach(var disk in blocked)Native.CheckVolume(root,disk);
    }
    void Bind(string path){
        string root=Root(path),id=Identity(root);
        if(job.Volumes.TryGetValue(root,out var old)&&old!=id)
            throw new IOException(T("Volume changed. Reconnect the original disk.","卷已更换，请重新连接原磁盘。"));
        job.Volumes[root]=id;
    }
    void Destination(){
        if(job.Volumes[Root(dest)]!=Identity(Root(dest)))throw new Gone("Destination changed / 目标盘已更换");
        Physical(Root(dest),job.Protected);
    }
    int Limit(string a,string b){
        try{
            bool removable=new DriveInfo(a).DriveType==DriveType.Removable||new DriveInfo(b).DriveType==DriveType.Removable;
            if(removable)return a==b?1:4;
            if(Native.SeekPenalty(a)!=false||a!=b&&Native.SeekPenalty(b)!=false)return 1;
            return 8;
        }catch{return 1;}
    }
    void Record(Mark m,string state,string reason=""){
        m.Status=state;m.Message=reason;
        string line=Jobs.Json(m);
        lock(gate){
            log.WriteLine(line);
            if(state!="Done"||Status.Good%64==0)log.Flush();
        }
    }
    void Problem(Mark m,Exception e){
        Record(m,"Error",e.Message);Status.Note=e.Message;
        Interlocked.Increment(ref Status.Failed);
    }
    string Unique(string name){
        lock(gate){
            string s=name;
            for(int i=2;reserved.Contains(s)||File.Exists(s)||Directory.Exists(s);i++)
                s=Path.Combine(Path.GetDirectoryName(name),Path.GetFileNameWithoutExtension(name)+" ("+i+")"+Path.GetExtension(name));
            reserved.Add(s);return s;
        }
    }

    void Scan(string path,string target,int depth,FileSystemInfo info=null,bool fresh=false){
        Check();
        if(!inputs.Add(path))return;
        var m=new Mark{Source=path,Dest=target};
        try{
            if(depth>128)throw new IOException("Directory depth limit");
            var f=info??new FileInfo(path);
            var attr=f.Attributes;
            if((attr&FileAttributes.ReparsePoint)!=0){
                Record(m,"Skipped","Reparse point");Status.Skipped++;return;
            }
            if((attr&FileAttributes.Directory)!=0){
                if(reserved.Contains(target)||File.Exists(target))target=Unique(target);
                Guard.CheckLinks(target);
                bool created=!Directory.Exists(target);
                // Defer creating a single new top-level output until we know
                // whether it is a flat batch. Subtrees use normal publication.
                bool defer=created&&depth==0&&job.Inputs.Length==1&&!job.Verify&&
                    job.PriorId==null&&ledger.Count==0&&max==8;
                if(created&&!defer){Destination();Directory.CreateDirectory(target);}
                foreach(var child in new DirectoryInfo(path).EnumerateFileSystemInfos())
                    Scan(child.FullName,Path.Combine(target,child.Name),depth+1,child,created);
                if(defer){
                    Destination();
                    Guard.CheckLinks(target);
                    if(!Directory.Exists(target)&&queue.Count(m=>m.Size<MiB)>=64&&
                       queue.All(m=>Path.GetDirectoryName(m.Dest)==target))
                        finalFolder=target;
                    else Directory.CreateDirectory(target);
                }
                return;
            }
            m.Modified=f.LastWriteTimeUtc.Ticks;m.Size=((FileInfo)f).Length;
            Status.Count++;
            if(Status.Count%64==0)Status.Current=path;
            if(fat&&m.Size>uint.MaxValue)throw new IOException(T("File too large for FAT32","文件超过 FAT32 上限"));
            if(ledger.TryGetValue(path,out Mark prev)&&prev.Modified==m.Modified&&prev.Size==m.Size&&
                (prev.Status=="Done"&&job.PriorId!=null||Under(prev.Dest,dest)&&Path.GetDirectoryName(prev.Dest).Equals(Path.GetDirectoryName(target),StringComparison.OrdinalIgnoreCase))){
                if(!Under(prev.Dest,dest)){
                    var old=Jobs.Parse<TransferRequest>(File.ReadAllText(Jobs.PathFor(job.PriorId)));
                    if(!Under(prev.Dest,Normalize(old.Target))||!old.Volumes.TryGetValue(Root(prev.Dest),out var volume)||
                       !Directory.Exists(Root(prev.Dest))||volume!=Identity(Root(prev.Dest)))throw new IOException("Previous volume missing / 请重新连接上次的目标盘");
                }
                Guard.CheckLinks(prev.Dest);
                if(prev.Status=="Done"&&File.Exists(prev.Dest)&&new FileInfo(prev.Dest).Length==prev.Size&&
                    (!job.Verify||Matches(prev))){
                    Status.Good++;return;
                }
                if(Under(prev.Dest,dest)&&prev.Part!=null&&prev.Part==prev.Dest+"."+job.Id+".partial"&&File.Exists(prev.Part)&&
                    !File.Exists(prev.Dest)&&!Directory.Exists(prev.Dest)){
                    Guard.CheckLinks(prev.Part);
                    m=prev;reserved.Add(m.Dest);
                }
            }
            if(m.Part==null){
                // No speculative probes in a newly created directory. Publication still
                // uses an exclusive rename; a concurrent name collision is retried.
                m.Dest=fresh&&reserved.Add(target)?target:Unique(target);
                m.Part=m.Dest+"."+job.Id+".partial";
            }
            queue.Add(m);Status.Total+=m.Size;
        }catch(Exception ex)when(ex is IOException||ex is UnauthorizedAccessException){
            if(ex is Gone)throw;
            Problem(m,ex);
        }
    }
    bool Matches(Mark prior){
        foreach(var file in new[]{prior.Dest,prior.Source}){
            using(var stream=File.OpenRead(file))
            using(var h=SHA256.Create()){
                var b=new byte[(int)Math.Min(MiB,prior.Size+1)];int n;
                while((n=stream.Read(b,0,b.Length))>0){
                    Check();Interlocked.Add(ref Status.Activity,n);
                    h.TransformBlock(b,0,n,null,0);
                }
                h.TransformFinalBlock(Array.Empty<byte>(),0,0);
                if(Blocks.Hex(h.Hash)!=prior.Hash)return false;
            }
        }
        return true;
    }
    public void Run(){
        dest=Guard.Target(Normalize(job.Target),-1);
        if(!Directory.Exists(dest)||job.Inputs==null||job.Inputs.Length==0)throw new IOException("Select a source and existing destination / 请选择来源和现有目标目录");
        Bind(dest);Destination();
        var roots=job.Inputs.Select(Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // One validation of a shared parent only while its directory chain
        // is held open. Individual leaves still get checked at scan and copy.
        string parent=Path.GetDirectoryName(roots[0]);
        if(roots.Count>=64&&parent!=null&&!Under(dest,parent)&&Root(parent)==system&&
            roots.All(p=>string.Equals(Path.GetDirectoryName(p),parent,StringComparison.OrdinalIgnoreCase))){
            Guard.Target(parent,-1);
            using(var pins=Native.PinDirectory(parent)){
                if(pins!=null){
                    var selected=roots.Select(p=>new FileInfo(p)).ToArray();
                    if(selected.All(f=>f.Exists)){
                        Bind(parent);
                        RunChecked(roots,selected);
                        return;
                    }
                }
            }
        }
        RunChecked(roots,null);
    }
    void RunChecked(List<string> roots,FileInfo[] selected){
        bool flatSelection=selected!=null;
        for(int k=0;k<roots.Count;k++){
            var s=roots[k];
            if(!flatSelection){Guard.Target(s,-1);Bind(s);}
            else if((selected[k].Attributes&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=0)
                throw new IOException("Invalid file selection / 无效的文件选择");
            if(Under(dest,s)||Under(Jobs.Home,s)||Under(dest,Jobs.Home)||s.Length==3||
                job.Volumes[Root(s)]==job.Volumes[Root(dest)]&&Root(s)!=Root(dest)||
                Under(Path.Combine(dest,Path.GetFileName(s)),s)&&Directory.Exists(s))
                throw new IOException(T("Select a folder outside the source and job store; disk roots are not supported.","请选择源目录和任务库以外的目录，不支持整个盘符。"));
            if(!flatSelection&&!Directory.Exists(s)&&!File.Exists(s))throw new IOException("Source unavailable / 来源不可用: "+s);
        }
        foreach(string drive in roots.Select(Root).Distinct())max=Math.Min(max,Limit(drive,Root(dest)));
        int start=max==8?8:Math.Min(2,max);
        if(job.WorkerLimit>0)max=Math.Min(max,job.WorkerLimit);
        Status.Workers=Math.Min(start,max);
        directLock=max==8&&!job.Verify&&roots.All(p=>Root(p)==system)&&
            new DriveInfo(system).DriveFormat=="NTFS";
        var driveInfo=new DriveInfo(Root(dest));fat=driveInfo.DriveFormat=="FAT32";
        Status.Free=driveInfo.AvailableFreeSpace;
        job.State="Scanning";Jobs.Save(job);
        var journal=Jobs.PathFor(job.Id)+".jsonl";
        Guard.CheckLinks(journal);
        foreach(string file in job.PriorId==null?new[]{journal}:new[]{Jobs.PathFor(job.PriorId)+".jsonl",journal}){
            if(!File.Exists(file))continue;
            Guard.CheckLinks(file);
            foreach(var line in File.ReadLines(file)){
                if(stop!=null)break;
                if(line.Length==0)continue;
                try{
                    var m=Jobs.Parse<Mark>(line);
                    if(m?.Source!=null&&m.Dest!=null&&(file==journal||m.Status=="Done")){
                        m.Dest=Normalize(m.Dest);
                        ledger[m.Source]=m;
                    }
                }catch(ArgumentException){}
            }
        }
        try{
            using(log=new StreamWriter(new FileStream(journal,FileMode.Append,FileAccess.Write,FileShare.Read,65536),new UTF8Encoding(false),32768)){
                log.WriteLine();
                // Empty destinations have no pre-existing conflicts. Keep the
                // exclusive final rename and retry late collisions as usual.
                bool empty=false;
                if(flatSelection){
                    try{empty=!Directory.EnumerateFileSystemEntries(dest).Any();}
                    catch(UnauthorizedAccessException){} // write-only folder: use individual checks
                }
                for(int k=0;k<roots.Count;k++){
                    var p=roots[k];
                    string output=Path.Combine(dest,Path.GetFileName(p));
                    if(!flatSelection&&Directory.Exists(p)&&roots.Any(other=>Under(other,output)||Under(output,other)))
                        throw new IOException(T("Input and output trees overlap.","输入和输出目录重叠。"));
                    Scan(p,output,0,selected?[k],empty);
                }
                log.Flush();Status.ScanMs=clock.ElapsedMilliseconds;Status.Phase="Copying";
                long required=queue.Sum(m=>m.Size-Math.Max(0,Math.Min(m.Size,m.Offset)));
                if(required>Status.Free)throw new NoSpace();
                if(stop!=null)throw new OperationCanceledException();
                if(finalFolder!=null){
                    var temp=Path.Combine(dest,".dr-"+Guid.NewGuid().ToString("N")+".partial");
                    Guard.CheckLinks(dest);
                    Destination();
                    if(CreateDirectoryW(temp,IntPtr.Zero))stage=temp;
                    else Directory.CreateDirectory(finalFolder);
                }
                // Never pin the final directory: Windows must open it for
                // write access to publish each completed partial.
                // Hold ancestors, not the destination (which must allow renames).
                using(var ancestors=flatSelection&&Root(dest)==system&&Path.GetDirectoryName(dest)!=null?
                    Native.PinDirectory(Path.GetDirectoryName(dest)):null){
                    parentPinned=ancestors!=null;
                    try{Dispatch();}finally{parentPinned=false;}
                }
                Status.CopyMs=clock.ElapsedMilliseconds-Status.ScanMs-Status.PublishMs;
            }
        }catch(OperationCanceledException){stop=stop??"pause";}
        catch(Exception ex)when(ex is IOException||ex is UnauthorizedAccessException){
            stop="pause";Status.Note=ex.Message;
        }
        Status.Phase=stop=="cancel"?"Cancelled":stop!=null?"Paused":Status.Failed+Status.Skipped>0?"Issues":"Completed";
        job.State=Status.Phase;Jobs.Save(job);
    }
    void Dispatch(){
        if(stage!=null){
            systemBatch=Root(dest)==system&&job.Protected.Length==0&&Root(job.Inputs[0])==system;
            using(var pins=Native.PinDirectory(stage)){
                pinned=pins!=null;
                try{RunLanes(queue.Where(m=>m.Size<Block).ToArray());}
                finally{pinned=false;}
            }
            long before=clock.ElapsedMilliseconds;
            PublishBatch();
            Status.PublishMs=clock.ElapsedMilliseconds-before;
            stage=null;
            if(stop!=null)return;
            queue.RemoveAll(m=>m.Size<Block);
        }
        // Avoid competing with the sequential stream for queue depth.
        // Reuse bounded lanes for the small batch, then run one large file at a time.
        var large=queue.Where(m=>m.Size>=64*MiB).ToArray();
        var files=queue.Where(m=>m.Size<64*MiB).ToArray();
        RunLanes(files);
        if(large.Length!=0)Task.Run(()=>CopyLarge(large)).GetAwaiter().GetResult();
    }
    void RunLanes(Mark[] files){
        int index=-1;
        int lanes=Math.Min(max,files.Length);
        var tasks=Enumerable.Range(0,lanes).Select(lane=>Task.Factory.StartNew(()=>{
            while(stop==null&&Volatile.Read(ref index)<files.Length-1){
                if(lane>=Volatile.Read(ref Status.Workers)){Thread.Sleep(25);continue;}
                int i=Interlocked.Increment(ref index);
                if(i>=files.Length)break;
                ProcessOne(files[i]).GetAwaiter().GetResult();
                if(lane==0)Tune();
            }
        },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default)).ToArray();
        Task.WhenAll(tasks).GetAwaiter().GetResult();
    }
    void PublishBatch(){
        Destination();
        Guard.CheckLinks(stage);
        Guard.CheckLinks(finalFolder);
        var expected=ready.ToDictionary(item=>item.Key.Part,item=>item.Key,StringComparer.Ordinal);
        bool clean=true;
        foreach(var entry in new DirectoryInfo(stage).EnumerateFileSystemInfos()){
            if(entry is FileInfo file&&(entry.Attributes&FileAttributes.ReparsePoint)==0&&
               expected.TryGetValue(file.FullName,out Mark m)&&file.Length==m.Size)
                expected.Remove(file.FullName);
            else clean=false;
        }
        if(expected.Count!=0)throw new IOException("Staged files changed. Inspect "+stage);
        if(clean&&!Directory.Exists(finalFolder)&&!File.Exists(finalFolder)){
            // Directory.Move never merges into a competing destination.
            Directory.Move(stage,finalFolder);
        }else{
            // A failed native copy may leave an incomplete file. Publish
            // only individually checked successes, never the failed file.
            clean=false;
            if(!Directory.Exists(finalFolder)&&!CreateDirectoryW(finalFolder,IntPtr.Zero))
                throw new IOException("Destination unavailable: "+finalFolder);
            Status.Note="Check staging folder: "+stage;
        }
        foreach(var item in ready){
            Mark m=item.Key;
            if(!clean){
                Guard.CheckLinks(finalFolder);
                Guard.CheckLinks(m.Part);
                Publish(m);
            }
            m.Part=null;
            if(clean)log.WriteLine(item.Value);
            else Record(m,"Done");
            if(Status.Good%64==0)log.Flush();
            Interlocked.Add(ref Status.InFlight,-m.Size);
            Interlocked.Add(ref Status.Bytes,m.Size);
            Interlocked.Increment(ref Status.Good);
        }
        log.Flush();
    }
    void CopyLarge(Mark[] files){
        foreach(var m in files){Check();ProcessOne(m).GetAwaiter().GetResult();}
    }
    void Tune(){
        long now=clock.ElapsedMilliseconds;
        if(now-lastTune<5000||max==1)return;
        double rate=(Status.Traffic-lastTraffic)/(double)(now-lastTune);
        double ms=Interlocked.Exchange(ref latency,0)/(double)Math.Max(1,Interlocked.Exchange(ref count,0));
        if(lastRate>0&&(rate<lastRate*.85||ms>lastLatency*1.7+5))Status.Workers=Math.Max(1,Status.Workers-1);
        else if(rate>=lastRate*.98)Status.Workers=Math.Min(max,Status.Workers+1);
        lastRate=rate;lastLatency=ms;lastTraffic=Status.Traffic;lastTune=now;
    }
    async Task ProcessOne(Mark m){
        long started=clock.ElapsedMilliseconds;
        active[m.Source]=1;Status.Current=m.Source;
        try{
            for(int attempt=0;;attempt++){
                try{
                    Check(m.Source);
                    await Copy(m);
                    if(stage!=null){
                        // Encode concurrently, but commit records only after publication.
                        var part=m.Part;
                        m.Part=null;m.Status="Done";m.Message="";
                        string line=DoneLine(m);
                        m.Part=part;
                        lock(ready)ready.Add(new KeyValuePair<Mark,string>(m,line));
                        Interlocked.Add(ref Status.InFlight,m.Size);
                        return;
                    }
                    Record(m,"Done");Interlocked.Add(ref Status.Bytes,m.Size);
                    Interlocked.Increment(ref Status.Good);return;
                }catch(IOException ex){
                    int code=ex.HResult&65535;
                    if(ex is NoSpace||ex is Gone||code==112||code==21||code==1167||
                        !Directory.Exists(dest)||!Directory.Exists(Root(m.Source))){
                        stop="pause";Status.Note=ex.Message;Record(m,"Paused",ex.Message);return;
                    }
                    if(attempt==2)throw;
                    await Task.Delay(200*(attempt+1));
                }
            }
        }catch(OperationCanceledException){
            if(stop==null){Record(m,"Skipped");Interlocked.Increment(ref Status.Skipped);}
            else Record(m,"Paused");
        }catch(Exception e){Problem(m,e);}
        finally{
            active.TryRemove(m.Source,out _);skip.TryRemove(m.Source,out _);
            if(Status.Current==m.Source)Status.Current=active.FirstOrDefault().Key??"";
            Interlocked.Add(ref latency,clock.ElapsedMilliseconds-started);Interlocked.Increment(ref count);
        }
    }

    // Fixed journal schema for successful fast copies. Use the full serializer
    // for unusual path characters. The reader also accepts older records.
    static string DoneLine(Mark m){
        if(m.Source.Any(c=>c<' '||c=='"')||m.Dest.Any(c=>c<' '||c=='"'))return Jobs.Json(m);
        return "{\"Source\":\""+m.Source.Replace("\\","\\\\")+"\",\"Dest\":\""+m.Dest.Replace("\\","\\\\")+
            "\",\"Size\":"+m.Size.ToString(System.Globalization.CultureInfo.InvariantCulture)+
            ",\"Modified\":"+m.Modified.ToString(System.Globalization.CultureInfo.InvariantCulture)+",\"Status\":\"Done\"}";
    }
    static void Fill(Stream f,byte[] buffer,int n){
        int done=0;
        while(done<n){
            int k=f.Read(buffer,done,n-done);
            if(k==0)throw new EndOfStreamException();done+=k;
        }
    }
    async Task Copy(Mark m){
        if(stage==null||!systemBatch){
            if(Root(dest)!=system||job.Protected.Length>0)Destination();
            if(Root(m.Source)!=system&&Identity(Root(m.Source))!=job.Volumes[Root(m.Source)])throw new Gone("Source changed / 源盘已更换");
        }
        if(parentPinned&&Path.GetDirectoryName(m.Dest)==dest){
            if((File.GetAttributes(dest)&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=FileAttributes.Directory)
                throw new IOException("Unsafe destination / 不安全的目标目录");
        }else if(!pinned)Guard.CheckLinks(stage??Path.GetDirectoryName(m.Dest));
        if(m.Size<Block&&!job.Verify){
            if(stage!=null)m.Part=Path.Combine(stage,Path.GetFileName(m.Dest));
            long begin=Stopwatch.GetTimestamp();
            using(var input=Native.ReadLocked(m.Source,m.Size,m.Modified,out long handleAt,directLock&&m.Size<MiB)){
                long opened=Stopwatch.GetTimestamp();
                long duration=handleAt-begin;
                Interlocked.Add(ref Status.HandleTicks,duration);
                if(duration>=Stopwatch.Frequency/100)Interlocked.Increment(ref Status.SlowOpens);
                long peak;
                while(duration>(peak=Interlocked.Read(ref Status.MaxOpenTicks))&&
                    Interlocked.CompareExchange(ref Status.MaxOpenTicks,duration,peak)!=peak){}
                Interlocked.Add(ref Status.OpenTicks,opened-begin);
                try{Native.CopyNew(m.Source,m.Part);}
                catch(IOException e)when(stage==null&&((e.HResult&65535)==80||(e.HResult&65535)==183)){
                    m.Part=m.Dest+"."+Guid.NewGuid().ToString("N")+".partial";
                    File.Copy(m.Source,m.Part,false);
                }
                Interlocked.Add(ref Status.NativeTicks,Stopwatch.GetTimestamp()-opened);
            }
            if(stage!=null){
                if(skip.ContainsKey(m.Source))throw new OperationCanceledException();
                Interlocked.Add(ref Status.Traffic,m.Size);
                return;
            }
            Check(m.Source);
            long finish=Stopwatch.GetTimestamp();
            if(new FileInfo(m.Part).Length!=m.Size)throw new IOException("Size mismatch");
            Interlocked.Add(ref Status.Traffic,m.Size);
            Publish(m);
            Interlocked.Add(ref Status.FinishTicks,Stopwatch.GetTimestamp()-finish);
            return;
        }
        int size=m.Size<64*MiB?MiB:4*MiB;
        var buffers=pool.GetOrAdd(size,_=>new ConcurrentBag<byte[]>());
        if(!buffers.TryTake(out byte[] a))a=new byte[size];
        if(!buffers.TryTake(out byte[] b))b=new byte[size];
        try{
            using(var input=new FileStream(m.Source,FileMode.Open,FileAccess.Read,FileShare.Read,1,FileOptions.Asynchronous|FileOptions.SequentialScan))
            using(var hash=job.Verify?SHA256.Create():null){
                if(input.Length!=m.Size||Native.Modified(input)!=m.Modified)throw new IOException("Source changed / 来源已变更");
                FileStream output=null;
                if(m.Offset>=Block&&m.Offset<=m.Size&&m.Offset%Block==0&&File.Exists(m.Part)){
                    Guard.CheckLinks(m.Part);
                    using(var old=new FileStream(m.Part,FileMode.Open,FileAccess.ReadWrite,FileShare.None,1,FileOptions.Asynchronous)){
                        bool match=old.Length>=m.Offset&&old.Length<=m.Size;
                        long verified=old.Length;
                        for(long pos=0;match&&pos<verified;pos+=size){
                            Check(m.Source);
                            int n=(int)Math.Min(size,verified-pos);
                            Fill(input,a,n);Fill(old,b,n);Interlocked.Add(ref Status.Activity,n);
                            using(var sha=SHA256.Create())match=sha.ComputeHash(a,0,n).SequenceEqual(sha.ComputeHash(b,0,n));
                        }
                        if(match){
                            input.Position=0;
                            if(hash!=null)for(long pos=0;pos<verified;pos+=size){
                                Check(m.Source);int n=(int)Math.Min(size,verified-pos);Fill(input,a,n);hash.TransformBlock(a,0,n,null,0);
                            }
                            input.Position=verified;
                            await Pump(input,old,m,hash,a,b);
                        }
                        if(!match)m.Offset=0;
                    }
                }else m.Offset=0;
                if(m.Offset==0){
                    input.Position=0;hash?.Initialize();
                    if(File.Exists(m.Part))m.Part=m.Dest+"."+Guid.NewGuid().ToString("N")+".partial";
                    output=new FileStream(m.Part,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.Asynchronous|FileOptions.SequentialScan);
                    using(output){
                        if(m.Size>=64*MiB&&Guard.Room(m.Part,m.Size,Block))Native.Reserve(output,m.Size);
                        await Pump(input,output,m,hash,a,b);
                    }
                }
                Check(m.Source);
                if(new FileInfo(m.Part).Length!=m.Size)throw new IOException("Size mismatch / 大小不匹配");
                if(hash!=null){
                    hash.TransformFinalBlock(Array.Empty<byte>(),0,0);
                    m.Hash=Blocks.Hex(hash.Hash);
                    using(var verify=SHA256.Create())
                    using(var file=File.OpenRead(m.Part)){
                        int n;
                        while((n=file.Read(a,0,size))>0){Check(m.Source);Interlocked.Add(ref Status.Activity,n);verify.TransformBlock(a,0,n,null,0);}
                        verify.TransformFinalBlock(Array.Empty<byte>(),0,0);
                        if(m.Hash!=Blocks.Hex(verify.Hash))throw new IOException("SHA-256 mismatch");
                    }
                }
                Check(m.Source);
                File.SetLastWriteTimeUtc(m.Part,new DateTime(m.Modified,DateTimeKind.Utc));
                Publish(m);
            }
        }finally{buffers.Add(a);buffers.Add(b);}
    }
    void Publish(Mark m){
        try{File.Move(m.Part,m.Dest);}
        catch(IOException)when(File.Exists(m.Dest)||Directory.Exists(m.Dest)){
            m.Dest=Unique(m.Dest);
            File.Move(m.Part,m.Dest);
        }
    }
    async Task Pump(FileStream input,FileStream output,Mark m,SHA256 hash,byte[] a,byte[] b){
        long offset=input.Position;
        Interlocked.Add(ref Status.InFlight,offset);
        Task write=Task.CompletedTask;
        try{
            while(offset<m.Size){
                Check(m.Source);
                int n=await input.ReadAsync(a,0,(int)Math.Min(Math.Min(a.Length,Block-offset%Block),m.Size-offset));
                if(n==0)throw new EndOfStreamException();
                hash?.TransformBlock(a,0,n,null,0);
                await write;
                write=output.WriteAsync(a,0,n);
                var temp=a;a=b;b=temp;offset+=n;
                Interlocked.Add(ref Status.Traffic,n);Interlocked.Add(ref Status.InFlight,n);
                if(offset%Block==0){
                    await write;
                    output.Flush();
                    m.Offset=offset;Record(m,"Checkpoint");
                    if(!Guard.Room(m.Part,Math.Min(Block,m.Size-offset),0))throw new NoSpace();
                }
            }
        }finally{Interlocked.Add(ref Status.InFlight,-offset);await write;}
        output.Flush();
    }
}
