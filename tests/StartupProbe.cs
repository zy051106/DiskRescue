using System;
using System.Reflection;
using System.Windows.Forms;

// Each run uses a fresh CLR and an isolated synthetic history. No live jobs.
static class StartupProbe {
    [STAThread] static void Main(string[] args){
        var app=Assembly.LoadFrom(args[0]);
        app.GetType("Jobs").GetField("Home").SetValue(null,args[1]);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        app.GetType("Preferences").GetMethod("Load").Invoke(null,null);
        using(var shell=(Form)Activator.CreateInstance(app.GetType("Shell"))){
            shell.Opacity=0;shell.ShowInTaskbar=false;
            shell.Shown+=(s,e)=>{
                shell.Refresh();
                Console.WriteLine("ready");
                shell.BeginInvoke(new Action(shell.Close));
            };
            Application.Run(shell);
        }
    }
}
