using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Globalization;

static class Guard {
    // Keep headroom for .partial, collisions and framework directory limits.
    // Only generated output names are shortened. The journal retains the logical path.
    public static string Output(string root,string parent,string name,string id){
        string clean=Clean(name);
        if(parent.Length+1+clean.Length<=235)return Child(parent,name);
        return Compact(root,name,id);
    }
    public static string Compact(string root,string name,string id){
        string clean=Clean(name);
        string ext=Path.GetExtension(clean);
        if(ext.Length>20)ext=".disabled";
        string shortName="long-"+Blocks.Key(id).Substring(0,24)+ext;
        if(root.Length+1+shortName.Length>243)
            throw new PathTooLongException("Choose a shorter output root / 请使用更短的保存文件夹");
        return Child(root,shortName);
    }
    public static string Target(string path,int source) {
        string dir=Path.GetFullPath(path);
        if(!Regex.IsMatch(dir,@"^[a-zA-Z]:\\")||dir.Substring(2).Contains(":"))throw new IOException("Local volume required / 请选择本地磁盘");
        string root=Path.GetPathRoot(dir);
        var drive=new DriveInfo(root);
        if(drive.DriveType!=DriveType.Fixed && drive.DriveType!=DriveType.Removable)throw new IOException("Local disk required");
        if(source>=0)Native.CheckVolume(root,source);
        CheckLinks(dir);
        return dir;
    }
    public static void CheckLinks(string path){
        for(var d=new DirectoryInfo(path);d!=null;d=d.Parent){
            try{if((File.GetAttributes(d.FullName)&FileAttributes.ReparsePoint)!=0) throw new IOException("Link blocked / 禁止链接路径 "+d.Name);}
            catch(DirectoryNotFoundException){}catch(FileNotFoundException){}
        }
    }
    public static string Clean(string name) {
        string s=Regex.Replace(name,@"[\x00-\x1f<>:""/\\|?*\u202a-\u202e\u2066-\u2069]","_").TrimEnd(' ','.');
        if(s.Length==0)s="_";
        if(Regex.IsMatch(s,@"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³]|CONIN\$|CONOUT\$) *(?:\.|$)",RegexOptions.IgnoreCase))s="_"+s;
        s=Regex.Replace(s,@"\.\{[A-Fa-f0-9-]{36}\}$","_folder");
        if(s.Length>190)s=s.Substring(0,160).TrimEnd().TrimEnd('.')+"_"+Blocks.Key(s).Substring(0,12)+Path.GetExtension(s).Substring(0,Math.Min(Path.GetExtension(s).Length,12));
        if(Regex.IsMatch(s,@"\.(exe|msi|bat|cmd|com|scr|ps1|vbs|js|jse|lnk|hta|pif|url|reg|wsf|cpl|dll|sys|vbe|scf|inf|chm)$|^desktop\.ini$",RegexOptions.IgnoreCase))s+=".disabled";
        return s;
    }
    public static string Child(string root,string name) {
        var path=Path.GetFullPath(Path.Combine(root,Clean(name)));
        if(!path.StartsWith(root.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))throw new IOException("Path outside target");
        return path;
    }
    public static string Unique(string path) {
        var parent=Path.GetDirectoryName(path);
        var stem=Path.GetFileNameWithoutExtension(path);
        string ext=Path.GetExtension(path),s=path;
        for(int i=2;File.Exists(s)||Directory.Exists(s)||File.Exists(s+".partial");i++)
            s=Path.Combine(parent,stem+" ("+i+")"+ext);
        return s;
    }
    public static bool Room(string dir,long size,long reserve) {
        long avail=new DriveInfo(Path.GetPathRoot(dir)).AvailableFreeSpace;
        return size>=0 && avail-reserve>=size;
    }
}
class Counters {
    public int[] ReadMap;
    public int Good,Failed,Skipped;
    public long Done,Total;
    public string Current="",Result="";
    public readonly Stopwatch Watch=Stopwatch.StartNew();
    public static string Size(long n){
        string[] units={"B","KiB","MiB","GiB","TiB"};int i=0;
        double d=n;while(i<4&&d>=1024){d/=1024;i++;}
        return d.ToString(i==0?"N0":"0.##")+" "+units[i];
    }
    public string Stats(){
        double rate=Done/Math.Max(0.1,Watch.Elapsed.TotalSeconds);
        double left=rate>0?Math.Max(0,(Total-Done)/rate):0;
        return $"{Size(Done)} / {Size(Total)}    {Size((long)rate)}/s    ETA {(rate<=0?"—":TimeSpan.FromSeconds(Math.Min(left,31536000)).ToString(@"d\.hh\:mm\:ss"))}    ✓ {Good}    × {Failed}    ↷ {Skipped}";
    }
}
class NoSpace:IOException {public NoSpace():base("可用空间不足，换盘或腾出空间后继续 / Insufficient free space"){}}
sealed class RecoveryEngine {
    readonly IBlockSource src;
    readonly ExFat fs;
    readonly CancellationToken cancel;
    readonly Counters stats;
    public long Reserve=10L<<30;
    public string Folder;
    public readonly List<string> Completed=new List<string>();
    public string Key(Entry e)=>keys[e];
    public readonly Dictionary<Entry,string> Copies=new Dictionary<Entry,string>();
    readonly Dictionary<Entry,Tuple<long,string>> checkedCopies=new Dictionary<Entry,Tuple<long,string>>();
    readonly byte[] verifyBuffer=new byte[1048576];
    public string KnownHash(Entry e,FileStream locked){
        if(checkedCopies.TryGetValue(e,out var old)&&locked.Length==e.Size&&
           Copies[e]==locked.Name&&File.GetLastWriteTimeUtc(locked.Name).Ticks==old.Item1)return old.Item2;
        return null;
    }
    public readonly Dictionary<Entry,string> Failures=new Dictionary<Entry,string>();
    readonly Dictionary<Entry,string> directories=new Dictionary<Entry,string>();
    readonly Dictionary<Entry,Entry> parents=new Dictionary<Entry,Entry>();
    readonly Dictionary<Entry,string> keys=new Dictionary<Entry,string>();
    readonly Dictionary<string,Tuple<string,string>> saved=new Dictionary<string,Tuple<string,string>>();
    StreamWriter report;
    public RecoveryEngine(IBlockSource s,ExFat f,Counters progress,CancellationToken ct){
        src=s;fs=f;stats=progress;cancel=ct;
        if(f!=null){
            int i=0;
            foreach(var e in f.Root.Walk()){
                foreach(var c in e.Children)parents[c]=e;
                keys[e]=Blocks.Key(e.PathInSource+"|"+e.Cluster+"|"+e.Size+"|"+e.Time.Ticks+"|"+i++);
            }
        }
    }
    public static string Digest(string path,CancellationToken token,byte[] buffer=null) {
        using(var h=SHA256.Create())using(var f=File.OpenRead(path)){
            var b=buffer??new byte[1048576];int k;
            while((k=f.Read(b,0,b.Length))>0){token.ThrowIfCancellationRequested();h.TransformBlock(b,0,k,null,0);}
            h.TransformFinalBlock(b,0,0);return Blocks.Hex(h.Hash);
        }
    }
    string DirectoryFor(Entry e){
        if(e==fs.Root)return Folder;
        string path;
        if(!directories.TryGetValue(e,out path)){
            string parent=DirectoryFor(parents[e]);
            path=Guard.Unique(Guard.Output(Folder,parent,e.Name,keys[e]));
            Guard.CheckLinks(path);Directory.CreateDirectory(path);
            directories[e]=path;
        }
        return path;
    }
    public static string[] LoadJournal(string journal,string identity){
        using(var reader=File.OpenText(journal)){
            if(reader.ReadLine()!="DiskRescue-v1\t"+identity)throw new InvalidDataException("来源不匹配 / Source mismatch");
            var list=new List<string>();string line;
            while((line=reader.ReadLine())!=null){if(line.Length<64000)list.Add(line);}
            return list.ToArray();
        }
    }
    void Log(Entry e,string status,string target,string hash,string reason){
        string line=String.Join("\t",keys[e],status,e.Size.ToString(),hash,target,e.PathInSource.Replace('\t',' '),reason.Replace('\t',' '));
        report.WriteLine(line.Replace("\r"," ").Replace("\n"," "));
    }
    public void Run(IEnumerable<Entry> selection,string dest,string resume=null,bool integrated=false){
        var entries=selection.Where(e=>e!=fs.Root).Distinct().ToList();
        stats.Total=entries.Where(e=>!e.Directory).Sum(e=>e.Size);
        if(resume!=null)foreach(string line in LoadJournal(resume,fs.Identity)){
            var cols=line.Split('\t');
            if(cols.Length>=6&&(cols[1]=="OK"||cols[1]=="PRIOR")&&Regex.IsMatch(cols[4],@"^[a-zA-Z]:\\")&&cols[3].Length==64)
                saved[cols[0]]=Tuple.Create(cols[4],cols[3]);
        }
        string dir=Guard.Target(dest,src.Disk);
        if(!Guard.Room(dir,1048576,Reserve))throw new NoSpace();
        Folder=integrated?dir:Guard.Child(dir,"Rescue-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8));
        Directory.CreateDirectory(Folder);
        var logDir=integrated?Guard.Child(Folder,SmartJob.Records):Folder;
        Guard.CheckLinks(logDir);
        using(report=new StreamWriter(new FileStream(Path.Combine(logDir,"Recovery.tsv"),FileMode.CreateNew,FileAccess.Write,FileShare.Read),new UTF8Encoding(true))){
            report.AutoFlush=false;
            report.WriteLine("DiskRescue-v1\t"+fs.Identity);
            report.WriteLine("ID\tStatus\tBytes\tSHA256\tTarget\tOriginal\tDetails");
            foreach(var e in entries){
                Log(e,"PLAN","","","");
                Tuple<string,string> old;
                if(saved.TryGetValue(keys[e],out old))Log(e,"PRIOR",old.Item1,old.Item2,"Pending verification");
            }
            report.Flush();
            foreach(var e in entries){
                if((stats.Good+stats.Skipped)%32==0)report.Flush();
                cancel.ThrowIfCancellationRequested();stats.Current=e.PathInSource;
                if(e.Directory){
                    try{var d=DirectoryFor(e);Log(e,e.Suspect?"WARN":"DIR",d,"",e.Issue);if(e.Suspect)stats.Failed++;}
                    catch(IOException x){Log(e,"ERROR","","",x.Message);stats.Failed++;}
                    continue;
                }
                string path="";
                long before=stats.Done;
                try{
                    Tuple<string,string> prev;
                    if(saved.TryGetValue(keys[e],out prev)){
                        bool verified=false;
                        try{
                            Guard.Target(Path.GetDirectoryName(prev.Item1),src.Disk);Guard.CheckLinks(prev.Item1);
                            verified=File.Exists(prev.Item1)&&new FileInfo(prev.Item1).Length==e.Size&&Digest(prev.Item1,cancel)==prev.Item2;
                        }catch(Exception x)when(x is IOException||x is UnauthorizedAccessException||x is System.ComponentModel.Win32Exception||x is ArgumentException||x is NotSupportedException){}
                        if(verified){
                            path=prev.Item1;
                            if(integrated){
                                path=Guard.Unique(Guard.Output(Folder,DirectoryFor(parents[e]),e.Name,keys[e]));
                                CopyVerified(prev.Item1,path,prev.Item2,cancel,Reserve,verifyBuffer);
                            }
                            Copies[e]=path;stats.Skipped++;stats.Done+=e.Size;Log(e,"OK",path,prev.Item2,"Reverified");continue;
                        }
                    }
                    string parent=DirectoryFor(parents[e]);
                    path=Guard.Unique(Guard.Output(Folder,parent,e.Name,keys[e]));Guard.CheckLinks(parent);
                    Guard.CheckLinks(path);
                    if(!Guard.Room(dir,e.Size+65536,Reserve))throw new NoSpace();
                    string hash=Export(e,path+".partial");
                    string verify=Digest(path+".partial",cancel,verifyBuffer);
                    if(hash!=verify)throw new InvalidDataException("SHA256 mismatch");
                    File.Move(path+".partial",path);
                    if(e.Time!=default(DateTime))try{File.SetLastWriteTime(path,e.Time);}catch(Exception){}
                    Copies[e]=path;Completed.Add(path);stats.Good++;
                    checkedCopies[e]=Tuple.Create(File.GetLastWriteTimeUtc(path).Ticks,hash);
                    Log(e,"OK",path,hash,e.Issue+(e.Deleted?" Deleted candidate":""));
                }catch(Exception x)when(x is IOException||x is InvalidDataException||x is OperationCanceledException||x is UnauthorizedAccessException){
                    string part=path!=""&&File.Exists(path+".partial")?path+".partial":"";
                    bool wait=x is Gone||x is OperationCanceledException||x is NoSpace||(x.HResult&65535)==112;
                    Log(e,wait?"PAUSED":part==""?"ERROR":"PARTIAL",part,"",x.Message);
                    if(wait)throw;
                    Failures[e]=x.Message;stats.Failed++;stats.Done=before+e.Size;
                }
            }
        }
    }
    public static void CopyVerified(string input,string output,string hash,CancellationToken token,long reserve,byte[] buffer){
        Guard.CheckLinks(input);Guard.CheckLinks(output);Guard.CheckLinks(output+".partial");
        using(var srcFile=File.OpenRead(input)){
            if(!Guard.Room(output,srcFile.Length+65536,reserve))throw new NoSpace();
            using(var temp=new FileStream(output+".partial",FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                int n;
                while((n=srcFile.Read(buffer,0,buffer.Length))>0){
                    token.ThrowIfCancellationRequested();
                    temp.Write(buffer,0,n);
                }
                temp.Flush(true);
            }
        }
        if(Digest(output+".partial",token,buffer)!=hash)throw new InvalidDataException("SHA256 mismatch");
        File.Move(output+".partial",output);
    }
    IEnumerable<Tuple<long,int>> Runs(Entry e){
        long start=-1;int bytes=0;
        foreach(var c in fs.Chain(e)){
            long pos=fs.Offset(c);
            if(bytes>0&&(start+bytes!=pos||bytes+fs.Unit>4194304)){
                yield return Tuple.Create(start,bytes);bytes=0;
            }
            if(bytes==0)start=pos;
            bytes+=fs.Unit;
            if(bytes>=4194304){yield return Tuple.Create(start,bytes);bytes=0;}
        }
        if(bytes>0)yield return Tuple.Create(start,bytes);
    }
    public IEnumerable<byte[]> Data(Entry e){
        long todo=e.Size,valid=e.Valid;
        foreach(var run in Runs(e)){
            long start=run.Item1;
            int bytes=(int)Math.Min(run.Item2,todo);
            int step=4194304;
            for(int i=0;i<bytes;i+=step){
                cancel.ThrowIfCancellationRequested();
                int n=Math.Min(step,bytes-i),take=(int)Math.Min(n,valid);
                byte[] data;
                if(take>0){
                    try{data=src.Read(start+i,fs.Align(take));}
                    catch(BadRead){
                        cancel.ThrowIfCancellationRequested();
                        step=Math.Min(1048576,fs.Unit);
                        n=Math.Min(step,bytes-i);take=Math.Min(take,n);
                        data=src.Read(start+i,fs.Align(take));
                    }
                    if(data.Length!=n)Array.Resize(ref data,n);
                    if(take<n)Array.Clear(data,take,n-take);
                }else data=new byte[n];
                valid-=take;todo-=n;
                yield return data;
            }
        }
        if(todo!=0)throw new InvalidDataException("Short file");
    }
    string Export(Entry e,string partial){
        using(var file=new FileStream(partial,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072))
        using(var hash=SHA256.Create()){
            long check=0;
            foreach(var data in Data(e)){
                if(check<=0){
                    if(!Guard.Room(partial,e.Size-file.Position,Reserve))throw new NoSpace();
                    check=8388608;
                }
                file.Write(data,0,data.Length);check-=data.Length;
                hash.TransformBlock(data,0,data.Length,null,0);stats.Done+=data.Length;
            }
            file.Flush(true);hash.TransformFinalBlock(new byte[0],0,0);
            return Blocks.Hex(hash.Hash);
        }
    }
    public IEnumerable<Entry> ResumeSelection(string journal){
        var planned=new HashSet<string>(LoadJournal(journal,fs.Identity).Where(s=>s.Contains("\tPLAN\t")).Select(l=>l.Split('\t')[0]));
        var found=keys.Where(p=>planned.Contains(p.Value)).Select(p=>p.Key).ToList();
        if(planned.Count==0||found.Count!=planned.Count)throw new InvalidDataException("任务索引已变化 / Index changed");
        return found;
    }
    public void Sweep(long start,long length,string target=null){
        if(start<0||length<=0||length>src.Length||start>src.Length-length||start%src.Sector!=0||length%src.Sector!=0)
            throw new InvalidDataException("Invalid scan range");
        stats.Total=length;string path=null;
        var bins=stats.ReadMap=new int[128];
        Action<long,int,int> mark=(position,count,state)=>{
            int first=(int)((position-start)*(double)bins.Length/length);
            int last=(int)((position-start+count-1)*(double)bins.Length/length);
            for(int j=first;j<=last&&j<bins.Length;j++)bins[j]=Math.Max(state,bins[j]);
        };
        if(target!=null){
            var dir=Guard.Target(target,src.Disk);
            if(!Guard.Room(dir,length+1048576,Reserve))throw new NoSpace();
            Directory.CreateDirectory(dir);
            path=Guard.Unique(Guard.Child(dir,"USB-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".dd"));
        }
        using(var file=path==null?null:new FileStream(path+".partial",FileMode.CreateNew,FileAccess.Write))
        using(var errors=path==null?null:new StreamWriter(new FileStream(path+".map",FileMode.CreateNew,FileAccess.Write))){
            if(errors!=null){errors.AutoFlush=true;errors.WriteLine("StartByte\tLength\tReason");}
            int sequential=0;
            for(long off=start;off<start+length;){
                cancel.ThrowIfCancellationRequested();
                int n=(int)Math.Min(1048576,start+length-off);
                stats.Current="LBA "+off/src.Sector;
                if(file!=null && !Guard.Room(path,n,Reserve)) throw new NoSpace();
                byte[] data;
                try{data=src.Read(off,n);sequential=0;stats.Good++;mark(off,n,1);}
                catch(BadRead){
                    data=new byte[n];bool any=false;
                    for(int k=0;k<n;k+=65536){
                        cancel.ThrowIfCancellationRequested();
                        int size=Math.Min(65536,n-k);
                        try{Buffer.BlockCopy(src.Read(off+k,size),0,data,k,size);any=true;mark(off+k,size,1);}
                        catch(BadRead ex){
                            mark(off+k,size,2);
                            stats.Failed++;var line=(off+k)+"\t"+size+"\t"+ex.Message;
                            errors?.WriteLine(line);if(stats.Failed<=512)stats.Result+=line+"\r\n";
                        }
                    }
                    if(any)sequential=0;else if(++sequential>=4)throw new Gone("连续读错，已暂停 / Consecutive read failures");
                }
                file?.Write(data,0,n);off+=n;stats.Done+=n;
            }
            file?.Flush(true);
        }
        if(path!=null){
            if(stats.Failed==0)File.Move(path+".partial",path);
            stats.Result+="\r\n"+path+(stats.Failed>0?".partial":"");
        }
    }
}
