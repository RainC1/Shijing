using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;

namespace Shijing {
    internal static class PhotoCatalog {
        // Use the Windows logical filename comparison, including embedded numbers.
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int StrCmpLogicalW(string a, string b);
        internal static int NaturalCompare(string a,string b){
            int order=StrCmpLogicalW(a,b);
            return order!=0?order:String.CompareOrdinal(a,b);
        }

        // Skip cloud placeholders whose contents would need to be fetched.
        private const FileAttributes NotLocal = FileAttributes.Offline |
            (FileAttributes)0x00400000 | (FileAttributes)0x00040000;

        internal static bool IsLocalContent(FileInfo file) {
            return file.Exists&&(file.Attributes&NotLocal)==0;
        }
        internal static bool CanIndex(FileAttributes attributes){
            return (attributes&(NotLocal|FileAttributes.ReparsePoint|FileAttributes.System))==0;
        }

        internal static bool LocalTree(string path){
            try{
                if(path.Length<3||path[1]!=':'||path[2]!='\\'||new DriveInfo(path.Substring(0,3)).DriveType==DriveType.Network)
                    return false;
                // Check each component before entering the next one. This also
                // protects a saved directory replaced by a junction later.
                string current=path.Substring(0,3);
                foreach(string part in path.Substring(3).Split('\\')){
                    if(part=="")continue;
                    if(part=="."||part=="..")return false;
                    current=Path.Combine(current,part);
                    var flags=File.GetAttributes(current);
                    // Some user folders sit below a system-marked parent (e.g. LocalAppData).
                    // Only links and non-local content are unsafe to traverse here.
                    if((flags&FileAttributes.Directory)==0||!CanIndex(flags&~FileAttributes.System))return false;
                }
                return Directory.Exists(current);
            }catch(Exception){return false;}
        }
        // Mark paths can outlive a drive mapping. Do not follow UNC paths or
        // interpreted arguments from a portable database copied to a new PC.
        internal static bool ValidSavedImage(string path) {
            try {
                return !String.IsNullOrEmpty(path)&&path.Length>3&&path[1]==':'&&path[2]=='\\'&&
                    String.Equals(Path.GetFullPath(path),path,StringComparison.OrdinalIgnoreCase)&&
                    ImageDecoder.Supports(path)&&new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Network;
            } catch(Exception){return false;}
        }

        private static bool PathError(Exception ex) {
            return ex is IOException || ex is UnauthorizedAccessException ||
                ex is SecurityException || ex is ArgumentException || ex is NotSupportedException;
        }

        private static string Resolve(string input, out bool folder, out string error) {
            folder = false;
            error = null;
            if (String.IsNullOrWhiteSpace(input)) return null;
            try {
                string path = Path.GetFullPath(input.Trim('"'));
                if (path.StartsWith(@"\\", StringComparison.Ordinal) ||
                        new DriveInfo(Path.GetPathRoot(path)).DriveType == DriveType.Network) {
                    error = "请先将文件保存到本地磁盘，再用拾景打开。";
                    return null;
                }
                FileAttributes flags = File.GetAttributes(path);
                folder = (flags & FileAttributes.Directory) != 0;
                if ((flags & NotLocal) != 0) {
                    error = "文件尚未保存在本机，请先将它下载到本地。";
                    return null;
                }
                if (folder || ImageDecoder.Supports(path)) return path;
                error = "暂不支持这种文件格式，请选择其他图片。";
            } catch (Exception ex) {
                if (!PathError(ex)) throw;
                error = "文件或文件夹不存在，或当前用户没有读取权限。";
            }
            return null;
        }

        // No directory walk on the UI thread. A directory's first picture is
        // determined by the background Collect call, after natural sorting.
        internal static string First(string[] inputs) {
            if (inputs == null) return null;
            foreach (string input in inputs) {
                bool folder;
                string error;
                string path = Resolve(input, out folder, out error);
                if (path != null) return folder ? null : path;
            }
            return null;
        }

