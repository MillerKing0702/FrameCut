using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace FrameCutDesktop
{
    // The elevated capture process uses the user's filtered token for history, preferences and exports.
    internal static class UserFiles
    {
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr token, int kind, out IntPtr data, int size, out int used);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

        internal static IDisposable Enter()
        {
            using (var identity = WindowsIdentity.GetCurrent()) {
                if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) return null;
                IntPtr linked;
                int used;
                if (!GetTokenInformation(identity.Token, 19, out linked, IntPtr.Size, out used))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                try { return WindowsIdentity.Impersonate(linked); }
                finally { CloseHandle(linked); }
            }
        }
    }
}
