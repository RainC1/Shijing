using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Shijing {
    internal sealed partial class Viewer {
#if SELFTEST
        private readonly SmartSearch smart=new SmartSearch(new SearchIndex(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"qa-smart-"+Guid.NewGuid().ToString("N")+".sqlite3")));
#else
        private readonly SmartSearch smart=new SmartSearch(new SearchIndex(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Shijing.search.sqlite3")));
#endif
        private List<IndexedFolder> smartFolders=new List<IndexedFolder>();
        private const string FolderGlyph="M2 6V4H9L12 7H20V18H2Z M2 9H20";
        private bool SmartActive{get{return inGallery&&results!=null&&results.IsContent;}}
        private void HookSmart(){
            On("WelcomeSmart",OpenContentSearch);
            On("QuickSmart",OpenContentSearch);
            On("ModeScene",()=>ChangeSmartMode(SmartMode.Scene));
            On("ModeWords",()=>ChangeSmartMode(SmartMode.Words));
            On("ModeExample",()=>ChangeSmartMode(SmartMode.Example));
            On("ChooseExample",ChooseSmartExample);
            On("ExamplePreview",ChooseSmartExample);
            On("UseCurrentImage",()=>{if(SmartActive)UseExample(results.Seed);});
            On("SmartScope",ShowSmartScopes);
            On("SmartFilter",ShowSmartFilters);
            On("AddSmartFolder",OpenIndexPanel);
            On("SmartOpenGroup",ChooseTempGroup);
            HookIndexPanel();
        }
        private void SizeSearch(){
            bool compact=LibraryWidth<800;
            SmartHeader();
            Get<Border>("QueryField").Width=compact?164:222;
            Get<TextBlock>("SmartRange").MaxWidth=compact?92:LibraryWidth<945?150:230;
            Show("SmartFilterLabel",LibraryWidth>=706);
            Show("ManageLabel",LibraryWidth>=706);
            foreach(var name in new[]{"ModeScene","ModeWords","ModeExample","MainMatches","MoreMatches"})
                Get<Button>(name).Padding=new Thickness(compact?8:12,0,compact?8:12,0);
            Show("SmartIllustration",SmartActive&&results.Query==""&&win.ActualHeight>=520);
        }
        private void SmartHeader(){
            Show("QuickSmart",!inGallery&&!Reading&&index>=0&&win.ActualWidth>=800);
            Show("QuickSmartLabel",win.ActualWidth>=1080);
        }
        private void HideSmartControls(){
            Show("SmartBar",false);Show("SmartActions",false);Show("SmartIllustration",false);
            Show("ExampleEditor",false);Show("ContentEditor",false);Show("ContentExamples",false);
            Get<Image>("ExampleImage").Source=null;
            if(IndexPanelOpen)CloseIndexPanel();
        }
        private bool HasSmartSource(SearchView view){
            return view.IndexRoot==null?view.BaseScope.Count>0:smartFolders.Any(f=>view.IndexRoot==""||f.Id==view.IndexRoot);
        }
        private string SmartRangeText(SearchView view){
            if(view.IndexRoot==null)return view.Range+"  ·  "+view.BaseScope.Count.ToString("N0")+" 张";
            if(view.IndexRoot=="")return smartFolders.Count==0?"尚未加入文件夹":"已加入 "+smartFolders.Count+" 个文件夹";
            var folder=smartFolders.FirstOrDefault(f=>f.Id==view.IndexRoot);
            return folder==null?"已加入的文件夹":folder.PathName+"  ·  "+folder.Total.ToString("N0")+" 张";
        }
        private static string DirectoryLabel(string path){
            var label=Path.GetFileName(path);
            return String.IsNullOrEmpty(label)?path:label;
        }
        private void BindSmartRange(SearchView view){
            if(view.IndexRoot==null){view.Scope=view.BaseScope;view.Range=view.BaseRange;}
            else{
                var folder=smartFolders.FirstOrDefault(f=>f.Id==view.IndexRoot);
                view.Range=folder==null?(smartFolders.Count==0?"查找范围":"全部文件夹"):DirectoryLabel(folder.PathName);
                if(view.Data==null||view.Data.IndexedFiles==null)view.Scope=new List<string>();
            }
            Text("SmartRange",view.Range);
            Get<Button>("SmartScope").ToolTip=SmartRangeText(view)+"\n点击切换范围";
        }
        private void SmartControls(SearchView view){
            bool model=contentSearch.Pack.Available,example=view.Mode==SmartMode.Example,words=view.Mode==SmartMode.Words;
            Show("SmartBar",true);Show("ModeScene",model);Show("ModeExample",model);
            Accent(Get<Button>("ModeScene"),view.Mode==SmartMode.Scene);
            Accent(Get<Button>("ModeWords"),words);Accent(Get<Button>("ModeExample"),example);
            Show("ContentEditor",!example);Show("ExampleEditor",example);
            Text("ContentHint",words?"输入图中出现的文字…":"描述想找的画面…");
            AutomationProperties.SetName(QueryBox,words?"图中出现的文字":"描述想找的画面");
            Show("UseCurrentImage",example&&view.Seed!=null&&view.Seed!=view.Example);
            Show("ExamplePreview",example&&view.Example!=null);
            Get<Button>("ExamplePreview").ToolTip=view.Example;
            Get<Button>("ChooseExample").Content=view.Example==null?"选择参考图":"换一张";
            Get<Button>("RefreshResults").ToolTip=view.IndexRoot==null?"重新分析本组图片  F5":"重新检索  F5\n有新图片时，请在「管理文件夹」中更新";
            UpdateSmartFilter(view);SizeSearch();
        }
        private void SmartWelcome(SearchView view,bool focus=true){
            bool has=HasSmartSource(view),example=view.Mode==SmartMode.Example,words=view.Mode==SmartMode.Words;
            SmartControls(view);
            Show("SmartActions",!has);Show("ContentExamples",has&&!example);
            Get<Image>("ExampleImage").Source=null;
            var texts=words?new[]{"付款","订单编号","会议","快递"}:new[]{"水","雪山下的湖泊","猫","海边日落"};
            int n=0;
            foreach(string name in new[]{"QueryWater","QueryLake","QueryCat","QuerySunset"})
                Get<Button>(name).Content=texts[n++];
            SetResultHeading(words?"查找图片里的文字":example?"按参考图内容查找":"按画面内容查找",SmartRangeText(view));
            Text("GalleryCount",view.IndexRoot==null?view.BaseScope.Count.ToString("N0")+" 张":
                view.IndexRoot==""?smartFolders.Count+" 个文件夹":smartFolders.Where(f=>f.Id==view.IndexRoot).Sum(f=>f.Total).ToString("N0")+" 张");
            Text("EmptyTitle",!has?"先选择要搜索的图片":words?"图里写了什么？":example?"想找和哪张图相似的照片？":"想找什么样的照片？");
            Text("EmptyReason",!has?"加入文件夹，方便以后跨目录查找。临时打开只在本次使用，不保存索引。":
                words?(view.IndexRoot!=null?"输入截图或照片里的文字，多个关键词用空格隔开。仅搜索已开启文字识别的文件夹。":
                    "输入截图或照片里的文字，多个关键词用空格隔开。使用 Windows 在本机识别。"):
                example?"把一张参考图拖到这里，或点击「选择参考图」。按画面内容查找，自动排除参考图本身。":
                "用中文描述景物或场景。图片在本机分析，无需先打标签。");
            if(focus&&!IndexPanelOpen){
                if(!example){QueryBox.Focus();QueryBox.SelectAll();}else FocusViewer();
            }
        }
        private void ChangeSmartMode(SmartMode mode){
            if(!SmartActive||results.Mode==mode)return;
            if(mode!=SmartMode.Words&&!contentSearch.Pack.Available)return;
            var view=results;
            if(mode==SmartMode.Example&&galleryCursor!=null)view.Seed=galleryCursor;
            view.Mode=mode;view.Example=null;
            BeginContentQuery();
        }
        private void ChooseSmartExample(){
            if(!SmartActive)return;
            var picker=new OpenFileDialog{Title="选择一张参考图",Filter=ImageDecoder.Filter,CheckFileExists=true};
            if(picker.ShowDialog(win)==true)UseExample(picker.FileName);
        }
        private void UseExample(string file){
            if(String.IsNullOrEmpty(file)||!contentSearch.Pack.Available)return;
            if(!PhotoCatalog.ValidSavedImage(file)){Tip("请选一张支持的本机图片");return;}
            if(!SmartActive){
                if(results!=null&&results.IsContent)OpenGallery(false);
                else StartVisualSearch(null,"");
            }
            if(!SmartActive)return;
            results.Mode=SmartMode.Example;results.Example=file;results.Alternative=false;
            results.Query=Path.GetFileName(file);
            Get<Image>("ExampleImage").Source=null;
            if(!HasSmartSource(results)){OpenIndexPanel();return;}
            RunVisualSearch(false);
        }
        private void ChooseTempGroup(){
            try{
                string folder=FolderPicker.Browse(win,current==null?null:Path.GetDirectoryName(current));
                if(!String.IsNullOrWhiteSpace(folder))LoadTemporaryGroup(new[]{folder});
            }catch(Exception){Tip("无法选择目录，请拖入本地文件夹");}
        }
        private async void LoadTemporaryGroup(string[] pathsToOpen){
            if(!SmartActive)return;
            var view=results;
            BeginContentQuery();
            var request=view.Pending=new CancellationTokenSource();
            try{
                Text("EmptyTitle","正在读取图片…");
                var files=await Task.Run(()=>PhotoCatalog.Collect(pathsToOpen,request.Token));
                if(closed||results!=view||view.Pending!=request)return;
                if(files.Count==0)throw new IOException("没有找到可查看的图片");
                view.Pending=null;
                view.BaseScope=files;view.BaseRange="临时图片组";view.Seed=files[0];
                SelectSmartScope(null);
            }catch(OperationCanceledException){}
             catch(Exception ex){
                if(!closed&&view==results&&view.Pending==request){
                    BeginContentQuery();Tip(ex is IOException?ex.Message:"无法读取该文件夹");
                }
            }
        }
        private bool SmartDrop(string[] incoming){
            if(IndexPanelOpen){
                if(incoming!=null&&incoming.Length==1)SetIndexPath(incoming[0]);
                else IndexNotice("请一次拖入一个本地文件夹。",true);
                return true;
            }
            if(!SmartActive||incoming==null||incoming.Length==0)return false;
            if(incoming.Length==1&&ImageDecoder.Supports(incoming[0])&&results.Mode==SmartMode.Example){
                UseExample(incoming[0]);return true;
            }
            if(HasSmartSource(results)||incoming.Any(ReaderBook.ArchiveName))return false;
            LoadTemporaryGroup(incoming);return true;
        }
        private void SelectSmartScope(string root){
            if(!SmartActive)return;
            var view=results;
            view.IndexRoot=root;view.Data=null;view.Alternative=false;
            BindSmartRange(view);
            if(!String.IsNullOrEmpty(view.Query)&&HasSmartSource(view))RunVisualSearch(false);
            else BeginContentQuery();
        }
        private void ShowSmartScopes(){
            if(!SmartActive)return;
            CloseQuick();
            string root=results.IndexRoot;
            if(results.BaseScope.Count>0){
                var group=MenuAction("ScopeOpened","M2 4H20V18H2Z M2 16L8 9 12 13 15 10 20 15",
                    results.BaseRange,results.BaseScope.Count+" 张",()=>SelectSmartScope(null));
                Accent(group,root==null);
            }
            if(smartFolders.Count>0){
                var all=MenuAction("ScopeEvery",FolderGlyph,"全部文件夹",smartFolders.Count+" 个",()=>SelectSmartScope(""));
                Accent(all,root=="");
                Divider();
                int n=0;
                foreach(var item in smartFolders){
                    string label=DirectoryLabel(item.PathName);
                    if(smartFolders.Count(f=>DirectoryLabel(f.PathName)==label)>1)label=item.PathName;
                    var chosen=MenuAction("ScopeSaved"+n++,FolderGlyph,label,item.Total+" 张",()=>SelectSmartScope(item.Id));
                    chosen.ToolTip=item.PathName+(item.ReadText?"\n已开启文字识别":"");
                    Accent(chosen,root==item.Id);
                }
            }
            Divider();
            MenuAction("ScopeTemp","M2 8V4H9L12 7H20V19H2Z M8 13H14M12 11L14 13 12 15",
                "临时打开一组图","不保存",ChooseTempGroup);
            MenuAction("ScopeAdd","M2 10H18M10 2V18","管理文件夹","",OpenIndexPanel);
            DropQuick("SmartScope",262);
        }
        private void DropQuick(string anchor,int width){
            var b=Get<Button>(anchor);
            PlaceQuick(b.TranslatePoint(new Point(0,b.ActualHeight+3),Get<Grid>("Root")),width);
        }
        private void UpdateSmartFilter(SearchView view){
            int count=(view.Shape==0?0:1)+(view.FavoriteOnly?1:0)+(view.HD?1:0)+
                (view.Limit!=5&&view.Mode!=SmartMode.Words&&!view.Alternative?1:0);
            Accent(Get<Button>("SmartFilter"),count!=0);
            Text("SmartFilterLabel",count==0?"筛选":"筛选 "+count);
        }
        private void ApplySmartFilter(SearchView view){
            if(!SmartActive||view!=results)return;
            UpdateSmartFilter(view);
            if(view.Data!=null)ShowMatches();
        }
        private void ResetSmartFilter(SearchView view){
            view.Shape=0;view.FavoriteOnly=view.HD=false;view.Limit=5;
            ApplySmartFilter(view);
        }
        private void ShowSmartFilters(){
            if(!SmartActive)return;
            CloseQuick();
            var view=results;
            var row=QuickGroup("方向");
            var labels=new[]{"全部","横图","竖图","方图"};
            for(int i=0;i<labels.Length;i++){
                int option=i;
                GroupAction(row,"Shape"+i,labels[i],labels[i],46,view.Shape==i,
                    ()=>{view.Shape=option;ApplySmartFilter(view);});
            }
            if(view.Mode!=SmartMode.Words){
                var top=QuickGroup("优先");
                foreach(int count in new[]{5,20,50}){
                    GroupAction(top,"Top"+count,count+" 张","最多显示 "+count+" 张较相关的图片",62,view.Limit==count,
                        ()=>{view.Limit=count;view.Alternative=false;ApplySmartFilter(view);});
                }
            }
            Divider();
            Accent(MenuAction("SmartHD","M2 4H20V18H2Z M5 8V14M5 11H9M9 8V14M13 8H15Q19 11 15 14H13Z",
                "长边至少 1920 像素",view.HD?"✓":"",()=>{view.HD=!view.HD;ApplySmartFilter(view);}),view.HD);
            Accent(MenuAction("SmartLoved","M10 18C8 15 1 11 1 6A5 5 0 0 1 10 4A5 5 0 0 1 19 6C19 11 12 15 10 18Z",
                "只看收藏",view.FavoriteOnly?"✓":"",()=>{view.FavoriteOnly=!view.FavoriteOnly;ApplySmartFilter(view);}),view.FavoriteOnly);
            Divider();
            MenuAction("SmartReset","M4 4L17 17M17 4L4 17","重置筛选","",()=>ResetSmartFilter(view));
            DropQuick("SmartFilter",272);
        }
        private bool SmartAccept(SearchView view,FoundPhoto photo){
            if(view.HD&&Math.Max(photo.Width,photo.Height)<1920)return false;
            if(view.FavoriteOnly&&!marks.Get(photo.File).Favorite)return false;
            if(view.Shape==0)return true;
            if(photo.Width<1||photo.Height<1)return false;
            double ratio=(double)photo.Width/photo.Height;
            return view.Shape==(ratio>1.05?1:ratio<1/1.05?2:3);
        }
        private string SmartGuide(SearchView view){
            if(view.Mode==SmartMode.Words)return "按文字匹配排序　右键复制图中文字　Ctrl + K 换搜索词";
            return view.Mode==SmartMode.Example?"按内容相似程度排序　按 C 与参考图对比　右键更换参考图":
                "按画面相关性排序　Ctrl + 单击多选　Ctrl + K 换搜索词";
        }
        private void ShowSmartMatches(SearchView view,Button primary,Button secondary,Button recovery){
            var data=view.Data;
            bool words=view.Mode==SmartMode.Words,example=view.Mode==SmartMode.Example;
            var ranked=view.HasFilter?data.Ranked.Where(f=>SmartAccept(view,f)).ToList():data.Ranked;
            var best=words?ranked:example?ContentSearch.SimilarExamples(ranked,view.Limit).ToList():ContentSearch.Shortlist(ranked,view.Limit).ToList();
            foreach(var f in view.Alternative?ranked:best)AddMatch(f,-1);
            string summary=view.Range+"  ·  "+data.Analyzed.ToString("N0")+" 张已分析";
            if(data.Reused>0)summary+="  ·  沿用索引 "+data.Reused.ToString("N0")+" 张";
            if(data.OcrDisabled>0)summary+="  ·  "+data.OcrDisabled+" 张未开启识别";
            if(data.PendingCount>0)summary+="  ·  "+data.PendingCount+" 张待更新";
            if(data.Skipped>0)summary+="  ·  跳过 "+data.Skipped+" 张";
            if(words&&data.NoText>0)summary+="  ·  "+data.NoText+" 张未识别出文字";
            if(words&&data.OcrLanguage!=null&&!data.OcrLanguage.StartsWith("zh"))summary+="  ·  识别语言 "+data.OcrLanguage;
            SetResultHeading(words?"「"+view.Query+"」  ·  命中 "+ranked.Count+" 张":example?"参考图   "+view.Query:
                "「"+view.Query+"」的搜索结果",summary);
            Show("ResultSwitch",!words&&ranked.Count>0);
            primary.Content="最相关  "+best.Count;
            secondary.Content="全部候选  "+ranked.Count;
            primary.ToolTip="优先列出最多 "+view.Limit+" 张，筛选中可调整数量";
            secondary.ToolTip="查看全部候选，按相关性从高到低排列";
            UpdateSmartFilter(view);
            if(galleryFiles.Count>0)return;
            string title,reason;
            if(view.HasFilter&&ranked.Count==0&&data.Ranked.Count!=0){
                title="没有符合筛选条件的图片";reason="可以调整图片方向、尺寸或收藏条件。";recovery.Content="重置筛选";
            }else if(data.Analyzed==0&&view.IndexRoot!=null){
                title=words&&data.OcrDisabled>0?"请为文件夹开启文字识别":"还没有可用的索引结果";
                reason=words&&data.OcrDisabled>0?"进入文件夹管理，点「设置」，勾选「识别并保存图中文字」后更新。":
                    "请确认图片仍在原处，并在「管理文件夹」中更新。";recovery.Content="管理文件夹";
            }else if(words){
                title="没有找到「"+view.Query+"」";
                reason=data.OcrDisabled>0?"部分文件夹未开启文字识别。可在「管理文件夹」中调整设置。":
                    data.OcrLanguage!=null&&!data.OcrLanguage.StartsWith("zh")?"当前识别语言为 "+data.OcrLanguage+"。查找中文需安装 Windows 中文文字识别。":
                    "试试更短的关键词。手写、倾斜或模糊的小字有时会识别不准。";
                recovery.Content=data.OcrDisabled>0?"管理文件夹":"换个词试试";
            }else if(ranked.Count>0){
                title="没找到明显相关的画面";reason=example?"可以更换参考图，或查看按内容相似程度排列的全部候选。":
                    "试试描述得更具体一些，或查看全部候选。";recovery.Content="查看全部候选";
            }else{
                title=example?"没有其他可比较的图片":"没有可分析的图片";
                reason="请检查文件是否可读取，或换一组图片再试。";
            }
            Text("EmptyTitle",title);Text("EmptyReason",reason);
        }
        private bool RecoverSmart(SearchView view){
            if(view.Data==null)return false;
            var data=view.Data;
            if(view.HasFilter&&data.Ranked.Count>0&&!data.Ranked.Any(f=>SmartAccept(view,f)))ResetSmartFilter(view);
            else if(view.IndexRoot!=null&&(data.Analyzed==0||view.Mode==SmartMode.Words&&data.OcrDisabled>0))OpenIndexPanel();
            else if(view.Mode==SmartMode.Words)BeginContentQuery();
            else return false;
            return true;
        }
    }
}
