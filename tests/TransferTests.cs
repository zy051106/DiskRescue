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
    public static void All(string dir,MemoryDisk disk,ExFat fs){
        Jobs.Home=Path.Combine(dir,"jobs");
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
