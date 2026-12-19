using System;
using System.IO;
using System.Linq;
using System.Threading;

static class RetryJournal {
    // The elevated helper serves reads only. All paths and writes stay in the caller.
    public static int Run(string journal,string target,int number){
        SmartJob.LocalGuard(journal);
        var usb=Usb.All().Single(x=>x.Number==number);
        var dest=Guard.Target(target,usb.Number);
        if(!Directory.Exists(dest))throw new DirectoryNotFoundException(dest);
        using(var source=new UsbSource(usb)){
            var identity=File.ReadLines(journal).First();
            var fs=ExFat.Partitions(source).Select(p=>new ExFat(source,p))
                .First(f=>identity=="DiskRescue-v1\t"+f.Identity);
            var errors=RecoveryEngine.LoadJournal(journal,fs.Identity).Select(s=>s.Split('\t'))
                .Where(c=>c.Length>=7&&c[1]=="ERROR").ToArray();
            if(errors.Length==0)throw new InvalidDataException("No failed files");
            fs.Index(CancellationToken.None,n=>{});
            var stats=new Counters();
            var engine=new RecoveryEngine(source,fs,stats,CancellationToken.None);
            var index=fs.Root.Walk().Where(e=>!e.Directory).ToDictionary(engine.Key);
            var byPath=index.Values.Where(e=>!e.Deleted).ToLookup(e=>e.PathInSource,StringComparer.Ordinal);
            var entries=new System.Collections.Generic.List<Entry>();
            int remapped=0;
            foreach(var row in errors){
                if(!index.TryGetValue(row[0],out var entry)){
                    var matches=byPath[row[5]].Where(e=>e.Size.ToString()==row[2]).Take(2).ToArray();
                    if(matches.Length!=1)continue;
                    entry=matches[0];remapped++;
                }
                if(entry.PathInSource==row[5]&&entry.Size.ToString()==row[2])entries.Add(entry);
            }
            Console.WriteLine("Indexed {0}, matched {1}/{2}, path+size fallback {3}",index.Count,entries.Count,errors.Length,remapped);
            if(entries.Count==0)return 1;
            engine.Run(entries,dest);
            Console.WriteLine("Recovered {0}, failed {1}: {2}",stats.Good,stats.Failed,engine.Folder);
            return stats.Good==errors.Length?0:1;
        }
    }
}
