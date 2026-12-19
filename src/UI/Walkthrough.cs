using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Linq;

// Only the card is interactive. ShowDialog disables the underlying workspace.
sealed class Walkthrough : Form {
    readonly Form host;
    readonly string page;
    readonly string[] ids;
    readonly string file;
    readonly Form shade=new Form{ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.None,
        StartPosition=FormStartPosition.Manual,BackColor=Wordmark.Ink,Opacity=.72};
    readonly Label heading=new Label(),body=new Label(),count=new Label();
    readonly Button back=new Button(),next=new Button(),skip=new Button(),practice=new Button();
    int index;
    bool exercises;
    static string T(string en,string zh)=>Preferences.T(en,zh);
    public static void ShowFor(Form owner,string page,bool replay){
        using(var tour=new Walkthrough(owner,page)){
            string saved=tour.Read();
            if(!replay && saved=="done")return;
            int at;
            if(!replay && int.TryParse(saved,out at)&&at>0&&at<tour.ids.Length &&
                MessageBox.Show(owner,T("Continue your walkthrough? Choose No to restart.","继续上次的引导吗？选「否」从头开始。"),
                    "DiskRescue",MessageBoxButtons.YesNo)==DialogResult.Yes)tour.index=at;
            tour.Run();
            if(tour.exercises)Lesson.Open(owner,page=="transfer",true);
        }
    }
    string Read(){
        try{Guard.CheckLinks(file);return File.ReadAllText(file);}catch(IOException){}catch(UnauthorizedAccessException){}catch(InvalidDataException){}
        return "";
    }
    void Save(string value){
        try{Guard.CheckLinks(file);Directory.CreateDirectory(Path.GetDirectoryName(file));File.WriteAllText(file,value);}
        catch(IOException){}catch(UnauthorizedAccessException){}catch(InvalidDataException){}
    }
    internal Walkthrough(Form owner,string section){
        host=owner;page=section;
        file=Path.Combine(Path.GetDirectoryName(Preferences.Setting),"walk-"+page);
        ids=page=="home"?new[]{"transfer","recovery","language","guide"}:
            page=="transfer"?new[]{"files","folder","browse","verify","review","pause"}:
            new[]{"usb","index","preview","browse","smart","local"};
        FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
        BackColor=Color.White;ForeColor=Wordmark.Ink;
        AutoScaleMode=AutoScaleMode.None;
        Font=new Font("Microsoft YaHei UI",9);
        Controls.AddRange(new Control[]{heading,body,count,back,next,skip,practice});
        heading.Font=new Font(Font.FontFamily,12,FontStyle.Bold);
        count.ForeColor=Wordmark.Action;
        back.Text=T("Back","上一步");skip.Text=T("Skip","跳过");
        practice.Text=T("Practice","模拟练习");practice.Visible=page!="home";
        foreach(var b in new[]{next,skip,back,practice}){
            b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderSize=0;b.Cursor=Cursors.Hand;
        }
        next.BackColor=Wordmark.Action;next.ForeColor=Color.White;
        next.Click+=(s,e)=>{if(index+1==ids.Length)Finish();else{index++;Render();}};
        back.Click+=(s,e)=>{if(index>0){index--;Render();}};
        skip.Click+=(s,e)=>Finish();
        practice.Click+=(s,e)=>{exercises=true;Finish();};
        AcceptButton=next;CancelButton=skip;
        Location=owner.PointToScreen(Point.Empty);
        Load+=(s,e)=>Render();
        Shown+=(s,e)=>{BringToFront();next.Focus();};
    }
    // The card must own the modal loop above the shade, not be its sibling.
    // Windows keeps owned windows above their owners even after Alt+Tab.
    internal void Run(){
        shade.Bounds=host.RectangleToScreen(host.ClientRectangle);
        try{
            shade.Show(host);
            ShowDialog(shade);
        }finally{
            shade.Hide();
            if(!host.IsDisposed)host.Activate();
        }
    }
    protected override void Dispose(bool disposing){
        // Detach first: disposing an owner also disposes its owned windows.
        if(disposing){if(Owner==shade)Owner=null;shade.Dispose();}
        base.Dispose(disposing);
    }
    void Finish(){Save("done");Close();}
    string Note(string id){
        switch(id){
            case "transfer":return T("Moving photos to a healthy USB drive? Start here. DiskRescue copies them and keeps your originals.","想把照片复制到正常的 U 盘？从这里开始。复制后原件仍保留。");
            case "recovery":return T("If Windows asks to format a drive, cancel it. Start here to recover exFAT files or check a copy.","如果系统要求格式化，请先取消。从这里找回 exFAT 文件或检查已有副本。");
            case "language":return "Switch between English and Chinese here.\n在这里切换简体中文和英文。";
            case "guide":return T("Replay this tour here. Transfer and Recovery each have their own walkthrough. Nothing has been started.","随时点这里重看。进入传输或恢复页还有单独的引导。现在没有启动任何任务。");
            case "files":return T("The highlight is just a preview. After the tour, use this button to pick files such as two photos.","高亮按钮现在不用点。演示结束后，用它选一个或多个文件，比如两张照片。");
            case "folder":return T("Want the whole album instead? Choose its folder once. Subfolders are included.","想复制整本相册？改用这里选整个文件夹，里面的子文件夹也会一起复制。");
            case "browse":return page=="transfer"?T("Choose where to put the copies, for example a folder on a healthy USB drive.","选择副本要放在哪里，例如正常 U 盘里的一个文件夹。"):T("Save to a different healthy disk. Never save recovered files back onto the damaged one.","选择另一块正常磁盘上的文件夹。不要把救回的文件写回故障盘。");
            case "verify":return T("This option compares the copies with the originals. It takes longer but helps check important photos.","正式复制时可选这项。它会把副本和原件逐一比对，适合重要照片，但会多花一点时间。");
            case "review":return T("This opens a checklist. Check both locations and the file count before confirming the copy yourself.","这里会打开清单。核对来源、保存位置和数量，亲自确认后才会开始复制。");
            case "pause":return T("Pause is available during a copy. Never unplug while copying or verifying. No copy has started.","复制开始后才能暂停。复制或校验时不要拔盘。本次演示没有复制文件。");
            case "usb":return T("Cancel any format prompt. Check the model and capacity first. If the drive keeps disconnecting, stop.","先取消格式化提示，核对设备型号和容量，再只读连接。反复掉线请停止。");
            case "index":return T("Select the exFAT partition. Review the source before allowing DiskRescue to read its file list.","选择 exFAT 分区。核对来源后再确认读取文件列表。");
            case "preview":return T("Preview a file to check its contents. Tick the files you want to save.","先预览文件内容，再勾选想救回的文件。");
            case "smart":return T("Review the selected files and destination. Recovery starts only after you confirm.","检查勾选清单和保存位置。亲自确认后才开始恢复。");
            default:return T("Already have a copy? Start here instead of opening a USB drive. Practice uses examples only.","已有电脑副本？直接从这里开始，无需连接 U 盘。模拟练习只用示例。");
        }
    }
    void Render(){
        string id=ids[index];
        var target=host.Controls.Find("dr_"+id,true).FirstOrDefault();
        if(target==null){Close();return;}
        for(Control p=target.Parent;p!=null;p=p.Parent){
            var scroll=p as ScrollableControl;
            if(scroll!=null&&scroll.AutoScroll)scroll.ScrollControlIntoView(target);
        }
        host.Update();
        var area=host.RectangleToScreen(host.ClientRectangle);
        var spot=target.Parent.RectangleToScreen(target.Bounds);
        int unit=host.DeviceDpi;
        Func<int,int> px=n=>(int)Math.Round(n*unit/96.0);
        spot.Inflate(px(4),px(4));
        var hole=spot;hole.Offset(-area.Left,-area.Top);
        var old=shade.Region;
        var region=new Region(shade.ClientRectangle);
        region.Exclude(hole);shade.Region=region;old?.Dispose();
        bool last=index+1==ids.Length;
        count.Text=(index+1)+" / "+ids.Length+"    "+(last
            ?T("Click Done to exit the tour","点「完成」退出演示")
            :T("Demo only · Click Next","仅演示 · 请点「下一步」"));
        heading.Text=Guide.Name(id,Preferences.English).TrimEnd(' ','→');
        body.Text=Note(id);
        AccessibleName=count.Text+" "+heading.Text+" "+body.Text;
        next.Text=last?T("Done","完成"):T("Next  →","下一步  →");
        back.Enabled=index>0;
        int w=Math.Min(px(360),area.Width-px(16)),margin=px(16);
        int lines=Math.Max(px(52),TextRenderer.MeasureText(body.Text,Font,new Size(w-2*margin,0),TextFormatFlags.WordBreak).Height+px(4));
        int h=px(126)+lines;
        int x=Math.Max(area.Left,Math.Min(spot.Left+spot.Width/2-w/2,area.Right-w));
        int y=spot.Bottom+px(10);
        if(y+h>area.Bottom)y=spot.Top-px(10)-h;
        if(y<area.Top){
            y=Math.Max(area.Top,Math.Min(spot.Top,area.Bottom-h));
            x=spot.Right+px(6)+w<=area.Right?spot.Right+px(6):Math.Max(area.Left,spot.Left-px(6)-w);
        }
        Bounds=new Rectangle(x,y,w,h);
        count.SetBounds(margin,px(11),w-px(110),px(22));
        skip.SetBounds(w-px(82),px(5),px(76),px(32));
        heading.SetBounds(margin,px(40),w-2*margin,px(30));
        body.SetBounds(margin,px(73),w-2*margin,lines);
        back.SetBounds(px(6),h-px(46),px(76),px(34));
        practice.SetBounds(px(88),h-px(46),px(95),px(34));
        next.SetBounds(w-margin-px(106),h-px(46),px(106),px(34));
        Save(index.ToString());
    }
}
