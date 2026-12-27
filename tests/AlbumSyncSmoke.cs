using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Shijing {
    internal sealed partial class Viewer {
        private async Task BoundIndexReady(){
            await Until(()=>IndexPanelOpen&&boundAlbum!=null&&Get<Button>("BuildIndex").IsEnabled,"album-specific index actions ready");
            await Task.Delay(90);
        }
        internal async Task ExerciseSync(string path){
            logFile=path;
            var qa=Path.GetDirectoryName(path);
            var dir=Directory.CreateDirectory(Path.Combine(qa,"qa09-sync-"+Guid.NewGuid().ToString("N").Substring(0,8))).FullName;
            var previous=marks;var prior=options;var engine=contentSearch;
            try{
                ReturnHome();trackPlacesForTest=true;
                options=new Preferences();options.Save();ApplyOptions();marks=new PhotoMarks(Path.Combine(dir,"分类.db"));
                win.Width=1200;win.Height=790;cardWidth=255;
                string album=PhotoFolder(dir,"湖光山色",DemoFiles()[0],DemoFiles()[1],DemoFiles()[3]);
                string sub=PhotoFolder(album,"私密子目录",DemoFiles()[5]);
                string receipt=Path.Combine(album,"凭证.png"),added=Path.Combine(album,"新图.png");
                SmartFixtures.Screenshot(receipt,"您的订单已付款成功","月光书店   订单编号  236581");
                var pack=new ModelPack(Path.GetFullPath(Path.Combine(qa,@"..\..\发布\Shijing.Model")));
                contentSearch=new ContentSearch(pack);
                bool chinese=false;
                try{chinese=new LocalOcr().Language.StartsWith("zh");}catch(IOException){}
                if(!pack.Available||!chinese){Log("SKIP sync exercise requires bundled model and Chinese OCR");return;}
                Click("WelcomeAlbums");await AwaitShelf(false,0);
                AddShelfItems(new[]{album},false);await AwaitShelf(false,1);
                var linked=places.Albums.Single();
                await Task.Delay(1100);
                Check(!Following(linked)&&!smart.Index.Exists&&!indexChanging,"browsing does not automatically create an index");
                AlbumContext(linked,new Point(430,220));RunAction("AlbumAnalysis");await BoundIndexReady();
                Check(SmartPathBox.IsReadOnly&&SmartPathBox.Text==album&&!Get<CheckBox>("IndexChildren").IsEnabled&&
                    Get<CheckBox>("IndexChildren").IsChecked==false&&Get<CheckBox>("IndexWords").IsChecked==false&&
                    Get<CheckBox>("FollowAlbum").IsChecked==false,"album scope read-only, recursive, saved OCR and automatic analysis default off");
                KeyDown(Key.Escape);
                Check(shelfOpen&&!IndexPanelOpen&&!smart.Index.Exists,"dismiss before activation never writes index");
                await AwaitShelf(false,1);
                ShelfAction("OpenShelf",album);await Until(()=>GalleryReady(4),"smart physical gallery");
                Click("GalleryExtra");await BoundIndexReady();
                Click("BuildIndex");await SettledIndex(1,"one-time gallery analysis");
                Check(!Following(linked)&&smartFolders.Single().Images==4&&smartFolders[0].Texts==0&&
                    !smartFolders[0].Recursive,"manual analysis creates image-only index for the visible folder");
                Click("DismissSmart");Click("FindContent");Click("QueryWater");
                await WaitForResults("reuse gallery features");
                Log("Scope "+results.BaseScope.Count+" root "+(results.IndexRoot??"current")+" analyzed "+results.Data.Analyzed+" reused "+results.Data.Reused);
                Check(results.IndexRoot==null&&results.BaseScope.Count==4&&results.Data.Analyzed==4&&results.Data.Reused==4,
                    "current album smart search reuses the index for every unchanged image");
                Snapshot("gallery-index-results");
                KeyDown(Key.Escape);await Until(()=>GalleryReady(4),"restore gallery");
                ClickPhoto(Path.Combine(album,"01.jpg"),true,ModifierKeys.None);
                ClickPhoto(Path.Combine(album,"02.jpg"),true,ModifierKeys.None);
                Click("OrganizePicks");Click("EditTag");NewChoice("旅行");await CommitGroups();
                Click("ClearPicks");SearchBox.Text="#旅行";
                await Until(()=>GalleryReady(2),"manual tag for semantic scope");
                Click("FindContent");Click("QueryWater");await WaitForResults("semantic search within tag");
                Check(results.Data.Reused==2&&results.Data.Analyzed==2&&galleryFiles.Count==2&&
                    galleryFiles.All(f=>collections.TagLine(f)=="#旅行"),"search manually tagged subset without analyzing unrelated pictures");
                var firstTile=galleryCards.Values.First();
                Check(SourceButtons(firstTile.Root).Any(b=>b.ToolTip!=null&&b.ToolTip.ToString().Contains("#旅行")),
                    "tags available in tooltip without covering the rank");
                Snapshot("tag-water-results");KeyDown(Key.Escape);
                Check(SearchBox.Text=="#旅行"&&galleryFiles.Count==2,"semantic search restores tag filter");
                SearchBox.Text="01";await Until(()=>GalleryReady(1),"filter to a single file");
                Click("FindContent");Click("QueryWater");await WaitForResults("search filtered image");
                Check(results.Data.Reused==1&&results.Data.Analyzed==1&&results.BaseScope.Single().EndsWith("01.jpg"),
                    "using the index never broadens the gallery filter");
                KeyDown(Key.Escape);Click("ClearSearch");await Until(()=>GalleryReady(4),"restore to all");
                SmartFixtures.Screenshot(added,"图书借阅提醒","请在月底之前归还图书",false,1);
                await Until(()=>GalleryReady(5),"gallery detects file");
                await Task.Delay(1250);
                Check(!indexChanging&&smart.Index.Folders().Single().Total==4,"manual-only source stays unchanged on new files");
                Click("FindContent");Click("QueryWater");await WaitForResults("mixed reuse");
                Check(results.Data.Reused==4&&results.Data.Analyzed==5&&smart.Index.Folders().Single().Total==4,
                    "mixed indexed and new pictures analyzed without saving new rows during an ordinary search");
                KeyDown(Key.Escape);Click("GalleryExtra");await BoundIndexReady();
                Get<CheckBox>("IndexWords").IsChecked=true;Get<CheckBox>("FollowAlbum").IsChecked=true;
                Click("BuildIndex");Click("PauseIndex");await Task.Delay(150);
                Check(indexTask.Paused&&IndexPanelOpen,"explicit analysis remains pausable from the album");
                Click("DismissSmart");Click("GalleryExtra");
                Check(IndexPanelOpen&&indexTask.Paused&&Get<Button>("PauseIndex").IsVisible,"reopen album while processing");
                Click("PauseIndex");await SettledIndex(1,"finish opt-in OCR and follow");
                Check(Following(linked)&&new FolderHistory(places.Database).Albums.Single().SyncWords==true&&
                    smartFolders.Single().Total==5&&smartFolders[0].Texts==5,"scope and text consent persist with album");
                var unchangedStamp=File.GetLastWriteTimeUtc(smart.Index.Database);
                using(var untouched=new IndexTask(CancellationToken.None,null)){
                    await Task.Run(()=>smart.Index.Build(new IndexedFolder(album,false,true),pack,untouched,true));
                    Check(untouched.Processed==0&&untouched.Reused==5&&File.GetLastWriteTimeUtc(smart.Index.Database)==unchangedStamp,
                        "automatic unchanged pass avoids rewriting the index");
                }
                Snapshot("album-analysis");
                win.Width=690;win.Height=440;await Task.Delay(170);
                AssertInside("FollowAlbum","SmartShade");AssertInside("DisableSync","SmartShade");
                AssertInside("AlbumUnindex","SmartShade");AssertInside("BuildIndex","SmartShade");Snapshot("album-analysis-small");
                win.Width=1200;win.Height=790;await Task.Delay(180);
                Click("DismissSmart");Click("FindContent");Click("ModeWords");QueryBox.Text="付款";Click("SearchGo");
                await WaitForResults("reuse text in physical album");
                Check(results.Data.Reused==5&&galleryFiles.Contains(receipt)&&!galleryFiles.Contains(added),
                    "text search uses saved OCR when enabled");
                KeyDown(Key.Escape);await Until(()=>GalleryReady(5),"gallery after OCR");
                string copy=Path.Combine(album,"新到图片.jpg");
                File.Copy(DemoFiles()[4],copy);
                await Until(()=>GalleryReady(6)&&!indexChanging&&smartFolders.Single().Total==6,"automatic add");
                Check(smartFolders.Single().Texts==6&&smartFolders[0].Images==6&&Get<TextBlock>("IndexMessage").Text.Contains("沿用 5 张"),
                    "watcher analyzes only the new picture");
                File.Delete(copy);
                await Until(()=>GalleryReady(5)&&!indexChanging&&smartFolders.Single().Total==5,"automatic prune");
                Check(smartFolders[0].Images==5&&File.Exists(receipt),"removed item pruned from index, untouched files retained");
                SmartFixtures.Screenshot(added,"您的订单已付款成功","这是修改后的凭证    1748");
                File.SetLastWriteTimeUtc(added,DateTime.UtcNow.AddSeconds(-3));
                long last=smartFolders[0].Updated;
                await Until(()=>!indexChanging&&smartFolders[0].Updated>last,"automatic replacement");
                var lookup=await Task.Run(()=>smart.Run(contentSearch,new[]{added},null,SmartMode.Words,"付款",null,CancellationToken.None,null));
                Check(lookup.Reused==1&&lookup.Ranked.Count==1,"updated file at original path uses new OCR");
                Click("GoHome");await Task.Delay(1100);
                File.Copy(DemoFiles()[4],copy);await Task.Delay(1250);
                Check(monitor==null&&!indexChanging&&smart.Index.Folders().Single().Total==5,"home doesn't monitor or start sync jobs");
                Click("WelcomeAlbums");await AwaitShelf(false,1);
                await Until(()=>!indexChanging&&smartFolders.Single().Total==6,"resume when returning to visible covers");
                Check(places.Albums.Single().SyncWords==true,"returning to gallery picks up changes made while away");
                AlbumContext(places.Albums[0],new Point(455,220));RunAction("AlbumAnalysis");await BoundIndexReady();
                Click("DisableSync");
                Check(!Following(linked)&&!indexChanging&&smart.Index.Folders().Single().Total==6,"stop automatic updates without clearing analysis");
                Get<CheckBox>("FollowAlbum").IsChecked=true;Click("BuildIndex");await SettledIndex(1,"reenable automatic updates");
                Click("DismissSmart");await AwaitShelf(false,1);
                ShelfAction("ChildrenShelf",album);await AwaitShelf(false,1);
                Check(places.Albums[0].Recursive&&!places.Albums[0].SyncWords.HasValue&&smart.Index.Folders().Single().Total==6,
                    "enlarging scope never extends previous analysis permission");
                AlbumContext(places.Albums[0],new Point(450,215));RunAction("AlbumAnalysis");await BoundIndexReady();
                Check(Get<CheckBox>("IndexChildren").IsChecked==true&&Get<CheckBox>("FollowAlbum").IsChecked==false,
                    "new scope requires fresh confirmation");
                Get<CheckBox>("IndexWords").IsChecked=false;Get<CheckBox>("FollowAlbum").IsChecked=true;
                Click("BuildIndex");await SettledIndex(1,"update recursive scope");
                Check(smartFolders[0].Total==7&&smartFolders[0].Texts==0&&places.Albums[0].SyncWords==false,
                    "recursive scope adopted, OCR cleared and disabled");
                Click("AlbumUnindex");Check(removeId!=null&&smartFolders.Count==1,"confirm before clearing album analysis");
                Click("AlbumUnindex");await SettledIndex(0,"remove album index");
                Check(!places.Albums[0].SyncWords.HasValue&&File.Exists(receipt)&&Directory.Exists(sub),
                    "removing search data disables follow, leaves all files and album");
                Click("DismissSmart");await AwaitShelf(false,1);
                contentSearch=new ContentSearch(new ModelPack(Path.Combine(dir,"lite")));
                AlbumContext(places.Albums[0],new Point(440,200));RunAction("AlbumAnalysis");await BoundIndexReady();
                Check(Get<CheckBox>("IndexWords").IsChecked==true&&!Get<CheckBox>("IndexWords").IsEnabled&&
                    Get<TextBlock>("IndexHint").Text.Contains("明文")&&Get<CheckBox>("FollowAlbum").IsChecked==false,
                    "Lite discloses text-only storage before analysis, auto off");
                Get<CheckBox>("FollowAlbum").IsChecked=true;Click("BuildIndex");await SettledIndex(1,"Lite opt-in OCR");
                Check(smartFolders.Single().Texts==7&&smartFolders[0].Images==0&&places.Albums[0].SyncWords==true,
                    "Lite gallery can follow an OCR-only source");
                Click("DismissSmart");await AwaitShelf(false,1);ShelfAction("RemoveShelf",album);Click("RemoveLink");await AwaitShelf(false,0);
                AddShelfItems(new[]{album},false);await AwaitShelf(false,1);
                Check(places.Albums.Count==1&&!places.Albums[0].SyncWords.HasValue&&smart.Index.Folders().Count==1,
                    "removing and re-adding an album never revives sync or erases an independent index");
            }finally{
                albumSyncTimer.Stop();queuedAlbums.Clear();
                if(indexChanging)StopIndexing();
                if(!indexChanging&&File.Exists(smart.Index.Database))File.Delete(smart.Index.Database);
                contentSearch=engine;smartFolders.Clear();
                if(!indexChanging)CloseSampleLibrary(path,dir,previous,prior);
            }
        }
    }
}
