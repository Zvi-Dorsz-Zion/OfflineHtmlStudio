using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Web.WebView2.Core;

namespace HtmlStudio {
    internal static class OfflineLibraries {
        static readonly Assembly assembly = typeof(OfflineLibraries).Assembly;
        static readonly Dictionary<string,string> catalog = Load();
        static Dictionary<string,string> Load() {
            var entries = new Dictionary<string,string>(StringComparer.Ordinal);
            using (var reader = new StreamReader(assembly.GetManifestResourceStream("offline.catalog.tsv"))) {
                string line;
                while ((line=reader.ReadLine())!=null) {
                    var fields=line.Split('\t');
                    entries.Add(fields[0],fields[1]);
                }
            }
            return entries;
        }
        internal static string Label(string url) {
            var uri=new Uri(url);
            string pattern;
            if(uri.Host=="cdnjs.cloudflare.com") pattern="^/ajax/libs/([^/]+)/([^/]+)/";
            else if(uri.Host=="cdn.jsdelivr.net" || uri.Host=="unpkg.com") pattern="^/(?:npm/)?((?:@[^/]+/)?[^/@]+)@([^/]+)/";
            else return url;
            var match=System.Text.RegularExpressions.Regex.Match(uri.AbsolutePath,pattern);
            return match.Success?match.Groups[1].Value+" "+match.Groups[2].Value+"   "+url:url;
        }
        internal static string Kind(Uri uri, CoreWebView2WebResourceContext context) {
            string path=uri.AbsolutePath;
            if (context==CoreWebView2WebResourceContext.Stylesheet || path.EndsWith(".css",StringComparison.OrdinalIgnoreCase)) return "text/css";
            if (context==CoreWebView2WebResourceContext.Script || path.EndsWith(".js",StringComparison.OrdinalIgnoreCase) || path.EndsWith(".mjs",StringComparison.OrdinalIgnoreCase)) return "application/javascript";
            return null;
        }
        static string LocalFile(string data,string host,string url) {
            using (var sha=SHA256.Create()) {
                string id=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(host+"\n"+url))).Replace("-","");
                return Path.Combine(data,"libraries",id);
            }
        }
        internal static void Attach(string data,string host,string url,string source) {
            string target=LocalFile(data,host,url);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            string temp=Path.Combine(Path.GetDirectoryName(target),Path.GetRandomFileName());
            try {
                File.Copy(source,temp);
                if (File.Exists(target)) File.Replace(temp,target,null);
                else File.Move(temp,target);
            } finally { if(File.Exists(temp)) File.Delete(temp); }
        }
        internal static Stream Open(string data,string host,string url,ref string mime) {
            string name;
            if (catalog.TryGetValue(url,out name)) {
                mime=name.EndsWith(".woff2")?"font/woff2":name.EndsWith(".woff")?"font/woff":name.EndsWith(".ttf")?"font/ttf":name.EndsWith(".png")?"image/png":name.EndsWith(".css")?"text/css":"application/javascript";
                return assembly.GetManifestResourceStream("offline."+name);
            }
            if (mime==null) return null;
            string file=LocalFile(data,host,url);
            return File.Exists(file)?new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete):null;
        }
    }
}
