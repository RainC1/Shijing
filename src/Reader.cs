using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using IconPath=System.Windows.Shapes.Path;

namespace Shijing {
    internal sealed partial class Viewer {
        private ReaderBook readerBook;
        private ReadingHistory readerHistory;
        private ReadingOptions readerOptions;
        private ReaderLayout readerLayout;
        private int readerPage;
        private bool readerPaused,readerExternal,readerDirty,readerSaveWarning,readerAdjusting,readerInitializing;
        private CancellationTokenSource readerOpening,readerLifetime;
        private readonly DispatcherTimer readerSaveTimer=Timer(850);
        private readonly string readerDatabase=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
#if SELFTEST
            "test-read-"+Guid.NewGuid().ToString("N")+".sqlite3");
#else
            "Shijing.reading.sqlite3");
#endif
        private bool Reading {get{return readerBook!=null;}}
        private Canvas ReaderViewport {get{return Get<Canvas>("ReaderViewport");}}
        private TextBox ReaderNumber {get{return Get<TextBox>("ReaderNumber");}}
        private ScrollBar ReaderScroll {get{return Get<ScrollBar>("ReaderScroll");}}
        private bool ReaderReady {get{return Reading&&readerLayout!=null&&readerLayout.Boxes.Length>0;}}
        private Point ReaderCenter {get{return new Point(readerLayout.Width*.5,readerLayout.Height*.5);}}
        private int ReaderCount {get{return readerBook.Pages.Count;}}

        private void HookReader(){
            On("Reader",ToggleReader);
            On("ReaderPrev",()=>ReaderSide(-1));
            On("ReaderNext",()=>ReaderSide(1));
            On("ReaderMark",()=>MarkReadingPage(readerPage));
            On("ReaderContents",ToggleReaderDrawer);
            On("ReaderContinuous",()=>ChooseReaderMode(ReadingMode.Continuous));
            On("ReaderSingle",()=>ChooseReaderMode(ReadingMode.Single));
            On("ReaderSpread",()=>ChooseReaderMode(ReadingMode.Spread));
            On("ReaderDir",ChangeReadingDirection);
            On("ReaderWidth",()=>ChooseReaderFit(ReadingFit.Width));
            On("ReaderPage",()=>ChooseReaderFit(ReadingFit.Page));
            On("ReaderPercent",()=>ChooseReaderFit(readerOptions.Fit==ReadingFit.Pixel&&readerOptions.Zoom==1?
                DefaultFit(readerOptions.Mode):ReadingFit.Pixel));
            On("ReaderMore",()=>ZoomReading(1.2,ReaderCenter));
            On("ReaderLess",()=>ZoomReading(1/1.2,ReaderCenter));
            On("ReaderFull",ToggleFull);
            On("ReaderOptions",ShowReadingOptions);
            On("ReaderResume",ResumeReading);
            HookReaderInput();
            HookReaderDrawer();
            readerSaveTimer.Tick+=delegate{SaveReading();};
            ReaderViewport.SizeChanged+=delegate{if(Reading&&!readerInitializing)ReflowReading();};
            Get<Grid>("ReaderTrack").SizeChanged+=delegate{if(ReaderReady)UpdateReadProgress();};
            ReaderScroll.ValueChanged+=delegate{
                if(ReaderReady&&!readerAdjusting){StopReadingMotion();ScrollReading(readerLayout.Left,ReaderScroll.Value);}
            };
        }
        private void ToggleReader(){
            CancelHomeLookup();
            if(shelfOpen){if(shelfBooks)ReturnHome();else ShowShelf(true);return;}
            if(Reading){LeaveReader();return;}
            if(readerOpening!=null){CancelReaderOpen();Show("Tip",false);return;}
            if(inGallery&&searchTimer.IsEnabled)RefreshGallery(true);
            if(inGallery&&galleryFiles.Count==0){Tip("当前列表没有可阅读的图片");return;}
            if(!inGallery&&paths.Count==0){
                ShowShelf(true);
                return;
            }
            StartReadingAt(null);
        }
        private async void StartReadingAt(string file){
            if(inGallery&&results!=null&&results.Pending!=null){
                Tip("请等查找结束后再阅读结果");return;
            }
            var files=new List<string>(inGallery?galleryFiles:paths);
            int at=file!=null?files.IndexOf(file):inGallery?files.IndexOf(galleryCursor):index;
            at=Math.Max(0,at);
            bool folder=!explicitSelection&&(!inGallery?(!fromGallery||canRecordGroup&&results==null&&!allFavorites&&
                groupFiles!=null&&paths.Count==groupFiles.Count):
                !allFavorites&&results==null&&galleryFilter==0&&starMinimum==0&&String.IsNullOrWhiteSpace(SearchBox.Text));
            if(folder&&files.Count==1&&!inGallery&&collectingFolder){
                await OpenReaderInput(files.ToArray(),false,CancellationToken.None);
                return;
            }
            // A combined album can span many directories. Reading a page
            // opens its physical folder so that it can be resumed from Books.
            if(folder&&activeAlbum!=null&&activeAlbum.Recursive&&at<files.Count){
                string target=files[at];
                await PrepareReader(t=>{
                    var pages=PhotoCatalog.Scan(Path.GetDirectoryName(target),t,true);
                    return ReaderBook.FromFiles(pages,Math.Max(0,pages.IndexOf(target)),true,t);
                },false,file!=null,false,CancellationToken.None);
                return;
            }
            await PrepareReader(t=>ReaderBook.FromFiles(files,at,folder,t),false,file!=null,false,CancellationToken.None);
        }
        private async Task OpenReaderInput(string[] input,bool fromBox,CancellationToken cancel){
            bool archive=input.Any(ReaderBook.ArchiveName);
            if(archive&&input.Length>1){Tip("请一次选择一个 ZIP 或 CBZ 漫画包");return;}
            await PrepareReader(delegate(CancellationToken token){
                if(archive)return ReaderBook.FromArchive(input[0],token);
                var files=PhotoCatalog.Collect(input,token);
                var first=PhotoCatalog.First(input);
                int at=first==null?0:files.FindIndex(f=>String.Equals(f,first,StringComparison.OrdinalIgnoreCase));
                return ReaderBook.FromFiles(files,at,input.Length==1,token);
            },true,false,fromBox,cancel);
        }
        private void CancelReaderOpen(){
            if(readerOpening!=null)readerOpening.Cancel();
            readerOpening=null;
        }

        // Keep the current viewer usable until both the book and its initial
        // page metadata are ready. A superseding request owns the next commit.
        private async Task PrepareReader(Func<CancellationToken,ReaderBook> load,bool external,
                bool forcePage,bool fromBox,CancellationToken parent,bool restoring=false){
            CancelReaderOpen();ClosePrefs();CloseQuick();CloseDetails();
            if(!fromBox)CloseLocation();
            SaveReading();
            var job=CancellationTokenSource.CreateLinkedTokenSource(parent);
            readerOpening=job;
            var token=job.Token;
            var history=new ReadingHistory(readerDatabase);
            ReaderBook next=null;
            ReadingPoint? resume=null;
            int first=0;
            if(!fromBox)Tip("正在打开阅读模式…");
            try{
                await Task.Run(delegate{
                    next=load(token);
                    token.ThrowIfCancellationRequested();
                    history.Load(next,token);
                    first=next.Start;
                    if(history.Resume.HasValue&&!forcePage&&
                            (first==0||history.Resume.Value.Page==first)){
                        resume=history.Resume;
                        first=resume.Value.Page;
                    }
                    next.Sizes[first]=next.Inspect(first,token);
                    if(restoring&&next.Sizes[first].Failed)
                        throw new IOException("上次的页面无法读取，请检查文件，或直接打开书籍选择其他页面。");
                    if(!history.Resume.HasValue)history.Options=next.InitialLayout(token);
                    if(history.Options.Mode==ReadingMode.Spread){
                        if(first>0&&!next.Sizes[first-1].Known)next.Sizes[first-1]=next.Inspect(first-1,token);
                        if(first+1<next.Pages.Count&&!next.Sizes[first+1].Known)
                            next.Sizes[first+1]=next.Inspect(first+1,token);
                    }
                },token);
                if(closed||token.IsCancellationRequested||job!=readerOpening)return;
                readerOpening=null;
                if(fromBox)CloseLocation();
                if(shelfOpen){readerFromShelf=shelfBooks;CloseShelf();}
                ReleaseReader();
                EndPan();EndComparePan();ClosePrefs();CloseQuick();FocusViewer();
                readerBook=next;next=null;readerExternal=external;
                readerHistory=history;readerOptions=history.Options.Copy();readerPage=first;
                readerLayout=new ReaderLayout();readerLifetime=new CancellationTokenSource();
                readerPaused=gif!=null&&!gif.Paused;
                if(readerPaused)gif.Paused=true;
                atBottom=false;readerSaveWarning=false;readerDirty=false;
                browseTimer.Stop();ahead.Replace(null);thumbs.Replace(null);
                Show("Tip",false);tipTimer.Stop();
                readerInitializing=true;
                try{
                    UpdateChrome();UpdateReaderButtons();
                    Get<Grid>("Root").UpdateLayout();
                }finally{readerInitializing=false;}
                if(resume.HasValue&&readerOptions.Mode==ReadingMode.Spread)
                    readerLayout.RestoreSpread(resume.Value);
                BuildReading(resume,null,false);
                RecordReading();
                bool offer=!resume.HasValue&&history.Resume.HasValue&&history.Resume.Value.Page!=first;
                Show("ReaderResume",offer);
                if(offer)Get<Button>("ReaderResume").Content="继续上次  ·  第 "+(history.Resume.Value.Page+1)+" 页  →";
                else if(!readerBook.Sizes[first].Failed)RememberReading();
                if(history.ReadError)Tip("阅读记录暂时无法读取");
                else if(resume.HasValue&&(first>0||resume.Value.Y>.001))
                    Tip("已继续上次阅读  ·  第 "+(first+1)+" 页");
            }catch(OperationCanceledException){}
             catch(Exception ex){
                if(!closed&&job==readerOpening&&!token.IsCancellationRequested){
                    string message=ex is IOException?ex.Message:"打开失败，请选择可读取的本地图片、文件夹或漫画包。";
                    if(fromBox)PathProblem(message);
                    else if(shelfOpen){Show("Tip",false);ShelfMessage(message,true);}
                    else Tip(message);
                }
            }finally{
                if(readerOpening==job)readerOpening=null;
                if(next!=null)next.Dispose();
                job.Dispose();
            }
        }
        private void ResumeReading(){
            if(!ReaderReady||!readerHistory.Resume.HasValue)return;
            JumpReading(readerHistory.Resume.Value);
        }
        private void RememberReading(){
            if(!ReaderReady)return;
            readerDirty=true;
            readerSaveTimer.Stop();readerSaveTimer.Start();
        }
        private void SaveReading(){
            readerSaveTimer.Stop();
            if(!ReaderReady||!readerDirty)return;
            RecordReading();
            if(readerHistory.Save(readerBook,readerLayout.Position(readerPage),readerOptions))readerDirty=false;
            else if(!readerSaveWarning&&!closed){
                readerSaveWarning=true;Tip("此目录无法保存阅读进度");
            }
        }
        private void ReleaseReader(){
            if(!Reading)return;
            StopReadingMotion();SaveReading();EndReaderPan();CloseReaderDrawer();
            readerLifetime.Cancel();readerLifetime.Dispose();readerLifetime=null;
            ResetReaderImages();
            if(readerPaused&&gif!=null)gif.Paused=false;
            readerPaused=false;
            readerBook.Dispose();readerBook=null;readerHistory=null;readerLayout=null;
            readerOptions=null;readerExternal=false;
            Show("ReaderResume",false);
        }
        private void LeaveReader(){
            CancelReaderOpen();
            if(!Reading)return;
            if(readerFromShelf){ShowShelf(true,true);return;}
            CloseQuick();ClosePrefs();
            if(fullscreen)ToggleFull();
            string file=readerBook.Pages[readerPage].Source;
            bool zip=readerBook.IsArchive,external=readerExternal&&!zip;
            var files=external?readerBook.OriginalFiles:null;
            bool selection=!readerBook.FolderSource;
            ReleaseReader();FlushPlaces();FocusViewer();
            atBottom=false;Show("Tip",false);
            if(external){
                BeginOpen(selection);resumeGallery=false;
                paths=new List<string>(files);
                Request(Math.Max(0,paths.IndexOf(file)));
                return;
            }
            Text("NameBar",current==null?"":Path.GetFileName(current));
            Get<TextBlock>("NameBar").ToolTip=current;
            win.Title=current==null?"拾景":Path.GetFileName(current)+"  ·  拾景";
            UpdateChrome();
            if(inGallery){
                if(!zip&&galleryFiles.Contains(file))FocusGalleryFile(file,true);
                SetGalleryChrome();return;
            }
            if(Comparing){RefreshActive();DrawComparison();}
            else if(!zip&&file!=current&&paths.Contains(file))Request(paths.IndexOf(file));
            else if(index>=0){Position();ScheduleNearby();}
            else if(Get<StackPanel>("Failure").Visibility!=Visibility.Visible){Show("Welcome",true);RefreshPlaces();}
        }
        private void ReaderChrome(){
            Show("ReaderHost",Reading);Show("ReaderBar",Reading&&(!fullscreen||atBottom));
            Show("ReaderLibrary",Reading);
            Show("Gallery",!Reading);Show("Compare",!Reading&&!shelfOpen);
            bool bookHome=AtHome||shelfOpen;
            string caption=Reading?"退出阅读":shelfOpen&&shelfBooks?"返回首页":bookHome?"书架":"阅读";
            Text("ReaderLabel",caption);
            var toggle=Get<Button>("Reader");
            Accent(toggle,Reading||shelfOpen&&shelfBooks);
            Identify(toggle,"Reader",caption);
            toggle.ToolTip=Reading?"退出阅读  B / Esc":shelfOpen&&shelfBooks?"返回首页  Esc":
                bookHome?"打开阅读书架  B":"阅读漫画与长图  B";
            SizeReaderControls();
            if(!Reading)return;
            Show("CompareBar",false);Show("Previous",false);Show("Next",false);
            Get<Border>("Tip").Margin=new Thickness(32,22,32,fullscreen&&atBottom?78:22);
            SetReaderCaption();
        }
        private void SizeReaderControls(){
            double width=win.ActualWidth;
            Show("ReaderLabel",Reading||shelfOpen||width>=785);
            Show("ReaderZoomTools",width>=915);
            Show("ReaderDir",width>=762);
            Show("ReaderContentsLabel",width>=735);
            Show("ReaderDivider",width>=780);
        }
        private void SetReaderCaption(){
            if(!Reading)return;
            string label=readerBook.Pages[readerPage].Label;
            if(ReaderReady&&!readerLayout.Continuous&&readerLayout.First!=readerLayout.Last)
                label="第 "+(readerLayout.First+1)+" – "+(readerLayout.Last+1)+" 页";
            Text("NameBar",readerBook.Title+"   /   "+label);
            Get<TextBlock>("NameBar").ToolTip=readerBook.Pages[readerPage].Label;
            win.Title=readerBook.Title+"  ·  阅读  ·  拾景";
        }
        private void UpdateReaderButtons(){
            if(!Reading)return;
            var o=readerOptions;
            Accent(Get<Button>("ReaderContinuous"),o.Mode==ReadingMode.Continuous);
            Accent(Get<Button>("ReaderSingle"),o.Mode==ReadingMode.Single);
            Accent(Get<Button>("ReaderSpread"),o.Mode==ReadingMode.Spread);
            Accent(Get<Button>("ReaderWidth"),o.Fit==ReadingFit.Width&&o.Zoom==1);
            Accent(Get<Button>("ReaderPage"),o.Fit==ReadingFit.Page&&o.Zoom==1);
            var directionButton=Get<Button>("ReaderDir");
            Accent(directionButton,o.RightToLeft);directionButton.Content=o.RightToLeft?"右开":"左开";
            directionButton.ToolTip=(o.RightToLeft?"右开，按 ← 向后读":"左开，按 → 向后读")+"  ·  D 切换";
            Identify(Get<Button>("ReaderPrev"),"ReaderPrev",o.RightToLeft?"下一页":"上一页");
            Identify(Get<Button>("ReaderNext"),"ReaderNext",o.RightToLeft?"上一页":"下一页");
            Get<Button>("ReaderPrev").ToolTip=(o.RightToLeft?"下一页":"上一页")+"  ←";
            Get<Button>("ReaderNext").ToolTip=(o.RightToLeft?"上一页":"下一页")+"  →";
            Text("ReaderTotal","/  "+ReaderCount);
            UpdatePageMark();
        }
        private void UpdatePageMark(){
            bool marked=readerHistory.Bookmarks.ContainsKey(readerPage);
            var ribbon=Get<IconPath>("ReaderRibbon");
            ribbon.Stroke=Brush(marked?"#90E5C9":"#CBD0D7");
            ribbon.Fill=marked?ribbon.Stroke:null;
            string title=marked?"移除书签":"添加书签";
            var button=Get<Button>("ReaderMark");
            button.ToolTip=title+"  M";Identify(button,"ReaderMark",title);
        }
    }
}
