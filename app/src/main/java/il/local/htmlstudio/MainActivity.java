package il.local.htmlstudio;

import android.app.*;
import android.content.Intent;
import android.os.Bundle;
import android.view.*;
import android.widget.*;
import java.util.*;

public class MainActivity extends Activity {
    private static final int CONTENT=0x560001;
    private final ArrayList<String> tabs=new ArrayList<>();
    private String active, closed;
    private LinearLayout strip, top;
    private HorizontalScrollView scroll;
    private Button menu;
    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        LinearLayout root=new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL); root.setLayoutDirection(View.LAYOUT_DIRECTION_RTL);
        root.setBackgroundColor(0xff173835); root.setFitsSystemWindows(true);
        LinearLayout bar=new LinearLayout(this); top=bar;
        strip=new LinearLayout(this); scroll=new HorizontalScrollView(this); scroll.addView(strip);
        bar.addView(scroll,new LinearLayout.LayoutParams(0,-2,1));
        bar.addView(action("＋","כרטיסייה חדשה",this::newTab));
        menu=action("⋮","תפריט כרטיסיות",this::menu); bar.addView(menu); root.addView(bar);
        FrameLayout content=new FrameLayout(this); content.setId(CONTENT);
        root.addView(content,new LinearLayout.LayoutParams(-1,0,1)); setContentView(root);
        if(state!=null && state.containsKey("tabs")) {
            tabs.addAll(state.getStringArrayList("tabs"));active=state.getString("active");closed=state.getString("closed");
            refresh();
        } else {
            newTab();
            if(Intent.ACTION_VIEW.equals(getIntent().getAction())) root.post(()->tab(active).openIncoming(getIntent()));
        }
    }
    private Button action(String label,String description,Runnable run) {
        Button b=new Button(this,null,android.R.attr.borderlessButtonStyle);
        b.setText(label);b.setSingleLine();b.setMinWidth(0);b.setMinimumWidth(0);
        b.setContentDescription(description);b.setTextColor(-1);b.setOnClickListener(v->run.run());return b;
    }
    private ProjectTab tab(String id) { return (ProjectTab)getFragmentManager().findFragmentByTag(id); }
    private void newTab() {
        FragmentTransaction tx=getFragmentManager().beginTransaction();
        if(active!=null) tx.hide(tab(active));
        active=UUID.randomUUID().toString();tabs.add(active);
        tx.add(CONTENT,new ProjectTab(),active).commitNow();refresh();
    }
    private void select(String id) {
        if(!id.equals(active)) {
            getFragmentManager().beginTransaction().hide(tab(active)).show(tab(id)).commitNow();
            active=id;
        }
        refresh();
    }
    private void close(String id) {
        int i=tabs.indexOf(id);
        FragmentTransaction tx=getFragmentManager().beginTransaction();
        if(closed!=null) tx.remove(tab(closed));
        closed=id; tabs.remove(i); tx.hide(tab(id));
        if(id.equals(active)) {
            active=tabs.isEmpty()?null:tabs.get(Math.min(i,tabs.size()-1));
            if(active!=null) tx.show(tab(active));
        }
        tx.commitNow(); tab(id).setClosed(true);
        if(active==null) newTab(); else refresh();
    }
    private void menu() {
        PopupMenu m=new PopupMenu(this,menu);
        m.getMenu().add("פתיחה מחדש של כרטיסייה שנסגרה").setEnabled(closed!=null);
        m.setOnMenuItemClickListener(item->{String id=closed;closed=null;tabs.add(id);select(id);tab(id).setClosed(false);return true;});
        m.show();
    }
    void setFull(boolean on) {
        top.setVisibility(on?View.GONE:View.VISIBLE);
        if(android.os.Build.VERSION.SDK_INT>=30) {
            WindowInsetsController bars=getWindow().getInsetsController();
            if(bars==null)return;
            if(on) {
                bars.setSystemBarsBehavior(WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE);
                bars.hide(WindowInsets.Type.systemBars());
            } else bars.show(WindowInsets.Type.systemBars());
        } else getWindow().getDecorView().setSystemUiVisibility(on?View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY
            |View.SYSTEM_UI_FLAG_FULLSCREEN|View.SYSTEM_UI_FLAG_HIDE_NAVIGATION:View.SYSTEM_UI_FLAG_VISIBLE);
    }
    void libraryChanged(String removed) {
        for(String id:tabs) tab(id).libraryChanged(removed);
        if(closed!=null) tab(closed).libraryChanged(removed);
    }
    void refresh() {
        if(strip==null)return;
        strip.removeAllViews();
        for(String id:tabs) {
            ProjectTab t=tab(id);String name=t==null?"ספרייה":t.caption();
            Button b=action(name,name,()->select(id));b.setMaxWidth((int)(150*getResources().getDisplayMetrics().density));
            b.setEllipsize(android.text.TextUtils.TruncateAt.END);
            if(id.equals(active)) b.setBackgroundColor(0xff14655b);
            strip.addView(b); strip.addView(action("×","סגירת "+name,()->close(id)));
            if(id.equals(active)) scroll.post(()->scroll.smoothScrollTo(b.getLeft(),0));
        }
    }
    @Override protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        // The launcher also delivers its intent here when the app is already open.
        if(!Intent.ACTION_VIEW.equals(intent.getAction()))return;
        setIntent(intent);tab(active).leaveFull();
        if(!tab(active).available())newTab();
        tab(active).openIncoming(intent);
    }
    @Override protected void onSaveInstanceState(Bundle state) {
        super.onSaveInstanceState(state);state.putStringArrayList("tabs",new ArrayList<>(tabs));
        state.putString("active",active);state.putString("closed",closed);
    }
    @Override public void onBackPressed() {
        if(!tab(active).back()) {if(tabs.size()>1) close(active); else super.onBackPressed();}
    }
}
