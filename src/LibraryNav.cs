using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PathShape=System.Windows.Shapes.Path;

namespace Shijing {
    internal sealed partial class Viewer {
        private sealed class RailItem {
            internal Button Button;
            internal TextBlock Label;
            internal PathShape Symbol;
            internal bool? Active;
        }
        private readonly Dictionary<string,RailItem> rail=new Dictionary<string,RailItem>();
        private bool navOverlay,filtersOpen;
        private bool HasLibrary {get{return (inGallery||shelfOpen)&&!Reading&&!fullscreen;}}
        private bool NarrowLibrary {get{return win.ActualWidth<890;}}
        private double LibraryWidth {get{return win.ActualWidth-(!HasLibrary?0:NarrowLibrary||options.Compact?58:178);}}
        private void AddRail(string key,string name,string icon,string help){
            var button=Get<Button>(key);
            var row=new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(40)});
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var shape=Glyph(icon,"#AEBFC6",18);
            var label=new TextBlock{Text=name,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(5,0,0,0),
                TextTrimming=TextTrimming.CharacterEllipsis};
            Grid.SetColumn(label,1);row.Children.Add(shape);row.Children.Add(label);
            button.Content=row;button.ToolTip=help;
            Identify(button,key,name);
            rail.Add(key,new RailItem{Button=button,Label=label,Symbol=shape});
            button.Click+=delegate{CloseNavOverlay();};
        }
        private void HookNavigation(){
            AddRail("GalleryAlbums","我的相册","M3 5H10L12 7H21V20H3Z M5 2H12L14 4H20","我的相册  Ctrl + G");
            AddRail("AllMaterials","全部素材","M2 2H10V10H2Z M14 2H22V10H14Z M2 14H10V22H2Z M14 14H22V22H14Z","所有相册中的图片");
            AddRail("AllFavorites","我的收藏",HeartShape,"跨文件夹查看全部收藏");
            AddRail("GroupPhotos","本组图片","M2 3H22V21H2Z M2 17L9 10 14 15 17 12 22 17 M15 8H15.1","返回当前组的图片");
            AddRail("FindContent","智能找图","M16 16L22 22 M18 10A8 8 0 1 1 2 10A8 8 0 1 1 18 10 M6 12L9 9 12 11 14 9","在当前范围内智能找图  Ctrl + K");
            AddRail("FindDuplicates","查找重复","M15 6V2H2V15H6 M8 8H21V21H8Z M11.5 14.5L14 17 18 12","检查完全重复的文件和近似版本");
            AddRail("NavBooks","阅读书架",BookShape,"阅读书架  Ctrl + B");
            On("NavBooks",()=>ShowShelf(true));
            On("ToggleSidebar",ToggleSidebar);
            On("ToggleFilters",()=>{filtersOpen=!filtersOpen;DrawFilters();});
            On("ResetMarksFilter",()=>{galleryFilter=starMinimum=0;RefreshGallery(true);});
            On("SortPhotos",ShowPhotoSorting);
            On("GalleryRefresh",()=>RefreshFolderNow());
            Get<Border>("NavDismiss").MouseLeftButtonDown+=(s,e)=>{CloseNavOverlay();e.Handled=true;};
            win.SizeChanged+=delegate{if(!NarrowLibrary)navOverlay=false;DrawNavigation();};
            DrawNavigation();
        }
        private void ToggleSidebar(){
            if(!HasLibrary||pendingRemoval!=null)return;
            if(NarrowLibrary)navOverlay=!navOverlay;
            else{
                options.Compact=!options.Compact;
                if(!options.Save())Tip("侧栏设置仅本次有效");
            }
            DrawNavigation();FocusViewer();
        }
        private void CloseNavOverlay(){
            if(!navOverlay)return;
            navOverlay=false;DrawNavigation();
        }
        private bool SidebarKey(KeyEventArgs e){
            if(!HasLibrary||pendingRemoval!=null||prefs.IsVisible||quickOpen||infoFile!=null)return false;
            if(e.Key==Key.F4&&Keyboard.Modifiers==ModifierKeys.None){
                if(!e.IsRepeat)ToggleSidebar();
            }else if(e.Key==Key.Escape&&navOverlay)CloseNavOverlay();
            else return false;
            e.Handled=true;return true;
        }
        private void DrawNavigation(){
            if(rail.Count==0)return;
            var panel=Get<Border>("LibraryNav");
            Show("LibraryNav",HasLibrary);
            if(!HasLibrary){navOverlay=false;Show("NavDismiss",false);return;}
            bool icons=NarrowLibrary?!navOverlay:options.Compact;
            panel.Width=icons?58:178;
            panel.IsEnabled=pendingRemoval==null;
            panel.Opacity=pendingRemoval==null?1:.45;
            var inset=new Thickness(NarrowLibrary?58:panel.Width,0,0,0);
            Get<Grid>("ShelfHost").Margin=inset;
            Get<Grid>("GalleryHost").Margin=inset;
            Show("NavDismiss",navOverlay);
            Show("NavTitle",!icons);
            var toggle=Get<Button>("ToggleSidebar");
            toggle.HorizontalAlignment=icons?HorizontalAlignment.Center:HorizontalAlignment.Right;
            toggle.ToolTip=icons?"展开侧栏  F4":"收起侧栏  F4";
            Identify(toggle,"ToggleSidebar",icons?"展开侧栏":"收起侧栏");
            Get<PathShape>("ToggleGlyph").FlowDirection=icons?FlowDirection.RightToLeft:FlowDirection.LeftToRight;
            bool group=inGallery&&!multipleAlbums&&groupFiles!=null&&(groupFiles.Count>0||activeAlbum!=null||activeGroup!=null);
            Show("GroupPhotos",group);
            var local=rail["GroupPhotos"];
            local.Label.Text=activeGroup!=null?activeGroup.DisplayName:activeAlbum==null?"本组图片":activeAlbum.Title;
            local.Button.ToolTip=activeGroup!=null?activeGroup.Label+" · "+activeGroup.DisplayName:activeAlbum==null?"本次打开的图片":activeAlbum.Location;
            var main=shelfOpen?shelfBooks?"NavBooks":"GalleryAlbums":results!=null?results.IsDuplicates?"FindDuplicates":
                results.IsContent?"FindContent":"":allFavorites?"AllFavorites":multipleAlbums?"AllMaterials":group?"GroupPhotos":"";
            bool shortView=win.ActualHeight<500;
            foreach(var pair in rail){
                var item=pair.Value;
                item.Button.Height=shortView?33:38;
                item.Label.Visibility=icons?Visibility.Collapsed:Visibility.Visible;
                bool isActive=pair.Key==main;
                if(item.Active==isActive)continue;
                item.Active=isActive;
                item.Button.Background=Brush(isActive?"#253E38":"Transparent");
                item.Button.Foreground=Brush(isActive?"#A5F0D5":"#C7D1D7");
                item.Button.FontWeight=isActive?FontWeights.Medium:FontWeights.Normal;
                item.Symbol.Stroke=Brush(isActive?"#9DEACC":"#A5B7BF");
            }
            rail["FindDuplicates"].Button.IsEnabled=shelfOpen||inGallery&&galleryFiles.Count>1;
            if(shelfOpen){SizeShelfHeader();return;}
            double width=LibraryWidth;
            Show("SimilarLabel",width>=815);Show("FilterLabel",width>=710);Show("SortLabel",width>=755);
            Get<Border>("GalleryFindBox").Width=width<725?150:width<885?174:209;
            Text("SearchHint",width<885?"文件名或标签":"文件名或标签  Ctrl + F");
            Show("GalleryGuide",width>790);
            SizeSelectionTools();
            if(results!=null)SizeSearch();
        }
        private void DrawFilters(){
            bool on=galleryFilter!=0||starMinimum>0;
            Show("GalleryFilters",filtersOpen);
            Text("FilterLabel",on?"筛选 · "+((galleryFilter!=0?1:0)+(starMinimum!=0?1:0)):"筛选");
            Accent(Get<Button>("ToggleFilters"),filtersOpen||on);
            Get<Button>("ResetMarksFilter").IsEnabled=on;
        }
        private void LibraryFavorites(){
            if(shelfOpen){OpenShelfGrid(new List<string>(),null,0,false,null,true);return;}
            if(results!=null)ExitVisualSearch(true);
            if(inGallery)ChangeScope(true);
        }
        private void LibraryMaterials(bool smart=false,bool duplicates=false){
            if(!shelfOpen||shelfBooks||OnGroupShelf)ShowShelf(false);
            OpenMaterials(smart,duplicates);
        }
        private void LibraryTool(bool smart){
            if(shelfOpen){LibraryMaterials(smart,!smart);return;}
            if(smart&&SmartActive){OpenContentSearch();return;}
            if(results!=null)ExitVisualSearch(true);
            if(smart)OpenContentSearch();else StartVisualSearch(null);
        }
    }
}
