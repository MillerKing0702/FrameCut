using System;
using System.Security.AccessControl;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;
using System.Windows.Forms;

namespace FrameCutDesktop
{
    internal enum StartupMode { Off, Normal, Administrator }

    internal static class Startup
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private static readonly string Sid = WindowsIdentity.GetCurrent().User.Value;
        private static readonly string TaskName = "FrameCut Logon " + Sid;
        internal static readonly string InstalledPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "FrameCut", "FrameCut.exe");

        private static dynamic Connect()
        {
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
            service.Connect();
            return service;
        }

        internal static StartupMode Current()
        {
            dynamic folder = Connect().GetFolder("\\");
            try {
                dynamic task = folder.GetTask(TaskName);
                if ((bool)task.Enabled) return StartupMode.Administrator;
            } catch (COMException e) {
                if (e.ErrorCode != unchecked((int)0x80070002)) throw;
            } catch (FileNotFoundException) { }
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                return key != null && key.GetValue("FrameCut") != null ? StartupMode.Normal : StartupMode.Off;
        }

        internal static void Set(StartupMode requested)
        {
            StartupMode old = Current();
            if (old == requested) return;
            if (requested == StartupMode.Administrator || old == StartupMode.Administrator) {
                string command = requested == StartupMode.Administrator ? "--enable-admin-logon" : "--disable-admin-logon";
                var info = new ProcessStartInfo(Application.ExecutablePath, command + " " + Sid) {
                    UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory
                };
                using (Process setup = Process.Start(info)) {
                    setup.WaitForExit();
                    if (setup.ExitCode != 0) throw new InvalidOperationException(Words.Pick("管理员启动设置未完成。", "Administrator startup setup did not complete."));
                }
            }
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey)) {
                if (requested == StartupMode.Normal)
                    key.SetValue("FrameCut", "\"" + Application.ExecutablePath + "\" --tray");
                else key.DeleteValue("FrameCut", false);
            }
        }

        private static bool TrustedOwner(SecurityIdentifier id)
        {
            return id.IsWellKnown(WellKnownSidType.LocalSystemSid) || id.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid)
                || id.Value == "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";
        }

        private static void CheckProtected(FileSystemInfo entry, FileSystemSecurity security)
        {
            entry.Refresh();
            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0 ||
                !TrustedOwner((SecurityIdentifier)security.GetOwner(typeof(SecurityIdentifier))))
                throw new UnauthorizedAccessException(entry.FullName);
            const FileSystemRights modify = FileSystemRights.Write | FileSystemRights.Delete |
                FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;
            foreach (FileSystemAccessRule rule in security.GetAccessRules(true,true,typeof(SecurityIdentifier))) {
                if (rule.AccessControlType == AccessControlType.Allow && (rule.FileSystemRights & modify) != 0 &&
                    (rule.PropagationFlags & PropagationFlags.InheritOnly) == 0 &&
                    !TrustedOwner((SecurityIdentifier)rule.IdentityReference))
                    throw new UnauthorizedAccessException(entry.FullName);
            }
        }

        private static void VerifyUserStorage()
        {
            // An administrator task must be able to create AND atomically replace settings under normal-user rights.
            // Exercise the actual preference writer without touching the user's existing preferences or history.
            using (UserFiles.Enter()) {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "FrameCut", "setup-" + Guid.NewGuid().ToString("N"));
                try {
                    var check = new ShotStorage(path, path);
                    check.SavePalette(check.Palette);
                    var changed = (int[])check.Palette.Clone();
                    changed[0] = 0x246abc;
                    check.SavePalette(changed);
                    if (new ShotStorage(path, path).Palette[0] != changed[0])
                        throw new IOException("FrameCut could not verify the saved settings.");
                } finally {
                    if (Directory.Exists(path)) {
                        File.Delete(Path.Combine(path,"settings.txt"));
                        Directory.Delete(path,false);
                    }
                }
            }
        }

        private static void InstallApprovedCopy()
        {
            // The scheduled task may only execute this fixed executable under an administrator-owned directory.
            var destination = new DirectoryInfo(Path.GetDirectoryName(InstalledPath));
            CheckProtected(destination.Parent, destination.Parent.GetAccessControl());
            if (!destination.Exists) {
                var acl = new DirectorySecurity();
                var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null);
                acl.SetOwner(admins);
                acl.SetAccessRuleProtection(true,false);
                var inherit = InheritanceFlags.ObjectInherit | InheritanceFlags.ContainerInherit;
                foreach (var id in new[] { admins, new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null) })
                    acl.AddAccessRule(new FileSystemAccessRule(id,FileSystemRights.FullControl,inherit,
                        PropagationFlags.None,AccessControlType.Allow));
                acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid,null),
                    FileSystemRights.ReadAndExecute,inherit,PropagationFlags.None,AccessControlType.Allow));
                destination.Create(acl);
            }
            CheckProtected(destination, destination.GetAccessControl());
            foreach (FileSystemInfo entry in destination.GetFileSystemInfos()) {
                var file = entry as FileInfo;
                if (file == null || !string.Equals(file.FullName,InstalledPath,StringComparison.OrdinalIgnoreCase))
                    throw new IOException(Words.Pick("安装目录中已有其他文件：", "Another file exists in the installation folder: ") + entry.FullName);
                CheckProtected(file,file.GetAccessControl());
            }
            if (string.Equals(Application.ExecutablePath,InstalledPath,StringComparison.OrdinalIgnoreCase)) return;
            string temp = Path.Combine(destination.FullName,Guid.NewGuid().ToString("N")+".tmp");
            try {
                using (var source = File.Open(Application.ExecutablePath,FileMode.Open,FileAccess.Read,FileShare.Read))
                using (var output = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) source.CopyTo(output);
                var staged = new FileInfo(temp);
                var security = staged.GetAccessControl();
                security.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null));
                staged.SetAccessControl(security);
                CheckProtected(staged,staged.GetAccessControl());
                if (File.Exists(InstalledPath)) File.Replace(temp,InstalledPath,null);
                else File.Move(temp,InstalledPath);
            } finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        internal static bool HandleConfiguration(string[] args)
        {
            if (args.Length == 0 || (args[0] != "--enable-admin-logon" && args[0] != "--disable-admin-logon")) return false;
            try {
                using (var identity = WindowsIdentity.GetCurrent()) {
                    if (args.Length != 2 || Sid != args[1] ||
                        !new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
                        throw new UnauthorizedAccessException(Words.Pick("请使用当前管理员账户确认。", "Confirm using the same administrator account."));
                }
                if (args[0] == "--enable-admin-logon") {
                    VerifyUserStorage();
                    InstallApprovedCopy();
                }
                dynamic service = Connect();
                dynamic root = service.GetFolder("\\");
                if (args[0] == "--disable-admin-logon") root.DeleteTask(TaskName, 0);
                else {
                    dynamic task = service.NewTask(0);
                    task.RegistrationInfo.Description = "FrameCut: start in the notification area at sign-in.";
                    task.Principal.UserId = Sid;
                    task.Principal.LogonType = 3; // Interactive token of this user only.
                    task.Principal.RunLevel = 1;
                    task.Settings.ExecutionTimeLimit = "PT0S";
                    task.Settings.DisallowStartIfOnBatteries = false;
                    task.Settings.StopIfGoingOnBatteries = false;
                    task.Settings.RestartInterval = "PT1M";
                    task.Settings.RestartCount = 3;
                    task.Triggers.Create(9).UserId = Sid;
                    dynamic action = task.Actions.Create(0);
                    action.Path = InstalledPath;
                    action.Arguments = "--tray";
                    action.WorkingDirectory = Path.GetDirectoryName(InstalledPath);
                    root.RegisterTaskDefinition(TaskName, task, 6, Sid, null, 3);
                }
            } catch (Exception e) {
                MessageBox.Show(e.Message, "FrameCut");
                Environment.ExitCode = 1;
            }
            return true;
        }
    }
}
