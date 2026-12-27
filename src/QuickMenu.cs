using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using IconPath=System.Windows.Shapes.Path;

namespace Shijing {
    internal sealed partial class Viewer {
        private PhotoMarks marks;
        private string menuTarget;
        private bool quickOpen;
        private readonly List<Button> quickButtons=new List<Button>();
        private StackPanel QuickItems{get{return Get<StackPanel>("QuickItems");}}
        private string TargetFile{get{return inGallery?galleryCursor:(pending==null?current:null);}}
        private static readonly string HeartShape="M11 19 C8 16 2 12 2 7.6 C2 2.7 8 1.5 11 6 C14 1.5 20 2.7 20 7.6 C20 12 14 16 11 19Z";
        private static IconPath Glyph(string path,string color,double size){
            return new IconPath{Width=size,Height=size,Stretch=Stretch.Uniform,Data=Geometry.Parse(path),
                Stroke=Brush(color),StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,
                StrokeEndLineCap=PenLineCap.Round,StrokeThickness=1.45,VerticalAlignment=VerticalAlignment.Center};
        }
        private void HookQuick(){
#if SELFTEST
            marks=new PhotoMarks(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"test-"+Guid.NewGuid().ToString("N")+".sqlite3"));
#else
            marks=new PhotoMarks(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Shijing.library.sqlite3"));
#endif
            On("MarkButton",()=>ChangeMark(TargetFile,MarkField.Favorite,0));
            On("QuickButton",()=>ShowContext(TargetFile,Get<Button>("QuickButton").TranslatePoint(new Point(0,0),Get<Grid>("Root"))));
            Get<Canvas>("QuickLayer").PreviewMouseDown+=(s,e)=>{
                if(e.OriginalSource==s){CloseQuick();e.Handled=true;}
            };
            win.PreviewMouseUp+=(s,e)=>{
                if(e.ChangedButton!=MouseButton.Right||IndexPanelOpen||PathOpen||Inspecting||quickOpen||OrganizerOpen||PeekOpen)return;
                if(Reading){
                    if(Hit(ReaderViewport,e.OriginalSource as Visual)){
                        int at=readerLayout.Hit(e.GetPosition(ReaderViewport));
                        ShowReaderContext(at<0?readerPage:at,e.GetPosition(Get<Grid>("Root")));
                        e.Handled=true;
                    }
                    return;
                }
                string file=HitFile(e.OriginalSource as Visual);
                if(file==null)return;
                ShowContext(file,e.GetPosition(Get<Grid>("Root")));
                e.Handled=true;
            };
            win.Activated+=delegate {
                if(closed||marks==null||Reading||OrganizerOpen)return;
                marks.Reload();RefreshMarkUI();
                if(inGallery){
                    var previous=collections;
                    ReadCollectionBook();RefreshActiveGroup();
                    if(previous!=collections)CancelCards();
                    RefreshGallery(false);
                }
            };
            Show("WelcomeFavorites",marks.HasFavorites);
        }
        private static bool Hit(Visual parent,Visual hit){return hit!=null&&(parent==hit||parent.IsAncestorOf(hit));}
        private string HitFile(Visual hit){
            if(hit==null)return null;
            if(inGallery){
                var tile=galleryCards.Values.FirstOrDefault(item=>Hit(item.Root,hit));
                if(tile==null)return null;
                FocusGalleryFile(tile.File,false);
                return tile.File;
            }
            foreach(Button item in strip.Children)
                if(Hit(item,hit))return (string)item.Tag;
            if(Comparing){
                Pane target=panes.Find(p=>Hit(p.Cell,hit));
                if(target!=null){ActivatePane(target);return target.File;}
                return null;
            }
            if(pending==null&&(Hit(Get<Canvas>("Surface"),hit)||Hit(Get<StackPanel>("Failure"),hit)))return current;
            return null;
        }
        private void RefreshMarkUI(){
            PhotoMark mark=marks.Get(current);
            var heart=Get<IconPath>("MarkHeart");
            heart.Stroke=Brush(mark.Favorite?"#FF8D9A":"#CBD0D7");
            heart.Fill=mark.Favorite?heart.Stroke:Brush("Transparent");
            var button=Get<Button>("MarkButton");
            AutomationProperties.SetName(button,mark.Favorite?"取消收藏":"加入收藏");
            button.ToolTip=mark.Favorite?"取消收藏  H":"收藏  H";
            button.IsEnabled=current!=null&&pending==null;
            Get<Button>("QuickButton").IsEnabled=button.IsEnabled;
            if(current!=null&&pending==null&&index>=0)UpdateCount();
            if(Comparing){
                foreach(var p in panes){
                    p.Label.Text=Path.GetFileName(p.File)+MarkText(marks.Get(p.File),true);
                }
            }
        }
        private static string MarkText(PhotoMark mark,bool includeHeart){
            return (includeHeart&&mark.Favorite?"  ♥":"")+
                (mark.Stars>0?"  "+mark.Stars+"★":"")+(mark.Flag==1?"  保留":mark.Flag==-1?"  淘汰":"");
        }
        private void ChangeMark(string file,MarkField field,int value){
            if(String.IsNullOrEmpty(file))return;
            if(batchMarking){Tip("正在保存批量标记，请稍候");return;}
            bool saved=marks.Change(file,field,value);
            var state=marks.Get(file);
            if(saved&&field==MarkField.Favorite&&!state.Favorite)FavoriteLinksChanged();
            string status;
            if(field==MarkField.Favorite)status=state.Favorite?"已加入收藏":"已取消收藏";
            else if(field==MarkField.Stars)status=state.Stars==0?"已清除评分":"已评 "+state.Stars+" 星";
            else status=state.Flag==1?"已标为保留":state.Flag==-1?"已标为淘汰，原图保留":"已取消筛片标记";
            RefreshMarkUI();
            Show("WelcomeFavorites",marks.HasFavorites);
            if(SmartActive&&results.FavoriteOnly&&field==MarkField.Favorite&&results.Data!=null)ShowMatches();
            else if(inGallery)RefreshGallery(false);
            Tip(status+(saved?"":" · 此目录无法保存，仅本次有效"));
        }

