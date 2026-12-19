//! Windows-only synthetic benchmark worker. Never accepts arbitrary user trees.
use std::{env, fs::{self, File, OpenOptions}, io, path::{Path, PathBuf}, thread};
use std::os::windows::{ffi::OsStrExt, fs::{MetadataExt, OpenOptionsExt}};
use std::sync::atomic::{AtomicUsize, Ordering};

#[link(name="kernel32")]
extern "system" {
    fn MoveFileW(from:*const u16, to:*const u16)->i32;
}
fn check(ok:bool)->io::Result<()> {
    if ok { Ok(()) } else { Err(io::Error::new(io::ErrorKind::InvalidInput,"unexpected fixture or changed file")) }
}
fn wide(p:&Path)->Vec<u16>{p.as_os_str().encode_wide().chain(Some(0)).collect()}
fn win(ok:i32)->io::Result<()>{if ok==0 {Err(io::Error::last_os_error())}else{Ok(())}}
fn valid_path(p:&Path)->bool {
    p.to_str().and_then(|s|s.strip_prefix(r"C:\")).is_some_and(|s|
        s.split('\\').all(|part| !part.is_empty()&&!part.contains([':', '/', '\0'])&&!part.ends_with([' ','.'])))
}
fn safe_dir(p:&Path)->io::Result<Vec<File>>{
    let dirs:Vec<_>=p.ancestors().filter(|d|d.parent().is_some()).collect();
    dirs.into_iter().rev().map(pin).collect()
}
fn pin(p:&Path)->io::Result<File>{
    let handle=OpenOptions::new().access_mode(0x80).share_mode(3).custom_flags(0x02200000).open(p)?;
    let m=handle.metadata()?;
    check(m.is_dir()&&m.file_attributes()&1024==0)?;
    Ok(handle)
}
fn leaf(p:&Path)->io::Result<&str>{
    p.file_name().and_then(|x|x.to_str()).ok_or(io::ErrorKind::InvalidInput.into())
}
struct Entry { path:PathBuf, size:u64, time:u64 }
use std::io::{Read,Write};
use std::time::{Duration,Instant};
mod native;
mod iocp;
use native::KernelCopy;
use std::sync::Mutex;
type Times=[Duration;8];
struct Ready { guard:File, output:File, size:u64, modified:std::time::SystemTime }
struct CreateGate {
    available: Mutex<usize>,
    ready: std::sync::Condvar,
}
struct CreatePermit<'a>(&'a CreateGate);
impl CreateGate {
    fn four() -> Self {
        Self { available: Mutex::new(4), ready: std::sync::Condvar::new() }
    }
    fn enter(&self) -> CreatePermit<'_> {
        let mut slots = self.ready.wait_while(self.available.lock().unwrap(), |n| *n == 0).unwrap();
        *slots -= 1;
        CreatePermit(self)
    }
}
impl Drop for CreatePermit<'_> {
    fn drop(&mut self) {
        *self.0.available.lock().unwrap() += 1;
        self.0.ready.notify_one();
    }
}
fn prepare(item:&Entry, stage:&Path, times:&mut Times, gate:Option<&Mutex<()>>, limit:Option<&CreateGate>,
    kernel:Option<KernelCopy>,source:&File,target:&File,overlapped:bool)->io::Result<Ready>{
    let start=Instant::now();
    // Only aligned fixtures qualify for FILE_FLAG_NO_BUFFERING. Keep the
    // standard locked path for arbitrary tails or unsupported volumes.
    let direct=item.size>0 && item.size%4096==0;
    let open=|flags:u32|OpenOptions::new().read(true).share_mode(1)
        .custom_flags(0x00200000|flags).open(&item.path);
    let name=leaf(&item.path)?;
    let guard=if overlapped {open(0x40000000)?}
    else if let Some(k)=kernel { k.open(source,name,None)? } else if direct {
        match open(0x20000000) {
            Err(e) if matches!(e.raw_os_error(),Some(1|50|87))=>open(0)?,
            other=>other?,
        }
    } else {open(0)?};
    let acquired=Instant::now();
    let m=guard.metadata()?;
    check(m.is_file()&&m.file_attributes()&1024==0&&m.len()==item.size&&m.last_write_time()==item.time)?;
    let dst=stage.join(leaf(&item.path)?);
    let opened=Instant::now();
    let permit=gate.map(|g|g.lock()).transpose().map_err(|_|io::ErrorKind::Other)?;
    let slot=limit.map(CreateGate::enter);
    let admitted=Instant::now();
    let output=if let Some(k)=kernel { k.open(target,name,Some(item.size as i64))? }
        else {OpenOptions::new().write(true).create_new(true).share_mode(0)
            .custom_flags(if overlapped{0x40000000}else{0}).open(dst)?};
    let created=Instant::now();
    drop(permit);
    drop(slot);
    times[0]+=acquired-start;
    times[1]+=opened-acquired;
    times[2]+=created-admitted;
    times[6]+=admitted-opened;
    Ok(Ready{guard,output,size:item.size,modified:m.modified()?})
}
type CloseQueue=std::sync::mpsc::SyncSender<(File,File)>;
fn finish(job:Ready,buffer:&mut [u8],times:&mut Times,kernel:Option<KernelCopy>,closer:Option<&CloseQueue>)->io::Result<()>{
    let Ready{mut guard,mut output,size,modified}=job;
    let created=Instant::now();
    let mut left=size;
    let mut reads=Duration::ZERO;
    if let Some(k)=kernel {
        k.copy(&guard,&output,left)?;
        left=0;
    }
    while left>0 {
        let n=left.min(buffer.len() as u64) as usize;
        let before_read=Instant::now();
        guard.read_exact(&mut buffer[..n])?;
        reads+=before_read.elapsed();
        output.write_all(&buffer[..n])?;
        left-=n as u64;
    }
    output.set_modified(modified)?;
    let written=Instant::now();
    if let Some(queue)=closer {
        queue.send((output,guard)).map_err(|_|io::ErrorKind::BrokenPipe)?;
    } else {drop(output);drop(guard);}
    times[3]+=reads;
    times[4]+=(written-created).saturating_sub(reads);
    times[5]+=written.elapsed();
    Ok(())
}
#[derive(Clone,Copy,PartialEq)]
enum Schedule { Parallel, SerialCreate, Pipeline, Iocp, Lead, Deferred, Four }
use Schedule::*;
// Start one dominant file early without reordering the remaining directory.
fn lead(files:&mut [Entry]) {
    if let Some((index,_))=files.iter().enumerate().max_by_key(|(_,e)|e.size) {
        if files[index].size>=16*1024*1024 && files[index].size>files[0].size {
            files[..=index].rotate_right(1);
        }
    }
}
fn run_workers(src:&Path,out:&Path,workers:usize,kernel:Option<KernelCopy>,schedule:Schedule)->io::Result<()>{
    let entered=Instant::now();
    check(!matches!(schedule,Pipeline|Deferred) || (workers>=2 && kernel.is_some()))?;
    check(schedule!=Iocp || kernel.is_none())?;
    check((1..=32).contains(&workers))?;
    let base=src.parent().ok_or(io::ErrorKind::InvalidInput)?;
    let root=out.parent().ok_or(io::ErrorKind::InvalidInput)?;
    let token=leaf(base)?.strip_prefix("DiskRescueBench-").and_then(|x|x.strip_suffix("-src")).ok_or(io::ErrorKind::InvalidInput)?;
    check(token.len()==32&&token.bytes().all(|c|c.is_ascii_hexdigit())&&
        leaf(root)?==format!("DiskRescueBench-{token}-dst")&&base.parent()==root.parent()&&
        valid_path(src)&&valid_path(out))?;
    let digits=|x:&str| !x.is_empty()&&x.bytes().all(|c|c.is_ascii_digit());
    let output=leaf(out)?;
    check(leaf(src)?.strip_prefix("set-").and_then(|x|x.split_once('-')).is_some_and(|(a,b)|digits(a)&&digits(b))
        &&["Rust-","RustGrow-","RustSerial-","RustPipe-","RustIocp-","RustLead-","RustClose-","RustFour-"].iter().any(|prefix|output.strip_prefix(*prefix).is_some_and(digits)))?;
    let _src=safe_dir(src)?;
    let _root=safe_dir(out)?;
    let dest=out.join(leaf(src)?);
    check(!dest.try_exists()?)?;
    let mut files=Vec::new();
    for entry in fs::read_dir(src)?{
        let e=entry?;
        let path=e.path();
        let m=e.metadata()?;
        let n=leaf(&path)?.strip_prefix("fixture-").and_then(|x|x.strip_suffix(".bin")).and_then(|x|x.parse::<u32>().ok());
        check(n.is_some()&&m.is_file()&&m.file_attributes()&1024==0&&m.len()<=268435456&&files.len()<10000)?;
        files.push(Entry{path,size:m.len(),time:m.last_write_time()});
    }
    check(!files.is_empty())?;
    if schedule==Lead {lead(&mut files);}
    let stage=out.join("rust.partial");
    fs::create_dir(&stage)?;
    let stage_lock=pin(&stage)?;
    let next=AtomicUsize::new(0);
    let started=Instant::now();
    let large_done=AtomicUsize::new(0);
    let others_done=AtomicUsize::new(0);
    let mut totals=[Duration::ZERO;8];
    let gate=(schedule==SerialCreate).then(||Mutex::new(()));
    let limit=(schedule==Four).then(CreateGate::four);
    let prepare_next=|times:&mut Times|->io::Result<Option<Ready>>{
        files.get(next.fetch_add(1,Ordering::Relaxed)).map(|item|
            prepare(item,&stage,times,gate.as_ref(),limit.as_ref(),kernel,_src.last().unwrap(),&stage_lock,schedule==Iocp)).transpose()
    };
    thread::scope(|scope|->io::Result<()>{
        let jobs=if schedule==Iocp {
            (0..workers).map(|_|scope.spawn(||iocp::lane(&prepare_next))).collect::<Vec<_>>()
        } else if schedule==Pipeline {
            use std::sync::{Arc,mpsc::sync_channel};
            // Keep both exclusive output and deny-write source alive across handoff.
            let consumers=(workers/3).max(1);
            let (tx,rx)=sync_channel::<Ready>(workers);
            let rx=Arc::new(Mutex::new(rx));
            let mut jobs=Vec::new();
            for _ in 0..consumers {
                let rx=Arc::clone(&rx);
                jobs.push(scope.spawn(move ||->io::Result<Times>{
                    let mut times=[Duration::ZERO;8];
                    loop {
                        let start=Instant::now();
                        let result=rx.lock().map_err(|_|io::ErrorKind::Other)?.recv();
                        times[7]+=start.elapsed();
                        let Ok(job)=result else {break};
                        finish(job,&mut [],&mut times,kernel,None)?;
                    }
                    Ok(times)
                }));
            }
            drop(rx);
            for _ in consumers..workers {
                let sender=tx.clone();
                let next_job=&prepare_next;
                jobs.push(scope.spawn(move ||->io::Result<Times>{
                    let mut times=[Duration::ZERO;8];
                    while let Some(job)=next_job(&mut times)? {
                        let start=Instant::now();
                        sender.send(job).map_err(|_|io::ErrorKind::BrokenPipe)?;
                        times[6]+=start.elapsed();
                    }
                    Ok(times)
                }));
            }
            drop(tx);
            jobs
        } else {
        // Reserve one lane within the same thread budget. Only producers
        // own senders so an error cannot strand the receiver during join.
        let (tx,rx)=std::sync::mpsc::sync_channel::<(File,File)>(workers*2);
        let mut lanes=Vec::new();
        if schedule==Deferred {
            lanes.push(scope.spawn(move ||->io::Result<Times>{
                let mut times=[Duration::ZERO;8];
                for (dst,src) in rx {
                    let t=Instant::now();
                    drop(dst);
                    drop(src);
                    times[5]+=t.elapsed();
                }
                Ok(times)
            }));
        }
        for _ in lanes.len()..workers {
        let closer=(schedule==Deferred).then(||tx.clone());
        let prepare_next=&prepare_next;
        let (large_done,others_done)=(&large_done,&others_done);
        lanes.push(scope.spawn(move ||->io::Result<Times>{
            let mut times=[Duration::ZERO;8];
            let mut storage=Vec::new();
            let buffer=if kernel.is_some(){&mut [][..]}else{
                storage.resize(512*1024+4095,0u8);
                let offset=storage.as_ptr().align_offset(4096);
                &mut storage[offset..offset+512*1024]
            };
            while let Some(job)=prepare_next(&mut times)?{
                let large=job.size>=16*1024*1024;
                finish(job,buffer,&mut times,kernel,closer.as_ref())?;
                let clock=if large{&large_done}else{&others_done};
                clock.fetch_max(started.elapsed().as_millis() as usize,Ordering::Relaxed);
            }
            Ok(times)
        }));
        }
        drop(tx);
        lanes
        };
        for job in jobs {
            let times=job.join().map_err(|_|io::ErrorKind::Other)??;
            for (sum,t) in totals.iter_mut().zip(times) {*sum+=t;}
        }
        Ok(())
    })?;
    let copied=Instant::now();
    let mut expected=std::collections::HashMap::new();
    for f in &files {expected.insert(leaf(&f.path)?,f.size);}
    for entry in fs::read_dir(&stage)?{
        let e=entry?;
        let m=e.metadata()?;
        check(m.is_file()&&m.file_attributes()&1024==0&&expected.remove(leaf(&e.path())?)==Some(m.len()))?;
    }
    check(expected.is_empty())?;
    let checked=Instant::now();
    drop(stage_lock);
    // MoveFileW does not replace an existing destination.
    win(unsafe{MoveFileW(wide(&stage).as_ptr(),wide(&dest).as_ptr())})?;
    let published=Instant::now();
    let io_label=if schedule==Iocp{"attach+readSubmit/writeSubmit"}else if kernel.is_some(){"unused/chunk+mtime"}else{"read/write+mtime"};
    let tail=if matches!(schedule,Parallel|Lead){
        format!(" done-ms(large/rest)={}/{}",large_done.into_inner(),others_done.into_inner())
    }else{String::new()};
    let phases=[started-entered,copied-started,checked-copied,published-checked];
    println!("validated={} lane-ms(open/info/create/{io_label}/close/gate+send/receive)={}{tail} wall-us(setup/work/check/publish)={}",files.len(),
        totals.map(|t|t.as_millis().to_string()).join("/"),
        phases.map(|t|t.as_micros().to_string()).join("/"));
    Ok(())
}
fn main()->io::Result<()>{
    let args:Vec<_>=env::args_os().skip(1).map(PathBuf::from).collect();
    check((2..=4).contains(&args.len()))?;
    let kernel=match args.get(3).map(|a|a.to_str()) {
        Some(Some("kernel"|"serial"|"pipeline"|"lead"|"deferred"|"four"))=>Some(KernelCopy::load()?),
        Some(Some("grow"))=>Some(KernelCopy::load()?.without_preallocation()),
        Some(Some("aligned"|"iocp"))|None=>None,
        _=>return Err(io::ErrorKind::InvalidInput.into()),
    };
    let workers=match args.get(2){
        None=>8,
        Some(n)=>n.to_str().and_then(|s|s.parse().ok()).ok_or(io::ErrorKind::InvalidInput)?,
    };
    let schedule=match args.get(3).and_then(|a|a.to_str()){
        Some("deferred")=>Deferred,
        Some("four")=>Four,
        Some("serial")=>SerialCreate,Some("pipeline")=>Pipeline,Some("iocp")=>Iocp,Some("lead")=>Lead,_=>Parallel,
    };
    run_workers(&args[0],&args[1],workers,kernel,schedule)
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn leading_file_keeps_other_entries_in_order(){
        let mut entries=[1,4,3,32,8].map(|mb|Entry{path:PathBuf::new(),size:mb*1024*1024u64,time:mb});
        lead(&mut entries[..3]);
        assert_eq!(entries[0].time,1);
        lead(&mut entries);
        lead(&mut entries);
        assert_eq!(entries.map(|e|e.time),[32,1,4,3,8]);
    }
    #[test]
    fn rejects_unsafe_paths() {
        for s in [r"D:\test",r"C:\..\test",r"C:\test:alt",r"C:\a.\b",r"\\server\share"] {
            assert!(!valid_path(Path::new(s)));
        }
    }

    #[test]
    fn publishes_once_and_respects_locks()->io::Result<()> {
        exercise(None,Parallel)
    }
    #[test]
    fn iocp_publish_and_locks()->io::Result<()> {
        exercise(None,Iocp)
    }
    #[test]
    fn native_publish_and_locks()->io::Result<()> {
        if let Ok(k)=KernelCopy::load() {
            exercise(Some(k),Parallel)?;
            exercise(Some(k),Lead)?;
            exercise(Some(k),Deferred)?;
            exercise(Some(k),SerialCreate)?;
            exercise(Some(k),Four)?;
            exercise(Some(k),Pipeline)?;
            exercise(Some(k.without_preallocation()),Parallel)?;
        }
        Ok(())
    }
    #[test]
    fn four_slots_return_after_contention() {
        let gate=CreateGate::four();
        let held:Vec<_>=(0..4).map(|_|gate.enter()).collect();
        assert_eq!(*gate.available.lock().unwrap(),0);
        thread::scope(|s| {
            for _ in 0..16 {
                s.spawn(|| { let _slot=gate.enter(); thread::yield_now(); });
            }
            drop(held);
        });
        assert_eq!(*gate.available.lock().unwrap(),4);
    }
    fn exercise(kernel:Option<KernelCopy>,schedule:Schedule)->io::Result<()> {
        let run=|src:&Path,out:&Path|run_workers(src,out,8,kernel,schedule);
        let tmp=env::temp_dir().join("placeholder").parent().unwrap().to_owned();
        check(valid_path(&tmp))?;
        let _pins=safe_dir(&tmp)?;
        let stamp=std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).unwrap().as_nanos();
        let token=format!("DiskRescueBench-{stamp:032x}");
        let base=tmp.join(format!("{token}-src"));
        let root=tmp.join(format!("{token}-dst"));
        let src=base.join("set-0-0");
        let out=root.join("Rust-0");
        let dest=out.join("set-0-0");
        for dir in [&base,&root,&src,&out] {fs::create_dir(dir)?;}
        let name="fixture-0.bin";
        let data=b"known bytes";
        fs::write(src.join(name),data)?;
        let mut large=vec![57u8;4*1024*1024+7];
        large[4*1024*1024..].fill(78);
        let lock=OpenOptions::new().write(true).share_mode(0).open(src.join(name))?;
        assert!(run(&src,&out).is_err());
        assert!(!dest.try_exists()?);
        drop(lock);
        fs::remove_dir(out.join("rust.partial"))?;
        fs::write(src.join("fixture-1.bin"),&large)?;
        fs::write(src.join("fixture-2.bin"),&large[..1024*1024])?;
        fs::write(src.join("fixture-3.bin"),[])?;
        run(&src,&out)?;
        assert_eq!(fs::metadata(dest.join("fixture-3.bin"))?.len(),0);
        assert_eq!(fs::read(dest.join("fixture-2.bin"))?,&large[..1024*1024]);
        assert_eq!(fs::read(dest.join("fixture-1.bin"))?,large);
        assert_eq!(fs::metadata(src.join(name))?.modified()?,fs::metadata(dest.join(name))?.modified()?);
        fs::write(src.join(name),b"new bytes")?;
        assert!(run(&src,&out).is_err());
        assert_eq!(fs::read(dest.join(name))?,data);
        fs::remove_file(src.join("fixture-1.bin"))?;
        fs::remove_file(src.join("fixture-3.bin"))?;
        fs::remove_file(dest.join("fixture-3.bin"))?;
        fs::remove_file(src.join("fixture-2.bin"))?;
        fs::remove_file(dest.join("fixture-2.bin"))?;
        fs::remove_file(dest.join("fixture-1.bin"))?;
        fs::remove_file(dest.join(name))?;
        fs::remove_file(src.join(name))?;
        for dir in [&dest,&src,&out,&base,&root] {fs::remove_dir(dir)?;}
        Ok(())
    }
}
