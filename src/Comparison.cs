using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Shijing {
    internal sealed partial class Viewer {
        private const int MaxPanes=9;
        private readonly List<Pane> panes=new List<Pane>();
        private readonly CompareLayout comparisonLayout=new CompareLayout{Margin=new Thickness(3)};
        private Pane activePane,panning;
        private Point panAt;
        private bool linked=true;
        private List<int> lastComparison;
        private int comparisonSession;
        private bool Comparing {get{return activePane!=null;}}

        private void HookComparison(){
            Get<Grid>("CompareHost").Children.Add(comparisonLayout);
            var counts=Get<UniformGrid>("CompareCounts");
            for(int i=2;i<=MaxPanes;i++){
                int n=i;
                var button=new Button{Content=i.ToString(),Margin=new Thickness(1),Height=28,Width=34,
                    Padding=new Thickness(0),Tag=i,ToolTip="同屏显示 "+i+" 张图片"};
                AutomationProperties.SetName(button,i+" 张");
                button.Click+=delegate{ResizeComparison(n);};
                counts.Children.Add(button);
            }
            On("Compare",ToggleComparison);
            On("Sync",ToggleLink);
            On("CompareFiles",ChooseComparison);
            detailTimer.Tick+=delegate {detailTimer.Stop();LoadDetails();};
        }

        private static void Accent(Button button,bool isOn){
            button.Background=Brush(isOn?"#2F5149":"Transparent");
            button.Foreground=Brush(isOn?"#A0F2D4":"#CBD0D7");
        }

        private void RefreshMode(){
            Show("CompareBar",Comparing&&!fullscreen&&!inGallery);
            Show("Surface",!Comparing&&!inGallery);
            Show("CompareHost",Comparing&&!inGallery);
            var compare=Get<Button>("Compare");
            compare.IsEnabled=true;
            Text("CompareLabel",Comparing?"返回单图":"多图对比");
            Accent(compare,Comparing);
            compare.ToolTip=Comparing?"返回选中图片  C / Esc":"对比 2 至 9 张图片  C";
            AutomationProperties.SetName(compare,Comparing?"返回单图":"多图对比");
            Text("Hint",Comparing?"Ctrl + 点击缩略图增减图片":
                options.Browse?"滚轮翻图 · Ctrl + 滚轮缩放":"← → 翻图 · 滚轮缩放");
            bool canMove=paths.Count>(Comparing?panes.Count:1);
            Get<Button>("Back").IsEnabled=canMove;
            Get<Button>("Forward").IsEnabled=canMove;
            SetGalleryChrome();
            if(!Comparing||inGallery)return;
            foreach(Button button in Get<UniformGrid>("CompareCounts").Children){
                int count=(int)button.Tag;
                button.IsEnabled=count<=paths.Count;
                Accent(button,count==panes.Count);
            }
            Text("CompareHint",canMove?"点选一格，← → 只换这张":"点击选中一格，Tab 切换");
            Accent(Get<Button>("Sync"),linked);
            Text("SyncLabel",linked?"联动缩放":"独立缩放");
            AutomationProperties.SetName(Get<Button>("Sync"),linked?"联动缩放":"独立缩放");
        }

        private void ChooseComparison(){
            ClosePrefs();
            var dialog=new OpenFileDialog {
                Title=String.IsNullOrEmpty(current)?"选择 2 至 9 张图片进行对比":"多选图片进行对比，单选则与当前图片对比",
                Filter=ImageDecoder.Filter,Multiselect=true,CheckFileExists=true
            };
            if(dialog.ShowDialog(win)!=true)return;
            string[] choice=dialog.FileNames;
            if(choice.Length==1){
                if(current==null||String.Equals(current,choice[0],StringComparison.OrdinalIgnoreCase)){
                    Tip("请按住 Ctrl 选择至少两张不同的图片");return;
                }
                choice=new[]{current,choice[0]};
            }
            Open(choice,true);
        }

        private void ToggleComparison(){
            ClosePrefs();
            if(inGallery){CompareSelected();return;}
            if(Comparing){LeaveComparison();return;}
            if(paths.Count<2||index<0){ChooseComparison();return;}
            if(lastComparison!=null&&comparisonSession==session&&lastComparison.Contains(index)){
                SetComparison(lastComparison,index,false);return;
            }
            int count=Math.Min(explicitSelection?MaxPanes:4,paths.Count);
            EnterComparison(count);
            if(explicitSelection&&paths.Count>MaxPanes)Tip("先显示 9 张，点击缩略图可替换选中格");
        }

        private void EnterComparison(int count){
            if(paths.Count<2||index<0)return;
            count=Math.Max(2,Math.Min(Math.Min(MaxPanes,paths.Count),count));
            int start=explicitSelection&&count==paths.Count?0:index;
            var picked=Enumerable.Range(0,count).Select(i=>(start+i)%paths.Count).ToList();
            linked=true;
            SetComparison(picked,picked[count-1],false);
        }

        private void ClearComparison(){
            ReleaseLens();HideLens();
            EndComparePan();
            ClearDragCue();
            stripStart=-1;
            InvalidateDetails();
            activePane=null;
            comparisonLayout.Children.Clear();
            panes.Clear();
        }

        private void LeaveComparison(){
            if(!Comparing)return;
            int chosen=activePane.Item;
            lastComparison=panes.Select(p=>p.Item).ToList();comparisonSession=session;
            Interlocked.Increment(ref turn);
            ClearComparison();
            Show("Tip",false);
            Request(chosen);
        }

        // This is the only place where panes are added or replaced. Keeping the
        // surviving controls preserves their zoom, detail buffers and rotations.
        private void SetComparison(IList<int> items,int selected,bool reload){
            if(items.Count<2||items.Count>MaxPanes||!items.Contains(selected)||
               items.Distinct().Count()!=items.Count||items.Any(i=>i<0||i>=paths.Count))return;
            EndPan();EndComparePan();ReleaseLens();StopGif();
            int id=Interlocked.Increment(ref turn);
            InvalidateDetails();
            busyTimer.Stop();tipTimer.Stop();Show("Tip",false);
            Show("Failure",false);Show("Welcome",false);
            Show("Previous",false);Show("Next",false);
            pending=null;
            ClearPicture();
            var updated=new List<Pane>();
            foreach(int item in items){
                Pane old=panes.Find(p=>p.Item==item);
                Pane next=old;
                if(old==null||reload){
                    next=CreatePane(item);
                    if(old!=null){next.Angle=old.Angle;next.Pose=old.Pose;}
                    else if(activePane!=null&&linked)next.Pose=activePane.Pose;
                }
                updated.Add(next);
            }
            comparisonLayout.Children.Clear();
            panes.Clear();panes.AddRange(updated);
            foreach(var pane in panes)comparisonLayout.Children.Add(pane.Cell);
            activePane=panes.Find(p=>p.Item==selected);
            index=activePane.Item;
            RevealThumbnail();
            current=activePane.File;
            UpdateChrome();
            HighlightPanes();
            RefreshActive();
            ScheduleNearby();
            LoadPreviews(id);
            QueueDetails();
        }

        private void ResizeComparison(int count){
            if(!Comparing||count<2||count>Math.Min(MaxPanes,paths.Count)||count==panes.Count)return;
            var picked=panes.Take(count).Select(p=>p.Item).ToList();
            if(!picked.Contains(index))picked[picked.Count-1]=index;
            int next=picked.Last();
            while(picked.Count<count){
                next=(next+1)%paths.Count;
                if(!picked.Contains(next))picked.Add(next);
            }
            SetComparison(picked,count>panes.Count?picked.Last():index,false);
        }

        private void RemovePane(Pane pane){
            if(!Comparing||!panes.Contains(pane))return;
            var other=panes.Where(p=>p!=pane).Select(p=>p.Item).ToList();
            if(other.Count==1){activePane=panes.First(p=>p!=pane);LeaveComparison();return;}
            int selected=pane==activePane?other[Math.Min(panes.IndexOf(pane),other.Count-1)]:index;
            SetComparison(other,selected,false);
        }

        private void ToggleCompareItem(int at){
            if(index<0||at<0||at>=paths.Count)return;
            if(!Comparing){
                if(at==index){Tip("按住 Ctrl 点击另一张缩略图，开始对比");return;}
                linked=true;
                SetComparison(new[]{index,at},at,false);return;
            }
            var existing=panes.Find(p=>p.Item==at);
            if(existing!=null){RemovePane(existing);return;}
            if(panes.Count>=MaxPanes){Tip("最多同时显示 9 张，直接点击可替换选中格");return;}
            var picked=panes.Select(p=>p.Item).ToList();
            picked.Add(at);
            SetComparison(picked,at,false);
        }

        private void MoveComparison(int step){
            if(!Comparing)return;
            if(panes.Count==paths.Count){Tip("已显示全部图片，按 Tab 切换选中格");return;}
            int next=index;
            do {next=(next+step+paths.Count)%paths.Count;}
            while(panes.Any(p=>p.Item==next));
            SelectComparison(next);
        }

        private void SelectComparison(int at){
            var existing=panes.Find(p=>p.Item==at);
            if(existing!=null){ActivatePane(existing);return;}
            var picked=panes.Select(p=>p==activePane?at:p.Item).ToList();
            SetComparison(picked,at,false);
        }

        private void ActivatePane(Pane pane){
            if(pane==activePane||!panes.Contains(pane))return;
            EndComparePan();
            activePane=pane;index=pane.Item;current=pane.File;
            RevealThumbnail();
            HighlightPanes();RefreshActive();ScheduleNearby();
        }

        private SolidColorBrush ThumbBorder(int pos){
            if(pos==index)return Brush("#8DE3C5");
            return Brush(Comparing&&panes.Any(p=>p.Item==pos)?"#8097AE":"#32353A");
        }

        private void HighlightPanes(){
            foreach(var p in panes)p.Highlight(p==activePane,stage.Background,options.Background==2);
            foreach(Button thumb in strip.Children){
                string path=(string)thumb.Tag;
                var tile=panes.Find(p=>p.File==path);
                ((Border)thumb.Content).BorderBrush=ThumbBorder(tile==null?-1:tile.Item);
            }
        }

        private void RefreshActive(){
            if(!Comparing)return;
            var p=activePane;
            if(p.Preview!=null&&p.File==current)RecordPhoto(current);
            string name=Path.GetFileName(p.File);
            Text("NameBar",name);
            Get<TextBlock>("NameBar").ToolTip=p.File;
            win.Title=name+"  ·  "+panes.Count+" 图对比  ·  拾景";
            UpdateCount();
            RefreshMarkUI();
            string info=p.Preview!=null?p.Preview.Width+" × "+p.Preview.Height:
                (p.Failed?"无法预览":"读取中…");
            if(p.DetailFailed)info+=" · 预览";
            else if(Path.GetExtension(p.File).Equals(".gif",StringComparison.OrdinalIgnoreCase))info+=" · 首帧";
            Text("Info",info);
            Get<TextBlock>("Info").ToolTip=p.File;
            Get<StackPanel>("Controls").IsEnabled=p.Preview!=null;
            ShowComparisonZoom();
            if(inGallery)SetGalleryChrome();
            if(Reading)SetReaderCaption();
        }
        private void ShowComparisonZoom(){
            if(!Comparing)return;
            double real=activePane.Frame.Zoom*Dpi;
            Get<Button>("Percent").Content=real>0?(real*100).ToString(real<.1?"0.0":"0")+"%":"—";
        }

        private void DrawComparison(){
            foreach(var pane in panes)pane.Render(Dpi,panning!=null);
            RefreshLens();
            ShowComparisonZoom();
            QueueDetails();
        }

        private void ApplyPose(ComparePose pose){
            if(!Comparing)return;
            foreach(var pane in panes)
                if(pane==activePane||linked)pane.Pose=pose;
            DrawComparison();
        }

        private void ToggleLink(){
            if(!Comparing)return;
            linked=!linked;
            if(linked)ApplyPose(activePane.Pose);
            RefreshMode();
            Tip(linked?"所有图片一起缩放和移动":"每张图片可单独缩放和移动");
        }
        private void ZoomComparison(double factor,Point point,bool original){
            if(!Comparing||!activePane.Ready||activePane.Frame.Zoom<=0)return;
            ApplyPose(activePane.Frame.ZoomAt(point,factor,Dpi,original));
        }
        private void ToggleCompareSize(Point point){
            if(!Comparing||!activePane.Ready)return;
            if(Math.Abs(activePane.Frame.Zoom*Dpi-1)<.0001)ApplyPose(ComparePose.Fit);
            else ZoomComparison(1,point,true);
        }
        private void RotateComparison(){
            if(!Comparing||!activePane.Ready)return;
            activePane.Angle=(activePane.Angle+90)%360;
            DrawComparison();
            Tip("选中图片已旋转 · 原文件不变");
        }
        private void PanComparison(Vector delta){
            if(!Comparing||!activePane.Ready)return;
            ApplyPose(activePane.Frame.Pan(activePane.Pose,delta));
        }
        private void EndComparePan(){
            var previous=panning;
            if(previous==null)return;
            panning=null;
            if(previous.Canvas.IsMouseCaptured)previous.Canvas.ReleaseMouseCapture();
            DrawComparison();
        }
    }
}
