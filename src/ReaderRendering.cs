using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal sealed partial class Viewer {
        private sealed class ReadTile {
            internal BitmapSource Pixels;
            internal long Tick,Bytes;
        }
        private const long ReadingCacheLimit=96L*1024*1024;
        private readonly Dictionary<string,ReadTile> readCache=new Dictionary<string,ReadTile>();
        private readonly Dictionary<string,FrameworkElement> readObjects=new Dictionary<string,FrameworkElement>();
        private readonly HashSet<int> readerErrors=new HashSet<int>();
        private readonly HashSet<string> readerPrefetch=new HashSet<string>();
        private ReaderLayout readerNeighbor=new ReaderLayout();
        private long readBytes,readTick;
        private bool readerInspectBusy,readerTileBusy;

        private void ResetReaderImages(){
            readerTileBusy=readerInspectBusy=false;
            ReaderViewport.Children.Clear();readObjects.Clear();readerErrors.Clear();
            readCache.Clear();readerThumbCache.Clear();readBytes=readTick=0;readerWheelTicks=0;
            readerPrefetch.Clear();readerNeighbor=new ReaderLayout();
        }
        private void CacheReaderTile(PagePatch patch,BitmapSource pixels){
            if(readCache.ContainsKey(patch.Key))return;
            long bytes=(long)pixels.PixelWidth*pixels.PixelHeight*Math.Max(4,(pixels.Format.BitsPerPixel+7)/8);
            readCache[patch.Key]=new ReadTile{Pixels=pixels,Bytes=bytes,Tick=++readTick};
            readBytes+=bytes;
            while(readBytes>ReadingCacheLimit||readCache.Count>120){
                var oldest=readCache.OrderBy(p=>p.Value.Tick).First();
                readBytes-=oldest.Value.Bytes;
                readCache.Remove(oldest.Key);
            }
        }
        private static void SetReadBox(FrameworkElement element,Rect box,ReaderLayout view){
            element.Width=box.Width;element.Height=box.Height;
            Canvas.SetLeft(element,box.Left-view.Left);Canvas.SetTop(element,box.Top-view.Top);
        }
        private void ReadPlaceholder(int page,bool failed,HashSet<string> keep){
            string key=(failed?"broken":"waiting")+page;
            keep.Add(key);
            FrameworkElement item;
            if(!readObjects.TryGetValue(key,out item)){
                item=new Border{Background=Brush("#1A1D20"),IsHitTestVisible=false,
                    Child=new TextBlock{Foreground=Brush(failed?"#F4C8AD":"#92A5AD"),
                        HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
                        Text="第 "+(page+1)+" 页   ·   "+(failed?"无法显示，按 F5 重试":"读取中…")}};
                ReaderViewport.Children.Add(item);readObjects[key]=item;
            }
            var box=readerLayout.Boxes[page];
            if(box.Height>readerLayout.Height*1.5){
                box.Y=Math.Max(box.Top,Math.Min(readerLayout.Top,box.Bottom-readerLayout.Height));
                box.Height=readerLayout.Height;
            }
            SetReadBox(item,box,readerLayout);
        }
        // Keep the last resolution of the same crop on screen while zooming.
        private bool PlaceReaderTile(PagePatch tile,HashSet<string> keep){
            string key=tile.Key;
            string objectKey=key.Substring(0,key.LastIndexOf('|'));
            keep.Add(objectKey);
            FrameworkElement item;
            Image image;
            if(!readObjects.TryGetValue(objectKey,out item)){
                image=new Image{Stretch=Stretch.Fill,IsHitTestVisible=false,UseLayoutRounding=false,
                    SnapsToDevicePixels=false};
                RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
                ReaderViewport.Children.Add(image);readObjects.Add(objectKey,image);
            }else image=(Image)item;
            ReadTile loaded;
            if(readCache.TryGetValue(key,out loaded)){
                loaded.Tick=++readTick;
                image.Source=loaded.Pixels;image.Tag=key;
            }
            SetReadBox(image,tile.Box,readerLayout);
            return (string)image.Tag==key;
        }
        private void PaintReading(){
            if(!ReaderReady)return;
            var layout=readerLayout;
            var window=layout.Viewport;
            var buffer=window;
            buffer.Inflate(80,Math.Min(550,layout.Height*.55));
            int first=layout.Continuous?layout.PageAtY(buffer.Top):layout.First;
            int last=layout.Continuous?layout.PageAtY(buffer.Bottom):layout.Last;
            var keep=new HashSet<string>();
            var inspect=new List<int>();
            PagePatch? job=null;
            double best=double.MaxValue;
            for(int n=first;n<=last;n++){
                var size=readerBook.Sizes[n];
                if(!size.Known||size.Failed||readerErrors.Contains(n)){
                    ReadPlaceholder(n,size.Failed||readerErrors.Contains(n),keep);
                    if(!size.Known)inspect.Add(n);
                    continue;
                }
                foreach(var patch in layout.Patches(n,size,buffer)){
                    if(PlaceReaderTile(patch,keep))continue;
                    double distance=Math.Abs(patch.Box.Top+patch.Box.Height*.5-window.Top-window.Height*.5)+
                        Math.Abs(patch.Box.Left+patch.Box.Width*.5-window.Left-window.Width*.5);
                    if(!patch.Box.IntersectsWith(window))distance+=1000000;
                    if(distance<best){best=distance;job=patch;}
                }
            }
            foreach(string key in readObjects.Keys.Where(k=>!keep.Contains(k)).ToArray()){
                ReaderViewport.Children.Remove(readObjects[key]);readObjects.Remove(key);
            }
            if(!readerTileBusy&&job.HasValue)DecodeReadingTile(job.Value);
            if(!readerInspectBusy){
                // Only a few page headers either side of the visible region.
                // Unknown pages have estimated heights. Reflow preserves the
                // selected page and the normalized point at the viewport top.
                for(int d=1;d<=3;d++){
                    if(last+d<ReaderCount&&!readerBook.Sizes[last+d].Known)inspect.Add(last+d);
                    if(first>=d&&!readerBook.Sizes[first-d].Known)inspect.Add(first-d);
                }
                if(inspect.Count>0)InspectReadingPages(inspect.OrderBy(n=>Math.Abs(n-readerPage)).Take(3).ToArray());
                else if(!readerTileBusy&&!layout.Continuous)PrefetchTurn();
            }
        }
        private void PrefetchTurn(){
            // Limit speculative work per view, independently of how full the
            // LRU is. Older pages should give way to new ones on a long read.
            if(readerPrefetch.Count>=8)return;
            foreach(int at in new[]{readerLayout.Last+1,readerLayout.First-1}){
                if(at<0||at>=ReaderCount||!readerBook.Sizes[at].Known)continue;
                var next=readerNeighbor;
                next.Build(readerBook.Sizes,at,readerOptions,readerLayout.Width,readerLayout.Height,readerLayout.Dpi,readerLayout);
                next.StartPage(at,false,readerOptions.RightToLeft);
                for(int n=next.First;n<=next.Last;n++){
                    if(readerErrors.Contains(n))continue;
                    foreach(var patch in next.Patches(n,readerBook.Sizes[n],next.Viewport)){
                        if(readerPrefetch.Count>=8)return;
                        if(!readerPrefetch.Add(patch.Key))continue;
                        ReadTile cached;
                        if(readCache.TryGetValue(patch.Key,out cached)){cached.Tick=++readTick;continue;}
                        DecodeReadingTile(patch,true);return;
                    }
                }
            }
        }
        private async void InspectReadingPages(int[] indices){
            readerInspectBusy=true;
            var book=readerBook;
            var token=readerLifetime.Token;
            PageSize[] sizes;
            try{
                sizes=await Task.Run(()=>indices.Select(n=>book.Inspect(n,token)).ToArray(),token);
            }catch(OperationCanceledException){return;}
            if(closed||readerBook!=book||token.IsCancellationRequested)return;
            readerInspectBusy=false;
            for(int k=0;k<indices.Length;k++)book.Sizes[indices[k]]=sizes[k];
            ReflowReading();
        }
        private async void DecodeReadingTile(PagePatch patch,bool speculative=false){
            readerTileBusy=true;
            var book=readerBook;
            var token=readerLifetime.Token;
            BitmapSource pixels=null;
            try{
                pixels=await Task.Run(()=>book.Region(patch.Index,patch.Size,patch.Source,patch.Scale,token),token);
            }catch(OperationCanceledException){return;}
             catch(Exception){}
            if(closed||readerBook!=book||token.IsCancellationRequested)return;
            readerTileBusy=false;
            if(pixels==null){if(!speculative)readerErrors.Add(patch.Index);}
            else CacheReaderTile(patch,pixels);
            PaintReading();
        }
    }
}
