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
        bool fullscreen;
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
            Controls.Add(tabs);Controls.Add(header);
            foreach(Control c in new Control[]{this,tabs,header,plus,more}) {
                c.AllowDrop=true;
                c.DragEnter+=(s,e)=>e.Effect=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;
                c.DragDrop+=async(s,e)=>{var paths=e.Data.GetData(DataFormats.FileDrop) as string[];if(paths!=null) await OpenFiles(paths);};
            }
            tabs.SelectedIndexChanged+=(s,e)=>{if(tabs.SelectedTab!=null && tabs.SelectedTab.Controls.Count>0)ActivePane.RefreshLibrary();};
            Shown+=async delegate {await NewTab(initial);};
            FormClosed+=delegate {if(closed!=null)closed.Dispose();menu.Dispose();};
        }
        internal ProjectPane ActivePane { get { return tabs.SelectedTab==null?null:(ProjectPane)tabs.SelectedTab.Controls[0]; } }
        internal void LibraryChanged() { if(ActivePane!=null)ActivePane.RefreshLibrary(); }
        internal void Caption(ProjectPane pane,string title) {
            var page=pane.Parent as TabPage;if(page!=null) {page.Text=title;tabs.Invalidate();}
        }
        async Task NewTab(string path) {
            var page=new TabPage("ספרייה");
            var pane=new ProjectPane(this,data);page.Controls.Add(pane);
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
            if(tabs.TabCount==0)await NewTab(null);
        }
        void Reopen() {
            if(closed==null)return;
            var page=closed;closed=null;tabs.TabPages.Add(page);tabs.SelectedTab=page;
        }
        internal void ToggleFull() {
            fullscreen=!fullscreen;
            if(fullscreen) {previous=WindowState;FormBorderStyle=FormBorderStyle.None;WindowState=FormWindowState.Maximized;}
            else {FormBorderStyle=FormBorderStyle.Sizable;WindowState=previous;}
            header.Visible=!fullscreen;
        }
        internal bool Shortcut(Keys key) {
            if(key==(Keys.Control|Keys.Shift|Keys.T)) {Reopen();return true;}
            if(key==(Keys.Control|Keys.W)) {CloseTab(tabs.SelectedTab);return true;}
            if(key==Keys.F11 || (fullscreen && key==Keys.Escape)) {ToggleFull();return true;}
            return false;
        }
        protected override bool ProcessCmdKey(ref Message m,Keys key) {return Shortcut(key)||base.ProcessCmdKey(ref m,key);}
    }
}
