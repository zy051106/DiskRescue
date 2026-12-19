//! Windows overlapped I/O. Each lane services up to four independent files.
//! A packet owns the job between submission and dequeue, including both locks.
use super::{check,io,Ready,Times,Instant,Duration};
use std::{ffi::c_void,os::windows::io::{AsRawHandle,FromRawHandle,OwnedHandle},ptr::null_mut};
type Handle=*mut c_void;
#[repr(C)]
#[derive(Default)]
struct Overlapped {
    internal:usize, high:usize, offset:u32, offset_high:u32, event:Handle,
}
#[link(name="kernel32")]
extern "system" {
    fn CreateIoCompletionPort(file:Handle,port:Handle,key:usize,threads:u32)->Handle;
    fn GetQueuedCompletionStatus(port:Handle,n:*mut u32,key:*mut usize,op:*mut *mut Overlapped,ms:u32)->i32;
    fn ReadFile(file:Handle,data:*mut u8,count:u32,n:*mut u32,op:*mut Overlapped)->i32;
    fn WriteFile(file:Handle,data:*const u8,count:u32,n:*mut u32,op:*mut Overlapped)->i32;
}
#[repr(C)]
struct Packet {
    // Must remain first: completion gives us this field's address.
    op:Overlapped,
    job:Ready,
    buffer:Vec<u8>,
    offset:u64,
    writing:bool,
    count:u32,
}
fn submit(mut packet:Box<Packet>)->io::Result<()> {
    packet.op=Overlapped{offset:packet.offset as u32,offset_high:(packet.offset>>32) as u32,..Default::default()};
    packet.count=(packet.job.size-packet.offset).min(packet.buffer.len() as u64) as u32;
    let count=packet.count;
    let data=packet.buffer.as_mut_ptr();
    let writing=packet.writing;
    let file=if writing{&packet.job.output}else{&packet.job.guard}.as_raw_handle();
    let raw=Box::into_raw(packet);
    // Only this lane dequeues the packet. Even synchronous success on
    // these overlapped handles posts a completion; never free it early.
    let ok=unsafe {
        if writing { WriteFile(file,data,count,null_mut(),raw.cast()) }
        else { ReadFile(file,data,count,null_mut(),raw.cast()) }
    };
    if ok==0 {
        let err=io::Error::last_os_error();
        if err.raw_os_error()!=Some(997) {
            unsafe{drop(Box::from_raw(raw))};
            return Err(err);
        }
    }
    Ok(())
}
fn associate(port:Handle,job:&Ready)->io::Result<()> {
    for file in [&job.guard,&job.output] {
        if unsafe{CreateIoCompletionPort(file.as_raw_handle(),port,0,1)}.is_null(){
            return Err(io::Error::last_os_error());
        }
    }
    Ok(())
}
pub fn lane(next:&impl Fn(&mut Times)->io::Result<Option<Ready>>)->io::Result<Times>{
    let raw=unsafe{CreateIoCompletionPort(-1isize as Handle,null_mut(),0,1)};
    if raw.is_null(){return Err(io::Error::last_os_error());}
    let port=unsafe{OwnedHandle::from_raw_handle(raw)};
    let mut times=[Duration::ZERO;8];
    let mut buffers=Vec::new();
    let mut pending=0usize;
    let mut failure=None;
    let mut exhausted=false;
    loop {
        while pending<4 && !exhausted && failure.is_none(){
            let job=match next(&mut times){
                Ok(Some(j))=>j,
                Ok(None)=>{exhausted=true;break;}
                Err(e)=>{failure=Some(e);break;}
            };
            if job.size==0 {
                if let Err(e)=job.output.set_modified(job.modified){failure=Some(e);}
                continue;
            }
            let start=Instant::now();
            let result=associate(port.as_raw_handle(),&job).and_then(|_|{
                let buffer=buffers.pop().unwrap_or_else(||vec![0u8;512*1024]);
                submit(Box::new(Packet{op:Default::default(),job,buffer,offset:0,writing:false,count:0}))
            });
            times[3]+=start.elapsed();
            match result{Ok(())=>pending+=1,Err(e)=>failure=Some(e)}
        }
        if pending==0 {break;}
        let mut op=null_mut();
        let mut n=0;
        let mut key=0;
        let start=Instant::now();
        let ok=unsafe{GetQueuedCompletionStatus(port.as_raw_handle(),&mut n,&mut key,&mut op,u32::MAX)};
        let error=(ok==0).then(io::Error::last_os_error);
        times[7]+=start.elapsed();
        // Null means no packet was dequeued. Never reclaim outstanding raw
        // buffers on a port failure; the isolated worker must exit unpublished.
        if op.is_null(){return Err(error.unwrap_or(io::ErrorKind::Other.into()));}
        pending-=1;
        let mut p=unsafe{Box::from_raw(op.cast::<Packet>())};
        if failure.is_some(){continue;} // drain other outstanding operations
        if let Some(e)=error {failure=Some(e);continue;}
        if let Err(e)=check(n==p.count && n!=0){failure=Some(e);continue;}
        let start=Instant::now();
        if p.writing {
            p.offset+=n as u64;
            if p.offset==p.job.size {
                if let Err(e)=p.job.output.set_modified(p.job.modified){failure=Some(e);}
                buffers.push(p.buffer);
                drop(p.job);
                times[5]+=start.elapsed();
                continue;
            }
        }
        p.writing=!p.writing;
        let index=if p.writing{4}else{3};
        match submit(p){Ok(())=>pending+=1,Err(e)=>failure=Some(e)}
        times[index]+=start.elapsed();
    }
    failure.map_or(Ok(times),Err)
}
