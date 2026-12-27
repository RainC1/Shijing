using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Shijing {
    internal sealed partial class Viewer {
        private static string WithoutGaps(string value){return String.Concat(value.Where(c=>!Char.IsWhiteSpace(c)));}
        private async Task AwaitWords(WordMode mode){
            var clock=Stopwatch.StartNew();
            while(wordJob!=null&&clock.ElapsedMilliseconds<40000)await Task.Delay(25);
            if(wordMode!=mode||wordCurrent==null||wordJob!=null)
                throw new Exception("No OCR result for "+mode+" "+Get<TextBlock>("WordMessage").Text);
            Log(mode+" "+wordCurrent.Original.Milliseconds+" ms, "+wordCurrent.Original.Lines+" regions in "+Path.GetFileName(wordFile));
            Log(wordCurrent.Original.Text);
            await Task.Delay(75);
        }
        private void SelectWords(WordMode mode){
            var choice=Get<RadioButton>("Word"+mode);
            if(!choice.IsEnabled)throw new Exception("Expected OCR model: "+mode);
            choice.IsChecked=true;
        }
        internal async Task ExerciseWords(string path){
            logFile=path;
            string root=Path.GetDirectoryName(path);
            var previous=options;
            var oldMarks=marks;
            string dir=Path.Combine(root,"ocr-examples");
            Directory.CreateDirectory(dir);
            string ticket=Path.Combine(dir,"倾斜入场券.png");
            string small=Path.Combine(dir,"小字取件提醒.png");
            string clear=Path.Combine(dir,"透明底白字.png");
            string blank=Path.Combine(dir,"空白页.png");
            string tall=Path.Combine(dir,"长截图.png");
            try{
                ReturnHome();trackPlacesForTest=false;
                options=new Preferences();options.Save();ApplyOptions();
                marks=new PhotoMarks(Path.Combine(root,"test-ocr-marks.sqlite3"));
                win.Width=1200;win.Height=790;
                OcrFixtures.Ticket(ticket);OcrFixtures.Lines(clear,true);
                OcrFixtures.Small(small);OcrFixtures.Blank(blank);
                SmartFixtures.Screenshot(tall,"长截图底部的付款记录","订单编号   288006",true);
                var copy=File.ReadAllBytes(small);
                Open(new[]{small,ticket,clear,blank,tall});
                await Until(()=>picture!=null&&current==small&&paths.Count==5,"show OCR example");
                await Task.Delay(300);
                OcrPack.TestRoot=Path.Combine(root,"absent-ocr");
                options.CopyMode=WordMode.Accurate;
                ContextClick(Get<Canvas>("Surface"));
                RunAction("ReadWords");
                await AwaitWords(WordMode.Quick);
                Check(CopyMode==WordMode.Quick&&WordEditor.Text.Contains("753684")&&!Get<RadioButton>("WordMobile").IsEnabled&&
                    !Get<RadioButton>("WordAccurate").IsEnabled,"without add-ons use Windows and keep the stored preference");
                Snapshot("words-no-pack");
                KeyDown(Key.Escape);
                Check(!WordsOpen&&!closed&&wordCurrent==null&&WordImage.Source==null&&wordPages.Count==0,"escape clears text and preview");
                options.CopyMode=WordMode.Quick;
                OcrPack.TestRoot=null;
                foreach(var source in new[]{OcrPack.Root,Path.GetFullPath(Path.Combine(root,@"..\stage12\Shijing.OCR")),
                       Path.GetFullPath(Path.Combine(root,@"..\..\发布\Shijing.OCR"))}){
                    if(new OcrPack(source,WordMode.Mobile).Available&&new OcrPack(source,WordMode.Accurate).Available){
                        OcrPack.TestRoot=source;break;
                    }
                }
                if(OcrPack.TestRoot==null){Log("SKIP optional PP-OCRv5 integration (no complete pair of packs)");return;}
                Click("Settings");Click("LibraryTab");await Task.Delay(80);
                Check(Get<Button>("WordTry").IsVisible&&Get<TextBlock>("WordInstallState").Text.Contains("高精度"),
                    "installed models have a direct sample entry");
                Snapshot("words-settings");
                Click("WordTry");await AwaitWords(WordMode.Mobile);
                Check(wordFile==WordSample()&&!prefs.IsVisible&&WordEditor.Text.Contains("753684")&&current==small,
                    "built-in sample opens directly without changing the album");
                Click("WordClose");Check(current==small&&paths.Count==5,"built-in sample returns to original photo");
                double score;
                Check(OcrNetwork.Decode(new long[]{0,1,1,0,1,2,0,3},new float[]{1,1,1,1,1,1,1,1},
                    new[]{"","陆"," ","四"},out score)=="陆陆 四"&&score==1,"CTC duplicates, blank and space");
                Check(new OcrPack(OcrPack.Root,WordMode.Mobile).Vocabulary(CancellationToken.None).Length==18385,
                    "full UTF-8 vocabulary with space and supplementary characters");
                testClipboard=null;
                ShowContext(small,new Point(724,124));await Task.Delay(80);Snapshot("words-menu");
                RunAction("ReadWords");
                Check(WordsOpen&&wordJob!=null&&wordMode==WordMode.Mobile&&!Get<Button>("WordCopy").IsEnabled,"preview does not auto-copy");
                await AwaitWords(WordMode.Mobile);
                string enhanced=WordEditor.Text;
                Check(WithoutGaps(enhanced).Contains("北门右侧自提柜")&&enhanced.Contains("753684")&&enhanced.Contains("樱花大道服务站"),
                    "small type and pickup code from mobile model");
                Check(testClipboard==null&&wordCurrent.Draft==enhanced,"preview leaves clipboard untouched");
                Snapshot("words-mobile");
                Click("WordCrop");KeyDown(Key.Escape);
                Check(!wordChoosing&&WordsOpen&&!wordCrop.HasValue,"escape first cancels area selection");
                Click("WordCrop");UseWordSelection(new Rect(4,4,1,1));
                Check(wordChoosing&&wordCurrent.Draft==enhanced,"invalid box leaves current text untouched");
                var view=WordBounds;
                UseWordSelection(new Rect(view.X+view.Width*35/860,view.Y+view.Height*140/480,
                    view.Width*315/860,view.Height*78/480));
                await AwaitWords(WordMode.Mobile);
                Check(wordCrop.HasValue&&WordEditor.Text.Contains("753684")&&!WordEditor.Text.Contains("提醒")&&
                    !WordEditor.Text.Contains("营业")&&wordPages[WordMode.Mobile].Draft==enhanced,
                    "selection uses original pixels and isolates its result");
                Snapshot("words-crop");
                var cut=wordCrop.Value;
                Click("WordPlus");Click("WordFit");
                Check(cut==wordCrop.Value&&Get<System.Windows.Shapes.Rectangle>("WordFrame").IsVisible,
                    "selection follows zoom without changing native coordinates");
                SelectWords(WordMode.Quick);await AwaitWords(WordMode.Quick);
                Check(WordEditor.Text.Contains("753684")&&!WordEditor.Text.Contains("提醒"),"Windows OCR sees same selection");
                SelectWords(WordMode.Accurate);await AwaitWords(WordMode.Accurate);
                Check(WordEditor.Text.Contains("753684")&&!WordEditor.Text.Contains("提醒"),"high accuracy reads just the selection");
                Click("WordCopy");
                Check(testClipboard.GetText()==WordEditor.Text,"copy selection only");
                SelectWords(WordMode.Mobile);Click("WordCrop");
                Check(!wordCrop.HasValue&&wordJob==null&&WordEditor.Text==enhanced&&selectedPages.Count==0,
                    "restore whole picture draft without re-running");
                Click("WordPlus");Check(wordZoom>1&&WordImage.Width>0,"source zoom for proofreading");
                Click("WordFit");Check(wordZoom==1&&wordDx==0&&wordDy==0,"fit resets preview");
                SelectWords(WordMode.Quick);await AwaitWords(WordMode.Quick);Snapshot("words-quick");
                SelectWords(WordMode.Accurate);await AwaitWords(WordMode.Accurate);
                Check(WithoutGaps(WordEditor.Text).Contains("地址北门右侧自提柜")&&WordEditor.Text.Contains("753684"),
                    "server model detects small Chinese text and digits");
                Snapshot("words-accurate");
                SelectWords(WordMode.Mobile);
                Check(wordJob==null&&WordEditor.Text==enhanced,"switch back reuses result locally");
                WordEditor.Select(WordEditor.Text.IndexOf("753684",StringComparison.Ordinal),6);Click("WordCopy");
                Check(testClipboard.GetText()=="753684","only selected text copied");
                AssertNativeFormat(DataFormats.UnicodeText,System.Runtime.InteropServices.ComTypes.TYMED.TYMED_HGLOBAL);
                WordEditor.Text="已校对\r\n"+enhanced;WordEditor.Select(0,0);
                SelectWords(WordMode.Quick);SelectWords(WordMode.Mobile);
                Check(WordEditor.Text.StartsWith("已校对")&&WordEditor.Text.EndsWith(enhanced),"edits isolated per mode");
                Click("WordCopy");Check(testClipboard.GetText()==WordEditor.Text,"copy complete corrected Unicode text");
                Click("WordReset");Check(WordEditor.Text==enhanced,"reset restores original output");
                Click("WordDefault");
                Check(Preferences.Load().CopyMode==WordMode.Mobile&&CopyMode==WordMode.Mobile,"direct copy preference saved");
                win.Width=690;win.Height=440;await Task.Delay(230);
                foreach(var name in new[]{"WordCopy","WordClose","WordPinned","WordViewport","WordEditor","WordAccurate","WordCrop"})
                    AssertInside(name,"WordPanel");
                Snapshot("words-small");
                KeyDown(Key.Right);Check(current==small&&WordsOpen,"editing keys cannot turn the underlying page");
                PressOn(Get<Grid>("WordShade"));
                Check(!WordsOpen&&current==small&&WordEditor.Text.Length==0,"outside click closes without moving the photo");
                win.Width=1200;win.Height=790;await Task.Delay(130);
                Click("Settings");Click("Defaults");Click("Done");
                Check(options.CopyMode==WordMode.Mobile,"viewing defaults retain OCR choice");
                testClipboard=null;ContextClick(Get<Canvas>("Surface"));RunAction("CopyWords");
                await Until(()=>wordCopyJob==null,"direct copy");
                Check(testClipboard!=null&&testClipboard.GetText()==enhanced,"direct copy uses selected engine without preview edits");
                CopyWords(tall);CopyItem(ticket,CopyChoice.Name);
                await Task.Delay(600);
                Check(testClipboard.GetText()==Path.GetFileName(ticket),"late direct OCR does not overwrite a newer copy");
                OpenWords(blank);await AwaitWords(WordMode.Mobile);
                Check(!Get<Button>("WordCopy").IsEnabled&&WordEditor.Text.Length==0&&testClipboard.GetText()==Path.GetFileName(ticket),
                    "blank result never changes clipboard");
                Click("WordClose");
                OpenWords(tall);SelectWords(WordMode.Accurate);await Task.Delay(120);
                KeyDown(Key.Escape);Check(!WordsOpen&&wordJob==null,"cancel in-flight recognition");
                OpenWords(ticket);await AwaitWords(WordMode.Mobile);Snapshot("words-ticket");
                string angled=WithoutGaps(WordEditor.Text);
                Check(angled.Contains("湖畔音乐会")&&angled.Contains("地点星光花园东门")&&angled.Contains("867251")&&!angled.Contains("星星光"),
                    "tilted Chinese event ticket and adjacent date fields");
                SelectWords(WordMode.Accurate);await AwaitWords(WordMode.Accurate);Snapshot("words-ticket-accurate");
                Check(WordEditor.Text.Contains("19:30")&&WordEditor.Text.Contains("星光花园东门"),"high accuracy slanted text");
                Click("WordClose");
                KeyDown(Key.G);await Until(()=>GalleryReady(5),"OCR gallery");
                ContextClick(galleryCards[clear].Root);RunAction("ReadWords");await AwaitWords(WordMode.Mobile);
                Check(wordFile==clear&&WordEditor.Text.Contains("夜间列车")&&WordEditor.Text.Contains("D825"),
                    "gallery extraction uses right-clicked transparent image");
                Snapshot("words-transparent");
                KeyDown(Key.Escape);Check(inGallery&&galleryFiles.Count==5,"return to same gallery");
                OpenWords(tall);await AwaitWords(WordMode.Mobile);
                string longText=WithoutGaps(WordEditor.Text);
                Check(longText.Contains("长截图底部的付款记录")&&longText.Contains("288006")&&
                    longText.Split(new[]{"883768"},StringSplitOptions.None).Length==2&&
                    longText.Split(new[]{"552987"},StringSplitOptions.None).Length==2,"long screenshot rows and boundary context");
                Click("WordClose");
                Check(File.ReadAllBytes(small).SequenceEqual(copy),"proofreading never writes to the source");
                await CheckOcrPackBoundaries(root);
            }finally{
                CloseWords();BeginCopy();CloseQuick();ReturnHome();OcrPack.TestRoot=null;
                marks=oldMarks;options=previous;options.Save();ApplyOptions();
            }
        }
        private async Task CheckOcrPackBoundaries(string root){
            var dir=Path.Combine(root,"bad-pack-"+Guid.NewGuid().ToString("N"));
            var pack=new OcrPack(dir,WordMode.Mobile);
            Directory.CreateDirectory(pack.Folder);
            string[] parts={"detect.onnx","read.onnx","keys.txt"};
            try{
                foreach(string file in parts)File.WriteAllBytes(Path.Combine(pack.Folder,file),new byte[]{0,1,2});
                bool failed=false;
                try{using(pack.Open(0,CancellationToken.None)){}}
                catch(IOException){failed=true;}
                Check(failed,"altered model rejected before evaluation");
                var cancelled=new CancellationToken(true);
                bool stopped=false;
                try{using(pack.Open(1,cancelled)){}}
                catch(OperationCanceledException){stopped=true;}
                Check(stopped,"cancelled model is not loaded");
                OcrPack.TestRoot=dir;
                OpenWords(current);await Until(()=>wordJob==null,"damaged recognition pack");
                Check(wordCurrent==null&&Get<TextBlock>("WordMessage").Text.Contains("校验失败")&&Get<Button>("WordRetry").IsVisible,
                    "bad pack explains repair and offers a retry");
                SelectWords(WordMode.Quick);await AwaitWords(WordMode.Quick);
                Check(wordCurrent!=null,"switch to Windows after pack error");
                CloseWords();
            }finally{
                foreach(string file in parts)File.Delete(Path.Combine(pack.Folder,file));
                Directory.Delete(pack.Folder);Directory.Delete(dir);
            }
        }
    }
}
