using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO.Compression;
using System.Windows.Forms;

partial class MainWindow {
    public bool SmartSmoke(ExFat v){
        fs=v;PopulateTree();Toggle(RootEntry,true);
        search.Text="docx";Matches();
        if(selected.Count!=1||selected.First().Directory)return false;
        using(var form=Checklist(selected.ToList(),@"C:\test")){
            if(form.AcceptButton!=form.CancelButton||((Button)form.AcceptButton).DialogResult!=DialogResult.Cancel)return false;
            if((RecoveryLayout)form.Tag!=RecoveryLayout.Simple)return false;
            ((RadioButton)form.Controls.Find("AdvancedMode",true).Single()).Checked=true;
            if((RecoveryLayout)form.Tag!=RecoveryLayout.Advanced)return false;
        }
        busy=true;StartSmart();busy=false;
        return recent==null&&!runningSmart;
    }
}
class SmartTests {
    static void Test(bool ok,string text){
        if(!ok)throw new Exception("FAILED "+text);
        Console.WriteLine("PASS  "+text);
    }
    static byte[] PdfData(){
        string s="%PDF-1.4\n";var offsets=new List<int>();
        foreach(var element in new[]{"<< /Type /Catalog /Pages 2 0 R >>","<< /Type /Pages /Kids [3 0 R] /Count 1 >>","<< /Type /Page /Parent 2 0 R /MediaBox [0 0 180 220] /Resources << >> >>"}){
            offsets.Add(s.Length);s+=offsets.Count+" 0 obj\n"+element+"\nendobj\n";
        }
        int start=s.Length;s+="xref\n0 4\n0000000000 65535 f \n";
        foreach(int i in offsets)s+=i.ToString("0000000000")+" 00000 n \n";
        return Encoding.ASCII.GetBytes(s+"trailer\n<< /Size 4 /Root 1 0 R >>\nstartxref\n"+start+"\n%%EOF\n");
    }
    static byte[] Zip(params string[] content){
        using(var m=new MemoryStream()){
            using(var z=new ZipArchive(m,ZipArchiveMode.Create,true)){
                for(int i=0;i<content.Length;i+=2)using(var s=new StreamWriter(z.CreateEntry(content[i]).Open()))s.Write(content[i+1]);
            }return m.ToArray();
        }
    }
    static SmartJob Batch(string[] paths,string dir,long reserve=0){
        var map=paths.ToDictionary(path=>new Entry{Name=Path.GetFileName(path),PathInSource="/test/"+Path.GetFileName(path)},path=>path);
        var job=new SmartJob(map.Keys.ToList(),map,null,null,new Counters(),CancellationToken.None,reserve);
        job.Run(dir);return job;
    }
    static string Digest(string path)=>RecoveryEngine.Digest(path,CancellationToken.None);
    public static void Run(string dir,ExFat fs,MemoryDisk disk){
        Console.WriteLine(dir);
        using(var w=new MainWindow())Test(w.SmartSmoke(fs),"search matches only, cancel default and busy lock");
        var work=Directory.CreateDirectory(Path.Combine(dir,"inputs")).FullName;
        Func<string,byte[],string> file=(name,b)=>{string p=Path.Combine(work,name);File.WriteAllBytes(p,b);return p;};
        var good=file("test.pdf",PdfData());
        var truncated=file("truncated.pdf",PdfData().Take(PdfData().Length-16).ToArray());
        var severe=file("severe.pdf",PdfData().Take(PdfData().Length-24).ToArray());
        var doc=file("story.docx",Zip("word/document.xml","<document><body><p><t>ABC</t></p></body></document>","word/lost.xml","<bad>"));
        var owner=file("~$ory.docx",new byte[]{1,2});
        var sheet=file("grades.xlsx",Zip("xl/worksheets/sheet1.xml","<sheet><c r='A1'><v>8</v></c></sheet>"));
        var ppt=file("slides.pptx",Zip("ppt/slides/slide1.xml","<slide><p><t>demo</t></p></slide>"));
        var z=Zip("one.txt","hello","two.txt","world");z[14]^=1;
        for(int i=0;i<z.Length-46;i++)if(BitConverter.ToUInt32(z,i)==0x02014b50){z[i+16]^=1;break;}
        var archive=file("broken.zip",z);
        var invalid=file("bad.jpg",new byte[]{0,255,88});
        var img=Path.Combine(work,"a.jpg");
        using(var bmp=new Bitmap(80,60))bmp.Save(img,ImageFormat.Jpeg);
        var part=file("cut.jpg",File.ReadAllBytes(img).Take((int)new FileInfo(img).Length-2).ToArray());
        var txt=file("unicode.txt",Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("abc\0d")).ToArray());
        var paths=new[]{good,truncated,doc,owner,sheet,ppt,archive,invalid,img,part,txt,severe};
        var before=paths.Select(Digest).ToArray();
        var j=Batch(paths,dir);var rows=j.Rows;
        foreach(var r in rows)Console.WriteLine(r.Name+" "+r.Status+" "+r.Detail);
        Test(rows[0].Status==State.Healthy&&rows[0].Detail.Contains("1/1"),"PDFium render and qpdf check");
        Test(rows[1].Status==State.Repaired&&File.Exists(rows[1].Output),"truncated PDF repaired and rechecked");
        Test(rows[11].Status!=State.Healthy&&rows[11].Status!=State.Repaired,"deeply truncated PDF not promoted");
        Test(rows[2].Status==State.Partial&&File.ReadAllText(Path.Combine(rows[2].Output,"document.txt"))=="ABC","broken DOCX, valid paragraph salvaged");
        Test(rows[3].Status==State.Temporary&&rows[3].Detail.Contains("story.docx"),"Office owner link");
        Test(rows[4].Status==State.Partial&&rows[5].Status==State.Partial,"spreadsheet and slide salvage");
        Test(rows[6].Status==State.Partial&&File.Exists(Path.Combine(rows[6].Output,"two.txt"))&&!File.Exists(Path.Combine(rows[6].Output,"one.txt")),"ZIP CRC fault isolated");
        Test(rows[7].Status==State.Damaged&&rows[8].Status==State.Healthy&&rows[9].Status==State.Partial,"bad image, decoded JPEG and truncated JPEG");
        Test(rows[10].Status==State.Partial,"UTF-16 NUL salvage");
        Test(paths.Select(Digest).SequenceEqual(before),"synthetic inputs unchanged");
        Test(j.Layout==RecoveryLayout.Simple&&SmartJob.Labels.All(x=>!Directory.Exists(Path.Combine(j.Root,x)))
            &&Directory.GetFiles(j.Root,"Review-*.txt",SearchOption.AllDirectories).Length==0,"simple default without category or review clutter");
        Test(rows[0].Output==Path.Combine(j.Root,"test",Path.GetFileName(good))&&Digest(rows[0].Output)==before[0],
            "local simple includes healthy file in original tree");
        Test(rows[1].Output==Path.Combine(j.Root,"test",Path.GetFileName(truncated))&&Digest(rows[1].Output+".original.bak")==before[1]
            &&Digest(rows[1].Output)==rows[1].CopyHash,"verified repair takes primary name with byte-identical backup");
        Test(rows[3].Output.EndsWith(".tmp")&&rows[7].Output.EndsWith(".damaged.bak")&&rows[9].Output.EndsWith(".partial.png")
            &&File.Exists(rows[9].Output),"temporary, damaged and partial files distinguished");
        var advanced=new SmartJob(j.Items,j.Local,null,null,new Counters(),CancellationToken.None,0){Layout=RecoveryLayout.Advanced};
        advanced.Run(dir);
        Test(SmartJob.Labels.All(x=>Directory.Exists(Path.Combine(advanced.Root,x)))&&advanced.Rows[0].Output==""
            &&advanced.Rows[1].Output.StartsWith(Path.Combine(advanced.Root,SmartJob.Labels[1]))
            &&Directory.GetFiles(Path.Combine(advanced.Root,SmartJob.Labels[3]),"Review-*.txt").Length>0,"advanced keeps legacy layout and local read-only checks");
        var collisions=new Dictionary<Entry,string>{
            {new Entry{Name="note.txt",PathInSource="/_DiskRescue/note.txt"},good},
            {new Entry{Name="NOTE.txt",PathInSource="/_DiskRescue/NOTE.txt"},img}};
        var collision=new SmartJob(collisions.Keys.ToList(),collisions,null,null,new Counters(),CancellationToken.None,0);
        collision.Run(dir);
        Test(collision.Rows.Select(x=>x.Output).Distinct(StringComparer.OrdinalIgnoreCase).Count()==2
            &&collision.Rows.All(x=>Path.GetDirectoryName(x.Output)!=collision.Report&&Digest(x.Output)==x.Hash),"reserved folder and case collisions do not overwrite");
        Test(SmartJob.LoadLocal(j.Journal).SequenceEqual(paths)&&File.Exists(Path.Combine(j.Report,"Results.html"))&&File.Exists(Path.Combine(j.Report,"Results.csv")),"local restart manifest and reports");
        var one=j.Items.Single(e=>e.Name=="a.jpg");
        var resume=new SmartJob(new List<Entry>{one},j.Local,null,null,new Counters(),CancellationToken.None,0){Resume=j.Journal};
        resume.Run(dir);
        Test(resume.Rows.Single().Detail.Contains("reverified"),"local resume verifies source hash");
        File.AppendAllText(img,"changed");
        var changed=new SmartJob(new List<Entry>{one},j.Local,null,null,new Counters(),CancellationToken.None,0){Resume=j.Journal};
        changed.Run(dir);
        Test(!changed.Rows.Single().Detail.Contains("reverified"),"changed file rescanned");
        var interrupted=new SmartJob(j.Items,j.Local,null,null,new Counters(),new CancellationToken(true),0);
        try{interrupted.Run(dir);throw new Exception("cancel");}catch(OperationCanceledException){
            Test(SmartJob.LoadLocal(interrupted.Journal).Length==paths.Length,"cancel preserves restart manifest");
        }
        var empty=new SmartJob(new List<Entry>(),j.Local,null,null,new Counters(),CancellationToken.None,0);
        try{empty.Run(dir);throw new Exception("empty");}catch(InvalidOperationException){Test(empty.Root==null,"empty selection rejected");}
        disk.unplug=0;
        var unplug=new SmartJob(fs.Root.Walk().Where(e=>!e.Deleted).ToList(),null,disk,fs,new Counters(),CancellationToken.None,0);
        disk.unplug=fs.Offset(6);
        try{unplug.Run(dir);throw new Exception("disconnect");}catch(Gone){Test(File.Exists(unplug.Journal),"smart disconnect preserves journal");}
        disk.unplug=-1;
        try{Batch(paths,dir,long.MaxValue);throw new Exception("space");}catch(NoSpace){Test(true,"smart free space stop");}
        var media=new SmartJob(fs.Root.Walk().Where(e=>!e.Deleted).ToList(),null,disk,fs,new Counters(),CancellationToken.None,0);
        media.Run(dir);
        Test(media.Rows.Count==7&&File.Exists(media.Journal),"image recovery through health checks");
        var again=new SmartJob(media.Items,null,disk,fs,new Counters(),CancellationToken.None,0){Resume=media.Journal};
        again.Run(dir);
        Test(again.Rows.All(x=>x.Path.StartsWith(again.Root+"\\")&&File.Exists(x.Path)&&Digest(x.Path)==x.Hash)
            &&media.Rows.All(x=>File.Exists(x.Path)),"simple image resume is independent, preserving previous job");
        var malicious=file("unsafe.zip",Zip("../escape.txt","unsafe","safe.txt","verified"));
        var clean=Batch(new[]{malicious},dir).Rows.Single();
        Test(clean.Status==State.Partial&&Directory.GetFiles(clean.Output,"*",SearchOption.AllDirectories).Length==1
             &&File.Exists(Path.Combine(clean.Output,"safe.txt"))&&!File.Exists(Path.Combine(Path.GetDirectoryName(clean.Output),"escape.txt")),"archive path traversal blocked");
        Test(SmartJob.Escape("=1+1").StartsWith("\"'"),"CSV formula neutralized");
        var forged=Path.Combine(work,"forged.drt");
        File.WriteAllLines(forged,new[]{"DiskRescue Local 1.1",@"\\example.invalid\share\file.txt"});
        try{SmartJob.LoadLocal(forged);throw new Exception("remote journal");}
        catch(InvalidDataException){Test(true,"remote resume paths rejected");}
        Test(Guard.Clean("shortcut.lnk").EndsWith(".disabled")&&Guard.Clean("macro.ps1").EndsWith(".disabled"),"active file extensions neutralized");
    }
}
