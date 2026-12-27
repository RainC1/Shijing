using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Db=Shijing.PhotoMarks.Storage;

namespace Shijing {
    internal enum PlaceKind { Folder, ReadingFolder, Comic, Tiff }

    // A recent location points to one folder or book. Reading positions and
    // bookmarks remain in ReadingHistory. No thumbnails or image data here.
    internal sealed class SavedPlace {
        internal readonly string Location,Id,Leaf;
        internal readonly PlaceKind Kind;
        internal readonly int Number;
        internal long Seen,PinOrder;
        internal bool Manual,Recursive;
        // null means no automatic analysis. Reading positions and books
        // never carry permission to analyze a folder.
        internal bool? SyncWords;
        // A nested photo belongs to the album that was opened. Keep this
        // separate from Leaf so old readers never resolve a relative path.
        internal string Relative {get;private set;}
        internal string ResumeName{get{return Recursive&&Relative!=null?Relative:Leaf;}}
        internal int Section {get{return IsBook?1:0;}}
        internal string ExclusionKey {get{return ReaderBook.Fingerprint((IsBook?"book|":"album|")+Id);}}
        internal bool Pinned {get{return PinOrder!=0;}}
        internal bool IsBook {get{return Kind!=PlaceKind.Folder;}}
        internal bool SingleFile {get{return Kind==PlaceKind.Comic||Kind==PlaceKind.Tiff;}}
        internal string Title{
            get{string label=Path.GetFileName(Location);return String.IsNullOrEmpty(label)?Location:label;}
        }
        internal string TypeName{
            get{return Kind==PlaceKind.Comic?"漫画包":Kind==PlaceKind.Tiff?"多页 TIFF":
                Kind==PlaceKind.ReadingFolder?"文件夹阅读":"图片文件夹";}
        }
        internal string Position{
            get{return Number<1?TypeName:TypeName+"   ·   第 "+Number.ToString("N0")+(IsBook?" 页":" 张");}
        }
        private SavedPlace(string path,PlaceKind kind,string leaf,int number){
            Location=path;Id=path.ToUpperInvariant();Kind=kind;Leaf=leaf;Number=number;
        }
        // Validate syntax only, including entries read from a portable DB.
        // Rendering the home screen must not probe disks or mount shares.
        internal static SavedPlace Make(string path,PlaceKind kind,string leaf=null,int number=0){
            if(String.IsNullOrWhiteSpace(path)||path.Length<3||path.Length>32767||
                path[1]!=':'||path[2]!='\\'||!(path[0]>='A'&&path[0]<='Z'||path[0]>='a'&&path[0]<='z')||
                path.IndexOf(':',2)>=0||path.IndexOfAny(new[]{'/','*','?','"','|','<','>'})>=0||path.Any(Char.IsControl)||
                (int)kind<0||(int)kind>3||number<0)return null;
            try{
                if(path.Length>3)path=path.TrimEnd('\\');
                if(!String.Equals(Path.GetFullPath(path),path,StringComparison.OrdinalIgnoreCase))return null;
                if(kind==PlaceKind.Comic){
                    if(!ReaderBook.ArchiveName(path))return null;
                }else if(kind==PlaceKind.Tiff){
                    string extension=Path.GetExtension(path).ToLowerInvariant();
                    if(extension!=".tif"&&extension!=".tiff")return null;
                }
                if(String.IsNullOrEmpty(leaf))leaf=null;
                if(leaf!=null&&(kind!=PlaceKind.Folder||leaf.Length>255||leaf.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
                        leaf!=Path.GetFileName(leaf)||!ImageDecoder.Supports(leaf)))return null;
                return new SavedPlace(path,kind,leaf,number);
            }catch(Exception){return null;}
        }
        internal static SavedPlace Photo(string file,int number){
            return String.IsNullOrEmpty(file)?null:Make(Path.GetDirectoryName(file),PlaceKind.Folder,Path.GetFileName(file),number);
        }
        internal void SetRelative(string relative){
            Relative=null;
            if(!Recursive||IsBook||String.IsNullOrEmpty(relative)||relative.Length>32767)return;
            try{
                var parts=relative.Split('\\');
                if(parts.Length<2||parts.Any(p=>p.Length==0||p=="."||p==".."||p.Length>255||
                    p.IndexOfAny(Path.GetInvalidFileNameChars())>=0)||!ImageDecoder.Supports(relative))return;
                var combined=Path.Combine(Location,relative);
                if(String.Equals(Path.GetFullPath(combined),combined,StringComparison.OrdinalIgnoreCase))Relative=relative;
            }catch(Exception){}
        }
        internal SavedPlace Viewed(string file,int number){
            if(IsBook||String.IsNullOrEmpty(file))return null;
            string prefix=Location.TrimEnd('\\')+"\\";
            if(!file.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))return null;
            string part=file.Substring(prefix.Length);
            if(part.IndexOf('\\')<0)return Photo(file,number);
            if(!Recursive)return null;
            var entry=new SavedPlace(Location,Kind,null,number){Recursive=true};
            entry.SetRelative(part);
            return entry.Relative==null?null:entry;
        }
        internal SavedPlace Shortcut(){
            var pin=new SavedPlace(Location,Kind,null,0);
            pin.PinOrder=PinOrder;pin.Manual=Manual;
            return pin;
        }
        internal void CheckLocal(){
            string directory=SingleFile?Path.GetDirectoryName(Location):Location;
            if(!PhotoCatalog.LocalTree(directory))
                throw new IOException("找不到这个本地目录。请检查位置、磁盘连接或访问权限。");
            if(SingleFile){
                var file=new FileInfo(Location);
                if(!file.Exists||!PhotoCatalog.CanIndex(file.Attributes)||file.Length<=0)
                    throw new IOException("原文件已移动或暂不可用。请检查磁盘连接或重新选择文件。");
            }
        }
        internal List<string> Photos(CancellationToken token,Action<FileInfo> inspect=null){
            token.ThrowIfCancellationRequested();
            CheckLocal();
            return Recursive&&!IsBook?PhotoCatalog.ScanAlbum(Location,token,inspect):PhotoCatalog.Scan(Location,token,true,inspect);
        }
        internal int StartIndex(IList<string> files){
            if(ResumeName==null)return 0;
            string match=Path.Combine(Location,ResumeName);
            for(int i=0;i<files.Count;i++)
                if(String.Equals(files[i],match,StringComparison.OrdinalIgnoreCase))return i;
            return -1;
        }
    }

    // Version 0.7 keeps album links and books independent, even when they
    // point at the same folder. Only load a full list when displaying it.
    internal sealed class FolderHistory {
        internal readonly string Database;
        internal bool Automatic {get;private set;}
        internal bool ReadError {get;private set;}
        internal List<SavedPlace> Albums {get;private set;}
        internal List<SavedPlace> Books {get;private set;}
        internal FolderHistory(string path){
            Database=path;Automatic=true;SetList(new List<SavedPlace>());Load();
        }
        private void SetList(List<SavedPlace> items){
            var ordered=items.OrderByDescending(p=>p.PinOrder).ThenByDescending(p=>p.Seen)
                .ThenBy(p=>p.Title,StringComparer.OrdinalIgnoreCase);
            Albums=ordered.Where(x=>!x.IsBook).ToList();
            Books=ordered.Where(x=>x.IsBook).ToList();
        }
        internal List<SavedPlace> ListFor(bool books){return books?Books:Albums;}
        internal SavedPlace Find(SavedPlace entry){
            return entry==null?null:ListFor(entry.IsBook).FirstOrDefault(p=>p.Id==entry.Id);
        }
        internal bool CanClear{get{return Albums.Concat(Books).Any(p=>!p.Manual&&!p.Pinned);}}
        private static bool Exists(Db db,string name){
            using(var s=db.SQL("SELECT 1 FROM sqlite_master WHERE type='table' AND name=?1")){
                s.Set(name);return s.Next();
            }
        }
        private static bool Auto(Db db,bool legacy){
            if(legacy&&!Exists(db,"preference"))return true;
            using(var s=db.SQL(legacy?"SELECT launch FROM preference WHERE id=1":"SELECT automatic FROM shelf_settings WHERE id=1")){
                if(!s.Next())return true;
                return legacy?s.Number(0)!=2:s.Number(0)==1;
            }
        }
        private static List<SavedPlace> Read(Db db,bool legacy,bool automatic){
            var list=new List<SavedPlace>();
            string table=legacy?"places":"shelf_links";
            if(legacy&&!Exists(db,table))return list;
            using(var r=db.SQL("SELECT id,path,kind,leaf,number,seen,pinned,"+(legacy?"0":"manual,section")+" FROM "+table)){
                while(r.Next()){
                    if(r.Number(2)<0||r.Number(2)>3||r.Number(4)<0||r.Number(4)>Int32.MaxValue)continue;
                    var entry=SavedPlace.Make(r.Text(1),(PlaceKind)r.Number(2),r.Text(3),(int)r.Number(4));
                    if(entry==null||entry.Id!=r.Text(0)||!legacy&&r.Number(8)!=entry.Section)continue;
                    entry.Seen=Math.Max(0,r.Number(5));entry.PinOrder=Math.Max(0,r.Number(6));
                    entry.Manual=legacy?entry.Pinned:r.Number(7)!=0;
                    if(legacy){
                        // Never uncover visits hidden by the old pins-only mode.
                        if(!entry.Pinned&&(!automatic||entry.Seen==0))continue;
                        if(!automatic)entry=entry.Shortcut();
                        if(entry.Kind==PlaceKind.ReadingFolder){
                            var album=SavedPlace.Make(entry.Location,PlaceKind.Folder);
                            album.Seen=entry.Seen;album.PinOrder=entry.PinOrder;album.Manual=entry.Manual;
                            list.Add(album);
                        }
                    }
                    list.Add(entry);
                }
            }
            if(!legacy&&Exists(db,"album_trees")){
                var folders=list.Where(p=>!p.IsBook).ToDictionary(p=>p.Id);
                using(var trees=db.SQL("SELECT id,relative FROM album_trees")){
                    while(trees.Next()){
                        SavedPlace folder;
                        string key=trees.Text(0);
                        if(key!=null&&folders.TryGetValue(key,out folder)){
                            folder.Recursive=true;folder.SetRelative(trees.Text(1));
                        }
                    }
                }
            }
            if(!legacy&&Exists(db,"album_sync")){
                var folders=list.Where(p=>!p.IsBook).ToDictionary(p=>p.Id);
                using(var row=db.SQL("SELECT id,recursive,ocr FROM album_sync")){
                    while(row.Next()){
                        SavedPlace album;
                        string key=row.Text(0);
                        if(key!=null&&folders.TryGetValue(key,out album)&&row.Number(1)==(album.Recursive?1:0)&&
                            (row.Number(2)==0||row.Number(2)==1))album.SyncWords=row.Number(2)==1;
                    }
                }
            }
            return list;
        }
        internal void Load(){
            if(!File.Exists(Database)){Automatic=true;SetList(new List<SavedPlace>());ReadError=false;return;}
            try{
                using(var db=new Db(Database,false)){
                    db.Command("BEGIN");
                    bool legacy=!Exists(db,"shelf_links"),automatic=Auto(db,legacy);
                    var list=Read(db,legacy,automatic);
                    db.Command("COMMIT");
                    SetList(list);Automatic=automatic;ReadError=false;
                }
            }catch(Exception){ReadError=true;}
        }
        private static void Write(Db db,SavedPlace p,long seen,long pinned,bool manual){
            db.Execute("INSERT OR REPLACE INTO shelf_links (section,id,path,kind,leaf,number,seen,pinned,manual) "+
                "VALUES (?1,?2,?3,?4,?5,?6,?7,?8,?9)",p.Section,p.Id,p.Location,(int)p.Kind,p.Leaf,p.Number,seen,pinned,manual?1:0);
        }
        private static void Prepare(Db db){
            if(Exists(db,"shelf_links"))return;
            bool automatic=Auto(db,true);
            var old=Read(db,true,automatic);
            db.Command("CREATE TABLE shelf_settings(id INTEGER PRIMARY KEY,automatic INTEGER NOT NULL)");
            db.Command("CREATE TABLE shelf_links (section INTEGER NOT NULL,id TEXT NOT NULL,path TEXT NOT NULL,"+
                "kind INTEGER NOT NULL,leaf TEXT,number INTEGER NOT NULL,seen INTEGER NOT NULL,pinned INTEGER NOT NULL,"+
                "manual INTEGER NOT NULL,PRIMARY KEY(section,id))");
            db.Command("CREATE INDEX shelf_seen ON shelf_links(seen)");
            db.Command("CREATE INDEX shelf_pin ON shelf_links(pinned)");
            db.Command("CREATE TABLE shelf_excluded(token TEXT PRIMARY KEY)");
            db.Execute("INSERT INTO shelf_settings VALUES (1,?1)",automatic?1:0);
            foreach(var entry in old)Write(db,entry,entry.Seen,entry.PinOrder,entry.Manual);
        }
        private bool Change(Action<Db> apply,bool refresh=true){
            try{
                using(var db=new Db(Database,false)){
                    db.Execute("PRAGMA secure_delete=ON");
                    db.Command("BEGIN IMMEDIATE");
                    Prepare(db);
                    db.Command("CREATE TABLE IF NOT EXISTS album_trees(id TEXT PRIMARY KEY,relative TEXT)");
                    Automatic=Auto(db,false);
                    apply(db);
                    db.Command("COMMIT");
                }
                if(refresh)Load();
                return true;
            }catch(Exception){return false;}
        }
        private static long Now(Db db){
            long last;
            using(var s=db.SQL("SELECT max(IFNULL((SELECT max(seen) FROM shelf_links),0),IFNULL((SELECT max(pinned) FROM shelf_links),0))"))
                last=s.Next()?s.Number(0):0;
            return last==Int64.MaxValue?DateTime.UtcNow.Ticks:Math.Max(DateTime.UtcNow.Ticks,last+1);
        }
        internal bool SetAutomatic(bool enabled){
            return Change(db=>db.Execute("UPDATE shelf_settings SET automatic=?1 WHERE id=1",enabled?1:0));
        }
        internal bool Visit(SavedPlace p){
            if(p==null)return true;
            return Change(db=>{
                long pin=0;
                bool known,manual=false;
                using(var s=db.SQL("SELECT pinned,manual FROM shelf_links WHERE section=?1 AND id=?2")){
                    s.Set(p.Section,p.Id);known=s.Next();
                    if(known){pin=s.Number(0);manual=s.Number(1)!=0;}
                }
                if(!known){
                    if(!Automatic)return;
                    using(var s=db.SQL("SELECT 1 FROM shelf_excluded WHERE token=?1")){
                        s.Set(p.ExclusionKey);if(s.Next())return;
                    }
                }
                if(!p.IsBook){
                    // An older window cannot silently re-enable a tree.
                    if(p.Relative!=null){
                        using(var s=db.SQL("SELECT 1 FROM album_trees WHERE id=?1")){
                            s.Set(p.Id);if(!s.Next())return;
                        }
                    }
                    db.Execute("UPDATE album_trees SET relative=?2 WHERE id=?1",p.Id,p.Relative);
                }
                Write(db,p,Now(db),pin,manual);
            },false);
        }
        internal bool Add(IEnumerable<SavedPlace> input){
            var entries=input.Where(p=>p!=null).ToList();
            if(entries.Count==0)return false;
            return Change(db=>{
                long stamp=Now(db);
                foreach(var p in entries){
                    db.Execute("DELETE FROM shelf_excluded WHERE token=?1",p.ExclusionKey);
                    db.Execute("INSERT OR IGNORE INTO shelf_links(section,id,path,kind,leaf,number,seen,pinned,manual) "+
                        "VALUES(?1,?2,?3,?4,NULL,0,?5,0,1)",p.Section,p.Id,p.Location,(int)p.Kind,stamp++);
                    // Adding an existing album must keep its last viewed image.
                    db.Execute("UPDATE shelf_links SET manual=1 WHERE section=?1 AND id=?2",p.Section,p.Id);
                    if(p.Recursive&&!p.IsBook)db.Execute("INSERT OR IGNORE INTO album_trees(id) VALUES (?1)",p.Id);
                    if(p.Recursive&&!p.IsBook&&Exists(db,"album_sync"))
                        db.Execute("DELETE FROM album_sync WHERE id=?1 AND recursive=0",p.Id);
                }
            });
        }
        internal bool SetRecursive(SavedPlace p,bool include){
            if(p==null||p.IsBook)return false;
            return Change(db=>{
                if(Exists(db,"album_sync"))db.Execute("DELETE FROM album_sync WHERE id=?1 AND recursive<>?2",p.Id,include);
                if(include)db.Execute("INSERT OR IGNORE INTO album_trees(id) SELECT id FROM shelf_links WHERE section=0 AND id=?1",p.Id);
                else{
                    db.Execute("UPDATE shelf_links SET number=0 WHERE section=0 AND id=?1 AND leaf IS NULL",p.Id);
                    db.Execute("DELETE FROM album_trees WHERE id=?1",p.Id);
                }
            });
        }
        internal bool SetAlbumSync(SavedPlace album,bool? words){
            if(album==null||album.IsBook)return false;
            if(!File.Exists(Database))return !words.HasValue;
            return Change(db=>{
                if(!words.HasValue){
                    if(Exists(db,"album_sync"))db.Execute("DELETE FROM album_sync WHERE id=?1",album.Id);
                    return;
                }
                using(var check=db.SQL("SELECT EXISTS (SELECT 1 FROM album_trees WHERE id=?1) FROM shelf_links WHERE section=0 AND id=?1")){
                    check.Set(album.Id);
                    if(!check.Next()||check.Number(0)!=(album.Recursive?1:0))throw new IOException("相册已更改。");
                }
                db.Command("CREATE TABLE IF NOT EXISTS album_sync(id TEXT PRIMARY KEY,recursive INTEGER NOT NULL,ocr INTEGER NOT NULL)");
                db.Execute("INSERT OR REPLACE INTO album_sync VALUES(?1,?2,?3)",album.Id,album.Recursive,words.Value);
            });
        }
        internal bool SetPinned(SavedPlace p,bool pinned){
            if(p==null)return false;
            return Change(db=>db.Execute("UPDATE shelf_links SET pinned=?3 WHERE section=?1 AND id=?2",
                p.Section,p.Id,pinned?Now(db):0));
        }
        internal bool Remove(SavedPlace p){
            if(p==null)return false;
            return Change(db=>{
                db.Execute("DELETE FROM shelf_links WHERE section=?1 AND id=?2",p.Section,p.Id);
                if(!p.IsBook)db.Execute("DELETE FROM album_trees WHERE id=?1",p.Id);
                if(!p.IsBook&&Exists(db,"album_sync"))db.Execute("DELETE FROM album_sync WHERE id=?1",p.Id);
                // An already open window must not re-add the removed link.
                // Keep only a category-specific digest until an explicit Add.
                db.Execute("INSERT OR IGNORE INTO shelf_excluded VALUES (?1)",p.ExclusionKey);
                if(Exists(db,"places"))db.Execute("DELETE FROM places WHERE id=?1 AND (kind<>0)=?2",p.Id,p.Section);
            });
        }
        internal bool ClearAutomatic(){
            if(!File.Exists(Database))return true;
            return Change(db=>{
                db.Command("DELETE FROM shelf_links WHERE pinned=0 AND manual=0");
                db.Command("DELETE FROM album_trees WHERE id NOT IN (SELECT id FROM shelf_links WHERE section=0)");
                if(Exists(db,"album_sync"))db.Command("DELETE FROM album_sync WHERE id NOT IN (SELECT id FROM shelf_links WHERE section=0)");
                if(Exists(db,"places"))db.Command("DELETE FROM places WHERE pinned=0");
            });
        }
    }
}
