using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Shijing {
    internal struct PhotoMark {
        public bool Favorite;
        public int Stars;       // 0 is unrated.
        public int Flag;        // 1 keep, 0 unmarked, -1 reject.
        public long Changed;
        public bool Empty {get{return !Favorite&&Stars==0&&Flag==0;}}
    }
    internal enum MarkField { Favorite, Stars, Flag }

    // Store only explicit choices, never the list of recently viewed files.
    // The database is created lazily next to the portable executable.
    internal sealed partial class PhotoMarks {
        private readonly string database;
        private Dictionary<string,PhotoMark> entries=new Dictionary<string,PhotoMark>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> unsaved=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private long revision=-1;
        internal bool ReadError{get;private set;}
        internal PhotoMarks(string path){database=path;Reload();}

        internal PhotoMark Get(string path){
            PhotoMark value;
            return path!=null&&entries.TryGetValue(path,out value)?value:default(PhotoMark);
        }
        internal List<string> Favorites(){
            return entries.Where(p=>p.Value.Favorite).OrderByDescending(p=>p.Value.Changed)
                .Select(p=>p.Key).ToList();
        }
        internal bool HasFavorites{get{return entries.Values.Any(mark=>mark.Favorite);}}

        internal void Reload(){
            try {
                if(!File.Exists(database))return;
                long stamp=File.GetLastWriteTimeUtc(database).Ticks;
                if(stamp==revision)return;
                var fresh=new Dictionary<string,PhotoMark>(StringComparer.OrdinalIgnoreCase);
                using(var db=new Storage(database,false)){
                    db.Read("SELECT path,favorite,stars,flag,changed FROM marks",null,delegate(string file,PhotoMark m) {
                        if(!m.Empty&&PhotoCatalog.ValidSavedImage(file))fresh[file]=m;
                    });
                }
                foreach(string path in unsaved){
                    PhotoMark pending=Get(path);
                    if(pending.Empty)fresh.Remove(path);else fresh[path]=pending;
                }
                entries=fresh;revision=stamp;ReadError=false;
            } catch(Exception){ReadError=true;}
        }

        private static PhotoMark Alter(PhotoMark old,MarkField field,int value){
            switch(field){
                case MarkField.Favorite: old.Favorite=!old.Favorite;break;
                case MarkField.Stars: old.Stars=Math.Max(0,Math.Min(5,value));break;
                case MarkField.Flag: old.Flag=Math.Sign(value);break;
            }
            old.Changed=DateTime.UtcNow.Ticks;
            return old;
        }
        internal bool Change(string file,MarkField field,int value){
            if(String.IsNullOrEmpty(file))return false;
            string key=file.ToUpperInvariant();
            PhotoMark mark=Alter(Get(file),field,value);
            bool saved=false;
            try{
                using(var db=new Storage(database,true)){
                    db.Command("BEGIN IMMEDIATE");
                    if(!unsaved.Contains(file)){
                        PhotoMark latest=default(PhotoMark);
                        db.Read("SELECT path,favorite,stars,flag,changed FROM marks WHERE id=?1",key,
                            delegate(string path,PhotoMark m){latest=m;});
                        mark=Alter(latest,field,value);
                    }
                    db.Save(key,file,mark);
                    db.Command("COMMIT");
                    saved=true;
                }
                unsaved.Remove(file);
                revision=-1;
            } catch(Exception){unsaved.Add(file);}
            if(mark.Empty)entries.Remove(file);
            else entries[file]=mark;
            return saved;
        }

        // A batch assigns a value instead of toggling mixed states. Read the
        // other two fields inside the same transaction as all the writes.
        internal async Task<bool> ChangeMany(string[] files,MarkField field,int value){
            if(files.Length==0)return false;
            var pending=new Dictionary<string,PhotoMark>(StringComparer.OrdinalIgnoreCase);
            foreach(string file in files)if(unsaved.Contains(file))pending[file]=Get(file);
            try{
                await Task.Run(delegate{
                    using(var db=new Storage(database,true)){
                        db.Command("BEGIN IMMEDIATE");
                        foreach(string file in files){
                            string key=file.ToUpperInvariant();
                            PhotoMark mark;
                            if(!pending.TryGetValue(file,out mark)){
                                db.Read("SELECT path,favorite,stars,flag,changed FROM marks WHERE id=?1",key,
                                    delegate(string path,PhotoMark m){mark=m;});
                            }
                            mark=Alter(mark,field,value);
                            if(field==MarkField.Favorite)mark.Favorite=value!=0;
                            db.Save(key,file,mark);
                        }
                        db.Command("COMMIT");
                    }
                });
                foreach(string file in files)unsaved.Remove(file);
                revision=-1;Reload();return true;
            }catch(Exception){return false;}
        }

        // Parameterized UTF-16 statements use the SQLite provider shipped with Windows.
        internal sealed partial class Storage : IDisposable {
            private const string Native="winsqlite3.dll";
            private const int Row=100, Done=101;
            private IntPtr handle;
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            [DllImport(Native,ExactSpelling=true,CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode)]
            private static extern int sqlite3_open16(string file,out IntPtr db);
            [DllImport(Native,CallingConvention=CallingConvention.Cdecl)]
            private static extern int sqlite3_close(IntPtr db);
            [DllImport(Native,CallingConvention=CallingConvention.Cdecl)]
            private static extern int sqlite3_busy_timeout(IntPtr db,int milliseconds);
            [DllImport(Native,CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode,ExactSpelling=true)]
            private static extern int sqlite3_prepare16_v2(IntPtr db,string sql,int bytes,out IntPtr stmt,IntPtr tail);
            [DllImport(Native,CallingConvention=CallingConvention.Cdecl)]
            private static extern int sqlite3_finalize(IntPtr stmt);
            [DllImport(Native,CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode,ExactSpelling=true)]
            private static extern int sqlite3_bind_text16(IntPtr stmt,int index,string text,int bytes,IntPtr release);
            [DllImport(Native,CallingConvention=CallingConvention.Cdecl)]
            private static extern int sqlite3_bind_int64(IntPtr stmt,int index,long value);
            [DllImport(Native,CallingConvention=CallingConvention.Cdecl)]
            private static extern int sqlite3_step(IntPtr stmt);
            [DllImport(Native,CallingConvention=CallingConvention.Cdecl)]
            private static extern IntPtr sqlite3_column_text16(IntPtr stmt,int col);
            [DllImport(Native,CallingConvention=CallingConvention.Cdecl)]
            private static extern long sqlite3_column_int64(IntPtr stmt,int col);

            private static void Ok(int rc){
                if(rc!=0)throw new IOException("无法访问本地记录 ("+rc+")");
            }
            internal Storage(string path,bool create){
                try{
                    Ok(sqlite3_open16(path,out handle));
                    Ok(sqlite3_busy_timeout(handle,180));
                    if(create)Command("CREATE TABLE IF NOT EXISTS marks ("+
                        "id TEXT PRIMARY KEY, path TEXT NOT NULL, favorite INTEGER NOT NULL,"+
                        "stars INTEGER NOT NULL, flag INTEGER NOT NULL, changed INTEGER NOT NULL)");
                }catch {Dispose();throw;}
            }
            private IntPtr Prepare(string sql){
                IntPtr stmt;
                Ok(sqlite3_prepare16_v2(handle,sql,-1,out stmt,IntPtr.Zero));
                return stmt;
            }
            private static void Bind(IntPtr stmt,int index,string value){
                Ok(sqlite3_bind_text16(stmt,index,value,-1,new IntPtr(-1)));
            }
            internal void Command(string sql,params string[] args){
                IntPtr stmt=Prepare(sql);
                try{
                    for(int i=0;i<args.Length;i++)Bind(stmt,i+1,args[i]);
                    int rc=sqlite3_step(stmt);if(rc!=Done)Ok(rc);
                }
                finally{sqlite3_finalize(stmt);}
            }
            internal void ReadPairs(string sql,string key,Action<string,string> receive){
                IntPtr stmt=Prepare(sql);
                try{
                    Bind(stmt,1,key);
                    int rc;
                    while((rc=sqlite3_step(stmt))==Row){
                        receive(Marshal.PtrToStringUni(sqlite3_column_text16(stmt,0)),
                                Marshal.PtrToStringUni(sqlite3_column_text16(stmt,1)));
                    }
                    if(rc!=Done)Ok(rc);
                }finally{sqlite3_finalize(stmt);}
            }
            internal void Read(string sql,string key,Action<string,PhotoMark> receive){
                IntPtr stmt=Prepare(sql);
                try{
                    if(key!=null)Bind(stmt,1,key);
                    int rc;
                    while((rc=sqlite3_step(stmt))==Row){
                        string file=Marshal.PtrToStringUni(sqlite3_column_text16(stmt,0));
                        receive(file,new PhotoMark{
                            Favorite=sqlite3_column_int64(stmt,1)!=0,
                            Stars=(int)Math.Min(5,Math.Max(0,sqlite3_column_int64(stmt,2))),
                            Flag=Math.Sign(sqlite3_column_int64(stmt,3)),
                            Changed=sqlite3_column_int64(stmt,4)
                        });
                    }
                    if(rc!=Done)Ok(rc);
                }finally{sqlite3_finalize(stmt);}
            }
            // A favorite folder only contains photos that still have a heart.
            // The optional collection module removes its links in this transaction.
            partial void ForgetFavoriteLinks(string key);
            internal void Save(string key,string path,PhotoMark mark){
                var stmt=Prepare(mark.Empty?"DELETE FROM marks WHERE id=?1":
                    "INSERT OR REPLACE INTO marks (id,path,favorite,stars,flag,changed) VALUES(?1,?2,?3,?4,?5,?6)");
                try {
                    Bind(stmt,1,key);
                    if(!mark.Empty){
                        Bind(stmt,2,path);
                        Ok(sqlite3_bind_int64(stmt,3,mark.Favorite?1:0));
                        Ok(sqlite3_bind_int64(stmt,4,mark.Stars));
                        Ok(sqlite3_bind_int64(stmt,5,mark.Flag));
                        Ok(sqlite3_bind_int64(stmt,6,mark.Changed));
                    }
                    int rc=sqlite3_step(stmt);if(rc!=Done)Ok(rc);
                } finally {sqlite3_finalize(stmt);}
                if(!mark.Favorite)ForgetFavoriteLinks(key);
            }
            public void Dispose(){
                if(handle!=IntPtr.Zero){sqlite3_close(handle);handle=IntPtr.Zero;}
            }
        }
    }
}
