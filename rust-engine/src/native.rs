//! Windows 11 native copy experiment for private fixtures only.
use super::{check,io,File};
use std::{ffi::c_void,mem::size_of,os::windows::io::{AsRawHandle,FromRawHandle},ptr::{null,null_mut}};
type Handle=*mut c_void;
#[repr(C)]
struct Name { len:u16, cap:u16, text:*const u16 }
#[repr(C)]
struct Attributes {
    len:u32, parent:Handle, name:*const Name, flags:u32, security:Handle, qos:Handle,
}
#[repr(C)]
#[derive(Default)]
struct ResultBlock { status:usize, transferred:usize }
#[repr(C)]
struct Extra { intent:u64, ea:Handle, len:u32, keys:Handle }
type CopyChunk=unsafe extern "system" fn(Handle,Handle,Handle,*mut ResultBlock,u32,
    *const i64,*const i64,*const u32,*const u32,u32)->i32;
#[link(name="ntdll")]
extern "system" {
    fn NtCreateFile(out:*mut Handle,access:u32,obj:*const Attributes,result:*mut ResultBlock,
        size:*const i64,attrs:u32,share:u32,disposition:u32,options:u32,extra:*const Extra,len:u32)->i32;
    fn RtlNtStatusToDosError(code:i32)->u32;
}
#[link(name="kernel32")]
extern "system" {
    fn GetModuleHandleW(name:*const u16)->Handle;
    fn GetProcAddress(module:Handle,name:*const u8)->*const c_void;
}
#[derive(Clone,Copy)]
pub struct KernelCopy(CopyChunk,bool);
impl KernelCopy {
    pub fn without_preallocation(self)->Self { Self(self.0,false) }
    pub fn load()->io::Result<Self>{
        let dll:Vec<_>="ntdll.dll\0".encode_utf16().collect();
        // ntdll remains loaded throughout process lifetime.
        let module=unsafe{GetModuleHandleW(dll.as_ptr())};
        check(!module.is_null())?;
        let entry=unsafe{GetProcAddress(module,b"NtCopyFileChunk\0".as_ptr())};
        if entry.is_null(){return Err(io::ErrorKind::Unsupported.into());}
        Ok(Self(unsafe{std::mem::transmute::<*const c_void,CopyChunk>(entry)},true))
    }
    pub fn open(self,parent:&File,leaf:&str,allocation:Option<i64>)->io::Result<File>{
        check(!leaf.is_empty()&&leaf!="."&&leaf!=".."&&!leaf.contains(['\\','/',':','\0']))?;
        let text:Vec<_>=leaf.encode_utf16().chain(Some(0)).collect();
        check(text.len()<=256)?;
        let cap=(2*text.len()) as u16;
        let name=Name{len:cap-2,cap,text:text.as_ptr()};
        let obj=Attributes{len:size_of::<Attributes>() as u32,parent:parent.as_raw_handle(),
            name:&name,flags:0,security:null_mut(),qos:null_mut()};
        let create=allocation.is_some();
        // Change only AllocationSize; never change exclusive FILE_CREATE.
        let allocation=allocation.filter(|_|self.1);
        let extra=Extra{intent:if create{2}else{1},ea:null_mut(),len:0,keys:null_mut()};
        let mut raw=null_mut();
        let mut result=ResultBlock::default();
        // Synchronous, non-directory, open reparse point, extended copy intent.
        // Source: read sharing only. Destination: exclusive FILE_CREATE.
        let status=unsafe{NtCreateFile(&mut raw,if create{0x120196}else{0x120089},&obj,&mut result,
            allocation.as_ref().map_or(null(),|n|n as *const i64),if create{0x80}else{0},
            if create{0}else{1},if create{2}else{1},0x10200060,&extra,size_of::<Extra>() as u32)};
        if status!=0{return Err(io::Error::from_raw_os_error(unsafe{RtlNtStatusToDosError(status)} as i32));}
        check(!raw.is_null()&&raw as isize != -1)?;
        Ok(unsafe{File::from_raw_handle(raw)})
    }
    pub fn copy(self,src:&File,dst:&File,size:u64)->io::Result<()>{
        let mut offset=0i64;
        while offset<size as i64 {
            let count=(size-offset as u64).min(4*1024*1024) as u32;
            let mut result=ResultBlock::default();
            // Both handles are synchronous and live until the call completes.
            let status=unsafe{(self.0)(src.as_raw_handle(),dst.as_raw_handle(),null_mut(),
                &mut result,count,&offset,&offset,null(),null(),0)};
            if status!=0 || result.status!=0 || result.transferred!=count as usize {
                return Err(io::Error::other(format!("incomplete chunk: {status:x}, {} of {count}",result.transferred)));
            }
            offset+=count as i64;
        }
        Ok(())
    }
}
