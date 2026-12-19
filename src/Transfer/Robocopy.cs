using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

sealed partial class TransferEngine {
    // A closed allowlist of literal filenames, never a tree mirror or a shell.
    static bool LiteralName(string name){
        return name.Length>0 && !name.StartsWith("-") && name.Trim()==name &&
            !name.EndsWith(".") && name.All(c=>char.IsLetterOrDigit(c)||" _-.()".Contains(c));
    }
    bool TryRobo(Mark[] files){
        string exe=Path.Combine(Environment.SystemDirectory,"robocopy.exe");
        if(!job.PreferRobo||!pinned||!directLock||Root(dest)!=system||files.Length!=queue.Count||
           files.Length<64||Status.Skipped!=0||Status.Failed!=0||!File.Exists(exe))return false;
        string folder=Path.GetDirectoryName(files[0].Source);
        if(!LiteralName(Path.GetFileName(folder))||folder.Length+stage.Length>1024||
           files.Any(m=>Path.GetDirectoryName(m.Source)!=folder||!LiteralName(Path.GetFileName(m.Source))||
                        Path.GetFileName(m.Dest)!=Path.GetFileName(m.Source)))return false;
        using(var pin=Native.PinDirectory(folder)){
            if(pin==null||Directory.EnumerateFileSystemEntries(stage).Any())return false;
            return CopyBatches(files,folder,exe);
        }
    }
    sealed class LockedBatch:IDisposable {
        public int End;
        public string Arguments;
        public IDisposable[] Handles;
        public void Dispose(){foreach(var h in Handles)h?.Dispose();}
    }
    LockedBatch Protect(Mark[] files,string folder,int first){
        var timer=Stopwatch.StartNew();
        int at=first;
        var args=new StringBuilder("\""+folder+"\" \""+stage+"\"");
        while(at<files.Length&&at-first<1024&&args.Length<24000)
            args.Append(" \"").Append(Path.GetFileName(files[at++].Source)).Append('"');
        args.Append(" /MT:8 /R:0 /W:0 /COPY:DAT /XJ /SL /XC /XN /XO /NFL /NDL /NJH /NJS /NP");
        var batch=new LockedBatch{End=at,Arguments=args.ToString(),Handles=new IDisposable[at-first]};
        try{
            // Blocking opens: avoid waiting for the shared pool to add workers.
            int cursor=first-1;
            int lanes=Math.Min(at-first,Math.Min(12,Math.Max(4,Environment.ProcessorCount)));
            if(job.WorkerLimit>0)lanes=Math.Min(lanes,job.WorkerLimit);
            var workers=new List<Task>(lanes);
            try{
                for(int lane=0;lane<lanes;lane++)workers.Add(Task.Factory.StartNew(()=>{
                    while(stop==null){
                        int i=Interlocked.Increment(ref cursor);
                        if(i>=at)return;
                        var m=files[i];
                        try{
                            long start=Stopwatch.GetTimestamp();
                            batch.Handles[i-first]=Native.ReadLocked(m.Source,m.Size,m.Modified,out long opened,true);
                            Interlocked.Add(ref Status.OpenTicks,Stopwatch.GetTimestamp()-start);
                            MeasureOpen(opened-start);
                        }
                        catch(IOException){}catch(UnauthorizedAccessException){}
                    }
                },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default));
            }finally{Task.WaitAll(workers.ToArray());}
            return batch;
        }catch{batch.Dispose();throw;}
        finally{Interlocked.Add(ref Status.LockMs,timer.ElapsedMilliseconds);}
    }
    int RunRobo(string exe,string arguments){
        var start=new ProcessStartInfo(exe,arguments){
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Environment.SystemDirectory
        };
        try{
            using(var child=Process.Start(start)){
                while(!child.WaitForExit(100)){
                    if(stop==null)continue;
                    try{child.Kill();}catch(InvalidOperationException){}
                    child.WaitForExit();break;
                }
                return child.ExitCode;
            }
        }catch(System.ComponentModel.Win32Exception e){throw new IOException(e.Message,e);}
    }
    bool CopyBatches(Mark[] files,string folder,string exe){
        Status.Current=T("Protecting sources","正在保护源文件");
        int at=0;
        try{
            while(at<files.Length&&stop==null){
                var wait=Stopwatch.StartNew();
                using(var batch=Protect(files,folder,at)){
                    Status.LockWaitMs+=wait.ElapsedMilliseconds;
                    if(stop!=null)break;
                    if(batch.Handles.Any(h=>h==null)){
                        if(at==0)return false;
                        Status.Note=T("Remaining files use DiskRescue.","剩余文件改用自主引擎。");
                        Status.Backend="Robocopy + DiskRescue";
                        batch.Dispose();
                        RunLanes(files.Skip(at).ToArray());
                        break;
                    }
                    Destination();Guard.CheckLinks(stage);Check();
                    Status.Backend="Robocopy";
                    Status.Current="Robocopy /MT:8";
                    Status.Note=T("Checking sizes before publication","提交前将核对大小");
                    int next=batch.End;
                    var timer=Stopwatch.StartNew();
                    int code=RunRobo(exe,batch.Arguments);
                    Status.RoboMs+=timer.ElapsedMilliseconds;
                    if(stop!=null||code!=1)
                        throw new IOException(T("Batch not published. Inspect ","此批次未提交，请检查 ")+stage+" (Robocopy "+code+")");
                    timer.Restart();
                    for(;at<next;at++){
                        var m=files[at];
                        m.Part=Path.Combine(stage,Path.GetFileName(m.Source));
                        ready.Add(new KeyValuePair<Mark,string>(m,DoneLine(m)));
                        Interlocked.Add(ref Status.InFlight,m.Size);
                        Interlocked.Add(ref Status.Traffic,m.Size);
                    }
                    Status.PrepareMs+=timer.ElapsedMilliseconds;
                }
            }
            return true;
        }finally{
            Status.Current="";
        }
    }
}
