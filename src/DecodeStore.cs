using System;
using System.IO;
using System.Threading;
using System.Collections.Generic;

namespace Shijing {
    // One operation in flight per queue. Rapid navigation replaces waiting work.
    internal sealed class LatestWork {
        private readonly object gate = new object();
        private Action pending;
        private bool running;
        public void Replace(Action next) {
            lock(gate) {
                pending=next;
                if(running || next==null) return;
                running=true;
                ThreadPool.QueueUserWorkItem(Loop);
            }
        }
        private void Loop(object unused) {
            for(;;) {
                Action run;
                lock(gate) {
                    run=pending;
                    if(run==null) { running=false; return; }
                    pending=null;
                }
                try { run(); }
                catch(Exception e) { System.Diagnostics.Trace.TraceWarning(e.Message); }
            }
        }
    }

    internal sealed class DecodeStore {
        private sealed class Entry {
            public string Key;
            public Picture Picture;
        }
        private readonly Dictionary<string,LinkedListNode<Entry>> map=
            new Dictionary<string,LinkedListNode<Entry>>(StringComparer.OrdinalIgnoreCase);
        private readonly LinkedList<Entry> recent=new LinkedList<Entry>();
        // Preview, prefetch and the main view may all request the same data.
        // Share the in-flight decode without blocking unrelated paths or the UI.
        private readonly Dictionary<string,Lazy<Picture>> loading=
            new Dictionary<string,Lazy<Picture>>(StringComparer.OrdinalIgnoreCase);
        private readonly long budget;
        private long used;
#if SELFTEST
        internal int Rendered,Shared,Hits;
        internal long StoredBytes{get{lock(map)return used;}}
#endif
        public DecodeStore(int megabytes) { budget=(long)megabytes*1024*1024; }
        public Picture Get(string path,int edge,ThumbnailStore previews=null,int issued=0) {
            var f=new FileInfo(path);
            if(!f.Exists)throw new IOException("图片不存在，可能已移动或删除。");
            if(!PhotoCatalog.IsLocalContent(f))throw new IOException("请先将此图片下载到本机。");
            string key=path+"|"+edge+"|"+f.LastWriteTimeUtc.Ticks+"|"+f.Length;
            LinkedListNode<Entry> node;
            Lazy<Picture> work;
            lock(map) {
                if(map.TryGetValue(key,out node)){
                    recent.Remove(node);recent.AddFirst(node);
#if SELFTEST
                    Hits++;
#endif
                    return node.Value.Picture;
                }
                if(!loading.TryGetValue(key,out work)){
                    work=new Lazy<Picture>(()=>previews==null?ImageDecoder.Load(path,edge):previews.Get(f,edge,issued),
                        LazyThreadSafetyMode.ExecutionAndPublication);
                    loading.Add(key,work);
#if SELFTEST
                    Rendered++;
                } else {
                    Shared++;
#endif
                }
            }
            try{
                var pic=work.Value;
                if(pic.Bytes>budget) return pic;
                lock(map) {
                    if(map.TryGetValue(key,out node))return node.Value.Picture;
                    map.Add(key,recent.AddFirst(new Entry{ Key=key, Picture=pic }));
                    used+=pic.Bytes;
                    while((used>budget||recent.Count>2048)&&recent.Count>0) {
                        var old=recent.Last.Value;
                        used-=old.Picture.Bytes;map.Remove(old.Key);recent.RemoveLast();
                    }
                }
                return pic;
            }finally{
                lock(map){
                    Lazy<Picture> item;
                    if(loading.TryGetValue(key,out item)&&item==work)loading.Remove(key);
                }
            }
        }
    }
}
