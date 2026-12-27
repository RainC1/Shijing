using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Shijing {
    internal sealed partial class Viewer {
        private readonly DispatcherTimer monitorTick=Timer(210);
        private AlbumWatch monitor;
        private AlbumListing openListing;
        private SavedPlace observedFolder;
        private CancellationTokenSource updateRequest;
        private bool monitorReady;
        private void HookLibraryMonitor(){
            monitorTick.Tick+=delegate{CheckLibraryChanges();};
            monitorReady=true;
        }
        private void StopLibraryMonitor(){
            monitorTick.Stop();
            if(monitor!=null){monitor.Dispose();monitor=null;}
            if(updateRequest!=null){updateRequest.Cancel();updateRequest=null;}
        }
        private void WatchCovers(){
            if(!shelfOpen||shelfBooks||OnGroupShelf||closed||shelfTiles.Count==0)return;
            var visible=shelfTiles.Values.OrderBy(t=>t.Index).Select(t=>t.Entry).ToArray();
            if(monitor!=null&&monitor.Covers&&monitor.Albums.Length==visible.Length&&
                monitor.Albums.Select((p,i)=>p.Id==visible[i].Id&&p.Recursive==visible[i].Recursive).All(same=>same))return;
            var newcomers=monitor==null||!monitor.Covers?visible:
                visible.Where(item=>!monitor.Albums.Any(a=>a.Id==item.Id&&a.Recursive==item.Recursive)).ToArray();
            StopLibraryMonitor();
            monitor=new AlbumWatch(visible,true);
            QueueAlbumUpdates(newcomers,null);
            monitorTick.Start();
        }
        private void SyncLibraryMonitor(){
            if(!monitorReady||closed)return;
            if(shelfOpen&&!shelfBooks)return;
            if(!inGallery||Reading||results!=null||allFavorites||collectingFolder){
                if(monitor!=null)StopLibraryMonitor();
                return;
            }
            if(monitor!=null&&!monitor.Covers)return;
            if(monitor!=null)StopLibraryMonitor();
            if(activeAlbum!=null)monitor=new AlbumWatch(new[]{activeAlbum},false);
            else if(materialAlbums!=null&&materialAlbums.Length>0)monitor=new AlbumWatch(materialAlbums,false);
            else if(canRecordGroup&&!galleryFromShelf&&!explicitSelection){
                if(observedFolder==null&&groupFiles!=null&&groupFiles.Count>0){
                    string dir=Path.GetDirectoryName(groupFiles[0]);
                    if(groupFiles.All(f=>String.Equals(dir,Path.GetDirectoryName(f),StringComparison.OrdinalIgnoreCase)))
                        observedFolder=SavedPlace.Make(dir,PlaceKind.Folder);
                }
                if(observedFolder!=null)monitor=new AlbumWatch(new[]{observedFolder},false);
            }
            if(monitor!=null)monitorTick.Start();
        }
        private void RefreshFolderNow(){
            if(!inGallery||results!=null)return;
            marks.Reload();ReadCollectionBook(true);RefreshActiveGroup();
            if(monitor!=null&&!monitor.Covers){
                monitor.Request(true);CheckLibraryChanges();return;
            }
            CancelCards();CancelSorting();galleryRatios.Clear();RefreshGallery(false);
            Tip("已刷新当前列表");
        }
        private void CheckLibraryChanges(){
            if(closed||monitor==null||updateRequest!=null||pendingRemoval!=null||pathScan!=null||
                prefs.IsVisible||quickOpen||PeekOpen||Inspecting||marquee||PathOpen||OrganizerOpen||IndexPanelOpen)return;
            var changes=monitor.Take();
            if(changes==null)return;
            QueueAlbumUpdates(monitor.Albums,changes);
            if(monitor.Covers){
                if(!shelfOpen||shelfBooks)return;
                foreach(var slot in shelfTiles.Where(pair=>changes.Roots.Contains(pair.Value.Entry.Id)).ToArray()){
                    ShelfCanvas.Children.Remove(slot.Value.Root);shelfTiles.Remove(slot.Key);
                }
                FillShelfGrid();return;
            }
            if(inGallery&&!Reading&&results==null&&!allFavorites)UpdateListing(monitor,changes);
        }
        private async void UpdateListing(AlbumWatch source,AlbumWatch.Changes changes){
            var job=updateRequest=new CancellationTokenSource();
            var token=job.Token;
            var prior=openListing;
            try{
                var fresh=await Task.Run(()=>AlbumListing.Read(source.Albums,token,prior,changes),token);
                if(closed||job!=updateRequest||token.IsCancellationRequested||monitor!=source||!inGallery||results!=null)return;
                if(marquee||PeekOpen){source.Request(true);return;}
                openListing=fresh;
                var merged=multipleAlbums?MergeMaterialLinks(fresh):fresh.Files;
                bool replaced=groupFiles==null||!merged.SequenceEqual(groupFiles);
                if(!replaced&&!changes.Full&&changes.Files.Count==0)return;
                if(replaced){
                    RememberVisiblePhoto();
                    if(!Comparing&&paths==groupFiles&&current!=null&&pending==null){
                        int position=merged.IndexOf(current);
                        if(position>=0){paths=merged;index=position;strip.Children.Clear();}
                    }
                    groupFiles=merged;
                }
                if(changes.Full){
                    // A missed watcher event can indicate an updated image at
                    // the same path. Rebind only the virtualized viewport.
                    CancelCards();galleryRatios.Clear();
                }else{
                    foreach(string file in changes.Files){
                        GalleryCard tile;
                        galleryRatios.Remove(file);
                        if(galleryCards.TryGetValue(file,out tile)){
                            CardsCanvas.Children.Remove(tile.Root);galleryCards.Remove(file);
                        }
                    }
                }
                if(replaced||options.GallerySort>1)CancelSorting();
                RefreshGallery(false);
                if(fresh.Skipped>0)Tip("有 "+fresh.Skipped+" 个相册暂时无法访问，已保留链接");
                else if(changes.Manual)Tip("已刷新，共 "+merged.Count.ToString("N0")+" 张");
            }catch(OperationCanceledException){}
             catch(Exception){if(!closed&&monitor==source)Tip("刷新未完成，可按 F5 再试");}
            finally{if(updateRequest==job)updateRequest=null;job.Dispose();}
        }
        private string anchorPhoto;
        private double anchorDelta;
        private void RememberVisiblePhoto(){
            anchorPhoto=null;
            double y=Scroller.VerticalOffset;
            var slots=galleryLayout.Slots;
            if(y<=1||resetOffset||slots.Count!=galleryFiles.Count)return;
            for(int i=galleryLayout.FirstVisible(y);i<slots.Count;i++){
                if(slots[i].Bottom<=y)continue;
                anchorPhoto=galleryFiles[i];anchorDelta=y-slots[i].Top;break;
            }
        }
    }
}
