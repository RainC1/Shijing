using System;
using System.Collections.Generic;
using System.Windows;

namespace Shijing {
    internal enum ReadingMode {Continuous,Single,Spread}
    internal enum ReadingFit {Width,Page,Pixel}
    internal sealed class ReadingOptions {
        internal ReadingMode Mode=ReadingMode.Continuous;
        internal ReadingFit Fit=ReadingFit.Width;
        internal bool RightToLeft,Cover=true,Wide=true,Smooth=true;
        internal double Zoom=1;
        internal int Gap;
        internal ReadingOptions Copy(){return (ReadingOptions)MemberwiseClone();}
    }
    internal struct ReadingPoint {
        internal int Page;
        internal double X,Y;
        internal bool Bottom;
        // 0 outside spreads, 1 standalone, 2 first, 3 second of a pair.
        internal int Spread;
        internal ReadingPoint(int page,double x,double y,bool bottom=false){
            Page=page;X=x;Y=y;Bottom=bottom;Spread=0;
        }
    }
    internal struct PagePatch {
        internal int Index;
        internal PageSize Size;
        internal Int32Rect Source;
        internal Rect Box;
        internal double Scale;
        internal string Key {
            get {
                return Index+"|"+Source.X+","+Source.Y+","+Source.Width+","+Source.Height+"|"+
                    (int)Math.Round(Scale*Source.Width)+","+(int)Math.Round(Scale*Source.Height);
            }
        }
    }

    // Document coordinates stay independent of the WPF visual tree. Even a
    // long book only needs controls for the tiles that intersect the viewport.
    internal sealed class ReaderLayout {
        private readonly HashSet<int> boundaries=new HashSet<int>();
        private bool lastCover,lastWide;
        private PageSize[] source;
        private ReadingPoint? savedSpread;
        internal Rect[] Boxes=new Rect[0];
        internal int First,Last;
        internal double Width,Height,Dpi,ExtentWidth,ExtentHeight,Left,Top;
        internal double MaxLeft{get{return Math.Max(0,ExtentWidth-Width);}}
        internal double MaxTop{get{return Math.Max(0,ExtentHeight-Height);}}
        internal Rect Viewport{get{return new Rect(Left,Top,Width,Height);}}
        internal bool Continuous {get;private set;}
        private double Pixel(double n){return Math.Round(n*Dpi)/Dpi;}
        private double Dimension(double n){return Math.Max(1/Dpi,Pixel(n));}
        private static double Clamp(double n,double max){return Math.Max(0,Math.Min(max,n));}
        private static bool Alone(PageSize[] pages,int i,ReadingOptions options){
            return (options.Cover&&i==0)||(options.Wide&&pages[i].Wide);
        }
        internal static int PairEnd(PageSize[] pages,int first,ReadingOptions options){
            if(options.Mode!=ReadingMode.Spread||first+1>=pages.Length||Alone(pages,first,options)||
                Alone(pages,first+1,options))return first;
            return first+1;
        }
        // After a jump, headers of earlier pages may still be unknown. Keep
        // already read spreads intact as landscape pages come into view.
        internal void KeepSpread(){
            if(!Continuous){boundaries.Add(First);boundaries.Add(Last+1);}
        }
        internal void RestoreSpread(ReadingPoint point){savedSpread=point;}
        private void UseSavedSpread(ReadingPoint point){
            if(point.Spread==0)return;
            int begin=point.Page-(point.Spread==3?1:0),end=point.Page+(point.Spread==2?1:0);
            if(begin<0||end>=Boxes.Length)return;
            boundaries.Add(begin);boundaries.Add(end+1);
        }
        internal void Build(PageSize[] sizes,int active,ReadingOptions options,double width,double height,double dpi,
                ReaderLayout previewOf=null){
            if(sizes.Length==0||active<0||active>=sizes.Length)throw new ArgumentOutOfRangeException("active");
            if(source!=sizes||options.Mode!=ReadingMode.Spread||options.Wide!=lastWide||options.Cover!=lastCover){
                boundaries.Clear();source=sizes;lastCover=options.Cover;lastWide=options.Wide;
            }
            Width=Math.Max(1,width);Height=Math.Max(1,height);Dpi=Math.Max(.25,dpi);
            ExtentWidth=Width;ExtentHeight=Height;
            if(Boxes.Length!=sizes.Length)Boxes=new Rect[sizes.Length];
            double usable=Math.Max(1,Width-24),vertical=Math.Max(1,Height-16);
            Continuous=options.Mode==ReadingMode.Continuous;
            if(Continuous){
                First=0;Last=sizes.Length-1;
                double y=0,spacing=Pixel(options.Gap);
                for(int i=0;i<sizes.Length;i++){
                    double aspect=sizes[i].Aspect;
                    double w=options.Fit==ReadingFit.Pixel&&sizes[i].Width>0?sizes[i].Width/Dpi:
                        options.Fit==ReadingFit.Page?Math.Min(usable,vertical*aspect):usable;
                    double dw=Dimension(w*options.Zoom),dh=Dimension(w*options.Zoom/aspect);
                    Boxes[i]=new Rect(0,y,dw,dh);
                    ExtentWidth=Math.Max(ExtentWidth,dw);
                    y=Pixel(y+dh+spacing);
                }
                ExtentHeight=Math.Max(Height,y-spacing);
                for(int i=0;i<sizes.Length;i++)Boxes[i].X=Pixel((ExtentWidth-Boxes[i].Width)/2);
            }else{
                Array.Clear(Boxes,0,Boxes.Length);
                First=active;Last=active;
                if(options.Mode==ReadingMode.Spread){
                    if(savedSpread.HasValue){UseSavedSpread(savedSpread.Value);savedSpread=null;}
                    var limits=previewOf==null?boundaries:previewOf.boundaries;
                    int i=0;
                    while(i<=active){
                        First=i;Last=limits.Contains(i+1)?i:PairEnd(sizes,i,options);i=Last+1;
                    }
                }
                int a=options.RightToLeft?Last:First,b=options.RightToLeft?First:Last;
                double ratio=sizes[a].Aspect+(a==b?0:sizes[b].Aspect);
                double common=usable/ratio;
                if(options.Fit==ReadingFit.Page)common=Math.Min(common,vertical);
                double aw,ah,bw=0,bh=0;
                PageDimensions(sizes[a],options,common,out aw,out ah);
                if(a!=b)PageDimensions(sizes[b],options,common,out bw,out bh);
                ExtentWidth=Math.Max(Width,aw+bw);ExtentHeight=Math.Max(Height,Math.Max(ah,bh));
                double start=Pixel((ExtentWidth-aw-bw)/2);
                Boxes[a]=new Rect(start,Pixel((ExtentHeight-ah)/2),aw,ah);
                if(a!=b)Boxes[b]=new Rect(start+aw,Pixel((ExtentHeight-bh)/2),bw,bh);
            }
            Scroll(Left,Top);
        }
        private void PageDimensions(PageSize size,ReadingOptions options,double fit,out double w,out double h){
            double natural=options.Fit==ReadingFit.Pixel&&size.Height>0?size.Height/Dpi:fit;
            h=Dimension(natural*options.Zoom);
            w=Dimension(natural*size.Aspect*options.Zoom);
        }
        internal void Scroll(double x,double y){
            Left=Clamp(Pixel(x),MaxLeft);Top=Clamp(Pixel(y),MaxTop);
        }
        internal int PageAtY(double y){
            if(!Continuous)return First;
            int lo=0,hi=Last;
            while(lo<hi){
                int mid=(lo+hi)/2;
                if(Boxes[mid].Bottom<=y)lo=mid+1;else hi=mid;
            }
            return lo;
        }
        internal int Hit(Point point){
            var world=new Point(Left+point.X,Top+point.Y);
            int first=Continuous?PageAtY(world.Y):First;
            if(Boxes[first].Contains(world))return first;
            return !Continuous&&Last>First&&Boxes[Last].Contains(world)?Last:-1;
        }
        internal ReadingPoint Capture(int selected,Point point){
            int at=Hit(point);
            if(at<0)at=Continuous?PageAtY(Top+point.Y):Math.Max(First,Math.Min(Last,selected));
            var page=Boxes[at];
            return new ReadingPoint(at,Clamp((Left+point.X-page.Left)/page.Width,1),
                Clamp((Top+point.Y-page.Top)/page.Height,1));
        }
        internal ReadingPoint Position(int selected){
            var page=Boxes[selected];
            var position=new ReadingPoint(selected,Clamp((Left+Width*.5-page.Left)/page.Width,1),
                Clamp((Top-page.Top)/page.Height,1),MaxTop>0&&Top>=MaxTop-.51/Dpi&&(!Continuous||selected==Last));
            if(!Continuous)position.Spread=First==Last?1:selected==First?2:3;
            return position;
        }
        internal void Restore(ReadingPoint anchor,Point point){
            var page=Boxes[anchor.Page];
            double y=anchor.Bottom?(Continuous?page.Bottom-Height:MaxTop):page.Top+anchor.Y*page.Height-point.Y;
            Scroll(page.Left+anchor.X*page.Width-point.X,y);
        }
        internal void StartPage(int index,bool bottom,bool rtl){
            var rect=Boxes[index];
            double x=First!=Last&&!Continuous?(rtl?MaxLeft:0):MaxLeft*.5;
            Scroll(x,bottom?rect.Bottom-Height:rect.Top);
        }
        internal int Adjacent(int current,int delta){
            return Continuous?current+delta:delta<0?First-1:Last+1;
        }

