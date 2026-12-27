using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Shell;
using Microsoft.Win32;
namespace Shijing {
    internal sealed partial class Viewer {
        private readonly Window win;
        private readonly Grid stage;
        private readonly Image photo;
        private readonly StackPanel strip;
        private readonly Border prefs;
        private Preferences options;
        private readonly LatestWork front=new LatestWork(), ahead=new LatestWork(), thumbs=new LatestWork();
        private readonly DecodeStore cache=new DecodeStore(192), miniCache=new DecodeStore(20);
        private readonly DispatcherTimer tipTimer=Timer(1700), browseTimer=Timer(115), busyTimer=Timer(200);
        private CancellationTokenSource scan;
        private List<string> paths=new List<string>();
        private int index=-1, direction=1, session, turn, stripGeneration;
        private volatile bool closed;
        private string current, pending;
        private Picture picture;
        private GifPlayback gif;
        private bool originalRequested, animatedFrame;
        private bool adjusting,explicitSelection,collectingFolder;
        private volatile int previewEdge=1536;
        private static DispatcherTimer Timer(int ms){return new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(ms)};}
        private T Get<T>(string key) where T:class { return (T)win.FindName(key); }
        private void FocusViewer(){Get<Grid>("Root").Focus();}
        private void Show(string key,bool visible){Get<UIElement>(key).Visibility=visible?Visibility.Visible:Visibility.Collapsed;}
        private void On(string key,Action callback){Get<Button>(key).Click+=delegate{callback();};}
        private void Text(string key,string value){Get<TextBlock>(key).Text=value??"";}
        private static SolidColorBrush Brush(string color) {
            var b=(SolidColorBrush)new BrushConverter().ConvertFromString(color);b.Freeze();return b;
        }
        private void Later(Action callback) {
            if(!closed&&!win.Dispatcher.HasShutdownStarted)win.Dispatcher.BeginInvoke(callback);
        }
        private void Tip(string text) {
            Text("TipText",text);Show("Tip",true);tipTimer.Stop();tipTimer.Start();
        }
        internal Viewer(Window window){
            win=window;
            win.MaxHeight=double.PositiveInfinity;
            win.Width=Math.Max(win.MinWidth,Math.Min(win.Width,SystemParameters.WorkArea.Width*.93));
            win.Height=Math.Max(win.MinHeight,Math.Min(win.Height,SystemParameters.WorkArea.Height*.93));
            stage=Get<Grid>("Stage");photo=Get<Image>("Photo");strip=Get<StackPanel>("Thumbs");
            prefs=Get<Border>("Prefs");
            Get<Image>("Logo").Source=win.Icon;
            RenderOptions.SetBitmapScalingMode(Get<Image>("Logo"),BitmapScalingMode.HighQuality);
            options=Preferences.Load();
            HookControls();
            ApplyOptions();
            tipTimer.Tick+=delegate{Show("Tip",false);tipTimer.Stop();};
            busyTimer.Tick+=delegate{busyTimer.Stop();if(pending!=null){Text("TipText","正在读取 "+Path.GetFileName(pending));Show("Tip",true);}};
            browseTimer.Tick+=delegate{browseTimer.Stop();LoadNearby();};
            win.Closed+=delegate{
                closed=true;if(scan!=null)scan.Cancel();if(pathScan!=null)pathScan.Cancel();StopGif();
                ClosePeek();StopLens();ResetSingleDetail();
                StopLibraryMonitor();albumSyncTimer.Stop();CancelSorting();FinishMarquee(false);previewStore.Invalidate();
                CancelReaderOpen();ReleaseReader();FlushPlaces();CloseShelf();
                BeginCopy();CloseWords();StopIndexing();CancelVisualSearch();CancelCards();searchTimer.Stop();CloseQuick();
                ClearComparison();
                front.Replace(null);ahead.Replace(null);thumbs.Replace(null);
                browseTimer.Stop();tipTimer.Stop();busyTimer.Stop();
            };
            stage.SizeChanged+=delegate{
                previewEdge=DisplayEdge(stage.ActualWidth,stage.ActualHeight,Dpi);
                Position();
            };
            win.SizeChanged+=delegate{
                CloseQuick();
                SizeViewerControls();
                Show("CompareHint",win.ActualWidth>=928);
                Show("FolderLabel",win.ActualWidth>=890);
                Show("GalleryLabel",win.ActualWidth>=755);
                Show("CompareLabel",win.ActualWidth>=825);
                SizeReaderControls();
                Show("GalleryGuide",LibraryWidth>790);
                if(index>=0)ScheduleNearby();
            };
            win.Loaded+=delegate{UpdateChrome();SizeViewerControls();Position();};
            Show("Demo",DemoFiles().Length>0);
        }

