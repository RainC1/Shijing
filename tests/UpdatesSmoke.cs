using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal sealed partial class Viewer {
        private async Task CheckLibraryChanges(string dir,string root,string a,string b,string same){
            SearchBox.Text="01";await Until(()=>GalleryReady(3),"filtered first images");
            PickFile(same);
            await Task.Delay(720);
            string extra=MakeCard(a,"新增01",280,180,17);
            await Until(()=>GalleryReady(4)&&galleryFiles.Contains(extra),"new overlapping file without F5");
            Check(SearchBox.Text=="01"&&picks.SequenceEqual(new[]{same})&&groupFiles.Count==13,
                "watcher retains filters, deduplication and picks");
            await Until(()=>galleryRatios.ContainsKey(extra)&&Math.Abs(galleryRatios[extra]-280.0/180)<.001,"original preview size");
            MakeCard(a,"新增01",130,220,4);
            await Until(()=>galleryRatios.ContainsKey(extra)&&Math.Abs(galleryRatios[extra]-130.0/220)<.001,
                "automatic replacement invalidates preview");
            Check(galleryFiles.Contains(extra),"changed file resolves to fresh pixels");
            string renamed=Path.Combine(a,"重命名01.png");
            File.Move(extra,renamed);
            await Until(()=>galleryFiles.Contains(renamed)&&!galleryFiles.Contains(extra),"live rename");
            PickFile(renamed);File.Delete(renamed);
            await Until(()=>GalleryReady(3)&&!galleryFiles.Contains(renamed),"live removal");
            Check(picks.SequenceEqual(new[]{same}),"removed file leaves picks, unchanged images remain");
            Click("ClearPicks");Click("ClearSearch");
            await Until(()=>GalleryReady(12),"clear filters");
            var sub=Directory.CreateDirectory(Path.Combine(b,"第一天")).FullName;
            var late=MakeCard(sub,"窗边",580,440,2);
            await Until(()=>GalleryReady(13)&&galleryFiles.Contains(late),"brand new subfolder is monitored");
            Click("FindDuplicates");await WaitForResults("sidebar duplicate search");
            Check(results.IsDuplicates&&monitor==null&&galleryFiles.Count>=2,"duplicate results have a stable snapshot");
            File.Delete(late);
            KeyDown(Key.Escape);await Until(()=>results==null&&GalleryReady(12)&&!galleryFiles.Contains(late),"resume after search");
            Check(monitor!=null&&!monitor.Covers,"automatic refresh resumes after leaving search");
            Click("FindContent");await Until(()=>SmartActive&&QueryBox.IsVisible,"sidebar smart search");
            Check(results.BaseScope.Count==12&&results.BaseRange=="全部素材","smart search labels current materials");
            Click("GalleryAlbums");await AwaitShelf(false,2);
            var previous=shelfTiles.Values.Single(t=>t.Entry.Location==root);
            await Task.Delay(450);
            string cover=MakeCard(root,"新增封面",420,350,8);
            await Until(()=>shelfTiles.Values.Any(t=>t.Entry.Location==root&&t!=previous&&t.Ready),"cover refresh on folder change");
            Check(shelfOpen&&monitor!=null&&monitor.Covers,"visible covers update automatically");
            ShelfAction("OpenShelf",root);await Until(()=>GalleryReady(13),"open after cover refresh");
            PickFile(cover);
            var bulk=Directory.CreateDirectory(Path.Combine(root,"批量测试")).FullName;
            byte[] bytes=ReaderFixtures.Png(ReaderFixtures.Card(90,62,1));
            await Task.Run(()=>{for(int i=0;i<185;i++)File.WriteAllBytes(Path.Combine(bulk,i.ToString("D4")+".png"),bytes);});
            await Until(()=>galleryFiles.Count==198&&galleryLayout.Slots.Count==198,"coalesced image burst");
            Click("PickAll");testClipboard=null;Click("CopyPicks");
            await Until(()=>testClipboard!=null,"background copy of a large selection");
            Check(testClipboard.GetFileDropList().Count==198,"copy all 198 paths through native file list");
            Click("ClearPicks");PickFile(cover);
            Scroller.ScrollToEnd();await Until(()=>Scroller.VerticalOffset>1000&&galleryCards.Values.Any(t=>t.File==galleryFiles.Last()),"scroll large live gallery");
            await Task.Delay(280);
            var before=Scroller.VerticalOffset;
            var newTop=MakeCard(root,"0000",110,60,5);
            await Until(()=>galleryFiles.Count==199&&galleryLayout.Slots.Count==199,"add at beginning");
            Check(Scroller.VerticalOffset>before-450&&picks.Contains(cover),"watcher preserves large gallery scroll position");
            File.Delete(newTop);
            Click("NavBooks");await AwaitShelf(true,1);
            await Task.Delay(550);Check(shelfBooks&&monitor==null,"late watcher events cannot replace a different screen");
            Click("GoHome");
            var outside=Enumerable.Range(0,AlbumWatch.Limit+2).Select(n=>SavedPlace.Make(
                Directory.CreateDirectory(Path.Combine(dir,"监测 "+n)).FullName,PlaceKind.Folder)).ToArray();
            var item=outside.Last();
            string monitored=MakeCard(item.Location,"一",90,60,1);
            var delta=new AlbumWatch.Changes();delta.Roots.Add(item.Id);delta.Polled.Add(item.Id);
            var token=System.Threading.CancellationToken.None;
            var scan1=AlbumListing.Read(outside,token);
            var scan2=AlbumListing.Read(outside,token,scan1,delta);
            Check(delta.Files.Count==0&&scan2.Files.Count==1,"unchanged fallback scans keep previews after native watcher limit");
            MakeCard(item.Location,"一",220,240,10);
            AlbumListing.Read(outside,token,scan2,delta);
            Check(delta.Files.SetEquals(new[]{monitored}),"fallback sees a replacement without invalidating other files");
        }
        private async Task CheckPreviewOptions(string dir){
            var sample=MakeCard(dir,"预览",790,540,7);
            var store=new ThumbnailStore(Path.Combine(dir,"cache.db"),2);
            store.Enable(true);
            var info=new FileInfo(sample);
            var picture1=store.Get(info,512,store.Version);
            Check(store.Writes==1&&picture1.Width==790&&picture1.Bitmap.PixelWidth<=512,"cache writes a downsized preview");
            var another=new ThumbnailStore(store.Database,2);
            another.Enable(true);
            var pic=another.Get(info,512,another.Version);
            Check(another.Hits==1&&another.Writes==0&&pic.Width==790&&pic.Height==540&&pic.Bitmap.IsFrozen,
                "fresh cache instance reuses pixels and original dimensions");
            MakeCard(dir,"预览",240,400,8);
            pic=another.Get(new FileInfo(sample),512,another.Version);
            Check(pic.Height==400&&another.Writes==1,"changed size or stamp regenerates preview");
            long previous=another.Size;
            int old=another.Version;another.Invalidate();
            Check(another.Clear()&&another.Size<previous,"clear removes cached data and reclaims pages");
            another.Get(new FileInfo(sample),512,old);
            Check(another.Writes==1,"in-flight job cannot repopulate cleared cache");
            var transparent=Path.Combine(dir,"透明.png");
            var alpha=BitmapSource.Create(2,1,96,96,PixelFormats.Bgra32,null,new byte[]{0,0,0,0,35,40,125,255},8);
            File.WriteAllBytes(transparent,ReaderFixtures.Png(alpha));
            var t=new FileInfo(transparent);
            another.Get(t,512,another.Version);
            var decoded=another.Get(t,512,another.Version).Bitmap;
            var bytes=new byte[8];
            new FormatConvertedBitmap(decoded,PixelFormats.Bgra32,null,0).CopyPixels(bytes,8,0);
            Check(bytes[3]==0&&bytes[7]==255&&bytes[6]==125,"cache retains transparent PNG pixels");
            var random=new Random(14);byte[] pixels=new byte[370*370*3];
            for(int i=0;i<15;i++){
                var f=Path.Combine(dir,"noise"+i+".png");
                random.NextBytes(pixels);
                File.WriteAllBytes(f,ReaderFixtures.Png(BitmapSource.Create(370,370,96,96,PixelFormats.Bgr24,null,pixels,1110)));
                another.Get(new FileInfo(f),512,another.Version);
            }
            Check(another.Writes>=17&&another.Size<=2*1024*1024,"cache evicts older entries within reduced test budget");
            var bad=new ThumbnailStore(Path.Combine(dir,"unavailable","test.db"));
            bad.Enable(true);
            Check(bad.Get(t,512,bad.Version).Width==2&&bad.Writes==0,"unwritable cache still displays original");
            Click("Settings");await Task.Delay(100);Snapshot("library-options");
            Check(Get<CheckBox>("SavePreviews").IsChecked==true&&Get<Button>("ClearPreviews").IsEnabled,"cache controls enabled in settings");
            Click("ClearPreviews");await Until(()=>!clearingPreviews,"clear previews in settings");
            Check(previewStore.Size<32768&&File.Exists(sample),"cache button reclaims space without touching sources");
            var toggle=Get<CheckBox>("SavePreviews");
            toggle.IsChecked=false;toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            await Until(()=>!clearingPreviews,"disable disk cache");
            int count=previewStore.Writes;
            previewStore.Get(t,512,previewStore.Version);
            Check(Preferences.Load().NoPreviews&&previewStore.Writes==count,"disk opt-out survives settings reload");
            toggle.IsChecked=true;toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Click("Done");
        }
    }
}
