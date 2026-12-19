using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using System.Runtime.CompilerServices;

static class Guide {
    public sealed class Item {
        public string id {get;set;}
        public string en {get;set;}
        public string zh {get;set;}
        public string help {get;set;}
        public string hint {get;set;}
        public bool userOnly {get;set;}
    }
    public static readonly Item[] Items=Read();
    static Item[] Read(){
        using(var r=new StreamReader(typeof(Guide).Assembly.GetManifestResourceStream("controls.json")))
            return new JavaScriptSerializer().Deserialize<Item[]>(r.ReadToEnd());
    }
    public static string Name(string id,bool en){
        var row=Items.Single(x=>x.id==id);
        return en?row.en:row.zh;
    }
    public static bool Approve(Form owner,bool en,string title,string info){
        return MessageBox.Show(owner,info+"\r\n\r\n"+(en?"Check the source yourself. Continue?":"请亲自核对来源，是否继续？"),
            title,MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.OK;
    }
    static readonly ConditionalWeakTable<Control,ToolTip> Tips=new ConditionalWeakTable<Control,ToolTip>();
    public static void Bind(Control root,bool en){
        var tip=Tips.GetValue(root,c=>{
            var t=new ToolTip{ShowAlways=true,InitialDelay=400,AutoPopDelay=12000};
            c.Disposed+=(s,e)=>t.Dispose();
            return t;
        });
        Visit(root,tip,en);
    }
    static void Visit(Control c,ToolTip tip,bool en){
        if(c is ButtonBase){
            if(tip.GetToolTip(c)==""){
                c.Enter+=(s,e)=>{
                    if(c.IsHandleCreated&&c.Visible&&c.FindForm()?.Visible==true)
                        tip.Show(tip.GetToolTip(c),c,0,c.Height,6000);
                };
                c.Leave+=(s,e)=>tip.Hide(c);
                c.TextChanged+=(s,e)=>Describe(c,tip,Preferences.English);
            }
            Describe(c,tip,en);
        }
        foreach(Control child in c.Controls)Visit(child,tip,en);
    }
    static void Describe(Control c,ToolTip tip,bool en){
        string label=c.Text.Split('\r','\n')[0];
        var row=Items.Where(x=>label.StartsWith(en?x.en:x.zh,StringComparison.Ordinal))
            .OrderByDescending(x=>(en?x.en:x.zh).Length).FirstOrDefault();
        if(row==null)return;
        if(c.Name==""||c.Name.StartsWith("dr_",StringComparison.Ordinal))c.Name="dr_"+row.id;
        c.AccessibleName=label;
        c.AccessibleDescription=(row.userOnly?(en?"User only. ":"仅限本人确认。"):"")+(en?row.help:row.hint);
        tip.SetToolTip(c,c.AccessibleDescription);
    }
}
