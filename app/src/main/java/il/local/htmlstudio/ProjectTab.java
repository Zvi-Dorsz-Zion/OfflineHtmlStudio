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

public class ProjectTab extends Fragment {
    private static final int SINGLE = 1, ZIP = 2, TREE = 3, ATTACH = 4, UPDATE = 5;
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
    private boolean busy, closed, full;
    private View bar;
    private String resume, updating;
    private final Set<String> missingFiles=new LinkedHashSet<>();
    private Button filesButton;
    private LinearLayout filesBanner;
    private static final int PICK_LIBRARY=9;
    private final Set<String> missing=new LinkedHashSet<>();
    private Button missingButton;
    private LinearLayout missingBanner;
    private OfflineLibraries libraries;
    private String pendingLibrary;
    private String snapshot;
    private static final Map<String,Integer> readers=new HashMap<>();
    private static final Set<String> retired=new HashSet<>();
    private static synchronized void releaseSnapshot(File library,String key,boolean retire) {
        if(key==null)return;
        if(retire) retired.add(key);
        else if(readers.containsKey(key)) {
            int count=readers.get(key)-1;
            if(count==0) readers.remove(key); else readers.put(key,count);
        }
        if(!readers.containsKey(key) && retired.remove(key)) {
            File copy=new File(library,key);
            new Thread(()->ProjectFiles.discardIncomplete(copy),"remove-import").start();
        }
    }
    private static synchronized void retain(String key) { readers.put(key,readers.getOrDefault(key,0)+1); }
    private String sourceKey(int mode,Uri uri) {
        if(uri==null)return "demo";
        if(mode==TREE) return "tree:"+uri.getAuthority()+"/"+DocumentsContract.getTreeDocumentId(uri);
        if(DocumentsContract.isDocumentUri(host(),uri))
            return "doc:"+uri.getAuthority()+"/"+DocumentsContract.getDocumentId(uri);
        return uri.normalizeScheme().toString();
    }
    void libraryChanged(String removed) {
        if(shell!=null && (project==null || project.equals(removed))) home();
    }
    private void removeProject(String id) {
        new AlertDialog.Builder(host()).setTitle("הסרה מהספרייה")
            .setMessage("להסיר את העותק המקומי של "+prefs.getString("name."+id,"הפרויקט")+" ולסגור את הכרטיסיות שמציגות אותו?")
            .setNegativeButton("ביטול",null).setPositiveButton("הסר",(d,w)->{
                String folder=prefs.getString("copy."+id,id);
                SharedPreferences.Editor e=prefs.edit();
                for(String prefix:new String[]{"name.","page.","time.","source.","copy.","hash.","hideLibraries.","hideFiles."}) e.remove(prefix+id);
                e.apply();
                host().libraryChanged(id);
                ProjectFiles.discardIncomplete(OfflineLibraries.directory(host(),id));
                WebStorage.getInstance().deleteOrigin("https://"+id+".htmlstudio.invalid");
                releaseSnapshot(library,folder,true);
            }).show();
    }

    private final ArrayDeque<Access> requests=new ArrayDeque<>();
    private Access asking;
    private static final int ASK=7, SAVE=8;
    private static final String COARSE=android.Manifest.permission.ACCESS_COARSE_LOCATION,
        FINE=android.Manifest.permission.ACCESS_FINE_LOCATION, CAMERA=android.Manifest.permission.CAMERA,
        MIC=android.Manifest.permission.RECORD_AUDIO;
    private Downloads downloads;

