using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Db=Shijing.PhotoMarks.Storage;

namespace Shijing {
    // This is a rebuildable, opt-in index. The settings, favorites and reading
    // positions are in different files and are never touched by this class.
    internal sealed partial class SearchIndex {
        internal readonly string Database;
        internal SearchIndex(string path){Database=path;}
        internal bool Exists{get{return File.Exists(Database);}}
        private const int Components=1024;
        internal static byte[] Pack(float[] vector){
            if(vector==null||vector.Length!=Components)throw new InvalidDataException("图片特征不完整。");
            var bytes=new byte[Components*2];
            for(int i=0;i<Components;i++){
                int v=(int)Math.Round(Math.Max(-1,Math.Min(1,vector[i]))*32767);
                bytes[2*i]=(byte)v;bytes[2*i+1]=(byte)(v>>8);
            }
            return bytes;
        }
        internal static bool Unpack(byte[] data,float[] dest){
            if(data==null||data.Length!=Components*2||dest.Length!=Components)return false;
            double norm=0;
            for(int n=0;n<Components;n++){
                float component=(short)(data[2*n]|(data[2*n+1]<<8))/32767f;
                dest[n]=component;norm+=component*component;
            }
            if(norm<.98||norm>1.02)return false;
            float scale=(float)(1/Math.Sqrt(norm));
            for(int i=0;i<Components;i++)dest[i]*=scale;
            return true;
        }
        private Db Open(bool write){
            bool first=!Exists;
            if(!write&&first)throw new IOException("还没有加入文件夹。");
            var db=new Db(Database,false);
            try{
                db.Execute("PRAGMA busy_timeout=1800");
                if(write){
                    if(first)db.Execute("PRAGMA auto_vacuum=FULL");
                    db.Execute("PRAGMA secure_delete=ON");
                    db.Command("CREATE TABLE IF NOT EXISTS folders (id TEXT PRIMARY KEY,path TEXT NOT NULL,"+
                        "recursive INTEGER,ocr INTEGER,updated INTEGER,skipped INTEGER)");
                    db.Command("CREATE TABLE IF NOT EXISTS assets (id TEXT PRIMARY KEY,path TEXT NOT NULL,"+
                        "size INTEGER,modified INTEGER,w INTEGER DEFAULT 0,h INTEGER DEFAULT 0,vector BLOB,model TEXT,"+
                        "words TEXT,lang TEXT,bad INTEGER DEFAULT 0)");
                    db.Command("CREATE TABLE IF NOT EXISTS members (root TEXT,asset TEXT,PRIMARY KEY(root,asset))");
                    db.Command("CREATE INDEX IF NOT EXISTS by_file ON members(asset,root)");
                }
                return db;
            }catch{db.Dispose();throw;}
        }
        internal List<IndexedFolder> Folders(){
            var result=new List<IndexedFolder>();
            if(!Exists)return result;
            using(var db=Open(false))
            using(var row=db.SQL("SELECT f.path,f.recursive,f.ocr,f.updated,f.skipped,count(a.id),"+
                "sum(CASE WHEN a.model=?1 AND length(a.vector)=2048 THEN 1 ELSE 0 END),"+
                "sum(CASE WHEN f.ocr=1 AND a.words IS NOT NULL THEN 1 ELSE 0 END),"+
                "sum(CASE WHEN (a.bad&1)!=0 OR (f.ocr=1 AND (a.bad&2)!=0) THEN 1 ELSE 0 END) "+
                "FROM folders f LEFT JOIN members m ON m.root=f.id LEFT JOIN assets a ON a.id=m.asset "+
                "GROUP BY f.id ORDER BY f.id")){
                row.Set(ModelPack.FeatureTag);
                while(row.Next()){
                    var folder=new IndexedFolder(row.Text(0),row.Number(1)!=0,row.Number(2)!=0);
                    folder.Updated=row.Number(3);folder.Skipped=(int)row.Number(4);
                    folder.Total=(int)row.Number(5);folder.Images=(int)row.Number(6);
                    folder.Texts=(int)row.Number(7);folder.Failed=(int)row.Number(8);
                    result.Add(folder);
                }
            }
            return result;
        }
        // A photo may be covered by both a parent and a child folder. Remove
        // its text only once no remaining source has opted into OCR.
        private static void Prune(Db db){
            db.Command("DELETE FROM assets WHERE NOT EXISTS (SELECT 1 FROM members WHERE asset=assets.id)");
            db.Command("UPDATE assets SET words=NULL,lang=NULL,bad=(bad&1) WHERE "+
                "(words IS NOT NULL OR (bad&2)!=0) AND NOT EXISTS "+
                "(SELECT 1 FROM members m JOIN folders f ON m.root=f.id WHERE m.asset=assets.id AND f.ocr=1)");
        }
        internal void Remove(string id){
            if(!Exists)return;
            using(var db=Open(true)){
                db.Command("BEGIN IMMEDIATE");
                db.Command("DELETE FROM members WHERE root=?1",id);
                db.Command("DELETE FROM folders WHERE id=?1",id);
                Prune(db);
                db.Command("COMMIT");
            }
        }
        private sealed class Work {
            internal FoundPhoto Photo;
            internal string Id;
            internal bool Image,Text;
            internal byte[] Values;
            internal string Words;
            internal int Errors;
        }
        private static bool Configured(Db db,IndexedFolder folder){
            using(var row=db.SQL("SELECT 1 FROM folders WHERE id=?1 AND recursive=?2 AND ocr=?3")){
                row.Set(folder.Id,folder.Recursive,folder.ReadText);return row.Next();
            }
        }
        internal bool Configured(IndexedFolder folder){
            if(!Exists)return false;
            using(var db=Open(false))return Configured(db,folder);
        }
        // A visit to an unchanged album should not rewrite the membership
        // table, compact the database, or load the image encoder.
        private bool Unchanged(IndexedFolder folder,List<FoundPhoto> files,bool images,string language,IndexTask task){
            if(!Exists||folder.Skipped!=0)return false;
            using(var db=Open(false)){
                using(var check=db.SQL("SELECT updated,skipped,(SELECT count(*) FROM members WHERE root=?1) FROM folders WHERE id=?1 AND recursive=?2 AND ocr=?3")){
                    check.Set(folder.Id,folder.Recursive,folder.ReadText);
                    if(!check.Next()||check.Number(0)==0||check.Number(1)!=0||check.Number(2)!=files.Count)return false;
                }
                var expected=new Dictionary<string,FoundPhoto>(StringComparer.Ordinal);
                foreach(var file in files)expected[file.File]=file;
                using(var check=db.SQL("SELECT a.path,a.size,a.modified,a.model,length(a.vector),a.lang,a.words IS NOT NULL,a.bad "+
                    "FROM members m JOIN assets a ON a.id=m.asset WHERE m.root=?1")){
                    check.Set(folder.Id);
                    while(check.Next()){
                        task.Token.ThrowIfCancellationRequested();
                        string path=check.Text(0);
                        FoundPhoto photo;
                        if(!expected.TryGetValue(path,out photo)||photo.Bytes!=check.Number(1)||photo.Modified!=check.Number(2))return false;
                        if(images&&(check.Number(7)&1)==0&&(check.Text(3)!=ModelPack.FeatureTag||check.Number(4)!=2048))return false;
                        if(language!=null&&(check.Number(7)&2)==0&&(check.Text(5)!=language||check.Number(6)==0))return false;
                        expected.Remove(path);
                    }
                }
                return expected.Count==0;
            }
        }
        private static List<Work> Reconcile(Db db,IndexedFolder folder,List<FoundPhoto> files,
                bool images,string language,IndexTask task,bool existingOnly){
            var pending=new List<Work>();
            task.Report("检查新图与改动",0,files.Count);
            task.Wait();
            db.Command("BEGIN IMMEDIATE");
            if(existingOnly&&!Configured(db,folder))throw new OperationCanceledException();
            db.Execute("INSERT OR REPLACE INTO folders(id,path,recursive,ocr,updated,skipped) VALUES(?1,?2,?3,?4,0,?5)",
                folder.Id,folder.PathName,folder.Recursive,folder.ReadText,folder.Skipped);
            db.Command("DELETE FROM members WHERE root=?1",folder.Id);
            using(var read=db.SQL("SELECT size,modified,w,h,model,length(vector),lang,words IS NOT NULL,bad,path FROM assets WHERE id=?1"))
            using(var insert=db.SQL("INSERT OR REPLACE INTO assets(id,path,size,modified) VALUES(?1,?2,?3,?4)"))
            using(var link=db.SQL("INSERT OR IGNORE INTO members(root,asset) VALUES(?1,?2)")){
                int done=0;
                foreach(var photo in files){
                    task.Token.ThrowIfCancellationRequested();
                    string id=photo.File.ToUpperInvariant();
                    var work=new Work{Photo=photo,Id=id,Image=images,Text=language!=null};
                    read.Set(id);
                    bool same=read.Next()&&read.Number(0)==photo.Bytes&&read.Number(1)==photo.Modified&&read.Text(9)==photo.File;
                    if(same){
                        photo.Width=(int)read.Number(2);photo.Height=(int)read.Number(3);
                        if(read.Text(4)==ModelPack.FeatureTag&&read.Number(5)==2048)work.Image=false;
                        if(read.Text(6)==language&&read.Number(7)!=0)work.Text=false;
                        work.Errors=(int)read.Number(8);
                    }
                    read.Reset();
                    if(!same)insert.Execute(id,photo.File,photo.Bytes,photo.Modified);
                    link.Execute(folder.Id,id);
                    if(work.Image||work.Text)pending.Add(work);
                    else task.Reused++;
                    task.Report("检查新图与改动",++done,files.Count,false);
                }
            }
            Prune(db);
            task.Token.ThrowIfCancellationRequested();
            db.Command("COMMIT");
            return pending;
        }
        private static void Flush(Db db,IndexedFolder folder,List<Work> batch,string language){
            if(batch.Count==0)return;
            db.Command("BEGIN IMMEDIATE");
            using(var update=db.SQL("UPDATE assets SET w=?1,h=?2,vector=coalesce(?3,vector),"+
                "model=CASE WHEN ?3 IS NULL THEN model ELSE ?4 END,"+
                "words=coalesce(?5,words),lang=CASE WHEN ?5 IS NULL THEN lang ELSE ?6 END,bad=?7 "+
                "WHERE id=?8 AND size=?9 AND modified=?10 AND EXISTS "+
                "(SELECT 1 FROM members m JOIN folders f ON m.root=f.id WHERE m.asset=assets.id AND m.root=?11 "+
                "AND (f.ocr=1 OR ?5 IS NULL))")){
                foreach(var item in batch)
                    update.Execute(item.Photo.Width,item.Photo.Height,item.Values,ModelPack.FeatureTag,item.Words,language,
                        item.Errors,item.Id,item.Photo.Bytes,item.Photo.Modified,folder.Id);
            }
            db.Command("COMMIT");batch.Clear();
        }
        internal void Build(IndexedFolder folder,ModelPack pack,IndexTask task,bool existingOnly=false){
            if(existingOnly&&!Configured(folder))throw new OperationCanceledException();
            task.Report("收集图片",0,0);
            var files=folder.Collect(task);
            task.Wait();
            bool useImages=pack.Available;
            var ocr=folder.ReadText?new LocalOcr():null;
            if(!useImages&&ocr==null)throw new IOException("轻量版可勾选「识别图中文字」后加入文件夹。搜画面需要完整版。");
            string language=ocr==null?null:ocr.Language;
            if(existingOnly&&Unchanged(folder,files,useImages,language,task)){
                task.Wait();task.Reused=files.Count;task.Report("索引已是最新",files.Count,files.Count);return;
            }
            WindowsClip encoder=null;
            using(var db=Open(true)){
                var pending=Reconcile(db,folder,files,useImages,language,task,existingOnly);
                var batch=new List<Work>();
                var interval=Stopwatch.StartNew();
                task.Report("分析本地图片",files.Count-pending.Count,files.Count);
                try{
                    int ready=files.Count-pending.Count;
                    foreach(var item in pending){
                        if(task.Paused)Flush(db,folder,batch,language);
                        task.Wait();
                        var photo=item.Photo;
                        if(item.Image){
                            if(encoder==null)encoder=new WindowsClip(pack,true,task.Token);
                            try{
                                var image=ImageDecoder.Load(photo.File,512);
                                photo.Width=image.Width;photo.Height=image.Height;
                                task.Wait();
                                item.Values=Pack(encoder.Embed(image));item.Errors&=~1;task.Encoded++;
                            }catch(OperationCanceledException){throw;}
                             catch(Exception){item.Errors|=1;}
                        }
                        if(item.Text){
                            task.Wait();
                            try{
                                item.Words=ocr.Read(photo,task.Token);item.Errors&=~2;task.Recognized++;
                            }catch(OperationCanceledException){throw;}
                             catch(Exception){item.Errors|=2;}
                        }
                        try{photo.Check();}
                        catch(Exception){item.Values=null;item.Words=null;item.Errors=3;}
                        if(item.Errors!=0)task.Failed++;
                        task.Processed++;batch.Add(item);
                        if(batch.Count>=12||interval.ElapsedMilliseconds>=850){
                            Flush(db,folder,batch,language);interval.Restart();
                        }
                        task.Report(folder.ReadText?"分析图片与文字":"分析画面",++ready,files.Count,false);
                    }
                }finally{
                    if(encoder!=null)encoder.Dispose();
                    // Keep all completed images on pause, cancellation or failure.
                    Flush(db,folder,batch,language);
                }
                task.Token.ThrowIfCancellationRequested();
                db.Execute("UPDATE folders SET updated=?1 WHERE id=?2",DateTime.UtcNow.Ticks,folder.Id);
                task.Report("更新完成",files.Count,files.Count);
            }
        }
    }
}
