using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Xml;
using System.Xml.Linq;
using System.Text.RegularExpressions;

partial class Health {
    static readonly uint[] table=Enumerable.Range(0,256).Select(i=>{
        uint v=(uint)i;for(int j=0;j<8;j++)v=(v&1)!=0?0xedb88320^(v>>1):v>>1;return v;
    }).ToArray();
    static uint Crc(byte[] b){uint v=uint.MaxValue;foreach(byte x in b)v=table[(v^x)&255]^(v>>8);return ~v;}
    static ushort Word(byte[] b,int i)=>BitConverter.ToUInt16(b,i);
    static uint UInt(byte[] b,int i)=>BitConverter.ToUInt32(b,i);
    static XDocument ParseXml(byte[] b){
        using(var input=new MemoryStream(b))
        using(var r=XmlReader.Create(input,new XmlReaderSettings{XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit,MaxCharactersInDocument=8000000}))
            return XDocument.Load(r);
    }
    static string MainPart(string ext)=>ext==".docx"?"word/document.xml":ext==".xlsx"?"xl/workbook.xml":"ppt/presentation.xml";
    Finding Archive(string path,string ext,bool repair){
        byte[] b=File.ReadAllBytes(path);
        if(b.Length>7&&UInt(b,0)==0xe011cfd0)return Unknown("加密或旧版 Office / Encrypted or legacy Office");
        var parts=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        var errors=new List<string>();
        bool office=ext!=".zip",central=false;
        long total=0;int count=0;
        int last=b.Length-22;
        while(last>=0&&last>=b.Length-65557&&UInt(b,last)!=0x06054b50)last--;
        int pos=0,entries=0;
        if(last>=0&&UInt(b,last)==0x06054b50){
            entries=Word(b,last+10);
            if(entries==65535||UInt(b,last+16)==uint.MaxValue||Word(b,last+4)!=0)return Unknown("ZIP64 / multi-volume");
            if(UInt(b,last+16)<=last){central=true;pos=(int)UInt(b,last+16);}
        }
        if(!central)errors.Add("压缩索引丢失 / Missing central index");
        while(pos>=0&&pos<=b.Length-30&&(!central||count<entries)){
            ct.ThrowIfCancellationRequested();
            if(++count>5000)return Unknown("ZIP entry limit");
            if(central&&(pos>b.Length-46||UInt(b,pos)!=0x02014b50)){errors.Add("Central directory incomplete");break;}
            if(!central&&UInt(b,pos)!=0x04034b50)break;
            int k=central?pos+8:pos+6;
            int local=central?(int)UInt(b,pos+42):pos;
            int length=Word(b,k+20),start=pos+(central?46:30);
            if(local<0||local>b.Length-30||start+length>b.Length||UInt(b,local)!=0x04034b50){errors.Add("Invalid local record");break;}
            if((Word(b,k)&1)!=0)return Unknown("加密 / Encrypted");
            if(!central&&(Word(b,k)&8)!=0)break;
            int method=Word(b,k+2),size=(int)UInt(b,k+16),packed=(int)UInt(b,k+12);
            int data=local+30+Word(b,local+26)+Word(b,local+28);
            if(size<0||packed<0||size>64*1024*1024||(total+=size)>192*1024*1024)return Unknown("解压大小限制 / ZIP limit");
            var name=Encoding.UTF8.GetString(b,start,length);
            if(data>b.Length-packed||method!=0&&method!=8){errors.Add("Unsupported or truncated "+name);break;}
            pos=central?start+length+Word(b,k+22)+Word(b,k+24):data+packed;
            if(name.EndsWith("/"))continue;
            if(name.Contains("\\")||name.StartsWith("/")||name.Split('/').Any(n=>n==""||n=="."||n==".."||n.Contains(":"))||parts.ContainsKey(name)||name.Contains("\ufffd")){
                errors.Add("Unsafe/duplicate name");continue;
            }
            try{
                var bytes=new byte[size];int got=0;
                using(var buf=new MemoryStream(b,data,packed))
                using(Stream s=method==8?(Stream)new DeflateStream(buf,CompressionMode.Decompress):buf){
                    while(got<size){ct.ThrowIfCancellationRequested();int n=s.Read(bytes,got,Math.Min(size-got,65536));if(n==0)break;got+=n;}
                    if(got!=size||s.ReadByte()!=-1||Crc(bytes)!=UInt(b,k+8))throw new InvalidDataException();
                }
                if(office&&(name.EndsWith(".xml")||name.EndsWith(".rels")))ParseXml(bytes);
                parts.Add(name,bytes);
            }catch(Exception e)when(e is InvalidDataException||e is IOException||e is XmlException){errors.Add("CRC/XML "+name);}
        }

        if(central&&(count!=entries||pos!=last))errors.Add("Directory mismatch");
        if(office){
            foreach(var key in new[]{MainPart(ext),"[Content_Types].xml","_rels/.rels"})if(!parts.ContainsKey(key))errors.Add("Missing "+key);
            if(parts.ContainsKey(MainPart(ext))){
                var main=ParseXml(parts[MainPart(ext)]);
                string expected=ext==".docx"?"document":ext==".xlsx"?"workbook":"presentation";
                if(main.Root.Name.LocalName!=expected)errors.Add("Invalid Office root");
                if(ext==".docx"&&!main.Descendants().Any(x=>x.Name.LocalName=="body"))errors.Add("Missing Word body");
                if(ext==".xlsx"&&!parts.Keys.Any(n=>n.StartsWith("xl/worksheets/")))errors.Add("Missing sheets");
                if(ext==".pptx"&&!parts.Keys.Any(n=>n.StartsWith("ppt/slides/slide")))errors.Add("Missing slides");
            }
            foreach(var pair in parts.Where(x=>x.Key.EndsWith(".rels"))){
                foreach(var rel in ParseXml(pair.Value).Descendants().Where(x=>x.Name.LocalName=="Relationship"&&(string)x.Attribute("TargetMode")!="External")){
                    string target=(string)rel.Attribute("Target");
                    if(string.IsNullOrEmpty(target)||target.StartsWith("#"))continue;
                    int at=pair.Key.LastIndexOf("_rels/",StringComparison.Ordinal);if(at<0){errors.Add("Invalid rels path");continue;}
                    var prefix=pair.Key.Substring(0,at);
                    Uri u;
                    if(!Uri.TryCreate(new Uri("https://local.invalid/"+prefix),target,out u)||u.Host!="local.invalid"||!parts.ContainsKey(Uri.UnescapeDataString(u.AbsolutePath.TrimStart('/'))))
                        errors.Add("Missing link "+target);
                }
            }
        }
        if(errors.Count==0)return Ok("CRC"+(office?" + XML":"")+" · "+parts.Count);
        string why=String.Join("; ",errors.Take(12));
        if(!repair||parts.Count==0)return Bad(why);
        if(errors.Count==1&&!central&&office&&parts.Count>2){
            string p=NewPath("rebuilt"+ext,total+parts.Count*512);
            using(var output=new FileStream(p,FileMode.CreateNew,FileAccess.Write))
            using(var z=new ZipArchive(output,ZipArchiveMode.Create)){
                foreach(var item in parts){
                    ct.ThrowIfCancellationRequested();
                    using(var s=z.CreateEntry(item.Key).Open())s.Write(item.Value,0,item.Value.Length);
                }
            }
            if(Archive(p,ext,false).Status==State.Healthy)
                return Partial(why+" · 重建并复检通过，原压缩索引缺失，无法确认完整性 / Rebuilt; original completeness unknown");
        }
        int saved=0;
        var shared=new List<string>();
        if(ext==".xlsx"&&parts.ContainsKey("xl/sharedStrings.xml"))
            shared=ParseXml(parts["xl/sharedStrings.xml"]).Descendants().Where(x=>x.Name.LocalName=="si").Select(x=>x.Value).ToList();
        foreach(var pair in parts){
            ct.ThrowIfCancellationRequested();
            string name=pair.Key;
            if(!office){
                var old=folder;
                var seg=name.Split('/');
                string dir=old;
                foreach(var d in seg.Take(seg.Length-1))dir=Guard.Child(dir,d);
                new Health(dir,ct,reserve).Save(seg.Last(),pair.Value);saved++;continue;
            }
            if(Regex.IsMatch(name,@"^(word|ppt|xl)/media/.+\.(png|jpg|jpeg|bmp)$",RegexOptions.IgnoreCase)){
                Save(Path.GetFileName(name),pair.Value);saved++;
            }else if(name=="word/document.xml"||Regex.IsMatch(name,@"^ppt/slides/slide\d+\.xml$")){
                var paragraphs=ParseXml(pair.Value).Descendants().Where(x=>x.Name.LocalName=="p")
                    .Select(p=>String.Concat(p.Descendants().Where(x=>x.Name.LocalName=="t").Select(x=>x.Value)));
                var text=String.Join("\r\n",paragraphs);
                if(text.Trim()!=""){Save(Path.GetFileNameWithoutExtension(name)+".txt",Encoding.UTF8.GetBytes(text));saved++;}
            }else if(Regex.IsMatch(name,@"^xl/worksheets/sheet\d+\.xml$")){
                var lines=new StringBuilder();
                foreach(var cell in ParseXml(pair.Value).Descendants().Where(x=>x.Name.LocalName=="c")){
                    string value=cell.Descendants().FirstOrDefault(x=>x.Name.LocalName=="v"||x.Name.LocalName=="is")?.Value;
                    if(value==null)continue;
                    int i;
                    if((string)cell.Attribute("t")=="s"){
                        if(!int.TryParse(value,out i)||i<0||i>=shared.Count)continue;
                        value=shared[i];
                    }
                    if(lines.Length+value.Length>16000000)break;
                    lines.AppendLine((string)cell.Attribute("r")+"\t"+value);
                }
                if(lines.Length>0){Save(Path.GetFileNameWithoutExtension(name)+".txt",Encoding.UTF8.GetBytes(lines.ToString()));saved++;}
            }
        }
        return saved>0?Partial(why+" · 已提取 / Extracted "+saved+" · 未知缺失 / Loss unknown"):Bad(why);
    }
}