        internal static List<string> Scan(string directory, CancellationToken token, bool restoring,Action<FileInfo> inspect=null) {
            var files = new List<string>();
            foreach (FileInfo file in new DirectoryInfo(directory).EnumerateFiles()) {
                token.ThrowIfCancellationRequested();
                if(restoring&&!CanIndex(file.Attributes))continue;
                if ((file.Attributes & NotLocal) == 0 && ImageDecoder.Supports(file.Name)){
                    files.Add(file.FullName);
                    if(inspect!=null)inspect(file);
                }
            }
            try {
                files.Sort(delegate(string a, string b) {
                    token.ThrowIfCancellationRequested();
                    return NaturalCompare(a,b);
                });
            } catch (InvalidOperationException) {
                // List.Sort wraps exceptions from the comparison callback.
                token.ThrowIfCancellationRequested();
                throw;
            }
            token.ThrowIfCancellationRequested();
            return files;
        }

        // Only an explicit per-album choice opts into a tree. Never descend
        // into mount points, links, hidden/system folders or cloud placeholders.
        internal static List<string> ScanAlbum(string directory,CancellationToken token,Action<FileInfo> inspect=null){
            var folders=new Stack<string>();
            var found=new List<string>();
            folders.Push(directory);
            while(folders.Count!=0){
                token.ThrowIfCancellationRequested();
                string path=folders.Pop();
                try{
                    foreach(var item in new DirectoryInfo(path).EnumerateFileSystemInfos()){
                        token.ThrowIfCancellationRequested();
                        try{
                            var flags=item.Attributes;
                            if(!CanIndex(flags)||(flags&FileAttributes.Hidden)!=0)continue;
                            if((flags&FileAttributes.Directory)!=0)folders.Push(item.FullName);
                            else if(ImageDecoder.Supports(item.Name)){
                                found.Add(item.FullName);
                                if(inspect!=null)inspect((FileInfo)item);
                            }
                        }catch(Exception e){if(!PathError(e))throw;}
                    }
                }catch(Exception e){if(!PathError(e)||path==directory)throw;}
            }
            token.ThrowIfCancellationRequested();
            try{
                found.Sort((a,b)=>{token.ThrowIfCancellationRequested();return NaturalCompare(a,b);});
            }catch(InvalidOperationException){token.ThrowIfCancellationRequested();throw;}
            return found;
        }

        internal static List<string> Collect(string[] inputs, CancellationToken token,bool restoring=false) {
            token.ThrowIfCancellationRequested();
            if (inputs == null || inputs.Length == 0)
                throw new IOException("请选择图片或本地文件夹。");
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string problem = null;
            foreach (string input in inputs) {
                token.ThrowIfCancellationRequested();
                bool folder;
                string error;
                string path = Resolve(input, out folder, out error);
                if (path == null) {
                    if (problem == null) problem = error;
                    continue;
                }
                // A single file opens its siblings. An explicit multi-selection
                // must never expand to unrelated files from the same folder.
                if (!folder && inputs.Length > 1) {
                    if (seen.Add(path)) result.Add(path);
                    continue;
                }
                string directory = folder ? path : Path.GetDirectoryName(path);
                if (!seen.Add(directory.TrimEnd(Path.DirectorySeparatorChar))) continue;
                try {
                    var files = Scan(directory, token, restoring);
                    if (inputs.Length == 1 && files.Count > 0) return files;
                    foreach (string file in files) {
                        token.ThrowIfCancellationRequested();
                        if (seen.Add(file)) result.Add(file);
                    }
                } catch (Exception ex) {
                    if (!PathError(ex)) throw;
                    problem = "无法读取文件夹，请检查位置和访问权限。";
                }
                // A readable file may live in a folder without enumeration rights.
                if (!folder && result.Count == 0) result.Add(path);
            }
            token.ThrowIfCancellationRequested();
            if (result.Count == 0)
                throw new IOException(problem ?? "文件夹中没有可直接查看的本地图片。");
            return result;
        }
    }
}
