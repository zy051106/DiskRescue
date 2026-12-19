// In-process control tests against the extracted binary, no desktop input.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

class PortableForms {
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr window,int message,IntPtr kind,IntPtr unused);

    static void CheckIcons(Form f){
        // WM_GETICON reports the actual window handles, not just managed properties.
        Check(f.ShowIcon && f.Icon!=null &&
              SendMessage(f.Handle,0x7f,IntPtr.Zero,IntPtr.Zero)!=IntPtr.Zero &&
              SendMessage(f.Handle,0x7f,new IntPtr(1),IntPtr.Zero)==f.Icon.Handle,
              f.GetType().Name+" small and large window icons");
    }
    static void CheckBounds(Control parent){
        foreach(Control c in parent.Controls){
            if(!c.Visible)continue;
            if(!parent.ClientRectangle.Contains(c.Bounds))
                throw new Exception("Outside "+parent.ClientSize+": "+c.Text+" "+c.Bounds);
            foreach(Control peer in parent.Controls)
                if(peer!=c&&peer.Visible&&peer.Bounds.IntersectsWith(c.Bounds))
                    throw new Exception("Overlap: "+peer.Text+" / "+c.Text);
            if(c is Panel)CheckBounds(c);
        }
    }
    static void ResizeMatrix(Form f,string page){
        // Simulate logical geometry only. No OS display setting is changed.
        var field=f.GetType().GetField("scale",BindingFlags.Instance|BindingFlags.NonPublic);
        var original=field.GetValue(f);
        var size=f.ClientSize;
        var min=f.MinimumSize;
        f.MinimumSize=System.Drawing.Size.Empty;
        foreach(float ratio in new[]{1f,1.25f,1.5f,1.75f,2f}){
            field.SetValue(f,ratio);
            // A repeated 620px width does not raise Resize when only the simulated DPI changes.
            f.GetType().GetMethod("Reflow",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(f,null);
            int small=0;
            foreach(int width in new[]{620,739,740,799,800,969,970,1040,1370,810,620}){
                f.ClientSize=new System.Drawing.Size(width,width==1370?920:560);
                f.PerformLayout();
                var canvas=f.Controls[0].Controls[0];
                CheckBounds(canvas);
                var mark=All(f).Single(c=>c.GetType().Name=="Wordmark");
                if(mark.TabStop||mark.AccessibleName!="DiskRescue"||mark.Width<145*ratio)
                    throw new Exception("Brand not accessible at "+width+" scale "+ratio+" width "+mark.Width);
                var list=All(f).OfType<ListBox>().Single();
                if(list.Height<30||list.Width<200)throw new Exception("List unusable");
                if(width==620)small=list.Height;
                if(width==1370&&ratio==1&&list.Height<=small)throw new Exception("List did not grow");
            }
        }
        field.SetValue(f,original);
        f.MinimumSize=min;f.ClientSize=size;
        Check(true,page+" responsive bounds and 5 scale factors");
    }
    static void Check(bool ok,string name){
        if(!ok)throw new Exception(name);
        Console.WriteLine("PASS "+name);
    }
    static System.Collections.Generic.IEnumerable<Control> All(Control c){
        return c.Controls.Cast<Control>().SelectMany(x=>new[]{x}.Concat(All(x)));
    }
    static void Hints(Control page){
        foreach(var b in All(page).OfType<ButtonBase>())
            if(string.IsNullOrWhiteSpace(b.AccessibleDescription))throw new Exception("No hint: "+b.Text);
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr GetWindow(IntPtr hwnd,int command);
    static void ModalTour(Form owner,string temp){
        var type=owner.GetType().Assembly.GetType("Walkthrough",true);
        var flags=BindingFlags.NonPublic|BindingFlags.Instance;
        using(var f=(Form)Activator.CreateInstance(type,flags,null,new object[]{owner,"home"},null)){
            var shade=(Form)type.GetField("shade",flags).GetValue(f);
            bool covered=false,ran=false;
            f.Shown+=delegate{
                f.BeginInvoke((Action)delegate{
                    shade.Activate();
                    for(var h=GetWindow(f.Handle,3);h!=IntPtr.Zero;h=GetWindow(h,3))
                        if(h==shade.Handle)covered=true;
                    ran=true;
                    f.CancelButton.PerformClick();
                });
            };
            type.GetMethod("Run",flags).Invoke(f,null);
            File.Delete(Path.Combine(temp,"walk-home"));
            Check(ran&&!covered&&!shade.Visible&&owner.Enabled,"modal tour stays above shade after activation and releases owner");
        }
    }
    static void Tour(Form owner,string page,int steps,string temp){
        var type=owner.GetType().Assembly.GetType("Walkthrough",true);
        var flags=BindingFlags.NonPublic|BindingFlags.Instance;
        using(var f=(Form)Activator.CreateInstance(type,flags,null,new object[]{owner,page},null)){
            f.Opacity=0;
            var shade=(Form)type.GetField("shade",flags).GetValue(f);
            shade.Opacity=0;
            shade.Bounds=owner.RectangleToScreen(owner.ClientRectangle);
            shade.Show(owner);
            f.Show(shade);
            var ids=(string[])type.GetField("ids",flags).GetValue(f);
            for(int i=0;i<steps;i++){
                string action=((Button)f.AcceptButton).Text.TrimEnd(' ','→');
                var cue=All(f).OfType<Label>().FirstOrDefault(l=>l.Text.Contains(action));
                if(cue==null||TextRenderer.MeasureText(cue.Text,cue.Font).Width>cue.Width)
                    throw new Exception("Missing or clipped tour instruction: "+action);
                var target=owner.Controls.Find("dr_"+ids[i],true).Single();
                var center=target.PointToScreen(new System.Drawing.Point(target.Width/2,target.Height/2));
                if(!f.Visible||!shade.Bounds.Contains(center)||shade.Region.IsVisible(shade.PointToClient(center))||
                    f.Bounds.IntersectsWith(target.Parent.RectangleToScreen(target.Bounds))||!shade.Bounds.Contains(f.Bounds))
                    throw new Exception("Wrong spotlight: "+ids[i]+" "+center+" "+f.Bounds);
                if(i==1){
                    ((Button)type.GetField("back",flags).GetValue(f)).PerformClick();
                    if((int)type.GetField("index",flags).GetValue(f)!=0)throw new Exception("Back");
                    ((Button)f.AcceptButton).PerformClick();
                }
                ((Button)f.AcceptButton).PerformClick();
            }
            string path=Path.Combine(temp,"walk-"+page);
            Check(!f.Visible&&File.ReadAllText(path)=="done",page+" walkthrough geometry and completion");
            File.Delete(path);
        }
    }
    static void Practice(Assembly app){
        var type=app.GetType("Lesson",true);
        var flags=BindingFlags.NonPublic|BindingFlags.Instance;
        using(var f=(Form)Activator.CreateInstance(type,flags,null,new object[]{false},null)){
            type.GetMethod("Render",flags).Invoke(f,null);
            f.ShowInTaskbar=false;f.Opacity=0;f.Show();
            CheckIcons(f);
            Action<string> click=text=>{
                type.GetField("last",flags).SetValue(f,0L);
                All(f).OfType<Button>().Single(x=>x.Text.StartsWith(text,StringComparison.Ordinal)).PerformClick();
            };
            Func<int> step=()=>(int)type.GetField("step",flags).GetValue(f);
            click("USB won't");
            click("Format disk");
            Check(step()==0&&All(f).Any(c=>c.Text.StartsWith("Try again")),"format is simulated and blocked");
            click("Cancel");
            All(f).OfType<Button>().Single(x=>x.Text=="Open USB").PerformClick();
            Check(step()==1,"practice double-click guard");
            click("简体中文");
            Check(step()==1&&All(f).Any(c=>c.Text=="连接 USB"),"practice language preserves progress");
            f.ClientSize=new System.Drawing.Size(385,335);
            click("下一步");
            var clock=System.Diagnostics.Stopwatch.StartNew();
            while(step()==1&&clock.ElapsedMilliseconds<3000){Application.DoEvents();System.Threading.Thread.Sleep(20);}
            Check(step()==2,"practice demonstration advances once");
            click("跳过");
        }
    }
    [STAThread] static void Main(string[] args){
        var assembly=Assembly.LoadFrom(Path.GetFullPath(args[0]));
        if(args.Length==3)CheckImage(assembly,args[1],args[2]);
        using(var resource=assembly.GetManifestResourceStream("DiskRescue.ico"))
        using(var embedded=new System.Drawing.Icon(resource,32,32))
        using(var shellIcon=System.Drawing.Icon.ExtractAssociatedIcon(Path.GetFullPath(args[0])))
        using(var bitmap=shellIcon.ToBitmap())
        using(var expected=embedded.ToBitmap()){
            var pixel=bitmap.GetPixel(bitmap.Width/2,bitmap.Height/2);
            Check(pixel.ToArgb()==expected.GetPixel(16,16).ToArgb()&&pixel.A==255,"EXE spindle matches embedded mark");
        }
        var temp=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"RescueTest-"+Guid.NewGuid().ToString("N"))).FullName;
        var pref=assembly.GetType("Preferences",true);
        assembly.GetType("Jobs",true).GetField("Home").SetValue(null,Path.Combine(temp,"jobs"));
        using(var f=(Form)Activator.CreateInstance(assembly.GetType("Shell",true))){
            f.ShowInTaskbar=false; f.Opacity=0; f.Show();
            CheckIcons(f);
            ModalTour(f,temp);
            Func<string,Button> button=s=>All(f).OfType<Button>().Single(b=>b.Text.Trim().StartsWith(s,StringComparison.Ordinal));
            Func<string,CheckBox> box=s=>All(f).OfType<CheckBox>().Single(b=>b.Text.Contains(s));
            Check(button("Start Recovery").Enabled,"home recovery entry");
            Hints(f);Practice(assembly);
            ResizeMatrix(f,"Home");
            Tour(f,"home",4,temp);
            button("Start Transfer").PerformClick();
            Check(!button("Pause").Enabled&&!button("Cancel").Enabled&&!button("Skip").Enabled,"idle guards");
            box("SHA-256").Checked=true;
            box("Robocopy").Checked=true;
            var add=f.GetType().GetMethod("Add",BindingFlags.NonPublic|BindingFlags.Instance);
            add.Invoke(f,new object[]{new[]{args[0],args[0]}});
            Func<ListBox> list=()=>All(f).OfType<ListBox>().Single();
            Check(list().Items.Count==1,"deduplicate selection");
            ResizeMatrix(f,"Transfer");
            Tour(f,"transfer",6,temp);
            Hints(f);
            button("简体中文").PerformClick();
            ResizeMatrix(f,"Chinese transfer");
            Tour(f,"transfer",6,temp);
            Hints(f);
            Check(button("开始传输").Enabled&&box("SHA-256").Checked&&box("Robocopy").Checked&&list().Items.Count==1,"language preserves selection and options");
            pref.GetField("English").SetValue(null,true);
            pref.GetMethod("Load").Invoke(null,null);
            Check(!(bool)pref.GetField("English").GetValue(null),"isolated language persistence");
            list().SelectedIndex=0;
            button("移除").PerformClick();
            Check(list().Items.Count==0,"remove selection");
            button("新建任务").PerformClick();
            Check(!box("SHA-256").Checked&&!box("Robocopy").Checked,"new task resets options");
            button("English").PerformClick();
            button("← Home").PerformClick();
            Check(button("Start Recovery").Enabled,"return home");
        }
        // Construct but do not show the main recovery screen: no device enumeration.
        using(var recovery=(Form)Activator.CreateInstance(assembly.GetType("MainWindow",true))){
            recovery.GetType().GetMethod("Translate",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(recovery,null);
            foreach(string id in new[]{"usb","index","preview","browse","smart","local"})
                if(recovery.Controls.Find("dr_"+id,true).Length!=1)throw new Exception("Recovery tour: "+id);
            var strips=All(recovery).OfType<FlowLayoutPanel>().Where(p=>p.Parent is TableLayoutPanel).ToList();
            foreach(int w in new[]{710,860,1180,1500,740}){
                recovery.ClientSize=new System.Drawing.Size(w,620);
                recovery.PerformLayout();
                foreach(var strip in strips)
                    foreach(Control item in strip.Controls)
                        if(!strip.ClientRectangle.Contains(item.Bounds))throw new Exception("Toolbar clipped: "+item.Text+" "+item.Bounds+" in "+strip.ClientSize);
            }
            Check(strips.Count==3,"three recovery toolbars wrap");
            recovery.GetType().GetMethod("Translate",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(recovery,null);
            Hints(recovery);
            var entry=assembly.GetType("Entry",true);
            var files=(System.Collections.IList)Activator.CreateInstance(typeof(System.Collections.Generic.List<>).MakeGenericType(entry));
            object sample=Activator.CreateInstance(entry);
            entry.GetField("Name").SetValue(sample,"sample.txt");
            entry.GetField("PathInSource").SetValue(sample,"/sample.txt");
            entry.GetField("Suspect").SetValue(sample,true);
            files.Add(sample);
            var review=recovery.GetType().GetMethod("Checklist",BindingFlags.NonPublic|BindingFlags.Instance);
            using(var dialog=(Form)review.Invoke(recovery,new object[]{files,temp})){
                Check(dialog.AcceptButton==dialog.CancelButton&&dialog.AcceptButton.DialogResult==DialogResult.Cancel,"Enter defaults to cancel");
                Check(dialog.Tag.ToString()=="Simple","default simple mode");
                dialog.ShowInTaskbar=false;dialog.Opacity=0;dialog.Show();
                CheckIcons(dialog);
                dialog.ClientSize=new System.Drawing.Size(550,365);
                var viewport=(Panel)dialog.Controls[0];
                var back=(Button)dialog.CancelButton;
                viewport.ScrollControlIntoView(back);
                Check(viewport.ClientRectangle.Contains(viewport.RectangleToClient(back.RectangleToScreen(back.ClientRectangle))),"cancel reachable on short screen");
                dialog.ClientSize=new System.Drawing.Size(980,700);
                Check(viewport.Controls[0].Height>=680,"recovery review expands");
                Check(All(dialog).OfType<Label>().Any(l=>l.Text.Contains("suspect")||l.Text.Contains("异常记录")),"suspect entry warning");
                All(dialog).OfType<RadioButton>().Single(r=>r.Name=="AdvancedMode").Checked=true;
                Check(dialog.Tag.ToString()=="Advanced","advanced mode selection");
                All(dialog).OfType<RadioButton>().Single(r=>r.Name=="SimpleMode").Checked=true;
                Check(dialog.Tag.ToString()=="Simple","restore simple mode");
            }
        }
        File.Delete(Path.Combine(temp,"language"));
        File.Delete(Path.Combine(temp,"learn-recovery"));
        Directory.Delete(temp,false);
    }
    static void CheckImage(Assembly app,string path,string dest){
        byte[] before=File.ReadAllBytes(path);
        var ct=System.Threading.CancellationToken.None;
        using(var source=(IDisposable)Activator.CreateInstance(app.GetType("ImageSource",true),path,512)){
            var fs=app.GetType("ExFat",true);
            var parts=(System.Collections.IList)fs.GetMethod("Partitions").Invoke(null,new object[]{source});
            var volume=Activator.CreateInstance(fs,source,parts[0]);
            fs.GetMethod("Index").Invoke(volume,new object[]{ct,new Action<int>(i=>{})});
            var root=fs.GetField("Root").GetValue(volume);
            var entry=app.GetType("Entry",true);
            var items=(System.Collections.IEnumerable)entry.GetMethod("Walk").Invoke(root,null);
            var sample=items.Cast<object>().Single(e=>(uint)entry.GetField("Cluster").GetValue(e)==6);
            var selection=Array.CreateInstance(entry,1);selection.SetValue(sample,0);
            var engine=app.GetType("RecoveryEngine",true);
            var counters=Activator.CreateInstance(app.GetType("Counters",true));
            var export=Activator.CreateInstance(engine,source,volume,counters,ct);
            engine.GetMethod("Run").Invoke(export,new object[]{selection,dest,null,false});
            var file=Path.Combine((string)engine.GetField("Folder").GetValue(export),"课程","Document with 长名字.docx");
            var bytes=File.ReadAllBytes(file);
            Check(bytes.Length==600&&bytes.Select((b,i)=>b==(i<512?i%123:201)).All(x=>x),"packaged EXE recovered exact fragmented bytes");
        }
        Check(before.SequenceEqual(File.ReadAllBytes(path)),"disposable image unchanged");
    }
}
