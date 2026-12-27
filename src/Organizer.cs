using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Shijing {
    internal sealed partial class Viewer {
        private enum EditorMode { Assign, New, Rename, Delete }
        private EditorMode editorMode;
        private GroupKind editorKind;
        private PhotoGroup editingGroup;
        private string[] editingFiles;
        private readonly string[] editorTabs={"EditAlbum","EditTag","EditFavorite"};
        private readonly Dictionary<string,GroupEdit> groupEdits=new Dictionary<string,GroupEdit>();
        private readonly List<PhotoGroup> draftGroups=new List<PhotoGroup>();
        private Dictionary<string,int> groupHits;
        private bool organizerBusy,editorChanging;
        private int groupLimit;
        private TextBox GroupBox{get{return Get<TextBox>("GroupName");}}
        private bool OrganizerOpen{get{return Get<Grid>("OrganizeShade").Visibility==Visibility.Visible;}}
        private void HookOrganizer(){
            for(int i=0;i<albumTabs.Length;i++){
                var kind=(GroupKind)i;
                On(albumTabs[i],()=>{if(kind!=shelfKind)ShowShelf(false,false,kind);});
            }
            for(int i=0;i<editorTabs.Length;i++){
                var kind=(GroupKind)(i+1);
                On(editorTabs[i],()=>EditorTab(kind));
            }
            On("CancelGroups",CloseOrganizer);On("CloseOrganizer",CloseOrganizer);
            On("ClearGroupName",()=>{GroupBox.Clear();GroupBox.Focus();});
            On("NewGroup",CreateDraft);On("SaveGroups",SaveOrganizer);
            On("GalleryExtra",GalleryExtraClick);
            On("OrganizePicks",()=>Organize(picks.ToArray(),DefaultGroupKind));
            GroupBox.TextChanged+=delegate{
                Show("GroupPlaceholder",GroupBox.Text.Length==0);Show("ClearGroupName",GroupBox.Text.Length>0);
                if(!OrganizerOpen||editorChanging||organizerBusy)return;
                if(editorMode==EditorMode.Assign)DrawChoices(true);
                else{OrganizerMessage("");UpdateSave();}
            };
            Get<Grid>("OrganizeShade").MouseLeftButtonDown+=(s,e)=>{
                if(e.OriginalSource==s){CloseOrganizer();e.Handled=true;}
            };
            win.SizeChanged+=delegate{if(OrganizerOpen)SizeOrganizer();};
        }
        private void SizeOrganizer(){
            int rows=Get<StackPanel>("GroupList").Children.Count;
            Get<Grid>("OrganizeChoices").Height=Math.Max(80,Math.Min(Math.Max(126,Math.Min(230,rows*39)),win.ActualHeight-308));
        }
        private bool EditorKey(KeyEventArgs e){
            if(!OrganizerOpen)return false;
            if(e.Key==Key.Escape){
                if(!e.IsRepeat)CloseOrganizer();e.Handled=true;
            }else if(e.Key==Key.Enter&&(GroupBox.IsKeyboardFocusWithin||Keyboard.Modifiers==ModifierKeys.Control)){
                e.Handled=true;
                if(e.IsRepeat||organizerBusy)return true;
                if(Keyboard.Modifiers==ModifierKeys.Control||editorMode!=EditorMode.Assign||GroupBox.Text.Trim()==""){
                    if(Get<Button>("SaveGroups").IsEnabled)SaveOrganizer();
                }else{
                    var match=NamedGroup();
                    if(match!=null){ToggleGroup(match);GroupBox.Clear();}
                    else CreateDraft();
                }
            }
            return true;
        }
        private bool BeginOrganizer(EditorMode mode){
            if(organizerBusy||batchMarking){Tip("正在保存，请稍候");return false;}
            if(Reading||PathOpen||IndexPanelOpen||pendingRemoval!=null)return false;
            CancelHomeLookup();CloseQuick();ClosePrefs();CloseDetails();CloseNavOverlay();
            EndPan();EndComparePan();FinishMarquee(false);
            ReadCollectionBook();
            if(collections.Unavailable){Tip("无法读取本地分类，请检查程序目录权限");return false;}
            Show("Tip",false);
            editorMode=mode;editingGroup=null;editingFiles=null;
            draftGroups.Clear();groupEdits.Clear();groupHits=null;
            bool assign=mode==EditorMode.Assign,remove=mode==EditorMode.Delete;
            Show("OrganizeTabs",assign);Show("OrganizeInput",!remove);
            Show("NewGroup",assign);Show("OrganizeChoices",assign);
            Get<Button>("SaveGroups").Background=Brush(remove?"#FFC2B7":"#8DE3C5");
            Get<Button>("SaveGroups").Foreground=Brush(remove?"#52251E":"#113B33");
            Get<Button>("SaveGroups").Content=remove?"确认删除":mode==EditorMode.New?"新建":"保存";
            Get<Button>("SaveGroups").ToolTip=assign?"保存所有选项  Ctrl + Enter":null;
            Show("OrganizeShade",true);SizeOrganizer();
            OrganizerMessage("");
            return true;
        }
        private void CloseOrganizer(){
            if(!OrganizerOpen||organizerBusy)return;
            Show("OrganizeShade",false);
            Get<StackPanel>("GroupList").Children.Clear();
            Text("OrganizeTitle","");Text("OrganizeHelp","");
            editingFiles=null;editingGroup=null;groupHits=null;
            draftGroups.Clear();groupEdits.Clear();GroupBox.Clear();
            if(!closed)FocusViewer();
        }
        private void EditGroup(PhotoGroup group,bool delete){
            if(!OnGroupShelf||!BeginOrganizer(delete?EditorMode.Delete:group==null?EditorMode.New:EditorMode.Rename))return;
            editingGroup=group;editorKind=group==null?shelfKind:group.Kind;
            string label=PhotoGroup.LabelOf(editorKind);
            Text("OrganizeTitle",delete?"删除"+label+"？":(group==null?"新建":"重命名")+label);
            Text("OrganizeHelp",delete?"「"+group.DisplayName+"」包含 "+group.Files.Count.ToString("N0")+" 张图片。只删除这个"+ShortGroup(editorKind)+
                "和它的关联，保留原图、爱心及其他分类。":group!=null?"所有已关联的图片都会使用新名称。":GroupGuide(editorKind));
            Text("GroupPlaceholder","输入"+ShortGroup(editorKind)+"名称");
            GroupBox.Text=group==null?"":group.Name;
            Show("GroupPlaceholder",GroupBox.Text.Length==0);Show("ClearGroupName",GroupBox.Text.Length>0);
            UpdateSave();
            if(delete)Get<Button>("CancelGroups").Focus();
            else{GroupBox.Focus();GroupBox.SelectAll();}
        }
        private string[] OrganizerTarget(string file){
            return inGallery&&PickNumber(file)>0?picks.ToArray():new[]{file};
        }
        private GroupKind DefaultGroupKind{get{return allFavorites?GroupKind.Favorite:activeGroup==null?GroupKind.Album:activeGroup.Kind;}}
        private void Organize(string[] files,GroupKind kind=GroupKind.Album,PhotoGroup target=null,bool remove=false){
            if(files==null||files.Length==0||!BeginOrganizer(EditorMode.Assign))return;
            editingFiles=files.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            groupHits=collections.CountLinks(editingFiles);
            Text("OrganizeTitle",editingFiles.Length==1?"整理「"+Path.GetFileName(editingFiles[0])+"」":
                "整理 "+editingFiles.Length.ToString("N0")+" 张图片");
            if(target!=null){
                if(collections.Find(target.Id)==null){CloseOrganizer();Tip("分类已更改，请刷新后重试");return;}
                if(!remove&&Hits(target)==editingFiles.Length){CloseOrganizer();Tip("图片已全部在此"+ShortGroup(kind)+"中");return;}
                editingGroup=target;
                groupEdits[target.Id]=new GroupEdit(target,false,!remove);
            }
            EditorTab(kind);
        }
        private void EditorTab(GroupKind kind){
            if(organizerBusy||editorMode!=EditorMode.Assign)return;
            editorKind=kind;
            for(int n=0;n<editorTabs.Length;n++)Accent(Get<Button>(editorTabs[n]),n+1==(int)kind);
            Text("OrganizeHelp",kind==GroupKind.Favorite?"加入时自动收藏。移出收藏夹后，图片仍在「我的收藏」里。":
                editingFiles.Length>1?"横线表示部分图片已加入。只改动你点选的分类，切换页面会保留选择。":
                kind==GroupKind.Tag?"可勾选多个标签。保存后，在图库搜索标签名即可找到这张图片。":
                "可勾选多个相册，取消勾选即可移出。原图会留在原处。");
            editorChanging=true;GroupBox.Clear();editorChanging=false;
            Text("GroupPlaceholder","搜索或输入新"+ShortGroup(kind)+"名称");
            Show("GroupPlaceholder",true);Show("ClearGroupName",false);
            DrawChoices(true);GroupBox.Focus();
        }
        private void OrganizerMessage(string message,bool error=false){
            var status=Get<TextBlock>("OrganizeStatus");
            status.Text=message;status.ToolTip=message;
            status.Foreground=Brush(error?"#FFB6A4":"#A5DAC8");
        }
        private int Hits(PhotoGroup group){
            int count;return groupHits.TryGetValue(group.Id,out count)?count:0;
        }
        private IEnumerable<PhotoGroup> Choices(){
            return draftGroups.Concat(collections.Groups).Where(g=>g.Kind==editorKind);
        }
        private PhotoGroup NamedGroup(){
            string name=GroupBox.Text.Trim();
            return Choices().FirstOrDefault(g=>String.Equals(g.Name,name,StringComparison.OrdinalIgnoreCase));
        }
        private void ToggleGroup(PhotoGroup group){
            if(organizerBusy)return;
            int count=Hits(group);
            GroupEdit edit;
            if(!groupEdits.TryGetValue(group.Id,out edit)){
                groupEdits[group.Id]=new GroupEdit(group,draftGroups.Contains(group),count<editingFiles.Length);
            }else if(count>0&&count<editingFiles.Length&&edit.Include){
                groupEdits[group.Id]=new GroupEdit(group,false,false);
            }else{
                groupEdits.Remove(group.Id);
                if(edit.Create)draftGroups.Remove(group);
            }
            DrawChoices(false);
        }
        private void CreateDraft(){
            if(organizerBusy||editorMode!=EditorMode.Assign)return;
            if(NamedGroup()!=null){OrganizerMessage("已有同名分类，勾选下方已有项即可。",true);return;}
            try{
                var group=new PhotoGroup(editorKind,GroupBox.Text);
                draftGroups.Insert(0,group);
                groupEdits[group.Id]=new GroupEdit(group,true,true);
                GroupBox.Clear();GroupBox.Focus();
            }catch(IOException ex){OrganizerMessage(ex.Message,true);}
        }
        private void UpdateSave(){
            bool enable=editorMode==EditorMode.Delete||(editorMode==EditorMode.Assign?groupEdits.Count!=0:
                !String.IsNullOrWhiteSpace(GroupBox.Text)&&(editingGroup==null||editingGroup.Name!=GroupBox.Text.Trim()));
            Get<Button>("SaveGroups").IsEnabled=enable&&!organizerBusy;
        }
        private void DrawChoices(bool reset){
            var scroll=Get<ScrollViewer>("GroupListScroll");
            var panel=Get<StackPanel>("GroupList");
            if(reset){scroll.ScrollToTop();groupLimit=60;}
            panel.Children.Clear();
            string query=GroupBox.Text.Trim();
            var preferred=editingGroup??activeGroup;
            var list=Choices().Where(g=>query==""||g.DisplayName.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)
                .OrderByDescending(g=>draftGroups.Contains(g)).ThenByDescending(g=>preferred!=null&&preferred.Id==g.Id)
                .ThenByDescending(g=>Hits(g)>0).Take(groupLimit+1).ToList();
            Show("NoGroups",list.Count==0);
            Text("NoGroups",query!=""?"没有匹配项，点「＋ 新建」即可加入。":"还没有"+PhotoGroup.LabelOf(editorKind)+"，在上方输入名称即可新建。");
            Get<Button>("NewGroup").IsEnabled=query.Length>0&&NamedGroup()==null;
            foreach(var group in list.Take(groupLimit)){
                int n=Hits(group);
                GroupEdit edit;
                bool changed=groupEdits.TryGetValue(group.Id,out edit);
                bool all=changed?edit.Include:n==editingFiles.Length;
                bool some=!changed&&n>0&&n<editingFiles.Length;
                var row=new DockPanel();
                var indicator=new Border{Height=17,Width=17,CornerRadius=new CornerRadius(4),Margin=new Thickness(1,0,11,0),
                    BorderThickness=new Thickness(1),BorderBrush=Brush(all||some?"#91D4BB":"#708186"),
                    Background=Brush(all?"#88DCBE":"#151B1E")};
                if(all||some)indicator.Child=Glyph(all?"M2 9L7 14 17 3":"M2 8H16",all?"#103D30":"#92DBC2",11);
                row.Children.Add(indicator);
                string detail=changed?edit.Create?"新建并加入":all?"加入":"移出":some?n+" / "+editingFiles.Length+" 张已加入":
                    all?"已加入":group.Files.Count.ToString("N0")+" 张";
                var hint=new TextBlock{Text=detail,FontSize=12,Margin=new Thickness(9,0,2,0),VerticalAlignment=VerticalAlignment.Center,
                    Foreground=Brush(changed?all?"#9BE4CC":"#FFB7A6":"#A0B1BA")};
                DockPanel.SetDock(hint,Dock.Right);row.Children.Add(hint);
                row.Children.Add(new TextBlock{Text=group.DisplayName,TextTrimming=TextTrimming.CharacterEllipsis,
                    Foreground=Brush(all?"#C1F7E4":"#E1E8ED"),VerticalAlignment=VerticalAlignment.Center});
                var choice=new Button{Content=row,Tag=group,Height=37,Padding=new Thickness(9,0,10,0),Margin=new Thickness(0,1,3,1),
                    Focusable=true,ToolTip=group.DisplayName+" · "+detail,HorizontalContentAlignment=HorizontalAlignment.Stretch,
                    Background=Brush(all?"#283F39":"#262D31")};
                Identify(choice,"GroupChoice"+panel.Children.Count,group.DisplayName+" "+detail);
                choice.Click+=delegate{
                    bool focused=choice.IsKeyboardFocusWithin;int i=panel.Children.IndexOf(choice);
                    ToggleGroup(group);
                    if(focused&&i>=0&&panel.Children.Count>0)panel.Children[Math.Min(i,panel.Children.Count-1)].Focus();
                };
                panel.Children.Add(choice);
            }
            if(list.Count>groupLimit){
                var more=new Button{Content="显示更多",Focusable=true};
                more.Click+=delegate{groupLimit+=60;DrawChoices(false);};panel.Children.Add(more);
            }
            bool unlink=groupEdits.Count==1&&!groupEdits.Values.First().Include;
            Get<Button>("SaveGroups").Content=unlink?"确认移出":"保存";
            OrganizerMessage(unlink?"只移出此分类，原图和爱心保留":groupEdits.Count==0?"勾选分类后保存":"已更改 "+groupEdits.Count+" 项，保存后生效");
            SizeOrganizer();
            UpdateSave();
        }
        private async void SaveOrganizer(){
            if(!OrganizerOpen||organizerBusy||!Get<Button>("SaveGroups").IsEnabled)return;
            organizerBusy=true;Get<Border>("OrganizePanel").IsEnabled=false;
            OrganizerMessage("正在保存…");
            PhotoGroup edited=editingGroup;
            string message;
            try{
                if(editorMode==EditorMode.Assign){
                    var changes=groupEdits.Values.ToArray();
                    await marks.ApplyGroups(editingFiles,changes);
                    var entry=changes.FirstOrDefault(e=>e.Group.Kind==shelfKind);
                    edited=entry==null?null:entry.Group;
                    message=changes.Length==1&&!changes[0].Include?"已从「"+changes[0].Group.DisplayName+"」移出图片，原图保留":
                        "已整理 "+editingFiles.Length.ToString("N0")+" 张图片，共更改 "+changes.Length+" 项分类";
                }else{
                    bool create=editorMode==EditorMode.New,delete=editorMode==EditorMode.Delete;
                    string name=delete?null:GroupBox.Text.Trim();
                    if(create)edited=new PhotoGroup(editorKind,name);
                    await Task.Run(()=>marks.ManageGroup(edited,create,name));
                    message=delete?"已删除"+edited.Label+"「"+edited.Name+"」，保留原图":create?"已新建「"+name+"」":"已重命名为「"+name+"」";
                }
            }catch(Exception ex){
                OrganizerMessage(ex is IOException?ex.Message:"无法保存，请检查程序目录权限。",true);return;
            }finally{
                organizerBusy=false;
                if(!closed)Get<Border>("OrganizePanel").IsEnabled=true;
            }
            if(closed)return;
            CloseOrganizer();RefreshGroupsAfterEdit(message,edited);
        }
    }
}
