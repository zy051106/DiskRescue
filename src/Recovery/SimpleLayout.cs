using System;
using System.IO;
using System.Collections.Generic;
using System.Text;

partial class SmartJob {
    readonly byte[] copyBuffer=new byte[1048576];
    readonly Dictionary<string,string> localFolders=new Dictionary<string,string>(StringComparer.Ordinal);

    string LocalTarget(Entry e){
        string parent=Root,key="";
        var parts=e.PathInSource.TrimStart('/').Split('/');
        for(int i=0;i<parts.Length-1;i++){
            key+="/"+parts[i];
            string next;
            if(!localFolders.TryGetValue(key,out next)){
                next=Guard.Unique(Guard.Output(Root,parent,parts[i],key));
                Guard.CheckLinks(next);
                Directory.CreateDirectory(next);
                localFolders.Add(key,next);
            }
            parent=next;
        }
        return Guard.Unique(Guard.Output(Root,parent,e.Name,e.PathInSource));
    }

    string Beside(string path,string suffix){
        var p=Guard.Unique(Guard.Output(Root,Path.GetDirectoryName(path),Path.GetFileName(path)+suffix,path+suffix));
        Guard.CheckLinks(p);
        return p;
    }

    // Move only our new export, never the source or an earlier job's copy.
    void Retain(Entry e,Finding f,ref string path,string suffix,RecoveryEngine engine){
        var backup=Beside(path,suffix);
        Guard.CheckLinks(path);
        File.Move(path,backup);
        path=backup;
        if(engine==null)return;
        engine.Copies[e]=backup;
        using(var log=new StreamWriter(new FileStream(Journal,FileMode.Append,FileAccess.Write,FileShare.Read),new UTF8Encoding(false))){
            log.WriteLine(String.Join("\t",engine.Key(e),"OK",e.Size.ToString(),f.Hash,backup,
                e.PathInSource.Replace('\t',' ').Replace('\r',' ').Replace('\n',' '),"Original retained"));
        }
    }

    void Integrate(Entry e,Finding f,ref string path,string stage,string work,RecoveryEngine engine){
        string main=path;
        if(f.Status==State.Repaired){
            var repaired=Directory.GetFiles(stage,"*",SearchOption.AllDirectories)[0];
            Retain(e,f,ref path,".original.bak",engine);
            File.Move(repaired,main);
            f.Output=main;
        }else if(f.Status==State.Partial){
            var files=Directory.GetFiles(stage,"*",SearchOption.AllDirectories);
            // Never promote a lone archive member to a document or change its type.
            var ext=Path.GetExtension(e.Name).ToLowerInvariant();
            if(files.Length==1 && (ext==".jpg"||ext==".jpeg"||ext==".png"||ext==".bmp"||ext==".pdf")){
                f.Output=Beside(main,".partial"+Path.GetExtension(files[0]));
                File.Move(files[0],f.Output);
            }else{
                f.Output=Beside(main,".salvaged");
                Directory.Move(stage,f.Output);
            }
            Retain(e,f,ref path,".original.bak",engine);
        }else{
            if(f.Status==State.Temporary)Retain(e,f,ref path,".tmp",engine);
            if(f.Status==State.Damaged)Retain(e,f,ref path,".damaged.bak",engine);
            f.Output=path;
        }
        // Leave unverified artifacts in the records area, never in the data tree.
        foreach(var folder in new[]{stage,work}){
            if(Directory.Exists(folder)&&Directory.GetFileSystemEntries(folder).Length==0)
                Directory.Delete(folder,false);
        }
    }
}
