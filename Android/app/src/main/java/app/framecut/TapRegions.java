package app.framecut;
import android.graphics.Bitmap;
import android.graphics.Rect;
import java.util.ArrayList;

/** Find closed rectangular outlines on the frozen bitmap, without reading other apps' accessibility data. */
final class TapRegions {
    private final int[] colors;private final int w,h,step,srcW,srcH;
    TapRegions(Bitmap frame){
        srcW=frame.getWidth();srcH=frame.getHeight();step=Math.max(2,(Math.max(srcW,srcH)+999)/1000);
        w=Math.max(1,srcW/step);h=Math.max(1,srcH/step);Bitmap small=Bitmap.createScaledBitmap(frame,w,h,false);
        colors=new int[w*h];small.getPixels(colors,0,w,0,0,w,h);if(small!=frame)small.recycle();
    }
    private boolean edge(boolean x,int line,int along){
        int a=x?along*w+line:line*w+along,b=a-(x?1:w),u=colors[a],v=colors[b];
        return Math.abs((u&255)-(v&255))+Math.abs(((u>>8)&255)-((v>>8)&255))+Math.abs(((u>>16)&255)-((v>>16)&255))>=54;
    }
    private ArrayList<Integer> lines(boolean x,int at,int along,int direction){
        ArrayList<Integer> result=new ArrayList<>();int max=x?w:h,other=x?h:w;
        for(int n=at;n>0&&n<max&&result.size()<6;n+=direction){
            int a=Math.max(0,along-4),b=Math.min(other-1,along+4),hits=0;
            for(int j=a;j<=b;j++)if(edge(x,n,j))hits++;
            if(hits*4>=(b-a+1)*3){result.add(n);n+=direction;}
        }return result;
    }
    private boolean solid(boolean x,int line,int a,int b){
        int hits=0,total=0;for(int n=a+1;n<b-1;n+=Math.max(1,(b-a)/18)){total++;if(edge(x,line,n))hits++;}
        return total>=3&&hits*4>=total*3;
    }
    Rect find(int px,int py){
        int x=Math.min(w-1,px*w/srcW),y=Math.min(h-1,py*h/srcH);Rect best=null;
        ArrayList<Integer> ls=lines(true,x,y,-1),rs=lines(true,x+1,y,1),ts=lines(false,y,x,-1),bs=lines(false,y+1,x,1);
        for(int l:ls)for(int r:rs)for(int t:ts)for(int b:bs){
            if(r-l<7||b-t<5||best!=null&&(r-l)*(b-t)>=best.width()*best.height())continue;
            if(solid(true,l,t,b)&&solid(true,r,t,b)&&solid(false,t,l,r)&&solid(false,b,l,r))best=new Rect(l,t,r,b);
        }
        if(best!=null)best.set(best.left*srcW/w,best.top*srcH/h,best.right*srcW/w,best.bottom*srcH/h);return best;
    }
}
