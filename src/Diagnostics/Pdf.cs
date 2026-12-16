using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Text;

static class Render {
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern IntPtr LoadLibraryW(string name);
    const string lib="pdfium.dll";
    [DllImport(lib)]static extern void FPDF_InitLibrary();
    [DllImport(lib)]static extern IntPtr FPDF_LoadDocument(byte[] path,IntPtr password);
    [DllImport(lib)]static extern int FPDF_GetPageCount(IntPtr doc);
    [DllImport(lib)]static extern IntPtr FPDF_LoadPage(IntPtr doc,int i);
    [DllImport(lib)]static extern void FPDF_ClosePage(IntPtr page);
    [DllImport(lib)]static extern void FPDF_CloseDocument(IntPtr doc);
    [DllImport(lib)]static extern IntPtr FPDFBitmap_Create(int w,int h,int alpha);
    [DllImport(lib)]static extern void FPDFBitmap_Destroy(IntPtr bmp);
    [DllImport(lib)]static extern void FPDF_RenderPageBitmap(IntPtr bmp,IntPtr page,int x,int y,int w,int h,int rot,int flags);
    public static int Worker(string[] args){
        if(args.Length!=2||LoadLibraryW(Path.Combine(Health.BaseDir,"Tools","bin",lib))==IntPtr.Zero)return 10;
        FPDF_InitLibrary();
        var doc=FPDF_LoadDocument(Encoding.UTF8.GetBytes(args[1]+"\0"),IntPtr.Zero);
        if(doc==IntPtr.Zero)return 2;
        int total=FPDF_GetPageCount(doc);
        if(total<=0||total>5000)return total>5000?10:2;
        var bitmap=FPDFBitmap_Create(384,512,0);
        if(bitmap==IntPtr.Zero)return 10;
        Console.WriteLine(total);
        for(int i=0;i<total;i++){
            var page=FPDF_LoadPage(doc,i);
            if(page==IntPtr.Zero)continue;
            FPDF_RenderPageBitmap(bitmap,page,0,0,384,512,0,0);
            FPDF_ClosePage(page);Console.WriteLine(i+1);
        }
        FPDFBitmap_Destroy(bitmap);FPDF_CloseDocument(doc);return 0;
    }
}
partial class Health {
    static string Quote(string s)=>"\""+s+"\"";
    int Execute(bool render,string args,out string text){
        var exe=render?System.Reflection.Assembly.GetExecutingAssembly().Location:
            Path.Combine(BaseDir,@"Tools\qpdf-12.4.3-msvc64\bin\qpdf.exe");
        var buffer=new StringBuilder();
        var start=new ProcessStartInfo(exe,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=BaseDir};
        using(var p=new Process{StartInfo=start}){
            DataReceivedEventHandler line=(sender,e)=>{if(e.Data!=null)lock(buffer)if(buffer.Length<65536)buffer.AppendLine(e.Data);};
            p.OutputDataReceived+=line;p.ErrorDataReceived+=line;
            p.Start();p.BeginOutputReadLine();p.BeginErrorReadLine();
            var time=Stopwatch.StartNew();
            while(!p.WaitForExit(100)){
                long memory;
                try{p.Refresh();memory=p.WorkingSet64;}catch(InvalidOperationException){if(p.HasExited)break;throw;}
                if(ct.IsCancellationRequested||time.Elapsed.TotalSeconds>120||memory>1073741824||!Guard.Room(folder,1048576,reserve)){
                    try{p.Kill();p.WaitForExit();}catch(InvalidOperationException){}
                    ct.ThrowIfCancellationRequested();
                    throw new IOException("超时或资源不足 / Worker limit");
                }
            }
            p.WaitForExit();text=buffer.ToString();return p.ExitCode;
        }
    }
    List<int> Pages(string path,out int count){
        string text;count=0;
        int code=Execute(true,"--pdf-pages "+Quote(path),out text);
        if(code!=0&&code!=2)throw new IOException("PDFium worker unavailable or failed");
        var list=text.Split('\n').Select(x=>int.TryParse(x.Trim(),out int n)?n:0).Where(n=>n>0).ToList();
        if(list.Count==0)return list;
        count=list[0];return list.Skip(1).ToList();
    }
    bool VerifyPdf(string file,int expected){
        string msg;
        if(expected==0||Execute(false,"--check "+Quote(file),out msg)!=0)return false;
        int total;return Pages(file,out total).Count==expected&&total==expected;
    }

    Finding Pdf(string path){
        string log;
        var arg=Quote(path);
        int check=Execute(false,"--check "+arg,out log);
        if(log.IndexOf("invalid password",StringComparison.OrdinalIgnoreCase)>=0||log.Contains("File is encrypted")||log.Contains("encryption key")||log.Contains("User password ="))return Unknown("加密 PDF / Password or encryption");
        if(check!=0&&check!=2&&check!=3)return Unknown("qpdf error "+check);
        int total;
        var pages=Pages(path,out total);
        string detail="PDFium "+pages.Count+"/"+total+" · qpdf "+check;
        if(check!=0)detail+=log.Contains("hint table")?" · 快速加载索引 / Linearization hints":log.Contains("cross-reference")||log.Contains("startxref")?" · 索引损坏 / Cross-reference":" · 结构警告 / Structure warning";
        if(total>0&&total==pages.Count&&check==0)return Ok(detail);
        string result=NewPath("rebuilt.pdf",new FileInfo(path).Length*2);
        int code=Execute(false,arg+" "+Quote(result),out log);
        if(code==0||code==3){
            if(total==0){
                int estimated;
                Execute(false,"--show-npages "+arg,out log);
                foreach(var line in log.Split('\n'))if(int.TryParse(line.Trim(),out estimated)&&estimated>0){
                    if(VerifyPdf(result,estimated))
                        return Fixed(detail+" · qpdf 页数 / page count "+estimated+" · 重建并逐页复检通过，原件未能渲染 / Rebuilt; verify contents");
                    string extracted=NewPath("pages.pdf",new FileInfo(path).Length*2);
                    int extractedCode=Execute(false,"--empty --pages "+arg+" 1-z -- "+Quote(extracted),out log);
                    if((extractedCode==0||extractedCode==3)&&VerifyPdf(extracted,estimated)){
                        Directory.CreateDirectory(Path.Combine(folder,"verified"));
                        File.Move(extracted,Path.Combine(folder,"verified","pages.pdf"));
                        return Partial(detail+" · 仅提取页面，书签、表单等可能丢失 / Pages only, possible metadata loss");
                    }
                    break;
                }
            }else if(VerifyPdf(result,total)&&pages.Count==total)
                return Fixed(detail+" · 重建后结构与逐页复检通过 / Rebuilt and rechecked; verify content");
        }
        if(pages.Count>0&&pages.Count<total){
            var subset=NewPath("pages.pdf",new FileInfo(path).Length*2);
            string range=String.Join(",",pages);
            code=Execute(false,"--empty --pages "+arg+" "+range+" -- "+Quote(subset),out log);
            if((code==0||code==3)&&VerifyPdf(subset,pages.Count)){
                Directory.CreateDirectory(Path.Combine(folder,"verified"));
                File.Move(subset,Path.Combine(folder,"verified","pages.pdf"));
                return Partial(detail+" · 仅保留 / Saved pages: "+range);
            }
        }
        return pages.Count==0?Bad(detail):Warn(detail+" · 结构异常，需人工核对 / Inspect structure");
    }
}
