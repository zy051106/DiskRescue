using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.IO.Compression;
using System.Windows.Forms;

partial class MainWindow {
    public bool Smoke(ExFat volume){
        Translate();fs=volume;PopulateTree();
        if(tree.Nodes.Count!=1||tree.Nodes[0].Nodes.Count!=1||files.Items.Count!=3)return false;
        tree.Nodes[0].Nodes[0].Checked=true;
        if(selected.Count(e=>!e.Directory)!=5)return false;
        search.Text="docx";
        if(files.Items.Count!=1||!files.Items[0].Checked)return false;
        en=true;Translate();ClearSelection();
        return files.Columns[0].Text=="File name"&&selected.Count==0;
    }
}

class MemoryDisk:IBlockSource {
    public long Length=>data.Length;
    public int Sector=>512;
    public int Disk=>-1;
    public string Identity=>"synthetic";
    public byte[] data=new byte[512*1024];
    public long bad=-1,unplug=-1;
    public int ReadCount;
    public byte[] Read(long off,int n){
        ReadCount++;
        Blocks.Check(Length,off,n);
        if(unplug>=off&&unplug<off+n)throw new Gone("removed");
        if(bad>=off&&bad<off+n)throw new BadRead("bad");
        byte[] b=new byte[n];Buffer.BlockCopy(data,(int)off,b,0,n);return b;
    }
    public void Dispose(){}
}
class Tests {
    const int boot=32*512,heap=boot+40*512,root=heap+2*512;
    static void Put(byte[] b,int at,byte[] v)=>Buffer.BlockCopy(v,0,b,at,v.Length);
    static void P(byte[] b,int i,int n)=>Put(b,i,BitConverter.GetBytes(n));
    static void W(byte[] b,int i,int n)=>Put(b,i,BitConverter.GetBytes((ushort)n));
    static void EntryAt(byte[] b,int i,string name,int id,long n,bool dir=false,bool contiguous=true,bool del=false,long valid=-1){
        int names=(name.Length+14)/15;
        b[i]=133;b[i+1]=(byte)(1+names);b[i+4]=(byte)(dir?16:32);
        b[i+32]=192;b[i+33]=(byte)(contiguous?3:1);b[i+35]=(byte)name.Length;
        Put(b,i+40,BitConverter.GetBytes(valid<0?n:valid));P(b,i+52,id);Put(b,i+56,BitConverter.GetBytes(n));
        for(int k=0;k<names;k++){
            b[i+64+k*32]=193;Put(b,i+66+k*32,Encoding.Unicode.GetBytes(name.Substring(k*15,Math.Min(name.Length-k*15,15))));
        }
        int check=0;
        for(int k=i;k<i+32*(2+names);k++)if(k!=i+2&&k!=i+3)check=(((check%2)*32768+check/2)+b[k])&65535;
        W(b,i+2,check);
        if(del)for(int k=0;k<2+names;k++)b[i+k*32]&=127;
    }
    static MemoryDisk Fixture(){
        var m=new MemoryDisk();var b=m.data;
        W(b,510,43605);b[450]=7;P(b,454,32);P(b,458,992);
        Put(b,boot+3,Encoding.ASCII.GetBytes("EXFAT   "));
        P(b,boot+64,32);P(b,boot+72,992);P(b,boot+80,24);P(b,boot+84,8);P(b,boot+88,40);P(b,boot+92,952);P(b,boot+96,4);
        b[boot+105]=1;b[boot+108]=9;b[boot+110]=1;W(b,boot+510,43605);
        uint ck=0;for(int i=0;i<11*512;i++)if(i!=106&&i!=107&&i!=112)ck=unchecked((ck%2*2147483648U+ck/2)+b[boot+i]);
        for(int i=11*512;i<12*512;i+=4)P(b,boot+i,(int)ck);
        Buffer.BlockCopy(b,boot,b,boot+6144,6144);
        int fat=boot+24*512;
        P(b,fat+16,-1);P(b,fat+24,9);P(b,fat+36,-1);
        b[heap]=255;b[heap+1]=3;
        b[root]=129;P(b,root+20,2);P(b,root+24,119);
        EntryAt(b,root+32,"课程",5,512,true);
        EntryAt(b,root+128,"lost.txt",15,10,false,true,true);
        EntryAt(b,root+224,"bad",12,1);b[root+226]^=1;
        EntryAt(b,root+320,"empty.txt",0,0,false,false);
        EntryAt(b,root+416,"Own.bat",10,5);
        EntryAt(b,root+512,"Document with 长名字.docx",6,600,false,false);
        EntryAt(b,root+640,"tail",7,32,false,true,false,5);
        EntryAt(b,root+736,"CON",8,10);
        EntryAt(b,root+832,"a:b",11,10);
        EntryAt(b,root+928,"a?b",11,10);
        for(int j=0;j<512;j++){b[heap+4*512+j]=(byte)(j%123);b[heap+7*512+j]=201;b[heap+5*512+j]=3;}
        return m;
    }
    static void Assert(bool pass,string msg){if(!pass)throw new Exception("FAILED: "+msg);Console.WriteLine("PASS  "+msg);}
    static ExFat Open(IBlockSource m){
        var v=new ExFat(m,ExFat.Partitions(m).First());v.Index(CancellationToken.None,i=>{});return v;
    }
    static void Practice(string dir){
        string home=Jobs.Home;bool en=Preferences.English;
        try{
            Jobs.Home=Path.Combine(dir,"practice","Jobs");
            Assert(Guide.Items.Select(x=>x.id).Distinct().Count()==Guide.Items.Length,"unique assistant ids");
            foreach(var id in new[]{"usb","index","scan","read","create","copy","confirm","recover"})
                Assert(Guide.Items.Single(x=>x.id==id).userOnly,"manual boundary "+id);
            foreach(bool english in new[]{true,false}){
                Preferences.English=english;
                foreach(var entry in Lesson.Courses){
                    bool copy=entry.Key=="copy"||entry.Key=="more";
                    using(var f=new Lesson(copy)){
                        f.Start(entry.Key);
                        for(int i=0;i<entry.Value.Length;i++){
                            using(var next=new Lesson(copy)){
                                if(next.Restore()||next.step!=i||next.branch!=entry.Key)throw new Exception("progress lost");
                            }
                            f.Advance();
                        }
                        using(var next=new Lesson(copy))Assert(next.Restore(),"completed "+entry.Key+" "+english);
                    }
                }
            }
            using(var f=new Lesson(true)){
                f.Start("copy");f.Advance();f.Advance();f.Advance();
                using(var next=new Lesson(true))Assert(!next.Restore()&&next.step==3,"resume step four");
                using(var other=new Lesson(false))Assert(other.Restore(),"independent recovery state");
            }
            Assert(!Directory.Exists(Jobs.Home),"practice did not create jobs");
        }finally{Jobs.Home=home;Preferences.English=en;}
    }
    [STAThread] public static int Main(string[] args){
        if(args.Length==2&&args[0]=="--export-test-image"){
            var bytes=Fixture().data;
            using(var stream=new FileStream(args[1],FileMode.CreateNew,FileAccess.Write))stream.Write(bytes,0,bytes.Length);
            return 0;
        }
        if(args.Length==2&&args[0]=="--pdf-pages"){Health.BaseDir=Environment.CurrentDirectory;return Render.Worker(args);}
        try{
            string dir=args[0];Health.BaseDir=args[1];
            Practice(dir);
            var m=Fixture();var v=Open(m);
            Assert(v.RootId==4&&v.Volume.Start==16384&&v.Unit==512&&v.Allocated==5120,"MBR LBA32, exFAT bitmap");
            Assert(v.Root.Walk().Count()==10&&v.Warnings>=2,"invalid checksum skipped and cross-link identified");
            var files=v.Root.Walk().Where(e=>!e.Deleted).ToList();
            var big=files.Single(e=>e.Cluster==6);
            var p=new Counters();var r=new RecoveryEngine(m,v,p,CancellationToken.None){Reserve=0};
            r.Run(files,dir);
            Assert(p.Good==7&&p.Failed==0,"batch export with empty file, duplicate, long Unicode and reserved names");
            var sub=Path.Combine(r.Folder,"课程");
            var data=File.ReadAllBytes(Path.Combine(sub,big.Name));
            Assert(data.Length==600&&data.Take(512).SequenceEqual(Enumerable.Range(0,512).Select(x=>(byte)(x%123)))&&data.Skip(512).All(b=>b==201),"fragmented data verified independently");
            Assert(File.ReadAllBytes(Path.Combine(sub,"tail")).Skip(5).All(b=>b==0),"valid data length zero padding");
            Assert(File.Exists(Path.Combine(r.Folder,"Own.bat.disabled"))&&File.Exists(Path.Combine(sub,"_CON"))&&File.Exists(Path.Combine(sub,"a_b (2)")),"unsafe names neutralized");
            string report=Path.Combine(r.Folder,"Recovery.tsv");
            var depth=Fixture();var deep=Open(depth);
            var original=deep.Root.Walk().Single(x=>x.Cluster==6);
            var parent=deep.Root.Walk().Single(x=>x.Children.Contains(original));
            parent.Name=new string('a',185);
            original.Name=new string('b',170)+".docx";
            original.PathInSource="/"+parent.Name+"/"+original.Name;
            var longJob=new RecoveryEngine(depth,deep,new Counters(),CancellationToken.None){Reserve=0};
            longJob.Run(new[]{original},dir);
            string compact=longJob.Copies[original];
            Assert(compact.Length<=235&&compact.EndsWith(".docx")&&File.ReadAllBytes(compact).SequenceEqual(data),
                "long path recovery retains extension and bytes");
            Assert(File.ReadAllText(Path.Combine(longJob.Folder,"Recovery.tsv")).Contains(original.PathInSource)&&
                Guard.Compact(dir,"auto.bat","1").EndsWith(".disabled"),"long path mapping and disabled extension");
            var second=new Counters();var rr=new RecoveryEngine(m,v,second,CancellationToken.None){Reserve=0};
            rr.Run(rr.ResumeSelection(report),dir,report);
            Assert(second.Skipped==7&&second.Good==0,"verified resume");
            var paused=new CancellationToken(true);
            var interrupted=new RecoveryEngine(m,v,new Counters(),paused){Reserve=0};
            try{interrupted.Run(files,dir,report);}catch(OperationCanceledException){}
            var retry=new Counters();
            new RecoveryEngine(m,v,retry,CancellationToken.None){Reserve=0}.Run(files,dir,Path.Combine(interrupted.Folder,"Recovery.tsv"));
            Assert(retry.Skipped==7,"prior copies survive repeated pause");
            File.AppendAllText(Path.Combine(sub,"tail"),"changed");
            var corrupt=new Counters();
            var restore=new RecoveryEngine(m,v,corrupt,CancellationToken.None){Reserve=0};
            restore.Run(files,dir,report);
            Assert(corrupt.Skipped==6&&corrupt.Good==1&&new FileInfo(Path.Combine(sub,"tail")).Length>32,"changed copy re-exported without overwrite");
            try{new RecoveryEngine(m,v,new Counters(),paused){Reserve=0}.Run(files,dir);throw new Exception("cancel ignored");}catch(OperationCanceledException){Console.WriteLine("PASS  cancel");}
            try{new RecoveryEngine(m,v,new Counters(),CancellationToken.None){Reserve=long.MaxValue}.Run(files,dir);throw new Exception("space");}catch(NoSpace){Console.WriteLine("PASS  reserve");}
            m.bad=heap+7*512;
            var sweep=new Counters();
            new RecoveryEngine(m,null,sweep,CancellationToken.None).Sweep(0,m.Length);
            Assert(sweep.Failed==1&&sweep.ReadMap.Contains(2)&&sweep.ReadMap.Contains(1)&&sweep.Done==m.Length,"damaged range and readable bins");
            var errors=new Counters();var partial=new RecoveryEngine(m,v,errors,CancellationToken.None){Reserve=0};
            partial.Run(new[]{big,files.Single(x=>x.Name=="tail")},dir);
            Assert(errors.Failed==1&&errors.Good==1&&new FileInfo(Path.Combine(partial.Folder,"课程",big.Name+".partial")).Length==512,"read error preserves partial and continues");
            m.bad=-1;m.unplug=heap+4*512;
            try{new RecoveryEngine(m,v,new Counters(),CancellationToken.None){Reserve=0}.Run(files,dir);throw new Exception("unplug");}catch(Gone){Console.WriteLine("PASS  disconnection");}
            m.unplug=-1;
            new RecoveryEngine(m,null,new Counters(),CancellationToken.None){Reserve=0}.Sweep(0,m.Length,dir);
            var name=Directory.GetFiles(dir,"*.dd").Single();
            using(var img=new ImageSource(name)){
                var volume=Open(img);
                Assert(volume.Root.Walk().Count()==10&&Blocks.Hash(m.data)==RecoveryEngine.Digest(name,CancellationToken.None),"raw image round trip");
                var sample=volume.Root.Walk().Single(x=>x.Cluster==6);
                var stats=new Counters();
                var export=new RecoveryEngine(img,volume,stats,CancellationToken.None);
                export.Run(new[]{sample},dir);
                Assert(stats.Good==1&&stats.Failed==0&&File.ReadAllBytes(Path.Combine(export.Folder,"课程",sample.Name)).SequenceEqual(data),"disposable exFAT image fragmented recovery");
            }
            Assert(Blocks.Hash(m.data)==RecoveryEngine.Digest(name,CancellationToken.None),"disposable image unchanged after export");
            m.data[boot+3]=0;Assert(Open(m).RootId==4,"backup boot region");
            m.data[boot+6144+3]=0;
            try{Open(m);throw new Exception("bad boots");}catch(InvalidDataException){Console.WriteLine("PASS  both boots invalid");}
            m=Fixture();m.data[boot+512]=1;m.data[boot+6144+3]=0;
            Array.Clear(m.data,root+224,32);
            m.data[root+224]=130;P(m.data,root+244,3);P(m.data,root+248,40);
            v=Open(m);
            Assert(v.Report.Any(x=>x.Contains("Inferred layout"))&&v.Root.Children.Any(x=>x.Name=="课程"),"bad checksum with independently corroborated root records");
            m.data[root+320+2]^=1;m.data[root+416+2]^=1;
            try{Open(m);throw new Exception("insufficient evidence");}catch(InvalidDataException){Console.WriteLine("PASS  weak evidence rejected");}
            m=Fixture();P(m.data,boot+24*512+24,6);Assert(Open(m).Root.Walk().Any(e=>e.Cluster==6&&e.Suspect),"cycle bounded");
            m=Fixture();EntryAt(m.data,root+32,"课程",5,1L<<33,true);
            Assert(!Open(m).Root.Walk().Any(e=>e.Cluster==5),"out-of-range 64-bit length");
            var large=Open(Fixture());large.Unit=131072;large.Count=40000;
            var sequence=large.Chain(new Entry{Cluster=5,Contiguous=true,Size=(1L<<32)+1}).ToArray();
            Assert(sequence.Length==32769&&large.Offset(sequence.Last())-large.Offset(sequence.First())==1L<<32,"64-bit addressing across 4 GiB");
            var damaged=Fixture();damaged.data[heap+1]|=32;
            var dv=Open(damaged);
            Assert(dv.Root.Children.Any(x=>x.Deleted&&x.Suspect),"reallocated deleted candidate rejected");
            using(var form=new MainWindow())Assert(form.Smoke(Open(Fixture())),"desktop folder selection, search, language and reset");
            using(var stream=new MemoryStream()){
                using(var doc=new ZipArchive(stream,ZipArchiveMode.Create,true))
                using(var w=new StreamWriter(doc.CreateEntry("word/document.xml").Open()))w.Write("<document><p>Test 课程</p></document>");
                Assert(Preview.Word(stream.ToArray()).Trim()=="Test 课程","DOCX preview");
            }
            var smartDisk=Fixture();
            SmartTests.Run(dir,Open(smartDisk),smartDisk);
            TransferTests.All(dir,smartDisk,Open(smartDisk));
            return 0;
        }catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
