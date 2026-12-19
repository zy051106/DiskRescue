using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using System.Diagnostics;

partial class MainWindow {
    Dictionary<Entry,string> localPaths;
    Entry localRoot;
    string localBase;
    Entry RootEntry=>localPaths==null?fs?.Root:localRoot;
    SmartJob recent;
    Button cancelJob;
    bool stopped;
    void SmartBar(TableLayoutPanel grid){
        var row=Flow();row.Padding=new Padding(9,0,0,0);AddRow(grid,8,row);
        var primary=B("一键检测与修复","Smart Recovery",180,StartSmart,true);
        primary.BackColor=Color.FromArgb(26,86,161);
        cancelJob=B("取消任务","Cancel job",104,()=>{stopped=true;token?.Cancel();},false,true);
        cancelJob.Enabled=false;
        row.Controls.AddRange(new Control[]{
            B("电脑文件","Local files",103,()=>LocalDialog(false)),B("电脑文件夹","Local folder",114,()=>LocalDialog(true)),
            B("全选搜索结果","Select matches",141,Matches),primary,
            B("继续智能任务","Resume smart",136,ResumeSmart),B("查看结果","Results",100,()=>Dashboard(recent)),cancelJob});
    }
    void Matches(){
        if(current==null||search.Text.Trim()==""){status.Text=T("请先输入搜索词","Enter a search term");return;}
        ClearSelection();
        foreach(ListViewItem item in files.Items){
            var e=item.Tag as Entry;if(e!=null&&!e.Directory)selected.Add(e);
        }
        RefreshMarks();DisplayFiles();Totals();
    }
    static IEnumerable<string> SafeFiles(string root,CancellationToken ct){
        var queue=new Queue<string>();queue.Enqueue(root);
        while(queue.Count>0){
            ct.ThrowIfCancellationRequested();
            var dir=queue.Dequeue();Guard.CheckLinks(dir);
            foreach(string file in Directory.EnumerateFileSystemEntries(dir)){
                ct.ThrowIfCancellationRequested();
                var attr=File.GetAttributes(file);
                if((attr&FileAttributes.ReparsePoint)!=0)continue;
                if((attr&FileAttributes.Directory)!=0){
                    if(!Path.GetFileName(file).StartsWith("SmartRecovery-",StringComparison.OrdinalIgnoreCase))queue.Enqueue(file);
                }else yield return file;
            }
        }
    }
    void LocalDialog(bool folder){
        if(folder){
            using(var d=new FolderBrowserDialog{SelectedPath=dest.Text,Description=T("选择电脑上的恢复文件夹","Select a local recovery folder")})
                if(d.ShowDialog(this)==DialogResult.OK){
                    string dir=Guard.Target(d.SelectedPath,-1);
                    Run((ct,p)=>PrepareIndex(SafeFiles(dir,ct).Take(100001).ToArray(),dir,ct),x=>ShowIndex(x,dir));
                }
        }else using(var d=new OpenFileDialog{Multiselect=true,Filter="All|*.*",InitialDirectory=dest.Text})
            if(d.ShowDialog(this)==DialogResult.OK){
                var paths=d.FileNames;
                Run((ct,p)=>PrepareIndex(paths,null,ct),x=>ShowIndex(x,null));
            }
    }
    Tuple<Entry,Dictionary<Entry,string>> PrepareIndex(string[] paths,string parent,CancellationToken ct){
        if(paths.Length==0||paths.Length>100000)throw new InvalidDataException(T("请选择 1–100,000 个文件","Select 1–100,000 files"));
        var root=new Entry{Directory=true,Name=T("电脑文件","Local files"),PathInSource=""};
        var map=new Dictionary<Entry,string>();
        var dirs=new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
        foreach(string path in paths.Distinct(StringComparer.OrdinalIgnoreCase)){
            ct.ThrowIfCancellationRequested();
            SmartJob.LocalGuard(path);
            var f=new FileInfo(path);
            string relative=parent==null?path.Substring(0,1)+path.Substring(2):path.Substring(parent.TrimEnd('\\').Length).TrimStart('\\');
            var dirsAndFile=relative.Split('\\');
            if(dirsAndFile.Length>96)throw new IOException("Directory depth limit");
            var node=root;
            foreach(string segment in dirsAndFile.Take(dirsAndFile.Length-1)){
                string key=node.PathInSource+"/"+segment;
                Entry child;
                if(!dirs.TryGetValue(key,out child)){
                    child=new Entry{Directory=true,PathInSource=key,Name=segment};
                    node.Children.Add(child);dirs[key]=child;
                }
                node=child;
            }
            var e=new Entry{Name=f.Name,Size=f.Length,Time=f.LastWriteTime,PathInSource=node.PathInSource+"/"+f.Name};
            map[e]=f.FullName;node.Children.Add(e);
        }
        return Tuple.Create(root,map);
    }
    void ShowIndex(Tuple<Entry,Dictionary<Entry,string>> data,string parent){
        var root=data.Item1;var map=data.Item2;var paths=map.Values.ToArray();
        source?.Dispose();source=null;parts.Items.Clear();info=T("电脑副本 · 只读","Local copies · read only");
        ClearIndex();localPaths=map;localRoot=root;localBase=parent;
        foreach(var e in map.Keys)selected.Add(e);
        PopulateTree();
        if(parent!=null)Toggle(root,true);
        RefreshMarks();DisplayFiles();Totals();
        diagnosis.Text=info+"\r\n"+(parent??Path.GetDirectoryName(paths[0]))+"\r\n"+T("已预选所有文件。可取消部分勾选，或使用「全选搜索结果」替换当前选择。","All files selected. Uncheck files or replace selection with Select matches.");
        status.Text=T("确认勾选范围后，点击一键检测与修复","Check selection, then Smart Recovery");
    }

