using System;
using System.IO;
using System.Windows.Forms;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;
[assembly: AssemblyTitle("סטודיו HTML")]
[assembly: AssemblyProduct("Offline HTML Studio")]
[assembly: AssemblyCompany("Zvi-Dorsz-Zion")]

namespace HtmlStudio {
    static class Program {
        internal static readonly bool Portable = File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "portable.ini"));
        internal static string Remember(string path) {
            var home = new Uri(AppDomain.CurrentDomain.BaseDirectory);
            var target = new Uri(Path.GetFullPath(path));
            if (Portable && String.Equals(Path.GetPathRoot(home.LocalPath), Path.GetPathRoot(target.LocalPath), StringComparison.OrdinalIgnoreCase))
                return "@/" + home.MakeRelativeUri(target).ToString();
            return path;
        }
        internal static string Restore(string path) {
            // The stored form stays as it is, because the origin of a page's data is derived from it.
            return path.StartsWith("@/", StringComparison.Ordinal) ? Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                Uri.UnescapeDataString(path.Substring(2)).Replace('/','\\'))) : path;
        }
        internal static string EnginePath() {
            if (!Portable) return null;
            string engine = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Runtime");
            // The light portable package relies on the WebView2 runtime installed on the computer.
            if (!Directory.Exists(engine)) return null;
            // Unpackaged fixed runtimes on Windows 10 require these AppContainer read permissions.
            int build;
            var value = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion","CurrentBuildNumber","");
            if (Int32.TryParse(Convert.ToString(value),out build) && build < 22000 &&
                new DriveInfo(Path.GetPathRoot(engine)).DriveFormat.Equals("NTFS",StringComparison.OrdinalIgnoreCase)) {
                var acl = Directory.GetAccessControl(engine);
                bool changed = false;
                foreach (var id in new[]{"S-1-15-2-1","S-1-15-2-2"}) {
                    var sid = new SecurityIdentifier(id);
                    var inheritance = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
                    bool found = false;
                    foreach(FileSystemAccessRule rule in acl.GetAccessRules(true,true,typeof(SecurityIdentifier))) {
                        if (rule.IdentityReference.Equals(sid) && rule.AccessControlType == AccessControlType.Allow &&
                            (rule.InheritanceFlags & inheritance)==inheritance &&
                            (rule.FileSystemRights & FileSystemRights.ReadAndExecute)==FileSystemRights.ReadAndExecute) {found=true;break;}
                    }
                    if (!found) {
                        acl.AddAccessRule(new FileSystemAccessRule(sid,FileSystemRights.ReadAndExecute,inheritance,
                            PropagationFlags.None,AccessControlType.Allow)); changed=true;
                    }
                }
                if (changed) Directory.SetAccessControl(engine,acl);
            }
            return engine;
        }
        [STAThread]
        static void Main(string[] args) {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OfflineHtmlStudio", "Data");
            if (Portable) data = Path.Combine(Application.StartupPath,"Data");
            Application.Run(new Studio(data, args.Length > 0 ? args[0] : null));
        }
    }
}