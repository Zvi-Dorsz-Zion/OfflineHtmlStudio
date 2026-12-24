package il.local.htmlstudio;

import java.io.*;
import java.nio.charset.StandardCharsets;
import java.util.*;
import java.util.regex.*;

// Finds a bundled file for a CDN address. windows/LibraryCatalog.cs implements the same rules.
final class LibraryCatalog {
    static final class Entry {
        final String version, file;
        Entry(String version,String file) {this.version=version;this.file=file;}
    }
    private static final class Ref {
        final String key, spec, path;
        final boolean plain;
        Ref(String key,String spec,String path,boolean plain) {this.key=key;this.spec=spec==null?"":spec;this.path=path==null?"":path;this.plain=plain;}
    }
    private static final Pattern
        NPM=Pattern.compile("^https?://(?:cdn\\.jsdelivr\\.net/npm|unpkg\\.com)/((?:@[^/@?#]+/)?[^/@?#]+)(?:@([^/?#]+))?(?:/([^?#]*))?(?:[?#].*)?$"),
        CDNJS=Pattern.compile("^https?://cdnjs\\.cloudflare\\.com/ajax/libs/([^/]+)/([^/]+)/([^?#]+)"),
        JQUERY=Pattern.compile("^https?://code\\.jquery\\.com/jquery-(\\d[\\d.]*\\d)((?:\\.slim)?(?:\\.min)?\\.js)"),
        JQUERY_UI=Pattern.compile("^https?://code\\.jquery\\.com/ui/([^/]+)/([^?#]+)"),
        DATATABLES=Pattern.compile("^https?://cdn\\.datatables\\.net/(\\d[\\d.]*)/([^?#]+)"),
        TAILWIND=Pattern.compile("^https?://cdn\\.tailwindcss\\.com/?([\\d.]*)/?(\\?.*)?$"),
        FONTS=Pattern.compile("^https?://fonts\\.googleapis\\.com/css2?\\?(.*)$");
    private static final String FAMILY="https://fonts.googleapis.com/css2?family=";

    private final Map<String,String> exact=new HashMap<>();
    private final Map<String,List<Entry>> versions=new HashMap<>();

    LibraryCatalog(BufferedReader reader) throws IOException {
        String line;
        while((line=reader.readLine())!=null) {
            String[] fields=line.split("\t");
            exact.put(fields[0],fields[1]);
            Ref ref=parse(fields[0]);
            if(ref==null) continue;
            List<Entry> list=versions.get(ref.key+"\n"+ref.path);
            if(list==null) versions.put(ref.key+"\n"+ref.path,list=new ArrayList<>());
            list.add(new Entry(ref.spec,fields[1]));
        }
    }
    private static Ref parse(String url) {
        Matcher m;
        if((m=NPM.matcher(url)).find()) return new Ref("npm:"+m.group(1),m.group(2),m.group(3),true);
        if((m=CDNJS.matcher(url)).find()) return new Ref("cdnjs:"+m.group(1),m.group(2),m.group(3),true);
        if((m=JQUERY.matcher(url)).find()) return new Ref("npm:jquery",m.group(1),"dist/jquery"+m.group(2),true);
        if((m=JQUERY_UI.matcher(url)).find()) return new Ref("jquery-ui",m.group(1),m.group(2),true);
        if((m=DATATABLES.matcher(url)).find()) return new Ref("datatables",m.group(1),m.group(2),true);
        // Plugins change the generated styles, so an address that asks for them is only a near match.
        if((m=TAILWIND.matcher(url)).find()) return new Ref("tailwindcss",m.group(1),"",m.group(2)==null);
        return null;
    }
    static boolean knownScript(String url) {
        Ref ref=parse(url);
        return ref!=null && ref.path.indexOf('.',ref.path.lastIndexOf('/')+1)<0;
    }
    static boolean fontStyles(String url) {return FONTS.matcher(url).find();}

