using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Shijing {
    internal sealed partial class Viewer {
        private async Task WaitGroups(GroupKind kind,int count){
            await Until(()=>OnGroupShelf&&shelfKind==kind&&shelfGroups.Count==count&&
                (count==0||shelfTiles.Count>0&&shelfTiles.Values.All(t=>t.Group!=null&&t.Ready)),kind+" covers "+count);
            await Task.Delay(85);
        }
        private void GroupActionFor(string prefix,string name){
            int i=shelfGroups.FindIndex(g=>g.Name==name);
            if(i<0)throw new Exception("missing group "+name);
            InvokeChild(SourceButtons(ShelfCanvas).Single(b=>AutomationProperties.GetAutomationId(b)==prefix+i));
        }
        private void ChooseCategory(string name){
            var row=Get<StackPanel>("GroupList").Children.OfType<Button>().Single(b=>b.Tag is PhotoGroup&&((PhotoGroup)b.Tag).Name==name);
            InvokeChild(row);
        }
        private void NewChoice(string name){
            GroupBox.Text=name;
            Check(Get<Button>("NewGroup").IsEnabled,"name can be created "+name);Click("NewGroup");
        }
        private async Task CommitGroups(){
            Check(OrganizerOpen&&Get<Button>("SaveGroups").IsEnabled,"organizer has pending changes");
            Click("SaveGroups");await Until(()=>!organizerBusy,"commit categories");
            if(OrganizerOpen)throw new Exception("editor failure "+Get<TextBlock>("OrganizeStatus").Text);
            await Task.Delay(115);
        }
        private void CloseSampleLibrary(string path,string dir,PhotoMarks oldMarks,Preferences prior){
            if(OrganizerOpen)CloseOrganizer();
            if(IndexPanelOpen)CloseIndexPanel();
            ReturnHome();trackPlacesForTest=false;queuedPlace=null;placeTimer.Stop();
            marks=oldMarks;options=prior;options.Save();ApplyOptions();
            if(File.Exists(places.Database))File.Delete(places.Database);
            if(File.Exists(readerDatabase))File.Delete(readerDatabase);
            places.Load();collections=new CollectionBook();
            if(Path.GetDirectoryName(dir)==Path.GetFullPath(Path.GetDirectoryName(path))&&
                Path.GetFileName(dir).StartsWith("qa09-",StringComparison.Ordinal)&&
                (File.GetAttributes(dir)&FileAttributes.ReparsePoint)==0)Directory.Delete(dir,true);
        }
        internal async Task ExerciseGroups(string path){
            logFile=path;
            var dir=Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(path),"qa09-groups-"+Guid.NewGuid().ToString("N"))).FullName;
            var previous=marks;var prior=options;
            try{
                ReturnHome();options=new Preferences();options.Save();ApplyOptions();trackPlacesForTest=true;
                string db=Path.Combine(dir,"本地分类.sqlite3");marks=new PhotoMarks(db);
                win.Width=1200;win.Height=790;cardWidth=250;
                await Task.Delay(160);
                var samples=DemoFiles();
                string root=PhotoFolder(dir,"山间",samples[0],samples[1],samples[2]);
                string other=PhotoFolder(dir,"海岸",samples[3],samples[4],samples[8]);
                string art=PhotoFolder(dir,"灵感",samples[5],samples[6],samples[7]);
                string first=Path.Combine(root,"01.jpg"),second=Path.Combine(other,"01.jpg"),third=Path.Combine(root,"02.jpg");
                var initial=File.GetLastWriteTimeUtc(first);
                Click("WelcomeAlbums");await AwaitShelf(false,0);
                AddShelfItems(new[]{root,other,art},false);await AwaitShelf(false,3);
                Click("CustomAlbums");await WaitGroups(GroupKind.Album,0);
                Check(!File.Exists(db)&&monitor==null&&Get<StackPanel>("ShelfEmpty").IsVisible,"empty classifications are read-only without watchers");
                Click("ShelfAdd");GroupBox.Text="放弃";KeyDown(Key.Escape);
                Check(!OrganizerOpen&&!File.Exists(db)&&OnGroupShelf,"escape cancels creation");
                Click("ShelfEmptyAction");GroupBox.Text="日落色板";await CommitGroups();
                await WaitGroups(GroupKind.Album,1);GroupActionFor("OpenGroup","日落色板");
                Check(inGallery&&activeGroup.Name=="日落色板"&&galleryFiles.Count==0&&Get<Button>("ClearFilters").Content.ToString()=="添加图片",
                    "new empty custom album has add pictures action");
                Click("FindContent");
                Check(!SmartActive&&activeGroup!=null,"empty group never falls back to searching all indexed folders");
                Check(GroupDrop(new[]{first,second,first},Get<Grid>("GalleryHost"))&&editingFiles.Length==2&&groupEdits.Count==1,
                    "drop into an open custom album previews unique assignments");
                await CommitGroups();await Until(()=>GalleryReady(2),"photos added from distinct folders");
                Check(galleryFiles.Contains(first)&&galleryFiles.Contains(second)&&monitor==null,"same name in multiple directories, no filesystem watcher for virtual album");
                Click("AllMaterials");await Until(()=>GalleryReady(9)&&galleryCards.ContainsKey(first)&&galleryCards.ContainsKey(second),"materials");
                ClickPhoto(first,true,ModifierKeys.None);ClickPhoto(second,true,ModifierKeys.None);
                ClickPhoto(third,true,ModifierKeys.None);
                ContextClick(galleryCards[first].Root);RunAction("MenuOrganize");
                Check(editingFiles.Length==3&&Hits(collections.Groups.Single())==2&&groupEdits.Count==0,"right-click selection preserves mixed membership");
                NewChoice("旅行手记");Click("EditTag");NewChoice("水面");NewChoice("自然光");Click("EditFavorite");NewChoice("桌面壁纸");
                Check(groupEdits.Count==4&&draftGroups.Count==4,"edits survive a change of tab");
                Click("EditTag");await Task.Delay(100);Snapshot("organize-multiple");
                win.Width=690;win.Height=440;await Task.Delay(150);
                AssertInside("OrganizePanel","OrganizeShade");AssertInside("NewGroup","OrganizePanel");
                AssertInside("SaveGroups","OrganizePanel");AssertInside("GroupListScroll","OrganizePanel");
                Snapshot("organize-small");
                win.Width=1200;win.Height=790;await Task.Delay(140);
                await CommitGroups();await Until(()=>GalleryReady(9),"updated tags on thumbnails");
                Check(picks.Count==3&&picks.All(f=>marks.Get(f).Favorite)&&collections.Groups.Single(g=>g.Name=="日落色板").Files.Count==2,
                    "assignments preserve selection and unchanged mixed states, favorite group adds hearts");
                Click("ClearPicks");
                SearchBox.Text="水面";await Until(()=>GalleryReady(3),"find by tag");
                Check(galleryFiles.Contains(first)&&galleryFiles.Contains(second)&&galleryFiles.Contains(third),"tag search matches non-filename tag across folders");
                SearchBox.Text="#自然光 #水面";await Until(()=>!searchTimer.IsEnabled,"find by two tags");
                Check(galleryFiles.Count==3,"exact tag intersection");
                Show("Tip",false);Snapshot("group-tag-search");
                SearchBox.Text="#水面 01";await Until(()=>GalleryReady(2),"mix filename and tags");
                Check(galleryFiles.All(f=>Path.GetFileName(f)=="01.jpg"),"combine a tag with a filename fragment");
                SearchBox.Text="#自然";await Until(()=>galleryFiles.Count==0,"exact tag prefix refused");
                Click("FindContent");Check(!SmartActive,"no fallback to other pictures for unmatched exact tags");
                Click("ClearSearch");await Until(()=>GalleryReady(9),"clear tag");
                ClickPhoto(first,true,ModifierKeys.None);Click("OrganizePicks");
                ChooseCategory("日落色板");Click("EditTag");ChooseCategory("水面");Click("CancelGroups");
                Check(!OrganizerOpen&&marks.ReadGroups().Groups.Single(g=>g.Name=="水面").Files.Count==3,"cancel leaves saved links intact");
                Click("OrganizePicks");Click("EditTag");ChooseCategory("水面");await CommitGroups();
                Check(collections.TagLine(first)=="#自然光"&&collections.TagLine(second).Contains("#水面"),"single selection can remove just one tag");
                Click("ClearPicks");Click("AllFavorites");await Until(()=>GalleryReady(3),"hearts");
                Click("GalleryExtra");await WaitGroups(GroupKind.Favorite,1);
                GroupActionFor("OpenGroup","桌面壁纸");await Until(()=>GalleryReady(3),"favorite folder");
                ClickPhoto(second,true,ModifierKeys.None);Click("OrganizePicks");
                Check(editorKind==GroupKind.Favorite,"organizing while viewing a favorite folder opens the relevant tab");
                Click("CancelGroups");
                ContextClick(galleryCards[second].Root);RunAction("LeaveGroup");
                Check(Get<Button>("SaveGroups").Content.ToString()=="确认移出","right-click shortcut removes only membership after confirmation");
                await CommitGroups();await Until(()=>GalleryReady(2),"removal of membership");
                Check(marks.Get(second).Favorite&&!galleryFiles.Contains(second)&&picks.Count==0,"remove from folder keeps heart, selection pruned");
                ChangeMark(first,MarkField.Favorite,0);await Until(()=>GalleryReady(1),"unfavorite removes from folder");
                Check(galleryFiles.Single()==third&&marks.Get(third).Favorite,"unheart affects only selected favorite");
                Click("AllFavorites");Click("ToggleFilters");Click("FilterUngrouped");
                await Until(()=>GalleryReady(1)&&galleryFiles[0]==second,"ungrouped heart");
                Check(!galleryFiles.Contains(third),"favorite classification filter excludes grouped hearts");
                Click("GroupPhotos");await Until(()=>GalleryReady(1)&&galleryFiles[0]==third,"back to current folder");
                KeyDown(Key.Escape);await WaitGroups(GroupKind.Favorite,1);
                GroupActionFor("GroupOptions","桌面壁纸");RunAction("GroupDelete");
                Check(OrganizerOpen&&Get<Button>("SaveGroups").Content.ToString()=="确认删除","deletion confirmation");
                await CommitGroups();await WaitGroups(GroupKind.Favorite,0);
                Check(marks.Get(third).Favorite&&marks.Get(second).Favorite&&File.Exists(third),"deleting a folder retains photos and hearts");

                Click("MyTags");await WaitGroups(GroupKind.Tag,2);
                ShelfSearchBox.Text="水";await WaitGroups(GroupKind.Tag,1);
                GroupActionFor("GroupOptions","水面");RunAction("GroupRename");
                GroupBox.Text="自然光";Click("SaveGroups");await Until(()=>!organizerBusy,"name conflict");
                Check(OrganizerOpen&&Get<TextBlock>("OrganizeStatus").Text.Contains("同名"),"duplicate title shows recoverable conflict");
                GroupBox.Text="湖水";await CommitGroups();await WaitGroups(GroupKind.Tag,2);
                GroupActionFor("OpenGroup","湖水");await Until(()=>GalleryReady(2),"renamed tag");
                Check(!galleryFiles.Contains(first)&&galleryFiles.Contains(second)&&albumTitle=="#湖水","tag rename keeps its photos");
                ViewFile(second);await AwaitPicture(second);ContextClick(Get<Canvas>("Surface"));RunAction("MenuOrganize");
                Check(OrganizerOpen&&editingFiles.Single()==second&&editorKind==GroupKind.Tag,"organize a single photo from viewer");
                Click("EditAlbum");NewChoice("壁纸精选");await CommitGroups();
                KeyDown(Key.Escape);await Until(()=>GalleryReady(2),"back from image to tag");
                KeyDown(Key.Escape);await WaitGroups(GroupKind.Tag,2);
                Click("CustomAlbums");await WaitGroups(GroupKind.Album,3);
                var currentTile=shelfTiles.Values.Single(t=>t.Group.Name=="壁纸精选");
                Check(GroupDrop(new[]{Path.Combine(art,"01.jpg"),Path.Combine(art,"02.jpg"),Path.Combine(art,"03.jpg")},currentTile.Root),
                    "drop on saved group cover");
                await CommitGroups();await WaitGroups(GroupKind.Album,3);
                ShelfMessage(null);Snapshot("group-covers");
                Click("MosaicCover");await WaitGroups(GroupKind.Album,3);
                Check(shelfTiles.Values.Single(t=>t.Group.Name=="壁纸精选").Preview.Images.Count==3,"custom albums support mosaic covers");
                Click("MyTags");await WaitGroups(GroupKind.Tag,2);
                Check(options.Mosaic&&shelfTiles.Values.All(t=>t.Preview.Mosaic),"tag covers share mosaic setting");
                Click("CustomAlbums");await WaitGroups(GroupKind.Album,3);
                Click("LargeCover");await WaitGroups(GroupKind.Album,3);
                Check(shelfTiles.Values.All(t=>t.Art.Children.Count==1),"custom covers switch back to a single photo");
                win.Width=690;win.Height=440;await Task.Delay(190);
                AssertInside("ShelfAdd","ShelfHost");AssertInside("FavoriteFolders","ShelfHost");
                AssertInside("ShelfRefresh","ShelfHost");Snapshot("group-covers-small");
                GroupActionFor("OpenGroup","壁纸精选");await Until(()=>GalleryReady(4),"album at minimum width");
                Click("PickMode");Click("PickAll");await Task.Delay(80);
                AssertInside("OrganizePicks","GalleryHost");AssertInside("ComparePicks","GalleryHost");
                AssertInside("GalleryExtra","GalleryHost");AssertInside("GalleryHeading","GalleryHost");Snapshot("group-view-small");
                win.Width=1200;win.Height=790;await Task.Delay(150);
                Click("ClearPicks");Click("PickMode");Click("FindContent");await Task.Delay(100);
                Check(SmartActive&&results.BaseRange=="壁纸精选"&&results.BaseScope.Count==4&&results.IndexRoot==null,
                    "smart search starts inside virtual collection");
                KeyDown(Key.Escape);await Until(()=>GalleryReady(4),"back after smart search");
                KeyDown(Key.Escape);await WaitGroups(GroupKind.Album,3);
                Click("GoHome");marks=new PhotoMarks(db);
                Check(CleanHome()&&!OrganizerOpen&&monitor==null,"collections not exposed on home");
                Click("WelcomeAlbums");await AwaitShelf(false,3);
                Check(!OnGroupShelf&&!shelfBooks&&places.Books.Count==0&&places.Albums.Count==3,"folder covers still default and reading history independent");
                Click("CustomAlbums");await WaitGroups(GroupKind.Album,3);
                GroupActionFor("OpenGroup","旅行手记");await Until(()=>GalleryReady(3),"reopen links");
                Check(File.GetLastWriteTimeUtc(first)==initial&&galleryFiles.Count(f=>Path.GetFileName(f)=="01.jpg")==2,
                    "persisted across restart, original image timestamps untouched");
                string outside=PhotoFolder(dir,"未收录目录",samples[9],samples[10]);
                string selected=Path.Combine(outside,"01.jpg"),notSelected=Path.Combine(outside,"02.jpg");
                AddGroupFiles(activeGroup,new[]{selected});await CommitGroups();
                Click("AllMaterials");await Until(()=>GalleryReady(10),"folder and virtual assets together");
                Check(galleryFiles.Contains(selected)&&!galleryFiles.Contains(notSelected)&&places.Albums.Count==3,
                    "All Materials includes manually linked image, not its siblings");
                KeyDown(Key.F5);await Until(()=>Get<TextBlock>("TipText").Text.Contains("已刷新"),"refresh mixed sources");
                Check(galleryFiles.Count==10&&galleryFiles.Contains(selected),"watcher retains linked-only photos");
            }finally{CloseSampleLibrary(path,dir,previous,prior);}
        }
    }
}
