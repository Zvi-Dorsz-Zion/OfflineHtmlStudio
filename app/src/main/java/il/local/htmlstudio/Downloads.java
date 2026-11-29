package il.local.htmlstudio;

import android.app.Activity;
import android.content.*;
import android.net.Uri;
import android.util.Base64;
import android.webkit.*;
import android.widget.Toast;
import java.io.*;
import java.util.concurrent.*;
import org.json.*;

// The port belongs to one top-level document. Only the system picker can supply a destination.
final class Downloads {
    private final ProjectTab tab;
    private final WebView view;
    private final String origin;
    private final int code;
    private final ContentResolver resolver;
    private final ExecutorService io=Executors.newSingleThreadExecutor();
    private WebMessagePort port;
    private boolean waiting, pendingPicker;
    private OutputStream output;
    private long remaining;

    Downloads(ProjectTab tab,WebView view,String origin,int code) {
        this.tab=tab; this.view=view; this.origin=origin; this.code=code;
        resolver=tab.host().getContentResolver();
        view.setDownloadListener((url,agent,disposition,type,length)->{
            String name=URLUtil.guessFileName(url,disposition,type);
            view.evaluateJavascript("window.__studioDownload && window.__studioDownload("+JSONObject.quote(url)+","+JSONObject.quote(name)+")",null);
        });
    }
    void install(String url) {
        if(port!=null || !sameOrigin(url))return;
        String script;
        try(java.util.Scanner scanner=new java.util.Scanner(tab.host().getAssets().open("save-file.js"),"UTF-8")) {
            script=scanner.useDelimiter("\\A").next();
        }catch(Exception e){return;}
        WebMessagePort[] pair=view.createWebMessageChannel(); port=pair[0];
        port.setWebMessageCallback(new WebMessagePort.WebMessageCallback(){
            @Override public void onMessage(WebMessagePort sender,WebMessage message) {
                if(sender!=port)return;
                try { handle(new JSONObject(message.getData())); }
                catch(Exception e){fail("שמירת הקובץ נכשלה");}
            }
        });
        view.evaluateJavascript(script,ignored->{
            if(port==pair[0] && sameOrigin(view.getUrl()))
                view.postWebMessage(new WebMessage("studio-save-channel",new WebMessagePort[]{pair[1]}),Uri.parse(origin));
        });
    }
    private boolean sameOrigin(String url) {
        if(url==null)return false;
        Uri u=Uri.parse(url);return origin.equals(u.getScheme()+"://"+u.getEncodedAuthority());
    }
    private void reply(String value){if(port!=null)port.postMessage(new WebMessage(value));}
    private void handle(JSONObject m) throws Exception {
        switch(m.getString("op")) {
        case "save":
            if(waiting || pendingPicker || output!=null || !tab.isResumed() || tab.isHidden()){reply("לא זמין");return;}
            remaining=m.getLong("size");
            if(remaining<0)throw new IOException();
            String name=new File(m.optString("name","download")).getName();
            Intent intent=new Intent(Intent.ACTION_CREATE_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE);
            String type=m.optString("type","");
            intent.setType(type.isEmpty()?"application/octet-stream":type);
            intent.putExtra(Intent.EXTRA_TITLE,name.isEmpty()?"download":name);
            waiting=true;pendingPicker=true;tab.startActivityForResult(intent,code);break;
        case "chunk":
            if(output==null || waiting)throw new IOException();
            String encoded=m.getString("data"); if(encoded.length()>45000)throw new IOException();
            byte[] chunk=Base64.decode(encoded,Base64.DEFAULT);
            remaining-=chunk.length;if(remaining<0)throw new IOException();
            write(chunk);break;
        case "finish":
            if(output==null || waiting || remaining!=0)throw new IOException();
            write(null);break;
        case "abort": clearOutput();break;
        default:throw new IOException();
        }
    }
    private void write(byte[] bytes) {
        final OutputStream stream=output; final WebMessagePort session=port;waiting=true;
        io.execute(()->{
            try {
                if(bytes==null)stream.close();else stream.write(bytes);
                view.post(()->{
                    if(port!=session || output!=stream)return;
                    waiting=false;if(bytes==null)output=null;reply("ok");
                });
            } catch(IOException e){view.post(()->{if(port==session)fail("הכתיבה נכשלה");});}
        });
    }
    void destination(Uri uri) {
        if(!pendingPicker)return;
        pendingPicker=false;
        if(!waiting || port==null)return;
        waiting=false;
        if(uri==null){reply("השמירה בוטלה");return;}
        try {output=resolver.openOutputStream(uri,"wt");if(output==null)throw new IOException();reply("ok");}
        catch(Exception e){fail("פתיחת הקובץ נכשלה");}
    }
    private void clearOutput() {
        OutputStream old=output;output=null;waiting=false;
        if(old!=null)io.execute(()->{try{old.close();}catch(IOException ignored){}});
    }
    private void fail(String message) {
        clearOutput();reply(message);
        if(tab.isAdded())Toast.makeText(tab.host(),message,Toast.LENGTH_SHORT).show();
    }
    void reset() {if(port!=null){port.close();port=null;}clearOutput();}
    void close() {reset();io.shutdown();}
}
