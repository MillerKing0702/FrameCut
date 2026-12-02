package app.framecut;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.Rect;
import android.os.Build;
import android.os.SystemClock;
import android.view.MotionEvent;
import android.view.View;
import android.view.WindowManager;
import java.nio.ByteBuffer;
import java.util.ArrayDeque;

/** All visible recording chrome is drawn together, outside the source rectangle. */
final class RecordingGuide {
    interface WindowLayout { WindowManager.LayoutParams make(int width,int height,int flags); }
    private static final int LEFT=1, TOP=2, RIGHT=4, BOTTOM=8, MOVE=16, STOP=32;
    private static final int[] PARTS={LEFT,RIGHT,TOP,BOTTOM,MOVE,STOP};
    private static final String[] LABELS_ZH={"调整左边","调整右边","调整上边","调整下边","移动录制范围","停止录制"};
    private static final String[] LABELS_EN={"Resize left","Resize right","Resize top","Resize bottom","Move recording area","Stop recording"};
    private static final int GREEN=0xff20e66f, DARK=0xff0c3c22;
    private final Context context;
    private final WindowManager wm;
    private final Rect screen,work;
    private final WindowLayout make;
    private final Runnable stop;
    private final boolean withNote;
    private final View ink;
    private final View[] targets=new View[PARTS.length];
    private final WindowManager.LayoutParams[] positions=new WindowManager.LayoutParams[PARTS.length];
    private final Paint paint=new Paint();
    private final int stroke,hit;
    private final ArrayDeque<Layout> drawn=new ArrayDeque<>();
    private volatile Layout latest;
    private Layout lastDrawn;
    private int serial;
    private int activePart;
    private boolean closed,inkAdded;
    private int addedTargets;

