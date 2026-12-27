using System;
using System.IO;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Db=Shijing.PhotoMarks.Storage;

namespace Shijing {
    // Disposable previews only. Never use this store to open a full image,
    // recognize text, analyze an image, or reconstruct a missing source file.
    internal sealed class ThumbnailStore {
        internal const int LimitMiB=192;
        private const int MaxBlob=2*1024*1024;
        private readonly object gate=new object();
        internal readonly string Database;
        private readonly long budget;
        private volatile int version;
        private volatile bool enabled;
        private int hits,writes;
        internal int Version{get{return version;}}
        internal int Hits{get{return Volatile.Read(ref hits);}}
        internal int Writes{get{return Volatile.Read(ref writes);}}
        internal long Size{get{try{return new FileInfo(Database).Length;}catch(Exception){return 0;}}}
        internal ThumbnailStore(string path,int mib=LimitMiB){
            Database=path;budget=Math.Max(2,mib)*1024L*1024;
        }
        internal void Enable(bool save){
            if(enabled==save)return;
            enabled=save;version++;
        }
        internal void Invalidate(){version++;}
        private static long Scalar(Db db,string text){
            using(var stmt=db.SQL(text))return stmt.Next()?stmt.Number(0):0;
        }
        private static void Schema(Db db){
            db.Command("CREATE TABLE IF NOT EXISTS previews(id TEXT PRIMARY KEY,stamp INTEGER NOT NULL,bytes INTEGER NOT NULL,"+
                "width INTEGER NOT NULL,height INTEGER NOT NULL,added INTEGER NOT NULL,data BLOB NOT NULL)");
            db.Command("CREATE INDEX IF NOT EXISTS preview_date ON previews(added)");
        }
        private void Trim(Db db,int length){
            long page=Scalar(db,"PRAGMA page_size");
            long occupied=page*(Scalar(db,"PRAGMA page_count")-Scalar(db,"PRAGMA freelist_count"));
            if(occupied+length+page*8<budget)return;
            // Discard a chunk of the oldest entries. Free pages are reused
            // by future writes instead of vacuuming while the user scrolls.
            long count=Scalar(db,"SELECT count(*) FROM previews");
            while(occupied+length+page*8>=budget&&count>0){
                long take=Math.Max(1,count/6);
                db.Execute("DELETE FROM previews WHERE rowid IN (SELECT rowid FROM previews ORDER BY added LIMIT ?1)",take);
                count-=take;
                occupied=page*(Scalar(db,"PRAGMA page_count")-Scalar(db,"PRAGMA freelist_count"));
            }
        }
        private static byte[] Encode(BitmapSource source){
            // Re-encode pixels only, without EXIF, embedded metadata or paths.
            bool solid=source.Format==PixelFormats.Bgr24||source.Format==PixelFormats.Bgr32||
                source.Format==PixelFormats.Gray8||source.Format==PixelFormats.Rgb24;
            BitmapEncoder encoder=solid?(BitmapEncoder)new JpegBitmapEncoder{QualityLevel=91}:new PngBitmapEncoder();
            var pixels=new FormatConvertedBitmap(source,solid?PixelFormats.Bgr24:PixelFormats.Bgra32,null,0);
            encoder.Frames.Add(BitmapFrame.Create(pixels));
            using(var output=new MemoryStream()){
                encoder.Save(output);
                return output.Length>MaxBlob?null:output.ToArray();
            }
        }
        private Picture Read(string id,long stamp,long length){
            byte[] data;
            int w,h;
            lock(gate){
                if(!File.Exists(Database))return null;
                using(var db=new Db(Database,false))
                using(var s=db.SQL("SELECT width,height,length(data),data FROM previews WHERE id=?1 AND stamp=?2 AND bytes=?3")){
                    s.Set(id,stamp,length);
                    if(!s.Next()||s.Number(2)<1||s.Number(2)>MaxBlob)return null;
                    w=checked((int)s.Number(0));h=checked((int)s.Number(1));
                    if(w<=0||h<=0||(long)w*h>512L*1024*1024)return null;
                    data=s.Bytes(3,(int)s.Number(2));
                }
            }
            if(data==null)return null;
            using(var stream=new MemoryStream(data,false)){
                int count;
                var size=ImageDecoder.Inspect(stream,0,out count);
                if(count!=1||size.Width>513||size.Height>513)return null;
                stream.Position=0;
                var photo=ImageDecoder.Decode(stream,512);
                photo.Width=w;photo.Height=h;
                Interlocked.Increment(ref hits);
                return photo;
            }
        }
        internal Picture Get(FileInfo f,int edge,int issued){
            if(!enabled||issued!=version||edge!=512)return ImageDecoder.Load(f.FullName,edge);
            long stamp=f.LastWriteTimeUtc.Ticks,length=f.Length;
            string id=ReaderBook.Fingerprint("preview-1|"+f.FullName.ToUpperInvariant());
            try{
                Picture saved=Read(id,stamp,length);
                if(saved!=null)return saved;
            }catch(Exception){ /* A missing or damaged cache is always a miss. */ }
            Picture fresh=ImageDecoder.Load(f.FullName,edge);
            try{
                if(!enabled||issued!=version)return fresh;
                var data=Encode(fresh.Bitmap);
                if(data==null||data.Length>budget/2)return fresh;
                f.Refresh();
                if(!f.Exists||f.LastWriteTimeUtc.Ticks!=stamp||f.Length!=length)return fresh;
                lock(gate){
                    if(!enabled||version!=issued)return fresh;
                    using(var db=new Db(Database,false)){
                        db.Command("BEGIN IMMEDIATE");Schema(db);Trim(db,data.Length);
                        db.Execute("INSERT OR REPLACE INTO previews VALUES (?1,?2,?3,?4,?5,?6,?7)",
                            id,stamp,length,fresh.Width,fresh.Height,DateTime.UtcNow.Ticks,data);
                        db.Command("COMMIT");
                        Interlocked.Increment(ref writes);
                    }
                }
            }catch(Exception){ /* Read-only install, disk full or a busy DB. */ }
            return fresh;
        }
        internal bool Clear(){
            lock(gate){
                try{
                    if(!File.Exists(Database))return true;
                    using(var db=new Db(Database,false)){
                        db.Execute("PRAGMA secure_delete=ON");
                        Schema(db);
                        db.Command("DELETE FROM previews");
                        db.Command("VACUUM");
                    }
                    return true;
                }catch(Exception){return false;}
            }
        }
    }
}
