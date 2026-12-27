using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Threading.Tasks;

namespace Shijing {
    internal sealed partial class Viewer {
        internal async Task ExerciseContent(string path){
            logFile=path;
            var pack=new ModelPack(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path),@"..\clip-pack\Shijing.Model")));
            if(!pack.Available)pack=new ModelPack(Path.Combine(Path.GetDirectoryName(path),@"..\..\发布\Shijing.Model"));
            win.Width=1200;win.Height=790;cardWidth=270;
            var samples=DemoFiles();
            var extra=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Web","Screen","img102.jpg");
            var set=samples;
            var negative=Path.Combine(Path.GetDirectoryName(path),Guid.NewGuid().ToString("N"));
            contentSearch=new ContentSearch(new ModelPack(negative));
            Click("Demo");
            await Until(()=>paths.Count==set.Length&&current==samples[0]&&picture!=null,"start offline search checks");
            KeyDown(Key.G);
            await Until(()=>GalleryReady(set.Length),"light gallery");
            Check(Get<Button>("FindContent").IsVisible&&Get<Button>("SimilarPhotos").IsVisible&&Get<Button>("FindDuplicates").IsVisible,
                "lightweight package works without the optional model");
            OpenContentSearch();
            Check(results!=null&&results.Mode==SmartMode.Words&&!Get<Button>("ModeScene").IsVisible&&
                !Get<Button>("ModeExample").IsVisible&&Get<Button>("ModeWords").IsVisible,"lightweight package offers local OCR only");
            ExitVisualSearch();
            if(!pack.Available){Log("SKIP optional content UI, prepare model pack to test");return;}
            contentSearch=new ContentSearch(pack);
            RefreshGallery(false);Show("Tip",false);
            await Task.Delay(220);
            Check(Get<Button>("FindContent").IsVisible&&Get<Button>("FindContent").IsEnabled,"content search shown with model");
            Snapshot("content-gallery");
            Click("FindContent");await Task.Delay(160);
            Check(results!=null&&results.IsContent&&Get<StackPanel>("ContentExamples").IsVisible&&QueryBox.IsVisible,"new content query");
            Snapshot("content-entry");
            Click("QueryWater");
            Check(QueryBox.Text=="水"&&results.Pending!=null,"example starts offline search");
            await WaitForResults("water from actual model");
            int waterCount=samples.Contains(extra)?5:4;
            Check(galleryFiles.Count==waterCount&&galleryFiles.All(f=>samples.Take(4).Contains(f)||f==extra),
                "only water photos in automatic shortlist");
            Check(contentSearch.CachedCount==set.Length&&results.Data.Ranked.Count==set.Length,"all image embeddings cached only on request");
            Check(!Get<Button>("ShowReference").IsVisible&&Get<StackPanel>("ContentEditor").IsVisible,"content result controls");
            Snapshot("content");
            Click("MoreMatches");await WaitForResults("semantic all candidates");
            Check(galleryFiles.Count==set.Length&&results.Displayed[galleryFiles.Last()].Rank==set.Length,"all candidates ordered by rank");
            Click("MainMatches");await WaitForResults("restore semantic top results");
            var scene=galleryFiles[0];
            Check(!QueryBox.IsKeyboardFocusWithin&&galleryCursor==scene,"search field releases focus for result shortcuts");
            KeyDown(Key.Enter);await Until(()=>picture!=null&&current==scene&&!inGallery,"open semantic match");
            Check(paths.Count==waterCount&&fromGallery,"browse only semantic results");
            KeyDown(Key.Escape);await WaitForResults("restore query");
            Check(QueryBox.Text=="水"&&galleryCursor==scene,"query and active photo restored");
            PickFile(galleryFiles[0]);PickFile(galleryFiles[1]);Click("ComparePicks");
            await Until(()=>AllLoaded(2),"compare semantic matches");
            Check(panes[0].File==scene,"compare semantic selections without a reference");
            KeyDown(Key.Escape);await WaitForResults("restore semantic picks");
            Click("ClearPicks");Click("ClearQuery");await Task.Delay(80);
            Check(results.Data==null&&QueryBox.Text==""&&Get<StackPanel>("ContentExamples").IsVisible,"clear query and return to examples");
            QueryBox.Text="猫";Click("SearchGo");await WaitForResults("no cat in sample gallery");
            Check(galleryFiles.Count==0&&Get<StackPanel>("GalleryEmpty").IsVisible&&
                Get<TextBlock>("EmptyTitle").Text.Contains("明显相关"),"low confidence does not force five results");
            Click("ClearFilters");await WaitForResults("fallback from weak matches");
            Check(galleryFiles.Count==set.Length&&results.Alternative,"all results available after weak match");
            QueryBox.Text="彩色丝带";Click("SearchGo");QueryBox.Text="雪山下的湖泊";Click("SearchGo");
            await WaitForResults("fast content query replacement");
            Check(results.Query=="雪山下的湖泊"&&samples.Take(4).Contains(galleryFiles[0]),"late replies do not replace newer content query");
            win.Width=690;win.Height=440;await Task.Delay(350);
            Snapshot("content-small");
            Check(Get<Border>("QueryField").ActualWidth>=152&&QueryBox.ActualWidth>95&&Get<Button>("MoreMatches").ActualWidth>60&&
                Scroller.ViewportHeight>180,"compact semantic toolbar and results");
            win.Width=1200;win.Height=790;await Task.Delay(250);
            ContextClick(galleryCards[galleryFiles[0]].Root);RunAction("FindSimilar");await WaitForResults("semantic to visual");
            Check(results.Reference!=null&&!results.IsContent&&results.Scope.Count==set.Length,"use semantic hit to find visually similar photos");
            Click("Gallery");await Until(()=>GalleryReady(set.Length),"return after semantic pivot");
            Check(QueryBox.Text==""&&SearchBox.IsVisible,"exit clears content editor");
            SearchBox.Text="水";await Until(()=>galleryFiles.Count==0&&Get<Button>("SearchPictureFromName").IsVisible,"filename fallback");
            Click("SearchPictureFromName");await WaitForResults("search contents from filename");
            Check(results.Query=="水"&&galleryFiles.Count==waterCount&&results.Scope.Count==set.Length,"zero filename matches can switch to same query by content");
            Click("Gallery");await Task.Delay(100);
            Check(SearchBox.Text=="水"&&galleryFiles.Count==0&&Get<Button>("ClearFilters").IsVisible,"restore previous filename search");
            Click("ClearFilters");await Until(()=>GalleryReady(set.Length),"full scope again");
            Click("FindContent");Click("QueryWater");Click("CancelSearch");await Task.Delay(500);
            Check(results==null&&inGallery&&galleryFiles.SequenceEqual(set),"cancel content query without stale results");
            HideGallery();
            OpenContentSearch();Click("QueryWater");
            await WaitForResults("direct viewer content query");
            Click("Gallery");
            Check(!inGallery&&results==null&&current==samples[0]&&paths.SequenceEqual(set),"return from direct viewer search");
            contentSearch.Clear();
        }
    }
}
