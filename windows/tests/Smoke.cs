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
    static object Field(string name) { var pane=studio.GetProperty("ActivePane",flags).GetValue(form,null);return pane==null?null:pane.GetType().GetField(name,flags).GetValue(pane); }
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
        string hebrew=Path.Combine(root,"hebrew.zip");
        using(var z=ZipFile.Open(hebrew,ZipArchiveMode.Create,System.Text.Encoding.GetEncoding(862)))
            foreach(string name in new[]{"דף ראשי.html","תמונות/ציור.css"}) z.CreateEntry(name).Open().Close();
        var opened=app.GetType("HtmlStudio.LocalProject").GetMethod("Open").Invoke(null,new object[]{hebrew,root});
        string extracted=(string)opened.GetType().GetField("Root").GetValue(opened);
        if(!File.Exists(Path.Combine(extracted,"דף ראשי.html")) || !File.Exists(Path.Combine(extracted,"תמונות","ציור.css"))) return 1;
        ((IDisposable)opened).Dispose();
        File.AppendAllText(result,"Hebrew names from an Explorer ZIP"+Environment.NewLine);
        var program=app.GetType("HtmlStudio.Program");
        string remembered=(string)program.GetMethod("Remember",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{site});
        if((string)program.GetMethod("Restore",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{remembered})!=site) return 1;
        File.AppendAllText(result,"recent path in Hebrew"+Environment.NewLine);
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
                var pane=studio.GetProperty("ActivePane",flags).GetValue(form,null);
                pane.GetType().GetMethod("ToggleLog",flags).Invoke(pane,null);
                var log=(TextBox)Field("journal");
                if(!log.Text.Contains("diagnostic-test")) throw new Exception("missing JS log");
                File.WriteAllText(Path.Combine(site,"value.json"),"{\"name\":\"reloaded\"}");
                await Until(async ()=>await core.ExecuteScriptAsync("document.title")=="\"reloaded\"","live reload after save");
                await core.ExecuteScriptAsync("document.body.appendChild(document.createElement('textarea')).value='unsaved'");
                Directory.CreateDirectory(Path.Combine(site,"downloads"));
                File.WriteAllText(Path.Combine(site,"downloads","unrelated.pdf"),"x");
                File.WriteAllText(Path.Combine(site,"unrelated.txt"),"x");
                await Task.Delay(1500);
                if(await core.ExecuteScriptAsync("document.querySelector('textarea').value")!="\"unsaved\"") throw new Exception("unrelated file reloaded the page");
                File.AppendAllText(result,"unrelated files keep the page"+Environment.NewLine);
                Call("ToggleFull");await Task.Delay(300);
                var page=(Control)Field("view");
                if(page.PointToScreen(System.Drawing.Point.Empty)!=form.PointToScreen(System.Drawing.Point.Empty) || page.Size!=form.ClientSize)
                    throw new Exception("full screen: page "+page.Size+" window "+form.ClientSize);
                Call("ToggleFull");await Task.Delay(300);
                if(!((Control)Field("bar")).Visible || page.Height>=form.ClientSize.Height) throw new Exception("leaving full screen");
                File.AppendAllText(result,"full screen covers the window"+Environment.NewLine);
                var original=core;
                await (Task)Call("OpenFiles",(object)new string[]{zip,site});
                var tabs=(TabControl)studio.GetField("tabs",flags).GetValue(form);
                if(tabs.TabCount!=3) throw new Exception("multi-file tabs");
                tabs.SelectedIndex=1;core=(CoreWebView2)Field("core");
                await Until(async ()=>await core.ExecuteScriptAsync("document.title")=="\"module-ready\"","ZIP import");
                if(await core.ExecuteScriptAsync("localStorage.getItem('smoke')")!="null") throw new Exception("origin isolation");
                tabs.SelectedIndex=0;
                Call("CloseTab",tabs.SelectedTab);
                await Until(()=>Task.FromResult(original.IsSuspended && original.IsMuted),"closed tab suspended");
                Call("Shortcut",Keys.Control|Keys.Shift|Keys.T);
                if(Field("core")!=original || tabs.TabCount!=3 || original.IsSuspended || original.IsMuted) throw new Exception("reopen tab");
                await Until(async ()=>await original.ExecuteScriptAsync("document.querySelector('textarea').value")=="\"unsaved\"","live form preserved on switch and reopen");
                string libraryUrl="https://outside.invalid/custom/7/library.js";
                string script="var tag=document.createElement('script');tag.src='"+libraryUrl+"';document.head.appendChild(tag);";
                await original.ExecuteScriptAsync(script);
                var missing=(System.Collections.Generic.SortedSet<string>)Field("missing");
                await Until(()=>Task.FromResult(missing.Contains(libraryUrl)),"missing library identified");
                var banner=(Panel)Field("missingBanner");
                var restore=(Button)Field("restoreMissing");
                if(!banner.Visible) throw new Exception("missing banner initially hidden");
                ((Button)Field("hideMissing")).PerformClick();
                if(banner.Visible || !restore.Visible || !missing.Contains(libraryUrl)) throw new Exception("hide action");
                string attachment=Path.Combine(root,"selected.js");
                File.WriteAllText(attachment,"window.attachmentLoaded=true;");
                var activeProject=Field("project");
                var attach=app.GetType("HtmlStudio.OfflineLibraries").GetMethod("Attach",BindingFlags.Static|BindingFlags.NonPublic);
                attach.Invoke(null,new object[]{Field("data"),activeProject.GetType().GetField("Host").GetValue(activeProject),libraryUrl,attachment});
                original.Reload();
                await Until(async ()=>await original.ExecuteScriptAsync("document.title==='reloaded'")=="true","reload before attachment test");
                await original.ExecuteScriptAsync(script);
                await Until(async ()=>await original.ExecuteScriptAsync("window.attachmentLoaded===true")=="true","selected file served");
                await (Task)Call("OpenFiles",(object)new string[]{site});
                core=(CoreWebView2)Field("core");
                await Until(async ()=>await core.ExecuteScriptAsync("document.title==='reloaded'")=="true","reopened project ready");
                await core.ExecuteScriptAsync(script);
                await Until(async ()=>await core.ExecuteScriptAsync("window.attachmentLoaded===true")=="true","mapping persisted on reopen");
                const string extra="https://outside.invalid/second.js";
                await core.ExecuteScriptAsync(script.Replace(libraryUrl,extra));
                missing=(System.Collections.Generic.SortedSet<string>)Field("missing");
                await Until(()=>Task.FromResult(missing.Contains(extra)),"hidden project still diagnoses missing libraries");
                if(((Panel)Field("missingBanner")).Visible || !((Button)Field("restoreMissing")).Visible)
                    throw new Exception("hidden preference after reopening");
                ((Button)Field("restoreMissing")).PerformClick();
                if(!((Panel)Field("missingBanner")).Visible || !missing.Contains(extra)) throw new Exception("restore missing banner");
                ((Button)Field("hideMissing")).PerformClick();
                await (Task)Call("OpenFiles",(object)new string[]{zip});
                core=(CoreWebView2)Field("core");
                await Until(async ()=>await core.ExecuteScriptAsync("document.title==='module-ready'")=="true","isolated project ready");
                await core.ExecuteScriptAsync(script);
                missing=(System.Collections.Generic.SortedSet<string>)Field("missing");
                await Until(()=>Task.FromResult(missing.Contains(libraryUrl)),"mapping isolated by project");
                if(!((Panel)Field("missingBanner")).Visible) throw new Exception("another project inherited hidden banner");
                File.AppendAllText(result,"PASS hide, reopen, restore and project isolation"+Environment.NewLine);
                string[] addresses={"https://code.jquery.com/jquery-3.7.1.min.js","https://unpkg.com/leaflet@1.9.4/dist/leaflet.js","https://cdn.jsdelivr.net/npm/chart.js@4.4.9/dist/chart.umd.min.js"};
                foreach(string url in addresses)
                    await core.ExecuteScriptAsync("var s=document.createElement('script');s.src='"+url+"';document.head.appendChild(s)");
                await Until(async ()=>await core.ExecuteScriptAsync("window.jQuery && jQuery.fn.jquery==='3.7.1' && window.L && L.version==='1.9.4' && window.Chart && Chart.version==='4.4.9'")=="true","bundled scripting libraries");
                await core.ExecuteScriptAsync("window.Chart=null;var u=document.createElement('script');u.src='https://cdn.jsdelivr.net/npm/chart.js';document.head.appendChild(u)");
                await Until(async ()=>await core.ExecuteScriptAsync("!!window.Chart && Chart.version==='4.4.9'")=="true","address without a version");
                string wanted="https://cdn.jsdelivr.net/npm/leaflet@1.9.2/dist/leaflet.js";
                await core.ExecuteScriptAsync("window.L=null;"+script.Replace(libraryUrl,wanted));
                await Until(()=>Task.FromResult(missing.Contains(wanted)),"another exact version is reported");
                activeProject=Field("project");
                app.GetType("HtmlStudio.OfflineLibraries").GetMethod("AttachNear",BindingFlags.Static|BindingFlags.NonPublic)
                    .Invoke(null,new object[]{Field("data"),activeProject.GetType().GetField("Host").GetValue(activeProject),wanted});
                await core.ExecuteScriptAsync(script.Replace(libraryUrl,wanted));
                await Until(async ()=>await core.ExecuteScriptAsync("!!window.L && L.version==='1.9.4'")=="true","approved near version");
                string extendedUrl="https://cdn.jsdelivr.net/npm/d3@7.9.2/dist/d3.min.js";
                if(app.GetManifestResourceInfo("offline.libraries.json")!=null) {
                    await core.ExecuteScriptAsync("var d=document.createElement('script');d.src='"+extendedUrl+"';document.head.appendChild(d)");
                    await Until(async ()=>await core.ExecuteScriptAsync("window.d3 && d3.sum([2,3,5])===10")=="true","extended D3 calculation");
                    await core.ExecuteScriptAsync("fetch('https://unpkg.com/katex@0.19.1/dist/fonts/KaTeX_Main-Regular.woff2').then(async r=>window.fontOK=r.headers.get('Content-Type').startsWith('font/woff2') && (await r.arrayBuffer()).byteLength>1000)");
                    await Until(async ()=>await core.ExecuteScriptAsync("window.fontOK===true")=="true","extended font loaded offline");
                    await core.ExecuteScriptAsync("for(const h of ['https://fonts.googleapis.com/css2?family=Heebo:wght@400;700&family=David+Libre&display=swap','https://cdnjs.cloudflare.com/ajax/libs/font-awesome/6.5.1/css/all.min.css','https://cdn.jsdelivr.net/npm/bootstrap@5.3.3/dist/css/bootstrap.rtl.min.css']){const l=document.createElement('link');l.rel='stylesheet';l.href=h;document.head.appendChild(l)}"+
                        "for(const s of ['https://cdn.tailwindcss.com','https://unpkg.com/@babel/standalone/babel.min.js','https://unpkg.com/lucide@latest','https://cdnjs.cloudflare.com/ajax/libs/xlsx/0.18.5/xlsx.full.min.js','https://cdn.jsdelivr.net/npm/alpinejs@3.x.x/dist/cdn.min.js']){const e=document.createElement('script');e.src=s;document.head.appendChild(e)}");
                    await Until(async ()=>await core.ExecuteScriptAsync("!!(window.tailwind && window.Babel && window.lucide && window.XLSX && window.Alpine)")=="true","Tailwind, Babel, Lucide, SheetJS and Alpine");
                    await core.ExecuteScriptAsync("Promise.all([document.fonts.load('700 16px Heebo','\u05d0'),document.fonts.load('16px \"David Libre\"','\u05d0'),document.fonts.load('900 16px \"Font Awesome 6 Free\"','\uf015')]).then(r=>window.families=r.map(x=>x.length).join())");
                    await Until(async ()=>await core.ExecuteScriptAsync("window.families")=="\"1,1,1\"","Hebrew fonts and icons");
                } else {
                    await core.ExecuteScriptAsync("var d=document.createElement('script');d.src='"+extendedUrl+"';document.head.appendChild(d)");
                    await Until(()=>Task.FromResult(missing.Contains(extendedUrl)),"regular edition excludes extended catalog");
                }
                string map=Environment.GetEnvironmentVariable("STUDIO_TEST_MAP");
                if(!String.IsNullOrEmpty(map)) {
                    await (Task)Call("OpenFiles",(object)new string[]{map});
                    core=(CoreWebView2)Field("core");
                    await Until(async ()=>await core.ExecuteScriptAsync("window.THREE && THREE.REVISION==='128' && renderer.info.render.triangles>0 && !!document.querySelector('#stage canvas')")=="true","3D map rendered triangles");
                    await core.ExecuteScriptAsync("window.oldCamera=camera.position.clone(); renderer.domElement.dispatchEvent(new WheelEvent('wheel',{deltaY:-120})); document.getElementById('yearIn').value='586';document.getElementById('eraSel').value='-1'; document.getElementById('jump').requestSubmit();");
                    await Until(async ()=>await core.ExecuteScriptAsync("STATE.year===-586 && camera.position.distanceTo(window.oldCamera)>0.1")=="true","map camera and timeline controls");
                }
                File.AppendAllText(result,"PASS "+core.Environment.BrowserVersionString+Environment.NewLine);
                code=0;
            } catch(Exception e) {File.AppendAllText(result,e.ToString());}
            finally {form.Close();}
        };
        Application.Run(form);
        return code;
    }
}