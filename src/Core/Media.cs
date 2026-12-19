using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.IO.Pipes;
using System.Management;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Diagnostics;
using System.Text;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.ComponentModel;

interface IBlockSource:IDisposable {
    long Length {get;}
    int Sector {get;}
    int Disk {get;}
    string Identity {get;}
    byte[] Read(long offset,int length);
}
class Gone:IOException {public Gone(string m):base(m){}}
class BadRead:IOException {public BadRead(string m):base(m){}}
static class Blocks {
    public static void Check(long total,long off,int n){
        if(off<0 || n<0 || n>4194304 || off>total-n) throw new InvalidDataException("Invalid read range");
    }
    public static string Hash(byte[] b){using(var sha=SHA256.Create())return Hex(sha.ComputeHash(b));}
    public static string Key(string s)=>Hash(Encoding.UTF8.GetBytes(s));
    public static string Hex(byte[] b)=>BitConverter.ToString(b).Replace("-","");
    public static byte[] Exact(BinaryReader r,int n){
        var b=r.ReadBytes(n); if(b.Length!=n)throw new Gone("Short read / 读取中断");return b;
    }
}
sealed class ImageSource:IBlockSource {
    readonly FileStream file;
    public long Length=>file.Length;
    public int Sector{get;private set;}
    public int Disk=>-1;
    public string Identity{get;private set;}
    public ImageSource(string path,int sector=512){
        Sector=sector;
        file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        try{
            if(Length<512)throw new InvalidDataException("Image too small");
            Identity=Blocks.Key(Path.GetFullPath(path)+":"+Length+":"+File.GetLastWriteTimeUtc(path).Ticks+":"+Blocks.Hash(Read(0,(int)Math.Min(Length,65536))));
        }catch{Dispose();throw;}
    }
    public byte[] Read(long off,int n){
        Blocks.Check(Length,off,n); file.Position=off;
        var b=new byte[n]; int pos=0;
        while(pos<n){int k=file.Read(b,pos,n-pos);if(k<=0)throw new Gone("Image truncated");pos+=k;}return b;
    }
    public void Dispose()=>file.Dispose();
}
sealed class Usb {
    public int Number, Sector;
    public long Length;
    public string Name,Id;
    public override string ToString()=>$"USB  {Number}    {Name.Trim()}     {Length/1073741824.0:0.##} GiB";
    public static List<Usb> All(){
        var list=new List<Usb>();
        using(var query=new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage",
          "SELECT Number,FriendlyName,Size,LogicalSectorSize,SerialNumber,UniqueId,BusType,IsBoot,IsSystem,IsOffline FROM MSFT_Disk WHERE BusType = 7"))
        using(var results=query.Get()){
            foreach(ManagementObject d in results)using(d){
                if(!false.Equals(d["IsBoot"])||!false.Equals(d["IsSystem"])||!false.Equals(d["IsOffline"])) continue;
                var u=new Usb{Number=Convert.ToInt32(d["Number"]),Name=Convert.ToString(d["FriendlyName"]),
                    Length=Convert.ToInt64(d["Size"]),Sector=Convert.ToInt32(d["LogicalSectorSize"])};
                if(u.Length<512 || (u.Sector!=512 && u.Sector!=4096))continue;
                u.Id=Blocks.Key(u.Number+"|"+u.Name+"|"+u.Length+"|"+d["SerialNumber"]+"|"+d["UniqueId"]);
                list.Add(u);
            }
        }return list;
    }
}
static class Native {
#if TRANSFER_PREVIEW
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetOverlappedResult(SafeFileHandle h,IntPtr request,out int transferred,bool wait);
    public static SafeFileHandle NewQueuedOutput(string path,long reserve,bool direct=false){
        // Private OVERLAPPED handle, never registered with FileStream's completion port.
        var file=CreateFileW(path,0x40000000,0,IntPtr.Zero,1,direct?0x60000000u:0x48000000u,IntPtr.Zero);
        if(file.IsInvalid){
            int code=Marshal.GetLastWin32Error();file.Dispose();
            throw new IOException(new Win32Exception(code).Message,unchecked((int)0x80070000)|code);
        }
        if(reserve>0)SetFileInformationByHandle(file,5,ref reserve,8);
        return file;
    }
    public sealed class WriteSlot:IDisposable {
        readonly SafeFileHandle file;
        readonly System.Threading.ManualResetEvent done=new System.Threading.ManualResetEvent(false);
        readonly IntPtr request=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(System.Threading.NativeOverlapped)));
        GCHandle pin;
        readonly IntPtr aligned;
        int pending;
        public readonly byte[] Data;
        public WriteSlot(SafeFileHandle handle,byte[] bytes,bool direct=false){
            file=handle;Data=bytes;
            try{
                if(direct){
                    aligned=VirtualAlloc(IntPtr.Zero,(UIntPtr)(uint)bytes.Length,0x3000,4);
                    if(aligned==IntPtr.Zero)throw new OutOfMemoryException();
                }else pin=GCHandle.Alloc(bytes,GCHandleType.Pinned);
            }catch{Marshal.FreeHGlobal(request);done.Dispose();throw;}
        }
        public void Submit(long offset,int count){
            if(pending!=0||count<=0||count>Data.Length)throw new InvalidOperationException();
            done.Reset();
            var ov=new System.Threading.NativeOverlapped{OffsetLow=unchecked((int)offset),
                OffsetHigh=(int)(offset>>32),EventHandle=done.SafeWaitHandle.DangerousGetHandle()};
            Marshal.StructureToPtr(ov,request,false);
            if(aligned!=IntPtr.Zero)Marshal.Copy(Data,0,aligned,count);
            if(!WriteFile(file,aligned!=IntPtr.Zero?aligned:pin.AddrOfPinnedObject(),count,out _,request)){
                int code=Marshal.GetLastWin32Error();
                if(code!=997)throw new IOException(new Win32Exception(code).Message,unchecked((int)0x80070000)|code);
            }
            pending=count;
        }
        public void Drain(){
            if(pending==0)return;
            int expected=pending;
            bool ok=GetOverlappedResult(file,request,out int written,true);
            pending=0;
            if(!ok){
                int code=Marshal.GetLastWin32Error();
                throw new IOException(new Win32Exception(code).Message,unchecked((int)0x80070000)|code);
            }
            if(written!=expected)throw new IOException("Incomplete queued write");
        }
        public void Dispose(){
            try{Drain();}finally{
                if(aligned!=IntPtr.Zero)VirtualFree(aligned,UIntPtr.Zero,0x8000);
                else pin.Free();
                Marshal.FreeHGlobal(request);done.Dispose();
            }
        }
    }