        private void BeginOpen(bool selected){
            ClosePeek();StopLens();pageWheel.Clear();stripWheel.Clear();
            CancelHomeLookup();
            CancelReaderOpen();ReleaseReader();
            CloseShelf();galleryFromShelf=false;readerFromShelf=false;multipleAlbums=false;albumTitle=null;
            // Clearing an old gallery can briefly reactivate its comparison
            // pane. Do not let that replace the last intentional visit.
            canRecordGroup=false;
            StopLibraryMonitor();activeAlbum=null;activeGroup=null;materialAlbums=null;observedFolder=null;openListing=null;
            CloseQuick();CloseDetails();
            ResetGallery();
            CloseLocation();
            ClearComparison();
            ResetPlaceTracking(!selected);
            explicitSelection=selected;
            collectingFolder=false;
            if(scan!=null)scan.Cancel();
            scan=new CancellationTokenSource();
            ++session;
            Interlocked.Increment(ref turn);Interlocked.Increment(ref stripGeneration);
            busyTimer.Stop();browseTimer.Stop();StopGif();EndPan();
            tipTimer.Stop();Show("Tip",false);
            ClosePrefs();
            strip.Children.Clear();
            index=-1;paths=new List<string>();pending=current=null;
            Show("Failure",false);Show("Welcome",false);ClearPicture();
            Text("NameBar","正在打开…");Get<TextBlock>("NameBar").ToolTip=null;
            Text("Info","");Text("Count","");
            win.Title="拾景";UpdateChrome();
        }

