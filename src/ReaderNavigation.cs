using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Shijing {
    internal sealed partial class Viewer {
        private static ReadingFit DefaultFit(ReadingMode mode){
            return mode==ReadingMode.Continuous?ReadingFit.Width:ReadingFit.Page;
        }
        private void BuildReading(ReadingPoint? position,Point? focus,bool bottom){
            if(!Reading||ReaderViewport.ActualWidth<1||ReaderViewport.ActualHeight<1)return;
            readerLayout.Build(readerBook.Sizes,readerPage,readerOptions,
                ReaderViewport.ActualWidth,ReaderViewport.ActualHeight,Dpi);
            if(position.HasValue){
                var p=position.Value;
                // A point from a neighboring page may no longer be in this spread.
                if(p.Page>=readerLayout.First&&p.Page<=readerLayout.Last)
                    readerLayout.Restore(p,focus??new Point(readerLayout.Width*.5,0));
                else readerLayout.StartPage(readerPage,bottom,readerOptions.RightToLeft);
            }else readerLayout.StartPage(readerPage,bottom,readerOptions.RightToLeft);
            if(focus.HasValue&&readerLayout.Continuous)readerPage=CurrentReadingPage();
            UpdateReadingPosition(true);
        }
        private void ReflowReading(){
            if(!Reading)return;
            ReadingPoint? before=ReaderReady?(ReadingPoint?)readerLayout.Position(readerPage):null;
            BuildReading(before,null,false);
        }
        private int CurrentReadingPage(){
            if(readerLayout.MaxTop>0&&readerLayout.Top>=readerLayout.MaxTop-.5/readerLayout.Dpi)return ReaderCount-1;
            return readerLayout.PageAtY(readerLayout.Top);
        }
        private void ScrollReading(double x,double y){
            if(!ReaderReady)return;
            double oldX=readerLayout.Left,oldY=readerLayout.Top;
            readerLayout.Scroll(x,y);
            if(readerLayout.Left==oldX&&readerLayout.Top==oldY)return;
            int before=readerPage;
            if(readerLayout.Continuous)readerPage=CurrentReadingPage();
            Show("ReaderResume",false);
            UpdateReadingPosition(readerPage!=before);RememberReading();
        }
        private void UpdateReadingPosition(bool changed){
            if(!ReaderReady)return;
            if(changed){
                readerPrefetch.Clear();
                if(readerOptions.Mode==ReadingMode.Spread&&readerBook.Sizes[readerLayout.First].Known&&
                    readerBook.Sizes[readerLayout.Last].Known)readerLayout.KeepSpread();
                SetReaderCaption();
                int delta=readerOptions.RightToLeft?-1:1;
                Get<Button>("ReaderPrev").IsEnabled=CanTurnReading(-delta);
                Get<Button>("ReaderNext").IsEnabled=CanTurnReading(delta);
                if(!ReaderNumber.IsKeyboardFocusWithin)ReaderNumber.Text=(readerPage+1).ToString();
                var size=readerBook.Sizes[readerPage];
                double scale=size.Width>0?readerLayout.Boxes[readerPage].Width*readerLayout.Dpi*100/size.Width:0;
                Get<Button>("ReaderPercent").Content=size.Width>0?scale.ToString(scale<10?"0.0":"0")+"%":"—";
                UpdatePageMark();
            }
            UpdateReadProgress();
            PaintReading();
        }
        private bool CanTurnReading(int amount){
            int next=readerLayout.Adjacent(readerPage,amount);
            return next>=0&&next<ReaderCount;
        }
        private void UpdateReadProgress(){
            readerAdjusting=true;
            ReaderScroll.Maximum=readerLayout.MaxTop;
            ReaderScroll.ViewportSize=readerLayout.Height;
            ReaderScroll.LargeChange=readerLayout.Height*.86;
            ReaderScroll.Value=readerLayout.Top;
            Show("ReaderScroll",readerLayout.MaxTop>.1&&(!fullscreen||atBottom));
            readerAdjusting=false;
            int page=readerLayout.Continuous?readerPage:readerLayout.Last;
            Rect box=readerLayout.Boxes[page];
            double fraction=Math.Max(0,Math.Min(1,(readerLayout.Top+readerLayout.Height-box.Top)/box.Height));
            double part=(page+fraction)/ReaderCount;
            if(readerLayout.Continuous&&readerLayout.Top>=readerLayout.MaxTop-.1)part=1;
            Get<Border>("ReaderProgress").Width=Get<Grid>("ReaderTrack").ActualWidth*part;
        }
        private void GoReading(int page,bool bottom=false){
            if(!ReaderReady||page<0||page>=ReaderCount)return;
            CloseReaderDrawer();Show("ReaderResume",false);FocusViewer();
            readerPage=page;
            if(readerLayout.Continuous){
                readerLayout.StartPage(page,bottom,readerOptions.RightToLeft);
                UpdateReadingPosition(true);
            }else BuildReading(null,null,bottom);
            RememberReading();
        }
        private void JumpReading(ReadingPoint target){
            if(!ReaderReady||target.Page<0||target.Page>=ReaderCount)return;
            CloseReaderDrawer();Show("ReaderResume",false);FocusViewer();
            readerPage=target.Page;
            if(readerOptions.Mode==ReadingMode.Spread)readerLayout.RestoreSpread(target);
            BuildReading(target,null,false);
            RememberReading();
        }
        private void ReaderSide(int side){
            TurnReading(readerOptions.RightToLeft?-side:side,false);
        }
        private void TurnReading(int by,bool fromEdge){
            if(!ReaderReady)return;
            int next=readerLayout.Adjacent(readerPage,by);
            if(next<0||next>=ReaderCount){
                if(!fromEdge)Tip(by>0?"已是最后一页":"已是第一页");
                return;
            }
            if(readerOptions.Mode==ReadingMode.Spread)readerLayout.KeepSpread();
            GoReading(next,fromEdge&&by<0);
        }
        private void StepReading(double amount,bool turn){
            if(!ReaderReady||amount==0)return;
            bool atEdge=amount>0?readerLayout.Top>=readerLayout.MaxTop-.1:readerLayout.Top<=.1;
            if(turn&&!readerLayout.Continuous&&atEdge)TurnReading(Math.Sign(amount),true);
            else ScrollReading(readerLayout.Left,readerLayout.Top+amount);
        }
        private void ScrubReading(double x){
            if(!ReaderReady)return;
            double width=Math.Max(1,Get<Grid>("ReaderTrack").ActualWidth);
            double t=Math.Max(0,Math.Min(1,x/width));
            if(ReaderCount==1){
                ScrollReading(readerLayout.Left,readerLayout.MaxTop*t);
                return;
            }
            int target=Math.Min(ReaderCount-1,(int)(t*ReaderCount));
            GoReading(target,t>=.999);
        }
        private void ChooseReaderMode(ReadingMode mode){
            if(!ReaderReady||readerOptions.Mode==mode)return;
            CloseReaderDrawer();Show("ReaderResume",false);
            readerOptions.Mode=mode;readerOptions.Fit=DefaultFit(mode);
            readerOptions.Zoom=1;
            BuildReading(null,null,false);UpdateReaderButtons();RememberReading();
        }
        private void ChooseReaderFit(ReadingFit fit){
            if(!ReaderReady)return;
            CloseReaderDrawer();
            var pos=readerLayout.Position(readerPage);
            readerOptions.Fit=fit;readerOptions.Zoom=1;
            // The center of the active image is the natural horizontal origin
            // when switching between a fitted page and a full-size page.
            if(readerLayout.MaxLeft==0)pos.X=.5;
            BuildReading(pos,null,false);UpdateReaderButtons();RememberReading();
        }
        private void ZoomReading(double factor,Point focus){
            if(!ReaderReady)return;
            var anchor=readerLayout.Capture(readerPage,focus);
            double next=Math.Max(.1,Math.Min(8,readerOptions.Zoom*factor));
            if(Math.Abs(next-readerOptions.Zoom)<.000001)return;
            readerOptions.Zoom=next;
            if(!readerLayout.Continuous)readerPage=anchor.Page;
            BuildReading(anchor,focus,false);UpdateReaderButtons();RememberReading();
        }
        private void ChangeReadingDirection(){
            if(!ReaderReady)return;
            readerOptions.RightToLeft=!readerOptions.RightToLeft;
            ReflowReading();UpdateReaderButtons();RememberReading();
            Tip(readerOptions.RightToLeft?"右开  ·  按 ← 看下一页":"左开  ·  按 → 看下一页");
        }
        private void MarkReadingPage(int page){
            if(!ReaderReady||page<0||page>=ReaderCount)return;
            var point=readerLayout.Position(page);
            bool saved=readerHistory.Toggle(readerBook,point,readerOptions);
            bool marked=readerHistory.Bookmarks.ContainsKey(page);
            UpdatePageMark();
            if(ReaderDrawerOpen)ShowReaderRows(readerMarksOnly);
            Tip((marked?"已添加书签":"已移除书签")+"  ·  第 "+(page+1)+" 页"+(saved?"":"  ·  此位置无法保存，仅本次有效"));
            RememberReading();
        }
    }
}
