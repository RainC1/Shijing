using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace Shijing {
    internal sealed class FoundPhoto {
        internal readonly string File;
        internal readonly long Bytes,Modified;
        internal int Width,Height;
        internal string Excerpt{get;set;}
        internal int Rank{get;set;}
        internal double Distance;
        internal int Score {get{return Math.Min(99,(int)Math.Round(100*(1-Distance)));}}
        internal FoundPhoto(FileInfo info){
            File=info.FullName;Bytes=info.Length;Modified=info.LastWriteTimeUtc.Ticks;
        }
        internal bool Matches(FileInfo info){
            return PhotoCatalog.IsLocalContent(info)&&Bytes==info.Length&&Modified==info.LastWriteTimeUtc.Ticks;
        }
        internal void Check(){
            if(!Matches(new FileInfo(File)))throw new IOException("文件在查找过程中发生了变化。");
        }
        internal static FoundPhoto Inspect(string file){
            try{
                if(!PhotoCatalog.ValidSavedImage(file))return null;
                var info=new FileInfo(file);
                return PhotoCatalog.IsLocalContent(info)&&info.Length>0?new FoundPhoto(info):null;
            } catch(IOException){return null;}
              catch(UnauthorizedAccessException){return null;}
              catch(System.Security.SecurityException){return null;}
        }
    }

    internal sealed class SearchResult {
        internal readonly List<FoundPhoto> Ranked=new List<FoundPhoto>();
        internal readonly List<List<FoundPhoto>> Exact=new List<List<FoundPhoto>>();
        internal readonly List<List<FoundPhoto>> Versions=new List<List<FoundPhoto>>();
        internal int Skipped,NoPreview;
        internal int PendingCount{get;set;}
        internal int Reused{get;set;}
        internal int OcrDisabled{get;set;}
        internal int NoText{get;set;}
        internal int Analyzed{get;set;}
        internal string OcrLanguage{get;set;}
        internal List<string> IndexedFiles{get;set;}
    }

    // Each viewer owns one worker and one bounded, in-memory feature cache.
    // File digests are never reused. An exact match must pass a byte comparison.
    internal sealed class PhotoSearch {
        private sealed class Cached {
            internal FoundPhoto Stamp;
            internal VisualFeatures Features;
        }
        private const int CacheLimit=8192;
        private readonly Dictionary<string,Cached> cache=new Dictionary<string,Cached>(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<Cached> age=new Queue<Cached>();
        internal int CachedCount {get{return cache.Count;}}
        internal void Clear(){cache.Clear();age.Clear();}

        private VisualFeatures Read(FoundPhoto file){
            Cached item;
            if(cache.TryGetValue(file.File,out item)&&item.Stamp.Bytes==file.Bytes&&item.Stamp.Modified==file.Modified)
                return item.Features;
            var picture=ImageDecoder.Load(file.File,VisualFeatures.PreviewEdge);
            var features=new VisualFeatures(picture);
            file.Check();
            item=new Cached{Stamp=file,Features=features};
            cache[file.File]=item;age.Enqueue(item);
            while(age.Count>CacheLimit){
                var expired=age.Dequeue();
                Cached live;
                if(cache.TryGetValue(expired.Stamp.File,out live)&&expired==live)cache.Remove(expired.Stamp.File);
            }
            return features;
        }

        internal SearchResult Run(IList<string> files,string reference,CancellationToken token,
                                  Action<string,int,int> progress){
            return new Scan(this,token,progress).Run(files,reference);
        }

        private sealed class Scan {
            private readonly PhotoSearch owner;
            private readonly CancellationToken token;
            private readonly Action<string,int,int> progress;
            private readonly Stopwatch elapsed=Stopwatch.StartNew();
            private readonly SearchResult result=new SearchResult();
            private readonly HashSet<FoundPhoto> changed=new HashSet<FoundPhoto>();
            private readonly byte[] firstBuffer=new byte[65536],secondBuffer=new byte[65536];
            internal Scan(PhotoSearch search,CancellationToken cancel,Action<string,int,int> report){
                owner=search;token=cancel;progress=report;
            }
            private void Report(string message,int done,int total){
                token.ThrowIfCancellationRequested();
                if(progress!=null&&(done==0||done==total||elapsed.ElapsedMilliseconds>=95)){
                    elapsed.Restart();progress(message,done,total);
                }
            }
            private VisualFeatures Features(FoundPhoto file){
                try{
                    var features=owner.Read(file);
                    file.Width=features.Width;file.Height=features.Height;
                    return features;
                } catch(IOException){return null;}
                  catch(InvalidDataException){return null;}
                  catch(UnauthorizedAccessException){return null;}
                  catch(InvalidOperationException){return null;}
                  catch(ArgumentException){return null;}
                  catch(NotSupportedException){return null;}
                  catch(System.Runtime.InteropServices.COMException){return null;}
                  catch(System.Security.SecurityException){return null;}
            }
            internal SearchResult Run(IList<string> paths,string reference){
                token.ThrowIfCancellationRequested();
                var files=new List<FoundPhoto>();
                var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if(reference!=null)seen.Add(reference);
                Report("检查本地文件",0,paths.Count);
                for(int i=0;i<paths.Count;i++){
                    if(seen.Add(paths[i])){
                        var file=FoundPhoto.Inspect(paths[i]);
                        if(file!=null)files.Add(file);else result.Skipped++;
                    }
                    Report("检查本地文件",i+1,paths.Count);
                }
                if(reference!=null)FindSimilar(files,reference);
                else{
                    var copies=FindExact(files);
                    FindVersions(files,copies);
                }
                token.ThrowIfCancellationRequested();
                return result;
            }
            private void FindSimilar(List<FoundPhoto> files,string reference){
                var source=FoundPhoto.Inspect(reference);
                var sample=source==null?null:Features(source);
                if(sample==null)throw new IOException("参考图无法读取，请检查文件或换一张图片。");
                Report("比较画面",0,files.Count);
                for(int i=0;i<files.Count;i++){
                    var file=files[i];
                    var features=Features(file);
                    if(features==null)result.Skipped++;
                    else{
                        file.Distance=sample.Distance(features);
                        result.Ranked.Add(file);
                    }
                    Report("比较画面",i+1,files.Count);
                }
                source.Check();
                // Stable ordering for ties, preserving the user's source order.
                var ranked=result.Ranked.OrderBy(f=>f.Distance).ToArray();
                result.Ranked.Clear();result.Ranked.AddRange(ranked);
            }

            private static FileStream OpenFile(FoundPhoto photo){
                photo.Check();
                return new FileStream(photo.File,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan);
            }
            private string Digest(FoundPhoto photo){
                using(var stream=OpenFile(photo))
                using(var sha=SHA256.Create()){
                    for(;;){
                        token.ThrowIfCancellationRequested();
                        int size=stream.Read(firstBuffer,0,firstBuffer.Length);
                        if(size==0)break;
                        sha.TransformBlock(firstBuffer,0,size,firstBuffer,0);
                    }
                    sha.TransformFinalBlock(firstBuffer,0,0);
                    return Convert.ToBase64String(sha.Hash);
                }
            }
            private static int Fill(Stream stream,byte[] buffer){
                int offset=0;
                while(offset<buffer.Length){
                    int n=stream.Read(buffer,offset,buffer.Length-offset);
                    if(n==0)break;
                    offset+=n;
                }
                return offset;
            }
            private bool SameBytes(FoundPhoto a,FoundPhoto b){
                using(var left=OpenFile(a))
                using(var right=OpenFile(b)){
                    long read=0;
                    for(;;){
                        token.ThrowIfCancellationRequested();
                        int n=Fill(left,firstBuffer);
                        if(n!=Fill(right,secondBuffer))return false;
                        if(n==0)return read==a.Bytes;
                        for(int i=0;i<n;i++)if(firstBuffer[i]!=secondBuffer[i])return false;
                        read+=n;
                    }
                }
            }
            private HashSet<FoundPhoto> FindExact(List<FoundPhoto> files){
                var sizes=files.GroupBy(f=>f.Bytes).Where(g=>g.Count()>1).ToList();
                var repeated=new HashSet<FoundPhoto>();
                int total=sizes.Sum(g=>g.Count()),done=0;
                Report("核对文件内容",0,total);
                foreach(var sameSize in sizes){
                    var byDigest=new Dictionary<string,List<FoundPhoto>>();
                    foreach(var photo in sameSize){
                        try{
                            string hash=Digest(photo);
                            List<FoundPhoto> set;
                            if(!byDigest.TryGetValue(hash,out set))byDigest.Add(hash,set=new List<FoundPhoto>());
                            set.Add(photo);
                        }catch(IOException){changed.Add(photo);}
                         catch(UnauthorizedAccessException){changed.Add(photo);}
                         catch(System.Security.SecurityException){changed.Add(photo);}
                        Report("核对文件内容",++done,total);
                    }
                    foreach(var entry in byDigest.Values){
                        if(entry.Count<2)continue;
                        var groups=new List<List<FoundPhoto>>();
                        foreach(var photo in entry){
                            try{
                                var group=groups.Find(g=>SameBytes(g[0],photo));
                                if(group==null)groups.Add(new List<FoundPhoto>{photo});
                                else group.Add(photo);
                            }catch(IOException){changed.Add(photo);}
                             catch(UnauthorizedAccessException){changed.Add(photo);}
                             catch(System.Security.SecurityException){changed.Add(photo);}
                        }
                        foreach(var group in groups.Where(g=>g.Count>1)){
                            result.Exact.Add(group);
                            foreach(var copy in group.Skip(1))repeated.Add(copy);
                        }
                    }
                }
                result.Skipped+=changed.Count;
                return repeated;
            }
            private void FindVersions(List<FoundPhoto> files,HashSet<FoundPhoto> copies){
                var unique=new List<FoundPhoto>();
                var descriptors=new List<VisualFeatures>();
                Report("识别近似版本",0,files.Count);
                for(int i=0;i<files.Count;i++){
                    var file=files[i];
                    if(!copies.Contains(file)&&!changed.Contains(file)){
                        var features=Features(file);
                        if(features==null)result.NoPreview++;
                        else {unique.Add(file);descriptors.Add(features);}
                    }
                    Report("识别近似版本",i+1,files.Count);
                }
                foreach(var group in result.Exact)foreach(var photo in group.Skip(1)){
                    photo.Width=group[0].Width;photo.Height=group[0].Height;
                }
                var byFile=new Dictionary<FoundPhoto,int>();
                for(int i=0;i<unique.Count;i++)byFile.Add(unique[i],i);
                unique=unique.OrderByDescending(f=>(long)f.Width*f.Height).ThenByDescending(f=>f.Bytes).ToList();
                var featuresBySize=unique.Select(f=>descriptors[byFile[f]]).ToArray();
                Report("整理相近图片",0,unique.Count);
                var tree=new VersionIndex(featuresBySize,token);
                foreach(var group in tree.Groups(n=>Report("整理相近图片",n,unique.Count)))
                    result.Versions.Add(group.Select(i=>unique[i]).ToList());
            }
        }
    }
}