    Form Checklist(List<Entry> list,string target){
        var box=new BrandedForm{Text=T("确认智能任务","Review Smart Recovery"),Size=new Size(800,575),MinimumSize=new Size(640,475),StartPosition=FormStartPosition.CenterParent,Font=normal,BackColor=light,ForeColor=navy};
        var grid=Grid(125,74,0,88,52);box.Controls.Add(grid);
        var modes=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(14,0,0,0)};
        var simple=new RadioButton{AutoSize=true,Checked=true,Name="SimpleMode",
            Text=T("简单模式（默认） · 新建一个总文件夹，按原文件夹整合文件","Simple Mode (default) · One new folder with the original directory structure")};
        var advanced=new RadioButton{AutoSize=true,Name="AdvancedMode",
            Text=T("高级模式 · 原件、修复、部分救回、待检查、报告分开保存","Advanced Mode · Separate originals, repairs, partial results, review and reports")};
        modes.Controls.AddRange(new Control[]{simple,advanced});
        box.Tag=RecoveryLayout.Simple;
        advanced.CheckedChanged+=(s,e)=>box.Tag=advanced.Checked?RecoveryLayout.Advanced:RecoveryLayout.Simple;
        var label=new Label{Dock=DockStyle.Fill,Padding=new Padding(14,10,8,0),AutoEllipsis=true,
            Text=info.Trim()+"\r\n"+list.Count+T(" 个文件"," files")+"  ·  "+Counters.Size(list.Sum(e=>e.Size))+"\r\n→ "+target+"\r\n"+T("预留 10 GiB · 原件只读 · 修复后复检 · 临时文件跳过修复","10 GiB reserve · Read only · Recheck repairs · Skip owner files")};
        var items=new ListBox{Dock=DockStyle.Fill,HorizontalScrollbar=true,Margin=new Padding(14,0,14,0)};
        items.Items.AddRange(list.Select(e=>(Health.Temp(e.Name)?"[Temp] ":"")+(localPaths==null?e.PathInSource:localPaths[e])+"    "+Counters.Size(e.Size)).ToArray());
        var msg=new Label{Dock=DockStyle.Fill,Padding=new Padding(14,10,10,0),Text=T(
            "清单包含所有已勾选的文件，包括其他文件夹。仅另存新副本，不覆盖原件。部分救回可能缺失内容。",
            "Includes checked files in other folders. New copies only. Partial results may omit content.")+
            (list.Any(x=>x.Deleted||x.Suspect)?"\r\n"+T("包含删除候选或异常记录，请仔细核对。","Includes deleted or suspect entries."):"")};
        var row=Flow();row.FlowDirection=FlowDirection.RightToLeft;row.Padding=new Padding(10,0,10,0);
        var cancel=new Button{Text=T("取消","Cancel"),DialogResult=DialogResult.Cancel,Size=new Size(115,36),TabIndex=0};
        var go=new Button{Text=T("确认并开始","Confirm and start"),DialogResult=DialogResult.OK,Size=new Size(175,36),BackColor=teal,ForeColor=Color.White,FlatStyle=FlatStyle.Flat,TabIndex=1};
        row.Controls.AddRange(new Control[]{go,cancel});box.CancelButton=cancel;box.AcceptButton=cancel;
        AddRow(grid,0,label);AddRow(grid,1,modes);AddRow(grid,2,items);AddRow(grid,3,msg);AddRow(grid,4,row);
        AdaptiveDialog.Fit(box,690,440);
        Guide.Bind(box,en);
        box.Shown+=(s,e)=>cancel.Focus();return box;
    }
    void ResumeSmart(){
        using(var d=new OpenFileDialog{Filter="Smart Recovery|Local.drt;Recovery.tsv",InitialDirectory=dest.Text}){
            if(d.ShowDialog(this)!=DialogResult.OK)return;
            if(d.FileName.EndsWith(".drt",StringComparison.OrdinalIgnoreCase)){
                var path=d.FileName;
                string parent=null;
                Run((ct,p)=>{
                    var loaded=SmartJob.LoadLocal(path);
                    parent=SmartJob.LoadBase(path,loaded);
                    return PrepareIndex(loaded,parent,ct);
                },x=>{
                    ShowIndex(x,parent);journal=path;BeginInvoke(new Action(StartSmart));
                });
                return;
            }else{
                if(fs==null)throw new IOException(T("请重新索引原 U 盘或镜像","Index the original drive/image"));
                var engine=new RecoveryEngine(source,fs,new Counters(),CancellationToken.None);
                var all=engine.ResumeSelection(d.FileName).ToList();
                deleted.Checked=all.Any(e=>e.Deleted);
                selected=new HashSet<Entry>(all);journal=d.FileName;
                RefreshMarks();DisplayFiles();Totals();
            }
            StartSmart();
        }
    }
    bool runningSmart;
    void StartSmart(){
        if(busy||runningSmart)return;
        var list=selected.Where(e=>!e.Directory).OrderBy(x=>x.PathInSource).ToList();
        if(list.Count==0){status.Text=T("请先选择电脑文件或勾选已索引的文件","Select local or indexed files first");return;}
        string dir=Guard.Target(dest.Text,localPaths==null?source.Disk:-1);
        if(!Guard.Room(dir,2097152,SmartJob.Keep))throw new NoSpace();
        RecoveryLayout layout;
        using(var review=Checklist(list,dir)){
            if(review.ShowDialog(this)!=DialogResult.OK)return;
            layout=(RecoveryLayout)review.Tag;
        }
        var prior=journal;
        runningSmart=true;stopped=false;cancelJob.Enabled=true;
        Run((ct,p)=>{
            var job=new SmartJob(list,localPaths,source,fs,p,ct){Resume=prior,Layout=layout,LocalBase=localBase};
            recent=job;
            try{job.Run(dir);return job;}
            finally{if(job.Journal!=null)journal=job.Journal;}
        },done=>{BeginInvoke(new Action(()=>{
            if(done.Layout==RecoveryLayout.Simple){
                try{Locate(done.Root);}catch(Exception ex){Error(ex);}
            }
            else Dashboard(done);
        }));});
    }
    void EndSmart(){
        if(!runningSmart)return;
        runningSmart=false;cancelJob.Enabled=false;
        if(recent!=null){
            diagnosis.Text=(stopped?T("已取消，保留现有结果","Cancelled; existing copies retained"):status.Text)+"\r\n"+
                recent.Root+"\r\n"+T("继续任务 / ","Resume / ")+recent.Journal;
            if(stopped)status.Text=T("已取消，保留现有结果","Cancelled; existing copies retained");
            else if(recent.Rows.Count<recent.Items.Count)status.Text=T("未完成。请用「继续智能任务」载入下方路径","Incomplete. Resume smart with the path above.");
        }
    }
    void Locate(string path){
        if(string.IsNullOrEmpty(path))return;
        string dir=Directory.Exists(path)?path:Path.GetDirectoryName(path);
        Guard.Target(dir,-1);
        if(Directory.Exists(dir))Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"\""+dir+"\""){UseShellExecute=false});
    }

    void Dashboard(SmartJob job){
        if(job==null||job.Rows.Count==0){status.Text=T("尚无结果","No results yet");return;}
        using(var view=new BrandedForm{Text="DiskRescue · "+T("健康报告","Health report"),Font=normal,BackColor=light,ForeColor=navy,Size=new Size(1060,660),StartPosition=FormStartPosition.CenterParent}){
            var grid=Grid(75,0,95,54);view.Controls.Add(grid);
            string[] labels=en?Enum.GetNames(typeof(State)):new[]{"正常","修复成功","部分救回","有警告","损坏","临时文件","未知"};
            var colors=new[]{teal,Color.RoyalBlue,Color.DarkGoldenrod,Color.DarkOrange,Color.Firebrick,Color.SlateGray,navy};
            var filters=Flow();filters.AutoScroll=true;
            var rows=new ListView{View=View.Details,Dock=DockStyle.Fill,FullRowSelect=true,MultiSelect=false,HideSelection=false};
            rows.Columns.Add(T("状态","State"),115);rows.Columns.Add(T("文件","File"),380);rows.Columns.Add(T("详情","Details"),590);
            var details=new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical};
            Func<Finding> choice=()=>rows.SelectedItems.Count==0?null:(Finding)rows.SelectedItems[0].Tag;
            rows.SelectedIndexChanged+=(o,e)=>{var f=choice();if(f!=null)details.Text=f.Detail+"\r\n"+f.Advice+"\r\n"+f.Path+"\r\n"+f.Output;};
            Action<int> filter=k=>{
                rows.BeginUpdate();rows.Items.Clear();details.Clear();
                foreach(var f in job.Rows.Where(x=>k<0||(int)x.Status==k))
                    rows.Items.Add(new ListViewItem(new[]{labels[(int)f.Status],f.Name,f.Detail}){Tag=f,ForeColor=colors[(int)f.Status]});
                rows.EndUpdate();
            };
            for(int i=-1;i<7;i++){
                int k=i;
                var button=new Button{Size=new Size(117,50),FlatStyle=FlatStyle.Flat,ForeColor=Color.White,BackColor=i<0?navy:colors[i],
                    Text=(i<0?T("全部","All"):labels[i])+"\r\n"+job.Rows.Count(f=>k<0||(int)f.Status==k)};
                button.Click+=(o,e)=>filter(k);filters.Controls.Add(button);
            }
            var row=Flow();
            Action<string,Action> add=(s,a)=>{var b=new Button{Text=s,Size=new Size(178,37)};b.Click+=(o,e)=>{try{a();}catch(Exception ex){Error(ex);}};row.Controls.Add(b);};
            add(T("定位原件","Locate input"),()=>Locate(choice()?.Path));
            add(T("定位输出","Locate result"),()=>Locate(choice()?.Output));
            add(T("查看 HTML / CSV","Show HTML / CSV"),()=>Locate(job.Report));
            add(T("重试异常项","Retry issues"),()=>{
                if(job.Items.Any(e=>RootEntry==null)||job.Local!=localPaths||!RootEntry.Walk().Contains(job.Items[0]))throw new IOException(T("来源已改变，请重新载入任务","Reload the original job"));
                var retry=job.Items.Where((x,i)=>i>=job.Rows.Count||job.Rows[i].Retry).ToList();
                if(retry.Count==0)return;
                selected=new HashSet<Entry>(retry);journal=null;RefreshMarks();DisplayFiles();Totals();view.Close();
                BeginInvoke(new Action(()=>{try{StartSmart();}catch(Exception ex){Error(ex);}}));
            });
            AddRow(grid,0,filters);AddRow(grid,1,rows);AddRow(grid,2,details);AddRow(grid,3,row);
            AdaptiveDialog.Fit(view,780,390);
            filter(-1);Guide.Bind(view,en);view.ShowDialog(this);
        }
    }
}
