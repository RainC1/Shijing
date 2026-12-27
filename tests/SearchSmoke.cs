using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading.Tasks;

namespace Shijing {
    internal sealed partial class Viewer {
        private async Task WaitForResults(string description){
            await Until(()=>inGallery&&results!=null&&results.Pending==null,description);
            if(results.Problem!=null)throw new Exception(results.Problem);
            if(galleryFiles.Count!=0)await Until(()=>GalleryReady(galleryFiles.Count)&&
                galleryLayout.Slots.Count==galleryFiles.Count&&galleryCards.Keys.All(f=>galleryFiles.Contains(f)),
                "visible thumbnails for "+description);
            await Task.Delay(175);
        }
        private static void MakeVariant(string source,string destination,int side,int rotate){
            BitmapSource image=ImageDecoder.Load(source,side).Bitmap;
            if(rotate!=0)image=new TransformedBitmap(image,new RotateTransform(rotate));
            var encoder=new JpegBitmapEncoder{QualityLevel=78};
            encoder.Frames.Add(BitmapFrame.Create(image));
            using(var stream=File.Create(destination))encoder.Save(stream);
        }
        internal async Task ExerciseSearch(string path){
            logFile=path;
            win.Width=1200;win.Height=790;cardWidth=270;
            var root=Path.Combine(Path.GetDirectoryName(logFile),"视觉检索 "+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            string library=Path.Combine(root,"测试.db");
            marks=new PhotoMarks(library);
            var samples=DemoFiles().Take(12).ToArray();
            try{
                Open(samples,false,true);
                await Until(()=>current==samples[0]&&picture!=null&&paths.Count==samples.Length&&strip.Children.Count>3,"search demo");
                ContextClick(Get<Canvas>("Surface"));RunAction("FindSimilar");
                Check(inGallery&&results!=null&&results.Pending!=null&&Get<Button>("CancelSearch").IsVisible,"context starts cancellable search");
                await WaitForResults("similarity from current picture");
                Check(results.Reference==samples[0]&&Get<Image>("FindReference").Source!=null,"fixed reference preview");
                Check(galleryFiles.Count==3&&galleryFiles.All(f=>samples.Take(4).Contains(f)&&f!=samples[0]),"three related scenes, sample excluded");
                Check(results.Displayed.Count==3&&results.Displayed.Values.All(m=>m.Score>=MinMatch),"score threshold");
                Check(!Get<Border>("GalleryToolbar").IsVisible&&Get<Border>("ResultToolbar").IsVisible,"search toolbar replaces filters");
                Snapshot("similar");
                var best=galleryCursor;
                Click("ComparePicks");await Until(()=>AllLoaded(2),"pair with reference");
                Check(panes[0].File==samples[0]&&panes[1].File==best&&activePane==panes[1],"first cell pinned by default");
                KeyDown(Key.Right);await Until(()=>AllLoaded(2)&&activePane.File!=best,"change candidate");
                Check(panes[0].File==samples[0],"switch candidate without replacing reference");
                KeyDown(Key.Escape);await WaitForResults("return after pair");
                Check(galleryCursor==current&&galleryFiles.Count==3,"restore candidate focus");
                Click("ShowReference");await Until(()=>picture!=null&&current==samples[0]&&!Comparing,"inspect reference");
                KeyDown(Key.Escape);await WaitForResults("back from reference");
                Check(galleryFiles.Contains(galleryCursor),"reference is never active as a hidden result");
                Click("MoreMatches");await WaitForResults("show all candidates");
                Check(galleryFiles.Count==samples.Length-1&&results.Alternative,"low-scoring candidates still available");
                Snapshot("similar-all");
                foreach(var file in galleryFiles.Take(9))PickFile(file);
                Check(picks.Count==9&&!Get<Button>("ComparePicks").IsEnabled,"extra matches can be selected for copying");
                PickFile(galleryFiles[8]);
                Check(picks.Count==8&&Get<Button>("ComparePicks").IsEnabled,"reserve one of nine slots for reference");
                var chosen=picks.ToList();
                KeyDown(Key.C);await Until(()=>AllLoaded(9),"eight matches and reference");
                Check(panes[0].File==samples[0]&&panes.Skip(1).Select(p=>p.File).SequenceEqual(chosen),"nine-pane comparison respects pick order");
                KeyDown(Key.Escape);await WaitForResults("back after nine");
                Check(picks.SequenceEqual(chosen),"result picks survive comparison");
                Click("ClearPicks");Click("MainMatches");await WaitForResults("minimum score");
                var alternative=galleryFiles[1];
                ContextClick(galleryCards[alternative].Root);RunAction("FindSimilar");
                await WaitForResults("pivot to another reference");
                Check(results.Reference==alternative&&results.Scope.Count==samples.Length&&galleryFiles.Contains(samples[0]),"pivot searches original scope");
                KeyDown(Key.Escape);await Until(()=>!inGallery&&results==null&&picture!=null&&current==samples[0]&&pending==null,"return to original single");
                Check(paths.SequenceEqual(samples)&&!Comparing&&Get<Button>("Compare").IsEnabled,"restore original navigation after searches");
                await Until(()=>strip.Children.Count>1,"thumbnails after search");
                ContextClick((UIElement)strip.Children[1]);RunAction("FindSimilar");
                await WaitForResults("thumbnail search");
                Check(results.Reference==samples[1]&&current==samples[0],"right-clicked thumbnail is search reference");
                Click("Gallery");Check(!inGallery&&results==null,"back button exits search");
                KeyDown(Key.C);await Until(()=>AllLoaded(4),"compare before search");
                ContextClick(panes[2].Canvas);RunAction("FindSimilar");
                await WaitForResults("pane search");
                Check(results.Reference==samples[2],"right-clicked pane is reference");
                KeyDown(Key.Enter);await Until(()=>picture!=null&&!Comparing&&pending==null,"single from results");
                Check(paths.Count==3&&!paths.Contains(samples[2]),"browse only search results");
                KeyDown(Key.Escape);await WaitForResults("return from single");
                KeyDown(Key.Escape);await Until(()=>!inGallery&&AllLoaded(4),"original comparison restored");
                Check(activePane.File==samples[2]&&panes.Select(p=>p.File).SequenceEqual(samples.Take(4)),"search round trip restores pane selection");
                Click("Compare");await Until(()=>!Comparing&&pending==null,"leave search test comparison");
                KeyDown(Key.S);Click("CancelSearch");await Task.Delay(350);
                Check(results==null&&!inGallery&&current==samples[2],"cancel prevents late results after returning to viewer");
                KeyDown(Key.G);await Until(()=>GalleryReady(samples.Length),"gallery search actions");
                Click("FindDuplicates");await WaitForResults("no duplicates");
                Check(galleryFiles.Count==0&&Get<StackPanel>("GalleryEmpty").IsVisible&&!Get<Button>("Compare").IsEnabled,"empty duplicate results");
                Click("ClearFilters");await Until(()=>GalleryReady(samples.Length),"empty recovery");
                Check(results==null&&Get<Button>("Compare").IsEnabled&&Get<Button>("ClearFilters").IsEnabled,"empty recovery restores controls");
                SearchBox.Text="img 2";await Until(()=>galleryFiles.Count==8,"scope filter");
                FocusGalleryFile(samples[0],false);PickFile(samples[2]);PickFile(samples[0]);
                var filtered=galleryFiles.ToList();
                Click("SimilarPhotos");await WaitForResults("filtered scope");
                Check(results.Scope.SequenceEqual(filtered)&&galleryFiles.Count==1&&galleryFiles[0]==samples[2],"gallery visual search respects filename filter");
                KeyDown(Key.H);Check(results!=null&&marks.Get(samples[2]).Favorite&&galleryFiles.Count==1,"favorite without discarding search results");
                KeyDown(Key.Escape);await Until(()=>GalleryReady(filtered.Count),"restore filter");
                Check(SearchBox.Text=="img 2"&&picks.SequenceEqual(new[]{samples[2],samples[0]})&&galleryCursor==samples[0],"restore search text, focus and ordered picks");
                Click("ClearFilters");Click("ClearPicks");HideGallery();
                await DuplicateScenarios(root,samples);
            } finally {
                CancelVisualSearch();
                marks=new PhotoMarks(library+"-unused");
                foreach(var file in Directory.GetFiles(root))File.Delete(file);
                Directory.Delete(root);
            }
        }

        private async Task DuplicateScenarios(string root,string[] samples){
            var aliases=new[]{"湖畔 01.jpg","湖畔 01 - 副本.jpg","湖畔 01 - 备份.jpg","湖畔 01 - 小图.jpg",
                 "光影 02.jpg","光影 02 - 副本.jpg","光影 02 - 旋转.jpg","独立 03.jpg"};
            var files=aliases.Select(n=>Path.Combine(root,n)).ToArray();
            File.Copy(samples[0],files[0]);File.Copy(files[0],files[1]);File.Copy(files[0],files[2]);
            MakeVariant(files[0],files[3],720,0);
            File.Copy(samples[4],files[4]);File.Copy(files[4],files[5]);
            MakeVariant(files[4],files[6],800,90);
            File.Copy(samples[2],files[7]);
            var original=files.Select(f=>File.GetLastWriteTimeUtc(f)).ToArray();
            Open(files);await Until(()=>paths.Count==files.Length&&current==files[0]&&picture!=null,"duplicate inputs");
            KeyDown(Key.G);await Until(()=>GalleryReady(files.Length),"duplicates in gallery");
            PickFile(files[1]);Click("FindDuplicates");await WaitForResults("exact matches");
            Check(results.Data.Exact.Count==2&&results.Data.Versions.Count==2,"exact copies separate from compressed and rotated versions");
            Check(results.Groups[0].Count==3&&results.Groups[1].Count==2&&galleryFiles.Count==5,"three and two copies respectively");
            Check(groupHeadings.Count==2&&galleryLayout.Headings.Count==2&&galleryLayout.Headings[1].Top>galleryLayout.Slots[2].Bottom,"separate rows per duplicate group");
            Snapshot("duplicates");
            InvokeChild((Button)groupHeadings[1].Children[0]);await Until(()=>AllLoaded(2),"compare second group");
            Check(panes[0].File==files[4]&&panes[1].File==files[5],"group compare targets chosen row");
            Check(paths.SequenceEqual(files.Skip(4).Take(2)),"group comparison does not page into unrelated groups");
            KeyDown(Key.Escape);await WaitForResults("back to duplicates");
            Click("MoreMatches");await WaitForResults("edited versions");
            Check(results.Alternative&&galleryFiles.Count==4&&!galleryFiles.Contains(files[1])&&!galleryFiles.Contains(files[5]),"versions collapse exact copies");
            Snapshot("versions");
            win.Width=690;win.Height=440;await Task.Delay(350);
            Snapshot("versions-small");
            Check(Scroller.ActualHeight>180&&Get<Button>("MoreMatches").IsVisible&&Get<TextBlock>("ResultTitle").ActualWidth>120,"compact group controls and list");
            win.Width=1200;win.Height=790;await Task.Delay(290);
            Click("MainMatches");await WaitForResults("return to exact matches");
            FocusGalleryFile(files[0],true);KeyDown(Key.C);await Until(()=>AllLoaded(3),"compare first group by keyboard");
            Check(panes.Select(p=>p.File).SequenceEqual(files.Take(3)),"C compares entire focused group");
            KeyDown(Key.Escape);await WaitForResults("back to group");
            ContextClick(galleryCards[files[1]].Root);RunAction("CopyPath");
            Check(testClipboard.GetText()==files[1],"right click copies exact duplicate path");
            Check(original.SequenceEqual(files.Select(f=>File.GetLastWriteTimeUtc(f))),"checking and comparing preserves all photo timestamps");
            File.Copy(files[7],files[2],true);
            KeyDown(Key.F5);await WaitForResults("duplicate refresh");
            Check(results.Data.Exact.Count==3&&results.Data.Exact.All(g=>g.Count==2),"refresh recalculates changed groups");
            Click("Gallery");await Until(()=>GalleryReady(files.Length),"restore gallery");
            Check(picks.SequenceEqual(new[]{files[1]})&&Get<Border>("GalleryToolbar").IsVisible,"restore previous picks after checking duplicates");
            SearchBox.Text="湖畔";await Until(()=>galleryFiles.Count==4,"filter lake set");
            Click("FindDuplicates");await WaitForResults("restricted duplicate check");
            Check(results.Scope.Count==4&&results.Data.Exact.Count==1&&galleryFiles.Count==2,"only filtered items checked");
            KeyDown(Key.Escape);Click("ClearFilters");Click("ClearPicks");
            Click("FindDuplicates");Click("CancelSearch");
            Check(results==null&&Get<Button>("ClearFilters").Visibility==Visibility.Visible,"cancel restores filter recovery");
            FocusGalleryFile(files[0],false);KeyDown(Key.S);
            Open(samples,false,true);
            await Until(()=>inGallery&&GalleryReady(samples.Length)&&paths.SequenceEqual(samples),"replace folder during search");
            await Task.Delay(350);
            Check(results==null&&galleryFiles.SequenceEqual(samples)&&Get<Border>("GalleryToolbar").IsVisible,"no stale scope or results after folder switch");
            Open(new[]{files[0],files[4]});
            await Until(()=>inGallery&&GalleryReady(2)&&current==files[0],"unrelated pair");
            FocusGalleryFile(files[0],false);KeyDown(Key.S);await WaitForResults("below threshold");
            Check(galleryFiles.Count==0&&results.Data.Ranked.Count==1,"no strong match is a valid result");
            Click("ClearFilters");await WaitForResults("all fallback");
            Check(results.Alternative&&galleryFiles.Single()==files[4],"broaden search from empty result");
            KeyDown(Key.Escape);HideGallery();
            Open(samples,false,true);
            await Until(()=>!inGallery&&picture!=null&&current==samples[0]&&paths.Count==samples.Length,"release duplicate fixtures");
            await Task.Delay(200);
        }
    }
}
