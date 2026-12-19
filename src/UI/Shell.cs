using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Text;
using System.Collections.Generic;

static class Preferences {
    public static bool English=true;
    public static HashSet<int> Protected=new HashSet<int>();
    public static string Setting=>Path.Combine(Path.GetDirectoryName(Jobs.Home),"language");
    public static void Load(){try{English=File.ReadAllText(Setting)!="zh";}catch{}}
    public static void Set(bool value){
        English=value;
        try{Guard.CheckLinks(Setting);Directory.CreateDirectory(Path.GetDirectoryName(Setting));File.WriteAllText(Setting,value?"en":"zh");}catch{}
    }
    public static string T(string en,string cn)=>English?en:cn;
}
sealed class Shell:BrandedForm {
    static readonly Color navy=Wordmark.Ink,teal=Wordmark.Action,gray=Color.FromArgb(91,108,128),light=Wordmark.Paper;
    static string T(string en,string cn)=>Preferences.T(en,cn);
    readonly Font small=new Font("Microsoft YaHei UI",9),big=new Font("Segoe UI",21,FontStyle.Bold),medium=new Font("Microsoft YaHei UI",12,FontStyle.Bold);
    readonly Panel body=new Panel{Dock=DockStyle.Fill,AutoScroll=true};
    readonly List<string> sources=new List<string>();
    readonly Queue<float> history=new Queue<float>();
    readonly Timer timer=new Timer{Interval=250};
    readonly Stopwatch elapsed=new Stopwatch();
    string target="",selectionId;
    bool verified,transfer,active,stopping,preferRobo,pauseOnStart;
    Button start,pause,skip,cancel,home,language;
    Label destination,detail,speed,phase,totals;
    ListBox list;
    Panel chart;
    ProgressBar progress;
    Process child;
    volatile TransferProgress live;
    long lastTick,lastMoved,lastBytes,lastFiles,lastActivity;
    volatile int version;
    TransferRequest request;
    readonly List<Control> controls=new List<Control>();
    public Shell(){
        Text="DiskRescue    /    1.4.0-beta";Font=small;ForeColor=navy;BackColor=light;
        StartPosition=FormStartPosition.CenterScreen;
        AutoScaleMode=AutoScaleMode.None;
        using(var g=CreateGraphics())scale=g.DpiX/96f;
        var area=Screen.FromControl(this).WorkingArea;
        MinimumSize=new Size(Math.Min(area.Width,Px(620)),Math.Min(area.Height,Px(440)));
        ClientSize=new Size(Math.Min(Px(1040),area.Width-32),Math.Min(Px(732),area.Height-64));
        body.SizeChanged+=(s,e)=>Reflow();
        Controls.Add(body);timer.Tick+=(s,e)=>Tick();
        FormClosing+=(s,e)=>{if(active){e.Cancel=true;pauseOnStart=true;Send("pause");}};
        Build(false);
        Shown+=(s,e)=>{if(Lesson.AutoStart)Walkthrough.ShowFor(this,"home",false);};
    }
    Label L(Control parent,string text,int x,int y,int w,int h,Font font=null,Color? color=null){
        var l=new Label{Text=text,Left=x,Top=y,Width=w,Height=h,TextAlign=ContentAlignment.MiddleLeft,
            Font=font??small,ForeColor=color??navy,AutoEllipsis=true,UseMnemonic=false};
        parent.Controls.Add(l);return l;
    }
    Button B(Control parent,string text,int x,int y,int width,Action action,bool primary=false){
        var b=new Button{Text=text,Left=x,Top=y,Width=width,Height=36,BackColor=primary?teal:Color.White,ForeColor=primary?Color.White:navy,
            Cursor=Cursors.Hand,FlatStyle=FlatStyle.Flat,Font=small};
        b.FlatAppearance.BorderColor=primary?teal:Color.FromArgb(205,216,225);
        b.Click+=(s,e)=>{try{action();}catch(Exception ex){MessageBox.Show(this,ex.Message,Text);}};
        parent.Controls.Add(b);controls.Add(b);return b;
    }
    Panel PanelAt(Control p,int x,int y,int w,int h,Color color){
        var v=new Panel{Left=x,Top=y,Width=w,Height=h,BackColor=color};p.Controls.Add(v);return v;
    }
    public void Build(bool page){
        if(active)return;
        version++;transfer=page;
        arrange=null;
        body.SuspendLayout();
        while(body.Controls.Count>0)body.Controls[0].Dispose();
        controls.Clear();body.AutoScrollPosition=Point.Empty;
        var content=PanelAt(body,0,0,1020,694,light);

        var banner=PanelAt(content,0,0,1020,68,navy);
        var brand=new Wordmark();banner.Controls.Add(brand);
        var section=L(banner,page?T("FILE TRANSFER","文件传输"):T("WORKSPACE","工作台"),241,2,270,65,small,Wordmark.Mint);
        var lesson=B(banner,T("Tutorial","新手教程"),0,16,115,()=>Walkthrough.ShowFor(this,page?"transfer":"home",true));
        if(page)home=B(banner,T("← Home","← 首页"),716,16,120,()=>Build(false));
        language=B(banner,T("简体中文","English"),856,16,135,()=>{Preferences.Set(!Preferences.English);Build(page);});
        arrange=(w,h)=>{
            Place(banner,0,0,w,68);
            Place(brand,16,0,page?Math.Min(215,w-430):215,66);
            section.Visible=w>=930;
            if(section.Visible)Place(section,234,0,w-660,66);
            Place(lesson,page?w-412:w-288,15,116,38);
            if(page)Place(home,w-288,15,120,38);
            Place(language,w-154,15,130,38);
        };
        if(page)Transfer(content);else Dashboard(content);
        Guide.Bind(content,Preferences.English);
        body.ResumeLayout(true);
        Reflow();
    }
    // All geometry is in 96-DPI units. Always start from logical bounds,
    // never from the previous frame (prevents rounding drift).
    readonly float scale;
    Action<int,int> arrange;
    bool layingOut;
    int Px(int value)=>(int)Math.Round(value*scale);
    void Place(Control c,int x,int y,int width,int height){
        c.SetBounds(Px(x),Px(y),Px(x+width)-Px(x),Px(y+height)-Px(y));
    }
    void Reflow(){
        if(layingOut||arrange==null||body.ClientSize.Width<=0||WindowState==FormWindowState.Minimized)return;
        layingOut=true;
        try{
            // A vertical scrollbar may change the width and the layout breakpoint.
            for(int pass=0;pass<3;pass++){
                var size=body.ClientSize;
                int w=Math.Max(580,(int)(size.Width/scale));
                int min=transfer?(w<740?765:w<970?682:636):(w<800?780:635);
                int h=Math.Max(min,(int)(size.Height/scale));
                var canvas=body.Controls[0];
                canvas.SuspendLayout();
                try{
                    canvas.Size=new Size(Px(w),Px(h));
                    arrange(w,h);
                }finally{canvas.ResumeLayout(true);}
                if(body.ClientSize==size)break;
            }
        }finally{layingOut=false;}
    }
    void Dashboard(Panel p){
        var title=L(p,T("What would you like to do?","你想做什么？"),28,86,940,53,big);
        var subtitle=L(p,T("Work locally. Keep your originals.","本地处理，保留原件。"),30,138,940,28,small,gray);
        for(int i=0;i<2;i++){
            bool copy=i==0;
            var card=PanelAt(p,28+492*i,191,470,190,Color.White);
            var stripe=PanelAt(card,0,0,470,4,copy?teal:Color.SteelBlue);
            var heading=L(card,copy?T("File Transfer","文件传输"):T("Data Recovery","数据恢复"),22,19,416,36,medium);
            var description=L(card,copy?T("Copy files between healthy disks and USB drives. Resume interrupted copies or verify with SHA-256.","在正常磁盘与 U 盘间复制，支持断点续传及 SHA-256 校验。"):
                T("Read exFAT media, create disk images or check local\ncopies. Use this for RAW or damaged USB drives.","提取 exFAT 文件、制作镜像或检查本地副本。RAW 或故障盘请选此项。"),22,56,434,57,small,gray);
            var launch=B(card,copy?T("Start Transfer  →","开始传输  →"):T("Start Recovery  →","开始恢复  →"),22,130,196,()=>{
                if(copy){Build(true);if(Lesson.AutoStart)Walkthrough.ShowFor(this,"transfer",false);return;}
                using(var view=new MainWindow())view.ShowDialog(this);
                Build(false);
            },copy);
            arrange+=(w,h)=>{
                bool stack=w<800;
                int width=stack?w-56:(w-76)/2;
                Place(card,28+(copy||stack?0:width+20),176+(stack&&!copy?188:0),width,stack?174:204);
                stripe.SetBounds(0,0,card.ClientSize.Width,Px(4));
                Place(heading,20,12,width-40,34);
                Place(description,20,46,width-40,stack?68:92);
                Place(launch,20,stack?120:148,210,38);
            };
        }
        var recentTitle=L(p,T("Recent transfers","最近传输"),28,398,440,45,medium);
        var recents=new ListBox{Left=28,Top=448,Width=962,Height=135,IntegralHeight=false,BorderStyle=BorderStyle.None,ItemHeight=26,HorizontalScrollbar=true};
        p.Controls.Add(recents);
        var jobs=new List<TransferRequest>();
        recents.Items.Add(T("  Loading recent transfers…","  正在读取最近传输…"));
        int generation=version;
        recents.HandleCreated+=(s,e)=>recents.BeginInvoke(new Action(()=>LoadRecent(recents,jobs,generation)));
        Action resume=()=>{
            if(recents.SelectedIndex<0||jobs.Count==0)return;
            request=jobs[recents.SelectedIndex];selectionId=request.Id;
            sources.Clear();sources.AddRange(request.Inputs);target=request.Target;verified=request.Verify;
            preferRobo=request.PreferRobo;
            Build(true);
        };
        recents.DoubleClick+=(s,e)=>resume();
        var resumeButton=B(p,T("Resume / retry selected","继续 / 重试所选任务"),28,600,228,resume);
        var logs=B(p,T("Show logs","查看日志"),270,600,140,()=>{if(Directory.Exists(Jobs.Home))Process.Start("explorer.exe","\""+Jobs.Home+"\"");});
        var footer=L(p,"DiskRescue   1.4.0-beta     /     zy051106",29,654,790,31,small,gray);
        arrange+=(w,h)=>{
            Place(title,28,80,w-56,52);
            Place(subtitle,30,132,w-60,30);
            int y=w<800?548:394;
            Place(recentTitle,28,y,w-56,44);
            Place(recents,28,y+46,w-56,h-y-158);
            Place(resumeButton,28,h-96,228,38);
            Place(logs,270,h-96,140,38);
            Place(footer,28,h-44,w-56,32);
        };
    }
    internal static List<Tuple<TransferRequest,DateTime>> ReadRecent(){
        var result=new List<Tuple<TransferRequest,DateTime>>();
        var folder=new DirectoryInfo(Jobs.Home);
        if(!folder.Exists)return result;
        foreach(var f in folder.EnumerateFiles("*.job").OrderByDescending(x=>x.LastWriteTimeUtc).Take(100)){
            try{
                if((f.Attributes&FileAttributes.ReparsePoint)!=0)continue;
                var j=Jobs.Parse<TransferRequest>(File.ReadAllText(f.FullName));
                if(j?.Inputs==null||j.Inputs.Length==0||Jobs.PathFor(j.Id)!=f.FullName)continue;
                result.Add(Tuple.Create(j,f.LastWriteTime));
            }catch{}
        }
        return result;
    }
    async void LoadRecent(ListBox view,List<TransferRequest> jobs,int generation){
        if(generation!=version||view.IsDisposed)return;
        List<Tuple<TransferRequest,DateTime>> recent;
        try{recent=await Task.Run(ReadRecent);}
        catch{recent=null;}
        if(generation!=version||view.IsDisposed||IsDisposed)return;
        view.BeginUpdate();
        try{
            jobs.Clear();view.Items.Clear();
            if(recent!=null)foreach(var pair in recent){
                var j=pair.Item1;
                try{
                    string text=pair.Item2.ToString("yyyy-MM-dd  HH:mm")+"     "+Local(j.State)+"    "+Path.GetFileName(j.Inputs[0])+"  →  "+Path.GetFileName(j.Target);
                    view.Items.Add(text);jobs.Add(j);
                }catch(ArgumentException){}
            }
            if(jobs.Count==0)view.Items.Add(recent==null?T("  Cannot load history.","  无法读取记录。"):T("  No transfers yet.","  尚无传输记录。"));
        }finally{view.EndUpdate();}
    }
    string Local(string s){
        if(Preferences.English)return s;
        switch(s){
            case "Scanning":return "扫描中";case "Copying":return "正在复制";case "Completed":return "已完成";case "Paused":return "已暂停";
            case "Cancelled":return "已取消";case "Issues":return "存在异常";case "Error":return "错误";default:return s;
        }
    }

