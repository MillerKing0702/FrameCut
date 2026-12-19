using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using FrameCutDesktop;
using Shortcut=FrameCutDesktop.Shortcut;

internal static class CaptureShortcutTest
{
    private const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk,byte scan,uint flags,UIntPtr extra);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window,int id);

    private static T Field<T>(object item,string name){return (T)item.GetType().GetField(name,Private).GetValue(item);}
    private static void Key(Keys key){
        keybd_event((byte)key,0,0,UIntPtr.Zero);
        keybd_event((byte)key,0,2,UIntPtr.Zero);
    }
    private static long Until(Func<bool> condition,string label){
        var elapsed=Stopwatch.StartNew();
        while(!condition()&&elapsed.ElapsedMilliseconds<2000){Application.DoEvents();Thread.Sleep(2);}
        if(!condition())throw new InvalidOperationException(label);
        return elapsed.ElapsedMilliseconds;
    }

    internal static void Run(){
        string root=Path.Combine(Path.GetTempPath(),"FrameCut-shortcut-test-"+Guid.NewGuid().ToString("N"));
        var storage=new ShotStorage(root,root);
        var bindings=new ShortcutMap();
        bindings[Command.Capture]=new Shortcut(Keys.F8);
        storage.SaveSettings(bindings,100,root,"zh",false,false,storage.Palette,bubble:false,shelfEnabled:false);
        using(var scene=new Form {Text="FrameCut keyboard test",BackColor=Color.LightBlue,Width=410,Height=250})
        using(var app=new FrameCutApp(storage,true)){
            scene.Show();scene.Activate();
            var hotkey=Field<ShortcutWindow>(app,"hotkey");
            if(!UnhookWindowsHookEx(Field<IntPtr>(hotkey,"hook"))||!Field<bool>(hotkey,"captureRegistered"))
                throw new InvalidOperationException("Capture must use the system hotkey with the hook removed");
            long start=0,cancel=0;
            for(int i=0;i<6;i++){
                Key(Keys.F8);
                start=Math.Max(start,Until(()=>Field<CaptureOverlay>(app,"editor")!=null,"System capture hotkey failed"));
                var overlay=Field<CaptureOverlay>(app,"editor");
                if(i==0){
                    scene.Activate();
                    Until(()=>Native.IsForeground(scene),"Test foreground window did not activate");
                    if(Native.IsForeground(overlay))throw new InvalidOperationException("Focus-loss case was not exercised");
                }
                Key(Keys.Escape);
                cancel=Math.Max(cancel,Until(()=>Field<CaptureOverlay>(app,"editor")==null,"System Esc failed to cancel capture"));
                if(Field<bool>(hotkey,"cancelRegistered"))throw new InvalidOperationException("Esc remained registered after cancel");
            }
            Console.WriteLine("PASS system capture and Esc without a hook, including lost foreground; slowest "+start+"/"+cancel+" ms");

            var view=Field<HomeWindow>(app,"home");
            view.Show();view.Activate();
            LibraryTest.AllButtons(view).Single(b=>b.Text==Words.Pick("截图","Capture")).PerformClick();
            var editor=Field<CaptureOverlay>(app,"editor");
            if(editor==null||!UnregisterHotKey(hotkey.Handle,2))throw new InvalidOperationException("Manual capture or Esc setup failed");
            editor.Activate();
            Until(()=>Native.IsForeground(editor),"Manual capture did not receive focus");
            Key(Keys.Escape);
            Until(()=>Field<CaptureOverlay>(app,"editor")==null,"Window Esc failed without system hotkey or hook");
            Console.WriteLine("PASS Esc cancels a button-started capture through the window when both global routes are absent");

            // Preserve user remaps and keep old Esc free once the capture window closes.
            var remapped=storage.Shortcuts.Copy();
            remapped[Command.CancelCapture]=new Shortcut(Keys.F9);
            hotkey.Apply(remapped);
            Key(Keys.F8);Until(()=>Field<CaptureOverlay>(app,"editor")!=null,"Remapped cancel fixture did not open");
            Key(Keys.F9);Until(()=>Field<CaptureOverlay>(app,"editor")==null,"Remapped system cancel did not close the editor");
            Console.WriteLine("PASS remapped cancel shortcut");
        }
        foreach(string file in Directory.GetFiles(root))File.Delete(file);
        Directory.Delete(root);
    }
}
