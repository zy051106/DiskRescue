//! Separate opt-in Windows tree benchmark. Only copies into a new directory.
use std::{fs::{self,File,OpenOptions},io,path::{Path,PathBuf},thread,time::Instant};
use std::os::windows::fs::{MetadataExt,OpenOptionsExt};
use std::sync::atomic::{AtomicUsize,Ordering};
#[path="../native.rs"]
mod native;
use native::KernelCopy;

fn check(ok:bool)->io::Result<()> {
    if ok {Ok(())} else {Err(io::Error::other("invalid tree or changed entry"))}
}
fn pin(path:&Path)->io::Result<File>{
    let f=OpenOptions::new().access_mode(0x80).share_mode(3).custom_flags(0x02200000).open(path)?;
    let m=f.metadata()?;
    check(m.is_dir() && m.file_attributes()&1024==0)?;
    Ok(f)
}
struct Item {parent:usize,name:String,size:u64,time:u64}
fn run(src:&Path,dst:&Path)->io::Result<()> {
    let start=Instant::now();
    let mut pins=Vec::new();
    for base in [src,dst.parent().ok_or(io::ErrorKind::InvalidInput)?] {
        let chain:Vec<_>=base.ancestors().collect();
        for p in chain.into_iter().rev(){pins.push(pin(p)?);}
    }
    let k=KernelCopy::load()?;
    fs::create_dir(dst)?;
    let mut dirs=vec![(pin(src)?,pin(dst)?,PathBuf::new())];
    let mut items=Vec::new();
    let mut idx=0;
    while idx<dirs.len() {
        let rel=dirs[idx].2.clone();
        for entry in fs::read_dir(src.join(&rel))?{
            let e=entry?;
            let name=e.file_name().into_string().map_err(|_|io::ErrorKind::InvalidData)?;
            check(!name.contains([':', '/', '\\'])&&!name.ends_with(['.',' ']))?;
            let m=e.metadata()?;
            check(m.file_attributes()&1024==0)?;
            if m.is_dir(){
                let sub=rel.join(name);
                let source=pin(&src.join(&sub))?;
                fs::create_dir(dst.join(&sub))?;
                dirs.push((source,pin(&dst.join(&sub))?,sub));
            }else{
                check(m.is_file()&&m.len()<=i64::MAX as u64)?;
                items.push(Item{parent:idx,name,size:m.len(),time:m.last_write_time()});
            }
        }
        idx+=1;
    }
    let next=AtomicUsize::new(0);
    let done=AtomicUsize::new(0);
    let stop=std::sync::atomic::AtomicBool::new(false);
    let copy=|item:&Item|->io::Result<()>{
        let (from,to,_)=&dirs[item.parent];
        let input=k.open(from,&item.name,None)?;
        let m=input.metadata()?;
        check(m.is_file()&&m.file_attributes()&1024==0&&m.len()==item.size&&m.last_write_time()==item.time)?;
        let output=k.open(to,&item.name,Some(item.size as i64))?;
        k.copy(&input,&output,item.size)?;
        output.set_modified(m.modified()?)?;
        check(output.metadata()?.len()==item.size)
    };
    thread::scope(|scope|->io::Result<()>{
        let jobs:Vec<_>=(0..8).map(|_|scope.spawn(||->io::Result<()>{
            while !stop.load(Ordering::Acquire) {
                let Some(item)=items.get(next.fetch_add(1,Ordering::Relaxed)) else {break};
                if let Err(e)=copy(item){
                    stop.store(true,Ordering::Release);
                    return Err(e);
                }
                let count=done.fetch_add(1,Ordering::Relaxed)+1;
                if count%5000==0 {println!("copied={count} seconds={:.3}",start.elapsed().as_secs_f64());}
            }
            Ok(())
        })).collect();
        for job in jobs{job.join().map_err(|_|io::ErrorKind::Other)??;}
        Ok(())
    })?;
    check(done.into_inner()==items.len())?;
    println!("workers=8 files={} directories={} bytes={} seconds={:.3}",items.len(),dirs.len()-1,
        items.iter().map(|i|i.size).sum::<u64>(),start.elapsed().as_secs_f64());
    Ok(())
}
fn main()->io::Result<()>{
    let args:Vec<_>=std::env::args_os().skip(1).map(PathBuf::from).collect();
    check(args.len()==2)?;
    let src=fs::canonicalize(&args[0])?;
    let parent=fs::canonicalize(args[1].parent().ok_or(io::ErrorKind::InvalidInput)?)?;
    let leaf=args[1].file_name().and_then(|s|s.to_str()).ok_or(io::ErrorKind::InvalidInput)?;
    check(leaf.starts_with("Final-")&&leaf.ends_with("-Rust8")&&leaf.bytes().all(|c|c.is_ascii_alphanumeric()||c==b'-'))?;
    check(parent.parent().is_none()&&src.parent().is_some()&&parent!=src.ancestors().last().unwrap())?;
    check([&parent,&src].iter().all(|p|matches!(p.components().next(),Some(std::path::Component::Prefix(c)) if matches!(c.kind(),std::path::Prefix::VerbatimDisk(_)))))?;
    run(&src,&parent.join(leaf))
}
#[test]
fn tree_copy()->io::Result<()>{
    let base=std::env::temp_dir().join(format!("diskrescue-tree-{}",std::process::id()));
    fs::create_dir(&base)?;
    let src=base.join("source");
    let dst=base.join("new");
    fs::create_dir_all(src.join("sub/empty"))?;
    fs::write(src.join("zero"),[])?;
    fs::write(src.join("sub/测试.txt"),b"exact")?;
    run(&src,&dst)?;
    assert!(run(&src,&dst).is_err());
    assert!(dst.join("sub/empty").is_dir());
    assert_eq!(fs::read(dst.join("sub/测试.txt"))?,b"exact");
    for dir in [src,dst] {
        fs::remove_file(dir.join("zero"))?;
        fs::remove_file(dir.join("sub/测试.txt"))?;
        fs::remove_dir(dir.join("sub/empty"))?;
        fs::remove_dir(dir.join("sub"))?;
        fs::remove_dir(dir)?;
    }
    fs::remove_dir(base)
}
