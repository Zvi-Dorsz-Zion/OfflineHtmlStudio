package il.local.htmlstudio;

import android.content.Context;
import android.content.res.AssetManager;
import android.net.Uri;
import android.webkit.WebResourceRequest;
import android.webkit.WebResourceResponse;
import java.io.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.StandardCopyOption;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.*;

final class OfflineLibraries {
    private final AssetManager assets;
    private final File folder;
    private final LibraryCatalog catalog;
    private static LibraryCatalog shared;

    OfflineLibraries(Context context,String project) throws IOException {
        assets=context.getAssets();
        folder=directory(context,project);
        catalog=load(assets);
    }
    private static synchronized LibraryCatalog load(AssetManager assets) throws IOException {
        if(shared==null) try(BufferedReader reader=new BufferedReader(new InputStreamReader(assets.open("offline/catalog.tsv"),StandardCharsets.UTF_8))) {
            shared=new LibraryCatalog(reader);
        }
        return shared;
    }
    LibraryCatalog.Entry near(String url) {return catalog.near(url);}
    void attachNear(String url) throws IOException {
        LibraryCatalog.Entry entry=catalog.near(url);
        if(entry==null) throw new IOException("הספרייה אינה כלולה באפליקציה");
        try(InputStream in=assets.open("offline/"+entry.file)) {attach(url,in);}
    }
    private static String mime(String file) {
        switch(file.substring(file.lastIndexOf('.')+1)) {
            case "css": return "text/css";
            case "json": return "application/json";
            case "woff2": return "font/woff2";
            case "woff": return "font/woff";
            case "ttf": return "font/ttf";
            case "png": return "image/png";
            case "gif": return "image/gif";
            case "svg": return "image/svg+xml";
            default: return "application/javascript";
        }
    }
    static File directory(Context context,String project) {
        return new File(new File(context.getFilesDir(),"libraries"),project);
    }
    static String label(String url) {
        Uri uri=Uri.parse(url);
        String host=uri.getHost(), path=uri.getPath();
        if(path==null) return url;
        String expression;
        if("cdnjs.cloudflare.com".equals(host)) expression="^/ajax/libs/([^/]+)/([^/]+)/";
        else if("cdn.jsdelivr.net".equals(host) || "unpkg.com".equals(host))
            expression="^/(?:npm/)?((?:@[^/]+/)?[^/@]+)@([^/]+)/";
        else return url;
        java.util.regex.Matcher match=java.util.regex.Pattern.compile(expression).matcher(path);
        return match.find()?match.group(1)+" "+match.group(2)+"\n"+url:url;
    }
    static String kind(WebResourceRequest req) {
        String path=req.getUrl().getPath();
        String dest=req.getRequestHeaders().get("Sec-Fetch-Dest");
        if(path==null) return null;
        path=path.toLowerCase(Locale.ROOT);
        String accept=req.getRequestHeaders().get("Accept"), url=req.getUrl().toString();
        if(path.endsWith(".css") || "style".equals(dest) || (accept!=null && accept.startsWith("text/css")) || LibraryCatalog.fontStyles(url)) return "text/css";
        if(path.endsWith(".js") || path.endsWith(".mjs") || "script".equals(dest) || LibraryCatalog.knownScript(url)) return "application/javascript";
        return null;
    }
    private File local(String url) {
        try {
            byte[] digest=MessageDigest.getInstance("SHA-256").digest(url.getBytes(StandardCharsets.UTF_8));
            return new File(folder,android.util.Base64.encodeToString(digest,android.util.Base64.URL_SAFE | android.util.Base64.NO_WRAP | android.util.Base64.NO_PADDING));
        } catch(NoSuchAlgorithmException e) {throw new AssertionError(e);}
    }
    void attach(String url,InputStream input) throws IOException {
        if(!folder.isDirectory() && !folder.mkdirs() && !folder.isDirectory()) throw new IOException("יצירת תיקיית הספריות נכשלה");
        File tmp=new File(folder,"import-"+UUID.randomUUID()+".tmp");
        try {
            new ProjectFiles().copy(input,tmp);
            Files.move(tmp.toPath(),local(url).toPath(),StandardCopyOption.ATOMIC_MOVE,StandardCopyOption.REPLACE_EXISTING);
        } finally {tmp.delete();}
    }
    WebResourceResponse open(WebResourceRequest req,String origin,String mime) throws IOException {
        String url=req.getUrl().toString();
        // A file the user attached to this project takes precedence over a bundled one.
        File path=local(url);
        String file=catalog.find(url);
        List<String> fonts=catalog.fonts(url);
        InputStream in;
        if(mime!=null && path.isFile()) in=new FileInputStream(path);
        else if(file!=null) {
            mime=mime(file);
            in=assets.open("offline/"+file);
        } else if(!fonts.isEmpty()) {
            mime="text/css";
            ArrayList<InputStream> parts=new ArrayList<>();
            for(String font:fonts) parts.add(assets.open("offline/"+font));
            in=new SequenceInputStream(Collections.enumeration(parts));
        } else return null;
        if("HEAD".equals(req.getMethod())) {in.close(); in=new ByteArrayInputStream(new byte[0]);}
        Map<String,String> headers=new HashMap<>();
        headers.put("Access-Control-Allow-Origin",origin);
        headers.put("X-Content-Type-Options","nosniff");
        headers.put("Cache-Control","no-store");
        return new WebResourceResponse(mime,mime.startsWith("image/") || mime.startsWith("font/")?null:"UTF-8",200,"OK",headers,in);
    }
}