        private static void Identify(Button button,string id,string title){
            AutomationProperties.SetName(button,title);
            AutomationProperties.SetAutomationId(button,id);
        }
        private Button QuickButton(string id,object content,string title,Action click){
            var b=new Button{Focusable=true,Content=content,Height=32,
                HorizontalAlignment=HorizontalAlignment.Stretch,Margin=new Thickness(1),Padding=new Thickness(2,0,2,0)};
            Identify(b,id,title);
            b.Click+=delegate{CloseQuick();click();};
            quickButtons.Add(b);
            return b;
        }
        private Button MenuAction(string id,string icon,string label,string shortcut,Action run){
            var row=new Grid{Width=218};
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(29)});
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            var symbol=Glyph(icon,"#BECBD1",16);
            symbol.HorizontalAlignment=HorizontalAlignment.Left;
            row.Children.Add(symbol);
            var title=new TextBlock{Text=label,VerticalAlignment=VerticalAlignment.Center,Foreground=Brush("#EFF3F5"),FontSize=13,
                TextTrimming=TextTrimming.CharacterEllipsis};
            Grid.SetColumn(title,1);row.Children.Add(title);
            var hint=new TextBlock{Text=shortcut,VerticalAlignment=VerticalAlignment.Center,Foreground=Brush("#A0AAB4"),FontSize=11};
            Grid.SetColumn(hint,2);row.Children.Add(hint);
            var button=QuickButton(id,row,label,run);
            QuickItems.Children.Add(button);
            return button;
        }
        private void Divider(){
            QuickItems.Children.Add(new Border{Height=1,Background=Brush("#40464C"),Margin=new Thickness(10,5,10,5)});
        }
        private StackPanel QuickGroup(string label){
            var group=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(9,1,0,1)};
            group.Children.Add(new TextBlock{Text=label,Width=46,Foreground=Brush("#ADB8C1"),
                VerticalAlignment=VerticalAlignment.Center,FontSize=12});
            QuickItems.Children.Add(group);
            return group;
        }
        private Button GroupAction(StackPanel group,string id,string label,string tip,int width,bool on,Action click){
            var b=QuickButton(id,label,tip,click);
            b.Width=width;b.MinWidth=width;b.Height=28;b.ToolTip=tip;
            Accent(b,on);
            group.Children.Add(b);return b;
        }
        private void CloseQuick(){
            if(!quickOpen)return;
            quickOpen=false;menuTarget=null;readerMenuPage=-1;
            Show("QuickLayer",false);
            quickButtons.Clear();QuickItems.Children.Clear();
            // Deactivation also dismisses this menu. Never take focus back
            // from another window and trigger an extra shelf reload.
            if(win.IsActive)FocusViewer();
        }
        private void PlaceQuick(Point point,int width){
            var root=Get<Grid>("Root");
            var box=Get<Border>("QuickBox");
            HideLens();Show("QuickLayer",true);quickOpen=true;
            box.Width=width;box.MaxHeight=Math.Max(80,root.ActualHeight-16);
            Get<ScrollViewer>("QuickScroll").ScrollToTop();
            box.Measure(new Size(width,box.MaxHeight));
            double h=box.DesiredSize.Height;
            double left=point.X+width+5>root.ActualWidth?point.X-width-2:point.X+2;
            double top=point.Y+h+6>root.ActualHeight?Math.Max(7,point.Y-h-2):point.Y+2;
            Canvas.SetLeft(box,Math.Max(7,Math.Min(root.ActualWidth-width-7,left)));
            Canvas.SetTop(box,Math.Max(7,Math.Min(root.ActualHeight-h-7,top)));
        }
        private void ShowContext(string file,Point position){
            if(String.IsNullOrEmpty(file)||PathOpen||Inspecting)return;
            CloseQuick();ClosePrefs();EndPan();EndComparePan();
            menuTarget=file;
            bool displayed=!inGallery&&file==current&&pending==null;
            bool readable=displayed?(Comparing?activePane.Preview!=null:picture!=null):File.Exists(file);
            var mark=marks.Get(file);
            var heading=new DockPanel{Margin=new Thickness(9,1,5,2)};
            var heart=QuickButton("MenuHeart",mark.Favorite?"♥ 已收藏":"♡ 收藏",mark.Favorite?"取消收藏":"加入收藏",
                ()=>ChangeMark(file,MarkField.Favorite,0));
            heart.Foreground=Brush(mark.Favorite?"#FFA3AF":"#A0E2CE");
            heart.ToolTip=mark.Favorite?"取消收藏  H":"加入收藏  H";
            heart.Width=70;heart.FontSize=12;
            DockPanel.SetDock(heart,Dock.Right);heading.Children.Add(heart);
            var read=QuickButton("MenuRead","阅读","从此页阅读",()=>StartReadingAt(file));
            read.Width=45;read.FontSize=12;read.ToolTip="从此页阅读  B";
            DockPanel.SetDock(read,Dock.Right);heading.Children.Add(read);
            heading.Children.Add(new TextBlock{Text=Path.GetFileName(file),ToolTip=file,TextTrimming=TextTrimming.CharacterEllipsis,
                VerticalAlignment=VerticalAlignment.Center,Foreground=Brush("#E7EBEE"),FontWeight=FontWeights.SemiBold,FontSize=13});
            QuickItems.Children.Add(heading);
            Divider();
            var organizeTarget=OrganizerTarget(file);
            MenuAction("MenuOrganize",TagShape,organizeTarget.Length>1?"整理所选 "+organizeTarget.Length+" 张":"整理相册与标签","Ctrl + T",
                ()=>Organize(organizeTarget,DefaultGroupKind)).ToolTip="整理到自定义相册、标签或收藏夹";
            if(activeGroup!=null&&!allFavorites&&results==null&&activeGroup.Files.Contains(file)){
                var target=activeGroup;
                MenuAction("LeaveGroup","M4 11H18",target.Kind==GroupKind.Tag?"移除此标签":"移出此"+ShortGroup(target.Kind),
                    organizeTarget.Length+" 张",()=>Organize(organizeTarget,target.Kind,target,true));
            }
            MenuAction("CopyImage","M2 3H20V19H2Z M2 16L8 10L13 15L16 12L20 16 M14 7 A1.4 1.4 0 1 0 17 7 A1.4 1.4 0 1 0 14 7",
                "复制图片","Ctrl + C",()=>CopyItem(file,CopyChoice.Image)).IsEnabled=readable;
            MenuAction("CopyFile","M8 7H20V21H8Z M4 16H2V2H14V4",
                "复制文件","Ctrl + Alt + C",()=>CopyItem(file,CopyChoice.File));
            MenuAction("CopyPath","M12 6L14 4A4.2 4.2 0 0 1 20 10L16 14A4 4 0 0 1 10 14 M12 17L10 19A4.2 4.2 0 0 1 4 13L8 9A4 4 0 0 1 14 9",
                "复制路径","Ctrl + Shift + P",()=>CopyItem(file,CopyChoice.Path));
            MenuAction("CopyName","M3 6V3H19V6 M11 3V19 M7 19H15",
                "复制文件名","",()=>CopyItem(file,CopyChoice.Name));
            MenuAction("CopyWords","M3 7V3H19V7 M11 3V15 M7 15H15 M3 18V20H19V18",
                "复制图中文字",OcrPack.Label(CopyMode),()=>CopyWords(file)).IsEnabled=readable;
            var recognize=MenuAction("ReadWords","M2 8V2H8 M14 2H20V8 M20 14V20H14 M8 20H2V14 M7 8H15 M7 12H15 M7 16H11",
                "增强文字识别","Ctrl + Shift + R",()=>OpenWords(file));
            recognize.IsEnabled=readable;
            recognize.ToolTip="对照原图，切换系统快速、轻量增强和高精度，可校对后复制";
            Divider();
            if(displayed){
                var display=QuickGroup("显示");
                GroupAction(display,"MenuFit","适应","适应窗口  0",41,false,FitImage).IsEnabled=readable;
                GroupAction(display,"MenuOriginal","1:1","原始大小  1",38,false,OriginalSize).IsEnabled=readable;
                GroupAction(display,"MenuRotate","旋转","顺时针旋转  R",42,false,Rotate).IsEnabled=readable;
                GroupAction(display,"MenuFull",fullscreen?"退出":"全屏","切换全屏  F11",44,fullscreen,ToggleFull);
                var tools=QuickGroup("工具");
                GroupAction(tools,"MenuLens","放大镜","放大镜  M",58,lensOn,ToggleLens).IsEnabled=readable;
                GroupAction(tools,"MenuMat","底色","透明区域 · "+MatNames[options.Alpha]+"  A",44,options.Alpha!=0,()=>SetMat((options.Alpha+1)%4));
                GroupAction(tools,"MenuTop","置顶","窗口置顶  Ctrl + Shift + T",44,win.Topmost,ToggleTopmost);
            } else {
                if(inGallery)MenuAction("MenuPeek","M1 11Q11 -3 21 11Q11 25 1 11Z M14 11A3 3 0 1 1 8 11A3 3 0 1 1 14 11",
                    "快速预览","Q",()=>OpenPeek(file,false)).IsEnabled=readable;
                MenuAction("MenuView","M3 8V3H8 M14 3H19V8 M3 14V19H8 M14 19H19V14 M7 7H15V15H7Z",
                    "查看大图","",()=>ViewFile(file));
            }
            if(contentSearch.Pack.Available)
                MenuAction("FindExample","M1 7V2H6 M15 2H20V7 M1 14V19H6 M15 19H20V14 M4 14L9 9 12 12 15 9 18 13 M14 6H14.5",
                    "以图搜图","同类内容",()=>UseExample(file)).IsEnabled=readable;
            MenuAction("FindSimilar","M8 19H2V3H19V8 M2 15L7 10 11 14 M13 7h.1 M18 18L22 22 M19.5 15A4.5 4.5 0 1 1 10.5 15A4.5 4.5 0 1 1 19.5 15",
                "找相似图片","S",()=>StartVisualSearch(file)).IsEnabled=readable;
            MenuAction("ImageInfo","M11 2A9 9 0 1 1 10.99 2 M11 10V15 M11 7V7.2",
                "图片信息","I",()=>OpenDetails(file));
            MenuAction("ShowFolder","M2 6V4H9L12 7H20V18H2Z M2 9H20",
                "在文件夹中显示","Ctrl + E",()=>RevealFile(file));
            Divider();
            var flags=QuickGroup("筛片");
            GroupAction(flags,"Keep","保留","保留  P",53,mark.Flag==1,()=>ChangeMark(file,MarkField.Flag,1));
            GroupAction(flags,"Neutral","待选","清除标记  U",53,mark.Flag==0,()=>ChangeMark(file,MarkField.Flag,0));
            GroupAction(flags,"Reject","淘汰","标为淘汰，不删除照片  X",53,mark.Flag<0,()=>ChangeMark(file,MarkField.Flag,-1));
            var stars=QuickGroup("评分");
            for(int i=1;i<=5;i++){
                int rating=i;
                var star=GroupAction(stars,"Rate"+i,mark.Stars>=i?"★":"☆",
                    mark.Stars==i?"清除评分":i+" 星  Shift + "+i,31,false,
                    ()=>ChangeMark(file,MarkField.Stars,mark.Stars==rating?0:rating));
                star.FontSize=18;
                star.Foreground=Brush(i<=mark.Stars?"#FFCD72":"#AEB7C2");
            }
            PlaceQuick(position,272);
        }

        private bool ActionKey(KeyEventArgs e){
            if(infoFile!=null){
                if(e.Key==Key.Escape||e.Key==Key.I){
                    CloseDetails();e.Handled=true;
                }
                return true;
            }
            if(quickOpen){
                if(e.Key==Key.Escape){CloseQuick();e.Handled=true;return true;}
                if(e.Key==Key.Up||e.Key==Key.Down||e.Key==Key.Left||e.Key==Key.Right||e.Key==Key.Tab){
                    int dir=e.Key==Key.Up||e.Key==Key.Left||(e.Key==Key.Tab&&(Keyboard.Modifiers&ModifierKeys.Shift)!=0)?-1:1;
                    var enabled=quickButtons.Where(b=>b.IsEnabled).ToList();
                    int at=enabled.FindIndex(b=>b.IsKeyboardFocused);
                    if(at<0)at=dir==1?-1:0;
                    if(enabled.Count>0){
                        var b=enabled[(at+dir+enabled.Count)%enabled.Count];
                        b.Focus();b.BringIntoView();
                    }
                    e.Handled=true;return true;
                }
                if(e.Key==Key.Space||e.Key==Key.Enter){
                    Button focus=quickButtons.FirstOrDefault(b=>b.IsKeyboardFocused);
                    if(focus!=null)focus.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    e.Handled=true;return true;
                }
            }
            if(inGallery&&(SearchBox.IsKeyboardFocusWithin||QueryBox.IsKeyboardFocusWithin)&&!quickOpen)return false;
            if(prefs.IsVisible)return false;
            Key key=e.Key==Key.System?e.SystemKey:e.Key;
            ModifierKeys mod=Keyboard.Modifiers;
            string file=quickOpen?menuTarget:TargetFile;
            if(file==null)return quickOpen;
            Action action=null;
            if(mod==ModifierKeys.Control&&key==Key.C){
                if(inGallery&&!quickOpen&&picks.Count>0)action=CopyPickedFiles;
                else action=()=>CopyItem(file,CopyChoice.Image);
            } else if(mod==(ModifierKeys.Control|ModifierKeys.Alt)&&key==Key.C)action=()=>CopyItem(file,CopyChoice.File);
            else if(mod==(ModifierKeys.Control|ModifierKeys.Shift)&&key==Key.P)action=()=>CopyItem(file,CopyChoice.Path);
            else if(mod==(ModifierKeys.Control|ModifierKeys.Shift)&&key==Key.R)action=()=>OpenWords(file);
            else if(mod==ModifierKeys.Control&&key==Key.E)action=()=>RevealFile(file);
            else if(mod==ModifierKeys.Control&&key==Key.T)action=()=>Organize(inGallery&&picks.Count!=0?picks.ToArray():new[]{file},DefaultGroupKind);
            else if(mod==ModifierKeys.None&&key==Key.S)action=()=>StartVisualSearch(file);
            else if(mod==ModifierKeys.None&&key==Key.I)action=()=>OpenDetails(file);
            else if(mod==ModifierKeys.None&&key==Key.H)action=()=>ChangeMark(file,MarkField.Favorite,0);
            else if(mod==ModifierKeys.None&&(key==Key.P||key==Key.X||key==Key.U))
                action=()=>ChangeMark(file,MarkField.Flag,key==Key.P?1:key==Key.X?-1:0);
            else if(mod==ModifierKeys.Shift&&key>=Key.D0&&key<=Key.D5)
                action=()=>ChangeMark(file,MarkField.Stars,key-Key.D0);
            else if(key==Key.Apps||(key==Key.F10&&mod==ModifierKeys.Shift))
                action=()=>ShowContext(file,new Point(win.ActualWidth/2-120,Math.Max(8,win.ActualHeight/2-205)));
            if(action==null)return quickOpen;
            if(!e.IsRepeat){CloseQuick();action();}
            e.Handled=true;return true;
        }
    }
}
