using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

static class TransferTests {
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,ExactSpelling=true)]
    static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFileW(string name,uint access,uint share,IntPtr sa,uint disposition,uint flags,IntPtr template);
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
    static void RoboTests(string dir){
        var src=Directory.CreateDirectory(Path.Combine(dir,"rc files")).FullName;
        var names=Enumerable.Range(0,520).Select(i=>"测试 item with a long filename across batch boundaries "+i+".txt").ToArray();
        foreach(var name in names)File.WriteAllText(Path.Combine(src,name),name);
        string Dest(string leaf)=>Directory.CreateDirectory(Path.Combine(dir,"out-"+leaf)).FullName;
        var request=new TransferRequest{Inputs=new[]{src},Target=Dest("batch"),PreferRobo=true};
        var p=Run(request);
        var output=Path.Combine(request.Target,"rc files");
        Assert(p.Phase=="Completed"&&p.Good==names.Length&&p.Bytes==p.Total&&p.InFlight==0&&
            names.All(n=>Hash(Path.Combine(src,n))==Hash(Path.Combine(output,n))),"optional backend exact Unicode copies and progress across batch boundary");
        if(p.Workers==8&&Path.GetPathRoot(dir)==Path.GetPathRoot(Environment.SystemDirectory)&&
            new DriveInfo(Path.GetPathRoot(dir)).DriveFormat=="NTFS"&&File.Exists(Path.Combine(Environment.SystemDirectory,"robocopy.exe")))
            Assert(p.Backend=="Robocopy"&&p.RoboMs>0,"actual system Robocopy used");
        if(p.Backend=="Robocopy")
            Assert(p.HandleTicks>0&&p.OpenTicks>=p.HandleTicks&&p.MaxOpenTicks>0,"guarded open time includes metadata without negative durations");
        var lockedTarget=Dest("writer");
        using(var writer=File.Open(Path.Combine(src,names[0]),FileMode.Open,FileAccess.Write,FileShare.ReadWrite)){
            var locked=Run(new TransferRequest{Inputs=new[]{src},Target=lockedTarget,PreferRobo=true});
            Assert(locked.Failed==1&&locked.Good==names.Length-1&&!File.Exists(Path.Combine(lockedTarget,"rc files",names[0])),
                "guarded copy rejects writer and continues remaining files");
        }
        using(var exclusive=File.Open(Path.Combine(src,names[1]),FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            Assert(exclusive.CanWrite,"source guards released after fallback");
        Assert(Run(request).Traffic==0,"guarded resume does not duplicate completed files");
        var selected=new TransferRequest{Inputs=new[]{Path.Combine(src,names[0])},Target=Dest("one"),PreferRobo=true};
        var one=Run(selected);
        Assert(one.Good==1&&one.Backend=="DiskRescue"&&Directory.GetFiles(selected.Target).Length==1,"selection fallback never copies siblings");
        var verified=Run(new TransferRequest{Inputs=selected.Inputs,Target=Dest("verified"),Verify=true,PreferRobo=true});
        Assert(verified.Good==1&&verified.Backend=="DiskRescue","SHA-256 keeps verified path");
        var conflict=Run(new TransferRequest{Inputs=new[]{src},Target=request.Target,PreferRobo=true});
        Assert(conflict.Backend=="DiskRescue"&&Directory.GetFiles(output).Length==2*names.Length,
            "existing destination bypasses Robocopy and keeps both sets");
        var blocked=new TransferEngine(new TransferRequest{Inputs=new[]{src},Target=Dest("cancel"),PreferRobo=true});
        blocked.Command("cancel");blocked.Run();
        Assert(blocked.Status.Phase=="Cancelled"&&blocked.Status.Good==0,"cancel before native dispatch");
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
#if TRANSFER_PREVIEW
        var priorRead=Environment.GetEnvironmentVariable("DISKRESCUE_CHECKPOINT_READ");
        try{
            Environment.SetEnvironmentVariable("DISKRESCUE_CHECKPOINT_READ","1");
            using(var f=File.Open(big,FileMode.Append))f.Write(data,0,317);
            var ahead=Directory.CreateDirectory(Path.Combine(dir,"read-ahead")).FullName;
            var request=new TransferRequest{Inputs=new[]{big},Target=ahead};
            var p2=Run(request);
            var marks=File.ReadLines(Jobs.PathFor(request.Id)+".jsonl").Where(s=>s.Length>0).Select(Jobs.Parse<Mark>).ToArray();
            Assert(p2.Good==1&&p2.CheckpointReads==4&&p2.Traffic==new FileInfo(big).Length&&
                p2.InFlight==0&&p2.Total==p2.Bytes&&Hash(big)==Hash(Path.Combine(ahead,"blocks.bin"))&&
                marks.Where(m=>m.Status=="Checkpoint").Select(m=>m.Offset).SequenceEqual(Enumerable.Range(1,4).Select(i=>i*16777216L)),
                "checkpoint read ahead: exact short tail, hashes, progress and offsets");
            Assert(Run(request).Traffic==0,"checkpoint read ahead restart skips verified length");
        }finally{Environment.SetEnvironmentVariable("DISKRESCUE_CHECKPOINT_READ",priorRead);}
        if(Native.SupportsChunk()){
            string oldRanges=Environment.GetEnvironmentVariable("DISKRESCUE_RANGES");
            string oldIntent=Environment.GetEnvironmentVariable("DISKRESCUE_RANGE_INTENT");
            try{
                Environment.SetEnvironmentVariable("DISKRESCUE_RANGES","1");
                var ranges=Directory.CreateDirectory(Path.Combine(dir,"ranges")).FullName;
                var reqRanges=new TransferRequest{Inputs=new[]{big},Target=ranges};
                var copied=Run(reqRanges);
                Assert(copied.RangeCopies==17&&copied.Good==1&&copied.InFlight==0&&
                    copied.Traffic==new FileInfo(big).Length&&Hash(big)==Hash(Path.Combine(ranges,"blocks.bin")),
                    "native ranges preserve short final block and hash");
                var pauseRoot=Directory.CreateDirectory(Path.Combine(dir,"ranges-pause")).FullName;
                Environment.SetEnvironmentVariable("DISKRESCUE_RANGE_INTENT","1");
                var paired=Directory.CreateDirectory(Path.Combine(dir,"ranges-intent")).FullName;
                var pairedJob=new TransferRequest{Inputs=new[]{big},Target=paired};
                var pairedResult=Run(pairedJob);
                Assert(pairedResult.RangeIntentPairs==1&&pairedResult.RangeCopies==17&&pairedResult.Good==1&&
                    pairedResult.InFlight==0&&Hash(big)==Hash(Path.Combine(paired,"blocks.bin"))&&
                    Run(pairedJob).Traffic==0,"native range intent preserves tail, hashes and restart");
                var interrupted=new TransferRequest{Inputs=new[]{big},Target=pauseRoot};
                var engineRanges=new TransferEngine(interrupted);
                engineRanges.CheckpointCompleted=n=>{if(n==16777216)engineRanges.Command("pause");};
                engineRanges.Run();
                string pathRanges=Path.Combine(pauseRoot,"blocks.bin");
                Assert(engineRanges.Status.Phase=="Paused"&&engineRanges.Status.InFlight==0&&
                    engineRanges.Status.RangeCopies==4&&!File.Exists(pathRanges)&&
                    new FileInfo(pathRanges+"."+interrupted.Id+".partial").Length==16777216,
                    "native ranges stop at journalled boundary without publication");
                var again=Run(interrupted);
                Assert(again.RangeCopies==0&&again.Good==1&&again.Traffic==new FileInfo(big).Length-16777216&&
                    Hash(big)==Hash(pathRanges),"native ranges resume via checked prefix");
            }finally{
                Environment.SetEnvironmentVariable("DISKRESCUE_RANGE_INTENT",oldIntent);
                Environment.SetEnvironmentVariable("DISKRESCUE_RANGES",oldRanges);
            }
        }
        var priorQueue=Environment.GetEnvironmentVariable("DISKRESCUE_QUEUE_WRITES");
        var priorDirect=Environment.GetEnvironmentVariable("DISKRESCUE_DIRECT_WRITES");
        var priorThread=Environment.GetEnvironmentVariable("DISKRESCUE_SUBMIT_THREAD");
        Assert(TransferEngine.AutoSubmit(1L<<30,1,0)&&!TransferEngine.AutoSubmit((1L<<30)-1,1,0)&&
            !TransferEngine.AutoSubmit(1L<<30,2,0)&&!TransferEngine.AutoSubmit(1L<<30,1,4),
            "submission worker automatic size, count and manual cap boundary");
        try{
            Environment.SetEnvironmentVariable("DISKRESCUE_SUBMIT_THREAD","1");
            Environment.SetEnvironmentVariable("DISKRESCUE_QUEUE_WRITES","1");
            Environment.SetEnvironmentVariable("DISKRESCUE_DIRECT_WRITES","1");
            var queued=Directory.CreateDirectory(Path.Combine(dir,"queued-output")).FullName;
            var request=new TransferRequest{Inputs=new[]{big},Target=queued};
            using(var f=File.Open(big,FileMode.Open,FileAccess.Write)){
                for(int i=0;i<16;i++){f.Position=i*4194304L;f.WriteByte((byte)i);}
            }
            var p3=Run(request);
            var marks=File.ReadLines(Jobs.PathFor(request.Id)+".jsonl").Where(s=>s.Length>0).Select(Jobs.Parse<Mark>).ToArray();
            Assert(p3.Good==1&&p3.QueuedWrites==17&&p3.DirectWrites==0&&p3.InFlight==0&&p3.Bytes==p3.Total&&p3.Traffic==p3.Total&&
                Hash(big)==Hash(Path.Combine(queued,"blocks.bin"))&&
                marks.Where(m=>m.Status=="Checkpoint").Select(m=>m.Offset).SequenceEqual(Enumerable.Range(1,4).Select(i=>i*16777216L)),
                "queued writes preserve ordered blocks, short tail, checkpoints and hashes");
            Assert(Run(request).Traffic==0,"queued writes restart without recopy");
            Assert(p3.WorkerSubmissions==17,"submission worker accounts for every buffered block");
            var pauseRoot=Directory.CreateDirectory(Path.Combine(dir,"queue-pause")).FullName;
            var pauseJob=new TransferRequest{Inputs=new[]{big},Target=pauseRoot};
            var pauseEngine=new TransferEngine(pauseJob);
            pauseEngine.CheckpointCompleted=offset=>{if(offset==16777216)pauseEngine.Command("pause");};
            pauseEngine.Run();
            var finalPath=Path.Combine(pauseRoot,"blocks.bin");
            var partialPath=finalPath+"."+pauseJob.Id+".partial";
            Assert(pauseEngine.Status.Phase=="Paused"&&pauseEngine.Status.InFlight==0&&
                pauseEngine.Status.Good==0&&!File.Exists(finalPath)&&new FileInfo(partialPath).Length==16777216,
                "queued pause retains only completed prefix and no final output");
            var restarted=Run(pauseJob);
            Assert(restarted.Good==1&&restarted.Traffic==new FileInfo(big).Length-16777216&&
                !File.Exists(partialPath)&&Hash(finalPath)==Hash(big),
                "queued pause restart verifies prefix and copies only remaining bytes");
            var faultPath=Path.Combine(queued,"fault.tmp");
            using(var handle=Native.NewQueuedOutput(faultPath,0))
            using(var slot=new Native.WriteSlot(handle,data))
            using(var writer=new TransferEngine.Submitter(new TransferProgress())){
                writer.Post(slot,0,0);
                bool detected=false;
                try{writer.Wait();}catch(InvalidOperationException){detected=true;}
                Assert(detected,"submission worker propagates failure before checkpoint");
            }
            var drainPath=Path.Combine(queued,"drain.tmp");
            using(var handle=Native.NewQueuedOutput(drainPath,0))
            using(var slot=new Native.WriteSlot(handle,data))
            using(var writer=new TransferEngine.Submitter(new TransferProgress()))
                writer.Post(slot,0,317);
            Assert(File.ReadAllBytes(drainPath).SequenceEqual(data.Take(317)),
                "submission worker joins before partial buffer release");
            string probe=Path.Combine(queued,"unique.tmp");
            using(var handle=Native.NewQueuedOutput(probe,0))
            using(var slot=new Native.WriteSlot(handle,data)){
                slot.Submit(0,317);
                bool rejected=false;
                try{slot.Submit(317,10);}catch(InvalidOperationException){rejected=true;}
                Assert(rejected,"queued writes block premature buffer reuse");
            }
            bool refused=false;
            try{using(Native.NewQueuedOutput(probe,0)){} }catch(IOException){refused=true;}
            Assert(refused&&File.ReadAllBytes(probe).SequenceEqual(data.Take(317)),
                "queued writes drain at disposal and refuse existing partial");
            using(var f=File.Open(big,FileMode.Append))f.Write(data,0,4096-317);
            var aligned=Directory.CreateDirectory(Path.Combine(dir,"direct-output")).FullName;
            var directResult=Run(new TransferRequest{Inputs=new[]{big},Target=aligned});
            Assert(directResult.DirectWrites==17&&directResult.Good==1&&Hash(big)==Hash(Path.Combine(aligned,"blocks.bin")),
                "queued writes preserve distinct blocks and 4096 byte direct tail");
        }finally{
            Environment.SetEnvironmentVariable("DISKRESCUE_QUEUE_WRITES",priorQueue);
            Environment.SetEnvironmentVariable("DISKRESCUE_SUBMIT_THREAD",priorThread);
            Environment.SetEnvironmentVariable("DISKRESCUE_DIRECT_WRITES",priorDirect);
        }
#endif
    }
#if TRANSFER_PREVIEW
    static void TreeBatch(string dir){
        var plan=new[]{"A/1","A/2","A/3","a/1","中文/1","中文/2"}
            .Select(name=>new Mark{Dest=Path.Combine(dir,name)}).ToArray();
        var originalOrder=plan.ToArray();
        Assert(TransferEngine.SpreadFolders(plan)==6&&
            plan.SequenceEqual(new[]{0,3,4,1,5,2}.Select(i=>originalOrder[i])),
            "folder spread drains uneven case-sensitive buckets once in stable order");
        var flat=originalOrder.Take(3).ToArray();
        Assert(TransferEngine.SpreadFolders(flat)==0&&flat.SequenceEqual(originalOrder.Take(3)),
            "folder spread leaves single directory order intact");
        string src=Directory.CreateDirectory(Path.Combine(dir,"tree-in")).FullName;
        string dst=Directory.CreateDirectory(Path.Combine(dir,"tree-out")).FullName;
        string final=Path.Combine(dst,"tree-in");
        var files=new Dictionary<string,string>();
        foreach(var branch in new[]{"a","中文","a/deep"}){
            Directory.CreateDirectory(Path.Combine(src,branch));
            for(int i=0;i<90;i++){
                string relative=Path.Combine(branch,i+".txt");
                File.WriteAllText(Path.Combine(src,relative),relative);
                files[relative]=Hash(Path.Combine(src,relative));
            }
        }
        Directory.CreateDirectory(Path.Combine(src,"empty","child"));
        var request=new TransferRequest{Inputs=new[]{src},Target=dst};
        var p=Run(request);
        if(Native.SupportsChunk())
            Assert(p.IntentCopies==270&&p.RelativeOpens==270&&p.InitialLanes==8&&p.Interleaved==270,
                "tree intent uses exact pinned parents for repeated names");
        Assert(p.Good==270&&p.FolderCommits==1&&p.BatchValidated==270&&p.InFlight==0&&
            Directory.Exists(Path.Combine(final,"empty","child"))&&files.All(pair=>
                Hash(Path.Combine(final,pair.Key))==pair.Value&&Hash(Path.Combine(src,pair.Key))==pair.Value),
            "tree batch preserves nested names, empty folders and hashes");
        Assert(Run(request).Traffic==0,"tree batch restart skips all published descendants");
        string previousMerge=Environment.GetEnvironmentVariable("DISKRESCUE_NESTED_MERGE");
        try{
            Environment.SetEnvironmentVariable("DISKRESCUE_NESTED_MERGE","1");
            string occupied=Path.Combine(final,"a","deep","3 (2).txt");
            File.WriteAllText(occupied,"keep");
            string occupiedDir=Path.Combine(final,"中文","4 (2).txt");
            Directory.CreateDirectory(occupiedDir);
            var mergeJob=new TransferRequest{Inputs=new[]{src},Target=dst};
            var merged=Run(mergeJob);
            if(Native.SupportsChunk())
                Assert(merged.IntentCopies==270&&merged.RelativeOpens==270&&merged.InitialLanes==8&&merged.Interleaved==270,
                    "guarded merge checks all files under repeated leaf names");
            Assert(merged.IndexedFolders==4&&merged.Good==files.Count&&merged.Failed==0&&merged.FolderCommits==0&&
                File.ReadAllText(occupied)=="keep"&&Directory.Exists(occupiedDir)&&files.All(pair=>{
                    string old=Path.GetFullPath(Path.Combine(final,pair.Key));
                    string stem=Path.Combine(Path.GetDirectoryName(old),Path.GetFileNameWithoutExtension(old));
                    string number=stem+" (2).txt";
                    return Hash(old)==pair.Value&&Hash(number==occupied||number==occupiedDir?stem+" (3).txt":number)==pair.Value;
                }),"nested merge preserves numbered files, folders and all hashes");
            Assert(Run(mergeJob).Traffic==0&&Directory.GetFiles(final,"*",SearchOption.AllDirectories).Length==541,
                "nested merge restarts with actual published names");
        }finally{Environment.SetEnvironmentVariable("DISKRESCUE_NESTED_MERGE",previousMerge);}
        if(Native.SupportsChunk()){
            var retryRoot=Directory.CreateDirectory(Path.Combine(dir,"tree-merge-retry")).FullName;
            var existing=Directory.CreateDirectory(Path.Combine(retryRoot,"tree-in","中文")).FullName;
            string keep=Path.Combine(existing,"1.txt");
            File.WriteAllText(keep,"keep");
            var mergeRetry=new TransferRequest{Inputs=new[]{src},Target=retryRoot};
            var blocked=Path.Combine(src,"中文","1.txt");
            using(var held=File.Open(blocked,FileMode.Open,FileAccess.Read,FileShare.None)){
                var pass=Run(mergeRetry);
                Assert(pass.Good==269&&pass.Failed==1&&pass.IntentCopies==269&&File.ReadAllText(keep)=="keep"&&
                    !File.Exists(Path.Combine(existing,"1 (2).txt")),"guarded merge isolates locked source without replacing original");
            }
            var retry=Run(mergeRetry);
            Assert(retry.Good==270&&retry.Traffic==new FileInfo(blocked).Length&&retry.IntentCopies==0&&
                Hash(blocked)==Hash(Path.Combine(existing,"1 (2).txt"))&&File.ReadAllText(keep)=="keep"&&
                Run(mergeRetry).Traffic==0,"guarded merge retries missing file only and remembers numbered name");
        }
        string priorOrder=Environment.GetEnvironmentVariable("DISKRESCUE_SOURCE_ORDER");
        try{
            foreach(string order in new[]{"1","-1"}){
                Environment.SetEnvironmentVariable("DISKRESCUE_SOURCE_ORDER",order);
                string ordered=Directory.CreateDirectory(Path.Combine(dir,"tree-order-"+order)).FullName;
                var job=new TransferRequest{Inputs=new[]{src},Target=ordered};
                var result=Run(job);
                Assert(result.OrderedFiles==files.Count&&result.Good==files.Count&&
                    files.All(pair=>Hash(Path.Combine(ordered,"tree-in",pair.Key))==pair.Value)&&Run(job).Traffic==0,
                    "ordered tree keeps exact destinations, hashes and restart "+order);
            }
        }finally{Environment.SetEnvironmentVariable("DISKRESCUE_SOURCE_ORDER",priorOrder);}
        string late=Directory.CreateDirectory(Path.Combine(dir,"tree-late")).FullName;
        var engine=new TransferEngine(new TransferRequest{Inputs=new[]{src},Target=late});
        string leaf=Path.Combine(late,"tree-in","a","deep");
        using(var locked=File.Open(Path.Combine(src,"a","1.txt"),FileMode.Open,FileAccess.Read,FileShare.None)){
            var run=System.Threading.Tasks.Task.Run(()=>engine.Run());
            SpinWait.SpinUntil(()=>Interlocked.Read(ref engine.Status.Traffic)>0||run.IsCompleted,10000);
            Directory.CreateDirectory(leaf);
            using(var f=new StreamWriter(new FileStream(Path.Combine(leaf,"3.txt"),FileMode.CreateNew)))f.Write("keep");
            run.GetAwaiter().GetResult();
        }
        Assert(engine.Status.FolderCommits==0&&engine.Status.Good==269&&engine.Status.Failed==1&&
            File.ReadAllText(Path.Combine(leaf,"3.txt"))=="keep"&&
            Hash(Path.Combine(leaf,"3 (2).txt"))==files[Path.Combine("a/deep","3.txt")],
            "tree batch late collision preserves unrelated data and publishes successes");
        string mixed=Directory.CreateDirectory(Path.Combine(dir,"tree-mixed")).FullName;
        string big=Path.Combine(src,"a","deep","large.bin");
        string mid=Path.Combine(src,"中文","medium.bin");
        var payload=new byte[1048576];
        var random=new Random(113);
        using(var stream=File.Create(big)){
            for(int i=0;i<19;i++){
                random.NextBytes(payload);
                stream.Write(payload,0,payload.Length);
            }
            stream.WriteByte(42);
        }
        File.WriteAllBytes(mid,payload);
        var mixedJob=new TransferRequest{Inputs=new[]{src},Target=mixed};
        var work=new TransferEngine(mixedJob);
        work.CheckpointCompleted=offset=>{if(offset==16777216)work.Command("pause");};
        var priorMixedTree=Environment.GetEnvironmentVariable("DISKRESCUE_MIX_TREE");
        try{
            Environment.SetEnvironmentVariable("DISKRESCUE_MIX_TREE",Native.SupportsChunk()?null:"1");
            work.Run();
        }finally{Environment.SetEnvironmentVariable("DISKRESCUE_MIX_TREE",priorMixedTree);}
        string published=Path.Combine(mixed,"tree-in");
        if(Native.SupportsChunk())
            Assert(work.Status.IntentCopies==271&&work.Status.RelativeOpens==271&&work.Status.Interleaved==0,
                "tree intent auto stages small and medium but excludes large checkpoint stream");
        string largeOutput=Path.Combine(published,"a","deep","large.bin");
        Assert(work.Status.Phase=="Paused"&&work.Status.Good==271&&work.Status.FolderCommits==1&&
            work.Status.BatchValidated==271&&work.Status.InFlight==0&&!File.Exists(largeOutput)&&
            new FileInfo(largeOutput+"."+mixedJob.Id+".partial").Length==16777216&&
            Hash(mid)==Hash(Path.Combine(published,"中文","medium.bin")),
            "mixed tree batch publishes small and medium before large checkpoint");
        var resume=Run(mixedJob);
        Assert(resume.Good==272&&resume.Traffic==3145729&&resume.Failed==0&&Hash(big)==Hash(largeOutput)&&
            files.All(pair=>Hash(Path.Combine(published,pair.Key))==pair.Value)&&
            Directory.GetFiles(published,"*",SearchOption.AllDirectories).Length==272,
            "mixed tree batch resume only copies tail with original paths and hashes");
    }
#endif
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
#if TRANSFER_PREVIEW
        if(Native.SupportsChunk()){
            var flags=new[]{"DISKRESCUE_CHUNK","DISKRESCUE_BUFFERED_CHUNK","DISKRESCUE_SINGLE_OPEN","DISKRESCUE_RELATIVE"};
            var priorFlags=flags.ToDictionary(name=>name,name=>Environment.GetEnvironmentVariable(name));
            try{
                foreach(var flag in flags)Environment.SetEnvironmentVariable(flag,"1");
                string root=Directory.CreateDirectory(Path.Combine(dir,"chunk-locked")).FullName;
                var chunkJob=new TransferRequest{Inputs=new[]{src},Target=root};
                using(var held=File.Open(files[1],FileMode.Open,FileAccess.Read,FileShare.None)){
                    var resultChunk=Run(chunkJob);
                    Assert(resultChunk.Failed==1&&resultChunk.Good==96&&resultChunk.ChunkCopies==94&&
                        resultChunk.RelativeOpens==95&&!File.Exists(Path.Combine(root,"flat",Path.GetFileName(files[1]))),
                        "buffered chunks respect exclusive source lock");
                }
                var again=Run(chunkJob);
                Assert(again.Good==97&&again.Traffic==new FileInfo(files[1]).Length&&originals.All(pair=>
                    Hash(pair.Key)==pair.Value&&Hash(Path.Combine(root,"flat",Path.GetFileName(pair.Key)))==pair.Value),
                    "buffered chunks preserve Unicode hashes and retry only missing file");
            }finally{foreach(var pair in priorFlags)Environment.SetEnvironmentVariable(pair.Key,pair.Value);}
        }
#endif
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
            engine.FirstCopied=()=>engine.Command("pause");
            engine.Run();
            Assert(engine.FirstCopied==null,"pause triggered after first copy");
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
            raceEngine.BeforeFirstCopy=()=>{
                Directory.CreateDirectory(Path.GetDirectoryName(racePath));
                using(var f=new StreamWriter(new FileStream(racePath,FileMode.CreateNew,FileAccess.Write)))f.Write("other application");
            };
            raceEngine.Run();
        }
        Assert(File.ReadAllText(racePath)=="other application"&&Run(raceJob).Good==97&&
            Directory.GetFiles(Path.GetDirectoryName(racePath)).Length==98,
            "late destination collision is kept, including across a retry");
        var existing=Path.Combine(output,Path.GetFileName(files[3]));
        File.WriteAllText(existing,"original destination");
        Assert(Run(new TransferRequest{Inputs=new[]{src},Target=dst}).Good==97&&
            File.ReadAllText(existing)=="original destination"&&Directory.GetFiles(output).Length==194,
            "existing directory bypasses batch publication and keeps both sets");
        var small=Directory.CreateDirectory(Path.Combine(dir,"merge-small")).FullName;
        for(int i=0;i<256;i++)File.WriteAllText(Path.Combine(small,i+".txt"),i.ToString());
        var folder=Path.Combine(dst,"merge-small");
        Directory.CreateDirectory(Path.Combine(folder,"1.txt"));
        File.WriteAllText(Path.Combine(folder,"0.txt"),"original");
        File.WriteAllText(Path.Combine(folder,"0 (2).txt"),"reserved");
        var merge=new TransferRequest{Inputs=new[]{small},Target=dst};
        var result=Run(merge);
        Assert(result.Good==256&&result.FolderCommits==0&&
            File.ReadAllText(Path.Combine(folder,"0.txt"))=="original"&&
            File.ReadAllText(Path.Combine(folder,"0 (2).txt"))=="reserved"&&
            Directory.Exists(Path.Combine(folder,"1.txt"))&&Enumerable.Range(0,256).All(i=>
                Hash(Path.Combine(small,i+".txt"))==Hash(Path.Combine(folder,
                    i==0?"0 (3).txt":i==1?"1 (2).txt":i+".txt"))),"flat merge preserves files and directories and all hashes");
        Assert(Run(merge).Traffic==0&&Directory.GetFiles(folder).Length==258,"flat merge retry does not duplicate numbered copies");
        var fresh=Directory.CreateDirectory(Path.Combine(dir,"commit-small")).FullName;
        var batch=Run(new TransferRequest{Inputs=new[]{small},Target=fresh});
        Assert(batch.Good==256&&batch.BatchValidated==256&&batch.FolderCommits==1,
            "flat folder validates all entries before one directory commit; good="+batch.Good+
            " validated="+batch.BatchValidated+" commits="+batch.FolderCommits+" workers="+batch.Workers+" phase="+batch.Phase);
#if TRANSFER_PREVIEW
        if(Native.SupportsChunk()){
            Assert(batch.ChunkCopies==256&&batch.RelativeOpens==256&&result.ChunkCopies==0&&
                Directory.GetFiles(small).All(p=>Hash(p)==Hash(Path.Combine(fresh,"merge-small",Path.GetFileName(p)))),
                "automatic buffered chunks preserve hashes and exclude existing folders");
            var beforeWindows=Environment.GetEnvironmentVariable("DISKRESCUE_WINDOWS_TARGET");
            Assert(!TransferEngine.PreferWindowsTarget(1279,null)&&TransferEngine.PreferWindowsTarget(1280,null)&&
                TransferEngine.PreferWindowsTarget(8192,null)&&TransferEngine.PreferWindowsTarget(256,"1")&&
                !TransferEngine.PreferWindowsTarget(10000,"0"),"Windows target threshold and explicit opt-out");
            Assert(TransferEngine.WindowsLanes(14,null)==8&&TransferEngine.WindowsLanes(14,"0")==8&&
                TransferEngine.WindowsLanes(4,null)==4&&TransferEngine.WindowsLanes(14,"14")==14,
                "Windows target bounds contention and keeps explicit test lanes");
            try{
                Environment.SetEnvironmentVariable("DISKRESCUE_WINDOWS_TARGET","1");
                var winRoot=Directory.CreateDirectory(Path.Combine(dir,"win-target")).FullName;
                var winJob=new TransferRequest{Inputs=new[]{small},Target=winRoot};
                string blockedPath=Path.Combine(small,"5.txt");
                using(var held=File.Open(blockedPath,FileMode.Open,FileAccess.Read,FileShare.None)){
                    var pass=Run(winJob);
                    Assert(pass.InitialLanes==8&&pass.Good==255&&pass.IntentCopies==255&&pass.Failed==1&&pass.ChunkCopies==0&&
                        !File.Exists(Path.Combine(winRoot,"merge-small","5.txt")),"Windows target refuses locked source");
                }
                var restored=Run(winJob);
                Assert(restored.Good==256&&restored.Traffic==new FileInfo(blockedPath).Length&&
                    Directory.GetFiles(small).All(p=>Hash(p)==Hash(Path.Combine(winRoot,"merge-small",Path.GetFileName(p)))),
                    "Windows target retry preserves hashes and skips completed files");
            }finally{Environment.SetEnvironmentVariable("DISKRESCUE_WINDOWS_TARGET",beforeWindows);}
            var oldSelection=Environment.GetEnvironmentVariable("DISKRESCUE_SELECTION_INTENT");
            try{
                Environment.SetEnvironmentVariable("DISKRESCUE_SELECTION_INTENT",null);
                string selectionRoot=Directory.CreateDirectory(Path.Combine(dir,"selected-guard")).FullName;
                var names=Directory.GetFiles(small);
                File.WriteAllText(Path.Combine(selectionRoot,"1.txt"),"keep");
                var pick=new TransferRequest{Inputs=names,Target=selectionRoot};
                var picked=Run(pick);
                Assert(picked.InitialLanes==8&&picked.Good==256&&picked.IntentCopies==256&&picked.RelativeOpens==256&&
                    File.ReadAllText(Path.Combine(selectionRoot,"1.txt"))=="keep"&&
                    names.All(p=>Hash(p)==Hash(Path.Combine(selectionRoot,Path.GetFileName(p)=="1.txt"?"1 (2).txt":Path.GetFileName(p)))),
                    "selection intent handles collisions and matches every hash");
                Assert(Run(pick).Traffic==0&&Directory.GetFiles(selectionRoot).Length==257,
                    "selection intent keeps published names on restart");
                var priorCommit=Environment.GetEnvironmentVariable("DISKRESCUE_HANDLE_COMMIT");
                try{
                    Environment.SetEnvironmentVariable("DISKRESCUE_HANDLE_COMMIT","1");
                    var target=Directory.CreateDirectory(Path.Combine(dir,"selected-publish")).FullName;
                    File.WriteAllText(Path.Combine(target,"1.txt"),"original");
                    var publishJob=new TransferRequest{Inputs=names,Target=target};
                    var pass=Run(publishJob);
                    Assert(pass.Good==256&&pass.HandleCommits==256&&pass.ChunkCopies==256&&
                        File.ReadAllText(Path.Combine(target,"1.txt"))=="original"&&
                        names.All(p=>Hash(p)==Hash(Path.Combine(target,Path.GetFileName(p)=="1.txt"?"1 (2).txt":Path.GetFileName(p)))),
                        "selection intent handle publication preserves names and content");
                }finally{Environment.SetEnvironmentVariable("DISKRESCUE_HANDLE_COMMIT",priorCommit);}
            }finally{Environment.SetEnvironmentVariable("DISKRESCUE_SELECTION_INTENT",oldSelection);}
        }
        var previous=Environment.GetEnvironmentVariable("DISKRESCUE_MIX_LANES");
        try{
            Environment.SetEnvironmentVariable("DISKRESCUE_MIX_LANES","1");
            var random=new Random(64);
            var payload=new byte[1048577];
            for(int i=0;i<4;i++){
                random.NextBytes(payload);
                File.WriteAllBytes(Path.Combine(small,i+".bin"),payload);
            }
            var mixRoot=Directory.CreateDirectory(Path.Combine(dir,"mixed-priority")).FullName;
            var mixRequest=new TransferRequest{Inputs=new[]{small},Target=mixRoot};
            var mixed=Run(mixRequest);
            var actual=Path.Combine(mixRoot,"merge-small");
            Assert(mixed.MixedLanes==14&&mixed.BatchValidated==260&&mixed.FolderCommits==1&&
                mixed.Good==260&&mixed.Bytes==mixed.Total&&mixed.InFlight==0&&Directory.GetFiles(actual).Length==260&&
                Directory.GetFiles(small).All(p=>Hash(p)==Hash(Path.Combine(actual,Path.GetFileName(p)))),
                "mixed queues publish once with all hashes and exact accounting");
            Assert(Run(mixRequest).Traffic==0,"mixed queues restart without recopy");
            var capped=Run(new TransferRequest{Inputs=new[]{small},Target=Directory.CreateDirectory(Path.Combine(dir,"mix-cap")).FullName,WorkerLimit=4});
            Assert(capped.MixedLanes==0&&capped.Workers<=4&&capped.Good==260,"mixed queues respect explicit cap");
        }finally{Environment.SetEnvironmentVariable("DISKRESCUE_MIX_LANES",previous);}
        if(Native.SupportsChunk()){
            var rootMix=Directory.CreateDirectory(Path.Combine(dir,"intent-mix")).FullName;
            var inputMix=new TransferRequest{Inputs=new[]{small},Target=rootMix};
            var outMix=Path.Combine(rootMix,"merge-small");
            string busy=Path.Combine(small,"2.bin");
            using(var exclusive=File.Open(busy,FileMode.Open,FileAccess.Read,FileShare.None)){
                var pass=Run(inputMix);
                Assert(pass.Good==259&&pass.Failed==1&&pass.IntentCopies==259&&pass.RelativeOpens==259&&
                    !File.Exists(Path.Combine(outMix,"2.bin")),"mixed intent isolates locked medium file");
            }
            var retryMix=Run(inputMix);
            Assert(retryMix.Good==260&&retryMix.Traffic==new FileInfo(busy).Length&&
                Directory.GetFiles(small).All(p=>Hash(p)==Hash(Path.Combine(outMix,Path.GetFileName(p)))),
                "mixed intent retry copies only missing content and matches hashes");
        }
        string previousOpeners=Environment.GetEnvironmentVariable("DISKRESCUE_LOCAL_OPENERS");
        if(Native.SupportsChunk()){
            string priorOverlap=Environment.GetEnvironmentVariable("DISKRESCUE_OVERLAP");
            var budget=new TransferEngine.StreamBudget();
            long stall=Stopwatch.Frequency/50;
            Assert(budget.Observe(stall)==8&&budget.Observe(stall)==6,"overlap backoff requires sustained wait");
            for(int k=0;k<12;k++)budget.Observe(stall);
            Assert(budget.Limit==3&&budget.Observe(0)==3&&budget.Observe(0)==4,"overlap floor and gradual recovery");
            for(int k=0;k<14;k++)budget.Observe(0);
            Assert(budget.Limit==8,"overlap never exceeds original cap");
            Assert(budget.Observe(Stopwatch.Frequency/20)==6&&budget.Observe(0)==6&&budget.Observe(0)==7,
                "overlap reacts to one long stall but restores capacity gradually");
            string source=Path.Combine(small,"stream-tail.dat");
            bool createdStream=false;
            try{
                Environment.SetEnvironmentVariable("DISKRESCUE_OVERLAP","1");
                var bytes=new byte[1048576];
                var generator=new Random(72);
                using(var f=new FileStream(source,FileMode.CreateNew,FileAccess.Write)){
                    createdStream=true;
                    for(int i=0;i<64;i++){generator.NextBytes(bytes);f.Write(bytes,0,bytes.Length);}
                    f.WriteByte(93);
                }
                foreach(string schedule in new[]{"1","adaptive"})
                foreach(bool pause in new[]{false,true}){
                    Environment.SetEnvironmentVariable("DISKRESCUE_OVERLAP",schedule);
                    var rootOut=Directory.CreateDirectory(Path.Combine(dir,"overlap-"+schedule+"-"+pause)).FullName;
                    var requestOverlap=new TransferRequest{Inputs=new[]{small},Target=rootOut};
                    var engineOverlap=new TransferEngine(requestOverlap);
                    if(pause)engineOverlap.CheckpointCompleted=n=>{if(n==16777216)engineOverlap.Command("pause");};
                    engineOverlap.Run();
                    var olStatus=engineOverlap.Status;
                    string targetFolder=Path.Combine(rootOut,Path.GetFileName(small));
                    string publishedStream=Path.Combine(targetFolder,Path.GetFileName(source));
                    Assert(olStatus.OverlapStreams==1&&olStatus.InFlight==0,"overlap uses one stream and drains workers");
                    Assert(olStatus.Workers==8&&olStatus.StreamWindows==(schedule=="adaptive"?(pause?1:4):0),
                        "overlap samples every committed block and restores lanes");
                    if(pause){
                        var partialFile=Directory.GetFiles(rootOut,".dr-*.partial").Single();
                        Assert(olStatus.Phase=="Paused"&&!File.Exists(publishedStream)&&new FileInfo(partialFile).Length==16777216,
                            "overlap pause keeps checkpoint outside published batch");
                        var olRetry=Run(requestOverlap);
                        Assert(olRetry.Good==261&&olRetry.Traffic==olStatus.Total-olStatus.Bytes-16777216&&olRetry.OverlapStreams==0,
                            "overlap resume verifies prefix and skips committed files");
                    }else Assert(olStatus.Good==261&&olStatus.Bytes==olStatus.Total&&olStatus.BatchValidated==261&&olStatus.FolderCommits==1,
                        "overlap publishes complete batch with exact progress");
                    Assert(Directory.GetFiles(small).All(f=>Hash(f)==Hash(Path.Combine(targetFolder,Path.GetFileName(f))))&&
                        Directory.GetFiles(rootOut,"*.partial",SearchOption.AllDirectories).Length==0&&Run(requestOverlap).Traffic==0,
                        "overlap hashes, cleanup and restart");
                }
            }finally{Environment.SetEnvironmentVariable("DISKRESCUE_OVERLAP",priorOverlap);if(createdStream)File.Delete(source);}
        }
        try{
            Environment.SetEnvironmentVariable("DISKRESCUE_LOCAL_OPENERS","6");
            string localRoot=Directory.CreateDirectory(Path.Combine(dir,"local-pipeline")).FullName;
            var requestLocal=new TransferRequest{Inputs=new[]{small},Target=localRoot};
            var copied=Run(requestLocal);
            Assert(copied.PreparedOpens==256&&copied.OpenWorkers==6&&copied.Good==260&&
                copied.FolderCommits==1&&copied.InFlight==0&&Directory.GetFiles(small).All(p=>
                    Hash(p)==Hash(Path.Combine(localRoot,"merge-small",Path.GetFileName(p)))),
                "local pipeline prepares only small files and preserves mixed hashes");
            foreach(string path in Directory.GetFiles(small))
                using(File.Open(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){}
            Assert(Run(requestLocal).Traffic==0,"local pipeline releases locks and restarts without recopy");
        }finally{Environment.SetEnvironmentVariable("DISKRESCUE_LOCAL_OPENERS",previousOpeners);}
#endif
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
        var compact=new Mark{Source=Path.Combine(dir,"中文","file,1.txt"),Dest=Path.Combine(dir,"a (2).txt"),
            Size=128,Modified=638900000001234567L,Status="Done"};
        var record=TransferEngine.DoneLine(compact);
        foreach(var row in new[]{record,Jobs.Json(compact),record.Replace("file,1","file\\u002c1"),
            record.Replace("\"Done\"","\"Paused\""),record.Replace("\"Size\":","\"Offset\":42,\"Size\":")}){
            Assert(Jobs.Json(TransferEngine.ReadJournalMark(row))==Jobs.Json(Jobs.Parse<Mark>(row)),
                "compact and fallback journal decoding match legacy parser");
        }
        var a=Directory.CreateDirectory(Path.Combine(dir,"many-in")).FullName;
        var b=Directory.CreateDirectory(Path.Combine(dir,"many-out")).FullName;
        var many=Enumerable.Range(0,320).Select(i=>Path.Combine(a,"item-"+i+".txt")).ToArray();
        foreach(var path in many)File.WriteAllText(path,path);
        var expectedBytes=many.Sum(path=>new FileInfo(path).Length);
        Assert(Shell.SelectionBytes(many,()=>false)==expectedBytes&&
            Shell.SelectionBytes(many.Reverse().ToArray(),()=>false)==expectedBytes,
            "selection estimate matches every selected size in either order");
        int polls=0;
        Assert(Shell.SelectionBytes(many,()=>++polls>4)==null&&polls==5,
            "selection estimate stops obsolete enumeration");
        Assert(Shell.SelectionBytes(new[]{a},()=>false)==null&&
            Shell.SelectionBytes(many.Take(2).ToArray(),()=>false)==many.Take(2).Sum(path=>new FileInfo(path).Length),
            "selection estimate falls back for folders and small selections");
        var request=new TransferRequest{Inputs=many,Target=b};
        var result=Run(request);
        Assert(result.Good==320&&result.InFlight==0&&Directory.GetFiles(b).Length==320&&
            many.All(p=>File.ReadAllText(p)==p&&File.ReadAllText(Path.Combine(b,Path.GetFileName(p)))==p),
            "large selection preserves exact content across all 320 files");
        Assert(result.GuardCloseTicks>0&&result.RenameTicks>0,"flat batch measures source close and publication separately");
        Assert(Run(request).Traffic==0&&Directory.GetFiles(b).Length==320,"large selection resumes without duplicates");
        var duplicate=new TransferRequest{Inputs=many,Target=b,WorkerLimit=4};
        var conflict=Run(duplicate);
        var entries=File.ReadLines(Jobs.PathFor(duplicate.Id)+".jsonl").Where(s=>s.Length>0).Select(Jobs.Parse<Mark>).ToArray();
        Assert(conflict.IndexedFolders==1&&entries.Length==many.Length&&
            entries.All(m=>m.Status=="Done"&&File.ReadAllText(m.Dest)==m.Source&&m.Size==new FileInfo(m.Dest).Length),
            "multi-select indexes existing names once and logs actual destinations");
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
#if TRANSFER_PREVIEW
        using(var h=Native.ReadLocked(file,1,when,out _,false,true)){
            bool writeDenied=false,renameDenied=false;
            try{using(File.Open(file,FileMode.Open,FileAccess.Write,FileShare.ReadWrite)){}}
            catch(IOException){writeDenied=true;}
            try{File.Move(file,file+".rename");}catch(IOException){renameDenied=true;}catch(UnauthorizedAccessException){renameDenied=true;}
            Assert(writeDenied&&renameDenied&&File.Exists(file),"sequential read denies writers and rename");
        }
#endif
#if TRANSFER_PREVIEW
        using(var parent=Native.PinDirectory(folder)){
            using(var locked=Native.RelativeRead(parent,"sample.txt",1,when,out _)){
                denied=false;
                try{using(File.Open(file,FileMode.Open,FileAccess.Write,FileShare.ReadWrite)){}}
                catch(IOException){denied=true;}
                Assert(locked!=null&&denied,"relative guard excludes concurrent writer");
                bool moved=false;
                try{File.Move(file,file+".move");moved=true;}catch(IOException){}catch(UnauthorizedAccessException){}
                Assert(!moved&&File.Exists(file),"relative guard excludes rename");
            }
            denied=false;
            try{using(Native.RelativeRead(parent,"sample.txt",1,when-1,out _)){}}
            catch(IOException){denied=true;}
            Assert(denied,"relative guard rejects changed timestamps");
            Assert(new[]{"..","../sample.txt","..\\sample.txt","sample.txt:stream","missing"}.All(
                name=>Native.RelativeRead(parent,name,1,when,out _)==null),"relative guard rejects non-leaves and missing paths");
        }
#endif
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
#if TRANSFER_PREVIEW
        using(var h=Native.ReadLocked(file,1,when,out _,true,false,true)){
            denied=false;
            try{using(File.Open(file,FileMode.Open,FileAccess.Write,FileShare.ReadWrite)){}}
            catch(IOException){denied=true;}
            bool blocked=false;
            try{File.Move(file,file+".moved");}catch(IOException){blocked=true;}catch(UnauthorizedAccessException){blocked=true;}
            Assert(denied&&blocked&&File.Exists(file),"narrow guard excludes writers and renames");
            string copy=Path.Combine(folder,"narrow.txt");
            Native.CopyNew(file,copy);
            Assert(Hash(file)==Hash(copy),"narrow guard preserves data copy");
        }
#endif
        denied=false;
        try{using(Native.ReadLocked(file,2,when,out _,true)){}}
        catch(IOException){denied=true;}
        Assert(denied,"direct guard rejects changed length");
        denied=false;
        try{using(Native.ReadLocked(file,1,when-1)){}}
        catch(IOException){denied=true;}
        Assert(denied,"fast copy refuses a source changed after scan");
        if(new DriveInfo(Path.GetPathRoot(folder)).DriveFormat=="NTFS"){
            string named=file+".named";
            File.WriteAllText(named,"b");
            using(var stream=CreateFileW(named+":extra",0x40000000,0,IntPtr.Zero,1,0,IntPtr.Zero)){
                if(stream.IsInvalid)throw new IOException("Could not create test stream");
                using(var writer=new FileStream(stream,FileAccess.Write))writer.WriteByte(42);
            }
            using(var h=Native.ReadLocked(named,1,File.GetLastWriteTimeUtc(named).Ticks,out _,true)){
                Assert(!Native.TrySingleOpen(h,file+".unsafe",1)&&!File.Exists(file+".unsafe"),
                    "named stream requires full Windows copy before creating output");
            }
#if TRANSFER_PREVIEW
            using(var h=Native.ReadLocked(named,1,File.GetLastWriteTimeUtc(named).Ticks,out _,false,true)){
                Assert(!Native.TrySingleOpen(h,file+".unsafe",1)&&!File.Exists(file+".unsafe"),
                    "sequential read refuses alternate streams");
            }
#endif
            foreach(int n in new[]{0,1,4095,4096,4097,1048575}){
                string original=Path.Combine(folder,"native-"+n),copy=original+".copy";
                var bytes=new byte[n];
                new Random(n).NextBytes(bytes);
                File.WriteAllBytes(original,bytes);
                var stamp=File.GetLastWriteTimeUtc(original);
#if TRANSFER_PREVIEW
                if(Native.SupportsChunk()){
                    using(var h=Native.ReadLocked(original,n,stamp.Ticks,out _,true)){
                        string chunk=original+".chunk";
                        Assert(Native.TrySingleOpen(h,chunk,n,chunk:true)&&File.GetLastWriteTimeUtc(chunk)==stamp&&
                            File.ReadAllBytes(chunk).SequenceEqual(bytes),"chunk exact bytes and timestamp "+n);
                        bool refusedChunk=false;
                        try{Native.TrySingleOpen(h,chunk,n,chunk:true);}catch(IOException){refusedChunk=true;}
                        Assert(refusedChunk&&Hash(original)==Hash(chunk),"chunk refuses collision "+n);
                        using(var pins=Native.PinDirectory(folder)){
                            var stats=new Native.ChunkStats();
                            string targetChunk=original+".target";
                            Assert(Native.TrySingleOpen(h,targetChunk,n,chunk:true,targetPins:pins,timing:stats)&&
                                stats.RelativeCreates==1&&stats.Closed==1&&stats.CloseByThousand.Sum()==stats.CloseTicks&&
                                stats.CreateByThousand.Sum()==stats.CreateTicks&&File.GetLastWriteTimeUtc(targetChunk)==stamp&&
                                File.ReadAllBytes(targetChunk).SequenceEqual(bytes),"target chunk validated "+n);
                            bool refusedTarget=false;
                            try{Native.TrySingleOpen(h,targetChunk,n,chunk:true,targetPins:pins);}catch(IOException){refusedTarget=true;}
                            Assert(refusedTarget&&Hash(targetChunk)==Hash(original),"target chunk no overwrite "+n);
                        }
                    }
                }
                using(var h=Native.ReadLocked(original,n,stamp.Ticks,out _,false,true)){
                    var cached=original+".cached";
                    Assert(Native.TrySingleOpen(h,cached,n)&&File.GetLastWriteTimeUtc(cached)==stamp&&
                        File.ReadAllBytes(cached).SequenceEqual(bytes),"sequential read preserves bytes and timestamp "+n);
                }
#endif
                using(var h=Native.ReadLocked(original,n,stamp.Ticks,out _,true)){
                    bool copied=Native.TrySingleOpen(h,copy,n);
                    Assert(copied&&File.GetLastWriteTimeUtc(copy)==stamp&&File.ReadAllBytes(copy).SequenceEqual(bytes),
                        "native exact length, timestamp and bytes "+n);
                }
                bool collision=false;
                using(var h=Native.ReadLocked(original,n,stamp.Ticks,out _,true)){
                    try{Native.TrySingleOpen(h,copy,n);}catch(IOException){collision=true;}
                }
                Assert(collision&&Hash(original)==Hash(copy),"native no overwrite "+n);
                string temp=copy+".partial",target=copy+"-测试";
                bool refused=false,published=false;
                using(var h=Native.ReadLocked(original,n,stamp.Ticks,out _,true)){
                    Native.TrySingleOpen(h,temp,n,null,output=>{
                        refused=!Native.TryPublish(output,copy);
                        published=Native.TryPublish(output,target);
                    });
                }
                Assert(refused&&published&&!File.Exists(temp)&&Hash(original)==Hash(target)&&Hash(copy)==Hash(original)
                    &&File.GetLastWriteTimeUtc(target)==stamp,"handle publish refuses collision and preserves bytes "+n);
            }
        }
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
#if TRANSFER_PREVIEW
    static void UsbTests(string dir){
        var priorFixture=Environment.GetEnvironmentVariable("DISKRESCUE_USB_FIXTURE");
        var priorSingle=Environment.GetEnvironmentVariable("DISKRESCUE_SINGLE_OPEN");
        try{
            Environment.SetEnvironmentVariable("DISKRESCUE_SINGLE_OPEN","1");
            Assert(!TransferEngine.WarmWindow(59)&&TransferEngine.WarmWindow(60),"single handle gate requires 60 fast opens per 64");
            Environment.SetEnvironmentVariable("DISKRESCUE_USB_FIXTURE","1");
            var source=Directory.CreateDirectory(Path.Combine(dir,"usb-mix")).FullName;
            var target=Directory.CreateDirectory(Path.Combine(dir,"usb-out")).FullName;
            var names=new[]{"medium.bin","small.bin","empty.bin","large.bin"};
            var sizes=new[]{1048576,2048,0,64*1048576};
            for(int i=0;i<names.Length;i++){
                using(var stream=File.Create(Path.Combine(source,names[i]))){
                    stream.SetLength(sizes[i]);
                    if(sizes[i]>0)stream.WriteByte((byte)(i+1));
                }
            }
            var request=new TransferRequest{Inputs=new[]{source},Target=target};
            var result=Run(request);
            Assert(result.Good==4&&result.Backend=="USB Turbo"&&result.Workers==1&&
                names.All(n=>Hash(Path.Combine(source,n))==Hash(Path.Combine(target,"usb-mix",n))),
                "USB fixture mixed phases retain exact bytes and serialize large files");
            Assert(result.SingleOpenCopies==2&&result.SingleOpenFallbacks==0,
                "USB single handle path covers empty and small data only");
            Assert(Run(request).Traffic==0,"USB fixture skips completed files on restart");
            var verified=Run(new TransferRequest{Inputs=new[]{Path.Combine(source,names[1])},Target=target,Verify=true});
            Assert(verified.Good==1&&verified.Backend=="DiskRescue","verified copy bypasses USB Turbo");
            Assert(verified.SingleOpenCopies==0,"verified transfer does not use the fast handle path");
            var special=Directory.CreateDirectory(Path.Combine(dir,"usb-special")).FullName;
            var named=Path.Combine(special,"stream.txt");
            File.WriteAllText(named,"main");
            using(var h=CreateFileW(named+":extra",0x40000000,0,IntPtr.Zero,1,0,IntPtr.Zero)){
                using(var s=new FileStream(h,FileAccess.Write))s.WriteByte(42);
            }
            var tagged=Run(new TransferRequest{Inputs=new[]{special},Target=target});
            using(var h=CreateFileW(Path.Combine(target,"usb-special","stream.txt")+":extra",0x80000000,1,IntPtr.Zero,3,0,IntPtr.Zero)){
                using(var s=new FileStream(h,FileAccess.Read))
                    Assert(tagged.Good==1&&tagged.SingleOpenFallbacks==1&&tagged.SingleOpenCopies==0&&s.ReadByte()==42,
                        "USB Windows fallback preserves named stream bytes");
            }
            using(var pool=new Native.AlignedPool()){
                foreach(int size in new[]{1048575,1,4097,0,23}){
                    var path=Path.Combine(special,"pooled-"+size);
                    var bytes=new byte[size];new Random(size).NextBytes(bytes);
                    File.WriteAllBytes(path,bytes);
                    using(var h=Native.ReadLocked(path,size,File.GetLastWriteTimeUtc(path).Ticks,out _,true))
                        Assert(Native.TrySingleOpen(h,path+".copy",size,pool)&&File.ReadAllBytes(path+".copy").SequenceEqual(bytes),
                            "reused aligned buffer exact data "+size);
                }
            }
            var flat=Directory.CreateDirectory(Path.Combine(dir,"usb-flat")).FullName;
            var files=Enumerable.Range(0,192).Select(i=>Path.Combine(flat,i+".txt")).ToArray();
            foreach(var f in files)File.WriteAllText(f,Path.GetFileName(f));
            var batch=new TransferRequest{Inputs=new[]{flat},Target=target};
            using(var blocker=File.Open(files[5],FileMode.Open,FileAccess.Read,FileShare.None)){
                var partial=Run(batch);
                Assert(partial.PreparedOpens==191&&partial.OpenFallbacks==1&&partial.Good==191&&partial.Failed==1,
                    "USB prepared queue isolates exclusive source locks");
                Assert(partial.SingleOpenCopies==191,"USB queued guards reused for reading");
                Assert(partial.BatchValidated==191&&partial.FolderCommits==1&&partial.InFlight==0&&
                    !File.Exists(Path.Combine(target,"usb-flat","5.txt")),"USB batch publishes only validated successes");
            }
            Assert(Run(batch).Good==192&&files.All(f=>Hash(f)==Hash(Path.Combine(target,"usb-flat",Path.GetFileName(f)))),
                "USB prepared retry recovers missing file and preserves hashes");
            var other=Directory.CreateDirectory(Path.Combine(dir,"usb-cancel")).FullName;
            var engine=new TransferEngine(new TransferRequest{Inputs=new[]{flat},Target=other});
            var running=System.Threading.Tasks.Task.Run(()=>engine.Run());
            SpinWait.SpinUntil(()=>Volatile.Read(ref engine.Status.PreparedOpens)>0||running.IsCompleted,10000);
            engine.Command("cancel");
            Assert(running.Wait(10000)&&engine.Status.Phase=="Cancelled","USB cancel drains prepared queue");
            foreach(var f in files)using(File.Open(f,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){}
            Assert(files.All(f=>File.ReadAllText(f)==Path.GetFileName(f)),"USB cancellation releases source locks without changing contents");
            var existing=Directory.CreateDirectory(Path.Combine(dir,"usb-existing")).FullName;
            var leaf=Directory.CreateDirectory(Path.Combine(existing,"usb-flat")).FullName;
            File.WriteAllText(Path.Combine(leaf,"0.txt"),"keep");
            var merged=Run(new TransferRequest{Inputs=new[]{flat},Target=existing});
            Assert(merged.Good==192&&merged.FolderCommits==0&&File.ReadAllText(Path.Combine(leaf,"0.txt"))=="keep"&&
                Hash(Path.Combine(leaf,"0 (2).txt"))==Hash(files[0]),"USB existing folder bypasses batch and preserves collision");
            var tree=Directory.CreateDirectory(Path.Combine(dir,"usb-tree")).FullName;
            foreach(int size in new[]{64,5,128}){
                var path=Directory.CreateDirectory(Path.Combine(tree,size.ToString())).FullName;
                for(int i=0;i<size;i++)File.WriteAllText(Path.Combine(path,i+".txt"),size+":"+i);
            }
            var grouped=Run(new TransferRequest{Inputs=new[]{tree},Target=target});
            Assert(grouped.Good==197&&grouped.PreparedOpens==192&&grouped.OpenWorkers>=4&&grouped.OpenWorkers<=8&&
                grouped.FirstWindowMs>0&&
                grouped.PreparedP95Ms>=0&&grouped.PreparedP95Ms<=1000&&Directory.GetFiles(tree,"*",SearchOption.AllDirectories)
                    .All(f=>Hash(f)==Hash(Path.Combine(target,"usb-tree",f.Substring(tree.Length+1)))),
                "USB nested batches preserve paths and bytes across short and prepared groups");
            var limited=Run(new TransferRequest{Inputs=new[]{flat},Target=target,WorkerLimit=1});
            Assert(limited.Good==192&&limited.PreparedOpens==0&&limited.Workers==1,
                "manual concurrency limit disables USB preopening");
            if(Native.SupportsChunk()){
                string beforeIntent=Environment.GetEnvironmentVariable("DISKRESCUE_USB_INTENT");
                try{
                    Environment.SetEnvironmentVariable("DISKRESCUE_USB_INTENT","1");
                    var probe=Directory.CreateDirectory(Path.Combine(dir,"usb-intent")).FullName;
                    var moved=Run(new TransferRequest{Inputs=new[]{flat},Target=probe});
                    Assert(moved.RelativeOpens==192&&moved.SingleOpenCopies==192&&moved.Good==192&&
                        files.All(f=>Hash(f)==Hash(Path.Combine(probe,"usb-flat",Path.GetFileName(f)))),
                        "USB copy intent locks source and preserves hashes");
                }finally{Environment.SetEnvironmentVariable("DISKRESCUE_USB_INTENT",beforeIntent);}
            }
            Environment.SetEnvironmentVariable("DISKRESCUE_SINGLE_OPEN",null);
            File.WriteAllBytes(Path.Combine(flat,"medium.bin"),new byte[1048576]);
            var autoDest=Directory.CreateDirectory(Path.Combine(dir,"usb-auto-mixed")).FullName;
            var normal=Run(new TransferRequest{Inputs=new[]{flat},Target=autoDest});
            Assert(normal.Good==193&&normal.SingleOpenCopies==0&&normal.PreparedOpens==192&&
                normal.OpenWorkers==12&&normal.OpenAdjustments==0&&
                Directory.GetFiles(flat).All(f=>Hash(f)==Hash(Path.Combine(autoDest,"usb-flat",Path.GetFileName(f)))),
                "automatic mixed job retains guarded Windows copies");
        }finally{
            Environment.SetEnvironmentVariable("DISKRESCUE_SINGLE_OPEN",priorSingle);
            Environment.SetEnvironmentVariable("DISKRESCUE_USB_FIXTURE",priorFixture);
        }
    }
#endif
    public static void All(string dir,MemoryDisk disk,ExFat fs){
        Jobs.Home=Path.Combine(dir,"jobs");
#if TRANSFER_PREVIEW
        var executable=Path.Combine(Health.BaseDir,"DiskRescue.exe");
        Assert(TransferEngine.PrepareCode()==12&&!Directory.Exists(Jobs.Home),"code warmup compiles transfer methods without starting a job");
        Assert(Shell.PrepareOnReview(null)&&Shell.PrepareOnReview("1")&&!Shell.PrepareOnReview("0")&&
            !Shell.PrepareOnReview("unknown"),"preview prepares by default with explicit opt-out");
        Assert(Shell.TakePreparation(Task.FromException<System.Diagnostics.Process>(new IOException())).Result==null,
            "failed preparation falls back before sending a job");
        var late=new TaskCompletionSource<System.Diagnostics.Process>();
        Assert(Shell.TakePreparation(late.Task).Result==null,"slow preparation does not block confirmation");
        late.SetException(new IOException());
        var idle=Shell.LaunchWorker(executable,true,true);
        Assert(Shell.ReleaseIdle(idle),"prepared worker exits on cancellation without request");
        var warmDir=Directory.CreateDirectory(Path.Combine(dir,"warm-worker")).FullName;
        var warmInput=Path.Combine(dir,"warm-source.txt");
        File.WriteAllText(warmInput,"confirmed");
        using(var p=Shell.TakePreparation(Task.FromResult(Shell.LaunchWorker(executable,true,true))).Result){
            Assert(!p.HasExited&&!Directory.EnumerateFileSystemEntries(warmDir).Any(),"prepared worker waits for confirmation");
            var warmBytes=new UTF8Encoding(false).GetBytes(Jobs.Json(new TransferRequest{Inputs=new[]{warmInput},Target=warmDir})+"\n");
            p.StandardInput.BaseStream.Write(warmBytes,0,warmBytes.Length);
            p.StandardInput.BaseStream.Flush();
            var lines=p.StandardOutput.ReadToEndAsync();
            Assert(p.WaitForExit(30000)&&p.ExitCode==0&&lines.Wait(5000)&&
                Jobs.Parse<TransferProgress>(lines.Result.Trim().Split('\n').Last()).Phase=="Completed"&&
                Hash(warmInput)==Hash(Path.Combine(warmDir,"warm-source.txt")),"prepared worker accepts one confirmed job with matching hash");
        }
#endif
        LockTests(dir);
        Assert(TransferEngine.NextOpeners(2,2,64,true)==2,"low probe budget never exceeded");
        Assert(TransferEngine.NextOpeners(4,8,0,true)==6&&TransferEngine.NextOpeners(8,8,0,true)==8,
            "prepared opens ramp only up to the device budget");
        Assert(TransferEngine.NextOpeners(8,12,8,true)==6&&TransferEngine.NextOpeners(6,12,0,false)==4&&
            TransferEngine.NextOpeners(4,8,64,true)==4,"prepared opens back off for latency or busy writers");
        Assert(TransferEngine.OpenBudget(127,false)==4&&TransferEngine.OpenBudget(128,false)==8&&
            TransferEngine.OpenBudget(500,true)==12,"USB keeps mixed workload guard capacity");
#if TRANSFER_PREVIEW
        UsbTests(dir);
#endif
        Assert(TransferEngine.UsbWorkers(2,4,0,1,0,5)==3&&TransferEngine.UsbWorkers(4,4,1,2,5,5)==4,
            "USB ramp respects the small-file ceiling");
        Assert(TransferEngine.UsbWorkers(4,4,1,.6,5,5)==3&&TransferEngine.UsbWorkers(3,4,1,1,5,40)==2,
            "USB backs off on throughput loss or latency spikes");
        Assert(TransferEngine.UsbWorkers(1,1,1,.1,5,5)==1&&TransferEngine.UsbWorkers(2,2,1,2,5,5)==2,
            "USB respects manual and medium-file limits");
        RoboTests(dir);
        TransferEngine.BatchFixtureRoot=Path.GetFullPath(dir).TrimEnd('\\')+"\\";
        try{FlatBatch(dir);}
        finally{TransferEngine.BatchFixtureRoot=null;}
#if TRANSFER_PREVIEW
        var treeSetting=Environment.GetEnvironmentVariable("DISKRESCUE_TREE");
        try{Environment.SetEnvironmentVariable("DISKRESCUE_TREE",null);TreeBatch(dir);}
        finally{Environment.SetEnvironmentVariable("DISKRESCUE_TREE",treeSetting);}
#endif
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
        foreach(bool damaged in new[]{false,true}){
            var tail=new TransferRequest{Inputs=new[]{large},Target=dest,Verify=true};
            string target=Path.Combine(dest,damaged?"bad-tail.bin":"valid-tail.bin");
            var prefix=new Mark{Source=large,Dest=target,Size=bytes.Length,Modified=mark.Modified,
                Part=target+"."+tail.Id+".partial",Offset=16777216,Status="Checkpoint"};
            var data=bytes.Take(16777216+777).ToArray();
            if(damaged)data[data.Length-1]^=1;
            File.WriteAllBytes(prefix.Part,data);
            File.WriteAllText(Jobs.PathFor(tail.Id)+".jsonl",Jobs.Json(prefix));
            var done=Run(tail);
            Assert(done.Good==1&&done.Traffic==bytes.Length-(damaged?0:data.Length)&&Hash(target)==Hash(large)
                &&File.Exists(prefix.Part)==damaged,damaged?"last mismatched byte triggers clean restart":"resume hashes unaligned prefix once");
        }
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
