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
    internal sealed class ProjectPane : UserControl {
        readonly Studio owner;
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
        readonly SortedSet<string> missing = new SortedSet<string>(StringComparer.Ordinal);
        readonly Panel missingBanner = new Panel { Dock=DockStyle.Top, Height=34, Visible=false };
        readonly Button missingButton = new Button { Dock=DockStyle.Fill };
        readonly Button hideMissing = new Button { Dock=DockStyle.Left, Text="הסתר", Width=78 };
        readonly Button restoreMissing;
        bool missingHidden, chrome = true, paused, logOpen;
        // Files the current page requested. Only a change to one of them refreshes the view.
        readonly HashSet<string> loaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string pagePath;
        FileSystemWatcher watcher;
        LocalProject project;
        CoreWebView2 core;
        bool opening;
        readonly Color ink = Color.FromArgb(22,56,52), green = Color.FromArgb(22,99,88);

        internal ProjectPane(Studio owner, string dataFolder) {
            this.owner=owner; data=dataFolder; Dock=DockStyle.Fill;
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
            AddButton(bar,"מסך מלא",owner.ToggleFull);
            restoreMissing=AddButton(bar,"הצג הודעת ספריות",()=>SetMissingHidden(false));
            restoreMissing.Visible=false;
            status.Dock = DockStyle.Bottom; status.Height = 28; status.ForeColor = ink;
            status.TextAlign = ContentAlignment.MiddleRight; status.Padding = new Padding(8,0,8,0);
            journal.Dock = DockStyle.Bottom; journal.Height = 152; journal.Multiline = true; journal.ReadOnly = true;
            journal.ScrollBars = ScrollBars.Both; journal.WordWrap = false; journal.RightToLeft = RightToLeft.No;
            missingButton.Click+=(s,e)=>PickLibrary();
            hideMissing.Click+=(s,e)=>SetMissingHidden(true);
            missingBanner.Controls.Add(missingButton); missingBanner.Controls.Add(hideMissing);
            journal.Visible=false; Controls.Add(body); Controls.Add(missingBanner); Controls.Add(journal); Controls.Add(bar); Controls.Add(status);
            foreach (Control target in new Control[]{this,bar,library,body,status}) AcceptDrop(target);
            refresh.Tick += delegate { refresh.Stop(); Reload(); };
        }
        internal async Task Initialize(string initial) {
                try {
                    Directory.CreateDirectory(data);
                    Home();
                    var options = new CoreWebView2EnvironmentOptions(
                        "--disable-background-networking --disable-quic --proxy-server=http://127.0.0.1:9 --proxy-bypass-list=<-loopback> --force-webrtc-ip-handling-policy=disable_non_proxied_udp");
                    string engine = Program.EnginePath();
                    var env = await CoreWebView2Environment.CreateAsync(engine,Path.Combine(data,"WebView2"),options);
                    await view.EnsureCoreWebView2Async(env);
                    core = view.CoreWebView2;
                    ConfigureBrowser();
                    status.Text = "מוכן לעבודה מקומית";
                    if (initial != null && !IsDisposed) await OpenProject(initial);
                } catch (Exception e) { ShowError("אתחול מנוע התצוגה נכשל. אם WebView2 אינו מותקן במחשב, אפשר להשתמש בגרסה הניידת המלאה או בחבילת ההתקנה האופליינית.\n" + e.Message); }
        }
        protected override void Dispose(bool disposing) {
            if(disposing) { StopWatch(); refresh.Dispose(); view.Dispose(); if(project!=null) project.Dispose(); }
            base.Dispose(disposing);
        }
        void AcceptDrop(Control target) {
            target.AllowDrop = true;
            target.DragEnter += (s,e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            target.DragDrop += async (s,e) => {
                var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths != null && paths.Length > 0) await owner.OpenFiles(paths);
            };
        }
        Button AddButton(FlowLayoutPanel panel,string text,Action click) {
            var b = new Button { Text=text,AutoSize=true,Height=33,Padding=new Padding(7,1,7,1),FlatStyle=FlatStyle.Flat,
                BackColor=panel==bar? ink:Color.White, ForeColor=panel==bar?Color.White:green, Cursor=Cursors.Hand };
            b.FlatAppearance.BorderSize = panel == bar ? 0 : 1;
            b.Click += delegate { click(); }; panel.Controls.Add(b); AcceptDrop(b);
            return b;
        }
        static string FullPath(string path) {
            string full=Path.GetFullPath(path);
            return full.Length>Path.GetPathRoot(full).Length?full.TrimEnd(Path.DirectorySeparatorChar):full;
        }
        void ReadRecent() {
            recent.Clear();
            string list=Path.Combine(data,"recent.txt");
            if(File.Exists(list)) recent.AddRange(File.ReadAllLines(list).Where(x=>x.Length>0)
                .Select(Program.Restore).Select(FullPath).Distinct(StringComparer.OrdinalIgnoreCase).Take(12));
        }
        void ChangeRecent(string path,bool add) {
            using(var mutex=new System.Threading.Mutex(false,"OfflineHtmlStudio.Recent")) {
                try {mutex.WaitOne();} catch(System.Threading.AbandonedMutexException) {}
                try {
                    ReadRecent();path=FullPath(path);
                    recent.RemoveAll(p=>String.Equals(p,path,StringComparison.OrdinalIgnoreCase));
                    if(add)recent.Insert(0,path);
                    string list=Path.Combine(data,"recent.txt"), tmp=list+".tmp";
                    File.WriteAllLines(tmp,recent.Take(12).Select(Program.Remember));
                    if(File.Exists(list))File.Replace(tmp,list,null);else File.Move(tmp,list);
                } finally {mutex.ReleaseMutex();}
            }
            owner.LibraryChanged();
        }
        internal void RefreshLibrary() {if(Empty && library.Visible)Home();}
        void Home() {
            if (opening) return;
            StopWatch();
            if (project != null) {
                view.CoreWebView2.ClearVirtualHostNameToFolderMapping(project.Host);
                view.CoreWebView2.Navigate("about:blank"); project.Dispose(); project = null;
            }
            ClearMissing(); journal.Visible=false; view.Visible=false; library.Visible=true; owner.Caption(this,"ספרייה");
            while (library.Controls.Count>0) library.Controls[0].Dispose();
            var title=new Label { Text="סטודיו HTML",Font=new Font(Font.FontFamily,28,FontStyle.Bold),ForeColor=ink,AutoSize=true };
            var note=new Label { Text="גררו לכאן תיקיית פרויקט, קובץ HTML או ZIP",ForeColor=ink,AutoSize=true,Margin=new Padding(4,6,4,20) };
            library.Controls.Add(title); library.Controls.Add(note); AcceptDrop(title); AcceptDrop(note);
            AddButton(library,"פתיחת המחברת לדוגמה",async () => await OpenProject(Path.Combine(Application.StartupPath,"demo","index.html")));
            ReadRecent();
            if(recent.Count>0) library.Controls.Add(new Label {Text="נפתחו לאחרונה",AutoSize=true,ForeColor=green,Margin=new Padding(4,22,4,8)});
            foreach(var entry in recent) {
                string path=entry;
                var row=new FlowLayoutPanel {AutoSize=true,WrapContents=false};
                AddButton(row,Path.GetFileName(path),async () => await OpenProject(path));
                AddButton(row,"הסר",()=>{try{ChangeRecent(path,false);}catch(Exception e){ShowError(e.Message);}});
                library.Controls.Add(row);
            }
            status.Text = core==null?"מפעיל את מנוע התצוגה…":"מוכן לעבודה מקומית";
        }
        void ConfigureBrowser() {
            view.KeyDown += (sender,e) => {
                if(owner.Shortcut(e.KeyData)) { e.Handled=true; e.SuppressKeyPress=true; }
            };
            core.Settings.AreHostObjectsAllowed=false; core.Settings.IsWebMessageEnabled=false;
            core.Settings.IsGeneralAutofillEnabled=false; core.Settings.IsPasswordAutosaveEnabled=false;
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,
                CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += (s,e) => {
                Uri u;
                if (Uri.TryCreate(e.Request.Uri,UriKind.Absolute,out u) && Allowed(u)) Track(u);
                if (u != null &&
                    (Allowed(u) || u.Scheme=="data" || u.Scheme=="blob" || u.Scheme=="about")) return;
                if (project!=null && u!=null && (u.Scheme=="http" || u.Scheme=="https") &&
                    (e.Request.Method=="GET" || e.Request.Method=="HEAD") &&
                    e.ResourceContext!=CoreWebView2WebResourceContext.Document) {
                    string url=e.Request.Uri, mime=OfflineLibraries.Kind(u,e.ResourceContext);
                    try {
                        var stream=OfflineLibraries.Open(data,project.Host,url,ref mime);
                        if(stream!=null) {
                            if(e.Request.Method=="HEAD") { stream.Dispose(); stream=null; }
                            e.Response=core.Environment.CreateWebResourceResponse(stream,200,"OK","Content-Type: "+mime+
                                "\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nAccess-Control-Allow-Origin: https://"+project.Host);
                            return;
                        }
                        if(mime!=null && missing.Count<200 && missing.Add(url)) {
                            missingButton.Text="ספריות חסרות ("+missing.Count+") · בחירת קובץ מקומי";
                            UpdateMissingBanner();
                        }
                    } catch(IOException err) { Log(err.Message); }
                }
                Log("בקשה מחוץ לפרויקט · "+e.Request.Uri);
                e.Response=core.Environment.CreateWebResourceResponse(null,403,"Offline","Content-Length: 0");
            };
            core.NavigationStarting += (s,e) => { if (LocalNavigation(e.Uri)) { ClearMissing(); PageChanged(e.Uri); } if (!LocalNavigation(e.Uri)) { e.Cancel=true; Log("ניווט נחסם · "+e.Uri); } };
            core.FrameNavigationStarting += (s,e) => { if (!LocalNavigation(e.Uri) && !e.Uri.StartsWith("data:",StringComparison.OrdinalIgnoreCase)) e.Cancel=true; };
            core.NewWindowRequested += (s,e) => { e.Handled=true; if (LocalNavigation(e.Uri)) core.Navigate(e.Uri); else Log("קישור חיצוני · "+e.Uri); };
            core.LaunchingExternalUriScheme += (s,e) => e.Cancel=true;
            core.ContainsFullScreenElementChanged += (s,e) => owner.PageFull(this,core.ContainsFullScreenElement);
            core.WebResourceResponseReceived += (s,e) => {
                Uri u; if(Uri.TryCreate(e.Request.Uri,UriKind.Absolute,out u) && Allowed(u)) Track(u);
                if(e.Response.StatusCode>=400) Log(e.Response.StatusCode+" · "+e.Request.Uri);
            };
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
        internal async Task OpenProject(string input) {
            if (opening || core==null) return;
            opening=true; status.Text="פותח פרויקט…";
            try {
                var next=await Task.Run(() => LocalProject.Open(input,data));
                if (IsDisposed) { next.Dispose(); return; }
                StopWatch();
                if(project!=null) { core.ClearVirtualHostNameToFolderMapping(project.Host); project.Dispose(); }
                project=next; loaded.Clear(); pagePath=null;
                missingHidden=File.Exists(MissingPreferencePath());
                ClearMissing();
                core.SetVirtualHostNameToFolderMapping(next.Host,next.Root,CoreWebView2HostResourceAccessKind.DenyCors);
                messages.Clear(); journal.Clear(); library.Visible=false; view.Visible=true;
                core.Navigate(next.Url(next.Page)); owner.Caption(this,Path.GetFileName(input));
                ChangeRecent(input,true);
                if(!Path.GetExtension(input).Equals(".zip",StringComparison.OrdinalIgnoreCase)) Watch(next);
            } catch(Exception e) { if(!IsDisposed) ShowError(e.Message); }
            finally { opening=false; }
        }
        void Watch(LocalProject p) {
            watcher=new FileSystemWatcher(p.Root) {IncludeSubdirectories=true,NotifyFilter=NotifyFilters.LastWrite|NotifyFilters.FileName|NotifyFilters.DirectoryName};
            watcher.InternalBufferSize=65536;
            watcher.SynchronizingObject=this;
            Action<string,bool> changed=(path,tree) => {
                if(project!=p || IsDisposed || !(loaded.Contains(path) || (tree && loaded.Any(f=>f.StartsWith(path+"\\",StringComparison.OrdinalIgnoreCase))))) return;
                refresh.Stop(); refresh.Start();
            };
            // A folder is reported as changed whenever anything is written into it, so only
            // renaming or deleting a folder counts for the files below it.
            watcher.Changed+=(s,e)=>changed(e.FullPath,false); watcher.Created+=(s,e)=>changed(e.FullPath,true);
            watcher.Deleted+=(s,e)=>changed(e.FullPath,true);
            watcher.Renamed+=(s,e)=>{ changed(e.OldFullPath,true); changed(e.FullPath,true); };
            watcher.EnableRaisingEvents=true;
        }
        void Track(Uri uri) {
            try { loaded.Add(Path.GetFullPath(Path.Combine(project.Root,Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/').Replace('/','\\')))); }
            catch(ArgumentException) {} catch(NotSupportedException) {} catch(PathTooLongException) {}
        }
        void PageChanged(string url) {
            Uri uri; string path=Uri.TryCreate(url,UriKind.Absolute,out uri)?uri.AbsolutePath:null;
            if(path!=pagePath) { loaded.Clear(); pagePath=path; }
        }
        // A closed tab stays available for reopening, but should not keep playing or working.
        internal async void Pause() {
            paused=true;
            if(core==null) return;
            try {
                core.IsMuted=true;
                await core.ExecuteScriptAsync("document.querySelectorAll('audio,video').forEach(m=>m.pause())");
                if(!paused || IsDisposed) return;
                view.Visible=false;
                await core.TrySuspendAsync();
                if(!paused && !IsDisposed) core.Resume();
            } catch(Exception e) { if(!IsDisposed) Log(e.Message); }
        }
        internal void Wake() {
            paused=false;
            if(core==null) return;
            try {
                if(core.IsSuspended) core.Resume();
                core.IsMuted=false; view.Visible=project!=null;
            } catch(Exception e) { Log(e.Message); }
        }
        internal void ShowChrome(bool visible) {
            if(chrome==visible) return;
            if(!visible) logOpen=journal.Visible;
            journal.Visible=visible && logOpen;
            chrome=visible; bar.Visible=visible; status.Visible=visible; UpdateMissingBanner();
        }
        void StopWatch() { refresh.Stop(); if(watcher!=null) {watcher.Dispose();watcher=null;} }
        void Reload() {
            if(project!=null && core!=null) core.Reload();
        }
        async void PickFile() {
            using(var d=new OpenFileDialog { Multiselect=true, Filter="דפי HTML וארכיוני ZIP|*.html;*.htm;*.zip" })
                if(d.ShowDialog(this)==DialogResult.OK) await owner.OpenFiles(d.FileNames);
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
        string MissingPreferencePath() { return Path.Combine(data,"preferences",project.Host+".hide-libraries"); }
        void SetMissingHidden(bool hidden) {
            if(project==null) return;
            try {
                string path=MissingPreferencePath();
                if(hidden) {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllText(path,"");
                } else if(File.Exists(path)) File.Delete(path);
                missingHidden=hidden;
                UpdateMissingBanner();
            } catch(Exception err) { ShowError(err.Message); }
        }
        void UpdateMissingBanner() {
            missingBanner.Visible=chrome && missing.Count>0 && !missingHidden;
            restoreMissing.Visible=missing.Count>0 && missingHidden;
        }
        void ClearMissing() { missing.Clear(); UpdateMissingBanner(); }
        void PickLibrary() {
            if(project==null || missing.Count==0) return;
            var current=project;
            using(var dialog=new Form {Text="ספריות חסרות",Width=780,Height=300,StartPosition=FormStartPosition.CenterParent})
            using(var list=new ListBox {Dock=DockStyle.Fill,HorizontalScrollbar=true})
            using(var ok=new Button {Text="בחר קובץ מקומי",Dock=DockStyle.Bottom,Height=34,DialogResult=DialogResult.OK})
            using(var builtin=new Button {Dock=DockStyle.Bottom,Height=34,DialogResult=DialogResult.Yes}) {
                var urls=missing.ToArray();
                list.Items.AddRange(urls.Select(OfflineLibraries.Label).Cast<object>().ToArray());                 list.SelectedIndexChanged+=(s,e)=>{
                    var near=list.SelectedIndex<0?null:OfflineLibraries.Near(urls[list.SelectedIndex]);
                    builtin.Visible=near!=null;
                    if(near!=null) builtin.Text="השתמש בגרסה "+near.Version+" הכלולה בתוכנה (לא יתאים אם הדף מגדיר בדיקת integrity)";
                };
                list.SelectedIndex=0;
                dialog.Controls.Add(list); dialog.Controls.Add(builtin); dialog.Controls.Add(ok); dialog.AcceptButton=ok;
                var answer=dialog.ShowDialog(this);
                if((answer!=DialogResult.OK && answer!=DialogResult.Yes) || list.SelectedItem==null || project!=current) return;
                string url=urls[list.SelectedIndex];
                if(answer==DialogResult.Yes) {
                    try { OfflineLibraries.AttachNear(data,current.Host,url); Reload(); }
                    catch(Exception err) { ShowError(err.Message); }
                    return;
                }
                using(var file=new OpenFileDialog {Filter="קובצי ספרייה|*.js;*.mjs;*.css|כל הקבצים|*.*"}) {
                    if(file.ShowDialog(this)!=DialogResult.OK || project!=current) return;
                    try { OfflineLibraries.Attach(data,current.Host,url,file.FileName); Reload(); }
                    catch(Exception err) { ShowError(err.Message); }
                }
            }
        }
        void ToggleLog() { journal.Visible=!journal.Visible; if(journal.Visible) journal.Lines=messages.Count==0?new[]{"טרם נרשמו הודעות"}:messages.ToArray(); }
        internal bool Empty { get { return project==null && !opening; } }
        protected override bool ProcessCmdKey(ref Message m,Keys key) {
            if(key==Keys.F5) {Reload();return true;}
            if(key==(Keys.Control|Keys.O)) {PickFile();return true;}
            return base.ProcessCmdKey(ref m,key);
        }
    }
}
