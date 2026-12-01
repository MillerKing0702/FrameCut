package app.framecut;
import java.io.File;
import javax.imageio.*;
import javax.imageio.metadata.IIOMetadataNode;
import javax.imageio.stream.ImageInputStream;
import java.awt.image.BufferedImage;

/** Run on the host JVM with GifFile.java and L.java; verifies dictionary resets and long holds with an independent decoder. */
public final class GifStreamTest {
    public static void main(String[] args)throws Exception{
        int w=361,h=213;int[] px=new int[w*h];File file=File.createTempFile("FrameCut-GIF-",".gif");
        try{
            try(GifFile gif=new GifFile(file,w,h)){
                for(int k=0;k<8;k++){for(int y=0;y<h;y++)for(int x=0;x<w;x++)px[y*w+x]=0xff000000|((x*73856093^y*19349663^k*83492791)&0xffffff);gif.frame(px,100L*k);}
                for(int ms=800;ms<=720000;ms+=100)gif.hold(ms);gif.finish(720000);
            }
            ImageReader reader=ImageIO.getImageReadersByFormatName("GIF").next();
            try(ImageInputStream in=ImageIO.createImageInputStream(file)){
                reader.setInput(in);int count=reader.getNumImages(true),cs=0;
                for(int k=0;k<count;k++){
                    IIOMetadataNode root=(IIOMetadataNode)reader.getImageMetadata(k).getAsTree("javax_imageio_gif_image_1.0");
                    cs+=Integer.parseInt(((IIOMetadataNode)root.getElementsByTagName("GraphicControlExtension").item(0)).getAttribute("delayTime"));
                    BufferedImage raw=reader.read(k);if(k>=8)continue;
                    for(int y=7;y<h;y+=17)for(int x=9;x<w;x+=29){
                        int n=x*73856093^y*19349663^k*83492791;
                        int expected=0xff000000|(((n>>>21)&7)*255/7<<16)|(((n>>>13)&7)*255/7<<8)|(((n>>>6)&3)*255/3);
                        if(raw.getRGB(x,y)!=expected)throw new AssertionError("GIF pixel mismatch");
                    }
                }
                if(cs!=72000)throw new AssertionError("GIF timeline: "+cs);
                System.out.println("PASS 12-minute GIF timeline and LZW pixel round trip");
            }finally{reader.dispose();}
        }finally{file.delete();}
    }
}
