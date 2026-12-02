using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using System.Windows.Forms;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace FrameCutDesktop
{
    internal sealed class DesktopShare : IDisposable
    {
        [ComImport, Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ShareInterop
        {
            IntPtr GetForWindow(IntPtr window, ref Guid iid);
            void ShowShareUIForWindow(IntPtr window);
        }

        private DataTransferManager manager;
        private IntPtr owner;
        private IStorageItem[] files;
        private string text;

        private static Task<StorageFile> GetFile(string path)
        {
            var completion = new TaskCompletionSource<StorageFile>();
            var operation = StorageFile.GetFileFromPathAsync(path);
            operation.Completed = delegate(Windows.Foundation.IAsyncOperation<StorageFile> result, Windows.Foundation.AsyncStatus status) {
                try { completion.SetResult(result.GetResults()); }
                catch (Exception error) { completion.SetException(error); }
            };
            return completion.Task;
        }

        internal async Task Show(Form form, SavedShot[] selection)
        {
            var items = new List<IStorageItem>();
            foreach (SavedShot image in selection) {
                if (File.Exists(image.Path)) items.Add(await GetFile(image.Path));
            }
            if (items.Count == 0) throw new IOException(Words.Pick("所选截图已被清理。", "The selected screenshots are no longer available."));
            if (form.IsDisposed || !form.Visible) return;
            ShowPackage(form,items.ToArray(),null);
        }

        internal void ShowText(Form form,string value)
        {
            if (!string.IsNullOrWhiteSpace(value)) ShowPackage(form,null,value);
        }

        private void ShowPackage(Form form,IStorageItem[] items,string value)
        {
            var interop = (ShareInterop)WindowsRuntimeMarshal.GetActivationFactory(typeof(DataTransferManager));
            IntPtr handle = form.Handle;
            if (manager == null || owner != handle) {
                Dispose();
                var iid = new Guid("A5CAEE9B-8708-49D1-8D36-67D25A8DA00C");
                IntPtr pointer = interop.GetForWindow(handle, ref iid);
                try { manager = (DataTransferManager)Marshal.GetObjectForIUnknown(pointer); }
                finally { Marshal.Release(pointer); }
                manager.DataRequested += SupplyData;
                owner = handle;
            }
            files = items;
            text = value;
            interop.ShowShareUIForWindow(handle);
        }

        private void SupplyData(DataTransferManager sender, DataRequestedEventArgs args)
        {
            if (files == null && text == null) return;
            args.Request.Data.Properties.Title = Words.Pick("一帧截图", "FrameCut");
            if (text != null) args.Request.Data.SetText(text);
            else args.Request.Data.SetStorageItems(files, true);
            args.Request.Data.RequestedOperation = DataPackageOperation.Copy;
        }

        public void Dispose()
        {
            if (manager != null) manager.DataRequested -= SupplyData;
            manager = null;
            files = null;
            text = null;
            owner = IntPtr.Zero;
        }
    }
}
