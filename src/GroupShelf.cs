using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Shijing {
    internal sealed partial class Viewer {
        private const string AlbumShape="M6 4H21V17H6Z M2 8V21H17 M7 14L11 10 14 13 17 11 21 15 M16 8H16.5";
        private const string TagShape="M3 3H12L21 12 12 21 3 12Z M8.5 7A1.5 1.5 0 1 1 5.5 7A1.5 1.5 0 1 1 8.5 7";
        private readonly string[] albumTabs={"FolderAlbums","CustomAlbums","MyTags","FavoriteFolders"};
        private GroupKind shelfKind;
        private List<PhotoGroup> shelfGroups=new List<PhotoGroup>();
        private PhotoGroup activeGroup;
        private CollectionBook collections=new CollectionBook();
        private bool OnGroupShelf{get{return shelfOpen&&!shelfBooks&&shelfKind!=GroupKind.Folders;}}
        private int ShelfCount{get{return OnGroupShelf?shelfGroups.Count:shelfItems.Count;}}
        private static string ShortGroup(GroupKind kind){return kind==GroupKind.Album?"相册":PhotoGroup.LabelOf(kind);}
        private static string GroupGlyph(GroupKind kind){
            return kind==GroupKind.Album?AlbumShape:kind==GroupKind.Tag?TagShape:kind==GroupKind.Favorite?HeartShape:FolderGlyph;
        }
        private static string GroupGuide(GroupKind kind){
            return kind==GroupKind.Album?"跨文件夹整理图片，一张图可以加入多个相册，原图留在原处。":
                kind==GroupKind.Tag?"一张图可以有多个标签。点标签查看图片，也可以在图库中搜索标签名。":
                "加入收藏夹时会自动点亮爱心，移出收藏夹仍保留爱心。取消收藏会同时移出所有收藏夹。";
        }
        private void ReadCollectionBook(bool force=false){
            collections=marks.ReadGroups(force);
        }
        private List<string> MergeMaterialLinks(AlbumListing folders){
            // The watcher only owns physical albums. A photo added directly
            // to a collection belongs to All Materials without enlisting its
            // containing folder or any unselected neighbors.
            if(collections.Links.Count==0)return folders.Files;
            var files=new List<string>(folders.Files);
            var unique=new HashSet<string>(files,StringComparer.OrdinalIgnoreCase);
            foreach(string file in collections.Links.Keys)if(unique.Add(file))files.Add(file);
            return files;
        }
        private void FilterGroups(string[] terms){
            string label=PhotoGroup.LabelOf(shelfKind);
            shelfGroups=collections.Groups.Where(g=>g.Kind==shelfKind&&(terms.Length==0||MatchName(g.DisplayName,terms))).ToList();
            bool byName=shelfNames[ShelfSide];
            if(byName)shelfGroups.Sort((a,b)=>PhotoCatalog.NaturalCompare(a.Name,b.Name));
            Get<Button>("ShelfSort").Content=byName?"名称排序 ↑":"最近修改 ↓";
            bool empty=shelfGroups.Count==0,problem=collections.Unavailable,query=terms.Length!=0;
            Show("ShelfEmpty",empty);Show("ShelfScroll",!empty);
            Text("ShelfTotal",shelfGroups.Count.ToString("N0")+" 个"+ShortGroup(shelfKind));
            if(empty){
                Text("ShelfEmptyTitle",problem?"无法读取分类":query?"没有匹配的"+label:"还没有"+label);
                Text("ShelfEmptyHint",problem?"请检查程序目录后重试。":query?"换个关键词或清除搜索试试。":
                    "可以先新建"+ShortGroup(shelfKind)+"，也可以在图库选图后点「整理」。");
                Get<Button>("ShelfEmptyAction").Content=problem?"重试":query?"清除搜索":"新建"+ShortGroup(shelfKind);
            }
            ShelfMessage(problem?"分类暂时无法读取，请稍后刷新。":null,problem);
            RebuildShelfGrid(shelfOffsets[ShelfSide]);
        }
        private void GroupMenu(PhotoGroup group,Point where){
            if(!OnGroupShelf||OrganizerOpen)return;
            CloseQuick();ClosePrefs();
            MenuAction("GroupOpen",GroupGlyph(group.Kind),"打开"+group.Label,group.Files.Count+" 张",()=>OpenGroup(group));
            MenuAction("GroupAdd","M11 3V19M3 11H19","添加图片","",()=>PickGroupFiles(group));
            MenuAction("GroupRename","M4 14L16 2 20 6 8 18 3 19Z M13 5L17 9","重命名","",()=>EditGroup(group,false));
            Divider();
            MenuAction("GroupDelete","M5 5L17 17M5 17L17 5","删除"+ShortGroup(group.Kind),"保留原图",()=>EditGroup(group,true));
            PlaceQuick(where,264);
        }
        private void OpenGroup(PhotoGroup group){
            BeginOpen(true);resumeGallery=false;galleryFromShelf=true;
            activeGroup=group;albumTitle=group.DisplayName;
            paths=group.Files.ToList();
            OpenGallery(false);FocusViewer();
        }
        private void RefreshActiveGroup(){
            if(multipleAlbums&&openListing!=null&&!collections.Unavailable){
                var merged=MergeMaterialLinks(openListing);
                if(groupFiles==null||!merged.SequenceEqual(groupFiles)){CancelSorting();groupFiles=merged;}
            }
            if(activeGroup==null||collections.Unavailable)return;
            var currentGroup=collections.Find(activeGroup.Id);
            if(currentGroup==null){
                groupFiles=new List<string>();albumTitle="分类已移除";return;
            }
            activeGroup=currentGroup;albumTitle=activeGroup.DisplayName;
            if(groupFiles==null||!activeGroup.Files.SequenceEqual(groupFiles)){
                CancelSorting();groupFiles=activeGroup.Files.ToList();
            }
        }
        private void RefreshGroupsAfterEdit(string message,PhotoGroup edited){
            ReadCollectionBook(true);
            RefreshActiveGroup();RefreshMarkUI();
            Show("WelcomeFavorites",marks.HasFavorites);
            if(OnGroupShelf){
                if(edited!=null&&edited.Kind==shelfKind)ShelfSearchBox.Clear();
                FilterShelf(false);
                if(edited!=null)RevealShelfIndex(shelfGroups.FindIndex(g=>g.Id==edited.Id));
                ShelfMessage(message);return;
            }
            if(inGallery){
                CancelCards();
                if(SmartActive&&results.FavoriteOnly&&results.Data!=null)ShowMatches();
                else RefreshGallery(false);
            }
            Tip(message);
        }
        private void FavoriteLinksChanged(){
            if(!collections.Groups.Any(g=>g.Kind==GroupKind.Favorite))return;
            ReadCollectionBook(true);RefreshActiveGroup();
        }
        private void PickGroupFiles(PhotoGroup group){
            if(group==null||batchMarking||organizerBusy)return;
            var picker=new OpenFileDialog{Title="添加图片到「"+group.DisplayName+"」",Multiselect=true,CheckFileExists=true,
                Filter=ImageDecoder.Filter};
            if(picker.ShowDialog(win)==true)AddGroupFiles(group,picker.FileNames);
        }
        private static string[] DistinctImages(IEnumerable<string> input){
            return input.Where(file=>PhotoCatalog.ValidSavedImage(file)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        private void AddGroupFiles(PhotoGroup group,string[] input){
            string[] files=DistinctImages(input);
            if(files.Length==0){Tip("请拖入本机图片文件");return;}
            Organize(files,group.Kind,group);
        }
        private PhotoGroup DropGroup(Visual hit){
            if(OnGroupShelf){
                var tile=shelfTiles.Values.FirstOrDefault(t=>Hit(t.Root,hit));
                return tile==null?null:tile.Group;
            }
            return inGallery&&results==null&&!allFavorites?activeGroup:null;
        }
        private bool GroupDrop(string[] input,Visual hit){
            if(input==null||input.Length==0||PathOpen||IndexPanelOpen)return false;
            var group=DropGroup(hit);
            if(group!=null){AddGroupFiles(group,input);return true;}
            if(!OnGroupShelf)return false;
            var files=DistinctImages(input);
            if(files.Length>0)Organize(files,shelfKind);
            else ShelfMessage("请拖入图片文件，添加文件夹可切换到「文件夹相册」。");
            return true;
        }
        private void GalleryExtraClick(){
            if(allFavorites)ShowShelf(false,false,GroupKind.Favorite);
            else if(activeGroup!=null)PickGroupFiles(activeGroup);
            else if(activeAlbum!=null)OpenAlbumIndex(activeAlbum);
        }
        private void DrawGalleryExtra(){
            var button=Get<Button>("GalleryExtra");
            Show("GalleryExtra",allFavorites||activeGroup!=null||activeAlbum!=null);
            button.IsEnabled=true;
            if(allFavorites){button.Content="收藏夹";button.ToolTip="查看或新建收藏夹";}
            else if(activeGroup!=null){
                button.Content="＋ 添加图片";button.ToolTip="向「"+activeGroup.DisplayName+"」添加图片";
                button.IsEnabled=collections.Find(activeGroup.Id)!=null;
            }
            else if(activeAlbum!=null)AlbumIndexLabel(button,activeAlbum);
        }
    }
}
