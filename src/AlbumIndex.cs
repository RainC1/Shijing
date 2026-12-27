using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Shijing {
    internal sealed partial class Viewer {
        private const string AnalysisShape="M11 2L13.5 8.5 20 11 13.5 13.5 11 20 8.5 13.5 2 11 8.5 8.5Z M19 1V6M16.5 3.5H21.5";
        private SavedPlace boundAlbum;
        private bool bindSettings,backgroundSync;
        private IndexedFolder runningSource;
        private readonly Dictionary<string,SavedPlace> queuedAlbums=new Dictionary<string,SavedPlace>();
        private readonly Dictionary<string,string> albumIndexErrors=new Dictionary<string,string>();
        private readonly DispatcherTimer albumSyncTimer=Timer(900);
        private void HookAlbumIndex(){
            albumSyncTimer.Tick+=delegate{StartQueuedAnalysis();};
            On("DisableSync",()=>{
                if(boundAlbum==null||indexChanging)return;
                if(SetFollowing(boundAlbum,null)){
                    Get<CheckBox>("FollowAlbum").IsChecked=false;
                    IndexNotice("已关闭自动更新，保留现有索引。");DrawAlbumIndex();
                }else IndexNotice("关闭失败，请检查程序目录权限。",true);
            });
            On("AlbumUnindex",()=>{
                if(boundAlbum==null||indexChanging)return;
                var folder=smartFolders.FirstOrDefault(f=>f.Id==boundAlbum.Id);
                if(folder==null)return;
                if(removeId!=folder.Id){
                    removeId=folder.Id;DrawAlbumIndex();IndexNotice("再次点击「确认移出」清理此目录的索引并关闭自动更新。保留相册和原图。");return;
                }
                ChangeIndex(folder,true,boundAlbum);
            });
        }
        private bool Following(SavedPlace album){
            if(album==null||album.IsBook)return false;
            var known=places.Find(album);
            return known!=null&&known.SyncWords.HasValue&&known.Recursive==album.Recursive&&smart.Index.Exists;
        }
        private void AlbumIndexLabel(Button button,SavedPlace album){
            bool working=runningSource!=null&&runningSource.Id==album.Id;
            string problem;
            bool failed=albumIndexErrors.TryGetValue(album.Id,out problem);
            button.Content=working?indexTask==null?"清理中":indexTask.Paused?"分析暂停":Get<TextBlock>("ManageLabel").Text:
                failed?"分析未完成":Following(album)?"智能分析 ✓":"智能分析";
            button.ToolTip=working?lastProgress+"\n点击查看进度或暂停":failed?problem:
                Following(album)?"已开启自动更新，点击管理此相册的本机索引":"为这个相册建立、更新或移除本机智能找图索引";
        }
        private void OpenAlbumIndex(SavedPlace album){
            if(album==null||album.IsBook||pendingRemoval!=null||PathOpen||OrganizerOpen)return;
            CancelHomeLookup();CloseNavOverlay();places.Load();
            var known=places.Find(album);
            if(known==null||places.ReadError||album.Recursive!=known.Recursive){
                Tip("相册已改变，请刷新图库后重新打开");return;
            }
            ShowIndexPanel(known);
            string problem;
            if(!indexChanging&&albumIndexErrors.TryGetValue(known.Id,out problem))IndexNotice(problem,true);
        }
        private void MatchBoundAlbum(){
            if(boundAlbum==null)return;
            var source=smartFolders.FirstOrDefault(f=>f.Id==boundAlbum.Id);
            if(bindSettings){
                bindSettings=false;
                Get<CheckBox>("IndexChildren").IsChecked=boundAlbum.Recursive;
                Get<CheckBox>("IndexWords").IsChecked=!contentSearch.Pack.Available||source!=null&&source.ReadText;
                Get<CheckBox>("FollowAlbum").IsChecked=Following(boundAlbum);
                if(source!=null&&source.Recursive!=boundAlbum.Recursive)
                    IndexNotice("现有索引的子目录范围与相册不同，更新后将采用上方相册范围。");
            }
            DrawAlbumIndex();
        }
        private void DrawAlbumIndex(){
            if(boundAlbum==null||!IndexPanelOpen)return;
            var source=smartFolders.FirstOrDefault(f=>f.Id==boundAlbum.Id);
            bool follow=Following(boundAlbum),ready=!indexChanging&&!bindSettings;
            Show("DisableSync",follow);Show("AlbumUnindex",source!=null);
            Get<Button>("DisableSync").IsEnabled=ready;
            Get<Button>("AlbumUnindex").IsEnabled=ready;
            Get<Button>("AlbumUnindex").Content=removeId==boundAlbum.Id?"确认移出":"移出索引";
            Get<CheckBox>("FollowAlbum").IsEnabled=ready;
            Get<CheckBox>("IndexWords").IsEnabled=ready&&contentSearch.Pack.Available;
            var build=Get<Button>("BuildIndex");
            build.IsEnabled=ready;build.Content=source==null?"开始分析":"更新索引";
            string detail=source==null?"尚未建立索引":source.Total.ToString("N0")+" 张  ·  画面 "+source.Images.ToString("N0")+
                (source.ReadText?"  ·  文字 "+source.Texts.ToString("N0"):"")+(source.Updated==0?"  ·  未完成":"");
            if(bindSettings&&!indexChanging)detail="正在读取本地索引…";
            if(indexChanging&&runningSource!=null&&runningSource.Id!=boundAlbum.Id)detail="正在处理其他目录，请稍后再试";
            Text("AlbumIndexState",detail);
            Get<TextBlock>("AlbumIndexState").ToolTip=detail;
        }
        private bool SetFollowing(SavedPlace album,bool? words){
            if(!places.SetAlbumSync(album,words))return false;
            album.SyncWords=words;queuedAlbums.Remove(album.Id);
            albumIndexErrors.Remove(album.Id);
            if(activeAlbum!=null&&activeAlbum.Id==album.Id)activeAlbum.SyncWords=words;
            if(shelfOpen&&!shelfBooks&&!OnGroupShelf)ReloadShelf(false);
            if(inGallery&&results==null)DrawGalleryExtra();
            return true;
        }
        private bool SaveSyncChoice(IndexedFolder folder,SavedPlace album,bool follow,bool remove){
            if(!remove&&album!=null&&follow){
                return SetFollowing(album,folder.ReadText);
            }
            // A manual update of the same source keeps its consent only if
            // its scope and OCR option are still identical.
            if(!remove&&album==null){
                var previous=places.Albums.FirstOrDefault(p=>p.Id==folder.Id);
                if(previous!=null&&previous.Recursive==folder.Recursive&&previous.SyncWords==folder.ReadText)return true;
            }
            return DisableAlbumSync(folder);
        }
        private bool DisableAlbumSync(IndexedFolder folder){
            places.Load();
            if(places.ReadError)return false;
            var entry=places.Albums.FirstOrDefault(p=>p.Id==folder.Id);
            return entry==null||!entry.SyncWords.HasValue||SetFollowing(entry,null);
        }
        private void CancelAlbumUpdate(SavedPlace album){
            queuedAlbums.Remove(album.Id);albumIndexErrors.Remove(album.Id);
            if(runningSource!=null&&runningSource.Id==album.Id&&indexTask!=null)StopIndexing();
        }
        private bool SyncAllowed(SavedPlace source,IndexedFolder folder){
            // Another viewer may have unlinked the album or changed scope
            // while this job waited. Recheck before touching any pictures.
            if(source==null)return false;
            var snapshot=new FolderHistory(places.Database);
            var album=snapshot.Find(source);
            return !snapshot.ReadError&&album!=null&&album.Recursive==folder.Recursive&&album.SyncWords==folder.ReadText;
        }
        private void QueueAlbumUpdates(SavedPlace[] albums,AlbumWatch.Changes changes){
            if(closed||!smart.Index.Exists||!places.Albums.Any(p=>p.SyncWords.HasValue))return;
            var visible=new HashSet<string>(albums.Select(a=>a.Id));
            foreach(var album in places.Albums){
                if(!album.SyncWords.HasValue||!visible.Contains(album.Id)||
                    changes!=null&&!changes.Roots.Contains(album.Id))continue;
                if(!contentSearch.Pack.Available&&!album.SyncWords.Value)continue;
                queuedAlbums[album.Id]=album;
            }
            if(queuedAlbums.Count>0&&!albumSyncTimer.IsEnabled)albumSyncTimer.Start();
        }
        private void StartQueuedAnalysis(){
            if(closed||queuedAlbums.Count==0){albumSyncTimer.Stop();return;}
            if(monitor==null){queuedAlbums.Clear();albumSyncTimer.Stop();return;}
            if(indexChanging||IndexPanelOpen||OrganizerOpen||PathOpen||pendingRemoval!=null)return;
            var visible=new HashSet<string>(monitor.Albums.Select(a=>a.Id));
            foreach(var album in queuedAlbums.Values.ToArray()){
                queuedAlbums.Remove(album.Id);
                if(!visible.Contains(album.Id)||!Following(album)||!album.SyncWords.HasValue)continue;
                var folder=new IndexedFolder(album.Location,album.Recursive,album.SyncWords.Value);
                ChangeIndex(folder,false,album,true,true);
                break;
            }
            if(queuedAlbums.Count==0)albumSyncTimer.Stop();
        }
    }
}
