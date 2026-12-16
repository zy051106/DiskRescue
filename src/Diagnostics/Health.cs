using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Text;
using System.Threading;
using System.Collections.Generic;
using System.Text.RegularExpressions;

enum State { Healthy, Repaired, Partial, Warning, Damaged, Temporary, Unknown }
class Finding {
    public State Status;
    public string Detail, Output="", Hash="", Path="", Name="", CopyHash="";
    public Finding(State s,string msg){Status=s;Detail=msg;}
    public bool Retry=>Status==State.Damaged||Status==State.Warning||Status==State.Partial||Status==State.Unknown;
    public string Advice=>new[]{
        "抽查内容 / Spot-check contents","核对新副本，保留原件 / Compare; keep original",
        "可能有缺失，另找完整副本 / Incomplete; seek another copy","检查警告及原件 / Check warning and original",
        "从其他来源重试 / Retry from another source","打开对应正式文档 / Find the actual document",
        "检查密码、格式或资源限制 / Check password, format or limits"}[(int)Status];
}
partial class Health {
    public static string BaseDir=AppDomain.CurrentDomain.BaseDirectory;
    readonly CancellationToken ct;
    readonly string folder;
    readonly long reserve;
    public Health(string stage,CancellationToken token,long keep=10L<<30){ct=token;folder=stage;reserve=keep;}
    public static bool Temp(string name)=>Regex.IsMatch(name,@"^~\$.+\.(docx?|xlsx?|pptx?|docm|xlsm|pptm)$",RegexOptions.IgnoreCase);
    static Finding Ok(string s)=>new Finding(State.Healthy,s);
    static Finding Bad(string s)=>new Finding(State.Damaged,s);
    static Finding Unknown(string s)=>new Finding(State.Unknown,s);
    static Finding Warn(string s)=>new Finding(State.Warning,s);
    static Finding Fixed(string s)=>new Finding(State.Repaired,s);
    static Finding Partial(string s)=>new Finding(State.Partial,s);
    string NewPath(string name,long bytes){
        ct.ThrowIfCancellationRequested();
        if(!Guard.Room(folder,bytes+1048576,reserve))throw new NoSpace();
        Guard.CheckLinks(folder);Directory.CreateDirectory(folder);
        return Guard.Unique(Guard.Child(folder,name));
    }
    string Save(string name,byte[] data){
        string p=NewPath(name,data.Length);
        using(var f=new FileStream(p,FileMode.CreateNew,FileAccess.Write))f.Write(data,0,data.Length);
        if(RecoveryEngine.Digest(p,ct)!=Blocks.Hash(data))throw new IOException("Recheck failed");
        return p;
    }
    public Finding Check(string path,string name){
        ct.ThrowIfCancellationRequested();
        if(Temp(name))return new Finding(State.Temporary,"Office 临时锁定文件 / Office owner file");
        var ext=Path.GetExtension(name).ToLowerInvariant();
        long len=new FileInfo(path).Length;
        if(len==0)return Warn("空文件 / Empty file");
        if(len>256L<<20)return Unknown("大于 256 MiB，仅摘要 / Hash only");
        if(ext==".pdf")return Pdf(path);
        if(new[]{".docx",".xlsx",".pptx",".zip"}.Contains(ext))return Archive(path,ext,true);
        if(len>48L<<20)return Unknown("仅摘要 / Hash only >48 MiB");
        var b=File.ReadAllBytes(path);
        if(new[]{".png",".jpg",".jpeg",".bmp"}.Contains(ext))return Picture(b,ext);
        if(Regex.IsMatch(ext,@"^\.(txt|md|cpp|c|h|cs|js|ts|java|py|html|xml|css|json|log|sql|dart|csv|php|kt|yaml|yml|ini|bat|ps1)$"))return TextFile(b);
        return Unknown("未支持格式，文件头 / Header: "+BitConverter.ToString(b,0,Math.Min(8,b.Length)));
    }

    Finding TextFile(byte[] b){
        Encoding enc=new UTF8Encoding(false,true);int skip=0;
        if(b.Length>=4&&(BitConverter.ToUInt32(b,0)==0xfeff||BitConverter.ToUInt32(b,0)==0xfffe0000))return Unknown("UTF-32");
        if(b.Length>=2&&(b[0]==255&&b[1]==254||b[0]==254&&b[1]==255)){
            enc=new UnicodeEncoding(b[0]==254,true,true);skip=2;
        }
        string s;
        try{s=enc.GetString(b,skip,b.Length-skip);}catch(DecoderFallbackException){return Unknown("无法确认原编码 / Uncertain encoding");}
        if(!s.Contains('\0'))return Ok(enc.WebName+" · 可解码 / Decodes");
        if(skip==0&&!b.Take(3).SequenceEqual(new byte[]{239,187,191}))return Warn("空字节或无标记 UTF-16，未改写 / NUL or ambiguous encoding");
        var clean=s.Replace("\0","");
        if(string.IsNullOrWhiteSpace(clean))return Bad("无可用文本 / No usable text");
        var p=Save("readable.txt",Encoding.UTF8.GetBytes(clean));
        return File.ReadAllText(p)==clean?Partial("仅提取非空字符，空字节位置不可还原 / Non-NUL characters only"):Bad("Text recheck failed");
    }
    Finding Picture(byte[] b,string ext){
        bool png=ext==".png",bmp=ext==".bmp";
        bool jpeg=b.Length>=2&&b[0]==255&&b[1]==216;
        bool broken=jpeg&&(b[b.Length-2]!=255||b.Last()!=217);
        bool mismatch=jpeg&&(png||bmp);
        if(broken)b=b.Concat(new byte[]{255,217}).ToArray();
        try{
            using(var mem=new MemoryStream(b))
            using(var img=Image.FromStream(mem,false,true)){
                long pixels=(long)img.Width*img.Height;
                if(pixels>32000000)return Unknown("图像过大 / Pixel limit");
                using(var decoded=new Bitmap(img)){
                    mismatch|=img.RawFormat.Guid!=(png?ImageFormat.Png:bmp?ImageFormat.Bmp:ImageFormat.Jpeg).Guid;
                    if(png&&!mismatch&&(b.Length<12||Encoding.ASCII.GetString(b,b.Length-8,4)!="IEND"))broken=true;
                    if(bmp&&!mismatch&&BitConverter.ToUInt32(b,2)!=b.Length)broken=true;
                    if(!broken&&!mismatch)return Ok(img.Width+" × "+img.Height+" · 已解码 / Decoded");
                    string p=NewPath("pixels.png",pixels*6);
                    using(var output=new FileStream(p,FileMode.CreateNew,FileAccess.Write))decoded.Save(output,ImageFormat.Png);
                    using(var back=new Bitmap(p)){
                        if(back.Size!=img.Size)return Bad("Image verification failed");
                        using(var verify=new Bitmap(back))verify.GetPixel(0,0);
                    }
                    return Partial("已重新编码，画面或元数据可能缺失 / Re-encoded, possible missing pixels or metadata");
                }
            }
        }catch(Exception e)when(e is ArgumentException||e is System.Runtime.InteropServices.ExternalException||e is OutOfMemoryException){
            return Bad("无法解码图像 / Image decode failed");
        }
    }
}
