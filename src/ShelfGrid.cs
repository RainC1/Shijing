using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Shijing {
    internal sealed partial class Viewer {
        private readonly Dictionary<int,ShelfTile> shelfTiles=new Dictionary<int,ShelfTile>();
        private readonly Dictionary<int,Border> shelfRails=new Dictionary<int,Border>();
        private readonly LatestWork[] shelfWorkers={new LatestWork(),new LatestWork()};
        private readonly DispatcherTimer shelfTimer=Timer(32);
        private readonly DecodeStore shelfCache=new DecodeStore(30);
        private CancellationTokenSource shelfDecode;
        private int shelfColumns=1;
        private double shelfCardWidth,shelfCardHeight,shelfPitch,shelfTarget=-1;
        private sealed class ShelfPreview {
            internal int Total,Page;
            internal bool Mosaic;
            internal string Problem;
            internal readonly List<BitmapSource> Images=new List<BitmapSource>(3);
        }
        private ShelfPreview LoadShelfPreview(SavedPlace place,CancellationToken token,int issued,PhotoGroup group,bool mosaic){
            var preview=new ShelfPreview{Mosaic=mosaic};
            try{
                if(group==null&&place.IsBook){
                    using(var book=ResolveReadingPlace(place,token)){
                        preview.Total=book.Pages.Count;
                        var history=new ReadingHistory(readerDatabase);
                        history.Load(book,token);
                        preview.Page=history.Resume.HasValue?history.Resume.Value.Page+1:Math.Min(place.Number,preview.Total);
                        for(int i=0;i<Math.Min(5,preview.Total);i++){
                            token.ThrowIfCancellationRequested();
                            try{preview.Images.Add(book.DecodePage(i,460,token).Bitmap);break;}
                            catch(OperationCanceledException){throw;}
                            catch(Exception){ }
                        }
                    }
                }else{
                    var files=group!=null?group.Files:place.Photos(token);
                    preview.Total=files.Count;
                    preview.Page=group!=null||place.ResumeName==null?0:place.StartIndex(files)+1;
                    for(int i=0;i<Math.Min(12,files.Count)&&preview.Images.Count<(mosaic?3:1);i++){
                        token.ThrowIfCancellationRequested();
                        try{preview.Images.Add(shelfCache.Get(files[i],512,previewStore,issued).Bitmap);}
                        catch(Exception){ }
                    }
                }
                if(preview.Images.Count==0)preview.Problem=preview.Total==0?"暂无图片":"暂无可用封面";
            }catch(OperationCanceledException){throw;}
             catch(Exception){preview.Problem="暂时无法访问";}
            return preview;
        }
        private void HookShelfGrid(){
            shelfTimer.Tick+=delegate{shelfTimer.Stop();FillShelfGrid();};
            ShelfScroll.SizeChanged+=delegate{ScheduleShelfGrid();};
            ShelfScroll.ScrollChanged+=(s,e)=>{if(shelfOpen)ScheduleShelfGrid();};
            ShelfScroll.PreviewMouseWheel+=(s,e)=>{
                if(!shelfOpen)return;
                ShelfScroll.ScrollToVerticalOffset(ShelfScroll.VerticalOffset-e.Delta*1.25);
                e.Handled=true;
            };
        }
        private void ScheduleShelfGrid(){
            if(shelfOpen&&!shelfTimer.IsEnabled)shelfTimer.Start();
        }
        private void StopShelfGrid(){
            shelfTimer.Stop();
            if(shelfDecode!=null){shelfDecode.Cancel();shelfDecode.Dispose();shelfDecode=null;}
            foreach(var worker in shelfWorkers)worker.Replace(null);
            shelfTiles.Clear();shelfRails.Clear();ShelfCanvas.Children.Clear();
        }
        private void RebuildShelfGrid(double offset){
            StopShelfGrid();
            shelfTarget=Math.Max(0,offset);
            if(ShelfCount==0){ShelfCanvas.Height=0;return;}
            ScheduleShelfGrid();
        }
        private void RevealShelfEntry(SavedPlace item){
            RevealShelfIndex(shelfItems.FindIndex(p=>p.Id==item.Id));
        }
        private void RevealShelfIndex(int i){
            if(i<0)return;
            shelfCursor=i;
            FillShelfGrid();
            double y=(i/shelfColumns)*shelfPitch;
            double offset=ShelfScroll.VerticalOffset;
            if(y<offset||y+shelfCardHeight>offset+ShelfScroll.ViewportHeight){
                shelfTarget=Math.Max(0,y-(ShelfScroll.ViewportHeight-shelfCardHeight)*.45);
                ScheduleShelfGrid();
            }
        }
        // Only carry previews through this synchronous layout change. A refresh,
        // filter or watcher notification must always be allowed to re-read them.
        private void ReflowCovers(){
            var reuse=shelfTiles.Values.Where(t=>t.Ready).ToDictionary(t=>t.Index,t=>t.Preview);
            StopShelfGrid();
            shelfCardWidth=0;
            FillShelfGrid(reuse);
        }
        private void FillShelfGrid(Dictionary<int,ShelfPreview> reuse=null){
            if(!shelfOpen||ShelfCount==0||closed)return;
            // Reserve the scrollbar gutter to prevent repeated reflows when a
            // cover row sits exactly at the viewport boundary.
            double width=Math.Min(ShelfScroll.ViewportWidth,ShelfScroll.ActualWidth-17);
            if(width<1||ShelfScroll.ViewportHeight<1){ScheduleShelfGrid();return;}
            double pad=LibraryWidth<800?19:30;
            bool compact=shelfBooks&&ShelfScroll.ViewportHeight<366;
            bool mosaic=!shelfBooks&&options.Mosaic;
            double gap=compact?14:shelfBooks?24:mosaic?16:22;
            double target=shelfBooks?160:mosaic?(width<800?191:221):296;
            int columns=Math.Max(1,(int)Math.Floor((width-2*pad+gap)/target));
            if(compact){
                double maxWidth=Math.Max(126,Math.Floor((ShelfScroll.ViewportHeight-86)/1.36));
                columns=Math.Max(columns,(int)Math.Ceiling((width-2*pad+gap)/(maxWidth+gap)));
            }
            double card=Math.Floor((width-2*pad-gap*(columns-1))/columns);
            card=Math.Max(100,card);
            if(card!=shelfCardWidth||shelfColumns!=columns){
                // Anchor the focused cover when it is on screen, otherwise
                // keep the first visible row in view at its current depth.
                double previousY=ShelfScroll.VerticalOffset,oldPitch=Math.Max(1,shelfPitch);
                int anchor=Math.Min(ShelfCount-1,(int)(previousY/oldPitch)*shelfColumns);
                double relative=(previousY-anchor/shelfColumns*oldPitch)/oldPitch;
                bool atEnd=ShelfScroll.ScrollableHeight>0&&previousY>=ShelfScroll.ScrollableHeight-1;
                if(shelfCursor>=0&&shelfCursor<ShelfCount){
                    double top=shelfCursor/shelfColumns*oldPitch;
                    if(top>=previousY&&top+shelfCardHeight<=previousY+ShelfScroll.ViewportHeight){
                        anchor=shelfCursor;relative=(previousY-top)/oldPitch;
                        atEnd=false;
                    }
                }
                StopShelfGrid();
                shelfCardWidth=card;shelfColumns=columns;
                shelfCardHeight=Math.Round(card*(shelfBooks?1.36:mosaic?.62:.58))+64;
                shelfPitch=shelfCardHeight+(shelfBooks?29:mosaic?13:20);
                if(shelfTarget<0){
                    double rowTop=anchor/columns*shelfPitch;
                    double next=previousY<=1?0:rowTop+relative*shelfPitch;
                    if(anchor==shelfCursor&&relative<=0)
                        next=Math.Max(next,rowTop+shelfCardHeight+10-ShelfScroll.ViewportHeight);
                    shelfTarget=atEnd?Double.MaxValue:Math.Max(0,next);
                }
            }
            int rows=(ShelfCount+columns-1)/columns;
            ShelfCanvas.Height=rows*shelfPitch-3;
            double y=ShelfScroll.VerticalOffset;
            if(shelfTarget>=0){
                y=Math.Max(0,Math.Min(shelfTarget,ShelfCanvas.Height-ShelfScroll.ViewportHeight));
                ShelfScroll.ScrollToVerticalOffset(y);shelfTarget=-1;
            }
            int first=Math.Max(0,(int)Math.Floor((y-100)/shelfPitch));
            int last=Math.Min(rows-1,(int)Math.Floor((y+ShelfScroll.ViewportHeight+110)/shelfPitch));
            foreach(int at in shelfTiles.Keys.Where(i=>i/columns<first||i/columns>last).ToList()){
                ShelfCanvas.Children.Remove(shelfTiles[at].Root);shelfTiles.Remove(at);
            }
            foreach(int row in shelfRails.Keys.Where(i=>i<first||i>last).ToList()){
                ShelfCanvas.Children.Remove(shelfRails[row]);shelfRails.Remove(row);
            }
            var loading=new List<ShelfTile>();
            for(int row=first;row<=last;row++){
                if(shelfBooks&&!shelfRails.ContainsKey(row)){
                    var rail=new Border{Width=width-2*pad+12,Height=2,CornerRadius=new CornerRadius(1),
                        Background=Brush("#2B3235")};
                    Canvas.SetLeft(rail,pad-6);Canvas.SetTop(rail,row*shelfPitch+shelfCardHeight+12);
                    ShelfCanvas.Children.Add(rail);shelfRails[row]=rail;
                }
                for(int col=0;col<columns;col++){
                    int n=row*columns+col;if(n>=ShelfCount)break;
                    ShelfTile tile;
                    if(!shelfTiles.TryGetValue(n,out tile)){
                        tile=new ShelfTile(this,OnGroupShelf?null:shelfItems[n],n,card,shelfCardHeight,
                            OnGroupShelf?shelfGroups[n]:null);
                        shelfTiles[n]=tile;
                        ShelfCanvas.Children.Add(tile.Root);
                        ShelfPreview preview;
                        if(reuse!=null&&reuse.TryGetValue(n,out preview)){
                            tile.Fill(preview);
                            // Show the first cover immediately while the two
                            // additional crops for a mosaic are being decoded.
                            tile.Ready=!mosaic||preview.Mosaic||preview.Total<=1;
                            tile.Requested=tile.Ready;
                        }
                    }
                    Canvas.SetLeft(tile.Root,pad+col*(card+gap));
                    Canvas.SetTop(tile.Root,10+row*shelfPitch);
                    tile.Highlight(n==shelfCursor);
                    if(!tile.Requested){tile.Requested=true;loading.Add(tile);}
                }
            }
            if(loading.Count>0)QueueShelfImages();
            WatchCovers();
        }
        private void QueueShelfImages(){
            if(shelfDecode!=null){shelfDecode.Cancel();shelfDecode.Dispose();}
            shelfDecode=new CancellationTokenSource();
            var token=shelfDecode.Token;
            int issued=previewStore.Version;
            bool mosaic=!shelfBooks&&options.Mosaic;
            // Include unfinished cards carried over from the previous viewport.
            var pending=shelfTiles.Values.Where(t=>!t.Ready).OrderBy(t=>t.Index).ToArray();
            for(int worker=0;worker<shelfWorkers.Length;worker++){
                int lane=worker;
                shelfWorkers[lane].Replace(delegate{
                    for(int i=lane;i<pending.Length;i+=shelfWorkers.Length){
                        if(token.IsCancellationRequested||closed)return;
                        var tile=pending[i];
                        ShelfPreview preview;
                        try{preview=LoadShelfPreview(tile.Entry,token,issued,tile.Group,mosaic);}
                        catch(OperationCanceledException){return;}
                        if(token.IsCancellationRequested||closed)return;
                        Later(delegate{
                            ShelfTile live;
                            if(!token.IsCancellationRequested&&shelfOpen&&shelfTiles.TryGetValue(tile.Index,out live)&&live==tile)
                                tile.Fill(preview);
                        });
                    }
                });
            }
        }
    }
}
