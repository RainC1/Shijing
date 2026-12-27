using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Shijing {
    internal sealed partial class Viewer {
        private readonly Dictionary<string,int> pickNumbers=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        private bool pickMode,batchMarking,marquee;
        private string selectionAnchor;
        private Point? pressPoint;
        private List<string> savedPicks;
        private readonly DispatcherTimer dragTimer=Timer(35);
        private int PickLimit{get{return results!=null&&results.CompareReference!=null?MaxPanes-1:MaxPanes;}}
        private string ComparisonLimitNote{get{return PickLimit==MaxPanes?"一次最多对比 9 张，复制和标记不限张数":"参考图占一格，最多再对比 8 张";}}
        private void HookSelection(){
            On("PickMode",()=>{pickMode=!pickMode;UpdateGalleryStatus();FocusViewer();});
            On("PickAll",PickEveryPhoto);
            On("BatchPicks",ShowBatchMenu);
            Scroller.PreviewMouseLeftButtonDown+=(s,e)=>{
                var target=e.OriginalSource as DependencyObject;
                pressPoint=null;
                if(!inGallery||!Hit(CardsCanvas,target as Visual))return;
                for(var child=target;child!=null&&child!=CardsCanvas;child=VisualTreeHelper.GetParent(child)){
                    var button=child as Button;
                    if(button!=null&&AutomationProperties.GetAutomationId(button)!="GalleryImage")return;
                }
                pressPoint=e.GetPosition(CardsCanvas);
            };
            // Capture only after crossing the normal Windows drag threshold.
            // A click, the heart button and the scrollbar keep their own input.
            Scroller.PreviewMouseMove+=(s,e)=>{
                if(!pressPoint.HasValue||!inGallery)return;
                if(e.LeftButton!=MouseButtonState.Pressed){FinishMarquee(false);return;}
                Point p=e.GetPosition(CardsCanvas);
                if(!marquee){
                    Vector d=p-pressPoint.Value;
                    if(Math.Abs(d.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(d.Y)<SystemParameters.MinimumVerticalDragDistance)return;
                    if(!Scroller.CaptureMouse()){pressPoint=null;return;}
                    BeginMarquee(pressPoint.Value,(Keyboard.Modifiers&ModifierKeys.Control)!=0);
                    dragTimer.Start();
                }
                SweepTo(p);e.Handled=true;
            };
            Scroller.PreviewMouseLeftButtonUp+=(s,e)=>{
                if(marquee){SweepTo(e.GetPosition(CardsCanvas));e.Handled=true;}
                FinishMarquee(false);
            };
            Scroller.LostMouseCapture+=delegate{if(marquee&&!Scroller.IsMouseCaptured)FinishMarquee(false);};
            win.Deactivated+=delegate{FinishMarquee(false);};
            dragTimer.Tick+=delegate{
                if(!marquee||Mouse.LeftButton!=MouseButtonState.Pressed){FinishMarquee(false);return;}
                double y=Mouse.GetPosition(Scroller).Y;
                int delta=y<22?-28:y>Scroller.ViewportHeight-22?28:0;
                if(delta==0)return;
                Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset+delta);
                SweepTo(Mouse.GetPosition(CardsCanvas));
            };
        }
        private void BeginMarquee(Point start,bool add){
            pressPoint=start;marquee=true;
            savedPicks=picks.ToList();dragAdd=add;
            Show("SelectionRect",true);
        }
        private bool dragAdd;
        private void SweepTo(Point point){
            if(!marquee||!pressPoint.HasValue||galleryLayout.Slots.Count!=galleryFiles.Count)return;
            Rect rect=new Rect(pressPoint.Value,point);
            var box=Get<Border>("SelectionRect");
            Canvas.SetTop(box,rect.Top-Scroller.VerticalOffset);Canvas.SetLeft(box,rect.Left);
            box.Width=rect.Width;box.Height=rect.Height;
            var chosen=dragAdd?savedPicks.ToList():new List<string>();
            var seen=new HashSet<string>(chosen,StringComparer.OrdinalIgnoreCase);
            for(int i=galleryLayout.FirstVisible(rect.Top);i<galleryFiles.Count;i++){
                Rect bounds=galleryLayout.Slots[i];
                if(bounds.Top>rect.Bottom)break;
                if(bounds.IntersectsWith(rect)&&seen.Add(galleryFiles[i]))chosen.Add(galleryFiles[i]);
            }
            if(picks.SequenceEqual(chosen))return;
            picks.Clear();picks.AddRange(chosen);IndexPicks();UpdateGalleryStatus();
        }
        private void FinishMarquee(bool cancel){
            pressPoint=null;dragTimer.Stop();
            if(!marquee)return;
            marquee=false;Show("SelectionRect",false);
            if(Scroller.IsMouseCaptured)Scroller.ReleaseMouseCapture();
            if(cancel){picks.Clear();picks.AddRange(savedPicks);IndexPicks();UpdateGalleryStatus();}
            else selectionAnchor=picks.LastOrDefault();
            savedPicks=null;
        }
        private int PickNumber(string file){
            int n;return pickNumbers.TryGetValue(file,out n)?n:0;
        }
        private void IndexPicks(){
            pickNumbers.Clear();
            for(int i=0;i<picks.Count;i++)pickNumbers[picks[i]]=i+1;
        }
        private void ResetSelection(){
            FinishMarquee(false);pickMode=false;selectionAnchor=null;
            picks.Clear();pickNumbers.Clear();
        }
        private void ClearPicked(){
            picks.Clear();pickNumbers.Clear();selectionAnchor=null;
            UpdateGalleryStatus();FocusViewer();
        }
        private void PickEveryPhoto(){
            if(!inGallery||galleryFiles.Count==0)return;
            picks.Clear();picks.AddRange(galleryFiles);selectionAnchor=galleryCursor;
            IndexPicks();UpdateGalleryStatus();FocusViewer();
        }
        private void RangePick(string file,bool add){
            int anchor=galleryFiles.IndexOf(selectionAnchor),end=galleryFiles.IndexOf(file);
            if(end<0)return;
            if(anchor<0){
                anchor=Math.Max(0,galleryFiles.IndexOf(galleryCursor));
                selectionAnchor=galleryFiles[anchor];
            }
            if(!add){picks.Clear();pickNumbers.Clear();}
            for(int i=Math.Min(anchor,end);i<=Math.Max(anchor,end);i++){
                string path=galleryFiles[i];
                if(!pickNumbers.ContainsKey(path)){picks.Add(path);pickNumbers[path]=picks.Count;}
            }
            UpdateGalleryStatus();
        }
        private void ClickPhoto(string file,bool check,ModifierKeys modifiers){
            if(!inGallery||!galleryFiles.Contains(file))return;
            bool ctrl=(modifiers&ModifierKeys.Control)!=0,range=(modifiers&ModifierKeys.Shift)!=0;
            if(range)RangePick(file,ctrl);
            FocusGalleryFile(file,false);
            if(range)return;
            if(check||ctrl||pickMode)PickFile(file);else ViewFile(file);
        }
        private void SizeSelectionTools(){
            bool small=LibraryWidth<805,selected=picks.Count>0;
            Show("PickMode",!small||!selected||pickMode);
            Show("PickAll",pickMode||selected);
            Show("SmallerCards",!small||!selected);
            Show("BiggerCards",!small||!selected);
            Show("GalleryPeek",!selected||LibraryWidth>=965);
            Get<Button>("GalleryPeek").IsEnabled=galleryFiles.Count>0;
            Get<Button>("CopyPicks").Content=small?"复制":"复制文件";
            Get<Button>("ClearPicks").Content=small?"清空":"清空选择";
            Get<Button>("ComparePicks").Padding=new Thickness(small?7:14,0,small?7:14,0);
            Get<TextBlock>("GalleryCount").MaxWidth=small&&selected?91:139;
        }
        private void UpdateSelectionTools(){
            bool chosen=picks.Count>0;
            var mode=Get<Button>("PickMode");
            mode.Content=pickMode?"完成":"多选";mode.IsEnabled=galleryFiles.Count>0||pickMode;
            Accent(mode,pickMode);
            Show("BatchPicks",chosen);
            Show("OrganizePicks",chosen);
            Get<Button>("OrganizePicks").IsEnabled=!batchMarking;
            Get<Button>("BatchPicks").IsEnabled=!batchMarking;
            Get<Button>("PickAll").IsEnabled=picks.Count!=galleryFiles.Count;
            var compare=Get<Button>("ComparePicks");
            compare.ToolTip=picks.Count>PickLimit?ComparisonLimitNote:"对比所选图片  C";
            if(picks.Count>PickLimit){
                Text("GalleryGuide",ComparisonLimitNote);
                compare.IsEnabled=false;compare.Content="对比 ≤ "+PickLimit;
                Get<Button>("Compare").IsEnabled=false;
            }
            var count=Get<TextBlock>("GalleryCount");
            if(chosen){
                if(!count.Text.StartsWith("已选 ",StringComparison.Ordinal))count.Tag=count.Text;
                count.Text="已选 "+picks.Count.ToString("N0")+" 张";
                count.ToolTip=count.Text+" / "+galleryFiles.Count.ToString("N0")+" 张";
                count.Foreground=Brush("#9DEBCD");
            }else{
                if(count.Tag!=null&&count.Text.StartsWith("已选 ",StringComparison.Ordinal))count.Text=(string)count.Tag;
                count.Tag=null;count.ToolTip=null;count.Foreground=Brush("#E1E8ED");
            }
            SizeSelectionTools();
        }
        private void ShowBatchMenu(){
            if(picks.Count==0||batchMarking)return;
            CloseQuick();
            MenuAction("BatchHeart",HeartShape,"加入收藏",picks.Count+" 张",()=>ApplyBatch(MarkField.Favorite,1));
            MenuAction("BatchRemoveHeart",HeartShape,"取消收藏","",()=>ApplyBatch(MarkField.Favorite,0));
            Divider();
            var flags=QuickGroup("筛片");
            GroupAction(flags,"BatchKeep","保留","标记为保留",54,false,()=>ApplyBatch(MarkField.Flag,1));
            GroupAction(flags,"BatchNeutral","待选","清除筛片标记",54,false,()=>ApplyBatch(MarkField.Flag,0));
            GroupAction(flags,"BatchReject","淘汰","标记为淘汰，保留图片",54,false,()=>ApplyBatch(MarkField.Flag,-1));
            var stars=QuickGroup("评分");
            for(int i=0;i<=5;i++){
                int value=i;
                GroupAction(stars,"BatchStar"+i,i==0?"×":i.ToString(),i==0?"清除评分":i+" 星",29,false,()=>ApplyBatch(MarkField.Stars,value));
            }
            var target=Get<Button>("BatchPicks");
            Point pos=target.TranslatePoint(new Point(0,-5),Get<Grid>("Root"));
            pos.X=Math.Min(pos.X,win.ActualWidth-284);
            PlaceQuick(pos,269);
        }
        private async void ApplyBatch(MarkField field,int value){
            if(picks.Count==0||batchMarking)return;
            var selected=picks.ToArray();
            batchMarking=true;
            UpdateSelectionTools();
            Tip("正在标记 "+selected.Length+" 张图片…");
            bool saved=await marks.ChangeMany(selected,field,value);
            batchMarking=false;
            if(closed)return;
            if(saved&&field==MarkField.Favorite&&value==0)FavoriteLinksChanged();
            RefreshMarkUI();Show("WelcomeFavorites",marks.HasFavorites);
            if(SmartActive&&results.FavoriteOnly&&field==MarkField.Favorite&&results.Data!=null)ShowMatches();
            else if(inGallery)RefreshGallery(false);
            string label=field==MarkField.Favorite?value==1?"已加入收藏":"已取消收藏":
                field==MarkField.Flag?value==1?"已标为保留":value==0?"已标为待选":"已标为淘汰，原图保留":
                value==0?"已清除评分":"已评 "+value+" 星";
            Tip(saved?selected.Length+" 张图片"+label:"批量标记未保存，请检查程序目录是否可写");
        }
    }
}
