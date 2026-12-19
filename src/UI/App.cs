using System;
using System.Linq;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using System.IO.Compression;
using System.Xml;
using System.Text;
using System.Globalization;

static class Program {
    [STAThread] public static void Main(string[] args){
        if(args.Length==4&&args[0]=="--retry-journal"){
            try{Environment.ExitCode=RetryJournal.Run(args[1],args[2],int.Parse(args[3]));}
            catch(Exception ex){Console.Error.WriteLine(ex.Message);Environment.ExitCode=2;}
            return;
        }
        if(args.Length==1&&args[0]=="--transfer-worker"){Environment.ExitCode=Jobs.Worker();return;}
#if TRANSFER_PREVIEW
        if(args.Length==1&&args[0]=="--transfer-ready"){Environment.ExitCode=Jobs.Worker(true);return;}
#endif
        if(args.Length>0&&args[0]=="--pdf-pages"){try{Environment.ExitCode=Render.Worker(args);}catch{Environment.ExitCode=10;}return;}
        if(args.Length>0&&args[0]=="--read-usb"){try{UsbSource.Serve(args);}catch{}return;}
        StartDesktop();
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void StartDesktop(){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException+=(o,e)=>MessageBox.Show(e.Exception.Message,"DiskRescue");
        Preferences.Load();
        Lesson.AutoStart=true;
        Application.Run(new Shell());
    }
}
static class AdaptiveDialog {
    // Preserve a usable logical content size even on short, high-DPI screens.
    public static void Fit(Form dialog,int minWidth,int minHeight){
        var viewport=new Panel{Dock=DockStyle.Fill,AutoScroll=true};
        var content=new Panel{Size=dialog.ClientSize};
        content.Controls.AddRange(dialog.Controls.Cast<Control>().ToArray());
        viewport.Controls.Add(content);
        dialog.Controls.Add(viewport);
        dialog.AutoScaleDimensions=new SizeF(96,96);
        dialog.AutoScaleMode=AutoScaleMode.Dpi;
        Action sizeContent=()=>{
            float scale=dialog.DeviceDpi/96f;
            content.Size=new Size(Math.Max(viewport.ClientSize.Width,(int)Math.Ceiling(minWidth*scale)),
                                  Math.Max(viewport.ClientSize.Height,(int)Math.Ceiling(minHeight*scale)));
        };
        viewport.SizeChanged+=(s,e)=>sizeContent();
        dialog.Load+=(s,e)=>{
            var area=Screen.FromControl(dialog).WorkingArea;
            dialog.MinimumSize=new Size(Math.Min(520,area.Width),Math.Min(350,area.Height));
            dialog.Size=new Size(Math.Min(dialog.Width,area.Width),Math.Min(dialog.Height,area.Height));
            dialog.Location=new Point(Math.Max(area.Left,Math.Min(area.Right-dialog.Width,dialog.Left)),
                                      Math.Max(area.Top,Math.Min(area.Bottom-dialog.Height,dialog.Top)));
            sizeContent();
        };
    }
}
static class Preview {
    public static string Word(byte[] data){
        using(var z=new ZipArchive(new MemoryStream(data),ZipArchiveMode.Read)){
            var e=z.GetEntry("word/document.xml");
            if(e==null||e.Length>12582912)throw new InvalidDataException("Word XML absent or too large");
            var t=new StringBuilder();
            using(var s=e.Open())
            using(var x=XmlReader.Create(s,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=12582912})){
                while(x.Read()&&t.Length<300000){
                    if(x.NodeType==XmlNodeType.Text)t.Append(x.Value);
                    if(x.NodeType==XmlNodeType.EndElement&&x.LocalName=="p")t.AppendLine();
                }
            }return t.ToString();
        }
    }
    public static string Hex(byte[] b){
        var t=new StringBuilder();
        for(int i=0;i<Math.Min(b.Length,4096);i+=16)t.AppendLine(i.ToString("X6")+"    "+BitConverter.ToString(b,i,Math.Min(16,b.Length-i)).Replace('-',' '));
        return t.ToString();
    }
}
partial class MainWindow:Form {
    readonly Panel scanStrip=new Panel{Dock=DockStyle.Bottom,Height=20,Visible=false};
    bool en=Preferences.English,busy,sync,showDeleted;
    string T(string zh,string english)=>en?english:zh;
    readonly Color navy=Color.FromArgb(19,37,58),teal=Color.FromArgb(0,111,105),light=Color.FromArgb(239,244,247);
    readonly ComboBox devices=new ComboBox(),parts=new ComboBox();
    readonly TreeView tree=new TreeView();
    readonly ListView files=new ListView();
    readonly TextBox search=new TextBox(),diagnosis=new TextBox(),dest=new TextBox();
    readonly Label caption=new Label(),status=new Label(),count=new Label(),summary=new Label(),findLabel=new Label(),place=new Label();
    readonly CheckBox deleted=new CheckBox();
    readonly ProgressBar progress=new ProgressBar();
    readonly List<Tuple<Control,string,string>> terms=new List<Tuple<Control,string,string>>();
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=350};
    readonly List<Control> lockable=new List<Control>();
    Button stop;
    IBlockSource source;ExFat fs;
    Counters stats;
    CancellationTokenSource token;
    Entry current;
    int column=0;bool asc=true;
    HashSet<Entry> selected=new HashSet<Entry>();
    string journal;
    string info="";
    Font normal=new Font("Microsoft YaHei UI",9),head=new Font("Segoe UI",15,FontStyle.Bold);
    void Term(Control c,string zh,string eng){
        terms.Add(Tuple.Create(c,zh,eng));c.Text=T(zh,eng);
    }
    Button B(string zh,string eng,int w,Action action,bool main=false,bool always=false){
        var b=new Button{Width=w,Height=33,FlatStyle=FlatStyle.Flat,BackColor=main?teal:Color.White,ForeColor=main?Color.White:navy,Cursor=Cursors.Hand,Margin=new Padding(3,5,3,3)};
        b.FlatAppearance.BorderSize=main?0:1;b.FlatAppearance.BorderColor=Color.FromArgb(198,211,220);
        Term(b,zh,eng);b.Click+=(o,e)=>{try{action();}catch(Exception x){Error(x);}};
        if(!always)lockable.Add(b);return b;
    }
    static void Fit(Control c){c.Dock=DockStyle.Fill;c.Margin=new Padding(2);}
    FlowLayoutPanel Flow()=>new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty};
    TableLayoutPanel Grid(params int[] heights){
        var panel=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=heights.Length,Margin=Padding.Empty};
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        foreach(var h in heights)panel.RowStyles.Add(new RowStyle(h==0?SizeType.Percent:SizeType.Absolute,h==0?100:h));
        return panel;
    }
    void AddRow(TableLayoutPanel layout,int row,Control c){layout.Controls.Add(c,0,row);}
    public MainWindow(){
        Text="DiskRescue   •   Data Recovery   |   1.4.0-beta   ·   zy051106";Font=normal;BackColor=light;ForeColor=navy;
        StartPosition=FormStartPosition.CenterScreen;MinimumSize=new Size(700,510);Size=new Size(1270,815);
        AutoScaleDimensions=new SizeF(96,96);
        AutoScaleMode=AutoScaleMode.Dpi;
        var viewport=new Panel{Dock=DockStyle.Fill,AutoScroll=true};
        Controls.Add(viewport);
        var layout=Grid(63,45,45,0,34,44,12,37,47);
        layout.Dock=DockStyle.None;layout.Size=new Size(1240,760);
        viewport.Controls.Add(layout);
        SmartBar(layout);
        var banner=new Panel{Dock=DockStyle.Fill,BackColor=navy,Margin=Padding.Empty,Padding=new Padding(16,0,15,0)};
        var brand=new Label{Dock=DockStyle.Left,Text="DiskRescue",Width=150,Font=head,ForeColor=Color.White,TextAlign=ContentAlignment.MiddleLeft};
        caption.Dock=DockStyle.Fill;caption.ForeColor=Color.FromArgb(131,225,207);caption.TextAlign=ContentAlignment.MiddleLeft;
        Term(caption,"保存到另一块磁盘，避免覆盖原件","Save to another disk to protect originals.");
        var lang=B("English","简体中文",100,()=>{en=!en;Preferences.Set(en);Translate();});lang.Dock=DockStyle.Right;
        var tutorial=B("新手教程","Tutorial",110,()=>Lesson.Open(this,false,true));
        tutorial.Dock=DockStyle.Left;
        var lp=new Panel{Dock=DockStyle.Right,Width=216,Padding=new Padding(0,14,0,14)};
        lp.Controls.AddRange(new Control[]{tutorial,lang});
        banner.Controls.AddRange(new Control[]{caption,brand,lp});AddRow(layout,0,banner);
        var row=Flow();row.Padding=new Padding(9,2,0,0);AddRow(layout,1,row);
        devices.DropDownStyle=parts.DropDownStyle=ComboBoxStyle.DropDownList;
        devices.Width=295;parts.Width=258;devices.Margin=parts.Margin=new Padding(4,9,4,0);
        row.Controls.AddRange(new Control[]{devices,B("刷新","Refresh",77,RefreshDisks),B("连接 USB","Open USB",96,OpenUsb,true),
            B("打开镜像","Open image",102,OpenImage),parts,B("诊断与索引","Diagnose",115,Index,true)});
        parts.SelectedIndexChanged+=(o,e)=>{if(!busy)ClearIndex();};
        var tools=Flow();tools.Padding=new Padding(9,0,0,0);AddRow(layout,2,tools);
        var hex=B("预览","Preview",82,ShowFile);
        deleted.AutoSize=true;deleted.Margin=new Padding(10,12,8,0);
        Term(deleted,"显示删除记录","Show deleted");
        deleted.CheckedChanged+=(o,e)=>{
            showDeleted=deleted.Checked;
            if(!showDeleted)selected.RemoveWhere(f=>f.Deleted);
            PopulateTree();
        };
        Term(findLabel,"搜索","Find");findLabel.AutoSize=true;findLabel.Margin=new Padding(8,13,0,0);
        search.Width=155;search.Margin=new Padding(5,9,5,0);
        search.TextChanged+=(o,e)=>DisplayFiles();
        tools.Controls.AddRange(new Control[]{B("扇区检测","Read test",90,Scan),B("制作镜像","Create image",115,MakeImage),
            hex,B("选择整个文件夹","Select folder",126,SelectAll),B("清空选择","Clear",83,ClearSelection),deleted,findLabel,search,
            B("载入任务","Resume job",109,Resume)});
        var split=new SplitContainer{Dock=DockStyle.Fill,Width=1200,SplitterDistance=268,Panel1MinSize=160,Panel2MinSize=410,Margin=new Padding(12,4,12,0),SplitterWidth=6};
        AddRow(layout,3,split);
        var right=new SplitContainer{Orientation=Orientation.Horizontal,Dock=DockStyle.Fill,Height=510,SplitterDistance=340,Panel1MinSize=115,Panel2MinSize=65,SplitterWidth=6};
        split.Panel2.Controls.Add(right);
        Fit(tree);tree.CheckBoxes=true;tree.BorderStyle=BorderStyle.None;tree.ItemHeight=26;tree.HideSelection=false;
        tree.AfterSelect+=(o,e)=>{if(!sync&&e.Node.Tag is Entry){current=(Entry)e.Node.Tag;search.Text="";DisplayFiles();}};
        tree.AfterCheck+=(o,e)=>{if(!sync){Toggle((Entry)e.Node.Tag,e.Node.Checked);RefreshMarks();DisplayFiles();}};
        split.Panel1.Controls.Add(tree);Fit(files);files.View=View.Details;files.FullRowSelect=true;files.CheckBoxes=true;
        files.MultiSelect=false;files.BorderStyle=BorderStyle.None;files.HideSelection=false;
        files.ItemChecked+=(o,e)=>{if(!sync&&e.Item.Tag is Entry){
            Toggle((Entry)e.Item.Tag,e.Item.Checked);RefreshMarks();
            sync=true;foreach(ListViewItem item in files.Items)if(item.Tag is Entry)item.Checked=selected.Contains((Entry)item.Tag);sync=false;
        }};
        files.DoubleClick+=(o,e)=>{if(!busy)ShowFile();};
        files.ColumnClick+=(o,e)=>{if(column==e.Column)asc=!asc;else{column=e.Column;asc=true;}DisplayFiles();};
        right.Panel1.Controls.Add(files);
        Fit(diagnosis);diagnosis.Multiline=true;diagnosis.ReadOnly=true;diagnosis.BackColor=Color.FromArgb(246,249,251);
        diagnosis.ForeColor=navy;diagnosis.ScrollBars=ScrollBars.Both;diagnosis.WordWrap=false;diagnosis.BorderStyle=BorderStyle.None;
        scanStrip.Paint+=(o,e)=>{
            var bins=stats?.ReadMap;if(bins==null)return;
            for(int i=0;i<bins.Length;i++){
                int x=i*scanStrip.Width/bins.Length,w=(i+1)*scanStrip.Width/bins.Length-x;
                e.Graphics.FillRectangle(bins[i]==2?Brushes.Firebrick:bins[i]==1?Brushes.Teal:Brushes.LightGray,x,3,Math.Max(w-1,1),14);
            }
        };
        right.Panel2.Controls.AddRange(new Control[]{diagnosis,scanStrip});Fit(count);count.Padding=new Padding(12,0,0,0);count.TextAlign=ContentAlignment.MiddleLeft;count.ForeColor=teal;
        AddRow(layout,4,count);
        var bottom=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=5,RowCount=1,Padding=new Padding(9,0,9,0),Margin=Padding.Empty};
        foreach(int width in new[]{85,0,90,154,110})bottom.ColumnStyles.Add(new ColumnStyle(width==0?SizeType.Percent:SizeType.Absolute,width==0?100:width));
        Fit(place);place.TextAlign=ContentAlignment.MiddleLeft;Term(place,"保存位置","Save to");
        dest.Dock=DockStyle.Fill;dest.Margin=new Padding(4,10,4,0);
        dest.Text=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Documents","USB-Recovery");
        stop=B("暂停","Pause",101,()=>{token?.Cancel();status.Text=T("等待当前读取结束…","Finishing current read…");},false,true);stop.Enabled=false;
        bottom.Controls.AddRange(new Control[]{place,dest,B("浏览…","Browse…",83,Choose),B("恢复所选文件","Recover selected",145,Recover,true),stop});
        AddRow(layout,5,bottom);Fit(progress);progress.Margin=new Padding(12,2,12,2);progress.Maximum=1000;AddRow(layout,6,progress);
        var bar=new Panel{Dock=DockStyle.Fill,Padding=new Padding(10,0,10,0)};
        status.Dock=DockStyle.Fill;summary.Dock=DockStyle.Right;summary.Width=465;summary.TextAlign=ContentAlignment.MiddleRight;
        status.AutoEllipsis=true;status.TextAlign=ContentAlignment.MiddleLeft;bar.Controls.AddRange(new Control[]{status,summary});AddRow(layout,7,bar);
        lockable.AddRange(new Control[]{devices,parts,tree,files,search,deleted,dest});
        timer.Tick+=(o,e)=>TickProgress();
        var bars=new[]{row,tools,(FlowLayoutPanel)layout.GetControlFromPosition(0,8)};
        foreach(var strip in bars)strip.WrapContents=true;
        bool arranging=false;
        Action fitWorkspace=()=>{
            if(arranging||viewport.ClientSize.Width<=0||WindowState==FormWindowState.Minimized)return;
            arranging=true;
            try{
                float ratio=DeviceDpi/96f;
                for(int pass=0;pass<3;pass++){
                    var size=viewport.ClientSize;
                    int width=Math.Max((int)Math.Ceiling(660*ratio),size.Width);
                    layout.SuspendLayout();
                    try{
                        foreach(var strip in bars){
                            int index=layout.GetRow(strip);
                            int height=strip.GetPreferredSize(new Size(width,0)).Height;
                            layout.RowStyles[index].Height=Math.Max((int)Math.Ceiling(45*ratio),height+2);
                        }
                        int fixedRows=layout.RowStyles.Cast<RowStyle>().Where(r=>r.SizeType==SizeType.Absolute).Sum(r=>(int)Math.Ceiling(r.Height));
                        layout.Size=new Size(width,Math.Max(size.Height,fixedRows+(int)Math.Ceiling(240*ratio)));
                        summary.Width=Math.Min(width/2,(int)(465*ratio));
                    }finally{layout.ResumeLayout(true);}
                    if(viewport.ClientSize==size)break;
                }
            }finally{arranging=false;}
        };
        viewport.SizeChanged+=(o,e)=>fitWorkspace();
        files.SizeChanged+=(o,e)=>SizeColumns();
        Shown+=(o,e)=>{
            var area=Screen.FromControl(this).WorkingArea;
            if(Width>area.Width||Height>area.Height){
                MinimumSize=new Size(Math.Min(area.Width,700),Math.Min(area.Height,510));
                WindowState=FormWindowState.Maximized;
            }
            Translate();fitWorkspace();RefreshDisks();
        };
        FormClosing+=(o,e)=>{if(busy){token.Cancel();e.Cancel=true;status.Text=T("任务暂停后请再关闭","Close again after pause");}else source?.Dispose();};
    }
    void SizeColumns(){
        if(files.Columns.Count!=6)return;
        int spare=files.ClientSize.Width-SystemInformation.VerticalScrollBarWidth-
            Enumerable.Range(1,4).Sum(i=>files.Columns[i].Width);
        files.Columns[0].Width=Math.Max(188*DeviceDpi/96,spare/2);
        files.Columns[5].Width=Math.Max(180*DeviceDpi/96,spare-files.Columns[0].Width);
    }
    void Translate(){
        foreach(var t in terms)t.Item1.Text=T(t.Item2,t.Item3);
        Guide.Bind(this,en);
        files.Columns.Clear();
        string[] names=en?new[]{"File name","Size","Modified","Status","Cluster","Source folder"}:new[]{"文件名","大小","修改时间","状态","起始簇","所在文件夹"};
        int[] width={252,100,139,145,85,320};for(int i=0;i<6;i++)files.Columns.Add(names[i],width[i]*DeviceDpi/96);
        SizeColumns();
        DisplayFiles();Totals();
        if(source==null){
            diagnosis.Text=T(
                "  01   选择 U 盘并点击「连接 USB」，或直接打开 .dd 镜像。\r\n  02   核对型号、容量和分区，再点「诊断与索引」。双击文件可预览。\r\n  03   勾选文件夹，确认保存到另一块磁盘。优先导出重要文件。\r\n\r\n  如果 Windows 提示格式化，请取消。设备频繁断开时请停止扫描。",
                "  01   Choose a device and select Open USB, or open a .dd image.\r\n  02   Check the model, capacity and partition. Select Diagnose. Double-click to preview.\r\n  03   Check folders and recover to another disk. Start with essential files.\r\n\r\n  Cancel Windows format prompts. Stop if the device keeps disconnecting.");
            status.Text=T("请选择 USB 或镜像，点击「诊断与索引」","Select USB or image, then Diagnose");
        }
    }
    void Error(Exception ex){MessageBox.Show(this,ex.Message,"DiskRescue",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
    async void RefreshDisks(){
        devices.Items.Clear();
        try{var candidates=await Task.Run(()=>Usb.All());if(IsDisposed||busy)return;
            foreach(var d in candidates)devices.Items.Add(d);
            if(devices.Items.Count>0)devices.SelectedIndex=0;
            else status.Text=T("未发现可用 USB，可打开镜像","No USB found. Open a disk image.");
        }catch(Exception ex){status.Text=ex.Message;}
    }
    void ClearIndex(){
        localPaths=null;
        scanStrip.Visible=false;diagnosis.ForeColor=navy;search.Text="";
        fs=null;current=null;selected.Clear();tree.Nodes.Clear();files.Items.Clear();journal=null;diagnosis.Text=info;Totals();
    }
    void Connect(IBlockSource next,string title){
        source?.Dispose();source=next;parts.Items.Clear();
        info=title+"    •    "+Counters.Size(next.Length)+"    •    READ ONLY\r\n";ClearIndex();
        Run((ct,p)=>ExFat.Partitions(next),list=>{
            foreach(var part in list)parts.Items.Add(part);
            if(list.Count>0)parts.SelectedIndex=0;
            diagnosis.Text=info+String.Join("\r\n",list);
            status.Text=T("已连接，请核对来源并点击「诊断与索引」","Connected. Verify the source and select Diagnose.");
        });
    }
    void OpenUsb(){
        var u=devices.SelectedItem as Usb;if(u==null)return;
        if(!Guide.Approve(this,en,Guide.Name("usb",en),u.ToString()))return;
        Run((ct,p)=>new UsbSource(u),opened=>{
            Preferences.Protected.Add(u.Number);
            BeginInvoke(new Action(()=>Connect(opened,u.ToString())));
        });
    }
    void OpenImage(){
        using(var d=new OpenFileDialog{Filter="Disk image|*.dd;*.img;*.raw;*.bin|All|*.*"})
            if(d.ShowDialog(this)==DialogResult.OK)Connect(new ImageSource(d.FileName),d.FileName);
    }
    void Index(){
        var part=parts.SelectedItem as Part;if(part==null){status.Text=T("请先连接磁盘","Open a disk first");return;}
        if(!Guide.Approve(this,en,Guide.Name("index",en),info+"\r\n"+part))return;
        ClearIndex();
        Run((ct,p)=>{
            var v=new ExFat(source,part);v.Index(ct,n=>p.Current="Index / 索引  "+n.ToString("N0"));return v;
        },v=>{
            fs=v;diagnosis.Text=info+part+"\r\n"+String.Join("\r\n",v.Report);
            PopulateTree();status.Text=T("索引完成，勾选文件夹可包含所有子文件夹","Index ready. Check folders to include subfolders.");
        });
    }
    void TickProgress(){
        if(stats?.ReadMap!=null){scanStrip.Visible=true;scanStrip.Invalidate();}
        if(stats==null)return;
        if(stats.Current!="")status.Text=stats.Current;
        summary.Text=stats.Current.StartsWith("检测 /")?stats.Done+" / "+stats.Total+"    ✓ "+stats.Good+"   ! "+stats.Failed:stats.Stats();
        if(stats.Total>0){progress.Style=ProgressBarStyle.Continuous;progress.Value=(int)Math.Min(1000,stats.Done*1000.0/stats.Total);}
    }
    async void Run<R>(Func<CancellationToken,Counters,R> work,Action<R> finished){
        if(busy)return;
        busy=true;scanStrip.Visible=false;foreach(var c in lockable)c.Enabled=false;
        stop.Enabled=true;stats=new Counters();token=new CancellationTokenSource();timer.Start();
        status.Text=T("正在读取…","Reading…");progress.Value=0;progress.Style=ProgressBarStyle.Marquee;
        try{
            var result=await Task.Run(()=>work(token.Token,stats));TickProgress();progress.Value=1000;
            status.Text=T("完成","Done");finished(result);
        }catch(OperationCanceledException){TickProgress();status.Text=T("已暂停。文件恢复可用「载入任务」继续","Paused. Resume job is available for file recovery.");}
        catch(Exception ex){TickProgress();status.Text=ex.Message;Error(ex);}
        finally{
            timer.Stop();token.Dispose();busy=false;stop.Enabled=false;progress.Style=ProgressBarStyle.Continuous;
            foreach(var c in lockable)c.Enabled=true;
            EndSmart();
        }
    }
    void PopulateTree(){
        if(fs==null&&localPaths==null)return;
        sync=true;tree.BeginUpdate();tree.Nodes.Clear();
        tree.BeforeExpand-=ExpandFolder;tree.BeforeExpand+=ExpandFolder;
        if(IsHandleCreated&&RootEntry.Children.Any(e=>e.Directory)){
            var top=FolderNode(RootEntry);tree.Nodes.Add(top);top.Expand();tree.SelectedNode=top;
            current=RootEntry;tree.EndUpdate();sync=false;DisplayFiles();Totals();return;
        }
        Func<Entry,TreeNode> make=null;
        make=e=>{
            var node=new TreeNode((e.Deleted?"× ":"")+e.Name){Tag=e,Checked=selected.Contains(e)};
            if(e.Deleted||e.Suspect)node.ForeColor=Color.DarkOrange;
            foreach(var c in e.Children.Where(x=>x.Directory&&(!x.Deleted||showDeleted)).OrderBy(x=>x.Name))node.Nodes.Add(make(c));
            return node;
        };
        var root=make(RootEntry);tree.Nodes.Add(root);root.Expand();tree.SelectedNode=root;
        current=RootEntry;tree.EndUpdate();sync=false;DisplayFiles();Totals();
    }
    TreeNode FolderNode(Entry e){
        var node=new TreeNode((e.Deleted?"× ":"")+e.Name){Tag=e,Checked=selected.Contains(e)};
        if(e.Deleted||e.Suspect)node.ForeColor=Color.DarkOrange;
        if(e.Children.Any(x=>x.Directory&&(showDeleted||!x.Deleted)))node.Nodes.Add("…");
        return node;
    }
    async void ExpandFolder(object sender,TreeViewCancelEventArgs args){
        var node=args.Node;
        if(node.Nodes.Count!=1||node.Nodes[0].Tag!=null)return;
        var e=(Entry)node.Tag;bool include=showDeleted;
        var children=await Task.Run(()=>e.Children.Where(x=>x.Directory&&(include||!x.Deleted)).OrderBy(x=>x.Name).ToArray());
        if(IsDisposed||node.TreeView!=tree)return;
        node.Nodes.Clear();
        foreach(var child in children)node.Nodes.Add(FolderNode(child));
        node.Expand();
    }
    void Totals(){
        var filesOnly=selected.Where(e=>!e.Directory).ToArray();
        long size=filesOnly.Sum(e=>e.Size);
        count.Text=T($"已选 {filesOnly.Length:N0} 个文件   ·   {Counters.Size(size)}     |    预留 10 GiB     |    问题记录 {fs?.Warnings??0:N0}",
            $"{filesOnly.Length:N0} files selected   ·   {Counters.Size(size)}     |    10 GiB reserve     |    {fs?.Warnings??0:N0} alerts");
    }
    void Toggle(Entry e,bool on){
        journal=null;
        foreach(var c in e.Walk().Where(x=>showDeleted||!x.Deleted)){
            if(on)selected.Add(c);else selected.Remove(c);
        }
        if(RootEntry!=null){
            foreach(var dir in RootEntry.Walk().Where(f=>f.Directory).Reverse()){
                if(dir.Children.Count==0)continue;
                if(dir.Children.Any(f=>showDeleted||!f.Deleted)&&dir.Children.Where(f=>showDeleted||!f.Deleted).All(f=>selected.Contains(f)))selected.Add(dir);
                else selected.Remove(dir);
            }
        }
        Totals();
    }
    void SelectAll(){if(current!=null){Toggle(current,true);RefreshMarks();DisplayFiles();}}
    void ClearSelection(){selected.Clear();journal=null;RefreshMarks();DisplayFiles();Totals();}
    void RefreshMarks(){
        sync=true;
        Action<TreeNode> refresh=null;
        refresh=n=>{if(n.Tag is Entry)n.Checked=selected.Contains((Entry)n.Tag);foreach(TreeNode c in n.Nodes)refresh(c);};
        foreach(TreeNode n in tree.Nodes)refresh(n);
        sync=false;
    }
    int viewRevision;
    async void DisplayFiles(){
        int revision=++viewRevision;
        if(current==null)return;
        var origin=current;
        var root=RootEntry;
        var q=search.Text.Trim();
        int sort=column;
        bool increasing=asc,include=showDeleted;
        Func<Entry[]> collect=()=>{
            var list=(q.Length==0?origin.Children.AsEnumerable():origin.Walk().Skip(1).Where(e=>e.Name.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0))
                .Where(e=>!e.Deleted||include);
            Func<Entry,IComparable> field=e=>{
                switch(sort){case 1:return e.Size;case 2:return e.Time;case 3:return e.Issue;case 4:return e.Cluster;case 5:return e.PathInSource;default:return e.Name;}
            };
            var groups=list.OrderByDescending(e=>e.Directory);
            return (increasing?groups.ThenBy(field):groups.ThenByDescending(field)).Take(15001).ToArray();
        };
        Entry[] rows;
        if(IsHandleCreated&&(q.Length>0||origin.Children.Count>400)){
            files.Items.Clear();
            await Task.Delay(140);
            if(IsDisposed||revision!=viewRevision||root!=RootEntry)return;
            rows=await Task.Run(collect);
            if(IsDisposed||revision!=viewRevision||root!=RootEntry)return;
        }else rows=collect();
        sync=true;files.BeginUpdate();
        try{
            files.Items.Clear();
            int n=0;
            foreach(var e in rows){
                if(++n>15000){status.Text=T("仅显示前 15,000 行，请缩小搜索范围。全选文件夹仍包含全部文件","View limited to 15,000. Refine search. Select tree includes all files.");break;}
                string flag=e.Suspect?T("有异常","Warning"):e.Deleted?T("删除候选","Deleted"):e.Directory?T("文件夹","Folder"):T("已索引","Indexed");
                var item=new ListViewItem(new[]{e.Name,e.Directory?"—":Counters.Size(e.Size),e.Time==default(DateTime)?"":e.Time.ToString("yyyy-MM-dd HH:mm"),flag,e.Cluster.ToString(),e.PathInSource.Substring(0,e.PathInSource.LastIndexOf('/'))}){
                    Tag=e,Checked=selected.Contains(e),ForeColor=e.Suspect||e.Deleted?Color.DarkOrange:navy,ToolTipText=e.Issue};
                files.Items.Add(item);
                if(n%350==0&&IsHandleCreated){
                    files.EndUpdate();sync=false;
                    await Task.Yield();
                    if(IsDisposed||revision!=viewRevision||root!=RootEntry){return;}
                    sync=true;files.BeginUpdate();
                }
            }
            files.ShowItemToolTips=true;
        }finally{if(sync&&!IsDisposed){files.EndUpdate();sync=false;}}
    }
    void ShowFile(){
        if(files.SelectedItems.Count==0)return;
        var e=(Entry)files.SelectedItems[0].Tag;
        if(e.Directory){
            Action<TreeNode> go=null;go=n=>{if(n.Tag==e){tree.SelectedNode=n;n.EnsureVisible();return;}foreach(TreeNode child in n.Nodes)go(child);};
            foreach(TreeNode n in tree.Nodes)go(n);
            if(current!=e){current=e;search.Clear();DisplayFiles();status.Text=e.PathInSource;}
            return;
        }
        if(localPaths!=null){Locate(localPaths[e]);return;}
        Run((ct,p)=>{
            var r=new RecoveryEngine(source,fs,p,ct);
            using(var m=new MemoryStream()){
                int max=e.Size>16777216?131072:16777216;
                foreach(var b in r.Data(e)){m.Write(b,0,Math.Min(b.Length,max-(int)m.Length));if(m.Length>=max)break;}
                return m.ToArray();
            }
        },data=>{
            using(var box=new Form{Text=e.Name+"   •   "+e.Size.ToString("N0")+" B",Size=new Size(860,650),StartPosition=FormStartPosition.CenterParent}){
                var tabs=new TabControl{Dock=DockStyle.Fill};box.Controls.Add(tabs);
                Action<string,string> add=(label,text)=>{
                    var page=new TabPage(label);tabs.TabPages.Add(page);
                    page.Controls.Add(new TextBox{Dock=DockStyle.Fill,ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Both,Text=text,Font=normal,BackColor=Color.White});
                };
                Bitmap bmp=null;
                try{
                    string ext=Path.GetExtension(e.Name).ToLowerInvariant();
                    if(e.Size==data.Length&&ext==".docx")add("Word",Preview.Word(data));
                    if(e.Size==data.Length&&new[]{".png",".jpg",".jpeg",".gif",".bmp"}.Contains(ext)){
                        using(var ms=new MemoryStream(data))using(var img=Image.FromStream(ms,false,false)){
                            if((long)img.Width*img.Height<=32000000)bmp=new Bitmap(img);
                        }
                        if(bmp!=null){var page=new TabPage(T("图片","Image"));tabs.TabPages.Add(page);page.Controls.Add(new PictureBox{Dock=DockStyle.Fill,Image=bmp,SizeMode=PictureBoxSizeMode.Zoom});}
                    }
                    if(new[]{".txt",".md",".cs",".cpp",".py",".java",".html",".csv",".xml",".json",".log"}.Contains(ext))
                        using(var sr=new StreamReader(new MemoryStream(data,0,Math.Min(262144,data.Length)),true))add(T("文本","Text"),sr.ReadToEnd());
                }catch(Exception ex){add(T("预览失败","Preview error"),ex.Message);}
                add("Hex • 4 KiB",Preview.Hex(data));
                if(e.Size==data.Length){
                    var compare=new Button{Dock=DockStyle.Bottom,Height=38,Text=T("与本地文件比对 SHA-256…","Compare SHA-256 with local copy…")};
                    box.Controls.Add(compare);
                    compare.Click+=(sender,args)=>{
                        try{
                            using(var dialog=new OpenFileDialog{InitialDirectory=dest.Text,Filter="All files|*.*",FileName=Guard.Clean(e.Name)}){
                                if(dialog.ShowDialog(box)!=DialogResult.OK)return;
                                Guard.Target(Path.GetDirectoryName(dialog.FileName),source.Disk);
                                Guard.CheckLinks(dialog.FileName);
                                string digest=Blocks.Hash(data);
                                bool same=new FileInfo(dialog.FileName).Length==data.Length&&RecoveryEngine.Digest(dialog.FileName,CancellationToken.None)==digest;
                                MessageBox.Show(box,(same?T("内容一致","Identical bytes"):T("内容不同","Different contents"))+"\r\n\r\nUSB / Image SHA-256:\r\n"+digest,"DiskRescue",MessageBoxButtons.OK,same?MessageBoxIcon.Information:MessageBoxIcon.Warning);
                            }
                        }catch(Exception ex){MessageBox.Show(box,ex.Message,"DiskRescue");}
                    };
                }
                Guide.Bind(box,en);box.ShowDialog(this);bmp?.Dispose();
            }
        });
    }
    void Choose(){
        using(var dlg=new FolderBrowserDialog{SelectedPath=dest.Text,Description=T("选择另一块磁盘上的恢复位置","Choose a target on a separate disk")})
            if(dlg.ShowDialog(this)==DialogResult.OK)dest.Text=dlg.SelectedPath;
    }
    void Recover(){
        if(localPaths!=null){StartSmart();return;}
        if(fs==null||selected.Count==0){status.Text=T("请先勾选文件夹或文件","Check a folder or file first");return;}
        var path=Guard.Target(dest.Text,source.Disk);
        var list=selected.Where(x=>x!=fs.Root).OrderBy(x=>x.Deleted).ThenBy(x=>x.Suspect).ThenBy(x=>x.PathInSource).ToArray();
        long n=list.Where(e=>!e.Directory).Sum(e=>e.Size);
        long available=new DriveInfo(Path.GetPathRoot(path)).AvailableFreeSpace;
        string msg=info+"\r\n"+count.Text+"\r\n→ "+path+"\r\n"+T("当前可用 ","Free now ")+Counters.Size(available);
        if(n>available-(10L<<30))msg+="\r\n"+T("空间不足以一次完成。先导出能放下的文件，之后可换盘续传。","Partial batch only. Resume on another drive when space is low.");
        if(list.Any(e=>e.Deleted))msg+="\r\n"+T("包含已删除记录，其内容可能已被覆盖。","Deleted records included. Contents may have been overwritten.");
        if(MessageBox.Show(this,msg,T("确认恢复到新文件夹","Recover to new folder"),MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
        string prior=journal;
        Run((ct,p)=>{
            var job=new RecoveryEngine(source,fs,p,ct);
            try{job.Run(list,path,prior);return job.Folder;}
            finally{if(job.Folder!=null){
                var file=Path.Combine(job.Folder,"Recovery.tsv");
                if(File.Exists(file))journal=file;
            }}
        },folder=>{
            diagnosis.Text=folder+"\r\n"+stats.Stats()+"\r\n"+diagnosis.Text;
            status.Text=T("任务结束，请检查 Recovery.tsv 和文件内容","Job finished. Review Recovery.tsv and file contents");
        });
    }
    void Resume(){
        if(fs==null){status.Text=T("请先重新索引同一来源","Index the same source first");return;}
        using(var d=new OpenFileDialog{Filter="DiskRescue|Recovery.tsv",FileName=journal??""}){
            if(d.ShowDialog(this)!=DialogResult.OK)return;
            var r=new RecoveryEngine(source,fs,new Counters(),CancellationToken.None);
            var chosen=r.ResumeSelection(d.FileName).ToList();
            deleted.Checked=chosen.Any(e=>e.Deleted);selected=new HashSet<Entry>(chosen);journal=d.FileName;
            RefreshMarks();DisplayFiles();Totals();status.Text=T("已载入，可更换保存位置后点击恢复","Job loaded. Choose a destination and Recover.");
        }
    }
    void Scan(){
        if(source==null){status.Text=T("请先打开来源","Open a source first");return;}
        using(var form=new Form{Size=new Size(465,240),Text=T("扇区检测 · 只读","Sector read test"),StartPosition=FormStartPosition.CenterParent,Font=normal}){
            long sectors=source.Length/source.Sector;
            var first=new NumericUpDown{Minimum=0,Maximum=sectors-1,Width=180,Left=22,Top=61};
            var last=new NumericUpDown{Minimum=0,Maximum=sectors-1,Value=sectors-1,Width=180,Left=229,Top=61};
            var ok=new Button{Text=T("开始检测","Start"),DialogResult=DialogResult.OK,Left=235,Top=130,Width=174,Height=35};
            form.Controls.AddRange(new Control[]{new Label{Left=22,Top=24,Width=399,Text=T("起始 LBA                                       结束 LBA（含）","First LBA                                      Last LBA (inclusive)")},first,last,ok,
                new Label{Left=22,Top=95,Width=405,Text=T("全盘检测会增加读取量，重要资料建议先导出。","Recover essential files before a full read test.")}});
            Guide.Bind(form,en);
            if(form.ShowDialog(this)!=DialogResult.OK)return;
            long offset=(long)first.Value*source.Sector,length=((long)last.Value-(long)first.Value+1)*source.Sector;
            Sweep(offset,length,null);
        }
    }
    void MakeImage(){
        if(source==null){status.Text=T("请先打开来源","Open a source first");return;}
        var path=Guard.Target(dest.Text,source.Disk);
        if(!Guard.Room(path,source.Length+1048576,10L<<30))throw new NoSpace();
        if(Guide.Approve(this,en,Guide.Name("create",en),info+"→ "+path+"\r\n"+Counters.Size(source.Length)))
            Sweep(0,source.Length,path);
    }
    void Sweep(long off,long n,string path){
        Run((ct,p)=>{new RecoveryEngine(source,null,p,ct).Sweep(off,n,path);return p;},p=>{
            diagnosis.ForeColor=p.Failed>0?Color.Firebrick:teal;
            diagnosis.Text=info+"LBA "+off/source.Sector+" – "+((off+n)/source.Sector-1)+"\r\n"+
              T("绿色：可读   红色：含异常   异常区段（最多显示 512 条） ","Teal: read   Red: errors   Error ranges (first 512) ")+p.Failed+"\r\n"+p.Result;
        });
    }
}
