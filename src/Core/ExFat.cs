using System;
using System.Collections.Generic;
using System.Text;
using System.IO;
using System.Linq;
using System.Threading;

class Entry {
    public string Name, Issue="", PathInSource;
    public uint Cluster;
    public long Size,Valid;
    public DateTime Time;
    public bool Directory, Contiguous, Deleted, Suspect;
    public readonly List<Entry> Children=new List<Entry>();
    public IEnumerable<Entry> Walk(){
        yield return this;
        foreach(var c in Children)foreach(var e in c.Walk())yield return e;
    }
    public override string ToString()=>Name;
}
class Part {
    public long Start,Length;
    public int Sector;
    public string Type;
    public override string ToString()=> $"{Type}    LBA {Start/Sector:N0}    {Length/1073741824d:0.###} GiB";
}
sealed class ExFat {
    readonly IBlockSource media;
    public Part Volume;
    public int Sector,Unit;
    public uint Count,RootId;
    long fat,heap;
    public string Identity;

    public readonly List<string> Report=new List<string>();
    public int Warnings;
    public Entry Root;
    public long Allocated=-1;
    const uint End=0xffffffff;
    readonly Dictionary<long,byte[]> pages=new Dictionary<long,byte[]>();
    readonly HashSet<uint> visited=new HashSet<uint>();
    readonly HashSet<uint> active=new HashSet<uint>();
    byte[] bitmap;
    int items;
    static uint U(byte[] b,int o)=>BitConverter.ToUInt32(b,o);
    static ushort W(byte[] b,int o)=>BitConverter.ToUInt16(b,o);
    static long L(byte[] b,int o)=>BitConverter.ToInt64(b,o);
    static bool Mark(byte[] b)=>Encoding.ASCII.GetString(b,3,8)=="EXFAT   ";
    public static List<Part> Partitions(IBlockSource m){
        var list=new List<Part>();var boot=m.Read(0,m.Sector);
        Action<long,long,int,string> add=(a,n,sz,t)=>{
            if(a<0||n<24||a>m.Length/sz-n||list.Any(p=>p.Start==a*sz&&p.Sector==sz))return;
            list.Add(new Part{Start=a*sz,Length=n*sz,Sector=sz,Type=t});};
        foreach(int s in (m is ImageSource?new[]{512,4096}:new[]{m.Sector})){
            if(m.Length<24*s)continue;
            if((Mark(boot)&&boot[108]<=12&&(1<<boot[108])==s)||Mark(m.Read(12*s,s)))add(0,m.Length/s,s,"exFAT");
            if(W(boot,510)!=0xaa55 || Mark(boot))continue;
            for(int i=446;i<510;i+=16){
                byte type=boot[i+4]; if(type==0)continue;
                if(type==238){
                    var g=m.Read(s,s);if(Encoding.ASCII.GetString(g,0,8)!="EFI PART")continue;
                    long table=L(g,72);uint n=U(g,80),stride=U(g,84);
                    if(n>4096||stride<128||stride>1024||table<2||table>m.Length/s-1)continue;
                    int len=checked((int)((n*stride+s-1)/s*s));
                    if(len>m.Length-table*s)continue;
                    var all=m.Read(table*s,len);
                    for(int j=0;j<n;j++){
                        int k=(int)(j*stride);long a=L(all,k+32),z=L(all,k+40);
                        if(a>1&&z>=a&&z<m.Length/s)add(a,z-a+1,s,"GPT");
                    }
                }else if(U(boot,i+8)>0)add(U(boot,i+8),U(boot,i+12),s,"MBR "+type.ToString("X2"));
            }
        }
        if(list.Count==0)add(0,m.Length/m.Sector,m.Sector,"RAW");
        foreach(var p in list){
            try{if(!p.Type.Contains("exFAT")&&(Mark(m.Read(p.Start,p.Sector))||Mark(m.Read(p.Start+12*p.Sector,p.Sector))))p.Type+=" · exFAT";}catch(BadRead){}
        }
        return list.OrderByDescending(p=>p.Type.Contains("exFAT")).ToList();
    }
    static bool LayoutOk(byte[] b,int s,long n){
        if(b==null||!Mark(b)||W(b,510)!=0xaa55||b[108]<9||b[108]>12||(1<<b[108])!=s||
            b[109]+b[108]>25||b[110]<1||b[110]>2||L(b,72)<24||L(b,72)>n/s||
            U(b,80)<24||U(b,84)*1L*s<4L*(U(b,92)+2L)||U(b,88)<U(b,80)+U(b,84)*1L*b[110]||
            U(b,92)==0||U(b,92)>0xfffffff5||U(b,88)+((long)U(b,92)<<b[109])>L(b,72)||
            U(b,96)<2||U(b,96)>U(b,92)+1)return false;
        return true;
    }
    static bool BootOk(byte[] b,int s,long n){
        if(!LayoutOk(b,s,n))return false;
        uint sum=0;
        for(int i=0;i<11*s;i++)if(i!=106&&i!=107&&i!=112)sum=unchecked(((sum>>1)|(sum<<31))+b[i]);
        for(int i=11*s;i<12*s;i+=4)if(U(b,i)!=sum)return false;
        return true;
    }
    // Recovery-only heuristic. A bad checksum never makes a mountable boot record.
    bool Evidence(byte[] b,Part p){
        if(!LayoutOk(b,p.Sector,p.Length)||L(b,72)!=p.Length/p.Sector||
            L(b,64)!=p.Start/p.Sector||W(b,104)!=256||b[110]!=1){
            if(b!=null)Report.Add($"Check: layout={LayoutOk(b,p.Sector,p.Length)} length={L(b,72)}/{p.Length/p.Sector} offset={L(b,64)}/{p.Start/p.Sector} version={W(b,104)} fats={b[110]}");
            return false;
        }
        long offset=p.Start+(U(b,88)+((U(b,96)-2L)<<b[109]))*p.Sector;
        var page=media.Read(offset,Math.Min(p.Sector<<b[109],131072));
        bool map=false,up=false;int files=0;
        for(int i=0;i<page.Length&&page[i]!=0;i+=32){
            var id=U(page,i+20);
            if(id<2||id>U(b,92)+1)continue;
            if(page[i]==129&&L(page,i+24)==(U(b,92)+7L)/8)map=true;
            if(page[i]==130&&L(page,i+24)>0&&L(page,i+24)<=131072)up=true;
        }
        for(int i=0;i+96<=page.Length&&page[i]!=0;i+=32){
            int bytes=32*(page[i+1]+1);
            if(page[i]!=133||bytes<96||bytes>1056||i+bytes>page.Length||page[i+32]!=192||page[i+64]!=193)continue;
            if(Checksum(page.Skip(i).Take(bytes).ToArray(),false)==W(page,i+2))files++;
        }
        Report.Add($"Check: LBA {offset/p.Sector} bitmap={map} upcase={up} entries={files}");
        return map&&up&&files>=2;
    }
    public ExFat(IBlockSource src,Part p){
        media=src;Volume=p;Sector=p.Sector;
        byte[] a=null,b=null;
        try{a=src.Read(p.Start,12*Sector);}catch(BadRead){}
        try{b=src.Read(p.Start+12*Sector,12*Sector);}catch(BadRead){}
        bool main=BootOk(a,Sector,p.Length),backup=BootOk(b,Sector,p.Length);
        Report.Add("主引导 / Main boot  "+(main?"OK":"INVALID")+"     备份 / Backup  "+(backup?"OK":"INVALID"));
        bool salvage=!main&&!backup;
        var data=main?a:b;
        if(salvage){
            data=Evidence(a,p)?a:Evidence(b,p)?b:null;
            if(data==null)throw new InvalidDataException("主备引导区均无法验证 / No reliable exFAT layout. "+p+"\r\n"+String.Join("\r\n",Report));
            Warn("推断布局，仅供恢复。主备校验失败，已交叉验证分区、根文件夹及位图 / Inferred layout: both boots invalid");
        }
        if(main&&backup&&Enumerable.Range(64,48).Any(x=>x!=106&&x!=107&&a[x]!=b[x]))
            Warn("主备参数不一致 / Boot regions differ");
        Unit=Sector<<data[109];Count=U(data,92);RootId=U(data,96);
        int index=main&&data[110]==2?data[106]&1:0;
        if(!main&&data[110]==2)throw new InvalidDataException("Active FAT unknown");
        fat=p.Start+((long)U(data,80)+index*(long)U(data,84))*Sector;
        heap=p.Start+(long)U(data,88)*Sector;
        Identity=Blocks.Key(src.Identity+"|"+p.Start+"|"+Blocks.Hash(data));
        Report.Add($"扇区 / Sector  {Sector} B    簇 / Cluster  {Unit:N0} B    Root #{RootId}    FAT ×{data[110]}");
        if(main&&(data[106]&6)!=0)Warn("卷状态标记 / Volume flags 0x"+data[106].ToString("X2"));
        var root=src.Read(Offset(RootId),Math.Min(Unit,4194304));
        for(int i=0;i<root.Length&&root[i]!=0;i+=32)if(root[i]==129&&(root[i+1]&1)==index){
            uint id=U(root,i+20);long size=L(root,i+24);
            if(ValidId(id)&&size>=(Count+7L)/8&&size<=33554432){
                try{
                    var map=new byte[(int)size];int pos=0;var seen=new HashSet<uint>();
                    while(pos<size&&ValidId(id)&&seen.Add(id)){
                        int n=Math.Min(Math.Min(Unit,map.Length-pos),4194304);
                        var page=src.Read(Offset(id),Align(n));Buffer.BlockCopy(page,0,map,pos,n);pos+=n;
                        if(pos<size){if(Unit>4194304)break;id=Next(id);}
                    }
                    if(pos==size){
                        bitmap=map;long used=0;
                        for(uint c=2;c<=Count+1;c++)if(Busy(c))used++;
                        Allocated=used*Unit;Report.Add($"位图 / Allocation bitmap  {Allocated/1073741824.0:0.###} GiB");
                    }
                }catch(BadRead e){Warn(e.Message);}
            }break;
        }
        if(bitmap==null)Warn("分配位图不可用 / Allocation bitmap unavailable");
    }
    public void Warn(string s){Warnings++;if(Report.Count<1000)Report.Add("! "+s);}
    public int Align(int n)=>(n+Sector-1)/Sector*Sector;
    bool Busy(uint c)=>bitmap!=null&&(bitmap[(c-2)/8]&(1<<((int)(c-2)&7)))!=0;
    bool ValidId(uint c)=>c>=2&&c<=Count+1;
    public long Offset(uint c){
        if(!ValidId(c))throw new InvalidDataException("Cluster out of range");
        return heap+(long)(c-2)*Unit;
    }
    uint Next(uint c){
        long page=fat+((long)c*4/Sector)*Sector;byte[] b;
        if(!pages.TryGetValue(page,out b)){
            if(pages.Count>=4096)pages.Clear();
            pages[page]=b=media.Read(page,Sector);
        }
        return U(b,(int)(c*4L%Sector));
    }
    public IEnumerable<uint> Chain(Entry e){
        uint c=e.Cluster;var seen=new HashSet<uint>();
        long limit=e==Root?Math.Min(Count,268435456L/Unit):(e.Size+Unit-1)/Unit;
        for(long j=0;j<limit;j++){
            if(!ValidId(c)||!seen.Add(c))throw new InvalidDataException("簇链断裂或循环 / Broken or cyclic chain");
            if(e.Deleted&&(bitmap==null||Busy(c)||active.Contains(c)))throw new InvalidDataException("已重新分配或未知 / Reused or unknown cluster");
            yield return c;
            if(j+1==limit&&e!=Root)yield break;
            c=e.Contiguous?c+1:Next(c);
            if(e==Root&&c==End)yield break;
        }
        if(e==Root&&c!=End)throw new InvalidDataException("Root too large");
    }
    static ushort Checksum(byte[] v,bool deleted){
        ushort n=0;
        for(int i=0;i<v.Length;i++)if(i!=2&&i!=3)
            n=unchecked((ushort)(((n>>1)|(n<<15))+(v[i]|(deleted&&i%32==0?128:0))));
        return n;
    }
    static readonly UnicodeEncoding Utf16=new UnicodeEncoding(false,false,true);
    Entry Parse(byte[] buf,Entry parent){
        bool del=buf[0]==5;
        if(Checksum(buf,del)!=W(buf,2)||buf[32]!=(del?64:192))return null;
        int chars=buf[35],num=(chars+14)/15;
        if(chars==0||num>buf[1]-1)return null;
        var raw=new byte[30*num];
        for(int i=0;i<num;i++){
            if(buf[64+i*32]!=(del?65:193))return null;
            Buffer.BlockCopy(buf,66+i*32,raw,30*i,30);
        }
        string name;
        try{name=Utf16.GetString(raw,0,chars*2);}catch(DecoderFallbackException){return null;}
        if(name=="."||name==".."||name.IndexOfAny(new[]{'/','\\','\0'})>=0)return null;
        var e=new Entry{Name=name,Cluster=U(buf,52),Size=L(buf,56),Valid=L(buf,40),Contiguous=(buf[33]&2)!=0,
            Directory=(buf[4]&16)!=0,Deleted=parent.Deleted||del,PathInSource=parent.PathInSource+"/"+name};
        if(e.Size<0||e.Valid<0||e.Valid>e.Size||e.Size>(long)Count*Unit||
            (e.Size>0&&!ValidId(e.Cluster))||(e.Directory&&(e.Size<32||e.Size>268435456||e.Size%Unit!=0))||
            (e.Contiguous&&e.Size>0&&e.Cluster+(e.Size+Unit-1)/Unit>Count+2L))return null;
        int dt=W(buf,14),tm=W(buf,12);
        try{e.Time=new DateTime(1980+(dt>>9),(dt>>5)&15,dt&31,tm>>11,(tm>>5)&63,(tm&31)*2);}catch(ArgumentException){}
        return e;
    }
    void Problem(Entry e,string msg){
        e.Suspect=true;e.Issue=msg; Warn(e.PathInSource+"  "+msg);
    }
    void Inspect(Entry e,CancellationToken ct){
        var group=new List<byte>(640); int left=0;
        foreach(uint c in Chain(e)){
            ct.ThrowIfCancellationRequested();
            if(!e.Deleted){
                if(active.Count>=4000000)throw new InvalidDataException("Limit: 4M allocated clusters");
                if(!active.Add(c))throw new InvalidDataException("重叠簇 / Shared cluster "+c);
                if(bitmap!=null&&!Busy(c)&&!e.Suspect)Problem(e,"分配位图冲突 / Bitmap conflict");
            }
            if(!e.Directory)continue;
            if(!visited.Add(c))throw new InvalidDataException("文件夹重复 / Repeated directory");
            for(int pos=0;pos<Unit;pos+=4194304){
                var page=media.Read(Offset(c)+pos,Math.Min(Unit-pos,4194304));
                for(int i=0;i<page.Length;i+=32){
                    byte kind=page[i];
                    if(left==0){
                        if(kind==0)return;
                        if(kind!=133&&kind!=5)continue;
                        if(page[i+1]<2||page[i+1]>32){Problem(e,"Invalid entry count");continue;}
                        left=page[i+1]+1;group.Clear();
                    }
                    for(int k=0;k<32;k++)group.Add(page[i+k]);
                    if(--left==0){
                        var child=Parse(group.ToArray(),e);
                        if(child==null){Problem(e,"跳过损坏记录 / Invalid directory entry #"+c);continue;}
                        if(++items>500000||child.PathInSource.Length>12000)throw new InvalidDataException("Index limit");
                        e.Children.Add(child);
                    }
                }
            }
        }
        if(left>0)Problem(e,"Truncated directory");
    }
    public void Index(CancellationToken ct,Action<int> progress){
        Root=new Entry{Name="USB",PathInSource="",Directory=true,Cluster=RootId};
        var pending=new Queue<Tuple<Entry,int>>();var trash=new Queue<Tuple<Entry,int>>();
        pending.Enqueue(Tuple.Create(Root,0));
        int done=0;
        while(pending.Count+trash.Count>0){
            ct.ThrowIfCancellationRequested();
            var pair=(pending.Count>0?pending:trash).Dequeue();var e=pair.Item1;
            if(pair.Item2>96||items>500000){Problem(e,"Limit");continue;}
            try{Inspect(e,ct);}
            catch(BadRead ex){Problem(e,ex.Message);}
            catch(InvalidDataException ex){Problem(e,ex.Message);}
            foreach(var child in e.Children)(child.Deleted?trash:pending).Enqueue(Tuple.Create(child,pair.Item2+1));
            if(++done%128==0)progress(items);
        }
        Report.Add($"记录 / Entries  {items:N0}     异常 / Alerts  {Warnings:N0}");
        progress(items);
    }
}
