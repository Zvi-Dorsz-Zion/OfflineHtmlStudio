// Compile beside the packaged executable. The test exercises the same form as the launcher.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

static class Smoke {
    static Form form;
    static Type studio;
    static string result;
    static BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
    static object Field(string name) { return studio.GetField(name,flags).GetValue(form); }
    static object Call(string name,params object[] args) { return studio.GetMethod(name,flags).Invoke(form,args); }
    static async Task Until(Func<Task<bool>> test, string label) {
        var clock=Stopwatch.StartNew();
        while(clock.ElapsedMilliseconds<20000) {
            if(await test()) {File.AppendAllText(result,label+Environment.NewLine);return;}
            await Task.Delay(150);
        }
        throw new Exception(label+" timed out");
    }
    static int code=1;
    [STAThread] static int Main(string[] args) {
        result=Path.GetFullPath(args[0]);
        string root=Path.GetDirectoryName(result), site=Path.Combine(root,"דוגמה");
        Directory.CreateDirectory(site);
        File.WriteAllText(Path.Combine(site,"index.html"),
            "<!doctype html><meta charset=utf-8><script type='module' src='module.js'></script><p>demo</p>");
        File.WriteAllText(Path.Combine(site,"module.js"),
            "fetch('value.json').then(r=>r.json()).then(v=>document.title=v.name);console.error('diagnostic-test');");
        File.WriteAllText(Path.Combine(site,"value.json"),"{\"name\":\"module-ready\"}");
        string zip=Path.Combine(root,"site.zip"); ZipFile.CreateFromDirectory(site,zip);
        string bad=Path.Combine(root,"invalid.zip");
        using(var z=ZipFile.Open(bad,ZipArchiveMode.Create)) z.CreateEntry("../escape.html");
        var app=Assembly.LoadFrom(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"OfflineHtmlStudio.exe"));
        try {
            app.GetType("HtmlStudio.LocalProject").GetMethod("Open").Invoke(null,new object[]{bad,root});
            return 1;
        } catch(TargetInvocationException e) {if(!(e.InnerException is IOException) && !(e.InnerException is InvalidDataException)) return 1;}
        Application.EnableVisualStyles();
        studio=app.GetType("HtmlStudio.Studio");
        form=(Form)Activator.CreateInstance(studio,flags,null,new object[]{Path.Combine(root,"profile"),site},null);
        form.ShowInTaskbar=false; form.Opacity=0;
        form.Shown+=async delegate {
            try {
                var core=(CoreWebView2)null;
                await Until(async delegate {
                    core=(CoreWebView2)Field("core");
                    return core!=null && await core.ExecuteScriptAsync("document.title")=="\"module-ready\"";
                },"local ES module and JSON fetch");
                if(await core.ExecuteScriptAsync("localStorage.setItem('smoke','stored'); localStorage.smoke")!="\"stored\"")
                    throw new Exception("storage");
                await core.ExecuteScriptAsync("fetch('https://outside.invalid/test').then(r=>document.body.dataset.block=r.status).catch(()=>document.body.dataset.block='denied')");
                await Until(async ()=> await core.ExecuteScriptAsync("['403','denied'].includes(document.body.dataset.block)")=="true","external request denied");
                Call("ToggleLog");
                var log=(TextBox)Field("journal");
                if(!log.Text.Contains("diagnostic-test")) throw new Exception("missing JS log");
                File.WriteAllText(Path.Combine(site,"value.json"),"{\"name\":\"reloaded\"}");
                await Until(async ()=>await core.ExecuteScriptAsync("document.title")=="\"reloaded\"","live reload after save");
                await (Task)Call("OpenProject",zip);
                await Until(async ()=>await core.ExecuteScriptAsync("document.title")=="\"module-ready\"","ZIP import");
                if(await core.ExecuteScriptAsync("localStorage.getItem('smoke')")!="null") throw new Exception("origin isolation");
                await (Task)Call("OpenProject",site);
                await Until(async ()=>await core.ExecuteScriptAsync("localStorage.smoke")=="\"stored\"","project storage persisted");
                File.AppendAllText(result,"PASS "+core.Environment.BrowserVersionString+Environment.NewLine);
                code=0;
            } catch(Exception e) {File.AppendAllText(result,e.ToString());}
            finally {form.Close();}
        };
        Application.Run(form);
        return code;
    }
}