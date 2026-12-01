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
    private final Map<String,String> catalog=new HashMap<>();

    OfflineLibraries(Context context,String project) throws IOException {
        assets=context.getAssets();
        folder=directory(context,project);
        try(BufferedReader reader=new BufferedReader(new InputStreamReader(assets.open("offline/catalog.tsv"),StandardCharsets.UTF_8))) {
            String line;
            while((line=reader.readLine())!=null) {
                String[] fields=line.split("\\t");
                catalog.put(fields[0],fields[1]);
            }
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
        return match.find()?match.group(1)+" "+match.group(2)+"\\n"+url:url;
    }
    static String kind(WebResourceRequest req) {
        String path=req.getUrl().getPath();
        String dest=req.getRequestHeaders().get("Sec-Fetch-Dest");
        if(path==null) return null;
        path=path.toLowerCase(Locale.ROOT);
        if(path.endsWith(".css") || "style".equals(dest)) return "text/css";
        if(path.endsWith(".js") || path.endsWith(".mjs") || "script".equals(dest)) return "application/javascript";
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
        String file=catalog.get(url);
        InputStream in;
        if(file!=null) {
            mime=file.endsWith(".woff2")?"font/woff2":file.endsWith(".woff")?"font/woff":file.endsWith(".ttf")?"font/ttf":file.endsWith(".css")?"text/css":file.endsWith(".png")?"image/png":"application/javascript";
            in=assets.open("offline/"+file);
        } else {
            if(mime==null) return null;
            File path=local(url);
            if(!path.isFile()) return null;
            in=new FileInputStream(path);
        }
        if("HEAD".equals(req.getMethod())) {in.close(); in=new ByteArrayInputStream(new byte[0]);}
        Map<String,String> headers=new HashMap<>();
        headers.put("Access-Control-Allow-Origin",origin);
        headers.put("X-Content-Type-Options","nosniff");
        headers.put("Cache-Control","no-store");
        return new WebResourceResponse(mime,mime.startsWith("image/") || mime.startsWith("font/")?null:"UTF-8",200,"OK",headers,in);
    }
}
