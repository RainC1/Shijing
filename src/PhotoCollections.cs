using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Shijing {
    internal enum GroupKind { Folders, Album, Tag, Favorite }

    // A collection is a set of links. It never serves as a folder, book or
    // search source. In particular, its name is never converted to a path.
    internal sealed class PhotoGroup {
        internal readonly string Id,Name;
        internal readonly GroupKind Kind;
        internal readonly List<string> Files=new List<string>();
        internal PhotoGroup(GroupKind kind,string name,string id=null){
            if(kind<GroupKind.Album||kind>GroupKind.Favorite)throw new IOException("分类类型无效。");
            name=(name??"").Trim();
            if(name.Length==0||name.Length>48||name.Any(Char.IsControl))
                throw new IOException("请输入 1 至 48 个字符的名称。");
            Kind=kind;Name=name;Id=id??Guid.NewGuid().ToString("N");
        }
        internal string Label{get{return LabelOf(Kind);}}
        internal static string LabelOf(GroupKind kind){
            return kind==GroupKind.Album?"自定义相册":kind==GroupKind.Tag?"标签":kind==GroupKind.Favorite?"收藏夹":"文件夹相册";
        }
        internal string DisplayName{get{return Kind==GroupKind.Tag?"#"+Name:Name;}}
    }

    internal sealed class CollectionBook {
        internal readonly List<PhotoGroup> Groups=new List<PhotoGroup>();
        internal readonly Dictionary<string,List<PhotoGroup>> Links=new Dictionary<string,List<PhotoGroup>>(StringComparer.OrdinalIgnoreCase);
        internal bool Unavailable;
        internal PhotoGroup Find(string id){return Groups.FirstOrDefault(g=>g.Id==id);}
        internal void Link(PhotoGroup group,string file){
            List<PhotoGroup> list;
            if(!Links.TryGetValue(file,out list))Links[file]=list=new List<PhotoGroup>();
            list.Add(group);group.Files.Add(file);
        }
        internal Dictionary<string,int> CountLinks(string[] selection){
            var hits=new Dictionary<string,int>();
            foreach(string file in selection){
                List<PhotoGroup> groups;
                if(!Links.TryGetValue(file,out groups))continue;
                foreach(var group in groups){
                    int n;hits.TryGetValue(group.Id,out n);hits[group.Id]=n+1;
                }
            }
            return hits;
        }
        internal string TagLine(string file){
            List<PhotoGroup> groups;
            if(!Links.TryGetValue(file,out groups))return null;
            return String.Join("  ",groups.Where(g=>g.Kind==GroupKind.Tag).Select(g=>g.DisplayName));
        }
        internal bool InFavoriteFolder(string file){
            List<PhotoGroup> groups;
            return Links.TryGetValue(file,out groups)&&groups.Any(g=>g.Kind==GroupKind.Favorite);
        }
        internal bool MatchesPhoto(string file,string[] terms){
            List<PhotoGroup> groups;
            Links.TryGetValue(file,out groups);
            string name=Path.GetFileName(file);
            int offset=0;
            foreach(var term in terms){
                bool exact=term.StartsWith("#",StringComparison.Ordinal);
                int at=exact?-1:name.IndexOf(term,offset,StringComparison.OrdinalIgnoreCase);
                if(at>=0){offset=at+term.Length;continue;}
                if(groups==null||!groups.Any(g=>g.Kind==GroupKind.Tag&&(exact?
                    String.Equals(g.DisplayName,term,StringComparison.OrdinalIgnoreCase):
                    g.Name.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0)))return false;
            }
            return true;
        }
    }

    internal sealed class GroupEdit {
        internal readonly PhotoGroup Group;
        internal readonly bool Create,Include;
        internal GroupEdit(PhotoGroup group,bool create,bool include){
            Group=group;Create=create;Include=include;
        }
    }

    internal sealed partial class PhotoMarks {
        internal sealed partial class Storage {
            private bool? hasGroups;
            internal bool HasGroups(){
                if(!hasGroups.HasValue){
                    using(var row=SQL("SELECT 1 FROM sqlite_master WHERE type='table' AND name='photo_groups'"))
                        hasGroups=row.Next();
                }
                return hasGroups.Value;
            }
            partial void ForgetFavoriteLinks(string key){
                if(HasGroups())Execute("DELETE FROM group_files WHERE file_id=?1 AND group_id IN "+
                    "(SELECT id FROM photo_groups WHERE kind=3)",key);
            }
        }
        private static void BeginGroups(Storage db){
            db.Execute("PRAGMA busy_timeout=1500");
            db.Command("BEGIN IMMEDIATE");
            db.Command("CREATE TABLE IF NOT EXISTS photo_groups (id TEXT PRIMARY KEY,kind INTEGER NOT NULL,"+
                "title TEXT NOT NULL,title_key TEXT NOT NULL,changed INTEGER NOT NULL,UNIQUE(kind,title_key))");
            db.Command("CREATE TABLE IF NOT EXISTS group_files (group_id TEXT NOT NULL,file_id TEXT NOT NULL,"+
                "path TEXT NOT NULL,PRIMARY KEY(group_id,file_id))");
            db.Command("CREATE INDEX IF NOT EXISTS grouped_file ON group_files(file_id,group_id)");
        }
        private CollectionBook loadedGroups;
        private long groupsStamp;
        internal CollectionBook ReadGroups(bool force=false){
            var book=new CollectionBook();
            if(!File.Exists(database)){loadedGroups=null;return book;}
            try{
                var stamp=File.GetLastWriteTimeUtc(database).Ticks;
                if(!force&&loadedGroups!=null&&stamp==groupsStamp)return loadedGroups;
                using(var db=new Storage(database,false)){
                    if(!db.HasGroups()){groupsStamp=stamp;return loadedGroups=book;}
                    var groups=new Dictionary<string,PhotoGroup>();
                    db.Command("BEGIN");
                    using(var row=db.SQL("SELECT id,kind,title FROM photo_groups ORDER BY changed DESC,rowid DESC")){
                        while(row.Next()){
                            var group=new PhotoGroup((GroupKind)row.Number(1),row.Text(2),row.Text(0));
                            groups.Add(group.Id,group);book.Groups.Add(group);
                        }
                    }
                    using(var row=db.SQL("SELECT a.group_id,a.path FROM group_files a JOIN photo_groups b ON b.id=a.group_id "+
                        "WHERE b.kind<>3 OR EXISTS (SELECT 1 FROM marks m WHERE m.id=a.file_id AND m.favorite=1) ORDER BY a.rowid")){
                        while(row.Next()){
                            var file=row.Text(1);
                            if(PhotoCatalog.ValidSavedImage(file))book.Link(groups[row.Text(0)],file);
                        }
                    }
                    db.Command("COMMIT");
                }
                groupsStamp=stamp;return loadedGroups=book;
            }catch(Exception){loadedGroups=null;return new CollectionBook{Unavailable=true};}
        }
        private static void CheckGroup(Storage db,PhotoGroup group,bool create,string title){
            if(!create){
                using(var check=db.SQL("SELECT title FROM photo_groups WHERE id=?1 AND kind=?2")){
                    check.Set(group.Id,(int)group.Kind);
                    if(!check.Next()||check.Text(0)!=group.Name)throw new IOException("分类已在其他窗口更改，请刷新后重试。");
                }
            }
            if(title==null)return;
            using(var check=db.SQL("SELECT 1 FROM photo_groups WHERE kind=?1 AND title_key=?2 AND id<>?3")){
                check.Set((int)group.Kind,title.ToUpperInvariant(),group.Id);
                if(check.Next())throw new IOException("已有同名"+group.Label+"，请换一个名称。");
            }
        }
        internal void ManageGroup(PhotoGroup group,bool create,string title){
            if(create||title!=null)title=new PhotoGroup(group.Kind,title).Name;
            using(var db=new Storage(database,true)){
                BeginGroups(db);
                CheckGroup(db,group,create,title);
                if(title==null){
                    db.Execute("DELETE FROM group_files WHERE group_id=?1",group.Id);
                    db.Execute("DELETE FROM photo_groups WHERE id=?1",group.Id);
                }else if(create)InsertGroup(db,group,title);
                else db.Execute("UPDATE photo_groups SET title=?1,title_key=?2,changed=?3 WHERE id=?4",
                    title,title.ToUpperInvariant(),DateTime.UtcNow.Ticks,group.Id);
                db.Command("COMMIT");
                loadedGroups=null;
            }
        }
        private static void InsertGroup(Storage db,PhotoGroup group,string title){
            db.Execute("INSERT INTO photo_groups(id,kind,title,title_key,changed) VALUES(?1,?2,?3,?4,?5)",
                group.Id,(int)group.Kind,title,title.ToUpperInvariant(),DateTime.UtcNow.Ticks);
        }
        // Only explicitly changed rows are written. A mixed check box left
        // untouched preserves each photo's original membership.
        internal async Task ApplyGroups(string[] selection,GroupEdit[] edits){
            if(selection.Length==0||edits.Length==0)throw new IOException("请选择图片和分类。");
            bool heart=edits.Any(e=>e.Include&&e.Group.Kind==GroupKind.Favorite);
            var pending=new Dictionary<string,PhotoMark>(StringComparer.OrdinalIgnoreCase);
            if(heart)foreach(string file in selection)if(unsaved.Contains(file))pending[file]=Get(file);
            await Task.Run(delegate{
                var files=selection.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if(files.Any(f=>!PhotoCatalog.ValidSavedImage(f)))throw new IOException("只能整理本机的图片文件。");
                using(var db=new Storage(database,true)){
                    BeginGroups(db);
                    using(var add=db.SQL("INSERT OR IGNORE INTO group_files(group_id,file_id,path) VALUES(?1,?2,?3)"))
                    using(var drop=db.SQL("DELETE FROM group_files WHERE group_id=?1 AND file_id=?2")){
                        foreach(var edit in edits){
                            var group=edit.Group;
                            CheckGroup(db,group,edit.Create,edit.Create?group.Name:null);
                            if(edit.Create)InsertGroup(db,group,group.Name);
                            else db.Execute("UPDATE photo_groups SET changed=?1 WHERE id=?2",DateTime.UtcNow.Ticks,group.Id);
                            foreach(string file in files){
                                if(edit.Include)add.Execute(group.Id,file.ToUpperInvariant(),file);
                                else drop.Execute(group.Id,file.ToUpperInvariant());
                            }
                        }
                    }
                    if(heart){
                        using(var insert=db.SQL("INSERT OR IGNORE INTO marks(id,path,favorite,stars,flag,changed) VALUES(?1,?2,1,0,0,?3)"))
                        using(var update=db.SQL("UPDATE marks SET favorite=1,changed=?2 WHERE id=?1 AND favorite=0")){
                            foreach(string file in files){
                                var id=file.ToUpperInvariant();
                                PhotoMark mark;
                                if(pending.TryGetValue(file,out mark)){
                                    mark.Favorite=true;mark.Changed=DateTime.UtcNow.Ticks;
                                    db.Save(id,file,mark);
                                }else{
                                    long time=DateTime.UtcNow.Ticks;
                                    insert.Execute(id,file,time);update.Execute(id,time);
                                }
                            }
                        }
                    }
                    db.Command("COMMIT");
                }
            });
            loadedGroups=null;
            if(heart){
                foreach(string file in pending.Keys)unsaved.Remove(file);
                revision=-1;Reload();
            }
        }
    }
}
