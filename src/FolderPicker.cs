using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Shijing {
    // Vista-style file dialog in folder mode. The built-in WinForms tree used
    // in v0.1 has no address bar on .NET Framework.
    internal static class FolderPicker {
        private const uint PickFolders=0x20, ForceFileSystem=0x40, PathMustExist=0x800, DontAddToRecent=0x02000000;
        private const uint FileSystemPath=0x80058000;
        private const int Cancelled=unchecked((int)0x800704C7);

        [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
        private class OpenDialog { }

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem {
            void BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, out IntPtr result);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)]out string name);
        }

        [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialog {
            [PreserveSig] int Show(IntPtr owner);
            void SetFileTypes(uint count, IntPtr types);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr events, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint flags);
            void GetOptions(out uint flags);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)]string name);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)]out string name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)]string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)]string text);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)]string text);
            void GetResult(out IShellItem item);
        }

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,PreserveSig=false)]
        private static extern void SHCreateItemFromParsingName(string path,IntPtr context,ref Guid iid,out IShellItem item);

        private static bool SetStart(IFileDialog dialog,string directory) {
            if(String.IsNullOrEmpty(directory))return false;
            IShellItem item=null;
            try {
                Guid iid=typeof(IShellItem).GUID;
                SHCreateItemFromParsingName(directory,IntPtr.Zero,ref iid,out item);
                dialog.SetFolder(item);
                return true;
            } catch(COMException) {return false;}
              catch(System.IO.IOException) {return false;}
              catch(UnauthorizedAccessException) {return false;}
              finally {if(item!=null)Marshal.ReleaseComObject(item);}
        }

        // The last viewed local directory is also a convenient starting point
        // for browsing adjacent folders. It is never persisted by the viewer.
        internal static string Browse(Window owner,string directory) {
            var dialog=(IFileDialog)new OpenDialog();
            IShellItem result=null;
            try {
                uint flags;
                dialog.GetOptions(out flags);
                dialog.SetOptions(flags|PickFolders|ForceFileSystem|PathMustExist|DontAddToRecent);
                dialog.SetTitle("拾景 · 选择本地图片文件夹");
                dialog.SetOkButtonLabel("选择文件夹");
#if SELFTEST
                if(owner==null){
                    if(!SetStart(dialog,directory))return null;
                    dialog.GetFolder(out result);
                    string testPath;
                    result.GetDisplayName(FileSystemPath,out testPath);
                    return testPath;
                }
#endif
                SetStart(dialog,directory);
                int hr=dialog.Show(new WindowInteropHelper(owner).Handle);
                if(hr==Cancelled)return null;
                Marshal.ThrowExceptionForHR(hr);
                dialog.GetResult(out result);
                string path;
                result.GetDisplayName(FileSystemPath,out path);
                return path;
            } finally {
                if(result!=null)Marshal.ReleaseComObject(result);
                Marshal.ReleaseComObject(dialog);
            }
        }
    }
}
