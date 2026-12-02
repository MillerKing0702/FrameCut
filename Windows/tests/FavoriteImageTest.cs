using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using FrameCutDesktop;

internal static class FavoriteImageTest
{
    private static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);}
    private static string Row(string text){return "2\t"+Convert.ToBase64String(Encoding.UTF8.GetBytes(text));}
    private static T Field<T>(object obj,string key){
        return (T)obj.GetType().GetField(key,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(obj);
    }
    private static void Pump(){Application.DoEvents();Thread.Sleep(6);}
    private static DataObject Data(string format,object value){var d=new DataObject();d.SetData(format,false,value);return d;}

    internal static void Run(){
        string root=Path.Combine(Path.GetTempPath(),"FrameCut-image-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try{Exercise(root);}
        finally{
            foreach(string path in Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories))File.Delete(path);
            foreach(string path in Directory.EnumerateDirectories(root,"*",SearchOption.AllDirectories).OrderByDescending(p=>p.Length))
                Directory.Delete(path,false);
            Directory.Delete(root,false);
        }
    }

    private static void Exercise(string root){
        byte[] bytes;
        using(var image=new Bitmap(120,70))using(var g=Graphics.FromImage(image))using(var png=new MemoryStream()){
            g.Clear(Color.Transparent);g.FillRectangle(Brushes.ForestGreen,10,8,100,54);
            image.Save(png,ImageFormat.Png);bytes=png.ToArray();
        }
        string uri="data:image/png;base64,"+Convert.ToBase64String(bytes);
        string broken="data:image/png;base64,AQI=";
        string text="笔记\n图片另附";
        string listPath=Path.Combine(root,"favorites-v1.txt");
        File.WriteAllLines(listPath,new[]{Row(uri),Row(text),Row(broken)});
        var storage=new ShotStorage(root,root);
        var store=storage.Favorites;
        var items=store.List();
        var favorite=items.First();
        Check(items.Count==3 && favorite.IsImage && File.ReadAllBytes(favorite.Value).SequenceEqual(bytes),
            "legacy data:image favorite recovers original PNG bytes");
        Check(items[1].Kind==FavoriteKind.Text&&items[1].Value==text&&items[2].Value==broken,"migration preserves ordinary and malformed legacy text");
        byte[] migrated=File.ReadAllBytes(listPath);new Favorites(root);
        Check(migrated.SequenceEqual(File.ReadAllBytes(listPath)),"migration is idempotent");
        var literal=new Favorite(FavoriteKind.Text,uri);
        store.Change(new[]{literal},true);
        Check(new Favorites(root).List().Any(f=>f.Same(literal)),"an image URI explicitly written as text survives reopening");
        store.Change(new[]{literal},false);
        var html=Data(DataFormats.Html,"Version:1.0\r\n<!--StartFragment--><a><img src=\""+uri+"\"></a><!--EndFragment-->");
        foreach(var payload in new[]{Data(DataFormats.UnicodeText,uri),html,Data("PNG",new MemoryStream(bytes)),
                    Data("image/png",bytes),Data("FileContents",new MemoryStream(bytes))}){
            Check(FavoriteImages.CanAccept(payload)&&store.ReadDrop(payload).Single().Same(favorite),"image drag flavor resolves to the same real file");
        }
        using(var stream=new MemoryStream(bytes))using(var native=new Bitmap(stream)){
            var result=store.ReadDrop(Data(DataFormats.Bitmap,native)).Single();
            using(var preview=FavoriteImages.Preview(result.Value,new Size(120,70)))
                Check(preview.GetPixel(30,30).ToArgb()==Color.ForestGreen.ToArgb() && preview.GetPixel(0,0).A==0,
                    "clipboard bitmap retains color and transparency");
            using(var bmp=new MemoryStream()){
                native.Save(bmp,ImageFormat.Bmp);
                Check(store.ReadDrop(Data(DataFormats.Dib,bmp.ToArray().Skip(14).ToArray())).Single().IsImage,"DIB paste yields an image");
            }
        }
        var mixed=Data(DataFormats.Html,"<p>笔记</p><img src='"+uri+"'>");mixed.SetText(text);
        Check(store.ReadDrop(mixed).Single().Kind==FavoriteKind.Text,"formatted notes with an inline image stay text");
        bool rejected=false;
        try{store.ReadDrop(Data(DataFormats.UnicodeText,broken));}catch(InvalidDataException){rejected=true;}
        Check(rejected,"damaged new image data reports an error");
        var remote=Data(DataFormats.Html,"<img src='https://example.invalid/sample.png'>");
        remote.SetText("https://example.invalid/sample.png");rejected=false;
        try{store.ReadDrop(remote);}catch(InvalidDataException){rejected=true;}
        Check(rejected,"URL-only browser image produces feedback without downloading");
        string input=Path.Combine(root,"用户 图片,with space.png");File.WriteAllBytes(input,bytes);
        var local=Data(DataFormats.FileDrop,new[]{input});local.SetText(uri);
        Check(store.ReadDrop(local).Single().Value==input,"source path wins over duplicate embedded data");
        var history=Directory.CreateDirectory(Path.Combine(root,"other","History"));
        var original=Path.Combine(history.FullName,"FrameCut_20261201000000000_"+Guid.NewGuid().ToString("N")+".png");File.WriteAllBytes(original,bytes);
        Check(new Favorites(history.Parent.FullName).ReadDrop(Data(DataFormats.UnicodeText,uri)).Single().Value==original,"byte-identical screenshot references its history file");
        using(var owner=new Form()){
            foreach(var f in new[]{favorite,Favorite.FromPath(input),Favorite.FromPath(root),new Favorite(FavoriteKind.File,Path.Combine(root,"example.pdf"))}){
                Check(ShellTargets.For(f,owner).First().Label==Words.Pick("文件资源管理器","File Explorer"),"Explorer is first for "+f.Kind);
            }
        }
        Check(favorite.DragData().GetFileDropList()[0]==favorite.Value,"image drags as an uploadable file");
        using(var shelf=new TransferPanel(storage,SystemIcons.Application,delegate{})){
            shelf.Show();shelf.ShowFavorites();var list=Field<ShelfList>(shelf,"favorites");
            list.Items[0].Selected=true;
            var inspector=Field<FavoritePreview>(shelf,"preview");
            var picture=Field<PictureBox>(inspector,"picture");
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var thumbs=Field<System.Collections.Generic.Dictionary<string,Bitmap>>(list,"previews");
            while(timer.ElapsedMilliseconds<4000 && (picture.Image==null||!thumbs.ContainsKey(favorite.Value)))Pump();
            Check(picture.Visible && picture.Image!=null && thumbs.ContainsKey(favorite.Value) &&
                !Field<TextBox>(inspector,"body").Visible,"selected image renders in the row and inspector, without Base64");
            var targets=Field<FlowLayoutPanel>(shelf,"targets");Check(targets.Controls[0].Text==Words.Pick("文件资源管理器","File Explorer"),"Explorer is first in the visible open-with bar");
        }
    }
}
