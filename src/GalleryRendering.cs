using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Shijing {
    internal sealed partial class Viewer {
        private readonly GalleryLayout galleryLayout=new GalleryLayout();
        private readonly Dictionary<string,GalleryCard> galleryCards=new Dictionary<string,GalleryCard>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string,double> galleryRatios=new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
        private readonly DecodeStore galleryCache=new DecodeStore(65);
        private readonly LatestWork[] galleryLoaders={new LatestWork(),new LatestWork()};
        private readonly DispatcherTimer layoutTimer=Timer(72),galleryTimer=Timer(36);
        private int galleryRevision,cardWidth=270;
        private double galleryOffset;
        private bool resetOffset;
        private ScrollViewer Scroller{get{return Get<ScrollViewer>("GalleryScroll");}}
        private Canvas CardsCanvas{get{return Get<Canvas>("GalleryCanvas");}}

        private void HookGalleryRendering(){
            layoutTimer.Tick+=delegate {layoutTimer.Stop();LayoutGallery();};
            galleryTimer.Tick+=delegate {galleryTimer.Stop();FillViewport();};
            Scroller.SizeChanged+=delegate {if(inGallery)ScheduleLayout();};
            Scroller.ScrollChanged+=(s,e)=>{
                if(!inGallery)return;
                if(Math.Abs(e.ViewportWidthChange)>.5)ScheduleLayout();
                if(e.VerticalChange!=0||e.ViewportHeightChange!=0)ScheduleViewport();
            };
            Scroller.PreviewMouseWheel+=(s,e)=>{
                if(!inGallery)return;
                if((System.Windows.Input.Keyboard.Modifiers&System.Windows.Input.ModifierKeys.Control)!=0)
                    ResizeCards(e.Delta>0?1:-1);
                else Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset-e.Delta*1.4);
                e.Handled=true;
            };
            On("SmallerCards",()=>ResizeCards(-1));
            On("BiggerCards",()=>ResizeCards(1));
        }
        private void ResizeCards(int direction){
            int width=Math.Max(150,Math.Min(450,cardWidth+direction*50));
            if(width==cardWidth)return;
            cardWidth=width;
            ScheduleLayout();
        }
        private void CancelCards(){
            Interlocked.Increment(ref galleryRevision);
            layoutTimer.Stop();galleryTimer.Stop();
            foreach(var worker in galleryLoaders)worker.Replace(null);
            groupHeadings.Clear();
            galleryCards.Clear();CardsCanvas.Children.Clear();
        }
        private void ScheduleLayout(){
            if(!layoutTimer.IsEnabled)layoutTimer.Start();
        }
        private void ScheduleViewport(){
            if(!galleryTimer.IsEnabled)galleryTimer.Start();
        }
        private void LayoutGallery(){
            if(!inGallery)return;
            double width=Scroller.ViewportWidth;
            if(width<=1)width=Scroller.ActualWidth-18;
            if(width<=1)return;
            var slots=galleryLayout.Slots;
            double y=Scroller.VerticalOffset;
            int anchor=-1;
            double offset=0;
            if(!resetOffset&&slots.Count==galleryFiles.Count&&y>1){
                for(int i=galleryLayout.FirstVisible(y);i<slots.Count;i++){
                    if(slots[i].Bottom>y){
                        anchor=i;offset=y-slots[i].Top;break;
                    }
                }
            }
            galleryLayout.Build(width,cardWidth,galleryFiles,galleryRatios,results==null?null:results.Starts,
                SmartActive?Scroller.ViewportHeight:0);
            CardsCanvas.Height=galleryLayout.Extent;
            if(resetOffset){
                y=galleryOffset;resetOffset=false;
            }else if(anchorPhoto!=null){
                int retained=galleryFiles.IndexOf(anchorPhoto);
                if(retained>=0)y=slots[retained].Top+anchorDelta;
            } else if(anchor>=0)y=slots[anchor].Top+offset;
            anchorPhoto=null;
            if(centerCursor&&Scroller.ViewportHeight>1){
                centerCursor=false;
                int at=galleryFiles.IndexOf(galleryCursor);
                if(at>=0&&at<slots.Count&&(slots[at].Bottom<y||slots[at].Top>y+Scroller.ViewportHeight)){
                    y=slots[at].Top-(Scroller.ViewportHeight-slots[at].Height)/2;
                }
            }
            y=Math.Max(0,Math.Min(y,galleryLayout.Extent-Scroller.ViewportHeight));
            Scroller.ScrollToVerticalOffset(y);
            FillViewportAt(y);
        }
        private void FillViewport(){
            if(!inGallery||galleryLayout.Slots.Count!=galleryFiles.Count)return;
            FillViewportAt(Scroller.VerticalOffset);
        }

        private void FillViewportAt(double scrollY){
            if(!inGallery)return;
            var slots=galleryLayout.Slots;
            double top=scrollY-220,bottom=scrollY+Math.Max(400,Scroller.ViewportHeight)+220;
            FillHeadings(top,bottom);
            var wanted=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pendingCards=new List<GalleryCard>();
            for(int i=galleryLayout.FirstVisible(top);i<slots.Count&&slots[i].Top<bottom;i++){
                var r=slots[i];
                if(r.Bottom<top)continue;
                string file=galleryFiles[i];
                wanted.Add(file);
                GalleryCard card;
                if(!galleryCards.TryGetValue(file,out card)){
                    card=new GalleryCard(this,file);
                    galleryCards[file]=card;
                    CardsCanvas.Children.Add(card.Root);
                    card.Update(marks.Get(file),PickNumber(file),galleryCursor==file);
                }
                Canvas.SetTop(card.Root,r.Top);
                Canvas.SetLeft(card.Root,r.Left);
                card.Root.Width=r.Width;card.Root.Height=r.Height;
                if(card.Image.Source==null&&!card.Failed)pendingCards.Add(card);
            }
            foreach(string key in galleryCards.Keys.Where(file=>!wanted.Contains(file)).ToList()){
                CardsCanvas.Children.Remove(galleryCards[key].Root);
                galleryCards.Remove(key);
            }
            // Photos on screen precede the scroll buffer. No folder-wide decode.
            pendingCards.Sort((a,b)=>Math.Abs(Canvas.GetTop(a.Root)-scrollY-100)
                .CompareTo(Math.Abs(Canvas.GetTop(b.Root)-scrollY-100)));
            int revision=Interlocked.Increment(ref galleryRevision);
            var persistent=results==null&&!allFavorites&&(activeAlbum!=null||activeGroup!=null||multipleAlbums)?previewStore:null;
            int issued=previewStore.Version;
            for(int lane=0;lane<galleryLoaders.Length;lane++){
                int first=lane;
                galleryLoaders[lane].Replace(delegate {
                    for(int n=first;n<pendingCards.Count;n+=galleryLoaders.Length){
                        if(closed||Volatile.Read(ref galleryRevision)!=revision)return;
                        GalleryCard card=pendingCards[n];
                        Picture small=null;
                        try{small=galleryCache.Get(card.File,512,persistent,issued);}catch(Exception){}
                        if(closed||Volatile.Read(ref galleryRevision)!=revision)return;
                        Later(delegate{
                            GalleryCard alive;
                            if(!inGallery||!galleryCards.TryGetValue(card.File,out alive)||alive!=card)return;
                            card.SetPicture(small);
                            if(small!=null){
                                double ratio=(double)small.Width/small.Height;
                                double previous;
                                if(!galleryRatios.TryGetValue(card.File,out previous)||Math.Abs(ratio-previous)>.001){
                                    galleryRatios[card.File]=ratio;
                                    ScheduleLayout();
                                }
                            }
                        });
                    }
                });
            }
        }

        private void FocusGalleryFile(string file,bool reveal){
            preferGalleryCursor=reveal;
            string last=galleryCursor;
            galleryCursor=file;
            GalleryCard tile;
            if(last!=null&&galleryCards.TryGetValue(last,out tile))
                tile.Update(marks.Get(last),PickNumber(last),false);
            if(file==null)return;
            if(galleryCards.TryGetValue(file,out tile))
                tile.Update(marks.Get(file),PickNumber(file),true);
            if(!reveal)return;
            int at=galleryFiles.IndexOf(file);
            if(at<0||at>=galleryLayout.Slots.Count)return;
            Rect box=galleryLayout.Slots[at];
            if(box.Top<Scroller.VerticalOffset)
                Scroller.ScrollToVerticalOffset(Math.Max(0,box.Top-10));
            else if(box.Bottom>Scroller.VerticalOffset+Scroller.ViewportHeight)
                Scroller.ScrollToVerticalOffset(Math.Max(0,box.Bottom-Scroller.ViewportHeight+10));
        }
    }
}
