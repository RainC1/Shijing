using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Shijing {
    internal sealed partial class Viewer {
        private const string BookGlyph="M11 5Q7 2 2 4V18Q7 16 11 19Q15 16 20 18V4Q15 2 11 5V19";
        private int readerMenuPage=-1;
        private void ShowReadingOptions(){
            if(!ReaderReady)return;
            CloseQuick();CloseReaderDrawer();ClosePrefs();
            var options=readerOptions;
            var direction=QuickGroup("翻页");
            GroupAction(direction,"ReadLTR","左开","按 → 看下一页",76,!options.RightToLeft,
                ()=>{if(options.RightToLeft)ChangeReadingDirection();});
            GroupAction(direction,"ReadRTL","右开","按 ← 看下一页",76,options.RightToLeft,
                ()=>{if(!options.RightToLeft)ChangeReadingDirection();});
            var display=QuickGroup("显示");
            GroupAction(display,"ReadWidth","适宽","适应宽度  W",50,options.Fit==ReadingFit.Width&&options.Zoom==1,
                ()=>ChooseReaderFit(ReadingFit.Width));
            GroupAction(display,"ReadPage","整页","适应整页  0",50,options.Fit==ReadingFit.Page&&options.Zoom==1,
                ()=>ChooseReaderFit(ReadingFit.Page));
            GroupAction(display,"ReadPixel","1:1","原始大小  1",50,options.Fit==ReadingFit.Pixel&&options.Zoom==1,
                ()=>ChooseReaderFit(ReadingFit.Pixel));
            var space=QuickGroup("页距");
            foreach(int pixels in new[]{0,8,20}){
                int gap=pixels;
                GroupAction(space,"ReadGap"+gap,gap==0?"无缝":gap==8?"小":"大",
                    "连续模式的页间距",50,gap==options.Gap,()=>{
                        options.Gap=gap;ReflowReading();RememberReading();
                    });
            }
            Divider();
            MenuAction("ReadSmooth","M3 6H19 M3 11H16 M3 16H13",
                "连续模式平滑滚动",options.Smooth?"✓":"",()=>{
                    options.Smooth=!options.Smooth;StopReadingMotion();RememberReading();
                });
            MenuAction("ReadCover",BookGlyph,"双页时封面独立",options.Cover?"✓":"",()=>{
                options.Cover=!options.Cover;ReflowReading();RememberReading();
            });
            MenuAction("ReadWide","M2 5H20V17H2Z M9 11H4L7 8 M4 11L7 14 M13 11H18L15 8 M18 11L15 14",
                "双页时横图独立",options.Wide?"✓":"",()=>{
                    options.Wide=!options.Wide;ReflowReading();RememberReading();
                });
            Divider();
            MenuAction("ReadBookmarks","M5 3H17V19L11 15L5 19Z","查看书签",
                readerHistory.Bookmarks.Count.ToString(),()=>ShowReaderRows(true));
            MenuAction("ReadReload","M20 4V10H14 M20 10A9 9 0 1 0 19.5 16","重新载入","F5",ReloadReading);
            MenuAction("ReadLeave","M9 3H20V19H9 M14 11H2L6 7 M2 11L6 15","退出阅读","B",LeaveReader);
            var button=Get<Button>("ReaderOptions");
            PlaceQuick(button.TranslatePoint(new Point(button.ActualWidth,0),Get<Grid>("Root")),266);
        }
        private void ShowReaderContext(int page,Point position){
            if(!ReaderReady||page<0||page>=ReaderCount)return;
            CloseQuick();ClosePrefs();CloseReaderDrawer();EndReaderPan();
            readerMenuPage=page;
            var entry=readerBook.Pages[page];
            string file=entry.Source;
            string label=readerBook.MultiFrame?readerBook.Title:entry.Label;
            QuickItems.Children.Add(new TextBlock{Text="第 "+(page+1)+" 页   ·   "+label,ToolTip=label,
                TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(10,7,10,7),
                FontSize=13,FontWeight=FontWeights.SemiBold,Foreground=Brush("#E5EEF1")});
            Divider();
            MenuAction("ReadCopy","M2 3H20V19H2Z M2 16L8 10L13 15L16 12L20 16 M14 7 A1.4 1.4 0 1 0 17 7 A1.4 1.4 0 1 0 14 7",
                "复制本页图片","Ctrl + C",()=>CopyReaderPage(page)).IsEnabled=!readerBook.Sizes[page].Failed&&!readerErrors.Contains(page);
            MenuAction("ReadFile","M8 7H20V21H8Z M4 16H2V2H14V4",
                readerBook.IsArchive?"复制漫画包":readerBook.MultiFrame?"复制 TIFF 文件":"复制文件",
                "Ctrl + Alt + C",()=>CopyItem(file,CopyChoice.File));
            MenuAction("ReadPath","M12 6L14 4A4.2 4.2 0 0 1 20 10L16 14A4 4 0 0 1 10 14 M12 17L10 19A4.2 4.2 0 0 1 4 13L8 9A4 4 0 0 1 14 9",
                readerBook.IsArchive?"复制漫画包路径":"复制路径","Ctrl + Shift + P",()=>CopyItem(file,CopyChoice.Path));
            MenuAction("ReadFolder","M2 6V4H9L12 7H20V18H2Z M2 9H20","在文件夹中显示","Ctrl + E",()=>RevealFile(file));
            Divider();
            MenuAction("ReadMark","M5 3H17V19L11 15L5 19Z",
                readerHistory.Bookmarks.ContainsKey(page)?"移除此页书签":"为此页添加书签","M",()=>MarkReadingPage(page));
            MenuAction("ReadThis",BookGlyph,"单独阅读此页","3",()=>{
                ChooseReaderMode(ReadingMode.Single);GoReading(page);
            });
            var display=QuickGroup("显示");
            GroupAction(display,"ReadFitWidth","适宽","适应宽度  W",41,false,()=>ChooseReaderFit(ReadingFit.Width));
            GroupAction(display,"ReadFitPage","整页","适应整页  0",41,false,()=>ChooseReaderFit(ReadingFit.Page));
            GroupAction(display,"ReadActual","1:1","原始大小  1",38,false,()=>ChooseReaderFit(ReadingFit.Pixel));
            GroupAction(display,"ReadFull",fullscreen?"退出":"全屏","切换全屏  F11",44,fullscreen,ToggleFull);
            PlaceQuick(position,272);
        }
        private async void CopyReaderPage(int page){
            if(!Reading||page<0||page>=ReaderCount)return;
            var book=readerBook;
            var token=readerLifetime.Token;
            int id=BeginCopy();
            uint initial=ClipboardVersion();
            Tip("正在复制第 "+(page+1)+" 页…");
            try{
                var size=book.Sizes[page];
                var image=await Task.Run(delegate{
                    if(!size.Known)size=book.Inspect(page,token);
                    if(size.Failed)throw new InvalidDataException("无法读取这一页");
                    if((long)size.Width*size.Height>36L*1024*1024||Math.Max(size.Width,size.Height)>32768)
                        throw new InvalidDataException("这页尺寸过大，请复制原文件");
                    var original=book.DecodePage(page,0,token);
                    token.ThrowIfCancellationRequested();
                    if(original.Bitmap.PixelWidth!=original.Width||original.Bitmap.PixelHeight!=original.Height)
                        throw new InvalidDataException("这页尺寸过大，请复制原文件");
                    return ClipboardImage.Encode(original.Bitmap,0);
                },token);
                if(closed||copyRequest!=id||token.IsCancellationRequested)return;
                if(ClipboardVersion()!=initial){Tip("剪贴板内容已更新，已取消这次复制");return;}
                WriteClipboard(image.Data());
                Tip("已复制第 "+(page+1)+" 页  ·  "+image.Pixels.PixelWidth+" × "+image.Pixels.PixelHeight);
            }catch(OperationCanceledException){}
             catch(ExternalException){if(!closed&&copyRequest==id)Tip("剪贴板正忙，请稍后重试");}
             catch(InvalidDataException ex){if(!closed&&copyRequest==id)Tip(ex.Message);}
             catch(Exception){if(!closed&&copyRequest==id)Tip("复制失败，请检查图片是否可读取");}
        }
    }
}
