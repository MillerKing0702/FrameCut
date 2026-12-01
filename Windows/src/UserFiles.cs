using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace FrameCutDesktop
{
    internal static class UserFiles
    {
        // UAC's linked token can be identification-only. Derive a standard-user token from
        // our own process instead. This token is used exclusively for personal file I/O.
        private static readonly Lazy<WindowsIdentity> fileIdentity = new Lazy<WindowsIdentity>(CreateIdentity);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool SaferCreateLevel(uint scope, uint level, uint flags, out IntPtr handle, IntPtr reserved);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool SaferComputeTokenFromLevel(IntPtr level, IntPtr original, out IntPtr reduced, uint flags, IntPtr reserved);
        [DllImport("advapi32.dll")] private static extern bool SaferCloseLevel(IntPtr level);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

        [StructLayout(LayoutKind.Sequential)]
        private struct Label { internal IntPtr Sid; internal uint Attributes; }
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool SetTokenInformation(IntPtr token, int kind, ref Label label, int length);

        private static WindowsIdentity CreateIdentity()
        {
            const uint machine = 1, normalUser = 0x20000, open = 1;
            IntPtr level;
            if (!SaferCreateLevel(machine, normalUser, open, out level, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            try {
                IntPtr reduced;
                if (!SaferComputeTokenFromLevel(level, IntPtr.Zero, out reduced, 0, IntPtr.Zero))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                try {
                    var medium = new SecurityIdentifier("S-1-16-8192");
                    byte[] bytes = new byte[medium.BinaryLength];
                    medium.GetBinaryForm(bytes, 0);
                    var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                    try {
                        var label = new Label { Sid = pin.AddrOfPinnedObject(), Attributes = 0x20 };
                        if (!SetTokenInformation(reduced, 25, ref label, Marshal.SizeOf(typeof(Label)) + bytes.Length))
                            throw new Win32Exception(Marshal.GetLastWin32Error());
                    } finally { pin.Free(); }
                    var identity = new WindowsIdentity(reduced);
                    if (new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) {
                        identity.Dispose();
                        throw new UnauthorizedAccessException("Could not restrict access to user files.");
                    }
                    return identity;
                } finally { CloseHandle(reduced); }
            } finally { SaferCloseLevel(level); }
        }

        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        private struct StartupInfo {
            public int size; public string reserved,desktop,title; public uint x,y,cx,cy,cols,rows,fill,flags;
            public short show,reservedSize;public IntPtr reserved2,input,output,error;
        }
        [StructLayout(LayoutKind.Sequential)] private struct ProcessInfo {public IntPtr process,thread;public int pid,tid;}
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        private static extern bool CreateProcessAsUser(IntPtr token,string app,System.Text.StringBuilder command,IntPtr processAcl,
            IntPtr threadAcl,bool inherit,uint flags,IntPtr environment,string directory,ref StartupInfo startup,out ProcessInfo created);

        internal static int StartShelf(int parent)
        {
            return StartUi("--shelf "+parent.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        internal static int StartExport(int? key){return StartUi("--gif-export"+(key.HasValue?" "+key.Value.ToString(System.Globalization.CultureInfo.InvariantCulture):""));}
        internal static int StartOpenWith(int key){return StartUi("--open-favorite "+key.ToString(System.Globalization.CultureInfo.InvariantCulture));}
        private static int StartUi(string args){
            string exe=System.Windows.Forms.Application.ExecutablePath;
            using(var user=WindowsIdentity.GetCurrent()){
                if(!new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator))
                    using(var proc=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe,args){UseShellExecute=false}))return proc.Id;
            }
            // Only our own UI executable can be started here, with a reduced token and no inherited handles.
            var startup=new StartupInfo {size=Marshal.SizeOf(typeof(StartupInfo))};
            ProcessInfo info;
            if(!CreateProcessAsUser(fileIdentity.Value.Token,exe,new System.Text.StringBuilder("\""+exe+"\" "+args),
                IntPtr.Zero,IntPtr.Zero,false,0,IntPtr.Zero,System.IO.Path.GetDirectoryName(exe),ref startup,out info))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            CloseHandle(info.thread);CloseHandle(info.process);return info.pid;
        }

        internal static IDisposable Enter()
        {
            using (var current = WindowsIdentity.GetCurrent()) {
                if (!new WindowsPrincipal(current).IsInRole(WindowsBuiltInRole.Administrator)) return null;
            }
            return fileIdentity.Value.Impersonate();
        }
    }
}
