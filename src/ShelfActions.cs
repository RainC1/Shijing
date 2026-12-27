using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Shijing {
    internal sealed partial class Viewer {
        private SavedPlace activeAlbum;
        private SavedPlace[] materialAlbums;
        private void ToggleChildren(SavedPlace album){
            if(!shelfOpen||shelfBooks||pendingRemoval!=null||album==null||album.IsBook)return;
            bool syncing=Following(album);
            CancelHomeLookup();
            if(!places.SetRecursive(album,!album.Recursive)){
                ShelfMessage("无法保存子文件夹设置，请检查程序目录权限。",true);return;
            }
            ReloadShelf(false);RevealShelfEntry(album);
            ShelfMessage("「"+album.Title+"」"+(album.Recursive?"只显示当前文件夹":"已包含子文件夹，子目录图片会合并到此相册"));
            if(syncing){
                CancelAlbumUpdate(album);
                ShelfMessage("相册范围已改变，已关闭自动更新。右键相册，选择「智能分析」确认新范围。");
            }
        }
        private void AlbumContext(SavedPlace album,Point where){
            CloseQuick();ClosePrefs();
            MenuAction("OpenThisAlbum",FolderGlyph,"打开相册","",()=>VisitPlace(album));
            MenuAction("AlbumTree","M2 2H9V8H2Z M5 8V17H12 M12 14H21V20H12Z","包含子文件夹",
                album.Recursive?"✓":"",()=>ToggleChildren(album));
            MenuAction("AlbumPin",PinShape,album.Pinned?"取消置顶":"置顶相册","",()=>PinPlace(album));
            MenuAction("AlbumAnalysis",AnalysisShape,"智能分析",Following(album)?"自动更新":"本地索引",()=>OpenAlbumIndex(album));
            Divider();
            MenuAction("AlbumUnlink","M5 5L17 17M5 17L17 5","移除链接","保留原图",()=>AskRemoval(album));
            PlaceQuick(where,258);
        }
        private void BookContext(SavedPlace book,Point where){
            if(!shelfOpen||!shelfBooks||book==null||!book.IsBook)return;
            CloseQuick();ClosePrefs();
            MenuAction("OpenThisBook",BookShape,"打开书籍","",()=>VisitPlace(book));
            MenuAction("BookPin",PinShape,book.Pinned?"取消置顶":"置顶书籍","",()=>PinPlace(book));
            Divider();
            MenuAction("BookUnlink","M5 5L17 17M5 17L17 5","移除链接","保留原文件",()=>AskRemoval(book));
            PlaceQuick(where,258);
        }
        private void OpenShelfDialog(){
            if(!shelfOpen||pendingRemoval!=null)return;
            if(OnGroupShelf)ShowShelf(false);
            CancelHomeLookup();
            OpenLocation("",true);
        }
        private void BrowseShelfBooks(){
            if(!addingToShelf||!shelfBooks||pathScan!=null)return;
            var dialog=new OpenFileDialog{Title="选择漫画包或多页 TIFF",Multiselect=true,
                Filter="漫画和多页图片|*.cbz;*.zip;*.tiff;*.tif",CheckFileExists=true};
            if(dialog.ShowDialog(win)==true)AddShelfItems(dialog.FileNames,true);
        }
        private static SavedPlace VerifyLink(string input,bool books,CancellationToken token){
            token.ThrowIfCancellationRequested();
            string location=Path.GetFullPath(CleanLocation(input));
            if(SavedPlace.Make(location,PlaceKind.Folder)==null)throw new IOException("请输入有效的本机路径。");
            if(PhotoCatalog.LocalTree(location))
                return SavedPlace.Make(location,books?PlaceKind.ReadingFolder:PlaceKind.Folder);
            if(books){
                var source=SavedPlace.Make(location,ReaderBook.ArchiveName(location)?PlaceKind.Comic:PlaceKind.Tiff);
                if(source!=null){
                    using(var probe=ResolveReadingPlace(source,token)){
                        if(probe.Pages.Count==0)throw new IOException("没有可阅读的页面。");
                    }
                    return source;
                }
            }
            throw new IOException(books?"请选择本地图片文件夹、ZIP / CBZ 漫画包或多页 TIFF。":"请选择可访问的本地图片文件夹。");
        }
        private sealed class ShelfBatch {
            internal readonly List<SavedPlace> Entries=new List<SavedPlace>();
            internal int Skipped;
            internal string Problem;
        }
        private async void AddShelfItems(string[] input,bool box){
            if(!shelfOpen||pendingRemoval!=null||input==null||input.Length==0)return;
            bool books=shelfBooks,include=box&&!books&&Get<CheckBox>("AlbumChildren").IsChecked==true;
            CancelLookup();CancelReaderOpen();
            var job=pathScan=new CancellationTokenSource();
            var token=job.Token;
            if(box){Show("FolderError",false);LookupState(true);}
            else ShelfMessage("正在检查本地位置…    Esc 取消");
            try{
                var batch=await Task.Run(delegate{
                    var result=new ShelfBatch();
                    var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach(string value in input){
                        token.ThrowIfCancellationRequested();
                        try{
                            var entry=VerifyLink(value,books,token);
                            entry.Recursive=include;
                            if(seen.Add(entry.Id))result.Entries.Add(entry);
                        }catch(OperationCanceledException){throw;}
                         catch(Exception ex){
                            result.Skipped++;
                            if(result.Problem==null)result.Problem=ex is IOException?ex.Message:"无法读取这个本地位置，请检查路径。";
                        }
                    }
                    return result;
                },token);
                if(closed||!shelfOpen||token.IsCancellationRequested||pathScan!=job)return;
                if(batch.Entries.Count==0)throw new IOException(batch.Problem??"没有可加入的位置。");
                int existing=batch.Entries.Count(p=>places.Find(p)!=null);
                if(!places.Add(batch.Entries))throw new IOException("无法保存链接，请检查程序目录是否可以写入。");
                pathScan=null;
                if(box)CloseLocation();
                bookFilter=0;ShelfSearchBox.Clear();FocusViewer();
                ReloadShelf(true);
                int added=batch.Entries.Count-existing;
                string message=added>0?"已添加 "+added+(books?" 本书":" 个相册"):"已在"+(books?"书架":"图库")+"中，保留了原来的位置";
                if(batch.Skipped>0)message+="，跳过 "+batch.Skipped+" 个不可用位置";
                ShelfMessage(message,batch.Skipped>0);
                RevealShelfEntry(batch.Entries[0]);
            }catch(OperationCanceledException){}
             catch(Exception ex){
                if(closed||token.IsCancellationRequested||pathScan!=job)return;
                string problem=ex is IOException?ex.Message:"添加失败，请确认位置仍在本机。";
                if(box)PathProblem(problem);else ShelfMessage(problem,true);
            }finally{
                if(pathScan==job){pathScan=null;LookupState(false);}
                job.Dispose();
            }
        }
        private void OpenShelfGrid(List<string> files,SavedPlace album,int at,bool resume,string notice,bool favorites=false){
            BeginOpen(album==null);resumeGallery=false;galleryFromShelf=true;
            multipleAlbums=album==null&&!favorites;
            activeAlbum=album;
            if(multipleAlbums)materialAlbums=places.Albums.ToArray();
            paths=files;
            albumTitle=album!=null?album.Title:favorites?"我的收藏":"全部素材";
            if(album!=null)QueuePlace(album);
            if(resume&&files.Count>0){
                groupFiles=files;fromGallery=true;galleryCursor=files[at];
                restoreNotice=notice;
                Request(at);
            }else{
                OpenGallery(favorites);
                if(album!=null&&files.Count>0){galleryCursor=files[at];centerCursor=true;UpdateGalleryStatus();}
            }
            FocusViewer();
        }
        private async void OpenMaterials(bool smart=false,bool duplicates=false){
            if(!shelfOpen||shelfBooks||pendingRemoval!=null)return;
            CancelHomeLookup();places.Load();ReadCollectionBook();
            var albums=places.Albums.ToArray();
            if(albums.Length==0&&collections.Links.Count==0){
                if(smart){ReturnHome();OpenContentSearch();}
                else ShelfMessage("先添加一个相册，就能在这里一起浏览图片。");
                return;
            }
            var job=pathScan=new CancellationTokenSource();
            var token=job.Token;
            ShelfMessage("正在汇总 "+albums.Length+" 个相册…    Esc 取消");
            try{
                var listing=await Task.Run(()=>AlbumListing.Read(albums,token),token);
                var files=MergeMaterialLinks(listing);
                int skipped=listing.Skipped;
                if(closed||token.IsCancellationRequested||pathScan!=job||!shelfOpen)return;
                pathScan=null;
                if(files.Count==0){ShelfMessage("没有可用的本地图片，请确认文件夹仍在本机且包含图片。",true);return;}
                OpenShelfGrid(files,null,0,false,null);
                openListing=listing;
                if(smart)OpenContentSearch();
                else if(duplicates)StartVisualSearch(null);
                if(skipped>0)Tip("有 "+skipped+" 个相册暂时无法访问，已保留链接");
            }catch(OperationCanceledException){}
             catch(Exception){if(!closed&&pathScan==job)ShelfMessage("这些目录暂时无法读取。请稍后重试。",true);}
            finally{if(pathScan==job)pathScan=null;job.Dispose();}
        }
        private void PinPlace(SavedPlace item){
            if(!shelfOpen||pendingRemoval!=null)return;
            CancelHomeLookup();
            if(!places.SetPinned(item,!item.Pinned)){ShelfMessage("无法保存置顶，请检查程序目录权限。",true);return;}
            ReloadShelf(false);RevealShelfEntry(item);
        }
        private SavedPlace pendingRemoval;
        private void AskRemoval(SavedPlace item){
            if(!shelfOpen||item==null||pendingRemoval!=null)return;
            CancelHomeLookup();ClosePrefs();
            pendingRemoval=item;
            CloseNavOverlay();DrawNavigation();
            Text("ShelfRemoveTitle","从"+(shelfBooks?"书架":"图库")+"移除「"+item.Title+"」？");
            Text("ShelfRemovePath",item.Location);Get<TextBlock>("ShelfRemovePath").ToolTip=item.Location;
            Text("ShelfRemoveBody","只移除这条链接，保留原文件、"+(shelfBooks?"图库":"书架")+"、分类和书签。"+
                (Following(item)?"同步关闭自动更新，已有索引可在智能找图中单独移出。":"以后可通过「添加」重新收录。"));
            Show("ShelfRemoveShade",true);Get<Button>("KeepLink").Focus();
        }
        private void DismissRemoval(){
            pendingRemoval=null;Show("ShelfRemoveShade",false);Text("ShelfRemoveTitle","");Text("ShelfRemovePath","");
            DrawNavigation();
            Get<TextBlock>("ShelfRemovePath").ToolTip=null;
            if(!closed&&win.IsActive)FocusViewer();
        }
        private void ConfirmRemoval(){
            var item=pendingRemoval;
            if(item==null)return;
            DismissRemoval();
            if(!places.Remove(item)){ShelfMessage("无法移除链接，请检查程序目录权限。",true);return;}
            if(!item.IsBook)CancelAlbumUpdate(item);
            ReloadShelf(false);
            ShelfMessage("已移除「"+item.Title+"」的链接，原文件保留");
        }
    }
}
