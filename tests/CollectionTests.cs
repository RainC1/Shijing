using System;
using System.IO;
using System.Linq;

namespace Shijing {
    internal static partial class LibraryTests {
        private static void TestCollections(){
            string dir=Path.Combine(Path.GetTempPath(),"拾景-分类-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string db=Path.Combine(dir,"local.sqlite3"),a=Path.Combine(dir,"海.jpg"),b=Path.Combine(dir,@"二\海.jpg");
            try{
                var marks=new PhotoMarks(db);
                Expect(marks.ReadGroups().Groups.Count==0&&!File.Exists(db),"opening an empty organizer creates no database");
                File.WriteAllText(a,"test original");var stamp=File.GetLastWriteTimeUtc(a);
                marks.Change(a,MarkField.Stars,4);marks.Change(a,MarkField.Flag,-1);
                marks.Change(b,MarkField.Favorite,0);
                Expect(!marks.ReadGroups().Unavailable&&marks.ReadGroups().Groups.Count==0,"read v0.8 marks without changing them");
                var album=new PhotoGroup(GroupKind.Album,"  海上的风  ");
                var other=new PhotoGroup(GroupKind.Album,"第二册");
                var tag=new PhotoGroup(GroupKind.Tag,"海上的风");
                var blue=new PhotoGroup(GroupKind.Tag,"蓝 & Blue's 🌊");
                var favorites=new PhotoGroup(GroupKind.Favorite,"海上的风");
                var sub=new PhotoGroup(GroupKind.Favorite,"收藏 2");
                var saved=new[]{album,tag,blue,favorites,sub};
                marks.ManageGroup(other,true,other.Name);
                marks.ApplyGroups(new[]{a,b,a.ToUpperInvariant()},saved.Select(g=>new GroupEdit(g,true,true)).ToArray()).GetAwaiter().GetResult();
                var fresh=new PhotoMarks(db);var groups=fresh.ReadGroups();
                Expect(groups.Groups.Count==6&&groups.Find(other.Id).Files.Count==0&&groups.Find(album.Id).Name=="海上的风",
                    "create empty album and identical names in independent kinds");
                Expect(groups.Find(album.Id).Files.SequenceEqual(new[]{a,b})&&groups.CountLinks(new[]{a,b})[tag.Id]==2,
                    "distinct directories even with identical filenames and stable assignment order");
                Expect(groups.MatchesPhoto(b,new[]{"蓝","风"})&&groups.MatchesPhoto(a,new[]{"#海上的风"})&&
                    !groups.MatchesPhoto(a,new[]{"#海"})&&groups.TagLine(b).Contains("Blue's 🌊"),"multiple tags, Unicode, literal text and exact tag search");
                Expect(groups.MatchesPhoto(a,new[]{"海","jpg","#海上的风"})&&!groups.MatchesPhoto(Path.Combine(dir,"#海.jpg"),new[]{"#海"}),
                    "exact tags and filename fragments can be combined without matching filenames beginning with #");
                Expect(fresh.Favorites().Count==2&&fresh.Get(a).Flag==-1&&fresh.Get(a).Stars==4,
                    "adding to favorite folder automatically favorites without losing marks");
                marks.ApplyGroups(new[]{a},new[]{new GroupEdit(other,false,true),new GroupEdit(tag,false,false),
                    new GroupEdit(favorites,false,false)}).GetAwaiter().GetResult();
                groups=fresh.ReadGroups();
                Expect(groups.Find(tag.Id).Files.Single()==b&&groups.Find(blue.Id).Files.Count==2&&
                    groups.Find(album.Id).Files.Contains(a)&&groups.Find(other.Id).Files.Contains(a),
                    "same image in two albums and remove a single tag without affecting another");
                Expect(groups.Find(favorites.Id).Files.Single()==b&&groups.Find(sub.Id).Files.Count==2&&fresh.Get(a).Favorite,
                    "remove folder link without removing heart or sibling membership");
                bool duplicate=false;
                try{marks.ManageGroup(blue,false," 海上的风 ");}catch(IOException){duplicate=true;}
                Expect(duplicate&&marks.ReadGroups().Find(blue.Id).Name==blue.Name,"duplicate title rejected without overwriting");
                marks.ManageGroup(other,false,"新名称");
                var renamed=marks.ReadGroups().Find(other.Id);
                Expect(renamed.Files.Single()==a&&renamed.Name=="新名称","rename uses stable ID");
                bool stale=false;
                try{
                    marks.ApplyGroups(new[]{b},new[]{new GroupEdit(blue,false,false),new GroupEdit(other,false,true)}).GetAwaiter().GetResult();
                }catch(IOException){stale=true;}
                Expect(stale&&marks.ReadGroups().Find(blue.Id).Files.Count==2,"stale edit rolls back all changes");
                marks.ManageGroup(renamed,false,null);
                Expect(marks.ReadGroups().Find(other.Id)==null&&marks.ReadGroups().Find(album.Id).Files.Count==2,
                    "deleting one album leaves overlapping albums intact");
                fresh.Change(a,MarkField.Stars,5);
                Expect(marks.ReadGroups().Find(sub.Id).Files.Count==2,"rating a heart retains favorite groups");
                fresh.Change(a,MarkField.Favorite,0);
                Expect(marks.ReadGroups().Find(sub.Id).Files.Single()==b&&fresh.Get(a).Stars==5&&fresh.Get(a).Flag==-1,
                    "remove heart clears folder links even with extra flags");
                fresh.ChangeMany(new[]{a,b},MarkField.Favorite,0).GetAwaiter().GetResult();
                fresh.ChangeMany(new[]{a,b},MarkField.Favorite,1).GetAwaiter().GetResult();
                Expect(marks.ReadGroups().Find(sub.Id).Files.Count==0&&marks.ReadGroups().Find(favorites.Id).Files.Count==0&&
                    marks.ReadGroups().Find(album.Id).Files.Count==2,"batch unheart leaves albums, later heart does not restore old folder links");
                bool invalid=false;
                try{marks.ApplyGroups(new[]{a,@"\\share\pic.jpg"},new[]{new GroupEdit(album,false,false)}).GetAwaiter().GetResult();}
                catch(IOException){invalid=true;}
                Expect(invalid&&marks.ReadGroups().Find(album.Id).Files.Count==2,"foreign path cannot enter a group transaction");
                var batch=Enumerable.Range(0,1250).Select(n=>Path.Combine(dir,n+".png")).ToArray();
                fresh.ApplyGroups(batch,new[]{new GroupEdit(album,false,true),new GroupEdit(blue,false,true)}).GetAwaiter().GetResult();
                groups=marks.ReadGroups();
                Expect(groups.Find(album.Id).Files.Count==1252&&groups.CountLinks(batch)[blue.Id]==1250,"large selection avoids SQLite variable limit");
                Expect(File.GetLastWriteTimeUtc(a)==stamp&&File.ReadAllText(a)=="test original"&&!File.Exists(b),
                    "group editing never moves, creates or changes image files");
            }finally{
                File.Delete(a);File.Delete(db);Directory.Delete(dir);
            }
        }
    }
}
