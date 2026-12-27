using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Shijing {
    // One active screen owns one observer. The UI polls coalesced events, so
    // copying thousands of files never posts thousands of dispatcher messages.
    internal sealed class AlbumWatch : IDisposable {
        internal sealed class Changes {
            internal readonly HashSet<string> Roots=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            internal readonly HashSet<string> Files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            internal readonly HashSet<string> Polled=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            internal bool Full,Manual;
        }
        internal readonly SavedPlace[] Albums;
        internal readonly bool Covers;
        private readonly object gate=new object();
        private readonly Dictionary<string,FileSystemWatcher> watchers=new Dictionary<string,FileSystemWatcher>();
        private Changes pending=new Changes();
        private bool stopped;
        private long first,last,nextCheck;
        private static long Now{get{return System.Diagnostics.Stopwatch.GetTimestamp()*1000L/System.Diagnostics.Stopwatch.Frequency;}}
        internal const int Limit=32;
        internal AlbumWatch(SavedPlace[] albums,bool covers){
            Albums=albums;Covers=covers;nextCheck=Now+10000;
            Task.Run((Action)Connect);
        }
        private void Connect(){
            foreach(var album in Albums.Take(Limit)){
                lock(gate)if(stopped)return;
                FileSystemWatcher observer=null;
                try{
                    if(!PhotoCatalog.LocalTree(album.Location))continue;
                    string key=album.Id;
                    observer=new FileSystemWatcher(album.Location){
                        IncludeSubdirectories=album.Recursive,
                        NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName|NotifyFilters.LastWrite|NotifyFilters.Size|NotifyFilters.Attributes,
                        InternalBufferSize=32768
                    };
                    FileSystemEventHandler handler=(s,e)=>Notice(key,e.FullPath,album.Recursive&&e.ChangeType!=WatcherChangeTypes.Changed);
                    observer.Created+=handler;observer.Deleted+=handler;observer.Changed+=handler;
                    observer.Renamed+=(s,e)=>{
                        Notice(key,e.OldFullPath,album.Recursive);
                        Notice(key,e.FullPath,album.Recursive);
                    };
                    observer.Error+=(s,e)=>Failed(key);
                    lock(gate){
                        if(stopped)return;
                        observer.EnableRaisingEvents=true;
                        watchers.Add(key,observer);
                        observer=null;
                    }
                }catch(Exception){ /* inaccessible or unsupported volume: poll it */ }
                finally{if(observer!=null)observer.Dispose();}
            }
            // Close the gap between initial enumeration and subscribing. Also
            // discovers changes made while looking at a full-size photo.
            if(!Covers)Request(false);
        }
        private void Failed(string key){
            FileSystemWatcher broken;
            lock(gate){
                if(stopped)return;
                if(watchers.TryGetValue(key,out broken))watchers.Remove(key);
                Queue(key,null,true);
            }
            if(broken!=null)broken.Dispose();
        }
        private void Notice(string key,string file,bool possibleFolder){
            bool image=ImageDecoder.Supports(file);
            if(!image&&!possibleFolder)return;
            // Ignore the viewer's own journals if someone opens its directory.
            if(!image&&Path.GetFileName(file).StartsWith("Shijing.",StringComparison.OrdinalIgnoreCase)&&
                file.IndexOf(".sqlite3",StringComparison.OrdinalIgnoreCase)>=0)return;
            lock(gate)if(!stopped)Queue(key,image?file:null,false);
        }
        private void Queue(string key,string file,bool all){
            if(pending.Roots.Count==0)first=Now;
            last=Now;pending.Roots.Add(key);
            if(file!=null&&pending.Files.Count<2048)pending.Files.Add(file);
            else if(file!=null)all=true;
            pending.Full|=all;
        }
        internal void Request(bool force){
            lock(gate){
                if(stopped)return;
                foreach(var album in Albums)Queue(album.Id,null,force);
                if(force){pending.Manual=true;first=last=0;}
            }
        }
        internal Changes Take(){
            lock(gate){
                if(stopped)return null;
                long now=Now;
                if(now>=nextCheck){
                    nextCheck=now+10000;
                    if(watchers.Count<Albums.Length)
                        foreach(var album in Albums)if(!watchers.ContainsKey(album.Id)){
                            pending.Polled.Add(album.Id);Queue(album.Id,null,false);
                        }
                }
                if(pending.Roots.Count==0||now-last<330&&now-first<1750)return null;
                var copy=pending;pending=new Changes();return copy;
            }
        }
        public void Dispose(){
            FileSystemWatcher[] old;
            lock(gate){
                stopped=true;old=watchers.Values.ToArray();watchers.Clear();
            }
            foreach(var observer in old)observer.Dispose();
        }
    }

    internal sealed class AlbumListing {
        private struct Stamp{
            internal long Length,Time;
        }
        private readonly Dictionary<string,Dictionary<string,Stamp>> polled=new Dictionary<string,Dictionary<string,Stamp>>();
        internal readonly List<string> Files=new List<string>();
        internal readonly Dictionary<string,List<string>> PerRoot=new Dictionary<string,List<string>>();
        internal int Skipped;
        // Revisit only changed albums. Merge by full path to handle nested,
        // overlapping links without hiding equally named files in other folders.
        internal static AlbumListing Read(SavedPlace[] albums,CancellationToken token,AlbumListing previous=null,
            AlbumWatch.Changes changes=null){
            var listing=new AlbumListing();
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for(int i=0;i<albums.Length;i++){
                SavedPlace album=albums[i];
                token.ThrowIfCancellationRequested();
                List<string> items;
                Dictionary<string,Stamp> before=null;
                if(previous!=null)previous.polled.TryGetValue(album.Id,out before);
                if(previous==null||changes==null||changes.Roots.Contains(album.Id)||!previous.PerRoot.TryGetValue(album.Id,out items)){
                    // Polling on volumes without notifications should not
                    // invalidate the entire viewport every ten seconds.
                    Action<FileInfo> inspect=null;
                    if(i>=AlbumWatch.Limit||before!=null||changes!=null&&changes.Polled.Contains(album.Id)){
                        var snapshot=new Dictionary<string,Stamp>(StringComparer.OrdinalIgnoreCase);
                        listing.polled.Add(album.Id,snapshot);
                        inspect=f=>{
                            Stamp old,stamp=new Stamp{Length=f.Length,Time=f.LastWriteTimeUtc.Ticks};
                            snapshot[f.FullName]=stamp;
                            if(changes!=null&&(before==null||!before.TryGetValue(f.FullName,out old)||
                                old.Length!=stamp.Length||old.Time!=stamp.Time))changes.Files.Add(f.FullName);
                        };
                    }
                    try{items=album.Photos(token,inspect);}
                    catch(OperationCanceledException){throw;}
                    catch(Exception){listing.Skipped++;continue;}
                }else if(before!=null)listing.polled.Add(album.Id,before);
                listing.PerRoot[album.Id]=items;
                foreach(string file in items){
                    token.ThrowIfCancellationRequested();
                    if(seen.Add(file))listing.Files.Add(file);
                }
            }
            return listing;
        }
    }
}
