package app.framecut;
import java.io.File;
import javax.imageio.*;
import javax.imageio.metadata.IIOMetadataNode;
import javax.imageio.stream.ImageInputStream;
import java.awt.image.BufferedImage;

/** Run on the host JVM with GifFile.java, GifPixels.java and L.java; verifies dictionary resets and long holds with an independent decoder. */
public final class GifStreamTest {
    private static void changes() throws Exception {
        File file=File.createTempFile("FrameCut-motion-", ".gif");
        try {
            int[] px=new int[256*3];
            for(int y=0;y<3;y++)for(int i=0;i<256;i++)px[256*y+i]=0xff000000|i*0x10101;
            try(GifFile gif=new GifFile(file,256,3)){
                gif.frame(px,0);
                px[256]=0xff979797;
                px[511]=0xff808080;
                gif.frame(px,100);
                for(int i=2;i<12;i++){
                    px[256+i]=0xff979797;
                    gif.frame(px,i*100);
                }
                gif.finish(1200);
            }
            ImageReader reader=ImageIO.getImageReadersByFormatName("GIF").next();
            try(ImageInputStream in=ImageIO.createImageInputStream(file)){
                reader.setInput(in);
                if(reader.getNumImages(true)!=12)throw new AssertionError("Motion lost");
                BufferedImage first=reader.read(0), delta=reader.read(1);
                for(int i=0;i<256;i++)if(first.getRGB(i,0)!=(0xff000000|i*65793))throw new AssertionError("Gray shifted");
                if(delta.getRGB(0,0)!=0xff979797 || delta.getRGB(255,0)!=0xff808080 || (delta.getRGB(120,0)>>>24)!=0)
                    throw new AssertionError("Delta transparency or exact color");
                for(int i=2;i<12;i++)if(reader.read(i).getRGB(0,0)!=0xff979797)throw new AssertionError("Small delta");
            }finally{reader.dispose();}
        }finally{file.delete();}
    }

    public static void main(String[] args)throws Exception{
        changes();
        int w=361,h=213;int[] px=new int[w*h];File file=File.createTempFile("FrameCut-GIF-",".gif");
        try{
            try(GifFile gif=new GifFile(file,w,h)){
                for(int k=0;k<8;k++){for(int y=0;y<h;y++)for(int x=0;x<w;x++)px[y*w+x]=0xff000000|((x*73856093^y*19349663^k*83492791)&0xffffff);gif.frame(px,100L*k);}
                for(int ms=800;ms<=720000;ms+=100)gif.hold(ms);gif.finish(720000);
            }
            ImageReader reader=ImageIO.getImageReadersByFormatName("GIF").next();
            try(ImageInputStream in=ImageIO.createImageInputStream(file)){
                reader.setInput(in);int count=reader.getNumImages(true),cs=0;long error=0,samples=0;
                for(int k=0;k<count;k++){
                    IIOMetadataNode root=(IIOMetadataNode)reader.getImageMetadata(k).getAsTree("javax_imageio_gif_image_1.0");
                    cs+=Integer.parseInt(((IIOMetadataNode)root.getElementsByTagName("GraphicControlExtension").item(0)).getAttribute("delayTime"));
                    BufferedImage raw=reader.read(k);if(k>=8)continue;
                    for(int y=7;y<h;y+=17)for(int x=9;x<w;x+=29){
                        int n=x*73856093^y*19349663^k*83492791;
                        int rgb=raw.getRGB(x,y);
                        for(int shift=0;shift<=16;shift+=8){
                            error+=Math.abs(((rgb>>>shift)&255)-((n>>>shift)&255));samples++;
                        }
                    }
                }
                if(samples==0||error>samples*14)throw new AssertionError("Too much RGB error: "+error+"/"+samples);
                if(cs!=72000)throw new AssertionError("GIF timeline: "+cs);
                System.out.println("PASS exact gray ramp, motion, transparent deltas, adaptive color error and 12-minute GIF timeline");
            }finally{reader.dispose();}
        }finally{file.delete();}
    }
}