    static int compare(String a,String b) {
        String[] x=a.split("[.-]"), y=b.split("[.-]");
        for(int i=0;i<Math.max(x.length,y.length);i++) {
            int c=Integer.compare(number(x,i),number(y,i));
            if(c!=0) return c;
        }
        return 0;
    }
    private static int number(String[] parts,int i) {
        // A missing part is zero. A word marks a pre-release, which precedes the release.
        if(i>=parts.length) return 0;
        try {return Integer.parseInt(parts[i]);} catch(NumberFormatException e) {return -1;}
    }
    // Whether a CDN could answer this request with the given version.
    static boolean accepts(String spec,String version) {
        if(spec.equals(version)) return true;
        if(version.indexOf('-')>=0) return false;
        if(spec.isEmpty() || spec.equals("latest")) return true;
        char mark=spec.charAt(0);
        boolean range=mark=='^' || mark=='~';
        String[] want=(range?spec.substring(1):spec).split("\\."), have=version.split("\\.");
        int depth=mark=='^'?1:mark=='~'?2:want.length;
        for(int i=0;i<Math.min(depth,want.length);i++) {
            if(want[i].equals("x") || want[i].equals("X") || want[i].equals("*")) return true;
            if(i>=have.length || !want[i].equals(have[i])) return false;
        }
        return range?compare(version,spec.substring(1))>=0:want.length<3;
    }
    private List<Entry> list(String key,String path) {
        List<Entry> found=versions.get(key+"\n"+path);
        return found==null?Collections.<Entry>emptyList():found;
    }
    String find(String url) {
        String file=exact.get(url);
        if(file!=null) return file;
        Ref ref=parse(url);
        if(ref==null) return null;
        Entry best=null;
        if(ref.plain) for(Entry e:list(ref.key,ref.path))
            if(accepts(ref.spec,e.version) && (best==null || compare(e.version,best.version)>0)) best=e;
        // Styles accepted from a near version ask for their fonts and images by the page's version.
        if(best==null && ref.path.matches("(?i).*\\.(?:woff2?|ttf|png|gif|svg)$")) best=near(ref);
        return best==null?null:best.file;
    }
    // The closest bundled version with the same major number, for the user to approve.
    Entry near(String url) {
        Ref ref=parse(url);
        return ref==null?null:near(ref);
    }
    private Entry near(Ref ref) {
        List<Entry> found=new ArrayList<>(list(ref.key,ref.path));
        if(ref.path.matches(".*\\.min\\.(?:js|css)$")) found.addAll(list(ref.key,ref.path.replaceFirst("\\.min(\\.\\w+)$","$1")));
        else if(ref.path.matches(".*\\.(?:js|css)$")) found.addAll(list(ref.key,ref.path.replaceFirst("(\\.\\w+)$",".min$1")));
        String spec=ref.spec.replaceFirst("^[~^]","");
        boolean any=spec.isEmpty() || spec.equals("latest");
        Entry above=null, below=null;
        for(Entry e:found) {
            if(!any && !e.version.split("\\.")[0].equals(spec.split("\\.")[0])) continue;
            if(!any && compare(e.version,spec)>=0) {if(above==null || compare(e.version,above.version)<0) above=e;}
            else if(below==null || compare(e.version,below.version)>0) below=e;
        }
        return above!=null?above:below;
    }
    // Style files of the requested Google Fonts families that are bundled.
    List<String> fonts(String url) {
        List<String> files=new ArrayList<>();
        Matcher m=FONTS.matcher(url);
        if(!m.find()) return files;
        for(String field:m.group(1).split("&")) {
            if(!field.startsWith("family=")) continue;
            String value;
            try {value=java.net.URLDecoder.decode(field.substring(7),"UTF-8");}
            catch(UnsupportedEncodingException | IllegalArgumentException e) {continue;}
            for(String family:value.split("\\|")) {
                String file=exact.get(FAMILY+family.split(":")[0].trim().replace(' ','+'));
                if(file!=null && !files.contains(file)) files.add(file);
            }
        }
        return files;
    }
}
