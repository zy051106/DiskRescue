// In-process control tests against the extracted binary, no desktop input.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

class PortableForms {
    static void Check(bool ok,string name){
        if(!ok)throw new Exception(name);
        Console.WriteLine("PASS "+name);
    }
    static System.Collections.Generic.IEnumerable<Control> All(Control c){
        return c.Controls.Cast<Control>().SelectMany(x=>new[]{x}.Concat(All(x)));
    }
    [STAThread] static void Main(string[] args){
        var assembly=Assembly.LoadFrom(Path.GetFullPath(args[0]));
        var temp=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"RescueTest-"+Guid.NewGuid().ToString("N"))).FullName;
        var pref=assembly.GetType("Preferences",true);
        assembly.GetType("Jobs",true).GetField("Home").SetValue(null,Path.Combine(temp,"jobs"));
        using(var f=(Form)Activator.CreateInstance(assembly.GetType("Shell",true))){
            f.ShowInTaskbar=false; f.Opacity=0; f.Show();
            Func<string,Button> button=s=>All(f).OfType<Button>().Single(b=>b.Text.Trim().StartsWith(s,StringComparison.Ordinal));
            Func<string,CheckBox> box=s=>All(f).OfType<CheckBox>().Single(b=>b.Text.Contains(s));
            Check(button("Start Recovery").Enabled,"home recovery entry");
            button("Start Transfer").PerformClick();
            Check(!button("Pause").Enabled&&!button("Cancel").Enabled&&!button("Skip").Enabled,"idle guards");
            box("SHA-256").Checked=true;
            box("Robocopy").Checked=true;
            var add=f.GetType().GetMethod("Add",BindingFlags.NonPublic|BindingFlags.Instance);
            add.Invoke(f,new object[]{new[]{args[0],args[0]}});
            Func<ListBox> list=()=>All(f).OfType<ListBox>().Single();
            Check(list().Items.Count==1,"deduplicate selection");
            button("简体中文").PerformClick();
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
                Check(All(dialog).OfType<Label>().Any(l=>l.Text.Contains("suspect")||l.Text.Contains("异常记录")),"suspect entry warning");
                All(dialog).OfType<RadioButton>().Single(r=>r.Name=="AdvancedMode").Checked=true;
                Check(dialog.Tag.ToString()=="Advanced","advanced mode selection");
                All(dialog).OfType<RadioButton>().Single(r=>r.Name=="SimpleMode").Checked=true;
                Check(dialog.Tag.ToString()=="Simple","restore simple mode");
            }
        }
        File.Delete(Path.Combine(temp,"language"));
        Directory.Delete(temp,false);
    }
}
