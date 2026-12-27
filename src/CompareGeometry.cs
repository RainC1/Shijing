using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Shijing {
    // Store the point at the viewport centre in image coordinates. A relative
    // zoom gives matching framing across differently sized exports of a photo.
    // The 1:1 command instead enters physical-pixel mode on every linked pane.
    internal struct ComparePose {
        public double Zoom,X,Y;
        public bool Pixels;
        public static ComparePose Fit {
            get {return new ComparePose{Zoom=1,X=.5,Y=.5};}
        }
    }

    internal struct CompareFrame {
        internal double Zoom, Fit, W, H, X, Y;
        internal bool Pixels;
        internal Size Area;
        internal Matrix Transform;

        private static double Limit(double centre,double visible,double extent){
            if(extent<=visible)return .5;
            double half=visible/(2*extent);
            return Math.Min(1-half,Math.Max(half,centre));
        }
        internal static CompareFrame Measure(int w,int h,int rotation,Size size,double dpi,ComparePose pose) {
            bool rotated=rotation%180!=0;
            int fullW=rotated?h:w,fullH=rotated?w:h;
            double fit=Math.Min(1/dpi,Math.Min(Math.Max(1,size.Width-6)/fullW,Math.Max(1,size.Height-6)/fullH));
            double zoom=pose.Pixels?pose.Zoom/dpi:fit*pose.Zoom;
            zoom=Math.Max(Math.Min(.025/dpi,fit),Math.Min(zoom,16/dpi));
            double vw=zoom*fullW,vh=zoom*fullH;
            double x=Limit(pose.X,size.Width,vw),y=Limit(pose.Y,size.Height,vh);
            var m=Matrix.Identity;
            m.Translate(-w*.5,-h*.5);
            m.Scale(zoom,zoom);
            m.Rotate(rotation);
            m.Translate(size.Width*.5+(.5-x)*vw,size.Height*.5+(.5-y)*vh);
            m.OffsetX=Math.Round(m.OffsetX*dpi)/dpi;
            m.OffsetY=Math.Round(m.OffsetY*dpi)/dpi;
            return new CompareFrame{W=vw,H=vh,Zoom=zoom,Fit=fit,Area=size,X=x,Y=y,Transform=m,Pixels=pose.Pixels};
        }
        internal ComparePose ZoomAt(Point point,double factor,double dpi,bool original){
            double next=original?1/dpi:Math.Max(Math.Min(.025/dpi,Fit),Math.Min(16/dpi,Zoom*factor));
            double ratio=next/Zoom;
            bool pixelMode=original||Pixels;
            return new ComparePose {
                Zoom=pixelMode?next*dpi:next/Fit,Pixels=pixelMode,
                X=Limit(X+(point.X-Area.Width*.5)*(1-1/ratio)/W,Area.Width,W*ratio),
                Y=Limit(Y+(point.Y-Area.Height*.5)*(1-1/ratio)/H,Area.Height,H*ratio)
            };
        }
        internal ComparePose Pan(ComparePose pose,Vector delta) {
            pose.X=Limit(X-delta.X/W,Area.Width,W);
            pose.Y=Limit(Y-delta.Y/H,Area.Height,H);
            return pose;
        }
        internal Int32Rect VisibleRegion(int w,int h,double padding){
            Matrix inverse=Transform;
            inverse.Invert();
            Rect region=new MatrixTransform(inverse).TransformBounds(new Rect(
                -padding,-padding,Area.Width+padding*2,Area.Height+padding*2));
            int x=Math.Max(0,(int)Math.Floor(region.Left));
            int y=Math.Max(0,(int)Math.Floor(region.Top));
            int x2=Math.Min(w,(int)Math.Ceiling(region.Right));
            int y2=Math.Min(h,(int)Math.Ceiling(region.Bottom));
            return new Int32Rect(x,y,Math.Max(0,x2-x),Math.Max(0,y2-y));
        }
        internal static bool Contains(Int32Rect outer,Int32Rect inner){
            return outer.X<=inner.X&&outer.Y<=inner.Y&&
                outer.X+outer.Width>=inner.X+inner.Width&&outer.Y+outer.Height>=inner.Y+inner.Height;
        }
    }

    // Balance odd counts between rows. No blank slots, and no re-parenting
    // when a user changes window shape or enters full screen.
    internal sealed class CompareLayout : Panel {
        protected override Size MeasureOverride(Size available) {
            Size size=new Size(double.IsInfinity(available.Width)?0:available.Width,
                               double.IsInfinity(available.Height)?0:available.Height);
            // A long filename must wrap/trim within its own cell. Measuring every
            // child at the size of the entire board displaces the photo centre.
            var cells=Cells(InternalChildren.Count,size);
            for(int i=0;i<cells.Length;i++)InternalChildren[i].Measure(cells[i].Size);
            return size;
        }
        internal static Rect[] Cells(int count, Size size){
            if(count<1)return new Rect[0];
            double ratio=size.Width/Math.Max(size.Height,1);
            int rows;
            if(count<=2)rows=ratio>=1.12?1:count;
            else if(count==3)rows=ratio>2.35?1:ratio<.97?3:2;
            else if(count==4)rows=2;
            else if(count<=6)rows=ratio>=1.2?2:3;
            else if(count<=8)rows=ratio>=1.55?2:ratio>=.92?3:4;
            else rows=3;
            var result=new Rect[count];
            int start=0;
            for(int row=0;row<rows;row++){
                int columns=count/rows+(row<count%rows?1:0);
                for(int col=0;col<columns;col++){
                    result[start++]=new Rect(size.Width*col/columns,size.Height*row/rows,
                        size.Width/columns,size.Height/rows);
                }
            }
            return result;
        }
        protected override Size ArrangeOverride(Size size){
            var cells=Cells(InternalChildren.Count,size);
            for(int i=0;i<cells.Length;i++)InternalChildren[i].Arrange(cells[i]);
            return size;
        }
    }
}
