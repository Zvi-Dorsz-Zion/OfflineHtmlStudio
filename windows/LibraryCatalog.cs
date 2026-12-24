using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace HtmlStudio {
    // Finds a bundled file for a CDN address. LibraryCatalog.java implements the same rules.
    internal sealed class LibraryCatalog {
        internal sealed class Entry { public string Version, File; }
        sealed class Ref { public string Key, Spec, Path; public bool Plain = true; }
        static readonly Regex
            Npm=new Regex(@"^https?://(?:cdn\.jsdelivr\.net/npm|unpkg\.com)/((?:@[^/@?#]+/)?[^/@?#]+)(?:@([^/?#]+))?(?:/([^?#]*))?(?:[?#].*)?$"),
            Cdnjs=new Regex(@"^https?://cdnjs\.cloudflare\.com/ajax/libs/([^/]+)/([^/]+)/([^?#]+)"),
            Jquery=new Regex(@"^https?://code\.jquery\.com/jquery-([0-9][0-9.]*[0-9])((?:\.slim)?(?:\.min)?\.js)"),
            JqueryUi=new Regex(@"^https?://code\.jquery\.com/ui/([^/]+)/([^?#]+)"),
            DataTables=new Regex(@"^https?://cdn\.datatables\.net/([0-9][0-9.]*)/([^?#]+)"),
            Tailwind=new Regex(@"^https?://cdn\.tailwindcss\.com/?([0-9.]*)/?(\?.*)?$"),
            Fonts=new Regex(@"^https?://fonts\.googleapis\.com/css2?\?(.*)$");
        const string Family="https://fonts.googleapis.com/css2?family=";
        readonly Dictionary<string,string> exact=new Dictionary<string,string>(StringComparer.Ordinal);
        readonly Dictionary<string,List<Entry>> versions=new Dictionary<string,List<Entry>>(StringComparer.Ordinal);

        internal LibraryCatalog(TextReader reader) {
            string line;
            while((line=reader.ReadLine())!=null) {
                var fields=line.Split('\t');
                exact.Add(fields[0],fields[1]);
                var r=Parse(fields[0]);
                if(r==null) continue;
                List<Entry> list;
                if(!versions.TryGetValue(r.Key+"\n"+r.Path,out list)) versions.Add(r.Key+"\n"+r.Path,list=new List<Entry>());
                list.Add(new Entry {Version=r.Spec,File=fields[1]});
            }
        }
        static Ref Parse(string url) {
            Match m;
            if((m=Npm.Match(url)).Success) return new Ref {Key="npm:"+m.Groups[1].Value,Spec=m.Groups[2].Value,Path=m.Groups[3].Value};
            if((m=Cdnjs.Match(url)).Success) return new Ref {Key="cdnjs:"+m.Groups[1].Value,Spec=m.Groups[2].Value,Path=m.Groups[3].Value};
            if((m=Jquery.Match(url)).Success) return new Ref {Key="npm:jquery",Spec=m.Groups[1].Value,Path="dist/jquery"+m.Groups[2].Value};
            if((m=JqueryUi.Match(url)).Success) return new Ref {Key="jquery-ui",Spec=m.Groups[1].Value,Path=m.Groups[2].Value};
            if((m=DataTables.Match(url)).Success) return new Ref {Key="datatables",Spec=m.Groups[1].Value,Path=m.Groups[2].Value};
            // Plugins change the generated styles, so an address that asks for them is only a near match.
            if((m=Tailwind.Match(url)).Success) return new Ref {Key="tailwindcss",Spec=m.Groups[1].Value,Path="",Plain=!m.Groups[2].Success};
            return null;
        }
        internal static bool FontStyles(string url) { return Fonts.IsMatch(url); }
        static int Number(string[] parts,int i) {
            // A missing part is zero. A word marks a pre-release, which precedes the release.
            int value;
            return i>=parts.Length?0:Int32.TryParse(parts[i],out value)?value:-1;
        }
        internal static int Compare(string a,string b) {
            string[] x=a.Split('.','-'), y=b.Split('.','-');
            for(int i=0;i<Math.Max(x.Length,y.Length);i++) {
                int c=Number(x,i).CompareTo(Number(y,i));
                if(c!=0) return c;
            }
            return 0;
        }
        // Whether a CDN could answer this request with the given version.
        internal static bool Accepts(string spec,string version) {
            if(spec==version) return true;
            if(version.IndexOf('-')>=0) return false;
            if(spec=="" || spec=="latest") return true;
            bool caret=spec[0]=='^', tilde=spec[0]=='~';
            string bare=caret || tilde?spec.Substring(1):spec;
            string[] want=bare.Split('.'), have=version.Split('.');
            int depth=caret?1:tilde?2:want.Length;
            for(int i=0;i<Math.Min(depth,want.Length);i++) {
                if(want[i]=="x" || want[i]=="X" || want[i]=="*") return true;
                if(i>=have.Length || want[i]!=have[i]) return false;
            }
            return caret || tilde?Compare(version,bare)>=0:want.Length<3;
        }
        IEnumerable<Entry> List(string key,string path) {
            List<Entry> found;
            return versions.TryGetValue(key+"\n"+path,out found)?found:Enumerable.Empty<Entry>();
        }
        internal string Find(string url) {
            string file;
            if(exact.TryGetValue(url,out file)) return file;
            var r=Parse(url);
            if(r==null) return null;
            Entry best=null;
            if(r.Plain) foreach(var e in List(r.Key,r.Path))
                if(Accepts(r.Spec,e.Version) && (best==null || Compare(e.Version,best.Version)>0)) best=e;
            // Styles accepted from a near version ask for their fonts and images by the page's version.
            if(best==null && Regex.IsMatch(r.Path,@"\.(?:woff2?|ttf|png|gif|svg)$",RegexOptions.IgnoreCase)) best=Near(r);
            return best==null?null:best.File;
        }
        // The closest bundled version with the same major number, for the user to approve.
        internal Entry Near(string url) {
            var r=Parse(url);
            return r==null?null:Near(r);
        }
        Entry Near(Ref r) {
            var found=List(r.Key,r.Path);
            if(Regex.IsMatch(r.Path,@"\.min\.(?:js|css)$")) found=found.Concat(List(r.Key,Regex.Replace(r.Path,@"\.min(\.\w+)$","$1")));
            else if(Regex.IsMatch(r.Path,@"\.(?:js|css)$")) found=found.Concat(List(r.Key,Regex.Replace(r.Path,@"(\.\w+)$",".min$1")));
            string spec=r.Spec.TrimStart('^','~');
            bool any=spec=="" || spec=="latest";
            Entry above=null, below=null;
            foreach(var e in found) {
                if(!any && e.Version.Split('.')[0]!=spec.Split('.')[0]) continue;
                if(!any && Compare(e.Version,spec)>=0) {if(above==null || Compare(e.Version,above.Version)<0) above=e;}
                else if(below==null || Compare(e.Version,below.Version)>0) below=e;
            }
            return above ?? below;
        }
        // Style files of the requested Google Fonts families that are bundled.
        internal List<string> FontFiles(string url) {
            var files=new List<string>();
            var m=Fonts.Match(url);
            if(!m.Success) return files;
            foreach(string field in m.Groups[1].Value.Split('&')) {
                if(!field.StartsWith("family=",StringComparison.Ordinal)) continue;
                foreach(string family in Uri.UnescapeDataString(field.Substring(7).Replace('+',' ')).Split('|')) {
                    string file;
                    if(exact.TryGetValue(Family+family.Split(':')[0].Trim().Replace(' ','+'),out file) && !files.Contains(file)) files.Add(file);
                }
            }
            return files;
        }
    }
}
