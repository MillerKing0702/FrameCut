using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal enum FavoriteKind { File, Folder, Text }

    internal sealed class Favorite
    {
        internal readonly FavoriteKind Kind;
        internal readonly string Value;
        internal Favorite(FavoriteKind kind,string value) { Kind=kind; Value=value; }
        internal bool IsImage { get { return Kind==FavoriteKind.File && FavoriteImages.IsImage(Value); } }
        internal string Name {
            get {
                if (Kind==FavoriteKind.Text) {
                    string snippet=Value.Length>80?Value.Substring(0,80)+"…":Value;
                    return snippet.Replace('\r',' ').Replace('\n',' ').Trim();
                }
                string name=Path.GetFileName(Value.TrimEnd('\\'));
                return name.Length==0 ? Value : name;
            }
        }
        internal int SelectionKey {
            get {
                unchecked {
                    int hash=17+(int)Kind;
                    foreach(char c in Value)hash=hash*31+c;
                    return hash;
                }
            }
        }
        internal bool Same(Favorite other)
        {
            return Kind==other.Kind && string.Equals(Value,other.Value,
                Kind==FavoriteKind.Text ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
        }

        internal static Favorite FromPath(string value)
        {
            string path=Path.GetFullPath(value);
            string root=Path.GetPathRoot(path);
            if(path.Length>root.Length)path=path.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            bool folder=Directory.Exists(path);
            if (!folder && !File.Exists(path)) throw new FileNotFoundException(Words.Pick("找不到原文件","Original item not found"),path);
            return new Favorite(folder ? FavoriteKind.Folder : FavoriteKind.File,path);
        }

        internal DataObject DragData()
        {
            var data=new DataObject();
            if (Kind==FavoriteKind.Text) data.SetText(Value,TextDataFormat.UnicodeText);
            else {
                if (!Directory.Exists(Value) && !File.Exists(Value)) throw new FileNotFoundException(Words.Pick("原路径已失效","Original path is unavailable"),Value);
                data.SetFileDropList(new StringCollection { Value });
            }
            return data;
        }
    }

    internal sealed class Favorites
    {
        private readonly string root,path;
        internal Favorites(string root) {
            this.root=root; path=Path.Combine(root,"favorites-v1.txt");
            try{UpgradeImageText();}
            catch(IOException){ /* Keep the original rows and retry when the library is writable. */ }
            catch(UnauthorizedAccessException){ /* Read-only libraries remain usable. */ }
        }

        internal Favorite[] ReadDrop(IDataObject data) {
            if(data==null)return new Favorite[0];
            using(UserFiles.Enter()){
                if(data.GetDataPresent(DataFormats.FileDrop,false)){
                    var files=data.GetData(DataFormats.FileDrop,false) as string[];
                    if(files!=null && files.Length>0)return files.Select(Favorite.FromPath).ToArray();
                }
                string text=data.GetData(DataFormats.UnicodeText,false) as string ?? data.GetData(DataFormats.Text,false) as string;
                var image=FavoriteImages.ReadImage(data,text,root);
                if(image!=null)return new[]{image};
                return string.IsNullOrWhiteSpace(text)?new Favorite[0]:new[]{new Favorite(FavoriteKind.Text,text)};
            }
        }

        private static string Row(Favorite item) {
            // A space marks a deliberately saved literal data URI. Older readers ignore it when decoding Base64.
            string literal=item.Kind==FavoriteKind.Text && FavoriteImages.IsDataImage(item.Value) ? " " : "";
            return ((int)item.Kind)+"\t"+literal+Convert.ToBase64String(Encoding.UTF8.GetBytes(item.Value));
        }

        private static string ImageText(string row) {
            if(!row.StartsWith("2\t",StringComparison.Ordinal)||row.StartsWith("2\t ",StringComparison.Ordinal))return null;
            try{
                string text=Encoding.UTF8.GetString(Convert.FromBase64String(row.Substring(2)));
                return FavoriteImages.IsDataImage(text)?text:null;
            }catch(FormatException){return null;}
        }

        private void UpgradeImageText() {
            using(UserFiles.Enter()){
                if(!File.Exists(path))return;
                // Most starts only inspect existing rows. Re-read under the same lock as Add and Remove before rewriting.
                using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var reader=new StreamReader(stream,Encoding.UTF8)){
                    string row;
                    do{row=reader.ReadLine();}while(row!=null && ImageText(row)==null);
                    if(row==null)return;
                }
                using(Lock()){
                    string[] rows=File.ReadAllLines(path,Encoding.UTF8);
                    var referenced=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach(string row in rows){
                        if(row.StartsWith("0\t",StringComparison.Ordinal))try{
                            referenced.Add(Encoding.UTF8.GetString(Convert.FromBase64String(row.Substring(2))));
                        }catch(FormatException){}
                    }
                    bool changed=false;
                    for(int i=0;i<rows.Length;i++){
                        string text=ImageText(rows[i]);if(text==null)continue;
                        var image=FavoriteImages.Store(FavoriteImages.DataBytes(text),root);
                        if(image!=null){rows[i]=referenced.Add(image.Value)?Row(image):null;changed=true;}
                    }
                    // Preserve unrelated, unrecognized and malformed rows exactly as they were.
                    if(changed)AtomicText.Write(path,rows.Where(row=>row!=null));
                }
            }
        }

        internal List<Favorite> List()
        {
            using (UserFiles.Enter()) {
                var result=new List<Favorite>();
                if (!File.Exists(path)) return result;
                using (var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using (var r=new StreamReader(f,Encoding.UTF8)) {
                    string line;
                    while ((line=r.ReadLine())!=null) {
                        if (line.Length<3 || line[1]!='\t' || line[0]<'0' || line[0]>'2') continue;
                        try {
                            string value=Encoding.UTF8.GetString(Convert.FromBase64String(line.Substring(2)));
                            result.Add(new Favorite((FavoriteKind)(line[0]-'0'),value));
                        } catch (FormatException) { }
                    }
                }
                return result;
            }
        }

        internal IDisposable Lock()
        {
            Directory.CreateDirectory(root);
            for(int i=0;;i++) {
                try {return new FileStream(Path.Combine(root,"favorites.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
                catch(IOException) {if(i==80)throw; Thread.Sleep(10);}
            }
        }
        internal void Change(IEnumerable<Favorite> items,bool add)
        {
            using (UserFiles.Enter()) using (Lock()) {
                var all=List();
                foreach(var item in items) {
                    all.RemoveAll(old=>old.Same(item));
                    if(add) all.Insert(0,item);
                }
                AtomicText.Write(path,all.Select(Row));
            }
        }
    }

    internal static class AtomicText
    {
        internal static void Write(string path,IEnumerable<string> lines)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                File.WriteAllLines(tmp,lines,new UTF8Encoding(false));
                if(File.Exists(path)) File.Replace(tmp,path,null); else File.Move(tmp,path);
            } finally {if(File.Exists(tmp))File.Delete(tmp);}
        }
    }
}
