using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace HtmlStudio {
    internal sealed class Studio : Form {
        readonly string data;
        readonly TabControl tabs=new TabControl();
        readonly Panel header=new Panel();
        TabPage closed;
        readonly Panel stage=new Panel { Dock=DockStyle.Fill };
        readonly Label hint=new Label { Text="יציאה ממסך מלא: Esc או F11", AutoSize=true, Visible=false, Padding=new Padding(12,7,12,7) };
        readonly Timer hintTimer=new Timer { Interval=2800 };
        bool fullscreen, pageFull;
        FormWindowState previous;
        internal Studio(string dataFolder,string initial) {
            data=dataFolder; Text="סטודיו HTML"; Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
#if EXTENDED
            Text="סטודיו HTML מורחב";
#endif
            StartPosition=FormStartPosition.CenterScreen; Size=new Size(1060,720); MinimumSize=new Size(720,480);
            Font=new Font("Segoe UI",10); RightToLeft=RightToLeft.Yes;
            tabs.Dock=DockStyle.Fill; tabs.DrawMode=TabDrawMode.OwnerDrawFixed;
            tabs.SizeMode=TabSizeMode.Fixed; tabs.ItemSize=new Size(154,30);
            tabs.DrawItem+=(s,e)=>{
                var rect=tabs.GetTabRect(e.Index); bool selected=tabs.SelectedIndex==e.Index;
                e.Graphics.FillRectangle(selected?Brushes.Teal:SystemBrushes.Control,rect);
                var ink=selected?Color.White:SystemColors.ControlText;
                TextRenderer.DrawText(e.Graphics,tabs.TabPages[e.Index].Text,Font,
                    new Rectangle(rect.X+23,rect.Y,rect.Width-29,rect.Height),ink,
                    TextFormatFlags.Right|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(e.Graphics,"×",Font,new Rectangle(rect.X,rect.Y,24,rect.Height),ink,
                    TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            };
            tabs.MouseDown+=(s,e)=>{
                for(int i=0;i<tabs.TabCount;i++) {
                    Rectangle r=tabs.GetTabRect(i);
                    if(r.Contains(e.Location) && (e.Button==MouseButtons.Middle || (e.Button==MouseButtons.Left && e.X<r.Left+24))) {
                        CloseTab(tabs.TabPages[i]); break;
                    }
                }
            };
            header.Height=35;header.Dock=DockStyle.Top;
            var plus=new Button {Text="＋",AccessibleName="כרטיסייה חדשה",Dock=DockStyle.Right,Width=48};
            plus.Click+=async delegate {await NewTab(null);};
            var more=new Button {Text="כרטיסיות ▾",Dock=DockStyle.Right,Width=105};
            var menu=new ContextMenuStrip(); var undo=menu.Items.Add("פתיחה מחדש של כרטיסייה שנסגרה",null,(s,e)=>Reopen());
            more.Click+=(s,e)=>{undo.Enabled=closed!=null;menu.Show(more,0,more.Height);};
            header.Controls.Add(more);header.Controls.Add(plus);
            hint.BackColor=Color.FromArgb(22,56,52); hint.ForeColor=Color.White;
            hintTimer.Tick+=delegate {hintTimer.Stop();hint.Visible=false;};
            stage.Controls.Add(hint);stage.Controls.Add(tabs);
            stage.Resize+=delegate {PlaceTabs();};
            Controls.Add(stage);Controls.Add(header);
            foreach(Control c in new Control[]{this,tabs,header,plus,more}) {
                c.AllowDrop=true;
                c.DragEnter+=(s,e)=>e.Effect=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;
                c.DragDrop+=async(s,e)=>{var paths=e.Data.GetData(DataFormats.FileDrop) as string[];if(paths!=null) await OpenFiles(paths);};
            }
            tabs.SelectedIndexChanged+=(s,e)=>{if(tabs.SelectedTab!=null && tabs.SelectedTab.Controls.Count>0)ActivePane.RefreshLibrary();};
            Shown+=async delegate {await NewTab(initial);};
            FormClosed+=delegate {if(closed!=null)closed.Dispose();menu.Dispose();hintTimer.Dispose();};
        }
        internal ProjectPane ActivePane { get { return tabs.SelectedTab==null?null:(ProjectPane)tabs.SelectedTab.Controls[0]; } }
        internal void LibraryChanged() { if(ActivePane!=null)ActivePane.RefreshLibrary(); }
        internal void Caption(ProjectPane pane,string title) {
            var page=pane.Parent as TabPage;if(page!=null) {page.Text=title;tabs.Invalidate();}
        }
        async Task NewTab(string path) {
            var page=new TabPage("ספרייה");
            var pane=new ProjectPane(this,data);page.Controls.Add(pane);
            if(fullscreen)pane.ShowChrome(false);
            tabs.TabPages.Add(page);tabs.SelectedTab=page;
            await pane.Initialize(path);
        }
        internal async Task OpenFiles(string[] paths) {
            foreach(string path in paths) {
                var current=ActivePane;
                if(current!=null && current.Empty) await current.OpenProject(path);
                else await NewTab(path);
            }
        }
        async void CloseTab(TabPage page) {
            if(page==null)return;
            if(closed!=null)closed.Dispose();closed=page;tabs.TabPages.Remove(page);
            ((ProjectPane)page.Controls[0]).Pause();
            if(tabs.TabCount==0)await NewTab(null);
        }
        void Reopen() {
            if(closed==null)return;
            var page=closed;closed=null;tabs.TabPages.Add(page);tabs.SelectedTab=page;
            var pane=(ProjectPane)page.Controls[0];pane.ShowChrome(!fullscreen);pane.Wake();
        }
        internal void ToggleFull() { pageFull=false; SetFull(!fullscreen); }
        // Follows the page's own fullscreen request, unless the user is already in full screen.
        internal void PageFull(ProjectPane pane,bool on) {
            if(on && !fullscreen && pane==ActivePane) {pageFull=true;SetFull(true);}
            else if(!on && pageFull) {pageFull=false;SetFull(false);}
        }
        void SetFull(bool on) {
            fullscreen=on;
            if(on) {
                previous=WindowState;
                // A maximized window keeps the taskbar area unless it is restored first.
                WindowState=FormWindowState.Normal;FormBorderStyle=FormBorderStyle.None;WindowState=FormWindowState.Maximized;
            } else {FormBorderStyle=FormBorderStyle.Sizable;WindowState=previous;}
            header.Visible=!on;
            foreach(TabPage page in tabs.TabPages)((ProjectPane)page.Controls[0]).ShowChrome(!on);
            PlaceTabs();
            hintTimer.Stop();hint.Visible=on && !pageFull;
            if(hint.Visible) {hint.Location=new Point((stage.Width-hint.Width)/2,12);hint.BringToFront();hintTimer.Start();}
        }
        // Moves the tab strip and its border outside the visible area. Changing the TabControl
        // style instead would recreate its handle, and with it the live pages.
        void PlaceTabs() {
            if(!fullscreen) {tabs.Dock=DockStyle.Fill;return;}
            tabs.Dock=DockStyle.None;
            var inner=tabs.DisplayRectangle;
            tabs.Bounds=new Rectangle(-inner.X,-inner.Y,stage.Width+tabs.Width-inner.Width,stage.Height+tabs.Height-inner.Height);
        }
        internal bool Shortcut(Keys key) {
            if(key==(Keys.Control|Keys.Shift|Keys.T)) {Reopen();return true;}
            if(key==(Keys.Control|Keys.W)) {CloseTab(tabs.SelectedTab);return true;}
            if(key==Keys.F11 || (fullscreen && !pageFull && key==Keys.Escape)) {ToggleFull();return true;}
            return false;
        }
        protected override bool ProcessCmdKey(ref Message m,Keys key) {return Shortcut(key)||base.ProcessCmdKey(ref m,key);}
    }
}
