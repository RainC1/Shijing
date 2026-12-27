using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal sealed partial class Viewer {
        private static string MakeCard(string dir,string name,int width,int height,int number){
            string f=Path.Combine(dir,name+".png");
            File.WriteAllBytes(f,ReaderFixtures.Png(ReaderFixtures.Card(width,height,number)));
            return f;
        }
        private void AssertInside(string id,string host){
            var control=Get<FrameworkElement>(id);
            var parent=Get<FrameworkElement>(host);
            var rect=control.TransformToAncestor(parent).TransformBounds(new Rect(control.RenderSize));
            Check(control.IsVisible&&rect.Left>=-.5&&rect.Right<=parent.ActualWidth+.5&&rect.Top>=-.5&&
                rect.Bottom<=parent.ActualHeight+.5&&rect.Width>12,id+" inside "+host);
        }
        private async Task WithSort(int column,int count){
            Click("SortPhotos");RunAction("SortBy"+column);
            await Until(()=>sortRequest==null&&options.GallerySort==column&&GalleryReady(count),"finish sorting "+column);
        }
        private async Task CheckLibrarySort(string dir){
            string first=MakeCard(dir,"图 1",220,160,1),second=MakeCard(dir,"图 2",750,480,3),last=MakeCard(dir,"图 10",180,210,10);
            File.SetLastWriteTimeUtc(first,new DateTime(2023,8,1,0,0,0,DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(second,new DateTime(2024,8,1,0,0,0,DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(last,new DateTime(2025,8,1,0,0,0,DateTimeKind.Utc));
            Open(new[]{first});await AwaitPicture(first);KeyDown(Key.G);await Until(()=>GalleryReady(3),"sort directory");
            ClickPhoto(first,true,ModifierKeys.None);
            await WithSort(1,3);
            Check(galleryFiles.SequenceEqual(new[]{first,second,last}),"numeric filename order in ordinary folder");
            Click("SortPhotos");RunAction("SortDescending");
            await Until(()=>sortRequest==null&&galleryFiles[0]==last,"descending name order");
            Check(Preferences.Load().Descending&&Preferences.Load().GallerySort==1,"sort direction saved");
            await WithSort(2,3);
            Check(galleryFiles.SequenceEqual(new[]{last,second,first}),"newest modified first");
            await WithSort(3,3);
            Check(galleryFiles.Select(f=>new FileInfo(f).Length).SequenceEqual(galleryFiles.Select(f=>new FileInfo(f).Length).OrderByDescending(x=>x)),
                "sort by bytes descending");
            await WithSort(4,3);
            Check(galleryFiles.SequenceEqual(new[]{second,last,first})&&picks.SequenceEqual(new[]{first}),
                "pixel count order is independent of file length, retains picks");
            Check(groupFiles.SequenceEqual(new[]{first,second,last}),"sorting does not change the original resume list");
            Click("SortPhotos");RunAction("SortAscending");
            await Until(()=>sortRequest==null&&galleryFiles[0]==first,"ascending resolution");
            Click("SortPhotos");RunAction("SortBy2");Click("SortPhotos");RunAction("SortBy0");
            await Task.Delay(250);
            Check(options.GallerySort==0&&galleryFiles.SequenceEqual(groupFiles),"superseded sorts cannot replace reset order");
            var fourth=MakeCard(dir,"图 5",555,350,4);
            KeyDown(Key.F5);await Until(()=>GalleryReady(4)&&galleryFiles.Contains(fourth),"F5 discovers file");
            Check(picks.SequenceEqual(new[]{first}),"refresh preserves multi-selection");
            File.Delete(fourth);await Until(()=>GalleryReady(3)&&!galleryFiles.Contains(fourth),"watch ordinary folder after manual scan");
            Click("GoHome");
        }
        private async Task CheckSelectionTools(){
            var set=galleryFiles.ToList();
            ClickPhoto(set[1],false,ModifierKeys.Control);
            ClickPhoto(set[4],false,ModifierKeys.Shift);
            Check(picks.SequenceEqual(set.Skip(1).Take(4)),"shift selects a contiguous range");
            ClickPhoto(set[8],true,ModifierKeys.None);
            ClickPhoto(set[10],false,ModifierKeys.Control|ModifierKeys.Shift);
            Check(picks.Count==7&&picks.Last()==set[10],"ctrl shift adds a second range");
            Click("ClearPicks");Click("PickMode");ClickPhoto(set[2],false,ModifierKeys.None);
            Check(inGallery&&picks.Count==1&&pickMode,"multi-select mode keeps plain clicks in gallery");
            Check(galleryCards.Values.All(tile=>tile.Pick.IsVisible),"unselected tiles expose checkboxes in selection mode");
            Click("PickMode");Click("ClearPicks");
            await Until(()=>galleryLayout.Slots.Count==galleryFiles.Count,"layout available");
            var first=galleryLayout.Slots[0];var third=galleryLayout.Slots[2];
            BeginMarquee(new Point(first.Left+8,first.Top+7),false);
            SweepTo(new Point(third.Left+12,third.Top+25));
            Check(picks.SequenceEqual(set.Take(3))&&Get<Border>("SelectionRect").IsVisible,"marquee uses layout rectangles");
            FinishMarquee(false);
            BeginMarquee(new Point(first.Left+4,first.Top+6),false);
            SweepTo(new Point(first.Left+15,first.Top+27));KeyDown(Key.Escape);
            Check(!marquee&&picks.SequenceEqual(set.Take(3)),"escape cancels marquee and restores ordered selection");
            Click("PickAll");
            Check(picks.SequenceEqual(set)&&picks.Count>9&&!Get<Button>("ComparePicks").IsEnabled,"select every visible and offscreen item");
            KeyDown(Key.C);Check(!Comparing&&inGallery,"keyboard respects nine pane cap");
            Click("CopyPicks");
            Check(testClipboard.GetFileDropList().Cast<string>().SequenceEqual(set),"OLE copy all selected files in order");
            Click("BatchPicks");RunAction("BatchHeart");await Until(()=>!batchMarking,"batch heart");
            Check(set.All(p=>marks.Get(p).Favorite),"batch assigns favorites");
            Click("BatchPicks");RunAction("BatchStar4");await Until(()=>!batchMarking,"batch rating");
            Click("BatchPicks");RunAction("BatchKeep");await Until(()=>!batchMarking,"batch flag");
            Check(set.All(p=>marks.Get(p).Favorite&&marks.Get(p).Stars==4&&marks.Get(p).Flag==1),"independent bulk rating, heart and flag");
            Click("ToggleFilters");Click("FilterKeep");Click("StarsFilter");RunAction("Minimum4");
            Check(galleryFiles.SequenceEqual(set)&&Get<StackPanel>("GalleryFilters").IsVisible,"filter controls and ordered picks");
            await Until(()=>!tipTimer.IsEnabled,"clear batch hint");Snapshot("library-batch");
            Click("BatchPicks");RunAction("BatchRemoveHeart");await Until(()=>!batchMarking,"batch unheart");
            Check(set.All(p=>!marks.Get(p).Favorite&&marks.Get(p).Stars==4&&marks.Get(p).Flag==1&&File.Exists(p)),
                "unfavorite retains files and other metadata");
            win.Width=690;win.Height=440;await Task.Delay(210);
            AssertInside("ComparePicks","GalleryHost");AssertInside("BatchPicks","GalleryHost");
            AssertInside("GalleryRefresh","GalleryHost");AssertInside("GalleryHeading","GalleryHost");
            AssertInside("ResetMarksFilter","GalleryHost");AssertInside("NavBooks","LibraryNav");
            Snapshot("library-batch-small");
            Check(Get<Border>("LibraryNav").ActualWidth==58&&!options.Compact,"small windows default to icons without losing preference");
            KeyDown(Key.F4);await Task.Delay(80);
            Check(navOverlay&&Get<Border>("LibraryNav").ActualWidth==178&&Get<Grid>("GalleryHost").Margin.Left==58,"narrow window uses overlay");
            KeyDown(Key.Escape);Check(!navOverlay&&inGallery,"esc closes only sidebar overlay");
            win.Width=1200;win.Height=790;await Task.Delay(180);
            Click("ResetMarksFilter");Click("ToggleFilters");Click("ClearPicks");
            Check(!filtersOpen&&starMinimum==0&&galleryFilter==0&&picks.Count==0,"reset filters and selection");
        }
        internal async Task ExerciseLibrary(string path){
            logFile=path;
            var dir=Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(path),"library-08-"+Guid.NewGuid().ToString("N"))).FullName;
            var oldMarks=marks;
            var prior=options;
            try{
                ReturnHome();options=new Preferences();options.Save();ApplyOptions();
                marks=new PhotoMarks(Path.Combine(dir,"标记.db"));
                win.Width=1200;win.Height=790;
                await Task.Delay(170);
                Check(CleanHome()&&!Get<Border>("LibraryNav").IsVisible&&monitor==null,"no sidebar or folder observation on clean home");
                var shots=DemoFiles();
                var root=PhotoFolder(dir,"旅途",shots[0],shots[1]);
                var a=PhotoFolder(root,"海岸",shots[3],shots[4],shots[6],shots[7],shots[1],shots[12]);
                var b=PhotoFolder(root,"山间",shots[2],shots[5],shots[11],shots[10]);
                var same=Path.Combine(b,"01.jpg");
                var hidden=PhotoFolder(root,"临时图片",shots[9]);
                File.SetAttributes(hidden,File.GetAttributes(hidden)|FileAttributes.Hidden);
                trackPlacesForTest=true;
                Click("WelcomeAlbums");await AwaitShelf(false,0);
                Check(Get<Border>("LibraryNav").IsVisible&&Get<Border>("LibraryNav").ActualWidth==178,"rail on album page");
                Click("ShelfAdd");PasteTestPath(root);
                var include=Get<CheckBox>("AlbumChildren");
                Check(include.IsVisible&&include.IsChecked==false,"nested folders opt in");
                include.IsChecked=true;PathBox.Clear();Snapshot("library-add-tree");PathBox.Text=root;
                Click("SubmitFolder");await AwaitShelf(false,1);
                var entry=places.Albums.Single();
                Check(entry.Recursive&&entry.Photos(CancellationToken.None).Count==12,"visible nested files collected, hidden child skipped");
                Check(previewStore.Writes>0&&previewStore.Size>0,"thumbnail store accepts cover pictures");
                ShelfAction("OpenShelf",root);await Until(()=>GalleryReady(12),"combined album");
                Check(galleryFiles.Contains(same)&&galleryFiles.Count(f=>Path.GetFileName(f)=="01.jpg")==3,"equal names from different folders preserved");
                Click("ToggleSidebar");await Task.Delay(170);Snapshot("library-icons");
                Check(Preferences.Load().Compact&&Get<Border>("LibraryNav").ActualWidth==58&&Get<Button>("FindContent").IsVisible,"rail state saved, collapsed tools remain");
                KeyDown(Key.F4);await Task.Delay(150);
                Check(!Preferences.Load().Compact&&galleryFiles.Count==12,"F4 expands sidebar without losing context");
                ViewFile(same);await AwaitPicture(same);
                Check(!Get<Border>("LibraryNav").IsVisible&&monitor==null,"viewer hides library and pauses observation");
                Click("GoHome");Click("WelcomeAlbums");await AwaitShelf(false,1);
                Check(places.Albums.Single().Relative==@"山间\01.jpg","child photo saved to parent only");
                ShelfAction("ResumeShelf",root);await AwaitPicture(same);
                Check(paths.Count==12&&current==same,"resume nested photo with duplicate name");
                KeyDown(Key.B);await WaitForReading("nested photo opens its chapter");
                Check(readerBook.Pages.Count==4&&!Get<Border>("LibraryNav").IsVisible,"reading stays in physical chapter without sidebar");
                Click("ReaderLibrary");await AwaitShelf(true,1);
                Check(places.Books[0].Location==b,"book position independent from combined parent");
                Click("GalleryAlbums");await AwaitShelf(false,1);
                ShelfAction("ChildrenShelf",root);await AwaitShelf(false,1);
                Check(!places.Albums.Single().Recursive&&places.Albums[0].Photos(CancellationToken.None).Count==2,"switch to current folder on cover");
                AlbumContext(places.Albums[0],new Point(430,220));RunAction("AlbumTree");await AwaitShelf(false,1);
                Check(places.Albums.Single().Recursive,"right click can restore recursion");
                AddShelfItems(new[]{a},false);await AwaitShelf(false,2);
                Click("AllMaterials");await Until(()=>GalleryReady(12),"aggregate overlapping trees");
                Check(galleryFiles.Distinct(StringComparer.OrdinalIgnoreCase).Count()==12,"overlapping albums merged by full path");
                Click("SortPhotos");await Task.Delay(120);Snapshot("library-sort");KeyDown(Key.Escape);
                Check(!quickOpen&&inGallery,"escape dismisses sorting without leaving gallery");
                await CheckSelectionTools();
                await CheckLibraryChanges(dir,root,a,b,same);
                await CheckPreviewOptions(dir);
                trackPlacesForTest=false;
                await CheckLibrarySort(Directory.CreateDirectory(Path.Combine(dir,"排序")).FullName);
                Check(monitor==null&&!monitorTick.IsEnabled,"home stops all observers");
            }finally{
                ReturnHome();trackPlacesForTest=false;queuedPlace=null;placeTimer.Stop();
                marks=oldMarks;options=prior;options.Save();ApplyOptions();
                if(File.Exists(places.Database))File.Delete(places.Database);
                if(File.Exists(readerDatabase))File.Delete(readerDatabase);
                if(Path.GetDirectoryName(dir)==Path.GetFullPath(Path.GetDirectoryName(path))&&
                    Path.GetFileName(dir).StartsWith("library-08-",StringComparison.Ordinal)&&
                    (File.GetAttributes(dir)&FileAttributes.ReparsePoint)==0)Directory.Delete(dir,true);
            }
        }
    }
}
