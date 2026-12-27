using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Shijing {
    internal sealed partial class Viewer {
        private IndexTask indexTask;
        private CancellationTokenSource indexCancel;
        private bool indexChanging;
        private int indexLoad;
        private string removeId,lastProgress;
        private TextBox SmartPathBox{get{return Get<TextBox>("SmartPath");}}
        private bool IndexPanelOpen{get{return Get<Grid>("SmartShade").Visibility==Visibility.Visible;}}
        private void HookIndexPanel(){
            HookAlbumIndex();
            On("ManageSources",OpenIndexPanel);On("DismissSmart",CloseIndexPanel);
            On("SmartCurrent",()=>{string path=SourceDirectory();if(path!=null)SetIndexPath(path);});
            On("BrowseSmart",()=>{
                try{
                    string folder=FolderPicker.Browse(win,SourceDirectory());
                    if(!String.IsNullOrWhiteSpace(folder))SetIndexPath(folder);
                }catch(Exception){IndexNotice("无法打开文件夹选择器，请粘贴本机路径。",true);}
            });
            On("BuildIndex",SubmitIndex);
            On("StopIndex",StopIndexing);
            On("PauseIndex",()=>{
                if(indexTask==null||indexCancel.IsCancellationRequested)return;
                bool pause=!indexTask.Paused;
                indexTask.Pause(pause);
                Get<Button>("PauseIndex").Content=pause?"继续":"暂停";
                IndexNotice(pause?"已请求暂停，正在处理的单张图片完成后会停下。":lastProgress);
                Text("ManageLabel",pause?"已暂停":"分析中");
            });
            var shade=Get<Grid>("SmartShade");
            shade.MouseLeftButtonDown+=(s,e)=>{if(e.OriginalSource==s){CloseIndexPanel();e.Handled=true;}};
            SmartPathBox.TextChanged+=delegate{
                Show("SmartPlaceholder",SmartPathBox.Text.Length==0);
                MatchIndexSettings();
            };
            DataObject.AddPastingHandler(SmartPathBox,delegate(object sender,DataObjectPastingEventArgs e){
                if(indexChanging)return;
                string value=null;
                if(e.DataObject.GetDataPresent(DataFormats.FileDrop)){
                    var items=e.DataObject.GetData(DataFormats.FileDrop) as string[];
                    if(items!=null&&items.Length==1)value=items[0];
                }else if(e.DataObject.GetDataPresent(DataFormats.UnicodeText))value=e.DataObject.GetData(DataFormats.UnicodeText) as string;
                if(value==null||value.Length>32767)return;
                try{
                    SetIndexPath(new IndexedFolder(value,false,false).PathName);e.CancelCommand();
                }catch(Exception){}
            });
        }
        private string SourceDirectory(){
            string file=galleryCursor??(results==null?null:results.Seed)??current;
            return file==null?null:Path.GetDirectoryName(file);
        }
        private bool SmartPanelKey(KeyEventArgs e){
            if(!IndexPanelOpen)return false;
            if(e.Key==Key.Escape){if(!e.IsRepeat)CloseIndexPanel();e.Handled=true;}
            else if(e.Key==Key.Enter&&SmartPathBox.IsKeyboardFocusWithin){
                if(!e.IsRepeat&&!indexChanging)SubmitIndex();
                e.Handled=true;
            }
            return true;
        }
        private void SetIndexPath(string text){
            if(!IndexPanelOpen||indexChanging||boundAlbum!=null)return;
            SmartPathBox.Text=(text??"").Trim().Trim('"');
            SmartPathBox.Focus();SmartPathBox.CaretIndex=SmartPathBox.Text.Length;
        }
        private void MatchIndexSettings(){
            if(indexChanging)return;
            if(boundAlbum!=null){MatchBoundAlbum();return;}
            string text=SmartPathBox.Text.Trim().Trim('"').TrimEnd('\\','/');
            var match=smartFolders.FirstOrDefault(f=>String.Equals(f.PathName.TrimEnd('\\','/'),text,StringComparison.OrdinalIgnoreCase));
            Get<Button>("BuildIndex").Content=match==null?"加入并分析":"更新此目录";
            if(match!=null){
                Get<CheckBox>("IndexChildren").IsChecked=match.Recursive;
                Get<CheckBox>("IndexWords").IsChecked=match.ReadText||!contentSearch.Pack.Available;
            }
        }
        private void IndexNotice(string message,bool error=false){
            var block=Get<TextBlock>("IndexMessage");
            block.Text=message??"";block.ToolTip=message;
            block.Foreground=Brush(error?"#FFB8AB":"#9FD9C6");
        }
        private void OpenIndexPanel(){
            if(!SmartActive)return;
            ShowIndexPanel(null);
        }
        private void ShowIndexPanel(SavedPlace album){
            CloseQuick();CloseDetails();ClosePrefs();FocusViewer();Show("Tip",false);
            removeId=null;boundAlbum=album;
            bool bound=album!=null;
            Show("SmartShade",true);Show("SmartCurrent",!bound&&SourceDirectory()!=null);
            Show("AlbumSyncOptions",bound);Show("IndexHeading",!bound);Show("IndexScroll",!bound);Show("BrowseSmart",!bound);
            Text("IndexTitle",bound?"智能分析  ·  "+album.Title:"管理文件夹");
            Text("IndexIntro",bound?"只分析这个相册。选项在开始分析或更新索引后生效。":"只分析你加入的本机目录。更新会检查新增、修改和移走的图片。");
            bool full=contentSearch.Pack.Available;
            if(bound){
                SmartPathBox.Text=album.Location;
                bindSettings=true;
                Get<CheckBox>("IndexChildren").IsChecked=album.Recursive;
                Get<CheckBox>("IndexWords").IsChecked=!full;
                Get<CheckBox>("FollowAlbum").IsChecked=Following(album);
                if(!indexChanging)IndexNotice("更新只分析新增、改动或未完成的图片。");
            }else if(!indexChanging){
                SmartPathBox.Clear();
                Get<CheckBox>("IndexChildren").IsChecked=true;
                Get<CheckBox>("IndexWords").IsChecked=!full;
                IndexNotice("点文件夹可在其中搜索。移出只清理索引，不会删除原图。");
            }
            Text("IndexHint",full?"索引保存在程序目录，包含图片路径和特征。勾选文字识别会额外保存明文。":
                "轻量版使用 Windows 离线识别，在程序目录的索引中保存路径和识别出的明文。");
            UpdateIndexControls();LoadSmartFolders();
            if(bound){DrawAlbumIndex();Get<Button>("DismissSmart").Focus();}
            else if(!indexChanging){SmartPathBox.Focus();SmartPathBox.SelectAll();}
        }
        private void CloseIndexPanel(){
            if(!IndexPanelOpen)return;
            Show("SmartShade",false);removeId=null;boundAlbum=null;
            if(!indexChanging)SmartPathBox.Clear();
            FocusViewer();
            if(SmartActive&&results.Query==""&&results.Mode!=SmartMode.Example)QueryBox.Focus();
        }
        private async void LoadSmartFolders(){
            int request=++indexLoad;
            try{
                if(!smart.Index.Exists&&smartFolders.Count==0){DrawIndexList();MatchIndexSettings();return;}
                var next=await Task.Run(()=>smart.Index.Folders());
                if(closed||request!=indexLoad)return;
                smartFolders=next;
                if(IndexPanelOpen){DrawIndexList();MatchIndexSettings();}
                if(SmartActive){
                    var view=results;
                    if(view.IndexRoot!=null&&view.IndexRoot.Length>0&&!next.Any(f=>f.Id==view.IndexRoot)){
                        SelectSmartScope(view.BaseScope.Count>0?null:"");return;
                    }
                    BindSmartRange(view);
                    if(view.Query==""&&view.Pending==null)SmartWelcome(view,false);
                }
            }catch(Exception ex){
                if(closed||request!=indexLoad)return;
                if(IndexPanelOpen){
                    bindSettings=false;DrawAlbumIndex();IndexNotice("无法打开本地索引。"+IndexError(ex),true);
                }
                else if(SmartActive)Tip("暂时无法读取文件夹索引，本组图片仍可查找");
            }
        }
        private void UpdateIndexControls(){
            foreach(string name in new[]{"BuildIndex","SmartPath","IndexChildren","SmartCurrent","BrowseSmart"})
                Get<UIElement>(name).IsEnabled=!indexChanging;
            if(boundAlbum!=null){
                Get<CheckBox>("IndexChildren").IsEnabled=false;
                SmartPathBox.IsReadOnly=true;
            }else SmartPathBox.IsReadOnly=false;
            Get<CheckBox>("IndexWords").IsEnabled=!indexChanging&&contentSearch.Pack.Available;
            bool working=indexTask!=null;
            Show("PauseIndex",working);Show("StopIndex",working);Show("IndexProgress",working);
            if(!working)Text("ManageLabel","管理文件夹");
            if(working){
                Get<Button>("PauseIndex").Content=indexTask.Paused?"继续":"暂停";
                Get<Button>("PauseIndex").IsEnabled=Get<Button>("StopIndex").IsEnabled=!indexCancel.IsCancellationRequested;
            }
            DrawIndexList();
        }
        private Button IndexAction(string id,string label,string hint,Action action,bool alert=false){
            var button=new Button{Content=label,FontSize=12,Height=29,Padding=new Thickness(7,0,7,0),
                ToolTip=hint,Focusable=true,Foreground=Brush(alert?"#FFBBAE":"#B1D7CC"),IsEnabled=!indexChanging};
            Identify(button,id,label);button.Click+=delegate{action();};
            return button;
        }
        private void DrawIndexList(){
            if(!IndexPanelOpen)return;
            var list=Get<StackPanel>("IndexList");
            list.Children.Clear();
            if(boundAlbum!=null){DrawAlbumIndex();return;}
            Text("IndexHeading","已加入的文件夹   "+smartFolders.Count);
            if(smartFolders.Count==0){
                list.Children.Add(new TextBlock{Text=indexChanging?"正在准备本地索引…":"还没有加入文件夹",
                    HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,19,0,18),
                    FontSize=13,Foreground=Brush("#94A1AA")});
                return;
            }
            int n=0;
            foreach(var item in smartFolders){
                int row=n++;
                bool confirm=removeId==item.Id;
                var line=new DockPanel{LastChildFill=true,Margin=new Thickness(0,3,0,3)};
                var commands=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
                DockPanel.SetDock(commands,Dock.Right);line.Children.Add(commands);
                commands.Children.Add(IndexAction("Configure"+row,"设置","调整是否包含子文件夹及文字识别",()=>{
                    removeId=null;SetIndexPath(item.PathName);MatchIndexSettings();DrawIndexList();
                    IndexNotice("修改上方选项后点「更新此目录」。关闭文字识别会清理其他文件夹未保留的文字。");
                }));
                commands.Children.Add(IndexAction("RefreshSource"+row,item.Updated==0?"继续":"更新","只分析新增、改动或未完成的图片",()=>{
                    if(!contentSearch.Pack.Available&&!item.ReadText){
                        SetIndexPath(item.PathName);IndexNotice("轻量版只能进行文字识别，请确认选项后更新。");return;
                    }
                    ChangeIndex(new IndexedFolder(item.PathName,item.Recursive,item.ReadText),false);
                }));
                commands.Children.Add(IndexAction("RemoveSource"+row,confirm?"确认移出":"移出","移除本地查找记录，保留图片文件",()=>{
                    if(removeId!=item.Id){
                        removeId=item.Id;DrawIndexList();IndexNotice("再次点击「确认移出」清理该目录的索引，保留原图。");return;
                    }
                    ChangeIndex(item,true);
                },confirm));
                string state=item.Total.ToString("N0")+" 张"+(item.Recursive?" · 含子目录":"");
                if(item.Images!=0)state+=" · 画面 "+item.Images.ToString("N0");
                if(item.ReadText)state+=" · 文字 "+item.Texts.ToString("N0");
                if(places.Albums.Any(p=>p.Id==item.Id&&p.SyncWords.HasValue))state+=" · 自动更新";
                if(item.Updated==0)state+=" · 未完成";
                if(item.Failed+item.Skipped>0)state+=" · 跳过 "+(item.Failed+item.Skipped);
                var info=new StackPanel();
                info.Children.Add(new TextBlock{Text=item.PathName,FontSize=13,Foreground=Brush("#E2E9EC"),
                    TextTrimming=TextTrimming.CharacterEllipsis});
                info.Children.Add(new TextBlock{Text=state,FontSize=11,Foreground=Brush("#9CAFB6"),
                    TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,4,0,0)});
                var pick=IndexAction("SearchSource"+row,item.PathName,item.PathName+"\n"+state+"\n点击在此目录中查找",()=>{
                    CloseIndexPanel();SelectSmartScope(item.Id);
                });
                pick.Height=54;pick.Background=Brush("#2A3035");pick.Content=info;pick.Padding=new Thickness(12,0,10,0);
                pick.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                pick.HorizontalAlignment=HorizontalAlignment.Stretch;
                pick.IsEnabled=true;
                line.Children.Add(pick);list.Children.Add(line);
            }
        }
        private static string IndexError(Exception ex){
            if(ex is IOException)return ex.Message;
            if(ex is UnauthorizedAccessException)return "没有访问权限，请检查图片目录和程序目录。";
            return "请检查路径、本机可用空间和识别组件。";
        }
        private void SubmitIndex(){
            if(indexChanging||!IndexPanelOpen)return;
            try{
                var folder=new IndexedFolder(SmartPathBox.Text,Get<CheckBox>("IndexChildren").IsChecked==true,
                    Get<CheckBox>("IndexWords").IsChecked==true);
                ChangeIndex(folder,false,boundAlbum,Get<CheckBox>("FollowAlbum").IsChecked==true);
            }catch(Exception e){IndexNotice(IndexError(e),true);}
        }
        private void StopIndexing(){
            if(indexCancel==null||indexCancel.IsCancellationRequested)return;
            indexCancel.Cancel();
            if(closed)return;
            if(runningSource!=null&&backgroundSync)DisableAlbumSync(runningSource);
            IndexNotice("正在停止，已分析的图片将保留。");
            Get<Button>("StopIndex").IsEnabled=Get<Button>("PauseIndex").IsEnabled=false;
        }
        private void IndexReport(CancellationTokenSource request,string phase,int done,int total){
            if(closed||indexCancel!=request||request.IsCancellationRequested||indexTask.Paused)return;
            string part=total>0?done.ToString("N0")+" / "+total.ToString("N0"):done.ToString("N0")+" 张";
            lastProgress=phase+"   "+part;
            double share=total<=0?0:Math.Min(1.0,(double)done/total);
            Get<Border>("IndexProgressFill").Width=Get<Border>("IndexProgress").ActualWidth*share;
            IndexNotice(lastProgress);
            Text("ManageLabel",total>0?"分析 "+(int)(share*100)+"%":"收集中");
            if(inGallery&&results==null&&activeAlbum!=null&&!allFavorites)DrawGalleryExtra();
        }
        private async void ChangeIndex(IndexedFolder folder,bool remove,SavedPlace album=null,bool follow=false,bool automatic=false){
            if(indexChanging)return;
            runningSource=folder;backgroundSync=automatic;
            queuedAlbums.Remove(folder.Id);
            var view=results;
            var root=view==null?null:view.IndexRoot;
            var query=view==null?null:view.Query;
            bool added=!smartFolders.Any(f=>f.Id==folder.Id);
            var pack=contentSearch.Pack;
            ++indexLoad;indexChanging=true;removeId=null;
            var request=indexCancel=new CancellationTokenSource();
            var work=new IndexTask(request.Token,(phase,done,total)=>Later(()=>IndexReport(request,phase,done,total)));
            indexTask=remove?null:work;
            Get<Border>("IndexProgressFill").Width=0;
            lastProgress=remove?"正在清理本地索引…":"正在检查文件夹…";
            Text("ManageLabel",remove?"清理中":"收集中");
            IndexNotice(lastProgress);UpdateIndexControls();
            string finalText;bool error=false,canceled=false;
            try{
                await Task.Run(delegate{
                    if(remove)smart.Index.Remove(folder.Id);
                    else{
                        if(automatic&&!SyncAllowed(album,folder))throw new OperationCanceledException();
                        smart.Index.Build(folder,pack,work,automatic);
                    }
                });
                finalText=remove?"已移出，原图保留。":"已完成  ·  新分析 "+work.Processed+" 张  ·  沿用 "+work.Reused+" 张"+
                    (work.Failed+folder.Skipped>0?"  ·  跳过 "+(work.Failed+folder.Skipped)+" 项":"");
            }catch(OperationCanceledException){canceled=true;finalText="已停止。下次点「继续」或「更新」，可沿用已完成的分析。";}
             catch(Exception ex){error=true;finalText=IndexError(ex);}
            if(!automatic&&!error&&!canceled){
                if(!SaveSyncChoice(folder,album,follow,remove))finalText+="  ·  自动更新设置未能保存，请刷新相册。";
            }
            ++indexLoad;
            try{smartFolders=await Task.Run(()=>smart.Index.Folders());}
            catch(Exception ex){error=true;finalText=IndexError(ex);}
            indexTask=null;indexChanging=false;indexCancel=null;runningSource=null;backgroundSync=false;
            work.Dispose();request.Dispose();
            if(closed)return;
            if(error)albumIndexErrors[folder.Id]=finalText;
            else if(!canceled)albumIndexErrors.Remove(folder.Id);
            UpdateIndexControls();IndexNotice(finalText,error);
            if(boundAlbum!=null){
                bindSettings=true;MatchBoundAlbum();
            }else if(!error&&!canceled){
                SmartPathBox.Clear();
                Get<CheckBox>("IndexWords").IsChecked=!contentSearch.Pack.Available;
                Get<CheckBox>("IndexChildren").IsChecked=true;
            }
            if(inGallery&&results==null)DrawGalleryExtra();
            if(!IndexPanelOpen&&!automatic)Tip(finalText);
            if(automatic)return;
            if(!SmartActive||error)return;
            if(results==view&&view.IndexRoot==root&&view.Query==query){
                if(remove&&(root==folder.Id||root==""&&smartFolders.Count==0))
                    root=smartFolders.Count==0&&view.BaseScope.Count>0?null:"";
                else if(!remove&&added&&IndexPanelOpen&&smartFolders.Any(f=>f.Id==folder.Id))
                    root=smartFolders.Count==1?folder.Id:"";
                if(root!=null||view.IndexRoot!=null)SelectSmartScope(root);
            }else if(results.IndexRoot!=null&&results.Query=="")BeginContentQuery();
            if(IndexPanelOpen)SmartPathBox.Focus();
        }
    }
}