    private static class Access {
        final Object key;
        final String[] permissions;
        final java.util.function.Consumer<Boolean> finish;
        Access(Object key,String[] permissions,java.util.function.Consumer<Boolean> finish) {
            this.key=key; this.permissions=permissions; this.finish=finish;
        }
    }
    private boolean granted(String perm) {return host().checkSelfPermission(perm)==android.content.pm.PackageManager.PERMISSION_GRANTED;}
    private boolean trusted(String origin) {
        return isAdded() && !isHidden() && web!=null && project!=null && ("https://"+project+".htmlstudio.invalid").equals(origin.replaceFirst("(:443)?/?$",""));
    }
    private void nextRequest() {
        if(asking!=null || requests.isEmpty()) return;
        asking=requests.removeFirst();
        ArrayList<String> missing=new ArrayList<>();
        for(String p:asking.permissions) if(!granted(p)) missing.add(p);
        if(asking.permissions.length>0 && COARSE.equals(asking.permissions[0]) && granted(COARSE)) missing.clear();
        if(missing.isEmpty() || !isAdded() || isHidden()) {finishRequest();return;}
        requestPermissions(missing.toArray(new String[0]),ASK);
    }
    private void finishRequest() {
        Access a=asking; asking=null;
        if(a!=null) a.finish.accept(isAdded() && !isHidden());
        nextRequest();
    }
    @Override public void onRequestPermissionsResult(int code,String[] permissions,int[] results) {
        super.onRequestPermissionsResult(code,permissions,results);
        if(code==ASK) finishRequest();
    }
    private void cancelRequest(Object key) {
        requests.removeIf(a->a.key.equals(key));
        // Keep the outstanding system dialog serialized until Android returns.
        if(asking!=null && asking.key.equals(key)) asking=new Access(key,new String[0],ok->{});
    }


    MainActivity host() { return (MainActivity)getActivity(); }
    String caption() { return project==null?"ספרייה":prefs.getString("name."+project,"פרויקט"); }
    @Override public View onCreateView(LayoutInflater inflater, ViewGroup container, Bundle state) {
        prefs=host().getSharedPreferences("library",0);
        library=new File(host().getFilesDir(),"projects");library.mkdirs();
        shell=new LinearLayout(host()); shell.setOrientation(LinearLayout.VERTICAL);
        shell.setBackgroundColor(PAPER);
        if(state!=null) {
            closed=state.getBoolean("closed"); updating=state.getString("updating"); resume=state.getString("url");
        }
        if (state != null && state.getString("project") != null && prefs.contains("name." + state.getString("project")))
            open(state.getString("project"));
        else home();
        return shell;
    }
    void openIncoming(Intent intent) {
        if (intent == null || !Intent.ACTION_VIEW.equals(intent.getAction())) return;
        Uri uri = intent.getData();
        if (uri == null || !ContentResolver.SCHEME_CONTENT.equals(uri.getScheme())) return;
        if (busy) {
            Toast.makeText(host(), "ייבוא אחר מתבצע כעת. נסו לפתוח שוב בסיומו.", Toast.LENGTH_LONG).show();
            return;
        }
        String type = intent.getType();
        boolean zip = "application/zip".equals(type) || "application/x-zip-compressed".equals(type);
        importProject(zip ? ZIP : SINGLE, uri);
    }

