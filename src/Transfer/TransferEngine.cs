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
    public bool Verify,Chinese,PreferRobo;
    public int WorkerLimit=0; // Optional upper bound, never overrides device safety limits.
    public int[] Protected=new int[0];
    public Dictionary<string,string> Volumes=new Dictionary<string,string>();
    public string State="Ready";
}
sealed class TransferProgress {
    public long ScanMs,CopyMs,PublishMs;
    public long BatchMs,LargeMs;
    public long WorkerEntered,RequestReceived,RequestParsed,EngineCreated;
    public long LockMs,LockWaitMs,RoboMs,PrepareMs;
    public string Backend="DiskRescue";
    public long OpenTicks,NativeTicks,FinishTicks;
    public long HandleTicks,SlowOpens,MaxOpenTicks;
    public long GuardCloseTicks,RenameTicks;
    public long ReadWaitTicks,WriteWaitTicks,CheckpointTicks,WriteStartTicks;
    public int CheckpointReads;
    public int RangeCopies;
    public int OverlapStreams;
    public int StreamWindows,StreamBackoffs,StreamRecoveries;
    public int PreparedMethods;
    public long PeakStreamWaitTicks;
    public int RangeIntentPairs;
    public int QueuedWrites;
    public int WorkerSubmissions;
    public long WorkerSubmitTicks;
    public int DirectWrites;
    public int SingleOpenCopies;
    public int ChunkCopies;
    public int InitialLanes;
    public int Interleaved;
    public int IntentCopies;
    public Native.ChunkStats ChunkTiming=new Native.ChunkStats();
    public int SequentialOpens;
    public int NarrowOpens;
    public int OrderedFiles;
    public int RelativeOpens;
    public int HandleCommits;
    public int MixedLanes;
    public int SingleOpenFallbacks;
    public int TurboAdjustments;
    public int PreparedOpens,OpenFallbacks;
    public int OpenWorkers,PreparedP95Ms;
    public int FirstWindowMs,OpenAdjustments;
    public long UsbSmallMs,UsbMediumMs,UsbLargeMs;
    public long ReadyWaitTicks;
    public int IndexedFolders,BatchValidated,FolderCommits;
    public long Bytes,Total,Traffic,Free,InFlight,Activity;
    public int Good,Failed,Skipped,Count,Workers;
    public string Phase="Scanning",Current="",Note="";
}
sealed class Mark {
    [ScriptIgnore] public Microsoft.Win32.SafeHandles.SafeFileHandle Prepared;
    [ScriptIgnore] public bool BufferedRead;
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
    public static int Worker(bool prepare=false){
        long entered=Stopwatch.GetTimestamp();
        string scratch=null;
        if(Environment.GetEnvironmentVariable("DISKRESCUE_EPHEMERAL")=="1"){
            var candidate=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"RescueTest-"+Guid.NewGuid().ToString("N")));
            Guard.CheckLinks(candidate);
            if(Directory.Exists(candidate)||File.Exists(candidate))return 1;
            Home=scratch=candidate;
        }
        Console.SetIn(new StreamReader(Console.OpenStandardInput(),new UTF8Encoding(false)));
        Console.SetOut(new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true});
        try{
            int compiled=0;
            if(prepare){
                // Prime only the serializer. No user paths, job store or engine until confirmation.
                Parse<TransferRequest>(Json(new TransferRequest()));
                Json(new TransferProgress());
#if TRANSFER_PREVIEW
                if(Environment.GetEnvironmentVariable("DISKRESCUE_PREPARE_CODE")=="1")
                    compiled=TransferEngine.PrepareCode();
#endif
                Console.WriteLine("ready");
            }
            var lineIn=Console.ReadLine();
            if(lineIn==null)return 0;
            long received=Stopwatch.GetTimestamp();
            var req=Parse<TransferRequest>(lineIn);
            long parsed=Stopwatch.GetTimestamp();
            var engine=new TransferEngine(req);
            engine.Status.WorkerEntered=entered;
            engine.Status.PreparedMethods=compiled;
            engine.Status.RequestReceived=received;
            engine.Status.RequestParsed=parsed;
            engine.Status.EngineCreated=Stopwatch.GetTimestamp();
            Task.Run(()=>{string line;while((line=Console.ReadLine())!=null)engine.Command(line);engine.Command("pause");});
            using(var tick=new System.Threading.Timer(_=>Console.WriteLine(Json(engine.Status)),null,0,250)){
                engine.Run();
            }
            Console.WriteLine(Json(engine.Status));return 0;
        }catch(Exception e){Console.WriteLine(Json(new TransferProgress{Phase="Error",Note=e.Message}));return 1;}
        finally{
            // Synthetic worker only. Never sweep the persistent job store or follow links.
            if(scratch!=null&&Directory.Exists(scratch)){
                try{
                    Guard.CheckLinks(scratch);
                    foreach(string file in Directory.GetFiles(scratch)){
                        if(!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(file),@"^[0-9a-f]{32}\.job(?:\.jsonl|[0-9a-f]{32})?\z"))continue;
                        Guard.CheckLinks(file);
                        File.Delete(file);
                    }
                    Directory.Delete(scratch,false);
                }catch(Exception ex)when(ex is IOException||ex is UnauthorizedAccessException){
                    Console.Error.WriteLine("Test cleanup incomplete: "+ex.Message);
                }
            }
        }
    }
}
sealed partial class TransferEngine {
    const int MiB=1048576,Block=16*MiB;
    readonly TransferRequest job;
    public readonly TransferProgress Status=new TransferProgress();
    readonly object gate=new object();
    readonly Dictionary<string,Mark> ledger=new Dictionary<string,Mark>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> reserved=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> inputs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly List<Mark> queue=new List<Mark>();
    string stage,finalFolder;
    bool deferChildren;
    readonly List<string> deferredDirs=new List<string>();
    void CreateDeferred(){
        foreach(string dir in deferredDirs){
            Guard.CheckLinks(dir);
            Directory.CreateDirectory(dir);
        }
        deferredDirs.Clear();
    }
    bool pinned,systemBatch;
    string pinnedLeaf,indexParent,mergeFolder;
    string pinnedMerge;
#if TRANSFER_PREVIEW
    readonly bool nestedMerge=Environment.GetEnvironmentVariable("DISKRESCUE_NESTED_MERGE")!="0"&&Native.SupportsChunk();
#else
    const bool nestedMerge=false;
#endif
    HashSet<string> snapshot;
    readonly List<KeyValuePair<Mark,string>> ready=new List<KeyValuePair<Mark,string>>();
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateDirectoryW(string path,IntPtr security);
    readonly ConcurrentDictionary<string,byte> active=new ConcurrentDictionary<string,byte>();
    readonly ConcurrentDictionary<string,byte> skip=new ConcurrentDictionary<string,byte>();
    readonly ConcurrentDictionary<int,ConcurrentBag<byte[]>> pool=new ConcurrentDictionary<int,ConcurrentBag<byte[]>>();
    volatile string stop;
    string dest;
    bool fat,directLock,usb,smallPhase;
    readonly Native.AlignedPool alignedBuffers=new Native.AlignedPool();
    // Sample actual guard latency without extra probe opens. Only prepared,
    // pinned USB batches can switch to buffered single-handle reads.
    volatile bool warmReads;
    int sampleCount,fastCount,slowCount,activeOpeners;
    long windowStart,waitAtStart;
    internal static int NextOpeners(int current,int cap,int slow,bool waiting){
        if(slow>=8||!waiting)return Math.Min(cap,Math.Max(4,current-2));
        return Math.Min(cap,current+2);
    }
    internal static bool WarmWindow(int fast)=>fast>=60;
    void ObserveOpen(long ticks,int cap){
        lock(histogram){
            if(ticks<=Stopwatch.Frequency/500)fastCount++;
            if(ticks>=Stopwatch.Frequency/25)slowCount++;
            if(++sampleCount==64){
                long now=Stopwatch.GetTimestamp();
                long wait=Interlocked.Read(ref Status.ReadyWaitTicks);
                if(Status.FirstWindowMs==0)Status.FirstWindowMs=(int)Math.Max(1,(now-windowStart)*1000/Stopwatch.Frequency);
                int next=mixedUsb?cap:NextOpeners(activeOpeners,cap,slowCount,wait-waitAtStart>(now-windowStart)/4);
                if(next!=activeOpeners)Status.OpenAdjustments++;
                Volatile.Write(ref activeOpeners,next);
                Status.OpenWorkers=Math.Max(Status.OpenWorkers,next);
                windowStart=now;waitAtStart=wait;
                warmReads=WarmWindow(fastCount);
                sampleCount=fastCount=slowCount=0;
            }
        }
    }
    int phaseLimit;
    long lastGood;
    internal static int UsbWorkers(int current,int cap,double previous,double rate,double previousMs,double ms){
        if(previous>0&&(rate<previous*.85||ms>previousMs*1.7+5))current--;
        else if(previous==0||rate>=previous*.98)current++;
        return Math.Max(1,Math.Min(current,cap));
    }
#if TRANSFER_PREVIEW
    readonly bool singleOpen=Environment.GetEnvironmentVariable("DISKRESCUE_SINGLE_OPEN")=="1";
    readonly bool handleCommit=Environment.GetEnvironmentVariable("DISKRESCUE_HANDLE_COMMIT")=="1";
    readonly bool sequentialGuard=Environment.GetEnvironmentVariable("DISKRESCUE_SEQUENTIAL_GUARD")=="1";
    readonly bool useChunk=Environment.GetEnvironmentVariable("DISKRESCUE_CHUNK")=="1"&&Native.SupportsChunk();
    readonly bool bufferedChunk=Environment.GetEnvironmentVariable("DISKRESCUE_BUFFERED_CHUNK")=="1";
    bool windowsTarget;
    internal static bool PreferWindowsTarget(int files,string mode){
        // Smallest flat batch measured against the guarded chunk strategy.
        return mode=="1"||(mode==null&&files>=1280);
    }
    internal static int WindowsLanes(int current,string overrideValue){
        // A benchmark may explicitly request a different initial lane count.
        int requested;
        if(int.TryParse(overrideValue,out requested)&&requested>=4&&requested<=32)return current;
        return Math.Min(current,8);
    }
    readonly bool narrowGuard=Environment.GetEnvironmentVariable("DISKRESCUE_NARROW_GUARD")=="1";
#else
    readonly bool singleOpen=false;
    readonly bool handleCommit=false;
    readonly bool sequentialGuard=false;
    readonly bool useChunk=false;
    readonly bool windowsTarget=false;
    readonly bool narrowGuard=false;
#endif
    int max=8;
    readonly string system=Root(Environment.SystemDirectory);
    StreamWriter log;
    readonly Stopwatch clock=Stopwatch.StartNew();
    long lastTune,lastTraffic,latency,count;
    double lastRate,lastLatency;
    public TransferEngine(TransferRequest request){job=request;}
    string T(string en,string cn)=>job.Chinese?cn:en;
#if TRANSFER_TESTS
    internal Action BeforeFirstCopy,FirstCopied;
    internal static string BatchFixtureRoot;
#endif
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
            if(removable){usb=true;return a==b?1:4;}
#if TRANSFER_TESTS
            // Hosted VMs disagree about seek penalty. Exercise the batch contract
            // only for synthetic, same-volume fixed-disk fixtures.
            if(BatchFixtureRoot!=null && a==b && new DriveInfo(a).DriveType==DriveType.Fixed &&
               dest.StartsWith(BatchFixtureRoot,StringComparison.OrdinalIgnoreCase) &&
               job.Inputs.All(p=>p.StartsWith(BatchFixtureRoot,StringComparison.OrdinalIgnoreCase)))return 8;
#endif
            if(Native.SeekPenalty(a)!=false||a!=b&&Native.SeekPenalty(b)!=false)return 1;
            return 8;
        }catch{return 1;}
    }
    void Record(Mark m,string state,string reason=""){
        m.Status=state;m.Message=reason;
        // Completed copies no longer need a partial path. Keep all verification
        // and checkpoint data on the full serializer path.
        string line=state=="Done"&&!job.Verify&&m.Size<Block&&m.Offset==0&&
            String.IsNullOrEmpty(m.Hash)&&String.IsNullOrEmpty(reason)?DoneLine(m):Jobs.Json(m);
        lock(gate){
            log.WriteLine(line);
            if(state!="Done"||Status.Good%64==0)log.Flush();
        }
    }
    void Problem(Mark m,Exception e){
        Record(m,"Error",e.Message);Status.Note=e.Message;
        Interlocked.Increment(ref Status.Failed);
    }
    // Planning hint only. Never use a stale snapshot for publication retries.
    void IndexNames(string folder,int limit=32768){
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try{
            int count=0;
            foreach(var name in Directory.EnumerateFileSystemEntries(folder)){
                if(++count>limit)return;
                if(count%128==0)Check();
                names.Add(name);
            }
        }catch(UnauthorizedAccessException){return;}
        catch(IOException){return;}
        snapshot=names;indexParent=folder;Status.IndexedFolders++;
    }
    bool Occupied(string path)=>snapshot!=null&&Path.GetDirectoryName(path)==indexParent?
        snapshot.Contains(path):File.Exists(path)||Directory.Exists(path);
    string Unique(string name){
        lock(gate){
            string s=name;
            for(int i=2;reserved.Contains(s)||Occupied(s);i++)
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
                // Defer a new output until the entire batch shape is known.
                bool defer=created&&depth==0&&job.Inputs.Length==1&&!job.Verify&&
                    job.PriorId==null&&ledger.Count==0&&(max==8||usb&&directLock&&job.WorkerLimit==0);
#if TRANSFER_PREVIEW
                if(defer&&directLock&&!usb&&Root(dest)==system&&job.Protected.Length==0&&
                    job.WorkerLimit==0&&!job.PreferRobo&&Environment.GetEnvironmentVariable("DISKRESCUE_TREE")!="0")
                    deferChildren=true;
#endif
                if(created&&!defer){
                    if(deferChildren)deferredDirs.Add(target);
                    else{Destination();Directory.CreateDirectory(target);}
                }
                if(!created&&depth==0&&job.Inputs.Length==1&&directLock&&Root(dest)==system&&
                   job.PriorId==null&&ledger.Count==0){
                    mergeFolder=target;
                    IndexNames(target);
                }
                var previousNames=snapshot;
                string previousParent=indexParent;
                int localFiles=0;
                try{
                    foreach(var child in new DirectoryInfo(path).EnumerateFileSystemInfos()){
                        // Avoid enumerating a large destination for sparse source folders.
                        // Bound memory held across nested scans, restore the parent on unwind.
                        if(nestedMerge&&!usb&&job.WorkerLimit==0&&job.Protected.Length==0&&
                           mergeFolder!=null&&!created&&depth>0&&depth<=8&&child is FileInfo&&
                           ++localFiles==16)IndexNames(target,4096);
                        Scan(child.FullName,Path.Combine(target,child.Name),depth+1,child,created);
                    }
                }finally{snapshot=previousNames;indexParent=previousParent;}
                if(defer){
                    Destination();
                    Guard.CheckLinks(target);
                    bool tree=deferredDirs.Count>0&&deferredDirs.Count<=128&&Status.Failed==0&&Status.Skipped==0&&
                        queue.Count(m=>m.Size<MiB)>=256&&queue.All(m=>m.Dest.StartsWith(target+"\\",StringComparison.Ordinal))&&
                        (queue.All(m=>m.Size<MiB)||MixedTreeEnabled());
                    if(!Directory.Exists(target)&&(!usb||queue.All(m=>m.Size<MiB))&&queue.Count(m=>m.Size<MiB)>=64&&
                       (tree||deferredDirs.Count==0&&queue.All(m=>Path.GetDirectoryName(m.Dest)==target)))
                        finalFolder=target;
                    else{Directory.CreateDirectory(target);CreateDeferred();}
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
                bool knownPart=prev.Part==prev.Dest+"."+job.Id+".partial";
#if TRANSFER_PREVIEW
                if(!knownPart&&prev.Part!=null&&prev.Size>=64*MiB&&job.PriorId==null&&prev.Dest==target&&
                    job.Inputs.Length==1&&Root(dest)==system&&Path.GetDirectoryName(Path.GetDirectoryName(target))==dest)
                    knownPart=prev.Part==StreamPart(prev);
#endif
                if(Under(prev.Dest,dest)&&prev.Part!=null&&knownPart&&File.Exists(prev.Part)&&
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
        if(!Directory.Exists(dest)||job.Inputs==null||job.Inputs.Length==0)throw new IOException("Select a source and existing destination / 请选择来源和现有目标文件夹");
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
                    var requested=new HashSet<string>(roots,StringComparer.Ordinal);
                    var found=new Dictionary<string,FileInfo>(StringComparer.Ordinal);
                    // Bound unrelated work for sparse selections. Only use exact
                    // matches; preserve original order and validate again at copy.
                    try{
                        foreach(var entry in new DirectoryInfo(parent).EnumerateFileSystemInfos().Take(roots.Count*2)){
                            if(entry is FileInfo file&&requested.Contains(file.FullName))found[file.FullName]=file;
                            if(found.Count==roots.Count)break;
                        }
                    }catch(UnauthorizedAccessException){found.Clear();}
                    catch(IOException){found.Clear();}
                    var selected=roots.Select(p=>found.TryGetValue(p,out var entry)?entry:new FileInfo(p)).ToArray();
                    if(selected.All(f=>f.Exists)){
                        Bind(parent);
                        RunChecked(roots,selected,pins);
                        return;
                    }
                }
            }
        }
        RunChecked(roots,null);
    }
    void RunChecked(List<string> roots,FileInfo[] selected,IDisposable selectionPins=null){
        bool flatSelection=selected!=null;
        for(int k=0;k<roots.Count;k++){
            var s=roots[k];
            if(!flatSelection){Guard.Target(s,-1);Bind(s);}
            else if((selected[k].Attributes&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=0)
                throw new IOException("Invalid file selection / 无效的文件选择");
            if(Under(dest,s)||Under(Jobs.Home,s)||Under(dest,Jobs.Home)||s.Length==3||
                job.Volumes[Root(s)]==job.Volumes[Root(dest)]&&Root(s)!=Root(dest)||
                Under(Path.Combine(dest,Path.GetFileName(s)),s)&&Directory.Exists(s))
                throw new IOException(T("Select a folder outside the source and job store; disk roots are not supported.","请选择源文件夹和任务库以外的文件夹，不支持整个盘符。"));
            if(!flatSelection&&!Directory.Exists(s)&&!File.Exists(s))throw new IOException("Source unavailable / 来源不可用: "+s);
        }
        foreach(string drive in roots.Select(Root).Distinct())max=Math.Min(max,Limit(drive,Root(dest)));
#if TRANSFER_PREVIEW
        // Exercise scheduling on generated system-drive fixtures without spoofing device checks.
        if(max==8&&Root(dest)==system&&roots.All(p=>Root(p)==system)&&
           Environment.GetEnvironmentVariable("DISKRESCUE_USB_FIXTURE")=="1"){
            usb=true;max=4;
        }
#endif
        usb=usb&&max==4&&!job.Verify;
        if(usb)Status.Backend="USB Turbo";
        int start=max==8?8:Math.Min(2,max);
        if(job.WorkerLimit>0)max=Math.Min(max,job.WorkerLimit);
        Status.Workers=Math.Min(start,max);
        directLock=(max==8||usb)&&!job.Verify&&roots.All(p=>Root(p)==system)&&
            new DriveInfo(system).DriveFormat=="NTFS";
#if TRANSFER_PREVIEW
        if(usb&&Environment.GetEnvironmentVariable("DISKRESCUE_BUFFERED_GUARD")=="1")directLock=false;
#endif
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
                    var m=ReadJournalMark(line);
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
                    if(!empty&&!usb&&Root(dest)==system&&roots.Count>=256&&ledger.Count==0)
                        IndexNames(dest);
                }
                for(int k=0;k<roots.Count;k++){
                    var p=roots[k];
                    string output=Path.Combine(dest,Path.GetFileName(p));
                    if(!flatSelection&&Directory.Exists(p)&&roots.Any(other=>Under(other,output)||Under(output,other)))
                        throw new IOException(T("Input and output trees overlap.","输入和输出文件夹重叠。"));
                    Scan(p,output,0,selected?[k],empty);
                }
                snapshot=null;indexParent=null;
                bool flatMerge=mergeFolder!=null&&queue.Count>=64&&
                    queue.All(m=>m.Size<MiB&&Path.GetDirectoryName(m.Dest)==mergeFolder);
                bool branchMerge=nestedMerge&&!usb&&mergeFolder!=null&&!flatMerge&&queue.Count>=256&&
                    job.WorkerLimit==0&&job.Protected.Length==0&&queue.All(m=>m.Size<MiB&&
                        Path.GetDirectoryName(m.Dest)!=mergeFolder&&m.Dest.StartsWith(mergeFolder+"\\",StringComparison.Ordinal));
                log.Flush();Status.ScanMs=clock.ElapsedMilliseconds;Status.Phase="Copying";
                long required=queue.Sum(m=>m.Size-Math.Max(0,Math.Min(m.Size,m.Offset)));
                if(required>Status.Free)throw new NoSpace();
                if(!usb&&directLock&&Root(dest)==system&&job.WorkerLimit==0&&queue.Count>=256&&queue.All(m=>m.Size<MiB)
                    &&(flatSelection||flatMerge||branchMerge||finalFolder!=null&&!job.PreferRobo))
                {
                    Status.Workers=max=flatSelection?16:14;
#if TRANSFER_PREVIEW
                    int order;
                    if(finalFolder!=null&&int.TryParse(Environment.GetEnvironmentVariable("DISKRESCUE_SOURCE_ORDER"),out order)&&
                       (order==1||order==-1)){
                        queue.Sort((left,right)=>order*left.Modified.CompareTo(right.Modified));
                        Status.OrderedFiles=queue.Count;
                    }
                    if(int.TryParse(Environment.GetEnvironmentVariable("DISKRESCUE_SSD_LANES"),out int requested)&&requested>=4&&requested<=32)
                        Status.Workers=max=requested;
#endif
                }
                if(job.PreferRobo)Status.Note=T("DiskRescue fallback: task not eligible or source unavailable.","此任务不符合条件或源文件不可用，使用自主引擎。");
                if(stop!=null)throw new OperationCanceledException();
                if(finalFolder!=null){
                    var temp=Path.Combine(dest,".dr-"+Guid.NewGuid().ToString("N")+".partial");
                    Guard.CheckLinks(dest);
                    Destination();
                    if(CreateDirectoryW(temp,IntPtr.Zero))stage=temp;
                    else{Directory.CreateDirectory(finalFolder);CreateDeferred();}
                }
                // Never pin the final directory: Windows must open it for
                // write access to publish each completed partial.
                // Hold ancestors, not the destination (which must allow renames).
#if TRANSFER_TESTS
                // After planning, before any lane can publish a conflicting name.
                Interlocked.Exchange(ref BeforeFirstCopy,null)?.Invoke();
#endif
                string leaf=flatMerge?mergeFolder:flatSelection&&Root(dest)==system?dest:null;
                string parent=branchMerge?mergeFolder:leaf==null?null:Path.GetDirectoryName(leaf);
                using(var ancestors=parent==null?null:Native.PinDirectory(parent)){
                    pinnedLeaf=ancestors==null?null:leaf;
                    pinnedMerge=branchMerge&&ancestors!=null?mergeFolder:null;
                    try{DispatchWithSource(selectionPins);}finally{pinnedLeaf=pinnedMerge=null;alignedBuffers.Dispose();}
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
#if TRANSFER_PREVIEW
    IDisposable sourcePins;
#endif
    bool MixedTreeEnabled(){
#if TRANSFER_PREVIEW
        var mode=Environment.GetEnvironmentVariable("DISKRESCUE_MIX_TREE");
        return mode=="1"||(mode==null&&!singleOpen&&!narrowGuard&&Native.SupportsChunk()&&
            Environment.GetEnvironmentVariable("DISKRESCUE_TREE_INTENT")!="0");
#else
        return false;
#endif
    }
#if TRANSFER_PREVIEW
    Dictionary<string,IDisposable> treeSources;
    static void ReleaseTreeOwners(Dictionary<string,IDisposable> owners){
        foreach(var owner in owners.Values)owner.Dispose();
        owners.Clear();
    }
#endif
    bool autoChunk;
    bool selectedIntent=false;
    void DispatchWithSource(IDisposable selectionPins){
#if TRANSFER_PREVIEW
        bool mergeIntent=stage==null&&mergeFolder!=null&&queue.Count>=256&&
            Environment.GetEnvironmentVariable("DISKRESCUE_MERGE_INTENT")!="0"&&
            queue.Count(m=>m.Size<MiB)>=256;
        if((stage!=null&&deferredDirs.Count>0||mergeIntent)&&directLock&&!usb&&job.WorkerLimit==0&&
           !singleOpen&&!narrowGuard&&!job.PreferRobo&&Root(dest)==system&&
           job.Protected.Length==0&&ledger.Count==0&&job.PriorId==null&&
           Environment.GetEnvironmentVariable("DISKRESCUE_TREE_INTENT")!="0"&&Native.SupportsChunk()){
            // Exact parent spelling matters on case-sensitive NTFS. Publish a
            // read-only map to workers only after every directory is pinned.
            var owners=new Dictionary<string,IDisposable>(StringComparer.Ordinal);
            try{
                foreach(var parent in queue.Where(m=>m.Size<Block).Select(m=>Path.GetDirectoryName(m.Source)).Distinct(StringComparer.Ordinal)){
                    Check();
                    if(owners.Count>=129)break;
                    var pin=Native.PinDirectory(parent);
                    if(pin==null)break;
                    owners.Add(parent,pin);
                }
                if(queue.All(m=>m.Size>=Block||owners.ContainsKey(Path.GetDirectoryName(m.Source)))){
                    treeSources=owners;
                    autoChunk=windowsTarget=!mergeIntent;
                    if(mergeIntent)Status.Workers=max=WindowsLanes(max,Environment.GetEnvironmentVariable("DISKRESCUE_SSD_LANES"));
                    Dispatch();
                    return;
                }
            }finally{
                treeSources=null;
                autoChunk=windowsTarget=false;
                ReleaseTreeOwners(owners);
            }
        }
        // Borrow the pinned source chain held by Run. Never reuse a handle
        // across parent spelling differences, including case-sensitive trees.
        if(selectionPins!=null&&pinnedLeaf!=null&&stage==null&&directLock&&!usb&&
           job.WorkerLimit==0&&!job.PreferRobo&&job.Protected.Length==0&&ledger.Count==0&&
           job.PriorId==null&&queue.Count>=256&&!singleOpen&&
           Environment.GetEnvironmentVariable("DISKRESCUE_SELECTION_INTENT")!="0"&&Native.SupportsChunk()){
            string owner=Path.GetDirectoryName(Normalize(job.Inputs[0]));
            if(queue.All(m=>m.Size<MiB&&Path.GetDirectoryName(m.Source)==owner)){
                sourcePins=selectionPins;
                Status.Workers=max=WindowsLanes(max,Environment.GetEnvironmentVariable("DISKRESCUE_SSD_LANES"));
                selectedIntent=true;
                try{Dispatch();}finally{sourcePins=null;selectedIntent=false;}
                return;
            }
        }
        // Automatic mode is confined to new flat NTFS batches. Leave explicit
        // strategies, protected media, verification and resume paths untouched.
        bool mixedIntent=stage!=null&&Environment.GetEnvironmentVariable("DISKRESCUE_MIX_INTENT")!="0"&&
            Environment.GetEnvironmentVariable("DISKRESCUE_MIX_LANES")!="1"&&
            queue.Any(m=>m.Size>=MiB)&&queue.Count(m=>m.Size<MiB)>=256;
        bool candidate=stage!=null&&directLock&&!usb&&job.WorkerLimit==0&&!job.PreferRobo&&
            job.Protected.Length==0&&job.PriorId==null&&ledger.Count==0&&deferredDirs.Count==0&&
            Root(dest)==system&&queue.Count>=256&&!singleOpen&&!narrowGuard&&
            Environment.GetEnvironmentVariable("DISKRESCUE_CHUNK")==null&&
            Environment.GetEnvironmentVariable("DISKRESCUE_LOCAL_OPENERS")==null&&
            (mixedIntent||queue.All(m=>m.Size<MiB))&&Native.SupportsChunk();
        if(directLock&&!usb&&Root(dest)==system&&queue.Count>=64&&!job.PreferRobo&&
            (candidate||Environment.GetEnvironmentVariable("DISKRESCUE_RELATIVE")=="1")){
            string parent=Path.GetDirectoryName(queue[0].Source);
            if(!Under(dest,parent)&&queue.All(m=>Path.GetDirectoryName(m.Source)==parent)){
                using(sourcePins=Native.PinDirectory(parent)){
                    autoChunk=candidate&&sourcePins!=null;
                    windowsTarget=autoChunk&&(mixedIntent||PreferWindowsTarget(queue.Count,Environment.GetEnvironmentVariable("DISKRESCUE_WINDOWS_TARGET")));
                    try{Dispatch();}finally{sourcePins=null;autoChunk=false;}
                }
                return;
            }
        }
#endif
        Dispatch();
    }
    string StagePath(string path){
        if(!path.StartsWith(finalFolder+"\\",StringComparison.Ordinal))throw new IOException("Invalid staging path");
        return Path.Combine(stage,path.Substring(finalFolder.Length+1));
    }
    IDisposable chunkTarget;
#if TRANSFER_PREVIEW
    // Kept outside the directory being renamed. Bind the path to this job
    // and file; resume still compares every byte of the existing prefix.
    string StreamPart(Mark m){
        using(var sha=SHA256.Create()){
            var token=Blocks.Hex(sha.ComputeHash(Encoding.Unicode.GetBytes(m.Source+"\0"+m.Dest)));
            return Path.Combine(dest,".dr-"+job.Id+"-"+token+".partial");
        }
    }
    Mark parallelStream;
    // JIT only: no fabricated transfer request and no method invocation.
    internal static int PrepareCode(){
        int compiled=0;
        const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.Instance|
            System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public;
        foreach(string name in new[]{nameof(Run),nameof(Scan),nameof(DispatchWithSource),nameof(Dispatch),
            nameof(TryOverlap),nameof(RunLanes),nameof(ProcessOne),nameof(Copy),nameof(Pump),
            nameof(PublishBatch),nameof(Publish),nameof(Record)}){
            var method=typeof(TransferEngine).GetMethod(name,flags);
            if(method==null)continue;
            var state=(System.Runtime.CompilerServices.AsyncStateMachineAttribute)
                Attribute.GetCustomAttribute(method,typeof(System.Runtime.CompilerServices.AsyncStateMachineAttribute));
            if(state!=null)method=state.StateMachineType.GetMethod("MoveNext",flags);
            if(method==null)continue;
            System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(method.MethodHandle);
            compiled++;
        }
        return compiled;
    }
    // One writer observes each completed 16 MiB checkpoint. A sustained
    // stall lowers concurrency only for subsequent small-file claims.
    internal sealed class StreamBudget {
        int slow,fast;
        public int Limit=8;
        public int Observe(long waitTicks){
            if(waitTicks>=Stopwatch.Frequency/25){
                fast=slow=0;
                Limit=Math.Max(3,Limit-2);
            }else if(waitTicks>=Stopwatch.Frequency/100){
                fast=0;
                if(++slow>=2){slow=0;Limit=Math.Max(3,Limit-2);}
            }else if(waitTicks<=Stopwatch.Frequency/333){
                slow=0;
                if(++fast>=2){fast=0;Limit=Math.Min(8,Limit+1);}
            }else{slow=fast=0;}
            return Limit;
        }
    }
    StreamBudget streamBudget;
    void ObserveWrites(long ticks){
        Status.PeakStreamWaitTicks=Math.Max(Status.PeakStreamWaitTicks,ticks);
        int old=Status.Workers;
        int updated=streamBudget.Observe(ticks);
        Status.StreamWindows++;
        if(updated<old)Status.StreamBackoffs++;
        if(updated>old)Status.StreamRecoveries++;
        Volatile.Write(ref Status.Workers,updated);
    }
    bool TryOverlap(Mark[] batch){
        var mode=Environment.GetEnvironmentVariable("DISKRESCUE_OVERLAP");
        if(!autoChunk||!windowsTarget||!systemBatch||!directLock||!pinned||usb||sourcePins==null||
            treeSources!=null||job.Verify||job.PreferRobo||job.Inputs.Length!=1||job.PriorId!=null||
            job.WorkerLimit!=0||ledger.Count!=0||deferredDirs.Count!=0||max!=8||batch.Length+1!=queue.Count||
            (mode!="1"&&mode!="adaptive")||
            Environment.GetEnvironmentVariable("DISKRESCUE_RANGES")=="1")return false;
        var stream=queue.First(m=>m.Size>=Block);
        if(stream.Size<64*MiB||stream.Offset!=0)return false;
        string path=StreamPart(stream);
        if(path.Length>=248||File.Exists(path)||Directory.Exists(path)||reserved.Contains(path))return false;
        Guard.CheckLinks(path);
        stream.Part=path;
        parallelStream=stream;
        if(mode=="adaptive")streamBudget=new StreamBudget();
        Status.OverlapStreams=1;
        // One of the same eight lanes runs the existing asynchronous pump.
        // Once it finishes it can take small files from the shared queue.
        RunLanes(new[]{stream}.Concat(batch).ToArray());
        return true;
    }
#endif
    void Dispatch(){
        if(stage!=null){
            systemBatch=Root(dest)==system&&job.Protected.Length==0&&Root(job.Inputs[0])==system;
            using(var pins=Native.PinDirectory(stage)){
                pinned=pins!=null;
#if TRANSFER_PREVIEW
                if(windowsTarget&&pinned&&systemBatch)
                    Status.Workers=max=WindowsLanes(max,Environment.GetEnvironmentVariable("DISKRESCUE_SSD_LANES"));
                if((autoChunk||useChunk)&&pinned&&deferredDirs.Count==0&&Environment.GetEnvironmentVariable("DISKRESCUE_TARGET_INTENT")=="1")
                    chunkTarget=pins;
#endif
                var children=new List<IDisposable>();
                try{
                    foreach(string dir in deferredDirs){
                        Check();
                        string path=StagePath(dir);
                        if(!pinned||!CreateDirectoryW(path,IntPtr.Zero))
                            throw new IOException("Cannot secure staging folder: "+path);
                        var child=Native.PinDirectory(path);
                        if(child==null)throw new IOException("Cannot lock staging folder: "+path);
                        children.Add(child);
                    }
                    var batchFiles=queue.Where(m=>m.Size<Block).ToArray();
                    long batchStart=clock.ElapsedMilliseconds;
                    if(usb){
                        long start=clock.ElapsedMilliseconds;
                        RunUsb(batchFiles,true);
                        Status.UsbSmallMs=clock.ElapsedMilliseconds-start;
                    }
                    else if(!TryRobo(batchFiles)){
#if TRANSFER_PREVIEW
                        if(!TryOverlap(batchFiles))
#endif
                        if(!TryMixedLanes(batchFiles))RunLanes(batchFiles);
                    }
                    else if(Status.Backend=="Robocopy"&&stop!=null)
                        throw new IOException(T("Batch interrupted. Inspect ","批次中断，请检查 ")+stage);
                    Status.BatchMs=clock.ElapsedMilliseconds-batchStart;
                }
                finally{chunkTarget=null;foreach(var child in children)child.Dispose();pinned=false;}
            }
#if TRANSFER_PREVIEW
            if(treeSources!=null)ReleaseTreeOwners(treeSources);
#endif
            long before=clock.ElapsedMilliseconds;
            PublishBatch();
            Status.PublishMs=clock.ElapsedMilliseconds-before;
            stage=null;
            if(stop!=null)return;
#if TRANSFER_PREVIEW
            if(parallelStream!=null)return;
#endif
            queue.RemoveAll(m=>m.Size<Block);
        }
        // Avoid competing with the sequential stream for queue depth.
        // Reuse bounded lanes for the small batch, then run one large file at a time.
        var large=queue.Where(m=>m.Size>=64*MiB).ToArray();
        var files=queue.Where(m=>m.Size<64*MiB).ToArray();
        if(usb){
            var tiny=files.Where(m=>m.Size<MiB).ToArray();
            mixedUsb=tiny.Length!=files.Length||large.Length!=0;
            long start=clock.ElapsedMilliseconds;
            RunUsb(tiny,true);
            Status.UsbSmallMs+=clock.ElapsedMilliseconds-start;
            start=clock.ElapsedMilliseconds;
            RunUsb(files.Where(m=>m.Size>=MiB).ToArray(),false);
            Status.UsbMediumMs=clock.ElapsedMilliseconds-start;
            if(large.Length!=0)Status.Workers=1;
        }else RunLanes(files);
#if TRANSFER_PREVIEW
        // No large stream uses relative opens. Release all source directory
        // guards as soon as the merge workers have joined, even on pause.
        if(treeSources!=null)ReleaseTreeOwners(treeSources);
#endif
        if(large.Length!=0){
            long start=clock.ElapsedMilliseconds;
            Task.Run(()=>CopyLarge(large)).GetAwaiter().GetResult();
            Status.LargeMs=clock.ElapsedMilliseconds-start;
            if(usb)Status.UsbLargeMs=Status.LargeMs;
        }
    }
    void RunUsb(Mark[] files,bool small){
        if(files.Length==0||stop!=null)return;
        if(small&&directLock&&files.Length>=64&&job.WorkerLimit==0){
            // Keep scan order. Pool short runs rather than starting threads per tiny folder.
            int pending=0;
            for(int i=0;i<files.Length&&stop==null;){
                string parent=Path.GetDirectoryName(files[i].Source);
                int end=i+1;
                while(end<files.Length&&Path.GetDirectoryName(files[end].Source)==parent)end++;
                if(end-i>=64&&!Under(dest,parent)){
                    if(i>pending)UsbSegment(new ArraySegment<Mark>(files,pending,i-pending).ToArray(),true,null);
                    if(stop!=null)return;
                    UsbSegment(i==0&&end==files.Length?files:new ArraySegment<Mark>(files,i,end-i).ToArray(),true,parent);
                    pending=end;
                }
                i=end;
            }
            if(pending!=0){
                if(stop==null&&pending<files.Length)UsbSegment(new ArraySegment<Mark>(files,pending,files.Length-pending).ToArray(),true,null);
                return;
            }
        }
        if(stop==null)UsbSegment(files,small,null);
    }
    bool preparing,mixedUsb;
    readonly int[] histogram=new int[1001];
    void UsbSegment(Mark[] files,bool small,string parent){
        smallPhase=small;
        preparing=false;
        phaseLimit=Math.Min(files.Length,Math.Min(max,small?4:2));
        Status.Workers=Math.Min(2,phaseLimit);
        lastTune=clock.ElapsedMilliseconds;lastTraffic=Status.Traffic;lastGood=Status.Good;
        lastRate=lastLatency=0;latency=count=0;
        if(parent!=null){
            using(var pin=Native.PinDirectory(parent)){
                if(pin!=null){
                    preparing=true;
#if TRANSFER_PREVIEW
                    if(singleOpen&&Native.SupportsChunk()&&Environment.GetEnvironmentVariable("DISKRESCUE_USB_INTENT")=="1"){
                        // The pinned directory is on the source SSD, never the USB.
                        Status.Workers=phaseLimit;
                        RunPrepared(files,0,pin);
                        return;
                    }
#endif
                    RunPrepared(files);return;
                }
            }
        }
        RunLanes(files);
    }
    // Separate read-only NTFS guard opens from the bounded USB writers.
    // The same handle remains locked until CopyNew returns. Never queue USB reads.
    internal static int OpenBudget(int files,bool mixed){
        return files<128?4:mixed?12:8;
    }
    void RunPrepared(Mark[] files,int localBudget=0,IDisposable usbSource=null){
        bool local=localBudget>0;
        warmReads=false;sampleCount=fastCount=0;
        int budget=local?localBudget:OpenBudget(files.Length,mixedUsb);
#if TRANSFER_PREVIEW
        if(Root(dest)==system&&Environment.GetEnvironmentVariable("DISKRESCUE_USB_FIXTURE")=="1"&&
           int.TryParse(Environment.GetEnvironmentVariable("DISKRESCUE_OPEN_BUDGET"),out int requested)&&
           requested>=2&&requested<=12)budget=requested;
#endif
        activeOpeners=local||mixedUsb?budget:Math.Min(4,budget);
        Status.OpenWorkers=Math.Max(Status.OpenWorkers,activeOpeners);
        slowCount=0;windowStart=Stopwatch.GetTimestamp();waitAtStart=Status.ReadyWaitTicks;
        int cursor=-1,remaining=budget,abort=0;
        using(var readyFiles=new BlockingCollection<Mark>(8)){
            var producers=Enumerable.Range(0,remaining).Select(lane=>Task.Factory.StartNew(()=>{
                try{
                    while(stop==null&&Volatile.Read(ref abort)==0&&Volatile.Read(ref cursor)<files.Length-1){
                        if(lane>=Volatile.Read(ref activeOpeners)){Thread.Sleep(5);continue;}
                        int index=Interlocked.Increment(ref cursor);
                        if(index>=files.Length)break;
                        var m=files[index];
                        bool handed=false;
                        try{
                            long start=Stopwatch.GetTimestamp();
                            if(!local||m.Size<MiB)try{
                                m.BufferedRead=singleOpen||(!mixedUsb&&warmReads);
                                long at=0;
#if TRANSFER_PREVIEW
                                if(usbSource!=null){
                                    m.Prepared=Native.RelativeRead(usbSource,Path.GetFileName(m.Source),m.Size,m.Modified,out at,true,true);
                                    if(m.Prepared!=null)Interlocked.Increment(ref Status.RelativeOpens);
                                }
#endif
                                if(m.Prepared==null)m.Prepared=Native.ReadLocked(m.Source,m.Size,m.Modified,out at,!m.BufferedRead);
                                if(!local)ObserveOpen(at-start,budget);
                                MeasureOpen(at-start);
                                int bucket=(int)Math.Min(1000,Math.Ceiling((at-start)*1000.0/Stopwatch.Frequency));
                                Interlocked.Increment(ref histogram[bucket]);
                                Interlocked.Add(ref Status.OpenTicks,Stopwatch.GetTimestamp()-start);
                                Interlocked.Increment(ref Status.PreparedOpens);
                            }catch(Exception e)when(e is IOException||e is UnauthorizedAccessException){
                                // The normal copy path retries and journals inaccessible files.
                                Interlocked.Increment(ref Status.OpenFallbacks);
                            }
                            while(stop==null&&Volatile.Read(ref abort)==0)
                                if(readyFiles.TryAdd(m,25)){handed=true;break;}
                        }finally{if(!handed)ReleasePrepared(m);}
                    }
                }finally{if(Interlocked.Decrement(ref remaining)==0)readyFiles.CompleteAdding();}
            },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default)).ToArray();
            try{
                var writers=Enumerable.Range(0,local?Math.Min(8,max):phaseLimit).Select(lane=>Task.Factory.StartNew(()=>{
                    while(stop==null&&!readyFiles.IsCompleted){
                        if(lane>=Volatile.Read(ref Status.Workers)){Thread.Sleep(25);continue;}
                        long start=Stopwatch.GetTimestamp();
                        bool got=readyFiles.TryTake(out Mark m,50);
                        Interlocked.Add(ref Status.ReadyWaitTicks,Stopwatch.GetTimestamp()-start);
                        if(!got)continue;
                        try{ProcessOne(m).GetAwaiter().GetResult();}
                        finally{ReleasePrepared(m);}
                        if(!local&&lane==0)Tune();
                    }
                },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default)).ToArray();
                Task.WhenAll(writers).GetAwaiter().GetResult();
            }finally{
                Volatile.Write(ref abort,1);
                try{Task.WhenAll(producers).GetAwaiter().GetResult();}
                finally{while(readyFiles.TryTake(out Mark leftover))ReleasePrepared(leftover);}
                long rank=(Status.PreparedOpens*95L+99)/100;
                for(int i=0;i<histogram.Length;i++){
                    if((rank-=histogram[i])<=0){Status.PreparedP95Ms=i;break;}
                }
            }
        }
    }
    static void ReleasePrepared(Mark m){
        m.Prepared?.Dispose();m.Prepared=null;
    }
    bool TryMixedLanes(Mark[] files){
#if TRANSFER_PREVIEW
        if(Environment.GetEnvironmentVariable("DISKRESCUE_MIX_LANES")!="1")return false;
        if(!directLock||!systemBatch||!pinned||job.WorkerLimit!=0||job.PreferRobo||
           max!=8||files.Length<256)return false;
        var tiny=files.Where(m=>m.Size<MiB).ToArray();
        var medium=files.Where(m=>m.Size>=MiB).ToArray();
        if(tiny.Length<256||medium.Length==0||medium.Length>tiny.Length/4)return false;
        // Two lanes prioritize bulk work while the rest hide first-open latency.
        // Steal only after exhausting the preferred queue. Join before publication.
        int nextTiny=-1,nextMedium=-1;
        Status.MixedLanes=Status.Workers=14;
        var tasks=Enumerable.Range(0,14).Select(lane=>Task.Factory.StartNew(()=>{
            while(stop==null){
                int i;
                Mark m;
                if(lane<2&&(i=Interlocked.Increment(ref nextMedium))<medium.Length)m=medium[i];
                else if((i=Interlocked.Increment(ref nextTiny))<tiny.Length)m=tiny[i];
                else if((i=Interlocked.Increment(ref nextMedium))<medium.Length)m=medium[i];
                else break;
                ProcessOne(m).GetAwaiter().GetResult();
            }
        },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default)).ToArray();
        try{Task.WhenAll(tasks).GetAwaiter().GetResult();}
        finally{Status.Workers=max;}
        return true;
#else
        return false;
#endif
    }
#if TRANSFER_PREVIEW
    internal static int SpreadFolders(Mark[] files){
        // Order the dispatch snapshot only. Do not change reservations, job
        // order, checkpoint records or the destination chosen during planning.
        var buckets=new Dictionary<string,Queue<Mark>>(StringComparer.Ordinal);
        var pending=new Queue<Queue<Mark>>();
        foreach(var file in files){
            var folder=Path.GetDirectoryName(file.Dest);
            if(!buckets.TryGetValue(folder,out var bucket)){
                bucket=new Queue<Mark>();
                buckets.Add(folder,bucket);
                pending.Enqueue(bucket);
            }
            bucket.Enqueue(file);
        }
        if(pending.Count<2)return 0;
        int index=0;
        while(pending.Count!=0){
            var bucket=pending.Dequeue();
            files[index++]=bucket.Dequeue();
            if(bucket.Count!=0)pending.Enqueue(bucket);
        }
        return index;
    }
#endif
    void RunLanes(Mark[] files){
        if(files.Length>0&&Status.InitialLanes==0)Status.InitialLanes=Status.Workers;
#if TRANSFER_PREVIEW
        if(treeSources!=null&&treeSources.Count>1&&files.Length>=256&&Status.OrderedFiles==0){
            string spread=Environment.GetEnvironmentVariable("DISKRESCUE_SPREAD_FOLDERS");
            if(spread=="1"||(spread==null&&files.Length==queue.Count&&files.All(m=>m.Size<MiB)))
                Status.Interleaved=SpreadFolders(files);
        }
        if(!usb&&directLock&&systemBatch&&pinned&&stage!=null&&!singleOpen&&
           job.WorkerLimit==0&&!job.PreferRobo&&files.Length>=256&&
           int.TryParse(Environment.GetEnvironmentVariable("DISKRESCUE_LOCAL_OPENERS"),out int openers)&&
           openers>=4&&openers<=24&&files.Count(m=>m.Size<MiB)>=256){
            string parent=Path.GetDirectoryName(files[0].Source);
            if(!Under(dest,parent)&&files.All(m=>Path.GetDirectoryName(m.Source)==parent)){
                using(var pin=Native.PinDirectory(parent)){
                    if(pin!=null){RunPrepared(files,openers);return;}
                }
            }
        }
#endif
        int index=-1;
        int lanes=Math.Min(usb?phaseLimit:max,files.Length);
        var tasks=Enumerable.Range(0,lanes).Select(lane=>Task.Factory.StartNew(()=>{
            while(stop==null&&Volatile.Read(ref index)<files.Length-1){
                if(lane>=Volatile.Read(ref Status.Workers)){
#if TRANSFER_PREVIEW
                    if(streamBudget!=null){Thread.Sleep(1);continue;}
#endif
                    Thread.Sleep(25);continue;
                }
                int i=Interlocked.Increment(ref index);
                if(i>=files.Length)break;
                ProcessOne(files[i]).GetAwaiter().GetResult();
#if TRANSFER_PREVIEW
                if(streamBudget!=null)continue;
#endif
                if(lane==0)Tune();
            }
        },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default)).ToArray();
        Task.WhenAll(tasks).GetAwaiter().GetResult();
    }
    void PublishBatch(){
        Destination();
        Guard.CheckLinks(stage);
        Guard.CheckLinks(finalFolder);
        var staged=ready.AsEnumerable();
#if TRANSFER_PREVIEW
        if(parallelStream!=null)staged=staged.Where(item=>item.Key!=parallelStream);
#endif
        var expected=staged.ToDictionary(item=>item.Key.Part,item=>item.Key,StringComparer.Ordinal);
        bool clean=true;
        var dirs=new HashSet<string>(deferredDirs.Select(StagePath),StringComparer.Ordinal);
        var pending=new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(stage));
        while(pending.Count!=0){
            var dir=pending.Pop();
            Guard.CheckLinks(dir.FullName);
            foreach(var entry in dir.EnumerateFileSystemInfos()){
                if((entry.Attributes&FileAttributes.ReparsePoint)!=0){clean=false;continue;}
                if(entry is DirectoryInfo child&&dirs.Remove(child.FullName))pending.Push(child);
                else if(entry is FileInfo file&&expected.TryGetValue(file.FullName,out Mark m)&&file.Length==m.Size)
                    expected.Remove(file.FullName);
                else clean=false;
            }
        }
        if(expected.Count!=0||dirs.Count!=0)throw new IOException("Staged files changed. Inspect "+stage);
        if(Status.Backend=="Robocopy"){
            Check();
            if(!clean||ready.Count!=queue.Count)throw new IOException("Unexpected staging contents: "+stage);
            Status.Note=T("Robocopy /MT:8 · sizes checked by DiskRescue","Robocopy /MT:8 · 已核对大小");
        }
        if(usb){
            Destination();
            Guard.CheckLinks(stage);
            Guard.CheckLinks(finalFolder);
        }
        Status.BatchValidated=ready.Count;
        if(clean){
            // Let the no-replace rename arbitrate even a last-instant collision.
            try{Directory.Move(stage,finalFolder);Status.FolderCommits++;}
            catch(IOException)when(Directory.Exists(finalFolder)){
                Guard.CheckLinks(finalFolder);
                clean=false;
            }
        }
        if(!clean){
            // A failed native copy may leave an incomplete file. Publish
            // only individually checked successes, never the failed file.
            clean=false;
            if(!Directory.Exists(finalFolder)&&!CreateDirectoryW(finalFolder,IntPtr.Zero))
                throw new IOException("Destination unavailable: "+finalFolder);
            Status.Note="Check staging folder: "+stage;
            CreateDeferred();
        }
        foreach(var item in ready){
            Mark m=item.Key;
            bool separate=!clean;
#if TRANSFER_PREVIEW
            if(m==parallelStream){
                separate=true;
                Destination();
                Guard.CheckLinks(m.Part);
                if(m.Part!=StreamPart(m)||new FileInfo(m.Part).Length!=m.Size)
                    throw new IOException("Large transfer changed before publication");
            }
#endif
            if(separate){
                if(usb)Destination();
                Guard.CheckLinks(Path.GetDirectoryName(m.Dest));
                Guard.CheckLinks(m.Part);
                Publish(m);
            }
            m.Part=null;
            if(!separate)log.WriteLine(item.Value);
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
        int interval=usb?(preparing&&!mixedUsb?350:1000):5000;
        if(now-lastTune<interval||max==1)return;
        long traffic=Interlocked.Read(ref Status.Traffic);
        // Successful staged files aren't journalled as Good until publication.
        int good=Volatile.Read(ref Status.Good);
        if(usb&&stage!=null){lock(ready)good=ready.Count;}
        double rate=(usb&&smallPhase?good-lastGood:traffic-lastTraffic)/(double)(now-lastTune);
        double ms=Interlocked.Exchange(ref latency,0)/(double)Math.Max(1,Interlocked.Exchange(ref count,0));
        if(usb){
            int next=rate<=0?1:UsbWorkers(Status.Workers,phaseLimit,lastRate,rate,lastLatency,ms);
            if(next!=Status.Workers)Status.TurboAdjustments++;
            Status.Workers=next;lastGood=good;
        }
        else if(lastRate>0&&(rate<lastRate*.85||ms>lastLatency*1.7+5))Status.Workers=Math.Max(1,Status.Workers-1);
        else if(rate>=lastRate*.98)Status.Workers=Math.Min(max,Status.Workers+1);
        lastRate=rate;lastLatency=ms;lastTraffic=traffic;lastTune=now;
    }
    async Task ProcessOne(Mark m){
        long started=clock.ElapsedMilliseconds;
        active[m.Source]=1;Status.Current=m.Source;
        try{
            for(int attempt=0;;attempt++){
                try{
                    Check(m.Source);
                    await Copy(m);
#if TRANSFER_PREVIEW
                    if(m==parallelStream)Status.LargeMs=clock.ElapsedMilliseconds-started;
#endif
                    if(stage!=null){
                        // Encode concurrently, but commit records only after publication.
                        var part=m.Part;
                        m.Part=null;m.Status="Done";m.Message="";
                        string line=DoneLine(m);
                        m.Part=part;
                        lock(ready)ready.Add(new KeyValuePair<Mark,string>(m,line));
                        Interlocked.Add(ref Status.InFlight,m.Size);
#if TRANSFER_TESTS
                        // Trigger test commands before this batch can be published.
                        Interlocked.Exchange(ref FirstCopied,null)?.Invoke();
#endif
                        return;
                    }
                    Record(m,"Done");Interlocked.Add(ref Status.Bytes,m.Size);
                    Interlocked.Increment(ref Status.Good);
#if TRANSFER_TESTS
                    Interlocked.Exchange(ref FirstCopied,null)?.Invoke();
#endif
                    return;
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
#if TRANSFER_PREVIEW
            if(m==parallelStream&&streamBudget!=null)Volatile.Write(ref Status.Workers,max);
#endif
            active.TryRemove(m.Source,out _);skip.TryRemove(m.Source,out _);
            if(Status.Current==m.Source)Status.Current=active.FirstOrDefault().Key??"";
            Interlocked.Add(ref latency,clock.ElapsedMilliseconds-started);Interlocked.Increment(ref count);
        }
    }

    // Fixed journal schema for successful fast copies. Use the full serializer
    // for unusual path characters. The reader also accepts older records.
    static bool NeedsEscaping(string path){
        foreach(char c in path)if(c<' '||c=='"')return true;
        return false;
    }
    internal static Mark ReadJournalMark(string line){
        // Accept only the exact compact schema produced by DoneLine. All
        // other JSON (including checkpoints and verified jobs) uses the
        // original parser. Do not interpret escapes except doubled slashes.
        const string start="{\"Source\":\"",dest="\",\"Dest\":\"",size="\",\"Size\":",
            modified=",\"Modified\":",end=",\"Status\":\"Done\"}";
        if(line.Length<=65536&&line.StartsWith(start,StringComparison.Ordinal)&&line.EndsWith(end,StringComparison.Ordinal)){
            int d=line.IndexOf('"',start.Length);
            int z=d<0||d+dest.Length>line.Length?-1:line.IndexOf('"',d+dest.Length);
            int t=z<0||z+size.Length>line.Length?-1:line.IndexOf(',',z+size.Length);
            if(d>start.Length&&z>d+dest.Length&&t>z+size.Length&&t+modified.Length<line.Length-end.Length&&
               String.CompareOrdinal(line,d,dest,0,dest.Length)==0&&String.CompareOrdinal(line,z,size,0,size.Length)==0&&
               String.CompareOrdinal(line,t,modified,0,modified.Length)==0){
                var culture=System.Globalization.CultureInfo.InvariantCulture;
                const System.Globalization.NumberStyles digits=System.Globalization.NumberStyles.None;
                if(long.TryParse(line.Substring(z+size.Length,t-z-size.Length),digits,culture,out long bytes)&&
                   long.TryParse(line.Substring(t+modified.Length,line.Length-end.Length-t-modified.Length),digits,culture,out long ticks)){
                    var mark=new Mark{Source=line.Substring(start.Length,d-start.Length).Replace("\\\\","\\"),
                        Dest=line.Substring(d+dest.Length,z-d-dest.Length).Replace("\\\\","\\"),
                        Size=bytes,Modified=ticks,Status="Done"};
                    if(!NeedsEscaping(mark.Source)&&!NeedsEscaping(mark.Dest)&&DoneLine(mark)==line)return mark;
                }
            }
        }
        return Jobs.Parse<Mark>(line);
    }
    internal static string DoneLine(Mark m){
        if(NeedsEscaping(m.Source)||NeedsEscaping(m.Dest))return Jobs.Json(m);
        return "{\"Source\":\""+m.Source.Replace("\\","\\\\")+"\",\"Dest\":\""+m.Dest.Replace("\\","\\\\")+
            "\",\"Size\":"+m.Size.ToString(System.Globalization.CultureInfo.InvariantCulture)+
            ",\"Modified\":"+m.Modified.ToString(System.Globalization.CultureInfo.InvariantCulture)+",\"Status\":\"Done\"}";
    }
    [DllImport("msvcrt.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern int memcmp([In] byte[] left,[In] byte[] right,UIntPtr length);
    static void Fill(Stream f,byte[] buffer,int n){
        int done=0;
        while(done<n){
            int k=f.Read(buffer,done,n-done);
            if(k==0)throw new EndOfStreamException();done+=k;
        }
    }
    void MeasureOpen(long duration){
        Interlocked.Add(ref Status.HandleTicks,duration);
        if(duration>=Stopwatch.Frequency/100)Interlocked.Increment(ref Status.SlowOpens);
        long peak;
        while(duration>(peak=Interlocked.Read(ref Status.MaxOpenTicks))&&
            Interlocked.CompareExchange(ref Status.MaxOpenTicks,duration,peak)!=peak){}
    }
    async Task Copy(Mark m){
        if(stage==null||!systemBatch){
            if(Root(dest)!=system||job.Protected.Length>0)Destination();
            if(Root(m.Source)!=system&&Identity(Root(m.Source))!=job.Volumes[Root(m.Source)])throw new Gone("Source changed / 源盘已更换");
        }
        if(pinnedLeaf!=null&&Path.GetDirectoryName(m.Dest)==pinnedLeaf){
            if((File.GetAttributes(pinnedLeaf)&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=FileAttributes.Directory)
                throw new IOException("Unsafe destination / 不安全的目标文件夹");
        }else if(pinnedMerge!=null){
            // The shared prefix is locked, but all directories beneath it still need validation.
            for(string d=Path.GetDirectoryName(m.Dest);d!=pinnedMerge;d=Path.GetDirectoryName(d)){
                if(d==null||(File.GetAttributes(d)&(FileAttributes.Directory|FileAttributes.ReparsePoint))!=FileAttributes.Directory)
                    throw new IOException("Unsafe merge destination");
            }
        }else if(!pinned)Guard.CheckLinks(stage??Path.GetDirectoryName(m.Dest));
        if(m.Size<Block&&!job.Verify){
            if(stage!=null)m.Part=StagePath(m.Dest);
            long begin=Stopwatch.GetTimestamp();
            long copied;
            long handleAt=0;
            var prepared=m.Prepared;
            m.Prepared=null;
            bool sharedRead=usb&&(prepared!=null?m.BufferedRead:singleOpen);
            bool committed=false;
            bool automatic=autoChunk&&pinned&&systemBatch&&stage!=null&&prepared==null&&m.Size>0;
#if TRANSFER_PREVIEW
            bool mergeRead=treeSources!=null&&stage==null;
            var owner=treeSources!=null&&(automatic||mergeRead)?treeSources[Path.GetDirectoryName(m.Source)]:sourcePins;
            if(owner!=null&&prepared==null&&(m.Size<MiB||automatic&&windowsTarget||mergeRead)){
                prepared=Native.RelativeRead(owner,Path.GetFileName(m.Source),m.Size,m.Modified,out handleAt,mergeRead||selectedIntent||automatic||useChunk&&singleOpen,mergeRead||selectedIntent||automatic||bufferedChunk);
                automatic&=prepared!=null;
                if(prepared!=null){
                    Interlocked.Increment(ref Status.RelativeOpens);
                    MeasureOpen(handleAt-begin);
                    Interlocked.Add(ref Status.OpenTicks,Stopwatch.GetTimestamp()-begin);
                }
            }
#else
            bool mergeRead=false;
#endif
            bool sequential=sequentialGuard&&singleOpen&&prepared==null&&directLock&&!usb&&m.Size<MiB&&Root(dest)==system;
            bool direct=directLock&&!sharedRead&&!sequential&&m.Size<MiB;
            bool narrow=narrowGuard&&direct&&prepared==null&&!usb&&!singleOpen&&Root(dest)==system;
            bool usedNarrow=false;
            using(var input=prepared??Native.ReadLocked(m.Source,m.Size,m.Modified,out handleAt,direct,sequential,narrow,out usedNarrow)){
                if(usedNarrow)Interlocked.Increment(ref Status.NarrowOpens);
                if(sequential)Interlocked.Increment(ref Status.SequentialOpens);
                long opened=Stopwatch.GetTimestamp();
                if(prepared==null){
                    MeasureOpen(handleAt-begin);
                    Interlocked.Add(ref Status.OpenTicks,opened-begin);
                }
                try{
                    // Preview experiment: copy from the guarded buffered handle,
                    // then publish through the still-exclusive validated output.
                    bool selectedChunk=selectedIntent&&prepared!=null&&handleCommit&&m.Size>0;
                    bool eligible=selectedChunk||automatic||directLock&&m.Size<MiB&&(sharedRead||!usb&&singleOpen&&Root(dest)==system);
                    Action<Microsoft.Win32.SafeHandles.SafeFileHandle> commit=null;
                    if(eligible&&handleCommit&&!usb&&stage==null&&pinnedLeaf!=null&&Path.GetDirectoryName(m.Dest)==pinnedLeaf){
                        commit=output=>{
                            Check(m.Source);
                            // Ancestors remain pinned through Dispatch. Only the leaf can change.
                            if((File.GetAttributes(pinnedLeaf)&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=FileAttributes.Directory)
                                throw new IOException("Unsafe destination / 不安全的目标文件夹");
                            long t=Stopwatch.GetTimestamp();
                            committed=Native.TryPublish(output,m.Dest);
                            Interlocked.Add(ref Status.RenameTicks,Stopwatch.GetTimestamp()-t);
                        };
                    }
                    bool chunk=selectedChunk||automatic||useChunk&&!usb&&direct&&stage!=null&&pinned&&systemBatch&&m.Size>0;
                    var target=chunk&&chunkTarget!=null&&Path.GetDirectoryName(m.Part)==stage?chunkTarget:null;
                    if(automatic&&windowsTarget||(mergeRead||selectedIntent)&&prepared!=null&&!selectedChunk){
                        // Keep the deny-write/delete source handle until CopyFileW returns.
                        Native.CopyNew(m.Source,m.Part);
                        Interlocked.Increment(ref Status.IntentCopies);
                    }
                    else if(eligible&&Native.TrySingleOpen(input,m.Part,(int)m.Size,alignedBuffers,commit,chunk,target,chunk?Status.ChunkTiming:null)){
                        if(chunk)Interlocked.Increment(ref Status.ChunkCopies);
                        Interlocked.Increment(ref Status.SingleOpenCopies);
                    }
                    else{
                        if(eligible)Interlocked.Increment(ref Status.SingleOpenFallbacks);
                        Native.CopyNew(m.Source,m.Part);
                    }
                }
                catch(IOException e)when(stage==null&&((e.HResult&65535)==80||(e.HResult&65535)==183)){
                    m.Part=m.Dest+"."+Guid.NewGuid().ToString("N")+".partial";
                    File.Copy(m.Source,m.Part,false);
                }
                copied=Stopwatch.GetTimestamp();
                Interlocked.Add(ref Status.NativeTicks,copied-opened);
            }
            Interlocked.Add(ref Status.GuardCloseTicks,Stopwatch.GetTimestamp()-copied);
            if(committed){
                Interlocked.Increment(ref Status.HandleCommits);
                Interlocked.Add(ref Status.Traffic,m.Size);
                return;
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
#if TRANSFER_PREVIEW
        if(m.Size>=64*MiB&&m.Offset==0&&directLock&&!usb&&!job.Verify&&Root(dest)==system&&
           job.WorkerLimit==0&&job.Protected.Length==0&&!job.PreferRobo&&job.PriorId==null&&ledger.Count==0&&
           Environment.GetEnvironmentVariable("DISKRESCUE_RANGES")=="1"&&Native.SupportsChunk()){
            CopyRanges(m);
            return;
        }
#endif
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
                            // Both buffers have exactly n valid bytes, including a short final block.
                            match=memcmp(a,b,(UIntPtr)(uint)n)==0;
                            if(match)hash?.TransformBlock(a,0,n,null,0);
                        }
                        if(match){
                            // Both streams are already at the verified prefix boundary.
                            await Pump(input,old,m,hash,a,b);
                        }
                        if(!match)m.Offset=0;
                    }
                }else m.Offset=0;
                if(m.Offset==0){
                    input.Position=0;hash?.Initialize();
                    if(File.Exists(m.Part)){
#if TRANSFER_PREVIEW
                        if(m==parallelStream)throw new IOException("Exclusive stream target unavailable");
#endif
                        m.Part=m.Dest+"."+Guid.NewGuid().ToString("N")+".partial";
                    }
#if TRANSFER_PREVIEW
                    string queueMode=Environment.GetEnvironmentVariable("DISKRESCUE_QUEUE_WRITES");
                    bool autoQueue=String.IsNullOrEmpty(queueMode)&&AutoSubmit(m.Size,Status.Count,job.WorkerLimit)
                        &&job.Inputs.Length==1&&job.PriorId==null&&!job.PreferRobo&&ledger.Count==0;
                    if(directLock&&!usb&&Root(dest)==system&&hash==null&&m.Size>=64*MiB&&
                       (autoQueue||queueMode=="1"))
                        await QueuedPump(input,m,a,b,autoQueue);
                    else
#endif
                    {
                        output=new FileStream(m.Part,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.Asynchronous|FileOptions.SequentialScan);
                        using(output){
                            if(m.Size>=64*MiB&&Guard.Room(m.Part,m.Size,Block))Native.Reserve(output,m.Size);
                            await Pump(input,output,m,hash,a,b);
                        }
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
#if TRANSFER_PREVIEW
                if(m==parallelStream)return;
#endif
                Publish(m);
            }
        }finally{buffers.Add(a);buffers.Add(b);}
    }
    void Publish(Mark m){
        long started=Stopwatch.GetTimestamp();
        try{File.Move(m.Part,m.Dest);}
        catch(IOException)when(File.Exists(m.Dest)||Directory.Exists(m.Dest)){
            m.Dest=Unique(m.Dest);
            File.Move(m.Part,m.Dest);
        }
        finally{Interlocked.Add(ref Status.RenameTicks,Stopwatch.GetTimestamp()-started);}
    }
#if TRANSFER_PREVIEW
    // A single ordered submitter. The reader may fill the other slot while
    // WriteFile blocks, but cannot issue a second request until handoff completes.
    internal sealed class Submitter:IDisposable {
        readonly AutoResetEvent start=new AutoResetEvent(false);
        readonly ManualResetEventSlim idle=new ManualResetEventSlim(true);
        readonly Thread worker;
        readonly TransferProgress progress;
        Native.WriteSlot slot;
        long offset;
        int length;
        Exception failure;
        public Submitter(TransferProgress status){
            progress=status;
            worker=new Thread(Loop){IsBackground=true,Name="DiskRescue write submission"};
            worker.Start();
        }
        void Loop(){
            while(true){
                start.WaitOne();
                if(slot==null)return;
                try{
                    long t=Stopwatch.GetTimestamp();
                    slot.Submit(offset,length);
                    Interlocked.Add(ref progress.WorkerSubmitTicks,Stopwatch.GetTimestamp()-t);
                    Interlocked.Increment(ref progress.WorkerSubmissions);
                }catch(Exception ex){failure=ex;}
                finally{idle.Set();}
            }
        }
        public void Wait(){
            idle.Wait();
            if(failure!=null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
        public void Post(Native.WriteSlot buffer,long position,int count){
            Wait();
            slot=buffer;offset=position;length=count;
            idle.Reset();start.Set();
        }
        public void Dispose(){
            idle.Wait();slot=null;start.Set();worker.Join();
            start.Dispose();idle.Dispose();
        }
    }
    internal static bool AutoSubmit(long size,int files,int limit)=>size>=1024L*MiB&&files==1&&limit==0;
    internal Action<long> CheckpointCompleted {get;set;}
    void CopyRanges(Mark m){
        // Explicit offsets, synchronous handles and no managed buffered writes.
        // Resume always goes through the existing byte-for-byte prefix check.
        bool intent=Environment.GetEnvironmentVariable("DISKRESCUE_RANGE_INTENT")=="1";
        using(var parent=intent?Native.PinDirectory(Path.GetDirectoryName(m.Source)):null)
        using(var folder=intent?Native.PinDirectory(Path.GetDirectoryName(m.Part)):null)
        using(var source=parent==null?null:Native.RelativeRead(parent,Path.GetFileName(m.Source),m.Size,m.Modified,out _,true,true))
        using(var input=source==null?new FileStream(m.Source,FileMode.Open,FileAccess.Read,FileShare.Read,1,FileOptions.SequentialScan):
            new FileStream(source,FileAccess.Read,1,false)){
            if(input.Length!=m.Size||Native.Modified(input)!=m.Modified)throw new IOException("Source changed / 来源已变更");
            if(File.Exists(m.Part))m.Part=m.Dest+"."+Guid.NewGuid().ToString("N")+".partial";
            long offset=0;
            bool reserve=Guard.Room(m.Part,m.Size,Block);
            using(var destination=folder==null||source==null?null:
                Native.RelativeOutput(folder,Path.GetFileName(m.Part),reserve?m.Size:0))
            using(var output=destination==null?new FileStream(m.Part,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.SequentialScan):
                new FileStream(destination,FileAccess.Write,1,false)){
                if(destination!=null)Interlocked.Increment(ref Status.RangeIntentPairs);
                else if(reserve)Native.Reserve(output,m.Size);
                var src=input.SafeFileHandle;
                var dst=output.SafeFileHandle;
                try{
                    while(offset<m.Size){
                        Check(m.Source);
                        int n=(int)Math.Min(4*MiB,m.Size-offset);
                        Native.CopyRange(src,dst,offset,(n+4095)&~4095,n);
                        offset+=n;
                        Interlocked.Increment(ref Status.RangeCopies);
                        Interlocked.Add(ref Status.Traffic,n);
                        Interlocked.Add(ref Status.InFlight,n);
                        if(offset%Block==0){
                            output.Flush();
                            if(output.Length!=offset)throw new IOException("Incomplete checkpoint");
                            m.Offset=offset;Record(m,"Checkpoint");
                            CheckpointCompleted?.Invoke(offset);
                            if(!Guard.Room(m.Part,Math.Min(Block,m.Size-offset),0))throw new NoSpace();
                        }
                    }
                }finally{Interlocked.Add(ref Status.InFlight,-offset);}
            }
            Check(m.Source);
            if(new FileInfo(m.Part).Length!=m.Size)throw new IOException("Size mismatch");
            File.SetLastWriteTimeUtc(m.Part,new DateTime(m.Modified,DateTimeKind.Utc));
            Publish(m);
        }
    }
    async Task QueuedPump(FileStream input,Mark m,byte[] a,byte[] b,bool automatic){
        long offset=0;
        bool direct=!automatic&&m.Size%4096==0&&Environment.GetEnvironmentVariable("DISKRESCUE_DIRECT_WRITES")=="1";
        using(var output=Native.NewQueuedOutput(m.Part,Guard.Room(m.Part,m.Size,Block)?m.Size:0,direct))
        using(var first=new Native.WriteSlot(output,a,direct))
        using(var second=new Native.WriteSlot(output,b,direct))
        using(var writer=automatic||Environment.GetEnvironmentVariable("DISKRESCUE_SUBMIT_THREAD")=="1"?new Submitter(Status):null){
            var slot=first;
            try{
                while(offset<m.Size){
                    Check(m.Source);
                    long at=Stopwatch.GetTimestamp();
                    slot.Drain();
                    Interlocked.Add(ref Status.WriteWaitTicks,Stopwatch.GetTimestamp()-at);
                    at=Stopwatch.GetTimestamp();
                    int n=await input.ReadAsync(slot.Data,0,(int)Math.Min(Math.Min(slot.Data.Length,Block-offset%Block),m.Size-offset));
                    Interlocked.Add(ref Status.ReadWaitTicks,Stopwatch.GetTimestamp()-at);
                    if(n==0)throw new EndOfStreamException();
                    Check(m.Source);
                    at=Stopwatch.GetTimestamp();
                    if(writer==null)slot.Submit(offset,n);
                    else writer.Post(slot,offset,n);
                    Interlocked.Add(ref Status.WriteStartTicks,Stopwatch.GetTimestamp()-at);
                    Interlocked.Increment(ref Status.QueuedWrites);
                    if(direct)Interlocked.Increment(ref Status.DirectWrites);
                    slot=slot==first?second:first;
                    offset+=n;
                    Interlocked.Add(ref Status.InFlight,n);Interlocked.Add(ref Status.Traffic,n);
                    if(offset%Block==0||offset==m.Size){
                        at=Stopwatch.GetTimestamp();
                        writer?.Wait();
                        first.Drain();second.Drain();
                        Interlocked.Add(ref Status.WriteWaitTicks,Stopwatch.GetTimestamp()-at);
                        if(offset%Block==0){
                            at=Stopwatch.GetTimestamp();
                            m.Offset=offset;Record(m,"Checkpoint");
                            CheckpointCompleted?.Invoke(offset);
                            if(!Guard.Room(m.Part,Math.Min(Block,m.Size-offset),0))throw new NoSpace();
                            Interlocked.Add(ref Status.CheckpointTicks,Stopwatch.GetTimestamp()-at);
                        }
                    }
                }
            }finally{Interlocked.Add(ref Status.InFlight,-offset);}
        }
    }
#endif
    async Task Pump(FileStream input,FileStream output,Mark m,SHA256 hash,byte[] a,byte[] b){
        long offset=input.Position;
        // Buffered WriteAsync can block in the submission call when extending
        // a file. Only offload after measuring a stall on a large local SSD job.
        bool allowOffload=directLock&&!usb&&Root(dest)==system&&m.Size>=64*MiB;
#if TRANSFER_PREVIEW
        if(Environment.GetEnvironmentVariable("DISKRESCUE_INLINE_WRITE")=="1")allowOffload=false;
#endif
        bool offload=false,readAhead=false;
#if TRANSFER_PREVIEW
        readAhead=allowOffload&&Environment.GetEnvironmentVariable("DISKRESCUE_CHECKPOINT_READ")=="1";
#endif
        Task<int> pendingRead=null;
#if TRANSFER_PREVIEW
        bool sampleWrites=streamBudget!=null&&m==parallelStream;
        long lastWrites=Status.WriteWaitTicks+Status.WriteStartTicks;
#endif
        Interlocked.Add(ref Status.InFlight,offset);
        Task write=Task.CompletedTask;
        try{
            while(offset<m.Size){
                Check(m.Source);
                long at=Stopwatch.GetTimestamp();
                var read=pendingRead??input.ReadAsync(a,0,(int)Math.Min(Math.Min(a.Length,Block-offset%Block),m.Size-offset));
                pendingRead=null;
                int n=await read;
                Interlocked.Add(ref Status.ReadWaitTicks,Stopwatch.GetTimestamp()-at);
                if(n==0)throw new EndOfStreamException();
                hash?.TransformBlock(a,0,n,null,0);
                at=Stopwatch.GetTimestamp();
                await write;
                Interlocked.Add(ref Status.WriteWaitTicks,Stopwatch.GetTimestamp()-at);
                at=Stopwatch.GetTimestamp();
                if(offload){
                    write=SubmitWrite(output,a,n);
                }else{
                    write=output.WriteAsync(a,0,n);
                }
                long submit=Stopwatch.GetTimestamp()-at;
                Interlocked.Add(ref Status.WriteStartTicks,submit);
                if(allowOffload&&submit>=Stopwatch.Frequency/500)offload=true;
                var temp=a;a=b;b=temp;offset+=n;
                Interlocked.Add(ref Status.Traffic,n);Interlocked.Add(ref Status.InFlight,n);
                if(offset%Block==0){
                    // Only the spare buffer is writable here. Never credit or submit
                    // these bytes until the previous block is committed to the journal.
                    if(readAhead&&offset<m.Size&&stop==null&&!skip.ContainsKey(m.Source)){
                        at=Stopwatch.GetTimestamp();
                        pendingRead=input.ReadAsync(a,0,(int)Math.Min(a.Length,m.Size-offset));
                        Interlocked.Add(ref Status.ReadWaitTicks,Stopwatch.GetTimestamp()-at);
                        Interlocked.Increment(ref Status.CheckpointReads);
                    }
                    at=Stopwatch.GetTimestamp();
                    await write;
                    Interlocked.Add(ref Status.WriteWaitTicks,Stopwatch.GetTimestamp()-at);
#if TRANSFER_PREVIEW
                    if(sampleWrites){
                        long nowWrites=Status.WriteWaitTicks+Status.WriteStartTicks;
                        ObserveWrites(nowWrites-lastWrites);
                        lastWrites=nowWrites;
                    }
#endif
                    at=Stopwatch.GetTimestamp();
                    output.Flush();
                    m.Offset=offset;Record(m,"Checkpoint");
#if TRANSFER_PREVIEW
                    CheckpointCompleted?.Invoke(offset);
#endif
                    if(!Guard.Room(m.Part,Math.Min(Block,m.Size-offset),0))throw new NoSpace();
                    Interlocked.Add(ref Status.CheckpointTicks,Stopwatch.GetTimestamp()-at);
                }
            }
        }finally{
            Interlocked.Add(ref Status.InFlight,-offset);
            // On pause, cancellation or failed checkpoint, drain speculative I/O
            // before returning either array to the pool. Preserve the primary error.
            if(pendingRead!=null){
                try{await pendingRead;}catch(IOException){}catch(OperationCanceledException){}
            }
            await write;
        }
        output.Flush();
    }
    // Capture by value before the pump swaps buffers. The pump still awaits
    // this write before reuse, checkpointing, publication or exception exit.
    static Task SubmitWrite(FileStream output,byte[] data,int length){
        return Task.Run(()=>output.WriteAsync(data,0,length));
    }
}
