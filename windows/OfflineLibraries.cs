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
        static readonly LibraryCatalog catalog = Load();
        static LibraryCatalog Load() {
            using (var reader = new StreamReader(assembly.GetManifestResourceStream("offline.catalog.tsv"))) return new LibraryCatalog(reader);
        }
        internal static LibraryCatalog.Entry Near(string url) { return catalog.Near(url); }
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
            if (context==CoreWebView2WebResourceContext.Stylesheet || LibraryCatalog.FontStyles(uri.AbsoluteUri) || path.EndsWith(".css",StringComparison.OrdinalIgnoreCase)) return "text/css";
            if (context==CoreWebView2WebResourceContext.Script || path.EndsWith(".js",StringComparison.OrdinalIgnoreCase) || path.EndsWith(".mjs",StringComparison.OrdinalIgnoreCase)) return "application/javascript";
            return null;
        }
        static string LocalFile(string data,string host,string url) {
            using (var sha=SHA256.Create()) {
                string id=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(host+"\n"+url))).Replace("-","");
                return Path.Combine(data,"libraries",id);
            }
        }
        internal static void AttachNear(string data,string host,string url) {
            var entry=catalog.Near(url);
            if(entry==null) throw new IOException("הספרייה אינה כלולה בתוכנה.");
            using(var source=assembly.GetManifestResourceStream("offline."+entry.File)) Save(data,host,url,source);
        }
        internal static void Attach(string data,string host,string url,string source) {
            using(var stream=File.OpenRead(source)) Save(data,host,url,stream);
        }
        static void Save(string data,string host,string url,Stream source) {
            string target=LocalFile(data,host,url);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            string temp=Path.Combine(Path.GetDirectoryName(target),Path.GetRandomFileName());
            try {
                using(var output=File.Create(temp)) source.CopyTo(output);
                if (File.Exists(target)) File.Replace(temp,target,null);
                else File.Move(temp,target);
            } finally { if(File.Exists(temp)) File.Delete(temp); }
        }
        internal static Stream Open(string data,string host,string url,ref string mime) {
            // A file the user attached to this project takes precedence over a bundled one.
            string file=LocalFile(data,host,url);
            if (mime!=null && File.Exists(file)) return new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete);
            string name=catalog.Find(url);
            if (name!=null) {
                mime=Mime(name);
                return assembly.GetManifestResourceStream("offline."+name);
            }
            var fonts=catalog.FontFiles(url);
            if (fonts.Count==0) return null;
            mime="text/css";
            var styles=new MemoryStream();
            foreach (string font in fonts)
                using (var part=assembly.GetManifestResourceStream("offline."+font)) part.CopyTo(styles);
            styles.Position=0;
            return styles;
        }
        static string Mime(string file) {
            switch (Path.GetExtension(file)) {
                case ".css": return "text/css";
                case ".json": return "application/json";
                case ".woff2": return "font/woff2";
                case ".woff": return "font/woff";
                case ".ttf": return "font/ttf";
                case ".png": return "image/png";
                case ".gif": return "image/gif";
                case ".svg": return "image/svg+xml";
                default: return "application/javascript";
            }
        }
    }
}