    void Transfer(Panel p){
        var card=PanelAt(p,28,85,964,292,Color.White);
        var sourceTitle=L(card,T("Source","来源"),20,12,200,37,medium);
        var addFiles=B(card,T("+ Files","添加文件"),230,12,120,()=>{
            using(var d=new OpenFileDialog{Multiselect=true})if(d.ShowDialog()==DialogResult.OK)Add(d.FileNames);
        });
        var addFolder=B(card,T("+ Folder","添加文件夹"),360,12,128,()=>Browse(true));
        var removeButton=B(card,T("Remove","移除"),498,12,120,()=>{
            var remove=new HashSet<string>(list.SelectedItems.Cast<string>(),StringComparer.OrdinalIgnoreCase);
            sources.RemoveAll(remove.Contains);Reset();
        });
        var clear=B(card,T("Clear","清空"),628,12,110,()=>{sources.Clear();Reset();});
        var swap=B(card,T("Swap folders","交换文件夹"),748,12,194,()=>{
            if(sources.Count!=1||target==""||!Directory.Exists(sources[0]))throw new IOException(T("Select one source folder and a destination.","请选择单个来源文件夹和目标文件夹。"));
            var a=sources[0];sources[0]=target;target=a;Reset();
        });
        list=new ListBox{Left=22,Top=62,Width=920,Height=91,IntegralHeight=false,AllowDrop=true,SelectionMode=SelectionMode.MultiExtended,HorizontalScrollbar=true};
        card.Controls.Add(list);
        list.DragEnter+=(s,e)=>{if(!active&&e.Data.GetDataPresent(DataFormats.FileDrop))e.Effect=DragDropEffects.Copy;};
        list.DragDrop+=(s,e)=>{if(!active)Add((string[])e.Data.GetData(DataFormats.FileDrop));};
        var destTitle=L(card,T("Destination","目标位置"),20,160,160,44,medium);
        destination=L(card,"",180,160,598,44);
        var browse=B(card,T("Browse…","浏览…"),792,166,150,()=>Browse(false));
        var verify=new CheckBox{Text=T("Verified Copy   ·   SHA-256","完整校验   ·   SHA-256"),Left=22,Top=216,Width=285,Height=28,Checked=verified};
        card.Controls.Add(verify);controls.Add(verify);
        verify.CheckedChanged+=(s,e)=>{verified=verify.Checked;Reset();};
        var robo=new CheckBox{Text=T("Prefer Robocopy /MT:8","优先 Robocopy /MT:8"),Left=312,Top=216,Width=245,Height=28,Checked=preferRobo};
        card.Controls.Add(robo);controls.Add(robo);
        robo.CheckedChanged+=(s,e)=>{preferRobo=robo.Checked;Reset();};
        var hint=L(card,T("Fast Copy: size check · Keep originals & both copies","快速复制核对大小 · 保留原件及重名副本"),560,214,390,32,small,gray);
        totals=L(card,"",22,250,917,33,small,teal);
        phase=L(p,"",29,386,950,39,medium);
        progress=new ProgressBar{Left=29,Top=434,Width=962,Height=13,Maximum=1000};p.Controls.Add(progress);
        speed=L(p,"",29,451,960,34);
        chart=PanelAt(p,29,491,962,63,Color.White);chart.Paint+=Graph;
        detail=L(p,"",29,557,960,48,small,gray);
        start=B(p,T("Start Transfer","开始传输"),28,620,220,Begin,true);
        pause=B(p,T("Pause","暂停"),260,620,130,()=>Send("pause"));
        skip=B(p,T("Skip current","跳过当前文件"),405,620,163,()=>Send("skip"));
        cancel=B(p,T("Cancel","取消"),585,620,130,()=>Send("cancel"));
        var newTask=B(p,T("New task","新建任务"),781,620,209,()=>{sources.Clear();target="";verified=preferRobo=false;selectionId=null;Build(true);});
        pause.Enabled=skip.Enabled=cancel.Enabled=false;
        var tools=new[]{addFiles,addFolder,removeButton,clear,swap};
        var actions=new[]{start,pause,skip,cancel,newTask};
        arrange+=(w,h)=>{
            bool narrow=w<740,compact=w<970;
            int cw=w-48,top=narrow?100:60;
            int actionsY=h-(narrow?104:60);
            int bottom=actionsY-218;
            int ch=bottom-84;
            Place(card,24,84,cw,ch);
            Place(sourceTitle,16,10,120,38);
            int x=narrow?16:136;
            int toolWidth=(cw-x-16-32)/5;
            for(int i=0;i<tools.Length;i++)
                Place(tools[i],x+i*(toolWidth+8),narrow?52:12,toolWidth,38);
            int destY=ch-(compact?154:122);
            Place(list,16,top,cw-32,destY-top-4);
            Place(destTitle,16,destY,136,42);
            Place(destination,154,destY,cw-298,42);
            Place(browse,cw-138,destY+3,122,36);
            Place(verify,16,destY+45,258,30);
            Place(robo,278,destY+45,235,30);
            Place(hint,compact?16:519,destY+(compact?76:45),compact?cw-32:cw-532,30);
            Place(totals,16,ch-42,cw-32,36);
            Place(phase,26,bottom+2,w-52,36);
            Place(progress,26,bottom+42,w-52,12);
            Place(speed,26,bottom+57,w-52,32);
            Place(chart,26,bottom+94,w-52,62);
            chart.Invalidate();
            Place(detail,26,bottom+158,w-52,54);
            int n=narrow?3:5;
            int bw=(cw-10*(n-1))/n;
            for(int i=0;i<actions.Length;i++)
                Place(actions[i],24+(i%n)*(bw+10),actionsY+i/n*46,bw,38);
        };
        UpdateList();
    }
    void Reset(){selectionId=null;UpdateList();}
    internal static void AppendUnique(List<string> selection,IEnumerable<string> paths){
        var known=new HashSet<string>(selection,StringComparer.OrdinalIgnoreCase);
        foreach(var path in paths)if(known.Add(path))selection.Add(path);
    }
    void Add(IEnumerable<string> paths){
        AppendUnique(sources,paths);
        Reset();
    }
    void Browse(bool source){
        using(var d=new FolderBrowserDialog{ShowNewFolderButton=false}){
            if(d.ShowDialog(this)!=DialogResult.OK)return;
            if(source)Add(new[]{d.SelectedPath});
            else{
                if(selectionId!=null&&request!=null&&request.PriorId==null&&File.Exists(Jobs.PathFor(selectionId))&&
                    !string.Equals(target,d.SelectedPath,StringComparison.OrdinalIgnoreCase)&&
                    MessageBox.Show(this,T("Continue unfinished files only? Keep the previous destination connected. Choose No for a new full copy.","只继续未完成文件？请保持旧目标盘连接。选否可重新完整复制。"),Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes){
                    target=d.SelectedPath;
                    request=new TransferRequest{Inputs=sources.ToArray(),Target=target,Verify=verified,PriorId=selectionId,
                        Volumes=request.Volumes.Where(x=>sources.Any(y=>string.Equals(Path.GetPathRoot(y),x.Key,StringComparison.OrdinalIgnoreCase))).ToDictionary(x=>x.Key,x=>x.Value)};
                    selectionId=request.Id;UpdateList();
                }else{target=d.SelectedPath;Reset();}
            }
        }
    }
    // UI estimate only. The worker always rescans and validates its own inputs.
    internal static long? SelectionBytes(string[] paths,Func<bool> stale){
        if(stale())return null;
        if(paths.Length>=64){
            string parent=Path.GetDirectoryName(paths[0]);
            if(!string.IsNullOrEmpty(parent)&&Path.IsPathRooted(parent)&&
               string.Equals(Path.GetPathRoot(parent),Path.GetPathRoot(Environment.SystemDirectory),StringComparison.OrdinalIgnoreCase)&&
               paths.All(p=>Path.GetDirectoryName(p)==parent)){
                var remaining=new HashSet<string>(paths,StringComparer.Ordinal);
                if(remaining.Count==paths.Length){
                    long sum=0;
                    try{
                        // Bound work when the user selected only a few files in a large directory.
                        foreach(var entry in new DirectoryInfo(parent).EnumerateFileSystemInfos().Take(paths.Length*2)){
                            if(stale())return null;
                            if(!remaining.Remove(entry.FullName))continue;
                            if(!(entry is FileInfo file))return null;
                            sum=checked(sum+file.Length);
                            if(remaining.Count==0)return sum;
                        }
                    }catch(UnauthorizedAccessException){}
                    catch(IOException){}
                }
            }
        }
        long total=0;
        foreach(string path in paths){
            if(stale())return null;
            var file=new FileInfo(path);
            if((file.Attributes&FileAttributes.Directory)!=0)return null;
            total=checked(total+file.Length);
        }
        return total;
    }
    async void UpdateList(){
        int current=++version;
        list.BeginUpdate();list.Items.Clear();list.Items.AddRange(sources.ToArray());list.EndUpdate();
        destination.Text=target.Length==0?T("Select a local folder","选择本地文件夹"):target;
        phase.Text=selectionId!=null?T("Resume or retry unfinished files","继续或重试未完成文件"):T("Ready to copy","等待复制");
        detail.Text=T("Drop files or folders onto the source list. Use Data Recovery for damaged drives.","拖放文件或文件夹到来源列表。故障盘请使用数据恢复。");
        if(preferRobo)detail.Text=T("Robocopy: one flat folder, 64+ small files, new output on the system SSD. Other tasks use DiskRescue.","Robocopy：系统 SSD 上的单层文件夹，至少 64 个小文件且目标文件夹为新建。其他情况使用自主引擎。");
        string path=target;var picks=sources.ToArray();
        totals.Text=picks.Length+T(" selected"," 项已选择");
        try{
            string info=await Task.Run(()=>{
                var bytes=SelectionBytes(picks,()=>current!=version);
                if(current!=version)return "";
                return (!bytes.HasValue?T("Folders counted at start","启动时统计文件夹"):Counters.Size(bytes.Value))+
                    (path==""?"":"     "+T("Free: ","可用：")+Counters.Size(new DriveInfo(Path.GetPathRoot(path)).AvailableFreeSpace));
            });
            if(current==version&&!active)totals.Text+="     ·     "+info;
        }catch{}
    }
    void Graph(object sender,PaintEventArgs e){
        var samples=history.ToArray();if(samples.Length<2)return;
        float max=Math.Max(1,samples.Max());
        var points=samples.Select((s,i)=>new PointF(i*chart.Width/119f,chart.Height-3-s/max*(chart.Height-7))).ToArray();
        e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using(var pen=new Pen(teal,2))e.Graphics.DrawLines(pen,points);
    }

    internal static Process LaunchWorker(string executable,bool prepare,bool ephemeral=false){
        var config=new ProcessStartInfo(executable,prepare?"--transfer-ready":"--transfer-worker"){
            CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,
            StandardOutputEncoding=new UTF8Encoding(false),WorkingDirectory=Path.GetDirectoryName(executable)};
        if(ephemeral)config.EnvironmentVariables["DISKRESCUE_EPHEMERAL"]="1";
        var process=Process.Start(config);
        try{
            if(prepare){
                var read=process.StandardOutput.ReadLineAsync();
                if(!read.Wait(15000)||read.Result!="ready")throw new IOException("Transfer startup failed");
            }
            return process;
        }catch{ReleaseIdle(process);throw;}
    }
    internal static bool ReleaseIdle(Process process){
        using(process){
            try{process.StandardInput.Close();}catch(IOException){}
            return process.WaitForExit(5000)&&process.ExitCode==0;
        }
    }
    internal static bool PrepareOnReview(string setting)=>setting==null||setting=="1";
    internal static async Task DiscardPreparation(Task<Process> pending){
        if(pending==null)return;
        try{
            var idle=await pending.ConfigureAwait(false);
            await Task.Run(()=>ReleaseIdle(idle)).ConfigureAwait(false);
        }catch{ /* No request has been sent. */ }
    }
    internal static async Task<Process> TakePreparation(Task<Process> pending){
        if(pending==null)return null;
        if(!pending.IsCompleted&&await Task.WhenAny(pending,Task.Delay(250)).ConfigureAwait(false)!=pending){
            _=DiscardPreparation(pending);
            return null;
        }
        try{
            var idle=await pending.ConfigureAwait(false);
            if(!idle.HasExited)return idle;
            idle.Dispose();
        }catch{ /* Fall back only while no job was submitted. */ }
        return null;
    }
    async void Begin(){
        if(active||sources.Count==0||target.Length==0){
            if(!active)detail.Text=T("Select a source and destination first.","请先选择来源和目标文件夹。");return;
        }
        string exe=Application.ExecutablePath;
        Task<Process> pending=null;
        using(var review=new BrandedForm{Text=T("Confirm copy","确认复制"),Width=760,Height=480,StartPosition=FormStartPosition.CenterParent,Font=small,BackColor=light}){
            var inputs=new ListBox{Left=20,Top=55,Width=700,Height=195,HorizontalScrollbar=true};
            inputs.Items.AddRange(sources.ToArray());review.Controls.Add(inputs);
            L(review,T("Sources","来源")+"   ·   "+sources.Count,20,8,700,40,medium);
            review.Controls.Add(new TextBox{ReadOnly=true,Text=target,Left=20,Top=270,Width=700});
            L(review,(verified?"SHA-256":preferRobo?T("Fast · Prefer Robocopy","快速 · 优先 Robocopy"):T("Fast Copy","快速复制"))+T(" · Keep both · Originals retained"," · 重名保留两份 · 保留原件"),20,313,700,36);
            var back=new Button{Left=385,Top=373,Height=40,Width=145,Text=T("Cancel","取消"),DialogResult=DialogResult.Cancel};
            var ok=new Button{Left=548,Top=373,Height=40,Width=170,Text=T("Confirm and copy","确认复制"),DialogResult=DialogResult.OK};
            review.Controls.AddRange(new Control[]{back,ok});review.AcceptButton=back;review.CancelButton=back;
            inputs.IntegralHeight=false;
            inputs.Anchor=AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left|AnchorStyles.Right;
            foreach(Control c in review.Controls){
                if(c.Top>=270)c.Anchor=AnchorStyles.Bottom|AnchorStyles.Right|(c is Button?AnchorStyles.None:AnchorStyles.Left);
            }
            AdaptiveDialog.Fit(review,740,430);
            Guide.Bind(review,Preferences.English);
            review.Shown+=(s,e)=>back.Focus();
#if TRANSFER_PREVIEW
            if(PrepareOnReview(Environment.GetEnvironmentVariable("DISKRESCUE_PREPARE_WORKER")))
                pending=Task.Run(()=>LaunchWorker(exe,true));
#endif
            if(review.ShowDialog(this)!=DialogResult.OK){
                _=DiscardPreparation(pending);
                return;
            }
        }
        if(selectionId==null)request=new TransferRequest{Inputs=sources.ToArray(),Target=target,Verify=verified};
        request.PreferRobo=preferRobo;
        request.Protected=Preferences.Protected.Union(request.Protected).ToArray();request.Chinese=!Preferences.English;
        selectionId=request.Id;
        version++; // Stop outstanding size estimates before the real copy starts.
        active=true;stopping=false;pauseOnStart=false;history.Clear();
        foreach(var b in controls)b.Enabled=false;
        pause.Enabled=skip.Enabled=cancel.Enabled=false;
        live=new TransferProgress();lastTick=lastMoved=lastBytes=lastFiles=0;
        elapsed.Restart();timer.Start();
        try{
            var prepared=await TakePreparation(pending);
            using(var process=prepared??await Task.Run(()=>LaunchWorker(exe,false))){
                if(pauseOnStart){process.StandardInput.Close();live.Phase="Paused";return;}
                await Task.Run(()=>{
                    var payload=new UTF8Encoding(false).GetBytes(Jobs.Json(request)+"\n");
                    process.StandardInput.BaseStream.Write(payload,0,payload.Length);
                    process.StandardInput.BaseStream.Flush();
                });
                child=process;
                pause.Enabled=skip.Enabled=cancel.Enabled=true;
                if(pauseOnStart)Send("pause");
                await Task.Run(()=>{
                    string line;
                    while((line=process.StandardOutput.ReadLine())!=null)live=Jobs.Parse<TransferProgress>(line);
                    process.WaitForExit();
                    if(process.ExitCode!=0&&live.Phase!="Error")throw new IOException("Worker ended unexpectedly");
                });
            }
        }catch(Exception ex){live=new TransferProgress{Phase="Error",Note=ex.Message};}
        finally{
            child=null;timer.Stop();elapsed.Stop();active=false;stopping=false;Tick();
            foreach(var b in controls)b.Enabled=true;
            pause.Enabled=skip.Enabled=cancel.Enabled=false;
            if(live.Phase=="Completed"){selectionId=null;start.Text=T("Copy again","再次复制");}
            else start.Text=T("Resume / Retry","继续 / 重试");
            try{request=Jobs.Parse<TransferRequest>(File.ReadAllText(Jobs.PathFor(request.Id)));}catch{}
        }
    }
    void Send(string cmd){
        if(!active||child==null||stopping)return;
        if(cmd!="skip")stopping=true;
        try{
            var bytes=Encoding.UTF8.GetBytes(cmd+(cmd=="skip"?":"+live.Current:"")+"\n");
            child.StandardInput.BaseStream.Write(bytes,0,bytes.Length);child.StandardInput.BaseStream.Flush();
        }catch{}
    }
    void Tick(){
        var p=live;
        long now=elapsed.ElapsedMilliseconds;
        long completed=p.Good+p.Failed+p.Skipped;
        if(p.Traffic!=lastBytes||p.Activity!=lastActivity||(p.Phase=="Scanning"?p.Count:completed)!=lastFiles)lastMoved=now;
        lastActivity=p.Activity;
        lastFiles=p.Phase=="Scanning"?p.Count:completed;
        double rate=(p.Traffic-lastBytes)*1000d/Math.Max(1,now-lastTick);
        double avg=p.Traffic*1000d/Math.Max(now,1);
        lastTick=now;lastBytes=p.Traffic;
        history.Enqueue((float)Math.Max(0,rate));if(history.Count>120)history.Dequeue();chart.Invalidate();
        long done=Math.Min(p.Total,p.Bytes+p.InFlight);
        progress.Style=active&&p.Phase=="Scanning"?ProgressBarStyle.Marquee:ProgressBarStyle.Continuous;
        progress.Value=p.Phase=="Completed"?1000:p.Total==0?0:(int)(1000d*done/p.Total);
        string eta=avg<=0?"—":TimeSpan.FromSeconds(Math.Min(31536000,(p.Total-done)/avg)).ToString(@"d\.hh\:mm\:ss");
        phase.Text=stopping?T("Stopping after pending I/O…","正在等待读写结束…"):active&&now-lastMoved>=10000?
            WaitMessage(now-lastMoved):
            Local(p.Phase)+"    "+Counters.Size(done)+" / "+Counters.Size(p.Total);
        speed.Text=T("Current ","当前 ")+Counters.Size((long)rate)+"/s     "+T("Average ","平均 ")+Counters.Size((long)avg)+"/s     ETA "+eta+"     "+T("Workers ","并发 ")+p.Workers;
        totals.Text=T("Files ","文件 ")+p.Count+"     ✓ "+p.Good+"     × "+p.Failed+"     ↷ "+p.Skipped+"       "+T("Free at scan: ","扫描时可用：")+Counters.Size(p.Free);
        if(active)skip.Enabled=child!=null&&p.Backend!="Robocopy";
        detail.Text=(active?p.Backend+" · "+p.Current+"\r\n":"")+p.Note;
    }
    internal static string WaitMessage(long ms)=>ms<10000?"":T("Waiting for device","等待设备响应")+
        (ms>=30000?T("   ·   Wait, pause or cancel","   ·   可等待、暂停或取消"):"");
}
