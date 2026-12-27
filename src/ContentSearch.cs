using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace Shijing {
    // All expensive operations run on the same coalescing worker as the
    // visual search. A query holds only one WinML session at a time.
    internal sealed class ContentSearch {
        internal readonly ModelPack Pack;
        private sealed class Embedding {
            internal FoundPhoto Photo;
            internal float[] Values;
        }
        private readonly Dictionary<string,Embedding> memory=new Dictionary<string,Embedding>(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<Embedding> fifo=new Queue<Embedding>();
        private const int Limit=16384;
        internal int CachedCount {get{return memory.Count;}}
        internal ContentSearch(ModelPack pack){Pack=pack;}
        internal void Clear(){memory.Clear();fifo.Clear();cues.Clear();}
        private void Store(FoundPhoto photo,float[] values){
            var entry=new Embedding{Photo=photo,Values=values};
            memory[photo.File]=entry;fifo.Enqueue(entry);
            while(fifo.Count>Limit){
                var old=fifo.Dequeue();
                Embedding current;
                if(memory.TryGetValue(old.Photo.File,out current)&&current==old)memory.Remove(old.Photo.File);
            }
        }
        internal static double Similarity(float[] a,float[] b){
            double sum=0;
            for(int i=0;i<a.Length;i++)sum+=a[i]*b[i];
            return sum;
        }
        // A single Chinese character often names a broad visual category.
        // Expand a few common short queries, using the user's exact phrase for
        // everything else. These are text prompts, never labels on the images.
        private static string[] Prompts(string query){
            switch(query){
                case "水":case "水面":return new[]{query,"水景","江河湖海","湖泊河流和大海"};
                case "山":return new[]{query,"山峰","山脉","远山"};
                case "海":return new[]{query,"大海","海洋","海边"};
                case "树":return new[]{query,"树木","大树","树林"};
                case "花":return new[]{query,"花朵","鲜花","盛开的花"};
                case "猫":return new[]{query,"猫咪","一只猫"};
                case "狗":return new[]{query,"小狗","一只狗"};
                case "鸟":return new[]{query,"小鸟","飞鸟"};
                case "车":return new[]{query,"车辆","汽车"};
                case "人":return new[]{query,"人物","人像","人群"};
                default:return new[]{query};
            }
        }
        private static float[] Query(WindowsClip model,ChineseTokenizer tokenizer,string query,CancellationToken token){
            var prompts=Prompts(query.Trim());
            var vector=new float[1024];
            foreach(var phrase in prompts){
                token.ThrowIfCancellationRequested();
                var cue=model.Describe(phrase,tokenizer);
                for(int i=0;i<vector.Length;i++)vector[i]+=cue[i]/prompts.Length;
            }
            // Suppress the common component that matches almost any picture.
            foreach(string generic in new[]{"照片","图片","一张照片"}){
                token.ThrowIfCancellationRequested();
                var prior=model.Describe(generic,tokenizer);
                for(int i=0;i<vector.Length;i++)vector[i]-=prior[i]/6;
            }
            return vector;
        }
        // A small, conservative shortlist with a complete fallback. The score
        // is a ranking signal and must not be presented as a probability.
        internal static IEnumerable<FoundPhoto> Shortlist(SearchResult result,int count=5){
            return Shortlist(result.Ranked,count);
        }
        internal static IEnumerable<FoundPhoto> Shortlist(IEnumerable<FoundPhoto> ordered,int count){
            var first=ordered.FirstOrDefault();
            if(first==null)return Enumerable.Empty<FoundPhoto>();
            double limit=Math.Min(1-.245,first.Distance+.044);
            return ordered.Take(count).TakeWhile(photo=>photo.Distance<=limit);
        }
        // Image-image cosine scores and text-image scores have very different
        // ranges. Stop at a clear gap in the closest visual cluster rather
        // than padding a short list with unrelated photos. All remain inspectable.
        internal static IEnumerable<FoundPhoto> SimilarExamples(IEnumerable<FoundPhoto> ordered,int count){
            double best=0,previous=0;
            int k=0;
            foreach(var photo in ordered){
                if(k>=count)yield break;
                double score=1-photo.Distance;
                if(k==0)best=Math.Min(.96,score);
                if(score<.78||score<best-.11||k>0&&score<.865&&previous-score>.065)yield break;
                previous=score;k++;
                yield return photo;
            }
        }
        private float[] GetImage(FoundPhoto photo,ref WindowsClip encoder,CancellationToken token){
            Embedding old;
            if(memory.TryGetValue(photo.File,out old)&&old.Photo.Modified==photo.Modified&&old.Photo.Bytes==photo.Bytes){
                photo.Width=old.Photo.Width;photo.Height=old.Photo.Height;
                return old.Values;
            }
            if(encoder==null)encoder=new WindowsClip(Pack,true,token);
            token.ThrowIfCancellationRequested();
            var picture=ImageDecoder.Load(photo.File,512);
            photo.Width=picture.Width;photo.Height=picture.Height;
            token.ThrowIfCancellationRequested();
            var values=encoder.Embed(picture);
            photo.Check();
            Store(photo,values);
            return values;
        }
        private readonly Dictionary<string,float[]> cues=new Dictionary<string,float[]>(StringComparer.Ordinal);
        private float[] GetCue(string query,CancellationToken token){
            token.ThrowIfCancellationRequested();
            string key=query.Trim();
            float[] text;
            if(cues.TryGetValue(key,out text))return text;
            using(var vocabulary=Pack.Open(2,token)){
                var tokenizer=new ChineseTokenizer(vocabulary);
                using(var language=new WindowsClip(Pack,false,token))text=Query(language,tokenizer,key,token);
            }
            if(cues.Count>=24)cues.Clear();
            cues[key]=text;
            return text;
        }
        private float[] Target(string query,string reference,ref WindowsClip encoder,CancellationToken token){
            if(reference==null)return GetCue(query,token);
            var source=FoundPhoto.Inspect(reference);
            if(source==null)throw new IOException("参考图无法读取。请选择一张本机图片。");
            return GetImage(source,ref encoder,token);
        }
        internal float[] Target(string query,string reference,CancellationToken token){
            WindowsClip encoder=null;
            try{return Target(query,reference,ref encoder,token);}
            finally{if(encoder!=null)encoder.Dispose();}
        }
        internal static void SortResult(SearchResult result){
            var sorted=result.Ranked.OrderBy(f=>f.Distance).ToArray();
            result.Ranked.Clear();result.Ranked.AddRange(sorted);
        }
        internal SearchResult Run(IList<string> files,string query,CancellationToken token,
                Action<string,int,int> report,string reference=null,Func<FoundPhoto,float[]> indexed=null){
            token.ThrowIfCancellationRequested();
            var result=new SearchResult();
            if(report!=null)report(reference==null?"正在理解搜索词":"正在分析参考图",0,files.Count);
            var watch=Stopwatch.StartNew();
            WindowsClip encoder=null;
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if(reference!=null)seen.Add(reference);
            try{
                var target=Target(query,reference,ref encoder,token);
                token.ThrowIfCancellationRequested();
                if(report!=null)report("正在分析本地图片",0,files.Count);
                for(int n=0;n<files.Count;n++){
                    token.ThrowIfCancellationRequested();
                    if(!seen.Add(files[n]))continue;
                    var photo=FoundPhoto.Inspect(files[n]);
                    if(photo==null){result.Skipped++;continue;}
                    var saved=indexed==null?null:indexed(photo);
                    if(saved!=null){
                        photo.Distance=1-Similarity(target,saved);
                        result.Ranked.Add(photo);result.Analyzed++;result.Reused++;
                        if(report!=null&&watch.ElapsedMilliseconds>100){
                            watch.Restart();report("正在查找本组图片",n+1,files.Count);
                        }
                        continue;
                    }
                    // A bad model should surface one clear error, not be
                    // mistaken for a folder full of unreadable pictures.
                    Embedding previous;
                    if(encoder==null&&(!memory.TryGetValue(photo.File,out previous)||
                       previous.Photo.Modified!=photo.Modified||previous.Photo.Bytes!=photo.Bytes))
                        encoder=new WindowsClip(Pack,true,token);
                    float[] values;
                    try{values=GetImage(photo,ref encoder,token);}
                    catch(InvalidDataException){result.Skipped++;continue;}
                    catch(IOException){result.Skipped++;continue;}
                    catch(UnauthorizedAccessException){result.Skipped++;continue;}
                    photo.Distance=1-Similarity(target,values);
                    result.Ranked.Add(photo);result.Analyzed++;
                    if(report!=null&&watch.ElapsedMilliseconds>100){
                        watch.Restart();report("正在分析本地图片",n+1,files.Count);
                    }
                }
            }finally{if(encoder!=null)encoder.Dispose();}
            token.ThrowIfCancellationRequested();
            if(report!=null)report("正在整理结果",files.Count,files.Count);
            SortResult(result);
            return result;
        }
    }
}
