using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Shijing {
    internal sealed partial class Viewer {
        private const string PinShape="M12 2L20 10M13 3L7 8L4 8L2 10L12 20L14 18L14 15L19 9M7 15L2 20";
        private const string BookShape="M11 5Q7 2 2 4V18Q7 16 11 19Q15 16 20 18V4Q15 2 11 5V19";
        private bool shelfOpen,shelfBooks,readerFromShelf,galleryFromShelf,shelfChanging,multipleAlbums;
        private string albumTitle;
        private readonly bool[] shelfNames=new bool[5];
        private readonly double[] shelfOffsets=new double[5];
        private int bookFilter,shelfCursor=-1;
        private int ShelfSide{get{return shelfBooks?1:OnGroupShelf?(int)shelfKind+1:0;}}
        private readonly string[] bookTabs={"BooksAll","BooksFolders","BooksArchives","BooksTiff"};
        private List<SavedPlace> shelfItems=new List<SavedPlace>();
        private readonly HashSet<string> duplicateTitles=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private TextBox ShelfSearchBox{get{return Get<TextBox>("ShelfSearch");}}
        private ScrollViewer ShelfScroll{get{return Get<ScrollViewer>("ShelfScroll");}}
        private Canvas ShelfCanvas{get{return Get<Canvas>("ShelfCards");}}

        private void HookShelfPanel(){
            HookShelfGrid();
            HookOrganizer();
            foreach(string tab in albumTabs.Concat(bookTabs)){
                var category=Get<Button>(tab);
                category.Template=(ControlTemplate)win.FindResource("ShelfCategory");
                category.Margin=new Thickness(0,0,22,0);category.Padding=new Thickness(0);
                category.FontSize=14;category.MinWidth=0;category.Height=34;
            }
            On("ShelfAdd",()=>{if(OnGroupShelf)EditGroup(null,false);else OpenShelfDialog();});
            On("ShelfRefresh",()=>ReloadShelf(false));
            On("ShelfRetry",()=>ReloadShelf(false));
            On("AllMaterials",()=>LibraryMaterials());
            On("ShelfSort",()=>{shelfNames[ShelfSide]=!shelfNames[ShelfSide];FilterShelf(true);});
            On("ClearShelfSearch",()=>{ShelfSearchBox.Clear();ShelfSearchBox.Focus();});
            On("KeepLink",DismissRemoval);On("RemoveLink",ConfirmRemoval);
            Get<Grid>("ShelfRemoveShade").MouseLeftButtonDown+=(s,e)=>{
                if(e.OriginalSource==s){DismissRemoval();e.Handled=true;}
            };
            On("ShelfEmptyAction",()=>{
                if(OnGroupShelf){
                    if(collections.Unavailable)ReloadShelf(false);
                    else if(ShelfSearchBox.Text.Length>0)ShelfSearchBox.Clear();
                    else EditGroup(null,false);
                    return;
                }
                if(places.ReadError){ReloadShelf(false);return;}
                if(places.ListFor(shelfBooks).Count==0)OpenShelfDialog();
                else{bookFilter=0;ShelfSearchBox.Clear();FilterShelf(true);}
            });
            for(int i=0;i<bookTabs.Length;i++){
                int n=i;
                On(bookTabs[i],()=>{bookFilter=n;FilterShelf(true);});
            }
            ShelfSearchBox.TextChanged+=delegate{
                Show("ShelfSearchHint",ShelfSearchBox.Text.Length==0);
                Show("ClearShelfSearch",ShelfSearchBox.Text.Length>0);
                if(shelfOpen&&!shelfChanging)FilterShelf(true);
            };
            Get<Grid>("ShelfHost").PreviewMouseDown+=(s,e)=>{
                if(ShelfSearchBox.IsKeyboardFocusWithin&&!Hit(Get<Border>("ShelfFindBox"),e.OriginalSource as System.Windows.Media.Visual))
                    FocusViewer();
            };
        }
        private void MarkCategory(string key,bool active){
            var button=Get<Button>(key);
            button.Tag=active?"Current":null;
            button.FontWeight=active?FontWeights.Medium:FontWeights.Normal;
            button.Foreground=Brush(active?"#F3F7F7":"#ABB7BE");
            System.Windows.Automation.AutomationProperties.SetItemStatus(button,active?"已选中":"未选中");
        }
        private void ShowShelf(bool books,bool returning=false,GroupKind kind=GroupKind.Folders){
            if(closed)return;
            if(fullscreen)ToggleFull();
            BeginOpen(false);resumeGallery=false;atBottom=false;
            FlushPlaces();
            shelfOpen=true;shelfBooks=books;shelfKind=books?GroupKind.Folders:kind;
            if(!returning){
                bookFilter=0;shelfOffsets[ShelfSide]=0;
                shelfChanging=true;ShelfSearchBox.Clear();shelfChanging=false;
            }
            string title=books?"我的书架":OnGroupShelf?PhotoGroup.LabelOf(kind):"我的相册";
            Show("ShelfHost",true);Show("AlbumTabs",!books);Show("BookTabs",books);
            Show("CoverPicker",!books);
            Get<Border>("ShelfEmptyIcon").Child=Glyph(books?BookShape:GroupGlyph(shelfKind),"#94DCC4",27);
            Text("ShelfTitle",title);Text("ShelfSearchHint",books?"搜索书名":OnGroupShelf?"搜索"+title:"搜索相册");
            Get<Button>("ShelfAdd").Content=books?"＋  添加书籍":OnGroupShelf?"＋  新建"+ShortGroup(kind):"＋  添加文件夹";
            Get<Button>("ShelfAdd").ToolTip=books?"添加文件夹、漫画包或多页 TIFF  Ctrl + L":OnGroupShelf?"新建"+title+"  Ctrl + N":"添加本地图片文件夹  Ctrl + L";
            for(int n=0;n<albumTabs.Length;n++)MarkCategory(albumTabs[n],(int)shelfKind==n);
            Get<Button>("ShelfSort").ToolTip=OnGroupShelf?"切换最近修改和名称排序":"切换最近打开和名称排序，置顶始终优先";
            Text("NameBar","");win.Title=title+"  ·  拾景";
            UpdateChrome();SizeShelfHeader();FocusViewer();
            ReloadShelf(!returning,true);
        }
        private void CloseShelf(){
            if(!shelfOpen)return;
            StopLibraryMonitor();
            shelfOffsets[ShelfSide]=ShelfScroll.VerticalOffset;
            shelfOpen=false;shelfKind=GroupKind.Folders;shelfGroups.Clear();
            if(pendingRemoval!=null)DismissRemoval();
            StopShelfGrid();
            shelfItems.Clear();duplicateTitles.Clear();shelfCardWidth=0;
            Show("ShelfHost",false);
        }
        private void SizeShelfHeader(){
            bool small=LibraryWidth<800,shortView=win.ActualHeight<550;
            Get<Border>("ShelfFindBox").Width=small?160:202;
            Get<StackPanel>("ShelfHeading").Margin=new Thickness(small?19:30,shortView?11:23,small?19:30,shortView?6:12);
            Get<DockPanel>("ShelfTabs").Margin=new Thickness(0,shortView?10:18,0,0);
            Show("ShelfTotal",LibraryWidth>=665);
            Show("LargeCoverText",LibraryWidth>=735);
            Show("MosaicCoverText",LibraryWidth>=735);
        }
        private void ReloadShelf(bool reset,bool opening=false){
            if(!shelfOpen||closed)return;
            if(!opening&&!reset)shelfOffsets[ShelfSide]=ShelfScroll.VerticalOffset;
            if(OnGroupShelf)ReadCollectionBook();
            else places.Load();
            FilterShelf(reset);
        }
        private void FilterShelf(bool reset){
            if(!shelfOpen)return;
            if(reset)shelfOffsets[ShelfSide]=0;
            shelfCursor=-1;
            string query=ShelfSearchBox.Text.Trim();
            string[] terms=query.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
            if(OnGroupShelf){FilterGroups(terms);return;}
            var entries=places.ListFor(shelfBooks);
            duplicateTitles.Clear();
            foreach(var group in entries.GroupBy(x=>x.Title,StringComparer.OrdinalIgnoreCase))
                if(group.Count()>1)duplicateTitles.Add(group.Key);
            bool names=shelfNames[ShelfSide];
            shelfItems=entries.Where(p=>(!shelfBooks||bookFilter==0||(int)p.Kind==bookFilter)&&
                (terms.Length==0||MatchName(p.Title,terms))).ToList();
            if(names)shelfItems.Sort((a,b)=>{
                if(a.Pinned!=b.Pinned)return a.Pinned?-1:1;
                int order=PhotoCatalog.NaturalCompare(a.Title,b.Title);
                return order==0?StringComparer.OrdinalIgnoreCase.Compare(a.Location,b.Location):order;
            });
            Get<Button>("ShelfSort").Content=names?"名称排序 ↑":"最近打开 ↓";
            for(int i=0;i<bookTabs.Length;i++)MarkCategory(bookTabs[i],bookFilter==i);
            bool empty=shelfItems.Count==0;
            Show("ShelfEmpty",empty);Show("ShelfScroll",!empty);
            Text("ShelfTotal",shelfItems.Count.ToString("N0")+(shelfBooks?" 本书":" 个相册"));
            if(empty){
                bool none=entries.Count==0;
                Text("ShelfEmptyTitle",places.ReadError?"无法读取本地链接":!none?"没有匹配的"+(shelfBooks?"书籍":"相册"):
                    shelfBooks?"书架还是空的":"这里还没有相册");
                Text("ShelfEmptyHint",places.ReadError?"请确认程序目录可用，再刷新。":!none?"换个关键词或清除筛选试试。":
                    shelfBooks?"把漫画文件夹、ZIP、CBZ 或多页 TIFF 拖进来。":"可以把一个或多个图片文件夹直接拖进来。");
                Get<Button>("ShelfEmptyAction").Content=places.ReadError?"重新读取":!none?"清除筛选":shelfBooks?"添加书籍":"添加文件夹";
            }
            ShelfMessage(places.ReadError?"链接暂时无法读取，请检查程序目录后刷新。":null,places.ReadError);
            RebuildShelfGrid(shelfOffsets[ShelfSide]);
            if(empty)StopLibraryMonitor();
        }
        private void ShelfMessage(string message,bool problem=false){
            if(!shelfOpen)return;
            if(message==null&&OnGroupShelf)message=GroupGuide(shelfKind);
            var note=Get<TextBlock>("ShelfFootnote");
            note.Text=message??(shelfBooks?"点封面继续阅读，拖入文件夹或漫画包可添加书籍。":"可拖入文件夹，右键封面可设置是否包含子文件夹。")+
                "  移除链接会保留原文件。";
            note.ToolTip=note.Text;
            note.Foreground=Brush(problem?"#FFB9A7":message==null?"#9EACB3":"#9FDDC9");
            Show("ShelfRetry",problem);
        }
        private bool ShelfKey(KeyEventArgs e){
            if(pendingRemoval!=null){
                if(e.Key==Key.Escape){DismissRemoval();e.Handled=true;}
                else if(e.Key!=Key.Enter&&e.Key!=Key.Tab&&e.Key!=Key.Space)e.Handled=true;
                return true;
            }
            if(prefs.IsVisible)return false;
            var ctrl=(Keyboard.Modifiers&ModifierKeys.Control)!=0;
            if(e.Key==Key.Escape){
                if(!e.IsRepeat){
                    if(pathScan!=null)CancelHomeLookup();
                    else if(ShelfSearchBox.Text.Length!=0){ShelfSearchBox.Clear();FocusViewer();}
                    else if(ShelfSearchBox.IsKeyboardFocusWithin)FocusViewer();
                    else ReturnHome();
                }
            }else if(ctrl&&e.Key==Key.F){ShelfSearchBox.Focus();ShelfSearchBox.SelectAll();}
            else if(ctrl&&e.Key==Key.N&&OnGroupShelf){if(!e.IsRepeat)EditGroup(null,false);}
            else if(e.Key==Key.Enter){
                if(!e.IsRepeat&&ShelfCount>0){
                    if(OnGroupShelf)OpenGroup(shelfGroups[Math.Max(0,shelfCursor)]);
                    else VisitPlace(shelfItems[Math.Max(0,shelfCursor)]);
                }
            }else if(e.Key==Key.F5){if(!e.IsRepeat)ReloadShelf(false);}
            else if(ShelfSearchBox.IsKeyboardFocusWithin)return true;
            else if(e.Key==Key.V&&Keyboard.Modifiers==ModifierKeys.None&&!shelfBooks){
                if(!e.IsRepeat)SetCovers(!options.Mosaic);
            }
            else if((e.Key==Key.Apps||(e.Key==Key.F10||e.SystemKey==Key.F10)&&Keyboard.Modifiers==ModifierKeys.Shift)&&ShelfCount>0){
                if(!e.IsRepeat){
                    int at=Math.Max(0,shelfCursor);
                    RevealShelfIndex(at);
                    FillShelfGrid();ShelfScroll.UpdateLayout();
                    ShelfTile tile;
                    if(shelfTiles.TryGetValue(at,out tile))tile.OpenMenu(this);
                }
            }
            else if(ctrl&&e.Key==Key.K&&!shelfBooks){if(!e.IsRepeat)LibraryMaterials(true);}
            else if(ctrl&&(e.Key==Key.L||e.Key==Key.O||e.Key==Key.OemComma||e.Key==Key.V))return false;
            else if(e.Key==Key.G){if(!e.IsRepeat)ToggleGallery();}
            else if(e.Key==Key.B){if(!e.IsRepeat)ToggleReader();}
            else if(e.Key==Key.PageDown)ShelfScroll.PageDown();
            else if(e.Key==Key.PageUp)ShelfScroll.PageUp();
            else if(e.Key==Key.Home||e.Key==Key.End||e.Key==Key.Left||e.Key==Key.Right||e.Key==Key.Up||e.Key==Key.Down){
                if(ShelfCount>0){
                    int next=e.Key==Key.Home?0:e.Key==Key.End?ShelfCount-1:shelfCursor<0?0:
                        shelfCursor+(e.Key==Key.Up?-shelfColumns:e.Key==Key.Down?shelfColumns:e.Key==Key.Left?-1:1);
                    shelfCursor=Math.Max(0,Math.Min(next,ShelfCount-1));
                    RevealShelfIndex(shelfCursor);
                }
            }else return true;
            e.Handled=true;return true;
        }
    }
}
