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
    // This handle only denies writes/deletes and reads metadata. Never issue
    // data I/O on it: CopyFileW owns the separate buffered data handles.
    public static SafeFileHandle ReadLocked(string path,long length,long modified,out long handleAt,bool direct){
        var h=CreateFileW(path,0x80000000,1,IntPtr.Zero,OpenExisting,OpenReparse|(direct?NoBuffering:0),IntPtr.Zero);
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
                    throw new IOException("Unsafe directory / 不安全的目录");
            }
            return pins;
        }catch{pins.Dispose();throw;}
    }
    sealed class DirectoryPins:List<SafeFileHandle>,IDisposable {
        public void Dispose(){foreach(var h in this)h.Dispose();}
    }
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
