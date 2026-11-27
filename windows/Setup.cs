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
    [STAThread] static void Main() {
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
                proc.WaitForExit(); if(proc.ExitCode!=0 && proc.ExitCode!=3010 && proc.ExitCode!=1602)
                    throw new IOException("ההתקנה נכשלה ("+proc.ExitCode+").");
            }
        } catch(Exception e) { MessageBox.Show(e.Message,"סטודיו HTML"); }
    }
}