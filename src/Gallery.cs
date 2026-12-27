using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Shijing {
    internal sealed partial class Viewer {
        private bool inGallery,allFavorites,fromGallery,resumeGallery,pausedByGallery,changingFilters,centerCursor;
        private List<string> groupFiles;
        private List<string> galleryFiles=new List<string>();
        private readonly List<string> picks=new List<string>();
        private string galleryCursor;
        private int galleryFilter,starMinimum;
        private readonly string[] filters={"FilterAll","FilterHeart","FilterKeep","FilterNeutral","FilterReject","FilterUngrouped"};
        private readonly DispatcherTimer searchTimer=Timer(110);
        private TextBox SearchBox{get{return Get<TextBox>("GallerySearch");}}

        private void HookGallery(){
            HookGalleryRendering();
            HookVisualSearch();
            On("Gallery",delegate{
                // The library button opens album covers for a normal photo.
                // G remains the quick contact sheet for the current group.
                if(!shelfOpen&&!inGallery&&!fromGallery&&results==null&&canRecordGroup&&
                        current!=null&&!Comparing)ShowShelf(false);
                else ToggleGallery();
            });
            On("WelcomeFavorites",()=>OpenGallery(true));
            On("GroupPhotos",()=>{if(results!=null)ExitVisualSearch(true);if(inGallery)ChangeScope(false);});
            On("AllFavorites",LibraryFavorites);
            On("ClearPicks",ClearPicked);
            On("CopyPicks",CopyPickedFiles);
            On("ComparePicks",CompareSelected);
            On("ClearSearch",()=>{SearchBox.Clear();SearchBox.Focus();});
            On("StarsFilter",ShowStarFilter);
            On("ClearFilters",delegate{
                if(results!=null){RecoverSearch();return;}
                if(!allFavorites&&(groupFiles==null||groupFiles.Count==0)){
                    if(activeGroup!=null){
                        if(collections.Find(activeGroup.Id)!=null)PickGroupFiles(activeGroup);
                        else ShowShelf(false,false,activeGroup.Kind);
                        return;
                    }
                    if(monitor!=null)RefreshFolderNow();else OpenFolder();return;
                }
                if(allFavorites&&marks.Favorites().Count==0){
                    if(groupFiles!=null&&groupFiles.Count>0)ChangeScope(false);else ShowShelf(false);return;
                }
                ResetFilters();RefreshGallery(true);
            });
            for(int i=0;i<filters.Length;i++){
                int at=i;
                On(filters[i],()=>{galleryFilter=at;RefreshGallery(true);});
            }
            searchTimer.Tick+=delegate{searchTimer.Stop();if(inGallery)RefreshGallery(true);};
            SearchBox.TextChanged+=delegate {
                Show("SearchHint",SearchBox.Text.Length==0);
                Show("ClearSearch",SearchBox.Text.Length!=0);
                if(changingFilters||!inGallery)return;
                searchTimer.Stop();searchTimer.Start();
            };
        }
        private void ResetFilters(){
            galleryFilter=starMinimum=0;
            searchTimer.Stop();
            changingFilters=true;SearchBox.Clear();changingFilters=false;
        }
        private void ChangeScope(bool all){
            CancelCards();CancelSorting();
            allFavorites=all;
            ResetFilters();ResetSelection();RefreshGallery(true);
        }
        private void ShowStarFilter(){
            CloseQuick();
            for(int n=0;n<=5;n++){
                int min=n;
                string label=min==0?"全部星级":min==5?"5 星":min+" 星及以上";
                var button=MenuAction("Minimum"+min,"M10 1L13 7 20 8 15 13 16 20 10 16 4 20 5 13 0 8 7 7Z",
                    label,min==starMinimum?"✓":"",()=>{starMinimum=min;RefreshGallery(true);});
                Accent(button,min==starMinimum);
            }
            var target=Get<Button>("StarsFilter");
            PlaceQuick(target.TranslatePoint(new Point(0,target.ActualHeight+3),Get<Grid>("Root")),252);
        }

        private void ToggleGallery(){
            if(shelfOpen){if(shelfBooks)ShowShelf(false);else ReturnHome();return;}
            if(inGallery&&results!=null)ExitVisualSearch();
            else if(inGallery&&galleryFromShelf)ShowShelf(false,true,activeGroup==null?GroupKind.Folders:activeGroup.Kind);
            else if(inGallery)HideGallery();
            else if(AtHome)ShowShelf(false);
            else OpenGallery(paths.Count==0&&marks.HasFavorites);
        }
        private void OpenGallery(bool favorites){
            if(inGallery)return;
            CancelHomeLookup();
            CloseQuick();CloseDetails();ClosePrefs();EndPan();EndComparePan();
            if(fullscreen)ToggleFull();
            Show("Tip",false);
            marks.Reload();ReadCollectionBook();
            bool initial=groupFiles==null;
            if(initial){
                groupFiles=paths;allFavorites=favorites;
                galleryCursor=current;galleryOffset=0;
            }
            RefreshActiveGroup();
            if(favorites)allFavorites=true;
            if(current!=null&&(fromGallery||!allFavorites))galleryCursor=current;
            if(results!=null&&!galleryFiles.Contains(galleryCursor))galleryCursor=results.LastFocus??galleryFiles.FirstOrDefault();
            centerCursor=current!=null&&galleryCursor==current;
            fromGallery=false;
            pausedByGallery=gif!=null&&gif.IsAnimated&&!gif.Paused;
            if(pausedByGallery)gif.Paused=true;
            inGallery=true;
            Show("GalleryHost",true);Show("Previous",false);Show("Next",false);
            UpdateChrome();
            resetOffset=true;
            RefreshGallery(initial);
            if(marks.ReadError)Tip("收藏记录读取失败，当前文件夹仍可浏览");
        }

        private void HideGallery(){
            if(!inGallery)return;
            ClosePeek();
            FinishMarquee(false);
            if(sortRequest!=null)CancelSorting();
            CloseQuick();CloseDetails();
            galleryOffset=Scroller.VerticalOffset;
            inGallery=false;
            searchTimer.Stop();CancelCards();
            Show("GalleryHost",false);
            if(pausedByGallery&&gif!=null)gif.Paused=false;
            pausedByGallery=false;
            Text("NameBar",current==null?"":Path.GetFileName(current));
            Get<TextBlock>("NameBar").ToolTip=current;
            win.Title=current==null?"拾景":Path.GetFileName(current)+"  ·  拾景";
            if(Comparing)RefreshActive();
            UpdateChrome();
            FocusViewer();
        }
        private void ResetGallery(){
            resumeGallery=inGallery;
            anchorPhoto=null;CancelSorting();
            CancelVisualSearch();
            HideGallery();
            groupFiles=null;fromGallery=false;
            allFavorites=false;galleryCursor=null;
            galleryFiles.Clear();galleryRatios.Clear();ResetSelection();filtersOpen=false;
            ResetFilters();
        }
        private void CompleteGalleryOpen(){
            if(inGallery){
                groupFiles=paths;RefreshGallery(true);
            } else if(resumeGallery){
                resumeGallery=false;OpenGallery(false);
            }
        }

        private void SetGalleryChrome(){
            SmartHeader();
            DrawNavigation();
            SyncLibraryMonitor();
            Get<Border>("Tip").Margin=new Thickness(30,22,30,inGallery?66:22);
            var gallery=Get<Button>("Gallery");
            if(shelfOpen){
                bool back=!shelfBooks;
                Accent(gallery,back);
                Text("GalleryLabel",back?"返回首页":"图库");
                Identify(gallery,"Gallery",back?"返回首页":"图库");
                gallery.ToolTip=back?"返回首页  Esc":"打开图库  G";
                return;
            }
            Accent(gallery,inGallery);
            Text("GalleryLabel",inGallery?"返回":"图库");
            gallery.ToolTip=inGallery?"返回  G / Esc":current!=null&&canRecordGroup&&!fromGallery&&results==null&&!Comparing?
                "图库相册  Ctrl + G   ·   本组缩略图  G":"图库与收藏  G";
            Identify(gallery,"Gallery",inGallery?"返回":"图库");
            if(!inGallery)return;
            bool searching=results!=null;
            Show("GalleryToolbar",!searching);Show("ResultToolbar",searching);
            if(searching)gallery.ToolTip="退出查找  Esc / G";
            Text("CompareLabel",picks.Count>=2?"对比所选":"多图对比");
            Get<Button>("Compare").ToolTip="对比图库内的图片  C";
            Identify(Get<Button>("Compare"),"Compare","对比所选");
            Accent(Get<Button>("Compare"),false);
            if(searching)ResultStatus();
            string name=searching?results.Title:allFavorites?"我的收藏":albumTitle??"图库";
            Text("GalleryHeading",allFavorites?"我的收藏":albumTitle??"本组图片");
            Get<TextBlock>("GalleryHeading").ToolTip=allFavorites?"我的收藏":albumTitle;
            if(!searching)DrawGalleryExtra();
            Text("NameBar",searching?name:"");
            Get<TextBlock>("NameBar").ToolTip=null;
            win.Title=name+"  ·  拾景";
        }

        private static bool MatchName(string name,string[] terms){
            int offset=0;
            foreach(var term in terms){
                int at=name.IndexOf(term,offset,StringComparison.OrdinalIgnoreCase);
                if(at<0)return false;
                offset=at+term.Length;
            }
            return true;
        }

        private List<string> FilteredFiles(List<string> source,string nameFilter){
            var terms=nameFilter.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
            var visible=new List<string>(source.Count);
            foreach(string file in source){
                if(terms.Length>0&&!collections.MatchesPhoto(file,terms))continue;
                if(galleryFilter!=0||starMinimum>0){
                    var mark=marks.Get(file);
                    if(galleryFilter==1&&!mark.Favorite || galleryFilter==2&&mark.Flag!=1 ||
                       galleryFilter==3&&mark.Flag!=0 || galleryFilter==4&&mark.Flag!=-1 ||
                       galleryFilter==5&&collections.InFavoriteFolder(file)||mark.Stars<starMinimum)continue;
                }
                visible.Add(file);
            }
            return visible;
        }
        private void RefreshGallery(bool top){
            if(!inGallery)return;
            searchTimer.Stop();
            if(results!=null){UpdateGalleryStatus();ScheduleLayout();return;}
            Show("ClearFilters",true);Show("ContentExamples",false);
            bool contentAvailable=contentSearch.Pack.Available;
            Show("FindContent",true);
            var source=OrderPhotos(allFavorites?marks.Favorites():(groupFiles??paths));
            var visible=FilteredFiles(source,SearchBox.Text);
            bool fallback=contentAvailable&&visible.Count==0&&!String.IsNullOrWhiteSpace(SearchBox.Text)&&!ExactTagFilter&&
                FilteredFiles(source,"").Count>0;
            Show("SearchPictureFromName",fallback);
            Get<Button>("FindContent").IsEnabled=true;
            if(galleryCursor==null||!visible.Contains(galleryCursor)){
                int last=galleryCursor==null?0:galleryFiles.IndexOf(galleryCursor);
                galleryCursor=visible.Count>0?visible[Math.Min(visible.Count-1,Math.Max(0,last))]:null;
            }
            galleryFiles=visible;
            if(picks.Count>0){
                var allowed=new HashSet<string>(visible,StringComparer.OrdinalIgnoreCase);
                picks.RemoveAll(p=>!allowed.Contains(p));
                IndexPicks();
            }
            if(top){galleryOffset=0;resetOffset=true;}
            Show("GalleryEmpty",visible.Count==0);
            if(visible.Count==0){
                bool empty=source.Count==0;
                bool waiting=empty&&!allFavorites&&monitor!=null;
                Text("EmptyTitle",!empty?"没有匹配的图片":allFavorites?"还没有收藏":waiting?"暂时没有可用图片":"还没有打开图片");
                Text("EmptyReason",!empty?"试试其他文件名、标签、标记或星级":allFavorites?
                    "点爱心或按 H 收藏图片，之后可以在这里找到它。":waiting?"新图片会自动出现，也可以按 F5 刷新。":"打开一个本地文件夹，或把照片拖到窗口里。");
                Get<Button>("ClearFilters").Content=!empty?"清除筛选":allFavorites?groupFiles!=null&&groupFiles.Count>0?"查看本组图片":"查看相册":waiting?"刷新列表":"打开文件夹";
                if(empty&&!allFavorites&&activeGroup!=null){
                    bool exists=collections.Find(activeGroup.Id)!=null;
                    Text("EmptyTitle",exists?"还没有图片":"这个分类已被移除");
                    Text("EmptyReason",exists?"从电脑选择图片，或直接拖到这里。":"可以返回查看其他分类。");
                    Get<Button>("ClearFilters").Content=exists?"添加图片":"返回分类";
                }
            }
            DrawFilters();
            Show("FilterHeart",!allFavorites);
            Show("FilterUngrouped",allFavorites);
            for(int i=0;i<filters.Length;i++)Accent(Get<Button>(filters[i]),i==galleryFilter);
            var stars=Get<Button>("StarsFilter");
            stars.Content=starMinimum==0?"全部星级  ⌄":starMinimum==5?"5 星  ⌄":starMinimum+" 星及以上  ⌄";
            stars.Foreground=Brush(starMinimum==0?"#D2D8DC":"#FFCD72");
            Get<TextBlock>("GalleryCount").Tag=null;
            Text("GalleryCount",(visible.Count<source.Count?visible.Count.ToString("N0")+" / ":"")+source.Count.ToString("N0")+" 张");
            UpdateGalleryStatus();
            ScheduleLayout();
        }

        private void UpdateGalleryStatus(){
            if(!inGallery)return;
            Get<Button>("SimilarPhotos").IsEnabled=galleryCursor!=null&&galleryFiles.Count>1;
            Get<Button>("FindDuplicates").IsEnabled=galleryFiles.Count>1;
            Get<Button>("Compare").IsEnabled=results==null||galleryFiles.Count>0;
            foreach(var pair in galleryCards)
                pair.Value.Update(marks.Get(pair.Key),PickNumber(pair.Key),pair.Key==galleryCursor);
            Show("ClearPicks",picks.Count>0);Show("CopyPicks",picks.Count>0);
            var compare=Get<Button>("ComparePicks");
            compare.IsEnabled=picks.Count>=2;
            compare.Content=picks.Count>0?"对比所选  "+picks.Count:"对比所选";
            Text("GalleryGuide",picks.Count==0?pickMode?"点选图片或拖动框选　Shift 连选　Esc 完成":"按住空格预览　单击看大图　拖动框选":
                picks.Count==1?"再选一张即可对比":"已选 "+picks.Count+" 张，按 C 对比");
            SetGalleryChrome();
            UpdateSelectionTools();
        }
        private void PickFile(string file){
            if(file==null)return;
            selectionAnchor=file;
            if(!picks.Remove(file))picks.Add(file);
            IndexPicks();
            UpdateGalleryStatus();
        }
        private void ViewFile(string file){
            if(inGallery) {
                ShowGallerySelection(file,null);
                return;
            }
            int at=paths.IndexOf(file);
            if(at<0)return;
            if(Comparing)ClearComparison();
            Request(at);
        }
        private void CompareSelected(){
            if(!inGallery)return;
            if(picks.Count>PickLimit){Tip(ComparisonLimitNote);return;}
            if(results!=null&&CompareMatches())return;
            if(picks.Count==1){Tip("再选择一张图片，或先清空选择");return;}
            if(galleryFiles.Count<2){Tip("当前结果不足两张，请调整筛选");return;}
            var chosen=picks.ToList();
            if(chosen.Count==0){
                int start=Math.Max(0,galleryFiles.IndexOf(galleryCursor));
                for(int i=0;i<Math.Min(4,galleryFiles.Count);i++)
                    chosen.Add(galleryFiles[(start+i)%galleryFiles.Count]);
            }
            ShowGallerySelection(chosen.Last(),chosen);
        }

        private void ShowGallerySelection(string file,List<string> selected,List<string> subset=null){
            var visible=new List<string>(subset??galleryFiles);
            if(results!=null){
                results.LastFocus=galleryCursor;
                if(results.CompareReference!=null&&(selected!=null||file==results.CompareReference))visible.Insert(0,results.CompareReference);
            }
            int at=visible.IndexOf(file);
            if(at<0||selected!=null&&selected.Any(p=>!visible.Contains(p)))return;
            if(results!=null)results.ViewChanged=true;
            galleryCursor=file;
            HideGallery();ClearComparison();
            if(scan!=null)scan.Cancel();
            ++session;
            Interlocked.Increment(ref turn);
            Interlocked.Increment(ref stripGeneration);
            strip.Children.Clear();
            Show("Welcome",false);Show("Failure",false);
            Show("Previous",false);Show("Next",false);
            paths=visible;index=at;
            fromGallery=true;explicitSelection=false;
            if(selected!=null){
                linked=true;
                SetComparison(selected.Select(p=>visible.IndexOf(p)).ToList(),at,false);
            } else Request(at);
        }

        private bool GalleryKey(KeyEventArgs e){
            bool ctrl=(Keyboard.Modifiers&ModifierKeys.Control)!=0;
            if(!prefs.IsVisible&&ctrl&&e.Key==Key.K){
                if(!e.IsRepeat)OpenContentSearch();
                e.Handled=true;return true;
            }
            if(!prefs.IsVisible&&ctrl&&e.Key==Key.F){
                if(results!=null)ExitVisualSearch(true);
                if(!inGallery)OpenGallery(paths.Count==0);
                SearchBox.Focus();SearchBox.SelectAll();e.Handled=true;return true;
            }
            if(!inGallery)return false;
            if(prefs.IsVisible)return false;
            if(e.Key==Key.F5&&results==null){
                if(!e.IsRepeat)RefreshFolderNow();e.Handled=true;return true;
            }
            if(QueryBox.IsKeyboardFocusWithin){
                if(e.Key==Key.Enter){
                    if(!e.IsRepeat)SubmitContent();
                    e.Handled=true;
                }else if(e.Key==Key.Escape){
                    if(!e.IsRepeat)ExitVisualSearch();
                    e.Handled=true;
                }
                return true;
            }
            if(SearchBox.IsKeyboardFocusWithin){
                if(e.Key==Key.Escape){
                    if(SearchBox.Text.Length>0)SearchBox.Clear();
                    else FocusViewer();
                    e.Handled=true;
                } else if(e.Key==Key.Enter){
                    RefreshGallery(true);
                    if(galleryFiles.Count>0)ViewFile(galleryFiles[0]);
                    e.Handled=true;
                }
                return true;
            }
            if(ctrl&&e.Key==Key.A){
                if(!e.IsRepeat){if((Keyboard.Modifiers&ModifierKeys.Shift)!=0)ClearPicked();else PickEveryPhoto();}
                e.Handled=true;return true;
            }
            if(e.Key==Key.Escape&&(marquee||pickMode)){
                if(marquee)FinishMarquee(true);else{pickMode=false;UpdateGalleryStatus();}
                e.Handled=true;return true;
            }
            if(ctrl&&(e.Key==Key.L||e.Key==Key.O||e.Key==Key.V||e.Key==Key.OemComma))return false;
            switch(e.Key){
                case Key.Escape: case Key.G: if(!e.IsRepeat)ToggleGallery();break;
                case Key.Enter: if(galleryCursor!=null)ViewFile(galleryCursor);break;
                case Key.Space: if(!e.IsRepeat)BeginPeekHold(e.Timestamp);break;
                case Key.Q: if(!e.IsRepeat&&!ctrl)OpenPeek(PeekTarget(),false);break;
                case Key.C: if(!e.IsRepeat)CompareSelected();break;
                case Key.Home:if(galleryFiles.Count>0)FocusGalleryFile(galleryFiles[0],true);break;
                case Key.End:if(galleryFiles.Count>0)FocusGalleryFile(galleryFiles.Last(),true);break;
                case Key.Left:case Key.Right:case Key.Down:case Key.Up:
                    if(galleryFiles.Count>0&&galleryFiles.Count==galleryLayout.Slots.Count){
                        int delta=e.Key==Key.Left?-1:e.Key==Key.Right?1:e.Key==Key.Up?-2:2;
                        int next=galleryLayout.ClosestInDirection(galleryFiles.IndexOf(galleryCursor),delta);
                        if((Keyboard.Modifiers&ModifierKeys.Shift)!=0)RangePick(galleryFiles[next],ctrl);
                        FocusGalleryFile(galleryFiles[next],true);
                    }
                    break;
                case Key.PageDown:Scroller.PageDown();break;
                case Key.PageUp:Scroller.PageUp();break;
                case Key.F5:
                    if(!e.IsRepeat&&results.Query!="")RunVisualSearch(true);break;
                default:return true;
            }
            e.Handled=true;return true;
        }
    }
}
