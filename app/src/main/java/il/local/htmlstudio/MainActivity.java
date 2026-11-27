package il.local.htmlstudio;

import android.app.*;
import android.content.*;
import android.database.Cursor;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.*;
import android.provider.DocumentsContract;
import android.provider.OpenableColumns;
import android.view.*;
import android.webkit.*;
import android.widget.*;
import java.io.*;
import java.util.*;

public class MainActivity extends Activity {
    private static final int SINGLE = 1, ZIP = 2, TREE = 3, ATTACH = 4;
    private static final int INK = 0xff173835, GREEN = 0xff14655b, PAPER = 0xfff6f5ef, WHITE = Color.WHITE;
    private LinearLayout shell, screen;
    private WebView web;
    private View fullView;
    private WebChromeClient.CustomViewCallback fullCallback;
    private ValueCallback<Uri[]> fileCallback;
    private final ArrayDeque<String> messages = new ArrayDeque<>();
    private android.content.SharedPreferences prefs;
    private File library;
    private String project;
    private boolean busy;

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        prefs = getSharedPreferences("library", MODE_PRIVATE);
        library = new File(getFilesDir(), "projects");
        library.mkdirs();
        shell = new LinearLayout(this);
        shell.setOrientation(LinearLayout.VERTICAL);
        shell.setLayoutDirection(View.LAYOUT_DIRECTION_RTL);
        shell.setBackgroundColor(PAPER);
        shell.setFitsSystemWindows(true);
        getWindow().setStatusBarColor(INK);
        getWindow().setNavigationBarColor(INK);
        if (Build.VERSION.SDK_INT >= 35) {
            shell.setOnApplyWindowInsetsListener((v, insets) -> {
                android.graphics.Insets bar = insets.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout() | WindowInsets.Type.ime());
                v.setPadding(bar.left, bar.top, bar.right, bar.bottom);
                return insets;
            });
        }
        setContentView(shell);
        if (state != null && state.getString("project") != null && prefs.contains("name." + state.getString("project")))
            open(state.getString("project"));
        else home();
        if (state == null) openIncoming(getIntent());
    }

    @Override protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        setIntent(intent);
        openIncoming(intent);
    }

    private void openIncoming(Intent intent) {
        if (intent == null || !Intent.ACTION_VIEW.equals(intent.getAction())) return;
        Uri uri = intent.getData();
        if (uri == null || !ContentResolver.SCHEME_CONTENT.equals(uri.getScheme())) return;
        if (busy) {
            Toast.makeText(this, "ייבוא אחר מתבצע כעת. נסו לפתוח שוב בסיומו.", Toast.LENGTH_LONG).show();
            return;
        }
        String type = intent.getType();
        boolean zip = "application/zip".equals(type) || "application/x-zip-compressed".equals(type);
        importProject(zip ? ZIP : SINGLE, uri);
    }

    @Override protected void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);
        state.putString("project", project);
    }

    private int dp(int value) { return Math.round(value * getResources().getDisplayMetrics().density); }
    private GradientDrawable shape(int color, int radius) {
        GradientDrawable bg = new GradientDrawable();
        bg.setColor(color); bg.setCornerRadius(dp(radius));
        return bg;
    }
    private TextView label(String text, int size, int color, boolean bold) {
        TextView t = new TextView(this);
        t.setText(text); t.setTextSize(size); t.setTextColor(color);
        if (bold) t.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        return t;
    }
    private Button button(String text, boolean primary, Runnable action) {
        Button b = new Button(this);
        b.setText(text); b.setAllCaps(false); b.setTextSize(16);
        b.setTextColor(primary ? WHITE : INK);
        b.setBackground(shape(primary ? GREEN : WHITE, 12));
        b.setOnClickListener(v -> action.run());
        return b;
    }
    private void add(LinearLayout box, View view, int height, int top) {
        LinearLayout.LayoutParams p = new LinearLayout.LayoutParams(-1, height < 0 ? height : dp(height));
        p.topMargin = dp(top); box.addView(view, p);
    }
    private void clearViewer() {
        if (fullView != null) hideFull();
        shell.removeAllViews();
        if (web != null) {
            ((android.view.ViewGroup)screen).removeView(web);
            web.stopLoading(); web.destroy(); web = null;
        }
        if (fileCallback != null) { fileCallback.onReceiveValue(null); fileCallback = null; }
        project = null;
    }
    private void home() {
        clearViewer();
        ScrollView scroll = new ScrollView(this);
        shell.addView(scroll, new LinearLayout.LayoutParams(-1,-1));
        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setPadding(dp(20),dp(30),dp(20),dp(24));
        scroll.addView(box);
        add(box, label("סטודיו HTML",34,INK,true), -2,0);
        add(box, label("פתיחת דפים ופרויקטים מהמכשיר",17,GREEN,false), -2,3);
        add(box, button("פתיחת קובץ HTML",true,() -> pick(SINGLE)),52,24);
        add(box, button("ייבוא תיקיית פרויקט",false,() -> pick(TREE)),52,8);
        add(box, button("ייבוא קובץ ZIP",false,() -> pick(ZIP)),52,8);
        add(box, label("הספרייה שלי",22,INK,true),-2,28);
        ArrayList<String> ids = new ArrayList<>();
        for (String key : prefs.getAll().keySet()) if (key.startsWith("name.")) ids.add(key.substring(5));
        ids.sort((a,b) -> Long.compare(prefs.getLong("time."+b,0),prefs.getLong("time."+a,0)));
        for (String id : ids)
            add(box,button(prefs.getString("name."+id,"פרויקט"),false,() -> open(id)),50,8);
        if (!prefs.contains("name.demo"))
            add(box,button("פתיחת המחברת לדוגמה",false,() -> importProject(0,null)),50,8);
    }

    private void pick(int mode) {
        if (busy) return;
        Intent i = new Intent(mode == TREE ? Intent.ACTION_OPEN_DOCUMENT_TREE : Intent.ACTION_OPEN_DOCUMENT);
        if (mode != TREE) { i.setType("*/*"); i.addCategory(Intent.CATEGORY_OPENABLE); }
        try { startActivityForResult(i,mode); } catch (ActivityNotFoundException e) { alert("בחירת קובץ","בורר הקבצים אינו זמין במכשיר."); }
    }
    @Override protected void onActivityResult(int req,int result,Intent data) {
        super.onActivityResult(req,result,data);
        if (req == ATTACH) {
            if (fileCallback != null) {
                Uri[] values = null;
                if (result == RESULT_OK && data != null) {
                    if (data.getClipData() != null) {
                        values = new Uri[data.getClipData().getItemCount()];
                        for (int i=0;i<values.length;i++) values[i]=data.getClipData().getItemAt(i).getUri();
                    } else if (data.getData()!=null) values = new Uri[]{data.getData()};
                }
                fileCallback.onReceiveValue(values); fileCallback=null;
            }
        } else if (result == RESULT_OK && data != null && data.getData()!=null && req>=SINGLE && req<=TREE)
            importProject(req,data.getData());
    }
    private String display(Uri uri, String fallback) {
        try (Cursor c=getContentResolver().query(uri,new String[]{OpenableColumns.DISPLAY_NAME},null,null,null)) {
            if (c!=null && c.moveToFirst() && c.getString(0)!=null) return c.getString(0);
        } catch (RuntimeException ignored) { }
        return fallback;
    }
    private void importProject(int mode, Uri uri) {
        if (busy) return;
        busy=true;
        ProgressDialog wait = new ProgressDialog(this);
        wait.setMessage("מכין את הפרויקט לפתיחה…"); wait.setCancelable(false); wait.show();
        new Thread(() -> {
            String id=mode==0?"demo":UUID.randomUUID().toString();
            File folder=new File(library,id);
            boolean created=false;
            try {
                if (!folder.mkdir()) throw new IOException("יצירת הפרויקט נכשלה");
                created=true;
                ProjectFiles reader=new ProjectFiles();
                String title;
                if (mode==0) {
                    title="המחברת לדוגמה";
                    for (String name:getAssets().list("demo"))
                        try (InputStream in=getAssets().open("demo/"+name)) { reader.copy(in,new File(folder,name)); }
                } else if (mode==TREE) {
                    String doc=DocumentsContract.getTreeDocumentId(uri);
                    title=display(DocumentsContract.buildDocumentUriUsingTree(uri,doc),"תיקיית פרויקט");
                    reader.tree(getContentResolver(),uri,doc,folder,0);
                } else {
                    title=display(uri,mode==ZIP?"פרויקט ZIP":"index.html");
                    try (InputStream in=getContentResolver().openInputStream(uri)) {
                        if (in==null) throw new IOException("הקובץ אינו זמין");
                        if (mode==ZIP) reader.zip(in,folder);
                        else {
                            if (!ProjectFiles.html(title)) throw new IOException("יש לבחור קובץ HTML או HTM");
                            reader.copy(in,ProjectFiles.child(folder,new File(title).getName()));
                        }
                    }
                }
                List<String> pages=ProjectFiles.pages(ProjectFiles.siteRoot(folder));
                if (pages.isEmpty()) throw new IOException("לא נמצא דף HTML בפרויקט");
                prefs.edit().putString("name."+id,title).putString("page."+id,pages.get(0))
                    .putLong("time."+id,System.currentTimeMillis()).apply();
                runOnUiThread(() -> {
                    if (isDestroyed()) return;
                    busy=false; wait.dismiss(); open(id);
                    if (pages.size()>1 && !pages.get(0).matches("(?i)index\\.html?")) choosePage(id,pages);
                });
            } catch (Exception e) {
                if (created) ProjectFiles.discardIncomplete(folder);
                runOnUiThread(() -> { if (!isDestroyed()) { busy=false; wait.dismiss(); alert("הייבוא נכשל",e.getMessage()); } });
            }
        },"project-import").start();
    }

    private void alert(String title,String body) {
        new AlertDialog.Builder(this).setTitle(title).setMessage(body).setPositiveButton("סגירה",null).show();
    }
    private void record(String s) {
        String line=s.length()>1000?s.substring(0,1000):s;
        synchronized(messages) { if (messages.size()==100) messages.removeFirst(); messages.addLast(line); }
    }
    private void choosePage(String id,List<String> pages) {
        new AlertDialog.Builder(this).setTitle("בחירת דף").setItems(pages.toArray(new String[0]),(d,i) -> {
            prefs.edit().putString("page."+id,pages.get(i)).apply(); open(id);
        }).show();
    }
    private void open(String id) {
        clearViewer(); project=id;
        synchronized(messages) { messages.clear(); }
        File root=ProjectFiles.siteRoot(new File(library,id));
        String host=id+".htmlstudio.invalid";
        screen=new LinearLayout(this); screen.setOrientation(LinearLayout.VERTICAL);
        shell.addView(screen,new LinearLayout.LayoutParams(-1,-1));
        LinearLayout bar=new LinearLayout(this);
        bar.setPadding(dp(8),dp(4),dp(8),dp(4)); bar.setGravity(Gravity.CENTER_VERTICAL);
        screen.addView(bar,new LinearLayout.LayoutParams(-1,dp(56)));
        bar.addView(button("ספרייה",false,this::home));
        TextView title=label(prefs.getString("name."+id,"פרויקט"),17,INK,true);
        title.setSingleLine(); title.setEllipsize(android.text.TextUtils.TruncateAt.END);
        title.setPadding(dp(8),0,dp(8),0); bar.addView(title,new LinearLayout.LayoutParams(0,-2,1));
        Button menuButton=button("תפריט",false,() -> {});
        bar.addView(menuButton);
        web=new WebView(this);
        screen.addView(web,new LinearLayout.LayoutParams(-1,0,1));
        WebSettings settings=web.getSettings();
        settings.setJavaScriptEnabled(true); settings.setDomStorageEnabled(true);
        settings.setAllowFileAccess(false); settings.setAllowContentAccess(false);
        settings.setSupportZoom(true); settings.setBuiltInZoomControls(true); settings.setDisplayZoomControls(false);
        settings.setUseWideViewPort(true); settings.setLoadWithOverviewMode(true);
        settings.setBlockNetworkLoads(true);
        web.setWebViewClient(new WebViewClient(){
            @Override public WebResourceResponse shouldInterceptRequest(WebView view,WebResourceRequest r) {
                Uri u=r.getUrl();
                if (!"https".equals(u.getScheme()) || !host.equals(u.getHost()) || u.getPort()!=-1) {
                    record("בקשה מחוץ לפרויקט: "+u); return ProjectFiles.error(403,"Offline");
                }
                if (!"GET".equals(r.getMethod()) && !"HEAD".equals(r.getMethod())) {
                    record("הפעולה דורשת שרת: "+r.getMethod()+" "+u.getPath()); return ProjectFiles.error(405,"Method Not Allowed");
                }
                try {
                    WebResourceResponse response=ProjectFiles.serve(root,u.getPath(),r.getRequestHeaders().get("Range"),"HEAD".equals(r.getMethod()));
                    if (response.getStatusCode()>=400) record(response.getStatusCode()+" · "+u.getPath());
                    return response;
                } catch (Exception e) { record("שגיאת קריאה: "+u.getPath()); return ProjectFiles.error(404,"Not Found"); }
            }
            @Override public boolean shouldOverrideUrlLoading(WebView view,WebResourceRequest r) {
                Uri u=r.getUrl();
                if ("https".equals(u.getScheme()) && host.equals(u.getHost()) && u.getPort()==-1) return false;
                record("ניווט חיצוני נחסם: "+u); return true;
            }
            @Override public void onReceivedError(WebView v,WebResourceRequest r,WebResourceError err) {
                record(err.getDescription()+" · "+r.getUrl().getPath());
            }
        });
        web.setWebChromeClient(new WebChromeClient(){
            @Override public boolean onConsoleMessage(ConsoleMessage m) {
                record(m.messageLevel()+" · "+m.message()+"\n"+m.sourceId()+":"+m.lineNumber()); return true;
            }
            @Override public boolean onShowFileChooser(WebView v,ValueCallback<Uri[]> cb,FileChooserParams p) {
                if (fileCallback!=null) fileCallback.onReceiveValue(null);
                fileCallback=cb;
                Intent i=new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("*/*");
                i.putExtra(Intent.EXTRA_ALLOW_MULTIPLE,p.getMode()==FileChooserParams.MODE_OPEN_MULTIPLE);
                try { startActivityForResult(i,ATTACH); } catch (ActivityNotFoundException e) { cb.onReceiveValue(null); fileCallback=null; }
                return true;
            }
            @Override public void onShowCustomView(View v,CustomViewCallback cb) {
                if (fullView!=null) { cb.onCustomViewHidden(); return; }
                fullView=v; fullCallback=cb; screen.setVisibility(View.GONE); shell.addView(v,new LinearLayout.LayoutParams(-1,-1));
            }
            @Override public void onHideCustomView() { hideFull(); }
        });
        menuButton.setOnClickListener(v -> {
            PopupMenu menu=new PopupMenu(this,v);
            for (String name:new String[]{"בחירת דף","רענון","מסך מלא","יומן אבחון"}) menu.getMenu().add(name);
            menu.setOnMenuItemClickListener(item -> {
                switch (item.getTitle().toString()) {
                    case "בחירת דף": choosePage(id,ProjectFiles.pages(root)); break;
                    case "רענון": web.reload(); break;
                    case "מסך מלא": bar.setVisibility(View.GONE); break;
                    default: synchronized(messages) { alert("יומן אבחון",messages.isEmpty()?"טרם נרשמו הודעות":String.join("\n\n",messages)); }
                }
                return true;
            }); menu.show();
        });
        String page=prefs.getString("page."+id,"index.html");
        web.loadUrl(new Uri.Builder().scheme("https").authority(host).path("/"+page).build().toString());
    }
    private void hideFull() {
        if (fullView==null) return;
        shell.removeView(fullView); fullView=null; screen.setVisibility(View.VISIBLE);
        fullCallback.onCustomViewHidden(); fullCallback=null;
    }
    @Override public void onBackPressed() {
        if (fullView!=null) hideFull();
        else if (web!=null && screen.getChildAt(0).getVisibility()==View.GONE) screen.getChildAt(0).setVisibility(View.VISIBLE);
        else if (web!=null && web.canGoBack()) web.goBack();
        else if (web!=null) home();
        else super.onBackPressed();
    }
}