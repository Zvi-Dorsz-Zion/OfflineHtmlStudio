using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class Setup {
    static bool HasRuntime() {
        const string client = @"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        foreach (RegistryHive hive in new [] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
            foreach (RegistryView view in new [] { RegistryView.Registry32, RegistryView.Registry64 })
                using (var root=RegistryKey.OpenBaseKey(hive,view))
                using (var key=root.OpenSubKey(client)) {
                    Version version;
                    if(key!=null && Version.TryParse(Convert.ToString(key.GetValue("pv")),out version) && version.Major>=130) return true;
                }
        return false;
    }
    static void Finished(string directory) {
        using(var dialog=new Form { Text="סטודיו HTML",Width=410,Height=165,StartPosition=FormStartPosition.CenterScreen,
            FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,RightToLeft=RightToLeft.Yes }) {
            var message=new Label {Text="סטודיו HTML הותקן בהצלחה",Dock=DockStyle.Top,Height=55,TextAlign=System.Drawing.ContentAlignment.MiddleCenter};
            var actions=new FlowLayoutPanel {Dock=DockStyle.Bottom,Height=54,Padding=new Padding(8)};
            var open=new Button {Text="פתח עכשיו",AutoSize=true,DialogResult=DialogResult.Yes};
            var done=new Button {Text="סיום",AutoSize=true,DialogResult=DialogResult.OK};
            actions.Controls.Add(open);actions.Controls.Add(done);dialog.Controls.Add(actions);dialog.Controls.Add(message);
            dialog.AcceptButton=done;dialog.CancelButton=done;
            if(dialog.ShowDialog()==DialogResult.Yes) Process.Start(Path.Combine(directory,"OfflineHtmlStudio.exe"));
        }
    }
    [STAThread] static void Main(string[] args) {
        Application.EnableVisualStyles();
        if(args.Length==1 && (args[0]=="--cancelled" || args[0]=="--failed")) {
            MessageBox.Show(args[0]=="--cancelled"?"ההתקנה בוטלה.":"ההתקנה נכשלה.","סטודיו HTML");
            return;
        }
        if(args.Length==1 && args[0]=="--finished") {Finished(AppDomain.CurrentDomain.BaseDirectory);return;}
        if(MessageBox.Show("להתקין את סטודיו HTML? אם חסר מנוע תצוגה מתאים, הוא יותקן מהחבילה המקומית.","סטודיו HTML",MessageBoxButtons.OKCancel)!=DialogResult.OK) return;
        try {
            string dir=AppDomain.CurrentDomain.BaseDirectory;
            if(!HasRuntime()) {
                using(var proc=Process.Start(Path.Combine(dir,"MicrosoftEdgeWebView2RuntimeInstallerX64.exe"),"/silent /install")) {
                    proc.WaitForExit();
                    if(!HasRuntime()) throw new IOException("התקנת מנוע התצוגה נכשלה ("+proc.ExitCode+").");
                }
            }
            using(var proc=Process.Start(Path.Combine(Environment.SystemDirectory,"msiexec.exe"),
                "/i \""+Path.Combine(dir,"OfflineHtmlStudio-Windows-x64.msi")+"\" /qb")) {
                proc.WaitForExit();
                if(proc.ExitCode==1602) {MessageBox.Show("ההתקנה בוטלה.","סטודיו HTML");return;}
                if(proc.ExitCode!=0 && proc.ExitCode!=3010)
                    throw new IOException("ההתקנה נכשלה ("+proc.ExitCode+").");
            }
            Finished(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","OfflineHtmlStudio"));
        } catch(Exception e) { MessageBox.Show(e.Message,"סטודיו HTML"); }
    }
}