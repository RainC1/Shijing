using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace Shijing {
    internal enum SmartMode { Scene, Words, Example }

    // Calls for temporary selections share the serialized search worker. Never
    // create a database or record a query just because a picture was opened.
    internal sealed class SmartSearch {
        internal readonly SearchIndex Index;
        internal SmartSearch(SearchIndex index){Index=index;}
        private sealed class Record {
            internal FoundPhoto Stamp;
            internal string Text;
        }
        private readonly Dictionary<string,Record> memory=new Dictionary<string,Record>(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<Record> fifo=new Queue<Record>();
        private int letters;
        internal int CachedCount{get{return memory.Count;}}
        internal void Clear(){fifo.Clear();memory.Clear();letters=0;}
        private string Read(FoundPhoto photo,LocalOcr ocr,CancellationToken token){
            Record old;
            if(memory.TryGetValue(photo.File,out old)&&old.Stamp.Modified==photo.Modified&&old.Stamp.Bytes==photo.Bytes){
                photo.Width=old.Stamp.Width;photo.Height=old.Stamp.Height;return old.Text;
            }
            string text=ocr.Read(photo,token);
            var record=new Record{Stamp=photo,Text=text};
            memory[photo.File]=record;fifo.Enqueue(record);letters+=text.Length;
            while(fifo.Count>1024||letters>4*1024*1024){
                var first=fifo.Dequeue();letters-=first.Text.Length;
                Record current;
                if(memory.TryGetValue(first.Stamp.File,out current)&&current==first)memory.Remove(first.Stamp.File);
            }
            return text;
        }
        internal static void MatchText(SearchResult result,FoundPhoto photo,TextLookup lookup,string words){
            result.Analyzed++;
            if(String.IsNullOrWhiteSpace(words)){result.NoText++;return;}
            string excerpt;
            double rank;
            if(lookup.Find(words,out excerpt,out rank)){
                photo.Excerpt=excerpt;photo.Distance=rank;result.Ranked.Add(photo);
            }
        }
        // null = opened selection, "" = all indexed folders, otherwise folder ID.
        internal SearchResult Run(ContentSearch content,IList<string> group,string root,SmartMode mode,
                string query,string example,CancellationToken token,Action<string,int,int> report,bool refresh=false){
            token.ThrowIfCancellationRequested();
            if(mode==SmartMode.Example&&String.IsNullOrEmpty(example))throw new IOException("请先选择一张参考图。");
            if(mode!=SmartMode.Example)example=null;
            if(root!=null)return Index.Search(content,root,mode,query,example,token,report);
            using(var cached=new SearchIndex.SelectionCache(Index,mode==SmartMode.Words,refresh)){
                if(mode!=SmartMode.Words)return content.Run(group,query,token,report,example,cached.Image);
                return ReadGroupText(group,query,token,report,cached);
            }
        }
        private SearchResult ReadGroupText(IList<string> group,string query,CancellationToken token,
                Action<string,int,int> report,SearchIndex.SelectionCache cached){
            var lookup=new TextLookup(query);
            LocalOcr ocr=null;
            var result=new SearchResult();
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var clock=Stopwatch.StartNew();
            for(int i=0;i<group.Count;i++){
                token.ThrowIfCancellationRequested();
                if(!seen.Add(group[i]))continue;
                if(report!=null&&(i==0||clock.ElapsedMilliseconds>=100)){
                    clock.Restart();report("正在识别图中文字",i,group.Count);
                }
                var photo=FoundPhoto.Inspect(group[i]);
                if(photo==null){result.Skipped++;continue;}
                string words=cached.Words(photo);
                if(words!=null){
                    if(result.OcrLanguage==null)result.OcrLanguage=cached.Language;
                    result.Reused++;MatchText(result,photo,lookup,words);continue;
                }
                if(ocr==null){ocr=new LocalOcr();result.OcrLanguage=ocr.Language;}
                try{MatchText(result,photo,lookup,Read(photo,ocr,token));}
                catch(OperationCanceledException){throw;}
                catch(Exception){result.Skipped++;}
            }
            token.ThrowIfCancellationRequested();
            ContentSearch.SortResult(result);
            return result;
        }
    }

    internal sealed partial class SearchIndex {
        // Look up *only* the files in the current filter or collection. Reset
        // the statement before any decoding so an indexer can keep writing.
        internal sealed class SelectionCache : IDisposable {
            private PhotoMarks.Storage db;
            private PhotoMarks.Storage.Statement row;
            internal string Language{get;private set;}
            internal SelectionCache(SearchIndex index,bool words,bool refresh){
                if(refresh||!index.Exists)return;
                try{
                    db=index.Open(false);
                    db.Execute("PRAGMA busy_timeout=80");
                    string columns=words?"a.words,a.lang":"a.vector,a.model";
                    string enabled=words?" AND f.ocr=1":"";
                    row=db.SQL("SELECT a.w,a.h,"+columns+" FROM assets a WHERE a.id=?1 AND a.size=?2 AND a.modified=?3 "+
                        "AND (a.bad&"+(words?2:1)+")=0 AND EXISTS (SELECT 1 FROM members m JOIN folders f ON f.id=m.root "+
                        "WHERE m.asset=a.id"+enabled+")");
                }catch(Exception){Dispose();}
            }
            private bool Find(FoundPhoto photo){
                row.Set(photo.File.ToUpperInvariant(),photo.Bytes,photo.Modified);
                if(!row.Next())return false;
                photo.Width=(int)row.Number(0);photo.Height=(int)row.Number(1);
                return true;
            }
            private void Release(){
                if(row!=null)try{row.Reset();}catch(Exception){Dispose();}
            }
            internal float[] Image(FoundPhoto photo){
                if(row==null)return null;
                try{
                    if(!Find(photo)||row.Text(3)!=ModelPack.FeatureTag)return null;
                    var vector=new float[Components];
                    return Unpack(row.Bytes(2,Components*2),vector)?vector:null;
                }catch(Exception){Dispose();return null;}
                finally{Release();}
            }
            internal string Words(FoundPhoto photo){
                if(row==null)return null;
                try{
                    if(!Find(photo))return null;
                    Language=row.Text(3);return row.Text(2);
                }catch(Exception){Dispose();return null;}
                finally{Release();}
            }
            public void Dispose(){
                if(row!=null){row.Dispose();row=null;}
                if(db!=null){db.Dispose();db=null;}
            }
        }
        private static FoundPhoto Current(IndexedFolder folder,string path,Dictionary<string,bool> local){
            if(!folder.Includes(path)||!PhotoCatalog.ValidSavedImage(path))return null;
            var parent=Path.GetDirectoryName(path);
            bool safe;
            if(!local.TryGetValue(parent,out safe))local[parent]=safe=IndexedFolder.LocalTree(parent);
            if(!safe)return null;
            try{
                var info=new FileInfo(path);
                if(!info.Exists||!PhotoCatalog.CanIndex(info.Attributes)||(info.Attributes&FileAttributes.Hidden)!=0||
                    info.Length==0)return null;
                return new FoundPhoto(info);
            }catch(IOException){return null;}
             catch(UnauthorizedAccessException){return null;}
             catch(System.Security.SecurityException){return null;}
        }
        internal SearchResult Search(ContentSearch content,string root,SmartMode mode,string query,string example,
                CancellationToken token,Action<string,int,int> report){
            var result=new SearchResult{IndexedFiles=new List<string>()};
            if(!Exists)return result;
            var words=mode==SmartMode.Words;
            var lookup=words?new TextLookup(query):null;
            if(report!=null)report(words?"正在查找文字":example==null?"正在理解搜索词":"正在分析参考图",0,0);
            var target=words?null:content.Target(query,example,token);
            var vector=new float[Components];
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var local=new Dictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
            var clock=Stopwatch.StartNew();
            if(example!=null)seen.Add(example);
            using(var db=Open(false)){
                var folders=new List<IndexedFolder>();
                using(var list=db.SQL("SELECT path,recursive,ocr FROM folders WHERE (?1='' OR id=?1) ORDER BY ocr DESC,id")){
                    list.Set(root);
                    while(list.Next())folders.Add(new IndexedFolder(list.Text(0),list.Number(1)!=0,list.Number(2)!=0));
                }
                // Bounded reads yield the SQLite lock between pages. OCR-enabled
                // sources come first, so an overlap is counted and ranked once.
                string columns=words?"CASE WHEN f.ocr=1 THEN a.words END,a.lang":"a.vector,a.model";
                using(var row=db.SQL("SELECT m.asset,a.path,a.size,a.modified,a.w,a.h,a.bad,"+columns+
                    " FROM members m JOIN assets a ON m.asset=a.id JOIN folders f ON f.id=m.root "+
                    "WHERE m.root=?1 AND m.asset>?2 ORDER BY m.asset LIMIT 128")){
                    foreach(var folder in folders){
                        string cursor="";
                        int read;
                        do{
                            token.ThrowIfCancellationRequested();
                            read=0;row.Set(folder.Id,cursor);
                            while(row.Next()){
                                token.ThrowIfCancellationRequested();
                                cursor=row.Text(0);read++;
                                string path=row.Text(1);
                                if(!seen.Add(path))continue;
                                if(report!=null&&clock.ElapsedMilliseconds>100){
                                    report("正在检索本地索引",seen.Count,0);clock.Restart();
                                }
                                var photo=Current(folder,path,local);
                                if(photo==null){result.Skipped++;continue;}
                                if(photo.Bytes!=row.Number(2)||photo.Modified!=row.Number(3)){result.PendingCount++;continue;}
                                result.IndexedFiles.Add(path);
                                photo.Width=(int)row.Number(4);photo.Height=(int)row.Number(5);
                                if(words&&!folder.ReadText){result.OcrDisabled++;continue;}
                                if((row.Number(6)&(words?2:1))!=0){result.Skipped++;continue;}
                                if(words){
                                    string text=row.Text(7);
                                    if(text==null){result.PendingCount++;continue;}
                                    if(result.OcrLanguage==null)result.OcrLanguage=row.Text(8);
                                    SmartSearch.MatchText(result,photo,lookup,text);
                                }else{
                                    if(row.Text(8)!=ModelPack.FeatureTag||!Unpack(row.Bytes(7,Components*2),vector)){
                                        result.PendingCount++;continue;
                                    }
                                    photo.Distance=1-ContentSearch.Similarity(target,vector);
                                    result.Ranked.Add(photo);result.Analyzed++;
                                }
                            }
                        }while(read==128);
                    }
                }
            }
            token.ThrowIfCancellationRequested();
            ContentSearch.SortResult(result);
            return result;
        }
    }
}
