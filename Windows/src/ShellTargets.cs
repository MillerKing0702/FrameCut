using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using ComData = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace FrameCutDesktop
{
    internal sealed class OpenTarget
    {
        internal readonly string Label;
        internal readonly Action Open;
        internal OpenTarget(string label,Action open) {Label=label;Open=open;}
    }

    internal static class ShellTargets
    {
        [ComImport,Guid("973810ae-9599-4b88-9e4d-6ee98c9552da"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IHandlers {
            [PreserveSig] int Next(uint count,[MarshalAs(UnmanagedType.Interface)]out IHandler handler,out uint fetched);
        }
        [ComImport,Guid("F04061AC-1659-4a3f-A954-775AA57FC083"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IHandler {
            void GetName([MarshalAs(UnmanagedType.LPWStr)]out string name);
            void GetUIName([MarshalAs(UnmanagedType.LPWStr)]out string name);
            void GetIconLocation([MarshalAs(UnmanagedType.LPWStr)]out string path,out int index);
            [PreserveSig] int IsRecommended();
            void MakeDefault([MarshalAs(UnmanagedType.LPWStr)]string desc);
            void Invoke(ComData data);
        }
        [ComImport,Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem {
            void BindToHandler(IntPtr context,ref Guid handler,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out ComData data);
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
        private static extern int SHAssocEnumHandlers(string ext,uint filter,out IHandlers handlers);
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,PreserveSig=false)]
        private static extern void SHCreateItemFromParsingName(string path,IntPtr context,ref Guid iid,out IShellItem item);
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        private struct OpenAsInfo {internal string Path,Class; internal uint Flags;}
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
        private static extern int SHOpenWithDialog(IntPtr parent,ref OpenAsInfo info);

        internal static void AskWindows(string path,IntPtr owner){
            var info=new OpenAsInfo{Path=path,Flags=4};
            int hr=SHOpenWithDialog(owner,ref info);
            if(hr<0 && hr!=unchecked((int)0x800704c7))Marshal.ThrowExceptionForHR(hr);
        }
        private static void Invoke(string path,IHandler app)
        {
            var iid=typeof(IShellItem).GUID;
            IShellItem item;
            SHCreateItemFromParsingName(path,IntPtr.Zero,ref iid,out item);
            try {
                var binding=new Guid("B8C0BD9F-ED24-455C-83E6-D5390C4FE8C4");
                var dataId=typeof(ComData).GUID;
                ComData data;
                item.BindToHandler(IntPtr.Zero,ref binding,ref dataId,out data);
                try {app.Invoke(data);} finally {Marshal.ReleaseComObject(data);}
            } finally {Marshal.ReleaseComObject(item);}
        }

        [DllImport("shell32.dll",CharSet=CharSet.Unicode,PreserveSig=false)]
        private static extern void SHParseDisplayName(string name,IntPtr bindContext,out IntPtr item,uint mask,out uint attributes);
        [DllImport("shell32.dll",PreserveSig=false)]
        private static extern void SHOpenFolderAndSelectItems(IntPtr item,uint count,IntPtr children,uint flags);

        private static void Explore(Favorite item) {
            if(item.Kind==FavoriteKind.Folder) {
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),
                    "\""+Path.Combine(item.Value,".")+"\""){UseShellExecute=false});
                return;
            }
            IntPtr pidl;uint attributes;
            SHParseDisplayName(item.Value,IntPtr.Zero,out pidl,0,out attributes);
            try{SHOpenFolderAndSelectItems(pidl,0,IntPtr.Zero,0);}
            finally{Marshal.FreeCoTaskMem(pidl);}
        }

        internal static OpenTarget DefaultTarget(Favorite entry) {
            if(entry.Kind==FavoriteKind.Folder)
                return new OpenTarget(Words.Pick("文件资源管理器","File Explorer"),()=>Explore(entry));
            return new OpenTarget(Words.Pick("默认应用","Default app"),()=>Process.Start(new ProcessStartInfo(entry.Value){UseShellExecute=true}));
        }

        internal static List<OpenTarget> For(Favorite entry,Form owner)
        {
            var result=new List<OpenTarget>();
            string value=entry.Value;
            if(entry.Kind==FavoriteKind.Text) {
                result.Add(new OpenTarget(Words.Pick("复制文本","Copy text"),()=>Clipboard.SetText(value)));
                result.Add(new OpenTarget(Words.Pick("查看全文","View text"),()=>FavoritePreview.Expand(owner,value)));
                return result;
            }
            result.Add(new OpenTarget(Words.Pick("文件资源管理器","File Explorer"),()=>Explore(entry)));
            if(entry.Kind==FavoriteKind.Folder)return result;
            result.Add(DefaultTarget(entry));
            string ext=Path.GetExtension(value);
            IHandlers apps;
            if(!string.IsNullOrEmpty(ext) && SHAssocEnumHandlers(ext,1,out apps)>=0 && apps!=null) {
                try {
                    var distinct=new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
                    IHandler app; uint count;
                    while(apps.Next(1,out app,out count)==0 && count==1) {
                        string name;
                        try {app.GetUIName(out name);} catch(COMException){continue;}
                        if(string.IsNullOrWhiteSpace(name) || !distinct.Add(name))continue;
                        var handler=app;
                        result.Add(new OpenTarget(name,()=>Invoke(value,handler)));
                    }
                } finally {Marshal.ReleaseComObject(apps);}
            }
            result.Add(new OpenTarget(Words.Pick("其他应用…","Other apps…"),delegate {
                AskWindows(value,owner.Handle);
            }));
            return result;
        }
    }
}
