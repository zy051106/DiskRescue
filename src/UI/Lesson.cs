using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;

// No device, file-picker, worker or recovery callbacks belong in the simulator.
sealed class Lesson:Form {
    internal static bool AutoStart;
    internal static readonly Dictionary<string,string[]> Courses=new Dictionary<string,string[]>{
        {"copy",new[]{
            "#folder|Travel photos · Add the folder including all 12 photos. Originals stay.|旅行照片 · 添加整个文件夹，包含 12 张照片。原件会保留。",
            "#browse|12 photos selected. Choose Demo USB, not the source folder.|已选 12 张照片。请选择模拟 U 盘，不要选回来源。|Same folder|同一文件夹",
            "#verify|Demo USB selected. Compare contents after copying. This takes longer than checking size.|已选模拟 U 盘。完整校验会比较内容，比只核对大小更慢。",
            "#copy|Review: Travel photos → Demo USB · 12 photos · SHA-256. Only you should confirm real copies.|核对：旅行照片 → 模拟 U 盘 · 12 张 · 完整校验。真实复制由你亲自确认。",
            "Wait for verification|Copying 9/12 → checking 12/12. Do not unplug during writes or checks.|正在复制 9/12 → 校验 12/12。写入或校验中都不能拔盘。|Unplug now|立刻拔出|等待校验",
            "View destination|12/12 matched. Find the copies in Demo USB / Travel photos. Eject safely when finished.|12 张全部一致。副本在模拟 U 盘 / 旅行照片。用完后安全弹出。|||查看保存位置"
        }},
        {"more",new[]{
            "#pause|Pause before leaving. Wait for current writes to finish.|离开前先暂停，等当前写入结束。",
            "#retry|After interruption reconnect the correct destination. Check the task before resuming.|中断后重新连接正确目标，核对任务再继续。",
            "Keep both|A photo already exists. Number the new copy to keep both versions.|照片重名。给新副本编号，保留两个版本。|Overwrite|覆盖原件|保留两份",
            "Retry failed files|One item failed. Check space and connection first. Retry unfinished files only.|一项失败。先检查空间和连接，只重试未完成的文件。|||重试失败项",
            "#verify|Fast compares size. Verified compares content. Robocopy is an optional Windows engine for eligible tasks, not verification.|快速复制只核对大小。完整校验比较内容。Robocopy 是特定任务可选的 Windows 复制工具，不能代替校验。|Trust size alone|仅凭大小判断"
        }},
        {"usb",new[]{
            "#cancel|Windows asks to format the drive. Formatting may overwrite recoverable data. Cancel the prompt.|系统要求格式化。格式化可能覆盖能救回的数据，请取消提示。|Format disk|格式化磁盘",
            "#usb|Match Demo USB · 128 GB by model and size. Connect read-only yourself.|核对模拟 U 盘的型号和容量 128 GB，亲自只读连接。|System SSD|系统盘",
            "#index|Check the partition, then personally approve reading its file list. Stop if it keeps disconnecting.|确认分区后，亲自同意读取文件列表。反复掉线要停止。",
            "#preview|Open a preview of Notes.docx. Check the text before selecting it.|预览 Notes.docx，核对正文再勾选。",
            "#browse|Notes.docx checked. Save to a healthy computer disk. Writing back can destroy data.|已勾选 Notes.docx。保存到电脑的正常磁盘，写回原盘会破坏数据。|Same USB|原 U 盘",
            "#smart|Review Notes.docx → Computer / Saved. Only you may confirm real recovery.|核对 Notes.docx → 电脑 / 已救回。真实恢复只能由你确认。",
            "#results|One copy saved. Open the copy to verify important text. Keep the original.|已另存一份，检查副本的重要正文，保留原件。"
        }},
        {"docs",new[]{
            "#local|Choose the example documents already on the computer. Original files stay unchanged.|选择电脑上已有的示例文件，保留原件。",
            "#smart|Check the list. Simple Mode groups copies together. Advanced separates outcomes. Learn seven results.|核对清单。简单模式整合副本，高级模式分类保存。接下来认识七种结果。",
            "Check contents|Healthy · Essay.docx passed supported checks. They cannot prove every paragraph is present.|正常 · 作文.docx 通过支持的检测，不能保证每段都在。|Assume perfect|一定完整|核对正文",
            "Review copy|Repaired · Plan.pdf passed repeat checks. Verify key pages before relying on the copy.|修复成功 · 计划.pdf 的副本通过复检。仍需核对关键页面。|Discard original|丢弃原件|检查副本",
            "Keep both|Partial · Album.zip yielded two photos. Other pictures may be missing. Preserve the source.|部分救回 · 相册.zip 只提取了两张，可能缺图。保留原件。|Replace original|替换原件|保留两份",
            "Inspect pages|Warning · Notes.pdf is readable but has anomalies. Inspect each page.|有警告 · 笔记.pdf 能读但有异常，逐页检查。|Ignore warning|忽略警告|逐页查看",
            "Find backup|Damaged · Budget.xlsx could not be repaired. Look for another copy. Never overwrite.|损坏 · 预算.xlsx 无法修复，寻找其他备份，不覆盖。|Overwrite|覆盖原件|寻找备份",
            "Essay.docx|Temporary · ~$Essay.docx is a Word lock file, not your essay. Select the real document.|临时文件 · ~$Essay.docx 是 Word 锁定文件，不是正文。选择正式文档。|~$Essay.docx|~$Essay.docx|Essay.docx",
            "Keep and investigate|Unknown · Vault.zip may be encrypted or unsupported. This does not mean damaged.|未知 · Vault.zip 可能加密或不支持，不能断定已损坏。|Delete it|删除它|保留并进一步检查"
        }},
        {"image",new[]{
            "#image|A disk image is a file containing a disk copy. Open Example.dd without connecting the original.|镜像是保存磁盘内容的文件。打开示例 Example.dd，无需连接原盘。",
            "#index|Read the simulated partition to locate Photos / Lake.jpg.|读取模拟分区，找到照片 / Lake.jpg。",
            "#preview|Check the preview of Lake.jpg and select it.|预览 Lake.jpg 并勾选。",
            "#browse|Save the photo on another healthy disk. Keep the image intact.|保存到另一块正常磁盘，保留镜像。|Replace Example.dd|覆盖镜像",
            "#results|Lake.jpg extracted. Check the picture before relying on it.|已提取 Lake.jpg。检查图片内容是否完整。"
        }},
        {"create",new[]{
            "#usb|Match the source: Demo USB 128 GB. Never select the system drive by mistake.|核对来源：模拟 U 盘 128 GB。不要误选系统盘。|System drive|系统盘",
            "Choose 200 GB free|Only 20 GB used, but a full uncompressed image needs 128 GB plus spare space on another disk.|只用了 20 GB，但完整未压缩镜像需要另一块磁盘有 128 GB 加预留空间。|50 GB free|剩余 50 GB|选择剩余 200 GB 的盘",
            "#create|Review source and new image path on the other disk. Confirm personally.|核对来源和另一块磁盘上的新镜像文件名，亲自确认。",
            "Stop safely|Repeated disconnects can signal hardware trouble. Stop reading and consider professional recovery.|反复断连可能是硬件异常。停止读取，重要资料考虑专业恢复。|Keep retrying|反复重试|安全停止"
        }}
    };
    readonly bool copy;
    bool english;
    internal string branch;
    internal int step;
    bool proceed,asking,finished;
    long last;
    string FileName=>Path.Combine(Path.GetDirectoryName(Preferences.Setting),copy?"learn-copy":"learn-recovery");
    string T(string a,string b)=>english?a:b;
    readonly FlowLayoutPanel surface=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true,WrapContents=false,FlowDirection=FlowDirection.TopDown};
    readonly Color dim=Color.FromArgb(42,61,81),light=Color.FromArgb(120,236,207);
    internal void Save(string value){
        try{
            Guard.CheckLinks(FileName);
            Directory.CreateDirectory(Path.GetDirectoryName(FileName));
            File.WriteAllText(FileName,value);
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(InvalidDataException){}
    }
    internal bool Restore(){
        try{
            Guard.CheckLinks(FileName);
            var data=File.ReadAllText(FileName).Split(':');
            if(data[0]=="done")return true;
            int i;
            if(data.Length==2&&Courses.ContainsKey(data[0])&&copy==(data[0]=="copy"||data[0]=="more")
                &&int.TryParse(data[1],out i)&&i>=0&&i<Courses[data[0]].Length){
                branch=data[0];step=i;asking=true;
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(InvalidDataException){}
        return false;
    }
    public static bool Open(Form owner,bool transfer,bool replay){
        using(var f=new Lesson(transfer)){
            if(!replay&&f.Restore())return true;
            f.Render();
            f.ShowDialog(owner);
            return f.proceed;
        }
    }
    internal Lesson(bool transfer){
        copy=transfer;english=Preferences.English;branch=copy?"copy":null;
        BackColor=Color.FromArgb(14,29,46);ForeColor=Color.White;
        Font=new Font("Segoe UI",11);StartPosition=FormStartPosition.CenterParent;
        AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
        ClientSize=new Size(660,610);MinimumSize=new Size(350,320);
        Controls.Add(surface);
        surface.ClientSizeChanged+=(s,e)=>Fit();
        Shown+=(s,e)=>{Bounds=Rectangle.Intersect(Bounds,Screen.FromControl(this).WorkingArea);Fit();};
    }
    bool resizing;
    void Fit(){
        if(resizing)return;
        resizing=true;
        try{
            int w=Math.Max(180,surface.ClientSize.Width-52);
            foreach(Control c in surface.Controls){
                c.Width=w;
                if(c is ProgressBar){c.Height=5;continue;}
                c.Height=Math.Max(Font.Height*2,TextRenderer.MeasureText(c.Text,c.Font,new Size(w-26,0),
                    TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix).Height+18);
            }
        }finally{resizing=false;}
    }
    Label Say(string text,Color color){
        var c=new Label{Text=text,ForeColor=color,Margin=new Padding(24,6,12,2),UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft};
        surface.Controls.Add(c);return c;
    }
    internal Button ActionButton(string text,Action run,bool focus=false){
        var b=new Button{Text=text,UseMnemonic=false,BackColor=focus?light:dim,ForeColor=focus?BackColor:Color.White,
            AccessibleName=text,FlatStyle=FlatStyle.Flat,Margin=new Padding(24,4,12,3),Cursor=Cursors.Hand};
        b.FlatAppearance.BorderSize=0;
        b.Click+=(s,e)=>{
            long now=System.Diagnostics.Stopwatch.GetTimestamp();
            if(last!=0&&(now-last)*1000/System.Diagnostics.Stopwatch.Frequency<SystemInformation.DoubleClickTime)return;
            last=now;run();
        };
        surface.Controls.Add(b);return b;
    }
    internal void Start(string key){
        asking=finished=false;branch=key;step=0;Render();
    }
    void LeavePractice(){
        Save("done");proceed=true;Close();
    }
    internal void Advance(){
        if(++step==Courses[branch].Length){finished=true;Save("done");}
        Render();
    }
    internal void Render(){
        surface.SuspendLayout();
        while(surface.Controls.Count>0)surface.Controls[0].Dispose();
        surface.AutoScrollPosition=Point.Empty;
        Text=T("DiskRescue  /  Practice only","DiskRescue  /  仅模拟练习");
        Say(T("PRACTICE    /    No real files or devices","模拟练习    /    不操作真实文件或设备"),light);
        if(asking){
            Say(T("Resume lesson: ","继续上次的教程：")+Topic()+"   "+(step+1)+" / "+Courses[branch].Length,Color.White);
            ActionButton(T("Continue","继续上次的教程"),()=>{asking=false;Render();},true);
            ActionButton(T("Restart","重新开始教程"),()=>Start(branch));
        }else if(finished){
            Say(T("Practice complete. No real files changed. Choose your own files next.","练习完成。没有更改真实文件。接下来请自行选择文件。"),Color.White);
            if(branch=="copy")ActionButton(T("More transfer skills","学习更多操作"),()=>Start("more"));
            if(branch=="image")ActionButton(T("Practice creating an image","学习制作镜像"),()=>Start("create"));
            if(!copy)ActionButton(T("Another scenario","练习其他情景"),()=>Start(null));
        }else if(branch==null){
            Say(T("What happened?","你遇到了什么问题？"),Color.White);
            ActionButton(T("USB won't open / asked to format","U 盘打不开，系统要求格式化"),()=>Start("usb"),true);
            ActionButton(T("A file on my PC won't open","电脑上的文件损坏，无法打开"),()=>Start("docs"));
            ActionButton(T("Extract from a disk image","从已有磁盘镜像提取文件"),()=>Start("image"));
        }else{
            Save(branch+":"+step);
            var steps=Courses[branch];
            var p=steps[step].Split('|');
            var answer=p[0].StartsWith("#")?Guide.Name(p[0].Substring(1),english):T(p[0],p[5]);
            var progress=Say(Topic()+"     "+(step+1)+" / "+steps.Length,light);
            progress.BackColor=dim;
            progress.TextAlign=ContentAlignment.MiddleCenter;
            var strip=new ProgressBar{Maximum=steps.Length,Value=step+1,Margin=new Padding(24,0,12,4)};
            surface.Controls.Add(strip);
            Say(T(p[1],p[2]),Color.White);
            var target=ActionButton(answer,Advance,true);
            Label note=null;
            if(p.Length>3&&p[3]!="")ActionButton(T(p[3],p[4]),()=>{
                note.ForeColor=Color.Gold;
                note.Text=T("Try again. Safer choice: ","请重试。安全做法：")+answer+" — "+T(p[1],p[2]);Fit();
            });
            note=Say(T("Try the highlighted action or choose Next to demonstrate it.","点击高亮按钮练习，或点下一步看演示。"),light);
            ActionButton(T("Next  →  Show me","下一步  →  看演示"),()=>{
                target.BackColor=Color.White;
                note.Text="✓  "+answer;Fit();
                foreach(Control c in surface.Controls)if(c is Button)c.Enabled=false;
                var t=new Timer{Interval=850};
                t.Tick+=(s,e)=>{t.Stop();t.Dispose();if(!IsDisposed)Advance();};
                target.Disposed+=(s,e)=>t.Dispose();t.Start();
            });
            if(step>0||!copy)ActionButton(T("Back","上一步"),()=>{if(step>0){step--;Render();}else{Save("choose");Start(null);}});
        }
        ActionButton(finished?T("Use real workspace","进入实际操作"):T("Skip tutorial","跳过，直接使用"),LeavePractice);
        ActionButton(T("简体中文","English"),()=>{english=!english;Render();});
        surface.ResumeLayout(true);Fit();
    }
    string Topic(){
        switch(branch){
            case "copy":return T("Travel photos","旅行照片");
            case "more":return T("Advanced transfer","进阶传输");
            case "usb":return T("Unreadable USB","U 盘打不开");
            case "docs":return T("File health","文件健康");
            case "image":return T("Extract an image","从镜像提取");
            default:return T("Create an image","制作镜像");
        }
    }
}
