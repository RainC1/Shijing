using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace Shijing {
    internal sealed class IndexedFolder {
        internal readonly string PathName,Id;
        internal readonly bool Recursive,ReadText;
        internal int Total,Images,Texts,Failed,Skipped;
        internal long Updated;
        internal IndexedFolder(string path,bool recursive,bool readText){
            path=(path??"").Trim().Trim('"');
            if(path.Length<3||!Char.IsLetter(path[0])||path[1]!=':'||!IsSeparator(path[2])||
                path.IndexOfAny(new[]{'\r','\n','\0'})>=0)throw new IOException("请填写本机文件夹的完整路径。");
            var full=Path.GetFullPath(path);
            if(full.Length>3)full=full.TrimEnd('\\','/');
            PathName=full;Id=full.ToUpperInvariant();
            Recursive=recursive;ReadText=readText;
        }
        private static bool IsSeparator(char c){return c=='\\'||c=='/';}
        internal bool Includes(string path){
            if(String.IsNullOrEmpty(path)||path.Length<=PathName.Length||!path.StartsWith(PathName,StringComparison.OrdinalIgnoreCase))
                return false;
            int start=PathName.Length;
            if(PathName.Length>3){
                if(!IsSeparator(path[start]))return false;
                start++;
            }
            return Recursive||path.IndexOfAny(new[]{'\\','/'},start)<0;
        }
        internal static bool LocalTree(string path){return PhotoCatalog.LocalTree(path);}
        private static bool AccessError(Exception e){
            return e is IOException||e is UnauthorizedAccessException||e is System.Security.SecurityException||
                   e is ArgumentException||e is NotSupportedException;
        }
        internal List<FoundPhoto> Collect(IndexTask task){
            task.Wait();
            if(!LocalTree(PathName))throw new IOException("文件夹不可用。请检查本机路径、访问权限和文件的离线状态。");
            var list=new List<FoundPhoto>();
            var stack=new Stack<string>();
            stack.Push(PathName);Skipped=0;
            while(stack.Count>0){
                task.Wait();
                string folder=stack.Pop();
                try{
                    foreach(var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos()){
                        task.Wait();
                        try {
                            var flags=entry.Attributes;
                            if(!PhotoCatalog.CanIndex(flags)||(flags&FileAttributes.Hidden)!=0)continue;
                            if((flags&FileAttributes.Directory)!=0){
                                if(Recursive)stack.Push(entry.FullName);
                            }else if(ImageDecoder.Supports(entry.Name)){
                                var file=entry as FileInfo;
                                if(file!=null&&file.Length>0)list.Add(new FoundPhoto(file));
                                else Skipped++;
                            }
                        }catch(Exception e){if(!AccessError(e))throw;Skipped++;}
                        task.Report("收集图片",list.Count,0,false);
                    }
                }catch(Exception e){
                    if(!AccessError(e))throw;
                    if(folder==PathName)throw new IOException("无法读取这个文件夹，请检查路径和权限。",e);
                    Skipped++;
                }
            }
            task.Wait();
            list.Sort((a,b)=>PhotoCatalog.NaturalCompare(a.File,b.File));
            task.Wait();
            return list;
        }
    }

    internal sealed class IndexTask : IDisposable {
        internal readonly CancellationToken Token;
        private readonly ManualResetEventSlim run=new ManualResetEventSlim(true);
        private readonly Action<string,int,int> progress;
        private readonly System.Diagnostics.Stopwatch clock=System.Diagnostics.Stopwatch.StartNew();
        internal int Reused,Encoded,Recognized,Failed,Processed;
        internal bool Paused{get{return !run.IsSet;}}
        internal IndexTask(CancellationToken token,Action<string,int,int> report){
            Token=token;progress=report;
        }
        internal void Pause(bool pause){if(pause)run.Reset();else run.Set();}
        internal void Wait(){
            Token.ThrowIfCancellationRequested();
            if(!run.IsSet)run.Wait(Token);
        }
        internal void Report(string phase,int done,int total,bool force=true){
            if(progress==null||!force&&clock.ElapsedMilliseconds<100)return;
            clock.Restart();progress(phase,done,total);
        }
        public void Dispose(){run.Dispose();}
    }
}
