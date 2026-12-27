using System;
using System.Windows;
using System.Windows.Media;

namespace Shijing {
    internal static class ComparisonTests {
        private static void Require(bool condition,string reason){
            if(!condition)throw new Exception(reason);
        }
        private static bool Near(double a,double b) {return Math.Abs(a-b)<0.00001;}
        private static void CheckLayout(Size size,int count){
            Rect[] bounds=CompareLayout.Cells(count,size);
            Require(bounds.Length==count,"cell count");
            double sum=0;
            for(int i=0;i<bounds.Length;i++) {
                var a=bounds[i];
                sum+=a.Width*a.Height;
                Require(a.X>=0&&a.Y>=0&&a.Width>0&&a.Height>0&&a.Right<size.Width+.00001&&a.Bottom<size.Height+.00001,
                    "bounded cell");
                for(int j=0;j<i;j++){
                    var r=Rect.Intersect(bounds[j],a);
                    Require(r.IsEmpty||r.Width<.00001||r.Height<.00001,"overlapping panes");
                }
            }
            Require(Near(sum,size.Width*size.Height),"unused region");
        }

        private static void TestFrame(int w,int h,Size size,int rotation,double dpi) {
            ComparePose pose=ComparePose.Fit;
            var fit=CompareFrame.Measure(w,h,rotation,size,dpi,pose);
            Require(fit.W<=size.Width+.001&&fit.H<=size.Height+.001,"fits viewport");
            Require(fit.Zoom<=1/dpi+.001,"fit does not enlarge small images");
            var cursor=new Point(size.Width*.55,size.Height*.44);
            pose=fit.ZoomAt(cursor,1,dpi,true);
            var actual=CompareFrame.Measure(w,h,rotation,size,dpi,pose);
            Require(Near(actual.Zoom*dpi,1),"1:1 matched display pixels");
            pose=actual.ZoomAt(cursor,1.2,dpi,false);
            Require(pose.Pixels&&Near(pose.Zoom,1.2),"zoom after 100% keeps physical scale");
            int check=0;
            foreach(var movement in new[]{new Vector(0,0),new Vector(-75,40),new Vector(99999,99999),new Vector(-99999,-99999)}){
                var frame=CompareFrame.Measure(w,h,rotation,size,dpi,pose);
                pose=frame.Pan(pose,movement);
                frame=CompareFrame.Measure(w,h,rotation,size,dpi,pose);
                var region=frame.VisibleRegion(w,h,0);
                var larger=frame.VisibleRegion(w,h,96/dpi);
                Require(region.Width>0&&region.Height>0&&region.X>=0&&region.Y>=0&&region.X+region.Width<=w&&region.Y+region.Height<=h,
                    "source crop is nonempty and bounded");
                Require(CompareFrame.Contains(larger,region),"detail contains visible content");
                var visible=new MatrixTransform(frame.Transform).TransformBounds(new Rect(0,0,w,h));
                if(visible.Width>size.Width)Require(visible.Left<=.51&&visible.Right>=size.Width-.51,"horizontal pan clamp");
                if(visible.Height>size.Height)Require(visible.Top<=.51&&visible.Bottom>=size.Height-.51,"vertical pan clamp");
                var source=new Point(larger.X+1,larger.Y+1);
                Matrix mapped=frame.Transform;
                mapped.TranslatePrepend(larger.X,larger.Y);
                Require((frame.Transform.Transform(source)-mapped.Transform(new Point(1,1))).Length<.00001,
                    "detail/preview registration");
                check++;
            }
            Require(check==4,"all pans tested");
        }

        [STAThread] private static void Main(){
            int layouts=0,frames=0;
            var windows=new[]{new Size(680,190),new Size(1180,555),new Size(1080,1880),new Size(3840,2160),new Size(870,888)};
            foreach(var size in windows) {
                for(int i=2;i<=9;i++){CheckLayout(size,i);layouts++;}
                foreach(var image in new[]{new[]{5,7},new[]{900,5500},new[]{5200,2200},new[]{3817,3817},new[]{6000,4000}}){
                    foreach(double dpi in new[]{1.0,1.25,1.5,2.0})
                        foreach(int angle in new[]{0,90,180,270}){
                            TestFrame(image[0],image[1],size,angle,dpi);frames++;
                        }
                }
            }
            var viewport=new Size(512,360);
            var first=CompareFrame.Measure(4000,3000,0,viewport,1,ComparePose.Fit);
            var zoom=first.ZoomAt(new Point(320,240),3,1,false);
            var large=CompareFrame.Measure(4000,3000,0,viewport,1,zoom);
            var reduced=CompareFrame.Measure(2000,1500,0,viewport,1,zoom);
            Require(Near(large.W,reduced.W)&&Near(large.H,reduced.H)&&Near(large.X,reduced.X)&&Near(large.Y,reduced.Y),
                "same crop at a different resolution");
            var one=large.ZoomAt(new Point(256,180),1,1,true);
            var step=CompareFrame.Measure(4000,3000,0,viewport,1,one).ZoomAt(new Point(256,180),1.2,1,false);
            Require(Near(CompareFrame.Measure(2000,1500,0,viewport,1,step).Zoom,1.2),"same scale after 1:1");
            Console.WriteLine("PASS "+layouts+" layouts, "+frames+" rotation / DPI / aspect combinations, mixed resolutions.");
        }
    }
}
