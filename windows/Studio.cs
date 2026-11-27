using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace HtmlStudio {
    internal sealed class Studio : Form {
        readonly string data;
        readonly WebView2 view = new WebView2();
        readonly FlowLayoutPanel bar = new FlowLayoutPanel();
        readonly FlowLayoutPanel library = new FlowLayoutPanel();
        readonly Label status = new Label();
        readonly TextBox journal = new TextBox();
        readonly Timer refresh = new Timer { Interval = 420 };
        readonly Queue<string> messages = new Queue<string>();
        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        readonly List<string> recent = new List<string>();
        FileSystemWatcher watcher;
        LocalProject project;
        CoreWebView2 core;
        bool opening, fullscreen;
        FormWindowState originalState;
        readonly Color ink = Color.FromArgb(22,56,52), green = Color.FromArgb(22,99,88);

        internal Studio(string dataFolder, string initial) {
            data = dataFolder;
            Text = "סטודיו HTML"; Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(720,480); Size = new Size(1060,720);
            Font = new Font("Segoe UI",10); RightToLeft = RightToLeft.Yes;
            BackColor = Color.FromArgb(246,245,239);
            var body = new Panel { Dock = DockStyle.Fill };
            library.Dock = DockStyle.Fill; library.AutoScroll = true; library.WrapContents = false;
            library.FlowDirection = FlowDirection.TopDown; library.Padding = new Padding(30);
            view.Dock = DockStyle.Fill; view.AllowExternalDrop = false; view.Visible = false;
            body.Controls.Add(library); body.Controls.Add(view);
            bar.Dock = DockStyle.Top; bar.Height = 53; bar.BackColor = ink;
            bar.Padding = new Padding(5); bar.WrapContents = false; bar.AutoScroll = true;
            AddButton(bar,"ספרייה",Home); AddButton(bar,"קובץ או ZIP",PickFile); AddButton(bar,"תיקייה",PickFolder);
            AddButton(bar,"דפים",PickPage); AddButton(bar,"רענון",Reload); AddButton(bar,"אבחון",ToggleLog);
            AddButton(bar,"מסך מלא",ToggleFull);
            status.Dock = DockStyle.Bottom; status.Height = 28; status.ForeColor = ink;
            status.TextAlign = ContentAlignment.MiddleRight; status.Padding = new Padding(8,0,8,0);
            journal.Dock = DockStyle.Bottom; journal.Height = 152; journal.Multiline = true; journal.ReadOnly = true;
            journal.ScrollBars = ScrollBars.Both; journal.WordWrap = false; journal.RightToLeft = RightToLeft.No;
            journal.Visible = false; Controls.Add(body); Controls.Add(journal); Controls.Add(bar); Controls.Add(status);
            foreach (Control target in new Control[]{this,bar,library,body,status}) AcceptDrop(target);
            refresh.Tick += delegate { refresh.Stop(); Reload(); };
            Shown += async delegate {
                try {
                    Directory.CreateDirectory(data);
                    string list = Path.Combine(data,"recent.txt");
                    if (File.Exists(list)) recent.AddRange(File.ReadAllLines(list).Take(12).Select(Program.Restore));
                    Home();
                    var options = new CoreWebView2EnvironmentOptions(
                        "--disable-background-networking --disable-quic --proxy-server=http://127.0.0.1:9 --proxy-bypass-list=<-loopback> --force-webrtc-ip-handling-policy=disable_non_proxied_udp");
                    string engine = Program.EnginePath();
                    var env = await CoreWebView2Environment.CreateAsync(engine,Path.Combine(data,"WebView2"),options);
                    await view.EnsureCoreWebView2Async(env);
                    core = view.CoreWebView2;
                    ConfigureBrowser();
                    status.Text = "מוכן לעבודה מקומית";
                    if (initial != null) await OpenProject(initial);
                } catch (Exception e) { ShowError("אתחול מנוע התצוגה נכשל. ניתן להפעיל את חבילת ההתקנה האופליינית.\n" + e.Message); }
            };
            FormClosed += delegate { refresh.Dispose(); StopWatch(); view.Dispose(); if (project != null) project.Dispose(); };
        }
        void AcceptDrop(Control target) {
            target.AllowDrop = true;
            target.DragEnter += (s,e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            target.DragDrop += async (s,e) => {
                var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths != null && paths.Length > 0) await OpenProject(paths[0]);
            };
        }
        void AddButton(FlowLayoutPanel panel,string text,Action click) {
            var b = new Button { Text=text,AutoSize=true,Height=33,Padding=new Padding(7,1,7,1),FlatStyle=FlatStyle.Flat,
                BackColor=panel==bar? ink:Color.White, ForeColor=panel==bar?Color.White:green, Cursor=Cursors.Hand };
            b.FlatAppearance.BorderSize = panel == bar ? 0 : 1;
            b.Click += delegate { click(); }; panel.Controls.Add(b); AcceptDrop(b);
        }
        void Home() {
            if (opening) return;
            StopWatch();
            if (project != null) {
                view.CoreWebView2.ClearVirtualHostNameToFolderMapping(project.Host);
                view.CoreWebView2.Navigate("about:blank"); project.Dispose(); project = null;
            }
            journal.Visible=false; view.Visible=false; library.Visible=true; Text="סטודיו HTML";
            while (library.Controls.Count>0) library.Controls[0].Dispose();
            var title=new Label { Text="סטודיו HTML",Font=new Font(Font.FontFamily,28,FontStyle.Bold),ForeColor=ink,AutoSize=true };
            var note=new Label { Text="גררו לכאן תיקיית פרויקט, קובץ HTML או ZIP",ForeColor=ink,AutoSize=true,Margin=new Padding(4,6,4,20) };
            library.Controls.Add(title); library.Controls.Add(note); AcceptDrop(title); AcceptDrop(note);
            AddButton(library,"פתיחת המחברת לדוגמה",async () => await OpenProject(Path.Combine(Application.StartupPath,"demo","index.html")));
            if(recent.Count>0) library.Controls.Add(new Label {Text="נפתחו לאחרונה",AutoSize=true,ForeColor=green,Margin=new Padding(4,22,4,8)});
            foreach(var entry in recent) { string path=entry; AddButton(library,Path.GetFileName(path),async () => await OpenProject(path)); }
            status.Text = core==null?"מפעיל את מנוע התצוגה…":"מוכן לעבודה מקומית";
        }
        void ConfigureBrowser() {
            core.Settings.AreHostObjectsAllowed=false; core.Settings.IsWebMessageEnabled=false;
            core.Settings.IsGeneralAutofillEnabled=false; core.Settings.IsPasswordAutosaveEnabled=false;
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,
                CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += (s,e) => {
                Uri u;
                if (Uri.TryCreate(e.Request.Uri,UriKind.Absolute,out u) &&
                    (Allowed(u) || u.Scheme=="data" || u.Scheme=="blob" || u.Scheme=="about")) return;
                Log("בקשה מחוץ לפרויקט · "+e.Request.Uri);
                e.Response=core.Environment.CreateWebResourceResponse(null,403,"Offline","Content-Length: 0");
            };
            core.NavigationStarting += (s,e) => { if (!LocalNavigation(e.Uri)) { e.Cancel=true; Log("ניווט נחסם · "+e.Uri); } };
            core.FrameNavigationStarting += (s,e) => { if (!LocalNavigation(e.Uri) && !e.Uri.StartsWith("data:",StringComparison.OrdinalIgnoreCase)) e.Cancel=true; };
            core.NewWindowRequested += (s,e) => { e.Handled=true; if (LocalNavigation(e.Uri)) core.Navigate(e.Uri); else Log("קישור חיצוני · "+e.Uri); };
            core.LaunchingExternalUriScheme += (s,e) => e.Cancel=true;
            core.WebResourceResponseReceived += (s,e) => { if(e.Response.StatusCode>=400) Log(e.Response.StatusCode+" · "+e.Request.Uri); };
            core.NavigationCompleted += (s,e) => {
                if(project!=null) status.Text=e.IsSuccess?project.Input:"טעינת הדף נכשלה · "+e.WebErrorStatus;
            };
            Listen("Runtime.exceptionThrown", "exceptionDetails");
            Listen("Runtime.consoleAPICalled","type");
        }
        async void Listen(string method,string field) {
            try {
                core.GetDevToolsProtocolEventReceiver(method).DevToolsProtocolEventReceived += (s,e) => {
                    try {
                        var packet=json.Deserialize<Dictionary<string,object>>(e.ParameterObjectAsJson);
                        if (!packet.ContainsKey(field)) return;
                        if (field=="type") {
                            string level=Convert.ToString(packet[field]);
                            if (level!="error" && level!="warning" && level!="log") return;
                            var args=packet["args"] as System.Collections.ArrayList;
                            if (args==null) { Log(level+" · "+json.Serialize(packet["args"])); return; }
                            Log(level+" · "+String.Join(" ",args.Cast<Dictionary<string,object>>().Select(a=>
                                Convert.ToString(a.ContainsKey("value")?a["value"]:a.ContainsKey("description")?a["description"]:a["type"]))));
                        } else {
                            var details=(Dictionary<string,object>)packet[field];
                            string description=Convert.ToString(details["text"]);
                            if(details.ContainsKey("exception")) {
                                var err=(Dictionary<string,object>)details["exception"];
                                if(err.ContainsKey("description")) description=Convert.ToString(err["description"]);
                            }
                            Log(description+" · "+(details.ContainsKey("url")?details["url"]:"")+" שורה "+(Convert.ToInt32(details["lineNumber"])+1));
                        }
                    } catch (Exception) { Log(e.ParameterObjectAsJson); }
                };
                await core.CallDevToolsProtocolMethodAsync("Runtime.enable","{}");
            } catch (Exception e) { Log(e.Message); }
        }
        bool Allowed(Uri uri) { return project!=null && uri.Scheme=="https" && uri.IsDefaultPort && uri.Host==project.Host; }
        bool LocalNavigation(string url) {
            Uri uri; return url=="about:blank" || url=="about:srcdoc" || (Uri.TryCreate(url,UriKind.Absolute,out uri) && Allowed(uri))
                || (project!=null && url.StartsWith("blob:https://"+project.Host+"/",StringComparison.Ordinal));
        }
        void Log(string message) {
            if(messages.Count==150) messages.Dequeue();
            messages.Enqueue(message.Length>1800?message.Substring(0,1800):message);
            if(journal.Visible) journal.Lines=messages.ToArray();
        }
        void ShowError(string message) { status.Text=message; MessageBox.Show(this,message,"סטודיו HTML",MessageBoxButtons.OK,MessageBoxIcon.Information); }
        async Task OpenProject(string input) {
            if (opening || core==null) return;
            opening=true; status.Text="פותח פרויקט…";
            try {
                var next=await Task.Run(() => LocalProject.Open(input,data));
                if (IsDisposed) { next.Dispose(); return; }
                StopWatch();
                if(project!=null) { core.ClearVirtualHostNameToFolderMapping(project.Host); project.Dispose(); }
                project=next;
                core.SetVirtualHostNameToFolderMapping(next.Host,next.Root,CoreWebView2HostResourceAccessKind.DenyCors);
                messages.Clear(); journal.Clear(); library.Visible=false; view.Visible=true;
                core.Navigate(next.Url(next.Page)); Text=Path.GetFileName(input)+" · סטודיו HTML";
                recent.RemoveAll(p=>String.Equals(p,input,StringComparison.OrdinalIgnoreCase));
                recent.Insert(0,input); if(recent.Count>12) recent.RemoveAt(12);
                File.WriteAllLines(Path.Combine(data,"recent.txt"),recent.Select(Program.Remember));
                if(!Path.GetExtension(input).Equals(".zip",StringComparison.OrdinalIgnoreCase)) Watch(next);
            } catch(Exception e) { if(!IsDisposed) ShowError(e.Message); }
            finally { opening=false; }
        }
        void Watch(LocalProject p) {
            watcher=new FileSystemWatcher(p.Root) {IncludeSubdirectories=true,NotifyFilter=NotifyFilters.LastWrite|NotifyFilters.FileName|NotifyFilters.DirectoryName};
            watcher.SynchronizingObject=this;
            FileSystemEventHandler changed=(s,e) => {
                if(project!=p || IsDisposed || e.FullPath.StartsWith(data+"\\",StringComparison.OrdinalIgnoreCase)) return;
                refresh.Stop(); refresh.Start();
            };
            watcher.Changed+=changed; watcher.Created+=changed; watcher.Deleted+=changed; watcher.Renamed+=(s,e)=>changed(s,e);
            watcher.EnableRaisingEvents=true;
        }
        void StopWatch() { refresh.Stop(); if(watcher!=null) {watcher.Dispose();watcher=null;} }
        void Reload() {
            if(project!=null && core!=null) core.Reload();
        }
        async void PickFile() {
            using(var d=new OpenFileDialog { Filter="דפי HTML וארכיוני ZIP|*.html;*.htm;*.zip" })
                if(d.ShowDialog(this)==DialogResult.OK) await OpenProject(d.FileName);
        }
        async void PickFolder() {
            using(var d=new FolderBrowserDialog {Description="בחירת תיקיית פרויקט",ShowNewFolderButton=false})
                if(d.ShowDialog(this)==DialogResult.OK) await OpenProject(d.SelectedPath);
        }
        void PickPage() {
            if(project==null) return;
            try {
                using(var d=new Form {Text="בחירת דף",StartPosition=FormStartPosition.CenterParent,Size=new Size(520,400),RightToLeft=RightToLeft.Yes})
                using(var list=new ListBox {Dock=DockStyle.Fill})
                using(var ok=new Button {Text="פתיחה",Dock=DockStyle.Bottom,DialogResult=DialogResult.OK}) {
                    list.Items.AddRange(project.Pages().Cast<object>().ToArray());
                    if(list.Items.Count>0) list.SelectedIndex=0;
                    list.DoubleClick+=(s,e)=>d.DialogResult=DialogResult.OK;
                    d.Controls.Add(list); d.Controls.Add(ok); d.AcceptButton=ok;
                    if(d.ShowDialog(this)==DialogResult.OK && list.SelectedItem!=null) core.Navigate(project.Url((string)list.SelectedItem));
                }
            } catch(Exception e) { ShowError(e.Message); }
        }
        void ToggleLog() { journal.Visible=!journal.Visible; if(journal.Visible) journal.Lines=messages.Count==0?new[]{"טרם נרשמו הודעות"}:messages.ToArray(); }
        void ToggleFull() {
            fullscreen=!fullscreen;
            if(fullscreen) {originalState=WindowState;FormBorderStyle=FormBorderStyle.None;WindowState=FormWindowState.Maximized;}
            else {FormBorderStyle=FormBorderStyle.Sizable;WindowState=originalState;}
            bar.Visible=!fullscreen;status.Visible=!fullscreen; journal.Visible=false;
        }
        protected override bool ProcessCmdKey(ref Message m,Keys key) {
            if(key==Keys.F11 || (fullscreen && key==Keys.Escape)) {ToggleFull();return true;}
            if(key==Keys.F5) {Reload();return true;}
            if(key==(Keys.Control|Keys.O)) {PickFile();return true;}
            return base.ProcessCmdKey(ref m,key);
        }
    }
}