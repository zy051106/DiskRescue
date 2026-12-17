using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Text;
using System.Threading;

static class TransferTests {
    static void Assert(bool ok,string what){
        if(!ok)throw new Exception("FAILED "+what);
        Console.WriteLine("PASS  "+what);
    }
    static string Hash(string path)=>RecoveryEngine.Digest(path,CancellationToken.None);
    static TransferProgress Run(TransferRequest r){
        var worker=new TransferEngine(r);
        worker.Run();
        return worker.Status;
    }
    static void Batch(string dir){
        using(var f=File.Create(Path.Combine(dir,"allocated.tmp"))){
            Native.Reserve(f,64L*1048576);
            Assert(f.Length==0,"optional preallocation never changes resume length");
        }
        var src=Directory.CreateDirectory(Path.Combine(dir,"batch")).FullName;
        var dst=Directory.CreateDirectory(Path.Combine(dir,"batch-out")).FullName;
        for(int i=0;i<160;i++)File.WriteAllText(Path.Combine(src,"文件-"+i+".txt"),new string('x',i)+i);
        var data=new byte[4*1048576];
        new Random(987).NextBytes(data);
        File.WriteAllBytes(Path.Combine(src,"medium.bin"),data);
        var req=new TransferRequest{Inputs=new[]{src,src,Path.Combine(src,"medium.bin")},Target=dst,WorkerLimit=4};
        var p=Run(req);
        Assert(p.Workers>=1&&p.Workers<=4,"worker cap cannot exceed requested limit");
        var items=File.ReadLines(Jobs.PathFor(req.Id)+".jsonl").Where(s=>s.Length>0).Select(Jobs.Parse<Mark>).ToArray();
        Assert(p.Phase=="Completed"&&p.Good==161&&p.Total==p.Bytes&&p.Bytes==p.Traffic&&
            items.Length==161&&items.All(m=>m.Status=="Done")&&items.Select(m=>m.Dest).Distinct().Count()==161,
            "mixed batch: exact progress and one readable log entry per unique source");
        Assert(items.All(m=>Hash(m.Source)==Hash(m.Dest)&&File.GetLastWriteTimeUtc(m.Source)==File.GetLastWriteTimeUtc(m.Dest))&&
            Directory.GetFiles(dst,"*.partial",SearchOption.AllDirectories).Length==0,
            "mixed batch: hashes, timestamps and clean publication");
        Assert(Run(req).Traffic==0,"mixed batch: restart skips all completed copies");
        var alt=Path.Combine(dst,"medium.bin");
        var second=new TransferRequest{Inputs=new[]{Path.Combine(src,"medium.bin")},Target=dst};
        var part=alt+"."+second.Id+".partial";
        File.WriteAllText(part,"unrelated");
        Assert(Run(second).Good==1&&File.ReadAllText(part)=="unrelated"&&Hash(alt)==Hash(second.Inputs[0]),
            "native fast path never replaces an existing partial");
        var big=Path.Combine(src,"blocks.bin");
        using(var f=File.Create(big))for(int i=0;i<16;i++)f.Write(data,0,data.Length);
        var bigJob=new TransferRequest{Inputs=new[]{big},Target=dst};
        var status=Run(bigJob);
        Assert(status.Good==1&&status.Bytes==64L*1048576&&Hash(big)==Hash(Path.Combine(dst,"blocks.bin"))&&
            File.ReadLines(Jobs.PathFor(bigJob.Id)+".jsonl").Count(s=>s.Contains("Checkpoint"))==4,
            "64 MiB copy: hash matches with four durable journal checkpoints");
    }
    static void FlatBatch(string dir){
        var src=Directory.CreateDirectory(Path.Combine(dir,"flat")).FullName;
        var dst=Directory.CreateDirectory(Path.Combine(dir,"flat-out")).FullName;
        var output=Path.Combine(dst,"flat");
        var files=Enumerable.Range(0,96).Select(i=>Path.Combine(src,(i%2==0?"长名字-测试-":"短")+i+".txt")).ToArray();
        foreach(var f in files)File.WriteAllText(f,Path.GetFileName(f));
        File.WriteAllBytes(files[0],new byte[0]);
        var larger=Path.Combine(src,"data.bin");
        File.WriteAllBytes(larger,new byte[2*1048576]);
        var originals=Directory.GetFiles(src).ToDictionary(f=>f,Hash);
        var direct=Directory.CreateDirectory(Path.Combine(dir,"direct-out")).FullName;
        var many=new TransferRequest{Inputs=files,Target=direct};
        var directResult=Run(many);
        Assert(directResult.Good==files.Length&&directResult.Phase=="Completed"&&
            Directory.GetFiles(direct).Length==files.Length&&files.All(f=>Hash(Path.Combine(direct,Path.GetFileName(f)))==originals[f]),
            "explicit multi-selection publishes every file without partials");
        var req=new TransferRequest{Inputs=new[]{src},Target=dst};
        using(var locked=File.Open(files[1],FileMode.Open,FileAccess.Read,FileShare.None)){
            var p=Run(req);
            Assert(p.Failed==1&&p.Good==96&&p.InFlight==0&&p.Phase=="Issues"&&
                !File.Exists(Path.Combine(output,Path.GetFileName(files[1])))&&Directory.GetFiles(output).Length==96,
                "flat batch isolates locked source and publishes only completed copies");
        }
        var retry=Run(req);
        Assert(retry.Good==97&&retry.Traffic==new FileInfo(files[1]).Length&&
            originals.All(pair=>Hash(pair.Key)==pair.Value&&Hash(Path.Combine(output,Path.GetFileName(pair.Key)))==pair.Value),
            "flat batch exact Unicode names and hashes; retry copies only the missing file");
        var second=Directory.CreateDirectory(Path.Combine(dir,"flat-pause")).FullName;
        req=new TransferRequest{Inputs=new[]{src},Target=second};
        var engine=new TransferEngine(req);
        using(var locked=File.Open(files[2],FileMode.Open,FileAccess.Read,FileShare.None)){
            var running=System.Threading.Tasks.Task.Run(()=>engine.Run());
            SpinWait.SpinUntil(()=>Interlocked.Read(ref engine.Status.Traffic)>0||running.IsCompleted,10000);
            engine.Command("pause");
            running.GetAwaiter().GetResult();
        }
        Assert(engine.Status.Phase=="Paused"&&engine.Status.InFlight==0&&
            Directory.GetFiles(Path.Combine(second,"flat")).Length==engine.Status.Good,
            "pause only credits published files");
        var resumed=Run(req);
        Assert(resumed.Good==97&&Directory.GetFiles(Path.Combine(second,"flat")).Length==97&&
            originals.All(pair=>Hash(Path.Combine(second,"flat",Path.GetFileName(pair.Key)))==pair.Value),
            "resume after batch pause has no duplicates or altered bytes");
        var race=Directory.CreateDirectory(Path.Combine(dir,"race")).FullName;
        var raceJob=new TransferRequest{Inputs=new[]{src},Target=race};
        var raceEngine=new TransferEngine(raceJob);
        var racePath=Path.Combine(race,"flat",Path.GetFileName(files[3]));
        using(var locked=File.Open(files[1],FileMode.Open,FileAccess.Read,FileShare.None)){
            var running=System.Threading.Tasks.Task.Run(()=>raceEngine.Run());
            SpinWait.SpinUntil(()=>Interlocked.Read(ref raceEngine.Status.Traffic)>0||running.IsCompleted,10000);
            Directory.CreateDirectory(Path.GetDirectoryName(racePath));
            using(var f=new StreamWriter(new FileStream(racePath,FileMode.CreateNew,FileAccess.Write)))f.Write("other application");
            running.GetAwaiter().GetResult();
        }
        Assert(File.ReadAllText(racePath)=="other application"&&Run(raceJob).Good==97&&
            Directory.GetFiles(Path.GetDirectoryName(racePath)).Length==98,
            "late destination collision is kept, including across a retry");
        var existing=Path.Combine(output,Path.GetFileName(files[3]));
        File.WriteAllText(existing,"original destination");
        Assert(Run(new TransferRequest{Inputs=new[]{src},Target=dst}).Good==97&&
            File.ReadAllText(existing)=="original destination"&&Directory.GetFiles(output).Length==194,
            "existing directory bypasses batch publication and keeps both sets");
    }
    static void LockTests(string dir){
        var inputs=Enumerable.Range(0,10000).Select(i=>@"C:\Synthetic\file"+i).ToArray();
        var selected=inputs.Take(10).ToList();
        Shell.AppendUnique(selected,inputs.Concat(inputs.Select(p=>p.ToUpperInvariant())));
        Assert(selected.SequenceEqual(inputs),"10k selection keeps order and ignores duplicates");
        CheckLocks(dir);
        LargeSelection(dir);
    }
    static void LargeSelection(string dir){
        var a=Directory.CreateDirectory(Path.Combine(dir,"many-in")).FullName;
        var b=Directory.CreateDirectory(Path.Combine(dir,"many-out")).FullName;
        var many=Enumerable.Range(0,320).Select(i=>Path.Combine(a,"item-"+i+".txt")).ToArray();
        foreach(var path in many)File.WriteAllText(path,path);
        var request=new TransferRequest{Inputs=many,Target=b};
        var result=Run(request);
        Assert(result.Good==320&&result.InFlight==0&&Directory.GetFiles(b).Length==320&&
            many.All(p=>File.ReadAllText(p)==p&&File.ReadAllText(Path.Combine(b,Path.GetFileName(p)))==p),
            "large selection preserves exact content across all 320 files");
        Assert(Run(request).Traffic==0&&Directory.GetFiles(b).Length==320,"large selection resumes without duplicates");
        var conflict=Run(new TransferRequest{Inputs=many,Target=b,WorkerLimit=4});
        Assert(conflict.Workers<=4&&conflict.Good==320&&Directory.GetFiles(b).Length==640&&
            many.All(p=>File.ReadAllText(Path.Combine(b,Path.GetFileName(p)))==p),"large selection respects cap and avoids overwrite");
    }
    static void CheckLocks(string dir){
        var folder=Directory.CreateDirectory(Path.Combine(dir,"locks")).FullName;
        var file=Path.Combine(folder,"sample.txt");
        File.WriteAllText(file,"a");
        var when=File.GetLastWriteTimeUtc(file).Ticks;
        bool denied=false;
        using(var h=Native.ReadLocked(file,1,when)){
            try{using(File.Open(file,FileMode.Open,FileAccess.Write,FileShare.ReadWrite)){}}
            catch(IOException){denied=true;}
        }
        Assert(denied&&File.ReadAllText(file)=="a","fast source handle prevents concurrent writers");
        using(var h=Native.ReadLocked(file,1,when,out _,true)){
            denied=false;
            try{using(File.Open(file,FileMode.Open,FileAccess.Write,FileShare.ReadWrite)){}}
            catch(IOException){denied=true;}
            Assert(denied,"metadata-only use of direct handle still excludes writers");
            bool blocked=false;
            try{File.Move(file,file+".moved");}catch(IOException){blocked=true;}catch(UnauthorizedAccessException){blocked=true;}
            Assert(blocked&&File.Exists(file),"direct handle prevents source rename");
            string target=Path.Combine(folder,"new.txt");
            Native.CopyNew(file,target);
            Assert(Hash(file)==Hash(target),"ordinary data copy under direct guard matches original");
        }
        denied=false;
        try{using(Native.ReadLocked(file,2,when,out _,true)){}}
        catch(IOException){denied=true;}
        Assert(denied,"direct guard rejects changed length");
        denied=false;
        try{using(Native.ReadLocked(file,1,when-1)){}}
        catch(IOException){denied=true;}
        Assert(denied,"fast copy refuses a source changed after scan");
        using(var pins=Native.PinDirectory(folder)){
            if(pins!=null){
                denied=false;
                try{Directory.Move(folder,Path.Combine(dir,"renamed"));}
                catch(IOException){denied=true;}
                catch(UnauthorizedAccessException){denied=true;}
                Assert(denied&&File.Exists(file),"pinned directory cannot be renamed during copy");
            }else Console.WriteLine("SKIP  directory pins unavailable; per-file link checks enabled");
        }
        var job=new TransferRequest{Inputs=new[]{file},Target=dir};
        Jobs.Save(job);
        File.WriteAllText(Jobs.PathFor(Guid.NewGuid().ToString("N")),"bad");
        Assert(Shell.ReadRecent().Single().Item1.Id==job.Id,"recent list ignores malformed history");
        var output=Path.Combine(dir,"sample.txt");
        File.Copy(file,output,false);
        var old=new Mark{Source=file,Dest=output,Size=1,Modified=when,Status="Done",Message="",Part=null};
        File.WriteAllText(Jobs.PathFor(job.Id)+".jsonl",Jobs.Json(old));
        var resume=Run(job);
        Assert(resume.Good==1&&resume.Traffic==0&&Hash(output)==Hash(file),"legacy full journal records still resume");
    }
    public static void All(string dir,MemoryDisk disk,ExFat fs){
        Jobs.Home=Path.Combine(dir,"jobs");
        LockTests(dir);
        FlatBatch(dir);
        Batch(dir);
        var source=Directory.CreateDirectory(Path.Combine(dir,"课程")).FullName;
        var dest=Directory.CreateDirectory(Path.Combine(dir,"out")).FullName;
        var nested=Directory.CreateDirectory(Path.Combine(source,"sub")).FullName;
        var first=Path.Combine(source,"notes.txt");
        File.WriteAllText(first,"Hello 你好");
        var zip=Path.Combine(nested,"a.bin");
        File.WriteAllBytes(zip,new byte[0]);
        var j=new TransferRequest{Inputs=new[]{source},Target=dest};
        var r=Run(j);
        var copy=Path.Combine(dest,"课程","notes.txt");
        Assert(r.Good==2&&Hash(first)==Hash(copy)&&File.Exists(Path.Combine(dest,"课程","sub","a.bin")),"recursive Unicode fast copy, zero byte and originals");
        Assert(Run(j).Good==2&&Directory.GetFiles(dest,"*",SearchOption.AllDirectories).Length==2,"resume completed files");
        var other=Directory.CreateDirectory(Path.Combine(dir,"newdest")).FullName;
        var remaining=new TransferRequest{Inputs=new[]{source},Target=other,PriorId=j.Id};
        Assert(Run(remaining).Good==2&&!Directory.GetFiles(other,"*",SearchOption.AllDirectories).Any(),"change destination retains verified completed copies");
        using(var locked=new FileStream(first,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            var blocked=new TransferRequest{Inputs=new[]{first,zip},Target=other};
            var s=Run(blocked);
            Assert(s.Failed==1&&s.Good==1,"locked file does not block queue");
        }
        var interrupted=new TransferRequest{Inputs=new[]{first},Target=other};
        var skipEngine=new TransferEngine(interrupted);
        using(var locked=new FileStream(first,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            var task=System.Threading.Tasks.Task.Run(()=>skipEngine.Run());
            SpinWait.SpinUntil(()=>skipEngine.Status.Current==first||task.IsCompleted,5000);
            skipEngine.Command("skip:"+first);task.GetAwaiter().GetResult();
            Assert(skipEngine.Status.Skipped==1,"skip while file is locked");
        }
        j.Id=Guid.NewGuid().ToString("N");j.Verify=true;
        Assert(Run(j).Good==2&&File.Exists(Path.Combine(dest,"课程","notes (2).txt"))&&Hash(copy)==Hash(first),"keep both verified copy");
        File.WriteAllText(Path.Combine(dest,"课程","notes (2).txt"),"different");
        Assert(Run(j).Good==2&&File.Exists(Path.Combine(dest,"课程","notes (3).txt")),"changed copy never overwritten");
        try{Run(new TransferRequest{Inputs=new[]{source},Target=nested});throw new Exception("nested");}
        catch(IOException){Assert(true,"recursive destination blocked");}
        j.Volumes[Path.GetPathRoot(dest)]="different";
        try{Run(j);throw new Exception("volume");}catch(IOException){Assert(true,"wrong volume blocked");}
        var large=Path.Combine(source,"large.bin");
        var bytes=new byte[18*1048576+781];new Random(321).NextBytes(bytes);
        File.WriteAllBytes(large,bytes);
        var outFile=Path.Combine(dest,"large.bin");
        var req=new TransferRequest{Inputs=new[]{large},Target=dest,Verify=true};
        var mark=new Mark{Source=large,Dest=outFile,Size=bytes.Length,Modified=File.GetLastWriteTimeUtc(large).Ticks,
            Part=outFile+"."+req.Id+".partial",Offset=16777216,Status="Checkpoint"};
        using(var p=File.Create(mark.Part))p.Write(bytes,0,16777216);
        File.WriteAllText(Jobs.PathFor(req.Id)+".jsonl",Jobs.Json(mark));
        var state=Run(req);
        Assert(state.Traffic==bytes.Length-16777216&&Hash(large)==Hash(outFile),"verified 16 MiB checkpoint resume");
        req.Id=Guid.NewGuid().ToString("N");
        mark.Dest=Path.Combine(dest,"other.bin");mark.Part=mark.Dest+"."+req.Id+".partial";
        File.WriteAllBytes(mark.Part,new byte[16777216]);
        File.WriteAllText(Jobs.PathFor(req.Id)+".jsonl",Jobs.Json(mark));
        var mismatch=Run(req);
        Assert(mismatch.Traffic==bytes.Length&&File.Exists(mark.Part)&&Hash(mark.Dest)==Hash(large),"invalid partial preserved and restarted");
        var cancel=new TransferEngine(req);cancel.Command("cancel");cancel.Run();
        Assert(cancel.Status.Phase=="Cancelled","cancellation stops task");
        var pause=new TransferEngine(req);pause.Command("pause");pause.Run();
        Assert(pause.Status.Phase=="Paused","pause retains task");
        disk.ReadCount=0;
        var engine=new RecoveryEngine(disk,fs,new Counters(),CancellationToken.None);
        var entry=new Entry{Size=65536,Valid=65536,Cluster=6,Contiguous=true};
        var read=engine.Data(entry).SelectMany(b=>b).ToArray();
        Assert(disk.ReadCount==1&&read.SequenceEqual(disk.data.Skip((int)fs.Offset(6)).Take(65536)),"coalesced recovery: 128 clusters, one read");
        disk.bad=fs.Offset(10);
        var chunks=engine.Data(entry).GetEnumerator();
        int valid=0;
        try{while(chunks.MoveNext())valid+=chunks.Current.Length;}catch(BadRead){}
        Assert(valid==2048,"failed merged read salvages prefix");
        disk.bad=-1;
        Jobs.Home=Path.Combine(dir,"empty");
        Assert(Shell.WaitMessage(9999)==""&&Shell.WaitMessage(10000).Contains("Waiting")&&Shell.WaitMessage(30000).Contains("cancel"),"stall notices at 10 and 30 seconds");
        var sameFolder=new TransferRequest{Inputs=new[]{source},Target=dir};
        try{Run(sameFolder);throw new Exception("self-copy");}catch(IOException){Assert(true,"copying folder over itself rejected");}
        var seeded=new TransferRequest{Inputs=new[]{first},Target=other,Verify=true};
        Run(seeded);
        var timestamp=File.GetLastWriteTimeUtc(first);
        var changed=File.ReadAllBytes(first);changed[0]^=1;
        File.WriteAllBytes(first,changed);File.SetLastWriteTimeUtc(first,timestamp);
        Assert(Run(seeded).Traffic==changed.Length,"verified resume detects changed content with identical size and timestamp");
        using(var form=new Shell()){
            bool render=Environment.GetEnvironmentVariable("DISKRESCUE_CAPTURE")=="1";
            if(render){
                form.ShowInTaskbar=false;form.Opacity=0;form.Show();
                var handle=form.Handle;
                foreach(bool page in new[]{false,true}){
                    form.Build(page);form.PerformLayout();
                    using(var bmp=new System.Drawing.Bitmap(form.ClientSize.Width,form.ClientSize.Height)){
                        form.Controls[0].DrawToBitmap(bmp,new System.Drawing.Rectangle(0,0,bmp.Width,bmp.Height));
                        bmp.Save(Path.Combine(Health.BaseDir,page?"transfer.png":"home.png"),System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
            }
            form.Build(true);form.Build(false);
            Assert(Preferences.English&&form.Controls.Count>0,"English home and transfer controls");
        }
        var child=new ProcessStartInfo(Path.Combine(Health.BaseDir,"DiskRescue.exe"),"--transfer-worker"){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
            StandardOutputEncoding=new UTF8Encoding(false)};
        child.EnvironmentVariables["DISKRESCUE_EPHEMERAL"]="1";
        using(var p=Process.Start(child)){
            var payload=Encoding.UTF8.GetBytes(Jobs.Json(new TransferRequest{Inputs=new[]{first},Target=dest})+"\n");
            p.StandardInput.BaseStream.Write(payload,0,payload.Length);p.StandardInput.BaseStream.Flush();
            var output=p.StandardOutput.ReadToEndAsync();
            if(!p.WaitForExit(30000)){p.Kill();throw new Exception("worker timeout");}
            var value=output.Result.Trim();
            if(p.ExitCode!=0)throw new Exception("worker exit "+p.ExitCode+" "+value);
            Assert(Jobs.Parse<TransferProgress>(value.Split('\n').Last()).Good==1,"standalone worker UTF-8 pipe and completion");
        }
    }
}
