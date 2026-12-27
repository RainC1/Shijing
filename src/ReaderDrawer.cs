using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal sealed partial class Viewer {
        private bool readerMarksOnly;
        private const int ReaderRowHeight=78;
        private int readerListVersion;
        private int[] readerBookmarkRows;
        private readonly LatestWork readerThumbnails=new LatestWork();
        private readonly Dictionary<int,BitmapSource> readerThumbCache=new Dictionary<int,BitmapSource>();
        private readonly Dictionary<int,Image> readerThumbSlots=new Dictionary<int,Image>();
        private bool ReaderDrawerOpen{get{return Get<Grid>("ReaderDrawer").Visibility==Visibility.Visible;}}
        private ScrollViewer ReaderList{get{return Get<ScrollViewer>("ReaderList");}}
        private Canvas ReaderRows{get{return Get<Canvas>("ReaderRows");}}
        private void HookReaderDrawer(){
            On("ReaderDrawerClose",CloseReaderDrawer);
            On("ReaderPages",()=>ShowReaderRows(false));
            On("ReaderMarks",()=>ShowReaderRows(true));
            Get<Grid>("ReaderDrawer").MouseDown+=(s,e)=>{
                if(e.OriginalSource==s){CloseReaderDrawer();e.Handled=true;}
            };
            ReaderList.ScrollChanged+=delegate{DrawReaderRows();};
            ReaderList.SizeChanged+=delegate{DrawReaderRows();};
        }
        private void ToggleReaderDrawer(){
            if(ReaderDrawerOpen){CloseReaderDrawer();return;}
            ShowReaderRows(false);
        }
        private void CloseReaderDrawer(){
            if(!ReaderDrawerOpen)return;
            Interlocked.Increment(ref readerListVersion);
            readerThumbnails.Replace(null);
            readerBookmarkRows=null;readerThumbSlots.Clear();
            ReaderRows.Children.Clear();
            Show("ReaderDrawer",false);
            Accent(Get<Button>("ReaderContents"),false);FocusViewer();
        }
        private void ShowReaderRows(bool marksOnly){
            if(!ReaderReady)return;
            Show("ReaderResume",false);
            CloseQuick();ClosePrefs();EndReaderPan();FocusViewer();
            readerMarksOnly=marksOnly;
            readerBookmarkRows=readerHistory.Bookmarks.Keys.ToArray();
            int count=marksOnly?readerBookmarkRows.Length:ReaderCount;
            int at=marksOnly?Math.Max(0,Array.IndexOf(readerBookmarkRows,readerPage)):readerPage;
            Accent(Get<Button>("ReaderContents"),true);
            Accent(Get<Button>("ReaderPages"),!marksOnly);
            Accent(Get<Button>("ReaderMarks"),marksOnly);
            Get<Button>("ReaderMarks").Content="书签"+(readerBookmarkRows.Length>0?"  "+readerBookmarkRows.Length:"");
            Show("ReaderDrawer",true);Show("ReaderMarksEmpty",count==0);
            ReaderRows.Height=count*ReaderRowHeight;
            ReaderList.UpdateLayout();
            ReaderList.ScrollToVerticalOffset(Math.Max(0,(at+.5)*ReaderRowHeight-ReaderList.ViewportHeight/2));
            DrawReaderRows();
        }
        private void DrawReaderRows(){
            if(!ReaderReady||!ReaderDrawerOpen||readerBookmarkRows==null)return;
            int count=readerMarksOnly?readerBookmarkRows.Length:ReaderCount;
            int first=Math.Max(0,(int)(ReaderList.VerticalOffset/ReaderRowHeight)-1);
            int last=Math.Min(count,first+(int)Math.Ceiling(ReaderList.ViewportHeight/ReaderRowHeight)+3);
            int version=Interlocked.Increment(ref readerListVersion);
            readerThumbSlots.Clear();ReaderRows.Children.Clear();
            var missing=new List<int>();
            for(int row=first;row<last;row++){
                int page=readerMarksOnly?readerBookmarkRows[row]:row;
                var picture=new Image{Height=60,Width=50,Stretch=Stretch.Uniform};
                RenderOptions.SetBitmapScalingMode(picture,BitmapScalingMode.HighQuality);
                BitmapSource ready;
                if(readerThumbCache.TryGetValue(page,out ready))picture.Source=ready;
                else missing.Add(page);
                readerThumbSlots[page]=picture;
                var header=new DockPanel{Width=246};
                var preview=new Border{Child=picture,Background=Brush("#111315"),Width=54,Height=62,CornerRadius=new CornerRadius(3)};
                DockPanel.SetDock(preview,Dock.Left);header.Children.Add(preview);
                var label=new StackPanel{Margin=new Thickness(12,0,4,0),VerticalAlignment=VerticalAlignment.Center};
                ReadingPoint point;
                bool marked=readerHistory.Bookmarks.TryGetValue(page,out point);
                string number="第 "+(page+1)+" 页";
                if(marked)number+="   ·   书签"+(point.Y>.005?"  "+(point.Y*100).ToString("0")+"%":"");
                label.Children.Add(new TextBlock{Text=number,FontWeight=FontWeights.SemiBold,
                    Foreground=Brush(marked||readerPage==page?"#9EEAD1":"#E3EAEE")});
                label.Children.Add(new TextBlock{Text=readerBook.MultiFrame?readerBook.Title:readerBook.Pages[page].Label,
                    Foreground=Brush("#AFBEC6"),FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis,
                    Margin=new Thickness(0,4,0,0)});
                header.Children.Add(label);
                var button=new Button{Content=header,Width=270,Height=74,Margin=new Thickness(0),Padding=new Thickness(5,0,5,0),
                    ToolTip=readerBook.Pages[page].Label};
                Identify(button,"ReadingPage"+(page+1),number);
                Accent(button,page==readerPage);
                button.Click+=delegate{
                    if(readerMarksOnly&&marked)JumpReading(point);
                    else GoReading(page);
                };
                Canvas.SetLeft(button,1);Canvas.SetTop(button,row*ReaderRowHeight);
                ReaderRows.Children.Add(button);
            }
            var book=readerBook;
            var token=readerLifetime.Token;
            readerThumbnails.Replace(delegate{
                foreach(int page in missing){
                    if(token.IsCancellationRequested||Volatile.Read(ref readerListVersion)!=version)return;
                    BitmapSource thumb=null;
                    try{thumb=book.DecodePage(page,128,token).Bitmap;}
                    catch(OperationCanceledException){return;}
                    catch(Exception){}
                    Later(delegate{
                        if(closed||readerBook!=book)return;
                        if(readerThumbCache.Count>=80)readerThumbCache.Remove(readerThumbCache.Keys.First());
                        readerThumbCache[page]=thumb;
                        Image target;
                        if(readerThumbSlots.TryGetValue(page,out target))target.Source=thumb;
                    });
                }
            });
        }
    }
}
