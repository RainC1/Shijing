using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace Shijing {
    internal sealed partial class Viewer {
        private const int MinMatch=65;
        private readonly LatestWork searchWorker=new LatestWork();
        private readonly PhotoSearch photoSearch=new PhotoSearch();
        private ContentSearch contentSearch=new ContentSearch(ModelPack.BesideViewer());
        private TextBox QueryBox{get{return Get<TextBox>("ContentQuery");}}
        private SearchView results;

        // Keep the original gallery and viewer snapshots independent of the
        // subset being inspected. A search within results changes the reference
        // but keeps the same scope, so users can pivot without losing photos.
        private sealed class SearchView {
            internal List<string> Scope,SourcePaths,OldPicks;
            internal List<string> BaseScope;
            internal string IndexRoot,BaseRange,Example,Seed;
            internal SmartMode Mode;
            internal int Limit=5,Shape;
            internal bool HD,FavoriteOnly;
            internal bool HasFilter{get{return Shape!=0||HD||FavoriteOnly;}}
            internal List<int> OldPanes;
            internal int OldIndex;
            internal string OldCursor,LastFocus,Reference,Query,Problem,Range;
            internal bool FromViewer,OldFromGallery,OldSelection,OldLinked,ViewChanged,Alternative;
            internal double OldOffset;
            internal CancellationTokenSource Pending;
            internal SearchResult Data;
            internal readonly Dictionary<string,FoundPhoto> Displayed=
                new Dictionary<string,FoundPhoto>(StringComparer.OrdinalIgnoreCase);
            internal readonly Dictionary<string,int> GroupOf=
                new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            internal readonly List<int> Starts=new List<int>();
            internal List<List<FoundPhoto>> Groups{get{return Alternative?Data.Versions:Data.Exact;}}
            internal bool IsContent{get{return Query!=null;}}
            internal string CompareReference{get{return IsContent&&Mode==SmartMode.Example?Example:Reference;}}
            internal bool IsDuplicates{get{return Reference==null&&Query==null;}}
            internal string Title{get{return IsContent?"智能找图":IsDuplicates?"查重复":"找相似";}}
        }

        private void HookVisualSearch(){
            HookSmart();
            On("SimilarPhotos",()=>{if(galleryCursor!=null)StartVisualSearch(galleryCursor);});
            On("FindDuplicates",()=>LibraryTool(false));
            On("ShowReference",()=>{
                if(results!=null&&results.Reference!=null&&results.Pending==null)ViewFile(results.Reference);
            });
            On("CancelSearch",()=>ExitVisualSearch());
            On("RefreshResults",()=>RunVisualSearch(true));
            On("MainMatches",()=>SwitchMatches(false));
            On("MoreMatches",()=>SwitchMatches(true));
            On("FindContent",()=>LibraryTool(true));
            On("SearchPictureFromName",OpenContentSearch);
            On("SearchGo",SubmitContent);
            On("ClearQuery",()=>{QueryBox.Clear();BeginContentQuery();});
            QueryBox.TextChanged+=delegate{
                Show("ContentHint",QueryBox.Text.Length==0);
                Show("ClearQuery",QueryBox.Text.Length!=0);
            };
            foreach(var name in new[]{"QueryWater","QueryLake","QueryCat","QuerySunset"}){
                var button=Get<Button>(name);
                button.Click+=delegate{QueryBox.Text=(string)button.Content;SubmitContent();};
            }
            win.SizeChanged+=delegate{SizeSearch();};
        }

        private bool ExactTagFilter{get{return SearchBox.Text.TrimStart().StartsWith("#",StringComparison.Ordinal)||
            SearchBox.Text.IndexOf(" #",StringComparison.Ordinal)>=0;}}
        private void OpenContentSearch(){
            if(results!=null&&results.IsContent){
                if(!inGallery)OpenGallery(false);
                if(results.Mode==SmartMode.Example){FocusViewer();return;}
                QueryBox.Focus();QueryBox.SelectAll();return;
            }
            StartVisualSearch(null,"");
        }
        private void BeginContentQuery(){
            var view=results;
            if(view==null||!view.IsContent)return;
            if(view.Pending!=null)view.Pending.Cancel();
            searchWorker.Replace(null);
            view.Query="";view.Pending=null;view.Data=null;view.Problem=null;view.Alternative=false;
            ResetResultCards();
            Show("SearchProgress",false);
            Show("ResultSwitch",false);Show("ShowReference",false);Show("CancelSearch",false);
            Show("RefreshResults",false);Show("GalleryEmpty",true);Show("ClearFilters",false);
            Show("SearchPictureFromName",false);
            SmartWelcome(view);
            UpdateGalleryStatus();ScheduleLayout();
        }
        private void SubmitContent(){
            if(results==null||!results.IsContent)return;
            if(!HasSmartSource(results)){OpenIndexPanel();return;}
            if(results.Mode==SmartMode.Example){ChooseSmartExample();return;}
            string query=QueryBox.Text.Trim();
            if(query.Length==0){BeginContentQuery();return;}
            results.Query=query;results.Alternative=false;
            RunVisualSearch(false);
        }
        private void StartVisualSearch(string reference,string query=null){
            CloseQuick();CloseDetails();ClosePrefs();
            if(inGallery&&searchTimer.IsEnabled)RefreshGallery(true);
            bool fromViewer=!inGallery,oldFromGallery=fromGallery;
            var scope=results!=null?results.Scope:fromViewer?paths:galleryFiles;
            bool fallback=query!=null&&inGallery&&scope.Count==0&&!String.IsNullOrWhiteSpace(SearchBox.Text)&&!ExactTagFilter;
            if(fallback){
                scope=FilteredFiles(allFavorites?marks.Favorites():(groupFiles??paths),"");
                query=SearchBox.Text.Trim();
            }
            if(query!=null&&inGallery&&scope.Count==0&&(activeGroup!=null||ExactTagFilter||galleryFilter!=0||starMinimum>0)){
                Tip("当前范围没有图片，请先添加图片或调整筛选");return;
            }
            if(query==null&&(scope.Count==0||scope.Count<2&&(reference==null||scope.Contains(reference)))){
                Tip("请先打开至少两张图片，或放宽图库筛选");return;
            }
            string seed=inGallery?galleryCursor:current;
            if(!inGallery)OpenGallery(false);
            if(results==null){
                bool filtered=!fromViewer&&(galleryFilter!=0||starMinimum!=0||!fallback&&!String.IsNullOrWhiteSpace(SearchBox.Text));
                results=new SearchView{
                    Scope=new List<string>(scope),SourcePaths=paths,OldIndex=index,
                    FromViewer=fromViewer,OldFromGallery=oldFromGallery,OldSelection=explicitSelection,OldLinked=linked,
                    OldPanes=panes.Select(p=>p.Item).ToList(),
                    OldPicks=picks.ToList(),OldCursor=galleryCursor,OldOffset=resetOffset?galleryOffset:Scroller.VerticalOffset,
                    Range=filtered?"筛选结果":fromViewer?"当前图片组":allFavorites?"我的收藏":albumTitle??"本组图片"
                };
                results.BaseScope=results.Scope;results.BaseRange=results.Range;results.Seed=seed;
            }
            results.Reference=reference;results.Query=query;results.Alternative=false;
            if(query!=null){
                results.Mode=contentSearch.Pack.Available?SmartMode.Scene:SmartMode.Words;
                if(results.BaseScope.Count==0)results.IndexRoot="";
                BindSmartRange(results);
                SmartControls(results);
                LoadSmartFolders();
                QueryBox.Text=query;
                if(query==""){BeginContentQuery();return;}
            }
            RunVisualSearch(false);
        }

        private void CancelVisualSearch(){
            if(results==null)return;
            if(results.Pending!=null)results.Pending.Cancel();
            searchWorker.Replace(null);
            results=null;
            HideSmartControls();
            Show("SearchProgress",false);
            QueryBox.Clear();
            Get<Image>("FindReference").Source=null;
        }
        private void ExitVisualSearch(bool toGallery=false){
            var view=results;
            if(view==null)return;
            CloseQuick();CloseDetails();
            CancelVisualSearch();CancelCards();
            ResetSelection();picks.AddRange(view.OldPicks);IndexPicks();
            galleryCursor=view.OldCursor;galleryOffset=view.OldOffset;
            resetOffset=true;centerCursor=false;
            FocusViewer();
            if(view.ViewChanged&&view.SourcePaths.Count==0){
                ClearComparison();StopGif();EndPan();
                ++session;Interlocked.Increment(ref turn);Interlocked.Increment(ref stripGeneration);
                strip.Children.Clear();busyTimer.Stop();browseTimer.Stop();
                paths=view.SourcePaths;index=-1;current=pending=null;ClearPicture();
                linked=view.OldLinked;explicitSelection=view.OldSelection;fromGallery=false;
                Show("Failure",false);Show("Welcome",true);RefreshPlaces();
                Text("Info","");Text("Count","");UpdateChrome();
            }else if(view.ViewChanged&&view.SourcePaths.Count>0&&view.OldIndex>=0&&view.OldIndex<view.SourcePaths.Count){
                ClearComparison();
                ++session;
                Interlocked.Increment(ref turn);
                Interlocked.Increment(ref stripGeneration);
                strip.Children.Clear();
                paths=view.SourcePaths;index=view.OldIndex;
                explicitSelection=view.OldSelection;linked=view.OldLinked;
                if(view.OldPanes.Count>=2)SetComparison(view.OldPanes,index,false);
                else Request(index);
            }
            if(view.FromViewer&&!toGallery){
                HideGallery();fromGallery=view.OldFromGallery;
            }else{
                if(!inGallery)OpenGallery(false);
                else RefreshGallery(false);
            }
        }

        private void RunVisualSearch(bool refresh){
            var view=results;
            if(view==null)return;
            searchTimer.Stop();FocusViewer();Show("Tip",false);
            if(view.Pending!=null)view.Pending.Cancel();
            var request=view.Pending=new CancellationTokenSource();
            var token=request.Token;
            string reference=view.Reference,query=view.Query;
            var mode=view.Mode;
            var scope=view.Scope;
            string root=view.IndexRoot,example=view.Example;
            var content=contentSearch;
            view.Data=null;view.Problem=null;
            ResetResultCards();
            Show("SearchPictureFromName",false);Show("ContentExamples",false);
            if(query!=null)SmartControls(view);else HideSmartControls();
            Show("SmartIllustration",false);Show("SmartActions",false);
            Show("ShowReference",reference!=null);
            Get<Button>("ShowReference").IsEnabled=false;
            Get<Image>("FindReference").Source=null;
            Get<Button>("ShowReference").ToolTip=reference;
            Show("RefreshResults",false);Show("CancelSearch",true);Show("ResultSwitch",false);
            Show("GalleryEmpty",true);Show("ClearFilters",false);
            Show("SearchProgress",false);
            Text("EmptyTitle","正在检查图片…");Text("EmptyReason","只读取本地文件，按 Esc 可以取消");
            SetResultHeading(query!=null?(mode==SmartMode.Example?"正在查找同类图片":"正在查找「"+query+"」"):reference==null?"检查重复图片":"参考图   "+Path.GetFileName(reference),
                query!=null?SmartRangeText(view):view.Range+"  ·  "+view.Scope.Count.ToString("N0")+" 张");
            Text("GalleryCount",view.Scope.Count.ToString("N0")+" 张");
            UpdateGalleryStatus();ScheduleLayout();
            searchWorker.Replace(delegate{
                try{
                    if(refresh){if(query==null)photoSearch.Clear();else{content.Clear();smart.Clear();}}
                    if(query!=null&&mode==SmartMode.Example){
                        Picture preview=null;
                        try{preview=miniCache.Get(example,184);}catch(Exception){}
                        if(preview!=null)Later(delegate{
                            if(!closed&&results==view&&view.Pending==request)Get<Image>("ExampleImage").Source=preview.Bitmap;
                        });
                    }
                    if(reference!=null){
                        Picture preview=null;
                        try{preview=miniCache.Get(reference,184);}catch(Exception){}
                        if(preview!=null)Later(delegate{
                            if(!closed&&results==view&&view.Pending==request)Get<Image>("FindReference").Source=preview.Bitmap;
                        });
                    }
                    token.ThrowIfCancellationRequested();
                    Action<string,int,int> report=(message,done,total)=>{
                        Later(delegate{
                            if(closed||results!=view||view.Pending!=request)return;
                            Text("EmptyTitle",message+"…");
                            Show("SearchProgress",total>0);
                            Get<Border>("SearchProgressValue").Width=total>0?270.0*done/total:0;
                            Text("EmptyReason",(total>0?done.ToString("N0")+" / "+total.ToString("N0")+"    ·    ":"")+"按 Esc 取消");
                        });
                    };
                    var found=query==null?photoSearch.Run(scope,reference,token,report):
                        smart.Run(content,scope,root,mode,query,example,token,report,refresh);
                    Later(delegate{FinishSearch(view,request,found,null);});
                }catch(OperationCanceledException){}
                 catch(Exception ex){
                    string problem=ex is IOException?ex.Message:query!=null&&mode==SmartMode.Words?
                        "无法读取图片文字，请检查 Windows 文字识别语言。":query!=null?
                        "无法运行离线模型，请检查模型包和 Windows 机器学习组件。":"请检查文件是否可用，或缩小查找范围后再试。";
                    Later(delegate{FinishSearch(view,request,null,problem);});
                }
            });
        }
        private void FinishSearch(SearchView view,CancellationTokenSource request,SearchResult data,string problem){
            if(closed||results!=view||view.Pending!=request)return;
            view.Pending=null;view.Data=data;view.Problem=problem;
            if(view.IsContent&&data!=null&&data.IndexedFiles!=null)view.Scope=data.IndexedFiles;
            Show("SearchProgress",false);
            Show("CancelSearch",false);Show("RefreshResults",true);Show("ClearFilters",true);
            Get<Button>("ShowReference").IsEnabled=data!=null;
            if(data!=null&&view.IsDuplicates){
                if(data.Exact.Count==0&&data.Versions.Count!=0)view.Alternative=true;
                else if(data.Versions.Count==0)view.Alternative=false;
            }
            ShowMatches();
        }
        private void ResetResultCards(){
            CancelCards();
            galleryCursor=null;ResetSelection();
            results.LastFocus=null;
            results.Displayed.Clear();results.GroupOf.Clear();results.Starts.Clear();
            galleryFiles=new List<string>();
            galleryOffset=0;resetOffset=true;centerCursor=false;
            CardsCanvas.Height=0;
        }
        private void SetResultHeading(string title,string detail){
            Text("ResultTitle",title);Text("ResultSubtitle",detail);
            Get<TextBlock>("ResultTitle").ToolTip=title;
            Get<TextBlock>("ResultSubtitle").ToolTip=detail;
        }
        private void SwitchMatches(bool alternative){
            if(results==null||results.Data==null||results.Alternative==alternative)return;
            results.Alternative=alternative;
            ShowMatches();
        }
        private void RecoverSearch(){
            if(results.IsContent&&RecoverSmart(results))return;
            if(results.Data!=null&&!results.IsDuplicates&&!results.Alternative&&results.Data.Ranked.Count!=0)
                SwitchMatches(true);
            else if(results.Data!=null&&results.IsDuplicates&&results.Groups.Count==0&&
                    results.Data.Exact.Count+results.Data.Versions.Count>0)SwitchMatches(!results.Alternative);
            else ExitVisualSearch();
        }

        private void AddMatch(FoundPhoto photo,int group){
            galleryFiles.Add(photo.File);
            photo.Rank=galleryFiles.Count;
            results.Displayed[photo.File]=photo;
            if(group>=0)results.GroupOf.Add(photo.File,group);
            if(photo.Width>0&&photo.Height>0)galleryRatios[photo.File]=(double)photo.Width/photo.Height;
        }
        private void ShowMatches(){
            ResetResultCards();
            var view=results;
            var data=view.Data;
            var primary=Get<Button>("MainMatches");
            var secondary=Get<Button>("MoreMatches");
            var recovery=Get<Button>("ClearFilters");
            recovery.Content="返回";
            Show("ResultSwitch",data!=null);
            Accent(primary,!view.Alternative);Accent(secondary,view.Alternative);
            if(data==null){
                SetResultHeading(view.Title+"未完成","可按 F5 重试，或返回图库");
                Text("EmptyTitle","未能完成查找");
                Text("EmptyReason",view.Problem);
            }else{
                string summary=view.Range+"  ·  "+view.Scope.Count.ToString("N0")+" 张";
                if(data.Skipped>0)summary+="  ·  跳过 "+data.Skipped+" 张";
                if(data.NoPreview>0)summary+="  ·  "+data.NoPreview+" 张无法预览";
                if(view.IsContent){
                    ShowSmartMatches(view,primary,secondary,recovery);
                }else if(view.Reference!=null){
                    foreach(var f in data.Ranked)if(view.Alternative||f.Score>=MinMatch)AddMatch(f,-1);
                    SetResultHeading("参考图   "+Path.GetFileName(view.Reference),summary+"  ·  按画面相似度排序");
                    primary.Content="相似度 ≥ "+MinMatch+"%";
                    secondary.Content="全部候选  "+data.Ranked.Count;
                    primary.ToolTip="按颜色、明暗、构图和细节估算，仅供筛选";
                    secondary.ToolTip="包括相似度较低的图片，按分数从高到低排列";
                    if(galleryFiles.Count==0){
                        Text("EmptyTitle",data.Ranked.Count>0?"没有达到 "+MinMatch+"% 的图片":"没有其他可比较的图片");
                        Text("EmptyReason",data.Ranked.Count>0?"可以放宽范围，查看按相似度排列的全部候选。":"请检查文件格式，或换一组照片再试。");
                        if(data.Ranked.Count>0)recovery.Content="查看全部候选";
                    }
                }else{
                    int group=0;
                    foreach(var set in view.Groups){
                        view.Starts.Add(galleryFiles.Count);
                        foreach(var photo in set)AddMatch(photo,group);
                        group++;
                    }
                    primary.Content="完全重复  "+data.Exact.Count+" 组";
                    secondary.Content="近似版本  "+data.Versions.Count+" 组";
                    primary.ToolTip="文件内容已经逐字节核对";
                    secondary.ToolTip="画面接近，可能有尺寸、方向、压缩或其他差异。完全重复的文件只显示一份。";
                    int copies=data.Exact.Sum(g=>g.Count-1);
                    SetResultHeading(view.Alternative?"近似版本  ·  请逐组核对":
                        copies>0?"完全重复  ·  共 "+copies+" 份额外副本":"完全重复",summary+"  ·  原文件保留");
                    if(galleryFiles.Count==0){
                        Text("EmptyTitle",view.Alternative?"未发现近似版本":"未发现完全重复的文件");
                        Text("EmptyReason",view.Alternative?"近似检查只比较静态画面，动图只比较第一帧。":"已核对可读取的本地文件，没有更改原图。");
                        if(data.Exact.Count+data.Versions.Count>0)recovery.Content=view.Alternative?"查看完全重复":"查看近似版本";
                    }
                }
            }
            Show("GalleryEmpty",galleryFiles.Count==0);
            galleryCursor=galleryFiles.FirstOrDefault();
            Text("GalleryCount",galleryFiles.Count.ToString("N0")+" 张");
            UpdateGalleryStatus();ScheduleLayout();
        }

        private void ResultStatus(){
            var view=results;
            if(view.IsContent&&view.CompareReference==null){
                Get<Button>("Compare").IsEnabled=galleryFiles.Count>=2&&picks.Count!=1;
                if(picks.Count==0)Text("GalleryGuide",galleryFiles.Count==0?"":SmartGuide(view));
                return;
            }
            bool reference=view.CompareReference!=null,available=galleryFiles.Count>0;
            var action=Get<Button>("ComparePicks");
            bool useGroup=!reference&&picks.Count==0;
            string label=reference?"与参考图对比":useGroup?"对比本组":"对比所选";
            action.Content=label+(picks.Count==0?"":"  "+picks.Count);
            action.IsEnabled=available&&(reference||picks.Count!=1);
            Get<Button>("Compare").IsEnabled=action.IsEnabled;
            Text("CompareLabel",label);
            Get<Button>("Compare").ToolTip=label+"  C";
            Identify(Get<Button>("Compare"),"Compare",label);
            Text("GalleryGuide",!available?"":reference?(picks.Count>0?"已选 "+picks.Count+" 张，按 C 与参考图对比":
                view.IsContent?SmartGuide(view):"单击看大图　按 C 与参考图对比　Ctrl + 单击多选"):
                picks.Count>0?"已选 "+picks.Count+" 张，可跨组对比或复制文件":
                view.Alternative?"每组只展示不同版本　相似结果请人工核对":"文件内容逐字节相同　右键可查看信息和所在位置");
        }
        private bool CompareMatches(){
            if(galleryCursor==null||results.Data==null)return true;
            if(results.IsContent&&results.CompareReference==null)return false;
            if(results.CompareReference!=null){
                var chosen=new List<string>{results.CompareReference};
                if(picks.Count==0)chosen.Add(galleryCursor);else chosen.AddRange(picks);
                ShowGallerySelection(chosen.Last(),chosen);
            } else if(picks.Count==0){
                CompareGroup(results.GroupOf[galleryCursor]);
            } else return false;
            return true;
        }
        private void CompareGroup(int group){
            if(results==null||results.Data==null||!results.IsDuplicates||group>=results.Groups.Count)return;
            var set=results.Groups[group];
            var files=set.Select(f=>f.File).Take(MaxPanes).ToList();
            if(!files.Contains(galleryCursor)&&set.Any(p=>p.File==galleryCursor))files[files.Count-1]=galleryCursor;
            ShowGallerySelection(files.Contains(galleryCursor)?galleryCursor:files.Last(),files,set.Select(p=>p.File).ToList());
            if(set.Count>MaxPanes)Tip("先对比 9 张，可从缩略图换入本组其他图片");
        }
    }
}
