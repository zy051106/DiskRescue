using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Collections.Generic;
using System.Net;
using System.Globalization;

enum RecoveryLayout { Simple, Advanced }
partial class SmartJob {
    public const string Records="_DiskRescue";
    public RecoveryLayout Layout=RecoveryLayout.Simple;
    bool Simple=>Layout==RecoveryLayout.Simple;
    public const long Keep=10L<<30;
    public static readonly string[] Labels={"01_原始恢复文件","02_修复成功","03_部分救回","04_待人工检查","05_检测报告"};
    public string Root,Report,Journal;
    public readonly List<Finding> Rows=new List<Finding>();
    public readonly List<Entry> Items;
    public readonly Dictionary<Entry,string> Local;
    readonly IBlockSource source;
    readonly ExFat fs;
    readonly CancellationToken ct;
    readonly Counters stats;
    readonly long reserve;
    readonly Dictionary<Entry,string> names=new Dictionary<Entry,string>();
    public string Resume;
    public string LocalBase;
    public static string LoadBase(string journal,string[] files){
        var line=File.ReadLines(journal).SkipWhile(x=>x!="[Verified]").Skip(1).FirstOrDefault();
        if(line==null||!line.StartsWith("Base\t",StringComparison.Ordinal))return null;
        var dir=Guard.Target(line.Substring(5),-1).TrimEnd('\\')+"\\";
        if(!files.All(x=>x.StartsWith(dir,StringComparison.OrdinalIgnoreCase)))throw new InvalidDataException("Invalid task root");
        return dir;
    }
    public SmartJob(List<Entry> files,Dictionary<Entry,string> local,IBlockSource src,ExFat volume,Counters progress,CancellationToken token,long keep=Keep){
        Items=files.Where(e=>!e.Directory).Distinct().ToList();Local=local;source=src;fs=volume;ct=token;stats=progress;reserve=keep;
    }
    public static void LocalGuard(string file){
        Guard.Target(Path.GetDirectoryName(file),-1);Guard.CheckLinks(file);
        if(!File.Exists(file))throw new FileNotFoundException(file);
    }
    public static string Escape(string s){
        s=(s??"").Replace("\r"," ").Replace("\n"," ").Replace("\t"," ");
        if(s.TrimStart().Length>0&&"=+-@".Contains(s.TrimStart()[0]))s="'"+s;
        return "\""+s.Replace("\"","\"\"")+"\"";
    }
    static StreamWriter Fresh(string p)=>new StreamWriter(new FileStream(p,FileMode.CreateNew,FileAccess.Write,FileShare.Read),new UTF8Encoding(true)){AutoFlush=true};
    public static string[] LoadLocal(string p){
        LocalGuard(p);
        if(new FileInfo(p).Length>32000000)throw new InvalidDataException();
        var lines=File.ReadAllLines(p);
        if(lines.Length<2||lines[0]!="DiskRescue Local 1.1")throw new InvalidDataException("Invalid task");
        return lines.Skip(1).TakeWhile(f=>f!="[Verified]").Select(f=>{
            if(!System.Text.RegularExpressions.Regex.IsMatch(f,@"^[A-Za-z]:\\")||f.Substring(2).Contains(":"))throw new InvalidDataException();
            return Path.GetFullPath(f);
        }).ToArray();
    }
    string Sub(int kind)=>Path.Combine(Root,Labels[kind]);
    string Relative(Entry e){
        string raw=e.PathInSource.TrimStart('/').Replace('/','\\');
        if(Root.Length+raw.Length>205)
            return Path.GetFileName(Guard.Compact(Root,e.Name,e.PathInSource));
        string folder=Path.GetDirectoryName(raw);
        string s="";
        foreach(string seg in (folder??"").Split('\\').Where(x=>x.Length>0))s=Path.Combine(s,Guard.Clean(seg));
        return Path.Combine(s,Guard.Clean(e.Name));
    }
    string Target(int kind,Entry e){
        string p=Sub(kind).Length+names[e].Length>232?
            Guard.Compact(Sub(kind),e.Name,e.PathInSource):Path.Combine(Sub(kind),names[e]);
        Guard.CheckLinks(p);
        Directory.CreateDirectory(Path.GetDirectoryName(p));
        return Guard.Unique(p);
    }
    public static string LinkTemp(Entry e,List<Entry> all){
        var tail=e.Name.Substring(2);
        var candidates=all.Where(x=>x!=e&&!Health.Temp(x.Name)&&x.Name.EndsWith(tail,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return candidates.Length==1?" · 可能对应 / Possible original: "+candidates[0].PathInSource:"";
    }
    public void Run(string dest){
        if(Items.Count==0)throw new InvalidOperationException("未选文件 / No files");
        var dir=Guard.Target(dest,Local==null?source.Disk:-1);
        long required=Simple?checked(Items.Sum(e=>e.Size)+2097152):2097152;
        if(!Guard.Room(dir,required,reserve))throw new NoSpace();
        Root=Guard.Child(dir,"SmartRecovery-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8));
        if(Simple){
            Report=Guard.Child(Root,Records);
            Directory.CreateDirectory(Report);
        }else{
            for(int i=0;i<5;i++)Directory.CreateDirectory(Sub(i));
            Report=Sub(4);
        }
        RecoveryEngine r=null;
        var prior=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        if(Local!=null&&Resume!=null){
            LocalGuard(Resume);
            foreach(string line in File.ReadLines(Resume).SkipWhile(x=>x!="[Verified]").Skip(1)){
                var c=line.Split('\t');
                if(c.Length==2&&c[1].Length==64)prior[c[0]]=c[1];
            }
        }
        if(Local==null){
            r=new RecoveryEngine(source,fs,stats,ct){Reserve=reserve};
            try{r.Run(Items,Simple?Root:Sub(0),Resume,Simple);}
            finally{if(r.Folder!=null)Journal=Path.Combine(Simple?Report:r.Folder,"Recovery.tsv");}
        }else{
            Journal=Path.Combine(Report,"Local.drt");
            using(var m=Fresh(Journal)){
                m.WriteLine("DiskRescue Local 1.1");
                foreach(var e in Items)m.WriteLine(Local[e]);
                m.WriteLine("[Verified]");
                if(LocalBase!=null)m.WriteLine("Base\t"+LocalBase);
            }
        }
        stats.Total=Items.Count;stats.Done=0;stats.Good=0;stats.Failed=0;stats.Skipped=0;
        using(var csv=Fresh(Path.Combine(Report,"Results.csv")))
        using(var html=Fresh(Path.Combine(Report,"Results.html"))){
            csv.WriteLine("File,State,Details,Next,Source,Output,SHA256,OutputSHA256");
            html.WriteLine("<!doctype html><meta charset=utf-8><meta http-equiv=Content-Security-Policy content=\"default-src 'none';style-src 'unsafe-inline'\"><title>DiskRescue</title><style>body{font:15px Segoe UI,sans-serif;margin:3%;color:#13253a}td,th{padding:10px;text-align:left;overflow-wrap:anywhere}table{table-layout:fixed;width:100%}th{background:#006f69;color:white}tr:nth-child(even){background:#edf4f5}</style><h1>DiskRescue 1.3.16-beta · "+
                Preferences.T("File health</h1><p>Checked files only; review contents.</p><table><tr><th>File<th>State<th>Details<th>Next<th>Location<th>Output</tr>",
                "检测结果</h1><p>仅显示已完成的检测；请核对内容。</p><table><tr><th>文件<th>状态<th>原因<th>建议<th>位置<th>输出</tr>"));
            try{
                foreach(var e in Items){
                    ct.ThrowIfCancellationRequested();
                    stats.Current="检测 / Check "+(Rows.Count+1)+" / "+Items.Count+"   "+e.PathInSource;
                    if(!Guard.Room(dir,1048576,reserve))throw new NoSpace();
                    string path="";
                    Finding f;
                    try{
                        if(Local!=null)path=Local[e];
                        else if(!r.Copies.TryGetValue(e,out path))throw new InvalidDataException("恢复未完成 / Copy failed: "+(r.Failures.ContainsKey(e)?r.Failures[e]:""));
                        LocalGuard(path);
                        if(!Simple)names[e]=Relative(e);
                        var work=Simple?Guard.Unique(Guard.Child(Report,"work-"+(Rows.Count+1))):Target(3,e);
                        var stage=work;
                        string resultPath=path;
                        using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                            string hash=r?.KnownHash(e,locked)??RecoveryEngine.Digest(path,ct,copyBuffer);
                            if(Simple&&Local!=null){
                                resultPath=LocalTarget(e);
                                RecoveryEngine.CopyVerified(path,resultPath,hash,ct,reserve,copyBuffer);
                            }
                            string old;
                            if(prior.TryGetValue(path,out old)&&old==hash){
                                f=OkPrior();
                            }else f=new Health(stage,ct,reserve).Check(path,e.Name);
                            f.Hash=hash;
                            if(f.Status==State.Temporary)f.Detail+=LinkTemp(e,Items);
                            if(e.Suspect||e.Deleted){
                                if(f.Status==State.Healthy)f.Status=State.Warning;
                                f.Detail+=" · "+e.Issue+(e.Deleted?" 删除候选 / Deleted":"");
                            }
                            if(f.Status==State.Repaired||f.Status==State.Partial){
                                int category=f.Status==State.Repaired?1:2;
                                string verified=Path.Combine(stage,"verified");
                                if(Path.GetExtension(e.Name).Equals(".pdf",StringComparison.OrdinalIgnoreCase)&&Directory.Exists(verified))stage=verified;
                                var results=Directory.GetFiles(stage,"*",SearchOption.AllDirectories);
                                if(results.Length==0)throw new IOException("No outputs");
                                f.CopyHash=String.Join(";",results.Select(x=>RecoveryEngine.Digest(x,ct)));
                                if(Simple){
                                    if(category==1&&results.Length!=1)throw new IOException("Invalid output");
                                }else if(category==1){
                                    if(results.Length!=1)throw new IOException("Invalid output");
                                    f.Output=Target(category,e);File.Move(results[0],f.Output);
                                }else{
                                    f.Output=Target(category,e);Directory.Move(stage,f.Output);
                                }
                            }else if(Directory.Exists(stage))f.Output=stage;
                        }
                        if(Simple){
                            Integrate(e,f,ref resultPath,stage,work,r);
                            if(Local==null)path=resultPath;
                        }
                    }catch(Exception x)when(!(x is OperationCanceledException||x is NoSpace||x is Gone)){
                        f=new Finding(x is InvalidDataException?State.Damaged:State.Unknown,x.Message);
                    }
                    f.Path=path??"";f.Name=e.PathInSource;
                    if(f.Retry){
                        stats.Failed++;
                        if(!Simple&&f.Output==""){
                            var refPath=Guard.Unique(Guard.Child(Sub(3),"Review-"+(Rows.Count+1)+".txt"));
                            using(var note=Fresh(refPath))note.WriteLine(f.Name+"\r\n"+f.Detail+"\r\n"+f.Advice);
                        }
                    }else if(f.Status==State.Temporary)stats.Skipped++;else stats.Good++;
                    Rows.Add(f);stats.Done++;
                    if(Local!=null&&f.Status==State.Healthy)
                        File.AppendAllText(Journal,path+"\t"+f.Hash+"\r\n",new UTF8Encoding(false));
                    var row=new[]{f.Name,f.Status.ToString(),f.Detail,f.Advice,f.Path,f.Output,f.Hash,f.CopyHash};
                    csv.WriteLine(String.Join(",",row.Select(Escape)));
                    html.WriteLine("<tr>"+String.Join("",row.Take(6).Select(x=>"<td>"+WebUtility.HtmlEncode(x)+"</td>"))+"</tr>");
                }
            }finally{html.WriteLine("</table><p>"+Rows.Count+" / "+Items.Count+"</p>");}
        }
    }
    static Finding OkPrior()=>new Finding(State.Healthy,"续传：上次通过，SHA-256 未变 / Previously passed; hash reverified");
}
