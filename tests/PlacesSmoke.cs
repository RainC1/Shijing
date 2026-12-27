using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal sealed partial class Viewer {
        private void ShelfAction(string prefix,string location){
            int at=shelfItems.FindIndex(p=>p.Location==location);
            if(at<0)throw new Exception("Missing shelf item "+Path.GetFileName(location));
            string command=prefix=="PinShelf"?(shelfBooks?"BookPin":"AlbumPin"):prefix=="ChildrenShelf"?"AlbumTree":
                prefix=="RemoveShelf"?(shelfBooks?"BookUnlink":"AlbumUnlink"):null;
            var button=SourceButtons(ShelfCanvas).Single(b=>AutomationProperties.GetAutomationId(b)==(command==null?prefix:"ShelfOptions")+at);
            if(!button.IsEnabled)throw new Exception("disabled "+prefix+at);
            InvokeChild(button);
            if(command!=null)RunAction(command);
        }
        private async Task AwaitShelf(bool books,int count){
            await Until(()=>shelfOpen&&shelfBooks==books&&shelfItems.Count==count&&pathScan==null&&
                (count==0||shelfTiles.Count>0&&shelfTiles.Values.All(t=>t.Ready)),
                (books?"books ":"albums ")+count);
            await Task.Delay(125);
        }
        private async Task AwaitPicture(string file){
            await Until(()=>current==file&&picture!=null&&pending==null&&!collectingFolder&&!Reading&&!PathOpen,
                "photo "+Path.GetFileName(file));
        }
        private void CheckShelfBounds(string control,string label){
            var item=Get<FrameworkElement>(control);
            var frame=Get<Border>("Frame");
            frame.UpdateLayout();
            var rect=item.TransformToAncestor(frame).TransformBounds(new Rect(item.RenderSize));
            Check(item.IsVisible&&rect.Top>=0&&rect.Left>=0&&rect.Right<=frame.ActualWidth+.5&&
                  rect.Bottom<=frame.ActualHeight+.5&&rect.Width>15&&rect.Height>15,label);
        }
        private static string PhotoFolder(string dir,string name,params string[] files){
            var location=Directory.CreateDirectory(Path.Combine(dir,name)).FullName;
            for(int i=0;i<files.Length;i++)File.Copy(files[i],Path.Combine(location,(i+1).ToString("00")+".jpg"));
            return location;
        }
        private static void ShelfSamples(string comic,string tiff,string zip){
            var token=System.Threading.CancellationToken.None;
            using(var pages=ReaderBook.FromArchive(comic,token)){
                var scans=new TiffBitmapEncoder{Compression=TiffCompressOption.Lzw};
                foreach(int n in new[]{4,5,6})scans.Frames.Add(BitmapFrame.Create(pages.DecodePage(n,600,token).Bitmap));
                using(var stream=File.Create(tiff))scans.Save(stream);
                using(var stream=File.Create(zip))
                using(var archive=new ZipArchive(stream,ZipArchiveMode.Create)){
                    for(int i=1;i<5;i++)ReaderFixtures.Add(archive,i+".png",ReaderFixtures.Png(pages.DecodePage(i,650,token).Bitmap));
                }
            }
        }
        private bool CleanHome(){
            return AtHome&&picture==null&&current==null&&pending==null&&shelfTiles.Count==0&&
                Get<TextBlock>("NameBar").Text==""&&win.FindName("HomeResume")==null&&win.FindName("HomePlaces")==null&&
                !Get<Grid>("ShelfHost").IsVisible&&!Get<Grid>("GalleryHost").IsVisible&&
                Get<Button>("WelcomeAlbums").IsVisible&&Get<Button>("WelcomeBooks").IsVisible;
        }
        internal async Task ExercisePlaces(string path){
            logFile=path;trackPlacesForTest=true;
            var dir=Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(path),"相册体验-"+Guid.NewGuid().ToString("N").Substring(0,8))).FullName;
            var savedMarks=marks;
            var oldOptions=options;
            options=new Preferences();ApplyOptions();
            string library=Path.Combine(dir,"测试收藏.db");
            marks=new PhotoMarks(library);
            win.Width=1200;win.Height=790;
            try{
                var shots=DemoFiles();
                if(shots.Length<12)throw new Exception("Need Windows wallpapers");
                var lake=PhotoFolder(dir,"湖光山色",shots[0],shots[1],shots[2],shots[3]);
                var hills=PhotoFolder(dir,"蓝色星球",shots[6],shots[8],shots[4]);
                var ribbons=PhotoFolder(dir,"色彩练习",shots[4],shots[9],shots[5]);
                var walks=PhotoFolder(dir,"形与色",shots[10],shots[11]);
                var waves=PhotoFolder(dir,"海边日记",shots[12],shots[0],shots[6]);
                var light=PhotoFolder(dir,"光影收藏",shots[5],shots[7],shots[8]);
                var one=Path.Combine(lake,"01.jpg");var two=Path.Combine(lake,"02.jpg");var three=Path.Combine(lake,"03.jpg");
                var comic=Path.Combine(dir,"月光邮局.cbz");ReaderSample.Write(comic);
                var tiff=Path.Combine(dir,"清晨的来信.tiff");
                var zip=Path.Combine(dir,"星夜投递员.zip");ShelfSamples(comic,tiff,zip);
                Click("GoHome");StartViewer(new string[0]);await Task.Delay(140);
                Check(CleanHome()&&!File.Exists(places.Database),"fresh home is clean and contains only entry points");
                Click("Gallery");await AwaitShelf(false,0);
                Check(Get<StackPanel>("ShelfEmpty").IsVisible,"first gallery opens empty albums, never a file dialog");
                Snapshot("shelf-empty");Click("Reader");await AwaitShelf(true,0);
                Check(Get<Button>("ShelfEmptyAction").IsVisible,"empty reader opens bookshelf");
                Click("Reader");Check(CleanHome(),"return home closes shelf");
                Click("Demo");await Until(()=>picture!=null&&current==shots[0],"demo");
                FlushPlaces();Check(!File.Exists(places.Database),"demo is never enrolled automatically");
                Open(new[]{one,two});await AwaitPicture(one);FlushPlaces();
                Check(!File.Exists(places.Database),"multi-selection never adds unrelated photo folders");
                Click("GoHome");Click("ChooseFolder");PasteTestPath("\""+lake+"\"");Click("SubmitFolder");await AwaitPicture(one);
                KeyDown(Key.Right);await AwaitPicture(two);
                Click("GoHome");StartViewer(new string[0]);await Task.Delay(100);
                Check(CleanHome()&&File.Exists(places.Database),"normal launch never presents folder names or a previous image");
                Snapshot("shelf-home");KeyDown(Key.G);await AwaitShelf(false,1);
                Check(places.Albums.Single().Number==2&&places.Albums.Single().Leaf=="02.jpg"&&places.Books.Count==0,
                    "gallery remembers last successful photo separately from books");
                Check(shelfTiles[0].Art.Children.Count==1&&shelfTiles[0].Preview.Images.Count==1,
                    "default single cover only decodes one image");
                Click("MosaicCover");await AwaitShelf(false,1);
                Check(shelfTiles[0].Art.Children.Count==2&&shelfTiles[0].Preview.Images.Count==3,"album mosaic uses real folder pictures");
                Click("LargeCover");await AwaitShelf(false,1);
                ShelfAction("OpenShelf",lake);await Until(()=>GalleryReady(4),"open album grid");
                Check(galleryFromShelf&&galleryCursor==two&&galleryFiles.SequenceEqual(new[]{one,two,three,Path.Combine(lake,"04.jpg")}),
                    "open cover to see all photos with previous photo highlighted");
                ViewFile(three);await AwaitPicture(three);KeyDown(Key.H);
                Check(marks.Get(three).Favorite,"favorite in an album");
                KeyDown(Key.Escape);await Until(()=>GalleryReady(4),"return from picture");
                KeyDown(Key.Escape);await AwaitShelf(false,1);
                Check(places.Albums[0].Number==3,"returning from the gallery preserves the selected photo");
                File.Copy(shots[3],Path.Combine(lake,"00.jpg"));
                ShelfAction("ResumeShelf",lake);await AwaitPicture(three);
                Check(index==3&&paths.Count==5,"continue by filename after another file is inserted earlier");
                Click("GoHome");KeyDown(Key.G);await AwaitShelf(false,1);
                ShelfAction("PinShelf",lake);await AwaitShelf(false,1);
                Check(places.Albums.Single().Pinned,"pin album in gallery");
                Click("ShelfAdd");PasteTestPath("\""+hills+"\"");Click("SubmitFolder");await AwaitShelf(false,2);
                Check(!PathOpen&&places.Albums.Any(x=>x.Location==hills&&x.Manual),"add pasted folder without opening the first picture");
                AddShelfItems(new[]{light,walks,ribbons,waves,hills,hills},false);await AwaitShelf(false,6);
                Check(places.Albums.Count==6&&places.Albums[0].Pinned,"batch add deduplicates and preserves pin order");
                await CheckAppearance(lake);
                Snapshot("shelf-albums");Click("ShelfSort");await AwaitShelf(false,6);
                Check(shelfItems[0].Location==lake,"name ordering keeps pins first");
                Click("ShelfSort");ShelfSearchBox.Text="蓝色";await AwaitShelf(false,1);
                Check(shelfItems[0].Location==hills,"search album by Chinese folder name");
                Click("ClearShelfSearch");await AwaitShelf(false,6);
                Click("AllMaterials");await Until(()=>GalleryReady(19),"all materials");
                Check(galleryFiles.Distinct(StringComparer.OrdinalIgnoreCase).Count()==19&&galleryFiles.Contains(three),
                    "aggregate material grid includes every file once despite same names");
                Snapshot("shelf-materials");Click("GalleryAlbums");await AwaitShelf(false,6);
                Click("AllFavorites");await Until(()=>GalleryReady(1),"favorites from shelf");
                Check(galleryFiles[0]==three,"favorites accessible from albums");
                Click("Gallery");await AwaitShelf(false,6);
                ShelfAction("ResumeShelf",lake);await AwaitPicture(three);
                KeyDown(Key.B);await WaitForReading("album into reading");
                Click("ReaderSingle");GoReading(2);await WaitForReading("folder third page");Click("ReaderMark");
                Click("ReaderLibrary");await AwaitShelf(true,1);
                Check(places.Books.Single().Location==lake&&places.Books.Single().Number==3&&places.Albums.First().Number==4,
                    "same folder in both sections has independent positions");
                Click("ShelfAdd");PasteTestPath(comic);Click("SubmitFolder");await AwaitShelf(true,2);
                ShelfAction("OpenShelf",comic);await WaitForReading("open added comic");
                Click("ReaderSingle");GoReading(3);await WaitForReading("fourth comic page");Click("ReaderMark");
                KeyDown(Key.Escape);await AwaitShelf(true,2);
                Check(places.Books.First().Location==comic&&places.Books[0].Number==4,"return to bookshelf after reading comic");
                ShelfAction("PinShelf",comic);await AwaitShelf(true,2);
                AddShelfItems(new[]{zip,tiff,waves,walks,hills},false);await AwaitShelf(true,7);
                Check(places.Books.Count==7&&places.Albums.Count==6&&places.Books[0].Pinned,"books and albums are independent");
                Snapshot("shelf-books");
                Check(!Get<Border>("CoverPicker").IsVisible&&shelfTiles[0].Art.Children.Count==1,"reading keeps portrait covers");
                KeyDown(Key.V);
                Check(!options.Mosaic,"album shortcut ignored on the bookshelf");
                Click("BooksArchives");await AwaitShelf(true,2);
                Check(shelfItems.All(x=>x.Kind==PlaceKind.Comic),"archive filter includes ZIP and CBZ");
                Click("BooksTiff");await AwaitShelf(true,1);
                ShelfAction("OpenShelf",tiff);await WaitForReading("open TIFF book");
                GoReading(1);await WaitForReading("TIFF second page");Click("Reader");await AwaitShelf(true,1);
                Check(places.Books.Single(x=>x.Location==tiff).Number==2,"TIFF page progress on shelf");
                Click("BooksAll");await AwaitShelf(true,7);
                ShelfAction("OpenShelf",comic);await WaitForReading("continue book from shelf");
                Check(readerPage==3&&readerHistory.Bookmarks.ContainsKey(3)&&readerOptions.Mode==ReadingMode.Single,
                    "reopening a book restores layout, page and bookmark");
                Click("GoHome");StartViewer(new string[0]);await Task.Delay(75);Check(CleanHome(),"no shelf covers or links on home after reading");
                KeyDown(Key.B);await AwaitShelf(true,7);
                await CheckShelfManagement(lake,hills,comic,three,library,dir);
            }finally{
                CancelHomeLookup();CancelReaderOpen();if(Reading)ReleaseReader();CloseShelf();
                marks=savedMarks;trackPlacesForTest=false;placeTimer.Stop();queuedPlace=null;
                options=oldOptions;ApplyOptions();options.Save();
                if(File.Exists(places.Database))File.Delete(places.Database);
                if(File.Exists(readerDatabase))File.Delete(readerDatabase);
                if(Path.GetDirectoryName(Path.GetFullPath(dir))==Path.GetFullPath(Path.GetDirectoryName(path))&&
                        Path.GetFileName(dir).StartsWith("相册体验-",StringComparison.Ordinal)&&
                        (File.GetAttributes(dir)&FileAttributes.ReparsePoint)==0)Directory.Delete(dir,true);
            }
        }
        private async Task CheckShelfManagement(string lake,string hills,string comic,string three,string library,string dir){
            win.Width=690;win.Height=440;await Task.Delay(180);
            ShelfSearchBox.Text="湖光";await AwaitShelf(true,1);
            CheckShelfBounds("ShelfFindBox","search fits the minimum window");
            CheckShelfBounds("ShelfAdd","add button fits the minimum window");
            CheckShelfBounds("BooksTiff","all book filters fit the minimum window");
            CheckShelfBounds("ShelfRefresh","refresh button fits the minimum window");
            Check(shelfTiles[0].Root.ActualHeight+10<=ShelfScroll.ViewportHeight,"small bookshelf fits one full row with progress and actions");
            Check(SourceButtons(ShelfCanvas).Any(button=>AutomationProperties.GetAutomationId(button)=="ResumeShelf0"&&
                ((TextBlock)button.Content).Text=="3/5"),"compact book shows unclipped page progress");
            Snapshot("shelf-compact");
            ShelfAction("RemoveShelf",lake);
            Check(pendingRemoval!=null&&Get<TextBlock>("ShelfRemovePath").Text==lake,"show exact folder path before removing a link");
            CheckShelfBounds("RemoveLink","remove prompt fits small window");Snapshot("shelf-remove");
            Click("KeepLink");Check(pendingRemoval==null&&places.Books.Count==7,"cancel remove leaves links intact");
            // Returning to the window may refresh the virtualized covers.
            await AwaitShelf(true,1);
            ShelfAction("RemoveShelf",lake);Click("RemoveLink");await AwaitShelf(true,0);
            Check(places.Books.Count==6&&places.Albums.Any(p=>p.Location==lake)&&File.Exists(three),
                "removing book keeps album and original picture");
            Click("ClearShelfSearch");win.Width=1200;win.Height=790;await AwaitShelf(true,6);
            Click("Gallery");await AwaitShelf(false,6);
            ShelfAction("ResumeShelf",lake);await AwaitPicture(three);
            KeyDown(Key.B);await WaitForReading("read an excluded book manually");
            Click("ReaderLibrary");await AwaitShelf(true,6);
            Check(!places.Books.Any(p=>p.Location==lake),"reading again does not undo deliberate removal");
            var copied=new DataObject(DataFormats.FileDrop,new[]{lake});
            PasteLocation(copied);await AwaitShelf(true,7);
            ShelfAction("OpenShelf",lake);await WaitForReading("explicitly added removed book");
            Check(readerHistory.Bookmarks.ContainsKey(2)&&readerPage==2,
                "explicit re-add recovers exact saved page and bookmark");
            Click("Reader");await AwaitShelf(true,7);Click("Gallery");await AwaitShelf(false,6);
            ShelfAction("RemoveShelf",lake);Click("RemoveLink");await AwaitShelf(false,5);
            Check(places.Books.Any(p=>p.Location==lake)&&File.Exists(three)&&new PhotoMarks(library).Get(three).Favorite,
                "removing album preserves independent book link, favorite and files");
            Click("AllMaterials");await Until(()=>GalleryReady(14),"aggregate after removing one album");
            Check(!galleryFiles.Any(p=>Path.GetDirectoryName(p)==lake),"removed folder no longer appears in all materials");
            Click("Gallery");await AwaitShelf(false,5);
            PasteLocation(new DataObject(DataFormats.UnicodeText,"\""+lake+"\""));await AwaitShelf(false,6);
            Check(places.Albums.Any(p=>p.Location==lake),"direct paste on the gallery adds a folder");
            Click("ShelfAdd");PasteTestPath(Path.Combine(dir,"磁盘暂未连接"));Click("SubmitFolder");
            await Until(()=>pathScan==null,"bad location rejected");
            Check(PathOpen&&Get<TextBlock>("FolderError").IsVisible&&!PathBox.IsReadOnly&&shelfItems.Count==6,
                "unavailable typed path stays editable without adding a bad link");
            Click("CancelFolder");Click("ShelfAdd");PasteTestPath(comic);Click("SubmitFolder");
            await Until(()=>pathScan==null,"comic is not an album");
            Check(PathOpen&&Get<TextBlock>("FolderError").IsVisible&&places.Albums.Count==6,
                "do not mix archive links into the ordinary image library");Click("CancelFolder");
            var missing=SavedPlace.Make(Path.Combine(dir,"离线相册"),PlaceKind.Folder);
            places.Add(new[]{missing});Click("ShelfRefresh");await AwaitShelf(false,7);
            ShelfAction("OpenShelf",missing.Location);await Until(()=>pathScan==null,"offline album");
            Check(shelfOpen&&places.Albums.Count==7&&Get<Button>("ShelfRetry").IsVisible,
                "offline album retained with refresh option");
            Directory.CreateDirectory(missing.Location);File.Copy(three,Path.Combine(missing.Location,"重新连接.jpg"));
            Click("ShelfRetry");await AwaitShelf(false,7);
            ShelfAction("OpenShelf",missing.Location);await Until(()=>GalleryReady(1),"reconnected album");
            Check(galleryFiles.Single().EndsWith("重新连接.jpg"),"refresh and reopen reconnected album");
            Click("GalleryAlbums");await AwaitShelf(false,7);
            var sameName=Path.Combine(dir,"第二台相机",Path.GetFileName(hills));
            Directory.CreateDirectory(sameName);
            AddShelfItems(new[]{sameName},false);await AwaitShelf(false,8);
            ShelfSearchBox.Text=Path.GetFileName(hills);await AwaitShelf(false,2);
            Check(shelfTiles[0].Name.Text!=shelfTiles[1].Name.Text,"same-named albums include a parent folder label");
            ShelfAction("OpenShelf",sameName);await Until(()=>pathScan==null,"empty directory");
            Check(shelfOpen&&Get<TextBlock>("ShelfFootnote").Text.Contains("没有图片"),"empty album stays usable without replacing the list");
            Click("ClearShelfSearch");await AwaitShelf(false,8);
            Click("Settings");Snapshot("shelf-settings");
            Get<RadioButton>("ManualCollect").IsChecked=true;Click("Done");
            string ignored=Directory.CreateDirectory(Path.Combine(dir,"手动选取")).FullName;
            var first=Path.Combine(ignored,"01.jpg");File.Copy(three,first);
            StartViewer(new[]{first});await AwaitPicture(first);Click("GoHome");
            Click("WelcomeAlbums");await AwaitShelf(false,8);
            Check(!places.Automatic&&!places.Albums.Any(a=>a.Location==ignored),
                "manual-only setting preserves existing links without recording new albums");
            Click("Settings");Get<RadioButton>("AutoCollect").IsChecked=true;Click("Done");
            Open(new[]{first});await AwaitPicture(first);Click("GoHome");Click("WelcomeAlbums");await AwaitShelf(false,9);
            Check(places.Automatic&&places.Albums.Any(a=>a.Location==ignored),"automatic collection works when re-enabled");
            Click("Settings");Click("ForgetRecent");
            Check(places.CanClear&&confirmClear,"bulk clear needs confirmation");
            Click("ForgetRecent");Click("Done");await AwaitShelf(false,8);
            Check(places.Books.Count==7&&places.Albums.All(a=>a.Manual||a.Pinned)&&new PhotoMarks(library).Get(three).Favorite,
                "clear automatic links retains manually added albums, pinned books and favorites");
            var many=Enumerable.Range(0,140).Select(i=>SavedPlace.Make(
                Directory.CreateDirectory(Path.Combine(dir,"摄影项目 "+i)).FullName,PlaceKind.Folder)).ToList();
            places.Add(many);Click("ShelfRefresh");await AwaitShelf(false,148);
            Check(shelfTiles.Count<36&&ShelfScroll.ScrollableHeight>0,"large gallery loads visible covers only");
            await CheckCoverScrolling();
            ShelfScroll.ScrollToEnd();
            await Until(()=>shelfTiles.ContainsKey(147)&&shelfTiles[147].Ready,"virtualized last row");
            Check(shelfTiles.Count<36&&!shelfTiles.ContainsKey(0),"old shelf cards released when scrolling");
            Click("MosaicCover");await AwaitShelf(false,148);
            Check(shelfTiles.ContainsKey(147)&&shelfTiles.Count<36,"last album stays visible in mosaic mode");
            Click("LargeCover");await AwaitShelf(false,148);
            Check(shelfTiles.ContainsKey(147),"last album stays visible in large mode");
            Click("AllMaterials");Click("GoHome");await Task.Delay(140);
            Check(CleanHome()&&pathScan==null,"home cancels a pending full-library operation");
            Click("WelcomeBooks");await AwaitShelf(true,7);ShelfAction("OpenShelf",comic);
            Click("GoHome");await Task.Delay(150);
            Check(CleanHome()&&readerOpening==null&&!Reading,"leave bookshelf during loading without showing a stale preview");
            Click("GoHome");Open(new[]{three});await AwaitPicture(three);Click("Gallery");await AwaitShelf(false,148);
            Check(shelfOpen&&shelfItems[0].Location==lake,"toolbar library button shows album covers first after ordinary browsing");
            Click("GoHome");Open(new[]{three});await AwaitPicture(three);KeyDown(Key.G);await Until(()=>GalleryReady(5),"current album grid");
            Click("GalleryAlbums");await AwaitShelf(false,148);
            Check(shelfOpen&&!inGallery,"in-viewer albums command reaches all folders");
            Click("GoHome");
            Check(CleanHome()&&File.Exists(three)&&File.Exists(comic),"return home never deletes album contents or comics");
        }
    }
}
