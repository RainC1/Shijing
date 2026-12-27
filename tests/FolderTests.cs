using System;
using System.IO;
using System.Linq;
using System.Threading;
using Db=Shijing.PhotoMarks.Storage;

namespace Shijing {
    internal static class FolderTests {
        private static void Check(bool ok,string label){
            if(!ok)throw new Exception("FAIL "+label);
            Console.WriteLine("PASS "+label);
        }
        private static void OldVersion(string path,string folder,int mode){
            using(var db=new Db(path,false)){
                db.Command("CREATE TABLE preference(id INTEGER PRIMARY KEY,launch INTEGER NOT NULL)");
                db.Execute("INSERT INTO preference VALUES (1,?1)",mode);
                db.Command("CREATE TABLE places (id TEXT PRIMARY KEY,path TEXT NOT NULL,kind INTEGER NOT NULL,"+
                    "leaf TEXT,number INTEGER NOT NULL,seen INTEGER NOT NULL,pinned INTEGER NOT NULL)");
                foreach(string title in new[]{"相册","画集","故事.cbz","漫画.tif"}){
                    var item=Path.Combine(folder,title);
                    int kind=title=="相册"?0:title=="画集"?1:title=="故事.cbz"?2:3;
                    db.Execute("INSERT INTO places VALUES (?1,?2,?3,?4,?5,?6,?7)",
                        item.ToUpperInvariant(),item,kind,kind==0?"02.png":null,kind+2,1000+kind,kind==1?42:0);
                }
            }
        }
        private static void Exercise(string root){
            var path=Path.Combine(root,"places.db");
            var lib=new FolderHistory(path);
            Check(lib.Automatic&&!lib.ReadError&&lib.Albums.Count==0&&lib.Books.Count==0&&!File.Exists(path),
                "opening the blank viewer creates no links or database");
            var album=Directory.CreateDirectory(Path.Combine(root,"夏天 '24")).FullName;
            var file=Path.Combine(album,"第 2 张.png");
            var item=SavedPlace.Photo(file,2);
            var book=SavedPlace.Make(album,PlaceKind.ReadingFolder,null,6);
            var comic=SavedPlace.Make(Path.Combine(root,"小屋 1.cbz"),PlaceKind.Comic,null,7);
            Check(item.Location==album&&item.Leaf=="第 2 张.png"&&item.Title=="夏天 '24","Chinese and quoted folder names");
            Check(lib.Visit(item)&&lib.Visit(book)&&lib.Visit(comic),"record two ways of opening the same folder plus an archive");
            var other=new FolderHistory(path);
            Check(other.Albums.Single().Number==2&&other.Books.Count==2&&other.Books[0].Number==7&&other.Books[1].Number==6,
                "photo and reading positions are separate across processes");
            Check(other.Visit(SavedPlace.Photo(Path.Combine(album.ToUpperInvariant(),"第 3 张.png"),3)),"mixed case update");
            lib.Load();
            Check(lib.Albums.Count==1&&lib.Albums.Single().Number==3&&lib.Find(book).Number==6,"case-insensitive entry keys");
            Check(lib.SetPinned(item,true)&&lib.Find(item).Pinned&&!lib.Find(book).Pinned,"pin only affects its own section");
            Check(lib.Add(new[]{book,book})&&lib.Books.Count==2&&lib.Find(book).Manual&&lib.Find(book).Number==6,
                "explicit add deduplicates without resetting page number");
            Check(!lib.SetAlbumSync(book,true)&&lib.SetAlbumSync(item,false)&&lib.Find(item).SyncWords==false&&
                !lib.Find(book).SyncWords.HasValue,"sync permission belongs to an album and never to a book at the same path");
            Check(lib.SetRecursive(item,true)&&!lib.Find(item).SyncWords.HasValue&&!other.SetAlbumSync(item,true),
                "stale scope cannot opt into new subfolders");
            Check(lib.SetAlbumSync(lib.Find(item),true)&&new FolderHistory(path).Find(item).SyncWords==true,
                "explicit consent matches exact folder scope in another process");
            Check(lib.Remove(item)&&lib.Albums.Count==0&&lib.Find(book)!=null,"remove album while retaining the book");
            Check(other.Visit(item)&&other.Visit(book),"stale window finishes displaying the removed photo");
            lib.Load();
            Check(lib.Albums.Count==0&&lib.Find(book).Number==6,"removed shortcut stays removed across window updates");
            Check(lib.Add(new[]{item})&&lib.Find(item).Manual&&lib.Find(item).Leaf==null,"explicit re-add unblocks album");
            Check(!lib.Find(item).SyncWords.HasValue&&!lib.Find(item).Recursive,
                "readmitting a removed album does not recover automatic analysis permissions");
            Check(lib.Visit(item)&&lib.Remove(book)&&lib.Find(item).Number==2&&lib.Find(book)==null,
                "removing book does not clear album position");
            Check(lib.SetAutomatic(false)&&other.Visit(SavedPlace.Make(Path.Combine(root,"ignored"),PlaceKind.Folder))&&
                !other.Automatic,"another open viewer respects manual mode");
            Check(lib.Visit(SavedPlace.Photo(file,4))&&lib.Add(new[]{book}),"tracked albums keep their positions in manual mode");
            Check(lib.Albums.Single().Number==4&&lib.Books.Count==2,"manual mode did not add an unknown directory");
            Check(lib.ClearAutomatic()&&lib.Books.Single().Id==book.Id&&lib.Albums.Single().Id==item.Id,
                "clear automatic links preserves manually added books and albums");
            Check(lib.SetAutomatic(true)&&lib.Visit(comic)&&lib.SetPinned(comic,true)&&lib.ClearAutomatic()&&lib.Find(comic).Pinned,
                "clear automatic links also preserves pinned entries");
            Check(SavedPlace.Make(@"\\server\remote",PlaceKind.Folder)==null&&
                  SavedPlace.Make(@"C:\directory\..\else",PlaceKind.Folder)==null&&
                  SavedPlace.Make(@"C:\directory",PlaceKind.Folder,@"..\other.png")==null&&
                  SavedPlace.Make(@"C:\directory",PlaceKind.Folder,"file.bat")==null&&
                  SavedPlace.Make(@"C:\unknown.exe",PlaceKind.Comic)==null,
                  "reject remote, traversing and non-image records");
            using(var db=new Db(path,false)){
                db.Execute("INSERT INTO shelf_links VALUES (0,?1,?2,2,NULL,0,1234,0,0)",@"C:\BAD.CBZ",@"C:\bad.cbz");
                db.Execute("INSERT INTO shelf_links VALUES (1,?1,?2,2,NULL,0,1235,0,0)",@"\\NAS\BAD.CBZ",@"\\nas\bad.cbz");
            }
            lib.Load();
            Check(!lib.ReadError&&lib.Albums.Count==1&&lib.Books.Count==2,"ignore wrong shelf and unsafe portable paths");
            string legacyPath=Path.Combine(root,"legacy.db");
            OldVersion(legacyPath,root,1);
            var before=File.ReadAllBytes(legacyPath);
            var old=new FolderHistory(legacyPath);
            Check(old.Automatic&&old.Albums.Count==2&&old.Books.Count==3&&old.Books[0].Pinned&&
                old.Albums.Single(x=>x.Title=="相册").Leaf=="02.png","0.6 import separates albums, reading folders, ZIP and TIFF");
            Check(File.ReadAllBytes(legacyPath).SequenceEqual(before),"read-only inspection leaves old records unchanged");
            Check(old.Remove(old.Books[0])&&new FolderHistory(legacyPath).Albums.Count==2&&new FolderHistory(legacyPath).Books.Count==2,
                "first write imports once, removed legacy links cannot return on restart");
            string hiddenPath=Path.Combine(root,"hidden.db");
            OldVersion(hiddenPath,root,2);
            var hidden=new FolderHistory(hiddenPath);
            Check(!hidden.Automatic&&hidden.Books.Single().Number==0&&hidden.Albums.Single().Pinned,
                "old private mode does not reveal older destinations");
            File.WriteAllBytes(file,new byte[]{1});var first=Path.Combine(album,"第 1 张.png");
            File.WriteAllBytes(first,new byte[]{2});
            Check(item.StartIndex(item.Photos(CancellationToken.None))==1,"find previous photo by filename");
            File.WriteAllBytes(Path.Combine(album,"第 0 张.png"),new byte[]{3});
            Check(item.StartIndex(item.Photos(CancellationToken.None))==2,"inserting earlier images preserves resume target");
            File.Delete(file);
            Check(item.StartIndex(item.Photos(CancellationToken.None))==-1,"detect missing photo");
            bool missing=false;try{comic.CheckLocal();}catch(IOException){missing=true;}
            Check(missing,"unplugged drive or missing archive");
            bool canceled=false;try{item.Photos(new CancellationToken(true));}catch(OperationCanceledException){canceled=true;}
            Check(canceled,"cancel restoration before enumerating files");
            var absent=new FolderHistory(Path.Combine(root,"not created","places.sqlite3"));
            Check(!absent.Visit(item)&&File.Exists(first),"unwritable history does not affect the image");
            var broken=Path.Combine(root,"broken.sqlite3");File.WriteAllText(broken,"Unrelated data");
            var after=new FolderHistory(broken);
            Check(after.ReadError&&after.Albums.Count==0&&!after.Visit(item)&&File.ReadAllText(broken)=="Unrelated data",
                "unreadable database falls back to an empty view and stays untouched");
        }
        private static void Stress(string root){
            string db=Path.Combine(root,"frequent.sqlite3");
            var first=new FolderHistory(db);var second=new FolderHistory(db);
            var pins=Enumerable.Range(0,16).Select(i=>SavedPlace.Make(Path.Combine(root,"固定 "+i),PlaceKind.Folder)).ToArray();
            first.Add(pins);
            foreach(var p in pins)if(!first.SetPinned(p,true))throw new Exception("Failed to pin");
            for(int i=1;i<=256;i++){
                var visit=SavedPlace.Photo(Path.Combine(root,"旅行 "+i,"随拍.png"),i);
                if(!(i%2==0?first:second).Visit(visit))throw new Exception("Failed during rapid visits");
            }
            var restarted=new FolderHistory(db);
            Check(restarted.Albums.Count==272&&restarted.Albums.Take(16).Select(p=>p.Id).SequenceEqual(pins.Reverse().Select(p=>p.Id)),
                "256 automatic albums plus 16 pinned albums all remain available in order");
            Check(restarted.Albums.Skip(16).Select(p=>p.Number).SequenceEqual(Enumerable.Range(1,256).Reverse()),
                "no eight-folder eviction across alternating window visits");
            Check(second.ClearAutomatic()&&second.Albums.Count==16&&second.Albums[0].Pinned,"clear keeps manual and pinned links");
        }
        [STAThread] private static int Main(string[] args){
            string root=Path.Combine(Path.GetTempPath(),"拾景-目录-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try{if(args.Contains("--stress"))Stress(root);else Exercise(root);return 0;}
            catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
            finally{
                if(Path.GetDirectoryName(Path.GetFullPath(root))==Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\')&&
                        Path.GetFileName(root).StartsWith("拾景-目录-",StringComparison.Ordinal)&&
                        (File.GetAttributes(root)&FileAttributes.ReparsePoint)==0)Directory.Delete(root,true);
            }
        }
    }
}
