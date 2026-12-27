using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Shijing {
    internal sealed partial class Viewer {
        private static IEnumerable<Button> SourceButtons(DependencyObject parent){
            for(int n=0;n<VisualTreeHelper.GetChildrenCount(parent);n++){
                var child=VisualTreeHelper.GetChild(parent,n);
                if(child is Button)yield return (Button)child;
                else foreach(var b in SourceButtons(child))yield return b;
            }
        }
        private void FolderAction(string id){
            var list=Get<StackPanel>("IndexList");
            list.UpdateLayout();
            var button=SourceButtons(list).Single(b=>AutomationProperties.GetAutomationId(b)==id);
            if(!button.IsEnabled)throw new Exception("Disabled folder action "+id);
            InvokeChild(button);
        }
        private async Task SettledIndex(int count,string operation){
            await Until(()=>!indexChanging,operation);
            await Task.Delay(120);
            Log(Get<TextBlock>("IndexMessage").Text);
            Check(smartFolders.Count==count,operation);
        }
        private async Task SmartTemporary(string receipt,string other,string second,string folder,ModelPack model){
            contentSearch=new ContentSearch(new ModelPack(Path.Combine(folder,"none")));
            Click("WelcomeSmart");await Task.Delay(130);
            Check(SmartActive&&results.Mode==SmartMode.Words&&Get<StackPanel>("SmartActions").IsVisible&&!smart.Index.Exists,
                "welcome search with no open file or optional model");
            Check(SmartDrop(new[]{folder}),"empty search accepts a temporary directory");
            await Until(()=>results.Pending==null&&results.Scope.Count>0,"temporary directory ready");
            Check(results.Scope.Count==3&&results.IndexRoot==null&&!smart.Index.Exists,"temporary group remains unindexed");
            QueryBox.Text="付款";Click("SearchGo");
            await WaitForResults("OCR-only in temp group");
            Log("Analyzed "+results.Data.Analyzed+" skipped "+results.Data.Skipped+" empty "+results.Data.NoText+" matched "+
                String.Join(" / ",results.Data.Ranked.Select(f=>Path.GetFileName(f.File)+" "+f.Excerpt)));
            if(galleryFiles.Count!=2){
                foreach(var file in results.Scope)Log(Path.GetFileName(file)+" "+await Task.Run(()=>new LocalOcr().Read(FoundPhoto.Inspect(file),System.Threading.CancellationToken.None)));
            }
            Check(galleryFiles.Count==2&&galleryFiles.Contains(receipt)&&galleryFiles.Contains(second)&&!galleryFiles.Contains(other),
                "real text matches, misleading filename ignored");
            Check(!Get<Border>("ResultSwitch").IsVisible&&results.Displayed[receipt].Excerpt.Contains("付款"),
                "no irrelevant all-candidates switch for OCR");
            Check(smart.CachedCount==3&&!smart.Index.Exists,"temporary search does not persist OCR");
            Snapshot("smart-words-lite");
            ContextClick(galleryCards[receipt].Root);testClipboard=null;RunAction("CopyWords");
            await Until(()=>testClipboard!=null,"copy OCR result");
            Check(testClipboard.GetText().Contains("付款")&&testClipboard.GetText().Contains("236581"),
                "copy full recognized text into simulated Unicode clipboard");
            Click("SmartFilter");RunAction("Shape2");await WaitForResults("filter by portrait");
            Check(galleryFiles.Count==0&&Get<Button>("ClearFilters").Content.ToString()=="重置筛选",
                "no results because of an orientation filter offers clear");
            Click("ClearFilters");await WaitForResults("reset orientation");
            Check(galleryFiles.Count==2&&!results.HasFilter,"reset filters without repeating recognition");
            QueryBox.Text="付款 2365";Click("SearchGo");await WaitForResults("multi-keyword OCR");
            Check(galleryFiles.Single()==receipt,"separate OCR terms must both appear");
            QueryBox.Text="没写过的词";Click("SearchGo");await WaitForResults("no text");
            Check(galleryFiles.Count==0&&Get<Button>("ClearFilters").Content.ToString()=="换个词试试","empty text search offers edit");
            Click("ClearFilters");
            Check(results.Query==""&&QueryBox.Text=="没写过的词","preserve editable phrase on retry");
            Click("Gallery");
            Check(!inGallery&&paths.Count==0&&Get<StackPanel>("Welcome").IsVisible,"return to empty viewer from OCR group");
            contentSearch=new ContentSearch(model);
        }
        internal async Task ExerciseSmart(string path){
            logFile=path;
            var qa=Path.GetDirectoryName(path);
            string root=Path.Combine(qa,"找图测试-"+Guid.NewGuid().ToString("N").Substring(0,8));
            var bills=Path.Combine(root,"01 截图");
            var photos=Path.Combine(root,"02 旅行");
            Directory.CreateDirectory(bills);Directory.CreateDirectory(photos);
            var first=Path.Combine(bills,"记录 01.png");
            var second=Path.Combine(bills,"记录 02.png");
            var other=Path.Combine(bills,"付款.png");
            var model=new ModelPack(Path.GetFullPath(Path.Combine(qa,@"..\..\发布\Shijing.Model")));
            var library=Path.Combine(root,"独立收藏.sqlite3");
            marks=new PhotoMarks(library);
            win.Width=1200;win.Height=790;cardWidth=270;
            BeginOpen(false);Show("Welcome",true);resumeGallery=false;
            try{
                SmartFixtures.Screenshot(first,"您的订单已付款成功","月光书店   订单编号  236581");
                SmartFixtures.Screenshot(second,"付款记录","山谷咖啡   订单编号  508172",false,2);
                SmartFixtures.Screenshot(other,"图书借阅提醒","请在月底之前归还图书",false,1);
                File.Copy(first,Path.Combine(qa,"smart-ocr-sample.png"),true);
                string sampleFolder=Path.Combine(qa,"智能找图样例");
                Directory.CreateDirectory(sampleFolder);
                File.Copy(first,Path.Combine(sampleFolder,"记录 01.png"),true);
                File.Copy(second,Path.Combine(sampleFolder,"记录 02.png"),true);
                File.Copy(other,Path.Combine(sampleFolder,"付款.png"),true);
                bool chinese=false;
                try{chinese=new LocalOcr().Language.StartsWith("zh");}catch(IOException){}
                if(!chinese){Log("SKIP no Chinese Windows OCR, semantic tests run separately");return;}
                await SmartTemporary(first,other,second,bills,model);
                if(!model.Available){Log("SKIP full model features");return;}
                var sources=DemoFiles();
                var copies=new List<string>();
                foreach(var file in sources){
                    var copy=Path.Combine(photos,Path.GetFileName(file));
                    File.Copy(file,copy);copies.Add(copy);
                }
                Click("WelcomeSmart");await Task.Delay(130);
                Check(results.Mode==SmartMode.Scene&&Get<StackPanel>("SmartActions").IsVisible,"welcome page offers local index and temporary group");
                Snapshot("smart-start");
                Click("AddSmartFolder");await Task.Delay(90);
                Check(IndexPanelOpen&&Get<CheckBox>("IndexWords").IsChecked==false,"saved OCR opt-in is off in Full");
                SmartPathBox.Text="not a local path";Click("BuildIndex");
                Check(!indexChanging&&!smart.Index.Exists&&Get<TextBlock>("IndexMessage").Text.Contains("本机"),"invalid path never creates an index");
                KeyDown(Key.Escape);
                Check(!IndexPanelOpen&&SmartActive,"escape closes only folder manager");
                Click("ManageSources");
                Check(SmartDrop(new[]{photos})&&SmartPathBox.Text==photos,"drop folder into manager without starting a scan");
                SmartPathBox.Text="\""+photos+"\"";Click("BuildIndex");
                Check(indexChanging&&Get<Button>("PauseIndex").IsVisible&&!Get<Button>("BuildIndex").IsEnabled,"quoted path starts only one indexing task");
                Click("PauseIndex");await Task.Delay(180);
                Check(indexTask.Paused&&Get<Button>("PauseIndex").Content.ToString()=="继续","pause while indexing");
                Snapshot("smart-paused");
                Click("DismissSmart");await Task.Delay(90);
                Check(indexChanging&&!IndexPanelOpen&&indexTask.Paused,"dismiss keeps current job state");
                Click("ManageSources");Click("PauseIndex");
                await SettledIndex(1,"resume and finish indexing a local folder");
                Check(smartFolders[0].Images==copies.Count&&!smartFolders[0].ReadText,"all wallpaper features, no unsolicited OCR");
                SetIndexPath(bills);Get<CheckBox>("IndexWords").IsChecked=true;
                Click("BuildIndex");
                await SettledIndex(2,"second folder joins index");
                Check(smartFolders[0].Texts==3&&smartFolders[0].Images==3&&results.IndexRoot=="","all folders after adding two roots");
                Snapshot("smart-folders");
                win.Width=690;win.Height=440;await Task.Delay(220);
                Snapshot("smart-folders-small");
                Check(Get<ScrollViewer>("IndexScroll").ViewportHeight>38&&Get<TextBlock>("IndexMessage").IsVisible,
                    "short window can scroll source list and see job status");
                KeyDown(Key.Escape);
                Click("QueryWater");await WaitForResults("cross folder search");
                Check(results.Data.Analyzed==copies.Count+3&&galleryFiles.Count==5&&galleryFiles.All(f=>f.StartsWith(photos)),
                    "water search across two indexed folders");
                Check(contentSearch.CachedCount==0&&Scroller.ViewportHeight>180,"compact search is usable with no image inference");
                win.Width=1200;win.Height=790;await Task.Delay(260);
                Snapshot("smart-water");
                Check(Scroller.ScrollableHeight<1,"all five water hits fit at default size");
                var firstLake=galleryCursor;
                Click("SmartFilter");await Task.Delay(90);Snapshot("smart-filters");RunAction("Top20");
                Check(results.Limit==20&&!results.Alternative,"increase preferred result limit");
                Click("SmartFilter");RunAction("SmartHD");
                Check(results.HD&&galleryFiles.All(f=>Math.Max(results.Displayed[f].Width,results.Displayed[f].Height)>=1920),
                    "filter on original resolution");
                Click("SmartFilter");RunAction("SmartReset");await WaitForResults("reset smart filters");
                ChangeMark(firstLake,MarkField.Favorite,0);
                Click("SmartFilter");RunAction("SmartLoved");await WaitForResults("filter to favorites");
                Check(galleryFiles.Single()==firstLake,"favorites filter uses existing local library");
                Click("SmartFilter");RunAction("SmartReset");await WaitForResults("back to water results");
                KeyDown(Key.Enter);await Until(()=>!inGallery&&current==firstLake&&picture!=null,"open result from empty viewer");
                KeyDown(Key.Escape);await WaitForResults("restore indexed results");
                Check(galleryCursor==firstLake&&results.IndexRoot==""&&QueryBox.Text=="水","return to same result, query and scope");
                ContextClick(galleryCards[firstLake].Root);RunAction("FindExample");await WaitForResults("image to image");
                Check(results.Mode==SmartMode.Example&&results.Example==firstLake&&galleryFiles.Count==4&&
                    !results.Data.Ranked.Any(f=>f.File==firstLake)&&Get<Image>("ExampleImage").Source!=null,"use a search result as the new reference");
                Snapshot("smart-example");
                var exampleHit=galleryCursor;
                KeyDown(Key.Enter);await Until(()=>!inGallery&&current==exampleHit&&picture!=null,"inspect matching image");
                Click("QuickSmart");await WaitForResults("back via toolbar");
                Check(results.Example==firstLake&&galleryCursor==exampleHit,"toolbar returns to last example without opening another picker");
                KeyDown(Key.C);await Until(()=>AllLoaded(2),"image-to-image comparison");
                Check(panes[0].File==firstLake&&panes[1].File!=firstLake,"compare the example and a hit side by side");
                KeyDown(Key.Escape);await WaitForResults("return from image match comparison");
                Check(SmartDrop(new[]{first}),"image drop handled in reference mode");
                await WaitForResults("different example");
                Check(results.Example==first&&galleryFiles.First().StartsWith(bills)&&!galleryFiles.Contains(first),"replace reference via drop");
                Click("ModeWords");QueryBox.Text="付款";Click("SearchGo");await WaitForResults("saved OCR lookup");
                Check(results.Data.OcrDisabled==copies.Count&&results.Data.Analyzed==3&&galleryFiles.Count==2,
                    "only OCR-enabled sources searched for text");
                Snapshot("smart-words");
                Click("SmartScope");await Task.Delay(70);Snapshot("smart-scope");
                RunAction("ScopeSaved1");await WaitForResults("disable words");
                Check(results.Data.OcrDisabled==copies.Count&&galleryFiles.Count==0&&Get<Button>("ClearFilters").Content.ToString()=="管理文件夹",
                    "switching to unrecognized source offers consent settings");
                Click("ClearFilters");await Task.Delay(170);FolderAction("Configure1");
                Check(SmartPathBox.Text==photos&&Get<CheckBox>("IndexWords").IsChecked==false,"edit correct source settings");
                Click("DismissSmart");Click("SmartScope");RunAction("ScopeEvery");
                await WaitForResults("resume text search");
                Click("Gallery");await Task.Delay(180);
                Check(!inGallery&&results==null&&current==null&&paths.Count==0&&picture==null&&Get<StackPanel>("Welcome").IsVisible,
                    "exit after viewing indexed result restores empty opening state");
                smartFolders.Clear();
                Click("WelcomeSmart");await Until(()=>smartFolders.Count==2&&Get<StackPanel>("ContentExamples").IsVisible,"reopen saved folders");
                Click("ModeWords");QueryBox.Text="付款";Click("SearchGo");await WaitForResults("find after reopening");
                Check(galleryFiles.Count==2,"reopen same index without scanning folders");
                File.Copy(other,first,true);KeyDown(Key.F5);await WaitForResults("skip stale text");
                Check(!galleryFiles.Contains(first)&&results.Data.PendingCount==1,"replacement hidden before refresh");
                Click("ManageSources");await Task.Delay(130);FolderAction("RefreshSource0");
                await SettledIndex(2,"incremental refresh");
                Click("DismissSmart");await WaitForResults("fresh text after refresh");
                Check(galleryFiles.Single()==second&&results.Data.PendingCount==0,"changed screenshot reanalyzed");
                Click("ManageSources");await Task.Delay(130);FolderAction("RemoveSource0");
                Check(removeId==smartFolders[0].Id&&smartFolders.Count==2,"confirm before removing index");
                FolderAction("RemoveSource0");await SettledIndex(1,"remove first source");await Task.Delay(120);
                FolderAction("RemoveSource0");FolderAction("RemoveSource0");await SettledIndex(0,"remove remaining source");
                Check(File.Exists(first)&&File.Exists(firstLake)&&marks.Get(firstLake).Favorite,"remove leaves original images and favorites intact");
                Click("DismissSmart");Click("Gallery");
                Open(sources,false,true);
                await Until(()=>paths.Count==sources.Length&&current==sources[0]&&picture!=null,"viewer as source");
                Check(Get<Button>("QuickSmart").IsVisible,"direct smart entry in normal viewer");
                Click("QuickSmart");
                Check(SmartActive&&results.Scope.Count==sources.Length&&!Get<Button>("QuickSmart").IsVisible,
                    "viewer toolbar opens current group without duplicate controls");
                Click("Gallery");
                ContextClick(Get<Canvas>("Surface"));RunAction("FindExample");
                await WaitForResults("contextual reference from viewer");
                Check(results.IndexRoot==null&&results.Example==sources[0]&&!galleryFiles.Contains(sources[0]),"local reference from single viewer");
                Click("ModeWords");QueryBox.Text="文字";Click("SearchGo");Click("ModeScene");Click("QueryWater");
                await WaitForResults("cancel recognition between modes");
                Check(galleryFiles.Count==5&&results.Mode==SmartMode.Scene&&results.Query=="水","late OCR cannot replace scene results");
                Click("ModeExample");Click("UseCurrentImage");await WaitForResults("current image button");
                Check(results.Example!=null&&Get<StackPanel>("ExampleEditor").IsVisible,"select current image as example");
                Click("Gallery");
                Check(!inGallery&&current==sources[0]&&paths.Count==sources.Length&&results==null,"return to pre-search image set");
            }finally{
                if(indexChanging)StopIndexing();
                marks=new PhotoMarks(library+".unused");
                if(!indexChanging&&File.Exists(smart.Index.Database))File.Delete(smart.Index.Database);
                smartFolders.Clear();
                if(!indexChanging)Directory.Delete(root,true);
            }
        }
    }
}