        internal async void Open(string[] input,bool compareAfter=false,bool demo=false){
            if(input==null||input.Length==0)return;
            CancelHomeLookup();
            if(Reading||input.Any(ReaderBook.ArchiveName)){
                await OpenReaderInput(input,false,CancellationToken.None);
                return;
            }
            BeginOpen(input.Length>1&&!demo);
            canRecordGroup=!demo&&input.Length==1;
            CancellationToken token=scan.Token;
            int id=session;
            try {
                string first=compareAfter?null:await Task.Run(()=>PhotoCatalog.First(input),token);
                if(closed||session!=id)return;
                if(first!=null) {
                    collectingFolder=input.Length==1;
                    paths.Add(first);Request(0);
                } else Tip("正在读取文件夹…");
                var found=await Task.Run(()=>PhotoCatalog.Collect(input,token),token);
                if(closed||session!=id)return;
                collectingFolder=false;
                if(found.Count==0)throw new IOException("没有找到可浏览的图片。");
                paths=found;
                if(compareAfter&&paths.Count>=2){
                    resumeGallery=false;
                    index=0;
                    EnterComparison(Math.Min(9,paths.Count));
                    if(paths.Count>9)Tip("先显示 9 张，点击缩略图可替换选中格");
                    return;
                }
                int at=first==null?-1:paths.FindIndex(x=>string.Equals(x,first,StringComparison.OrdinalIgnoreCase));
                if(at<0)Request(0);
                else {
                    index=at;UpdateChrome();UpdateCount();ScheduleNearby();
                    if(current==paths[at]&&picture!=null&&pending==null)RecordPhoto(current);
                }
                CompleteGalleryOpen();
            } catch(OperationCanceledException) { }
              catch(Exception ex) {
                if(closed||id!=session)return;
                collectingFolder=false;
                if(paths.Count>0)Tip("暂时只能查看当前图片。"+ex.Message);
                else {
                    if(fullscreen)ToggleFull();
                    Show("Tip",false);Show("Failure",true);Text("NameBar","");Text("ErrorName","无法打开");Text("ErrorText",ex.Message);
                }
            }
        }
        private void ClearPicture(){
            ResetSingleDetail();HideLens();Show("AlphaMat",false);
            picture=null;photo.Source=null;originalRequested=false;
            Get<StackPanel>("Controls").IsEnabled=false;
            Get<TextBlock>("Info").ToolTip=null;
            Get<Button>("Percent").Content="—";
        }
        private void Move(int by) {
            if(index<0||paths.Count<2)return;
            direction=by<0?-1:1;
            if(Comparing){MoveComparison(direction);return;}
            Request((index+by+paths.Count)%paths.Count);
        }
        private bool IsCurrent(int id){return !closed&&Volatile.Read(ref turn)==id;}
        private void Request(int at){
            if(at<0||at>=paths.Count)return;
            if(Comparing){SelectComparison(at);return;}
            int id=Interlocked.Increment(ref turn);
            index=at;
            EndPan();StopGif();ReleaseLens();HideLens();ResetSingleDetail();
            string path=paths[at];
            pending=path;
            RefreshMarkUI();
            tipTimer.Stop();Show("Tip",false);
            busyTimer.Stop();busyTimer.Start();
            Show("Failure",false);
            Get<StackPanel>("Controls").IsEnabled=false;
            UpdateChrome();
            ScheduleNearby();
            int edge=previewEdge;
            front.Replace(delegate{
                if(!IsCurrent(id))return;
                try {
                    Picture next=cache.Get(path,edge);
                    if(!IsCurrent(id))return;
                    Later(delegate{if(IsCurrent(id))Commit(next,path,id,null);});
                } catch(Exception e) {
                    string error=e.Message;
                    Later(delegate{if(IsCurrent(id))Commit(null,path,id,error);});
                }
            });
        }
        private void Commit(Picture next,string path,int id,string error) {
            pending=null;current=path;busyTimer.Stop();tipTimer.Stop();Show("Tip",false);
            string name=Path.GetFileName(path);
            Text("NameBar",name);win.Title=name+"  ·  拾景";UpdateCount();
            Get<TextBlock>("NameBar").ToolTip=path;
            RefreshMarkUI();
            if(inGallery)SetGalleryChrome();
            if(Reading)SetReaderCaption();
            if(next==null) {
                ClearPicture();Show("Failure",true);
                Text("ErrorName","无法显示 "+name);
                Text("ErrorText",error+(paths.Count>1?"  可用方向键继续翻图。":""));
                Text("Info","无法预览");return;
            }
            Show("Failure",false);
            Get<StackPanel>("Controls").IsEnabled=true;
            picture=next;photo.Source=next.Bitmap;
            RecordPhoto(path);
            if(restoreNotice!=null){Tip(restoreNotice);restoreNotice=null;}
            originalRequested=next.Width==next.Bitmap.PixelWidth&&next.Height==next.Bitmap.PixelHeight;
            angle=0;FitImage();UpdateInfo();
            if(Path.GetExtension(path).Equals(".gif",StringComparison.OrdinalIgnoreCase)){
                gif=new GifPlayback(path,frame=>{
                    if(!IsCurrent(id)||gif==null)return;
                    Show("Pause",true);
                    if(!animatedFrame)SizeViewerControls();
                    animatedFrame=true;
                    originalRequested=true;
                    photo.Source=frame;
                    if(lensOn||lensHeld)RefreshLens();
                    if(picture.Width!=frame.PixelWidth||picture.Height!=frame.PixelHeight){
                        picture=new Picture{Bitmap=frame,Width=frame.PixelWidth,Height=frame.PixelHeight};
                        Position();UpdateInfo();
                    }
                },()=>{if(IsCurrent(id)){Show("Pause",false);SizeViewerControls();}});
                if(Reading){readerPaused=true;gif.Paused=true;}
            }
        }
        private void StopGif(){
            if(gif!=null){gif.Dispose();gif=null;}
            animatedFrame=false;
            Show("Pause",false);
            SizeViewerControls();
            Get<Button>("Pause").Content="Ⅱ";
        }
        private void PlayPause(){
            if(gif==null||!gif.IsAnimated)return;
            gif.Paused=!gif.Paused;
            Get<Button>("Pause").Content=gif.Paused?"▶":"Ⅱ";
            Tip(gif.Paused?"动图已暂停":"播放动图");
        }
        private void UpdateCount(){
            if(index<0||pending!=null)return;
            if(current==null)return;
            Text("Count",(index+1).ToString("N0")+" / "+paths.Count.ToString("N0")+"    ·    "+Path.GetExtension(current).TrimStart('.').ToUpperInvariant()+MarkText(marks.Get(current),false));
        }
        private void UpdateInfo(){
            if(picture==null)return;
            string size=picture.Width+" × "+picture.Height;
            Text("Info",size+(string.IsNullOrEmpty(picture.Note)?"":"   ·   "+picture.Note));
            Get<TextBlock>("Info").ToolTip=size+"   "+picture.Note;
        }
        private void ScheduleNearby(){
            Interlocked.Increment(ref stripGeneration);
            browseTimer.Stop();browseTimer.Start();
        }
        private int stripStart=-1;
        private int ThumbCapacity {
            get {return Math.Min(paths.Count,Math.Max(1,Math.Min(15,((int)win.ActualWidth-126)/86)));}
        }
        private int StripLocation(int count){
            int start=Comparing&&stripStart>=0?stripStart:index-count/2;
            return Math.Max(0,Math.Min(paths.Count-count,start));
        }
        private void RevealThumbnail(){
            int total=ThumbCapacity;
            if(index<stripStart||index>=stripStart+total)stripStart=-1;
        }
        private void BrowseThumbnails(int delta) {
            if(!Comparing){Move(delta>0?-1:1);return;}
            int count=ThumbCapacity;
            if(paths.Count<=count||delta==0)return;
            int step=Math.Max(1,count/3)*Math.Max(1,Math.Abs(delta/120));
            int start=StripLocation(count);
            stripStart=Math.Max(0,Math.Min(paths.Count-count,start+(delta>0?-step:step)));
            if(start==stripStart)return;
            browseTimer.Stop();
            InterlockedCancelThumbs();
            LoadNearby();
        }
        private void LoadNearby(){
            if(index<0||paths.Count==0||inGallery||Reading)return;
            var set=paths;
            int idx=index, delta=direction,id=turn,edge=previewEdge;
            if(!Comparing&&set.Count>1)ahead.Replace(delegate{
                foreach(int d in new[]{delta,-delta}) {
                    if(!IsCurrent(id))return;
                    try{cache.Get(set[(idx+d+set.Count)%set.Count],edge);}catch(Exception){}
                    if(set.Count==2)return;
                }
            });
            if(!strip.IsVisible)return;
            int total=ThumbCapacity;
            int start=StripLocation(total);
            if(Comparing)stripStart=start;
            int generation=stripGeneration;
            var slots=new List<Image>();
            var old=new Dictionary<string,ImageSource>(StringComparer.OrdinalIgnoreCase);
            foreach(Button child in strip.Children){
                var im=(Image)((Border)child.Content).Child;
                if(im.Source!=null)old[(string)child.Tag]=im.Source;
            }
            strip.Children.Clear();
            var missing=new List<int>();
            for(int n=0;n<total;n++){
                int pos=start+n;
                string file=set[pos];
                var im=new Image{Width=72,Height=48,Stretch=Stretch.UniformToFill};
                ImageSource ready;
                if(old.TryGetValue(file,out ready))im.Source=ready;else missing.Add(n);
                slots.Add(im);
                var box=new Border{BorderThickness=new Thickness(2),BorderBrush=ThumbBorder(pos),
                    CornerRadius=new CornerRadius(5),Padding=new Thickness(2),Background=Brush("#121518"),Child=im};
                var b=new Button{Width=82,Height=60,Padding=new Thickness(0),Margin=new Thickness(2,0,2,0),
                    Tag=file,Content=box,ToolTip=Path.GetFileName(file)+"\nCtrl + 点击可加入或移出对比"};
                b.Click+=delegate{
                    if(session>0&&paths==set&&pos<paths.Count){
                        if((Keyboard.Modifiers&ModifierKeys.Control)!=0){ToggleCompareItem(pos);return;}
                        direction=pos<index?-1:1;Request(pos);
                    }
                };
                strip.Children.Add(b);
            }
            missing.Sort((a,b)=>Math.Abs(a+start-idx).CompareTo(Math.Abs(b+start-idx)));
            thumbs.Replace(delegate{
                foreach(int n in missing){
                    if(closed||generation!=Volatile.Read(ref stripGeneration))return;
                    var slot=slots[n];
                    string file=set[start+n];
                    try {
                        var mini=miniCache.Get(file,184);
                        Later(delegate{if(generation==stripGeneration)slot.Source=mini.Bitmap;});
                    } catch(Exception) {
                        Later(delegate{
                            if(generation==stripGeneration){
                                var container=slot.Parent as Border;
                                if(container!=null)container.Background=Brush("#52383E");
                            }
                        });
                    }
                }
            });
        }
    }
}