#endif
    [StructLayout(LayoutKind.Sequential)]
    struct HandleInfo {
        public uint Attributes,CreatedLow,CreatedHigh,AccessLow,AccessHigh,WriteLow,WriteHigh;
        public uint Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle handle,out HandleInfo info);
    const uint OpenExisting=3,OpenReparse=0x200000,BackupSemantics=0x2000000;
    // Keep a read lock throughout the copy, including metadata validation.
    public static SafeFileHandle ReadLocked(string path,long length,long modified){
        return ReadLocked(path,length,modified,out _,false);
    }
    const uint NoBuffering=0x20000000;
    // Direct handles require aligned native reads; never attach a FileStream.
    public static SafeFileHandle ReadLocked(string path,long length,long modified,out long handleAt,bool direct,bool sequential=false,bool narrow=false){
        return ReadLocked(path,length,modified,out handleAt,direct,sequential,narrow,out _);
    }
    public static SafeFileHandle ReadLocked(string path,long length,long modified,out long handleAt,bool direct,bool sequential,bool narrow,out bool usedNarrow){
        usedNarrow=false;
        uint hint=direct?NoBuffering:sequential?0x08000000u:0u;
        // FILE_READ_DATA | FILE_READ_ATTRIBUTES | SYNCHRONIZE; still deny write/delete sharing.
        uint access=narrow&&direct?0x100081u:0x80000000u;
        var h=CreateFileW(path,access,1,IntPtr.Zero,OpenExisting,OpenReparse|hint,IntPtr.Zero);
        if(direct&&h.IsInvalid){
            int error=Marshal.GetLastWin32Error();
            if(error==1||error==50||error==87){
                h.Dispose();
                return ReadLocked(path,length,modified,out handleAt,false);
            }
        }
        handleAt=System.Diagnostics.Stopwatch.GetTimestamp();
        if(h.IsInvalid){
            int code=Marshal.GetLastWin32Error();h.Dispose();
            throw new IOException(new Win32Exception(code).Message,unchecked((int)0x80070000)|code);
        }
        var valid=ValidateRead(h,length,modified);
        usedNarrow=narrow&&direct;
        return valid;
    }
    static SafeFileHandle ValidateRead(SafeFileHandle h,long length,long modified){
        if(GetFileInformationByHandle(h,out HandleInfo i)&&
           (i.Attributes&(uint)(FileAttributes.Directory|FileAttributes.ReparsePoint))==0&&
           ((long)i.SizeHigh<<32|i.SizeLow)==length&&
           ((long)i.WriteHigh<<32|i.WriteLow)==modified-DateTime.FromFileTimeUtc(0).Ticks){
            return h;
        }
        h.Dispose();
        throw new IOException("Source changed / 来源已变更");
    }
    [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern bool CopyFileW(string source,string dest,bool failIfExists);
    public static void CopyNew(string source,string dest){
        if(CopyFileW(source,dest,true))return;
        int code=Marshal.GetLastWin32Error();
        throw new IOException(new Win32Exception(code).Message,unchecked((int)0x80070000)|code);
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetFileInformationByHandleEx(SafeFileHandle h,int kind,byte[] data,uint size);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern IntPtr VirtualAlloc(IntPtr address,UIntPtr size,uint allocation,uint protect);
    [DllImport("kernel32.dll")]
    static extern bool VirtualFree(IntPtr address,UIntPtr size,uint type);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool ReadFile(SafeFileHandle h,IntPtr data,int count,out int got,IntPtr ov);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool WriteFile(SafeFileHandle h,IntPtr data,int count,out int sent,IntPtr ov);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool SetFileTime(SafeFileHandle h,ref long created,IntPtr access,ref long modified);
    // Only ordinary NTFS files with one unnamed data stream. Never drop
    // Zone.Identifier, encrypted content or special attributes for speed.
    // One aligned allocation per concurrent reader, never shared while rented.
    internal sealed class AlignedPool:IDisposable {
        readonly System.Collections.Concurrent.ConcurrentBag<IntPtr> free=new System.Collections.Concurrent.ConcurrentBag<IntPtr>();
        public IntPtr Rent(){
            return free.TryTake(out var p)?p:VirtualAlloc(IntPtr.Zero,(UIntPtr)1048576u,0x3000,4);
        }
        public void Return(IntPtr p){free.Add(p);}
        public void Dispose(){while(free.TryTake(out var p))VirtualFree(p,UIntPtr.Zero,0x8000);}
    }
    [ThreadStatic] static byte[] streamInfo;
    [DllImport("kernel32.dll",SetLastError=true,EntryPoint="SetFileInformationByHandle")]
    static extern bool RenameHandle(SafeFileHandle handle,int kind,byte[] data,uint length);
    [ThreadStatic] static byte[] renameBuffer;
    static readonly Encoding renameEncoding=new UnicodeEncoding(false,false,true);
    public static bool TryPublish(SafeFileHandle output,string target){
        // FILE_RENAME_INFO: zero flags (never replace), NULL root, UTF-16 byte count.
        int offset=2*IntPtr.Size+4;
        int length=offset+target.Length*2+8;
        if(renameBuffer==null||renameBuffer.Length<length)renameBuffer=new byte[Math.Max(1024,length)];
        var payload=renameBuffer;
        int bytes=renameEncoding.GetBytes(target,0,target.Length,payload,offset);
        Array.Clear(payload,offset+bytes,8);
        BitConverter.GetBytes(bytes).CopyTo(payload,offset-4);
        return RenameHandle(output,3,payload,(uint)length);
    }
#if TRANSFER_PREVIEW
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern IntPtr GetModuleHandleW(string name);
    [DllImport("kernel32.dll",ExactSpelling=true)]
    static extern IntPtr GetProcAddress(IntPtr module,string name);
    internal static bool SupportsChunk(){
        var module=GetModuleHandleW("ntdll.dll");
        return module!=IntPtr.Zero&&GetProcAddress(module,"NtCopyFileChunk")!=IntPtr.Zero;
    }
    [DllImport("ntdll.dll")]
    static extern int NtCopyFileChunk(SafeFileHandle source,SafeFileHandle target,IntPtr signal,
        out OpenResult result,uint count,ref long from,ref long to,IntPtr sourceKey,IntPtr targetKey,uint flags);
    // Both handles synchronous. A sector-rounded request ends at the locked source EOF.
    static void CopyChunk(SafeFileHandle source,SafeFileHandle target,int aligned,int size){
        CopyRange(source,target,0,aligned,size);
    }
    internal static void CopyRange(SafeFileHandle source,SafeFileHandle target,long offset,int aligned,int size){
        long from=offset,to=offset;
        int status=NtCopyFileChunk(source,target,IntPtr.Zero,out var result,(uint)aligned,
            ref from,ref to,IntPtr.Zero,IntPtr.Zero,0);
        if(status!=0||result.Status!=IntPtr.Zero||result.Information.ToInt64()!=size)
            throw new IOException("Native chunk incomplete: "+status.ToString("X8"));
    }
#endif
    public sealed class ChunkStats {
        public long CreateTicks,DataTicks,FinishTicks,CloseTicks;
        public int RelativeCreates;
        public int Closed;
        // Completion order, not input order. Last bucket includes the tail of larger jobs.
        public long[] CloseByThousand=new long[10];
        public long[] CreateByThousand=new long[10];
        public void Completed(long create,long close){
            int group=Math.Min(9,(System.Threading.Interlocked.Increment(ref Closed)-1)/1000);
            System.Threading.Interlocked.Add(ref CloseTicks,close);
            System.Threading.Interlocked.Add(ref CloseByThousand[group],close);
            System.Threading.Interlocked.Add(ref CreateByThousand[group],create);
        }
    }
    public static bool TrySingleOpen(SafeFileHandle input,string dest,int size,AlignedPool pool=null,Action<SafeFileHandle> validated=null,bool chunk=false,IDisposable targetPins=null,ChunkStats timing=null){
        if(size<0||size>=1048576||!GetFileInformationByHandle(input,out HandleInfo info)||
           info.SizeHigh!=0||info.SizeLow!=size||
           (info.Attributes&~(uint)(FileAttributes.Archive|FileAttributes.Normal))!=0)return false;
        if(!OnlyData(input,size))return false;
        int aligned=(size+4095)&~4095;
#if !TRANSFER_PREVIEW
        chunk=false;
#endif
        var data=chunk?IntPtr.Zero:pool==null?VirtualAlloc(IntPtr.Zero,(UIntPtr)(uint)Math.Max(aligned,4096),0x3000,4):pool.Rent();
        if(!chunk&&data==IntPtr.Zero)return false;
        try{
            if(size!=0&&!chunk){
                if(!ReadFile(input,data,aligned,out int got,IntPtr.Zero)){
                    int error=Marshal.GetLastWin32Error();
                    if(error==87||error==50||error==1)return false;
                    throw new IOException(new Win32Exception(error).Message);
                }
                if(got!=size)throw new EndOfStreamException();
            }
            long start=timing==null?0:System.Diagnostics.Stopwatch.GetTimestamp(),closing=0,createTicks=0;
            SafeFileHandle relative=null;
#if TRANSFER_PREVIEW
            if(chunk&&targetPins!=null&&validated==null)
                relative=RelativeHandle(targetPins,Path.GetFileName(dest),true,true,true,size);
#endif
            using(var output=relative??CreateFileW(dest,validated==null?0x40000000u:0x40010000u,0,IntPtr.Zero,1,0x80,IntPtr.Zero)){
                if(output.IsInvalid){
                    int code=Marshal.GetLastWin32Error();
                    if(validated!=null&&code==5)return false;
                    throw new IOException(new Win32Exception(code).Message,unchecked((int)0x80070000)|code);
                }
                long opened=timing==null?0:System.Diagnostics.Stopwatch.GetTimestamp();
#if TRANSFER_PREVIEW
                if(size!=0&&chunk)CopyChunk(input,output,aligned,size);
#endif
                if(size!=0&&!chunk&&(!WriteFile(output,data,size,out int sent,IntPtr.Zero)||sent!=size))
                    throw new IOException("Incomplete native write");
                long written=timing==null?0:System.Diagnostics.Stopwatch.GetTimestamp();
                long created=((long)info.CreatedHigh<<32)|info.CreatedLow;
                long modified=((long)info.WriteHigh<<32)|info.WriteLow;
                if(!SetFileTime(output,ref created,IntPtr.Zero,ref modified)||
                   !GetFileInformationByHandle(output,out HandleInfo check)||check.SizeHigh!=0||check.SizeLow!=size)
                    throw new IOException("Native copy validation failed");
                if(validated!=null)validated(output);
                if(timing!=null){
                    createTicks=opened-start;
                    System.Threading.Interlocked.Add(ref timing.CreateTicks,createTicks);
                    System.Threading.Interlocked.Add(ref timing.DataTicks,written-opened);
                    if(relative!=null)System.Threading.Interlocked.Increment(ref timing.RelativeCreates);
                    closing=System.Diagnostics.Stopwatch.GetTimestamp();
                    System.Threading.Interlocked.Add(ref timing.FinishTicks,closing-written);
                }
            }
            if(timing!=null)timing.Completed(createTicks,System.Diagnostics.Stopwatch.GetTimestamp()-closing);
            return true;
        }finally{
            if(data!=IntPtr.Zero){
                if(pool==null)VirtualFree(data,UIntPtr.Zero,0x8000);
                else pool.Return(data);
            }
        }
    }
    static bool OnlyData(SafeFileHandle input,long size){
        var streams=streamInfo??(streamInfo=new byte[128]);
        return GetFileInformationByHandleEx(input,7,streams,(uint)streams.Length)&&
            BitConverter.ToInt32(streams,0)==0&&BitConverter.ToInt32(streams,4)==14&&
            BitConverter.ToInt64(streams,8)==size&&Encoding.Unicode.GetString(streams,24,14)=="::$DATA";
    }
    // Pin existing directories from root to leaf without following links.
    // If any lock is unavailable retain the original per-file checks.
    public static IDisposable PinDirectory(string path){
        var pins=new DirectoryPins();
        try{
            var parents=new Stack<string>();
            // Absolute drive roots are checked by the volume guard. Do not
            // restrict directory opens on the root of the whole drive.
            for(var d=new DirectoryInfo(path);d.Parent!=null;d=d.Parent)parents.Push(d.FullName);
            if(parents.Count==0)return null;
            foreach(string dir in parents){
                // FILE_LIST_DIRECTORY participates in Windows share checks;
                // a metadata-only handle would still allow rename.
                var h=CreateFileW(dir,0x81,1,IntPtr.Zero,OpenExisting,OpenReparse|BackupSemantics,IntPtr.Zero);
                pins.Add(h);
                if(h.IsInvalid||!GetFileInformationByHandle(h,out HandleInfo i)){pins.Dispose();return null;}
                if((i.Attributes&(uint)(FileAttributes.Directory|FileAttributes.ReparsePoint))!=(uint)FileAttributes.Directory)
                    throw new IOException("Unsafe directory / 不安全的文件夹");
            }
            return pins;
        }catch{pins.Dispose();throw;}
    }
    sealed class DirectoryPins:List<SafeFileHandle>,IDisposable {
        public void Dispose(){foreach(var h in this)h.Dispose();}
    }
#if TRANSFER_PREVIEW
    [StructLayout(LayoutKind.Sequential)]
    struct LeafName {public ushort Length,Capacity;public IntPtr Buffer;}
    [StructLayout(LayoutKind.Sequential)]
    struct OpenAttributes {
        public int Length;
        public IntPtr Parent,Name;
        public int Flags;
        public IntPtr Descriptor,Quality;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct OpenResult {public IntPtr Status,Information;}
    [DllImport("ntdll.dll")]
    static extern int NtOpenFile(out SafeFileHandle file,uint access,ref OpenAttributes attributes,
        out OpenResult result,uint share,uint options);
    [StructLayout(LayoutKind.Sequential)]
    struct ExtendedCreate {public long Flags;public IntPtr Ea;public uint EaSize;public IntPtr Keys;}
    [DllImport("ntdll.dll")]
    static extern int NtCreateFile(out SafeFileHandle file,uint access,ref OpenAttributes attributes,
        out OpenResult result,IntPtr allocation,uint fileAttributes,uint share,uint disposition,uint options,
        ref ExtendedCreate extra,uint extraSize);
    public static SafeFileHandle RelativeRead(IDisposable owner,string leaf,long size,long modified,out long at,bool copyIntent=false,bool buffered=false){
        var h=RelativeHandle(owner,leaf,copyIntent,buffered,false);
        at=System.Diagnostics.Stopwatch.GetTimestamp();
        return h==null?null:ValidateRead(h,size,modified);
    }
    internal static SafeFileHandle RelativeOutput(IDisposable owner,string leaf,long allocation){
        return RelativeHandle(owner,leaf,true,true,true,allocation);
    }
    [DllImport("ntdll.dll",EntryPoint="NtCreateFile")]
    static extern int CreateSized(out SafeFileHandle file,uint access,ref OpenAttributes attributes,
        out OpenResult result,ref long allocation,uint fileAttributes,uint share,uint disposition,uint options,
        ref ExtendedCreate extra,uint extraSize);
    static SafeFileHandle RelativeHandle(IDisposable owner,string leaf,bool copyIntent,bool buffered,bool create,long size=0){
        if(!(owner is DirectoryPins pins)||pins.Count==0||String.IsNullOrEmpty(leaf)||leaf.Length>255||
           leaf=="."||leaf==".."||leaf.IndexOfAny(new[]{'\\','/',':','\0'})>=0)return null;
        var parent=pins[pins.Count-1];
        bool held=false;
        IntPtr name=IntPtr.Zero,chars=IntPtr.Zero;
        try{
            parent.DangerousAddRef(ref held);
            chars=Marshal.StringToHGlobalUni(leaf);
            name=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(LeafName)));
            Marshal.StructureToPtr(new LeafName{Length=(ushort)(leaf.Length*2),Capacity=(ushort)(leaf.Length*2+2),Buffer=chars},name,false);
            var args=new OpenAttributes{Length=Marshal.SizeOf(typeof(OpenAttributes)),Parent=parent.DangerousGetHandle(),Name=name};
            // FILE_GENERIC_READ, FILE_SHARE_READ, synchronous non-directory,
            // no intermediate buffering, open the reparse point itself.
            SafeFileHandle h;
            // FILE_GENERIC_WRITE plus FILE_READ_ATTRIBUTES for post-copy validation.
            // Exclusive FILE_CREATE, never replace.
            var extra=new ExtendedCreate{Flags=create?2:1};
            int status=create?
                CreateSized(out h,0x120196,ref args,out _,ref size,0x80,0,2,0x10200060,ref extra,(uint)Marshal.SizeOf(typeof(ExtendedCreate))):
                copyIntent?
                NtCreateFile(out h,0x120089,ref args,out _,IntPtr.Zero,0,1,1,buffered?0x10200060u:0x10200068u,ref extra,(uint)Marshal.SizeOf(typeof(ExtendedCreate))):
                NtOpenFile(out h,0x120089,ref args,out _,1,0x200068);
            if(status!=0||h.IsInvalid){h.Dispose();return null;}
            return h;
        }finally{
            Marshal.FreeHGlobal(name);Marshal.FreeHGlobal(chars);
            if(held)parent.DangerousRelease();
        }
    }
#endif
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string name,uint access,uint share,IntPtr sa,uint disposition,uint flags,IntPtr template);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool DeviceIoControl(SafeFileHandle h,uint code,IntPtr input,int insz,byte[] buf,int len,out int got,IntPtr ov);
    [DllImport("kernel32.dll",SetLastError=true)]
    internal static extern bool SetFilePointerEx(SafeFileHandle h,long offset,out long actual,uint origin);
    [DllImport("kernel32.dll",SetLastError=true)]
    internal static extern bool ReadFile(SafeFileHandle h,byte[] b,int count,out int got,IntPtr ov);
    [DllImport("kernel32.dll",SetLastError=true)]
    internal static extern bool GetNamedPipeClientProcessId(SafePipeHandle h,out uint id);
    [DllImport("kernel32.dll",SetLastError=true)]
    internal static extern bool GetNamedPipeServerProcessId(SafePipeHandle h,out uint id);
    static SafeFileHandle Open(string name,uint access){
        var h=CreateFileW(name,access,3,IntPtr.Zero,3,0,IntPtr.Zero);
        if(h.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());return h;
    }
    static byte[] Query(SafeFileHandle h,uint code,int len){
        var b=new byte[len];int n;
        if(!DeviceIoControl(h,code,IntPtr.Zero,0,b,len,out n,IntPtr.Zero))throw new Win32Exception(Marshal.GetLastWin32Error());
        if(n<8)throw new IOException("Missing disk information");return b;
    }
    // Query the mounted volume, not the physical disk (no elevation).
    // StorageDeviceSeekPenaltyProperty, DEVICE_SEEK_PENALTY_DESCRIPTOR.
    public static bool? SeekPenalty(string root){
        using(var h=Open(@"\\.\"+root.Substring(0,2),0)){
            var request=new byte[12];request[0]=7;
            var result=new byte[12];
            if(!StorageQuery(h,0x2d1400,request,request.Length,result,result.Length,out int n,IntPtr.Zero)||n<9)return null;
            return result[8]!=0;
        }
    }
    [DllImport("kernel32.dll",EntryPoint="DeviceIoControl",SetLastError=true)]
    static extern bool StorageQuery(SafeFileHandle handle,uint code,byte[] query,int size,byte[] result,int capacity,out int n,IntPtr overlapped);
    // FileAllocationInfo reserves clusters without extending the logical file.
    // Unsupported filesystems can grow normally. Never use SetLength here:
    // resume treats the visible length as data that must be verified.
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool SetFileInformationByHandle(SafeFileHandle handle,int kind,ref long size,uint length);
    public static void Reserve(FileStream file,long size){
        SetFileInformationByHandle(file.SafeFileHandle,5,ref size,8);
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetFileTime(SafeFileHandle handle,IntPtr created,IntPtr accessed,out long modified);
    public static long Modified(FileStream file){
        if(!GetFileTime(file.SafeFileHandle,IntPtr.Zero,IntPtr.Zero,out long time))
            throw new IOException("Cannot read source timestamp");
        return DateTime.FromFileTimeUtc(time).Ticks;
    }
    public static int Number(string root){
        using(var h=Open(@"\\.\"+root.Substring(0,2),0)){
            var ext=Query(h,0x560000,65536);
            if(BitConverter.ToInt32(ext,0)!=1)throw new IOException("Multi-disk volume");
            return BitConverter.ToInt32(ext,8);
        }
    }
    public static void CheckVolume(string root,int source){
        using(var h=Open(@"\\.\"+root.Substring(0,2),0)){
            var ext=Query(h,0x560000,65536);
            int count=BitConverter.ToInt32(ext,0);
            if(count!=1 || BitConverter.ToInt32(ext,8)==source)throw new IOException("请选择另一块独立磁盘 / Choose a separate physical disk");
        }
    }
    public static SafeFileHandle ReadOnly(Usb u){
        var h=Open(@"\\.\PhysicalDrive"+u.Number,0x80000000);
        try{
            if(BitConverter.ToInt64(Query(h,0x7405c,8),0)!=u.Length || !Usb.All().Any(x=>x.Id==u.Id))
                throw new Gone("USB changed / 设备已改变");
            return h;
        }catch{h.Dispose();throw;}
    }
}
// The normal desktop process creates a private pipe. Only the verified USB reader may connect.
sealed class UsbSource:IBlockSource {
    readonly Usb device;
    NamedPipeServerStream pipe; BinaryReader input;BinaryWriter output;
    public long Length=>device.Length;
    public int Sector=>device.Sector;
    public int Disk=>device.Number;
    public string Identity=>device.Id;
    public UsbSource(Usb usb){
        device=usb;
        string token=Guid.NewGuid().ToString("N");
        var acl=new PipeSecurity();
        acl.SetAccessRuleProtection(true,false);
        acl.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User,PipeAccessRights.FullControl,System.Security.AccessControl.AccessControlType.Allow));
        pipe=new NamedPipeServerStream("DiskRescue"+token,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,65536,4096,acl);
        try {
            var wait=pipe.BeginWaitForConnection(null,null);
            var start=new ProcessStartInfo(System.Windows.Forms.Application.ExecutablePath,
              "--read-usb "+token+" "+Process.GetCurrentProcess().Id+" "+usb.Id){UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory};
            using(var child=Process.Start(start)){
                if(!wait.AsyncWaitHandle.WaitOne(20000))throw new Gone("USB reader timeout / 读盘组件超时");
                pipe.EndWaitForConnection(wait);
                uint pid;
                if(!Native.GetNamedPipeClientProcessId(pipe.SafePipeHandle,out pid)||pid!=child.Id)throw new UnauthorizedAccessException();
                input=new BinaryReader(pipe);output=new BinaryWriter(pipe);
                var hello=input.ReadString();
                if(hello!=device.Id)throw new IOException(hello);
            }
        }catch{Dispose();throw;}
    }
    public byte[] Read(long off,int n){
        Blocks.Check(Length,off,n);
        if(off%Sector!=0||n%Sector!=0)throw new InvalidDataException("Unaligned request");
        try{
            output.Write(off);output.Write(n);output.Flush();
            int k=input.ReadInt32();
            if(k==-1)throw new BadRead(input.ReadString());
            if(k==-2)throw new Gone(input.ReadString());
            if(k!=n)throw new Gone("USB short read");
            return Blocks.Exact(input,k);
        }catch(BadRead){throw;}catch(IOException e){throw new Gone(e.Message);}
    }
    public void Dispose(){pipe?.Dispose();}
    public static void Serve(string[] args){
        Guid token;int parent;
        if(args.Length!=4||!Guid.TryParseExact(args[1],"N",out token)||!int.TryParse(args[2],out parent))return;
        using(var c=new NamedPipeClientStream(".","DiskRescue"+token.ToString("N"),PipeDirection.InOut,PipeOptions.None,TokenImpersonationLevel.Identification)){
            c.Connect(10000);uint pid;
            if(!Native.GetNamedPipeServerProcessId(c.SafePipeHandle,out pid)||pid!=parent)return;
            using(var p=Process.GetProcessById(parent))
                if(!String.Equals(p.MainModule.FileName,System.Windows.Forms.Application.ExecutablePath,StringComparison.OrdinalIgnoreCase))return;
            var w=new BinaryWriter(c);var r=new BinaryReader(c);
            Usb u;SafeFileHandle h;
            try{
                u=Usb.All().Single(x=>x.Id==args[3]); h=Native.ReadOnly(u);
            }catch(Exception e){w.Write(e.Message);w.Flush();return;}
            using(h){
                w.Write(u.Id);w.Flush();
                while(c.IsConnected){
                    long off=r.ReadInt64();int size=r.ReadInt32();
                    Blocks.Check(u.Length,off,size);if(off%u.Sector!=0||size%u.Sector!=0)return;
                    var buf=new byte[size];long pos;int got;
                    if(!Native.SetFilePointerEx(h,off,out pos,0)||pos!=off) return;
                    bool ok=Native.ReadFile(h,buf,size,out got,IntPtr.Zero);
                    if(!ok||got!=size){
                        int code=ok?38:Marshal.GetLastWin32Error();
                        bool bad=code==23||code==1117||code==27||code==38;
                        w.Write(bad?-1:-2);w.Write("LBA "+off/u.Sector+"  "+new Win32Exception(code).Message);w.Flush();
                        if(!bad)return;
                    }else{w.Write(got);w.Write(buf);w.Flush();}
                }
            }
        }
    }
}