    @Override public void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);
        state.putString("project", project);
        state.putString("updating", updating); state.putBoolean("closed", closed);
        if (web != null) state.putString("url", web.getUrl());
    }
    @Override public void onPause() { super.onPause(); if(web!=null) web.onPause(); }
    @Override public void onResume() { super.onResume(); if(web!=null && !closed) web.onResume(); }
    // A closed tab stays available for reopening, but should not keep playing.
    void setClosed(boolean value) {
        closed=value;
        if(web==null) return;
        if(closed) {
            web.evaluateJavascript("document.querySelectorAll('audio,video').forEach(m=>m.pause())",null);
            web.onPause();
        } else web.onResume();
    }
    boolean available() { return project==null && !busy; }

    private int dp(int value) { return Math.round(value * getResources().getDisplayMetrics().density); }
    private GradientDrawable shape(int color, int radius) {
        GradientDrawable bg = new GradientDrawable();
        bg.setColor(color); bg.setCornerRadius(dp(radius));
        return bg;
    }
    private TextView label(String text, int size, int color, boolean bold) {
        TextView t = new TextView(host());
        t.setText(text); t.setTextSize(size); t.setTextColor(color);
        if (bold) t.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        return t;
    }
    private Button button(String text, boolean primary, Runnable action) {
        Button b = new Button(host());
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
        leaveFull(); bar=null; missingFiles.clear(); filesButton=null; filesBanner=null;
        pendingLibrary=null; libraries=null; missing.clear(); missingButton=null; missingBanner=null;
        requests.clear();
        if(asking!=null) cancelRequest(asking.key);
        if(downloads!=null){downloads.close();downloads=null;}
        if (fullView != null) hideFull();
        shell.removeAllViews();
        if (web != null) {
            ((android.view.ViewGroup)screen).removeView(web);
            web.stopLoading(); web.destroy(); web = null;
        }
        if (fileCallback != null) { fileCallback.onReceiveValue(null); fileCallback = null; }
        releaseSnapshot(library,snapshot,false); snapshot=null;
        project = null;
    }
    private void home() {
        clearViewer();
        host().refresh();
        ScrollView scroll = new ScrollView(host());
        shell.addView(scroll, new LinearLayout.LayoutParams(-1,-1));
        LinearLayout box = new LinearLayout(host());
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
        for (String id : ids) {
            LinearLayout row=new LinearLayout(host());
            String title=prefs.getString("name."+id,"פרויקט");
            row.addView(button(title,false,()->open(id)),new LinearLayout.LayoutParams(0,-1,1));
            Button more=button("⋮",false,()->{}); more.setContentDescription("אפשרויות "+title);
            more.setMinWidth(0); more.setMinimumWidth(0);
            more.setOnClickListener(v->{
                PopupMenu menu=new PopupMenu(host(),v);
                menu.getMenu().add("עדכון מקובץ חדש").setOnMenuItemClickListener(i->{chooseUpdate(id);return true;});
                menu.getMenu().add("הסר").setOnMenuItemClickListener(i->{removeProject(id);return true;});
                menu.show();
            });
            row.addView(more,new LinearLayout.LayoutParams(dp(48),-1)); add(box,row,50,8);
        }
        if (!prefs.contains("name.demo"))
            add(box,button("פתיחת המחברת לדוגמה",false,() -> importProject(0,null)),50,8);
    }

    private void chooseUpdate(String id) {
        new AlertDialog.Builder(host()).setTitle("עדכון "+prefs.getString("name."+id,"הפרויקט")+" · הנתונים שנשמרו בדף יישארו")
            .setItems(new String[]{"קובץ HTML או ZIP","תיקיית פרויקט"},(d,i)->{updating=id;pick(i==0?UPDATE:TREE);})
            .setNegativeButton("ביטול",null).show();
    }
    private void pick(int mode) {
        if (busy) return;
        Intent i = new Intent(mode == TREE ? Intent.ACTION_OPEN_DOCUMENT_TREE : Intent.ACTION_OPEN_DOCUMENT);
        if (mode != TREE) { i.setType("*/*"); i.addCategory(Intent.CATEGORY_OPENABLE); }
        try { startActivityForResult(i,mode); } catch (ActivityNotFoundException e) { alert("בחירת קובץ","בורר הקבצים אינו זמין במכשיר."); }
    }
    @Override public void onActivityResult(int req,int result,Intent data) {
        super.onActivityResult(req,result,data);
        if(req==PICK_LIBRARY) {
            String url=pendingLibrary;
            pendingLibrary=null;
            if(result==Activity.RESULT_OK && data!=null && data.getData()!=null && url!=null && libraries!=null)
                attachLibrary(url,data.getData());
            return;
        }
        if(req==SAVE) {
            if(downloads!=null) downloads.destination(result==Activity.RESULT_OK && data!=null?data.getData():null);
            return;
        }
        if (req == ATTACH) {
            if (fileCallback != null) {
                Uri[] values = null;
                if (result == Activity.RESULT_OK && data != null) {
                    if (data.getClipData() != null) {
                        values = new Uri[data.getClipData().getItemCount()];
                        for (int i=0;i<values.length;i++) values[i]=data.getClipData().getItemAt(i).getUri();
                    } else if (data.getData()!=null) values = new Uri[]{data.getData()};
                }
                fileCallback.onReceiveValue(values); fileCallback=null;
            }
        } else if (req>=SINGLE && req<=UPDATE) {
            String target=updating; updating=null;
            if (result != Activity.RESULT_OK || data == null || data.getData()==null) return;
            int mode=req;
            if (mode==UPDATE) mode=display(data.getData(),"").toLowerCase(Locale.ROOT).endsWith(".zip")?ZIP:SINGLE;
            importProject(mode,data.getData(),target);
        }
    }
    private String display(Uri uri, String fallback) {
        try (Cursor c=host().getContentResolver().query(uri,new String[]{OpenableColumns.DISPLAY_NAME},null,null,null)) {
            if (c!=null && c.moveToFirst() && c.getString(0)!=null) return c.getString(0);
        } catch (RuntimeException ignored) { }
        return fallback;
    }
    private void importProject(int mode, Uri uri) { importProject(mode,uri,null); }
    // A target keeps its identity, and with it the data its pages stored, while its files are replaced.
    private void importProject(int mode, Uri uri, String target) {
        if (busy) return;
        Activity activity=host();
        String source=sourceKey(mode,uri);
        busy=true;
        ProgressDialog wait = new ProgressDialog(host());
        wait.setMessage("מכין את הפרויקט לפתיחה…"); wait.setCancelable(false); wait.show();
        new Thread(() -> {
            String copy=UUID.randomUUID().toString();
            File folder=new File(library,copy);
            boolean created=false;
            try {
                if (!folder.mkdir()) throw new IOException("יצירת הפרויקט נכשלה");
                created=true;
                ProjectFiles reader=new ProjectFiles();
                String title;
                if (mode==0) {
                    title="המחברת לדוגמה";
                    for (String name:host().getAssets().list("demo"))
                        try (InputStream in=host().getAssets().open("demo/"+name)) { reader.copy(in,new File(folder,name)); }
                } else if (mode==TREE) {
                    String doc=DocumentsContract.getTreeDocumentId(uri);
                    title=display(DocumentsContract.buildDocumentUriUsingTree(uri,doc),"תיקיית פרויקט");
                    reader.tree(host().getContentResolver(),uri,doc,folder,0);
                } else {
                    title=display(uri,mode==ZIP?"פרויקט ZIP":"index.html");
                    try (InputStream in=host().getContentResolver().openInputStream(uri)) {
                        if (in==null) throw new IOException("הקובץ אינו זמין");
                        if (mode==ZIP) reader.zip(in,folder);
                        else {
                            if (!ProjectFiles.html(title)) throw new IOException("יש לבחור קובץ HTML או HTM");
                            reader.copy(in,ProjectFiles.child(folder,new File(title).getName()));
                        }
                    }
                }
                List<String> pages=ProjectFiles.pages(ProjectFiles.siteRoot(folder));
                String hash=ProjectFiles.fingerprint(folder);
                if (pages.isEmpty()) throw new IOException("לא נמצא דף HTML בפרויקט");
                activity.runOnUiThread(() -> {
                    if (!isAdded() || activity.isDestroyed()) {releaseSnapshot(library,copy,true);return;}
                    String existing=mode==0?"demo":copy;
                    for(Map.Entry<String,?> entry:prefs.getAll().entrySet())
                        if(entry.getKey().startsWith("source.") && source.equals(entry.getValue())) {
                            existing=entry.getKey().substring(7);break;
                        }
                    boolean update=target!=null && prefs.contains("name."+target);
                    if(update && !existing.equals(target)) {
                        prefs.edit().remove("source."+existing).apply(); existing=target;
                    }
                    String id=existing, name=update && mode==TREE?prefs.getString("name."+id,title):title;
                    String old=prefs.contains("name."+id)?prefs.getString("copy."+id,id):null;
                    boolean unchanged=old!=null && hash.equals(prefs.getString("hash."+id,null))
                        && new File(library,old).isDirectory();
                    String selectedCopy=unchanged?old:copy;
                    String page=prefs.getString("page."+id,pages.get(0));
                    prefs.edit().putString("name."+id,name).putString("source."+id,source)
                        .putString("hash."+id,hash).putString("copy."+id,selectedCopy).putString("page."+id,pages.contains(page)?page:pages.get(0))
                        .putLong("time."+id,System.currentTimeMillis()).apply();
                    busy=false; wait.dismiss(); open(id);
                    releaseSnapshot(library,unchanged?copy:old,true);
                    host().libraryChanged(null);
                    if (!(update && pages.contains(page)) && pages.size()>1 && !pages.get(0).matches("(?i)index\\.html?")) choosePage(id,pages);
                });
            } catch (Exception e) {
                if (created) ProjectFiles.discardIncomplete(folder);
                activity.runOnUiThread(() -> { if (isAdded() && !activity.isDestroyed()) { busy=false; wait.dismiss(); alert("הייבוא נכשל",e.getMessage()); } });
            }
        },"project-import").start();
    }

    private void alert(String title,String body) {
        new AlertDialog.Builder(host()).setTitle(title).setMessage(body).setPositiveButton("סגירה",null).show();
    }
    private void record(String s) {
        String line=s.length()>1000?s.substring(0,1000):s;
        synchronized(messages) { if (messages.size()==100) messages.removeFirst(); messages.addLast(line); }
    }
    private void choosePage(String id,List<String> pages) {
        new AlertDialog.Builder(host()).setTitle("בחירת דף").setItems(pages.toArray(new String[0]),(d,i) -> {
            prefs.edit().putString("page."+id,pages.get(i)).apply(); open(id);
        }).show();
    }
    private void updateMissingBanner() {
        boolean hidden=prefs.getBoolean("hideLibraries."+project,false);
        missingBanner.setVisibility(!missing.isEmpty() && !hidden && !full ? View.VISIBLE : View.GONE);
        filesBanner.setVisibility(!missingFiles.isEmpty() && !full && !prefs.getBoolean("hideFiles."+project,false) ? View.VISIBLE : View.GONE);
    }
    private LinearLayout banner(Button action,Runnable hide) {
        LinearLayout row=new LinearLayout(host());
        Button close=button("הסתר",false,hide);
        for(Button b:new Button[]{action,close}) {
            // Narrow screens may show both messages, so they stay lower than ordinary buttons.
            b.setTextSize(14); b.setMinHeight(0); b.setMinimumHeight(0); b.setMinWidth(0); b.setMinimumWidth(0);
            b.setPadding(dp(10),0,dp(10),0); b.setSingleLine(); b.setEllipsize(android.text.TextUtils.TruncateAt.END);
        }
        row.addView(action,new LinearLayout.LayoutParams(0,dp(40),1));
        row.addView(close,new LinearLayout.LayoutParams(-2,dp(40)));
        row.setVisibility(View.GONE); screen.addView(row);
        return row;
    }
    private void setFilesHidden(boolean hidden) {
        prefs.edit().putBoolean("hideFiles."+project,hidden).apply();
        updateMissingBanner();
    }
    private void importMissingFiles() {
        String id=project;
        ArrayList<String> names=new ArrayList<>(missingFiles);
        String list=String.join("\n",names.subList(0,Math.min(names.size(),8)))+(names.size()>8?"\n…":"");
        new AlertDialog.Builder(host()).setTitle("קבצים שחסרים לדף")
            .setMessage("הדף יובא לבדו, והוא משתמש גם בקבצים אלה:\n\n"+list+"\n\nבחרו את התיקייה שבה הדף והקבצים נמצאים.")
            .setPositiveButton("בחירת תיקייה",(d,w)->{updating=id;pick(TREE);}).setNegativeButton("ביטול",null).show();
    }
    private void enterFull() {
        full=true; bar.setVisibility(View.GONE); updateMissingBanner(); host().setFull(true);
        Toast.makeText(host(),"ליציאה ממסך מלא: לחצן חזרה",Toast.LENGTH_SHORT).show();
    }
    void leaveFull() {
        if(fullView!=null) hideFull();
        if(!full) return;
        full=false; bar.setVisibility(View.VISIBLE); updateMissingBanner(); host().setFull(false);
    }
    private void setMissingHidden(boolean hidden) {
        prefs.edit().putBoolean("hideLibraries."+project,hidden).apply();
        updateMissingBanner();
    }
    private void chooseLibrary() {
        String[] urls=missing.toArray(new String[0]);
        String[] labels=new String[urls.length];
        for(int i=0;i<urls.length;i++) labels[i]=OfflineLibraries.label(urls[i]);
        new AlertDialog.Builder(host()).setTitle("בחירת ספרייה חסרה").setItems(labels,(d,i)->{
            String url=urls[i];
            LibraryCatalog.Entry near=libraries==null?null:libraries.near(url);
            if(near==null) {pendingLibrary=url; pick(PICK_LIBRARY); return;}
            new AlertDialog.Builder(host()).setTitle("גרסה קרובה כלולה באפליקציה")
                .setMessage(OfflineLibraries.label(url)+"\n\nאפשר להשתמש בגרסה "+near.version+" שכלולה באפליקציה. אם הדף מגדיר בדיקת integrity לקובץ, הדפדפן יקבל רק את הגרסה המדויקת.")
                .setPositiveButton("שימוש בגרסה "+near.version,(a,b)->attachLibrary(url,null))
                .setNeutralButton("בחירת קובץ",(a,b)->{pendingLibrary=url; pick(PICK_LIBRARY);})
                .setNegativeButton("ביטול",null).show();
        }).setNegativeButton("ביטול",null).show();
    }
    private void attachLibrary(String url,Uri source) {
        Activity activity=host();
        OfflineLibraries target=libraries;
        new Thread(()->{
            try {
                if(source==null) target.attachNear(url);
                else try(InputStream in=activity.getContentResolver().openInputStream(source)) {
                    if(in==null) throw new IOException("הקובץ אינו זמין");
                    target.attach(url,in);
                }
                activity.runOnUiThread(()->{if(libraries==target && web!=null) web.reload();});
            } catch(Exception e) {
                activity.runOnUiThread(()->{if(isAdded() && libraries==target) alert("הצירוף נכשל",e.getMessage());});
            }
        },"attach-library").start();
    }
    private void open(String id) {
        clearViewer(); project=id; host().refresh();
        synchronized(messages) { messages.clear(); }
        snapshot=prefs.getString("copy."+id,id); retain(snapshot);
        File root=ProjectFiles.siteRoot(new File(library,snapshot));
        String host=id+".htmlstudio.invalid";
        screen=new LinearLayout(host()); screen.setOrientation(LinearLayout.VERTICAL);
        shell.addView(screen,new LinearLayout.LayoutParams(-1,-1));
        LinearLayout bar=new LinearLayout(host()); this.bar=bar;
        bar.setPadding(dp(8),dp(4),dp(8),dp(4)); bar.setGravity(Gravity.CENTER_VERTICAL);
        screen.addView(bar,new LinearLayout.LayoutParams(-1,dp(56)));
        Button libraryButton=button("ספרייה",false,this::home);
        bar.addView(libraryButton);
        TextView title=label(prefs.getString("name."+id,"פרויקט"),17,INK,true);
        title.setSingleLine(); title.setEllipsize(android.text.TextUtils.TruncateAt.END);
        title.setPadding(dp(8),0,dp(8),0); bar.addView(title,new LinearLayout.LayoutParams(0,-2,1));
        Button menuButton=button("תפריט",false,() -> {});
        bar.addView(menuButton);
        for(Button b:new Button[]{libraryButton,menuButton}) {b.setMinWidth(dp(64)); b.setMinimumWidth(dp(64)); b.setPadding(dp(10),0,dp(10),0);}
        try { libraries=new OfflineLibraries(host(),id); }
        catch(IOException e) {alert("פתיחת הספריות נכשלה",e.getMessage());}
        final OfflineLibraries assets=libraries;
        missingButton=button("ספריות חסרות",false,this::chooseLibrary);
        missingBanner=banner(missingButton,()->setMissingHidden(true));
        filesButton=button("קבצים חסרים",false,this::importMissingFiles);
        filesBanner=banner(filesButton,()->setFilesHidden(true));
        // Only a page that was imported alone can be completed by importing its folder.
        String[] content=root.list();
        final boolean alone=content!=null && content.length==1;
        web=new WebView(host());
        screen.addView(web,new LinearLayout.LayoutParams(-1,0,1));
        WebSettings settings=web.getSettings();
        settings.setJavaScriptEnabled(true); settings.setDomStorageEnabled(true);
        settings.setAllowFileAccess(false); settings.setAllowContentAccess(false);
        settings.setSupportZoom(true); settings.setBuiltInZoomControls(true); settings.setDisplayZoomControls(false);
        settings.setUseWideViewPort(true); settings.setLoadWithOverviewMode(true);
        settings.setBlockNetworkLoads(true);
        settings.setGeolocationEnabled(true);
        downloads=new Downloads(this,web,"https://"+host,SAVE);
        web.setWebViewClient(new WebViewClient(){
            @Override public void onPageStarted(WebView v,String url,android.graphics.Bitmap icon) {
                if(v==web) {
                    missing.clear(); missingFiles.clear(); updateMissingBanner();
                    if(downloads!=null) downloads.reset();
                }
            }
            @Override public void onPageFinished(WebView v,String url) {
                if(v==web && downloads!=null) downloads.install(url);
            }
            @Override public WebResourceResponse shouldInterceptRequest(WebView view,WebResourceRequest r) {
                Uri u=r.getUrl();
                if (!"https".equals(u.getScheme()) || !host.equals(u.getHost()) || u.getPort()!=-1) {
                    if(assets!=null && !r.isForMainFrame() && ("https".equals(u.getScheme()) || "http".equals(u.getScheme()))
                            && ("GET".equals(r.getMethod()) || "HEAD".equals(r.getMethod()))) {
                        String mime=OfflineLibraries.kind(r);
                        try {
                            WebResourceResponse response=assets.open(r,"https://"+host,mime);
                            if(response!=null) return response;
                        } catch(IOException e) {record(e.toString());}
                        if(mime!=null) view.post(()->{
                            if(web==view && missing.size()<200 && missing.add(u.toString())) {
                                missingButton.setText("ספריות חסרות ("+missing.size()+") · בחירת קובץ מקומי");
                                updateMissingBanner();
                            }
                        });
                    }
                    record("בקשה מחוץ לפרויקט: "+u); return ProjectFiles.error(403,"Offline");
                }
                if (!"GET".equals(r.getMethod()) && !"HEAD".equals(r.getMethod())) {
                    record("הפעולה דורשת שרת: "+r.getMethod()+" "+u.getPath()); return ProjectFiles.error(405,"Method Not Allowed");
                }
                try {
                    WebResourceResponse response=ProjectFiles.serve(root,u.getPath(),r.getRequestHeaders().get("Range"),"HEAD".equals(r.getMethod()));
                    if (response.getStatusCode()>=400) record(response.getStatusCode()+" · "+u.getPath());
                    if (response.getStatusCode()==404 && alone && !r.isForMainFrame() && !"/favicon.ico".equals(u.getPath())) view.post(()->{
                        if(web==view && missingFiles.size()<200 && missingFiles.add(u.getPath().substring(1))) {
                            filesButton.setText("קבצים חסרים ("+missingFiles.size()+") · ייבוא התיקייה");
                            updateMissingBanner();
                        }
                    });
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
            @Override public void onGeolocationPermissionsShowPrompt(String origin,GeolocationPermissions.Callback cb) {
                WebView source=web;
                if(!trusted(origin)) {cb.invoke(origin,false,false);return;}
                requests.add(new Access(origin,new String[]{COARSE,FINE},ok->cb.invoke(origin,
                    ok && source==web && trusted(origin) && (granted(COARSE)||granted(FINE)),false)));
                nextRequest();
            }
            @Override public void onGeolocationPermissionsHidePrompt() {cancelRequest("https://"+host);}
            @Override public void onPermissionRequest(PermissionRequest r) {
                String origin=r.getOrigin().toString().replaceFirst("/$","");
                if(!trusted(origin)){r.deny();return;}
                Map<String,String> known=new LinkedHashMap<>();
                for(String resource:r.getResources()) {
                    if(PermissionRequest.RESOURCE_VIDEO_CAPTURE.equals(resource)) known.put(resource,CAMERA);
                    if(PermissionRequest.RESOURCE_AUDIO_CAPTURE.equals(resource)) known.put(resource,MIC);
                }
                if(known.isEmpty()){r.deny();return;}
                WebView source=web;
                requests.add(new Access(r,known.values().toArray(new String[0]),ok->{
                    ArrayList<String> allowed=new ArrayList<>();
                    if(ok && source==web && trusted(origin))
                        for(Map.Entry<String,String> item:known.entrySet()) if(granted(item.getValue())) allowed.add(item.getKey());
                    if(allowed.isEmpty()) r.deny(); else r.grant(allowed.toArray(new String[0]));
                }));
                nextRequest();
            }
            @Override public void onPermissionRequestCanceled(PermissionRequest request) {cancelRequest(request);}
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
                fullView=v; fullCallback=cb; screen.setVisibility(View.GONE); shell.addView(v,new LinearLayout.LayoutParams(-1,-1)); host().setFull(true);
            }
            @Override public void onHideCustomView() { hideFull(); }
        });
        menuButton.setOnClickListener(v -> {
            PopupMenu menu=new PopupMenu(host(),v);
            for (String name:new String[]{"בחירת דף","רענון","מסך מלא","עדכון מקובץ חדש","יומן אבחון"}) menu.getMenu().add(name);
            if(!missing.isEmpty() && prefs.getBoolean("hideLibraries."+id,false))
                menu.getMenu().add("הצג הודעת ספריות");
            if(!missingFiles.isEmpty() && prefs.getBoolean("hideFiles."+id,false))
                menu.getMenu().add("הצג הודעת קבצים חסרים");
            menu.setOnMenuItemClickListener(item -> {
                switch (item.getTitle().toString()) {
                    case "בחירת דף": choosePage(id,ProjectFiles.pages(root)); break;
                    case "רענון": web.reload(); break;
                    case "הצג הודעת ספריות": setMissingHidden(false); break;
                    case "הצג הודעת קבצים חסרים": setFilesHidden(false); break;
                    case "עדכון מקובץ חדש": chooseUpdate(id); break;
                    case "מסך מלא": enterFull(); break;
                    default: synchronized(messages) { alert("יומן אבחון",messages.isEmpty()?"טרם נרשמו הודעות":String.join("\n\n",messages)); }
                }
                return true;
            }); menu.show();
        });
        String page=prefs.getString("page."+id,"index.html");
        String start=new Uri.Builder().scheme("https").authority(host).path("/"+page).build().toString();
        web.loadUrl(resume!=null && resume.startsWith("https://"+host+"/")?resume:start);
        resume=null;
        if(closed) web.onPause();
    }
    @Override public void onDestroyView() { clearViewer(); super.onDestroyView(); }
    private void hideFull() {
        if (fullView==null) return;
        shell.removeView(fullView); fullView=null; screen.setVisibility(View.VISIBLE);
        host().setFull(full);
        fullCallback.onCustomViewHidden(); fullCallback=null;
    }
    boolean back() {
        if (fullView!=null) hideFull();
        else if (full) leaveFull();
        else if (web!=null && web.canGoBack()) web.goBack();
        else if (web!=null) home();
        else return false;
        return true;
    }
}