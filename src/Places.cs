using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Shijing {
    internal sealed partial class Viewer {
        private readonly FolderHistory places=new FolderHistory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
#if SELFTEST
            "qa-shelves-"+Guid.NewGuid().ToString("N")+".sqlite3"));
        private bool trackPlacesForTest;
#else
            "Shijing.locations.sqlite3"));
#endif
        private readonly DispatcherTimer placeTimer=Timer(550);
        private SavedPlace queuedPlace,observedPlace;
        private bool canRecordGroup,placeWarning,updatingLaunch,confirmClear;
        private string groupDirectory,restoreNotice;
        private bool AtHome{get{return !shelfOpen&&!Reading&&!inGallery&&Get<StackPanel>("Welcome").Visibility==Visibility.Visible;}}

        private void HookPlaces(){
            placeTimer.Tick+=delegate{FlushPlaces();};
            On("GoHome",ReturnHome);
            foreach(var key in new[]{"WelcomeAlbums","GalleryAlbums","ManageAlbums"})On(key,()=>ShowShelf(false));
            foreach(var key in new[]{"WelcomeBooks","ReaderLibrary","ManageBooks"})On(key,()=>ShowShelf(true));
            On("ForgetRecent",ClearPlaces);
            Get<RadioButton>("AutoCollect").Checked+=delegate{ChangeCollection(true);};
            Get<RadioButton>("ManualCollect").Checked+=delegate{ChangeCollection(false);};
            win.Activated+=delegate{
                if(closed||queuedPlace!=null||pathScan!=null||PathOpen||pendingRemoval!=null||OrganizerOpen||IndexPanelOpen)return;
                if(prefs.IsVisible)RefreshPlaces();
                else if(shelfOpen)ReloadShelf(false);
            };
            win.SizeChanged+=delegate{SizePlaces();};
            HookShelfPanel();SizePlaces();DrawPlaceOptions();
        }
        private void SizePlaces(){
            double height=win.ActualHeight>0?win.ActualHeight:win.Height;
            bool compact=height<520;
            var art=Get<Viewbox>("WelcomeArt");
            art.Width=compact?162:230;art.Height=compact?97:138;
            Get<StackPanel>("WelcomeActions").Margin=new Thickness(0,compact?17:25,0,compact?6:12);
            if(shelfOpen)SizeShelfHeader();
        }
        private void ReturnHome(){
            if(fullscreen)ToggleFull();
            BeginOpen(false);resumeGallery=false;atBottom=false;
            FlushPlaces();Text("NameBar","");Show("Welcome",true);
            UpdateChrome();FocusViewer();
        }
        internal void StartViewer(string[] args){
            // A normal launch never scans the user's albums or opens a private
            // photo from an older version. Explicit Explorer arguments win.
            if(args!=null&&args.Length!=0)Open(args);
        }
        private void ResetPlaceTracking(bool remember){
            canRecordGroup=remember;groupDirectory=null;observedPlace=null;restoreNotice=null;
        }
        private SavedPlace ReadingPlace(){
            if(!ReaderReady)return null;
            if(readerBook.IsArchive||readerBook.MultiFrame)
                return SavedPlace.Make(readerBook.Container,readerBook.IsArchive?PlaceKind.Comic:PlaceKind.Tiff,null,readerPage+1);
            if(!readerBook.FolderSource)return null;
            return SavedPlace.Make(Path.GetDirectoryName(readerBook.Pages[readerPage].Source),PlaceKind.ReadingFolder,null,readerPage+1);
        }
        private void RecordPhoto(string file){
            if(!canRecordGroup||Reading||results!=null||fromGallery&&allFavorites||String.IsNullOrEmpty(file))return;
            if(activeAlbum!=null&&groupFiles!=null){
                int at=groupFiles.IndexOf(file);
                if(at>=0)QueuePlace(activeAlbum.Viewed(file,at+1));
                return;
            }
            string folder=Path.GetDirectoryName(file);
            if(groupDirectory==null)groupDirectory=folder;
            if(!String.Equals(folder,groupDirectory,StringComparison.OrdinalIgnoreCase))return;
            int n=fromGallery&&groupFiles!=null?groupFiles.IndexOf(file)+1:index+1;
            QueuePlace(SavedPlace.Photo(file,n));
        }
        private void RecordReading(){
            if(!ReaderReady||(!readerExternal&&(!canRecordGroup||results!=null||allFavorites&&inGallery)))return;
            if(readerBook.Sizes[readerPage].Failed)return;
            QueuePlace(ReadingPlace());
        }
        private void QueuePlace(SavedPlace entry){
#if SELFTEST
            if(!trackPlacesForTest)return;
#endif
            if(entry==null||places.ReadError)return;
            if(observedPlace!=null&&observedPlace.Id==entry.Id&&observedPlace.Kind==entry.Kind&&
                    observedPlace.ResumeName==entry.ResumeName&&observedPlace.Number==entry.Number)return;
            if(queuedPlace!=null&&(queuedPlace.Id!=entry.Id||queuedPlace.Section!=entry.Section))FlushPlaces();
            observedPlace=queuedPlace=entry;
            placeTimer.Stop();
            if(!closed)placeTimer.Start();
        }
        private void FlushPlaces(){
            placeTimer.Stop();
            if(queuedPlace==null)return;
            var entry=queuedPlace;queuedPlace=null;
            if(!places.Visit(entry)&&!placeWarning&&!closed){
                placeWarning=true;Tip("无法保存图库或书架链接，请检查程序目录是否可写");
            }
        }
        private void RefreshPlaces(){
            if(ReaderReady)SaveReading();
            FlushPlaces();places.Load();confirmClear=false;DrawPlaceOptions();
        }
        private void DrawPlaceOptions(){
            updatingLaunch=true;
            Get<RadioButton>(places.Automatic?"AutoCollect":"ManualCollect").IsChecked=true;
            updatingLaunch=false;
            Text("StartupHint",places.ReadError?"暂时无法读取图库与书架链接。":confirmClear?
                "再次点击确认。将移除两边自动收录的链接，保留手动添加、置顶、原图和书签。":
                places.Automatic?"看过的目录进图库，读过的目录和漫画进书架。首页不显示记录。":
                "只收录手动添加的位置。已有相册、书籍和阅读进度会保留。");
            Show("ForgetRecent",places.CanClear);
            var button=Get<Button>("ForgetRecent");
            button.Content=confirmClear?"确认清理":"清理自动收录";
            button.Foreground=Brush(confirmClear?"#FFBCA9":"#B3C4C8");
        }
        private void ChangeCollection(bool automatic){
            if(updatingLaunch||places.Automatic==automatic)return;
            FlushPlaces();
            bool changed=places.SetAutomatic(automatic);
            observedPlace=null;confirmClear=false;DrawPlaceOptions();
            if(!changed)Text("StartupHint","无法保存收录偏好，请检查程序目录权限。");
        }
        private void ClearPlaces(){
            if(!confirmClear){confirmClear=true;DrawPlaceOptions();return;}
            queuedPlace=null;placeTimer.Stop();
            bool cleared=places.ClearAutomatic();
            if(cleared&&backgroundSync&&runningSource!=null&&!places.Albums.Any(p=>p.Id==runningSource.Id&&p.SyncWords.HasValue))
                StopIndexing();
            confirmClear=false;DrawPlaceOptions();
            if(!cleared)Text("StartupHint","暂时无法清理，请检查程序目录权限。");
            if(shelfOpen)ReloadShelf(false);
        }
        private void CancelHomeLookup(){
            if(!PathOpen&&pathScan!=null){
                CancelLookup();Show("Tip",false);
                if(shelfOpen)ShelfMessage(null);
            }
        }
        private bool HomeKeys(KeyEventArgs e){
            if(quickOpen)return ActionKey(e);
            var key=e.Key==Key.System?e.SystemKey:e.Key;
            if(pendingRemoval!=null)return ShelfKey(e);
            bool home=key==Key.Home&&Keyboard.Modifiers==ModifierKeys.Alt;
            if(home||Keyboard.Modifiers==ModifierKeys.Control&&(key==Key.B||key==Key.G)){
                if(!e.IsRepeat){
                    if(home)ReturnHome();else ShowShelf(key==Key.B);
                }
                e.Handled=true;return true;
            }
            return shelfOpen&&ShelfKey(e);
        }

        private static ReaderBook ResolveReadingPlace(SavedPlace entry,CancellationToken token){
            token.ThrowIfCancellationRequested();
            if(!entry.SingleFile)return ReaderBook.FromFiles(entry.Photos(token),0,true,token,false);
            entry.CheckLocal();
            if(entry.Kind==PlaceKind.Comic)return ReaderBook.FromArchive(entry.Location,token);
            var book=ReaderBook.FromFiles(new[]{entry.Location},0,true,token);
            if(book.MultiFrame)return book;
            book.Dispose();
            throw new IOException("这份 TIFF 已无法按多页文件打开。请重新选择文件。");
        }
        private sealed class FolderResume {
            internal List<string> Files;
            internal int At;
            internal string Notice;
        }
        private FolderResume ResolveVisit(SavedPlace entry,bool resume,CancellationToken token){
            var files=entry.Photos(token);
            if(files.Count==0)throw new IOException("文件夹里还没有图片。放入图片后可按 F5 刷新。");
            int start=entry.StartIndex(files);
            if(!resume)return new FolderResume{Files=files,At=Math.Max(0,start)};
            bool fallback=start<0;
            if(fallback)start=0;
            for(int i=0;i<files.Count;i++){
                token.ThrowIfCancellationRequested();
                int at=(start+i)%files.Count;
                try{cache.Get(files[at],previewEdge);}
                catch(Exception){fallback=true;continue;}
                token.ThrowIfCancellationRequested();
                return new FolderResume{Files=files,At=at,
                    Notice=fallback?"原图已移动或无法读取，已打开同目录中可用的图片":null};
            }
            throw new IOException("这个目录里暂时没有可显示的图片。");
        }
        private async void VisitPlace(SavedPlace entry,bool resume=false){
            if(entry==null||closed||!shelfOpen||pendingRemoval!=null)return;
            CancelHomeLookup();CancelReaderOpen();
            var job=pathScan=new CancellationTokenSource();
            var token=job.Token;
            ShelfMessage("正在打开「"+entry.Title+"」…    Esc 取消");
            try{
                if(entry.IsBook){
                    await PrepareReader(t=>ResolveReadingPlace(entry,t),true,false,false,token,true);
                    return;
                }
                var ready=await Task.Run(()=>ResolveVisit(entry,resume,token),token);
                if(closed||token.IsCancellationRequested||pathScan!=job)return;
                pathScan=null;
                OpenShelfGrid(ready.Files,entry,ready.At,resume,ready.Notice);
            }catch(OperationCanceledException){}
             catch(Exception ex){
                if(closed||token.IsCancellationRequested||pathScan!=job)return;
                ShelfMessage(ex is IOException?ex.Message:"无法打开保存的位置，请确认文件夹仍在本机。",true);
            }finally{
                if(pathScan==job)pathScan=null;
                job.Dispose();
            }
        }
    }
}