        // Quantize shared edges once in device pixels. Adjacent tiles touch
        // exactly even at fractional display scaling and non-integer zoom.
        internal IEnumerable<PagePatch> Patches(int index,PageSize size,Rect area){
            var page=Boxes[index];
            if(size.Width<=0||size.Height<=0||!page.IntersectsWith(area))yield break;
            double sx=page.Width/size.Width,sy=page.Height/size.Height;
            double decode=Math.Min(1,Math.Max(sx,sy)*Dpi);
            int span=(int)Math.Max(1,Math.Min(16384,Math.Floor(1408/Math.Max(.000001,decode))));
            int tw=size.Width*decode<=2048?size.Width:Math.Min(size.Width,span);
            int th=size.Height*decode<=2048?size.Height:Math.Min(size.Height,span);
            int x0=(int)Math.Max(0,Math.Floor((area.Left-page.X)/(sx*tw)))*tw;
            int y0=(int)Math.Max(0,Math.Floor((area.Top-page.Y)/(sy*th)))*th;
            for(int y=y0;y<size.Height&&page.Top+y*sy<area.Bottom;y+=th){
                int y2=Math.Min(size.Height,y+th);
                double top=Pixel(page.Top+y*sy),end=Pixel(page.Top+y2*sy);
                for(int x=x0;x<size.Width&&page.Left+x*sx<area.Right;x+=tw){
                    int x2=Math.Min(size.Width,x+tw);
                    double left=Pixel(page.Left+x*sx),right=Pixel(page.Left+x2*sx);
                    if(right<=left||end<=top)continue;
                    yield return new PagePatch{Index=index,Size=size,Scale=decode,Source=new Int32Rect(x,y,x2-x,y2-y),
                        Box=new Rect(left,top,right-left,end-top)};
                }
            }
        }
    }
}