    private final class Layout {
        final Rect area,move=new Rect(),finish=new Rect();
        final int stamp=++serial;
        final long changed=SystemClock.uptimeMillis();
        Layout(Rect source){
            area=new Rect(source);
            // Prefer a horizontal pair of controls, then stack them beside a tall region.
            int w=dp(105),h=dp(34),gap=stroke+2;
            int x=clamp(area.centerX()-w/2,work.left,work.right-w);
            int y=clamp(area.centerY()-h,work.top,work.bottom-2*h);
            Rect bar=new Rect(x,area.top-gap-h,x+w,area.top-gap);
            if(!work.contains(bar))bar.offsetTo(x,area.bottom+gap);
            if(work.contains(bar)){
                int mid=bar.left+dp(44);
                move.set(bar.left,bar.top,mid,bar.bottom);
                finish.set(mid,bar.top,bar.right,bar.bottom);
                return;
            }
            int side=dp(51);
            Rect column=new Rect(area.right+gap,y,area.right+gap+side,y+2*h);
            if(!work.contains(column))column.offsetTo(area.left-gap-side,y);
            if(work.contains(column)){
                move.set(column.left,y,column.right,y+h);
                finish.set(column.left,y+h,column.right,y+2*h);
                return;
            }
            // Even a narrow exterior margin can expose a move grip. Stop is also on the notification and home screen.
            int mw=Math.min(dp(42),work.width()),mh=dp(14);
            x=clamp(area.centerX()-mw/2,work.left,work.right-mw);
            move.set(x,area.top-gap-mh,x+mw,area.top-gap);
            if(!work.contains(move))move.offsetTo(x,area.bottom+gap);
            if(!work.contains(move)){
                y=clamp(area.centerY()-mw/2,work.top,work.bottom-mw);
                move.set(area.right+gap,y,area.right+gap+mh,y+mw);
                if(!work.contains(move))move.offsetTo(area.left-gap-mh,y);
            }
            if(!work.contains(move))move.setEmpty();
        }
        Rect target(int part){
            if(part==MOVE)return move;
            if(part==STOP)return finish;
            Rect box;
            switch(part){
                case LEFT:box=new Rect(area.left-hit,area.top-hit,area.left,area.bottom+hit);break;
                case RIGHT:box=new Rect(area.right,area.top-hit,area.right+hit,area.bottom+hit);break;
                case TOP:box=new Rect(area.left-hit,area.top-hit,area.right+hit,area.top);break;
                default:box=new Rect(area.left-hit,area.bottom,area.right+hit,area.bottom+hit);
            }
            if(!box.intersect(screen))box.setEmpty();
            return box;
        }
        boolean vertical(){return move.height()>move.width();}
        int markerX(){return vertical()?move.right-4:move.centerX()-8;}
        int markerY(){return vertical()?move.centerY()-8:move.bottom-4;}
        boolean marked(){return Math.max(move.width(),move.height())>=18 && Math.min(move.width(),move.height())>=6;}
        boolean bit(int i){return i<4 ? (i==0||i==3) : ((stamp>>(i-4))&1)!=0;}
        boolean matches(ByteBuffer rgba,int origin,int stride){
            if(!marked())return false;
            int pos=origin+markerY()*stride+markerX()*4+1;
            int step=vertical()?stride:4;
            if(pos<0 || pos+15*step>=rgba.limit())return false;
            int light=rgba.get(pos)&255, dark=rgba.get(pos+step)&255;
            if(light-dark<55)return false;
            int mid=(light+dark)/2;
            for(int i=2;i<16;i++)if(((rgba.get(pos+i*step)&255)>mid)!=bit(i))return false;
            return true;
        }
    }
    RecordingGuide(Context c,WindowManager wm,Rect full,Rect safe,Rect initial,WindowLayout make,Runnable stop,boolean withNote){
        this.context=c;this.wm=wm;this.screen=new Rect(0,0,full.width(),full.height());this.work=new Rect(safe);
        this.make=make;this.stop=stop;this.withNote=withNote;stroke=dp(2);hit=dp(16);latest=new Layout(initial);
        ink=new View(c){@Override protected void onDraw(Canvas canvas){drawGuide(canvas,latest);}};
        ink.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
    }
    private int dp(int n){return Math.max(1,Ui.dp(context,n));}
    private static int clamp(int n,int lo,int hi){return Math.max(lo,Math.min(n,hi));}
    float opacity(){
        if(Build.VERSION.SDK_INT<31)return 1f;
        float maximum=context.getSystemService(android.hardware.input.InputManager.class).getMaximumObscuringOpacityForTouch();
        return withNote?(float)(1-Math.sqrt(1-maximum))*.99f:Math.min(.75f,maximum);
    }
    void show(){
        int flags=WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE|WindowManager.LayoutParams.FLAG_NOT_TOUCH_MODAL;
        try{
            WindowManager.LayoutParams p=make.make(-1,-1,flags|WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE);
            p.alpha=opacity();p.windowAnimations=0;
            wm.addView(ink,p);inkAdded=true;
            for(int i=0;i<PARTS.length;i++){
                int part=PARTS[i];View v=new View(context);targets[i]=v;
                v.setContentDescription(L.pick(LABELS_ZH[i],LABELS_EN[i]));
                if(part==STOP)v.setOnClickListener(t->stop.run());else v.setOnTouchListener(new Drag(part));
                positions[i]=make.make(1,1,flags);positions[i].windowAnimations=0;
                position(i,latest.target(part),true);addedTargets++;
            }
        }catch(RuntimeException e){close();throw e;}
    }
    private void position(int index,Rect box,boolean add){
        View v=targets[index];WindowManager.LayoutParams p=positions[index];
        // Keep the active input window attached until release, even if its side reaches the screen edge.
        if(!add&&box.isEmpty()&&activePart==PARTS[index])return;
        if(box.isEmpty())v.setVisibility(View.INVISIBLE);else v.setVisibility(View.VISIBLE);
        int w=Math.max(1,box.width()),h=Math.max(1,box.height());
        boolean changed=p.x!=box.left||p.y!=box.top||p.width!=w||p.height!=h;
        p.x=box.left;p.y=box.top;p.width=w;p.height=h;
        if(add)wm.addView(v,p);else if(changed)wm.updateViewLayout(v,p);
    }
    private void place(Rect r){
        if(closed||r.equals(latest.area))return;
        Layout next=new Layout(r);latest=next;
        for(int i=0;i<PARTS.length;i++)position(i,next.target(PARTS[i]),false);
        ink.postInvalidateOnAnimation();
    }
    void makeRoom(){
        Rect r=new Rect(latest.area);
        if(!latest.move.isEmpty())return;
        int top=Math.min(r.bottom-1,Math.max(r.top,work.top)+dp(39));
        r.top=top;place(r);
    }
    private final class Drag implements View.OnTouchListener {
        final int part;final Rect initial=new Rect();int id=-1,edges;float x,y;
        Drag(int part){this.part=part;}
        public boolean onTouch(View v,MotionEvent e){
            switch(e.getActionMasked()){
                case MotionEvent.ACTION_DOWN:
                    if(activePart!=0)return false;
                    activePart=part;
                    id=e.getPointerId(0);x=e.getRawX();y=e.getRawY();initial.set(latest.area);edges=part;
                    if(part==LEFT||part==RIGHT){
                        if(Math.min(Math.abs(y-initial.top),Math.abs(y-initial.bottom))<hit)
                            edges|=Math.abs(y-initial.top)<Math.abs(y-initial.bottom)?TOP:BOTTOM;
                    }else if(part==TOP||part==BOTTOM){
                        if(Math.min(Math.abs(x-initial.left),Math.abs(x-initial.right))<hit)
                            edges|=Math.abs(x-initial.left)<Math.abs(x-initial.right)?LEFT:RIGHT;
                    }
                    return true;
                case MotionEvent.ACTION_MOVE:case MotionEvent.ACTION_UP:case MotionEvent.ACTION_POINTER_UP:
                    int i=e.findPointerIndex(id);if(i<0)return true;
                    if(e.getActionMasked()==MotionEvent.ACTION_POINTER_UP&&e.getActionIndex()!=i)return true;
                    int dx=Math.round(e.getRawX(i)-x),dy=Math.round(e.getRawY(i)-y);
                    Rect r=new Rect(initial);
                    if(edges==MOVE)r.offset(clamp(dx,-r.left,screen.right-r.right),clamp(dy,-r.top,screen.bottom-r.bottom));
                    else{
                        if((edges&LEFT)!=0)r.left=clamp(initial.left+dx,0,r.right-1);
                        if((edges&TOP)!=0)r.top=clamp(initial.top+dy,0,r.bottom-1);
                        if((edges&RIGHT)!=0)r.right=clamp(initial.right+dx,r.left+1,screen.right);
                        if((edges&BOTTOM)!=0)r.bottom=clamp(initial.bottom+dy,r.top+1,screen.bottom);
                    }
                    place(r);if(e.getActionMasked()!=MotionEvent.ACTION_MOVE)release();
                    return true;
                case MotionEvent.ACTION_CANCEL:release();return true;
                default:return true;
            }
        }
        private void release(){
            if(id<0)return;
            id=-1;activePart=0;
            if(!closed)for(int k=0;k<PARTS.length;k++)if(PARTS[k]==part)position(k,latest.target(part),false);
        }
    }
    private void ring(Canvas c,Rect r,int width,int color){
        paint.setColor(color);paint.setAntiAlias(false);
        c.drawRect(r.left-width,r.top-width,r.right+width,r.top,paint);
        c.drawRect(r.left-width,r.bottom,r.right+width,r.bottom+width,paint);
        c.drawRect(r.left-width,r.top,r.left,r.bottom,paint);
        c.drawRect(r.right,r.top,r.right+width,r.bottom,paint);
    }
    private void drawGuide(Canvas c,Layout s){
        ring(c,s.area,stroke+1,DARK);ring(c,s.area,stroke,GREEN);
        paint.setColor(DARK);
        if(!s.move.isEmpty()){
            c.drawRoundRect(s.move.left,s.move.top,s.move.right,s.move.bottom,dp(7),dp(7),paint);
            paint.setColor(0xffffffff);int x=s.move.centerX(),y=s.move.centerY();
            if(s.vertical())c.drawRect(x-1,y-dp(9),x+dp(2),y+dp(9),paint);
            else c.drawRect(x-dp(9),y-1,x+dp(9),y+dp(2),paint);
            // These two-tone pixels in the grip identify the layout actually composited into an ImageReader buffer.
            if(s.marked())for(int i=0;i<16;i++){
                paint.setColor(s.bit(i)?GREEN:DARK);
                int px=s.markerX()+(s.vertical()?0:i),py=s.markerY()+(s.vertical()?i:0);
                c.drawRect(px,py,px+(s.vertical()?2:1),py+(s.vertical()?1:2),paint);
            }
        }
        if(!s.finish.isEmpty()){
            paint.setColor(DARK);Rect f=s.finish;c.drawRoundRect(f.left,f.top,f.right,f.bottom,dp(7),dp(7),paint);
            paint.setColor(0xffffffff);paint.setTextSize(dp(13));paint.setTextAlign(Paint.Align.CENTER);paint.setAntiAlias(true);
            c.drawText(L.pick("■ 停止","■ Stop"),f.centerX(),f.centerY()-(paint.descent()+paint.ascent())/2,paint);
        }
        synchronized(drawn){if(lastDrawn!=s){drawn.addFirst(s);if(drawn.size()>48)drawn.removeLast();lastDrawn=s;}}
    }
    boolean requestedDifferentFrom(Rect last){return !latest.area.equals(last);}
    boolean source(ByteBuffer buffer,int stride,Rect out,boolean warmingUp){
        Layout desired=latest;
        synchronized(drawn){
            for(Layout s:drawn)if(s.matches(buffer,buffer.position(),stride)){
                while(drawn.peekLast()!=s)drawn.removeLast();
                out.set(s.area);return true;
            }
            // A newly attached virtual display can supply an empty buffer before its first desktop composition.
            if(warmingUp)return false;
            // The first layout is safe even before the overlay appears. A covered grip or a device that omits
            // overlays needs a settled geometry before we switch crops. Keep encoding the previous clean image meanwhile.
            if(desired.stamp!=1 && (lastDrawn!=desired || SystemClock.uptimeMillis()-desired.changed<220))return false;
        }
        out.set(desired.area);return true;
    }
    void close(){
        if(closed)return;closed=true;
        for(int i=addedTargets-1;i>=0;i--)wm.removeViewImmediate(targets[i]);
        if(inkAdded)wm.removeViewImmediate(ink);
    }
}
