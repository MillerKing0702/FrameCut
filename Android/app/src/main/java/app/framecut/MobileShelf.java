package app.framecut;

import android.content.*;
import android.graphics.*;
import android.graphics.drawable.GradientDrawable;
import android.view.*;
import android.widget.*;
import java.io.File;
import java.util.*;

final class MobileShelf extends LinearLayout {
    interface Actions {void tool(String name);boolean available(String name);void close();void move(float dx,float dy,boolean save);boolean drag(View source,Library.Item item);}
    private final Actions actions;
    private final LinearLayout tabs,body;
    private Library.Item selected;
    private int section;
    private final ArrayList<Library.Item> items=new ArrayList<>();
    private final android.util.LruCache<String,Bitmap> thumbs=new android.util.LruCache<String,Bitmap>(3*1024*1024){
        protected int sizeOf(String key,Bitmap b){return b.getAllocationByteCount();}};
    MobileShelf(Context c,Actions actions){
        super(c);this.actions=actions;setOrientation(VERTICAL);int p=dp(9);setPadding(p,0,p,0);
        GradientDrawable glass=new GradientDrawable(GradientDrawable.Orientation.TL_BR,new int[]{0xf5d2ecdb,0xf6eff7e8,0xf9fafdf8});
        glass.setCornerRadius(dp(22));glass.setStroke(dp(1),0xfff5fff8);setBackground(glass);setElevation(dp(9));setClipToOutline(true);
        handle(L.pick("上方移动中转站","Move shelf with top handle"));
        LinearLayout head=new LinearLayout(c);head.setGravity(Gravity.CENTER_VERTICAL);addView(head);
        ImageView mark=new ImageView(c);mark.setImageResource(R.drawable.ic_floating_capture);head.addView(mark,new LayoutParams(dp(29),dp(29)));
        TextView title=Ui.text(c,L.pick(" 中转站"," Shelf"),19,Ui.GREEN);title.setTypeface(null,android.graphics.Typeface.BOLD);
        head.addView(title,new LayoutParams(0,-2,1));TextView close=chip(head,"×",actions::close,false);close.setContentDescription(L.pick("关闭中转站","Close shelf"));
        tabs=new LinearLayout(c);tabs.setPadding(0,dp(4),0,dp(4));addView(tabs);
        body=Ui.stack(c);body.setPadding(dp(4),dp(4),dp(4),dp(4));body.setBackground(Ui.outlined(c,0xf7ffffff,14,Ui.LINE));addView(body,new LayoutParams(-1,0,1));
        handle(L.pick("下方移动中转站","Move shelf with bottom handle"));show(2);
        setOnDragListener((v,e)->{
            if(e.getLocalState()!=null || !Library.prefs(getContext()).getBoolean("dropActions",true))return false;
            if(e.getAction()==DragEvent.ACTION_DROP){
                ClipData data=e.getClipData();if(data==null)return false;
                for(int k=0;k<data.getItemCount();k++){
                    ClipData.Item item=data.getItemAt(k);
                    try{
                        if(item.getUri()!=null){
                            Library.Item picked=Library.describe(getContext(),item.getUri());
                            if(!item.getUri().getAuthority().equals(getContext().getPackageName()+".images") && !"media".equals(item.getUri().getAuthority()))
                                getContext().getContentResolver().takePersistableUriPermission(item.getUri(),Intent.FLAG_GRANT_READ_URI_PERMISSION);
                            Library.change(getContext(),picked,true);
                        }else if(item.getText()!=null){
                            String text=item.getText().toString();Library.Item image=Library.dataImage(getContext(),text);
                            Library.change(getContext(),image==null?Library.text(text):image,true);
                        }
                    }catch(Exception|OutOfMemoryError ex){Library.toast(getContext(),L.pick("请通过文件选择器或系统分享菜单收藏","Use the file picker or system share to add this item"));}
                }show(0);
            }return true;
        });
    }
    private int dp(int n){return Ui.dp(getContext(),n);}
    private TextView chip(LinearLayout row,String name,Runnable click,boolean on){
        TextView t=Ui.text(getContext(),name,14,on?Ui.WHITE:Ui.GREEN);t.setGravity(Gravity.CENTER);t.setMinHeight(dp(36));
        t.setPadding(dp(8),dp(3),dp(8),dp(3));t.setBackground(Ui.ripple(getContext(),on?Ui.GREEN:0xffe7f1e7,10));
        LayoutParams lp=new LayoutParams(-2,-2);lp.setMargins(dp(2),dp(1),dp(2),dp(1));row.addView(t,lp);
        t.setOnClickListener(v->click.run());
        if(name.equals(L.pick("所在位置","Location"))||name.equals(L.pick("打开","Open"))||name.equals(L.pick("发送","Send"))||name.equals(L.pick("复制","Copy")))
            t.setOnDragListener((v,e)->{if(e.getLocalState()==null||e.getLocalState()!=selected)return false;
                if(e.getAction()==DragEvent.ACTION_DROP)click.run();return true;});
        return t;
    }
    private void handle(String description){
        FrameLayout grip=new FrameLayout(getContext());grip.setContentDescription(description);addView(grip,new LayoutParams(-1,dp(26)));
        View line=new View(getContext());line.setBackground(Ui.round(getContext(),0xff75a590,5));grip.addView(line,new FrameLayout.LayoutParams(dp(54),dp(5),Gravity.CENTER));
        grip.setOnTouchListener(new OnTouchListener(){float lastX,lastY;
            public boolean onTouch(View v,MotionEvent e){switch(e.getActionMasked()){
                case MotionEvent.ACTION_DOWN:lastX=e.getRawX();lastY=e.getRawY();return true;
                case MotionEvent.ACTION_MOVE:actions.move(e.getRawX()-lastX,e.getRawY()-lastY,false);lastX=e.getRawX();lastY=e.getRawY();return true;
                case MotionEvent.ACTION_UP:case MotionEvent.ACTION_CANCEL:actions.move(0,0,true);return true;
                default:return true;}}});
    }
    void refresh(){show(section);}
    void refreshTools(){if(section==2)show(2);}
    private void showTools() {
        ScrollView scroll = new ScrollView(getContext());
        LinearLayout grid = Ui.stack(getContext());
        body.addView(scroll, new LayoutParams(-1, -1));
        scroll.addView(grid);
        String[][] tools = {
            {"snap", L.pick("区域截图", "Capture area")}, {"video", L.pick("区域录屏", "Record video")},
            {"gif", L.pick("制作 GIF", "Record GIF")}, {"write", L.pick("写文字", "Write text")},
            {"repeat", L.pick("原区域重截", "Repeat area")},
            {"add", L.pick("收藏文件", "Add files")}, {"clipboard", L.pick("剪贴板贴图", "Pin clipboard")},
            {"interactive", L.pick("恢复贴图交互", "Restore touch")}, {"hide", L.pick("收起／恢复贴图", "Hide / show pins")},
            {"opacity", L.pick("贴图透明度", "Pin opacity")}, {"through", L.pick("触摸穿透", "Touch through pins")},
            {"unpin", L.pick("移除选中贴图", "Close selected pins")}, {"unpinAll", L.pick("移除全部贴图", "Close all pins")}
        };
        LinearLayout row = null;
        for (String[] item : tools) {
            if (!actions.available(item[0])) continue;
            if (row == null || row.getChildCount() == 2) {
                row = new LinearLayout(getContext());
                grid.addView(row, new LayoutParams(-1, -2));
            }
            TextView button = chip(row, item[1], () -> actions.tool(item[0]), false);
            button.setMinHeight(dp(48));
            LayoutParams lp = (LayoutParams) button.getLayoutParams();
            lp.width = 0;
            lp.weight = 1;
        }
        if (row != null && row.getChildCount() == 1) row.addView(new View(getContext()), new LayoutParams(0, 1, 1));
    }
    private void show(int n){
        section=n;selected=null;body.removeAllViews();tabs.removeAllViews();
        tab(2,L.pick("工具","Tools"));
        tab(0,L.pick("收藏夹","Favorites"));
        tab(1,L.pick("历史","History"));
        if(n==2){showTools();return;}
        items.clear();if(n==0)items.addAll(Library.list(getContext()));else for(File f:Shots.list(getContext()))items.add(Library.history(getContext(),f));
        ListView list=new ListView(getContext());list.setDividerHeight(0);body.addView(list,new LayoutParams(-1,0,1));
        LinearLayout footer=new LinearLayout(getContext());HorizontalScrollView rail=new HorizontalScrollView(getContext());rail.addView(footer);body.addView(rail);
        if(n==0)chip(footer,L.pick("＋ 收藏","＋ Add"),()->actions.tool("add"),false);
        list.setAdapter(new BaseAdapter(){
            public int getCount(){return items.size();}public Object getItem(int p){return items.get(p);}public long getItemId(int p){return p;}
            public View getView(int p,View old,ViewGroup parent){
                Library.Item i=items.get(p);LinearLayout row=(LinearLayout)old;
                if(row==null){row=new LinearLayout(getContext());row.setMinimumHeight(dp(50));row.setGravity(Gravity.CENTER_VERTICAL);row.setPadding(dp(5),dp(4),dp(5),dp(4));
                    FrameLayout tile=new FrameLayout(getContext());row.addView(tile,new LayoutParams(dp(43),dp(40)));
                    ImageView image=new ImageView(getContext());tile.addView(image,new FrameLayout.LayoutParams(-1,-1));
                    TextView badge=Ui.text(getContext(),"",12,Ui.GREEN);badge.setGravity(Gravity.CENTER);badge.setBackground(Ui.round(getContext(),0xffdfeddf,9));tile.addView(badge);
                    LinearLayout labels=Ui.stack(getContext());labels.setPadding(dp(8),0,0,0);row.addView(labels,new LayoutParams(0,-2,1));
                    TextView label=Ui.text(getContext(),"",14,Ui.INK);label.setSingleLine();label.setEllipsize(android.text.TextUtils.TruncateAt.END);labels.addView(label);
                    TextView kind=Ui.text(getContext(),"",11,Ui.MUTED);kind.setSingleLine();labels.addView(kind);}
                row.setBackground(Ui.round(getContext(),i==selected?0xffd9efdc:0xffffffff,9));
                FrameLayout tile=(FrameLayout)row.getChildAt(0);ImageView im=(ImageView)tile.getChildAt(0);im.setScaleType(ImageView.ScaleType.CENTER_CROP);im.setTag(i.value);im.setImageDrawable(null);
                TextView badge=(TextView)tile.getChildAt(1);badge.setVisibility(i.image()?GONE:VISIBLE);badge.setText(i.video()?"▶":i.text()?"Aa":i.folder()?"▱":"▤");
                LinearLayout labels=(LinearLayout)row.getChildAt(1);((TextView)labels.getChildAt(0)).setText(i.label());
                ((TextView)labels.getChildAt(1)).setText(i.text()?L.pick("文本","Text"):i.folder()?L.pick("文件夹","Folder"):i.type);row.setContentDescription(i.label());
                if(i.image()){Bitmap b=thumbs.get(i.value);if(b!=null)im.setImageBitmap(b);else Shots.IMAGE_READS.execute(()->{
                    try{Bitmap pic=Library.preview(getContext(),i,96);thumbs.put(i.value,pic);post(()->{if(isAttachedToWindow()&&i.value.equals(im.getTag()))im.setImageBitmap(pic);});}catch(Exception|OutOfMemoryError ignored){} });}
                return row;
            }
        });
        Runnable controls=()->{footer.removeAllViews();Library.Item i=selected;if(n==0)chip(footer,L.pick("＋ 收藏","＋ Add"),()->actions.tool("add"),false);if(i==null)return;
            if(Library.prefs(getContext()).getBoolean("dropActions",true)){
                if(!i.text())chip(footer,L.pick("所在位置","Location"),()->Library.locate(getContext(),i),false);
                chip(footer,i.text()?L.pick("复制","Copy"):L.pick("打开","Open"),()->Library.open(getContext(),i),false);chip(footer,L.pick("发送","Send"),()->Library.share(getContext(),i),false);
            }
            if(i.text())chip(footer,L.pick("全文","Full text"),()->{
                body.removeAllViews();ScrollView sc=new ScrollView(getContext());TextView full=Ui.text(getContext(),i.value,15,Ui.INK);
                full.setTextIsSelectable(true);sc.addView(full);body.addView(sc,new LayoutParams(-1,0,1));chip(body,L.pick("‹ 返回","‹ Back"),()->show(n),false);
            },false);
            if(i.image())chip(footer,L.pick("贴屏","Pin"),()->CaptureService.pinItem(getContext(),i),false);
            if(n==1)chip(footer,L.pick("收藏","Favorite"),()->{Library.change(getContext(),i,true);show(0);},false);
            else chip(footer,L.pick("移除收藏","Remove"),()->{Library.change(getContext(),i,false);show(0);},false);
        };
        if(items.isEmpty()){TextView empty=Ui.text(getContext(),n==0?L.pick("还没有收藏 · 可从文件选择器或系统分享菜单添加","No favorites yet. Use the file picker or system share menu."):L.pick("还没有截图","No captures yet"),13,Ui.MUTED);
            body.addView(empty,0,new LayoutParams(-1,-2));}
        list.setOnItemClickListener((a,v,p,id)->{selected=items.get(p);((BaseAdapter)list.getAdapter()).notifyDataSetChanged();controls.run();});
        list.setOnItemLongClickListener((a,v,p,id)->{
            selected=items.get(p);controls.run();
            if(!Library.prefs(getContext()).getBoolean("dropActions",true)||!actions.drag(v,selected))
                Library.toast(getContext(),L.pick("请点下方的打开或发送","Use Open or Send below"));return true;
        });
    }

    private void tab(int index, String name) {
        TextView button = chip(tabs, name, () -> show(index), section == index);
        button.setSelected(section == index);
        LayoutParams lp = (LayoutParams) button.getLayoutParams();
        lp.width = 0;
        lp.weight = 1;
    }
}
